using System;
using System.IO;
using System.Linq;
using Godot;

// Files and peers carry a single cell of RGBA pixels and its outline in pixel coordinates.
public sealed class ArenaCustomTile
{
    public const int Size = 16, FirstId = 128, Limit = 64, MaxVertices = 32, MaxShapes = 8;
    public string Name { get; set; }
    public string PaletteGroup { get; set; } = "";
    public byte[] Pixels { get; set; }
    public int[][] Shapes { get; set; } = Array.Empty<int[]>();

    public Image Image() => Godot.Image.CreateFromData(Size, Size, false, Godot.Image.Format.Rgba8, Pixels);
    private Texture2D icon;
    public Texture2D Icon()
    {
        if (icon != null) return icon;
        using var image = Image();
        return icon = ImageTexture.CreateFromImage(image);
    }

    public void Validate()
    {
        if (PaletteGroup == null || PaletteGroup.Length > 48) throw new InvalidDataException("Palette group names can have up to 48 characters.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 48 || Pixels?.Length != Size * Size * 4)
            throw new InvalidDataException("Choose tile artwork and a name of up to 48 characters.");
        if (Shapes == null || Shapes.Length > MaxShapes)
            throw new InvalidDataException($"A tile can have up to {MaxShapes} collision polygons.");
        foreach (var coords in Shapes)
        {
            if (coords == null || coords.Length < 6 || coords.Length > MaxVertices * 2 ||
                coords.Length % 2 != 0 || coords.Any(p => p < 0 || p > Size))
                throw new InvalidDataException($"Each polygon needs 3–{MaxVertices} points on the tile.");
            var points = Points(coords);
            if (points.Distinct().Count() != points.Length || !Simple(points) ||
                Geometry2D.TriangulatePolygon(points).Length == 0)
                throw new InvalidDataException("Draw a polygon with an area and no overlapping or crossing edges.");
        }
    }

    private static bool Simple(Vector2[] p)
    {
        static bool OnSegment(Vector2 a, Vector2 b, Vector2 point) =>
            (b - a).Cross(point - a) == 0 && (point - a).Dot(point - b) <= 0;
        for (int i = 0; i < p.Length; i++)
        {
            var a = p[i];
            var b = p[(i + 1) % p.Length];
            var previous = p[(i + p.Length - 1) % p.Length];
            if (OnSegment(previous, a, b) || OnSegment(a, b, previous)) return false;
            for (int j = i + 2; j < p.Length; j++)
            {
                if (i == 0 && j == p.Length - 1) continue;
                var c = p[j];
                var d = p[(j + 1) % p.Length];
                if (OnSegment(a,b,c) || OnSegment(a,b,d) || OnSegment(c,d,a) || OnSegment(c,d,b)) return false;
                if ((b-a).Cross(c-a) * (b-a).Cross(d-a) < 0 &&
                    (d-c).Cross(a-c) * (d-c).Cross(b-c) < 0) return false;
            }
        }
        return true;
    }

    public static Vector2[] Points(int[] coords)
    {
        var points = new Vector2[coords.Length / 2];
        for (int i = 0; i < points.Length; i++) points[i] = new(coords[2*i], coords[2*i+1]);
        return points;
    }
}
