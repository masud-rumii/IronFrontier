using IronFrontier.Input;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Temporary IF-003 kinematic heading-relative placeholder movement (W/S forward/reverse along hull
    /// heading, A/D rotate hull left/right, no strafing) with rotated-footprint collision, terrain following,
    /// surface alignment, and arena boundary clamping.
    /// NOT final tank physics: no Rigidbody, suspension, differential tracks, or turret controls.
    /// Will be replaced in Phase 2.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TerrainPlaceholderTarget : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private Transform visualModel;

        [Header("Layers")]
        [SerializeField] private LayerMask groundMask = ~0;
        [SerializeField] private LayerMask obstacleMask = 0;

        [Header("Movement & Bounds")]
        [SerializeField] [Min(0f)] private float moveSpeed = 8f;
        [SerializeField] [Min(0f)] private float reverseSpeed = 5.5f;
        [SerializeField] [Min(0f)] private float rotationSpeedDegreesPerSecond = 60f;
        [SerializeField] private Vector2 arenaMin = Vector2.zero;
        [SerializeField] private Vector2 arenaMax = new Vector2(256f, 256f);
        [SerializeField] [Min(0f)] private float boundaryMargin = 4f;

        [Header("Footprint Collision")]
        [SerializeField] [Min(0.25f)] private float footprintRadius = 1.8f;
        [SerializeField] [Min(0.25f)] private float footprintHalfWidth = 1.55f;
        [SerializeField] [Min(0.25f)] private float footprintHalfLength = 2.25f;
        [SerializeField] [Min(0.2f)] private float collisionHeight = 1.2f;
        [SerializeField] [Min(0.15f)] private float collisionBoxHalfHeight = 0.6f;
        [SerializeField] [Min(0.01f)] private float collisionSkin = 0.08f;
        [SerializeField] [Range(10f, 60f)] private float maxTraversableSlopeDegrees = 36f;
        [SerializeField] [Range(0f, 0.98f)] private float walkableNormalMinY = 0.809f;

        [Header("Ground Sampling")]
        [SerializeField] [Min(0.5f)] private float shortCastStartAbove = 2.5f;
        [SerializeField] [Min(2f)] private float shortCastDistance = 12f;
        [SerializeField] [Min(5f)] private float fallbackCastAbove = 30f;
        [SerializeField] [Min(10f)] private float fallbackCastDistance = 80f;
        [SerializeField] private float fallbackGroundY = 2.0f;
        [SerializeField] [Min(0f)] private float heightSmoothTime = 0.03f;
        [SerializeField] [Min(0f)] private float maxGroundPenetrationBeforeClamp = 0.06f;

        [Header("Visual Alignment (local child relative to hull heading)")]
        [SerializeField] private bool enableVisualTilt = true;
        [SerializeField] [Range(0f, 45f)] private float maxVisualTiltDegrees = 34f;
        [SerializeField] [Min(0.5f)] private float tiltSmoothSpeed = 10f;

        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];
        private readonly Collider[] _overlapBuffer = new Collider[8];
        private Collider[] _selfColliders;
        private float _heightVelocity;
        private float _lastValidGroundY;
        private bool _hasValidGround;
        private bool _externalControlActive;
        private bool _warnedGroundFailure;

        public float MoveSpeed => moveSpeed;
        public float ReverseSpeed => reverseSpeed;
        public float RotationSpeedDegreesPerSecond => rotationSpeedDegreesPerSecond;
        public float HeadingDegrees => transform.eulerAngles.y;
        public float FootprintRadius => footprintRadius;
        public float FootprintHalfWidth => footprintHalfWidth;
        public float FootprintHalfLength => footprintHalfLength;
        public float MaxTraversableSlopeDegrees => maxTraversableSlopeDegrees;
        public float MaxVisualTiltDegrees => maxVisualTiltDegrees;
        public float BoundaryMargin => boundaryMargin;
        public Vector2 ArenaMin => arenaMin;
        public Vector2 ArenaMax => arenaMax;
        public bool IsGrounded => _hasValidGround;
        public bool ExternalControlActive => _externalControlActive;
        public bool WarnedGroundFailure => _warnedGroundFailure;
        public Transform VisualModel => visualModel;

        public void Configure(
            PlayerInputReader reader,
            Transform visual,
            LayerMask groundLayerMask,
            LayerMask obstacleLayerMask,
            Vector2 boundsMin,
            Vector2 boundsMax,
            float margin = 4f,
            float speed = 8f)
        {
            inputReader = reader;
            visualModel = visual;
            groundMask = groundLayerMask;
            obstacleMask = obstacleLayerMask;
            arenaMin = boundsMin;
            arenaMax = boundsMax;
            boundaryMargin = Mathf.Max(footprintRadius + 0.25f, margin);
            moveSpeed = Mathf.Max(0f, speed);
            CacheSelfColliders();
            ValidateConfiguration();
        }

        public void ConfigureTraversability(
            float maxSlopeDegrees,
            float maxTiltDegrees = 34f,
            float smoothTime = 0.03f,
            float halfWidth = 1.55f,
            float halfLength = 2.25f)
        {
            maxTraversableSlopeDegrees = maxSlopeDegrees;
            maxVisualTiltDegrees = maxTiltDegrees;
            heightSmoothTime = smoothTime;
            footprintHalfWidth = halfWidth;
            footprintHalfLength = halfLength;
            ValidateConfiguration();
        }

        public void ConfigureDrive(float forwardSpeed, float backwardSpeed, float turnSpeedDegreesPerSecond)
        {
            moveSpeed = Mathf.Max(0f, forwardSpeed);
            reverseSpeed = Mathf.Max(0f, backwardSpeed);
            rotationSpeedDegreesPerSecond = Mathf.Max(0f, turnSpeedDegreesPerSecond);
            ValidateConfiguration();
        }

        public void SetHeadingDirect(float yawDegrees)
        {
            transform.rotation = Quaternion.Euler(0f, Mathf.Repeat(yawDegrees, 360f), 0f);
        }

        public void SetExternalControl(bool active)
        {
            _externalControlActive = active;
        }

        public void SnapToGroundImmediate()
        {
            Vector3 pos = transform.position;
            float yaw = transform.eulerAngles.y;
            pos = ClampToArena(pos, yaw);
            if (TrySampleGround(pos, allowFallbackCast: false, out float groundY, out Vector3 normal) ||
                TrySampleGround(pos, allowFallbackCast: true, out groundY, out normal))
            {
                pos.y = groundY;
                _lastValidGroundY = groundY;
                _hasValidGround = true;
                _heightVelocity = 0f;
                transform.position = pos;
                ApplyVisualTilt(normal, immediate: true);
            }
            else
            {
                pos.y = _hasValidGround ? _lastValidGroundY : fallbackGroundY;
                transform.position = pos;
                LogGroundFailureOnce();
            }
        }

        /// <summary>
        /// Applies one kinematic driving step: moveInput.y = throttle (W/S), moveInput.x = steering (A/D).
        /// Rotates hull around Y and translates strictly along hull forward/backward heading (no strafing).
        /// </summary>
        public void SimulateStep(Vector2 moveInput, float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return;
            }

            float steer = Mathf.Clamp(moveInput.x, -1f, 1f);
            float throttle = Mathf.Clamp(moveInput.y, -1f, 1f);
            Vector3 position = transform.position;
            float yaw = transform.eulerAngles.y;

            if (Mathf.Abs(steer) > 0.0001f && rotationSpeedDegreesPerSecond > 0.0001f)
            {
                float yawDelta = steer * rotationSpeedDegreesPerSecond * deltaTime;
                yaw = ResolveAllowedYaw(position, yaw, yawDelta);
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }

            if (Mathf.Abs(throttle) > 0.0001f)
            {
                float speed = throttle >= 0f ? moveSpeed : reverseSpeed;
                Vector3 headingForward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                Vector3 desiredDelta = headingForward * (throttle * speed * deltaTime);

                position = MoveWithObstacleSweep(position, yaw, desiredDelta);
            }

            position = ClampToArena(position, yaw);

            if (TrySampleGround(position, allowFallbackCast: false, out float groundY, out Vector3 groundNormal) ||
                TrySampleGround(position, allowFallbackCast: true, out groundY, out groundNormal))
            {
                _warnedGroundFailure = false;
                _lastValidGroundY = groundY;
                _hasValidGround = true;

                if (heightSmoothTime <= 0.0001f)
                {
                    position.y = groundY;
                    _heightVelocity = 0f;
                }
                else
                {
                    float smoothedY = Mathf.SmoothDamp(position.y, groundY, ref _heightVelocity, heightSmoothTime, Mathf.Infinity, deltaTime);
                    // Prevent sinking beneath a rising slope during fast transitions.
                    if (smoothedY < groundY - maxGroundPenetrationBeforeClamp)
                    {
                        smoothedY = groundY - maxGroundPenetrationBeforeClamp;
                        if (_heightVelocity < 0f)
                        {
                            _heightVelocity = 0f;
                        }
                    }

                    position.y = smoothedY;
                }

                transform.position = position;
                ApplyVisualTilt(groundNormal, immediate: false, deltaTime: deltaTime);
            }
            else
            {
                LogGroundFailureOnce();
                position.y = _hasValidGround ? _lastValidGroundY : fallbackGroundY;
                _heightVelocity = 0f;
                transform.position = position;
            }
        }

        public bool TrySampleGround(Vector3 position, bool allowFallbackCast, out float groundY, out Vector3 groundNormal)
        {
            if (!TrySampleSinglePoint(position, allowFallbackCast, out float centerY, out Vector3 centerNormal))
            {
                groundY = fallbackGroundY;
                groundNormal = Vector3.up;
                return false;
            }

            // Sample rotated placeholder footprint (center + 4 track corners) to match hull orientation.
            int validCount = 1;
            float sumY = centerY;
            Vector3 sumNormal = centerNormal;

            Quaternion yawRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            Vector3 fl = position + yawRot * new Vector3(-footprintHalfWidth, 0f, footprintHalfLength);
            Vector3 fr = position + yawRot * new Vector3(footprintHalfWidth, 0f, footprintHalfLength);
            Vector3 bl = position + yawRot * new Vector3(-footprintHalfWidth, 0f, -footprintHalfLength);
            Vector3 br = position + yawRot * new Vector3(footprintHalfWidth, 0f, -footprintHalfLength);

            const float maxCornerDelta = 2.6f;
            AccumulateCornerSample(fl, allowFallbackCast, centerY, maxCornerDelta, ref sumY, ref sumNormal, ref validCount);
            AccumulateCornerSample(fr, allowFallbackCast, centerY, maxCornerDelta, ref sumY, ref sumNormal, ref validCount);
            AccumulateCornerSample(bl, allowFallbackCast, centerY, maxCornerDelta, ref sumY, ref sumNormal, ref validCount);
            AccumulateCornerSample(br, allowFallbackCast, centerY, maxCornerDelta, ref sumY, ref sumNormal, ref validCount);

            float avgY = sumY / validCount;
            // On concave transitions, keep hull height at least near the center support so tracks do not sink below ground.
            groundY = Mathf.Max(avgY, centerY - 0.04f);
            groundNormal = sumNormal.sqrMagnitude > 0.0001f ? sumNormal.normalized : Vector3.up;
            return true;
        }

        private void AccumulateCornerSample(
            Vector3 worldPoint,
            bool allowFallbackCast,
            float centerY,
            float maxCornerDelta,
            ref float sumY,
            ref Vector3 sumNormal,
            ref int validCount)
        {
            if (!TrySampleSinglePoint(worldPoint, allowFallbackCast, out float cornerY, out Vector3 cornerNormal))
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

        private bool TrySampleSinglePoint(Vector3 position, bool allowFallbackCast, out float groundY, out Vector3 groundNormal)
        {
            float castAbove = allowFallbackCast ? fallbackCastAbove : shortCastStartAbove;
            float castDistance = allowFallbackCast ? fallbackCastDistance : shortCastDistance;
            Vector3 origin = new Vector3(position.x, position.y + castAbove, position.z);

            int hitCount = Physics.RaycastNonAlloc(
                origin,
                Vector3.down,
                _hitBuffer,
                castDistance,
                groundMask,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float bestDistance = float.MaxValue;
            groundY = fallbackGroundY;
            groundNormal = Vector3.up;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsSelfCollider(hit.collider))
                {
                    continue;
                }

                if (hit.normal.y < walkableNormalMinY)
                {
                    continue;
                }

                if (hit.distance < bestDistance)
                {
                    bestDistance = hit.distance;
                    groundY = hit.point.y;
                    groundNormal = hit.normal;
                    found = true;
                }
            }

            return found;
        }

        public void ValidateConfiguration()
        {
            moveSpeed = Mathf.Max(0f, moveSpeed);
            reverseSpeed = Mathf.Max(0f, reverseSpeed);
            rotationSpeedDegreesPerSecond = Mathf.Max(0f, rotationSpeedDegreesPerSecond);
            footprintRadius = Mathf.Max(0.25f, footprintRadius);
            footprintHalfWidth = Mathf.Max(0.25f, footprintHalfWidth);
            footprintHalfLength = Mathf.Max(0.25f, footprintHalfLength);
            collisionHeight = Mathf.Max(0.2f, collisionHeight);
            collisionBoxHalfHeight = Mathf.Max(0.15f, collisionBoxHalfHeight);
            collisionSkin = Mathf.Max(0.01f, collisionSkin);
            maxTraversableSlopeDegrees = Mathf.Clamp(maxTraversableSlopeDegrees, 10f, 60f);
            walkableNormalMinY = Mathf.Cos(maxTraversableSlopeDegrees * Mathf.Deg2Rad);
            boundaryMargin = Mathf.Max(footprintRadius + 0.25f, boundaryMargin);

            if (arenaMax.x < arenaMin.x + boundaryMargin * 2f)
            {
                arenaMax.x = arenaMin.x + boundaryMargin * 2f + 1f;
            }

            if (arenaMax.y < arenaMin.y + boundaryMargin * 2f)
            {
                arenaMax.y = arenaMin.y + boundaryMargin * 2f + 1f;
            }

            heightSmoothTime = Mathf.Max(0f, heightSmoothTime);
            maxGroundPenetrationBeforeClamp = Mathf.Max(0f, maxGroundPenetrationBeforeClamp);
            maxVisualTiltDegrees = Mathf.Clamp(maxVisualTiltDegrees, 0f, 45f);
            tiltSmoothSpeed = Mathf.Max(0.5f, tiltSmoothSpeed);
        }

        private void Awake()
        {
            CacheSelfColliders();
            ValidateConfiguration();
        }

        private void Start()
        {
            SnapToGroundImmediate();
        }

        private void OnValidate()
        {
            ValidateConfiguration();
        }

        private void Update()
        {
            if (_externalControlActive)
            {
                return;
            }

            if (inputReader == null || !inputReader.IsInputActive)
            {
                // Still maintain subtle settle/visual alignment? No: stop cleanly when paused/unfocused.
                return;
            }

            SimulateStep(inputReader.Move, Time.deltaTime);
        }

        private float ResolveAllowedYaw(Vector3 position, float currentYaw, float yawDelta)
        {
            float candidateYaw = Mathf.Repeat(currentYaw + yawDelta, 360f);
            if (!IsFootprintBlockedAt(position, candidateYaw) && IsFootprintInsideArena(position, candidateYaw))
            {
                return candidateYaw;
            }

            // Try half-step turn so rotation settles smoothly near an obstacle without overlapping.
            float halfYaw = Mathf.Repeat(currentYaw + yawDelta * 0.5f, 360f);
            if (!IsFootprintBlockedAt(position, halfYaw) && IsFootprintInsideArena(position, halfYaw))
            {
                return halfYaw;
            }

            return currentYaw;
        }

        private bool IsFootprintBlockedAt(Vector3 position, float yawDegrees)
        {
            if (obstacleMask == 0)
            {
                return false;
            }

            Vector3 boxCenter = position + Vector3.up * collisionHeight;
            Vector3 halfExtents = GetCollisionHalfExtents();
            Quaternion orientation = Quaternion.Euler(0f, yawDegrees, 0f);

            int overlapCount = Physics.OverlapBoxNonAlloc(
                boxCenter,
                halfExtents,
                _overlapBuffer,
                orientation,
                obstacleMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < overlapCount; i++)
            {
                Collider col = _overlapBuffer[i];
                if (col == null || IsSelfCollider(col) || col is TerrainCollider)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        private Vector3 GetCollisionHalfExtents()
        {
            return new Vector3(
                Mathf.Max(0.2f, footprintHalfWidth - collisionSkin),
                collisionBoxHalfHeight,
                Mathf.Max(0.2f, footprintHalfLength - collisionSkin));
        }

        private Vector3 MoveWithObstacleSweep(Vector3 startPos, float yawDegrees, Vector3 desiredDisplacement)
        {
            if (obstacleMask == 0 && groundMask == 0)
            {
                return startPos + desiredDisplacement;
            }

            Vector3 currentPos = startPos;
            Vector3 remaining = desiredDisplacement;
            Quaternion orientation = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 halfExtents = GetCollisionHalfExtents();

            // Two-pass slide handles walls, diagonal corners, and non-traversable steep slopes without tunneling.
            for (int pass = 0; pass < 2; pass++)
            {
                float dist = remaining.magnitude;
                if (dist <= 0.0001f)
                {
                    break;
                }

                Vector3 dir = remaining / dist;

                // Reject uphill moves onto terrain/ground faces steeper than maxTraversableSlopeDegrees using rotated hull edges.
                if (groundMask != 0 && IsLeadingSlopeNonTraversable(currentPos, yawDegrees, dir, dist, out Vector3 slopeNormal))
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

                if (obstacleMask == 0)
                {
                    currentPos += remaining;
                    break;
                }

                Vector3 sweepOrigin = currentPos + Vector3.up * collisionHeight;
                float sweepDist = dist + collisionSkin;

                int hitCount = Physics.BoxCastNonAlloc(
                    sweepOrigin,
                    halfExtents,
                    dir,
                    _hitBuffer,
                    orientation,
                    sweepDist,
                    obstacleMask,
                    QueryTriggerInteraction.Ignore);

                bool blocked = false;
                float closestDist = float.MaxValue;
                Vector3 blockingNormal = Vector3.zero;

                for (int i = 0; i < hitCount; i++)
                {
                    RaycastHit hit = _hitBuffer[i];
                    if (IsSelfCollider(hit.collider))
                    {
                        continue;
                    }

                    // PhysX casts return distance=0 and normal=-dir when starting overlapping TerrainCollider.
                    // Steep terrain slopes are blocked cleanly via downward raycasts in IsLeadingSlopeNonTraversable.
                    if (hit.collider is TerrainCollider)
                    {
                        continue;
                    }

                    // Treat shallow slopes as walkable ground rather than walls.
                    if (hit.normal.y >= walkableNormalMinY)
                    {
                        continue;
                    }

                    if (hit.distance < closestDist)
                    {
                        closestDist = hit.distance;
                        blockingNormal = hit.normal;
                        blocked = true;
                    }
                }

                if (!blocked)
                {
                    currentPos += remaining;
                    break;
                }

                // Initial overlap / contact guard: do not advance further into the blocking face.
                if (closestDist <= 0.0001f)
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

                float safeAdvance = Mathf.Max(0f, closestDist - collisionSkin);
                currentPos += dir * safeAdvance;

                float leftoverDist = Mathf.Max(0f, dist - safeAdvance);
                blockingNormal.y = 0f;
                if (blockingNormal.sqrMagnitude <= 0.0001f || leftoverDist <= 0.0001f)
                {
                    break;
                }

                blockingNormal.Normalize();
                Vector3 leftover = dir * leftoverDist;
                remaining = Vector3.ProjectOnPlane(leftover, blockingNormal);
                remaining.y = 0f;
            }

            return currentPos;
        }

        private bool IsLeadingSlopeNonTraversable(Vector3 currentPos, float yawDegrees, Vector3 dir, float stepDist, out Vector3 steepNormal)
        {
            steepNormal = Vector3.up;
            Quaternion yawRot = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 right = yawRot * Vector3.right;
            Vector3 forward = yawRot * Vector3.forward;
            float sign = Vector3.Dot(dir, forward) >= 0f ? 1f : -1f;
            Vector3 leadingCenter = currentPos + dir * stepDist + forward * (sign * footprintHalfLength);

            if (ProbeSteepPoint(leadingCenter, currentPos.y, out steepNormal) ||
                ProbeSteepPoint(leadingCenter + right * (footprintHalfWidth * 0.85f), currentPos.y, out steepNormal) ||
                ProbeSteepPoint(leadingCenter - right * (footprintHalfWidth * 0.85f), currentPos.y, out steepNormal))
            {
                return true;
            }

            return false;
        }

        private bool ProbeSteepPoint(Vector3 probePos, float referenceY, out Vector3 steepNormal)
        {
            steepNormal = Vector3.up;
            Vector3 origin = new Vector3(probePos.x, referenceY + shortCastStartAbove + 1.5f, probePos.z);

            int hitCount = Physics.RaycastNonAlloc(
                origin,
                Vector3.down,
                _hitBuffer,
                shortCastDistance,
                groundMask,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float bestDist = float.MaxValue;
            RaycastHit closest = default;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsSelfCollider(hit.collider))
                {
                    continue;
                }

                if (hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    closest = hit;
                    found = true;
                }
            }

            if (found && closest.normal.y < walkableNormalMinY && closest.point.y >= referenceY - 0.1f)
            {
                steepNormal = closest.normal;
                return true;
            }

            return false;
        }

        private bool IsFootprintInsideArena(Vector3 position, float yawDegrees)
        {
            GetRotatedHalfExtentsXZ(yawDegrees, out float halfX, out float halfZ);
            float padX = Mathf.Max(2.0f, halfX + 0.1f);
            float padZ = Mathf.Max(2.0f, halfZ + 0.1f);
            return position.x >= arenaMin.x + padX &&
                   position.x <= arenaMax.x - padX &&
                   position.z >= arenaMin.y + padZ &&
                   position.z <= arenaMax.y - padZ;
        }

        private Vector3 ClampToArena(Vector3 position, float yawDegrees)
        {
            GetRotatedHalfExtentsXZ(yawDegrees, out float halfX, out float halfZ);
            float marginX = Mathf.Max(boundaryMargin, halfX + 0.25f);
            float marginZ = Mathf.Max(boundaryMargin, halfZ + 0.25f);
            position.x = Mathf.Clamp(position.x, arenaMin.x + marginX, arenaMax.x - marginX);
            position.z = Mathf.Clamp(position.z, arenaMin.y + marginZ, arenaMax.y - marginZ);
            return position;
        }

        private void GetRotatedHalfExtentsXZ(float yawDegrees, out float halfX, out float halfZ)
        {
            float rad = yawDegrees * Mathf.Deg2Rad;
            float absCos = Mathf.Abs(Mathf.Cos(rad));
            float absSin = Mathf.Abs(Mathf.Sin(rad));
            halfX = footprintHalfWidth * absCos + footprintHalfLength * absSin;
            halfZ = footprintHalfWidth * absSin + footprintHalfLength * absCos;
        }

        private void ApplyVisualTilt(Vector3 groundNormal, bool immediate, float deltaTime = 0f)
        {
            if (!enableVisualTilt || visualModel == null)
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

            float clampedAngle = Mathf.Clamp(angle, -maxVisualTiltDegrees, maxVisualTiltDegrees);
            Quaternion clampedWorldTilt = Mathf.Abs(clampedAngle) > 0.01f && axis.sqrMagnitude > 0.0001f
                ? Quaternion.AngleAxis(clampedAngle, axis)
                : Quaternion.identity;

            // Convert world surface tilt into hull-local space so pitch/roll stays accurate at any hull yaw.
            Quaternion yawRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            Quaternion targetLocalRot = Quaternion.Inverse(yawRot) * clampedWorldTilt * yawRot;

            if (immediate)
            {
                visualModel.localRotation = targetLocalRot;
            }
            else
            {
                float t = 1f - Mathf.Exp(-tiltSmoothSpeed * deltaTime);
                visualModel.localRotation = Quaternion.Slerp(visualModel.localRotation, targetLocalRot, t);
            }
        }

        private void CacheSelfColliders()
        {
            _selfColliders = GetComponentsInChildren<Collider>(true);
        }

        private bool IsSelfCollider(Collider col)
        {
            if (col == null || _selfColliders == null)
            {
                return false;
            }

            for (int i = 0; i < _selfColliders.Length; i++)
            {
                if (_selfColliders[i] == col)
                {
                    return true;
                }
            }

            return false;
        }

        private void LogGroundFailureOnce()
        {
            if (_warnedGroundFailure)
            {
                return;
            }

            _warnedGroundFailure = true;
            Debug.LogWarning(
                $"[IronFrontier.Presentation] TerrainPlaceholderTarget ground query failed at {transform.position}; holding fallback height.");
        }
    }
}
