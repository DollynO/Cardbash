using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public static class ArenaTiles
{
    public const int ArtSource = 16;
    public static readonly string[] Labels =
    {
        "Erase",
        "Grass",
        "Stone paving",
        "Brick wall",
        "Ruined pillar",
        "Boulder"
    };
    internal const string RuinsPath = "res://Sprites/GameSprites/Tilesets/RA_Ruins.png";
    private static int ruinsGround, ruinsProps;
    private static TileSet ground, props;
    private static readonly HashSet<int> Native = new();
    private static readonly HashSet<int> Blocking = new();
    // Preserve the original arena’s source and atlas coordinates when editing a copy.
    private const int NativeStart = 1024;
    private static readonly Vector2I[] Neighbors =
    {
        Vector2I.Left,
        Vector2I.Up,
        Vector2I.Right,
        Vector2I.Down,
        new(-1, -1),
        new(1, -1),
        new(-1, 1),
        new(1, 1)
    };
    public static TileSet Set(bool floor)
    {
        if (ground == null)
        {
            var template = GD.Load<PackedScene>("res://Scenes/Maps/ArenaTemplate.tscn").Instantiate<Node2D>();
            ground = Prepare(template.GetNode<TileMapLayer>("GroundLayer").TileSet, true);
            props = Prepare(template.GetNode<TileMapLayer>("WallLayer").TileSet, false);
            template.Free();
        }

        return floor ? ground : props;
    }

    private static int Encode(bool floor, int source, Vector2I tile) => NativeStart + (floor ? 0 : 65536) + source * 4096 + tile.Y * 64 + tile.X;
    private static TileSet Prepare(TileSet original, bool floor)
    {
        var set = (TileSet)original.Duplicate(true);
        for (int s = 0; s < set.GetSourceCount(); s++)
        {
            int source = set.GetSourceId(s);
            var atlas = (TileSetAtlasSource)set.GetSource(source);
            if (atlas.Texture.ResourcePath == RuinsPath)
            {
                if (floor) ruinsGround = source;
                else ruinsProps = source;
            }
            for (int t = 0; t < atlas.GetTilesCount(); t++)
            {
                var xy = atlas.GetTileId(t);
                int id = Encode(floor, source, xy);
                Native.Add(id);
                atlas.GetTileData(xy, 0).ZIndex = 0;
                for (int p = 0; p < set.GetPhysicsLayersCount(); p++)
                    if (atlas.GetTileData(xy, 0).GetCollisionPolygonsCount(p) > 0)
                        Blocking.Add(id);
            }
        }

        var art = new TileSetAtlasSource
        {
            Texture = GD.Load<Texture2D>("res://Sprites/GameSprites/Tilesets/ArenaPalette.png"),
            TextureRegionSize = new(16, 16)
        };
        set.AddSource(art, ArtSource);
        for (int y = 0; y < 34; y++)
            for (int x = 0; x < (y == 33 ? 2 : y == 32 ? 4 : 16); x++)
            {
                var xy = new Vector2I(x, y);
                art.CreateTile(xy);
                if (floor || y < 16 || y == 32)
                    continue;
                var data = art.GetTileData(xy, 0);
                data.SetCollisionPolygonsCount(0, 1);
                var shape = y == 33 ? new Vector2[]
                {
                    new(-7, -3),
                    new(-4, -6),
                    new(4, -6),
                    new(7, -3),
                    new(7, 4),
                    new(3, 7),
                    new(-4, 7),
                    new(-7, 3)
                }

                : new Vector2[]
                {
                    new(-8, -8),
                    new(8, -8),
                    new(8, 8),
                    new(-8, 8)
                };
                data.SetCollisionPolygonPoints(0, 0, shape);
            }

        return set;
    }

    internal static int RuinsBrush(Vector2I cell, bool floor)
    {
        if (cell.X is < 0 or >= 48 || cell.Y is < 0 or >= 48) return -1;
        Set(floor);
        int prop = Encode(false, ruinsProps, cell);
        if (floor && Blocking.Contains(prop)) return -1;
        int id = floor ? Encode(true, ruinsGround, cell) : prop;
        return Native.Contains(id) ? id : -1;
    }

    internal static bool TryRuinsCell(int id, out Vector2I cell)
    {
        if (id >= NativeStart) Set(false);
        int code = (id - NativeStart) & 65535;
        cell = new Vector2I(code % 64, code / 64 % 64);
        return Native.Contains(id) && code / 4096 == (id < NativeStart + 65536 ? ruinsGround : ruinsProps);
    }

    // Terrain definitions use the props atlas ID on every layer so collision
    // is available even when the brush was originally authored on Ground.
    internal static bool IsRuinsVariant(int id) =>
        id >= NativeStart + 65536 && TryRuinsCell(id, out _);

    internal static Texture2D RuinsIcon(Vector2I cell) => new AtlasTexture
    {
        Atlas = GD.Load<Texture2D>(RuinsPath),
        Region = new Rect2(cell * 16, new Vector2(16, 16))
    };

    private const int CustomSource = 17;

    internal static TileSet WithCustomTiles(ArenaMap map, bool floor)
    {
        var set = (TileSet)Set(floor).Duplicate(true);
        using var sheet = Image.CreateEmpty(map.CustomTiles.Count * 16, 16, false, Image.Format.Rgba8);
        for (int i = 0; i < map.CustomTiles.Count; i++)
        {
            using var image = map.CustomTiles[i].Image();
            sheet.BlitRect(image, new Rect2I(0, 0, 16, 16), new Vector2I(i * 16, 0));
        }
        var source = new TileSetAtlasSource { TextureRegionSize = new(16, 16), Texture = ImageTexture.CreateFromImage(sheet) };
        set.AddSource(source, CustomSource);
        for (int i = 0; i < map.CustomTiles.Count; i++)
        {
            var coords = new Vector2I(i, 0);
            source.CreateTile(coords);
            if (floor) continue;
            var shapes = map.CustomTiles[i].Shapes;
            var data = source.GetTileData(coords, 0);
            data.SetCollisionPolygonsCount(0, shapes.Length);
            for (int j = 0; j < shapes.Length; j++)
            {
                var points = ArenaCustomTile.Points(shapes[j]);
                for (int k = 0; k < points.Length; k++) points[k] -= new Vector2(8, 8);
                data.SetCollisionPolygonPoints(0, j, points);
            }
        }
        return set;
    }

    public static bool Accepts(int id, bool floor)
    {
        Set(floor);
        if (id < NativeStart)
            return floor ? id is 1 or 2 : id is >= 0 and <= 5;
        return Native.Contains(id) && (id < NativeStart + 65536) == floor && (!floor || !Blocks(id));
    }

    public static bool Blocks(int id) => id is >= 3 and <= 5 || Blocking.Contains(id);
    public static ArenaMap Template()
    {
        var node = GD.Load<PackedScene>("res://Scenes/Maps/ArenaTemplate.tscn").Instantiate<Node2D>();
        var baseLayer = node.GetNode<TileMapLayer>("GroundLayer");
        var rect = baseLayer.GetUsedRect();
        var map = ArenaMap.Blank(rect.Size.X, rect.Size.Y, 1);
        map.Name = "Arena copy";
        for (int i = 0; i < 2; i++)
        {
            var layer = i == 0 ? baseLayer : node.GetNode<TileMapLayer>("WallLayer");
            foreach (var cell in layer.GetUsedCells())
            {
                var pos = cell - rect.Position;
                map.Layers[i].Cells[pos.Y * map.Width + pos.X] = Encode(i == 0, layer.GetCellSourceId(cell), layer.GetCellAtlasCoords(cell));
            }
        }

        node.Free();
        return map;
    }

    private static int NeighborMask(Vector2I grid, int[] cells, Vector2I cell, int id)
    {
        int mask = 0;
        for (int n = 0; n < Neighbors.Length; n++)
        {
            var p = cell + Neighbors[n];
            if (p.X >= 0 && p.Y >= 0 && p.X < grid.X && p.Y < grid.Y && cells[p.Y * grid.X + p.X] == id)
                mask |= 1 << n;
        }
        return mask;
    }

    private static int ResolvedTile(ArenaMap map, int[] cells, Vector2I grid, Vector2I cell)
    {
        int id = cells[cell.Y * grid.X + cell.X];
        var terrain = map.Terrain(id);
        return terrain == null ? id : terrain.Variant(NeighborMask(grid, cells, cell, id));
    }

    public static void Paint(TileMapLayer layer, ArenaMap map, int index, Vector2I cell)
    {
        int[] cells = map.Layers[index].Cells;
        var grid = map.LayerGrid(map.Layers[index]);
        int id = ResolvedTile(map, cells, grid, cell);
        if (id == 0)
        {
            layer.EraseCell(cell);
            return;
        }

        if (map.CustomTile(id) != null)
        {
            layer.SetCell(cell, CustomSource, new(id - ArenaCustomTile.FirstId, 0));
            return;
        }
        if (id >= NativeStart)
        {
            int code = (id - NativeStart) % 65536;
            int source = index == 0 && IsRuinsVariant(id) ? ruinsGround : code / 4096;
            layer.SetCell(cell, source, new(code % 64, code / 64 % 64));
            return;
        }

        var xy = id switch
        {
            1 => new Vector2I((cell.X * 17 + cell.Y * 7) % 4, 32),
            4 => new(0, 33),
            5 => new(1, 33),
            _ => Vector2I.Zero
        };
        // One atlas tile per eight-neighbor mask keeps inside and outside corners deterministic.
        if (id is 2 or 3)
        {
            int mask = NeighborMask(grid, cells, cell, id);
            xy = new(mask % 16, mask / 16 + (id == 3 ? 16 : 0));
        }

        layer.SetCell(cell, ArtSource, xy);
    }

    public static TileMapLayer Build(Node2D parent, ArenaMap map, int i)
    {
        var info = map.Layers[i];
        var layer = new TileMapLayer
        {
            Name = i == 0 ? "GroundLayer" : $"Layer{i}",
            TileSet = map.RuntimeTiles(i == 0),
            Scale = Vector2.One * info.Scale,
            CollisionEnabled = info.Solid,
            ZIndex = (info.Above ? 16 : -32) + i * 2,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        parent.AddChild(layer);
        var grid = map.LayerGrid(info);
        for (int y = 0; y < grid.Y; y++)
            for (int x = 0; x < grid.X; x++)
                Paint(layer, map, i, new(x, y));
        return layer;
    }

    public static void Bounds(Node2D parent, ArenaMap map)
    {
        float w = map.Width * 16, h = map.Height * 16;
        var body = new StaticBody2D
        {
            CollisionLayer = 3,
            CollisionMask = 0
        };
        parent.AddChild(body);
        foreach (var r in new[] { new Rect2(-32, -32, w + 64, 32), new(-32, h, w + 64, 32), new(-32, 0, 32, h), new(w, 0, 32, h) })
            body.AddChild(new CollisionShape2D { Position = r.GetCenter(), Shape = new RectangleShape2D { Size = r.Size } });
    }

    public static bool[] Blocked(ArenaMap map)
    {
        Set(false);
        var blocked = new bool[map.Width * map.Height];
        foreach (var layer in map.Layers.Where(l => l.Solid))
        {
            var grid = map.LayerGrid(layer);
            int scale = layer.Scale;
            for (int i = 0; i < layer.Cells.Length; i++)
            {
                if (layer.Cells[i] == 0) continue;
                var cell = new Vector2I(i % grid.X, i / grid.X);
                int id = ResolvedTile(map, layer.Cells, grid, cell);
                if (!Blocks(id) && !(map.CustomTile(id)?.Shapes.Length > 0)) continue;
                // Spawn clearance and connectivity operate on the 16-pixel world grid.
                var origin = cell * scale;
                for (int dy = 0; dy < scale; dy++)
                    Array.Fill(blocked, true, (origin.Y + dy) * map.Width + origin.X, scale);
            }
        }
        return blocked;
    }

    public static Vector2[] Spawns(ArenaMap map, int needed)
    {
        var blocked = Blocked(map);
        var points = new List<Vector2>();
        void Sample(int step)
        {
            for (int y = 2; y < map.Height - 2; y += step)
                for (int x = 2; x < map.Width - 2; x += step)
                {
                    bool clear = true;
                    for (int dy = -2; dy <= 2 && clear; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            if (blocked[(y + dy) * map.Width + x + dx])
                            {
                                clear = false;
                                break;
                            }

                    if (!clear)
                        continue;
                    var point = new Vector2(x * 16 + 8, y * 16 + 8);
                    if (step > 1 || points.All(p => p.DistanceSquaredTo(point) >= 4096))
                        points.Add(point);
                    if (step == 1 && points.Count >= needed)
                        return;
                }
        }

        Sample(5);
        if (points.Count < needed)
            Sample(1);
        return points.ToArray();
    }

    public static bool Disconnected(ArenaMap map)
    {
        var seen = Blocked(map);
        int start = Array.IndexOf(seen, false);
        if (start < 0)
            return false;
        var queue = new Queue<int>();
        queue.Enqueue(start);
        seen[start] = true;
        while (queue.TryDequeue(out int i))
            foreach (int next in Adjacent(i, map.Width, map.Height))
                if (!seen[next])
                {
                    seen[next] = true;
                    queue.Enqueue(next);
                }

        return Array.IndexOf(seen, false) >= 0;
    }

    public static IEnumerable<int> Adjacent(int i, int w, int h)
    {
        if (i % w > 0)
            yield return i - 1;
        if (i % w < w - 1)
            yield return i + 1;
        if (i >= w)
            yield return i - w;
        if (i < w * (h - 1))
            yield return i + w;
    }
}
