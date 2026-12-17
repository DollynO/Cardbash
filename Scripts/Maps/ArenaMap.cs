using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Godot;

public sealed class ArenaLayer
{
    public string Name { get; set; }
    public int TileSize { get; set; } = 16;
    internal int Scale => TileSize / 16;
    public bool Solid { get; set; }
    public bool Hidden { get; set; }
    public bool Locked { get; set; }
    public bool Above { get; set; }
    public int[] Cells { get; set; }
}

public sealed class ArenaMap
{
    public const int MaxSize = 288, MaxLayers = 8, MaxCells = 320000;
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "Untitled arena";
    public int Width { get; set; }
    public int Height { get; set; }
    public int Floor { get; set; } = 1;
    public List<ArenaLayer> Layers { get; set; } = new();

    public List<ArenaCustomTile> CustomTiles { get; set; } = new();
    public List<ArenaTerrain> Terrains { get; set; } = new();

    public ArenaTerrain Terrain(int id)
    {
        int index = id - ArenaTerrain.FirstId;
        return (uint)index < (uint)Terrains.Count ? Terrains[index] : null;
    }

    internal bool IsTerrainTile(int id) => CustomTile(id) != null || ArenaTiles.IsRuinsVariant(id);

    internal (string Name, Texture2D Icon) TerrainTileDisplay(int id)
    {
        if (CustomTile(id) is { } tile) return (tile.Name, tile.Icon());
        if (ArenaTiles.TryRuinsCell(id, out var cell))
            return ($"Ruins ({cell.X}, {cell.Y})", ArenaTiles.RuinsIcon(cell));
        return ("Choose a tile", null);
    }

    private bool GroundCompatible(ArenaTerrain terrain)
    {
        bool Fits(int id) => CustomTile(id) is { } tile ? tile.Shapes.Length == 0 :
            ArenaTiles.TryRuinsCell(id, out var cell) && ArenaTiles.RuinsBrush(cell, true) >= 0;
        return Fits(terrain.Fallback) && terrain.Rules.All(rule => Fits(rule.Tile));
    }

    public void SetTerrain(int index, ArenaTerrain terrain)
    {
        terrain.Validate(this);
        if (index < 0 || index > Terrains.Count || index >= ArenaTerrain.Limit)
            throw new InvalidDataException($"An arena can have up to {ArenaTerrain.Limit} terrain brushes.");
        if (Array.IndexOf(Layers[0].Cells, ArenaTerrain.FirstId + index) >= 0 && !GroundCompatible(terrain))
            throw new InvalidDataException("This terrain is painted on Ground. All its tiles must be collision-free.");
        if (index == Terrains.Count) Terrains.Add(terrain);
        else Terrains[index] = terrain;
        Version = Math.Max(Version, terrain.UsesRuins ? 5 : 3);
    }

    private TileSet customGround, customProps;

    public ArenaCustomTile CustomTile(int id)
    {
        int index = id - ArenaCustomTile.FirstId;
        return (uint)index < (uint)CustomTiles.Count ? CustomTiles[index] : null;
    }

    public bool Accepts(int id, bool ground)
    {
        if (Terrain(id) is { } terrain) return !ground || GroundCompatible(terrain);
        var tile = CustomTile(id);
        return tile == null ? ArenaTiles.Accepts(id, ground) : !ground || tile.Shapes.Length == 0;
    }

    public void SetCustomTile(int index, ArenaCustomTile tile)
    {
        tile.Validate();
        if (index == CustomTiles.Count && index < ArenaCustomTile.Limit) CustomTiles.Add(tile);
        else if ((uint)index < (uint)CustomTiles.Count)
        {
            int id = ArenaCustomTile.FirstId + index;
            if (tile.Shapes.Length > 0 && Layers[0].Cells.Distinct().Any(cell => cell == id || Terrain(cell)?.Uses(id) == true))
                throw new InvalidDataException("Erase this tile or its terrain from Ground before adding collision, or create a new tile.");
            CustomTiles[index] = tile;
        }
        else throw new InvalidDataException($"An arena can contain up to {ArenaCustomTile.Limit} custom tiles.");
        customGround = customProps = null;
        Version = Math.Max(Version, 2);
    }

    public TileSet RuntimeTiles(bool ground)
    {
        if (CustomTiles.Count == 0) return ArenaTiles.Set(ground);
        if (ground) return customGround ??= ArenaTiles.WithCustomTiles(this, true);
        return customProps ??= ArenaTiles.WithCustomTiles(this, false);
    }

    public static ArenaMap Blank(int width, int height, int floor)
    {
        var map = new ArenaMap
        {
            Width = width,
            Height = height,
            Floor = floor
        };
        map.AddLayer("Ground", false);
        Array.Fill(map.Layers[0].Cells, floor);
        map.AddLayer("Walls", true);
        return map;
    }

    public void AddLayer(string name, bool solid)
    {
        if (Layers.Count >= MaxLayers || Width * Height * (Layers.Count + 1) > MaxCells)
            throw new InvalidDataException("This map has reached its layer limit.");
        Layers.Add(new ArenaLayer { Name = name, Solid = solid, Cells = new int[Width * Height] });
    }

    public Vector2I LayerGrid(ArenaLayer layer) => new(Width / layer.Scale, Height / layer.Scale);

    // Keep the arena's physical bounds constant. Existing tiles retain their
    // relative positions and stay centered together as the layer grid changes.
    public void SetLayerTileSize(int index, int pixels)
    {
        if (!ValidTileSize(pixels)) throw new InvalidDataException("Unsupported tile size.");
        var layer = Layers[index];
        if (pixels == layer.TileSize) return;
        int scale = pixels / 16;
        if (index == 0 && (Width % scale != 0 || Height % scale != 0))
            throw new InvalidDataException($"Ground must cover the arena. Resize to multiples of {scale} first.");
        var oldSize = LayerGrid(layer);
        var newSize = new Vector2I(Width / scale, Height / scale);
        int empty = index == 0 ? Floor : 0;
        var min = oldSize;
        var max = -Vector2I.One;
        for (int i = 0; i < layer.Cells.Length; i++)
        {
            if (layer.Cells[i] == empty) continue;
            var cell = new Vector2I(i % oldSize.X, i / oldSize.X);
            min = min.Min(cell);
            max = max.Max(cell);
        }
        var cells = new int[newSize.X * newSize.Y];
        Array.Fill(cells, empty);
        if (max.X >= 0)
        {
            var span = max - min + Vector2I.One;
            if (span.X > newSize.X || span.Y > newSize.Y)
                throw new InvalidDataException("The painted area would extend outside the arena. Enlarge the map or clear some tiles first.");
            var dest = (min + (newSize - oldSize) / 2).Clamp(Vector2I.Zero, newSize - span);
            for (int row = 0; row < span.Y; row++)
                Array.Copy(layer.Cells, (min.Y + row) * oldSize.X + min.X, cells,
                    (dest.Y + row) * newSize.X + dest.X, span.X);
        }
        layer.TileSize = pixels;
        layer.Cells = cells;
        Version = Math.Max(Version, 4);
    }

    private static bool ValidTileSize(int pixels) => pixels is 16 or 32 or 48 or 64;

    public void Resize(int w, int h)
    {
        if (w * h * Layers.Count > MaxCells)
            throw new InvalidDataException("Choose a smaller map size.");
        int groundScale = Layers[0].Scale;
        if (w % groundScale != 0 || h % groundScale != 0)
            throw new InvalidDataException($"Map dimensions must be multiples of {groundScale} for this ground tile size.");
        var resized = new List<int[]>(Layers.Count);
        foreach (var layer in Layers)
        {
            var oldSize = LayerGrid(layer);
            var newSize = new Vector2I(w / layer.Scale, h / layer.Scale);
            int empty = layer == Layers[0] ? Floor : 0;
            var cells = new int[newSize.X * newSize.Y];
            Array.Fill(cells, empty);
            for (int i = 0; i < layer.Cells.Length; i++)
            {
                if (layer.Cells[i] == empty) continue;
                int x = i % oldSize.X, y = i / oldSize.X;
                if (x >= newSize.X || y >= newSize.Y)
                    throw new InvalidDataException("Move or erase painted cells outside the new bounds first.");
                cells[y * newSize.X + x] = layer.Cells[i];
            }
            resized.Add(cells);
        }
        for (int i = 0; i < Layers.Count; i++) Layers[i].Cells = resized[i];
        Width = w;
        Height = h;
    }

    public byte[] Pack()
    {
        using var output = new MemoryStream();
        using (var zip = new GZipStream(output, CompressionLevel.Fastest))
            JsonSerializer.Serialize(zip, this);
        return output.ToArray();
    }

    public static ArenaMap Read(byte[] bytes)
    {
        if (bytes == null || bytes.Length > 2000000)
            throw new InvalidDataException("Map file is too large.");
        using var input = new MemoryStream(bytes);
        using var zip = new GZipStream(input, CompressionMode.Decompress);
        using var decoded = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = zip.Read(buffer)) > 0)
        {
            if (decoded.Length + count > 4000000)
                throw new InvalidDataException("Map exceeds the size limit.");
            decoded.Write(buffer, 0, count);
        }

        decoded.Position = 0;
        var map = JsonSerializer.Deserialize<ArenaMap>(decoded);
        if (map == null || map.Version is not (1 or 2 or 3 or 4 or 5) || map.Width is < 16 or > MaxSize || map.Height is < 16 or > MaxSize || map.Floor is not (1 or 2) || string.IsNullOrWhiteSpace(map.Name) || map.Name.Length > 64 || map.Layers == null || map.Layers.Count is < 2 or > MaxLayers || map.Width * map.Height * map.Layers.Count > MaxCells)
            throw new InvalidDataException("Invalid arena dimensions, name or version.");
        if (map.CustomTiles == null || map.CustomTiles.Count > ArenaCustomTile.Limit ||
            (map.Version == 1 && map.CustomTiles.Count > 0) || map.CustomTiles.Any(tile => tile == null))
            throw new InvalidDataException("Invalid custom tile palette.");
        foreach (var tile in map.CustomTiles) tile.Validate();
        if (map.Terrains == null || map.Terrains.Count > ArenaTerrain.Limit || (map.Version < 3 && map.Terrains.Count != 0))
            throw new InvalidDataException("Invalid terrain palette.");
        foreach (var terrain in map.Terrains)
        {
            if (terrain == null) throw new InvalidDataException("Missing terrain definition.");
            terrain.Validate(map);
            if (map.Version < 5 && terrain.UsesRuins) throw new InvalidDataException("Ruins terrain tiles require map version 5.");
        }
        for (int i = 0; i < map.Layers.Count; i++)
        {
            var layer = map.Layers[i];
            if (layer == null || string.IsNullOrWhiteSpace(layer.Name) || layer.Name.Length > 48 ||
                !ValidTileSize(layer.TileSize) || (map.Version < 4 && layer.TileSize != 16))
                throw new InvalidDataException("Invalid arena layer or tile size.");
            var grid = map.LayerGrid(layer);
            if (layer.Cells?.Length != grid.X * grid.Y ||
                i == 0 && (layer.Solid || layer.Above || map.Width % layer.Scale != 0 || map.Height % layer.Scale != 0) ||
                layer.Cells.Distinct().Any(id => !map.Accepts(id, i == 0)))
                throw new InvalidDataException("Invalid arena layer or tile.");
        }

        return map;
    }
}

public static class ArenaLibrary
{
    private static string Root => ProjectSettings.GlobalizePath("user://arenas");

    public const string Draft = "recovery";
    public static IEnumerable<string> Entries() => Directory.Exists(Root) ? Directory.GetFiles(Root, "*.arena").Select(Path.GetFileNameWithoutExtension).Where(id => Guid.TryParseExact(id, "N", out _)).Order() : Enumerable.Empty<string>();
    private static string FilePath(string id) => Path.Combine(Root, id + ".arena");
    public static bool Exists(string id) => File.Exists(FilePath(id));
    public static ArenaMap Load(string id)
    {
        var path = FilePath(id);
        if (new FileInfo(path).Length > 2000000)
            throw new InvalidDataException("Map file is too large.");
        return ArenaMap.Read(File.ReadAllBytes(path));
    }

    public static string Save(ArenaMap map, string id = null)
    {
        id ??= Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Root);
        var path = FilePath(id);
        File.WriteAllBytes(path + ".tmp", map.Pack());
        File.Move(path + ".tmp", path, true);
        return id;
    }

    public static void Delete(string id)
    {
        if (Exists(id))
            File.Delete(FilePath(id));
    }
}
