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
