using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Networking
{
    /// <summary>
    /// Fixed-size, zero-allocation snapshot interpolation buffer for remote/replicated vehicle presentation.
    /// Rejects stale or out-of-order ticks, handles late initial snapshots safely, and resets cleanly
    /// on spawn, despawn, and reconnect. Presentation only — never owns simulation authority.
    /// </summary>
    public sealed class SnapshotInterpolator
    {
        private struct Entry
        {
            public double ReceiveTime;
            public VehicleStateSnapshot State;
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

        public bool Push(in VehicleStateSnapshot snapshot, double receiveTimeSeconds)
        {
            if (!snapshot.IsValid)
            {
                return false;
            }

            if (_hasSample && !VehicleCommand.IsSequenceNewer(snapshot.Tick, _latestTick))
            {
                return false;
            }

            _entries[_writeIndex] = new Entry
            {
                ReceiveTime = receiveTimeSeconds,
                State = snapshot
            };

            _writeIndex = (_writeIndex + 1) % _entries.Length;
            if (_count < _entries.Length)
            {
                _count++;
            }

            _latestTick = snapshot.Tick;
            _hasSample = true;
            return true;
        }

        public bool Evaluate(double renderTimeSeconds, out Vector3 position, out float yawDegrees, out Quaternion visualLocalTilt)
        {
            if (!_hasSample || _count == 0)
            {
                position = Vector3.zero;
                yawDegrees = 0f;
                visualLocalTilt = Quaternion.identity;
                return false;
            }

            int oldestIdx = (_writeIndex - _count + _entries.Length) % _entries.Length;
            int newestIdx = (_writeIndex - 1 + _entries.Length) % _entries.Length;

            if (_count == 1 || renderTimeSeconds <= _entries[oldestIdx].ReceiveTime)
            {
                Entry e = _entries[oldestIdx];
                position = e.State.Position;
                yawDegrees = e.State.YawDegrees;
                visualLocalTilt = e.State.VisualLocalTilt;
                return true;
            }

            if (renderTimeSeconds >= _entries[newestIdx].ReceiveTime)
            {
                Entry e = _entries[newestIdx];
                position = e.State.Position;
                yawDegrees = e.State.YawDegrees;
                visualLocalTilt = e.State.VisualLocalTilt;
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
                    position = Vector3.Lerp(a.State.Position, b.State.Position, t);
                    yawDegrees = Mathf.LerpAngle(a.State.YawDegrees, b.State.YawDegrees, t);
                    visualLocalTilt = Quaternion.Slerp(a.State.VisualLocalTilt, b.State.VisualLocalTilt, t);
                    return true;
                }
            }

            Entry fallback = _entries[newestIdx];
            position = fallback.State.Position;
            yawDegrees = fallback.State.YawDegrees;
            visualLocalTilt = fallback.State.VisualLocalTilt;
            return true;
        }
    }
}
