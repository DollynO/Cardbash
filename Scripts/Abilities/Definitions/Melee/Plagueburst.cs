using System;
using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;
using Godot;
using AgonyDebuff = CardBase.Scripts.Abilities.Buffs.DoTs.Agony;
using CorruptionDebuff = CardBase.Scripts.Abilities.Buffs.DoTs.Corruption;

namespace CardBase.Scripts.Abilities;

public class Plagueburst : Ability
{
    private bool contagionBurstEnabled;

    public Plagueburst(PlayerCharacter creator) : base(AbilityIds.PlagueburstGuid, creator)
    {
        _hitModifiers.Add(new StackComboHitModifier(this, (buff, count, hit) =>
        {
            if (contagionBurstEnabled)
                SpawnContagionBurst(hit.Target, buff == CombatCombos.CorruptionStacks
                    ? typeof(CorruptionDebuff) : typeof(AgonyDebuff), count, hit.Path);
        }));
    }

    private void SpawnContagionBurst(IEntityComponent origin, Type consumedType, int consumedCount, Branch path)
    {
        if (origin is not Node2D originNode)
        {
            return;
        }

        var stats = new AbilityVolumeStats()
        {
            ActivationTime = ConfigParam("contagionActivationTime", 0.05f),
            Radius = ConfigParam("contagionRadius", 90f),
            Duration = 0f,
            Callbacks = new AbilityVolumeCallbacks
            {
                OnActivation = (targets, _) => ApplyContagion(targets, origin, consumedType, consumedCount, path),
            },
            Owner = Caller,
            AbilityGUID = GUID,
            Angle = 360f,
            IsStationary = true,
            StationaryPosition = originNode.GlobalPosition,
            CanAffectOwner = false,
        };
        GlobalAbilitySpawner.SpawnAbilityVolume(stats);
    }

    private void ApplyContagion(List<IEntityComponent> targets, IEntityComponent origin, Type consumedType, int consumedCount, Branch path)
    {
        foreach (var target in targets)
        {
            if (target == origin)
            {
                continue;
            }

            if (!target.TryGetComponent<BuffManagerComponent>(out var buffManager))
            {
                continue;
            }

            if (consumedType == typeof(CorruptionDebuff))
            {
                buffManager.ApplyBuff(new CorruptionDebuff(Caller, target) { OriginName = DisplayName, Path = path });
            }
            else if (consumedType == typeof(AgonyDebuff))
            {
                var stacksToSpread = Math.Min(consumedCount, ConfigParam("contagionAgonyStacks", 2));
                for (var i = 0; i < stacksToSpread; i++)
                {
                    buffManager.ApplyBuff(new AgonyDebuff(Caller, target) { OriginName = DisplayName, Path = path });
                }
            }
        }
    }

    public override void RoundReset()
    {
        return;
    }

    public override void InternalUse()
    {
        var stats = new AbilityVolumeStats()
        {
            ActivationTime = ConfigParam("activationTime", 3f),
            Radius = ConfigParam("radius", 100f),
            Duration = ConfigParam("duration", 0f),
            Callbacks = new AbilityVolumeCallbacks { OnActivation = OnActivation },
            Owner = Caller,
            AbilityGUID = GUID,
            Angle = ConfigParam("angle", 90f),
            CanAffectOwner = false,
        };
        ApplyVolumeConfig(stats);
        SpawnMeleeStrike(stats);
    }

    private void OnActivation(List<IEntityComponent> playersHit, AbilityVolume source)
    {
        if (playersHit.Count > 0)
        {
            foreach (var player in playersHit)
            {
                var damage = new Damage
                {
                    DamageNumber = (float)BaseDamage,
                    AilmentChance = Damage.DEFAULT_AILMENT_CHANGE,
                    Type = BaseType
                };
                var damageDict = new Dictionary<DamageType, Damage> { { damage.Type, damage } };
                var ctx = new HitContext()
                {
                    AbilityGuid = GUID,
                    Source = Caller,
                    Target = player,
                    Damages = damageDict
                };
                var hit = new Hit(source, ctx);
                if (player.TryGetComponent(out DamageAbleComponent dac))
                {
                    dac.ReceiveHit(hit);
                }
            }
        }
    }

    protected override void ApplyUpdate1()
    {
        contagionBurstEnabled = true;
    }

    protected override void ApplyUpdate2()
    {
    }
}
