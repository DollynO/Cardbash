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
        baseSeconds * (stats?.GetStat(StatType.CooldownReduction) ?? 1) * ((stats?.Parent as PlayerCharacter)?.ItemManagerComponent.Recharge ?? 1);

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
        var current = owned?.SkillLevel ?? -1;
        var tier = Math.Clamp(draft ? current + 1 : current, 0, 2);
        var heading = draft && current >= 0 && current < tier ? $"Upgrade {Ranks[current]} → {Ranks[tier]}" : $"Tier {Ranks[tier]}";
        var id = entry?.Behavior == "fireball" ? AbilityIds.FireballGuid : card.EffectGUID;
        var capacity = Math.Max(1, entry?.MaxStack ?? 1);
        var increment = id == AbilityIds.RicOSpamGuid ? Math.Max(1, Mathf.RoundToInt(entry.GetParam("stackIncrease", 1))) :
            id == AbilityIds.MeteorGuid ? Math.Max(1, Mathf.RoundToInt(entry.GetParam("extraMeteorCharges", 2))) :
            id == AbilityIds.FireballGuid ? 1 : 0;
        var type = (DamageType)(entry?.DamageType ?? 0);
        var values = new Values(entry, stats, capacity, increment);

        var summary = values.Format(description, recordDamage: isAbility);
        if (!isAbility || entry == null)
        {
            var preview = card.CardType == CardType.Item && draft && stats?.Parent is PlayerCharacter player
                ? ItemPreview(card, player) : "";
            if (draft && card is RewardCard { IsChaos: false } && stats?.Parent is PlayerCharacter owner)
                summary = PickEffect(owner, card);
            var category = card is RewardCard reward ? (reward.IsChaos ? "Chaos" : "Catch-up") : card.CardType.ToString();
            return new(category, summary, "", $"{title}\n\n{summary}{preview}");
        }

        var upgrades = entry.Upgrades;
        if (upgrades == null && entry.Behavior == "fireball")
            upgrades = GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, AbilityIds.FireballGuid)?.Upgrades;
        string Upgrade(int level, bool colored = true) =>
            values.Format(upgrades?.ElementAtOrDefault(level - 1) ?? "No additional effect.", colored, level <= tier);

        var damage = entry.BaseDamage.GetValueOrDefault();
        var inventory = (stats?.Parent as PlayerCharacter)?.ItemManagerComponent;
        if (damage > 0 && inventory != null)
        {
            if (entry.GetParam("meleeStrike", 0) > 0) damage += inventory.MeleeBonus;
            damage *= inventory.OffensiveFactor(id != AbilityIds.IceStormGuid && id != AbilityIds.ChargingBeamGuid);
        }
        var hit = damage > 0 && id != AbilityIds.SnowballGuid ? values.Amount(damage, type, true) : "";
        var damageLine = $"{hit} damage";
        if (id == AbilityIds.IceStormGuid || id == AbilityIds.ChargingBeamGuid) damageLine = $"{hit} / s";
        if (id == AbilityIds.DarkEdgeGuid) damageLine = $"{hit} per stack";
        if (id == AbilityIds.MeteorGuid) damageLine = $"{hit} per impact";
        if (hit.Length > 0)
        {
            var label = id == AbilityIds.IceStormGuid || id == AbilityIds.ChargingBeamGuid ? "Per second" :
                id == AbilityIds.DarkEdgeGuid ? "Per stack" : id == AbilityIds.MeteorGuid ? "Per impact" : "Per hit";
            values.Parts.Insert(0, new CardDamagePart(label, (float)damage, type));
        }
        var cooldown = RechargeSeconds(owned?.Cooldowns.Y ?? (float)(entry.Cooldown ?? 1), stats);
        var charges = owned != null && tier == current ? (int)owned.Stacks.Y : capacity + (tier >= 1 ? increment : 0);
        var facts = new List<string>();
        double? baseChance = null;
        if (hit.Length > 0) facts.Add(damageLine);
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

        var face = draft && tier > 0 ? Upgrade(tier) : summary;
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

    internal static string PickEffect(PlayerCharacter player, Card card)
    {
        var count = player.ItemManagerComponent.NetItems.Values.Count(item => item.ItemId == card.EffectGUID && !item.IsDisabled);
        string Range(string name, float step, string unit) =>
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
                if (mod.Stat == StatType.GlobalAilmentChance)
                    return $"Ailment chance {before * 100:0.##}% → {after * 100:0.##}%";
                var unit = StatblockComponent.DamageConversionStats.ContainsKey(mod.Stat) || mod.Stat == StatType.CritChance ? "%" : "";
                return $"{mod.Stat} {before:0.###}{unit} → {after:0.###}{unit}";
            }
            return Range(card.EffectGUID == ItemIds.StormSpool ? "Spark capacity" :
                card.EffectGUID == ItemIds.CrookedQuiver ? "Side-shot pairs" : "Echoes per strike", 1, "");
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
            Chaos.GlassCannon => $"damage ×{Math.Pow(card.Power(), n):G4}, life ×{Math.Pow(.5, n):G4}",
            Chaos.OnePunch => $"direct ×{Math.Pow(card.Power(), n):G4}, recharge ×{Math.Pow(2.5, n):G4}",
            Chaos.MachineGun => $"direct ×{Math.Pow(card.Power(), n):G4}, recharge ×{Math.Pow(.25, n):G4}",
            Chaos.LivingTitan => $"life ×{1 + amount}, size ×{1 + .75 * n}, speed ×{Math.Pow(.7, n):G4}",
            Chaos.PetrifiedBlood => $"{Math.Pow(card.Power(), n):P2} now",
            Chaos.Flamespit => $"{1 - Math.Pow(card.Power(), n):P1} chance",
            Chaos.RecursiveAmmunition => $"{card.Power() + n} generations",
            Chaos.InfernalCore => $"Burn ×{1 + (n - 1) * card.Power()}",
            Chaos.Conductor => $"{n} jumps",
            Chaos.TitanicStrength => $"+{n * Math.Floor(player.HealthComponent.MaxHealth / Math.Max(1, card.Power()))} melee damage",
            Chaos.GiantsReach => $"radius ×{1 + amount * .75 * player.ItemManagerComponent.Count(Chaos.LivingTitan):0.##}",
            Chaos.ImmortalFlesh => $"{amount * player.HealthComponent.MaxHealth:0.##} HP/s, no lifesteal",
            Chaos.Multishot => $"+{amount} shots",
            Chaos.SpellOverload => ChaosCatalog.Repeats(n) == 1 ? "1 repeat" : $"{ChaosCatalog.Repeats(n)} repeats",
            Chaos.Aftershock => $"{amount} Fire damage",
            Chaos.HardenedSkin => $"−{amount} damage per contact",
            Chaos.PainToPower => $"{amount:0.##} s per 10 HP",
            Chaos.BloodNova or Chaos.Overflow => $"×{amount:0.##}",
            Chaos.ThornKing or Chaos.GiantSlayer or Chaos.Combustion or Chaos.Frenzy or Chaos.Bloodlust or Chaos.ResidualEnergy => $"{amount:P0}",
            _ => $"{amount:0.##}"
        };
        return $"n = {n} · {value}";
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
        bool elemental = StatblockComponent.DamageBonusStats.Values.Contains(mod.Stat) ||
                         StatblockComponent.DamageConversionStats.ContainsKey(mod.Stat);
        if (!elemental && mod.Stat is not (StatType.GlobalAilmentChance or StatType.CritChance))
        {
            var label = mod.Stat switch
            {
                StatType.Armor => "Armor", StatType.EnergyShield => "Energy shield", StatType.Life => "Max health",
                StatType.MovementSpeed => "Movement speed", _ => mod.Stat.ToString()
            };
            return $"\n\n[b]{label}[/b]   {before:0.##} → {Ink($"{after:0.##}", Gold)}";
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
            if (elemental)
            {
                foreach (var part in presentation.DamageParts)
                {
                    var oldHit = part.Total(current);
                    var newHit = part.Total(proposed);
                    if (oldHit != newHit) changes.Add($"{part.Label}   {oldHit} → {newHit}");
                }
            }
            else if (mod.Stat == StatType.CritChance && presentation.DamageParts.Count > 0 && before != after)
                changes.Add($"Crit chance   {before:0.##}% → {after:0.##}%");
            else if (mod.Stat == StatType.GlobalAilmentChance && presentation.DamageParts.Count > 0)
            {
                var chance = presentation.BaseAilmentChance ?? 0;
                var oldChance = 100 * Math.Clamp(chance + before, 0, 1);
                var newChance = 100 * Math.Clamp(chance + after, 0, 1);
                if (oldChance != newChance) changes.Add($"Ailment chance   {oldChance:0.##}% → {newChance:0.##}%");
            }
            var name = Escape(ability.DisplayName);
            if (changes.Count == 0) unchanged.Add(name);
            else lines.Add($"[b]{name}[/b]\n" + string.Join("\n", changes));
        }
        if (unchanged.Count > 0) lines.Add(Ink("Unchanged · " + string.Join(", ", unchanged), Locked));
        if (equipped.Count == 0) lines.Add("No abilities equipped yet.");
        return "\n\n" + string.Join("\n", lines);
    }

    private sealed class Values(GameplayConfigEntry entry, StatblockComponent stats, int capacity, int increment)
    {
        private readonly List<DamageModifier> modifiers = stats?.GetDamageModifiers();
        internal readonly List<CardDamagePart> Parts = new();

        internal string Amount(double value, DamageType element, bool colored)
        {
            var parts = new CardDamagePart("", (float)value, element).Calculate(modifiers).Values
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
                "%" => $"{number * 100:0.##}%", "pct" => $"{number:0.##}%", _ => $"{number:0.##}"
            };
            return colored ? Ink(value, unit == "s" ? Time : Gold) : value;

            string EffectDamage(string label, float amount, DamageType element)
            {
                var part = new CardDamagePart(label, amount, element);
                if (recordDamage && !Parts.Contains(part)) Parts.Add(part);
                return Amount(amount, element, colored);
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
