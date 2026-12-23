# IronFrontier — IF-003 / v0.03 Architect Review Summary

- **Date:** 2026-12-23
- **Branch / baseline:** `main` at `e73a20d9776231b9d6adf683be96b8bdf8996cd4` (tag `v0.02`)
- **Milestone status:** IF-003 / v0.03 **owner accepted (`23/23` manual tests PASS, 2026-12-23)** — **pending independent architect review**
- **Git checkpoint:** No commit, tag, or push created for IF-003
- **Environment:** Apple M4 Mac mini (`Mac16,10`), `16 GiB` RAM, macOS `27.2` (`26B118`), Unity `6000.7.1f1` (`d6f3d73be958`, `arm64`, standard Mono, Metal)
- **Package consistency:** `Game/Packages/` diff against `v0.02` is completely empty (`44` direct deps / `57` locked unchanged)

## 1. Confirmed owner playtest defects, root causes & corrections

*(Honesty note: No owner-supplied screenshots were attached to the prompt or stored in the repository. All reported defects were reproduced analytically across the full `257×257` heightmap and visually rendered from the unmodified pre-correction scene in `Game/Logs/if003-verification/before-*.png`.)*

1. **Terrain vertical cliffs & deep trenches (`TerrainGenerator.cs`)**
   - *Root cause:* Road grading forced Ridge A (`21.96 m`) down to `~6.0 m` over `4.5 m` shoulders (`79.0°` canyon wall at `(50, 185)`). Ramp `4 m` side skirts produced `55.6°`, `68.4°`, and `72.7°` walls, and the structures apron west edge clipped hills sharply. Pre-fix grid had `3,192` cells `>35°`, `1,751 >45°`, `1,084 >60°`, `671 >70°`.
   - *Correction:* Graded the road along natural hill flanks (`lerp(saddle, natural, 0.72)`, `22 m` shoulder), shifted hill mask west of `x=118`, feathered the structures apron (`18 m`), widened ramp Z spacing (`166/128/88`, `halfWidth=5.5 m`, runs `22/18/12 m`), and combined eased side embankments (`max(12 m, rise × 3.1)`) by max delta. Post-fix grid (`seed = 20260301`, `256×256 m`, `257×257` heightmap): `min=1.29 m`, `max=21.92 m`, **`maxSlope=33.03°`** at `(198, 98)`, **`0` cells `>35°`**, **`0` cells `>40°`**, exact `10°/20°/30°` mid-slopes.
2. **Bonus confirmed defect — gravel road & earth splat layers missing (`EnvironmentTestSetup.cs`)**
   - *Root cause:* `EnsureTerrainData` called `SetAlphamaps` before `AssetDatabase.CreateAsset(td, ...)`, leaving gravel/earth invisible in `before-west-trench-road.png`.
   - *Correction:* Create `TerrainData` asset before assigning `terrainLayers`/alphamaps; update existing `TestTerrainData.asset` in-place only when heights/alphas differ (preserving GUID `f6660fe0beb094b95adbf476fa98444f`). Verified `roadProbe(55,162)=(0.00, 0.00, 1.00)` and clearly visible gravel road & earth slopes across all after-fix Metal shots.
3. **Camera moving beneath terrain & exposing skybox underside (`ThirdPersonOrbitCamera.cs`)**
   - *Root cause:* Single-sided `TerrainCollider` backfaces allowed lagged `_smoothedPivot` or missed `SphereCast`/`Raycast` probes to enter hollow terrain geometry, exposing brown skybox ground and making grounded objects look suspended (`before-camera-below-terrain.png`).
   - *Correction:* Added `terrainForClearance` height clamping for both `_smoothedPivot` (`+0.5 m`) and post-smoothing final camera position (`max(0.6 m, nearClipPlane + collisionPadding)`), 24-step ray height-sampling against terrain backfaces, overhead-safe vertical lift guard, and optional arena-bounds clamping (`[1.0, 255.0]`, enabled in `EnvironmentTest` only). Preserved accepted IF-002 mouse input handling and `FoundationTest` defaults.
4. **Placeholder tank ground contact, cliff climbing, roof-snap & hull steering (`TerrainPlaceholderTarget.cs`)**
   - *Root cause:* Single-point center raycast, `walkableNormalMinY = 0.55` (`~56.6°`), `maxVisualTiltDegrees = 18°` clipping `30°` ramp (`before-tank-on-ramp30.png`), `obstacleMask` excluding `Terrain`, `heightSmoothTime = 0.06 s`, and original IF-002 world-XZ sideways strafing on `A`/`D`. Verification also caught (a) PhysX `SphereCast` initial overlap returning `normal = -dir` on `TerrainCollider` and (b) `SnapToGroundImmediate()` using `+30 m` fallback first (snapping onto `OverheadArch` roof).
   - *Correction:* Implemented temporary kinematic heading-relative hull steering (`W`/`Up` forward `8.0 m/s`, `S`/`Down` reverse `5.5 m/s`, `A`/`Left` and `D`/`Right` rotate hull left/right `60°/s`, zero strafing, in-place rotation, simultaneous turning + moving), rotated `OverlapBoxNonAlloc` rotation blocking (with half-step fallback), oriented `BoxCastNonAlloc` sweeps, rotated arena-bounds half-extents, rotated 5-point footprint sampling (`±1.55 × ±2.25 m`), `maxTraversableSlopeDegrees = 36°`, `IsLeadingSlopeNonTraversable` downward cliff raycast blocking, `TerrainCollider` skip in low casts, `maxVisualTiltDegrees = 34°` hull-local surface tilt, `heightSmoothTime = 0.03 s` + anti-sink floor clamp (`0.06 m`), and short-cast-first (`+2.5 m`) in `SnapToGroundImmediate()`. Updated `EnvironmentBenchmarkRunner.cs` to steer along `env_road_loop_v1` and save/restore hull rotation. `PlaceholderTestTarget.cs` and `FoundationTest.unity` untouched.
5. **Environment object placement audit (`EnvironmentTestSetup.cs`)**
   - Verified structures/posts were grounded pre-fix; apparent floating was a camera-under-terrain artifact. Added `ComputeMinFootprintHeight` + idempotent `ReconcileArchHeight` (`OverheadArch y=2.529 m`) and `ReconcileBoundaryPostHeights` (`0.15 m` embedded below lowest corner); verified across all `35+` objects via EditMode test.

## 2. Automated verification & build results
| Check | Result | Artifact |
|---|---|---|
| Setup & in-place terrain regen | **PASS** (`0` CS errors/warnings, GUID preserved) | `Game/Logs/if003-corr-setup.log` |
| Idempotency (second run) | **PASS** (`changed=False`, `no changes`) | `Game/Logs/if003-corr-idempotency.log` |
| EditMode tests | **PASS** (`25/25`, `0` fail, `0` skip, `0.269 s`) | `Game/Logs/if003-steer-editmode.xml` |
| PlayMode tests | **PASS** (`32/32`, `0` fail, `0` skip, `2.380 s`; benchmark start/cancel/restore `0.328 s`) | `Game/Logs/if003-steer-playmode.xml` |
| macOS `ARM64` `Mono` `Metal` dev build | **PASS** (`188,199,662 B` / `180M`, `5.43 s`, `0` warn/err) | `Game/Logs/if003-steer-build-macos.log` |
| Standalone Metal screenshots | **PASS** (`5` before + `14` after visually inspected) | `Game/Logs/if003-verification/` |
| Windows `x64` build & runtime | **BLOCKED** (deferred; `windows-mono` missing, no Windows host) | N/A |

## 3. Real standalone Metal benchmarks (final, with hull steering, untruncated)
Route `env_road_loop_v1` (`458.1 m`, `seed=20260301`, `10 s` warmup + `60 s` measured, waypoint-steering controller, `PC_RPAsset`, `renderScale=1.0`, `shadowDistance=100 m`, `4` cascades, `MSAA=1`, `vSyncCount=0`, `targetFrameRate=-1`, `Windowed`).

| Metric | `1280×720` | `1920×1080` |
|---|---|---|
| Window / render resolution | `1280×720` / `1280×720` | `1920×1080` / `1920×1080` |
| Duration / frames (`truncated`) | `60.000 s` / `58,007` (`false`) | `60.001 s` / `27,160` (`false`) |
| **Average FPS / Frame time** | **`966.8` / `1.03 ms`** | **`452.7` / `2.21 ms`** |
| Min / Max / **P99** | `0.32` / `14.92` / **`1.71 ms`** | `0.49` / `20.91` / **`2.71 ms`** |
| **1% Low FPS** | **`544.4`** | **`349.3`** |
| Draw calls / Triangles | `185` / `69,994` | `185` / `69,992` |
| Allocated / Reserved / GC | `129.1` / `562.6` / `3.50 MiB` | `129.1` / `562.6` / `3.51 MiB` |
| Evidence | `Game/Logs/if003-benchmark-steer/if003-benchmark-1280x720-20261223-165126.{json,csv,png}` | `Game/Logs/if003-benchmark-steer/if003-benchmark-1920x1080-20261223-165239.{json,csv,png}` |

## 4. Visual verification index (included in archive)
- **Before-fix (5 shots, unmodified pre-correction scene):** `before-west-trench.png`, `before-west-trench-road.png`, `before-ramp30-sideskirt.png`, `before-tank-on-ramp30.png`, `before-camera-below-terrain.png`.
- **After-fix (14 shots, rebuilt standalone ARM64 Metal `.app`):** `after-flat-training-area.png`, `after-west-hills-road.png`, `after-west-road-level.png`, `after-ramp30-sideskirt.png`, `after-slopes-overview.png`, `after-uneven-ground.png`, `after-road-transitions.png`, `after-tank-on-ramp30.png`, `after-camera-min-zoom.png`, `after-camera-max-zoom-terrain.png`, `after-camera-narrow-passage.png`, `after-camera-overhead-arch.png`, `after-camera-west-slope-guard.png`, `after-boundary-west.png`.
- **Final benchmark reference captures:** `if003-benchmark-1280x720-20261223-165126.png`, `if003-benchmark-1920x1080-20261223-165239.png`.

## 5. Git diff summary against `v0.02` (`e73a20d`)
- **Modified tracked files (18):** `CHANGELOG.md`, `DesktopBuildPipeline.cs`, `BootstrapSceneTransition.cs`, `IronFrontier.Runtime.Presentation.asmdef`, `ThirdPersonOrbitCamera.cs`, `IronFrontier.Runtime.UI.asmdef`, `MinimalStatusHud.cs`, `Bootstrap.unity`, `FoundationInputAndCameraTests.cs`, `FoundationPlayModeTests.cs`, `PC_RPAsset.asset`, `EditorBuildSettings.asset`, `ProjectSettings.asset`, `TagManager.asset`, `docs/CONTROLS.md`, `docs/DECISIONS.md`, `docs/SETUP.md`, `docs/STATUS.md`.
- **New untracked source/asset/doc files:** `TerrainGenerator.cs`, `EnvironmentTestSetup.cs`, `TerrainPlaceholderTarget.cs`, `EnvironmentBenchmarkRunner.cs`, `EnvironmentTest.unity`, `Settings/Environment/*`, `Settings/EnvironmentMaterials/*`, `Settings/EnvironmentTextures/*`, `EnvironmentTestEditModeTests.cs`, `EnvironmentTestPlayModeTests.cs` (all with `.meta`, `0` missing `.meta`), `docs/ENVIRONMENT.md`, `docs/releases/IF-003.md`, `ARCHITECT_REVIEW.md`.
- **Storage:** `48Gi` free on `/System/Volumes/Data`; workspace `1.4G` (`Game/Library/` `1.2G`, `Game/Builds/` `180M`, `Game/Logs/` `21M`, `Game/Assets/` `2.6M`, `Game/ProjectSettings/` `152K`, `Game/Packages/` `16K`).

## 6. Product owner manual acceptance (`23/23` PASS, 2026-12-23)
- **Terrain and environment:** `5/5` PASS
- **Tank movement:** `7/7` PASS
- **Camera behavior:** `6/6` PASS
- **General functionality:** `5/5` PASS
- **Benchmark shortcuts:** `F9` / `F10` confirmed working via `Fn+9` / `Fn+0` on RK65 keyboard; proposed `Ctrl+B` and `Ctrl+Shift+B` alternative shortcuts **withdrawn** (not implemented).

## 7. Blueprint deviations & remaining limitations
- Adjusted ramp Z centers (`166/128/88`), runs (`22/18/12 m`), and `UnevenMaxX` (`146 m`) to keep every heightmap cell `≤33.03°` while preserving `Ramp20` at `z=128` and seed `20260301`.
- Raised `PC_RPAsset.m_ShadowDistance` from `50 m` to `100 m`.
- Updated `FoundationInputAndCameraTests` / `FoundationPlayModeTests` startup assertions for default `EnvironmentTest` target while retaining `FoundationTest` transition coverage.
- Windows `x64` build & runtime remain **BLOCKED** (deferred).
- Independent architect review is **pending** (owner acceptance `23/23` complete).
- Carry-forwards: `PlayerInputReader.IsInputActive` asset-availability note (IF-002), process-scoped `XDG_CACHE_HOME` CLI workaround (ADR-007), harmless headless licensing access-token warning.
- Temporary placeholder visuals and movement remain scoped to IF-003 (no tank physics, suspension, combat, AI, networking, or IF-004 code).

## 8. Closeout addendum (2026-12-23 — Architect approved, macOS scope)
- Independent architect approved IF-003 / v0.03 (`IronFrontier-v0.03-ArchitectReview.zip`, SHA-256 `8ba456b8f6c1e98846898028df790349cc1883c7a8c01d626172e513dd04dfdc`), subject to benchmark Findings A & B.
- **Finding A resolved (`EnvironmentBenchmarkRunner.cs`):** Replaced commanded route accumulation with actual measured XZ displacement (`actualHorizontalDistanceMeters`), `waypointsReached` (with closed-loop duplicate wrap deduplication), `completedRouteLaps`, and `meaningfulRouteTraversal` in JSON/CSV.
- **Finding B resolved (`EnvironmentBenchmarkRunner.cs`):** Added `_isFinalizing` guard blocking restart during post-measurement screenshot capture/restoration, `try/catch/finally` control restoration on cancel, disable, and I/O failure (`F9`/`F10` preserved; `Ctrl+B` shortcuts withdrawn).
- **Final closeout verification:** Idempotency PASS (`changed=False`), `25/25` EditMode (`0.206 s`) + `34/34` PlayMode (`4.414 s`) = **`59/59` PASS**, macOS ARM64 build PASS (`188,202,330 B` / `180M`, `4.10 s`, `0` warn/err). Final benchmarks: `720p` **`982.6 FPS`** (`1.02 ms`, `468.05 m`, `8` wp, `1` lap, `meaningful=true`, `59,031` frames); `1080p` **`453.3 FPS`** (`2.21 ms`, `468.16 m`, `8` wp, `1` lap, `meaningful=true`, `27,243` frames).
- Local checkpoint authorized on `main` as annotated tag `v0.03`. Windows `x64` build/runtime remain deferred (`BLOCKED`).
