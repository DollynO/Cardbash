using static CardBase.Scripts.Items.Chaos;
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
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
        if (attacker != null && ctx.Path.Root.OriginalAttacker == 0)
        {
            ctx.Path.Root.OriginalAttacker = attacker.GetInstanceId();
            ctx.Path.Root.AbilityGuid = ctx.AbilityGuid;
        }
        var enemy = attacker != null && victim != null && attacker.TeamId != victim.TeamId;
        if (ctx.Inherited || ctx.Family is PlagueEngine or Conductor)
        {
            damageMods.Clear();
            sourceStatblock = null;
        }
        else if (attacker != null && ctx.Damages.Count > 0)
        {
            var inv = attacker.ItemManagerComponent;
            var factor = inv.OffensiveFactor(ctx.Direct) * ctx.Path.Strength;
            factor *= inv.BuildHit(ctx);
            if (ctx.Direct)
            {
                if (ctx.Volume?.IsMeleeStrike == true)
                {
                    factor *= ctx.Volume.StrikePower;
                    if (ctx.Target is Node opponent && ctx.Target is ITeamAffiliation team && attacker.TeamId != team.TeamId)
                        inv.MeleeHit(ctx.Volume, opponent.GetInstanceId());
                }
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
        DamageCalculator.CalculateTotalDamage(ctx.Damages, damageMods, targetStatblock, sourceStatblock, ctx);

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

    internal static void ApplyDamageTypeAilment(DamageType type, float ailmentChance, HitContext hit)
    {
        var attacker = hit.Source;
        var target = hit.Target;
        if (!target.TryGetComponent<BuffManagerComponent>(out var buffManagerComponent))
        {
            return;
        }

        var rnd = GameplayRandom.Create();
        var chance = rnd.NextDouble();
        if (ailmentChance > 1 && attacker is PlayerCharacter source && Milestone.Applications.For(source) == 0)
            ailmentChance = Math.Min(1, ailmentChance);
        var applications = (int)Math.Min(ActionBudget.Capacity, Math.Floor(ailmentChance));
        if (applications < ActionBudget.Capacity && chance < ailmentChance - applications) applications++;
        if (applications <= 0)
        {
            return;
        }

        if (attacker is PlayerCharacter player && target is PlayerCharacter victim && player.TeamId != victim.TeamId &&
            type is DamageType.Fire or DamageType.Ice or DamageType.Lightning or DamageType.Poison or DamageType.Darkness)
            player.ItemManagerComponent.Spread(hit, victim, type);
        for (var i = 0; i < applications; i++)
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
