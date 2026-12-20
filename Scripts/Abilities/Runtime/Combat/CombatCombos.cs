using System;
using System.Collections.Generic;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;
using Godot;
using AgonyDebuff = CardBase.Scripts.Abilities.Buffs.DoTs.Agony;
using CorruptionDebuff = CardBase.Scripts.Abilities.Buffs.DoTs.Corruption;

namespace CardBase.Scripts.Abilities;

internal enum ComboAim
{
    None,
    Cone,
    GroundCircle,
    Beam
}

internal enum ComboCue
{
    Shatter,
    Detonation,
    DarkEdge,
    Freeze,
    ShockBurst,
    ToxicWound
}

internal readonly record struct ComboBuff(string Id = null, DamageType? Type = null)
{
    internal bool Matches(string id, DamageType type) => Id != null ? Id == id : Type == type;
}

internal readonly record struct ComboResult(
    string Hint, float DamageMultiplier = 1f, float AddedDamage = 0f, bool TriggersBurst = false,
    bool IsActive = true);

internal sealed record ComboRule(
    ComboCue Cue,
    ComboAim Aim,
    Func<ComboTarget, ComboResult> Evaluate,
    DamageType? HitDamageType = null,
    ComboBuff[] Spends = null,
    string PreviewIconPath = null);

internal readonly record struct ComboTarget(GameplayConfigEntry Config, int Tier, BuffManagerComponent Buffs)
{
    internal float Param(string name, float fallback) => Config?.GetParam(name, fallback) ?? fallback;
    internal float BaseDamage => (float)(Config?.BaseDamage ?? 0d);
    internal int Count(ComboBuff buff) => Buffs?.GetComboStackCount(buff) ?? 0;
}

internal static class CombatCombos
{
    internal static readonly ComboBuff FrostStacks = new(Frost.BuffId);
    internal static readonly ComboBuff AgonyStacks = new(AgonyDebuff.BuffId);
    internal static readonly ComboBuff CorruptionStacks = new(CorruptionDebuff.BuffId);
    private static readonly ComboBuff DarknessStacks = new(Type: DamageType.Darkness);
    internal static readonly ComboBuff ShockStacks = new(ShockDebuff.BuffId);
    private static readonly ComboBuff PoisonStacks = new(PoisonDebuff.BuffId);

    // Register the read-only rule here so the HUD and the host use the same eligibility and tuning.
    private static readonly Dictionary<string, ComboRule> Rules = new()
    {
        [AbilityIds.ShatterStrikeGuid] = new(ComboCue.Shatter, ComboAim.Cone, Shatter,
            DamageType.Ice, [FrostStacks], Frost.IconResource),
        [AbilityIds.PlagueburstGuid] = new(ComboCue.Detonation, ComboAim.Cone, Plagueburst, DamageType.Darkness, [CorruptionStacks, AgonyStacks]),
        [AbilityIds.DarkEdgeGuid] = new(ComboCue.DarkEdge, ComboAim.Cone, DarkEdge, DamageType.Darkness, [DarknessStacks]),
        [AbilityIds.IceStormGuid] = new(ComboCue.Freeze, ComboAim.GroundCircle, StormFreeze),
        [AbilityIds.OrbitingIceShard] = new(ComboCue.Freeze, ComboAim.None, Freeze),
        [AbilityIds.ChargingBeamGuid] = new(ComboCue.ShockBurst, ComboAim.Beam, ShockBeam),
        [AbilityIds.PoisonJabGuid] = new(ComboCue.ToxicWound, ComboAim.Cone, ToxicWound)
    };

    internal static ComboRule GetRule(string abilityId) => Rules.GetValueOrDefault(abilityId);

    internal static ComboResult Evaluate(string abilityId, int tier, BuffManagerComponent buffs)
    {
        return GetRule(abilityId)?.Evaluate(new ComboTarget(
            GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, abilityId), tier, buffs)) ?? new ComboResult();
    }

    internal static void TryFreeze(Ability ability, in Hit hit, float duration)
    {
        var target = hit.Context.Target;
        if (!target.TryGetComponent(out BuffManagerComponent buffs)
            || !Evaluate(ability.GUID, ability.UpdateCounter, buffs).IsActive) return;

        var spent = buffs.ConsumeComboStacks(FrostStacks);
        if (hit.Context.Source is PlayerCharacter p) p.ItemManagerComponent.Advance(0, spent);
        if (!target.TryGetComponent(out MoveComponent movement) || movement.Stun) return;
        movement.ApplyStun(duration);
        Confirm(hit.Context.Source, hit.Source, ComboCue.Freeze);
    }

    internal static void Confirm(IEntityComponent attacker, Node cast, ComboCue cue)
    {
        if (attacker is not PlayerCharacter player || !player.Multiplayer.IsServer()) return;

        var key = $"combo_cue_{(int)cue}";
        if (cast != null)
        {
            if (cast.HasMeta(key)) return;
            cast.SetMeta(key, true);
        }

        player.Match.ShowComboConfirmation(player.PlayerId, cue);
    }

    private static ComboResult Shatter(ComboTarget target)
    {
        var stacks = target.Count(FrostStacks);
        var bonus = stacks * target.Param("frostBonusPerStack", 0.1f);
        var root = target.Tier >= 2 && stacks >= Mathf.RoundToInt(target.Param("deepFreezeStacks", 4f))
            ? " · Root ready" : "";
        return stacks > 0 ? new($"Shatter · +{bonus * 100f:0.#}% Ice damage{root}", 1f + bonus) : default;
    }

    private static ComboResult Plagueburst(ComboTarget target)
    {
        var agony = target.Count(AgonyStacks);
        var corruption = target.Count(CorruptionStacks);
        if (agony + corruption == 0) return default;

        var multiplier = target.Tier >= 2 && agony > 0 && corruption > 0
            ? target.Param("dualDebuffMultiplier", 2f) : 1f;
        var stacks = agony == 0 ? $"{corruption} Corruption" : corruption == 0
            ? $"{agony} Agony" : $"{agony} Agony + {corruption} Corruption";
        var addedDamage = (agony + corruption) * target.BaseDamage;
        var bonus = multiplier == 1f ? $"+{addedDamage:0.#} Darkness"
            : $"({target.BaseDamage:0.#} + {addedDamage:0.#}) ×{multiplier:0.##}";
        return new($"Plagueburst · {stacks} · {bonus}", multiplier, addedDamage * multiplier);
    }

    private static ComboResult DarkEdge(ComboTarget target)
    {
        var count = target.Count(DarknessStacks);
        if (count == 0) return default;

        var damage = count * target.BaseDamage;
        var stacks = count == 1 ? "1 stack" : $"{count} stacks";
        return new($"Dark Edge · {stacks} · {damage:0.#} Darkness", 0f, damage);
    }

    private static ComboResult StormFreeze(ComboTarget target) => target.Tier >= 2 ? Freeze(target) : default;

    private static ComboResult Freeze(ComboTarget target)
    {
        return target.Count(FrostStacks) >= Math.Max(1, Mathf.RoundToInt(target.Param("freezeStacks", 6f)))
            ? new("Freeze · Stun ready") : default;
    }

    internal static int BeamShockCap(int tier, GameplayConfigEntry config)
    {
        var normal = Math.Max(1, Mathf.RoundToInt(config?.GetParam("shockStackCap", 5f) ?? 5f));
        var upgraded = Mathf.RoundToInt(config?.GetParam("shockStackCapTier3", 100f) ?? 100f);
        return tier >= 2 ? Math.Max(normal, upgraded) : normal;
    }

    private static ComboResult ShockBeam(ComboTarget target)
    {
        var count = Math.Clamp(target.Count(ShockStacks), 1, BeamShockCap(target.Tier, target.Config));
        var normalCap = BeamShockCap(0, target.Config);
        var extraPerStack = Math.Max(0, target.Param("damagePerStackAboveCap", .1f));
        var multiplier = Math.Min(normalCap, count) + Math.Max(0, count - normalCap) * extraPerStack;
        var interval = Math.Max(1, Mathf.RoundToInt(target.Param("shockAoeStackInterval", 5f)));
        return new(multiplier > 1 ? $"Charging Beam · ×{multiplier:0.##} damage" : null,
            multiplier, TriggersBurst: target.Tier >= 1 && count % interval == 0);
    }

    private static ComboResult ToxicWound(ComboTarget target)
    {
        return target.Tier >= 1 && target.Count(PoisonStacks) > 0 ? new("Toxic Wound ready") : default;
    }
}
