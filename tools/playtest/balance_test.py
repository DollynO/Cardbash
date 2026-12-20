"""Audit ordinary picks and measure a controlled exchange on two Godot peers."""
from math import hypot
from card_balance import audit

from chaos_test import (DAGGER, FIREBALL, LIFE, METEOR, REPEAT, TITAN, Match, PlaytestManager,
                        aim, cast, catalog, configure, draft, expect_health, finish, ids, point, wait_for)


def exchange(match, copies):
    # A 40 damage reference spell gives 20 per repeat. Cancel default crit variance.
    configure(match, {FIREBALL: {"baseDamage": 40, "baseAilmentChance": 0}})
    attacks = [FIREBALL, DAGGER] + [REPEAT, DAGGER] * copies
    defenses = [LIFE, DAGGER] + [ids["Ice Orb"], DAGGER] * copies
    draft(match, defenses, attacks)
    expect_health(match, 1, 120)
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    repeats = (copies + 1) // 2
    match.command(match.host, "wait", {"frames": 95})
    expect_health(match, 1, 120 - 40 - 20 * repeats)
    print(f"PASS Life +20, Overload x{copies}, damage {120 - match.player(match.host, 1)['health']}", flush=True)
    finish(match)


def scatter(match, enlarged):
    configure(match, {METEOR: {"maxStack": 9, "cooldown": .1, "params": {"activationTime": 2}}})
    draft(match, [METEOR, TITAN, ids["Giant's Reach"] if enlarged else DAGGER])
    wait_for(lambda: match.player(match.host, 1)["abilities"][0]["stacks"] == 9)
    aim(match, match.host, point(2300))
    cast(match, match.host, METEOR, point(2300))
    radius = 115 * (1.75 if enlarged else 1)

    def impacts(peer):
        centers = match.command(peer, "arena")["centers"]
        return sorted((round(p["x"], 2), round(p["y"], 2)) for p in centers) if len(centers) == 9 else None

    centers = wait_for(lambda: impacts(match.host))
    assert centers == wait_for(lambda: impacts(match.client)), centers
    offsets = [(x-2300, y-1000) for x, y in centers]
    distances = sorted(hypot(x, y) for x, y in offsets)
    assert distances[0] < .1 < distances[1] and distances[-1] <= radius + .1, centers
    assert distances[-1] > .6 * radius and distances[1] < .8 * radius, distances
    assert any(abs(x*v-y*u) > 1 for x, y in offsets for u, v in offsets), offsets
    print(f"PASS nine impacts, spread {radius}, farthest {distances[-1]:.1f}", flush=True)
    finish(match)


def items(match):
    # Use the stock config here, before the controlled tests cancel crit chance.
    stats = [LIFE, DAGGER, ids["EnergyCore"], ids["Chest Armor"], ids["Shaman Puppet"]]
    remaining = [key for key in catalog["items"] if key not in stats]
    pool = stats + remaining
    for start in range(0, len(pool), 10):
        left = pool[start:start+5]
        right = pool[start+5:start+10]
        right += left[:len(left)-len(right)]
        client = draft(match, left, right)
        for peer in (match.host, match.client):
            for player, deck in ((1, left), (client, right)):
                wait_for(lambda: sorted(match.player(peer, player)["inventory"]) == sorted(deck))
            if start == 0:
                hero = match.player(peer, 1)
                for key, expected in dict(max_health=120, crit_chance=15, energy_shield=50,
                                          armor=50, ailment_chance=.2).items():
                    assert abs(hero[key] - expected) < .001, (key, hero[key])
        print("PASS item drafts through", min(start+10, len(pool)), flush=True)
        finish(match)


def roster(match):
    # Draft the real level-one roster. Compare authoritative recharge values and
    # their replicas before measuring direct contacts against a stationary target.
    abilities = catalog["abilities"]
    for start in range(0, len(abilities), 4):
        picks = list(abilities)[start:start+4]
        configure(match, {})
        target = draft(match, picks + [DAGGER], [TITAN, LIFE, TITAN, LIFE, TITAN])
        for peer in (match.host, match.client):
            slots = wait_for(lambda: match.player(peer, 1)["abilities"])
            assert {slot["guid"] for slot in slots} == set(picks), slots
            for slot in slots:
                assert abs(slot["max_cooldown"] - abilities[slot["guid"]]["cooldown"]) < .01, slot
        print("PASS recharge", [abilities[key]["displayName"] for key in picks], flush=True)
        for key in picks:
            card = abilities[key]
            if card["displayName"] not in ("Fireball", "Fire Slash", "Lightning Strike", "Consecrated Slash"):
                continue
            before = match.player(match.host, target)["health"]
            aim(match, match.host, point(2150))
            cast(match, match.host, key, point(2150))
            expect_health(match, target, before - card["baseDamage"])
            print("PASS contact", card["displayName"], card["baseDamage"], flush=True)
        finish(match)


if __name__ == "__main__":
    audit(catalog)
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False, seed=39)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        items(match)
        roster(match)
        for enlarged in (False, True):
            scatter(match, enlarged)
        for copies in range(6):
            exchange(match, copies)
    finally:
        manager.stop()
