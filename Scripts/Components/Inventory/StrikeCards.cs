using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.Items;
using Godot;
using static CardBase.Scripts.Items.Chaos;

namespace CardBase.Scripts;

public partial class ItemManagerComponent
{
    private readonly HashSet<(Chaos, string)> bindings = new();
    internal static bool Targeted(string id) => (Chaos)Array.IndexOf(ChaosCatalog.Ids, id) is PowerAttack or Railgun or Deflection;
    internal string BindingNames(string id) => string.Join(", ", bindings
        .Where(b => ChaosCatalog.Ids[(int)b.Item1] == id)
        .Select(b => GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, b.Item2)?.DisplayName));
    internal bool Bound(Chaos card, string ability) => Count(card) > 0 && bindings.Contains((card, ability));
    internal IEnumerable<string> Choices(string id, IEnumerable<string> owned)
    {
        var card = (Chaos)Array.IndexOf(ChaosCatalog.Ids, id);
        return owned.Where(guid => !bindings.Contains((card, guid)) &&
            GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, guid)?.Tags?.Contains(
                card == Railgun ? "DamagingProjectile" : "Strike") == true);
    }

    internal void BindStrike(string id, string ability) => Rpc(MethodName.SyncBinding, id, ability);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true)]
    private void SyncBinding(string id, string ability) => bindings.Add(((Chaos)Array.IndexOf(ChaosCatalog.Ids, id), ability));

    internal int RageStacks { get; private set; }
    internal float RageTime { get; private set; }
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true)]
    private void SyncRage(int count, float duration)
    {
        RageStacks = count;
        RageTime = duration;
    }

    internal void DestroyedShot()
    {
        if (Count(Rage) > 0 && OwnerPlayer.IsTargetable)
            Rpc(MethodName.SyncRage, RageStacks + 1, Rage.Param("duration", 2));
    }

    internal void MeleeHit(AbilityVolume volume, ulong target)
    {
#if TOOLS
        MeleeContact = true;
#endif
        if (Count(Relentless) == 0 || volume.CastEffects?.Spend($"movement:{volume.CastEffects.Path.Repeat}:{target}", 1, 1) != 1) return;
        foreach (var skill in OwnerPlayer.AbilityComponent.Abilities.Values)
            if (skill.CurrentStack < skill.MaxStack && skill.HasTag("Movement"))
                skill.UpdateCooldown(Bonus(Relentless));
    }

    internal int Extras => Count(Multishot) + (int)(Count(Shotgun) * Shotgun.Param("shots", 2));
    internal void ApplyFlight(ProjectileSpawnRequest shot)
    {
        shot.Ghost = Count(GhostBullets) > 0;
        shot.DurabilityFactor = Factor(ReinforcedBullets);
        if (Count(Gravity) > 0)
        {
            shot.SizeFactor *= AreaFactor;
            shot.Pull.Radius = Gravity.Param("radius", 140) / 35;
            shot.Gravity = Bonus(Gravity);
        }
    }

    internal void PlanShot(Ability ability, ProjectileSpawnRequest shot, float charge)
    {
        shot.Native = ability.BaseType;
        shot.Ability = ability;
        ApplyFlight(shot);
        if (!ability.HasTag("DamagingProjectile")) return;
        shot.Strength = Factor(HighCaliber);
        shot.SpeedFactor = 1 + charge * Railgun.Power();
        shot.DurabilityFactor *= shot.SpeedFactor;
        if (Count(Compression) == 0) return;
        var extra = Extras;
        shot.Strength *= 1 + extra * Compression.Power();
        shot.SizeFactor *= 1 + extra * Compression.Param("size", .2f);
        shot.DurabilityFactor *= 1 + extra * Compression.Param("durability", .2f);
    }
}
