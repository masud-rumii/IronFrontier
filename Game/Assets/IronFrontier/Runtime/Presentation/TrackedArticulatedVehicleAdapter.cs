using System.Collections.Generic;
using IronFrontier.Input;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Offline articulated tracked-vehicle presentation adapter (IF-007).
    /// Composes TrackedArticulatedLocalAuthority over the exact shared TrackedVehicleSimulator +
    /// TurretAimSimulator used in multiplayer. Keeps root, VisualHull, 12 wheels, TurretPivot,
    /// BarrelPivot, and read-only MuzzlePoint strictly driven from coherent interpolated ticks.
    /// Zero projectile spawning or combat logic.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [DisallowMultipleComponent]
    public sealed class TrackedArticulatedVehicleAdapter : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private TrackedAimCameraController aimCamera;
        [SerializeField] private Terrain terrain;
        [SerializeField] private TrackedVehicleVisualRig visualRig;
        [SerializeField] private TrackedVehicleAudioRig audioRig;
        [SerializeField] private TrackedVehicleVfxRig vfxRig;
        [SerializeField] private Transform visualHull;
        [SerializeField] private Transform turretPivot;
        [SerializeField] private Transform barrelPivot;
        [SerializeField] private Transform muzzlePoint;
        [SerializeField] private Transform cameraTarget;
        [SerializeField] private Transform[] wheelVisuals = new Transform[TrackedVehicleProfile.TotalWheelCount];

        [Header("Layers")]
        [SerializeField] private LayerMask groundMask = (1 << 8) | (1 << 9);
        [SerializeField] private LayerMask obstacleMask = 1 << 9;
        [SerializeField] private LayerMask barrelRayMask = (1 << 8) | (1 << 9) | (1 << 10);

        [Header("Profiles & Spawn")]
        [SerializeField] private TrackedVehicleProfile vehicleProfile = new TrackedVehicleProfile();
        [SerializeField] private TurretAimProfile turretProfile = new TurretAimProfile();
        [SerializeField] private Vector3 spawnGroundPosition = new Vector3(0f, 0f, -180f);
        [SerializeField] private float spawnYawDegrees;
        [SerializeField] private bool readLocalInput = true;
        [SerializeField] private bool allowRKeyReset = true;

        private readonly RaycastHit[] _rayHits = new RaycastHit[12];
        private Collider[] _selfColliders;
        private UnityTrackedEnvironmentProbe _probe;
        private TrackedArticulatedVehicleSimulator _simulator;
        private TrackedArticulatedLocalAuthority _authority;
        private Vector3[] _wheelBaseLocalPos;
        private float[] _wheelSpinRadians;
        private uint _commandSequence;
        private bool _externalControlActive;
        private TrackedAimDriveCommand _externalCommand;
        private List<VehicleFootprint> _dynamicOthers;
        private ulong _selfId = 1;
        private AbramsHandlingPreset _activePreset = AbramsHandlingPreset.AgileC;
        private System.Func<Collider, bool> _nonObstructingTargetFilter;
        private bool _combatLockout;
        public bool IsCombatLockedOut => _combatLockout;

        public void SetCombatLockout(bool locked)
        {
            _combatLockout = locked;
            if (locked && _authority != null)
            {
                _authority.ClearDriveKeepAim(_commandSequence);
            }
            if (audioRig != null) audioRig.SetEnginePowered(!locked);
            if (vfxRig != null) vfxRig.SetEngineActive(!locked);
            if (locked && visualRig != null) visualRig.ResetBarrelRecoil();
        }
#if !UNITY_EDITOR
        private string _cliCapturePath;
        private float _cliQuitAfterSec = -1f;
        private float _cliElapsed;
        private bool _cliShotDone;
#endif

        public TrackedArticulatedVehicleSimulator Simulator => _simulator;
        public TrackedArticulatedLocalAuthority Authority => _authority;
        public TrackedVehicleAimStateSnapshot CurrentState => _simulator != null ? _simulator.CurrentState : default;
        public Transform TurretPivot => visualRig != null && visualRig.TurretPivot != null ? visualRig.TurretPivot : turretPivot;
        public Transform BarrelPivot => visualRig != null && visualRig.BarrelPivot != null ? visualRig.BarrelPivot : barrelPivot;
        public Transform MuzzlePoint => visualRig != null && visualRig.MuzzlePoint != null ? visualRig.MuzzlePoint : muzzlePoint;
        public Transform CameraTarget => cameraTarget != null ? cameraTarget : transform;
        public TrackedVehicleVisualRig VisualRig => visualRig;
        public TrackedVehicleAudioRig AudioRig => audioRig;
        public TrackedVehicleVfxRig VfxRig => vfxRig;
        public TrackedVehicleProfile VehicleProfile => vehicleProfile;
        public TurretAimProfile TurretProfile => turretProfile;
        public AbramsHandlingPreset ActiveHandlingPreset => _activePreset;
        public string ActiveHandlingPresetLabel => _activePreset switch
        {
            AbramsHandlingPreset.BaselineA => "A (Baseline)",
            AbramsHandlingPreset.BalancedB => "B (Balanced)",
            AbramsHandlingPreset.AgileC => "C (Agile)",
            _ => _activePreset.ToString()
        };
        public bool BarrelObstructed { get; private set; }
        public float BarrelObstructionDistanceM { get; private set; }
        public Vector3 ActualBarrelAimWorldPoint { get; private set; }

        /// <summary>
        /// Registers an optional zero-alloc predicate identifying valid shootable targets
        /// that should not trigger the close-range environmental obstruction warning (&lt; 25 m).
        /// </summary>
        public void SetNonObstructingTargetFilter(System.Func<Collider, bool> filter)
        {
            _nonObstructingTargetFilter = filter;
            if (_simulator != null)
            {
                UpdateBarrelObstructionRay();
            }
        }

        public void BindVisualRigAndProfiles(
            TrackedVehicleVisualRig rig,
            TrackedVehicleProfile simProfile,
            TurretAimProfile aimProfile)
        {
            visualRig = rig;
            if (simProfile != null) vehicleProfile = simProfile;
            if (aimProfile != null) turretProfile = aimProfile;
            if (rig != null)
            {
                visualHull = rig.VisualHull;
                turretPivot = rig.TurretPivot;
                barrelPivot = rig.BarrelPivot;
                muzzlePoint = rig.MuzzlePoint;
                wheelVisuals = rig.RoadWheels;
            }
        }

        public void Configure(
            PlayerInputReader reader,
            TrackedAimCameraController cam,
            Terrain targetTerrain,
            Transform hullTransform,
            Transform turret,
            Transform barrel,
            Transform muzzle,
            Transform camTarget,
            Transform[] wheels,
            LayerMask ground,
            LayerMask obstacle,
            Vector3 spawnPos,
            float spawnYaw,
            bool enableInput = true)
        {
            inputReader = reader;
            aimCamera = cam;
            terrain = targetTerrain;
            visualHull = hullTransform;
            turretPivot = turret;
            barrelPivot = barrel;
            muzzlePoint = muzzle;
            cameraTarget = camTarget;
            wheelVisuals = wheels;
            groundMask = ground;
            obstacleMask = obstacle;
            spawnGroundPosition = spawnPos;
            spawnYawDegrees = spawnYaw;
            readLocalInput = enableInput;
            InitializeSimulation();
        }

        public void SetExternalControl(bool active, in TrackedAimDriveCommand command)
        {
            _externalControlActive = active;
            _externalCommand = command;
        }

        public void ResetToSpawn()
        {
            if (_authority == null) InitializeSimulation();
            _authority.ResetVehicle(spawnGroundPosition, spawnYawDegrees, snapToStaticSag: true);
            _commandSequence = 0;
            if (_wheelSpinRadians != null)
            {
                for (int i = 0; i < _wheelSpinRadians.Length; i++) _wheelSpinRadians[i] = 0f;
            }
            if (aimCamera != null) aimCamera.ResetView(spawnYawDegrees, aimCamera.UseAimPointConvergence ? -1.0f : 0f);
            if (audioRig != null) audioRig.ResetEventTracking();
            if (vfxRig != null) vfxRig.ClearAll();
            SyncPresentation(0f, immediate: true, alpha: 1f);
        }

        public void SetSpawnAndReset(Vector3 groundPos, float yawDeg)
        {
            spawnGroundPosition = groundPos;
            spawnYawDegrees = yawDeg;
            ResetToSpawn();
        }

        public void InitializeSimulation()
        {
            if (vehicleProfile == null) vehicleProfile = new TrackedVehicleProfile();
            if (vehicleProfile.surfaceTraction == null) vehicleProfile.surfaceTraction = new SurfaceTractionTable();
            if (turretProfile == null) turretProfile = new TurretAimProfile();
            _selfColliders = GetComponentsInChildren<Collider>(true);
            _probe = new UnityTrackedEnvironmentProbe(groundMask, obstacleMask, _selfColliders, terrain);
            _simulator = new TrackedArticulatedVehicleSimulator(vehicleProfile, turretProfile, _probe);
            _authority = new TrackedArticulatedLocalAuthority(_simulator);

            _wheelBaseLocalPos = new Vector3[TrackedVehicleProfile.TotalWheelCount];
            _wheelSpinRadians = new float[TrackedVehicleProfile.TotalWheelCount];
            if (wheelVisuals != null)
            {
                for (int i = 0; i < wheelVisuals.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    if (wheelVisuals[i] != null) _wheelBaseLocalPos[i] = wheelVisuals[i].localPosition;
                }
            }

            if (visualRig != null)
            {
                visualRig.Initialize();
                visualRig.ResetAnimationState();
            }
            if (audioRig == null && visualRig != null) audioRig = visualRig.GetComponent<TrackedVehicleAudioRig>();
            if (vfxRig == null && visualRig != null) vfxRig = visualRig.GetComponent<TrackedVehicleVfxRig>();
            if (audioRig != null) audioRig.Initialize(isLocalVehicle: true);
            if (vfxRig != null) vfxRig.Initialize();
            _authority.ResetVehicle(spawnGroundPosition, spawnYawDegrees, snapToStaticSag: true);
            if (audioRig != null) audioRig.ResetEventTracking();
            if (vfxRig != null) vfxRig.ClearAll();
            SyncPresentation(0f, immediate: true, alpha: 1f);
        }

        public TrackedVehicleAimStateSnapshot StepFixedExternal(in TrackedAimDriveCommand cmd, IReadOnlyList<VehicleFootprint> others = null)
        {
            if (_authority == null) InitializeSimulation();
            TrackedVehicleAimStateSnapshot snap = _authority.StepFixed(cmd, _selfId, others);
            SyncPresentation(_authority.FixedDeltaTime, immediate: false, alpha: 1f);
            return snap;
        }

        public void SetHandlingPreset(AbramsHandlingPreset preset)
        {
            _activePreset = preset;
            TrackedVehicleProfile tuned = TrackedVehicleProfile.CreateAbramsProfile(preset);
            if (vehicleProfile != null)
            {
                vehicleProfile.highSpeedSteerScale = tuned.highSpeedSteerScale;
                vehicleProfile.movingSteerBrakeFactor = tuned.movingSteerBrakeFactor;
                vehicleProfile.movingSteerOuterBoostFactor = tuned.movingSteerOuterBoostFactor;
                vehicleProfile.movingYawScrubFactor = tuned.movingYawScrubFactor;
                vehicleProfile.movingSteerYawDamping = tuned.movingSteerYawDamping;
                vehicleProfile.maxTurnRateDegPerSec = tuned.maxTurnRateDegPerSec;
            }
            if (_simulator != null)
            {
                _simulator.Vehicle.ApplySteeringTuning(tuned);
            }
            Debug.Log($"[IronFrontier] Abrams handling preset -> {ActiveHandlingPresetLabel}");
        }

        private void Awake()
        {
            if (_simulator == null) InitializeSimulation();
            if (Application.isEditor || Debug.isDebugBuild)
            {
                string[] args = System.Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
#if !UNITY_EDITOR
                    if (args[i] == "-ironfrontier-tracked-aim-capture" && i + 1 < args.Length) _cliCapturePath = args[++i];
                    else if (args[i] == "-ironfrontier-tracked-aim-quit-after" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliQuitAfterSec);
                    else
#endif
                    if (args[i] == "-ironfrontier-handling-preset" && i + 1 < args.Length)
                    {
                        string pv = args[++i].Trim().ToUpperInvariant();
                        if (pv == "A" || pv == "BASELINE") SetHandlingPreset(AbramsHandlingPreset.BaselineA);
                        else if (pv == "B" || pv == "BALANCED") SetHandlingPreset(AbramsHandlingPreset.BalancedB);
                        else if (pv == "C" || pv == "AGILE") SetHandlingPreset(AbramsHandlingPreset.AgileC);
                    }
                }
#if !UNITY_EDITOR
                if (!string.IsNullOrEmpty(_cliCapturePath) || _cliQuitAfterSec > 0f)
                {
                    Application.runInBackground = true;
                }
#endif
            }
        }

        private void Update()
        {
            if (_authority == null) return;

#if !UNITY_EDITOR
            if (!string.IsNullOrEmpty(_cliCapturePath) || _cliQuitAfterSec > 0f)
            {
                _cliElapsed += Time.unscaledDeltaTime;
                if (aimCamera != null) aimCamera.SetDesiredAimDirect(35f, 8f);
                SetExternalControl(true, new TrackedAimDriveCommand(++_commandSequence, 0.25f, 0f, false, true, 35f, 8f));
                if (!_cliShotDone && !string.IsNullOrEmpty(_cliCapturePath) && _cliElapsed >= 2.2f)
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

            bool pausedOrUnfocused = readLocalInput && !_externalControlActive && inputReader != null && !inputReader.IsInputActive;
            if (pausedOrUnfocused)
            {
                _authority.ResetAccumulator();
                _authority.ClearDriveKeepAim(_commandSequence);
                UpdateBarrelObstructionRay();
                return;
            }

            if (_combatLockout)
            {
                _authority.ClearDriveKeepAim(_commandSequence);
                _authority.Advance(Time.deltaTime, _selfId, _dynamicOthers);
                SyncPresentation(Time.deltaTime, immediate: false, alpha: _authority.InterpolationAlpha);
                return;
            }

            if (_externalControlActive)
            {
                _authority.SubmitCommand(_externalCommand);
            }
            else if (readLocalInput)
            {
                if ((Application.isEditor || Debug.isDebugBuild) && Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
                {
                    SetHandlingPreset((AbramsHandlingPreset)(((int)_activePreset + 1) % 3));
                }
                if (allowRKeyReset && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
                {
                    ResetToSpawn();
                    return;
                }

                Vector2 move = inputReader != null ? inputReader.Move : Vector2.zero;
                bool spaceBrake = Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
                bool hasAim = aimCamera != null;
                float aimYaw = 0f;
                float aimPitch = 0f;
                if (hasAim)
                {
                    Transform pivotRef = BarrelPivot != null ? BarrelPivot : (TurretPivot != null ? TurretPivot : transform);
                    aimCamera.ResolveTurretAimAngles(pivotRef.position, out aimYaw, out aimPitch);
                }
                _commandSequence++;
                _authority.SubmitCommand(new TrackedAimDriveCommand(_commandSequence, move.y, move.x, spaceBrake, hasAim, aimYaw, aimPitch));
            }
            else
            {
                _authority.SubmitCommand(TrackedAimDriveCommand.NeutralKeepAim(++_commandSequence));
            }

            _authority.Advance(Time.deltaTime, _selfId, _dynamicOthers);
            SyncPresentation(Time.deltaTime, immediate: false, alpha: _authority.InterpolationAlpha);
        }

        public void SyncPresentation(float dt, bool immediate, float alpha = 1f)
        {
            if (_simulator == null) return;

            TrackedVehicleAimStateSnapshot curr = _simulator.CurrentState;
            TrackedVehicleAimStateSnapshot prev = _authority != null ? _authority.PreviousState : curr;
            bool canInterp = !immediate &&
                             prev.IsValid &&
                             !curr.Vehicle.RecoveredThisTick &&
                             alpha < 0.9999f &&
                             (curr.Position - prev.Position).sqrMagnitude <= 4.0f;
            float t = canInterp ? Mathf.Clamp01(alpha) : 1f;

            Vector3 renderPos = Vector3.Lerp(prev.Position, curr.Position, t);
            float renderYaw = Mathf.LerpAngle(prev.YawDegrees, curr.YawDegrees, t);
            float renderPitch = Mathf.LerpAngle(prev.PitchDegrees, curr.PitchDegrees, t);
            float renderRoll = Mathf.LerpAngle(prev.RollDegrees, curr.RollDegrees, t);
            float renderTurretYaw = Mathf.LerpAngle(prev.Turret.TurretYawLocalDeg, curr.Turret.TurretYawLocalDeg, t);
            float renderBarrelPitch = Mathf.Lerp(prev.Turret.BarrelPitchLocalDeg, curr.Turret.BarrelPitchLocalDeg, t);
            float leftSpeed = Mathf.Lerp(prev.Vehicle.LeftTrackSpeedMps, curr.Vehicle.LeftTrackSpeedMps, t);
            float rightSpeed = Mathf.Lerp(prev.Vehicle.RightTrackSpeedMps, curr.Vehicle.RightTrackSpeedMps, t);

            transform.SetPositionAndRotation(renderPos, Quaternion.Euler(0f, renderYaw, 0f));

            if (visualRig != null)
            {
                TrackedWheelTelemetry12 interpWheels = default;
                for (int i = 0; i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    interpWheels.SetCompression(i, Mathf.Lerp(prev.Vehicle.Wheels.GetCompression(i), curr.Vehicle.Wheels.GetCompression(i), t));
                    interpWheels.SetGrounded(i, curr.Vehicle.Wheels.IsGrounded(i));
                }
                var vSnap = new TrackedVehicleStateSnapshot(
                    curr.Vehicle.Tick,
                    curr.Vehicle.LastProcessedSequence,
                    renderPos,
                    renderYaw,
                    renderPitch,
                    renderRoll,
                    curr.Vehicle.WorldVelocity,
                    curr.Vehicle.ForwardSpeedMps,
                    curr.Vehicle.LateralSpeedMps,
                    curr.Vehicle.YawRateDegPerSec,
                    leftSpeed,
                    rightSpeed,
                    curr.Vehicle.EngineLoad,
                    curr.Vehicle.GroundInclinationDegrees,
                    curr.Vehicle.DominantSurface,
                    curr.Vehicle.DriveMode,
                    curr.Vehicle.GroundedWheelCount,
                    curr.Vehicle.IsAirborne,
                    curr.Vehicle.RecoveredThisTick,
                    curr.Vehicle.BlockedThisTick,
                    curr.Vehicle.TotalNormalForceN,
                    curr.Vehicle.MechanicalPowerWatts,
                    in interpWheels,
                    curr.Vehicle.IsValid);
                var tSnap = new TurretAimState(
                    renderTurretYaw,
                    renderBarrelPitch,
                    curr.Turret.DesiredAimYawWorldDeg,
                    curr.Turret.DesiredAimPitchWorldDeg,
                    curr.Turret.AngularErrorDeg,
                    curr.Turret.IsAligned,
                    curr.Turret.AtElevationLimit,
                    curr.Turret.AtSelfClearanceLimit,
                    curr.Turret.IsValid);
                var interpSnap = new TrackedVehicleAimStateSnapshot(in vSnap, in tSnap);
                visualRig.ApplyState(in interpSnap, dt, immediate: immediate || !canInterp);
                if (audioRig != null) audioRig.ApplyState(in interpSnap, dt, isLocal: true, suppressEvents: immediate || !canInterp);
                if (vfxRig != null) vfxRig.ApplyState(in interpSnap, dt, suppressEvents: immediate || !canInterp);
            }
            else
            {
                if (visualHull != null)
                {
                    visualHull.localRotation = Quaternion.Euler(renderPitch, 0f, renderRoll);
                }

                if (turretPivot != null)
                {
                    turretPivot.localRotation = Quaternion.Euler(0f, renderTurretYaw, 0f);
                }

                if (barrelPivot != null)
                {
                    // Unity left-handed rule: positive BarrelPitchLocalDeg raises muzzle UP => negative local X rotation.
                    barrelPivot.localRotation = Quaternion.Euler(-renderBarrelPitch, 0f, 0f);
                }

                if (wheelVisuals != null && _wheelBaseLocalPos != null)
                {
                    float radius = Mathf.Max(0.1f, _simulator.VehicleProfile.wheelRadiusM);
                    float sag = _simulator.VehicleProfile.staticSagTargetM;
                    for (int i = 0; i < wheelVisuals.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                    {
                        Transform w = wheelVisuals[i];
                        if (w == null) continue;
                        float comp = Mathf.Lerp(prev.Vehicle.Wheels.GetCompression(i), curr.Vehicle.Wheels.GetCompression(i), t);
                        Vector3 p = _wheelBaseLocalPos[i];
                        p.y += comp - sag;
                        w.localPosition = p;
                        float trackSpd = i < TrackedVehicleProfile.WheelsPerSideConstant ? leftSpeed : rightSpeed;
                        _wheelSpinRadians[i] += (trackSpd / radius) * dt;
                        w.localRotation = Quaternion.Euler(_wheelSpinRadians[i] * Mathf.Rad2Deg, 0f, 0f);
                    }
                }
            }

            if (cameraTarget != null)
            {
                float camHeight = visualRig != null && visualRig.VisualProfile != null
                    ? visualRig.VisualProfile.cameraTargetHeightM
                    : 1.15f;
                cameraTarget.SetPositionAndRotation(renderPos + Vector3.up * camHeight, Quaternion.Euler(0f, renderYaw, 0f));
            }

            UpdateBarrelObstructionRay();
        }

        private void UpdateBarrelObstructionRay()
        {
            Transform muzzle = muzzlePoint != null ? muzzlePoint : barrelPivot;
            if (muzzle == null)
            {
                BarrelObstructed = false;
                BarrelObstructionDistanceM = 200f;
                ActualBarrelAimWorldPoint = transform.position + transform.forward * 200f;
                return;
            }

            Vector3 origin = muzzle.position;
            Vector3 dir = muzzle.forward;
            const float maxRange = WeaponProfile.DefaultMaxRangeM;
            float bestDist = maxRange;
            bool hit = false;
            Collider bestCollider = null;

            int count = Physics.RaycastNonAlloc(origin, dir, _rayHits, maxRange, barrelRayMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                RaycastHit h = _rayHits[i];
                if (h.collider == null || IsSelfCollider(h.collider)) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    bestCollider = h.collider;
                    hit = true;
                }
            }

            bool isValidTarget = bestCollider != null && _nonObstructingTargetFilter != null && _nonObstructingTargetFilter(bestCollider);
            bool isTerrainGround = bestCollider != null && bestCollider.gameObject.layer == 8;
            BarrelObstructionDistanceM = bestDist;
            // Flat ground road beyond the muzzle must not trigger false BLOCKED during close-range aiming;
            // physical barrel-into-terrain intersection remains enforced by CheckBarrelClearance.
            BarrelObstructed = hit && bestDist < 25f && !isValidTarget && (!isTerrainGround || _nonObstructingTargetFilter == null);
            ActualBarrelAimWorldPoint = origin + dir * bestDist;
        }

        private bool IsSelfCollider(Collider col)
        {
            if (_selfColliders == null) return false;
            for (int i = 0; i < _selfColliders.Length; i++)
            {
                if (_selfColliders[i] == col) return true;
            }
            return false;
        }
    }
}
