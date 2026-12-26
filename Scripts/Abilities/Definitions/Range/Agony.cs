using System.Collections.Generic;
using CardBase.Scripts.PlayerScripts;
using CardBase.Scripts.Abilities.Buffs;
using Godot;

namespace CardBase.Scripts.Abilities;

public class Agony : ProjectileAbility
{
    private readonly List<Projectile> activeProjectiles = new();
    private readonly List<AbilityVolume> activeAoes = new();

    public Agony(PlayerCharacter creator) : base(AbilityIds.AgnoyAbilitGuid, creator)
    {
    }

    public override void RoundReset()
    {
        CancelRuntimeObjects();
    }

    public override void ClearAbility()
    {
        CancelRuntimeObjects();
    }

    protected override void PostSpawnProjectile(Projectile projectile)
    {
        activeProjectiles.Add(projectile);
    }

    protected override void _onProjectileDestroyed(Vector2 position, Projectile projectile)
    {
        activeProjectiles.Remove(projectile);
    }


    protected override void ApplyUpdate1()
    {
    }

    protected override void ApplyUpdate2()
    {
    }

    private void onHit(IEntityComponent ec, Projectile source)
    {
        if (ec.TryGetComponent<BuffManagerComponent>(out var buffManager))
        {
            ApplyAgony(buffManager, ec, source.CastEffects?.Path, source.Caster);
        }

        if (UpdateCounter != 2) return;
        
        var stats = new AbilityVolumeStats()
        {
            Angle = 360f,
            ActivationTime = ConfigParam("activationTimeWildfire", 1f),
            Radius = ConfigParam("radiusWildfire", 300f),
            AngleOffset = ConfigParam("angleOffsetWildfire", 0f),
            Owner = source.Caster,
            Callbacks = new AbilityVolumeCallbacks
            {
                OnActivation = OnActivation,
                OnDeactivation = (_, aoe) => activeAoes.Remove(aoe),
            },
        };
        ApplyVolumeConfig(stats);
        var aoe = GlobalAbilitySpawner.SpawnAbilityVolume(stats);
        if (aoe != null)
        {
            aoe.InheritCastEffects(source);
            activeAoes.Add(aoe);
        }
    }

    private void OnActivation(List<IEntityComponent> arg1, AbilityVolume arg2)
    {
        foreach (var ec in arg1)
        {
            if (ec.TryGetComponent<BuffManagerComponent>(out var buffManager))
            {
                ApplyAgony(buffManager, ec, arg2.CastEffects?.Path, arg2.Caster);
            }
        }
    }

    private void ApplyAgony(BuffManagerComponent buffManager, IEntityComponent target, Branch path, IEntityComponent caster)
    {
        var stackCount = UpdateCounter >= 1 ? 4 : 1;
        for (var i = 0; i < stackCount; i++)
        {
            buffManager.ApplyBuff(new CardBase.Scripts.Abilities.Buffs.DoTs.Agony(caster, target) { OriginName = DisplayName, Path = path });
        }
    }

    protected override ProjectileRuntime GetProjectileRuntime()
    {
        return CreateProjectileRuntime(onHit);
    }

    protected override ProjectileSpawnRequest GetProjectileSpawnRequest()
    {
        var request = AimedProjectile(
            "res://AnimationRes/Projectile/MagicMissile/MM_LargeViolet.tres",
            ConfigParam("projectileSpeed", 300f),
            ConfigParam("projectileReach", 1200f));
        ApplyProjectileConfig(request);
        return request;
    }

    private void CancelRuntimeObjects()
    {
        foreach (var projectile in new List<Projectile>(activeProjectiles))
        {
            if (GodotObject.IsInstanceValid(projectile))
            {
                projectile.DestroyProjectile();
            }
        }
        activeProjectiles.Clear();

        foreach (var aoe in new List<AbilityVolume>(activeAoes))
        {
            if (GodotObject.IsInstanceValid(aoe))
            {
                aoe.Cancel();
            }
        }
        activeAoes.Clear();
    }
    
    
}
