using System;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public class GrapplingHookAbility : ProjectileAbility
{
    protected override bool OffensiveVolley => false;
    public GrapplingHookAbility(PlayerCharacter creator) : base(AbilityIds.GrapplingHookGuid, creator)
    {
    }


    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
    }

    public override void RoundReset()
    {
        return;
    }

    public override void InternalUse()
    {
        base.InternalUse();
        if (Caller.TryGetComponent(out MoveComponent moveComponent))
        {
            moveComponent.ApplyRoot();
        }
    }

    protected override void _onProjectileDestroyed(Vector2 position, Projectile projectile)
    {
        if (Caller.TryGetComponent(out MoveComponent moveComponent))
        {
            moveComponent.RemoveRoot();
        }
    }



    protected override ProjectileSpawnRequest GetProjectileSpawnRequest()
    {
        var request = AimedProjectile(
            string.Empty, // The hook scene supplies its own animated sprite.
            ConfigParam("projectileSpeed", 500f),
            ConfigParam("projectileReach", 2000f));
        request.Visual.ScenePath = "res://Scenes/Projectiles/GrapplingProjectile.tscn";
        ApplyProjectileConfig(request);
        return request;
    }
}
