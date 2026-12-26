# IronFrontier — Tracked Vehicle Dynamics Architecture (`IF-006` / `v0.10`)

This document describes the **Approach A** custom fixed-step tracked military vehicle simulation implemented in IF-006 alongside the frozen Phase 1 kinematic reference (`VehicleKinematicSimulator`).

## 1. Architecture & Assembly Boundaries
All tracked-vehicle physics types reside inside dependency-free `IronFrontier.Runtime.Simulation` (`references: []`):
- **`SurfaceType.cs`:** `SurfaceType` enum (`Default`, `ConcreteRoad`, `DryEarth`, `GrassSoft` — 4-byte `int` backing for Unity 6.7 Player compatibility), `SurfaceTractionParams`, and `SurfaceTractionTable`.
- **`TrackedVehicleProfile.cs`:** Configurable SI-unit vehicle tuning profile with strict `TryValidate(out string)` rejecting NaN, infinity, negative, or out-of-range settings. `surfaceTraction` is `[NonSerialized]` on the profile (initialized cleanly in `InitializeSimulation()`) to avoid nested 3-level serialization quirks in Unity 6.7 Player.
- **`ITrackedEnvironmentProbe.cs`:** Extends `IVehicleEnvironmentProbe` with `TrySampleWheelGround(...)` returning hit distance, hit point, surface normal, and `SurfaceType` (so `VehicleCollisionSolver` is reused directly with zero wrapper allocations).
- **`TrackedVehicleCommand.cs`:** Reuses `VehicleCommand` (`Sequence`, `Throttle`, `Steer`) plus tracked-only `bool ServiceBrake` (`Space`).
- **`TrackedVehicleStateSnapshot.cs`:** Immutable zero-allocation snapshot including inline value struct **`TrackedWheelTelemetry12`** (12 wheel compressions + `ushort GroundedMask` — zero heap arrays).
- **`VehicleCollisionSolver.cs`:** Stateless shared SAT OBB + near-contact collision solver extracted (behavior-preserving) from `VehicleKinematicSimulator` so both simulators share **one** collision algorithm without duplication.
- **`TrackedVehicleSimulator.cs`:** Explicit one-step `60 Hz` symplectic Euler physics with `12` wheel raycasts, explicit drivetrain/braking/steering/traction/slope forces, momentum-removing collision velocity projection, and safe airborne/invalid-ground recovery.
- **`TrackedLocalVehicleAuthority.cs`:** Bounded `60 Hz` accumulator owning one `TrackedVehicleSimulator` (pause/resume safe; zero large accumulated timestep). Exposes `PreviousState`, `Accumulator`, and `InterpolationAlpha` (`[0, 1]`) for jitter-free presentation interpolation without increasing simulation tick rate.

Presentation & UI (never own authoritative state):
- **`TrackedSurfaceTag.cs`:** Standalone file (matching class name for Unity 6.7 `SerializationBackendV2` binding!) tagging non-Terrain ground colliders (e.g., speed bumps) with `SurfaceType`.
- **`UnityTrackedEnvironmentProbe.cs`:** Caches `TerrainData` alphamaps into a flat `byte[]` grid (`0` alloc per query) and `TrackedSurfaceTag` colliders into `Dictionary<EntityId, SurfaceType>`.
- **`TrackedVehicleAdapter.cs`:** Thin adapter separating authoritative `60 Hz` state from tick-interpolated root (`pos`, `yaw`), `VisualHull` (`pitch`, `roll`, 12 wheel pivots parented under `VisualHull` so wheels stay aligned inside tracks on slopes!), and `CameraTarget` (`cameraTargetSmoothTime = 0.0f` paired with a single lightweight `0.025 s` follow filter on `ThirdPersonOrbitCamera` in `VehicleDynamicsTest`, eliminating stacked double-`SmoothDamp` lag). Snaps on `ResetAtPose` / recovery teleports (`> 2 m`).
- **`TrackedTelemetryHud.cs`:** Minimal `~10 Hz` HUD (`IronFrontier v0.10`, speed, mode, engine load, L/R tracks, surface, grade, pitch/roll, grounded wheels, 12 suspension bars).
- **`TrackedVehicleBenchmarkRunner.cs`:** Opt-in CLI (`-ironfrontier-tracked-bench`, `-ironfrontier-tracked-handling`, `-ironfrontier-tracked-trace`, `-ironfrontier-tracked-fps`, `-ironfrontier-tracked-shots`) runner measuring real-terrain handling/turning/coasting/thin-post metrics, live frame-pacing traces, and `1`/`3`/`10`-vehicle offline simulation + render costs.

## 2. Physical Units, Sign Conventions & Governing Equations
Unity left-handed coordinate frame (`+X` Right, `+Y` Up, `+Z` Forward):
- **Yaw (`+Y`):** positive turns right (`+Z → +X`). Track speeds: `v_L = v_fwd + ω_y * (b/2)`, `v_R = v_fwd - ω_y * (b/2)`.
- **Pitch (`+X`):** positive tips nose **DOWN** (`+Z → -Y`). Upward front-wheel force (`localZ > 0`) creates **negative** pitch torque `-localZ * F_s` lifting nose UP. Acceleration squats nose UP (`-X`); braking dives nose DOWN (`+X`).
- **Roll (`+Z`):** positive lifts right side **UP** (`+X → +Y`). Upward right-wheel force (`localX > 0`) creates **positive** roll torque `+localX * F_s`. Turning right leans body outward left (`+Z`).
- **Suspension compression (`x ∈ [0, 0.25 m]`):** increases as the suspension compresses. Supporting spring-damper force:
  $$F_{s,i} = \text{clamp}(k x_i + c \dot{x}_i,\; 0,\; F_{\max,\text{wheel}})$$
  Positive `compressionRate` (`dx/dt > 0` compressing) increases upward supporting force; rebounding (`dx/dt < 0`) reduces it — strictly dissipating energy (`Ė = -c ẋ² ≤ 0`). First grounded tick after spawn/airborne sets `prevCompression = x` (`dx/dt = 0`) to prevent artificial landing spikes. `F_s >= 0` guarantees zero attractive ground pull.
- **Per-wheel ray offset:** Casts strictly along world `Vector3.down` from `mountWorld + Vector3.up * 0.35f`, subtracting `0.35f` so vertical distance remains exact even when pitched `±30°` on steep ramps. Per-wheel bump-stop clamp checks each wheel relative to its rotated vertical mount offset (`wheelHitY + wheelRadius - 0.04 - (hullRot * mount).y`).
- **Slope motion & gravity:** Weighted wheel hit normals determine `groundNormal` (never visual pitch alone). Gravity projects onto the slope plane (`F_g,long = -m g sin(grade)`, `F_g,lat = -m g sin(crossSlope)`). When grounded, hull translation follows the contact-plane tangent `(fwdOnSlope, rightOnSlope)` while suspension springs own all heave, dive, squat, bounce, and airborne fall.
- **Powertrain & braking:** Total positive mechanical track power `max(0, F_L v_L) + max(0, F_R v_R)` is clamped to `P_w = enginePowerHp * 745.7 * drivetrainEfficiency`. Low-speed force caps at `265,000 N` (`v_knee = P_w / F_cap = 1.87 m/s`). **Opposing throttle** (`cmd.Throttle` opposing `ForwardSpeedMps` past `0.25 m/s`) **always** engages service braking regardless of slope gravity direction; `stopForce = max(0, mass * |v| / dt + gravLongN * sign(v))` prevents uphill brake kickback and downhill low-speed oscillation while remaining strictly traction-limited (ice slides). Fast throttle release/crossover spools at `6×` normal rate (`18/s` vs `3/s`).
- **Rolling resistance, neutral drivetrain drag & parking hold:** Per-track rolling resistance and neutral engine/drivetrain drag (`engineBrakingForceN + drivetrainViscousDragNsPerM * |v|`, active only when not throttling or braking, faded inside `0.25 m/s`) are clamped strictly inside each track's **remaining combined friction-ellipse budget** (`ClampPassiveToEllipse` given `reqLat`) and cannot reverse velocity in one step. Parking hold engages at neutral input (`|v| < 0.25 m/s`, `|ω_y| < 0.06 rad/s`), zero-snapping only when `|F_g,long| < maxLongGripCapacityN * 0.99` (never bypasses actual surface grip — verified on `20°` low-grip ice sliding).
- **Combined friction ellipse & scrub approximations:** Each track side scales `(F_x, F_y)` together by `1 / sqrt((F_x / (μ_long N))² + (F_y / (μ_lat N))²)` when utilization `> 1`; subsequent passive resistance respects remaining longitudinal ellipse capacity (`<= 1.0000` verified across coast-turn, downhill-steer, cross-slope, low-grip, mixed-surface, and near-zero EditMode tests). **Remaining custom scrub approximation:** yaw scrub torque (`turnScrubScale` × `movingYawScrubFactor`) is modeled as a lumped resisting moment rather than distributed per-road-wheel shear strips across the track contact patch, paired with separate rotational damping rates (`movingSteerYawDamping`, `neutralTurnYawDamping`, `idleYawDamping`).
- **Differential steering:** Neutral turn applies counter-rotating differential force (`neutralTurnForceFactor = 0.56`, `neutralTurnYawDamping = 0.85`). While moving, steering blends `highSpeedSteerScale` (`1.0 → 0.58`), reduces yaw scrub (`1.0 → 0.25`), applies configurable inner-track steering brake (`movingSteerBrakeFactor = 0.36` of `maxServiceBrakeForceN`, not limited by `P/v`) plus outer-track boost (`movingSteerOuterBoostFactor = 0.35`), and damps yaw at `movingSteerYawDamping = 1.45` (`idleYawDamping = 2.8` on release) — achieving responsive `0.30–0.40 s` turns without snap-spin or excessive speed bleed.

## 3. Configuration Summary (`TrackedVehicleProfile`, SI Units)
| Parameter | Value | Parameter | Value |
|---|---|---|---|
| `massKg` | `45,000 kg` | `enginePowerHp` / `efficiency` | `850 hp` / `0.78` (`494.4 kW`) |
| `maxForwardSpeedMps` / `Reverse` | `12.5` (`45 km/h`) / `5.0 m/s` (`18 km/h`) | `lowGearForceCapN` / `maxServiceBrakeForceN` | `265,000 N` / `260,000 N` |
| `engineBrakingForceN` / `drivetrainViscousDragNsPerM` | `32,000 N` / `1,200 N·s/m` | `movingSteerBrakeFactor` / `OuterBoostFactor` | `0.36` / `0.35` |
| `highSpeedSteerScale` / `movingYawScrubFactor` | `0.58` / `0.25` | `moving` / `neutral` / `idle` yaw damping | `1.45` / `0.85` / `2.8 1/s` |
| `wheelsPerSide` / `travel` / `staticSag` | `6` / `0.25 m` / `0.12 m` | `k` / `c` (per wheel) | `310,000 N/m` / `48,000 N·s/m` |
| `trackSpacingM` / `trackLengthM` | `2.80 m` / `4.60 m` | `footprint` / `skin` | `±1.75 × ±2.55 m` / `0.08 m` |
| `yaw` / `pitch` / `roll` inertia | `160k` / `107k` / `55.5k kg·m²` | `aeroDragAreaM2` / `maxHullTiltDegrees` | `7.0 m²` / `36°` |
| `ConcreteRoad` (`μL / μLat / Crr`) | `0.78 / 0.48 / 0.032` | `DryEarth` / `GrassSoft` | `0.72/0.45/0.045` / `0.58/0.38/0.062` |

## 4. Collision Behavior & Planar Footprint Limitations
- Reuses `VehicleCollisionSolver` (`1.75 × 2.55 m`, `0.08 m` skin, `IsDynamicPoseTransitionAllowed`, partial tangent slides, graze-escape yaw fractions).
- On static or dynamic contact, the blocked inward velocity component is stripped immediately from `(ForwardSpeedMps, LateralSpeedMps)` — zero hidden momentum accumulation, zero bouncing, tangent glide preserved, immediate reverse escape.
- **Known limitation (planar footprint):** `VehicleFootprint` evaluates a level XZ OBB centered at ground-base height (`position.y - equilibriumOffset`). Under extreme pitch/roll (`±30°`) or airborne jumps, the rotated 3D chassis corners and placeholder barrel can differ slightly from the planar footprint. Vertical & turret/barrel collision checks are revisited in IF-007/IF-008.

## 5. Timing, Test Arena & Controls
- **Simulation timing:** Single `60 Hz` fixed-step scheduler (`TrackedLocalVehicleAuthority`); bounded catch-up (`maxCatchUpSteps = 4`); pause/focus-loss clears commands and resets accumulator.
- **Test arena (`VehicleDynamicsTest.unity`, Build Settings `[4]`):** `512 × 512 m` terrain (`Grass`/`Earth`/`GravelRoad` alphamaps), `420 m` gravel accel/coast lane (`z = -200..+200`), `34` solid `LaneMarker*` posts (`0.5 × 2.5 × 0.5 m`, layer `9`), `7` solid `BrakeMarker*` posts (`0.35 × 1.4 × 0.35 m`, layer `9`, `0–30 m`), intentionally decorative `5/10/15 m` flat painted turning rings (no collider), `10°`/`20°`/`30°` dry-gravel ramps, uneven sine field, `6` discrete `3.0 m`-wide concrete speed bumps (`0.12–0.20 m`), and static cover/wall obstacles (`50` total `BoxCollider`s, `0` triggers).
- **Controls (tracked scene only):** `W` forward, `S` brake-then-reverse, `A`/`D` differential steer, release `W`/`S` coast, `Space` service brake, `R` reset to spawn, `Escape` pause/resume, Mouse orbit, Scroll zoom.

## 6. Measured Handling & Performance (`Apple M4`, `1920×1080`, Metal)
- **Handling (`handling-metrics.json`):** `0→44 km/h` gravel **`9.48 s`**, max fwd **`45.16 km/h`**, max rev **`18.36 km/h`**, `45→0` brake **`12.80 m`** (`2.05 s`), brake-before-reverse **`true`**, coast `45→0` **`62.41 m`** gravel / **`56.59 m`** earth / **`50.45 m`** grass (`10.32 / 9.32 / 8.28 s`), neutral turn **`46.35 deg/s`**, turning radii `10/20/30/45 km/h` **`11.21 / 18.75 / 26.80 / 40.84 m`** (`t50 = 0.300 / 0.333 / 0.367 / 0.400 s`), `30°` climb **`7.53 km/h`**, `20°` park drift **`0.0000 m`**, static sag **`0.1187 m`**, bump settle **`0.50 s`**, thin-post penetration **`0.0000 m`**.
- **High-speed presentation smoothness (`1280×720`, `45.16 km/h`):** Uncapped (`~908 FPS`): **`0.0%`** zero-move frames (was `93.46%`), mean jump **`0.014 m`** (was `0.209 m`), camera lag **`0.320 m`** (was `2.879 m`); `120 FPS`: **`0.0%`** zero-move frames (was `49.86%`), lag **`0.365 m`**; `60 FPS`: max jump **`0.259 m`** (was `0.418 m`), lag **`0.424 m`**.
- **Simulation-only offline benchmarks (`closeout/tracked/tracked-bench-{1,3,10}v.json`, `6 s`, untruncated, `0 B` steady sim GC):**
  - `1v`: `464.4 FPS` (`2.153 ms`), sim **`0.0319 ms`/tick** (`0.0307` avg / `0.0425` P99 per veh), `12` probes, `3` collQ.
  - `3v`: `560.7 FPS` (`1.783 ms`), sim **`0.0848 ms`/tick** (`0.0279` avg / `0.0395` P99 per veh), `36` probes, `10` collQ.
  - `10v`: `537.1 FPS` (`1.862 ms`), sim **`0.3079 ms`/tick** (`0.0305` avg / `0.0492` P99 per veh), `120` probes, `33` collQ.
- **Integrated rendered-vehicle benchmarks (`closeout/integrated/tracked-integrated-{1,3,10}v.json`, `3 s` warmup + `30 s` steady, all vehicles visible, `0 B` sim GC, `0 B` presentation GC):**
  - `1v`: `480.8 FPS` (`2.080 ms`, P99 `2.448`, 1% low `357.7`), `184` draws / `41,409` tris, sim **`0.0353 ms`/tick**, pres `0.0069 ms`/veh/frame, `61.42 m`, `0.0000 m` overlap.
  - `3v`: `464.6 FPS` (`2.153 ms`, P99 `2.561`, 1% low `348.6`), `331` draws / `50,832` tris, sim **`0.0924 ms`/tick**, pres `0.0055 ms`/veh/frame, `61.42 m`, `0.0000 m` overlap.
  - `10v`: `453.7 FPS` (`2.204 ms`, P99 `2.607`, 1% low `349.0`), `779` draws / `77,351` tris, sim **`0.3384 ms`/tick**, pres `0.0046 ms`/veh/frame, `61.69 m`, `0.0000 m` overlap.
*(M4 is a development workstation baseline, not a minimum-spec guarantee; `10v` benchmarks are offline only and do not authorize `10`-player networking.)*

## 7. Known Limitations & IF-007 Integration Requirements
- **Isolated parity only:** IF-006 verifies local vs. isolated simulated-server identical-command parity (`TrackedLocalVehicleAuthority`); **actual three-player host/client tracked-vehicle networking is a mandatory IF-007 gate** in a **separate tracked-vehicle networking scene** (preserving legacy `NetworkTest` frozen).
- **No turret/barrel controls, external meshes, UV-scrolling tracks, audio, VFX, combat, or AI yet.**
- **Surface traction Inspector editing:** `surfaceTraction` is `[NonSerialized]` on `TrackedVehicleProfile` (configured in code/defaults); consider exposing flat `[SerializeField]` traction overrides on `TrackedVehicleAdapter` if designer tuning requires Inspector sliders in IF-007+.
- **Unity 6.7 `UAC0009` warnings (non-blocking technical debt):** Final macOS build (`if006-build-macos.log`) reports `0` CS errors/warnings and **`3`** non-fatal `UAC0009` deprecation warnings for `DEVELOPMENT_BUILD` in legacy `NetworkVehicleAuthority.cs(225)` and `NetworkSessionController.cs(1184, 1773)` (`0` warnings/errors in IF-006 code).
- **Acceptance status:** IF-006 / `v0.10` **accepted and closed for macOS ARM64** (owner `15/15 PASS`, independent architect review approved, **ADR-012 `accepted`**).
- **Windows `x64`:** Deferred/`BLOCKED` (no `windows-mono` module or Windows host).


## IF-007 Composition Note (`v0.12`)
`TrackedVehicleSimulator` and `VehicleDynamicsTest.unity` (`[4]`) remain completely untouched as the accepted `v0.10` baseline. IF-007 composes `TrackedVehicleSimulator` + `TurretAimSimulator` inside `TrackedArticulatedVehicleSimulator` for offline `TrackedAimTest.unity` (`[6]`) and 3-player `TrackedNetworkTest.unity` (`[5]`). See [TURRET-AND-AIMING.md](TURRET-AND-AIMING.md).
