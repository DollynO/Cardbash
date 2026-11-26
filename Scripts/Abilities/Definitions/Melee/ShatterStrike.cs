using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class ShatterStrike : Ability
{
    public ShatterStrike(PlayerCharacter creator) : base(AbilityIds.ShatterStrikeGuid, creator)
    {
        _hitModifiers.Add(new StackComboHitModifier(this));
    }

    public override void RoundReset()
    {
        return;
    }

    public override void InternalUse()
    {
        var aoeStats = new AbilityVolumeStats()
        {
            Angle = ConfigParam("angle", 45f),
            ActivationTime = ConfigParam("activationTime", 0.5f),
            Callbacks = new AbilityVolumeCallbacks
            {
                OnActivation = OnActivation,
            },
            Radius = ConfigParam("radius", 150f),
            AngleOffset = ConfigParam("angleOffset", 0f),
            AbilityGUID = GUID,
            Owner = Caller,
            CanAffectOwner = false
        };
        ApplyVolumeConfig(aoeStats);
        GlobalAbilitySpawner.SpawnAbilityVolume(aoeStats);
    }

    private void OnActivation(List<IEntityComponent> arg1, AbilityVolume arg2)
    {

        foreach (var playerCharacter in arg1)
        {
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
                dac.ReceiveHit(hit);
            }
        }
    }

    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
    }
}
