using System.Collections.Generic;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class IceArrowAbility : ProjectileAbility
{
    public IceArrowAbility(PlayerCharacter creator) : base(AbilityIds.IceArrowGuid, creator)
    {
    }

    protected override ProjectileRuntime GetProjectileRuntime()
    {
        var runtime = CreateProjectileRuntime(OnHit);
        runtime.PierceEntities = true;
        return runtime;
    }

    protected override ProjectileSpawnRequest GetProjectileSpawnRequest()
    {
        var request = AimedProjectile(
            "res://AnimationRes/Projectile/Ice/I_LargeBlue.tres",
            ConfigParam("projectileSpeed", 750f),
            ConfigParam("projectileLifetime", 4f));
        request.Movement.BounceCount = ConfigParam("bounceCount", 3);
        request.Collision.PierceCount = ConfigParam("pierceCount", 1);
        ApplyProjectileConfig(request);
        if (UpdateCounter >= 1) request.Collision.PierceCount += ConfigParam("extraPierce", 1);
        return request;
    }

    private void OnHit(IEntityComponent arg1, Projectile arg2)
    {
        if (arg1.TryGetComponent(out DamageAbleComponent damageAbleComponent))
        {
            var damage = new Damage
            {
                Type = BaseType,
                DamageNumber = (float)BaseDamage,
                AilmentChance = BaseAilmentChance,
            };
            var ctx = new HitContext
            {
                AbilityGuid = GUID,
                Damages = new Dictionary<DamageType, Damage>
                {
                    { damage.Type, damage },
                },
                Source = Caller,
                Target = arg1,
            };
            if (!damageAbleComponent.ReceiveHit(new Hit(arg2, ctx)))
            {
                arg2.DestroyVolume();
                return;
            }
            if (UpdateCounter >= 2)
            {
                if (arg2.HasMeta("ice_arrow_hit") && arg1.TryGetComponent(out BuffManagerComponent buffs))
                    buffs.ApplyBuff(new Frost(Caller, arg1));
                arg2.SetMeta("ice_arrow_hit", true);
            }
        }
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
}
