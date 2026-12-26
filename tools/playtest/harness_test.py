"""Integration and fault checks for runner.py. Requires local loopback."""
import json
import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
from unittest.mock import patch

from server import PROJECT, PlaytestManager
from runner import check


def cli(*args, code=0):
    proc = subprocess.run([sys.executable, "tools/playtest/runner.py", *args], cwd=PROJECT,
                          timeout=200, capture_output=True, text=True)
    check(proc.returncode == code, proc.stdout + proc.stderr[-500:])
    result, rest = json.JSONDecoder().raw_decode(proc.stdout.strip())
    directory = Path(proc.stdout.strip()[rest:].split(" python3 tools")[0].strip())
    check(result["code"] == code and (directory / "result.json").exists(), "no result")
    print(args, directory.name, code, result.get("reason", "pass"), flush=True)
    return directory


def failed_start():
    manager = PlaytestManager()
    with tempfile.TemporaryDirectory() as home, patch.object(manager, "engine", return_value="/bin/false"):
        try:
            manager.launch(True, False, output_root=Path(home))
        except ChildProcessError:
            child, = manager.instances.values()
            check(child.process.poll() is not None, "failed launch left a child running")
            check(child.token not in manager.logs(child.id)["text"], "bridge token in logs")
        else:
            raise AssertionError("failed launch accepted")
        finally:
            manager.stop()


def faults():
    failed_start()
    manager = PlaytestManager()
    with tempfile.TemporaryDirectory() as home:
        env = dict(os.environ, XDG_DATA_HOME=home, XDG_CONFIG_HOME=home, XDG_CACHE_HOME=home)
        normal = subprocess.run([manager.engine(), "--headless", "--path", str(PROJECT), "--quit-after", "30"],
                                env=env, capture_output=True, text=True, timeout=15, check=True)
        check("PLAYTEST_READY" not in normal.stdout and "ERROR:" not in normal.stderr, "normal launch")
    try:
        peer = manager.launch(True, False, controlled=True)["instance_id"]
        child = manager.get(peer).process
        state = manager.request(peer, "reset", dict(seed=42, fixture="wall", limit=20))
        step = dict(episode=state["episode"], from_tick=0, seq=1, actions=[], ticks=1)
        manager.request(peer, "step", step)
        try:
            manager.request(peer, "step", step)
            raise AssertionError("duplicate accepted")
        except RuntimeError as error:
            check("Stale" in str(error), "unexpected rejection")
        observed = manager.request(peer, "observe", dict(episode=state["episode"], from_tick=1, seq=2))
        check(observed["observation"]["movement"] == 1, "duplicate advanced movement")
        child.send_signal(signal.SIGSTOP)
        try:
            manager.request(peer, "ping", timeout=.25)
            raise AssertionError("stall missed")
        except TimeoutError:
            pass
    finally:
        manager.stop()
    check(child.poll() is not None, "orphan")
    try:
        manager.request(peer, "ping")
        raise AssertionError("disconnect missed")
    except ValueError as error:
        check("exited" in str(error), "disconnect classification")


if __name__ == "__main__":
    a = cli("suite", "smoke")
    cli("run", "early", "--seed", "7")
    again = cli("suite", "smoke")
    for file in ("initial.json", "actions.jsonl"):
        check((a / file).read_bytes() == (again / file).read_bytes(), "A/B/A mismatch")
    cli("replay", a)
    negative = cli("run", "negative", code=1)
    replay = cli("replay", negative, code=1)
    check(json.loads((replay / "result.json").read_text())["reason"] == "intentional wall assertion",
          "did not reproduce")
    faults()
    print("PASS normal headless launch, duplicate, stall, disconnect, cleanup")
