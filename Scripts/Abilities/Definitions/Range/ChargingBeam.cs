using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.Abilities.TriggerStrategy;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class ChargingBeam : Ability
{
    private AbilityVolume _ray;
    private float aoeBaseDamage = 20;
    private readonly string castSlowModifierSourceId = System.Guid.NewGuid().ToString("N");
    private bool _isBeamActive;
    private bool _cooldownRunning;
    private float _beamActiveTime;

    protected override bool UsesStandardCooldown => false;

    public ChargingBeam(IEntityComponent creator) : base(AbilityIds.ChargingBeamGuid, creator)
    {
        TriggerStrategy = new BeamTriggerStrategy();
    }

    public override void RoundReset()
    {
        CancelAbility();
    }

    public override void ProcessAbility(float delta)
    {
        if (!_isBeamActive)
        {
            return;
        }

        _beamActiveTime += delta;
        var maxDuration = ConfigParam("maxDuration", 3f);
        if (maxDuration > 0f && _beamActiveTime >= maxDuration)
        {
            ReleaseBeam();
        }
    }

    protected override void ProcessPassive(double delta)
    {
        if (_isBeamActive || CurrentStack >= MaxStack)
        {
            return;
        }

        if (!_cooldownRunning)
        {
            StartCooldown();
        }

        CurrentCooldown -= delta;
        if (CurrentCooldown > 0)
        {
            return;
        }

        CurrentStack++;
        if (CurrentStack < MaxStack)
        {
            StartCooldown();
            return;
        }

        _cooldownRunning = false;
        CurrentCooldown = GetCooldownDuration();
    }

    public override void InternalUse()
    {
        if (_isBeamActive)
        {
            return;
        }

        _isBeamActive = true;
        _beamActiveTime = 0f;
        _cooldownRunning = false;
        CurrentCooldown = 0;
        ApplyCastSlow();

        var rayStats = new AbilityVolumeStats()
        {
            Owner = Caller,
            Anchor = AbilityVolumeAnchor.Owner,
            Shape = AbilityVolumeShape.Rectangle,
            Radius = ConfigParam("rayRange", 400f),
            Width = ConfigParam("rayWidth", 32f),
            ActivationTime = 0f,
            Duration = ConfigParam("maxDuration", 3f),
            TickInterval = ConfigParam("damageTickInterval", 0.5f),
            IsStationary = false,
            CanAffectOwner = false,
            CollisionMask = CombatCollisionLayers.TargetableEntities,
            Callbacks = new AbilityVolumeCallbacks
            {
                OnTick = (entity, delta, _) => onHit(entity, (float)delta),
                OnDestroyed = (_, _) => OnBeamVolumeDestroyed(),
            },
        };

        _ray = GlobalAbilitySpawner.SpawnAbilityVolume(rayStats);
    }

    public void ReleaseBeam()
    {
        if (!_isBeamActive)
        {
            return;
        }

        CancelAbility();
        if (CurrentStack < MaxStack)
        {
            StartCooldown();
        }
    }

    private void onHit(IEntityComponent entityComponent, float delta)
    {
        if (!entityComponent.TryGetComponent(out BuffManagerComponent buffs)
            || !entityComponent.TryGetComponent(out DamageAbleComponent damageable)) return;
        var combo = CombatCombos.Evaluate(GUID, UpdateCounter, buffs);
        var damage = new Damage { DamageNumber = (float)BaseDamage * combo.DamageMultiplier * delta, Type = BaseType };
        var ctx = new HitContext
        {
            AbilityGuid = GUID,
            Periodic = true,
            SuppressAilments = true,
            Damages = new Dictionary<DamageType, Damage> { [damage.Type] = damage },
            Source = Caller,
            Target = entityComponent,
        };
        if (!damageable.ReceiveHit(new Hit(_ray, ctx))) return;

        var before = buffs.GetComboStackCount(CombatCombos.ShockStacks);
        var config = GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, GUID);
        var cap = CombatCombos.BeamShockCap(UpdateCounter, config);
        var ownShock = buffs.GetActiveBuffs<ShockDebuff>().FirstOrDefault(shock => shock.Caller == Caller);
        if (before >= cap)
        {
            if (ownShock is { RemainingDuration: > 0 }) ownShock.RemainingDuration = ownShock.Duration;
            return;
        }

        var shock = new ShockDebuff(Caller, entityComponent);
        var duration = UpdateCounter >= 2 ? ConfigParam("shockDurationTier3", 12f) : shock.Duration;
        (ownShock ?? shock).ConfigureBeamStacks(cap, duration);
        buffs.ApplyBuff(shock);
        if (buffs.GetComboStackCount(CombatCombos.ShockStacks) <= before
            || !CombatCombos.Evaluate(GUID, UpdateCounter, buffs).TriggersBurst) return;

        if (entityComponent is not Node2D target) return;
        var blast = new AbilityVolumeStats
        {
            Radius = ConfigParam("shockAoeRadius", 100f),
            ActivationTime = ConfigParam("shockAoeActivationTime", 0.5f),
            Duration = ConfigParam("shockAoeDuration", 0f),
            IsStationary = true,
            StationaryPosition = target.GlobalPosition,
            Owner = Caller,
            CanAffectOwner = false,
            Callbacks = new AbilityVolumeCallbacks { OnActivation = onAoeActivation },
        };
        ApplyVolumeDamagePreview(blast);
        GlobalAbilitySpawner.SpawnAbilityVolume(blast)?.InheritCastEffects(_ray);
    }

    private void onAoeActivation(List<IEntityComponent> obj, AbilityVolume aoeBase)
    {
        CombatCombos.Confirm(Caller, aoeBase, ComboCue.ShockBurst);
        foreach (var entity in obj)
        {
            var damage = new Damage { Type = BaseType, DamageNumber = ConfigParam("shockAoeDamage", aoeBaseDamage) };
            var hitContext = new HitContext
            {
                Source = Caller,
                Target = entity,
                OriginName = DisplayName,
                Explosion = true,
                SuppressAilments = true,
                Damages = new Dictionary<DamageType, Damage> { [BaseType] = damage }
            };
            var hit = new Hit(aoeBase, hitContext);
            if (entity.TryGetComponent(out DamageAbleComponent dac))
            {
                dac.ReceiveHit(hit);
            }
        }
    }

    protected override void InternalCancel()
    {
        _isBeamActive = false;
        _beamActiveTime = 0f;
        RemoveCastSlow();

        if (_ray != null)
        {
            _ray.DestroyVolume();
            _ray = null;
        }
    }

    private void OnBeamVolumeDestroyed()
    {
        _isBeamActive = false;
        _beamActiveTime = 0f;
        RemoveCastSlow();
        _ray = null;
    }

    private void ApplyCastSlow()
    {
        if (Caller.TryGetComponent<StatblockComponent>(out var statblock))
        {
            var slow = ConfigParam("castMoveSlow", 0.5f);
            statblock.RemoveModifierSource(castSlowModifierSourceId);
            statblock.AddModifiers(new[]
            {
                new StatModifier(
                    castSlowModifierSourceId,
                    StatType.MovementSpeed,
                    StatOp.PercentAdd,
                    -slow),
                new StatModifier(
                    castSlowModifierSourceId,
                    StatType.AimRotationSpeed,
                    StatOp.PercentAdd,
                    -slow),
            });
        }
    }

    private void RemoveCastSlow()
    {
        if (Caller.TryGetComponent<StatblockComponent>(out var statblock))
        {
            statblock.RemoveModifierSource(castSlowModifierSourceId);
        }
    }

    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
    }

    private void StartCooldown()
    {
        _cooldownRunning = true;
        CurrentCooldown = GetCooldownDuration();
    }

    private class BeamTriggerStrategy : ITriggerStrategy
    {
        public void OnKeyJustPressed(Ability ability)
        {
            if (ability.Activate())
            {
                ability.Use();
            }
        }

        public void OnKeyPressed(Ability ability, double delta)
        {
        }

        public void OnKeyReleased(Ability ability)
        {
            if (ability is ChargingBeam chargingBeam)
            {
                chargingBeam.ReleaseBeam();
            }
        }
    }
}
