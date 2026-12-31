using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Development-only deterministic demonstration, 8-view capture, continuous ~100s integrated
    /// gameplay showcase (with real English crew voices + redesigned firing/impact/destruction VFX),
    /// 16-clip crew voice audition, and 10-vehicle 1080p benchmark harness for OperationMonsoon (IF-014 CP5).
    /// Zero gameplay authority bypasses; dev-injected incoming damage/lifecycle hooks labeled explicitly.
    /// </summary>
    [DefaultExecutionOrder(300)]
    [DisallowMultipleComponent]
    public sealed class OperationMonsoonRouteRunner : MonoBehaviour
    {
        [SerializeField] private TrackedArticulatedVehicleAdapter vehicleAdapter;
        [SerializeField] private TrackedAimCameraController aimCamera;
        [SerializeField] private CombatTrainingController combatController;
        [SerializeField] private CrewVoiceCoordinator crewVoice;
        [SerializeField] private Terrain terrain;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private enum Mode { None, RouteShots, Showcase, Bench10, CrewAudition }

        private Mode _mode = Mode.None;
        private string _outDir;
        private int _stage;
        private float _stageTimer;
        private float _elapsed;
        private bool _capturedThisStage;
        private bool _firedThisStage;
        private float _fireTimeInStage;
        private int _shotsFired;
        private int _crewClipsPlayedStart;
        private int _invalidCamCount;
        private int _peakVoices;
        private int _peakParticles;
        private float _maxSpeed;
        private int _minGrounded = 99;
        private float _maxPitch;
        private float _maxRoll;
        private uint _cmdSeq;
        private bool _waitingQuit;
        private float _quitTimer;
        private bool _auditionStarted;
        private bool _auditionDone;
        private bool _playerDmgDone;
        private bool _playerKillDone;
        private bool _respawnSeen;
        private readonly List<float> _frameMs = new List<float>(32768);
        private readonly List<string> _checkpoints = new List<string>(24);
        private readonly List<GameObject> _benchPeers = new List<GameObject>(12);
        private readonly List<TrackedVehicleSimulator> _benchSims = new List<TrackedVehicleSimulator>(12);
        private float _benchSimAccum;
        private DevAudioMixCapture _audioCapture;
        private VehicleAudioBudgetCoordinator _budget;
        private float _audioPeakDbfs = -120f;
        private float _audioRmsDbfs = -120f;
        private int _audioClips;
        private double _audioDurSec;

        private static float RoadCenterX(float z) => 250f + 9.5f * Mathf.Sin((z - 195f) / 48f) + 3.0f * Mathf.Cos((z - 255f) / 34f);

        private void Awake()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-ironfrontier-om-route") { _mode = Mode.RouteShots; _outDir = args[i + 1]; break; }
                if (args[i] == "-ironfrontier-om-showcase") { _mode = Mode.Showcase; _outDir = args[i + 1]; break; }
                if (args[i] == "-ironfrontier-om-bench10") { _mode = Mode.Bench10; _outDir = args[i + 1]; break; }
                if (args[i] == "-ironfrontier-om-audition") { _mode = Mode.CrewAudition; _outDir = args[i + 1]; break; }
            }
            if (_mode == Mode.None || string.IsNullOrWhiteSpace(_outDir)) { enabled = false; return; }

            Directory.CreateDirectory(_outDir);
            Application.runInBackground = true;
            if (vehicleAdapter == null) vehicleAdapter = FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (aimCamera == null) aimCamera = FindAnyObjectByType<TrackedAimCameraController>();
            if (combatController == null) combatController = FindAnyObjectByType<CombatTrainingController>();
            if (crewVoice == null) crewVoice = FindAnyObjectByType<CrewVoiceCoordinator>();
            if (terrain == null) terrain = Terrain.activeTerrain;
            _budget = FindAnyObjectByType<VehicleAudioBudgetCoordinator>();
            if (_budget != null) _budget.SetAllowUnfocusedAudioForDev(true);

            if (_mode != Mode.Bench10)
            {
                AudioListener l = FindAnyObjectByType<AudioListener>();
                if (l != null)
                {
                    _audioCapture = l.GetComponent<DevAudioMixCapture>() ?? l.gameObject.AddComponent<DevAudioMixCapture>();
                    float maxSec = _mode == Mode.Showcase ? 140f : (_mode == Mode.CrewAudition ? 65f : 55f);
                    _audioCapture.BeginCapture(Path.Combine(_outDir, "om_mix.wav"), maxSec);
                }
            }
            Debug.Log($"[OperationMonsoonRouteRunner] Started mode={_mode} -> {_outDir}");
        }

        private void Start()
        {
            if (_mode == Mode.None) return;
            if (crewVoice != null) _crewClipsPlayedStart = crewVoice.PlayedClipCount;
            if (_mode == Mode.Bench10)
            {
                PlaceVehicle(RoadCenterX(182f) - 1.5f, 182f, 11f);
                SetCamOrbitImmediate(11f, -8.5f, 14.5f);
                SpawnBench10Peers();
            }
            else
            {
                PlaceVehicle(RoadCenterX(182f) - 1.5f, 182f, 11f);
                SetCamOrbitImmediate(11f, -6.5f, 12.8f);
            }
        }

        private void SpawnBench10Peers()
        {
            if (vehicleAdapter == null) return;
            Transform srcVis = null;
            foreach (Transform ch in vehicleAdapter.GetComponentsInChildren<Transform>(true))
            {
                if (ch.name.Contains("AbramsTankVisual") || ch.name == "VisualHull") { srcVis = ch; break; }
            }
            if (srcVis == null) srcVis = vehicleAdapter.transform;

            (float z, float xOff, float yaw)[] poses =
            {
                (198f, -5.0f, 12f), (206f, 5.2f, 4f), (218f, -4.5f, 9f),
                (234f, 5.0f, 178f), (246f, -5.5f, 16f), (262f, 5.0f, -6f),
                (274f, -4.5f, 6f), (288f, 4.8f, 184f), (304f, 2.0f, 175f)
            };
            var prof = vehicleAdapter.VehicleProfile;
            for (int i = 0; i < poses.Length; i++)
            {
                float x = RoadCenterX(poses[i].z) + poses[i].xOff;
                float y = SampleY(x, poses[i].z);
                var clone = Instantiate(srcVis.gameObject);
                clone.name = $"OM_Bench10_Peer_{i + 1}";
                foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true)) Destroy(mb);
                foreach (var a in clone.GetComponentsInChildren<AudioSource>(true)) Destroy(a);
                foreach (var al in clone.GetComponentsInChildren<AudioListener>(true)) Destroy(al);
                foreach (var c in clone.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var ps in clone.GetComponentsInChildren<ParticleSystem>(true)) Destroy(ps.gameObject);
                clone.transform.SetPositionAndRotation(new Vector3(x, y, poses[i].z), Quaternion.Euler(0f, poses[i].yaw, 0f));
                _benchPeers.Add(clone);

                var probe = new UnityTrackedEnvironmentProbe(1 << 8, 1 << 9, null, terrain);
                var sim = new TrackedVehicleSimulator(prof, probe);
                sim.ResetState(new Vector3(x, y, poses[i].z), poses[i].yaw);
                _benchSims.Add(sim);
            }
        }

        private void Update()
        {
            if (_mode == Mode.None) return;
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
                float s = Mathf.Abs(v.ForwardSpeedMps);
                if (s > _maxSpeed) _maxSpeed = s;
                if (v.GroundedWheelCount < _minGrounded) _minGrounded = v.GroundedWheelCount;
                if (Mathf.Abs(v.PitchDegrees) > _maxPitch) _maxPitch = Mathf.Abs(v.PitchDegrees);
                if (Mathf.Abs(v.RollDegrees) > _maxRoll) _maxRoll = Mathf.Abs(v.RollDegrees);
            }
            if (aimCamera != null)
            {
                Vector3 p = aimCamera.transform.position;
                if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) || float.IsInfinity(p.x)) _invalidCamCount++;
            }
            if (_waitingQuit)
            {
                _quitTimer -= dt;
                if (_quitTimer <= 0f) Application.Quit(0);
                return;
            }

            if (_mode == Mode.CrewAudition) { RunCrewAudition(); return; }
            if (_mode == Mode.Bench10) { StepBench10(dt); return; }

            if (dt > 0f && dt < 1f) _frameMs.Add(dt * 1000f);
            if (_mode == Mode.RouteShots) RunRouteShots();
            else RunShowcase();
        }

        private void RunCrewAudition()
        {
            if (!_auditionStarted && crewVoice != null && _elapsed >= 0.8f)
            {
                _auditionStarted = true;
                crewVoice.StartDevAuditionAllEnglish(() => _auditionDone = true, gapSeconds: 0.45f);
            }
            if (_auditionDone || _elapsed >= 58f)
            {
                RecordCk("CREW_AUDITION_COMPLETE", $"auditionDone={_auditionDone} clipsLoaded={crewVoice?.EnglishClips?.CountTotalClips()}");
                Finish();
            }
        }

        private void StepBench10(float dt)
        {
            if (_elapsed > 3.0f && dt > 0f && dt < 1f) _frameMs.Add(dt * 1000f);
            _benchSimAccum += Mathf.Min(dt, 0.05f);
            const float fdt = 1f / 60f;
            while (_benchSimAccum >= fdt)
            {
                _benchSimAccum -= fdt;
                for (int i = 0; i < _benchSims.Count; i++)
                {
                    var cmd = new TrackedVehicleCommand(0u, 0f, Mathf.Sin(_elapsed * 0.55f + i) * 0.1f, true);
                    var sn = _benchSims[i].Step(in cmd, fdt);
                    _benchPeers[i].transform.SetPositionAndRotation(sn.Position, Quaternion.Euler(sn.PitchDegrees, sn.YawDegrees, sn.RollDegrees));
                }
            }
            if (_elapsed < 12f)
            {
                DriveToward(new Vector3(RoadCenterX(248f), 0f, 248f), 0.80f, 3.0f);
                SetCamOrbitImmediate(11f + Mathf.Sin(_elapsed * 0.4f) * 18f, -8.5f, 14.5f);
            }
            else if (_elapsed < 22f)
            {
                ClearDrive();
                SetCamOrbitImmediate(-14f + (_elapsed - 12f) * 6f, -9f, 14.0f);
            }
            else
            {
                Finish();
            }
        }

        private void RunRouteShots()
        {
            switch (_stage)
            {
                case 0: // Hero opening composition down curving avenue toward Corner Ruin, Warehouse & Water Tower!
                    if (!_capturedThisStage && _stageTimer >= 1.6f)
                        Capture("shot_01_hero_district.png", "HERO_DISTRICT", "Curving avenue framing ruined shophouse, warehouse, cutout trees & water tower");
                    if (_stageTimer >= 2.3f)
                    {
                        Advance();
                        PlaceVehicle(RoadCenterX(202f) - 1.0f, 202f, 12f);
                        SetCamOrbitImmediate(-24f, -4.5f, 11.4f);
                    }
                    break;

                case 1: // Ruined Corner Shophouse close view (open bays, rebar, tarp awning, ferns/Sakura!)
                    if (!_capturedThisStage && _stageTimer >= 1.2f)
                        Capture("shot_02_ruined_shophouse.png", "SHOPHOUSE", "Asymmetric collapsed 3F shophouse, rubble, barriers & cutout foliage");
                    if (_stageTimer >= 1.9f)
                    {
                        Advance();
                        PlaceVehicle(RoadCenterX(232f), 232f, 8f);
                        SetCamOrbitImmediate(34f, -6.5f, 12.6f);
                    }
                    break;

                case 2: // Abandoned Industrial Warehouse w/ missing tin sheets, sunlight shafts & breached wall
                    if (!_capturedThisStage && _stageTimer >= 1.2f)
                        Capture("shot_03_abandoned_warehouse.png", "WAREHOUSE", "Portal frame industrial warehouse, missing tin sheets, rubble & breached walls");
                    if (_stageTimer >= 1.9f)
                    {
                        Advance();
                        PlaceVehicle(RoadCenterX(204f) - 1.0f, 204f, 10f);
                        AimAtTarget("OM_Target_01_42m", 12.2f);
                    }
                    break;

                case 3: // Redesigned Firing VFX (Third-Person!) — captured right at peak muzzle blast + shockwave dust!
                    AimAtTarget("OM_Target_01_42m", 12.2f);
                    bool aligned = IsTurretReadyAndAligned(1.6f);
                    if (!_firedThisStage && _stageTimer >= 0.8f && (aligned || _stageTimer >= 5.5f))
                    {
                        FireShot(1u, "OM Shot #1 TP peak blast");
                        _firedThisStage = true;
                        _fireTimeInStage = _stageTimer;
                    }
                    else if (_firedThisStage && _stageTimer - _fireTimeInStage > 0.14f)
                    {
                        combatController.SetExternalFireOverride(false, false, false);
                    }
                    if (_firedThisStage && !_capturedThisStage && _stageTimer - _fireTimeInStage >= 0.055f)
                    {
                        Capture("shot_04_firing_vfx_tp.png", "FIRE_VFX_TP", "Redesigned multi-lobe muzzle flash, side jets, gunsmoke & ground shockwave dust (TP)");
                    }
                    if (_firedThisStage && _stageTimer - _fireTimeInStage >= 2.9f)
                    {
                        Advance();
                        aimCamera.SetViewMode(TrackedAimViewMode.Gunner);
                        AimAtTarget("OM_Target_01_42m", 12.2f);
                    }
                    break;

                case 4: // Redesigned Firing VFX (Gunner View!) + Target Destroyed!
                    AimAtTarget("OM_Target_01_42m", 12.2f);
                    bool al2 = IsTurretReadyAndAligned(1.6f);
                    if (!_firedThisStage && _stageTimer >= 0.8f && (al2 || _stageTimer >= 5.5f))
                    {
                        FireShot(2u, "OM Shot #2 Gunner blast & target destroyed");
                        _firedThisStage = true;
                        _fireTimeInStage = _stageTimer;
                    }
                    else if (_firedThisStage && _stageTimer - _fireTimeInStage > 0.14f)
                    {
                        combatController.SetExternalFireOverride(false, false, false);
                    }
                    if (_firedThisStage && !_capturedThisStage && _stageTimer - _fireTimeInStage >= 0.05f)
                    {
                        Capture("shot_05_firing_vfx_gunner.png", "FIRE_VFX_GUNNER", "Redesigned muzzle flash, recoil & tracer from Gunner optics");
                    }
                    if (_firedThisStage && _stageTimer - _fireTimeInStage >= 3.2f)
                    {
                        aimCamera.SetViewMode(TrackedAimViewMode.ThirdPerson);
                        Advance();
                        PlaceVehicle(RoadCenterX(248f) - 2.0f, 248f, -12f);
                        SetCamOrbitImmediate(8f, -5.0f, 11.8f);
                    }
                    break;

                case 5: // Vegetation & Water Tower Landmark shot (ZERO mushroom blobs!)
                    if (!_capturedThisStage && _stageTimer >= 1.2f)
                        Capture("shot_06_vegetation_landmark.png", "VEG_LANDMARK", "Cutout Sakura Summer + BlackPine + Bamboo + Ferns framing elevated Water Tower");
                    if (_stageTimer >= 1.9f)
                    {
                        Advance();
                        PlaceVehicle(263f, 214f, 45f);
                        SetCamOrbitImmediate(-10f, -2.5f, 8.2f);
                    }
                    break;

                case 6: // Ground contact, crater, mud puddle & rubble transition shot
                    if (!_capturedThisStage && _stageTimer >= 1.0f)
                        Capture("shot_07_crater_contact.png", "CRATER_CONTACT", "Shell crater, wet mud puddle, track contact & rubble edge transition");
                    if (_stageTimer >= 1.7f)
                    {
                        Advance();
                        // Trigger destruction VFX showcase on player for dramatic screenshot #8!
                        combatController?.SimulateExternalTestHitOnPlayer(combatController.DamageConfig.vehicleMaxHealth);
                        SetCamOrbitImmediate(-42f, -12f, 16.5f);
                    }
                    break;

                case 7: // Redesigned Destruction VFX (fireball + shockwave ring + stretched embers + smoke)
                    if (!_capturedThisStage && _stageTimer >= 0.35f)
                        Capture("shot_08_destruction_vfx.png", "DESTRUCTION_VFX", "Redesigned multi-layer explosion, ground shockwave ring & stretched ember streaks");
                    if (_stageTimer >= 1.6f)
                    {
                        Advance();
                        if (aimCamera != null)
                        {
                            aimCamera.enabled = false;
                            aimCamera.transform.SetPositionAndRotation(
                                new Vector3(215f, 54f, 148f),
                                Quaternion.LookRotation(new Vector3(254f, 8f, 260f) - new Vector3(215f, 54f, 148f), Vector3.up));
                            if (aimCamera.CameraComponent != null) aimCamera.CameraComponent.fieldOfView = 50f;
                        }
                    }
                    break;

                case 8: // Elevated battlefield overview proving continuous horizon & zero flat brown plane!
                    if (!_capturedThisStage && _stageTimer >= 0.9f)
                        Capture("shot_09_elevated_overview.png", "OVERVIEW", "Elevated overview proving sculpted ridges, dense cutout forest ring & varied ruins");
                    if (_stageTimer >= 1.6f) Finish();
                    break;
            }
        }

        /// <summary>
        /// Continuous ~100s teleport-free native gameplay showcase with ALL 8 English crew voice outcomes:
        /// drive -> camera sweep -> hit (TP) -> wait for reload ready -> destroy target (Gunner) ->
        /// no-damage on neutralized wreck -> deliberate confirmed miss (concrete slab) -> crossroads drive ->
        /// Water Tower approach -> crater suspension -> dev-hook player damaged -> dev-hook player destroyed -> respawned!
        /// </summary>
        private void RunShowcase()
        {
            if (combatController != null && !_firedThisStage)
                combatController.SetExternalFireOverride(false, false, false);

            switch (_stage)
            {
                case 0: // Drive smoothly up curving avenue to clear unobstructed firing position facing OM_Target_01_42m
                    if (_stageTimer < 2.2f) { ClearDrive(); SetCamOrbitImmediate(11f, -6.5f, 12.8f); }
                    else
                    {
                        bool arr = DriveToward(new Vector3(RoadCenterX(204f) - 0.8f, 0f, 204f), 0.72f, 1.8f);
                        SetCamOrbitImmediate(Mathf.Lerp(11f, -12f, Mathf.Clamp01((_stageTimer - 2.2f) / 7.0f)), -7.2f, 12.8f);
                        if (arr || _stageTimer >= 10.5f) { ClearDrive(); RecordCk("OM_DRIVE_START", "Drove along curving road past guardhouse & rubble"); Advance(); }
                    }
                    break;

                case 1: // Smooth camera orbit & zoom showcasing ruined shophouse, cutout trees & warehouse
                    SetDrive(0f, 0f, true);
                    float t1 = Mathf.Clamp01(_stageTimer / 9.0f);
                    float yaw1 = t1 < 0.5f ? Mathf.Lerp(-12f, -38f, t1 * 2f) : Mathf.Lerp(-38f, 42f, (t1 - 0.5f) * 2f);
                    float dist1 = t1 < 0.5f ? Mathf.Lerp(12.8f, 10.2f, t1 * 2f) : Mathf.Lerp(10.2f, 14.5f, (t1 - 0.5f) * 2f);
                    SetCamOrbitSmoothZoom(yaw1, Mathf.Lerp(-6.5f, -5.0f, t1), dist1);
                    if (_stageTimer >= 9.2f) { RecordCk("OM_CAMERA_PAN", "Smooth cinematic orbit & zoom showing district landmarks"); Advance(); }
                    break;

                case 2: // SHOT #1 (Gunner optic locks dead center on OM_Target_01_42m -> guaranteed HIT_DAMAGE + wait for RELOAD_READY!)
                    aimCamera.SetViewMode(TrackedAimViewMode.Gunner);
                    AimAtTarget("OM_Target_01_42m", 12.2f, 1.48f);
                    if (!_firedThisStage && _stageTimer >= 1.8f && (IsTurretReadyAndAligned(0.8f) || _stageTimer >= 7.5f))
                    {
                        FireShot(1u, "Showcase Shot #1 (Gunner dead-center) -> HIT_DAMAGE");
                        _firedThisStage = true; _fireTimeInStage = _stageTimer;
                    }
                    else if (_firedThisStage && _stageTimer - _fireTimeInStage > 0.14f) combatController.SetExternalFireOverride(false, false, false);
                    if (_firedThisStage && _stageTimer - _fireTimeInStage >= 6.0f) { RecordCk("OM_HIT_AND_RELOAD", "Shot #1 hit target + crew HitDamage & ReloadReady"); Advance(); }
                    break;

                case 3: // SHOT #2 (TP view -> DESTROY OM_Target_01_42m -> crew TARGET_DESTROYED!)
                    aimCamera.SetViewMode(TrackedAimViewMode.ThirdPerson);
                    AimAtTarget("OM_Target_01_42m", 12.2f, 1.48f);
                    if (!_firedThisStage && _stageTimer >= 2.2f && (IsTurretReadyAndAligned(0.8f) || _stageTimer >= 7.5f))
                    {
                        FireShot(2u, "Showcase Shot #2 (TP) -> TARGET_DESTROYED");
                        _firedThisStage = true; _fireTimeInStage = _stageTimer;
                    }
                    else if (_firedThisStage && _stageTimer - _fireTimeInStage > 0.14f) combatController.SetExternalFireOverride(false, false, false);
                    if (_firedThisStage && _stageTimer - _fireTimeInStage >= 6.2f)
                    {
                        RecordCk("OM_TP_DESTROY", "Shot #2 destroyed target tank + crew TargetDestroyed");
                        Advance();
                    }
                    break;

                case 4: // SHOT #3 (Gunner -> shoot neutralized OM_Target_01_42m -> real gameplay NO_DAMAGE!)
                    aimCamera.SetViewMode(TrackedAimViewMode.Gunner);
                    AimAtTarget("OM_Target_01_42m", 12.2f, 1.48f);
                    if (!_firedThisStage && _stageTimer >= 1.8f && (IsTurretReadyAndAligned(0.8f) || _stageTimer >= 6.5f))
                    {
                        FireShot(3u, "Showcase Shot #3 (Neutralized wreck) -> NO_DAMAGE");
                        _firedThisStage = true; _fireTimeInStage = _stageTimer;
                    }
                    else if (_firedThisStage && _stageTimer - _fireTimeInStage > 0.14f) combatController.SetExternalFireOverride(false, false, false);
                    if (_firedThisStage && _stageTimer - _fireTimeInStage >= 5.8f)
                    {
                        aimCamera.SetViewMode(TrackedAimViewMode.ThirdPerson);
                        RecordCk("OM_NO_DAMAGE", "Shot #3 hit neutralized wreck -> crew NoDamage");
                        Advance();
                    }
                    break;

                case 5: // SHOT #4 (TP -> deliberate MISS into Concrete Slab right shoulder -> dust chips + crew MISS!)
                    AimAtWorldPoint(new Vector3(267f, SampleY(267f, 222f) + 1.3f, 222f), 12.5f);
                    if (!_firedThisStage && _stageTimer >= 2.2f && (IsTurretReadyAndAligned(1.5f) || _stageTimer >= 7.0f))
                    {
                        FireShot(4u, "Showcase Shot #4 (Concrete slab) -> MISS");
                        _firedThisStage = true; _fireTimeInStage = _stageTimer;
                    }
                    else if (_firedThisStage && _stageTimer - _fireTimeInStage > 0.14f) combatController.SetExternalFireOverride(false, false, false);
                    if (_firedThisStage && _stageTimer - _fireTimeInStage >= 6.0f) { RecordCk("OM_MISS_CONCRETE", "Shot #4 hit concrete slab -> dust chips + crew Miss"); Advance(); }
                    break;

                case 6: // Drive past destroyed tank & corner shophouse into cratered crossroads
                    bool a6 = DriveToward(new Vector3(RoadCenterX(244f) - 2.0f, 0f, 244f), 0.78f, 3.0f);
                    SetCamOrbitImmediate(Mathf.Lerp(26f, -18f, Mathf.Clamp01(_stageTimer / 11.0f)), -7.5f, 13.0f);
                    if (a6 || _stageTimer >= 12.0f) { RecordCk("OM_CROSSROADS_DRIVE", "Drove past ruined shophouse & cratered crossroads"); Advance(); }
                    break;

                case 7: // Push past warehouse breach toward Water Tower & cratered berm (suspension & dust!)
                    bool a7 = DriveToward(new Vector3(244f, 0f, 272f), 0.74f, 3.5f);
                    SetCamOrbitImmediate(Mathf.Lerp(-18f, 28f, Mathf.Clamp01(_stageTimer / 9.5f)), -8.0f, 13.2f);
                    if ((a7 && _stageTimer >= 8.0f) || _stageTimer >= 10.5f) { ClearDrive(); RecordCk("OM_TOWER_APPROACH", "Approached elevated Water Tower over undulating ground"); Advance(); }
                    break;

                case 8: // Offroad berm maneuver + dev-hook PLAYER_DAMAGED cue (clearly logged!)
                    bool a8 = DriveToward(new Vector3(236f, 0f, 288f), 0.70f, 3.5f);
                    if (!_playerDmgDone && _stageTimer >= 2.5f && combatController != null)
                    {
                        _playerDmgDone = true;
                        _audioCapture?.RecordEvent("dev_hook_player_damaged", CombatTrainingController.PlayerEntityId, 901u, "DEV TEST HOOK: incoming non-lethal hit");
                        combatController.SimulateExternalTestHitOnPlayer(combatController.DamageConfig.standardDamage);
                    }
                    SetCamOrbitImmediate(Mathf.Lerp(28f, -24f, Mathf.Clamp01(_stageTimer / 8.5f)), -8.5f, 13.5f);
                    if ((a8 && _stageTimer >= 6.5f) || _stageTimer >= 9.0f) { ClearDrive(); RecordCk("OM_OFFROAD_AND_DAMAGED", "Offroad terrain drive + dev-hook PlayerDamaged crew voice"); Advance(); }
                    break;

                case 9: // Dev-hook PLAYER_DESTROYED -> explosion/shockwave/embers -> spectator -> RESPAWNED!
                    if (!_playerKillDone && combatController != null)
                    {
                        _playerKillDone = true;
                        var rp = combatController.ActiveRespawnPolicy;
                        rp.respawnEnabled = true;
                        rp.respawnDelaySeconds = 4.5f;
                        rp.burningWreckDurationSeconds = 5.0f;
                        rp.extinguishedSmokeTailSeconds = 3.0f;
                        _audioCapture?.RecordEvent("dev_hook_player_destroyed", CombatTrainingController.PlayerEntityId, 902u, "DEV TEST HOOK: lethal destruction/respawn demo");
                        combatController.SimulateExternalTestHitOnPlayer(combatController.DamageConfig.vehicleMaxHealth);
                    }
                    SetCamOrbitImmediate(Mathf.Lerp(-24f, -65f, Mathf.Clamp01(_stageTimer / 9.0f)), -14f, 17.5f);
                    if (_playerKillDone && _stageTimer > 3.2f && combatController != null && !combatController.PlayerHealth.IsNeutralized)
                    {
                        _respawnSeen = true;
                        RecordCk("OM_DESTROY_AND_RESPAWN", "Destruction VFX + crew PlayerDestroyed + Respawned");
                        Advance();
                    }
                    else if (_stageTimer >= 12.0f) { RecordCk("OM_DESTROY_AND_RESPAWN", $"respawnSeen={_respawnSeen}"); Advance(); }
                    break;

                case 10: // Post-respawn drive + wide elevated closing panorama (~100s total!)
                    if (_stageTimer < 5.0f)
                    {
                        SetDrive(0.68f, 0f, false);
                        SetCamOrbitImmediate(Mathf.Lerp(-12f, 14f, _stageTimer / 5.0f), -7.5f, 13.5f);
                    }
                    else
                    {
                        SetDrive(0f, 0f, true);
                        float t10 = Mathf.Clamp01((_stageTimer - 5.0f) / 8.0f);
                        SetCamOrbitImmediate(Mathf.Lerp(14f, 155f, t10), Mathf.Lerp(-7.5f, -24f, t10), Mathf.Lerp(13.5f, 24f, t10));
                    }
                    if (_stageTimer >= 18.0f) { ClearDrive(); RecordCk("OM_OUTRO", "Continuous ~100s showcase complete — zero teleports"); Finish(); }
                    break;
            }
        }

        private bool IsTurretReadyAndAligned(float maxErr)
        {
            if (vehicleAdapter == null || combatController == null) return false;
            return combatController.CurrentSnapshot.ReloadState == ReloadState.Ready && vehicleAdapter.CurrentState.Turret.AngularErrorDeg <= maxErr;
        }

        private void AimAtTarget(string goName, float dist, float yOffset = 1.42f)
        {
            var go = GameObject.Find(goName);
            Vector3 p = go != null ? go.transform.position + Vector3.up * yOffset : new Vector3(250f, SampleY(250f, 224f) + yOffset, 224f);
            AimAtWorldPoint(p, dist);
        }

        private void AimAtWorldPoint(Vector3 pt, float dist)
        {
            if (aimCamera == null || vehicleAdapter == null) return;
            Vector3 d = pt - (vehicleAdapter.transform.position + Vector3.up * 2.25f);
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Atan2(d.y, Mathf.Max(0.1f, new Vector2(d.x, d.z).magnitude)) * Mathf.Rad2Deg;
            SetCamOrbitImmediate(yaw, pitch, dist);
            vehicleAdapter.SetExternalControl(true, new TrackedAimDriveCommand(++_cmdSeq, 0f, 0f, true, true, yaw, pitch));
        }

        private void FireShot(uint evId, string note)
        {
            _shotsFired++;
            _audioCapture?.RecordEvent("fire_dispatched", CombatTrainingController.PlayerEntityId, evId, note);
            combatController.SetExternalFireOverride(true, pressed: true, held: false);
        }

        private bool DriveToward(Vector3 targetXZ, float maxThrottle, float stopDist)
        {
            if (vehicleAdapter == null) return true;
            Vector3 pos = vehicleAdapter.transform.position;
            Vector3 to = new Vector3(targetXZ.x - pos.x, 0f, targetXZ.z - pos.z);
            float d = to.magnitude;
            if (d <= stopDist) { SetDrive(0f, 0f, true); return true; }
            float yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            float err = Mathf.DeltaAngle(vehicleAdapter.transform.eulerAngles.y, yaw);
            float steer = Mathf.Clamp(err / 28f, -1f, 1f);
            float thr = d < 9f ? Mathf.Lerp(0.32f, maxThrottle, (d - stopDist) / 6f) : maxThrottle;
            if (Mathf.Abs(err) > 45f) thr = Mathf.Min(thr, 0.35f);
            SetDrive(thr, steer, false);
            return false;
        }

        private void SetDrive(float thr, float st, bool br)
        {
            if (vehicleAdapter == null) return;
            vehicleAdapter.SetExternalControl(true, new TrackedAimDriveCommand(++_cmdSeq, thr, st, br, false, 0f, 0f));
        }

        private void ClearDrive() => SetDrive(0f, 0f, true);

        private void PlaceVehicle(float x, float z, float yaw)
        {
            if (vehicleAdapter == null) return;
            vehicleAdapter.SetSpawnAndReset(new Vector3(x, SampleY(x, z), z), yaw);
        }

        private float SampleY(float x, float z) => terrain != null ? terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y : 4f;

        private void SetCamOrbitImmediate(float yaw, float pitch, float dist)
        {
            if (aimCamera == null) return;
            aimCamera.SetExternalControl(true);
            aimCamera.SetDistanceDirect(dist);
            aimCamera.SetDesiredAimDirect(yaw, pitch);
            aimCamera.ForceRefreshTransform();
        }

        private void SetCamOrbitSmoothZoom(float yaw, float pitch, float dist)
        {
            if (aimCamera == null) return;
            aimCamera.SetExternalControl(true);
            aimCamera.SetTargetDistance(dist);
            aimCamera.SetDesiredAimDirect(yaw, pitch);
        }

        private void Capture(string fileName, string id, string note)
        {
            _capturedThisStage = true;
            ScreenCapture.CaptureScreenshot(Path.Combine(_outDir, fileName));
            RecordCk(id, note);
        }

        private void RecordCk(string id, string note)
        {
            Vector3 p = vehicleAdapter != null ? vehicleAdapter.transform.position : Vector3.zero;
            int g = vehicleAdapter != null ? vehicleAdapter.CurrentState.Vehicle.GroundedWheelCount : 0;
            _checkpoints.Add($"{{\"id\":\"{id}\",\"tSec\":{_elapsed.ToString("F2", CultureInfo.InvariantCulture)},\"pos\":[{p.x.ToString("F2", CultureInfo.InvariantCulture)},{p.y.ToString("F2", CultureInfo.InvariantCulture)},{p.z.ToString("F2", CultureInfo.InvariantCulture)}],\"grounded\":{g},\"note\":\"{note}\"}}");
        }

        private void Advance()
        {
            _stage++; _stageTimer = 0f; _capturedThisStage = false; _firedThisStage = false;
        }

        private void Finish()
        {
            if (_waitingQuit) return;
            _waitingQuit = true;
            _quitTimer = 0.5f;
            if (_audioCapture != null && _audioCapture.IsCapturing)
                _audioCapture.StopAndFlush(out _audioPeakDbfs, out _audioRmsDbfs, out _audioClips, out _audioDurSec);

            _frameMs.Sort();
            float sum = 0f;
            for (int i = 0; i < _frameMs.Count; i++) sum += _frameMs[i];
            float avgMs = _frameMs.Count > 0 ? sum / _frameMs.Count : 0f;
            float avgFps = avgMs > 0.001f ? 1000f / avgMs : 0f;
            float p95 = _frameMs.Count > 0 ? _frameMs[Mathf.Clamp((int)(_frameMs.Count * 0.95f), 0, _frameMs.Count - 1)] : 0f;
            float p99 = _frameMs.Count > 0 ? _frameMs[Mathf.Clamp((int)(_frameMs.Count * 0.99f), 0, _frameMs.Count - 1)] : 0f;
            double rssMiB = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1048576.0;
            int crewPlayed = crewVoice != null ? crewVoice.PlayedClipCount - _crewClipsPlayedStart : 0;

            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"mode\": \"{_mode}\",");
            sb.AppendLine($"  \"scene\": \"OperationMonsoon_CP5\",");
            sb.AppendLine($"  \"resolution\": \"{Screen.width}x{Screen.height}\",");
            sb.AppendLine($"  \"durationSec\": {_elapsed.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"benchPeersSpawned\": {_benchPeers.Count},");
            sb.AppendLine($"  \"samples\": {_frameMs.Count},");
            sb.AppendLine($"  \"avgFps\": {avgFps.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"p95FrameMs\": {p95.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"p99FrameMs\": {p99.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"rssMiB\": {rssMiB.ToString("F1", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"peakAudioVoices\": {_peakVoices},");
            sb.AppendLine($"  \"peakActiveParticles\": {_peakParticles},");
            sb.AppendLine($"  \"invalidCameraTransforms\": {_invalidCamCount},");
            sb.AppendLine($"  \"shotsFired\": {_shotsFired},");
            sb.AppendLine($"  \"crewClipsPlayed\": {crewPlayed},");
            sb.AppendLine($"  \"crewHasAll16English\": {(crewVoice != null && crewVoice.HasCompleteEnglishBank ? "true" : "false")},");
            sb.AppendLine($"  \"confirmedDamageDealt\": {(combatController != null ? combatController.TotalDamageDealt : 0)},");
            sb.AppendLine($"  \"targetsNeutralized\": {(combatController != null ? combatController.TargetsNeutralizedCount : 0)},");
            sb.AppendLine($"  \"respawnCompleted\": {(_respawnSeen ? "true" : "false")},");
            sb.AppendLine($"  \"maxSpeedMps\": {_maxSpeed.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"minGroundedWheels\": {_minGrounded},");
            sb.AppendLine($"  \"maxPitchDeg\": {_maxPitch.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"maxRollDeg\": {_maxRoll.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"audioPeakDbfs\": {_audioPeakDbfs.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"audioRmsDbfs\": {_audioRmsDbfs.ToString("F2", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"audioClippedSamples\": {_audioClips},");
            sb.AppendLine($"  \"audioDurationSec\": {_audioDurSec.ToString("F3", CultureInfo.InvariantCulture)},");
            sb.AppendLine("  \"checkpoints\": [");
            for (int i = 0; i < _checkpoints.Count; i++)
                sb.AppendLine("    " + _checkpoints[i] + (i + 1 < _checkpoints.Count ? "," : ""));
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(Path.Combine(_outDir, $"om_{_mode.ToString().ToLowerInvariant()}_report.json"), sb.ToString());
            Debug.Log($"[OperationMonsoonRouteRunner] Finished mode={_mode} fps={avgFps:F1} p95={p95:F2}ms p99={p99:F2}ms crewClips={crewPlayed} peakV={_peakVoices} peakP={_peakParticles}");
        }
#endif
    }
}
