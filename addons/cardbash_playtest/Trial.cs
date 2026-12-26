#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CardBase.Scripts;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Playtesting;

public partial class PlaytestBridge
{
    private CombatBot bot, companion;
    private Intent[] playback;
    private readonly List<Intent> inputs = new();
    private readonly List<object> samples = new(), hits = new();
    private readonly List<object> effects = new();
    private int elapsed, budget, holdUntil;
    private static void Effect(object value)
    {
        if (_active.effects.Count >= 2048) _active.overflow = true;
        else _active.effects.Add(value);
    }

    internal static void RecordGuard(IEntityComponent source, IEntityComponent target, string kind, float amount)
    {
        if (_active?.bot != null && _active.Multiplayer.IsServer() && source is PlayerCharacter owner && target is PlayerCharacter ally)
            Effect(new { tick = _active.elapsed, kind, actor = owner.PlayerId, target = ally.PlayerId, amount });
    }

    internal static void RecordHealing(PlayerCharacter target, float raw, float useful, Branch path)
    {
        if (_active?.bot != null && _active.Multiplayer.IsServer())
            Effect(new { tick = _active.elapsed, kind = "heal", target = target.PlayerId, raw, useful, cast = path?.Root.Id });
    }

    internal static void RecordUse(PlayerCharacter owner, string guid, Branch path)
    {
        if (_active?.bot != null && _active.Multiplayer.IsServer())
            Effect(new { tick = _active.elapsed, kind = "cast", actor = owner.PlayerId, guid, cast = path.Root.Id });
    }

    internal static void RecordMend(PlayerCharacter owner, PlayerCharacter target, string guid, Branch path, float before)
    {
        if (_active?.bot != null && _active.Multiplayer.IsServer())
            Effect(new { tick = _active.elapsed, kind = "mend", actor = owner.PlayerId, target = target.PlayerId,
                guid, cast = path?.Root.Id, useful = target.HealthComponent.CurrentHealth - before });
    }

    private readonly List<object> decisions = new();
    private bool overflow, channel, diagnose, charged;
    private string heldSlot;

    private object BeginTrial(JsonElement args)
    {
        Require(Game?.Phase == MatchPhase.Combat && bot == null && Engine.PhysicsTicksPerSecond == 60, "Expected idle combat at 60 Hz.");
        int ticks = Integer(args, "ticks", 0, 1, 10800);
        playback = args.TryGetProperty("inputs", out var data) ? data.Deserialize<Intent[]>() : null;
        Require(playback == null || playback.Length <= 900, "Replay too long.");
        var family = Text(args, "family");
        channel = family == "channel";
        int policySeed = args.GetProperty("seed").GetInt32();
        bool burst = args.GetProperty("burst").GetBoolean();
        companion = args.TryGetProperty("secondary", out var second)
            ? new CombatBot(Text(args,"profile"), Text(second,"family"), policySeed, burst,
                second.GetProperty("speed").GetSingle(), second.GetProperty("reach").GetSingle()) : null;
        charged = args.TryGetProperty("charged", out var charge) && charge.GetBoolean();
        bot = new CombatBot(Text(args,"profile"), family, policySeed, burst, args.TryGetProperty("speed", out var speed) ? speed.GetSingle() : 360,
            args.TryGetProperty("reach", out var reach) ? reach.GetSingle() : 900);
        if (args.TryGetProperty("gameplay_seed", out var seed))
        {
            GameplayRandom.Episode = new Random(seed.GetInt32());
            GD.Seed(seed.GetUInt32());
        }
        diagnose = args.TryGetProperty("trace", out var trace) && trace.GetBoolean();
        decisions.Clear();
        inputs.Clear();
        samples.Clear();
        hits.Clear();
        effects.Clear();
        holdUntil = 0;
        overflow = false;
        elapsed = 0;
        budget = ticks;
        return true;
    }

    internal static void RecordLoss(PlayerCharacter source, PlayerCharacter victim, Branch path, float raw, float loss)
    {
        var bridge = _active;
        if (bridge?.bot == null || !bridge.Multiplayer.IsServer()) return;
        if (bridge.hits.Count >= 4096) { bridge.overflow = true; return; }
        bridge.hits.Add(new { tick = bridge.elapsed, actor = source?.PlayerId, target = victim.PlayerId,
            cast = path?.Root.Id, ability = path?.Root.Origin, guid = path?.Root.AbilityGuid,
            parent = path?.ParentId, item = path?.ItemInstance, raw, loss, lethal = victim.HealthComponent.IsDead });
    }

    private void TrialTick()
    {
        if (bot == null) return;
        if (elapsed >= budget || Game?.Phase != MatchPhase.Combat)
        {
            ReleaseActions();
            _aimPosition = null;
            bot = null;
            return;
        }
        var self = Game.GetPlayerCharacter(Multiplayer.GetUniqueId());
        if (elapsed % 6 == 0 && Multiplayer.IsServer())
            samples.Add(new { tick = elapsed, players = Game.GetPlayers().Select(p => new {
                id = p.PlayerId, x = p.GlobalPosition.X, y = p.GlobalPosition.Y, hp = p.HealthComponent.CurrentHealth,
                stacks = p.AbilityComponent.Abilities.Values.FirstOrDefault()?.CurrentStack }).ToArray() });
        if (self == null || !self.IsTargetable)
        {
            ReleaseActions();
            if (elapsed % 12 == 0) inputs.Add(default);
        }
        else if (elapsed % 12 == 0)
        {
            var target = Game.GetPlayers().Where(p => p.TeamId != self.TeamId && p.IsTargetable && p.Modulate.A > 0 && p.IsVisibleInTree())
                .OrderBy(p => p.GlobalPosition.DistanceSquaredTo(self.GlobalPosition)).ThenBy(p => p.PlayerName).FirstOrDefault();
            var ally = Game.GetPlayers().Where(p => p.TeamId == self.TeamId && p.IsTargetable &&
                    p.Modulate.A > 0 && p.GlobalPosition.DistanceTo(self.GlobalPosition) <= 750)
                .OrderByDescending(p => p.HealthComponent.MaxHealth - p.HealthComponent.CurrentHealth)
                .ThenBy(p => p == self).ThenBy(p => p.PlayerName).FirstOrDefault();
            float? Charges(int index) => Multiplayer.IsServer()
                ? self.AbilityComponent.Abilities.GetValueOrDefault(index)?.CurrentStack
                : self.AbilityComponent.GetNetAbility(index)?.Stacks.X;
            Intent action = playback?.ElementAtOrDefault(elapsed / 12) ?? default;
            if (playback == null && target != null)
            {
                bool available = elapsed >= holdUntil && self.AbilityComponent.GetSharedCooldown().X <= 0;
                Sight Observe(float charges) => new(self.GlobalPosition, target.GlobalPosition,
                    target.Velocity, available && charges > 0,
                    self.HealthComponent.CurrentHealth / self.HealthComponent.MaxHealth, ally?.GlobalPosition,
                    ally == null ? 0 : ally.HealthComponent.MaxHealth - ally.HealthComponent.CurrentHealth, charges);
                action = bot.Decide(Observe(Charges(0) ?? 0), elapsed);
                if (companion != null)
                {
                    var backup = companion.Decide(Observe(Charges(1) ?? 0), elapsed);
                    if (!bot.Pending && !action.Fire && backup.Fire)
                        action = action with { Fire = true, Secondary = true, AimX = backup.AimX, AimY = backup.AimY };
                }
                var shots = Game.AbilitySpawner.SpawnRoot.GetChildren().OfType<Projectile>()
                    .Where(p => p.IsVisibleInTree() && p.Caster is PlayerCharacter other && other.TeamId != self.TeamId
                        && p.GlobalPosition.DistanceTo(self.GlobalPosition) < 400)
                    .Select(p => new Threat(p.GlobalPosition - self.GlobalPosition, p.TravelDirection * p.ShotSpeed)).ToArray();
                var area = Game.Arena;
                action = bot.Steer(action, shots, move => Game.HasArenaFloor(self.GlobalPosition + move) &&
                    !self.TestMove(self.GlobalTransform, move) &&
                    (area?.HasDamageZone != true || (self.GlobalPosition + move).DistanceTo(area.CurrentCenter) < area.CurrentRadius));
            }
            if (diagnose && playback == null && target != null)
                decisions.Add(new { tick = elapsed, target = target.PlayerId, ally = ally?.PlayerId,
                    bot.Attack, bot.Heal, bot.Approach, bot.MovementRisk });
            inputs.Add(action);
            foreach (var held in _heldActions.ToArray())
                if (held != heldSlot || elapsed >= holdUntil) SetAction(held, false);
            _aimPosition = new Vector2(action.AimX, action.AimY);
            _aimInWorldSpace = true;
            if (action.X != 0) SetAction(action.X > 0 ? "MoveRight" : "MoveLeft", true);
            if (action.Y != 0) SetAction(action.Y > 0 ? "MoveDown" : "MoveUp", true);
            if (action.Fire && elapsed >= holdUntil)
            {
                heldSlot = action.Secondary ? "Ability2" : "Ability1";
                holdUntil = elapsed + (action.Secondary ? 3 : channel ? 90 : charged ? 60 : 3);
                SetAction(heldSlot, true);
            }
        }
        else if (elapsed >= holdUntil && _heldActions.Contains(heldSlot)) SetAction(heldSlot, false);
        elapsed++;
    }
}
#endif
