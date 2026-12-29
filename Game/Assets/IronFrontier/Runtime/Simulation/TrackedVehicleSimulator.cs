using System;
using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Approach A custom fixed-step (60 Hz) tracked military vehicle simulation (IF-006 / v0.10).
    ///
    /// Coordinate & sign conventions (Unity left-handed: +X Right, +Y Up, +Z Forward):
    ///   - Positive yaw (+Y): turning right (+Z toward +X).
    ///   - Positive pitch (+X): nose tilting DOWN (+Z toward -Y); front wheel upward force produces
    ///     negative pitch torque (-localZ * F_s) lifting the nose UP. Acceleration squats nose UP (-X);
    ///     braking dives nose DOWN (+X).
    ///   - Positive roll (+Z): right side rising UP (+X toward +Y); right wheel upward force produces
    ///     positive roll torque (+localX * F_s).
    ///   - Suspension compression x in [0, travel] increases while compressing.
    ///     Supporting spring-damper force: F_s = max(0, k * x + c * compressionRate), clamped to
    ///     [0, maxWheelForceMultiplier * staticWheelLoad]. First contact tick initializes prevCompression = x
    ///     so compressionRate = 0 (no artificial landing spike).
    ///
    /// Integration: semi-implicit (symplectic) Euler at fixedDt (60 Hz default).
    /// Zero heap allocations per Step(). Reuses VehicleCollisionSolver directly without duplication.
    /// No cross-platform physics determinism claimed.
    /// </summary>
    public sealed class TrackedVehicleSimulator
    {
        private const float RayStartAboveMountM = 0.35f;
        private const float SpeedStopEpsilon = 0.01f;
        private const float BrakeBeforeReverseThresholdMps = 0.25f;
        private const float ParkHoldSpeedThresholdMps = 0.25f;
        private const float ParkHoldYawRateRadThreshold = 0.06f;

        private readonly TrackedVehicleProfile _profile;
        private readonly VehicleSimulationConfig _footprintConfig;
        private readonly ITrackedEnvironmentProbe _probe;

        // Preallocated per-wheel arrays (12 slots, zero per-tick allocations).
        private readonly Vector3[] _wheelLocalMounts = new Vector3[TrackedVehicleProfile.TotalWheelCount];
        private readonly float[] _wheelCompression = new float[TrackedVehicleProfile.TotalWheelCount];
        private readonly float[] _prevWheelCompression = new float[TrackedVehicleProfile.TotalWheelCount];
        private readonly float[] _wheelNormalForce = new float[TrackedVehicleProfile.TotalWheelCount];
        private readonly Vector3[] _wheelNormal = new Vector3[TrackedVehicleProfile.TotalWheelCount];
        private readonly SurfaceType[] _wheelSurface = new SurfaceType[TrackedVehicleProfile.TotalWheelCount];
        private readonly bool[] _wheelGrounded = new bool[TrackedVehicleProfile.TotalWheelCount];
        private readonly bool[] _prevWheelGrounded = new bool[TrackedVehicleProfile.TotalWheelCount];
        private readonly float[] _wheelHitY = new float[TrackedVehicleProfile.TotalWheelCount];

        // Authoritative dynamic state.
        private uint _tick;
        private uint _lastProcessedSequence;
        private Vector3 _position;
        private float _yawDegrees;
        private float _pitchDegrees;
        private float _rollDegrees;
        private float _forwardSpeedMps;
        private float _lateralSpeedMps;
        private float _verticalVelocityMps;
        private float _yawRateRad;
        private float _pitchRateRad;
        private float _rollRateRad;
        private float _smoothedThrottle;
        private float _leftTrackSpeedMps;
        private float _rightTrackSpeedMps;
        private float _engineLoad;
        private float _groundInclinationDegrees;
        private float _totalNormalForceN;
        private float _mechanicalPowerWatts;
        private SurfaceType _dominantSurface = SurfaceType.Default;
        private TrackedDriveMode _driveMode = TrackedDriveMode.Coast;
        private int _groundedWheelCount;
        private bool _isAirborne;
        private bool _recoveredThisTick;
        private bool _blockedThisTick;
        private float _missingGroundTimer;
        private Vector3 _lastSafePosition;
        private float _lastSafeYawDegrees;
        private bool _hasSafePose;
        private bool _warnedRecovery;
        private float _lastLongitudinalForceN;
        private float _lastLateralAccelMps2;

        // Diagnostics for benchmarks and traction regression tests.
        private int _lastStepGroundProbes;
        private int _lastStepCollisionQueries;
        private float _lastMechanicalEnergyJ;
        private float _lastLeftEllipseUtilization;
        private float _lastRightEllipseUtilization;

        public TrackedVehicleProfile Profile => _profile;
        public VehicleSimulationConfig FootprintConfig => _footprintConfig;
        public ITrackedEnvironmentProbe EnvironmentProbe => _probe;
        /// <summary>
        /// When true, dynamic vehicle-to-vehicle contacts preserve approach velocity through Step()
        /// so VehicleContactResolver can exchange momentum post-step before velocity damping.
        /// Defaults to false so legacy non-contact-resolver callers remain unchanged.
        /// </summary>
        public bool DeferDynamicVelocityStop { get; set; }
        public bool HasPendingDynamicContactImpulse { get; private set; }
        public uint Tick => _tick;
        public Vector3 Position => _position;
        public float YawDegrees => _yawDegrees;
        public float PitchDegrees => _pitchDegrees;
        public float RollDegrees => _rollDegrees;
        public float ForwardSpeedMps => _forwardSpeedMps;
        public float LateralSpeedMps => _lateralSpeedMps;
        public float VerticalVelocityMps => _verticalVelocityMps;
        public float YawRateDegPerSec => _yawRateRad * Mathf.Rad2Deg;
        public float LeftTrackSpeedMps => _leftTrackSpeedMps;
        public float RightTrackSpeedMps => _rightTrackSpeedMps;
        public int GroundedWheelCount => _groundedWheelCount;
        public bool IsAirborne => _isAirborne;
        public int LastStepGroundProbes => _lastStepGroundProbes;
        public int LastStepCollisionQueries => _lastStepCollisionQueries;
        public float LastMechanicalEnergyJ => _lastMechanicalEnergyJ;
        public float LastLeftEllipseUtilization => _lastLeftEllipseUtilization;
        public float LastRightEllipseUtilization => _lastRightEllipseUtilization;
        public Vector3 LastSafePosition => _lastSafePosition;
        public bool HasSafePose => _hasSafePose;

        public TrackedVehicleSimulator(TrackedVehicleProfile profile, ITrackedEnvironmentProbe probe)
        {
            _profile = (profile ?? new TrackedVehicleProfile()).Clone();
            _profile.ValidateOrThrow();
            _footprintConfig = _profile.ToFootprintConfig();
            _probe = probe;
            BuildWheelMounts();
        }

        public void ApplySteeringTuning(TrackedVehicleProfile source)
        {
            if (source == null) return;
            source.ValidateOrThrow();
            _profile.highSpeedSteerScale = source.highSpeedSteerScale;
            _profile.movingSteerBrakeFactor = source.movingSteerBrakeFactor;
            _profile.movingSteerOuterBoostFactor = source.movingSteerOuterBoostFactor;
            _profile.movingYawScrubFactor = source.movingYawScrubFactor;
            _profile.movingSteerYawDamping = source.movingSteerYawDamping;
            _profile.maxTurnRateDegPerSec = source.maxTurnRateDegPerSec;
        }

        public Vector3 GetWheelLocalMount(int index)
        {
            return index >= 0 && index < TrackedVehicleProfile.TotalWheelCount
                ? _wheelLocalMounts[index]
                : Vector3.zero;
        }

        public TrackedVehicleStateSnapshot CurrentState
        {
            get
            {
                TrackedWheelTelemetry12 wheels = default;
                for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    wheels.SetCompression(i, _wheelCompression[i]);
                    wheels.SetGrounded(i, _wheelGrounded[i]);
                }

                Quaternion yawRot = Quaternion.Euler(0f, _yawDegrees, 0f);
                Vector3 worldVel = yawRot * new Vector3(_lateralSpeedMps, 0f, _forwardSpeedMps);
                worldVel.y = _verticalVelocityMps;

                return new TrackedVehicleStateSnapshot(
                    _tick,
                    _lastProcessedSequence,
                    _position,
                    _yawDegrees,
                    _pitchDegrees,
                    _rollDegrees,
                    worldVel,
                    _forwardSpeedMps,
                    _lateralSpeedMps,
                    _yawRateRad * Mathf.Rad2Deg,
                    _leftTrackSpeedMps,
                    _rightTrackSpeedMps,
                    _engineLoad,
                    _groundInclinationDegrees,
                    _dominantSurface,
                    _driveMode,
                    _groundedWheelCount,
                    _isAirborne,
                    _recoveredThisTick,
                    _blockedThisTick,
                    _totalNormalForceN,
                    _mechanicalPowerWatts,
                    in wheels,
                    isValid: true);
            }
        }

        public VehicleFootprint GetFootprint(ulong id)
        {
            // Planar footprint centered at ground contact base (position.y - equilibrium hull height)
            // so vertical clearance matches Phase 1 VehicleFootprintCollision conventions.
            float hullEquilibriumOffset = _profile.RestRayLengthM - _profile.staticSagTargetM;
            Vector3 groundBase = new Vector3(_position.x, _position.y - hullEquilibriumOffset, _position.z);
            return VehicleFootprint.FromPose(id, groundBase, _yawDegrees, _footprintConfig);
        }

        public void ResetState(Vector3 groundBasePosition, float yawDegrees, bool snapToStaticSag = true)
        {
            _tick = 0;
            _lastProcessedSequence = 0;
            _yawDegrees = Mathf.Repeat(yawDegrees, 360f);
            _pitchDegrees = 0f;
            _rollDegrees = 0f;
            _forwardSpeedMps = 0f;
            _lateralSpeedMps = 0f;
            _verticalVelocityMps = 0f;
            _yawRateRad = 0f;
            _pitchRateRad = 0f;
            _rollRateRad = 0f;
            _smoothedThrottle = 0f;
            _leftTrackSpeedMps = 0f;
            _rightTrackSpeedMps = 0f;
            _engineLoad = 0f;
            _groundInclinationDegrees = 0f;
            _totalNormalForceN = 0f;
            _mechanicalPowerWatts = 0f;
            _lastLongitudinalForceN = 0f;
            _lastLateralAccelMps2 = 0f;
            _dominantSurface = SurfaceType.Default;
            _driveMode = TrackedDriveMode.Coast;
            _groundedWheelCount = 0;
            _isAirborne = false;
            _recoveredThisTick = false;
            _blockedThisTick = false;
            _missingGroundTimer = 0f;
            _warnedRecovery = false;
            ResetWheelHistory();

            float sag = snapToStaticSag ? _profile.staticSagTargetM : 0f;
            float hullY = groundBasePosition.y + (_profile.RestRayLengthM - sag);

            if (_probe != null &&
                _probe.TrySampleWheelGround(
                    new Vector3(groundBasePosition.x, groundBasePosition.y + 2.0f, groundBasePosition.z),
                    Vector3.down,
                    12f,
                    _profile.WalkableNormalMinY,
                    allowFallbackCast: true,
                    out _,
                    out Vector3 hitPoint,
                    out _,
                    out SurfaceType surface))
            {
                hullY = hitPoint.y + (_profile.RestRayLengthM - sag);
                _dominantSurface = surface;
            }

            _position = VehicleCollisionSolver.ClampToArena(_footprintConfig, new Vector3(groundBasePosition.x, hullY, groundBasePosition.z), _yawDegrees);
            _lastSafePosition = _position;
            _lastSafeYawDegrees = _yawDegrees;
            _hasSafePose = true;

            if (snapToStaticSag && _probe != null)
            {
                // Align initial hull pitch/roll to actual ground plane when spawned on a ramp/slope
                // so front/rear wheels start cleanly in contact instead of clipped into the incline.
                if (_probe.TrySampleWheelGround(
                        new Vector3(groundBasePosition.x, groundBasePosition.y + 3.0f, groundBasePosition.z),
                        Vector3.down,
                        16f,
                        _profile.WalkableNormalMinY,
                        allowFallbackCast: true,
                        out _,
                        out Vector3 centerHit,
                        out Vector3 groundNormal,
                        out SurfaceType initSurface))
                {
                    _dominantSurface = initSurface;
                    Quaternion yawRotInit = Quaternion.Euler(0f, _yawDegrees, 0f);
                    Vector3 localNormal = Quaternion.Inverse(yawRotInit) * groundNormal.normalized;
                    float initPitch = Mathf.Atan2(localNormal.z, localNormal.y) * Mathf.Rad2Deg;
                    float initRoll = -Mathf.Atan2(localNormal.x, localNormal.y) * Mathf.Rad2Deg;
                    _pitchDegrees = Mathf.Clamp(initPitch, -_profile.maxHullTiltDegrees, _profile.maxHullTiltDegrees);
                    _rollDegrees = Mathf.Clamp(initRoll, -_profile.maxHullTiltDegrees, _profile.maxHullTiltDegrees);
                    _position.y = centerHit.y + (_profile.RestRayLengthM - sag);
                    _lastSafePosition = _position;
                }

                SampleAllWheels(allowFallbackCast: true);
                for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    _prevWheelCompression[i] = _wheelCompression[i];
                    _prevWheelGrounded[i] = _wheelGrounded[i];
                }
            }

            UpdateMechanicalEnergy();
        }

        public void SetHullPoseDirectForTest(Vector3 hullCenterPosition, float yawDegrees, float pitchDegrees = 0f, float rollDegrees = 0f)
        {
            _position = hullCenterPosition;
            _yawDegrees = Mathf.Repeat(yawDegrees, 360f);
            _pitchDegrees = pitchDegrees;
            _rollDegrees = rollDegrees;
            ResetWheelHistory();
        }

        public void SetLinearVelocityDirectForTest(float forwardMps, float lateralMps = 0f, float verticalMps = 0f)
        {
            _forwardSpeedMps = forwardMps;
            _lateralSpeedMps = lateralMps;
            _verticalVelocityMps = verticalMps;
        }

        public Vector3 GetWorldHorizontalVelocity()
        {
            Quaternion yawRot = Quaternion.Euler(0f, _yawDegrees, 0f);
            Vector3 w = yawRot * new Vector3(_lateralSpeedMps, 0f, _forwardSpeedMps);
            w.y = 0f;
            return w;
        }

        public void ApplyContactVelocityImpulse(Vector3 worldVelocityDeltaXZ, float yawRateDeltaRad)
        {
            Quaternion invYaw = Quaternion.Inverse(Quaternion.Euler(0f, _yawDegrees, 0f));
            Vector3 localDelta = invYaw * new Vector3(worldVelocityDeltaXZ.x, 0f, worldVelocityDeltaXZ.z);
            _forwardSpeedMps = Mathf.Clamp(_forwardSpeedMps + localDelta.z, -_profile.maxReverseSpeedMps * 1.15f, _profile.maxForwardSpeedMps * 1.15f);
            _lateralSpeedMps = Mathf.Clamp(_lateralSpeedMps + localDelta.x, -6.0f, 6.0f);
            float maxYawRad = _profile.maxTurnRateDegPerSec * Mathf.Deg2Rad;
            _yawRateRad = Mathf.Clamp(_yawRateRad + yawRateDeltaRad, -maxYawRad, maxYawRad);
            float hs = _profile.trackSpacingM * 0.5f;
            _leftTrackSpeedMps = _forwardSpeedMps + _yawRateRad * hs;
            _rightTrackSpeedMps = _forwardSpeedMps - _yawRateRad * hs;
            HasPendingDynamicContactImpulse = true;
            UpdateMechanicalEnergy();
        }

        public void ApplyContactTranslation(float worldDeltaX, float worldDeltaY, float worldDeltaZ, bool hitStaticObstacle)
        {
            _position.x += worldDeltaX;
            _position.y += worldDeltaY;
            _position.z += worldDeltaZ;
            _blockedThisTick = true;
            if (hitStaticObstacle)
            {
                // Avoid marking a wall-pinned pose as clean recovery baseline.
                HasPendingDynamicContactImpulse = true;
            }
        }

        public void RemoveVelocityAlongNormal(Vector3 worldNormal)
        {
            if (worldNormal.sqrMagnitude < 0.0001f) return;
            Vector3 n = new Vector3(worldNormal.x, 0f, worldNormal.z).normalized;
            Vector3 w = GetWorldHorizontalVelocity();
            float into = Vector3.Dot(w, n);
            if (into < 0f)
            {
                w -= n * into;
                Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, _yawDegrees, 0f)) * w;
                _forwardSpeedMps = local.z;
                _lateralSpeedMps = local.x;
            }
        }

        public void ClearPendingDynamicContactFlag()
        {
            HasPendingDynamicContactImpulse = false;
        }

        public TrackedVehicleStateSnapshot Step(in TrackedVehicleCommand rawCommand, float fixedDeltaTime)
        {
            return Step(rawCommand, fixedDeltaTime, selfId: 0, otherVehicles: null);
        }

        public TrackedVehicleStateSnapshot Step(
            in TrackedVehicleCommand rawCommand,
            float fixedDeltaTime,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles)
        {
            _lastStepGroundProbes = 0;
            _lastStepCollisionQueries = 0;
            _recoveredThisTick = false;
            _blockedThisTick = false;

            if (!IsFinite(fixedDeltaTime) || fixedDeltaTime <= 0f)
            {
                return CurrentState;
            }

            TrackedVehicleCommand cmd = rawCommand.Clamped();
            _tick++;
            _lastProcessedSequence = cmd.Sequence;

            // Smooth throttle for believable engine spool while releasing rapidly on lift/reversal.
            bool releasingOrReversing = Mathf.Abs(cmd.Throttle) < 0.01f ||
                                        (cmd.Throttle * _smoothedThrottle < 0f);
            float spoolRate = releasingOrReversing
                ? _profile.throttleResponseRate * 6.0f
                : _profile.throttleResponseRate;
            _smoothedThrottle = Mathf.MoveTowards(_smoothedThrottle, cmd.Throttle, spoolRate * fixedDeltaTime);

            // 1. Sample all 12 road wheels against ground/terrain surfaces.
            SampleAllWheels(allowFallbackCast: false);

            // 2. Evaluate suspension spring-damper forces & torques.
            float sumForceY = 0f;
            float sumPitchTorque = 0f;
            float sumRollTorque = 0f;
            float leftNormalForce = 0f;
            float rightNormalForce = 0f;
            Vector3 weightedNormal = Vector3.zero;
            float minAllowedHullY = float.NegativeInfinity;
            SurfaceType leftSurface = SurfaceType.Default;
            SurfaceType rightSurface = SurfaceType.Default;
            float bestLeftNormal = 0f;
            float bestRightNormal = 0f;
            float maxForcePerWheel = _profile.StaticLoadPerWheelN * _profile.maxWheelForceMultiplier;

            float dt = fixedDeltaTime;
            for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
            {
                if (!_wheelGrounded[i])
                {
                    _wheelNormalForce[i] = 0f;
                    _prevWheelGrounded[i] = false;
                    _prevWheelCompression[i] = 0f;
                    continue;
                }

                float comp = _wheelCompression[i];
                // First contact tick initializes prevCompression = comp so compressionRate = 0 (no landing spike).
                float compRate = _prevWheelGrounded[i]
                    ? (comp - _prevWheelCompression[i]) / dt
                    : 0f;
                compRate = Mathf.Clamp(compRate, -_profile.maxCompressionRateMps, _profile.maxCompressionRateMps);

                // Sign convention: compression increases while compressing => F_s = max(0, k*x + c*dx/dt).
                float springDamperForce = _profile.springStiffnessNPerM * comp + _profile.dampingNsPerM * compRate;
                float supportForce = Mathf.Clamp(springDamperForce, 0f, maxForcePerWheel);
                _wheelNormalForce[i] = supportForce;

                // Vertical component supports hull against gravity (no attractive negative force).
                float normalY = Mathf.Clamp(_wheelNormal[i].y, 0.25f, 1f);
                sumForceY += supportForce * normalY;
                weightedNormal += _wheelNormal[i] * Mathf.Max(1f, supportForce);

                Vector3 mount = _wheelLocalMounts[i];
                // Unity left-handed torque signs:
                //   +X pitch tips nose DOWN => front wheel (+Z) pushing UP creates -X torque (-z * F).
                //   +Z roll lifts right side UP => right wheel (+X) pushing UP creates +Z torque (+x * F).
                sumPitchTorque += -mount.z * supportForce;
                sumRollTorque += mount.x * supportForce;

                // Per-wheel bump-stop floor height relative to this wheel's rotated vertical mount offset
                // so a front wheel higher up a ramp never launches the hull center into the air.
                Quaternion currHullRot = Quaternion.Euler(_pitchDegrees, _yawDegrees, _rollDegrees);
                float wheelMountOffsetY = (currHullRot * mount).y;
                float reqHullY = _wheelHitY[i] + _profile.wheelRadiusM - 0.04f - wheelMountOffsetY;
                if (reqHullY > minAllowedHullY) minAllowedHullY = reqHullY;

                if (i < TrackedVehicleProfile.WheelsPerSideConstant)
                {
                    leftNormalForce += supportForce;
                    if (supportForce >= bestLeftNormal)
                    {
                        bestLeftNormal = supportForce;
                        leftSurface = _wheelSurface[i];
                    }
                }
                else
                {
                    rightNormalForce += supportForce;
                    if (supportForce >= bestRightNormal)
                    {
                        bestRightNormal = supportForce;
                        rightSurface = _wheelSurface[i];
                    }
                }

                _prevWheelCompression[i] = comp;
                _prevWheelGrounded[i] = true;
            }

            _totalNormalForceN = leftNormalForce + rightNormalForce;
            _isAirborne = _groundedWheelCount == 0;

            Vector3 groundNormal = weightedNormal.sqrMagnitude > 0.0001f ? weightedNormal.normalized : Vector3.up;
            if (_groundedWheelCount > 0)
            {
                _dominantSurface = bestLeftNormal >= bestRightNormal ? leftSurface : rightSurface;
                _missingGroundTimer = 0f;
            }
            else
            {
                _dominantSurface = SurfaceType.Default;
                _missingGroundTimer += dt;
            }

            // 3. Derive terrain inclination strictly from actual ground contact normal (never visual pitch alone).
            Quaternion yawRot = Quaternion.Euler(0f, _yawDegrees, 0f);
            Vector3 hullFwdFlat = yawRot * Vector3.forward;
            Vector3 hullRightFlat = yawRot * Vector3.right;
            Vector3 fwdOnSlope = Vector3.ProjectOnPlane(hullFwdFlat, groundNormal);
            Vector3 rightOnSlope = Vector3.ProjectOnPlane(hullRightFlat, groundNormal);
            if (fwdOnSlope.sqrMagnitude > 0.0001f) fwdOnSlope.Normalize();
            else fwdOnSlope = hullFwdFlat;
            if (rightOnSlope.sqrMagnitude > 0.0001f) rightOnSlope.Normalize();
            else rightOnSlope = hullRightFlat;

            float sinGrade = _isAirborne ? 0f : Mathf.Clamp(fwdOnSlope.y, -0.95f, 0.95f);
            float sinCross = _isAirborne ? 0f : Mathf.Clamp(rightOnSlope.y, -0.95f, 0.95f);
            _groundInclinationDegrees = Mathf.Asin(sinGrade) * Mathf.Rad2Deg;

            // 4. Longitudinal & lateral track forces, braking, rolling resistance, steering, and combined grip.
            float mass = _profile.massKg;
            float g = _profile.gravityMps2;
            float gravLongN = -mass * g * sinGrade;
            float gravLatN = -mass * g * sinCross;

            float dragN = -0.5f * _profile.airDensityKgPerM3 * _profile.aeroDragAreaM2 *
                          _forwardSpeedMps * Mathf.Abs(_forwardSpeedMps);

            float netLongGroundForceN = 0f;
            float netLatGroundForceN = 0f;
            float netYawTorqueNm = 0f;
            float maxLongGripCapacityN = 0f;
            _mechanicalPowerWatts = 0f;
            _engineLoad = 0f;

            if (_isAirborne)
            {
                _driveMode = TrackedDriveMode.Airborne;
                _lastLeftEllipseUtilization = 0f;
                _lastRightEllipseUtilization = 0f;
            }
            else
            {
                SurfaceTractionParams leftSurf = _profile.surfaceTraction.GetParams(leftSurface);
                SurfaceTractionParams rightSurf = _profile.surfaceTraction.GetParams(rightSurface);
                maxLongGripCapacityN = leftSurf.longitudinalGrip * leftNormalForce + rightSurf.longitudinalGrip * rightNormalForce;
                float usablePowerW = _profile.UsableWheelPowerWatts;
                float halfSpacing = _profile.trackSpacingM * 0.5f;

                float vL = _forwardSpeedMps + _yawRateRad * halfSpacing;
                float vR = _forwardSpeedMps - _yawRateRad * halfSpacing;

                float vKnee = usablePowerW / _profile.lowGearForceCapN;
                float capTrackL = 0.5f * Mathf.Min(_profile.lowGearForceCapN, usablePowerW / Mathf.Max(Mathf.Abs(vL), vKnee));
                float capTrackR = 0.5f * Mathf.Min(_profile.lowGearForceCapN, usablePowerW / Mathf.Max(Mathf.Abs(vR), vKnee));

                // Opposing commanded direction vs. actual longitudinal velocity solely governs brake-before-reverse;
                // slope gravity affects braking effectiveness and traction, never whether braking engages.
                bool opposingThrottle =
                    (cmd.Throttle > 0.05f && _forwardSpeedMps < -BrakeBeforeReverseThresholdMps) ||
                    (cmd.Throttle < -0.05f && _forwardSpeedMps > BrakeBeforeReverseThresholdMps);
                bool serviceBraking = cmd.ServiceBrake || opposingThrottle;
                bool neutralInput = Mathf.Abs(cmd.Throttle) < 0.01f && Mathf.Abs(cmd.Steer) < 0.01f && !serviceBraking;

                float reqDriveL = 0f;
                float reqDriveR = 0f;
                float brakeForceReqTotal = 0f;
                bool parkingHoldActive = false;
                float speedNorm = Mathf.Clamp01(Mathf.Abs(_forwardSpeedMps) / _profile.maxForwardSpeedMps);

                if (serviceBraking)
                {
                    _driveMode = TrackedDriveMode.Braking;
                    brakeForceReqTotal = _profile.maxServiceBrakeForceN * (cmd.ServiceBrake ? 1f : Mathf.Abs(cmd.Throttle));
                    _engineLoad = Mathf.Clamp01(brakeForceReqTotal / _profile.maxServiceBrakeForceN);
                }
                else if (neutralInput && Mathf.Abs(_forwardSpeedMps) < ParkHoldSpeedThresholdMps && Mathf.Abs(_yawRateRad) < ParkHoldYawRateRadThreshold)
                {
                    // Traction-limited parking hold (never unlimited grip).
                    parkingHoldActive = true;
                    _driveMode = TrackedDriveMode.ParkingHold;
                    float holdTotalN = -(gravLongN + (mass * _forwardSpeedMps / dt));
                    reqDriveL = holdTotalN * 0.5f;
                    reqDriveR = holdTotalN * 0.5f;
                    _engineLoad = 0.05f;
                }
                else
                {
                    float steerAuthority = Mathf.Lerp(1.0f, _profile.highSpeedSteerScale, speedNorm);

                    if (Mathf.Abs(cmd.Throttle) >= 0.01f)
                    {
                        float eff = cmd.Throttle >= 0f ? 1.0f : _profile.reverseTorqueEfficiency;
                        float baseMag = _smoothedThrottle * eff;
                        float governor = ComputeSpeedGovernor(cmd.Throttle, _forwardSpeedMps);
                        float driveForceL = baseMag * capTrackL * governor;
                        float driveForceR = baseMag * capTrackR * governor;

                        if (Mathf.Abs(cmd.Steer) > 0.01f)
                        {
                            // Differential steering: apply configurable inner-track steering braking (not limited by P/v)
                            // plus modest outer-track drive boost while staying strictly inside the friction ellipse.
                            float s = cmd.Steer * steerAuthority;
                            float innerBrake = _profile.maxServiceBrakeForceN * _profile.movingSteerBrakeFactor * Mathf.Abs(s);
                            float outerBoost = Mathf.Sign(baseMag) * capTrackL * _profile.movingSteerOuterBoostFactor * Mathf.Abs(s);
                            if (s > 0f)
                            {
                                driveForceR -= innerBrake * Mathf.Sign(_forwardSpeedMps >= 0f ? 1f : -1f);
                                driveForceL += outerBoost;
                            }
                            else
                            {
                                driveForceL -= innerBrake * Mathf.Sign(_forwardSpeedMps >= 0f ? 1f : -1f);
                                driveForceR += outerBoost;
                            }
                        }

                        reqDriveL = driveForceL;
                        reqDriveR = driveForceR;
                        _driveMode = cmd.Throttle >= 0f ? TrackedDriveMode.Forward : TrackedDriveMode.Reverse;
                    }
                    else if (Mathf.Abs(cmd.Steer) > 0.01f)
                    {
                        // Neutral turn in place (or pivot steer while coasting slowly).
                        float neutralMag = _profile.neutralTurnForceFactor * steerAuthority * cmd.Steer;
                        reqDriveL = neutralMag * capTrackL;
                        reqDriveR = -neutralMag * capTrackR;
                        _driveMode = TrackedDriveMode.Coast;
                    }
                    else
                    {
                        _driveMode = TrackedDriveMode.Coast;
                    }

                    // Enforce total positive mechanical track-drive power budget <= usablePowerW.
                    float posPower = Mathf.Max(0f, reqDriveL * vL) + Mathf.Max(0f, reqDriveR * vR);
                    if (posPower > usablePowerW && posPower > 1f)
                    {
                        float pScale = usablePowerW / posPower;
                        if (reqDriveL * vL > 0f) reqDriveL *= pScale;
                        if (reqDriveR * vR > 0f) reqDriveR *= pScale;
                        posPower = usablePowerW;
                    }

                    _mechanicalPowerWatts = posPower;
                    float powerUtil = usablePowerW > 1f ? posPower / usablePowerW : 0f;
                    float forceUtil = _profile.lowGearForceCapN > 1f ? (Mathf.Abs(reqDriveL) + Mathf.Abs(reqDriveR)) / _profile.lowGearForceCapN : 0f;
                    _engineLoad = Mathf.Clamp01(Mathf.Max(powerUtil, forceUtil * 0.7f));
                }

                // Distribute service brake opposing current velocity (accounting for slope gravity so downhill
                // braking does not oscillate near zero and uphill gravity does not cause brake kickback).
                if (brakeForceReqTotal > 0f)
                {
                    if (Mathf.Abs(_forwardSpeedMps) < SpeedStopEpsilon)
                    {
                        float holdMag = Mathf.Min(brakeForceReqTotal, Mathf.Abs(gravLongN));
                        float holdDir = -Mathf.Sign(gravLongN);
                        reqDriveL = holdDir * holdMag * 0.5f;
                        reqDriveR = holdDir * holdMag * 0.5f;
                    }
                    else
                    {
                        float brakeDir = _forwardSpeedMps >= 0f ? -1f : 1f;
                        float gravityAlongVel = gravLongN * Mathf.Sign(_forwardSpeedMps);
                        float stopForce = Mathf.Max(0f, mass * Mathf.Abs(_forwardSpeedMps) / dt + gravityAlongVel);
                        float brakeMag = Mathf.Min(brakeForceReqTotal, stopForce);
                        reqDriveL = brakeDir * brakeMag * 0.5f;
                        reqDriveR = brakeDir * brakeMag * 0.5f;
                    }
                }

                // Lateral track reaction (arrests lateral slip & cross-slope gravity within mu_lat * N).
                float desiredLatTotal = -gravLatN - (mass * _lateralSpeedMps / dt) * 0.85f;
                float totalN = Mathf.Max(1f, _totalNormalForceN);
                float reqLatL = desiredLatTotal * (leftNormalForce / totalN);
                float reqLatR = desiredLatTotal * (rightNormalForce / totalN);

                // Combined longitudinal + lateral traction ellipse per track side.
                ApplyFrictionEllipse(leftSurf, leftNormalForce, ref reqDriveL, ref reqLatL);
                ApplyFrictionEllipse(rightSurf, rightNormalForce, ref reqDriveR, ref reqLatR);

                // Track scrub/yaw resistance torque (lower while rolling forward than dead-skidding in neutral turn).
                float movingScrubFactor = Mathf.Lerp(1.0f, _profile.movingYawScrubFactor, speedNorm);
                float maxScrubNm = _profile.turnScrubScale * movingScrubFactor *
                                   (leftSurf.lateralGrip * leftNormalForce + rightSurf.lateralGrip * rightNormalForce) *
                                   (_profile.trackLengthM * 0.25f);
                float driveYawNm = (reqDriveL - reqDriveR) * halfSpacing;
                if (parkingHoldActive)
                {
                    netYawTorqueNm = 0f;
                    _yawRateRad = 0f;
                }
                else
                {
                    float scrubTorqueNm = -Mathf.Sign(_yawRateRad) * maxScrubNm * Mathf.Clamp01(Mathf.Abs(_yawRateRad) / 0.12f);
                    if (Mathf.Abs(_yawRateRad) < 0.02f && Mathf.Abs(driveYawNm) <= maxScrubNm)
                    {
                        netYawTorqueNm = 0f;
                        _yawRateRad = 0f;
                    }
                    else
                    {
                        netYawTorqueNm = driveYawNm + scrubTorqueNm;
                    }
                }

                float driveLongBeforePassive = reqDriveL + reqDriveR;
                netLatGroundForceN = reqLatL + reqLatR;

                // Rolling resistance and neutral drivetrain/engine braking oppose forward velocity,
                // respect each track's remaining combined friction-ellipse budget given reqLat,
                // and cannot artificially reverse velocity in one step.
                if (!parkingHoldActive && Mathf.Abs(_forwardSpeedMps) > SpeedStopEpsilon)
                {
                    float passiveDir = -Mathf.Sign(_forwardSpeedMps);
                    float engineDragTotal = 0f;
                    if (!serviceBraking && Mathf.Abs(cmd.Throttle) < 0.01f)
                    {
                        float speedFade = Mathf.Clamp01(Mathf.Abs(_forwardSpeedMps) / 0.25f);
                        engineDragTotal = (_profile.engineBrakingForceN + _profile.drivetrainViscousDragNsPerM * Mathf.Abs(_forwardSpeedMps)) * speedFade;
                    }

                    float maxNonReversingTotal = mass * Mathf.Abs(_forwardSpeedMps) / dt;
                    float wL = leftNormalForce / totalN;
                    float wR = rightNormalForce / totalN;
                    float reqPassL = leftSurf.rollingResistance * leftNormalForce + engineDragTotal * wL;
                    float reqPassR = rightSurf.rollingResistance * rightNormalForce + engineDragTotal * wR;

                    reqDriveL += passiveDir * ClampPassiveToEllipse(leftSurf, leftNormalForce, reqDriveL, reqLatL, passiveDir, reqPassL, maxNonReversingTotal * wL);
                    reqDriveR += passiveDir * ClampPassiveToEllipse(rightSurf, rightNormalForce, reqDriveR, reqLatR, passiveDir, reqPassR, maxNonReversingTotal * wR);
                }

                netLongGroundForceN = reqDriveL + reqDriveR;
                _lastLeftEllipseUtilization = ComputeEllipseUtilization(leftSurf, leftNormalForce, reqDriveL, reqLatL);
                _lastRightEllipseUtilization = ComputeEllipseUtilization(rightSurf, rightNormalForce, reqDriveR, reqLatR);

                // Store pre-passive drive force for pitch/roll load transfer parity.
                _lastLongitudinalForceN = driveLongBeforePassive;
                _lastLateralAccelMps2 = (netLatGroundForceN + gravLatN) / mass;
            }

            // 5. Symplectic Euler velocity update.
            float ax = (netLongGroundForceN + gravLongN + dragN) / mass;
            float ayLat = (netLatGroundForceN + gravLatN) / mass;
            float azVert = (sumForceY - mass * g) / mass;

            _forwardSpeedMps += ax * dt;
            _lateralSpeedMps += ayLat * dt;
            _verticalVelocityMps = Mathf.Clamp(_verticalVelocityMps + azVert * dt, -_profile.maxFallSpeedMps, _profile.maxFallSpeedMps);

            // Soft forward/reverse top-speed governor enforcement.
            _forwardSpeedMps = Mathf.Clamp(_forwardSpeedMps, -_profile.maxReverseSpeedMps * 1.02f, _profile.maxForwardSpeedMps * 1.02f);

            // Traction-limited zero-snap when stationary in parking hold (never bypasses actual surface grip).
            if (_driveMode == TrackedDriveMode.ParkingHold && Mathf.Abs(_forwardSpeedMps) < 0.04f && Mathf.Abs(gravLongN) < maxLongGripCapacityN * 0.99f)
            {
                _forwardSpeedMps = 0f;
            }

            // Yaw angular velocity update (clamped to maxTurnRateDegPerSec).
            if (!_isAirborne)
            {
                _yawRateRad += (netYawTorqueNm / _profile.yawInertiaKgM2) * dt;
                if (Mathf.Abs(rawCommand.Steer) < 0.01f)
                {
                    _yawRateRad *= Mathf.Exp(-_profile.idleYawDamping * dt);
                    if (Mathf.Abs(_yawRateRad) < 0.005f) _yawRateRad = 0f;
                }
                else
                {
                    float steerDamp = Mathf.Abs(rawCommand.Throttle) >= 0.01f
                        ? _profile.movingSteerYawDamping
                        : _profile.neutralTurnYawDamping;
                    _yawRateRad *= Mathf.Exp(-steerDamp * dt);
                }

                float maxYawRad = _profile.maxTurnRateDegPerSec * Mathf.Deg2Rad;
                _yawRateRad = Mathf.Clamp(_yawRateRad, -maxYawRad, maxYawRad);
            }

            // Pitch/roll rotational updates with inertial dive/squat/body-roll transfer.
            float loadTransferPitchNm = -_lastLongitudinalForceN * _profile.comHeightAboveGroundM * 0.35f;
            float loadTransferRollNm = _forwardSpeedMps * _yawRateRad * mass * _profile.comHeightAboveGroundM * 0.25f;
            if (_isAirborne)
            {
                loadTransferPitchNm = 0f;
                loadTransferRollNm = 0f;
            }

            _pitchRateRad += ((sumPitchTorque + loadTransferPitchNm) / _profile.pitchInertiaKgM2) * dt;
            _rollRateRad += ((sumRollTorque + loadTransferRollNm) / _profile.rollInertiaKgM2) * dt;
            _pitchRateRad *= Mathf.Exp(-_profile.pitchAngularDamping * dt);
            _rollRateRad *= Mathf.Exp(-_profile.rollAngularDamping * dt);

            // 6. Resolve yaw and horizontal motion through shared VehicleCollisionSolver.
            float hullEquilibriumOffset = _profile.RestRayLengthM - _profile.staticSagTargetM;
            Vector3 groundBaseStart = new Vector3(_position.x, _position.y - hullEquilibriumOffset, _position.z);

            float requestedYawDeltaDeg = _yawRateRad * Mathf.Rad2Deg * dt;
            if (Mathf.Abs(requestedYawDeltaDeg) > 0.0001f)
            {
                float allowedYaw = VehicleCollisionSolver.ResolveAllowedYaw(
                    _footprintConfig,
                    _probe,
                    groundBaseStart,
                    _yawDegrees,
                    requestedYawDeltaDeg,
                    selfId,
                    otherVehicles,
                    out bool yawBlocked,
                    ref _lastStepCollisionQueries);
                _yawDegrees = allowedYaw;
                if (yawBlocked)
                {
                    _blockedThisTick = true;
                    _yawRateRad = 0f;
                }
            }

            // Remove vertical component of contact-plane translation only when grounded so the hull
            // moves along the ramp tangent instead of horizontally into/off the slope.
            // Normal suspension heave, bounce, dive, squat, and airborne fall remain 100% spring/gravity driven.
            float slopeDeltaY = _isAirborne ? 0f : (fwdOnSlope.y * _forwardSpeedMps + rightOnSlope.y * _lateralSpeedMps) * dt;
            Quaternion updatedYawRot = Quaternion.Euler(0f, _yawDegrees, 0f);
            Vector3 localVelXZ = new Vector3(_lateralSpeedMps, 0f, _forwardSpeedMps);
            Vector3 desiredWorldDelta = _isAirborne
                ? updatedYawRot * (localVelXZ * dt)
                : new Vector3(
                    (fwdOnSlope.x * _forwardSpeedMps + rightOnSlope.x * _lateralSpeedMps) * dt,
                    0f,
                    (fwdOnSlope.z * _forwardSpeedMps + rightOnSlope.z * _lateralSpeedMps) * dt);

            if (desiredWorldDelta.sqrMagnitude > 0.0000000001f)
            {
                VehicleMoveResult moveRes = VehicleCollisionSolver.MoveWithObstacleSweep(
                    _footprintConfig,
                    _probe,
                    groundBaseStart,
                    _yawDegrees,
                    desiredWorldDelta,
                    selfId,
                    otherVehicles,
                    ref _lastStepCollisionQueries);

                _position.x = moveRes.Position.x;
                _position.z = moveRes.Position.z;
                if (moveRes.AnyBlocked)
                {
                    float reqHoriz = desiredWorldDelta.magnitude;
                    float actHoriz = Mathf.Sqrt(
                        (moveRes.Position.x - groundBaseStart.x) * (moveRes.Position.x - groundBaseStart.x) +
                        (moveRes.Position.z - groundBaseStart.z) * (moveRes.Position.z - groundBaseStart.z));
                    slopeDeltaY *= reqHoriz > 0.00001f ? Mathf.Clamp01(actHoriz / reqHoriz) : 0f;
                }

                // Remove blocked velocity component so hidden momentum cannot accumulate against walls/vehicles.
                if (moveRes.AnyBlocked)
                {
                    _blockedThisTick = true;
                    Vector3 worldVel = updatedYawRot * localVelXZ;
                    if (moveRes.BlockedByStatic && moveRes.StaticBlockingNormal.sqrMagnitude > 0.0001f)
                    {
                        float into = Vector3.Dot(worldVel, moveRes.StaticBlockingNormal);
                        if (into < 0f) worldVel -= moveRes.StaticBlockingNormal * into;
                    }

                    if (moveRes.BlockedByDynamic && !DeferDynamicVelocityStop && moveRes.DynamicBlockingNormal.sqrMagnitude > 0.0001f)
                    {
                        float into = Vector3.Dot(worldVel, moveRes.DynamicBlockingNormal);
                        if (into < 0f) worldVel -= moveRes.DynamicBlockingNormal * into;
                    }

                    Vector3 projectedLocal = Quaternion.Inverse(updatedYawRot) * worldVel;
                    _forwardSpeedMps = projectedLocal.z;
                    _lateralSpeedMps = projectedLocal.x;
                }
            }

            Vector3 clamped = VehicleCollisionSolver.ClampToArena(_footprintConfig, _position, _yawDegrees);
            if (Mathf.Abs(clamped.x - _position.x) > 0.0001f || Mathf.Abs(clamped.z - _position.z) > 0.0001f)
            {
                _blockedThisTick = true;
                _position.x = clamped.x;
                _position.z = clamped.z;
                _forwardSpeedMps *= 0.2f;
                _lateralSpeedMps = 0f;
            }

            // Integrate vertical position & tilt with per-wheel bump-stop floor clamp.
            _position.y += _verticalVelocityMps * dt + slopeDeltaY;
            if (!_isAirborne && minAllowedHullY > float.NegativeInfinity)
            {
                if (_position.y < minAllowedHullY)
                {
                    _position.y = minAllowedHullY;
                    if (_verticalVelocityMps < 0f) _verticalVelocityMps = 0f;
                }
            }

            _pitchDegrees = Mathf.Clamp(_pitchDegrees + _pitchRateRad * Mathf.Rad2Deg * dt, -_profile.maxHullTiltDegrees, _profile.maxHullTiltDegrees);
            _rollDegrees = Mathf.Clamp(_rollDegrees + _rollRateRad * Mathf.Rad2Deg * dt, -_profile.maxHullTiltDegrees, _profile.maxHullTiltDegrees);
            if (Mathf.Abs(_pitchDegrees) >= _profile.maxHullTiltDegrees) _pitchRateRad = 0f;
            if (Mathf.Abs(_rollDegrees) >= _profile.maxHullTiltDegrees) _rollRateRad = 0f;

            // Consistent track speeds derived directly from authoritative movement + yaw rate.
            float hs = _profile.trackSpacingM * 0.5f;
            _leftTrackSpeedMps = _forwardSpeedMps + _yawRateRad * hs;
            _rightTrackSpeedMps = _forwardSpeedMps - _yawRateRad * hs;

            // 7. Update safe pose or recover if permanently missing ground / fell below safety floor / NaN.
            bool invalidState = !IsFinite(_position.x) || !IsFinite(_position.y) || !IsFinite(_position.z) ||
                                !IsFinite(_forwardSpeedMps) || !IsFinite(_yawDegrees) ||
                                !IsFinite(_pitchDegrees) || !IsFinite(_rollDegrees);
            bool permanentGroundLoss = _missingGroundTimer >= _profile.missingGroundRecoverySeconds;
            bool fellTooFar = _hasSafePose && _position.y < _lastSafePosition.y - _profile.maxDropBelowSafeYBeforeRecoveryM;

            if (invalidState || permanentGroundLoss || fellTooFar)
            {
                RecoverToSafePose(invalidState ? "non-finite state" : (permanentGroundLoss ? "permanent missing ground" : "excessive drop"));
            }
            else if (_groundedWheelCount >= TrackedVehicleProfile.TotalWheelCount / 2 && !_blockedThisTick)
            {
                _lastSafePosition = _position;
                _lastSafeYawDegrees = _yawDegrees;
                _hasSafePose = true;
                _warnedRecovery = false;
            }

            UpdateMechanicalEnergy();
            return CurrentState;
        }

        private float ComputeSpeedGovernor(float throttleCmd, float forwardSpeed)
        {
            if (throttleCmd >= 0f)
            {
                float ratio = forwardSpeed / _profile.maxForwardSpeedMps;
                if (ratio <= 0.96f) return 1f;
                return Mathf.Clamp01((1.03f - ratio) / 0.07f);
            }
            else
            {
                float ratio = -forwardSpeed / _profile.maxReverseSpeedMps;
                if (ratio <= 0.94f) return 1f;
                return Mathf.Clamp01((1.04f - ratio) / 0.10f);
            }
        }

        private static float ClampPassiveToEllipse(
            SurfaceTractionParams surface,
            float normalForce,
            float currentLong,
            float currentLat,
            float passiveDir,
            float requestedMag,
            float maxNonReversingShare)
        {
            if (normalForce <= 0.001f || requestedMag <= 0f || maxNonReversingShare <= 0f)
            {
                return 0f;
            }

            float maxLong = Mathf.Max(0f, surface.longitudinalGrip * normalForce);
            float maxLat = Mathf.Max(0f, surface.lateralGrip * normalForce);
            if (maxLong <= 0.001f)
            {
                return 0f;
            }

            float uLat = maxLat > 0.001f ? Mathf.Clamp(currentLat / maxLat, -1f, 1f) : 1f;
            float ellipseLongCap = maxLong * Mathf.Sqrt(Mathf.Max(0f, 1f - uLat * uLat));
            float maxAdd = passiveDir >= 0f
                ? Mathf.Max(0f, ellipseLongCap - currentLong)
                : Mathf.Max(0f, ellipseLongCap + currentLong);
            return Mathf.Min(requestedMag, Mathf.Min(maxNonReversingShare, maxAdd));
        }

        private static float ComputeEllipseUtilization(
            SurfaceTractionParams surface,
            float normalForce,
            float longForce,
            float latForce)
        {
            if (normalForce <= 0.001f)
            {
                return 0f;
            }

            float maxLong = surface.longitudinalGrip * normalForce;
            float maxLat = surface.lateralGrip * normalForce;
            if (maxLong <= 0.001f || maxLat <= 0.001f)
            {
                return 0f;
            }

            float uLong = longForce / maxLong;
            float uLat = latForce / maxLat;
            return Mathf.Sqrt(uLong * uLong + uLat * uLat);
        }

        private static void ApplyFrictionEllipse(
            SurfaceTractionParams surface,
            float normalForce,
            ref float longForce,
            ref float latForce)
        {
            float maxLong = Mathf.Max(0f, surface.longitudinalGrip * normalForce);
            float maxLat = Mathf.Max(0f, surface.lateralGrip * normalForce);
            if (maxLong <= 0.001f || maxLat <= 0.001f)
            {
                longForce = 0f;
                latForce = 0f;
                return;
            }

            float uLong = longForce / maxLong;
            float uLat = latForce / maxLat;
            float utilSq = uLong * uLong + uLat * uLat;
            if (utilSq > 1f)
            {
                float inv = 1f / Mathf.Sqrt(utilSq);
                longForce *= inv;
                latForce *= inv;
            }
        }

        private void SampleAllWheels(bool allowFallbackCast)
        {
            _groundedWheelCount = 0;
            if (_probe == null)
            {
                for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    _wheelGrounded[i] = false;
                    _wheelCompression[i] = 0f;
                }

                return;
            }

            Quaternion hullRot = Quaternion.Euler(_pitchDegrees, _yawDegrees, _rollDegrees);
            // Wait: Quaternion.Euler applies Z, then X, then Y (roll, pitch, yaw in local order) — exact match!
            Vector3 castDir = Vector3.down;
            float restRay = _profile.RestRayLengthM;
            float maxDist = restRay + RayStartAboveMountM;
            float minNormalY = _profile.WalkableNormalMinY;

            for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
            {
                Vector3 mountWorld = _position + hullRot * _wheelLocalMounts[i];
                // Offset strictly along -castDir (world +Y) so subtracting RayStartAboveMountM yields exact vertical distance.
                Vector3 origin = mountWorld + Vector3.up * RayStartAboveMountM;
                _lastStepGroundProbes++;

                if (_probe.TrySampleWheelGround(
                        origin,
                        castDir,
                        maxDist,
                        minNormalY,
                        allowFallbackCast,
                        out float hitDist,
                        out Vector3 hitPoint,
                        out Vector3 hitNormal,
                        out SurfaceType surface))
                {
                    float distFromMount = hitDist - RayStartAboveMountM;
                    if (distFromMount <= restRay)
                    {
                        float comp = Mathf.Clamp(restRay - distFromMount, 0f, _profile.suspensionTravelM);
                        _wheelGrounded[i] = true;
                        _wheelCompression[i] = comp;
                        _wheelNormal[i] = hitNormal.sqrMagnitude > 0.0001f ? hitNormal.normalized : Vector3.up;
                        _wheelSurface[i] = surface;
                        _wheelHitY[i] = hitPoint.y;
                        _groundedWheelCount++;
                        continue;
                    }
                }

                _wheelGrounded[i] = false;
                _wheelCompression[i] = 0f;
                _wheelNormal[i] = Vector3.up;
                _wheelSurface[i] = SurfaceType.Default;
                _wheelHitY[i] = 0f;
            }
        }

        private void BuildWheelMounts()
        {
            float halfTrackSpacing = _profile.trackSpacingM * 0.5f;
            float halfLen = _profile.trackLengthM * 0.5f;
            int n = TrackedVehicleProfile.WheelsPerSideConstant;

            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? -halfTrackSpacing : halfTrackSpacing;
                for (int w = 0; w < n; w++)
                {
                    float t = n > 1 ? (float)w / (n - 1) : 0.5f;
                    float z = Mathf.Lerp(halfLen, -halfLen, t); // front-to-back
                    _wheelLocalMounts[side * n + w] = new Vector3(x, 0f, z);
                }
            }
        }

        private void ResetWheelHistory()
        {
            for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
            {
                _wheelCompression[i] = 0f;
                _prevWheelCompression[i] = 0f;
                _wheelNormalForce[i] = 0f;
                _wheelNormal[i] = Vector3.up;
                _wheelSurface[i] = SurfaceType.Default;
                _wheelGrounded[i] = false;
                _prevWheelGrounded[i] = false;
                _wheelHitY[i] = 0f;
            }
        }

        private void RecoverToSafePose(string reason)
        {
            _recoveredThisTick = true;
            Vector3 safePos = _hasSafePose
                ? _lastSafePosition
                : new Vector3(_position.x, _profile.fallbackGroundY + _profile.RestRayLengthM - _profile.staticSagTargetM, _position.z);
            float safeYaw = _hasSafePose ? _lastSafeYawDegrees : _yawDegrees;

            if (!_warnedRecovery)
            {
                _warnedRecovery = true;
                Debug.LogWarning($"[IronFrontier.Simulation] Tracked vehicle recovered to safe pose ({reason}): {safePos}");
            }

            _position = safePos;
            _yawDegrees = safeYaw;
            _pitchDegrees = 0f;
            _rollDegrees = 0f;
            _forwardSpeedMps = 0f;
            _lateralSpeedMps = 0f;
            _verticalVelocityMps = 0f;
            _yawRateRad = 0f;
            _pitchRateRad = 0f;
            _rollRateRad = 0f;
            _smoothedThrottle = 0f;
            _leftTrackSpeedMps = 0f;
            _rightTrackSpeedMps = 0f;
            _missingGroundTimer = 0f;
            ResetWheelHistory();
        }

        private void UpdateMechanicalEnergy()
        {
            float ke = 0.5f * _profile.massKg * (_forwardSpeedMps * _forwardSpeedMps + _lateralSpeedMps * _lateralSpeedMps + _verticalVelocityMps * _verticalVelocityMps) +
                       0.5f * _profile.pitchInertiaKgM2 * _pitchRateRad * _pitchRateRad +
                       0.5f * _profile.rollInertiaKgM2 * _rollRateRad * _rollRateRad +
                       0.5f * _profile.yawInertiaKgM2 * _yawRateRad * _yawRateRad;
            float peSpring = 0f;
            for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
            {
                float c = _wheelCompression[i];
                peSpring += 0.5f * _profile.springStiffnessNPerM * c * c;
            }

            _lastMechanicalEnergyJ = ke + peSpring;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
