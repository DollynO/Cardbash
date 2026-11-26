using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Items;

public partial class LifeArmour : Item
{
    private const int StatIncrease = 25;
    private StatModifier lifeModifier;

    public LifeArmour() : base(ItemIds.LifeArmourGuid)
    {
        this.DisplayName = "Life Armour";
        this.Description = $"Increases life by {StatIncrease}";
        this.IconPath = "res://Sprites/Items/life_armour.png";
    }

    internal override StatModifier PickModifier =>
        new(InstanceGuid, StatType.Life, StatOp.FlatAdd, ConfigParam("statIncrease", StatIncrease));

    public override void ApplyItem(IEntityComponent targetEntity)
    {
        var configured = PickModifier;
        lifeModifier ??= configured;
        lifeModifier.Value = configured.Value;

        ApplyStatItemModifier(targetEntity, lifeModifier);
    }

    public override void RemoveItem(IEntityComponent targetEntity) =>
        RemoveStatItemModifier(targetEntity, lifeModifier);
}
