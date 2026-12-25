# IronFrontier — IF-004 / v0.04 Independent Architect Review Package

Date: 2026-12-25 | Base checkpoint: `main` @ `2c7f2129ca5541ebc426ffc79e17e4f45bb17a80` (tag `v0.03`) | Unity: `6000.7.1f1` (`arm64`, Metal, standard Mono) | Host: Apple M4 Mac mini (`Mac16,10`), `16 GiB`, macOS `27.2` (`26B118`) | Status: **owner correction acceptance `16/16` PASS; pending independent architect approval (no commit/tag created)**

## 1. Confirmed Owner Playtest Defects, Root Causes & Corrections

### Defect 1: Vehicles drove through and overlapped each other
- **Root causes:**
  1. `NetworkPlaceholderTank.prefab` was built with `withCollider: false` on all primitive children (zero colliders).
  2. `NetworkVehicleAuthority.obstacleMask` was `1 << 9` (`Environment`), excluding layer `10` (`PlayerPlaceholder`).
  3. `VehicleKinematicSimulator` had no dynamic vehicle-to-vehicle obstacle check.
  4. `simulationConfig` footprint (`1.55 × 2.25 m`) was smaller than the visual tracks (`±1.725 × ±2.55 m`).
- **Correction:**
  - Added `VehicleFootprint.cs` (`IronFrontier.Runtime.Simulation`, zero external dependencies) implementing exact 2D XZ SAT OBB overlap + vertical extent filtering.
  - Integrated dynamic vehicle collision directly into `VehicleKinematicSimulator.Step(...)` (shared by offline & online; sub-steps `≤ 0.12 m`, 6-iter binary search for flush stopping, gentle tangent slide, rotational collision check, and initial-penetration recovery allowing moves/rotations that strictly reduce overlap).
  - Centralized server `60 Hz` `NetworkTickSystem.Tick` stepping inside `NetworkSessionController.OnServerNetworkTick`, sorting active vehicles by ascending `NetworkObjectId` and updating each vehicle's authoritative footprint immediately after its step before stepping the next vehicle.
  - Updated `NetworkPlaceholderTank.prefab` footprint to `1.75 × 2.55 m`.
  - Validated spawns (`SelectSafeSpawnPosition`) against occupied authoritative vehicle footprints and static `Environment` colliders; despawn/disconnect immediately clears vehicles from active collision consideration.

### Defect 2: Subtle Host movement jitter / lag
- **Root causes:**
  1. `NetworkVehicleAuthority.LateUpdate` snapped root `transform` directly to discrete `60 Hz` ticks while rendering at `120–1,650+ FPS` (leaving Host visually frozen on **`50%` of frames at `120 FPS`** and **`96.4%` uncapped**).
  2. Host routed its own input through `SubmitCommandServerRpc` at `30 Hz` (`33.3 ms` quantization delay).
  3. `NetworkVehicleAuthority` and `ThirdPersonOrbitCamera` shared execution order `0`, and parent root movement could drag child `CameraTarget` forward mid-frame before `LateUpdate`.
- **Correction:**
  - Strictly separated authoritative root `transform` (server ticks on Host; latest received snapshot on remote Client) from interpolated `visualModel` + `cameraTarget` presentation.
  - Host interpolates `visualModel` + `cameraTarget` between previous and current authoritative `60 Hz` ticks (`alpha = clamp01((now - _lastAuthTickTime) / fixedDt)` — `≤ 16.67 ms`, zero remote snapshot buffering, zero extrapolation overshoot) and pins presentation children inside `ApplyAuthoritativePose` to prevent mid-frame jumps.
  - Host (`IsServer && IsOwner`) submits commands directly into `ProcessServerCommand(...)` using the exact same `VehicleCommandValidator` (zero RPC round trip), sending immediately on input change + `30 Hz` heartbeat.
  - Remote clients retain `SnapshotInterpolator` (`100 ms` delay) and `Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone, Delivery = RpcDelivery.Unreliable)`.
  - Explicit script execution order: `[DefaultExecutionOrder(-10)]` on `NetworkVehicleAuthority` / `TerrainPlaceholderTarget`, `[DefaultExecutionOrder(100)]` on `ThirdPersonOrbitCamera`.

### Diagnostics, Sub-step Precision & Minor Presentation Fixes
- Replaced `NetworkSessionController`'s `16,384`-sample cap with `131,072` preallocated samples, independent `totalFrameCount`, `samplesTruncated`, `min`/`max`/`p99`/`1% low`, `averageFps = totalFrameCount / duration`, overlap reporting, `-ironfrontier-net-target-fps`, and `-ironfrontier-net-trace`.
- Fixed `EnvironmentBenchmarkRunner.SampleCounters()` to ignore transient async `0` readings from `ProfilerRecorder` (reports `-1` + `*Available: false` if never validly captured). Fixed `720p` draw/tri counters (`185` / `69,994` across `56,675` valid samples).
- Fixed `TerrainPlaceholderTarget.SimulateStep` and `VehicleKinematicSimulator.MoveWithStaticObstacleSweep` epsilon (`0.0001f → 1e-6f`) caught when headless PlayMode ran `28,884` frames in `1.50 s` (`19,255 FPS`).
- Updated `EnvironmentTest` HUD version label to `IronFrontier v0.04`.
- Fixed `ThirdPersonOrbitCamera` connecting-state fallback so `cameraTarget == null && !_pivotInitialized` preserves the scene overview pose `(0, 14, -24)` instead of collapsing near `(0, 0.04, -0.09)` (restored corrupted saved camera pose in `NetworkTest.unity`).

## 2. Owner Acceptance (`16/16` PASS) & Final Collision Investigation (2026-12-25)
- **Owner correction acceptance:** **`16/16` PASS** (Vehicle collision `6/6`, Movement smoothness `6/6`, Regression checks `4/4`). Original hull overlap and Host movement jitter issues confirmed resolved.
- **Visual vs footprint clearance (retained):** Tracks `±1.725 × ±2.55 m` (`r = 3.079 m`), `Hull` `±1.20 × ±2.40 m` (`r = 2.683 m`), authoritative `VehicleFootprint` `±1.75 × ±2.55 m` (`r = 3.093 m`), `collisionSkin = 0.08 m` → `0.08 m` end-to-end / corner gap, `0.13 m` side-by-side track gap, `1.18 m` hull-to-hull gap.
- **Corner rotation / needing to reverse:**
  - *Legitimate geometry:* Flush nose-to-nose (`z = 5.18 m`, `gap = 0.08 m`) swings a corner `+0.030 m` (`±1°`) or `+0.015 m` (`±0.5°`) into the neighbor's footprint because `r = 3.093 m > 2.55 m`; perpendicular moves project to zero slide. Reversing clears the arc — retained as intentional authoritative safety.
  - *Localized false-positive fixed:* 5,000-case randomized SAT audit found `0` missed half-slides, `0` deep hysteresis blocks, and `15` near-tangency corner grazes (e.g., `yaw = 2°`, `(1.8825, 2.0, 5.1722)`, `ov0 = 0.00476 m → ov1 = 0.00444 m`, delta `0.00031 m`, `phys = 0.0 m`) rejected by old `0.0005f` (`0.5 mm`) hysteresis. Lowered the three escape comparisons in `VehicleKinematicSimulator.cs` to `SeparationProgressEpsilon = 0.00001f` (`0.01 mm`) → `15 → 0` false rejections, `0` physical violations; `collisionSkin` and dimensions untouched.
- **New regression test:** `VehicleFootprintCollision_AllowsRotationAndEscapeAwayFromNearContactCorners` (`EditMode`, `PASS`).

## 3. Verification Summary
- **Compilation & idempotency:** `if004-corr-setup2.log` & `if004-corr-idempotency2.log` — `0` CS errors/warnings; 2nd run all scenes/prefab `(no changes)`.
- **EditMode (fresh final):** `if004-coll-editmode.xml` — **`36/36` passed** (`0` fail, `0` skip, `0` inconclusive, `0.278 s`). *(Previous correction run: `if004-final-editmode.xml`, `35/35`.)*
- **PlayMode (fresh final):** `if004-coll-playmode.xml` — **`45/45` passed** (`0` fail, `0` skip, `0` inconclusive, `8.165 s`). *(Previous correction run: `if004-final-playmode.xml`, `45/45`.)*
- **Total automated tests:** **`81/81` PASS** (`25` IF-001/002/003 EditMode + `11` IF-004 EditMode; `34` IF-001/002/003 PlayMode + `11` IF-004 PlayMode).
- **macOS ARM64 build (fresh final):** `if004-coll-build-macos.log` — `Result: Success`, `0` CS errors/warnings, `Mach-O 64-bit executable arm64`, `199,966,041 B` (`191M`).
- **Packages:** `64` locked packages (`com.unity.netcode.gameobjects 3.2.1` + `com.unity.transport 6.7.0` + transitive `com.unity.netcode 7.2.0` / `com.unity.entities 6.7.0`; `0` Relay/Lobby/Matchmaker/Services SDK; `0` authored ECS).
- **Preserved unchanged vs `v0.03`:** `PlaceholderTestTarget.cs`, `FoundationTest.unity`, `Bootstrap.unity` (empty diffs).
- **Host smoothness traces (`samplesTruncated = false`):**
  - Solo `60 FPS`: `269` frames, `59.76 FPS`, `59.98 Hz` tick, `vis` moved `232/233`.
  - Solo `120 FPS`: `537` frames, `119.32 FPS`, `59.99 Hz` tick, `auth` frozen `232/466` (`50%`) vs **`vis` moved `466/466` (`100%`, median `0.0400 m`)**.
  - Solo Uncapped: `7,441` frames, `1,653.49 FPS`, `60.00 Hz` tick, `auth` frozen `6,241/6,476` (`96.4%`) vs **`vis` moved `6,475/6,476` (`99.98%`, median `0.0025 m`)**.
  - Dual Host (`2/2`, `Input: Unfocused`, `120 FPS`): `2,206` frames, `119.23 FPS`, `60.05 Hz` tick, `auth` frozen `1,095/2,205` (`49.7%`) vs **`vis` moved `2,205/2,205` (`100%`, median `0.0115 m`)**, **`0.0 m` authoritative & presentation overlap**, olive Host + slate-blue Client side-by-side (`after-collision-host.png`).
- **Offline `EnvironmentTest` benchmarks (`v0.03` → initial `v0.04` → final `v0.04`):**
  - `720p`: `982.63` → `953.15` → **`958.74 FPS`** (`-2.43%` vs `v0.03`), `185` draw / `69,994` tris (`56,675` valid samples), `468.06 m`, `8` wp, `1` lap, `samplesTruncated=false`.
  - `1080p`: `453.28` → `452.64` → **`450.15 FPS`** (`-0.69%` vs `v0.03`), `185` draw / `69,992` tris (`23,639` valid samples), `468.15 m`, `8` wp, `1` lap, `samplesTruncated=false`.
- **Storage & Git hygiene:** `20Gi` free on `/System/Volumes/Data` (`156Gi / 228Gi`, `89%`); workspace `2.2G` (`Game/Assets` `3.1M`, `Game/Library` `1.9G`, `PackageCache` `725M`, `Game/Builds` `192M`, `Game/Logs` `39M`); `0` missing Unity `.meta` files; `HEAD` remains `2c7f212` (`v0.03`), zero remotes, no commit/tag/push.

## 3. Git Diff Summary vs `v0.03`
24 tracked files modified (`+371 / -560` lines) plus new IF-004 directories (`Runtime/Simulation/`, `Runtime/Networking/`, `Prefabs/`), `NetworkTest.unity`, `NetworkTestSetup.cs`, `NetworkStatusHud.cs`, `UnityTerrainEnvironmentProbe.cs`, `EnvNetworkGround.mat`, NGO/Entities generated config assets (`DefaultNetworkPrefabs.asset`, `NetcodeConfig.asset`, `ProjectSettings/{EntitiesClientSettings,NetCodeClientAndServerSettings,NetCodeServerSettings}.asset`), `SharedSimulationAndValidationTests.cs`, `NetworkFoundationPlayModeTests.cs`, `docs/NETWORKING.md`, `docs/releases/IF-004.md`, and `ARCHITECT_REVIEW.md`.

## 4. Honest Limitations & Pending Items
- **Windows `x64` build & runtime:** **`BLOCKED`** (`windows-mono` module not installed; deferred).
- **Independent architect final approval:** **Pending** (owner correction acceptance `16/16` PASS recorded).
- **Before-fix screenshots note:** Owner's overlapping-hulls screenshot is the primary before-fix visual defect reference; automated before-fix CLI captures reproduced the connecting-camera collapse (`before-collision-client.png`) and the `16,384`-sample cap (`before-overlap-live-host.png`), while simultaneous launch hit a macOS `Unloading 7 Unused Serialized files` startup stall (`before-overlap-host.json`, `before-hull-overlap-client.json`, `paired-client.log`).
- **Deferred features:** Client-side prediction/reconciliation, lag compensation, ramming/pushing/damage physics, WAN/internet multiplayer testing.

## 5. Included Evidence Paths in Archive
- `Game/Logs/if004-corr-setup2.log`, `if004-corr-idempotency2.log`, `if004-coll-editmode.xml`, `if004-coll-playmode.xml`, `if004-coll-build-macos.log`, `if004-final-editmode.xml`, `if004-final-playmode.xml`, `if004-final-build-macos.log`
- `Game/Logs/if004-nettest/{host,client}-metrics.json`, `{host,client}-view.png` (initial IF-004 baseline)
- `Game/Logs/if004-repro/before-collision-client.png`, `before-overlap-live-host.{png,json}` (reproduction evidence)
- `Game/Logs/if004-final-nettest/solo-host-{60fps,120fps,uncapped}.{json,csv}`, `after-collision-host.{json,png,csv}`, `dual-client.{json,png}` (after-fix evidence)
- `Game/Logs/if004-final-benchmark/*.{json,csv,png}` (final `720p` and `1080p` benchmarks)

## 6. Closeout Addendum (2026-12-25 — Architect Approved, macOS Loopback Scope)
- **Independent architect decision:** Approved `IronFrontier-v0.04-ArchitectReview.zip` (SHA-256 `9eb495782d928d643cf161a1567e7ec33f9dea42319e8b42566a8557fa2c1b90`) across shared simulation architecture, local/network authority, authoritative vehicle collision, near-contact corner escape correction, host presentation interpolation, remote snapshot interpolation, command validation, package configuration, owner acceptance (`16/16`), recorded `81/81` tests, archive integrity, and native ARM64 macOS build.
- **ADR-010:** Accepted (2026-12-25, macOS loopback scope).
- **Targeted spawn safety closeout (`NetworkSessionController.cs`):** Replaced `SelectSafeSpawnPosition` with `TrySelectSafeSpawnPosition(int preferredSlot, out Vector3 spawnPosition, out float yawDegrees)` so exhausted, null, or empty spawn configurations return `false` safely without throwing or falling back to an occupied position; `HandleConnectionApproval` rejects connections with `Approved = false`, `CreatePlayerObject = false`, `Pending = false`, and `Reason = "No clear spawn position available."` (leaving `_nextSpawnIndex` unchanged on rejection). Added regression test `NetworkTest_SpawnExhaustion_RejectsApprovalAndHandlesMissingSpawnConfig`.
- **Client diagnostics limitation recorded:** `Game/Logs/if004-final-nettest/dual-client.json` reported `Connecting`, `0` players, `0` spawned vehicles, and `0` measured frames; it is **not** a valid connected-client performance measurement (earlier initial-IF-004 `if004-nettest/client-metrics.json` predated post-playtest corrections). Complete connected host + client performance measurement across all processes is carried forward as a **mandatory IF-005 requirement**.
- **Final closeout verification:**
  - Idempotency (`if004-closeout-idempotency.log`): **PASS** (`0` CS errors/warnings; `Bootstrap`, `EnvironmentTest`, `NetworkPlaceholderTank`, `NetworkTest` all `(no changes)`; `TerrainData` `changed=False`).
  - EditMode (`if004-closeout-editmode.xml`): **PASS**, **`36/36`** (`0` fail, `0` skip, `0` inconclusive, `0.238 s`).
  - PlayMode (`if004-closeout-playmode.xml`): **PASS**, **`46/46`** (`0` fail, `0` skip, `0` inconclusive, `8.166 s`).
  - Total automated tests: **`82/82` PASS** (all 81 prior tests preserved + `NetworkTest_SpawnExhaustion_RejectsApprovalAndHandlesMissingSpawnConfig`).
  - macOS ARM64 build (`if004-closeout-build-macos.log`): **PASS**, `Mach-O 64-bit executable arm64`, `200,494,321 B` (`191M`), `7.99 s`, `0` errors, `0` warnings.
  - Hygiene: `manifest=46`, `lock=64`, `0` mismatches; `0` missing `.meta`; `PlaceholderTestTarget.cs`, `FoundationTest.unity`, and `Bootstrap.unity` empty diff vs `v0.03`; Git exclusions verified; disk free `20Gi` on `/System/Volumes/Data` (`156Gi / 228Gi`, `89%`).
- **Authorized local Git checkpoint:** Commit `feat: implement IronFrontier v0.04 shared simulation and multiplayer foundation (IF-004)` and annotated tag `v0.04` on `main` (no remote, no push).
- **Outstanding limitations carried forward:** Windows build/runtime verification (`BLOCKED`), complete dual-process / three-process connected performance measurement, three-player verification, no WAN validation, no client prediction/reconciliation, temporary vehicle physics, and deferred final production collision geometry.
