"""Shared isolated Linux Godot processes and authenticated local transport."""
from __future__ import annotations

from dataclasses import dataclass
import json
import os
from pathlib import Path
import secrets
import shutil
import socket
import subprocess
import sys
import time
import uuid

PROJECT = Path(__file__).resolve().parents[2]
COMMANDS = ("ping", "state", "combat_metrics", "catalog", "tree", "events", "wait", "host", "join", "online", "request_settings", "hold_load_ack", "hold_auth_ack",
            "prepare_player", "start_match", "choose_card", "input", "click",
            "place_player", "fail_next_pick", "hud", "arena", "swap_ability", "eliminate_players",
            "change_item", "equip_build", "draft_rates", "redisplay_rewards", "choose_reward", "screenshot", "leave")


@dataclass
class Instance:
    id: str
    process: subprocess.Popen
    port: int
    token: str
    directory: Path
    headless: bool
    hosting_port: int | None = None

    def info(self):
        return {"instance_id": self.id, "pid": self.process.pid, "port": self.port,
                "running": self.process.poll() is None, "exit_code": self.process.poll(),
                "headless": self.headless, "directory": str(self.directory),
                "log": str(self.directory / "output.log")}


class LocalPeers:
    def __init__(self, project=PROJECT, godot=None, *, six_peer=False):
        self.limit = 6 if six_peer else 4
        self.project = Path(project).resolve()
        self.godot = godot or os.environ.get("GODOT_BIN")
        self.instances: dict[str, Instance] = {}
        self.local_invites = {}

    def engine(self):
        if self.godot:
            candidate = shutil.which(self.godot) or self.godot
        else:
            candidate = next((shutil.which(n) for n in ("godot-mono", "godot4-mono", "godot", "godot4")
                              if shutil.which(n)), None)
            if candidate is None:
                candidate = next((str(p) for p in sorted((Path.home() / "Godot").glob("**/Godot_v4.7*mono*"))
                                  if p.is_file() and os.access(p, os.X_OK)), None)
        if not candidate:
            raise ValueError("Godot 4.7 .NET was not found. Set GODOT_BIN to its executable path.")
        version = subprocess.run([candidate, "--version"], capture_output=True, text=True, timeout=10, check=True).stdout.strip()
        if not version.startswith("4.7.") or ".mono." not in version:
            raise ValueError(f"This bridge requires Godot 4.7 .NET; found {version}.")
        self.godot = candidate
        return candidate

    def launch(self, headless=False, build=True, *, controlled=False, seed=None, output_root=None):
        if not isinstance(headless, bool) or not isinstance(build, bool):
            raise ValueError("headless and build must be booleans.")
        if not sys.platform.startswith("linux"):
            raise ValueError("Save-directory isolation currently supports Linux only.")
        running = [i for i in self.instances.values() if i.process.poll() is None]
        if len(running) >= self.limit:
            raise ValueError(f"Instance limit reached ({self.limit}).")
        engine = self.engine()
        if build and not running:
            result = subprocess.run(["dotnet", "build", "CardBase.csproj", "--configuration", "Debug", "--verbosity", "minimal"],
                                    cwd=self.project, capture_output=True, text=True, timeout=90)
            if result.returncode:
                raise RuntimeError("Build failed:\n" + (result.stdout + result.stderr)[-16000:])
        elif not (self.project / ".godot/mono/temp/bin/Debug/CardBase.dll").is_file():
            raise ValueError("Build the Debug project before launching with build=false.")
        identifier = uuid.uuid4().hex[:12]
        directory = (output_root or self.project / ".godot" / "playtest") / identifier
        directory.mkdir(parents=True, mode=0o700)
        with socket.socket() as reservation:
            reservation.bind(("127.0.0.1", 0))
            port = reservation.getsockname()[1]
        token = secrets.token_hex(32)
        env = os.environ.copy()
        if seed is not None:
            env["CARDBASH_EPISODE_SEED"] = str(seed)
        env.update(CARDBASH_PLAYTEST_TOKEN=token, CARDBASH_PLAYTEST_ARTIFACTS=str(directory / "screenshots"),
                   XDG_DATA_HOME=str(directory / "data"), XDG_CONFIG_HOME=str(directory / "config"),
                   XDG_CACHE_HOME=str(directory / "cache"))
        args = [engine, "--path", str(self.project), "--audio-driver", "Dummy", "--max-fps", "60",
                "--log-file", str(directory / "engine.log")]
        if headless:
            args += ["--headless"]
        else:
            args += ["--resolution", "960x540", "--position", f"{80 + len(running) * 100},{80 + len(running) * 80}"]
        if controlled:
            args += ["--fixed-fps", "60"]
        args += ["--", f"--playtest-port={port}"]
        if controlled:
            args.append("--controlled")
        with (directory / "output.log").open("w") as output:
            process = subprocess.Popen(args, cwd=self.project, env=env, stdout=output, stderr=subprocess.STDOUT)
        instance = Instance(identifier, process, port, token, directory, headless)
        self.instances[identifier] = instance
        deadline = time.monotonic() + 40
        while time.monotonic() < deadline and process.poll() is None:
            try:
                self.request(identifier, "ping", timeout=0.5)
                return instance.info()
            except (OSError, ValueError, RuntimeError):
                time.sleep(0.1)
        exited = process.poll() is not None
        self.stop(identifier)
        raise (ChildProcessError if exited else TimeoutError)("Bridge did not become ready. Confirm a Debug build and the SceneManager attachment.\n"
                           + self.logs(identifier)["text"])

    def get(self, identifier):
        if identifier not in self.instances:
            raise ValueError("Unknown instance ID. Use playtest_instances.")
        return self.instances[identifier]

    def request(self, identifier, command, arguments=None, timeout=15):
        instance = self.get(identifier)
        if instance.process.poll() is not None:
            raise ValueError(f"Instance exited ({instance.process.returncode}); inspect playtest_logs.")
        if command not in COMMANDS and command not in ("reset", "step", "observe", "shutdown", "bot", "progress"):
            raise ValueError(f"Unknown command: {command}")
        if arguments is not None and not isinstance(arguments, dict):
            raise ValueError("arguments must be an object.")
        arguments = dict(arguments or {})
        port = arguments.get("port", 18080)
        if command == "join":
            arguments.setdefault("invite", self.local_invites.get(arguments.pop("host_port", port), ""))
        message = json.dumps({"token": instance.token, "command": command, "arguments": arguments or {}}, allow_nan=False)
        encoded = (message + "\n").encode()
        if len(encoded) > 65536:
            raise ValueError("Command exceeds 64 KiB.")
        with socket.create_connection(("127.0.0.1", instance.port), timeout=timeout) as peer:
            peer.sendall(encoded)
            with peer.makefile("rb") as stream:
                reply = stream.readline(2 * 1024 * 1024)
        if not reply.endswith(b"\n"):
            raise RuntimeError("Bridge response was incomplete or too large.")
        response = json.loads(reply)
        if not response.get("ok"):
            raise RuntimeError(response.get("error", "Playtest command failed."))
        result = response["result"]
        if command == "host":
            instance.hosting_port = port
            self.local_invites[port] = result["invite"]
            return result["state"]
        if command == "leave":
            self._forget_invite(instance)
        return result

    def _forget_invite(self, instance):
        if instance.hosting_port is not None:
            self.local_invites.pop(instance.hosting_port, None)
            instance.hosting_port = None

    def logs(self, instance_id, lines=100):
        if type(lines) is not int or not 1 <= lines <= 1000:
            raise ValueError("lines must be between 1 and 1000.")
        path = self.get(instance_id).directory / "output.log"
        with path.open("rb") as stream:
            stream.seek(max(0, path.stat().st_size - 256 * 1024))
            text = stream.read().decode("utf-8", errors="replace")
        text = text.replace(self.get(instance_id).token, "[redacted]")
        return {"path": str(path), "text": "\n".join(text.splitlines()[-lines:])}

    def stop(self, instance_id=None):
        instances = [self.get(instance_id)] if instance_id else list(self.instances.values())
        for instance in instances:
            self._forget_invite(instance)
            if instance.process.poll() is None:
                instance.process.terminate()
                try:
                    instance.process.wait(timeout=3)
                except subprocess.TimeoutExpired:
                    instance.process.kill()
                    instance.process.wait(timeout=3)
        return {"stopped": [i.id for i in instances]}
