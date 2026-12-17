using System;
using CardBase.Scripts.Cards;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;
using Godot;
using Godot.Collections;

namespace CardBase.Scripts.Items;

public abstract partial class Item : BaseCardableObject
{
    public bool IsDisabled { get; protected set; }
    public string InstanceGuid { get; init; }

    protected Item(string guid) : base(guid)
    {
        this.InstanceGuid = Guid.NewGuid().ToString("N");
    }

    public abstract void ApplyItem(IEntityComponent targetEntity);
    public abstract void RemoveItem(IEntityComponent targetEntity);
    internal abstract StatModifier PickModifier { get; }

    public virtual void ApplyGameplayConfig(GameplayConfigEntry config)
    {
        if (config == null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(config.DisplayName)) DisplayName = config.DisplayName;
        if (!string.IsNullOrWhiteSpace(config.Description)) Description = config.Description;
        if (!string.IsNullOrWhiteSpace(config.IconPath)) IconPath = config.IconPath;
    }

    protected float ConfigParam(string paramName, float fallback)
    {
        return GameplayConfigManager.GetItemParam(GUID, paramName, fallback);
    }

    protected int ConfigParam(string paramName, int fallback)
    {
        return GameplayConfigManager.GetItemParam(GUID, paramName, fallback);
    }

    protected void ApplyStatItemModifier(IEntityComponent target, StatModifier modifier)
    {
        if (target.TryGetComponent(out StatblockComponent stats))
        {
            stats.RemoveModifierSource(InstanceGuid);
            stats.AddModifiers(modifier);
        }

        if (modifier.Stat == StatType.Life && target.TryGetComponent(out HealthComponent health))
            health.ApplyMod(modifier);
    }

    protected void RemoveStatItemModifier(IEntityComponent target, StatModifier modifier)
    {
        if (target.TryGetComponent(out StatblockComponent stats)) stats.RemoveModifierSource(InstanceGuid);
        if (modifier?.Stat == StatType.Life && target.TryGetComponent(out HealthComponent health))
            health.RemoveMod(modifier.Id);
    }

    public void DisableItem(IEntityComponent targetEntity)
    {
        IsDisabled = true;
        RemoveItem(targetEntity);
    }

    public void EnableItem(IEntityComponent targetEntity)
    {
        IsDisabled = false;
        ApplyItem(targetEntity);
    }
}

public sealed class NetItem
{
    public string DisplayName { get; init; }
    public string IconPath { get; init; }
    internal string ItemId { get; init; } = "";
    internal string RewardCardId { get; init; } = "";

    public bool IsDisabled { get; set; }

    public Texture2D Icon { get; init; }

    public NetItem(string displayName, string iconPath, bool isDisabled)
    {
        this.DisplayName = displayName;
        this.IconPath = iconPath;
        this.IsDisabled = isDisabled;
        this.Icon = IconLoader.Instance.LoadImage(iconPath);
    }

    public NetItem(Item item)
        : this(item.DisplayName, item.IconPath, item.IsDisabled)
    {
        ItemId = item.GUID;
        if (item is RewardItem reward) RewardCardId = reward.Card.EffectGUID;
    }

    public Dictionary<string, Variant> ToDict()
    {
        return new Dictionary<string, Variant>()
        {
            { nameof(DisplayName), DisplayName },
            { nameof(IconPath), IconPath },
            { nameof(IsDisabled), IsDisabled },
            { nameof(ItemId), ItemId },
            { nameof(RewardCardId), RewardCardId },
        };
    }

    public static NetItem FromDict(Dictionary<string, Variant> dict)
    {
        return new NetItem((string)dict[nameof(DisplayName)],
            (string)dict[nameof(IconPath)],
            (bool)dict[nameof(IsDisabled)])
        {
            ItemId = dict.TryGetValue(nameof(ItemId), out var itemId) ? (string)itemId : "",
            RewardCardId = dict.TryGetValue(nameof(RewardCardId), out var rewardId) ? (string)rewardId : "",
        };
    }
}
