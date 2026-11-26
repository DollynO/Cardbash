namespace CardBase.Scripts.Cards;

public partial class AbilityCard : Card
{
    public AbilityCard() : base(CardType.Ability)
    {
    }

    public override bool ApplyEffect(IContext context)
    {
        return context is PlayerContext { player: { } player } && player.AbilityComponent.AddUpdateAbility(EffectGUID);
    }
}
