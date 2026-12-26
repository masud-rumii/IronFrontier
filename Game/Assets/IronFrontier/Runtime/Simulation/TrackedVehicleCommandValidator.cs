using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Server-side validator for TrackedAimDriveCommand (IF-007).
    /// Enforces ownership, finite values, throttle/steer/aim ranges, wrap-safe monotonic sequences,
    /// per-client rate limits, and stale-input timeout (neutralizes drive/brake while preserving last valid aim).
    /// </summary>
    public sealed class TrackedVehicleCommandValidator
    {
        private readonly int _maxCommandsPerSecond;
        private readonly double _staleInputTimeoutSeconds;

        private bool _hasAcceptedSequence;
        private uint _lastAcceptedSequence;
        private double _lastAcceptedTimeSeconds;
        private double _rateWindowStartSeconds;
        private int _commandsInWindow;

        public int AcceptedCount { get; private set; }
        public int UnauthorizedCount { get; private set; }
        public int NonFiniteCount { get; private set; }
        public int OutOfRangeCount { get; private set; }
        public int StaleSequenceCount { get; private set; }
        public int RateLimitedCount { get; private set; }
        public int RejectedCount => UnauthorizedCount + NonFiniteCount + OutOfRangeCount + StaleSequenceCount + RateLimitedCount;
        public uint LastAcceptedSequence => _lastAcceptedSequence;
        public bool HasAcceptedSequence => _hasAcceptedSequence;

        public TrackedVehicleCommandValidator(int maxCommandsPerSecond = 120, double staleInputTimeoutSeconds = 0.25)
        {
            _maxCommandsPerSecond = Mathf.Max(10, maxCommandsPerSecond);
            _staleInputTimeoutSeconds = Math.Max(0.05, staleInputTimeoutSeconds);
        }

        public void Reset()
        {
            _hasAcceptedSequence = false;
            _lastAcceptedSequence = 0;
            _lastAcceptedTimeSeconds = 0;
            _rateWindowStartSeconds = 0;
            _commandsInWindow = 0;
            AcceptedCount = 0;
            UnauthorizedCount = 0;
            NonFiniteCount = 0;
            OutOfRangeCount = 0;
            StaleSequenceCount = 0;
            RateLimitedCount = 0;
        }

        public bool Validate(
            ulong senderClientId,
            ulong expectedOwnerClientId,
            in TrackedAimDriveCommand rawCommand,
            double serverTimeSeconds,
            out TrackedAimDriveCommand validatedCommand,
            out CommandRejectReason reason)
        {
            validatedCommand = default;

            if (senderClientId != expectedOwnerClientId)
            {
                UnauthorizedCount++;
                reason = CommandRejectReason.UnauthorizedOwner;
                return false;
            }

            if (!IsFinite(rawCommand.Throttle) ||
                !IsFinite(rawCommand.Steer) ||
                !IsFinite(rawCommand.DesiredAimYawWorldDeg) ||
                !IsFinite(rawCommand.DesiredAimPitchWorldDeg))
            {
                NonFiniteCount++;
                reason = CommandRejectReason.NonFiniteValue;
                return false;
            }

            if (rawCommand.Throttle < -1.001f || rawCommand.Throttle > 1.001f ||
                rawCommand.Steer < -1.001f || rawCommand.Steer > 1.001f)
            {
                OutOfRangeCount++;
                reason = CommandRejectReason.OutOfRange;
                return false;
            }

            if (rawCommand.HasAimTarget)
            {
                if (rawCommand.DesiredAimYawWorldDeg < -360.001f || rawCommand.DesiredAimYawWorldDeg > 720.001f ||
                    rawCommand.DesiredAimPitchWorldDeg < -89.001f || rawCommand.DesiredAimPitchWorldDeg > 89.001f)
                {
                    OutOfRangeCount++;
                    reason = CommandRejectReason.OutOfRange;
                    return false;
                }
            }

            if (_hasAcceptedSequence && !VehicleCommand.IsSequenceNewer(rawCommand.Sequence, _lastAcceptedSequence))
            {
                StaleSequenceCount++;
                reason = CommandRejectReason.StaleOrDuplicateSequence;
                return false;
            }

            if (serverTimeSeconds - _rateWindowStartSeconds >= 1.0 || serverTimeSeconds < _rateWindowStartSeconds)
            {
                _rateWindowStartSeconds = serverTimeSeconds;
                _commandsInWindow = 0;
            }

            if (_commandsInWindow >= _maxCommandsPerSecond)
            {
                RateLimitedCount++;
                reason = CommandRejectReason.RateLimited;
                return false;
            }

            _commandsInWindow++;
            _hasAcceptedSequence = true;
            _lastAcceptedSequence = rawCommand.Sequence;
            _lastAcceptedTimeSeconds = serverTimeSeconds;
            AcceptedCount++;

            validatedCommand = new TrackedAimDriveCommand(
                rawCommand.Sequence,
                Mathf.Clamp(rawCommand.Throttle, -1f, 1f),
                Mathf.Clamp(rawCommand.Steer, -1f, 1f),
                rawCommand.ServiceBrake,
                rawCommand.HasAimTarget,
                rawCommand.HasAimTarget ? Mathf.Repeat(rawCommand.DesiredAimYawWorldDeg, 360f) : 0f,
                rawCommand.HasAimTarget ? Mathf.Clamp(rawCommand.DesiredAimPitchWorldDeg, -85f, 85f) : 0f);
            reason = CommandRejectReason.None;
            return true;
        }

        public bool RejectReservedFlags(ulong senderClientId, ulong expectedOwnerClientId, out CommandRejectReason reason)
        {
            if (senderClientId != expectedOwnerClientId)
            {
                UnauthorizedCount++;
                reason = CommandRejectReason.UnauthorizedOwner;
                return false;
            }

            OutOfRangeCount++;
            reason = CommandRejectReason.OutOfRange;
            return false;
        }

        public bool IsInputStale(double serverTimeSeconds)
        {
            if (!_hasAcceptedSequence) return true;
            return (serverTimeSeconds - _lastAcceptedTimeSeconds) > _staleInputTimeoutSeconds;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
