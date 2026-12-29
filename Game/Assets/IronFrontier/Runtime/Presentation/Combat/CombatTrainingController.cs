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
        private const float FixedStepSeconds = 1f / 60f;
        private const int MaxSubStepsPerFrame = 4;

        [Header("Dependencies")]
        [SerializeField] private TrackedArticulatedVehicleAdapter vehicleAdapter;
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private ProjectileVisualPool visualPool;
        [SerializeField] private TrainingTargetPractice[] targets;
        [SerializeField] private LayerMask projectileHitMask = (1 << 8) | (1 << 9) | (1 << 10);

        [Header("Abstract Weapon Config")]
        [SerializeField] private WeaponProfile weaponProfile = new WeaponProfile();

        private readonly List<CombatHitEvent> _stepEvents = new List<CombatHitEvent>(16);
        private readonly Stopwatch _simWatch = new Stopwatch();
        private readonly Stopwatch _presWatch = new Stopwatch();
        private WeaponFiringSimulator _weaponSim;
        private ProjectileSimulator _projectileSim;
        private UnityCombatWorldProbe _worldProbe;
        private Collider[] _targetColliders;
        private Func<Vector2, bool> _externalUiBlockCheck;
        private float _simAccum;
        private uint _commandSeq;
        private uint _simTick;
        private bool _externalFireOverride;
        private bool _externalFirePressed;
        private bool _externalFireHeld;
        private bool _initialized;

#if !UNITY_EDITOR
        private string _cliCapturePath;
        private float _cliCaptureAtSec = -1f;
        private string _cliReloadSeqDir;
        private float _cliNextSeqTime = 0.72f;
        private int _cliSeqFrameIdx;
        private float _cliQuitAfterSec = -1f;
        private bool _cliAutoFire;
        private bool _cliGunner;
        private bool _cliCloseTarget;
        private bool _cliMoveFwd;
        private float _cliSpawnZ = float.NaN;
        private float _cliAimYaw = float.NaN;
        private float _cliAimPitch = float.NaN;
        private float _cliElapsed;
        private bool _cliShotDone;
#endif

        public WeaponProfile WeaponConfig => weaponProfile;
        public WeaponFiringSimulator WeaponSim => _weaponSim;
        public ProjectileSimulator ProjectileSim => _projectileSim;
        public ProjectileVisualPool VisualPool => visualPool;
        public TrainingTargetPractice[] Targets => targets;
        public CombatStateSnapshot CurrentSnapshot => _weaponSim != null ? _weaponSim.CaptureSnapshot(_projectileSim) : default;
        public float LastHitBannerRemaining { get; private set; }
        public float LastRejectFeedbackRemaining { get; private set; }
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

            _weaponSim = new WeaponFiringSimulator(weaponProfile);
            _projectileSim = new ProjectileSimulator(weaponProfile.poolCapacity, weaponProfile.gravityScale);

            Collider[] selfCols = vehicleAdapter != null ? vehicleAdapter.GetComponentsInChildren<Collider>(true) : null;
            _worldProbe = new UnityCombatWorldProbe(projectileHitMask, selfCols);

            if (visualPool != null)
            {
                visualPool.Initialize(weaponProfile.poolCapacity);
            }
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
                    else if (args[i] == "-ironfrontier-combat-gunner") _cliGunner = true;
                    else if (args[i] == "-ironfrontier-combat-close") _cliCloseTarget = true;
                    else if (args[i] == "-ironfrontier-combat-move-fwd") _cliMoveFwd = true;
                    else if (args[i] == "-ironfrontier-combat-spawn-z" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliSpawnZ);
                    else if (args[i] == "-ironfrontier-combat-aim-yaw" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliAimYaw);
                    else if (args[i] == "-ironfrontier-combat-aim-pitch" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliAimPitch);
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
                if (!string.IsNullOrEmpty(_cliCapturePath) || !string.IsNullOrEmpty(_cliReloadSeqDir) || _cliQuitAfterSec > 0f || _cliGunner || _cliCloseTarget || _cliMoveFwd || !float.IsNaN(_cliSpawnZ) || !float.IsNaN(_cliAimYaw))
                {
                    Application.runInBackground = true;
                }
            }
#endif
        }

        public void ResetTraining(bool resetVehicle = true)
        {
            if (!_initialized) Initialize();
            _weaponSim.Reset();
            _projectileSim.Reset();
            _stepEvents.Clear();
            _simAccum = 0f;
            _commandSeq = 0;
            _simTick = 0;
            LastHitBannerRemaining = 0f;
            LastRejectFeedbackRemaining = 0f;
            LastHitKind = CombatHitKind.None;
            LastHitDistanceM = 0f;
            LastHitTargetId = 0;
            LastInputBlockedByUi = false;
            if (visualPool != null) visualPool.ClearAll();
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

        private void Update()
        {
            if (!_initialized) Initialize();

#if !UNITY_EDITOR
            if (_cliAutoFire || _cliMoveFwd || !string.IsNullOrEmpty(_cliCapturePath) || !string.IsNullOrEmpty(_cliReloadSeqDir) || _cliQuitAfterSec > 0f)
            {
                _cliElapsed += Time.unscaledDeltaTime;
                if (_cliMoveFwd && vehicleAdapter != null)
                {
                    vehicleAdapter.SetExternalControl(true, new TrackedAimDriveCommand(++_commandSeq, 0.70f, 0f, false, true, 0f, -1f));
                }
                if (_cliAutoFire && _cliElapsed >= 0.8f && _cliElapsed <= 1.2f)
                {
                    SetExternalFireOverride(true, true, false);
                }
                else if (_cliAutoFire)
                {
                    SetExternalFireOverride(false, false, false);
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

            if (LastHitBannerRemaining > 0f)
            {
                LastHitBannerRemaining = Mathf.Max(0f, LastHitBannerRemaining - Time.unscaledDeltaTime);
            }
            if (LastRejectFeedbackRemaining > 0f)
            {
                LastRejectFeedbackRemaining = Mathf.Max(0f, LastRejectFeedbackRemaining - Time.unscaledDeltaTime);
            }

            bool inputActive = _externalFireOverride || (inputReader == null ? Application.isFocused : inputReader.IsInputActive);
            bool blockedByUi = !_externalFireOverride && IsPointerBlockedByUi();
            LastInputBlockedByUi = blockedByUi;

            if (!inputActive)
            {
                // Hold simulation timers while paused/unfocused; never fire or advance projectiles behind menu.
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
                firePressed = false;
                fireHeld = false;
            }
            else
            {
                firePressed = inputReader != null && inputReader.ConsumeFirePressed();
                fireHeld = inputReader != null && inputReader.IsFireHeld;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            _simAccum += dt;

            _simWatch.Restart();
            int steps = 0;
            while (_simAccum >= FixedStepSeconds && steps < MaxSubStepsPerFrame)
            {
                _simAccum -= FixedStepSeconds;
                StepSingleFixedTick(FixedStepSeconds, steps == 0 && firePressed, fireHeld, gameplayValid: true);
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
            _weaponSim.StepCooldown(dt);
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
                if (_weaponSim.TryFire(in cmd, 1UL, _simTick, trunnion, muzzle, dir, _worldProbe, _projectileSim, out uint projId, out FireRejectReason rejectReason, out _))
                {
                    LastRejectFeedbackRemaining = 0f;
                    // Point-blank valid target inside trunnion->muzzle segment: resolve honestly at contact point.
                    if (_worldProbe != null &&
                        _worldProbe.SweepSegment(trunnion, muzzle, 1UL, out CombatWorldHit pbHit) &&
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

        private void HandleHitEvent(in CombatHitEvent evt)
        {
            if (evt.HitKind == CombatHitKind.Expired || evt.HitKind == CombatHitKind.None) return;

            Vector3 origin = GetMuzzlePosition();
            LastHitKind = evt.HitKind;
            LastHitDistanceM = Vector3.Distance(origin, evt.WorldPoint);
            LastHitTargetId = evt.TargetId;
            LastHitBannerRemaining = evt.HitKind == CombatHitKind.TrainingTarget ? 0.85f : 0.45f;

            if (visualPool != null)
            {
                visualPool.ShowImpactMarker(evt.WorldPoint, evt.HitKind == CombatHitKind.TrainingTarget);
            }

            if (evt.HitKind == CombatHitKind.TrainingTarget)
            {
                _weaponSim.RecordTargetHit();
                if (targets != null)
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        if (targets[i] != null && targets[i].TargetId == evt.TargetId)
                        {
                            targets[i].RegisterHit();
                            break;
                        }
                    }
                }
            }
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
    }
}
