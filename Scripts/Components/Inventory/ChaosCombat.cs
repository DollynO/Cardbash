using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.Items;
using CardBase.Scripts.PlayerScripts;
using Godot;
using static CardBase.Scripts.Items.Chaos;

namespace CardBase.Scripts;

internal sealed class ActionBudget
{
    internal readonly List<Projectile> Shots = new();
    internal static int Capacity => Math.Max(1, (int)GameplayConfigManager.Tune("eventBudget", 512));
    internal int Remaining = Capacity;
    private HashSet<(Chaos, ulong)> spent;
    internal HashSet<(Chaos, ulong)> Spent => spent ??= new();
    internal ulong OriginalAttacker;
    internal string AbilityGuid;
    internal readonly long Id = System.Threading.Interlocked.Increment(ref sequence);
    private static long sequence;
    internal int NextEvent;
    internal string Origin;
    internal static int MaxDepth => (int)GameplayConfigManager.Tune("depth", 8);
}

internal record Branch(ActionBudget Root, int Depth = 0, ulong History = 0, float Strength = 1, int Generation = 0, int Repeat = 0)
{
    internal int EventId, ParentId;
    internal string ItemInstance;
    internal float ProcCoefficient = 1;
    internal Branch() : this(new ActionBudget()) { }
}

public partial class ItemManagerComponent
{
    private PlayerCharacter OwnerPlayer => (PlayerCharacter)Parent;
    private readonly int[] copies = new int[ChaosCatalog.Ids.Length];
    internal int Count(Chaos card) => copies[(int)card];
    internal float Bonus(Chaos card) => Count(card) == 0 ? 0 : Count(card) * card.Power();
    internal float Factor(Chaos card) => Count(card) == 0 ? 1 : MathF.Pow(card.Power(), Count(card));
    internal float Stat(StatType stat) => OwnerPlayer.StatBlock.GetStat(stat);
    private double nextNova, nextSpread, nextWard, nextShock, surgeUntil, nextPulse;
    private float shockDistance;
    internal float AreaFactor => MathF.Sqrt(1 + Stat(StatType.Area));
    internal float LifeFactor => MathF.Pow(GlassCannon.Param("life", .5f), Count(GlassCannon));
    internal float GlobalFactor => 1 + Stat(StatType.GlobalDamage);
    internal float MilestoneFactor => 1 + Milestone.Power.For(OwnerPlayer) +
        (clock < surgeUntil ? Milestone.Surge.For(OwnerPlayer) : 0);
    internal float OffensiveFactor(bool direct) =>
        (1 + Effect("Dawn")) * (1 - Effect("Weaken")) * GlobalFactor * MilestoneFactor * Factor(GlassCannon) * (direct ? Factor(OnePunch) * Factor(MachineGun) : 1);
    internal float Reach => (1 + Milestone.Size.For(OwnerPlayer)) * (1 + .75f * Count(LivingTitan) * Bonus(GiantsReach));
    internal float Recharge => Math.Max(float.Epsilon, Factor(BloodMagic) *
        MathF.Pow(OnePunch.Param("recharge", 2.5f), Count(OnePunch)) * MathF.Pow(MachineGun.Param("recharge", .25f), Count(MachineGun)) /
        (1 + frenzy * Bonus(Frenzy)));
    private int frenzy;
    private double expires, clock;
    private float pain;
    private readonly LinkedList<(double Until, float Amount)> shields = new();
    private readonly List<(double Due, PlayerCharacter Source, float Amount, int Left, Branch Path)> debts = new();
    private readonly PriorityQueue<Action, (double, long)> pending = new();
    internal long Accepted, Deferred, Cycles, DepthLimit, Exhausted;
    internal int Peak;

    internal void RefreshSize()
    {
        var p = OwnerPlayer;
        var size = Vector2.One * (1 + .75f * Count(LivingTitan)) * (1 + Milestone.Size.For(p));
        if (p.TryGetComponent(out VisualComponent visual)) visual.Scale = size;
        p.GetNode<Node2D>("CollisionShape2D").Scale = size;
    }

    private void RefreshChaos()
    {
        var oldRecharge = Recharge;
        var caliber = Count(HighCaliber);
        for (int i = 0; i < copies.Length; i++)
            copies[i] = Multiplayer.IsServer() ? ActiveCopies(ChaosCatalog.Ids[i]) :
                NetItems.Values.Count(item => item.ItemId == ChaosCatalog.Ids[i] && !item.IsDisabled);
        var p = OwnerPlayer;
        if (Multiplayer.IsServer()) BindTriggers();
        RefreshSize();
        if (Multiplayer.IsServer())
        {
            p.HealthComponent.SyncLife(p.StatBlock.GetStat(StatType.Life));
            if (oldRecharge != Recharge)
                foreach (var ability in p.AbilityComponent.Abilities.Values)
                    if (ability.CurrentCooldown > 0) ability.CurrentCooldown *= Recharge / oldRecharge;
            if (caliber != Count(HighCaliber)) p.AbilityComponent.RefreshRewardRecharge(null);
            if (Count(Frenzy) == 0) SetFrenzy(0);
        }
    }

    private void ClearChaos()
    {
        nextNova = nextSpread = nextWard = nextShock = nextPulse = surgeUntil = shockDistance = 0;
        pending.Clear();
        ready.Clear();
        kinetic = trail = 0;
        shields.Clear();
        debts.Clear();
        pain = 0;
        SetFrenzy(0);
        clock = expires = 0;
    }

    internal void Schedule(Branch path, Chaos family, Action<Branch> run, double delay = 0, bool bounded = false)
    {
        Enqueue(path, 1UL << (int)family, run, delay, bounded);
    }

    internal void Wildfire(Branch path, Action<Branch> run) => Enqueue(path, 1UL << 63, run, 0, false);

    private void Enqueue(Branch path, ulong bit, Action<Branch> run, double delay, bool bounded)
    {
        if (!bounded && (path.History & bit) != 0) { Cycles++; return; }
        if (path.Depth >= ActionBudget.MaxDepth) { DepthLimit++; return; }
        if (path.Root.Remaining <= 0) { Exhausted++; return; }
        path.Root.Remaining--;
        var child = path with { ParentId = path.EventId, EventId = ++path.Root.NextEvent, Depth = path.Depth + 1, History = path.History | bit };
        pending.Enqueue(() => run(child), (clock + delay, ++Accepted));
        Peak = Math.Max(Peak, pending.Count);
    }

    private void TickChaos(double delta)
    {
        var p = OwnerPlayer;
        if (p.Match?.Phase != MatchPhase.Combat) return;
        if (p.HealthComponent.IsDead)
        {
            pending.Clear();
            shields.Clear();
            debts.Clear();
            return;
        }
        clock += delta;
        if (clock >= expires && frenzy > 0) SetFrenzy(0);
        while (shields.First is { } grant && grant.Value.Until <= clock) shields.RemoveFirst();
        if (!p.HealthComponent.IsDead)
        {
            for (int i = debts.Count - 1; i >= 0; i--)
            {
                var debt = debts[i];
                if (debt.Due > clock) continue;
                if (--debt.Left == 0) debts.RemoveAt(i);
                else { debt.Due += .5; debts[i] = debt; }
                var hp = p.HealthComponent.CurrentHealth;
                p.HealthComponent.ApplyHitDamage(new Damage { Type = DamageType.True, DamageNumber = debt.Amount },
                    IsInstanceValid(debt.Source) ? debt.Source : null, debt.Path.Root.Origin is { } origin ? $"{origin} · Bleeding" : "Bleeding", debt.Path);
                Lost(hp - p.HealthComponent.CurrentHealth);
                if (p.HealthComponent.IsDead) break;
            }
            if (p.IsTargetable)
            {
                var rate = Bonus(ImmortalFlesh) + Milestone.Regen.For(p);
                var effectiveness = Stat(StatType.Regeneration) + Milestone.Recovery.For(p);
                rate += (rate > 0 ? rate : .01f) * effectiveness;
                if (rate > 0 && (p.HealthComponent.CurrentHealth < p.HealthComponent.MaxHealth ||
                    Count(Overflow) > 0 || Milestone.Overheal.For(p) > 0))
                    p.HealthComponent.ApplyHeal((float)delta * rate * p.HealthComponent.MaxHealth);
                if (clock >= nextWard)
                {
                    nextWard = clock + GameplayConfigManager.Tune("shieldPeriod", 5);
                    Barrier(Stat(StatType.EnergyShield) * Milestone.Ward.For(p));
                    var discharge = Milestone.Discharge.For(p);
                    if (discharge > 0) Pulse(new Branch(), ArcaneConductor, p.GlobalPosition, 140,
                        discharge * Stat(StatType.EnergyShield), DamageType.Lightning);
                }
            }
        }
        // Each inventory gets its own slice so a single volley cannot starve another player.
        var start = Time.GetTicksUsec();
        while (pending.TryPeek(out _, out var key) && key.Item1 <= clock)
        {
            pending.Dequeue()();
            if (Time.GetTicksUsec() - start >= GameplayConfigManager.Tune("queueMicros", 1000))
            {
                if (pending.TryPeek(out _, out var due) && due.Item1 <= clock) Deferred++;
                break;
            }
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ShowFrenzy(int count) => frenzy = count;

    private void SetFrenzy(int count)
    {
        if (frenzy == count) return;
        var previous = Recharge;
        frenzy = count;
        Rpc(MethodName.ShowFrenzy, count);
        foreach (var ability in OwnerPlayer.AbilityComponent.Abilities.Values)
            if (ability.CurrentCooldown > 0) ability.CurrentCooldown *= Recharge / previous;
    }

    internal void Advance(float seconds, int stacks = 0)
    {
        foreach (var a in OwnerPlayer.AbilityComponent.Abilities.Values)
            if (a.CurrentStack < a.MaxStack) a.CurrentCooldown -= seconds + stacks * Bonus(ResidualEnergy) * a.DurationNow;
    }

    private void Lost(float loss)
    {
        if (Count(PainToPower) == 0) return;
        pain += loss;
        if (pain < 10) return;
        Advance(MathF.Floor(pain / 10) * Bonus(PainToPower));
        pain %= 10;
    }

    internal float Defend(float amount, PlayerCharacter attacker, bool direct, Branch path)
    {
        if (effects.Count != 0) amount = GuardDamage(attacker, amount);
        if (direct) amount = Math.Max(0, amount - Bonus(HardenedSkin));
        while (amount > 0 && shields.First is { } grant)
        {
            var shield = grant.Value;
            if (shield.Amount > amount)
            {
                grant.Value = (shield.Until, shield.Amount - amount);
                return 0;
            }
            shields.RemoveFirst();
            amount -= shield.Amount;
            Emit("OnBarrierBroken", path, attacker, shield.Amount);
            if (shields.Count == 0 && Milestone.Break.For(OwnerPlayer) > 0)
                Pulse(path, ArcaneConductor, OwnerPlayer.GlobalPosition, 120,
                    Milestone.Break.For(OwnerPlayer) * Stat(StatType.EnergyShield), DamageType.Lightning);
        }
        if (!direct || amount <= 0 || Count(PetrifiedBlood) == 0) return amount;
        var now = amount * Factor(PetrifiedBlood);
        debts.Add((clock + .5, attacker, (amount - now) / 12, 12, path));
        return now;
    }

    internal void Barrier(float amount, Branch path = null)
    {
        if (amount <= 0) return;
        var capacity = amount * (1 + Stat(StatType.Barrier));
        shields.AddLast((clock + GameplayConfigManager.Tune("barrierSeconds", 5), capacity));
        Emit("OnBarrierCreated", path, amount: capacity);
    }

    internal void Healed(float healed, float extra, Branch path)
    {
        if (healed > 0) Emit("OnHeal", path, amount: healed);
        if (extra > 0)
        {
            Emit("OnOverheal", path, amount: extra);
            Barrier(extra * (Bonus(Overflow) + Milestone.Overheal.For(OwnerPlayer)), path);
            surgeUntil = clock + GameplayConfigManager.Tune("surgeSeconds", 2);
        }
        if (healed > 0 && clock >= nextPulse && Milestone.Pulse.For(OwnerPlayer) > 0)
        {
            nextPulse = clock + GameplayConfigManager.Tune("pulseInterval", 1);
            Pulse(path, BloodNova, OwnerPlayer.GlobalPosition, 140, healed * Milestone.Pulse.For(OwnerPlayer), DamageType.Physical);
        }
        if (healed > 0 && Count(BloodNova) > 0 && clock >= nextNova)
        {
            var legacy = ChaosCatalog.LegacyNova;
            nextNova = clock + (legacy ? 0 : BloodNova.Param("interval", 1));
            Pulse(path, BloodNova, OwnerPlayer.GlobalPosition, BloodNova.Param("radius", 140),
                (legacy ? healed : Stat(StatType.Life)) * Bonus(BloodNova), DamageType.Physical);
        }
    }

    internal void Moved(Vector2 origin)
    {
        if (Count(Aftershock) > 0 && Multiplayer.IsServer())
            Pulse(OwnerPlayer.Match.AbilitySpawner.CurrentCastEffects?.Path ?? new Branch(), Aftershock, origin, 100, Bonus(Aftershock), DamageType.Fire, .3);
    }

    private void Pulse(Branch path, Chaos family, Vector2 position, float radius, float damage, DamageType type, double delay = 0)
    {
        Schedule(path, family, child =>
        {
            var p = OwnerPlayer;
            if (!p.IsTargetable) return;
            p.Match.AbilitySpawner.Pulse(p, position, radius * AreaFactor, type == DamageType.Fire,
                target => Deal(target, child, family, damage, type));
        }, delay);
    }

    private float Deal(PlayerCharacter target, Branch path, Chaos family, float amount, DamageType type, Node source = null, bool inherited = false)
    {
        if (!IsInstanceValid(target) || !target.IsTargetable || !target.TryGetComponent(out DamageAbleComponent receiver)) return 0;
        var hp = target.HealthComponent.CurrentHealth;
        receiver.ReceiveHit(new Hit(source, new HitContext
        {
            Source = OwnerPlayer,
            Target = target,
            Path = path,
            Family = family,
            OriginName = path.Root.Origin,
            EffectName = GameplayConfigManager.GetEntry(GameplayConfigKind.Item, ChaosCatalog.Ids[(int)family])?.DisplayName,
            Inherited = inherited,
            SuppressAilments = !inherited,
            Damages = new() { [type] = new Damage
            {
                Type = type, DamageNumber = amount,
                AilmentChance = inherited ? Stat(StatType.GlobalAilmentChance) : 0
            } }
        }));
        return hp - target.HealthComponent.CurrentHealth;
    }

    private PlayerCharacter Nearest(Vector2 from, float range, HashSet<PlayerCharacter> seen) =>
        OwnerPlayer.Match.GetPlayers().Where(t => t.IsTargetable && t.TeamId != OwnerPlayer.TeamId &&
            !seen.Contains(t) && from.DistanceTo(t.GlobalPosition) <= range)
            .OrderBy(t => from.DistanceSquaredTo(t.GlobalPosition)).FirstOrDefault();

    internal void ExpireDot(PlayerCharacter target, Branch path, float stored)
    {
        Emit("OnAilmentExpired", path, target, stored);
        if (stored > 0 && Count(PlagueEngine) > 0 && OwnerPlayer.Match?.Phase == MatchPhase.Combat)
            Pulse(path, PlagueEngine, target.GlobalPosition, PlagueEngine.Param("radius", 120),
                stored * Bonus(PlagueEngine), DamageType.Poison);
    }

    internal void Spread(HitContext hit, PlayerCharacter victim, DamageType type)
    {
        Emit("OnAilmentApplied", hit.Path, victim, 1, hit);
        if (clock < nextSpread) return;
        var radius = Bonus(AilmentSpread) + Milestone.Spread.For(OwnerPlayer);
        if (radius <= 0 || Nearest(victim.GlobalPosition, radius, new() { victim }) is not { } target) return;
        nextSpread = clock + GameplayConfigManager.Tune("spreadInterval", 1);
        Schedule(hit.Path, AilmentSpread, child =>
        {
            if (IsInstanceValid(target) && target.IsTargetable)
                HitResolver.ApplyDamageTypeAilment(type, 1, new HitContext
                {
                    Source = OwnerPlayer, Target = target, Path = child, OriginName = hit.OriginName
                });
        });
    }

    private void Chain(Branch path, Vector2 from, HashSet<PlayerCharacter> seen, float loss, int left)
    {
        if (left <= 0 || loss <= 0 || Nearest(from, 200, seen) is not { } next) return;
        seen.Add(next);
        Schedule(path, Conductor, child =>
        {
            if (!IsInstanceValid(next) || !next.IsTargetable) return;
            OwnerPlayer.Match.AbilitySpawner.SpawnVisualConnection(new VisualConnectionStats { FromPosition = from, ToPosition = next.GlobalPosition });
            var dealt = Deal(next, child, Conductor, loss * Conductor.Power(), DamageType.Lightning);
            if (dealt > 0) Chain(child, next.GlobalPosition, seen, dealt, left - 1);
        }, bounded: true);
    }

    internal void Contact(HitContext hit, PlayerCharacter victim, float loss)
    {
        var p = OwnerPlayer;
        var path = hit.Path;
        var defender = victim.ItemManagerComponent;
        defender.Lost(loss);
        Emit("OnHit", path, victim, loss, hit);
        Emit("OnDamageDealt", path, victim, loss, hit);
        defender.Emit("OnDamageTaken", path, p, loss, hit);
        if (hit.CriticalTier > 0) Emit("OnCriticalHit", path, victim, loss, hit);
        if (victim.HealthComponent.IsDead) Emit("OnKill", path, victim, loss, hit);
        if (!hit.SonicPulse && hit.Volume is Projectile) Emit("OnProjectileImpact", path, victim, loss, hit);
        if (hit.CriticalTier > 0 && Milestone.Haste.For(p) > 0) Advance(Milestone.Haste.For(p));
        if (defender.clock >= defender.nextShock && Milestone.Retaliate.For(victim) > 0)
        {
            defender.nextShock = defender.clock + GameplayConfigManager.Tune("shockInterval", 2);
            defender.Pulse(path, Thorns, victim.GlobalPosition, 140,
                Milestone.Retaliate.For(victim) * defender.Stat(StatType.Armor), DamageType.Physical);
        }
        var at = victim.GlobalPosition;
        if (hit.Direct)
        {
            var armorBonus = defender.Bonus(Thorns) + Milestone.Reflect.For(victim);
            if (armorBonus > 0 && defender.Stat(StatType.Armor) > 0)
                defender.Schedule(path, Thorns, c => defender.Deal(p, c, Thorns,
                    defender.Stat(StatType.Armor) * armorBonus, DamageType.Physical));
            if (defender.Count(Frenzy) > 0)
            {
                defender.SetFrenzy(Math.Min(5, defender.frenzy + 1));
                defender.expires = defender.clock + 3;
            }
            var reflect = loss * defender.Count(Thorns) * Thorns.Param("reflect", .5f);
            if (reflect > 0) defender.Schedule(path, Thorns, c =>
                defender.Deal(p, c, Thorns, reflect, DamageType.Physical, inherited: true));
        }
        if (!hit.SonicPulse && hit.Volume is Projectile shot)
        {
            if (Count(Conductor) > 0) Chain(path, at, new() { victim }, loss, Count(Conductor));
            if (Count(RecursiveAmmunition) > 0 && !shot.Split && path.Generation < RecursiveAmmunition.Power() + Count(RecursiveAmmunition))
            {
                shot.Split = true;
                var remaining = shot.RemainingReach;
                if (remaining > 0) Split(shot, path, remaining);
            }
        }
        if (hit.Explosion && Count(InfernalCore) > 0 && victim.IsTargetable)
            Schedule(path, InfernalCore, c =>
            {
                if (IsInstanceValid(victim) && victim.IsTargetable)
                    victim.BuffManagerComponent.ApplyBuff(new BurnDebuff(p, victim)
                    {
                        Path = c with { Strength = 1 },
                        Potency = 1 + (Count(InfernalCore) - 1) * InfernalCore.Power(),
                        OriginName = hit.OriginName
                    });
            });
        if (hit.Burning && Count(Flamespit) > 0 && GameplayRandom.Create().NextDouble() < 1 - Factor(Flamespit))
            Schedule(path, Flamespit, c =>
            {
                if (!p.IsTargetable) return;
                var next = Nearest(at, 450, new() { victim });
                var start = next == null ? p.GlobalPosition : at;
                var end = next?.GlobalPosition ?? at;
                var shot = new ProjectileSpawnRequest
                {
                    Caller = p, Native = DamageType.Fire,
                    StartPosition = start,
                    Visual = new() { AnimationPath = "res://AnimationRes/Projectile/L_LargeOrange.tres" },
                    Movement = new() { Speed = 450, Direction = start.DirectionTo(end) },
                    Reach = 1350,
                    Collision = new() { CollisionMask = CombatCollisionLayers.TargetableEntities }
                };
                ApplyFlight(shot);
                var bolt = p.Match.AbilitySpawner.SpawnProjectile(shot, new ProjectileRuntime
                {
                    OnHit = (t, s) =>
                    {
                        if (t is PlayerCharacter enemy && (next == null || enemy != victim)) Deal(enemy, s.CastEffects.Path, Flamespit, 10, DamageType.Fire, s);
                    }
                });
                if (bolt != null)
                {
                    bolt.CastEffects = new() { Path = c with { Strength = 1 } };
                    if (next != null && IsInstanceValid(victim))
                    {
                        bolt.IgnoreTarget = victim;
                        bolt.AddCollisionExceptionWith(victim);
                    }
                }
            });
    }
}
