# IronFrontier — Phase 1 Exit Report (v0.05 / IF-001 through IF-005)

Date: 2026-12-25 | Status: **Accepted — macOS ARM64 & localhost (`127.0.0.1:7777`) loopback scope** | Unity: `6000.7.1f1` (`d6f3d73be958`, `arm64`, Mono, Metal, URP `17.7.0`) | Base tag: `v0.04` (`7940a9d`) | Phase 1 checkpoint tag: `v0.05` (local annotated tag, no remote/push)

> **Critical Scope Statement:** Phase 1 establishes the technical foundation and proves **three-player loopback (`127.0.0.1:7777`) synchronization on macOS ARM64**. This does **not** establish cross-platform runtime acceptance, LAN/WAN readiness, production `5v5` (`10`-player) readiness, production anti-cheat readiness, or final tank physics.

## 1. Completed Milestones
| Milestone | Version | Status | Checkpoint / Report |
|---|---|---|---|
| IF-001 | `v0.01` | Accepted (2026-12-22) | Tag `v0.01` (`0511975`), [IF-001.md](releases/IF-001.md), [Review](reviews/IF-001-ARCHITECT_REVIEW.md) |
| IF-002 | `v0.02` | Accepted (2026-12-23, macOS scope) | Tag `v0.02` (`e73a20d`), [IF-002.md](releases/IF-002.md), [Review](reviews/IF-002-ARCHITECT_REVIEW.md) |
| IF-003 | `v0.03` | Accepted (2026-12-23, macOS scope) | Tag `v0.03` (`2c7f212`), [IF-003.md](releases/IF-003.md), [Review](reviews/IF-003-ARCHITECT_REVIEW.md) |
| IF-004 | `v0.04` | Accepted (2026-12-25, macOS loopback scope) | Tag `v0.04` (`7940a9d`), [IF-004.md](releases/IF-004.md), [Review](reviews/IF-004-ARCHITECT_REVIEW.md) |
| IF-005 | `v0.05` | Accepted (2026-12-25, macOS loopback scope) | Tag `v0.05`, [IF-005.md](releases/IF-005.md), [Review](reviews/IF-005-ARCHITECT_REVIEW.md) |

## 2. Stable Architectural Decisions (`docs/DECISIONS.md`)
- **All Phase 1 ADRs accepted for their recorded scopes:**
  - **ADR-001** (Unity `6000.7.1f1`, URP `17.7.0`, Mono, Input System `6.7.0`, Test Framework `1.9.0`),
  - **ADR-002** (pure GameObject/MonoBehaviour gameplay; zero project-authored ECS; accepted 2026-12-25),
  - **ADR-003** (shared local/server simulation, NGO `3.2.1` + Unity Transport `6.7.0`, loopback-only `127.0.0.1:7777`; accepted 2026-12-25),
  - **ADR-004** (zero paid assets; provenance before integration),
  - **ADR-005** (macOS ARM64 built/tested; Windows x64 configured, deferred/`BLOCKED`),
  - **ADR-006** (lean package manifest, Force Text, Visible Meta Files),
  - **ADR-007** (process-scoped `XDG_CACHE_HOME`),
  - **ADR-008** (`BootstrapSceneTransition`),
  - **ADR-009** (deterministic `256×256 m` terrain, layers, `100 m` shadow distance, `EnvironmentTest` target),
  - **ADR-010** (dependency-free `IronFrontier.Runtime.Simulation` + NGO `3.2.1` + Unity Transport `6.7.0`, `InvokePermission.Everyone` + explicit server validation, `TrySelectSafeSpawnPosition`),
  - **ADR-011** (IF-005 3-player barrier & `ShouldWaitForAllPeersBeforeShutdown`, `BootstrapSceneTransition` `runInBackground` for NetworkTest launches, async `ReconnectAsClient`, near-contact collision escape fix, dev-only diagnostic probes, hardened automation scripts; accepted 2026-12-25).

## 3. Dependency Baseline (`Game/Packages/`)
- Direct manifest entries: **`46`** | Resolved locked packages: **`64`** | Mismatches: **`0`** | Diff vs `v0.04`: **empty**.
- Key packages: `com.unity.render-pipelines.universal 17.7.0`, `com.unity.inputsystem 6.7.0`, `com.unity.test-framework 1.9.0`, `com.unity.ugui 2.7.0`, `com.unity.ide.visualstudio 2.0.29`, `com.unity.netcode.gameobjects 3.2.1`, `com.unity.transport 6.7.0`.
- Transitive vendor prerequisites: `com.unity.netcode 7.2.0`, `com.unity.entities 6.7.0` (zero project ECS authored), `com.unity.mathematics 1.4.0`, `com.unity.modules.hierarchy 1.0.0`, `com.unity.scriptablebuildpipeline 4.0.3`.
- Excluded: Relay, Lobby, Matchmaker, Multiplayer Services SDK, paid/third-party assets, cloud CI/hosting.

## 4. Platform Matrix (4 Separate Criteria)
| Criterion | Status | Evidence |
|---|---|---|
| macOS ARM64 Build | **PASS** | `Game/Builds/macOS/IronFrontier.app` (`arm64`, Mono, Metal, Dev, `v0.05`, `191M`, `0` errors/warnings) |
| macOS ARM64 Runtime | **PASS** | Final-binary `Bootstrap → EnvironmentTest` (`720p`/`1080p`), `FoundationTest` smoke, final-binary `6/6` standalone 3-/4-process `NetworkTest` scenarios incl. `300 s` soak |
| Windows x64 Build | **BLOCKED** | `windows-mono` module not installed (`421 MB` dl / `1,059 MB` installed); build script exits `3` (`BLOCKED:`). Windows remains a primary target platform. |
| Windows x64 Runtime | **BLOCKED** | No Windows x64 host/VM available |

## 5. Final Regression Test Results
- **EditMode:** **`42/42`** passed (`0` fail, `0` skip, `0` inconclusive, `0.261 s`, `Game/Logs/if005/if005-editmode.xml`).
- **PlayMode:** **`49/49`** passed (`0` fail, `0` skip, `0` inconclusive, `8.236 s`, `Game/Logs/if005/if005-playmode.xml`).
- **Total:** **`91/91` PASS** (IF-001: 6 → IF-002: 25 → IF-003: 59 → IF-004: 82 → IF-005: 91; zero regressions or disabled tests). *(Historical before-fix near-contact regression preserved at `if005-coll-before-editmode.xml`, `40/41`.)*
- **Idempotency:** `NetworkTestSetup.ConfigureAndVerify` × 2 reported `no changes` across all scenes/prefabs and `changed=False` on `TerrainData`, `0` CS errors/warnings.
- **Owner & architect sign-off:** Original owner playtest `18/19` preserved + subsequent owner confirmation of corrected near-contact behavior; independent architect approved `IronFrontier-v0.05-ArchitectReview.zip` (`405` files, SHA-256 `59775fe4f62a51e59e45317a9cdc47c0e02889e5a6ff2e7fcfd2606676d583e5`).

## 6. Final-Binary Multiplayer Evidence (Separate macOS Processes on `127.0.0.1:7777`)
- **`3player-soak` (`300 s`, `60 FPS` cap, `960×540`):** **PASS** — synchronized `2026-12-25T16:49:42Z` → `16:54:42Z`, all `rc=0`, all 3 `done-*.json` (`ok:true`), `17,938–17,946` frames (`truncated=False`), `59.79–59.81 FPS` (`16.717–16.724 ms`, P99 `17.464–17.490 ms`, 1% low `54.78–54.95 FPS`), `60.00 Hz` server tick/pub, `28.21–28.51 Hz` cmd tx, `50 ms` client RTT, **`0.0000 m`** max authoritative & presentation overlap, `0` disconnects, `0` unhandled errors, WorkingSet `432.9–450.1 MiB`, RSS settled `432.8 / 449.7 / 450.0 MiB`.
- **`collision-3way`:** **PASS** — all `rc=0`, `3/3`, `0.0000 m` max auth & vis overlap, `59.68–59.72 FPS`, `59.95 Hz` tick, `disc=0`, `0` errors.
- **`rogue-and-invalid-rpc`:** **PASS** — all `rc=0`, **`506` rejections matched on all 3 peers** (`12` unauth, `6` nanInf, `4` range, `347` stale, `137` rate-limited), `0.0000 m` overlap, `disc=0`, `0` errors.
- **`disconnect-reconnect`:** **PASS** — all `rc=0`, Host `peerDisconnectEvents=2`, both clients `reconnectEvents=1`, both `reconnect-done-*.json` and all 3 `done-*.json` present, `3/3` restored, `0.0000 m` overlap, `0` errors.
- **`host-shutdown`:** **PASS** — all `rc=0` (`host`, `client1`, `client2`), Host `3/3` before exit, both clients `Disconnected` (`disc=1`, `ClosedByRemote`, `0` errors), port `7777` verified free.
- **`4th-client-rejected`:** **PASS** — all `rc=0` (incl. `client3`), `"Session full (max 3 players)."` logged, Host `disc=1`, `client1`/`client2` `disc=0`, `3/3` uninterrupted, `0` errors.

*(Historical note: pre-collision-fix `v0.05` `300 s` soak is superseded by the final-binary soak above.)*

## 7. Final Performance Baseline (Apple M4 Mac mini, 16 GiB, macOS 27.2, Metal)
- **Final-binary offline `EnvironmentTest` (`1280×720`, `benchmark-final/`):** **`959.86 FPS`** (`1.042 ms`, P99 `1.536 ms`, 1% low `367.51 FPS`, `468.53 m`, `8` wp, `1` lap, `57,863` untruncated frames, `185` draw / `69,994` tris, `175.7 MiB` alloc; **`+0.12%` vs `v0.04`**). *(Retained prior `v0.05` `benchmark/`: `962.85 FPS`.)*
- **Final-binary offline `EnvironmentTest` (`1920×1080`, `benchmark-final/`):** **`453.30 FPS`** (`2.206 ms`, P99 `2.580 ms`, 1% low `357.29 FPS`, `467.77 m`, `8` wp, `1` lap, `27,209` untruncated frames, `185` draw / `69,992` tris, `164.3 MiB` alloc; **`+0.70%` vs `v0.04`**). *(Retained prior `v0.05` `benchmark/`: `450.43 FPS`.)*
- **Final-binary 3-process `NetworkTest` soak (`960×540`, `60 FPS` cap):** `59.79–59.81 FPS`, P99 `17.464–17.490 ms`, 1% low `54.78–54.95 FPS`, WorkingSet `432.9–450.1 MiB`, Unity Alloc `155.1–159.2 MiB`.
*(Hardware reference note: Apple M4 is a development workstation baseline, not a minimum-spec guarantee for target PCs.)*

## 8. Technical Limitations & Deferred Requirements
- Loopback-only (`127.0.0.1`); zero LAN, WAN, packet-loss, jitter, NAT traversal, Relay, Lobby, or dedicated server validation.
- No `5v5` (`10`-player) bandwidth/CPU/tick profiling yet.
- No client-side prediction, server reconciliation, lag compensation, or rollback.
- Placeholder kinematic vehicle physics only (no suspension, mass-based ramming, traction, turret, barrel elevation, ballistics, damage, AI, audio, or VFX).
- Placeholder primitive geometry & temporary OBB collision geometry (production tank rig/pivots & collision deferred).
- Diagnostic CLI flags (`SubmitRawCommandForTest`, `-ironfrontier-net-probe-*`) exist only in Editor/Development builds (`#if UNITY_EDITOR || DEVELOPMENT_BUILD`).
- Player-host authority is not cheat-proof against a malicious host; dedicated hosting is a later architectural decision.
- Windows `x64` build & runtime deferred (`BLOCKED`).

## 9. Known Risks
- **Disk headroom:** `19Gi` free on `/System/Volumes/Data` (`90%` used); unused `WebGLSupport` holds `6.5G`. Monitor closely before importing Phase 2 PBR/mesh assets or installing `windows-mono` (`~1.0 GiB` installed + build overhead).
- **Unity `6000.7.1f1` patch notes:** Known Burst/MPPM (`UUM-163863`), Mono `.NET Framework` (`UUM-167274`), and `XDG_CACHE_HOME` CLI workaround (ADR-007) remain documented in `docs/SETUP.md`.
- **NGO/Entities runtime footprint:** Transitive `com.unity.entities 6.7.0` adds `~35 MiB` allocated memory and `~11M` `.app` size (accepted in ADR-010).
- **Standalone macOS benchmark path resolution:** Relative `-ironfrontier-benchmark-output` resolves relative to `Game/Builds/macOS/`; use absolute paths in scripts and manual invocations.

## 10. Phase 2 Entry Criteria
1. Phase 1 checkpoint tag `v0.05` exists cleanly on `main` *(completed at closeout)*.
2. Separate Phase 2 blueprint authored and approved by architect and product owner (realistic tracked vehicle handling, suspension, independent turret/barrel, art/rigging/audio budgets, and milestone breakdown).
3. Asset licensing & provenance registered in `templates/ASSET_REGISTER.csv` before downloading or importing any external mesh/texture/audio.
4. Storage plan confirmed (`≥15 GiB` preferred, `≥8 GiB` hard floor) before Phase 2 assets or optional `windows-mono` installation.
5. Explicit owner decision on Windows `x64` scheduling (`windows-mono` install + Windows runtime host, or continued deferral).
