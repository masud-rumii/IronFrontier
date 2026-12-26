using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Optional lightweight tag placed on static non-Terrain ground surfaces (e.g. gravel ramp meshes,
    /// speed bumps, concrete pads) so UnityTrackedEnvironmentProbe resolves SurfaceType with zero
    /// per-frame GetComponent allocations via cached EntityId lookup.
    /// Lives in its own matching filename so Unity Player SerializationBackendV2 binds it cleanly.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrackedSurfaceTag : MonoBehaviour
    {
        [SerializeField] private SurfaceType surfaceType = SurfaceType.ConcreteRoad;
        public SurfaceType SurfaceType => surfaceType;

        public void SetSurfaceType(SurfaceType value) => surfaceType = value;
    }
}
