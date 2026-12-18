using CardBase.InputSync;
using Godot;
using CardBase.Scripts;
using CardBase.Scripts.Cards;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text.Json;
using GDict = Godot.Collections.Dictionary;

public enum SessionRole { None, DedicatedServer, ListenServer, OnlineClient, LanClient }
public enum SessionPhase { Idle, Lobby, Loading, Running }

public partial class NetworkManager : Node
{
    [Export] private PackedScene player_scene;
    public Godot.Collections.Dictionary<long, Player> CurrentPlayers { get; } = new();
    public string LocalUsername { get; set; }
    public string HostIP { get; private set; }
    public int Port { get; private set; }
    internal string LocalInvite => Role == SessionRole.ListenServer ? Convert.ToHexString(key) : "";
    public string Notice { get; internal set; } = "";
    public SessionRole Role { get; private set; }
    public SessionPhase Phase { get; private set; }
    public bool Dedicated => Role == SessionRole.DedicatedServer;
    public bool Authority => Dedicated || Role == SessionRole.ListenServer;
    public long OwnerPeerId { get; private set; }
    public bool IsOwner => OwnerPeerId != 0 && Multiplayer.GetUniqueId() == OwnerPeerId;
    internal GameModeSettings Settings { get; private set; } = Defaults();
    internal static GameModeSettings Defaults() => new() { CardsPerRound = 3, PointsToWin = 100, PointsOnRoundEnd = 15, PointsOnKill = 10 };
    internal long Generation { get; private set; }
    private long revision;
    private ulong resultsDeadline;
    private ulong deadline;
    private PosixSignalRegistration terminationSignal;
    private int stopRequested;
    private SceneMultiplayer Scene => (SceneMultiplayer)Multiplayer;
    [Export] public Profile Delivery { get; set; }
    [Export(PropertyHint.Range, "1,16")] public int CommandsPerPacket { get; set; } = 4;
    [Export(PropertyHint.Range, "0,12")] public int BufferTicks { get; set; } = 2;
    [Export(PropertyHint.Range, "1,60")] public int SnapshotTicks { get; set; } = 3;
    public Profile ActiveProfile { get; private set; }
    private MultiplayerPeer transport;
    private byte[] key;
    private string identity;
    private LobbySeats seats;
    private Dictionary<string, byte[]> allowlist;
    private readonly Dictionary<long, byte[]> challenges = new();
    private readonly Dictionary<long, string> sources = new();
    private readonly Queue<(ulong time, string ip)> attempts = new();
    private readonly Dictionary<(long, string), Queue<ulong>> requests = new();

    public event Action<long> PlayerLeft;
    [Signal] public delegate void OnConnectedToServerEventHandler();
    [Signal] public delegate void OnPlayerJoinedEventHandler(long id);
    public static string GetNetworkManagerPath() => "/root/Main/NetworkManager";

    private void Subscribe()
    {
        Scene.AllowObjectDecoding = false;
        Scene.AuthTimeout = 5;
        Scene.AuthCallback = Callable.From<long, byte[]>(Authenticate);
        Scene.PeerAuthenticating += BeginAuthentication;
        Scene.PeerAuthenticationFailed += AuthenticationFailed;
        Multiplayer.PeerConnected += Connected;
        Multiplayer.PeerDisconnected += Departed;
        Multiplayer.ConnectionFailed += ScheduleDisconnect;
        Multiplayer.ServerDisconnected += ScheduleDisconnect;
    }

    private void Unsubscribe()
    {
        Scene.PeerAuthenticating -= BeginAuthentication;
        Scene.PeerAuthenticationFailed -= AuthenticationFailed;
        Multiplayer.PeerConnected -= Connected;
        Multiplayer.PeerDisconnected -= Departed;
        Multiplayer.ConnectionFailed -= ScheduleDisconnect;
        Multiplayer.ServerDisconnected -= ScheduleDisconnect;
        Scene.AuthCallback = default;
    }

    internal bool StartDedicated()
    {
        var dir = System.Environment.GetEnvironmentVariable("CARDBASH_CONFIG_DIR") ?? "/etc/cardbash";
        try
        {
            using var config = JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "server.json")));
            var policy = config.RootElement;
            var port = policy.GetProperty("port").GetInt32();
            var slots = policy.GetProperty("transportSlots").GetInt32();
            var capacity = policy.GetProperty("seats").GetInt32();
            var bind = policy.GetProperty("bind").GetString();
            if (port is < 1 or > 65535 || slots is < 1 or > 128 || capacity < 1 || capacity > slots ||
                !IPAddress.TryParse(bind, out _)) throw new FormatException();
            allowlist = InviteProtocol.ReadAllowlist(System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "players.json")));
            if (!Listen(SessionRole.DedicatedServer, bind, port, slots, capacity)) return false;
            if (OperatingSystem.IsLinux())
                terminationSignal = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
                {
                    signal.Cancel = true;
                    Interlocked.Exchange(ref stopRequested, 1);
                });
            return true;
        }
        catch (Exception)
        {
            Notice = "Check server.json and players.json in the server configuration directory.";
            return false;
        }
    }

    public bool StartHost(int port, string bind = "127.0.0.1")
    {
        if (Role != SessionRole.None || !IPAddress.TryParse(bind, out var address) ||
            address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return false;
        key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        if (!Listen(SessionRole.ListenServer, bind, port, 16, 8)) return false;
        seats.Reserve(1, ""); // Local registration never consumes a remote invitation.
        AddMember(1);
        return true;
    }

    private bool Listen(SessionRole role, string bind, int port, int slots, int capacity)
    {
        Role = role;
        seats = new(capacity);
        Settings.PlayerLimit = capacity;
        HostIP = bind;
        Port = port;
        ActiveProfile = Delivery;
        if (Transport.Open(Delivery, bind, port, slots, out transport) != Error.Ok)
        {
            Notice = "Could not listen. Choose a local interface and an available port.";
            Reset();
            return false;
        }
        Subscribe();
        Multiplayer.MultiplayerPeer = transport;
        if (Dedicated) GD.Print($"Listening on {HostIP} {ActiveProfile} {Port}.");
        Notice = "";
        return true;
    }

    public bool StartClient(string ip, int port, string invite, bool online = false)
    {
        if (Role != SessionRole.None) return false;
        var parts = (invite ?? "").Split(':');
        identity = online && parts.Length == 2 ? parts[0] : Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        key = InviteProtocol.Key(parts[^1]);
        if (parts.Length != (online ? 2 : 1) || !InviteProtocol.ValidId(identity) || key == null ||
            port is < 1 or > 65535 || string.IsNullOrWhiteSpace(ip) || (!online && !IPAddress.TryParse(ip, out _)))
        {
            Notice = "Check the address, port and invitation for this mode.";
            Reset();
            return false;
        }
        Role = online ? SessionRole.OnlineClient : SessionRole.LanClient;
        HostIP = ip.Trim();
        Port = port;
        ActiveProfile = Delivery;
        if (Transport.Open(Delivery, HostIP, port, 0, out transport) != Error.Ok)
        {
            Lost();
            return false;
        }
        Subscribe();
        Multiplayer.MultiplayerPeer = transport;
        deadline = Time.GetTicksMsec() + 12000;
        Notice = "Connecting…";
        return true;
    }

    // Reject at SceneMultiplayer admission so ENet can report a refusal immediately.
    private bool Accepting => Phase is SessionPhase.Idle or SessionPhase.Lobby;
    private void BeginAuthentication(long peer)
    {
        if (!Authority) return;
        var ip = transport is WebSocketMultiplayerPeer socket ? socket.GetPeerAddress((int)peer)
            : ((ENetMultiplayerPeer)transport).GetPeer((int)peer)?.GetRemoteAddress() ?? "";
        var now = Time.GetTicksMsec();
        while (attempts.TryPeek(out var old) && now - old.time >= 10000) attempts.Dequeue();
        if (!Accepting || attempts.Count >= 128 || attempts.Count(a => a.ip == ip) >= 24 ||
            sources.Count >= 16 || sources.Values.Count(s => s == ip) >= 8)
        {
            RejectAuthentication(peer);
            return;
        }
        attempts.Enqueue((now, ip));
        sources[peer] = ip;
        challenges[peer] = InviteProtocol.Challenge();
        if (Scene.SendAuth((int)peer, challenges[peer]) != Error.Ok) RejectAuthentication(peer);
    }

    private void Authenticate(long peer, byte[] packet)
    {
        if (Authority)
        {
            if (Accepting && challenges.Remove(peer, out var challenge))
            {
                var id = InviteProtocol.Verify(packet, challenge, id => Dedicated ? allowlist.GetValueOrDefault(id) :
                    id.Length == 32 && id.All(Uri.IsHexDigit) ? key : null);
                if (id != null && seats.Reserve(peer, id) && Scene.CompleteAuth((int)peer) == Error.Ok) return;
            }
        }
        else if (peer == 1 && key != null)
        {
            var response = InviteProtocol.Respond(packet, identity, key);
            ClearKey();
            if (response != null && Scene.SendAuth(1, response) == Error.Ok)
            {
#if TOOLS
                if (CardBase.Playtesting.PlaytestBridge.ConsumeAuthHold()) return;
#endif
                if (Scene.CompleteAuth(1) == Error.Ok) return;
            }
        }
        RejectAuthentication(peer);
    }

    private void RejectAuthentication(long peer)
    {
        challenges.Remove(peer);
        seats?.Release(peer);
        var connection = transport;
        // The client's CompleteAuth can already be in this poll's packet queue.
        Callable.From(() =>
        {
            if (ReferenceEquals(connection, transport) && Scene.GetAuthenticatingPeers().Contains((int)peer))
                Scene.DisconnectPeer((int)peer);
        }).CallDeferred();
    }

    private void AuthenticationFailed(long peer)
    {
        challenges.Remove(peer);
        sources.Remove(peer);
        seats?.Release(peer);
        if (!Authority) ScheduleDisconnect();
    }

    private void Connected(long peer)
    {
        if (Authority) AddMember(peer);
    }

    private void AddMember(long peer)
    {
        sources.Remove(peer);
        if (!Accepting || !seats.Admit(peer))
        {
            seats.Release(peer);
            Scene.DisconnectPeer((int)peer);
            return;
        }
        foreach (var member in CurrentPlayers.Values) member.IsReady = false;
        var player = NewPlayer(peer);
        player.TeamNumber = (CurrentPlayers.Count - 1) % ColorPlate.MaxTeams;
        player.Username = peer == 1 ? LocalUsername : "Joining…";
        OwnerPeerId = seats.Owner;
        Phase = SessionPhase.Lobby;
        SceneManager.Instance.LoadLobbyScene();
        Publish();
        if (peer != 1) EmitSignal(SignalName.OnPlayerJoined, peer);
    }

    private Player NewPlayer(long peer)
    {
        var player = player_scene.Instantiate<Player>();
        player.Name = peer.ToString();
        CurrentPlayers.Add(peer, player);
        AddChild(player);
        return player;
    }

    private void Departed(long peer)
    {
        if (!Authority) return;
        seats.Release(peer);
        if (!RemoveMember(peer)) return;
        OwnerPeerId = seats.Owner;
        if (OwnerPeerId == 0)
        {
            Settings = Defaults();
            Settings.PlayerLimit = seats.Limit = seats.Capacity;
            Phase = SessionPhase.Idle;
            deadline = resultsDeadline = 0;
            SceneManager.Instance.ClearSessionScenes();
        }
        Publish();
    }

    private bool RemoveMember(long peer)
    {
        if (!CurrentPlayers.TryGetValue(peer, out var player)) return false;
        CurrentPlayers.Remove(peer);
        RemoveChild(player);
        player.QueueFree();
        foreach (var k in requests.Keys.Where(k => k.Item1 == peer).ToArray()) requests.Remove(k);
        PlayerLeft?.Invoke(peer);
        return true;
    }

    internal bool Permit(long peer, string action, int limit)
    {
        if (!Authority || !CurrentPlayers.ContainsKey(peer)) return false;
        var k = (peer, action);
        if (!requests.TryGetValue(k, out var times)) requests[k] = times = new();
        var now = Time.GetTicksMsec();
        while (times.TryPeek(out var t) && now - t >= 1000) times.Dequeue();
        if (times.Count >= limit) return false;
        times.Enqueue(now);
        return true;
    }

    private void Publish()
    {
        revision++;
        var roster = new Godot.Collections.Array<GDict>();
        foreach (var player in CurrentPlayers.Values)
            roster.Add(new GDict { ["id"] = player.PlayerId, ["name"] = player.Username, ["team"] = player.TeamNumber,
                ["ready"] = player.IsReady, ["deck"] = player.SelectedDeck?.ToDict() ?? new GDict() });
        var json = JsonSerializer.Serialize(Settings);
        foreach (var peer in CurrentPlayers.Keys.Where(p => p != 1))
            RpcId(peer, MethodName.Snapshot, revision, Generation, (int)Phase, OwnerPeerId, roster, json, (int)ActiveProfile);
        SceneManager.Instance.RefreshLobby();
    }

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Snapshot(long rev, long generation, int phase, long owner, Godot.Collections.Array<GDict> roster, string json, int profile)
    {
        if (Authority || Role == SessionRole.None || rev <= revision) return;
        if (profile is < 0 or > 2 || (profile == 2) != (transport is WebSocketMultiplayerPeer)) return;
        ActiveProfile = (Profile)profile;
        var first = revision == 0;
        var returning = !Accepting && phase == (int)SessionPhase.Lobby;
        revision = rev;
        Generation = generation;
        Phase = (SessionPhase)phase;
        OwnerPeerId = owner;
        Settings = JsonSerializer.Deserialize<GameModeSettings>(json);
        foreach (var id in CurrentPlayers.Keys.Except(roster.Select(row => (long)row["id"])).ToArray()) RemoveMember(id);
        foreach (var row in roster)
        {
            var id = (long)row["id"];
            if (!CurrentPlayers.TryGetValue(id, out var p)) p = NewPlayer(id);
            p.Username = (string)row["name"];
            p.TeamNumber = (int)row["team"];
            p.IsReady = (bool)row["ready"];
            var deck = (GDict)row["deck"];
            p.SelectedDeck = deck.Count > 0 ? Deck.FromDict(deck) : null;
        }
        Notice = "";
        if (first || returning)
        {
            deadline = 0;
            SceneManager.Instance.LoadLobbyScene();
        }
        SceneManager.Instance.RefreshLobby();
        if (first)
        {
            RpcId(1, MethodName.Introduce, LocalUsername);
            EmitSignal(SignalName.OnConnectedToServer);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Introduce(string name)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (Phase != SessionPhase.Lobby || !Permit(peer, "name", 1) || name is not { Length: > 0 and <= 48 }) return;
        CurrentPlayers[peer].Username = name;
        Publish();
    }

    internal void UpdateMember(int team, bool ready, GDict deck)
    {
        if (Role == SessionRole.ListenServer) ApplyMember(1, team, ready, deck);
        else RpcId(1, MethodName.RequestMember, team, ready, deck);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestMember(int team, bool ready, GDict deck) => ApplyMember(Multiplayer.GetRemoteSenderId(), team, ready, deck);

    private void ApplyMember(long peer, int team, bool ready, GDict data)
    {
        if (Phase != SessionPhase.Lobby || !PermitChange(peer, "member", 12)) return;
        var deck = data is { Count: 4 } && data.TryGetValue("Cards", out var cards) &&
            cards.VariantType == Variant.Type.Dictionary && cards.AsGodotDictionary().Count <= 512
            ? Deck.FromDict(data) : null;
        if (team < 0 || team >= ColorPlate.MaxTeams || deck == null ||
            deck.DisplayName.Length > 128 || deck.GUID.Length > 128 || (ready && !deck.ValidStart))
        {
            Reject(peer, "Check your team and choose a valid deck.");
            return;
        }
        var p = CurrentPlayers[peer];
        p.TeamNumber = team;
        p.SelectedDeck = deck;
        p.IsReady = ready;
        Publish();
    }

    internal void Edit(string json, bool start)
    {
        if (Role == SessionRole.ListenServer) ApplyEdit(1, json, start);
        else RpcId(1, MethodName.RequestEdit, json, start);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestEdit(string json, bool start) => ApplyEdit(Multiplayer.GetRemoteSenderId(), json, start);

    internal bool PermitChange(long peer, string action, int limit)
    {
        if (Permit(peer, action, limit)) return true;
        if (Permit(peer, "throttleNotice", 1)) Reject(peer, "Too many changes. Try again in a second.");
        return false;
    }

    private void ApplyEdit(long peer, string json, bool start)
    {
        if (!PermitChange(peer, start ? "start" : "settings", start ? 2 : 5)) return;
        if (OwnerPeerId != peer || Phase != SessionPhase.Lobby) { Reject(peer, "Only the lobby owner can change match settings."); return; }
        GameModeSettings s = null;
        try { if (json is { Length: <= 2048 }) s = JsonSerializer.Deserialize<GameModeSettings>(json); } catch (JsonException) { }
        if (s == null || !s.Valid() || s.PlayerLimit < seats.Occupancy || s.PlayerLimit > seats.Capacity) { Reject(peer, "Match settings are outside the allowed range."); return; }
        if (start && !SceneManager.Instance.CanStart()) { Reject(peer, "Wait for all players to ready up and finish downloading the arena."); return; }
        Notice = "";
        seats.Limit = s.PlayerLimit;
        Settings = s;
        if (start)
        {
            Generation++;
            Phase = SessionPhase.Loading;
            deadline = Time.GetTicksMsec() + 15000;
        }
        Publish();
        if (start) SceneManager.Instance.LoadGameScene(s);
    }

    internal void Reject(long peer, string reason)
    {
        if (peer == 1) Rejected(reason);
        else RpcId(peer, MethodName.Rejected, reason);
    }

    [Rpc(TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Rejected(string reason)
    {
        Notice = reason;
        SceneManager.Instance.RefreshLobby();
    }

    internal void Unready(bool clearDecks = false)
    {
        foreach (var p in CurrentPlayers.Values)
        {
            p.IsReady = false;
            if (clearDecks) p.SelectedDeck = null;
        }
        Publish();
    }

    internal void ReportLoaded(bool avatars)
    {
#if TOOLS
        if (!avatars && CardBase.Playtesting.PlaytestBridge.ConsumeLoadHold()) return;
#endif
        RpcId(1, MethodName.AcknowledgeLoad, Generation, avatars);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AcknowledgeLoad(long generation, bool avatars)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (Phase == SessionPhase.Loading && generation == Generation && Permit(peer, "load", 6))
            SceneManager.Instance.GetNodeOrNull<GameManager>("Game")?.RecordReady(peer, avatars);
    }

    internal void Running()
    {
        Phase = SessionPhase.Running;
        deadline = 0;
        Publish();
    }

    internal void FinishMatch()
    {
        if (Authority && Phase == SessionPhase.Running)
            resultsDeadline = Time.GetTicksMsec() + 5000;
    }

    internal void ReturnToLobby()
    {
        if (!Authority || Accepting || CurrentPlayers.Count == 0) return;
        Phase = SessionPhase.Lobby;
        deadline = resultsDeadline = 0;
        foreach (var p in CurrentPlayers.Values) p.IsReady = false;
        SceneManager.Instance.LoadLobbyScene();
        Publish();
    }

    public override void _Process(double delta)
    {
        if (Interlocked.Exchange(ref stopRequested, 0) != 0)
        {
            SceneManager.Instance.ClearSessionScenes();
            Unsubscribe();
            transport.Close();
            GetTree().Quit();
            return;
        }
        var now = Time.GetTicksMsec();
        if (resultsDeadline != 0 && now >= resultsDeadline) ReturnToLobby();
        if (deadline == 0 || now < deadline) return;
        if (Authority)
        {
            ReturnToLobby();
            foreach (var id in CurrentPlayers.Keys)
                Reject(id, "Loading timed out. Ready up to try again.");
        }
        else Lost();
    }

    public override void _ExitTree() => terminationSignal?.Dispose();

    public void DisconnectPlayer(int id)
    {
        if (Role == SessionRole.ListenServer && id != 1 && CurrentPlayers.ContainsKey(id)) Scene.DisconnectPeer(id);
    }
    public void DeleteClient()
    {
        Notice = "";
        Reset();
    }

    public void CloseServer()
    {
        if (Role != SessionRole.ListenServer) return;
        Notice = "";
        SceneManager.Instance.LoadMenuScene();
        Reset();
    }

    // ENet is still polling inside its failure signals. Detach after the poll returns.
    private void ScheduleDisconnect()
    {
        var connection = transport;
        Callable.From(() =>
        {
            if (connection != null && ReferenceEquals(connection, transport)) Lost();
        }).CallDeferred();
    }

    private void Lost()
    {
        if (Role == SessionRole.None) return;
        Notice = revision == 0 ? "Connection or invitation failed." : "The connection to the host ended.";
        Reset();
        SceneManager.Instance.LoadMenuScene();
    }
    private void ClearKey()
    {
        if (key != null) CryptographicOperations.ZeroMemory(key);
        key = null;
        identity = null;
    }
    private void Reset()
    {
        bool restoreConfig = !Authority && revision > 0;
        if (transport != null && Multiplayer.MultiplayerPeer == transport) Unsubscribe();
        Role = SessionRole.None;
        Phase = SessionPhase.Idle;
        Multiplayer.MultiplayerPeer = null;
        transport?.Close();
        transport?.Dispose();
        transport = null;
        foreach (var player in CurrentPlayers.Values) { RemoveChild(player); player.QueueFree(); }
        CurrentPlayers.Clear();
        ClearKey();
        allowlist = null;
        seats = null;
        attempts.Clear();
        challenges.Clear();
        sources.Clear();
        requests.Clear();
        OwnerPeerId = Generation = revision = 0;
        deadline = resultsDeadline = 0;
        Settings = Defaults();
        HostIP = null;
        Port = 0;
        if (restoreConfig) CardBase.Scripts.GameSettings.GameplayConfigManager.LoadHostConfig();
    }
}
