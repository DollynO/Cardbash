using CardBase.Scripts;
using CardBase.Scripts.Cards;
using CardBase.Scripts.PlayerScripts;
using Godot;
using System.Linq;

public partial class CardTemplate : TextureRect
{
    [Export] private RichTextLabel DescriptionLabel;
    [Export] private Label NameLabel;
    [Export] private TextureRect Image;
    [Export] private Panel HoverFrame;
    [Export] private Label TierLabel;
    [Export] private RichTextLabel ImpactLabel;

    [Signal] public delegate void CardClickedEventHandler(Card card);

    private PlayerCharacter player;
    private Card card;
    private CardPresentation copy;
    private CardTooltip openTooltip;
    private int loadoutRevision;
    internal string Details(bool inspect) => copy?.TooltipText(inspect);

    public Card Card
    {
        get => card;
        set
        {
            card = value;
            Texture = IconLoader.Instance.LoadImage(value.CardType switch
            {
                CardType.Ability => "res://Sprites/Cards/AbilityCardFront.png",
                CardType.Item => "res://Sprites/Cards/ItemCardFront.png",
                _ => "res://Sprites/Cards/WorldCardFront.png"
            });
            Image.Texture = value.IconPath == null ? null : IconLoader.Instance.LoadImage(value.IconPath);
            NameLabel.Text = value.DisplayName;
            FitTitle();
            Refresh();
        }
    }

    public void ShowOffer(Card offeredCard, PlayerCharacter owner)
    {
        player = owner;
        Card = offeredCard;
    }

    public override void _Ready()
    {
        MouseEntered += () => HoverFrame.Show();
        MouseExited += () => HoverFrame.Hide();
        NameLabel.Resized += FitTitle;
        FitTitle();
        if (player == null) { FitDescription(); return; }
        player.StatBlock.StatChanged += OnStatChanged;
        player.AbilityComponent.SlotChanged += OnSlotChanged;
        Refresh();
    }

    public override void _ExitTree()
    {
        if (!IsInstanceValid(player)) return;
        player.StatBlock.StatChanged -= OnStatChanged;
        player.AbilityComponent.SlotChanged -= OnSlotChanged;
    }

    private void OnStatChanged(StatType stat, float value) => Refresh();
    private void OnSlotChanged(int slot, NetAbility ability)
    {
        if (loadoutRevision != player.AbilityComponent.LoadoutRevision) Refresh();
    }

    private void Refresh()
    {
        if (card == null) return;
        loadoutRevision = player?.AbilityComponent.LoadoutRevision ?? 0;
        var owned = player?.AbilityComponent.GetNetAbilities().FirstOrDefault(a => a.GUID == card.EffectGUID);
        copy = CardPresentation.Build(card, player?.StatBlock, owned, player != null);
        TierLabel.Text = copy.Heading;
        DescriptionLabel.Text = copy.Face;
        if (IsInsideTree()) FitDescription();
        ImpactLabel.Visible = copy.Primary.Length > 0;
        ImpactLabel.Text = "[center]" + copy.Primary + "[/center]";
        TooltipText = card.DisplayName;
        if (IsInstanceValid(openTooltip)) openTooltip.Display(copy);
    }

    private void FitDescription()
    {
        DescriptionLabel.AddThemeFontSizeOverride("normal_font_size", 12);
        DescriptionLabel.AddThemeConstantOverride("line_separation", 0);
        if (DescriptionLabel.GetContentHeight() <= DescriptionLabel.Size.Y) return;
        DescriptionLabel.AddThemeFontSizeOverride("normal_font_size", 11);
        DescriptionLabel.AddThemeConstantOverride("line_separation", -4);
    }

    private void FitTitle()
    {
        var font = NameLabel.GetThemeFont("font");
        var width = NameLabel.Size.X;
        if (width <= 0) return;
        var size = 24;
        while (size > 14 && font.GetStringSize(NameLabel.Text, fontSize: size).X > width) size--;
        var wrap = font.GetStringSize(NameLabel.Text, fontSize: size).X > width;
        NameLabel.AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        if (wrap)
        {
            while (size > 9 && font.GetMultilineStringSize(NameLabel.Text, width: width, fontSize: size,
                       brkFlags: TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive).Y > 34)
                size--;
        }
        NameLabel.AddThemeFontSizeOverride("font_size", size);
    }

    public override Control _MakeCustomTooltip(string forText)
    {
        if (copy == null) return null;
        return openTooltip = copy.Tooltip(GetViewport());
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            EmitSignal(SignalName.CardClicked, Card);
    }
}
