using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class ArenaShapeCanvas : Control
{
    public Texture2D Artwork;
    public readonly List<List<Vector2>> Shapes = new();
    public int Active;
    private int dragging = -1;
    private float ScaleFactor => (Mathf.Min(Size.X, Size.Y) - 20) / 16;
    private Vector2 Origin => (Size - Vector2.One * 16 * ScaleFactor) / 2;
    private Vector2 Display(Vector2 p) => Origin + p * ScaleFactor;
    private Vector2 Pixel(Vector2 p) => ((p - Origin) / ScaleFactor).Round().Clamp(Vector2.Zero, Vector2.One * 16);

    public override void _Draw()
    {
        float scale = ScaleFactor;
        if (scale <= 0) return;
        for (int y = 0; y < 16; y += 2)
        for (int x = 0; x < 16; x += 2)
            DrawRect(new Rect2(Display(new(x,y)),Vector2.One * 2 * scale),
                (x+y)%4 == 0 ? new Color("#444851") : new Color("#32363e"));
        if (Artwork != null) DrawTextureRect(Artwork, new Rect2(Origin, Vector2.One * 16 * scale), false);
        for (int i = 0; i <= 16; i++)
        {
            var grid = new Color(1,1,1,0.16f);
            DrawLine(Display(new(i,0)), Display(new(i,16)), grid);
            DrawLine(Display(new(0,i)), Display(new(16,i)), grid);
        }
        for (int i = 0; i < Shapes.Count; i++)
        {
            var points = Shapes[i].Select(Display).ToArray();
            var color = i == Active ? Colors.Aquamarine : Colors.LightSteelBlue;
            if (points.Length >= 3 && Geometry2D.TriangulatePolygon(points).Length > 0)
                DrawColoredPolygon(points, new Color(color, 0.23f));
            for (int j = 0; j < points.Length; j++)
            {
                if (points.Length > 1) DrawLine(points[j], points[(j+1)%points.Length], color, 2);
                DrawCircle(points[j], i == Active ? 5 : 3, color);
            }
        }
    }

    public override void _GuiInput(InputEvent e)
    {
        if (Active < 0 || Active >= Shapes.Count) return;
        var shape = Shapes[Active];
        if (e is InputEventMouseMotion move && dragging >= 0 && dragging < shape.Count)
        {
            shape[dragging] = Pixel(move.Position);
            QueueRedraw();
        }
        if (e is not InputEventMouseButton click) return;
        if (!click.Pressed) { dragging = -1; return; }
        var point = Pixel(click.Position);
        int vertex = shape.FindIndex(v => Display(v).DistanceTo(click.Position) <= 8);
        if (click.ButtonIndex == MouseButton.Right && vertex >= 0) shape.RemoveAt(vertex);
        else if (click.ButtonIndex == MouseButton.Left)
        {
            if (vertex >= 0) dragging = vertex;
            else if (shape.Count < ArenaCustomTile.MaxVertices)
            {
                int at = shape.Count;
                if (shape.Count >= 3)
                {
                    for (int i = 0; i < shape.Count; i++)
                    {
                        var edge = Geometry2D.GetClosestPointToSegment(click.Position, Display(shape[i]), Display(shape[(i+1)%shape.Count]));
                        if (edge.DistanceTo(click.Position) <= 8) { at = i + 1; break; }
                    }
                }
                shape.Insert(at, point);
                dragging = at;
            }
        }
        QueueRedraw();
        AcceptEvent();
    }
}
