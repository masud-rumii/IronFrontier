using System;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Configurable fictional combat VFX, barrel recoil, subtle camera feedback, and combat audio
    /// presentation settings shared across offline CombatTest and multiplayer CombatNetworkTest (IF-012 / v0.22).
    /// Presentation-only: zero impact on aiming, physics, collision, or network state.
    /// </summary>
    [Serializable]
    public sealed class CombatPresentationProfile
    {
        [Header("Muzzle Flash & Brief Illumination")]
        public bool enableMuzzleFlash = true;
        public float muzzleFlashDurationSec = 0.085f;
        public float muzzleFlashScale = 1.65f;
        public float muzzleLightIntensity = 4.2f;
        public float muzzleLightRangeM = 16.0f;
        public Color muzzleFlashColor = new Color(1.0f, 0.78f, 0.34f, 0.96f);
        public Color muzzleLightColor = new Color(1.0f, 0.74f, 0.32f, 1.0f);

        [Header("Barrel Recoil (Presentation-Only)")]
        public bool enableBarrelRecoil = true;
        public float barrelRecoilDistanceM = 0.34f;
        public float recoilKickInSec = 0.055f;
        public float recoilRecoverSec = 0.42f;

        [Header("Subtle Camera Feedback (Local Vehicle Only, Presentation-Only)")]
        public bool enableCameraFeedback = true;
        public float cameraKickPitchDeg = 0.65f;
        public float cameraKickBackM = 0.14f;
        public float cameraKickRecoverSec = 0.28f;

        [Header("Particle Burst Budgets (Bounded Inside Global 500 Cap)")]
        public int firingSmokeBurst = 14;
        public int groundDustBurst = 18;
        public int metalSparkBurst = 16;
        public int envImpactBurst = 12;
        public float farLodDistanceM = 85f;
        public float cullDistanceM = 175f;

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
