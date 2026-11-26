using System;

namespace CardBase.Scripts.Abilities;

public abstract class PassiveStackAbility : Ability
{
    private bool passiveGenerationStarted;

    protected override bool UsesStandardCooldown => false;

    protected PassiveStackAbility(string guid, IEntityComponent creator) : base(guid, creator)
    {
    }

    public override bool Activate()
    {
        return CanManualCast() && ActivateWithoutStack();
    }

    public override void RoundReset()
    {
        PrepareForCardDraw();
    }

    public override void PrepareForCardDraw()
    {
        passiveGenerationStarted = false;
        CurrentCooldown = GetCooldownDuration();
        ClearPassiveStacks();
    }

    public override void ClearAbility()
    {
        ClearPassiveStacks();
    }

    protected override void ProcessPassive(double delta)
    {
        if (!passiveGenerationStarted || !CanCreatePassiveStack())
        {
            return;
        }

        CurrentCooldown = Math.Max(0, CurrentCooldown - delta);
        if (CurrentCooldown > 0)
        {
            return;
        }

        if (CreatePassiveStack())
        {
            CurrentStack = Math.Min(CurrentStack + 1, MaxStack);
        }

        CurrentCooldown = GetCooldownDuration();
    }

    protected virtual bool CanManualCast()
    {
        return false;
    }

    protected virtual bool CanCreatePassiveStack()
    {
        return CurrentStack < MaxStack;
    }

    protected bool ConsumePassiveStack()
    {
        if (CurrentStack <= 0)
        {
            return false;
        }

        CurrentStack--;
        return true;
    }

    protected int ConsumeAllPassiveStacks()
    {
        var stackCount = CurrentStack;
        CurrentStack = 0;
        return stackCount;
    }

    protected virtual void ClearPassiveStacks()
    {
        ConsumeAllPassiveStacks();
    }

    protected abstract bool CreatePassiveStack();

    public override void BeginCombat()
    {
        passiveGenerationStarted = true;
        CurrentCooldown = GetCooldownDuration();
    }
}
