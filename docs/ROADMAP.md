# Roadmap
Phase 1 milestones (completed — macOS ARM64 & localhost scope, tag `v0.05`):
- IF-001 / v0.01: Unity project, pinned stack, Git hygiene and bootstrap. *(accepted)*
- IF-002 / v0.02: desktop build profiles, input and third-person camera proof. *(accepted)*
- IF-003 / v0.03: test terrain, lighting and reproducible environment. *(accepted)*
- IF-004 / v0.04: shared command/state simulation and networking foundation. *(accepted)*
- IF-005 / v0.05: three-client synchronization proof, build automation, tests and Phase 1 handoff. *(accepted)*

Phase 2 milestones (completed — macOS ARM64 offline & 3-player localhost scope, tag `v0.16`):
- IF-006 / v0.10: custom tracked vehicle dynamics and suspension. *(accepted, tag `v0.10`)*
- IF-007 / v0.12: independent turret/barrel aiming and 3-player tracked multiplayer. *(accepted, tag `v0.12`)*
- IF-008 / v0.14: approved CC BY 4.0 Abrams tank asset, rigging, PBR, LODs, track/wheel animation, ground-contact fix, Agile C default, and exact SAT obstacle recovery. *(accepted, tag `v0.14`)*
- IF-009 / v0.16: Design A vehicle audio, lightweight environmental VFX, J/K preview ducking fix, integration polish, and Phase 2 exit report (`docs/PHASE-2-EXIT-REPORT.md`). *(accepted, tag `v0.16`)*

Phase 3 milestones (in progress — Blueprint approved with amendments 2026-12-28):
- IF-010 / v0.18: combat interaction foundation (`CombatTest.unity`, `Combat` input map, `LMB` fire/hold, auto-reload, `64/64` swept projectile pool, 6 primitive targets, `ReleaseStartupConfig` direct launch, elevated TP + aim-point convergence, **HUD B `MinimalMilitaryB` + compact distance label**, `F5` reset). *(accepted — `12/12` owner PASS, `193/193` tests PASS, tag `v0.18`)*
- IF-011 / v0.20–IF-015 / v0.28: damage/health & combat net → combat audio/VFX → destruction/respawn → combat HUD/training polish → integrated verification & Phase 3 exit. *(not yet authorized)*

Later phases, directional only: Phase 4 offline AI and match loop; Phase 5 first polished offline vertical slice (target v0.60, not a delivery promise); Phase 6 online 5 vs 5, session flow and network hardening; Phase 7 production polish, content, optimization and release. Specific milestone numbers, scope and budgets to be designed after each phase is accepted. Do not implement future phases until authorized.
