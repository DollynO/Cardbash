"""Verify temporary keystones, replicated inventory and draw counts through round six."""
from chaos_test import Match, PlaytestManager, LIFE, DAGGER, ids
from smoke_test import prepare_peers, wait_for, choose_boon


def run():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False)["instance_id"] for _ in range(2)]
        command = manager.request
        host, client = peers
        match = Match(command, *peers)
        # Two previous picks are exhausted, so each player needs three distinct choices.
        pool = {LIFE: 3, DAGGER: 3, ids["Crit Bonus"]: 2}
        prepare_peers(command, peers, [dict(team=i, cards=pool) for i in range(2)], [None])
        command(host, "start_match", dict(escalating_draft=True, chaos_draft=True, points_to_win=999))
        loser = command(client, "state")["peer_id"]
        keys = {ids[name] for name in ("Living Titan", "One Punch", "Glass Cannon", "Machine Gun",
                                       "Spell Overload", "Petrified Blood")}
        for round_number, count in enumerate([4, 3, 3, 4, 4, 5], 1):
            took = {}
            for draw in range(1, count+1):
                for peer in peers:
                    label = f"Round {round_number} · Pick {draw}/{count}"
                    wait_for(lambda: command(peer, "state")["round_label"].startswith(label))
                    hand = wait_for(lambda: match.hand(peer))
                    if draw == 1 and round_number in (4, 6):
                        card, = keys.intersection(hand)
                        if round_number == 4 and peer == host:
                            # A stale submission must not consume this hand. A reroll must replace it.
                            command(host, "choose_card", dict(guid=card, stale=True))
                            button = next(n for n in command(host, "tree", {"depth": 8})
                                          if n["path"].endswith("/CardReroll"))
                            rect = button["rect"]
                            center = {k: rect["position"][k]+rect["size"][k]/2 for k in ("x", "y")}
                            command(host, "click", {"position": center})
                            wait_for(lambda: card not in match.hand(host))
                            card, = keys.intersection(wait_for(lambda: match.hand(host)))
                        took[peer] = card
                    else:
                        card = next(c for c in hand if c in pool)
                    match.choose(peer, card)
            wait_for(lambda: command(host, "state")["phase"] == "Combat")
            for peer, card in took.items():
                pid = command(peer, "state")["peer_id"]
                for observer in peers:
                    player = match.player(observer, pid)
                    assert card in player["inventory"] and card not in player["deck"], player
            print("PASS round", round_number, count, "picks", flush=True)
            if round_number < 6:
                command(host, "eliminate_players", {"players": [loser]})
                wait_for(lambda: command(client, "hud")["reward_offer"])
                choose_boon(command, client)
    finally:
        manager.stop()


if __name__ == "__main__":
    run()
