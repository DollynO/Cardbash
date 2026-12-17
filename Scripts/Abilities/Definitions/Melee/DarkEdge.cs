using System;
using System.Collections.Generic;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class DarkEdge : Ability
{
    public DarkEdge(PlayerCharacter creator) : base(AbilityIds.DarkEdgeGuid, creator)
    {
        _hitModifiers.Add(new StackComboHitModifier(this, OnDarknessSpent));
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

    private void OnDarknessSpent(ComboBuff buff, int count, HitContext hit)
    {
        if (UpdateCounter >= 1)
        {
            var cap = Math.Max(0f, ConfigParam("maxRechargeRefund", 1.5f));
            var requested = count * Math.Max(0f, ConfigParam("rechargeRefundPerStack", .25f));
            var refund = hit.CastEffects?.Spend("dark_edge_refund", requested, cap) ?? Math.Min(requested, cap);
            if (refund > 0f && CurrentCooldown > 0.05) CurrentCooldown = Math.Max(.05, CurrentCooldown - refund);
        }

        if (UpdateCounter < 2 || count < ConfigParam("blackoutStacks", 4) || hit.Target is not Node2D origin) return;
        var pulse = new AbilityVolumeStats
        {
            Radius = ConfigParam("blackoutRadius", 140f),
            ActivationTime = ConfigParam("blackoutDelay", .15f),
            IsStationary = true,
            StationaryPosition = origin.GlobalPosition,
            Owner = Caller,
            CanAffectOwner = false,
            Callbacks = new AbilityVolumeCallbacks
            {
                OnActivation = (targets, _) =>
                {
                    foreach (var target in targets)
                        if (target.TryGetComponent(out BuffManagerComponent buffs))
                            buffs.ApplyBuff(new Darkness(Caller, target) { Duration = ConfigParam("blackoutDuration", 2f) });
                },
            },
        };
        ApplyVolumeDamagePreview(pulse);
        GlobalAbilitySpawner.SpawnAbilityVolume(pulse);
    }

    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
    }
}
