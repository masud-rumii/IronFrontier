# Changelog
## v0.03 (IF-003 — accepted, macOS scope) — 2026-12-23
- Independent architect approved IF-003 / v0.03 for the authorized macOS scope; archived review record at `docs/reviews/IF-003-ARCHITECT_REVIEW.md`; ADR-009 accepted; tagged `v0.03` on `main`.
- **Benchmark closeout fixes (`EnvironmentBenchmarkRunner.cs`):** Added actual measured horizontal displacement (`actualHorizontalDistanceMeters`), `waypointsReached` (with closed-loop wrap deduplication), `completedRouteLaps`, and `meaningfulRouteTraversal` to JSON/CSV; added `_isFinalizing` guard blocking restart during screenshot capture/restoration plus guaranteed control restoration on cancel, disable, and output I/O failure. Added 2 focused PlayMode tests (`EnvironmentTest_Benchmark_ReportsActualTraversalMetricsAndResetsBetweenRuns`, `EnvironmentTest_Benchmark_RestoresControlOnDisableAndOutputFailure`).
- Final closeout verification: idempotency PASS (`changed=False`), **`25/25` EditMode (`0.206 s`) + `34/34` PlayMode (`4.414 s`) = `59/59` PASS**, `0` CS errors/warnings, macOS `ARM64` `Mono` `Metal` dev build PASS (`188,202,330 B` / `180M`, `4.10 s`, `0` warn/err), and final untruncated benchmarks PASS (`720p`: **`982.6 FPS`**, `1.02 ms`, `468.05 m`, `8` waypoints, `1` lap, `meaningful=true`; `1080p`: **`453.3 FPS`**, `2.21 ms`, `468.16 m`, `8` waypoints, `1` lap, `meaningful=true`).
- **Product owner acceptance (`23/23` PASS, 2026-12-23):** Terrain & environment `5/5`, Tank movement `7/7`, Camera behavior `6/6`, General functionality `5/5`. `F9`/`F10` benchmark shortcuts confirmed via `Fn+9`/`Fn+0` on RK65 keyboard; proposed `Ctrl+B`/`Ctrl+Shift+B` alternative shortcuts withdrawn (not implemented).
- Added deterministic `256×256 m` test terrain (`TerrainGenerator.cs`, `EnvironmentTestSetup.cs`, `seed = 20260301`, `257×257` heightmap, `40 m` range, flat pad, `10°/20°/30°` slopes, seeded hills `1.29–21.92 m`, uneven ground `~0.65 m` half-span, `458.1 m` graded/painted gravel road loop, primitive structures incl. `OverheadArch` and `6.0 m` `NarrowPassage`, perimeter boundaries).
- **Owner playtest corrections (2026-12-23):**
  - Fixed `TerrainGenerator.cs` west road trench (`79.0°` cut through Ridge A) and steep ramp side-skirts (`55.6°–72.7°`) by routing road grading smoothly over natural hill flanks (`22 m` shoulder), feathering the structures apron (`18 m`), widening ramp Z spacing (`166`, `128`, `88`), shortening runs (`22`, `18`, `12 m`), and combining eased side embankments (`max(12 m, rise × 3.1)`) by max delta. Max slope across all `256×256` cells dropped from `79.0°` (`3,192` cells `> 35°`) to **`33.03°`** (**`0` cells `> 35°`**).
  - Fixed `EnvironmentTestSetup.EnsureTerrainData` to create `TestTerrainData.asset` before assigning `TerrainLayers`/alphamaps and update existing terrain in-place (preserving GUID `f6660fe0beb094b95adbf476fa98444f`), restoring previously unrendered gravel road and earth slope splat layers and re-grounding `OverheadArch` and perimeter posts below lowest footprint corners.
  - Fixed `ThirdPersonOrbitCamera.cs` to clamp both pivot and final post-smoothing camera positions above `Terrain.SampleHeight` + near-clip clearance, ray-sample against single-sided terrain backfaces, and optionally clamp XZ within arena boundaries (enabled only in `EnvironmentTest`).
  - Fixed `TerrainPlaceholderTarget.cs` with **kinematic heading-relative hull steering** (`W`/`Up` forward `8.0 m/s`, `S`/`Down` reverse `5.5 m/s`, `A`/`Left` and `D`/`Right` rotate hull left/right `60°/s`, zero sideways strafing, in-place rotation, simultaneous turn + move), rotated `OverlapBox`/`BoxCast` collision and rotated arena-bounds clamping (preventing turning into walls), rotated 5-point footprint ground sampling (`±1.55 × ±2.25 m`), `maxTraversableSlopeDegrees = 36°` uphill raycast rejection, `TerrainCollider` SphereCast initial-overlap bypass, `maxVisualTiltDegrees = 34°` hull-local surface tilt, `heightSmoothTime = 0.03 s` with anti-sink floor clamp, and short-cast-first `SnapToGroundImmediate()` (caught and fixed roof-snap onto `OverheadArch` deck during visual verification). Preserved `PlaceholderTestTarget.cs` and `FoundationTest.unity` untouched.
  - Updated `EnvironmentBenchmarkRunner.cs` to steer along `env_road_loop_v1` (saving/restoring hull rotation on completion/cancel) and added opt-in `-ironfrontier-capture-shots` / `-ironfrontier-capture-quit` CLI capture mode; added 16 targeted regression tests (`3` EditMode + `13` PlayMode).
- Verified **`25/25` EditMode + `32/32` PlayMode = `57/57` PASS**, `0` CS errors/warnings, idempotency PASS (`changed=False`), macOS `ARM64` `Mono` `Metal` dev build (`188,199,662` bytes / `180M`, `5.43 s`), 5 before-fix + 14 after-fix standalone Metal screenshots visually inspected, and real untruncated benchmarks on Apple M4: `720p` avg **`966.8 FPS`** (`1.03 ms`, P99 `1.71 ms`, 1% low `544.4 FPS`, `58,007` frames); `1080p` avg **`452.7 FPS`** (`2.21 ms`, P99 `2.71 ms`, 1% low `349.3 FPS`, `27,160` frames).
- Generated six procedural `256×256` textures, three `TerrainLayer` assets, URP Terrain Lit / Lit materials, and procedural skybox (zero external assets).
- Registered collision layers `Terrain` (`8`), `Environment` (`9`), and `PlayerPlaceholder` (`10`); increased `PC_RPAsset` shadow distance from `50 m` to `100 m`.
- Updated `Bootstrap.unity` standalone target to `EnvironmentTest` (`[0] Bootstrap`, `[1] FoundationTest`, `[2] EnvironmentTest`); added `docs/ENVIRONMENT.md`, `docs/releases/IF-003.md`, `ARCHITECT_REVIEW.md`, and `IronFrontier-v0.03-ArchitectReview.zip`. No Git commit/tag created yet.

## v0.02 (IF-002 — accepted, macOS scope) — 2026-12-23
- Architect and product owner approved IF-002 / v0.02 for the authorized macOS scope; tagged `v0.02` on `main`.
- Archived review summary at `docs/reviews/IF-002-ARCHITECT_REVIEW.md`; ADR-008 accepted.
- Fresh closeout verification: `14/14` EditMode (`if002-closeout-editmode.xml`), `11/11` PlayMode (`if002-closeout-playmode.xml`), `0` CS errors/warnings, `44/44` direct deps matched.
- Product owner passed all 12 original manual checks plus all 4 final recheck scenarios (HUD containment at multiple window sizes, mouse orbit/zoom responsiveness, pause/resume, focus-loss recovery).
- Windows `x64` build and runtime testing remain deferred (`BLOCKED`).
- Delivered in v0.02:
  - Added `Game/Assets/IronFrontier/Settings/IronFrontierInput.inputactions` (`Foundation` map: `Move`, `Look`, `Zoom`, `Pause`).
  - Added modular assemblies `IronFrontier.Runtime.Input`, `IronFrontier.Runtime.Presentation`, `IronFrontier.Runtime.UI`, and `IronFrontier.Tests.PlayMode` with strict runtime/editor separation.
  - Added `PlayerInputSnapshot`, `PlayerInputReader` (normalized diagonal Move, once-per-update `InputSystem.onAfterUpdate` delta sampling, `isActiveAndEnabled` check in `IsInputActive`, stale-state clear on `ConfigureAsset`, edge-triggered Escape pause/resume, unified focus-loss/suspension clearing & stuck-input guard), `PlaceholderTestTarget`, `ThirdPersonOrbitCamera`, `MinimalStatusHud` (auto-sizing `VerticalLayoutGroup` + `ContentSizeFitter` + `LayoutElement`), and `BootstrapSceneTransition`.
  - Added idempotent `FoundationTestSetup`, `FoundationTest.unity`, muted placeholder URP materials, and `DesktopBuildPipeline` (`BuildMacOS` ARM64 Mono Metal dev, `BuildWindows64` configured/blocked).
  - Added `FoundationInputAndCameraTests`, `FoundationPlayModeTests`, `FoundationInputRegressionTests` (reproduced 4 defects pre-fix, all 11/11 passing post-fix).
  - Added `docs/CONTROLS.md` and `docs/releases/IF-002.md`; updated `docs/SETUP.md`, `docs/DECISIONS.md` (ADR-005, ADR-008), and `docs/STATUS.md`.

## v0.01 (IF-001 — accepted) — 2026-12-22
- Architect review approved and IF-001 closeout completed; tagged `v0.01` on `main`.
- Added root-level `.gitignore` rules (`/[Ll]ibrary/`, `/[Tt]emp/`, `/IronFrontier-*-ArchitectReview.zip`), removed reconfirmed root `Library/` and `Logs/` preflight leftovers, and archived the review summary at `docs/reviews/IF-001-ARCHITECT_REVIEW.md`.
- Re-ran closeout EditMode tests (`6/6` passed, `0` failed, `0` skipped; `Game/Logs/if001-editmode-closeout.xml`) with `0` C# errors/warnings and `44/44` direct dependencies matching `packages-lock.json`.
- Initial IF-001 deliverables (2026-12-21):
  - Created `Game/` Unity `6000.7.1f1` (`d6f3d73be958`) project from local URP blank template `com.unity.template.urp-blank-17.3.2.tgz`.
  - Removed unused `com.unity.collab-proxy` and `com.unity.ide.rider` packages; explicitly pinned `com.unity.test-framework` `1.9.0`; preserved template URP assets and GUIDs.
  - Added modular assemblies `IronFrontier.Runtime.Core`, `IronFrontier.Editor`, and `IronFrontier.Tests.EditMode`.
  - Added `IronFrontierBootstrap`, idempotent `FoundationSetup` editor tool, `Bootstrap.unity` scene (index 0 in Build Settings), and 6 EditMode smoke tests.
  - Initialized local Git repository on `main` with `.gitignore` and `.gitattributes` (Force Text + Visible Meta Files verified).
  - Added `docs/SETUP.md` and `docs/releases/IF-001.md`; updated `docs/STATUS.md` and `docs/DECISIONS.md` (ADR-001, ADR-004, ADR-006, ADR-007 accepted).

## Blueprint 1.0 — 2026-12-21
- Initial documentation-only planning baseline for Phase 1.
- No game implementation or tests performed.
