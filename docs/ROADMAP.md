# Roadmap (Living History Tracker)

Forward planning roadmap (12 remaining milestones from `IF-014` through `v1.0`) is canonically maintained in [MASTER_ROADMAP.md](Blueprint/IronFrontier-Master-Blueprint-v1.0/01-Product/MASTER_ROADMAP.md). This file records actual completed repository checkpoints and active milestone status.

## Phase 1 — Technical Foundation *(completed, macOS ARM64 & localhost scope, tag `v0.05`)*
- `IF-001 / v0.01`: Unity project, pinned stack, Git hygiene and bootstrap. *(accepted, `0511975`)*
- `IF-002 / v0.02`: desktop build profiles, input and third-person camera proof. *(accepted, `e73a20d`)*
- `IF-003 / v0.03`: test terrain, lighting and reproducible environment. *(accepted, `2c7f212`)*
- `IF-004 / v0.04`: shared command/state simulation and networking foundation. *(accepted, `7940a9d`)*
- `IF-005 / v0.05`: three-client synchronization proof, build automation, tests and Phase 1 handoff. *(accepted, `f9b84c4`)*

## Phase 2 — Tracked Vehicle, Turret, Asset & Audio/VFX *(completed, macOS ARM64 offline & 3P localhost scope, tag `v0.16`)*
- `IF-006 / v0.10`: custom tracked vehicle dynamics and suspension. *(accepted, `969c387`)*
- `IF-007 / v0.12`: independent turret/barrel aiming and 3-player tracked multiplayer. *(accepted, `57302fb`)*
- `IF-008 / v0.14`: approved CC BY 4.0 Abrams tank asset, rigging, PBR, LODs, ground-contact fix, `Agile C` default, SAT obstacle recovery. *(accepted, `a7b34ff`)*
- `IF-009 / v0.16`: Design A vehicle audio, lightweight environmental VFX, `J`/`K` preview ducking fix, Phase 2 exit report (`docs/PHASE-2-EXIT-REPORT.md`). *(accepted, `aa40753`)*

## Phase 3 — Combat and Feedback *(in progress)*
- `IF-010 / v0.18`–`v0.18.4`: combat interaction foundation, direct launch, close-range fix, **`MinimalDynamic`** accepted default. *(accepted, `dfa8cd3` / `76f9d49`)*
- `IF-011 / v0.20`: health, damage, hit feedback, inward-pointing HUD labels, 3P combat networking, stabilization. *(accepted, `ff2cdc4`; 60-min soak & 30-min manual test NOT RUN)*
- `v0.20.1`: neutralized engine/exhaust shutdown/restore, LOS gating, 10-slot world-anchored overhead HP. *(accepted, `c01f41d`)*
- `v0.20.2`: startup audio `-6 dB`, dynamic aiming reticle, `280 m` range constant, fixed `60 Hz` cosmetic projectiles. *(accepted, `2624a9e`)*
- `v0.20.3`: further startup audio `-6 dB` (`0.18`), `VehicleContactResolver` dynamic contact. *(accepted, `1183a89`)*
- `IF-012 / v0.22`: shared combat audio (5 CC0 runtime clips, 0 clipped samples) & procedural VFX. *(accepted & tagged `v0.22` @ `a0da4e3`; retroactive report: [docs/releases/IF-012.md](releases/IF-012.md))*
- **`IF-013 / v0.24`**: authoritative destruction lifecycle, selective Mirza Beig flipbooks + `unfa 231765`, spectator mode, configurable training respawn, offline parity, health consistency telemetry, and QA runner. *(`RELEASED` — tag **`v0.24`**, accepted binary `v0.24-rc2` @ `8188754ce8…`, `G09 APPROVED`, `G10 ACCEPTED` 6/6, `239/239` tests, `6/6` 3P `18/18` HP consistency, `NV-013-01..05` PASS; report: [docs/releases/IF-013.md](releases/IF-013.md))*
- **`IF-014 / v0.26` (CP1–CP5)**: *`IN_PROGRESS` — macOS ARM64 candidate **`v0.26-cp5`** awaiting `G09` architect review and `G10` owner playtest/acceptance.* Integrates all 16 English Speechma crew voice recordings (`IF-ASSET-011`, Hybrid Intercom DSP, `-3 dBFS` peak; Bangla deferred), new `OperationMonsoon.unity` fictional battlefield presentation scene (*Operation Monsoon — Abandoned District*, preserving `PurbachalProvingGround.unity` and `CombatTest.unity`), and redesigned firing/impact/destruction VFX. `256/256` tests PASS, `6/6` 3P localhost parity, controlled engineering benchmarks PASS, `159.47 FPS` 10v 1080p `OperationMonsoon`, `20/20` lifecycle cycles, `15-min` 3P soak PASS, `94.33 s` native AV showcase with 10 live crew cues. Report: [docs/releases/IF-014-CP5-RELEASE-REPORT.md](releases/IF-014-CP5-RELEASE-REPORT.md).
- **`IF-015 / v0.28`**: *NOT YET AUTHORIZED.* See [MASTER_ROADMAP.md](Blueprint/IronFrontier-Master-Blueprint-v1.0/01-Product/MASTER_ROADMAP.md).

## Forward Phases (Phases 4–7)
See canonical [MASTER_ROADMAP.md](Blueprint/IronFrontier-Master-Blueprint-v1.0/01-Product/MASTER_ROADMAP.md) (`Phase 4A–4C` AI/offline 5v5, `Phase 5A–5C` Bangladesh-inspired environment & Purbachal map, `Phase 6A–6B` internet 5v5, `Phase 7A–7B` commercial beta & PC release). Do not implement future milestones without explicit authorization.
