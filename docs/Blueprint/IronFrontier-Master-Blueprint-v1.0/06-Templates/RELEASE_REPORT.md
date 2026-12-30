# Release report — TEMPLATE
## Executive verdict
Milestone / version / state / exact candidate / approval status: [ ]. State one of IN_PROGRESS, ENGINEERING_VERIFIED, READY_FOR_OWNER, OWNER_ACCEPTED, RELEASED. List blockers first. Do not present a pending candidate as released.

## Baseline and changes
Previous accepted checkpoint, branch/commit, exact scope and affected requirements, approved deviations, files/components and architecture decisions: [ ].

## Required traceability
Attach filled `REQUIREMENTS_TRACEABILITY.csv` and `QA_REPORT.json` (set template=false for actual run). Each requirement: expected, actual, implementation ref, test IDs, evidence paths/hashes, status and reviewer. Every N/A justified and approved; every blocked item has next action. Never manufacture evidence.

## Results
| Gate | Status | Evidence / notes |
|---|---|---|
| G01–G10 (one row each in actual report) | PENDING | [ ] |

Test totals and failures/skips; actual standalone launch and 3P scenario results; rendered captures and audio review capability; performance raw runs and comparable deltas; asset register changes, licenses and memory; build path/launcher, full bundle manifest, Git commit and dirty status; defects P0–P3, approved deferrals; exact reproduction commands and evidence index. State what was not verified (e.g. Windows/WAN, actual audio listening).

## Owner acceptance and closure
Attach concise OWNER_ACCEPTANCE sheet, with build identity and suggested route. Report actual accepted/blocked decision and date only when observed. After approval record local merge/tag, preserved prior checkpoints, status/roadmap/changelog/debt updates. No remote push or next milestone without approval.
