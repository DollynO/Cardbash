using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

internal sealed class ElementalAbility : ProjectileAbility
{
    private PlayerCharacter Owner => (PlayerCharacter)Caller;
    internal float CriticalChance => ConfigParam("criticalChance", 0f);
    private float Power => ConfigParam("power", .3f);
    private float Duration => ConfigParam("duration", 3f);
    private float Damage => (float)BaseDamage;
    internal ElementalAbility(string id, PlayerCharacter player) : base(id, player) { }
    public override void RoundReset() => CancelAbility();
    protected override void ApplyUpdate1() => MaxStack++;
    protected override void ApplyUpdate2() => BaseCooldown *= .75;

    protected override ProjectileSpawnRequest GetProjectileSpawnRequest() => AimedProjectile(
        BaseType == DamageType.Poison ? "res://AnimationRes/Projectile/L_LargeViolet.tres" :
        "res://AnimationRes/Projectile/L_LargeOrange.tres", ConfigParam("projectileSpeed", 420f), ConfigParam("projectileReach", 600f));

    protected override ProjectileRuntime GetProjectileRuntime() => CreateProjectileRuntime((target, shot) =>
    {
        if (!DealAbilityHit(target, shot, Damage) || target is not PlayerCharacter enemy || shot.Caster is not PlayerCharacter source) return;
        if (BaseType == DamageType.Holy) source.ItemManagerComponent.Barrier(Damage * Power);
        if (BaseType == DamageType.Poison) enemy.ItemManagerComponent.Status("Weaken", Duration, Power);
    });

    public override void InternalUse()
    {
        if (HasTag("DamagingProjectile"))
        {
            base.InternalUse();
            return;
        }
        if (!Owner.TryGetComponent(out AimComponent aim)) return;
        var range = ConfigParam("range", 600f);
        var point = aim.GetPlayerMouesPosition(range);
        var direction = aim.GetLookAtDirection();
        var radius = ConfigParam("radius", 115f);
        if (HasTag("Primary:Defense"))
        {
            Owner.ItemManagerComponent.Guard(BaseType, Duration, Power, direction, Damage, radius);
            return;
        }
        if (HasTag("Primary:Utility") && BaseType == DamageType.Holy)
        {
            var ally = Allies(point, radius).OrderBy(p => p.GlobalPosition.DistanceSquaredTo(point)).FirstOrDefault();
#if TOOLS
            var previous = (ally ?? Owner).HealthComponent.CurrentHealth;
#endif
            (ally ?? Owner).HealthComponent.ApplyHeal(ConfigParam("heal", 22f));
#if TOOLS
            CardBase.Playtesting.PlaytestBridge.RecordMend(Owner, ally ?? Owner, GUID,
                GlobalAbilitySpawner?.CurrentCastEffects?.Path, previous);
#endif
            return;
        }
        bool ray = HasTag("Primary:Ray");
        bool line = HasTag("Primary:Utility") && BaseType is DamageType.Fire or DamageType.Ice;
        bool wall = line && BaseType == DamageType.Ice;
        bool repeated = ray ? BaseType is DamageType.Fire or DamageType.Ice or DamageType.Poison :
            HasTag("Primary:Utility") || BaseType == DamageType.Holy;
        bool thunder = !ray && BaseType == DamageType.Lightning;
        if (!ray && BaseType == DamageType.Physical) point = Owner.GlobalPosition;
        var contacts = new Dictionary<IEntityComponent, int>();
        void Contact(IEntityComponent target, AbilityVolume volume)
        {
            if (wall) return;
            if (target is not PlayerCharacter enemy)
            {
                DealAbilityHit(target, volume, repeated ? Damage * Power : Damage);
                return;
            }
            if (enemy.TeamId == Owner.TeamId) return;
            int count = contacts.GetValueOrDefault(target);
            contacts[target] = count + 1;
            var damage = repeated ? Damage * Power : Damage;
            if (ray && BaseType == DamageType.Fire) damage *= 1 + count * Power;
            if (!DealAbilityHit(target, volume, damage)) return;
            switch (BaseType)
            {
                case DamageType.Physical when !ray:
                    if (enemy.TryGetComponent(out MoveComponent move)) move.Knockback(point, ConfigParam("force", 500f), .25f);
                    break;
                case DamageType.Fire when line:
                    enemy.BuffManagerComponent.ApplyBuff(new BurnDebuff(Owner, enemy));
                    break;
                case DamageType.Ice:
                    enemy.BuffManagerComponent.ApplyBuff(new Frost(Owner, enemy));
                    if (count + 1 == ConfigParam("freezeHits", 3) && enemy.TryGetComponent(out MoveComponent frozen)) frozen.ApplyStun(ConfigParam("freezeDuration", .5f));
                    break;
                case DamageType.Poison when HasTag("Primary:Utility"):
                    enemy.BuffManagerComponent.ApplyBuff(new PoisonDebuff(Owner, enemy));
                    break;
                case DamageType.Poison:
                    enemy.ItemManagerComponent.Status(ray ? "Corrode" : "Weaken", Duration, Power);
                    break;
                case DamageType.Darkness:
                    enemy.ItemManagerComponent.Status(ray ? "Wither" : "Weaken", Duration, Power);
                    break;
                case DamageType.Holy when ray:
                    Owner.ItemManagerComponent.Status("Dawn", Duration, Power);
                    break;
            }
        }
        var across = direction.Orthogonal();
        for (int i = 0; i < (thunder ? ConfigParam("points", 5) : 1); i++)
        {
            var center = thunder && i > 0 ? point + Vector2.FromAngle(i * Mathf.Pi / 2) * radius : point;
            var stats = new AbilityVolumeStats
            {
                Owner = Owner, CanAffectOwner = false, BaseDamageType = BaseType,
                IsStationary = true, StationaryPosition = ray ? aim.GetCharacterCenterPosition() : line ? point - across * radius : center,
                Direction = (line ? across : direction).Rotated(-Mathf.Pi / 2),
                Shape = ray || line ? AbilityVolumeShape.Rectangle : AbilityVolumeShape.Circle,
                Radius = ray ? range : line ? 2 * radius : thunder ? radius * .55f : radius, Width = ConfigParam("width", 48f),
                ActivationTime = ConfigParam("activationTime", .2f) + i * .12f,
                Duration = repeated ? Duration : 0, TickInterval = ConfigParam("interval", .4f),
                Callbacks = new()
                {
                    OnActivation = (targets, volume) =>
                    {
                        foreach (var target in targets) Contact(target, volume);
                    },
                    OnEntityExit = (target, _) => contacts.Remove(target),
                    OnTick = (target, _, volume) => Contact(target, volume)
                }
            };
            var area = GlobalAbilitySpawner.SpawnAbilityVolume(stats);
            if (area == null) continue;
            area.BlocksShots = wall;
            if (!ray && BaseType == DamageType.Holy)
                area.AreaPulse = () =>
                {
                    foreach (var ally in Allies(center, stats.Radius)) ally.HealthComponent.ApplyHeal(Damage * Power);
                };
        }
    }

    private IEnumerable<PlayerCharacter> Allies(Vector2 center, float radius) =>
        Owner.Match.GetPlayers().Where(p => p.IsTargetable && p.TeamId == Owner.TeamId && center.DistanceTo(p.GlobalPosition) <= radius);
}
