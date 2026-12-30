using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Approved IF-012 Stage B combat audio clip bank (CC0 1.0, prepared deterministically via
    /// scripts/audio_prep/prepare_combat_audio.py). Loaded cleanly by CombatAudioCoordinator so
    /// offline CombatTest and multiplayer CombatNetworkTest share identical combat audio with zero
    /// duplicated clip references or scene-merge churn.
    /// </summary>
    public sealed class CombatAudioBank : ScriptableObject
    {
        public AudioClip fireMain;
        public AudioClip reloadLatch;
        public AudioClip impactMetal;
        public AudioClip impactGround;
        public AudioClip impactEnvironment;
        public AudioClip tankExplosion;
    }
}
