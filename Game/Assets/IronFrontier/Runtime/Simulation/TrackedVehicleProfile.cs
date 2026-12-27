using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    public enum AbramsHandlingPreset
    {
        BaselineA = 0,
        BalancedB = 1,
        AgileC = 2
    }

    /// <summary>
    /// Configurable SI-unit physical profile for the fictional medium-weight development tank (IF-006).
    /// Every field participates directly in TrackedVehicleSimulator force/motion equations.
    /// No decorative parameters.
    /// </summary>
    [Serializable]
    public sealed class TrackedVehicleProfile
    {
        public const float WattsPerHorsepower = 745.699872f;
        public const int WheelsPerSideConstant = 6;
        public const int TotalWheelCount = WheelsPerSideConstant * 2;

        [Header("Mass & Inertia (SI)")]
        public float massKg = 45000f;
        public float gravityMps2 = 9.81f;
        public float yawInertiaKgM2 = 160000f;
        public float pitchInertiaKgM2 = 107000f;
        public float rollInertiaKgM2 = 55500f;
        public float comHeightAboveGroundM = 0.90f;

        [Header("Powertrain & Speed Limits (SI)")]
        public float enginePowerHp = 850f;
        public float drivetrainEfficiency = 0.78f;
        public float maxForwardSpeedMps = 12.5f;   // 45 km/h
        public float maxReverseSpeedMps = 5.0f;    // 18 km/h
        public float lowGearForceCapN = 265000f;
        public float reverseTorqueEfficiency = 0.80f;
        public float maxServiceBrakeForceN = 260000f;
        public float engineBrakingForceN = 32000f;          // neutral drivetrain / engine drag (N)
        public float drivetrainViscousDragNsPerM = 1200f;   // speed-proportional drivetrain drag (N*s/m)
        public float throttleResponseRate = 3.0f;  // 1/s spool rate

        [Header("Aerodynamics (SI)")]
        public float aeroDragAreaM2 = 7.0f;
        public float airDensityKgPerM3 = 1.225f;

        [Header("Steering & Scrub")]
        public float trackSpacingM = 2.80f;
        public float trackLengthM = 4.60f;
        public float neutralTurnForceFactor = 0.56f;
        public float highSpeedSteerScale = 0.58f;
        public float movingSteerBrakeFactor = 0.36f;        // fraction of maxServiceBrakeForceN on inner track
        public float movingSteerOuterBoostFactor = 0.35f;   // fraction of track drive cap added to outer track
        public float maxTurnRateDegPerSec = 52f;
        public float turnScrubScale = 0.30f;       // dimensionless scrub torque factor vs mu_lat * W * L/4
        public float movingYawScrubFactor = 0.25f; // scrub torque ratio at top speed relative to neutral pivot
        public float movingSteerYawDamping = 1.45f; // 1/s rotational damping while moving & steering
        public float neutralTurnYawDamping = 0.85f;// 1/s rotational damping during neutral turn in place
        public float idleYawDamping = 2.8f;        // 1/s rotational damping when steering input released

        [Header("Suspension (6 wheels/side, SI)")]
        public int wheelsPerSide = WheelsPerSideConstant;
        public float suspensionTravelM = 0.25f;
        public float wheelRadiusM = 0.35f;
        public float staticSagTargetM = 0.12f;
        public float springStiffnessNPerM = 310000f;
        public float dampingNsPerM = 48000f;
        public float maxCompressionRateMps = 5.0f;
        public float maxWheelForceMultiplier = 4.0f; // safety cap relative to static wheel weight
        public float pitchAngularDamping = 0.25f;    // extra rotational damping proportional to Ixx
        public float rollAngularDamping = 0.25f;     // extra rotational damping proportional to Izz
        public float maxHullTiltDegrees = 36f;

        [Header("Footprint & Arena (Phase 1 Parity)")]
        public float footprintHalfWidthM = 1.75f;
        public float footprintHalfLengthM = 2.55f;
        public float collisionSkinM = 0.08f;
        public float collisionHeightM = 1.2f;
        public float collisionBoxHalfHeightM = 0.6f;
        public float maxTraversableSlopeDegrees = 36f;
        public Vector2 arenaMin = new Vector2(-260f, -260f);
        public Vector2 arenaMax = new Vector2(260f, 260f);
        public float boundaryMarginM = 4.0f;

        [Header("Ground Recovery & Timing")]
        public float fallbackGroundY = 0f;
        public float missingGroundRecoverySeconds = 1.5f;
        public float maxDropBelowSafeYBeforeRecoveryM = 25f;
        public float maxFallSpeedMps = 35f;
        public int fixedTickRate = 60;
        public int maxCatchUpSteps = 4;

        // Non-serialized to avoid Unity 6000.7.1f1 SerializationBackendV2 nested class-in-class-in-struct
        // Player read crash; inspector-editable traction fields live flat on TrackedVehicleAdapter if overridden.
        [NonSerialized]
        public SurfaceTractionTable surfaceTraction = new SurfaceTractionTable();

        public float UsableWheelPowerWatts => enginePowerHp * WattsPerHorsepower * drivetrainEfficiency;
        public float WeightNewtons => massKg * gravityMps2;
        public float StaticLoadPerWheelN => WeightNewtons / TotalWheelCount;
        public float RestRayLengthM => suspensionTravelM + wheelRadiusM;
        public float WalkableNormalMinY => Mathf.Cos(maxTraversableSlopeDegrees * Mathf.Deg2Rad);
        public float FixedDeltaTime => 1f / Mathf.Max(1, fixedTickRate);

        public void ValidateOrThrow()
        {
            if (!TryValidate(out string error))
            {
                throw new ArgumentException($"Invalid TrackedVehicleProfile: {error}");
            }
        }

        public bool TryValidate(out string error)
        {
            if (!CheckPositive(massKg, "massKg", 1000f, 500000f, out error)) return false;
            if (!CheckPositive(gravityMps2, "gravityMps2", 1f, 30f, out error)) return false;
            if (!CheckPositive(yawInertiaKgM2, "yawInertiaKgM2", 1000f, 5000000f, out error)) return false;
            if (!CheckPositive(pitchInertiaKgM2, "pitchInertiaKgM2", 1000f, 5000000f, out error)) return false;
            if (!CheckPositive(rollInertiaKgM2, "rollInertiaKgM2", 1000f, 5000000f, out error)) return false;
            if (!CheckPositive(comHeightAboveGroundM, "comHeightAboveGroundM", 0.2f, 4f, out error)) return false;

            if (!CheckPositive(enginePowerHp, "enginePowerHp", 10f, 10000f, out error)) return false;
            if (!CheckPositive(drivetrainEfficiency, "drivetrainEfficiency", 0.1f, 1.0f, out error)) return false;
            if (!CheckPositive(maxForwardSpeedMps, "maxForwardSpeedMps", 0.5f, 40f, out error)) return false;
            if (!CheckPositive(maxReverseSpeedMps, "maxReverseSpeedMps", 0.5f, 25f, out error)) return false;
            if (!CheckPositive(lowGearForceCapN, "lowGearForceCapN", 1000f, 5000000f, out error)) return false;
            if (!CheckPositive(reverseTorqueEfficiency, "reverseTorqueEfficiency", 0.1f, 1.2f, out error)) return false;
            if (!CheckPositive(maxServiceBrakeForceN, "maxServiceBrakeForceN", 1000f, 5000000f, out error)) return false;
            if (!IsFinite(engineBrakingForceN) || engineBrakingForceN < 0f || engineBrakingForceN > 300000f)
            {
                error = $"engineBrakingForceN out of range [0, 300000]: {engineBrakingForceN}";
                return false;
            }
            if (!IsFinite(drivetrainViscousDragNsPerM) || drivetrainViscousDragNsPerM < 0f || drivetrainViscousDragNsPerM > 50000f)
            {
                error = $"drivetrainViscousDragNsPerM out of range [0, 50000]: {drivetrainViscousDragNsPerM}";
                return false;
            }
            if (!CheckPositive(throttleResponseRate, "throttleResponseRate", 0.2f, 30f, out error)) return false;

            if (!IsFinite(aeroDragAreaM2) || aeroDragAreaM2 < 0f || aeroDragAreaM2 > 50f)
            {
                error = $"aeroDragAreaM2 out of range [0, 50]: {aeroDragAreaM2}";
                return false;
            }
            if (!CheckPositive(airDensityKgPerM3, "airDensityKgPerM3", 0.1f, 5f, out error)) return false;

            if (!CheckPositive(trackSpacingM, "trackSpacingM", 0.5f, 10f, out error)) return false;
            if (!CheckPositive(trackLengthM, "trackLengthM", 1.0f, 15f, out error)) return false;
            if (!CheckPositive(neutralTurnForceFactor, "neutralTurnForceFactor", 0.05f, 1.0f, out error)) return false;
            if (!CheckPositive(highSpeedSteerScale, "highSpeedSteerScale", 0.05f, 1.0f, out error)) return false;
            if (!CheckPositive(movingSteerBrakeFactor, "movingSteerBrakeFactor", 0.05f, 1.2f, out error)) return false;
            if (!IsFinite(movingSteerOuterBoostFactor) || movingSteerOuterBoostFactor < 0f || movingSteerOuterBoostFactor > 1.0f)
            {
                error = $"movingSteerOuterBoostFactor out of range [0, 1]: {movingSteerOuterBoostFactor}";
                return false;
            }
            if (!CheckPositive(maxTurnRateDegPerSec, "maxTurnRateDegPerSec", 5f, 180f, out error)) return false;
            if (!CheckPositive(turnScrubScale, "turnScrubScale", 0.02f, 1.5f, out error)) return false;
            if (!CheckPositive(movingYawScrubFactor, "movingYawScrubFactor", 0.05f, 1.0f, out error)) return false;
            if (!IsFinite(movingSteerYawDamping) || movingSteerYawDamping < 0f || movingSteerYawDamping > 10f)
            {
                error = $"movingSteerYawDamping out of range [0, 10]: {movingSteerYawDamping}";
                return false;
            }
            if (!IsFinite(neutralTurnYawDamping) || neutralTurnYawDamping < 0f || neutralTurnYawDamping > 10f)
            {
                error = $"neutralTurnYawDamping out of range [0, 10]: {neutralTurnYawDamping}";
                return false;
            }
            if (!IsFinite(idleYawDamping) || idleYawDamping < 0f || idleYawDamping > 10f)
            {
                error = $"idleYawDamping out of range [0, 10]: {idleYawDamping}";
                return false;
            }

            if (wheelsPerSide != WheelsPerSideConstant)
            {
                error = $"wheelsPerSide must equal {WheelsPerSideConstant} for fixed zero-alloc telemetry, got {wheelsPerSide}";
                return false;
            }
            if (!CheckPositive(suspensionTravelM, "suspensionTravelM", 0.05f, 1.0f, out error)) return false;
            if (!CheckPositive(wheelRadiusM, "wheelRadiusM", 0.1f, 1.5f, out error)) return false;
            if (!CheckPositive(staticSagTargetM, "staticSagTargetM", 0.01f, suspensionTravelM * 0.9f, out error)) return false;
            if (!CheckPositive(springStiffnessNPerM, "springStiffnessNPerM", 1000f, 5000000f, out error)) return false;
            if (!IsFinite(dampingNsPerM) || dampingNsPerM < 0f || dampingNsPerM > 1000000f)
            {
                error = $"dampingNsPerM out of range [0, 1000000]: {dampingNsPerM}";
                return false;
            }
            if (!CheckPositive(maxCompressionRateMps, "maxCompressionRateMps", 0.5f, 25f, out error)) return false;
            if (!CheckPositive(maxWheelForceMultiplier, "maxWheelForceMultiplier", 1.5f, 10f, out error)) return false;
            if (!IsFinite(pitchAngularDamping) || pitchAngularDamping < 0f || pitchAngularDamping > 10f)
            {
                error = $"pitchAngularDamping out of range [0, 10]: {pitchAngularDamping}";
                return false;
            }
            if (!IsFinite(rollAngularDamping) || rollAngularDamping < 0f || rollAngularDamping > 10f)
            {
                error = $"rollAngularDamping out of range [0, 10]: {rollAngularDamping}";
                return false;
            }
            if (!CheckPositive(maxHullTiltDegrees, "maxHullTiltDegrees", 5f, 45f, out error)) return false;

            if (!CheckPositive(footprintHalfWidthM, "footprintHalfWidthM", 0.25f, 10f, out error)) return false;
            if (!CheckPositive(footprintHalfLengthM, "footprintHalfLengthM", 0.25f, 15f, out error)) return false;
            if (!CheckPositive(collisionSkinM, "collisionSkinM", 0.01f, 0.5f, out error)) return false;
            if (!CheckPositive(collisionHeightM, "collisionHeightM", 0.2f, 5f, out error)) return false;
            if (!CheckPositive(collisionBoxHalfHeightM, "collisionBoxHalfHeightM", 0.15f, 4f, out error)) return false;
            if (!CheckPositive(maxTraversableSlopeDegrees, "maxTraversableSlopeDegrees", 10f, 60f, out error)) return false;
            if (!IsFinite(arenaMin.x) || !IsFinite(arenaMin.y) || !IsFinite(arenaMax.x) || !IsFinite(arenaMax.y) ||
                arenaMax.x <= arenaMin.x + 8f || arenaMax.y <= arenaMin.y + 8f)
            {
                error = $"Invalid arena bounds: min={arenaMin} max={arenaMax}";
                return false;
            }
            if (!CheckPositive(boundaryMarginM, "boundaryMarginM", 0.5f, 50f, out error)) return false;
            if (!IsFinite(fallbackGroundY)) { error = $"fallbackGroundY not finite: {fallbackGroundY}"; return false; }
            if (!CheckPositive(missingGroundRecoverySeconds, "missingGroundRecoverySeconds", 0.2f, 30f, out error)) return false;
            if (!CheckPositive(maxDropBelowSafeYBeforeRecoveryM, "maxDropBelowSafeYBeforeRecoveryM", 2f, 200f, out error)) return false;
            if (!CheckPositive(maxFallSpeedMps, "maxFallSpeedMps", 5f, 120f, out error)) return false;
            if (fixedTickRate < 15 || fixedTickRate > 120) { error = $"fixedTickRate out of range [15, 120]: {fixedTickRate}"; return false; }
            if (maxCatchUpSteps < 1 || maxCatchUpSteps > 8) { error = $"maxCatchUpSteps out of range [1, 8]: {maxCatchUpSteps}"; return false; }

            if (surfaceTraction == null) { error = "surfaceTraction table is null."; return false; }
            return surfaceTraction.TryValidate(out error);
        }

        public VehicleSimulationConfig ToFootprintConfig()
        {
            return new VehicleSimulationConfig
            {
                footprintRadius = Mathf.Sqrt(footprintHalfWidthM * footprintHalfWidthM + footprintHalfLengthM * footprintHalfLengthM),
                footprintHalfWidth = footprintHalfWidthM,
                footprintHalfLength = footprintHalfLengthM,
                collisionHeight = collisionHeightM,
                collisionBoxHalfHeight = collisionBoxHalfHeightM,
                collisionSkin = collisionSkinM,
                maxTraversableSlopeDegrees = maxTraversableSlopeDegrees,
                arenaMin = arenaMin,
                arenaMax = arenaMax,
                boundaryMargin = boundaryMarginM,
                fallbackGroundY = fallbackGroundY,
                fixedTickRate = fixedTickRate,
                maxCatchUpSteps = maxCatchUpSteps
            };
        }

        public TrackedVehicleProfile Clone()
        {
            var copy = (TrackedVehicleProfile)MemberwiseClone();
            copy.surfaceTraction = surfaceTraction != null ? surfaceTraction.Clone() : new SurfaceTractionTable();
            return copy;
        }

        /// <summary>
        /// Candidate IF-008 Option A (1:1 true proportions) geometry profile for IF-ASSET-001 (Abrams).
        /// Preserves v0.12 default prototype TrackedVehicleProfile and legacy VehicleSimulationConfig untouched.
        /// Note: collisionHeightM is the vertical CENTER of the obstacle overlap/sweep box (NOT total height),
        /// with half-height collisionBoxHalfHeightM. Keeping 1.20 / 0.60 covers [0.60 m .. 1.80 m] above ground,
        /// matching the 1.766 m Abrams hull top while still catching 1.4 m brake markers and low barriers.
        /// Mass, engine power, braking, traction, steering, and suspension rates stay unchanged for this stage.
        /// </summary>
        public static TrackedVehicleProfile CreateAbramsProfile() => CreateAbramsProfile(AbramsHandlingPreset.AgileC);

        public static TrackedVehicleProfile CreateAbramsProfile(AbramsHandlingPreset preset)
        {
            var profile = new TrackedVehicleProfile
            {
                footprintHalfWidthM = 2.00f,
                footprintHalfLengthM = 4.00f,
                trackSpacingM = 3.13f,
                trackLengthM = 4.53f,
                wheelRadiusM = 0.427f,
                collisionHeightM = 1.20f,
                collisionBoxHalfHeightM = 0.60f,
                wheelsPerSide = WheelsPerSideConstant
            };

            if (preset == AbramsHandlingPreset.BalancedB)
            {
                // Recommended IF-008 tactical handling: faster medium/high-speed turning while preserving
                // 45t mass, accel, braking, coasting, 52 deg/s neutral pivot, and monotonic radius widening.
                profile.highSpeedSteerScale = 0.62f;
                profile.movingSteerBrakeFactor = 0.40f;
                profile.movingSteerOuterBoostFactor = 0.42f;
                profile.movingYawScrubFactor = 0.22f;
                profile.movingSteerYawDamping = 1.10f;
            }
            else if (preset == AbramsHandlingPreset.AgileC)
            {
                // Optional agile comparison preset for owner playtesting (A/B/C toggle via H key).
                profile.highSpeedSteerScale = 0.68f;
                profile.movingSteerBrakeFactor = 0.44f;
                profile.movingSteerOuterBoostFactor = 0.50f;
                profile.movingYawScrubFactor = 0.18f;
                profile.movingSteerYawDamping = 0.90f;
                profile.maxTurnRateDegPerSec = 56f;
            }

            return profile;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool CheckPositive(float value, string name, float min, float max, out string error)
        {
            if (!IsFinite(value) || value < min || value > max)
            {
                error = $"{name} out of valid range [{min}, {max}]: {value}";
                return false;
            }

            error = string.Empty;
            return true;
        }
    }
}
