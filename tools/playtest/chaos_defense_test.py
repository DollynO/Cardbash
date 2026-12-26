"""Defensive combinations, charge advancement and movement triggers through normal input."""
from combo_test import AGONY, ICE_ARROW, SHATTER, DARK_EDGE, PLAGUEBURST, CORRUPTION, expect_cue
from chaos_test import (Match, PlaytestManager, FIREBALL, DAGGER, LIFE, TITAN, DEBT, ids, point,
                        configure, place, draft, aim, cast, expect_health, finish, wait_for)


def overlap(match):
    configure(match, {FIREBALL: {"baseDamage": 60, "cooldown": .1, "baseAilmentChance": 0}})
    caster = draft(match, (LIFE, DEBT, LIFE, ids["Frenzy"], LIFE, ids["Pain to Power"], LIFE),
                   (FIREBALL, DAGGER, LIFE, DAGGER, LIFE, DAGGER, FIREBALL))
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    expect_health(match, 1, 135)
    cast(match, match.client, FIREBALL, point(2000))
    wait_for(lambda: match.player(match.host, 1)["health"] <= 120)
    match.command(match.host, "wait", {"frames": 380})
    expect_health(match, 1, 30)
    expect_health(match, caster, 125)
    finish(match)


def overflow(match):
    configure(match, {FIREBALL: {"baseDamage": 20, "cooldown": .1, "baseAilmentChance": 0}})
    caster = draft(match, (FIREBALL, LIFE, DAGGER, LIFE),
                   (FIREBALL, DAGGER, ids["Lifesteal"], ids["Overflow"]))
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    expect_health(match, 1, 105)
    aim(match, match.host, point(2150))
    cast(match, match.host, FIREBALL, point(2150))
    wait_for(lambda: abs(match.player(match.host, caster)["health"] - 81.6) < .001)
    finish(match)


def aftershock(match):
    blink = ids["Blink"]
    configure(match, {blink: {"cooldown": .1}})
    caster = draft(match, (LIFE, DAGGER, LIFE), (blink, DAGGER, ids["Aftershock"]))
    place(match, caster, 2080)
    aim(match, match.client, point(2400))
    cast(match, match.client, blink, point(2400))
    expect_health(match, 1, 107)
    assert match.player(match.host, caster)["position"]["x"] > 2300
    finish(match)


def recharge(match):
    configure(match, {FIREBALL: {"baseDamage": 20, "cooldown": 4, "baseAilmentChance": 0}})
    caster = draft(match, (FIREBALL, DAGGER, ids["Pain to Power"], ids["Frenzy"]),
                   (FIREBALL, DAGGER, TITAN, LIFE))
    aim(match, match.host, point(2400, 750))
    cast(match, match.host, FIREBALL, point(2400, 750))
    before = match.command(match.host, "state")
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    expect_health(match, 1, 80)
    after = match.command(match.host, "state")
    def remaining(state):
        return next(p for p in state["players"] if p["id"] == 1)["abilities"][0]["cooldown"]
    elapsed = (after["physics_frame"]-before["physics_frame"])/60
    expected = (remaining(before)-elapsed-.5)/1.1
    assert abs(expected-remaining(after)) < .07, (expected, remaining(after))
    finish(match)


def residual(match):
    residual_id = ids["Residual Energy"]
    for primer, spender, cue in ((ICE_ARROW, SHATTER, "Shatter"), (AGONY, DARK_EDGE, "DarkEdge"),
                                 (CORRUPTION, PLAGUEBURST, "Detonation")):
        configure(match, {primer: {"cooldown": 5, "maxStack": 1, "baseAilmentChance": 1}, spender: {"cooldown": .1}})
        draft(match, (residual_id, spender, residual_id, primer))
        aim(match, match.host, point(2150))
        cast(match, match.host, primer, point(2150))
        wait_for(lambda: match.command(match.host, "hud")["combo_hints"])
        before = match.command(match.host, "state")
        cast(match, match.host, spender, point(2150))
        expect_cue(match, match.host, cue, 1)
        after = match.command(match.host, "state")
        def cooldown(state):
            player = next(p for p in state["players"] if p["id"] == 1)
            return next(a["cooldown"] for a in player["abilities"] if a["guid"] == primer)
        advance = cooldown(before)-cooldown(after)-(after["physics_frame"]-before["physics_frame"])/60
        assert abs(advance-.3)<.04, (cue, advance)
        print("PASS", cue, "two Residual Energy copies", advance, flush=True)
        finish(match)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False, seed=39)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        for scenario in (residual, overflow, aftershock, recharge, overlap):
            scenario(match)
            print("PASS", scenario.__name__, flush=True)
    finally:
        manager.stop()
