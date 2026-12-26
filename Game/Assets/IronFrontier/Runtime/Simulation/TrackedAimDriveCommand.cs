using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Normalized driving + turret aiming intent DTO shared by offline and server-authoritative play (IF-007).
    /// Carries no client position, velocity, hit points, target identity, or deltaTime.
    /// When HasAimTarget is false, the authoritative simulation preserves its last valid desired aim direction.
    /// </summary>
    [Serializable]
    public readonly struct TrackedAimDriveCommand : IEquatable<TrackedAimDriveCommand>
    {
        public readonly TrackedVehicleCommand Vehicle;
        public readonly bool HasAimTarget;
        public readonly float DesiredAimYawWorldDeg;
        public readonly float DesiredAimPitchWorldDeg;

        public uint Sequence => Vehicle.Sequence;
        public float Throttle => Vehicle.Throttle;
        public float Steer => Vehicle.Steer;
        public bool ServiceBrake => Vehicle.ServiceBrake;

        public TrackedAimDriveCommand(
            in TrackedVehicleCommand vehicle,
            bool hasAimTarget,
            float desiredAimYawWorldDeg,
            float desiredAimPitchWorldDeg)
        {
            Vehicle = vehicle;
            HasAimTarget = hasAimTarget;
            DesiredAimYawWorldDeg = desiredAimYawWorldDeg;
            DesiredAimPitchWorldDeg = desiredAimPitchWorldDeg;
        }

        public TrackedAimDriveCommand(
            uint sequence,
            float throttle,
            float steer,
            bool serviceBrake,
            bool hasAimTarget,
            float desiredAimYawWorldDeg,
            float desiredAimPitchWorldDeg)
        {
            Vehicle = new TrackedVehicleCommand(sequence, throttle, steer, serviceBrake);
            HasAimTarget = hasAimTarget;
            DesiredAimYawWorldDeg = desiredAimYawWorldDeg;
            DesiredAimPitchWorldDeg = desiredAimPitchWorldDeg;
        }

        public static TrackedAimDriveCommand NeutralKeepAim(uint sequence) =>
            new TrackedAimDriveCommand(TrackedVehicleCommand.Neutral(sequence), hasAimTarget: false, 0f, 0f);

        public bool IsValid()
        {
            if (!Vehicle.IsValid()) return false;
            if (!IsFinite(DesiredAimYawWorldDeg) || !IsFinite(DesiredAimPitchWorldDeg)) return false;
            if (!HasAimTarget) return true;
            return DesiredAimYawWorldDeg >= -360f && DesiredAimYawWorldDeg <= 720f &&
                   DesiredAimPitchWorldDeg >= -89f && DesiredAimPitchWorldDeg <= 89f;
        }

        public TrackedAimDriveCommand Clamped()
        {
            float yaw = HasAimTarget && IsFinite(DesiredAimYawWorldDeg) ? Mathf.Repeat(DesiredAimYawWorldDeg, 360f) : 0f;
            float pitch = HasAimTarget && IsFinite(DesiredAimPitchWorldDeg) ? Mathf.Clamp(DesiredAimPitchWorldDeg, -85f, 85f) : 0f;
            return new TrackedAimDriveCommand(Vehicle.Clamped(), HasAimTarget, yaw, pitch);
        }

        public bool Equals(TrackedAimDriveCommand other)
        {
            return Vehicle.Equals(other.Vehicle) &&
                   HasAimTarget == other.HasAimTarget &&
                   DesiredAimYawWorldDeg.Equals(other.DesiredAimYawWorldDeg) &&
                   DesiredAimPitchWorldDeg.Equals(other.DesiredAimPitchWorldDeg);
        }

        public override bool Equals(object obj) => obj is TrackedAimDriveCommand other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Vehicle, HasAimTarget, DesiredAimYawWorldDeg, DesiredAimPitchWorldDeg);

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
