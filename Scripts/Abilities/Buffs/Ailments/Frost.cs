using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Abilities.Buffs;

public class Frost : Buff
{
    internal const string BuffId = "44069072-354D-482A-97BE-C14BABCC8966";
    internal const string IconResource = "res://Sprites/SkillIcons/Snow/2_Frost_Waves.png";
    private StatModifier slow_modifier;
    private float base_reduction = 0.20f;
    private float stack_increase = 0.04f;

    public Frost(IEntityComponent caller, IEntityComponent target) : base(caller, target)
    {
        this.Description = $"Reduces the movement speed of the target by {base_reduction}";
        this.DisplayName = "Frost";
        this.IconPath = IconResource;
        this.Duration = 10;
        this.Guid = BuffId;
        slow_modifier = new StatModifier(System.Guid.NewGuid().ToString("N"), StatType.MovementSpeed, StatOp.PercentAdd, -base_reduction);
        this.IsStackable = true;
        this.MaxStacks = 5;
        this.IsRefreshable = true;
    }

    protected override void InternalOnActivate()
    {

        if (Target.TryGetComponent<StatblockComponent>(out var statBlock))
        {
            statBlock.RemoveModifierSource(slow_modifier.SourceId);
            slow_modifier.Value = -(base_reduction + StackCount * stack_increase);
            statBlock.AddTemporary(slow_modifier);
        }
    }

    protected override void InternalOnTick(float delta)
    {
    }

    protected override void InternalOnDeactivate()
    {
        if (Target.TryGetComponent<StatblockComponent>(out var statBlock))
        {
            statBlock.RemoveModifierSource(slow_modifier.SourceId);
        }
    }
}
