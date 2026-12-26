using Godot;
using CardBase.Scripts;
using CardBase.Scripts.Cards;
using CardBase.Scripts.PlayerScripts;

public partial class AbilityFrame : TextureRect
{
    [Export] private TextureRect _abilityIcon;

    [Export] private Label _cdNumber;

    [Export] private ProgressBar _cdBar;

    [Export] private Label _stackCount;

    [Export] private Label _skillLevel;

    [Signal]
    public delegate void ClickedEventHandler(int index);
    
    public int SlotIndex { get; set; }
    private string _displayedAbilityGuid;

    private StatblockComponent stats;
    private NetAbility equipped;
    private CardTooltip openTooltip;
    private Vector2 sharedCooldown;
    public void BindStats(StatblockComponent source)
    {
        if (stats == source) return;
        if (IsInstanceValid(stats)) stats.StatChanged -= OnStatChanged;
        stats = source;
        if (stats != null) stats.StatChanged += OnStatChanged;
        RefreshOpenTooltip();
    }

    public override void _ExitTree() => BindStats(null);

    private void OnStatChanged(StatType stat, float value) => RefreshOpenTooltip();

    private CardPresentation Presentation()
    {
        return equipped != null && GlobalCardManager.Instance.AbilityCards.TryGetValue(equipped.GUID, out var card)
            ? CardPresentation.Build(card, stats, equipped) : null;
    }

    internal string Details(bool inspect = false) => Presentation()?.TooltipText(inspect) ?? "";

    private void RefreshOpenTooltip()
    {
        if (IsInstanceValid(openTooltip)) openTooltip.Display(Presentation());
    }

    public override Control _MakeCustomTooltip(string forText)
    {
        if (equipped == null) return null;
        return openTooltip = Presentation()?.Tooltip(GetViewport());
    }
    
    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {
        _abilityIcon.Texture = null;
        // Let the slot receive hover and swap input through all icon and cooldown overlays.
        foreach (var child in FindChildren("*", "Control", true, false))
            ((Control)child).MouseFilter = MouseFilterEnum.Ignore;
    }

    internal void UpdateSharedCooldown(Vector2 cooldown)
    {
        if (cooldown.X <= 0f && sharedCooldown.X <= 0f) return;
        sharedCooldown = cooldown;
        if (equipped != null) UpdateUi(equipped);
    }

    public void UpdateUi(NetAbility ability)
    {
        var loadoutChanged = !ReferenceEquals(ability, equipped);
        equipped = ability;
        if (ability == null)
        {
            TooltipText = string.Empty;
            RefreshOpenTooltip();
            _cdBar.Visible = false;
            _cdNumber.Visible = false;
            _stackCount.Text = string.Empty;
            _skillLevel.Text = string.Empty;
            if (_displayedAbilityGuid != null)
            {
                _abilityIcon.Texture = null;
                _displayedAbilityGuid = null;
            }
            return;
        }

        var recharging = ability.Stacks.X < ability.Stacks.Y;
        var sharedBlocksCast = sharedCooldown.X > 0f
            && (ability.Stacks.X > 0f || sharedCooldown.X > ability.Cooldowns.X);
        if (ability.Charge > 0)
        {
            _cdBar.Visible = _cdNumber.Visible = true;
            _cdBar.Value = ability.Charge * 100;
            _cdNumber.Text = $"{ability.Charge:P0}";
        }
        else if (sharedBlocksCast)
        {
            _cdBar.Visible = true;
            _cdNumber.Visible = true;
            _cdBar.Value = Mathf.Clamp(sharedCooldown.X / sharedCooldown.Y, 0f, 1f) * 100f;
            _cdNumber.Text = (Mathf.Ceil(sharedCooldown.X * 10f) / 10f).ToString("0.0");
        }
        else if (recharging)
        {
            _cdBar.Visible = true;
            _cdNumber.Visible = true;
            var recharge = CardPresentation.RechargeSeconds(ability.Cooldowns.Y, stats);
            _cdBar.Value = recharge > 0 ? Mathf.Clamp(ability.Cooldowns.X / recharge, 0, 1) * 100 : 0;
            _cdNumber.Text = ability.Cooldowns.X.ToString("0.0");
        }
        else
        {
            _cdBar.Visible = false;
            _cdNumber.Visible = false;
        }

        _stackCount.Text = ability.Stacks.Y > 1 ? $"{ability.Stacks.X} / {ability.Stacks.Y}" : string.Empty;
        _skillLevel.Text = CardPresentation.Ranks[ability.SkillLevel];
        if (loadoutChanged)
        {
            TooltipText = GlobalCardManager.Instance.AbilityCards[ability.GUID].DisplayName;
            RefreshOpenTooltip();
        }
        if (_displayedAbilityGuid != ability.GUID)
        {
            _abilityIcon.Texture = IconLoader.Instance.LoadImage(ability.IconPath);
            _displayedAbilityGuid = ability.GUID;
        }
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true, CtrlPressed: true })
        {
            EmitSignal(SignalName.Clicked, SlotIndex);
        }
    }
    
    public void on_frame_clicked()
    {
        
    }
}
