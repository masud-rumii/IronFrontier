# IronFrontier — IF-002 / v0.02 Architect Review Summary

- **Prepared:** 2026-12-22
- **Archive:** `IronFrontier-v0.02-ArchitectReview.zip`
- **Branch / baseline:** `main` at commit `0511975746a226389bd47846340c77317a9a7b4d` / annotated tag `v0.01`
- **IF-002 commit / tag:** none (uncommitted; no commit, tag, or push performed)
- **Milestone scope:** IF-002 / v0.02 (Desktop, Input, Camera) only — IF-003 not started
- **Unity version:** `6000.7.1f1` (`d6f3d73be958`, Apple Silicon `arm64`, Metal, standard Mono)
- **Packages:** Unchanged from `v0.01` (`git diff Game/Packages/` is empty)
- **Primary reports included:** `docs/releases/IF-002.md`, `docs/CONTROLS.md`, `docs/SETUP.md`, `docs/STATUS.md`, `docs/DECISIONS.md`, `CHANGELOG.md`
- **Final test XML & logs included:**
  - `Game/Logs/if002-review-editmode.xml` & `if002-review-editmode.log`
  - `Game/Logs/if002-review-playmode.xml` & `if002-review-playmode.log`
  - `Game/Logs/if002-review-setup.log` & `if002-review-idempotency.log`
  - `Game/Logs/if002-review-build-macos.log`

---

## 1. Implementation Summary

- Created dedicated `IronFrontierInput.inputactions` (`Foundation` map, `KeyboardMouse` scheme) with `Move` (WASD + Arrows, `Vector2`), `Look` (`<Mouse>/delta`, `Vector2`), `Zoom` (`<Mouse>/scroll/y`, `Axis`), and `Pause` (`<Keyboard>/escape`, `Button`).
- Added modular runtime assemblies with zero runtime→Editor dependencies:
  - `IronFrontier.Runtime.Core`: preserved `IronFrontierBootstrap.cs` untouched; added `BootstrapSceneTransition.cs` (`loadOnlyOutsideEditor = true`) for explicit standalone startup flow (`Bootstrap` → `FoundationTest`, single active camera and audio listener).
  - `IronFrontier.Runtime.Input`: `PlayerInputSnapshot.cs` (immutable normalized value type) and `PlayerInputReader.cs` (isolated runtime action clone, single-subscription guard, teardown/disable cleanup, diagonal normalization, single-consumer transient `Look`/`Zoom` deltas, edge-triggered Escape pause/resume, focus-loss/suspension clearing, held-key guard preventing stuck movement on focus return).
  - `IronFrontier.Runtime.Presentation`: `PlaceholderTestTarget.cs` (temporary bounded ground-plane mover, camera-independent, replaced in Phase 2) and `ThirdPersonOrbitCamera.cs` (`8 m` default / `4–16 m` clamp, `25°` default / `10°–75°` clamp, `60°` FOV, `0.15 s` `SmoothDamp` follow, unrestricted yaw, mouse delta/scroll not multiplied by `deltaTime`, `ValidateConfiguration()`, cursor lock/unlock management, zero per-frame allocations).
  - `IronFrontier.Runtime.UI`: `MinimalStatusHud.cs` (uGUI `Text`, updates only on pause/focus change).
- Added Editor tooling:
  - `FoundationTestSetup.cs` — idempotent generator for `FoundationTest.unity`, muted placeholder URP materials, `PlaceholderTankRoot/VisualModel/{Hull,Turret,Barrel,LeftTrack,RightTrack}`, `CameraTarget`, `MinimalStatusHud`, `BootstrapSceneTransition` wiring, and Build Settings (`[0] Bootstrap`, `[1] FoundationTest`).
  - `DesktopBuildPipeline.cs` — `BuildMacOS` (`ARM64`, `Mono2x`, explicit `Metal`, `Development`, `1280x720` windowed) and `BuildWindows64` (`x64`, `Mono2x`, guarded against missing `windows-mono`).
- **Minor visual correction (`2026-12-22`):** Fixed `StatusPanel` clipping the final `Escape: Pause/Resume` line by replacing fixed `320x220` sizing with `VerticalLayoutGroup` (padding `20/20/18/18`, `childControlWidth/Height = true`, `childForceExpandWidth = true`, `childForceExpandHeight = false`), `ContentSizeFitter` (`PreferredSize`/`PreferredSize`), and `LayoutElement` (`minWidth = 280`) via idempotent `FoundationTestSetup.EnsureMinimalHudLayout`. Added PlayMode layout containment test and rebuilt the macOS `.app`.

---

## 2. Acceptance Criteria & Results

| Criterion | Status | Evidence |
|---|---|---|
| Zero C# compilation errors/warnings | PASS | `0` `error CS`, `0` `warning CS` across setup, idempotency, EditMode, PlayMode, and macOS build |
| 6 original IF-001 regression tests | PASS | All 6 passed in `if002-review-editmode.xml` |
| New IF-002 EditMode tests | PASS | 8/8 passed (`14/14` total EditMode) |
| New IF-002 PlayMode tests | PASS | 6/6 passed (incl. `InputTestFixture` + HUD containment) |
| Input lifecycle & subscription cleanup | PASS | Runtime clone, `_isSubscribed` guard, `OnDisable`/`OnDestroy` teardown |
| No stuck input on focus loss / return | PASS | PlayMode test + owner verified `Cmd+Tab` |
| Camera independence from target orientation | PASS | PlayMode test + owner verified >360° orbit |
| Frame-rate-independent movement | PASS | `Time.deltaTime` used for `PlaceholderTestTarget`; NOT used for mouse delta/scroll |
| Camera pitch (`10°–75°`) & zoom (`4–16 m`) constraints | PASS | EditMode tests + owner verified |
| `Bootstrap` → `FoundationTest` startup flow | PASS | PlayMode test + owner standalone `.app` launch |
| Exactly one active camera & audio listener | PASS | EditMode & PlayMode tests verify count == `1` |
| Idempotent `FoundationTest` setup | PASS | `if002-review-idempotency.log` reported `(no changes)` |
| HUD background contains all text lines | PASS (automated) / Recheck visual | Fixed via `VerticalLayoutGroup` + `ContentSizeFitter`; visual recheck recommended on rebuilt `.app` |
| Native `ARM64` macOS build (`Mono`, `Metal`) | PASS | `Mach-O 64-bit executable arm64`, `177M`, `0` errors/warnings |
| macOS runtime launch | PASS (initial) / Recheck HUD | 12/12 owner checks passed on initial build; visual HUD recheck recommended on rebuilt `.app` |
| Windows `x64` build & runtime | BLOCKED | `windows-mono` module not installed; no Windows environment |

---

## 3. Architecture & Assembly Dependency Changes

- `IronFrontier.Runtime.Core` → *(none)*
- `IronFrontier.Runtime.Input` → `IronFrontier.Runtime.Core`, `Unity.InputSystem`
- `IronFrontier.Runtime.Presentation` → `IronFrontier.Runtime.Core`, `IronFrontier.Runtime.Input`
- `IronFrontier.Runtime.UI` → `IronFrontier.Runtime.Core`, `IronFrontier.Runtime.Input`, `UnityEngine.UI`
- `IronFrontier.Editor` (`Editor` only) → `Runtime.Core`, `Runtime.Input`, `Runtime.Presentation`, `Runtime.UI`, `Unity.InputSystem`, `Unity.RenderPipelines.Universal.Runtime`, `UnityEngine.UI`
- `IronFrontier.Tests.EditMode` (`Editor` only, `UNITY_INCLUDE_TESTS`) → test runner + runtime assemblies + `Editor`
- `IronFrontier.Tests.PlayMode` (`UNITY_INCLUDE_TESTS`) → test runner + `Unity.InputSystem.TestFramework` + runtime assemblies (no `Editor` ref)

Zero circular dependencies; zero runtime→Editor references.

---

## 4. Actual Automated Test Results

- **EditMode (`Game/Logs/if002-review-editmode.xml`):** `result=Passed`, `total=14`, `passed=14`, `failed=0`, `inconclusive=0`, `skipped=0`, `duration=0.0535811s`
  - *IF-001 (6):* `BootstrapComponent_InitializesIdempotently`, `BootstrapScene_ContainsCameraDirectionalLightAndBootstrap`, `BuildSettings_IncludesEnabledBootstrapSceneAtIndexZero`, `EditorSerialization_IsForceText`, `RenderPipeline_IsActiveUniversalRenderPipeline`, `VersionControl_UsesVisibleMetaFiles`
  - *IF-002 (8):* `BootstrapScene_ContainsStandaloneTransitionComponent`, `BuildSettings_HasBootstrapFirstAndFoundationTestSecond`, `FoundationTestScene_HasRequiredHierarchyAndComponents`, `InputActionsAsset_DefinesRequiredFoundationActions`, `InputSnapshot_NormalizesDiagonalMoveMagnitude`, `OrbitCamera_AllowsUnrestrictedHorizontalYawWrap`, `OrbitCamera_ClampsElevationAndDistanceBounds`, `OrbitCamera_ValidatesInvalidConfigurationSafely`
- **PlayMode (`Game/Logs/if002-review-playmode.xml`):** `result=Passed`, `total=6`, `passed=6`, `failed=0`, `inconclusive=0`, `skipped=0`, `duration=0.4064803s`
  - `BootstrapScene_TransitionLoadsFoundationTestWithSingleCameraAndListener` (`0.278732s`)
  - `FoundationTest_CameraOrbitsIndependentlyAndConsumesTransientDeltas` (`0.027276s`)
  - `FoundationTest_FocusLossClearsInputAndPreventsStuckMovementOnReturn` (`0.022933s`)
  - `FoundationTest_HudPanelFullyContainsAllTextLinesAcrossStates` (`0.021977s`)
  - `FoundationTest_MoveNormalizesDiagonalAndStopsOnRelease` (`0.020271s`)
  - `FoundationTest_PauseTogglesOncePerPressAndBlocksInputUntilResumed` (`0.021240s`)

---

## 5. macOS Build Verification

- **Artifact:** `Game/Builds/macOS/IronFrontier.app` (excluded from Git & ZIP)
- **Architecture:** `Mach-O 64-bit executable arm64`
- **Config:** `ARM64`, `Mono2x`, explicit `Metal`, `Development`, `1280x720` windowed resizable
- **Rebuild result (`Game/Logs/if002-review-build-macos.log`):** `SUCCEEDED`, `sizeBytes=185291456` (`177M` on disk), `duration=3.19s`, `warnings=0`, `errors=0`
- **Windows:** `BuildWindows64` configured and guarded; **build and runtime both `BLOCKED`**.

---

## 6. Storage Measurements

- **`/System/Volumes/Data`:** `24Gi` available (`25600000` 1K-blocks; `154Gi` / `228Gi`, `87%`)
- **Workspace (`.`):** `1.3G` | **`Game/`:** `1.3G`
  - `Game/Library/`: `1.1G` (ignored)
  - `Game/Builds/`: `177M` (ignored)
  - `Game/Logs/`: `4.8M` (ignored)
  - `Game/Assets/`: `696K`
  - `Game/ProjectSettings/`: `152K`
  - `Game/UserSettings/`: `76K` (ignored)
  - `Game/Packages/`: `16K`

---

## 7. Changes & Git Diff Summary Against `v0.01`

- **Modified tracked files (`14`, `+187 / -40` lines):**
  - `CHANGELOG.md`, `docs/DECISIONS.md`, `docs/SETUP.md`, `docs/STATUS.md`
  - `Game/Assets/IronFrontier/Editor/IronFrontier.Editor.asmdef`
  - `Game/Assets/IronFrontier/Scenes/Bootstrap.unity`
  - `Game/Assets/IronFrontier/Tests/EditMode/IronFrontier.Tests.EditMode.asmdef`
  - `Game/ProjectSettings/{EditorBuildSettings,GraphicsSettings,MultiplayerManager,ProjectSettings}.asset`
  - `Game/Assets/Settings/{DefaultVolumeProfile,PC_RPAsset,UniversalRenderPipelineGlobalSettings}.asset` (Unity `BuildPlayer` serialization)
- **Untracked new files (`49`, total `63` `git status -uall` entries before `ARCHITECT_REVIEW.md` & ZIP):**
  - `docs/CONTROLS.md`, `docs/releases/IF-002.md`
  - `Game/Assets/IronFrontier/Settings/IronFrontierInput.inputactions` (+ `.meta`)
  - `Game/Assets/IronFrontier/Settings/PlaceholderMaterials/*.mat` (+ `.meta`)
  - `Game/Assets/IronFrontier/Runtime/Core/BootstrapSceneTransition.cs` (+ `.meta`)
  - `Game/Assets/IronFrontier/Runtime/{Input,Presentation,UI}/` (+ `.asmdef`, `.cs`, `.meta`)
  - `Game/Assets/IronFrontier/Editor/{FoundationTestSetup,DesktopBuildPipeline}.cs` (+ `.meta`)
  - `Game/Assets/IronFrontier/Scenes/FoundationTest.unity` (+ `.meta`)
  - `Game/Assets/IronFrontier/Tests/EditMode/FoundationInputAndCameraTests.cs` (+ `.meta`)
  - `Game/Assets/IronFrontier/Tests/PlayMode/` (+ `.asmdef`, `.cs`, `.meta`)
  - `Game/ProjectSettings/Packages/com.unity.dedicated-server/ContentSelectionSettings.asset` (Unity-generated during `BuildPlayer`; architect to confirm track vs ignore)
- **Packages diff (`git diff Game/Packages/`):** empty (unchanged from `v0.01`).
- **Exclusions check:** `Game/Library/`, `Game/Builds/`, `Game/Logs/`, `Game/UserSettings/`, `Game/.vscode/`, `*.csproj`, `*.slnx`, `IronFrontier-*-ArchitectReview.zip` all excluded by `.gitignore`. Zero secrets/credentials found.

---

## 8. Blueprint Deviations

1. **Standalone transition (`BootstrapSceneTransition`, proposed ADR-008):** `loadOnlyOutsideEditor = true` keeps `Bootstrap.unity` minimal in Editor Play Mode and preserves all 6 IF-001 tests while auto-loading `FoundationTest` in standalone builds.
2. **Cursor lock skipped in batchmode:** `ThirdPersonOrbitCamera.ApplyCursorState` skips `Cursor.lockState = Locked` when `Application.isBatchMode` so headless PlayMode runs cleanly.
3. **Auto-generated `ContentSelectionSettings.asset`:** Created automatically under `Game/ProjectSettings/Packages/com.unity.dedicated-server/` by Unity `6000.7.1f1` `BuildPlayer`.
4. **HUD layout correction:** Replaced fixed `320x220` panel sizing with `VerticalLayoutGroup` + `ContentSizeFitter` + `LayoutElement` `minWidth = 280` following owner visual feedback.
5. **Process-scoped `XDG_CACHE_HOME` (ADR-007):** Still required for headless CLI builds on `6000.7.1f1`.

---

## 9. Known Issues & Outstanding Limitations

- Windows `x64` build & runtime are **BLOCKED** (`windows-mono` not installed; no Windows test machine).
- Brief visual recheck of the rebuilt macOS `.app` (`Game/Builds/macOS/IronFrontier.app`) is recommended to visually confirm the updated HUD panel in Finder/Windowed launch (automated PlayMode layout containment test already passed).
- Non-blocking `[Licensing::Module] Error: Access token is unavailable; failed to update` still appears in headless CLI logs.
- Camera collision avoidance, production terrain, realistic tank physics, rotating turret/tracks, networking, and combat remain deferred to IF-003+.

---

## 10. Product Owner Manual Verification Results (Initial Build)

All **12/12** manual acceptance checks passed in both Unity Editor Play Mode and the standalone macOS `.app` prior to the minor HUD panel fix:
1. `FoundationTest` scene loads — PASS
2. Keyboard movement works — PASS
3. Movement stops on release — PASS
4. Diagonal movement behaves correctly — PASS
5. Independent camera orbit works — PASS
6. Camera follows smoothly — PASS
7. Scroll-wheel zoom works — PASS
8. Pitch and zoom limits work — PASS
9. Pause and resume work — PASS
10. Focus loss does not cause stuck movement — PASS
11. Play Mode exits successfully — PASS
12. Native macOS standalone application launches and controls work — PASS

*Visual follow-up:* Confirm the final `Escape: Pause/Resume` line now fits cleanly inside the dark HUD panel background after the `2026-12-22` rebuild.
