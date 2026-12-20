using CardBase.Scripts;
using CardBase.Scripts.Cards;
using CardBase.Scripts.Items;
using Godot;

internal partial class InventoryItemSlot : TextureRect
{
    private CardPresentation presentation;
    private ItemManagerComponent spoolInventory;
    private Label chargeLabel;

    internal string EffectDetails => presentation?.TooltipText(false);
    internal string ChargeText => chargeLabel?.Text;

    internal static TextureRect Create(NetItem item, ItemManagerComponent inventory)
    {
        TextureRect icon;
        if (!string.IsNullOrEmpty(item.RewardCardId))
        {
            var reward = new RewardSlot();
            reward.Bind(item);
            icon = reward;
        }
        else
        {
            var slot = new InventoryItemSlot();
            if (GlobalCardManager.Instance.ItemCards.TryGetValue(item.ItemId, out var card))
                slot.presentation = CardPresentation.Build(card);
            if (item.ItemId == ItemIds.StormSpool && !item.IsDisabled) slot.spoolInventory = inventory;
            icon = slot;
        }
        icon.MouseFilter = MouseFilterEnum.Pass;
        icon.Texture = item.Icon;
        icon.TooltipText = item.DisplayName;
        icon.Modulate = item.IsDisabled ? Colors.Gray : Colors.White;
        icon.ExpandMode = ExpandModeEnum.IgnoreSize;
        icon.CustomMinimumSize = new Vector2(26, 26);
        icon.StretchMode = StretchModeEnum.KeepAspectCentered;
        return icon;
    }

    public override void _Ready()
    {
        if (spoolInventory == null) return;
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
        spoolInventory.StormSparksChanged += ShowCharge;
        ShowCharge();
    }

    private void ShowCharge() => chargeLabel.Text = $"{spoolInventory.StormSparks.X}/{spoolInventory.StormSparks.Y}";

    public override void _ExitTree()
    {
        if (spoolInventory != null) spoolInventory.StormSparksChanged -= ShowCharge;
    }

    public override Control _MakeCustomTooltip(string forText) => presentation?.Tooltip(GetViewport());
}
