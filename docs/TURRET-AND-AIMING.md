# IronFrontier — Turret, Barrel & Aiming Architecture (IF-007 / v0.12)

This document defines the shared turret yaw, barrel elevation, world-space stabilization, dual-reticle aiming UI, and server-authoritative tracked-vehicle multiplayer protocol introduced in **IF-007 / `v0.12`**. Zero combat, projectiles, damage, ammunition, recoil, AI, or WAN networking are included.

## 1. Coordinate & Rotation Conventions (Unity Left-Handed: `+X` Right, `+Y` Up, `+Z` Forward)
- **Hull world orientation:** `Quaternion.Euler(hullPitchDeg, hullYawDeg, hullRollDeg)` (Unity order: roll `Z`, pitch `X` [positive = nose down], yaw `Y` [positive = right]).
- **World aim vector:** `TurretAimSimulator.DirectionFromWorldAngles(yawWorldDeg, pitchWorldDeg)` where `pitchWorldDeg > 0` points **UP** (`+Y`):
  `Quaternion.Euler(-pitchWorldDeg, yawWorldDeg, 0f) * Vector3.forward`.
- **Turret local yaw:** `TurretPivot.localRotation = Quaternion.Euler(0f, turretYawLocalDeg, 0f)` (`[0, 360)` continuous around hull-local `+Y`).
- **Barrel local elevation:** `BarrelPivot.localRotation = Quaternion.Euler(-barrelPitchLocalDeg, 0f, 0f)`. Positive `barrelPitchLocalDeg` raises the muzzle **UP (`+Y`)** — verified both mathematically (`TurretAimSimulator_PositiveElevationRaisesBarrelWorldY`) and against the live `MuzzlePoint.position.y` Transform in PlayMode (`TrackedAimTest_LoadsWithSingleCameraListenerAndArticulatedHierarchy`).

## 2. Mechanical Profile (`TurretAimProfile`, Validated)
| Parameter | Default | Range / Behavior |
|---|---|---|
| `turretTraverseDegPerSec` | `30°/s` | Continuous `360°`, shortest-arc wrap across `0°/360°` |
| Exact `180°` ambiguity | Deterministic `+180°` | Clockwise (`+yaw`) inside `±0.001°` |
| `barrelElevationDegPerSec` | `12°/s` | Clamped within effective min..max |
| `minBarrelElevationDeg` | `-8°` | Depression limit (front/flanks) |
| `maxBarrelElevationDeg` | `+20°` | Elevation limit |
| Rear-deck self-clearance | `|Δyaw| ≥ 145° → -2°` | Prevents barrel clipping into rear hull deck |
| `alignmentToleranceDeg` | `0.5°` | True 3D `Vector3.Angle(actualBarrel, desiredWorld)` |
| Fixed simulation rate | `60 Hz` | Single scheduler per vehicle |

Invalid, negative, zero, or non-finite parameters are rejected by `TurretAimProfile.TryValidate` / `ValidateOrThrow`.

## 3. World-Space Direction Stabilization
Each `60 Hz` tick (`TurretAimSimulator.Step`):
1. If `hasNewAimTarget` is `true` and angles are finite, updates the authoritative desired world direction `(desiredYawWorldDeg, desiredPitchWorldDeg)` (clamped to `[-85°, +85°]`). When `hasNewAimTarget` is `false` (absent aim command, neutral heartbeat, pause/focus loss), the **last valid desired world direction is preserved** rather than snapped to `0°`.
2. Transforms `desiredWorldDir` into full hull-local frame via `Quaternion.Inverse(Quaternion.Euler(hullPitch, hullYaw, hullRoll))` (yaw + pitch + roll).
3. Advances `turretYawLocalDeg` toward the hull-local target azimuth by at most `30°/s × dt` using shortest-arc wrap.
4. Transforms `hullLocalDesired` into the **actual intermediate turret-local frame** (post-yaw-step), computes target pitch, clamps by mechanical limits and rear-deck self-clearance, and advances `barrelPitchLocalDeg` by at most `12°/s × dt`.
5. Computes true 3D angular error between `GetBarrelWorldDirection(...)` and `desiredWorldDir`.

Stabilization is **direction stabilization** only (not automatic target tracking or world-point lock) and remains physically bounded by finite actuator traverse/elevation rates.

## 4. Articulated Hierarchy & Presentation Separation
- `TankRoot` *(authoritative simulation root; `NetworkObject` in `TrackedNetworkTest`)*
  - `VisualHull` *(interpolated pitch/roll from physics suspension)*
    - `HullMesh`, `Track_L`, `Track_R`
    - `Wheel_L_0..5`, `Wheel_R_0..5` *(interpolated compression + track-speed spin)*
    - `TurretPivot` *(interpolated `TurretYawLocalDeg`)*
      - `BarrelPivot` *(interpolated `-BarrelPitchLocalDeg`)*
        - `BarrelMesh`
        - `MuzzlePoint` *(read-only forward reference for obstruction raycast & future combat; zero firing logic)*
  - `CameraTarget` *(smoothed root + `1.15 m` up)*

All parts present from a **single coherent interpolation timestamp** per frame (`TrackedSnapshotInterpolator.LerpCoherent` on remote clients with `100 ms` delay; 1-tick interpolation on Host/local) with zero competing `NetworkTransform`/`NetworkRigidbody` writers.

## 5. Aiming Concepts & Dual-Reticle HUD (`TrackedAimHud`)
Distinct quantities (never conflated):
- **Desired aim direction:** Player's authoritative world-space aiming intent (`(DesiredAimYawDeg, DesiredAimPitchDeg)`).
- **Desired camera ray / crosshair (`+`):** World ray cast from `TrackedAimCameraController` along the desired direction, ignoring local self colliders. Projects preserved world aim point during free-look.
- **Actual barrel direction:** `MuzzlePoint.forward` (physical turret + barrel articulation + hull pitch/roll).
- **Projected barrel marker (hollow procedural ring `O`):** `WorldToScreenPoint` projection of actual barrel ray hit (clamped when behind camera/off-screen). Projected at **`[DefaultExecutionOrder(200)]`** (strictly after vehicle `-10` and camera `100`) so reticles always match the current frame's camera matrix with zero 1-frame lag. Genuine camera-to-barrel parallax is always preserved; the marker is never artificially centered.
  - **Status precedence (`TrackedAimHud.EvaluateReticleStatus`):**
    1. **Amber (`Warning`):** `OBSTRUCTED`, `ELEVATION LIMIT`, `REAR-DECK LIMIT`, or `OFF-SCREEN` (behind camera / clamped). Overrides alignment in all cases.
    2. **Green (`DirectionAligned`):** `DIRECTION ALIGNED` — valid 3D angular alignment (`angularError ≤ 0.5°`) with zero obstruction, mechanical limit, or off-screen clamping. Distinct from projected aim-point coincidence.
    3. **White (`Aligning`):** `ALIGNING` — turret/barrel is still traversing or elevating toward the desired direction without warnings.

## 6. Controls & View Modes (Articulated Tracked Scenes Only)
| Control | Action |
|---|---|
| `W` / `S` | Forward / Brake-then-Reverse (`TrackedVehicleSimulator`) |
| `A` / `D` | Differential hull steering / neutral turn |
| `Space` | Service brake |
| `Mouse` | Adjust desired world aim direction (camera orbits when holding `RMB`) |
| `Hold RMB` | Free-look preserving last desired world aim; releasing smoothly returns camera with zero unintended aim delta |
| `Shift` | Smoothly toggle `ThirdPerson` (`FOV 60°`, `4–18 m`) ↔ `Gunner` (`FOV 40°`) views |
| `Scroll` | Third-person camera zoom (`4–18 m`) |
| `Escape` | Pause / unlock cursor (local-only in multiplayer; freezes offline sim accumulator) |
| `R` *(offline `TrackedAimTest`)* | Reset vehicle, suspension, turret, and camera to spawn |

## 7. Collision & External Barrel Limitation
- Authoritative movement collision remains the accepted planar hull OBB (`1.75 × 2.55 m`, `0.08 m` skin, shared `VehicleCollisionSolver` near-contact escape).
- **Self-hull clearance:** Rear-deck depression clamp (`|Δyaw| ≥ 145° → -2°`).
- **External barrel geometry:** Non-blocking for vehicle movement in IF-007. A read-only raycast from `MuzzlePoint.forward` flags `BarrelObstructed` (`< 25 m`) for HUD awareness (`OBS X.Xm`). Full physical barrel/turret collision boxes and damage remain deferred.

## 8. Wire DTOs, Quantization & Measured Bandwidth (`TrackedNetworkDtos.cs`)
Verified against NGO `3.2.1` `FastBufferWriter` in EditMode (`NetworkDtos_MatchExactFastBufferWriterByteSizesAndQuantizationBounds`):

| DTO | Direction | Exact Size | Fields & Quantization |
|---|---|---|---|
| `TrackedVehicleCommandNet` | Client → Server (unreliable, `30 Hz`) | **`21 B`** | `Sequence` (`u32`), `Throttle` (`f32`), `Steer` (`f32`), `Flags` (`u8`: brake + hasAim), `DesiredAimYawWorldDeg` (`f32`), `DesiredAimPitchWorldDeg` (`f32`). No position/hit/target/sender claims. |
| `TrackedVehicleStateNet` | Server → Everyone (`NetworkVariable`, default `30 Hz`, configurable `10–60 Hz`) | **`61 B`** | `Tick` (`u32`), `LastProcessedSequence` (`u32`), `Position` (`Vector3`), `HullYaw`/`TurretYaw`/`DesiredYaw` (`u16`, `~0.0055°`), `HullPitch`/`Roll`/`BarrelPitch` (`i16`, `~0.0014°`), `DesiredPitch` (`i16`, `~0.0027°`), `Fwd`/`Lat`/`LTrack`/`RTrack` (`i16`, `~0.00076 m/s`), `YawRate` (`i16`, `~0.0027°/s`), `W0..W11` (`12×u8`, `~0.98 mm`), `GroundedMask` (`u16`), `PackedMeta` (`u16`), `EngineLoad` (`u8`). Non-finite states rejected before send; redundant `OwnerClientId` excluded. |

- `AllowedFlagsMask = 0x03` (`ServiceBrake` + `HasAimTarget`); any reserved bit (`0x04..0x80`) is rejected **before** acceptance via `TrackedVehicleCommandValidator.RejectReservedFlags` (ownership checked first, then `OutOfRange`).
- **Telemetry semantics (`TrackedNetworkMetricsReport`, `closeout-v012/`):**
  - `perVehicleSnapshotPubRateHz`: **`30.00 Hz`** per vehicle default (`60.00 Hz` comparison).
  - `aggregateSnapshotPubRateHz`: **`90.01/s`** across 3 vehicles (`180.00/s` at `60 Hz`).
  - `appTxMessagesPerSec` / `appRxMessagesPerSec`: application-layer message call counts (`180.01` Host TX calls/s = `90/s × 2` remote clients; `60.00` Host RX calls/s = `30/s × 2` clients).
  - `appTxBytesPerSec` / `appRxBytesPerSec`: serialized DTO payload bytes only (`30 Hz` Host app TX **`10,981 B/s`**, `3,294,366 B` / `300 s`, Host app RX **`1,260 B/s`**, Client app TX **`630 B/s`**, Client app RX **`5,491 B/s`**; `60 Hz` Host app TX **`21,960 B/s`**).
  - `actualTransportPacketsAvailable = false`, `transportOverheadBytesAvailable = false`: NGO `3.2.1` keeps `INetworkMetrics`/`INetworkHooks`/`MetricHooks`/`NetworkMessageManager` internal (requiring uninstalled `com.unity.multiplayer.tools`) and UTP `6.7.0` keeps `AnalyticsLayer` internal; **actual coalesced UDP datagram counts and wire-level framing bytes are unavailable**.

**Rear-deck clearance coordination:** Entering `|Δyaw| ≥ rearDeckStartYawDeg` (`145°`) while depressed below `-2°` holds turret yaw just outside the boundary (`±144.99°`) and elevates the barrel at the finite `12°/s` rate until clearance reaches `-2°`, then resumes traversal smoothly (no 1-tick snap, works clockwise, counterclockwise, mid-climb cancel, and exact `180°`).
