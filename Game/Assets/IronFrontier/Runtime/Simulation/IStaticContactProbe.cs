using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Optional exact static-obstacle penetration query allowing VehicleCollisionSolver to
    /// distinguish separating movement/rotation away from a touched/grazed static obstacle corner
    /// from inward penetration — avoiding PhysX BoxCast distance=0 / normal=-dir deadlocks.
    /// Zero heap allocations; implemented optionally so frozen legacy probes remain untouched.
    /// </summary>
    public interface IStaticContactProbe
    {
        bool TryEvaluateStaticContact(
            Vector3 position,
            float yawDegrees,
            Vector3 halfExtents,
            float collisionHeight,
            out float maxPenetration,
            out Vector3 separationNormal);

        bool IsStaticPoseTransitionAllowed(
            Vector3 startPos,
            float startYaw,
            Vector3 candidatePos,
            float candidateYaw,
            Vector3 halfExtents,
            float collisionHeight,
            bool allowParallelSlide,
            out Vector3 blockingNormal);
    }
}
