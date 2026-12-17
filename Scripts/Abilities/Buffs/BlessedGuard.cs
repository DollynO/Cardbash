using System;

namespace CardBase.Scripts.Abilities.Buffs;

internal sealed class BlessedGuard : Buff, IHitModifier
{
    private float remainingAbsorption;

    internal BlessedGuard(IEntityComponent caller, IEntityComponent target, float absorption, float duration)
        : base(caller, target)
    {
        DisplayName = "Blessed Guard";
        Guid = "B75A05EC-F62D-4C9D-98A1-ED4DE908EF50";
        IconPath = "res://Sprites/SkillIcons/Holy/15_Holy_Shield.png";
        Duration = duration;
        remainingAbsorption = Math.Max(0, absorption);
    }

    internal void RefreshFrom(BlessedGuard application)
    {
        RemainingDuration = application.Duration;
        remainingAbsorption = application.remainingAbsorption;
    }

    public void ApplyBefore(HitContext hit)
    {
        if (RemainingDuration <= 0 || remainingAbsorption <= 0) return;
        foreach (var damage in hit.Damages.Values)
        {
            var absorbed = Math.Min(remainingAbsorption, Math.Max(0, damage.DamageNumber));
            damage.DamageNumber -= absorbed;
            remainingAbsorption -= absorbed;
            if (absorbed > 0 && damage.DamageNumber == 0) damage.AilmentChance = 0;
            if (remainingAbsorption > 0) continue;
            RemainingDuration = 0;
            break;
        }
    }

    public void ApplyAfter(HitContext hit) { }
    protected override void InternalOnActivate() { }
    protected override void InternalOnTick(float delta) { }
    protected override void InternalOnDeactivate() { }
}
