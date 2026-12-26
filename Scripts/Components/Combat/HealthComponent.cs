using System;
using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Abilities.Buffs.DoTs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

public partial class HealthComponent : Node2D, IComponent
{
    private const double DamagePreviewWindowSeconds = 2.0;
    private const int DamagePreviewMaxEntries = 4;

    public IEntityComponent Parent { get; set; }
    [Export]
    public float MaxHealth { get; private set; }

    [Export]
    public float CurrentHealth { get; private set; }
    public bool IsDead => CurrentHealth <= 0;

    private Godot.Collections.Dictionary<string, float> maxHealthChanges = new();
    private readonly List<DamageHistoryEntry> _recentDamage = new();
    
    public override void _Ready()
    {
        Name = "HealthComponent";
        ReplicationHelper.CreateSynchronizer(this,
            new ReplicationProperties(new NodePath($":{nameof(MaxHealth)}"), SceneReplicationConfig.ReplicationMode.OnChange),
            new ReplicationProperties(new NodePath($":{nameof(CurrentHealth)}"), SceneReplicationConfig.ReplicationMode.OnChange));
    }

    public void Reset(float newMaxHealth)
    {
        MaxHealth = newMaxHealth;
        CurrentHealth = MaxHealth;
        _recentDamage.Clear();
    }

    internal void ResetForRound(float newMaxHealth) => Rpc(MethodName.ReceiveRoundHealth, newMaxHealth);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveRoundHealth(float newMaxHealth) => Reset(newMaxHealth);

    public void SetCurrentHealth(float health)
    {
        if (!Multiplayer.IsServer())
        {
            return;
        }

        CurrentHealth = Mathf.Clamp(health, 0, MaxHealth);
    }

    public void ApplyDamage(Damage damage, IEntityComponent component, string effectName = null) =>
        ApplyHitDamage(damage, component, effectName, damage);

    internal void ApplyHitDamage(Damage damage, IEntityComponent component, string effectName, object hit)
    {
        if (IsDead)
        {
            return;
        }

        var damageValue = damage.DamageNumber;
        damageValue = Mathf.Abs(damageValue);
        var previousHealth = CurrentHealth;
        CurrentHealth = Mathf.Clamp(CurrentHealth - damageValue, 0, MaxHealth);
        if (hit is not HitContext) Steal(component, previousHealth - CurrentHealth, hit as Branch);
        if (Parent is PlayerCharacter damaged && previousHealth > CurrentHealth)
        {
            var path = (hit as HitContext)?.Path ?? hit as Branch;
#if TOOLS
            CardBase.Playtesting.PlaytestBridge.RecordLoss(component as PlayerCharacter, damaged, path, damageValue, previousHealth - CurrentHealth);
            if (!damaged.ItemManagerComponent.MeleeContact)
            {
                damaged.ItemManagerComponent.BeforeMelee += previousHealth - CurrentHealth;
                damaged.ItemManagerComponent.DiedBeforeMelee |= IsDead;
            }
            if (component is PlayerCharacter attacker && attacker.TeamId != damaged.TeamId && path != null)
                attacker.ItemManagerComponent.RecordCast(path).Damage += previousHealth - CurrentHealth;
#endif
            damaged.ItemManagerComponent.Emit("OnLifeLost", path, component as PlayerCharacter, previousHealth - CurrentHealth);
            if (IsDead) damaged.ItemManagerComponent.Emit("OnDeath", path, component as PlayerCharacter, previousHealth - CurrentHealth);
            var now = Godot.Time.GetTicksMsec() / 1000.0;
            var source = GetEntityDisplayName(component);
            var cause = string.IsNullOrWhiteSpace(effectName) ? source : $"{effectName} · {source}";
            _recentDamage.Add(new(now, hit, cause, damage.Type, previousHealth - CurrentHealth));
            _recentDamage.RemoveAll(entry => now - entry.Timestamp > DamagePreviewWindowSeconds);
        }
        Parent.EventBus.CombatEventBus.EmitDamageTaked(new DamageEventArgs(component, Parent, damage));

        if (IsDead)
        {
            if (Parent is PlayerCharacter victimPlayer)
            {
                foreach (var corruption in victimPlayer.BuffManagerComponent.GetActiveBuffs<Corruption>())
                    corruption.SpreadOnDeath(victimPlayer);
                var killerPlayer = component as PlayerCharacter;
                victimPlayer.Match.NotifyPlayerDeath(victimPlayer, killerPlayer, BuildDamagePreview(hit));
            }
            Parent.EventBus.CombatEventBus.EmitKilled(new KilledEventArgs(component, Parent));
        }
    }

    internal void Steal(IEntityComponent component, float loss, Branch path)
    {
        if (loss > 0 && component is PlayerCharacter { IsTargetable: true } attacker &&
            Parent is ITeamAffiliation enemy && attacker.TeamId != enemy.TeamId &&
            attacker.ItemManagerComponent.Lifesteal > 0)
            attacker.HealthComponent.Heal(loss * attacker.ItemManagerComponent.Lifesteal, path ?? new Branch());
    }

    public void ApplyTrueDamage(float damageValue, IEntityComponent component)
    {
        ApplyDamage(new Damage
        {
            Type = DamageType.True,
            AilmentChance = 0f,
            DamageNumber = Mathf.Abs(damageValue),
        }, component, null);
    }

    private string BuildDamagePreview(object finishingHit)
    {
        var final = _recentDamage.Where(entry => ReferenceEquals(entry.Hit, finishingHit)).ToList();
        if (final.Count == 0) return "";
        static string Amounts(IEnumerable<DamageHistoryEntry> entries) => string.Join(" + ",
            entries.GroupBy(e => e.DamageType).Select(g =>
            {
                var amount = g.Sum(e => e.Amount);
                return $"{(amount < 0.01f ? "<0.01" : amount.ToString("0.##"))} {g.Key}";
            }));
        var lines = new List<string> { $"Finishing hit · {final[0].Cause} · {Amounts(final)}" };
        lines.AddRange(_recentDamage.Where(e => !ReferenceEquals(e.Hit, finishingHit))
            .GroupBy(e => e.Cause).OrderByDescending(g => g.Sum(e => e.Amount))
            .Take(DamagePreviewMaxEntries - 1).Select(g => $"{g.Key} · {Amounts(g)}"));
        return string.Join("\n", lines);
    }

    private static string GetEntityDisplayName(IEntityComponent entity)
    {
        return entity switch
        {
            PlayerCharacter player => player.PlayerName,
            BattleRoyaleArea => "Arena boundary",
            Node node when !string.IsNullOrWhiteSpace(node.Name) => node.Name,
            _ => "Unknown",
        };
    }

    public void ApplyHeal(float heal) => Heal(heal, new Branch());

    internal void Heal(float heal, Branch path)
    {
        if (IsDead) return;
        var before = CurrentHealth;
        heal = Mathf.Abs(heal);
        if (Parent is PlayerCharacter owner) heal *= (1 + owner.StatBlock.GetStat(StatType.Healing)) * (1 - owner.ItemManagerComponent.Effect("Wither"));
        CurrentHealth = Mathf.Clamp(CurrentHealth + heal, 0, MaxHealth);
#if TOOLS
        if (Parent is PlayerCharacter healed) CardBase.Playtesting.PlaytestBridge.RecordHealing(healed, heal, CurrentHealth - before, path);
#endif
        if (Parent is PlayerCharacter p && Multiplayer.IsServer())
            p.ItemManagerComponent.Healed(CurrentHealth - before, Mathf.Max(0, heal - (CurrentHealth - before)), path);
    }

    internal void SyncLife(float life)
    {
        var old = MaxHealth;
        MaxHealth = life;
        if (!IsDead) CurrentHealth = Mathf.Clamp(CurrentHealth + life - old, 1, life);
    }

    public void ApplyMod(StatModifier mod)
    {
        if (Parent is PlayerCharacter player) { SyncLife(player.StatBlock.GetStat(StatType.Life)); return; }
        var id = mod.Id;
        if (maxHealthChanges.ContainsKey(id))
        {
            RemoveMod(id);
        }

        var value = 0f;
        switch (mod.Op)
        {
            case StatOp.FlatAdd:
                value = mod.Value;
                break;
            case StatOp.PercentAdd:
                value = mod.Value - mod.Value * (1 + mod.Value);
                if (mod.Value < 1)
                {
                    value = -value;
                }
                break;
            case StatOp.PercentMult:
                value = 0;
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
        maxHealthChanges.Add(id, value);
        MaxHealth = Mathf.Max(1, MaxHealth + value);
        if (value < 0 && Mathf.Abs(value) > CurrentHealth)
        {
            CurrentHealth = 1;
        }
        else
        {
            CurrentHealth += value;
        }

        CurrentHealth = Mathf.Clamp(CurrentHealth, IsDead ? 0 : 1, MaxHealth);
    }

    public void RemoveMod(string id)
    {
        if (Parent is PlayerCharacter player) { SyncLife(player.StatBlock.GetStat(StatType.Life)); return; }
        if (!maxHealthChanges.TryGetValue(id, out var value))
        {
            return;
        }

        maxHealthChanges.Remove(id);
        MaxHealth = Mathf.Max(1, MaxHealth - value);
        if (value > 0 && Mathf.Abs(value) > CurrentHealth)
        {
            CurrentHealth = 1;
        }
        else
        {
            CurrentHealth -= value;
        }

        CurrentHealth = Mathf.Clamp(CurrentHealth, IsDead ? 0 : 1, MaxHealth);
    }

    private readonly record struct DamageHistoryEntry(
        double Timestamp,
        object Hit,
        string Cause,
        DamageType DamageType,
        float Amount);
}
