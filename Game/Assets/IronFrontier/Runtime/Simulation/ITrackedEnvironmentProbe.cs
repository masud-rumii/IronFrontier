using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Environment query boundary for TrackedVehicleSimulator.
    /// Extends IVehicleEnvironmentProbe so VehicleCollisionSolver is reused directly
    /// while adding per-wheel ground distance, contact normal, and SurfaceType lookup.
    /// Zero allocations during steady-state driving.
    /// </summary>
    public interface ITrackedEnvironmentProbe : IVehicleEnvironmentProbe
    {
        bool TrySampleWheelGround(
            Vector3 mountWorldPos,
            Vector3 castDirection,
            float maxDistance,
            float walkableNormalMinY,
            bool allowFallbackCast,
            out float hitDistance,
            out Vector3 hitPoint,
            out Vector3 hitNormal,
            out SurfaceType surfaceType);
    }
}
