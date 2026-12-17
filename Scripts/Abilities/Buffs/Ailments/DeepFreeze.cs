namespace CardBase.Scripts.Abilities.Buffs;

internal sealed class DeepFreeze : Buff
{
    internal DeepFreeze(IEntityComponent caller, IEntityComponent target) : base(caller, target)
    {
        DisplayName = "Deep Freeze";
        IconPath = Frost.IconResource;
        Guid = "D16064DE-2994-43B9-A482-8E94C001EF96";
        IsRefreshable = true;
    }

    protected override void InternalOnActivate()
    {
        if (Target.TryGetComponent(out MoveComponent movement)) movement.SetBuffRoot(this, true);
    }

    protected override void InternalOnTick(float delta) { }

    protected override void InternalOnDeactivate()
    {
        if (Target.TryGetComponent(out MoveComponent movement)) movement.SetBuffRoot(this, false);
    }
}
