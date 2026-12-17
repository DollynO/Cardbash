using System;
using System.IO;
using Godot;

internal static class RuinsWallPreset
{
    public const string Name = "Round-post ruins wall";
    private const string SheetPath = "res://Sprites/GameSprites/Tilesets/RA_Ruins.png";

    // Atlas coordinates in the gray, mossy wall section. The mask names the
    // exposed sides of each piece in the terrain editor's L/U/R/D bit order.
    private const int Left = 1, Top = 2, Right = 4, Bottom = 8;
    private static readonly (string Name, int X, int Y, int Empty)[] Parts =
    {
        ("Stone center", 1, 13, 0),
        ("Upper left post", 0, 12, Top | Left), ("Upper rail", 1, 12, Top),
        ("Upper right post", 4, 12, Top | Right), ("Left rail", 0, 13, Left),
        ("Right rail", 4, 13, Right), ("Lower left post", 0, 14, Bottom | Left),
        ("Lower rail", 1, 14, Bottom), ("Lower right post", 4, 14, Bottom | Right)
    };

    private static readonly (string Name, int X)[] FaceParts =
    {
        ("Left post base", 0), ("Masonry face", 1), ("Right post base", 4)
    };

    private static ArenaCustomTile Piece(Image sheet, string name, int x, int y, bool solid)
    {
        using var cell = sheet.GetRegion(new Rect2I(x * 16, y * 16, 16, 16));
        return new ArenaCustomTile
        {
            Name = "Ruins · " + name,
            PaletteGroup = "Ruins wall pieces",
            Pixels = cell.GetData(),
            Shapes = solid ? new[] { new[] { 0, 0, 16, 0, 16, 16, 0, 16 } } : Array.Empty<int[]>()
        };
    }

    private static Image ReadSheet()
    {
        var image = GD.Load<Texture2D>(SheetPath).GetImage();
        if (image.IsCompressed()) image.Decompress();
        image.Convert(Image.Format.Rgba8);
        return image;
    }

    public static Texture2D Icon() => new AtlasTexture
    {
        Atlas = GD.Load<Texture2D>(SheetPath),
        Region = new Rect2(0, 12 * 16, 16, 16)
    };

    public static int AddTo(ArenaMap map)
    {
        if (map.CustomTiles.Count + Parts.Length + FaceParts.Length > ArenaCustomTile.Limit || map.Terrains.Count >= ArenaTerrain.Limit)
            throw new InvalidDataException("This preset needs twelve free custom tile slots and one terrain brush slot.");
        using var sheet = ReadSheet();
        var terrain = new ArenaTerrain { Name = Name, PaletteGroup = "Ruins", Fallback = ArenaCustomTile.FirstId + map.CustomTiles.Count };
        foreach (var part in Parts)
        {
            int id = ArenaCustomTile.FirstId + map.CustomTiles.Count;
            map.SetCustomTile(map.CustomTiles.Count, Piece(sheet, part.Name, part.X, part.Y, true));
            if (part.Empty != 0) terrain.Rules.Add(new ArenaTerrainRule { Tile = id, Empty = part.Empty });
        }
        foreach (var part in FaceParts)
            map.SetCustomTile(map.CustomTiles.Count, Piece(sheet, part.Name, part.X, 15, false));

        int index = map.Terrains.Count;
        map.SetTerrain(index, terrain);
        return ArenaTerrain.FirstId + index;
    }

    public static ArenaMap Example()
    {
        var map = ArenaMap.Blank(24, 16, 1);
        map.Name = Name + " example";
        int brush = AddTo(map);
        var walls = map.Layers[1].Cells;
        const int x = 10, y = 6, width = 5, height = 3;
        for (int row = 0; row < height; row++)
            Array.Fill(walls, brush, (y + row) * map.Width + x, width);

        map.AddLayer("Wall face", false);
        int face = ArenaCustomTile.FirstId + map.CustomTiles.Count - FaceParts.Length;
        for (int col = 0; col < width; col++)
            map.Layers[2].Cells[(y + height) * map.Width + x + col] = face + (col == 0 ? 0 : col == width - 1 ? 2 : 1);
        map.SetLayerTileSize(1, 32);
        map.SetLayerTileSize(2, 32);
        return map;
    }
}
