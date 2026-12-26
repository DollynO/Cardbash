"""Resolve catch-up choices through the multiplayer HUD and verify both run decks."""
import json
import math

from combo_test import aim, cast
from pathlib import Path

from server import PlaytestManager
from smoke_test import FIREBALL, Match, choose_boon, prepare_peers, wait_for

ARMOR = "798BBD60-2903-41B1-927F-06A27007B282"
BASE = json.loads((Path(__file__).resolve().parents[2] / "Config/card_base_config.json").read_text())
SPECIALS = {"Lifesteal", "StationaryHealing", "Damage", "Speed", "DamageAndSpeed"}


def configure(match):
    path = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
    path.write_text(json.dumps({
        "abilities": {FIREBALL: {"baseAilmentChance": 0, "cooldown": .3}},
        "catchUp": {"OutsideCountWeights": [0, 0, 0, 0, 100]},
        "rewards": {guid: {"enabled": entry["behavior"] in SPECIALS or entry["behavior"] == "SwapOffenseDefense"}
                    for guid, entry in BASE["rewards"].items()},
    }))


def finish(match):
    match.command(match.host, "leave")
    wait_for(lambda: match.command(match.client, "state")["stage"] == "menu")


def options(match):
    return match.command(match.client, "hud")["reward_offer"]


def click(match, choice, repeat=False):
    match.command(match.client, "choose_reward", {"choice": choice, "repeat_submission": repeat})


def fight(match, prefer=ARMOR):
    def tick():
        for peer in (match.host, match.client):
            hand = match.hand(peer)
            if hand:
                match.choose(peer, next((card for card in (prefer, FIREBALL) if card in hand), hand[0]))
        return match.command(match.host, "state")["phase"] == "Combat"
    wait_for(tick)


def advance(match, loser):
    match.command(match.host, "eliminate_players", {"players": [loser]})
    menu = wait_for(lambda: options(match))
    assert menu[0]["text"] == "Take a boon"
    assert not match.command(match.host, "hud")["reward_offer"]
    return menu


def verify_deck(match, loser, size, card=None, copies=None):
    for peer in (match.host, match.client):
        deck = match.player(peer, loser)["deck"]
        assert sum(deck.values()) == size, deck
        if card:
            assert deck.get(card, 0) == copies, deck


def check_healing(match, loser, stacks, stationary):
    positions = {1: {"x": 2000, "y": 1000}, loser: {"x": 2200, "y": 1000}}
    for pid, position in positions.items():
        match.command(match.host, "place_player", {"player_id": pid, "position": position})
    aim(match, match.host, positions[loser], frames=12)
    cast(match, match.host, FIREBALL, positions[loser])
    wait_for(lambda: match.player(match.host, loser)["health"] < 100)
    if stationary:
        # Moving restarts the delay. Measure effective healing only while below max.
        match.command(match.client, "input", {"actions": ["MoveRight"], "frames": 15})
        before = match.player(match.host, loser)["health"]
        match.command(match.host, "wait", {"frames": 30})
        assert match.player(match.host, loser)["health"] == before
        match.command(match.host, "wait", {"frames": 40})
        state = match.command(match.host, "state")
        match.command(match.host, "wait", {"frames": 60})
        end = match.command(match.host, "state")
        hp = lambda snapshot: next(p["health"] for p in snapshot["players"] if p["id"] == loser)
        seconds = (end["physics_frame"] - state["physics_frame"]) / 60
        assert math.isclose(hp(end) - hp(state), 2 * stacks * seconds, abs_tol=.15), (hp(state), hp(end), stacks, seconds)
        return
    before = match.player(match.host, loser)["health"]
    aim(match, match.client, positions[1], frames=12)
    cast(match, match.client, FIREBALL, positions[1])
    wait_for(lambda: match.player(match.host, 1)["health"] < 100)
    damage = 100 - match.player(match.host, 1)["health"]
    healed = match.player(match.host, loser)["health"] - before
    assert math.isclose(healed, damage * .1 * stacks, abs_tol=.01), (healed, damage, stacks)


def card_branch(match):
    configure(match)
    match.start(1, {ARMOR: 14, FIREBALL: 1}, points_to_win=1000)
    fight(match)
    loser = match.command(match.client, "state")["peer_id"]
    for turn, (name, preview, grow) in enumerate((
        ("Blood Price", "Lifesteal 0% → 10%", False),
        ("Blood Price", "Lifesteal 10% → 20%", False),
        ("Stillwater", "0 HP/s → 2 HP/s", False),
        ("Stillwater", "2 HP/s → 4 HP/s", True),
        ("Wind Charm", "0% → 20%", False),
    )):
        advance(match, loser)
        click(match, 1, repeat=True)
        offer = wait_for(lambda: (o if len(o := options(match)) == 5 else None))
        match.command(match.host, "redisplay_rewards")
        assert offer == options(match)
        assert len({o["text"].split(" · ")[0] for o in offer}) == 5
        assert all(not o["text"].startswith(("Chest Armor ·", "Fireball ·")) for o in offer)
        if turn == 0:
            assert any("Bonus damage 0% → 10%" in o["text"] for o in offer)
            assert any("Bonus damage 0% → 5% · Bonus speed 0% → 10%" in o["text"] for o in offer)
        index = next(i for i, o in enumerate(offer) if o["text"].startswith(name))
        assert preview in offer[index]["text"], offer[index]
        click(match, index, repeat=True)
        sizes = wait_for(lambda: (o if len(o := options(match)) == 2 else None))
        match.command(match.host, "redisplay_rewards")
        assert sizes == options(match)
        size = 16 if turn == 4 else 15
        assert f"Keep deck at {size}" in sizes[0]["text"]
        assert f"Add copy · {size} → {size + 1} · 0 of {size} → 1 of {size + 1} copies" == sizes[1]["text"]
        rewards = match.command(match.client, "hud")["rewards"]
        assert sum(item["name"] == name for item in rewards) == 1
        if turn in (1, 3):
            slot = next(item for item in rewards if item["name"] == name)
            assert slot["stacks"] == "2" and ("20%" if turn == 1 else "4 HP/s") in slot["details"], slot
        click(match, int(grow), repeat=True)
        verify_deck(match, loser, size + grow)
        stillwater = next(guid for guid, e in BASE["rewards"].items() if e["behavior"] == "StationaryHealing")
        fight(match, prefer=stillwater if turn == 4 else ARMOR)
        if turn == 4:
            rewards = match.command(match.client, "hud")["rewards"]
            assert [item["stacks"] for item in rewards if item["name"] == "Stillwater"] == ["3"]
            verify_deck(match, loser, 16, stillwater, 1)
        if turn < 4:
            check_healing(match, loser, 1 + turn % 2, turn >= 2)
    finish(match)
    print("PASS: committed offers, marginal stack previews, one application and both choices across 15/16 copies", flush=True)


def budget_effects(match):
    configure(match)
    match.start(1, {ARMOR: 8}, points_to_win=1000)
    fight(match)
    loser = match.command(match.client, "state")["peer_id"]
    for name, damage, movement in (("War Emblem", .1, 150), ("Wind Charm", .1, 180),
                                   ("Skirmisher Charm", .15, 195)):
        advance(match, loser)
        click(match, 1)
        offer = wait_for(lambda: (o if len(o := options(match)) == 5 else None))
        click(match, next(i for i, o in enumerate(offer) if o["text"].startswith(name)))
        for peer in (match.host, match.client):
            def applied():
                p = match.player(peer, loser)
                return math.isclose(p["fire_bonus"], damage, abs_tol=.0001) and math.isclose(
                    p["movement_speed"], movement, abs_tol=.001)
            wait_for(applied)
        click(match, 0)
        fight(match)
    finish(match)
    print("PASS: damage, speed and split budgets apply additive bonuses against base stats on both peers", flush=True)


def destruction(match):
    match.start(1, {ARMOR: 2, FIREBALL: 7}, points_to_win=1000)
    fight(match)
    loser = match.command(match.client, "state")["peer_id"]
    advance(match, loser)
    click(match, 2)
    cards = wait_for(lambda: (o if len(o := options(match)) == 2 else None))
    click(match, next(i for i, o in enumerate(cards) if "Chest Armor · 2 copies" == o["text"]))
    verify_deck(match, loser, 8, ARMOR, 1)
    assert float(match.command(match.client, "hud")["armor"]) == 30
    fight(match)
    assert not advance(match, loser)[2]["enabled"]
    choose_boon(match.command, match.client, choice=0)
    for peer in (match.host, match.client):
        wait_for(lambda: match.player(peer, loser)["max_health"] == 108)
    # Both available cards were picked in the last two draws, so the third hand passes.
    wait_for(lambda: match.command(match.host, "state")["phase"] == "Combat")
    advance(match, loser)
    choose_boon(match.command, match.client, choice=0)
    assert ARMOR in wait_for(lambda: match.hand(match.client))
    finish(match)
    print("PASS: destroy removes one drawable copy, preserves armor, disables at eight; chosen boon grants +8 life", flush=True)


def spent_draws(match):
    match.start(1, {FIREBALL: 8}, points_to_win=1000)
    fight(match)
    loser = match.command(match.client, "state")["peer_id"]
    for size in (8, 8, 8, 8, 8, 8, 8, 8, 7, 6):
        assert not advance(match, loser)[2]["enabled"]
        choose_boon(match.command, match.client, choice=0)
        fight(match)
        verify_deck(match, loser, size, FIREBALL, size)
    assert match.player(match.client, loser)["abilities"][0]["level"] == 2
    finish(match)
    print("PASS: final upgrade retained its copy; subsequent capped draws spent one copy each at eight and seven", flush=True)


def repeated_normal(match):
    # Four missing normal types and one guaranteed outside slot make repeated offers deterministic.
    catalog = match.command(match.host, "catalog")
    missing = {item["guid"] for item in catalog if item["type"] == "Item" and item["name"] in
               {"Chest Armor", "Swift Boots", "Crit Dagger", "Life Armour"}}
    assert len(missing) == 4
    deck = {item["guid"]: 1 for item in catalog if item["type"] in ("Ability", "Item") and item["guid"] not in missing}
    path = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
    path.write_text(json.dumps({"catchUp": {"OutsideCountWeights": [1, 0, 0, 0, 0]}}))
    match.start(1, deck, points_to_win=1000)
    fight(match)
    loser = match.command(match.client, "state")["peer_id"]
    size = len(deck)
    for count in (0, 1):
        advance(match, loser)
        click(match, 1)
        offer = wait_for(lambda: (o if len(o := options(match)) == 5 else None))
        assert sum(o["text"].startswith(("Chest Armor ·", "Swift Boots ·", "Crit Dagger ·", "Life Armour ·")) for o in offer) == 4
        click(match, next(i for i, o in enumerate(offer) if o["text"].startswith("Chest Armor ·")))
        copies = wait_for(lambda: (o if len(o := options(match)) == 2 else None))
        assert f"{count} of {size} → {count+1} of {size+1} copies" in copies[1]["text"]
        click(match, 1)
        size += 1
        verify_deck(match, loser, size, ARMOR, count + 1)
        fight(match)
    finish(match)
    print("PASS: repeat offers exclude every original type and show real duplicate copy counts", flush=True)


def legacy_effects(match):
    path = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
    for behavior, name in (("Recharge", "Quick Study"), ("Explosion", "Chain Reaction")):
        path.write_text(json.dumps({"rewards": {
            guid: {"enabled": entry["behavior"] == behavior} for guid, entry in BASE["rewards"].items()
        }, "abilities": {FIREBALL: {"baseAilmentChance": 0}}}))
        match.start(1, {FIREBALL: 4, ARMOR: 4})
        fight(match, prefer=FIREBALL)
        loser = match.command(match.client, "state")["peer_id"]
        advance(match, loser)
        click(match, 1)
        offer = wait_for(lambda: (o if len(o := options(match)) == 5 else None))
        click(match, next(i for i, o in enumerate(offer) if o["text"].startswith(name)))
        click(match, 0)
        fight(match)
        if behavior == "Recharge":
            base = BASE["abilities"][FIREBALL]["cooldown"]
            for peer in (match.host, match.client):
                assert math.isclose(match.player(peer, loser)["abilities"][0]["max_cooldown"], base * .9, abs_tol=.001)
        else:
            for pid, x in ((1, 2000), (loser, 2200)):
                match.command(match.host, "place_player", {"player_id": pid, "position": {"x": x, "y": 1000}})
            point = {"x": 2000, "y": 1000}
            aim(match, match.client, point, frames=12)
            cast(match, match.client, FIREBALL, point)
            # Direct Fireball and the one delayed blast both use the combat hit pipeline.
            wait_for(lambda: match.player(match.host, 1)["health"] <= 79)
        finish(match)
    print("PASS: budget-priced Quick Study and Chain Reaction resolve through combat", flush=True)


def scarce_catalog(match):
    path = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
    path.write_text(json.dumps({
        "rewards": {guid: {"enabled": entry["behavior"] == "StationaryHealing"} for guid, entry in BASE["rewards"].items()},
        "catchUp": {"OutsideCountWeights": [0, 0, 0, 0, 1]},
    }))
    deck = {item["guid"]: 1 for item in match.command(match.host, "catalog")}
    match.start(1, deck, points_to_win=1000)
    fight(match)
    loser = match.command(match.client, "state")["peer_id"]
    advance(match, loser)
    click(match, 2)
    cards = wait_for(lambda: (o if len(o := options(match)) == len(deck) else None))
    click(match, next(i for i, o in enumerate(cards) if o["text"].startswith("Chest Armor ·")))
    fight(match)
    advance(match, loser)
    click(match, 1)
    cards = wait_for(lambda: (o if len(o := options(match)) == 1 else None))
    assert cards[0]["text"].startswith("Stillwater ·")
    title = match.command(match.client, "hud")["reward_title"]
    # The committed offer identifies both shortages even after an original card was destroyed.
    assert "eligible: 1 outside, 0 normal" in title
    click(match, 0)
    click(match, 1)
    fight(match)
    assert not advance(match, loser)[1]["enabled"]
    finish(match)
    print("PASS: scarce catalog reports both shortages and preserves original-deck exclusions", flush=True)


def chaos_barrier(match, guest):
    peers = (match.host, match.client, guest)
    path = Path(match.command(match.host, "ping")["user_data"]) / "card_custom_config.json"
    path.write_text(json.dumps({"rewards": {guid: {"enabled": entry["behavior"] == "SwapOffenseDefense"}
                                            for guid, entry in BASE["rewards"].items()}}))
    prepare_peers(match.command, peers, [{"team": int(i > 0), "cards": {ARMOR: 4, FIREBALL: 4}}
                                         for i in range(3)], [None, None])
    match.command(match.host, "start_match", {"cards_per_round": 1, "points_to_win": 1000, "chaos_draft": True})
    for round_number in range(1, 5):
        # Only two types are available. Both are exhausted in round three.
        if round_number != 3:
            for peer in peers:
                hand = wait_for(lambda: match.hand(peer))
                if round_number == 4:
                    assert hand == [ARMOR], hand
                match.choose(peer, ARMOR if ARMOR in hand else hand[0])
        wait_for(lambda: match.command(match.host, "state")["phase"] == "Combat")
        if round_number == 4:
            for peer in peers:
                assert "Trading Places" in match.command(peer, "hud")["arena_rule"]
            break
        losers = [match.command(p, "state")["peer_id"] for p in peers[1:]]
        match.command(match.host, "eliminate_players", {"players": losers})
        wait_for(lambda: options(match))
        choose_boon(match.command, match.client)
        assert match.command(match.host, "state")["phase"] == "Rewards"
        for peer in peers:
            wait_for(lambda: match.command(peer, "hud")["reward_pending"] == "1 player still needs to choose")
        choose_boon(match.command, guest)
    finish(match)
    print("PASS: independent losing-player choices block the draft; chaos still activates on round four", flush=True)


def main():
    manager = PlaytestManager()
    try:
        match = Match(manager.request, *(manager.launch(headless=True)["instance_id"] for _ in range(2)))
        card_branch(match)
        budget_effects(match)
        destruction(match)
        spent_draws(match)
        repeated_normal(match)
        legacy_effects(match)
        scarce_catalog(match)
        guest = manager.launch(headless=True)["instance_id"]
        chaos_barrier(match, guest)
        for peer in (match.host, match.client, guest):
            errors = [line for line in manager.logs(peer, 1000)["text"].splitlines()
                      if "ERROR:" in line or "Exception:" in line]
            assert not errors, errors
    finally:
        manager.stop()


if __name__ == "__main__":
    main()
