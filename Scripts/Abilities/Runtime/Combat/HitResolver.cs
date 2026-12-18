using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts;

public class HitResolver
{
    public static void ApplyDamage(HitContext ctx)
    {
        if (!ctx.Target.TryGetComponent<HealthComponent>(out var targetHealthComponent))
        {
            return;
        }

        var hitMods = new List<IHitModifier>();
        if (ctx.Source.TryGetComponent<AbilityComponent>(out var component) && !string.IsNullOrEmpty(ctx.AbilityGuid))
        {
            var ability = component.Abilities.Values.FirstOrDefault(a => a.GUID == ctx.AbilityGuid);
            ctx.OriginName ??= ability?.DisplayName;
            var abilityHitMods = ability?.GetHitModifiers();
            if (abilityHitMods != null)
            {
                hitMods.AddRange(abilityHitMods);
            }
        }
        if (ctx.Target.TryGetComponent<BuffManagerComponent>(out var targetBuffManager))
        {
            hitMods.AddRange(targetBuffManager.GetActiveBuffs<IHitModifier>());
        }

        foreach (var mod in hitMods)
        {
            mod.ApplyBefore(ctx);
        }

        var damageMods = new List<DamageModifier>();
        if (ctx.Source.TryGetComponent<StatblockComponent>(out var srcStatblock))
        {
            damageMods.AddRange(srcStatblock.GetDamageModifiers());
        }

        ctx.Target.TryGetComponent<StatblockComponent>(out var targetStatblock);        
        ctx.Source.TryGetComponent<StatblockComponent>(out var sourceStatblock);        
        DamageCalculator.CalculateTotalDamage(ctx.Damages, damageMods, targetStatblock, sourceStatblock);

        if (string.IsNullOrEmpty(ctx.OriginName) && !string.IsNullOrEmpty(ctx.AbilityGuid))
            ctx.OriginName = GameSettings.GameplayConfigManager.GetEntry(GameSettings.GameplayConfigKind.Ability, ctx.AbilityGuid)?.DisplayName;
        var name = string.IsNullOrWhiteSpace(ctx.EffectName) || ctx.OriginName == ctx.EffectName ? ctx.OriginName :
            string.IsNullOrWhiteSpace(ctx.OriginName) ? ctx.EffectName : $"{ctx.OriginName} · {ctx.EffectName}";
        foreach (var dmg in ctx.Damages)
        {
            targetHealthComponent.ApplyHitDamage(dmg.Value, ctx.Source, name, ctx);
            if (!ctx.SuppressAilments) ApplyDamageTypeAilment(dmg.Value.Type, dmg.Value.AilmentChance, ctx);
        }

        if (!targetHealthComponent.IsDead)
        {
            foreach (var mod in hitMods)
            {
                mod.ApplyAfter(ctx);
            }
        }
    }

    private static void ApplyDamageTypeAilment(DamageType type, float ailmentChance, HitContext hit)
    {
        var attacker = hit.Source;
        var target = hit.Target;
        if (!target.TryGetComponent<BuffManagerComponent>(out var buffManagerComponent))
        {
            return;
        }

        var rnd = GameplayRandom.Create();
        var chance = rnd.NextDouble();
        if (chance > ailmentChance)
        {
            return;
        }

        switch (type)
        {
            case DamageType.Fire:
                buffManagerComponent.ApplyBuff(new BurnDebuff(attacker, target) { OriginName = hit.OriginName });
                break;
            case DamageType.Physical:
                break;
            case DamageType.Poison:
                buffManagerComponent.ApplyBuff(new PoisonDebuff(attacker, target) { OriginName = hit.OriginName });
                break;
            case DamageType.Ice:
                buffManagerComponent.ApplyBuff(new Frost(attacker, target));
                break;
            case DamageType.Lightning:
                buffManagerComponent.ApplyBuff(new ShockDebuff(attacker, target));
                break;
            case DamageType.Darkness:
                buffManagerComponent.ApplyBuff(new Darkness(attacker, target));
                break;
            case DamageType.Holy:
                break;
            case DamageType.True:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }
    }
}
