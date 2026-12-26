using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Networking
{
    /// <summary>
    /// Fixed 16-slot zero-allocation ring-buffer snapshot interpolator for articulated tracked vehicles (IF-007).
    /// Handles wrap-safe tick comparison, duplicate/stale rejection, reordered packets, buffer underflow/overflow,
    /// and coherent single-timestamp interpolation across hull, suspension wheels, tracks, turret, and barrel.
    /// </summary>
    public sealed class TrackedSnapshotInterpolator
    {
        private struct Entry
        {
            public double ReceiveTime;
            public TrackedVehicleAimStateSnapshot State;
        }

        private readonly Entry[] _entries = new Entry[16];
        private int _count;
        private int _writeIndex;
        private uint _latestTick;
        private bool _hasSample;

        public bool HasSample => _hasSample;
        public int BufferedCount => _count;
        public uint LatestTick => _latestTick;

        public void Reset()
        {
            _count = 0;
            _writeIndex = 0;
            _latestTick = 0;
            _hasSample = false;
        }

        public bool Push(in TrackedVehicleAimStateSnapshot snapshot, double receiveTimeSeconds)
        {
            if (!snapshot.IsValid) return false;
            if (_hasSample && !VehicleCommand.IsSequenceNewer(snapshot.Tick, _latestTick)) return false;

            _entries[_writeIndex] = new Entry
            {
                ReceiveTime = receiveTimeSeconds,
                State = snapshot
            };

            _writeIndex = (_writeIndex + 1) % _entries.Length;
            if (_count < _entries.Length) _count++;
            _latestTick = snapshot.Tick;
            _hasSample = true;
            return true;
        }

        public bool Evaluate(
            double renderTimeSeconds,
            out TrackedVehicleAimStateSnapshot interpolated)
        {
            if (!_hasSample || _count == 0)
            {
                interpolated = default;
                return false;
            }

            int oldestIdx = (_writeIndex - _count + _entries.Length) % _entries.Length;
            int newestIdx = (_writeIndex - 1 + _entries.Length) % _entries.Length;

            if (_count == 1 || renderTimeSeconds <= _entries[oldestIdx].ReceiveTime)
            {
                interpolated = _entries[oldestIdx].State;
                return true;
            }

            if (renderTimeSeconds >= _entries[newestIdx].ReceiveTime)
            {
                interpolated = _entries[newestIdx].State;
                return true;
            }

            for (int i = 0; i < _count - 1; i++)
            {
                int idxA = (oldestIdx + i) % _entries.Length;
                int idxB = (oldestIdx + i + 1) % _entries.Length;
                Entry a = _entries[idxA];
                Entry b = _entries[idxB];
                if (renderTimeSeconds >= a.ReceiveTime && renderTimeSeconds <= b.ReceiveTime)
                {
                    double span = b.ReceiveTime - a.ReceiveTime;
                    float t = span > 0.0001 ? Mathf.Clamp01((float)((renderTimeSeconds - a.ReceiveTime) / span)) : 1f;
                    interpolated = LerpCoherent(in a.State, in b.State, t);
                    return true;
                }
            }

            interpolated = _entries[newestIdx].State;
            return true;
        }

        public static TrackedVehicleAimStateSnapshot LerpCoherent(
            in TrackedVehicleAimStateSnapshot a,
            in TrackedVehicleAimStateSnapshot b,
            float t)
        {
            if (b.Vehicle.RecoveredThisTick || (b.Position - a.Position).sqrMagnitude > 4.0f)
            {
                return b;
            }

            float yaw = Mathf.LerpAngle(a.YawDegrees, b.YawDegrees, t);
            float pitch = Mathf.LerpAngle(a.PitchDegrees, b.PitchDegrees, t);
            float roll = Mathf.LerpAngle(a.RollDegrees, b.RollDegrees, t);
            float turretYaw = Mathf.LerpAngle(a.Turret.TurretYawLocalDeg, b.Turret.TurretYawLocalDeg, t);
            float barrelPitch = Mathf.Lerp(a.Turret.BarrelPitchLocalDeg, b.Turret.BarrelPitchLocalDeg, t);
            float desiredYaw = Mathf.LerpAngle(a.Turret.DesiredAimYawWorldDeg, b.Turret.DesiredAimYawWorldDeg, t);
            float desiredPitch = Mathf.Lerp(a.Turret.DesiredAimPitchWorldDeg, b.Turret.DesiredAimPitchWorldDeg, t);

            TrackedWheelTelemetry12 wheels = default;
            wheels.GroundedMask = b.Vehicle.Wheels.GroundedMask;
            for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
            {
                wheels.SetCompression(i, Mathf.Lerp(a.Vehicle.Wheels.GetCompression(i), b.Vehicle.Wheels.GetCompression(i), t));
            }

            var vs = new TrackedVehicleStateSnapshot(
                b.Tick,
                b.LastProcessedSequence,
                Vector3.Lerp(a.Position, b.Position, t),
                yaw,
                pitch,
                roll,
                Vector3.Lerp(a.Vehicle.WorldVelocity, b.Vehicle.WorldVelocity, t),
                Mathf.Lerp(a.Vehicle.ForwardSpeedMps, b.Vehicle.ForwardSpeedMps, t),
                Mathf.Lerp(a.Vehicle.LateralSpeedMps, b.Vehicle.LateralSpeedMps, t),
                Mathf.Lerp(a.Vehicle.YawRateDegPerSec, b.Vehicle.YawRateDegPerSec, t),
                Mathf.Lerp(a.Vehicle.LeftTrackSpeedMps, b.Vehicle.LeftTrackSpeedMps, t),
                Mathf.Lerp(a.Vehicle.RightTrackSpeedMps, b.Vehicle.RightTrackSpeedMps, t),
                Mathf.Lerp(a.Vehicle.EngineLoad, b.Vehicle.EngineLoad, t),
                Mathf.Lerp(a.Vehicle.GroundInclinationDegrees, b.Vehicle.GroundInclinationDegrees, t),
                b.Vehicle.DominantSurface,
                b.Vehicle.DriveMode,
                b.Vehicle.GroundedWheelCount,
                b.Vehicle.IsAirborne,
                b.Vehicle.RecoveredThisTick,
                b.Vehicle.BlockedThisTick,
                b.Vehicle.TotalNormalForceN,
                b.Vehicle.MechanicalPowerWatts,
                in wheels,
                isValid: true);

            var ts = new TurretAimState(
                turretYaw,
                barrelPitch,
                desiredYaw,
                desiredPitch,
                Mathf.Lerp(a.Turret.AngularErrorDeg, b.Turret.AngularErrorDeg, t),
                b.Turret.IsAligned,
                b.Turret.AtElevationLimit,
                b.Turret.AtSelfClearanceLimit,
                isValid: true);

            return new TrackedVehicleAimStateSnapshot(in vs, in ts);
        }
    }
}
