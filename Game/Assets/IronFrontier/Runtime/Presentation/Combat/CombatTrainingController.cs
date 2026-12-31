using System;
using System.Collections.Generic;
using System.Diagnostics;
using IronFrontier.Input;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Offline combat interaction controller for IF-010 / v0.18 (CombatTest.unity).
    /// Composes pure C# WeaponFiringSimulator + ProjectileSimulator alongside the existing
    /// TrackedArticulatedVehicleAdapter without modifying vehicle physics, steering, collision,
    /// turret articulation, audio, VFX, or networking DTOs.
    ///
    /// Input policy:
    ///   - LMB click OR held LMB fires whenever ReloadState == Ready (allowHeldAutoFire = true).
    ///   - Respects application focus, pause (Esc), EventSystem UI, and optional IMGUI overlay rect.
    ///   - F5 performs full training restart (weapon, projectile pool, visual pool, targets, vehicle).
    ///   - Fixed 60 Hz simulation accumulator; zero per-frame allocations in steady state.
    /// </summary>
    [DefaultExecutionOrder(20)]
    [DisallowMultipleComponent]
    public sealed class CombatTrainingController : MonoBehaviour
    {
        public const ulong PlayerEntityId = 1000UL;
        private const float FixedStepSeconds = 1f / 60f;
        private const int MaxSubStepsPerFrame = 4;

        [Header("Dependencies")]
        [SerializeField] private TrackedArticulatedVehicleAdapter vehicleAdapter;
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private ProjectileVisualPool visualPool;
        [SerializeField] private TrainingTargetPractice[] targets;
        [SerializeField] private LayerMask projectileHitMask = (1 << 8) | (1 << 9) | (1 << 10);

        [Header("Abstract Weapon, Damage & Lifecycle Config")]
        [SerializeField] private WeaponProfile weaponProfile = new WeaponProfile();
        [SerializeField] private DamageProfile damageProfile = new DamageProfile();
        [SerializeField] private RespawnPolicy respawnPolicy = RespawnPolicy.CreateTrainingDefault();
        [SerializeField] private LayerMask respawnObstacleMask = 1 << 9; // Environment obstacles only (not Terrain layer 8)
        [SerializeField] private LayerMask respawnGroundMask = 1 << 8; // Terrain ground only (never snap onto obstacle roofs)
        [SerializeField] private Vector3[] respawnPositions;
        [SerializeField] private float[] respawnYawDegrees;
        [SerializeField] private Transform[] spectatorVehicles;

        private readonly List<CombatHitEvent> _stepEvents = new List<CombatHitEvent>(16);
        private readonly Stopwatch _simWatch = new Stopwatch();
        private readonly Stopwatch _presWatch = new Stopwatch();
        private WeaponFiringSimulator _weaponSim;
        private ProjectileSimulator _projectileSim;
        private EntityHealthSimulator _playerHealth;
        private UnityCombatWorldProbe _worldProbe;
        private Collider[] _targetColliders;
        private Func<Vector2, bool> _externalUiBlockCheck;
        private float _simAccum;
        private uint _commandSeq;
        private uint _simTick;
        private uint _damageEventSeq;
        private bool _externalFireOverride;
        private bool _externalFirePressed;
        private bool _externalFireHeld;
        private bool _latchedFirePressed;
        private bool _initialized;

#if !UNITY_EDITOR
        private string _cliCapturePath;
        private float _cliCaptureAtSec = -1f;
        private string _cliReloadSeqDir;
        private float _cliNextSeqTime = 0.72f;
        private int _cliSeqFrameIdx;
        private float _cliQuitAfterSec = -1f;
        private bool _cliAutoFire;
        private int _cliAutoFireCount = 1;
        private int _cliAutoFiresDone;
        private float _cliNextAutoFireAt = 0.8f;
        private bool _cliTestPlayerHit;
        private bool _cliTestPlayerHitDone;
        private bool _cliGunner;
        private bool _cliCloseTarget;
        private bool _cliMoveFwd;
        private float _cliSpawnZ = float.NaN;
        private float _cliAimYaw = float.NaN;
        private float _cliAimPitch = float.NaN;
        private float _cliKillPlayerAtSec = -1f;
        private bool _cliKillPlayerDone;
        private float _cliRespawnDelayOverride = -1f;
        private string _cliCapture2Path;
        private float _cliCapture2AtSec = -1f;
        private bool _cliShot2Done;
        private string _cliCapture3Path;
        private float _cliCapture3AtSec = -1f;
        private bool _cliShot3Done;
        private string _cliStatusOutPath;
        private bool _cliStatusWritten;
        private string _cliNvMode;
        private float _cliBurnOverride = -1f;
        private bool _cliNvStageDone1, _cliNvStageDone2, _cliNvStageDone3, _cliNvStageDone4;
        private bool _cliDeferredConfirmed;
        private bool _cliQeSafeVerified;
        private bool _cliTargetLossFallbackOk;
        private bool _cliF5ResetOk;
        private int _cliPeakParticles, _cliPeakSlots, _cliPeakLights, _cliPeakVoices;
        private int _cliPostC1Slots = -1, _cliPostC1Particles = -1, _cliPostC1Lights = -1;
        private int _cliPostC2Slots = -1, _cliPostC2Particles = -1, _cliPostC2Lights = -1;
        private long _cliRssStart, _cliRssAfterC1, _cliRssAfterC2, _cliRssEnd;
        private readonly List<float> _cliNvFrameMs = new List<float>(4096);
        private GameObject[] _cliTempBlockers;
        private GameObject[] _cliTempDummies;
        private float _cliElapsed;
        private bool _cliShotDone;
#endif

        public WeaponProfile WeaponConfig => weaponProfile;
        public DamageProfile DamageConfig => damageProfile;
        public WeaponFiringSimulator WeaponSim => _weaponSim;
        public ProjectileSimulator ProjectileSim => _projectileSim;
        public EntityHealthSimulator PlayerHealth => _playerHealth;
        public HealthStateSnapshot PlayerHealthSnapshot => _playerHealth != null ? _playerHealth.CaptureSnapshot() : default;
        public ProjectileVisualPool VisualPool => visualPool;
        public TrainingTargetPractice[] Targets => targets;
        public CombatStateSnapshot CurrentSnapshot => _weaponSim != null ? _weaponSim.CaptureSnapshot(_projectileSim) : default;
        public float LastHitBannerRemaining { get; private set; }
        public float LastDamagePopupRemaining { get; private set; }
        public float LastDamageReceivedRemaining { get; private set; }
        public float LastRejectFeedbackRemaining { get; private set; }
        public int LastDamageDealtAmount { get; private set; }
        public int LastDamageReceivedAmount { get; private set; }
        public int TotalDamageDealt { get; private set; }
        public int TargetsNeutralizedCount { get; private set; }
        public TrainingTargetPractice LastHitTarget { get; private set; }
        public HealthStateSnapshot LastHitTargetHealthSnapshot => LastHitTarget != null ? LastHitTarget.HealthSnapshot : default;
        public CombatHitKind LastHitKind { get; private set; }
        public float LastHitDistanceM { get; private set; }
        public ulong LastHitTargetId { get; private set; }
        public float LastSimCpuMs { get; private set; }
        public float LastPresCpuMs { get; private set; }
        public bool LastInputBlockedByUi { get; private set; }
        public int TrainingResetCount { get; private set; }

        public void Configure(
            TrackedArticulatedVehicleAdapter adapter,
            PlayerInputReader reader,
            ProjectileVisualPool pool,
            TrainingTargetPractice[] practiceTargets,
            WeaponProfile profile = null,
            LayerMask? hitMask = null)
        {
            vehicleAdapter = adapter;
            inputReader = reader;
            visualPool = pool;
            targets = practiceTargets;
            if (profile != null) weaponProfile = profile;
            if (hitMask.HasValue) projectileHitMask = hitMask.Value;
            Initialize();
        }

        public void SetExternalUiBlockCheck(Func<Vector2, bool> check)
        {
            _externalUiBlockCheck = check;
        }

        public void SetExternalFireOverride(bool active, bool pressed, bool held)
        {
            _externalFireOverride = active;
            _externalFirePressed = pressed;
            _externalFireHeld = held;
        }

        public void Initialize()
        {
            if (weaponProfile == null) weaponProfile = WeaponProfile.CreateDefaultTrainingProfile();
            if (!weaponProfile.Validate(out string err))
            {
                Debug.LogWarning($"[CombatTraining] Invalid WeaponProfile ({err}); falling back to defaults.");
                weaponProfile = WeaponProfile.CreateDefaultTrainingProfile();
            }
            if (damageProfile == null) damageProfile = DamageProfile.CreateDefaultProfile();
            if (!damageProfile.Validate(out string dmgErr))
            {
                Debug.LogWarning($"[CombatTraining] Invalid DamageProfile ({dmgErr}); falling back to defaults.");
                damageProfile = DamageProfile.CreateDefaultProfile();
            }

            _weaponSim = new WeaponFiringSimulator(weaponProfile);
            _projectileSim = new ProjectileSimulator(weaponProfile.poolCapacity, weaponProfile.gravityScale);
            if (_playerHealth == null)
            {
                _playerHealth = new EntityHealthSimulator(entityId: PlayerEntityId, teamId: 1, EntityCombatRole.Vehicle, damageProfile.vehicleMaxHealth);
            }
            else
            {
                _playerHealth.Configure(entityId: PlayerEntityId, teamId: 1, EntityCombatRole.Vehicle, damageProfile.vehicleMaxHealth);
            }

            Collider[] selfCols = vehicleAdapter != null ? vehicleAdapter.GetComponentsInChildren<Collider>(true) : null;
            _worldProbe = new UnityCombatWorldProbe(projectileHitMask, selfCols);

            if (visualPool != null)
            {
                visualPool.Initialize(weaponProfile.poolCapacity);
            }
            _crewVoice = CrewVoiceCoordinator.FindOrCreateInScene();
            _crewVoice.Initialize();
            if (_combatVfxPool == null) _combatVfxPool = CombatVfxPool.FindOrCreateInScene();
            _combatVfxPool.Initialize();
            if (_destructionVfxPool == null) _destructionVfxPool = DestructionVfxPool.FindOrCreateInScene();
            _destructionVfxPool.Initialize();
            if (_combatAudio == null) _combatAudio = CombatAudioCoordinator.FindOrCreateInScene();
            _combatAudio.Initialize();
            if (_aimCam == null) _aimCam = FindAnyObjectByType<TrackedAimCameraController>();
            if (targets != null)
            {
                var targetCols = new List<Collider>(targets.Length * 2);
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] == null) continue;
                    targets[i].Initialize();
                    targetCols.AddRange(targets[i].GetComponentsInChildren<Collider>(true));
                }
                _targetColliders = targetCols.ToArray();
            }
            else
            {
                _targetColliders = Array.Empty<Collider>();
            }
            if (vehicleAdapter != null)
            {
                vehicleAdapter.SetNonObstructingTargetFilter(IsTargetCollider);
            }
            _playerLifecycle.SetPolicy(ActiveRespawnPolicy);
            _playerLifecycle.ForceResetActive();
            _hullTintRenderers = null;
            _offlineNeutralizedVisual = false;
            _isOfflineSpectating = false;
            _spectateTargetId = 0;
            _initialized = true;
        }

        private void OnDestroy()
        {
            if (vehicleAdapter != null)
            {
                vehicleAdapter.SetNonObstructingTargetFilter(null);
            }
        }

        public bool IsTargetCollider(Collider col)
        {
            if (col == null || _targetColliders == null) return false;
            for (int i = 0; i < _targetColliders.Length; i++)
            {
                if (_targetColliders[i] == col) return true;
            }
            return false;
        }

        private void Awake()
        {
            if (vehicleAdapter == null) vehicleAdapter = FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (inputReader == null) inputReader = FindAnyObjectByType<PlayerInputReader>();
            if (visualPool == null) visualPool = FindAnyObjectByType<ProjectileVisualPool>();
            if (!_initialized) Initialize();

#if !UNITY_EDITOR
            if (Application.isEditor || Debug.isDebugBuild)
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "-ironfrontier-combat-capture" && i + 1 < args.Length) _cliCapturePath = args[++i];
                    else if (args[i] == "-ironfrontier-combat-capture-at" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliCaptureAtSec);
                    else if (args[i] == "-ironfrontier-combat-reload-seq" && i + 1 < args.Length) _cliReloadSeqDir = args[++i];
                    else if (args[i] == "-ironfrontier-combat-quit-after" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliQuitAfterSec);
                    else if (args[i] == "-ironfrontier-combat-autofire") _cliAutoFire = true;
                    else if (args[i] == "-ironfrontier-combat-autofire-count" && i + 1 < args.Length) { _cliAutoFire = true; int.TryParse(args[++i], out _cliAutoFireCount); }
                    else if (args[i] == "-ironfrontier-combat-test-player-hit") _cliTestPlayerHit = true;
                    else if (args[i] == "-ironfrontier-combat-gunner") _cliGunner = true;
                    else if (args[i] == "-ironfrontier-combat-close") _cliCloseTarget = true;
                    else if (args[i] == "-ironfrontier-combat-move-fwd") _cliMoveFwd = true;
                    else if (args[i] == "-ironfrontier-combat-spawn-z" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliSpawnZ);
                    else if (args[i] == "-ironfrontier-combat-aim-yaw" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliAimYaw);
                    else if (args[i] == "-ironfrontier-combat-aim-pitch" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliAimPitch);
                    else if (args[i] == "-ironfrontier-combat-kill-player-at" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliKillPlayerAtSec);
                    else if (args[i] == "-ironfrontier-combat-respawn-delay" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliRespawnDelayOverride);
                    else if (args[i] == "-ironfrontier-combat-capture-2" && i + 1 < args.Length) _cliCapture2Path = args[++i];
                    else if (args[i] == "-ironfrontier-combat-capture-2-at" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliCapture2AtSec);
                    else if (args[i] == "-ironfrontier-combat-capture-3" && i + 1 < args.Length) _cliCapture3Path = args[++i];
                    else if (args[i] == "-ironfrontier-combat-capture-3-at" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliCapture3AtSec);
                    else if (args[i] == "-ironfrontier-combat-status-out" && i + 1 < args.Length) _cliStatusOutPath = args[++i];
                    else if (args[i] == "-ironfrontier-combat-nv-mode" && i + 1 < args.Length) _cliNvMode = args[++i];
                    else if (args[i] == "-ironfrontier-combat-burn-override" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliBurnOverride);
                }
                if (_cliBurnOverride > 0f)
                {
                    var bp = ActiveRespawnPolicy;
                    bp.burningWreckDurationSeconds = _cliBurnOverride;
                    bp.extinguishedSmokeTailSeconds = 0.6f;
                    bp.respawnDelaySeconds = Mathf.Max(bp.respawnDelaySeconds, _cliBurnOverride + 5.0f);
                    SetRespawnPolicy(bp);
                }
                if (_cliRespawnDelayOverride > 0f)
                {
                    var p = ActiveRespawnPolicy;
                    p.respawnEnabled = true;
                    p.respawnDelaySeconds = _cliRespawnDelayOverride;
                    SetRespawnPolicy(p);
                }
                if ((_cliCloseTarget || !float.IsNaN(_cliSpawnZ)) && vehicleAdapter != null && vehicleAdapter.Authority != null)
                {
                    float targetZ = !float.IsNaN(_cliSpawnZ) ? _cliSpawnZ : -158f;
                    vehicleAdapter.Authority.ResetVehicle(new Vector3(0f, 0f, targetZ), 0f, snapToStaticSag: true);
                    vehicleAdapter.SyncPresentation(0f, immediate: true, alpha: 1f);
                }
                if (_cliGunner)
                {
                    var cam = FindAnyObjectByType<TrackedAimCameraController>();
                    if (cam != null) cam.SetViewMode(TrackedAimViewMode.Gunner);
                }
                if (!float.IsNaN(_cliAimYaw) || !float.IsNaN(_cliAimPitch))
                {
                    var cam = FindAnyObjectByType<TrackedAimCameraController>();
                    if (cam != null)
                    {
                        float y = float.IsNaN(_cliAimYaw) ? 0f : _cliAimYaw;
                        float p = float.IsNaN(_cliAimPitch) ? -1f : _cliAimPitch;
                        cam.SetDesiredAimDirect(y, p);
                        if (vehicleAdapter != null)
                        {
                            for (int k = 0; k < 60; k++)
                                vehicleAdapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(k + 1), 0f, 0f, true, true, y, p));
                        }
                    }
                }
                if (!string.IsNullOrEmpty(_cliCapturePath) || !string.IsNullOrEmpty(_cliReloadSeqDir) || !string.IsNullOrEmpty(_cliCapture2Path) || !string.IsNullOrEmpty(_cliCapture3Path) || !string.IsNullOrEmpty(_cliStatusOutPath) || !string.IsNullOrEmpty(_cliNvMode) || _cliKillPlayerAtSec > 0f || _cliQuitAfterSec > 0f || _cliGunner || _cliCloseTarget || _cliMoveFwd || !float.IsNaN(_cliSpawnZ) || !float.IsNaN(_cliAimYaw))
                {
                    Application.runInBackground = true;
                }
            }
#endif
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly Color NeutralizedTint = new Color(0.24f, 0.25f, 0.27f, 1f);

        private CombatVfxPool _combatVfxPool;
        private DestructionVfxPool _destructionVfxPool;
        private CombatAudioCoordinator _combatAudio;
        private CrewVoiceCoordinator _crewVoice;
        private TrackedAimCameraController _aimCam;
        private bool _reloadCuePlayedForCycle;
        private bool _wasReloadingLastTick;
        private uint _crewEventSeq;
        private readonly VehicleLifecycleStateMachine _playerLifecycle = new VehicleLifecycleStateMachine();
        private readonly List<SpectatorCandidate> _spectatorCandidates = new List<SpectatorCandidate>(8);
        private MeshRenderer[] _hullTintRenderers;
        private MaterialPropertyBlock _neutralizedMpb;
        private bool _offlineNeutralizedVisual;
        private bool _isOfflineSpectating;
        private ulong _spectateTargetId;
        private int _offlineRespawnCount;
        private int _offlineSpectatorSwitches;
        private int _offlineSpawnCursor;
        public CombatVfxPool CombatVfxPool => _combatVfxPool;
        public DestructionVfxPool DestructionVfxPool => _destructionVfxPool;
        public CombatAudioCoordinator CombatAudio => _combatAudio;
        public VehicleLifecycleStateMachine PlayerLifecycle => _playerLifecycle;
        public RespawnPolicy ActiveRespawnPolicy => respawnPolicy ?? (respawnPolicy = RespawnPolicy.CreateTrainingDefault());
        public bool IsOfflineSpectating => _isOfflineSpectating;
        public ulong OfflineSpectateTargetId => _spectateTargetId;
        public int OfflineRespawnCount => _offlineRespawnCount;
        public int OfflineSpectatorSwitches => _offlineSpectatorSwitches;

        public void SetRespawnPolicy(RespawnPolicy policy)
        {
            respawnPolicy = policy ?? RespawnPolicy.CreateTrainingDefault();
            _playerLifecycle.SetPolicy(respawnPolicy);
        }

        public void SetOfflineRespawnPoints(Vector3[] positions, float[] yawDegrees)
        {
            respawnPositions = positions;
            respawnYawDegrees = yawDegrees;
        }

        public void SetOfflineSpectatorVehicles(Transform[] vehicles)
        {
            spectatorVehicles = vehicles;
        }

        public string GetOfflineSpectatedLabel()
        {
            if (_spectateTargetId == 0) return "NO SURVIVING VEHICLES";
            int idx = (int)_spectateTargetId - 2000;
            if (spectatorVehicles != null && idx >= 0 && idx < spectatorVehicles.Length && spectatorVehicles[idx] != null)
            {
                return spectatorVehicles[idx].name;
            }
            return $"Vehicle {_spectateTargetId}";
        }

        public void ResetTraining(bool resetVehicle = true)
        {
            if (!_initialized) Initialize();
            _weaponSim.Reset();
            _projectileSim.Reset();
            if (_playerHealth != null) _playerHealth.Reset();
            _stepEvents.Clear();
            _simAccum = 0f;
            _commandSeq = 0;
            _simTick = 0;
            _damageEventSeq = 0;
            LastHitBannerRemaining = 0f;
            LastDamagePopupRemaining = 0f;
            LastDamageReceivedRemaining = 0f;
            if (_crewVoice != null) _crewVoice.ClearAndReset();
            LastRejectFeedbackRemaining = 0f;
            LastDamageDealtAmount = 0;
            LastDamageReceivedAmount = 0;
            TotalDamageDealt = 0;
            TargetsNeutralizedCount = 0;
            LastHitTarget = null;
            LastHitKind = CombatHitKind.None;
            LastHitDistanceM = 0f;
            LastHitTargetId = 0;
            LastInputBlockedByUi = false;
            _latchedFirePressed = false;
            if (visualPool != null) visualPool.ClearAll();
            if (_combatVfxPool != null) _combatVfxPool.ClearAll();
            if (_destructionVfxPool != null) _destructionVfxPool.ClearAll();
            if (_combatAudio != null) _combatAudio.StopAll();
            if (vehicleAdapter != null && vehicleAdapter.VisualRig != null) vehicleAdapter.VisualRig.ResetBarrelRecoil();
            if (_aimCam != null) _aimCam.ClearFiringCameraKick();
            _playerLifecycle.ForceResetActive();
            ExitOfflineSpectatorMode();
            ApplyOfflineNeutralizedVisual(false);
            if (vehicleAdapter != null) vehicleAdapter.SetCombatLockout(false);
            _reloadCuePlayedForCycle = false;
            _wasReloadingLastTick = false;
            if (targets != null)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] != null) targets[i].ResetTarget();
                }
            }
            if (resetVehicle && vehicleAdapter != null)
            {
                vehicleAdapter.ResetToSpawn();
            }
            TrainingResetCount++;
        }

        private void EnterOfflineSpectatorMode()
        {
            _isOfflineSpectating = true;
            _spectateTargetId = 0;
            CycleOfflineSpectatorTarget(0);
        }

        public void ExitOfflineSpectatorMode()
        {
            if (!_isOfflineSpectating) return;
            _isOfflineSpectating = false;
            _spectateTargetId = 0;
            if (vehicleAdapter != null && _aimCam != null)
            {
                _aimCam.BindVehicle(vehicleAdapter.CameraTarget, vehicleAdapter.TurretPivot, vehicleAdapter.transform);
            }
        }

        public bool CycleOfflineSpectatorTarget(int stepOffset)
        {
            _spectatorCandidates.Clear();
            if (spectatorVehicles != null)
            {
                for (int i = 0; i < spectatorVehicles.Length; i++)
                {
                    Transform t = spectatorVehicles[i];
                    if (t == null || !t.gameObject.activeInHierarchy) continue;
                    _spectatorCandidates.Add(new SpectatorCandidate(2000UL + (ulong)i, 1, isAliveAndActive: true, isConnected: true));
                }
            }
            if (!SpectatorEligibility.TrySelectTarget(_spectatorCandidates, PlayerEntityId, 1, ActiveRespawnPolicy.allowSpectateEnemies, _spectateTargetId, stepOffset, out ulong chosen))
            {
                _spectateTargetId = 0;
                return false;
            }
            if (chosen != _spectateTargetId)
            {
                _spectateTargetId = chosen;
                _offlineSpectatorSwitches++;
                int idx = (int)chosen - 2000;
                if (spectatorVehicles != null && idx >= 0 && idx < spectatorVehicles.Length && spectatorVehicles[idx] != null && _aimCam != null)
                {
                    Transform target = spectatorVehicles[idx];
                    _aimCam.BindVehicle(target, null, target);
                }
            }
            return true;
        }

        private bool TrySelectOfflineSafeRespawn(out Vector3 spawnPos, out float spawnYaw)
        {
            spawnPos = vehicleAdapter != null ? vehicleAdapter.transform.position : Vector3.zero;
            spawnYaw = 0f;
            Vector3 basePos = vehicleAdapter != null ? vehicleAdapter.transform.position : new Vector3(0f, 0f, -180f);
            Vector3[] candidates = (respawnPositions != null && respawnPositions.Length > 0)
                ? respawnPositions
                : new[] { new Vector3(0f, 0f, -180f), new Vector3(-12f, 0f, -180f), new Vector3(12f, 0f, -180f) };
            Vector3 boxHalf = new Vector3(1.9f, 1.3f, 3.8f);

            int start = _offlineSpawnCursor % candidates.Length;
            _offlineSpawnCursor++;
            for (int k = 0; k < candidates.Length; k++)
            {
                int idx = (start + k) % candidates.Length;
                Vector3 c = candidates[idx];
                float yaw = respawnYawDegrees != null && idx < respawnYawDegrees.Length ? respawnYawDegrees[idx] : 0f;
                if (TrySnapGroundAndCheckClear(c, yaw, boxHalf, out Vector3 snapped))
                {
                    spawnPos = snapped;
                    spawnYaw = yaw;
                    return true;
                }
            }
            Vector3 anchor = candidates[0];
            for (int r = 1; r <= 3; r++)
            {
                float radius = r * 12f;
                for (int a = 0; a < 8; a++)
                {
                    float rad = (a * 45f) * Mathf.Deg2Rad;
                    Vector3 c = anchor + new Vector3(Mathf.Cos(rad) * radius, 0f, Mathf.Sin(rad) * radius);
                    if (TrySnapGroundAndCheckClear(c, 0f, boxHalf, out Vector3 snapped))
                    {
                        spawnPos = snapped;
                        spawnYaw = 0f;
                        return true;
                    }
                }
            }
            spawnPos = basePos;
            return false;
        }

        private bool TrySnapGroundAndCheckClear(Vector3 candidate, float yawDeg, Vector3 boxHalf, out Vector3 snappedPos)
        {
            snappedPos = candidate;
            int terrainOnlyGroundMask = respawnGroundMask.value & (1 << 8);
            if (terrainOnlyGroundMask != 0 && Physics.Raycast(candidate + Vector3.up * 25f, Vector3.down, out RaycastHit hit, 60f, terrainOnlyGroundMask, QueryTriggerInteraction.Ignore))
            {
                snappedPos = hit.point;
            }
            int envOnlyMask = respawnObstacleMask.value & ~(1 << 8) & ~(1 << 10);
            if (envOnlyMask != 0 && Physics.CheckBox(snappedPos + Vector3.up * (boxHalf.y + 0.35f), boxHalf, Quaternion.Euler(0f, yawDeg, 0f), envOnlyMask, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            return true;
        }

        public void CompleteOfflineRespawn(Vector3 spawnPos, float spawnYaw)
        {
            _playerLifecycle.CompleteRespawn();
            _playerHealth?.Reset();
            _weaponSim?.Reset();
            _weaponSim?.SetDisabled(false);
            _projectileSim?.Reset();
            visualPool?.ClearAll();
            _destructionVfxPool?.ClearForEntity(PlayerEntityId);
            _combatAudio?.StopAll();
            _reloadCuePlayedForCycle = false;
            _wasReloadingLastTick = false;
            _latchedFirePressed = false;
            ExitOfflineSpectatorMode();
            ApplyOfflineNeutralizedVisual(false);
            if (vehicleAdapter != null)
            {
                vehicleAdapter.SetCombatLockout(false);
                if (vehicleAdapter.Authority != null)
                {
                    vehicleAdapter.Authority.ResetVehicle(spawnPos, spawnYaw, snapToStaticSag: true);
                    vehicleAdapter.SyncPresentation(0f, immediate: true, alpha: 1f);
                }
                else
                {
                    vehicleAdapter.ResetToSpawn();
                }
                if (_aimCam != null)
                {
                    _aimCam.BindVehicle(vehicleAdapter.CameraTarget, vehicleAdapter.TurretPivot, vehicleAdapter.transform);
                    _aimCam.ClearFiringCameraKick();
                }
            }
            _offlineRespawnCount++;
            // Clear stale cues from destroyed state, then announce confirmed respawn on new generation.
            if (_crewVoice != null)
            {
                _crewVoice.ClearAndReset();
                _crewVoice.NotifyOutcome(CrewVoiceOutcome.Respawned, PlayerEntityId, _playerLifecycle.Generation, ++_crewEventSeq, confirmedAuthoritative: true);
            }
        }

        private void ApplyOfflineNeutralizedVisual(bool neutralized)
        {
            if (neutralized == _offlineNeutralizedVisual) return;
            _offlineNeutralizedVisual = neutralized;
            if (vehicleAdapter == null || vehicleAdapter.VisualRig == null) return;
            TrackedVehicleVisualRig rig = vehicleAdapter.VisualRig;
            if (_hullTintRenderers == null)
            {
                var all = rig.GetComponentsInChildren<MeshRenderer>(true);
                var list = new List<MeshRenderer>(all.Length);
                for (int i = 0; i < all.Length; i++)
                {
                    var mr = all[i];
                    if (mr == null) continue;
                    if (ContainsRenderer(rig.LeftTrackRenderers, mr) || ContainsRenderer(rig.RightTrackRenderers, mr) || ContainsRenderer(rig.PeerAccentRenderers, mr))
                        continue;
                    list.Add(mr);
                }
                _hullTintRenderers = list.ToArray();
            }
            if (_neutralizedMpb == null) _neutralizedMpb = new MaterialPropertyBlock();
            for (int i = 0; i < _hullTintRenderers.Length; i++)
            {
                var r = _hullTintRenderers[i];
                if (r == null) continue;
                if (neutralized)
                {
                    _neutralizedMpb.SetColor(BaseColorId, NeutralizedTint);
                    _neutralizedMpb.SetColor(ColorId, NeutralizedTint);
                    r.SetPropertyBlock(_neutralizedMpb);
                }
                else
                {
                    r.SetPropertyBlock(null);
                }
            }
        }

        private static bool ContainsRenderer(Renderer[] arr, Renderer c)
        {
            if (arr == null || c == null) return false;
            for (int i = 0; i < arr.Length; i++) if (arr[i] == c) return true;
            return false;
        }

        private void Update()
        {
            if (!_initialized) Initialize();

#if !UNITY_EDITOR
            if (_cliAutoFire || _cliMoveFwd || !string.IsNullOrEmpty(_cliCapturePath) || !string.IsNullOrEmpty(_cliReloadSeqDir) || !string.IsNullOrEmpty(_cliNvMode) || _cliQuitAfterSec > 0f)
            {
                _cliElapsed += Time.unscaledDeltaTime;
                if (!string.IsNullOrEmpty(_cliNvMode) && _cliNvFrameMs.Count < 4096)
                {
                    _cliNvFrameMs.Add(Time.unscaledDeltaTime * 1000f);
                    if (_destructionVfxPool != null)
                    {
                        if (_destructionVfxPool.ActiveParticleCount > _cliPeakParticles) _cliPeakParticles = _destructionVfxPool.ActiveParticleCount;
                        if (_destructionVfxPool.ActiveSlotCount > _cliPeakSlots) _cliPeakSlots = _destructionVfxPool.ActiveSlotCount;
                        if (_destructionVfxPool.ActiveDynamicLightCount > _cliPeakLights) _cliPeakLights = _destructionVfxPool.ActiveDynamicLightCount;
                    }
                    if (_combatAudio != null && _combatAudio.ActiveVoiceCount > _cliPeakVoices) _cliPeakVoices = _combatAudio.ActiveVoiceCount;
                }
                StepCliNvMode();
                if (_cliMoveFwd && vehicleAdapter != null)
                {
                    vehicleAdapter.SetExternalControl(true, new TrackedAimDriveCommand(++_commandSeq, 0.70f, 0f, false, true, 0f, -1f));
                }
                if (_cliAutoFire && _cliAutoFiresDone < _cliAutoFireCount && _cliElapsed >= _cliNextAutoFireAt)
                {
                    SetExternalFireOverride(true, true, false);
                    _cliAutoFiresDone++;
                    _cliNextAutoFireAt = _cliElapsed + 2.55f;
                }
                else if (_cliAutoFire)
                {
                    SetExternalFireOverride(false, false, false);
                }
                if (_cliTestPlayerHit && !_cliTestPlayerHitDone && _cliElapsed >= 1.25f)
                {
                    _cliTestPlayerHitDone = true;
                    SimulateExternalTestHitOnPlayer(damageProfile.standardDamage);
                }
                if (_cliKillPlayerAtSec > 0f && !_cliKillPlayerDone && _cliElapsed >= _cliKillPlayerAtSec)
                {
                    _cliKillPlayerDone = true;
                    SimulateExternalTestHitOnPlayer(damageProfile.vehicleMaxHealth);
                }
                if (!string.IsNullOrEmpty(_cliCapture2Path) && _cliCapture2AtSec > 0f && !_cliShot2Done && _cliElapsed >= _cliCapture2AtSec)
                {
                    _cliShot2Done = true;
                    string d2 = System.IO.Path.GetDirectoryName(_cliCapture2Path);
                    if (!string.IsNullOrEmpty(d2)) System.IO.Directory.CreateDirectory(d2);
                    ScreenCapture.CaptureScreenshot(_cliCapture2Path);
                }
                if (!string.IsNullOrEmpty(_cliCapture3Path) && _cliCapture3AtSec > 0f && !_cliShot3Done && _cliElapsed >= _cliCapture3AtSec)
                {
                    _cliShot3Done = true;
                    string d3 = System.IO.Path.GetDirectoryName(_cliCapture3Path);
                    if (!string.IsNullOrEmpty(d3)) System.IO.Directory.CreateDirectory(d3);
                    ScreenCapture.CaptureScreenshot(_cliCapture3Path);
                }
                if (!string.IsNullOrEmpty(_cliReloadSeqDir) && _cliElapsed >= _cliNextSeqTime && _cliSeqFrameIdx < 36)
                {
                    System.IO.Directory.CreateDirectory(_cliReloadSeqDir);
                    string seqPath = System.IO.Path.Combine(_cliReloadSeqDir, $"frame_{_cliSeqFrameIdx:000}.png");
                    ScreenCapture.CaptureScreenshot(seqPath);
                    _cliSeqFrameIdx++;
                    _cliNextSeqTime = _cliElapsed + 0.09f;
                }
                float captureAtSec = _cliCaptureAtSec > 0f ? _cliCaptureAtSec : (_cliAutoFire ? 1.18f : 1.45f);
                if (!_cliShotDone && !string.IsNullOrEmpty(_cliCapturePath) && _cliElapsed >= captureAtSec)
                {
                    _cliShotDone = true;
                    string dir = System.IO.Path.GetDirectoryName(_cliCapturePath);
                    if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
                    ScreenCapture.CaptureScreenshot(_cliCapturePath);
                }
                if (_cliQuitAfterSec > 0f && _cliElapsed >= _cliQuitAfterSec)
                {
                    if (!string.IsNullOrEmpty(_cliStatusOutPath) && !_cliStatusWritten)
                    {
                        _cliStatusWritten = true;
                        _cliRssEnd = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                        _cliNvFrameMs.Sort();
                        float p99 = _cliNvFrameMs.Count > 0 ? _cliNvFrameMs[Mathf.Clamp((int)(_cliNvFrameMs.Count * 0.99f), 0, _cliNvFrameMs.Count - 1)] : 0f;
                        float avgMs = 0f;
                        for (int k = 0; k < _cliNvFrameMs.Count; k++) avgMs += _cliNvFrameMs[k];
                        float avgFps = (_cliNvFrameMs.Count > 0 && avgMs > 0f) ? (1000f * _cliNvFrameMs.Count / avgMs) : 0f;
                        string sd = System.IO.Path.GetDirectoryName(_cliStatusOutPath);
                        if (!string.IsNullOrEmpty(sd)) System.IO.Directory.CreateDirectory(sd);
                        string json = $"{{\"nvMode\":\"{_cliNvMode ?? ""}\",\"lifecycleState\":\"{_playerLifecycle.State}\",\"generation\":{_playerLifecycle.Generation},\"hp\":{(_playerHealth != null ? _playerHealth.CurrentHp : -1)},\"maxHp\":{(_playerHealth != null ? _playerHealth.MaxHp : -1)},\"respawnCount\":{_offlineRespawnCount},\"respawnDelayConfiguredSec\":{ActiveRespawnPolicy.respawnDelaySeconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)},\"spectating\":{(_isOfflineSpectating ? "true" : "false")},\"spectateTargetId\":{_spectateTargetId},\"spectateLabel\":\"{GetOfflineSpectatedLabel()}\",\"controlDisabled\":{(_playerLifecycle.IsControlDisabled ? "true" : "false")},\"deferredConfirmed\":{(_cliDeferredConfirmed ? "true" : "false")},\"qeSafeVerified\":{(_cliQeSafeVerified ? "true" : "false")},\"targetLossFallbackOk\":{(_cliTargetLossFallbackOk ? "true" : "false")},\"f5ResetOk\":{(_cliF5ResetOk ? "true" : "false")},\"playedDestructions\":{(_destructionVfxPool != null ? _destructionVfxPool.PlayedDestructionCount : 0)},\"activeDestructionSlots\":{(_destructionVfxPool != null ? _destructionVfxPool.ActiveSlotCount : 0)},\"activeParticles\":{(_destructionVfxPool != null ? _destructionVfxPool.ActiveParticleCount : 0)},\"peakParticles\":{_cliPeakParticles},\"peakSlots\":{_cliPeakSlots},\"peakLights\":{_cliPeakLights},\"peakCombatVoices\":{_cliPeakVoices},\"postC1Slots\":{_cliPostC1Slots},\"postC1Particles\":{_cliPostC1Particles},\"postC1Lights\":{_cliPostC1Lights},\"postC2Slots\":{_cliPostC2Slots},\"postC2Particles\":{_cliPostC2Particles},\"postC2Lights\":{_cliPostC2Lights},\"avgFps\":{avgFps.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)},\"p99Ms\":{p99.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)},\"rssStartBytes\":{_cliRssStart},\"rssAfterC1Bytes\":{_cliRssAfterC1},\"rssAfterC2Bytes\":{_cliRssAfterC2},\"rssEndBytes\":{_cliRssEnd},\"appVersion\":\"{Application.version}\"}}";
                        System.IO.File.WriteAllText(_cliStatusOutPath, json);
                    }
                    CleanupCliTempObjects();
                    Application.Quit(0);
                    return;
                }
            }
#endif

            if (Keyboard.current != null && Keyboard.current.f5Key.wasPressedThisFrame)
            {
                ResetTraining(resetVehicle: true);
                return;
            }
#if UNITY_EDITOR || DEBUG
            if (Keyboard.current != null && Keyboard.current.f7Key.wasPressedThisFrame)
            {
                SimulateExternalTestHitOnPlayer(damageProfile.standardDamage);
            }
#endif

            if (LastHitBannerRemaining > 0f)
            {
                LastHitBannerRemaining = Mathf.Max(0f, LastHitBannerRemaining - Time.unscaledDeltaTime);
            }
            if (LastDamagePopupRemaining > 0f)
            {
                LastDamagePopupRemaining = Mathf.Max(0f, LastDamagePopupRemaining - Time.unscaledDeltaTime);
            }
            if (LastDamageReceivedRemaining > 0f)
            {
                LastDamageReceivedRemaining = Mathf.Max(0f, LastDamageReceivedRemaining - Time.unscaledDeltaTime);
            }
            if (LastRejectFeedbackRemaining > 0f)
            {
                LastRejectFeedbackRemaining = Mathf.Max(0f, LastRejectFeedbackRemaining - Time.unscaledDeltaTime);
            }

            if (_isOfflineSpectating && Keyboard.current != null)
            {
                if (Keyboard.current.qKey.wasPressedThisFrame) CycleOfflineSpectatorTarget(-1);
                else if (Keyboard.current.eKey.wasPressedThisFrame) CycleOfflineSpectatorTarget(1);
            }

            bool inputActive = _externalFireOverride || (inputReader == null ? Application.isFocused : inputReader.IsInputActive);
            bool blockedByUi = !_externalFireOverride && IsPointerBlockedByUi();
            LastInputBlockedByUi = blockedByUi;

            if (!inputActive)
            {
                // Hold simulation timers while paused/unfocused; never fire or advance projectiles behind menu.
                _latchedFirePressed = false;
                return;
            }

            bool firePressed;
            bool fireHeld;
            if (_externalFireOverride)
            {
                firePressed = _externalFirePressed;
                fireHeld = _externalFireHeld;
                _externalFirePressed = false;
            }
            else if (blockedByUi)
            {
                if (inputReader != null) inputReader.ConsumeFirePressed();
                _latchedFirePressed = false;
                firePressed = false;
                fireHeld = false;
            }
            else
            {
                firePressed = inputReader != null && inputReader.ConsumeFirePressed();
                fireHeld = inputReader != null && inputReader.IsFireHeld;
            }
            if (firePressed) _latchedFirePressed = true;

            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            _simAccum += dt;

            _simWatch.Restart();
            int steps = 0;
            while (_simAccum >= FixedStepSeconds && steps < MaxSubStepsPerFrame)
            {
                _simAccum -= FixedStepSeconds;
                bool consumePress = _latchedFirePressed;
                _latchedFirePressed = false;
                StepSingleFixedTick(FixedStepSeconds, consumePress, fireHeld, gameplayValid: true);
                steps++;
            }
            _simWatch.Stop();
            LastSimCpuMs = (float)_simWatch.Elapsed.TotalMilliseconds;

            _presWatch.Restart();
            if (visualPool != null)
            {
                visualPool.SyncFromSimulator(_projectileSim, dt);
            }
            _presWatch.Stop();
            LastPresCpuMs = (float)_presWatch.Elapsed.TotalMilliseconds;
        }

        public void StepFixedExternal(in CombatCommand command, float dt = FixedStepSeconds)
        {
            if (!_initialized) Initialize();
            StepSingleFixedTick(dt, command.FirePressed, command.FireHeld, command.GameplayStateValid);
            if (visualPool != null) visualPool.SyncFromSimulator(_projectileSim, dt);
        }

        private void StepSingleFixedTick(float dt, bool firePressed, bool fireHeld, bool gameplayValid)
        {
            _simTick++;
            _playerLifecycle.Step(dt, out bool lcEnteredDestroyed, out uint lcDestEventId, out bool lcReadyToRespawn);
            if (lcEnteredDestroyed)
            {
                TriggerOfflinePlayerDestructionPresentation(lcDestEventId);
            }
            if (lcReadyToRespawn)
            {
                if (TrySelectOfflineSafeRespawn(out Vector3 sPos, out float sYaw))
                {
                    CompleteOfflineRespawn(sPos, sYaw);
                }
            }

            if (_playerLifecycle.IsControlDisabled)
            {
                _weaponSim.SetDisabled(true);
                if (vehicleAdapter != null) vehicleAdapter.SetCombatLockout(true);
                firePressed = false;
                fireHeld = false;
            }

            _weaponSim.StepCooldown(dt);
            bool isReloadingNow = _weaponSim.CurrentReloadState == ReloadState.Reloading;
            if (isReloadingNow)
            {
                if (!_reloadCuePlayedForCycle && _weaponSim.ReloadRemainingSeconds <= 1.05f && _combatAudio != null)
                {
                    _reloadCuePlayedForCycle = true;
                    _combatAudio.PlayReload(GetMuzzlePosition());
                }
            }
            else
            {
                if (_wasReloadingLastTick && !_playerLifecycle.IsControlDisabled && _crewVoice != null)
                {
                    _crewVoice.NotifyOutcome(CrewVoiceOutcome.ReloadReady, PlayerEntityId, _playerLifecycle.Generation, ++_crewEventSeq, confirmedAuthoritative: true);
                }
                _reloadCuePlayedForCycle = false;
            }
            _wasReloadingLastTick = isReloadingNow;
            if (LastRejectFeedbackRemaining > 0f)
            {
                LastRejectFeedbackRemaining = Mathf.Max(0f, LastRejectFeedbackRemaining - dt);
            }

            if (firePressed || (weaponProfile.allowHeldAutoFire && fireHeld))
            {
                bool moving = vehicleAdapter != null && vehicleAdapter.CurrentState.IsValid &&
                              Mathf.Abs(vehicleAdapter.CurrentState.Vehicle.ForwardSpeedMps) > 0.25f;
                Vector3 trunnion = GetTrunnionPosition();
                Vector3 muzzle = GetMuzzlePosition();
                Vector3 dir = GetFireDirection();
                var cmd = new CombatCommand(++_commandSeq, firePressed, fireHeld, gameplayValid, moving);
                if (_weaponSim.TryFire(in cmd, PlayerEntityId, _simTick, trunnion, muzzle, dir, _worldProbe, _projectileSim, out uint projId, out FireRejectReason rejectReason, out _))
                {
                    // Do NOT clear crew voice on firing — only on reset/respawn/disable/disconnect!
                    LastRejectFeedbackRemaining = 0f;
                    // Shared IF-012 presentation-only firing effects (zero gameplay/aiming mutation).
                    if (_combatVfxPool != null)
                    {
                        _combatVfxPool.PlayMuzzleShot(PlayerEntityId, projId, muzzle, dir);
                    }
                    if (_combatAudio != null)
                    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        var devCap = FindAnyObjectByType<DevAudioMixCapture>();
                        if (devCap != null && devCap.IsCapturing)
                        {
                            devCap.RecordEvent("audio_scheduled_fire", PlayerEntityId, projId, "PlayFire dispatch");
                        }
#endif
                        _combatAudio.PlayFire(PlayerEntityId, projId, muzzle, isLocal: true);
                    }
                    if (vehicleAdapter != null && vehicleAdapter.VisualRig != null)
                    {
                        CombatPresentationProfile cp = _combatVfxPool != null ? _combatVfxPool.Profile : CombatPresentationProfile.CreateDefault();
                        if (cp.enableBarrelRecoil) vehicleAdapter.VisualRig.TriggerBarrelRecoil(cp.barrelRecoilDistanceM, cp.recoilKickInSec, cp.recoilRecoverSec);
                    }
                    if (_aimCam != null)
                    {
                        CombatPresentationProfile cp = _combatVfxPool != null ? _combatVfxPool.Profile : CombatPresentationProfile.CreateDefault();
                        if (cp.enableCameraFeedback) _aimCam.AddFiringCameraKick(cp.cameraKickPitchDeg, cp.cameraKickBackM, cp.cameraKickRecoverSec);
                    }
                    // Point-blank valid target inside trunnion->muzzle segment: resolve honestly at contact point.
                    if (_worldProbe != null &&
                        _worldProbe.SweepSegment(trunnion, muzzle, PlayerEntityId, out CombatWorldHit pbHit) &&
                        pbHit.Hit && pbHit.HitKind == CombatHitKind.TrainingTarget &&
                        _projectileSim.TryResolveImmediateHit(projId, in pbHit, out CombatHitEvent pbEvt))
                    {
                        HandleHitEvent(in pbEvt);
                    }
                }
                else if (rejectReason == FireRejectReason.BarrelObstructed)
                {
                    // Transient HUD feedback only — never latch BLOCKED permanently after moving away.
                    LastRejectFeedbackRemaining = 0.35f;
                }
            }

            _stepEvents.Clear();
            _projectileSim.Step(dt, _worldProbe, _stepEvents);
            for (int i = 0; i < _stepEvents.Count; i++)
            {
                HandleHitEvent(_stepEvents[i]);
            }
        }

        public bool ApplyPlayerDamage(in DamageRequest request, out DamageResult result)
        {
            if (!_initialized) Initialize();
            bool ok = _playerHealth.ApplyDamage(in request, damageProfile.allowFriendlyFire, damageProfile.allowSelfDamage, out result);
            if (ok)
            {
                LastDamageReceivedAmount = result.AppliedDamage;
                LastDamageReceivedRemaining = 0.45f;
                if (result.BecameNeutralized && _playerLifecycle.OnZeroHealth(out bool enteredDestroyed, out uint destEventId) && enteredDestroyed)
                {
                    TriggerOfflinePlayerDestructionPresentation(destEventId);
                }
                else if (result.AppliedDamage > 0 && !_playerHealth.IsNeutralized && _crewVoice != null)
                {
                    _crewVoice.NotifyOutcome(CrewVoiceOutcome.PlayerDamaged, PlayerEntityId, _playerLifecycle.Generation, request.EventId != 0 ? request.EventId : ++_crewEventSeq, confirmedAuthoritative: true);
                }
            }
            return ok;
        }

        public void TriggerOfflinePlayerDestructionPresentation(uint eventId)
        {
            Vector3 pos = vehicleAdapter != null ? vehicleAdapter.transform.position : Vector3.zero;
            Transform follow = vehicleAdapter != null ? vehicleAdapter.transform : null;
            _weaponSim?.SetDisabled(true);
            if (vehicleAdapter != null) vehicleAdapter.SetCombatLockout(true);
            ApplyOfflineNeutralizedVisual(true);
            RespawnPolicy rp = ActiveRespawnPolicy;
            _destructionVfxPool?.PlayDestruction(PlayerEntityId, eventId, pos, follow, rp.burningWreckDurationSeconds, rp.extinguishedSmokeTailSeconds);
            _combatAudio?.PlayTankExplosion(PlayerEntityId, eventId, pos, isLocal: true);
            if (_crewVoice != null)
            {
                _crewVoice.NotifyOutcome(CrewVoiceOutcome.PlayerDestroyed, PlayerEntityId, _playerLifecycle.Generation, eventId, confirmedAuthoritative: true);
            }
            _aimCam?.AddFiringCameraKick(1.6f, 0.32f, 0.45f);
            EnterOfflineSpectatorMode();
        }

        public bool SimulateExternalTestHitOnPlayer(int damageAmount)
        {
            var req = new DamageRequest(
                eventId: ++_damageEventSeq,
                projectileId: 0u,
                attackerId: 999UL,
                attackerTeamId: 2,
                targetId: PlayerEntityId,
                targetTeamId: 1,
                amount: damageAmount,
                hitKind: CombatHitKind.Vehicle);
            return ApplyPlayerDamage(in req, out _);
        }

        private void HandleHitEvent(in CombatHitEvent evt)
        {
            if (evt.HitKind == CombatHitKind.Expired || evt.HitKind == CombatHitKind.None) return;

            Vector3 origin = GetMuzzlePosition();
            LastHitKind = evt.HitKind;
            LastHitDistanceM = Vector3.Distance(origin, evt.WorldPoint);
            LastHitTargetId = evt.TargetId;

            if (visualPool != null)
            {
                visualPool.ShowImpactMarker(evt.WorldPoint, evt.HitKind == CombatHitKind.TrainingTarget);
            }
            if (_combatVfxPool != null)
            {
                _combatVfxPool.PlayImpact(evt.OwnerId != 0 ? evt.OwnerId : PlayerEntityId, evt.EventId != 0 ? evt.EventId : evt.ProjectileId, evt.WorldPoint, evt.WorldNormal, evt.HitKind);
            }
            if (_combatAudio != null)
            {
                _combatAudio.PlayImpact(evt.OwnerId != 0 ? evt.OwnerId : PlayerEntityId, evt.EventId != 0 ? evt.EventId : evt.ProjectileId, evt.WorldPoint, evt.HitKind);
            }

            if (evt.HitKind == CombatHitKind.TrainingTarget)
            {
                TrainingTargetPractice target = FindTargetById(evt.TargetId);
                if (target != null)
                {
                    LastHitTarget = target;
                    var req = new DamageRequest(
                        eventId: evt.EventId != 0 ? evt.EventId : ++_damageEventSeq,
                        projectileId: evt.ProjectileId,
                        attackerId: evt.OwnerId != 0 ? evt.OwnerId : PlayerEntityId,
                        attackerTeamId: 1,
                        targetId: evt.TargetId,
                        targetTeamId: 0,
                        amount: damageProfile.standardDamage,
                        hitKind: CombatHitKind.TrainingTarget);
                    if (target.ApplyDamage(in req, damageProfile.allowFriendlyFire, damageProfile.allowSelfDamage, out DamageResult dmgRes))
                    {
                        _weaponSim.RecordTargetHit();
                        TotalDamageDealt += dmgRes.AppliedDamage;
                        LastDamageDealtAmount = dmgRes.AppliedDamage;
                        LastDamagePopupRemaining = 0.65f;
                        LastHitBannerRemaining = 0.85f;
                        if (dmgRes.BecameNeutralized)
                        {
                            TargetsNeutralizedCount++;
                            if (_crewVoice != null)
                                _crewVoice.NotifyOutcome(CrewVoiceOutcome.TargetDestroyed, evt.TargetId, 0u, evt.EventId != 0 ? evt.EventId : ++_crewEventSeq, confirmedAuthoritative: true);
                        }
                        else if (dmgRes.AppliedDamage > 0 && _crewVoice != null)
                        {
                            _crewVoice.NotifyOutcome(CrewVoiceOutcome.HitDamage, evt.TargetId, 0u, evt.EventId != 0 ? evt.EventId : ++_crewEventSeq, confirmedAuthoritative: true);
                        }
                        else if (_crewVoice != null)
                        {
                            _crewVoice.NotifyOutcome(CrewVoiceOutcome.NoDamage, evt.TargetId, 0u, evt.EventId != 0 ? evt.EventId : ++_crewEventSeq, confirmedAuthoritative: true);
                        }
                    }
                    else
                    {
                        LastDamageDealtAmount = 0;
                        LastHitBannerRemaining = 0.35f;
                        if (_crewVoice != null)
                            _crewVoice.NotifyOutcome(CrewVoiceOutcome.NoDamage, evt.TargetId, 0u, evt.EventId != 0 ? evt.EventId : ++_crewEventSeq, confirmedAuthoritative: true);
                    }
                }
            }
            else
            {
                LastHitBannerRemaining = 0.45f;
                // Explicit authoritative terrain/environment resolution (NOT network silence).
                if (_crewVoice != null && (evt.HitKind == CombatHitKind.Terrain || evt.HitKind == CombatHitKind.Environment))
                {
                    _crewVoice.NotifyOutcome(CrewVoiceOutcome.Miss, evt.OwnerId != 0 ? evt.OwnerId : PlayerEntityId, 0u, evt.EventId != 0 ? evt.EventId : ++_crewEventSeq, confirmedAuthoritative: true);
                }
            }
        }

        private TrainingTargetPractice FindTargetById(ulong id)
        {
            if (targets == null) return null;
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] != null && targets[i].TargetId == id) return targets[i];
            }
            return null;
        }

        private bool IsPointerBlockedByUi()
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return true;
            }
            if (_externalUiBlockCheck != null && Mouse.current != null)
            {
                if (_externalUiBlockCheck(Mouse.current.position.ReadValue()))
                {
                    return true;
                }
            }
            return false;
        }

        private Vector3 GetTrunnionPosition()
        {
            if (vehicleAdapter != null && vehicleAdapter.BarrelPivot != null) return vehicleAdapter.BarrelPivot.position;
            if (vehicleAdapter != null && vehicleAdapter.TurretPivot != null) return vehicleAdapter.TurretPivot.position;
            return transform.position + Vector3.up * 1.8f;
        }

        private Vector3 GetMuzzlePosition()
        {
            if (vehicleAdapter != null && vehicleAdapter.MuzzlePoint != null) return vehicleAdapter.MuzzlePoint.position;
            return GetTrunnionPosition() + GetFireDirection() * 3.0f;
        }

        private Vector3 GetFireDirection()
        {
            if (vehicleAdapter != null && vehicleAdapter.MuzzlePoint != null) return vehicleAdapter.MuzzlePoint.forward;
            if (vehicleAdapter != null && vehicleAdapter.BarrelPivot != null) return vehicleAdapter.BarrelPivot.forward;
            return transform.forward;
        }

#if !UNITY_EDITOR
        private void StepCliNvMode()
        {
            if (string.IsNullOrEmpty(_cliNvMode) || !Debug.isDebugBuild) return;

            if (_cliNvMode == "all-blocked-respawn")
            {
                if (!_cliNvStageDone1 && _cliElapsed >= 0.4f)
                {
                    _cliNvStageDone1 = true;
                    _cliRssStart = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                    var blockers = new List<GameObject>();
                    Vector3[] primary = { new Vector3(0f, 0f, -180f), new Vector3(-12f, 0f, -180f), new Vector3(12f, 0f, -180f) };
                    foreach (var p in primary) blockers.Add(SpawnEnvBlocker(p));
                    Vector3 anchor = primary[0];
                    for (int r = 1; r <= 3; r++)
                    {
                        float rad = r * 12f;
                        for (int a = 0; a < 8; a++)
                        {
                            float ang = a * 45f * Mathf.Deg2Rad;
                            blockers.Add(SpawnEnvBlocker(anchor + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad)));
                        }
                    }
                    _cliTempBlockers = blockers.ToArray();
                    Physics.SyncTransforms();
                    var pol = ActiveRespawnPolicy; pol.respawnEnabled = true; pol.respawnDelaySeconds = 1.5f;
                    SetRespawnPolicy(pol);
                    SimulateExternalTestHitOnPlayer(damageProfile.vehicleMaxHealth);
                }
                else if (!_cliNvStageDone2 && _cliElapsed >= 2.6f)
                {
                    _cliNvStageDone2 = true;
                    _cliDeferredConfirmed = (_playerLifecycle.State == VehicleLifecycleState.Respawning) &&
                                            (_playerHealth.CurrentHp == 0) &&
                                            (_offlineRespawnCount == 0);
                }
                else if (!_cliNvStageDone3 && _cliElapsed >= 3.0f)
                {
                    _cliNvStageDone3 = true;
                    if (_cliTempBlockers != null && _cliTempBlockers.Length > 0 && _cliTempBlockers[0] != null)
                    {
                        Destroy(_cliTempBlockers[0]);
                        _cliTempBlockers[0] = null;
                        Physics.SyncTransforms();
                    }
                }
            }
            else if (_cliNvMode == "concurrent-4x-stress")
            {
                if (!_cliNvStageDone1 && _cliElapsed >= 0.8f)
                {
                    _cliNvStageDone1 = true;
                    _cliRssStart = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                    Trigger4xSimultaneous(eventBase: 100u);
                }
                else if (!_cliNvStageDone2 && _cliElapsed >= 3.4f)
                {
                    _cliNvStageDone2 = true;
                    Clear4xSimultaneous();
                    _cliPostC1Slots = _destructionVfxPool != null ? _destructionVfxPool.ActiveSlotCount : -1;
                    _cliPostC1Particles = _destructionVfxPool != null ? _destructionVfxPool.ActiveParticleCount : -1;
                    _cliPostC1Lights = _destructionVfxPool != null ? _destructionVfxPool.ActiveDynamicLightCount : -1;
                    _cliRssAfterC1 = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                }
                else if (!_cliNvStageDone3 && _cliElapsed >= 4.0f)
                {
                    _cliNvStageDone3 = true;
                    Trigger4xSimultaneous(eventBase: 200u);
                }
                else if (!_cliNvStageDone4 && _cliElapsed >= 5.8f)
                {
                    _cliNvStageDone4 = true;
                    Clear4xSimultaneous();
                    _cliPostC2Slots = _destructionVfxPool != null ? _destructionVfxPool.ActiveSlotCount : -1;
                    _cliPostC2Particles = _destructionVfxPool != null ? _destructionVfxPool.ActiveParticleCount : -1;
                    _cliPostC2Lights = _destructionVfxPool != null ? _destructionVfxPool.ActiveDynamicLightCount : -1;
                    _cliRssAfterC2 = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                }
            }
            else if (_cliNvMode == "default-5s-and-spec")
            {
                if (!_cliNvStageDone1 && _cliElapsed >= 1.0f)
                {
                    _cliNvStageDone1 = true;
                    _cliRssStart = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                    var a = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    a.name = "SpectatorAlpha"; a.transform.position = new Vector3(-8f, 1.5f, -162f);
                    var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    b.name = "SpectatorBravo"; b.transform.position = new Vector3(8f, 1.5f, -162f);
                    _cliTempDummies = new[] { a, b };
                    SetOfflineSpectatorVehicles(new[] { a.transform, b.transform });
                    // Default 5.0 s respawn (NO override!)
                    SimulateExternalTestHitOnPlayer(damageProfile.vehicleMaxHealth);
                }
                else if (!_cliNvStageDone2 && _cliElapsed >= 2.2f)
                {
                    _cliNvStageDone2 = true;
                    bool sw1 = CycleOfflineSpectatorTarget(1);
                    bool sw2 = CycleOfflineSpectatorTarget(-1);
                    _cliQeSafeVerified = sw1 && sw2;
                    // Disappear target Alpha -> must safely fall back to Bravo.
                    if (_cliTempDummies != null && _cliTempDummies[0] != null) _cliTempDummies[0].SetActive(false);
                    bool fb1 = CycleOfflineSpectatorTarget(0);
                    ulong midTarget = _spectateTargetId;
                    // Disappear target Bravo -> must fall back safely to NO SURVIVING VEHICLES.
                    if (_cliTempDummies != null && _cliTempDummies[1] != null) _cliTempDummies[1].SetActive(false);
                    bool fb2 = !CycleOfflineSpectatorTarget(0) && _spectateTargetId == 0;
                    _cliTargetLossFallbackOk = fb1 && midTarget == 2001UL && fb2;
                }
                else if (!_cliNvStageDone3 && _cliElapsed >= 7.2f)
                {
                    _cliNvStageDone3 = true;
                    // Confirm F5 reset restores cleanly after default 5 s respawn already succeeded.
                    int preResetRespawns = _offlineRespawnCount;
                    ResetTraining(resetVehicle: true);
                    _cliF5ResetOk = preResetRespawns >= 1 &&
                                    _playerLifecycle.State == VehicleLifecycleState.Active &&
                                    _playerHealth.CurrentHp == _playerHealth.MaxHp &&
                                    !_isOfflineSpectating;
                }
            }
            else if (_cliNvMode == "no-survivors-default-5s")
            {
                if (!_cliNvStageDone1 && _cliElapsed >= 1.0f)
                {
                    _cliNvStageDone1 = true;
                    _cliRssStart = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                    SetOfflineSpectatorVehicles(new Transform[0]);
                    SimulateExternalTestHitOnPlayer(damageProfile.vehicleMaxHealth);
                }
                else if (!_cliNvStageDone2 && _cliElapsed >= 2.2f)
                {
                    _cliNvStageDone2 = true;
                    bool qSafe = !CycleOfflineSpectatorTarget(-1);
                    bool eSafe = !CycleOfflineSpectatorTarget(1);
                    _cliQeSafeVerified = qSafe && eSafe && _spectateTargetId == 0 && _playerLifecycle.State == VehicleLifecycleState.Destroyed;
                }
            }
        }

        private GameObject SpawnEnvBlocker(Vector3 pos)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.layer = 9; // Environment obstacle
            go.transform.position = pos + Vector3.up * 1.5f;
            go.transform.localScale = new Vector3(4.5f, 3.0f, 4.5f);
            return go;
        }

        private void Trigger4xSimultaneous(uint eventBase)
        {
            if (_destructionVfxPool == null) return;
            Vector3[] spots =
            {
                new Vector3(-11f, 0f, -158f),
                new Vector3(-3.8f, 0f, -158f),
                new Vector3(3.8f, 0f, -158f),
                new Vector3(11f, 0f, -158f)
            };
            for (int i = 0; i < spots.Length; i++)
            {
                ulong eid = 5000UL + (ulong)i;
                _destructionVfxPool.PlayDestruction(eid, eventBase + (uint)i, spots[i], null, 4.0f, 2.0f);
                _combatAudio?.PlayTankExplosion(eid, eventBase + (uint)i, spots[i], isLocal: false);
            }
        }

        private void Clear4xSimultaneous()
        {
            for (int i = 0; i < 4; i++)
            {
                _destructionVfxPool?.ClearForEntity(5000UL + (ulong)i);
            }
            _combatAudio?.StopAll();
        }

        private void CleanupCliTempObjects()
        {
            if (_cliTempBlockers != null)
            {
                foreach (var b in _cliTempBlockers) if (b != null) Destroy(b);
                _cliTempBlockers = null;
            }
            if (_cliTempDummies != null)
            {
                foreach (var d in _cliTempDummies) if (d != null) Destroy(d);
                _cliTempDummies = null;
            }
        }
#endif
    }
}
