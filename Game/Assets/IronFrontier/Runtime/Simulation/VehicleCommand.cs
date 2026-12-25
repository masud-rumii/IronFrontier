using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Normalized, immutable driving intent submitted to either local or server authority.
    /// Contains zero authoritative position, rotation, or client deltaTime fields.
    /// </summary>
    [Serializable]
    public readonly struct VehicleCommand : IEquatable<VehicleCommand>
    {
        public const float MaxAxisMagnitude = 1.0f;
        public const float RangeEpsilon = 0.001f;

        public readonly uint Sequence;
        public readonly float Throttle;
        public readonly float Steer;

        public VehicleCommand(uint sequence, float throttle, float steer)
        {
            Sequence = sequence;
            Throttle = throttle;
            Steer = steer;
        }

        public static VehicleCommand Neutral(uint sequence) => new VehicleCommand(sequence, 0f, 0f);

        public bool IsFinite()
        {
            return IsFiniteFloat(Throttle) && IsFiniteFloat(Steer);
        }

        public bool IsWithinRange()
        {
            float limit = MaxAxisMagnitude + RangeEpsilon;
            return Mathf.Abs(Throttle) <= limit && Mathf.Abs(Steer) <= limit;
        }

        public bool IsValid()
        {
            return IsFinite() && IsWithinRange();
        }

        public VehicleCommand Clamped()
        {
            if (!IsFinite())
            {
                return Neutral(Sequence);
            }

            return new VehicleCommand(
                Sequence,
                Mathf.Clamp(Throttle, -MaxAxisMagnitude, MaxAxisMagnitude),
                Mathf.Clamp(Steer, -MaxAxisMagnitude, MaxAxisMagnitude));
        }

        /// <summary>
        /// Wrap-safe sequence comparison (RFC 1982 half-range signed difference).
        /// </summary>
        public static bool IsSequenceNewer(uint candidate, uint lastAccepted)
        {
            return unchecked((int)(candidate - lastAccepted)) > 0;
        }

        public bool Equals(VehicleCommand other)
        {
            return Sequence == other.Sequence &&
                   Throttle.Equals(other.Throttle) &&
                   Steer.Equals(other.Steer);
        }

        public override bool Equals(object obj) => obj is VehicleCommand other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Sequence, Throttle, Steer);

        private static bool IsFiniteFloat(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
