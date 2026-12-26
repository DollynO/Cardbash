using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Items;

internal sealed class ScalingItem(string guid) : Item(guid)
{
    internal static readonly Dictionary<string, StatType> Stats = new()
    {
        {"3D5D864A-777A-5989-AB5D-A7A260550900", StatType.GlobalDamage},
        {"985087F2-1855-5C1C-9954-9951541F7A0E", StatType.CritBonus},
        {"17A6A76E-B570-5B5E-8934-DC2185399DF1", StatType.CooldownReduction},
        {"9CE642B0-D02B-5595-A64C-6844A6DDCFD1", StatType.Area},
        {"B650FEF9-109A-55DA-A1CD-13E59E26BA34", StatType.ProjectileSpeed},
        {"7688640C-D949-58E0-AC6F-F8932F79C097", StatType.AilmentDamage},
        {"0AEE73B9-8925-527C-92B5-A2BB3C45DB05", StatType.AilmentDuration},
        {"B9DEE20C-3901-5768-91AF-A3F76E185AED", StatType.Lifesteal},
        {"66BC33FB-6164-5F91-94E4-C3D65DCF8F19", StatType.Healing},
        {"6DE5EA34-811D-50A2-B73C-F0E8DB92CA93", StatType.Regeneration},
        {"00D48559-CD2B-56DB-B1BF-56DCA7AADFF7", StatType.Barrier},
        {"44D9F83D-30B2-5461-B867-D1B4EE724D6A", StatType.Knockback},
        {"9A7B13B4-05F1-508C-A99C-751D0C4EEE28", StatType.ProjectileSize},
        {"9797025C-8173-57FD-9922-13EBC193EA7B", StatType.BuffDuration},
    };

    private StatModifier modifier;
    internal override StatModifier PickModifier => modifier ??= Stats[GUID] == StatType.CooldownReduction
        ? new(InstanceGuid, Stats[GUID], StatOp.PercentMult, -ConfigParam("amount", 0f))
        : new(InstanceGuid, Stats[GUID], StatOp.FlatAdd, ConfigParam("amount", 0f));

    public override void ApplyItem(IEntityComponent target) => ApplyStatItemModifier(target, PickModifier);
    public override void RemoveItem(IEntityComponent target) => RemoveStatItemModifier(target, PickModifier);
}
