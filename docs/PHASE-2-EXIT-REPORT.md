# IronFrontier — Phase 2 Exit Report (`v0.16` / IF-006 through IF-009)

Date: 2026-12-27 | Status: **Accepted & Complete — macOS ARM64 offline & 3-player localhost (`127.0.0.1:7777`) scope** | Unity: `6000.7.1f1` (`d6f3d73be958`, `arm64`, Mono, Metal, URP `17.7.0`) | Phase 1 base tag: `v0.05` (`f9b84c4`) | Preserved `v0.14` tag: `a7b34ff` | Phase 2 checkpoint tag: **`v0.16`** (local annotated tag on `main`, no remote/push)

> **Scope Statement:** Phase 2 delivers one believable, server-authoritative tracked military vehicle (CC BY 4.0 Abrams tank) with custom fixed-step dynamics, suspension, independent turret/barrel stabilization, animated tracks & wheels, Design A hybrid gas-turbine audio, pooled surface-gated environmental VFX, and verified **3-player macOS loopback multiplayer**. This does **not** claim Windows `x64` acceptance, LAN/WAN readiness, `5v5` (`10`-player) network readiness, combat/damage systems, or AI opponents.

---

## 1. Completed Phase 2 Milestones
| Milestone | Version | Status | Checkpoint / Report |
|---|---|---|---|
| **IF-006** | `v0.10` | Accepted (2026-12-26, macOS ARM64 offline scope) | Tag `v0.10` (`969c387`), [IF-006.md](releases/IF-006.md), [VEHICLE-DYNAMICS.md](VEHICLE-DYNAMICS.md), [Review](reviews/IF-006-ARCHITECT_REVIEW.md) |
| **IF-007** | `v0.12` | Accepted (2026-12-26, macOS ARM64 offline & 3-player localhost) | Tag `v0.12` (`57302fb`), [IF-007.md](releases/IF-007.md), [TURRET-AND-AIMING.md](TURRET-AND-AIMING.md), [Review](reviews/IF-007-ARCHITECT_REVIEW.md) |
| **IF-008** | `v0.14` | Accepted (2026-12-27, macOS ARM64 offline & 3-player localhost) | Tag `v0.14` (`a7b34ff`), [IF-008-FINAL.md](releases/IF-008-FINAL.md), [ASSET_REGISTER.csv](../templates/ASSET_REGISTER.csv) |
| **IF-009** | `v0.16` | Accepted (2026-12-27, macOS ARM64 offline & 3-player localhost) | Tag **`v0.16`**, [IF-009.md](releases/IF-009.md), [AUDIO-VFX.md](AUDIO-VFX.md), [IF-009-AUDIO-PREP-REPORT.md](asset-prep/IF-009-AUDIO-PREP-REPORT.md) |

---

## 2. Stable Architectural Baseline
- **Simulation (`IronFrontier.Runtime.Simulation`, `references: []`):** Approach A custom `60 Hz` tracked vehicle dynamics (`TrackedVehicleSimulator`, `12` raycast spring-damper wheels, explicit SI forces, **`AgileC`** Abrams default), coordinated turret/barrel stabilization (`TurretAimSimulator`, `30°/s` yaw, `12°/s` elev `-8°..+20°`, rear-deck `+1.0°` Abrams), shared `VehicleCollisionSolver` + exact SAT `IStaticContactProbe` obstacle recovery, reserved-flag command validation (`21 B` cmd / `61 B` state). **ADR-012** & **ADR-013** accepted.
- **Visual Rig (`IronFrontier.Presentation`):** `IF-ASSET-001` (*Low Poly Abrams Free Model*, CC BY 4.0) prepared via Blender `5.3.1` (`scripts/asset_prep/`), `LOD0=11,927 / LOD1=8,050 / LOD2=4,279` prefab tris (`3` mats, `17.01 MiB` GPU BC7), `ModelOffset = -0.557 m` flush ground contact, `12` road wheels + idlers + sprockets + `6` return rollers, independent L/R track UV scrolling, bustle ID panels (`olive`, `slate-blue`, `amber`), `ClonedMaterial` SRP Batcher default.
- **Audio & VFX (`IronFrontier.Presentation` & `IronFrontier.UI`):** Strictly read-only layer consuming interpolated `TrackedVehicleAimStateSnapshot`. `IF-ASSET-002` (`14` Design A mono WAV clips, `$0`, `CC BY 4.0` + `CC0 1.0`, `IF-ASSET-002-AUDIO-ATTRIBUTION.txt` bundled), `VehicleAudioMixer.mixer` (`5` named exposed parameters, `0` warnings), `VehicleAudioBudgetCoordinator` (`≤ 28` real voices, `≤ 500` particles, `1` `AudioListener`, pause/focus-loss policies, `GetLocalAudioRig()`), dedicated `_enginePreviewSrc` (`EngineGroup`) with smooth duck/hold/resume for dev-only `J`/`K` previews, `TrackedVehicleVfxRig` (5 persistent emitters, surface-gated dust/debris & exhaust haze), `VehicleAudioVfxDiagnosticsHud` (`F9`, `M`, `V`, `J`/`K`).
- **Build settings:** `[0] Bootstrap` → `[1] FoundationTest` → `[2] EnvironmentTest` *(default startup)* → `[3] NetworkTest` *(frozen legacy kinematic)* → `[4] VehicleDynamicsTest` *(frozen IF-006)* → `[5] TrackedNetworkTest` *(3-player Abrams)* → `[6] TrackedAimTest` *(offline Abrams)*.
- **Zero external spend (`$0`):** Raw source downloads stay outside Git in `IronFrontier-Assets/`; runtime attributions ship under `Game/Assets/StreamingAssets/LICENSES/`.

---

## 3. Dependency Baseline (`Game/Packages/`)
- Direct manifest entries: **`46`** | Resolved locked packages: **`64`** | Mismatches: **`0`** | Changes across Phase 2: **none**.
- Core pinned stack: Unity `6000.7.1f1`, URP `17.7.0`, Input System `6.7.0`, Test Framework `1.9.0`, uGUI `2.7.0`, NGO `3.2.1`, Unity Transport `6.7.0`, standard Mono.

---

## 4. Platform Matrix
| Criterion | Status | Evidence |
|---|---|---|
| macOS ARM64 Build | **PASS** | `Game/Builds/macOS/v0.16/IronFrontier.app` (`arm64`, Mono, Metal, Dev, `0.16` / build `16`, `223,103,002 B` BuildReport / `213 MiB` disk, `0` errs, SHA-256 `ec738e088c27174596d1f345338fb9aede3590c6f143a2030f0c17a1054da096`, `Dec 27 23:42`) |
| macOS ARM64 Runtime | **PASS** | Owner `25/25 PASS` (`1920×1080` windowed via `Launch_v0.16_Abrams.command`), `1080p` `10v` benchmark, `6/6` final-binary 3-process Abrams multiplayer scenarios incl. `300 s` soak |
| Windows x64 Build | **BLOCKED** | `windows-mono` module not installed; requires explicit authorization |
| Windows x64 Runtime | **BLOCKED** | No Windows x64 host/VM available |

---

## 5. Final Automated & Manual Acceptance Results
- **EditMode:** **`96 / 96 PASS`** (`0` failed, `0` skipped, `0` inconclusive).
- **PlayMode:** **`78 / 78 PASS`** (`0` failed, `0` skipped, `0` inconclusive).
- **Total automated tests:** **`174 / 174 PASS`** (Phase 1 exit: `91` → IF-006: `111` → IF-007: `132` → IF-008: `159` → IF-009: `174`; zero disabled tests).
- **Idempotency:** `AbramsAudioVfxBuilder.BuildAndVerify` × 2 (`0` errors, `0` `AudioMixer` warnings, `5` particle emitters, `0` prefab `AudioListener`s, `1` active scene `AudioListener`).
- **Missing `.meta` check:** `0` missing metadata files across `Game/Assets/`.
- **Product owner acceptance (`25 / 25 PASS`, 2026-12-27):** All audio layers, `J` startup preview (`PASS`), `K` shutdown preview (`PASS`), mechanical/surface/suspension/impact audio, environmental VFX, `F9` diagnostics, volume sliders, `M`/`V` toggles, `AgileC` handling, ground contact, obstacle recovery, turret clearance, visual clarity, and stability accepted.
- **Architect approval:** Approved for final IF-009 closeout and Phase 2 exit (macOS ARM64 offline & 3-player localhost scope).

---

## 6. Final-Binary Performance, Memory & Multiplayer Evidence (`ec738e08…`)
- **Integrated `10v` rendered benchmark (`1920×1080`, `10 s`/cell, `ClonedMaterial`):** **`467.2 FPS`** (`p99 = 2.77 ms`, `1% low = 294.3`, `1,262` draws, `435,003` tris, **`v = 22/28`**, **`p = 44/500`**, `audCpu = 0.015 ms`, `vfxCpu = 0.033 ms`, **`sim/vis/aud/vfx GC = 0.0 B/f`**, `RSS = 500.3 MiB`; `-0.9 FPS` vs `v0.14` `468.1 FPS`, `+47.2 FPS` above `420 FPS` target). `1v = 510.1 FPS`, `3v = 478.3 FPS`.
- **Reconciled runtime audio clip memory (`14` clips):** **`1,601,608 B` (`1.527 MiB`)** exact match to `Profiler.GetRuntimeMemorySizeLong` (`9` `DecompressOnLoad` = `1,370,496 B` / `1.307 MiB`; `5` `CompressedInMemory` Vorbis = `231,112 B` / `0.220 MiB`). Vehicle BC7 textures: `17.01 MiB`.
- **`6 / 6` standalone 3-process Abrams multiplayer scenarios PASS (`Game/Logs/if009/jk-fix/net-final/`, `0` `AudioMixer` warnings):**
  - `collision-3way`: PASS (`ov = 0.0000 m`, `simGC = 0 B`, `errs = 0`).
  - `rogue-and-invalid-rpc`: PASS (`471` host rejections: `unauth=12 nanInf=8 range=6 stale=361 rate=84`, `errs = 0`).
  - `disconnect-reconnect`: PASS (`host disc=2`, `c1/c2 reconn=1+1`, `ov = 0.0000 m`, `errs = 0`).
  - `host-shutdown`: PASS (`rc=0/0/0`, port `7777` verified free post-shutdown).
  - `4th-client-rejected`: PASS (`client3 rc=0 role=Disconnected disc=1 errs=0`).
  - **`3player-soak` (`300 s`):** PASS (`300.00–300.01 s`, `17,947–17,949` frames/peer, `59.82–59.83 FPS`, `p99 = 17.43–17.49 ms`, `tickHz = 60.00`, `host TX/RX 10,980/1,260 B/s`, `client TX/RX 630/5,490 B/s`, `rtt 50/66 ms`, `simGC = 0 B`, `ov = 0.0000 m`, `disc = 0`, `errs = 0`, RSS peak `≤ 507.2 MiB` across `459` samples).
- **Stage B2 reference `EnvironmentTest` (`b5aa59c4…`, pre-`J`/`K` fix):** `1080p = 464.15 FPS`, `720p = 842.17 FPS` (`dist = 468.0–468.2 m`, `truncated = False`).

---

## 7. Deferred Verification & Remaining Warnings
- **Windows `x64` build & runtime verification (`BLOCKED`):** No `windows-mono` module or Windows host/VM.
- **LAN/WAN & packet-impairment testing:** Loopback `127.0.0.1:7777` only; zero latency/loss/jitter/NAT testing yet.
- **Full battle-map performance & complex-map collision testing:** Tested on current test arenas (`TrackedAimTest`, `TrackedNetworkTest`, `VehicleDynamicsTest`).
- **Audio DSP mixer thread CPU % (`NOT RUN`):** `DSP buffer=1024×4 @ 48 kHz`; `ProfilerCategory.Audio 'AudioManager.Update' valid=True` covers main-thread update only. True FMOD DSP mixer thread % requires attaching the Unity Profiler Audio UI.
- **Legacy standalone scenarios not re-executed in IF-009:** Legacy `NetworkTest` standalone scenarios (last run in `v0.12`); `EnvironmentTest` benchmarks not re-run on `ec738e08…` after the dev-only `J`/`K` preview fix.
- **Remaining pre-existing warnings:** `8` pre-existing `UAC0009` `DEVELOPMENT_BUILD` deprecation warnings outside IF-009 files (`NetworkSessionController`, `NetworkVehicleAuthority`, `TrackedNetworkSessionController`, `TrackedNetworkVehicleAuthority`, `TrackedAimHud`); pre-existing `Bootstrap initialized (v0.01)` log string in `IronFrontierBootstrap.cs:31`; legacy `abrams-bench-v016-1080p.json` rough `382,535 B` `audioClipCompressedBytes` estimate (reconciled exact value `231,112 B`).
- **Per-track surface replication:** Deferred (remote peers use single replicated vehicle-level `DominantSurface`).

---

## 8. Known Risks & Phase 3 Handover Summary
*(Read-only handover — no Phase 3 work authorized.)*

- **Directional roadmap ([ROADMAP.md](ROADMAP.md)):** Phase 3 is **combat and feedback** (followed directionally by Phase 4 offline AI & match loop, Phase 5 polished offline vertical slice target `v0.60`, Phase 6 online `5v5` & network hardening, Phase 7 production polish/release). No specific `IF-010+` milestone specifications exist in `docs/milestones/` yet.
- **Ready architectural hooks preserved from Phase 2:**
  - Server-authoritative `TrackedArticulatedVehicleSimulator` + `TurretAimSimulator` + `TrackedVehicleCommandValidator` (add fire command flag/bit carefully via versioned DTO).
  - Read-only `MuzzlePoint` transform & `BarrelObstructed` / `ActualBarrelAimWorldPoint` aiming telemetry.
  - Reusable `TrackedVehicleAudioRig`, `TrackedVehicleVfxRig`, and `VehicleAudioBudgetCoordinator` (`22/28` voices used in `10v`, `44/500` particles — headroom exists for modest muzzle/impact feedback, though **combat audio/VFX budgeting** will need explicit planning).
  - Exact SAT static contact + vehicle footprint geometry ready for projectile/armor hit-proxy extension.
- **Key architectural decisions & dependencies required before Phase 3 coding:**
  1. **Combat model & realism level:** Arcade vs semi-realistic penetration/armor zones, reload times, projectile ballistics (server-simulated raycast vs stepped ballistic arc), turret/module damage vs simple HP pool, and ricochet/angle rules.
  2. **Hit authority & lag compensation:** Server-side authoritative hit detection with strict no-client-authority invariant (per `AGENTS.md`), and whether initial Phase 3 defers lag compensation for loopback/offline until Phase 6.
  3. **Network DTO versioning:** Extending `TrackedVehicleCommandNet` (`AllowedFlagsMask` currently `0x03`, `21 B`) and `TrackedVehicleStateNet` (`61 B`) for firing/reload/HP/destroyed state while maintaining backwards-tested validation.
  4. **Audio/VFX budget reallocation:** Adding gunfire, shell reload, armor hit, and destruction effects within the existing `≤ 28` real voice / `≤ 500` particle budget (and sourcing/licensing `$0` combat SFX in `templates/ASSET_REGISTER.csv`).
  5. **Destruction/respawn lifecycle:** Wreck visual state, disable/mute cleanup, collision handling of wrecks, and round/match boundary deferred vs Phase 4.
  6. **Tech-debt triage & platform gating:** Decide whether to clean up the `8` `UAC0009` warnings and schedule Windows `x64` (`windows-mono` install + host) before expanding into combat.
  7. **Disk budget (`39 GiB` free):** Ample for Phase 3 scripts/audio/VFX; continue keeping raw assets outside Git in `IronFrontier-Assets/`.
- **Recommended next step:** Owner & architect author a **Phase 3 Blueprint** (combat scope, armor/HP model, DTO plan, `$0` SFX register entries, and `IF-010+` milestone breakdown) for approval before starting any Phase 3 implementation.
