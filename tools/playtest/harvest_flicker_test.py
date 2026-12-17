"""Verify Flicker recovery and the Soul Harvest pickup loop on two real peers."""

import json
from pathlib import Path

from combo_test import aim, cast, draft, finish
from server import PlaytestManager
from smoke_test import Match, wait_for

FLICKER = "7298DE94-59EE-49DF-9F1A-5DC5794115C3"
HARVEST = "442C7320-4A2A-4E9D-924F-A099C94F1FB9"
SOUL = "FC2553F1-AC42-45F4-BEB4-E7C56A940C10"
DAGGER = "166D1A7F-8322-420F-A0A8-EC8DBE9FFA54"


def point(x, y=1000):
    return {"x": x, "y": y}


def place(match, player, x):
    match.command(match.host, "place_player", {"player_id": player, "position": point(x)})


def check(match, tier):
    config = {
        "abilities": {
            FLICKER: {"cooldown": 2, "params": {"recoveryTime": 1.2}},
            HARVEST: {"cooldown": .15, "baseDamage": 6, "params": {"pulseDamage": 7}},
        },
        "items": {DAGGER: {"params": {"statIncrease": -5}}},
    }
    directory = Path(match.command(match.host, "ping")["user_data"])
    (directory / "card_custom_config.json").write_text(json.dumps(config))
    client = draft(match, [DAGGER, FLICKER] * tier, [DAGGER, HARVEST] * tier)
    host = match.host
    remote = match.client

    def health(peer, who):
        return match.player(peer, who)["health"]

    def souls(peer):
        return sum(b["stacks"] for b in match.player(peer, client)["buffs"] if b["id"] == SOUL)

    def charged():
        return match.player(host, 1)["abilities"][0]["stacks"] == 1

    # Empty cursor and out-of-range target both preserve the cast.
    cast(match, host, FLICKER, point(1800))
    assert charged() and match.player(host, 1)["position"]["x"] == 2000
    place(match, client, 2500)
    aim(match, host, point(2500), frames=10)
    cast(match, host, FLICKER, point(2500))
    assert charged() and match.player(host, 1)["position"]["x"] == 2000
    place(match, client, 2150)
    aim(match, remote, point(1900), frames=12)
    aim(match, host, point(2150), frames=12)
    cast(match, host, FLICKER, point(2150))
    wait_for(lambda: health(remote, client) == 82)
    landing = match.player(host, 1)["position"]["x"]
    assert abs(landing - 2202) < 3, landing
    assert charged() == (tier >= 2)
    aim(match, host, point(2400), ["MoveRight"], frames=18)
    distance = match.player(host, 1)["position"]["x"] - landing
    assert (12 < distance < 35 if tier == 3 else abs(distance) < 1), distance

    # Read the actual replicated pickup position to exercise the random scatter.
    positions = []
    place(match, 1, 2000)
    aim(match, remote, point(2000), frames=12)
    remaining = 100
    for i in range(3):
        cast(match, remote, HARVEST, point(2000))
        remaining -= 6 + (3 * i if tier >= 2 else 0)
        wait_for(lambda: health(host, 1) == remaining)
        match.command(host, "wait", {"frames": 12})
        assert souls(host) == i
        def drop(peer):
            return next((n["world_position"] for n in match.command(peer, "tree", {"depth": 6})
                         if "/AbilitySpawns/" in n["path"] and n["world_position"]), None)

        position = wait_for(lambda: drop(host))
        assert drop(remote) == position
        assert (position["x"] - 2000)**2 + (position["y"] - 1000)**2 <= 60.01**2
        positions.append(tuple(position.values()))
        match.command(host, "place_player", {"player_id": 1, "position": position})
        match.command(host, "wait", {"frames": 12})
        assert souls(host) == i
        place(match, 1, 1910)
        match.command(host, "place_player", {"player_id": client, "position": position})
        for peer in (host, remote):
            wait_for(lambda: souls(peer) == i + 1 and health(peer, client) == 82 + 4 * (i + 1))
        if tier == 3 and i == 2:
            remaining -= 7
        match.command(host, "wait", {"frames": 16})
        assert health(host, 1) == health(remote, 1) == remaining
        place(match, client, 2150)
        place(match, 1, 2000)
    assert len(set(positions)) == 3
    finish(match)
    print(f"PASS Flicker and Soul Harvest tier {tier}", flush=True)


def main():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        for tier in (1, 2, 3):
            check(match, tier)
        for peer in peers:
            errors = [line for line in manager.logs(peer, 1000)["text"].splitlines()
                      if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors
    finally:
        manager.stop()


if __name__ == "__main__":
    main()
