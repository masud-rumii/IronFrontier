using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Configurable abstract game weapon profile (IF-010 / v0.18).
    /// Intentionally uses fictional, balanced gameplay parameters rather than
    /// real-world caliber, ballistic table, or penetration modeling.
    /// Zero Unity runtime dependencies beyond Serializable/Mathf.
    /// </summary>
    [Serializable]
    public sealed class WeaponProfile
    {
        public const int DefaultPoolCapacity = 64;
        public const int MinPoolCapacity = 4;
        public const int MaxPoolCapacity = 128;
        public const float DefaultMaxRangeM = 280f;

        public string profileId = "Prototype_MainGun_Abstract";
        public float cooldownSeconds = 2.4f;
        public float projectileSpeedMps = 135f;
        public float gravityScale = 0.35f;
        public float maxRangeM = DefaultMaxRangeM;
        public float maxLifetimeSeconds = 2.5f;
        public int poolCapacity = DefaultPoolCapacity;
        public bool allowFireWhileMoving = true;
        public bool allowHeldAutoFire = true;
        public bool checkTrunnionToMuzzleClearance = true;

        public bool Validate(out string error)
        {
            if (!IsFinitePositive(cooldownSeconds) || cooldownSeconds < 0.05f || cooldownSeconds > 30f)
            {
                error = "cooldownSeconds must be finite in [0.05, 30].";
                return false;
            }
            if (!IsFinitePositive(projectileSpeedMps) || projectileSpeedMps < 5f || projectileSpeedMps > 1000f)
            {
                error = "projectileSpeedMps must be finite in [5, 1000].";
                return false;
            }
            if (!IsFinite(gravityScale) || gravityScale < 0f || gravityScale > 5f)
            {
                error = "gravityScale must be finite in [0, 5].";
                return false;
            }
            if (!IsFinitePositive(maxRangeM) || maxRangeM < 10f || maxRangeM > 2000f)
            {
                error = "maxRangeM must be finite in [10, 2000].";
                return false;
            }
            if (!IsFinitePositive(maxLifetimeSeconds) || maxLifetimeSeconds < 0.1f || maxLifetimeSeconds > 30f)
            {
                error = "maxLifetimeSeconds must be finite in [0.1, 30].";
                return false;
            }
            if (poolCapacity < MinPoolCapacity || poolCapacity > MaxPoolCapacity)
            {
                error = $"poolCapacity must be in [{MinPoolCapacity}, {MaxPoolCapacity}].";
                return false;
            }
            error = null;
            return true;
        }

        public static WeaponProfile CreateDefaultTrainingProfile() => new WeaponProfile();

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinitePositive(float v) => IsFinite(v) && v > 0f;
    }
}
