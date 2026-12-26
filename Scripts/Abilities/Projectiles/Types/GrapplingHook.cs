using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public partial class GrapplingHook : Projectile
{
    [Export] private Line2D _line;
    public override void _Ready()
    {
        base._Ready();
        GetNode<AnimatedSprite2D>("CollisionShape/Sprite2D").Play();
        _line.Points = new[] { Vector2.Zero, Vector2.Zero };
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (stats == null) return;
        var origin = stats.Owner is Node2D owner && IsInstanceValid(owner)
            ? owner.GlobalPosition : stats.StartPosition;
        _line.SetPointPosition(0, ToLocal(origin));
    }

    protected override void HitableObjectCollided(IEntityComponent hitObject)
    {
        base.HitableObjectCollided(hitObject);
        if (hitObject.TryGetComponent(out MoveComponent moveComponent))
        {
            var position = ((Node2D)SpawnRequest.Caller).GetGlobalPosition();
            if (SpawnRequest.Caller.TryGetComponent(out AimComponent aimComponent))
            {
                position = aimComponent.GetCharacterCenterPosition();
            }
            moveComponent.RequestReposition(position, 1.0f);
        }
    }
}
