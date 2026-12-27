using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Reusable, asset-driven environmental VFX profile (IF-009 / v0.16).
    /// Controls surface-dependent dust, subtle debris flecks, neutral-turn bursts,
    /// subtle turbine exhaust haze, and distance culling budgets.
    /// Zero combat effects, decals, terrain deformation, or weather simulation.
    /// </summary>
    [CreateAssetMenu(menuName = "IronFrontier/Vehicles/Tracked Vehicle VFX Profile", fileName = "TrackedVehicleVfxProfile")]
    public sealed class TrackedVehicleVfxProfile : ScriptableObject
    {
        [Header("Emission Scaling")]
        public float minTrackSpeedMps = 0.45f;
        public float referenceMaxSpeedMps = 12.5f;
        public float maxDustRatePerTrack = 22f;
        public float maxDebrisRatePerTrack = 9f;
        public float neutralTurnDustBoost = 0.60f;
        public float cullDistanceM = 85f;
        public float reduceDistanceM = 40f;

        [Header("Surface Dust Colors & Intensities")]
        public Color defaultDustColor = new Color(0.68f, 0.61f, 0.48f, 0.42f);
        [Range(0f, 1.5f)] public float defaultDustScale = 0.85f;
        [Range(0f, 1.5f)] public float defaultDebrisScale = 0.55f;

        public Color concreteDustColor = new Color(0.76f, 0.76f, 0.74f, 0.24f);
        [Range(0f, 1.5f)] public float concreteDustScale = 0.30f;
        [Range(0f, 1.5f)] public float concreteDebrisScale = 0.08f;

        public Color dryEarthDustColor = new Color(0.72f, 0.56f, 0.36f, 0.52f);
        [Range(0f, 1.5f)] public float dryEarthDustScale = 1.15f;
        [Range(0f, 1.5f)] public float dryEarthDebrisScale = 1.00f;

        public Color grassDustColor = new Color(0.50f, 0.48f, 0.34f, 0.40f);
        [Range(0f, 1.5f)] public float grassDustScale = 0.75f;
        [Range(0f, 1.5f)] public float grassDebrisScale = 0.65f;

        [Header("Very Subtle Turbine Exhaust")]
        public bool enableExhaustHaze = true;
        public Color exhaustColor = new Color(0.72f, 0.72f, 0.70f, 0.14f);
        public float exhaustIdleRate = 4.0f;
        public float exhaustFullLoadRate = 11.0f;

        [Header("Shared Emitter Offsets (Abrams Local Space, m)")]
        public Vector3 leftTrackEmitterLocalPos = new Vector3(-1.56f, 0.16f, -2.10f);
        public Vector3 rightTrackEmitterLocalPos = new Vector3(1.56f, 0.16f, -2.10f);
        public Vector3 leftFrontEmitterLocalZ = new Vector3(-1.56f, 0.16f, 2.25f);
        public Vector3 rightFrontEmitterLocalZ = new Vector3(1.56f, 0.16f, 2.25f);
        public Vector3 exhaustLocalPos = new Vector3(0.0f, 1.15f, -3.95f);

        public void GetSurfaceSettings(SurfaceType surface, out Color color, out float dustScale, out float debrisScale)
        {
            switch (surface)
            {
                case SurfaceType.ConcreteRoad:
                    color = concreteDustColor;
                    dustScale = concreteDustScale;
                    debrisScale = concreteDebrisScale;
                    break;
                case SurfaceType.DryEarth:
                    color = dryEarthDustColor;
                    dustScale = dryEarthDustScale;
                    debrisScale = dryEarthDebrisScale;
                    break;
                case SurfaceType.GrassSoft:
                    color = grassDustColor;
                    dustScale = grassDustScale;
                    debrisScale = grassDebrisScale;
                    break;
                default:
                    color = defaultDustColor;
                    dustScale = defaultDustScale;
                    debrisScale = defaultDebrisScale;
                    break;
            }
        }
    }
}
