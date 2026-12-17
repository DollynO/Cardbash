using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class ArenaEditor : PanelContainer
{
    public event Action Closed;
    private ArenaMap map;
    private string fileId;
    private bool dirty;
    private readonly List<byte[]> undo = new(), redo = new();
    private readonly List<TileMapLayer> rendered = new();
    private int active, paint = 1;
    private readonly ItemList layers = new() { Name = "Layers", CustomMinimumSize = new(0, 112) };
    private readonly Dictionary<Tool, Button> toolButtons = new();
    private readonly OptionButton tileSize = new() { Name = "LayerTileSize" };
    private readonly LineEdit title = new()
    {
        MaxLength = 64
    }, layerName = new()
    {
        MaxLength = 48
    };
    private readonly CheckBox solid = new()
    {
        Text = "Collision"
    }, above = new()
    {
        Text = "Above players"
    }, visible = new()
    {
        Text = "Visible in editor"
    }, lockLayer = new()
    {
        Text = "Lock editing"
    }, grid = new()
    {
        Text = "Grid",
        ButtonPressed = true
    }, collisions = new()
    {
        Text = "Collision preview"
    };
    private readonly Label status = new();
    private Button editTile;
    private readonly VBoxContainer palette = new();
    private string openPaletteGroup = "Essentials";
    private readonly SubViewport view = new()
    {
        Disable3D = true,
        World2D = new World2D()
    };
    private Node2D world;
    private ArenaCanvas canvas;
    private float zoom = 1;
    private Vector2 offset;
    private bool refreshing;
    private byte[] before;
    private Vector2I anchor, last, hover;
    private Rect2I selection;
    private int[] clipboard;
    private Vector2I clipSize;
    private bool moving, panning;
    private CharacterBody2D player;
    private Button test;
    private enum Tool
    {
        Brush,
        Erase,
        Rectangle,
        Fill,
        Picker,
        Select
    }

    private Tool Mode { get; set; }

    private void SelectTool(Tool tool)
    {
        Mode = tool;
        toolButtons[tool].ButtonPressed = true;
        selection = default;
        canvas?.QueueRedraw();
    }
    private ArenaLayer Layer => map.Layers[active];

    public override void _Ready()
    {
        Theme = new Theme { DefaultFontSize = 20 };
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var margin = new MarginContainer();
        AddChild(margin);
        foreach (var edge in new[] { "left", "right", "top", "bottom" })
            margin.AddThemeConstantOverride("margin_" + edge, 12);
        var rows = new VBoxContainer();
        margin.AddChild(rows);
        rows.AddThemeConstantOverride("separation", 10);
        var bar = new HBoxContainer();
        rows.AddChild(bar);
        Button(bar, "‹ Main menu", () => Closed?.Invoke());
        title.CustomMinimumSize = new(230, 0);
        bar.AddChild(title);
        title.TextSubmitted += _ => Rename();
        title.FocusExited += Rename;
        Button(bar, "New", () => ChooseSize(true));
        Button(bar, "Open", Library);
        Button(bar, "Save", () => Save(false));
        Button(bar, "Save as", () => NameCopy());
        Button(bar, "Resize", () => ChooseSize(false));
        Button(bar, "Undo", () => History(undo, redo));
        Button(bar, "Redo", () => History(redo, undo));
        test = Button(bar, "Play test", Test);
        var main = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rows.AddChild(main);
        var shelf = new ScrollContainer
        {
            CustomMinimumSize = new(310, 0),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        main.AddChild(shelf);
        var side = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        shelf.AddChild(side);
        Heading(side, "Painting");
        var toolGrid = new GridContainer { Columns = 3 };
        side.AddChild(toolGrid);
        var toolGroup = new ButtonGroup();
        foreach (var tool in Enum.GetValues<Tool>())
        {
            var button = Button(toolGrid, tool.ToString(), () => SelectTool(tool));
            button.ToggleMode = true;
            button.ButtonGroup = toolGroup;
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            toolButtons.Add(tool, button);
        }
        SelectTool(Tool.Brush);
        var tileActions = new HBoxContainer();
        side.AddChild(tileActions);
        Button(tileActions, "Add tile…", () => TileDialog(false));
        editTile = Button(tileActions, "Edit tile…", () => { if (map.Terrain(paint) != null) TerrainDialog(true); else TileDialog(true); });
        var newTerrain = Button(side, "New terrain brush…", () => TerrainDialog(false));
        newTerrain.TooltipText = "Connect Ruins or custom tiles with neighbor rules.";
        side.AddChild(palette);
        var edits = new HBoxContainer();
        side.AddChild(edits);
        Button(edits, "Copy", Copy);
        Button(edits, "Paste", () => Paste(hover));
        Button(edits, "Clear", ClearSelection);
        Heading(side, "Layers");
        side.AddChild(layers);
        layers.ItemSelected += i =>
        {
            active = layers.GetItemMetadata((int)i).AsInt32();
            paint = active == 0 ? map.Floor : 3;
            selection = default;
            Refresh();
        };
        side.AddChild(layerName);
        var sizeRow = new HBoxContainer();
        sizeRow.AddChild(new Label { Text = "Tile size" });
        sizeRow.AddChild(tileSize);
        side.AddChild(sizeRow);
        foreach (int pixels in new[] { 16, 32, 48, 64 })
            tileSize.AddItem($"{pixels} × {pixels}", pixels);
        tileSize.TooltipText = "World size of each tile on this layer, including its collision.";
        tileSize.ItemSelected += item =>
        {
            if (refreshing) return;
            Guard(() => Change(() =>
            {
                map.SetLayerTileSize(active, tileSize.GetItemId((int)item));
                selection = default;
            }));
            tileSize.Select(tileSize.GetItemIndex(Layer.TileSize));
        };
        layerName.TextSubmitted += _ => RenameLayer();
        layerName.FocusExited += RenameLayer;
        var buttons = new HBoxContainer();
        side.AddChild(buttons);
        Button(buttons, "Add", () => Change(() =>
        {
            map.AddLayer("Layer " + (map.Layers.Count + 1), false);
            active = map.Layers.Count - 1;
            selection = default;
        }));
        Button(buttons, "↑", () => Reorder(1));
        Button(buttons, "↓", () => Reorder(-1));
        Button(buttons, "Delete", () =>
        {
            if (active < 2 || Layer.Locked)
                return;
            Confirm("Delete this layer?", () => Change(() =>
            {
                map.Layers.RemoveAt(active);
                active--;
                selection = default;
            }));
        });
        foreach (var box in new[] { solid, above, visible, lockLayer, grid, collisions })
            side.AddChild(box);
        solid.Toggled += v =>
        {
            if (!refreshing && active > 0)
                Change(() => Layer.Solid = v);
        };
        above.Toggled += v =>
        {
            if (!refreshing && active > 0)
                Change(() => Layer.Above = v);
        };
        visible.Toggled += v =>
        {
            if (refreshing)
                return;
            Layer.Hidden = !v;
            Draft();
            rendered[active].Visible = v;
            canvas.QueueRedraw();
        };
        lockLayer.Toggled += v =>
        {
            if (refreshing)
                return;
            Layer.Locked = v;
            tileSize.Disabled = v;
            Draft();
        };
        grid.Toggled += _ => canvas.QueueRedraw();
        collisions.Toggled += _ => PreviewCollision();
        var frame = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipContents = true
        };
        main.AddChild(frame);
        var container = new SubViewportContainer
        {
            Stretch = true,
            MouseFilter = MouseFilterEnum.Ignore
        };
        frame.AddChild(container);
        container.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        container.AddChild(view);
        canvas = new ArenaCanvas
        {
            Editor = this,
            FocusMode = FocusModeEnum.Click
        };
        frame.AddChild(canvas);
        canvas.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        canvas.GuiInput += CanvasInput;
        rows.AddChild(status);
        Install(ArenaMap.Blank(80, 48, 1), null);
        Callable.From(Fit).CallDeferred();
        if (ArenaLibrary.Exists(ArenaLibrary.Draft))
            Confirm("Restore your last editing draft?", () =>
            {
                Install(ArenaLibrary.Load(ArenaLibrary.Draft), null);
                dirty = true;
            });
    }

    private static void Heading(Control parent, string text)
    {
        var label = new Label
        {
            Text = text
        };
        label.AddThemeFontSizeOverride("font_size", 24);
        parent.AddChild(label);
    }

    private Button Button(Control parent, string text, Action action)
    {
        var button = new Button
        {
            Text = text,
            FocusMode = FocusModeEnum.None
        };
        parent.AddChild(button);
        button.Pressed += () => Guard(action);
        return button;
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            status.Text = e.Message;
        }
    }

    private void Confirm(string message, Action action, Window parent = null)
    {
        var dialog = new ConfirmationDialog
        {
            DialogText = message
        };
        ((Node)parent ?? this).AddChild(dialog);
        dialog.Confirmed += () =>
        {
            Guard(action);
            dialog.QueueFree();
        };
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }

    private void Rename()
    {
        if (refreshing || map == null)
            return;
        var name = title.Text.Trim();
        if (name.Length == 0)
        {
            title.Text = map.Name;
            return;
        }

        if (name != map.Name)
            Change(() => map.Name = name);
    }

    private void RenameLayer()
    {
        if (refreshing || active == 0 || map == null)
            return;
        string name = layerName.Text.Trim();
        if (name.Length == 0)
        {
            layerName.Text = Layer.Name;
            return;
        }

        if (name != Layer.Name)
            Change(() => Layer.Name = name);
    }

    private void Reorder(int delta)
    {
        int next = active + delta;
        if (active < 2 || next < 2 || next >= map.Layers.Count)
            return;
        Change(() =>
        {
            (map.Layers[next], map.Layers[active]) = (map.Layers[active], map.Layers[next]);
            active = next;
        });
    }

    private void Install(ArenaMap value, string id)
    {
        StopTest();
        clipboard = null;
        map = value;
        fileId = id;
        dirty = false;
        active = 0;
        selection = default;
        before = null;
        undo.Clear();
        redo.Clear();
        Rebuild();
        Fit();
        Report();
    }

    private void Rebuild()
    {
        StopTest();
        if (world != null)
        {
            view.RemoveChild(world);
            world.QueueFree();
        }

        rendered.Clear();
        world = new Node2D();
        view.AddChild(world);
        for (int i = 0; i < map.Layers.Count; i++)
        {
            var tileLayer = ArenaTiles.Build(world, map, i);
            rendered.Add(tileLayer);
            tileLayer.AddChild(new ArenaCollisionPreview { Name = "CollisionPreview", Visible = false });
            tileLayer.Visible = !map.Layers[i].Hidden;
        }

        ArenaTiles.Bounds(world, map);
        Refresh();
    }

    private void Refresh()
    {
        refreshing = true;
        title.Text = map.Name;
        layers.Clear();
        // List the frontmost artwork first, matching the order on the canvas.
        foreach (int index in Enumerable.Range(0, map.Layers.Count)
                     .OrderByDescending(i => map.Layers[i].Above).ThenByDescending(i => i))
        {
            var layer = map.Layers[index];
            int row = layers.AddItem(layer.Name);
            layers.SetItemMetadata(row, index);
            layers.SetItemTooltip(row, layer.Above ? "Above players" : "Below players");
            if (index == active) layers.Select(row);
        }
        layerName.Text = Layer.Name;
        tileSize.Select(tileSize.GetItemIndex(Layer.TileSize));
        tileSize.Disabled = Layer.Locked;
        layerName.Editable = active != 0;
        solid.Disabled = above.Disabled = active == 0;
        solid.ButtonPressed = Layer.Solid;
        above.ButtonPressed = Layer.Above;
        visible.ButtonPressed = !Layer.Hidden;
        lockLayer.ButtonPressed = Layer.Locked;
        if (!map.Accepts(paint, active == 0) || paint == 0)
            paint = active == 0 ? 1 : 3;
        ShowPalette();
        editTile.Disabled = map.CustomTile(paint) == null && map.Terrain(paint) == null;
        editTile.Text = map.Terrain(paint) == null ? "Edit tile…" : "Edit terrain…";
        refreshing = false;
        PreviewCollision();
        canvas.QueueRedraw();
    }

    private string PaletteGroup(int id)
    {
        var tile = map.CustomTile(id);
        if (tile != null)
        {
            if (!string.IsNullOrWhiteSpace(tile.PaletteGroup)) return tile.PaletteGroup.Trim();
            return tile.Name.StartsWith("Ruins · ", StringComparison.Ordinal) ? "Ruins wall pieces" : "Custom tiles";
        }
        var terrain = map.Terrain(id);
        if (terrain != null)
        {
            if (!string.IsNullOrWhiteSpace(terrain.PaletteGroup)) return terrain.PaletteGroup.Trim();
            return terrain.Name == RuinsWallPreset.Name ? "Ruins" : "Terrain brushes";
        }
        return ArenaTiles.TryRuinsCell(id, out _) ? "Ruins" : "Essentials";
    }

    private void ChoosePaint(int id)
    {
        paint = id;
        openPaletteGroup = PaletteGroup(id);
        if (Mode is Tool.Select or Tool.Picker or Tool.Erase) SelectTool(Tool.Brush);
        Refresh();
    }

    private void BrowseRuins()
    {
        var picker = new RuinsAtlasPicker();
        AddChild(picker);
        picker.Open(active == 0, paint, ChoosePaint);
    }

    private void ShowPalette()
    {
        foreach (var item in palette.GetChildren())
        {
            palette.RemoveChild(item);
            item.QueueFree();
        }

        var groups = new Dictionary<string, List<Action<Control>>>(StringComparer.OrdinalIgnoreCase);
        void Add(string group, Action<Control> show)
        {
            if (!groups.TryGetValue(group, out var entries))
                groups[group] = entries = new List<Action<Control>>();
            entries.Add(show);
        }

        void Choice(int id, string name, Func<Texture2D> icon, string tip = "")
        {
            Add(PaletteGroup(id), parent =>
            {
                var button = Button(parent, name, () => ChoosePaint(id));
                StylePaletteButton(button, icon());
                button.ToggleMode = true;
                button.ButtonPressed = paint == id;
                button.TooltipText = tip;
            });
        }

        for (int id = 1; id < ArenaTiles.Labels.Length; id++)
        {
            if (!map.Accepts(id, active == 0)) continue;
            var xy = id switch
            {
                1 => new Vector2I(0, 32),
                2 => new(15, 15),
                3 => new(15, 31),
                4 => new(0, 33),
                _ => new(1, 33)
            };
            Choice(id, ArenaTiles.Labels[id], () => new AtlasTexture
            {
                Atlas = GD.Load<Texture2D>("res://Sprites/GameSprites/Tilesets/ArenaPalette.png"),
                Region = new Rect2(xy * 16, new Vector2(16, 16))
            });
        }

        Add("Ruins", parent => Button(parent, "Browse ruins tiles…", BrowseRuins));
        if (ArenaTiles.TryRuinsCell(paint, out var cell))
            Choice(paint, $"Ruins ({cell.X}, {cell.Y})", () => ArenaTiles.RuinsIcon(cell));

        if (active != 0 && !map.Terrains.Any(t => t.Name == RuinsWallPreset.Name))
            Add("Ruins", parent =>
            {
                var preset = Button(parent, RuinsWallPreset.Name, () => Change(() =>
                {
                    paint = RuinsWallPreset.AddTo(map);
                    if (!Layer.Locked && Layer.TileSize == 16 && Layer.Cells.All(cell => cell == 0))
                        map.SetLayerTileSize(active, 32);
                    SelectTool(Tool.Brush);
                }));
                StylePaletteButton(preset, RuinsWallPreset.Icon());
                preset.TooltipText = "Add the editable round-post wall brush to this map.";
            });
        for (int i = 0; i < map.Terrains.Count; i++)
        {
            int id = ArenaTerrain.FirstId + i;
            if (!map.Accepts(id, active == 0)) continue;
            var terrain = map.Terrains[i];
            Choice(id, terrain.Name, () => map.TerrainTileDisplay(terrain.Fallback).Icon,
                $"Terrain brush · {terrain.Rules.Count} connection rules");
        }
        for (int i = 0; i < map.CustomTiles.Count; i++)
        {
            int id = ArenaCustomTile.FirstId + i;
            if (!map.Accepts(id, active == 0)) continue;
            var tile = map.CustomTiles[i];
            Choice(id, tile.Name, tile.Icon);
        }

        foreach (var (group, entries) in groups)
        {
            bool expanded = string.Equals(group, openPaletteGroup, StringComparison.OrdinalIgnoreCase);
            var header = Button(palette, (expanded ? "▾ " : "▸ ") + group, () =>
            {
                openPaletteGroup = expanded ? null : group;
                ShowPalette();
            });
            header.Alignment = HorizontalAlignment.Left;
            header.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            header.TooltipText = group;
            if (!expanded) continue;
            var items = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            if (entries.Count > 5)
            {
                var scroll = new ScrollContainer
                {
                    CustomMinimumSize = new(0, 200),
                    HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
                };
                palette.AddChild(scroll);
                scroll.AddChild(items);
            }
            else palette.AddChild(items);
            foreach (var entry in entries) entry(items);
            var selected = items.GetChildren().OfType<Button>().FirstOrDefault(b => b.ButtonPressed);
            if (selected != null && items.GetParent() is ScrollContainer list)
                list.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, selected);
        }
    }

    private static void StylePaletteButton(Button button, Texture2D icon)
    {
        button.Alignment = HorizontalAlignment.Left;
        button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        button.CustomMinimumSize = new(0, 40);
        button.ExpandIcon = true;
        button.AddThemeConstantOverride("icon_max_width", 32);
        button.TextureFilter = TextureFilterEnum.Nearest;
        button.Icon = icon;
    }

    private void TerrainDialog(bool edit)
    {
        int index = edit ? paint - ArenaTerrain.FirstId : map.Terrains.Count;
        if (index >= ArenaTerrain.Limit) throw new InvalidOperationException("Terrain brush limit reached.");
        var dialog = new ArenaTerrainDialog { Ground = active == 0, InitialTile = paint };
        AddChild(dialog);
        dialog.Open(map, edit ? map.Terrain(paint) : null, terrain => Change(() =>
        {
            map.SetTerrain(index, terrain);
            paint = ArenaTerrain.FirstId + index;
            openPaletteGroup = PaletteGroup(paint);
            if (active == 0 && !map.Accepts(paint, true)) active = 1;
            SelectTool(Tool.Brush);
        }));
    }

    private void TileDialog(bool edit)
    {
        int index = edit ? paint - ArenaCustomTile.FirstId : map.CustomTiles.Count;
        if (!edit && index >= ArenaCustomTile.Limit)
            throw new InvalidOperationException($"This map already has {ArenaCustomTile.Limit} custom tiles.");
        var dialog = new ArenaTileDialog();
        AddChild(dialog);
        dialog.Open(edit ? map.CustomTile(paint) : null, tile => Change(() =>
        {
            map.SetCustomTile(index, tile);
            paint = ArenaCustomTile.FirstId + index;
            openPaletteGroup = PaletteGroup(paint);
            if (active == 0 && tile.Shapes.Length > 0) active = 1;
            SelectTool(Tool.Brush);
        }));
    }

    private void PreviewCollision()
    {
        foreach (var tileLayer in rendered)
            tileLayer.GetNode<ArenaCollisionPreview>("CollisionPreview").Visible =
                collisions.ButtonPressed && tileLayer.CollisionEnabled && player == null;
    }

    private void Fit()
    {
        if (canvas.Size.X < 1)
            return;
        zoom = Mathf.Clamp(Mathf.Min(canvas.Size.X / (map.Width * 16), canvas.Size.Y / (map.Height * 16)) * 0.94f, 0.15f, 4);
        offset = (canvas.Size - new Vector2(map.Width, map.Height) * 16 * zoom) / 2;
        TransformView();
    }

    private void TransformView()
    {
        view.CanvasTransform = new Transform2D(0, new Vector2(zoom, zoom), 0, offset);
        canvas.QueueRedraw();
    }

    private void Report()
    {
        status.Text = $"{map.Width} × {map.Height}    •    Wheel to zoom    •    Middle drag to pan    •    Select and drag to move";
        if (ArenaTiles.Disconnected(map))
            status.Text += "    •    Warning: disconnected floor areas";
    }

    private void Draft()
    {
        dirty = true;
        ArenaLibrary.Save(map, ArenaLibrary.Draft);
    }

    private void Save(bool copy)
    {
        Rename();
        fileId = ArenaLibrary.Save(map, copy ? null : fileId);
        ArenaLibrary.Delete(ArenaLibrary.Draft);
        dirty = false;
        status.Text = "Saved " + map.Name;
    }

    private void Change(Action action)
    {
        if (player != null)
            return;
        var old = map.Pack();
        action();
        Commit(old);
        Rebuild();
    }

    private void Commit(byte[] old)
    {
        undo.Add(old);
        if (undo.Count > 32)
            undo.RemoveAt(0);
        redo.Clear();
        Draft();
        Report();
    }

    private void History(List<byte[]> from, List<byte[]> to)
    {
        if (from.Count == 0 || player != null)
            return;
        to.Add(map.Pack());
        clipboard = null;
        map = ArenaMap.Read(from[^1]);
        from.RemoveAt(from.Count - 1);
        active = Math.Min(active, map.Layers.Count - 1);
        selection = default;
        Rebuild();
        Draft();
        Report();
    }

    private void NameCopy()
    {
        var dialog = new ConfirmationDialog
        {
            Title = "Save arena as"
        };
        var input = new LineEdit
        {
            Text = map.Name + " copy",
            MaxLength = 64,
            CustomMinimumSize = new(320, 0)
        };
        dialog.AddChild(input);
        AddChild(dialog);
        dialog.Confirmed += () => Guard(() =>
        {
            if (input.Text.Trim().Length > 0)
            {
                title.Text = input.Text;
                Save(true);
            }

            dialog.QueueFree();
        });
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
        input.GrabFocus();
        input.SelectAll();
    }

    private void Library()
    {
        var dialog = new AcceptDialog
        {
            Title = "Arena library"
        };
        var rows = new VBoxContainer
        {
            CustomMinimumSize = new(420, 0)
        };
        var scroll = new ScrollContainer
        {
            CustomMinimumSize = new(460, 300)
        };
        scroll.AddChild(rows);
        dialog.AddChild(scroll);
        AddChild(dialog);
        Button(rows, RuinsWallPreset.Name + " (example)", () =>
        {
            void OpenExample()
            {
                Install(RuinsWallPreset.Example(), null);
                active = 1;
                paint = ArenaTerrain.FirstId;
                openPaletteGroup = PaletteGroup(paint);
                SelectTool(Tool.Rectangle);
                Refresh();
                Draft();
                dialog.QueueFree();
            }
            if (dirty) Confirm("Open the example and replace the current draft?", OpenExample, dialog);
            else OpenExample();
        });
        foreach (var id in ArenaLibrary.Entries())
        {
            try
            {
                var saved = ArenaLibrary.Load(id);
                var row = new HBoxContainer();
                rows.AddChild(row);
                Button(row, saved.Name, () =>
                {
                    void OpenSaved()
                    {
                        Install(saved, id);
                        ArenaLibrary.Delete(ArenaLibrary.Draft);
                        dialog.QueueFree();
                    }
                    if (dirty) Confirm("Open this arena and replace the current draft?", OpenSaved, dialog);
                    else OpenSaved();
                });
                Button(row, "Delete", () => Confirm("Delete " + saved.Name + " from your library?", () =>
                {
                    ArenaLibrary.Delete(id);
                    if (id == fileId)
                        fileId = null;
                    row.QueueFree();
                }, dialog));
            }
            catch (Exception e)
            {
                rows.AddChild(new Label { Text = e.Message });
            }
        }

        if (rows.GetChildCount() == 0)
            rows.AddChild(new Label { Text = "No saved arenas yet." });
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }

    private void ChooseSize(bool create)
    {
        var dialog = new ConfirmationDialog
        {
            Title = create ? "New arena" : "Resize arena"
        };
        var fields = new VBoxContainer
        {
            CustomMinimumSize = new(330, 0)
        };
        dialog.AddChild(fields);
        AddChild(dialog);
        var preset = new OptionButton();
        fields.AddChild(preset);
        foreach (string s in new[] { "Custom", "Small · 48 × 32", "Medium · 80 × 48", "Large · 160 × 96" })
            preset.AddItem(s);
        if (create)
            preset.AddItem("Copy original arena");
        SpinBox Dimension(string name, int value)
        {
            var row = new HBoxContainer();
            fields.AddChild(row);
            row.AddChild(new Label { Text = name });
            var input = new SpinBox
            {
                MinValue = 16,
                MaxValue = ArenaMap.MaxSize,
                Value = value
            };
            row.AddChild(input);
            return input;
        }

        var w = Dimension("Width (16 px cells)", map.Width);
        var h = Dimension("Height (16 px cells)", map.Height);
        var floor = new OptionButton { Visible = create };
        floor.AddItem("Grass floor");
        floor.AddItem("Stone floor");
        fields.AddChild(floor);
        preset.ItemSelected += i =>
        {
            if (i is >= 1 and <= 3)
            {
                w.Value = new[] { 48, 80, 160 }[i - 1];
                h.Value = new[] { 32, 48, 96 }[i - 1];
            }
        };
        dialog.Confirmed += () => Guard(() =>
        {
            try
            {
                if (create)
                {
                    var next = preset.Selected == 4 ? ArenaTiles.Template() : ArenaMap.Blank((int)w.Value, (int)h.Value, floor.Selected + 1);
                    void OpenNew()
                    {
                        Install(next, null);
                        Draft();
                    }

                    if (dirty)
                        Callable.From(() => Confirm("Replace your unsaved draft with the new arena?", OpenNew)).CallDeferred();
                    else
                        OpenNew();
                }
                else
                {
                    Change(() => { map.Resize((int)w.Value, (int)h.Value); selection = default; });
                    Fit();
                }
            }
            finally
            {
                dialog.QueueFree();
            }
        });
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }

    private bool Editable => player == null && !Layer.Locked && !Layer.Hidden;

    private Vector2I LayerGrid => map.LayerGrid(Layer);
    private bool Inside(Vector2I p) => p.X >= 0 && p.Y >= 0 && p.X < LayerGrid.X && p.Y < LayerGrid.Y;
    private Vector2I Clamp(Vector2I p) => p.Clamp(Vector2I.Zero, LayerGrid - Vector2I.One);
    private static Rect2I Region(Vector2I a, Vector2I b) => new(a.Min(b), a.Max(b) - a.Min(b) + Vector2I.One);
    private int Index(Vector2I p) => p.Y * LayerGrid.X + p.X;
    private int Empty => active == 0 ? map.Floor : 0;

    private bool modified;
    private void CanvasInput(InputEvent e)
    {
        if (player != null)
            return;
        if (e is not InputEventMouse pointer)
            return;
        var mouse = pointer.Position;
        hover = (Vector2I)((mouse - offset) / (Layer.TileSize * zoom)).Floor();
        if (e is InputEventMouseMotion motion)
        {
            if (panning)
            {
                offset += motion.Relative;
                TransformView();
                return;
            }

            if (before != null && Mode is Tool.Brush or Tool.Erase)
            {
                var end = Clamp(hover);
                int steps = Math.Max(Math.Abs(end.X - last.X), Math.Abs(end.Y - last.Y));
                for (int i = 1; i <= steps; i++)
                    Put((Vector2I)((Vector2)last).Lerp(end, (float)i / steps).Round(), Mode == Tool.Erase ? Empty : paint);
                last = end;
            }

            canvas.QueueRedraw();
            return;
        }

        if (e is not InputEventMouseButton b)
            return;
        if (b.ButtonIndex == MouseButton.Middle)
        {
            panning = b.Pressed;
            return;
        }

        if (b.Pressed && b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            float old = zoom;
            zoom = Mathf.Clamp(zoom * (b.ButtonIndex == MouseButton.WheelUp ? 1.25f : 0.8f), 0.15f, 6);
            offset = mouse - (mouse - offset) * (zoom / old);
            TransformView();
            return;
        }

        if (b.ButtonIndex != MouseButton.Left)
            return;
        if (b.Pressed && Inside(hover))
        {
            canvas.GrabFocus();
            anchor = last = hover;
            modified = false;
            if (Mode == Tool.Picker)
            {
                int id = Layer.Cells[Index(hover)];
                if (id != 0)
                {
                    ChoosePaint(id);
                }

                return;
            }

            if (Mode != Tool.Select && !Editable)
                return;
            before = map.Pack();
            if (Mode == Tool.Select)
            {
                moving = Editable && selection.HasPoint(anchor);
                if (!moving)
                    selection = default;
            }
            else if (Mode == Tool.Fill)
                Flood();
            else if (Mode != Tool.Rectangle)
                Put(hover, Mode == Tool.Erase ? Empty : paint);
        }
        else if (!b.Pressed && before != null)
        {
            var end = Clamp(hover);
            if (Mode == Tool.Rectangle)
                foreach (var p in Cells(Region(anchor, end)))
                    Put(p, paint, false);
            if (Mode == Tool.Select)
            {
                if (moving && end != anchor)
                {
                    Copy();
                    var dest = (selection.Position + end - anchor).Clamp(Vector2I.Zero, LayerGrid - clipSize);
                    foreach (var p in Cells(selection))
                        Put(p, Empty, false);
                    Stamp(dest);
                }
                else if (!moving)
                    selection = Region(anchor, end);
            }

            if (modified)
            {
                if (Mode is Tool.Rectangle or Tool.Fill or Tool.Select)
                    Rebuild();
                Guard(() => Commit(before));
            }

            before = null;
            moving = false;
        }

        canvas.QueueRedraw();
    }

    private static IEnumerable<Vector2I> Cells(Rect2I rect)
    {
        for (int y = rect.Position.Y; y < rect.End.Y; y++)
            for (int x = rect.Position.X; x < rect.End.X; x++)
                yield return new(x, y);
    }

    private void Put(Vector2I p, int value, bool redraw = true)
    {
        if (!Inside(p) || Layer.Cells[Index(p)] == value)
            return;
        Layer.Cells[Index(p)] = value;
        modified = true;
        if (redraw)
            foreach (var neighbor in Cells(new(p - Vector2I.One, new(3, 3))))
                if (Inside(neighbor))
                    ArenaTiles.Paint(rendered[active], map, active, neighbor);
    }

    private void Flood()
    {
        var cells = Layer.Cells;
        int source = cells[Index(anchor)];
        if (source == paint)
            return;
        var queue = new Queue<int>();
        queue.Enqueue(Index(anchor));
        cells[Index(anchor)] = paint;
        while (queue.TryDequeue(out int i))
            foreach (var n in ArenaTiles.Adjacent(i, LayerGrid.X, LayerGrid.Y))
                if (cells[n] == source)
                {
                    cells[n] = paint;
                    queue.Enqueue(n);
                }

        modified = true;
    }

    private void Copy()
    {
        if (!selection.HasArea())
            return;
        clipSize = selection.Size;
        clipboard = Cells(selection).Select(p => Layer.Cells[Index(p)]).ToArray();
        status.Text = $"Copied {clipSize.X} × {clipSize.Y} cells. Hover over the destination and press Ctrl+V.";
    }

    private void Stamp(Vector2I pos)
    {
        int n = 0;
        selection = new(pos, clipSize);
        foreach (var p in Cells(selection))
            Put(p, clipboard[n++], false);
    }

    private void Paste(Vector2I pos)
    {
        if (!Editable || clipboard == null)
            return;
        if (clipSize.X > LayerGrid.X || clipSize.Y > LayerGrid.Y || clipboard.Distinct().Any(id => !map.Accepts(id, active == 0)))
        {
            status.Text = "The copied tiles do not fit this layer.";
            return;
        }

        pos = pos.Clamp(Vector2I.Zero, LayerGrid - clipSize);
        Change(() => Stamp(pos));
    }

    private void ClearSelection()
    {
        if (Editable && selection.HasArea())
            Change(() =>
            {
                foreach (var p in Cells(selection))
                    Put(p, Empty, false);
            });
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k)
            return;
        if (player != null)
        {
            if (k.Keycode == Key.Escape)
                StopTest();
            return;
        }

        if (k.CtrlPressed || k.MetaPressed)
        {
            switch (k.Keycode)
            {
                case Key.Z:
                    if (k.ShiftPressed)
                        History(redo, undo);
                    else
                        History(undo, redo);
                    break;
                case Key.Y:
                    History(redo, undo);
                    break;
                case Key.C:
                    Copy();
                    break;
                case Key.V:
                    Paste(hover);
                    break;
                case Key.S:
                    Guard(() => Save(false));
                    break;
                default:
                    return;
            }
        }
        else if (k.Keycode == Key.Delete)
            ClearSelection();
        else
            return;
        GetViewport().SetInputAsHandled();
    }

    private Vector2 previousOffset;
    private float previousZoom;
    private void Test()
    {
        if (player != null)
        {
            StopTest();
            return;
        }

        var spots = ArenaTiles.Spawns(map, 1);
        if (spots.Length == 0)
        {
            status.Text = "No clear test spawn. Open up a patch of floor first.";
            return;
        }

        previousZoom = zoom;
        previousOffset = offset;
        player = new CharacterBody2D
        {
            Position = spots[spots.Length / 2],
            CollisionLayer = 4,
            CollisionMask = 3,
            ZIndex = 5,
            MotionMode = CharacterBody2D.MotionModeEnum.Floating
        };
        world.AddChild(player);
        player.AddChild(new CollisionShape2D { Position = new(1.5f, -2), Shape = new RectangleShape2D { Size = new(23, 38) } });
        var sprite = new AnimatedSprite2D
        {
            SpriteFrames = GD.Load<SpriteFrames>("res://AnimationRes/PlayerAnimation/PlayerCharacterAnimation.tres"),
            Scale = new(2, 2),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        player.AddChild(sprite);
        sprite.Play("move_down");
        foreach (var l in rendered)
            l.Visible = true;
        zoom = 2;
        test.Text = "Return to editor";
        status.Text = "Move with WASD. Press Esc to return.";
        SetTestingControls(true);
        PreviewCollision();
        canvas.GrabFocus();
        Follow();
    }

    private void StopTest()
    {
        if (player == null)
            return;
        player.QueueFree();
        player = null;
        zoom = previousZoom;
        offset = previousOffset;
        TransformView();
        for (int i = 0; i < rendered.Count; i++)
            rendered[i].Visible = !map.Layers[i].Hidden;
        test.Text = "Play test";
        SetTestingControls(false);
        PreviewCollision();
        Report();
    }

    private void SetTestingControls(bool testing)
    {
        foreach (var control in test.GetParent().GetChildren())
            if (control is Control item && item != test)
                item.Visible = !testing;
        palette.GetParent().GetParent<Control>().Visible = !testing;
    }

    private void Follow()
    {
        offset = canvas.Size / 2 - player.Position * zoom;
        TransformView();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (player == null)
            return;
        player.Velocity = Input.GetVector("MoveLeft", "MoveRight", "MoveUp", "MoveDown") * 240;
        player.MoveAndSlide();
        Follow();
    }

    internal void Overlay(Control c)
    {
        if (map == null || player != null)
            return;
        float stride = Layer.TileSize * zoom;
        var lo = Clamp((Vector2I)((-offset) / stride).Floor());
        var hi = Clamp((Vector2I)((c.Size - offset) / stride).Ceil());
        if (grid.ButtonPressed && stride >= 8)
        {
            var tint = new Color(1, 1, 1, 0.12f);
            for (int x = lo.X; x <= hi.X + 1; x++)
                c.DrawLine(offset + new Vector2(x, lo.Y) * stride, offset + new Vector2(x, hi.Y + 1) * stride, tint);
            for (int y = lo.Y; y <= hi.Y + 1; y++)
                c.DrawLine(offset + new Vector2(lo.X, y) * stride, offset + new Vector2(hi.X + 1, y) * stride, tint);
        }

        var rect = selection;
        if (before != null && Mode is Tool.Select or Tool.Rectangle)
            rect = moving ? new Rect2I(selection.Position + Clamp(hover) - anchor, selection.Size) : Region(anchor, Clamp(hover));
        if (rect.HasArea())
            c.DrawRect(new Rect2(offset + (Vector2)rect.Position * stride, (Vector2)rect.Size * stride), Colors.Gold, false, 2);
        if (Inside(hover))
            c.DrawRect(new Rect2(offset + (Vector2)hover * stride, Vector2.One * stride), Colors.White, false, 1);
    }
}
