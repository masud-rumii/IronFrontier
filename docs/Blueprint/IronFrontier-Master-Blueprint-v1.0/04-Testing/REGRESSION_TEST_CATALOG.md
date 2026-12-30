# Regression catalog
This is the minimum catalog, not an assertion that tests already exist. Map each ID to actual source/test identifiers and evidence during integration. Preserve every previously passing test, not only these categories. Add new regressions for owner-reported defects and validate the final candidate. IF-012 historical reported suite: 229 tests (134 EditMode, 95 PlayMode) and six standalone scenarios; verify actual counts and names. IF-013 report pending.

| ID | Area | Invariant | Evidence | Parents |
|---|---|---|---|---|
| REG-001 | Startup and default launch | No args opens accepted offline scene; no black/magenta frames; startup sound not excessive | Native smoke + AV | CORE-06, CORE-11 |
| REG-002 | Agile C handling | Flat input trace and controlled pushing unchanged; no contact damage | State/trace comparison | CORE-02 |
| REG-003 | Camera aim and reticle | Independent gunner/third-person camera, range consistency, dynamic dotted ring, independent reload indicator | Fixture + native captures | CORE-04, CORE-07 |
| REG-004 | Overhead HP | Correct vehicle association, observer occlusion and no unwanted through-wall indicator | Two-vehicle fixtures + recording | CORE-07 |
| REG-005 | Neutralized state | Engine/exhaust stop, disabled input, appropriate collision retained | Lifecycle assertions | CORE-08, CORE-12 |
| REG-006 | Host F5 reset | Restores valid health/UI/controls and clears old effects | Offline + 3P reset | CORE-08, CORE-12 |
| REG-007 | Combat presentation | No opaque square/magenta particles, bounded pools, no duplicated event | Rendered captures + event counts | CORE-05, CORE-08 |
| REG-008 | Audio | Firing/reload audible; pause/mute/focus; global voice cap; startup volume regression | Native sound + telemetry | CORE-06 |
| REG-009 | Multiplayer | Existing six actual 3P scenarios preserved, ownership/range validation and state consistency | 3P logs and assertions | CORE-12, CORE-14 |
| REG-010 | Stale lifecycle | No duplicate destruction or expired event on respawn/rejoin; materials and controls restored | IF-013 scenarios pending verification | CORE-08, CORE-12 |
| REG-011 | Spectator | Valid target or safe fallback; one listener; no driving; normal HUD restored | IF-013 scenarios pending verification | CORE-04, CORE-12 |
| REG-012 | Respawn | Obstruction checks, no overlapping or duplicate entity; cleanup and recovery | IF-013 scenarios pending verification | CORE-08, CORE-12 |
| REG-013 | Performance | Comparable 10-vehicle baseline, voice/particle budgets, memory/GC, teardown | Benchmark + stress | CORE-13 |
| REG-014 | Protocol protection | Frozen wire sizes/flags, ownership/validation, no test authority in ordinary release | Unit/negative tests and build audit | CORE-14 |
| REG-015 | Training and language | Correct outcome voice, language/mute, training completion | New IF-014 tests planned | CORE-09, CORE-10 |
| REG-016 | Terrain and camera | No ground hover/clipping, camera obstruction, distinct surface effects | New IF-014 tests planned | CORE-01, CORE-03, CORE-04 |

Retain historical test IDs, reason for changes and equivalent coverage; no skipping/flaky retries hidden from report. A genuine obsolete test can change only with rationale and approved replacement. If earlier reported pass cannot be reproduced, mark failure and investigate rather than resetting baseline.
