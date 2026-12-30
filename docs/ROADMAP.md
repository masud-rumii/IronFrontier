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
- IF-010 / v0.18.4: combat interaction foundation (`CombatTest.unity`, `Combat` input map, `LMB` fire/hold, auto-reload `2.4 s`, `64/64` swept projectile pool, 6 primitive targets, `ReleaseStartupConfig` direct launch, elevated TP + aim-point convergence, close-range `2 m`/point-blank fix, **`MinimalDynamic` + `MinimalReticleRingGraphic` 40-dot progressive ring accepted default**, `F5` reset). *(accepted — `12/12` `v0.18` + owner approved `v0.18.4`, `199/199` tests PASS, tags `v0.18` & `v0.18.4`)*
- IF-011 / v0.20: abstract vehicle & target health, damage, hit feedback, inward-pointing HUD labels, 3-player server-authoritative combat networking, cosmetic projectile hit cleanup, aim-point convergence, and multiplayer stabilization. *(accepted, tag `v0.20`, `main @ ff2cdc4`, `v0.20-rc2` SHA-256 `1bf2f28d…`, `213/213` PASS, `6/6` scenarios, `600 s` soak, owner `10/10 PASS`; 60-min soak & 30-min manual test explicitly NOT RUN)*
- v0.20.1: neutralized engine audio & exhaust lifecycle shutdown/restore, anti-wallhack LOS gating, and 10-slot world-anchored overhead HP bars for visible remote vehicles (zero reticle-bar stealing). *(accepted, tag `v0.20.1`, `v0.20.1/IronFrontier.app` SHA-256 `c494c725…`, `213/213` PASS, `6/6` scenarios)*
- v0.20.2: startup audio `-6 dB`, dynamic `MinimalDynamic` reticle expansion/settling (visual-only until Option 2 authoritative dispersion is approved), shared `280 m` range constant, and fixed `60 Hz` cosmetic projectile parity. *(accepted, tag `v0.20.2`, `v0.20.2/IronFrontier.app` SHA-256 `549c12b4…`, `217/217` PASS, `6/6` scenarios)*
- v0.20.3: further startup audio `-6 dB` + full playback path audit, and controlled `VehicleContactResolver` dynamic vehicle-to-vehicle contact. *(accepted, tag `v0.20.3`, `v0.20.3/IronFrontier.app` SHA-256 `2feca795…`, `225/225` PASS, `6/6` scenarios)*
- IF-012 / v0.22: shared combat audio & procedural VFX (muzzle flash, illumination, barrel recoil, subtle camera kick, smoke, dust, sparks, environmental impacts, 5 CC0 runtime clips). *(accepted, tag `v0.22`, `v0.22/IronFrontier.app` SHA-256 `8ca853a0…`, `229/229` PASS, `6/6` scenarios, `1.766 MiB / 4.0 MiB` audio)*
- IF-013 / v0.24: authoritative vehicle destruction lifecycle, cinematic explosion/smoke/burning-wreck VFX (`Cinematic Explosions FREE` selective flipbooks + `unfa 231765`), spectator mode, and configurable training arena respawn. *(authorized)*
- IF-014 / v0.26–IF-015 / v0.28: training experience → integrated verification & Phase 3 exit. *(not yet authorized)*

Later phases, directional only: Phase 4 offline AI and match loop; Phase 5 first polished offline vertical slice (target v0.60, not a delivery promise); Phase 6 online 5 vs 5, session flow and network hardening; Phase 7 production polish, content, optimization and release. Specific milestone numbers, scope and budgets to be designed after each phase is accepted. Do not implement future phases until authorized.
