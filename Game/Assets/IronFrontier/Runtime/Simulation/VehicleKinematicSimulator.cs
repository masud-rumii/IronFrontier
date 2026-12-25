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
        // Strictly-decreasing overlap tolerance (0.01 mm) for escaping near-tangency skin grazes
        // without rejecting valid rotations/moves away from another vehicle's corner.
        private const float SeparationProgressEpsilon = 0.00001f;
        // Float-rounding tolerance (0.001 mm) permitting strictly parallel translation along a grazed
        // skin boundary (phys == 0) without allowing any inward approach or physical penetration.
        private const float NonWorseningEpsilon = 0.000001f;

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
            return new Vector3(
                Mathf.Max(0.2f, _config.footprintHalfWidth - _config.collisionSkin),
                _config.collisionBoxHalfHeight,
                Mathf.Max(0.2f, _config.footprintHalfLength - _config.collisionSkin));
        }

        public void GetRotatedHalfExtentsXZ(float yawDegrees, out float halfX, out float halfZ)
        {
            float rad = yawDegrees * Mathf.Deg2Rad;
            float absCos = Mathf.Abs(Mathf.Cos(rad));
            float absSin = Mathf.Abs(Mathf.Sin(rad));
            halfX = _config.footprintHalfWidth * absCos + _config.footprintHalfLength * absSin;
            halfZ = _config.footprintHalfWidth * absSin + _config.footprintHalfLength * absCos;
        }

        public bool IsFootprintInsideArena(Vector3 position, float yawDegrees)
        {
            GetRotatedHalfExtentsXZ(yawDegrees, out float halfX, out float halfZ);
            float padX = Mathf.Max(2.0f, halfX + 0.1f);
            float padZ = Mathf.Max(2.0f, halfZ + 0.1f);
            return position.x >= _config.arenaMin.x + padX &&
                   position.x <= _config.arenaMax.x - padX &&
                   position.z >= _config.arenaMin.y + padZ &&
                   position.z <= _config.arenaMax.y - padZ;
        }

        public Vector3 ClampToArena(Vector3 position, float yawDegrees)
        {
            GetRotatedHalfExtentsXZ(yawDegrees, out float halfX, out float halfZ);
            float marginX = Mathf.Max(_config.boundaryMargin, halfX + 0.25f);
            float marginZ = Mathf.Max(_config.boundaryMargin, halfZ + 0.25f);
            position.x = Mathf.Clamp(position.x, _config.arenaMin.x + marginX, _config.arenaMax.x - marginX);
            position.z = Mathf.Clamp(position.z, _config.arenaMin.y + marginZ, _config.arenaMax.y - marginZ);
            return position;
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
            float currentOverlap = GetDynamicOverlap(position, currentYaw, selfId, otherVehicles, out _);
            // Only probe sub-half-degree increments when escaping an existing skin graze to avoid micro-creep on flush contacts.
            float[] fractions = currentOverlap > 0f ? EscapeYawFractions : NormalYawFractions;

            for (int i = 0; i < fractions.Length; i++)
            {
                float candidateYaw = Mathf.Repeat(currentYaw + yawDelta * fractions[i], 360f);
                if (!IsBlocked(position, candidateYaw) &&
                    IsFootprintInsideArena(position, candidateYaw) &&
                    IsDynamicPoseTransitionAllowed(position, currentYaw, position, candidateYaw, selfId, otherVehicles, allowParallelSlide: false, out _))
                {
                    return candidateYaw;
                }
            }

            return currentYaw;
        }

        private static readonly float[] NormalYawFractions = { 1.0f, 0.5f };
        private static readonly float[] EscapeYawFractions = { 1.0f, 0.5f, 0.25f, 0.125f, 0.0625f };

        /// <summary>
        /// Evaluates every neighbor individually so escaping or sliding parallel along one vehicle
        /// is never blocked merely because a second neighbor holds a larger constant skin overlap.
        /// Physical penetration (padding = 0) is never permitted to start or worsen.
        /// </summary>
        private bool IsDynamicPoseTransitionAllowed(
            Vector3 startPos,
            float startYaw,
            Vector3 candidatePos,
            float candidateYaw,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles,
            bool allowParallelSlide,
            out Vector3 worstBlockingNormal)
        {
            worstBlockingNormal = Vector3.zero;
            if (otherVehicles == null || otherVehicles.Count == 0)
            {
                return true;
            }

            VehicleFootprint startFp = VehicleFootprint.FromPose(selfId, startPos, startYaw, _config);
            VehicleFootprint candFp = VehicleFootprint.FromPose(selfId, candidatePos, candidateYaw, _config);
            bool blocked = false;
            float worstPenalty = 0f;

            for (int i = 0; i < otherVehicles.Count; i++)
            {
                VehicleFootprint other = otherVehicles[i];
                if (other.Id == selfId)
                {
                    continue;
                }

                bool hasStartPhys = VehicleFootprintCollision.TryComputeOverlap(startFp, other, 0f, out float startPhys, out _);
                bool hasCandPhys = VehicleFootprintCollision.TryComputeOverlap(candFp, other, 0f, out float candPhys, out Vector3 physNormal);
                if (hasCandPhys && candPhys > 0f)
                {
                    if (!(hasStartPhys && startPhys > 0f && candPhys < startPhys - SeparationProgressEpsilon))
                    {
                        blocked = true;
                        float penalty = candPhys + _config.collisionSkin;
                        if (penalty > worstPenalty)
                        {
                            worstPenalty = penalty;
                            worstBlockingNormal = physNormal;
                        }

                        continue;
                    }
                }

                bool hasCandSkin = VehicleFootprintCollision.TryComputeOverlap(candFp, other, _config.collisionSkin, out float candSkin, out Vector3 skinNormal);
                if (!hasCandSkin || candSkin <= 0f)
                {
                    continue;
                }

                bool hasStartSkin = VehicleFootprintCollision.TryComputeOverlap(startFp, other, _config.collisionSkin, out float startSkin, out _);
                if (!hasStartSkin || startSkin <= 0f)
                {
                    blocked = true;
                    if (candSkin > worstPenalty)
                    {
                        worstPenalty = candSkin;
                        worstBlockingNormal = skinNormal;
                    }

                    continue;
                }

                if (candSkin < startSkin - SeparationProgressEpsilon)
                {
                    continue;
                }

                if (allowParallelSlide && candSkin <= startSkin + NonWorseningEpsilon)
                {
                    continue;
                }

                blocked = true;
                if (candSkin > worstPenalty)
                {
                    worstPenalty = candSkin;
                    worstBlockingNormal = skinNormal;
                }
            }

            return !blocked;
        }

        private float GetDynamicOverlap(
            Vector3 position,
            float yawDegrees,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles,
            out Vector3 separationNormal)
        {
            if (otherVehicles == null || otherVehicles.Count == 0)
            {
                separationNormal = Vector3.zero;
                return 0f;
            }

            VehicleFootprint fp = VehicleFootprint.FromPose(selfId, position, yawDegrees, _config);
            return VehicleFootprintCollision.GetMaxOverlapDepth(fp, otherVehicles, selfId, _config.collisionSkin, out separationNormal);
        }

        private bool IsBlocked(Vector3 position, float yawDegrees)
        {
            return _probe != null &&
                   _probe.IsFootprintBlocked(position, yawDegrees, GetCollisionHalfExtents(), _config.collisionHeight);
        }

        private Vector3 MoveWithObstacleSweep(
            Vector3 startPos,
            float yawDegrees,
            Vector3 desiredDisplacement,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles)
        {
            Vector3 staticResult = MoveWithStaticObstacleSweep(startPos, yawDegrees, desiredDisplacement);
            if (otherVehicles == null || otherVehicles.Count == 0)
            {
                return staticResult;
            }

            Vector3 staticDelta = staticResult - startPos;
            return ResolveDynamicVehicleMove(startPos, yawDegrees, staticDelta, selfId, otherVehicles);
        }

        private Vector3 MoveWithStaticObstacleSweep(Vector3 startPos, float yawDegrees, Vector3 desiredDisplacement)
        {
            if (_probe == null)
            {
                return startPos + desiredDisplacement;
            }

            Vector3 currentPos = startPos;
            Vector3 remaining = desiredDisplacement;
            Quaternion orientation = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 halfExtents = GetCollisionHalfExtents();
            float minNormalY = _config.WalkableNormalMinY;

            for (int pass = 0; pass < 2; pass++)
            {
                float dist = remaining.magnitude;
                if (dist <= 0.000001f)
                {
                    break;
                }

                Vector3 dir = remaining / dist;

                if (IsLeadingSlopeNonTraversable(currentPos, yawDegrees, dir, dist, minNormalY, out Vector3 slopeNormal))
                {
                    slopeNormal.y = 0f;
                    if (slopeNormal.sqrMagnitude > 0.0001f)
                    {
                        slopeNormal.Normalize();
                        float intoSlope = Vector3.Dot(remaining, slopeNormal);
                        if (intoSlope < 0f)
                        {
                            remaining -= slopeNormal * intoSlope;
                            continue;
                        }
                    }

                    break;
                }

                Vector3 sweepOrigin = currentPos + Vector3.up * _config.collisionHeight;
                float sweepDist = dist + _config.collisionSkin;

                if (!_probe.SweepBox(sweepOrigin, halfExtents, dir, orientation, sweepDist, minNormalY, out float hitDist, out Vector3 blockingNormal))
                {
                    currentPos += remaining;
                    break;
                }

                if (hitDist <= 0.0001f)
                {
                    blockingNormal.y = 0f;
                    if (blockingNormal.sqrMagnitude > 0.0001f)
                    {
                        blockingNormal.Normalize();
                        float intoWall = Vector3.Dot(remaining, blockingNormal);
                        if (intoWall < 0f)
                        {
                            remaining -= blockingNormal * intoWall;
                            continue;
                        }
                    }

                    break;
                }

                float safeAdvance = Mathf.Max(0f, hitDist - _config.collisionSkin);
                currentPos += dir * safeAdvance;

                float leftoverDist = Mathf.Max(0f, dist - safeAdvance);
                blockingNormal.y = 0f;
                if (blockingNormal.sqrMagnitude <= 0.0001f || leftoverDist <= 0.0001f)
                {
                    break;
                }

                blockingNormal.Normalize();
                remaining = Vector3.ProjectOnPlane(dir * leftoverDist, blockingNormal);
                remaining.y = 0f;
            }

            return currentPos;
        }

        private Vector3 ResolveDynamicVehicleMove(
            Vector3 startPos,
            float yawDegrees,
            Vector3 desiredDelta,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles)
        {
            float totalDist = desiredDelta.magnitude;
            if (totalDist <= 0.000001f)
            {
                return startPos;
            }

            const float maxSubStep = 0.12f;
            int subSteps = Mathf.Clamp(Mathf.CeilToInt(totalDist / maxSubStep), 1, 16);
            Vector3 stepDelta = desiredDelta / subSteps;
            Vector3 currentPos = startPos;

            for (int i = 0; i < subSteps; i++)
            {
                Vector3 candidatePos = currentPos + stepDelta;
                if (IsDynamicPoseTransitionAllowed(currentPos, yawDegrees, candidatePos, yawDegrees, selfId, otherVehicles, allowParallelSlide: true, out Vector3 sepNormal))
                {
                    currentPos = candidatePos;
                    continue;
                }

                // Binary-search flush along the valid partial portion (even if already grazing one neighbor while approaching another).
                float lo = 0f;
                float hi = 1f;
                for (int b = 0; b < 6; b++)
                {
                    float mid = (lo + hi) * 0.5f;
                    Vector3 probePos = currentPos + stepDelta * mid;
                    if (IsDynamicPoseTransitionAllowed(currentPos, yawDegrees, probePos, yawDegrees, selfId, otherVehicles, allowParallelSlide: true, out _))
                    {
                        lo = mid;
                    }
                    else
                    {
                        hi = mid;
                    }
                }

                if (lo > 0f)
                {
                    currentPos += stepDelta * lo;
                }

                // Attempt gentle tangential slide along the contact face if clear of both dynamic and static obstacles.
                Vector3 remaining = stepDelta * (subSteps - i - lo);
                sepNormal.y = 0f;
                if (sepNormal.sqrMagnitude > 0.0001f)
                {
                    sepNormal.Normalize();
                    Vector3 slideDelta = Vector3.ProjectOnPlane(remaining, sepNormal);
                    slideDelta.y = 0f;
                    if (slideDelta.sqrMagnitude > 0.000001f)
                    {
                        Vector3 staticSlide = MoveWithStaticObstacleSweep(currentPos, yawDegrees, slideDelta);
                        if (IsDynamicPoseTransitionAllowed(currentPos, yawDegrees, staticSlide, yawDegrees, selfId, otherVehicles, allowParallelSlide: true, out _))
                        {
                            currentPos = staticSlide;
                        }
                        else
                        {
                            Vector3 actualSlideDelta = staticSlide - currentPos;
                            float slo = 0f;
                            float shi = 1f;
                            for (int b = 0; b < 6; b++)
                            {
                                float mid = (slo + shi) * 0.5f;
                                Vector3 slideProbe = currentPos + actualSlideDelta * mid;
                                if (IsDynamicPoseTransitionAllowed(currentPos, yawDegrees, slideProbe, yawDegrees, selfId, otherVehicles, allowParallelSlide: true, out _))
                                {
                                    slo = mid;
                                }
                                else
                                {
                                    shi = mid;
                                }
                            }

                            if (slo > 0f)
                            {
                                currentPos = MoveWithStaticObstacleSweep(currentPos, yawDegrees, actualSlideDelta * slo);
                            }
                        }
                    }
                }

                break;
            }

            return currentPos;
        }

        private bool IsLeadingSlopeNonTraversable(
            Vector3 currentPos,
            float yawDegrees,
            Vector3 dir,
            float stepDist,
            float minNormalY,
            out Vector3 steepNormal)
        {
            steepNormal = Vector3.up;
            Quaternion yawRot = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 right = yawRot * Vector3.right;
            Vector3 forward = yawRot * Vector3.forward;
            float sign = Vector3.Dot(dir, forward) >= 0f ? 1f : -1f;
            Vector3 leadingCenter = currentPos + dir * stepDist + forward * (sign * _config.footprintHalfLength);
            float lateral = _config.footprintHalfWidth * 0.85f;

            return _probe.ProbeSteepPoint(leadingCenter, currentPos.y, minNormalY, out steepNormal) ||
                   _probe.ProbeSteepPoint(leadingCenter + right * lateral, currentPos.y, minNormalY, out steepNormal) ||
                   _probe.ProbeSteepPoint(leadingCenter - right * lateral, currentPos.y, minNormalY, out steepNormal);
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
