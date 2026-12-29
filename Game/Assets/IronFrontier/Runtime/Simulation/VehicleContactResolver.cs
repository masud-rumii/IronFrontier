using System;
using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Configurable game-specific vehicle-to-vehicle contact parameters (v0.20.3).
    /// Supports future Light / Medium / Heavy vehicle archetypes without replacing the
    /// custom fixed-step TrackedVehicleSimulator with Unity Rigidbody physics.
    /// Zero collision damage or ramming damage.
    /// </summary>
    [Serializable]
    public sealed class VehicleContactProfile
    {
        public bool enabled = true;

        [Range(0f, 0.5f)]
        public float restitution = 0.08f;

        [Range(0.01f, 0.25f)]
        public float contactSkinM = 0.08f;

        [Range(0.001f, 0.05f)]
        public float penetrationSlopM = 0.005f;

        [Range(0.1f, 1.0f)]
        public float positionalCorrectionFactor = 0.72f;

        [Range(0.01f, 0.40f)]
        public float maxPushDistancePerTickM = 0.14f;

        [Range(0.2f, 12.0f)]
        public float maxImpulseSpeedChangeMps = 4.5f;

        [Range(1, 6)]
        public int solverIterations = 3;

        [Range(0.2f, 3.0f)]
        public float neutralizedMassScale = 1.0f;

        [Range(0f, 0.85f)]
        public float stationaryBrakeResistance = 0.35f;

        [Range(0f, 0.8f)]
        public float tangentFriction = 0.22f;

        [Range(0f, 0.35f)]
        public float yawCoupleScale = 0.05f;

        [Range(0.05f, 1.2f)]
        public float maxYawImpulseRadPerSec = 0.30f;

        [Range(0f, 1.0f)]
        public float contactDetectMarginM = 0.04f;

        public static VehicleContactProfile CreateDefault() => new VehicleContactProfile();

        public bool Validate(out string error)
        {
            if (float.IsNaN(restitution) || float.IsInfinity(restitution) || restitution < 0f || restitution > 0.5f)
            {
                error = "restitution must be finite in [0, 0.5].";
                return false;
            }
            if (float.IsNaN(contactSkinM) || float.IsInfinity(contactSkinM) || contactSkinM <= 0f || contactSkinM > 0.25f)
            {
                error = "contactSkinM must be finite in (0, 0.25].";
                return false;
            }
            if (float.IsNaN(maxPushDistancePerTickM) || float.IsInfinity(maxPushDistancePerTickM) || maxPushDistancePerTickM <= 0f)
            {
                error = "maxPushDistancePerTickM must be finite and > 0.";
                return false;
            }
            if (float.IsNaN(maxImpulseSpeedChangeMps) || float.IsInfinity(maxImpulseSpeedChangeMps) || maxImpulseSpeedChangeMps <= 0f)
            {
                error = "maxImpulseSpeedChangeMps must be finite and > 0.";
                return false;
            }
            if (solverIterations < 1 || solverIterations > 6)
            {
                error = "solverIterations must be in [1, 6].";
                return false;
            }
            error = null;
            return true;
        }
    }

    public struct VehicleContactEntry
    {
        public ulong EntityId;
        public TrackedVehicleSimulator Simulator;
        public bool IsNeutralized;
        public float MassScale;

        public VehicleContactEntry(ulong entityId, TrackedVehicleSimulator simulator, bool isNeutralized = false, float massScale = 1f)
        {
            EntityId = entityId;
            Simulator = simulator;
            IsNeutralized = isNeutralized;
            MassScale = massScale > 0.05f ? massScale : 1f;
        }
    }

    public struct VehicleContactResult
    {
        public int ActiveContacts;
        public int ImpulsesApplied;
        public float MaxOverlapMeters;
        public float MaxSpeedChangeMps;
    }

    /// <summary>
    /// Pure C#, zero-allocation, deterministic multi-iteration vehicle-to-vehicle contact solver (v0.20.3).
    /// Resolves pairwise SAT footprints with:
    ///   - Mass-weighted momentum exchange (moving pushes stationary, moving vs moving both respond).
    ///   - Neutralized vehicles remaining physically pushable without gaining self-propulsion.
    ///   - Static-obstacle-safe positional separation with deficit redirection so pinned hulls never overlap walls or each other.
    ///   - Slope-aware ground elevation adjustment when displaced across inclined terrain.
    ///   - Zero collision/ramming damage and zero Unity Rigidbody dependencies.
    /// </summary>
    public static class VehicleContactResolver
    {
        private const float TangentMinSpeed = 0.01f;
        private const float MinApproachSpeed = 0.02f;

        public static void ResolveAll(
            IList<VehicleContactEntry> entries,
            VehicleContactProfile profile,
            out VehicleContactResult result)
        {
            result = default;
            if (entries == null || entries.Count < 2 || profile == null || !profile.enabled)
            {
                return;
            }

            int count = entries.Count;
            int iterations = Mathf.Clamp(profile.solverIterations, 1, 6);
            float detectSkin = Mathf.Max(0.01f, profile.contactSkinM + Mathf.Max(0f, profile.contactDetectMarginM));

            for (int iter = 0; iter < iterations; iter++)
            {
                bool anyPairResolved = false;

                for (int i = 0; i < count; i++)
                {
                    VehicleContactEntry ea = entries[i];
                    TrackedVehicleSimulator a = ea.Simulator;
                    if (a == null) continue;

                    for (int j = i + 1; j < count; j++)
                    {
                        VehicleContactEntry eb = entries[j];
                        TrackedVehicleSimulator b = eb.Simulator;
                        if (b == null) continue;

                        VehicleFootprint fpA = a.GetFootprint(ea.EntityId);
                        VehicleFootprint fpB = b.GetFootprint(eb.EntityId);

                        // Detect near-contact / overlap using the shared SAT solver.
                        if (!VehicleFootprintCollision.TryComputeOverlap(fpA, fpB, detectSkin, out float skinDepth, out Vector3 normalAB))
                        {
                            continue;
                        }

                        // Ensure normalAB strictly points from B toward A (separating A away from B).
                        Vector3 bToA = new Vector3(a.Position.x - b.Position.x, 0f, a.Position.z - b.Position.z);
                        if (normalAB.sqrMagnitude < 0.0001f)
                        {
                            normalAB = bToA.sqrMagnitude > 0.0001f ? bToA.normalized : Vector3.right;
                        }
                        else
                        {
                            normalAB.y = 0f;
                            normalAB.Normalize();
                            if (bToA.sqrMagnitude > 0.0001f && Vector3.Dot(normalAB, bToA) < 0f)
                            {
                                normalAB = -normalAB;
                            }
                        }

                        // Compute actual rigid overlap (skin = 0) separately for telemetry and strict non-overlap.
                        float rigidDepth = 0f;
                        VehicleFootprintCollision.TryComputeOverlap(fpA, fpB, 0f, out rigidDepth, out _);
                        if (rigidDepth > result.MaxOverlapMeters) result.MaxOverlapMeters = rigidDepth;

                        // Mass weighting (neutralized tanks stay heavy unless profile scales them).
                        float massA = Mathf.Max(500f, a.Profile.massKg * ea.MassScale * (ea.IsNeutralized ? profile.neutralizedMassScale : 1f));
                        float massB = Mathf.Max(500f, b.Profile.massKg * eb.MassScale * (eb.IsNeutralized ? profile.neutralizedMassScale : 1f));
                        float invMassA = 1f / massA;
                        float invMassB = 1f / massB;
                        float invMassSum = invMassA + invMassB;

                        Vector3 velA = a.GetWorldHorizontalVelocity();
                        Vector3 velB = b.GetWorldHorizontalVelocity();
                        Vector3 relVel = velA - velB;
                        float velAlongNormal = Vector3.Dot(relVel, normalAB);

                        result.ActiveContacts++;
                        anyPairResolved = true;

                        // 1. Velocity impulse on the first pass when vehicles approach each other.
                        if (iter == 0 && velAlongNormal < -MinApproachSpeed)
                        {
                            float e = Mathf.Clamp(profile.restitution, 0f, 0.5f);
                            float rawJ = -(1f + e) * velAlongNormal / invMassSum;

                            // Moderate resistance when nudging stationary/neutralized heavy tanks feels grounded without freezing.
                            float stationaryDrag = 1f;
                            bool aSlow = velA.sqrMagnitude < 0.09f;
                            bool bSlow = velB.sqrMagnitude < 0.09f;
                            if ((aSlow ^ bSlow) || ea.IsNeutralized || eb.IsNeutralized)
                            {
                                stationaryDrag = 1f - Mathf.Clamp(profile.stationaryBrakeResistance * 0.25f, 0f, 0.35f);
                            }

                            float dvAMag = Mathf.Min(profile.maxImpulseSpeedChangeMps, rawJ * invMassA);
                            float dvBMag = Mathf.Min(profile.maxImpulseSpeedChangeMps, rawJ * invMassB * stationaryDrag);

                            Vector3 dvA = normalAB * dvAMag;
                            Vector3 dvB = -normalAB * dvBMag;

                            // Mild tangential friction during glancing sideswipes.
                            Vector3 tangent = relVel - normalAB * velAlongNormal;
                            float tanMag = tangent.magnitude;
                            if (tanMag > TangentMinSpeed && profile.tangentFriction > 0.001f)
                            {
                                Vector3 tanDir = tangent / tanMag;
                                float tanCap = Mathf.Min(tanMag * 0.5f, rawJ * invMassSum * profile.tangentFriction);
                                float tanA = tanCap * (invMassA / invMassSum);
                                float tanB = tanCap * (invMassB / invMassSum);
                                dvA -= tanDir * tanA;
                                dvB += tanDir * tanB;
                            }

                            // Subtle capped yaw kick for off-center corner contacts (no pinball spinning).
                            float yawA = 0f;
                            float yawB = 0f;
                            if (profile.yawCoupleScale > 0.001f)
                            {
                                Vector3 midpoint = (a.Position + b.Position) * 0.5f;
                                Vector3 rA = new Vector3(midpoint.x - a.Position.x, 0f, midpoint.z - a.Position.z);
                                Vector3 rB = new Vector3(midpoint.x - b.Position.x, 0f, midpoint.z - b.Position.z);
                                float torqueA = rA.x * dvA.z - rA.z * dvA.x;
                                float torqueB = rB.x * dvB.z - rB.z * dvB.x;
                                float maxYaw = profile.maxYawImpulseRadPerSec;
                                yawA = Mathf.Clamp(torqueA * profile.yawCoupleScale * 0.02f, -maxYaw, maxYaw);
                                yawB = Mathf.Clamp(torqueB * profile.yawCoupleScale * 0.02f, -maxYaw, maxYaw);
                            }

                            a.ApplyContactVelocityImpulse(dvA, yawA);
                            b.ApplyContactVelocityImpulse(dvB, yawB);

                            result.ImpulsesApplied++;
                            float peakDv = Mathf.Max(dvA.magnitude, dvB.magnitude);
                            if (peakDv > result.MaxSpeedChangeMps) result.MaxSpeedChangeMps = peakDv;
                        }

                        // 2. Positional separation enforcing non-overlap at the configured contactSkinM
                        //    while strictly respecting static obstacles and arena bounds.
                        float targetOverlap = 0f;
                        VehicleFootprintCollision.TryComputeOverlap(fpA, fpB, profile.contactSkinM, out targetOverlap, out _);
                        float sepNeed = targetOverlap - profile.penetrationSlopM;
                        if (sepNeed > 0.0001f)
                        {
                            float sepMag = Mathf.Min(profile.maxPushDistancePerTickM, sepNeed * Mathf.Clamp(profile.positionalCorrectionFactor, 0.1f, 1.0f));
                            // Guarantee full resolution when genuinely overlapping (rigidDepth > 0) so hulls never interpenetrate.
                            if (rigidDepth > 0.001f)
                            {
                                sepMag = Mathf.Max(sepMag, Mathf.Min(profile.maxPushDistancePerTickM, rigidDepth + 0.008f));
                            }

                            float wA = invMassA / invMassSum;
                            float wB = invMassB / invMassSum;
                            Vector3 desiredA = normalAB * (sepMag * wA);
                            Vector3 desiredB = -normalAB * (sepMag * wB);

                            Vector3 actualA = ApplyStaticSafePush(a, desiredA, out bool blockedA, out Vector3 blockNormA);
                            Vector3 actualB = ApplyStaticSafePush(b, desiredB, out bool blockedB, out Vector3 blockNormB);

                            // If one vehicle is pinned against a static obstacle, redirect the unapplied separation
                            // onto the free vehicle so two hulls NEVER overlap while pinned against a wall.
                            float deficitA = (desiredA - actualA).magnitude;
                            float deficitB = (desiredB - actualB).magnitude;
                            if (blockedA && deficitA > 0.0005f && !blockedB)
                            {
                                ApplyStaticSafePush(b, -normalAB * deficitA, out _, out _);
                                // Kill velocity into the wall/pinned body cleanly.
                                a.RemoveVelocityAlongNormal(blockNormA);
                            }
                            else if (blockedB && deficitB > 0.0005f && !blockedA)
                            {
                                ApplyStaticSafePush(a, normalAB * deficitB, out _, out _);
                                b.RemoveVelocityAlongNormal(blockNormB);
                            }
                        }
                    }
                }

                if (!anyPairResolved) break;
            }
        }

        private static Vector3 ApplyStaticSafePush(
            TrackedVehicleSimulator sim,
            Vector3 desiredDeltaXZ,
            out bool blockedByStatic,
            out Vector3 staticNormal)
        {
            blockedByStatic = false;
            staticNormal = Vector3.zero;
            if (desiredDeltaXZ.sqrMagnitude < 0.00000001f) return Vector3.zero;

            float hullEquilibriumOffset = sim.Profile.RestRayLengthM - sim.Profile.staticSagTargetM;
            Vector3 oldGroundBase = new Vector3(sim.Position.x, sim.Position.y - hullEquilibriumOffset, sim.Position.z);
            int unusedQueries = 0;

            Vector3 resolved = VehicleCollisionSolver.MoveWithStaticObstacleSweep(
                sim.FootprintConfig,
                sim.EnvironmentProbe,
                oldGroundBase,
                sim.YawDegrees,
                desiredDeltaXZ,
                out blockedByStatic,
                out staticNormal,
                ref unusedQueries);

            Vector3 clamped = VehicleCollisionSolver.ClampToArena(sim.FootprintConfig, resolved, sim.YawDegrees);
            if (Mathf.Abs(clamped.x - resolved.x) > 0.0001f || Mathf.Abs(clamped.z - resolved.z) > 0.0001f)
            {
                blockedByStatic = true;
                if (staticNormal.sqrMagnitude < 0.0001f)
                {
                    staticNormal = (resolved - clamped).sqrMagnitude > 0.0001f ? (clamped - resolved).normalized : Vector3.zero;
                }
                resolved = clamped;
            }

            Vector3 actualDelta = new Vector3(resolved.x - oldGroundBase.x, 0f, resolved.z - oldGroundBase.z);
            if (actualDelta.sqrMagnitude < 0.00000001f)
            {
                return Vector3.zero;
            }

            // Follow terrain slope height smoothly when displaced horizontally across inclined surfaces.
            float deltaY = 0f;
            if (sim.EnvironmentProbe != null)
            {
                bool hasOld = sim.EnvironmentProbe.TrySampleWheelGround(
                    new Vector3(oldGroundBase.x, oldGroundBase.y + 2.0f, oldGroundBase.z),
                    Vector3.down, 8f, sim.Profile.WalkableNormalMinY, allowFallbackCast: true,
                    out _, out Vector3 oldHit, out _, out _);
                bool hasNew = sim.EnvironmentProbe.TrySampleWheelGround(
                    new Vector3(resolved.x, oldGroundBase.y + 2.0f, resolved.z),
                    Vector3.down, 8f, sim.Profile.WalkableNormalMinY, allowFallbackCast: true,
                    out _, out Vector3 newHit, out _, out _);
                if (hasOld && hasNew)
                {
                    deltaY = Mathf.Clamp(newHit.y - oldHit.y, -0.35f, 0.35f);
                }
            }

            sim.ApplyContactTranslation(actualDelta.x, deltaY, actualDelta.z, blockedByStatic);
            return actualDelta;
        }
    }
}
