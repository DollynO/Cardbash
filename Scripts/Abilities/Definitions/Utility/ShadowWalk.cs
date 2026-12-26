using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities.Utility;

public class ShadowWalk : Ability
{
    private Stealth stealth;
    private FastMovement fastMovement = null;

    public ShadowWalk(IEntityComponent creator) : base(AbilityIds.ShadowWalkGuid, creator)
    {
        var events = creator.EventBus.CombatEventBus;
        events.DamageTakeEventHandler += CreatorOnDamageTaken;
        events.AbilityCastedEventHandler += CreatorOnAbilityCasted;
        ((Node)creator).TreeExiting += () =>
        {
            events.DamageTakeEventHandler -= CreatorOnDamageTaken;
            events.AbilityCastedEventHandler -= CreatorOnAbilityCasted;
        };

        fastMovement = new FastMovement(Caller, Caller)
        {
            Duration = ConfigParam("stealthDuration", 5f),
            MovementIncrease = ConfigParam("baseMovementIncrease", .1f)
        };
        stealth = new Stealth(creator, creator)
        {
            Duration = ConfigParam("stealthDuration", 5f)
        };
    }

    private void CreatorOnAbilityCasted(object sender, AbilityEventArgs e)
    {
        if (e.Source != Caller 
            || e.Ability.GUID == AbilityIds.ShadowWalkGuid)
        {
            return;
        }

        removeBuff();
    }

    private void CreatorOnDamageTaken(object sender, DamageEventArgs e)
    {
        if (e.Target != Caller) return;
        
        removeBuff();
    }

    public override void RoundReset()
    {
        return;
    }

    public override void ClearAbility()
    {
        return;
    }

    public override void InternalUse()
    {
        if (Caller.TryGetComponent(out BuffManagerComponent bmc))
        {
            bmc.ApplyBuff(stealth);
            if (fastMovement != null)
            {
                bmc.ApplyBuff(fastMovement);
            }
        }
    }

    
    protected override void ApplyUpdate1()
    {
        fastMovement = new FastMovement(Caller, Caller)
        {
            Duration = ConfigParam("movementDuration", 5f),
            MovementIncrease = ConfigParam("movementIncrease", 0.25f),
        };
    }

    protected override void ApplyUpdate2()
    {
        Caller.EventBus.CombatEventBus.DamageTakeEventHandler -= CreatorOnDamageTaken;
    }

    private void removeBuff()
    {
        stealth.RemainingDuration = 0;
        if (fastMovement != null)
        {
            fastMovement.RemainingDuration = 0;
        }
    }
}
