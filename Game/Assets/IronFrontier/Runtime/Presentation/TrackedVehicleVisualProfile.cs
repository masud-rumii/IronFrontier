using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    public enum PeerTintStrategy
    {
        ClonedMaterial = 0,
        MaterialPropertyBlock = 1
    }

    /// <summary>
    /// Reusable, asset-specific visual configuration (IF-008) kept cleanly outside generic
    /// TrackedVehicleVisualRig code and authoritative simulation profiles.
    /// Does not duplicate mass, engine power, braking, traction, or steering parameters.
    /// </summary>
    [CreateAssetMenu(menuName = "IronFrontier/Vehicles/Tracked Vehicle Visual Profile", fileName = "TrackedVehicleVisualProfile")]
    public sealed class TrackedVehicleVisualProfile : ScriptableObject
    {
        [Header("Identity & Compatibility Targets")]
        public string vehicleId = "IF-ASSET-001-Abrams";
        public float expectedFootprintHalfWidthM = 2.00f;
        public float expectedFootprintHalfLengthM = 4.00f;
        public float expectedTrackSpacingM = 3.13f;
        public float expectedTrackLengthM = 4.53f;
        public int expectedWheelsPerSide = TrackedVehicleProfile.WheelsPerSideConstant;

        [Header("Wheel Radii & Axes (m)")]
        public float roadWheelRadiusM = 0.427f;
        public float idlerRadiusM = 0.3631f;
        public float sprocketRadiusM = 0.4439f;
        public float returnRollerRadiusM = 0.0978f;
        public float wheelLocalSpinSign = 1f;

        [Header("Suspension Visual Offsets & Ground Alignment (m)")]
        public float staticSagTargetM = 0.12f;
        public float maxSuspensionOffsetM = 0.25f;
        public float modelGroundBaseLocalY = 0f;
        public float hullEquilibriumHeightM = 0.557f;

        /// <summary>
        /// Vertical offset placing the model's track-bottom origin flush on the terrain at equilibrium
        /// while VisualHull continues pitching/rolling around the authoritative TankRoot hub.
        /// </summary>
        public float VisualModelOffsetY => modelGroundBaseLocalY - hullEquilibriumHeightM;

        [Header("Track UV Animation")]
        public float trackTileLengthM = 0.6739f;
        public float trackUvScrollSign = 1f;

        [Header("Camera Mount Hints (m)")]
        public float cameraTargetHeightM = 1.60f;
        public float thirdPersonPivotHeightM = 2.35f;
        public float thirdPersonDefaultDistanceM = 12.5f;
        public float gunnerLocalHeightM = 1.18f;
        public float gunnerLocalForwardM = 1.65f;

        [Header("LOD Screen-Relative Thresholds")]
        [Range(0.01f, 0.9f)] public float lod0ScreenHeight = 0.30f;
        [Range(0.01f, 0.6f)] public float lod1ScreenHeight = 0.12f;
        [Range(0.002f, 0.3f)] public float lod2ScreenHeight = 0.018f;
        [Range(0.0005f, 0.1f)] public float lodCullHeight = 0.002f;

        [Header("Peer Identification & Material Strategy")]
        public PeerTintStrategy peerTintStrategy = PeerTintStrategy.ClonedMaterial;
        public Color defaultAccentColor = new Color(0.32f, 0.44f, 0.26f, 1f);
        public Color remoteAccentColor = new Color(0.24f, 0.40f, 0.66f, 1f);
        public Color secondaryRemoteAccentColor = new Color(0.76f, 0.50f, 0.18f, 1f);

        [Header("Validator Budgets")]
        public int maxLod0Triangles = 20000;
        public int maxLod1Triangles = 10000;
        public int maxLod2Triangles = 5000;
        public int maxMaterialSlots = 4;
        public int maxTextureResolution = 2048;

        public bool IsCompatibleWith(TrackedVehicleProfile simProfile, out string error)
        {
            if (simProfile == null)
            {
                error = "Simulation TrackedVehicleProfile is null.";
                return false;
            }
            if (Mathf.Abs(simProfile.footprintHalfWidthM - expectedFootprintHalfWidthM) > 0.05f)
            {
                error = $"Footprint half-width mismatch: sim={simProfile.footprintHalfWidthM:F3}m vs visual={expectedFootprintHalfWidthM:F3}m.";
                return false;
            }
            if (Mathf.Abs(simProfile.footprintHalfLengthM - expectedFootprintHalfLengthM) > 0.05f)
            {
                error = $"Footprint half-length mismatch: sim={simProfile.footprintHalfLengthM:F3}m vs visual={expectedFootprintHalfLengthM:F3}m.";
                return false;
            }
            if (Mathf.Abs(simProfile.trackSpacingM - expectedTrackSpacingM) > 0.08f)
            {
                error = $"Track spacing mismatch: sim={simProfile.trackSpacingM:F3}m vs visual={expectedTrackSpacingM:F3}m.";
                return false;
            }
            if (Mathf.Abs(simProfile.trackLengthM - expectedTrackLengthM) > 0.12f)
            {
                error = $"Track length mismatch: sim={simProfile.trackLengthM:F3}m vs visual={expectedTrackLengthM:F3}m.";
                return false;
            }
            if (simProfile.wheelsPerSide != expectedWheelsPerSide)
            {
                error = $"Wheel count mismatch: sim={simProfile.wheelsPerSide} vs visual={expectedWheelsPerSide}.";
                return false;
            }
            float simEqHeight = simProfile.RestRayLengthM - simProfile.staticSagTargetM;
            if (Mathf.Abs(simEqHeight - hullEquilibriumHeightM) > 0.005f)
            {
                error = $"Equilibrium height mismatch: sim={simEqHeight:F4}m vs visual={hullEquilibriumHeightM:F4}m (would cause floating or sunken tracks).";
                return false;
            }
            if (Mathf.Abs(simProfile.wheelRadiusM - roadWheelRadiusM) > 0.03f)
            {
                error = $"Road wheel radius mismatch: sim={simProfile.wheelRadiusM:F3}m vs visual={roadWheelRadiusM:F3}m.";
                return false;
            }
            if (trackTileLengthM <= 0.05f)
            {
                error = $"Invalid trackTileLengthM: {trackTileLengthM}.";
                return false;
            }

            error = string.Empty;
            return true;
        }
    }
}
