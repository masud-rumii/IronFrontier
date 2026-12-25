using System.Collections.Generic;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using Unity.Netcode;
using UnityEngine;

namespace IronFrontier.Networking
{
    /// <summary>
    /// Server-authoritative NGO 3.2.1 vehicle adapter reusing the exact shared VehicleKinematicSimulator
    /// from IronFrontier.Simulation.
    /// - Single authoritative 60 Hz clock driven deterministically by NetworkSessionController
    ///   (ascending NetworkObjectId order) on NetworkTickSystem.Tick (never FixedUpdate).
    /// - Authoritative root transform is kept strictly separated from smoothed visual/camera presentation:
    ///   * Host/server interpolates visualModel + cameraTarget between previous and current authoritative
    ///     ticks (at most 1 tick = 16.67 ms, zero remote snapshot buffering, zero extrapolation overshoot).
    ///   * Remote clients interpolate visualModel + cameraTarget via SnapshotInterpolator (100 ms delay).
    /// - Host submits own commands directly into the shared server-side validator (zero RPC round trip);
    ///   remote clients submit unreliable normalized commands via modern Rpc(SendTo.Server) at 30 Hz
    ///   plus immediate neutral on release/pause/focus loss.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetworkVehicleAuthority : NetworkBehaviour, IVehicleAuthority
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [Header("Scene Hierarchy")]
        [SerializeField] private Transform visualModel;
        [SerializeField] private Transform cameraTarget;

        [Header("Environment Layers")]
        [SerializeField] private LayerMask groundMask = 1 << 8;
        [SerializeField] private LayerMask obstacleMask = 1 << 9;

        [Header("Shared Simulation Config")]
        [SerializeField] private VehicleSimulationConfig simulationConfig = new VehicleSimulationConfig
        {
            arenaMin = new Vector2(-40f, -40f),
            arenaMax = new Vector2(40f, 40f),
            boundaryMargin = 3f,
            footprintHalfWidth = 1.75f,
            footprintHalfLength = 2.55f,
            fallbackGroundY = 0f,
            fixedTickRate = 60
        };

        [Header("Networking Timing")]
        [SerializeField] [Range(10f, 60f)] private float clientCommandRateHz = 30f;
        [SerializeField] [Min(10)] private int maxCommandsPerSecond = 120;
        [SerializeField] [Min(0.05f)] private double staleInputTimeoutSeconds = 0.25;
        [SerializeField] [Range(0f, 0.5f)] private double remoteInterpolationDelaySeconds = 0.10;

        [Header("Visual Distinction")]
        [SerializeField] private Color localHullColor = new Color(0.32f, 0.38f, 0.26f, 1f);
        [SerializeField] private Color remoteHullColor = new Color(0.28f, 0.36f, 0.48f, 1f);
        [SerializeField] private Color secondaryRemoteHullColor = new Color(0.58f, 0.43f, 0.24f, 1f);

        private readonly NetworkVariable<VehicleStateNet> _replicatedState = new NetworkVariable<VehicleStateNet>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _rejectedCommandCountNet = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _unauthorizedCommandCountNet = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _nonFiniteCommandCountNet = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _outOfRangeCommandCountNet = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _staleSequenceCommandCountNet = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _rateLimitedCommandCountNet = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly SnapshotInterpolator _interpolator = new SnapshotInterpolator();
        private UnityTerrainEnvironmentProbe _probe;
        private VehicleKinematicSimulator _simulator;
        private VehicleCommandValidator _validator;
        private PlayerInputReader _localInputReader;
        private NetworkSessionController _sessionController;

        private VehicleCommand _pendingServerCommand;
        private uint _localCommandSequence;
        private float _commandSendAccumulator;
        private Vector2 _lastSentMove;
        private bool _lastSentNeutral;
        private bool _hasAutoDriveOverride;
        private Vector2 _autoDriveInput;
        private bool _subscribedLocallyToTick;
        private int _sentCommandsCount;
        private int _acceptedCommandsCount;
        private int _publishedStatesCount;
        private int _serverTicksExecuted;
        private MaterialPropertyBlock _colorBlock;

        private VehicleStateSnapshot _prevAuthState;
        private VehicleStateSnapshot _currAuthState;
        private double _lastAuthTickTime;
        private bool _hasAuthTickPair;
        private Vector3 _cameraTargetLocalOffset = new Vector3(0f, 1.4f, 0f);
        private Vector3 _presentationPosition;
        private float _presentationYawDegrees;
        private Quaternion _presentationLocalTilt = Quaternion.identity;

        public bool IsAuthoritative => IsServer;
        public Transform CameraTarget => cameraTarget != null ? cameraTarget : transform;
        public Transform VisualModel => visualModel;
        public VehicleKinematicSimulator Simulator => _simulator;
        public VehicleCommandValidator Validator => _validator;
        public VehicleSimulationConfig SimulationConfig => simulationConfig;
        public VehicleStateSnapshot CurrentState => IsServer && _simulator != null
            ? _simulator.CurrentState
            : _replicatedState.Value.ToSnapshot();
        public Vector3 PresentationPosition => _presentationPosition;
        public float PresentationYawDegrees => _presentationYawDegrees;
        public Quaternion PresentationLocalTilt => _presentationLocalTilt;
        public bool UsesDirectHostCommandPath => IsServer && IsOwner;
        public bool HasActiveInputReader => _localInputReader != null;
        public int BufferedSnapshotCount => _interpolator.BufferedCount;
        public int RejectedCommandCount => IsServer && _validator != null ? _validator.RejectedCount : _rejectedCommandCountNet.Value;
        public int UnauthorizedCommandCount => IsServer && _validator != null ? _validator.UnauthorizedCount : _unauthorizedCommandCountNet.Value;
        public int NonFiniteCommandCount => IsServer && _validator != null ? _validator.NonFiniteCount : _nonFiniteCommandCountNet.Value;
        public int OutOfRangeCommandCount => IsServer && _validator != null ? _validator.OutOfRangeCount : _outOfRangeCommandCountNet.Value;
        public int StaleSequenceCommandCount => IsServer && _validator != null ? _validator.StaleSequenceCount : _staleSequenceCommandCountNet.Value;
        public int RateLimitedCommandCount => IsServer && _validator != null ? _validator.RateLimitedCount : _rateLimitedCommandCountNet.Value;
        public uint NextLocalCommandSequence => _localCommandSequence;
        public int SentCommandsCount => _sentCommandsCount;
        public int AcceptedCommandsCount => _acceptedCommandsCount;
        public int PublishedStatesCount => _publishedStatesCount;
        public int ServerTicksExecuted => _serverTicksExecuted;
        public uint LastProcessedSequence => CurrentState.LastProcessedSequence;
        public uint ServerTick => CurrentState.Tick;
        public double RemoteInterpolationDelaySeconds => remoteInterpolationDelaySeconds;

        public void ConfigurePrefabsAndLayers(Transform visual, Transform camTarget, LayerMask ground, LayerMask obstacle)
        {
            visualModel = visual;
            cameraTarget = camTarget;
            groundMask = ground;
            obstacleMask = obstacle;
            if (cameraTarget != null)
            {
                _cameraTargetLocalOffset = cameraTarget.localPosition;
            }
        }

        public void BindSessionDependencies(NetworkSessionController session, PlayerInputReader inputReader)
        {
            _sessionController = session;
            _localInputReader = IsOwner ? inputReader : null;
            if (IsServer && _sessionController != null)
            {
                UnsubscribeLocalServerTick();
            }
        }

        public void SetAutoDriveOverride(bool enabledState, Vector2 throttleSteer)
        {
            _hasAutoDriveOverride = enabledState;
            _autoDriveInput = throttleSteer;
        }

        public VehicleFootprint GetAuthoritativeFootprint()
        {
            return VehicleFootprint.FromState(NetworkObjectId, CurrentState, simulationConfig);
        }

        public VehicleFootprint GetPresentationFootprint()
        {
            return VehicleFootprint.FromPose(NetworkObjectId, _presentationPosition, _presentationYawDegrees, simulationConfig);
        }

        public void ResetInterpolationState()
        {
            _interpolator.Reset();
            VehicleStateSnapshot s = CurrentState;
            _prevAuthState = s;
            _currAuthState = s;
            _hasAuthTickPair = false;
            _lastAuthTickTime = Time.unscaledTimeAsDouble;
            ApplyPresentationPose(s.Position, s.YawDegrees, s.VisualLocalTilt);
        }

        public void SubmitCommand(in VehicleCommand command)
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            if (IsServer)
            {
                // Host avoids unnecessary RPC serialization round trips while keeping identical validation.
                ProcessServerCommand(NetworkManager != null ? NetworkManager.LocalClientId : OwnerClientId, command);
                _sentCommandsCount++;
                return;
            }

            SubmitCommandServerRpc(VehicleCommandNet.FromCommand(command));
            _sentCommandsCount++;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// Explicit diagnostic helper compiled ONLY into Editor and Development builds for verifying
        /// real NGO RPC rejection (unauthorized owner, NaN/Inf, out-of-range, stale sequence, rate burst).
        /// </summary>
        public void SubmitRawCommandForTest(uint sequence, float throttle, float steer)
        {
            if (!IsSpawned)
            {
                return;
            }

            SubmitCommandServerRpc(new VehicleCommandNet
            {
                Sequence = sequence,
                Throttle = throttle,
                Steer = steer
            });
        }
#endif

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();

            if (cameraTarget != null)
            {
                _cameraTargetLocalOffset = cameraTarget.localPosition;
            }

            _interpolator.Reset();
            _sentCommandsCount = 0;
            _acceptedCommandsCount = 0;
            _publishedStatesCount = 0;
            _serverTicksExecuted = 0;
            _commandSendAccumulator = 0f;
            _lastSentNeutral = true;
            _lastSentMove = Vector2.zero;
            _localCommandSequence = 0;
            _hasAuthTickPair = false;

            simulationConfig.Validate();
            Collider[] selfColliders = GetComponentsInChildren<Collider>(true);
            _probe = new UnityTerrainEnvironmentProbe(groundMask, obstacleMask, selfColliders);
            _simulator = new VehicleKinematicSimulator(simulationConfig, _probe);
            _simulator.ResetState(transform.position, transform.eulerAngles.y, snapToGround: false);
            _validator = new VehicleCommandValidator(OwnerClientId, maxCommandsPerSecond, staleInputTimeoutSeconds);
            _pendingServerCommand = VehicleCommand.Neutral(0);

            _replicatedState.OnValueChanged += OnReplicatedStateChanged;

            if (_sessionController == null)
            {
                _sessionController = FindAnyObjectByType<NetworkSessionController>();
            }

            if (IsServer)
            {
                _simulator.SnapToGroundImmediate();
                VehicleStateSnapshot initial = _simulator.CurrentState;
                _prevAuthState = initial;
                _currAuthState = initial;
                _lastAuthTickTime = Time.unscaledTimeAsDouble;
                ApplyAuthoritativePose(initial);
                ApplyPresentationPose(initial.Position, initial.YawDegrees, initial.VisualLocalTilt);
                PublishServerState();

                if (_sessionController == null)
                {
                    SubscribeLocalServerTick();
                }
            }
            else
            {
                VehicleStateSnapshot initial = _replicatedState.Value.ToSnapshot();
                if (_replicatedState.Value.Tick > 0 || _replicatedState.Value.OwnerClientId == OwnerClientId)
                {
                    _interpolator.Push(initial, Time.unscaledTimeAsDouble);
                    ApplyAuthoritativePose(initial);
                    ApplyPresentationPose(initial.Position, initial.YawDegrees, initial.VisualLocalTilt);
                }
                else
                {
                    ApplyPresentationPose(transform.position, transform.eulerAngles.y, Quaternion.identity);
                }
            }

            ApplyOwnershipVisualTint();

            if (_sessionController != null)
            {
                _sessionController.NotifyVehicleSpawned(this);
            }
        }

        public override void OnNetworkDespawn()
        {
            UnsubscribeLocalServerTick();
            _replicatedState.OnValueChanged -= OnReplicatedStateChanged;
            _interpolator.Reset();
            _hasAuthTickPair = false;
            _validator?.Reset(OwnerClientId);
            _pendingServerCommand = VehicleCommand.Neutral(0);
            _localInputReader = null;

            if (_sessionController != null)
            {
                _sessionController.NotifyVehicleDespawned(this);
            }

            base.OnNetworkDespawn();
        }

        private void Update()
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            bool inputActive = _hasAutoDriveOverride || (_localInputReader != null && _localInputReader.IsInputActive);
            Vector2 move = _hasAutoDriveOverride
                ? _autoDriveInput
                : (inputActive ? _localInputReader.Move : Vector2.zero);

            bool isNeutral = move.sqrMagnitude < 0.0001f;
            float sendInterval = 1f / Mathf.Max(10f, clientCommandRateHz);
            _commandSendAccumulator += dt;

            bool forceImmediateNeutral = isNeutral && !_lastSentNeutral;
            bool hostInputChanged = IsServer && (move - _lastSentMove).sqrMagnitude > 0.0001f;
            if (forceImmediateNeutral || hostInputChanged || _commandSendAccumulator >= sendInterval)
            {
                _commandSendAccumulator = 0f;
                _lastSentNeutral = isNeutral;
                _lastSentMove = move;

                var cmd = new VehicleCommand(
                    ++_localCommandSequence,
                    Mathf.Clamp(move.y, -1f, 1f),
                    Mathf.Clamp(move.x, -1f, 1f));

                SubmitCommand(cmd);
            }
        }

        private void LateUpdate()
        {
            if (!IsSpawned)
            {
                return;
            }

            if (IsServer)
            {
                // Smooth host visual/camera presentation between previous and current authoritative ticks.
                // Never touches the authoritative root transform and never adds remote snapshot buffer lag.
                float fixedDt = GetFixedDeltaTime();
                float alpha = _hasAuthTickPair && fixedDt > 0.0001f
                    ? Mathf.Clamp01((float)((Time.unscaledTimeAsDouble - _lastAuthTickTime) / fixedDt))
                    : 1f;
                Vector3 renderPos = Vector3.Lerp(_prevAuthState.Position, _currAuthState.Position, alpha);
                float renderYaw = Mathf.LerpAngle(_prevAuthState.YawDegrees, _currAuthState.YawDegrees, alpha);
                Quaternion renderTilt = Quaternion.Slerp(_prevAuthState.VisualLocalTilt, _currAuthState.VisualLocalTilt, alpha);
                ApplyPresentationPose(renderPos, renderYaw, renderTilt);
            }
            else
            {
                double renderTime = Time.unscaledTimeAsDouble - remoteInterpolationDelaySeconds;
                if (_interpolator.Evaluate(renderTime, out Vector3 pos, out float yaw, out Quaternion tilt))
                {
                    ApplyPresentationPose(pos, yaw, tilt);
                }
            }
        }

        /// <summary>
        /// Called by NetworkSessionController in deterministic ascending NetworkObjectId order
        /// so two vehicles moving within the same tick resolve against current authoritative states.
        /// </summary>
        internal void StepServerTick(float fixedDt, IReadOnlyList<VehicleFootprint> authoritativeVehicles)
        {
            if (!IsServer || !IsSpawned || _simulator == null || _validator == null)
            {
                return;
            }

            double serverTime = NetworkManager != null ? NetworkManager.ServerTime.Time : Time.unscaledTimeAsDouble;
            if (_validator.IsTimedOut(serverTime))
            {
                _pendingServerCommand = VehicleCommand.Neutral(_validator.LastAcceptedSequence);
            }

            _prevAuthState = _currAuthState;
            _currAuthState = _simulator.Step(_pendingServerCommand, fixedDt, NetworkObjectId, authoritativeVehicles);
            _lastAuthTickTime = Time.unscaledTimeAsDouble;
            _hasAuthTickPair = true;
            _serverTicksExecuted++;

            // Authoritative root transform is updated exclusively on server simulation ticks.
            ApplyAuthoritativePose(_currAuthState);
            PublishServerState();
        }

        /// <summary>
        /// Modern NGO 3.2.1 RPC API replacing obsolete [ServerRpc(RequireOwnership=...)].
        /// Uses InvokePermission.Everyone so the server explicitly validates real SenderClientId
        /// against OwnerClientId and increments RejectedCommandCount for unauthorized attempts.
        /// </summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone, Delivery = RpcDelivery.Unreliable)]
        private void SubmitCommandServerRpc(VehicleCommandNet cmdNet, RpcParams rpcParams = default)
        {
            ProcessServerCommand(rpcParams.Receive.SenderClientId, cmdNet.ToCommand());
        }

        private void ProcessServerCommand(ulong senderClientId, in VehicleCommand cmd)
        {
            if (!IsServer || !IsSpawned || _validator == null)
            {
                return;
            }

            double serverTime = NetworkManager != null ? NetworkManager.ServerTime.Time : Time.unscaledTimeAsDouble;
            if (!_validator.ValidateAndAccept(senderClientId, cmd, serverTime, out CommandRejectReason rejectReason))
            {
                _rejectedCommandCountNet.Value = _validator.RejectedCount;
                _unauthorizedCommandCountNet.Value = _validator.UnauthorizedCount;
                _nonFiniteCommandCountNet.Value = _validator.NonFiniteCount;
                _outOfRangeCommandCountNet.Value = _validator.OutOfRangeCount;
                _staleSequenceCommandCountNet.Value = _validator.StaleSequenceCount;
                _rateLimitedCommandCountNet.Value = _validator.RateLimitedCount;
                if (rejectReason != CommandRejectReason.RateLimited || _validator.RateLimitedCount <= 3)
                {
                    Debug.Log($"[IronFrontier.Net] Validator rejected cmd: netObj={NetworkObjectId} owner={OwnerClientId} sender={senderClientId} seq={cmd.Sequence} reason={rejectReason} totalRejected={_validator.RejectedCount}.");
                }

                return;
            }

            _pendingServerCommand = cmd;
            _acceptedCommandsCount++;
        }

        private void OnLocalServerNetworkTick()
        {
            StepServerTick(GetFixedDeltaTime(), null);
        }

        private float GetFixedDeltaTime()
        {
            return NetworkManager != null && NetworkManager.NetworkConfig.TickRate > 0
                ? 1f / NetworkManager.NetworkConfig.TickRate
                : simulationConfig.FixedDeltaTime;
        }

        private void PublishServerState()
        {
            _replicatedState.Value = VehicleStateNet.FromSnapshot(_simulator.CurrentState, OwnerClientId);
            _publishedStatesCount++;
        }

        private void OnReplicatedStateChanged(VehicleStateNet previousValue, VehicleStateNet newValue)
        {
            if (IsServer)
            {
                return;
            }

            VehicleStateSnapshot snap = newValue.ToSnapshot();
            // Authoritative root transform on client mirrors latest received server state without interpolation writes.
            ApplyAuthoritativePose(snap);
            _interpolator.Push(snap, Time.unscaledTimeAsDouble);
        }

        private void ApplyAuthoritativePose(in VehicleStateSnapshot state)
        {
            transform.SetPositionAndRotation(state.Position, Quaternion.Euler(0f, state.YawDegrees, 0f));
            // Keep child visual/camera presentation pinned at its smoothed pose so parent movement never
            // causes a single-tick mid-frame jump between PreUpdate/Update and LateUpdate.
            if (visualModel != null || cameraTarget != null)
            {
                Quaternion yawRot = Quaternion.Euler(0f, _presentationYawDegrees, 0f);
                if (visualModel != null)
                {
                    visualModel.SetPositionAndRotation(_presentationPosition, yawRot * _presentationLocalTilt);
                }

                if (cameraTarget != null)
                {
                    cameraTarget.position = _presentationPosition + yawRot * _cameraTargetLocalOffset;
                }
            }
        }

        private void ApplyPresentationPose(Vector3 position, float yawDegrees, Quaternion visualLocalTilt)
        {
            _presentationPosition = position;
            _presentationYawDegrees = yawDegrees;
            _presentationLocalTilt = visualLocalTilt;

            Quaternion yawRot = Quaternion.Euler(0f, yawDegrees, 0f);
            if (visualModel != null)
            {
                visualModel.SetPositionAndRotation(position, yawRot * visualLocalTilt);
            }

            if (cameraTarget != null)
            {
                cameraTarget.position = position + yawRot * _cameraTargetLocalOffset;
            }
        }

        private void ApplyOwnershipVisualTint()
        {
            if (visualModel == null)
            {
                return;
            }

            Color targetColor = ResolveHullColor();
            _colorBlock ??= new MaterialPropertyBlock();

            foreach (Renderer r in visualModel.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "Hull" || r.name == "Turret")
                {
                    r.GetPropertyBlock(_colorBlock);
                    _colorBlock.SetColor(BaseColorId, targetColor);
                    _colorBlock.SetColor(ColorId, targetColor);
                    r.SetPropertyBlock(_colorBlock);
                }
            }
        }

        private Color ResolveHullColor()
        {
            if (IsOwner)
            {
                return localHullColor;
            }

            ulong localId = NetworkManager != null ? NetworkManager.LocalClientId : 0UL;
            bool useSecondary = localId == 0UL
                ? (OwnerClientId % 2UL == 0UL)
                : (OwnerClientId != 0UL && OwnerClientId != localId);
            return useSecondary ? secondaryRemoteHullColor : remoteHullColor;
        }

        private void SubscribeLocalServerTick()
        {
            if (_subscribedLocallyToTick || NetworkManager == null || NetworkManager.NetworkTickSystem == null)
            {
                return;
            }

            NetworkManager.NetworkTickSystem.Tick += OnLocalServerNetworkTick;
            _subscribedLocallyToTick = true;
        }

        private void UnsubscribeLocalServerTick()
        {
            if (!_subscribedLocallyToTick || NetworkManager == null || NetworkManager.NetworkTickSystem == null)
            {
                _subscribedLocallyToTick = false;
                return;
            }

            NetworkManager.NetworkTickSystem.Tick -= OnLocalServerNetworkTick;
            _subscribedLocallyToTick = false;
        }
    }
}
