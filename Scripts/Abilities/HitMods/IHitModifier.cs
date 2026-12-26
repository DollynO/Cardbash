using System.Collections.Generic;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public interface IHitModifier
{
    public void ApplyBefore(HitContext ctx);
    public void ApplyAfter(HitContext ctx);
}

internal sealed class AbilityCastEffects
{
    private Branch path;
    internal Branch Path { get => path ??= new Branch(); init => path = value; }
    private Dictionary<string, float> spent;
    internal Dictionary<DamageType, float> StrikePayload;
    internal AbilityCastEffects Fork(Branch path)
    {
        spent ??= new();
        return new() { Path = path, spent = spent };
    }

    internal float Spend(string effectId, float requested, float cap)
    {
        var used = spent?.GetValueOrDefault(effectId) ?? 0;
        var granted = System.Math.Clamp(requested, 0, System.Math.Max(0, cap - used));
        if (granted > 0) (spent ??= new())[effectId] = used + granted;
        return granted;
    }
}

public class HitContext
{
    internal AbilityVolume Volume;
    internal Branch Path;
    internal float PreMitigation;
    internal bool SonicPulse;
    internal float PayloadScale = 1;
    internal int CriticalTier;
    internal bool Inherited;
    internal Items.Chaos? Family;
    internal bool Burning, Explosion, Periodic;
    internal bool Direct => !Periodic && (!string.IsNullOrEmpty(AbilityGuid) || Volume is Projectile);
    public IEntityComponent Source { get; set; }
    public string AbilityGuid { get; set; }
    // Secondary effects can retain the originating ability without triggering its on-hit modifiers again.
    internal string OriginName { get; set; }
    internal string EffectName { get; init; }
    internal bool SuppressAilments { get; init; }
    internal AbilityCastEffects CastEffects { get; set; }
    internal ComboCue? ComboTriggered { get; set; }
    public IEntityComponent Target { get; set; }
    public Dictionary<DamageType, Damage> Damages { get; set; }
}
