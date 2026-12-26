using System.Text.RegularExpressions;

namespace CardBase.Scripts.PlayerScripts;

internal static class StatDisplay
{
    internal static string Name(StatType stat) => stat switch
    {
        StatType.IncreasedAOERange => "Blast radius bonus",
        StatType.AddPullRadius => "Pull radius bonus",
        StatType.AddPullStrength => "Pull strength bonus",
        StatType.IncreasedMinionLife => "Minion Life bonus",
        StatType.Life => "Maximum Life",
        StatType.CritBonus => "Critical damage bonus",
        StatType.CritChance => "Critical chance",
        StatType.GlobalAilmentChance => "Ailment chance",
        StatType.CooldownReduction => "Cooldown duration",
        StatType.AbilityDelayReduction => "Shared delay reduction",
        _ when StatblockComponent.DamageConversionStats.TryGetValue(stat, out var conversion) =>
            $"{conversion.Item1} → {conversion.Item2}",
        _ => Regex.Replace(stat.ToString().Replace("Dmg", "").Replace("Bonus", "Damage"), "([a-z])([A-Z])", "$1 $2")
    };

    internal static string Format(StatType stat, float value) => stat switch
    {
        StatType.CritChance or StatType.AbilityDelayReduction => $"{value:0.##}%",
        StatType.ProjectileBounceCount or StatType.ProjectilePierceCount when value < 0 => "Default",
        StatType.Life or StatType.MovementSpeed or StatType.Armor or StatType.EnergyShield or
            StatType.Darkness or StatType.Blinding or StatType.ProjectileBounceCount or StatType.ProjectilePierceCount
            or StatType.AddPullRadius or StatType.AddPullStrength => $"{value:0.##}",
        _ when StatblockComponent.DamageConversionStats.ContainsKey(stat) => $"{value:0.##}%",
        _ => $"{100 * value:0.##}%"
    };
}
