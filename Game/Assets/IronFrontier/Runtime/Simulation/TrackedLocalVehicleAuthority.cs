using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Offline in-process authority owning a single TrackedVehicleSimulator and a bounded
    /// fixed-step accumulator (60 Hz default). Guarantees exactly one scheduler per vehicle
    /// and clean pause/resume with zero large accumulated timestep.
    /// </summary>
    public sealed class TrackedLocalVehicleAuthority
    {
        private readonly TrackedVehicleSimulator _simulator;
        private float _accumulator;
        private TrackedVehicleCommand _pendingCommand;
        private TrackedVehicleStateSnapshot _previousState;

        public bool IsAuthoritative => true;
        public TrackedVehicleSimulator Simulator => _simulator;
        public TrackedVehicleStateSnapshot PreviousState => _previousState;
        public TrackedVehicleStateSnapshot CurrentState => _simulator.CurrentState;
        public float Accumulator => _accumulator;
        public float FixedDeltaTime => _simulator.Profile.FixedDeltaTime;
        public float InterpolationAlpha => FixedDeltaTime > 0f ? Mathf.Clamp01(_accumulator / FixedDeltaTime) : 1f;

        public TrackedLocalVehicleAuthority(TrackedVehicleSimulator simulator)
        {
            _simulator = simulator;
            _pendingCommand = TrackedVehicleCommand.Neutral(0);
            _previousState = _simulator != null ? _simulator.CurrentState : default;
        }

        public void SubmitCommand(in TrackedVehicleCommand command)
        {
            _pendingCommand = command.IsValid() ? command : TrackedVehicleCommand.Neutral(command.Sequence);
        }

        public void ClearCommand(uint sequence = 0)
        {
            _pendingCommand = TrackedVehicleCommand.Neutral(sequence);
        }

        public void ResetAccumulator()
        {
            _accumulator = 0f;
            _previousState = _simulator.CurrentState;
        }

        public void ResetVehicle(Vector3 groundBasePosition, float yawDegrees, bool snapToStaticSag = true)
        {
            _accumulator = 0f;
            _pendingCommand = TrackedVehicleCommand.Neutral(0);
            _simulator.ResetState(groundBasePosition, yawDegrees, snapToStaticSag);
            _previousState = _simulator.CurrentState;
        }

        public int Advance(float frameDeltaTime, ulong selfId = 0, IReadOnlyList<VehicleFootprint> otherVehicles = null)
        {
            if (frameDeltaTime <= 0f)
            {
                return 0;
            }

            float fixedDt = _simulator.Profile.FixedDeltaTime;
            float maxDelta = fixedDt * _simulator.Profile.maxCatchUpSteps;
            _accumulator += Mathf.Min(frameDeltaTime, maxDelta);

            int stepsExecuted = 0;
            while (_accumulator >= fixedDt && stepsExecuted < _simulator.Profile.maxCatchUpSteps)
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

        public TrackedVehicleStateSnapshot StepFixed(
            in TrackedVehicleCommand command,
            ulong selfId = 0,
            IReadOnlyList<VehicleFootprint> otherVehicles = null)
        {
            _pendingCommand = command.IsValid() ? command : TrackedVehicleCommand.Neutral(command.Sequence);
            _previousState = _simulator.CurrentState;
            return _simulator.Step(_pendingCommand, _simulator.Profile.FixedDeltaTime, selfId, otherVehicles);
        }
    }
}
