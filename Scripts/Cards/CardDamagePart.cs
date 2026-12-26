using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities;
using Godot;

namespace CardBase.Scripts.Cards;

internal sealed record CardDamagePart(string Label, float Amount, DamageType Element)
{
    internal readonly List<string> Conditional = new();
    internal readonly List<(string Name, float Factor)> Factors = new();
    internal readonly List<(string Name, DamageType Type, float Value)> Flats = new();

    internal Dictionary<DamageType, Damage> Calculate(IEnumerable<DamageModifier> modifiers, bool scaled = true)
    {
        var raw = new Dictionary<DamageType, Damage> { [Element] = new() { Type = Element, DamageNumber = Amount } };
        foreach (var (_, type, value) in Flats)
        {
            if (!raw.ContainsKey(type)) raw[type] = new Damage { Type = type };
            raw[type].DamageNumber += value;
        }
        if (scaled)
            foreach (var (_, factor) in Factors)
                foreach (var packet in raw.Values) packet.DamageNumber *= factor;
        return DamageCalculator.CalculateOutgoingDamage(raw, modifiers);
    }

    internal string Breakdown(StatblockComponent stats)
    {
        var lines = new List<string> { $"[b]{Label}[/b]", "Base   " + CardPresentation.DamageAmount(Amount, Element) };
        foreach (var (name, type, value) in Flats)
            lines.Add($"{name}   " + CardPresentation.DamageAmount(value, type, signed: true));
        var applied = new List<DamageModifier>();
        var previous = Calculate(applied, scaled: false);
        var modifiers = stats?.GetDamageModifiers() ?? new List<DamageModifier>();
        // Show the change made by each source in combat order. The calculator handles competing conversions and caps.
        foreach (var modifier in modifiers.OrderBy(m => m.Type != DamageModifierType.Conversion))
        {
            bool conversion = modifier.Type == DamageModifierType.Conversion;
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
                var current = Calculate(applied, scaled: false);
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
        foreach (var (name, factor) in Factors)
        {
            var changes = previous.Values.Select(d =>
                CardPresentation.DamageAmount(d.DamageNumber * (factor - 1), d.Type, signed: true));
            lines.Add($"{name} ×{factor:0.###}   {string.Join("  ", changes)}");
            foreach (var packet in previous.Values) packet.DamageNumber *= factor;
        }
        if (lines.Count == 2 && Conditional.Count == 0) lines.Add("No damage modifiers apply.");
        var total = previous.Values.Select(d => CardPresentation.DamageAmount(d.DamageNumber, d.Type));
        lines.Add("[b]Outgoing[/b]   " + string.Join(" + ", total.DefaultIfEmpty("0")));
        if (Conditional.Count > 0)
        {
            lines.Add("[b]Conditional · excluded from total[/b]");
            lines.AddRange(Conditional);
        }
        return string.Join("\n", lines);
    }

    internal string Total(IEnumerable<DamageModifier> modifiers) => string.Join(" + ",
        Calculate(modifiers).Values.Select(d => CardPresentation.DamageAmount(d.DamageNumber, d.Type)).DefaultIfEmpty("0"));
}
