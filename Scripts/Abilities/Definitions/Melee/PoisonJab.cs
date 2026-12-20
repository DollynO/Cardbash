using System.Collections.Generic;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class PoisonJab : Ability
{
    private bool venomDashEnabled;

    public PoisonJab(PlayerCharacter creator) : base(AbilityIds.PoisonJabGuid, creator)
    {
    }

    public override void RoundReset()
    {
        return;
    }

    public override void InternalUse()
    {
        if (venomDashEnabled
            && Caller.TryGetComponent(out MoveComponent moveComponent)
            && Caller.TryGetComponent(out AimComponent aimComponent))
        {
            if (Caller is PlayerCharacter caster) caster.ItemManagerComponent.Moved(caster.GlobalPosition);
            moveComponent.ForcePull(
                aimComponent.GetProjectileStartPosition(),
                ConfigParam("venomDashStrength", 650f),
                ConfigParam("venomDashDuration", 0.15f));
        }

        var stats = new AbilityVolumeStats()
        {
            Angle = ConfigParam("angle", 120f),
            ActivationTime = ConfigParam("activationTime", 0.8f),
            Radius = ConfigParam("radius", 40f),
            AngleOffset = ConfigParam("angleOffset", 0f),
            Owner = Caller,
            AbilityGUID = GUID,
            CanAffectOwner = false,
            Callbacks = new AbilityVolumeCallbacks { OnActivation = OnActivation },
        };
        ApplyVolumeConfig(stats);
        SpawnMeleeStrike(stats);
    }

    private void OnActivation(List<IEntityComponent> arg1, AbilityVolume arg2)
    {

        foreach (var playerCharacter in arg1)
        {
            playerCharacter.TryGetComponent(out BuffManagerComponent buffManager);
            var canApplyToxicWound = CombatCombos.Evaluate(GUID, UpdateCounter, buffManager).IsActive;
            var damage = new Damage
            {
                DamageNumber = (float)BaseDamage,
                AilmentChance = BaseAilmentChance,
                Type = BaseType
            };
            var damageDict = new Dictionary<DamageType, Damage>()
            {
                { BaseType, damage }
            };
            var ctx = new HitContext()
            {
                AbilityGuid = GUID,
                Target = playerCharacter,
                Damages = damageDict,
                Source = Caller,
            };
            var hit = new Hit(arg2, ctx);
            if (playerCharacter.TryGetComponent(out DamageAbleComponent dac))
            {
                var hitLanded = dac.ReceiveHit(hit);
                if (hitLanded && canApplyToxicWound && CombatTargeting.ShouldAbilityAffect(Caller, playerCharacter))
                {
                    buffManager.ApplyBuff(new ToxicWound(
                        Caller,
                        playerCharacter,
                        ConfigParam("toxicWoundPoisonDamageIncrease", 0.25f),
                        ConfigParam("toxicWoundDuration", 4f)));
                    CombatCombos.Confirm(Caller, arg2, ComboCue.ToxicWound);
                }
            }
        }
    }

    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
        venomDashEnabled = true;
    }
}
