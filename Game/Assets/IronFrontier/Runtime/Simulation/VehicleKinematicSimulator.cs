using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Shared temporary kinematic vehicle simulator used identically by offline local play
    /// (EnvironmentTest) and authoritative host/server play (NetworkTest).
    /// Advances exactly one explicit step per call; time accumulation lives in the authority layer.
    /// NOT final tank physics (no Rigidbody, suspension, differential tracks, or combat).
    /// </summary>
    public sealed class VehicleKinematicSimulator
    {
        private readonly VehicleSimulationConfig _config;
        private readonly IVehicleEnvironmentProbe _probe;

        private uint _tick;
        private uint _lastProcessedSequence;
        private Vector3 _position;
        private float _yawDegrees;
        private Quaternion _visualLocalTilt = Quaternion.identity;
        private float _heightVelocity;
        private float _lastValidGroundY;
        private bool _hasValidGround;
        private bool _warnedGroundFailure;

        public VehicleSimulationConfig Config => _config;
        public bool IsGrounded => _hasValidGround;
        public bool WarnedGroundFailure => _warnedGroundFailure;
        public uint Tick => _tick;
        public Vector3 Position => _position;
        public float YawDegrees => _yawDegrees;
        public Quaternion VisualLocalTilt => _visualLocalTilt;
        public uint LastProcessedSequence => _lastProcessedSequence;

        public VehicleStateSnapshot CurrentState => new VehicleStateSnapshot(
            _tick,
            _position,
            _yawDegrees,
            _visualLocalTilt,
            _hasValidGround,
            _lastProcessedSequence,
            isValid: true);

        public VehicleKinematicSimulator(VehicleSimulationConfig config, IVehicleEnvironmentProbe probe)
        {
            _config = (config ?? new VehicleSimulationConfig()).Clone();
            _probe = probe;
            _lastValidGroundY = _config.fallbackGroundY;
        }

        public void ResetState(Vector3 position, float yawDegrees, bool snapToGround = true)
        {
            _tick = 0;
            _lastProcessedSequence = 0;
            _position = position;
            _yawDegrees = Mathf.Repeat(yawDegrees, 360f);
            _visualLocalTilt = Quaternion.identity;
            _heightVelocity = 0f;
            _hasValidGround = false;
            _lastValidGroundY = _config.fallbackGroundY;
            _warnedGroundFailure = false;

            if (snapToGround)
            {
                SnapToGroundImmediate();
            }
        }

        public void SetPoseDirect(Vector3 position, float yawDegrees)
        {
            _position = position;
            _yawDegrees = Mathf.Repeat(yawDegrees, 360f);
        }

        public void SnapToGroundImmediate()
        {
            _position = ClampToArena(_position, _yawDegrees);
            if (TrySampleGround(_position, _yawDegrees, allowFallbackCast: false, out float groundY, out Vector3 normal) ||
                TrySampleGround(_position, _yawDegrees, allowFallbackCast: true, out groundY, out normal))
            {
                _position.y = groundY;
                _lastValidGroundY = groundY;
                _hasValidGround = true;
                _heightVelocity = 0f;
                _warnedGroundFailure = false;
                ApplyVisualTilt(normal, immediate: true, deltaTime: 0f);
            }
            else
            {
                _position.y = _hasValidGround ? _lastValidGroundY : _config.fallbackGroundY;
                LogGroundFailureOnce();
            }
        }

        /// <summary>
        /// Advances exactly one fixed simulation step with a validated command.
        /// Never reads Time.deltaTime or accumulates time internally.
        /// </summary>
        public VehicleStateSnapshot Step(in VehicleCommand rawCommand, float fixedDeltaTime)
        {
            return Step(rawCommand, fixedDeltaTime, selfId: 0, otherVehicles: null);
        }

        /// <summary>
        /// Advances exactly one fixed simulation step while resolving dynamic vehicle-to-vehicle
        /// collisions against authoritative footprints in the shared simulation layer.
        /// </summary>
        public VehicleStateSnapshot Step(
            in VehicleCommand rawCommand,
            float fixedDeltaTime,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles)
        {
            if (fixedDeltaTime <= 0f)
            {
                return CurrentState;
            }

            VehicleCommand command = rawCommand.Clamped();
            _tick++;
            _lastProcessedSequence = command.Sequence;

            float steer = command.Steer;
            float throttle = command.Throttle;

            if (Mathf.Abs(steer) > 0.0001f && _config.rotationSpeedDegreesPerSecond > 0.0001f)
            {
                float yawDelta = steer * _config.rotationSpeedDegreesPerSecond * fixedDeltaTime;
                _yawDegrees = ResolveAllowedYaw(_position, _yawDegrees, yawDelta, selfId, otherVehicles);
            }

            if (Mathf.Abs(throttle) > 0.0001f)
            {
                float speed = throttle >= 0f ? _config.moveSpeed : _config.reverseSpeed;
                Vector3 headingForward = Quaternion.Euler(0f, _yawDegrees, 0f) * Vector3.forward;
                Vector3 desiredDelta = headingForward * (throttle * speed * fixedDeltaTime);
                _position = MoveWithObstacleSweep(_position, _yawDegrees, desiredDelta, selfId, otherVehicles);
            }

            _position = ClampToArena(_position, _yawDegrees);

            if (TrySampleGround(_position, _yawDegrees, allowFallbackCast: false, out float groundY, out Vector3 groundNormal) ||
                TrySampleGround(_position, _yawDegrees, allowFallbackCast: true, out groundY, out groundNormal))
            {
                _warnedGroundFailure = false;
                _lastValidGroundY = groundY;
                _hasValidGround = true;

                if (_config.heightSmoothTime <= 0.0001f)
                {
                    _position.y = groundY;
                    _heightVelocity = 0f;
                }
                else
                {
                    float smoothedY = Mathf.SmoothDamp(
                        _position.y,
                        groundY,
                        ref _heightVelocity,
                        _config.heightSmoothTime,
                        Mathf.Infinity,
                        fixedDeltaTime);
                    if (smoothedY < groundY - _config.maxGroundPenetrationBeforeClamp)
                    {
                        smoothedY = groundY - _config.maxGroundPenetrationBeforeClamp;
                        if (_heightVelocity < 0f)
                        {
                            _heightVelocity = 0f;
                        }
                    }

                    _position.y = smoothedY;
                }

                ApplyVisualTilt(groundNormal, immediate: false, deltaTime: fixedDeltaTime);
            }
            else
            {
                LogGroundFailureOnce();
                _position.y = _hasValidGround ? _lastValidGroundY : _config.fallbackGroundY;
                _heightVelocity = 0f;
            }

            return CurrentState;
        }

        public bool TrySampleGround(
            Vector3 position,
            float yawDegrees,
            bool allowFallbackCast,
            out float groundY,
            out Vector3 groundNormal)
        {
            if (_probe == null)
            {
                groundY = _config.fallbackGroundY;
                groundNormal = Vector3.up;
                return false;
            }

            float minNormalY = _config.WalkableNormalMinY;
            if (!_probe.TrySampleSinglePoint(position, allowFallbackCast, minNormalY, out float centerY, out Vector3 centerNormal))
            {
                groundY = _config.fallbackGroundY;
                groundNormal = Vector3.up;
                return false;
            }

            int validCount = 1;
            float sumY = centerY;
            Vector3 sumNormal = centerNormal;

            Quaternion yawRot = Quaternion.Euler(0f, yawDegrees, 0f);
            float hw = _config.footprintHalfWidth;
            float hl = _config.footprintHalfLength;
            const float maxCornerDelta = 2.6f;

            AccumulateCorner(position + yawRot * new Vector3(-hw, 0f, hl), allowFallbackCast, minNormalY, centerY, maxCornerDelta, ref sumY, ref sumNormal, ref validCount);
            AccumulateCorner(position + yawRot * new Vector3(hw, 0f, hl), allowFallbackCast, minNormalY, centerY, maxCornerDelta, ref sumY, ref sumNormal, ref validCount);
            AccumulateCorner(position + yawRot * new Vector3(-hw, 0f, -hl), allowFallbackCast, minNormalY, centerY, maxCornerDelta, ref sumY, ref sumNormal, ref validCount);
            AccumulateCorner(position + yawRot * new Vector3(hw, 0f, -hl), allowFallbackCast, minNormalY, centerY, maxCornerDelta, ref sumY, ref sumNormal, ref validCount);

            float avgY = sumY / validCount;
            groundY = Mathf.Max(avgY, centerY - 0.04f);
            groundNormal = sumNormal.sqrMagnitude > 0.0001f ? sumNormal.normalized : Vector3.up;
            return true;
        }

        public Vector3 GetCollisionHalfExtents()
        {
            return VehicleCollisionSolver.GetCollisionHalfExtents(_config);
        }

        public void GetRotatedHalfExtentsXZ(float yawDegrees, out float halfX, out float halfZ)
        {
            VehicleCollisionSolver.GetRotatedHalfExtentsXZ(_config, yawDegrees, out halfX, out halfZ);
        }

        public bool IsFootprintInsideArena(Vector3 position, float yawDegrees)
        {
            return VehicleCollisionSolver.IsFootprintInsideArena(_config, position, yawDegrees);
        }

        public Vector3 ClampToArena(Vector3 position, float yawDegrees)
        {
            return VehicleCollisionSolver.ClampToArena(_config, position, yawDegrees);
        }

        private void AccumulateCorner(
            Vector3 worldPoint,
            bool allowFallbackCast,
            float minNormalY,
            float centerY,
            float maxCornerDelta,
            ref float sumY,
            ref Vector3 sumNormal,
            ref int validCount)
        {
            if (!_probe.TrySampleSinglePoint(worldPoint, allowFallbackCast, minNormalY, out float cornerY, out Vector3 cornerNormal))
            {
                return;
            }

            if (Mathf.Abs(cornerY - centerY) > maxCornerDelta)
            {
                return;
            }

            sumY += cornerY;
            sumNormal += cornerNormal;
            validCount++;
        }

        private float ResolveAllowedYaw(
            Vector3 position,
            float currentYaw,
            float yawDelta,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles)
        {
            int unusedQueries = 0;
            return VehicleCollisionSolver.ResolveAllowedYaw(
                _config, _probe, position, currentYaw, yawDelta, selfId, otherVehicles, out _, ref unusedQueries);
        }

        private Vector3 MoveWithObstacleSweep(
            Vector3 startPos,
            float yawDegrees,
            Vector3 desiredDisplacement,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles)
        {
            int unusedQueries = 0;
            return VehicleCollisionSolver.MoveWithObstacleSweep(
                _config, _probe, startPos, yawDegrees, desiredDisplacement, selfId, otherVehicles, ref unusedQueries).Position;
        }

        private void ApplyVisualTilt(Vector3 groundNormal, bool immediate, float deltaTime)
        {
            if (!_config.enableVisualTilt)
            {
                return;
            }

            Vector3 clampedNormal = groundNormal.sqrMagnitude > 0.001f ? groundNormal.normalized : Vector3.up;
            Quaternion rawWorldTilt = Quaternion.FromToRotation(Vector3.up, clampedNormal);
            rawWorldTilt.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f)
            {
                angle -= 360f;
            }

            float clampedAngle = Mathf.Clamp(angle, -_config.maxVisualTiltDegrees, _config.maxVisualTiltDegrees);
            Quaternion clampedWorldTilt = Mathf.Abs(clampedAngle) > 0.01f && axis.sqrMagnitude > 0.0001f
                ? Quaternion.AngleAxis(clampedAngle, axis)
                : Quaternion.identity;

            Quaternion yawRot = Quaternion.Euler(0f, _yawDegrees, 0f);
            Quaternion targetLocalRot = Quaternion.Inverse(yawRot) * clampedWorldTilt * yawRot;

            if (immediate)
            {
                _visualLocalTilt = targetLocalRot;
            }
            else
            {
                float t = 1f - Mathf.Exp(-_config.tiltSmoothSpeed * deltaTime);
                _visualLocalTilt = Quaternion.Slerp(_visualLocalTilt, targetLocalRot, t);
            }
        }

        private void LogGroundFailureOnce()
        {
            if (_warnedGroundFailure)
            {
                return;
            }

            _warnedGroundFailure = true;
            Debug.LogWarning(
                $"[IronFrontier.Simulation] Terrain ground query failed at {_position}; holding fallback height.");
        }
    }
}
