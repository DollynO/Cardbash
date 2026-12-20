"""Lethal deferred damage must retain credit after the source dies."""
from chaos_test import (PlaytestManager, Match, FIREBALL, DAGGER, DEBT, configure, aim, point, cast,
                        wait_for, place)
from smoke_test import prepare_peers


def run():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False, seed=56)["instance_id"] for _ in range(4)]
        host, victim, ally, observer = peers
        command = manager.request
        match = Match(command, host, victim)
        configure(match, {FIREBALL: {"baseDamage": 100, "baseAilmentChance": 0}})
        choices = [(FIREBALL, DAGGER), (DEBT, DAGGER), (FIREBALL, DAGGER), (DEBT, DAGGER)]
        prepare_peers(command, peers, [dict(team=i%2, cards=dict.fromkeys(cards, 4))
                                       for i, cards in enumerate(choices)], [None]*3)
        command(host, "start_match", {"cards_per_round": 2})
        for picks in zip(*choices):
            for peer, card in zip(peers, picks):
                match.choose(peer, card)
        wait_for(lambda: command(host, "state")["phase"] == "Combat")
        victim_id = command(victim, "state")["peer_id"]
        place(match, 1, 2000)
        place(match, victim_id, 2200)
        aim(match, host, point(2200))
        cast(match, host, FIREBALL, point(2200))
        wait_for(lambda: match.player(host, victim_id)["health"] == 75)
        command(host, "eliminate_players", {"players": [1]})
        wait_for(lambda: match.player(observer, victim_id)["health"] == 6.25)
        wait_for(lambda: match.player(observer, victim_id)["health"] == 0)
        command(host, "wait", {"frames": 60})
        for peer in peers:
            assert match.player(peer, 1)["kills"] == 1
            assert match.player(peer, victim_id)["deaths"] == 1
            assert command(peer, "state")["scores"]["0"] == 10
        print("PASS lethal payment 12, dead attacker credited once on all four peers", flush=True)
    finally:
        manager.stop()


if __name__ == "__main__":
    run()
