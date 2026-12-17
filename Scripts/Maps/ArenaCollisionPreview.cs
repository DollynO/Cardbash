using Godot;

// Draw the actual tile polygons in the editor, including in exported games.
public partial class ArenaCollisionPreview : Node2D
{
    private TileMapLayer layer;

    public override void _Ready()
    {
        layer = GetParent<TileMapLayer>();
        ZAsRelative = false;
        ZIndex = 1000;
        layer.Changed += QueueRedraw;
    }

    public override void _ExitTree()
    {
        if (layer != null) layer.Changed -= QueueRedraw;
    }

    public override void _Draw()
    {
        if (!IsVisibleInTree() || !layer.CollisionEnabled) return;

        var tint = new Color(0.15f, 0.88f, 0.95f, 0.48f);
        foreach (var cell in layer.GetUsedCells())
        {
            var data = layer.GetCellTileData(cell);
            for (int channel = 0; channel < layer.TileSet.GetPhysicsLayersCount(); channel++)
            for (int polygon = 0; polygon < data.GetCollisionPolygonsCount(channel); polygon++)
            {
                var points = data.GetCollisionPolygonPoints(channel, polygon);
                var center = layer.MapToLocal(cell);
                for (int vertex = 0; vertex < points.Length; vertex++) points[vertex] += center;
                if (points.Length >= 3) DrawColoredPolygon(points, tint);
            }
        }
    }
}
