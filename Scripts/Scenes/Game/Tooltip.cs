using Godot;

public partial class Tooltip : Control
{
    [Export] private Label _description;
    [Export] private Label _name;

    public void Init(string description, string name)
    {
        ZIndex = 60;
        MouseFilter = MouseFilterEnum.Ignore;
        foreach (var node in FindChildren("*", "Control", true, false))
            ((Control)node).MouseFilter = MouseFilterEnum.Ignore;
        _description.CustomMinimumSize = new Vector2(340, 0);
        _description.Text = description;
        _name.Text = name;
    }

    public void ShowTooltip(Vector2 position)
    {
        Visible = true;
        var panel = _description.GetParent().GetParent<PanelContainer>();
        panel.ResetSize();
        // Container wrapping settles after the text has changed.
        Callable.From(() =>
        {
            if (!IsVisibleInTree()) return;
            var bounds = GetViewportRect().Size;
            var origin = position + new Vector2(0, 44);
            if (origin.Y + panel.Size.Y > bounds.Y) origin.Y = position.Y - panel.Size.Y - 14;
            GlobalPosition = origin.Clamp(Vector2.Zero, (bounds - panel.Size).Max(Vector2.Zero));
        }).CallDeferred();
    }

    public void HideTooltip()
    {
        Visible = false;
    }
}
