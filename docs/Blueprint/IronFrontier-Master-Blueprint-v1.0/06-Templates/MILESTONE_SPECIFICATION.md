# Milestone specification — TEMPLATE (not authorization)
- ID/version: [ ] | Status: DRAFT | Owner/architect approval: [ ]
- Baseline accepted commit/tag/build hash: [ ] | Branch: [ ] | Blueprint revision: [ ]
- Goal and expected player experience: [ ]
- Required dependencies, assets, rights and capability checks: [ ]
- Included changes: [ ] | Explicit exclusions: [ ]
- Existing invariants/contracts and impacted tests: [ ]
- Proposed architecture changes and approvals: [ ]

| Requirement ID | Parent CORE ID | Expected behaviour / tolerance | Test scenario and evidence | Required gate | Owner decision? |
|---|---|---|---|---|---|
| [ID] | [CORE-ID] | [measurable or explicit rubric] | [test + native + qualitative if relevant] | [G01–G10] | [yes/no] |

## Execution
1. Preflight and verify baseline; reconcile any blockers.
2. Implement authorized changes in coherent slices, add regressions.
3. Run focused then final full suites; actual native build and captures.
4. Fix within scope; repeat relevant checks. No silent scope/threshold changes.
5. Deliver traceability, evidence, performance and provenance, exact build paths, known limits.
6. Architect review then focused owner acceptance. Local release only when authorized.

## Acceptance matrix and stop conditions
List applicable gates and thresholds, test commands/fixtures, evidence paths, acceptance reviewer, timeouts, required hardware, deferred work and next milestone. Specify what constitutes P0/P1; no mandatory pending checks counted as passes. Stop for required approval, material architecture changes, unsupported capability or repeated blocker. No auto-advance.
