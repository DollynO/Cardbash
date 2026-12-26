using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Items;
using Godot;

namespace CardBase.Scripts.GameSettings;

public enum GameplayConfigKind
{
    Ability,
    Item,
    Reward,
}

public sealed class GameplayConfigDocument
{
    [JsonPropertyName("balance")]
    public Dictionary<string, float> Balance { get; set; } = new();

    [JsonPropertyName("catchUp")]
    public CatchupBalance CatchUp { get; set; }

    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("abilities")]
    public Dictionary<string, GameplayConfigEntry> Abilities { get; set; } = new();

    [JsonPropertyName("items")]
    public Dictionary<string, GameplayConfigEntry> Items { get; set; } = new();

    [JsonPropertyName("rewards")]
    public Dictionary<string, GameplayConfigEntry> Rewards { get; set; } = new();
}

public sealed class GameplayConfigEntry
{
    [JsonPropertyName("category")]
    public string Category { get; set; }

    [JsonPropertyName("tags")]
    public string[] Tags { get; set; }

    [JsonPropertyName("enabled")]
    public bool? Enabled { get; set; }

    [JsonPropertyName("behavior")]
    public string Behavior { get; set; }

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("upgrades")]
    public string[] Upgrades { get; set; }

    [JsonPropertyName("iconPath")]
    public string IconPath { get; set; }

    [JsonPropertyName("cooldown")]
    public double? Cooldown { get; set; }

    [JsonPropertyName("baseDamage")]
    public double? BaseDamage { get; set; }

    [JsonPropertyName("damageType")]
    public int? DamageType { get; set; }

    [JsonPropertyName("maxStack")]
    public int? MaxStack { get; set; }

    [JsonPropertyName("baseAilmentChance")]
    public double? BaseAilmentChance { get; set; }

    [JsonPropertyName("params")]
    public Dictionary<string, double> Params { get; set; } = new();

    public float GetParam(string name, float fallback)
    {
        return TryGetParam(name, out var value) ? (float)value : fallback;
    }

    internal bool TryGetParam(string name, out double value)
    {
        value = 0;
        if (Params == null) return false;
        // An explicit effect value in a host override takes precedence over its budget price.
        if (Params.TryGetValue(name, out value)) return true;
        var budget = GameplayConfigManager.ActiveConfig?.CatchUp?.ItemPoints ?? 10;
        if (Params.TryGetValue(name + "PointsPerPercent", out var cost) && cost > 0)
        {
            value = budget / cost / 100;
            return true;
        }
        if (!Params.TryGetValue(name + "PointsPerUnit", out cost) || cost <= 0) return false;
        value = budget / cost;
        return true;
    }

    public bool IsEmpty()
    {
        return Category == null && Tags == null && !Enabled.HasValue && string.IsNullOrWhiteSpace(Behavior)
               && string.IsNullOrWhiteSpace(DisplayName)
               && string.IsNullOrWhiteSpace(Description)
               && Upgrades == null
               && string.IsNullOrWhiteSpace(IconPath)
               && !Cooldown.HasValue
               && !BaseDamage.HasValue
               && !DamageType.HasValue
               && !MaxStack.HasValue
               && !BaseAilmentChance.HasValue
               && (Params == null || Params.Count == 0);
    }
}

public static class GameplayConfigManager
{
    private const string BaseConfigPath = "res://Config/card_base_config.json";
    private const string CustomConfigPath = "user://card_custom_config.json";
    private const double DiffTolerance = 0.0001;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    public static GameplayConfigDocument BaseConfig { get; private set; }
    public static GameplayConfigDocument CustomConfig { get; private set; }
    public static GameplayConfigDocument ActiveConfig { get; private set; }
    public static string ActiveHash { get; private set; } = string.Empty;

    public static event Action ConfigLoaded;

    public static void LoadHostConfig()
    {
        BaseConfig = LoadDocument(BaseConfigPath) ?? new GameplayConfigDocument();
        CustomConfig = LoadDocument(CustomConfigPath, BaseConfig.CatchUp) ?? new GameplayConfigDocument();
        ActiveConfig = Merge(BaseConfig, CustomConfig);
        ActiveHash = ComputeHash(Serialize(ActiveConfig));
        ConfigLoaded?.Invoke();
    }

    public static void EnsureLoaded()
    {
        if (ActiveConfig != null)
        {
            return;
        }

        LoadHostConfig();
    }

    public static bool LoadSyncedConfig(string json, string expectedHash, out string error)
    {
        error = string.Empty;
        var hash = ComputeHash(json);
        if (!string.IsNullOrWhiteSpace(expectedHash) && hash != expectedHash)
        {
            error = $"Gameplay config hash mismatch. Expected {expectedHash}, got {hash}.";
            return false;
        }

        var document = Deserialize(json);
        if (document == null)
        {
            error = "Failed to parse gameplay config JSON.";
            return false;
        }

        BaseConfig ??= LoadDocument(BaseConfigPath) ?? new GameplayConfigDocument();
        CustomConfig = new GameplayConfigDocument();
        ActiveConfig = document;
        ActiveHash = hash;
        ConfigLoaded?.Invoke();
        return true;
    }

    public static string GetMergedJson()
    {
        EnsureLoaded();
        return Serialize(ActiveConfig);
    }

    public static string GetMergedHash()
    {
        return ComputeHash(GetMergedJson());
    }

    public static IReadOnlyDictionary<string, GameplayConfigEntry> GetEntries(GameplayConfigKind kind)
    {
        EnsureLoaded();
        return GetMutableEntries(ActiveConfig, kind);
    }

    public static GameplayConfigEntry GetEntry(GameplayConfigKind kind, string guid)
    {
        EnsureLoaded();
        return GetMutableEntries(ActiveConfig, kind).GetValueOrDefault(guid);
    }

    public static void ResetEntry(GameplayConfigKind kind, string guid)
    {
        EnsureLoaded();
        var activeEntries = GetMutableEntries(ActiveConfig, kind);
        var baseEntries = GetMutableEntries(BaseConfig, kind);
        if (baseEntries.TryGetValue(guid, out var baseEntry))
        {
            activeEntries[guid] = Clone(baseEntry);
        }
        else
        {
            activeEntries.Remove(guid);
        }
    }

    public static void ResetAll()
    {
        EnsureLoaded();
        ActiveConfig = Clone(BaseConfig);
        CustomConfig = new GameplayConfigDocument();
        ActiveHash = ComputeHash(Serialize(ActiveConfig));
        ConfigLoaded?.Invoke();
    }

    public static void SaveActiveAsCustomConfig()
    {
        EnsureLoaded();
        CustomConfig = Diff(BaseConfig, ActiveConfig);
        var customJson = Serialize(CustomConfig);
        using var file = Godot.FileAccess.Open(CustomConfigPath, Godot.FileAccess.ModeFlags.Write);
        file.StoreString(customJson);
        ActiveHash = ComputeHash(Serialize(ActiveConfig));
        ConfigLoaded?.Invoke();
    }

    public static void ApplyToItem(Item item)
    {
        if (item == null)
        {
            return;
        }

        EnsureLoaded();
        if (ActiveConfig.Items.TryGetValue(item.GUID, out var entry))
        {
            item.ApplyGameplayConfig(entry);
        }
    }

    internal static float Tune(string key, float fallback) =>
        ActiveConfig?.Balance?.GetValueOrDefault(key, fallback) ?? fallback;

    public static float GetItemParam(string guid, string paramName, float fallback)
    {
        return GetEntry(GameplayConfigKind.Item, guid)?.GetParam(paramName, fallback) ?? fallback;
    }

    public static int GetItemParam(string guid, string paramName, int fallback)
    {
        return Mathf.RoundToInt(GetItemParam(guid, paramName, (float)fallback));
    }

    public static string ComputeHash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty));
        return Convert.ToHexString(bytes);
    }

    public static string Serialize(GameplayConfigDocument document)
    {
        return JsonSerializer.Serialize(document ?? new GameplayConfigDocument(), JsonOptions);
    }

    private static GameplayConfigDocument LoadDocument(string path, CatchupBalance inheritedBalance = null)
    {
        using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
        if (file == null)
        {
            return null;
        }

        return Deserialize(file.GetAsText(), inheritedBalance);
    }

    private static GameplayConfigDocument Deserialize(string json, CatchupBalance inheritedBalance = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var document = JsonSerializer.Deserialize<GameplayConfigDocument>(json, JsonOptions);
            if (document?.Abilities == null || document.Items == null || document.Rewards == null) return null;
            if (document.CatchUp != null)
            {
                if (inheritedBalance != null)
                {
                    var merged = JsonSerializer.SerializeToNode(inheritedBalance, JsonOptions).AsObject();
                    var root = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true });
                    foreach (var (key, value) in root["catchUp"].AsObject())
                        merged[key] = value?.DeepClone();
                    document.CatchUp = merged.Deserialize<CatchupBalance>(JsonOptions);
                }
                if (!document.CatchUp.IsValid)
                {
                    GD.PushWarning("Invalid catch-up costs, boon values or count weights. Using the base reward balance.");
                    document.CatchUp = inheritedBalance ?? new CatchupBalance();
                }
            }
            MigratePassiveCapacity(document, AbilityIds.AegisGuid, "maxCharges");
            MigratePassiveCapacity(document, AbilityIds.OrbitingIceShard, "maxProjectiles");
            return document;
        }
        catch (Exception e)
        {
            GD.PrintErr($"Invalid gameplay config JSON: {e.Message}");
            return null;
        }
    }

    private static void MigratePassiveCapacity(GameplayConfigDocument document, string guid, string oldKey)
    {
        if (document.Abilities.TryGetValue(guid, out var entry) && entry.Params != null
            && entry.Params.Remove(oldKey, out var capacity))
        {
            entry.MaxStack = Math.Max(1, (int)Math.Round(capacity));
        }
    }

    private static GameplayConfigDocument Merge(GameplayConfigDocument baseConfig, GameplayConfigDocument customConfig)
    {
        var merged = Clone(baseConfig ?? new GameplayConfigDocument());
        merged.CatchUp = customConfig?.CatchUp ?? merged.CatchUp ?? new CatchupBalance();
        merged.Balance ??= new();
        if (customConfig?.Balance != null)
            foreach (var pair in customConfig.Balance) merged.Balance[pair.Key] = pair.Value;
        MergeEntries(merged.Abilities, customConfig?.Abilities);
        MergeEntries(merged.Items, customConfig?.Items);
        MergeEntries(merged.Rewards, customConfig?.Rewards);
        return merged;
    }

    private static void MergeEntries(Dictionary<string, GameplayConfigEntry> target, Dictionary<string, GameplayConfigEntry> overrides)
    {
        if (overrides == null)
        {
            return;
        }

        foreach (var (guid, overrideEntry) in overrides)
        {
            if (!target.TryGetValue(guid, out var targetEntry))
            {
                target[guid] = Clone(overrideEntry);
                continue;
            }

            ApplyOverride(targetEntry, overrideEntry);
        }
    }

    private static void ApplyOverride(GameplayConfigEntry target, GameplayConfigEntry source)
    {
        target.Category = source.Category ?? target.Category;
        target.Tags = source.Tags ?? target.Tags;
        if (source.Enabled.HasValue) target.Enabled = source.Enabled;
        if (!string.IsNullOrWhiteSpace(source.Behavior)) target.Behavior = source.Behavior;
        if (!string.IsNullOrWhiteSpace(source.DisplayName)) target.DisplayName = source.DisplayName;
        if (!string.IsNullOrWhiteSpace(source.Description)) target.Description = source.Description;
        if (source.Upgrades != null) target.Upgrades = source.Upgrades;
        if (!string.IsNullOrWhiteSpace(source.IconPath)) target.IconPath = source.IconPath;
        if (source.Cooldown.HasValue) target.Cooldown = source.Cooldown;
        if (source.BaseDamage.HasValue) target.BaseDamage = source.BaseDamage;
        if (source.DamageType.HasValue) target.DamageType = source.DamageType;
        if (source.MaxStack.HasValue) target.MaxStack = source.MaxStack;
        if (source.BaseAilmentChance.HasValue) target.BaseAilmentChance = source.BaseAilmentChance;
        if (source.Params == null)
        {
            return;
        }

        target.Params ??= new Dictionary<string, double>();
        foreach (var (key, value) in source.Params)
        {
            target.Params[key] = value;
        }
    }

    private static GameplayConfigDocument Diff(GameplayConfigDocument baseConfig, GameplayConfigDocument activeConfig)
    {
        var diff = new GameplayConfigDocument { Version = activeConfig?.Version ?? 1 };
        foreach (var pair in activeConfig.Balance)
            if (!baseConfig.Balance.TryGetValue(pair.Key, out var old) || old != pair.Value)
                diff.Balance[pair.Key] = pair.Value;
        if (JsonSerializer.Serialize(activeConfig.CatchUp) != JsonSerializer.Serialize(baseConfig.CatchUp))
            diff.CatchUp = activeConfig.CatchUp;
        DiffEntries(baseConfig?.Abilities, activeConfig?.Abilities, diff.Abilities);
        DiffEntries(baseConfig?.Items, activeConfig?.Items, diff.Items);
        DiffEntries(baseConfig?.Rewards, activeConfig?.Rewards, diff.Rewards);
        return diff;
    }

    private static void DiffEntries(
        Dictionary<string, GameplayConfigEntry> baseEntries,
        Dictionary<string, GameplayConfigEntry> activeEntries,
        Dictionary<string, GameplayConfigEntry> diffEntries)
    {
        if (activeEntries == null)
        {
            return;
        }

        baseEntries ??= new Dictionary<string, GameplayConfigEntry>();
        foreach (var (guid, activeEntry) in activeEntries)
        {
            baseEntries.TryGetValue(guid, out var baseEntry);
            var diff = DiffEntry(baseEntry, activeEntry);
            if (!diff.IsEmpty())
            {
                diffEntries[guid] = diff;
            }
        }
    }

    private static GameplayConfigEntry DiffEntry(GameplayConfigEntry baseEntry, GameplayConfigEntry activeEntry)
    {
        var diff = new GameplayConfigEntry();
        if (baseEntry?.Category != activeEntry.Category) diff.Category = activeEntry.Category;
        if (JsonSerializer.Serialize(baseEntry?.Tags) != JsonSerializer.Serialize(activeEntry.Tags)) diff.Tags = activeEntry.Tags;
        if (baseEntry?.Enabled != activeEntry.Enabled) diff.Enabled = activeEntry.Enabled;
        if (!SameString(baseEntry?.Behavior, activeEntry.Behavior)) diff.Behavior = activeEntry.Behavior;
        if (!SameString(baseEntry?.DisplayName, activeEntry.DisplayName)) diff.DisplayName = activeEntry.DisplayName;
        if (!SameString(baseEntry?.Description, activeEntry.Description)) diff.Description = activeEntry.Description;
        if (!(baseEntry?.Upgrades ?? Array.Empty<string>()).SequenceEqual(activeEntry.Upgrades ?? Array.Empty<string>()))
            diff.Upgrades = activeEntry.Upgrades ?? Array.Empty<string>();
        if (!SameString(baseEntry?.IconPath, activeEntry.IconPath)) diff.IconPath = activeEntry.IconPath;
        if (!SameNullable(baseEntry?.Cooldown, activeEntry.Cooldown)) diff.Cooldown = activeEntry.Cooldown;
        if (!SameNullable(baseEntry?.BaseDamage, activeEntry.BaseDamage)) diff.BaseDamage = activeEntry.BaseDamage;
        if (baseEntry?.DamageType != activeEntry.DamageType) diff.DamageType = activeEntry.DamageType;
        if (baseEntry?.MaxStack != activeEntry.MaxStack) diff.MaxStack = activeEntry.MaxStack;
        if (!SameNullable(baseEntry?.BaseAilmentChance, activeEntry.BaseAilmentChance)) diff.BaseAilmentChance = activeEntry.BaseAilmentChance;

        var baseParams = baseEntry?.Params ?? new Dictionary<string, double>();
        foreach (var (key, value) in activeEntry.Params ?? new Dictionary<string, double>())
        {
            if (!baseParams.TryGetValue(key, out var baseValue) || Math.Abs(baseValue - value) > DiffTolerance)
            {
                diff.Params[key] = value;
            }
        }

        return diff;
    }

    private static bool SameNullable(double? left, double? right)
    {
        if (!left.HasValue || !right.HasValue)
        {
            return left.HasValue == right.HasValue;
        }

        return Math.Abs(left.Value - right.Value) <= DiffTolerance;
    }

    private static bool SameString(string left, string right)
    {
        return string.Equals(left ?? string.Empty, right ?? string.Empty, StringComparison.Ordinal);
    }

    private static Dictionary<string, GameplayConfigEntry> GetMutableEntries(GameplayConfigDocument document, GameplayConfigKind kind)
    {
        return kind switch
        {
            GameplayConfigKind.Ability => document.Abilities,
            GameplayConfigKind.Reward => document.Rewards,
            _ => document.Items,
        };
    }

    private static T Clone<T>(T value)
    {
        return JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, JsonOptions), JsonOptions);
    }
}
