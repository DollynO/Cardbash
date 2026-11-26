"""Exercise post-round rewards and the chaos lobby setting across two Godot peers."""

import json
import time
from pathlib import Path

from server import PlaytestManager
from smoke_test import FIREBALL, Match, prepare_peers, wait_for

ARMOR = "798BBD60-2903-41B1-927F-06A27007B282"
BASE = json.loads((Path(__file__).resolve().parents[2] / "Config/card_base_config.json").read_text())
REWARDS = {card["behavior"]: guid for guid, card in BASE["rewards"].items()}
CATCHUP_NAMES = {"Second Wind", "Blood Price", "Chain Reaction"}


def configure(match, **enabled):
    path = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
    path.write_text(json.dumps({"rewards": {
        guid: {"enabled": kind in enabled, "params": enabled.get(kind, {})}
        for kind, guid in REWARDS.items()
    }}))


def start(match, chaos=False, first_pick=ARMOR):
    prepare_peers(match.command, [match.host, match.client],
                  [{"team": team, "cards": {ARMOR: 1, FIREBALL: 1}} for team in range(2)], [None])
    match.command(match.host, "start_match", {"cards_per_round": 1, "points_to_win": 100, "chaos_draft": chaos})
    for peer in (match.host, match.client):
        match.choose(peer, first_pick)
    wait_for(lambda: match.command(match.host, "state")["phase"] == "Combat")
    return match.command(match.client, "state")["peer_id"]


def advance(match, loser, round_number):
    match.command(match.host, "eliminate_players", {"players": [loser]})
    for peer in (match.host, match.client):
        wait_for(lambda: match.command(peer, "state")["round_label"] == f"Round {round_number}")


def pick_and_fight(match):
    for peer in (match.host, match.client):
        hand = wait_for(lambda: match.hand(peer))
        match.choose(peer, FIREBALL if FIREBALL in hand else hand[0])
    wait_for(lambda: match.command(match.host, "state")["phase"] == "Combat")


def hud(match, peer):
    return match.command(peer, "hud")


def item_names(match, peer):
    return [item["name"] for item in hud(match, peer)["rewards"]]


def catchup_names(match, peer):
    return [name for name in item_names(match, peer) if name in CATCHUP_NAMES]


def accept_reward(match, peer):
    wait_for(lambda: hud(match, peer)["reward_offer"])
    return match.command(peer, "choose_reward", {"choice": 0})


def finish(match):
    match.command(match.host, "leave")
    wait_for(lambda: match.command(match.client, "state")["stage"] == "menu")


def normal(match):
    configure(match, Health={"statIncrease": 17}, Lifesteal={}, Explosion={}, SwapOffenseDefense={})
    loser = start(match)
    assert not hud(match, match.host)["free_reroll"]
    for round_number in (2, 3):
        advance(match, loser, round_number)
        wait_for(lambda: hud(match, match.client)["reward_offer"])
        assert len(catchup_names(match, match.client)) == round_number - 2
        accept_reward(match, match.client)
        wait_for(lambda: len(catchup_names(match, match.client)) == round_number - 1)
        assert not catchup_names(match, match.host)
        assert hud(match, match.host)["free_reroll"] and not hud(match, match.client)["free_reroll"]
        pick_and_fight(match)

    advance(match, loser, 4)
    offer = wait_for(lambda: hud(match, match.client)["reward_offer"])
    assert offer in {REWARDS[key] for key in ("Health", "Lifesteal", "Explosion")}
    assert not hud(match, match.host)["arena_rule"]
    old = catchup_names(match, match.client)
    assert len(old) == 2
    match.command(match.client, "choose_reward", {"choice": 0})
    items = wait_for(lambda: (names if len(names := catchup_names(match, match.client)) == 2 and names != old else None))
    assert old[0] not in items and len(set(items)) == 2
    assert match.player(match.host, loser)["max_health"] == (117 if "Second Wind" in items else 100)
    assert all(reward["details"] and "{" not in reward["details"] for reward in hud(match, match.client)["rewards"])
    assert all(item["name"] == "Chest Armor" for item in hud(match, match.client)["items"])
    pick_and_fight(match)
    assert not hud(match, match.host)["arena_rule"]
    finish(match)
    print("PASS: catch-up cards wait for acceptance, use their own reward row with tooltips, and cap at two slots", flush=True)


def chaos(match):
    configure(match, Health={"statIncrease": 17}, SwapOffenseDefense={})
    loser = start(match, chaos=True)
    for round_number in (2, 3):
        advance(match, loser, round_number)
        assert not hud(match, match.client)["arena_rule"]
        if round_number == 2:
            wait_for(lambda: hud(match, match.client)["reward_offer"])
            assert match.player(match.client, loser)["max_health"] == 100
            accept_reward(match, match.client)
        else:
            for peer in (match.host, match.client):
                player = match.player(peer, loser)
                assert player["health"] == player["max_health"] == 117, player
        wait_for(lambda: match.player(match.client, loser)["max_health"] == 117)
        details = next(card["details"] for card in hud(match, match.client)["rewards"] if card["name"] == "Second Wind")
        assert "17" in details and "maximum health" in details
        assert item_names(match, match.client).count("Second Wind") == 1
        pick_and_fight(match)

    advance(match, loser, 4)
    for peer in (match.host, match.client):
        wait_for(lambda: "Trading Places" in (hud(match, peer)["arena_rule"] or ""))
    pick_and_fight(match)
    for peer in (match.host, match.client):
        wait_for(lambda: float(hud(match, peer)["armor"]) == 0)
        assert "Trading Places" in item_names(match, peer)
    advance(match, loser, 5)
    for peer in (match.host, match.client):
        wait_for(lambda: float(hud(match, peer)["armor"]) > 0)
        assert "Trading Places" not in item_names(match, peer)
    finish(match)
    print("PASS: chaos unlocks for both teams in round 4; Trading Places applies for combat and resets afterward", flush=True)


def check_on_hit(match, effect):
    config = {"lifesteal": .5, "healCap": 3} if effect == "Lifesteal" else {"blastDamage": 7}
    configure(match, **{effect: config})
    loser = start(match)
    advance(match, loser, 2)
    accept_reward(match, match.client)
    pick_and_fight(match)
    command = match.command
    for identifier, x in ((1, 2000), (loser, 2200)):
        command(match.host, "place_player", {"player_id": identifier, "position": {"x": x, "y": 1000}})

    def cast(peer, identifier, x):
        wait_for(lambda: match.player(peer, identifier)["abilities"][0]["stacks"] > 0)
        args = {"aim": {"x": x, "y": 1000}, "aim_space": "world"}
        command(peer, "input", {**args, "frames": 12})
        command(peer, "input", {**args, "frames": 4, "actions": ["Ability1"]})

    if effect == "Lifesteal":
        cast(match.host, 1, 2200)
        wait_for(lambda: match.player(match.host, loser)["health"] == 84)
    cast(match.client, loser, 2000)
    wait_for(lambda: match.player(match.host, 1)["health"] == (84 if effect == "Lifesteal" else 77))
    if effect == "Lifesteal":
        wait_for(lambda: match.player(match.client, loser)["health"] == 87)
    else:
        command(match.client, "wait", {"frames": 60})
        assert match.player(match.host, 1)["health"] == 77
    finish(match)
    print(f"PASS: {effect} triggers with configured values on an enemy ability hit", flush=True)


def check_recharge(match):
    configure(match, Recharge={"rechargeReduction": .25})
    loser = start(match, first_pick=FIREBALL)
    advance(match, loser, 2)
    accept_reward(match, match.client)
    wait_for(lambda: "Quick Study · Fireball" in item_names(match, match.client))
    base = BASE["abilities"][FIREBALL]["cooldown"]
    wait_for(lambda: match.player(match.client, loser)["abilities"][0]["max_cooldown"] == base * .75)
    assert match.player(match.host, 1)["abilities"][0]["max_cooldown"] == base
    finish(match)
    print("PASS: Quick Study adjusts the targeted ability's replicated recharge", flush=True)


def check_reward_barrier(match, guest):
    configure(match, Health={}, Explosion={})
    command = match.command
    peers = [match.host, match.client, guest]
    prepare_peers(command, peers, [
        {"team": int(index != 0), "cards": {ARMOR: 1, FIREBALL: 1}}
        for index in range(3)
    ], [None, None])
    command(match.host, "start_match", {"cards_per_round": 1, "points_to_win": 100})
    for peer in peers:
        match.choose(peer, ARMOR)
    wait_for(lambda: command(match.host, "state")["phase"] == "Combat")
    losers = [command(peer, "state")["peer_id"] for peer in peers[1:]]

    command(match.host, "eliminate_players", {"players": losers})
    wait_for(lambda: hud(match, match.client)["reward_offer"] and hud(match, guest)["reward_offer"])
    for peer in peers:
        wait_for(lambda: hud(match, peer)["reward_pending"] == "2 players still need to choose")
    def offer_centered():
        panel = next((node for node in command(guest, "tree", {"depth": 8})
                      if node["path"].endswith("/RoundRewardOffer/RewardPanel")), None)
        if panel is None:
            return False
        rect = panel["rect"]
        viewport = command(guest, "state")["viewport"]
        return all(abs(rect["position"][axis] + rect["size"][axis] / 2 - viewport[axis] / 2) < 2
                   for axis in ("x", "y"))

    wait_for(offer_centered)
    accept_reward(match, match.client)
    wait_for(lambda: not hud(match, match.client)["reward_offer"])
    for peer in peers:
        wait_for(lambda: hud(match, peer)["reward_pending"] == "1 player still needs to choose")
    remaining_offer = hud(match, guest)["reward_offer"]
    time.sleep(21)  # Exceed the old 20-second offer expiry.
    for peer in peers:
        state = command(peer, "state")
        assert state["phase"] == "Rewards" and not state["hand"], state
    assert hud(match, guest)["reward_offer"] == remaining_offer
    command(guest, "choose_reward", {"choice": -1})
    for peer in peers:
        match.choose(peer, FIREBALL)
        assert hud(match, peer)["reward_pending"] is None
    wait_for(lambda: command(match.host, "state")["phase"] == "Combat")
    assert not item_names(match, guest)

    command(match.host, "eliminate_players", {"players": losers})
    wait_for(lambda: hud(match, match.client)["reward_offer"] and hud(match, guest)["reward_offer"])
    command(match.client, "choose_reward", {"choice": -1})
    assert command(match.host, "state")["phase"] == "Rewards"
    command(guest, "leave")
    wait_for(lambda: command(match.host, "state")["phase"] == "Draft")
    assert match.hand(match.host)
    finish(match)
    print("PASS: every pending decision blocks the draft beyond 20 seconds; skipping and leaving release the barrier", flush=True)


def main():
    manager = PlaytestManager()
    try:
        match = Match(manager.request, *(manager.launch(headless=True)["instance_id"] for _ in range(2)))
        normal(match)
        chaos(match)
        check_on_hit(match, "Lifesteal")
        check_on_hit(match, "Explosion")
        check_recharge(match)
        guest = manager.launch(headless=True)["instance_id"]
        check_reward_barrier(match, guest)
        for peer in (match.host, match.client, guest):
            errors = [line for line in manager.logs(peer, 1000)["text"].splitlines()
                      if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors
    finally:
        manager.stop()


if __name__ == "__main__":
    main()
