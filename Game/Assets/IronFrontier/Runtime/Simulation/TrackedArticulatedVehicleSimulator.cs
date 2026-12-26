using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Composition wrapper uniting the accepted TrackedVehicleSimulator (IF-006) with the new
    /// TurretAimSimulator (IF-007). Zero changes to VehicleDynamicsTest or accepted v0.10 handling.
    /// Zero heap allocations per Step().
    /// </summary>
    public sealed class TrackedArticulatedVehicleSimulator
    {
        private readonly TrackedVehicleSimulator _vehicle;
        private readonly TurretAimSimulator _turret;

        public TrackedVehicleSimulator Vehicle => _vehicle;
        public TurretAimSimulator Turret => _turret;
        public TrackedVehicleProfile VehicleProfile => _vehicle.Profile;
        public TurretAimProfile TurretProfile => _turret.Profile;
        public TrackedVehicleAimStateSnapshot CurrentState => new TrackedVehicleAimStateSnapshot(_vehicle.CurrentState, _turret.CurrentState);
        public int LastStepGroundProbes => _vehicle.LastStepGroundProbes;
        public int LastStepCollisionQueries => _vehicle.LastStepCollisionQueries;

        public TrackedArticulatedVehicleSimulator(
            TrackedVehicleProfile vehicleProfile,
            TurretAimProfile turretProfile,
            ITrackedEnvironmentProbe probe)
        {
            _vehicle = new TrackedVehicleSimulator(vehicleProfile, probe);
            _turret = new TurretAimSimulator(turretProfile);
        }

        public VehicleFootprint GetFootprint(ulong id) => _vehicle.GetFootprint(id);

        public void ResetState(Vector3 groundBasePosition, float yawDegrees, bool snapToStaticSag = true)
        {
            _vehicle.ResetState(groundBasePosition, yawDegrees, snapToStaticSag);
            _turret.ResetState(_vehicle.YawDegrees, 0f, 0f);
        }

        public TrackedVehicleAimStateSnapshot Step(
            in TrackedAimDriveCommand command,
            float fixedDeltaTime,
            ulong selfId = 0,
            IReadOnlyList<VehicleFootprint> otherVehicles = null)
        {
            TrackedVehicleStateSnapshot vs = _vehicle.Step(command.Vehicle, fixedDeltaTime, selfId, otherVehicles);
            TurretAimState ts = _turret.Step(
                vs.PitchDegrees,
                vs.YawDegrees,
                vs.RollDegrees,
                command.HasAimTarget,
                command.DesiredAimYawWorldDeg,
                command.DesiredAimPitchWorldDeg,
                fixedDeltaTime);
            return new TrackedVehicleAimStateSnapshot(in vs, in ts);
        }
    }
}
