using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Configurable mechanical limits and rates for independent turret yaw and barrel elevation (IF-007).
    /// Zero allocations; validated strictly before simulation use.
    ///
    /// Coordinate conventions (Unity left-handed: +X Right, +Y Up, +Z Forward):
    ///   - TurretYawLocalDeg in [0, 360): rotation around hull-local +Y (0 = hull +Z, +90 = hull +X).
    ///   - BarrelPitchLocalDeg in [minBarrelElevationDeg, maxBarrelElevationDeg]: positive raises barrel UP
    ///     toward +Y. In Unity Euler transforms, raising +Z toward +Y uses NEGATIVE local X rotation
    ///     (BarrelPivot.localRotation = Quaternion.Euler(-BarrelPitchLocalDeg, 0f, 0f)).
    /// </summary>
    [Serializable]
    public sealed class TurretAimProfile
    {
        [Header("Actuator Rates (deg/s)")]
        public float turretTraverseDegPerSec = 30f;
        public float barrelElevationDegPerSec = 12f;

        [Header("Elevation Limits (degrees, positive = UP)")]
        public float minBarrelElevationDeg = -8f;
        public float maxBarrelElevationDeg = 20f;

        [Header("Self-Hull Rear Deck Clearance (degrees)")]
        public bool enableRearDeckClearance = true;
        public float rearDeckStartYawDeg = 145f;     // |DeltaAngle(0, turretYawLocal)| >= start
        public float rearDeckMinElevationDeg = -2f;  // prevents barrel clipping into rear hull deck

        [Header("Aiming & Validation")]
        public float alignmentToleranceDeg = 0.5f;
        public float maxWorldAimPitchDeg = 85f;
        public float minWorldAimPitchDeg = -85f;

        public void ValidateOrThrow()
        {
            if (!TryValidate(out string error))
            {
                throw new ArgumentException($"Invalid TurretAimProfile: {error}");
            }
        }

        public bool TryValidate(out string error)
        {
            if (!CheckRange(turretTraverseDegPerSec, "turretTraverseDegPerSec", 1f, 360f, out error)) return false;
            if (!CheckRange(barrelElevationDegPerSec, "barrelElevationDegPerSec", 1f, 180f, out error)) return false;
            if (!CheckRange(minBarrelElevationDeg, "minBarrelElevationDeg", -45f, 0f, out error)) return false;
            if (!CheckRange(maxBarrelElevationDeg, "maxBarrelElevationDeg", 1f, 89f, out error)) return false;
            if (maxBarrelElevationDeg <= minBarrelElevationDeg)
            {
                error = $"maxBarrelElevationDeg ({maxBarrelElevationDeg}) must exceed minBarrelElevationDeg ({minBarrelElevationDeg}).";
                return false;
            }
            if (!CheckRange(rearDeckStartYawDeg, "rearDeckStartYawDeg", 90f, 180f, out error)) return false;
            if (!CheckRange(rearDeckMinElevationDeg, "rearDeckMinElevationDeg", minBarrelElevationDeg, maxBarrelElevationDeg, out error)) return false;
            if (!CheckRange(alignmentToleranceDeg, "alignmentToleranceDeg", 0.05f, 15f, out error)) return false;
            if (!CheckRange(minWorldAimPitchDeg, "minWorldAimPitchDeg", -89f, 0f, out error)) return false;
            if (!CheckRange(maxWorldAimPitchDeg, "maxWorldAimPitchDeg", 1f, 89f, out error)) return false;
            error = string.Empty;
            return true;
        }

        public TurretAimProfile Clone()
        {
            return (TurretAimProfile)MemberwiseClone();
        }

        /// <summary>
        /// Candidate IF-008 rear-deck clearance profile for IF-ASSET-001 (Abrams).
        /// Preserves v0.12 default prototype TurretAimProfile (rearDeckMinElevationDeg = -2 deg) untouched.
        /// Isolated Unity vertex sweep across yaw [145..215 deg] measured -0.0650 m clip at -2 deg,
        /// +0.0093 m tight clearance at 0 deg, and +0.0186 m positive margin across the full sector at +1.0 deg.
        /// </summary>
        public static TurretAimProfile CreateAbramsProfile()
        {
            return new TurretAimProfile
            {
                rearDeckMinElevationDeg = 1.0f
            };
        }

        private static bool CheckRange(float value, string name, float min, float max, out string error)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < min || value > max)
            {
                error = $"{name} out of valid range [{min}, {max}]: {value}";
                return false;
            }

            error = string.Empty;
            return true;
        }
    }
}
