using System;
using System.Linq;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.Items;
using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Cards;

internal enum RewardEffect
{
    StationaryHealing, Damage, Speed, DamageAndSpeed,
    Health,
    Lifesteal,
    Explosion,
    Recharge,
    DrawWeight,
    Wildfire,
    Overclock,
    SwapOffenseDefense
}

public partial class RewardCard : Card
{
    internal RewardEffect Effect { get; init; }
    internal bool IsChaos => Effect is RewardEffect.Wildfire or RewardEffect.Overclock or RewardEffect.SwapOffenseDefense;
    internal int UnlockRound { get; init; }
    internal bool IsArenaRule => Effect == RewardEffect.SwapOffenseDefense;

    public RewardCard() : base(CardType.RoundReward) { }

    internal static bool TryGetEffect(string behavior, out RewardEffect effect) =>
        Enum.TryParse(behavior, ignoreCase: true, out effect) && Enum.IsDefined(effect);

    internal bool CanOffer(PlayerCharacter player) => Effect switch
    {
        RewardEffect.Recharge => player.AbilityComponent.Abilities.Count > 0,
        RewardEffect.DrawWeight => player.Deck.Cards.Count > 0,
        _ => true
    };

    public override bool ApplyEffect(IContext context)
    {
        if (context is not PlayerContext { player: { } player } || !CanOffer(player)
            || GameplayConfigManager.GetEntry(GameplayConfigKind.Reward, EffectGUID) is not { } entry
            || entry.Enabled == false) return false;

        var item = new RewardItem(this, entry);
        if (Effect == RewardEffect.Recharge)
        {
            var abilities = player.AbilityComponent.Abilities.Values.ToArray();
            var ability = abilities[GameplayRandom.Shared.Next(abilities.Length)];
            item.BindTarget(ability.GUID, ability.DisplayName);
        }
        else if (Effect == RewardEffect.DrawWeight)
        {
            var candidates = player.Deck.Cards.Keys.ToArray();
            var card = candidates[GameplayRandom.Shared.Next(candidates.Length)];
            item.BindTarget(card.EffectGUID, card.DisplayName);
        }

        player.ItemManagerComponent.AddNewItem(item);
        return true;
    }
}
