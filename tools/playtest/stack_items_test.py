"""Draft two copies of each combat item and check their effects across two peers."""

import json
import re
from pathlib import Path

from combo_test import aim, cast, draft, finish
from server import PlaytestManager
from smoke_test import FIREBALL, Match, wait_for

SLASH = "1DD05202-6BE7-489E-9411-CC968BF5BCB5"
SPOOL = "767EC900-7E42-41EB-B102-FCE26E4F91A1"
DAGGER = "166D1A7F-8322-420F-A0A8-EC8DBE9FFA54"


def point(x, y=1000):
    return {"x": x, "y": y}


def place(match, player, x, y=1000):
    match.command(match.host, "place_player", {"player_id": player, "position": point(x, y)})


def configure(match, abilities):
    directory = Path(match.command(match.host, "ping")["user_data"])
    (directory / "card_custom_config.json").write_text(json.dumps({
        "abilities": abilities, "items": {DAGGER: {"params": {"statIncrease": -5}}}
    }))


def expect_health(match, target, amount):
    for peer in (match.host, match.client):
        try:
            wait_for(lambda: match.player(peer, target)["health"] == amount)
        except AssertionError as error:
            raise AssertionError((amount, match.player(peer, target))) from error


def melee(match):
    picks = (SLASH, SPOOL, DAGGER, SPOOL)
    configure(match, {
        SLASH: {"cooldown": .1, "baseDamage": 16, "baseAilmentChance": 0}
    })
    target, caster = 1, draft(match, picks)
    place(match, target, 2350)
    place(match, caster, 2000)
    place(match, target, 2150)
    remote = match.client

    def spool():
        return next(i for i in match.command(remote, "hud")["items"] if i["name"] == "Storm Spool")

    assert spool()["charge"] == "0/2"
    details = re.sub(r"\[/?color[^]]*\]", "", spool()["details"])
    assert "250 px" in details and "5 Lightning per spark" in details, details
    match.command(remote, "input", {"aim": spool()["center"], "frames": 40})
    assert spool()["hovered"]
    aim(match, remote, point(2150), frames=12)
    cast(match, remote, SLASH, point(2150))
    wait_for(lambda: match.player(match.host, target)["health"] == 84)
    place(match, caster, 1500)
    expect_health(match, target, 84)
    seen_charges = set()
    for _ in range(10):
        match.command(remote, "input", {"actions": ["MoveRight"], "frames": 30})
        seen_charges.add(spool()["charge"])
        if match.player(match.host, caster)["position"]["x"] >= 2010:
            break
    assert {"1/2", "2/2"} <= seen_charges
    assert match.player(match.host, caster)["position"]["x"] >= 2010
    place(match, caster, 2000)
    aim(match, remote, point(2150), frames=12)
    cast(match, remote, SLASH, point(2150))
    wait_for(lambda: spool()["charge"] == "0/2")
    expect_health(match, target, 58)  # 16 + two 5-point sparks.
    cast(match, remote, SLASH, point(2150))
    expect_health(match, target, 42)
    finish(match)


def projectiles(match):
    from chaos_test import ids
    reinforced = ids["Reinforced Bullets"]
    configure(match, {FIREBALL: {"cooldown": .15, "params": {"projectileSpeed": 100}}})
    caster = draft(match, (reinforced, FIREBALL, reinforced, DAGGER))
    place(match, 1, 2600)
    place(match, caster, 2000)
    aim(match, match.client, point(2600))
    cast(match, match.client, FIREBALL, point(2600))
    for peer in (match.host, match.client):
        shots = wait_for(lambda: match.command(peer, "state")["shots"])
        assert abs(shots[0]["Durability"] - 60 * 1.3 ** 2) < .001, shots
    finish(match)


def main():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        melee(match)
        print("PASS stacked spark storage/discharge", flush=True)
        projectiles(match)
        print("PASS stacked reinforced durability", flush=True)
        for peer in peers:
            errors = [line for line in manager.logs(peer, 1000)["text"].splitlines()
                      if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors
    finally:
        manager.stop()


if __name__ == "__main__":
    main()
