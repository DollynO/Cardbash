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
    private const int CatchupSlots = 2;
    private const int ChaosSlots = 2;
    private sealed record Offer(int Round, RewardCard Card, RewardItem[] Equipped);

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
        var catchupCards = pool.Where(card => !card.IsChaos).ToArray();
        foreach (var player in match.GetPlayers())
        {
            if (winner == null || player.TeamId == winner.TeamId) continue;
            var equipped = player.ItemManagerComponent.Items.OfType<RewardItem>().Where(item => !item.Card.IsChaos).ToArray();
            var eligible = catchupCards.Where(card => card.CanOffer(player) && equipped.All(item => item.GUID != card.EffectGUID)).ToArray();
            if (eligible.Length == 0) continue;

            var card = eligible[Random.Shared.Next(eligible.Length)];
            var replacements = equipped.Length >= CatchupSlots ? equipped : Array.Empty<RewardItem>();
            offers.Add(player.PlayerId, new Offer(round, card, replacements));
        }

        if (!match.Settings.ChaosDraft) return;
        var chaosCards = pool.Where(card => card.IsChaos && round >= card.UnlockRound).ToArray();
        if (chaosCards.Length == 0) return;

        var alternatives = chaosCards.Where(card => card.EffectGUID != lastChaosId).ToArray();
        if (alternatives.Length > 0) chaosCards = alternatives;
        var chaos = chaosCards[Random.Shared.Next(chaosCards.Length)];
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
            RpcId(id, MethodName.RevealOffer, offer.Round, offer.Card.EffectGUID,
                offer.Equipped.Select(item => item.DisplayName).ToArray());
    }

    private void Equip(PlayerCharacter player, RewardCard card, RewardItem replaced = null)
    {
        var inventory = player.ItemManagerComponent;
        if (replaced != null && !inventory.Items.Contains(replaced)) return;
        if (!card.ApplyEffect(new PlayerContext { player = player })) return;
        var equipped = inventory.Items[^1];
        if (replaced != null) inventory.RemoveItem(replaced);
        RpcId(player.PlayerId, MethodName.ShowNotice, $"Catch-up draw · {equipped.DisplayName}");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RevealOffer(int round, string cardId, string[] equipped)
    {
        if (GlobalCardManager.Instance.GetCard(cardId, CardType.RoundReward) is { } card)
            match.Hud.ShowRewardOffer(card, equipped, choice => RpcId(1, MethodName.ChooseReward, round, choice));
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ChooseReward(int round, int choice)
    {
        var id = Multiplayer.GetRemoteSenderId();
        if (!Multiplayer.IsServer() || match.Phase != MatchPhase.Rewards
            || !offers.TryGetValue(id, out var offer) || offer.Round != round
            || choice < -1 || choice >= Math.Max(1, offer.Equipped.Length)
            || match.GetPlayerCharacter(id) is not { } player) return;

        offers.Remove(id);
        if (choice >= 0)
            Equip(player, offer.Card, offer.Equipped.ElementAtOrDefault(choice));
        RpcId(id, MethodName.CloseOffer);
        Rpc(MethodName.SyncPendingCount, offers.Count);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SyncPendingCount(int count) => match.Hud.ShowRewardPendingCount(count);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void CloseOffer() => match.Hud.CloseRewardOffer();

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ShowNotice(string message) => match.Hud.ShowRewardNotice(message);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ShowArenaRule(string cardId) =>
        match.Hud.ShowArenaRule(GlobalCardManager.Instance.GetCard(cardId, CardType.RoundReward));
}
