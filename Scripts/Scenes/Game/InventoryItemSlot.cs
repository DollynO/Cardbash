using CardBase.Scripts;
using CardBase.Scripts.Cards;
using CardBase.Scripts.Items;
using Godot;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.PlayerScripts;

internal partial class InventoryItemSlot : TextureRect
{
    private System.Func<CardPresentation> presentation;
    private ItemManagerComponent spoolInventory;
    private Label chargeLabel;
    private ItemManagerComponent rage;
    public override void _Process(double delta)
    {
        if (rage != null) chargeLabel.Text = rage.RageStacks > 0 ? $"{rage.RageStacks}× {rage.RageTime:0.0}s" : "";
    }

    internal string EffectDetails => presentation?.Invoke()?.TooltipText(false);
    internal string ChargeText => chargeLabel?.Text;

    internal static IEnumerable<TextureRect> Grouped(ItemManagerComponent inventory)
    {
        foreach (var group in inventory.NetItems.Values.GroupBy(item => item.ItemId))
        {
            var active = group.Count(item => !item.IsDisabled);
            var representative = group.FirstOrDefault(item => !item.IsDisabled) ?? group.First();
            yield return Create(representative, inventory, group.Count(), active);
        }
    }

    private static TextureRect Create(NetItem item, ItemManagerComponent inventory, int count, int active)
    {
        var player = (PlayerCharacter)inventory.Parent;
        TextureRect icon;
        if (!string.IsNullOrEmpty(item.RewardCardId))
        {
            var reward = new RewardSlot();
            reward.Bind(item, player, count, active);
            icon = reward;
        }
        else
        {
            var slot = new InventoryItemSlot();
            if (GlobalCardManager.Instance.ItemCards.TryGetValue(item.ItemId, out var card))
                slot.presentation = () => CardPresentation.Inventory(card, player, count, active);
            if (item.ItemId == ItemIds.StormSpool && !item.IsDisabled) slot.spoolInventory = inventory;
            if (item.ItemId == ChaosCatalog.Ids[(int)Chaos.Rage]) slot.rage = inventory;
            icon = slot;
        }
        icon.MouseFilter = MouseFilterEnum.Pass;
        icon.Texture = item.Icon;
        icon.TooltipText = item.DisplayName;
        icon.Modulate = item.IsDisabled ? Colors.Gray : Colors.White;
        icon.ExpandMode = ExpandModeEnum.IgnoreSize;
        icon.CustomMinimumSize = new Vector2(26, 26);
        icon.StretchMode = StretchModeEnum.KeepAspectCentered;
        if (count > 1) AddBadge(icon, count, item.ItemId == ItemIds.StormSpool);
        return icon;
    }

    internal static void AddBadge(TextureRect icon, int count, bool left = false)
    {
        var badge = new Label
        {
            Name = "StackCount", Text = count.ToString(), MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        badge.AddThemeFontSizeOverride("font_size", 17);
        badge.AddThemeColorOverride("font_color", new Color("#ffe39b"));
        badge.AddThemeConstantOverride("outline_size", 5);
        badge.AddThemeColorOverride("font_outline_color", Colors.Black);
        icon.AddChild(badge);
        badge.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (left) badge.HorizontalAlignment = HorizontalAlignment.Left;
    }

    public override void _Ready()
    {
        if (spoolInventory == null && rage == null) return;
        chargeLabel = new Label
        {
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        chargeLabel.AddThemeFontSizeOverride("font_size", 13);
        chargeLabel.AddThemeConstantOverride("outline_size", 4);
        chargeLabel.AddThemeColorOverride("font_outline_color", Colors.Black);
        AddChild(chargeLabel);
        chargeLabel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (rage != null) return;
        spoolInventory.StormSparksChanged += ShowCharge;
        ShowCharge();
    }

    private void ShowCharge() => chargeLabel.Text = $"{spoolInventory.StormSparks.X}/{spoolInventory.StormSparks.Y}";

    public override void _ExitTree()
    {
        if (spoolInventory != null) spoolInventory.StormSparksChanged -= ShowCharge;
    }

    public override Control _MakeCustomTooltip(string forText) => presentation?.Invoke()?.Tooltip(GetViewport());
}
