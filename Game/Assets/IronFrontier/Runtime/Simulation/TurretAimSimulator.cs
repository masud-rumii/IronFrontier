using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Shared pure-C# turret yaw and barrel elevation simulator with world-space direction stabilization (IF-007).
    /// Zero allocations per Step(); zero networking or presentation dependencies.
    ///
    /// Rotation conventions (Unity left-handed: +X Right, +Y Up, +Z Forward):
    ///   - Hull world orientation: Quaternion.Euler(hullPitchDeg, hullYawDeg, hullRollDeg).
    ///     (Recall Unity applies Z roll, then X pitch [positive = nose DOWN], then Y yaw [positive = right].)
    ///   - World aim direction vector for (desiredYawWorldDeg, desiredPitchWorldDeg [positive = UP]):
    ///     Quaternion.Euler(-desiredPitchWorldDeg, desiredYawWorldDeg, 0f) * Vector3.forward.
    ///   - Turret local rotation: Quaternion.Euler(0f, turretYawLocalDeg, 0f).
    ///   - Barrel local rotation (relative to turret): Quaternion.Euler(-barrelPitchLocalDeg, 0f, 0f).
    ///     Positive barrelPitchLocalDeg raises the muzzle UP toward +Y.
    /// </summary>
    public sealed class TurretAimSimulator
    {
        private const float Exact180EpsilonDeg = 0.001f;
        private const float MinHorizProjSq = 0.000001f;

        private readonly TurretAimProfile _profile;
        private float _turretYawLocalDeg;
        private float _barrelPitchLocalDeg;
        private float _desiredAimYawWorldDeg;
        private float _desiredAimPitchWorldDeg;
        private float _angularErrorDeg;
        private bool _isAligned;
        private bool _atElevationLimit;
        private bool _atSelfClearanceLimit;

        public TurretAimProfile Profile => _profile;
        public float TurretYawLocalDeg => _turretYawLocalDeg;
        public float BarrelPitchLocalDeg => _barrelPitchLocalDeg;
        public float DesiredAimYawWorldDeg => _desiredAimYawWorldDeg;
        public float DesiredAimPitchWorldDeg => _desiredAimPitchWorldDeg;
        public float AngularErrorDeg => _angularErrorDeg;
        public bool IsAligned => _isAligned;
        public bool AtElevationLimit => _atElevationLimit;
        public bool AtSelfClearanceLimit => _atSelfClearanceLimit;

        public TurretAimState CurrentState => new TurretAimState(
            _turretYawLocalDeg,
            _barrelPitchLocalDeg,
            _desiredAimYawWorldDeg,
            _desiredAimPitchWorldDeg,
            _angularErrorDeg,
            _isAligned,
            _atElevationLimit,
            _atSelfClearanceLimit,
            isValid: true);

        public TurretAimSimulator(TurretAimProfile profile = null)
        {
            _profile = (profile ?? new TurretAimProfile()).Clone();
            _profile.ValidateOrThrow();
        }

        public void ResetState(float initialHullYawDeg, float initialLocalTurretYawDeg = 0f, float initialBarrelPitchDeg = 0f)
        {
            _turretYawLocalDeg = Mathf.Repeat(initialLocalTurretYawDeg, 360f);
            float minElev = ComputeEffectiveMinElevation(_turretYawLocalDeg, out bool deckActive);
            _barrelPitchLocalDeg = Mathf.Clamp(initialBarrelPitchDeg, minElev, _profile.maxBarrelElevationDeg);
            _desiredAimYawWorldDeg = Mathf.Repeat(initialHullYawDeg + _turretYawLocalDeg, 360f);
            _desiredAimPitchWorldDeg = _barrelPitchLocalDeg;
            _angularErrorDeg = 0f;
            _isAligned = true;
            _atElevationLimit = false;
            _atSelfClearanceLimit = deckActive && Mathf.Abs(_barrelPitchLocalDeg - minElev) < 0.05f;
        }

        public TurretAimState Step(
            float hullPitchDeg,
            float hullYawDeg,
            float hullRollDeg,
            bool hasNewAimTarget,
            float desiredAimYawWorldDeg,
            float desiredAimPitchWorldDeg,
            float fixedDeltaTime)
        {
            if (hasNewAimTarget && IsFinite(desiredAimYawWorldDeg) && IsFinite(desiredAimPitchWorldDeg))
            {
                _desiredAimYawWorldDeg = Mathf.Repeat(desiredAimYawWorldDeg, 360f);
                _desiredAimPitchWorldDeg = Mathf.Clamp(desiredAimPitchWorldDeg, _profile.minWorldAimPitchDeg, _profile.maxWorldAimPitchDeg);
            }

            if (!IsFinite(fixedDeltaTime) || fixedDeltaTime <= 0f)
            {
                return CurrentState;
            }

            Quaternion hullWorldRot = Quaternion.Euler(hullPitchDeg, hullYawDeg, hullRollDeg);
            Vector3 desiredWorldDir = DirectionFromWorldAngles(_desiredAimYawWorldDeg, _desiredAimPitchWorldDeg);
            Vector3 hullLocalDesired = Quaternion.Inverse(hullWorldRot) * desiredWorldDir;

            // 1. Solve desired turret yaw in hull-local XZ plane and compute rate-limited candidate.
            float horizSq = hullLocalDesired.x * hullLocalDesired.x + hullLocalDesired.z * hullLocalDesired.z;
            float targetLocalYaw = horizSq > MinHorizProjSq
                ? Mathf.Repeat(Mathf.Atan2(hullLocalDesired.x, hullLocalDesired.z) * Mathf.Rad2Deg, 360f)
                : _turretYawLocalDeg;

            float yawError = ComputeShortestYawDelta(_turretYawLocalDeg, targetLocalYaw);
            float maxYawStep = _profile.turretTraverseDegPerSec * fixedDeltaTime;
            float candidateYaw = Mathf.Repeat(_turretYawLocalDeg + Mathf.Clamp(yawError, -maxYawStep, maxYawStep), 360f);

            // Coordinate turret traverse with rear-deck self-hull clearance so entering the restricted
            // sector while depressed elevates the barrel at finite actuator rate instead of snapping.
            float candidateMinElev = ComputeEffectiveMinElevation(candidateYaw, out bool candidateRearDeck);
            bool waitingForRearDeckClearance = candidateRearDeck && _barrelPitchLocalDeg < candidateMinElev - 0.001f;
            if (waitingForRearDeckClearance)
            {
                float currentFromFront = Mathf.Abs(Mathf.DeltaAngle(0f, _turretYawLocalDeg));
                if (currentFromFront < _profile.rearDeckStartYawDeg)
                {
                    float boundaryOffset = Mathf.Max(0f, _profile.rearDeckStartYawDeg - 0.01f);
                    float boundaryYaw = yawError >= 0f ? boundaryOffset : Mathf.Repeat(360f - boundaryOffset, 360f);
                    float toBoundary = ComputeShortestYawDelta(_turretYawLocalDeg, boundaryYaw);
                    _turretYawLocalDeg = Mathf.Repeat(_turretYawLocalDeg + Mathf.Clamp(toBoundary, -maxYawStep, maxYawStep), 360f);
                }
            }
            else
            {
                _turretYawLocalDeg = candidateYaw;
            }

            // 2. Transform desired vector into the ACTUAL intermediate turret-local frame (after yaw step).
            Vector3 turretLocalDesired = Quaternion.Euler(0f, -_turretYawLocalDeg, 0f) * hullLocalDesired;
            float turretHoriz = Mathf.Sqrt(turretLocalDesired.x * turretLocalDesired.x + turretLocalDesired.z * turretLocalDesired.z);
            float unclampedTargetPitch = Mathf.Atan2(turretLocalDesired.y, Mathf.Max(0.0001f, turretHoriz)) * Mathf.Rad2Deg;

            float effectiveMinElev = waitingForRearDeckClearance
                ? candidateMinElev
                : ComputeEffectiveMinElevation(_turretYawLocalDeg, out candidateRearDeck);
            float clampedTargetPitch = Mathf.Clamp(unclampedTargetPitch, effectiveMinElev, _profile.maxBarrelElevationDeg);
            _atSelfClearanceLimit = candidateRearDeck && (waitingForRearDeckClearance || unclampedTargetPitch < effectiveMinElev - 0.01f);
            _atElevationLimit = unclampedTargetPitch < _profile.minBarrelElevationDeg - 0.01f ||
                                unclampedTargetPitch > _profile.maxBarrelElevationDeg + 0.01f ||
                                _atSelfClearanceLimit;

            // Advance barrel strictly within finite elevation rate (never snap across clearance boundaries).
            float pitchError = clampedTargetPitch - _barrelPitchLocalDeg;
            float maxPitchStep = _profile.barrelElevationDegPerSec * fixedDeltaTime;
            _barrelPitchLocalDeg = Mathf.Clamp(
                _barrelPitchLocalDeg + Mathf.Clamp(pitchError, -maxPitchStep, maxPitchStep),
                _profile.minBarrelElevationDeg,
                _profile.maxBarrelElevationDeg);

            // 3. True 3D angular error between actual barrel world direction and desired world aim direction.
            Vector3 actualWorldDir = GetBarrelWorldDirection(hullPitchDeg, hullYawDeg, hullRollDeg, _turretYawLocalDeg, _barrelPitchLocalDeg);
            _angularErrorDeg = Vector3.Angle(actualWorldDir, desiredWorldDir);
            _isAligned = _angularErrorDeg <= _profile.alignmentToleranceDeg;
            return CurrentState;
        }

        public float ComputeEffectiveMinElevation(float turretYawLocalDeg, out bool rearDeckActive)
        {
            if (!_profile.enableRearDeckClearance)
            {
                rearDeckActive = false;
                return _profile.minBarrelElevationDeg;
            }

            float yawFromFront = Mathf.Abs(Mathf.DeltaAngle(0f, turretYawLocalDeg));
            if (yawFromFront >= _profile.rearDeckStartYawDeg)
            {
                rearDeckActive = true;
                return Mathf.Max(_profile.minBarrelElevationDeg, _profile.rearDeckMinElevationDeg);
            }

            rearDeckActive = false;
            return _profile.minBarrelElevationDeg;
        }

        /// <summary>
        /// Shortest signed yaw delta in (-180, +180], deterministically choosing +180 (clockwise)
        /// for exact 180-degree ambiguity.
        /// </summary>
        public static float ComputeShortestYawDelta(float currentYawDeg, float targetYawDeg)
        {
            float delta = Mathf.DeltaAngle(currentYawDeg, targetYawDeg);
            if (Mathf.Abs(Mathf.Abs(delta) - 180f) <= Exact180EpsilonDeg)
            {
                return 180f;
            }

            return delta;
        }

        public static Vector3 DirectionFromWorldAngles(float yawWorldDeg, float pitchWorldDeg)
        {
            return Quaternion.Euler(-pitchWorldDeg, yawWorldDeg, 0f) * Vector3.forward;
        }

        public static void WorldAnglesFromDirection(Vector3 direction, out float yawWorldDeg, out float pitchWorldDeg)
        {
            Vector3 d = direction.sqrMagnitude > 0.000001f ? direction.normalized : Vector3.forward;
            yawWorldDeg = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f);
            float horiz = Mathf.Sqrt(d.x * d.x + d.z * d.z);
            pitchWorldDeg = Mathf.Atan2(d.y, horiz) * Mathf.Rad2Deg;
        }

        public static Vector3 GetBarrelWorldDirection(
            float hullPitchDeg,
            float hullYawDeg,
            float hullRollDeg,
            float turretYawLocalDeg,
            float barrelPitchLocalDeg)
        {
            Quaternion hullRot = Quaternion.Euler(hullPitchDeg, hullYawDeg, hullRollDeg);
            Quaternion turretRot = hullRot * Quaternion.Euler(0f, turretYawLocalDeg, 0f);
            Quaternion barrelRot = turretRot * Quaternion.Euler(-barrelPitchLocalDeg, 0f, 0f);
            return barrelRot * Vector3.forward;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
