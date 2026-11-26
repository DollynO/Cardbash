using Godot;

namespace CardBase.Scripts.Cards;

internal partial class CardTooltip : RichTextLabel
{
    private CardPresentation presentation;
    private bool inspecting;

    public override void _Ready()
    {
        SetProcess(presentation?.DamageBreakdown != null);
        MinimumSizeChanged += QueueFit;
        QueueFit();
    }

    internal void Display(CardPresentation value)
    {
        presentation = value;
        SetProcess(value?.DamageBreakdown != null);
        UpdateText();
    }

    public override void _Process(double delta)
    {
        if (Input.IsActionPressed("InspectDamage") != inspecting) UpdateText();
    }

    private void UpdateText()
    {
        inspecting = presentation?.DamageBreakdown != null && Input.IsActionPressed("InspectDamage");
        Text = presentation?.TooltipText(inspecting) ?? "";
        if (IsInsideTree()) QueueFit();
    }

    private void QueueFit() => Callable.From(FitPopup).CallDeferred();

    private void FitPopup()
    {
        if (!IsInsideTree() || GetWindow() is not PopupPanel popup || !popup.Visible) return;
        popup.Size = (Vector2I)popup.GetContentsMinimumSize().Ceil();
        var bounds = popup.IsEmbedded()
            ? (Rect2I)popup.GetParent().GetViewport().GetVisibleRect()
            : DisplayServer.ScreenGetUsableRect(popup.CurrentScreen);
        popup.Position = popup.Position.Clamp(bounds.Position, (bounds.End - popup.Size).Max(bounds.Position));
    }
}
