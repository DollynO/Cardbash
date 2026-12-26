using System;
using CardBase.Scripts.Abilities.Buffs.DoTs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class CorruptedBolt : ProjectileAbility
{
    public CorruptedBolt(PlayerCharacter creator) : base(AbilityIds.CorruptedBoltGuid, creator)
    {
    }

    public override void RoundReset()
    {
        return;
    }


    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
    }

    private void applyCorruption(IEntityComponent ec, Projectile source)
    {
        if (ec.TryGetComponent<BuffManagerComponent>(out var buffManager))
        {
            var corruption = new Corruption(source.Caster, ec)
            {
                OriginName = DisplayName,
                Path = source.CastEffects?.Path,
                ImmediateTick = UpdateCounter >= 1,
                SpreadRadius = UpdateCounter >= 2 ? ConfigParam("contagionRadius", 180f) : 0f,
            };
            buffManager.ApplyBuff(corruption);
            corruption.DeliverInitialTick();
        }
    }

    protected override ProjectileRuntime GetProjectileRuntime()
    {
        return CreateProjectileRuntime(applyCorruption);
    }

    protected override ProjectileSpawnRequest GetProjectileSpawnRequest()
    {
        var request = AimedProjectile(
            "res://AnimationRes/Projectile/L_LargeViolet.tres",
            ConfigParam("projectileSpeed", 300f),
            ConfigParam("projectileReach", 1200f));
        ApplyProjectileConfig(request);
        return request;
    }
}
