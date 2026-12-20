#!/usr/bin/env python3
"""Exercise two real Godot peers through the same commands exposed over MCP."""
import argparse
import json
import math
import socket
import time

from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from loopback_relay import LoopbackRelay
from server import PlaytestManager

FIREBALL = "EE277E3F-A8D2-4AE8-9DE4-01B8158DD000"


def wait_for(check, timeout=10):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        result = check()
        if result:
            return result
        time.sleep(0.1)
    raise AssertionError("Timed out waiting for expected state")


def prepare_peers(command, peers, options, relays):
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as reservation:
        reservation.bind(("127.0.0.1", 0))
        game_port = reservation.getsockname()[1]
    host = peers[0]
    command(host, "host", {"port": game_port, "username": "Bridge host"})
    for i, (client, relay) in enumerate(zip(peers[1:], relays, strict=True)):
        if relay:
            relay.forward_to(game_port)
        command(client, "join", {"port": relay.port if relay else game_port, "host_port": game_port, "username": f"Bridge client {i+1}"})
    wait_for(lambda: len(command(host, "state")["lobby_players"]) == len(peers))
    for peer, deck in zip(peers, options, strict=True):
        cards = deck.get("cards")
        if cards and sum(cards.values()) < 8:
            # Small fixtures specify the desired types. Repeat their first card to make a legal starting deck.
            cards = dict(cards)
            cards[next(iter(cards))] += 8 - sum(cards.values())
            deck = dict(deck, cards=cards)
        command(peer, "prepare_player", deck)
    wait_for(lambda: all(p["ready"] for p in command(host, "state")["lobby_players"]))


def choose_boon(command, peer, choice=1):
    command(peer, "choose_reward", {"choice": 0})
    wait_for(lambda: any("+" in option["text"] for option in command(peer, "hud")["reward_offer"]))
    command(peer, "choose_reward", {"choice": choice})


def start_peers(command, peers, options, draws, points_to_win, relays):
    prepare_peers(command, peers, options, relays)
    command(peers[0], "start_match", {"cards_per_round": draws, "points_to_win": points_to_win})


class Match:
    def __init__(self, command, host, client):
        self.command = command
        self.host = host
        self.client = client

    def start(self, draws, cards=None, same_team=False, points_to_win=100, relay=None, client_deck=None):
        options = [{"team": 0}, {"team": 0 if same_team else 1}]
        if cards:
            for player in options:
                player["cards"] = cards
        if client_deck:
            options[1] = {"team": options[1]["team"], "saved_deck_guid": client_deck}
        start_peers(self.command, [self.host, self.client], options, draws, points_to_win, [relay])

    def hand(self, instance):
        state = self.command(instance, "state")
        return [card["guid"] for card in state["hand"]] if state["card_selection_visible"] else []

    def choose(self, instance, guid):
        wait_for(lambda: guid in self.hand(instance))
        self.command(instance, "choose_card", {"guid": guid})

    def player(self, instance, identifier):
        return next(p for p in self.command(instance, "state")["players"] if p["id"] == identifier)


def check_impaired_movement(match, relay, peer):
    host, client = match.host, match.client
    command = match.command
    command(host, "place_player", {"player_id": peer, "position": {"x": 2200, "y": 1000}})
    wait_for(lambda: abs(match.player(client, peer)["position"]["x"] - 2200) < 3)
    initial_corrections = match.player(client, peer)["reconciliations"]
    with ThreadPoolExecutor(max_workers=1) as executor:
        motion = executor.submit(command, client, "input", {"actions": ["MoveRight"], "frames": 60})
        wait_for(lambda: match.player(host, peer)["velocity"]["x"] > 0)
        relay.upstream_paused.set()
        try:
            interrupted = match.player(host, peer)["position"]["x"]
            wait_for(lambda: match.player(host, peer)["velocity"]["x"] == 0)
            predicted = next(p for p in motion.result()["players"] if p["id"] == peer)
            stopped = match.player(host, peer)["position"]["x"]
            stopping_distance = stopped - interrupted
            assert 0 <= stopping_distance <= 27.5, stopping_distance
            prediction_error = abs(predicted["position"]["x"] - stopped)
            assert prediction_error > 10, prediction_error
        finally:
            relay.upstream_paused.clear()

    def converged():
        owner = match.player(client, peer)
        return (match.player(host, peer)["velocity"]["x"] == owner["velocity"]["x"] == 0
                and abs(owner["position"]["x"] - stopped) <= 2.1
                and owner["reconciliations"] > initial_corrections)

    wait_for(converged)
    assert relay.dropped > 0
    print(f"PASS: 50 ms each way, every ninth datagram dropped; input outage stopped the server "
          f"after {stopping_distance:.1f} px; owner corrected {prediction_error:.1f} px to within 2.1 px", flush=True)


def check_combat_victory(match, relay, variant, saved_deck):
    host, client = match.host, match.client
    command = match.command
    match.start(1, {variant: 1}, points_to_win=50, relay=relay, client_deck=saved_deck)
    peer = command(client, "state")["peer_id"]
    command(host, "fail_next_pick", {"player_id": peer, "guid": variant})
    match.choose(host, variant)
    match.choose(client, variant)
    wait_for(lambda: command(client, "state")["phase"] == "Combat")
    assert any("Your pick was skipped" in line for line in command(client, "state")["feed"])
    assert match.player(host, peer)["abilities"] == []
    first, = match.player(host, 1)["abilities"]
    assert first["guid"] == variant and first["level"] == 0 and abs(first["max_cooldown"] - 0.1) < 0.001
    print("PASS: second pick failed; first pick applied exactly once and affected player notified", flush=True)
    check_impaired_movement(match, relay, peer)

    def expect_score(instance, phase, score):
        def reached_score():
            state = command(instance, "state")
            if state["phase"] == phase and state["scores"].get("0") == score:
                return state

        try:
            return wait_for(reached_score)
        except AssertionError as error:
            observations = {role: {"state": command(p, "state"), "events": command(p, "events")[-20:]}
                            for role, p in (("host", host), ("client", client))}
            role = "host" if instance == host else "client"
            raise AssertionError(f"{role} expected {phase} with {score} points. {observations}") from error

    aim = {"x": 2200, "y": 1000}
    for round_number in (1, 2):
        for player_id, pos in ((1, {"x": 2000, "y": 1000}), (peer, aim)):
            command(host, "place_player", {"player_id": player_id, "position": pos})
            wait_for(lambda: math.dist(list(match.player(client, player_id)["position"].values()), list(pos.values())) < 3)
        aimed = command(host, "input", {"aim": aim, "aim_space": "world", "frames": 12})
        caster = next(p for p in aimed["players"] if p["id"] == 1)
        assert caster["aim"] == aim and caster["abilities"][0]["stacks"] > 0, caster

        phase = "Rewards" if round_number == 1 else "Results"
        score = 25 * round_number
        if round_number == 2:
            relay.downstream_paused.set()
        try:
            command(host, "input", {"actions": ["Ability1"], "aim": aim, "aim_space": "world", "frames": 3})
            host_state = expect_score(host, phase, score)
            if round_number == 2:
                waiting = command(client, "state")
                assert waiting["phase"] == "Combat" and waiting["scores"].get("0") == 25, waiting
        finally:
            relay.downstream_paused.clear()

        for state in (host_state, expect_score(client, phase, score)):
            killer, victim = sorted(state["players"], key=lambda p: p["id"])
            assert killer["kills"] == victim["deaths"] == round_number
            assert state["scores"].get("1", 0) == 0
            if round_number == 1:
                assert state["round_label"] == "Round 2" and state["phase"] == "Rewards", state["round_label"]
                assert victim["targetable"] and victim["health"] == victim["max_health"] > 0
            else:
                assert state["phase"] == "Results" and state["round_label"] == "Match over · Winner: Yellow"
        if round_number == 1:
            recap = command(client, "hud")["death_recap"]
            assert recap and "Finishing hit · Playtest flare · Bridge host · 100 Fire" in recap, recap
            assert not command(host, "hud")["death_recap"]
            wait_for(lambda: command(client, "hud")["reward_offer"])
            assert not match.hand(host) and not match.hand(client)
            choose_boon(command, client)
            match.choose(client, variant)  # The failed pick did not exhaust this card.
            wait_for(lambda: command(client, "state")["phase"] == "Combat")
            assert match.player(host, 1)["abilities"][0]["level"] == 0
    for instance in (host, client):
        scores = [e["score"] for e in command(instance, "events") if e["team"] == 0]
        assert scores[-4:] == [10, 25, 35, 50], scores
    print("PASS: host-only JSON variant, respawn and scores 25/50; client recovered both winning score updates "
          "and Yellow victory after a downstream outage", flush=True)
    command(host, "leave")
    wait_for(lambda: command(client, "state")["stage"] == "menu")


def check_custom_abilities(match):
    host, client = match.host, match.client
    base = json.loads((Path(__file__).resolve().parents[2] / "Config/card_base_config.json").read_text())["abilities"]
    aegis = "C19D6DD4-E8D5-488B-A89C-58A20211BA26"
    orbit = "10633462-9097-41ED-9331-6454F0AEAF93"
    variant = "41F26F07-0D69-41B9-92AE-E23AD9D541AB"
    projectile = dict(base[FIREBALL], displayName="Playtest flare", cooldown=0.1, baseDamage=1000,
                      params=dict(base[FIREBALL]["params"], projectileSpeed=600))
    custom = {variant: projectile, aegis: {"cooldown": 0.15, "params": {"maxCharges": 4}},
              orbit: {"cooldown": 0.15, "maxStack": 2}}
    # Each launched instance has its own fresh user-data directory.
    config = Path(match.command(host, "ping")["user_data"]) / "card_custom_config.json"
    with config.open("x") as file:
        json.dump({"abilities": custom}, file)
    saved_deck = "c04b6111-213e-4f13-bc0e-3b9bf16233f2"
    decks = Path(match.command(client, "ping")["user_data"]) / "decks.json"
    with decks.open("x") as file:
        json.dump([{"guid": saved_deck, "name": "Saved flare", "icon": 0, "cards": {variant: 8}}], file)
    try:
        with LoopbackRelay() as relay:
            check_combat_victory(match, relay, variant, saved_deck)
        match.start(1, {aegis: 1, orbit: 1}, points_to_win=50)
        match.choose(host, aegis)
        match.choose(client, orbit)
        peer = match.command(client, "state")["peer_id"]
        for instance in (host, client):
            for identifier, capacity in ((1, 4), (peer, 2)):
                wait_for(lambda: len(match.player(instance, identifier)["abilities"]) == 1)
                player = match.player(instance, identifier)
                assert player["abilities"][0]["max_stacks"] == capacity and player["ring_limits"] == [capacity], player
        for player_id, x in ((1, 2000), (peer, 2400)):
            match.command(host, "place_player", {"player_id": player_id, "position": {"x": x, "y": 1000}})
        for player_id, capacity in ((1, 4), (peer, 2)):
            wait_for(lambda: match.player(host, player_id)["abilities"][0]["stacks"] == capacity)
        print("PASS: migrated Aegis and configured ice shard capacities match replicated abilities and rings", flush=True)
        match.command(host, "leave")
        wait_for(lambda: match.command(client, "state")["stage"] == "menu")
    finally:
        decks.unlink()
        config.unlink()


def check_card_presentation(match):
    orb = "7C413FE5-8AA4-4BAE-B7DE-134EB160DFCB"
    converter = "DC0A184A-8936-497E-BE0D-9EB3922A51AE"
    peers = (match.host, match.client)
    def check_breakdown(text):
        assert "Damage breakdown" in text and "16 Fire" in text, text
        conversion = next(line for line in text.splitlines() if "Fire frost converter" in line)
        assert "−8 Fire" in conversion and "+8 Ice" in conversion, conversion
        bonus = next(line for line in text.splitlines() if "Fire Orb" in line)
        assert "+1.6 Fire" in bonus, bonus
        assert "9.6 Fire" in text.split("Outgoing")[-1] and "8 Ice" in text.split("Outgoing")[-1], text
    match.start(4, {FIREBALL: 2, orb: 1, converter: 1})
    for draw, pick in enumerate((FIREBALL, converter, orb, FIREBALL)):
        for peer in peers:
            wait_for(lambda: pick in match.hand(peer))
            hud = match.command(peer, "hud")
            if draw == 0:
                assert "Team score 0 / 10" in hud["reroll_text"] and not hud["reroll_enabled"], hud["reroll_text"]
            if pick == orb:
                preview = hud["offers"][orb]
                before, after = preview.split(" → ")
                assert "Fireball" in before and "8 Fire" in before and "8 Ice" in before, preview
                assert "9.6 Fire" in after and "8 Ice" in after, preview
                assert "9.6 Fire" not in hud["slot_details"][0], hud["slot_details"][0]
            if pick == FIREBALL:
                detail = match.command(peer, "hud")["offers"][FIREBALL]
                if draw == 3:
                    assert "Upgrade I → II" in detail, detail
                    assert "II · This pick" in detail and "1 → 2" in detail, detail
                    assert "9.6 Fire" in detail and "8 Ice" in detail, detail
                    check_breakdown(match.command(peer, "hud", {"inspect_damage": True})["offers"][FIREBALL])
                else:
                    assert "16 Fire" in detail and "II · Locked" in detail, detail
            match.choose(peer, pick)
    for peer in peers:
        wait_for(lambda: match.command(peer, "state")["phase"] == "Combat")
        slot = match.command(peer, "hud")["slot_details"][0]
        assert "Equipped · Tier II" in slot and "II · Unlocked" in slot and "III · Locked" in slot, slot
        assert "#ff897a]9.6 Fire" in slot and "#85d6ff]8 Ice" in slot, slot
        def inspect():
            return match.command(peer, "hud", {"inspect_damage": True})["slot_details"][0]
        check_breakdown(inspect())
        owner = match.command(peer, "state")["peer_id"]
        match.command(match.host, "change_item", {"player_id": owner, "guid": converter, "action": "disable"})
        wait_for(lambda: "19.2 Fire" in match.command(peer, "hud")["slot_details"][0])
        changed = inspect()
        assert "Fire frost converter" not in changed and "+3.2 Fire" in changed, changed
        match.command(match.host, "change_item", {"player_id": owner, "guid": converter, "action": "enable"})
        wait_for(lambda: "Fire frost converter" in inspect())
        check_breakdown(inspect())
    match.command(match.host, "leave")
    wait_for(lambda: match.command(match.client, "state")["stage"] == "menu")
    ice_orb = "794C949A-0F0D-4DB4-8FB4-EED63B388E5F"
    fire_lightning = "A09EFD9E-42B1-4D38-A6A2-61D79604D1E1"
    match.start(8, {FIREBALL: 3, converter: 3, ice_orb: 1, fire_lightning: 1})
    for draw, pick in enumerate((FIREBALL, converter, FIREBALL, converter, ice_orb, converter, FIREBALL, fire_lightning)):
        for peer in peers:
            if draw == 5:
                wait_for(lambda: pick in match.hand(peer))
                assert "Unchanged · Fireball" in match.command(peer, "hud")["offers"][converter]
            match.choose(peer, pick)
    for peer in peers:
        wait_for(lambda: match.command(peer, "state")["phase"] == "Combat")
        detail = match.command(peer, "hud", {"inspect_damage": True})["slot_details"][0]
        hit, blast = detail.split("Delayed blast")
        assert "converter ×3" in hit and "−16 Fire" in hit and "19.2 Ice" in hit, hit
        assert "converter ×3" in blast and "−50 Fire" in blast and "60 Ice" in blast, blast
        assert "Lightning" not in detail, detail
    match.command(match.host, "leave")
    wait_for(lambda: match.command(match.client, "state")["stage"] == "menu")
    print("PASS: card tiers, live item attribution, stacked conversion cap and delayed blast on both peers", flush=True)


def check_reroll_purchase(match):
    host, client = match.host, match.client
    command = match.command
    deck = {card["guid"]: 1 for card in command(host, "catalog") if card["type"] == "Ability"}
    match.start(1, deck)
    for peer in (host, client):
        match.choose(peer, wait_for(lambda: match.hand(peer))[0])
    wait_for(lambda: command(host, "state")["phase"] == "Combat")
    command(host, "eliminate_players", {"players": [command(client, "state")["peer_id"]], "killer_id": 1})
    wait_for(lambda: command(client, "hud")["reward_offer"])
    choose_boon(command, client)
    old_hand = wait_for(lambda: match.hand(host))
    hud = command(host, "hud")
    assert hud["reroll_enabled"] and hud["free_reroll"] and "Team score 25 → 25" in hud["reroll_text"], hud["reroll_text"]
    button = next(n for n in command(host, "tree", {"depth": 8}) if n["path"].endswith("/CardReroll"))
    rect = button["rect"]
    center = {axis: rect["position"][axis] + rect["size"][axis] / 2 for axis in ("x", "y")}
    command(host, "click", {"position": center})
    wait_for(lambda: not command(host, "hud")["free_reroll"])
    assert command(host, "state")["scores"]["0"] == 25
    paid_hand = match.hand(host)
    assert paid_hand and set(old_hand).isdisjoint(paid_hand)
    assert "Team score 25 → 15" in command(host, "hud")["reroll_text"]
    command(host, "click", {"position": center})
    for peer in (host, client):
        wait_for(lambda: command(peer, "state")["scores"].get("0") == 15)
    assert set(paid_hand).isdisjoint(match.hand(host))
    assert "Team score 15 → 5" in command(host, "hud")["reroll_text"]
    command(host, "leave")
    wait_for(lambda: command(client, "state")["stage"] == "menu")
    print("PASS: winner used one free reroll, then paid the displayed team points for the next replacement", flush=True)


def check_delayed_swap(match):
    host, client = match.host, match.client
    command = match.command
    base = json.loads((Path(__file__).resolve().parents[2] / "Config/card_base_config.json").read_text())["abilities"]
    names = ("Fireball", "Ice Arrow", "Fire Slash", "Blink")
    guids = [next(k for k, definition in base.items() if definition["displayName"] == name) for name in names]
    with LoopbackRelay() as relay:
        match.start(4, dict.fromkeys(guids, 1), relay=relay)
        for guid in guids:
            for peer in (host, client):
                match.choose(peer, guid)
        peer_id = command(client, "state")["peer_id"]
        def equipped():
            return match.player(client, peer_id)["abilities"]
        wait_for(lambda: len(equipped()) == 4 and all(a["stacks"] == a["max_stacks"] for a in equipped()), timeout=30)
        begin = time.monotonic()
        before = relay.downstream_bytes
        command(client, "wait", {"frames": 90})
        idle_rate = (relay.downstream_bytes - before) / (time.monotonic() - begin)
        begin = time.monotonic()
        before = relay.downstream_bytes
        # A simultaneous press spends only the first slot's charge, including on a remote owner.
        command(client, "input", {"actions": ["Ability1", "Ability2"], "aim": {"x": 2400, "y": 0}, "aim_space": "world", "frames": 4})
        def shared_cooldowns():
            timers = command(client, "hud")["slot_cooldowns"][1:]
            return timers if all(timer is not None for timer in timers) else None

        timers = wait_for(shared_cooldowns)
        assert all(timer == timers[0] for timer in timers) and 0 < float(timers[0]) <= 0.4, timers
        wait_for(lambda: equipped()[0]["stacks"] == 0)
        def recharge_only():
            recharge, *ready = command(client, "hud")["slot_cooldowns"]
            return recharge is not None and float(recharge) > 0.4 and not any(ready)

        wait_for(recharge_only)
        assert command(host, "hud")["slot_cooldowns"] == [None] * 4
        print("PASS: shared cooldown appears on ready slots for the casting peer and clears before charge recovery", flush=True)
        result = command(client, "swap_ability", {"source": 1, "target": 2, "replay_previous": True})
        slots = next(p for p in result["players"] if p["id"] == peer_id)["abilities"]
        assert [a["guid"] for a in slots] == [guids[1], guids[0], *guids[2:]], slots
        assert slots[0]["stacks"] == slots[0]["max_stacks"] and slots[1]["stacks"] == 0, slots
        icons = command(client, "hud")["slots"]
        assert icons == [base[a["guid"]]["iconPath"] for a in slots], icons
        wait_for(lambda: equipped()[1]["stacks"] == equipped()[1]["max_stacks"])
        cast_rate = (relay.downstream_bytes - before) / (time.monotonic() - begin)
        command(client, "input", {"actions": ["Ability1"], "frames": 3})
        wait_for(lambda: equipped()[0]["stacks"] == 0)
        arrow = next(a for a in match.player(host, peer_id)["abilities"] if a["guid"] == guids[1])
        assert arrow["slot"] == 1 and arrow["stacks"] == 0, arrow
        print(f"PASS: four-slot swap under loss ignored the previous revision and recharged the new slot; "
              f"downstream UDP bytes/s idle={idle_rate:.0f}, casting and swapping={cast_rate:.0f}", flush=True)
        command(host, "leave")
        wait_for(lambda: command(client, "state")["stage"] == "menu")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rendered", action="store_true", help="Also verify screenshot capture using the GPU.")
    parser.add_argument("--godot")
    args = parser.parse_args()
    manager = PlaytestManager(godot=args.godot)
    try:
        host = manager.launch(headless=not args.rendered)["instance_id"]
        client = manager.launch(headless=True)["instance_id"]
        print("Instances:", json.dumps([i.info() for i in manager.instances.values()]), flush=True)
        command = manager.request
        # The bridge is opt-in and authenticated, even on localhost.
        with socket.create_connection(("127.0.0.1", manager.get(host).port), timeout=3) as peer:
            peer.sendall(b'{"token":"wrong","command":"state"}\n')
            with peer.makefile("rb") as stream:
                reply = json.loads(stream.readline())
            assert not reply["ok"] and "token" in reply["error"]
        match = Match(command, host, client)
        match.start(2)
        for instance in (host, client):
            match.choose(instance, FIREBALL)
        wait_for(lambda: command(host, "state")["phase"] == "Combat")
        print("PASS: exhausted hands automatically pass the second draw", flush=True)
        command(host, "wait", {"frames": 30})
        client_id = command(client, "state")["peer_id"]

        command(host, "place_player", {"player_id": client_id, "position": {"x": 2200, "y": 1000}})
        wait_for(lambda: abs(match.player(client, client_id)["position"]["x"] - 2200) < 5)
        start = match.player(client, client_id)["position"]
        command(client, "input", {"actions": ["MoveRight"], "frames": 30})
        end = match.player(client, client_id)["position"]
        assert end["x"] > start["x"] + 10, ("Movement input failed", start, end)
        def movement_settled():
            server = match.player(host, client_id)
            local = match.player(client, client_id)
            return (server["velocity"]["x"] == local["velocity"]["x"] == 0
                    and server["position"]["x"] > start["x"] + 10
                    and abs(server["position"]["x"] - local["position"]["x"]) < 5)
        try:
            wait_for(movement_settled)
        except AssertionError as error:
            raise AssertionError((start, end, match.player(host, client_id), match.player(client, client_id))) from error
        print("PASS: authentication, lobby, card selection, movement and replication", flush=True)

        command(host, "place_player", {"player_id": 1, "position": {"x": 2000, "y": 1000}})
        command(host, "place_player", {"player_id": client_id, "position": {"x": 2200, "y": 1000}})
        wait_for(lambda: math.dist(list(match.player(client, client_id)["position"].values()), [2200, 1000]) < 5)
        before = match.player(host, client_id)["health"]
        aim = {"x": 2200, "y": 1000}
        command(host, "input", {"aim": aim, "aim_space": "world", "frames": 30})
        assert match.player(host, 1)["aim"] == aim, "Virtual aim did not reach PlayerInput"
        wait_for(lambda: match.player(host, 1)["abilities"][0]["stacks"] > 0)
        command(host, "input", {"actions": ["Ability1"], "aim": aim, "aim_space": "world", "frames": 3})
        after = wait_for(lambda: (p if (p := match.player(host, client_id))["health"] < before else None))
        wait_for(lambda: abs(match.player(client, client_id)["health"] - after["health"]) < 0.01)
        print(f"PASS: Fireball damage replicated ({before} -> {after['health']})", flush=True)
        assert command(host, "events")
        assert command(host, "tree", {"depth": 2})
        assert any(c["guid"] == FIREBALL for c in command(host, "catalog"))
        if args.rendered:
            response = manager.call("playtest_command", {"instance_id": host, "command": "screenshot"})
            assert response["content"][1]["type"] == "image"
            print("PASS: screenshot", response["content"][0]["text"], flush=True)
        else:
            try:
                command(host, "screenshot")
                raise AssertionError("Headless screenshot should fail explicitly")
            except RuntimeError as error:
                assert "headless=false" in str(error)
        command(host, "leave")
        wait_for(lambda: command(client, "state")["stage"] == "menu")
        catalog = command(host, "catalog")
        abilities = [entry["guid"] for entry in catalog if entry["type"] == "Ability"][:5]
        assert len(abilities) == 5
        match.start(5, dict.fromkeys(abilities, 1), same_team=True, points_to_win=1)
        for guid in abilities[:4]:
            for instance in (host, client):
                match.choose(instance, guid)
        for instance in (host, client):
            options = wait_for(lambda: match.hand(instance))
            assert set(options) <= set(abilities[:4]), "Offered a fifth distinct ability"
            match.choose(instance, options[0])
        for instance in (host, client):
            wait_for(lambda: command(instance, "state")["phase"] == "Results")
        players = command(host, "state")["players"]
        assert all(len(p["abilities"]) == 4 and sum(a["level"] for a in p["abilities"]) == 1 for p in players)
        print("PASS: full loadouts receive upgrades and both peers reach results", flush=True)
        command(client, "leave")
        wait_for(lambda: len(command(host, "state")["players"]) == 1)
        command(host, "leave")

        check_card_presentation(match)
        check_reroll_purchase(match)
        check_delayed_swap(match)
        check_custom_abilities(match)

        match.start(1, points_to_win=1)
        match.choose(host, FIREBALL)
        manager.stop(client)
        wait_for(lambda: command(host, "state")["phase"] == "Results", timeout=30)
        survivors = command(host, "state")["players"]
        assert len(survivors) == 1 and survivors[0]["abilities"][0]["guid"] == FIREBALL
        print("PASS: leaving and disconnecting release the draft and team roster", flush=True)
        command(host, "leave")
        for instance in (host, client):
            errors = [line for line in manager.logs(instance, 1000)["text"].splitlines()
                      if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors
        print("PASS: return to menu; no runtime errors", flush=True)
    finally:
        manager.stop()


if __name__ == "__main__":
    main()
