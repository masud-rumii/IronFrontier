using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Immutable authoritative state snapshot emitted by VehicleKinematicSimulator.
    /// Read-only on presentation and non-authoritative network clients.
    /// </summary>
    [Serializable]
    public readonly struct VehicleStateSnapshot : IEquatable<VehicleStateSnapshot>
    {
        public readonly uint Tick;
        public readonly Vector3 Position;
        public readonly float YawDegrees;
        public readonly Quaternion VisualLocalTilt;
        public readonly bool IsGrounded;
        public readonly uint LastProcessedSequence;
        public readonly bool IsValid;

        public VehicleStateSnapshot(
            uint tick,
            Vector3 position,
            float yawDegrees,
            Quaternion visualLocalTilt,
            bool isGrounded,
            uint lastProcessedSequence,
            bool isValid = true)
        {
            Tick = tick;
            Position = position;
            YawDegrees = yawDegrees;
            VisualLocalTilt = visualLocalTilt;
            IsGrounded = isGrounded;
            LastProcessedSequence = lastProcessedSequence;
            IsValid = isValid;
        }

        public bool Equals(VehicleStateSnapshot other)
        {
            return Tick == other.Tick &&
                   Position.Equals(other.Position) &&
                   YawDegrees.Equals(other.YawDegrees) &&
                   VisualLocalTilt.Equals(other.VisualLocalTilt) &&
                   IsGrounded == other.IsGrounded &&
                   LastProcessedSequence == other.LastProcessedSequence &&
                   IsValid == other.IsValid;
        }

        public override bool Equals(object obj) => obj is VehicleStateSnapshot other && Equals(other);

        public override int GetHashCode()
        {
            return HashCode.Combine(Tick, Position, YawDegrees, VisualLocalTilt, IsGrounded, LastProcessedSequence, IsValid);
        }
    }
}
