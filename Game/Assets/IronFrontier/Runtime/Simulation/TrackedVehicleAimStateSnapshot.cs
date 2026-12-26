using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Combined zero-allocation authoritative snapshot for an articulated tracked vehicle (IF-007).
    /// Composes TrackedVehicleStateSnapshot (IF-006) and TurretAimState (IF-007) without duplication.
    /// </summary>
    public readonly struct TrackedVehicleAimStateSnapshot
    {
        public readonly TrackedVehicleStateSnapshot Vehicle;
        public readonly TurretAimState Turret;

        public bool IsValid => Vehicle.IsValid && Turret.IsValid;
        public uint Tick => Vehicle.Tick;
        public uint LastProcessedSequence => Vehicle.LastProcessedSequence;
        public Vector3 Position => Vehicle.Position;
        public float YawDegrees => Vehicle.YawDegrees;
        public float PitchDegrees => Vehicle.PitchDegrees;
        public float RollDegrees => Vehicle.RollDegrees;

        public TrackedVehicleAimStateSnapshot(in TrackedVehicleStateSnapshot vehicle, in TurretAimState turret)
        {
            Vehicle = vehicle;
            Turret = turret;
        }
    }
}
