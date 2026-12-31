using System;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Configurable fictional combat VFX, barrel recoil, camera feedback, and combat audio
    /// presentation settings shared across offline CombatTest, Purbachal, OperationMonsoon,
    /// and multiplayer CombatNetworkTest (IF-012 / upgraded IF-014 CP5).
    /// Presentation-only: zero impact on aiming, physics, collision, damage, or network state.
    /// </summary>
    [Serializable]
    public sealed class CombatPresentationProfile
    {
        [Header("Muzzle Flash & Brief Illumination (CP5 Redesign)")]
        public bool enableMuzzleFlash = true;
        public float muzzleFlashDurationSec = 0.145f;
        public float muzzleFlashScale = 3.10f;
        public float muzzleLightIntensity = 15.5f;
        public float muzzleLightRangeM = 28.0f;
        public Color muzzleFlashColor = new Color(1.0f, 0.80f, 0.34f, 0.98f);
        public Color muzzleLightColor = new Color(1.0f, 0.72f, 0.28f, 1.0f);
        public float muzzleAxialPlumeLengthM = 3.60f;
        public float muzzleSideJetWidthM = 2.05f;
        public bool enableGroundShockwaveDust = true;

        [Header("Barrel Recoil (Presentation-Only)")]
        public bool enableBarrelRecoil = true;
        public float barrelRecoilDistanceM = 0.42f;
        public float recoilKickInSec = 0.042f;
        public float recoilRecoverSec = 0.48f;

        [Header("Camera Feedback (Local Vehicle Only, Presentation-Only)")]
        public bool enableCameraFeedback = true;
        public float cameraKickPitchDeg = 0.95f;
        public float cameraKickBackM = 0.22f;
        public float cameraKickRecoverSec = 0.34f;

        [Header("Particle Burst Budgets (Strictly Bounded Inside Global 500 Cap)")]
        public int firingSmokeBurst = 16;
        public int muzzleShockDustBurst = 18;
        public int muzzleEmberBurst = 10;
        public int groundDustBurst = 22;
        public int metalSparkBurst = 22;
        public int envImpactBurst = 16;
        public float farLodDistanceM = 95f;
        public float cullDistanceM = 195f;

        [Header("Bounded Object Pool Sizes")]
        [Range(2, 16)] public int muzzleSlotPoolSize = 8;
        [Range(4, 24)] public int impactSlotPoolSize = 12;
        [Range(2, 12)] public int maxCombatAudioVoices = 6;

        [Header("Combat Audio Gains (Independent of Design A Vehicle Engine Audio)")]
        [Range(0f, 1f)] public float combatBusGain = 0.72f;
        [Range(0f, 1f)] public float fireVolume = 0.72f;
        [Range(0f, 1f)] public float reloadVolume = 0.42f;
        [Range(0f, 1f)] public float metalImpactVolume = 0.65f;
        [Range(0f, 1f)] public float groundImpactVolume = 0.58f;
        [Range(0f, 1f)] public float envImpactVolume = 0.28f;
        [Range(0f, 1f)] public float explosionVolume = 0.78f;
        public float minAudioDistM = 12f;
        public float maxAudioDistM = 160f;

        public static CombatPresentationProfile CreateDefault() => new CombatPresentationProfile();
    }
}
