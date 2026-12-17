using System.Collections.Generic;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class ShatterStrike : Ability
{
    public ShatterStrike(PlayerCharacter creator) : base(AbilityIds.ShatterStrikeGuid, creator)
    {
        _hitModifiers.Add(new StackComboHitModifier(this, OnFrostSpent));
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
        SpawnMeleeStrike(aoeStats);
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

    private void OnFrostSpent(ComboBuff buff, int count, HitContext hit)
    {
        if (UpdateCounter < 1 || hit.Target is not Node2D origin) return;
        if (UpdateCounter >= 2 && count >= ConfigParam("deepFreezeStacks", 4)
            && hit.Target.TryGetComponent(out BuffManagerComponent primaryBuffs))
            primaryBuffs.ApplyBuff(new DeepFreeze(Caller, hit.Target) { Duration = ConfigParam("deepFreezeDuration", .75f) });

        var shards = new AbilityVolumeStats
        {
            Radius = ConfigParam("splinterRadius", 130f),
            ActivationTime = ConfigParam("splinterDelay", .12f),
            IsStationary = true,
            StationaryPosition = origin.GlobalPosition,
            Owner = Caller,
            CanAffectOwner = false,
            Callbacks = new AbilityVolumeCallbacks
            {
                OnActivation = (targets, _) =>
                {
                    foreach (var target in targets)
                        if (target != hit.Target && target.TryGetComponent(out BuffManagerComponent buffs))
                            buffs.ApplyBuff(new Frost(Caller, target));
                },
            },
        };
        ApplyVolumeDamagePreview(shards);
        GlobalAbilitySpawner.SpawnAbilityVolume(shards);
    }

    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
    }
}
