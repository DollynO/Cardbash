using System;
using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Items;

public partial class CritDagger : Item
{
    private const int StatIncrease = 10;
    public CritDagger() : base("166D1A7F-8322-420F-A0A8-EC8DBE9FFA54")
    {
        this.DisplayName = "Crit Dagger";
        this.Description = $"Increase global crit chance by {StatIncrease} %";
        this.IconPath = "res://Sprites/Items/CritDagger.png";
    }

    internal override StatModifier PickModifier =>
        new(InstanceGuid, StatType.CritChance, StatOp.FlatAdd, ConfigParam("statIncrease", StatIncrease));

    public override void ApplyItem(IEntityComponent targetEntity)
    {
        if (targetEntity.TryGetComponent<StatblockComponent>(out var statblock))
        {
            statblock.AddModifiers(PickModifier);
        }
    }

    public override void RemoveItem(IEntityComponent targetEntity)
    {
        if (targetEntity.TryGetComponent<StatblockComponent>(out var statblock))
        {
            statblock.RemoveModifierSource(InstanceGuid);
        }
    }
}
