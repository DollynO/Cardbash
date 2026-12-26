"""Verify the arena countdown and hazard across host and client."""

import math

from server import PlaytestManager
from smoke_test import choose_boon, FIREBALL, Match, prepare_peers, wait_for


def start(match, delay, preview):
    peers = (match.host, match.client)
    prepare_peers(match.command, peers, [{"team": index} for index in range(2)], [None])
    match.command(match.host, "start_match", {
        "arena_delay": delay, "arena_speed": 1000, "arena_preview": preview,
    })
    for peer in peers:
        match.choose(peer, FIREBALL)
    wait_for(lambda: match.command(match.host, "state")["phase"] == "Combat")
    return peers


def check_arena(match, delay, preview):
    peers = start(match, delay, preview)
    command = match.command
    for peer, x in zip(peers, (2000, 3800)):
        command(match.host, "place_player", {
            "player_id": command(peer, "state")["peer_id"],
            "position": {"x": x, "y": 1000},
        })

    def arena(peer):
        return command(peer, "arena")

    if delay:
        for peer in peers:
            info = wait_for(lambda: (a if (a := arena(peer))["countdown"] and not a["shrinking"] else None))
            assert info["delay"] == delay and info["preview"] == preview and not info["hazard"], info
            assert info["countdown"].startswith("Arena shrinks in 0:"), info
        assert all(p["health"] == 100 for p in command(match.host, "state")["players"])
        wait_for(lambda: arena(match.client)["countdown"] == "Arena shrinks in 0:01")

    for peer in peers:
        active = wait_for(lambda: (a if (a := arena(peer))["hazard"] and a["shrinking"]
                                      and a["countdown"] in ("Arena shrinking", "Arena at final size") else None))
        assert active["delay"] == delay and active["preview"] == preview, active

    final = wait_for(lambda: (a if (a := arena(match.host))["radius"] == a["final_radius"] else None))
    center = (final["center"]["x"], final["center"]["y"])
    outside = [p["id"] for p in command(match.host, "state")["players"]
               if math.dist((p["position"]["x"], p["position"]["y"]), center) > final["radius"]]
    assert outside
    damaged = outside[0]
    for peer in peers:
        wait_for(lambda: match.player(peer, damaged)["health"] < 100)
        assert arena(peer)["hazard"] and not arena(peer)["preview"]

    # Compare consecutive outside ticks on the authority, independent of join latency.
    def next_tick(previous):
        return wait_for(lambda: hp if (hp := match.player(match.host, damaged)["health"]) < previous else None)
    first = next_tick(match.player(match.host, damaged)["health"])
    second = next_tick(first)
    third = next_tick(second)
    assert second - third > first - second, (first, second, third)

    if delay:
        client_id = command(match.client, "state")["peer_id"]
        command(match.host, "eliminate_players", {"players": [client_id]})
        for peer in peers:
            wait_for(lambda: command(peer, "state")["phase"] == "Rewards")
            assert arena(peer)["countdown"] is None and not arena(peer)["hazard"]
        wait_for(lambda: command(match.client, "hud")["reward_offer"])
        choose_boon(command, match.client, choice=2)
        for peer in peers:
            wait_for(lambda: arena(peer)["countdown"] == f"Arena shrinks in 0:{delay:02}")
            assert not arena(peer)["hazard"]

    command(match.host, "leave")
    wait_for(lambda: command(match.client, "state")["stage"] == "menu")
    print(f"PASS: {delay}s start delay, preview {'on' if preview else 'off'}, synchronized countdown and live hazard damage",
          flush=True)


def main():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        check_arena(match, delay=4, preview=True)
        check_arena(match, delay=0, preview=False)
        for peer in peers:
            errors = [line for line in manager.logs(peer, 1000)["text"].splitlines()
                      if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors
    finally:
        manager.stop()


if __name__ == "__main__":
    main()
