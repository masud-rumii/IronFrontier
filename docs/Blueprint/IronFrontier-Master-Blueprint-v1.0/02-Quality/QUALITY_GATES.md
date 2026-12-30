# Release quality gates
| Gate | Required proof | Failure handling |
|---|---|---|
| G01 | All authorized IDs traced to implementation and checks | Missing row blocks |
| G02 | Full required unit/integration/regression suite, no unjustified skips | Fix and rerun final candidate |
| G03 | Actual native app launch, normal entry and applicable scenario runs | Headless/Editor alone insufficient |
| G04 | Actual rendered visual evidence, defects resolved | Uninspected required output PENDING/BLOCKED |
| G05 | Actual audio and audiovisual evidence, listening where required | No inferred listening pass |
| G06 | Applicable actual connected process tests, authority and parity | Local tests not WAN proof |
| G07 | Comparable performance and resource checks, stability/soak | Regressions investigated; approved exception only |
| G08 | Verified asset provenance, licensing and attribution | Unverified asset quarantined |
| G09 | Architect review of traceability, evidence and contract changes | Missing evidence returned |
| G10 | Focused owner experiential acceptance | No inferred or fabricated acceptance |

Status vocabulary for checks: PASS (evidence supports), FAIL (contradiction), PENDING (not yet performed), BLOCKED (cannot perform, reason/next action), NOT_APPLICABLE (approved rationale). Severity: P0 crash/corruption/security/invalid authority; P1 core requirement failure or major regression; P2 moderate defect; P3 minor polish. P0/P1 block acceptance. P2 may defer only with approved owner/architect rationale and due milestone; P3 batch. Mandatory FAIL/PENDING/BLOCKED prevents engineering verified, except explicitly authorized scope waiver that does not falsely mark the check PASS. G09/G10 are external review gates and remain PENDING until performed.

State machine: IN_PROGRESS -> ENGINEERING_VERIFIED (G01–08 pass or approved N/A) -> READY_FOR_OWNER (G09 passed, G10 pending) -> OWNER_ACCEPTED (G10 passed) -> RELEASED (local release checkpoint and records complete). A candidate may be delivered as blocked for review, never mislabeled verified. Rebuild after fix invalidates affected evidence; rerun final release suite and preserve hashes. No merge/tag before required acceptance; no remote push without permission.
