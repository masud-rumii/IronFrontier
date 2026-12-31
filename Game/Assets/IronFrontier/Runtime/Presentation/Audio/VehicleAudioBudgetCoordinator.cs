using System.Collections.Generic;
using IronFrontier.Input;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Scene-level arbitrator enforcing the global real audio voice budget (&lt;= 28 inside
    /// AudioManager.m_RealVoiceCount = 32), single-AudioListener checks, distance-based priority,
    /// user-pause vs unfocused-window muting, and global VFX particle budget accounting (IF-009 / v0.16).
    /// Zero per-frame heap allocations; zero static mutable state across scenes.
    /// </summary>
    [DefaultExecutionOrder(250)]
    [DisallowMultipleComponent]
    public sealed class VehicleAudioBudgetCoordinator : MonoBehaviour
    {
        public const int DefaultMaxRealVoices = 28;
        public const int DefaultMaxActiveParticles = 500;

        [Header("Budgets")]
        [SerializeField, Range(4, 30)] private int maxRealVoices = DefaultMaxRealVoices;
        [SerializeField, Range(50, 1000)] private int maxActiveParticles = DefaultMaxActiveParticles;
        [SerializeField] private float priorityUpdateIntervalSeconds = 0.10f;

        [Header("Scene Dependencies")]
        [SerializeField] private VehicleAudioMixer mixer;
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private Transform listenerTransformOverride;

        [Header("Focus / Pause Policy")]
        [SerializeField] private bool allowUnfocusedAudioForDev;
        [SerializeField] private bool globalVfxEnabled = true;

        private readonly List<TrackedVehicleAudioRig> _audioRigs = new List<TrackedVehicleAudioRig>(16);
        private readonly List<TrackedVehicleVfxRig> _vfxRigs = new List<TrackedVehicleVfxRig>(16);
        private readonly List<float> _rigScores = new List<float>(16);
        private CombatVfxPool _combatVfxPool;
        private DestructionVfxPool _destructionVfxPool;
        private CombatAudioCoordinator _combatAudioCoordinator;
        private CrewVoiceCoordinator _crewVoiceCoordinator;

        public void RegisterCombatVfxPool(CombatVfxPool pool) => _combatVfxPool = pool;
        public void UnregisterCombatVfxPool(CombatVfxPool pool) { if (_combatVfxPool == pool) _combatVfxPool = null; }
        public void RegisterDestructionVfxPool(DestructionVfxPool pool) => _destructionVfxPool = pool;
        public void UnregisterDestructionVfxPool(DestructionVfxPool pool) { if (_destructionVfxPool == pool) _destructionVfxPool = null; }
        public void RegisterCombatAudioCoordinator(CombatAudioCoordinator coord) => _combatAudioCoordinator = coord;
        public void UnregisterCombatAudioCoordinator(CombatAudioCoordinator coord) { if (_combatAudioCoordinator == coord) _combatAudioCoordinator = null; }
        public void RegisterCrewVoiceCoordinator(CrewVoiceCoordinator coord) => _crewVoiceCoordinator = coord;
        public void UnregisterCrewVoiceCoordinator(CrewVoiceCoordinator coord) { if (_crewVoiceCoordinator == coord) _crewVoiceCoordinator = null; }
        private float _priorityTimer;
        private bool _hasFocus = true;
        private bool _isUserPaused;
        private bool _initializedCli;

        public VehicleAudioMixer AudioMixer => mixer;
        public int MaxRealVoices => maxRealVoices;
        public int MaxActiveParticles => maxActiveParticles;
        public int RegisteredAudioRigCount => _audioRigs.Count;
        public int RegisteredVfxRigCount => _vfxRigs.Count;
        public int ActiveRealVoiceCount { get; private set; }
        public int ActiveLoopVoiceCount { get; private set; }
        public int ActiveOneShotVoiceCount { get; private set; }
        public int ActiveParticleCount { get; private set; }
        public int CulledRemoteRigCount { get; private set; }
        public int DroppedVoiceRequests { get; private set; }
        public int ActiveAudioListenerCount { get; private set; }
        public bool AllowUnfocusedAudioForDev => allowUnfocusedAudioForDev;
        public bool GlobalVfxEnabled => globalVfxEnabled;
        public bool IsUserPaused => _isUserPaused;
        public bool IsFocused => _hasFocus;
        public bool IsUnfocusedMuted => !_hasFocus && !allowUnfocusedAudioForDev;
        public string ActiveProfileName => _audioRigs.Count > 0 && _audioRigs[0] != null && _audioRigs[0].AudioProfile != null
            ? _audioRigs[0].AudioProfile.profileId
            : "None";

        /// <summary>
        /// Pure static policy evaluation so focus/pause/mute invariants are unit-testable in EditMode.
        /// </summary>
        public static float EvaluateTargetListenerVolume(bool hasFocus, bool allowUnfocusedDev, bool masterMuted, float masterScale)
        {
            if (masterMuted) return 0f;
            if (!hasFocus && !allowUnfocusedDev) return 0f;
            return Mathf.Clamp01(masterScale);
        }

        public static VehicleAudioBudgetCoordinator FindOrCreateInScene()
        {
            var existing = FindAnyObjectByType<VehicleAudioBudgetCoordinator>();
            if (existing != null) return existing;
            var go = new GameObject("VehicleAudioBudgetCoordinator");
            return go.AddComponent<VehicleAudioBudgetCoordinator>();
        }

        public void Configure(VehicleAudioMixer audioMixer, PlayerInputReader reader, int voiceCap = DefaultMaxRealVoices, int particleCap = DefaultMaxActiveParticles)
        {
            mixer = audioMixer;
            inputReader = reader;
            maxRealVoices = Mathf.Clamp(voiceCap, 4, 30);
            maxActiveParticles = Mathf.Clamp(particleCap, 50, 1000);
        }

        public void SetAllowUnfocusedAudioForDev(bool allow)
        {
            allowUnfocusedAudioForDev = allow;
            ApplyListenerFocusAndPauseState();
        }

        public void SetUserPaused(bool paused)
        {
            _isUserPaused = paused;
            ApplyListenerFocusAndPauseState();
        }

        public void SetHasFocusForTest(bool hasFocus)
        {
            _hasFocus = hasFocus;
            ApplyListenerFocusAndPauseState();
        }

        public void SetGlobalVfxEnabled(bool enabled)
        {
            globalVfxEnabled = enabled;
            for (int i = 0; i < _vfxRigs.Count; i++)
            {
                if (_vfxRigs[i] != null) _vfxRigs[i].SetExternallyEnabled(enabled);
            }
        }

        public void SetMasterMuted(bool muted)
        {
            if (mixer != null) mixer.SetMuted(muted);
            ApplyListenerFocusAndPauseState();
        }

        public void RegisterAudioRig(TrackedVehicleAudioRig rig)
        {
            if (rig == null || _audioRigs.Contains(rig)) return;
            _audioRigs.Add(rig);
            _rigScores.Add(0f);
            RefreshPrioritiesAndCounts();
        }

        public void UnregisterAudioRig(TrackedVehicleAudioRig rig)
        {
            int idx = _audioRigs.IndexOf(rig);
            if (idx < 0) return;
            _audioRigs.RemoveAt(idx);
            _rigScores.RemoveAt(idx);
            RefreshPrioritiesAndCounts();
        }

        public void RegisterVfxRig(TrackedVehicleVfxRig rig)
        {
            if (rig == null || _vfxRigs.Contains(rig)) return;
            _vfxRigs.Add(rig);
            rig.SetExternallyEnabled(globalVfxEnabled);
        }

        public void UnregisterVfxRig(TrackedVehicleVfxRig rig)
        {
            _vfxRigs.Remove(rig);
        }

        public TrackedVehicleAudioRig GetLocalAudioRig()
        {
            for (int i = 0; i < _audioRigs.Count; i++)
            {
                TrackedVehicleAudioRig rig = _audioRigs[i];
                if (rig != null && rig.IsLocalVehicle) return rig;
            }
            return null;
        }

        public Vector3 GetListenerPosition()
        {
            if (listenerTransformOverride != null) return listenerTransformOverride.position;
            if (Camera.main != null) return Camera.main.transform.position;
            var listener = FindAnyObjectByType<AudioListener>();
            if (listener != null)
            {
                listenerTransformOverride = listener.transform;
                return listener.transform.position;
            }
            return Vector3.zero;
        }

        /// <summary>
        /// Checks whether an additional real voice can start without exceeding maxRealVoices.
        /// Counts all playing loops, crossfades, AND overlapping one-shots globally.
        /// </summary>
        public bool TryReserveVoice(bool isHighPriority, TrackedVehicleAudioRig requester)
        {
            RecountLiveVoices();
            if (ActiveRealVoiceCount < maxRealVoices)
            {
                ActiveRealVoiceCount++;
                return true;
            }

            if (isHighPriority && TryStealLowestPriorityRemoteVoice(requester))
            {
                RecountLiveVoices();
                if (ActiveRealVoiceCount < maxRealVoices)
                {
                    ActiveRealVoiceCount++;
                    return true;
                }
            }

            DroppedVoiceRequests++;
            return false;
        }

        public bool CanAddCrossfadeVoice()
        {
            RecountLiveVoices();
            return ActiveRealVoiceCount < maxRealVoices;
        }

        public int GetPerRigParticleAllowance()
        {
            int activeCount = Mathf.Max(1, _vfxRigs.Count);
            return Mathf.Max(12, maxActiveParticles / activeCount);
        }

        private void Awake()
        {
            if (mixer == null) mixer = GetComponent<VehicleAudioMixer>();
            if (mixer == null) mixer = gameObject.AddComponent<VehicleAudioMixer>();
            if (inputReader == null) inputReader = FindAnyObjectByType<PlayerInputReader>();
            _hasFocus = Application.isFocused || Application.isBatchMode;
            ApplyCliFlagsOnce();
            CountListeners();
            ApplyListenerFocusAndPauseState();
        }

        private void ApplyCliFlagsOnce()
        {
            if (_initializedCli) return;
            _initializedCli = true;
            if (!Application.isEditor && !Debug.isDebugBuild) return;
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-ironfrontier-audio-unfocused") allowUnfocusedAudioForDev = true;
                else if (args[i] == "-ironfrontier-audio-mute" && mixer != null) mixer.SetMuted(true);
                else if (args[i] == "-ironfrontier-vfx-off") globalVfxEnabled = false;
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            _hasFocus = hasFocus || Application.isBatchMode;
            ApplyListenerFocusAndPauseState();
        }

        private void OnEnable()
        {
            CountListeners();
            ApplyListenerFocusAndPauseState();
        }

        private void LateUpdate()
        {
            if (inputReader != null)
            {
                bool paused = inputReader.IsPaused;
                if (paused != _isUserPaused)
                {
                    _isUserPaused = paused;
                    ApplyListenerFocusAndPauseState();
                }
            }

            if (mixer != null) mixer.ApplyNowIfDirty();

            _priorityTimer += Time.unscaledDeltaTime;
            if (_priorityTimer >= priorityUpdateIntervalSeconds)
            {
                _priorityTimer = 0f;
                RefreshPrioritiesAndCounts();
            }
            else
            {
                RecountLiveVoices();
            }

            // Hard safety clamp every frame so concurrent triggers cannot overshoot 28 real voices.
            EnforceHardVoiceCap();
            UpdateParticleCounts();
        }

        private void ApplyListenerFocusAndPauseState()
        {
            bool muted = mixer != null && mixer.IsMuted;
            float scale = mixer != null ? mixer.MasterScale : 1f;
            float targetVol = EvaluateTargetListenerVolume(_hasFocus, allowUnfocusedAudioForDev, muted, mixer != null && mixer.HasMixerAsset ? 1f : scale);
            AudioListener.volume = targetVol;
            AudioListener.pause = _isUserPaused;
        }

        public void CountListeners()
        {
            AudioListener[] listeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
            ActiveAudioListenerCount = listeners != null ? listeners.Length : 0;
        }

        public void RefreshPrioritiesAndCounts()
        {
            Vector3 listenerPos = GetListenerPosition();
            int n = _audioRigs.Count;
            _rigScores.Clear();
            for (int i = 0; i < n; i++)
            {
                TrackedVehicleAudioRig rig = _audioRigs[i];
                if (rig == null)
                {
                    _rigScores.Add(float.MaxValue);
                    continue;
                }
                float d2 = (rig.transform.position - listenerPos).sqrMagnitude;
                // Local vehicle always wins priority slot 0.
                float score = rig.IsLocalVehicle ? -1f : d2;
                _rigScores.Add(score);
            }

            // Insertion sort (tiny N <= 16, zero allocations).
            for (int i = 1; i < n; i++)
            {
                TrackedVehicleAudioRig rigKey = _audioRigs[i];
                float scoreKey = _rigScores[i];
                int j = i - 1;
                while (j >= 0 && _rigScores[j] > scoreKey)
                {
                    _audioRigs[j + 1] = _audioRigs[j];
                    _rigScores[j + 1] = _rigScores[j];
                    j--;
                }
                _audioRigs[j + 1] = rigKey;
                _rigScores[j + 1] = scoreKey;
            }

            int remainingBudget = maxRealVoices;
            int culled = 0;
            for (int i = 0; i < n; i++)
            {
                TrackedVehicleAudioRig rig = _audioRigs[i];
                if (rig == null) continue;
                float dist = rig.IsLocalVehicle ? 0f : Mathf.Sqrt(Mathf.Max(0f, _rigScores[i]));
                float maxDist = rig.AudioProfile != null ? rig.AudioProfile.maxDistanceM : 95f;
                int desired = rig.IsLocalVehicle ? 7 : 4;
                if (!rig.IsLocalVehicle && dist > maxDist)
                {
                    rig.SetBudgetAllowance(0, dist);
                    culled++;
                }
                else if (remainingBudget >= 2)
                {
                    int grant = Mathf.Min(desired, remainingBudget);
                    rig.SetBudgetAllowance(grant, dist);
                    remainingBudget -= grant;
                }
                else
                {
                    rig.SetBudgetAllowance(0, dist);
                    culled++;
                }
            }

            CulledRemoteRigCount = culled;
            RecountLiveVoices();
        }

        private void RecountLiveVoices()
        {
            int loops = 0;
            int shots = 0;
            for (int i = 0; i < _audioRigs.Count; i++)
            {
                TrackedVehicleAudioRig rig = _audioRigs[i];
                if (rig == null) continue;
                loops += rig.PlayingLoopCount;
                shots += rig.PlayingOneShotCount;
            }
            int combatShots = _combatAudioCoordinator != null ? _combatAudioCoordinator.ActiveVoiceCount : 0;
            int crewShots = _crewVoiceCoordinator != null ? _crewVoiceCoordinator.ActiveVoiceCount : 0;
            ActiveLoopVoiceCount = loops;
            ActiveOneShotVoiceCount = shots + combatShots + crewShots;
            ActiveRealVoiceCount = loops + shots + combatShots + crewShots;
        }

        private bool TryStealLowestPriorityRemoteVoice(TrackedVehicleAudioRig requester)
        {
            for (int i = _audioRigs.Count - 1; i >= 0; i--)
            {
                TrackedVehicleAudioRig rig = _audioRigs[i];
                if (rig == null || rig == requester || rig.IsLocalVehicle) continue;
                if (rig.StopOneLowestPriorityLoop()) return true;
            }
            return false;
        }

        private void EnforceHardVoiceCap()
        {
            if (ActiveRealVoiceCount <= maxRealVoices) return;
            int guard = 0;
            while (ActiveRealVoiceCount > maxRealVoices && guard < 32)
            {
                guard++;
                if (!TryStealLowestPriorityRemoteVoice(null))
                {
                    break;
                }
                RecountLiveVoices();
            }
        }

        private void UpdateParticleCounts()
        {
            int total = 0;
            int allowance = GetPerRigParticleAllowance();
            for (int i = 0; i < _vfxRigs.Count; i++)
            {
                TrackedVehicleVfxRig rig = _vfxRigs[i];
                if (rig == null) continue;
                rig.SetMaxParticleBudget(allowance);
                total += rig.ActiveParticleCount;
            }
            int combatParts = _combatVfxPool != null ? _combatVfxPool.ActiveParticleCount : 0;
            int destParts = _destructionVfxPool != null ? _destructionVfxPool.ActiveParticleCount : 0;
            ActiveParticleCount = total + combatParts + destParts;
        }

        private void OnDisable()
        {
            AudioListener.pause = false;
            AudioListener.volume = 1f;
        }
    }
}
