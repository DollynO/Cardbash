"""Start real drafts from the four documented pools. Saved copies weight each hand."""
from collections import Counter
from chaos_test import Match, PlaytestManager, ids
from combo_test import finish
from smoke_test import prepare_peers, wait_for

builds = {
    "Glass Cannon": ["Meteor", "Meteor", "Blink", "Fireball", "Glass Cannon", "Glass Cannon", "One Punch", "Multishot"],
    "Living Titan": ["Consecrated Slash", "Consecrated Slash", "Grappling Hook", "Life Armour", "Life Armour",
                     "Life Armour", "Living Titan", "Titanic Strength", "Giant's Reach", "Immortal Flesh"],
    "Projectile Hell": ["Fireball", "Fireball", "Ric-O-Spam", "Multishot", "Multishot", "Spell Overload",
                        "Recursive Ammunition", "Combustion", "Infernal Core", "Flamespit", "Conductor"],
    "Retaliation": ["Soul Harvest", "Soul Harvest", "Fire Slash", "Petrified Blood", "Frenzy", "Pain to Power",
                    "Bloodlust", "Blood Nova", "Thorn King", "Overflow"],
}


def run():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False, seed=71)["instance_id"] for _ in range(2)]
        match = Match(manager.request, *peers)
        for pair in (list(builds)[:2], list(builds)[2:]):
            pools = [Counter(ids[card] for card in builds[name]) for name in pair]
            prepare_peers(match.command, peers, [dict(team=i, cards=pool) for i, pool in enumerate(pools)], [None])
            match.command(peers[0], "start_match", {"escalating_draft": True})
            for draw in range(4):
                for peer, pool in zip(peers, pools):
                    hand = wait_for(lambda: match.hand(peer))
                    assert set(hand) <= pool.keys()
                    preferred = next(iter(pool))
                    match.choose(peer, preferred if draw == 0 and preferred in hand else hand[0])
            for peer in peers:
                wait_for(lambda: match.command(peer, "state")["phase"] == "Combat")
                assert match.command(peer, "state")["settings"]["PointsToWin"] == 200
            print("PASS", pair, flush=True)
            finish(match)
    finally:
        manager.stop()


if __name__ == "__main__":
    run()
