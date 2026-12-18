using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using CardBase.Scripts;
using CardBase.Scripts.Cards;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;
using Godot.Collections;

public partial class GameManager : Node2D
{
    [Export] public GlobalAbilitySpawner AbilitySpawner { get; private set; }
    public virtual MatchPhase Phase => _flowController?.Phase ?? MatchPhase.Loading;
    private readonly HashSet<long> _loadedPeers = new();
    private bool _spawned;
    private bool _localReady;
    private bool _leaving;
    private readonly HashSet<long> _readyPeers = new();
    private bool _playersInitialized;
    private Vector2[] _spawnPositions;

    // Room for the scaled player collider and a small gap on every side.
    private const float SpawnClearance = 32f;
    private const float SpawnSpacing = 80f;

    private NetworkManager _network;
    [Export] private PackedScene _playerCharScene;
    [Export] private MultiplayerSpawner _spawner;
    [Export] public Hud Hud;
    [Export] private TileMapLayer _tileMapLayer;
    internal ArenaMap CustomArena { get; set; }
    private GameFlowController _flowController;
    private BattleRoyaleArea _battleRoyaleArea;

    private readonly System.Collections.Generic.Dictionary<long, PlayerCharacter> _currentCharacters = new();

    [Signal]
    public delegate void OnPlayerKilledEventHandler(PlayerCharacter victimId, PlayerCharacter killerId);
    
    public MatchEventBus MatchEvents { get; } = new();
    public ScoreSystem ScoreSystem { get; private set; }
    public TeamSystem TeamSystem { get; } = new();
    public CardSystem CardSystem { get; private set; }
    internal RoundRewards RoundRewards { get; private set; }
    public GameModeSettings Settings { get; internal set; } = new();

    public override void _EnterTree()
    {
        _spawner.SpawnFunction = new Callable(this, MethodName.CustomSpawner);
        this.ScoreSystem = new ScoreSystem(MatchEvents);
        this.ScoreSystem.Name = "ScoreSystem";
        this.AddChild(ScoreSystem);
        
        this.CardSystem = new CardSystem(this);
        this.CardSystem.Name = "CardSystem";
        this.AddChild(CardSystem);
        RoundRewards = new RoundRewards(this) { Name = nameof(RoundRewards) };
        AddChild(RoundRewards);

        _battleRoyaleArea = new BattleRoyaleArea();
        _battleRoyaleArea.Name = nameof(BattleRoyaleArea);
        AddChild(_battleRoyaleArea);
    }

    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {
        if (CustomArena != null)
        {
            var container = _tileMapLayer.GetParent<Node2D>();
            foreach (var child in container.GetChildren()) { container.RemoveChild(child); child.QueueFree(); }
            for (int i = 0; i < CustomArena.Layers.Count; i++)
            {
                var layer = ArenaTiles.Build(container, CustomArena, i);
                if (i == 0) _tileMapLayer = layer;
            }
            ArenaTiles.Bounds(container, CustomArena);
        }
        _network = GetNode<NetworkManager>(NetworkManager.GetNetworkManagerPath());

        _flowController = new GameFlowController(this, new LastTeamStandingMode());
        _flowController.Name = "flowControl";
        AddChild(_flowController);

        _network.PlayerLeft += OnPlayerLeft;
        SetPhysicsProcess(Multiplayer.IsServer());
        SetProcess(!_network.Dedicated);
        if (_network.Role == SessionRole.ListenServer) _loadedPeers.Add(1);
        else if (!_network.Dedicated) _network.ReportLoaded(false);
    }

    public override void _ExitTree()
    {
        if (_network == null) return;
        _network.PlayerLeft -= OnPlayerLeft;
    }

    public void NotifyPlayerDeath(PlayerCharacter victim, PlayerCharacter killer, string damagePreview = "")
    {
        if (!Multiplayer.IsServer() || victim == null) return;
        victim.AddDeath();
        if (Phase == MatchPhase.Combat && killer != null && killer.TeamId != victim.TeamId)
        {
            killer.AddKill();
            ScoreSystem.AddToTeamScore(killer, Settings.PointsOnKill);
        }

        EmitSignal(SignalName.OnPlayerKilled, victim, killer);
        Rpc(MethodName.KillFeed, GetPlayerDisplayName(killer), GetPlayerDisplayName(victim));
        if (!string.IsNullOrWhiteSpace(damagePreview)) RpcId(victim.PlayerId, MethodName.DamageHistory, damagePreview);
        victim.Cleanup();
        _flowController.RequestRoundCheck();

    }

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void KillFeed(string killer, string victim) => Hud?.ShowKillFeedEntry(killer, victim);

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void DamageHistory(string preview) => Hud?.ShowLocalDamageHistory(preview);

    internal void ShowComboConfirmation(long player, ComboCue cue) => RpcId(player, MethodName.ComboConfirmation, (int)cue);

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ComboConfirmation(int cue) => Hud?.PlayComboConfirmation(cue);

    private static string GetPlayerDisplayName(PlayerCharacter player)
    {
        return player == null || string.IsNullOrWhiteSpace(player.PlayerName)
            ? "Unknown"
            : player.PlayerName;
    }

    public WorldContext GetWorldContext()
    {
        return new WorldContext()
        {
            players = _currentCharacters.Values.ToList(),
        };
    }

    internal bool HasArenaFloor(Vector2 point) =>
        _tileMapLayer.GetCellSourceId(_tileMapLayer.LocalToMap(_tileMapLayer.ToLocal(point))) >= 0;

    public virtual Rect2 GetMapBoundry()
    {
        var rect = _tileMapLayer.GetUsedRect();
        var tileSize = _tileMapLayer.TileSet.TileSize;

        var topLeft = _tileMapLayer.MapToLocal(rect.Position) - (Vector2)tileSize * 0.5f;
        return _tileMapLayer.GlobalTransform * new Rect2(topLeft, rect.Size * tileSize);
    }

    internal BattleRoyaleArea Arena => _battleRoyaleArea;

    public void StartBattleRoyaleArea()
    {
        if (!Multiplayer.IsServer())
        {
            return;
        }

        _battleRoyaleArea?.ServerStart(Settings, GetMapBoundry());
    }

    public void StopBattleRoyaleArea()
    {
        if (!Multiplayer.IsServer())
        {
            return;
        }

        _battleRoyaleArea?.ServerStop();
    }

    // Called every frame. 'delta' is the elapsed time since the previous frame.
    public override void _Process(double delta)
    {
        var player = GetPlayerCharacter(Multiplayer.GetUniqueId());
        Hud.UpdatePlayerHud(player?.GetCameraTarget() ?? player);
    }

    internal void RecordReady(long peer, bool avatars)
    {
        if (!avatars) _loadedPeers.Add(peer);
        else if (_spawned && _readyPeers.Add(peer)) TryStartMatch();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_network.CurrentPlayers.Count == 0 || !_network.CurrentPlayers.Keys.All(_loadedPeers.Contains)) return;
        SetPhysicsProcess(false);
        _spawnPositions = CustomArena == null ? FindSpawnPositions(_network.CurrentPlayers.Count)
            : ArenaTiles.Spawns(CustomArena, _network.CurrentPlayers.Count);
        if (_spawnPositions.Length < _network.CurrentPlayers.Count)
        {
            GD.PushError("The arena has too few unobstructed spawn positions for this match.");
            _network.ReturnToLobby();
            return;
        }

        _spawned = true;
        foreach (var (player, position) in AssignTeamSpawns(_network.CurrentPlayers.Values, p => p.TeamNumber))
            _spawn_player_character(player, position);
    }

    private void TryStartMatch()
    {
        if (_network.CurrentPlayers.Count == 0 || !_spawned || _playersInitialized || !_network.CurrentPlayers.Keys.All(_readyPeers.Contains)) return;
        _playersInitialized = true;
        foreach (var player in _currentCharacters.Values) player.InitializeServerStats();
        _network.Running();
        _flowController.Start();
    }

    private void ReportReady()
    {
        if (_network == null || _network.Dedicated || _localReady || !IsInsideTree() || Multiplayer.MultiplayerPeer == null) return;
        if (!_network.CurrentPlayers.Keys.All(_currentCharacters.ContainsKey)) return;
        _localReady = true;
        if (_network.Role == SessionRole.ListenServer)
        {
            _readyPeers.Add(1);
            TryStartMatch();
        }
        else _network.ReportLoaded(true);
    }

    private void OnPlayerLeft(long id)
    {
        if (_leaving) return;
        _loadedPeers.Remove(id);
        _readyPeers.Remove(id);
        if (_currentCharacters.Remove(id, out var player))
        {
            TeamSystem.Remove(player);
            if (Multiplayer.IsServer())
            {
                if (_playersInitialized)
                {
                    CardSystem.RemovePlayer(player);
                    RoundRewards.RemovePlayer(id);
                    AbilitySpawner.ClearSpawns(player);
                    player.Cleanup();
                    _flowController.RequestRoundCheck();
                }
                player.QueueFree();
            }
        }
        if (Multiplayer.IsServer()) TryStartMatch();
        Callable.From(ReportReady).CallDeferred();
    }

    private void _spawn_player_character(Player player, Vector2 spawnPosition)
    {
        var deckDict = player.SelectedDeck.ToDict();
        var dict = new Godot.Collections.Dictionary<string, Variant>
        {
            { "playerName", player.Username },
            { "teamId", player.TeamNumber },
            { "playerId", player.Name },
            { "spawnPosition", spawnPosition },
            { "deck", deckDict }
        };
        _spawner.Spawn(dict);
    }

    private Node CustomSpawner(Variant data)
    {
        var dic = data.AsGodotDictionary<string, Variant>();
        var playerName = (string)dic["playerName"];
        var teamId = (int)dic["teamId"];
        var playerId = (string)dic["playerId"];
        var deck = Deck.FromDict((Dictionary)dic["deck"]);
        if (_playerCharScene.Instantiate() is not PlayerCharacter node)
        {
            return null;
        }

        node.Match = this;
        node.Name = playerId;
        node.PlayerName = playerName;
        node.TeamId = teamId;
        node.PlayerId = long.Parse(playerId);

        var spawnPosition = (Vector2)dic["spawnPosition"];
        var spawnParent = _spawner.GetNode(_spawner.SpawnPath) as Node2D;
        node.Position = spawnParent?.ToLocal(spawnPosition) ?? spawnPosition;
        node.Deck = deck;
        node.StartingCardIds.UnionWith(deck.Cards.Keys.Select(card => card.EffectGUID));
        _currentCharacters.Add(node.PlayerId, node);
        TeamSystem.Add(node);
        if (!_network.Authority)
        {
            // Despawns can precede the lobby snapshot or disconnect signal under loss.
            var local = node.PlayerId == Multiplayer.GetUniqueId();
            node.TreeExiting += () =>
            {
                if (_currentCharacters.Remove(node.PlayerId)) TeamSystem.Remove(node);
                if (local) ProcessMode = ProcessModeEnum.Disabled;
            };
        }
        node.Ready += () => Callable.From(ReportReady).CallDeferred();
        return node;
    }

    private Vector2[] FindSpawnPositions(int playerCount)
    {
        var positions = new List<Vector2>();
        var bounds = GetMapBoundry().Grow(-SpawnClearance);
        var space = GetWorld2D().DirectSpaceState;
        using var footprint = new CircleShape2D { Radius = SpawnClearance };
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = footprint,
            CollisionMask = CombatCollisionLayers.World | CombatCollisionLayers.Wall
        };

        bool IsClear(Vector2 point)
        {
            if (!bounds.HasPoint(point)) return false;
            if (!HasArenaFloor(point)) return false;
            query.Transform = new Transform2D(0, point);
            return space.IntersectShape(query, 1).Count == 0;
        }

        // An evenly spaced grid gives adjacent teammates room and samples the entire arena.
        for (var y = bounds.Position.Y + SpawnSpacing / 2; y < bounds.End.Y; y += SpawnSpacing)
        for (var x = bounds.Position.X + SpawnSpacing / 2; x < bounds.End.X; x += SpawnSpacing)
        {
            var point = new Vector2(x, y);
            if (IsClear(point)) positions.Add(point);
        }

        if (positions.Count < playerCount)
        {
            foreach (var cell in _tileMapLayer.GetUsedCells())
            {
                var point = _tileMapLayer.ToGlobal(_tileMapLayer.MapToLocal(cell));
                if (positions.All(other => point.DistanceSquaredTo(other) >= 4 * SpawnClearance * SpawnClearance)
                    && IsClear(point)) positions.Add(point);
            }
        }
        return positions.ToArray();
    }

    private IEnumerable<(T Player, Vector2 Position)> AssignTeamSpawns<T>(IEnumerable<T> roster, Func<T, int> teamId)
    {
        var teams = roster.GroupBy(teamId).Select(group => group.ToArray()).ToArray();
        if (teams.Length == 0) yield break;
        GameplayRandom.Shared.Shuffle(teams);
        GameplayRandom.Shared.Shuffle(_spawnPositions);
        var centers = FindTeamCenters(teams.Length);
        var available = _spawnPositions.ToList();
        for (var i = 0; i < teams.Length; i++)
        {
            var anchor = available.MinBy(point => point.DistanceSquaredTo(centers[i]));
            var slots = available.OrderBy(point => point.DistanceSquaredTo(anchor)).Take(teams[i].Length).ToArray();
            for (var member = 0; member < slots.Length; member++)
            {
                available.Remove(slots[member]);
                yield return (teams[i][member], slots[member]);
            }
        }
    }

    private Vector2[] FindTeamCenters(int count)
    {
        var bounds = GetMapBoundry().Grow(-SpawnClearance);
        if (count == 3 && Mathf.Min(bounds.Size.X, bounds.Size.Y) > 4 * SpawnSpacing)
            return FindThreeTeamCenters(bounds.Grow(-SpawnSpacing));

        var centers = new Vector2[count];
        centers[0] = _spawnPositions[0];
        if (count == 1) return centers;

        // Seed each team as far as possible from its nearest existing center.
        var nearest = new float[_spawnPositions.Length];
        System.Array.Fill(nearest, float.PositiveInfinity);
        for (var team = 1; team < count; team++)
        {
            var farthest = 0;
            for (var i = 0; i < _spawnPositions.Length; i++)
            {
                nearest[i] = Math.Min(nearest[i], _spawnPositions[i].DistanceSquaredTo(centers[team - 1]));
                if (nearest[i] > nearest[farthest]) farthest = i;
            }
            centers[team] = _spawnPositions[farthest];
        }

        // Move each center toward the middle of its share of the playable ground.
        for (var pass = 0; pass < 4; pass++)
        {
            var sums = new Vector2[count];
            var sizes = new int[count];
            foreach (var point in _spawnPositions)
            {
                var closest = 0;
                for (var team = 1; team < count; team++)
                    if (point.DistanceSquaredTo(centers[team]) < point.DistanceSquaredTo(centers[closest])) closest = team;
                sums[closest] += point;
                sizes[closest]++;
            }
            for (var team = 0; team < count; team++)
                if (sizes[team] > 0) centers[team] = sums[team] / sizes[team];
        }

        // Shift the whole formation together so later rounds can use different ground
        // without changing the target separation. Keep half the outer margin for squads.
        var formation = new Rect2(centers[0], Vector2.Zero);
        foreach (var center in centers) formation = formation.Expand(center);
        var minOffset = bounds.Position - formation.Position;
        var maxOffset = bounds.End - formation.End;
        var offset = new Vector2(
            Mathf.Lerp(minOffset.X, maxOffset.X, GameplayRandom.Shared.NextSingle()),
            Mathf.Lerp(minOffset.Y, maxOffset.Y, GameplayRandom.Shared.NextSingle())) * 0.5f;
        for (var team = 0; team < count; team++) centers[team] += offset;
        return centers;
    }

    private static Vector2[] FindThreeTeamCenters(Rect2 bounds)
    {
        // Fit an equilateral triangle with its base along the longer arena axis.
        var horizontal = bounds.Size.X >= bounds.Size.Y;
        var baseAxis = horizontal ? Vector2.Right : Vector2.Down;
        var heightAxis = horizontal ? Vector2.Down : Vector2.Right;
        var baseLength = horizontal ? bounds.Size.X : bounds.Size.Y;
        var height = horizontal ? bounds.Size.Y : bounds.Size.X;
        var heightRatio = Mathf.Sqrt(3f) / 2f;
        var side = Mathf.Min(baseLength, height / heightRatio);

        var centerOffset = (GameplayRandom.Shared.NextSingle() - 0.5f) * (baseLength - side) / 2f;
        var center = bounds.GetCenter() + baseAxis * centerOffset;
        var halfBase = baseAxis * (side / 2f);
        var halfHeight = heightAxis * (side * heightRatio / 2f);
        if (GameplayRandom.Shared.Next(2) == 0) halfHeight = -halfHeight;
        return [center - halfHeight - halfBase, center - halfHeight + halfBase, center + halfHeight];
    }

    internal void RespawnPlayers()
    {
        foreach (var (player, position) in AssignTeamSpawns(_currentCharacters.Values, p => p.TeamId))
            player.GlobalPosition = position;
    }

    [Rpc]
    public void SyncPlayerName(long id, string name)
    {
        var player = GetPlayerCharacter(id);
        player.PlayerName = name;
    }

    public PlayerCharacter GetPlayerCharacter(long id)
    {
        return _currentCharacters.GetValueOrDefault(id);
    }

    public IList<PlayerCharacter> GetPlayers()
    {
        return this._currentCharacters.Values.ToList();
    }

    public void LeaveGame(long playerId)
    {
        if (_leaving) return;
        _leaving = true;
        if (Multiplayer.IsServer())
        {
            _network.CloseServer();
            return;
        }

        _network.DeleteClient();
        SceneManager.Instance.LeaveGame();
    }
}
