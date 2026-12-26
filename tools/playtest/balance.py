"""Deterministic marginal estimates for a standard 20 damage, 1s training attack.

This is a sensitivity model, not a replacement for the Godot multiplayer tests.
Assume full uptime, one primary target, one nearby enemy and one incoming hit/s.
"""
import json
import math
import random
from collections import Counter
from pathlib import Path
from statistics import mean, median

config = json.loads((Path(__file__).resolve().parents[2] / "Config/card_base_config.json").read_text())
balance = config["balance"]
cards = {entry["displayName"]: entry for entry in config["items"].values()}
budget = config["catchUp"]["ItemPoints"]
builds = {
    "Living Titan": ["Life Armour", "Life Armour", "Chest Armor", "Regeneration", "Living Fortress", "Blood Nova", "Thorns"],
    "Glass Cannon": ["Glass Cannon", "Global Damage", "Crit Dagger", "Crit Bonus", "Critical Cascade", "Explosive Hits"],
    "Vampire": ["Lifesteal", "Healing", "Blood Magic", "Overflow", "Life Armour", "Cooldown Reduction"],
    "Projectile Storm": ["Machine Gun", "Shotgun", "Projectile Speed", "Multishot", "Returning Projectiles", "Explosive Hits"],
    "Plague Lord": ["Endless Agony", "Shaman Puppet", "Ailment Duration", "Ailment Damage", "Ailment Spread", "Plague Engine"],
    "Speed Demon": ["Swift Boots"] * 7 + ["Movement Trails", "Kinetic Impact"],
    "Pure Stat Monster": ["Life Armour", "Chest Armor", "Global Damage", "Crit Dagger", "Swift Boots"] * 3,
    "Keystone Collector": ["Blood Magic", "Thorns", "Living Fortress", "Critical Cascade", "Arcane Conductor", "Overflow"],
}


def value(name, key):
    params = cards[name]["params"]
    if key in params:
        return params[key]
    if key + "PointsPerPercent" in params:
        return budget / params[key + "PointsPerPercent"] / 100
    return budget / params[key + "PointsPerUnit"]


def effective(hp, defense, hit):
    return hp * (1 + defense / (5 * hit))


def measure(build, hit=20):
    n = Counter(build)

    def bonus(name, key="power"):
        return n[name] * value(name, key)

    def factor(name, key="power"):
        return value(name, key) ** n[name]

    def milestone(name, stat):
        return balance[name] if stat >= balance[name + "At"] else 0

    hp = 100 * (1 + bonus("Life Armour", "lifeIncrease") + bonus("Living Titan")) * factor("Glass Cannon", "life")
    armor = bonus("Chest Armor", "statIncrease") * factor("Juggernaut")
    shield = bonus("EnergyCore", "statIncrease")
    speed = 150 * (1 + bonus("Swift Boots", "statIncrease") / 100) * factor("Juggernaut", "speed") * factor("Living Titan", "speed")
    crit = 5 + bonus("Crit Dagger", "statIncrease")
    extra = 1 + bonus("Crit Bonus", "amount") + milestone("Impact", crit) + milestone("Precision", crit)
    expected = 1 + (min(1, crit / 100) + max(0, crit / 100 - 1) * balance["tierScale"]) * extra
    global_damage = bonus("Global Damage", "amount")
    scale = (1 + global_damage) * (1 + milestone("Power", global_damage)) * factor("Glass Cannon")
    cooldown = (1 - value("Cooldown Reduction", "amount")) ** n["Cooldown Reduction"]
    cooldown *= factor("Machine Gun", "recharge") * factor("Blood Magic") * factor("One Punch", "recharge")
    frequency = 1 / max(balance["minimumCooldown"], cooldown)
    projectile = "Shotgun" in n or "Multishot" in n
    shots = 1 + bonus("Shotgun", "shots") + n.get("Multishot", 0) if projectile else 1
    base = 20 + shield * bonus("Arcane Conductor") + armor * milestone("Physical", armor)
    if not projectile:
        base += armor * bonus("Living Fortress")
    base += speed * bonus("Kinetic Impact") * min(1, speed / frequency / value("Kinetic Impact", "distance"))
    direct = base * scale * factor("Machine Gun") * factor("One Punch") * factor("Multishot")
    explosion = direct * (expected * bonus("Explosive Hits") +
                          (expected - 1 + min(1, crit / 100)) * bonus("Critical Cascade"))
    per_cast = shots * (direct * expected + explosion)
    chance = bonus("Shaman Puppet", "ailmentChance")
    dot = (chance * 10 * frequency * shots * factor("Multishot") * factor("Endless Agony") * scale * expected *
           (1 + bonus("Ailment Damage", "amount") + milestone("Intensity", chance)) *
           (1 + bonus("Ailment Duration", "amount") + milestone("Duration", chance)))
    passive = armor * (bonus("Thorns") + milestone("Reflect", armor)) * scale
    passive += milestone("Afterimage", speed) * speed / value("Movement Trails", "distance") * scale
    passive += (bonus("Movement Trails") + milestone("Trail", speed)) * speed / value("Movement Trails", "distance") * scale
    healing = bonus("Healing", "amount")
    rate = milestone("Regen", hp) + bonus("Immortal Flesh")
    regen = hp * (rate + (rate or .01) * (bonus("Regeneration", "amount") + milestone("Recovery", healing)))
    dps = per_cast * frequency + passive + dot
    hps = (regen + dps * bonus("Lifesteal", "amount")) * (1 + healing)
    cost = frequency * hp * bonus("Blood Magic", "cost")
    if hps > 0:
        dps += hp * bonus("Blood Nova", "lifeFraction") * scale / value("Blood Nova", "interval")
    ehp = effective(hp, armor, hit)
    incoming = hit * hp / ehp
    procs = frequency * shots * (bool(n["Explosive Hits"]) + min(1, crit / 100) * bool(n["Critical Cascade"]))
    return dict(dps=dps, procs=procs,  burst=per_cast * math.ceil(2 * frequency), two_targets=dps + explosion * shots * frequency,
                physical_ehp=ehp, elemental_ehp=effective(hp, shield, hit), healing=hps, mitigated=hit-incoming,
                survival=hp / (incoming + cost - hps) if incoming + cost > hps else None,
                ailment=dot, speed=speed, casts=frequency, hits=shots * frequency)


def duel(build, seed):
    """Time-to-kill race against seeded training bots with a one-second attack cadence."""
    rng = random.Random(seed)
    wins = 0
    for _ in range(40):
        hit = rng.uniform(10, 40)
        stats = measure(build, hit)
        opponent = rng.uniform(75, 200)
        # Compare time to defeat the bot against incoming sustained physical damage.
        # Healing and life costs are included in survival from the hit-size scenario.
        if stats["survival"] is None or opponent / max(.001, stats["dps"]) < stats["survival"]:
            wins += 1
    return wins / 40


def cp_range(category):
    base = budget * balance["cpPerPoint"]
    return [base * balance["cp" + category + suffix] for suffix in ("Min", "Max", "SynergyMin", "SynergyMax")]


def evaluate(card, seed=39):
    rng = random.Random(seed)
    scenarios = list(builds.values())
    pool = list(dict.fromkeys(name for build in scenarios for name in build))
    for size in (0, 3, 8, 15):
        scenarios.extend(rng.choices(pool, k=size) for _ in range(20))
    changes = {}
    undefined = Counter()
    for index, build in enumerate(scenarios):
        before, after = measure(build), measure(build + [card])
        before["race_win_rate"] = duel(build, seed + index)
        after["race_win_rate"] = duel(build + [card], seed + index)
        for key, baseline in before.items():
            if not baseline or after[key] is None:
                undefined[key] += 1
                continue
            changes.setdefault(key, []).append(after[key] / baseline - 1)
    return {key: dict(median=median(values), mean=mean(values), p95=sorted(values)[math.ceil(.95 * len(values))-1],
                      undefined=undefined[key]) for key, values in changes.items()}


if __name__ == "__main__":
    print("Normal CP", budget * balance["cpPerPoint"])
    for category in ("Stat", "ConditionalStat", "AbilityUpgrade", "PassiveEffect", "Keystone"):
        print(category, "CP standalone and synergy ranges", cp_range(category))
    for hit in (5, 20, 50, 100):
        print("Hit", hit, "EHP for 30 matching defense", round(effective(100, 30, hit), 2))
    for name, build in builds.items():
        stats = measure(build)
        print(name, "race", duel(build, 39), {k: round(stats[k], 2) for k in ("dps", "physical_ehp", "healing", "speed")})
    for name in ("Life Armour", "Chest Armor", "Global Damage", "Crit Dagger", "Crit Bonus", "Explosive Hits", "Living Fortress"):
        key = "physical_ehp" if name in ("Life Armour", "Chest Armor") else "dps"
        print(name, key, {k: round(v, 4) for k, v in evaluate(name)[key].items()})
