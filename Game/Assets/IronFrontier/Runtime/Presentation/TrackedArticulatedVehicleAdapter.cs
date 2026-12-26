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
#if !UNITY_EDITOR
        private string _cliCapturePath;
        private float _cliQuitAfterSec = -1f;
        private float _cliElapsed;
        private bool _cliShotDone;
#endif

        public TrackedArticulatedVehicleSimulator Simulator => _simulator;
        public TrackedArticulatedLocalAuthority Authority => _authority;
        public TrackedVehicleAimStateSnapshot CurrentState => _simulator != null ? _simulator.CurrentState : default;
        public Transform TurretPivot => turretPivot;
        public Transform BarrelPivot => barrelPivot;
        public Transform MuzzlePoint => muzzlePoint;
        public Transform CameraTarget => cameraTarget != null ? cameraTarget : transform;
        public bool BarrelObstructed { get; private set; }
        public float BarrelObstructionDistanceM { get; private set; }
        public Vector3 ActualBarrelAimWorldPoint { get; private set; }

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
            if (aimCamera != null) aimCamera.ResetView(spawnYawDegrees, 0f);
            SyncPresentation(0f, immediate: true, alpha: 1f);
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

            _authority.ResetVehicle(spawnGroundPosition, spawnYawDegrees, snapToStaticSag: true);
            SyncPresentation(0f, immediate: true, alpha: 1f);
        }

        public TrackedVehicleAimStateSnapshot StepFixedExternal(in TrackedAimDriveCommand cmd, IReadOnlyList<VehicleFootprint> others = null)
        {
            if (_authority == null) InitializeSimulation();
            TrackedVehicleAimStateSnapshot snap = _authority.StepFixed(cmd, _selfId, others);
            SyncPresentation(_authority.FixedDeltaTime, immediate: false, alpha: 1f);
            return snap;
        }

        private void Awake()
        {
            if (_simulator == null) InitializeSimulation();
#if !UNITY_EDITOR
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-ironfrontier-tracked-aim-capture" && i + 1 < args.Length) _cliCapturePath = args[++i];
                else if (args[i] == "-ironfrontier-tracked-aim-quit-after" && i + 1 < args.Length) float.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _cliQuitAfterSec);
            }
            if (!string.IsNullOrEmpty(_cliCapturePath) || _cliQuitAfterSec > 0f)
            {
                Application.runInBackground = true;
            }
#endif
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

            if (_externalControlActive)
            {
                _authority.SubmitCommand(_externalCommand);
            }
            else if (readLocalInput)
            {
                if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
                {
                    ResetToSpawn();
                    return;
                }

                Vector2 move = inputReader != null ? inputReader.Move : Vector2.zero;
                bool spaceBrake = Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
                bool hasAim = aimCamera != null;
                float aimYaw = hasAim ? aimCamera.DesiredAimYawDeg : 0f;
                float aimPitch = hasAim ? aimCamera.DesiredAimPitchDeg : 0f;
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

            if (cameraTarget != null)
            {
                cameraTarget.SetPositionAndRotation(renderPos + Vector3.up * 1.15f, Quaternion.Euler(0f, renderYaw, 0f));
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
            const float maxRange = 220f;
            float bestDist = maxRange;
            bool hit = false;

            int count = Physics.RaycastNonAlloc(origin, dir, _rayHits, maxRange, barrelRayMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                RaycastHit h = _rayHits[i];
                if (h.collider == null || IsSelfCollider(h.collider)) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    hit = true;
                }
            }

            BarrelObstructionDistanceM = bestDist;
            BarrelObstructed = hit && bestDist < 25f;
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
