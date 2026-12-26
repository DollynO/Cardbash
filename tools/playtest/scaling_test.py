"""Exercise pre-mitigation inheritance and category-independent deck picks on two peers."""
import json
from pathlib import Path
from chaos_test import (PlaytestManager, Match, METEOR, DAGGER, LIFE, ids, configure,
                        draft, aim, cast, point, wait_for, finish)


def check(match):
    configure(match, {METEOR: {"baseDamage": 20, "baseAilmentChance": 0}})
    caster = draft(match, (LIFE, DAGGER, ids["Swift Boots"], METEOR), (METEOR, DAGGER, ids["Global Damage"], ids["Explosive Hits"]))
    aim(match, match.client, point(2000))
    cast(match, match.client, METEOR, point(2000))
    for peer in (match.host, match.client):
        expected = 112.5 - 20 * 1.15 * 1.3
        wait_for(lambda: abs(match.player(peer, 1)["health"] - expected) < .001)
        assert match.player(peer, caster)["health"] == 100
    rates = match.command(match.host, "draft_rates")
    assert sum(row["picked"] for row in rates) == 8
    assert all(row["picked"] <= row["offered"] for row in rates)
    finish(match)


def overrides(match, data):
    path = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
    path.write_text(json.dumps(data))


def tiers(match):
    overrides(match, {"items": {DAGGER: {"params": {"statIncrease": 195}}},
                      "abilities": {METEOR: {"baseDamage": 10, "baseAilmentChance": 0}}})
    caster = draft(match, (METEOR, LIFE), (METEOR, DAGGER))
    aim(match, match.client, point(2000))
    cast(match, match.client, METEOR, point(2000))
    for peer in (match.host, match.client):
        assert match.player(peer, caster)["crit_chance"] == 200
        wait_for(lambda: abs(match.player(peer, 1)["health"] - 75.5) < .001)
    finish(match)


def recursion(match):
    # A configured heal on hit and a pulse on overheal must terminate on the same root.
    overrides(match, {"items": {DAGGER: {"params": {"statIncrease": -5}},
                                ids["Critical Cascade"]: {"tags": ["OnHit"], "params": {"action": 3}},
                                ids["Explosive Hits"]: {"tags": ["OnOverheal"], "params": {"basis": 0, "radius": 250}}},
                      "abilities": {METEOR: {"baseDamage": 20, "baseAilmentChance": 0}}})
    caster = draft(match, (METEOR, DAGGER, LIFE, ids["Swift Boots"]),
                   (METEOR, DAGGER, ids["Critical Cascade"], ids["Explosive Hits"]))
    aim(match, match.client, point(2000))
    cast(match, match.client, METEOR, point(2000))
    match.command(match.host, "wait", {"frames": 90})
    for peer in (match.host, match.client):
        assert abs(match.player(peer, 1)["health"] - 90.7) < .001, match.player(peer, 1)
    counters = match.player(match.host, caster)["chaos"]
    assert counters["Accepted"] == 2 and not counters["Exhausted"], counters
    finish(match)


def vampire(match):
    configure(match, {METEOR: {"baseDamage": 20, "baseAilmentChance": 0}})
    caster = draft(match, (METEOR, DAGGER, LIFE, ids["Swift Boots"]),
                   (METEOR, DAGGER, ids["Blood Magic"], ids["Lifesteal"]))
    aim(match, match.client, point(2000))
    cast(match, match.client, METEOR, point(2000))
    for peer in (match.host, match.client):
        wait_for(lambda: abs(match.player(peer, caster)["health"] - 93.6) < .001)
    finish(match)


def specialization(match):
    overrides(match, {"items": {LIFE: {"params": {"lifeIncrease": 1}}}})
    draft(match, (LIFE,))
    for action, life, scale in (("disable", 100, 1), ("enable", 200, 1.1), ("remove", 100, 1)):
        match.command(match.host, "change_item", dict(player_id=1, guid=LIFE, action=action))
        for peer in (match.host, match.client):
            wait_for(lambda: match.player(peer, 1)["max_health"] == life)
            assert abs(match.player(peer, 1)["size"] - scale) < .001
    finish(match)


def categories(match):
    overrides(match, {"balance": {"categoryDraft": 1}})
    stats = {LIFE, DAGGER, ids["Chest Armor"], ids["Global Damage"], ids["Swift Boots"]}
    mechanics = {ids["Blood Magic"], ids["Explosive Hits"]}
    deck = stats | mechanics | {METEOR}
    match.start(1, dict.fromkeys(deck, 1))
    for peer in (match.host, match.client):
        hand = set(wait_for(lambda: match.hand(peer)))
        assert hand <= deck and len(hand) == 5 and len(hand & stats) >= 2 and hand & mechanics and METEOR in hand, hand
        match.choose(peer, METEOR)
    wait_for(lambda: match.command(match.host, "state")["phase"] == "Combat")
    finish(match)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        match = Match(manager.request, *(manager.launch(headless=True, build=False, seed=39)["instance_id"]
                                         for _ in range(2)))
        for scenario in (check, tiers, categories, recursion, vampire, specialization):
            scenario(match)
            print("PASS", scenario.__name__, flush=True)
    finally:
        manager.stop()
