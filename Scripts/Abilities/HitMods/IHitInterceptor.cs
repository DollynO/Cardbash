using Godot;

namespace CardBase.Scripts.Abilities;

public readonly struct Hit
{
    public readonly Node Source;
    public readonly HitContext Context;

    public Hit(Node source, HitContext context)
    {
        this.Source = source;
        this.Context = context;
        context.Volume = source as AbilityVolume;
        if (source is Projectile { Caster: { } owner }) context.Source = owner;
        context.CastEffects ??= context.Volume?.CastEffects;
        context.Path ??= context.CastEffects?.Path ?? new Branch();
        context.Explosion |= context.Family is Items.Chaos.ExplosiveHits or Items.Chaos.Aftershock;
    }
}

public interface IHitInterceptor
{
    bool TryBlock(in Hit hit);
}
