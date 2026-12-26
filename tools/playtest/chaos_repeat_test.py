"""Successful manual casts, repeated melee and targeted area snapshots and charge spending."""
from chaos_test import (PlaytestManager, Match, METEOR, REPEAT, DAGGER, LIFE, FIREBALL, ids,
                        aim, cast, configure, draft, expect_health, finish, point, wait_for)


def repeats(match, attack):
    configure(match, {attack: {"baseDamage": 20, "baseAilmentChance": 0, "cooldown": 2}})
    caster = draft(match, (LIFE, DAGGER, LIFE), (attack, REPEAT, DAGGER))
    aim(match, match.client, point(2000))
    cast(match, match.client, attack, point(2000))
    wait_for(lambda: match.player(match.host, caster)["abilities"][0]["stacks"] == 0)
    # Aim away after casting. The repeated area should still hit the original location.
    if attack == METEOR:
        aim(match, match.client, point(2550))
    expect_health(match, 1, 95)
    print("PASS", attack, "20 + 10", flush=True)
    finish(match)


def rapid(match):
    configure(match, {FIREBALL: {"baseDamage": 20, "baseAilmentChance": 0, "cooldown": 4}})
    caster = draft(match, (LIFE, DAGGER, LIFE), (FIREBALL, ids["Machine Gun"], DAGGER))
    aim(match, match.client, point(2000))
    cast(match, match.client, FIREBALL, point(2000))
    expect_health(match, 1, 115)
    wait_for(lambda: match.player(match.host, caster)["abilities"][0]["stacks"] == 1)
    assert abs(match.player(match.host, caster)["abilities"][0]["cooldown"] - 1.6) < .001
    print("PASS Machine Gun 10 damage with 1.6s recharge", flush=True)
    finish(match)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        match = Match(manager.request, *(manager.launch(headless=True, build=False, seed=39)["instance_id"]
                                          for _ in range(2)))
        rapid(match)
        repeats(match, METEOR)
        repeats(match, ids["Consecrated Slash"])
    finally:
        manager.stop()
