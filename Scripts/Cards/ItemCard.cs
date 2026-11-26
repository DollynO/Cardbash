using CardBase.Scripts.Items;

namespace CardBase.Scripts.Cards;

public partial class ItemCard : Card
{
    public ItemCard() : base(CardType.Item)
    {
    }

    public override bool ApplyEffect(IContext context)
    {
        if (context is not PlayerContext { player: { } player } || !player.TryGetComponent(out ItemManagerComponent items)
            || ItemManager.Create(EffectGUID) is not Item item) return false;

        items.AddNewItem(item);
        return true;
    }
}
