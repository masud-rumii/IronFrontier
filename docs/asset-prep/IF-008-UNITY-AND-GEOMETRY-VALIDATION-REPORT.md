# IF-008 / v0.14 — Isolated Unity Import & Abrams Geometry Validation Report

**Date:** `2026-12-27`  
**Branch:** `if-008/abrams-geometry-validation` (branched cleanly from `main` / `v0.12` `57302fbe5cd21312b1fa39aa0149718f27331ab3`; **not merged, pushed, or tagged**).  
**Environment:** Unity `6000.7.1f1`, URP `17.7.0`, Linear color space, Metal, macOS Apple M4.

---

## 1. Isolated Unity Import Validation (`PASS`)

Executed in a disposable standalone Unity `6000.7.1f1` project (`scratch/AbramsImportValidation/`, completely separate from `Game/`) using `ValidateAbramsImport.Run` with Metal rendering.

**Issues caught and fixed in `scripts/asset_prep/prepare_abrams.py` during validation:**
1. Initial export (`bake_space_transform=False`) left `Abrams_Root` at `R = (270.02°, 0, 0)`, causing `TurretPivot`'s local `+Y` axis to point backward instead of up.
2. Blender `bake_space_transform=True` mis-rotated child wheel/turret offsets (known Blender hierarchy quirk).
3. Duplicate object names across `LOD1`/`LOD2` triggered Unity's `inconsistent LOD naming` importer warnings (4–6 warnings).
4. **Final fix:** Cloned hierarchy per export, applied `Rx(-90°)` directly to vertices and relative child offsets in Y-up space, stripped `_LOD1`/`_LOD2` suffixes via safe name swap, and exported with `axis_forward='-Z', axis_up='Y', use_space_transform=False, bake_space_transform=False`.

**Final verified result (`errors = 0`, `warnings = 0`):**
- Source JSON: [unity_import_validation.json](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_import_validation.json)
- Orientation checks: **`6/6 TRUE`** (`plusZForward`, `plusYUpAndGrounded`, `leftNegXRightPosX`, `wheelPlusXSpinsForward`, `turretPlusYYawsRight`, `barrelNegXElevatesUp`).
- Raw imported root transforms on **`LOD0`, `LOD1`, and `LOD2`:** `pos=(0.00, 0.00, 0.00)`, `rot=(0.00, 0.00, 0.00)`, `scale=(1.00, 1.00, 1.00)`.
- `TurretPivot` alignment delta across LODs: **`0.00000 m`** (`LOD1` and `LOD2`).
- Shaders: `Universal Render Pipeline/Lit` on both `Mat_Abrams_Body` and `Mat_Abrams_Track`, `bodyHasError = false`, `trackHasError = false`.

---

## 2. Actual Imported Model Dimensions & Transforms

| Metric / Node | Imported Unity Value | Blender Manifest | Status |
| --- | --- | --- | --- |
| Overall Bounds (`LOD0`) | `min=[-1.9993, 0.0000, -3.9992]`, `max=[1.9993, 4.4759, 6.1343]` | `3.9986 × 4.4759 × 10.1335` | Exact match |
| Hull Bounds | `3.9986 (X) × 1.4453 (Y) × 7.9985 (Z)`, `Y=[0.3205..1.7658]` | `3.9986 × 1.4453 × 7.9985` | Exact match |
| `Track_L` / `Track_R` | `0.7096 (X) × 1.2678 (Y) × 7.1229 (Z)` | `0.7096 × 1.2678 × 7.1229` | Exact match |
| `TurretPivot` | `[0.0000, 1.5968, 0.5628]` | `[0.0000, 1.5968, 0.5628]` | Exact match |
| `BarrelPivot` | `[0.0000, 1.9290, 1.9626]` | `[0.0000, 1.9290, 1.9626]` | Exact match |
| `MuzzlePoint` | `[0.0000, 1.9290, 6.1343]` | `[0.0000, 1.9290, 6.1343]` | Exact match |
| `RoadWheel_L_01` / `R_01` | `[-1.5648, 0.4785, 2.3940]` / `[+1.5648, 0.4785, 2.3940]` | `±1.5648, 0.4785, 2.3940` | Exact match |
| `RoadWheel_L_06` | `[-1.5648, 0.4784, -2.1319]` | `-1.5648, 0.4785, -2.1319` | Exact match |
| Track spacing / Wheelbase | `3.1296 m` / `4.5259 m` (midpoint `Z = +0.1311 m`) | `3.1296 m` / `4.5259 m` | Exact match |
| Wheel spin (`+90°` local `X`) | Top vertex `Z: 2.3766 → 2.8210 m` (`+0.444 m` fwd) | — | **PASS** |
| Triangle Counts | `LOD0: 11,891` / `LOD1: 8,014` / `LOD2: 4,243` | `11,891 / 8,014 / 4,243` | Exact match |

### Actual Unity Texture Compression & Memory (`Profiler.GetRuntimeMemorySizeLong`)

| Texture | Res | Format | sRGB | Mips | Measured Editor Bytes | Measured MiB |
| --- | --- | --- | --- | ---: | ---: | ---: |
| `Abrams_Body_BaseColor.png` | `2048×2048` | `BC7` | `true` | 12 | `11,185,872` | `10.668` |
| `Abrams_Body_Normal.png` | `2048×2048` | `BC7` | `false` | 12 | `11,185,872` | `10.668` |
| `Abrams_Body_MetallicSmoothness.png` | `2048×2048` | `BC7` | `false` | 12 | `11,185,872` | `10.668` |
| `Abrams_Track_BaseColor.png` | `512×512` | `BC7` | `true` | 10 | `700,112` | `0.668` |
| `Abrams_Track_Normal.png` | `512×512` | `BC7` | `false` | 10 | `700,112` | `0.668` |
| `Abrams_Track_MetallicSmoothness.png` | `512×512` | `BC7` | `false` | 10 | `700,112` | `0.668` |
| **Total** | — | **`BC7`** | — | — | **`35,657,952 B`** | **`34.006 MiB`** *(Editor double-buffered; ~`17.0 MiB` single-copy GPU)* |

Well under the `< 48 MiB` budget.

---

## 3. Final Candidate Abrams Geometry Profile & Semantic Audit

**Critical semantic audit finding:** Reading `VehicleCollisionSolver.cs:343`, `UnityTrackedEnvironmentProbe.cs:223`, and `VehicleFootprint.cs:50` confirmed **`collisionHeightM` is the vertical *CENTER* of the obstacle overlap/sweep box** (with half-height `collisionBoxHalfHeightM`), **NOT** total box height:
- Prototype: `collisionHeightM = 1.20`, `collisionBoxHalfHeightM = 0.60` → spans **`[0.60 m .. 1.80 m]`** above ground.
- Blindly setting `collisionHeightM = 1.77` with `0.60` half-height would float the box at `[1.17 m .. 2.37 m]`, missing `1.4 m` `VehicleDynamicsTest` brake markers and low barriers.
- **Corrected value:** Keep **`collisionHeightM = 1.20f`, `collisionBoxHalfHeightM = 0.60f`** (`[0.60 m .. 1.80 m]`), which matches the actual `1.766 m` Abrams hull top while catching `1.4 m` brake markers and barriers!

**Other semantic verifications:**
- `trackLengthM` (`4.53 m`): Exact front-to-rear distance between wheel mount `0` (`+2.265 m`) and mount `5` (`-2.265 m`); also drives scrub lever arm `trackLengthM * 0.25`. Note visual wheel midpoint sits `+0.131 m` forward of hull center.
- `trackSpacingM` (`3.13 m`): Lateral center-to-center distance between left (`-1.565 m`) and right (`+1.565 m`) wheel rays; also differential torque lever arm (`+11.8%` vs. `2.80 m`).
- `wheelRadiusM` (`0.427 m`): Sets `RestRayLengthM = 0.25 + 0.427 = 0.677 m` and bump-stop floor height; visual wheel center sits at `0.4785 m` (`0.427 m` radius + `~0.051 m` track pad thickness). Footprint ground base remains `Y = 0.000`.
- Mass, engine power, braking, traction, steering, suspension stiffness/damping, `collisionSkinM`: **ALL unchanged.**
- **Isolated API added** (zero changes to default prototype `TrackedVehicleProfile`, default `TurretAimProfile`, or legacy `VehicleSimulationConfig`):
  - `TrackedVehicleProfile.CreateAbramsProfile()`
  - `TurretAimProfile.CreateAbramsProfile()`

---

## 4. Rear-Deck Clearance Measurements (Unity `145°..215°` Sweep, Excl. Mantlet)

Measured against `rearDeckMaxY = 1.7658 m` across `54` `(yaw, elev)` samples in Unity world space:

| Elevation | Min Clearance (`145° / 215°`) | Min Clearance (`150°..210°`) | Min Tube Y | Status |
| ---: | ---: | ---: | ---: | --- |
| `-8.0°` | `-0.2857 m` | `-0.2869 m` | `1.4789 m` | **CLIP** |
| `-2.0°` (`v0.12` default) | `-0.0650 m` | `-0.0650 m` | `1.7008 m` | **CLIP** |
| `-1.0°` | `-0.0279 m` | `-0.0279 m` | `1.7379 m` | **CLIP** |
| `0.0°` | `+0.0093 m` | `+0.0093 m` | `1.7750 m` | Too tight |
| **`+1.0°` (`CreateAbramsProfile`)** | **`+0.0186 m`** | **`+0.0186 m`** | **`1.7844 m`** | **PASS (`18.6 mm` margin)** |
| `+2.0°` | `+0.0268 m` | `+0.0268 m` | `1.7926 m` | Extra margin alternative |

Note: At `+1.0°`, the limiting point shifts to the rear bore/collar underside near the turret face (`18.6 mm` clearance, `>18×` the `1 mm` tolerance and `>300×` the `0.0014°` network pitch quantization). Finite-rate turret/barrel coordination (`≤ 0.2°/tick`, zero snapping) verified in both CW and CCW boundary crossings.

---

## 5. Collision & Spawn Validation

- **Vehicle-to-vehicle envelopes:** Head-on `8.00 m` hull overlaps at `7.95 m` and clears at `8.10 m`; side-to-side `4.00 m` hull overlaps at `3.95 m` and clears at `4.10 m`. Near-contact corner retreat moves cleanly without blocking.
- **Static obstacle box:** `1.4 m` `BrakeMarker` box blocks the `[0.60..1.80 m]` Abrams collision box; `VehicleDynamicsTest` `LaneMarker` corridor (`-13..+13 m`, `26 m` wide) comfortably clears `4.00 m` width.
- **Spawn evaluation:**
  - `TrackedNetworkSessionController.cs` **already defaults to `(-10, 0, 0), (10, 0, 0), (0, 0, -14)`** — verified zero overlap across all `6×6` yaw permutations (`0°, 45°, 90°, 135°, 180°, 270°`; full-rotation radius `4.47 m`, `8.26+ m` clearance between nearest pair!).
  - Legacy `NetworkSessionController.cs` keeps `(-8, 0, 0), (8, 0, 0), (0, 0, -10)` untouched because legacy `NetworkTest` uses kinematic `3.50 × 5.10 m` vehicles.
- **Networking / DTO consistency:** Zero DTO/protocol changes needed (`TrackedVehicleStateNet` stays `61 B`, `TrackedVehicleCommandNet` stays `21 B`). Deterministic server/client replay & DTO round-trip verified with `CreateAbramsProfile()`.

---

## 6. Automated Test Results (`140 / 140 PASS`)

| Suite | Previous `v0.12` | New IF-008 Tests | Final Result | Duration |
| --- | ---: | ---: | --- | ---: |
| EditMode (`Game/Logs/if008/editmode.xml`) | `71/71` | `+7` (`AbramsGeometryProfileTests`) | **`78/78 PASS`** (`0` fail, `0` skip) | `0.35 s` |
| PlayMode (`Game/Logs/if008/playmode.xml`) | `61/61` | `+1` (`AbramsGeometryPlayModeTests`) | **`62/62 PASS`** (`0` fail, `0` skip) | `9.32 s` |
| **Total** | **`132/132`** | **`+8`** | **`140/140 PASS`** | — |

Compiler warnings/errors (`error CS` / `warning CS`): **0**.

---

## 7. Offline & Multiplayer Soak Results

- **300-second (18,000-tick @ 60 Hz) 3-vehicle Abrams PlayMode authoritative soak (`AbramsThreeVehicle_300SecondSoak_HasZeroOverlapAndPreservesClearance`):** **PASS** — `maxOverlap = 0.000000 m`, `minRearBarrelPitch = 1.000°`, zero NaN/invalid states across head-on, convergence, reverse/steer escape, neutral turns, and continuous `360°` turret sweeps commanding `-8°`.
- **Real 3-process standalone networked loopback soak using the Abrams profile:** **NOT RUN** — intentionally deferred because wiring the Abrams profile into `TrackedNetworkPlaceholderTank.prefab` / rebuilding `IronFrontier.app` is outside the authorized boundary of this stage.
- **Historical `v0.12` 3-process standalone networked soak (`6/6` tracked + `6/6` legacy):** Unchanged baseline on `57302fb`.

---

## 8. Representative Unity URP Validation Screenshots

Archived under `docs/asset-prep/unity-validation/`:
- [unity_01_perspective_3q.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_01_perspective_3q.png)
- [unity_02_front.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_02_front.png)
- [unity_03_rear.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_03_rear.png)
- [unity_04_side_left.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_04_side_left.png)
- [unity_05_top.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_05_top.png)
- [unity_06_closeup_wheels_track.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_06_closeup_wheels_track.png)
- [unity_07a_rear_deck_neg2.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_07a_rear_deck_neg2.png) vs. [unity_07b_rear_deck_pos1.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_07b_rear_deck_pos1.png)
- [unity_08_track_scrolled_half_tile.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_08_track_scrolled_half_tile.png)
- [unity_09_lod_comparison.png](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/docs/asset-prep/unity-validation/unity_09_lod_comparison.png)

---

## 9. Outstanding Limitations & Risks

1. **Real 3-process standalone multiplayer soak with the Abrams profile** and **final visual rig/prefab binding** remain pending next-stage approval.
2. **Differential steering lever arm:** `trackSpacingM` increased `+11.8%` (`2.80 → 3.13 m`) while keeping `yawInertiaKgM2 = 160,000` unchanged; measure turning radii once bound in `VehicleDynamicsTest` to confirm handling remains balanced.
3. **Minor shadow-acne bias stripes** appear on concave wheel dishes and bustle-rack sides under the disposable validation directional light (`shadowNormalBias = 1.2`); tune URP shadow bias during final scene integration.
4. **Visual wheel midpoint offset:** Road-wheel center midpoint sits `+0.131 m` forward of hull center `Z = 0` (to be stored in `TrackedVehicleVisualProfile`).
5. **Disposable scratch Unity project:** `scratch/AbramsImportValidation/` occupies ~`5 GiB` outside the repo (`37Gi` still free on `/System/Volumes/Data`); can be removed safely after review.
6. **Windows x64 build/runtime** remains deferred.
