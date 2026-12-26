using System;
using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

public partial class MoveComponent : Node2D, IComponent
{
    public IEntityComponent Parent { get; set; }
    public void SetParent(IEntityComponent component)
    {
        this.Parent = component;
        if (!Parent.TryGetComponent<HealthComponent>(out healthComponent)
            || !Parent.TryGetComponent<StatblockComponent>(out statBlockComponent))
        {
            throw new ArgumentNullException();
        }
    }

    private HealthComponent healthComponent;
    private StatblockComponent statBlockComponent;

    private bool hitstun;
    public bool Stun { get; private set; }
    public float StunTime { get; private set; }

    public float MaxStunTime { get; private set; }

    private bool rooted;
    private readonly HashSet<object> buffRoots = new();
    private bool IsRooted => rooted || buffRoots.Count > 0;
    private bool disableMove => Stun || hitstun || IsRooted;

    internal void SetBuffRoot(object source, bool active)
    {
        if (active) buffRoots.Add(source);
        else buffRoots.Remove(source);
    }

    private Tween _impulsTween;
    private Vector2 _impulsVector;

    private Vector2 _forceVector;
    private float _forceStrength;
    private float _forceDecayTime;

    private Vector2 _repositionPosition;

    private bool repositionBlock;

    public bool IsMovementDisabled { get; set; }

    public MoveComponent()
    {
        Name = "MoveComponent";
        IsMovementDisabled = false;
    }

    public void ProcessMovement(double delta, PlayerMoveInput input)
    {
        ProcessMovement(delta, input.Direction);
    }

    public void ProcessMovement(double delta, Vector2 direction, bool replay = false)
    {
        if (!CanSimulateMovement())
        {
            return;
        }

        if (IsMovementDisabled)
        {
            return;
        }

        if (Stun)
        {
            StunTime -= (float)delta;
            if (StunTime <= 0)
            {
                RemoveStun();

            }
        }

        if (!healthComponent.IsDead)
        {
            if (repositionBlock)
            {
                ((Node2D)Parent).GlobalPosition = _repositionPosition;
                return;
            }

            var moveVelocity = Vector2.Zero;
            if (!disableMove)
            {
                moveVelocity = direction * statBlockComponent.GetStat(StatType.MovementSpeed);
                if (Parent is PlayerCharacter runner && direction != Vector2.Zero &&
                    runner.Velocity.Dot(direction) <= 0)
                    moveVelocity *= 1 + Milestone.Momentum.For(runner);
            }

            _forceDecayTime -= (float)delta;
            if (_forceDecayTime >= 0)
            {
                moveVelocity += _forceVector * (float)delta;
            }

            ((PlayerCharacter)Parent).Velocity = moveVelocity + _impulsVector;
            if (_repositionPosition != Vector2.Zero)
            {
                ((PlayerCharacter)Parent).GlobalPosition = _repositionPosition;
                _repositionPosition = Vector2.Zero;
            }

            var character = (PlayerCharacter)Parent;
            // Keep the navigation footprint independent from the combat hurtbox.
            var body = character.GetNode<CollisionShape2D>("CollisionShape2D");
            var size = body.Scale;
            if (size != Vector2.One) body.Scale = Vector2.One;
            try
            {
                if (replay)
                {
                    // Approximate static collisions without moving other bodies or firing slide effects.
                    var motion = character.Velocity * (float)delta;
                    var collision = character.MoveAndCollide(motion, testOnly: true);
                    character.GlobalPosition += collision?.GetTravel() ?? motion;
                    return;
                }
                character.MoveAndSlide();
            }
            finally
            {
                if (size != Vector2.One) body.Scale = size;
            }
            if (Multiplayer.IsServer() && character.Match.Phase == MatchPhase.Combat)
                character.ItemManagerComponent.RecordTravel(character.GetPositionDelta().Length());
        }
        else
        {
            ((PlayerCharacter)Parent).Velocity = Vector2.Zero;
        }
    }

    public MovementSnapshot CreateSnapshot(int tick)
    {
        var character = (PlayerCharacter)Parent;

        return new MovementSnapshot(
            tick,
            character.GlobalPosition,
            character.Velocity,
            Stun,
            StunTime,
            MaxStunTime,
            hitstun,
            IsRooted,
            IsMovementDisabled,
            _impulsVector,
            _forceVector,
            _forceDecayTime,
            _repositionPosition,
            repositionBlock);
    }

    internal void ApplySnapshot(MovementSnapshot snapshot)
    {
        var character = (PlayerCharacter)Parent;

        character.GlobalPosition = snapshot.Position;
        character.Velocity = snapshot.Velocity;
        Stun = snapshot.Stun;
        StunTime = snapshot.StunTime;
        MaxStunTime = snapshot.MaxStunTime;
        hitstun = snapshot.Hitstun;
        rooted = snapshot.Rooted;
        IsMovementDisabled = snapshot.MovementDisabled;
        _impulsVector = snapshot.ImpulseVector;
        _forceVector = snapshot.ForceVector;
        _forceDecayTime = snapshot.ForceDecayTime;
        _repositionPosition = snapshot.RepositionPosition;
        repositionBlock = snapshot.RepositionBlock;
    }

    private bool CanSimulateMovement()
    {
        if (Multiplayer.IsServer())
        {
            return true;
        }

        return Parent is PlayerCharacter character
               && character.PlayerId == Multiplayer.GetUniqueId();
    }

    internal bool TryTeleport(Vector2 position)
    {
        if (!Multiplayer.IsServer() || repositionBlock || Parent is not PlayerCharacter player
            || !player.Match.HasArenaFloor(position)) return false;
        var body = player.GetNode<CollisionShape2D>("CollisionShape2D");
        var transform = player.GlobalTransform * new Transform2D(body.Rotation, body.Position);
        transform.Origin += position - player.GlobalPosition;
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = body.Shape,
            Transform = transform,
            CollisionMask = CombatCollisionLayers.World | CombatCollisionLayers.Wall | CombatCollisionLayers.TargetableEntities,
            Exclude = new() { player.GetRid() },
        };
        if (player.GetWorld2D().DirectSpaceState.IntersectShape(query, 1).Count != 0) return false;
        _repositionPosition = Vector2.Zero;
        if (player.GlobalPosition != position) player.ItemManagerComponent.Moved(player.GlobalPosition);
        player.GlobalPosition = position;
        return true;
    }

    public async void RequestReposition(Vector2 globalPosition, float travelTime, bool voluntary = false)
    {
        if (!Multiplayer.IsServer() || repositionBlock)
        {
            return;
        }

        if (voluntary && Parent is PlayerCharacter p && p.GlobalPosition != globalPosition) p.ItemManagerComponent.Moved(p.GlobalPosition);
        if (travelTime == 0)
        {
            _repositionPosition = globalPosition;
        }
        else
        {
            var tween = CreateTween();

            repositionBlock = true;
            _repositionPosition = ((PlayerCharacter)Parent).GlobalPosition;
            tween.TweenProperty(this, "_repositionPosition", globalPosition, travelTime)
                .SetTrans(Tween.TransitionType.Linear);

            await ToSignal(tween, Tween.SignalName.Finished);
            repositionBlock = false;
            _repositionPosition = Vector2.Zero;
        }
    }

    public void Knockback(Vector2 sourceGlobalPosition, float force, float decayTime)
    {
        if (Parent is PlayerCharacter player)
            force *= (1 - player.ItemManagerComponent.Effect("Brace")) * (1 + player.StatBlock.GetStat(StatType.Knockback)) * (1 - Milestone.Stability.For(player)) * (1 - Milestone.Poise.For(player));
        impulsServer(sourceGlobalPosition, force, decayTime, true);
    }

    public void ForcePull(Vector2 sourceGlobalPosition, float force, float decayTime)
    {
        impulsServer(sourceGlobalPosition, force, decayTime, false);
    }

    private async void impulsServer(Vector2 sgp, float force, float decayTime, bool isKnockback)
    {
        if (Multiplayer.IsServer() && _impulsTween == null)
        {
            hitstun = true;
            var pos = Parent.TryGetComponent(out AimComponent aimComponent) ? aimComponent.GetCharacterCenterPosition() : ((Node2D)Parent).GlobalPosition;
            var dir = isKnockback
                ? (pos - sgp).Normalized()
                : (sgp - pos).Normalized();
            _impulsVector = dir * force;

            _impulsTween = CreateTween();
            _impulsTween.TweenProperty(this, "_impulsVector", Vector2.Zero, decayTime)
                .SetTrans(Tween.TransitionType.Cubic)
                .SetEase(Tween.EaseType.Out);

            await ToSignal(_impulsTween, Tween.SignalName.Finished);

            _impulsTween = null;
            hitstun = false;
        }
    }

    public void Drag(Vector2 sourceGlobalPosition, float force, float decayTime)
    {
        _forceStrength = Parent is PlayerCharacter braced ? force * (1 - braced.ItemManagerComponent.Effect("Brace")) : force;
        var pos = Parent.TryGetComponent(out AimComponent aimComponent) ? aimComponent.GetCharacterCenterPosition() : ((Node2D)Parent).GlobalPosition;
        var dir = (sourceGlobalPosition - pos).Normalized();
        _forceVector = dir * _forceStrength;
        _forceDecayTime = decayTime;
    }

    public void ApplyRoot()
    {
        this.rooted = true;
    }

    public void RemoveRoot()
    {
        this.rooted = false;
    }

    public void ApplyStun(float duration)
    {
        if (this.Stun)
        {
            return;
        }

        this.Stun = true;
        this.MaxStunTime = duration;
        this.StunTime = duration;
    }

    public void RemoveStun()
    {
        this.Stun = false;
        this.StunTime = 0;
    }

}
