"""Verify match startup, arena placement, scoring and movement across four real peers."""
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack
import math
import time
from itertools import combinations

from loopback_relay import LoopbackRelay
from server import PlaytestManager
from smoke_test import FIREBALL, prepare_peers, wait_for

ARMOR = "798BBD60-2903-41B1-927F-06A27007B282"
MAP_EDGES = [0, 0, 4128, 2144]  # GroundLayer is 258 by 134 square 16-pixel tiles.


def positions(state):
    return {p["id"]: (p["position"]["x"], p["position"]["y"]) for p in state["players"]}


def check_spawns(command, peers):
    state = command(peers[0], "state")
    expected = positions(state)
    assert len(expected) == len(peers)
    for first, second in combinations(expected.values(), 2):
        assert math.dist(first, second) >= 64, (first, second)
    for x, y in expected.values():
        assert 32 <= x <= MAP_EDGES[2] - 32 and 32 <= y <= MAP_EDGES[3] - 32, (x, y)
    by_team = {}
    for player in state["players"]:
        by_team.setdefault(player["team"], []).append(expected[player["id"]])
    closest_enemies = []
    for team, members in by_team.items():
        for first, second in combinations(members, 2):
            assert math.dist(first, second) <= 200, members
        enemies = [p for other_team, other_members in by_team.items() if other_team != team for p in other_members]
        if enemies:
            closest_enemies.extend(min(math.dist(p, enemy) for enemy in enemies) for p in members)
    if closest_enemies:
        assert min(closest_enemies) > 800, closest_enemies
        assert max(closest_enemies) < 1.8 * min(closest_enemies), closest_enemies
    for peer in peers:
        wait_for(lambda: positions(command(peer, "state")) == expected)
        arena = command(peer, "arena")
        assert arena["bounds"] == MAP_EDGES and not arena["obstructed"], arena
        left, top, right, bottom = arena["camera"]
        assert left < 0 and top < 0 and right > MAP_EDGES[2] and bottom > MAP_EDGES[3], arena
    print(f"PASS: team sizes {[len(team) for team in by_team.values()]}, "
          f"nearest opponent per player {[round(distance) for distance in closest_enemies]} px", flush=True)


def check_startup_disconnect(command, peers, after_spawn):
    host, observer, departing, gate = peers
    with ExitStack() as stack:
        relays = [stack.enter_context(LoopbackRelay(delay=0, drop_every=0)) for _ in peers[1:]]
        prepare_peers(command, peers, [{"team": i % 2} for i in range(4)], relays)
        departure_id = command(departing, "state")["peer_id"]
        survivors = [host, observer, gate]
        last_event = {p: max((e["time_ms"] for e in command(p, "events")), default=-1) for p in survivors}

        # Hold one client in the lobby while everyone else loads the match.
        gate_relay = relays[2] if after_spawn else relays[1]
        gate_relay.downstream_paused.set()
        with ThreadPoolExecutor(max_workers=1) as worker:
            started = worker.submit(command, host, "start_match")
            waiting = wait_for(lambda: (s if (s := command(observer, "state"))["stage"] == "game" else None))
            assert waiting["phase"] == "Loading" and not waiting["players"]
            if after_spawn:
                wait_for(lambda: command(departing, "state")["stage"] == "game")
                # Let the host spawn everyone, but withhold those spawns from the departing client.
                relays[1].downstream_paused.set()
                gate_relay.downstream_paused.clear()
                spawned = wait_for(lambda: (s if len((s := command(observer, "state"))["players"]) == 4 else None))
                assert spawned["phase"] == "Loading" and not command(departing, "state")["players"]
                first_positions = positions(spawned)
                del first_positions[departure_id]
            else:
                assert command(departing, "state")["stage"] == "lobby"
            command(departing, "leave")
            started.result()
        for peer in survivors:
            state = wait_for(lambda: (s if (s := command(peer, "state"))["phase"] == "Draft" and s["hand"] else None))
            assert state["round_label"] == "Round 1" and len(state["players"]) == 3
            assert departure_id not in positions(state)
            if after_spawn:
                assert positions(state) == first_positions
            rounds = [e for e in command(peer, "events") if e["time_ms"] > last_event[peer]
                      and e["name"] == "RoundStartEventHandler"]
            assert len(rounds) == 1, rounds
        command(host, "leave")
        for peer in peers:
            wait_for(lambda: command(peer, "state")["stage"] == "menu")
    print(f"PASS: disconnect {'after' if after_spawn else 'before'} spawning; survivors entered draft once", flush=True)


def measure(command, peers, relays, moving):
    host, mover, observer, _ = peers
    mover_id = command(mover, "state")["peer_id"]
    client_start = command(observer, "state")["allocated_bytes"]
    start = command(host, "state")
    byte_start = sum(r.downstream_bytes for r in relays)
    began = time.monotonic()
    errors = []
    with ThreadPoolExecutor(max_workers=1) as executor:
        if moving:
            motion = executor.submit(command, mover, "input", {"actions": ["MoveRight"], "frames": 150})
            for _ in range(12):
                time.sleep(0.15)
                def position(peer):
                    p = next(p for p in command(peer, "state")["players"] if p["id"] == mover_id)
                    return p["position"]["x"], p["position"]["y"]
                errors.append(math.dist(position(host), position(observer)))
            motion.result()
        else:
            command(host, "wait", {"frames": 150})
    elapsed = time.monotonic() - began
    end = command(host, "state")
    def sends(snapshot):
        return sum(p["observer_sends"] for p in snapshot["players"])
    calls = (sends(end) - sends(start)) * 60 / (end["physics_frame"] - start["physics_frame"])
    bandwidth = (sum(r.downstream_bytes for r in relays) - byte_start) / elapsed
    allocated = (command(observer, "state")["allocated_bytes"] - client_start) / elapsed
    print(f"{'moving' if moving else 'idle'}: observer RPCs/60 ticks={calls:.1f}, "
          f"aggregate downstream UDP bytes/s={bandwidth:.0f}, client main-thread allocated bytes/s={allocated:.0f}, "
          f"max sampled observer error={max(errors, default=0):.1f} px", flush=True)
    if moving:
        assert max(errors) < 25, errors
    return calls


def check_missed_stop(command, peers, relay):
    host, mover, observer, _ = peers
    mover_id = command(mover, "state")["peer_id"]
    def position(peer):
        p = next(p for p in command(peer, "state")["players"] if p["id"] == mover_id)
        return p["position"]["x"], p["position"]["y"]

    relay.downstream_paused.set()
    try:
        command(mover, "input", {"actions": ["MoveLeft"], "frames": 25})
        command(host, "wait", {"frames": 12})
        stopped = position(host)
        assert math.dist(stopped, position(observer)) > 25
    finally:
        relay.downstream_paused.clear()
    wait_for(lambda: math.dist(stopped, position(observer)) <= 2, timeout=2)
    print("PASS: observer recovered the missed stop from an idle heartbeat", flush=True)


def check_team_indicators(command, peers):
    host, teammate, *enemies = peers
    teammate_id = command(teammate, "state")["peer_id"]

    def place(peer, x, y):
        command(host, "place_player", {
            "player_id": command(peer, "state")["peer_id"],
            "position": {"x": x, "y": y},
        })

    for index, enemy in enumerate(enemies):
        place(enemy, 320, 1000 + 100 * index)
    place(teammate, 3800, 1000)
    for observer, target, sign in ((host, teammate_id, 1), (teammate, 1, -1)):
        arrows = wait_for(lambda: command(observer, "hud")["teammate_indicators"])
        assert [arrow["id"] for arrow in arrows] == [target], arrows
        arrow = arrows[0]
        width = command(observer, "state")["viewport"]["x"]
        expected_edge = width - 32 if sign > 0 else 32
        assert abs(arrow["position"]["x"] - expected_edge) < 1 and sign * arrow["direction"]["x"] > 0.95, arrow

    place(teammate, 2000, 1960)
    viewport = command(host, "state")["viewport"]
    bottom = wait_for(lambda: next((arrow for arrow in command(host, "hud")["teammate_indicators"]
                                    if abs(arrow["position"]["y"] - viewport["y"] + 32) < 1), None))
    assert bottom["direction"]["y"] > 0 and abs(bottom["position"]["x"] - viewport["x"] / 2) > 300, bottom

    for index, peer in enumerate(peers):
        place(peer, 2000, 1000 + 100 * index)
    for peer in (host, teammate):
        wait_for(lambda: not command(peer, "hud")["teammate_indicators"])
    print("PASS: teammate arrows track off-screen allies, clear when they return, and avoid the ability bar", flush=True)


def check_round_and_inventory(command, peers):
    host, mover, spectator, last_opponent = peers
    ids = [command(peer, "state")["peer_id"] for peer in peers]
    original_armor = float(command(host, "hud")["armor"])
    command(host, "eliminate_players", {"players": [ids[0]], "killer_id": ids[0]})
    command(host, "eliminate_players", {"players": [ids[2]], "killer_id": ids[3]})
    for peer in peers:
        wait_for(lambda: sum(p["health"] == 0 for p in command(peer, "state")["players"]) == 2)
    command(host, "eliminate_players", {"players": [ids[1], ids[3]]})
    for peer in peers:
        wait_for(lambda: command(peer, "state")["round_label"] == "Round 2")
        state = command(peer, "state")
        assert state["phase"] == "Draft" and not any(state["scores"].values())
        assert all(p["deaths"] == 1 and p["kills"] == 0 and p["targetable"] for p in state["players"])
        assert all(p["health"] == p["max_health"] > 0 for p in state["players"]), state["players"]
    check_spawns(command, peers)
    wait_for(lambda: any(c["guid"] == ARMOR for c in command(host, "state")["hand"]))
    command(host, "choose_card", {"guid": ARMOR})
    wait_for(lambda: command(host, "state")["phase"] == "Combat")
    wait_for(lambda: len(command(host, "hud")["items"]) == 1)
    equipped_armor = float(command(host, "hud")["armor"])
    assert equipped_armor > original_armor
    assert command(spectator, "hud")["items"] == []
    command(host, "eliminate_players", {"players": [ids[2]]})
    wait_for(lambda: command(spectator, "hud")["target"] == 1 and len(command(spectator, "hud")["items"]) == 1)
    for action, expected_armor in (("disable", original_armor), ("enable", equipped_armor), ("remove", original_armor)):
        command(host, "change_item", {"player_id": 1, "guid": ARMOR, "action": action})
        for peer in (host, spectator):
            def updated():
                items = command(peer, "hud")["items"]
                return not items if action == "remove" else len(items) == 1 and items[0]["disabled"] == (action == "disable")
            wait_for(updated)
        assert float(command(host, "hud")["armor"]) == expected_armor
    command(last_opponent, "leave")
    for peer in (host, mover, spectator):
        state = wait_for(lambda: (s if (s := command(peer, "state"))["phase"] == "Results" else None))
        assert state["round_label"] == "Match over · Winner: Yellow" and state["scores"] == {"0": 15}
    command(host, "leave")
    for peer in peers:
        wait_for(lambda: command(peer, "state")["stage"] == "menu")
    print("PASS: self, friendly and environmental kills awarded no credit; safe replicated round spawns; "
          "spectator and owner inventory updated; "
          "last living opponent disconnect awarded one round", flush=True)


def main():
    manager = PlaytestManager()
    with ExitStack() as cleanup:
        cleanup.callback(manager.stop)
        peers = [manager.launch(headless=True)["instance_id"] for _ in range(4)]
        command = manager.request
        host = peers[0]
        for after_spawn in (False, True):
            check_startup_disconnect(command, peers, after_spawn)
        for teams in ((0, 1, 2, 3), (0, 0, 1, 2), (0, 0, 0, 1), (0, 0, 0, 0)):
            prepare_peers(command, peers, [{"team": team} for team in teams], [None] * 3)
            command(host, "start_match")
            wait_for(lambda: command(host, "state")["phase"] == "Draft")
            check_spawns(command, peers)
            command(host, "leave")
            for peer in peers:
                wait_for(lambda: command(peer, "state")["stage"] == "menu")
        relays = [cleanup.enter_context(LoopbackRelay(delay=0, drop_every=0)) for _ in peers[1:]]
        options = [{"team": int(i > 1)} for i in range(4)]
        options[0]["cards"] = {FIREBALL: 1, ARMOR: 1}
        prepare_peers(command, peers, options, relays)
        command(host, "start_match", {"cards_per_round": 1, "points_to_win": 15, "friendly_fire": True})
        check_spawns(command, peers)
        for peer in peers:
            wait_for(lambda: any(c["guid"] == FIREBALL for c in command(peer, "state")["hand"]))
            command(peer, "choose_card", {"guid": FIREBALL})
        wait_for(lambda: command(host, "state")["phase"] == "Combat")
        for peer in peers:
            wait_for(lambda: command(peer, "arena")["area"] == MAP_EDGES)
        for i, peer in enumerate(peers):
            peer_id = command(peer, "state")["peer_id"]
            command(host, "place_player", {"player_id": peer_id, "position": {"x": 2000, "y": 1000 + 100 * i}})
        check_team_indicators(command, peers)
        command(host, "wait", {"frames": 100})
        assert measure(command, peers, relays, False) <= 21
        assert measure(command, peers, relays, True) <= 60
        check_missed_stop(command, peers, relays[1])
        check_round_and_inventory(command, peers)
        for peer in peers:
            errors = [line for line in manager.logs(peer, 1000)["text"].splitlines() if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors



if __name__ == "__main__":
    main()
