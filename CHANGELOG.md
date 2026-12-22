# Changelog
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
