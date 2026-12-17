using System;
using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities.AOE;

public class Meteor : Ability
{
    // All patches from this caster share the same damage cadence per target.
    private readonly Dictionary<IEntityComponent, ulong> lastScorchTicks = new();

    public Meteor(PlayerCharacter creator) : base(AbilityIds.MeteorGuid, creator)
    {
    }

    protected override void ApplyUpdate1()
    {
        MaxStack += Math.Max(1, ConfigParam("extraMeteorCharges", 2));
    }

    protected override void ApplyUpdate2() { }

    public override void RoundReset() => lastScorchTicks.Clear();

    public override void InternalUse()
    {
        if (!Caller.TryGetComponent(out AimComponent aimComponent)) return;
        var impacts = CurrentStack + 1; // The standard cast already spent one charge.
        CurrentStack = 0;
        var aim = aimComponent.GetPlayerMouesPosition(ConfigParam("range", 600f));
        var map = (Caller as PlayerCharacter)?.Match.GetMapBoundry();
        var spread = ConfigParam("impactSpread", 115f);
        for (var i = 0; i < impacts; i++)
        {
            var offset = i == 0 ? Vector2.Zero : Vector2.FromAngle((i - 1) * Mathf.Tau / (impacts - 1)) * spread;
            var position = aim + offset;
            if (map is { } bounds) position = position.Clamp(bounds.Position, bounds.End);
            var stats = new AbilityVolumeStats
            {
                ActivationTime = 1f,
                Radius = 70f,
                Callbacks = new AbilityVolumeCallbacks
                {
                    OnActivation = OnActivation,
                    OnTick = UpdateCounter >= 2 ? OnScorchTick : null,
                },
                Owner = Caller,
                CanAffectOwner = false,
                AbilityGUID = GUID,
                StationaryPosition = position,
                IsStationary = true,
            };
            ApplyVolumeConfig(stats);
            if (UpdateCounter >= 2) stats.Duration = ConfigParam("scorchDuration", 2.5f);
            GlobalAbilitySpawner.SpawnAbilityVolume(stats);
        }
    }

    private void OnActivation(List<IEntityComponent> targets, AbilityVolume source)
    {
        foreach (var target in targets)
            DealDamage(target, source, (float)BaseDamage, scorch: false);
    }

    private void OnScorchTick(IEntityComponent target, double delta, AbilityVolume source)
    {
        var now = Time.GetTicksMsec();
        if (lastScorchTicks.TryGetValue(target, out var previous) && now - previous + 20 < delta * 1000) return;
        lastScorchTicks[target] = now;
        DealDamage(target, source, ConfigParam("scorchDamagePerSecond", 8f) * (float)delta, scorch: true);
    }

    private void DealDamage(IEntityComponent target, AbilityVolume source, float amount, bool scorch)
    {
        if (!target.TryGetComponent(out DamageAbleComponent damageable)) return;
        var damage = new Damage
        {
            DamageNumber = amount,
            AilmentChance = scorch ? 0f : BaseAilmentChance,
            Type = BaseType,
        };
        var hit = new HitContext
        {
            AbilityGuid = scorch ? null : GUID,
            OriginName = DisplayName,
            EffectName = scorch ? "Scorched Ground" : null,
            SuppressAilments = scorch,
            Source = Caller,
            Target = target,
            Damages = new Dictionary<DamageType, Damage> { [BaseType] = damage }
        };
        damageable.ReceiveHit(new Hit(source, hit));
    }
}
