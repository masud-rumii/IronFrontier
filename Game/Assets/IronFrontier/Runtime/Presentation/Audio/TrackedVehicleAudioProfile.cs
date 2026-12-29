using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Reusable, vehicle-specific audio profile (IF-009 / v0.16).
    /// Supports turbine- or diesel-powered tracked vehicles purely via serialized clips and curves.
    /// Does not modify or duplicate authoritative simulation parameters.
    /// </summary>
    [CreateAssetMenu(menuName = "IronFrontier/Vehicles/Tracked Vehicle Audio Profile", fileName = "TrackedVehicleAudioProfile")]
    public sealed class TrackedVehicleAudioProfile : ScriptableObject
    {
        [Header("Identity")]
        public string profileId = "Abrams_DesignA_M1A1_Hybrid";
        public string propulsionType = "GasTurbine";

        [Header("Engine Clips (Mono, Design A Layers)")]
        public AudioClip engineStartupClip;
        public AudioClip engineShutdownClip;
        public AudioClip engineIdleLoop;
        public AudioClip engineLoadLoop;

        [Header("Mechanical & Servo Clips")]
        public AudioClip trackRollLoop;
        public AudioClip turretServoLoop;
        public AudioClip barrelServoLoop;
        public AudioClip[] suspensionCreakClips;
        public AudioClip[] obstacleThudClips;

        [Header("Surface Rolling Clips")]
        public AudioClip surfaceDefaultLoop;
        public AudioClip surfaceConcreteLoop;
        public AudioClip surfaceDryEarthLoop;
        public AudioClip surfaceGrassLoop;

        [Header("Engine Mix & Subtle Pitch Ranges")]
        [Range(0f, 1f)] public float engineBusGain = 0.72f;
        [Range(0f, 1f)] public float idleBaseVolume = 0.42f;
        [Range(0f, 1f)] public float idleAtFullLoadVolume = 0.16f;
        [Range(0f, 1f)] public float loadAtFullVolume = 0.68f;
        public float idleMinPitch = 0.94f;
        public float idleMaxPitch = 1.07f;
        public float loadMinPitch = 0.90f;
        public float loadMaxPitch = 1.15f;
        public float intensityRiseSpeed = 3.2f;
        public float intensityFallSpeed = 2.0f;
        public float referenceMaxSpeedMps = 12.5f;
        public float referenceNeutralTurnDiffMps = 6.0f;

        [Header("Track Rolling Mix")]
        [Range(0f, 1f)] public float mechanicalBusGain = 0.68f;
        [Range(0f, 1f)] public float trackMaxVolume = 0.64f;
        public float trackMinPitch = 0.76f;
        public float trackMaxPitch = 1.24f;
        public float trackFadeSpeedMps = 0.22f;
        public float neutralTurnTrackBoost = 0.22f;

        [Header("Turret & Barrel Servo Mix")]
        [Range(0f, 1f)] public float turretServoMaxVolume = 0.24f;
        [Range(0f, 1f)] public float barrelServoMaxVolume = 0.20f;
        public float turretStartDegPerSec = 0.8f;
        public float turretRefMaxDegPerSec = 30f;
        public float barrelStartDegPerSec = 0.5f;
        public float barrelRefMaxDegPerSec = 12f;
        public float servoMinPitch = 0.92f;
        public float servoMaxPitch = 1.08f;
        public float servoStopGraceSeconds = 0.08f;

        [Header("Surface Mix")]
        [Range(0f, 1f)] public float surfaceBusGain = 0.60f;
        [Range(0f, 1f)] public float concreteVolume = 0.44f;
        [Range(0f, 1f)] public float dryEarthVolume = 0.56f;
        [Range(0f, 1f)] public float grassVolume = 0.46f;
        [Range(0f, 1f)] public float defaultSurfaceVolume = 0.48f;
        public float surfaceFadeSeconds = 0.22f;

        [Header("Event-Gated One-Shots")]
        [Range(0f, 1f)] public float impactBusGain = 0.82f;
        [Range(0f, 1f)] public float startupVolume = 0.36f;
        [Range(0f, 1f)] public float shutdownVolume = 0.72f;
        public float previewDuckFadeOutSeconds = 0.18f;
        public float previewResumeFadeInSeconds = 0.65f;
        public float previewShutdownSilenceHoldSeconds = 0.50f;
        public bool playStartupOnLocalSpawn = true;
        [Range(0f, 1f)] public float suspensionMaxVolume = 0.36f;
        public float suspensionRateThresholdMps = 0.16f;
        public float suspensionCooldownSeconds = 0.55f;
        [Range(0f, 1f)] public float impactMaxVolume = 0.68f;
        public float minImpactSpeedDropMps = 1.35f;
        public float impactCooldownSeconds = 0.45f;

        [Header("Spatial Attenuation & Priority Distances (m)")]
        [Range(0f, 1f)] public float localSpatialBlend = 0.28f;
        [Range(0f, 1f)] public float remoteSpatialBlend = 1.0f;
        public float minDistanceM = 7.0f;
        public float maxDistanceM = 95.0f;
        public float servoCullDistanceM = 38.0f;
        public float surfaceCullDistanceM = 55.0f;
        public float remoteGainScale = 0.78f;

        /// <summary>
        /// Pure, allocation-free presentation intensity [0..1] derived from existing authoritative/interpolated
        /// snapshot signals without introducing a separate engine RPM simulation.
        /// </summary>
        public float ComputeTargetEngineIntensity(in TrackedVehicleStateSnapshot s)
        {
            if (!s.IsValid) return 0f;
            float maxSpd = Mathf.Max(1f, referenceMaxSpeedMps);
            float refDiff = Mathf.Max(0.5f, referenceNeutralTurnDiffMps);
            float speedNorm = Mathf.Clamp01(Mathf.Abs(s.ForwardSpeedMps) / maxSpd);
            float diffNorm = Mathf.Clamp01(Mathf.Abs(s.LeftTrackSpeedMps - s.RightTrackSpeedMps) / refDiff);
            float loadNorm = Mathf.Clamp01(s.EngineLoad);

            float combined = Mathf.Max(loadNorm * 0.90f, speedNorm * 0.75f);
            combined = Mathf.Max(combined, diffNorm * 0.52f);
            if (s.DriveMode == TrackedDriveMode.Braking)
            {
                combined = Mathf.Max(combined, speedNorm * 0.45f);
            }
            return Mathf.Clamp01(combined);
        }

        public AudioClip GetSurfaceClip(SurfaceType surface)
        {
            return surface switch
            {
                SurfaceType.ConcreteRoad => surfaceConcreteLoop != null ? surfaceConcreteLoop : surfaceDefaultLoop,
                SurfaceType.DryEarth => surfaceDryEarthLoop != null ? surfaceDryEarthLoop : surfaceDefaultLoop,
                SurfaceType.GrassSoft => surfaceGrassLoop != null ? surfaceGrassLoop : surfaceDefaultLoop,
                _ => surfaceDefaultLoop != null ? surfaceDefaultLoop : surfaceDryEarthLoop
            };
        }

        public float GetSurfaceBaseVolume(SurfaceType surface)
        {
            return surface switch
            {
                SurfaceType.ConcreteRoad => concreteVolume,
                SurfaceType.DryEarth => dryEarthVolume,
                SurfaceType.GrassSoft => grassVolume,
                _ => defaultSurfaceVolume
            };
        }
    }
}
