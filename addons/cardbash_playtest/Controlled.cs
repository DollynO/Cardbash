#if TOOLS
using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using CardBase.Scripts;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Playtesting;

// Supply only the arena context needed by the production avatar.
internal partial class WallArena : GameManager
{
    public override MatchPhase Phase => MatchPhase.Combat;
    public override Rect2 GetMapBoundry() => new(-500, -300, 1000, 600);
    public override void _Draw()
    {
        DrawRect(new Rect2(100, -200, 20, 400), Colors.SlateGray);
    }

    public override void _EnterTree() { }
    public override void _Ready() { }
    public override void _Process(double delta) { }
    public override void _PhysicsProcess(double delta) { }
}

public partial class PlaytestBridge
{
    private bool _controlled;
    private bool _shutdown;
    private readonly Guid _episode = Guid.NewGuid();
    private PlayerCharacter _avatar;
    private MovementPredictionComponent _movement;
    private MoveComponent _move;
    private int _origin, _tick, _sequence, _remaining, _limit;
    private bool _finishAtThree;
    private TaskCompletionSource<bool> _completion;

    // Late idle after movement and ability processing. Fixed FPS gives one physics pass per idle.
    private void FinishFrame()
    {
        if (_remaining == 0)
        {
            if (_shutdown && _connections.Count == 0) GetTree().Quit();
            if (_avatar == null) GetTree().Paused = true;
            if (_connections.Count == 0 && !_server.IsConnectionAvailable()) OS.DelayMsec(1);
            return;
        }
        if (--_remaining != 0) return;
        GetTree().Paused = true;
        _completion.SetResult(true);
    }

    private Task Advance(int count)
    {
        _remaining = count;
        _completion = new();
        GetTree().Paused = false;
        return _completion.Task;
    }

    private async Task<object> Control(string command, JsonElement args)
    {
        var executed = 0;
        if (command == "shutdown") { _shutdown = true; return new { stopping = true }; }
        if (command == "reset")
        {
            var fixture = Text(args, "fixture");
            Require(_avatar == null && fixture is "wall" or "early", "Invalid reset.");
            _limit = Integer(args, "limit", 0, 1, 100000);
            _finishAtThree = fixture == "early";
            GD.Seed(args.GetProperty("seed").GetUInt32());
            Multiplayer.MultiplayerPeer = new OfflineMultiplayerPeer();
            _main.GetChildren().OfType<MainScreen>().Single().Hide();
            var arena = new WallArena { ProcessMode = ProcessModeEnum.Pausable };
            _main.AddChild(arena);
            var wall = new StaticBody2D { Position = new Vector2(110, 0) };
            wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new Vector2(20, 400) } });
            arena.AddChild(wall);
            _avatar = GD.Load<PackedScene>("res://Scenes/PlayerCharacter.tscn").Instantiate<PlayerCharacter>();
            _avatar.Match = arena;
            _avatar.Name = "1";
            _avatar.PlayerId = 1;
            arena.AddChild(_avatar);
            _avatar.InitializeServerStats();
            _avatar.HealthComponent.Reset(100);
            Require(_avatar.TryGetComponent(out _movement) && _avatar.TryGetComponent(out _move), "Missing movement.");
            await Advance(2);
            _origin = _movement.ServerTicks;
            Require(_origin == 2 && _avatar.IsNodeReady(), "Fixture did not settle.");
        }
        else
        {
            Require(_avatar != null && args.GetProperty("episode").GetGuid() == _episode
                && args.GetProperty("seq").GetInt32() == _sequence + 1
                && args.GetProperty("from_tick").GetInt32() == _tick, "Stale request.");
            if (command == "step")
            {
                var count = Integer(args, "ticks", 0, 1, 600);
                executed = Math.Min(count, Math.Min(_limit, _finishAtThree ? 3 : _limit) - _tick);
                Require(executed > 0, "Episode finished.");
                var actions = args.GetProperty("actions").EnumerateArray().Select(a => a.GetString()).ToArray();
                Require(actions.Distinct().Count() == actions.Length &&
                    actions.All(a => a is "MoveRight" or "MoveLeft" or "Ability1"), "Invalid actions.");
                GetTree().Paused = false; // PlayerInput._Input must receive the edges before physics.
                foreach (var old in _heldActions.Except(actions).ToArray()) SetAction(old, false);
                foreach (var action in actions.Except(_heldActions).ToArray()) SetAction(action, true);
                Input.FlushBufferedEvents();
                await Advance(executed);
                _tick += executed;
                Require(_movement.ServerTicks == _origin + _tick, "Movement clock drift.");
            }
            else Require(command == "observe", "Unknown operation.");
            _sequence++;
        }
        var terminated = _finishAtThree && _tick == 3;
        return new {
            episode = _episode, seq = _sequence, tick = _tick, executed, terminated,
            truncated = !terminated && _tick == _limit,
            events = terminated && executed > 0 ? new[] { "finish" } : Array.Empty<string>(),
            observation = new { id = _avatar.PlayerId, x = _avatar.Position.X, y = _avatar.Position.Y,
                health = _avatar.HealthComponent.CurrentHealth, axis = _avatar.PlayerInput.XDirection,
                presses = _avatar.PlayerInput.AcceptedPresses, movement = _movement.ServerTicks - _origin,
                inventory = _avatar.ItemManagerComponent.Items.Count, stun = _move.StunTime,
                players = GetTree().GetNodeCountInGroup("Player"),
                contacts = _avatar.GetSlideCollisionCount() }
        };
    }
}
#endif
