using System;
using Godot;

public partial class RuinsAtlasPicker : AcceptDialog
{
    public void Open(bool ground, int current, Action<int> pick)
    {
        Title = "Ruins tiles";
        var rows = new VBoxContainer();
        AddChild(rows);
        var bar = new HBoxContainer();
        rows.AddChild(bar);
        var band = new OptionButton { Name = "RuinsVariant" };
        foreach (string name in new[] { "Gray ruins", "Violet ruins", "Mossy ruins" }) band.AddItem(name);
        bar.AddChild(band);
        var zoom = new CheckButton { Text = "2× zoom" };
        bar.AddChild(zoom);
        var location = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, HorizontalAlignment = HorizontalAlignment.Right };
        bar.AddChild(location);
        var scroll = new ScrollContainer { CustomMinimumSize = new(780, 274), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        rows.AddChild(scroll);
        var atlas = new RuinsAtlasView { Name = "Atlas", Ground = ground, TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
        scroll.AddChild(atlas);
        rows.AddChild(new Label { Text = ground ? "Select a tile. Dimmed obstacles are available on the Walls layer." : "Select a tile. Outlined tiles have collision." });
        if (ArenaTiles.TryRuinsCell(current, out var selected)) atlas.Selected = selected;
        int firstBand = atlas.Selected.Y < 0 ? 0 : atlas.Selected.Y / 16;
        band.Select(firstBand);
        atlas.SetView(firstBand, 1);
        band.ItemSelected += index => { atlas.SetView((int)index, atlas.Zoom); scroll.ScrollVertical = 0; location.Text = ""; };
        zoom.Toggled += large => atlas.SetView(band.Selected, large ? 2 : 1);
        atlas.Hovered += (cell, available) =>
            location.Text = cell.X < 0 ? "" : $"Column {cell.X}   Row {cell.Y}" + (available ? "" : "   ·   unavailable");
        atlas.Chosen += id => { pick(id); Hide(); QueueFree(); };
        GetOkButton().Text = "Close";
        Confirmed += QueueFree;
        Canceled += QueueFree;
        PopupCentered(new Vector2I(830, 426));
    }
}
