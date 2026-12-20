using System;

namespace CardBase.Scripts.Abilities;

internal sealed class StackComboHitModifier(
    Ability ability, Action<ComboBuff, int, HitContext> onSpend = null) : IHitModifier
{
    public void ApplyBefore(HitContext hit)
    {
        var rule = CombatCombos.GetRule(ability.GUID);
        if (rule?.HitDamageType is not { } type || !hit.Damages.TryGetValue(type, out var damage)
            || !hit.Target.TryGetComponent(out BuffManagerComponent buffs)) return;

        var result = CombatCombos.Evaluate(ability.GUID, ability.UpdateCounter, buffs);
        if (!result.IsActive) return;

        damage.DamageNumber = damage.DamageNumber * result.DamageMultiplier + result.AddedDamage;
        foreach (var buff in rule.Spends)
        {
            var count = buffs.ConsumeComboStacks(buff);
            if (hit.Source is PlayerScripts.PlayerCharacter p) p.ItemManagerComponent.Advance(0, count);
            if (count > 0) onSpend?.Invoke(buff, count, hit);
        }

        hit.ComboTriggered = rule.Cue;
    }

    public void ApplyAfter(HitContext hit) { }
}
