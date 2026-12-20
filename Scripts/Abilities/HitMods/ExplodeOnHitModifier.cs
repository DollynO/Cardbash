using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities.HitMods;

public class ExplodeOnHitModifier : IHitModifier
{
    const float EXPLODE_BASE_RANGE = 50;
    internal const float ExplosionDamage = 50;
    private ExplodeStats _explodeStats;
    private IEntityComponent _caller;
    private readonly GlobalAbilitySpawner spawner;
    private readonly List<AbilityVolume> activeAoes = new();
    
    internal float? DamageOverride { get; init; }
    internal float? RadiusOverride { get; init; }
    internal float ActivationDelay { get; init; } = 3;
    internal bool EchoDamageType { get; init; }
    internal float AilmentChance { get; init; }
    internal string EffectName { get; init; } = "Delayed blast";

    public ExplodeOnHitModifier(IEntityComponent caller, GlobalAbilitySpawner spawner)
    {
        this._explodeStats = new ExplodeStats();
        this._caller = caller;
        this.spawner = spawner;
    }
    
    public void ApplyBefore(HitContext ctx)
    {
    }

    public void ApplyAfter(HitContext ctx)
    {
        update_explode_stats();
        if (ctx.Source is Node2D)
        {
            activeAoes.RemoveAll(aoe => !GodotObject.IsInstanceValid(aoe));
            var originName = ctx.OriginName;
            var element = EchoDamageType && ctx.Damages.Count > 0
                ? ctx.Damages.MaxBy(entry => entry.Value.DamageNumber).Key : DamageType.Fire;
            if (element == DamageType.True) element = DamageType.Fire;
            var stats = new AbilityVolumeStats
            {
                AbilityGUID = ctx.AbilityGuid,
                ActivationTime = ActivationDelay,
                Radius = this._explodeStats.Range,
                Owner =  ctx.Source,
                IsStationary = true,
                StationaryPosition = ((Node2D)ctx.Target).GlobalPosition,
                Callbacks = new AbilityVolumeCallbacks()
                {
                    OnActivation = (targets, area) => OnActivation(targets, area, originName),
                }
            };
            ApplyDamagePreview(stats, element);
            var aoe = spawner.SpawnAbilityVolume(stats);

            if (aoe != null)
            {
                aoe.CastEffects = ctx.CastEffects;
                activeAoes.Add(aoe);
            }
        }
    }

    private void ApplyDamagePreview(AbilityVolumeStats stats, DamageType baseType)
    {
        stats.BaseDamageType = baseType;
        var damageModifiers = new List<DamageModifier>();
        if (_caller != null && _caller.TryGetComponent(out StatblockComponent statblock))
        {
            damageModifiers = statblock.GetDamageModifiers();
        }

        stats.DamageTypePercentages = DamageCalculator.PreviewDamageTypeMix(baseType, damageModifiers);
    }

    public void CancelActiveAoes()
    {
        foreach (var aoe in activeAoes)
        {
            if (GodotObject.IsInstanceValid(aoe))
            {
                aoe.Cancel();
            }
        }

        activeAoes.Clear();
    }

    void update_explode_stats()
    {        
        
        _explodeStats.Damage = DamageOverride ?? ExplosionDamage;
        _explodeStats.Range = RadiusOverride ?? EXPLODE_BASE_RANGE;
        
        if (_caller.TryGetComponent(out StatblockComponent sbc))
        {
            _explodeStats.Range *= (1 + sbc.GetStat(StatType.IncreasedAOERange));
        }

    }

    private void OnActivation(List<IEntityComponent> obj, AbilityVolume aoeBase, string originName)
    {
        var type = aoeBase.BaseDamageType;
        foreach (var entity in obj)
        {
            var damage = new Damage
            {
                AilmentChance = AilmentChance,
                Type = type,
                DamageNumber = _explodeStats.Damage,
            };
            var hitContext = new HitContext
            {
                Source = _caller,
                Target = entity,
                AbilityGuid = string.Empty,
                OriginName = originName,
                Explosion = true,
                EffectName = EffectName,
                Damages = new Dictionary<DamageType, Damage> { [type] = damage }
            };
            var hit = new Hit(aoeBase, hitContext);
            if (entity.TryGetComponent(out DamageAbleComponent dac))
            {
                dac.ReceiveHit(hit);
            }
        }
    }
}

public class ExplodeStats
{
    public float Range { get; set; }
    public float Damage { get; set; }
}
