using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public sealed class SoulHarvest(PlayerCharacter player) : Ability(AbilityIds.SoulHarvest, player)
{
    public override void InternalUse()
    {
        var damage = (float)BaseDamage;
        if (UpdateCounter >= 1)
            damage += player.BuffManagerComponent.CountBuff(typeof(HarvestedSoul)) * ConfigParam("damagePerSoul", 3f);

        var strike = new AbilityVolumeStats
        {
            Owner = player,
            CanAffectOwner = false,
            Callbacks = new() { OnActivation = (targets, volume) =>
            {
                foreach (var target in targets)
                {
                    if (target is not Node2D body || target is not ITeamAffiliation team || team.TeamId == player.TeamId)
                        continue;
                    var position = body.GlobalPosition;
                    if (DealAbilityHit(target, volume, damage) && player.Match.Phase == MatchPhase.Combat)
                        DropFragment(position);
                }
            } },
        };
        ApplyVolumeConfig(strike);
        SpawnMeleeStrike(strike);
    }

    private void DropFragment(Vector2 position)
    {
        var fragment = new AbilityVolumeStats
        {
            Owner = player,
            IsStationary = true,
            StationaryPosition = FragmentPosition(position),
            Radius = ConfigParam("pickupRadius", 26f),
            Duration = ConfigParam("fragmentLifetime", 8f),
            TickInterval = .12f,
            CollisionMask = CombatCollisionLayers.Player,
            Visual = new() { AnimationPath = "res://AnimationRes/Projectile/MagicMissile/MM_LargeViolet.tres" },
            Callbacks = new() { OwnerOnly = true, OnTick = (_, _, pickup) => Collect(pickup) },
        };
        ApplyVolumeDamagePreview(fragment);
        GlobalAbilitySpawner.SpawnAbilityVolume(fragment);
    }

    private Vector2 FragmentPosition(Vector2 origin)
    {
        var radius = Mathf.Max(0, ConfigParam("fragmentSpawnRadius", 60f));
        var terrain = CombatCollisionLayers.World | CombatCollisionLayers.Wall;
        var space = player.GetWorld2D().DirectSpaceState;
        using var footprint = new CircleShape2D { Radius = 12f };
        using var query = new PhysicsShapeQueryParameters2D { Shape = footprint, CollisionMask = terrain };
        using var path = PhysicsRayQueryParameters2D.Create(origin, origin, terrain);
        for (var attempt = 0; attempt < 12; attempt++)
        {
            var offset = Vector2.FromAngle(GD.Randf() * Mathf.Tau) * (radius * Mathf.Sqrt(GD.Randf()));
            var candidate = origin + offset;
            if (!player.Match.HasArenaFloor(candidate)) continue;
            query.Transform = new Transform2D(0, candidate);
            path.To = candidate;
            if (space.IntersectShape(query, 1).Count == 0 && space.IntersectRay(path).Count == 0)
                return candidate;
        }
        return origin;
    }

    private void Collect(AbilityVolume pickup)
    {
        if (pickup.IsQueuedForDeletion() || !player.IsTargetable || player.Match.Phase != MatchPhase.Combat) return;
        var origin = pickup.GlobalPosition;
        pickup.QueueFree();
        player.HealthComponent.ApplyHeal(ConfigParam("fragmentHeal", 4f));
        player.BuffManagerComponent.ApplyBuff(new HarvestedSoul(player, IconPath));
        if (UpdateCounter < 2) return;
        var souls = player.BuffManagerComponent.CountBuff(typeof(HarvestedSoul));
        if (souls % Mathf.Max(1, ConfigParam("pulseEvery", 3)) != 0) return;

        var pulse = new AbilityVolumeStats
        {
            Owner = player,
            CanAffectOwner = false,
            IsStationary = true,
            StationaryPosition = origin,
            Radius = ConfigParam("pulseRadius", 150f),
            ActivationTime = .12f,
            Callbacks = new() { OnActivation = (targets, volume) =>
            {
                foreach (var enemy in targets)
                    if (enemy is ITeamAffiliation team && team.TeamId != player.TeamId)
                        DealAbilityHit(enemy, volume, ConfigParam("pulseDamage", 18f), "Soul Pulse");
            } },
        };
        ApplyVolumeDamagePreview(pulse);
        GlobalAbilitySpawner.SpawnAbilityVolume(pulse);
    }

    private sealed class HarvestedSoul : Buff
    {
        internal HarvestedSoul(PlayerCharacter caster, string iconPath) : base(caster, caster)
        {
            Guid = "FC2553F1-AC42-45F4-BEB4-E7C56A940C10";
            DisplayName = "Harvested Souls";
            IconPath = iconPath;
            IsStackable = true;
            MaxStacks = int.MaxValue - 1;
            Duration = float.MaxValue; // Cleared with the other combat buffs at round reset.
        }

        protected override void InternalOnActivate() { }
        protected override void InternalOnTick(float delta) { }
        protected override void InternalOnDeactivate() { }
    }

    public override void RoundReset() { }
    protected override void ApplyUpdate1() { }
    protected override void ApplyUpdate2() { }
}
