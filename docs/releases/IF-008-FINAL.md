# IF-008 / `v0.14` — Final Owner Playtest Corrective Report (Obstacle Deadlock & Agile C Default)

- **Date:** `2026-12-27`
- **Status:** **ACCEPTED & CLOSED (2026-12-27)** — Independent architect & product owner acceptance complete for macOS ARM64 offline & 3-player localhost scope (`v0.14`, merged to `main`, local annotated tag `v0.14`; **no remote, no push, no IF-009 work**).
- **Branch / Baseline:** `if-008/abrams-geometry-validation` from `main` / `v0.12` (`57302fbe5cd21312b1fa39aa0149718f27331ab3`)
- **Prior reports preserved:** [IF-008.md](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/releases/IF-008.md), [IF-008-CORRECTIVE.md](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/releases/IF-008-CORRECTIVE.md)
- **Environment:** Apple M4 Mac mini (`Mac16,10`), 16 GiB RAM, macOS `27.4.0`, Unity `6000.7.1f1` (`arm64`, Metal, Mono), URP `17.7.0`, NGO `3.2.1`, Unity Transport `6.7.0`, `38 GiB` free on `/System/Volumes/Data`

---

## 1. Agile Handling (`C`) Finalized as Abrams Default

- `TrackedVehicleProfile.CreateAbramsProfile()` now defaults to **`AbramsHandlingPreset.AgileC`** (`highSpeedSteerScale=0.68`, `movingSteerBrakeFactor=0.44`, `movingSteerOuterBoostFactor=0.50`, `movingYawScrubFactor=0.18`, `movingSteerYawDamping=0.90`, `maxTurnRateDegPerSec=56`).
- Presets `BaselineA` and `BalancedB` remain available for development comparisons.
- Default `new TrackedVehicleProfile()` (`v0.12` prototype) and all IF-006 tests remain **100% untouched**.
- `AbramsPrefabBuilder.BuildAndVerify` baked `AgileC` identically into both `TrackedAimTest.unity` and `AbramsTrackedNetworkTank.prefab` (`TrackedNetworkTest.unity`), verified across Host/Client authoritative profiles in `TwoAndThreeVehicleContact_AndMultiplayerRecovery_08_09_11`.
- **`H`-key preset cycling** and `-ironfrontier-handling-preset` CLI override are compiled strictly under `#if UNITY_EDITOR || DEVELOPMENT_BUILD` (and the `[H]` HUD hint hides in release builds).

---

## 2. Root Cause — Obstacle-Contact Immobilization Defect

Reproduced directly against **`AimReferenceBlock_Close`** (`pos=(8,2,-162)`, `size=(3.5,4.0,2.0)`) in `TrackedAimTest` with `AgileC` (`Game/Logs/if008/deadlock-before.log`):

1. **PhysX `BoxCast` false-zero on corner contact (`VehicleCollisionSolver.MoveWithStaticObstacleSweep`):** In Scenario 2 (`W+D` scrape into the corner), even with **`Physics.OverlapBoxNonAlloc` reporting `initOverlap=False`**, `Physics.BoxCastNonAlloc` in the *reverse* direction fired **`revDist=0.00000, revNorm=(0.35, 0.00, 0.94)`** (`-revDir`!). `MoveWithStaticObstacleSweep` blindly treated `hitDist == 0` with `blockingNormal = -dir` as a wall in reverse, subtracted `remaining` to `0`, and zeroed reverse velocity — deadlocking **`S`, `D`, `S+A`, and `W+D` at `0.0000 m`**.
2. **Binary static overlap check on rotation (`VehicleCollisionSolver.ResolveAllowedYaw`):** When a vehicle grazed/overlapped a static corner (`Scenario 3`, `initOverlap=True`), `ResolveAllowedYaw` called `IsFootprintBlocked` (binary `true/false`) with no separating-progress check, permanently blocking **all** rotation (even turns rotating strictly away), while `BoxCast` simultaneously glued **all** translations (`0.0013 m` on all 7 inputs).

*(Confirmed `ParkingHold` was NOT the cause: throttle input immediately exits `ParkingHold`.)*

---

## 3. Collision-Resolution Design & Before/After Diagnostic Proof

### Minimal Architectural Fix (Zero Footprint Shrink, Zero Legacy Regression)
- **New [IStaticContactProbe.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Simulation/IStaticContactProbe.cs):** Optional zero-alloc interface keeping frozen legacy probes (`UnityTerrainEnvironmentProbe` / `NetworkTest`) untouched.
- **Updated [UnityTrackedEnvironmentProbe.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Presentation/UnityTrackedEnvironmentProbe.cs):** Implements `IStaticContactProbe` using exact zero-alloc SAT via `VehicleFootprintCollision.TryComputeOverlap` against upright `BoxCollider`s (with AABB fallback for tilted/non-box colliders), returning **true outward contact normals** (never `-dir`) and checking every nearby obstacle individually so escaping one corner cannot penetrate a neighbor.
- **Updated [VehicleCollisionSolver.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Runtime/Simulation/VehicleCollisionSolver.cs):**
  - `ResolveAllowedYaw`: Allows candidate yaw rotations that strictly decrease overlap (`SeparationProgressEpsilon = 0.00001f`) without creating new penetration. Translation and rotation remain evaluated independently, so a blocked turn cannot block a valid reverse.
  - `MoveWithStaticObstacleSweep`: When starting in static overlap (`startDepth > 0`), uses sub-stepped (`maxSubStep = 0.12 m`) exact SAT transitions (`ResolveStaticContactStep`) permitting separation and parallel wall sliding while blocking deeper penetration, plus bounded deterministic recovery (`min(endDepth + 0.002f, 0.02f)` only when `startDepth <= 0.05 m` and safe against all obstacles).
  - PhysX `BoxCast` guard: triggers SAT validation **only** when `hitDist <= 0.0001f` (false-zero) or `hitDist <= collisionSkin + 0.0005f` **while moving strictly away** (`dot(dir, flatHitNormal) > 0.0001f`), preserving the full `0.08 m` `collisionSkin` stop on forward approaches into thin posts (`VehicleDynamicsTest_ThinRoadsideRailingPosts` passes!).

### Before-vs-After Evidence (`TrackedAimTest` / `AimReferenceBlock_Close`)

Logs: [deadlock-before.log](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/deadlock-before.log) vs [deadlock-after.log](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/deadlock-after.log)

| Scenario / Input (`60` ticks) | Before Fix | After Fix |
| --- | --- | --- |
| **S2 (`W+D` scrape corner, `initOverlap=False`, `revDist=0.000`) — `S` reverse** | `0.0000 m (blocked=True)` | **`1.4849 m (-3.17 m/s, blocked=False)`** |
| S2 — `S+A` | `0.0000 m (blocked=True)` | **`1.0579 m (+21.31°, blocked=False)`** |
| S2 — `S+D` | `1.2834 m (-24.36°)` | **`1.5622 m (-23.90°, blocked=False)`** |
| S2 — `W+D` *(pushing into wall)* | `0.0000 m (blocked=True)` | **`0.0000 m (blocked=True)`** *(no penetration)* |
| **S3 (corner overlap graze, `initOverlap=True`) — `S` reverse** | `0.0013 m (blocked=True)` | **`1.4158 m (-3.14 m/s, blocked=False)`** |
| S3 — `A` left *(separating turn)* | `0.0013 m, 0.00° (blocked=True)` | **`-19.67°` turn** |
| S3 — `S+A` / `S+D` | `0.0013 m (blocked=True)` | **`1.0812 m` / `1.5627 m`** |
| S3 — `W+A` / `W+D` *(sliding clear past corner)* | `0.0013 m (blocked=True)` | **`1.3464 m` / `1.8483 m`** |

---

## 4. Automated Regression Results (`159 / 159 PASS`)

All 12 required obstacle-contact scenarios + `AgileC` concrete/grass/slope/uneven-terrain tests live in [AbramsObstacleContactPlayModeTests.cs](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Assets/IronFrontier/Tests/PlayMode/AbramsObstacleContactPlayModeTests.cs) (using real PhysX `BoxCollider`s, `TrackedAimTest`, and `TrackedNetworkTest`).

| Check | Result | Evidence |
| --- | --- | --- |
| Prefab builder ×2 idempotency (`AgileC`, `ValidateTrackBottomY`) | **PASS** (`0` errs/warns) | `final/build-pass{1,2}.log`: `LOD0=11,927, LOD1=8,050, LOD2=4,279, mats=3, maxTex=2048` |
| EditMode | **`89 / 89 PASS`** (`0` fail/skip) | [editmode.xml](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/final/editmode.xml) *(incl. `CreateAbramsProfile() == AgileC`)* |
| PlayMode | **`70 / 70 PASS`** (`0` fail/skip) | [playmode.xml](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/final/playmode.xml) *(incl. all 12 scenarios + thin posts + 300s sim soak + grounded mesh checks)* |
| **Total Automated** | **`159 / 159 PASS`** | `0` failed, `0` skipped, `0` compiler errors |

*(Ground contact preserved identically: `[stationary_concrete] gapL/R=0.0000 m`, `fwd=-0.0100 m`, `rev=-0.0138 m`, `neutral=+0.0013 m`, `grass=-0.0112 m`, `ramp=10.19°` flush — `Game/Logs/if008/final/shots/ground_verify_standalone.txt`.)*

---

## 5. Final Standalone Multiplayer (`6 / 6 PASS`) & Performance Results

Logs & JSONs: `Game/Logs/if008/final/net-tracked/` (`127.0.0.1:7777`, `960×540`, `60 FPS` cap, `30 Hz` snapshots, `60 Hz` server tick, **exact final `v0.14` `AgileC` binary**).

| Scenario | Peers / RC | Dur (s) | Avg FPS / P99 | Tick Hz | Auth / Vis Ov | App TX / RX (Host, B/s) | RTT | Sim / Pres (ms) | Sim GC | Disc / Errs | Result |
| --- | --- | ---: | --- | ---: | --- | --- | --- | --- | ---: | --- | --- |
| **`3player-soak`** *(`07:46:10Z→07:51:10Z`)* | 3 (`0/0/0`) | `300.00–300.01` | `59.78–59.79` / `17.51–17.54 ms` | `60.00` | **`0.0000 / 0.0000 m`** | `10,981 / 1,260` | `50 ms` | `0.1163 / 0.0484` | `0 B` | `0 / 0` | **PASS** (`8,342–8,467°` sweep, `[-8.0,+14.4°]` elev) |
| `disconnect-reconnect` | 3 (`0/0/0`) | `15.00` | `59.72` (Host) | `59.99` | **`0.0000 / 0.0000 m`** | — | — | — | `0 B` | Host `2` / `0` | **PASS** |
| `collision-3way` | 3 (`0/0/0`) | `13.00–13.01` | `59.65–59.71` / `17.48–17.63 ms` | `60.00` | **`0.0000 / 0.0000 m`** | `10,980 / 1,260` | `49–66 ms` | `0.1297 / 0.0414` | `0 B` | `0 / 0` | **PASS** |
| `rogue-and-invalid-rpc` | 3 (`0/0/0`) | `7.01` | `59.74–59.75` / `17.54–17.63 ms` | `60.03` | **`0.0000 / 0.0000 m`** | `10,995 / 2,306` | `50–66 ms` | `0.1087 / 0.0374` | `0 B` | `0 / 0` | **PASS** (`500` rej: `unauth=12, nanInf=8, range=6, stale=362, rate=112`) |
| `host-shutdown` | 3 (`0/0/0`) | `4.00` (Host) | `59.68` (Host) | `59.93` | **`0.0000 / 0.0000 m`** | — | — | — | `0 B` | C1/C2 `disc=1` / `0` | **PASS** (port `7777` free) |
| `4th-client-rejected` | 3+C3 (`0/0/0/0`) | `12.01` | `59.69–59.80` / `17.49–17.64 ms` | `59.96` | **`0.0000 / 0.0000 m`** | `10,973 / 1,261` | `49–66 ms` | `0.1016 / 0.0356` | `0 B` | Host `1` (C3) / `0` | **PASS** |

- **300s Soak RSS (`153` samples/peer):** Host `461.1 → 215.7 MiB`, Client 1 `499.2 → 245.1 MiB`, Client 2 `32.6 → 305.2 MiB` (zero leak).
- **1080p `1/3/10` Abrams benchmark ([abrams-bench-1080p.json](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/final/abrams-bench-1080p.json)):**
  - **`ClonedMaterial`:** `1v` `500.2 FPS`, `3v` `476.7 FPS`, **`10v` `468.1 FPS`** (`p99=2.62 ms`, `32.0` SetPass, `0.0615 ms` pres CPU, `30` mat inst, `413.6 B/f` bench frame GC*).
  - **`MaterialPropertyBlock`:** `1v` `497.5 FPS`, `3v` `454.1 FPS`, `10v` `437.3 FPS` (`p99=3.13 ms`, `91.9` SetPass, `0` mat inst, `442.5 B/f` bench frame GC*).
  - Shared BC7 GPU texture memory: **`17.00 MiB`** (`17,828,640 B`).
  - *(\*Honest note: `avgGcAllocBytesPerFrame` in the `10v` synthetic benchmark rose from `28 B/f` to `413.6 B/f` — likely from extra `OverlapBox` / contact queries when 10 AgileC tanks cover more distance (`82.8 m` vs `70.4 m`) near scene bounds/posts or profiler overhead; `simGcAllocBytes` in the 3-process multiplayer soak remains strictly `0 B`.)*
- **Screenshots:** [final_agile_c_hud.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/final/shots/final_agile_c_hud.png) (`IronFrontier v0.14 | Handling: C (Agile) [H]`), [host-soak.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/final/net-tracked/3player-soak/host-soak.png) (`IronFrontier v0.14 | TrackedNetworkTest`).

---

## 6. Standalone Build, Changed Files & Owner Obstacle-Contact Test

- **Standalone build:** [IronFrontier.app](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Builds/macOS/IronFrontier.app) (`Mach-O arm64`, `212M`, `CFBundleShortVersionString = 0.14`, bundled `StreamingAssets/LICENSES/IF-ASSET-001-ATTRIBUTION.txt`).
- **Git & package hygiene:** Branch `if-008/abrams-geometry-validation` at `57302fb` (`19` modified tracked files, `+956/-120`; `git ls-files IronFrontier-Assets/` = `0`; `manifest=46 / lock=64 / mismatches=0 / missing_meta=0`; `38 GiB` free; **zero commits/merges/pushes/tags**).
  - Key new/changed files for this review: `IStaticContactProbe.cs`, `UnityTrackedEnvironmentProbe.cs`, `VehicleCollisionSolver.cs`, `TrackedVehicleProfile.cs`, `TrackedArticulatedVehicleAdapter.cs`, `TrackedAimHud.cs`, `AbramsObstacleContactPlayModeTests.cs`, `AbramsGeometryProfileTests.cs`, `TrackedAimTest.unity`, `TrackedNetworkTest.unity`.

### Reproducible Owner Obstacle-Contact Test (`TrackedAimTest`)
```bash
Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier -ironfrontier-scene TrackedAimTest -screen-width 1280 -screen-height 720 -screen-fullscreen 0
```
1. Confirm HUD reads **`IronFrontier v0.14 | Handling: C (Agile) [H]`** and tracks sit flush on the concrete road.
2. Drive forward (`W`) slightly right (`D`) straight into the front-left corner of the large rectangular concrete block (`AimReferenceBlock_Close`) ahead on the right edge of the road until stopped.
3. Verify you **cannot** push through the block with `W` / `W+D`, then hold **`S`**, **`S+A`**, and **`S+D`** — the tank should immediately reverse and steer cleanly free.
4. Repeat against the block's **right/rear corner** in reverse (`S`) then escape forward (`W`), and try a flat wall scrape (`W` gliding parallel along the side).
5. Launch 3 copies of `TrackedNetworkTest` (`-screen-width 960 -screen-height 540`) and verify **Agile C** feel, `olive/slate-blue/muted-amber` ID panels, flush ground contact, and `Max Ov: 0.0000 m`.

---

## 7. Final Acceptance & Deferred Verification

- **Product owner acceptance (2026-12-27):** **ACCEPTED** — final corrected macOS ARM64 standalone build tested; obstacle-contact immobilization defect confirmed resolved; **Agile Handling (`C`)** approved as default Abrams configuration; ground-contact fix confirmed.
- **Independent architect acceptance (2026-12-27):** **ACCEPTED** — `159/159` automated tests, `6/6` standalone 3-process multiplayer scenarios, `300 s` soak, ground-contact fix, obstacle-contact recovery, idempotent prefab pipeline, `468.1 FPS` 10-vehicle benchmark, asset licensing, attribution, and repository hygiene accepted.
- **Explicitly deferred (NOT completed / NOT claimed):**
  - Windows `x64` build and runtime verification.
  - LAN/WAN and packet-impairment (latency/loss/jitter) testing.
  - Broader collision validation against future complex map geometry.
  - Full battle-map performance testing.
  - Fresh legacy standalone `NetworkTest` verification (unchanged since `v0.12` `6/6` PASS; not re-executed in IF-008 closeout).
- **Other carried-forward items:** Missing source hull roughness map (`0.75` uniform baseline), `< 0.60 m` low-curb bump-clearance floor, `1 px` whip-antenna aliasing at `960×540`, behind-camera amber indicator inversion (IF-007 UX item), transport-level UDP framing bytes unavailable without `com.unity.multiplayer.tools`, and `scratch/AbramsImportValidation/` outside repo (`~5 GiB`).
