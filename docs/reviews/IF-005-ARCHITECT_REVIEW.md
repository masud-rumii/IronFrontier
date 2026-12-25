# IronFrontier — IF-005 / v0.05 Independent Architect Review Record

Date: 2026-12-25 | Base checkpoint: `main` @ `7940a9dab9d184a20d5f90eb0d0f6cc2adbf2723` (tag `v0.04`) | Closeout tag: `v0.05` (local annotated tag, no remote/push) | Unity: `6000.7.1f1` (`arm64`, Metal, standard Mono) | Host: Apple M4 Mac mini (`Mac16,10`), `16 GiB`, macOS `27.2` (`26B118`) | Status: **accepted (macOS ARM64 & localhost loopback scope; Windows deferred/`BLOCKED`)**

## 1. Historical Pre-Closeout Review Summary (Superseded Counts Preserved for Audit)
- Reviewed archive: `IronFrontier-v0.05-ArchitectReview.zip` (`405` files, SHA-256 `59775fe4f62a51e59e45317a9cdc47c0e02889e5a6ff2e7fcfd2606676d583e5`).
- Initial IF-005 verification: `40/40` EditMode + `49/49` PlayMode (`89/89` PASS), pre-fix `300 s` `3player-soak` (`2026-12-25T13:50:20Z` → `13:55:20Z`, `17,929–17,931` frames, `59.76–59.77 FPS`, `60.00 Hz` tick, `50 ms` RTT, `0.0000 m` overlap, `0` errors), retained prior `EnvironmentTest` benchmarks (`720p`: `962.85 FPS`, `1080p`: `450.43 FPS`).
- Defects resolved prior to review: (1) `BootstrapSceneTransition` `runInBackground = true` strictly for NetworkTest CLI launches; (2) deferred `ReconnectAsClient()` `StartClient()` until `!IsListening && !ShutdownInProgress`; (3) UTF-8 no-BOM & `0f` rates when `!_metricsStarted`; (4) three near-contact collision defects in `VehicleKinematicSimulator.cs` after owner `18/19` playtest (`if005-coll-before-editmode.xml`: `40/41` → `41/41` EditMode + `49/49` PlayMode = `90/90`).
- Original owner manual playtest: **`18/19` PASS** (`5/5` connection/ownership, `4/5` movement/collisions — failed safe reversing/turning near other tanks, `5/5` session reliability, `4/4` existing functionality).

## 2. Final Closeout & Approval Addendum (2026-12-25)
- **Independent architect decision:** Approved shared vehicle simulation, three-player macOS loopback multiplayer, authoritative collision handling, near-contact corrections, host/remote presentation interpolation, connection lifecycle, ownership/command validation, package configuration (`46`/`64`, `0` mismatches), native ARM64 macOS build, automation scripts, and final Phase 1 closeout for the macOS ARM64 loopback scope. Requested test-harness hardening and final-binary `300 s` soak + offline benchmarks before tagging `v0.05`.
- **Owner confirmation:** Product owner tested the corrected near-contact build and confirmed satisfactory behavior (original `18/19` manual test record preserved).
- **Test-harness hardening applied:**
  - `NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown` ensures all peers (except Host in `host-shutdown`) wait in `CliPhase.WaitingForPeersDone` for all `done-*.json` signals before tearing down.
  - `scripts/run_if005_net_smoke.sh` adds `-ironfrontier-net-quit-on-disconnect` to `client3`, checks exit code `0` on every launched process (incl. `host-shutdown` and `4th-client-rejected`), validates strict JSON schema/types/finiteness, verifies `done-*.json`, and enforces scenario-specific expected disconnect counts.
  - Added `NetworkSession_ShouldWaitForAllPeersBeforeShutdown_OnlyExemptsHostInHostShutdown`.
- **Final-binary closeout evidence (superseding pre-fix soak):**
  - Idempotency: **PASS** (`0` CS errors/warnings, all scenes/prefab `no changes`, `changed=False`).
  - Automated tests: **`42/42` EditMode (`0.261 s`) + `49/49` PlayMode (`8.236 s`) = `91/91` PASS** (`0` fail/skip/inconclusive).
  - macOS ARM64 build: **PASS** (`191M`, `0` warn/err).
  - Standalone `6/6` scenarios (all `rc=0`, strict schema/barrier checks):
    - `collision-3way`: **PASS** (`0.0000 m` overlap, `59.68–59.72 FPS`, `59.95 Hz` tick, `disc=0`, `0` errs).
    - `rogue-and-invalid-rpc`: **PASS** (`506` rejections matched on all 3 peers: `12` unauth, `6` nanInf, `4` range, `347` stale, `137` rate-limited; `0.0000 m` overlap, `disc=0`, `0` errs).
    - `disconnect-reconnect`: **PASS** (Host `disc=2`, clients `reconn=1` & `disc=0`, `3/3` restored, `0.0000 m` overlap, `0` errs).
    - `host-shutdown`: **PASS** (`host`/`client1`/`client2` `rc=0`, clients `Disconnected`, `ClosedByRemote`, port `7777` free, `0` errs).
    - `4th-client-rejected`: **PASS** (`client3` `rc=0`, `"Session full (max 3 players)."`, Host `disc=1`, `client1`/`client2` `disc=0`, `3/3` uninterrupted, `0` errs).
    - `3player-soak` (`300 s`, `2026-12-25T16:49:42Z` → `16:54:42Z`): **PASS** (`17,938–17,946` untruncated frames, `59.79–59.81 FPS`, `60.00 Hz` tick/pub, `50 ms` client RTT, `0.0000 m` max overlap, `0` disconnects, `0` errs).
  - Final offline `EnvironmentTest` benchmarks (`benchmark-final/`): `720p` **`959.86 FPS`** (`+0.12%` vs `v0.04`), `1080p` **`453.30 FPS`** (`+0.70%` vs `v0.04`).
  - Accepted ADRs: **ADR-002**, **ADR-003**, **ADR-011** (joining ADR-001, ADR-004–ADR-010).
- **Explicit non-claims:** Windows `x64` build & runtime remain deferred/`BLOCKED` (still a primary target platform). Does **not** claim cross-platform runtime acceptance, LAN/WAN readiness, production `5v5` readiness, production anti-cheat readiness, or final tank physics.
