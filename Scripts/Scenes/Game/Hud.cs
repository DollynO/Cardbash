using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Cards;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;

public partial class Hud : CanvasLayer
{
    private const int DebugConsoleLayer = 100;
    private const uint FpsToggleUnicode = 35;
    private const double FpsRefreshInterval = 0.25;
    private const double KillFeedEntryLifetime = 8.0;
    private const int KillFeedMaxEntries = 6;
    private const float DarknessStacksForFullEffect = 10f;

    [Export] private Container _drawUiContainer;
    [Export] private Label _waitLabel;
    [Export] private HBoxContainer _cardBox;
    [Export] private ColorRect _darknessEffect;
    [Export] private Label _roundLabel;
    [Export] private ButtonPrefab _lockButton;
    [Export] private ButtonPrefab _rerollButton;
    [Export] private HBoxContainer _itemContainer;
    [Export] private HealthBar _healthBar;
    [Export] private GameManager _gameManager;
    
    [Export] private VBoxContainer _pointsContainer;
    Dictionary<int, PointOverview> pointOverviews = new();
    [Export] private PackedScene pointOverviewTemplate;
    
    private PackedScene _cardDrawTemplate;
    private List<CardDrawTemplate> cardTemplates = new();
    private ItemManagerComponent _displayedItemManager;
    private bool refreshItemsQueued;
    private bool refreshMilestonesQueued;
    private HBoxContainer milestoneRow;
    private HBoxContainer rewardRow;
    private HBoxContainer rewardSlots;
    private float _displayedDarkness = float.NaN;
    private Label _fpsLabel;
    private double _fpsRefreshTimer;
    private VBoxContainer _killFeedContainer;
    private readonly List<KillFeedEntry> _killFeedEntries = new();
    private PanelContainer _damageHistoryPanel;
    private RichTextLabel _damageHistoryLabel;
    internal string VisibleDeathRecap => _damageHistoryPanel?.Visible == true ? _damageHistoryLabel.GetParsedText() : null;
    private double _damageHistoryHideAt;
    private ComboPreview _comboPreview;
    private Label _arenaCountdown;
    private readonly Dictionary<ComboCue, AudioStreamPlayer> _comboSounds = new();
#if TOOLS
    internal int ComboConfirmationCount { get; private set; }
    internal string LastComboConfirmation { get; private set; }
#endif



    private Card _selectedCard;
    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {
        _clear_card_box();
        _cardDrawTemplate = ResourceLoader.Load("res://Scenes/CardDrawTemplate.tscn") as PackedScene;
        _healthBar.AllowGreater = true;
        var rerollLabel = _rerollButton.GetNode<Label>("Label");
        rerollLabel.AddThemeFontOverride("font", ThemeDB.FallbackFont);
        rerollLabel.AddThemeFontSizeOverride("font_size", 22);
        rerollLabel.AddThemeConstantOverride("line_spacing", -3);
        _gameManager.CardSystem.UpdateHandCardsEventHandler += update_hand_cards;
        _gameManager.MatchEvents.ScoreChangedEventHandler += score_changed;

        _gameManager.MatchEvents.RoundStartEventHandler += on_round_start;
        SetProcessInput(true);
        AddKillFeed();
        AddDamageHistoryPanel();
        AddFpsLabel();
        AddDebugConsole();
        _comboPreview = new ComboPreview();
        AddChild(_comboPreview);
        var playerBar = GetNode<Control>("PlayerUi/HBoxContainer");
        AddChild(new TeammateIndicators(_gameManager, playerBar) { Name = "TeammateIndicators", ZIndex = 20 });

        _arenaCountdown = new Label
        {
            Name = "ArenaCountdown",
            AnchorRight = 1f,
            OffsetTop = 64f,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        _arenaCountdown.AddThemeFontSizeOverride("font_size", 24);
        _arenaCountdown.AddThemeColorOverride("font_color", new Color("ffda9d"));
        _arenaCountdown.AddThemeColorOverride("font_outline_color", new Color("201820"));
        _arenaCountdown.AddThemeConstantOverride("outline_size", 6);
        AddChild(_arenaCountdown);

        rewardWaiting = new Label
        {
            Name = "RewardPendingCount",
            Visible = false,
            AnchorRight = 1f,
            AnchorTop = 0.76f,
            AnchorBottom = 0.76f,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        rewardWaiting.AddThemeFontSizeOverride("font_size", 24);
        rewardWaiting.AddThemeColorOverride("font_outline_color", new Color("201820"));
        rewardWaiting.AddThemeConstantOverride("outline_size", 6);
        AddChild(rewardWaiting);

        rewardRow = new HBoxContainer { Name = "RoundRewards", Visible = false };
        rewardRow.AddThemeConstantOverride("separation", 8);
        rewardRow.AddChild(new Label { Text = "Round rewards" });
        rewardSlots = new HBoxContainer { Name = "Slots" };
        rewardRow.AddChild(rewardSlots);
        var itemScroll = _itemContainer.GetParent();
        var inventory = itemScroll.GetParent();
        inventory.AddChild(rewardRow);
        inventory.MoveChild(rewardRow, itemScroll.GetIndex());
    }

    public override void _PhysicsProcess(double delta)
    {
        _comboPreview.UpdatePreview(_gameManager, _gameManager.GetPlayerCharacter(Multiplayer.GetUniqueId()));
    }

    internal void PlayComboConfirmation(int value)
    {
        var cue = (ComboCue)value;
        if (!_comboSounds.TryGetValue(cue, out var player))
        {
            player = new AudioStreamPlayer { Stream = ComboAudio.Create(cue), VolumeDb = -12f };
            _comboSounds.Add(cue, player);
            AddChild(player);
        }

        player.Play();
#if TOOLS
        ComboConfirmationCount++;
        LastComboConfirmation = cue.ToString();
#endif
    }

    public override void _ExitTree()
    {
        BindItems(null);
        _gameManager.CardSystem.UpdateHandCardsEventHandler -= update_hand_cards;
        _gameManager.MatchEvents.ScoreChangedEventHandler -= score_changed;
        _gameManager.MatchEvents.RoundStartEventHandler -= on_round_start;
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } keyEvent)
        {
            return;
        }

        if (!IsFpsToggleKey(keyEvent))
        {
            return;
        }

        _fpsLabel.Visible = !_fpsLabel.Visible;
        GetViewport().SetInputAsHandled();
    }

    private void AddFpsLabel()
    {
        _fpsLabel = new Label
        {
            Name = "FpsLabel",
            Text = "FPS: 0",
            Visible = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = 4096,
            AnchorLeft = 0.5f,
            AnchorTop = 0f,
            AnchorRight = 0.5f,
            AnchorBottom = 0f,
            OffsetLeft = -80f,
            OffsetTop = 34f,
            OffsetRight = 80f,
            OffsetBottom = 60f,
        };
        _fpsLabel.AddThemeFontSizeOverride("font_size", 18);
        _fpsLabel.AddThemeColorOverride("font_color", Colors.White);
        _fpsLabel.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
        _fpsLabel.AddThemeConstantOverride("outline_size", 4);
        AddChild(_fpsLabel);
    }

    private static bool IsFpsToggleKey(InputEventKey keyEvent)
    {
        return keyEvent.Unicode == FpsToggleUnicode
               || keyEvent.Keycode == (Key)FpsToggleUnicode
               || keyEvent.PhysicalKeycode == (Key)FpsToggleUnicode;
    }

    private void AddDebugConsole()
    {
        var layer = new CanvasLayer
        {
            Name = "DebugConsoleLayer",
            Layer = DebugConsoleLayer,
        };
        AddChild(layer);
        layer.AddChild(new DebugConsoleWindow { Name = nameof(DebugConsoleWindow) });
    }

    private void AddKillFeed()
    {
        if (_killFeedContainer != null)
        {
            return;
        }

        milestoneRow = new HBoxContainer
        {
            Name = "StatMilestones", AnchorLeft = 1, AnchorRight = 1,
            OffsetLeft = -380, OffsetRight = -16, OffsetTop = 364, OffsetBottom = 404,
            Alignment = BoxContainer.AlignmentMode.End, MouseFilter = Control.MouseFilterEnum.Ignore
        };
        AddChild(milestoneRow);
        var panel = new PanelContainer
        {
            Name = "KillFeed",
            AnchorLeft = 1f,
            AnchorTop = 0f,
            AnchorRight = 1f,
            AnchorBottom = 0f,
            OffsetLeft = -380f,
            OffsetTop = 56f,
            OffsetRight = -16f,
            OffsetBottom = 356f,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = 32,
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.025f, 0.035f, 0.25f),
            BorderColor = new Color(1f, 1f, 1f, 0.08f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
        });
        AddChild(panel);

        var margin = new MarginContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        margin.AddThemeConstantOverride("margin_left", 8);
        margin.AddThemeConstantOverride("margin_top", 8);
        margin.AddThemeConstantOverride("margin_right", 8);
        margin.AddThemeConstantOverride("margin_bottom", 8);
        panel.AddChild(margin);

        _killFeedContainer = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _killFeedContainer.AddThemeConstantOverride("separation", 6);
        margin.AddChild(_killFeedContainer);
    }

    private void AddDamageHistoryPanel()
    {
        if (_damageHistoryPanel != null)
        {
            return;
        }

        _damageHistoryPanel = new PanelContainer
        {
            Name = "DamageHistory",
            Visible = false,
            AnchorLeft = 0.5f,
            AnchorTop = 0f,
            AnchorRight = 0.5f,
            AnchorBottom = 0f,
            OffsetLeft = -330f,
            OffsetTop = 96f,
            OffsetRight = 330f,
            OffsetBottom = 180f,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = 36,
        };
        _damageHistoryPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.025f, 0.035f, 0.78f),
            BorderColor = new Color(1f, 1f, 1f, 0.14f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
        });
        AddChild(_damageHistoryPanel);

        var margin = new MarginContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        margin.AddThemeConstantOverride("margin_left", 10);
        margin.AddThemeConstantOverride("margin_top", 8);
        margin.AddThemeConstantOverride("margin_right", 10);
        margin.AddThemeConstantOverride("margin_bottom", 8);
        _damageHistoryPanel.AddChild(margin);

        var textStack = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        textStack.AddThemeConstantOverride("separation", 3);
        margin.AddChild(textStack);

        var title = new Label
        {
            Text = "Death recap · last 2 s",
            ClipText = true,
        };
        title.AddThemeFontSizeOverride("font_size", 22);
        title.AddThemeColorOverride("font_color", Colors.White);
        title.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
        title.AddThemeConstantOverride("outline_size", 3);
        textStack.AddChild(title);

        _damageHistoryLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _damageHistoryLabel.AddThemeFontSizeOverride("normal_font_size", 23);
        textStack.AddChild(_damageHistoryLabel);
    }
    
    private void on_round_start(object sender, MatchEventArgs args)
    {
        updatePointsTable();
    }
    
    private void score_changed(object sender, ScoreEventArgs args)
    {
        updatePointsTable();
        UpdateRerollButtonText();
    }

    private void updatePointsTable()
    {
        var scores = _gameManager.ScoreSystem.TeamScores;
        var index = 0;
        var rank = 0;
        int? previous = null;
        foreach (var team in _gameManager.TeamSystem.Teams.Values.Select(t => t.TeamId)
                     .OrderByDescending(id => scores.GetValueOrDefault(id)).ThenBy(id => id))
        {
            var score = scores.GetValueOrDefault(team);
            if (previous != score) rank++;
            previous = score;
            if (!pointOverviews.TryGetValue(team, out var row))
            {
                pointOverviews[team] = row = pointOverviewTemplate.Instantiate<PointOverview>();
                _pointsContainer.AddChild(row);
            }
            row.Update(rank, team, score);
            _pointsContainer.MoveChild(row, index++);
        }
    }
    
    private void update_hand_cards(object sender, DrawCardEventArgs args)
    {
        if (_gameManager.Settings.EscalatingDraft) _roundLabel.Text = _gameManager.CardSystem.Progress;
        _clear_card_box();
        cardTemplates.Clear();
        ShowDrawUi(true);
        if (args.cards.Count == 0)
        {
            _cardBox.Visible = false;
            _lockButton.Disabled = true;
            _rerollButton.Disabled = true;
            ShowWaitLabel(true);
        }
        _selectedCard = null;
        var player = _gameManager.GetPlayers().FirstOrDefault(p => p.PlayerId == Multiplayer.GetUniqueId());

        foreach (var kvp in args.cards)
        {
            if (_cardDrawTemplate.Instantiate() is not CardDrawTemplate cardTemplate)
            {
                continue;
            }

            var card = player?.Deck.Cards.Keys.FirstOrDefault(c => c.EffectGUID == kvp.guid)
                ?? GlobalCardManager.Instance.ItemCards.GetValueOrDefault(kvp.guid);

            if (card == null)
            {
                continue;
            }
            
            cardTemplate.Name = card.EffectGUID;
            cardTemplate.SetCard(card, player);
            cardTemplate.SetLockState(kvp.locked);
            cardTemplate.CardClicked += on_card_clicked;
            cardTemplate.LockCardClicked += on_lock_clicked;
            cardTemplate.UnLockCardClicked += on_unlock_clicked;
            cardTemplates.Add(cardTemplate);
            _cardBox.AddChild(cardTemplate);
        }
    }

    // Called every frame. 'delta' is the elapsed time since the previous frame.
    public override void _Process(double delta)
    {
        UpdateKillFeed();
        UpdateArenaCountdown();
        if (refreshItemsQueued) RefreshItems();
        if (refreshMilestonesQueued) RefreshMilestones();
        UpdateDamageHistory();

        if (_fpsLabel == null || !_fpsLabel.Visible)
        {
            return;
        }

        _fpsRefreshTimer += delta;
        if (_fpsRefreshTimer >= FpsRefreshInterval)
        {
            _fpsRefreshTimer = 0;
            _fpsLabel.Text = $"FPS: {(int)Math.Round(Engine.GetFramesPerSecond())}";
        }
    }

    public void ShowKillFeedEntry(string killerName, string victimName)
    {
        AddFeedEntry(CreateKillFeedEntryNode(killerName, victimName));
    }

    internal void ShowLocalDamageHistory(string damagePreview)
    {
        if (_damageHistoryPanel == null)
        {
            AddDamageHistoryPanel();
        }

        var rows = damagePreview.Split('\n').Select(CardPresentation.Escape).ToArray();
        rows[0] = $"[color=#f4ce80]{rows[0]}[/color]";
        _damageHistoryLabel.Text = string.Join("\n", rows);
        _damageHistoryPanel.Visible = true;
        _damageHistoryHideAt = Godot.Time.GetTicksMsec() / 1000.0 + KillFeedEntryLifetime;
    }

    private void UpdateArenaCountdown()
    {
        var arena = _gameManager.Arena;
        _arenaCountdown.Visible = _gameManager.Phase == MatchPhase.Combat && arena.IsRunning;
        if (!_arenaCountdown.Visible) return;

        var seconds = arena.SecondsUntilShrink;
        _arenaCountdown.Text = arena.IsShrinking
            ? arena.CurrentRadius > arena.FinalRadius ? "Arena shrinking" : "Arena at final size"
            : $"Arena shrinks in {seconds / 60}:{seconds % 60:00}";
    }

    private Label arenaRuleLabel;

    internal void ShowArenaRule(Card card)
    {
        if (card == null)
        {
            arenaRuleLabel?.Hide();
            return;
        }
        if (arenaRuleLabel == null)
        {
            arenaRuleLabel = new Label
            {
                Name = "ArenaRule",
                AnchorRight = 1f,
                OffsetTop = 35f,
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            arenaRuleLabel.AddThemeColorOverride("font_color", new Color("ffda9d"));
            arenaRuleLabel.AddThemeColorOverride("font_outline_color", new Color("201820"));
            arenaRuleLabel.AddThemeConstantOverride("outline_size", 6);
            AddChild(arenaRuleLabel);
        }
        arenaRuleLabel.Text = $"Arena rule · {card.DisplayName} · {card.Description}";
        arenaRuleLabel.Show();
    }

    private CenterContainer rewardOffer;
    private Label rewardWaiting;

    internal void ShowRewardNotice(string message) => AddFeedEntry(new Label { Text = message });

    internal void ShowRewardPendingCount(int count)
    {
        rewardWaiting.Text = count == 1 ? "1 player still needs to choose" : $"{count} players still need to choose";
        rewardWaiting.Visible = _gameManager.Phase == MatchPhase.Rewards && count > 0;
    }

    internal void ShowRewardOffer(string heading, string[] labels, bool[] enabled, Action<int> submit)
    {
        CloseRewardOffer();
        rewardOffer = new CenterContainer
        {
            Name = "RoundRewardOffer",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = 10,
        };
        var panel = new PanelContainer { Name = "RewardPanel" };
        var content = new VBoxContainer();
        content.AddChild(new Label { Text = heading, HorizontalAlignment = HorizontalAlignment.Center });
        var actions = new VBoxContainer();
        void AddChoice(string label, int choice)
        {
            var button = new Button { Text = label, Disabled = !enabled[choice], AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(560, 0) };
            button.Pressed += () =>
            {
                foreach (Button action in actions.GetChildren()) action.Disabled = true;
                submit(choice);
            };
            actions.AddChild(button);
        }

        for (var i = 0; i < labels.Length; i++) AddChoice(labels[i], i);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(600, Math.Min(500, labels.Length * 72)) };
        scroll.AddChild(actions);
        content.AddChild(scroll);
        panel.AddChild(content);
        rewardOffer.AddChild(panel);
        AddChild(rewardOffer);
        rewardOffer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    internal void CloseRewardOffer()
    {
        if (rewardOffer == null) return;
        RemoveChild(rewardOffer);
        rewardOffer.QueueFree();
        rewardOffer = null;
    }

    public void ShowDraftFailure(string cardName)
    {
        AddFeedEntry(new Label { Text = $"Could not apply {cardName}. Your pick was skipped." });
    }

    private void AddFeedEntry(Control entryNode)
    {
        if (_killFeedContainer == null)
        {
            AddKillFeed();
        }

        _killFeedContainer.AddChild(entryNode);
        _killFeedContainer.MoveChild(entryNode, 0);
        _killFeedEntries.Insert(0, new KillFeedEntry(entryNode, Godot.Time.GetTicksMsec() / 1000.0));

        while (_killFeedEntries.Count > KillFeedMaxEntries)
        {
            RemoveKillFeedEntry(_killFeedEntries[^1]);
        }
    }

    private static Control CreateKillFeedEntryNode(string killerName, string victimName)
    {
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, 38),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.025f, 0.035f, 0.72f),
            BorderColor = new Color(1f, 1f, 1f, 0.14f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
        });

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 8);
        margin.AddThemeConstantOverride("margin_top", 6);
        margin.AddThemeConstantOverride("margin_right", 8);
        margin.AddThemeConstantOverride("margin_bottom", 6);
        panel.AddChild(margin);

        var textStack = new VBoxContainer();
        textStack.AddThemeConstantOverride("separation", 2);
        margin.AddChild(textStack);

        var killLine = new Label
        {
            Text = $"{SafeName(killerName)} killed {SafeName(victimName)}",
            ClipText = true,
        };
        killLine.AddThemeFontSizeOverride("font_size", 16);
        killLine.AddThemeColorOverride("font_color", Colors.White);
        killLine.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.85f));
        killLine.AddThemeConstantOverride("outline_size", 3);
        textStack.AddChild(killLine);

        return panel;
    }

    private void UpdateKillFeed()
    {
        if (_killFeedEntries.Count == 0)
        {
            return;
        }

        var now = Godot.Time.GetTicksMsec() / 1000.0;
        for (var i = _killFeedEntries.Count - 1; i >= 0; i--)
        {
            if (now - _killFeedEntries[i].CreatedAt < KillFeedEntryLifetime)
            {
                continue;
            }

            RemoveKillFeedEntry(_killFeedEntries[i]);
        }
    }

    private void RemoveKillFeedEntry(KillFeedEntry entry)
    {
        _killFeedEntries.Remove(entry);
        entry.Node.QueueFree();
    }

    private void UpdateDamageHistory()
    {
        if (_damageHistoryPanel == null || !_damageHistoryPanel.Visible)
        {
            return;
        }

        if (Godot.Time.GetTicksMsec() / 1000.0 >= _damageHistoryHideAt)
        {
            _damageHistoryPanel.Visible = false;
        }
    }

    private static string SafeName(string name)
    {
        return string.IsNullOrWhiteSpace(name) ? "Unknown" : name;
    }

    public void ShowMatchPhase(MatchPhase phase, int round, int[] winners)
    {
        ShowDrawUi(false);
        if (phase != MatchPhase.Combat) _arenaCountdown.Hide();
        if (phase == MatchPhase.Rewards)
        {
            _clear_card_box();
            cardTemplates.Clear();
        }
        else
        {
            CloseRewardOffer();
        }
        rewardWaiting.Hide();
        if (phase != MatchPhase.Combat) _comboPreview?.UpdatePreview(_gameManager, null);
        _roundLabel.Text = $"Round {round}";
        if (phase != MatchPhase.Results) return;

        var teamNames = string.Join(", ", winners.Select(id => ((ColorPlateName)id).ToString()));
        _roundLabel.Text = $"Match over · Winner: {teamNames}";
        ProcessMode = ProcessModeEnum.Always;
    }

    public void ShowDrawUi(bool visible)
    {
        _drawUiContainer.Visible = visible;
        if (visible)
        {
            _lockButton.Disabled = false;
            UpdateRerollButtonText();
            _cardBox.Visible = true;
            ShowWaitLabel(false);
            _selectedCard = null;
        }
    }

    public void ShowWaitLabel(bool visible)
    {
        _waitLabel.Visible = visible;
    }

    public void UpdatePlayerHud(PlayerCharacter player)
    {
        BindItems(player?.ItemManagerComponent);
        if (player == null) return;

        UpdateDarknessEffect(player.StatBlock.GetStat(StatType.Darkness));
        _healthBar.SetHealth(player.HealthComponent.CurrentHealth, player.HealthComponent.MaxHealth);
    }

    private void UpdateDarknessEffect(float darknessStacks)
    {
        if (_displayedDarkness == darknessStacks) return;
        _displayedDarkness = darknessStacks;
        if (_darknessEffect?.Material is not ShaderMaterial shaderMaterial)
        {
            return;
        }

        var fillAmount = Mathf.Clamp(darknessStacks / DarknessStacksForFullEffect, 0f, 1f);
        shaderMaterial.SetShaderParameter("fill_amount", fillAmount);
    }

    private void UpdateRerollButtonText(PlayerCharacter player = null)
    {
        if (_rerollButton == null || _gameManager == null)
        {
            return;
        }

        player ??= _gameManager.GetPlayerCharacter(Multiplayer.GetUniqueId());
        var free = _gameManager.CardSystem.HasFreeReroll;
        var cost = free ? 0 : _gameManager.Settings.CardRerollCosts;
        var score = _gameManager.ScoreSystem.GetTeamScore(player);
        var affordable = score >= cost;
        var balance = affordable ? $"Team score {score} → {score - cost}" : $"Team score {score} / {cost}";
        var price = free ? "Winner reroll · free" : cost == 0 ? "Reroll · free" : $"Reroll · {cost} points";
        _rerollButton.SetText($"{price}\n{balance}");
        _rerollButton.TooltipText = affordable ? $"Reroll the hand for {cost} team points." : $"Need {cost - score} more team points.";
        _rerollButton.Disabled = player == null || _lockButton.Disabled || !affordable;
    }

    private void _clear_card_box()
    {
        foreach (var child in _cardBox.GetChildren())
        {
            child.QueueFree();
        }
    }
    
    private void on_lock_clicked(Card card)
    {
        var player = _gameManager.GetPlayers().FirstOrDefault(p => p.PlayerId == Multiplayer.GetUniqueId());
        if (player == null) return;
        
        _gameManager.CardSystem.LockCard(player, card);
    }

    private void on_unlock_clicked(Card card)
    {
        var player = _gameManager.GetPlayers().FirstOrDefault(p => p.PlayerId == Multiplayer.GetUniqueId());
        _gameManager.CardSystem.UnlockCard(player, card);
    }

    private void _on_card_lock_pressed()
    {
        if (_selectedCard == null)
        {
            return;
        }

        var id = _selectedCard.EffectGUID;
        if (!ItemManagerComponent.Targeted(id))
        {
            CommitCard(id, "");
            return;
        }
        var player = _gameManager.GetPlayerCharacter(Multiplayer.GetUniqueId());
        var menu = new PopupMenu();
        AddChild(menu);
        var choices = player.ItemManagerComponent.Choices(id, player.AbilityComponent.GetNetAbilities().Select(a => a.GUID)).ToArray();
        foreach (var guid in choices)
            menu.AddItem(GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, guid).DisplayName);
        menu.IndexPressed += index => CommitCard(id, choices[index]);
        menu.PopupHide += menu.QueueFree;
        menu.PopupCentered();
    }

    private void CommitCard(string id, string target)
    {
        _cardBox.Visible = false;
        _waitLabel.Visible = true;
        _lockButton.Disabled = true;
        _rerollButton.Disabled = true;
        _gameManager.CardSystem.SubmitPick(id, target);
    }

    private void _on_card_reroll_pressed()
    {
        var player = _gameManager.GetPlayers().FirstOrDefault(p => p.PlayerId == Multiplayer.GetUniqueId());
        if (player == null)
        {
            return;
        }

        _selectedCard = null;
        _gameManager.CardSystem.RerollHand(player);
    }

    private void on_card_clicked(Card card)
    {
        if (card == null)
        {
            return;
        }

        _selectedCard = card;
        cardTemplates.ForEach(ct => ct.NotifyCardSelected(card.EffectGUID));
    }

    private void BindItems(ItemManagerComponent items)
    {
        if (_displayedItemManager == items) return;
        if (_displayedItemManager != null)
        {
            if (_displayedItemManager.Parent is PlayerCharacter oldPlayer)
                oldPlayer.StatBlock.StatChanged -= OnBuildChanged;
            _displayedItemManager.ItemAdded -= OnItemsChanged;
            _displayedItemManager.ItemRemoved -= OnItemsChanged;
            _displayedItemManager.ItemEnabled -= OnItemsChanged;
            _displayedItemManager.ItemDisabled -= OnItemsChanged;
        }
        _displayedItemManager = items;
        if (items != null)
        {
            if (items.Parent is PlayerCharacter player) player.StatBlock.StatChanged += OnBuildChanged;
            items.ItemAdded += OnItemsChanged;
            items.ItemRemoved += OnItemsChanged;
            items.ItemEnabled += OnItemsChanged;
            items.ItemDisabled += OnItemsChanged;
        }
        RefreshItems();
    }

    private void OnBuildChanged(StatType stat, float value) => refreshMilestonesQueued = true;

    private void RefreshMilestones()
    {
        refreshMilestonesQueued = false;
        foreach (var old in milestoneRow.GetChildren())
        {
            milestoneRow.RemoveChild(old);
            old.QueueFree();
        }
        if (_displayedItemManager?.Parent is not PlayerCharacter player) return;
        foreach (var group in Milestone.Active(player))
        {
            var (title, icon) = group.Key switch
            {
                StatType.Life => ("Maximum Life", "Items/life_armour"),
                StatType.Armor => ("Armor", "Items/ArmorItem"),
                StatType.EnergyShield => ("Energy Shield", "Items/EnergyCore"),
                StatType.MovementSpeed => ("Movement speed", "Items/SwiftBoots"),
                StatType.CritChance => ("Critical chance", "Items/CritDagger"),
                StatType.GlobalAilmentChance => ("Ailment chance", "Items/shaman_puppet"),
                StatType.Healing => ("Healing", "SkillIcons/Holy/18_Treatment"),
                _ => ("Global damage", "StatOverview/crit")
            };
            var current = Milestone.Format(group.Key, player.StatBlock.BuildStat(group.Key));
            var slot = new TextureRect
            {
                Name = group.Key.ToString(), CustomMinimumSize = new Vector2(40, 40),
                Texture = IconLoader.Instance.LoadImage($"res://Sprites/{icon}.png"),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TooltipText = $"{title} · {current}\n" + string.Join("\n", group.Select(m => m.Effect))
            };
            milestoneRow.AddChild(slot);
            InventoryItemSlot.AddBadge(slot, group.Count());
        }
    }

    private void OnItemsChanged(object sender, ItemEventArgs args) => refreshItemsQueued = true;

    private void RefreshItems()
    {
        refreshItemsQueued = false;
        refreshMilestonesQueued = true;
        foreach (var row in new[] { _itemContainer, rewardSlots })
        {
            foreach (var child in row.GetChildren())
            {
                row.RemoveChild(child);
                child.QueueFree();
            }
        }

        rewardRow.Hide();
        if (_displayedItemManager == null) return;
        foreach (var icon in InventoryItemSlot.Grouped(_displayedItemManager))
        {
            if (icon is RewardSlot slot)
            {
                slot.CustomMinimumSize = new Vector2(32, 32);
                slot.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
                slot.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
                rewardSlots.AddChild(slot);
                rewardRow.Show();
            }
            else
            {
                _itemContainer.AddChild(icon);
            }
        }
    }

    private readonly record struct KillFeedEntry(Control Node, double CreatedAt);
}
