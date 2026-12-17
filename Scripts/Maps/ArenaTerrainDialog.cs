using System;
using System.Linq;
using Godot;

public partial class ArenaTerrainDialog : ConfirmationDialog
{
    private readonly LineEdit brushName = new() { Name = "TerrainName", MaxLength = 48 };
    private readonly OptionButton fallback = new() { Name = "DefaultTile" };
    private readonly OptionButton variant = new() { Name = "VariantTile" };
    private readonly ItemList rules = new() { Name = "Rules", CustomMinimumSize = new(220, 210), FixedIconSize = new(28, 28) };
    private readonly Button[] neighbors = new Button[8];
    private readonly Label error = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(600, 34) };
    private readonly TextureRect sample = new() { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
    private ArenaTerrain draft;
    private ArenaMap map;
    private Control patternControls;
    private int selected = -1;
    private Button addRule;
    public bool Ground { get; init; }
    public int InitialTile { get; init; }


    public void Open(ArenaMap arena, ArenaTerrain original, Action<ArenaTerrain> apply)
    {
        map = arena;
        int firstTile = map.CustomTiles.Count > 0 ? ArenaCustomTile.FirstId : 0;
        if (ArenaTiles.TryRuinsCell(InitialTile, out var cell) && ArenaTiles.RuinsBrush(cell, Ground) >= 0)
            firstTile = ArenaTiles.RuinsBrush(cell, false);

        draft = new ArenaTerrain
        {
            Name = original?.Name ?? "New terrain",
            Fallback = original?.Fallback ?? firstTile
        };
        if (original != null)
            foreach (var r in original.Rules)
                draft.Rules.Add(new ArenaTerrainRule { Tile = r.Tile, Connected = r.Connected, Empty = r.Empty });

        Title = original == null ? "New terrain brush" : "Edit terrain brush";
        DialogHideOnOk = false;
        GetOkButton().Text = original == null ? "Create brush" : "Apply changes";
        var rows = new VBoxContainer { CustomMinimumSize = new(640, 0), TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
        AddChild(rows);
        rows.AddChild(new Label { Text = "Brush name" });
        rows.AddChild(brushName);
        var groupRow = new HBoxContainer();
        rows.AddChild(groupRow);
        groupRow.AddChild(new Label { Text = "Palette group" });
        var group = new LineEdit { Name = "PaletteGroup", Text = original?.PaletteGroup ?? "", MaxLength = 48,
            PlaceholderText = "Terrain brushes", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        groupRow.AddChild(group);
        brushName.Text = draft.Name;
        var defaultRow = new HBoxContainer();
        rows.AddChild(defaultRow);
        defaultRow.AddChild(new Label { Text = "Default tile" });
        defaultRow.AddChild(fallback);
        ConfigurePicker(fallback);
        ShowTile(fallback, draft.Fallback);
        void ChooseDefault(int id)
        {
            draft.Fallback = id;
            ShowTile(fallback, id);
            addRule.Disabled = false;
        }
        fallback.ItemSelected += i => ChooseDefault(fallback.GetItemId((int)i));
        Button(defaultRow, "Pick from Ruins…", () => PickRuins(draft.Fallback, ChooseDefault)).Name = "PickRuinsDefault";
        var columns = new HBoxContainer();
        rows.AddChild(columns);
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        columns.AddChild(list);
        list.AddChild(new Label { Text = "Connection rules" });
        list.AddChild(rules);
        rules.ItemSelected += i => SelectRule((int)i);
        var actions = new HBoxContainer();
        list.AddChild(actions);
        addRule = Button(actions, "Add rule", () =>
        {
            if (draft.Rules.Count >= ArenaTerrain.RuleLimit) return;
            draft.Rules.Add(new ArenaTerrainRule { Tile = draft.Fallback });
            RefreshRules(draft.Rules.Count - 1);
        });
        addRule.Disabled = draft.Fallback == 0;
        Button(actions, "Remove", () =>
        {
            if (selected < 0) return;
            draft.Rules.RemoveAt(selected);
            RefreshRules(Math.Min(selected, draft.Rules.Count - 1));
        });
        var detail = new VBoxContainer();
        columns.AddChild(detail);
        patternControls = detail;
        detail.AddChild(new Label { Text = "Use tile" });
        var variantRow = new HBoxContainer();
        detail.AddChild(variantRow);
        variantRow.AddChild(variant);
        ConfigurePicker(variant);
        void ChooseVariant(int id)
        {
            draft.Rules[selected].Tile = id;
            RefreshRules(selected);
        }
        variant.ItemSelected += i => ChooseVariant(variant.GetItemId((int)i));
        Button(variantRow, "Pick from Ruins…", () => PickRuins(draft.Rules[selected].Tile, ChooseVariant)).Name = "PickRuinsVariant";
        var presets = new MenuButton { Text = "Edge and corner presets ▾" };
        detail.AddChild(presets);
        var presetMenu = presets.GetPopup();
        for (int i = 0; i < Presets.Length; i++) presetMenu.AddItem(Presets[i].Name, i);
        presetMenu.IdPressed += id =>
        {
            var preset = Presets[(int)id];
            draft.Rules[selected].Connected = preset.Connected;
            draft.Rules[selected].Empty = preset.Empty;
            RefreshRules(selected);
        };
        var grid = new GridContainer { Columns = 3, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        detail.AddChild(grid);
        // Bit order matches the eight neighbors used by the stone floor brush.
        foreach (int bit in new[] { 4, 1, 5, 0, -1, 2, 6, 3, 7 })
        {
            if (bit == -1) { grid.AddChild(sample); continue; }
            var button = Button(grid, "", () => Cycle(bit));
            button.Name = "Neighbor" + bit;
            button.CustomMinimumSize = new(46, 40);
            neighbors[bit] = button;
        }
        rows.AddChild(new Label { Text = "Click a neighbor to cycle:  ·  ignore     +  same terrain     ×  other or empty" });
        rows.AddChild(new Label { Text = "The most specific match wins. Ties use the first rule. Unmatched cells use the default tile.", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(630, 52) });
        rows.AddChild(error);
        RefreshRules(draft.Rules.Count == 0 ? -1 : 0);
        Confirmed += () =>
        {
            try
            {
                draft.Name = brushName.Text.Trim();
                draft.PaletteGroup = group.Text.Trim();
                apply(draft);
                Hide();
                QueueFree();
            }
            catch (Exception e) { error.Text = e.Message; }
        };
        Canceled += QueueFree;
        PopupCentered(new Vector2I(700, 550));
    }

    // The default tile usually fills the interior. Edge and corner rules only
    // constrain the neighbors that define that boundary.
    private static readonly (string Name, int Connected, int Empty)[] Presets =
    {
        ("Top edge", 0, 2), ("Right edge", 0, 4), ("Bottom edge", 0, 8), ("Left edge", 0, 1),
        ("Outer top left", 0, 3), ("Outer top right", 0, 6),
        ("Outer bottom left", 0, 9), ("Outer bottom right", 0, 12),
        ("Inner top left", 3, 16), ("Inner top right", 6, 32),
        ("Inner bottom left", 9, 64), ("Inner bottom right", 12, 128),
        ("Isolated", 0, 15), ("Surrounded", 255, 0)
    };

    private void ConfigurePicker(OptionButton picker)
    {
        picker.AddThemeConstantOverride("icon_max_width", 28);
        for (int i = 0; i < map.CustomTiles.Count; i++)
        {
            var tile = map.CustomTiles[i];
            picker.AddIconItem(tile.Icon(), tile.Name, ArenaCustomTile.FirstId + i);
        }
    }

    private void ShowTile(OptionButton picker, int id)
    {
        if (id == 0)
        {
            picker.Select(-1);
            picker.Text = "Choose a tile";
            picker.Disabled = true;
            return;
        }
        picker.Disabled = false;
        int item = picker.GetItemIndex(id);
        if (item < 0)
        {
            var tile = map.TerrainTileDisplay(id);
            picker.AddIconItem(tile.Icon, tile.Name, id);
            item = picker.ItemCount - 1;
        }
        picker.Select(item);
    }

    private void PickRuins(int current, Action<int> choose)
    {
        var picker = new RuinsAtlasPicker();
        AddChild(picker);
        picker.Open(Ground, current, id =>
        {
            if (ArenaTiles.TryRuinsCell(id, out var cell)) choose(ArenaTiles.RuinsBrush(cell, false));
        });
    }

    private static Button Button(Control parent, string text, Action click)
    {
        var button = new Button { Text = text };
        parent.AddChild(button);
        button.Pressed += click;
        return button;
    }

    private void RefreshRules(int index)
    {
        rules.Clear();
        foreach (var rule in draft.Rules)
        {
            var tile = map.TerrainTileDisplay(rule.Tile);
            rules.AddItem(tile.Name, tile.Icon);
            rules.SetItemTooltip(rules.ItemCount - 1, PatternDescription(rule));
        }
        SelectRule(index);
    }

    private static readonly string[] Directions = { "Left", "Top", "Right", "Bottom", "Top left", "Top right", "Bottom left", "Bottom right" };

    private static string PatternDescription(ArenaTerrainRule rule) =>
        string.Join(", ", Enumerable.Range(0, 8).Where(i => ((rule.Connected | rule.Empty) & (1 << i)) != 0)
            .Select(i => Directions[i] + ((rule.Connected & (1 << i)) != 0 ? " connected" : " empty")));

    private void SelectRule(int index)
    {
        selected = index;
        patternControls.Visible = index >= 0;
        if (index < 0) return;
        rules.Select(index);
        var rule = draft.Rules[index];
        ShowTile(variant, rule.Tile);
        sample.Texture = rules.GetItemIcon(index);
        for (int i = 0; i < 8; i++)
        {
            int bit = 1 << i;
            bool connected = (rule.Connected & bit) != 0, empty = (rule.Empty & bit) != 0;
            neighbors[i].Text = connected ? "+" : empty ? "×" : "·";
            neighbors[i].Modulate = connected ? Colors.Aquamarine : empty ? Colors.LightSalmon : Colors.White;
            neighbors[i].TooltipText = Directions[i] + (connected ? ": same terrain" : empty ? ": other or empty" : ": ignored");
        }
    }

    private void Cycle(int index)
    {
        var rule = draft.Rules[selected];
        int bit = 1 << index;
        if ((rule.Connected & bit) != 0) { rule.Connected &= ~bit; rule.Empty |= bit; }
        else if ((rule.Empty & bit) != 0) rule.Empty &= ~bit;
        else rule.Connected |= bit;
        rules.SetItemTooltip(selected, PatternDescription(rule));
        SelectRule(selected);
    }
}
