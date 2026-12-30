# Development workflow
Owner: creative decisions, subjective acceptance, permissions and budget. Architect: requirement IDs, milestone scopes, contracts, evidence review and change control. Gemini: source audit, implementation, test automation, actual app evaluation where supported, bug fixing, build/report delivery. Architect review of submitted evidence is not independent source execution unless actually performed.

## Milestone procedure
1. Preflight: inspect source, Git status, branch, editor version, project paths, existing rules, installed assets, previous acceptance and test manifest. Preserve dirty/unrelated work and baseline. Identify blockers before editing.
2. Freeze milestone specification from template: requirements, dependencies, scope/exclusions, scenarios, thresholds, baseline, evidence, owner decisions. Review material architecture changes; ordinary edits don't need per-file approvals.
3. Implement smallest cohesive slices, with tests. Reuse existing components. For subjective audio design, prepare matched A/B/C previews before committing palette; continue unrelated authorized work if waiting for decision. Do not create many cosmetic releases.
4. Run focused tests during iteration; then full final-source suite. Build actual candidate, run standalone scenarios and record native captures, inspect them where capable. Fix reproducible P0/P1 failures and rerun. Bound autonomous loop: proposed up to three repair/retest attempts for the same unresolved failure, then report root-cause evidence and blocker; not three attempts total per milestone.
5. Freeze final candidate and collect immutable evidence, hash full build and retain logs. Mark engineering verified only if G01–08 met. Architect reviews matrix; one short owner playtest after readiness, except early palette approval. Record precise outcomes; feedback becomes regression tests where possible.
6. Close local release only after owner/architect approval: version-specific build, commit, merge/tag as authorized, status/roadmap/changelog/debt update. Do not begin next milestone automatically. No remote pushes by default.

## Living records
Keep one authoritative copy of status, changelog, roadmap, technical architecture/ADRs, asset register, debt and actual traceability. Blueprint is controlled specification; living evidence is not duplicated inside it. On conflict, record both paths and request decision. Changes to blueprint require versioned revision and approval, not silent edits. Do not treat future targets as already implemented.
