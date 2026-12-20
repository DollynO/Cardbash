using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;
using CardBase.Scripts.Abilities.Buffs;
using Godot;

namespace CardBase.Scripts.Abilities;

public class ConsecratedSlash : Ability
{
    public ConsecratedSlash(PlayerCharacter creator) : base(AbilityIds.ConsecratedSlashGuid, creator)
    {
    }

    public override void RoundReset()
    {
        return;
    }

    public override void InternalUse()
    {
        var offset = ConfigParam("angleOffset", 0f);
        for (var arc = 0; arc < 4; arc++)
        {
            var stats = new AbilityVolumeStats
            {
                Angle = 45f,
                ActivationTime = .8f,
                Radius = 60f,
                AngleOffset = offset + arc * 90f,
                Owner = Caller,
                AbilityGUID = GUID,
                CanAffectOwner = false,
                Callbacks = new AbilityVolumeCallbacks { OnActivation = OnActivation },
            };
            ApplyVolumeConfig(stats, applyAngleOffset: false);
            if (UpdateCounter >= 1) stats.Angle = Mathf.Min(90f, stats.Angle + ConfigParam("extraArcDegrees", 20f));
            SpawnMeleeStrike(stats);
        }
    }

    private void OnActivation(List<IEntityComponent> arg1, AbilityVolume arg2)
    {

        foreach (var playerCharacter in arg1)
        {
            var cast = arg2.CastEffects;
            if (cast != null && playerCharacter is Node targetNode
                && cast.Spend($"consecrated_{cast.Path.Repeat}_{targetNode.GetInstanceId()}", 1, 1) == 0) continue;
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
            if (playerCharacter.TryGetComponent(out DamageAbleComponent dac) && dac.ReceiveHit(hit)
                && UpdateCounter >= 2 && Caller is PlayerCharacter caster
                && playerCharacter is ITeamAffiliation enemy && enemy.TeamId != caster.TeamId
                && (cast == null || cast.Spend("blessed_guard", 1, 1) > 0))
                GrantBlessedGuard();
        }
    }

    private void GrantBlessedGuard()
    {
        if (Caller is not PlayerCharacter player || !player.Match.TeamSystem.Teams.TryGetValue(player.TeamId, out var team))
            return;
        foreach (var ally in team.Players)
            if (ally.IsTargetable && ally.GlobalPosition.DistanceTo(player.GlobalPosition) <= ConfigParam("guardRadius", 180f))
                ally.BuffManagerComponent.ApplyBuff(new BlessedGuard(player, ally,
                    ConfigParam("guardAbsorption", 10f), ConfigParam("guardDuration", 3f)));
    }

    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
    }
}
