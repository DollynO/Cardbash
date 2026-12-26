using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Cards;
using CardBase.Scripts.Items;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.GameSettings;

internal partial class RoundRewards(GameManager match) : Node
{
    private enum Stage { Reward, Boon, Cards, Destroy, Copy }
    private sealed class Offer(int round)
    {
        internal readonly int Round = round;
        internal Stage Stage;
        internal Card[] Cards = Array.Empty<Card>();
        internal StatModifier[] Boons;
        internal Card Selected;
        internal string Explanation;
    }
    private const int ChaosSlots = 2;

    private readonly Dictionary<long, Offer> offers = new();
    private RewardCard arenaRule;
    private string lastChaosId;

    internal void ClearArenaRule()
    {
        if (arenaRule == null) return;
        foreach (var player in match.GetPlayers())
            foreach (var item in player.ItemManagerComponent.Items.OfType<RewardItem>().Where(i => i.Card.IsArenaRule).ToArray())
                player.ItemManagerComponent.RemoveItem(item);
        arenaRule = null;
        Rpc(MethodName.ShowArenaRule, string.Empty);
    }

    internal void Award(int round, Team winner)
    {
        match.CardSystem.SetRoundWinner(winner);
        var pool = GlobalCardManager.Instance.RewardCards.Values.ToArray();
        foreach (var player in match.GetPlayers())
            if (winner != null && player.TeamId != winner.TeamId)
                offers.Add(player.PlayerId, new Offer(round));

        if (!match.Settings.ChaosDraft) return;
        var chaosCards = pool.Where(card => card.IsChaos && round >= card.UnlockRound).ToArray();
        if (chaosCards.Length == 0) return;

        var alternatives = chaosCards.Where(card => card.EffectGUID != lastChaosId).ToArray();
        if (alternatives.Length > 0) chaosCards = alternatives;
        var chaos = chaosCards[GameplayRandom.Shared.Next(chaosCards.Length)];
        lastChaosId = chaos.EffectGUID;
        if (chaos.IsArenaRule)
        {
            arenaRule = chaos;
            Rpc(MethodName.ShowArenaRule, chaos.EffectGUID);
        }
        else
        {
            foreach (var player in match.GetPlayers())
            {
                var inventory = player.ItemManagerComponent;
                var equipped = inventory.Items.OfType<RewardItem>().Where(item => item.Card.IsChaos).ToArray();
                if (equipped.Any(item => item.GUID == chaos.EffectGUID)) continue;
                if (chaos.ApplyEffect(new PlayerContext { player = player }) && equipped.Length >= ChaosSlots)
                    inventory.RemoveItem(equipped[0]);
            }
        }

        Rpc(MethodName.ShowNotice, $"Chaos draw · {chaos.DisplayName}");
    }

    internal void ApplyArenaRule()
    {
        if (arenaRule == null) return;
        foreach (var player in match.GetPlayers())
            arenaRule.ApplyEffect(new PlayerContext { player = player });
    }

    internal bool HasPendingOffers() => offers.Count > 0;

    internal void RemovePlayer(long playerId)
    {
        if (offers.Remove(playerId)) Rpc(MethodName.SyncPendingCount, offers.Count);
    }

    internal void RevealOffers()
    {
        Rpc(MethodName.SyncPendingCount, offers.Count);
        foreach (var (id, offer) in offers)
            Show(match.GetPlayerCharacter(id), offer);
    }

    private static (Card[] outside, Card[] normal) Candidates(PlayerCharacter player)
    {
        var catalog = GlobalCardManager.Instance;
        var rewards = catalog.RewardCards.Values.Where(card => !card.IsChaos && card.CanOffer(player));
        var items = catalog.ItemCards.Values.Where(card =>
        {
            if (GameplayConfigManager.GetEntry(GameplayConfigKind.Item, card.EffectGUID)?.Enabled == false) return false;
            if (ItemManager.Create(card.EffectGUID) is not Item item) return false;
            return item.PickModifier is not { } modifier || !player.StatBlock.TryPreviewItem(modifier, out var after)
                || after != player.StatBlock.GetStat(modifier.Stat);
        });
        var all = rewards.Cast<Card>().Concat(items).Concat(catalog.AbilityCards.Values)
            .Where(card => !player.StartingCardIds.Contains(card.EffectGUID) &&
                (card is not AbilityCard || player.AbilityComponent.CanReceiveAbility(card.EffectGUID)));
        var pools = all.ToLookup(card => card is RewardCard && !player.Deck.Cards.ContainsKey(card));
        return (pools[true].ToArray(), pools[false].ToArray());
    }

    private static void RollCards(PlayerCharacter player, Offer offer)
    {
        var (outside, normal) = Candidates(player);
        var rng = GameplayRandom.Shared;
        var rolled = RewardItem.Balance.RollCount(rng);
        rng.Shuffle(outside);
        rng.Shuffle(normal);
        var count = Math.Min(outside.Length, Math.Max(rolled, 5 - normal.Length));
        var cards = outside.Take(count).Concat(normal.Take(5 - count)).ToArray();
        rng.Shuffle(cards);
        offer.Cards = cards;
        if (count != rolled || cards.Length < 5)
            offer.Explanation = $"Rolled {rolled} outside · eligible: {outside.Length} outside, {normal.Length} normal";
    }

    private void Show(PlayerCharacter player, Offer offer)
    {
        var size = player.Deck.Size;
        string heading;
        string[] labels;
        bool[] enabled = null;
        switch (offer.Stage)
        {
            case Stage.Boon:
                heading = "Choose a boon";
                labels = offer.Boons.Select(mod =>
                {
                    player.StatBlock.TryPreviewItem(mod, out var after);
                    var current = player.StatBlock.GetStat(mod.Stat);
                    var change = mod.Stat == StatType.CooldownReduction ? $"{-100 * mod.Value:0.##}% less" :
                        mod.Stat is StatType.Life or StatType.MovementSpeed or StatType.Armor or StatType.EnergyShield
                            ? $"+{mod.Value:0.###} flat" : $"+{StatDisplay.Format(mod.Stat, mod.Value)}";
                    return $"{StatDisplay.Name(mod.Stat)} {change} · {StatDisplay.Format(mod.Stat, current)} → {StatDisplay.Format(mod.Stat, after)}";
                }).ToArray();
                break;
            case Stage.Cards:
                heading = offer.Explanation ?? "Choose a card · effect applies immediately";
                labels = offer.Cards.Select(card => $"{card.DisplayName} · {CardPresentation.PickEffect(player, card)}").ToArray();
                break;
            case Stage.Destroy:
                heading = "Destroy one deck copy";
                labels = offer.Cards.Select(card => $"{card.DisplayName} · {player.Deck.Cards[card].Count} copies").ToArray();
                break;
            case Stage.Copy:
                heading = $"{offer.Selected.DisplayName} applied";
                var copies = player.Deck.Cards.TryGetValue(offer.Selected, out var counter) ? counter.Count : 0;
                labels = new[] { $"Keep deck at {size} · {copies} of {size} copies",
                    $"Add copy · {size} → {size + 1} · {copies} of {size} → {copies + 1} of {size + 1} copies" };
                break;
            default:
                heading = "Choose your catch-up reward";
                var (outside, _) = Candidates(player);
                offer.Boons ??= RewardItem.Balance.FlatBoons.Where(pair => pair.Value > 0 &&
                    Enum.TryParse<StatType>(pair.Key, out _)).Select(pair =>
                    {
                        var stat = Enum.Parse<StatType>(pair.Key);
                        var id = Guid.NewGuid().ToString();
                        return stat == StatType.CooldownReduction
                            ? new StatModifier(id, stat, StatOp.PercentMult, -Math.Min(.999f, pair.Value))
                            : new StatModifier(id, stat, StatOp.FlatAdd, pair.Value);
                    })
                    .Where(mod => player.StatBlock.TryPreviewItem(mod, out var after) && after != player.StatBlock.GetStat(mod.Stat))
                    .ToArray();
                labels = new[] { "Take a boon", outside.Length > 0 ? "Gain a random card" : "No eligible outside-pool cards",
                    size >= 9 ? "Destroy a card" : $"Destroy a card · requires 9 copies ({size}/9)" };
                enabled = new[] { offer.Boons.Length > 0, outside.Length > 0, size >= 9 };
                break;
        }
        RpcId(player.PlayerId, MethodName.RevealOffer, offer.Round, (int)offer.Stage, heading, labels,
            (enabled ?? Enumerable.Repeat(true, labels.Length)).Select(flag => (byte)(flag ? 1 : 0)).ToArray());
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RevealOffer(int round, int stage, string heading, string[] labels, byte[] enabled) =>
        match.Hud?.ShowRewardOffer(heading, labels, enabled.Select(flag => flag != 0).ToArray(), choice => RpcId(1, MethodName.ChooseReward, round, stage, choice));

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ChooseReward(int round, int stage, int choice)
    {
        var id = Multiplayer.GetRemoteSenderId();
        if (!SceneManager.Instance.Network.Permit(id, "reward", 15) || match.Phase != MatchPhase.Rewards ||
            !offers.TryGetValue(id, out var offer) || offer.Round != round || stage != (int)offer.Stage ||
            match.GetPlayerCharacter(id) is not { } player || choice < 0) return;
        switch (offer.Stage)
        {
            case Stage.Reward:
                if (choice == 0 && offer.Boons.Length > 0) offer.Stage = Stage.Boon;
                else if (choice == 1 && Candidates(player).outside.Length > 0)
                {
                    RollCards(player, offer);
                    offer.Stage = Stage.Cards;
                }
                else if (choice == 2 && player.Deck.Size >= 9)
                {
                    offer.Cards = player.Deck.Cards.Keys.ToArray();
                    offer.Stage = Stage.Destroy;
                }
                else return;
                Show(player, offer);
                return;
            case Stage.Boon:
                if (choice >= offer.Boons.Length) return;
                var mod = offer.Boons[choice];
                player.StatBlock.AddModifiers(mod);
                if (mod.Stat == StatType.Life) player.HealthComponent.ApplyMod(mod);
                break;
            case Stage.Cards:
                if (choice >= offer.Cards.Length) return;
                offer.Selected = offer.Cards[choice];
                if (!offer.Selected.ApplyEffect(new PlayerContext { player = player })) return;
                offer.Stage = Stage.Copy;
                Show(player, offer);
                return;
            case Stage.Copy:
                if (choice > 1) return;
                if (choice == 1) match.CardSystem.ChangeCopy(player, offer.Selected, true);
                break;
            case Stage.Destroy:
                if (choice >= offer.Cards.Length || player.Deck.Size < 9) return;
                match.CardSystem.ChangeCopy(player, offer.Cards[choice], false);
                break;
        }
        offers.Remove(id);
        RpcId(id, MethodName.CloseOffer);
        Rpc(MethodName.SyncPendingCount, offers.Count);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SyncPendingCount(int count) => match.Hud?.ShowRewardPendingCount(count);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void CloseOffer() => match.Hud?.CloseRewardOffer();

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ShowNotice(string message) => match.Hud?.ShowRewardNotice(message);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ShowArenaRule(string cardId) =>
        match.Hud?.ShowArenaRule(GlobalCardManager.Instance.GetCard(cardId, CardType.RoundReward));
}
