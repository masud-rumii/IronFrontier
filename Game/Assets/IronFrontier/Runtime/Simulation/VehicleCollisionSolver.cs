using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Result of resolving a requested horizontal translation against static obstacles,
    /// steep leading slopes, and dynamic authoritative vehicle footprints.
    /// </summary>
    public readonly struct VehicleMoveResult
    {
        public readonly Vector3 Position;
        public readonly bool BlockedByStatic;
        public readonly Vector3 StaticBlockingNormal;
        public readonly bool BlockedByDynamic;
        public readonly Vector3 DynamicBlockingNormal;

        public bool AnyBlocked => BlockedByStatic || BlockedByDynamic;

        public VehicleMoveResult(
            Vector3 position,
            bool blockedByStatic,
            Vector3 staticBlockingNormal,
            bool blockedByDynamic,
            Vector3 dynamicBlockingNormal)
        {
            Position = position;
            BlockedByStatic = blockedByStatic;
            StaticBlockingNormal = staticBlockingNormal;
            BlockedByDynamic = blockedByDynamic;
            DynamicBlockingNormal = dynamicBlockingNormal;
        }
    }

    /// <summary>
    /// Stateless shared static/dynamic OBB collision solver extracted from VehicleKinematicSimulator
    /// (behavior-preserving refactor) so both the frozen v0.05 kinematic reference and the Phase 2
    /// TrackedVehicleSimulator share one authoritative collision algorithm without duplication.
    /// Zero heap allocations per call.
    /// </summary>
    public static class VehicleCollisionSolver
    {
        // Strictly-decreasing overlap tolerance (0.01 mm) for escaping near-tangency skin grazes
        // without rejecting valid rotations/moves away from another vehicle's corner.
        public const float SeparationProgressEpsilon = 0.00001f;
        // Float-rounding tolerance (0.001 mm) permitting strictly parallel translation along a grazed
        // skin boundary (phys == 0) without allowing any inward approach or physical penetration.
        public const float NonWorseningEpsilon = 0.000001f;

        private static readonly float[] NormalYawFractions = { 1.0f, 0.5f };
        private static readonly float[] EscapeYawFractions = { 1.0f, 0.5f, 0.25f, 0.125f, 0.0625f };

        public static Vector3 GetCollisionHalfExtents(VehicleSimulationConfig config)
        {
            return new Vector3(
                Mathf.Max(0.2f, config.footprintHalfWidth - config.collisionSkin),
                config.collisionBoxHalfHeight,
                Mathf.Max(0.2f, config.footprintHalfLength - config.collisionSkin));
        }

        public static void GetRotatedHalfExtentsXZ(
            VehicleSimulationConfig config,
            float yawDegrees,
            out float halfX,
            out float halfZ)
        {
            float rad = yawDegrees * Mathf.Deg2Rad;
            float absCos = Mathf.Abs(Mathf.Cos(rad));
            float absSin = Mathf.Abs(Mathf.Sin(rad));
            halfX = config.footprintHalfWidth * absCos + config.footprintHalfLength * absSin;
            halfZ = config.footprintHalfWidth * absSin + config.footprintHalfLength * absCos;
        }

        public static bool IsFootprintInsideArena(
            VehicleSimulationConfig config,
            Vector3 position,
            float yawDegrees)
        {
            GetRotatedHalfExtentsXZ(config, yawDegrees, out float halfX, out float halfZ);
            float padX = Mathf.Max(2.0f, halfX + 0.1f);
            float padZ = Mathf.Max(2.0f, halfZ + 0.1f);
            return position.x >= config.arenaMin.x + padX &&
                   position.x <= config.arenaMax.x - padX &&
                   position.z >= config.arenaMin.y + padZ &&
                   position.z <= config.arenaMax.y - padZ;
        }

        public static Vector3 ClampToArena(
            VehicleSimulationConfig config,
            Vector3 position,
            float yawDegrees)
        {
            GetRotatedHalfExtentsXZ(config, yawDegrees, out float halfX, out float halfZ);
            float marginX = Mathf.Max(config.boundaryMargin, halfX + 0.25f);
            float marginZ = Mathf.Max(config.boundaryMargin, halfZ + 0.25f);
            position.x = Mathf.Clamp(position.x, config.arenaMin.x + marginX, config.arenaMax.x - marginX);
            position.z = Mathf.Clamp(position.z, config.arenaMin.y + marginZ, config.arenaMax.y - marginZ);
            return position;
        }

        public static float ResolveAllowedYaw(
            VehicleSimulationConfig config,
            IVehicleEnvironmentProbe probe,
            Vector3 position,
            float currentYaw,
            float yawDelta,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles,
            out bool wasBlocked,
            ref int queryCount)
        {
            float currentOverlap = GetDynamicOverlap(config, position, currentYaw, selfId, otherVehicles, out _);
            IStaticContactProbe contactProbe = probe as IStaticContactProbe;
            Vector3 halfExt = GetCollisionHalfExtents(config);
            float startStaticDepth = 0f;
            if (contactProbe != null)
            {
                contactProbe.TryEvaluateStaticContact(position, currentYaw, halfExt, config.collisionHeight, out startStaticDepth, out _);
            }

            // Only probe sub-half-degree increments when escaping an existing graze/contact to avoid micro-creep on flush contacts.
            float[] fractions = (currentOverlap > 0f || startStaticDepth > 0f) ? EscapeYawFractions : NormalYawFractions;

            for (int i = 0; i < fractions.Length; i++)
            {
                float candidateYaw = Mathf.Repeat(currentYaw + yawDelta * fractions[i], 360f);
                queryCount++;
                bool staticBlocked;
                if (contactProbe != null && startStaticDepth > 0f)
                {
                    staticBlocked = !contactProbe.IsStaticPoseTransitionAllowed(
                        position, currentYaw, position, candidateYaw, halfExt, config.collisionHeight,
                        allowParallelSlide: false, out _);
                }
                else
                {
                    staticBlocked = probe != null &&
                        probe.IsFootprintBlocked(position, candidateYaw, halfExt, config.collisionHeight);
                }

                if (!staticBlocked &&
                    IsFootprintInsideArena(config, position, candidateYaw) &&
                    IsDynamicPoseTransitionAllowed(config, position, currentYaw, position, candidateYaw, selfId, otherVehicles, allowParallelSlide: false, out _))
                {
                    wasBlocked = i > 0;
                    return candidateYaw;
                }
            }

            wasBlocked = true;
            return currentYaw;
        }

        /// <summary>
        /// Evaluates every neighbor individually so escaping or sliding parallel along one vehicle
        /// is never blocked merely because a second neighbor holds a larger constant skin overlap.
        /// Physical penetration (padding = 0) is never permitted to start or worsen.
        /// </summary>
        public static bool IsDynamicPoseTransitionAllowed(
            VehicleSimulationConfig config,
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

            VehicleFootprint startFp = VehicleFootprint.FromPose(selfId, startPos, startYaw, config);
            VehicleFootprint candFp = VehicleFootprint.FromPose(selfId, candidatePos, candidateYaw, config);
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
                        float penalty = candPhys + config.collisionSkin;
                        if (penalty > worstPenalty)
                        {
                            worstPenalty = penalty;
                            worstBlockingNormal = physNormal;
                        }

                        continue;
                    }
                }

                bool hasCandSkin = VehicleFootprintCollision.TryComputeOverlap(candFp, other, config.collisionSkin, out float candSkin, out Vector3 skinNormal);
                if (!hasCandSkin || candSkin <= 0f)
                {
                    continue;
                }

                bool hasStartSkin = VehicleFootprintCollision.TryComputeOverlap(startFp, other, config.collisionSkin, out float startSkin, out _);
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

        public static float GetDynamicOverlap(
            VehicleSimulationConfig config,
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

            VehicleFootprint fp = VehicleFootprint.FromPose(selfId, position, yawDegrees, config);
            return VehicleFootprintCollision.GetMaxOverlapDepth(fp, otherVehicles, selfId, config.collisionSkin, out separationNormal);
        }

        public static VehicleMoveResult MoveWithObstacleSweep(
            VehicleSimulationConfig config,
            IVehicleEnvironmentProbe probe,
            Vector3 startPos,
            float yawDegrees,
            Vector3 desiredDisplacement,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles,
            ref int queryCount)
        {
            Vector3 staticResult = MoveWithStaticObstacleSweep(
                config,
                probe,
                startPos,
                yawDegrees,
                desiredDisplacement,
                out bool staticBlocked,
                out Vector3 staticNormal,
                ref queryCount);

            if (otherVehicles == null || otherVehicles.Count == 0)
            {
                return new VehicleMoveResult(staticResult, staticBlocked, staticNormal, false, Vector3.zero);
            }

            Vector3 staticDelta = staticResult - startPos;
            Vector3 finalPos = ResolveDynamicVehicleMove(
                config,
                probe,
                startPos,
                yawDegrees,
                staticDelta,
                selfId,
                otherVehicles,
                out bool dynamicBlocked,
                out Vector3 dynamicNormal,
                ref queryCount);

            return new VehicleMoveResult(finalPos, staticBlocked, staticNormal, dynamicBlocked, dynamicNormal);
        }

        public static Vector3 MoveWithStaticObstacleSweep(
            VehicleSimulationConfig config,
            IVehicleEnvironmentProbe probe,
            Vector3 startPos,
            float yawDegrees,
            Vector3 desiredDisplacement,
            out bool wasBlocked,
            out Vector3 firstBlockingNormal,
            ref int queryCount)
        {
            wasBlocked = false;
            firstBlockingNormal = Vector3.zero;
            if (probe == null)
            {
                return startPos + desiredDisplacement;
            }

            Vector3 currentPos = startPos;
            Vector3 remaining = desiredDisplacement;
            Quaternion orientation = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 halfExtents = GetCollisionHalfExtents(config);
            float minNormalY = config.WalkableNormalMinY;
            IStaticContactProbe contactProbe = probe as IStaticContactProbe;

            // If starting in minor static corner penetration (numerical/graze overlap), resolve via exact
            // separating-contact SAT transitions instead of PhysX BoxCast (which returns hitDist=0, normal=-dir).
            if (contactProbe != null &&
                contactProbe.TryEvaluateStaticContact(currentPos, yawDegrees, halfExtents, config.collisionHeight, out float startDepth, out Vector3 startSepNormal) &&
                startDepth > 0f)
            {
                Vector3 resolved = ResolveStaticContactStep(
                    contactProbe, currentPos, yawDegrees, remaining, halfExtents, config.collisionHeight,
                    startDepth, startSepNormal, out wasBlocked, out firstBlockingNormal, ref queryCount);
                return resolved;
            }

            for (int pass = 0; pass < 2; pass++)
            {
                float dist = remaining.magnitude;
                if (dist <= 0.000001f)
                {
                    break;
                }

                Vector3 dir = remaining / dist;
                queryCount++;
                if (IsLeadingSlopeNonTraversable(config, probe, currentPos, yawDegrees, dir, dist, minNormalY, out Vector3 slopeNormal))
                {
                    wasBlocked = true;
                    slopeNormal.y = 0f;
                    if (slopeNormal.sqrMagnitude > 0.0001f)
                    {
                        slopeNormal.Normalize();
                        if (firstBlockingNormal == Vector3.zero)
                        {
                            firstBlockingNormal = slopeNormal;
                        }

                        float intoSlope = Vector3.Dot(remaining, slopeNormal);
                        if (intoSlope < 0f)
                        {
                            remaining -= slopeNormal * intoSlope;
                            continue;
                        }
                    }

                    break;
                }

                Vector3 sweepOrigin = currentPos + Vector3.up * config.collisionHeight;
                float sweepDist = dist + config.collisionSkin;
                queryCount++;
                if (!probe.SweepBox(sweepOrigin, halfExtents, dir, orientation, sweepDist, minNormalY, out float hitDist, out Vector3 blockingNormal))
                {
                    currentPos += remaining;
                    break;
                }

                // PhysX BoxCast false-zero / skin-reverse guard: when not actually overlapping, a hitDist == 0
                // (or a skin-range hit when moving strictly AWAY from the face) can block separating reverse/slide
                // motion away from a grazed corner (returning hitDist=0, normal=-dir). Preserve normal collisionSkin
                // stopping distance whenever approaching INTO an obstacle (hitDist > 0.0001f && dot(dir, n) <= 0).
                Vector3 flatHitNormal = blockingNormal;
                flatHitNormal.y = 0f;
                bool movingAwayFromHit = flatHitNormal.sqrMagnitude > 0.0001f && Vector3.Dot(dir, flatHitNormal.normalized) > 0.0001f;
                if (contactProbe != null && (hitDist <= 0.0001f || (hitDist <= config.collisionSkin + 0.0005f && movingAwayFromHit)))
                {
                    if (IsStaticSubSteppedMoveClear(contactProbe, currentPos, yawDegrees, remaining, halfExtents, config.collisionHeight, ref queryCount))
                    {
                        currentPos += remaining;
                        break;
                    }
                    // If not strictly clear across the whole step, resolve with exact SAT contact normals so partial
                    // separating movement & sliding along the true face normal work without bogus -dir locking.
                    currentPos = ResolveStaticContactStep(
                        contactProbe, currentPos, yawDegrees, remaining, halfExtents, config.collisionHeight,
                        0f, Vector3.zero, out bool satBlocked, out Vector3 satNormal, ref queryCount);
                    if (satBlocked)
                    {
                        wasBlocked = true;
                        if (firstBlockingNormal == Vector3.zero && satNormal != Vector3.zero)
                        {
                            firstBlockingNormal = satNormal;
                        }
                    }
                    break;
                }

                wasBlocked = true;
                if (hitDist <= 0.0001f)
                {
                    blockingNormal.y = 0f;
                    if (blockingNormal.sqrMagnitude > 0.0001f)
                    {
                        blockingNormal.Normalize();
                        if (firstBlockingNormal == Vector3.zero)
                        {
                            firstBlockingNormal = blockingNormal;
                        }

                        float intoWall = Vector3.Dot(remaining, blockingNormal);
                        if (intoWall < 0f)
                        {
                            remaining -= blockingNormal * intoWall;
                            continue;
                        }
                    }

                    break;
                }

                float safeAdvance = Mathf.Max(0f, hitDist - config.collisionSkin);
                currentPos += dir * safeAdvance;

                float leftoverDist = Mathf.Max(0f, dist - safeAdvance);
                blockingNormal.y = 0f;
                if (blockingNormal.sqrMagnitude <= 0.0001f || leftoverDist <= 0.0001f)
                {
                    if (blockingNormal.sqrMagnitude > 0.0001f && firstBlockingNormal == Vector3.zero)
                    {
                        firstBlockingNormal = blockingNormal.normalized;
                    }

                    break;
                }

                blockingNormal.Normalize();
                if (firstBlockingNormal == Vector3.zero)
                {
                    firstBlockingNormal = blockingNormal;
                }

                remaining = Vector3.ProjectOnPlane(dir * leftoverDist, blockingNormal);
                remaining.y = 0f;
            }

            return currentPos;
        }

        private static bool IsStaticSubSteppedMoveClear(
            IStaticContactProbe contactProbe,
            Vector3 startPos,
            float yawDegrees,
            Vector3 delta,
            Vector3 halfExtents,
            float collisionHeight,
            ref int queryCount)
        {
            float dist = delta.magnitude;
            if (dist <= 0.000001f) return true;
            const float maxSubStep = 0.12f;
            int subSteps = Mathf.Clamp(Mathf.CeilToInt(dist / maxSubStep), 1, 16);
            Vector3 stepDelta = delta / subSteps;
            Vector3 cur = startPos;
            for (int i = 0; i < subSteps; i++)
            {
                Vector3 next = cur + stepDelta;
                queryCount++;
                if (!contactProbe.IsStaticPoseTransitionAllowed(cur, yawDegrees, next, yawDegrees, halfExtents, collisionHeight, allowParallelSlide: true, out _))
                {
                    return false;
                }
                cur = next;
            }
            return true;
        }

        private static Vector3 ResolveStaticContactStep(
            IStaticContactProbe contactProbe,
            Vector3 startPos,
            float yawDegrees,
            Vector3 desiredDelta,
            Vector3 halfExtents,
            float collisionHeight,
            float startDepth,
            Vector3 startSepNormal,
            out bool wasBlocked,
            out Vector3 blockingNormal,
            ref int queryCount)
        {
            wasBlocked = false;
            blockingNormal = Vector3.zero;
            Vector3 currentPos = startPos;

            float totalDist = desiredDelta.magnitude;
            if (totalDist > 0.000001f)
            {
                const float maxSubStep = 0.12f;
                int subSteps = Mathf.Clamp(Mathf.CeilToInt(totalDist / maxSubStep), 1, 16);
                Vector3 stepDelta = desiredDelta / subSteps;

                for (int i = 0; i < subSteps; i++)
                {
                    Vector3 cand = currentPos + stepDelta;
                    queryCount++;
                    if (contactProbe.IsStaticPoseTransitionAllowed(currentPos, yawDegrees, cand, yawDegrees, halfExtents, collisionHeight, allowParallelSlide: true, out Vector3 sepN))
                    {
                        currentPos = cand;
                        continue;
                    }

                    wasBlocked = true;
                    float lo = 0f;
                    float hi = 1f;
                    for (int b = 0; b < 6; b++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        Vector3 probePos = currentPos + stepDelta * mid;
                        if (contactProbe.IsStaticPoseTransitionAllowed(currentPos, yawDegrees, probePos, yawDegrees, halfExtents, collisionHeight, allowParallelSlide: true, out _))
                        {
                            lo = mid;
                        }
                        else
                        {
                            hi = mid;
                        }
                    }

                    if (lo > 0f) currentPos += stepDelta * lo;

                    // Project remaining displacement onto the true SAT outward face normal for smooth wall sliding.
                    Vector3 remaining = stepDelta * (subSteps - i - lo);
                    sepN.y = 0f;
                    if (sepN.sqrMagnitude > 0.0001f)
                    {
                        sepN.Normalize();
                        blockingNormal = sepN;
                        Vector3 slideDelta = Vector3.ProjectOnPlane(remaining, sepN);
                        slideDelta.y = 0f;
                        if (slideDelta.sqrMagnitude > 0.000001f)
                        {
                            float slo = 0f;
                            float shi = 1f;
                            for (int b = 0; b < 6; b++)
                            {
                                float mid = (slo + shi) * 0.5f;
                                Vector3 sp = currentPos + slideDelta * mid;
                                if (contactProbe.IsStaticPoseTransitionAllowed(currentPos, yawDegrees, sp, yawDegrees, halfExtents, collisionHeight, allowParallelSlide: true, out _))
                                {
                                    slo = mid;
                                }
                                else
                                {
                                    shi = mid;
                                }
                            }
                            if (slo > 0f) currentPos += slideDelta * slo;
                        }
                    }
                    break;
                }
            }

            // Bounded deterministic depenetration ONLY if minor numerical overlap (<= 0.05m) persists and
            // moving outward does NOT worsen penetration against any other obstacle (zero teleportation).
            if (startDepth > 0f && startDepth <= 0.05f &&
                contactProbe.TryEvaluateStaticContact(currentPos, yawDegrees, halfExtents, collisionHeight, out float endDepth, out Vector3 endSepN) &&
                endDepth > 0f && endDepth <= 0.05f && endSepN.sqrMagnitude > 0.0001f)
            {
                endSepN.y = 0f;
                if (endSepN.sqrMagnitude > 0.0001f)
                {
                    endSepN.Normalize();
                    float nudgeDist = Mathf.Min(endDepth + 0.002f, 0.02f);
                    Vector3 nudged = currentPos + endSepN * nudgeDist;
                    queryCount++;
                    if (contactProbe.IsStaticPoseTransitionAllowed(currentPos, yawDegrees, nudged, yawDegrees, halfExtents, collisionHeight, allowParallelSlide: false, out _))
                    {
                        currentPos = nudged;
                    }
                }
            }

            return currentPos;
        }

        public static Vector3 ResolveDynamicVehicleMove(
            VehicleSimulationConfig config,
            IVehicleEnvironmentProbe probe,
            Vector3 startPos,
            float yawDegrees,
            Vector3 desiredDelta,
            ulong selfId,
            IReadOnlyList<VehicleFootprint> otherVehicles,
            out bool wasBlocked,
            out Vector3 blockingNormal,
            ref int queryCount)
        {
            wasBlocked = false;
            blockingNormal = Vector3.zero;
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
                queryCount++;
                if (IsDynamicPoseTransitionAllowed(config, currentPos, yawDegrees, candidatePos, yawDegrees, selfId, otherVehicles, allowParallelSlide: true, out Vector3 sepNormal))
                {
                    currentPos = candidatePos;
                    continue;
                }

                wasBlocked = true;
                // Binary-search flush along the valid partial portion (even if already grazing one neighbor while approaching another).
                float lo = 0f;
                float hi = 1f;
                for (int b = 0; b < 6; b++)
                {
                    float mid = (lo + hi) * 0.5f;
                    Vector3 probePos = currentPos + stepDelta * mid;
                    if (IsDynamicPoseTransitionAllowed(config, currentPos, yawDegrees, probePos, yawDegrees, selfId, otherVehicles, allowParallelSlide: true, out _))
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
                    blockingNormal = sepNormal;
                    Vector3 slideDelta = Vector3.ProjectOnPlane(remaining, sepNormal);
                    slideDelta.y = 0f;
                    if (slideDelta.sqrMagnitude > 0.000001f)
                    {
                        Vector3 staticSlide = MoveWithStaticObstacleSweep(config, probe, currentPos, yawDegrees, slideDelta, out _, out _, ref queryCount);
                        if (IsDynamicPoseTransitionAllowed(config, currentPos, yawDegrees, staticSlide, yawDegrees, selfId, otherVehicles, allowParallelSlide: true, out _))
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
                                if (IsDynamicPoseTransitionAllowed(config, currentPos, yawDegrees, slideProbe, yawDegrees, selfId, otherVehicles, allowParallelSlide: true, out _))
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
                                currentPos = MoveWithStaticObstacleSweep(config, probe, currentPos, yawDegrees, actualSlideDelta * slo, out _, out _, ref queryCount);
                            }
                        }
                    }
                }

                break;
            }

            return currentPos;
        }

        public static bool IsLeadingSlopeNonTraversable(
            VehicleSimulationConfig config,
            IVehicleEnvironmentProbe probe,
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
            Vector3 leadingCenter = currentPos + dir * stepDist + forward * (sign * config.footprintHalfLength);
            float lateral = config.footprintHalfWidth * 0.85f;

            return probe.ProbeSteepPoint(leadingCenter, currentPos.y, minNormalY, out steepNormal) ||
                   probe.ProbeSteepPoint(leadingCenter + right * lateral, currentPos.y, minNormalY, out steepNormal) ||
                   probe.ProbeSteepPoint(leadingCenter - right * lateral, currentPos.y, minNormalY, out steepNormal);
        }
    }
}
