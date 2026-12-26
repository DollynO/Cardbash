using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.PlayerScripts;
using Godot;
using Godot.Collections;
using DamageSources = Godot.Collections.Dictionary<string, float>;
using DamageSourceMap = Godot.Collections.Dictionary<int, Godot.Collections.Dictionary<string, float>>;

namespace CardBase.Scripts;

public partial class StatblockComponent : Node2D, IComponent
{
    public IEntityComponent Parent { get; set; }
    public bool ReplicateStats { get; set; } = true;

    public StatblockComponent()
    {
        Name = nameof(StatblockComponent);
    }

    public void SetParent(IEntityComponent component)
    {
        this.Parent = component;
    }

    public event Action<StatType, float> StatChanged;
    public Dictionary ReplicatedCurrent = new();

    private readonly StatBlock _stats = new();
    private readonly System.Collections.Generic.Dictionary<StatType, StatFormula> previewFormulas = new();

    internal bool TryPreviewItem(StatModifier item, out float value)
    {
        value = 0;
        if (!previewFormulas.TryGetValue(item.Stat, out var formula)) return false;
        value = Adjust(item.Stat, formula.Evaluate(item));
        return true;
    }
    private readonly System.Collections.Generic.Dictionary<StatType, DamageSources> damageItemSources = new();

    internal IEnumerable<KeyValuePair<string, float>> DamageItemSources(StatType stat) =>
        damageItemSources.TryGetValue(stat, out var sources) ? sources : Enumerable.Empty<KeyValuePair<string, float>>();

    public static readonly IReadOnlyDictionary<DamageType, StatType> DamageBonusStats =
        new System.Collections.Generic.Dictionary<DamageType, StatType>
        {
            [DamageType.Physical] = StatType.DmgPhysicalBonus,
            [DamageType.Poison] = StatType.DmgPoisonBonus,
            [DamageType.Fire] = StatType.DmgFireBonus,
            [DamageType.Ice] = StatType.DmgIceBonus,
            [DamageType.Lightning] = StatType.DmgLightningBonus,
            [DamageType.Darkness] = StatType.DmgDarknessBonus,
            [DamageType.Holy] = StatType.DmgHolyBonus,
        };
    
    public static readonly IReadOnlyDictionary<StatType, (DamageType, DamageType)> DamageConversionStats =
        new System.Collections.Generic.Dictionary<StatType, (DamageType, DamageType)>
        {
            [StatType.DmgConvertFireFrost] = (DamageType.Fire, DamageType.Ice),
            [StatType.DmgConvertFireLightning] = (DamageType.Fire, DamageType.Lightning),
            [StatType.DmgConvertFrostFire] = (DamageType.Ice, DamageType.Fire),
            [StatType.DmgConvertFrostLightning] = (DamageType.Ice, DamageType.Lightning),
            [StatType.DmgConvertLightningFrost] = (DamageType.Lightning, DamageType.Ice),
            [StatType.DmgConvertLightningFire] = (DamageType.Lightning, DamageType.Fire),
            [StatType.DmgConvertFireDarkness] = (DamageType.Fire, DamageType.Darkness),
            [StatType.DmgConvertFireHoly] = (DamageType.Fire, DamageType.Holy),
            [StatType.DmgConvertFrostDarkness] = (DamageType.Ice, DamageType.Darkness),
            [StatType.DmgConvertFrostHoly] = (DamageType.Ice, DamageType.Holy),
            [StatType.DmgConvertLightningDarkness] = (DamageType.Lightning, DamageType.Darkness),
            [StatType.DmgConvertLightningHoly] = (DamageType.Lightning, DamageType.Holy),
        };


    public List<DamageModifier> GetDamageModifiers() => GetDamageModifiers(GetStat);

    internal List<DamageModifier> GetDamageModifiers(Func<StatType, float> value)
    {
        var modifiers = new List<DamageModifier>();

        foreach (var (damageType, statType) in DamageBonusStats)
        {
            AddDamageModifier(modifiers, damageType, value(statType));
        }

        foreach (var conv in DamageConversionStats)
        {
            
            AddDamageConverterModifier(modifiers, conv.Value.Item1, conv.Value.Item2, value(conv.Key));
        }

        return modifiers;
    }

    private static void AddDamageModifier(List<DamageModifier> modifiers, DamageType damageType, float value)
    {
        if (Math.Abs(value) < 0.0001f)
        {
            return;
        }

        modifiers.Add(new DamageModifier
        {
            TargetDamageType = damageType,
            OutputDamageType = damageType,
            Type = DamageModifierType.Modifier,
            Value = value,
        });
    }

    private static void AddDamageConverterModifier(List<DamageModifier> modifiers, DamageType sourceType,
        DamageType targetType, float value)
    {
        if (Math.Abs(value) < 0.0001f)
        {
            return;
        }
        
        modifiers.Add(new DamageModifier()
        {
            TargetDamageType = sourceType,
            OutputDamageType = targetType,
            Type = DamageModifierType.Conversion,
            Value = value,
        });
    }

    public override void _Ready()
    {
        Name = nameof(StatblockComponent);
    }

    public void Define(StatType stat, float baseValue, float? minValue = null, float? maxValue = null)
    {
        var dict = new Godot.Collections.Dictionary<int, float>()
        {
            {(int)stat, baseValue}
        };

        if (!Multiplayer.IsServer())
        {
            if (!ReplicateStats)
            {
                updateStat(dict);
            }

            return;
        }

        _stats.Define(stat, baseValue, minValue, maxValue);
        SyncStats(dict);
    }

    private readonly HashSet<string> temporary = new();
    private readonly System.Collections.Generic.Dictionary<StatType, float> permanent = new();

    internal void AddTemporary(StatModifier modifier)
    {
        temporary.Add(modifier.SourceId);
        AddModifiers(modifier);
    }

    internal float BuildStat(StatType stat) =>
        GameSettings.GameplayConfigManager.Tune("temporaryMilestones", 0) > 0 || !permanent.TryGetValue(stat, out var raw)
            ? GetStat(stat) : Adjust(stat, raw);

    public float GetStat(StatType stat)
    {
        if (!ReplicatedCurrent.ContainsKey((int)stat)) return 0;

        return Adjust(stat, (float)ReplicatedCurrent[(int)stat]);
    }

    private float Adjust(StatType stat, float value)
    {
        if (Parent is not PlayerCharacter { ItemManagerComponent: { } items }) return value;
        return stat switch
        {
            StatType.Armor or StatType.EnergyShield when items.Count(Items.Chaos.ImmortalFlesh) > 0 => 0,
            StatType.Life => Mathf.Max(1, value * items.LifeFactor),
            StatType.Armor => value * items.Factor(Items.Chaos.Juggernaut) * (1 - items.Effect("Corrode")),
            StatType.MovementSpeed => value * items.SpeedFactor,
            _ => value
        };
    }

    public void SetBaseStat(StatType stat, float value)
    {
        if (!Multiplayer.IsServer()) return;

        _stats.SetBase(stat, value);
        SyncStats(new Godot.Collections.Dictionary<int, float>
        {
            { (int)stat, _stats.Get(stat) },
        });
    }

    public void AddDamageConverter(DamageType source, DamageType target, float convertValue)
    {
        
    }
    
    public void AddModifiers(StatModifier modifier)
    {
        AddModifiers(new[] { modifier });
    }

    public void AddModifiers(IEnumerable<StatModifier> modifiers)
    {
        if (!Multiplayer.IsServer()) return;

        var dict = new Godot.Collections.Dictionary<int, float>();
        foreach (var modifier in modifiers)
        {
            var affectedKeys = _stats.AddSourceMods(
                modifier.SourceId,
                modifier.Stat,
                new[] { (modifier.Op, modifier.Value) });

            foreach (var (statType, value) in affectedKeys)
            {
                dict[(int)statType] = value;
            }
        }

        SyncStats(dict);
    }

    public void RemoveModifierSource(string sourceId)
    {
        if (!Multiplayer.IsServer()) return;

        temporary.Remove(sourceId);
        var affectedKeys = _stats.RemoveSource(sourceId);
        var dict = new Godot.Collections.Dictionary<int, float>(affectedKeys.ToDictionary(kvp => (int)kvp.Key, kvp => kvp.Value));
        SyncStats(dict);
    }

    private void SyncStats(Godot.Collections.Dictionary<int, float> stats)
    {
        // Send item provenance with the stat so an open tooltip also updates when a capped total stays the same.
        var sources = new DamageSourceMap();
        var formulas = new Godot.Collections.Dictionary<int, float[]>();
        if (Parent is PlayerCharacter player)
        {
            foreach (var key in stats.Keys)
            {
                var stat = (StatType)key;
                var formula = _stats.Formula(stat);
                var build = _stats.Formula(stat, temporary).Evaluate();
                if (!previewFormulas.TryGetValue(stat, out var previous) || previous != formula ||
                    !permanent.TryGetValue(stat, out var old) || old != build)
                    formulas.Add(key, new[] { formula.Flat, formula.Percent, formula.Multiplier, formula.Min, formula.Max, build });
                if (!DamageBonusStats.Values.Contains(stat) && !DamageConversionStats.ContainsKey(stat)) continue;
                var itemGroups = player.ItemManagerComponent.Items
                    .Select(item => (item.DisplayName, Value: _stats.GetFlatAddition(item.InstanceGuid, stat)))
                    .Where(item => item.Value != 0).GroupBy(item => item.DisplayName);
                var contributions = new DamageSources();
                foreach (var group in itemGroups)
                {
                    var count = group.Count();
                    contributions[count == 1 ? group.Key : $"{group.Key} ×{count}"] = group.Sum(i => i.Value);
                }
                if (contributions.Count > 0 || damageItemSources.ContainsKey(stat)) sources.Add(key, contributions);
            }
        }
        if (ReplicateStats)
        {
            Rpc(MethodName.updateStat, stats, sources, formulas);
        }
        else
        {
            updateStat(stats, sources, formulas);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void updateStat(Godot.Collections.Dictionary<int, float> stats, DamageSourceMap sources = null,
        Godot.Collections.Dictionary<int, float[]> formulas = null)
    {
        foreach (var (key, value) in stats)
        {
            var formulaChanged = formulas != null && formulas.ContainsKey(key);
            if (formulaChanged)
            {
                var f = formulas[key];
                permanent[(StatType)key] = f[5];
                previewFormulas[(StatType)key] = new(f[0], f[1], f[2], f[3], f[4]);
            }
            if (sources != null && sources.TryGetValue(key, out var items))
            {
                if (items.Count == 0) damageItemSources.Remove((StatType)key);
                else damageItemSources[(StatType)key] = items;
            }
            else if (!formulaChanged && ReplicatedCurrent.TryGetValue(key, out var previous) && previous.AsSingle() == value) continue;
            ReplicatedCurrent[key] = value;
            StatChanged?.Invoke((StatType)key, value);
        }
    }

    public string GetStatDebugText()
    {
        var sb = new StringBuilder();
        foreach (var value in Enum.GetValues<StatType>())
        {
            if (ReplicatedCurrent.ContainsKey((int)value))
            {
                sb.AppendLine($"{value} : {ReplicatedCurrent[(int)value]}");
            }
        }

        return sb.ToString();
    }
}
