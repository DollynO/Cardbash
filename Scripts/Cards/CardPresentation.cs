using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Abilities.HitMods;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.Items;
using CardBase.Scripts.PlayerScripts;
using Godot;
using AgonyDot = CardBase.Scripts.Abilities.Buffs.DoTs.Agony;
using CorruptionDot = CardBase.Scripts.Abilities.Buffs.DoTs.Corruption;

namespace CardBase.Scripts.Cards;

internal sealed record CardPresentation(string Heading, string Face, string Primary, string Details)
{
    internal Func<string> DamageBreakdown { get; private init; }
    private IReadOnlyList<CardDamagePart> DamageParts { get; init; } = Array.Empty<CardDamagePart>();
    private double? BaseAilmentChance { get; init; }
    internal string TooltipText(bool inspect) => inspect && DamageBreakdown != null ? DamageBreakdown() : Details;
    internal static readonly string[] Ranks = { "I", "II", "III" };
    private const string Gold = "#f4ce80";
    private const string Time = "#9bdccc";
    private const string Locked = "#a5a6ad";
    private static readonly Regex Tokens = new(@"\{(\w+)(?::([\w%]+))?\}");

    internal static float RechargeSeconds(float baseSeconds, StatblockComponent stats) =>
        Math.Max((float)Ability.MinimumCooldown, baseSeconds * (stats?.GetStat(StatType.CooldownReduction) ?? 1) *
            ((stats?.Parent as PlayerCharacter)?.ItemManagerComponent.Recharge ?? 1));

    internal static string Escape(string value) => (value ?? "").Replace("[", "[lb]");
    private static string Ink(string value, string color) => $"[color={color}]{value}[/color]";

    private static string ElementColor(DamageType type) => type switch
    {
        DamageType.Fire => "#ff897a",
        DamageType.Ice => "#85d6ff",
        DamageType.Lightning => "#ffe170",
        DamageType.Poison => "#96e397",
        DamageType.Darkness => "#d0a5ff",
        DamageType.Holy => "#ffdba4",
        _ => "#dddfe5"
    };

    internal static string DamageAmount(float value, DamageType element, bool colored = true, bool signed = false)
    {
        var number = signed ? value.ToString("+0.##;−0.##;0") : value.ToString("0.##");
        var part = $"{number} {element}";
        return colored ? Ink(part, ElementColor(element)) : part;
    }

    internal static CardPresentation Build(Card card, StatblockComponent stats = null, NetAbility owned = null,
        bool draft = false)
    {
        var isAbility = card.CardType == CardType.Ability;
        var kind = card.CardType switch
        {
            CardType.Ability => GameplayConfigKind.Ability,
            CardType.RoundReward => GameplayConfigKind.Reward,
            _ => GameplayConfigKind.Item,
        };
        var entry = GameplayConfigManager.GetEntry(kind, card.EffectGUID);
        var title = $"[b]{Escape(entry?.DisplayName ?? card.DisplayName)}[/b]";
        var description = entry?.Description ?? card.Description;
        if (entry?.Tags?.Contains("ProjectileSpeed") == true && entry.Category == "Stat")
            description += $"\nSupersonic pulses once at {GameplayConfigManager.Tune("sonicThreshold", 1.5f):P0} speed " +
                $"for {GameplayConfigManager.Tune("sonicDamage", .2f):P0} damage within {GameplayConfigManager.Tune("sonicRadius", 80)} px.";
        var current = owned?.SkillLevel ?? -1;
        var tier = Math.Clamp(draft ? current + 1 : current, 0, 2);
        var heading = draft && current >= 0 && current < tier ? $"Upgrade {Ranks[current]} → {Ranks[tier]}" : $"Tier {Ranks[tier]}";
        var id = entry?.Behavior == "fireball" ? AbilityIds.FireballGuid : card.EffectGUID;
        var capacity = Math.Max(1, entry?.MaxStack ?? 1);
        var increment = id == AbilityIds.RicOSpamGuid ? Math.Max(1, Mathf.RoundToInt(entry.GetParam("stackIncrease", 1))) :
            id == AbilityIds.MeteorGuid ? Math.Max(1, Mathf.RoundToInt(entry.GetParam("extraMeteorCharges", 2))) :
            id == AbilityIds.FireballGuid || entry?.Behavior == "elemental" ? 1 : 0;
        var type = (DamageType)(entry?.DamageType ?? 0);
        var values = new Values(entry, stats, capacity, increment);

        if (card.EffectGUID == ChaosCatalog.Ids[(int)Chaos.BloodNova] && ChaosCatalog.LegacyNova)
            description = "Pulse for {power:%} of healing received per copy.";
        var summary = values.Format(description, recordDamage: isAbility);
        var shortSummary = summary.Split('\n', 2)[0];
        if (!isAbility || entry == null)
        {
            var preview = card.CardType == CardType.Item && draft && stats?.Parent is PlayerCharacter player
                ? ItemPreview(card, player) : "";
            if (draft && card is RewardCard { IsChaos: false } && stats?.Parent is PlayerCharacter owner)
                summary = PickEffect(owner, card);
            var category = card is RewardCard reward ? (reward.IsChaos ? "Chaos" : "Catch-up") : card.CardType.ToString();
            if (card.EffectGUID == ItemIds.CritDagger)
                preview += $"\nAdds to your current chance. 5% becomes {5 + entry.GetParam("statIncrease", 12):0.##}%.";
            if (entry?.Tags?.Contains("CritBonus") == true)
                preview += "\nAt 150% crit chance, every hit crits once and half crit twice. Each crit adds the bonus again.";
            if (card.CardType == CardType.Item && entry?.Tags is { Length: > 0 })
                preview += "\n" + Ink(string.Join(" · ", entry.Tags.Select(tag => Regex.Replace(tag, @"(?<=[a-z])(?=[A-Z])", " "))), Locked);
            return new(category, shortSummary, "", $"{title}\n\n{summary}{preview}");
        }

        var upgrades = entry.Upgrades;
        if (upgrades == null && entry.Behavior == "fireball")
            upgrades = GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, AbilityIds.FireballGuid)?.Upgrades;
        string Upgrade(int level, bool colored = true) =>
            values.Format(upgrades?.ElementAtOrDefault(level - 1) ?? "No additional effect.", colored, level <= tier);

        var damage = entry.BaseDamage.GetValueOrDefault();
        var inventory = (stats?.Parent as PlayerCharacter)?.ItemManagerComponent;
        var direct = id != AbilityIds.IceStormGuid && id != AbilityIds.ChargingBeamGuid;
        var mainLabel = !direct ? "Per second" : id == AbilityIds.DarkEdgeGuid ? "Per stack" :
            id == AbilityIds.MeteorGuid ? "Per impact" : "Per hit";
        var hit = damage > 0
            ? values.Amount(mainLabel, (float)damage, type, true, true, direct) : "";
        if (entry.Tags?.Contains("Damage") == false && entry.Behavior == "elemental") hit = "";
        var damageLine = $"{hit} damage";
        if (id == AbilityIds.IceStormGuid || id == AbilityIds.ChargingBeamGuid) damageLine = $"{hit} / s";
        if (id == AbilityIds.SnowballGuid) damageLine = $"{hit} before growth";
        if (id == AbilityIds.DarkEdgeGuid) damageLine = $"{hit} per stack";
        if (id == AbilityIds.MeteorGuid) damageLine = $"{hit} per impact";
        var cooldown = RechargeSeconds(owned?.Cooldowns.Y ?? (float)(entry.Cooldown ?? 1), stats);
        var charges = owned != null && tier == current ? (int)owned.Stacks.Y : capacity + (tier >= 1 ? increment : 0);
        var facts = new List<string>();
        if (entry.Tags?.Contains("DamagingProjectile") == true)
        {
            var durability = GameplayConfigManager.Tune("durability" + type, 10);
            if (inventory != null)
            {
                durability *= inventory.Factor(Chaos.ReinforcedBullets);
                if (inventory.Count(Chaos.Compression) > 0) durability *= 1 + inventory.Extras * Chaos.Compression.Param("durability", .2f);
                if (inventory.Count(Chaos.GhostBullets) > 0) durability = 1;
            }
            facts.Add($"{type} · {durability:0.##} durability");
        }
        double? baseChance = null;
        if (hit.Length > 0)
        {
            facts.Add(damageLine);
            var unmodified = DamageAmount((float)damage, type);
            if (hit != unmodified) facts.Add("Base " + unmodified);
        }
        foreach (var (name, factor) in values.Parts.SelectMany(part => part.Factors).Distinct())
            facts.Add(Ink($"{name} ×{factor:0.###}", Gold));
        facts.Add(Ink($"{cooldown:0.###} s", Time) + " recharge");
        if (hit.Length > 0)
        {
            double chance = entry.BaseAilmentChance ?? 0;
            if (id == AbilityIds.IceStormGuid) chance = Damage.DEFAULT_AILMENT_CHANGE;
            if (tier >= 1 && id == AbilityIds.FireSlashGuid) chance = FireSlash.UpgradedAilmentChance;
            if (tier >= 1 && id == AbilityIds.OrbitingIceShard) chance = OrbitingIceShard.UpgradedAilmentChance;
            if (tier >= 1 && id == AbilityIds.IceStormGuid) chance = entry.GetParam("ailmentChance", 0.5f);
            baseChance = chance;
            if (values.Chance(chance) > 0) facts.Add(Ink($"{values.Chance(chance) * 100:0.##}%", Gold) + " ailment chance");
        }
        if (charges > 1) facts.Add(Ink($"{charges}", Gold) + " charges");

        foreach (var (key, label, unit) in new[] { ("range", "range", "px"), ("radius", "radius", "px"),
                     ("rayRange", "range", "px"), ("duration", "duration", "s"), ("maxDuration", "channel", "s"),
                     ("activationTime", "wind-up", "s") })
        {
            if (key == "radius" && entry.Params?.GetValueOrDefault(key) > 0 && inventory?.Reach > 1)
                facts.Add($"{entry.Params[key] * inventory.Reach:0.##} px radius");
            else if (entry.Params?.GetValueOrDefault(key) > 0)
                facts.Add(values.Format("{" + key + ":" + unit + "}") + " " + label);
        }
        var lines = new List<string> { title, Ink(owned != null && !draft ? $"Equipped · {heading}" : heading, Gold),
            "", summary, "", string.Join("  ·  ", facts), "" };
        for (var level = 1; level <= 2; level++)
        {
            var offered = draft && level == tier && current < level;
            var locked = level > current && !offered;
            var status = offered ? "This pick" : locked ? "Locked" : "Unlocked";
            var row = $"[b]{Ranks[level]} · {status}[/b]   {Upgrade(level, !locked)}";
            lines.Add(locked ? Ink(row, Locked) : row);
        }

        var face = draft && tier > 0 ? Upgrade(tier) : shortSummary;
        if (values.Parts.Count > 0) lines.Add("\n" + Ink("Hold Shift for damage breakdown", Gold));
        return new(heading, face, hit.Length > 0 ? damageLine : "", string.Join("\n", lines))
        {
            DamageParts = values.Parts,
            BaseAilmentChance = baseChance,
            DamageBreakdown = values.Parts.Count == 0 ? null : () =>
                title + "\n" + Ink("Damage breakdown", Gold) + "\n\n" +
                string.Join("\n\n", values.Parts.Select(part => part.Breakdown(stats))) +
                "\n\n" + Ink("Release Shift for ability details", Gold)
        };
    }

    internal static CardPresentation Inventory(Card card, PlayerCharacter player, int count, int active)
    {
        var view = Build(card);
        if (active == 0) return view with { Details = view.Details + "\n\nDisabled" };
        if (ItemManagerComponent.Targeted(card.EffectGUID))
            return view with { Details = view.Details + "\nBound to " + Escape(player.ItemManagerComponent.BindingNames(card.EffectGUID)) };
        if (count == 1) return view;

        var id = card.EffectGUID;
        var total = "";
        if (card is RewardCard reward)
        {
            if (!reward.IsChaos) total = PickEffect(player, card, active);
        }
        else if (Array.IndexOf(ChaosCatalog.Ids, id) >= 0)
            total = StackPreview(id, active, player);
        else if (ItemManager.Create(id) is Item item && item.PickModifier is { } mod)
        {
            if (mod.Op == StatOp.PercentMult)
                total = $"Duration ×{Math.Pow(1 + mod.Value, active):0.####}";
            else if (mod.Stat == StatType.CritChance || StatblockComponent.DamageConversionStats.ContainsKey(mod.Stat))
                total = $"+{mod.Value * active:0.##}%";
            else if (mod.Stat is StatType.Armor or StatType.EnergyShield)
                total = $"+{mod.Value * active:0.##} {mod.Stat}";
            else total = $"+{mod.Value * active * 100:0.##}%";
        }
        else total = $"{active} spark capacity";

        var label = active == count ? $"{count} stacks" : $"{active} of {count} active";
        return view with { Details = $"[b]{Escape(card.DisplayName)} · {label}[/b]\n{Ink(total, Gold)}\n\nPer copy\n{view.Face}" };
    }

    internal static string PickEffect(PlayerCharacter player, Card card, int? active = null)
    {
        var count = player.ItemManagerComponent.NetItems.Values.Count(item => item.ItemId == card.EffectGUID && !item.IsDisabled);
        string Range(string name, float step, string unit) =>
            active.HasValue ? $"{name} {active * step:0.##}{unit}" :
            $"{name} {count * step:0.##}{unit} → {(count + 1) * step:0.##}{unit}";
        if (card is RewardCard reward)
        {
            var entry = GameplayConfigManager.GetEntry(GameplayConfigKind.Reward, card.EffectGUID);
            var item = new RewardItem(reward, entry);
            return reward.Effect switch
            {
                RewardEffect.Health => Range("Bonus health", item.PickModifier.Value, ""),
                RewardEffect.Lifesteal => Range("Lifesteal", RewardItem.Balance.Lifesteal * 100, "%"),
                RewardEffect.StationaryHealing => Range("After 1 s stationary", item.StationaryRate, " HP/s"),
                RewardEffect.Damage => Range("Bonus damage", item.DamageBonus * 100, "%"),
                RewardEffect.Speed => Range("Bonus speed", item.SpeedBonus * 100, "%"),
                RewardEffect.DamageAndSpeed => Range("Bonus damage", item.DamageBonus * 100, "%") + " · " +
                    Range("Bonus speed", item.SpeedBonus * 100, "%"),
                RewardEffect.Recharge when active.HasValue => $"{active} random recharge bonuses ×{item.GetRechargeFactor():0.###} each",
                RewardEffect.DrawWeight when active.HasValue => $"+{active * item.DrawWeight} total draw weight",
                RewardEffect.Recharge => $"One random ability: recharge ×{item.GetRechargeFactor():0.###}",
                RewardEffect.DrawWeight => $"One random deck card: +{item.DrawWeight} draw weight",
                _ => Range("Blasts per cast", 1, "") + $" · {entry.GetParam("blastDamage", 5):0.##} damage each",
            };
        }
        if (card is ItemCard && ItemManager.Create(card.EffectGUID) is Item normal)
        {
            if (Array.IndexOf(ChaosCatalog.Ids, card.EffectGUID) >= 0) return StackPreview(card.EffectGUID, count + 1, player);
            if (normal.PickModifier is { } mod && player.StatBlock.TryPreviewItem(mod, out var after))
            {
                var before = player.StatBlock.GetStat(mod.Stat);
                if (StatblockComponent.DamageBonusStats.Values.Contains(mod.Stat))
                    return $"{mod.Stat} {before * 100:0.##}% → {after * 100:0.##}%";
                if (normal is ScalingItem) return $"{mod.Stat} {before:P1} → {after:P1}";
                if (mod.Stat == StatType.GlobalAilmentChance)
                    return $"Ailment chance {before * 100:0.##}% → {after * 100:0.##}%";
                var unit = StatblockComponent.DamageConversionStats.ContainsKey(mod.Stat) || mod.Stat == StatType.CritChance ? "%" : "";
                return $"{mod.Stat} {before:0.###}{unit} → {after:0.###}{unit}";
            }
            return Range("Spark capacity", 1, "");
        }
        var owned = player.AbilityComponent.GetNetAbilities().FirstOrDefault(a => a.GUID == card.EffectGUID);
        var description = CardPresentation.Build(card, player.StatBlock, owned, true);
        return description.Heading + " · " + Regex.Replace(description.Face, @"\[/?color[^\]]*\]", "");
    }

    private static string StackPreview(string id, int n, PlayerCharacter player)
    {
        var card = (Chaos)Array.IndexOf(ChaosCatalog.Ids, id);
        var amount = n * card.Power();
        var value = card switch
        {
            Chaos.BloodMagic => $"recharge ×{Math.Pow(card.Power(), n):G4}, {n * card.Param("cost", .08f):P0} Life/cast",
            Chaos.Shotgun => $"+{n * card.Param("shots", 2)} shots, reach ×{Math.Pow(card.Power(), n):G4}",
            Chaos.Juggernaut => $"armor ×{Math.Pow(card.Power(), n):G4}, speed ×{Math.Pow(card.Param("speed", .7f), n):G4}",
            Chaos.Thorns => $"Return {n * card.Param("reflect", .5f):P0} of health lost plus {amount * player.StatBlock.GetStat(StatType.Armor):0.##} physical damage",
            Chaos.LivingFortress => $"{amount * player.StatBlock.GetStat(StatType.Armor):0.##} physical",
            Chaos.ArcaneConductor => $"{amount * player.StatBlock.GetStat(StatType.EnergyShield):0.##} lightning",
            Chaos.EndlessAgony => $"tick damage ×{Math.Pow(card.Power(), n):G4}",
            Chaos.UnstablePower => $"+{amount:P0} critical damage, non-critical ×{Math.Pow(card.Param("normal", .6f), n):G4}",
            Chaos.MovementTrails => $"{amount:0.##} Fire per pulse",
            Chaos.AilmentSpread => $"{amount:0.##} px spread",
            Chaos.ExplosiveHits or Chaos.CriticalCascade or Chaos.ExecutionPyre or Chaos.PlagueEngine or
                Chaos.ReturningProjectiles or Chaos.Hemomancer or Chaos.KineticImpact => $"{amount:P1}",
            Chaos.GlassCannon => $"damage ×{Math.Pow(card.Power(), n):G4}, life ×{Math.Pow(card.Param("life", .5f), n):G4}",
            Chaos.OnePunch => $"hit damage ×{Math.Pow(card.Power(), n):G4}, recharge ×{Math.Pow(card.Param("recharge", 2.5f), n):G4}",
            Chaos.MachineGun => $"hit damage ×{Math.Pow(card.Power(), n):G4}, recharge ×{Math.Pow(card.Param("recharge", .25f), n):G4}",
            Chaos.LivingTitan => $"+{amount:P0} life, size ×{1 + .75 * n}, speed ×{Math.Pow(card.Param("speed", .6f), n):G4}",
            Chaos.PetrifiedBlood => $"{Math.Pow(card.Power(), n):P2} now",
            Chaos.Flamespit => $"{1 - Math.Pow(card.Power(), n):P1} chance",
            Chaos.RecursiveAmmunition => $"{card.Power() + n} generations",
            Chaos.InfernalCore => $"Burn ×{1 + (n - 1) * card.Power()}",
            Chaos.Conductor => $"{n} jumps",
            Chaos.GiantsReach => $"radius ×{1 + amount * .75 * player.ItemManagerComponent.Count(Chaos.LivingTitan):0.##}",
            Chaos.ImmortalFlesh => $"{amount * player.HealthComponent.MaxHealth:0.##} HP/s, no armor or shield",
            Chaos.Multishot => $"+{n} shots, damage and DoT ×{Math.Pow(card.Power(), n):G4}",
            Chaos.SpellOverload => ChaosCatalog.Repeats(n) == 1 ? "1 repeat" : $"{ChaosCatalog.Repeats(n)} repeats",
            Chaos.Aftershock => $"{amount} Fire damage",
            Chaos.HardenedSkin => $"−{amount} damage per contact",
            Chaos.PainToPower => $"{amount:0.##} s per 10 HP",
            Chaos.BloodNova when ChaosCatalog.LegacyNova => $"{amount:P0} of healing received",
            Chaos.BloodNova => $"{amount * player.StatBlock.GetStat(StatType.Life):0.##} physical per pulse",
            Chaos.Overflow => $"×{amount:0.##}",
            Chaos.GiantSlayer or Chaos.Frenzy or Chaos.ResidualEnergy => $"{amount:P0}",
            _ => $"{amount:0.##}"
        };
        return $"{n} {(n == 1 ? "copy" : "copies")} · {value}";
    }

    private static string ItemPreview(Card card, PlayerCharacter player)
    {
        var stats = player.StatBlock;
        if (ItemManager.Create(card.EffectGUID) is not Item item) return "";
        if (Array.IndexOf(ChaosCatalog.Ids, card.EffectGUID) >= 0)
            return "\n\n" + StackPreview(card.EffectGUID, player.ItemManagerComponent.Count((Chaos)Array.IndexOf(ChaosCatalog.Ids, card.EffectGUID)) + 1, player);
        var mod = item.PickModifier;
        if (mod == null || !stats.TryPreviewItem(mod, out var after)) return "";
        var before = stats.GetStat(mod.Stat);
        var unlocks = Milestone.Describe(mod.Stat, stats.BuildStat(mod.Stat), after);
        var inventory = player.ItemManagerComponent;
        string Derived(Chaos card, string label) => inventory.Count(card) == 0 ? "" :
            $"\n{label}   {before * inventory.Bonus(card):0.##} → {after * inventory.Bonus(card):0.##}";
        var effects = mod.Stat switch
        {
            StatType.Armor => Derived(Chaos.LivingFortress, "Melee physical") + Derived(Chaos.Thorns, "Thorns"),
            StatType.EnergyShield => Derived(Chaos.ArcaneConductor, "Added lightning"),
            StatType.Life => (ChaosCatalog.LegacyNova ? "" : Derived(Chaos.BloodNova, "Blood Nova")) + $"\nBase regen/s   {before * (Milestone.Regen.Value(before) + inventory.Bonus(Chaos.ImmortalFlesh)):0.##} → {after * (Milestone.Regen.Value(after) + inventory.Bonus(Chaos.ImmortalFlesh)):0.##}",
            _ => ""
        };
        bool elemental = StatblockComponent.DamageBonusStats.Values.Contains(mod.Stat) ||
                         StatblockComponent.DamageConversionStats.ContainsKey(mod.Stat);
        if (!elemental && mod.Stat is not (StatType.GlobalAilmentChance or StatType.CritChance or StatType.GlobalDamage or StatType.CritBonus))
        {
            var label = mod.Stat switch
            {
                StatType.Armor => "Armor", StatType.EnergyShield => "Energy shield", StatType.Life => "Max health",
                StatType.MovementSpeed => "Movement speed", _ => mod.Stat.ToString()
            };
            var range = item is ScalingItem ? $"{before:P1} → {after:P1}" : $"{before:0.##} → {after:0.##}";
            return $"\n\n[b]{label}[/b]   {range}" + effects + unlocks;
        }
        var current = stats.GetDamageModifiers();
        var proposed = stats.GetDamageModifiers(stat => stat == mod.Stat ? after : stats.GetStat(stat));
        var equipped = player.AbilityComponent.GetNetAbilities();
        var lines = new List<string> { "[b]With this pick[/b]" };
        var unchanged = new List<string>();
        foreach (var owned in equipped)
        {
            if (!GlobalCardManager.Instance.AbilityCards.TryGetValue(owned.GUID, out var ability)) continue;
            var presentation = Build(ability, stats, owned);
            var changes = new List<string>();
            if (mod.Stat is StatType.GlobalDamage or StatType.CritBonus or StatType.CritChance)
            {
                float Mean(float value)
                {
                    float Read(StatType stat) => mod.Stat == stat ? value : stats.GetStat(stat);
                    var chance = Read(StatType.CritChance);
                    var global = Read(StatType.GlobalDamage);
                    var critical = 1 + Read(StatType.CritBonus) + Milestone.Impact.Value(chance) +
                        Milestone.Precision.Value(chance) + inventory.Bonus(Chaos.UnstablePower);
                    return (1 + global) * (1 + Milestone.Power.Value(global)) *
                        (1 + chance / 100 * critical + Math.Max(0, 1 - chance / 100) * (inventory.NormalHitFactor - 1));
                }
                foreach (var part in presentation.DamageParts)
                {
                    var basis = part.Calculate(current).Values.Sum(d => d.DamageNumber) /
                        (inventory.GlobalFactor * inventory.MilestoneFactor);
                    var oldMean = basis * Mean(before);
                    var newMean = basis * Mean(after);
                    changes.Add($"{part.Label} ≈ {oldMean:0.##} → {newMean:0.##} (base with global and crit)");
                    if (inventory.Bonus(Chaos.ExplosiveHits) is > 0 and var ratio)
                        changes.Add($"Explosion ≈ {oldMean * ratio:0.##} → {newMean * ratio:0.##}");
                }
            }
            else if (elemental)
            {
                foreach (var part in presentation.DamageParts)
                {
                    var oldHit = part.Total(current);
                    var newHit = part.Total(proposed);
                    if (oldHit == newHit) continue;
                    changes.Add($"{part.Label}   {oldHit} → {newHit}");
                    if (inventory.Bonus(Chaos.ExplosiveHits) is > 0 and var ratio)
                    {
                        var oldBurst = part.Calculate(current).Values.Sum(d => d.DamageNumber) * ratio;
                        var newBurst = part.Calculate(proposed).Values.Sum(d => d.DamageNumber) * ratio;
                        changes.Add($"Explosion basis   {oldBurst:0.##} → {newBurst:0.##} (typed only)");
                    }
                }
            }
            else if (mod.Stat == StatType.GlobalAilmentChance && presentation.DamageParts.Count > 0)
            {
                var chance = presentation.BaseAilmentChance ?? 0;
                var oldChance = 100 * Math.Max(chance + before, 0);
                var newChance = 100 * Math.Max(chance + after, 0);
                if (oldChance != newChance) changes.Add($"Ailment chance   {oldChance:0.##}% → {newChance:0.##}%");
            }
            var name = Escape(ability.DisplayName);
            if (changes.Count == 0) unchanged.Add(name);
            else lines.Add($"[b]{name}[/b]\n" + string.Join("\n", changes));
        }
        if (unchanged.Count > 0) lines.Add(Ink("Unchanged · " + string.Join(", ", unchanged), Locked));
        if (equipped.Count == 0) lines.Add("No abilities equipped yet.");
        return "\n\n" + string.Join("\n", lines) + unlocks;
    }

    private sealed class Values(GameplayConfigEntry entry, StatblockComponent stats, int capacity, int increment)
    {
        private readonly List<DamageModifier> modifiers = stats?.GetDamageModifiers();
        internal readonly List<CardDamagePart> Parts = new();

        internal string Amount(string label, float value, DamageType element, bool colored, bool record,
            bool direct = false, bool ailment = false)
        {
            var part = new CardDamagePart(label, value, element);
            if (stats?.Parent is PlayerCharacter player)
            {
                var inv = player.ItemManagerComponent;
                void Scale(string name, float factor)
                {
                    if (factor != 1) part.Factors.Add((name, factor));
                }
                void Flat(string name, DamageType type, float amount)
                {
                    if (amount > 0) part.Flats.Add((name, type, amount));
                }
                Scale("Global damage", inv.GlobalFactor);
                Scale("Milestones", inv.MilestoneFactor);
                Scale("Glass Cannon", inv.Factor(Chaos.GlassCannon));
                Scale("Hemomancer", inv.MissingLifeFactor);
                var critBonus = stats.GetStat(StatType.CritBonus);
                var milestoneCrit = Milestone.Impact.For(player) + Milestone.Precision.For(player);
                if (critBonus != 0) part.Conditional.Add($"Critical damage bonus · +{critBonus * 100:0.##}%");
                if (milestoneCrit > 0) part.Conditional.Add($"Critical milestones · +{milestoneCrit * 100:0.##}% per crit");
                if (inv.Count(Chaos.UnstablePower) > 0)
                    part.Conditional.Add($"Unstable Power · non-critical ×{inv.NormalHitFactor:0.###}, critical +{100 * inv.Bonus(Chaos.UnstablePower):0.##}%");
                if (direct)
                {
                    if (inv.Count(Chaos.GiantSlayer) > 0)
                        part.Conditional.Add($"Giant Slayer · +{100 * inv.Bonus(Chaos.GiantSlayer):0.##}% of enemy Life as Physical");
                    if (inv.Count(Chaos.KineticImpact) > 0)
                        part.Conditional.Add($"Kinetic Impact · +{stats.GetStat(StatType.MovementSpeed) * inv.Bonus(Chaos.KineticImpact):0.##} Physical when charged");
                    var armor = stats.GetStat(StatType.Armor);
                    Flat("Armor milestone", DamageType.Physical, armor * Milestone.Physical.For(player));
                    Flat("Arcane Conductor", DamageType.Lightning, stats.GetStat(StatType.EnergyShield) * inv.Bonus(Chaos.ArcaneConductor));
                    if (entry.GetParam("meleeStrike", 0) > 0)
                    {
                        Flat("Living Fortress", DamageType.Physical, armor * inv.Bonus(Chaos.LivingFortress));
                    }
                    Scale("One Punch", inv.Factor(Chaos.OnePunch));
                    Scale("Machine Gun", inv.Factor(Chaos.MachineGun));
                }
                if (entry.Tags?.Contains("DamagingProjectile") == true || entry.Behavior == "fireball")
                {
                    Scale("High Caliber", inv.Factor(Chaos.HighCaliber));
                    if (inv.Count(Chaos.Compression) > 0) Scale("Compression", 1 + inv.Extras * Chaos.Compression.Power());
                    else Scale("Multishot", inv.Factor(Chaos.Multishot));
                }
                if (ailment)
                {
                    Scale("Ailment damage", 1 + stats.GetStat(StatType.AilmentDamage) + Milestone.Intensity.For(player));
                    Scale("Endless Agony", inv.Factor(Chaos.EndlessAgony));
                }
            }
            if (record && Parts.All(p => p.Label != label)) Parts.Add(part);
            var parts = part.Calculate(modifiers).Values
                .Select(hit => DamageAmount(hit.DamageNumber, hit.Type, colored));
            var result = string.Join(" + ", parts);
            return result.Length > 0 ? result : "0";
        }

        internal double Chance(double chance) => Math.Clamp(chance + (stats?.GetStat(StatType.GlobalAilmentChance) ?? 0), 0, 1);

        internal string Format(string template, bool colored = true, bool recordDamage = false) => Tokens.Replace(Escape(template), token =>
        {
            var key = token.Groups[1].Value;
            var unit = token.Groups[2].Value;
            double number;
            switch (key)
            {
                case "explosion": return EffectDamage("Delayed blast", ExplodeOnHitModifier.ExplosionDamage, DamageType.Fire);
                case "agonyDamage": return EffectDamage("Agony per stack", AgonyDot.TotalDamage, DamageType.Darkness);
                case "corruptionDamage": return EffectDamage("Corruption over time", CorruptionDot.TotalDamage, DamageType.Darkness);
                case "agonyTime": number = AgonyDot.EffectDuration; unit = "s"; break;
                case "corruptionTime": number = CorruptionDot.EffectDuration; unit = "s"; break;
                case "capacity":
                    var change = $"{capacity} → {capacity + increment}";
                    return colored ? Ink(change, Gold) : change;
                case "slashChance": number = Chance(FireSlash.UpgradedAilmentChance); unit = "%"; break;
                case "shardChance": number = Chance(OrbitingIceShard.UpgradedAilmentChance); unit = "%"; break;
                case "stormChance": number = Chance(entry.GetParam("ailmentChance", 0.5f)); unit = "%"; break;
                default:
                    if (Enum.TryParse<DamageType>(key, out var element))
                        return colored ? Ink(element.ToString(), ElementColor(element)) : element.ToString();
                    if (entry == null || !entry.TryGetParam(key, out number)) return token.Value;
                    break;
            }
            if (Enum.TryParse<DamageType>(unit, out var bonusType))
            {
                var bonus = $"{number * 100:0.##}% {bonusType}";
                return colored ? Ink(bonus, ElementColor(bonusType)) : bonus;
            }
            var value = unit switch
            {
                "s" => $"{number:0.###} s", "px" => $"{number:0.##} px", "x" => $"{number:0.##}×",
                "inverse" => $"{(1 - number) * 100:0.##}%", "%" => $"{number * 100:0.##}%", "pct" => $"{number:0.##}%", _ => $"{number:0.##}"
            };
            return colored ? Ink(value, unit == "s" ? Time : Gold) : value;

            string EffectDamage(string label, float amount, DamageType element)
            {
                return Amount(label, amount, element, colored, recordDamage, ailment: element == DamageType.Darkness);
            }
        });
    }

    internal CardTooltip Tooltip(Viewport viewport)
    {
        // The HUD uses a 1920-wide canvas. Keep hover text legible in a smaller window.
        var scale = 1f / Mathf.Clamp(viewport.GetStretchTransform().Scale.Y, 0.5f, 1f);
        var width = Mathf.Min(350 * scale, viewport.GetVisibleRect().Size.X - 24);
        var fontSize = Mathf.RoundToInt(15 * scale);
        var label = new CardTooltip
        {
            BbcodeEnabled = true, FitContent = true, ScrollActive = false, MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(width, 0)
        };
        var background = new StyleBoxFlat { BgColor = new Color("#202128"), BorderColor = new Color("#927345") };
        background.SetBorderWidthAll(1);
        background.SetCornerRadiusAll(5);
        foreach (var side in Enum.GetValues<Side>()) background.SetContentMargin(side, 12 * scale);
        label.AddThemeStyleboxOverride("normal", background);
        label.AddThemeFontSizeOverride("normal_font_size", fontSize);
        label.AddThemeFontSizeOverride("bold_font_size", fontSize);
        label.Display(this);
        return label;
    }
}
