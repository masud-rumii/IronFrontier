using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.Audio;

namespace IronFrontier.Presentation
{
    public enum EnginePreviewState
    {
        None = 0,
        Startup = 1,
        Shutdown = 2,
        Resuming = 3
    }

    /// <summary>
    /// Reusable, strictly read-only per-vehicle audio rig (IF-009 / v0.16).
    /// Consumes interpolated TrackedVehicleAimStateSnapshot without touching simulation or network DTOs.
    ///
    /// - Persistent preallocated AudioSource pool (zero runtime AddComponent allocations).
    /// - Continuous turbine idle/load crossfade driven by presentation-only intensity (no false RPM/ignition).
    /// - Independent forward/reverse/neutral-turn mechanical track audio.
    /// - Prompt-stopping turret traverse &amp; barrel elevation servo loops.
    /// - Budget-aware surface transitions (2-source crossfade when budget permits, else fade-out/swap/fade-in).
    /// - Event-gated suspension creaks &amp; edge-triggered obstacle-contact thuds (no wall-press spam).
    /// - Complete suppression of phantom audio on spawn, reconnect, and RecoveredThisTick snaps.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrackedVehicleAudioRig : MonoBehaviour
    {
        [SerializeField] private TrackedVehicleAudioProfile audioProfile;
        [SerializeField] private VehicleAudioBudgetCoordinator budgetCoordinator;
        [SerializeField] private Transform audioRoot;

        private AudioSource _idleSrc;
        private AudioSource _loadSrc;
        private AudioSource _trackSrc;
        private AudioSource _turretServoSrc;
        private AudioSource _barrelServoSrc;
        private AudioSource _surfaceSrcA;
        private AudioSource _surfaceSrcB;
        private AudioSource _enginePreviewSrc;
        private AudioSource _mechOneShotSrc;
        private AudioSource _impactOneShotSrc;

        private bool _initialized;
        private bool _isLocal;
        private bool _enginePowered = true;
        private bool _hasPrevState;
        private bool _prevBlocked;
        private bool _useSurfaceA = true;
        private bool _pendingSingleSwap;
        private SurfaceType _activeSurface = SurfaceType.Default;
        private SurfaceType _pendingSurface = SurfaceType.Default;

        private float _engineIntensity;
        private float _idleGain;
        private float _loadGain;
        private float _trackGain;
        private float _turretServoGain;
        private float _barrelServoGain;
        private float _surfaceAGain;
        private float _surfaceBGain;
        private float _turretIdleTimer;
        private float _barrelIdleTimer;
        private float _suspensionCooldown;
        private float _impactCooldown;

        private float _prevTurretYawDeg;
        private float _prevBarrelPitchDeg;
        private float _prevForwardSpeed;
        private float _prevAvgCompression;
        private Vector3 _prevPosition;

        private int _allowedVoices = 7;
        private float _distanceToListenerM;
        private float _rigGainMultiplier = 1f;
        private int _suspRoundRobin;
        private int _impactRoundRobin;
        private bool _startupPlayedOnce;
        private EnginePreviewState _previewState = EnginePreviewState.None;
        private bool _previewIsSpawnCue;
        private float _previewElapsed;
        private float _previewDuration;
        private float _shutdownHoldRemaining;
        private float _engineDuckMultiplier = 1f;
        private float _previewStatusClearTimer;
        private string _lastPreviewStatus = "Idle";

        public TrackedVehicleAudioProfile AudioProfile => audioProfile;
        public VehicleAudioBudgetCoordinator BudgetCoordinator => budgetCoordinator;
        public bool IsLocalVehicle => _isLocal;
        public bool IsEnginePowered => _enginePowered;
        public float EngineIntensity => _engineIntensity;
        public float DistanceToListenerM => _distanceToListenerM;
        public int AllowedVoices => _allowedVoices;
        public SurfaceType ActiveSurface => _activeSurface;
        public bool IsTurretServoActive => _turretServoSrc != null && _turretServoSrc.isPlaying && _turretServoGain > 0.005f;
        public bool IsBarrelServoActive => _barrelServoSrc != null && _barrelServoSrc.isPlaying && _barrelServoGain > 0.005f;
        public int TriggeredImpactCount { get; private set; }
        public int TriggeredSuspensionCount { get; private set; }
        public int TriggeredStartupCount { get; private set; }
        public int TriggeredShutdownCount { get; private set; }
        public int RejectedPreviewCount { get; private set; }
        public EnginePreviewState ActiveEnginePreviewState => _previewState;
        public float PreviewElapsedSeconds => _previewElapsed;
        public float PreviewDurationSeconds => _previewDuration;
        public float EngineDuckMultiplier => _engineDuckMultiplier;
        public bool IsEnginePreviewPlaying => _enginePreviewSrc != null && _enginePreviewSrc.isPlaying;
        public bool IsPreviewSpawnCue => _previewIsSpawnCue;
        public string LastPreviewStatus => _lastPreviewStatus;
        public AudioSource EnginePreviewSource => _enginePreviewSrc;
        public AudioSource MechOneShotSource => _mechOneShotSrc;
        public bool LastSurfaceUsedTwoSourceCrossfade { get; private set; }
        public float CurrentIdleVolume => _idleGain;
        public float CurrentLoadVolume => _loadGain;
        public float CurrentTrackVolume => _trackGain;

        public int PlayingLoopCount =>
            CountPlaying(_idleSrc) + CountPlaying(_loadSrc) + CountPlaying(_trackSrc) +
            CountPlaying(_turretServoSrc) + CountPlaying(_barrelServoSrc) +
            CountPlaying(_surfaceSrcA) + CountPlaying(_surfaceSrcB);

        public int PlayingOneShotCount =>
            CountPlaying(_enginePreviewSrc) + CountPlaying(_mechOneShotSrc) + CountPlaying(_impactOneShotSrc);

        public int TotalPlayingVoiceCount => PlayingLoopCount + PlayingOneShotCount;

        public void Configure(TrackedVehicleAudioProfile profile, VehicleAudioBudgetCoordinator coordinator = null, Transform root = null)
        {
            audioProfile = profile;
            budgetCoordinator = coordinator;
            audioRoot = root;
            if (_initialized)
            {
                AssignClipsAndGroups();
            }
        }

        public void SetBudgetAllowance(int maxVoicesForRig, float distanceM)
        {
            _allowedVoices = Mathf.Max(0, maxVoicesForRig);
            _distanceToListenerM = distanceM;
            if (_allowedVoices == 0)
            {
                StopAllLoopsImmediate();
            }
        }

        public void Initialize(bool isLocalVehicle = true)
        {
            if (audioProfile == null) return;
            _isLocal = isLocalVehicle;

            if (budgetCoordinator == null)
            {
                budgetCoordinator = VehicleAudioBudgetCoordinator.FindOrCreateInScene();
            }

            if (!_initialized)
            {
                Transform parent = audioRoot != null ? audioRoot : transform;
                _idleSrc = CreateSource(parent, "Audio_EngineIdle", loop: true, priority: 32);
                _loadSrc = CreateSource(parent, "Audio_EngineLoad", loop: true, priority: 40);
                _trackSrc = CreateSource(parent, "Audio_TrackRoll", loop: true, priority: 48);
                _turretServoSrc = CreateSource(parent, "Audio_TurretServo", loop: true, priority: 96);
                _barrelServoSrc = CreateSource(parent, "Audio_BarrelServo", loop: true, priority: 104);
                _surfaceSrcA = CreateSource(parent, "Audio_SurfaceA", loop: true, priority: 80);
                _surfaceSrcB = CreateSource(parent, "Audio_SurfaceB", loop: true, priority: 84);
                _enginePreviewSrc = CreateSource(parent, "Audio_EnginePreview", loop: false, priority: 28);
                _mechOneShotSrc = CreateSource(parent, "Audio_OneShotMech", loop: false, priority: 72);
                _impactOneShotSrc = CreateSource(parent, "Audio_OneShotImpact", loop: false, priority: 24);
                _initialized = true;
            }

            AssignClipsAndGroups();
            ApplySpatialSettings();
            if (budgetCoordinator != null) budgetCoordinator.RegisterAudioRig(this);
        }

        private void OnEnable()
        {
            if (_initialized && budgetCoordinator != null)
            {
                budgetCoordinator.RegisterAudioRig(this);
            }
        }

        private void OnDisable()
        {
            StopAllAudio();
            if (budgetCoordinator != null)
            {
                budgetCoordinator.UnregisterAudioRig(this);
            }
        }

        private void OnDestroy()
        {
            StopAllAudio();
            if (budgetCoordinator != null)
            {
                budgetCoordinator.UnregisterAudioRig(this);
            }
        }

        public void SetIsLocalVehicle(bool isLocal)
        {
            if (_isLocal == isLocal && _initialized) return;
            _isLocal = isLocal;
            if (_initialized) ApplySpatialSettings();
        }

        /// <summary>
        /// Controls engine power lifecycle (e.g., neutralized vehicles silence continuous idle/load
        /// loops and active previews immediately; arena reset restores power cleanly).
        /// </summary>
        public void SetEnginePowered(bool powered)
        {
            if (_enginePowered == powered) return;
            _enginePowered = powered;
            if (!powered)
            {
                _idleGain = 0f;
                _loadGain = 0f;
                _turretServoGain = 0f;
                _barrelServoGain = 0f;
                if (_idleSrc != null) _idleSrc.Stop();
                if (_loadSrc != null) _loadSrc.Stop();
                if (_turretServoSrc != null) _turretServoSrc.Stop();
                if (_barrelServoSrc != null) _barrelServoSrc.Stop();
                if (_previewState != EnginePreviewState.None)
                {
                    ResetEnginePreviewState("Neutralized");
                }
            }
            else
            {
                _lastPreviewStatus = "Idle";
            }
        }

        public bool TriggerStartupPreview() => TriggerEnginePreview(EnginePreviewState.Startup, isSpawnCue: false);

        public bool TriggerShutdownPreview() => TriggerEnginePreview(EnginePreviewState.Shutdown, isSpawnCue: false);

        private bool TriggerEnginePreview(EnginePreviewState targetState, bool isSpawnCue)
        {
            AudioClip clip = audioProfile != null
                ? (targetState == EnginePreviewState.Startup ? audioProfile.engineStartupClip : audioProfile.engineShutdownClip)
                : null;
            if (!CanPlayEnginePreview(clip, out string blockReason))
            {
                RejectedPreviewCount++;
                _lastPreviewStatus = $"Blocked ({blockReason})";
                _previewStatusClearTimer = 2.5f;
                return false;
            }

            // Retrigger safety: reuse the preview source's existing voice slot so rapid J/K never overlaps.
            bool alreadyHoldingSlot = _enginePreviewSrc != null && _enginePreviewSrc.isPlaying;
            if (alreadyHoldingSlot)
            {
                _enginePreviewSrc.Stop();
            }
            else if (budgetCoordinator != null && !budgetCoordinator.TryReserveVoice(isHighPriority: true, this))
            {
                RejectedPreviewCount++;
                _lastPreviewStatus = "Blocked (Budget)";
                _previewStatusClearTimer = 2.5f;
                return false;
            }

            float baseVol = targetState == EnginePreviewState.Startup ? audioProfile.startupVolume : audioProfile.shutdownVolume;
            float engineBusScale = targetState == EnginePreviewState.Startup ? audioProfile.engineBusGain : 1f;
            float distScale = _isLocal ? 1f : audioProfile.remoteGainScale;
            float vol = Mathf.Clamp01(baseVol) * engineBusScale * GetBusFactor(BusType.Engine) * _rigGainMultiplier * distScale;

            PlayOneShotOn(_enginePreviewSrc, clip, vol, 1f);
            _previewState = targetState;
            _previewIsSpawnCue = isSpawnCue;
            _previewElapsed = 0f;
            _previewDuration = Mathf.Max(0.05f, clip.length);
            _shutdownHoldRemaining = targetState == EnginePreviewState.Shutdown
                ? Mathf.Max(0f, audioProfile.previewShutdownSilenceHoldSeconds)
                : 0f;
            _previewStatusClearTimer = 0f;
            _lastPreviewStatus = targetState == EnginePreviewState.Startup
                ? (isSpawnCue ? "Spawn Startup" : "Startup")
                : "Shutdown";

            if (targetState == EnginePreviewState.Startup) TriggeredStartupCount++;
            else TriggeredShutdownCount++;
            return true;
        }

        private bool CanPlayEnginePreview(AudioClip clip, out string reason)
        {
            if (!_initialized || audioProfile == null || _enginePreviewSrc == null)
            {
                reason = "Not Ready";
                return false;
            }
            if (clip == null)
            {
                reason = "No Clip";
                return false;
            }
            if (_allowedVoices == 0)
            {
                reason = "Budget";
                return false;
            }
            if (AudioListener.pause || (budgetCoordinator != null && budgetCoordinator.IsUserPaused))
            {
                reason = "Paused";
                return false;
            }
            if (budgetCoordinator != null && budgetCoordinator.IsUnfocusedMuted)
            {
                reason = "Unfocused";
                return false;
            }
            VehicleAudioMixer m = budgetCoordinator != null ? budgetCoordinator.AudioMixer : null;
            if (m != null && m.IsMuted)
            {
                reason = "Muted";
                return false;
            }
            if (m != null && m.EngineScale <= 0.001f)
            {
                reason = "Engine Vol 0";
                return false;
            }
            reason = null;
            return true;
        }

        private void ResetEnginePreviewState(string status = "Idle")
        {
            if (_enginePreviewSrc != null) _enginePreviewSrc.Stop();
            _previewState = EnginePreviewState.None;
            _previewIsSpawnCue = false;
            _previewElapsed = 0f;
            _previewDuration = 0f;
            _shutdownHoldRemaining = 0f;
            _engineDuckMultiplier = 1f;
            _previewStatusClearTimer = 0f;
            _lastPreviewStatus = status;
        }

        private void UpdateEnginePreview(float stepDt, float engBus, float distScale)
        {
            if (_previewStatusClearTimer > 0f && _previewState == EnginePreviewState.None)
            {
                _previewStatusClearTimer -= stepDt;
                if (_previewStatusClearTimer <= 0f)
                {
                    _previewStatusClearTimer = 0f;
                    _lastPreviewStatus = "Idle";
                }
            }

            if (_previewState == EnginePreviewState.None)
            {
                _engineDuckMultiplier = 1f;
                return;
            }

            bool isPaused = AudioListener.pause || (budgetCoordinator != null && budgetCoordinator.IsUserPaused);
            if (isPaused)
            {
                // Hold elapsed timer and duck state while paused so resuming Esc stays in sync.
                return;
            }

            VehicleAudioMixer m = budgetCoordinator != null ? budgetCoordinator.AudioMixer : null;
            bool isMuted = m != null && m.IsMuted;
            bool isUnfocusedMuted = budgetCoordinator != null && budgetCoordinator.IsUnfocusedMuted;
            if (isMuted || isUnfocusedMuted || _allowedVoices == 0)
            {
                string reason = isMuted ? "Muted" : (isUnfocusedMuted ? "Unfocused" : "Budget");
                ResetEnginePreviewState($"Stopped ({reason})");
                _previewStatusClearTimer = 2.0f;
                return;
            }

            float duckFadeRate = 1f / Mathf.Max(0.05f, audioProfile.previewDuckFadeOutSeconds);
            float resumeFadeRate = 1f / Mathf.Max(0.05f, audioProfile.previewResumeFadeInSeconds);

            if (_previewState == EnginePreviewState.Startup || _previewState == EnginePreviewState.Shutdown)
            {
                _previewElapsed += stepDt;
                bool clipStoppedEarly = _previewElapsed >= 0.15f && (_enginePreviewSrc == null || !_enginePreviewSrc.isPlaying);
                bool clipDone = _previewElapsed >= _previewDuration || clipStoppedEarly;

                if (_enginePreviewSrc != null && _enginePreviewSrc.isPlaying)
                {
                    float baseVol = _previewState == EnginePreviewState.Startup ? audioProfile.startupVolume : audioProfile.shutdownVolume;
                    float engineBusScale = _previewState == EnginePreviewState.Startup ? audioProfile.engineBusGain : 1f;
                    _enginePreviewSrc.volume = Mathf.Clamp01(baseVol) * engineBusScale * GetBusFactor(BusType.Engine) * _rigGainMultiplier * distScale;
                }

                if (_previewState == EnginePreviewState.Startup)
                {
                    // Crossfade continuous idle/load back in smoothly during the final fade tail of the startup clip.
                    float remaining = _previewDuration - _previewElapsed;
                    float targetDuck = !clipDone && remaining > audioProfile.previewResumeFadeInSeconds ? 0f : 1f;
                    float rate = targetDuck < _engineDuckMultiplier ? duckFadeRate : resumeFadeRate;
                    _engineDuckMultiplier = Mathf.MoveTowards(_engineDuckMultiplier, targetDuck, stepDt * rate);
                    if (clipDone)
                    {
                        _previewState = EnginePreviewState.Resuming;
                        _lastPreviewStatus = "Resuming";
                    }
                }
                else
                {
                    _engineDuckMultiplier = Mathf.MoveTowards(_engineDuckMultiplier, 0f, stepDt * duckFadeRate);
                    if (clipDone)
                    {
                        _shutdownHoldRemaining -= stepDt;
                        if (_shutdownHoldRemaining <= 0f)
                        {
                            _previewState = EnginePreviewState.Resuming;
                            _lastPreviewStatus = "Resuming";
                        }
                    }
                }
            }
            else if (_previewState == EnginePreviewState.Resuming)
            {
                _engineDuckMultiplier = Mathf.MoveTowards(_engineDuckMultiplier, 1f, stepDt * resumeFadeRate);
                if (_engineDuckMultiplier >= 0.999f)
                {
                    _engineDuckMultiplier = 1f;
                    _previewState = EnginePreviewState.None;
                    _previewIsSpawnCue = false;
                    _previewElapsed = 0f;
                    _previewDuration = 0f;
                    _lastPreviewStatus = "Idle";
                }
            }
        }

        public void ResetEventTracking()
        {
            _hasPrevState = false;
            _prevBlocked = false;
            _turretIdleTimer = 0f;
            _barrelIdleTimer = 0f;
            _suspensionCooldown = 0.25f;
            _impactCooldown = 0.25f;
            _pendingSingleSwap = false;
            ResetEnginePreviewState();
        }

        public void StopAllAudio()
        {
            StopAllLoopsImmediate();
            if (_mechOneShotSrc != null) _mechOneShotSrc.Stop();
            if (_impactOneShotSrc != null) _impactOneShotSrc.Stop();
            ResetEventTracking();
        }

        public void StopAllLoopsImmediate()
        {
            if (_idleSrc != null) _idleSrc.Stop();
            if (_loadSrc != null) _loadSrc.Stop();
            if (_trackSrc != null) _trackSrc.Stop();
            if (_turretServoSrc != null) _turretServoSrc.Stop();
            if (_barrelServoSrc != null) _barrelServoSrc.Stop();
            if (_surfaceSrcA != null) _surfaceSrcA.Stop();
            if (_surfaceSrcB != null) _surfaceSrcB.Stop();
            _idleGain = _loadGain = _trackGain = _turretServoGain = _barrelServoGain = _surfaceAGain = _surfaceBGain = 0f;
        }

        public bool StopOneLowestPriorityLoop()
        {
            if (TryStop(_surfaceSrcB)) { _surfaceBGain = 0f; return true; }
            if (TryStop(_barrelServoSrc)) { _barrelServoGain = 0f; return true; }
            if (TryStop(_turretServoSrc)) { _turretServoGain = 0f; return true; }
            if (TryStop(_surfaceSrcA)) { _surfaceAGain = 0f; return true; }
            if (TryStop(_loadSrc)) { _loadGain = 0f; return true; }
            if (TryStop(_trackSrc)) { _trackGain = 0f; return true; }
            if (TryStop(_idleSrc)) { _idleGain = 0f; return true; }
            return false;
        }

        /// <summary>
        /// Strictly read-only per-frame presentation update driven by interpolated state.
        /// Set suppressEvents = true on spawn, reconnect, reset, or snapshot recovery snaps.
        /// </summary>
        public void ApplyState(in TrackedVehicleAimStateSnapshot s, float dt, bool isLocal, bool suppressEvents = false)
        {
            if (audioProfile == null) return;
            if (!_initialized) Initialize(isLocal);
            else if (_isLocal != isLocal) SetIsLocalVehicle(isLocal);

            float stepDt = float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f ? 0f : Mathf.Min(dt, 0.1f);
            bool teleported = _hasPrevState && (s.Position - _prevPosition).sqrMagnitude > 4.0f;
            bool suppressThisFrame = suppressEvents || !_hasPrevState || s.Vehicle.RecoveredThisTick || teleported;

            if (_suspensionCooldown > 0f) _suspensionCooldown -= stepDt;
            if (_impactCooldown > 0f) _impactCooldown -= stepDt;

            // Optional non-blocking startup cue played once on initial local spawn only.
            if (!_startupPlayedOnce && isLocal && !suppressEvents && audioProfile.playStartupOnLocalSpawn && audioProfile.engineStartupClip != null)
            {
                _startupPlayedOnce = true;
                TriggerEnginePreview(EnginePreviewState.Startup, isSpawnCue: true);
            }

            // 1. Engine intensity (presentation-only, smooth ramp).
            float targetIntensity = audioProfile.ComputeTargetEngineIntensity(in s.Vehicle);
            float rampRate = targetIntensity >= _engineIntensity ? audioProfile.intensityRiseSpeed : audioProfile.intensityFallSpeed;
            _engineIntensity = _hasPrevState ? Mathf.MoveTowards(_engineIntensity, targetIntensity, rampRate * stepDt) : targetIntensity;

            if (!_enginePowered)
            {
                StopAllLoopsImmediate();
                if (_previewState != EnginePreviewState.None) ResetEnginePreviewState("Neutralized");
                CachePrevious(in s);
                return;
            }

            if (_allowedVoices == 0 || !s.IsValid)
            {
                StopAllLoopsImmediate();
                if (_allowedVoices == 0 && _previewState != EnginePreviewState.None)
                {
                    ResetEnginePreviewState("Stopped (Budget)");
                    _previewStatusClearTimer = 2.0f;
                }
                CachePrevious(in s);
                return;
            }

            float engBus = GetBusFactor(BusType.Engine) * audioProfile.engineBusGain * _rigGainMultiplier;
            float mechBus = GetBusFactor(BusType.Mechanical) * audioProfile.mechanicalBusGain * _rigGainMultiplier;
            float surfBus = GetBusFactor(BusType.Surface) * audioProfile.surfaceBusGain * _rigGainMultiplier;
            float impBus = GetBusFactor(BusType.Impact) * audioProfile.impactBusGain * _rigGainMultiplier;
            float distScale = _isLocal ? 1f : audioProfile.remoteGainScale;

            UpdateEnginePreview(stepDt, engBus, distScale);

            // 2. Engine idle & load loops (smoothly ducked during startup/shutdown preview for clear audibility).
            float targetIdle = Mathf.Lerp(audioProfile.idleBaseVolume, audioProfile.idleAtFullLoadVolume, _engineIntensity) * engBus * distScale * _engineDuckMultiplier;
            float targetLoad = Mathf.Lerp(0f, audioProfile.loadAtFullVolume, _engineIntensity) * engBus * distScale * _engineDuckMultiplier;
            float envRate = _engineDuckMultiplier < 0.999f
                ? 1f / Mathf.Max(0.05f, audioProfile.previewDuckFadeOutSeconds)
                : 3.5f;
            _idleGain = Mathf.MoveTowards(_idleGain, targetIdle, stepDt * Mathf.Max(3.5f, envRate));
            _loadGain = Mathf.MoveTowards(_loadGain, targetLoad, stepDt * Mathf.Max(3.5f, envRate));

            UpdateLoopSource(_idleSrc, audioProfile.engineIdleLoop, _idleGain, Mathf.Lerp(audioProfile.idleMinPitch, audioProfile.idleMaxPitch, _engineIntensity), minPlayVol: 0.004f);
            if (_allowedVoices >= 2 && _loadGain > 0.01f)
            {
                UpdateLoopSource(_loadSrc, audioProfile.engineLoadLoop, _loadGain, Mathf.Lerp(audioProfile.loadMinPitch, audioProfile.loadMaxPitch, _engineIntensity), minPlayVol: 0.01f);
            }
            else
            {
                _loadGain = 0f;
                TryStop(_loadSrc);
            }

            // 3. Mechanical track rolling & neutral-turn loop.
            float absL = Mathf.Abs(s.Vehicle.LeftTrackSpeedMps);
            float absR = Mathf.Abs(s.Vehicle.RightTrackSpeedMps);
            float maxTrackSpd = Mathf.Max(absL, absR);
            bool isNeutralTurn = absL > 0.25f && absR > 0.25f && (s.Vehicle.LeftTrackSpeedMps * s.Vehicle.RightTrackSpeedMps < 0f);
            float trackNorm = Mathf.Clamp01(maxTrackSpd / Mathf.Max(1f, audioProfile.referenceMaxSpeedMps));
            float groundedFactor = s.Vehicle.IsAirborne ? 0.15f : 1f;
            float neutralBoost = isNeutralTurn ? audioProfile.neutralTurnTrackBoost : 0f;
            float targetTrack = maxTrackSpd > audioProfile.trackFadeSpeedMps
                ? Mathf.Clamp01(trackNorm * 0.90f + neutralBoost + 0.10f) * audioProfile.trackMaxVolume * groundedFactor * mechBus * distScale
                : 0f;
            _trackGain = Mathf.MoveTowards(_trackGain, targetTrack, stepDt * 4.5f);
            if (_allowedVoices >= 3)
            {
                float trackPitch = Mathf.Lerp(audioProfile.trackMinPitch, audioProfile.trackMaxPitch, trackNorm);
                UpdateLoopSource(_trackSrc, audioProfile.trackRollLoop, _trackGain, trackPitch, minPlayVol: 0.008f);
            }
            else
            {
                _trackGain = 0f;
                TryStop(_trackSrc);
            }

            // 4. Turret traverse & barrel elevation servos (prompt stop when idle; culled far away).
            bool allowServos = _allowedVoices >= 5 && (_isLocal || _distanceToListenerM <= audioProfile.servoCullDistanceM);
            if (allowServos && stepDt > 0.0001f && !suppressThisFrame)
            {
                float turretSpeed = Mathf.Abs(Mathf.DeltaAngle(_prevTurretYawDeg, s.Turret.TurretYawLocalDeg)) / stepDt;
                float barrelSpeed = Mathf.Abs(s.Turret.BarrelPitchLocalDeg - _prevBarrelPitchDeg) / stepDt;

                UpdateServoChannel(_turretServoSrc, audioProfile.turretServoLoop, turretSpeed, audioProfile.turretStartDegPerSec, audioProfile.turretRefMaxDegPerSec, audioProfile.turretServoMaxVolume * mechBus * distScale, stepDt, ref _turretServoGain, ref _turretIdleTimer);
                UpdateServoChannel(_barrelServoSrc, audioProfile.barrelServoLoop, barrelSpeed, audioProfile.barrelStartDegPerSec, audioProfile.barrelRefMaxDegPerSec, audioProfile.barrelServoMaxVolume * mechBus * distScale, stepDt, ref _barrelServoGain, ref _barrelIdleTimer);
            }
            else if (!allowServos)
            {
                _turretServoGain = 0f;
                _barrelServoGain = 0f;
                TryStop(_turretServoSrc);
                TryStop(_barrelServoSrc);
            }

            // 5. Surface-dependent rolling audio (budget-aware crossfade vs fade-out/swap/fade-in).
            bool allowSurface = _allowedVoices >= 4 && (_isLocal || _distanceToListenerM <= audioProfile.surfaceCullDistanceM);
            if (allowSurface)
            {
                float targetSurfVol = !s.Vehicle.IsAirborne && maxTrackSpd > audioProfile.trackFadeSpeedMps
                    ? Mathf.Clamp01(trackNorm * 0.95f + neutralBoost) * audioProfile.GetSurfaceBaseVolume(s.Vehicle.DominantSurface) * surfBus * distScale
                    : 0f;
                float surfPitch = Mathf.Lerp(0.88f, 1.18f, trackNorm);
                UpdateSurfaceLayer(s.Vehicle.DominantSurface, targetSurfVol, surfPitch, stepDt);
            }
            else
            {
                _surfaceAGain = 0f;
                _surfaceBGain = 0f;
                TryStop(_surfaceSrcA);
                TryStop(_surfaceSrcB);
            }

            // 6. Event-gated one-shots (suppressed on spawn, reconnect, reset, RecoveredThisTick).
            if (!suppressThisFrame && stepDt > 0.0001f)
            {
                // Suspension creaks proportional to vertical compression velocity while grounded.
                float avgComp = s.Vehicle.Wheels.AverageCompression;
                float compRate = Mathf.Abs(avgComp - _prevAvgCompression) / stepDt;
                if (!s.Vehicle.IsAirborne &&
                    _suspensionCooldown <= 0f &&
                    compRate >= audioProfile.suspensionRateThresholdMps &&
                    audioProfile.suspensionCreakClips != null && audioProfile.suspensionCreakClips.Length > 0)
                {
                    if (budgetCoordinator == null || budgetCoordinator.TryReserveVoice(false, this))
                    {
                        float strength = Mathf.Clamp01((compRate - audioProfile.suspensionRateThresholdMps) / 0.8f);
                        float vol = Mathf.Lerp(0.35f, 1.0f, strength) * audioProfile.suspensionMaxVolume * mechBus * distScale;
                        AudioClip clip = audioProfile.suspensionCreakClips[_suspRoundRobin % audioProfile.suspensionCreakClips.Length];
                        _suspRoundRobin++;
                        PlayOneShotOn(_mechOneShotSrc, clip, vol, Mathf.Lerp(0.92f, 1.06f, strength));
                        _suspensionCooldown = audioProfile.suspensionCooldownSeconds;
                        TriggeredSuspensionCount++;
                    }
                }

                // Edge-triggered obstacle contact thud (never repeats continuously while pressing a wall!).
                bool newlyBlocked = !_prevBlocked && s.Vehicle.BlockedThisTick;
                float speedDrop = Mathf.Abs(_prevForwardSpeed) - Mathf.Abs(s.Vehicle.ForwardSpeedMps);
                bool hardDecelHit = s.Vehicle.BlockedThisTick && speedDrop >= audioProfile.minImpactSpeedDropMps;
                bool meaningfulImpact = (newlyBlocked && Mathf.Abs(_prevForwardSpeed) >= 0.65f) || hardDecelHit;
                if (meaningfulImpact &&
                    _impactCooldown <= 0f &&
                    audioProfile.obstacleThudClips != null && audioProfile.obstacleThudClips.Length > 0)
                {
                    if (budgetCoordinator == null || budgetCoordinator.TryReserveVoice(true, this))
                    {
                        float impactNorm = Mathf.Clamp01(Mathf.Max(Mathf.Abs(_prevForwardSpeed), speedDrop) / 8.0f);
                        float vol = Mathf.Lerp(0.45f, 1.0f, impactNorm) * audioProfile.impactMaxVolume * impBus * distScale;
                        AudioClip clip = audioProfile.obstacleThudClips[_impactRoundRobin % audioProfile.obstacleThudClips.Length];
                        _impactRoundRobin++;
                        PlayOneShotOn(_impactOneShotSrc, clip, vol, Mathf.Lerp(0.90f, 1.08f, impactNorm));
                        _impactCooldown = audioProfile.impactCooldownSeconds;
                        TriggeredImpactCount++;
                    }
                }
            }

            CachePrevious(in s);
        }

        private void UpdateServoChannel(
            AudioSource src,
            AudioClip clip,
            float degPerSec,
            float startThreshold,
            float refMaxDegPerSec,
            float maxVol,
            float dt,
            ref float currentGain,
            ref float idleTimer)
        {
            if (src == null || clip == null) return;
            if (degPerSec >= startThreshold)
            {
                idleTimer = 0f;
                float norm = Mathf.Clamp01(degPerSec / Mathf.Max(1f, refMaxDegPerSec));
                float targetVol = Mathf.Lerp(0.35f, 1.0f, norm) * maxVol;
                currentGain = Mathf.MoveTowards(currentGain, targetVol, dt * 6.5f);
                float pitch = Mathf.Lerp(audioProfile.servoMinPitch, audioProfile.servoMaxPitch, norm);
                UpdateLoopSource(src, clip, currentGain, pitch, minPlayVol: 0.005f);
            }
            else
            {
                idleTimer += dt;
                currentGain = Mathf.MoveTowards(currentGain, 0f, dt * 10.0f);
                if (idleTimer >= audioProfile.servoStopGraceSeconds && currentGain <= 0.005f)
                {
                    currentGain = 0f;
                    TryStop(src);
                }
                else
                {
                    src.volume = currentGain;
                }
            }
        }

        private void UpdateSurfaceLayer(SurfaceType desiredSurface, float targetVol, float pitch, float dt)
        {
            float fadeRate = 1f / Mathf.Max(0.05f, audioProfile.surfaceFadeSeconds);
            if (desiredSurface != _activeSurface)
            {
                bool canTwoSource = _allowedVoices >= 7 && (budgetCoordinator == null || budgetCoordinator.CanAddCrossfadeVoice());
                if (canTwoSource)
                {
                    // True 2-source crossfade (both voices counted against global 28-voice budget).
                    _useSurfaceA = !_useSurfaceA;
                    _activeSurface = desiredSurface;
                    _pendingSingleSwap = false;
                    LastSurfaceUsedTwoSourceCrossfade = true;
                    AudioSource incoming = _useSurfaceA ? _surfaceSrcA : _surfaceSrcB;
                    if (incoming != null)
                    {
                        incoming.clip = audioProfile.GetSurfaceClip(desiredSurface);
                    }
                }
                else
                {
                    // Budget-safe single-source transition: fade-out -> clip swap -> fade-in.
                    _pendingSurface = desiredSurface;
                    _pendingSingleSwap = true;
                    LastSurfaceUsedTwoSourceCrossfade = false;
                }
            }

            if (_pendingSingleSwap)
            {
                AudioSource active = _useSurfaceA ? _surfaceSrcA : _surfaceSrcB;
                ref float activeGain = ref (_useSurfaceA ? ref _surfaceAGain : ref _surfaceBGain);
                activeGain = Mathf.MoveTowards(activeGain, 0f, dt * fadeRate * 1.5f);
                if (active != null) active.volume = activeGain;
                if (activeGain <= 0.005f)
                {
                    _activeSurface = _pendingSurface;
                    _pendingSingleSwap = false;
                    if (active != null)
                    {
                        active.Stop();
                        active.clip = audioProfile.GetSurfaceClip(_activeSurface);
                    }
                }
                AudioSource other = _useSurfaceA ? _surfaceSrcB : _surfaceSrcA;
                TryStop(other);
                if (_useSurfaceA) _surfaceBGain = 0f;
                else _surfaceAGain = 0f;
                return;
            }

            float targetA = _useSurfaceA ? targetVol : 0f;
            float targetB = _useSurfaceA ? 0f : targetVol;
            _surfaceAGain = Mathf.MoveTowards(_surfaceAGain, targetA, dt * fadeRate);
            _surfaceBGain = Mathf.MoveTowards(_surfaceBGain, targetB, dt * fadeRate);

            AudioClip clipA = _surfaceSrcA != null ? _surfaceSrcA.clip : null;
            AudioClip clipB = _surfaceSrcB != null ? _surfaceSrcB.clip : null;
            if (_useSurfaceA && clipA == null) clipA = audioProfile.GetSurfaceClip(_activeSurface);
            if (!_useSurfaceA && clipB == null) clipB = audioProfile.GetSurfaceClip(_activeSurface);

            UpdateLoopSource(_surfaceSrcA, clipA, _surfaceAGain, pitch, minPlayVol: 0.005f);
            UpdateLoopSource(_surfaceSrcB, clipB, _surfaceBGain, pitch, minPlayVol: 0.005f);
        }

        private void CachePrevious(in TrackedVehicleAimStateSnapshot s)
        {
            _hasPrevState = s.IsValid;
            _prevBlocked = s.Vehicle.BlockedThisTick;
            _prevTurretYawDeg = s.Turret.TurretYawLocalDeg;
            _prevBarrelPitchDeg = s.Turret.BarrelPitchLocalDeg;
            _prevForwardSpeed = s.Vehicle.ForwardSpeedMps;
            _prevAvgCompression = s.Vehicle.Wheels.AverageCompression;
            _prevPosition = s.Position;
        }

        private enum BusType { Engine, Mechanical, Surface, Impact }

        private float GetBusFactor(BusType bus)
        {
            if (budgetCoordinator == null || budgetCoordinator.AudioMixer == null) return 1f;
            VehicleAudioMixer m = budgetCoordinator.AudioMixer;
            // When an AudioMixer asset is bound, the mixer groups apply bus gains directly.
            if (m.HasMixerAsset) return 1f;
            float master = m.MasterScale;
            return bus switch
            {
                BusType.Engine => master * m.EngineScale,
                BusType.Mechanical => master * m.MechanicalScale,
                BusType.Surface => master * m.SurfaceScale,
                BusType.Impact => master * m.ImpactScale,
                _ => master
            };
        }

        private void AssignClipsAndGroups()
        {
            if (audioProfile == null) return;
            VehicleAudioMixer m = budgetCoordinator != null ? budgetCoordinator.AudioMixer : null;
            AssignGroup(_idleSrc, m != null ? m.EngineGroup : null);
            AssignGroup(_loadSrc, m != null ? m.EngineGroup : null);
            AssignGroup(_trackSrc, m != null ? m.MechanicalGroup : null);
            AssignGroup(_turretServoSrc, m != null ? m.MechanicalGroup : null);
            AssignGroup(_barrelServoSrc, m != null ? m.MechanicalGroup : null);
            AssignGroup(_surfaceSrcA, m != null ? m.SurfaceGroup : null);
            AssignGroup(_surfaceSrcB, m != null ? m.SurfaceGroup : null);
            AssignGroup(_enginePreviewSrc, m != null ? m.EngineGroup : null);
            AssignGroup(_mechOneShotSrc, m != null ? m.MechanicalGroup : null);
            AssignGroup(_impactOneShotSrc, m != null ? m.ImpactGroup : null);

            if (_idleSrc != null) _idleSrc.clip = audioProfile.engineIdleLoop;
            if (_loadSrc != null) _loadSrc.clip = audioProfile.engineLoadLoop;
            if (_trackSrc != null) _trackSrc.clip = audioProfile.trackRollLoop;
            if (_turretServoSrc != null) _turretServoSrc.clip = audioProfile.turretServoLoop;
            if (_barrelServoSrc != null) _barrelServoSrc.clip = audioProfile.barrelServoLoop;
            if (_surfaceSrcA != null) _surfaceSrcA.clip = audioProfile.GetSurfaceClip(_activeSurface);
        }

        private void ApplySpatialSettings()
        {
            if (audioProfile == null) return;
            float blend = _isLocal ? audioProfile.localSpatialBlend : audioProfile.remoteSpatialBlend;
            ConfigureSpatial(_idleSrc, blend);
            ConfigureSpatial(_loadSrc, blend);
            ConfigureSpatial(_trackSrc, blend);
            ConfigureSpatial(_turretServoSrc, blend);
            ConfigureSpatial(_barrelServoSrc, blend);
            ConfigureSpatial(_surfaceSrcA, blend);
            ConfigureSpatial(_surfaceSrcB, blend);
            ConfigureSpatial(_enginePreviewSrc, blend);
            ConfigureSpatial(_mechOneShotSrc, blend);
            ConfigureSpatial(_impactOneShotSrc, blend);
        }

        private void ConfigureSpatial(AudioSource src, float blend)
        {
            if (src == null) return;
            src.spatialBlend = blend;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = Mathf.Max(1f, audioProfile.minDistanceM);
            src.maxDistance = Mathf.Max(src.minDistance + 1f, audioProfile.maxDistanceM);
            src.dopplerLevel = 0.25f;
        }

        private static AudioSource CreateSource(Transform parent, string name, bool loop, int priority)
        {
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name);
            if (existing == null)
            {
                go.transform.SetParent(parent, false);
                go.transform.localPosition = Vector3.zero;
            }
            var src = go.GetComponent<AudioSource>();
            if (src == null) src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.priority = priority;
            src.volume = 0f;
            src.pitch = 1f;
            return src;
        }

        private static void AssignGroup(AudioSource src, AudioMixerGroup group)
        {
            if (src != null) src.outputAudioMixerGroup = group;
        }

        private static void UpdateLoopSource(AudioSource src, AudioClip clip, float volume, float pitch, float minPlayVol)
        {
            if (src == null || clip == null) return;
            if (src.clip != clip) src.clip = clip;
            src.pitch = pitch;
            src.volume = volume;
            if (volume >= minPlayVol)
            {
                if (!src.isPlaying) src.Play();
            }
            else if (src.isPlaying)
            {
                src.Stop();
            }
        }

        private static void PlayOneShotOn(AudioSource src, AudioClip clip, float volume, float pitch)
        {
            if (src == null || clip == null || volume <= 0.001f) return;
            src.pitch = pitch;
            src.volume = volume;
            src.clip = clip;
            src.Stop();
            src.Play();
        }

        private static bool TryStop(AudioSource src)
        {
            if (src == null || !src.isPlaying) return false;
            src.Stop();
            src.volume = 0f;
            return true;
        }

        private static int CountPlaying(AudioSource src) => src != null && src.isPlaying ? 1 : 0;
    }
}
