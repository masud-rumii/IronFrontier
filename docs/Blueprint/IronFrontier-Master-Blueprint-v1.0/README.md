# IronFrontier Master Blueprint v1.0
**Baseline date:** 2026-12-30 | **Type:** product and engineering governance package | **Status:** proposed for owner adoption, not a game release

## Start here
This package records the agreed direction and the proposed operating standards from the IronFrontier planning conversations. It contains no Unity code, executable, original media or asset files. All test results in the baseline are reported historical evidence, not independently reproduced. IF-013 implementation is reported finished by the owner, but its final report and acceptance are outstanding. Do not start IF-014 on that assumption alone.

## Installation (Mac)
1. Extract the ZIP. Open `/Users/mmrumii/Desktop/IronFrontier-Blueprint/` (verify the actual repository root with `git rev-parse --show-toplevel` in the project terminal).
2. Copy the extracted folder **as a folder** to `Docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/` under the repository root. Create `Docs/Blueprint/` if needed. Keep the package intact, including its nested `AGENTS.md`, for the initial audit. Do not copy it into `Game/Assets/`.
3. Open the repository root in Antigravity, not only `Game/`. Read [integration instructions](07-Integration/GEMINI_INTEGRATION_INSTRUCTIONS.md). The copyable initial audit prompt is in that file. Do not replace the existing root `AGENTS.md` manually; Gemini must merge it without weakening existing constraints, after the audit is reviewed.
4. Once the integration is approved, keep one canonical blueprint location and link existing living docs to it. Preserve historical records. Check effective agent rules in Antigravity. Integration is not authorization to implement IF-014 or change gameplay.

## Reading order and authority
- [Product vision](01-Product/PRODUCT_VISION.md), [core requirements](01-Product/CORE_REQUIREMENTS.md), [roadmap](01-Product/MASTER_ROADMAP.md), [platform strategy](01-Product/PLATFORM_STRATEGY.md).
- [Reference](02-Quality/VISUAL_AUDIO_REFERENCE.md), [gameplay standards](02-Quality/GAMEPLAY_QUALITY_STANDARDS.md), [quality gates](02-Quality/QUALITY_GATES.md), [performance](02-Quality/PERFORMANCE_STANDARDS.md).
- [Architecture](03-Engineering/ARCHITECTURAL_CONSTRAINTS.md), [workflow](03-Engineering/DEVELOPMENT_WORKFLOW.md), [assets](03-Engineering/ASSET_POLICY.md).
- [Automated QA](04-Testing/AUTOMATED_QA_STRATEGY.md), [manual acceptance](04-Testing/MANUAL_ACCEPTANCE_STRATEGY.md), [regressions](04-Testing/REGRESSION_TEST_CATALOG.md), [evidence](04-Testing/EVIDENCE_REQUIREMENTS.md).
- [Bangladesh strategy](05-Environment/BANGLADESH_ENVIRONMENT_STRATEGY.md), [proving ground](05-Environment/PURBACHAL_PROVING_GROUND.md).
- `06-Templates/` contains milestone, traceability CSV, QA JSON, release and owner acceptance templates (not results).
- [Current baseline](07-Integration/CURRENT_PROJECT_BASELINE.md), [integration instructions](07-Integration/GEMINI_INTEGRATION_INSTRUCTIONS.md), [draft IF-014](07-Integration/IF014_DRAFT_SCOPE.md).
- `AGENTS.md` is a **candidate** root rule file; `MANIFEST.sha256` lists package file hashes (excluding itself).

Owner-approved requirements outrank implementation preferences. Adopt this package explicitly; existing approved technical contracts remain binding until reconciled. Escalate conflicts rather than selecting the easier standard. The latest CORE-01–17 scheme in this package is canonical after adoption; retain historical ID mappings. Numerical targets identified as proposed require confirmation, not silent promotion. No absolute guarantee of game quality or bug freedom is claimed.
