using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class DarkEdge : Ability
{
    public DarkEdge(PlayerCharacter creator) : base(AbilityIds.DarkEdgeGuid, creator)
    {
        _hitModifiers.Add(new StackComboHitModifier(this));
    }

    public override void RoundReset()
    {
        return;
    }

    public override void InternalUse()
    {
        var stats = new AbilityVolumeStats()
        {
            Angle = ConfigParam("angle", 160f),
            ActivationTime = ConfigParam("activationTime", 0.8f),
            Radius = ConfigParam("radius", 60f),
            AngleOffset = ConfigParam("angleOffset", 0f),
            Owner = Caller,
            CanAffectOwner = false,
            Callbacks = new AbilityVolumeCallbacks { OnActivation = OnActivation },
        };
        ApplyVolumeConfig(stats);
        GlobalAbilitySpawner.SpawnAbilityVolume(stats);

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
