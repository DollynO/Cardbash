"""Verify combo previews and host confirmations through casts on two Godot peers."""

import json
from itertools import zip_longest
from pathlib import Path

from server import PlaytestManager
from smoke_test import FIREBALL, Match, start_peers, wait_for

ICE_ARROW = "8E481FBF-DE0A-4673-BDF1-50EE9CC041D4"
SHATTER = "61B5DDB4-A447-4942-87F9-BBF93C3E125A"
AGONY = "92BE9E82-B796-47D7-A33B-6B048DD49871"
CORRUPTION = "278888C7-D0EC-49B9-AD64-BFB69C1B8348"
PLAGUEBURST = "4355909D-53F8-42E5-8E03-3647FEC6E8B5"
DARK_EDGE = "92DF5DEB-48D7-48A7-B884-9DF358573157"
POISON_JAB = "DC432A01-3394-4AF4-BE1B-9289A4E88268"
CHARGING_BEAM = "F760C46C-28B3-4F34-929B-7F140EB9C683"
ICE_STORM = "4E0183B5-C1E9-4A46-9970-8FDD7BEE7C26"
ORBITING_ICE_SHARD = "10633462-9097-41ED-9331-6454F0AEAF93"


def draft(match, picks, client_picks=None):
    peers = (match.host, match.client)
    client_picks = picks if client_picks is None else client_picks
    # Older combat fixtures deliberately alternate two cards to isolate stack effects.
    if any(card in deck[max(0, i-2):i] for deck in (picks, client_picks) for i, card in enumerate(deck)):
        path = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
        config = json.loads(path.read_text()) if path.exists() else {}
        config.setdefault("balance", {})["exhaustedPicks"] = 1
        path.write_text(json.dumps(config))
    options = [{"team": team, "cards": {pick: deck.count(pick) for pick in deck}}
               for team, deck in enumerate((picks, client_picks))]
    start_peers(match.command, peers, options, max(len(picks), len(client_picks)), 100, [None])
    for draw in zip_longest(picks, client_picks):
        for peer, pick in zip(peers, draw, strict=True):
            if pick:
                match.choose(peer, pick)
    for peer in peers:
        wait_for(lambda: match.command(peer, "state")["phase"] == "Combat")
    client_id = match.command(match.client, "state")["peer_id"]
    for player_id, x in ((1, 2000), (client_id, 2150)):
        match.command(match.host, "place_player", {"player_id": player_id, "position": {"x": x, "y": 1000}})
    return client_id


def finish(match):
    match.command(match.host, "leave")
    wait_for(lambda: match.command(match.client, "state")["stage"] == "menu")


def hud(match, peer):
    return match.command(peer, "hud")


def aim(match, peer, point, actions=(), frames=3):
    match.command(peer, "input", dict(aim=point, aim_space="world", actions=list(actions), frames=frames))


def cast(match, peer, ability, point, frames=3):
    identifier = match.command(peer, "state")["peer_id"]
    try:
        slot = wait_for(lambda: next((a["slot"] for a in match.player(peer, identifier)["abilities"]
                                     if a["guid"] == ability and a["stacks"] > 0), None))
    except AssertionError as error:
        state = match.command(peer, "state")
        raise AssertionError((ability, state["phase"], state["players"])) from error
    # A ready charge can coexist with the shared delay following a different cast.
    match.command(peer, "wait", {"frames": 26})
    aim(match, peer, point, [f"Ability{slot}"], frames)


def expect_hint(match, peer, text):
    try:
        wait_for(lambda: any(text in hint for hint in hud(match, peer)["combo_hints"]))
    except AssertionError as error:
        state = match.command(peer, "state")
        tree = match.command(peer, "tree", {"depth": 9})
        raise AssertionError((text, hud(match, peer)["combo_hints"], state["players"],
                              [node for node in tree if "buffRow" in node["path"]])) from error


def expect_cue(match, peer, cue, count):
    def matches():
        state = hud(match, peer)
        return state["combo_confirmations"] == count and state["last_combo"] == cue
    try:
        wait_for(matches)
    except AssertionError as error:
        state = hud(match, peer)
        raise AssertionError((cue, count, state["last_combo"], state["combo_confirmations"],
                              state["combo_hints"])) from error


def check_frost(match):
    draft(match, (ICE_ARROW, SHATTER))
    attacker = match.client
    point = {"x": 2000, "y": 1000}
    aim(match, attacker, point)
    assert not hud(match, attacker)["combo_hints"]
    cast(match, attacker, ICE_ARROW, point)
    expect_hint(match, attacker, "+15% Ice damage")
    cast(match, attacker, ICE_ARROW, point)
    expect_hint(match, attacker, "+30% Ice damage")

    # Aiming away hides a valid debuff; aiming back brings the hint back.
    aim(match, attacker, {"x": 2300, "y": 1000})
    wait_for(lambda: not hud(match, attacker)["combo_hints"])
    aim(match, attacker, point)
    expect_hint(match, attacker, "+30% Ice damage")
    before = match.player(match.host, 1)["health"]
    cast(match, attacker, SHATTER, point)
    expect_cue(match, attacker, "Shatter", 1)
    wait_for(lambda: not hud(match, attacker)["combo_hints"])
    for peer in (match.host, match.client):
        wait_for(lambda: abs(match.player(peer, 1)["health"] - (before - 32.5)) < 0.05)
    assert hud(match, match.host)["combo_confirmations"] == 0

    cast(match, attacker, SHATTER, point)
    wait_for(lambda: match.player(match.host, 1)["health"] < before - 33)
    assert hud(match, attacker)["combo_confirmations"] == 1
    finish(match)
    print("PASS: synced Frost scaling, aim visibility, authoritative damage and one attacker-only cue", flush=True)


def check_darkness(match):
    draft(match, (PLAGUEBURST, AGONY, PLAGUEBURST, CORRUPTION, PLAGUEBURST, DARK_EDGE))
    attacker = match.host
    point = {"x": 2150, "y": 1000}
    cast(match, attacker, AGONY, point)
    expect_hint(match, attacker, "1 Agony")
    cast(match, attacker, CORRUPTION, point)
    expect_hint(match, attacker, "1 Agony + 1 Corruption")
    expect_hint(match, attacker, "(8 + 16) ×2")
    expect_hint(match, attacker, "2 stacks · 16 Darkness")
    cast(match, attacker, PLAGUEBURST, point)
    expect_cue(match, attacker, "Detonation", 1)
    wait_for(lambda: not hud(match, attacker)["combo_hints"])

    cast(match, attacker, AGONY, point)
    expect_hint(match, attacker, "1 stack · 8 Darkness")
    cast(match, attacker, DARK_EDGE, point)
    expect_cue(match, attacker, "DarkEdge", 2)
    wait_for(lambda: not hud(match, attacker)["combo_hints"])
    finish(match)
    print("PASS: Plagueburst tier III and Dark Edge share and spend the correct darkness stacks", flush=True)


def check_poison_and_shock(match):
    client_id = draft(match, (POISON_JAB, CHARGING_BEAM, POISON_JAB, CHARGING_BEAM))
    attacker = match.host
    point = {"x": 2150, "y": 1000}
    cast(match, attacker, POISON_JAB, point)
    expect_hint(match, attacker, "Toxic Wound ready")
    assert hud(match, attacker)["combo_confirmations"] == 0
    cast(match, attacker, POISON_JAB, point)
    expect_cue(match, attacker, "ToxicWound", 1)
    assert match.player(match.host, client_id)["health"] < 100
    for peer in (match.host, match.client):
        wait_for(lambda: any(node["text"] == "+25%" and "buffRow" in node["path"]
                             for node in match.command(peer, "tree", {"depth": 9})))

    cast(match, attacker, CHARGING_BEAM, point, frames=100)
    expect_cue(match, attacker, "ShockBurst", 2)
    expect_hint(match, attacker, "Charging Beam · ×5 damage")
    finish(match)
    print("PASS: Toxic Wound requires existing Poison and Charging Beam confirms a burst on its aim axis", flush=True)


def check_stun(match):
    draft(match, (ICE_STORM, ICE_ARROW, ICE_STORM, FIREBALL, ICE_STORM))
    attacker = match.host
    point = {"x": 2150, "y": 1000}
    cast(match, attacker, ICE_ARROW, point)
    expect_hint(match, attacker, "Freeze · Stun ready")
    cast(match, attacker, ICE_STORM, point)
    expect_cue(match, attacker, "Freeze", 1)
    wait_for(lambda: not hud(match, attacker)["combo_hints"])
    finish(match)
    print("PASS: Ice Storm preview and confirmed stun use the same configurable Frost threshold", flush=True)


def check_orbiting_stun(match):
    target = draft(match, (ICE_ARROW, ORBITING_ICE_SHARD), (FIREBALL,))
    cast(match, match.host, ICE_ARROW, {"x": 2150, "y": 1000})
    wait_for(lambda: match.player(match.host, target)["health"] < 100)
    assert not hud(match, match.host)["combo_hints"]
    match.command(match.host, "place_player", {"player_id": target, "position": {"x": 2080, "y": 1000}})
    expect_cue(match, match.host, "Freeze", 1)
    assert hud(match, match.client)["combo_confirmations"] == 0
    finish(match)
    print("PASS: Orbiting Ice Shard confirms a stun on contact without an aim hint", flush=True)


def main():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        config = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
        config.write_text(json.dumps({"abilities": {
            ICE_ARROW: {"baseDamage": 1, "baseAilmentChance": 1, "cooldown": 0.1, "params": {"bounceCount": 0}},
            SHATTER: {"baseAilmentChance": 0, "cooldown": 0.1, "params": {"frostBonusPerStack": 0.15}},
            AGONY: {"cooldown": 0.1},
            PLAGUEBURST: {"cooldown": 0.1},
            POISON_JAB: {"baseDamage": 1, "baseAilmentChance": 1, "cooldown": 0.1},
            CHARGING_BEAM: {"cooldown": 0.1, "params": {"damageTickInterval": 0.15, "shockAoeActivationTime": 0.05}},
            ICE_STORM: {"baseDamage": 1, "cooldown": 0.1, "params": {"freezeStacks": 1, "ailmentChance": 0}},
            ORBITING_ICE_SHARD: {"baseDamage": 1, "baseAilmentChance": 0, "cooldown": 0.1,
                                 "params": {"freezeStacks": 1, "ringRadius": 40}},
        }}))
        check_frost(match)
        check_darkness(match)
        check_poison_and_shock(match)
        check_stun(match)
        check_orbiting_stun(match)
        for peer in peers:
            errors = [line for line in manager.logs(peer, 1000)["text"].splitlines()
                      if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors
    finally:
        manager.stop()


if __name__ == "__main__":
    main()
