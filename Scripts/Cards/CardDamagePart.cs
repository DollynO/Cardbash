using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities;
using Godot;

namespace CardBase.Scripts.Cards;

internal sealed record CardDamagePart(string Label, float Amount, DamageType Element)
{
    internal Dictionary<DamageType, Damage> Calculate(IEnumerable<DamageModifier> modifiers) =>
        DamageCalculator.CalculateOutgoingDamage(new Dictionary<DamageType, Damage>
        {
            [Element] = new() { Type = Element, DamageNumber = Amount }
        }, modifiers);

    internal string Breakdown(StatblockComponent stats)
    {
        var lines = new List<string> { $"[b]{Label}[/b]", "Base   " + CardPresentation.DamageAmount(Amount, Element) };
        var applied = new List<DamageModifier>();
        var previous = Calculate(applied);
        var modifiers = stats?.GetDamageModifiers() ?? new List<DamageModifier>();
        // Show the change made by each source in combat order. The calculator handles competing conversions and caps.
        foreach (var modifier in modifiers.OrderBy(m => m.Type != DamageModifierType.Conversion))
        {
            bool conversion = modifier.Type == DamageModifierType.Conversion;
            if (conversion && modifier.TargetDamageType != Element) continue;
            var stat = conversion ? StatblockComponent.DamageConversionStats.First(pair =>
                pair.Value == (modifier.TargetDamageType, modifier.OutputDamageType)).Key :
                StatblockComponent.DamageBonusStats[modifier.OutputDamageType];
            var sources = stats.DamageItemSources(stat).ToList();
            float itemSum = sources.Sum(source => source.Value);
            float other = modifier.Value - (conversion ? Mathf.Clamp(itemSum, 0, 100) : itemSum);
            if (!Mathf.IsZeroApprox(other)) sources.Insert(0, new("Other modifiers", other));
            var step = modifier with { Value = 0 };
            applied.Add(step);
            for (int i = 0; i < sources.Count; i++)
            {
                var source = sources[i];
                step.Value = i == sources.Count - 1 ? modifier.Value : step.Value + source.Value;
                var current = Calculate(applied);
                var changes = new List<string>();
                foreach (var type in previous.Keys.Union(current.Keys))
                {
                    float delta = (current.GetValueOrDefault(type)?.DamageNumber ?? 0) -
                                  (previous.GetValueOrDefault(type)?.DamageNumber ?? 0);
                    if (Math.Abs(delta) >= 0.005f) changes.Add(CardPresentation.DamageAmount(delta, type, signed: true));
                }
                if (changes.Count > 0)
                    lines.Add($"{CardPresentation.Escape(source.Key)}   {string.Join("  ", changes)}");
                previous = current;
            }
        }
        if (lines.Count == 2) lines.Add("No damage modifiers apply.");
        var total = previous.Values.Select(d => CardPresentation.DamageAmount(d.DamageNumber, d.Type));
        lines.Add("[b]Outgoing[/b]   " + string.Join(" + ", total.DefaultIfEmpty("0")));
        return string.Join("\n", lines);
    }

    internal string Total(IEnumerable<DamageModifier> modifiers) => string.Join(" + ",
        Calculate(modifiers).Values.Select(d => CardPresentation.DamageAmount(d.DamageNumber, d.Type)).DefaultIfEmpty("0"));
}
