"""Isolated controlled physics tests and real-time Laya matches."""
import argparse
import json
import math
import multiprocessing
import os
from pathlib import Path
import statistics
import subprocess
import sys
import time
import uuid

from server import PROJECT, PlaytestManager
from run_laya import prepare_match

now = time.monotonic
ROOT = PROJECT / ".godot/playtest"
RIGHT = ["MoveRight", "Ability1"]
WALL = [(1, []), (6, RIGHT), (60, RIGHT), (1, [])]


def save(path, data):
    path.write_text(json.dumps(data, indent=2, allow_nan=False) + "\n")


def check(ok, message):
    if not ok:
        raise AssertionError(message)


def compare(expected, actual, path="checkpoint"):
    if isinstance(expected, dict) and isinstance(actual, dict) and expected.keys() == actual.keys():
        for key in expected:
            compare(expected[key], actual[key], f"{path}.{key}")
    elif ".position." in path:
        # Live peer snapshots can straddle the two release frames (150 px/s at 60 Hz).
        check(abs(expected - actual) <= 5, f"divergence {path}: {expected} vs {actual}")
    elif isinstance(expected, float) or isinstance(actual, float):
        check(math.isclose(expected, actual, abs_tol=.1, rel_tol=0), f"divergence {path}: {expected} vs {actual}")
    else:
        check(expected == actual, f"divergence {path}: {expected} vs {actual}")


class Run:
    def __init__(self, directory, scenario, visual, result):
        self.manager = PlaytestManager()
        self.directory = directory
        self.config = scenario
        self.visual = visual
        self.result = result
        self.trace = (directory / "actions.jsonl").open("a", buffering=1)

    def launch(self, controlled):
        start = now()
        peer = self.manager.launch(headless=not self.visual, build=False, controlled=controlled,
                                   output_root=self.directory, seed=self.config["seed"])["instance_id"]
        hello = self.manager.request(peer, "ping")
        self.result.setdefault("startup_s", []).append(now() - start)
        self.result.update(build=hello["build"], hz=hello["hz"])
        if (hello["version"], hello["hz"], hello["features"]) != (1, 60, "wall-v1" if controlled else "live"):
            raise ValueError("Incompatible bridge or physics rate")
        if self.visual and controlled:
            print(f"Attach Rider to PID {hello['pid']} within 10 seconds", file=sys.stderr, flush=True)
            time.sleep(10)
        return peer

    def record(self, row, expected=None):
        self.trace.write(json.dumps(row, allow_nan=False) + "\n")
        if expected is not None:
            compare(expected["state"], row["state"], f"checkpoint at tick {self.result['tick']}")

    def fixture(self, rows=None, previous=None):
        cfg = self.config
        peer = self.launch(True)
        command = self.manager.request
        start = now()
        state = command(peer, "reset", dict(fixture=cfg["fixture"], limit=cfg["limit"], seed=cfg["seed"]))
        self.result["warmup_s"] = now() - start
        initial = state["observation"]
        save(self.directory / "initial.json", initial)
        if previous is not None:
            compare(previous, initial)
        check(initial["x"] == initial["movement"] == initial["presses"] == 0
              and initial["inventory"] == initial["stun"] == 0 and initial["players"] == 1, "dirty spawn")
        steps = cfg["steps"]
        if rows is not None:
            if not rows or len(rows) > len(steps):
                raise ValueError("Invalid trace length")
            steps = [(r["ticks"], r["actions"]) for r in rows]
        latencies = []
        size = 0
        for index, (ticks, actions) in enumerate(steps):
            def envelope():
                return dict(episode=state["episode"], seq=state["seq"] + 1, from_tick=state["tick"])

            if index == 2 and cfg["delay"]:
                time.sleep(.5)
                before = state
                state = command(peer, "observe", envelope())
                compare(before["observation"], state["observation"])
                check(before["tick"] == state["tick"], "advanced while paused")
            request = dict(**envelope(), ticks=ticks, actions=actions)
            start = now()
            state = command(peer, "step", request)
            latencies.append(now() - start)
            size += len(json.dumps(state, separators=(",", ":")))
            tick = self.result["tick"] = state["tick"]
            if state["episode"] != request["episode"] or state["seq"] != request["seq"]:
                raise ValueError("Mismatched reply")
            obs = state["observation"]
            self.record(dict(from_tick=request["from_tick"], ticks=ticks, actions=actions,
                             state={k: v for k, v in state.items() if k not in ("seq", "episode")}),
                        rows[index] if rows else None)
            early = cfg["fixture"] == "early"
            count = 3 if early else ticks
            check(state["executed"] == count and tick == request["from_tick"] + count == obs["movement"],
                  "incorrect gameplay tick count")
            check(state["terminated"] == early and state["truncated"] == (tick == cfg["limit"]),
                  "incorrect outcome")
            if early:
                check(state["events"] == ["finish"], "missing finish")
            elif index == 0:
                check(obs["x"] == 0, "idle drift")
            elif index == 1:
                check(14.9 < obs["x"] < 15.1 and obs["presses"] == 1, f"movement or press: {obs}")
            elif index == 2:
                check(tick == 67 and obs["contacts"] and abs(obs["x"] - 87) < .1 and
                      obs["axis"] == obs["presses"] == 1, f"wall contact: {obs}")
            elif index == 3:
                check(obs["axis"] == 0 and abs(obs["x"] - 87) < .1, "release")
                check(cfg["name"] != "negative", "intentional wall assertion")
        check(state["terminated"] or state["truncated"], "incomplete trace")
        self.result.update(step_s=sum(latencies), speed=tick / 60 / sum(latencies),
                           median_ms=statistics.median(latencies)*1000, reply_bytes=size/len(steps))


def scenario(name, seed, seconds):
    if name == "original":
        return dict(name=name, seed=seed, seconds=seconds, frames=12, agent="local",
                    model=os.getenv("CARDBASH_LAYA_MODEL", "convaiinnovations/laya"),
                    device=os.getenv("CARDBASH_LAYA_DEVICE", "auto"), fixture="two peers, one card",
                    objective="both peers pick and enter combat")
    steps = [(6, [])] if name == "early" else WALL.copy()
    if name == "benchmark":
        steps += [(60, ["MoveLeft" if i % 2 == 0 else "MoveRight"]) for i in range(50)]
    return dict(name=name, fixture="early" if name == "early" else "wall", seed=seed,
                agent="script", steps=steps, delay=name == "smoke", limit=sum(n for n, _ in steps),
                objective="finish at tick 3" if name == "early" else "progress, collision and release")


def prepare(directory):
    engine = PlaytestManager().engine()
    with (directory / "build.log").open("w") as log:
        def execute(args, env=None):
            subprocess.run(args, cwd=PROJECT, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=180, check=True)
        execute(["dotnet", "build", "CardBase.csproj"])
        if not (PROJECT / ".godot/imported").is_dir():
            env = dict(os.environ, XDG_DATA_HOME=str(directory / "data"),
                       XDG_CONFIG_HOME=str(directory / "config"), XDG_CACHE_HOME=str(directory / "cache"))
            execute([engine, "--headless", "--path", str(PROJECT), "--import"], env)
    return engine


def worker(pipe):
    from laya_policy import LayaPolicy, question
    try:
        policy = LayaPolicy()
        policy.choose({"health": 10, "enemy_health": 100}, {
            "movement": question("Choose a combat movement.", {"approach": "Move closer", "retreat": "Move away"})})
        pipe.send(True)
        while True:
            state, frames = pipe.recv()
            start = now()
            decision = policy.decide(state, frames)
            pipe.send((decision, (now() - start) * 1000))
    except Exception as error:
        pipe.send(f"Laya {type(error).__name__}. Check model installation and device.")


def receive(pipe, timeout):
    if not pipe.poll(timeout):
        raise TimeoutError("Laya deadline")
    response = pipe.recv()
    if isinstance(response, str):
        raise RuntimeError(response)
    return response


def checkpoint(state):
    return dict(phase=state["phase"], hand=sorted(c["guid"] for c in state["hand"]),
                players={str(p["team"]): dict(health=p["health"], position=p["position"],
                                             abilities=sorted(a["guid"] for a in p["abilities"]))
                         for p in state["players"]})


def original(run, rows):
    cfg = run.config
    process = None
    try:
        if rows is None:
            context = multiprocessing.get_context("spawn")
            pipe, child = context.Pipe()
            process = context.Process(target=worker, args=(child,), daemon=True)
            process.start()
            child.close()
            receive(pipe, 120)
        peers = [run.launch(False) for _ in range(2)]
        prepare_match(run.manager, *peers)
        start = now()
        index = 0
        last = {}
        picks, combat, latency = set(), set(), []
        while (index < len(rows) if rows else now() - start < cfg["seconds"]):
            side = index % 2
            peer = peers[side]
            state = run.manager.request(peer, "state")
            check(state["stage"] == "game", "left match")
            expected = rows[index] if rows else None
            if expected:
                decision, ms = expected["decision"], expected["ms"]
                if decision["command"] not in ("wait", "choose_card", "input") or not 0 <= ms <= 30000:
                    raise ValueError("Invalid live action")
                time.sleep(ms / 1000)
            else:
                pipe.send((state, cfg["frames"]))
                decision, ms = receive(pipe, 30)
            cmd = decision["command"]
            if decision["answers"]:
                latency.append(ms)
            run.result["tick"] = state["physics_frame"]
            after = run.manager.request(peer, cmd, decision["arguments"])
            run.result["tick"] = after["physics_frame"]
            current = checkpoint(after)
            prior = last.get(side, checkpoint(state))
            events = []
            if current["phase"] != prior["phase"]:
                events.append(dict(phase=current["phase"]))
            for team, player in current["players"].items():
                if prior["players"].get(team, {}).get("health") != player["health"]:
                    events.append(dict(team=team, health=player["health"]))
            last[side] = current
            run.record(dict(side=side, decision=decision, ms=ms, from_tick=state["physics_frame"],
                            tick=after["physics_frame"], events=events, state=current), expected)
            if cmd == "choose_card":
                picks.add(side)
            if cmd == "input" and after["phase"] == "Combat":
                combat.add(side)
            index += 1
        run.result.update(decisions=index, inference_count=len(latency),
                          inference_ms=statistics.median(latency) if latency else None)
        check(len(picks) == len(combat) == 2, "both peers must draft and act in combat")
    finally:
        if process and process.pid:
            process.terminate()
            process.join(3)
            if process.is_alive():
                process.kill()
                process.join(3)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("op", choices=["doctor", "suite", "run", "replay"])
    parser.add_argument("target", nargs="?")
    parser.add_argument("--agent", choices=["local"])
    parser.add_argument("--seed", type=int, default=42)
    parser.add_argument("--seconds", type=int, default=120)
    parser.add_argument("--visual", action="store_true")
    args = parser.parse_args()
    directory = ROOT / uuid.uuid4().hex[:12]
    directory.mkdir(mode=0o700, parents=True)
    result = dict(status="error", tick=0, seed=args.seed)
    run = None
    started = now()
    try:
        rows = previous = None
        name = args.target
        if args.op == "replay":
            source = Path(name).resolve()
            cfg = json.loads((source / "scenario.json").read_text())
            name = cfg["name"]
            rows = [json.loads(line) for line in (source / "actions.jsonl").read_text().splitlines()]
            if not rows or not (source / "result.json").is_file():
                raise ValueError("Missing trace or result")
            original_result = json.loads((source / "result.json").read_text())
            if not isinstance(original_result, dict) or "code" not in original_result:
                raise ValueError("Invalid source result")
            if name != "original":
                previous = json.loads((source / "initial.json").read_text())
        else:
            cfg = scenario(name, args.seed, args.seconds)
        allowed = {"doctor": [None], "suite": ["smoke"], "run": ["early", "negative", "benchmark", "original"],
                   "replay": ["smoke", "early", "negative", "benchmark", "original"]}
        if name not in allowed[args.op] or args.agent and (name != "original" or rows is not None):
            raise ValueError("Invalid scenario or agent")
        if type(cfg["seed"]) != int or not 0 <= cfg["seed"] < 2**31:
            raise ValueError("Invalid seed")
        if name == "original" and (type(cfg["seconds"]) != int or not 1 <= cfg["seconds"] <= 3600 or cfg["frames"] != 12):
            raise ValueError("Invalid duration or interval")
        if name == "original" and rows and original_result.get("decisions", len(rows)) != len(rows):
            raise ValueError("Incomplete decision trace")
        if name != "original" and rows and cfg != json.loads(json.dumps(scenario(name, cfg["seed"], 0))):
            raise ValueError("Unexpected scenario")
        result["seed"] = cfg["seed"]
        save(directory / "scenario.json", cfg)
        engine = prepare(directory)
        result["prepare_s"] = now() - started
        def output(*cmd):
            return subprocess.check_output(cmd, cwd=PROJECT, text=True, timeout=10).strip()
        result.update(engine=output(engine, "--version"), revision=output("git", "rev-parse", "HEAD"),
                      dirty=bool(output("git", "status", "--porcelain")), python=sys.version.split()[0])
        if name:
            run = Run(directory, cfg, args.visual, result)
            if name == "original":
                original(run, rows)
            else:
                run.fixture(rows, previous)
            for instance in run.manager.instances.values():
                if instance.process.poll() is not None:
                    raise ChildProcessError("Godot exited")
                if "ERROR:" in (instance.directory / "output.log").read_text():
                    raise RuntimeError("Godot errors in output.log")
                if name != "original":
                    run.manager.request(instance.id, "shutdown", timeout=2)
                    if instance.process.wait(timeout=3):
                        raise ChildProcessError("Shutdown failed")
        result.update(status="pass", code=0)
        if rows:
            result["replay"] = "matched"
    except Exception as error:
        code = 1 if isinstance(error, AssertionError) else 2
        if isinstance(error, (TimeoutError, subprocess.TimeoutExpired)) or "Timed out" in str(error):
            code = 3
        if isinstance(error, ChildProcessError) or run and any(i.process.poll() is not None for i in run.manager.instances.values()):
            code = 4
        result.update(status="failed", code=code, reason=str(error)[:500])
        if args.op == "replay" and code == 1:
            result["replay"] = "diverged" if "divergence" in str(error) else "assertion failed"
            if original_result.get("reason") == str(error) and original_result.get("tick") == result["tick"]:
                result["replay"] = "reproduced failure"
    finally:
        if run:
            run.manager.stop()
            run.trace.close()
        result["elapsed_s"] = now() - started
        save(directory / "result.json", result)
        hint = f"python3 tools/playtest/runner.py replay {directory}" if run and (directory / "actions.jsonl").stat().st_size else ""
        print(json.dumps(result), directory, hint)
    return result["code"]


if __name__ == "__main__":
    sys.exit(main())
