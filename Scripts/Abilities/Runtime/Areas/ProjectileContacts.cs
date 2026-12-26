using System;
using System.Linq;
using System.Collections.Generic;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.Items;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public partial class AbilityVolume
{
    internal Ability StrikeAbility;
    internal uint StrikeCancellation;
    internal float StrikePower = 1;
    internal float BaseDurability, SpawnDurability, Durability;
    internal string RemovalReason = "expiry";
    internal IEntityComponent Responsible;
    private bool pulsed;
    private ulong contactFrame = ulong.MaxValue;
    private const string Shots = "combat_projectiles";
    internal float ShotSpeed => stats.Speed;
    private float ShotRadius => stats.Radius * Mathf.Max(Scale.X, Scale.Y);

    private void PrepareContact()
    {
        if (Multiplayer.IsServer())
        {
            AddToGroup(Shots);
            ProcessPhysicsPriority = 1;
        }
    }

    private Vector2 Step(float delta)
    {
        var step = stats.Direction * stats.Speed * delta;
        return stats.Reach > 0 ? step.LimitLength(RemainingReach) : step;
    }

    // Sweep relative motion once per server tick, before any projectile advances.
    private void Intercept(float delta)
    {
        var frame = Engine.GetPhysicsFrames();
        if (contactFrame == frame) return;
        var world = GetWorld2D();
        var shots = GetTree().GetNodesInGroup(Shots).OfType<Projectile>()
            .Where(s => !s.isDestroying && s.GetWorld2D() == world).ToArray();
        // Cache Godot properties before comparing siblings in dense volleys.
        var steps = shots.Select(s => (position: s.GlobalPosition, motion: s.Step(delta), radius: s.ShotRadius, team: s.TeamId)).ToArray();
        var contacts = new List<(float time, int a, int b)>();
        for (int i = 0; i < shots.Length; i++)
        {
            var a = shots[i];
            a.contactFrame = frame;
            if (a.SpawnRequest.Ghost) continue;
            for (int j = 0; j < i; j++)
            {
                var b = shots[j];
                if (b.SpawnRequest.Ghost || steps[i].team >= 0 && steps[i].team == steps[j].team) continue;
                var offset = steps[i].position - steps[j].position;
                var motion = steps[i].motion - steps[j].motion;
                float radius = steps[i].radius + steps[j].radius;
                float c = offset.LengthSquared() - radius * radius;
                float dot = offset.Dot(motion), speed = motion.LengthSquared();
                float disc = dot * dot - speed * c;
                if (c > 0 && (dot >= 0 || disc < 0)) continue;
                float t = c <= 0 ? 0 : (-dot - Mathf.Sqrt(disc)) / speed;
                if (t <= 1) contacts.Add((t, j, i));
            }
        }
        contacts.Sort();
        foreach (var (time, i, j) in contacts)
        {
            var a = shots[i];
            var b = shots[j];
            if (a.isDestroying || b.isDestroying) continue;
            if (time > 0 && (a.Blocked(time * delta) || b.Blocked(time * delta))) continue;
#if TOOLS
            if (a.Caster is PlayerCharacter first && a.CastEffects != null) first.ItemManagerComponent.RecordCast(a.CastEffects.Path).Interceptions++;
            if (b.Caster is PlayerCharacter second && b.CastEffects != null) second.ItemManagerComponent.RecordCast(b.CastEffects.Path).Interceptions++;
#endif
            float diff = a.Durability - b.Durability;
            a.Durability = Mathf.Max(0, diff);
            b.Durability = Mathf.Max(0, -diff);
            if (diff > 0) a.Rpc(MethodName.SyncDurability, a.Durability);
            if (diff < 0) b.Rpc(MethodName.SyncDurability, b.Durability);
            if (diff <= 0) a.RemoveShot("interception", b.Caster);
            if (diff >= 0) b.RemoveShot("interception", a.Caster);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority)]
    private void SyncDurability(float durability) => Durability = durability;

    private bool Blocked(float seconds)
    {
        using var ray = PhysicsRayQueryParameters2D.Create(GlobalPosition, GlobalPosition + Step(seconds),
            CombatCollisionLayers.World | CombatCollisionLayers.Wall);
        return spaceState.IntersectRay(ray).Count != 0;
    }

    internal void RemoveShot(string reason, IEntityComponent actor)
    {
        if (isDestroying) return;
        RemovalReason = reason;
        Responsible = actor;
        if (actor is PlayerCharacter player && reason is "melee" or "interception")
            player.ItemManagerComponent.DestroyedShot();
        DestroyVolume();
    }

    private void Strike()
    {
        if (StrikeAbility == null || Caster is not PlayerCharacter player) return;
        var inv = player.ItemManagerComponent;
        var cast = CastEffects ??= new();
        var aim = Vector2.Down.Rotated(GlobalRotation);
#if TOOLS
        var record = inv.RecordCast(cast.Path);
        if (cast.Spend($"strike:{cast.Path.Repeat}", 1, 1) > 0) record.Strikes++;
#endif
        var points = collisionPoints.ToArray();
        foreach (var shot in GetTree().GetNodesInGroup(Shots).OfType<Projectile>())
        {
            if (shot.isDestroying || IsSameTeam(shot) || shot.GetWorld2D() != GetWorld2D()) continue;
            var center = ToLocal(shot.GlobalPosition);
            if (center.Length() > stats.Radius + shot.ShotRadius) continue;
            bool inside = Geometry2D.IsPointInPolygon(center, points);
            for (int i = 1; !inside && i < points.Length; i++)
                if (points[i-1] != points[i])
                    inside = center.DistanceTo(Geometry2D.GetClosestPointToSegment(center, points[i-1], points[i])) <= shot.ShotRadius;
            if (!inside || cast.Spend($"clear:{cast.Path.Repeat}:{shot.GetInstanceId()}", 1, 1) == 0) continue;
            bool deflect = inv.Bound(Chaos.Deflection, StrikeAbility.GUID);
#if TOOLS
            if (deflect) record.Deflections++;
            else record.Clears++;
#endif
            if (deflect)
                shot.Redirect(player, aim);
            else shot.RemoveShot("melee", player);
        }
        if (inv.Count(Chaos.Shockwave) == 0 || cast.Spend($"wave:{cast.Path.Repeat}", 1, 1) == 0) return;
        var fraction = inv.Bonus(Chaos.Shockwave);
        var fallback = (float)StrikeAbility.BaseDamage * StrikePower;
        var wave = player.Match.AbilitySpawner.SpawnAbilityVolume(new AbilityVolumeStats
        {
            Owner = player, CanAffectOwner = false, StartPosition = GlobalPosition, Direction = aim,
            Speed = Chaos.Shockwave.Param("speed", 550), Reach = Chaos.Shockwave.Param("reach", 450),
            MovementMode = MovementMode.STRAIGHT, Radius = 32, Angle = 360, Duration = -1,
            DestroyOnTerrainCollision = true, BaseDamageType = StrikeAbility.BaseType,
            Callbacks = new() { OnEntityEnter = (target, volume) =>
            {
                if (target is not Node enemy || !target.TryGetComponent(out DamageAbleComponent receiver) ||
                    cast.Spend($"wavehit:{cast.Path.Repeat}:{enemy.GetInstanceId()}", 1, 1) == 0) return;
                // Reuse the first strike packet before armor, including conversions and crits.
                // A miss still sends the configured attack along the aim direction.
                receiver.ReceiveHit(new Hit(volume, new HitContext
                {
                    Source = player, Target = target, OriginName = StrikeAbility.DisplayName, EffectName = "Shockwave",
                    Inherited = cast.StrikePayload != null, PayloadScale = fraction, SuppressAilments = true,
                    Damages = cast.StrikePayload?.ToDictionary(p => p.Key, p => new Damage { Type = p.Key, DamageNumber = p.Value })
                        ?? new() { [StrikeAbility.BaseType] = new Damage { Type = StrikeAbility.BaseType, DamageNumber = fallback } }
                }));
            }}
        }, prepared: true);
        wave?.InheritCastEffects(this);
    }

    private void Redirect(PlayerCharacter player, Vector2 aim)
    {
        var factor = Chaos.Deflection.Power();
        if (!SpawnRequest.Ghost) Durability *= factor;
        var cast = CastEffects ??= new();
        CastEffects = cast.Fork(cast.Path with { Strength = cast.Path.Strength * factor });
        SpawnRequest.Caller = player;
        if (stats.MovementMode == MovementMode.NONE || stats.Speed <= 0)
        {
            // Release a passive shard from the orbit before changing its owner.
            if (SpawnRequest.Ability is OrbitingIceShard shard) shard.Detach((Projectile)this);
            stats.MovementMode = MovementMode.STRAIGHT;
        }
        SpawnRequest.Movement.Direction = aim;
        if (Caster is Node previous) RemoveCollisionExceptionWith(previous);
        AddCollisionExceptionWith(player);
        callerCollisionReady = false;
        entityInPullArea.Clear();
        hitEntities.Clear();
        Rpc(MethodName.SyncRedirect, player.GetPath(), aim, Durability);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true)]
    private void SyncRedirect(NodePath path, Vector2 direction, float remaining)
    {
        Durability = remaining;
        if (GetNodeOrNull<PlayerCharacter>(path) is not { } player) return;
        stats.Owner = player;
        SpawnRequest.Caller = stats.Owner;
        stats.Direction = direction;
        Rotation = direction.Angle();
        Responsible = stats.Owner;
    }

    internal void Sonic()
    {
        if (pulsed || SpawnRequest?.Ability is not { } ability || Caster is not PlayerCharacter player ||
            !ability.HasTag("DamagingProjectile") || player.StatBlock.GetStat(StatType.ProjectileSpeed) <= 0 ||
            stats.Speed < SpawnRequest.Movement.Speed * GameplayConfigManager.Tune("sonicThreshold", 1.5f)) return;
        pulsed = true;
        player.Match.AbilitySpawner.Pulse(player, GlobalPosition, GameplayConfigManager.Tune("sonicRadius", 80), false,
            enemy =>
            {
                if (enemy.TeamId == player.TeamId || !enemy.TryGetComponent(out DamageAbleComponent receiver)) return;
                receiver.ReceiveHit(new Hit(this, new HitContext
                {
                    Source = player, Target = enemy, OriginName = ability.DisplayName, EffectName = "Supersonic",
                    SonicPulse = true, SuppressAilments = true, PayloadScale = GameplayConfigManager.Tune("sonicDamage", .2f),
                    Damages = new() { [ability.BaseType] = new Damage { Type = ability.BaseType, DamageNumber = ability.ProjectileDamage } }
                }));
            });
    }
}
