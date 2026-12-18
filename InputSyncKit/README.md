# Input synchronization

Use Godot 4.7 .NET and build CardBase.csproj at the repository root. The project keeps its main scene, input map and 60 Hz physics clock.

## Try two instances

Open `res://InputSyncKit/Game.tscn`. Under Debug → Customize Run Instances, enable two instances and run the current scene with F6. Alternatively, run this command in two terminals from the project root with GODOT_BIN set to the Godot .NET executable.

```sh
"$GODOT_BIN" --path . --resolution 960x540 res://InputSyncKit/Game.tscn
```

Choose a profile in each window. Click Host in one and Join in the other with 127.0.0.1. Wait for Connected and two peers. Move with WASD or arrows and hold Shift to sprint. The green player responds locally. Blue peers interpolate and snap on large jumps. The amber ring marks the last raw host position. Click Move guests on the host while the guest is idle. Its correction counter should increase, even when the host resolves no new command. Leave before changing transport.

The demo shows the whole arena in one fixed viewport. Replace Game's Player View with a Node2D scene centered on its origin. Keep input, cameras and transform replication off the view. The service samples one local controller and waits for a guest's initial state. The demo accepts 16 players including its listen host. It binds all interfaces and has no authentication. Use a trusted test network. WebSocket uses unencrypted ws://.

## Settings and game integration

Select InputService in the demo or NetworkManager in `res://Scenes/Main.tscn` for Cardbash. Configure before connecting.

| Inspector setting | Default | Effect |
| --- | --- | --- |
| Delivery | Udp | ENet unreliable commands with redundancy, or ReliableUdp for ordered single commands. Both use unreliable snapshots. WebSocketTcp uses ordered TCP for both. |
| Commands Per Packet | 4 | Total pending commands in an unreliable packet, 1–16. |
| Buffer Ticks | 2 | Initial remote wait on host, 0–12 ticks. |
| Snapshot Ticks | 3 | Host ticks per authoritative update, 1–60. |
| Port (demo) | 7020 | Use the same port on each peer. Cardbash retains its lobby and dedicated server port configuration. |

Both ends must agree on WebSocket versus ENet. ENet guests adopt the host profile from the first demo world or authenticated game roster. Run matching builds because the game RPC signatures changed. Start Cardbash normally with F5 and use the existing lobby and invitation flow.

NetworkManager owns the game connection and roster. Its existing spawner attaches MovementPredictionComponent to each character. Cardbash uses the shared CBIS v1 command codec, timelines and peer factory. It keeps its sender-checked RPCs, full owner movement snapshots, observer heartbeats and separate ability replication. The standalone InputService owns only the demo session and uses SceneMultiplayer raw packets for commands and complete worlds.

The host consumes at most one movement step per actor per tick. ACK counts resolved commands including neutral gaps and retired backlog above 12 ticks. With no subsequent command, the host applies neutral and holds ACK. Prediction pauses at 180 unacknowledged commands and UDP continues resending the newest batch. A newer snapshot restores state and replays the remaining history. Inspect Ack, Pending, Authority and ReconciliationCount on the game movement component.

The demo uses integer 1/127 pixel positions and 180/300 px/s. Cardbash keeps MoveAndSlide for live movement. Replay restores velocity, stun, root, forces and reposition state, then uses a test-only collision sweep against the current world. It stops at first contact. Sliding, moving obstacles, buff changes and tween history can diverge until the next correction. Ability effects and travel rewards do not run during replay. Sequence numbers are session-local signed 32-bit integers. Restart before integer exhaustion.

## Verification

Run from the root. The shell test uses ports 17020–17022 and two headless processes per profile. It exercises negotiation, prediction, remote movement, ACKs, forced corrections and reconnects. On a machine with .NET 8 installed omit the roll-forward variables. This workspace has the .NET 10 runtime.

```sh
dotnet build CardBase.csproj
DOTNET_ROLL_FORWARD=Major dotnet run --project tools/input-tests
DOTNET_ROLL_FORWARD=Major dotnet run --project tools/session-tests
bash tools/input-tests/loopback.sh
python3 tools/playtest/smoke_test.py
python3 tools/playtest/four_peer_test.py
python3 tools/playtest/session_test.py
python3 tools/playtest/session_loss_test.py
```
