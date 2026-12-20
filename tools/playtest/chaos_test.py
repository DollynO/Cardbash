"""Real draft, combat and replication checks for stackable builds."""
import json
from pathlib import Path
from combo_test import aim, cast, draft, finish
from stack_items_test import configure, expect_health, place, point, DAGGER
from smoke_test import FIREBALL, Match, wait_for
from server import PlaytestManager

catalog = json.loads((Path(__file__).resolve().parents[2] / "Config/card_base_config.json").read_text())
ids = {v["displayName"]: k for section in ("abilities", "items") for k, v in catalog[section].items()}
GLASS, PUNCH, TITAN, LIFE, METEOR, MULTI, REPEAT, DEBT = (
    ids[name] for name in ("Glass Cannon", "One Punch", "Living Titan", "Life Armour",
                           "Meteor", "Multishot", "Spell Overload", "Petrified Blood"))


def glass(match):
    configure(match, {METEOR: {"baseDamage": 20, "cooldown": 1, "baseAilmentChance": 0}})
    caster = draft(match, (TITAN, LIFE, TITAN, LIFE, TITAN), (GLASS, PUNCH, GLASS, DAGGER, METEOR))
    expect_health(match, caster, 25)
    expect_health(match, 1, 980)
    aim(match, match.client, point(2000))
    cast(match, match.client, METEOR, point(2000))
    wait_for(lambda: match.player(match.host, caster)["abilities"][0]["cooldown"] > 1)
    expect_health(match, 1, 480)
    finish(match)


def titan(match):
    caster = draft(match, (LIFE, DAGGER, LIFE, TITAN, LIFE, FIREBALL), (TITAN, LIFE, DAGGER, LIFE, FIREBALL, LIFE))
    for peer in (match.host, match.client):
        for pid in (1, caster):
            player = match.player(peer, pid)
            assert player["max_health"] == 480 and player["size"] == 1.75, player
    for action, expected in (("disable", 160), ("enable", 480), ("remove", 160)):
        match.command(match.host, "change_item", dict(player_id=1, guid=TITAN, action=action))
        expect_health(match, 1, expected)
    finish(match)


def volley(match):
    configure(match, {FIREBALL: {"cooldown": 2, "params": {"projectileSpeed": 230}}})
    caster = draft(match, (MULTI, REPEAT, MULTI, FIREBALL))
    place(match, 1, 1500)
    aim(match, match.client, point(2800))
    cast(match, match.client, FIREBALL, point(2800))
    match.command(match.host, "wait", {"frames": 35})
    state = match.command(match.host, "state")
    assert state["projectiles"] == 10, (state["projectiles"], state["players"])
    assert match.player(match.host, caster)["abilities"][0]["stacks"] == 0
    finish(match)


def debt(match):
    configure(match, {FIREBALL: {"baseDamage": 80, "baseAilmentChance": 0}})
    draft(match, (DEBT, LIFE), (FIREBALL, DAGGER))
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    expect_health(match, 1, 100)
    for i in range(1, 13):
        expect_health(match, 1, 100-5*i)
    finish(match)


def chains(match):
    directory = Path(match.command(match.host, "ping")["user_data"])
    (directory / "card_custom_config.json").write_text(json.dumps({
        "abilities": {FIREBALL: {"baseDamage": 10, "baseAilmentChance": 0}},
        "items": {DAGGER: {"params": {"statIncrease": -5}},
                  ids["Flamespit"]: {"params": {"power": 0}}}}))
    picks = (FIREBALL, ids["Combustion"], ids["Infernal Core"], ids["Flamespit"], DAGGER)
    caster = draft(match, (TITAN, LIFE, TITAN, LIFE, TITAN), picks)
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    expect_health(match, 1, 967)
    wait_for(lambda: match.player(match.host, 1)["health"] <= 956.5)
    counts = match.player(match.host, caster)["chaos"]
    assert counts["Cycles"] > 0 and counts["Exhausted"] == 0, counts
    finish(match)


def retaliation(match):
    configure(match, {FIREBALL: {"baseDamage": 20, "baseAilmentChance": 0}})
    picks = (FIREBALL, ids["Thorn King"], DAGGER)
    caster = draft(match, picks)
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    expect_health(match, 1, 80)
    expect_health(match, caster, 90)
    finish(match)


def mixed(match):
    configure(match, {FIREBALL: {"baseDamage": 20, "baseAilmentChance": 0}})
    draft(match, (ids["Hardened Skin"], LIFE, DAGGER), (FIREBALL, ids["Giant Slayer"], DAGGER))
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    wait_for(lambda: abs(match.player(match.host, 1)["health"] - 98.4) < .001)
    finish(match)


def strength(match):
    slash = ids["Consecrated Slash"]
    configure(match, {slash: {"baseDamage": 10, "baseAilmentChance": 0}})
    caster = draft(match, (LIFE, DAGGER, LIFE, TITAN, LIFE, slash, TITAN),
                   (LIFE, DAGGER, LIFE, TITAN, LIFE, slash, ids["Titanic Strength"]))
    aim(match, match.client, point(2000))
    cast(match, match.client, slash, point(2000))
    expect_health(match, 1, 800-58)
    expect_health(match, caster, 480)
    finish(match)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False, seed=39)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        for scenario in (chains, retaliation, mixed, strength, glass, volley, debt, titan):
            scenario(match)
            print("PASS", scenario.__name__, flush=True)
    finally:
        manager.stop()


