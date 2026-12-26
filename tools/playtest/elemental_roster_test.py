"""Draft and activate the complete configured roster on two real peers."""
from chaos_test import Match, PlaytestManager, aim, catalog, configure, draft, finish, point, wait_for


def roster(match):
    entries = catalog["abilities"]
    ordered = sorted(entries, key=lambda k: entries[k].get("behavior") != "elemental")
    for start in range(0, len(ordered), 8):
        batch = ordered[start:start + 8]
        left, right = batch[::2], batch[1::2]
        if len(right) < len(left):
            right.append(ordered[0])
        configure(match, {k: {"cooldown": .25} for k in left + right})
        client = draft(match, left, right)
        for peer, pid, deck, x in [(match.host, 1, left, 2150), (match.client, client, right, 2000)]:
            for k in deck:
                def equipped():
                    return next((a for a in match.player(peer, pid)["abilities"] if a["guid"] == k and a["stacks"]), None)
                ability = wait_for(equipped)
                if "Passive" not in entries[k]["tags"]:
                    match.command(peer, "wait", {"frames": 30})
                    aim(match, peer, point(x), ["Ability" + str(ability["slot"])], frames=4)
                print("PASS loadout", entries[k]["displayName"], flush=True)
        finish(match)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False, seed=13)["instance_id"] for _ in range(2)]
        roster(Match(manager.request, *peers))
        for peer in peers:
            errors = [line for line in (manager.get(peer).directory / "output.log").read_text().splitlines() if "ERROR:" in line]
            assert not errors, errors[:4]
    finally:
        manager.stop()
