using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Bounded 60 Hz offline authority owning a single TrackedArticulatedVehicleSimulator (IF-007).
    /// Exposes PreviousState and InterpolationAlpha for jitter-free presentation interpolation.
    /// </summary>
    public sealed class TrackedArticulatedLocalAuthority
    {
        private readonly TrackedArticulatedVehicleSimulator _simulator;
        private float _accumulator;
        private TrackedAimDriveCommand _pendingCommand;
        private TrackedVehicleAimStateSnapshot _previousState;

        public TrackedArticulatedVehicleSimulator Simulator => _simulator;
        public TrackedVehicleAimStateSnapshot PreviousState => _previousState;
        public TrackedVehicleAimStateSnapshot CurrentState => _simulator.CurrentState;
        public float Accumulator => _accumulator;
        public float FixedDeltaTime => _simulator.VehicleProfile.FixedDeltaTime;
        public float InterpolationAlpha => FixedDeltaTime > 0f ? Mathf.Clamp01(_accumulator / FixedDeltaTime) : 1f;

        public TrackedArticulatedLocalAuthority(TrackedArticulatedVehicleSimulator simulator)
        {
            _simulator = simulator;
            _pendingCommand = TrackedAimDriveCommand.NeutralKeepAim(0);
            _previousState = _simulator != null ? _simulator.CurrentState : default;
        }

        public void SubmitCommand(in TrackedAimDriveCommand command)
        {
            _pendingCommand = command.IsValid() ? command : TrackedAimDriveCommand.NeutralKeepAim(command.Sequence);
        }

        public void ClearDriveKeepAim(uint sequence = 0)
        {
            _pendingCommand = TrackedAimDriveCommand.NeutralKeepAim(sequence);
        }

        public void ResetAccumulator()
        {
            _accumulator = 0f;
            _previousState = _simulator.CurrentState;
        }

        public void ResetVehicle(Vector3 groundBasePosition, float yawDegrees, bool snapToStaticSag = true)
        {
            _accumulator = 0f;
            _pendingCommand = TrackedAimDriveCommand.NeutralKeepAim(0);
            _simulator.ResetState(groundBasePosition, yawDegrees, snapToStaticSag);
            _previousState = _simulator.CurrentState;
        }

        public int Advance(float frameDeltaTime, ulong selfId = 0, IReadOnlyList<VehicleFootprint> otherVehicles = null)
        {
            if (frameDeltaTime <= 0f) return 0;

            float fixedDt = _simulator.VehicleProfile.FixedDeltaTime;
            float maxDelta = fixedDt * _simulator.VehicleProfile.maxCatchUpSteps;
            _accumulator += Mathf.Min(frameDeltaTime, maxDelta);

            int stepsExecuted = 0;
            while (_accumulator >= fixedDt && stepsExecuted < _simulator.VehicleProfile.maxCatchUpSteps)
            {
                _previousState = _simulator.CurrentState;
                _simulator.Step(_pendingCommand, fixedDt, selfId, otherVehicles);
                _accumulator -= fixedDt;
                stepsExecuted++;
            }

            if (_accumulator >= fixedDt)
            {
                _accumulator = 0f;
            }

            return stepsExecuted;
        }

        public TrackedVehicleAimStateSnapshot StepFixed(
            in TrackedAimDriveCommand command,
            ulong selfId = 0,
            IReadOnlyList<VehicleFootprint> otherVehicles = null)
        {
            _pendingCommand = command.IsValid() ? command : TrackedAimDriveCommand.NeutralKeepAim(command.Sequence);
            _previousState = _simulator.CurrentState;
            return _simulator.Step(_pendingCommand, _simulator.VehicleProfile.FixedDeltaTime, selfId, otherVehicles);
        }
    }
}
