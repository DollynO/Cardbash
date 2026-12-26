using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CardBase.Scripts.Cards;
using CardBase.Scripts.GameSettings;
using Godot;

namespace CardBase.Scripts.SceneScripts;

public partial class DeckBuilder : Control
{
    [Export] private TextureButton _saveButton;
    [Export] private TextureButton _deleteButton;

    [Export] private GridContainer _abilityCardContainer;
    [Export] private GridContainer _itemCardContainer;
    [Export] private ItemList _deckList;
    [Export] private Panel _selectedDeckPanel;
    [Export] private VBoxContainer _selectedDeckCardsContainer;
    [Export] private LineEdit _selectedDeckName;
    [Export] private TextureRect _selectedDeckIcon;
    [Export] private HBoxContainer CardSelectionIndicator;
    private readonly Label deckCount = new();
    [Export] private ConfirmationDialog _unsavedDialog;
    private string _selectedDeckGuid;
    private bool _selectedDeckHasChanges = false;

    private int _selectedDeckIconNumber = 0;
    private Godot.Collections.Dictionary<Card, Counter> _cards = new();

    private PackedScene _cardTemplate;


    // Called when the node enters the scene tree for the first time.
    public override void _Ready()
    {

        GlobalCardManager.Instance.LoadLocalDecks();
        _deleteButton.Disabled = true;

        _cardTemplate = ResourceLoader.Load("res://Prefabs/Cards/CardTemplate.tscn") as PackedScene;

        _selectedDeckName.TextChanged += _ => _selectedDeckHasChanges = true;
        _deckList.ItemSelected += id => _on_deck_selected((Deck)_deckList.GetItemMetadata((int)id));

        foreach (var card in GlobalCardManager.Instance.AbilityCards.Values.OrderBy(c => c.DisplayName))
            AddTemplate(_abilityCardContainer, card);
        foreach (var card in GlobalCardManager.Instance.ItemCards.Values.OrderBy(c => c.DisplayName))
            AddTemplate(_itemCardContainer, card);
        BuildBrowser(_abilityCardContainer, GameplayConfigKind.Ability);
        BuildBrowser(_itemCardContainer, GameplayConfigKind.Item);
        CardSelectionIndicator.AddChild(deckCount);
        _deckList.Clear();
        reset_selected_deck();
        load_deck_list();
        if (_deckList.ItemCount > 0)
        {
            _deckList.Select(0);
            _on_deck_selected((Deck)_deckList.GetItemMetadata(0));
        }
    }

    private void AddTemplate(GridContainer grid, Card card)
    {
        var template = _cardTemplate.Instantiate<CardTemplate>();
        template.Name = card.EffectGUID;
        template.Card = card;
        template.CardClicked += on_card_clicked;
        grid.AddChild(template);
    }

    private void load_deck_list()
    {
        foreach (var deck in GlobalCardManager.Instance.Decks)
        {
            add_deck_to_list(deck);
        }
    }

    private async void _on_back_pressed()
    {
        await check_deck_changes();

        GlobalCardManager.Instance.SaveDecks();
        var sceneManager = GetNode<SceneManager>("..");
        sceneManager?.LoadMenuScene();
    }

    private void _on_new_deck_pressed()
    {
        var deck = new Deck();
        deck.DisplayName = "New Deck";
        deck.GUID = Guid.NewGuid().ToString();
        deck.SetIcon((int)DeckIconNumber.Red);
        GlobalCardManager.Instance.Decks.Add(deck);
        add_deck_to_list(deck);
        _on_deck_selected(deck);
    }

    private void add_deck_to_list(Deck deck)
    {
        var index = _deckList.AddItem(deck.DisplayName, deck.Icon);
        _deckList.SetItemMetadata(index, deck);
        _deckList.Select(index);
    }

    private TaskCompletionSource<bool> _tcs;
    private Task<bool> AskDiscardChangesAsync()
    {
        _tcs = new TaskCompletionSource<bool>();

        void OnConfirmed()
        {
            Cleanup();
            _tcs.TrySetResult(true);
        }

        void OnCanceled()
        {
            Cleanup();
            _tcs.TrySetResult(false);
        }

        void Cleanup()
        {
            _unsavedDialog.Confirmed -= OnConfirmed;
            _unsavedDialog.Canceled -= OnCanceled;
        }


        _unsavedDialog.Confirmed += OnConfirmed;
        _unsavedDialog.Canceled += OnCanceled;
        _unsavedDialog.PopupCentered();

        return _tcs.Task;
    }

    private async Task check_deck_changes()
    {
        if (_selectedDeckHasChanges)
        {
            // show dialog
            var shouldSave = await AskDiscardChangesAsync();
            if (shouldSave)
            {
                _on_save_deck_pressed();
            }
            else
            {
                reset_selected_deck();
            }
        }
    }

    private async void _on_deck_selected(Deck deck)
    {
        await check_deck_changes();

        if (deck != null)
        {
            reset_selected_deck();
            _deleteButton.Disabled = false;
            _saveButton.Disabled = false;
            _selectedDeckName.Editable = true;
            _selectedDeckIconNumber = deck.IconNumber;
            _selectedDeckGuid = deck.GUID;
            _selectedDeckName.Text = deck.DisplayName;
            _selectedDeckIcon.Texture = deck.Icon ?? IconLoader.Instance.LoadImage("res://Sprites/Cards/CardTypeIcon/AbilityTypeIcon.png");

            _cards.Clear();
            foreach (var kvp in deck.Cards)
            {
                _cards.Add(kvp.Key, new Counter(kvp.Value.Count));
            }

            display_selected_deck_cards(_cards);

        }
    }

    private void reset_selected_deck()
    {
        _selectedDeckName.Text = string.Empty;
        _selectedDeckIcon.Texture = null;
        _selectedDeckGuid = string.Empty;

        foreach (var child in _selectedDeckCardsContainer.GetChildren())
        {
            _selectedDeckCardsContainer.RemoveChild(child);
            child.QueueFree();
        }

        _deleteButton.Disabled = _saveButton.Disabled = true;
        _selectedDeckName.Editable = false;
        deckCount.Text = "Create a deck to add cards";
        _selectedDeckHasChanges = false;
    }

    private void display_selected_deck_cards(Godot.Collections.Dictionary<Card, Counter> cards)
    {
        foreach (var child in _selectedDeckCardsContainer.GetChildren())
        {
            _selectedDeckCardsContainer.RemoveChild(child);
            child.QueueFree();
        }

        foreach (var entry in cards)
        {
            var card = entry.Key;
            var count = entry.Value.Count;
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            row.AddChild(new TextureRect
            {
                Texture = card.IconPath == null ? null : IconLoader.Instance.LoadImage(card.IconPath),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(44, 44)
            });
            row.AddChild(new Label
            {
                Text = card.DisplayName, SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
            });
            var remove = new Button { Text = "−", CustomMinimumSize = new Vector2(42, 0), TooltipText = $"Remove {card.DisplayName}" };
            var add = new Button { Text = "+", CustomMinimumSize = new Vector2(42, 0), Disabled = count >= 4,
                TooltipText = count >= 4 ? "Maximum of 4 copies" : $"Add {card.DisplayName}" };
            remove.Pressed += () => on_card_removed(card);
            add.Pressed += () => on_card_clicked(card);
            row.AddChild(remove);
            row.AddChild(new Label { Text = count.ToString(), HorizontalAlignment = HorizontalAlignment.Center,
                CustomMinimumSize = new Vector2(24, 0) });
            row.AddChild(add);
            _selectedDeckCardsContainer.AddChild(row);
        }

        int total = cards.Values.Sum(counter => counter.Count);
        deckCount.Text = total < 8 ? $"{total} cards   ·   Add {8 - total} more to play" : $"{total} cards   ·   {cards.Count} unique";
        deckCount.Modulate = total < 8 ? new Color("#ffcf82") : new Color("#9fe0bb");
    }

    // -- button clicks
    private void on_card_clicked(Card card)
    {
        if (string.IsNullOrEmpty(_selectedDeckGuid))
        {
            return;
        }

        if (_cards.TryGetValue(card, out var counter))
        {
            if (counter.Count >= 4) return;
            counter.Count++;
        }
        else
        {
            _cards.Add(card, new Counter());
        }

        _selectedDeckHasChanges = true;

        display_selected_deck_cards(_cards);
    }

    private void on_card_removed(Card card)
    {
        if (string.IsNullOrEmpty(_selectedDeckGuid))
        {
            return;
        }

        if (_cards.TryGetValue(card, out var counter))
        {
            counter.Count--;
            if (counter.Count <= 0)
            {
                _cards.Remove(card);
            }
        }

        _selectedDeckHasChanges = true;

        display_selected_deck_cards(_cards);
    }

    private void _on_delete_deck_pressed()
    {
        var selectedDeckId = get_deck_index(_selectedDeckGuid);
        if (selectedDeckId < 0)
        {
            return;
        }

        var selectedDeck = GlobalCardManager.Instance.Decks.FirstOrDefault(d => d.GUID == _selectedDeckGuid);
        if (selectedDeck != null)
        {
            GlobalCardManager.Instance.Decks.Remove(selectedDeck);
            reset_selected_deck();
            _deckList.RemoveItem(selectedDeckId);
        }
    }

    private void _on_save_deck_pressed()
    {
        var selectedDeckId = get_deck_index(_selectedDeckGuid);
        if (selectedDeckId < 0)
        {
            return;
        }

        var selectedDeck = GlobalCardManager.Instance.Decks.FirstOrDefault(d => d.GUID == _selectedDeckGuid);
        if (selectedDeck != null)
        {
            selectedDeck.DisplayName = _selectedDeckName.Text;
            selectedDeck.SetIcon(_selectedDeckIconNumber);
            selectedDeck.Cards.Clear();
            foreach (var card in _cards)
            {
                selectedDeck.Cards.Add(card.Key, new Counter(card.Value.Count));
            }

            _deckList.SetItemText(selectedDeckId, selectedDeck.DisplayName);
            _deckList.SetItemIcon(selectedDeckId, selectedDeck.Icon);
        }

        _selectedDeckHasChanges = false;
    }

    private int get_deck_index(string deckGuid)
    {
        if (string.IsNullOrEmpty(deckGuid))
        {
            return -1;
        }

        for (var i = 0; i < _deckList.ItemCount; i++)
        {
            var curDeck = (Deck)_deckList.GetItemMetadata(i);
            if (curDeck != null && curDeck.GUID == deckGuid)
            {
                return i;
            }
        }

        return -1;
    }
}
