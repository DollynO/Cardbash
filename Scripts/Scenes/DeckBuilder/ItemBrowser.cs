using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CardBase.Prefabs.Cards;
using CardBase.Scripts.Cards;
using CardBase.Scripts.GameSettings;
using Godot;

namespace CardBase.Scripts.SceneScripts;

public partial class DeckBuilder
{
    private static string[] Values(string[] tags, string dimension)
    {
        IEnumerable<string> values = dimension switch
        {
            "Category" => tags.Where(t => t.StartsWith("Primary:")).Select(t => t[8..]),
            "Activation" => tags.Intersect(["Instant", "Channeled", "Passive", "Charged", "Toggle", "Reactive"]),
            "Mechanics" => tags.Except(["Physical", "Fire", "Ice", "Darkness", "Poison", "Lightning", "Holy",
                "Instant", "Channeled", "Passive", "Reactive", "Core", "Self", "Direction", "Enemy", "Ally", "Position",
                "Strike", "DamagingProjectile", "Volley", "Projectile", "Melee", "Ray", "AoE", "Defense", "Utility", "Area"])
                .Where(t => !t.StartsWith("Primary:")),
            "Target" => tags.Intersect(["Self", "Enemy", "Ally", "Position", "Direction", "Minion"]),
            "Trigger" => tags.Where(t => t.StartsWith("On")).DefaultIfEmpty("Passive"),
            "Attack type" => tags.Intersect(["Projectile", "Melee", "Ray", "Area", "Utility", "Defense", "Movement"]),
            "Element" => tags.Intersect(["Physical", "Fire", "Ice", "Darkness", "Poison", "Lightning", "Holy"]).DefaultIfEmpty("Any element"),
            "From" or "To" => tags.Where(t => t.StartsWith(dimension + ":")).Select(t => t.Split(':')[1]),
            "Conversion" => tags.Where(t => t.StartsWith("From:") || t.StartsWith("To:")).Select(t => t.Replace(":", " ")),
            _ => tags.Intersect(["Damage", "ProjectileSpeed", "Durability", "Size", "Range", "MovementSpeed", "Critical", "Recharge",
                "Ailment", "MaximumLife", "Armor", "EnergyShield", "Regeneration", "Lifesteal", "Barrier", "CooldownReduction",
                "ProjectileSize", "Healing", "Knockback", "AilmentDamage", "AilmentDuration", "BuffDuration"])
        };
        return values.Select(t => t == "Area" ? "AoE" : Regex.Replace(t, "(?<=[a-z])([A-Z])", " $1")).ToArray();
    }

    private void BuildBrowser(GridContainer grid, GameplayConfigKind kind)
    {
        var abilities = kind == GameplayConfigKind.Ability;
        var noun = abilities ? "abilities" : "items";
        string[] dimensions = abilities ? ["Element", "Category", "Activation", "Mechanics", "Target"]
            : ["Trigger", "Attack type", "Element", "Stat increases", "From", "To"];
        var filters = dimensions.ToDictionary(d => d, _ => new HashSet<string>());
        var cards = grid.GetChildren().OfType<CardTemplate>().Select(t => t.Card).ToArray();
        var metadata = cards.ToDictionary(card => card, card =>
        {
            var entry = GameplayConfigManager.GetEntry(kind, card.EffectGUID);
            var tags = entry?.Tags ?? [];
            var values = dimensions.Append("Conversion").ToDictionary(d => d, d => Values(tags, d));
            var text = $"{card.DisplayName} {entry?.Description} {string.Join(" ", entry?.Upgrades ?? [])} " +
                       string.Join(" ", values.Values.SelectMany(v => v));
            return (values, text);
        });

        var tab = grid.GetParent<VBoxContainer>();
        var header = new HBoxContainer();
        var search = new LineEdit
        {
            Name = "Search", PlaceholderText = $"Search {noun} by name or effect",
            SizeFlagsHorizontal = SizeFlags.ExpandFill, ClearButtonEnabled = true
        };
        var grouping = new OptionButton();
        grouping.AddItem("None");
        foreach (var name in dimensions.Except(["From", "To"])) grouping.AddItem(name);
        if (!abilities) grouping.AddItem("Conversion");
        var clear = new Button { Text = "Clear all" };
        header.AddChild(search);
        header.AddChild(new Label { Text = "  Group by " });
        header.AddChild(grouping);
        header.AddChild(clear);
        tab.AddChild(header);
        var row = new HFlowContainer();
        tab.AddChild(row);
        var status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        status.AddThemeColorOverride("font_color", new Color("#eac986"));
        tab.AddChild(status);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        tab.AddChild(scroll);
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(column);
        grid.Reparent(column);
        var groups = new VBoxContainer();
        column.AddChild(groups);
        var menus = new Dictionary<string, MenuButton>();
        foreach (var dimension in dimensions)
        {
            var button = new MenuButton { Text = dimension };
            row.AddChild(button);
            menus.Add(dimension, button);
            var menu = button.GetPopup();
            menu.HideOnCheckableItemSelection = false;
            foreach (var value in cards.SelectMany(c => metadata[c].values[dimension]).Distinct().Order()) menu.AddCheckItem(value);
            menu.IndexPressed += index =>
            {
                var i = (int)index;
                var value = menu.GetItemText(i);
                if (!filters[dimension].Add(value)) filters[dimension].Remove(value);
                menu.SetItemChecked(i, filters[dimension].Contains(value));
                Refresh();
            };
        }
        clear.Pressed += () =>
        {
            foreach (var set in filters.Values) set.Clear();
            foreach (var button in menus.Values)
            {
                var menu = button.GetPopup();
                for (int i = 0; i < menu.ItemCount; i++) menu.SetItemChecked(i, false);
            }
            search.Clear();
            grouping.Select(0);
            Refresh();
        };
        grouping.ItemSelected += _ => Refresh();
        search.TextChanged += _ => Refresh();
        scroll.Resized += ResizeGrids;
        Refresh();

        void ResizeGrids()
        {
            var width = grid.GetChild<CardTemplate>(0).CustomMinimumSize.X;
            var gap = grid.GetThemeConstant("h_separation");
            grid.Columns = Math.Max(1, (int)((scroll.Size.X - 20 + gap) / (width + gap)));
            foreach (var section in groups.GetChildren().OfType<GridContainer>()) section.Columns = grid.Columns;
        }

        void Refresh()
        {
            var query = search.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Matches(Card card)
            {
                var (values, text) = metadata[card];
                return query.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase)) &&
                    filters.All(f => f.Value.Count == 0 || f.Value.Overlaps(values[f.Key]) ||
                        f.Key == "Element" && values[f.Key].Contains("Any element"));
            }
            var found = cards.Where(Matches).ToArray();
            scroll.ScrollVertical = 0;
            var active = filters.Where(f => f.Value.Count > 0).Select(f => $"{f.Key} · {string.Join(", ", f.Value)}");
            status.Text = (found.Length == 0 ? $"No matching {noun}. Try clearing a filter." : $"{found.Length} of {cards.Length} {noun}") +
                          "     " + string.Join("     ", active);
            foreach (var (name, button) in menus)
                button.Modulate = filters[name].Count == 0 ? Colors.White : new Color("#ffda87");
            foreach (var child in groups.GetChildren()) { groups.RemoveChild(child); child.QueueFree(); }
            grid.Visible = grouping.Selected == 0;
            if (grouping.Selected == 0)
            {
                var visibleCards = found.ToHashSet();
                foreach (var child in grid.GetChildren().OfType<CardTemplate>()) child.Visible = visibleCards.Contains(child.Card);
                return;
            }
            var entries = found.SelectMany(card => metadata[card].values[grouping.Text].DefaultIfEmpty("Other").Select(key => (key, card)));
            foreach (var section in entries.GroupBy(e => e.key).OrderBy(g => g.Key))
            {
                groups.AddChild(new Label { Text = $"{section.Key}   ·   {section.Count()}" });
                var sectionGrid = new GridContainer { Columns = grid.Columns };
                sectionGrid.AddThemeConstantOverride("h_separation", grid.GetThemeConstant("h_separation"));
                sectionGrid.AddThemeConstantOverride("v_separation", grid.GetThemeConstant("v_separation"));
                groups.AddChild(sectionGrid);
                foreach (var entry in section) AddTemplate(sectionGrid, entry.card);
            }
        }
    }
}
