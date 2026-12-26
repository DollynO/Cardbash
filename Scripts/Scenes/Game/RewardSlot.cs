using CardBase.Scripts.Cards;
using CardBase.Scripts.Items;
using Godot;

internal partial class RewardSlot : TextureRect
{
    private CardPresentation presentation;
    internal string EffectDetails => presentation?.TooltipText(false);

    internal void Bind(NetItem item, CardBase.Scripts.PlayerScripts.PlayerCharacter player, int count, int active)
    {
        if (GlobalCardManager.Instance.GetCard(item.RewardCardId, CardType.RoundReward) is not { } card) return;
        presentation = CardPresentation.Inventory(card, player, count, active);
    }

    public override Control _MakeCustomTooltip(string forText) => presentation?.Tooltip(GetViewport());
}
