using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    public enum TrackedDriveMode
    {
        Coast = 0,
        Forward = 1,
        Reverse = 2,
        Braking = 3,
        ParkingHold = 4,
        Airborne = 5
    }

    /// <summary>
    /// Zero-allocation inline value struct holding per-wheel telemetry for all 12 road wheels
    /// (indices 0..5 = left track front-to-back, 6..11 = right track front-to-back).
    /// </summary>
    [Serializable]
    public struct TrackedWheelTelemetry12
    {
        public float C0, C1, C2, C3, C4, C5, C6, C7, C8, C9, C10, C11;
        public ushort GroundedMask;

        public float GetCompression(int index)
        {
            return index switch
            {
                0 => C0, 1 => C1, 2 => C2, 3 => C3, 4 => C4, 5 => C5,
                6 => C6, 7 => C7, 8 => C8, 9 => C9, 10 => C10, 11 => C11,
                _ => 0f
            };
        }

        public void SetCompression(int index, float value)
        {
            switch (index)
            {
                case 0: C0 = value; break; case 1: C1 = value; break; case 2: C2 = value; break;
                case 3: C3 = value; break; case 4: C4 = value; break; case 5: C5 = value; break;
                case 6: C6 = value; break; case 7: C7 = value; break; case 8: C8 = value; break;
                case 9: C9 = value; break; case 10: C10 = value; break; case 11: C11 = value; break;
            }
        }

        public bool IsGrounded(int index)
        {
            return index >= 0 && index < 12 && (GroundedMask & (1 << index)) != 0;
        }

        public void SetGrounded(int index, bool grounded)
        {
            if (index < 0 || index >= 12) return;
            if (grounded) GroundedMask |= (ushort)(1 << index);
            else GroundedMask &= (ushort)~(1 << index);
        }

        public float AverageCompression
        {
            get
            {
                return (C0 + C1 + C2 + C3 + C4 + C5 + C6 + C7 + C8 + C9 + C10 + C11) / 12f;
            }
        }
    }

    /// <summary>
    /// Immutable zero-allocation authoritative state snapshot produced by TrackedVehicleSimulator.
    /// Strictly separated from rendered presentation and legacy kinematic VehicleStateSnapshot.
    /// </summary>
    [Serializable]
    public readonly struct TrackedVehicleStateSnapshot
    {
        public readonly uint Tick;
        public readonly uint LastProcessedSequence;
        public readonly Vector3 Position;
        public readonly float YawDegrees;
        public readonly float PitchDegrees;
        public readonly float RollDegrees;
        public readonly Vector3 WorldVelocity;
        public readonly float ForwardSpeedMps;
        public readonly float LateralSpeedMps;
        public readonly float YawRateDegPerSec;
        public readonly float LeftTrackSpeedMps;
        public readonly float RightTrackSpeedMps;
        public readonly float EngineLoad;
        public readonly float GroundInclinationDegrees;
        public readonly SurfaceType DominantSurface;
        public readonly TrackedDriveMode DriveMode;
        public readonly int GroundedWheelCount;
        public readonly bool IsAirborne;
        public readonly bool RecoveredThisTick;
        public readonly bool BlockedThisTick;
        public readonly float TotalNormalForceN;
        public readonly float MechanicalPowerWatts;
        public readonly TrackedWheelTelemetry12 Wheels;
        public readonly bool IsValid;

        public float SpeedKmh => Mathf.Abs(ForwardSpeedMps) * 3.6f;

        public TrackedVehicleStateSnapshot(
            uint tick,
            uint lastProcessedSequence,
            Vector3 position,
            float yawDegrees,
            float pitchDegrees,
            float rollDegrees,
            Vector3 worldVelocity,
            float forwardSpeedMps,
            float lateralSpeedMps,
            float yawRateDegPerSec,
            float leftTrackSpeedMps,
            float rightTrackSpeedMps,
            float engineLoad,
            float groundInclinationDegrees,
            SurfaceType dominantSurface,
            TrackedDriveMode driveMode,
            int groundedWheelCount,
            bool isAirborne,
            bool recoveredThisTick,
            bool blockedThisTick,
            float totalNormalForceN,
            float mechanicalPowerWatts,
            in TrackedWheelTelemetry12 wheels,
            bool isValid = true)
        {
            Tick = tick;
            LastProcessedSequence = lastProcessedSequence;
            Position = position;
            YawDegrees = yawDegrees;
            PitchDegrees = pitchDegrees;
            RollDegrees = rollDegrees;
            WorldVelocity = worldVelocity;
            ForwardSpeedMps = forwardSpeedMps;
            LateralSpeedMps = lateralSpeedMps;
            YawRateDegPerSec = yawRateDegPerSec;
            LeftTrackSpeedMps = leftTrackSpeedMps;
            RightTrackSpeedMps = rightTrackSpeedMps;
            EngineLoad = engineLoad;
            GroundInclinationDegrees = groundInclinationDegrees;
            DominantSurface = dominantSurface;
            DriveMode = driveMode;
            GroundedWheelCount = groundedWheelCount;
            IsAirborne = isAirborne;
            RecoveredThisTick = recoveredThisTick;
            BlockedThisTick = blockedThisTick;
            TotalNormalForceN = totalNormalForceN;
            MechanicalPowerWatts = mechanicalPowerWatts;
            Wheels = wheels;
            IsValid = isValid;
        }
    }
}
