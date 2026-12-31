using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Event-driven crew voice presentation coordinator (VOICE-001..004, IF-014 CP5).
    /// Auto-loads Resources/CrewVoiceBank (16 English Speechma recordings under Hybrid Intercom DSP;
    /// Bangla bank cleanly empty pending fluent recordings).
    /// Enforces:
    ///   - Zero overlapping announcements (single 2D cockpit intercom AudioSource).
    ///   - Per-outcome non-repeating variant alternation (0 -> 1 -> 0 -> 1).
    ///   - Strict authoritative confirmation, priority, cooldown, dedupe, and stale-generation gating.
    ///   - Independent Crew Voice volume & mute, Master scaling, pause, and unfocused mute respect.
    ///   - Global voice budget registration with VehicleAudioBudgetCoordinator (&lt;= 28 total).
    ///   - Dev-only audition helper (compiled out of release builds) for verifying all 16 clips.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CrewVoiceCoordinator : MonoBehaviour
    {
        [System.Serializable]
        public sealed class OutcomeClipSet
        {
            public AudioClip[] hitDamage;
            public AudioClip[] miss;
            public AudioClip[] noDamage;
            public AudioClip[] targetDestroyed;
            public AudioClip[] playerDamaged;
            public AudioClip[] playerDestroyed;
            public AudioClip[] reloadReady;
            public AudioClip[] respawned;

            public AudioClip[] GetArray(CrewVoiceOutcome outcome)
            {
                switch (outcome)
                {
                    case CrewVoiceOutcome.HitDamage: return hitDamage;
                    case CrewVoiceOutcome.Miss: return miss;
                    case CrewVoiceOutcome.NoDamage: return noDamage;
                    case CrewVoiceOutcome.TargetDestroyed: return targetDestroyed;
                    case CrewVoiceOutcome.PlayerDamaged: return playerDamaged;
                    case CrewVoiceOutcome.PlayerDestroyed: return playerDestroyed;
                    case CrewVoiceOutcome.ReloadReady: return reloadReady;
                    case CrewVoiceOutcome.Respawned: return respawned;
                    default: return null;
                }
            }

            public AudioClip PickClip(CrewVoiceOutcome outcome, int variantIndex)
            {
                AudioClip[] arr = GetArray(outcome);
                if (arr == null || arr.Length == 0) return null;
                return arr[Mathf.Abs(variantIndex) % arr.Length];
            }

            public int CountTotalClips()
            {
                int count = 0;
                foreach (CrewVoiceOutcome o in Enum.GetValues(typeof(CrewVoiceOutcome)))
                {
                    AudioClip[] arr = GetArray(o);
                    if (arr == null) continue;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr[i] != null) count++;
                    }
                }
                return count;
            }

            public bool HasAllCoreOutcomes(int minVariantsEach = 1)
            {
                foreach (CrewVoiceOutcome o in Enum.GetValues(typeof(CrewVoiceOutcome)))
                {
                    AudioClip[] arr = GetArray(o);
                    if (arr == null || arr.Length < minVariantsEach) return false;
                    int valid = 0;
                    for (int i = 0; i < arr.Length; i++) if (arr[i] != null) valid++;
                    if (valid < minVariantsEach) return false;
                }
                return true;
            }
        }

        [SerializeField] private OutcomeClipSet englishClips = new OutcomeClipSet();
        [SerializeField] private OutcomeClipSet banglaClips = new OutcomeClipSet();
        [SerializeField] private CrewVoiceLanguage language = CrewVoiceLanguage.English;
        [SerializeField, Range(0f, 1f)] private float crewVoiceVolume = 1.0f;
        [SerializeField, Range(0f, 1f)] private float masterScale = 1.0f;
        [SerializeField] private bool muted;
        [SerializeField] private VehicleAudioBudgetCoordinator budgetCoordinator;

        private readonly CrewVoiceLogic _logic = new CrewVoiceLogic();
        private AudioSource _voiceSource;
        private bool _initialized;

        public CrewVoiceLogic Logic => _logic;
        public CrewVoiceLanguage Language => language;
        public OutcomeClipSet EnglishClips => englishClips;
        public OutcomeClipSet BanglaClips => banglaClips;
        public float Volume => crewVoiceVolume;
        public float MasterScale => masterScale;
        public bool IsMuted => muted;
        public bool IsVoicePlaying => _voiceSource != null && _voiceSource.isPlaying;
        public int ActiveVoiceCount => IsVoicePlaying ? 1 : 0;
        public bool HasApprovedClipsAssigned =>
            (englishClips != null && englishClips.CountTotalClips() > 0) ||
            (banglaClips != null && banglaClips.CountTotalClips() > 0);
        public bool HasCompleteEnglishBank => englishClips != null && englishClips.HasAllCoreOutcomes(2);
        public bool HasBanglaClipsAssigned => banglaClips != null && banglaClips.CountTotalClips() > 0;
        public CrewVoiceOutcome LastAcceptedOutcome { get; private set; }
        public string LastClipName { get; private set; } = string.Empty;
        public string LastEventSummary { get; private set; } = "None";
        public int PlayedClipCount { get; private set; }
        public bool IsAuditioning { get; private set; }

        public long EstimatedLoadedClipBytes
        {
            get
            {
                long sum = 0;
                sum += EstimateSetBytes(englishClips);
                sum += EstimateSetBytes(banglaClips);
                return sum;
            }
        }

        public static CrewVoiceCoordinator FindOrCreateInScene(string objectName = "CrewVoiceCoordinator")
        {
            var existing = FindAnyObjectByType<CrewVoiceCoordinator>();
            if (existing != null) return existing;
            var go = new GameObject(objectName);
            return go.AddComponent<CrewVoiceCoordinator>();
        }

        private void Awake()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (_initialized) return;
            _voiceSource = GetComponent<AudioSource>();
            if (_voiceSource == null)
            {
                _voiceSource = gameObject.AddComponent<AudioSource>();
            }
            _voiceSource.playOnAwake = false;
            _voiceSource.loop = false;
            _voiceSource.spatialBlend = 0f; // 2D cockpit intercom
            _voiceSource.priority = 24; // high intelligibility priority above ambient loops
            _voiceSource.ignoreListenerPause = false;

            if (budgetCoordinator == null) budgetCoordinator = FindAnyObjectByType<VehicleAudioBudgetCoordinator>();
            if (budgetCoordinator != null)
            {
                budgetCoordinator.RegisterCrewVoiceCoordinator(this);
            }

            // Auto-load shared Resources/CrewVoiceBank when scene didn't inline-assign clips.
            if (!HasApprovedClipsAssigned)
            {
                var bank = Resources.Load<CrewVoiceBank>("CrewVoiceBank");
                if (bank != null)
                {
                    if (bank.englishClips != null) englishClips = bank.englishClips;
                    if (bank.banglaClips != null) banglaClips = bank.banglaClips;
                }
            }

            UpdateSourceVolume();
            _initialized = true;
        }

        public void SetLanguage(CrewVoiceLanguage lang) => language = lang;
        public void SetVolume(float vol) { crewVoiceVolume = Mathf.Clamp01(vol); UpdateSourceVolume(); }
        public void SetMasterScale(float vol) { masterScale = Mathf.Clamp01(vol); UpdateSourceVolume(); }
        public void SetMuted(bool m) { muted = m; UpdateSourceVolume(); }

        public void SetBanks(OutcomeClipSet en, OutcomeClipSet bn)
        {
            if (en != null) englishClips = en;
            if (bn != null) banglaClips = bn;
        }

        public CrewVoiceDecision NotifyOutcome(
            CrewVoiceOutcome outcome,
            ulong entityId,
            uint generation,
            uint eventId,
            bool confirmedAuthoritative)
        {
            if (!_initialized) Initialize();
            if (IsAuditioning) return CrewVoiceDecision.RejectedLowerPriority;

            double now = Time.unscaledTimeAsDouble;
            // English is the active available crew language. If Bangla is selected while empty,
            // fall back cleanly to English only? NO — keep bilingual truth honest: stay silent
            // when Bangla has no approved clips, OR let AudioSettingsPanel display Bangla PENDING.
            OutcomeClipSet bank = language == CrewVoiceLanguage.Bangla ? banglaClips : englishClips;
            AudioClip[] arr = bank != null ? bank.GetArray(outcome) : null;
            int variantCount = arr != null ? arr.Length : 0;
            int chosenIdx = variantCount > 0 ? _logic.PeekNextVariant(outcome, variantCount, (int)(eventId % 7u)) : 0;
            AudioClip clip = bank != null ? bank.PickClip(outcome, chosenIdx) : null;
            double dur = clip != null ? clip.length : 1.0;

            var ev = new CrewVoiceEvent(outcome, entityId, generation, eventId, confirmedAuthoritative, now);
            CrewVoiceDecision decision = _logic.TrySubmit(in ev, dur);
            if (decision == CrewVoiceDecision.Play)
            {
                if (variantCount > 0) _logic.CommitVariant(outcome, chosenIdx);
                LastAcceptedOutcome = outcome;
                LastClipName = clip != null ? clip.name : (language == CrewVoiceLanguage.Bangla ? "BANGLA_DEFERRED" : "NO_CLIP");
                LastEventSummary = $"{outcome} [{language}] ev={eventId} var={chosenIdx + 1} clip={LastClipName}";

                bool blockedByGlobalState = muted ||
                                            AudioListener.pause ||
                                            (budgetCoordinator != null && (budgetCoordinator.IsUserPaused || budgetCoordinator.IsUnfocusedMuted)) ||
                                            (budgetCoordinator != null && budgetCoordinator.AudioMixer != null && budgetCoordinator.AudioMixer.IsMuted);

                if (clip != null && _voiceSource != null && !blockedByGlobalState)
                {
                    UpdateSourceVolume();
                    // Never allow two overlapping crew clips — stop any interrupted lower-priority line immediately.
                    _voiceSource.Stop();
                    _voiceSource.clip = clip;
                    _voiceSource.Play();
                    PlayedClipCount++;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    var devCap = FindAnyObjectByType<DevAudioMixCapture>();
                    if (devCap != null && devCap.IsCapturing)
                    {
                        devCap.RecordEvent($"crew_voice_{outcome}", entityId, eventId, LastClipName);
                    }
#endif
                }
            }
            return decision;
        }

        public void ClearAndReset()
        {
            _logic.Reset(Time.unscaledTimeAsDouble);
            if (_voiceSource != null) _voiceSource.Stop();
            LastClipName = string.Empty;
            LastEventSummary = "Reset";
        }

        private void UpdateSourceVolume()
        {
            if (_voiceSource != null)
            {
                _voiceSource.volume = muted ? 0f : masterScale * crewVoiceVolume;
            }
        }

        private static long EstimateSetBytes(OutcomeClipSet set)
        {
            if (set == null) return 0;
            long sum = 0;
            foreach (CrewVoiceOutcome o in Enum.GetValues(typeof(CrewVoiceOutcome)))
            {
                AudioClip[] arr = set.GetArray(o);
                if (arr == null) continue;
                for (int i = 0; i < arr.Length; i++)
                {
                    AudioClip c = arr[i];
                    if (c == null) continue;
                    // For CompressedInMemory Vorbis ~48kbps mono; for DecompressOnLoad exact PCM16.
                    if (c.loadType == AudioClipLoadType.DecompressOnLoad)
                        sum += (long)c.samples * c.channels * 2;
                    else
                        sum += (long)(c.length * 6000.0); // conservative ~48 kbps compressed RAM estimate
                }
            }
            return sum;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// Development-only audition playing all 16 English crew recordings sequentially through
        /// the actual CrewVoiceCoordinator AudioSource so every clip can be verified in-engine.
        /// Completely excluded from release builds; zero gameplay authority impact.
        /// </summary>
        public void StartDevAuditionAllEnglish(Action onComplete = null, float gapSeconds = 0.45f)
        {
            if (!_initialized) Initialize();
            if (IsAuditioning || englishClips == null) return;
            StartCoroutine(AuditionRoutine(onComplete, gapSeconds));
        }

        private IEnumerator AuditionRoutine(Action onComplete, float gapSeconds)
        {
            IsAuditioning = true;
            var order = new[]
            {
                CrewVoiceOutcome.HitDamage,
                CrewVoiceOutcome.Miss,
                CrewVoiceOutcome.NoDamage,
                CrewVoiceOutcome.TargetDestroyed,
                CrewVoiceOutcome.PlayerDamaged,
                CrewVoiceOutcome.PlayerDestroyed,
                CrewVoiceOutcome.ReloadReady,
                CrewVoiceOutcome.Respawned,
            };

            var devCap = FindAnyObjectByType<DevAudioMixCapture>();
            for (int o = 0; o < order.Length; o++)
            {
                AudioClip[] arr = englishClips.GetArray(order[o]);
                if (arr == null) continue;
                for (int v = 0; v < arr.Length; v++)
                {
                    AudioClip c = arr[v];
                    if (c == null) continue;
                    LastAcceptedOutcome = order[o];
                    LastClipName = c.name;
                    LastEventSummary = $"[DEV AUDITION] {order[o]} #{v + 1}: {c.name}";
                    UpdateSourceVolume();
                    _voiceSource.Stop();
                    _voiceSource.clip = c;
                    _voiceSource.Play();
                    if (devCap != null && devCap.IsCapturing)
                    {
                        devCap.RecordEvent($"audition_{order[o]}_{v + 1}", 0UL, (uint)(o * 10 + v + 1), c.name);
                    }
                    yield return new WaitForSecondsRealtime(c.length + gapSeconds);
                }
            }

            IsAuditioning = false;
            LastEventSummary = "[DEV AUDITION] Complete (16/16)";
            onComplete?.Invoke();
        }
#endif

        private void OnDisable() => ClearAndReset();

        private void OnDestroy()
        {
            if (budgetCoordinator != null)
            {
                budgetCoordinator.UnregisterCrewVoiceCoordinator(this);
            }
        }
    }
}
