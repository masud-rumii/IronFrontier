using IronFrontier.Input;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Independent third-person orbit, follow, and zoom camera with optional backward-compatible
    /// collision avoidance (enabled in EnvironmentTest, disabled by default in FoundationTest).
    /// Never rotates or moves the target transform. Mouse delta and scroll wheel are not
    /// multiplied by Time.deltaTime. Avoids per-frame heap allocations.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class ThirdPersonOrbitCamera : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private Transform cameraTarget;
        [SerializeField] private PlayerInputReader inputReader;

        [Header("Distance (metres)")]
        [SerializeField] private float defaultDistance = 8f;
        [SerializeField] private float minDistance = 4f;
        [SerializeField] private float maxDistance = 16f;

        [Header("Elevation (degrees)")]
        [SerializeField] private float defaultElevationDegrees = 25f;
        [SerializeField] private float minElevationDegrees = 10f;
        [SerializeField] private float maxElevationDegrees = 75f;

        [Header("Optics & Follow")]
        [SerializeField] private float fieldOfView = 60f;
        [SerializeField] private float followSmoothTime = 0.15f;

        [Header("Collision Avoidance (optional, IF-003)")]
        [SerializeField] private bool enableCollisionAvoidance;
        [SerializeField] private LayerMask collisionMask = ~0;
        [SerializeField] [Min(0.05f)] private float collisionRadius = 0.35f;
        [SerializeField] [Min(0f)] private float collisionPadding = 0.25f;
        [SerializeField] [Min(0.15f)] private float preferredMinCollisionDistance = 1.5f;
        [SerializeField] [Min(0f)] private float collisionRecoverySmoothTime = 0.12f;
        [SerializeField] private Transform ignoredCollisionRoot;
        [SerializeField] private Terrain terrainForClearance;
        [SerializeField] [Min(0.1f)] private float minTerrainClearance = 0.6f;
        [SerializeField] [Min(0.1f)] private float minPivotTerrainClearance = 0.5f;
        [SerializeField] private bool clampToArenaBounds;
        [SerializeField] private Vector2 arenaBoundsMin = Vector2.zero;
        [SerializeField] private Vector2 arenaBoundsMax = new Vector2(256f, 256f);
        [SerializeField] [Min(0f)] private float arenaBoundaryPadding = 1.0f;

        [Header("Sensitivity")]
        [SerializeField] private float mouseSensitivity = 0.15f;
        [SerializeField] private float zoomSensitivity = 1.0f;

        [Header("Cursor")]
        [SerializeField] private bool manageCursorState = true;

        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];
        private readonly Collider[] _overlapBuffer = new Collider[8];
        private Collider[] _ignoredColliders;

        private Camera _camera;
        private float _yawDegrees;
        private float _elevationDegrees;
        private float _distance;
        private float _effectiveDistance;
        private float _collisionRecoveryVelocity;
        private bool _isCollisionObstructed;
        private bool _externalControlActive;
        private Vector3 _smoothedPivot;
        private Vector3 _pivotVelocity;
        private bool _pivotInitialized;
        private bool _lastInputActive;

        public float YawDegrees => _yawDegrees;
        public float ElevationDegrees => _elevationDegrees;
        public float Distance => _distance;
        public float EffectiveDistance => _effectiveDistance;
        public bool IsCollisionObstructed => _isCollisionObstructed;
        public bool EnableCollisionAvoidance => enableCollisionAvoidance;
        public float CollisionRadius => collisionRadius;
        public float CollisionPadding => collisionPadding;
        public float PreferredMinCollisionDistance => preferredMinCollisionDistance;
        public Terrain TerrainForClearance => terrainForClearance;
        public bool ClampToArenaBounds => clampToArenaBounds;
        public float MinTerrainClearance => minTerrainClearance;
        public float MinPivotTerrainClearance => minPivotTerrainClearance;
        public float ArenaBoundaryPadding => arenaBoundaryPadding;
        public float MinDistance => minDistance;
        public float MaxDistance => maxDistance;
        public float MinElevationDegrees => minElevationDegrees;
        public float MaxElevationDegrees => maxElevationDegrees;
        public float DefaultDistance => defaultDistance;
        public float DefaultElevationDegrees => defaultElevationDegrees;
        public float FieldOfView => fieldOfView;
        public float FollowSmoothTime => followSmoothTime;

        public void Configure(Transform target, PlayerInputReader reader, bool shouldManageCursor = true)
        {
            cameraTarget = target;
            inputReader = reader;
            manageCursorState = shouldManageCursor;
            ValidateConfiguration();
            CacheIgnoredColliders();
            ResetView();
        }

        public void ConfigureCollisionAvoidance(
            bool enabledState,
            LayerMask mask,
            Transform ignoreRoot,
            float radius = 0.35f,
            float padding = 0.25f,
            float preferredMinDist = 1.5f,
            float recoverySmoothTime = 0.12f)
        {
            enableCollisionAvoidance = enabledState;
            collisionMask = mask;
            ignoredCollisionRoot = ignoreRoot;
            collisionRadius = radius;
            collisionPadding = padding;
            preferredMinCollisionDistance = preferredMinDist;
            collisionRecoverySmoothTime = recoverySmoothTime;
            if (enableCollisionAvoidance && terrainForClearance == null)
            {
                terrainForClearance = Terrain.activeTerrain;
            }

            ValidateConfiguration();
            CacheIgnoredColliders();
            _effectiveDistance = _distance;
            _collisionRecoveryVelocity = 0f;
            ApplyCameraTransform(immediateCollisionRecovery: true);
        }

        public void ConfigureTerrainAndBounds(
            Terrain terrain,
            bool clampBounds,
            Vector2 boundsMin,
            Vector2 boundsMax,
            float boundaryPadding = 1.0f,
            float terrainClearance = 0.6f,
            float pivotClearance = 0.5f)
        {
            terrainForClearance = terrain;
            clampToArenaBounds = clampBounds;
            arenaBoundsMin = boundsMin;
            arenaBoundsMax = boundsMax;
            arenaBoundaryPadding = boundaryPadding;
            minTerrainClearance = terrainClearance;
            minPivotTerrainClearance = pivotClearance;
            ValidateConfiguration();
            ApplyCameraTransform(immediateCollisionRecovery: true);
        }

        public void SetExternalControl(bool active)
        {
            _externalControlActive = active;
        }

        public void SetFollowSmoothTime(float smoothTime)
        {
            followSmoothTime = Mathf.Max(0f, smoothTime);
        }

        public void SetPoseDirect(float yawDegrees, float elevationDegrees, float distance)
        {
            _yawDegrees = NormalizeYaw(yawDegrees);
            _elevationDegrees = ClampElevation(elevationDegrees, minElevationDegrees, maxElevationDegrees);
            _distance = ClampDistance(distance, minDistance, maxDistance);
        }

        public void ResetView()
        {
            ValidateConfiguration();
            _yawDegrees = 0f;
            _elevationDegrees = ClampElevation(defaultElevationDegrees, minElevationDegrees, maxElevationDegrees);
            _distance = ClampDistance(defaultDistance, minDistance, maxDistance);
            _effectiveDistance = _distance;
            _collisionRecoveryVelocity = 0f;
            _isCollisionObstructed = false;
            _pivotVelocity = Vector3.zero;

            if (cameraTarget != null)
            {
                _smoothedPivot = cameraTarget.position;
                _pivotInitialized = true;
            }
            else
            {
                _pivotInitialized = false;
            }

            ApplyCameraTransform(immediateCollisionRecovery: true);
        }

        public void ApplyOrbitInput(Vector2 lookDelta)
        {
            _yawDegrees = NormalizeYaw(_yawDegrees + lookDelta.x * mouseSensitivity);
            _elevationDegrees = ClampElevation(
                _elevationDegrees - lookDelta.y * mouseSensitivity,
                minElevationDegrees,
                maxElevationDegrees);
        }

        public void ApplyZoomInput(float zoomDelta)
        {
            _distance = ClampDistance(
                _distance - zoomDelta * zoomSensitivity,
                minDistance,
                maxDistance);
        }

        public static float ClampDistance(float value, float min, float max)
        {
            return Mathf.Clamp(value, min, max);
        }

        public static float ClampElevation(float value, float min, float max)
        {
            return Mathf.Clamp(value, min, max);
        }

        public static float NormalizeYaw(float yaw)
        {
            return Mathf.Repeat(yaw, 360f);
        }

        public void ValidateConfiguration()
        {
            minDistance = Mathf.Max(0.5f, minDistance);
            maxDistance = Mathf.Max(minDistance, maxDistance);
            defaultDistance = ClampDistance(defaultDistance, minDistance, maxDistance);

            minElevationDegrees = Mathf.Clamp(minElevationDegrees, -89f, 89f);
            maxElevationDegrees = Mathf.Clamp(maxElevationDegrees, minElevationDegrees, 89f);
            defaultElevationDegrees = ClampElevation(defaultElevationDegrees, minElevationDegrees, maxElevationDegrees);

            fieldOfView = Mathf.Clamp(fieldOfView, 20f, 120f);
            followSmoothTime = Mathf.Max(0f, followSmoothTime);
            mouseSensitivity = Mathf.Max(0.001f, mouseSensitivity);
            zoomSensitivity = Mathf.Max(0.001f, zoomSensitivity);

            collisionRadius = Mathf.Max(0.05f, collisionRadius);
            collisionPadding = Mathf.Max(0f, collisionPadding);
            preferredMinCollisionDistance = Mathf.Max(0.15f, preferredMinCollisionDistance);
            collisionRecoverySmoothTime = Mathf.Max(0f, collisionRecoverySmoothTime);
            minTerrainClearance = Mathf.Max(0.1f, minTerrainClearance);
            minPivotTerrainClearance = Mathf.Max(0.1f, minPivotTerrainClearance);
            arenaBoundaryPadding = Mathf.Max(0f, arenaBoundaryPadding);
            if (arenaBoundsMax.x < arenaBoundsMin.x + arenaBoundaryPadding * 2f)
            {
                arenaBoundsMax.x = arenaBoundsMin.x + arenaBoundaryPadding * 2f + 1f;
            }

            if (arenaBoundsMax.y < arenaBoundsMin.y + arenaBoundaryPadding * 2f)
            {
                arenaBoundsMax.y = arenaBoundsMin.y + arenaBoundaryPadding * 2f + 1f;
            }
        }

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            if (enableCollisionAvoidance && terrainForClearance == null)
            {
                terrainForClearance = Terrain.activeTerrain;
            }

            ValidateConfiguration();
            CacheIgnoredColliders();
            if (_camera != null)
            {
                _camera.fieldOfView = fieldOfView;
            }

            ResetView();
        }

        private void OnEnable()
        {
            ApplyCursorState(inputReader != null && inputReader.IsInputActive);
        }

        private void OnDisable()
        {
            if (manageCursorState)
            {
                UnlockCursor();
            }
        }

        private void OnValidate()
        {
            ValidateConfiguration();
            if (_camera == null)
            {
                _camera = GetComponent<Camera>();
            }

            if (_camera != null)
            {
                _camera.fieldOfView = fieldOfView;
            }
        }

        private void LateUpdate()
        {
            if (!_externalControlActive && inputReader != null)
            {
                bool active = inputReader.IsInputActive;
                if (active != _lastInputActive)
                {
                    ApplyCursorState(active);
                    _lastInputActive = active;
                }

                if (active)
                {
                    Vector2 lookDelta = inputReader.ConsumeLookDelta();
                    float zoomDelta = inputReader.ConsumeZoomDelta();

                    if (lookDelta.sqrMagnitude > 0f)
                    {
                        ApplyOrbitInput(lookDelta);
                    }

                    if (!Mathf.Approximately(zoomDelta, 0f))
                    {
                        ApplyZoomInput(zoomDelta);
                    }
                }
            }

            if (cameraTarget != null)
            {
                if (!_pivotInitialized)
                {
                    _smoothedPivot = cameraTarget.position;
                    _pivotInitialized = true;
                }
                else if (followSmoothTime <= 0.0001f)
                {
                    _smoothedPivot = cameraTarget.position;
                    _pivotVelocity = Vector3.zero;
                }
                else
                {
                    _smoothedPivot = Vector3.SmoothDamp(
                        _smoothedPivot,
                        cameraTarget.position,
                        ref _pivotVelocity,
                        followSmoothTime);
                }
            }

            ApplyCameraTransform(immediateCollisionRecovery: false);
        }

        private void ApplyCameraTransform(bool immediateCollisionRecovery)
        {
            if (!_pivotInitialized && cameraTarget != null)
            {
                _smoothedPivot = cameraTarget.position;
                _pivotInitialized = true;
            }

            // Preserve the scene's configured overview pose while no target is bound (e.g. Disconnected / Connecting).
            if (!_pivotInitialized && cameraTarget == null)
            {
                return;
            }

            Vector3 pivot = _smoothedPivot;
            if (enableCollisionAvoidance && TrySampleTerrainSurfaceY(pivot, out float pivotTerrainY))
            {
                // Keep pivot above single-sided terrain so casts never originate beneath the surface.
                float minPivotY = pivotTerrainY + minPivotTerrainClearance;
                if (pivot.y < minPivotY)
                {
                    pivot.y = minPivotY;
                    _smoothedPivot.y = minPivotY;
                    if (_pivotVelocity.y < 0f)
                    {
                        _pivotVelocity.y = 0f;
                    }
                }
            }

            Quaternion orbitRotation = Quaternion.Euler(_elevationDegrees, _yawDegrees, 0f);
            Vector3 direction = orbitRotation * Vector3.back;
            float desiredDistance = _distance;
            Vector3 finalPosition;
            Quaternion finalRotation = orbitRotation;

            if (!enableCollisionAvoidance)
            {
                _isCollisionObstructed = false;
                _effectiveDistance = desiredDistance;
                _collisionRecoveryVelocity = 0f;
                finalPosition = pivot + direction * _effectiveDistance;
            }
            else
            {
                float maxAllowedDistance = ComputeCollisionAllowedDistance(pivot, direction, desiredDistance);
                _isCollisionObstructed = maxAllowedDistance < desiredDistance - 0.01f;

                if (maxAllowedDistance < _effectiveDistance || immediateCollisionRecovery)
                {
                    // Retract promptly when obstructed so the camera never clips through geometry.
                    _effectiveDistance = maxAllowedDistance;
                    _collisionRecoveryVelocity = 0f;
                }
                else if (collisionRecoverySmoothTime <= 0.0001f)
                {
                    _effectiveDistance = maxAllowedDistance;
                    _collisionRecoveryVelocity = 0f;
                }
                else
                {
                    _effectiveDistance = Mathf.SmoothDamp(
                        _effectiveDistance,
                        maxAllowedDistance,
                        ref _collisionRecoveryVelocity,
                        collisionRecoverySmoothTime);
                }

                // Revalidate the final smoothed distance so recovery can never overshoot into terrain or obstacles.
                float revalidated = ComputeCollisionAllowedDistance(pivot, direction, _effectiveDistance);
                if (revalidated < _effectiveDistance)
                {
                    _effectiveDistance = revalidated;
                    _collisionRecoveryVelocity = 0f;
                    _isCollisionObstructed = true;
                }

                finalPosition = pivot + direction * _effectiveDistance;

                // Final safety net: clamp inside arena bounds and strictly above terrain surface + near-clip clearance.
                if (clampToArenaBounds)
                {
                    float minX = arenaBoundsMin.x + arenaBoundaryPadding;
                    float maxX = arenaBoundsMax.x - arenaBoundaryPadding;
                    float minZ = arenaBoundsMin.y + arenaBoundaryPadding;
                    float maxZ = arenaBoundsMax.y - arenaBoundaryPadding;
                    float clampedX = Mathf.Clamp(finalPosition.x, minX, maxX);
                    float clampedZ = Mathf.Clamp(finalPosition.z, minZ, maxZ);
                    if (!Mathf.Approximately(clampedX, finalPosition.x) || !Mathf.Approximately(clampedZ, finalPosition.z))
                    {
                        finalPosition.x = clampedX;
                        finalPosition.z = clampedZ;
                        _isCollisionObstructed = true;
                    }
                }

                float requiredClearance = GetRequiredTerrainClearance();
                if (TrySampleTerrainSurfaceY(finalPosition, out float finalTerrainY))
                {
                    float minCameraY = finalTerrainY + requiredClearance;
                    if (finalPosition.y < minCameraY)
                    {
                        float targetY = minCameraY;
                        // Respect any overhead collider if lifting near an arch or roof.
                        float liftDist = targetY - finalPosition.y;
                        int upHits = Physics.RaycastNonAlloc(
                            finalPosition,
                            Vector3.up,
                            _hitBuffer,
                            liftDist + collisionPadding,
                            collisionMask,
                            QueryTriggerInteraction.Ignore);
                        for (int i = 0; i < upHits; i++)
                        {
                            RaycastHit hit = _hitBuffer[i];
                            if (IsIgnoredCollider(hit.collider))
                            {
                                continue;
                            }

                            targetY = Mathf.Min(targetY, hit.point.y - collisionPadding);
                        }

                        finalPosition.y = Mathf.Max(finalTerrainY + 0.1f, targetY);
                        _isCollisionObstructed = true;

                        Vector3 toPivot = pivot - finalPosition;
                        if (toPivot.sqrMagnitude > 0.01f)
                        {
                            finalRotation = Quaternion.LookRotation(toPivot.normalized, Vector3.up);
                        }
                    }
                }
            }

            transform.position = finalPosition;
            transform.rotation = finalRotation;
        }

        private float GetRequiredTerrainClearance()
        {
            float nearClip = _camera != null ? _camera.nearClipPlane : 0.3f;
            return Mathf.Max(minTerrainClearance, nearClip + collisionPadding);
        }

        private float ComputeCollisionAllowedDistance(Vector3 pivot, Vector3 direction, float desiredDistance)
        {
            const float absoluteFloor = 0.1f;
            float closestHit = desiredDistance;
            bool obstructed = false;

            if (clampToArenaBounds)
            {
                float boundsMaxDist = ClampDistanceToArenaBounds(pivot, direction, desiredDistance);
                if (boundsMaxDist < closestHit)
                {
                    closestHit = boundsMaxDist;
                    obstructed = true;
                }
            }

            // Sphere sweep covers camera volume against walls, terrain, corners, and overhead structures.
            int sphereHits = Physics.SphereCastNonAlloc(
                pivot,
                collisionRadius,
                direction,
                _hitBuffer,
                closestHit,
                collisionMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < sphereHits; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsIgnoredCollider(hit.collider))
                {
                    continue;
                }

                if (hit.distance < closestHit)
                {
                    closestHit = hit.distance;
                    obstructed = true;
                }
            }

            // Center ray handles initial-overlap or thin-face cases where SphereCast reports zero/misses.
            int rayHits = Physics.RaycastNonAlloc(
                pivot,
                direction,
                _hitBuffer,
                closestHit,
                collisionMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < rayHits; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsIgnoredCollider(hit.collider))
                {
                    continue;
                }

                if (hit.distance < closestHit)
                {
                    closestHit = hit.distance;
                    obstructed = true;
                }
            }

            // Detect pivot already overlapping an obstacle volume.
            int overlaps = Physics.OverlapSphereNonAlloc(
                pivot,
                collisionRadius * 0.5f,
                _overlapBuffer,
                collisionMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < overlaps; i++)
            {
                if (!IsIgnoredCollider(_overlapBuffer[i]))
                {
                    return absoluteFloor;
                }
            }

            // Sample single-sided terrain height along the ray so hollow TerrainCollider backfaces can never be penetrated.
            float terrainAllowed = closestHit;
            if (terrainForClearance != null && terrainForClearance.terrainData != null && closestHit > absoluteFloor)
            {
                float requiredClearance = GetRequiredTerrainClearance();
                const int sampleSteps = 24;
                float stepLen = closestHit / sampleSteps;
                for (int s = 1; s <= sampleSteps; s++)
                {
                    float d = s * stepLen;
                    Vector3 samplePos = pivot + direction * d;
                    if (TrySampleTerrainSurfaceY(samplePos, out float surfaceY) && samplePos.y < surfaceY + requiredClearance)
                    {
                        terrainAllowed = Mathf.Max(absoluteFloor, (s - 1) * stepLen);
                        obstructed = true;
                        break;
                    }
                }
            }

            if (!obstructed)
            {
                return desiredDistance;
            }

            // Physical clearance strictly overrides preferredMinCollisionDistance to prevent clipping.
            float clearedDistance = Mathf.Min(closestHit - collisionPadding, terrainAllowed);
            if (clearedDistance < absoluteFloor)
            {
                return absoluteFloor;
            }

            return Mathf.Min(desiredDistance, clearedDistance);
        }

        private float ClampDistanceToArenaBounds(Vector3 pivot, Vector3 direction, float maxDistance)
        {
            float minX = arenaBoundsMin.x + arenaBoundaryPadding;
            float maxX = arenaBoundsMax.x - arenaBoundaryPadding;
            float minZ = arenaBoundsMin.y + arenaBoundaryPadding;
            float maxZ = arenaBoundsMax.y - arenaBoundaryPadding;
            float allowed = maxDistance;

            if (direction.x < -0.0001f)
            {
                allowed = Mathf.Min(allowed, (minX - pivot.x) / direction.x);
            }
            else if (direction.x > 0.0001f)
            {
                allowed = Mathf.Min(allowed, (maxX - pivot.x) / direction.x);
            }

            if (direction.z < -0.0001f)
            {
                allowed = Mathf.Min(allowed, (minZ - pivot.z) / direction.z);
            }
            else if (direction.z > 0.0001f)
            {
                allowed = Mathf.Min(allowed, (maxZ - pivot.z) / direction.z);
            }

            return Mathf.Max(0.1f, allowed);
        }

        private bool TrySampleTerrainSurfaceY(Vector3 worldPos, out float surfaceY)
        {
            if (terrainForClearance == null || terrainForClearance.terrainData == null)
            {
                surfaceY = 0f;
                return false;
            }

            Vector3 terrainPos = terrainForClearance.transform.position;
            Vector3 terrainSize = terrainForClearance.terrainData.size;
            Vector3 clamped = new Vector3(
                Mathf.Clamp(worldPos.x, terrainPos.x, terrainPos.x + terrainSize.x),
                worldPos.y,
                Mathf.Clamp(worldPos.z, terrainPos.z, terrainPos.z + terrainSize.z));
            surfaceY = terrainForClearance.SampleHeight(clamped) + terrainPos.y;
            return true;
        }

        private void CacheIgnoredColliders()
        {
            _ignoredColliders = ignoredCollisionRoot != null
                ? ignoredCollisionRoot.GetComponentsInChildren<Collider>(true)
                : null;
        }

        private bool IsIgnoredCollider(Collider col)
        {
            if (col == null || _ignoredColliders == null)
            {
                return false;
            }

            for (int i = 0; i < _ignoredColliders.Length; i++)
            {
                if (_ignoredColliders[i] == col)
                {
                    return true;
                }
            }

            return false;
        }

        private void ApplyCursorState(bool active)
        {
            if (!manageCursorState || Application.isBatchMode)
            {
                return;
            }

            if (active)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            else
            {
                UnlockCursor();
            }
        }

        private static void UnlockCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
