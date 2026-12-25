using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Minimal environment query boundary so VehicleKinematicSimulator can run identically
    /// against PhysX/Unity Terrain at runtime and deterministic fakes in EditMode unit tests.
    /// </summary>
    public interface IVehicleEnvironmentProbe
    {
        bool TrySampleSinglePoint(
            Vector3 position,
            bool allowFallbackCast,
            float walkableNormalMinY,
            out float groundY,
            out Vector3 groundNormal);

        bool IsFootprintBlocked(
            Vector3 position,
            float yawDegrees,
            Vector3 halfExtents,
            float collisionHeight);

        bool SweepBox(
            Vector3 origin,
            Vector3 halfExtents,
            Vector3 direction,
            Quaternion orientation,
            float maxDistance,
            float walkableNormalMinY,
            out float hitDistance,
            out Vector3 hitNormal);

        bool ProbeSteepPoint(
            Vector3 probePos,
            float referenceY,
            float walkableNormalMinY,
            out Vector3 steepNormal);
    }
}
