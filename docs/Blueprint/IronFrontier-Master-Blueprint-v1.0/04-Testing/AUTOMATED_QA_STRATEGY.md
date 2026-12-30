# Automated QA strategy — proposed implementation contract
Build upon current scripts rather than replace them. QA Runner does not exist as a verified unified tool yet. Audit first, then authorize its implementation. Antigravity rules can load from workspace root; its native terminal and media capabilities must be tested locally under existing permissions. Browser automation is not native Unity window automation. No claim of ability to listen to sound or inspect native video until demonstrated.

## Preflight and CLI
Discover installed editor, package lock, actual build methods, existing standalone harnesses, available capture tools and permissions; verify native launch and ability to inspect an image and audio file. Unity Test Framework supports command-line tests; confirm flags against installed 6000.7/package version. Reference: https://docs.unity.com/en-us/engine/6000.7/manual/programming-environment/test-framework-introduction/reference-command-line (checked 2026-12-30). Example conceptual commands (adapt paths, flags and result parsing):
```sh
"$UNITY_EDITOR" -batchmode -projectPath "$GAME" -runTests -testPlatform EditMode -testResults "$OUT/edit.xml" -logFile "$OUT/edit.log"
"$UNITY_EDITOR" -batchmode -projectPath "$GAME" -runTests -testPlatform PlayMode -testResults "$OUT/play.xml" -logFile "$OUT/play.log"
```
Do not blindly use `-quit` with asynchronous test execution; validate test result XML and process exit, timeout and completeness. Avoid concurrent editor access to the same project. Use actual project build methods and separate rendered standalone runs. `-nographics`/headless is not presentation evidence.

Proposed unified entry point `Tools/QA/run.sh --suite smoke|gameplay|presentation|multiplayer|performance|release` (not installed by this package). Accept explicit build path, scene/preset, seed, output dir, timeout and run ID. Record commands, args, environment and source/build hashes. Release suite orchestrates required tests once on final candidate. Exit 0 only if all mandatory engineering checks pass; nonzero for fail/blocked/missing report. No false success on skipped scenarios, timeout or incomplete logs.

## Execution layers
| Suite | What it must prove |
|---|---|
| smoke | Compile, no-argument native app opens expected scene, valid input/UI, clean exit |
| gameplay | Deterministic input sequences, state assertions, motion/camera/lifecycle, training completion |
| presentation | Real rendered windows, camera paths, firing/impact/destruction, audio and evidence captures |
| multiplayer | Host + 2 actual player processes, per-role input, state/event comparisons, reset/disconnect/rejoin |
| performance | Unchanged benchmark workload, separate realistic route and resource stress, >=3 comparable runs |
| release | Full authorized matrix, all previous regressions, manifest, no test bypass in ordinary release launch |

## Native harness design
Use deterministic scenario definitions (scenario ID, seed, setup, role, tick/time input sequence, expected state/tolerances, required frames/audio, timeout, cleanup). Prefer injection at normal input boundary, not direct state assignment; setup fixtures may establish preconditions, then verify normal validated gameplay. Use fixed seeds and stable checkpoints; physics need not be bitwise deterministic across hardware, use approved tolerances. Development-only flags/assemblies; test-only fixture RPCs must not be accepted by production builds. Run both instrumented QA candidate and normal launch of actual release candidate; record differences. Do not claim a debug-only build is identical to release.

Use existing harness for actual multi-process launch, distinct logs and ports, role handshakes, timeout, cleanup of owned process IDs only. State checks compare authoritative state and expected observer state, not simply log strings saying pass. Exercise duplicate/delayed/stale events with controlled fixtures and confirm runtime behaviour. Do not simulate LAN/WAN claims with loopback. Separate tests for reconnect, late join, reset and destruction/respawn as applicable. Negative tests for unauthorized commands and invalid inputs remain required.

## Evidence and self-correction loop
Emit event JSONL (run/scenario/build ID, monotonic timestamp, tick/frame, entity ID, generation, event ID, event type, relevant outcome, role). Capture rendered frames/video with fixed camera route. Record actual audio if permissions and capture capability available; otherwise collect dispatch telemetry and preview files, mark actual listening/capture blocked. Verify file is nonempty and contains expected streams, timestamps and scenario IDs; inspect frames/recordings only if accessible. Telemetry is not a substitute for listening. A/V comparison must account for capture offset; measure actual onset from recorded output separately. On failed mandatory check, investigate, fix within scope, rerun affected tests and final suite. Do not loop indefinitely; after repeated same failure or capability blocker return evidence and specific action. No autonomous permission escalation.

Output per run under a locally approved gitignored results path, e.g. `Tools/QA/Reports/<run-id>/`: report JSON, traceability CSV, test XML, logs, metrics, screenshots/recordings, build manifest. Never include credentials or personal data. External reviewer receives compact report and selected evidence, not entire logs unless needed.

## First demonstration before relying on automation
1. One actual native launch and scripted route with a deliberate failing assertion proving nonzero result.
2. One successful run with actual screenshot and source/build identity; verify evidence can be viewed.
3. One actual audio capture/listening capability check (or explicit BLOCKED), not just audio asset existence.
4. Actual three-process regression scenario and cleanup. Record permissions needed; use owner-approved tools only.
5. Confirm normal launch has no test bypass. Establish baseline and report actual scope supported. Do not mark future suites implemented merely because this document specifies them.
