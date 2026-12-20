using System.Collections.Generic;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class FireSlash : Ability
{
    public FireSlash(PlayerCharacter creator) : base(AbilityIds.FireSlashGuid, creator)
    {
    }

    public override void RoundReset()
    {
        return;
    }

    public override void InternalUse()
    {
        var stats = new AbilityVolumeStats()
        {
            Angle = ConfigParam("angle", 120f),
            ActivationTime = ConfigParam("activationTime", 0.2f),
            Radius = ConfigParam("radius", 160f),
            AngleOffset = ConfigParam("angleOffset", 0f),
            Owner = Caller,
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
                AbilityGuid = arg2.IsMeleeStrike ? GUID : null,
                OriginName = DisplayName,
                Explosion = !arg2.IsMeleeStrike,
                Target = playerCharacter,
                Damages = damageDict,
                Source = Caller,
            };
            var hit = new Hit(arg2, ctx);
            if (playerCharacter.TryGetComponent(out DamageAbleComponent dac))
            {
                dac.ReceiveHit(hit);
            }

            if (UpdateCounter != 2) continue;
            
            var stats = new AbilityVolumeStats()
            {
                Angle = 360f,
                ActivationTime = ConfigParam("activationTimeWildfire", 1f),
                Radius = ConfigParam("radiusWildfire", 300f),
                AngleOffset = ConfigParam("angleOffsetWildfire", 0f),
                Owner = Caller,
                CanAffectOwner = false,
                Callbacks = new AbilityVolumeCallbacks { OnActivation = OnActivation },
            };
            ApplyVolumeConfig(stats);
            if (Caller is PlayerCharacter caster && arg2.CastEffects is { } cast)
                caster.ItemManagerComponent.Wildfire(cast.Path, path =>
                {
                    if (!caster.IsTargetable) return;
                    var blast = GlobalAbilitySpawner.SpawnAbilityVolume(stats);
                    if (blast != null) blast.CastEffects = cast.Fork(path);
                });
        }
    }

    internal const float UpgradedAilmentChance = 0.35f;

    protected override void ApplyUpdate1()
    {
        BaseAilmentChance = UpgradedAilmentChance;
    }

    protected override void ApplyUpdate2()
    {
    }
}
