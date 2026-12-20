using System;
using System.Collections.Generic;
using System.Linq;

namespace CardBase.Scripts.GameSettings;

public sealed class CatchupBalance
{
    public int[] OutsideCountWeights { get; set; } = { 40, 35, 20, 4, 1 };
    public float ItemPoints { get; set; } = 10;
    public float PointsPerDamagePercent { get; set; } = 1;
    public float PointsPerSpeedPercent { get; set; } = .5f;
    public float PointsPerLifestealPercent { get; set; } = 1;
    public float PointsPerStationaryHpPerSecond { get; set; } = 5;
    public Dictionary<string, float> FlatBoons { get; set; } = new()
    {
        ["Life"] = 8, ["Armor"] = 10, ["EnergyShield"] = 5, ["MovementSpeed"] = 10, ["CritChance"] = 1
    };

    internal bool IsValid => OutsideCountWeights is { Length: 5 } && OutsideCountWeights.All(w => w >= 0)
        && OutsideCountWeights.Any(w => w > 0) && ItemPoints > 0 && PointsPerDamagePercent > 0
        && PointsPerSpeedPercent > 0 && PointsPerLifestealPercent > 0 && PointsPerStationaryHpPerSecond > 0
        && FlatBoons is { Count: > 0 } && FlatBoons.Values.All(value => value > 0);

    internal float Damage(float share) => Units(PointsPerDamagePercent, share) / 100;
    internal float Speed(float share) => Units(PointsPerSpeedPercent, share) / 100;
    internal float Lifesteal => Units(PointsPerLifestealPercent, 1) / 100;
    internal float StationaryRate => Units(PointsPerStationaryHpPerSecond, 1);
    private float Units(float cost, float share) => cost > 0 ? ItemPoints * share / cost : 0;

    internal int RollCount(Random rng)
    {
        var weights = OutsideCountWeights;
        var roll = rng.NextInt64(weights.Sum(w => (long)w));
        for (var i = 0; i < weights.Length; i++)
            if ((roll -= weights[i]) < 0) return i + 1;
        throw new InvalidOperationException();
    }
}
