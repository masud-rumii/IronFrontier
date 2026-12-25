using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Offline in-process authority owning a single VehicleKinematicSimulator and a bounded
    /// fixed-step accumulator (default 60 Hz). Prevents double stepping and unbounded catch-up loops.
    /// </summary>
    public sealed class LocalVehicleAuthority : IVehicleAuthority
    {
        private readonly VehicleKinematicSimulator _simulator;
        private float _accumulator;
        private VehicleCommand _pendingCommand;

        public bool IsAuthoritative => true;
        public VehicleKinematicSimulator Simulator => _simulator;
        public VehicleStateSnapshot CurrentState => _simulator.CurrentState;
        public float FixedDeltaTime => _simulator.Config.FixedDeltaTime;

        public LocalVehicleAuthority(VehicleKinematicSimulator simulator)
        {
            _simulator = simulator;
            _pendingCommand = VehicleCommand.Neutral(0);
        }

        public void SubmitCommand(in VehicleCommand command)
        {
            _pendingCommand = command.IsValid() ? command : VehicleCommand.Neutral(command.Sequence);
        }

        public void ClearCommand(uint sequence = 0)
        {
            _pendingCommand = VehicleCommand.Neutral(sequence);
        }

        public void ResetAccumulator()
        {
            _accumulator = 0f;
        }

        /// <summary>
        /// Accumulates frame deltaTime (clamped to avoid spiral-of-death stalls) and advances
        /// the underlying simulator at fixed ticks only.
        /// </summary>
        public int Advance(float frameDeltaTime)
        {
            if (frameDeltaTime <= 0f)
            {
                return 0;
            }

            float fixedDt = _simulator.Config.FixedDeltaTime;
            float maxDelta = fixedDt * _simulator.Config.maxCatchUpSteps;
            _accumulator += Mathf.Min(frameDeltaTime, maxDelta);

            int stepsExecuted = 0;
            while (_accumulator >= fixedDt && stepsExecuted < _simulator.Config.maxCatchUpSteps)
            {
                _simulator.Step(_pendingCommand, fixedDt);
                _accumulator -= fixedDt;
                stepsExecuted++;
            }

            if (_accumulator >= fixedDt)
            {
                // Drop excess backlog after a long hitch rather than running an unbounded catch-up loop.
                _accumulator = 0f;
            }

            return stepsExecuted;
        }

        /// <summary>
        /// Executes exactly one explicit fixed step (used by deterministic tests and benchmarks).
        /// </summary>
        public VehicleStateSnapshot StepFixed(in VehicleCommand command)
        {
            _pendingCommand = command.IsValid() ? command : VehicleCommand.Neutral(command.Sequence);
            return _simulator.Step(_pendingCommand, _simulator.Config.FixedDeltaTime);
        }
    }
}
