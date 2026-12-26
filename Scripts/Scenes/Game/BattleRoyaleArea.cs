using System;
using System.Collections.Generic;
using CardBase.Scripts;
using CardBase.Scripts.PlayerScripts;
using Godot;

public partial class BattleRoyaleArea : Node2D, IEntityComponent
{
    private const float DamageTickInterval = 0.25f;
    private const int CircleSegments = 128;
    private readonly Dictionary<Type, IComponent> _components = new();
    private readonly RandomNumberGenerator _random = new();

    private GameManager _gameManager;
    private ColorRect _hazardOverlay;
    private ShaderMaterial _hazardMaterial;

    [Export]
    public int SecondsUntilShrink { get; private set; }

    internal bool HasDamageZone => IsRunning && IsShrinking && TrueDamagePerSecond > 0f && CurrentRadius > 0f;
    internal bool ShowsPreview => IsRunning && _gameManager.Settings.ShowArenaPreview
        && FinalRadius > 0f && (!IsShrinking || CurrentRadius > FinalRadius);
    private double _roundElapsed;
    private double _damageElapsed;
    private readonly Dictionary<long, double> outsideSeconds = new();
    private bool _isRunning;
    private bool _isShrinking;
    private Vector2 _mapPosition;
    private Vector2 _mapSize;
    private Vector2 _initialCenter;
    private Vector2 _targetCenter;
    private Vector2 _currentCenter;
    private float _initialRadius;
    private float _currentRadius;
    private float _finalRadius;
    private float _startDelaySeconds = 120f;
    private float _shrinkSpeed = 35f;
    private float _shrinkDurationSeconds = 1f;
    private float _trueDamagePerSecond = 8f;

    public EventBus EventBus => EventBus.Instance;

    [Export]
    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            _isRunning = value;
            QueueRedraw();
        }
    }

    [Export]
    public bool IsShrinking
    {
        get => _isShrinking;
        set
        {
            _isShrinking = value;
            QueueRedraw();
        }
    }

    [Export]
    public Vector2 MapPosition
    {
        get => _mapPosition;
        set
        {
            _mapPosition = value;
            QueueRedraw();
        }
    }

    [Export]
    public Vector2 MapSize
    {
        get => _mapSize;
        set
        {
            _mapSize = value;
            QueueRedraw();
        }
    }

    [Export]
    public Vector2 InitialCenter
    {
        get => _initialCenter;
        set
        {
            _initialCenter = value;
            QueueRedraw();
        }
    }

    [Export]
    public Vector2 TargetCenter
    {
        get => _targetCenter;
        set
        {
            _targetCenter = value;
            QueueRedraw();
        }
    }

    [Export]
    public Vector2 CurrentCenter
    {
        get => _currentCenter;
        set
        {
            _currentCenter = value;
            QueueRedraw();
        }
    }

    [Export]
    public float InitialRadius
    {
        get => _initialRadius;
        set
        {
            _initialRadius = value;
            QueueRedraw();
        }
    }

    [Export]
    public float CurrentRadius
    {
        get => _currentRadius;
        set
        {
            _currentRadius = value;
            QueueRedraw();
        }
    }

    [Export]
    public float FinalRadius
    {
        get => _finalRadius;
        set
        {
            _finalRadius = value;
            QueueRedraw();
        }
    }

    [Export]
    public float StartDelaySeconds
    {
        get => _startDelaySeconds;
        set => _startDelaySeconds = value;
    }

    [Export]
    public float ShrinkSpeed
    {
        get => _shrinkSpeed;
        set => _shrinkSpeed = value;
    }

    [Export]
    public float ShrinkDurationSeconds
    {
        get => _shrinkDurationSeconds;
        set => _shrinkDurationSeconds = value;
    }

    [Export]
    public float TrueDamagePerSecond
    {
        get => _trueDamagePerSecond;
        set => _trueDamagePerSecond = value;
    }

    public override void _Ready()
    {
        Name = nameof(BattleRoyaleArea);
        ZIndex = 50;
#if TOOLS
        if (CardBase.Scripts.GameplayRandom.Episode is { } rng) _random.Seed = (ulong)rng.NextInt64();
        else
#endif
            _random.Randomize();
        _gameManager = GetParent<GameManager>();
        _hazardMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/ArenaHazard.gdshader") };
        _hazardOverlay = new ColorRect
        {
            Name = "HazardOverlay",
            Material = _hazardMaterial,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZAsRelative = false,
            ZIndex = 1,
            Visible = false,
        };
        AddChild(_hazardOverlay);
        ReplicationHelper.CreateSynchronizer(this,
            new ReplicationProperties(new NodePath($":{nameof(SecondsUntilShrink)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(IsRunning)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(IsShrinking)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(MapPosition)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(MapSize)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(InitialCenter)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(TargetCenter)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(CurrentCenter)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(InitialRadius)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(CurrentRadius)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(FinalRadius)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(StartDelaySeconds)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(ShrinkSpeed)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(ShrinkDurationSeconds)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(TrueDamagePerSecond)}"), SceneReplicationConfig.ReplicationMode.OnChange));
    }

    public void ServerStart(GameModeSettings settings, Rect2 mapBounds)
    {
        if (!Multiplayer.IsServer())
        {
            return;
        }

        outsideSeconds.Clear();
        _roundElapsed = 0;
        _damageElapsed = 0;
        MapPosition = mapBounds.Position;
        MapSize = mapBounds.Size;
        InitialCenter = mapBounds.Position + mapBounds.Size / 2f;
        TargetCenter = PickTargetCenter(mapBounds, settings.BattleRoyaleTargetMargin);
        InitialRadius = GetCoveringRadius(InitialCenter, mapBounds);
        FinalRadius = Mathf.Clamp(settings.BattleRoyaleFinalRadius, 64f, InitialRadius);
        CurrentCenter = InitialCenter;
        CurrentRadius = InitialRadius;
        StartDelaySeconds = Mathf.Max(0f, settings.BattleRoyaleStartDelaySeconds);
        ShrinkSpeed = Mathf.Max(1f, settings.BattleRoyaleShrinkSpeed);
        TrueDamagePerSecond = Mathf.Max(0f, settings.BattleRoyaleTrueDamagePerSecond);
        ShrinkDurationSeconds = Mathf.Max(0.1f, (InitialRadius - FinalRadius) / ShrinkSpeed);
        SecondsUntilShrink = WholeSecondsRemaining(StartDelaySeconds);
        IsShrinking = StartDelaySeconds <= 0f;
        IsRunning = true;
    }

    public void ServerStop()
    {
        if (!Multiplayer.IsServer())
        {
            return;
        }

        IsRunning = false;
        IsShrinking = false;
        SecondsUntilShrink = 0;
        _hazardOverlay.Hide();
        outsideSeconds.Clear();
        _roundElapsed = 0;
        _damageElapsed = 0;
    }

    public override void _Process(double delta)
    {
        if (Multiplayer.IsServer() && IsRunning)
        {
            _roundElapsed += delta;
            var remaining = StartDelaySeconds - _roundElapsed;
            SecondsUntilShrink = WholeSecondsRemaining(remaining);
            if (remaining <= 0)
            {
                if (!IsShrinking) IsShrinking = true;
                var progress = Mathf.Clamp((float)(-remaining) / ShrinkDurationSeconds, 0f, 1f);
                var center = InitialCenter.Lerp(TargetCenter, progress);
                var radius = Mathf.Lerp(InitialRadius, FinalRadius, progress);
                if (CurrentCenter != center) CurrentCenter = center;
                if (CurrentRadius != radius) CurrentRadius = radius;
                ApplyOutsideDamage(Math.Min(delta, -remaining));
            }
        }
        RefreshHazardOverlay();
    }

    private static int WholeSecondsRemaining(double remaining) =>
        (int)Math.Clamp(Math.Ceiling(remaining), 0, int.MaxValue);

    private void RefreshHazardOverlay()
    {
        _hazardOverlay.Visible = HasDamageZone;
        if (!HasDamageZone) return;
        _hazardOverlay.Position = ToLocal(MapPosition);
        _hazardOverlay.Size = MapSize;
        _hazardMaterial.SetShaderParameter("safe_center", CurrentCenter);
        _hazardMaterial.SetShaderParameter("safe_radius", CurrentRadius);
    }

    public override void _Draw()
    {
        if (!IsRunning) return;
        if (HasDamageZone)
            DrawCircleOutline(ToLocal(CurrentCenter), CurrentRadius, new Color("ff7754"), 5f);

        if (ShowsPreview)
        {
            var color = new Color(1f, 0.76f, 0.36f, 0.78f);
            DrawCircleOutline(ToLocal(TargetCenter), FinalRadius, color, 3f);
            DrawCircle(ToLocal(TargetCenter), 6f, color);
        }
    }

    public bool TryGetComponent<T>(out T component) where T : IComponent
    {
        if (_components.TryGetValue(typeof(T), out var value))
        {
            component = (T)value;
            return true;
        }

        component = default;
        return false;
    }

    public void AddComponent(IComponent component)
    {
        component.SetParent(this);
        _components[component.GetType()] = component;
        if (component is Node node)
        {
            AddChild(node);
        }
    }

    public void RemoveComponent(Type type)
    {
        if (!_components.Remove(type, out var component) || component is not Node node)
        {
            return;
        }

        RemoveChild(node);
    }

    private void ApplyOutsideDamage(double delta)
    {
        _damageElapsed += delta;
        if (_damageElapsed < DamageTickInterval || TrueDamagePerSecond <= 0f)
        {
            return;
        }

        var tick = _damageElapsed;
        var growth = Math.Max(0, CardBase.Scripts.GameSettings.GameplayConfigManager.Tune("zoneGrowthPerSecond", .05f));
        _damageElapsed = 0;

        foreach (var player in _gameManager.GetPlayers())
        {
            if (!player.IsTargetable || player.GlobalPosition.DistanceTo(CurrentCenter) <= CurrentRadius)
            {
                continue;
            }

            if (player.TryGetComponent(out HealthComponent health))
            {
                var elapsed = outsideSeconds.GetValueOrDefault(player.PlayerId);
                outsideSeconds[player.PlayerId] = elapsed + tick;
                health.ApplyTrueDamage((float)(TrueDamagePerSecond * tick * (1 + growth * elapsed)), this);
            }
        }
    }

    private Vector2 PickTargetCenter(Rect2 mapBounds, float margin)
    {
        var usableMargin = Mathf.Max(0f, Mathf.Min(margin, Mathf.Min(mapBounds.Size.X, mapBounds.Size.Y) * 0.45f));
        var minX = mapBounds.Position.X + usableMargin;
        var maxX = mapBounds.Position.X + mapBounds.Size.X - usableMargin;
        var minY = mapBounds.Position.Y + usableMargin;
        var maxY = mapBounds.Position.Y + mapBounds.Size.Y - usableMargin;

        if (maxX < minX || maxY < minY)
        {
            return mapBounds.Position + mapBounds.Size / 2f;
        }

        return new Vector2(
            _random.RandfRange(minX, maxX),
            _random.RandfRange(minY, maxY));
    }

    private static float GetCoveringRadius(Vector2 center, Rect2 bounds)
    {
        var maxX = bounds.Position.X + bounds.Size.X;
        var maxY = bounds.Position.Y + bounds.Size.Y;
        var corners = new[]
        {
            bounds.Position,
            new Vector2(maxX, bounds.Position.Y),
            new Vector2(bounds.Position.X, maxY),
            new Vector2(maxX, maxY),
        };

        var radius = 0f;
        foreach (var corner in corners)
        {
            radius = Mathf.Max(radius, center.DistanceTo(corner));
        }

        return radius;
    }

    private void DrawCircleOutline(Vector2 center, float radius, Color color, float width)
    {
        var points = new Vector2[CircleSegments + 1];
        for (var i = 0; i <= CircleSegments; i++)
        {
            var angle = Mathf.Tau * i / CircleSegments;
            points[i] = center + Vector2.FromAngle(angle) * radius;
        }

        DrawPolyline(points, color, width, true);
    }
}
