using IronFrontier.Input;
using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Thin local authority and presentation adapter for EnvironmentTest (IF-003 / IF-004).
    /// Delegates all movement, steering, collision, slope, ground-sampling, and boundary math
    /// to the shared IronFrontier.Simulation.VehicleKinematicSimulator through LocalVehicleAuthority.
    /// Zero duplicated simulation logic. Single Update clock (60 Hz accumulator) — no FixedUpdate overlap.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [DisallowMultipleComponent]
    public sealed class TerrainPlaceholderTarget : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private Transform visualModel;

        [Header("Layers")]
        [SerializeField] private LayerMask groundMask = ~0;
        [SerializeField] private LayerMask obstacleMask = 0;

        [Header("Movement & Bounds")]
        [SerializeField] [Min(0f)] private float moveSpeed = 8f;
        [SerializeField] [Min(0f)] private float reverseSpeed = 5.5f;
        [SerializeField] [Min(0f)] private float rotationSpeedDegreesPerSecond = 60f;
        [SerializeField] private Vector2 arenaMin = Vector2.zero;
        [SerializeField] private Vector2 arenaMax = new Vector2(256f, 256f);
        [SerializeField] [Min(0f)] private float boundaryMargin = 4f;

        [Header("Footprint Collision")]
        [SerializeField] [Min(0.25f)] private float footprintRadius = 1.8f;
        [SerializeField] [Min(0.25f)] private float footprintHalfWidth = 1.55f;
        [SerializeField] [Min(0.25f)] private float footprintHalfLength = 2.25f;
        [SerializeField] [Min(0.2f)] private float collisionHeight = 1.2f;
        [SerializeField] [Min(0.15f)] private float collisionBoxHalfHeight = 0.6f;
        [SerializeField] [Min(0.01f)] private float collisionSkin = 0.08f;
        [SerializeField] [Range(10f, 60f)] private float maxTraversableSlopeDegrees = 36f;
        [SerializeField] [Range(0f, 0.98f)] private float walkableNormalMinY = 0.809f;

        [Header("Ground Sampling")]
        [SerializeField] [Min(0.5f)] private float shortCastStartAbove = 2.5f;
        [SerializeField] [Min(2f)] private float shortCastDistance = 12f;
        [SerializeField] [Min(5f)] private float fallbackCastAbove = 30f;
        [SerializeField] [Min(10f)] private float fallbackCastDistance = 80f;
        [SerializeField] private float fallbackGroundY = 2.0f;
        [SerializeField] [Min(0f)] private float heightSmoothTime = 0.03f;
        [SerializeField] [Min(0f)] private float maxGroundPenetrationBeforeClamp = 0.06f;

        [Header("Visual Alignment (local child relative to hull heading)")]
        [SerializeField] private bool enableVisualTilt = true;
        [SerializeField] [Range(0f, 45f)] private float maxVisualTiltDegrees = 34f;
        [SerializeField] [Min(0.5f)] private float tiltSmoothSpeed = 10f;

        private UnityTerrainEnvironmentProbe _probe;
        private VehicleKinematicSimulator _simulator;
        private LocalVehicleAuthority _authority;
        private uint _localCommandSequence;
        private bool _externalControlActive;

        public float MoveSpeed => moveSpeed;
        public float ReverseSpeed => reverseSpeed;
        public float RotationSpeedDegreesPerSecond => rotationSpeedDegreesPerSecond;
        public float HeadingDegrees => transform.eulerAngles.y;
        public float FootprintRadius => footprintRadius;
        public float FootprintHalfWidth => footprintHalfWidth;
        public float FootprintHalfLength => footprintHalfLength;
        public float MaxTraversableSlopeDegrees => maxTraversableSlopeDegrees;
        public float MaxVisualTiltDegrees => maxVisualTiltDegrees;
        public float BoundaryMargin => boundaryMargin;
        public Vector2 ArenaMin => arenaMin;
        public Vector2 ArenaMax => arenaMax;
        public bool IsGrounded => _simulator != null && _simulator.IsGrounded;
        public bool ExternalControlActive => _externalControlActive;
        public bool WarnedGroundFailure => _simulator != null && _simulator.WarnedGroundFailure;
        public Transform VisualModel => visualModel;
        public IVehicleAuthority Authority => _authority;
        public VehicleKinematicSimulator Simulator => _simulator;

        public void Configure(
            PlayerInputReader reader,
            Transform visual,
            LayerMask groundLayerMask,
            LayerMask obstacleLayerMask,
            Vector2 boundsMin,
            Vector2 boundsMax,
            float margin = 4f,
            float speed = 8f)
        {
            inputReader = reader;
            visualModel = visual;
            groundMask = groundLayerMask;
            obstacleMask = obstacleLayerMask;
            arenaMin = boundsMin;
            arenaMax = boundsMax;
            boundaryMargin = Mathf.Max(footprintRadius + 0.25f, margin);
            moveSpeed = Mathf.Max(0f, speed);
            ValidateConfiguration();
            RebuildSimulation();
        }

        public void ConfigureTraversability(
            float maxSlopeDegrees,
            float maxTiltDegrees = 34f,
            float smoothTime = 0.03f,
            float halfWidth = 1.55f,
            float halfLength = 2.25f)
        {
            maxTraversableSlopeDegrees = maxSlopeDegrees;
            maxVisualTiltDegrees = maxTiltDegrees;
            heightSmoothTime = smoothTime;
            footprintHalfWidth = halfWidth;
            footprintHalfLength = halfLength;
            ValidateConfiguration();
            RebuildSimulation();
        }

        public void ConfigureDrive(float forwardSpeed, float backwardSpeed, float turnSpeedDegreesPerSecond)
        {
            moveSpeed = Mathf.Max(0f, forwardSpeed);
            reverseSpeed = Mathf.Max(0f, backwardSpeed);
            rotationSpeedDegreesPerSecond = Mathf.Max(0f, turnSpeedDegreesPerSecond);
            ValidateConfiguration();
            RebuildSimulation();
        }

        public void SetHeadingDirect(float yawDegrees)
        {
            float normalized = Mathf.Repeat(yawDegrees, 360f);
            transform.rotation = Quaternion.Euler(0f, normalized, 0f);
            if (_simulator != null)
            {
                _simulator.SetPoseDirect(transform.position, normalized);
            }
        }

        public void SetExternalControl(bool active)
        {
            _externalControlActive = active;
            if (_authority != null)
            {
                _authority.ResetAccumulator();
                _authority.ClearCommand(++_localCommandSequence);
            }
        }

        public void SnapToGroundImmediate()
        {
            EnsureSimulationInitialized();
            _simulator.SetPoseDirect(transform.position, transform.eulerAngles.y);
            _simulator.SnapToGroundImmediate();
            ApplyStateToTransform(_simulator.CurrentState);
        }

        /// <summary>
        /// Direct deterministic step adapter (used by EnvironmentBenchmarkRunner and tests).
        /// Advances the shared simulator cleanly with zero duplicate movement code.
        /// </summary>
        public void SimulateStep(Vector2 moveInput, float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return;
            }

            EnsureSimulationInitialized();
            _simulator.SetPoseDirect(transform.position, transform.eulerAngles.y);

            var command = new VehicleCommand(
                ++_localCommandSequence,
                Mathf.Clamp(moveInput.y, -1f, 1f),
                Mathf.Clamp(moveInput.x, -1f, 1f));

            // Keep large caller deltaTime steps subdivided cleanly for accurate collision/smoothing.
            const float maxSubStep = 0.05f;
            float remaining = deltaTime;
            int guard = 0;
            while (remaining > 0.000001f && guard < 16)
            {
                float stepDt = Mathf.Min(remaining, maxSubStep);
                _simulator.Step(command, stepDt);
                remaining -= stepDt;
                guard++;
            }

            ApplyStateToTransform(_simulator.CurrentState);
        }

        public bool TrySampleGround(Vector3 position, bool allowFallbackCast, out float groundY, out Vector3 groundNormal)
        {
            EnsureSimulationInitialized();
            return _simulator.TrySampleGround(position, transform.eulerAngles.y, allowFallbackCast, out groundY, out groundNormal);
        }

        public void ValidateConfiguration()
        {
            moveSpeed = Mathf.Max(0f, moveSpeed);
            reverseSpeed = Mathf.Max(0f, reverseSpeed);
            rotationSpeedDegreesPerSecond = Mathf.Max(0f, rotationSpeedDegreesPerSecond);
            footprintRadius = Mathf.Max(0.25f, footprintRadius);
            footprintHalfWidth = Mathf.Max(0.25f, footprintHalfWidth);
            footprintHalfLength = Mathf.Max(0.25f, footprintHalfLength);
            collisionHeight = Mathf.Max(0.2f, collisionHeight);
            collisionBoxHalfHeight = Mathf.Max(0.15f, collisionBoxHalfHeight);
            collisionSkin = Mathf.Max(0.01f, collisionSkin);
            maxTraversableSlopeDegrees = Mathf.Clamp(maxTraversableSlopeDegrees, 10f, 60f);
            walkableNormalMinY = Mathf.Cos(maxTraversableSlopeDegrees * Mathf.Deg2Rad);
            boundaryMargin = Mathf.Max(footprintRadius + 0.25f, boundaryMargin);

            if (arenaMax.x < arenaMin.x + boundaryMargin * 2f)
            {
                arenaMax.x = arenaMin.x + boundaryMargin * 2f + 1f;
            }

            if (arenaMax.y < arenaMin.y + boundaryMargin * 2f)
            {
                arenaMax.y = arenaMin.y + boundaryMargin * 2f + 1f;
            }

            heightSmoothTime = Mathf.Max(0f, heightSmoothTime);
            maxGroundPenetrationBeforeClamp = Mathf.Max(0f, maxGroundPenetrationBeforeClamp);
            maxVisualTiltDegrees = Mathf.Clamp(maxVisualTiltDegrees, 0f, 45f);
            tiltSmoothSpeed = Mathf.Max(0.5f, tiltSmoothSpeed);
        }

        private void Awake()
        {
            ValidateConfiguration();
            RebuildSimulation();
        }

        private void Start()
        {
            SnapToGroundImmediate();
        }

        private void OnValidate()
        {
            ValidateConfiguration();
            if (Application.isPlaying && _simulator != null)
            {
                RebuildSimulation();
            }
        }

        private void Update()
        {
            if (_externalControlActive)
            {
                return;
            }

            if (inputReader == null || !inputReader.IsInputActive)
            {
                if (_authority != null)
                {
                    _authority.ClearCommand(++_localCommandSequence);
                    _authority.ResetAccumulator();
                }

                return;
            }

            EnsureSimulationInitialized();
            Vector2 move = inputReader.Move;
            _authority.SubmitCommand(new VehicleCommand(++_localCommandSequence, move.y, move.x));

            // Single clock: Update advances the 60 Hz LocalVehicleAuthority accumulator (no FixedUpdate call).
            int steps = _authority.Advance(Time.deltaTime);
            if (steps > 0)
            {
                ApplyStateToTransform(_authority.CurrentState);
            }
        }

        private void EnsureSimulationInitialized()
        {
            if (_simulator == null || _authority == null || _probe == null)
            {
                RebuildSimulation();
            }
        }

        private void RebuildSimulation()
        {
            Collider[] selfColliders = GetComponentsInChildren<Collider>(true);
            _probe = new UnityTerrainEnvironmentProbe(
                groundMask,
                obstacleMask,
                selfColliders,
                shortCastStartAbove,
                shortCastDistance,
                fallbackCastAbove,
                fallbackCastDistance);

            var config = new VehicleSimulationConfig
            {
                moveSpeed = moveSpeed,
                reverseSpeed = reverseSpeed,
                rotationSpeedDegreesPerSecond = rotationSpeedDegreesPerSecond,
                arenaMin = arenaMin,
                arenaMax = arenaMax,
                boundaryMargin = boundaryMargin,
                footprintRadius = footprintRadius,
                footprintHalfWidth = footprintHalfWidth,
                footprintHalfLength = footprintHalfLength,
                collisionHeight = collisionHeight,
                collisionBoxHalfHeight = collisionBoxHalfHeight,
                collisionSkin = collisionSkin,
                maxTraversableSlopeDegrees = maxTraversableSlopeDegrees,
                fallbackGroundY = fallbackGroundY,
                heightSmoothTime = heightSmoothTime,
                maxGroundPenetrationBeforeClamp = maxGroundPenetrationBeforeClamp,
                enableVisualTilt = enableVisualTilt,
                maxVisualTiltDegrees = maxVisualTiltDegrees,
                tiltSmoothSpeed = tiltSmoothSpeed,
                fixedTickRate = 60,
                maxCatchUpSteps = 4
            };
            config.Validate();

            _simulator = new VehicleKinematicSimulator(config, _probe);
            _simulator.SetPoseDirect(transform.position, transform.eulerAngles.y);
            _authority = new LocalVehicleAuthority(_simulator);
        }

        private void ApplyStateToTransform(in VehicleStateSnapshot state)
        {
            transform.position = state.Position;
            transform.rotation = Quaternion.Euler(0f, state.YawDegrees, 0f);
            if (visualModel != null)
            {
                visualModel.localRotation = state.VisualLocalTilt;
            }
        }
    }
}
