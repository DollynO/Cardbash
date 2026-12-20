using System.Linq;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities.Buffs.DoTs;

public class Corruption : BaseDoTBuff
{
    internal const string BuffId = "899B90A4-5502-4C87-83C8-003706AC9B03";

    internal bool ImmediateTick { get; init; }
    internal float SpreadRadius { get; init; }
    internal float InheritedDuration { get; init; }
    private bool immediateTickPending;

    internal const float TotalDamage = 30;
    internal const float EffectDuration = 10;

    public Corruption(IEntityComponent caller, IEntityComponent target) : base(caller, target)
    {
        this.Description = ".";
        this.DisplayName = "Corruption";
        this.IconPath = "res://Sprites/SkillIcons/Dark/17_The power_of_darkness.png";
        this.Duration = EffectDuration;
        this.BaseDamage = TotalDamage;
        this.BaseDamageType = DamageType.Darkness;
        this.Guid = BuffId;
        this.BuffType = DamageType.Darkness;
        this.IsStackable = false;
        this.IsRefreshable = false;
    }

    protected override void InternalOnActivate()
    {
        base.InternalOnActivate();
        if (InheritedDuration > 0f) RemainingDuration = InheritedDuration;
        immediateTickPending = ImmediateTick;
    }

    internal void DeliverInitialTick()
    {
        if (!immediateTickPending || dac == null) return;
        immediateTickPending = false;
        // Pay for the immediate tick with the first half second of the duration.
        RemainingDuration -= DotTickInterval;
        ApplyDamageTick(DotTickInterval);
    }

    internal void SpreadOnDeath(PlayerCharacter victim)
    {
        if (SpreadRadius <= 0f || RemainingDuration <= 0f) return;
        var next = victim.Match.GetPlayers().Where(player => player != victim && player != Caller
                    && (Caller is not ITeamAffiliation source || source.TeamId != player.TeamId)
                    && player.IsTargetable && CombatTargeting.ShouldAbilityAffect(Caller, player))
            .Where(player => player.GlobalPosition.DistanceTo(victim.GlobalPosition) <= SpreadRadius)
            .Where(player => !player.BuffManagerComponent.GetActiveBuffs<Corruption>()
                .Any(buff => buff.Caller == Caller && buff.RemainingDuration > 0))
            .OrderBy(player => player.GlobalPosition.DistanceSquaredTo(victim.GlobalPosition)).FirstOrDefault();
        if (next == null) return;
        next.BuffManagerComponent.ApplyBuff(new Corruption(Caller, next)
        {
            OriginName = OriginName,
            Path = Path,
            InheritedDuration = RemainingDuration,
        });
    }
}
