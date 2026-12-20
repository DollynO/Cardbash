using static CardBase.Scripts.Items.Chaos;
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
        if (ctx.Path?.Generation is not > 0 && ctx.Source.TryGetComponent<AbilityComponent>(out var component) && !string.IsNullOrEmpty(ctx.AbilityGuid))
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
            if (mod is not BlessedGuard) mod.ApplyBefore(ctx);

        var damageMods = new List<DamageModifier>();
        if (ctx.Source.TryGetComponent<StatblockComponent>(out var srcStatblock))
        {
            damageMods.AddRange(srcStatblock.GetDamageModifiers());
        }

        ctx.Target.TryGetComponent<StatblockComponent>(out var targetStatblock);        
        ctx.Source.TryGetComponent<StatblockComponent>(out var sourceStatblock);        
        ctx.Path ??= new Branch();
        var attacker = ctx.Source as PlayerCharacter;
        var victim = ctx.Target as PlayerCharacter;
        var enemy = attacker != null && victim != null && attacker.TeamId != victim.TeamId;
        if (ctx.Family is ThornKing or BloodNova or Combustion or Conductor)
        {
            damageMods.Clear();
            sourceStatblock = null;
        }
        else if (attacker != null && ctx.Damages.Count > 0)
        {
            var inv = attacker.ItemManagerComponent;
            var factor = inv.OffensiveFactor(ctx.Direct) * ctx.Path.Strength;
            if (ctx.Direct)
            {
                if (ctx.Volume?.IsMeleeStrike == true)
                    ctx.Damages.Values.First().DamageNumber += inv.MeleeBonus;
                if (enemy && inv.Count(GiantSlayer) > 0)
                {
                    ctx.Damages.TryAdd(DamageType.Physical, new Damage { Type = DamageType.Physical });
                    ctx.Damages[DamageType.Physical].DamageNumber += targetHealthComponent.MaxHealth * inv.Bonus(GiantSlayer);
                }
            }
            foreach (var packet in ctx.Damages.Values) packet.DamageNumber *= factor;
        }
        foreach (var mod in hitMods)
            if (mod is BlessedGuard) mod.ApplyBefore(ctx);
        if (!ctx.Damages.Values.Any(d => d.DamageNumber > 0)) return;
        DamageCalculator.CalculateTotalDamage(ctx.Damages, damageMods, targetStatblock, sourceStatblock);

        if (string.IsNullOrEmpty(ctx.OriginName) && !string.IsNullOrEmpty(ctx.AbilityGuid))
            ctx.OriginName = GameSettings.GameplayConfigManager.GetEntry(GameSettings.GameplayConfigKind.Ability, ctx.AbilityGuid)?.DisplayName;
        var name = string.IsNullOrWhiteSpace(ctx.EffectName) || ctx.OriginName == ctx.EffectName ? ctx.OriginName :
            string.IsNullOrWhiteSpace(ctx.OriginName) ? ctx.EffectName : $"{ctx.OriginName} · {ctx.EffectName}";
        var before = targetHealthComponent.CurrentHealth;
        if (enemy && before > 0)
        {
            var sum = ctx.Damages.Values.Sum(d => d.DamageNumber);
            if (sum > 0)
            {
                var ratio = victim.ItemManagerComponent.Defend(sum, attacker, ctx.Direct, ctx.Path) / sum;
                foreach (var packet in ctx.Damages.Values) packet.DamageNumber *= ratio;
            }
        }
        foreach (var dmg in ctx.Damages)
        {
            targetHealthComponent.ApplyHitDamage(dmg.Value, ctx.Source, name, ctx);
            if (!ctx.SuppressAilments) ApplyDamageTypeAilment(dmg.Value.Type, dmg.Value.AilmentChance, ctx);
        }

        targetHealthComponent.Steal(ctx.Source, before - targetHealthComponent.CurrentHealth, ctx.Path);
        if (enemy && before > targetHealthComponent.CurrentHealth)
            attacker.ItemManagerComponent.Contact(ctx, victim, before - targetHealthComponent.CurrentHealth);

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
                buffManagerComponent.ApplyBuff(new BurnDebuff(attacker, target) { OriginName = hit.OriginName, Path = hit.Path });
                break;
            case DamageType.Physical:
                break;
            case DamageType.Poison:
                buffManagerComponent.ApplyBuff(new PoisonDebuff(attacker, target) { OriginName = hit.OriginName, Path = hit.Path });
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
