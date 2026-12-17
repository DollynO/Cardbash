"""Verify clean host shutdown, loss of a host process, and stalled match loading."""
from contextlib import ExitStack
from server import PlaytestManager
from smoke_test import FIREBALL, prepare_peers, wait_for


def main():
    manager = PlaytestManager()
    with ExitStack() as cleanup:
        cleanup.callback(manager.stop)
        host = manager.launch(headless=False)["instance_id"]
        guest = manager.launch(headless=True)["instance_id"]
        command = manager.request

        def state(peer):
            return command(peer, "state")

        def stage(peer, name, timeout=10):
            return wait_for(lambda: state(peer)["stage"] == name, timeout=timeout)

        def prepare(relay=None):
            prepare_peers(command, [host, guest], [{"team": 0}, {"team": 1}], [relay])

        peers = [host, guest]
        prepare_peers(command, peers, [{"team": 0}, {"team": 0}], [None])
        command(guest, "request_settings", {"points": 77, "start": True})
        wait_for(lambda: "owner" in state(guest)["notice"])
        assert state(host)["settings"]["PointsToWin"] == 100
        for generation in (1, 2):
            if generation == 2:
                for peer in peers:
                    command(peer, "prepare_player", {"team": 0})
                wait_for(lambda: all(p["ready"] for p in state(host)["lobby_players"]))
            command(host, "start_match", {"points_to_win": 1, "cards_per_round": 1})
            for peer in peers:
                wait_for(lambda: state(peer)["card_selection_visible"])
                game = state(peer)
                assert game["generation"] == generation and len(game["players"]) == 2
                assert sum(p["id"] == 1 for p in game["players"]) == 1
                hud = command(peer, "hud")
                assert hud["cameras"] == hud["hud_count"] == 1 and hud["target"] == game["peer_id"]
                command(peer, "choose_card", {"guid": FIREBALL})
            wait_for(lambda: all(state(p)["phase"] == "Results" for p in peers))
            for peer in peers:
                stage(peer, "lobby")
                assert state(peer)["owner"] == 1
        command(guest, "leave")
        wait_for(lambda: len(state(host)["lobby_players"]) == 1)
        assert state(host)["owner"] == 1
        command(host, "leave")

        for end_during_loading in (False, True):
            prepare()
            command(guest, "hold_load_ack")
            command(host, "request_settings", {"points": 100, "start": True})
            stage(host, "game")
            assert state(host)["phase"] == "Loading" and not state(host)["players"]
            if not end_during_loading:
                stage(host, "lobby", timeout=20)
                stage(guest, "lobby")
                assert len(state(host)["lobby_players"]) == 2
            command(host, "leave")
            stage(guest, "menu", timeout=45)

        prepare()
        command(host, "start_match")
        stage(guest, "game")
        command(host, "leave")
        stage(guest, "menu")

        prepare()
        manager.stop(host)
        stage(guest, "menu", timeout=60)
        assert state(guest)["notice"]
        print("PASS two LAN matches, camera and HUD counts, loading timeout, clean host exit and abrupt host loss")


if __name__ == "__main__":
    main()
