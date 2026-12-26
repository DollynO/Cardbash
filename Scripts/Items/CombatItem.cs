using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Items;

public sealed class CombatItem : Item
{
    internal CombatItem(string guid) : base(guid)
    {
        ApplyGameplayConfig(GameplayConfigManager.GetEntry(GameplayConfigKind.Item, guid));
    }

    internal override StatModifier PickModifier => null;
    public override void ApplyItem(IEntityComponent target)
    {
        if (GUID == ChaosCatalog.Ids[(int)Chaos.LivingTitan] && target.TryGetComponent(out StatblockComponent stats))
        {
            stats.AddModifiers(new[]
            {
                new StatModifier(InstanceGuid, StatType.Life, StatOp.PercentAdd, Chaos.LivingTitan.Power()),
                new StatModifier(InstanceGuid, StatType.MovementSpeed, StatOp.PercentMult, Chaos.LivingTitan.Param("speed", .6f) - 1)
            });
        }
        RefreshCopies(target);
    }

    public override void RemoveItem(IEntityComponent target)
    {
        if (GUID == ChaosCatalog.Ids[(int)Chaos.LivingTitan] && target.TryGetComponent(out StatblockComponent stats))
            stats.RemoveModifierSource(InstanceGuid);
        RefreshCopies(target);
    }

    private static void RefreshCopies(IEntityComponent target)
    {
        if (target.TryGetComponent(out ItemManagerComponent inventory)) inventory.RefreshCombatItems();
    }

}
