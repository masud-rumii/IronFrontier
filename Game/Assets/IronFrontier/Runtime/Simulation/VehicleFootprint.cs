using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Immutable authoritative oriented-bounding-box footprint of an active vehicle.
    /// Built strictly from authoritative simulation state (never from stale interpolated visuals).
    /// </summary>
    public readonly struct VehicleFootprint
    {
        public readonly ulong Id;
        public readonly Vector3 Position;
        public readonly float YawDegrees;
        public readonly float HalfWidth;
        public readonly float HalfLength;
        public readonly float CenterY;
        public readonly float HalfHeight;

        public VehicleFootprint(
            ulong id,
            Vector3 position,
            float yawDegrees,
            float halfWidth,
            float halfLength,
            float centerY,
            float halfHeight)
        {
            Id = id;
            Position = position;
            YawDegrees = yawDegrees;
            HalfWidth = halfWidth;
            HalfLength = halfLength;
            CenterY = centerY;
            HalfHeight = halfHeight;
        }

        public static VehicleFootprint FromPose(
            ulong id,
            Vector3 position,
            float yawDegrees,
            VehicleSimulationConfig config)
        {
            return new VehicleFootprint(
                id,
                position,
                yawDegrees,
                config.footprintHalfWidth,
                config.footprintHalfLength,
                position.y + config.collisionHeight,
                config.collisionBoxHalfHeight);
        }

        public static VehicleFootprint FromState(
            ulong id,
            in VehicleStateSnapshot state,
            VehicleSimulationConfig config)
        {
            return FromPose(id, state.Position, state.YawDegrees, config);
        }
    }

    /// <summary>
    /// Exact 2D XZ Separating Axis Theorem (SAT) oriented-bounding-box collision queries
    /// with vertical extent filtering. Zero allocations, zero Unity Physics dependency,
    /// shared identically between offline and server-authoritative simulations.
    /// </summary>
    public static class VehicleFootprintCollision
    {
        public static bool TryComputeOverlap(
            in VehicleFootprint a,
            in VehicleFootprint b,
            float padding,
            out float penetrationDepth,
            out Vector3 separationNormalFromBToA)
        {
            penetrationDepth = 0f;
            separationNormalFromBToA = Vector3.zero;

            if (Mathf.Abs(a.CenterY - b.CenterY) >= a.HalfHeight + b.HalfHeight)
            {
                return false;
            }

            float radA = a.YawDegrees * Mathf.Deg2Rad;
            float cosA = Mathf.Cos(radA);
            float sinA = Mathf.Sin(radA);
            Vector2 aRight = new Vector2(cosA, -sinA);
            Vector2 aForward = new Vector2(sinA, cosA);

            float radB = b.YawDegrees * Mathf.Deg2Rad;
            float cosB = Mathf.Cos(radB);
            float sinB = Mathf.Sin(radB);
            Vector2 bRight = new Vector2(cosB, -sinB);
            Vector2 bForward = new Vector2(sinB, cosB);

            Vector2 delta = new Vector2(a.Position.x - b.Position.x, a.Position.z - b.Position.z);
            float minOverlap = float.MaxValue;
            Vector2 bestAxis = Vector2.zero;

            if (!TestAxis(aRight, aRight, aForward, a.HalfWidth, a.HalfLength, bRight, bForward, b.HalfWidth, b.HalfLength, delta, padding, ref minOverlap, ref bestAxis))
            {
                return false;
            }

            if (!TestAxis(aForward, aRight, aForward, a.HalfWidth, a.HalfLength, bRight, bForward, b.HalfWidth, b.HalfLength, delta, padding, ref minOverlap, ref bestAxis))
            {
                return false;
            }

            if (!TestAxis(bRight, aRight, aForward, a.HalfWidth, a.HalfLength, bRight, bForward, b.HalfWidth, b.HalfLength, delta, padding, ref minOverlap, ref bestAxis))
            {
                return false;
            }

            if (!TestAxis(bForward, aRight, aForward, a.HalfWidth, a.HalfLength, bRight, bForward, b.HalfWidth, b.HalfLength, delta, padding, ref minOverlap, ref bestAxis))
            {
                return false;
            }

            if (minOverlap <= 0f)
            {
                return false;
            }

            // Ensure separation normal points from B toward A so advancing along it increases separation.
            float d = Vector2.Dot(delta, bestAxis);
            if (d < 0f)
            {
                bestAxis = -bestAxis;
            }
            else if (Mathf.Approximately(d, 0f) && delta.sqrMagnitude < 0.000001f)
            {
                bestAxis = new Vector2(1f, 0f);
            }

            penetrationDepth = minOverlap;
            separationNormalFromBToA = new Vector3(bestAxis.x, 0f, bestAxis.y);
            return true;
        }

        public static bool OverlapsAny(
            in VehicleFootprint candidate,
            IReadOnlyList<VehicleFootprint> others,
            ulong ignoreId,
            float padding = 0f)
        {
            if (others == null || others.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < others.Count; i++)
            {
                VehicleFootprint other = others[i];
                if (other.Id == ignoreId)
                {
                    continue;
                }

                if (TryComputeOverlap(candidate, other, padding, out _, out _))
                {
                    return true;
                }
            }

            return false;
        }

        public static float GetMaxOverlapDepth(
            in VehicleFootprint candidate,
            IReadOnlyList<VehicleFootprint> others,
            ulong ignoreId,
            float padding,
            out Vector3 worstSeparationNormal)
        {
            float maxDepth = 0f;
            worstSeparationNormal = Vector3.zero;
            if (others == null || others.Count == 0)
            {
                return 0f;
            }

            for (int i = 0; i < others.Count; i++)
            {
                VehicleFootprint other = others[i];
                if (other.Id == ignoreId)
                {
                    continue;
                }

                if (TryComputeOverlap(candidate, other, padding, out float depth, out Vector3 normal) && depth > maxDepth)
                {
                    maxDepth = depth;
                    worstSeparationNormal = normal;
                }
            }

            return maxDepth;
        }

        private static bool TestAxis(
            Vector2 axis,
            Vector2 aRight,
            Vector2 aForward,
            float aHalfW,
            float aHalfL,
            Vector2 bRight,
            Vector2 bForward,
            float bHalfW,
            float bHalfL,
            Vector2 delta,
            float padding,
            ref float minOverlap,
            ref Vector2 bestAxis)
        {
            float projA = Mathf.Abs(Vector2.Dot(axis, aRight)) * aHalfW + Mathf.Abs(Vector2.Dot(axis, aForward)) * aHalfL;
            float projB = Mathf.Abs(Vector2.Dot(axis, bRight)) * bHalfW + Mathf.Abs(Vector2.Dot(axis, bForward)) * bHalfL;
            float distance = Mathf.Abs(Vector2.Dot(delta, axis));
            float overlap = projA + projB + padding - distance;

            if (overlap <= 0f)
            {
                return false;
            }

            if (overlap < minOverlap)
            {
                minOverlap = overlap;
                bestAxis = axis;
            }

            return true;
        }
    }
}
