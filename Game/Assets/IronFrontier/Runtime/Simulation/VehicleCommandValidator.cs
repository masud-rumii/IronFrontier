using System;

namespace IronFrontier.Simulation
{
    public enum CommandRejectReason
    {
        None,
        UnauthorizedOwner,
        NonFiniteValue,
        OutOfRange,
        StaleOrDuplicateSequence,
        RateLimited
    }

    /// <summary>
    /// Server-side validator for incoming vehicle commands. Enforces owner identity,
    /// finite values, permitted axis range, wrap-safe monotonic sequence numbers,
    /// per-client rate limiting using server time, and stale-input timeout.
    /// </summary>
    public sealed class VehicleCommandValidator
    {
        private ulong _expectedOwnerClientId;
        private int _maxCommandsPerSecond;
        private double _staleInputTimeoutSeconds;

        private bool _hasAcceptedCommand;
        private uint _lastAcceptedSequence;
        private double _lastAcceptedServerTimeSeconds;
        private double _rateWindowStartSeconds;
        private int _commandsInWindow;
        private int _rejectedCount;
        private CommandRejectReason _lastRejectReason;

        public ulong ExpectedOwnerClientId => _expectedOwnerClientId;
        public bool HasAcceptedCommand => _hasAcceptedCommand;
        public uint LastAcceptedSequence => _lastAcceptedSequence;
        public int RejectedCount => _rejectedCount;
        public CommandRejectReason LastRejectReason => _lastRejectReason;
        public int MaxCommandsPerSecond => _maxCommandsPerSecond;
        public double StaleInputTimeoutSeconds => _staleInputTimeoutSeconds;

        public VehicleCommandValidator(
            ulong expectedOwnerClientId,
            int maxCommandsPerSecond = 120,
            double staleInputTimeoutSeconds = 0.25)
        {
            _expectedOwnerClientId = expectedOwnerClientId;
            _maxCommandsPerSecond = maxCommandsPerSecond > 0 ? maxCommandsPerSecond : 120;
            _staleInputTimeoutSeconds = staleInputTimeoutSeconds >= 0.05 ? staleInputTimeoutSeconds : 0.25;
        }

        public void Reset(ulong newOwnerClientId)
        {
            _expectedOwnerClientId = newOwnerClientId;
            _hasAcceptedCommand = false;
            _lastAcceptedSequence = 0;
            _lastAcceptedServerTimeSeconds = 0.0;
            _rateWindowStartSeconds = 0.0;
            _commandsInWindow = 0;
            _rejectedCount = 0;
            _lastRejectReason = CommandRejectReason.None;
        }

        public bool ValidateAndAccept(
            ulong senderClientId,
            in VehicleCommand command,
            double serverTimeSeconds,
            out CommandRejectReason reason)
        {
            if (senderClientId != _expectedOwnerClientId)
            {
                return Reject(CommandRejectReason.UnauthorizedOwner, out reason);
            }

            if (!command.IsFinite())
            {
                return Reject(CommandRejectReason.NonFiniteValue, out reason);
            }

            if (!command.IsWithinRange())
            {
                return Reject(CommandRejectReason.OutOfRange, out reason);
            }

            if (_hasAcceptedCommand && !VehicleCommand.IsSequenceNewer(command.Sequence, _lastAcceptedSequence))
            {
                return Reject(CommandRejectReason.StaleOrDuplicateSequence, out reason);
            }

            // Sliding 1-second server-clock rate window.
            if (!_hasAcceptedCommand || serverTimeSeconds - _rateWindowStartSeconds >= 1.0)
            {
                _rateWindowStartSeconds = serverTimeSeconds;
                _commandsInWindow = 0;
            }

            if (_commandsInWindow >= _maxCommandsPerSecond)
            {
                return Reject(CommandRejectReason.RateLimited, out reason);
            }

            _commandsInWindow++;
            _hasAcceptedCommand = true;
            _lastAcceptedSequence = command.Sequence;
            _lastAcceptedServerTimeSeconds = serverTimeSeconds;
            _lastRejectReason = CommandRejectReason.None;
            reason = CommandRejectReason.None;
            return true;
        }

        public bool IsTimedOut(double serverTimeSeconds)
        {
            if (!_hasAcceptedCommand)
            {
                return true;
            }

            return (serverTimeSeconds - _lastAcceptedServerTimeSeconds) > _staleInputTimeoutSeconds;
        }

        private bool Reject(CommandRejectReason rejectReason, out CommandRejectReason reason)
        {
            _rejectedCount++;
            _lastRejectReason = rejectReason;
            reason = rejectReason;
            return false;
        }
    }
}
