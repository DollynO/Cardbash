"""Branch termination, periodic attacks and sustain on real peers."""
import json
from pathlib import Path
from chaos_test import (Match, PlaytestManager, FIREBALL, DAGGER, LIFE, TITAN, ids, point,
                        configure, place, draft, aim, cast, expect_health, finish, wait_for)
from smoke_test import prepare_peers


def split(match):
    configure(match, {FIREBALL: {"baseDamage": 8, "baseAilmentChance": 0}})
    caster = draft(match, (TITAN, LIFE, TITAN), (FIREBALL, ids["Recursive Ammunition"], DAGGER))
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    match.command(match.host, "wait", {"frames": 100})
    accepted = match.player(match.host, caster)["chaos"]["Accepted"]
    assert 2 <= accepted <= 14, accepted
    assert match.player(match.host, 1)["health"] >= 312.5-32
    print("PASS recursive descendants", accepted, flush=True)
    finish(match)


def regen(match, standalone=False):
    configure(match, {FIREBALL: {"baseDamage": 50 if standalone else 100, "baseAilmentChance": 0}})
    build = (ids["Regeneration"],) if standalone else (LIFE, TITAN, LIFE, ids["Immortal Flesh"], LIFE)
    caster = draft(match, build,
                   (FIREBALL,) if standalone else (FIREBALL, DAGGER, LIFE, DAGGER, LIFE))
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    wait_for(lambda: match.player(match.host, 1)["health"] < (90 if standalone else 200))
    first = match.command(match.host, "state")
    match.command(match.host, "wait", {"frames": 45})
    last = match.command(match.host, "state")
    def hp(state):
        return next(p["health"] for p in state["players"] if p["id"] == 1)
    rate = (hp(last)-hp(first))*60/(last["physics_frame"]-first["physics_frame"])
    assert abs(rate - (.3 if standalone else 2.375)) < .01, rate
    expect_health(match, caster, 100 if standalone else 125)
    print("PASS injured player HP/s", rate, flush=True)
    finish(match)


def nova(match):
    configure(match, {FIREBALL: {"baseDamage": 20, "baseAilmentChance": 0}})
    caster = draft(match, (FIREBALL, DAGGER, LIFE, DAGGER),
                   (FIREBALL, DAGGER, ids["Lifesteal"], ids["Blood Nova"]))
    place(match, caster, 2120)
    aim(match, match.host, point(2120))
    cast(match, match.host, FIREBALL, point(2120))
    expect_health(match, caster, 80)
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    wait_for(lambda: abs(match.player(match.host, caster)["health"] - 82.56) < .001)
    expect_health(match, 1, 80.5)
    assert match.player(match.host, caster)["chaos"]["Accepted"] == 1
    print("PASS effective lifesteal, single Blood Nova, cooldown blocks repeat", flush=True)
    finish(match)


def chain(match, observer):
    command = match.command
    host = match.host
    peers = [host, match.client, observer]
    directory = Path(command(host, "ping")["user_data"])
    (directory / "card_custom_config.json").write_text(json.dumps({
        "abilities": {FIREBALL: {"baseDamage": 10, "baseAilmentChance": 0}},
        "items": {ids["Flamespit"]: {"params": {"power": 0}}}}))
    picks = [FIREBALL, ids["Explosive Hits"], ids["Infernal Core"], ids["Flamespit"], ids["Conductor"]]
    prepare_peers(command, peers, [dict(team=int(i>0), cards=dict.fromkeys(picks, 2)) for i in range(3)], [None, None])
    command(host, "start_match", {"cards_per_round": 5})
    for pick in picks:
        for peer in peers:
            match.choose(peer, pick)
    wait_for(lambda: command(host, "state")["phase"] == "Combat")
    first, second = [command(p, "state")["peer_id"] for p in peers[1:]]
    place(match, 1, 1800)
    place(match, first, 2050)
    place(match, second, 2050, 1150)
    aim(match, host, point(2050))
    cast(match, host, FIREBALL, point(2050))
    wait_for(lambda: match.player(observer, second)["health"] <= 85)
    wait_for(lambda: match.player(observer, first)["health"] <= 81.5)
    counts = match.player(host, 1)["chaos"]
    assert counts["Cycles"] > 0 and counts["Exhausted"] == 0, counts
    print("PASS impact, Explosive Hits, Burn, Flamespit, Conductor on three peers", flush=True)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False, seed=39)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        split(match)
        regen(match)
        regen(match, standalone=True)
        nova(match)
        chain(match, manager.launch(headless=True, build=False, seed=39)["instance_id"])
    finally:
        manager.stop()
