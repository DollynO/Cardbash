using CardBase.Scripts.Cards;
using CardBase.Scripts.Items;
using Godot;

internal partial class RewardSlot : TextureRect
{
    private CardPresentation presentation;
    internal string EffectDetails => presentation?.TooltipText(false);

    internal void Bind(NetItem item)
    {
        if (GlobalCardManager.Instance.GetCard(item.RewardCardId, CardType.RoundReward) is not { } card) return;
        var formatted = CardPresentation.Build(card);
        presentation = formatted with
        {
            Details = $"[b]{CardPresentation.Escape(item.DisplayName)}[/b]\n\n{formatted.Face}"
        };
    }

    public override Control _MakeCustomTooltip(string forText) => presentation?.Tooltip(GetViewport());
}
