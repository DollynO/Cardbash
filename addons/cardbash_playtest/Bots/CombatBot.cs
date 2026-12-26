#if TOOLS
using System;
using Godot;

namespace CardBase.Playtesting;

internal readonly record struct Threat(Vector2 Offset, Vector2 Velocity);
internal readonly record struct Intent(int X, int Y, float AimX, float AimY, bool Fire, bool Secondary = false);
internal readonly record struct Sight(Vector2 Position, Vector2 Target, Vector2 Velocity, bool Ready, float Health, Vector2? Ally, float Missing, float Charges);

internal sealed class CombatBot(string profile, string family, int seed, bool burst, float speed, float reach)
{
    private readonly Random random = new(seed);
    private int direction;
    private int readyAt = -1;
    internal bool Pending { get; private set; }
    internal float Approach { get; private set; }
    internal float MovementRisk { get; private set; }
    internal float Attack { get; private set; }
    internal float Heal { get; private set; }

    // Penalize predicted overlap over the next 0.4 seconds. Prefer the
    // requested movement on ties, then staying still, then either sidestep.
    internal Intent Steer(Intent intent, Threat[] shots, Func<Vector2, bool> clear)
    {
        if (profile is "scripted" or "stationary" || intent == default) return intent;
        var preferred = new Vector2(intent.X, intent.Y);
        var side = shots.Length > 0 ? shots[0].Velocity.Normalized().Orthogonal() : preferred.Orthogonal();
        var best = Vector2.Zero;
        float minimum = float.PositiveInfinity;
        foreach (var move in new[] { preferred, Vector2.Zero, side, -side })
        {
            var step = move.Round().Normalized();
            if (step != Vector2.Zero && !clear(step * 30)) continue;
            float risk = move == preferred ? 0 : .15f;
            foreach (var shot in shots)
            {
                var relative = shot.Velocity - step * 150;
                float speed = relative.LengthSquared();
                float t = speed < .001f ? 0 : Math.Clamp(-shot.Offset.Dot(relative) / speed, 0, .4f);
                risk += Math.Max(0, 1 - (shot.Offset + relative * t).Length() / 40);
            }
            if (risk >= minimum) continue;
            best = move.Round();
            minimum = risk;
        }
        MovementRisk = float.IsFinite(minimum) ? minimum : 1;
        return intent with { X = (int)best.X, Y = (int)best.Y };
    }

    internal Intent Decide(Sight view, int tick)
    {
        Pending = false;
        Approach = MovementRisk = Attack = Heal = 0;
        if (profile == "stationary" || burst && (tick < 360 || tick is >= 420 and < 540)) return default;
        var offset = view.Target - view.Position;
        float range = offset.Length();
        bool melee = family == "melee";
        float desired = melee ? 45 : profile switch
        {
            "aggressive" => 80, "defensive" => 360, "kiting" => 420, _ => 190
        };
        float approach = (range - desired) / desired;
        if (!melee && view.Health < .25f) approach -= .5f;
        if (Math.Abs(approach) > .25f) direction = Math.Sign(approach);
        else if (Math.Abs(approach) < .1f) direction = 0;
        Approach = Math.Clamp(approach, -1, 1);
        var move = offset.Normalized() * direction;
        if (profile == "support" && view.Ally is Vector2 ally && ally.DistanceTo(view.Position) > 135)
            move = (ally - view.Position).Normalized();
        if (profile == "random") move = Vector2.Right.Rotated(random.NextSingle() * Mathf.Tau);
        if (profile == "scripted") move = Vector2.Zero;
        var aim = view.Target;
        if (family == "shot" && speed > 0) aim += view.Velocity * Math.Min(range / speed, .8f);
        aim.Y += random.Next(-6, 7);
        if (!view.Ready) readyAt = -1;
        else if (readyAt < 0) readyAt = tick + 12 * random.Next(1, burst ? 4 : 6);
        bool ready = view.Ready && tick >= readyAt;
        bool reserve = profile == "combo" && view.Charges < 2 && tick < readyAt + 72;
        if (ready && !reserve && family is not ("support" or "heal"))
            Attack = Math.Clamp(1 - range / (melee ? 90 : Math.Max(1, reach)), 0, 1);
        if (ready && family == "heal" && view.Ally.HasValue)
        {
            Heal = Math.Clamp(view.Missing / 22, 0, 1);
            aim = view.Ally.Value;
        }
        Pending = view.Ready && family != "support" && (family == "heal"
            ? view.Ally.HasValue && view.Missing > 0 : range < (melee ? 90 : Math.Max(1, reach)));
        bool fire = Attack > 0 || Heal > 0;
        return new((int)Math.Round(move.X), (int)Math.Round(move.Y), aim.X, aim.Y, fire);
    }
}
#endif
