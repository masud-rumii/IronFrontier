# Master roadmap — 12 remaining milestones
Baseline: IF-013/v0.24 reported implemented, not yet accepted. Before any milestone: reconcile its report, confirm owner acceptance, preserve the checkpoint. Framework integration is a prerequisite task, not a new game version. Versions below are proposed planning labels, not existing tags; assign formal IDs to later phases at authorization.

| Milestone | Version | Scope | Expected objective | Dependency | Exit evidence |
|---|---|---|---|---|---|
| IF-014 | v0.26 | Immersive gameplay + proving ground | Cohesive firing/audio/camera, crew voice, movement presentation, training and small fictional local terrain; automated QA demonstration | Accepted IF-013; voice/audio approvals; sandbox scope | Recorded native route; A/B/C selection; correct outcome feedback; parity and budget |
| IF-015 | v0.28 | Integrated Phase 3 exit | Whole combat experience, stable lifecycle, two sandboxes, repeatable release suite | IF-014 acceptance | No P0/P1; full regression; owner combat-feel acceptance |
| Phase 4A | v0.30 | AI vehicle foundation | AI uses same gameplay interface; navigation, obstruction and recovery | Phase 3 exit | Repeatable AI movement and valid inputs; no authority bypass |
| Phase 4B | v0.35 | AI behaviour | Varied fictional gameplay behaviours and difficulty; teammate awareness | AI foundation | Seeded scenarios; stuck/recovery rates; fair behaviour; owner fun review |
| Phase 4C | v0.40 | Offline 5v5 | Teams, start/end, objectives, elimination policy, results and restart | AI behaviour | Full matches complete without invalid state; deterministic outcome checks |
| Phase 5A | v0.45 | Environment framework | Reusable fictional local terrain, architecture, roads, vegetation, materials and sound | Offline match baseline; approved assets | Asset and performance pipeline; scene validation; reusable kits |
| Phase 5B | v0.50 | First Dhaka-inspired map | Purbachal-inspired compact polished map; balanced fictional game space | Environment framework | Native complete matches; local identity and performance review |
| Phase 5C | v0.60 | Offline vertical slice | Complete menus/settings and representative map/vehicle selection; additional content if justified | One polished map; stable offline match | External demo acceptance; Windows/macOS smoke where available |
| Phase 6A | v0.70 | Internet infrastructure | Dedicated authoritative sessions, lobby, reconnect, latency and security | Offline slice; hosting and cost approval | Real multi-host WAN/LAN tests; auth and load checks |
| Phase 6B | v0.85 | Online 5v5 beta | Complete match flow, matchmaking, private/public sessions; progression only if approved | Network infrastructure | 10-client real connected scenarios, fairness and stability; beta feedback |
| Phase 7A | v0.95 | Commercial beta | Optimization, graphics/settings, accessibility, balancing, external testing and license audit | Online beta; target hardware defined | Platform matrix, release soak, external quality and accessibility review |
| Phase 7B | v1.0 | PC release | Windows/macOS distribution, update plan, support and production readiness | All release gates; distribution and operating budget approval | Signed-off launch candidate, platform compliance and rollback plan |

## Acquisition gates
v0.26: evaluate existing audio/VFX, original licensed crew voices and minimal local textures/props only if justified. v0.45: local architecture and environment kit, terrain materials, vegetation. v0.50: additional local props and ambience only for identified gaps. v0.60: more vehicles/maps only after first polished slice. Do not buy or download assets without approval. Maintain one realistic presentation sandbox and unchanged engineering benchmark arena. Do not substitute the small test ground for the production map.

## Control scope
No AI before Phase 3 exit; no full production city in IF-014; no networking expansion before Phase 6 unless necessary to preserve existing contracts. No mobile implementation or consoles during PC plan. A roadmap change needs an impact note (quality, test, resources, dependencies), architect review and owner approval if material. Batch P2/P3 polish instead of multiplying versions. Do not silently defer a core requirement; identify its next due milestone.
