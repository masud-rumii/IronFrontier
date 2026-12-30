> **Historical Phase 3 Kickoff Snapshot (2026-12-28).** Forward planning is now canonically maintained in [MASTER_ROADMAP.md](Blueprint/IronFrontier-Master-Blueprint-v1.0/01-Product/MASTER_ROADMAP.md) and live progress in [STATUS.md](STATUS.md) / [ROADMAP.md](ROADMAP.md). `IF-010`–`IF-012` have since closed (`v0.18.4`–`v0.22`); `IF-013 / v0.24` is in engineering closeout prep. Preserved below for `ADR-014`–`ADR-017` approval provenance.

# IronFrontier — Phase 3 Blueprint: Combat and Feedback *(Approved With Amendments)*

Status: **Approved with amendments (2026-12-28) — `IF-010 / v0.18` authorized; `IF-011`–`IF-015` require separate approval**  
Baseline: **`v0.16`** (`aa40753fad838bf2d1ac19bf9bb0757a8232994c`, `main`, `174/174` tests, `25/25` owner, `6/6` 3p net, `467.2 FPS` `10v` `1080p`)  
Stack: Unity `6000.7.1f1` | URP `17.7.0` | Input System `6.7.0` | Test Framework `1.9.0` | NGO `3.2.1` | Unity Transport `6.7.0` | Mono | External asset budget: **`$0`**

---

## 1. Gameplay Philosophy
Accessible tactical tank combat with balanced realism: crisp single-shell firing, unmistakable reload/hit feedback, abstract configurable game parameters (no real-world caliber/penetration/armor charts), small-arena readability, server-authoritative fairness, shared offline/online/AI simulation, zero-cost procedural/CC0/CC BY assets, desktop-first with mobile-conscious simplicity.

## 2. Approved Amendments (2026-12-28)
1. **Frozen Phase 2 DTOs:** Existing `21 B` (`TrackedVehicleCommandNet`) and `61 B` (`TrackedVehicleStateNet`) DTOs remain unchanged. Detailed combat serialization contracts require separate approval before `IF-011`.
2. **Automatic reload & input separation:** Auto-reload is the preferred interaction (no manual reload key clutter). Preserve **`R`** reset in existing scenes (`TrackedAimTest`); use **`F5`** for training restart in `CombatTest.unity`.
3. **Matched pool capacity & exhaustion policy:** Reconcile simulation and visual pools at **`64 / 64`** slots (1:1 match). On pool exhaustion, reject new spawns cleanly (`FireRejectReason.PoolExhausted`, increment `PoolExhaustedCount`) without overwriting in-flight projectiles, consuming cooldown, or incrementing `ShotsFired`.
4. **Global presentation budgets preserved:** `≤ 28` real audio voices (`≥ 6` combat burst reserve), `≤ 500` active particles (`≥ 280` combat reserve), cumulative vehicle + combat audio clip memory **`≤ 4.0 MiB`**.
5. **Deferred tech debt:** Defer unrelated `UAC0009` warning cleanup to a separate controlled task.

## 3. Milestone Sequence
| Milestone | Version | Objective | Status |
|---|---|---|---|
| **IF-010** | `v0.18` | Combat interaction foundation (`CombatTest.unity` at index `7`, `Combat` input map, `LMB` fire/hold, auto-reload, 64-slot swept projectile pool, 6 primitive targets, minimal HUD, `F5` reset) | **Implemented — awaiting architect & owner acceptance** |
| **IF-011** | `v0.20` | Abstract game damage, health, hit feedback & composed combat networking (`CombatNetworkTest.unity`) | Not authorized (DTO review required) |
| **IF-012** | `v0.22` | Combat audio & visual effects (procedural + CC0/CC BY SFX registered before import) | Not authorized |
| **IF-013** | `v0.24` | Destruction & respawn lifecycle (`Alive → Destroyed → Respawning → Alive`) | Not authorized |
| **IF-014** | `v0.26` | Combat HUD polish & complete training arena experience | Not authorized |
| **IF-015** | `v0.28` | Integrated combat verification (`6/6` `300 s` soak, `10v` bench) & Phase 3 exit | Not authorized |

## 4. Architecture & ADRs
- Dependency-free `IronFrontier.Runtime.Simulation` (`references: []`) hosts `Runtime/Simulation/Combat/` (`WeaponProfile`, `CombatTypes`, `ICombatWorldProbe`, `ProjectileSimulator`, `WeaponFiringSimulator`).
- `IronFrontier.Runtime.Presentation` hosts `Runtime/Presentation/Combat/` (`UnityCombatWorldProbe`, `ProjectileVisualPool`, `TrainingTargetPractice`, `CombatTrainingController`, opt-in `CombatStandaloneBenchmark`).
- `IronFrontier.Runtime.UI` hosts `CombatInteractionHud` (decoupled via delegate `SetExternalUiBlockCheck` so `Presentation` never references `UI`).
- Decisions recorded in [DECISIONS.md](DECISIONS.md): **ADR-014** (swept projectiles + simplified proxies), **ADR-015** (frozen `21 B`/`61 B` DTOs), **ADR-016** (`28`-voice / `500`-particle sub-budgets & `≤ 4.0 MiB` audio RAM), **ADR-017** (auto-reload, `R` preserved, `F5` in `CombatTest`, `64/64` pool policy).

## 5. Budgets & Deferred Work
- Combat sim CPU `≤ 0.05 ms`/veh/tick; `0.0 B/frame` steady-state combat GC; `10v` `1080p` `IF-010` target `≥ 440 FPS` (Phase 3 exit floor `≥ 380 FPS` on M4); flat RSS across `300 s` soak.
- Deferred (not blockers for `IF-010`): Windows `x64` (`BLOCKED`), LAN/WAN/impairment (Phase 6), Audio DSP thread CPU % (`NOT RUN`), `8` `UAC0009` warnings (separate task), `Bootstrap → EnvironmentTest` & `"v0.01"` log string, legacy `NetworkTest` re-run (`IF-015`), complex battle-map collision/perf (Phase 5).
