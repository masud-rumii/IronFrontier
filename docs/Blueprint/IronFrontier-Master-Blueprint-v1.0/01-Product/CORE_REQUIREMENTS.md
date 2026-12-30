# Canonical core requirements
These are the latest 17 parent IDs from the consolidated roadmap. The child IDs below are permanent anchors; milestone-specific acceptance requirements may add suffixes or further IDs. Do not repurpose IDs. Earlier conversational CORE-01–15 drafts used different numbering: reconcile old IDs by meaning, retain original references and record a migration crosswalk before adopting this list. A requirement due later is NOT YET DUE in the roadmap; never mark its implementation PASS merely because it is documented.

| Parent | Anchor | Requirement | Acceptance intent | Evidence | Target checkpoint |
|---|---|---|---|---|---|
| CORE-01 | ENV-001 | Bangladesh-inspired world | Recognizable local visual identity; compressed fictional spaces with cohesive terrain, materials and lighting. | Native route capture; local identity review; license audit | v0.26 prototype; v0.50 production |
| CORE-02 | MOVE-001 | Vehicle weight | Responsive acceleration, braking and turning; preserve Agile C authority and accepted contact behaviour. | Repeatable movement trace; owner handling comparison | v0.26 |
| CORE-03 | MOVE-002 | Suspension and tracks | Presentation follows movement and uneven terrain without visible sliding, clipping or unstable body motion. | Flat and terrain routes; wheel/track/hull capture | v0.26 |
| CORE-04 | CAM-001 | Camera | Responsive orbit, zoom, mode transitions, obstacle avoidance and bounded shake; no authority changes. | Camera trace, near-wall/mode tests and video | v0.26 |
| CORE-05 | FIRE-001 | Firing sensation | One accepted game event produces coherent audio, flash, recoil, camera feedback and smoke; no duplicates. | Event timeline and audiovisual capture | v0.26 |
| CORE-06 | AUD-001 | Combat audio | Convincing sound at comparable loudness; local/remote distinction, independent volume, no clipping or excessive startup. | Matched previews, mix capture, audio voice telemetry and listening | v0.26 |
| CORE-07 | AIM-001 | Targeting | Reticle and range reflect current game state; correct vehicle-linked indicators and occlusion rules; preserve MinimalDynamic. | Input replay, target identity/visibility tests, capture | v0.26 |
| CORE-08 | VFX-001 | Impact and destruction | Distinct fictional surface feedback, transparent smoke/fire, consistent destroyed state and cleanup. | Surface fixtures, lifecycle tests, rendered sequences | v0.24 review; v0.28 |
| CORE-09 | VOICE-001 | Crew feedback | Natural English/Bangla original clips, accurate outcome, priorities and repeat limits; independent language/mute. | Event matrix, native audio, fluent listening | v0.26 |
| CORE-10 | PLAY-001 | Accessible gameplay | Learnable training, enjoyable AI and 5v5 matches with clear objectives and results. | Training completion, match scenarios and player tests | v0.26–0.85 |
| CORE-11 | UI-001 | Minimal interface | Readable, state-correct HUD and menus, no unnecessary decoration or input interference. | Resolution and state captures; usability review | v0.26 onward |
| CORE-12 | NET-001 | Offline/multiplayer consistency | Authoritative game state, no duplicated or stale presentation events; reconnect and reset work. | Actual standalone process tests, event/state comparisons | each relevant milestone |
| CORE-13 | PERF-001 | Performance | Preserve controlled baseline; profile realistic scenes separately; bounded resources and no unexplained growth. | Comparable benchmarks, p95/p99 frame time and resource traces | every candidate |
| CORE-14 | ARCH-001 | Maintainable architecture | Shared simulation and presentation boundaries, documented contracts, configurable policies, no test authority in release. | Code review, dependency audit, negative tests | every candidate |
| CORE-15 | ASSET-001 | Commercial asset rights | Zero-cost target, verified licenses, provenance and attribution; no unauthorized extraction or downloads. | Register, license records, hashes, import review | every import |
| CORE-16 | PLAT-001 | Platform strategy | Windows and macOS verified independently; mobile-ready abstractions; console work deferred. | Native platform smoke/performance matrix | PC by v1.0; mobile later |
| CORE-17 | WORLD-001 | Fictional context | Fictional teams and non-operational composite maps; recognizable regional atmosphere without exact sensitive replicas. | Map/content review | every map |

Detailed quality rules are in `../02-Quality/GAMEPLAY_QUALITY_STANDARDS.md`. Each authorized milestone must identify impacted and regression-only IDs, exact scenarios, pass criteria, evidence and approver. Product owner and architect must approve material changes. Every release gate applies to the currently authorized scope; future-scope requirements cannot be silently dropped from the roadmap.
