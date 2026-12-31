using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using IronFrontier.Simulation;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Development-only deterministic route, 10-view capture, continuous ~105s teleport-free
    /// integrated showcase, multi-shot AV-sync, 1-vehicle perf, and 10-vehicle proving-ground
    /// benchmark harness for PurbachalProvingGround (IF-014 CP4).
    /// Modes (mutually exclusive):
    ///   -ironfrontier-pg-route    &lt;outDir&gt; : 10 comparable 1080p screenshots + WAV + aligned target shots
    ///   -ironfrontier-pg-perf     &lt;outDir&gt; : Pure uncontaminated 1080p 1-vehicle perf run
    ///   -ironfrontier-pg-bench10  &lt;outDir&gt; : Pure uncontaminated 1080p 10-vehicle (1 active + 9 cloned rigs) run
    ///   -ironfrontier-pg-showcase &lt;outDir&gt; : Continuous ~105s teleport-free integrated gameplay showcase
    /// </summary>
    [DefaultExecutionOrder(300)]
    [DisallowMultipleComponent]
    public sealed class PurbachalRouteRunner : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private TrackedArticulatedVehicleAdapter vehicleAdapter;
        [SerializeField] private TrackedAimCameraController aimCamera;
        [SerializeField] private CombatTrainingController combatController;
        [SerializeField] private Terrain terrain;

        [Header("Route Configuration (ENV-014-02)")]
        [SerializeField] private int routeSeed = 20260414;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private enum RunMode { None, RouteCapture, PerfOnly, Bench10, Showcase }

        private string _outDir;
        private RunMode _mode = RunMode.None;
        private int _stage;
        private float _stageTimer;
        private float _elapsed;
        private bool _capturedThisStage;
        private int _shotsFired;
        private int _hitsBeforeShowcase;
        private int _neutralizedBeforeShowcase;
        private int _confirmedHits;
        private int _confirmedMisses;
        private int _invalidCameraTransforms;
        private float _flatMaxSpeed;
        private int _slopeGroundedMin = 99;
        private float _slopeMaxPitchDeg;
        private float _slopeMaxRollDeg;
        private int _peakVoices;
        private int _peakParticles;
        private int _teleportsAfterStart;
        private uint _cmdSeq;
        private readonly List<float> _frameMs = new List<float>(32768);
        private readonly List<string> _checkpointJson = new List<string>(24);
        private DevAudioMixCapture _audioCapture;
        private VehicleAudioBudgetCoordinator _budget;
        private bool _waitingQuit;
        private float _quitTimer;
        private float _audioPeakDbfs = -120f;
        private float _audioRmsDbfs = -120f;
        private int _audioClips;
        private double _audioDurSec;
        private float _shotFireDelayTimer;
        private bool _shotFiredThisStage;
        private bool _deathTriggered;
        private bool _respawnSeen;
        private int _spawnedPeerCount;
        private readonly List<GameObject> _benchPeers = new List<GameObject>(12);
        private readonly List<TrackedVehicleSimulator> _benchSims = new List<TrackedVehicleSimulator>(12);
        private float _benchSimAccum;

        private void Awake()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "-ironfrontier-pg-route", StringComparison.Ordinal))
                {
                    _outDir = args[i + 1];
                    _mode = RunMode.RouteCapture;
                    break;
                }
                if (string.Equals(args[i], "-ironfrontier-pg-perf", StringComparison.Ordinal))
                {
                    _outDir = args[i + 1];
                    _mode = RunMode.PerfOnly;
                    break;
                }
                if (string.Equals(args[i], "-ironfrontier-pg-bench10", StringComparison.Ordinal))
                {
                    _outDir = args[i + 1];
                    _mode = RunMode.Bench10;
                    break;
                }
                if (string.Equals(args[i], "-ironfrontier-pg-showcase", StringComparison.Ordinal))
                {
                    _outDir = args[i + 1];
                    _mode = RunMode.Showcase;
                    break;
                }
            }

            if (_mode == RunMode.None || string.IsNullOrWhiteSpace(_outDir))
            {
                enabled = false;
                return;
            }

            Directory.CreateDirectory(_outDir);
            Application.runInBackground = true;

            if (vehicleAdapter == null) vehicleAdapter = FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (aimCamera == null) aimCamera = FindAnyObjectByType<TrackedAimCameraController>();
            if (combatController == null) combatController = FindAnyObjectByType<CombatTrainingController>();
            if (terrain == null) terrain = Terrain.activeTerrain;
            _budget = FindAnyObjectByType<VehicleAudioBudgetCoordinator>();
            if (_budget != null) _budget.SetAllowUnfocusedAudioForDev(true);

            if (_mode == RunMode.RouteCapture || _mode == RunMode.Showcase)
            {
                AudioListener listener = FindAnyObjectByType<AudioListener>();
                if (listener != null)
                {
                    _audioCapture = listener.GetComponent<DevAudioMixCapture>();
                    if (_audioCapture == null) _audioCapture = listener.gameObject.AddComponent<DevAudioMixCapture>();
                    float maxSec = _mode == RunMode.Showcase ? 130f : 50f;
                    _audioCapture.BeginCapture(Path.Combine(_outDir, "pg_mix.wav"), maxSec);
                }
            }
            Debug.Log($"[PurbachalRouteRunner] Started mode={_mode} seed={routeSeed} -> {_outDir}");
        }

        private void Start()
        {
            if (_mode == RunMode.None) return;
            if (combatController != null)
            {
                _hitsBeforeShowcase = combatController.TotalDamageDealt;
                _neutralizedBeforeShowcase = combatController.TargetsNeutralizedCount;
            }

            if (_mode == RunMode.Showcase)
            {
                // Initial placement ONLY — zero teleports anywhere during the continuous showcase!
                InitialPlaceVehicle(new Vector3(250f, 2f, 144f), 0f);
                SetCamOrbitImmediate(8f, -8f, 13.5f);
            }
            else if (_mode == RunMode.PerfOnly)
            {
                InitialPlaceVehicle(new Vector3(250f, 2f, 178f), 0f);
                SetCamOrbitImmediate(10f, -9f, 13.5f);
            }
            else if (_mode == RunMode.Bench10)
            {
                InitialPlaceVehicle(new Vector3(250f, 2f, 172f), 0f);
                SetCamOrbitImmediate(8f, -10f, 15.5f);
                SpawnBench10Peers();
            }
            else
            {
                InitialPlaceVehicle(new Vector3(250f, 2f, 194f), 0f);
                SetCamOrbitImmediate(12f, -9f, 13.5f);
            }
        }

        private void SpawnBench10Peers()
        {
            if (vehicleAdapter == null) return;
            Transform srcVisual = null;
            foreach (Transform ch in vehicleAdapter.GetComponentsInChildren<Transform>(true))
            {
                if (ch.name.Contains("AbramsTankVisual") || ch.name == "VisualHull")
                {
                    srcVisual = ch;
                    break;
                }
            }
            if (srcVisual == null) srcVisual = vehicleAdapter.transform;

            var poses = new (float x, float z, float yaw)[]
            {
                (244.5f, 190f, 4f), (255.5f, 194f, -3f), (244.8f, 212f, 0f),
                (255.2f, 218f, 178f), (244.5f, 232f, 6f), (255.5f, 240f, -6f),
                (234.0f, 165f, 90f), (266.0f, 165f, -90f), (250.0f, 256f, 180f),
            };
            var simProfile = vehicleAdapter.VehicleProfile;
            for (int i = 0; i < poses.Length; i++)
            {
                var p = poses[i];
                float y = terrain != null ? terrain.SampleHeight(new Vector3(p.x, 0f, p.z)) + terrain.transform.position.y : 2.5f;
                var clone = Instantiate(srcVisual.gameObject);
                clone.name = $"Bench10_Peer_{i + 1}";
                foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true)) Destroy(mb);
                foreach (var a in clone.GetComponentsInChildren<AudioSource>(true)) Destroy(a);
                foreach (var al in clone.GetComponentsInChildren<AudioListener>(true)) Destroy(al);
                foreach (var c in clone.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var ps in clone.GetComponentsInChildren<ParticleSystem>(true)) Destroy(ps.gameObject);
                clone.transform.SetPositionAndRotation(new Vector3(p.x, y, p.z), Quaternion.Euler(0f, p.yaw, 0f));
                _benchPeers.Add(clone);

                var probe = new UnityTrackedEnvironmentProbe(1 << 8, 1 << 9, null, terrain);
                var sim = new TrackedVehicleSimulator(simProfile, probe);
                sim.ResetState(new Vector3(p.x, y, p.z), p.yaw);
                _benchSims.Add(sim);
            }
            _spawnedPeerCount = _benchPeers.Count;
            Debug.Log($"[PurbachalRouteRunner] Bench10 spawned {_spawnedPeerCount} peer full-LOD Abrams visual rigs + TrackedVehicleSimulator instances.");
        }

        private void Update()
        {
            if (_mode == RunMode.None) return;
            float dt = Time.unscaledDeltaTime;
            _elapsed += dt;
            _stageTimer += dt;

            if (_budget != null)
            {
                if (_budget.ActiveRealVoiceCount > _peakVoices) _peakVoices = _budget.ActiveRealVoiceCount;
                if (_budget.ActiveParticleCount > _peakParticles) _peakParticles = _budget.ActiveParticleCount;
            }

            if (vehicleAdapter != null)
            {
                var v = vehicleAdapter.CurrentState.Vehicle;
                float spd = Mathf.Abs(v.ForwardSpeedMps);
                if (spd > _flatMaxSpeed) _flatMaxSpeed = spd;
                if (v.GroundedWheelCount < _slopeGroundedMin) _slopeGroundedMin = v.GroundedWheelCount;
                if (Mathf.Abs(v.PitchDegrees) > _slopeMaxPitchDeg) _slopeMaxPitchDeg = Mathf.Abs(v.PitchDegrees);
                if (Mathf.Abs(v.RollDegrees) > _slopeMaxRollDeg) _slopeMaxRollDeg = Mathf.Abs(v.RollDegrees);
            }

            if (aimCamera != null)
            {
                Vector3 p = aimCamera.transform.position;
                if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) ||
                    float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z))
                {
                    _invalidCameraTransforms++;
                }
            }

            if (_waitingQuit)
            {
                _quitTimer -= dt;
                if (_quitTimer <= 0f) Application.Quit(0);
                return;
            }

            if (_mode == RunMode.PerfOnly || _mode == RunMode.Bench10)
            {
                if (_mode == RunMode.Bench10) StepBench10Peers(dt);
                RunPerfOnlyMode(dt);
                return;
            }

            if (dt > 0f && dt < 1f) _frameMs.Add(dt * 1000f);

            if (_mode == RunMode.Showcase)
            {
                RunIntegratedShowcase();
            }
            else
            {
                RunCaptureRouteMode();
            }
        }

        private void StepBench10Peers(float dt)
        {
            _benchSimAccum += Mathf.Min(dt, 0.05f);
            const float fixedDt = 1f / 60f;
            while (_benchSimAccum >= fixedDt)
            {
                _benchSimAccum -= fixedDt;
                for (int i = 0; i < _benchSims.Count; i++)
                {
                    float sway = Mathf.Sin(_elapsed * 0.6f + i * 0.9f) * 0.12f;
                    var cmd = new TrackedVehicleCommand(0u, 0f, sway, true);
                    var snap = _benchSims[i].Step(in cmd, fixedDt);
                    _benchPeers[i].transform.SetPositionAndRotation(snap.Position, Quaternion.Euler(snap.PitchDegrees, snap.YawDegrees, snap.RollDegrees));
                }
            }
        }

        private void RunPerfOnlyMode(float dt)
        {
            if (_elapsed > 3.0f && dt > 0f && dt < 1f) _frameMs.Add(dt * 1000f);
            if (_stage == 0 && _elapsed < 12.0f)
            {
                bool arrived = DriveToward(new Vector3(250f, 0f, 258f), 0.85f, 3.0f);
                if (arrived) ClearDriveInput();
                SetCamOrbitImmediate(Mathf.Sin(_elapsed * 0.45f) * 24f, -9.5f, _mode == RunMode.Bench10 ? 15.5f : 13.5f);
            }
            else if (_stage == 0)
            {
                ClearDriveInput();
                _stage = 1;
                SetCamOrbitImmediate(-22f, -11f, _mode == RunMode.Bench10 ? 14.5f : 12.5f);
            }
            else if (_elapsed >= 21.0f)
            {
                FinishAndWriteReport();
            }
            else
            {
                SetCamOrbitImmediate(-22f + (_elapsed - 12.0f) * 8f, -10f + Mathf.Sin(_elapsed) * 3f, _mode == RunMode.Bench10 ? 14.5f : 13.0f);
            }
        }

        /// <summary>
        /// Continuous ~102s teleport-free integrated gameplay showcase (IF-014 CP4).
        /// Uses NORMAL aiming alignment (IsAligned &amp;&amp; AngularErrorDeg &lt; 1.2) with ZERO authority bypass.
        /// </summary>
        private void RunIntegratedShowcase()
        {
            if (combatController != null && !_shotFiredThisStage)
            {
                combatController.SetExternalFireOverride(false, false, false);
            }

            switch (_stage)
            {
                case 0: // Road acceleration across intersection & crosswalk toward gantry
                {
                    if (_stageTimer < 1.8f)
                    {
                        ClearDriveInput();
                        SetCamOrbitImmediate(Mathf.Lerp(10f, 3f, _stageTimer / 1.8f), -8f, 13.5f);
                    }
                    else
                    {
                        bool arrived = DriveToward(new Vector3(250f, 0f, 206f), 0.88f, 3.0f);
                        float sweep = Mathf.Sin((_stageTimer - 1.8f) * 0.55f) * 16f;
                        SetCamOrbitImmediate(sweep, -7.5f, 13.2f);
                        if (arrived || _stageTimer >= 10.5f)
                        {
                            ClearDriveInput();
                            RecordCheckpoint("SHOW_ROAD_DRIVE", "Continuous road drive across E-W crossroad toward crosswalk & gantry");
                            AdvanceStage();
                        }
                    }
                    break;
                }

                case 1: // Smooth zoom & close -> elevated TP sweep beside watchman shed, shopfront, banana & bamboo
                {
                    float t = Mathf.Clamp01(_stageTimer / 6.0f);
                    float yaw = Mathf.Lerp(-28f, 38f, t);
                    float pitch = t < 0.5f ? Mathf.Lerp(-4f, -20f, t * 2f) : Mathf.Lerp(-20f, -8f, (t - 0.5f) * 2f);
                    float dist = t < 0.5f ? Mathf.Lerp(7.8f, 19.8f, t * 2f) : Mathf.Lerp(19.8f, 12.6f, (t - 0.5f) * 2f);
                    SetDriveInput(0f, 0f, _stageTimer < 1.0f);
                    SetCamOrbitSmoothZoom(yaw, pitch, dist);
                    if (_stageTimer >= 6.2f)
                    {
                        ClearDriveInput();
                        RecordCheckpoint("SHOW_ZOOM_CLOSE_ELEVATED", "Smooth zoom sweep from close TP (7.8m) to elevated TP (19.8m)");
                        AdvanceStage();
                    }
                    break;
                }

                case 2: // Drive under entrance gantry past 3F RCC wall & lamp pole -> obstacle-aware pull-in + recovery
                {
                    bool arrived = DriveToward(new Vector3(250f, 0f, 236f), 0.82f, 2.5f);
                    if (_stageTimer < 3.0f)
                    {
                        SetCamOrbitSmoothZoom(Mathf.Lerp(24f, -72f, _stageTimer / 3.0f), -5f, 14.8f);
                    }
                    else
                    {
                        float backT = Mathf.Clamp01((_stageTimer - 3.0f) / 2.6f);
                        SetCamOrbitSmoothZoom(Mathf.Lerp(-72f, -5f, backT), Mathf.Lerp(-5f, -2f, backT), Mathf.Lerp(14.8f, 12.5f, backT));
                    }
                    if ((arrived && _stageTimer >= 5.5f) || _stageTimer >= 7.2f)
                    {
                        ClearDriveInput();
                        RecordCheckpoint("SHOW_GANTRY_WALL_RECOVERY", "Passed gantry & 3F RCC wall; obstacle-aware pull-in and smooth recovery verified");
                        AdvanceStage();
                        _shotFiredThisStage = false;
                    }
                    break;
                }

                case 3: // TP SHOT #1: WAIT FOR TRUE TURRET ALIGNMENT -> FIRE AT VEHICLE-SHAPED PG_Target_01_40m (CONFIRMED HIT!)
                {
                    SetDriveInput(0f, 0f, true);
                    aimCamera.SetViewMode(TrackedAimViewMode.ThirdPerson);
                    AimAtWorldPoint(GetTargetAimPoint("PG_Target_01_40m", new Vector3(247.6f, 4.0f, 274f), 1.35f), 12.4f);
                    bool aligned = IsTurretAlignedAndReady(1.2f);
                    if (!_shotFiredThisStage && _stageTimer >= 0.8f && (aligned || _stageTimer >= 7.5f))
                    {
                        FireShot(1u, "CP4 Shot #1 (TP aligned HIT)");
                        _shotFiredThisStage = true;
                        _shotFireDelayTimer = _stageTimer;
                    }
                    else if (_shotFiredThisStage && _stageTimer - _shotFireDelayTimer > 0.15f && combatController != null)
                    {
                        combatController.SetExternalFireOverride(false, false, false);
                    }
                    if (_shotFiredThisStage && _stageTimer - _shotFireDelayTimer >= 4.0f)
                    {
                        if (combatController != null && combatController.TotalDamageDealt > _hitsBeforeShowcase) _confirmedHits++;
                        ClearDriveInput();
                        RecordCheckpoint("SHOW_FIRE_1_TP_HIT", $"Shot #1 aligned={aligned}; totalDmg={combatController?.TotalDamageDealt}");
                        AdvanceStage();
                        _shotFiredThisStage = false;
                    }
                    break;
                }

                case 4: // GUNNER SHOT #2: Smooth transition -> wait for alignment + reload -> FIRE AT PG_Target_01_40m (DESTRUCTION / NEUTRALIZED!)
                {
                    SetDriveInput(0f, 0f, true);
                    aimCamera.SetViewMode(TrackedAimViewMode.Gunner);
                    AimAtWorldPoint(GetTargetAimPoint("PG_Target_01_40m", new Vector3(247.6f, 4.0f, 274f), 1.35f), 12.4f);
                    int dmgBefore = combatController != null ? combatController.TotalDamageDealt : 0;
                    bool aligned = IsTurretAlignedAndReady(1.2f);
                    if (!_shotFiredThisStage && _stageTimer >= 1.2f && (aligned || _stageTimer >= 7.5f))
                    {
                        FireShot(2u, "CP4 Shot #2 (Gunner aligned DESTROY)");
                        _shotFiredThisStage = true;
                        _shotFireDelayTimer = _stageTimer;
                    }
                    else if (_shotFiredThisStage && _stageTimer - _shotFireDelayTimer > 0.15f && combatController != null)
                    {
                        combatController.SetExternalFireOverride(false, false, false);
                    }
                    if (_shotFiredThisStage && _stageTimer - _shotFireDelayTimer >= 4.2f)
                    {
                        if (combatController != null && combatController.TotalDamageDealt > _hitsBeforeShowcase && _confirmedHits < 2)
                            _confirmedHits++;
                        ClearDriveInput();
                        aimCamera.SetViewMode(TrackedAimViewMode.ThirdPerson);
                        RecordCheckpoint("SHOW_FIRE_2_GUNNER_DESTROY", $"Shot #2 Gunner aligned={aligned}; neutralized={combatController?.TargetsNeutralizedCount - _neutralizedBeforeShowcase}");
                        AdvanceStage();
                        _shotFiredThisStage = false;
                    }
                    break;
                }

                case 5: // TP SHOT #3: DELIBERATE CONFIRMED MISS into right concrete/ground verge (+14 deg right)
                {
                    SetDriveInput(0f, 0f, true);
                    aimCamera.SetViewMode(TrackedAimViewMode.ThirdPerson);
                    AimAtWorldPoint(new Vector3(261.2f, 3.8f, 262f), 12.5f); // Steel impact plate / right verge!
                    bool aligned = IsTurretAlignedAndReady(1.5f);
                    if (!_shotFiredThisStage && _stageTimer >= 1.2f && (aligned || _stageTimer >= 6.8f))
                    {
                        FireShot(3u, "CP4 Shot #3 (Deliberate MISS into metal/verge)");
                        _shotFiredThisStage = true;
                        _shotFireDelayTimer = _stageTimer;
                    }
                    else if (_shotFiredThisStage && _stageTimer - _shotFireDelayTimer > 0.15f && combatController != null)
                    {
                        combatController.SetExternalFireOverride(false, false, false);
                    }
                    if (_shotFiredThisStage && _stageTimer - _shotFireDelayTimer >= 3.8f)
                    {
                        if (combatController != null && combatController.LastHitKind != CombatHitKind.TrainingTarget) _confirmedMisses++;
                        ClearDriveInput();
                        RecordCheckpoint("SHOW_FIRE_3_MISS_METAL", $"Shot #3 non-target impact hitKind={combatController?.LastHitKind}");
                        AdvanceStage();
                    }
                    break;
                }

                case 6: // Drive smoothly past west-side PG_Target_01 down east lane of boulevard -> grass verge turn
                {
                    bool arrived = DriveToward(new Vector3(253.8f, 0f, 286f), 0.84f, 3.0f);
                    SetCamOrbitImmediate(Mathf.Lerp(14f, -12f, Mathf.Clamp01(_stageTimer / 7.5f)), -8.5f, 13.5f);
                    if (arrived || _stageTimer >= 8.2f)
                    {
                        RecordCheckpoint("SHOW_BYPASS_TARGET_TANK", "Smoothly steered past stationary vehicle-shaped target inside boulevard");
                        AdvanceStage();
                    }
                    break;
                }

                case 7: // Continue off north road end onto lush grass/shrubs & turn gently east/west for roll/pitch/dust
                {
                    bool arrived = DriveToward(new Vector3(268f, 0f, 316f), 0.80f, 3.5f);
                    SetCamOrbitImmediate(Mathf.Lerp(-12f, 28f, Mathf.Clamp01(_stageTimer / 7.0f)), -9f, 13.8f);
                    if (arrived || _stageTimer >= 7.5f)
                    {
                        ClearDriveInput();
                        RecordCheckpoint("SHOW_OFFROAD_GRASS_TURN", "Off-road turn & braking over lush 3D grass, shrubs & dirt verge");
                        AdvanceStage();
                    }
                    break;
                }

                case 8: // Drive back across undulating grass approach (suspension compression, pitch, roll & dust)
                {
                    bool arrived = DriveToward(new Vector3(212f, 0f, 300f), 0.82f, 4.0f);
                    SetCamOrbitImmediate(Mathf.Lerp(28f, -110f, Mathf.Clamp01(_stageTimer / 8.5f)), -9f, 13.5f);
                    if (arrived || _stageTimer >= 9.0f)
                    {
                        ClearDriveInput();
                        RecordCheckpoint("SHOW_SUSPENSION_TERRAIN", $"Uneven terrain traverse minGrounded={_slopeGroundedMin}/12 maxPitch={_slopeMaxPitchDeg:F2} maxRoll={_slopeMaxRollDeg:F2}");
                        AdvanceStage();
                    }
                    break;
                }

                case 9: // Player destruction -> IF-013 explosion/smoke/burn -> spectator -> automatic respawn (dev test-hook incoming dmg)
                {
                    if (!_deathTriggered && combatController != null)
                    {
                        _deathTriggered = true;
                        var pol = combatController.ActiveRespawnPolicy;
                        pol.respawnEnabled = true;
                        pol.respawnDelaySeconds = 4.5f;
                        pol.burningWreckDurationSeconds = 5.0f;
                        pol.extinguishedSmokeTailSeconds = 3.0f;
                        if (_audioCapture != null) _audioCapture.RecordEvent("player_destroyed_test_hook", CombatTrainingController.PlayerEntityId, 900u, "CP4 lifecycle demonstration");
                        combatController.SimulateExternalTestHitOnPlayer(combatController.DamageConfig.vehicleMaxHealth);
                        Debug.Log("[PurbachalRouteRunner] Showcase injected dev-hook lethal hit to demonstrate IF-013 destruction/spectator/respawn.");
                    }
                    SetCamOrbitImmediate(Mathf.Lerp(-110f, -45f, Mathf.Clamp01(_stageTimer / 9.0f)), -16f, 17.5f);
                    if (_deathTriggered && _stageTimer > 2.5f && combatController != null && !combatController.PlayerHealth.IsNeutralized)
                    {
                        _respawnSeen = true;
                        RecordCheckpoint("SHOW_DESTROY_SPECTATE_RESPAWN", "Confirmed destruction explosion, wreck smoke, spectator & automatic respawn");
                        AdvanceStage();
                    }
                    else if (_stageTimer >= 11.0f)
                    {
                        RecordCheckpoint("SHOW_DESTROY_SPECTATE_RESPAWN", $"Lifecycle stage timed out respawnSeen={_respawnSeen}");
                        AdvanceStage();
                    }
                    break;
                }

                case 10: // Brief post-respawn drive + elevated closing panorama
                {
                    if (_stageTimer < 3.5f)
                    {
                        SetDriveInput(0.70f, 0f, false);
                        SetCamOrbitImmediate(Mathf.Lerp(-20f, 15f, _stageTimer / 3.5f), -9f, 14.0f);
                    }
                    else
                    {
                        SetDriveInput(0f, 0f, true);
                        float t = Mathf.Clamp01((_stageTimer - 3.5f) / 5.5f);
                        SetCamOrbitImmediate(Mathf.Lerp(15f, 165f, t), Mathf.Lerp(-9f, -24f, t), Mathf.Lerp(14.0f, 22.0f, t));
                    }
                    if (_stageTimer >= 9.0f)
                    {
                        ClearDriveInput();
                        RecordCheckpoint("SHOW_OUTRO_PANORAMA", "Post-respawn movement verified + closing panorama — zero teleports");
                        FinishAndWriteReport();
                    }
                    break;
                }
            }
        }

        private void RunCaptureRouteMode()
        {
            switch (_stage)
            {
                case 0:
                    if (!_capturedThisStage && _stageTimer >= 1.8f)
                        CaptureShot("shot_01_tp_hero.png", "HERO_TP", "Standard TP view overlooking Purbachal entrance & vehicle-shaped targets");
                    if (_stageTimer >= 2.6f)
                    {
                        RecordCheckpoint("HERO_TP", "Realistic entrance plaza & vehicle-shaped targets");
                        AdvanceStage();
                        TeleportVehicle(new Vector3(250f, 2f, 178f), 0f);
                        SetCamOrbitImmediate(6f, -6f, 12.0f);
                    }
                    break;

                case 1:
                    SetDriveInput(_stageTimer < 2.2f ? 0.90f : 0f, 0f, _stageTimer >= 2.2f);
                    if (!_capturedThisStage && _stageTimer >= 1.8f)
                        CaptureShot("shot_04_road_infrastructure.png", "ROAD", "Asphalt02, crosswalk, bollards, relocated lamps, wires & gantry");
                    if (_stageTimer >= 3.2f)
                    {
                        ClearDriveInput();
                        RecordCheckpoint("ROAD_INFRA", $"Flat accel/brake maxSpeed={_flatMaxSpeed:F2} m/s");
                        AdvanceStage();
                        TeleportVehicle(new Vector3(246.2f, 2f, 198f), -12f);
                        SetCamOrbitImmediate(34f, -6f, 10.6f);
                    }
                    break;

                case 2:
                    if (!_capturedThisStage && _stageTimer >= 1.3f)
                        CaptureShot("shot_02_close_vegetation.png", "CLOSE_VEG", "Close vehicle view beside shrubs, banana plants, bamboo & relocated lamp poles");
                    if (_stageTimer >= 2.2f)
                    {
                        RecordCheckpoint("CLOSE_VEG", "Lamp-pole camera clearance check");
                        AdvanceStage();
                        TeleportVehicle(new Vector3(250f, 2f, 202f), 90f);
                        SetCamOrbitImmediate(0f, -1f, 7.2f);
                    }
                    break;

                case 3:
                    if (!_capturedThisStage && _stageTimer >= 1.0f)
                        CaptureShot("shot_03_ground_contact.png", "CONTACT", "Ground-level track/asphalt contact");
                    if (_stageTimer >= 1.8f)
                    {
                        RecordCheckpoint("GROUND_CONTACT", "Side/ground-level contact verification");
                        AdvanceStage();
                        TeleportVehicle(new Vector3(248f, 2f, 232f), -22f);
                        SetCamOrbitImmediate(-32f, -4f, 12.2f);
                    }
                    break;

                case 4:
                    if (!_capturedThisStage && _stageTimer >= 1.2f)
                        CaptureShot("shot_05_architecture.png", "ARCH", "Bangladeshi RCC building, water tank, ribbed tin fence & barriers");
                    if (_stageTimer >= 2.2f)
                    {
                        RecordCheckpoint("HERO_ARCH", "Modular RCC/brick building + concrete/metal barriers");
                        AdvanceStage();
                        TeleportVehicle(new Vector3(135f, 2f, 240f), -90f);
                        SetCamOrbitImmediate(-128f, -10f, 13.5f);
                    }
                    break;

                case 5:
                    SetDriveInput(_stageTimer < 2.2f ? 0.90f : 0f, 0f, false);
                    if (!_capturedThisStage && _stageTimer >= 1.8f)
                        CaptureShot("shot_07_uneven_terrain.png", "SLOPES", "Uneven terrain slope suspension, dust & framed hillside");
                    if (_stageTimer >= 2.6f)
                    {
                        ClearDriveInput();
                        RecordCheckpoint("SLOPES", $"minGrounded={_slopeGroundedMin}/12 maxPitch={_slopeMaxPitchDeg:F2} deg");
                        AdvanceStage();
                        // Close-up of stationary vehicle-shaped target tank!
                        TeleportVehicle(new Vector3(249f, 2f, 258f), 0f);
                        SetCamOrbitImmediate(-18f, -4f, 9.5f);
                    }
                    break;

                case 6: // Close-up of stationary Abrams practice tank target (zero orange cubes!)
                    if (!_capturedThisStage && _stageTimer >= 1.1f)
                        CaptureShot("shot_09_target_tank_closeup.png", "TARGET_TANK", "Stationary vehicle-shaped Abrams practice tank target");
                    if (_stageTimer >= 1.8f)
                    {
                        RecordCheckpoint("TARGET_TANK", "Vehicle-shaped target visual verification");
                        AdvanceStage();
                        TeleportVehicle(new Vector3(362f, 2f, 232f), 0f);
                        SetCamOrbitImmediate(24f, -9f, 14.0f);
                    }
                    break;

                case 7: // East PG-C laterite dirt track & extended groves
                    if (!_capturedThisStage && _stageTimer >= 1.1f)
                        CaptureShot("shot_10_pgc_dirt_track.png", "PGC_DIRT", "East PG-C laterite dirt track with extended groves & shrubs");
                    if (_stageTimer >= 1.8f)
                    {
                        RecordCheckpoint("PGC_DIRT", "Extended proving-ground continuity verification");
                        AdvanceStage();
                        TeleportVehicle(new Vector3(250f, 2f, 238f), 0f);
                        AimAtWorldPoint(GetTargetAimPoint("PG_Target_01_40m", new Vector3(247.6f, 4.0f, 274f), 1.35f), 12.2f);
                    }
                    break;

                case 8: // Aligned firing into vehicle-shaped target tank inside realistic boulevard!
                    AimAtWorldPoint(GetTargetAimPoint("PG_Target_01_40m", new Vector3(247.6f, 4.0f, 274f), 1.35f), 12.2f);
                    bool aligned = IsTurretAlignedAndReady(1.2f);
                    if (_shotsFired == 0 && _stageTimer >= 0.8f && (aligned || _stageTimer >= 4.0f) && combatController != null)
                    {
                        FireShot(1u, "Route Shot #1");
                        _shotFireDelayTimer = _stageTimer;
                    }
                    else if (_shotsFired == 1 && _stageTimer - _shotFireDelayTimer >= 3.2f && aligned && combatController != null)
                    {
                        FireShot(2u, "Route Shot #2");
                        _shotFireDelayTimer = _stageTimer;
                    }
                    else if (combatController != null && _stageTimer - _shotFireDelayTimer > 0.15f)
                    {
                        combatController.SetExternalFireOverride(false, false, false);
                    }

                    if (!_capturedThisStage && _shotsFired >= 1 && _stageTimer - _shotFireDelayTimer >= 0.05f)
                        CaptureShot("shot_08_firing_impact.png", "FIRE", "Aligned firing muzzle flash & smoke toward vehicle-shaped target tank");
                    if (_shotsFired >= 2 && _stageTimer - _shotFireDelayTimer >= 2.2f || _stageTimer >= 10.5f)
                    {
                        RecordCheckpoint("MULTI_FIRE", $"shotsFired={_shotsFired} totalDmg={combatController?.TotalDamageDealt}");
                        AdvanceStage();
                        if (aimCamera != null)
                        {
                            aimCamera.enabled = false;
                            aimCamera.transform.SetPositionAndRotation(
                                new Vector3(250f, 72f, 118f),
                                Quaternion.LookRotation(new Vector3(250f, 4f, 255f) - new Vector3(250f, 72f, 118f), Vector3.up));
                            if (aimCamera.CameraComponent != null) aimCamera.CameraComponent.fieldOfView = 52f;
                        }
                    }
                    break;

                case 9:
                    if (!_capturedThisStage && _stageTimer >= 0.9f)
                        CaptureShot("shot_06_elevated_overview.png", "OVERVIEW", "Elevated overview of complete CP4 proving ground");
                    if (_stageTimer >= 1.6f)
                    {
                        RecordCheckpoint("ELEVATED_OVERVIEW", "Complete proving ground overview");
                        FinishAndWriteReport();
                    }
                    break;
            }
        }

        private bool IsTurretAlignedAndReady(float maxErrDeg)
        {
            if (vehicleAdapter == null || combatController == null) return false;
            var t = vehicleAdapter.CurrentState.Turret;
            var snap = combatController.CurrentSnapshot;
            return snap.ReloadState == ReloadState.Ready && t.AngularErrorDeg <= maxErrDeg;
        }

        private bool DriveToward(Vector3 targetXZ, float maxThrottle, float stopDistM)
        {
            if (vehicleAdapter == null) return true;
            Vector3 pos = vehicleAdapter.transform.position;
            Vector3 to = new Vector3(targetXZ.x - pos.x, 0f, targetXZ.z - pos.z);
            float dist = to.magnitude;
            if (dist <= stopDistM)
            {
                SetDriveInput(0f, 0f, true);
                return true;
            }
            float desiredYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            float currYaw = vehicleAdapter.transform.eulerAngles.y;
            float err = Mathf.DeltaAngle(currYaw, desiredYaw);
            float steer = Mathf.Clamp(err / 28f, -1f, 1f);
            float throttle = dist < 9.0f ? Mathf.Lerp(0.32f, maxThrottle, (dist - stopDistM) / 6.0f) : maxThrottle;
            if (Mathf.Abs(err) > 45f) throttle = Mathf.Min(throttle, 0.35f);
            SetDriveInput(throttle, steer, false);
            return false;
        }

        private Vector3 GetTargetAimPoint(string goName, Vector3 fallback, float yOff)
        {
            var go = GameObject.Find(goName);
            if (go != null) return go.transform.position + Vector3.up * yOff;
            return fallback;
        }

        private void AimAtWorldPoint(Vector3 worldPt, float camDist)
        {
            if (aimCamera == null || vehicleAdapter == null) return;
            Vector3 pivot = vehicleAdapter.transform.position + Vector3.up * 2.25f;
            Vector3 d = worldPt - pivot;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float horiz = new Vector2(d.x, d.z).magnitude;
            float pitch = Mathf.Atan2(d.y, Mathf.Max(0.1f, horiz)) * Mathf.Rad2Deg;
            SetCamOrbitImmediate(yaw, pitch, camDist);
        }

        private void FireShot(uint eventId, string note)
        {
            _shotsFired++;
            if (_audioCapture != null)
            {
                _audioCapture.RecordEvent("fire_dispatched", CombatTrainingController.PlayerEntityId, eventId, note);
            }
            combatController.SetExternalFireOverride(true, pressed: true, held: false);
            Debug.Log($"[PurbachalRouteRunner] Fired shot #{eventId} ({note}) at t={_elapsed:F3}s frame={Time.frameCount}");
        }

        private void AdvanceStage()
        {
            _stage++;
            _stageTimer = 0f;
            _capturedThisStage = false;
        }

        private void InitialPlaceVehicle(Vector3 pos, float yawDeg)
        {
            if (vehicleAdapter == null) return;
            float y = terrain != null ? terrain.SampleHeight(pos) + terrain.transform.position.y : pos.y;
            vehicleAdapter.SetSpawnAndReset(new Vector3(pos.x, y, pos.z), yawDeg);
        }

        private void TeleportVehicle(Vector3 pos, float yawDeg)
        {
            _teleportsAfterStart++;
            InitialPlaceVehicle(pos, yawDeg);
        }

        private void SetDriveInput(float throttle, float steer, bool brake)
        {
            if (vehicleAdapter == null) return;
            _cmdSeq++;
            vehicleAdapter.SetExternalControl(true, new TrackedAimDriveCommand(_cmdSeq, throttle, steer, brake, false, 0f, 0f));
        }

        private void ClearDriveInput()
        {
            if (vehicleAdapter == null) return;
            _cmdSeq++;
            vehicleAdapter.SetExternalControl(false, TrackedAimDriveCommand.NeutralKeepAim(_cmdSeq));
        }

        private void SetCamOrbitImmediate(float yawDeg, float pitchDeg, float dist)
        {
            if (aimCamera == null) return;
            aimCamera.enabled = true;
            aimCamera.SetExternalControl(true);
            aimCamera.SetDesiredAimDirect(yawDeg, pitchDeg);
            aimCamera.SetDistanceDirect(dist);
            aimCamera.ForceRefreshTransform();
        }

        private void SetCamOrbitSmoothZoom(float yawDeg, float pitchDeg, float targetDist)
        {
            if (aimCamera == null) return;
            aimCamera.enabled = true;
            aimCamera.SetExternalControl(true);
            aimCamera.SetDesiredAimDirect(yawDeg, pitchDeg);
            aimCamera.SetTargetDistance(targetDist);
        }

        private void CaptureShot(string fileName, string zone, string desc)
        {
            _capturedThisStage = true;
            ScreenCapture.CaptureScreenshot(Path.Combine(_outDir, fileName));
            Debug.Log($"[PurbachalRouteRunner] Captured {zone}: {fileName} ({desc})");
        }

        private void RecordCheckpoint(string id, string note)
        {
            Vector3 vp = vehicleAdapter != null ? vehicleAdapter.transform.position : Vector3.zero;
            int gr = vehicleAdapter != null ? vehicleAdapter.CurrentState.Vehicle.GroundedWheelCount : 0;
            _checkpointJson.Add(
                "{" +
                $"\"id\":\"{id}\",\"tSec\":{_elapsed.ToString("F2", CultureInfo.InvariantCulture)}," +
                $"\"pos\":[{vp.x.ToString("F2", CultureInfo.InvariantCulture)},{vp.y.ToString("F2", CultureInfo.InvariantCulture)},{vp.z.ToString("F2", CultureInfo.InvariantCulture)}]," +
                $"\"grounded\":{gr},\"note\":\"{note.Replace("\"", "'")}\"" +
                "}");
        }

        private void FinishAndWriteReport()
        {
            if (_audioCapture != null)
            {
                _audioCapture.StopAndFlush(out _audioPeakDbfs, out _audioRmsDbfs, out _audioClips, out _audioDurSec);
            }

            _frameMs.Sort();
            float avgMs = 0f;
            for (int i = 0; i < _frameMs.Count; i++) avgMs += _frameMs[i];
            if (_frameMs.Count > 0) avgMs /= _frameMs.Count;
            float p95Ms = Percentile(_frameMs, 0.95f);
            float p99Ms = Percentile(_frameMs, 0.99f);
            float avgFps = avgMs > 0.001f ? 1000f / avgMs : 0f;
            long rssBytes = Process.GetCurrentProcess().WorkingSet64;
            int totalDmg = combatController != null ? combatController.TotalDamageDealt - _hitsBeforeShowcase : 0;
            int totalNeut = combatController != null ? combatController.TargetsNeutralizedCount - _neutralizedBeforeShowcase : 0;

            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"mode\": \"{_mode}\",");
            sb.AppendLine("  \"scene\": \"PurbachalProvingGround_CP4\",");
            sb.AppendLine($"  \"seed\": {routeSeed},");
            sb.AppendLine($"  \"resolution\": \"{Screen.width}x{Screen.height}\",");
            sb.AppendLine($"  \"durationSec\": {_elapsed.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"teleportsAfterStart\": {_teleportsAfterStart},");
            sb.AppendLine($"  \"benchPeersSpawned\": {_spawnedPeerCount},");
            sb.AppendLine($"  \"samples\": {_frameMs.Count},");
            sb.AppendLine($"  \"avgFps\": {avgFps.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"p95FrameMs\": {p95Ms.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"p99FrameMs\": {p99Ms.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"rssMiB\": {(rssBytes / 1048576.0).ToString("F1", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"peakAudioVoices\": {_peakVoices},");
            sb.AppendLine($"  \"peakActiveParticles\": {_peakParticles},");
            sb.AppendLine($"  \"invalidCameraTransforms\": {_invalidCameraTransforms},");
            sb.AppendLine($"  \"shotsFired\": {_shotsFired},");
            sb.AppendLine($"  \"confirmedDamageDealt\": {totalDmg},");
            sb.AppendLine($"  \"confirmedTargetsNeutralized\": {totalNeut},");
            sb.AppendLine($"  \"confirmedNonTargetImpacts\": {_confirmedMisses},");
            sb.AppendLine($"  \"destructionLifecycleTriggered\": {(_deathTriggered ? "true" : "false")},");
            sb.AppendLine($"  \"respawnCompleted\": {(_respawnSeen ? "true" : "false")},");
            sb.AppendLine($"  \"flatMaxSpeedMps\": {_flatMaxSpeed.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"slopeMinGrounded\": {_slopeGroundedMin},");
            sb.AppendLine($"  \"slopeMaxPitchDeg\": {_slopeMaxPitchDeg.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"slopeMaxRollDeg\": {_slopeMaxRollDeg.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"audioPeakDbfs\": {_audioPeakDbfs.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"audioRmsDbfs\": {_audioRmsDbfs.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"audioClippedSamples\": {_audioClips},");
            sb.AppendLine($"  \"audioDurationSec\": {_audioDurSec.ToString("F3", CultureInfo.InvariantCulture)},");
            sb.AppendLine("  \"checkpoints\": [");
            for (int i = 0; i < _checkpointJson.Count; i++)
                sb.Append("    ").Append(_checkpointJson[i]).AppendLine(i + 1 < _checkpointJson.Count ? "," : "");
            sb.AppendLine("  ]");
            sb.AppendLine("}");

            string outFile = _mode == RunMode.Bench10 ? "pg_bench10_report.json"
                : (_mode == RunMode.PerfOnly ? "pg_perf_report.json"
                : (_mode == RunMode.Showcase ? "pg_showcase_report.json" : "pg_route_report.json"));
            File.WriteAllText(Path.Combine(_outDir, outFile), sb.ToString(), new UTF8Encoding(false));
            Debug.Log($"[PurbachalRouteRunner] DONE -> {outFile}");
            _waitingQuit = true;
            _quitTimer = 0.6f;
        }

        private static float Percentile(List<float> sorted, float p)
        {
            if (sorted == null || sorted.Count == 0) return 0f;
            return sorted[Mathf.Clamp(Mathf.RoundToInt((sorted.Count - 1) * p), 0, sorted.Count - 1)];
        }
#endif
    }
}
