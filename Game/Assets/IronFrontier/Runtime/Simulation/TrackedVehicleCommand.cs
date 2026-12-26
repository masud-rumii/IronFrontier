using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Normalized tracked-vehicle input intent reusing VehicleCommand plus tracked-only service brake.
    /// Keeps legacy VehicleCommand untouched for Phase 1 regression safety.
    /// </summary>
    [Serializable]
    public readonly struct TrackedVehicleCommand : IEquatable<TrackedVehicleCommand>
    {
        public readonly VehicleCommand Drive;
        public readonly bool ServiceBrake;

        public uint Sequence => Drive.Sequence;
        public float Throttle => Drive.Throttle;
        public float Steer => Drive.Steer;

        public TrackedVehicleCommand(uint sequence, float throttle, float steer, bool serviceBrake = false)
        {
            Drive = new VehicleCommand(sequence, throttle, steer);
            ServiceBrake = serviceBrake;
        }

        public TrackedVehicleCommand(in VehicleCommand drive, bool serviceBrake = false)
        {
            Drive = drive;
            ServiceBrake = serviceBrake;
        }

        public static TrackedVehicleCommand Neutral(uint sequence) =>
            new TrackedVehicleCommand(VehicleCommand.Neutral(sequence), serviceBrake: false);

        public bool IsValid() => Drive.IsValid();

        public TrackedVehicleCommand Clamped() =>
            new TrackedVehicleCommand(Drive.Clamped(), ServiceBrake);

        public bool Equals(TrackedVehicleCommand other) =>
            Drive.Equals(other.Drive) && ServiceBrake == other.ServiceBrake;

        public override bool Equals(object obj) => obj is TrackedVehicleCommand other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Drive, ServiceBrake);
    }
}
