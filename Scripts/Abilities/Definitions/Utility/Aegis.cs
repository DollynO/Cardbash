using System.Collections.Generic;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class Aegis : PassiveStackAbility, IHitInterceptor
{
    private Ring ring;
    private AbilityVolume detectRing;
    private float ringRadius = 50;
    private List<IEntityComponent> charactersInRange = new();
    private bool isCharInRange => charactersInRange.Count > 0;

    private Color emptyColor = new(0f, 1f, 0f);
    private Color occupiedColor = new(1f, 0f, 0f);

    private Vector2 spriteScale = new(0.2f, 0.2f);
    private string shieldPath = "res://Sprites/SkillIcons/Holy/15_Holy_Shield.png";

    private AegisDamageIncreaseBuff buff;

    public Aegis(IEntityComponent creator) : base(AbilityIds.AegisGuid, creator)
    {
        if (creator != null)
        {
            ringRadius = ConfigParam("ringRadius", ringRadius);
            if (creator.TryGetComponent(out AbilityComponent abilityComponent))
            {
                ring = abilityComponent.RingContainer.AddRing(
                    ringRadius,
                    ConfigParam("ringScale", 0.5f),
                    MaxStack);
            }

            if (creator.TryGetComponent(out DamageAbleComponent dac))
            {
                dac._HitInterceptors.Add(this);
            }

        }
    }

    protected override bool CreatePassiveStack()
    {
        EnsureDetectRing();
        if (ring == null)
        {
            return false;
        }

        var scale = ConfigParam("shieldScale", spriteScale.X);
        ring.AddTextureNode(shieldPath, new Vector2(scale, scale));
        return true;
    }

    private void EnsureDetectRing()
    {
        if (detectRing != null && GodotObject.IsInstanceValid(detectRing))
        {
            return;
        }

        var stats = new AbilityVolumeStats()
        {
            Radius = ConfigParam("ringRadius", ringRadius),
            ActivationTime = ConfigParam("activationTime", 0.1f),
            Duration = ConfigParam("duration", -1f),
            Callbacks = new AbilityVolumeCallbacks
            {
                OnActivation = OnActivation,
                OnEntityEnter = OnPlayerEnter,
                OnEntityExit = OnPlayerExit,
            },
            AbilityGUID = GUID,
            IsStationary = false,
            CanAffectOwner = false,
            Owner = Caller,
        };
        detectRing = GlobalAbilitySpawner.SpawnAbilityVolume(stats);
    }

    private void OnPlayerExit(IEntityComponent arg1, AbilityVolume arg2)
    {
        if (charactersInRange.Contains(arg1))
        {
            charactersInRange.Remove(arg1);
        }

        if (!isCharInRange)
        {
            detectRing?.ChangeFillColor(emptyColor);
        }
    }

    private void OnPlayerEnter(IEntityComponent arg1, AbilityVolume arg2)
    {
        if (!charactersInRange.Contains(arg1))
        {
            charactersInRange.Add(arg1);
        }

        if (isCharInRange)
        {
            detectRing?.ChangeFillColor(occupiedColor);
        }
    }

    private void OnActivation(List<IEntityComponent> arg1, AbilityVolume arg2)
    {
        charactersInRange = arg1;

        if (isCharInRange)
        {
            detectRing?.ChangeFillColor(occupiedColor);
        }
    }

    public override void RoundReset()
    {
        base.RoundReset();
        charactersInRange.Clear();
        CancelDetectRing();
    }

    public override void ClearAbility()
    {
        base.ClearAbility();
        if (Caller != null && Caller.TryGetComponent(out DamageAbleComponent dac))
        {
            dac._HitInterceptors.Remove(this);
        }

        CancelDetectRing();
    }

    protected override bool CanCreatePassiveStack()
    {
        EnsureDetectRing();
        return ring != null && base.CanCreatePassiveStack() && !isCharInRange;
    }

    protected override void ClearPassiveStacks()
    {
        ring?.ClearNodes();
        base.ClearPassiveStacks();
    }

    protected override void ApplyUpdate1()
    {
        buff = new AegisDamageIncreaseBuff(Caller, Caller)
        {
            DamageBonus = ConfigParam("surgeDamageBonus", .1f),
            Duration = ConfigParam("surgeDuration", 3f),
        };
    }

    protected override void ApplyUpdate2()
    {
    }

    public bool TryBlock(in Hit hit)
    {
        if (hit.Source is Projectile && CurrentStack > 0)
        {
            var slotIndex = (ring?.GetStackCount() ?? 0) - 1;
            if (slotIndex >= 0)
            {
                ring.RemoveNodeAtSlot(slotIndex);
            }

            ConsumePassiveStack();
            if (buff != null && Caller.TryGetComponent(out BuffManagerComponent buffManagerComponent))
            {
                buffManagerComponent.ApplyBuff(buff);
            }

            return true;
        }

        return false;
    }

    internal static bool TrySharedGuard(in Hit hit)
    {
        if (hit.Source is not Projectile || hit.Context.Target is not PlayerCharacter ally
            || !ally.Match.TeamSystem.Teams.TryGetValue(ally.TeamId, out var team)) return false;

        foreach (var teammate in team.Players)
        {
            if (teammate == ally || !teammate.IsTargetable) continue;
            foreach (var ability in teammate.AbilityComponent.Abilities.Values)
                if (ability is Aegis { UpdateCounter: >= 2 } aegis
                    && teammate.GlobalPosition.DistanceTo(ally.GlobalPosition) <= aegis.ConfigParam("sharedGuardRadius", 110f)
                    && aegis.TryBlock(hit))
                    return true;
        }
        return false;
    }

    private void CancelDetectRing()
    {
        if (detectRing != null && GodotObject.IsInstanceValid(detectRing))
        {
            detectRing.Cancel();
        }

        detectRing = null;
    }
}
