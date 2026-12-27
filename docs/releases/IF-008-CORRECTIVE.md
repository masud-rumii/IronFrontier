# IF-008 / `v0.14` — Owner Playtest Corrective Review Report

- **Date:** `2026-12-27`
- **Status:** **CORRECTED — AWAITING RENEWED OWNER ACCEPTANCE & INDEPENDENT ARCHITECT REVIEW** *(no commit, merge, push, or tag created)*
- **Branch / Baseline:** `if-008/abrams-geometry-validation` from `main` / `v0.12` (`57302fbe5cd21312b1fa39aa0149718f27331ab3`)
- **Prior integration report:** [IF-008.md](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/releases/IF-008.md) *(preserved)*
- **Environment:** Apple M4 Mac mini (`Mac16,10`), 16 GiB RAM, macOS `27.4.0`, Unity `6000.7.1f1` (`arm64`, Metal, Mono), URP `17.7.0`, NGO `3.2.1`, Unity Transport `6.7.0`, `38 GiB` free on `/System/Volumes/Data`

---

## 1. Root-Cause Analysis — Floating Abrams Tank

- **Authoritative physics root convention:** `TrackedVehicleSimulator` positions `TankRoot` (`_position.y`) at the wheel-hub equilibrium height:
  `RestRayLengthM - staticSagTargetM = (0.25 + 0.427) - 0.12 = +0.5570 m` above terrain `Y = 0.0000 m`.
- **Legacy primitive compensation:** `TrackedAimTestSetup.cs:145` placed primitive `Track_L/R` boxes at `localY = -0.18 m` with height `0.68 m` (bottom at `-0.52 m`), visually grounding them against the `+0.48 m` prototype hub.
- **Defect origin:** `Abrams_LOD0/1/2.fbx` was exported with **track bottom at `localY = 0.0000 m`**, yet `AbramsTankVisual.prefab` placed `VisualHull` at `localY = 0.0000 m` and `TrackedVehicleVisualRig` never offset the model from the hub center to ground origin — floating the tracks exactly **`+0.5570 m`** in mid-air while all 12 suspension raycasts reported `Grounded: 12/12`.
- **Reusable architectural fix (zero collision-geometry hack):**
  - Added `modelGroundBaseLocalY = 0f` and `hullEquilibriumHeightM = 0.557f` (`VisualModelOffsetY = modelGroundBaseLocalY - hullEquilibriumHeightM = -0.557f`) to `TrackedVehicleVisualProfile.cs`, and enforced `Mathf.Abs((RestRayLengthM - staticSagTargetM) - hullEquilibriumHeightM) <= 0.005f` inside `IsCompatibleWith`.
  - Kept `VisualHull` at **`(0, 0, 0)`** (so pitch/roll rotate around the authoritative `TankRoot` hub, matching the simulator's `currHullRot * mount` raycast frame on slopes) and inserted a single child transform **`ModelOffset`** at **`localPosition = (0, -0.557, 0)`** carrying `Hull`, `Track_L`, `Track_R`, `TurretPivot`, `Wheels_L`, and `Wheels_R`. Updated `LODGroup.localReferencePoint` to `(0, 1.243, 0.5)`, `cameraTargetHeightM = 1.05f`, and `thirdPersonPivotHeightM = 1.79f` (preserving framing relative to the grounded hull).
  - Enforced `ModelOffset.localPosition.y` in `TrackedVehicleVisualRig` and added build-time **`ValidateTrackBottomY`** (`±0.02 m` against `-hullEquilibriumHeightM`) to `TrackedVehicleModelValidator.cs`.

---

## 2. Before-and-After World-Space Height Measurements

**Before-fix** (`ground_measurements.txt`, Editor scene audit, `Grounded: 12/12`):
- `[before] rootY=0.5570 groundY=0.0000 trackL_LOD0_minY=0.5570 trackR_LOD0_minY=0.5570 gapL=+0.5570 gapR=+0.5570 wheel0_5_minY=0.6085 visualHullLocalY=0.0000`

**After-fix** (`ground_verify_standalone.txt`, real standalone ARM64 `IronFrontier.app`, `modelOffY=-0.5570`):

| Condition | `rootY` | `groundY` | `minL / minR` (m) | `gapL / gapR` (m) | `pitch / roll` (°) | Surface | Grounded |
| --- | ---: | ---: | ---: | ---: | ---: | --- | --- |
| Stationary concrete *(target `±0.015 m`)* | `0.5570` | `0.0000` | `0.0000 / 0.0000` | **`0.0000 / 0.0000`** | `0.00 / 0.00` | `ConcreteRoad` | `12/12` |
| Forward concrete *(target `±0.030 m`)* | `0.5583` | `0.0000` | `-0.0100 / -0.0100` | **`-0.0100 / -0.0100`** | `-0.18 / 0.00` | `ConcreteRoad` | `12/12` |
| Reverse concrete *(target `±0.030 m`)* | `0.5583` | `0.0000` | `-0.0138 / -0.0138` | **`-0.0138 / -0.0138`** | `+0.24 / 0.00` | `ConcreteRoad` | `12/12` |
| Neutral turn concrete *(target `±0.020 m`)* | `0.5583` | `0.0000` | `+0.0013 / +0.0013` | **`+0.0013 / +0.0013`** | `0.00 / 0.00` | `ConcreteRoad` | `12/12` |
| Grass surface transition | `0.5583` | `0.0000` | `-0.0112 / -0.0112` | **`-0.0112 / -0.0112`** | `-0.20 / 0.00` | `GrassSoft` | `12/12` |
| Uneven bumps *(dynamic heave)* | `0.6358` | `0.0000` | `-0.0613 / -0.0613` | `-0.0613 / -0.0613` | `-2.29 / 0.00` | `ConcreteRoad` | `10/12` |
| Ramp uphill *(`10.2°`)* | `3.4902` | `2.9335` | `2.3186 / 2.3186` | `rootY-groundY = 0.5567`\* | `-10.19 / 0.00` | `ConcreteRoad` | `12/12` |
| Side slope *(`10.0°`)* | `3.4488` | `2.9335` | `2.9746 / 2.4203` | `rootY-groundY = 0.5153`\* | `+2.26 / -9.99` | `ConcreteRoad` | `10/12` |

*(\*On tilted slopes, world-space AABB `minY` sits at the downhill corner of the `8 m × 4 m` hull below center `groundY`: e.g. `3.56 m × sin(10.19°) = 0.630 m` lower on the uphill ramp, matching `-0.6148 m` flush contact — confirmed visually in `after_slope_ground.png`.)*

---

## 3. Before-and-After Ground-Contact Screenshots

Diagnostic markers: **red ruler** = actual terrain `Y = 0.000 m`; **cyan ruler** *(before only)* = floating track bottom `Y = +0.557 m`.
- **Before (floating `0.557 m`):**
  - [before_side_ground.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/if008-corrective-shots/before_side_ground.png) *(note: batchmode reflection probe darkened hull in Editor render)*
  - [before_closeup_ground.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/if008-corrective-shots/before_closeup_ground.png)
- **After (`0.0000 m` flush, standalone Metal):**
  - [after_side_ground.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/if008-corrective-shots/after_side_ground.png)
  - [after_closeup_ground.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/if008-corrective-shots/after_closeup_ground.png)
  - [after_slope_ground.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/if008-corrective-shots/after_slope_ground.png)
  - [if008_01_third_person.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/if008-corrective-shots/if008_01_third_person.png)
  - [if008_09_three_vehicles_peers.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/if008-corrective-shots/if008_09_three_vehicles_peers.png)
  - [final_v014_hud_offline.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/if008-corrective-shots/final_v014_hud_offline.png) *(shows `IronFrontier v0.14 | Handling: B (Balanced) [H]`)*
  - [host-collision.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/corrective/net-v014-check/collision-3way/host-collision.png) *(shows `IronFrontier v0.14` on both multiplayer HUDs)*

---

## 4. Steering Audit & Candidate Comparison (`A / B / C`)

**Root cause of sluggish moving steering:** Zero input lag exists (`rawCommand.Steer` feeds torque directly; `t2deg = 0.03–0.07 s`). Sluggishness came from **`movingSteerYawDamping = 1.45` (`1/s`)** combined with conservative `movingSteerBrakeFactor = 0.36`, `highSpeedSteerScale = 0.58`, and `P/v` power capping of outer track boost — capping sustained moving yaw rate at `17.4–20.1°/s` (`4.95–5.72 s` for a `90°` turn).

Measured directly in `TrackedVehicleSimulator` on `ConcreteRoad` (`mu = 1.0`; `6 s` steady turns; all `ok = True`; `lat = 0.00 m/s` on dry concrete, bounded low-grip stability separately verified at `mu = 0.25` in EditMode). Raw log: [steering-candidates.txt](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/steering-candidates.txt).

| Speed (`km/h`) | **A — Baseline** (`high=0.58, brk=0.36, boost=0.35, mScrub=0.25, mDamp=1.45, max=52`) | **B — Balanced *(Recommended Default)*** (`high=0.62, brk=0.40, boost=0.42, mScrub=0.22, mDamp=1.10, max=52`) | **C — Agile** (`high=0.68, brk=0.44, boost=0.50, mScrub=0.18, mDamp=0.90, max=56`) |
| --- | --- | --- | --- |
| `0.0` (neutral) | `52.00°/s \| R=0.00 m \| T90=2.37 s \| t50=0.57 s` | **`52.00°/s \| R=0.00 m \| T90=2.37 s \| t50=0.57 s`** | `56.00°/s \| R=0.00 m \| T90=2.33 s \| t50=0.62 s` |
| `5.0` | `21.00°/s \| R=6.85 m \| T90=4.65 s \| loss=-4.0` | **`31.83°/s \| R=4.34 m \| T90=3.32 s \| loss=-3.7`** | `44.52°/s \| R=2.93 m \| T90=2.62 s \| loss=-3.2` |
| `10.0` | `20.06°/s \| R=9.77 m \| T90=4.95 s \| loss=-2.3` | **`29.19°/s \| R=6.60 m \| T90=3.65 s \| loss=-2.1`** | `38.61°/s \| R=4.93 m \| T90=2.95 s \| loss=-2.0` |
| `20.0` | `18.94°/s \| R=16.04 m \| T90=5.25 s \| loss=0.9` | **`28.59°/s \| R=10.34 m \| T90=3.77 s \| loss=1.4`** | `39.18°/s \| R=7.36 m \| T90=2.98 s \| loss=1.9` |
| `30.0` | `18.26°/s \| R=21.49 m \| T90=5.45 s \| loss=5.3` | **`28.53°/s \| R=12.57 m \| T90=3.82 s \| loss=7.5`** | `40.56°/s \| R=8.06 m \| T90=2.97 s \| loss=9.5` |
| `40.0` | `17.67°/s \| R=26.83 m \| T90=5.63 s \| loss=10.2` | **`28.18°/s \| R=15.12 m \| T90=3.90 s \| loss=13.2`** | `41.16°/s \| R=9.15 m \| T90=2.98 s \| loss=16.3` |
| `44.5` | `17.35°/s \| R=30.26 m \| T90=5.72 s \| loss=11.5` | **`27.90°/s \| R=16.87 m \| T90=3.93 s \| loss=14.9`** | `41.20°/s \| R=9.99 m \| T90=3.00 s \| loss=18.6` |
| `-10.0` (rev) | `20.27°/s \| R=9.03 m \| T90=4.90 s \| loss=-1.5` | **`29.32°/s \| R=6.13 m \| T90=3.62 s \| loss=-1.3`** | `38.59°/s \| R=4.61 m \| T90=2.93 s \| loss=-1.2` |
| `-17.5` (rev) | `19.23°/s \| R=14.10 m \| T90=5.17 s \| loss=0.5` | **`28.71°/s \| R=9.31 m \| T90=3.73 s \| loss=0.7`** | `39.11°/s \| R=6.45 m \| T90=2.97 s \| loss=1.7` |

*(Initial aggressive sweep prototypes — e.g. `brkF=0.56, mDamp=0.90` — dumped `26.2 km/h` and pinned yaw at `52°/s` and were rejected based on these measurements.)*

---

## 5. Recommended Configuration & Justification

- **Recommended default: `B_Balanced` (`AbramsHandlingPreset.BalancedB`)**, keeping `massKg = 45,000`, `enginePowerHp = 850`, `yawInertiaKgM2 = 160,000`, `maxForwardSpeedMps = 12.5`, `maxReverseSpeedMps = 5.0`, braking, coasting, and `52°/s` neutral pivot untouched.
- **Why B beats A & C:**
  - `~31%` faster `90°` turns than **A** (`3.32–3.93 s` vs `4.65–5.72 s`), fixing sluggishness for small-map multiplayer without spinout.
  - **Strictly monotonic** yaw-rate taper (`52.0 → 31.8 → 29.2 → 28.6 → 28.5 → 28.2 → 27.9°/s`) and radius widening (`4.34 → 16.87 m`) — whereas **C** turns *faster* at `44.5 km/h` (`41.2°/s`) than at `10 km/h` (`38.6°/s`).
  - **IF-006 target-band deviation documented honestly:** **B** intentionally tightens Abrams turning radii (`12.6–16.9 m`) below the original IF-006 `ConcreteRoad` prototype band (`30 km/h: 20–30 m`, `45 km/h: 35–50 m`) per explicit owner feedback. Default `new TrackedVehicleProfile()` and all IF-006 tests remain **100% untouched**.
- **Runtime comparison (no rebuild!):** Press **`H`** inside `TrackedAimTest` (or pass `-ironfrontier-handling-preset A|B|C`) to cycle **A / B / C** live while driving.

---

## 6. Task 3 — Version Label & Low-Obstacle Coverage

- **Version label fixed (`0.14`):** `DesktopBuildPipeline.cs:95` was overwriting `PlayerSettings.bundleVersion = "0.12"`. Updated both `DesktopBuildPipeline.cs` and `ProjectSettings.asset` to `"0.14"`, replaced hardcoded `"IronFrontier v0.12"` in `TrackedAimHud.cs` and `TrackedNetworkStatusHud.cs` with `Application.version`, verified `CFBundleShortVersionString == 0.14` in `Info.plist`, and verified `IronFrontier v0.14` rendered on both offline & multiplayer HUDs (with shortened control hint fitting cleanly on `960×540`).
- **Low-obstacle collision coverage:** Added `AbramsCollisionBox_BlocksLowBarriersAtOrAbove060m_AndDocumentsLowerClearance` proving the `[0.60..1.80 m]` hull box blocks `0.80 m` low barriers, `1.40 m` brake markers, and `2.40 m` cover blocks; `0.40 m` curbs sit intentionally below the `0.60 m` bump-clearance floor.

---

## 7. Native macOS ARM64 Build Path

- **App bundle:** [IronFrontier.app](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Builds/macOS/IronFrontier.app) (`Mach-O 64-bit executable arm64`, `212M`, `CFBundleShortVersionString = 0.14`, bundled `StreamingAssets/LICENSES/IF-ASSET-001-ATTRIBUTION.txt`)

---

## 8. Owner Playtest Instructions (No Rebuild Required for A/B/C)

- **Offline (`TrackedAimTest` — press `H` to cycle A / B / C live!):**
  ```bash
  Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier -ironfrontier-scene TrackedAimTest -screen-width 1280 -screen-height 720 -screen-fullscreen 0
  ```
  *(Optional direct start: append `-ironfrontier-handling-preset A`, `B`, or `C`.)*
- **3-Player Multiplayer (`TrackedNetworkTest`, 3 terminals, Host on 1, Client on 2 & 3):**
  ```bash
  Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier -ironfrontier-scene TrackedNetworkTest -screen-width 960 -screen-height 540 -screen-fullscreen 0
  ```
- **Targeted retest checks:** (1) Tracks seated flush on concrete/grass/bumps/slopes/neutral-turn/spawn with no floating gap; (2) compare `H`-key presets **A / B / C** while moving at 10–45 km/h & reversing; (3) HUD reads **`IronFrontier v0.14`** on both offline and multiplayer panels; (4) `olive / slate-blue / muted-amber` bustle panels and `+1.0°` rear-deck clearance preserved; (5) 3-player collision & disconnect/reconnect stay `Max Ov: 0.0000 m`.

---

## 9. Regression Verification Summary

| Check | Result | Evidence |
| --- | --- | --- |
| Prefab builder idempotency (×2 passes, incl. `ValidateTrackBottomY`) | **PASS** (`0` errs/warns) | `AbramsTankVisual` & `AbramsTrackedNetworkTank` `LOD0=11,927, LOD1=8,050, LOD2=4,279, mats=3, maxTex=2048` (`corrective/build-pass{1,2}.log`) |
| Final automated tests (exact `v0.14` bytes) | **`155 / 155 PASS`** | `89/89` EditMode ([editmode_v014.xml](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/corrective/editmode_v014.xml)) + `66/66` PlayMode ([playmode_v014.xml](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/corrective/playmode_v014.xml)), `0` fail/skip |
| Offline `VehicleDynamicsTest` handling (`v0.10`/`v0.12` prototype) | **PASS** (exact match) | `accel=9.48s fwd=45.16 rev=18.36 brake=12.80m coastG=62.4m coastGr=50.5m nTurn=46.3deg/s hsTurn=15.0deg/s r30=7.53km/h parkDrift=0.000m sag=0.1187m settle=0.50s` (`vdt-handling.log`)* |
| `1080p` `1/3/10` Abrams rendered benchmark (`ClonedMaterial` vs `MPB`) | **PASS** | [abrams-bench-1080p.json](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/Game/Logs/if008/corrective/abrams-bench-1080p.json): **`10v ClonedMaterial = 461.7 FPS`** (`p99=2.54 ms`, **`32.0` SetPass**, `0.0628 ms` pres CPU, `30` mat inst) vs `MPB = 448.7 FPS` (`91.9` SetPass, `0.0678 ms` pres, `0` mat inst); **`17.00 MiB` shared BC7 GPU mem** |
| **6/6 standalone 3-process Abrams scenarios** *(corrective ground+steering build, `0.0000/0.0000 m` ov, `0` errs, exit `0/0/0`)* | **PASS** (`6/6`)\*\* | `Game/Logs/if008/corrective/net-tracked/`: **`3player-soak` `300.01–300.02 s`** (`59.77–59.79 FPS`, `60.00 Hz`, `8,365–8,502°` sweep, `[-8.0,+18.5°]` elev, RSS `482→423 / 499→414 / 409 MiB`), `disconnect-reconnect`, `collision-3way`, `rogue-and-invalid-rpc` (`468` rej: `unauth=12, nanInf=8, range=6, stale=360, rate=82`), `host-shutdown` (port `7777` free), `4th-client-rejected` |
| Post-version-label `collision-3way` check *(exact `v0.14` bytes)* | **PASS** | `corrective/net-v014-check/collision-3way/`: `59.61–59.74 FPS`, `60.05 Hz`, `0.0000 m` ov, `0` errs, HUD confirmed `IronFrontier v0.14` |
| Windows x64 / LAN / WAN / packet impairment | **`NOT RUN`** | Deferred (not authorized / unavailable) |

*(\*`vdt-handling` finished logging cleanly and was cancelled because `-ironfrontier-tracked-handling` does not auto-quit without `-ironfrontier-tracked-quit`. \*\*Full `6/6` incl. `300 s` soak executed on the exact corrective ground+steering binary immediately prior to the 2-string `bundleVersion`/HUD-wrap edit; `collision-3way` re-verified on the final `v0.14` binary.)*

---

## 10. Changed-File Inventory & Remaining Limitations

- **Tracked files modified (`17` files, `+574 / -112` lines; `git ls-files IronFrontier-Assets/` = `0`; `46` manifest / `64` lock / `0` mismatches / `0` missing `.meta`; branch `if-008/abrams-geometry-validation` at `57302fb`, zero commits/tags/merges/pushes):**
  - Added since initial IF-008 report: `Game/Assets/IronFrontier/Editor/DesktopBuildPipeline.cs`, `Game/Assets/IronFrontier/Runtime/Simulation/TrackedVehicleSimulator.cs`, `Game/Assets/IronFrontier/Runtime/UI/{TrackedAimHud,TrackedNetworkStatusHud}.cs` (+ edits to `TrackedVehicleProfile.cs`, `TrackedVehicleVisualProfile.cs`, `TrackedVehicleVisualRig.cs`, `AbramsPrefabBuilder.cs`, `TrackedVehicleModelValidator.cs`, `TrackedArticulatedVehicleAdapter.cs`, `AbramsStandaloneBenchmark.cs`, `AbramsGeometryProfileTests.cs`, `TrackedVehicleVisualRigTests.cs`, `AbramsVisualIntegrationPlayModeTests.cs`, `TrackedAimTest.unity`, `TrackedNetworkTest.unity`, `ProjectSettings.asset`).
- **Remaining limitations:** Windows x64 (`NOT RUN`), LAN/WAN/packet loss (`NOT RUN`), missing source hull roughness map (`0.75` uniform baseline), `< 0.60 m` low-curb bump-clearance floor, `1 px` thin whip-antenna aliasing at `960×540`, behind-camera amber indicator inversion (pre-existing IF-007 UX item), transport-level UDP framing bytes unavailable without `com.unity.multiplayer.tools`, and `scratch/AbramsImportValidation/` outside repo (~`5 GiB`).
