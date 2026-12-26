using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.GameSettings;

namespace CardBase.Scripts.PlayerScripts;

internal sealed class Milestone
{
    private static readonly List<Milestone> All = new();
    private readonly StatType stat;
    private readonly string name;
    private readonly string thresholdKey;
    private Milestone(StatType stat, string name)
    {
        this.stat = stat;
        this.name = name;
        thresholdKey = name + "At";
        All.Add(this);
    }

    private float Threshold => GameplayConfigManager.Tune(thresholdKey, float.PositiveInfinity);
    internal float Value(float current) => current >= Threshold ? GameplayConfigManager.Tune(name, 0) : 0;
    internal float For(PlayerCharacter p) => Value(p.StatBlock.BuildStat(stat));

    internal static IEnumerable<IGrouping<StatType, Milestone>> Active(PlayerCharacter player) =>
        All.Where(m => m.For(player) > 0).GroupBy(m => m.stat);

    internal static string Format(StatType stat, float value) => stat switch
    {
        StatType.GlobalAilmentChance or StatType.Healing or StatType.GlobalDamage => $"{value * 100:0.##}%",
        StatType.CritChance => $"{value:0.##}%",
        _ => $"{value:0.##}"
    };

    internal string Effect
    {
        get
        {
            var value = Value(Threshold);
            var pct = $"{100 * value:0.##}%";
            var effect = name switch
            {
                "Regen" => $"Regenerate {pct} of max Life per second",
                "Size" => $"+{pct} size and reach",
                "Stability" or "Poise" => $"{pct} less knockback",
                "Shockwave" => $"Movement deals {pct} max Life as shockwave damage",
                "Reflect" => $"Reflect {pct} of armor when an enemy hits you",
                "Physical" => $"Add {pct} of armor to physical damage",
                "Retaliate" => $"Taking damage releases {pct} of armor as a shockwave",
                "Resistance" => $"{pct} shorter burn, frost and shock",
                "Ward" => $"Periodically gain {pct} of shield as a barrier",
                "Break" => $"Broken barriers deal {pct} of shield as Lightning",
                "Discharge" => $"Periodically deal {pct} of shield as Lightning",
                "Impact" or "Precision" => $"+{pct} critical damage",
                "Haste" => $"Critical hits reduce cooldowns by {value:0.##} s",
                "Tiers" => "Every 100% crit chance guarantees one crit. Any remainder rolls for another.",
                "Momentum" => $"+{pct} speed on starts and reversals",
                "Trail" => $"Leave a trail dealing {value} Fire damage",
                "Afterimage" => $"Delayed movement pulses deal {value} Fire damage",
                "Contact" => $"Deal {value} damage when moving through enemies",
                "Duration" => $"+{pct} damage-over-time duration",
                "Intensity" => $"+{pct} ailment damage",
                "Applications" => "Excess chance grants additional applications",
                "Spread" => $"Spread ailments within {value} px",
                "Recovery" => $"+{pct} regeneration",
                "Overheal" => $"Gain {pct} of excess healing as a barrier",
                "Pulse" => $"Healing pulses deal {pct} of Life restored",
                "Surge" => $"Overhealing temporarily grants {pct} more damage",
                "Power" => $"{pct} more damage",
                _ => name
            };
            return $"{Format(stat, Threshold)} · {effect}";
        }
    }

    internal static string Describe(StatType stat, float current, float? proposed = null) =>
        string.Concat(All.Where(m => m.stat == stat && m.Value(m.Threshold) > 0 && (!proposed.HasValue || current < m.Threshold && proposed >= m.Threshold))
            .Select(m => $"\n{(proposed.HasValue ? "Unlocks" : current >= m.Threshold ? "Active" : "At")} {m.Effect}"));

    internal static readonly Milestone Regen = new(StatType.Life, "Regen");
    internal static readonly Milestone Size = new(StatType.Life, "Size");
    internal static readonly Milestone Stability = new(StatType.Life, "Stability");
    internal static readonly Milestone Shockwave = new(StatType.Life, "Shockwave");
    internal static readonly Milestone Poise = new(StatType.Armor, "Poise");
    internal static readonly Milestone Reflect = new(StatType.Armor, "Reflect");
    internal static readonly Milestone Physical = new(StatType.Armor, "Physical");
    internal static readonly Milestone Retaliate = new(StatType.Armor, "Retaliate");
    internal static readonly Milestone Resistance = new(StatType.EnergyShield, "Resistance");
    internal static readonly Milestone Ward = new(StatType.EnergyShield, "Ward");
    internal static readonly Milestone Break = new(StatType.EnergyShield, "Break");
    internal static readonly Milestone Discharge = new(StatType.EnergyShield, "Discharge");
    internal static readonly Milestone Impact = new(StatType.CritChance, "Impact");
    internal static readonly Milestone Precision = new(StatType.CritChance, "Precision");
    internal static readonly Milestone Haste = new(StatType.CritChance, "Haste");
    internal static readonly Milestone Tiers = new(StatType.CritChance, "Tiers");
    internal static readonly Milestone Momentum = new(StatType.MovementSpeed, "Momentum");
    internal static readonly Milestone Trail = new(StatType.MovementSpeed, "Trail");
    internal static readonly Milestone Afterimage = new(StatType.MovementSpeed, "Afterimage");
    internal static readonly Milestone Contact = new(StatType.MovementSpeed, "Contact");
    internal static readonly Milestone Duration = new(StatType.GlobalAilmentChance, "Duration");
    internal static readonly Milestone Intensity = new(StatType.GlobalAilmentChance, "Intensity");
    internal static readonly Milestone Applications = new(StatType.GlobalAilmentChance, "Applications");
    internal static readonly Milestone Spread = new(StatType.GlobalAilmentChance, "Spread");
    internal static readonly Milestone Recovery = new(StatType.Healing, "Recovery");
    internal static readonly Milestone Overheal = new(StatType.Healing, "Overheal");
    internal static readonly Milestone Pulse = new(StatType.Healing, "Pulse");
    internal static readonly Milestone Surge = new(StatType.Healing, "Surge");
    internal static readonly Milestone Power = new(StatType.GlobalDamage, "Power");
}
