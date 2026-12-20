"""Measure four simultaneous Fireball players with and without item stacks."""
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack
from statistics import quantiles, mean
from time import monotonic
from chaos_test import FIREBALL, MULTI, REPEAT, TITAN, ids, Match, PlaytestManager, configure, point
from loopback_relay import LoopbackRelay
from smoke_test import prepare_peers, wait_for


def run(stacked):
    with ExitStack() as stack:
        manager = PlaytestManager()
        stack.callback(manager.stop)
        peers = [manager.launch(headless=True, build=False, seed=91)["instance_id"] for _ in range(4)]
        host = peers[0]
        command = manager.request
        configure(Match(command, *peers[:2]), {FIREBALL: {"baseDamage": .1, "cooldown": .45,
                  "baseAilmentChance": 0, "params": {"projectileLifetime": 2, "projectileSpeed": 500}}})
        relays = [stack.enter_context(LoopbackRelay(0, 0)) for _ in peers[1:]]
        decks = [[FIREBALL, MULTI, REPEAT, MULTI, ids["Recursive Ammunition"], ids["Combustion"]],
                 [FIREBALL, TITAN, ids["Thorn King"], ids["Immortal Flesh"], ids["Blood Nova"], TITAN]]
        choices = [decks[i % 2] if stacked else [FIREBALL] for i in range(4)]
        prepare_peers(command, peers, [dict(team=i//2, cards={c: d.count(c) for c in d})
                                       for i, d in enumerate(choices)], relays)
        command(host, "start_match", dict(cards_per_round=len(choices[0]), arena_delay=300))
        for draw in zip(*choices):
            for peer, card in zip(peers, draw):
                Match(command, *peers[:2]).choose(peer, card)
        wait_for(lambda: command(host, "state")["phase"] == "Combat")
        positions = [point(x, y) for x in (1850, 2200) for y in (900, 1100)]
        for peer, pos in zip(peers, positions):
            command(host, "place_player", dict(player_id=command(peer, "state")["peer_id"], position=pos))
        pool = stack.enter_context(ThreadPoolExecutor(4))
        def attack(i):
            command(peers[i], "input", dict(actions=["Ability1"], aim=positions[3-i if i < 2 else i-2], aim_space="world", frames=5))
        def traffic():
            return sum(sum(r.ip_bytes) for r in relays)
        command(host, "state", {"measure_ticks": True})
        start = monotonic()
        initial = traffic()
        samples = []
        while monotonic()-start < 60:
            list(pool.map(attack, range(4)))
            command(host, "wait", {"frames": 14})
            state = command(host, "state")
            assert state["phase"] == "Combat", state["phase"]
            samples.append((state["physics_ms"], state["entities"]))
        ticks = command(host, "state", {"measure_ticks": False})
        ms, counts = zip(*samples)
        print(dict(stacked=stacked, tick_stats=ticks, seconds=monotonic()-start, samples=len(ms), mean_ms=mean(ms),
                   p95_ms=quantiles(ms, n=20)[18], peak=max(counts), bytes_sec=(traffic()-initial)/(monotonic()-start),
                   counters=[p["chaos"] for p in state["players"]]), flush=True)
        for _ in range(12):
            command(host, "wait", {"frames": 60})
            if command(host, "state")["entities"] == 0:
                break
        rest = command(host, "state")
        print("remaining entities", rest["entities"], "health", [p["health"] for p in rest["players"]], flush=True)
        assert rest["entities"] == 0 and max(counts)>0
        if stacked:
            assert all(p["chaos"]["Accepted"] for p in state["players"])


if __name__ == "__main__":
    run(False)
    run(True)
