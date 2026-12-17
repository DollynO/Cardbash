using System;
using System.Linq;
using Godot;
using Godot.Collections;
using CollectionExtensions = System.Collections.Generic.CollectionExtensions;

namespace CardBase.Scripts.Cards;

public partial class Counter : Resource
{
    public int Count { get; set; }

    public Counter()
    {
        Count = 1;
    }

    public Counter(int count)
    {
        Count = count;
    }
}

public enum DeckIconNumber
{
    Red = 0,
    Green = 1,
    Blue = 2,
    Violet = 3,
    Gold = 4,
}

public partial class Deck : Resource
{
    public string DisplayName;
    public string GUID;
    public Texture2D Icon { get; private set; }
    public int IconNumber { get; private set; }
    public Dictionary<Card, Counter> Cards = new();
    internal Dictionary<string, int> UnavailableCards { get; } = new();

    public int Size => Cards.Values.Sum(counter => counter.Count);
    internal bool ValidStart => Size >= 8 && UnavailableCards.Count == 0 &&
        Cards.All(pair => pair.Value.Count > 0 && pair.Key is not RewardCard);

    public Dictionary ToDict()
    {
        var dict = new Dictionary();
        dict["dName"] = DisplayName;
        dict["Guid"] = GUID;
        dict["IconNumber"] = IconNumber;
        var cardDict = new Dictionary();
        foreach (var (card, counter) in Cards)
        {
            cardDict[card.EffectGUID] = (int)card.CardType * 1000 + counter.Count;
        }
        dict["Cards"] = cardDict;

        return dict;
    }

    public static Deck FromDict(Dictionary dict)
    {
        if (!dict.TryGetValue("dName", out var name) || name.VariantType != Variant.Type.String
            || !dict.TryGetValue("Guid", out var guid) || guid.VariantType != Variant.Type.String
            || !dict.TryGetValue("IconNumber", out var icon) || icon.VariantType != Variant.Type.Int
            || !dict.TryGetValue("Cards", out var entries) || entries.VariantType != Variant.Type.Dictionary)
            return null;

        var cards = new Dictionary<Card, Counter>();
        foreach (var (key, value) in entries.AsGodotDictionary())
        {
            if (key.VariantType != Variant.Type.String || value.VariantType != Variant.Type.Int) return null;
            var encoded = value.AsInt64();
            var count = (int)(encoded % 1000);
            if (count <= 0) return null;
            var catalog = GlobalCardManager.Instance;
            Card card = (encoded / 1000) switch
            {
                (int)CardType.Ability when catalog.AbilityCards.TryGetValue((string)key, out var ability) => ability,
                (int)CardType.Item when catalog.ItemCards.TryGetValue((string)key, out var item) => item,
                (int)CardType.RoundReward when catalog.RewardCards.TryGetValue((string)key, out var reward) && !reward.IsChaos => reward,
                _ => null
            };
            if (card == null) return null;
            cards.Add(card, new Counter(count));
        }

        var deck = new Deck { DisplayName = (string)name, GUID = (string)guid, IconNumber = (int)icon, Cards = cards };
        return deck;
    }

    public void LoadDeckFromJson(string json)
    {

    }

    public void AddCard(Card card)
    {
        if (!CollectionExtensions.TryAdd(Cards, card, new Counter(1)))
        {
            Cards[card].Count += 1;
        }
    }

    public bool RemoveCard(Card card)
    {
        if (!Cards.TryGetValue(card, out var counter)) return false;
        if (--counter.Count == 0) Cards.Remove(card);
        return true;
    }

    public void SetIcon(int number)
    {
        IconNumber = (int)number;
        Icon = GetDeckIcon(number);
    }

    public static Texture2D GetDeckIcon(int number)
    {
        return number switch
        {
            (int)DeckIconNumber.Red => IconLoader.Instance.LoadImage("res://Sprites/Cards/CardTypeIcon/AbilityTypeIcon.png"),
            (int)DeckIconNumber.Green => IconLoader.Instance.LoadImage("res://Sprites/Cards/CardTypeIcon/AbilityTypeIcon.png"),
            (int)DeckIconNumber.Blue => IconLoader.Instance.LoadImage("res://Sprites/Cards/CardTypeIcon/AbilityTypeIcon.png"),
            (int)DeckIconNumber.Violet => IconLoader.Instance.LoadImage("res://Sprites/Cards/CardTypeIcon/AbilityTypeIcon.png"),
            (int)DeckIconNumber.Gold => IconLoader.Instance.LoadImage("res://Sprites/Cards/CardTypeIcon/AbilityTypeIcon.png"),
            _ => IconLoader.Instance.LoadImage("res://Sprites/Cards/CardTypeIcon/AbilityTypeIcon.png")
        };
    }
}