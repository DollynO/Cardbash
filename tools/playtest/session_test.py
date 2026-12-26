"""Start the real dedicated entry point, then reuse the same clients across online and LAN sessions."""
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack
from pathlib import Path
import argparse
import errno
import json
import os
import secrets
import socket
import subprocess
import tempfile

from server import PlaytestManager
from smoke_test import FIREBALL, Match, wait_for


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--server-binary", type=Path, help="Test a Linux export in place of the editor server")
    options = parser.parse_args()
    manager = PlaytestManager()
    with ExitStack() as cleanup:
        cleanup.callback(manager.stop)
        directory = Path(cleanup.enter_context(tempfile.TemporaryDirectory()))
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as reserve:
            reserve.bind(("127.0.0.1", 0))
            port = reserve.getsockname()[1]
        config = {"bind": "127.0.0.1", "port": port, "transportSlots": 8, "seats": 2}
        (directory / "server.json").write_text(json.dumps(config))
        env = dict(os.environ, CARDBASH_CONFIG_DIR=str(directory), XDG_DATA_HOME=str(directory / "data"))
        engine = [str(options.server_binary.resolve())] if options.server_binary else [manager.engine(), "--path", str(manager.project)]
        args = [*engine, "--headless", "--audio-driver", "Dummy",
                "--log-file", str(directory / "engine.log"), "--", "--server"]

        def startup_failure():
            result = subprocess.run(args, env=env, capture_output=True, timeout=10)
            assert result.returncode == 1, result.returncode

        startup_failure()
        keys = {id: secrets.token_hex(32) for id in ("first", "second", "third")}
        (directory / "players.json").write_text(json.dumps(keys))
        output = cleanup.enter_context((directory / "server.log").open("w"))
        server = subprocess.Popen(args, env=env, stdout=output, stderr=subprocess.STDOUT)
        def stop_server():
            server.terminate()
            server.wait(timeout=10)
        cleanup.callback(stop_server)
        def listening():
            if server.poll() is not None:
                raise RuntimeError((directory / "server.log").read_text())
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as probe:
                try:
                    probe.bind(("127.0.0.1", port))
                except OSError as error:
                    if error.errno == errno.EADDRINUSE:
                        return True
                    raise
            return False
        wait_for(listening)
        startup_failure()
        clients = [manager.launch(headless=True, build=False)["instance_id"] for _ in range(2)]
        command = manager.request
        def join(i):
            id = list(keys)[i]
            return command(clients[i], "online", {"port": port, "invite": f"{id}:{keys[id]}", "username": id})
        def state(i):
            return command(clients[i], "state")

        first = join(0)["peer_id"]
        def refused(client, mode, arguments):
            try:
                command(client, mode, arguments)
            except RuntimeError as error:
                assert "Connection refused" in str(error), str(error)
            else:
                raise AssertionError("Unexpected admission")

        refused(clients[1], "online", {"port": port, "invite": f"first:{keys['first']}"})
        refused(clients[1], "online", {"port": port, "invite": f"second:{secrets.token_hex(32)}"})
        assert state(0)["owner"] == first and len(state(0)["lobby_players"]) == 1
        command(clients[0], "request_settings", {"points": 44})
        wait_for(lambda: state(0)["settings"]["PointsToWin"] == 44)
        command(clients[1], "hold_auth_ack")
        refused(clients[1], "online", {"port": port, "invite": f"second:{keys['second']}"})
        second = join(1)["peer_id"]
        assert state(1)["settings"]["PointsToWin"] == 44
        command(clients[1], "request_settings", {"points": 99, "start": True})
        wait_for(lambda: "owner" in state(1)["notice"])
        command(clients[0], "request_settings", {"points": -1})
        wait_for(lambda: "range" in state(0)["notice"])
        assert state(0)["session_phase"] == "Lobby" and state(0)["settings"]["PointsToWin"] == 44
        wait_for(lambda: len(state(0)["lobby_players"]) == 2)
        assert state(1)["owner"] == first
        clients.append(manager.launch(headless=True, build=False)["instance_id"])
        from chaos_test import DAGGER, GLASS, LIFE
        # Two previous picks are exhausted during the four-pick escalating draft.
        for match in range(2):
            for client in clients[:2]:
                command(client, "prepare_player", {"team": 0, "cards": {GLASS: 3, LIFE: 3, DAGGER: 2}} if match else {"team": 0})
            wait_for(lambda: all(p["ready"] for p in state(0)["lobby_players"]))
            command(clients[0], "start_match", {"cards_per_round": 1, "points_to_win": 1, "escalating_draft": bool(match)})
            if match == 0:
                command(clients[0], "request_settings", {"points": 100, "start": True})
                refused(clients[2], "online", {"port": port, "invite": f"third:{keys['third']}"})
                assert state(0)["generation"] == 1
            for pick in ((GLASS, LIFE, DAGGER, GLASS) if match else (FIREBALL,)):
                for i, client in enumerate(clients[:2]):
                    assert set(p["id"] for p in state(i)["players"]) == {first, second}
                    wait_for(lambda: state(i)["card_selection_visible"])
                    assert state(i)["settings"]["EscalatingDraft"] == bool(match)
                    command(client, "choose_card", {"guid": pick})
            try:
                wait_for(lambda: all(state(i)["phase"] == "Results" for i in range(2)))
            except AssertionError as error:
                print("Server exit code", server.poll())
                print((directory / "server.log").read_text()[-4000:])
                for i in range(2):
                    current = state(i)
                    print({name: current[name] for name in ("generation", "stage", "phase", "settings", "lobby_players")})
                raise AssertionError(f"Match {match + 1} did not reach Results on both clients") from error
            for i in range(2):
                wait_for(lambda: state(i)["stage"] == "lobby")
                assert state(i)["generation"] == match + 1
        # Opposing teams keep the game in combat for an input replication check.
        for i, client in enumerate(clients[:2]):
            command(client, "prepare_player", {"team": i, "saved_deck_guid": "starter"})
        wait_for(lambda: all(p["ready"] for p in state(0)["lobby_players"]))
        command(clients[0], "start_match", {"cards_per_round": 1, "points_to_win": 1, "escalating_draft": False})
        combat = Match(command, *clients[:2])
        for client in clients[:2]:
            combat.choose(client, wait_for(lambda: combat.hand(client))[0])
        wait_for(lambda: all(state(i)["phase"] == "Combat" for i in range(2)))
        origin = combat.player(clients[0], second)["position"]
        for direction in ("MoveRight", "MoveLeft", "MoveDown", "MoveUp"):
            command(clients[1], "input", {"actions": [direction], "frames": 20})
            observed = combat.player(clients[0], second)["position"]
            if any(abs(observed[axis] - origin[axis]) > 5 for axis in ("x", "y")):
                break
        else:
            raise AssertionError("Server did not replicate movement to the other client")
        command(clients[0], "leave")
        wait_for(lambda: state(1)["owner"] == second)
        wait_for(lambda: state(1)["stage"] == "lobby")
        rejoined = join(0)
        assert rejoined["peer_id"] != first and rejoined["owner"] == second
        command(clients[0], "leave")
        wait_for(lambda: len(state(1)["lobby_players"]) == 1)
        # A separate listen server can bind while the dedicated server remains online.
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as reserve:
            reserve.bind(("127.0.0.1", 0))
            local_port = reserve.getsockname()[1]
        host = command(clients[0], "host", {"port": local_port})
        assert host["peer_id"] == host["owner"] == 1
        assert state(1)["owner"] == second and len(state(1)["lobby_players"]) == 1
        command(clients[1], "leave")
        try:
            command(clients[1], "host", {"port": local_port})
        except RuntimeError:
            assert state(1)["stage"] == "menu"
        else:
            raise AssertionError("Second local bind succeeded")
        previous = manager.local_invites[local_port]
        refused(clients[2], "join", {"port": port, "invite": previous})
        command(clients[0], "leave")
        assert local_port not in manager.local_invites
        command(clients[0], "host", {"port": local_port})
        assert previous != manager.local_invites[local_port]
        refused(clients[1], "join", {"port": local_port, "invite": previous})
        command(clients[1], "join", {"port": local_port})
        command(clients[0], "leave")
        wait_for(lambda: state(1)["stage"] == "menu")
        command(clients[1], "host", {"port": local_port})
        switched = command(clients[0], "join", {"port": local_port})
        assert switched["owner"] == 1 and switched["peer_id"] != 1
        command(clients[0], "leave")
        command(clients[1], "leave")
        assert join(0)["settings"]["PointsToWin"] == 100
        command(clients[0], "leave")
        fresh = join(1)
        assert fresh["owner"] == fresh["peer_id"] and len(fresh["lobby_players"]) == 1
        # The final departure must release the world in both loading and play.
        for hold in (True, False):
            command(clients[1], "prepare_player", {"team": 0})
            if hold:
                command(clients[1], "hold_load_ack")
            command(clients[1], "request_settings", {"points": 33, "start": True})
            wait_for(lambda: state(1)["phase"] == ("Loading" if hold else "Draft") and state(1)["stage"] == "game")
            command(clients[1], "leave")
            fresh = join(1)
            assert fresh["settings"]["PointsToWin"] == 100 and not fresh["lobby_players"][0]["ready"]
        command(clients[1], "leave")
        with ThreadPoolExecutor(max_workers=3) as pool:
            contenders = [pool.submit(join, i) for i in range(3)]
            admitted = []
            for i, future in enumerate(contenders):
                try:
                    future.result()
                    admitted.append(i)
                except RuntimeError as error:
                    assert "Connection refused" in str(error), str(error)
        assert len(admitted) == 2
        for i in admitted:
            wait_for(lambda: len(state(i)["lobby_players"]) == 2)
        assert len({state(i)["owner"] for i in admitted}) == 1
        for i in admitted:
            command(clients[i], "leave")
        log_path = directory / "server.log"
        before_stop = log_path.read_text()
        stop_server()
        assert server.returncode == 0, server.returncode
        after_stop = log_path.read_text()
        shutdown = [line for line in after_stop[len(before_stop):].splitlines() if "ERROR:" in line]
        assert not shutdown, shutdown
        (directory / "players.json").write_text(json.dumps({"second": keys["second"]}))
        server = subprocess.Popen(args, env=env, stdout=output, stderr=subprocess.STDOUT)
        wait_for(listening)
        refused(clients[0], "online", {"port": port, "invite": f"first:{keys['first']}"})
        fresh = join(1)
        assert fresh["owner"] == fresh["peer_id"]
        assert server.poll() is None
        logs = [before_stop + log_path.read_text()[len(after_stop):], *(manager.logs(c, 1000)["text"] for c in clients)]
        for log in logs:
            assert all(key not in log for key in keys.values())
            unexpected = [line for line in log.splitlines() if "ERROR:" in line and "ENet host" not in line
                          and "enet_host" not in line and "couldn't be created" not in line]
            assert not unexpected, unexpected
        print("PASS dedicated startup, admission, two matches, combat movement, owner transfer, LAN switching and idle reset")


if __name__ == "__main__":
    main()
