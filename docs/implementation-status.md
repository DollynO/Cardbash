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
