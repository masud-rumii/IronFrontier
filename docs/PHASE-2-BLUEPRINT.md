# IronFrontier — Phase 2 Blueprint (Realistic Tracked Vehicle & Presentation)

Status: **IF-006 (`v0.10`), IF-007 (`v0.12`) & IF-008 (`v0.14`) accepted & closed (macOS ARM64 offline & 3-player localhost scope); IF-009 remains gated**
Baseline: `v0.05` (`f9b84c4d5750b67c71706215d0e2b65e67b5ae65`, `main`, macOS ARM64 loopback scope)
Stack: Unity `6000.7.1f1` | URP `17.7.0` | Input System `6.7.0` | Test Framework `1.9.0` | NGO `3.2.1` | Unity Transport `6.7.0` | Mono | External asset budget: **`$0`**
Reported storage at kickoff: **`43Gi` free** on `/System/Volumes/Data` (`79%` used)

## 1. Objective & Strict Phase 2 Exclusions
Deliver one believable, enjoyable tracked military vehicle with mass-driven handling, spring-damper suspension, independent turret/barrel controls, one approved free 3D tank asset with animated tracks and wheels, and convincing vehicle audio — preserving IronFrontier's shared offline and server-authoritative multiplayer architecture.

**Explicitly excluded from Phase 2:** combat, firing/projectiles, recoil physics, damage/armor, ammunition, AI opponents, matchmaking, LAN/WAN/internet deployment, dedicated servers, client-side prediction/reconciliation, paid assets, Windows module installation (requires separate authorization), and 5v5/10-player networking.

## 2. Approved Physics Approach (ADR-012)
- **Selected:** **Approach A** — custom fixed-step (`60 Hz`) tracked vehicle simulation (`TrackedVehicleSimulator`) with `12` raycast spring-damper suspension wheels, explicit SI-unit drivetrain/braking/traction/differential-steering forces, and symplectic Euler integration inside dependency-free `IronFrontier.Runtime.Simulation` (`references: []`).
- **Deferred alternative:** Approach B (narrowly scoped single-hull `Rigidbody` with custom suspension/track forces) is not authorized for IF-006 and remains documented only as a fallback if Approach A cannot satisfy stability, handling, or performance criteria.
- **No cross-platform determinism claim:** Server authority remains the single source of truth; floating-point and raycast differences across CPUs/OSes remain possible.

## 3. Architecture & Assembly Diagram
```mermaid
flowchart LR
  Input["IronFrontier.Runtime.Input (WASD/Arrows, Space Brake, Reset)"] --> Cmd["VehicleCommand + Tracked Flags (normalized intent)"]
  Cmd --> Auth{"Authority Boundary (TrackedLocal / IF-007 Server)"}
  Auth --> Sim["IronFrontier.Runtime.Simulation (references: [])"]
  Sim -->|"12 non-alloc raycasts"| Probe["ITrackedEnvironmentProbe (SurfaceType + Ground)"]
  Sim -->|"Shared SAT OBB helper"| Coll["VehicleCollisionSolver / VehicleFootprintCollision"]
  Sim --> State["TrackedVehicleStateSnapshot (zero-alloc fixed struct)"]
  State --> Pres["TrackedVehicleAdapter / Visual Hull + 12 Wheels / Audio / VFX"]
  Sim -.->|"Frozen v0.05 ref"| Kin["VehicleKinematicSimulator (IF-001..IF-005)"]
```

- `IronFrontier.Runtime.Simulation` keeps `references: []` (verified by `SimulationAssembly_HasZeroDependenciesOnNetworkingInputCameraUiOrEditor`).
- Zero new Unity packages required.
- `VehicleCollisionSolver` (behavior-preserving extraction from `VehicleKinematicSimulator`) shares exact `1.75 × 2.55 m` / `0.08 m` skin / `IsDynamicPoseTransitionAllowed` rules without duplicating the collision algorithm.

## 4. Phase 2 Milestone Breakdown
| Milestone | Version | Scope |
|---|---|---|
| **IF-006** *(accepted)* | `v0.10` | Custom tracked vehicle dynamics & suspension (`VehicleDynamicsTest` at index `4`), `111/111` tests, integrated `30 s` `10v` rendered bench `453.65 FPS` (`0.3384 ms`/tick, `0 B` sim/pres GC), `6/6` legacy `NetworkTest` regressions, ADR-012 `accepted` |
| **IF-007** *(accepted)* | `v0.12` | Independent turret yaw (`30°/s`), barrel elevation (`12°/s`, `-8°..+20°`, coordinated rear-deck `-2°`), aiming camera & refined dual-reticle HUD, offline `[6] TrackedAimTest`, separate 3-player `[5] TrackedNetworkTest` (`21 B` / `61 B`, reserved flags rejected), **`132/132` tests**, `6/6` tracked + `6/6` legacy net PASS, ADR-013 `accepted`, tag `v0.12` |
| **IF-008** *(accepted)* | `v0.14` | Approved CC BY 4.0 Abrams (`IF-ASSET-001`), Blender `5.3.1` prep, `TrackedVehicleVisualProfile`/`Rig`/`ModelValidator`, idempotent `AbramsPrefabBuilder`, `ModelOffset = -0.557 m` grounded contact, **`AgileC` default**, exact SAT `IStaticContactProbe` obstacle recovery, **`159/159` tests**, `6/6` standalone 3-process Abrams net PASS, `10v` `468.1 FPS`, tag `v0.14` |
| **IF-009** *(next — not authorized)* | `v0.16` | Engine/track/turret/suspension audio, lightweight environmental VFX, full offline + multiplayer integration, handling polish, and Phase 2 exit verification |

## 5. Initial Tank Profile (SI Units, Configurable)
Fictional medium-weight development tank (`TrackedVehicleProfile`, initial tuning parameters — not fixed production specs):
- Mass: `45,000 kg` (`W = 441,450 N` at `g = 9.81 m/s²`)
- Engine power: `850 hp` (`633,845 W`), drivetrain efficiency: `0.78` (`P_w = 494,400 W`)
- Max forward / reverse speed: `12.5 m/s` (`45 km/h`) / `5.0 m/s` (`18 km/h`)
- Low-gear force cap: `265,000 N` | Service brake force: `260,000 N`
- Suspension: `6` wheels/side (`12` total), travel `0.25 m`, static sag target `~0.12 m`, `k = 310,000 N/m`, `c = 48,000 N·s/m`
- Track spacing: `2.80 m` (`±1.40 m` lateral offset) | Hull footprint: `±1.75 × ±2.55 m` (`0.08 m` skin)
- Inertias: `Iyy = 160,000`, `Ixx = 107,000`, `Izz = 55,500 kg·m²` | Drag area `CdA = 7.0 m²`

## 6. Preliminary Phase 2 Asset Specification (IF-008 — No Sourcing Yet)
- **Scale & orientation:** `1 unit = 1 m`, `+Z` forward, `+Y` up; hull `3.4–3.6 m` wide × `5.0–5.5 m` track length, `2.4–2.8 m` tall, `6.8–7.6 m` incl. barrel.
- **Required hierarchy & pivots:** `TankRoot` (ground center) → `Hull` (CoM) → `TurretPivot` (ring, `+Y` yaw) → `BarrelPivot` (trunnion, `+X` pitch) → `MuzzlePoint` (tip, `+Z`); `Track_L`, `Track_R` (separate UV-scrolling material slots); `Wheel_L_0..5`, `Wheel_R_0..5`, `Sprocket_L/R`, `Idler_L/R` (axle `+X` rotation); separate simplified `HullCollision` / `TurretCollision` proxies.
- **Rigging / LODs / PBR:** Transform-hierarchy rigid rig (no SkinnedMeshRenderer required). `LOD0 ≤ 20,000` tris (`≤ 4` material slots), `LOD1 ≤ 10,000`, `LOD2 ≤ 4,000`. URP Metallic/Smoothness (`BaseColor` sRGB, OpenGL `Normal`, packed `MaskMap` linear, optional `AO`), `≤ 2048×2048` hull/turret, `512–1024` tileable tracks, BC7/ASTC-ready, no 4K/8K textures.
- **Audio (IF-009):** WAV source → Vorbis compressed: engine idle/load loops, track clatter, turret/barrel servos, suspension bumps, collision thud; single `AudioListener`, 3D spatial blend for remote vehicles.
- **Licensing & provenance:** `$0` budget, commercial-use allowed (prefer CC0; CC-BY requires attribution; reject NC/editorial/ripped/ambiguous/incompatible SA). Record every candidate in `templates/ASSET_REGISTER.csv` **before** download/import; inspect archives for embedded code; store untouched source archives separately from Unity derivatives.

## 7. Performance Budgets, Benchmarks & Storage
- **Preserved `v0.05` reference (Apple M4 dev workstation — not min-spec):** `720p` `959.86 FPS`, `1080p` `453.30 FPS`, 3-player `960×540` soak `~59.8 FPS` (`60 FPS` cap).
- **Phase 2 measurement targets:** `≤ 0.25 ms`/vehicle/tick average sim CPU (`≤ 2.5 ms` total for `10` offline vehicles per `60 Hz` tick), `12` non-alloc ground probes/vehicle/tick, `0 B` steady-state sim GC allocations, `≥ 60 FPS` @ `1080p` on M4. Offline `10`-vehicle benchmark does **not** authorize `10`-player networking.
- **Storage estimate:** IF-006/IF-007 `< 0.1 GiB`; IF-008 `0.4–1.2 GiB`; IF-009 `0.05–0.2 GiB`; optional future `windows-mono` `~1.05 GiB` + `~0.25 GiB`/build.

## 8. Key Risks & Mitigations
1. *Suspension sign errors or energy amplification:* Explicit `F_s = max(0, k*x + c*compressionRate)` convention where `x` increases during compression; independent EditMode tests for static sag, damping sign, and rebound energy decay.
2. *Slope gravity drift or artificial reverse:* Derive slope strictly from ground contact normals (never visual pitch alone); clamp rolling resistance to zero-crossing; parking brake respects traction limit.
3. *Planar OBB limits under pitch/roll/heave:* Documented explicitly in `docs/VEHICLE-DYNAMICS.md`; IF-007/IF-008 revisit vertical/turret clearances before combat.
4. *Offline vs. networked divergence:* IF-006 verifies local vs. isolated simulated-server parity only; **real 3-player tracked-vehicle host/client integration is a mandatory IF-007 gate**.
5. *Windows `x64` gap:* Deferred/`BLOCKED` until `windows-mono` install and Windows host are explicitly authorized.
