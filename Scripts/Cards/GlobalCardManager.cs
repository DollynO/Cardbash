using System;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.Items;
using System.Linq;
using Godot;
using Godot.Collections;
using SGeneric = System.Collections.Generic;

namespace CardBase.Scripts.Cards;

public partial class GlobalCardManager : Node
{
    public static GlobalCardManager Instance => instance ??= new GlobalCardManager();
    private static GlobalCardManager instance;
    public Dictionary<string, AbilityCard> AbilityCards = new();
    public Dictionary<string, ItemCard> ItemCards = new();
    public Dictionary<string, RewardCard> RewardCards = new();
    public Array<Deck> Decks = new();
    private string decks_filepath = "user://decks.json";

    public GlobalCardManager()
    {
        create_cards(ItemCards, CardType.Item, ItemManager.Items);

        RefreshAbilityDefinitions();
        RefreshRewardDefinitions();
        GameplayConfigManager.ConfigLoaded += RefreshAbilityDefinitions;
        GameplayConfigManager.ConfigLoaded += RefreshRewardDefinitions;
    }

    private void RefreshAbilityDefinitions()
    {
        var definitions = GameplayConfigManager.GetEntries(GameplayConfigKind.Ability);
        foreach (var guid in AbilityCards.Keys.Where(guid => !definitions.ContainsKey(guid)).ToArray())
            AbilityCards.Remove(guid);

        foreach (var (guid, definition) in definitions)
        {
            if (AbilityManager.Resolve(guid, definition) == null)
            {
                AbilityCards.Remove(guid);
                GD.PushWarning($"Unknown ability behavior for {guid}");
                continue;
            }
            if (!AbilityCards.TryGetValue(guid, out var card))
                AbilityCards[guid] = card = new AbilityCard { EffectGUID = guid };
            card.DisplayName = definition.DisplayName;
            card.Description = definition.Description;
            card.IconPath = definition.IconPath;
        }
    }

    private void RefreshRewardDefinitions()
    {
        RewardCards.Clear();
        foreach (var (guid, entry) in GameplayConfigManager.GetEntries(GameplayConfigKind.Reward))
        {
            if (entry.Enabled == false || !RewardCard.TryGetEffect(entry.Behavior, out var effect)) continue;
            RewardCards.Add(guid, new RewardCard
            {
                EffectGUID = guid,
                Effect = effect,
                UnlockRound = Mathf.RoundToInt(Math.Clamp(entry.GetParam("unlockRound", 4), 2f, 1_000_000f)),
                DisplayName = entry.DisplayName ?? effect.ToString(),
                Description = entry.Description ?? "",
                IconPath = entry.IconPath,
            });
        }
    }

    public void LoadLocalDecks()
    {
        GameplayConfigManager.LoadHostConfig();
        LoadDecks();
    }

    private void create_cards<[MustBeVariant] T>(Dictionary<string, T> target, CardType type, SGeneric.Dictionary<string, Func<BaseCardableObject>> dict) where T : Card, new()
    {
        target.Clear();
        var kind = type == CardType.Ability ? GameplayConfigKind.Ability : GameplayConfigKind.Item;
        foreach (var entry in dict)
        {
            var item = entry.Value();
            var config = GameplayConfigManager.GetEntry(kind, item.GUID);

            var card = new T()
            {
                Description = ConfigText(config?.Description, item.Description),
                DisplayName = ConfigText(config?.DisplayName, item.DisplayName),
                IconPath = ConfigText(config?.IconPath, item.IconPath),
                EffectGUID = item.GUID,
                CardType = type,
            };

            target.Add(card.EffectGUID, card);
        }
    }

    private static string ConfigText(string value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    public void SaveDecks()
    {
        var decklist = new Array<Dictionary<string, Variant>>();
        foreach (var deck in Decks)
        {
            var deckJson = new Dictionary<string, Variant>();
            deckJson["name"] = deck.DisplayName;
            deckJson["icon"] = deck.IconNumber;
            deckJson["guid"] = deck.GUID == string.Empty ? Guid.NewGuid().ToString() : deck.GUID;
            var cardsJson = new Dictionary<string, int>(deck.UnavailableCards);
            deckJson["cards"] = cardsJson;
            foreach (var card in deck.Cards)
            {
                cardsJson.Add(card.Key.EffectGUID, card.Value.Count);
            }
            decklist.Add(deckJson);
        }
        var deckListString = Json.Stringify(decklist);
        using var file = FileAccess.Open(decks_filepath, FileAccess.ModeFlags.Write);
        file.StoreString(deckListString);
    }

    public void LoadDecks()
    {
        Decks.Clear();
        using var file = FileAccess.Open(decks_filepath, FileAccess.ModeFlags.Read);
        if (file == null)
        {
            return;
        }

        var deckListString = file.GetAsText();
        var deckListJson = (Array<Dictionary<string, Variant>>)Json.ParseString(deckListString);
        foreach (var deckJson in deckListJson)
        {
            var deck = new Deck();
            deck.DisplayName = (string)deckJson["name"];
            deck.SetIcon((int)deckJson["icon"]);
            deck.GUID = (string)deckJson["guid"];
            deck.GUID = deck.GUID == string.Empty ? Guid.NewGuid().ToString() : deck.GUID;
            deck.Cards.Clear();
            foreach (var cardJson in (Dictionary<string, int>)deckJson["cards"])
            {
                // Resolve retired cards only on local load. Never accept obsolete IDs over the network.
                var id = cardJson.Key switch
                {
                    "0328A1BB-8971-5C68-AAA7-B76049E5D115" => ChaosCatalog.Ids[(int)Chaos.OnePunch],
                    "C0A0FFAF-F886-511F-B87A-5BEC4AB91A43" => ChaosCatalog.Ids[(int)Chaos.ExplosiveHits],
                    "23AB3A2A-A5B3-5DF8-912A-3FC759474163" => ChaosCatalog.Ids[(int)Chaos.Thorns],
                    "1571BAF1-D1B5-5243-B7AE-1A1C86B16F6A" => "B9DEE20C-3901-5768-91AF-A3F76E185AED",
                    "68750F61-F896-4979-B9CB-AD866B163392" or "721DD58C-0F63-40B5-A630-D8462ECE6F64"
                        or "B33C50D8-631B-5E0D-8631-35556239D885" => null,
                    _ => cardJson.Key
                };
                if (id == null) continue;
                var card = get_card_by_effect_guid(id);
                if (card == null) deck.UnavailableCards.Add(id, cardJson.Value);
                else if (deck.Cards.TryGetValue(card, out var existing)) existing.Count += cardJson.Value;
                else deck.Cards.Add(card, new Counter(cardJson.Value));
            }
            Decks.Add(deck);
        }

    }

    private Card get_card_by_effect_guid(string effectguid)
    {
        AbilityCards.TryGetValue(effectguid, out var abilityCard);
        if (abilityCard != null)
        {
            return abilityCard;
        }

        ItemCards.TryGetValue(effectguid, out var itemCard);
        return itemCard ?? null;
    }

    public Card GetCard(string effectguid, CardType type)
    {
        return type switch
        {
            CardType.Ability => AbilityCards[effectguid],
            CardType.Item => ItemCards[effectguid],
            CardType.RoundReward => RewardCards.TryGetValue(effectguid, out var reward) ? reward : null,
            _ => null
        };
    }
}
