using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Items;

public partial class LifeArmour : Item
{
    private const float LifeIncrease = .125f;
    private StatModifier lifeModifier;

    public LifeArmour() : base(ItemIds.LifeArmourGuid)
    {
        this.DisplayName = "Life Armour";
        this.Description = $"Gain {LifeIncrease:P1} increased maximum life.";
        this.IconPath = "res://Sprites/Items/life_armour.png";
    }

    internal override StatModifier PickModifier =>
        new(InstanceGuid, StatType.Life, StatOp.PercentAdd, ConfigParam("lifeIncrease", LifeIncrease));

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
