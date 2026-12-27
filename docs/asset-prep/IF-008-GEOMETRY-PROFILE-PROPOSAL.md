# IF-008 / v0.14 Stage D — Proposed Authoritative Vehicle Geometry Profile Changes (Review-Only)

**Status:** **PROPOSAL ONLY — NOT IMPLEMENTED.** Zero simulation, collision, aiming, networking, or scene files have been modified. Preserves the accepted `v0.12` baseline (`57302fb`).

---

## 1. Rationale

Under the approved **Option A (1:1 true proportions)** scale policy, the prepared `IF-ASSET-001` (*Abrams*) model measures **`3.9986 m` wide × `7.9985 m` hull length** (`10.1335 m` overall including barrel, `2.6939 m` turret roof, `4.4759 m` whip antennas). Keeping IronFrontier's current `v0.12` `5.10 m × 3.50 m` collision envelope would leave **`1.45 m` of hull overhanging front and rear** and **`0.25 m` per side** outside the collision box, causing visible vehicle-to-vehicle and wall clipping.

---

## 2. Proposed `TrackedVehicleProfile` Changes (`Game/Assets/IronFrontier/Runtime/Simulation/TrackedVehicleProfile.cs`)

| Field | Current `v0.12` | Measured `Abrams_LOD0` | Proposed Value | Justification / Impact |
| --- | ---: | ---: | ---: | --- |
| `footprintHalfWidthM` | `1.75 m` (`3.50 m` wide) | `1.9993 m` (`3.999 m` skirts) | **`2.00 m`** | Wraps side armor skirts cleanly (`+0.001 m` margin) |
| `footprintHalfLengthM` | `2.55 m` (`5.10 m` long) | `3.9993 m` (`7.999 m` hull) | **`4.00 m`** | Wraps full hull front-to-rear without clipping (barrel remains non-blocking per IF-007) |
| `trackSpacingM` | `2.80 m` | `3.1296 m` (`±1.5648 m`) | **`3.13 m`** | Aligns differential steering torque lever arm & left/right suspension rays with actual tracks |
| `trackLengthM` | `4.60 m` | `4.5259 m` (`2.394` to `-2.132`) | **`4.53 m`** | Matches exact `RoadWheel_01..06` longitudinal wheelbase (delta `-0.07 m`, minimal physics shift) |
| `wheelRadiusM` | `0.35 m` | `0.4270 m` | **`0.427 m`** | Matches actual visual road wheel radius (`ω = v_track / r` zero-slip spin!) |
| `collisionHeightM` | `1.20 m` | `1.766 m` hull top (`2.694 m` turret) | **`1.77 m`** (keep hull-only) | Covers full hull volume for obstacle queries; turret clearance check stays separate |
| `collisionBoxHalfHeightM` | `0.60 m` | — | **`0.88 m`** | Half of `1.77 m` |
| `comHeightAboveGroundM` | `0.90 m` | `~0.95–1.05 m` visual bulk | **`0.95 m`** | Slight realistic lift proportional to larger hull/turret height (re-check slope stability) |
| `collisionSkinM` | `0.08 m` | — | **`0.08 m` (unchanged)** | Preserves accepted IF-004/005 near-contact escape solver |
| `suspensionTravelM` / `staticSagTargetM` | `0.25 m` / `0.12 m` | Skirt bottom `0.815 m`, wheel top `0.905 m` | **`0.25 m` / `0.12 m` (unchanged)** | Wheels tuck cleanly behind skirts across full travel |
| `massKg`, `enginePowerHp`, `springStiffnessNPerM`, `dampingNsPerM` | `45t`, `850 hp`, `310k`, `48k` | — | **Unchanged initially** | Preserves owner-accepted `v0.10` driving feel (note: real M1A2 is ~60–68t; optional future tuning milestone, NOT mixed into IF-008!) |

*Derived change:* `VehicleSimulationConfig.footprintRadius` auto-updates from `3.09 m` (`√(1.75²+2.55²)`) to **`4.47 m`** (`√(2.00²+4.00²)`). `yawInertiaKgM2` can remain `160,000` initially to avoid disturbing accepted steering feel (flag if `trackSpacingM: 2.80 → 3.13` slightly increases yaw authority — measure turning radii before tuning!).

---

## 3. Proposed `TurretAimProfile` Change (`Game/Assets/IronFrontier/Runtime/Simulation/TurretAimProfile.cs`)

Measured directly from `Abrams_Prepared.blend` (excluding mantlet shield) against `rear_deck_max_y = 1.7658 m` at `yaw = 180°`:

| Depression | Gun Tube Min Y Over Deck | Clearance vs. `1.766 m` Deck | Status |
| ---: | ---: | ---: | --- |
| `-8.0°` | `1.479 m` | **`-0.287 m`** | Severe clip |
| `-2.0°` (`v0.12` current) | `1.701 m` | **`-0.065 m`** | Slight graze on rear grille |
| `-1.0°` | `1.738 m` | **`-0.028 m`** | Bare touch |
| **`0.0°`** | `1.775 m` | **`+0.009 m`** | Clears |
| **`+1.0°`** (recommended margin) | `~1.811 m` | **`+0.045 m`** | Safe visual margin (susp. bounce / LOD) |

- **Proposal:** Update **`rearDeckMinElevationDeg`** from `-2.0f` to **`+1.0f`** (or `0.0f` minimum) for the Abrams visual/aim profile, keeping `rearDeckStartYawDeg = 145°` initially and verifying visually at `±145°` diagonal rear-fender corners during Unity integration! Keep `turretTraverseDegPerSec = 30°/s`, `barrelElevationDegPerSec = 12°/s`, `minBarrelElevationDeg = -8°`, `maxBarrelElevationDeg = +20°`.

---

## 4. Spawn Clearance & Arena Impact (`NetworkSessionController.cs` & Test Scenes)

- **Current 3-player spawns:** `(-8, 0, 0)`, `(8, 0, 0)`, `(0, 0, -10)` facing `0°`.
  - Width gap between `(-8,0)` and `(8,0)`: `16.0 - 4.00 = 12.0 m` clear (plenty!).
  - Rear-to-front clearance vs. `(0, 0, -10)`: center distance `12.8 m`, longitudinal gap `10.0 - 4.0 - 4.0 = 2.0 m` (passable, tighter than `v0.12`'s `4.9 m`!). Consider shifting Spawn 3 to **`(0, 0, -14)`** (`6.0 m` longitudinal gap) and checking `FallbackSpawnOffsets` spacing (`≥ 10 m` center-to-center so `4.0 × 8.0 m` vehicles can rotate `360°` freely without spawn overlap!).
- **Turret/camera height check:** `Abrams` turret roof (`2.69 m`) and whip antennas (`4.48 m`) are taller than the primitive tank (`~2.0 m`). Third-person camera pivot height/distance and gunner camera mount offset should come from `TrackedVehicleVisualProfile` rather than hardcoded offsets.
- **Roadside railing / obstacle corridors in `VehicleDynamicsTest`:** `4.00 m` hull width (`+0.50 m` wider than `3.50 m`) requires verifying road/lane width and braking-lane clearance during IF-008 integration!

---

## 5. Required Verification If Approved (Do Not Run Yet)

1. Re-run **all 132+ EditMode/PlayMode tests** — specifically check legacy `VehicleKinematicSimulator` tests keep the original `v0.05` `3.50 × 5.10 m` config untouched (ONLY tracked-vehicle Abrams profile changes, OR versioned profile asset!).
2. **Critical isolation recommendation:** Keep **`VehicleSimulationConfig` (legacy Phase 1 kinematic tests)** at `3.50 × 5.10 m`, and apply the `4.00 × 8.00 m` footprint **only** to `TrackedVehicleProfile.Abrams` (or behind explicit profile config) so **100% of Phase 1 `IF-004`/`IF-005` legacy regressions stay intact without shifting historical baselines!**
3. Re-measure IF-006 handling metrics (`0–45 km/h`, turning radii, coast/brake distances) and IF-004/005/007 near-contact corner escape at `4.00 × 8.00 m`.
4. Re-run all 6 tracked-vehicle standalone multiplayer scenarios (incl. 300 s 3-player soak) and verify zero authoritative overlap beyond `0.001 m`.
5. Run owner acceptance playtest on hull clearance, rear-deck barrel limit, and camera framing.
