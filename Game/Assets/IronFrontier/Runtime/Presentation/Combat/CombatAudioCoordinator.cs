using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Shared combat audio coordinator for offline CombatTest and multiplayer CombatNetworkTest (IF-012 / v0.22).
    /// Zero external downloads in v0.22: accepts optional AudioClips (filled in Stage B after owner approves
    /// the IF-012 Free Combat Audio Shortlist) and works silently or with existing licensed placeholder clips.
    /// Respects global VehicleAudioBudgetCoordinator caps (&lt;= 28 total real voices), pause, focus, and mute.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatAudioCoordinator : MonoBehaviour
    {
        private const int DedupeRingSize = 64;

        private struct VoiceSlot
        {
            public AudioSource Source;
            public int Priority;
            public float StartTime;
        }

        private struct AudioEventKey
        {
            public ulong EntityId;
            public uint EventId;
            public bool Valid;
        }

        [SerializeField] private CombatPresentationProfile profile = new CombatPresentationProfile();
        [SerializeField] private VehicleAudioBudgetCoordinator budgetCoordinator;

        [Header("Optional Approved Combat Clips (Empty Until Owner Approves Shortlist)")]
        [SerializeField] private AudioClip fireClip;
        [SerializeField] private AudioClip reloadClip;
        [SerializeField] private AudioClip metalImpactClip;
        [SerializeField] private AudioClip groundImpactClip;
        [SerializeField] private AudioClip envImpactClip;
        [SerializeField] private AudioClip tankExplosionClip;

        private VoiceSlot[] _voices;
        private readonly AudioEventKey[] _fireDedupe = new AudioEventKey[DedupeRingSize];
        private readonly AudioEventKey[] _impactDedupe = new AudioEventKey[DedupeRingSize];
        private readonly AudioEventKey[] _explosionDedupe = new AudioEventKey[DedupeRingSize];
        private int _fireDedupeCursor;
        private int _impactDedupeCursor;
        private int _explosionDedupeCursor;
        private float _externalCombatGain = 1.0f;
        private bool _initialized;

        public float ExternalCombatGain => _externalCombatGain;
        public void SetExternalCombatGain(float gain) => _externalCombatGain = Mathf.Clamp01(gain);

        public bool HasAllApprovedClipsLoaded =>
            fireClip != null && reloadClip != null && metalImpactClip != null && groundImpactClip != null && envImpactClip != null && tankExplosionClip != null;
        public int DuplicateEventsSuppressed { get; private set; }
        public int PlayedExplosionsCount { get; private set; }
        public long EstimatedLoadedClipPcmBytes
        {
            get
            {
                long sum = 0;
                if (fireClip != null) sum += (long)fireClip.samples * fireClip.channels * 2;
                if (reloadClip != null) sum += (long)reloadClip.samples * reloadClip.channels * 2;
                if (metalImpactClip != null) sum += (long)metalImpactClip.samples * metalImpactClip.channels * 2;
                if (groundImpactClip != null) sum += (long)groundImpactClip.samples * groundImpactClip.channels * 2;
                if (envImpactClip != null) sum += (long)envImpactClip.samples * envImpactClip.channels * 2;
                if (tankExplosionClip != null) sum += (long)tankExplosionClip.samples * tankExplosionClip.channels * 2;
                return sum;
            }
        }
        public CombatAudioClipSet GetClipSetSummary() => new CombatAudioClipSet(fireClip, reloadClip, metalImpactClip, groundImpactClip, envImpactClip);

        public CombatPresentationProfile Profile => profile ?? (profile = CombatPresentationProfile.CreateDefault());
        public int ActiveVoiceCount
        {
            get
            {
                if (_voices == null) return 0;
                int c = 0;
                for (int i = 0; i < _voices.Length; i++) if (_voices[i].Source != null && _voices[i].Source.isPlaying) c++;
                return c;
            }
        }
        public int VoicePoolCapacity => _voices != null ? _voices.Length : 0;
        public int PlayedShotsCount { get; private set; }
        public int PlayedImpactsCount { get; private set; }
        public int RejectedByBudgetCount { get; private set; }

        public void Configure(CombatPresentationProfile newProfile, VehicleAudioBudgetCoordinator coordinator = null)
        {
            profile = newProfile ?? CombatPresentationProfile.CreateDefault();
            if (coordinator != null) budgetCoordinator = coordinator;
            int desired = Mathf.Clamp(profile.maxCombatAudioVoices, 2, 12);
            if (_initialized && (_voices == null || _voices.Length != desired))
            {
                StopAll();
                if (_voices != null)
                {
                    for (int i = 0; i < _voices.Length; i++)
                    {
                        if (_voices[i].Source != null) Destroy(_voices[i].Source.gameObject);
                    }
                }
                _voices = null;
                _initialized = false;
                Initialize();
            }
        }

        public void SetPlaceholderOrApprovedClips(AudioClip fire, AudioClip reload, AudioClip metalImpact, AudioClip groundImpact, AudioClip envImpact)
        {
            fireClip = fire;
            reloadClip = reload;
            metalImpactClip = metalImpact;
            groundImpactClip = groundImpact;
            envImpactClip = envImpact;
        }

        public static CombatAudioCoordinator FindOrCreateInScene(string objectName = "CombatAudioCoordinator")
        {
            var existing = FindAnyObjectByType<CombatAudioCoordinator>();
            if (existing != null) return existing;
            var go = new GameObject(objectName);
            return go.AddComponent<CombatAudioCoordinator>();
        }

        private void Awake()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (_initialized) return;
            if (profile == null) profile = CombatPresentationProfile.CreateDefault();
            if (budgetCoordinator == null) budgetCoordinator = FindAnyObjectByType<VehicleAudioBudgetCoordinator>();

            // Auto-load the approved IF-012 Stage B combat audio bank when clips are not manually overridden.
            if (fireClip == null && reloadClip == null && metalImpactClip == null && groundImpactClip == null && envImpactClip == null)
            {
                var bank = Resources.Load<CombatAudioBank>("CombatAudioBank");
                if (bank != null)
                {
                    fireClip = bank.fireMain;
                    reloadClip = bank.reloadLatch;
                    metalImpactClip = bank.impactMetal;
                    groundImpactClip = bank.impactGround;
                    envImpactClip = bank.impactEnvironment;
                    tankExplosionClip = bank.tankExplosion;
                }
            }

            int count = Mathf.Clamp(profile.maxCombatAudioVoices, 2, 12);
            _voices = new VoiceSlot[count];
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject($"CombatVoice_{i}");
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                src.minDistance = Mathf.Max(2f, profile.minAudioDistM);
                src.maxDistance = Mathf.Max(src.minDistance + 4f, profile.maxAudioDistM);
                src.spatialBlend = 1f;
                src.priority = 96;
                src.dopplerLevel = 0.08f;
                _voices[i] = new VoiceSlot { Source = src };
            }

            _initialized = true;
            if (budgetCoordinator != null) budgetCoordinator.RegisterCombatAudioCoordinator(this);
        }

        public bool PlayFire(Vector3 worldPos, bool isLocal) => PlayFire(0UL, 0u, worldPos, isLocal);

        public bool PlayFire(ulong entityId, uint eventId, Vector3 worldPos, bool isLocal)
        {
            if (!_initialized) Initialize();
            if (eventId != 0 && !TryRecordEvent(_fireDedupe, ref _fireDedupeCursor, entityId, eventId))
            {
                DuplicateEventsSuppressed++;
                return false;
            }
            if (fireClip == null) return false;
            float vol = profile.fireVolume * profile.combatBusGain * _externalCombatGain * (isLocal ? 1.0f : 0.78f);
            bool ok = PlaySpatial(fireClip, worldPos, vol, isLocal ? 0.35f : 1f, isLocal ? 100 : 75, isLocal ? 1.0f : Random.Range(0.95f, 1.05f));
            if (ok) PlayedShotsCount++;
            return ok;
        }

        public bool PlayReload(Vector3 worldPos)
        {
            if (!_initialized) Initialize();
            if (reloadClip == null) return false;
            float vol = profile.reloadVolume * profile.combatBusGain * _externalCombatGain;
            return PlaySpatial(reloadClip, worldPos, vol, 0.2f, 50, 1.0f);
        }

        public bool PlayTankExplosion(ulong entityId, uint eventId, Vector3 worldPos, bool isLocal)
        {
            if (!_initialized) Initialize();
            if (eventId != 0 && !TryRecordEvent(_explosionDedupe, ref _explosionDedupeCursor, entityId, eventId))
            {
                DuplicateEventsSuppressed++;
                return false;
            }
            if (tankExplosionClip == null) return false;
            float vol = Mathf.Clamp01(profile.explosionVolume * profile.combatBusGain * _externalCombatGain * (isLocal ? 1.0f : 0.82f));
            bool ok = PlaySpatial(tankExplosionClip, worldPos, vol, isLocal ? 0.30f : 1f, priority: 115, pitch: isLocal ? 1.0f : Random.Range(0.92f, 1.04f));
            if (ok) PlayedExplosionsCount++;
            return ok;
        }

        public bool PlayImpact(Vector3 worldPos, CombatHitKind hitKind) => PlayImpact(0UL, 0u, worldPos, hitKind);

        public bool PlayImpact(ulong entityId, uint eventId, Vector3 worldPos, CombatHitKind hitKind)
        {
            if (!_initialized) Initialize();
            if (eventId != 0 && !TryRecordEvent(_impactDedupe, ref _impactDedupeCursor, entityId, eventId))
            {
                DuplicateEventsSuppressed++;
                return false;
            }
            CombatImpactVisualKind k = CombatVfxPool.ClassifyImpactKind(hitKind);
            AudioClip clip = k == CombatImpactVisualKind.Metal ? metalImpactClip : (k == CombatImpactVisualKind.Ground ? groundImpactClip : envImpactClip);
            if (clip == null) return false;
            float baseVol = k == CombatImpactVisualKind.Metal ? profile.metalImpactVolume : (k == CombatImpactVisualKind.Ground ? profile.groundImpactVolume : profile.envImpactVolume);
            bool ok = PlaySpatial(clip, worldPos, baseVol * profile.combatBusGain * _externalCombatGain, 1f, k == CombatImpactVisualKind.Metal ? 85 : 65, Random.Range(0.94f, 1.06f));
            if (ok) PlayedImpactsCount++;
            return ok;
        }

        private bool PlaySpatial(AudioClip clip, Vector3 worldPos, float volume, float spatialBlend, int priority, float pitch)
        {
            if (clip == null || volume <= 0.005f || _voices == null || _voices.Length == 0) return false;
            if (AudioListener.pause || (budgetCoordinator != null && (budgetCoordinator.IsUserPaused || budgetCoordinator.IsUnfocusedMuted)))
            {
                return false;
            }
            if (budgetCoordinator != null && budgetCoordinator.AudioMixer != null && budgetCoordinator.AudioMixer.IsMuted)
            {
                return false;
            }

            // Pick a free voice slot first; otherwise steal lowest-priority or oldest active slot.
            int chosen = -1;
            int lowestPrio = int.MaxValue;
            float oldestTime = float.MaxValue;
            for (int i = 0; i < _voices.Length; i++)
            {
                AudioSource s = _voices[i].Source;
                if (s == null) continue;
                if (!s.isPlaying)
                {
                    chosen = i;
                    break;
                }
                if (_voices[i].Priority < lowestPrio || (_voices[i].Priority == lowestPrio && _voices[i].StartTime < oldestTime))
                {
                    lowestPrio = _voices[i].Priority;
                    oldestTime = _voices[i].StartTime;
                    chosen = i;
                }
            }

            if (chosen < 0) return false;
            AudioSource target = _voices[chosen].Source;
            bool wasPlaying = target.isPlaying;
            if (!wasPlaying && budgetCoordinator != null && budgetCoordinator.ActiveRealVoiceCount >= budgetCoordinator.MaxRealVoices)
            {
                RejectedByBudgetCount++;
                return false;
            }
            if (wasPlaying && _voices[chosen].Priority > priority)
            {
                RejectedByBudgetCount++;
                return false;
            }

            target.Stop();
            target.transform.position = worldPos;
            target.spatialBlend = spatialBlend;
            target.clip = clip;
            target.volume = Mathf.Clamp01(volume);
            target.pitch = pitch;
            target.priority = Mathf.Clamp(128 - priority, 16, 160);
            if (budgetCoordinator != null && budgetCoordinator.AudioMixer != null && budgetCoordinator.AudioMixer.ImpactGroup != null)
            {
                target.outputAudioMixerGroup = budgetCoordinator.AudioMixer.ImpactGroup;
            }
            target.Play();
            _voices[chosen].Priority = priority;
            _voices[chosen].StartTime = Time.unscaledTime;
            return true;
        }

        public void StopAll()
        {
            if (_voices == null) return;
            for (int i = 0; i < _voices.Length; i++)
            {
                if (_voices[i].Source != null) _voices[i].Source.Stop();
                _voices[i].Priority = 0;
            }
            System.Array.Clear(_fireDedupe, 0, _fireDedupe.Length);
            System.Array.Clear(_impactDedupe, 0, _impactDedupe.Length);
            System.Array.Clear(_explosionDedupe, 0, _explosionDedupe.Length);
            _fireDedupeCursor = 0;
            _impactDedupeCursor = 0;
            _explosionDedupeCursor = 0;
        }

        private static bool TryRecordEvent(AudioEventKey[] ring, ref int cursor, ulong entityId, uint eventId)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                if (ring[i].Valid && ring[i].EntityId == entityId && ring[i].EventId == eventId)
                    return false;
            }
            ring[cursor] = new AudioEventKey { EntityId = entityId, EventId = eventId, Valid = true };
            cursor = (cursor + 1) % ring.Length;
            return true;
        }

        public readonly struct CombatAudioClipSet
        {
            public readonly AudioClip Fire, Reload, Metal, Ground, Environment;
            public CombatAudioClipSet(AudioClip fire, AudioClip reload, AudioClip metal, AudioClip ground, AudioClip env)
            {
                Fire = fire; Reload = reload; Metal = metal; Ground = ground; Environment = env;
            }
        }

        private void OnDestroy()
        {
            if (budgetCoordinator != null) budgetCoordinator.UnregisterCombatAudioCoordinator(this);
        }
    }
}
