# Changelog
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
