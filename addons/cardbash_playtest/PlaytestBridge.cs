#if TOOLS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using CardBase.Scripts;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Cards;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Playtesting;

// Compiled only for editor development builds; activation also requires a flag and token.
public partial class PlaytestBridge : Node
{
    private const int MaxRequestBytes = 65536;
    private readonly TcpServer _server = new();
    private readonly List<Connection> _connections = new();
    private readonly Queue<object> _events = new();
    private readonly HashSet<string> _heldActions = new();
    private SceneManager _main;
    private string _token;
    private string _artifactDirectory;
    private bool _stopping;
    private bool _commandRunning;
    private static PlaytestBridge _active;
    private Vector2? _aimPosition;
    private bool _aimInWorldSpace;
    private static bool holdNextLoadAck;
    private static bool holdNextAuthAck;
    internal static bool ConsumeAuthHold()
    {
        bool held = holdNextAuthAck;
        holdNextAuthAck = false;
        return held;
    }

    // Synthetic viewport events do not update the OS pointer used by GetGlobalMousePosition.
    // Keep a virtual pointer for bridge instances, including headless and unfocused clients.
    public static bool TryGetAimPosition(out Vector2 position)
    {
        position = default;
        if (_active?._aimPosition is not Vector2 aim) return false;
        position = _active._aimInWorldSpace ? aim : _active.GetViewport().GetCanvasTransform().AffineInverse() * aim;
        return true;
    }

    internal static bool ConsumeLoadHold()
    {
        bool held = holdNextLoadAck;
        holdNextLoadAck = false;
        return held;
    }

    private sealed class Connection
    {
        public StreamPeerTcp Peer;
        public readonly List<byte> Input = new();
        public byte[] Output;
        public int Sent;
        public bool Running;
        public ulong Created = Time.GetTicksMsec();
    }

    public static void Attach(SceneManager main)
    {
        var argument = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--playtest-port="));
        if (argument == null || Engine.IsEditorHint()) return;
        var token = OS.GetEnvironment("CARDBASH_PLAYTEST_TOKEN");
        var artifacts = OS.GetEnvironment("CARDBASH_PLAYTEST_ARTIFACTS");
        if (!int.TryParse(argument.Split('=', 2)[1], out var port) || port < 1024 || port > 65535
            || token.Length < 32 || !Path.IsPathFullyQualified(artifacts))
        {
            GD.PushError("Playtest bridge requires a valid port, token, and absolute artifact directory.");
            return;
        }
        var bridge = new PlaytestBridge
        {
            Name = "PlaytestBridge", _main = main, _token = token, _artifactDirectory = artifacts,
            ProcessMode = ProcessModeEnum.Always,
        };
        var error = bridge._server.Listen((ushort)port, "127.0.0.1");
        if (error != Error.Ok)
        {
            GD.PushError($"Playtest bridge could not listen on port {port}: {error}");
            bridge._server.Dispose();
            bridge.Free();
            return;
        }
        bridge._controlled = OS.GetCmdlineUserArgs().Contains("--controlled");
        if (bridge._controlled) bridge.ProcessPriority = 10000;
        if (int.TryParse(OS.GetEnvironment("CARDBASH_EPISODE_SEED"), out var seed))
        {
            GameplayRandom.Episode = new Random(seed);
            GD.Seed((ulong)seed);
        }
        main.AddChild(bridge);
        _active = bridge;
        EventBus.Instance.EventTraceEventHandler += bridge.RecordEvent;
        GD.Print($"PLAYTEST_READY port={port}");
    }

    private readonly List<ulong> tickTimes = new();
    private ulong tickStart;
    private int peakEntities;
    private bool measuring;

    private void StartTick() => tickStart = Time.GetTicksUsec();

    public override void _PhysicsProcess(double delta)
    {
        TrialTick();
        if (!measuring || tickStart == 0) return;
        tickTimes.Add(Time.GetTicksUsec() - tickStart);
        peakEntities = Math.Max(peakEntities, Game?.AbilitySpawner?.SpawnRoot.GetChildCount() ?? 0);
    }

    public override void _Process(double delta)
    {
        if (_controlled) FinishFrame();
        if (_server.IsConnectionAvailable())
        {
            var peer = _server.TakeConnection();
            if (_connections.Count >= 8) { peer.DisconnectFromHost(); peer.Dispose(); }
            else _connections.Add(new Connection { Peer = peer });
        }
        foreach (var connection in _connections.ToArray())
        {
            connection.Peer.Poll();
            if (connection.Peer.GetStatus() != StreamPeerTcp.Status.Connected
                || Time.GetTicksMsec() - connection.Created > 20000)
            {
                Close(connection);
                continue;
            }
            if (connection.Output != null)
            {
                var result = connection.Peer.PutPartialData(connection.Output.AsSpan(connection.Sent).ToArray());
                connection.Sent += (int)result[1];
                if ((Error)(int)result[0] != Error.Ok || connection.Sent == connection.Output.Length)
                    Close(connection);
                continue;
            }
            if (connection.Running) continue;
            var available = connection.Peer.GetAvailableBytes();
            if (available <= 0) continue;
            if (connection.Input.Count + available > MaxRequestBytes) { Close(connection); continue; }
            var data = connection.Peer.GetData(available);
            if ((Error)(int)data[0] != Error.Ok) { Close(connection); continue; }
            connection.Input.AddRange((byte[])data[1]);
            var newline = connection.Input.IndexOf((byte)'\n');
            if (newline < 0) continue;
            connection.Running = true;
            _ = Respond(connection, Encoding.UTF8.GetString(connection.Input.ToArray(), 0, newline));
        }
    }

    private async Task Respond(Connection connection, string request)
    {
        var ownsCommand = false;
        object response;
        try
        {
            using var document = JsonDocument.Parse(request);
            var root = document.RootElement;
            Require(Text(root, "token") == _token, "Invalid playtest token.");
            Require(!_commandRunning, "Another playtest command is running; retry after it completes.");
            _commandRunning = ownsCommand = true;
            var args = root.TryGetProperty("arguments", out var value) ? value : default;
            var command = Text(root, "command");
            var result = _controlled && command != "ping" ? await Control(command, args) : await Execute(command, args);
            response = new { ok = true, result };
        }
        catch (Exception error)
        {
            response = new { ok = false, error = error.Message };
        }
        finally
        {
            if (ownsCommand) _commandRunning = false;
        }
        connection.Output = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response) + "\n");
    }

    private async Task<object> Execute(string command, JsonElement args)
    {
        switch (command)
        {
            case "bot": return BeginTrial(args);
            case "progress": return bot != null ? (object)new { done = false } : new { done = true, elapsed, inputs, samples, hits, effects, decisions, overflow };
            case "ping": return new { version = 1, hz = Engine.PhysicsTicksPerSecond, build = GetType().Module.ModuleVersionId, features = _controlled ? "wall-v1" : "live", pid = OS.GetProcessId(), user_data = OS.GetUserDataDir() };
            case "state":
                if (!args.TryGetProperty("measure_ticks", out var measure)) return Snapshot();
                if (measure.GetBoolean())
                {
                    Require(!measuring, "Already measuring ticks.");
                    ProcessPhysicsPriority = 10000;
                    tickTimes.Clear();
                    tickStart = 0;
                    peakEntities = 0;
                    measuring = true;
                    GetTree().PhysicsFrame += StartTick;
                    return Snapshot();
                }
                Require(measuring && tickTimes.Count > 0, "No ticks recorded.");
                GetTree().PhysicsFrame -= StartTick;
                measuring = false;
                tickTimes.Sort();
                return new { ticks = tickTimes.Count, peakEntities,
                    mean_ms = tickTimes.Average(t => (double)t) / 1000,
                    p95_ms = tickTimes[(int)Math.Ceiling(.95 * tickTimes.Count) - 1] / 1000.0 };
            case "catalog":
                return GlobalCardManager.Instance.AbilityCards.Values.Cast<Card>()
                    .Concat(GlobalCardManager.Instance.ItemCards.Values)
                    .Select(c => new { guid = c.EffectGUID, name = c.DisplayName, type = c.CardType.ToString() }).ToArray();
            case "tree":
                return Walk(_main, Integer(args, "depth", 5, 0, 12)).Take(500).Select(NodeInfo).ToArray();
            case "events": return _events.ToArray();
            case "wait":
                await Frames(Integer(args, "frames", 1, 1, 600));
                return Snapshot();
            case "host":
            case "online":
            case "join":
                Require(Game == null && Lobby == null, "Leave the current session before hosting or joining.");
                Network.LocalUsername = Text(args, "username", command == "host" ? "Playtest host" : "Playtest client");
                var port = Integer(args, "port", 18080, 1024, 65535);
                if (command == "host") Require(Network.StartHost(port), Network.Notice);
                else Require(Network.StartClient("127.0.0.1", port, Text(args, "invite"), command == "online"), Network.Notice);
                await Until(() => Network.Role == SessionRole.None || Network.Multiplayer.MultiplayerPeer?.GetConnectionStatus()
                    == MultiplayerPeer.ConnectionStatus.Connected && Network.CurrentPlayers.ContainsKey(Multiplayer.GetUniqueId())
                    && !(Lobby.Get("notReadyButton").AsGodotObject() as BaseButton).Disabled, 14000);
                Require(Network.Role != SessionRole.None, "Connection refused.");
                return command == "host" ? new { invite = Network.LocalInvite, state = Snapshot() } : Snapshot();
            case "hold_auth_ack":
                Require(Network.Role == SessionRole.None, "Requires a disconnected instance.");
                holdNextAuthAck = true;
                return Snapshot();
            case "hold_load_ack":
                Require(Network.Role is SessionRole.LanClient or SessionRole.OnlineClient, "Requires a connected guest.");
                holdNextLoadAck = true;
                return Snapshot();
            case "request_settings":
                Require(Lobby != null, "Requires a lobby.");
                var proposed = JsonSerializer.Deserialize<GameModeSettings>(JsonSerializer.Serialize(Network.Settings));
                proposed.PointsToWin = args.GetProperty("points").GetInt32();
                Network.Edit(JsonSerializer.Serialize(proposed), args.TryGetProperty("start", out var start) && start.GetBoolean());
                await Frames(3);
                return Snapshot();
            case "prepare_player":
                Require(Lobby != null, "Player preparation requires a lobby.");
                Require(Network.CurrentPlayers.ContainsKey(Multiplayer.GetUniqueId()), "Local player has not connected yet.");
                var catalog = GlobalCardManager.Instance;
                int deckIndex;
                if (args.TryGetProperty("saved_deck_guid", out var saved))
                {
                    deckIndex = catalog.Decks.ToList().FindIndex(d => d.GUID == saved.GetString());
                    Require(deckIndex >= 0, "Saved deck was not loaded.");
                }
                else
                {
                    deckIndex = catalog.Decks.Count;
                    catalog.Decks.Add(CreatePlaytestDeck(args));
                }
                var team = Integer(args, "team", Multiplayer.IsServer() ? 0 : 1, 0, ColorPlate.Colors.Count - 1);
                Lobby.update_ui();
                Lobby.Call("_on_deck_selected", deckIndex);
                Lobby.Call("_on_team_selected", team);
                Lobby.Call("_on_not_ready_pressed");
                await Frames(3);
                return Snapshot();
            case "start_match":
                Require(Lobby != null && Network.IsOwner, "Only the lobby owner can start a match.");
                Require(Network.CurrentPlayers.Count > 0 && Network.CurrentPlayers.Values.All(p => p.IsReady && p.SelectedDeck != null),
                    "Every player must prepare a deck and be ready.");
                var fields = Lobby.Get("gameSettingFields").AsGodotArray<LineEdit>();
                fields[0].Text = Integer(args, "cards_per_round", 1, 1, 20).ToString();
                if (args.TryGetProperty("escalating_draft", out var escalating))
                    Lobby.EscalatingToggle.ButtonPressed = escalating.GetBoolean();
                if (args.TryGetProperty("points_to_win", out _))
                    fields[1].Text = Integer(args, "points_to_win", 100, 1, 1000).ToString();
                if (args.TryGetProperty("friendly_fire", out var friendlyFire))
                    ((CheckBox)Lobby.Get("friendlyFireToggle").AsGodotObject()).ButtonPressed = friendlyFire.GetBoolean();
                if (args.TryGetProperty("chaos_draft", out var chaosDraft))
                    Lobby.Get("chaosModeToggle").As<CheckBox>().ButtonPressed = chaosDraft.GetBoolean();
                if (args.TryGetProperty("arena_preview", out var arenaPreview))
                    Lobby.Get("arenaPreviewToggle").As<CheckBox>().ButtonPressed = arenaPreview.GetBoolean();
                if (args.TryGetProperty("arena_delay", out _))
                    fields[4].Text = Integer(args, "arena_delay", 120, 0, 3600).ToString();
                if (args.TryGetProperty("arena_speed", out _))
                    fields[5].Text = Integer(args, "arena_speed", 35, 1, 5000).ToString();
                Lobby.Call("_on_start_pressed");
                await Until(() => Game?.GetPlayerCharacter(Multiplayer.GetUniqueId())?.HealthComponent?.MaxHealth > 0);
                return Snapshot();
            case "fail_next_pick":
                Require(Game?.Phase == MatchPhase.Draft && Multiplayer.IsServer(), "Requires a draft on the host.");
                var target = Game.GetPlayerCharacter(args.GetProperty("player_id").GetInt64());
                var original = target?.Deck.Cards.Keys.SingleOrDefault(c => c.EffectGUID == Text(args, "guid"));
                Require(original != null, "Card is missing from the player's deck.");
                var failing = new FaultingPick { Original = original, EffectGUID = original.EffectGUID,
                    DisplayName = original.DisplayName, CardType = original.CardType };
                var originalCount = target.Deck.Cards[original];
                target.Deck.Cards.Remove(original);
                target.Deck.Cards.Add(failing, originalCount);
                return Snapshot();
            case "combat_metrics":
                Require(Game != null && Multiplayer.IsServer(), "Requires a running host.");
                return Game.GetPlayers().Select(player => new
                {
                    player.PlayerId, player.ItemManagerComponent.BeforeMelee, player.ItemManagerComponent.DiedBeforeMelee,
                    player.ItemManagerComponent.MeleeContact, player.ItemManagerComponent.Casts
                }).ToArray();
            case "choose_card":
                Require(Game != null, "No match is running.");
                var guid = Text(args, "guid");
                if (args.TryGetProperty("stale", out var stale) && stale.GetBoolean())
                {
                    Game.CardSystem.RpcId(1, "ReceivePick", -1, guid, "");
                    await Frames(3);
                    return Snapshot();
                }
                var cardBox = Game.Hud.Get("_cardBox").AsGodotObject() as Control;
                var template = Walk(cardBox, 8).OfType<CardTemplate>()
                    .FirstOrDefault(c => c.IsVisibleInTree() && c.Card?.EffectGUID == guid && !c.IsQueuedForDeletion());
                Require(template != null, "That card is not in the visible hand.");
                template.EmitSignal(CardTemplate.SignalName.CardClicked, template.Card);
                if (args.TryGetProperty("target", out var binding)) Game.CardSystem.SubmitPick(guid, binding.GetString());
                else Game.Hud.Call("_on_card_lock_pressed");
                await Frames(3);
                return Snapshot();
            case "input":
                var actions = args.TryGetProperty("actions", out var actionArgs)
                    ? actionArgs.EnumerateArray().Select(a => a.GetString()).ToArray() : Array.Empty<string>();
                Require(actions.Length <= 16 && actions.All(a => a != null && InputMap.HasAction(a)), "Unknown input action.");
                var frames = Integer(args, "frames", 1, 1, 300);
                if (args.TryGetProperty("aim", out var aim))
                {
                    var point = Point(aim);
                    var space = Text(args, "aim_space", "viewport");
                    Require(space is "world" or "viewport", "aim_space must be world or viewport.");
                    _aimPosition = point;
                    _aimInWorldSpace = space == "world";
                    if (_aimInWorldSpace) point = GetViewport().GetCanvasTransform() * point;
                    GetViewport().PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
                }
                try
                {
                    foreach (var action in actions) SetAction(action, true);
                    await Frames(frames);
                }
                finally { ReleaseActions(); }
                await Frames(2);
                return Snapshot();
            case "hud":
                Require(Game != null, "Requires a match.");
                var inspect = args.TryGetProperty("inspect_damage", out var inspectArg) && inspectArg.GetBoolean();
                var ui = Game.Hud.GetNode<PlayerUi>("PlayerUi");
                var slotFrames = ui.Get("_abilityFrames").AsGodotArray<AbilityFrame>();
                var icons = Game.Hud.Get("_itemContainer").AsGodotObject() as Container;
                var reroll = Game.Hud.GetNode<ButtonPrefab>("DrawUi/VBoxContainer/CardReroll");
                return new
                {
                    target = Game.GetPlayerCharacter(Multiplayer.GetUniqueId()).GetCameraTarget().PlayerId,
                    cameras = Walk(Game, 5).OfType<Camera2D>().Count(),
                    hud_count = Walk(Game, 2).OfType<Hud>().Count(),
                    reroll_text = reroll.GetNode<Label>("Label").Text,
                    reroll_enabled = !reroll.Disabled,
                    death_recap = Game.Hud.VisibleDeathRecap,
                    free_reroll = Game.CardSystem.HasFreeReroll,
                    arena_rule = Game.Hud.GetNodeOrNull<Label>("ArenaRule") is { Visible: true } rule ? rule.Text : null,
                    reward_pending = Game.Hud.GetNode<Label>("RewardPendingCount") is { Visible: true } pending ? pending.Text : null,
                    reward_title = Walk(Game.Hud.GetNodeOrNull("RoundRewardOffer"), 4).OfType<Label>().FirstOrDefault()?.Text,
                    reward_offer = Walk(Game.Hud.GetNodeOrNull("RoundRewardOffer"), 8)
                        .OfType<Button>().Select(button => new { text = button.Text, enabled = !button.Disabled }).ToArray(),
                    rewards = Walk(Game.Hud.FindChild("RoundRewards", true, false), 3).OfType<RewardSlot>()
                        .Select(n => new { name = n.TooltipText, stacks = n.GetNodeOrNull<Label>("StackCount")?.Text, details = n.EffectDetails }).ToArray(),
                    combo_hints = Walk(Game.Hud.GetNode("ComboPreview"), 5).OfType<Label>()
                        .Where(label => label.IsVisibleInTree()).Select(label => label.Text).ToArray(),
                    teammate_indicators = Game.Hud.GetNode<TeammateIndicators>("TeammateIndicators").Markers
                        .Select(marker => new { id = marker.PlayerId, position = Vec(marker.Position), direction = Vec(marker.Direction) }).ToArray(),
                    combo_confirmations = Game.Hud.ComboConfirmationCount,
                    last_combo = Game.Hud.LastComboConfirmation,
                    slot_cooldowns = slotFrames.Select(frame =>
                    {
                        var number = frame.Get("_cdNumber").AsGodotObject() as Label;
                        return number.IsVisibleInTree() ? number.Text : null;
                    }).ToArray(),
                    items = icons.GetChildren().OfType<TextureRect>().Where(n => !n.IsQueuedForDeletion())
                        .Select(n => new { icon = n.Texture?.ResourcePath, name = n.TooltipText, disabled = n.Modulate == Colors.Gray,
                            stacks = n.GetNodeOrNull<Label>("StackCount")?.Text,
                            details = (n as InventoryItemSlot)?.EffectDetails, charge = (n as InventoryItemSlot)?.ChargeText,
                            center = Vec(n.GetGlobalRect().GetCenter()), hovered = n == GetViewport().GuiGetHoveredControl() }).ToArray(),
                    milestones = Game.Hud.GetNode<HBoxContainer>("StatMilestones").GetChildren()
                        .OfType<TextureRect>().Select(icon => icon.TooltipText).ToArray(),
                    projectile_scales = Game.AbilitySpawner.SpawnRoot.GetChildren().OfType<Projectile>()
                        .Select(shot => shot.Scale.X).ToArray(),
                    speed = (ui.Get("statOverviewContainer").AsGodotObject() as Container)?
                        .GetChild<StatOverviewElement>(3).Get("_value").AsGodotObject() is Label speedLabel ? speedLabel.Text : null,
                    slot_details = slotFrames.Select(f => f.Details(inspect)).ToArray(),
                    offers = Walk(Game.Hud.Get("_cardBox").AsGodotObject() as Control, 8).OfType<CardTemplate>()
                        .Where(c => !c.IsQueuedForDeletion() && c.Card != null)
                        .ToDictionary(c => c.Card.EffectGUID, c => c.Details(inspect)),
                    slots = slotFrames.Select(f => (f.Get("_abilityIcon").AsGodotObject() as TextureRect).Texture?.ResourcePath).ToArray(),
                    armor = ui.Get("statOverviewContainer").AsGodotObject() is Container stats
                        ? (stats.GetChild<StatOverviewElement>(0).Get("_value").AsGodotObject() as Label)?.Text : null,
                };
            case "redisplay_rewards":
                Require(Multiplayer.IsServer() && Game?.Phase == MatchPhase.Rewards, "Requires the host reward phase.");
                Game.RoundRewards.RevealOffers();
                await Frames(3);
                return Snapshot();
            case "choose_reward":
                var offer = Game?.Hud.GetNodeOrNull("RoundRewardOffer");
                Require(offer != null, "No pending round reward.");
                var rewardButtons = Walk(offer, 8).OfType<Button>().ToArray();
                var rewardChoice = Integer(args, "choice", 0, 0, rewardButtons.Length - 1);
                Require(!rewardButtons[rewardChoice].Disabled, "Reward choice is disabled.");
                var chosenButton = rewardButtons[rewardChoice];
                chosenButton.EmitSignal(BaseButton.SignalName.Pressed);
                if (args.TryGetProperty("repeat_submission", out var repeat) && repeat.GetBoolean())
                    chosenButton.EmitSignal(BaseButton.SignalName.Pressed);
                await Frames(3);
                return Snapshot();
            case "swap_ability":
                Require(Game?.Phase == MatchPhase.Combat, "Requires combat.");
                var loadout = Game.GetPlayerCharacter(Multiplayer.GetUniqueId()).AbilityComponent;
                var revision = loadout.LoadoutRevision;
                var previousState = new Vector3[AbilityComponent.SlotCount];
                foreach (var ability in loadout.GetNetAbilities())
                    previousState[ability.Index] = new Vector3(ability.Cooldowns.X, ability.Stacks.X, ability.Charge);
                loadout.SwapAbilities(Integer(args, "target", 1, 1, AbilityComponent.SlotCount) - 1,
                    Integer(args, "source", 1, 1, AbilityComponent.SlotCount) - 1);
                await Until(() => revision != loadout.LoadoutRevision);
                if (args.TryGetProperty("replay_previous", out var replay) && replay.GetBoolean())
                    loadout.Call("UpdateRuntimeState", revision, previousState);
                return Snapshot();
            case "eliminate_players":
                Require(Game?.Phase == MatchPhase.Combat && Multiplayer.IsServer(), "Requires combat on the host.");
                var targets = args.GetProperty("players").EnumerateArray()
                    .Select(id => Game.GetPlayerCharacter(id.GetInt64())).ToArray();
                Require(targets.Length > 0 && targets.All(p => p?.IsTargetable == true), "Expected living players.");
                PlayerCharacter killer = null;
                if (args.TryGetProperty("killer_id", out var killerId))
                {
                    killer = Game.GetPlayerCharacter(killerId.GetInt64());
                    Require(killer?.IsTargetable == true, "Expected a living killer.");
                }
                foreach (var targetPlayer in targets)
                    targetPlayer.HealthComponent.ApplyTrueDamage(targetPlayer.HealthComponent.CurrentHealth, killer);
                return Snapshot();
            case "arena":
                Require(Game != null, "Requires a match.");
                await Frames(1);
                if (args.TryGetProperty("passage", out var passage))
                {
                    Require(Multiplayer.IsServer(), "Passage fixtures require the host.");
                    var center = Point(passage);
                    foreach (var side in new[] { -1, 1 })
                    {
                        var wall = new StaticBody2D { Position = center + Vector2.Down * (32 * side) };
                        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(70, 16) } });
                        Game.AddChild(wall);
                    }
                }
                var bounds = Game.GetMapBoundry();
                var area = Game.GetNode<BattleRoyaleArea>(nameof(BattleRoyaleArea));
                var camera = GetViewport().GetCamera2D();
                return new
                {
                    centers = Game.AbilitySpawner.SpawnRoot.GetChildren().OfType<AbilityVolume>()
                        .Select(v => Vec(v.GlobalPosition)).ToArray(),
                    outlines = Game.AbilitySpawner.SpawnRoot.GetChildren().OfType<AbilityVolume>()
                        .SelectMany(v => v.GetChildren().OfType<Polygon2D>())
                        .Select(poly => poly.Polygon.Select(point => point.Length()).DefaultIfEmpty().Max()).ToArray(),
                    bounds = new[] { bounds.Position.X, bounds.Position.Y, bounds.End.X, bounds.End.Y },
                    camera = new[] { camera.LimitLeft, camera.LimitTop, camera.LimitRight, camera.LimitBottom },
                    area = new[] { area.MapPosition.X, area.MapPosition.Y, area.MapPosition.X + area.MapSize.X,
                        area.MapPosition.Y + area.MapSize.Y },
                    delay = area.StartDelaySeconds,
                    shrinking = area.IsShrinking,
                    preview = area.ShowsPreview,
                    countdown = Game.Hud.GetNode<Label>("ArenaCountdown") is { Visible: true } countdown ? countdown.Text : null,
                    hazard = area.GetNode<ColorRect>("HazardOverlay").Visible,
                    center = Vec(area.CurrentCenter), radius = area.CurrentRadius, final_radius = area.FinalRadius,
                    obstructed = Game.GetPlayers().Where(p => p.TestMove(p.GlobalTransform, Vector2.Zero,
                        recoveryAsCollision: true)).Select(p => p.PlayerId).ToArray()
                };
            case "equip_build":
                Require(Game?.Phase == MatchPhase.Combat && Multiplayer.IsServer(), "Requires combat on the host.");
                var character = Game.GetPlayerCharacter(args.GetProperty("player_id").GetInt64());
                var fixtureItems = args.GetProperty("items").EnumerateArray().Select(id =>
                {
                    var card = FindCard(id.GetString());
                    Require(card is ItemCard, "Expected an item from the match catalog.");
                    return (CardBase.Scripts.Items.Item)CardBase.Scripts.Items.ItemManager.Create(card.EffectGUID);
                }).ToArray();
                Require(character != null && fixtureItems.Length <= 100, "Expected a player and up to 100 fixture items.");
                if (args.TryGetProperty("companion", out var extraCard) && extraCard.ValueKind == JsonValueKind.String)
                {
                    var abilityId = extraCard.GetString();
                    var slots = character.AbilityComponent;
                    Require(slots.Abilities.Count == 1 && slots.Abilities[0].GUID != abilityId &&
                        FindCard(abilityId) is AbilityCard, "Expected a distinct companion ability.");
                    int level = slots.Abilities[0].UpdateCounter;
                    for (int i = 0; i <= level; i++)
                        Require(slots.AddUpdateAbility(abilityId), "Cannot equip companion.");
                    slots.Abilities[1].BeginCombat();
                }
                foreach (var addition in fixtureItems)
                {
                    var inventoryComponent = character.ItemManagerComponent;
                    if (args.TryGetProperty("companion", out _) && ItemManagerComponent.Targeted(addition.GUID))
                    {
                        var owned = character.AbilityComponent.Abilities.Values.Select(a => a.GUID);
                        var targetId = inventoryComponent.Choices(addition.GUID, owned).FirstOrDefault();
                        Require(targetId != null, "No compatible binding for fixture item.");
                        inventoryComponent.BindStrike(addition.GUID, targetId);
                    }
                    inventoryComponent.AddNewItem(addition);
                }
                return Snapshot();
            case "draft_rates":
                Require(Game != null && Multiplayer.IsServer(), "Requires a match host.");
                return Game.CardSystem.Offers.Select(pair => new
                {
                    guid = pair.Key, offered = pair.Value,
                    picked = Game.CardSystem.Selections.GetValueOrDefault(pair.Key)
                }).ToArray();
            case "change_item":
                Require(Game?.Phase == MatchPhase.Combat && Multiplayer.IsServer(), "Requires combat on the host.");
                var inventory = Game.GetPlayerCharacter(args.GetProperty("player_id").GetInt64())?.ItemManagerComponent;
                var item = inventory?.Items.SingleOrDefault(i => i.GUID == Text(args, "guid"));
                Require(item != null, "Expected one matching item.");
                switch (Text(args, "action"))
                {
                    case "disable": inventory.TemporaryDisableItem(item.InstanceGuid); break;
                    case "enable": inventory.TemporaryEnableItem(item.InstanceGuid); break;
                    case "remove": inventory.RemoveItem(item); break;
                    default: throw new ArgumentException("Expected disable, enable or remove.");
                }
                return Snapshot();
            case "place_player":
                Require(Game != null && Multiplayer.IsServer(), "Only the match host can place players for a test.");
                var playerId = args.GetProperty("player_id").GetInt64();
                var player = Game.GetPlayerCharacter(playerId);
                Require(player != null && player.TryGetComponent<MoveComponent>(out _), "Player has not spawned.");
                player.TryGetComponent<MoveComponent>(out var movement);
                var destination = Point(args.GetProperty("position"));
                // Apply on the next physics tick; a render-frame tween can clear
                // its final position before headless physics observes it.
                movement.RequestReposition(destination, 0);
                await Until(() => player.GlobalPosition.DistanceTo(destination) < 1);
                await Frames(2);
                return Snapshot();
            case "click":
                var position = Point(args.GetProperty("position"));
                GetViewport().PushInput(new InputEventMouseMotion { Position = position, GlobalPosition = position }, true);
                GetViewport().PushInput(new InputEventMouseButton { Position = position, GlobalPosition = position,
                    ButtonIndex = MouseButton.Left, ButtonMask = MouseButtonMask.Left, Pressed = true }, true);
                await Frames(1);
                GetViewport().PushInput(new InputEventMouseButton { Position = position, GlobalPosition = position,
                    ButtonIndex = MouseButton.Left, Pressed = false }, true);
                await Frames(2);
                return Snapshot();
            case "screenshot":
                Require(DisplayServer.GetName() != "headless", "Screenshots require a rendered instance; launch with headless=false.");
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using (var image = GetViewport().GetTexture().GetImage())
                {
                    var width = Integer(args, "max_width", 1280, 320, 1920);
                    if (image.GetWidth() > width)
                        image.Resize(width, Math.Max(1, image.GetHeight() * width / image.GetWidth()));
                    Directory.CreateDirectory(_artifactDirectory);
                    var path = Path.Combine(_artifactDirectory, $"frame-{Time.GetTicksUsec()}.png");
                    Require(image.SavePng(path) == Error.Ok, "Could not save screenshot.");
                    return new { path, width = image.GetWidth(), height = image.GetHeight() };
                }
            case "leave":
                ReleaseActions();
                _aimPosition = null;
                if (Game != null) Game.LeaveGame(Multiplayer.GetUniqueId());
                else if (Lobby != null) Lobby.Call("_on_back_pressed");
                await Until(() => Game == null && Lobby == null);
                return Snapshot();
            default: throw new ArgumentException($"Unknown playtest command: {command}");
        }
    }

    private NetworkManager Network => _main.GetNode<NetworkManager>("NetworkManager");
    private GameManager Game => _main.GetNodeOrNull<GameManager>("Game");
    private LobbyManager Lobby => _main.GetNodeOrNull<LobbyManager>("LobbyScreen");

    private object Snapshot()
    {
        var game = Game;
        var peer = Network.Multiplayer.MultiplayerPeer;
        var connected = peer?.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;
        var cardBox = game?.Hud.Get("_cardBox").AsGodotObject() as Control;
        return new
        {
            owner = Network.OwnerPeerId, generation = Network.Generation,
            settings = Network.Settings, session_phase = Network.Phase.ToString(), notice = Network.Notice,
            stage = game != null ? "game" : Lobby != null ? "lobby" : "menu",
            peer_id = connected ? Multiplayer.GetUniqueId() : 0,
            is_server = connected && Multiplayer.IsServer(),
            connection = peer?.GetConnectionStatus().ToString() ?? "Disconnected",
            allocated_bytes = GC.GetAllocatedBytesForCurrentThread(),
            physics_frame = Engine.GetPhysicsFrames(), fps = Engine.GetFramesPerSecond(),
            physics_ms = Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess)*1000,
            entities = game?.AbilitySpawner?.SpawnRoot.GetChildCount(),
            projectiles = game?.AbilitySpawner?.SpawnRoot.GetChildren().OfType<Projectile>().Count(),
            shots = game?.AbilitySpawner?.SpawnRoot.GetChildren().OfType<Projectile>().Select(s => new
            {
                owner = (s.Caster as PlayerCharacter)?.PlayerId, s.BaseDurability, s.SpawnDurability, s.Durability,
                size = s.Scale.X, strength = s.CastEffects?.Path.Strength, s.RemainingReach, speed = s.ShotSpeed
            }).ToArray(),
            viewport = Vec(GetViewport().GetVisibleRect().Size),
            lobby_players = Network.CurrentPlayers.Values.Select(p => new
                { id = p.PlayerId, name = p.Username, team = p.TeamNumber, ready = p.IsReady, deck = p.SelectedDeck?.DisplayName }).ToArray(),
            players = game?.GetPlayers().Where(GodotObject.IsInstanceValid).Select(p => new
            {
                id = p.PlayerId, name = p.PlayerName, team = p.TeamId, position = Vec(p.GlobalPosition),
                velocity = Vec(p.Velocity), health = p.HealthComponent?.CurrentHealth, max_health = p.HealthComponent?.MaxHealth,
                size = p.GetNode<Node2D>("CollisionShape2D").Scale.X,
                visual_size = p.TryGetComponent(out VisualComponent visual) ? visual.Scale.X : 0,
                inventory = p.ItemManagerComponent?.NetItems.Values.Select(i=>i.ItemId).ToArray(),
                chaos = new { p.ItemManagerComponent.Accepted, p.ItemManagerComponent.Peak, p.ItemManagerComponent.Deferred,
                    p.ItemManagerComponent.Cycles, p.ItemManagerComponent.DepthLimit, p.ItemManagerComponent.Exhausted },
                rage = p.ItemManagerComponent?.RageStacks,
                movement_speed = p.StatBlock?.GetStat(StatType.MovementSpeed),
                armor = p.StatBlock?.GetStat(StatType.Armor),
                energy_shield = p.StatBlock?.GetStat(StatType.EnergyShield),
                crit_chance = p.StatBlock?.GetStat(StatType.CritChance),
                ailment_chance = p.StatBlock?.GetStat(StatType.GlobalAilmentChance),
                fire_bonus = p.StatBlock?.GetStat(StatType.DmgFireBonus),
                deck = p.Deck?.Cards.ToDictionary(pair => pair.Key.EffectGUID, pair => pair.Value.Count),
                reconciliations = p.TryGetComponent(out MovementPredictionComponent prediction) ? prediction.ReconciliationCount : 0,
                observer_sends = prediction?.ObserverSends ?? 0,
                ring_limits = p.AbilityComponent?.RingContainer?.GetChildren().OfType<Ring>().Select(r => r.MaxStacks).ToArray(),
                targetable = p.IsTargetable, kills = p.Kills, deaths = p.Deaths,
                buffs = Walk(p.BuffManagerComponent, 3).OfType<BuffIconTemplate>().Where(icon => !icon.IsQueuedForDeletion())
                    .Select(icon => new { id = icon.BuffId, stacks = icon.CurrentStack }).ToArray(),
                aim = p.PlayerInput == null ? null : Vec(p.PlayerInput.ClientGlobalMousePosition),
                abilities = p.AbilityComponent == null ? Array.Empty<object>() : (Multiplayer.IsServer()
                    ? p.AbilityComponent.Abilities.Select(a => NetAbility.CreateFromAbility(a.Value, a.Key))
                    : p.AbilityComponent.GetNetAbilities()).Select(a => (object)new
                    { guid = a.GUID, name = GlobalCardManager.Instance.AbilityCards.TryGetValue(a.GUID, out var card)
                            ? card.DisplayName : a.GUID,
                        slot = a.Index + 1, charge = a.Charge, cooldown = a.Cooldowns.X, max_cooldown = a.Cooldowns.Y,
                        stacks = a.Stacks.X, max_stacks = a.Stacks.Y, level = a.SkillLevel }).ToArray(),
            }).ToArray(),
            phase = game?.Phase.ToString(),
            round_label = (game?.Hud.Get("_roundLabel").AsGodotObject() as Label)?.Text,
            scores = game?.ScoreSystem.TeamScores,
            feed = game == null ? Array.Empty<string>() : Walk(game.Hud.GetNode("KillFeed"), 5)
                .OfType<Label>().Select(label => label.Text).ToArray(),
            card_selection_visible = cardBox?.IsVisibleInTree() ?? false,
            hand = cardBox == null ? Array.Empty<object>() : Walk(cardBox, 8).OfType<CardTemplate>()
                .Where(c => !c.IsQueuedForDeletion() && c.Card != null).Select(c => (object)new
                { guid = c.Card.EffectGUID, name = c.Card.DisplayName }).ToArray(),
        };
    }

    private static object NodeInfo(Node node) => new
    {
        path = node.GetPath().ToString(), type = node.GetClass().ToString(),
        visible = node is CanvasItem item ? (bool?)item.IsVisibleInTree() : null,
        text = node switch { Label label => label.Text, Button button => button.Text,
            LineEdit edit when !edit.Secret => edit.Text, _ => null },
        world_position = node is AbilityVolume volume ? Vec(volume.GlobalPosition) : null,
        rect = node is Control control ? new { position = Vec(control.GetGlobalRect().Position), size = Vec(control.Size) } : null,
    };

    private static IEnumerable<Node> Walk(Node node, int depth)
    {
        if (node == null) yield break;
        yield return node;
        if (depth <= 0) yield break;
        foreach (var child in node.GetChildren())
            foreach (var descendant in Walk(child, depth - 1)) yield return descendant;
    }

    private static Deck CreatePlaytestDeck(JsonElement args)
    {
        var deck = new Deck { DisplayName = "Playtest deck", GUID = Guid.NewGuid().ToString() };
        deck.SetIcon(0);
        var cards = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("cards", out var cardArgs)
            ? cardArgs : default;
        if (cards.ValueKind == JsonValueKind.Undefined)
            deck.Cards.Add(GlobalCardManager.Instance.AbilityCards[AbilityIds.FireballGuid], new Counter(10));
        else
        {
            Require(cards.ValueKind == JsonValueKind.Object, "cards must map card GUIDs to counts.");
            foreach (var entry in cards.EnumerateObject())
            {
                var card = FindCard(entry.Name);
                var count = entry.Value.GetInt32();
                Require(count >= 1 && count <= 100, "Card counts must be between 1 and 100.");
                deck.Cards.Add(card, new Counter(count));
            }
            Require(deck.Cards.Count > 0, "Supply at least one catalog card.");
        }
        return deck;
    }

    private static Card FindCard(string guid)
    {
        if (GlobalCardManager.Instance.AbilityCards.TryGetValue(guid, out var ability)) return ability;
        if (GlobalCardManager.Instance.ItemCards.TryGetValue(guid, out var item)) return item;
        throw new ArgumentException($"Unknown card GUID: {guid}. Use catalog to list cards.");
    }

    private async Task Frames(int count)
    {
        for (var frame = 0; frame < count; frame++)
        {
            Require(!_stopping, "Playtest instance is stopping.");
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }
    }

    private async Task Until(Func<bool> condition, ulong timeoutMs = 8000)
    {
        var deadline = Time.GetTicksMsec() + timeoutMs;
        while (!condition())
        {
            Require(Time.GetTicksMsec() < deadline, "Timed out waiting for game state; inspect state and logs.");
            await Frames(1);
        }
    }

    private void SetAction(string action, bool pressed)
    {
        if (pressed) _heldActions.Add(action); else _heldActions.Remove(action);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = pressed, Strength = pressed ? 1f : 0f });
    }

    private void ReleaseActions()
    {
        foreach (var action in _heldActions.ToArray()) SetAction(action, false);
    }

    private void RecordEvent(object sender, EventBusTraceEventArgs args)
    {
        var score = args.Args as ScoreEventArgs;
        _events.Enqueue(new { time_ms = Time.GetTicksMsec(), bus = args.BusName, name = args.EventName,
            team = score?.TeamId, score = score?.Score });
        while (_events.Count > 200) _events.Dequeue();
    }

    private void Close(Connection connection)
    {
        connection.Peer.DisconnectFromHost();
        connection.Peer.Dispose();
        _connections.Remove(connection);
    }

    public override void _ExitTree()
    {
        if (measuring) GetTree().PhysicsFrame -= StartTick;
        _stopping = true;
        if (_active == this) _active = null;
        ReleaseActions();
        EventBus.Instance.EventTraceEventHandler -= RecordEvent;
        _server.Stop();
        _server.Dispose();
        foreach (var connection in _connections.ToArray()) Close(connection);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string Text(JsonElement args, string key, string fallback = "") =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var value) ? value.GetString() ?? fallback : fallback;

    private static int Integer(JsonElement args, string key, int fallback, int min, int max)
    {
        var number = args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var value) ? value.GetInt32() : fallback;
        Require(number >= min && number <= max, $"{key} must be between {min} and {max}.");
        return number;
    }

    private static Vector2 Point(JsonElement args)
    {
        var x = args.GetProperty("x").GetSingle();
        var y = args.GetProperty("y").GetSingle();
        Require(float.IsFinite(x) && float.IsFinite(y), "Coordinates must be finite.");
        return new Vector2(x, y);
    }

    private static object Vec(Vector2 vector) => new { x = vector.X, y = vector.Y };
}
internal partial class FaultingPick : Card
{
    internal Card Original { get; init; }

    public override bool ApplyEffect(IContext context)
    {
        var deck = ((PlayerContext)context).player.Deck;
        var count = deck.Cards[this];
        deck.Cards.Remove(this);
        deck.Cards.Add(Original, count);
        throw new InvalidOperationException("Simulated draft effect failure");
    }
}
#endif
