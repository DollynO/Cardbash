using System;
using Godot;

public partial class RuinsAtlasView : Control
{
    public event Action<int> Chosen;
    public event Action<Vector2I, bool> Hovered;
    public bool Ground;
    public Vector2I Selected = new(-1, -1);
    public int Zoom { get; private set; }
    private int band;
    private Vector2I hover = new(-1, -1);
    private readonly Texture2D sheet = GD.Load<Texture2D>(ArenaTiles.RuinsPath);
    private const int Cell = 16, Rows = 16, Columns = 48;

    public override void _Ready()
    {
        MouseExited += () => { hover = new(-1, -1); Hovered?.Invoke(hover, false); QueueRedraw(); };
    }

    public void SetView(int variant, int zoom)
    {
        band = variant;
        Zoom = zoom;
        hover = new(-1, -1);
        CustomMinimumSize = new Vector2(Columns, Rows) * Cell * Zoom;
        QueueRedraw();
    }

    public override void _Draw()
    {
        int size = Cell * Zoom;
        var extent = new Vector2(Columns, Rows);
        DrawRect(new Rect2(Vector2.Zero, extent * size), new Color("#34383f"));
        DrawTextureRectRegion(sheet, new Rect2(Vector2.Zero, extent * size),
            new Rect2(0, band * Rows * Cell, Columns * Cell, Rows * Cell));
        for (int y = 0; y < Rows; y++)
        for (int x = 0; x < Columns; x++)
        {
            var cell = new Vector2I(x, y + band * Rows);
            var rect = new Rect2(new Vector2(x, y) * size, Vector2.One * size);
            int id = ArenaTiles.RuinsBrush(cell, Ground);
            if (id < 0) DrawRect(rect, new Color(0, 0, 0, 0.65f));
            else if (!Ground && ArenaTiles.Blocks(id)) DrawRect(rect.Grow(-1), new Color(1, 0.72f, 0.25f, 0.45f), false, 1);
            DrawRect(rect, new Color(0, 0, 0, 0.18f), false, 1);
            if (cell == Selected || cell == hover)
                DrawRect(rect.Grow(-1), cell == hover ? Colors.White : Colors.Gold, false, 2);
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouse mouse) return;
        var cell = (Vector2I)(mouse.Position / (Cell * Zoom)).Floor();
        if (cell.X < 0 || cell.X >= Columns || cell.Y < 0 || cell.Y >= Rows) return;
        cell.Y += band * Rows;
        int id = ArenaTiles.RuinsBrush(cell, Ground);
        if (hover != cell) { hover = cell; Hovered?.Invoke(cell, id >= 0); QueueRedraw(); }
        if (id >= 0 && e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            AcceptEvent();
            Chosen?.Invoke(id);
        }
    }
}
