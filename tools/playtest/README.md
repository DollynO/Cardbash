# Cardbash playtest bridge

For controlled headless smoke, replay, benchmarks and seeded live matches, see the [harness guide](../../docs/playtesting.md).

The local MCP server lets Codex launch Godot instances, operate menus and gameplay,
inspect replicated state, read logs, and capture screenshots. It requires Python
3.10+, the .NET SDK, and **Godot 4.7 .NET on Linux**. Manual commands need no Python
packages or API key. Laya autoplay requires the optional installation below.
Import the project in Godot once before the first test.

## Balance the entire catalog

From the repository root, run

```sh
python3 tools/playtest/run.py balance
```

This command builds the Debug game, imports missing Godot assets, and runs real headless host/client matches for all 47 abilities and 89 items. Open the printed `.godot/playtest/balance/<id>/report.html` in a browser. Filter by card, type, evidence or scenario and click a heading to sort. Refresh the page during a run. The same directory contains `cards.csv`, `report.json`, the exact fixtures in `manifest.json`, and per-fight metrics and logs in `trials/<id>/`.

The default screening run uses Tier III abilities, one item copy, one mirrored seed pair, one worker and 386 fights. Allow several hours. The planned combat windows alone total 136 minutes. Setup adds time and elimination shortens fights. Stop with Ctrl+C and repeat the same command to resume. Checksummed completed fights are reused. The default destination changes with build, configuration or experiment plan. When supplying `--out`, use a fresh directory after changing inputs. Failed fights leave a `failure.json` and every affected card stays unscored. Retry with the same command. To rebuild a report without launching peers use `python3 tools/playtest/run.py report PATH_TO_RUN_DIRECTORY`.

```sh
# Shorter targeted checks
python3 tools/playtest/run.py balance --cards "Fire Slash" "Power Attack" --scenarios close --trace
python3 tools/playtest/run.py balance --cards "Mend" "Healing" --scenarios team --pairs 10

# Full seven-scenario matrix for all cards, 2,324 fights per seed pair
python3 tools/playtest/run.py balance --scenarios all --workers 2
```

Two workers can launch 12 Godot processes. For repeat measurements vary `--seed`, raise `--pairs`, or use `--tier 1` or `--tier 2` for earlier builds. Rerunning the same seed is a retry, not an independent sample. With `--trace`, use `run.py replay PATH_TO_TRIAL/trace.json` to investigate an individual fight.

### Reading the catalog report

Each comparison adds one card to a control build. The reference attack stays available while a utility or defensive ability is active. The actor drafts the primary ability through the normal upgrade path. The host equips the companion at the same tier and applies the item fixture before measurement. For example, Compression runs with Shotgun on both sides of the comparison. Railgun, Power Attack and Deflection bind to eligible attacks. Converters use a source-element attack and matching destination orb. Inspect `driver`, `support`, `companion` and `opponent` before comparing cards. Equivalent controls are shared across cards.

**Δ HP/s** is the change in ending team HP lead divided by planned seconds. If the equipped team ends 30 HP ahead and its control ends 10 HP ahead in a 20-second duel, the result is +1 HP/s. Starting life changes, self-costs, mitigation, damage and useful healing enter through real health outcomes. The calculation uses the last host sample and subsequent HP events before reset. A dead actor contributes zero remaining HP. Negative Δ taken means the actor received less damage. Wins count enemy-team eliminations, so a window can finish without a winner.

Every card gets a duel. Auto mode adds group, team or ranged checks for selected mechanics. Scenario weights are normalized over the selected subset. Compare the shared `duel_hp_s` column across contexts, or use `--scenarios all` for identical coverage. The median requires at least three cards with the same controls and scenarios. Confidence intervals resample complete seed pairs, preserving sides and scenarios together. Below ten pairs, treat results as exploratory. Review no-cast cases, early endings and conditional effects before tuning. Equipping an item does not guarantee its proc fired.

The all-card report measures incremental build value. The separate `benchmark` command below preserves the original Balance7 direct-output formula and provisional Fireball budget. Neither command changes card configuration.

## Offline combat harness

Use Linux, Python 3.10+, Git, Godot 4.7 .NET, the .NET 8 SDK or newer with .NET 8 targeting packs and cached Godot NuGet packages. Set `GODOT_BIN` if needed. No Python packages, model, credentials or MCP client are required. From the project root run

```sh
python3 tools/playtest/runner.py doctor
dotnet build CardBase.csproj
python3 tools/playtest/run.py list
python3 tools/playtest/run.py regression --suite smoke
python3 tools/playtest/run.py scenario duel --ability Fireball --tier 3 --seed 42 --trace --out .godot/playtest/duel42
python3 tools/playtest/run.py replay .godot/playtest/duel42/duel-42-legA-p1/result.json
python3 tools/playtest/run.py benchmark --scenarios all --ability Fireball --tier 3 --pairs 2 --workers 1 --seed 42 --out .godot/playtest/example
python3 tools/playtest/run.py report .godot/playtest/example --check
python3 tools/playtest/run.py draft --seed 42 --rounds 3
python3 tools/playtest/run.py regression --suite all
python3 tools/playtest/run.py audit-release
```

Doctor builds and imports missing resources. Run `sh tools/playtest/ci.sh quick` for the offline build, unit, session, controlled replay, smoke and burst lane. Use `long` for paired trials, draft, exports and regressions. The rendered host-loss check needs a display. Only explicit `report --check` returns 1 for an out-of-band Tier III budget. Invalid or incomplete reports return 2. A moving peer replay can return 2 on network drift. The controlled wall replay is the deterministic CI check.

### Trial files and controls

The printed directory defaults to `.godot/playtest/<id>`. Use a fresh path for each configuration. Repeat the same benchmark with the same `--out` to resume after a timeout. Matching manifest and SHA-256 completion markers are required. Investigate `failure.json`, instance `output.log` and `engine.log` before retrying. Do not share isolated XDG data. Each leg starts fresh peers. One worker is the default. Two workers can run 12 instances, so check memory first. Ctrl+C tears down owned peers. With two workers already started matches can finish first. Regression timeout is per script and defaults to 300 seconds.

Schema 1 stores plans, seed streams, mode, map, team, spawn, card GUID, policy, budget, assembly and configuration hashes in `manifest.json`. Leg B reverses join order, flips teams and mirrors X. The evaluated actor changes from host to guest. References use balanced Fireball at the same tier. Temporary single-card decks disable pick exhaustion only for the fixture. The runner verifies actual levels, full health, zero stacks, spawn error within 4 pixels and no overlap. Setup consumes some cooldown. No charge refill occurs. The normal shared delay starts at 0.4 seconds and standard stacks recharge in sequence. Arena delay is 120 seconds.

Each leg has `result.json` and an atomic `complete.json`. With `--trace`, result includes initial state, controls every 12 ticks, host samples every 6 ticks, effects, damage and decision scores. Releases occur after 3 ticks or 90 for Charging Beam. Replay uses those controls with no planner. Checkpoints compare join-order actors with 5 px position and 0.01 HP tolerance, exact stacks and elapsed ticks. Network delivery, elapsed setup time, random iteration and physics can change results even with the same seeds. Client controls do not reproduce the host packet schedule.

Add scenario tuples in `trials.SCENES` with integer percent, seconds, enemy count, ally count and starting separation. Preserve v1 weights for comparisons. The seven windows are duel 20s, close 15s, ranged 20s, group 30s, extended 60s, burst 10s and team 30s. Burst holds until tick 360 and again from 420 to 539. Check exposure, early deaths and charge cap samples in `trials.csv`. A fixed window includes zero output after death. Draft uses real rewards and progression with a visible-hand preference list, up to the requested round count. Its results stay in `draft.json`.

```sh
python3 tools/playtest/run.py scenario close --profile scripted --opponent stationary --durable --trace
python3 tools/playtest/run.py scenario team --ability Mend --profile support --trace
python3 tools/playtest/run.py benchmark --scenarios close,ranged --ability 'Shatter Strike' --reference 'Consecrated Slash' --pairs 1
```

Durable diagnostics give reference actors 20 Life Armour items and cannot be scored. Custom matchups are separate from the standard budget. Use `list` for supported adapters and GUIDs. Extend `trials.family` using the catalog tags or an exact name and implement its input semantics in `addons/cardbash_playtest/Bots/CombatBot.cs`. Unsupported names fail CLI validation. Tune and version the profile there and in the plan. Desired range is 190 px by default, 80 aggressive, 360 defensive, 420 kiting and 45 melee. Above 25% range error the bot moves, below 10% it stops. Reaction delay is 1–5 decisions with up to 6 px vertical aim error. Combo reserves a charge temporarily. Support follows a wounded ally. Random changes movement, scripted aims from rest and stationary holds all actions. Dodge cost adds predicted proximity within 40 px over 0.4s per shot and 0.15 for deviating from the preferred direction. The planner has no command transport.

### Reading results

`analysis_report.py` reads verified trials and writes Balance7-compatible `telemetry.jsonl`, `trials.csv`, `report.json` and `report.txt`. It keeps zero-use rows. Health loss is clamped after mitigation. Cast branches carry delayed damage. Mend records useful HP at the direct application and Blessed Guard records generation, replacement, absorption and expiry. Raw loss events describe damage reaching health, after shields. Unpriced effects do not earn speculative HP. Only standard Fireball has a provisional budget verdict. Aegis is passive. Other adapters remain diagnostic.

The rate is (damage + useful healing + absorbed + utility − cost) / planned seconds. Average legs per seed, then pairs per scenario. Multiply the weighted rate by 1000/6. Compare unrounded Tier III results with inclusive 990–1010. Bootstrap 2,000 resamples of seed pairs within each scenario when every scenario has at least two pairs. Fewer than ten pairs or an interval wider than 20 points is inconclusive. These thresholds do not certify human balance.

### Migration and release checks

| CLI suite or adapter | Existing setup and coverage |
| --- | --- |
| catalog | Replicate the entire item inventory in batches and check companion loadouts on two peers |
| unit, sessions | Python server and optional policy stubs, harness math, independent .NET auth and lobby tests |
| harness, runner.py | Controlled wall and early exit, negative replay, transport failures and cleanup |
| session, traffic, session_loss | Dedicated process with two to three clients, or two LAN peers. Authentication, traffic, host loss and loading |
| smoke, four_peer | Two or four peers, draft, Fireball, relay impairment, teams, spawns and departures |
| combo, arena, harvest_flicker, escalating, stack_items, stack_display | Two peers, combo cues, hazards, cooldowns, pickups, draft counts and inventory |
| ability_upgrades, round_rewards | Four and up to three peers respectively, real upgrades, shield sharing and catch-up choices |
| balance, builds, scaling, combat_rework, elemental_roster, interception | Existing estimator and two-peer exchanges, item builds, roster, strikes and projectile contacts |
| chaos and chaos_* | Two to four peers. Item combinations, debt, reactions, geometry and load |
| server.py, run_laya.py | MCP commands and optional model entry points preserved. LocalPeers in lifecycle.py owns process discovery, private saves, transport and cleanup. Live fixtures reuse smoke_test lobby helpers. |
| bridge | Existing menu, HUD, input, failure, placement, arena and inspection handlers remain. Internal bot and progress commands require the same authenticated development bridge. |

The audit uses the repository packaging helper and installed or project-local 4.7 Mono templates. It writes per-preset file sizes, .NET type and reference lists and Godot-mounted resource inventories in the printed audit directory. Linux client and dedicated probes attempt bridge activation. To exercise real exported admission run `python3 tools/playtest/session_test.py --server-binary .godot/playtest/AUDIT_ID/Linux/CardBash.x86_64`. Windows runtime and interactive checks need separate verification. See [measured results and open checks](../../docs/implementation-status.md#balance-harness-migration).

## Install Laya and run a playtest

Laya runs locally in the Python bridge using `laya.load` and typed `choice`
questions. It reads the state exposed from `GameManager` by the C# bridge and
sends normal card-selection and input commands. Model inference runs outside
Godot; the game continues running while a decision is computed.

1. Install [uv](https://docs.astral.sh/uv/getting-started/installation/) if needed.
   These Linux commands also work when system Python has no pip:

   ```sh
   curl -LsSf https://astral.sh/uv/install.sh | sh
   export PATH="$HOME/.local/bin:$PATH"
   ```

2. From the project directory, create an isolated Python 3.12 environment and
   install the pinned [Laya SDK](https://pypi.org/project/laya/0.3.5/):

   ```sh
   cd /home/jhieble/Projects/Cardbash
   uv python install 3.12
   uv venv --python 3.12 .venv-playtest
   uv pip install --python .venv-playtest/bin/python -r tools/playtest/requirements-laya.txt
   ```

3. Download the model and check one real inference before launching a match:

   ```sh
   .venv-playtest/bin/python tools/playtest/run_laya.py --check
   ```

   The first run downloads `convaiinnovations/laya` from Hugging Face and can
   take several minutes. Subsequent runs reuse the cache. No API key is needed
   for this public checkpoint. The SDK selects the device; optionally set
   `CARDBASH_LAYA_DEVICE=cpu` or `CARDBASH_LAYA_DEVICE=cuda` before running.
   `CARDBASH_LAYA_MODEL` can select another compatible checkpoint or local model
   directory. Only one model is kept in memory per bridge process.

4. Launch a two-minute match with Laya controlling both players:

   ```sh
   .venv-playtest/bin/python tools/playtest/run_laya.py --seconds 120
   ```

   Add `--headless` to hide both windows, `--frames 12` to set how long each
   action is held, or `--godot /path/to/Godot_4.7_mono` if discovery fails.
   The launcher creates a host and client, prepares Fireball decks on opposing
   teams, starts the match, and alternates decisions between players. It stops
   both processes when time expires or you press Ctrl+C. Logs remain under
   `.godot/playtest/<instance_id>/laya-decisions.jsonl`.

To use Laya through the existing MCP connection after installation, change only
the `command` for `cardbash_playtest` in `.codex/config.toml` to the absolute
virtual-environment Python path, then restart the Codex session in Rider:

```toml
[mcp_servers.cardbash_playtest]
command = "/home/jhieble/Projects/Cardbash/.venv-playtest/bin/python"
args = ["/home/jhieble/Projects/Cardbash/tools/playtest/server.py"]
tool_timeout_sec = 120
```

Once a match is started, call `playtest_autoplay` with
`{"instance_id":"...","steps":10,"frames":12}`. Each call controls the selected
instance's local player for up to 20 decisions, with a 30-second budget checked
between decisions (model loading and a single inference may exceed that budget).
Call again to continue, alternating instances for two bots. The result includes
choices, probabilities/confidence from Laya, decision time, and final game state.
Manual bridge commands remain available without Laya installed.

The policy lets Laya choose a card from the visible hand, a movement relative to
the nearest living enemy, and one charged ability or no cast. Aim and movement
vectors are calculated by the adapter. It does not observe walls, projectiles,
or the shrinking arena, and does not yet plan paths or aim utility abilities at
allies. The base model is not trained on Cardbash: this is an experimental player
to evaluate and eventually fine-tune, not a guarantee of competent play. Decision
logs record outputs, not a labeled training dataset. Confidence is recorded for
inspection and is not treated as proof of a good gameplay decision.

## Connect Codex

The project's `.codex/config.toml` has a `cardbash_playtest` server entry alongside
Rider. Restart the Codex session in Rider to discover its six tools:

- `playtest_launch`: launch a rendered or headless instance.
- `playtest_instances`: list managed processes and artifact directories.
- `playtest_command`: send a gameplay or inspection command.
- `playtest_logs`: read recent engine output.
- `playtest_stop`: stop one instance or all managed instances.
- `playtest_autoplay`: let local Laya play a bounded batch of decisions.

For another checkout, add this entry with the appropriate absolute path:

```toml
[mcp_servers.cardbash_playtest]
command = "python3"
args = ["/absolute/path/to/Cardbash/tools/playtest/server.py"]
tool_timeout_sec = 120
```

The launcher looks for `GODOT_BIN`, a Godot executable on PATH, or a Godot 4.7
.NET binary beneath `~/Godot`. Set `GODOT_BIN` in the server's `env` configuration
or pass `--godot /path/to/executable` in `args` if needed.

## Example two-player evaluation

Ask Codex: “Use the playtest bridge to start a host and client, give both a
Fireball deck, select their cards, and verify that damage agrees on both peers.”

The underlying sequence is:

1. Launch two instances; retain their returned `instance_id` values.
2. Send `host` to the first and `join` to the second, using the same game `port`.
3. Send `prepare_player` with `team: 0` and `team: 1`, respectively. The default
   temporary deck contains Fireball. Neither instance writes your normal decks.
4. Wait until both players appear ready in the host's `state`.
5. Send `start_match` with `cards_per_round: 1` to the host.
6. Read each instance's `state.hand` and send `choose_card` with a listed `guid`.
7. Use `input`, `state`, `events`, `screenshot`, and `playtest_logs` to evaluate.
8. Use `leave` to return to the menu, or `playtest_stop` to end the processes.

Every command takes `instance_id`, `command`, and an optional `arguments` object.

| Command | Arguments / result |
| --- | --- |
| `state` | Players, peer ID, stage, positions, health, abilities, hand, viewport size |
| `catalog` | Available ability/item GUIDs and display names |
| `tree` | `depth` (default 5, max 12); up to 500 nodes, UI labels and rectangles |
| `events` | Last 200 gameplay events with timestamps, including team and total for score changes |
| `host`, `join` | `port` (default 18080), `username`; joins localhost only |
| `prepare_player` | `team` and optional `cards` mapping GUIDs to counts, or `saved_deck_guid` to select a saved deck |
| `start_match` | Host sets `cards_per_round` (default 1) and optionally `points_to_win`, `friendly_fire`, `chaos_draft`, `arena_delay` (seconds), `arena_speed`, and `arena_preview` |
| `arena` | Map edges, camera limits, battle royale bounds and player IDs whose collision shapes overlap a body |
| `eliminate_players` | Host applies lethal damage to the listed `players` in combat. Supply `killer_id` for player damage or omit it for an environmental death. |
| `choose_card` | `guid` from the currently visible hand. Include the equipped ability GUID as `target` for Power Attack, Deflection or Railgun. |
| `combat_metrics` | Host only. Read pre-melee damage, death before contact, and per-cast strike, clear, deflection, interception and damage totals before the next reset. |
| `choose_reward` | `choice` is the index of an enabled button in the current HUD `reward_offer` |
| `fail_next_pick` | Host injects one effect failure for a draft card using `player_id` and `guid` |
| `input` | `actions` array, `frames` (1–300), optional `aim: {x,y}`, `aim_space: "world"` or `"viewport"` |
| `click` | `position: {x,y}` in logical viewport coordinates |
| `place_player` | Host-only test setup: `player_id`, world `position: {x,y}` |
| `wait` | `frames` (1–600), then returns state |
| `screenshot` | `max_width` (default 1280); returns a PNG image and artifact path |
| `leave` | Leaves the current match/lobby |

Input actions include `MoveLeft`, `MoveRight`, `MoveUp`, `MoveDown`, and
`Ability1` through `Ability4`. Actions are held for the requested physics frames
and then released. An input with only `aim` moves the pointer without casting.
Screenshot pixels may be scaled; use the logical viewport dimensions from
`state.viewport` when clicking. Headless instances explicitly reject screenshots.
Aim uses a development-only virtual pointer so unfocused/headless clients do not
depend on the desktop mouse. It persists until the next aim command or leaving
the match; world-space aim stays fixed while the camera moves.

State is sampled locally. Wait and compare both peers before asserting network
agreement. Ability cooldown replication is owner-specific, so inspect the host
or the owning client for cooldowns. `card_selection_visible` describes the local
UI, not an authoritative match phase. `place_player` is a setup operation, not a
substitute for testing movement through `input`.

## Lifecycle and isolation

The C# bridge is compiled only under `TOOLS` (Godot's editor Debug configuration),
not ExportDebug or ExportRelease. Normal editor play does not activate it. The
launcher supplies an explicit `--playtest-port` flag and a per-instance random
token; the bridge listens only on loopback. Commands run on Godot's main thread.
There is no arbitrary code execution, property setter, or RPC invocation tool.

Each process receives its own save/config/cache directories under
`.godot/playtest/<instance_id>/`. Logs and screenshots remain there after stopping.
The launcher builds before the first instance; it skips builds while any managed
instance is running. Stop all instances before testing code changes. It manages
at most four processes and stops them on MCP stdin EOF or normal server shutdown.
Force-killing the MCP process may require manually stopping its Godot children.

## Combat traffic

Run `dotnet build CardBase.csproj` and then `python3 tools/playtest/traffic_test.py`.
The test uses one dedicated server and two headless clients on loopback. Each
client has its own UDP relay with no added latency or loss. Rates include the
UDP payload and 28 bytes per datagram for UDP and IPv4. The test averages
the two players and counts packets containing movement commands separately.

Measured per player in decimal KB/s on Linux with 60 Hz physics and a 60 FPS
client cap. Upload runs from client to server. Both players alternate direction
every 30 physics frames during movement. Neither casts during the measurement.

| Combat interval | Upload before | Upload after | Download before | Download after | Combined reduction |
| --- | ---: | ---: | ---: | ---: | ---: |
| Standing still, 8 s | 10.82 | 0.15 | 6.77 | 0.84 | 94.4% |
| Moving, eight 30-frame inputs | 20.94 | 13.54 | 14.54 | 10.85 | 31.2% |
| Stopped again, 5 s | 11.21 | 0.15 | 6.90 | 0.85 | 94.5% |

These are sample measurements. The regression checks cover idle suppression,
active command rate, exact aim replication and a two-frame tap after idle.
Use matching builds on the server and all clients after changing the input
synchronizer's property list.

## Verification

```sh
python3 -m unittest discover -s tools/playtest -v
dotnet build CardBase.csproj
dotnet run --project tools/session-tests
python3 tools/playtest/session_test.py
python3 tools/playtest/session_loss_test.py
python3 tools/playtest/smoke_test.py --rendered --godot /path/to/Godot_4.7_mono
python3 tools/playtest/four_peer_test.py
python3 tools/playtest/combo_test.py
python3 tools/playtest/ability_upgrades_test.py
python3 tools/playtest/arena_test.py
python3 tools/playtest/round_rewards_test.py
dotnet build CardBase.csproj --configuration ExportRelease
```

The [multiplayer guide](../../docs/multiplayer.md) covers testing the exported Linux
server. Session tests create disposable invitations and temporary server policy files.
The manager passes the current local invitation to guests on the selected port and
discards it when the host leaves or stops.

The two-peer integration test covers draft failures, saved decks with host-defined
Fireball variants, passive stack limits, and a two-round combat victory. A local UDP
relay adds 50 ms of delay in each direction, drops every ninth datagram, and
interrupts client input to measure stopping distance and prediction recovery.
Use `--rendered` to exercise screenshot capture as well.

Protocol reference: [MCP stdio](https://modelcontextprotocol.io/specification/2025-06-18/basic/transports).
Codex configuration: [MCP servers](https://developers.openai.com/codex/mcp/).
