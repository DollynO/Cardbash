using CardBase.Scripts;
using CardBase.Scripts.PlayerScripts;
using Godot;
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
        }

        Add(StatType.Armor, "res://Sprites/StatOverview/amor_icon.png", "Armor", "Defends the player from physical damage");
        Add(StatType.EnergyShield, "res://Sprites/StatOverview/energy_shield_icon.png", "Energy Shield", "Shields for magic damage");
        Add(StatType.CritChance, "res://Sprites/StatOverview/crit.png", "Crit", "Crit change doubles damage");
        Add(StatType.MovementSpeed, "res://Sprites/StatOverview/movement.png", "Movement speed", "Movement speed of the player");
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
        StatType.MovementSpeed => value.ToString("0"),
        StatType.Armor or StatType.EnergyShield or StatType.CritChance => value.ToString("0.00"),
        _ => FormatPercentBonus(value),
    };

    private void OnStatChanged(StatType stat, float value)
    {
        if (_statOverviewElements.TryGetValue(stat, out var element)) element.UpdateValue(FormatStat(stat, value));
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

        foreach (var player in gameManager.GetPlayers())
        {
            var po = PlayerOverviewScene.Instantiate<OverviewPlayer>();
            po.Name = player.Name;
            po.Update(player, gameManager.ScoreSystem.GetTeamScore(player));

            PlayerOverview.AddChild(po);
        }
    }
}
