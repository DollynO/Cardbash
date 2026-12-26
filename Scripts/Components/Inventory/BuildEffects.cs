using System;
using System.Linq;
using System.Collections.Generic;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.Items;
using CardBase.Scripts.PlayerScripts;
using static CardBase.Scripts.Items.Chaos;

namespace CardBase.Scripts;

public partial class ItemManagerComponent
{
    private float kinetic, trail;
    private readonly Dictionary<Chaos, double> ready = new();
    internal float SpeedFactor => (1 + RageStacks * Bonus(Rage)) * MathF.Pow(Juggernaut.Param("speed", .7f), Count(Juggernaut));
    internal float NormalHitFactor => MathF.Pow(UnstablePower.Param("normal", .6f), Count(UnstablePower));

    internal void PayLife(string ability)
    {
        if (Count(BloodMagic) == 0) return;
        var health = OwnerPlayer.HealthComponent;
        health.ApplyHitDamage(new Damage
        {
            Type = DamageType.True,
            DamageNumber = health.MaxHealth * Count(BloodMagic) * BloodMagic.Param("cost", .08f)
        }, OwnerPlayer, ability + " · Blood Magic", new Branch());
    }

    private void TravelEffects(float distance)
    {
        if (!Multiplayer.IsServer() || OwnerPlayer.Match?.Phase != MatchPhase.Combat) return;
        Emit("OnMovementDistance", amount: distance);
        if (Count(KineticImpact) > 0) kinetic += distance;
        var p = OwnerPlayer;
        if (Milestone.Shockwave.For(p) > 0)
        {
            shockDistance += distance;
            if (shockDistance >= GameplayConfigManager.Tune("shockStep", 120))
            {
                shockDistance = 0;
                Pulse(new Branch(), Aftershock, p.GlobalPosition, 120,
                    Milestone.Shockwave.For(p) * Stat(StatType.Life), DamageType.Physical);
            }
        }
        if (Count(MovementTrails) == 0 && Milestone.Trail.For(p) == 0) return;
        trail += distance;
        var step = Math.Max(1, Count(MovementTrails) > 0 ? MovementTrails.Param("distance", 60) : GameplayConfigManager.Tune("trailStep", 60));
        if (trail < step) return;
        trail %= step;
        if (Milestone.Afterimage.For(p) > 0)
            Pulse(new Branch(), Aftershock, p.GlobalPosition, 80, Milestone.Afterimage.For(p), DamageType.Fire, .3);
        if (Milestone.Contact.For(p) > 0)
            Pulse(new Branch(), KineticImpact, p.GlobalPosition, 35, Milestone.Contact.For(p), DamageType.Physical);
        Pulse(new Branch(), MovementTrails, OwnerPlayer.GlobalPosition, MovementTrails.Param("radius", 70),
            Bonus(MovementTrails) + Milestone.Trail.For(p), DamageType.Fire);
    }

    internal float MissingLifeFactor
    {
        get
        {
            var hp = OwnerPlayer.HealthComponent;
            return 1 + Bonus(Hemomancer) * (1 - hp.CurrentHealth / Math.Max(1, hp.MaxHealth));
        }
    }

    internal float BuildHit(HitContext hit)
    {
        void Add(DamageType type, float amount)
        {
            if (amount <= 0) return;
            if (!hit.Damages.TryGetValue(type, out var packet))
                hit.Damages[type] = packet = new Damage { Type = type };
            packet.DamageNumber += amount;
        }

        var factor = MissingLifeFactor;
        if (!hit.Direct) return factor;
        Add(DamageType.Physical, Stat(StatType.Armor) * Milestone.Physical.For(OwnerPlayer));
        if (hit.Volume?.IsMeleeStrike == true) Add(DamageType.Physical, Stat(StatType.Armor) * Bonus(LivingFortress));
        Add(DamageType.Lightning, Stat(StatType.EnergyShield) * Bonus(ArcaneConductor));
        if (Count(KineticImpact) > 0 && kinetic >= KineticImpact.Param("distance", 100))
        {
            kinetic = 0;
            Add(DamageType.Physical, Stat(StatType.MovementSpeed) * Bonus(KineticImpact));
        }
        return factor;
    }

    // Bind only equipped effects. Tags name events independently of the card GUID.
    private readonly Dictionary<string, List<(Chaos Card, GameplayConfigEntry Config, string Instance)>> listeners = new();

    private void BindTriggers()
    {
        listeners.Clear();
        for (var index = 0; index < copies.Length; index++)
        {
            if (copies[index] == 0) continue;
            var config = GameplayConfigManager.GetEntry(GameplayConfigKind.Item, ChaosCatalog.Ids[index]);
            if (config?.Behavior != "reaction" || config.Tags == null) continue;
            foreach (var tag in config.Tags)
            {
                if (tag?.StartsWith("On", StringComparison.Ordinal) != true) continue;
                if (!listeners.TryGetValue(tag, out var rules)) listeners[tag] = rules = new();
                var item = Items.First(i => i.GUID == ChaosCatalog.Ids[index] && !i.IsDisabled);
                rules.Add(((Chaos)index, config, item.InstanceGuid));
            }
        }
    }

    internal void Emit(string trigger, Branch path = null, PlayerCharacter victim = null, float amount = 0,
        HitContext hit = null)
    {
        if (!listeners.TryGetValue(trigger, out var rules) || !Multiplayer.IsServer()) return;
        path ??= new Branch();
        var p = OwnerPlayer;
        var targetId = (victim ?? p).GetInstanceId();
        foreach (var (card, config, instance) in rules)
        {
            var recursive = config.GetParam("recursive", 0) > 0;
            if (ready.GetValueOrDefault(card) > clock) continue;
            if (!recursive && (path.History & (1UL << (int)card)) != 0)
            {
                Cycles++;
                continue;
            }
            if (config.GetParam("direct", 0) > 0 && hit?.Direct != true) continue;
            var basis = (int)config.GetParam("basis", 0);
            var source = basis switch
            {
                1 => hit?.PreMitigation ?? 0,
                2 => hit?.Damages.Values.Sum(d => d.DamageNumber) ?? 0,
                3 => Stat(StatType.Life),
                4 => Stat(StatType.Armor),
                5 => Stat(StatType.EnergyShield),
                6 => 1,
                _ => amount
            };
            var proc = config.GetParam("proc", 1);
            var value = source * Bonus(card) * proc;
            if (!(value > 0) || !float.IsFinite(value)) continue;
            var policy = config.GetParam("policy", 0);
            var key = (card, policy == 1 ? targetId : 0UL);
            if (policy > 0 && path.Root.Spent.Contains(key)) continue;
            var chance = config.GetParam("chance", 1);
            if (chance < 1 && GameplayRandom.Create().NextDouble() >= chance) continue;
            if (policy > 0) path.Root.Spent.Add(key);
            ready[card] = clock + config.GetParam("interval", 0);
            var position = config.GetParam("self", 0) > 0 ? p.GlobalPosition : (victim ?? p).GlobalPosition;
            var radius = config.GetParam("radius", 100) * AreaFactor;
            var type = (DamageType)(int)config.GetParam("element", (int)DamageType.Fire);
            var inherited = config.GetParam("inherit", basis is 1 or 2 ? 1 : 0) > 0;
            Schedule(path, card, child =>
            {
                if (!p.IsTargetable || Count(card) == 0) return;
                child.ItemInstance = instance;
                child.ProcCoefficient = proc;
                switch ((int)config.GetParam("action", 0))
                {
                    case 1: Barrier(value, child); break;
                    case 2: Advance(value); break;
                    case 3: p.HealthComponent.Heal(value, child); break;
                    default:
                        p.Match.AbilitySpawner.Pulse(p, position, radius, type == DamageType.Fire,
                            target => Deal(target, child, card, value, type, inherited: inherited));
                        break;
                }
            }, config.GetParam("delay", 0), recursive);
        }
    }
}
