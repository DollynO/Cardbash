"""First-pick estimates. Run directly to print the full scorecard without Godot."""
import json
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[2]
TARGET = 10
HP_PRICE = .5
WINDOW = 5


def dot(name):
    code = (ROOT / f"Scripts/Abilities/Buffs/DoTs/{name}.cs").read_text()
    return float(re.search(r"TotalDamage = ([\d.]+)", code)[1])


def ability_points(card):
    # Expected effective HP per recharge. Contacts include misses and setup cost.
    name, damage, params = card["displayName"], card["baseDamage"], card["params"]
    cycle = card["cooldown"]
    melee, fast, slow = .65, .8, .65
    hit = 20  # reference hit dodged or enabled by utility
    if name == "Charging Beam":
        channel = params["maxDuration"]
        cycle += channel
        ticks = channel // params["damageTickInterval"]
        value = fast * (damage * channel + ticks // params["shockAoeStackInterval"] * params["shockAoeDamage"])
    else:
        value = {
            "Flicker": lambda: fast * damage + .3 * hit,
            "Soul Harvest": lambda: melee * (damage + params["fragmentHeal"]),
            "Fireball": lambda: slow * damage,
            "Ice Arrow": lambda: fast * damage,
            "Grappling Hook": lambda: 1.2 * hit,
            "Corrupted Bolt": lambda: slow * dot("Corruption"),
            "Agony": lambda: fast * dot("Agony"),
            "Orbiting Ice Shard": lambda: fast * damage,
            "Ric-O-Spam": lambda: damage - .4 * params["selfDamage"],
            "Snowball": lambda: hit,
            "Fire Slash": lambda: melee * damage,
            "Lightning Strike": lambda: melee * damage,
            "Consecrated Slash": lambda: melee * damage,
            "Poison Jab": lambda: melee * (damage + card["baseAilmentChance"] * 10),
            "Dark Edge": lambda: melee * damage * 2,  # two darkness stacks
            "Shatter Strike": lambda: melee * damage * (1 + params["frostBonusPerStack"]),
            "Plagueburst": lambda: melee * damage * 3,  # two stacks
            "Blink": lambda: hit * params["range"] / 325,
            "Escape Jump": lambda: fast * hit,
            "Stealth walk": lambda: params["stealthDuration"] * 8,
            "Aegis": lambda: 1.2 * hit,
            "Meteor": lambda: .75 * (damage + card["baseAilmentChance"] * 10),
            "IceStorm": lambda: damage * min(2.4, params["duration"]),
        }[name]()
    return HP_PRICE * value * WINDOW / cycle


def item_points(card):
    name, params = card["displayName"], card["params"]

    def effect(key):
        if key in params:
            return params[key]
        if key + "PointsPerPercent" in params:
            return TARGET / params[key + "PointsPerPercent"] / 100
        return TARGET / params[key + "PointsPerUnit"]

    # Price the marginal effect over one relevant exchange in a compatible build.
    if name.endswith(" Orb"):
        return HP_PRICE * 100 * effect("damageModifier")
    if name.endswith(" converter"):
        return HP_PRICE * 40 * effect("conversion") / 100
    if name in ("Chest Armor", "EnergyCore"):
        defense = effect("statIncrease")
        return HP_PRICE * 3 * 20 * defense / (defense + 5 * 20)
    if name in ("Life Armour", "Swift Boots", "Crit Dagger"):
        return HP_PRICE * effect("statIncrease") * (2 if name == "Crit Dagger" else 1)
    if name in ("Echo Hammer", "Crooked Quiver"):
        return HP_PRICE * effect("damageFraction") * (80 if name == "Echo Hammer" else 100)
    if name == "Storm Spool":
        return HP_PRICE * 4 * effect("sparkDamage")
    if name == "Shaman Puppet":
        return HP_PRICE * 10 * 10 * effect("ailmentChance")

    p = effect("power")
    return HP_PRICE * {
        # Trade damage, time, survivability and target size against one another.
        "Glass Cannon": lambda: (p * .5 - 1) * 100,
        "One Punch": lambda: (p / 2.5 - 1) * 40,
        "Machine Gun": lambda: (p / .25 - 1) * 40,
        "Living Titan": lambda: ((1+p) * .7 / 1.75 - 1) * 100,
        "Titanic Strength": lambda: 2 * (100 // p),
        "Giant's Reach": lambda: 20 * p,  # one additional hit on a titan
        "Immortal Flesh": lambda: 5 * 100 * p - 20,  # foregone leech
        "Thorn King": lambda: 40 * p,
        "Giant Slayer": lambda: 2.5 * 100 * p,
        "Hardened Skin": lambda: 2.5 * p,
        "Multishot": lambda: 20 * .5 * p,
        "Spell Overload": lambda: 40 * .5,  # guaranteed first repeat, p controls later copies
        "Recursive Ammunition": lambda: 20 * sum(.55**i for i in range(1, int(p)+2)),
        "Combustion": lambda: 40 * 1.5 * p,
        "Infernal Core": lambda: 2 * 10,  # two burns, p controls later copies
        "Flamespit": lambda: 7 * 10 * (1-p),
        "Conductor": lambda: 40 * p,
        "Petrified Blood": lambda: 80 * (1-p) / 3,  # recover a third of delayed damage
        "Frenzy": lambda: 2 * 100 * p,
        "Pain to Power": lambda: 10 * 8 * p,
        "Bloodlust": lambda: 100 * p,
        "Blood Nova": lambda: 20 * p,
        "Overflow": lambda: 20 * p,
        "Residual Energy": lambda: 6 * 100 * p,
        "Aftershock": lambda: p,
    }[name]()


def audit(catalog, verbose=False):
    assert catalog["catchUp"]["ItemPoints"] == TARGET
    for group, score in (("abilities", ability_points), ("items", item_points)):
        values = {guid: score(card) for guid, card in catalog[group].items()}
        for guid, value in values.items():
            name = catalog[group][guid]["displayName"]
            if verbose:
                print(f"{name:28} {value:5.2f}")
            assert .8 * TARGET <= value <= 1.25 * TARGET, (name, value)
        print(f"{len(values)} {group}, range {min(values.values()):.2f}–{max(values.values()):.2f}, "
              f"mean {sum(values.values())/len(values):.2f}", flush=True)


if __name__ == "__main__":
    audit(json.loads((ROOT / "Config/card_base_config.json").read_text()), verbose=True)
