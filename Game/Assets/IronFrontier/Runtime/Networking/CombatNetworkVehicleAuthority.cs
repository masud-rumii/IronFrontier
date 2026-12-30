using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using Unity.Netcode;
using UnityEngine;

namespace IronFrontier.Networking
{
    /// <summary>
    /// Composed server-authoritative combat component paired with TrackedNetworkVehicleAuthority
    /// inside CombatNetworkTest.unity (IF-011 / v0.20).
    /// Zero modifications to frozen 21 B / 61 B vehicle DTOs. Clients transmit intent only via
    /// unreliable 10 B CombatFireIntentNet with 6-tick redundant FirePressId echoes.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    [RequireComponent(typeof(TrackedNetworkVehicleAuthority))]
    public sealed class CombatNetworkVehicleAuthority : NetworkBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly Color NeutralizedTint = new Color(0.24f, 0.25f, 0.27f, 1f);

        private readonly NetworkVariable<uint> _combatEntityIdNet = new NetworkVariable<uint>(
            0u, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<byte> _teamIdNet = new NetworkVariable<byte>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<byte> _lifecycleStateNet = new NetworkVariable<byte>(
            (byte)VehicleLifecycleState.Active, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<uint> _lifecycleGenNet = new NetworkVariable<uint>(
            1u, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        private readonly NetworkVariable<float> _respawnRemNet = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly CombatFireIntentValidator _serverValidator = new CombatFireIntentValidator();
        private readonly CombatInputRedundancyTracker _clientRedundancy = new CombatInputRedundancyTracker();
        private readonly VehicleLifecycleStateMachine _lifecycle = new VehicleLifecycleStateMachine();

        private TrackedNetworkVehicleAuthority _vehicleAuthority;
        private CombatNetworkSessionController _session;
        private PlayerInputReader _localInput;
        private WeaponFiringSimulator _serverWeaponSim;
        private EntityHealthSimulator _serverHealthSim;
        private MaterialPropertyBlock _neutralizedMpb;
        private MeshRenderer[] _hullTintRenderers;
        private bool _visualNeutralizedApplied;

        private bool _pendingFireHeld;
        private bool _pendingFreshPress;
        private bool _hasServerIntent;
        private uint _lastAppliedTick;
        private bool _hasAppliedHealthState;
        private uint _localResetEpoch;
        private float _clientSendAccum;
        private ushort _clientTickHint;
        private bool _wasInputActive;
        private bool _wasFireHeld;
        private bool _autoTestFireOverride;
        private bool _autoTestFireHeld;
        private int _cliDropEveryN;
        private int _cliSendCounter;
        private int _cliBurstDropRemaining;
        private int _cliDroppedIntentCount;

        // Client display-only synchronized state (never authoritative for damage/firing).
        public uint CombatEntityId => _combatEntityIdNet.Value;
        public byte TeamId => _teamIdNet.Value;
        public VehicleLifecycleStateMachine Lifecycle => _lifecycle;
        public VehicleLifecycleState DisplayLifecycleState => IsServer ? _lifecycle.State : (VehicleLifecycleState)_lifecycleStateNet.Value;
        public uint DisplayLifecycleGeneration => IsServer ? _lifecycle.Generation : _lifecycleGenNet.Value;
        public float DisplayRespawnRemainingSec => IsServer ? _lifecycle.RespawnRemainingSeconds : _respawnRemNet.Value;
        public bool IsDisplayDestroyedOrRespawning =>
            DisplayLifecycleState == VehicleLifecycleState.Destroyed || DisplayLifecycleState == VehicleLifecycleState.Respawning;
        public int DisplayCurrentHp { get; private set; } = DamageProfile.DefaultVehicleMaxHealth;
        public int DisplayMaxHp { get; private set; } = DamageProfile.DefaultVehicleMaxHealth;
        public float DisplayHealth01 => DisplayMaxHp > 0 ? Mathf.Clamp01((float)DisplayCurrentHp / DisplayMaxHp) : 0f;
        public EntityHealthStatus DisplayHealthStatus { get; private set; } = EntityHealthStatus.Alive;
        public bool IsDisplayNeutralized => DisplayHealthStatus == EntityHealthStatus.Neutralized;
        public ReloadState DisplayReloadState { get; private set; } = ReloadState.Ready;
        public float DisplayReloadRemainingSec { get; private set; }
        public float DisplayReloadDurationSec { get; private set; } = 2.4f;
        public float DisplayReloadProgress01 => DisplayReloadDurationSec > 0.001f
            ? (DisplayReloadState == ReloadState.Ready ? 1f : Mathf.Clamp01(1f - DisplayReloadRemainingSec / DisplayReloadDurationSec))
            : 1f;

        public TrackedNetworkVehicleAuthority VehicleAuthority => _vehicleAuthority;
        public WeaponFiringSimulator ServerWeaponSim => _serverWeaponSim;
        public EntityHealthSimulator ServerHealthSim => _serverHealthSim;
        public CombatFireIntentValidator ServerValidator => _serverValidator;
        public bool IsServerNeutralized => _serverHealthSim != null && _serverHealthSim.IsNeutralized;
        public int ClientDroppedIntentsCount => _cliDroppedIntentCount;

        // Per-vehicle telemetry (app payload bytes only).
        public long ClientTxBytes { get; private set; }
        public int ClientTxMessages { get; private set; }
        public long ServerRxBytes { get; private set; }
        public int ServerRxMessages { get; private set; }
        public int ServerShotsFired { get; private set; }
        public int ServerHitsScored { get; private set; }
        public int ServerDamageDealt { get; private set; }
        public int ServerUnauthorizedCount { get; private set; }
        public int ServerNotReadyOrDisabledCount { get; private set; }
        public int ServerBarrelObstructedCount { get; private set; }
        public int ServerPoolExhaustedCount { get; private set; }
        public int ClientDuplicateHitCount { get; private set; }
        public int ClientPopupCount { get; private set; }
        public int ClientLastDamageReceived { get; private set; }
        public float ClientDamageReceivedTimer { get; private set; }
        public float ClientDamagePopupTimer { get; private set; }
        public float ClientHitMarkerTimer { get; private set; }
        public int ClientLastDamageDealt { get; private set; }
        public int ClientConfirmedShots { get; private set; }
        public int ClientConfirmedHits { get; private set; }
        // Meaningful health consistency tracking (FIX-013-02).
        private bool _hasExpectedReliableHp;
        private int _expectedReliableHp;
        public int HealthSamplesCompared { get; private set; }
        public int HealthDesyncEvents { get; private set; }
        public int HealthTransientDelays { get; private set; }
        public void InjectHealthDesyncForTest(int wrongDisplayHp)
        {
            DisplayCurrentHp = wrongDisplayHp;
            VerifyHealthConsistency(isReliableAnchor: true);
        }
        public void VerifyHealthConsistency(bool isReliableAnchor = false)
        {
            if (IsServer && _serverHealthSim != null)
            {
                HealthSamplesCompared++;
                if (DisplayCurrentHp != _serverHealthSim.CurrentHp)
                {
                    if (isReliableAnchor) HealthDesyncEvents++;
                    else HealthTransientDelays++;
                }
            }
            else if (_hasExpectedReliableHp)
            {
                HealthSamplesCompared++;
                if (DisplayCurrentHp != _expectedReliableHp)
                {
                    if (isReliableAnchor) HealthDesyncEvents++;
                    else HealthTransientDelays++;
                }
            }
        }

        public void ConfigureLossInjection(int dropEveryN, int initialBurstDrop)
        {
            _cliDropEveryN = dropEveryN;
            _cliBurstDropRemaining = initialBurstDrop;
        }

        public void SetAutoFireOverride(bool active, bool pressNow, bool held)
        {
            _autoTestFireOverride = active;
            _autoTestFireHeld = held;
            if (pressNow) _clientRedundancy.OnFreshLocalPress();
        }

        public void TriggerOwnShotAck()
        {
            // Pending FirePressId clears ONLY on owning shooter's authoritative shot confirmation.
            _clientRedundancy.OnOwnShotAcknowledged();
        }

        public void NotifyClientShotConfirmed()
        {
            ClientConfirmedShots++;
        }

        public void NotifyClientDamageDealt(int amount)
        {
            ClientLastDamageDealt = amount;
            ClientDamagePopupTimer = 0.65f;
            ClientHitMarkerTimer = 0.28f;
            ClientPopupCount++;
            ClientConfirmedHits++;
        }

        public void NotifyClientDamageReceived(int amount)
        {
            ClientLastDamageReceived = amount;
            ClientDamageReceivedTimer = 0.45f;
        }

        public void ResetTelemetry()
        {
            ClientTxBytes = 0;
            ClientTxMessages = 0;
            ServerRxBytes = 0;
            ServerRxMessages = 0;
            ServerShotsFired = 0;
            ServerHitsScored = 0;
            ServerDamageDealt = 0;
            ServerUnauthorizedCount = 0;
            ServerNotReadyOrDisabledCount = 0;
            ServerBarrelObstructedCount = 0;
            ServerPoolExhaustedCount = 0;
            ClientDuplicateHitCount = 0;
            ClientPopupCount = 0;
            _cliDroppedIntentCount = 0;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            _vehicleAuthority = GetComponent<TrackedNetworkVehicleAuthority>();
            _session = CombatNetworkSessionController.ActiveInstance ?? FindAnyObjectByType<CombatNetworkSessionController>();
            _localInput = FindAnyObjectByType<PlayerInputReader>();
            _serverValidator.Reset();
            _clientRedundancy.Reset();
            _hasAppliedHealthState = false;
            _lastAppliedTick = 0;

            _combatEntityIdNet.OnValueChanged += HandleEntityIdChanged;
            if (_vehicleAuthority != null && _session != null)
            {
                _vehicleAuthority.SetNonObstructingTargetFilter(_session.IsNonObstructingCombatCollider);
            }
            CacheHullTintRenderers();
            _visualNeutralizedApplied = false;
            if (IsServer && _session != null)
            {
                _session.AssignAndRegisterVehicle(this, out uint entityId, out byte teamId);
                _combatEntityIdNet.Value = entityId;
                _teamIdNet.Value = teamId;
                _lifecycle.SetPolicy(_session.ActiveRespawnPolicy);
                _lifecycle.ForceResetActive();
                SyncLifecycleNetworkVars();
                _serverWeaponSim = new WeaponFiringSimulator(_session.WeaponConfig);
                _serverHealthSim = new EntityHealthSimulator(entityId, teamId, EntityCombatRole.Vehicle, _session.DamageConfig.vehicleMaxHealth);
                DisplayMaxHp = _serverHealthSim.MaxHp;
                DisplayCurrentHp = _serverHealthSim.CurrentHp;
                DisplayHealthStatus = EntityHealthStatus.Alive;
                DisplayReloadState = ReloadState.Ready;
                DisplayReloadRemainingSec = 0f;
                DisplayReloadDurationSec = _session.WeaponConfig.cooldownSeconds;
            }
            else if (_session != null)
            {
                // Late-join / reconnect: adopt exact current lifecycle state without replaying expired destruction VFX.
                _lifecycle.ApplySynchronizedState(
                    (VehicleLifecycleState)_lifecycleStateNet.Value,
                    _lifecycleGenNet.Value,
                    _respawnRemNet.Value,
                    markDestructionAlreadyPlayed: true);
                if (IsDisplayDestroyedOrRespawning) ApplyNeutralizedVisual(true);
                _session.RegisterClientVehicle(this);
            }
        }

        private void HandleEntityIdChanged(uint previousId, uint newId)
        {
            if (newId != 0 && _session != null)
            {
                _session.RegisterClientVehicle(this);
            }
        }

        public override void OnNetworkDespawn()
        {
            _combatEntityIdNet.OnValueChanged -= HandleEntityIdChanged;
            if (_session != null)
            {
                _session.UnregisterVehicle(this);
            }
            if (_vehicleAuthority != null)
            {
                _vehicleAuthority.SetNonObstructingTargetFilter(null);
                _vehicleAuthority.SetServerCombatLockout(false);
            }
            ApplyNeutralizedVisual(false);
            _clientRedundancy.Reset();
            _serverValidator.Reset();
            base.OnNetworkDespawn();
        }

        public void ResetForArenaEpoch(uint newEpoch)
        {
            _localResetEpoch = newEpoch;
            _clientRedundancy.Reset();
            _serverValidator.Reset();
            _pendingFireHeld = false;
            _pendingFreshPress = false;
            _hasServerIntent = false;
            _lastAppliedTick = 0;
            _hasAppliedHealthState = false;
            ClientDamagePopupTimer = 0f;
            ClientDamageReceivedTimer = 0f;
            ClientHitMarkerTimer = 0f;
            ClientLastDamageDealt = 0;
            ClientLastDamageReceived = 0;
            ClientConfirmedShots = 0;
            ClientConfirmedHits = 0;

            if (IsServer && _serverHealthSim != null && _serverWeaponSim != null)
            {
                _serverHealthSim.Reset();
                _serverWeaponSim.Reset();
                _lifecycle.ForceResetActive();
                SyncLifecycleNetworkVars();
                if (_vehicleAuthority != null) _vehicleAuthority.SetServerCombatLockout(false);
            }
            else
            {
                _lifecycle.ForceResetActive();
            }
            DisplayHealthStatus = EntityHealthStatus.Alive;
            DisplayCurrentHp = DisplayMaxHp;
            DisplayReloadState = ReloadState.Ready;
            DisplayReloadRemainingSec = 0f;
            _hasExpectedReliableHp = false;
            ApplyNeutralizedVisual(false);
        }

        public bool TryConsumeServerCombatStep(float fixedDt, double nowSec, out bool wantsFire, out bool isFreshPress)
        {
            wantsFire = false;
            isFreshPress = false;
            if (!IsServer || _serverWeaponSim == null || _serverHealthSim == null) return false;

            if (_serverHealthSim.IsNeutralized)
            {
                _serverWeaponSim.SetDisabled(true);
                if (_vehicleAuthority != null) _vehicleAuthority.SetServerCombatLockout(true);
                _pendingFreshPress = false;
                _pendingFireHeld = false;
                return false;
            }

            _serverWeaponSim.StepCooldown(fixedDt);
            if (_serverValidator.IsHeldTimedOut(nowSec))
            {
                _pendingFireHeld = false;
            }

            if (!_hasServerIntent) return false;
            isFreshPress = _pendingFreshPress;
            bool held = _pendingFireHeld;
            _pendingFreshPress = false;
            wantsFire = isFreshPress || (_session != null && _session.WeaponConfig.allowHeldAutoFire && held);
            return wantsFire;
        }

        public void RecordServerShot() => ServerShotsFired++;
        public void RecordServerHit(int appliedDamage) { ServerHitsScored++; ServerDamageDealt += appliedDamage; }
        public void RecordServerFireReject(FireRejectReason reason)
        {
            if (reason == FireRejectReason.BarrelObstructed) ServerBarrelObstructedCount++;
            else if (reason == FireRejectReason.PoolExhausted) ServerPoolExhaustedCount++;
            else ServerNotReadyOrDisabledCount++;
        }

        public void ApplyServerNeutralizedLockout()
        {
            if (!IsServer) return;
            if (_serverWeaponSim != null) _serverWeaponSim.SetDisabled(true);
            if (_vehicleAuthority != null) _vehicleAuthority.SetServerCombatLockout(true);
        }

        public bool ServerOnZeroHealth(out bool enteredDestroyed, out uint destructionEventId)
        {
            enteredDestroyed = false;
            destructionEventId = 0u;
            if (!IsServer) return false;
            ApplyServerNeutralizedLockout();
            bool ok = _lifecycle.OnZeroHealth(out enteredDestroyed, out destructionEventId);
            SyncLifecycleNetworkVars();
            return ok;
        }

        public void ServerTickLifecycle(float fixedDt, out bool enteredDestroyed, out uint destructionEventId, out bool readyToRespawn)
        {
            enteredDestroyed = false;
            destructionEventId = 0u;
            readyToRespawn = false;
            if (!IsServer) return;
            _lifecycle.Step(fixedDt, out enteredDestroyed, out destructionEventId, out readyToRespawn);
            SyncLifecycleNetworkVars();
        }

        public void ServerCompleteRespawn(Vector3 groundBasePos, float yawDeg)
        {
            if (!IsServer) return;
            _lifecycle.CompleteRespawn();
            if (_serverHealthSim != null) _serverHealthSim.Reset();
            if (_serverWeaponSim != null)
            {
                _serverWeaponSim.Reset();
                _serverWeaponSim.SetDisabled(false);
            }
            _pendingFireHeld = false;
            _pendingFreshPress = false;
            _hasServerIntent = false;
            _serverValidator.Reset();
            _clientRedundancy.Reset();
            if (_vehicleAuthority != null)
            {
                _vehicleAuthority.SetServerCombatLockout(false);
                _vehicleAuthority.ResetAuthoritativePose(groundBasePos, yawDeg);
            }
            DisplayHealthStatus = EntityHealthStatus.Alive;
            DisplayCurrentHp = DisplayMaxHp;
            DisplayReloadState = ReloadState.Ready;
            DisplayReloadRemainingSec = 0f;
            _hasExpectedReliableHp = true;
            _expectedReliableHp = DisplayMaxHp;
            ApplyNeutralizedVisual(false);
            SyncLifecycleNetworkVars();
        }

        public bool ApplyClientDestructionPresentation(uint generation, uint eventId)
        {
            bool accepted = IsServer ? (generation == _lifecycle.Generation && eventId == _lifecycle.LastDestructionEventId) : _lifecycle.TryAcceptNetworkDestruction(generation, eventId);
            ApplyNeutralizedVisual(true);
            return accepted;
        }

        public void ApplyClientRespawnPresentation(uint newGeneration)
        {
            if (!IsServer && newGeneration > _lifecycle.Generation)
            {
                _lifecycle.ApplySynchronizedState(VehicleLifecycleState.Active, newGeneration, 0f, markDestructionAlreadyPlayed: false);
            }
            DisplayHealthStatus = EntityHealthStatus.Alive;
            DisplayCurrentHp = DisplayMaxHp;
            DisplayReloadState = ReloadState.Ready;
            DisplayReloadRemainingSec = 0f;
            _clientRedundancy.Reset();
            ApplyNeutralizedVisual(false);
        }

        private void SyncLifecycleNetworkVars()
        {
            if (!IsServer || !IsSpawned) return;
            byte st = (byte)_lifecycle.State;
            if (_lifecycleStateNet.Value != st) _lifecycleStateNet.Value = st;
            if (_lifecycleGenNet.Value != _lifecycle.Generation) _lifecycleGenNet.Value = _lifecycle.Generation;
            float rem = _lifecycle.RespawnRemainingSeconds;
            if (Mathf.Abs(_respawnRemNet.Value - rem) > 0.04f) _respawnRemNet.Value = rem;
        }

        public VehicleHealthSnapshotNet CaptureServerHealthSnapshot(uint serverTick, bool isBaseline)
        {
            int cur = _serverHealthSim != null ? _serverHealthSim.CurrentHp : 0;
            int max = _serverHealthSim != null ? _serverHealthSim.MaxHp : DamageProfile.DefaultVehicleMaxHealth;
            EntityHealthStatus status = _serverHealthSim != null ? _serverHealthSim.Status : EntityHealthStatus.Alive;
            ReloadState rState = _serverWeaponSim != null ? _serverWeaponSim.CurrentReloadState : ReloadState.Ready;
            ushort remMs = _serverWeaponSim != null ? (ushort)Mathf.Clamp(Mathf.RoundToInt(_serverWeaponSim.ReloadRemainingSeconds * 1000f), 0, 65535) : (ushort)0;
            ushort durMs = _serverWeaponSim != null ? (ushort)Mathf.Clamp(Mathf.RoundToInt(_serverWeaponSim.Profile.cooldownSeconds * 1000f), 0, 65535) : (ushort)2400;

            return new VehicleHealthSnapshotNet
            {
                ServerTick = serverTick,
                EntityId = CombatEntityId,
                CurrentHp = (ushort)Mathf.Clamp(cur, 0, ushort.MaxValue),
                MaxHp = (ushort)Mathf.Clamp(max, 1, ushort.MaxValue),
                ReloadRemainingMs = remMs,
                ReloadDurationMs = durMs,
                TeamId = TeamId,
                Role = (byte)EntityCombatRole.Vehicle,
                HealthStatus = (byte)status,
                ReloadStateAndFlags = VehicleHealthSnapshotNet.PackMeta(rState, isBaseline)
            };
        }

        public void ApplySnapshotOnClient(in VehicleHealthSnapshotNet snap, bool isReliable, uint epoch)
        {
            if (epoch < _localResetEpoch) return;
            if (snap.HasReservedFlags || snap.EntityId == 0) return;

            // Ordering rule:
            //   - Baseline applies ONLY when no prior state exists OR epoch advances.
            //   - Reliable snapshots always apply in FIFO arrival order (preserving same-tick changes).
            //   - Unreliable snapshots drop if ServerTick <= lastAppliedTick.
            if (snap.IsBaselineSync)
            {
                if (_hasAppliedHealthState && epoch == _localResetEpoch) return;
                _lastAppliedTick = snap.ServerTick;
            }
            else if (isReliable)
            {
                if (!_hasAppliedHealthState || CombatNetworkProtocol.IsNewerU32(snap.ServerTick, _lastAppliedTick))
                {
                    _lastAppliedTick = snap.ServerTick;
                }
            }
            else
            {
                if (_hasAppliedHealthState && !CombatNetworkProtocol.IsNewerU32(snap.ServerTick, _lastAppliedTick))
                {
                    return;
                }
                _lastAppliedTick = snap.ServerTick;
            }

            _hasAppliedHealthState = true;
            if (isReliable)
            {
                _hasExpectedReliableHp = true;
                _expectedReliableHp = snap.CurrentHp;
            }
            else if (_hasExpectedReliableHp && snap.CurrentHp != _expectedReliableHp)
            {
                // Transient unreliable update lagging behind/ahead of last reliable anchor — count separately.
                HealthTransientDelays++;
            }
            DisplayCurrentHp = snap.CurrentHp;
            DisplayMaxHp = Mathf.Max(1, snap.MaxHp);
            DisplayHealthStatus = (EntityHealthStatus)snap.HealthStatus;
            if (isReliable)
            {
                HealthSamplesCompared++;
                if (DisplayCurrentHp != _expectedReliableHp) HealthDesyncEvents++;
            }

            ReloadState incomingReload = snap.ReloadState;
            float serverRemSec = snap.ReloadRemainingMs * 0.001f;
            float serverDurSec = Mathf.Max(0.05f, snap.ReloadDurationMs * 0.001f);
            DisplayReloadDurationSec = serverDurSec;

            if (incomingReload != DisplayReloadState || Mathf.Abs(DisplayReloadRemainingSec - serverRemSec) > 0.12f)
            {
                DisplayReloadState = incomingReload;
                DisplayReloadRemainingSec = serverRemSec;
            }

            ApplyNeutralizedVisual(DisplayHealthStatus == EntityHealthStatus.Neutralized);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone, Delivery = RpcDelivery.Unreliable)]
        private void SubmitCombatIntentServerRpc(CombatFireIntentNet intent, RpcParams rpcParams = default)
        {
            ServerRxMessages++;
            ServerRxBytes += CombatFireIntentNet.SerializedByteSize;
            ProcessServerIntent(rpcParams.Receive.SenderClientId, in intent, Time.realtimeSinceStartupAsDouble);
        }

        public CombatIntentValidationResult ProcessServerIntent(ulong senderClientId, in CombatFireIntentNet intent, double nowSec)
        {
            if (!IsServer) return CombatIntentValidationResult.BadProtocol;
            if (senderClientId != OwnerClientId)
            {
                ServerUnauthorizedCount++;
                return CombatIntentValidationResult.BadProtocol;
            }

            CombatIntentValidationResult res = _serverValidator.Validate(in intent, nowSec, out bool isFreshPressAccepted);
            if (res == CombatIntentValidationResult.Accepted || res == CombatIntentValidationResult.AcceptedRedundantEcho)
            {
                _hasServerIntent = true;
                _pendingFireHeld = intent.FireHeld;
                if (isFreshPressAccepted) _pendingFreshPress = true;
            }

            if (_serverValidator.HardViolationCount > CombatNetworkProtocol.MaxHardViolationsPerWindow &&
                NetworkManager != null && senderClientId != NetworkManager.LocalClientId)
            {
                NetworkManager.DisconnectClient(senderClientId, "Sustained combat protocol abuse.");
            }
            return res;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public void SubmitRawIntentForTest(in CombatFireIntentNet rawIntent)
        {
            if (!IsSpawned) return;
            SubmitCombatIntentServerRpc(rawIntent);
        }
#endif

        private void Update()
        {
            if (!IsSpawned) return;

            float dt = Time.unscaledDeltaTime;
            if (ClientDamagePopupTimer > 0f) ClientDamagePopupTimer = Mathf.Max(0f, ClientDamagePopupTimer - dt);
            if (ClientDamageReceivedTimer > 0f) ClientDamageReceivedTimer = Mathf.Max(0f, ClientDamageReceivedTimer - dt);
            if (ClientHitMarkerTimer > 0f) ClientHitMarkerTimer = Mathf.Max(0f, ClientHitMarkerTimer - dt);

            // Smooth display-only reload countdown between server snapshots (never authorizes firing).
            if (DisplayReloadState == ReloadState.Reloading && DisplayReloadRemainingSec > 0f)
            {
                DisplayReloadRemainingSec = Mathf.Max(0f, DisplayReloadRemainingSec - dt);
            }

            if (!IsOwner) return;

            bool active;
            bool held;
            if (_autoTestFireOverride)
            {
                active = true;
                held = _autoTestFireHeld;
            }
            else
            {
                active = _localInput == null ? Application.isFocused : _localInput.IsInputActive;
                if (active && _localInput != null && _localInput.ConsumeFirePressed())
                {
                    _clientRedundancy.OnFreshLocalPress();
                }
                held = active && _localInput != null && _localInput.IsFireHeld;
            }

            // Clear pending click redundancy immediately on focus loss or button release.
            if (!active && _wasInputActive) _clientRedundancy.OnFocusLostOrReleased();
            if (!held && _wasFireHeld && !_clientRedundancy.HasPendingPress) _clientRedundancy.OnFocusLostOrReleased();
            _wasInputActive = active;
            _wasFireHeld = held;

            if (!active) return;

            // Send combat intent at 60 Hz during active press/hold echo window (idle otherwise -> 0 B/s idle!).
            _clientSendAccum += dt;
            const float interval = 1f / 60f;
            if (_clientSendAccum < interval) return;
            _clientSendAccum = 0f;

            if (!_clientRedundancy.HasPendingPress && !held) return;

            CombatFireIntentNet intent = _clientRedundancy.BuildNextIntent(held, ++_clientTickHint);
            if (_cliBurstDropRemaining > 0)
            {
                _cliBurstDropRemaining--;
                _cliDroppedIntentCount++;
                return;
            }
            if (_cliDropEveryN > 0 && (++_cliSendCounter % _cliDropEveryN) == 0)
            {
                _cliDroppedIntentCount++;
                return;
            }

            ClientTxMessages++;
            ClientTxBytes += CombatFireIntentNet.SerializedByteSize;
            SubmitCombatIntentServerRpc(intent);
        }

        private void CacheHullTintRenderers()
        {
            if (_vehicleAuthority == null || _vehicleAuthority.VisualRig == null)
            {
                _hullTintRenderers = null;
                return;
            }
            TrackedVehicleVisualRig rig = _vehicleAuthority.VisualRig;
            var allMeshes = rig.GetComponentsInChildren<MeshRenderer>(true);
            var list = new System.Collections.Generic.List<MeshRenderer>(allMeshes.Length);
            for (int i = 0; i < allMeshes.Length; i++)
            {
                MeshRenderer mr = allMeshes[i];
                if (mr == null) continue;
                // Exclude track & peer-accent renderers managed by TrackedVehicleVisualRig so
                // neutralizing never overwrites track UV scroll MPBs or peer-identification stripes.
                if (ContainsRenderer(rig.LeftTrackRenderers, mr) ||
                    ContainsRenderer(rig.RightTrackRenderers, mr) ||
                    ContainsRenderer(rig.PeerAccentRenderers, mr))
                {
                    continue;
                }
                list.Add(mr);
            }
            _hullTintRenderers = list.ToArray();
        }

        private static bool ContainsRenderer(Renderer[] arr, Renderer candidate)
        {
            if (arr == null || candidate == null) return false;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] == candidate) return true;
            }
            return false;
        }

        private void ApplyNeutralizedVisual(bool neutralized)
        {
            // Only mutate MPBs & lifecycle rigs when state actually transitions — zero per-snapshot
            // allocations and zero collateral writes to ParticleSystemRenderers, tracks, or peer stripes.
            if (neutralized == _visualNeutralizedApplied) return;
            _visualNeutralizedApplied = neutralized;

            if (_vehicleAuthority != null)
            {
                if (_vehicleAuthority.AudioRig != null) _vehicleAuthority.AudioRig.SetEnginePowered(!neutralized);
                if (_vehicleAuthority.VfxRig != null) _vehicleAuthority.VfxRig.SetEngineActive(!neutralized);
                if (neutralized && _vehicleAuthority.VisualRig != null) _vehicleAuthority.VisualRig.ResetBarrelRecoil();
                Debug.Log($"[CombatNet.Lifecycle] entity={CombatEntityId} neutralized={neutralized} enginePowered={!neutralized} exhaustActive={!neutralized}");
            }

            if (_hullTintRenderers == null) CacheHullTintRenderers();
            if (_hullTintRenderers == null) return;
            if (_neutralizedMpb == null) _neutralizedMpb = new MaterialPropertyBlock();
            for (int i = 0; i < _hullTintRenderers.Length; i++)
            {
                MeshRenderer r = _hullTintRenderers[i];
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
    }
}
