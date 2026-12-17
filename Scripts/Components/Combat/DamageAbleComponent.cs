using System.Collections.Generic;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts;

public partial class DamageAbleComponent : Component
{
    public List<IHitInterceptor> _HitInterceptors = new();

    public DamageAbleComponent()
    {
        Name = "DamageAbleComponent";
    }

    public bool ReceiveHit(in Hit hit)
    {
        if (!CombatTargeting.ShouldAbilityAffect(hit.Context.Source, hit.Context.Target))
        {
            return false;
        }

        foreach (var interceptor in _HitInterceptors)
        {
            if (interceptor.TryBlock(hit))
            {
                return false;
            }
        }
        if (Aegis.TrySharedGuard(hit)) return false;

        // Measure health actually lost, including mitigation and the overkill cap.
        var context = hit.Context;
        context.Target.TryGetComponent(out HealthComponent health);
        var before = health?.CurrentHealth ?? 0;
        if (health is { IsDead: false } && hit.Source is AbilityVolume { IsMeleeStrike: true }
            && context.Source is PlayerCharacter striker && context.Target is ITeamAffiliation opponent
            && opponent.TeamId != striker.TeamId)
            striker.ItemManagerComponent.DischargeStormSpool(context);
        HitResolver.ApplyDamage(context);
        var damage = before - (health?.CurrentHealth ?? 0);
        if (damage > 0 && !string.IsNullOrEmpty(context.AbilityGuid)
            && hit.Source is AbilityVolume volume && context.Source is PlayerCharacter { IsTargetable: true } attacker
            && context.Target is ITeamAffiliation enemy && enemy.TeamId != attacker.TeamId)
            attacker.ItemManagerComponent.NotifyRewardHit(attacker, volume, context, damage);
        if (hit.Context.ComboTriggered is { } cue)
            CombatCombos.Confirm(hit.Context.Source, hit.Source, cue);
        return true;
    }
}
