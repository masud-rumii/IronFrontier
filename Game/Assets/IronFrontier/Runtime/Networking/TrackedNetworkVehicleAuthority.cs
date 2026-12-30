using System.Collections.Generic;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace IronFrontier.Networking
{
    /// <summary>
    /// Server-authoritative NGO 3.2.1 articulated tracked-vehicle adapter (IF-007 / v0.12).
    /// - Single 60 Hz authoritative simulation clock driven strictly by TrackedNetworkSessionController
    ///   (ascending NetworkObjectId order) on NetworkTickSystem.Tick.
    /// - Reuses exact shared TrackedArticulatedVehicleSimulator (IF-006 dynamics + IF-007 turret/barrel).
    /// - Clients transmit unreliable TrackedVehicleCommandNet at 30 Hz (repeating neutral when idle/paused
    ///   so lost release packets cannot leave a tank driving indefinitely).
    /// - Server writes quantized TrackedVehicleStateNet (61 B) at configurable 30 Hz default per vehicle.
    /// - Coherent single-timestamp interpolation for hull, 12 wheels, tracks, turret, and barrel
    ///   (1-tick on Host, 100 ms buffer on remote Client).
    /// - Zero competing NetworkTransform / NetworkRigidbody authority; zero prediction/reconciliation.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class TrackedNetworkVehicleAuthority : NetworkBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [Header("Scene Hierarchy")]
        [SerializeField] private TrackedVehicleVisualRig visualRig;
        [SerializeField] private TrackedVehicleAudioRig audioRig;
        [SerializeField] private TrackedVehicleVfxRig vfxRig;
        [SerializeField] private Transform visualHull;
        [SerializeField] private Transform turretPivot;
        [SerializeField] private Transform barrelPivot;
        [SerializeField] private Transform muzzlePoint;
        [SerializeField] private Transform cameraTarget;
        [SerializeField] private Transform[] wheelVisuals = new Transform[TrackedVehicleProfile.TotalWheelCount];
        [SerializeField] private Renderer[] tintRenderers;

        [Header("Layers")]
        [SerializeField] private LayerMask groundMask = (1 << 8) | (1 << 9);
        [SerializeField] private LayerMask obstacleMask = 1 << 9;
        [SerializeField] private LayerMask barrelRayMask = (1 << 8) | (1 << 9) | (1 << 10);

        [Header("Profiles")]
        [SerializeField] private TrackedVehicleProfile vehicleProfile = new TrackedVehicleProfile();
        [SerializeField] private TurretAimProfile turretProfile = new TurretAimProfile();

        [Header("Networking Timing")]
        [SerializeField] [Range(10f, 60f)] private float clientCommandRateHz = 30f;
        [SerializeField] [Range(10f, 60f)] private float snapshotPublishRateHz = 30f;
        [SerializeField] [Min(10)] private int maxCommandsPerSecond = 120;
        [SerializeField] [Min(0.05f)] private double staleInputTimeoutSeconds = 0.25;
        [SerializeField] [Range(0f, 0.5f)] private double remoteInterpolationDelaySeconds = 0.10;

        [Header("Visual Peer Distinction")]
        [SerializeField] private Color localHullColor = new Color(0.32f, 0.38f, 0.26f, 1f);
        [SerializeField] private Color remoteHullColor = new Color(0.28f, 0.36f, 0.48f, 1f);
        [SerializeField] private Color secondaryRemoteHullColor = new Color(0.58f, 0.43f, 0.24f, 1f);

        private readonly NetworkVariable<TrackedVehicleStateNet> _replicatedState = new NetworkVariable<TrackedVehicleStateNet>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<int> _rejectedNet = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _unauthNet = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _nonFiniteNet = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _outOfRangeNet = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _staleNet = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<int> _rateLimitNet = new NetworkVariable<int>(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly TrackedSnapshotInterpolator _interpolator = new TrackedSnapshotInterpolator();
        private readonly RaycastHit[] _rayHits = new RaycastHit[12];
        private readonly System.Diagnostics.Stopwatch _presWatch = new System.Diagnostics.Stopwatch();
        private Collider[] _selfColliders;
        private UnityTrackedEnvironmentProbe _probe;
        private TrackedArticulatedVehicleSimulator _simulator;
        private TrackedVehicleCommandValidator _validator;
        private PlayerInputReader _localInputReader;
        private TrackedAimCameraController _localAimCamera;
        private TrackedNetworkSessionController _sessionController;
        private MaterialPropertyBlock _colorBlock;

        private TrackedAimDriveCommand _pendingServerCommand;
        private uint _localCommandSequence;
        private float _commandSendAccum;
        private int _tickPublishCounter;
        private Vector3[] _wheelBaseLocalPos;
        private float[] _wheelSpinRadians;
        private TrackedVehicleAimStateSnapshot _prevAuthState;
        private TrackedVehicleAimStateSnapshot _currAuthState;
        private TrackedVehicleAimStateSnapshot _lastPresentedState;
        private double _lastAuthTickTime;
        private bool _hasAuthPose;
        private bool _hasAutoOverride;
        private bool _serverCombatLockout;
        private System.Func<Collider, bool> _nonObstructingTargetFilter;
        private Vector2 _autoDrive;
        private bool _autoBrake;
        private bool _autoHasAim;
        private float _autoAimYaw;
        private float _autoAimPitch;

        // Telemetry counters (reset cleanly per measurement start).
        public int ServerTicksExecuted { get; private set; }
        public int PublishedSnapshotsCount { get; private set; }
        public int SentCommandsCount { get; private set; }
        public int ReceivedCommandsCount { get; private set; }
        public int ReceivedSnapshotsCount { get; private set; }
        public long AppTxBytes { get; private set; }
        public long AppRxBytes { get; private set; }
        public int AppTxMessages { get; private set; }
        public int AppRxMessages { get; private set; }

        public int RejectedCommandCount => _rejectedNet.Value;
        public int UnauthorizedCount => _unauthNet.Value;
        public int NonFiniteCount => _nonFiniteNet.Value;
        public int OutOfRangeCount => _outOfRangeNet.Value;
        public int StaleSequenceCount => _staleNet.Value;
        public int RateLimitedCount => _rateLimitNet.Value;

        public Transform TurretPivot => visualRig != null && visualRig.TurretPivot != null ? visualRig.TurretPivot : turretPivot;
        public Transform BarrelPivot => visualRig != null && visualRig.BarrelPivot != null ? visualRig.BarrelPivot : barrelPivot;
        public Transform MuzzlePoint => visualRig != null && visualRig.MuzzlePoint != null ? visualRig.MuzzlePoint : muzzlePoint;
        public Transform CameraTarget => cameraTarget != null ? cameraTarget : transform;
        public TrackedVehicleVisualRig VisualRig => visualRig;
        public TrackedVehicleAudioRig AudioRig => audioRig;
        public TrackedVehicleVfxRig VfxRig => vfxRig;
        public TrackedArticulatedVehicleSimulator Simulator => _simulator;
        public TrackedVehicleAimStateSnapshot AuthoritativeState => _simulator != null ? _simulator.CurrentState : _currAuthState;
        public TrackedVehicleAimStateSnapshot PresentedState => _lastPresentedState;
        public bool BarrelObstructed { get; private set; }
        public float BarrelObstructionDistanceM { get; private set; }
        public Vector3 ActualBarrelAimWorldPoint { get; private set; }
        public TrackedVehicleProfile VehicleProfile => vehicleProfile;
        public TurretAimProfile TurretProfile => turretProfile;
        public float SnapshotPublishRateHz => snapshotPublishRateHz;
        public float LastPresentationMs { get; private set; }

        public void SetNonObstructingTargetFilter(System.Func<Collider, bool> filter)
        {
            _nonObstructingTargetFilter = filter;
            if (_hasAuthPose) UpdateBarrelObstructionRay();
        }

        public void SetSnapshotPublishRateHz(float hz) => snapshotPublishRateHz = Mathf.Clamp(hz, 10f, 60f);

        public void SetServerCombatLockout(bool locked)
        {
            _serverCombatLockout = locked;
            if (locked && _simulator != null)
            {
                _pendingServerCommand = TrackedAimDriveCommand.NeutralKeepAim(_pendingServerCommand.Sequence);
            }
        }

        public void ResetAuthoritativePose(Vector3 groundBasePosition, float yawDegrees)
        {
            if (!IsServer || _simulator == null) return;
            _simulator.ResetState(groundBasePosition, yawDegrees, snapToStaticSag: true);
            _pendingServerCommand = TrackedAimDriveCommand.NeutralKeepAim(_pendingServerCommand.Sequence);
            _prevAuthState = _simulator.CurrentState;
            _currAuthState = _prevAuthState;
            _lastPresentedState = _currAuthState;
            _lastAuthTickTime = Time.realtimeSinceStartupAsDouble;
            _hasAuthPose = true;
            _tickPublishCounter = 0;
            PublishSnapshotNow();
            ApplyCoherentVisualState(in _currAuthState, 0f);
        }

        public void SetAutoDriveAndAim(bool active, Vector2 move, bool brake, bool hasAim, float aimYawWorldDeg, float aimPitchWorldDeg)
        {
            _hasAutoOverride = active;
            _autoDrive = move;
            _autoBrake = brake;
            _autoHasAim = hasAim;
            _autoAimYaw = aimYawWorldDeg;
            _autoAimPitch = aimPitchWorldDeg;
        }

        public void ResetTelemetryCounters()
        {
            ServerTicksExecuted = 0;
            PublishedSnapshotsCount = 0;
            SentCommandsCount = 0;
            ReceivedCommandsCount = 0;
            ReceivedSnapshotsCount = 0;
            AppTxBytes = 0;
            AppRxBytes = 0;
            AppTxMessages = 0;
            AppRxMessages = 0;
        }

        public VehicleFootprint GetAuthoritativeFootprint()
        {
            if (_simulator != null)
            {
                return _simulator.GetFootprint(NetworkObjectId);
            }
            return VehicleFootprint.FromPose(NetworkObjectId, _currAuthState.Position, _currAuthState.YawDegrees, vehicleProfile.ToFootprintConfig());
        }

        public void ConfigurePrefabReferences(
            Transform hull,
            Transform turret,
            Transform barrel,
            Transform muzzle,
            Transform camTarget,
            Transform[] wheels,
            Renderer[] toTint,
            LayerMask ground,
            LayerMask obstacle)
        {
            visualHull = hull;
            turretPivot = turret;
            barrelPivot = barrel;
            muzzlePoint = muzzle;
            cameraTarget = camTarget;
            wheelVisuals = wheels;
            tintRenderers = toTint;
            groundMask = ground;
            obstacleMask = obstacle;
        }

        public void ConfigureAbramsPrefab(
            TrackedVehicleVisualRig rig,
            Transform camTarget,
            TrackedVehicleProfile simProfile,
            TurretAimProfile aimProfile,
            LayerMask ground,
            LayerMask obstacle)
        {
            visualRig = rig;
            visualHull = rig != null ? rig.VisualHull : null;
            turretPivot = rig != null ? rig.TurretPivot : null;
            barrelPivot = rig != null ? rig.BarrelPivot : null;
            muzzlePoint = rig != null ? rig.MuzzlePoint : null;
            wheelVisuals = rig != null ? rig.RoadWheels : null;
            cameraTarget = camTarget;
            vehicleProfile = simProfile;
            turretProfile = aimProfile;
            groundMask = ground;
            obstacleMask = obstacle;
            if (rig != null && rig.VisualProfile != null)
            {
                localHullColor = rig.VisualProfile.defaultAccentColor;
                remoteHullColor = rig.VisualProfile.remoteAccentColor;
                secondaryRemoteHullColor = rig.VisualProfile.secondaryRemoteAccentColor;
            }
        }

        public void SetPeerColorIndex(int colorSlot)
        {
            // 0 = local (olive), 1 = remote primary (slate-blue), 2+ = remote secondary (muted-amber).
            Color c = colorSlot == 0 ? localHullColor : (colorSlot == 1 ? remoteHullColor : secondaryRemoteHullColor);
            if (visualRig != null)
            {
                visualRig.SetPeerAccentColor(c);
                return;
            }
            if (tintRenderers == null || tintRenderers.Length == 0) return;
            if (_colorBlock == null) _colorBlock = new MaterialPropertyBlock();
            _colorBlock.SetColor(BaseColorId, c);
            _colorBlock.SetColor(ColorId, c);
            for (int i = 0; i < tintRenderers.Length; i++)
            {
                if (tintRenderers[i] != null) tintRenderers[i].SetPropertyBlock(_colorBlock);
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (visualRig != null && visualRig.VisualProfile != null && vehicleProfile != null)
            {
                if (!visualRig.VisualProfile.IsCompatibleWith(vehicleProfile, out string compatErr))
                {
                    Debug.LogError($"[TrackedNetworkVehicleAuthority] Incompatible visual/simulation profile on {name}: {compatErr}");
                }
            }
            CacheWheelBasePos();
            _selfColliders = GetComponentsInChildren<Collider>(true);
            _sessionController = FindAnyObjectByType<TrackedNetworkSessionController>();
            _replicatedState.OnValueChanged += HandleReplicatedStateChanged;
            _interpolator.Reset();
            _hasAuthPose = false;

            if (IsServer)
            {
                if (vehicleProfile == null) vehicleProfile = new TrackedVehicleProfile();
                if (vehicleProfile.surfaceTraction == null) vehicleProfile.surfaceTraction = new SurfaceTractionTable();
                if (turretProfile == null) turretProfile = new TurretAimProfile();
                Terrain activeTerrain = Terrain.activeTerrain;
                _probe = new UnityTrackedEnvironmentProbe(groundMask, obstacleMask, _selfColliders, activeTerrain);
                _simulator = new TrackedArticulatedVehicleSimulator(vehicleProfile, turretProfile, _probe);
                _validator = new TrackedVehicleCommandValidator(maxCommandsPerSecond, staleInputTimeoutSeconds);
                _validator.Reset();
                _simulator.ResetState(transform.position, transform.eulerAngles.y, snapToStaticSag: true);
                _pendingServerCommand = TrackedAimDriveCommand.NeutralKeepAim(0);
                _prevAuthState = _simulator.CurrentState;
                _currAuthState = _prevAuthState;
                _lastPresentedState = _currAuthState;
                _lastAuthTickTime = Time.realtimeSinceStartupAsDouble;
                _hasAuthPose = true;
                _tickPublishCounter = 0;
                PublishSnapshotNow();
                ApplyCoherentVisualState(in _currAuthState, 0f);
                if (_sessionController != null) _sessionController.RegisterVehicle(this);
            }
            else
            {
                if (_sessionController != null) _sessionController.RegisterVehicle(this);
                if (_replicatedState.Value.IsValidState)
                {
                    TrackedVehicleAimStateSnapshot s = _replicatedState.Value.ToSnapshot();
                    _interpolator.Push(in s, Time.realtimeSinceStartupAsDouble);
                    _currAuthState = s;
                    _lastPresentedState = s;
                    _hasAuthPose = true;
                    ApplyCoherentVisualState(in s, 0f);
                }
            }

            if (audioRig == null && visualRig != null) audioRig = visualRig.GetComponent<TrackedVehicleAudioRig>();
            if (vfxRig == null && visualRig != null) vfxRig = visualRig.GetComponent<TrackedVehicleVfxRig>();
            if (audioRig != null) audioRig.Initialize(isLocalVehicle: IsOwner);
            if (vfxRig != null) vfxRig.Initialize();
            if (IsOwner)
            {
                _localInputReader = FindAnyObjectByType<PlayerInputReader>();
                _localAimCamera = FindAnyObjectByType<TrackedAimCameraController>();
                if (_localAimCamera != null)
                {
                    _localAimCamera.BindVehicle(CameraTarget, turretPivot, transform);
                }
                SetPeerColorIndex(0);
            }
            else
            {
                SetPeerColorIndex(OwnerClientId % 2 == 1 ? 1 : 2);
            }
        }

        public override void OnNetworkDespawn()
        {
            _replicatedState.OnValueChanged -= HandleReplicatedStateChanged;
            if (_sessionController != null) _sessionController.UnregisterVehicle(this);
            if (IsOwner && _localAimCamera != null)
            {
                _localAimCamera.ClearTarget();
            }
            if (audioRig != null) audioRig.StopAllAudio();
            if (vfxRig != null) vfxRig.ClearAll();
            _interpolator.Reset();
            if (_validator != null) _validator.Reset();
            base.OnNetworkDespawn();
        }

        private void CacheWheelBasePos()
        {
            _wheelBaseLocalPos = new Vector3[TrackedVehicleProfile.TotalWheelCount];
            _wheelSpinRadians = new float[TrackedVehicleProfile.TotalWheelCount];
            if (wheelVisuals == null) return;
            for (int i = 0; i < wheelVisuals.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
            {
                if (wheelVisuals[i] != null) _wheelBaseLocalPos[i] = wheelVisuals[i].localPosition;
            }
        }

        private void HandleReplicatedStateChanged(TrackedVehicleStateNet previous, TrackedVehicleStateNet current)
        {
            if (IsServer || !current.IsValidState) return;
            ReceivedSnapshotsCount++;
            AppRxMessages++;
            AppRxBytes += TrackedVehicleStateNet.SerializedByteSize;
            TrackedVehicleAimStateSnapshot s = current.ToSnapshot();
            _interpolator.Push(in s, Time.realtimeSinceStartupAsDouble);
            _currAuthState = s;
            _hasAuthPose = true;
        }

        /// <summary>
        /// Called strictly once per 60 Hz NetworkTickSystem.Tick by TrackedNetworkSessionController
        /// in ascending NetworkObjectId order. Never called from FixedUpdate.
        /// </summary>
        public void StepServerTick(float fixedDeltaTime, IReadOnlyList<VehicleFootprint> sharedFootprints)
        {
            StepServerTick(fixedDeltaTime, sharedFootprints, publishImmediately: true);
        }

        public void StepServerTick(float fixedDeltaTime, IReadOnlyList<VehicleFootprint> sharedFootprints, bool publishImmediately)
        {
            if (!IsServer || _simulator == null) return;

            double now = Time.realtimeSinceStartupAsDouble;
            TrackedAimDriveCommand cmdToRun = _serverCombatLockout
                ? new TrackedAimDriveCommand(_pendingServerCommand.Sequence, 0f, 0f, serviceBrake: true, hasAimTarget: false, 0f, 0f)
                : (_validator != null && _validator.IsInputStale(now)
                    ? TrackedAimDriveCommand.NeutralKeepAim(_pendingServerCommand.Sequence)
                    : _pendingServerCommand);

            _prevAuthState = _simulator.CurrentState;
            _currAuthState = _simulator.Step(in cmdToRun, fixedDeltaTime, NetworkObjectId, sharedFootprints);
            _lastAuthTickTime = now;
            ServerTicksExecuted++;

            if (publishImmediately)
            {
                FinalizeAndPublishServerTick();
            }
        }

        public void FinalizeAndPublishServerTick()
        {
            if (!IsServer || _simulator == null) return;
            bool forcePublish = _simulator.Vehicle.HasPendingDynamicContactImpulse;
            if (forcePublish) _simulator.Vehicle.ClearPendingDynamicContactFlag();
            _currAuthState = _simulator.CurrentState;

            int publishInterval = Mathf.Max(1, Mathf.RoundToInt(60f / Mathf.Clamp(snapshotPublishRateHz, 10f, 60f)));
            _tickPublishCounter++;
            if (forcePublish || _tickPublishCounter >= publishInterval)
            {
                _tickPublishCounter = 0;
                PublishSnapshotNow();
            }
        }

        public TrackedVehicleSimulator AuthoritativeVehicleSimulator => _simulator != null ? _simulator.Vehicle : null;
        public bool IsServerCombatLockout => _serverCombatLockout;

        private void PublishSnapshotNow()
        {
            if (!IsServer) return;
            if (!TrackedVehicleStateNet.TryFromSnapshot(in _currAuthState, out TrackedVehicleStateNet dto))
            {
                return;
            }

            _replicatedState.Value = dto;
            PublishedSnapshotsCount++;
            int remoteClients = NetworkManager != null ? Mathf.Max(0, NetworkManager.ConnectedClientsIds.Count - 1) : 0;
            if (remoteClients > 0)
            {
                AppTxMessages += remoteClients;
                AppTxBytes += (long)TrackedVehicleStateNet.SerializedByteSize * remoteClients;
            }
        }

        public bool ProcessServerCommandNet(ulong senderClientId, in TrackedVehicleCommandNet cmdNet, out CommandRejectReason reason)
        {
            if (!IsServer || _validator == null)
            {
                reason = CommandRejectReason.UnauthorizedOwner;
                return false;
            }

            if (cmdNet.HasReservedFlags)
            {
                ReceivedCommandsCount++;
                _validator.RejectReservedFlags(senderClientId, OwnerClientId, out reason);
                SyncRejectionNetworkVariables();
                return false;
            }

            TrackedAimDriveCommand cmd = cmdNet.ToCommand();
            return ProcessServerCommand(senderClientId, in cmd, out reason);
        }

        public bool ProcessServerCommand(ulong senderClientId, in TrackedAimDriveCommand rawCommand, out CommandRejectReason reason)
        {
            if (!IsServer || _validator == null)
            {
                reason = CommandRejectReason.UnauthorizedOwner;
                return false;
            }

            ReceivedCommandsCount++;
            bool ok = _validator.Validate(senderClientId, OwnerClientId, in rawCommand, Time.realtimeSinceStartupAsDouble, out TrackedAimDriveCommand validCmd, out reason);
            if (!ok)
            {
                SyncRejectionNetworkVariables();
                return false;
            }

            _pendingServerCommand = validCmd;
            return true;
        }

        private void SyncRejectionNetworkVariables()
        {
            _rejectedNet.Value = _validator.RejectedCount;
            _unauthNet.Value = _validator.UnauthorizedCount;
            _nonFiniteNet.Value = _validator.NonFiniteCount;
            _outOfRangeNet.Value = _validator.OutOfRangeCount;
            _staleNet.Value = _validator.StaleSequenceCount;
            _rateLimitNet.Value = _validator.RateLimitedCount;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone, Delivery = RpcDelivery.Unreliable)]
        private void SubmitCommandServerRpc(TrackedVehicleCommandNet cmdNet, RpcParams rpcParams = default)
        {
            AppRxMessages++;
            AppRxBytes += TrackedVehicleCommandNet.SerializedByteSize;
            ProcessServerCommandNet(rpcParams.Receive.SenderClientId, in cmdNet, out _);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// Development-only & loopback-restricted RPC injection path for verifying unauthorized,
        /// non-finite, out-of-range, reserved-flag, stale, and rate-limited commands through real transport.
        /// Compiled completely out of non-development release players.
        /// </summary>
        public void SubmitRawCommandForTest(in TrackedAimDriveCommand rawCommand, bool isLoopback)
        {
            if (!isLoopback || !IsSpawned) return;
            SubmitCommandServerRpc(TrackedVehicleCommandNet.FromCommand(in rawCommand));
        }

        public void SubmitRawCommandNetForTest(in TrackedVehicleCommandNet rawCommandNet, bool isLoopback)
        {
            if (!isLoopback || !IsSpawned) return;
            SubmitCommandServerRpc(rawCommandNet);
        }
#endif

        private void Update()
        {
            if (!IsSpawned) return;

            // 1. Local owner reads input and transmits unreliable commands at 30 Hz (repeating neutral when idle/paused).
            if (audioRig == null && visualRig != null) audioRig = visualRig.GetComponent<TrackedVehicleAudioRig>();
            if (vfxRig == null && visualRig != null) vfxRig = visualRig.GetComponent<TrackedVehicleVfxRig>();
            if (audioRig != null) audioRig.Initialize(isLocalVehicle: IsOwner);
            if (vfxRig != null) vfxRig.Initialize();
            if (IsOwner)
            {
                float sendInterval = 1f / Mathf.Clamp(clientCommandRateHz, 10f, 60f);
                _commandSendAccum += Time.unscaledDeltaTime;
                if (_commandSendAccum >= sendInterval)
                {
                    _commandSendAccum -= sendInterval;
                    TrackedAimDriveCommand cmd = BuildLocalOwnerCommand();
                    SentCommandsCount++;
                    if (IsServer)
                    {
                        ProcessServerCommand(NetworkManager.LocalClientId, in cmd, out _);
                    }
                    else
                    {
                        AppTxMessages++;
                        AppTxBytes += TrackedVehicleCommandNet.SerializedByteSize;
                        SubmitCommandServerRpc(TrackedVehicleCommandNet.FromCommand(in cmd));
                    }
                }
            }

            // 2. Coherent presentation interpolation (single timestamp across hull, wheels, turret, barrel).
            if (!_hasAuthPose) return;

            TrackedVehicleAimStateSnapshot present;
            if (IsServer)
            {
                double fixedDt = vehicleProfile.FixedDeltaTime;
                float alpha = fixedDt > 0.0001 ? Mathf.Clamp01((float)((Time.realtimeSinceStartupAsDouble - _lastAuthTickTime) / fixedDt)) : 1f;
                present = _prevAuthState.IsValid
                    ? TrackedSnapshotInterpolator.LerpCoherent(in _prevAuthState, in _currAuthState, alpha)
                    : _currAuthState;
            }
            else
            {
                double renderTime = Time.realtimeSinceStartupAsDouble - remoteInterpolationDelaySeconds;
                if (!_interpolator.Evaluate(renderTime, out present))
                {
                    present = _currAuthState;
                }
            }

            _lastPresentedState = present;
            _presWatch.Restart();
            ApplyCoherentVisualState(in present, Time.unscaledDeltaTime);
            _presWatch.Stop();
            LastPresentationMs = (float)_presWatch.Elapsed.TotalMilliseconds;
        }

        private TrackedAimDriveCommand BuildLocalOwnerCommand()
        {
            _localCommandSequence++;
            if (_hasAutoOverride)
            {
                return new TrackedAimDriveCommand(_localCommandSequence, _autoDrive.y, _autoDrive.x, _autoBrake, _autoHasAim, _autoAimYaw, _autoAimPitch);
            }

            bool active = _localInputReader == null || _localInputReader.IsInputActive;
            if (!active)
            {
                return TrackedAimDriveCommand.NeutralKeepAim(_localCommandSequence);
            }

            Vector2 move = _localInputReader != null ? _localInputReader.Move : Vector2.zero;
            bool brake = Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
            bool hasAim = _localAimCamera != null;
            float aimYaw = 0f;
            float aimPitch = 0f;
            if (hasAim)
            {
                Transform pivotRef = BarrelPivot != null ? BarrelPivot : (TurretPivot != null ? TurretPivot : transform);
                _localAimCamera.ResolveTurretAimAngles(pivotRef.position, out aimYaw, out aimPitch);
            }
            return new TrackedAimDriveCommand(_localCommandSequence, move.y, move.x, brake, hasAim, aimYaw, aimPitch);
        }

        private void ApplyCoherentVisualState(in TrackedVehicleAimStateSnapshot s, float dt)
        {
            transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f));

            if (visualRig != null)
            {
                visualRig.ApplyState(in s, dt, immediate: dt <= 0f || s.Vehicle.RecoveredThisTick);
                if (audioRig != null) audioRig.ApplyState(in s, dt, isLocal: IsOwner, suppressEvents: dt <= 0f || s.Vehicle.RecoveredThisTick);
                if (vfxRig != null) vfxRig.ApplyState(in s, dt, suppressEvents: dt <= 0f || s.Vehicle.RecoveredThisTick);
            }
            else
            {
                if (visualHull != null) visualHull.localRotation = Quaternion.Euler(s.PitchDegrees, 0f, s.RollDegrees);
                if (turretPivot != null) turretPivot.localRotation = Quaternion.Euler(0f, s.Turret.TurretYawLocalDeg, 0f);
                if (barrelPivot != null) barrelPivot.localRotation = Quaternion.Euler(-s.Turret.BarrelPitchLocalDeg, 0f, 0f);

                if (wheelVisuals != null && _wheelBaseLocalPos != null)
                {
                    float radius = Mathf.Max(0.1f, vehicleProfile.wheelRadiusM);
                    float sag = vehicleProfile.staticSagTargetM;
                    for (int i = 0; i < wheelVisuals.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                    {
                        Transform w = wheelVisuals[i];
                        if (w == null) continue;
                        float comp = s.Vehicle.Wheels.GetCompression(i);
                        Vector3 p = _wheelBaseLocalPos[i];
                        p.y += comp - sag;
                        w.localPosition = p;
                        float trackSpd = i < TrackedVehicleProfile.WheelsPerSideConstant ? s.Vehicle.LeftTrackSpeedMps : s.Vehicle.RightTrackSpeedMps;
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
                cameraTarget.SetPositionAndRotation(s.Position + Vector3.up * camHeight, Quaternion.Euler(0f, s.YawDegrees, 0f));
            }

            if (audioRig == null && visualRig != null) audioRig = visualRig.GetComponent<TrackedVehicleAudioRig>();
            if (vfxRig == null && visualRig != null) vfxRig = visualRig.GetComponent<TrackedVehicleVfxRig>();
            if (audioRig != null) audioRig.Initialize(isLocalVehicle: IsOwner);
            if (vfxRig != null) vfxRig.Initialize();
            if (IsOwner)
            {
                UpdateBarrelObstructionRay();
            }
        }

        private void UpdateBarrelObstructionRay()
        {
            Transform muzzle = muzzlePoint != null ? muzzlePoint : barrelPivot;
            if (muzzle == null) return;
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
                if (h.distance < bestDist) { bestDist = h.distance; bestCollider = h.collider; hit = true; }
            }
            bool isValidTarget = bestCollider != null && _nonObstructingTargetFilter != null && _nonObstructingTargetFilter(bestCollider);
            bool isTerrainGround = bestCollider != null && bestCollider.gameObject.layer == 8;
            BarrelObstructionDistanceM = bestDist;
            // Match offline TrackedArticulatedVehicleAdapter: valid shootable targets and flat ground
            // beyond the muzzle must never trigger false close-range BLOCKED/orange reticle state.
            BarrelObstructed = hit && bestDist < 25f && !isValidTarget && (!isTerrainGround || _nonObstructingTargetFilter == null);
            ActualBarrelAimWorldPoint = origin + dir * bestDist;
        }

        private bool IsSelfCollider(Collider col)
        {
            if (_selfColliders == null) return false;
            for (int i = 0; i < _selfColliders.Length; i++) if (_selfColliders[i] == col) return true;
            return false;
        }
    }
}
