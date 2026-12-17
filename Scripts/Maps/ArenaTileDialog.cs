using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using Godot;

public partial class ArenaTileDialog : ConfirmationDialog
{
    private const string TileFolder = "res://Sprites/GameSprites/Tilesets/";
    private static readonly string[] Sheets = { "ArenaPalette", "TX Tileset Grass", "TX Tileset Stone Ground", "TX Tileset Wall", "TX Struct", "RA_Ruins" };
    private byte[] pixels;
    private readonly LineEdit tileName = new() { MaxLength = 48, PlaceholderText = "Tile name", Name = "TileName" };
    private readonly Label message = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly ArenaShapeCanvas canvas = new() { Name = "PolygonCanvas", CustomMinimumSize = new(260,260), TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
    private readonly ArenaTileSheet sheet = new() { Name = "Sheet", TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
    private readonly OptionButton sources = new(), shapeList = new();

    public void Open(ArenaCustomTile original, Action<ArenaCustomTile> apply)
    {
        Title = original == null ? "Add tile" : "Edit tile";
        DialogHideOnOk = false;
        GetOkButton().Text = original == null ? "Add to palette" : "Apply changes";
        var rows = new VBoxContainer { CustomMinimumSize = new(720, 0) };
        AddChild(rows);
        rows.AddChild(tileName);
        var groupRow = new HBoxContainer();
        rows.AddChild(groupRow);
        groupRow.AddChild(new Label { Text = "Palette group" });
        var group = new LineEdit { Name = "PaletteGroup", Text = original?.PaletteGroup ?? "", MaxLength = 48,
            PlaceholderText = "Custom tiles", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        groupRow.AddChild(group);
        tileName.Text = original?.Name ?? "New tile";
        var columns = new HBoxContainer();
        rows.AddChild(columns);
        var art = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var collision = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        columns.AddChild(art);
        columns.AddChild(collision);
        art.AddChild(new Label { Text = "Artwork · select a 16 × 16 tile" });
        art.AddChild(sources);
        int start = original == null ? 0 : 1;
        if (original != null) sources.AddItem("Current artwork");
        foreach (string name in Sheets) sources.AddItem(name);
        sources.ItemSelected += i => Try(() =>
        {
            if (original != null && i == 0) sheet.Open(original.Image());
            else if (i >= start && i < start + Sheets.Length) OpenBundled(Sheets[i-start]);
            else if (imported != null) sheet.Open((Image)imported.Duplicate());
        });
        var scroll = new ScrollContainer { CustomMinimumSize = new(242,200), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        art.AddChild(scroll);
        scroll.AddChild(sheet);
        AddButton(art, "Import PNG…", Browse);
        sheet.Picked += data =>
        {
            pixels = data;
            using var image = Image.CreateFromData(16,16,false,Image.Format.Rgba8,data);
            canvas.Artwork = ImageTexture.CreateFromImage(image);
            canvas.QueueRedraw();
        };

        collision.AddChild(new Label { Text = "Collision polygons" });
        var toolbar = new HBoxContainer();
        collision.AddChild(toolbar);
        toolbar.AddChild(shapeList);
        shapeList.ItemSelected += i => { canvas.Active = (int)i; canvas.QueueRedraw(); };
        AddButton(toolbar, "+", () =>
        {
            if (canvas.Shapes.Count >= ArenaCustomTile.MaxShapes) return;
            canvas.Shapes.Add(new()); SelectShape(canvas.Shapes.Count-1);
        });
        AddButton(toolbar, "Remove", () =>
        {
            canvas.Shapes.RemoveAt(canvas.Active);
            if (canvas.Shapes.Count == 0) canvas.Shapes.Add(new());
            SelectShape(Math.Max(0, canvas.Active-1));
        });
        collision.AddChild(canvas);
        AddButton(collision, "Full tile", () =>
        {
            canvas.Shapes[canvas.Active] = new() { new(0,0), new(16,0), new(16,16), new(0,16) };
            canvas.QueueRedraw();
        });
        rows.AddChild(new Label { Text = "Click to add a point or split an edge. Drag a point to move it.\nRight-click to remove a point. An empty tile shape has no collision." });
        message.CustomMinimumSize = new(700, 46);
        rows.AddChild(message);
        if (original != null)
            foreach (var polygon in original.Shapes) canvas.Shapes.Add(ArenaCustomTile.Points(polygon).ToList());
        if (canvas.Shapes.Count == 0) canvas.Shapes.Add(new());
        SelectShape(0);
        if (original == null) OpenBundled(Sheets[0]);
        else sheet.Open(original.Image());
        Confirmed += () => Try(() =>
        {
            var tile = new ArenaCustomTile
            {
                Name = tileName.Text.Trim(),
                PaletteGroup = group.Text.Trim(),
                Pixels = pixels,
                Shapes = canvas.Shapes.Where(poly => poly.Count != 0)
                    .Select(poly => poly.SelectMany(v => new[] { (int)v.X, (int)v.Y }).ToArray()).ToArray()
            };
            apply(tile);
            Hide();
            QueueFree();
        });
        Canceled += QueueFree;
        PopupCentered(new Vector2I(760, 550));
    }

    private Image imported;

    private void OpenBundled(string name) => sheet.Open(GD.Load<Texture2D>(TileFolder + name + ".png").GetImage());

    private void SelectShape(int index)
    {
        shapeList.Clear();
        for (int i = 0; i < canvas.Shapes.Count; i++) shapeList.AddItem("Shape " + (i+1));
        shapeList.Select(index);
        canvas.Active = index;
        canvas.QueueRedraw();
    }

    private void Try(Action action)
    {
        try { message.Text = ""; action(); }
        catch (Exception e) { message.Text = e.Message; }
    }

    private static void AddButton(Control parent, string text, Action action)
    {
        var button = new Button { Text = text };
        parent.AddChild(button);
        button.Pressed += action;
    }

    private void Browse()
    {
        var picker = new FileDialog { Title = "Import tile artwork", Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenFile, Filters = new[] { "*.png ; PNG tilesheets" } };
        AddChild(picker);
        picker.FileSelected += path =>
        {
            Try(() => ImportPng(path));
            picker.QueueFree();
        };
        picker.Canceled += picker.QueueFree;
        picker.PopupCenteredRatio(0.75f);
    }

    private void ImportPng(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is < 33 or > 16777216) throw new InvalidDataException("Choose a PNG smaller than 16 MB.");
        byte[] bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        uint width = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16));
        uint height = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20));
        if (!bytes.AsSpan(0,8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) ||
            !bytes.AsSpan(12,4).SequenceEqual("IHDR"u8) ||
            width is 0 or > 2048 || height is 0 or > 2048 || width % 16 != 0 || height % 16 != 0)
            throw new InvalidDataException("Choose a PNG up to 2048 × 2048 with dimensions divisible by 16.");
        var image = new Image();
        if (image.LoadPngFromBuffer(bytes) != Error.Ok)
        {
            image.Dispose();
            throw new InvalidDataException("The PNG could not be opened.");
        }
        if (imported == null) sources.AddItem(Path.GetFileName(path));
        else sources.SetItemText(sources.ItemCount-1, Path.GetFileName(path));
        imported?.Dispose();
        imported = image;
        sources.Select(sources.ItemCount-1);
        sheet.Open((Image)image.Duplicate());
        if (tileName.Text == "New tile") tileName.Text = Path.GetFileNameWithoutExtension(path);
    }

    public override void _ExitTree() => imported?.Dispose();
}
