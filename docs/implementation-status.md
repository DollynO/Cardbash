- [x] Trace and baseline the existing Laya runner. Preserve real-time peer behavior and use fresh processes.
- [x] Implement the controlled wall fixture, trace, replay, failure checks, seeded live path and benchmark. See [measurements and usage](playtesting.md).
- [x] Debug build, Python unit tests, multiplayer smoke, controlled acceptance checks, visual fixture replay and bounded local Laya run.
- [ ] Live replay detects network position drift. Record host-tick input delivery for deterministic transport tests.
- [x] Fresh local clone, first import and smoke.
- [ ] Verify manual normal controls interactively.

## Input synchronization
- [x] Inspect lobby, movement and playtest paths. Share command protocol and timelines.
- [x] Integrate the game and standalone demo. Collision replay uses a test-only sweep.
- [x] Build, core and session units, three-profile demo reconnects, game smoke, four peers, dedicated and host loss passed. Focused game movement passed on both alternate profiles. See [usage](../InputSyncKit/README.md).

## Chaos builds
- [x] Contact resolution, ancestry and work queue
- [x] Items, cast integration and presentation
- [x] Draft and settings
- [x] Multiplayer checks, load and documentation

[Chaos build guide and measured results](chaos-builds.md). All 25 ordinary items are registered, including six stackable keystones. Escalating Draft remains opt-in. Both builds, the session suite, multiplayer regressions and the new combat, draft and load fixtures passed. The four-player stacked run recorded a 9.544 ms p95 scene-tree tick, 38 peak entities, 50 peak queued per player and zero budget refusals. Monitor network demand and occasional slow engine frames on larger maps. The combo and upgrade health assertions needed reruns.

## Card balance
- [x] Deterministic half-step Overload progression and area-scaled Meteor scatter
- [x] Ten-point budget, life and stat changes, ability recharge tuning
- [x] Audit every ordinary pick and verify the reference exchange and scatter on two peers
- [x] Review regressions and update build examples

The balance audit scored 24 abilities and 53 ordinary items. Two peers verified the roster, selected stats and hits, both Meteor spreads and Overload through five copies. Debug and ExportRelease builds passed. All combat, reward, upgrade, smoke and four-player checks passed after the smoke fixture began waiting for the first charge. The [balance notes](chaos-builds.md#first-pick-balance) explain the assumptions. Revisit conditional valuations with human match data.

## Build scaling
- Surveyed host config, inventory replication, weighted hands, rewards, preview formulas and Chaos branches. At 10 ItemPoints the baseline is 20 life, 50 armor/shield, 10 crit points, 20% speed, typed damage and ailment chance. Flat then additive then multiplicative stats. Defense reduces each packet by defense / (defense + 5 × damage), then crit rolls.
- Implemented 14 stat cards, 18 mechanics, 29 threshold rules, optional category draft, replicated previews and headless evaluation. Kept fully weighted draws as the default.
- Build, focused two-peer checks, eight build fixtures, smoke, rewards, combos and Chaos regressions passed. The latest four-peer load test reached 8.86 ms p95 with stacks.
- See [card balancing report](card-balancing.md) for formulas, test scope and limitations. Next measure natural selection rates, isolated network load and duel balance.

## Stat display and combat follow-up
- Implemented the C stats screen, expanded HUD and 44 positive boon options. Damage details start with the configured base. Hover shows applicable factors and Shift shows their contributions.
- Successful picks skip two future hands across rounds. Zone damage grows by 5% of its starting rate per second of exposure per player. Titan adds 100% Life, and Immortal Flesh restores 4% per second.
- Verified visual scaling, the moving hook and tooltip placement on a rendered client. Build, smoke, combo, arena, round rewards, stack display, Chaos, geometry, projectile, reactions and all eight build checks passed. Two seeded evaluation runs matched.
- Remaining balance work includes natural pick rates and long-running PvP tests. See [the report](card-balancing.md).

## Elemental combat and strike cards

- Added 23 elemental entries, 11 items, Supersonic, host-side interception and charge bindings, and the deck builder item browser. All 24 former ability IDs remain available.
- Build, multiplayer regression tests, roster traversal and rendered browser checks passed. See the [migration report](combat-migration.md) for the comparison, tuning defaults, known exit warning and remaining edge cases.

## Item consolidation and deck builder

- [x] Consolidated three overlapping pairs and removed four items. The catalog has 89 items and 47 abilities. Local deck migration and the eight-card minimum are covered in [combat migration](combat-migration.md).
- [x] Rewrote card text and crit examples. Added search, grouping and filters on both tabs, compact deck rows and copy controls.
- [x] Build, rendered text fit and deck editing, migration fixture, multiplayer smoke, item stacks, scaling, combat, reactions, defenses, deck pools and six escalating rounds passed. The standalone Godot browser still reports the known exit warning.
- [x] Thorns passed both armor cases. The four-player load test passed with zero remaining entities after raising the per-player queue allowance to 1.5 ms. See [measurements](chaos-builds.md#local-verification).

## Balance harness migration
- M0 baseline on the working tree including ongoing combat edits. Debug built, 14 unittest cases passed, session-tests passed with DOTNET_ROLL_FORWARD=Major, smoke replicated 100 to 84 and reached results. The default template directory contained only 4.3. Later found project-local 4.7 templates and reconstructed pre-harness exports from the working tree in isolation.
- Existing runner.py owns controlled wall/early movement and replay. lifecycle.LocalPeers now owns live launch, authentication, logs and teardown through the server.PlaytestManager adapter. smoke_test owns lobby helpers. Preserve standalone assertions and Laya opt-in. GameplayRandom covers draft/rewards and GD is seeded at bridge startup. Network timing remains variable.
- M1 CLI suite discovery, manager reuse and non-Debug addon exclusion. ExportRelease marker scan passed (1,121,280 bytes). A wider scan found pre-existing CastRecord metadata and addon scripts in the original PCK. Excluded these and the unused TestNode scene.
- M2 live plans use disposable forced single-card drafts with zero exhaustion, verified level, position and team. Reuse 60 Hz live clocks and per-process seeds. Setup consumes some cooldown. Replay checkpoints use join order.
- M3 host HP hook captures actual clamped loss and branch IDs with hard overflow rejection. Existing cast records provide interception diagnostics. Direct Mend and Blessed Guard now have separate source hooks. Generic status and summon attribution remain open.
- M4 native 12-tick input cadence. Initial symmetric duel produced eight casts each and total interception. Add seeded reaction delay. Advanced tactical and hazard coverage pending.
- M5 first batch .godot/playtest/balance42, Fireball Tier III seed 42, both legs of all seven scenes including six peers. 14/14 result files, zero starting stacks, 238.59 s summed session wall time (3.52 trials/min, concurrent legacy tests). Draft .godot/playtest/draft42 reached 50–25 after three autonomous rounds. Live input replay diverged at tick 12 on p2.x by 7.5 px.
- M6 first batch scored 701.94444, legacy CardbashBalance7.py agreed (701.94 FAIL). 12/14 early, one pair, inconclusive. No tuning. Unittest coverage includes bands, uneven samples, mixed cohorts, missing and duplicate trials. Later diagnostics and policy changes require a fresh batch for comparison.
- M7 evidence under `.godot/playtest/`. `harness42/report.json` scored 654.44444 (legacy importer 654.44) with steering enabled, 14/14 complete, eight early, 77 confirmed casts, 78 presses, zero unattributed HP loss. Throughput 2.61 trials/minute, highest sum of per-peer Linux RSS peaks 3,414,436 KiB. Concurrent regression traffic makes timing approximate. This is a smoke sample. Do not pool across builds.
- Quick lane passed on a new source copy with fresh import and user Python packages disabled. `durable42` scripted close vs stationary recorded 296 HP over 900 ticks. Replay `17f42ad85557` matched all 150 checkpoints. Moving duel `harness42` replay diverged at tick 12, altered first input at tick 6. `guard7` recorded 10 self absorption, `beam8` recorded two casts and four hits, `mend42` recorded 22 useful HP on an ally.
- Debug build and 23 Python tests passed. Regression launched all 31 suites. Four-peer and interception passed on retry after randomized 240 px ally separation and a Rage refresh timeout. Updated stale escalating deck and rich-text Storm Spool expectations to preserve the same gameplay assertions. Stack items passed on retry. Legacy balance still fails before game launch with KeyError on Siege Line in the pre-existing first-pick estimator. No new card prices were assumed.
- `m0-reconstructed/built` contains baseline file, pack and metadata lists. `audit-6a649d7d0c98` contains final exports, inventories, assembly references and startup logs. Linux 218,769,984 → 218,433,916 bytes. Windows 254,649,371 → 254,313,307. Both managed DLLs 1,120,256 → 1,118,720. Linux client and dedicated activation probes passed. Dedicated session integration passed against the preceding Linux export with identical managed size. Windows runtime unverified.

- Fresh import benchmark `clean-benchmark/report.json` completed all 14 legs, seed 42, after adding support diagnostics. Fireball Tier III scored 742.778, confirmed by CardbashBalance7.py at 742.78. Check returned 2 during the unfinished last leg and 1 on completed out-of-band data. 72 confirmed casts, 10 early ends, 2.69 trials/minute and 3,384,704 KiB peak peer RSS sum. This is another single-pair observation. Live timing variation precludes drawing a tuning conclusion.

### Open acceptance checks

- [ ] M1–M2. Live lockstep, host delivery scheduling, random decision records, exact starting recharge phase, full per-frame replay and exact replay of all network traffic. Startup failure cleanup passed using a failing executable. Existing controlled replay covers duplicate, stall and disconnect. No single-process combat shortcut.
- [ ] M3. Status intervals, ailment use, general summon, shield and proc attribution, complete projectile lifecycle and raw pre-mitigation accounting. The 250-event check is synthetic. Controlled allied guard credit, real overheal and trace-on/off parity need dedicated fixtures.
- [ ] M4–M5. Policies are heuristic, support a single active slot, and use approximate speeds and ranges. No full channel/telegraph/arc reasoning, multi-slot combo planning, full-build matrices, per-tier draft acquisition statistics, exhaustive slot rotations or certified exposure bands. Fixed-window trials end at elimination or budget. Draft stops after requested rounds. No human calibration data.
- [ ] M6–M7. Only bot trials have an importer. Non-Fireball and custom matchups lack certification. Additional independent pairs, sensitivity checks, two-worker stress, a clean all-suite pass and Windows execution remain outstanding. Use the README commands to reproduce. No content or live balance changes.

## Whole-catalog balance command

- Implemented `python3 tools/playtest/run.py balance` for all 47 abilities and 89 items. Auto schedules 386 real fights for one mirrored seed pair, with shared controls. The optional all-seven matrix schedules 2,324. See the [operating guide](../tools/playtest/README.md#balance-the-entire-catalog).
- The catalog bot can use a second slot. Primary casts take priority while the companion follows the same reaction rules as the control. Targeted items use the existing binding rules. One-copy comparisons measure change in team HP lead per planned second. This is separate from the direct-output benchmark.
- Debug and ExportRelease builds succeeded. NuGet vulnerability lookup was unavailable during the release build. 28 Python tests passed, including synthetic complete-catalog reporting and corrupt record rejection. Godot elemental_roster passed and the catalog integration test verified all 89 replicated inventory entries in batches.
- Live subset sweeps completed and report regeneration passed. The final burst sample in `.godot/playtest/balance/6f803b9b1e5a6593` covers Aegis, Spark Bolt, Orbiting Ice Shard and Life Armour over 10 fights. It confirmed three primary Orbiting Ice Shard casts after correcting companion priority. Earlier probes exercised charged attacks, Deflection, Compression and health scaling.
- Outstanding verification includes the complete multi-hour sweep and enough independent seeds for balance decisions. A loadout delta cannot prove an individual conditional effect triggered. No gameplay values changed.
