using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Cards;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.GameSettings;

public partial class CardSystem : Node
{
    private Dictionary<PlayerCharacter, string> lockedCards = new();
    private Dictionary<int, List<CardState>> serverHandCards = new();
    private Dictionary<int, Dictionary<string, int>> serverExhaustionCounts = new();
    private List<CardState> handCards = new();
    private readonly GameManager gameManager;
    private readonly Dictionary<int, string> targets = new();
    private readonly Dictionary<int, Card> picks = new();
    internal readonly Dictionary<string, int> Offers = new();
    internal readonly Dictionary<string, int> Selections = new();

    private static void Record(Dictionary<string, int> counts, string id) =>
        counts[id] = counts.GetValueOrDefault(id) + 1;

    private readonly HashSet<long> freeRerolls = new();
    internal bool HasFreeReroll { get; private set; }
    private int draftNumber;
    private int displayedDraft;
    public bool HasPendingPicks => serverHandCards.Count > 0;
    
    public event EventHandler<DrawCardEventArgs> UpdateHandCardsEventHandler;
    
    public CardSystem(GameManager gameManager)
    {
        this.gameManager = gameManager;
    }

    internal void SetRoundWinner(Team winner)
    {
        freeRerolls.Clear();
        foreach (var player in gameManager.GetPlayers())
        {
            var earned = player.TeamId == winner?.TeamId;
            if (earned) freeRerolls.Add(player.PlayerId);
            RpcId(player.PlayerId, MethodName.SyncFreeReroll, earned);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SyncFreeReroll(bool available) => HasFreeReroll = available;

    internal void ExpireFreeRerolls()
    {
        foreach (var id in freeRerolls) RpcId(id, MethodName.SyncFreeReroll, false);
        freeRerolls.Clear();
    }

    internal string Progress { get; private set; }
    private bool reserveKeystone;
    public void DrawCards(int amount, int round, int draw)
    {
        if (!Multiplayer.IsServer()) return;
        
        reserveKeystone = gameManager.Settings.EscalatingDraft && draw == 1 && round is 4 or 6;
        Progress = $"Round {round} · Pick {draw}/{gameManager.Settings.Draws(round)}" +
            (reserveKeystone ? " · Optional keystone" : "");
        draftNumber++;
        serverHandCards.Clear();
        foreach (var player in gameManager.GetPlayers())
        {
            var hand = DrawCardsPlayer(amount, player);
            SpendMaxedDraws(player, hand);
            foreach (var offered in hand) Record(Offers, offered.guid);
            if (hand.Count > 0) serverHandCards.Add((int)player.PlayerId, hand);
            UpdateCardsServer((int)player.PlayerId, hand);
            SyncDeckExhaustion(player);
        }
    }

    private void UpdateCardsServer(int id, List<CardState> cards)
    {
        var dict = new Godot.Collections.Dictionary<string, bool>();
        foreach (var card in cards)
        {
            dict.Add(card.guid, card.locked);
        }

        RpcId(id, MethodName.UpdateCards, draftNumber, dict, Progress);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void UpdateCards(int draft, Godot.Collections.Dictionary<string, bool> dict, string progress)
    {
        Progress = progress;
        displayedDraft = draft;
        handCards.Clear();
        foreach (var card in dict)
        {
            handCards.Add(new CardState{guid = card.Key, locked = card.Value});
        }
        
        UpdateHandCardsEventHandler?.Invoke(this, new DrawCardEventArgs(handCards));
    }
    
    private List<CardState> DrawCardsPlayer(
        int amount,
        PlayerCharacter player,
        bool includeLockedCard = true,
        HashSet<string> excludedCardGuids = null)
    {
        var playerId = (int)player.PlayerId;

        var rng = GameplayRandom.Create();
        var categories = GameplayConfigManager.Tune("categoryDraft", 0) > 0;
        var cards = new List<Card>();
        foreach (var deckCard in player.Deck.Cards.Where(c =>
                     (IsEligible(player, c.Key) || IsMaxed(player, c.Key)) && GetServerExhaustionCount(playerId, c.Key.EffectGUID) == 0
                     && (excludedCardGuids == null || !excludedCardGuids.Contains(c.Key.EffectGUID))))
        {
            var weight = deckCard.Value.Count + player.ItemManagerComponent.GetRewardDrawWeight(deckCard.Key.EffectGUID);
            for (var i = 0; i < weight; i++)
            {
                cards.Add(deckCard.Key);
            }
        }
        
        var handCards = new List<CardState>();
        if (includeLockedCard && lockedCards.Remove(player, out var cardGuid) && (cards.Any(c => c.EffectGUID == cardGuid) ||
            (gameManager.Settings.EscalatingDraft && Items.ChaosCatalog.Keystone(cardGuid) &&
             GlobalCardManager.Instance.ItemCards.ContainsKey(cardGuid) &&
             GameplayConfigManager.GetEntry(GameplayConfigKind.Item, cardGuid)?.Enabled != false &&
             GetServerExhaustionCount(playerId, cardGuid) == 0)))
        {
            handCards.Add(new CardState
            {
                guid = cardGuid,
                locked = false
            });
            amount--;
            cards.RemoveAll(c => c.EffectGUID == cardGuid);
        }

        bool Available(string id) => Items.ChaosCatalog.Keystone(id) &&
            GameplayConfigManager.GetEntry(GameplayConfigKind.Item, id)?.Enabled != false;
        if (reserveKeystone && amount > 0 && !handCards.Any(c => Available(c.guid)))
        {
            var pool = cards.Select(c => c.EffectGUID).Where(Available).ToList();
            if (pool.Count == 0)
                pool = GlobalCardManager.Instance.ItemCards.Keys.Where(id => Available(id) &&
                    GetServerExhaustionCount(playerId, id) == 0 && excludedCardGuids?.Contains(id) != true).ToList();
            if (pool.Count > 0)
            {
                var id = pool[rng.Next(pool.Count)];
                handCards.Add(new CardState { guid = id });
                cards.RemoveAll(c => c.EffectGUID == id);
                amount--;
            }
        }
        
        string Category(string id)
        {
            if (GlobalCardManager.Instance.AbilityCards.ContainsKey(id))
                return player.AbilityComponent.Abilities.Values.Any(a => a.GUID == id) ? "AbilityUpgrade" : "Ability";
            return GameplayConfigManager.GetEntry(GameplayConfigKind.Item, id)?.Category ?? "PassiveEffect";
        }

        int Group(string id) => Category(id) switch
        {
            "Stat" => 0, "Ability" or "AbilityUpgrade" => 1, _ => 2
        };

        if (categories)
        {
            var quotas = new[] { GameplayConfigManager.Tune("statSlots", 2),
                GameplayConfigManager.Tune("abilitySlots", 1), GameplayConfigManager.Tune("mechanicSlots", 1) };
            foreach (var held in handCards) quotas[Group(held.guid)]--;
            for (var group = 0; group < quotas.Length && amount > 0; group++)
            {
                var pool = cards.Where(c => IsEligible(player, c) && Group(c.EffectGUID) == group).ToList();
                while (amount > 0 && quotas[group]-- > 0 && pool.Count > 0)
                {
                    var id = pool[rng.Next(pool.Count)].EffectGUID;
                    handCards.Add(new CardState { guid = id });
                    cards.RemoveAll(c => c.EffectGUID == id);
                    pool.RemoveAll(c => c.EffectGUID == id);
                    amount--;
                }
            }
        }

        for (var i = 0; i < amount; i++)
        {
            if (cards.Count <= 0)
            {
                break;
            }

            var candidates = categories ? cards.Where(c => IsEligible(player, c)).ToList() : cards;
            if (candidates.Count == 0) candidates = cards;
            var number = rng.NextInt64(0, candidates.Count);
            var guid = candidates[(int)number].EffectGUID;
            handCards.Add(new CardState
            {
                guid = guid,
                locked = false
            });
            cards.RemoveAll(c => c.EffectGUID == guid);
        }

        return handCards;
    }

    public void RerollHand(PlayerCharacter player)
    {
        if (player == null) return;

        RpcId(1, MethodName.rerollHandServer, displayedDraft);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void rerollHandServer(int draft)
    {
        var playerId = Multiplayer.GetRemoteSenderId();
        var player = DraftPlayer(playerId, draft);
        if (player == null) return;

        if (!serverHandCards.TryGetValue(playerId, out var playerHand) || playerHand.Count == 0)
        {
            return;
        }

        var currentHandGuids = playerHand.Select(c => c.guid).ToHashSet();
        var rerolledHand = DrawCardsPlayer(
            playerHand.Count,
            player,
            includeLockedCard: false,
            excludedCardGuids: currentHandGuids);
        if (rerolledHand.Count == 0)
        {
            return;
        }

        if (!freeRerolls.Remove(playerId) && !gameManager.ScoreSystem.TryRemoveFromTeamScore(player, gameManager.Settings.CardRerollCosts))
        {
            return;
        }

        RpcId(playerId, MethodName.SyncFreeReroll, false);
        lockedCards.Remove(player);
        SpendMaxedDraws(player, rerolledHand);
        foreach (var offered in rerolledHand) Record(Offers, offered.guid);
        if (rerolledHand.Count == 0) serverHandCards.Remove(playerId);
        else serverHandCards[playerId] = rerolledHand;
        UpdateCardsServer(playerId, rerolledHand);
    }

    private Dictionary<string, int> GetServerExhaustionCounts(int playerId)
    {
        if (!serverExhaustionCounts.TryGetValue(playerId, out var exhaustionCounts))
        {
            exhaustionCounts = new Dictionary<string, int>();
            serverExhaustionCounts[playerId] = exhaustionCounts;
        }

        return exhaustionCounts;
    }

    private int GetServerExhaustionCount(int playerId, string cardGuid)
    {
        return GetServerExhaustionCounts(playerId).GetValueOrDefault(cardGuid, 0);
    }

    private void SetServerExhaustionCount(int playerId, string cardGuid, int count)
    {
        var exhaustionCounts = GetServerExhaustionCounts(playerId);
        if (count <= 0)
        {
            exhaustionCounts.Remove(cardGuid);
            return;
        }

        exhaustionCounts[cardGuid] = count;
    }

    private void AdvanceServerExhaustion(int playerId)
    {
        foreach (var id in GetServerExhaustionCounts(playerId).Keys.ToArray())
        {
            var count = GetServerExhaustionCount(playerId, id);
            if (count > 0)
            {
                SetServerExhaustionCount(playerId, id, count - 1);
            }
        }
    }

    public void LockCard(PlayerCharacter player, Card card)
    {
        if (card == null || player == null) return;
        
        RpcId(1, MethodName.lockCardServer, displayedDraft, card.EffectGUID);
    }
    
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void lockCardServer(int draft, string cardGuid)
    {
        var playerId = Multiplayer.GetRemoteSenderId();
        var player = DraftPlayer(playerId, draft);
        if (player == null) return;
        
        if (!serverHandCards.TryGetValue(playerId, out var playerHand) ||
            playerHand.FirstOrDefault(c => c.guid == cardGuid) is not { } state)
        {
            return;
        }

        // other card already locked
        if (lockedCards.ContainsKey(player) && playerHand.FirstOrDefault(c => c.guid == lockedCards[player]) is { } oldState)
        {
            oldState.locked = false;
            lockedCards[player] = cardGuid;
        }
        else
        {
            if (!gameManager.ScoreSystem.TryRemoveFromTeamScore(player, gameManager.Settings.CardLockCosts))
            {
                return;
            }

            lockedCards.TryAdd(player, cardGuid);
        }

        state.locked = true;
        EventBus.Instance.CardSystemEventBus.EmitCardLocked(new CardEventArgs(cardGuid, player));

        UpdateCardsServer(playerId, serverHandCards[playerId]);
    }

    public void UnlockCard(PlayerCharacter player, Card card)
    {
        if (card == null || player == null) return;
        
        RpcId(1, MethodName.unlockCardServer, displayedDraft, card.EffectGUID);
    }
        
    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void unlockCardServer(int draft, string cardGuid)
    {
        var playerId = Multiplayer.GetRemoteSenderId();
        var player = DraftPlayer(playerId, draft);
        if (player == null) return;

        if (!lockedCards.TryGetValue(player, out var lockedCardGuid) || lockedCardGuid != cardGuid)
        {
            return;
        }

        if (!serverHandCards.TryGetValue(playerId, out var playerHand) ||
            playerHand.FirstOrDefault(c => c.guid == cardGuid) is not { } state)
        {
            return;
        }
        
        gameManager.ScoreSystem.AddToTeamScore(player, gameManager.Settings.CardLockCosts);
        lockedCards.Remove(player);
        state.locked = false;
        EventBus.Instance.CardSystemEventBus.EmitCardUnlocked(new CardEventArgs(cardGuid, player));
        UpdateCardsServer(playerId, serverHandCards[playerId]);
    }

    private PlayerCharacter DraftPlayer(int id, int draft)
    {
        return SceneManager.Instance.Network.Permit(id, "draft", 20) && gameManager.Phase == MatchPhase.Draft && draft == draftNumber && serverHandCards.ContainsKey(id)
            ? gameManager.GetPlayerCharacter(id) : null;
    }

    private static bool IsEligible(PlayerCharacter player, Card card)
    {
        if (ItemManagerComponent.Targeted(card.EffectGUID))
            return player.ItemManagerComponent.Choices(card.EffectGUID, player.AbilityComponent.Abilities.Values.Select(a => a.GUID)).Any();
        return card.CardType != CardType.Ability || player.AbilityComponent.CanReceiveAbility(card.EffectGUID);
    }

    private static bool IsMaxed(PlayerCharacter player, Card card) => card is AbilityCard &&
        player.AbilityComponent.Abilities.Values.Any(a => a.GUID == card.EffectGUID && !a.CanUpgrade);

    private void SpendMaxedDraws(PlayerCharacter player, List<CardState> hand)
    {
        foreach (var draw in hand.ToArray())
        {
            var card = player.Deck.Cards.Keys.FirstOrDefault(c => c.EffectGUID == draw.guid);
            if (!IsMaxed(player, card)) continue;
            ChangeCopy(player, card, false);
            hand.Remove(draw);
        }
    }

    internal void ChangeCopy(PlayerCharacter player, Card card, bool add)
    {
        if (add) player.Deck.AddCard(card);
        else if (!player.Deck.RemoveCard(card)) return;
        var count = player.Deck.Cards.TryGetValue(card, out var copies) ? copies.Count : 0;
        if (count == 0)
        {
            SetServerExhaustionCount((int)player.PlayerId, card.EffectGUID, 0);
            if (lockedCards.GetValueOrDefault(player) == card.EffectGUID) lockedCards.Remove(player);
        }
        Rpc(MethodName.SyncCopyCount, player.PlayerId, (int)card.CardType, card.EffectGUID, count);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SyncCopyCount(long id, int type, string guid, int count)
    {
        var deck = gameManager.GetPlayerCharacter(id).Deck;
        var card = GlobalCardManager.Instance.GetCard(guid, (CardType)type);
        if (count == 0) deck.Cards.Remove(card);
        else deck.Cards[card] = new Counter(count);
    }

    public void SubmitPick(string guid, string target = "")
    {
        RpcId(1, MethodName.ReceivePick, displayedDraft, guid, target);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceivePick(int draft, string guid, string target)
    {
        var id = Multiplayer.GetRemoteSenderId();
        var player = DraftPlayer(id, draft);
        if (player == null) return;

        var hand = serverHandCards[id];
        var card = player.Deck.Cards.Keys.FirstOrDefault(c => c.EffectGUID == guid);
        if (card == null && gameManager.Settings.EscalatingDraft && Items.ChaosCatalog.Keystone(guid) && hand.Any(c => c.guid == guid))
            card = GlobalCardManager.Instance.ItemCards.GetValueOrDefault(guid);
        if (card == null || !IsEligible(player, card) || !hand.Any(c => c.guid == guid))
        {
            UpdateCardsServer(id, hand);
            return;
        }

        targets.Remove(id);
        if (ItemManagerComponent.Targeted(guid))
        {
            if (!player.ItemManagerComponent.Choices(guid, player.AbilityComponent.Abilities.Values.Select(a => a.GUID)).Contains(target))
            {
                UpdateCardsServer(id, hand);
                return;
            }
            targets[id] = target;
        }
        picks.Add(id, card);
        serverHandCards.Remove(id);
    }

    public void ApplyPicks()
    {
        // All rerolls share one pick. Age previous choices only after the hand closes.
        foreach (var id in serverExhaustionCounts.Keys) AdvanceServerExhaustion(id);
        foreach (var id in picks.Keys.ToArray())
        {
            if (!picks.Remove(id, out var card)) continue;
            var player = gameManager.GetPlayerCharacter(id);
            if (player == null) continue;
            if (lockedCards.GetValueOrDefault(player) == card.EffectGUID) lockedCards.Remove(player);
            string failure = null;
            try
            {
                if (!card.ApplyEffect(new PlayerContext { player = player }))
                    failure = "Card effect was unavailable.";
            }
            catch (Exception error)
            {
                failure = error.Message;
            }

            if (failure != null)
            {
                GD.PushWarning($"Draft {draftNumber}, player {id}, card {card.EffectGUID}: {failure}");
                RpcId(id, MethodName.PickFailed, card.DisplayName);
                continue;
            }

            Record(Selections, card.EffectGUID);
            if (targets.Remove(id, out var target)) player.ItemManagerComponent.BindStrike(card.EffectGUID, target);
            SetServerExhaustionCount(id, card.EffectGUID, (int)GameplayConfigManager.Tune("exhaustedPicks", 2));
            EventBus.Instance.CardSystemEventBus.EmitCardPicked(new CardEventArgs(card.EffectGUID, player));
            SyncDeckExhaustion(player);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void PickFailed(string cardName)
    {
        gameManager.Hud?.ShowDraftFailure(cardName);
    }

    public void RemovePlayer(PlayerCharacter player)
    {
        var id = (int)player.PlayerId;
        picks.Remove(id);
        freeRerolls.Remove(id);
        serverHandCards.Remove(id);
        serverExhaustionCounts.Remove(id);
        lockedCards.Remove(player);
    }

    private void SyncDeckExhaustion(PlayerCharacter player)
    {
        var exhaustionCounts = new Godot.Collections.Dictionary<string, int>();
        foreach (var card in player.Deck.Cards.Keys)
        {
            exhaustionCounts[card.EffectGUID] = GetServerExhaustionCount((int)player.PlayerId, card.EffectGUID);
        }

        RpcId(player.PlayerId, MethodName.UpdateDeckExhaustion, exhaustionCounts);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void UpdateDeckExhaustion(Godot.Collections.Dictionary<string, int> exhaustionCounts)
    {
        var player = gameManager.GetPlayerCharacter(Multiplayer.GetUniqueId());
        if (player?.Deck == null)
        {
            return;
        }

        foreach (var card in player.Deck.Cards.Keys)
        {
            card.ExhaustionCount = exhaustionCounts.TryGetValue(card.EffectGUID, out var count)
                ? count
                : 0;
        }
    }
}

public sealed class CardState
{
    public string guid;
    public bool locked;
}

public class DrawCardEventArgs : EventArgs
{
    public List<CardState> cards;
    
    public DrawCardEventArgs(List<CardState> cards)
    {
        this.cards = cards;
    }
}
