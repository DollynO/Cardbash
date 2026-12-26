"""Measure server and observer polygons, then cross a passage narrower than the combat body."""
from chaos_test import (PlaytestManager, Match, TITAN, DAGGER, LIFE, ids, draft, aim, point, cast,
                        wait_for, configure, expect_health, place)


def run():
    manager = PlaytestManager()
    try:
        peers = [manager.launch(headless=True, build=False, seed=39)["instance_id"] for _ in range(2)]
        host, client = peers
        match = Match(manager.request, *peers)
        slash = ids["Consecrated Slash"]
        configure(match, {slash: {"baseDamage": 10, "baseAilmentChance": 0}})
        victim = draft(match, (TITAN, ids["Giant's Reach"], DAGGER, slash), (LIFE, DAGGER, LIFE, DAGGER))
        place(match, victim, 2280)
        aim(match, host, point(2280))
        cast(match, host, slash, point(2280))
        for peer in peers:
            outlines = wait_for(lambda: manager.request(peer, "arena")["outlines"])
            assert len(outlines) == 4 and all(abs(radius-385) < .1 for radius in outlines), outlines
        expect_health(match, victim, 115)
        manager.request(host, "arena", {"passage": point(2090, 998)})
        manager.request(host, "input", {"actions": ["MoveRight"], "frames": 110})
        for peer in peers:
            player = match.player(peer, 1)
            assert abs(player["size"] - 1.925) < .001 and player["position"]["x"] > 2140, player
        print("PASS 385px melee telegraphs on both peers, extended hit and Titan through 48px passage")
    finally:
        manager.stop()


if __name__ == "__main__":
    run()
