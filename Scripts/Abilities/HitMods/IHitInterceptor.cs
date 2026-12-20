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
        context.CastEffects ??= context.Volume?.CastEffects;
        context.Path ??= context.CastEffects?.Path ?? new Branch();
        context.Explosion |= context.Family is Items.Chaos.Combustion or Items.Chaos.Aftershock;
    }
}

public interface IHitInterceptor
{
    bool TryBlock(in Hit hit);
}
