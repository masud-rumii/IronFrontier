using IronFrontier.Input;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace IronFrontier.Presentation
{
    public enum TrackedAimViewMode
    {
        ThirdPerson = 0,
        Gunner = 1
    }

    /// <summary>
    /// Independent aiming, free-look, and third-person/gunner camera controller for articulated
    /// tracked-vehicle scenes ONLY (IF-007). Leaves legacy ThirdPersonOrbitCamera completely untouched.
    ///
    /// Controls (only when input active and not externally controlled):
    ///   - Mouse movement: adjusts desired world aim direction (or camera orbit while holding RMB).
    ///   - Hold Right Mouse Button (RMB): free-look preserving last desired world aim direction.
    ///   - Release RMB: smoothly returns camera to preserved aim direction without unintended aim delta.
    ///   - Shift: toggles Third-Person and Gunner aiming views smoothly.
    ///   - Scroll wheel: zooms distance in Third-Person (4-18 m).
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class TrackedAimCameraController : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private Transform cameraTarget;
        [SerializeField] private Transform turretPivot;
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private Transform ignoredCollisionRoot;
        [SerializeField] private Terrain terrainForClearance;

        [Header("Third-Person Optics & Limits")]
        [SerializeField] private float thirdPersonFov = 60f;
        [SerializeField] private float gunnerFov = 40f;
        [SerializeField] private float defaultDistance = 9f;
        [SerializeField] private float minDistance = 4f;
        [SerializeField] private float maxDistance = 18f;
        [SerializeField] private float thirdPersonPivotHeight = 1.65f;
        [SerializeField] private float gunnerLocalHeight = 0.72f;
        [SerializeField] private float gunnerLocalForward = 0.65f;
        [SerializeField] private float followSmoothTime = 0.02f;
        [SerializeField] private float modeBlendSpeed = 9f;
        [SerializeField] private float freeLookReturnSpeed = 12f;

        [Header("Aim Sensitivity & Pitch (positive = UP)")]
        [SerializeField] private float mouseSensitivity = 0.14f;
        [SerializeField] private float zoomSensitivity = 1.0f;
        [SerializeField] private float minCameraPitchDeg = -25f;
        [SerializeField] private float maxCameraPitchDeg = 40f;

        [Header("Collision Avoidance")]
        [SerializeField] private LayerMask collisionMask = (1 << 8) | (1 << 9);
        [SerializeField] private LayerMask aimRayMask = (1 << 8) | (1 << 9) | (1 << 10);
        [SerializeField] private float collisionRadius = 0.35f;
        [SerializeField] private float collisionPadding = 0.25f;
        [SerializeField] private float minTerrainClearance = 0.6f;
        [SerializeField] private bool clampToArenaBounds = true;
        [SerializeField] private Vector2 arenaBoundsMin = new Vector2(-250f, -250f);
        [SerializeField] private Vector2 arenaBoundsMax = new Vector2(250f, 250f);
        [SerializeField] private float arenaPadding = 1.0f;

        [Header("Cursor")]
        [SerializeField] private bool manageCursorState = true;

        [Header("Third-Person Aim Convergence (Opt-In)")]
        [SerializeField] private bool useAimPointConvergence;
        [SerializeField] private float minConvergenceDistanceM = 8.0f;
        [SerializeField] private float defaultAimPitchDeg;

        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];
        private Collider[] _ignoredColliders;
        private Camera _camera;

        private TrackedAimViewMode _viewMode = TrackedAimViewMode.ThirdPerson;
        private float _modeBlend; // 0 = third person, 1 = gunner
        private float _cameraYawDeg;
        private float _cameraPitchDeg;
        private float _desiredAimYawDeg;
        private float _desiredAimPitchDeg;
        private float _distance;
        private float _effectiveDistance;
        private bool _isFreeLooking;
        private bool _returningFromFreeLook;
        private bool _externalControlActive;
        private bool _lastInputActive;
        private Vector3 _smoothedPivot;
        private Vector3 _pivotVel;
        private bool _pivotInit;

        public Camera CameraComponent => _camera;
        public TrackedAimViewMode ViewMode => _viewMode;
        public bool IsFreeLooking => _isFreeLooking;
        public bool IsReturningFromFreeLook => _returningFromFreeLook;
        public float CameraYawDeg => _cameraYawDeg;
        public float CameraPitchDeg => _cameraPitchDeg;
        public float DesiredAimYawDeg => _desiredAimYawDeg;
        public float DesiredAimPitchDeg => _desiredAimPitchDeg;
        public float Distance => _distance;
        public float ModeBlend => _modeBlend;
        public bool ExternalControlActive => _externalControlActive;
        public Vector3 DesiredAimWorldPoint { get; private set; }
        public bool DesiredAimHitSomething { get; private set; }
        public LayerMask AimRayMask => aimRayMask;
        public bool UseAimPointConvergence => useAimPointConvergence;
        public float MinConvergenceDistanceM => minConvergenceDistanceM;

        public void ConfigureAimConvergence(bool enabled, float minDistanceM = 8.0f, float defaultPitchDeg = 0f)
        {
            useAimPointConvergence = enabled;
            minConvergenceDistanceM = Mathf.Max(2.0f, minDistanceM);
            defaultAimPitchDeg = Mathf.Clamp(defaultPitchDeg, minCameraPitchDeg, maxCameraPitchDeg);
            UpdateDesiredAimWorldPoint();
        }

        /// <summary>
        /// Pure convergence solver mapping a camera's desired world aim point into turret/barrel
        /// world yaw and pitch angles (positive pitch = UP). Prevents third-person parallel-ray
        /// misses while falling back cleanly if the hit point is too close or behind the barrel.
        /// </summary>
        public static void ResolveConvergedAngles(
            float parallelYawDeg,
            float parallelPitchDeg,
            Vector3 desiredWorldPoint,
            bool desiredHitSomething,
            Vector3 barrelPivotWorldPos,
            float minConvergenceDistM,
            out float outYawDeg,
            out float outPitchDeg)
        {
            outYawDeg = Mathf.Repeat(parallelYawDeg, 360f);
            outPitchDeg = parallelPitchDeg;

            Vector3 toTarget = desiredWorldPoint - barrelPivotWorldPos;
            float dist = toTarget.magnitude;
            if (dist < 0.001f) return;

            if (desiredHitSomething && dist < minConvergenceDistM)
            {
                return;
            }

            Vector3 camDir = TurretAimSimulator.DirectionFromWorldAngles(parallelYawDeg, parallelPitchDeg);
            if (Vector3.Dot(camDir, toTarget / dist) < 0.15f)
            {
                return;
            }

            float horiz = Mathf.Sqrt(toTarget.x * toTarget.x + toTarget.z * toTarget.z);
            if (horiz < 0.0001f) return;

            outYawDeg = Mathf.Repeat(Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg, 360f);
            outPitchDeg = Mathf.Atan2(toTarget.y, horiz) * Mathf.Rad2Deg;
        }

        public void ResolveTurretAimAngles(Vector3 barrelPivotWorldPos, out float yawDeg, out float pitchDeg)
        {
            if (!useAimPointConvergence)
            {
                yawDeg = _desiredAimYawDeg;
                pitchDeg = _desiredAimPitchDeg;
                return;
            }

            ResolveConvergedAngles(
                _desiredAimYawDeg,
                _desiredAimPitchDeg,
                DesiredAimWorldPoint,
                DesiredAimHitSomething,
                barrelPivotWorldPos,
                minConvergenceDistanceM,
                out yawDeg,
                out pitchDeg);
        }

        public void Configure(
            Transform target,
            Transform turret,
            PlayerInputReader reader,
            Transform ignoreRoot,
            Terrain terrain,
            LayerMask collMask,
            LayerMask rayMask,
            Vector2 boundsMin,
            Vector2 boundsMax,
            bool shouldManageCursor = true)
        {
            cameraTarget = target;
            turretPivot = turret;
            inputReader = reader;
            ignoredCollisionRoot = ignoreRoot;
            terrainForClearance = terrain;
            collisionMask = collMask;
            aimRayMask = rayMask;
            arenaBoundsMin = boundsMin;
            arenaBoundsMax = boundsMax;
            manageCursorState = shouldManageCursor;
            if (_camera == null) _camera = GetComponent<Camera>();
            CacheIgnoredColliders();
            ResetView(target != null ? target.eulerAngles.y : 0f, defaultAimPitchDeg);
        }

        public void BindVehicle(Transform target, Transform turret, Transform ignoreRoot)
        {
            cameraTarget = target;
            turretPivot = turret;
            ignoredCollisionRoot = ignoreRoot;
            CacheIgnoredColliders();
            _pivotInit = false;
            if (target != null)
            {
                _smoothedPivot = target.position;
                _pivotInit = true;
                ResetView(target.eulerAngles.y, defaultAimPitchDeg);
            }
        }

        public void ClearTarget()
        {
            cameraTarget = null;
            turretPivot = null;
            ignoredCollisionRoot = null;
            _ignoredColliders = null;
            _pivotInit = false;
            _isFreeLooking = false;
            _returningFromFreeLook = false;
            _lastInputActive = false;
            ApplyCursorState(false);
        }

        public void ResetView(float initialYawDeg, float initialPitchDeg = 0f)
        {
            _cameraYawDeg = Mathf.Repeat(initialYawDeg, 360f);
            _cameraPitchDeg = Mathf.Clamp(initialPitchDeg, minCameraPitchDeg, maxCameraPitchDeg);
            _desiredAimYawDeg = _cameraYawDeg;
            _desiredAimPitchDeg = _cameraPitchDeg;
            _distance = Mathf.Clamp(defaultDistance, minDistance, maxDistance);
            _effectiveDistance = _distance;
            _isFreeLooking = false;
            _returningFromFreeLook = false;
            _viewMode = TrackedAimViewMode.ThirdPerson;
            _modeBlend = 0f;
            _pivotVel = Vector3.zero;
            if (cameraTarget != null)
            {
                _smoothedPivot = cameraTarget.position;
                _pivotInit = true;
            }
            ApplyCameraTransform(0f, immediate: true);
            UpdateDesiredAimWorldPoint();
        }

        public void SetExternalControl(bool active)
        {
            _externalControlActive = active;
        }

        private float _kickPitchDeg;
        private float _kickBackM;
        private float _kickRecoverSec = 0.28f;
        private float _kickElapsed = -1f;
        private CameraShakeMode _shakeMode = CameraShakeMode.Full;
        public CameraShakeMode ShakeMode => _shakeMode;
        public float CurrentCameraKickPitchDeg { get; private set; }
        public float CurrentCameraKickBackM { get; private set; }

        public void SetShakeMode(CameraShakeMode mode)
        {
            _shakeMode = mode;
            if (mode == CameraShakeMode.Off)
            {
                ClearFiringCameraKick();
            }
        }

        /// <summary>
        /// Strictly presentation-only firing camera kick. Never modifies desired aim angles or world convergence.
        /// </summary>
        public void AddFiringCameraKick(float pitchDeg = 0.65f, float kickBackM = 0.14f, float recoverSec = 0.28f)
        {
            float scale = _shakeMode == CameraShakeMode.Off ? 0f : (_shakeMode == CameraShakeMode.Reduced ? 0.40f : 1.0f);
            if (scale <= 0f)
            {
                ClearFiringCameraKick();
                return;
            }
            _kickPitchDeg = Mathf.Clamp(pitchDeg * scale, 0f, 1.5f);
            _kickBackM = Mathf.Clamp(kickBackM * scale, 0f, 0.30f);
            _kickRecoverSec = Mathf.Max(0.05f, recoverSec);
            _kickElapsed = 0f;
        }

        public void ClearFiringCameraKick()
        {
            _kickElapsed = -1f;
            CurrentCameraKickPitchDeg = 0f;
            CurrentCameraKickBackM = 0f;
        }

        public void ApplyFramingOffsets(
            float pivotHeight,
            float defaultDist,
            float minDist,
            float maxDist,
            float gunnerHeight,
            float gunnerForward)
        {
            thirdPersonPivotHeight = pivotHeight;
            minDistance = Mathf.Max(2f, minDist);
            maxDistance = Mathf.Max(minDistance + 1f, maxDist);
            defaultDistance = Mathf.Clamp(defaultDist, minDistance, maxDistance);
            _distance = defaultDistance;
            _effectiveDistance = defaultDistance;
            gunnerLocalHeight = gunnerHeight;
            gunnerLocalForward = gunnerForward;
        }

        public void ToggleViewMode()
        {
            _viewMode = _viewMode == TrackedAimViewMode.ThirdPerson
                ? TrackedAimViewMode.Gunner
                : TrackedAimViewMode.ThirdPerson;
        }

        public void SetViewMode(TrackedAimViewMode mode)
        {
            _viewMode = mode;
        }

        public void SetFreeLookState(bool active)
        {
            if (active && !_isFreeLooking)
            {
                _isFreeLooking = true;
                _returningFromFreeLook = false;
            }
            else if (!active && _isFreeLooking)
            {
                _isFreeLooking = false;
                _returningFromFreeLook = true;
            }
        }

        public void ApplyLookDelta(Vector2 delta)
        {
            if (delta.sqrMagnitude <= 0f) return;

            _cameraYawDeg = Mathf.Repeat(_cameraYawDeg + delta.x * mouseSensitivity, 360f);
            // Moving mouse UP (+delta.y) raises look/aim pitch (+deg).
            _cameraPitchDeg = Mathf.Clamp(_cameraPitchDeg + delta.y * mouseSensitivity, minCameraPitchDeg, maxCameraPitchDeg);

            if (!_isFreeLooking)
            {
                _returningFromFreeLook = false;
                _desiredAimYawDeg = _cameraYawDeg;
                _desiredAimPitchDeg = _cameraPitchDeg;
            }
        }

        public void SetDesiredAimDirect(float worldYawDeg, float worldPitchDeg)
        {
            _desiredAimYawDeg = Mathf.Repeat(worldYawDeg, 360f);
            _desiredAimPitchDeg = Mathf.Clamp(worldPitchDeg, minCameraPitchDeg, maxCameraPitchDeg);
            if (!_isFreeLooking)
            {
                _cameraYawDeg = _desiredAimYawDeg;
                _cameraPitchDeg = _desiredAimPitchDeg;
            }
            ApplyCameraTransform(0f, immediate: true);
            UpdateDesiredAimWorldPoint();
        }

        public void ApplyZoomDelta(float zoomDelta)
        {
            _distance = Mathf.Clamp(_distance - zoomDelta * zoomSensitivity, minDistance, maxDistance);
        }

        public void SetDistanceDirect(float dist)
        {
            _distance = Mathf.Clamp(dist, minDistance, maxDistance);
            _effectiveDistance = _distance;
        }

        /// <summary>Sets desired camera zoom distance without snapping _effectiveDistance (smooth zoom).</summary>
        public void SetTargetDistance(float dist)
        {
            _distance = Mathf.Clamp(dist, minDistance, maxDistance);
        }

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            _distance = Mathf.Clamp(defaultDistance, minDistance, maxDistance);
            _effectiveDistance = _distance;
            if (terrainForClearance == null) terrainForClearance = Terrain.activeTerrain;
            CacheIgnoredColliders();
        }

        private void OnDisable()
        {
            if (manageCursorState && !Application.isBatchMode)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;

            if (!_externalControlActive && inputReader != null)
            {
                bool active = inputReader.IsInputActive && cameraTarget != null;
                if (active != _lastInputActive)
                {
                    ApplyCursorState(active);
                    if (!active && _isFreeLooking)
                    {
                        SetFreeLookState(false);
                    }
                    _lastInputActive = active;
                }

                if (active)
                {
                    Keyboard kb = Keyboard.current;
                    if (kb != null && (kb.leftShiftKey.wasPressedThisFrame || kb.rightShiftKey.wasPressedThisFrame))
                    {
                        ToggleViewMode();
                    }

                    bool rmbHeld = Mouse.current != null && Mouse.current.rightButton.isPressed;
                    if (rmbHeld != _isFreeLooking)
                    {
                        SetFreeLookState(rmbHeld);
                    }

                    Vector2 look = inputReader.ConsumeLookDelta();
                    float zoom = inputReader.ConsumeZoomDelta();
                    if (look.sqrMagnitude > 0f) ApplyLookDelta(look);
                    if (!Mathf.Approximately(zoom, 0f)) ApplyZoomDelta(zoom);
                }
            }

            if (_returningFromFreeLook)
            {
                float blend = 1f - Mathf.Exp(-freeLookReturnSpeed * dt);
                _cameraYawDeg = Mathf.LerpAngle(_cameraYawDeg, _desiredAimYawDeg, blend);
                _cameraPitchDeg = Mathf.Lerp(_cameraPitchDeg, _desiredAimPitchDeg, blend);
                if (Mathf.Abs(Mathf.DeltaAngle(_cameraYawDeg, _desiredAimYawDeg)) < 0.15f &&
                    Mathf.Abs(_cameraPitchDeg - _desiredAimPitchDeg) < 0.15f)
                {
                    _cameraYawDeg = _desiredAimYawDeg;
                    _cameraPitchDeg = _desiredAimPitchDeg;
                    _returningFromFreeLook = false;
                }
            }

            float targetBlend = _viewMode == TrackedAimViewMode.Gunner ? 1f : 0f;
            _modeBlend = Mathf.MoveTowards(_modeBlend, targetBlend, modeBlendSpeed * dt);

            ApplyCameraTransform(dt, immediate: false);
            UpdateDesiredAimWorldPoint();
        }

        private void ApplyCameraTransform(float dt, bool immediate)
        {
            if (cameraTarget == null)
            {
                return;
            }

            if (immediate || !_pivotInit || followSmoothTime <= 0.0001f || _modeBlend > 0.85f)
            {
                _smoothedPivot = cameraTarget.position;
                _pivotVel = Vector3.zero;
                _pivotInit = true;
            }
            else
            {
                _smoothedPivot = Vector3.SmoothDamp(_smoothedPivot, cameraTarget.position, ref _pivotVel, followSmoothTime, Mathf.Infinity, Mathf.Max(0.0001f, dt));
            }

            // Presentation-only firing camera kick decay (never alters desired aim angles).
            if (_kickElapsed >= 0f && !immediate)
            {
                _kickElapsed += Mathf.Max(0f, dt);
                if (_kickElapsed >= _kickRecoverSec)
                {
                    ClearFiringCameraKick();
                }
                else
                {
                    float t = 1f - Mathf.Clamp01(_kickElapsed / _kickRecoverSec);
                    float eased = t * t;
                    CurrentCameraKickPitchDeg = _kickPitchDeg * eased;
                    CurrentCameraKickBackM = _kickBackM * eased;
                }
            }

            // Unity Euler: positive pitch around +X looks DOWN, so invert cameraPitchDeg (positive = UP).
            Quaternion camRot = Quaternion.Euler(-(_cameraPitchDeg + CurrentCameraKickPitchDeg), _cameraYawDeg, 0f);
            Vector3 tpPivot = _smoothedPivot + Vector3.up * (thirdPersonPivotHeight - 1.15f);
            Vector3 backDir = camRot * Vector3.back;
            float allowedDist = ComputeCollisionAllowedDistance(tpPivot, backDir, _distance + CurrentCameraKickBackM);
            if (immediate)
            {
                _effectiveDistance = allowedDist;
            }
            else
            {
                // Fast pull-in prevents clipping behind walls/poles; smoother ease-out gives stable cinematic recovery.
                float rate = allowedDist < _effectiveDistance ? 22f : 8f;
                _effectiveDistance = Mathf.Lerp(_effectiveDistance, allowedDist, 1f - Mathf.Exp(-rate * dt));
                if (allowedDist < _effectiveDistance - 0.8f) _effectiveDistance = allowedDist;
            }
            Vector3 tpPos = tpPivot + backDir * _effectiveDistance;

            Vector3 gunnerPos = turretPivot != null
                ? turretPivot.position + turretPivot.up * gunnerLocalHeight + (camRot * Vector3.forward) * gunnerLocalForward
                : tpPivot + Vector3.up * 0.5f;

            Vector3 finalPos = Vector3.Lerp(tpPos, gunnerPos, _modeBlend);
            if (clampToArenaBounds)
            {
                finalPos.x = Mathf.Clamp(finalPos.x, arenaBoundsMin.x + arenaPadding, arenaBoundsMax.x - arenaPadding);
                finalPos.z = Mathf.Clamp(finalPos.z, arenaBoundsMin.y + arenaPadding, arenaBoundsMax.y - arenaPadding);
            }

            if (terrainForClearance != null && terrainForClearance.terrainData != null)
            {
                float surfaceY = terrainForClearance.SampleHeight(finalPos) + terrainForClearance.transform.position.y;
                if (finalPos.y < surfaceY + minTerrainClearance)
                {
                    finalPos.y = surfaceY + minTerrainClearance;
                }
            }

            transform.SetPositionAndRotation(finalPos, camRot);
            if (_camera != null)
            {
                _camera.fieldOfView = Mathf.Lerp(thirdPersonFov, gunnerFov, _modeBlend);
            }
        }

        public void ForceRefreshTransform()
        {
            ApplyCameraTransform(0f, immediate: true);
            UpdateDesiredAimWorldPoint();
        }

        private void UpdateDesiredAimWorldPoint()
        {
            // Preserve the locked world aim point during RMB free-look so orbiting the camera
            // never drags the converged turret target across nearby terrain/obstacles.
            if (_isFreeLooking && DesiredAimWorldPoint != Vector3.zero)
            {
                return;
            }

            Vector3 origin = transform.position;
            Vector3 dir = TurretAimSimulator.DirectionFromWorldAngles(_desiredAimYawDeg, _desiredAimPitchDeg);
            const float maxRange = WeaponProfile.DefaultMaxRangeM;
            float bestDist = maxRange;
            bool hitAny = false;

            int hits = Physics.RaycastNonAlloc(origin, dir, _hitBuffer, maxRange, aimRayMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                RaycastHit h = _hitBuffer[i];
                if (h.collider == null || IsIgnoredCollider(h.collider)) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    hitAny = true;
                }
            }

            DesiredAimHitSomething = hitAny;
            DesiredAimWorldPoint = origin + dir * bestDist;
        }

        private float ComputeCollisionAllowedDistance(Vector3 pivot, Vector3 dir, float desiredDist)
        {
            float closest = desiredDist;
            float castRadius = Mathf.Max(0.48f, collisionRadius);
            int sHits = Physics.SphereCastNonAlloc(pivot, castRadius, dir, _hitBuffer, closest, collisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < sHits; i++)
            {
                RaycastHit h = _hitBuffer[i];
                if (h.collider == null || IsIgnoredCollider(h.collider)) continue;
                if (h.distance < closest) closest = h.distance;
            }

            int rHits = Physics.RaycastNonAlloc(pivot, dir, _hitBuffer, closest, collisionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < rHits; i++)
            {
                RaycastHit h = _hitBuffer[i];
                if (h.collider == null || IsIgnoredCollider(h.collider)) continue;
                if (h.distance < closest) closest = h.distance;
            }

            return closest < desiredDist ? Mathf.Max(0.4f, closest - collisionPadding) : desiredDist;
        }

        private void CacheIgnoredColliders()
        {
            _ignoredColliders = ignoredCollisionRoot != null
                ? ignoredCollisionRoot.GetComponentsInChildren<Collider>(true)
                : null;
        }

        private bool IsIgnoredCollider(Collider col)
        {
            if (col == null || _ignoredColliders == null) return false;
            for (int i = 0; i < _ignoredColliders.Length; i++)
            {
                if (_ignoredColliders[i] == col) return true;
            }
            return false;
        }

        private void ApplyCursorState(bool active)
        {
            if (!manageCursorState || Application.isBatchMode) return;
            Cursor.lockState = active ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !active;
        }
    }
}
