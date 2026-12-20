"""Measure UDP traffic of two remote players in a dedicated combat match."""
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack
from pathlib import Path
import json
import os
import secrets
import socket
import subprocess
import tempfile
import time

from loopback_relay import LoopbackRelay
from server import PlaytestManager
from smoke_test import FIREBALL, Match, wait_for


def main():
    manager = PlaytestManager()
    with ExitStack() as stack:
        root = Path(stack.enter_context(tempfile.TemporaryDirectory()))
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
        keys = {name: secrets.token_hex(32) for name in ("red", "blue")}
        policy = dict(bind="127.0.0.1", port=port, transportSlots=8, seats=2)
        (root / "server.json").write_text(json.dumps(policy))
        (root / "players.json").write_text(json.dumps(keys))
        stack.callback(manager.stop)
        peers = [manager.launch(headless=True, build=False)["instance_id"] for _ in keys]
        server = stack.enter_context(subprocess.Popen(
            [manager.engine(), "--path", str(manager.project), "--headless", "--audio-driver", "Dummy",
             "--", "--server"], env=dict(os.environ, CARDBASH_CONFIG_DIR=str(root), XDG_DATA_HOME=str(root / "data"))))
        stack.callback(server.terminate)
        command = manager.request
        relays = []
        for peer, name in zip(peers, keys):
            relay = stack.enter_context(LoopbackRelay(delay=0, drop_every=0))
            relays.append(relay)
            relay.forward_to(port)
            command(peer, "online", dict(port=relay.port, username=name, invite=f"{name}:{keys[name]}"))
        for team, peer in enumerate(peers):
            command(peer, "prepare_player", dict(team=team))
        wait_for(lambda: all(p["ready"] for p in command(peers[0], "state")["lobby_players"]))
        command(peers[0], "start_match", dict(cards_per_round=1))
        match = Match(command, *peers)
        for peer in peers:
            match.choose(peer, FIREBALL)
        wait_for(lambda: all(command(p, "state")["phase"] == "Combat" for p in peers))
        pool = stack.enter_context(ThreadPoolExecutor(2))

        def totals():
            return [sum(col) for col in zip(*[r.ip_bytes + r.packets + [r.input_packets] for r in relays])]

        def measure(label, action):
            before = totals()
            start = time.monotonic()
            action()
            elapsed = time.monotonic() - start
            rates = [(b-a)/elapsed/2 for a, b in zip(before, totals())]
            names = ["down B/s", "up B/s", "down pps", "up pps", "input pps"]
            print(label, "per player", dict(zip(names, [round(v, 1) for v in rates])), flush=True)
            return rates[-1]

        def move():
            for _ in range(4):
                for direction in ("MoveRight", "MoveLeft"):
                    list(pool.map(lambda p: command(p, "input", dict(actions=[direction], frames=30)), peers))

        time.sleep(2)
        idle = measure("idle", lambda: time.sleep(8))
        moving = measure("movement", move)
        time.sleep(1)
        stopped = measure("stopped", lambda: time.sleep(5))
        assert moving > 50 and max(idle, stopped) < 1, (idle, moving, stopped)
        for peer in peers:
            state = command(peer, "state")
            assert state["phase"] == "Combat" and all(p["velocity"] == {"x": 0, "y": 0} for p in state["players"])
        # A tap shorter than the idle heartbeat must wake prediction immediately.
        owner, observer = peers
        player_id = command(owner, "state")["peer_id"]
        origin = match.player(owner, player_id)["position"]["x"]
        aim = {"x": 1523.125, "y": 864.375}
        command(owner, "input", dict(aim=aim, aim_space="world", frames=3))
        wait_for(lambda: match.player(observer, player_id)["aim"] == aim)
        for action in ("MoveRight", "MoveLeft"):
            result = command(owner, "input", dict(actions=[action], frames=2))
            local = next(p for p in result["players"] if p["id"] == player_id)
            x = local["position"]["x"]
            if abs(x - origin) > 2:
                wait_for(lambda: abs(match.player(observer, player_id)["position"]["x"] - x) < 1)
                break
        else:
            raise AssertionError("Neither two-frame tap moved the local player")
        print("PASS idle suppression, active command rate, exact aim and short tap after idle")
        for peer in peers:
            assert "ERROR:" not in manager.logs(peer, 500)["text"]
            command(peer, "leave")


if __name__ == "__main__":
    main()
