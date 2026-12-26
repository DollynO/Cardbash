# Cardbash project instructions

These instructions apply throughout the repository. Follow explicit user
instructions for the current task.

## Scope and implementation

- Make the smallest change that fully satisfies the request. Preserve existing
  behavior outside the requested change and protect unrelated working tree edits.
- Follow existing Godot and C# conventions. Reuse existing code where practical.
- Avoid unrelated refactoring, speculative abstractions and extra features.
- Work autonomously. Use subagents only when the user explicitly requests them.
- Keep progress updates and final summaries concise. Report meaningful changes,
  verification results and any remaining limitations.

## Token efficiency

- Use targeted searches and line ranges to trace the relevant execution path.
  Read only the sections you need. Avoid rereading unchanged files.
- Consult relevant sections of `docs/architecture.md` and
  `tools/playtest/README.md` before rediscovering project structure or test commands.
- For large Godot scenes, resources and JSON files, inspect specific nodes,
  properties or keys. Skip embedded tile data, generated files, imports and
  `.godot/` unless directly relevant to the task.
- Keep tool output short. Redirect verbose build and test logs to temporary
  files, preserve exit codes and inspect only summaries and relevant errors.
- Review diffs for affected files. Avoid repeated repository-wide diffs.

## Verification

- Build after meaningful groups of changes. For C# changes, use
  `dotnet build CardBase.csproj` from the repository root.
- During development, run the smallest tests that cover the changed behavior.
  Use the following guide to select relevant checks.

  | Area | Command |
  | --- | --- |
  | Authentication and lobby rules | `dotnet run --project tools/session-tests` |
  | Dedicated server and lobby lifecycle | `python3 tools/playtest/session_test.py` |
  | Host loss and loading timeouts | `python3 tools/playtest/session_loss_test.py` |
  | General gameplay | `python3 tools/playtest/smoke_test.py` |
  | Offline balance harness | `sh tools/playtest/ci.sh quick` |
  | Release isolation | `python3 tools/playtest/run.py audit-release` |
  | Teams and multiplayer departures | `python3 tools/playtest/four_peer_test.py` |
  | Ability combinations | `python3 tools/playtest/combo_test.py` |
  | Arena behavior | `python3 tools/playtest/arena_test.py` |
  | Round rewards | `python3 tools/playtest/round_rewards_test.py` |

- Run the relevant regression suite once before completion. Reuse passing
  results when the tested code and its dependencies are unchanged.
- Investigate failures with focused diagnostics. Repeat checks when a change
  affects them or when needed to reproduce or verify a failure.
- Rebuild exports only when the task or verification requires it. Use rendered
  playtests for visual behavior and headless tests for logic where supported.
- Report unrelated pre-existing failures separately. Identify checks that
  could not run and explain why.

## Continuity for large tasks

- For work spanning multiple milestones or sessions, keep a short checklist of
  completed work, important decisions, test results, open issues and next steps.
  Reuse an existing task tracker or use `docs/implementation-status.md`.
- After context compaction or when resuming work, consult the checklist and
  verify the relevant working tree state before repeating investigation.
- Keep credentials, raw logs and sensitive local details out of tracked notes.
