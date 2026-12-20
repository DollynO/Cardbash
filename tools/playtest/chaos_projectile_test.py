"""Wall bounce and native split alongside recursive and piercing projectile items."""
from chaos_test import (PlaytestManager, Match, DAGGER, LIFE, TITAN, ids, draft, aim, point, cast,
                        wait_for, configure, finish, place)
from combo_test import ICE_ARROW
from smoke_test import prepare_peers


def wall(match):
    ric = ids["Ric-O-Spam"]
    configure(match, {ric: {"cooldown": .25, "baseAilmentChance": 0,
                            "params": {"spreadDegrees": 1, "projectileSpeed": 250, "projectileLifetime": 2}}})
    caster = draft(match, (LIFE, DAGGER, LIFE), (ric, ids["Recursive Ammunition"], DAGGER))
    match.command(match.host, "arena", {"passage": point(2150, 1200)})
    aim(match, match.client, point(2150, 1300))
    cast(match, match.client, ric, point(2150, 1300))
    wait_for(lambda: match.command(match.host, "state")["projectiles"] >= 2)
    assert match.player(match.host, caster)["chaos"]["Accepted"] == 0
    match.command(match.host, "wait", {"frames": 150})
    assert match.command(match.host, "state")["projectiles"] == 0
    print("PASS Ric-O-Spam native wall split and lifetime, no enemy-impact recursion", flush=True)
    finish(match)


def pierce(match, observer):
    host, client = match.host, match.client
    command = match.command
    configure(match, {ICE_ARROW: {"baseDamage": 4, "cooldown": .25, "baseAilmentChance": 0,
                                   "params": {"bounceCount": 0, "pierceCount": 2}}})
    choices = [(ICE_ARROW, DAGGER, ids["Recursive Ammunition"]), (TITAN, LIFE, TITAN), (TITAN, LIFE, TITAN)]
    peers = [host, client, observer]
    prepare_peers(command, peers, [dict(team=int(i>0), cards={c: picks.count(c) for c in picks})
                                   for i, picks in enumerate(choices)], [None, None])
    command(host, "start_match", {"cards_per_round": 3})
    for draw in zip(*choices):
        for peer, pick in zip(peers, draw):
            match.choose(peer, pick)
    wait_for(lambda: command(host, "state")["phase"] == "Combat")
    victims = [command(p, "state")["peer_id"] for p in peers[1:]]
    place(match, 1, 1800)
    for i, player in enumerate(victims):
        place(match, player, 2000+i*220)
    aim(match, host, point(2450))
    cast(match, host, ICE_ARROW, point(2450))
    for victim in victims:
        wait_for(lambda: match.player(observer, victim)["health"] <= 596)
    command(host, "wait", {"frames": 80})
    count = match.player(host, 1)["chaos"]["Accepted"]
    assert 2 <= count <= 14, count
    print("PASS penetrating two enemies and bounded recursive descendants", count, flush=True)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        match = Match(manager.request, *(manager.launch(headless=True, build=False, seed=39)["instance_id"]
                                          for _ in range(2)))
        wall(match)
        pierce(match, manager.launch(headless=True, build=False, seed=39)["instance_id"])
    finally:
        manager.stop()
