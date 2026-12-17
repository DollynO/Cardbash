using System;
using System.Linq;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Abilities.HitMods;
using CardBase.Scripts.Cards;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Items;

internal partial class RewardItem : Item
{
    private readonly GameplayConfigEntry config;
    private ExplodeOnHitModifier explosion;
    private string targetGuid;
    private StatModifier statModifier;
    internal static CatchupBalance Balance => GameplayConfigManager.ActiveConfig.CatchUp;
    internal float DamageBonus => Balance.Damage(Card.Effect == RewardEffect.DamageAndSpeed ? .5f : 1);
    internal float SpeedBonus => Balance.Speed(Card.Effect == RewardEffect.DamageAndSpeed ? .5f : 1);
    internal float StationaryRate => Card.Effect == RewardEffect.StationaryHealing && !IsDisabled ? Balance.StationaryRate : 0;
    internal RewardCard Card { get; }

    internal RewardItem(RewardCard card, GameplayConfigEntry config) : base(card.EffectGUID)
    {
        Card = card;
        this.config = config;
        ApplyGameplayConfig(config);
    }

    internal void BindTarget(string guid, string name)
    {
        targetGuid = guid;
        DisplayName = $"{DisplayName} · {name}";
    }

    internal int DrawWeight => Mathf.RoundToInt(Math.Clamp(config.GetParam("drawWeight", 2), 0, 100));
    internal double GetRechargeFactor() => 1 - Math.Clamp(config.GetParam("rechargeReduction", .1f), 0, .95f);

    internal int GetDrawWeight(string guid) =>
        Card.Effect == RewardEffect.DrawWeight && targetGuid == guid && !IsDisabled
            ? DrawWeight : 0;

    internal double GetRechargeMultiplier(string guid) =>
        Card.Effect == RewardEffect.Recharge && targetGuid == guid && !IsDisabled
            ? GetRechargeFactor() : 1;

    internal override StatModifier PickModifier => Card.Effect switch
    {
        RewardEffect.Health => statModifier ??= new(InstanceGuid, StatType.Life, StatOp.FlatAdd,
            Math.Max(0, config.GetParam("statIncrease", 8))),
        RewardEffect.Overclock => statModifier ??= new(InstanceGuid, StatType.CooldownReduction, StatOp.PercentMult,
            -Math.Clamp(config.GetParam("rechargeReduction", .55f), 0, .8f)),
        _ => null,
    };

    public override void ApplyItem(IEntityComponent target)
    {
        if (PickModifier is { } modifier)
        {
            ApplyStatItemModifier(target, modifier);
        }
        else if (Card.Effect is RewardEffect.Damage or RewardEffect.Speed or RewardEffect.DamageAndSpeed &&
                 target.TryGetComponent(out StatblockComponent stats))
        {
            if (Card.Effect != RewardEffect.Speed)
                stats.AddModifiers(StatblockComponent.DamageBonusStats.Values.Select(stat =>
                    new StatModifier(InstanceGuid, stat, StatOp.FlatAdd, DamageBonus)));
            if (Card.Effect != RewardEffect.Damage)
                stats.AddModifiers(new StatModifier(InstanceGuid, StatType.MovementSpeed, StatOp.PercentAdd, SpeedBonus));
        }
        else if (Card.IsArenaRule && target.TryGetComponent(out StatblockComponent arenaStats))
        {
            var armor = arenaStats.GetStat(StatType.Armor);
            var shield = arenaStats.GetStat(StatType.EnergyShield);
            var scale = Math.Max(1, config.GetParam("defensePerDamageBonus", 100));
            var offensive = StatblockComponent.DamageBonusStats.Values.Average(stat => Math.Max(0, arenaStats.GetStat(stat)));
            var defensive = (Math.Max(0, armor) + Math.Max(0, shield)) / (2 * scale);
            var damageBonus = Math.Min(defensive, Math.Max(0, config.GetParam("maxDamageBonus", .75f)));
            var bonuses = StatblockComponent.DamageBonusStats.Values.Select(stat =>
                new StatModifier(InstanceGuid, stat, StatOp.FlatAdd, damageBonus - Math.Max(0, arenaStats.GetStat(stat))));
            arenaStats.AddModifiers(bonuses.Concat(new[]
            {
                new StatModifier(InstanceGuid, StatType.Armor, StatOp.FlatAdd, offensive * scale - Math.Max(0, armor)),
                new StatModifier(InstanceGuid, StatType.EnergyShield, StatOp.FlatAdd, offensive * scale - Math.Max(0, shield))
            }));
        }
        RefreshRecharge(target);
        if (Card.Effect is RewardEffect.Lifesteal or RewardEffect.StationaryHealing &&
            target.TryGetComponent(out ItemManagerComponent inventory)) inventory.RefreshHealingItems();
    }

    public override void RemoveItem(IEntityComponent target)
    {
        if (Card.IsArenaRule || statModifier != null || Card.Effect is RewardEffect.Damage or RewardEffect.Speed or RewardEffect.DamageAndSpeed) RemoveStatItemModifier(target, statModifier);
        RefreshRecharge(target);
        if (Card.Effect is RewardEffect.Lifesteal or RewardEffect.StationaryHealing &&
            target.TryGetComponent(out ItemManagerComponent inventory)) inventory.RefreshHealingItems();
        explosion?.CancelActiveAoes();
    }

    private void RefreshRecharge(IEntityComponent target)
    {
        if (Card.Effect is RewardEffect.Recharge or RewardEffect.Overclock
            && target.TryGetComponent(out AbilityComponent abilities))
            abilities.RefreshRewardRecharge(targetGuid);
    }

    internal void OnAbilityHit(PlayerCharacter attacker, AbilityCastEffects cast, HitContext hit, float damage)
    {
        if (IsDisabled) return;
        if (Card.Effect is RewardEffect.Explosion or RewardEffect.Wildfire && cast.Spend(InstanceGuid, 1, 1) > 0)
        {
            var wildfire = Card.Effect == RewardEffect.Wildfire;
            explosion ??= new ExplodeOnHitModifier(attacker, attacker.Match.AbilitySpawner)
            {
                DamageOverride = Math.Max(0, config.GetParam("blastDamage", 5)),
                RadiusOverride = Math.Max(1, config.GetParam("blastRadius", 75)),
                ActivationDelay = Math.Max(0, config.GetParam("blastDelay", .25f)),
                EchoDamageType = wildfire,
                AilmentChance = wildfire ? Math.Clamp(config.GetParam("blastAilmentChance", .5f), 0, 1) : 0,
                EffectName = Card.DisplayName,
            };
            explosion.ApplyAfter(hit);
        }
    }
}
