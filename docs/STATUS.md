# Current status
Master Blueprint: **v1.0** (`docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/`, immutable snapshot) | Accepted release on `main`: **`v0.24`** (`IF-013` accepted & released on `v0.24-rc2` binary `8188754ce8…`, macOS ARM64 offline & 3-player localhost scope) | Phase: **3 in progress**
Active branch: **`main`** (annotated tag **`v0.24`**, local release only — NO remote push)
Next milestone: **`IF-014 / v0.26`** — **`IN_PROGRESS` (Checkpoint 5 / `v0.26-cp5` built & engineering-verified 2026-12-31; `G09` architect & `G10` owner acceptance `PENDING`; Bangla localization deferred; Windows `x64` `BLOCKED`)**

## Environment & Stack
- Hardware / OS: Apple M4 Mac mini (`Mac16,10`), 16 GiB RAM, macOS `27.4.0`, **`35 GiB` free** on `/System/Volumes/Data`.
- Unity / Pipeline: Unity `6000.7.1f1` (`d6f3d73be958`, `arm64`, Metal, Mono), URP `17.7.0`, Input System `6.7.0`, Test Framework `1.9.0`, uGUI `2.7.0`, NGO `3.2.1`, Unity Transport `6.7.0`.
- Installed `PlaybackEngines`: `MacStandaloneSupport`, `WebGLSupport`. **`WindowsStandaloneSupport` NOT installed** (Windows build/runtime `BLOCKED`).
- Packages: `46` direct manifest dependencies / `64` locked packages (`Game/Packages/packages-lock.json`).
- Git remotes: None configured (local repository only).
- Pending working-tree cleanup decision: 6 tracked historical `Launch_v0.20*` / `Launch_v0.22` `.command` files show deleted (`D`); left untouched pending owner intent confirmation.

## Milestone Status Table

| Milestone | Version / Tag | Release State | Evidence | Owner Acceptance |
|---|---|---|---|---|
| IF-001 | `v0.01` (`0511975`) | `RELEASED` | [IF-001.md](releases/IF-001.md), [Review](reviews/IF-001-ARCHITECT_REVIEW.md) | Accepted (2026-12-22) |
| IF-002 | `v0.02` (`e73a20d`) | `RELEASED` (macOS) | [IF-002.md](releases/IF-002.md), [Review](reviews/IF-002-ARCHITECT_REVIEW.md) | Accepted (2026-12-23, macOS) |
| IF-003 | `v0.03` (`2c7f212`) | `RELEASED` (macOS) | [IF-003.md](releases/IF-003.md), [Review](reviews/IF-003-ARCHITECT_REVIEW.md) | Accepted (2026-12-23, `23/23`) |
| IF-004 | `v0.04` (`7940a9d`) | `RELEASED` (macOS loopback) | [IF-004.md](releases/IF-004.md), [Review](reviews/IF-004-ARCHITECT_REVIEW.md), ADR-010 | Accepted (2026-12-25, `16/16`) |
| IF-005 | `v0.05` (`f9b84c4`) | `RELEASED` (Phase 1 exit, macOS loopback) | [IF-005.md](releases/IF-005.md), [Phase 1 exit](PHASE-1-EXIT-REPORT.md), ADR-002/003/011 | Accepted (2026-12-25, `18/19` + fix) |
| IF-006 | `v0.10` (`969c387`) | `RELEASED` (macOS offline) | [IF-006.md](releases/IF-006.md), [VEHICLE-DYNAMICS.md](VEHICLE-DYNAMICS.md), ADR-012 | Accepted (2026-12-26, `15/15`) |
| IF-007 | `v0.12` (`57302fb`) | `RELEASED` (macOS offline & 3P) | [IF-007.md](releases/IF-007.md), [TURRET-AND-AIMING.md](TURRET-AND-AIMING.md), ADR-013 | Accepted (2026-12-26, `5/5` + `20/20`) |
| IF-008 | `v0.14` (`a7b34ff`) | `RELEASED` (macOS offline & 3P) | [IF-008-FINAL.md](releases/IF-008-FINAL.md), [ASSET_REGISTER.csv](../templates/ASSET_REGISTER.csv) — `159/159`, `468.1 FPS` | Accepted (2026-12-27) |
| IF-009 | `v0.16` (`aa40753`) | `RELEASED` (Phase 2 exit, macOS) | [IF-009.md](releases/IF-009.md), [Phase 2 exit](PHASE-2-EXIT-REPORT.md), [AUDIO-VFX.md](AUDIO-VFX.md) — `174/174`, `467.2 FPS` | Accepted (2026-12-27, `25/25`) |
| IF-010 | `v0.18` (`dfa8cd3`) / `v0.18.4` (`76f9d49`) | `RELEASED` (macOS offline) | [IF-010.md](releases/IF-010.md), [COMBAT.md](COMBAT.md) — `199/199`, `MinimalDynamic` default | Accepted (`12/12` `v0.18` + `v0.18.4`) |
| IF-011 | `v0.20` (`ff2cdc4`) | `RELEASED` (macOS 3P) | `CHANGELOG.md`, [IF-011-NETWORK-CONTRACT.md](milestones/IF-011-NETWORK-CONTRACT.md) — `213/213`, `6/6`, `600 s` soak | Accepted (`10/10` on `v0.20-rc2`; 60-min soak NOT RUN) |
| IF-011B | `v0.20.1` (`c01f41d`) | `RELEASED` (macOS 3P) | `CHANGELOG.md` — neutralized stop/restore, 10-slot overhead HP, `213/213`, `6/6` | Accepted (2026-12-30) |
| IF-011B | `v0.20.2` (`2624a9e`) | `RELEASED` (macOS 3P) | `CHANGELOG.md` — dynamic reticle, `280 m` range, startup `-6 dB`, `217/217`, `6/6` | Accepted (2026-12-30) |
| IF-011B | `v0.20.3` (`1183a89`) | `RELEASED` (macOS 3P) | `CHANGELOG.md` — startup `-6 dB` (`0.18`), `VehicleContactResolver`, `225/225`, `6/6` | Accepted (2026-12-30) |
| **IF-012** | **`v0.22` (`a0da4e3`)** | **`RELEASED` (local tag; retroactive report added)** | [IF-012.md](releases/IF-012.md) — `229/229`, `6/6`, `613.9`/`442.1` FPS, **5 runtime clips, 0 clipped samples** | Firing & reload audio confirmed working (2026-12-30); subjective mix nuances tracked for `IF-014` |
| **IF-013** | **`v0.24` (`v0.24-rc2` binary, tag `v0.24`)** | **`RELEASED` (macOS ARM64 & 3P localhost)** | [IF-013.md](releases/IF-013.md) — `NV-013-01..05` PASS, `239/239` PASS, `6/6` 3P (`18/18` HP consistency), `3×` med `600.6`/`444.1`/`440.2` FPS, `1.913 MiB` audio RAM, manifest **`8188754ce8…`** | **`ACCEPTED` (`G09 APPROVED`, `G10 ACCEPTED` 6/6, 2026-12-30)** |

| **IF-014 CP5** | **`v0.26-cp5`** | **`IN_PROGRESS` (`G01–G08` macOS ARM64 EN verified; `G09`/`G10` `PENDING`)** | [IF-014-CP5-RELEASE-REPORT.md](releases/IF-014-CP5-RELEASE-REPORT.md), [Crew Voice Report](releases/IF-014-CP5-CREW-VOICE-REPORT.md) — `256/256`, `6/6` 3P, `20/20` cycles, `900 s` soak (`0` desync), OM `10v` `159.5 FPS`, ctrl `10v` `464.9 FPS`, `94.33 s` showcase AV (`-4.53 dBFS`, `0` clips), `~2.095 MiB` audio RAM, manifest **`2b9e28ab…`** | **`PENDING` (`G09`/`G10`); Bangla deferred; Windows `BLOCKED`** |

## Latest Session Summary (2026-12-31 — IF-014 CP5 Battlefield Art Direction Recovery & English Crew Voices)
- **Built & verified `Game/Builds/macOS/v0.26-cp5/IronFrontier.app`** (manifest `2b9e28ab…`, exe `15c2ea10…`, launcher `Launch_v0.26-cp5_OperationMonsoon.command`).
- **Delivered 3 outcomes:** (1) All **16 English Speechma crew voices** (`IF-ASSET-011`, `-3.00 dBFS`, `0` clips, `~0.176 MiB` compressed RAM, `PeekNextVariant`+`CommitVariant` & firing-reset bugs fixed, MP `IsOwner` attribution; Bangla empty/deferred); (2) New **`OperationMonsoon.unity`** (`500×500 m`, `~190×190 m` abandoned district, zero Banyan/Kapok mushroom trees, cutout `Sakura Summer`/`BlackPine`/`Bamboo`/`Banana`/`Boxwood`/`Fern`, Water Tower landmark, collapsed shophouse, breached warehouse, 4F RCC skeleton, craters, rubble, barriers); (3) Redesigned **`CombatVfxPool` & `DestructionVfxPool`** (multi-lobe muzzle flash + side jets + flipbook fire/smoke + ground shockwave dust + stretched sparks/embers + distinct impacts).
- **Verified:** **`256/256`** tests, no-arg `CombatTest`, **`6/6`** 3P localhost, **`20/20`** native lifecycle cycles, **`900 s` (15-min) 3P soak** (`0/3,855` HP desync, `0` errors), OM `10v` **`159.47 FPS`**, ctrl `10v` **`464.9 FPS`**, `CombatTest 10v` **`509.6 FPS`**, **`94.33 s`** continuous showcase video + direct listening audit of `om_mix.wav` & `crew_en_audition_all16.wav`.
- **Previous Session Summary (2026-12-30 — IF-013 / v0.24 Official Local Release Closeout):**
- **`G09 APPROVED` & `G10 ACCEPTED`:** Product owner confirmed all **6/6** acceptance checks passed on `Game/Builds/macOS/v0.24-rc2/IronFrontier.app` (manifest `8188754ce8…`, exe `fd4a7393…`).
- **Permanent Blueprint v1.0 governance, merged root `AGENTS.md`, `Tools/QA/run.sh`, and `IF-013 / v0.24` merged locally to `main`** and tagged **`v0.24`** (no rebuild, no remote push). Official launcher: `Launch_v0.24_Accepted_Combat3P.command`.
- **Approved deferrals:** Windows `x64` (`BLOCKED`), LAN/WAN (Phase 6), native AV recording & cinematic firing audio redesign (`IF-014`), `11` unique `UAC0009` warnings (`P3`), 6 deleted legacy `Launch_*.command` files (unresolved housekeeping, excluded from commits).
- **Next gate:** Separate architect-approved **`IF-014 / v0.26`** milestone spec. **`IF-014` has NOT started.**
