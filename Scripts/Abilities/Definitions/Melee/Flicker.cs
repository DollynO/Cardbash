using System.Linq;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public sealed class Flicker(PlayerCharacter player) : Ability(AbilityIds.Flicker, player)
{
    public override void InternalUse()
    {
        var cursor = player.PlayerInput.ClientGlobalMousePosition;
        var range = ConfigParam("range", 360f);
        var snap = ConfigParam("targetRadius", 64f);
        var enemies = player.Match.GetPlayers().Cast<Node2D>()
            .Concat(player.GetTree().GetNodesInGroup("Minion").OfType<Node2D>());
        var target = enemies.Where(node => node is ITargetableEntity { IsTargetable: true } &&
                node is ITeamAffiliation team && team.TeamId != player.TeamId &&
                node.GlobalPosition.DistanceSquaredTo(cursor) <= snap * snap &&
                node.GlobalPosition.DistanceSquaredTo(player.GlobalPosition) <= range * range)
            .MinBy(node => node.GlobalPosition.DistanceSquaredTo(cursor));

        if (target == null || !TryLandBehind(target))
        {
            CurrentStack++;
            MarkUseFailed();
            return;
        }

        player.BuffManagerComponent.ApplyBuff(new Recovery(player, UpdateCounter >= 2,
            ConfigParam("recoveryTime", .55f), ConfigParam("recoverySlow", .5f)));
        var towardTarget = player.GlobalPosition.DirectionTo(target.GlobalPosition);
        var strike = new AbilityVolumeStats
        {
            Owner = player,
            CanAffectOwner = false,
            IsStationary = true,
            StationaryPosition = player.GlobalPosition,
            Direction = towardTarget.Rotated(-Mathf.Pi / 2),
            Callbacks = new() { OnActivation = (targets, volume) =>
            {
                foreach (var enemy in targets)
                    if (DealAbilityHit(enemy, volume, (float)BaseDamage) && UpdateCounter >= 1
                        && enemy is ITeamAffiliation team && team.TeamId != player.TeamId)
                        CurrentCooldown = 0;
            } },
        };
        ApplyVolumeConfig(strike);
        SpawnMeleeStrike(strike);
    }

    private bool TryLandBehind(Node2D enemy)
    {
        var facing = enemy is IEntityComponent entity && entity.TryGetComponent(out AimComponent aim)
            ? aim.GetLookAtDirection() : enemy.GlobalPosition.DirectionTo(player.GlobalPosition);
        if (facing.IsZeroApprox()) facing = Vector2.Down;
        var destination = enemy.GlobalPosition - facing * ConfigParam("behindDistance", 52f);
        using var ray = PhysicsRayQueryParameters2D.Create(enemy.GlobalPosition, destination,
            CombatCollisionLayers.World | CombatCollisionLayers.Wall);
        return player.GetWorld2D().DirectSpaceState.IntersectRay(ray).Count == 0 &&
            player.TryGetComponent(out MoveComponent movement) && movement.TryTeleport(destination);
    }

    private sealed class Recovery : Buff
    {
        private readonly StatModifier slow;

        internal Recovery(PlayerCharacter caster, bool canMove, float duration, float reduction) : base(caster, caster)
        {
            Guid = "FD8641BB-F642-4D8A-8A44-17C8C2B9E424";
            DisplayName = "Flicker Recovery";
            IconPath = "res://Sprites/SkillIcons/Holy/3_Teleport.png";
            Duration = duration;
            IsRefreshable = true;
            if (canMove) slow = new StatModifier(Guid, StatType.MovementSpeed, StatOp.PercentMult, -Mathf.Clamp(reduction, 0, 1));
        }

        protected override void InternalOnActivate()
        {
            if (slow != null && Target.TryGetComponent(out StatblockComponent stats)) stats.AddModifiers(slow);
            else if (Target.TryGetComponent(out MoveComponent movement)) movement.SetBuffRoot(this, true);
        }

        protected override void InternalOnDeactivate()
        {
            if (slow != null && Target.TryGetComponent(out StatblockComponent stats)) stats.RemoveModifierSource(Guid);
            else if (Target.TryGetComponent(out MoveComponent movement)) movement.SetBuffRoot(this, false);
        }

        protected override void InternalOnTick(float delta) { }
    }

    public override void RoundReset() { }
    protected override void ApplyUpdate1() { }
    protected override void ApplyUpdate2() { }
}
