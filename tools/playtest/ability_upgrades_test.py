"""Exercise the new ability tiers through real multiplayer drafts and casts."""

import json
from pathlib import Path

from combo_test import (
    CHARGING_BEAM, CORRUPTION, DARK_EDGE, ICE_ARROW, SHATTER, aim, cast, expect_hint, hud,
)
from server import PlaytestManager
from smoke_test import FIREBALL, Match, prepare_peers, wait_for

AEGIS = "C19D6DD4-E8D5-488B-A89C-58A20211BA26"
CONSECRATED = "C9BA2A80-C3D3-4EB7-B6E9-92D6020B62CE"
METEOR = "CAE877D4-799B-46E7-9BAA-79A7635299C9"
FROST = "44069072-354D-482A-97BE-C14BABCC8966"
FREEZE = "D16064DE-2994-43B9-A482-8E94C001EF96"
BLESSED_GUARD = "B75A05EC-F62D-4C9D-98A1-ED4DE908EF50"
CORRUPTION_BUFF = "899B90A4-5502-4C87-83C8-003706AC9B03"
DARKNESS_BUFF = "6B0039DA-6E85-4659-829B-599D6D0BB43A"
SHOCK = "25C6FDD0-4499-4F9E-AC8D-0655C6965FD3"


def setup(match, peers, teams, picks, config):
    command = match.command
    config_path = Path(command(match.host, "ping")["user_data"]) / "card_custom_config.json"
    config_path.write_text(json.dumps({"abilities": config, "balance": {"exhaustedPicks": 1}}))
    decks = [{"team": team, "cards": dict.fromkeys(deck, 1)} for team, deck in zip(teams, picks, strict=True)]
    prepare_peers(command, peers, decks, [None] * (len(peers) - 1))
    command(match.host, "start_match", {"cards_per_round": len(picks[0])})
    for draw in zip(*picks, strict=True):
        for peer, guid in zip(peers, draw, strict=True):
            match.choose(peer, guid)
    for peer in peers:
        wait_for(lambda: command(peer, "state")["phase"] == "Combat")
    return [command(peer, "state")["peer_id"] for peer in peers]


def leave(match, peers):
    match.command(match.host, "leave")
    for peer in peers:
        wait_for(lambda: match.command(peer, "state")["stage"] == "menu")


def point(x, y=1000):
    return {"x": x, "y": y}


def place(match, player_id, x, y=1000):
    match.command(match.host, "place_player", {"player_id": player_id, "position": point(x, y)})


def ability(match, peer, player_id, guid):
    return next(a for a in match.player(peer, player_id)["abilities"] if a["guid"] == guid)


def stacks(match, peer, player_id, buff_id):
    return sum(buff["stacks"] for buff in match.player(peer, player_id)["buffs"] if buff["id"] == buff_id)


def check_defense(match, peers):
    guard, ally, shooter = peers
    picks = [(guid, FIREBALL, guid, FIREBALL, guid) for guid in (AEGIS, CONSECRATED, ICE_ARROW)]
    host_id, ally_id, shooter_id = setup(match, peers, (0, 0, 1), picks, {
        AEGIS: {"cooldown": 1.2, "params": {"surgeDamageBonus": .5, "surgeDuration": 6}},
        CONSECRATED: {"cooldown": .1, "baseDamage": 1,
                      "params": {"angle": 10, "extraArcDegrees": 50, "radius": 240, "activationTime": .15}},
        ICE_ARROW: {"cooldown": .1, "baseDamage": 1, "baseAilmentChance": 0},
        FIREBALL: {"cooldown": .1, "baseAilmentChance": 0},
    })
    for identifier, x in zip((host_id, ally_id, shooter_id), (2000, 2100, 2400), strict=True):
        place(match, identifier, x)
    wait_for(lambda: ability(match, guard, host_id, AEGIS)["stacks"] == 2)
    aim(match, shooter, point(2100), frames=12)
    cast(match, shooter, ICE_ARROW, point(2100))
    wait_for(lambda: ability(match, guard, host_id, AEGIS)["stacks"] == 1)
    assert match.player(guard, ally_id)["health"] == 100
    place(match, ally_id, 2100, 1100)
    aim(match, guard, point(2400), frames=12)
    cast(match, guard, FIREBALL, point(2400))
    wait_for(lambda: match.player(guard, shooter_id)["health"] == 76)

    place(match, ally_id, 2100)
    place(match, shooter_id, 2250, 1060)
    aim(match, ally, point(2450), frames=12)
    cast(match, ally, CONSECRATED, point(2450))
    for peer, player_id in ((guard, host_id), (ally, ally_id)):
        wait_for(lambda: stacks(match, peer, player_id, BLESSED_GUARD) == 1)
    assert match.player(guard, shooter_id)["health"] == 75
    leave(match, peers)
    print("PASS: Shared Guard protects a teammate and grants damage; Consecrated Slash widens and shields allies", flush=True)


def check_ice(match, peers):
    attacker, *enemies = peers
    picks = (ICE_ARROW, SHATTER, ICE_ARROW, SHATTER, ICE_ARROW, SHATTER)
    attacker_id, *targets = setup(match, peers, (0, 1, 1, 1), [picks] * 4, {
        ICE_ARROW: {"cooldown": .1, "baseDamage": 1, "baseAilmentChance": 0,
                    "params": {"bounceCount": 0, "pierceCount": 1}},
        SHATTER: {"cooldown": .1, "baseDamage": 1, "baseAilmentChance": 0,
                  "params": {"deepFreezeStacks": 2, "deepFreezeDuration": 2}},
    })
    place(match, attacker_id, 2000)
    for identifier, x in zip(targets, (2150, 2240, 2330), strict=True):
        place(match, identifier, x)
    aim(match, attacker, point(2330), frames=12)
    for count in (1, 2):
        cast(match, attacker, ICE_ARROW, point(2330))
        for peer, target in zip(enemies[1:], targets[1:], strict=True):
            wait_for(lambda: stacks(match, peer, target, FROST) == count)
    assert stacks(match, enemies[0], targets[0], FROST) == 0
    expect_hint(match, attacker, "Root ready")
    cast(match, attacker, SHATTER, point(2240))
    wait_for(lambda: stacks(match, enemies[1], targets[1], FREEZE) == 1)
    wait_for(lambda: stacks(match, enemies[0], targets[0], FROST) == 1)
    leave(match, peers)
    print("PASS: Ice Arrow reaches three enemies and stacks Frost after the first; Shatter roots and spreads Frost", flush=True)


def check_darkness(match, peers):
    attacker, *enemies = peers
    picks = (CORRUPTION, DARK_EDGE, CORRUPTION, DARK_EDGE, CORRUPTION, DARK_EDGE)
    attacker_id, *targets = setup(match, peers, (0, 1, 1, 1), [picks] * 4, {
        CORRUPTION: {"cooldown": .1, "params": {"projectileSpeed": 1400, "projectileReach": 490}},
        DARK_EDGE: {"baseAilmentChance": 0, "params": {"blackoutStacks": 1,
                    "rechargeRefundPerStack": 1, "maxRechargeRefund": 1}},
    })
    place(match, attacker_id, 2000)
    place(match, targets[0], 2150)
    place(match, targets[1], 2150, 1110)
    place(match, targets[2], 2270, 1110)
    aim(match, attacker, point(2150), frames=12)
    cast(match, attacker, CORRUPTION, point(2150))
    wait_for(lambda: match.player(attacker, targets[0])["health"] < 100)
    match.command(attacker, "eliminate_players", {"players": [targets[0]]})
    wait_for(lambda: stacks(match, enemies[1], targets[1], CORRUPTION_BUFF) == 1)
    match.command(attacker, "eliminate_players", {"players": [targets[1]]})
    assert stacks(match, attacker, targets[2], CORRUPTION_BUFF) == 0

    place(match, targets[2], 2150)
    cast(match, attacker, CORRUPTION, point(2150))
    expect_hint(match, attacker, "1 stack · 8 Darkness")
    cast(match, attacker, DARK_EDGE, point(2150))
    wait_for(lambda: stacks(match, enemies[2], targets[2], DARKNESS_BUFF) == 1)
    assert ability(match, attacker, attacker_id, DARK_EDGE)["cooldown"] <= 3
    leave(match, peers)
    print("PASS: Corruption transfers once on death; Dark Edge refunds recharge and spreads Darkness", flush=True)


def check_meteor_and_beam(match, peers):
    attacker, enemy = peers
    picks = (METEOR, CHARGING_BEAM, METEOR, CHARGING_BEAM, METEOR, CHARGING_BEAM)
    host_id, target = setup(match, peers, (0, 1), [picks] * 2, {
        METEOR: {"cooldown": .2, "baseDamage": 1, "baseAilmentChance": 0,
                 "params": {"impactSpread": 0, "activationTime": .4, "radius": 100}},
        CHARGING_BEAM: {"cooldown": .1, "baseDamage": .1, "params": {"damageTickInterval": .1,
                        "shockAoeDamage": 1, "shockAoeActivationTime": .05}},
    })
    place(match, host_id, 2000)
    place(match, target, 2150)
    wait_for(lambda: ability(match, attacker, host_id, METEOR)["stacks"] == 5)
    aim(match, attacker, point(2175), frames=12)
    cast(match, attacker, METEOR, point(2175))
    assert ability(match, attacker, host_id, METEOR)["stacks"] < 5
    def wait_health(peer, expected):
        try:
            wait_for(lambda: match.player(peer, target)["health"] == expected)
        except AssertionError as error:
            raise AssertionError((expected, match.player(peer, target))) from error

    wait_health(attacker, 95)
    wait_health(enemy, 91)
    cast(match, attacker, CHARGING_BEAM, point(2150), frames=80)
    wait_for(lambda: stacks(match, enemy, target, SHOCK) >= 10)
    expect_hint(match, attacker, "Charging Beam · ×5.")
    assert hud(match, attacker)["combo_confirmations"] >= 2
    leave(match, peers)
    print("PASS: Meteor spends five charges on five impacts with non-stacking scorch; Beam scales past five Shock", flush=True)


def main():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, seed=39)["instance_id"] for _ in range(4)]
        match = Match(manager.request, *peers[:2])
        check_defense(match, peers[:3])
        check_ice(match, peers)
        check_darkness(match, peers)
        check_meteor_and_beam(match, peers[:2])
        for peer in peers:
            errors = [line for line in manager.logs(peer, 1000)["text"].splitlines()
                      if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors
    finally:
        manager.stop()


if __name__ == "__main__":
    main()
