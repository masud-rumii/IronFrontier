using System;
using System.Collections.Generic;
using System.Diagnostics;
using IronFrontier.Input;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Thin local presentation adapter over TrackedLocalVehicleAuthority / TrackedVehicleSimulator (IF-006).
    /// - Keeps authoritative root pose strictly separated from smoothed visual hull & camera target.
    /// - Animates 12 primitive road wheels (vertical suspension offset + angular spin from L/R track speed).
    /// - Reads Space (service brake) and R (opt-in dev reset) strictly inside tracked scenes without
    ///   modifying legacy FoundationTest / EnvironmentTest / NetworkTest input actions.
    /// - Pause/focus-loss zeroes inputs and resets accumulator so resuming never produces a huge step.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [DisallowMultipleComponent]
    public sealed class TrackedVehicleAdapter : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private Terrain terrain;
        [SerializeField] private Transform visualHull;
        [SerializeField] private Transform cameraTarget;
        [SerializeField] private Transform[] wheelVisuals = new Transform[TrackedVehicleProfile.TotalWheelCount];

        [Header("Layers")]
        [SerializeField] private LayerMask groundMask = (1 << 8) | (1 << 9);
        [SerializeField] private LayerMask obstacleMask = 1 << 9;

        [Header("Profile & Spawn")]
        [SerializeField] private TrackedVehicleProfile profile = new TrackedVehicleProfile();
        [SerializeField] private Vector3 spawnGroundPosition = new Vector3(0f, 0f, -180f);
        [SerializeField] private float spawnYawDegrees;
        [SerializeField] private bool readLocalInput = true;
        [SerializeField] private float cameraTargetSmoothTime = 0.0f;

        private UnityTrackedEnvironmentProbe _probe;
        private TrackedVehicleSimulator _simulator;
        private TrackedLocalVehicleAuthority _authority;
        private Vector3[] _wheelBaseLocalPos;
        private float[] _wheelSpinRadians;
        private uint _commandSequence;
        private bool _externalControlActive;
        private TrackedVehicleCommand _externalCommand;
        private Vector3 _cameraVel;
        private Vector3 _smoothedCameraPos;
        private bool _cameraPosInit;
        private List<VehicleFootprint> _dynamicOthers;
        private int _dynamicFootprintSlot = -1;
        private ulong _selfId = 1;

        // Opt-in per-adapter timing/GC telemetry for integrated rendered-vehicle benchmarks (disabled during normal play).
        private readonly Stopwatch _perfWatch = new Stopwatch();
        public bool EnablePerfTelemetry { get; set; }
        public double LastAdvanceSimMs { get; private set; }
        public long LastAdvanceSimGcBytes { get; private set; }
        public int LastAdvanceTicks { get; private set; }
        public int LastAdvanceProbes { get; private set; }
        public int LastAdvanceCollisionQueries { get; private set; }
        public double LastPresentationMs { get; private set; }
        public long LastPresentationGcBytes { get; private set; }
        public ulong SelfId => _selfId;

        public TrackedVehicleProfile Profile => profile;
        public TrackedVehicleSimulator Simulator => _simulator;
        public TrackedLocalVehicleAuthority Authority => _authority;
        public TrackedVehicleStateSnapshot CurrentState => _simulator != null ? _simulator.CurrentState : default;
        public Transform CameraTarget => cameraTarget != null ? cameraTarget : transform;
        public Vector3 SpawnGroundPosition => spawnGroundPosition;
        public float SpawnYawDegrees => spawnYawDegrees;
        public bool ReadLocalInput => readLocalInput;
        public bool ExternalControlActive => _externalControlActive;
        public UnityTrackedEnvironmentProbe Probe => _probe;

        public void Configure(
            PlayerInputReader reader,
            Terrain targetTerrain,
            Transform hullTransform,
            Transform camTarget,
            Transform[] wheels,
            LayerMask ground,
            LayerMask obstacle,
            Vector3 spawnPos,
            float spawnYaw,
            bool enableInput = true,
            ulong vehicleId = 1)
        {
            inputReader = reader;
            terrain = targetTerrain;
            visualHull = hullTransform;
            cameraTarget = camTarget;
            wheelVisuals = wheels;
            groundMask = ground;
            obstacleMask = obstacle;
            spawnGroundPosition = spawnPos;
            spawnYawDegrees = spawnYaw;
            readLocalInput = enableInput;
            _selfId = vehicleId;
            InitializeSimulation();
        }

        public void SetDynamicObstacles(List<VehicleFootprint> others, ulong selfId, int footprintSlot = -1)
        {
            _dynamicOthers = others;
            _selfId = selfId;
            _dynamicFootprintSlot = footprintSlot;
        }

        public void SetExternalControl(bool active, in TrackedVehicleCommand command)
        {
            _externalControlActive = active;
            _externalCommand = command;
        }

        public void SetReadLocalInput(bool enabled)
        {
            readLocalInput = enabled;
        }

        public void DetachCameraTarget()
        {
            cameraTarget = null;
        }

        public void ResetToSpawn()
        {
            ResetAtPose(spawnGroundPosition, spawnYawDegrees);
        }

        public void ResetAtPose(Vector3 groundPos, float yawDegrees)
        {
            if (_authority == null)
            {
                InitializeSimulation();
            }

            _authority.ResetVehicle(groundPos, yawDegrees, snapToStaticSag: true);
            _commandSequence = 0;
            if (_wheelSpinRadians != null)
            {
                for (int i = 0; i < _wheelSpinRadians.Length; i++) _wheelSpinRadians[i] = 0f;
            }

            _cameraPosInit = false;
            _cameraVel = Vector3.zero;
            SyncPresentation(0f, immediate: true);
        }

        public void InitializeSimulation()
        {
            if (profile == null) profile = new TrackedVehicleProfile();
            if (profile.surfaceTraction == null) profile.surfaceTraction = new SurfaceTractionTable();
            Collider[] selfCols = GetComponentsInChildren<Collider>(true);
            _probe = new UnityTrackedEnvironmentProbe(groundMask, obstacleMask, selfCols, terrain);
            _simulator = new TrackedVehicleSimulator(profile, _probe);
            _authority = new TrackedLocalVehicleAuthority(_simulator);

            _wheelBaseLocalPos = new Vector3[TrackedVehicleProfile.TotalWheelCount];
            _wheelSpinRadians = new float[TrackedVehicleProfile.TotalWheelCount];
            if (wheelVisuals != null)
            {
                for (int i = 0; i < wheelVisuals.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    if (wheelVisuals[i] != null)
                    {
                        _wheelBaseLocalPos[i] = wheelVisuals[i].localPosition;
                    }
                }
            }

            _authority.ResetVehicle(spawnGroundPosition, spawnYawDegrees, snapToStaticSag: true);
            SyncPresentation(0f, immediate: true);
        }

        private void Awake()
        {
            if (_simulator == null)
            {
                InitializeSimulation();
            }
        }

        private void Update()
        {
            if (_authority == null)
            {
                return;
            }

            bool pausedOrUnfocused = readLocalInput && !_externalControlActive && inputReader != null && !inputReader.IsInputActive;
            if (pausedOrUnfocused)
            {
                _authority.ResetAccumulator();
                _authority.ClearCommand(_commandSequence);
                return;
            }

            if (_externalControlActive)
            {
                _authority.SubmitCommand(_externalCommand);
            }
            else if (readLocalInput)
            {
                bool resetPressed = Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
                if (resetPressed)
                {
                    ResetToSpawn();
                    return;
                }

                Vector2 move = inputReader != null ? inputReader.Move : Vector2.zero;
                bool spaceBrake = Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
                _commandSequence++;
                _authority.SubmitCommand(new TrackedVehicleCommand(_commandSequence, move.y, move.x, spaceBrake));
            }
            else
            {
                _authority.SubmitCommand(TrackedVehicleCommand.Neutral(++_commandSequence));
            }

            if (EnablePerfTelemetry)
            {
                long g0 = GC.GetAllocatedBytesForCurrentThread();
                _perfWatch.Restart();
                int ticks = _authority.Advance(Time.deltaTime, _selfId, _dynamicOthers);
                _perfWatch.Stop();
                LastAdvanceSimMs = _perfWatch.Elapsed.TotalMilliseconds;
                LastAdvanceSimGcBytes = GC.GetAllocatedBytesForCurrentThread() - g0;
                LastAdvanceTicks = ticks;
                LastAdvanceProbes = ticks > 0 ? _simulator.LastStepGroundProbes * ticks : 0;
                LastAdvanceCollisionQueries = ticks > 0 ? _simulator.LastStepCollisionQueries * ticks : 0;

                if (_dynamicOthers != null && _dynamicFootprintSlot >= 0 && _dynamicFootprintSlot < _dynamicOthers.Count)
                {
                    _dynamicOthers[_dynamicFootprintSlot] = _simulator.GetFootprint(_selfId);
                }

                long gp0 = GC.GetAllocatedBytesForCurrentThread();
                _perfWatch.Restart();
                SyncPresentation(Time.deltaTime, immediate: false, alpha: _authority.InterpolationAlpha);
                _perfWatch.Stop();
                LastPresentationMs = _perfWatch.Elapsed.TotalMilliseconds;
                LastPresentationGcBytes = GC.GetAllocatedBytesForCurrentThread() - gp0;
            }
            else
            {
                _authority.Advance(Time.deltaTime, _selfId, _dynamicOthers);
                if (_dynamicOthers != null && _dynamicFootprintSlot >= 0 && _dynamicFootprintSlot < _dynamicOthers.Count)
                {
                    _dynamicOthers[_dynamicFootprintSlot] = _simulator.GetFootprint(_selfId);
                }

                SyncPresentation(Time.deltaTime, immediate: false, alpha: _authority.InterpolationAlpha);
            }
        }

        /// <summary>
        /// Steps one explicit fixed tick without Time.deltaTime (used by multi-vehicle benchmarks & tests).
        /// </summary>
        public TrackedVehicleStateSnapshot StepFixedExternal(in TrackedVehicleCommand command, IReadOnlyList<VehicleFootprint> others = null)
        {
            if (_authority == null) InitializeSimulation();
            TrackedVehicleStateSnapshot s = _authority.StepFixed(command, _selfId, others);
            SyncPresentation(_authority.FixedDeltaTime, immediate: false, alpha: 1f);
            return s;
        }

        public void SyncPresentation(float dt, bool immediate, float alpha = 1f)
        {
            if (_simulator == null)
            {
                return;
            }

            TrackedVehicleStateSnapshot curr = _simulator.CurrentState;
            TrackedVehicleStateSnapshot prev = _authority != null ? _authority.PreviousState : curr;
            bool canInterpolate = !immediate &&
                                  prev.IsValid &&
                                  !curr.RecoveredThisTick &&
                                  alpha < 0.9999f &&
                                  (curr.Position - prev.Position).sqrMagnitude <= 4.0f;
            float t = canInterpolate ? Mathf.Clamp01(alpha) : 1f;

            Vector3 renderPos = Vector3.Lerp(prev.Position, curr.Position, t);
            float renderYaw = Mathf.LerpAngle(prev.YawDegrees, curr.YawDegrees, t);
            float renderPitch = Mathf.LerpAngle(prev.PitchDegrees, curr.PitchDegrees, t);
            float renderRoll = Mathf.LerpAngle(prev.RollDegrees, curr.RollDegrees, t);
            float renderLeftSpeed = Mathf.Lerp(prev.LeftTrackSpeedMps, curr.LeftTrackSpeedMps, t);
            float renderRightSpeed = Mathf.Lerp(prev.RightTrackSpeedMps, curr.RightTrackSpeedMps, t);

            transform.SetPositionAndRotation(renderPos, Quaternion.Euler(0f, renderYaw, 0f));

            if (visualHull != null)
            {
                visualHull.localRotation = Quaternion.Euler(renderPitch, 0f, renderRoll);
            }

            if (wheelVisuals != null && _wheelBaseLocalPos != null)
            {
                float radius = Mathf.Max(0.1f, _simulator.Profile.wheelRadiusM);
                float sag = _simulator.Profile.staticSagTargetM;
                for (int i = 0; i < wheelVisuals.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    Transform w = wheelVisuals[i];
                    if (w == null) continue;

                    float comp = Mathf.Lerp(prev.Wheels.GetCompression(i), curr.Wheels.GetCompression(i), t);
                    Vector3 p = _wheelBaseLocalPos[i];
                    p.y += comp - sag;
                    w.localPosition = p;

                    float trackSpeed = i < TrackedVehicleProfile.WheelsPerSideConstant
                        ? renderLeftSpeed
                        : renderRightSpeed;
                    _wheelSpinRadians[i] += (trackSpeed / radius) * dt;
                    w.localRotation = Quaternion.Euler(_wheelSpinRadians[i] * Mathf.Rad2Deg, 0f, 0f);
                }
            }

            if (cameraTarget != null)
            {
                Vector3 desiredCam = renderPos + Vector3.up * 1.15f;
                if (immediate || !_cameraPosInit || cameraTargetSmoothTime <= 0.001f)
                {
                    _smoothedCameraPos = desiredCam;
                    _cameraVel = Vector3.zero;
                    _cameraPosInit = true;
                }
                else
                {
                    _smoothedCameraPos = Vector3.SmoothDamp(_smoothedCameraPos, desiredCam, ref _cameraVel, cameraTargetSmoothTime, Mathf.Infinity, Mathf.Max(0.0001f, dt));
                }

                cameraTarget.SetPositionAndRotation(_smoothedCameraPos, Quaternion.Euler(0f, renderYaw, 0f));
            }
        }
    }
}
