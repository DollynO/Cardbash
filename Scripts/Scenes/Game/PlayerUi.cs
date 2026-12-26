using CardBase.Scripts;
using CardBase.Scripts.Items;
using CardBase.Scripts.PlayerScripts;
using Godot;
using System.Linq;
using Godot.Collections;

public partial class PlayerUi : Control
{
    [Export] private Panel PlayerOverviewPanel;
    [Export] private VBoxContainer PlayerOverview;
    [Export] private PackedScene PlayerOverviewScene;
    private GameManager gameManager;
    private PlayerCharacter currentPlayer;
    [Export] Array<AbilityFrame> _abilityFrames;
    [Export] private AbilityPopupMenu _abilityPopupMenu;
    
    [Export] private GridContainer statOverviewContainer;
    [Export] private PackedScene statOverviewScene;

    [Export] private GridContainer extendedStatOverviewContainer;
    
    private System.Collections.Generic.Dictionary<StatType, StatOverviewElement> _statOverviewElements = new();

    private int slotCallerIndex;

    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {
        PlayerOverviewPanel.Visible = false;
        gameManager = GetNode<GameManager>("/root/Main/Game");
        
        foreach (var abilityFrame in _abilityFrames)
        {
            abilityFrame.SlotIndex = abilityFrame.GetIndex();
            abilityFrame.Clicked += openAbilityMenu;
        }

        _abilityPopupMenu.Clicked += newAbilityIndexClicked;

        
        foreach (var child in statOverviewContainer.GetChildren())
        {
            child.QueueFree();
        }
        foreach (var child in extendedStatOverviewContainer.GetChildren())
        {
            child.QueueFree();
        }
    }

    private void createStatOverview()
    {
        void Add(StatType stat, string icon, string name, string description, GridContainer container = null)
        {
            var value = FormatStat(stat, currentPlayer.StatBlock.GetStat(stat));
            AddStatOverviewElement(stat, icon, name, description, value, container);
            _statOverviewElements[stat].Detail = () =>
            {
                var sources = "";
                if (stat == StatType.MovementSpeed && currentPlayer.ItemManagerComponent.Count(Chaos.LivingTitan) is > 0 and var copies)
                {
                    var factor = Mathf.Pow(Chaos.LivingTitan.Param("speed", .6f), copies);
                    sources = $"\nLiving Titan ×{copies} · speed ×{factor:0.###} ({(1 - factor) * 100:0.##}% less)";
                }
                return description + sources + Milestone.Describe(stat, currentPlayer.StatBlock.BuildStat(stat)) + "\nC  ·  All statistics";
            };
        }

        Add(StatType.Armor, "res://Sprites/StatOverview/amor_icon.png", "Armor", "Defends the player from physical damage");
        Add(StatType.EnergyShield, "res://Sprites/StatOverview/energy_shield_icon.png", "Energy Shield", "Shields for magic damage");
        Add(StatType.CritChance, "res://Sprites/StatOverview/crit.png", "Crit", "Critical chance in points. Each full 100 grants a tier.");
        Add(StatType.MovementSpeed, "res://Sprites/StatOverview/movement.png", "Movement speed", "Movement speed of the player");
        Add(StatType.Life, "res://Sprites/Items/life_armour.png", "Maximum Life", "Base Life including boons, scaled by Life bonuses and penalties.");
        Add(StatType.GlobalDamage, "res://Sprites/Items/physical_orb.png", "Global damage", "Damage bonus applied across all damage types.");
        Add(StatType.CooldownReduction, "res://Sprites/Items/spirit_book.png", "Cooldown duration", "Fraction of the original recharge time before item effects.");
        Add(StatType.Lifesteal, "res://Sprites/Items/shaman_puppet.png", "Lifesteal", "Fraction of eligible damage returned as Life.");
        Add(StatType.DmgFireBonus, "res://Sprites/Items/fire_orb.png", "Fire damage", "Increased fire damage", extendedStatOverviewContainer);
        Add(StatType.DmgIceBonus, "res://Sprites/Items/ice_orb.png", "Ice damage", "Increased ice damage", extendedStatOverviewContainer);
        Add(StatType.DmgLightningBonus, "res://Sprites/Items/lightning_orb.png", "Lightning damage", "Increased lightning damage", extendedStatOverviewContainer);
        Add(StatType.DmgPoisonBonus, "res://Sprites/Items/poison_orb.png", "Poison damage", "Increased poison damage", extendedStatOverviewContainer);
        Add(StatType.DmgPhysicalBonus, "res://Sprites/Items/physical_orb.png", "Physical damage", "Increased physical damage", extendedStatOverviewContainer);
        Add(StatType.DmgHolyBonus, "res://Sprites/Items/holy_orb.png", "Holy damage", "Increased holy damage", extendedStatOverviewContainer);
        Add(StatType.DmgDarknessBonus, "res://Sprites/Items/darkness_orb.png", "Darkness damage", "Increased darkness damage", extendedStatOverviewContainer);
    }

    private void AddStatOverviewElement(
        StatType statType,
        string iconPath,
        string name,
        string description,
        string value,
        GridContainer container = null)
    {
        var element = statOverviewScene.Instantiate<StatOverviewElement>();
        var data = new StatOverviewElementData(iconPath, name, description, value);
        (container ?? statOverviewContainer).AddChild(element);
        element.Init(data);
        _statOverviewElements[statType] = element;
    }

    private static string FormatStat(StatType stat, float value) => stat switch
    {
        StatType.CooldownReduction => StatDisplay.Format(stat, value),
        StatType.Life or StatType.MovementSpeed => value.ToString("0.##"),
        StatType.Armor or StatType.EnergyShield or StatType.CritChance => value.ToString("0.00"),
        _ => FormatPercentBonus(value),
    };

    private void OnStatChanged(StatType stat, float value)
    {
        if (statValues.TryGetValue(stat, out var label))
            label.Text = StatDisplay.Format(stat, currentPlayer.StatBlock.GetStat(stat));
        if (_statOverviewElements.TryGetValue(stat, out var element)) element.UpdateValue(FormatStat(stat, currentPlayer.StatBlock.GetStat(stat)));
    }

    private void OnSlotChanged(int slot, NetAbility ability) => _abilityFrames[slot].UpdateUi(ability);

    public override void _ExitTree()
    {
        if (currentPlayer == null) return;
        currentPlayer.StatBlock.StatChanged -= OnStatChanged;
        currentPlayer.AbilityComponent.SlotChanged -= OnSlotChanged;
    }

    private static string FormatPercentBonus(float value)
    {
        var percent = value * 100f;
        return percent > 0 ? $"+{percent:0}%" : $"{percent:0}%";
    }
    
    private void newAbilityIndexClicked(int index)
    {
        _abilityPopupMenu.Visible = false;
        currentPlayer.AbilityComponent.SwapAbilities(slotCallerIndex, index);
    }
    
    private void openAbilityMenu(int index)
    {
        _abilityPopupMenu.Visible = true;
        _abilityPopupMenu.ShowAbilities(currentPlayer.AbilityComponent.GetNetAbilities(), currentPlayer.StatBlock);
        slotCallerIndex = index;
        _abilityPopupMenu.GlobalPosition = _abilityFrames[index].GlobalPosition - _abilityPopupMenu.Size;
    }

    // Called every frame. 'delta' is the elapsed time since the previous frame.
    public override void _Process(double delta)
    {
        if (Input.IsActionJustPressed("HudPlayerOverview"))
        {
            CreatePlayerOverview();
        }

        if (currentPlayer != null && Input.IsActionJustPressed("CharacterStats") &&
            GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit))
            ToggleStats();

        PlayerOverviewPanel.Visible = Input.IsActionPressed("HudPlayerOverview");

        if (currentPlayer == null)
        {
            currentPlayer = gameManager.GetPlayerCharacter(Multiplayer.GetUniqueId());
            if (currentPlayer == null) return;

            foreach (var frame in _abilityFrames) frame.BindStats(currentPlayer.StatBlock);
            createStatOverview();
            currentPlayer.StatBlock.StatChanged += OnStatChanged;
            currentPlayer.AbilityComponent.SlotChanged += OnSlotChanged;
            for (var i = 0; i < _abilityFrames.Count; i++)
                OnSlotChanged(i, currentPlayer.AbilityComponent.GetNetAbility(i));
        }

        var sharedCooldown = gameManager.Phase == MatchPhase.Combat && currentPlayer.IsTargetable
            ? currentPlayer.AbilityComponent.GetSharedCooldown() : Vector2.Zero;
        foreach (var frame in _abilityFrames) frame.UpdateSharedCooldown(sharedCooldown);
    }

    private void CreatePlayerOverview()
    {
        foreach (var child in PlayerOverview.GetChildren())
        {
            child.QueueFree();
        }

        foreach (var player in gameManager.GetPlayers()
                     .OrderByDescending(player => gameManager.ScoreSystem.GetTeamScore(player))
                     .ThenBy(player => player.TeamId)
                     .ThenByDescending(player => player.Kills)
                     .ThenBy(player => player.Deaths)
                     .ThenBy(player => player.PlayerId))
        {
            var po = PlayerOverviewScene.Instantiate<OverviewPlayer>();
            po.Name = player.Name;
            po.Update(player, gameManager.ScoreSystem.GetTeamScore(player));

            PlayerOverview.AddChild(po);
        }
    }

    private CenterContainer characterStats;
    private readonly System.Collections.Generic.Dictionary<StatType, Label> statValues = new();

    private void ToggleStats()
    {
        if (characterStats != null)
        {
            characterStats.Visible = !characterStats.Visible;
            return;
        }

        characterStats = new CenterContainer { Name = "CharacterStats", ZIndex = 65, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(characterStats);
        characterStats.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = new Color("#181c26fa"), BorderColor = new Color("#927345") };
        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(8);
        foreach (var side in System.Enum.GetValues<Side>()) style.SetContentMargin(side, 26);
        panel.AddThemeStyleboxOverride("panel", style);
        characterStats.AddChild(panel);
        var body = new VBoxContainer();
        panel.AddChild(body);
        var heading = new Label { Text = "Character statistics                                         C  ·  Close" };
        heading.AddThemeFontSizeOverride("font_size", 28);
        body.AddChild(heading);
        body.AddChild(new HSeparator());
        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 44);
        body.AddChild(columns);

        int Group(StatType stat) => stat switch
        {
            _ when StatblockComponent.DamageConversionStats.ContainsKey(stat) => 3,
            _ when StatblockComponent.DamageBonusStats.Values.Contains(stat) => 1,
            StatType.GlobalDamage or StatType.CritChance or StatType.CritBonus or StatType.GlobalAilmentChance
                or StatType.AilmentDamage or StatType.AilmentDuration => 1,
            StatType.Life or StatType.Armor or StatType.EnergyShield or StatType.Healing or StatType.Lifesteal
                or StatType.Regeneration or StatType.Barrier or StatType.Darkness or StatType.Blinding
                or StatType.MovementSpeed or StatType.BuffDuration or StatType.IncreasedMinionLife => 0,
            _ => 2
        };
        var titles = new[] { "Survival & movement", "Damage", "Abilities", "Conversion" };
        foreach (var group in System.Enum.GetValues<StatType>().GroupBy(Group).OrderBy(g => g.Key))
        {
            var column = new VBoxContainer();
            column.AddThemeConstantOverride("separation", 10);
            columns.AddChild(column);
            var title = new Label { Text = titles[group.Key], Modulate = new Color("#f4ce80") };
            title.AddThemeFontSizeOverride("font_size", 23);
            column.AddChild(title);
            foreach (var stat in group)
            {
                var row = new HBoxContainer { CustomMinimumSize = new Vector2(322, 0) };
                column.AddChild(row);
                var name = new Label { Text = StatDisplay.Name(stat), SizeFlagsHorizontal = SizeFlags.ExpandFill };
                var amount = new Label { Text = StatDisplay.Format(stat, currentPlayer.StatBlock.GetStat(stat)),
                    Modulate = new Color("#9bdccc") };
                name.AddThemeFontSizeOverride("font_size", 19);
                amount.AddThemeFontSizeOverride("font_size", 19);
                row.AddChild(name);
                row.AddChild(amount);
                statValues[stat] = amount;
            }
        }
    }
}
