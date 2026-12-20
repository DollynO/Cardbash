using System;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Items;
using Godot;
using static CardBase.Scripts.Items.Chaos;

namespace CardBase.Scripts;

public partial class ItemManagerComponent
{
    internal void Repeat(AbilityVolumeStats stats, AbilityVolume original, bool melee)
    {
        if (original.CastEffects is not { } cast || Count(SpellOverload) == 0) return;
        var snapshot = stats.Copy();
        if (melee && OwnerPlayer.TryGetComponent(out AimComponent aim))
        {
            snapshot.IsStationary = true;
            snapshot.StationaryPosition = aim.GetCharacterCenterPosition();
            snapshot.Direction = Vector2.FromAngle(aim.GetCharacterCenterPoint().GlobalRotation);
        }
        var repeats = ChaosCatalog.Repeats(Count(SpellOverload));
        for (int i = 1; i <= repeats; i++)
        {
            int repeat = i;
            Schedule(cast.Path, SpellOverload, path =>
            {
                if (!OwnerPlayer.IsTargetable) return;
                var area = OwnerPlayer.Match.AbilitySpawner.SpawnAbilityVolume(snapshot.Copy(), prepared: true);
                if (area == null) return;
                area.IsMeleeStrike = melee;
                area.CastEffects = cast.Fork(path with { Strength = .5f, Repeat = repeat });
            }, .2 * i);
        }
    }

    internal void Volley(Projectile original, Func<ProjectileRuntime> runtime, Action<Projectile> attach)
    {
        if (original.CastEffects is not { } cast) return;
        if (Count(SpellOverload) + Count(Multishot) + Count(RecursiveAmmunition) == 0) return;
        cast.Path.Root.Shots.Add(original);
        var request = original.SpawnRequest.Copy();
        void Fire(Branch path, float angle)
        {
            if (!OwnerPlayer.IsTargetable) return;
            var shot = request.Copy();
            shot.Movement.Direction = shot.Movement.Direction.Rotated(angle);
            var spawned = OwnerPlayer.Match.AbilitySpawner.SpawnProjectile(shot, runtime());
            if (spawned == null) return;
            AttachChild(spawned, cast, path);
            attach(spawned);
        }
        void Fan(Branch branch)
        {
            int pairs = (int)Bonus(Multishot) / 2;
            for (int j = -pairs; j <= pairs; j++)
            {
                if (j == 0) continue;
                float angle = Mathf.DegToRad(10 * j);
                Schedule(branch, Multishot, path => Fire(path, angle));
            }
        }
        Fan(cast.Path);
        var repeats = ChaosCatalog.Repeats(Count(SpellOverload));
        for (int i = 1; i <= repeats; i++)
            Schedule(cast.Path, SpellOverload, path =>
            {
                var repeat = path with { Strength = .5f };
                Fire(repeat, 0);
                Fan(repeat);
            }, .2 * i);
    }

    private static void AttachChild(Projectile shot, AbilityCastEffects cast, Branch path)
    {
        shot.CastEffects = cast.Fork(path);
        foreach (var other in path.Root.Shots)
            if (IsInstanceValid(other) && !other.IsQueuedForDeletion() && shot.GlobalPosition.DistanceSquaredTo(other.GlobalPosition) < 16384)
                shot.AddCollisionExceptionWith(other);
        path.Root.Shots.Add(shot);
    }

    private void Split(Projectile shot, Branch path, float remaining)
    {
        var request = shot.SpawnRequest.Copy();
        request.StartPosition = shot.GlobalPosition;
        request.Movement.Direction = shot.TravelDirection;
        request.Movement.BounceCount = shot.RemainingBounces;
        var deadline = clock + remaining;
        request.Lifetime.Seconds = remaining;
        var runtime = shot.Runtime;
        var cast = shot.CastEffects ?? new AbilityCastEffects();
        foreach (int angle in new[] { -25, 25 })
            Schedule(path, RecursiveAmmunition, child =>
            {
                if (clock >= deadline) return;
                var copy = request.Copy();
                copy.Lifetime.Seconds = (float)(deadline - clock);
                copy.Movement.Direction = copy.Movement.Direction.Rotated(Mathf.DegToRad(angle));
                var spawned = OwnerPlayer.Match.AbilitySpawner.SpawnProjectile(copy, runtime);
                if (spawned != null) AttachChild(spawned, cast, child with { Generation = path.Generation + 1, Strength = path.Strength * .5f });
            }, bounded: true);
    }
}
