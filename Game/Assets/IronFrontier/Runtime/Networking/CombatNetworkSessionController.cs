using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

namespace IronFrontier.Networking
{
    [Serializable]
    public sealed class CombatNetMetricsReport
    {
        public string scenario;
        public string role;
        public string peerId;
        public string timestampUtc;
        public string unityVersion;
        public string appVersion;
        public int connectedPlayers;
        public float durationSeconds;
        public float averageFps;
        public float p99FrameTimeMs;
        public float avgCombatSimCpuMs;
        public long processManagedHeapDeltaBytes;
        public bool combatSimGcMeasurementAvailable;
        public long combatSimGcAllocBytes; // -1 when unavailable (use CombatStandaloneBenchmark/AbramsStandaloneBenchmark)
        public long hostTxPayloadPerRecipientBytes;
        public long aggregateHostTxPayloadBytes;
        public long clientTxPayloadBytes;
        public long initialSyncBurstBytes;
        public long eventDrivenTxBytes;
        public long periodicHealthTxBytes;
        public bool transportOverheadBytesAvailable;
        public int shotsFired;
        public int hitsScored;
        public int totalDamageDealt;
        public int targetsNeutralized;
        public int vehiclesNeutralized;
        public int localPlayerHp;
        public bool localPlayerNeutralized;
        public int minVehicleHpObserved;
        public uint arenaResetEpoch;
        public int droppedIntentInjected;
        public int badProtocolCount;
        public int reservedFlagsCount;
        public int rateLimitedCount;
        public int staleOrDuplicateCount;
        public int redundantPressEchoCount;
        public int unauthorizedCount;
        public int duplicateHitEventsClient;
        public bool hpMeasurementAvailable;
        public int hpSamplesCompared;
        public int hpDesyncCount; // -1 when unavailable (never hardcoded 0)
        public int hpTransientDelayCount;
        public int arenaResetCount;
        public long processRssBytes;
        public int errorCount;
        public string firstError;
        public bool scenarioPassed;
        public string failureReason;
    }

    /// <summary>
    /// Server-authoritative session coordinator for IF-011 CombatNetworkTest (3 players max).
    /// Composes alongside TrackedNetworkSessionController without modifying frozen 21 B / 61 B DTOs
    /// or legacy NetworkTest / TrackedNetworkTest scenes.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class CombatNetworkSessionController : NetworkBehaviour
    {
        public static CombatNetworkSessionController ActiveInstance { get; private set; }

        [Header("Dependencies")]
        [SerializeField] private TrackedNetworkSessionController vehicleSession;
        [SerializeField] private ProjectileVisualPool visualPool;
        [SerializeField] private TrainingTargetPractice[] targets;
        [SerializeField] private LayerMask projectileHitMask = (1 << 8) | (1 << 9) | (1 << 10);

        [Header("Abstract Profiles")]
        [SerializeField] private WeaponProfile weaponProfile = new WeaponProfile();
        [SerializeField] private DamageProfile damageProfile = new DamageProfile();
        [SerializeField] private RespawnPolicy respawnPolicy = RespawnPolicy.CreateTrainingDefault();
        public RespawnPolicy ActiveRespawnPolicy => respawnPolicy ?? (respawnPolicy = RespawnPolicy.CreateTrainingDefault());

        private DestructionVfxPool _destructionVfxPool;
        private readonly List<SpectatorCandidate> _spectatorCandidates = new List<SpectatorCandidate>(8);
        private bool _isLocalSpectating;
        private ulong _spectateTargetEntityId;
        public bool IsLocalSpectating => _isLocalSpectating;
        public ulong SpectateTargetEntityId => _spectateTargetEntityId;
        public DestructionVfxPool DestructionVfxPool => _destructionVfxPool;
        public int VehiclesDestroyedCount { get; private set; }
        public int VehiclesRespawnedCount { get; private set; }
        public int SpectatorTargetSwitches { get; private set; }

        private readonly List<CombatNetworkVehicleAuthority> _vehicles = new List<CombatNetworkVehicleAuthority>(4);
        private readonly Dictionary<uint, CombatNetworkVehicleAuthority> _vehicleByEntityId = new Dictionary<uint, CombatNetworkVehicleAuthority>(8);
        private readonly Dictionary<uint, TrainingTargetPractice> _targetByEntityId = new Dictionary<uint, TrainingTargetPractice>(8);
        private readonly Queue<uint> _retiredEntityIds = new Queue<uint>(CombatNetworkProtocol.MaxRetiredEntityIds);
        private readonly List<CombatHitEvent> _stepHitEvents = new List<CombatHitEvent>(16);
        private readonly BoundedCombatDedupeRing _clientHitDedupe = new BoundedCombatDedupeRing(64);
        private readonly BoundedCombatDedupeRing _clientShotDedupe = new BoundedCombatDedupeRing(64);
        private readonly Dictionary<ulong, uint> _cosmeticProjByServerKey = new Dictionary<ulong, uint>(64);
        private readonly List<ulong> _tempRemoveKeys = new List<ulong>(8);
        private readonly System.Diagnostics.Stopwatch _simWatch = new System.Diagnostics.Stopwatch();
        private Collider[] _targetColliders;

        private ProjectileSimulator _serverProjectileSim;
        private ProjectileSimulator _clientCosmeticProjectileSim;
        private float _clientCosmeticAccum;
        private UnityCombatWorldProbe _serverWorldProbe;
        private UnityCombatWorldProbe _clientWorldProbe;
        private bool _interactiveFramePacingActive;
        private int _prevTargetFrameRate;
        private int _prevVSyncCount;
        private uint _nextVehicleEntityId = CombatNetworkProtocol.FirstVehicleEntityId - 1u;
        private uint _nextEventId;
        private uint _serverTick;
        private uint _arenaResetEpoch = 1u;
        private int _periodicPublishTickCounter;
        private int _baselineResyncCountdown;
        private int _nextTeamSlot;
        private int _errorCount;
        private string _firstError = string.Empty;

        // Bandwidth & telemetry breakdown (app payload bytes only — UDP/UTP framing excluded).
        public long AggregateHostTxBytes { get; private set; }
        public long InitialSyncBurstBytes { get; private set; }
        public long EventDrivenTxBytes { get; private set; }
        public long PeriodicHealthTxBytes { get; private set; }
        public int TotalShotsFired { get; private set; }
        public int TotalHitsScored { get; private set; }
        public int TotalDamageDealt { get; private set; }
        public int TargetsNeutralized { get; private set; }
        public int VehiclesNeutralized { get; private set; }
        public int ArenaResetCount { get; private set; }
        public int ClientDuplicateHits { get; private set; }
        public int ClientDuplicateShots { get; private set; }
        public uint LastClientHitEntityId { get; private set; }
        public bool LastClientHitIsVehicle { get; private set; }
        public float LastClientHitShowTimer { get; private set; }
        public uint ArenaResetEpoch => _arenaResetEpoch;
        public WeaponProfile WeaponConfig => weaponProfile;
        public DamageProfile DamageConfig => damageProfile;
        public TrainingTargetPractice[] Targets => targets;
        public IReadOnlyList<CombatNetworkVehicleAuthority> Vehicles => _vehicles;

        // CLI standalone scenario state (dev/test builds only).
        private string _cliScenario;
        private string _cliRole;
        private string _cliPeerId = "peer";
        private string _cliOutputPath;
        private float _cliDurationSec = 10f;
        private int _cliDropEveryN;
        private int _cliBurstDrop;
        private string _cliCapturePath;
        private float _cliCaptureAtSec = -1f;
        private float _cliResetAtSec = -1f;
        private bool _cliResetDone;
        private bool _cliShotCaptured;
        private bool _cliPvpAimAtHost;
        private bool _cliPvpAimAtC1;
        private bool _cliActive;
        private bool _cliReportWritten;
        private float _cliElapsed;
        private float _cliStartWall;
        private int _cliFrameCount;
        private readonly List<float> _cliFrameMs = new List<float>(20000);
        private double _cliSimCpuSumMs;
        private int _cliSimCpuSamples;
        private long _cliSimGcStart;
        private bool _cliScenarioActionDone;
        private bool _cliBurstTestShotSent;

        private void Awake()
        {
            ActiveInstance = this;
            if (vehicleSession == null) vehicleSession = FindAnyObjectByType<TrackedNetworkSessionController>();
            if (visualPool == null) visualPool = FindAnyObjectByType<ProjectileVisualPool>();
            if (weaponProfile == null || !weaponProfile.Validate(out _)) weaponProfile = WeaponProfile.CreateDefaultTrainingProfile();
            if (damageProfile == null || !damageProfile.Validate(out _)) damageProfile = DamageProfile.CreateDefaultProfile();

            if (visualPool != null) visualPool.Initialize(weaponProfile.poolCapacity);
            _clientCosmeticProjectileSim = new ProjectileSimulator(weaponProfile.poolCapacity, weaponProfile.gravityScale);

            _targetByEntityId.Clear();
            var targetColList = new List<Collider>(targets != null ? targets.Length * 2 : 0);
            if (targets != null)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] == null) continue;
                    targets[i].Initialize();
                    _targetByEntityId[(uint)targets[i].TargetId] = targets[i];
                    targetColList.AddRange(targets[i].GetComponentsInChildren<Collider>(true));
                }
            }
            _targetColliders = targetColList.ToArray();
            _clientWorldProbe = new UnityCombatWorldProbe(projectileHitMask, null, ResolveVehicleEntityId);

            ParseCliArgs();
            // Frame-pace interactive 3-window multiplayer cleanly so three simultaneous macOS Metal
            // windows do not spin uncapped at 1,500+ presents/sec and contend on WindowServer.
            // Zero reduction to graphics quality, resolution, or 60 Hz simulation rate.
            if (!Application.isEditor && !Application.isBatchMode &&
                (string.Equals(_cliScenario, "interactive", StringComparison.OrdinalIgnoreCase) || !_cliActive))
            {
                _prevTargetFrameRate = Application.targetFrameRate;
                _prevVSyncCount = QualitySettings.vSyncCount;
                _interactiveFramePacingActive = true;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = Application.isFocused ? 60 : 30;
            }
            Application.logMessageReceived += HandleLogMessage;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (_interactiveFramePacingActive)
            {
                Application.targetFrameRate = hasFocus ? 60 : 30;
            }
        }

        private void Start()
        {
            if (!_cliActive || vehicleSession == null) return;
            if (_cliRole == "host") vehicleSession.StartHostSession();
            else if (_cliRole == "client") vehicleSession.StartClientSession();
        }

        public override void OnDestroy()
        {
            Application.logMessageReceived -= HandleLogMessage;
            if (_interactiveFramePacingActive)
            {
                QualitySettings.vSyncCount = _prevVSyncCount;
                Application.targetFrameRate = _prevTargetFrameRate;
                _interactiveFramePacingActive = false;
            }
            _cosmeticProjByServerKey.Clear();
            _clientCosmeticProjectileSim?.Reset();
            visualPool?.ClearAll();
            if (ActiveInstance == this) ActiveInstance = null;
            base.OnDestroy();
        }

        private void HandleLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error)
            {
                _errorCount++;
                if (string.IsNullOrEmpty(_firstError)) _firstError = condition;
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            ActiveInstance = this;
            _cliStartWall = Time.realtimeSinceStartup;
            _cliSimGcStart = GC.GetTotalMemory(false);

            if (IsServer)
            {
                _serverProjectileSim = new ProjectileSimulator(weaponProfile.poolCapacity, weaponProfile.gravityScale);
                _serverWorldProbe = new UnityCombatWorldProbe(projectileHitMask, null, ResolveVehicleEntityId);
                if (NetworkManager != null && NetworkManager.NetworkTickSystem != null)
                {
                    NetworkManager.NetworkTickSystem.Tick += HandleServerTick;
                }
            }
        }

        public override void OnNetworkDespawn()
        {
            if (NetworkManager != null && NetworkManager.NetworkTickSystem != null)
            {
                NetworkManager.NetworkTickSystem.Tick -= HandleServerTick;
            }
            _cosmeticProjByServerKey.Clear();
            _clientCosmeticProjectileSim?.Reset();
            visualPool?.ClearAll();
            _combatVfxPool?.ClearAll();
            _destructionVfxPool?.ClearAll();
            _combatAudio?.StopAll();
            _crewVoice?.ClearAndReset();
            _reloadCuePlayedLocal = false;
            _wasLocalReloading = false;
            ExitSpectatorMode();
            if (_aimCam != null) _aimCam.ClearFiringCameraKick();
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null && _vehicles[i].VehicleAuthority != null && _vehicles[i].VehicleAuthority.VisualRig != null)
                    _vehicles[i].VehicleAuthority.VisualRig.ResetBarrelRecoil();
            }
            if (_cliActive && !_cliReportWritten)
            {
                WriteCliMetricsReport();
            }
            base.OnNetworkDespawn();
        }

        public void AssignAndRegisterVehicle(CombatNetworkVehicleAuthority veh, out uint entityId, out byte teamId)
        {
            entityId = CombatNetworkProtocol.NextNonZeroU32(ref _nextVehicleEntityId);
            // Distinct team per player slot in 3-player FFA combat proof (1, 2, 3) keeps
            // allowFriendlyFire=false and allowSelfDamage=false strictly active!
            teamId = (byte)((_nextTeamSlot++ % 3) + 1);
            if (!_vehicles.Contains(veh)) _vehicles.Add(veh);
            _vehicleByEntityId[entityId] = veh;
            SortVehiclesAscending();

            // Send silent baseline sync immediately AND schedule a delayed resync (~0.5 s = 30 ticks)
            // so late-joining clients whose NetworkVariable _combatEntityIdNet arrives slightly after
            // OnNetworkSpawn always receive a reliable baseline health anchor (FIX-013-02).
            BroadcastBaselineSnapshots();
            _baselineResyncCountdown = 30;
        }

        public void RegisterClientVehicle(CombatNetworkVehicleAuthority veh)
        {
            if (!_vehicles.Contains(veh)) _vehicles.Add(veh);
            if (veh.CombatEntityId != 0) _vehicleByEntityId[veh.CombatEntityId] = veh;
        }

        public void UnregisterVehicle(CombatNetworkVehicleAuthority veh)
        {
            if (veh == null) return;
            _vehicles.Remove(veh);
            uint id = veh.CombatEntityId;
            if (id != 0)
            {
                _vehicleByEntityId.Remove(id);
                // FIX-013-03: immediately clear any active destruction fire/smoke/lights/dedupe for the disconnected entity.
                _destructionVfxPool?.ClearForEntity(id);
                if (_isLocalSpectating && _spectateTargetEntityId == id)
                {
                    CycleSpectatorTarget(0);
                }
                // Bounded retired-ID bookkeeping (max 256 FIFO).
                if (_retiredEntityIds.Count >= CombatNetworkProtocol.MaxRetiredEntityIds)
                {
                    _retiredEntityIds.Dequeue();
                }
                _retiredEntityIds.Enqueue(id);
            }
        }

        public CombatNetworkVehicleAuthority FindLocalVehicle()
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null && _vehicles[i].IsOwner) return _vehicles[i];
            }
            return null;
        }

        public ulong ResolveVehicleEntityId(Collider col)
        {
            if (col == null) return 0UL;
            var auth = col.GetComponentInParent<CombatNetworkVehicleAuthority>();
            return auth != null ? auth.CombatEntityId : 0UL;
        }

        public bool IsNonObstructingCombatCollider(Collider col)
        {
            if (col == null) return false;
            if (_targetColliders != null)
            {
                for (int i = 0; i < _targetColliders.Length; i++)
                {
                    if (_targetColliders[i] == col) return true;
                }
            }
            // Valid shootable enemy vehicles must not trigger false BLOCKED/orange reticle warnings.
            return col.GetComponentInParent<CombatNetworkVehicleAuthority>() != null;
        }

        public static ulong MakeProjectileKey(uint shooterEntityId, uint serverProjectileId)
        {
            return ((ulong)shooterEntityId << 32) | serverProjectileId;
        }

        private void EnsureVehicleLookupPopulated()
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                var v = _vehicles[i];
                if (v != null && v.CombatEntityId != 0 && !_vehicleByEntityId.ContainsKey(v.CombatEntityId))
                {
                    _vehicleByEntityId[v.CombatEntityId] = v;
                }
            }
        }

        public bool TryGetAuthoritativeEntityHealth(uint entityId, out int currentHp, out int maxHp, out bool isNeutralized, out bool isVehicle)
        {
            currentHp = 0; maxHp = 0; isNeutralized = false; isVehicle = false;
            if (entityId == 0) return false;
            EnsureVehicleLookupPopulated();
            if (_vehicleByEntityId.TryGetValue(entityId, out CombatNetworkVehicleAuthority v) && v != null)
            {
                isVehicle = true;
                currentHp = IsServer && v.ServerHealthSim != null ? v.ServerHealthSim.CurrentHp : v.DisplayCurrentHp;
                maxHp = IsServer && v.ServerHealthSim != null ? v.ServerHealthSim.MaxHp : v.DisplayMaxHp;
                isNeutralized = IsServer && v.ServerHealthSim != null ? v.ServerHealthSim.IsNeutralized : v.IsDisplayNeutralized;
                return true;
            }
            if (_targetByEntityId.TryGetValue(entityId, out TrainingTargetPractice t) && t != null)
            {
                currentHp = t.CurrentHealth;
                maxHp = t.MaxHealth;
                isNeutralized = t.IsNeutralized;
                return true;
            }
            return false;
        }

        public bool TryGetEntityWorldPosition(uint entityId, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            EnsureVehicleLookupPopulated();
            if (_vehicleByEntityId.TryGetValue(entityId, out CombatNetworkVehicleAuthority v) && v != null)
            {
                worldPos = v.transform.position;
                return true;
            }
            if (_targetByEntityId.TryGetValue(entityId, out TrainingTargetPractice t) && t != null)
            {
                worldPos = t.transform.position;
                return true;
            }
            return false;
        }

        private void SortVehiclesAscending()
        {
            _vehicles.Sort((a, b) => a.CombatEntityId.CompareTo(b.CombatEntityId));
        }

        private void HandleServerTick()
        {
            if (!IsServer || _serverProjectileSim == null) return;
            const float fixedDt = 1f / 60f;
            _serverTick++;
            double now = Time.realtimeSinceStartupAsDouble;

            _simWatch.Restart();
            // Ensure every CombatHitbox BoxCollider matches its tank's exact authoritative pose this tick.
            Physics.SyncTransforms();

            // 1. Process combat intents and lifecycle timers in deterministic ascending CombatEntityId order.
            for (int i = 0; i < _vehicles.Count; i++)
            {
                CombatNetworkVehicleAuthority v = _vehicles[i];
                if (v == null || !v.IsSpawned) continue;

                // Keep lookup map up to date
                if (v.CombatEntityId != 0 && !_vehicleByEntityId.ContainsKey(v.CombatEntityId))
                {
                    _vehicleByEntityId[v.CombatEntityId] = v;
                }

                // Authoritative destruction/respawn lifecycle step (independent of presentation).
                v.ServerTickLifecycle(fixedDt, out bool lcEnteredDestroyed, out uint lcDestEvtId, out bool lcReadyToRespawn);
                if (lcEnteredDestroyed)
                {
                    VehiclesDestroyedCount++;
                    Vector3 dPos = v.VehicleAuthority != null ? v.VehicleAuthority.transform.position : v.transform.position;
                    BroadcastDestructionClientRpc(v.CombatEntityId, v.DisplayLifecycleGeneration, lcDestEvtId, dPos, _arenaResetEpoch);
                }
                if (lcReadyToRespawn && vehicleSession != null)
                {
                    if (vehicleSession.TrySelectSafeRespawnPosition(v.VehicleAuthority, projectileHitMask, out Vector3 sPos, out float sYaw))
                    {
                        v.ServerCompleteRespawn(sPos, sYaw);
                        VehiclesRespawnedCount++;
                        BroadcastRespawnClientRpc(v.CombatEntityId, v.DisplayLifecycleGeneration, sPos, sYaw, _arenaResetEpoch);
                        BroadcastVehicleHealthReliable(v, isBaseline: false);
                    }
                }

                if (!v.TryConsumeServerCombatStep(fixedDt, now, out bool wantsFire, out bool isFreshPress))
                {
                    continue;
                }

                TrackedNetworkVehicleAuthority tv = v.VehicleAuthority;
                if (tv == null || v.ServerWeaponSim == null) continue;
                Vector3 trunnion = tv.BarrelPivot != null ? tv.BarrelPivot.position : tv.transform.position + Vector3.up * 1.8f;
                Vector3 muzzle = tv.MuzzlePoint != null ? tv.MuzzlePoint.position : trunnion + tv.transform.forward * 3f;
                Vector3 dir = tv.MuzzlePoint != null ? tv.MuzzlePoint.forward : tv.transform.forward;

                var cmd = new CombatCommand(_serverTick, isFreshPress, !isFreshPress, gameplayStateValid: true, vehicleIsMoving: false);
                if (v.ServerWeaponSim.TryFire(in cmd, v.CombatEntityId, _serverTick, trunnion, muzzle, dir, _serverWorldProbe, _serverProjectileSim, out uint projId, out FireRejectReason rej, out _))
                {
                    v.RecordServerShot();
                    TotalShotsFired++;
                    CombatNetworkProtocol.DirectionToYawPitch(dir, out float yawDeg, out float pitchDeg);
                    var shotDto = new CombatShotEventNet
                    {
                        ProjectileId = projId,
                        ShooterEntityId = v.CombatEntityId,
                        MuzzlePosX = muzzle.x,
                        MuzzlePosY = muzzle.y,
                        MuzzlePosZ = muzzle.z,
                        DirYawQ = CombatNetworkProtocol.QuantizeYawDeg(yawDeg),
                        DirPitchQ = CombatNetworkProtocol.QuantizePitchDeg(pitchDeg),
                        ReloadDurationMs = (ushort)Mathf.RoundToInt(weaponProfile.cooldownSeconds * 1000f),
                        SpeedMpsQ = CombatNetworkProtocol.QuantizeSpeedMps(weaponProfile.projectileSpeedMps)
                    };
                    BroadcastShotEvent(in shotDto);
                    BroadcastVehicleHealthReliable(v, isBaseline: false);

                    // Point-blank valid target or enemy vehicle hit inside trunnion->muzzle segment.
                    if (_serverWorldProbe != null &&
                        _serverWorldProbe.SweepSegment(trunnion, muzzle, v.CombatEntityId, out CombatWorldHit pbHit) &&
                        pbHit.Hit &&
                        (pbHit.HitKind == CombatHitKind.TrainingTarget ||
                         (pbHit.HitKind == CombatHitKind.Vehicle && pbHit.TargetId != 0 && pbHit.TargetId != v.CombatEntityId)) &&
                        _serverProjectileSim.TryResolveImmediateHit(projId, in pbHit, out CombatHitEvent pbEvt))
                    {
                        ProcessServerHitEvent(in pbEvt);
                    }
                }
                else if (rej != FireRejectReason.None && rej != FireRejectReason.Reloading)
                {
                    v.RecordServerFireReject(rej);
                }
            }

            // 2. Step authoritative projectile pool.
            _stepHitEvents.Clear();
            _serverProjectileSim.Step(fixedDt, _serverWorldProbe, _stepHitEvents);
            for (int i = 0; i < _stepHitEvents.Count; i++)
            {
                ProcessServerHitEvent(_stepHitEvents[i]);
            }
            _simWatch.Stop();
            _cliSimCpuSumMs += _simWatch.Elapsed.TotalMilliseconds;
            _cliSimCpuSamples++;

            // 3. Periodic 10 Hz unreliable vehicle health/reload snapshots + delayed late-join baseline resync.
            if (_baselineResyncCountdown > 0)
            {
                _baselineResyncCountdown--;
                if (_baselineResyncCountdown == 0)
                {
                    BroadcastBaselineSnapshots();
                }
            }
            _periodicPublishTickCounter++;
            if (_periodicPublishTickCounter >= 6) // 60 Hz / 6 = 10 Hz
            {
                _periodicPublishTickCounter = 0;
                for (int i = 0; i < _vehicles.Count; i++)
                {
                    CombatNetworkVehicleAuthority v = _vehicles[i];
                    if (v == null || !v.IsSpawned) continue;
                    VehicleHealthSnapshotNet snap = v.CaptureServerHealthSnapshot(_serverTick, isBaseline: false);
                    AccountServerBroadcast(VehicleHealthSnapshotNet.SerializedByteSize, isBaseline: false, isPeriodic: true);
                    BroadcastHealthUnreliableClientRpc(snap, _arenaResetEpoch);
                }
            }
        }

        private void ProcessServerHitEvent(in CombatHitEvent evt)
        {
            if (evt.HitKind == CombatHitKind.Expired || evt.HitKind == CombatHitKind.None) return;

            uint eventId = CombatNetworkProtocol.NextNonZeroU32(ref _nextEventId);
            uint attackerId = (uint)evt.OwnerId;
            uint targetId = (uint)evt.TargetId;
            ushort appliedDmg = 0;
            byte flags = 0;
            CombatNetworkVehicleAuthority attackerVeh = null;
            _vehicleByEntityId.TryGetValue(attackerId, out attackerVeh);

            if (evt.HitKind == CombatHitKind.TrainingTarget && _targetByEntityId.TryGetValue(targetId, out TrainingTargetPractice tgt))
            {
                byte atkTeam = attackerVeh != null ? attackerVeh.TeamId : (byte)1;
                var req = new DamageRequest(eventId, evt.ProjectileId, attackerId, atkTeam, targetId, targetTeamId: 0, damageProfile.standardDamage, CombatHitKind.TrainingTarget);
                if (tgt.ApplyDamage(in req, damageProfile.allowFriendlyFire, damageProfile.allowSelfDamage, out DamageResult dr))
                {
                    appliedDmg = (ushort)Mathf.Clamp(dr.AppliedDamage, 0, ushort.MaxValue);
                    TotalHitsScored++;
                    TotalDamageDealt += dr.AppliedDamage;
                    if (attackerVeh != null) attackerVeh.RecordServerHit(dr.AppliedDamage);
                    if (dr.BecameNeutralized)
                    {
                        flags |= CombatHitEventNet.FlagBecameNeutralized;
                        TargetsNeutralized++;
                    }
                    BroadcastTargetHealthReliable(tgt, isBaseline: false);
                }
            }
            if (evt.HitKind == CombatHitKind.Vehicle && _vehicleByEntityId.TryGetValue(targetId, out CombatNetworkVehicleAuthority targetVeh))
            {
                flags |= CombatHitEventNet.FlagIsTargetVehicle;
                byte atkTeam = attackerVeh != null ? attackerVeh.TeamId : (byte)0;
                var req = new DamageRequest(eventId, evt.ProjectileId, attackerId, atkTeam, targetId, targetVeh.TeamId, damageProfile.standardDamage, CombatHitKind.Vehicle);
                if (targetVeh.ServerHealthSim != null &&
                    targetVeh.ServerHealthSim.ApplyDamage(in req, damageProfile.allowFriendlyFire, damageProfile.allowSelfDamage, out DamageResult dr))
                {
                    appliedDmg = (ushort)Mathf.Clamp(dr.AppliedDamage, 0, ushort.MaxValue);
                    TotalHitsScored++;
                    TotalDamageDealt += dr.AppliedDamage;
                    if (attackerVeh != null) attackerVeh.RecordServerHit(dr.AppliedDamage);
                    Debug.Log($"[CombatNet.PvP] HIT {attackerId}(T{atkTeam}) -> {targetId}(T{targetVeh.TeamId}) dmg={dr.AppliedDamage} hp={dr.PreviousHp}->{dr.CurrentHp} neut={dr.BecameNeutralized}");
                if (dr.BecameNeutralized)
                {
                    flags |= CombatHitEventNet.FlagBecameNeutralized;
                    VehiclesNeutralized++;
                    if (targetVeh.ServerOnZeroHealth(out bool enteredDestroyed, out uint destEventId) && enteredDestroyed)
                    {
                        VehiclesDestroyedCount++;
                        Vector3 dPos = targetVeh.VehicleAuthority != null ? targetVeh.VehicleAuthority.transform.position : targetVeh.transform.position;
                        BroadcastDestructionClientRpc(targetVeh.CombatEntityId, targetVeh.DisplayLifecycleGeneration, destEventId, dPos, _arenaResetEpoch);
                    }
                }
                    BroadcastVehicleHealthReliable(targetVeh, isBaseline: false);
                }
            }

            var hitDto = new CombatHitEventNet
            {
                EventId = eventId,
                ProjectileId = evt.ProjectileId,
                AttackerEntityId = attackerId,
                TargetEntityId = targetId,
                HitPointX = evt.WorldPoint.x,
                HitPointY = evt.WorldPoint.y,
                HitPointZ = evt.WorldPoint.z,
                AppliedDamage = appliedDmg,
                HitKind = (byte)evt.HitKind,
                Flags = flags
            };
            AccountServerBroadcast(CombatHitEventNet.SerializedByteSize, isBaseline: false, isPeriodic: false);
            BroadcastHitEventClientRpc(hitDto, _arenaResetEpoch);
        }

        public void TriggerHostArenaReset()
        {
            if (!IsServer) return;
            _arenaResetEpoch++;
            ArenaResetCount++;
            _serverProjectileSim?.Reset();
            _clientCosmeticProjectileSim?.Reset();
            _clientCosmeticAccum = 0f;
            _cosmeticProjByServerKey.Clear();
            visualPool?.ClearAll();
            _stepHitEvents.Clear();
            _nextEventId = 0;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null) _vehicles[i].ResetForArenaEpoch(_arenaResetEpoch);
            }
            if (targets != null)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] != null) targets[i].ResetTarget();
                }
            }
            BroadcastArenaResetClientRpc(_arenaResetEpoch);
            BroadcastBaselineSnapshots();
        }

        private void BroadcastBaselineSnapshots()
        {
            if (!IsServer) return;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null && _vehicles[i].IsSpawned)
                {
                    BroadcastVehicleHealthReliable(_vehicles[i], isBaseline: true);
                }
            }
            if (targets != null)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] != null) BroadcastTargetHealthReliable(targets[i], isBaseline: true);
                }
            }
        }

        private void BroadcastShotEvent(in CombatShotEventNet dto)
        {
            AccountServerBroadcast(CombatShotEventNet.SerializedByteSize, isBaseline: false, isPeriodic: false);
            BroadcastShotEventClientRpc(dto, _arenaResetEpoch);
        }

        private void BroadcastVehicleHealthReliable(CombatNetworkVehicleAuthority v, bool isBaseline)
        {
            VehicleHealthSnapshotNet snap = v.CaptureServerHealthSnapshot(_serverTick, isBaseline);
            AccountServerBroadcast(VehicleHealthSnapshotNet.SerializedByteSize, isBaseline: isBaseline, isPeriodic: false);
            BroadcastHealthReliableClientRpc(snap, _arenaResetEpoch);
        }

        private void BroadcastTargetHealthReliable(TrainingTargetPractice tgt, bool isBaseline)
        {
            var snap = new VehicleHealthSnapshotNet
            {
                ServerTick = _serverTick,
                EntityId = (uint)tgt.TargetId,
                CurrentHp = (ushort)Mathf.Clamp(tgt.CurrentHealth, 0, ushort.MaxValue),
                MaxHp = (ushort)Mathf.Clamp(tgt.MaxHealth, 1, ushort.MaxValue),
                ReloadRemainingMs = 0,
                ReloadDurationMs = 0,
                TeamId = 0,
                Role = (byte)EntityCombatRole.PracticeTarget,
                HealthStatus = (byte)(tgt.IsNeutralized ? EntityHealthStatus.Neutralized : EntityHealthStatus.Alive),
                ReloadStateAndFlags = VehicleHealthSnapshotNet.PackMeta(ReloadState.Ready, isBaseline)
            };
            AccountServerBroadcast(VehicleHealthSnapshotNet.SerializedByteSize, isBaseline: isBaseline, isPeriodic: false);
            BroadcastHealthReliableClientRpc(snap, _arenaResetEpoch);
        }

        private void AccountServerBroadcast(int payloadSize, bool isBaseline, bool isPeriodic)
        {
            int remoteClients = NetworkManager != null ? Mathf.Max(0, NetworkManager.ConnectedClientsIds.Count - 1) : 0;
            if (remoteClients <= 0) return;
            long total = (long)payloadSize * remoteClients;
            AggregateHostTxBytes += total;
            if (isBaseline) InitialSyncBurstBytes += total;
            else if (isPeriodic) PeriodicHealthTxBytes += total;
            else EventDrivenTxBytes += total;
        }

        private CombatVfxPool _combatVfxPool;
        private CombatAudioCoordinator _combatAudio;
        private CrewVoiceCoordinator _crewVoice;
        private TrackedAimCameraController _aimCam;
        private bool _reloadCuePlayedLocal;
        private bool _wasLocalReloading;
        private uint _localCrewSeq;
        public CombatVfxPool CombatVfxPool => _combatVfxPool;
        public CombatAudioCoordinator CombatAudio => _combatAudio;
        public CrewVoiceCoordinator CrewVoice => _crewVoice;

        private void EnsureCombatPresentationBound()
        {
            if (_combatVfxPool == null)
            {
                _combatVfxPool = CombatVfxPool.FindOrCreateInScene();
                _combatVfxPool.Initialize();
            }
            if (_destructionVfxPool == null)
            {
                _destructionVfxPool = DestructionVfxPool.FindOrCreateInScene();
                _destructionVfxPool.Initialize();
            }
            if (_combatAudio == null)
            {
                _combatAudio = CombatAudioCoordinator.FindOrCreateInScene();
                _combatAudio.Initialize();
            }
            if (_crewVoice == null)
            {
                _crewVoice = CrewVoiceCoordinator.FindOrCreateInScene();
                _crewVoice.Initialize();
            }
            if (_aimCam == null) _aimCam = FindAnyObjectByType<TrackedAimCameraController>();
        }

        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Reliable)]
        private void BroadcastShotEventClientRpc(CombatShotEventNet dto, uint epoch)
        {
            if (epoch < _arenaResetEpoch || dto.ProjectileId == 0 || !dto.HasFinitePosition) return;
            if (!_clientShotDedupe.TryAccept(dto.ShooterEntityId, dto.ProjectileId))
            {
                ClientDuplicateShots++;
                return;
            }

            if (_vehicleByEntityId.TryGetValue(dto.ShooterEntityId, out CombatNetworkVehicleAuthority shooter) && shooter.IsOwner)
            {
                shooter.TriggerOwnShotAck();
                shooter.NotifyClientShotConfirmed();
            }

            Vector3 dir = CombatNetworkProtocol.YawPitchToDirection(
                CombatNetworkProtocol.DequantizeYawDeg(dto.DirYawQ),
                CombatNetworkProtocol.DequantizePitchDeg(dto.DirPitchQ));
            float speed = CombatNetworkProtocol.DequantizeSpeedMps(dto.SpeedMpsQ);
            if (_clientCosmeticProjectileSim != null &&
                _clientCosmeticProjectileSim.TrySpawn(dto.ShooterEntityId, dto.MuzzlePosition, dir * speed, weaponProfile.maxLifetimeSeconds, weaponProfile.maxRangeM, out uint localProjId))
            {
                _cosmeticProjByServerKey[MakeProjectileKey(dto.ShooterEntityId, dto.ProjectileId)] = localProjId;
            }

            // Shared IF-012 presentation-only firing effects driven strictly by confirmed shot event.
            EnsureCombatPresentationBound();
            _combatVfxPool?.PlayMuzzleShot(dto.ShooterEntityId, dto.ProjectileId, dto.MuzzlePosition, dir);
            bool isLocalShooter = shooter != null && shooter.IsOwner;
            _combatAudio?.PlayFire(dto.ShooterEntityId, dto.ProjectileId, dto.MuzzlePosition, isLocalShooter);
            if (isLocalShooter) _reloadCuePlayedLocal = false;
            CombatPresentationProfile cp = _combatVfxPool != null ? _combatVfxPool.Profile : CombatPresentationProfile.CreateDefault();
            if (cp.enableBarrelRecoil && shooter != null && shooter.VehicleAuthority != null && shooter.VehicleAuthority.VisualRig != null)
            {
                shooter.VehicleAuthority.VisualRig.TriggerBarrelRecoil(cp.barrelRecoilDistanceM, cp.recoilKickInSec, cp.recoilRecoverSec);
            }
            if (cp.enableCameraFeedback && isLocalShooter && _aimCam != null)
            {
                _aimCam.AddFiringCameraKick(cp.cameraKickPitchDeg, cp.cameraKickBackM, cp.cameraKickRecoverSec);
            }
        }

        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Reliable)]
        private void BroadcastHitEventClientRpc(CombatHitEventNet dto, uint epoch)
        {
            if (epoch < _arenaResetEpoch || dto.HasReservedFlags || !dto.HasFinitePosition) return;
            if (!_clientHitDedupe.TryAccept(dto.AttackerEntityId, dto.EventId))
            {
                ClientDuplicateHits++;
                return;
            }

            // Immediately terminate matching cosmetic projectile at the confirmed impact point
            // so tracers never continue flying through tanks, targets, or obstacles after a hit.
            ulong projKey = MakeProjectileKey(dto.AttackerEntityId, dto.ProjectileId);
            if (_cosmeticProjByServerKey.TryGetValue(projKey, out uint localProjId))
            {
                _cosmeticProjByServerKey.Remove(projKey);
                _clientCosmeticProjectileSim?.TryTerminateAtPoint(localProjId, dto.HitPoint);
                visualPool?.SyncFromSimulator(_clientCosmeticProjectileSim, 0f);
            }

            if (visualPool != null)
            {
                bool isTarget = dto.HitKind == (byte)CombatHitKind.TrainingTarget || dto.HitKind == (byte)CombatHitKind.Vehicle;
                visualPool.ShowImpactMarker(dto.HitPoint, isTarget);
            }
            EnsureCombatPresentationBound();
            var hk = (CombatHitKind)dto.HitKind;
            _combatVfxPool?.PlayImpact(dto.AttackerEntityId, dto.EventId != 0 ? dto.EventId : dto.ProjectileId, dto.HitPoint, Vector3.up, hk);
            _combatAudio?.PlayImpact(dto.AttackerEntityId, dto.EventId != 0 ? dto.EventId : dto.ProjectileId, dto.HitPoint, hk);

            EnsureVehicleLookupPopulated();
            bool localAttacker = _vehicleByEntityId.TryGetValue(dto.AttackerEntityId, out CombatNetworkVehicleAuthority atkVeh) && atkVeh != null && atkVeh.IsOwner;
            if (dto.AppliedDamage > 0)
            {
                if (localAttacker)
                {
                    atkVeh.NotifyClientDamageDealt(dto.AppliedDamage);
                    LastClientHitEntityId = dto.TargetEntityId;
                    LastClientHitIsVehicle = dto.IsTargetVehicle;
                    LastClientHitShowTimer = 3.0f;
                    if (_crewVoice != null)
                    {
                        uint gen = atkVeh.DisplayLifecycleGeneration;
                        CrewVoiceOutcome oc = dto.BecameNeutralized ? CrewVoiceOutcome.TargetDestroyed : CrewVoiceOutcome.HitDamage;
                        _crewVoice.NotifyOutcome(oc, dto.TargetEntityId, gen, dto.EventId, confirmedAuthoritative: true);
                    }
                }
                if (dto.IsTargetVehicle && _vehicleByEntityId.TryGetValue(dto.TargetEntityId, out CombatNetworkVehicleAuthority tgtVeh) && tgtVeh.IsOwner)
                {
                    tgtVeh.NotifyClientDamageReceived(dto.AppliedDamage);
                    if (!dto.BecameNeutralized && _crewVoice != null)
                    {
                        _crewVoice.NotifyOutcome(CrewVoiceOutcome.PlayerDamaged, dto.TargetEntityId, tgtVeh.DisplayLifecycleGeneration, dto.EventId, confirmedAuthoritative: true);
                    }
                }
            }
            else if (localAttacker && _crewVoice != null)
            {
                // Explicit local-player non-damaging hit or confirmed terrain/environment miss.
                uint gen = atkVeh.DisplayLifecycleGeneration;
                if (hk == CombatHitKind.TrainingTarget || hk == CombatHitKind.Vehicle)
                {
                    _crewVoice.NotifyOutcome(CrewVoiceOutcome.NoDamage, dto.TargetEntityId, gen, dto.EventId, confirmedAuthoritative: true);
                }
                else if (hk == CombatHitKind.Terrain || hk == CombatHitKind.Environment)
                {
                    _crewVoice.NotifyOutcome(CrewVoiceOutcome.Miss, dto.AttackerEntityId, gen, dto.EventId, confirmedAuthoritative: true);
                }
            }
        }

        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Reliable)]
        private void BroadcastHealthReliableClientRpc(VehicleHealthSnapshotNet snap, uint epoch)
        {
            ApplyHealthSnapshotClient(in snap, isReliable: true, epoch);
        }

        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Unreliable)]
        private void BroadcastHealthUnreliableClientRpc(VehicleHealthSnapshotNet snap, uint epoch)
        {
            ApplyHealthSnapshotClient(in snap, isReliable: false, epoch);
        }

        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Reliable)]
        private void BroadcastDestructionClientRpc(uint entityId, uint generation, uint destEventId, Vector3 worldPos, uint epoch)
        {
            if (epoch < _arenaResetEpoch || entityId == 0 || destEventId == 0) return;
            EnsureVehicleLookupPopulated();
            EnsureCombatPresentationBound();
            if (!_vehicleByEntityId.TryGetValue(entityId, out CombatNetworkVehicleAuthority veh) || veh == null) return;
            if (!veh.ApplyClientDestructionPresentation(generation, destEventId)) return;

            Transform follow = veh.VehicleAuthority != null ? veh.VehicleAuthority.transform : veh.transform;
            RespawnPolicy rp = ActiveRespawnPolicy;
            _destructionVfxPool?.PlayDestruction(entityId, destEventId, worldPos, follow, rp.burningWreckDurationSeconds, rp.extinguishedSmokeTailSeconds);
            bool isLocal = veh.IsOwner;
            _combatAudio?.PlayTankExplosion(entityId, destEventId, worldPos, isLocal);
            if (isLocal)
            {
                _crewVoice?.NotifyOutcome(CrewVoiceOutcome.PlayerDestroyed, entityId, generation, destEventId, confirmedAuthoritative: true);
            }
            if (isLocal && _aimCam != null && !_isLocalSpectating)
            {
                _aimCam.AddFiringCameraKick(1.6f, 0.32f, 0.45f);
                EnterSpectatorMode();
            }
            else if (_aimCam != null)
            {
                float d = Vector3.Distance(_aimCam.transform.position, worldPos);
                if (d < 45f) _aimCam.AddFiringCameraKick(Mathf.Lerp(1.1f, 0.2f, d / 45f), 0.16f, 0.30f);
            }
        }

        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Reliable)]
        private void BroadcastRespawnClientRpc(uint entityId, uint newGeneration, Vector3 spawnPos, float spawnYaw, uint epoch)
        {
            if (epoch < _arenaResetEpoch || entityId == 0) return;
            EnsureVehicleLookupPopulated();
            EnsureCombatPresentationBound();
            _destructionVfxPool?.ClearForEntity(entityId);
            if (_vehicleByEntityId.TryGetValue(entityId, out CombatNetworkVehicleAuthority veh) && veh != null)
            {
                veh.ApplyClientRespawnPresentation(newGeneration);
                if (veh.IsOwner)
                {
                    ExitSpectatorMode();
                    if (_aimCam != null && veh.VehicleAuthority != null)
                    {
                        _aimCam.BindVehicle(veh.VehicleAuthority.CameraTarget, veh.VehicleAuthority.TurretPivot, veh.VehicleAuthority.transform);
                    }
                    if (_crewVoice != null)
                    {
                        _crewVoice.ClearAndReset();
                        _crewVoice.NotifyOutcome(CrewVoiceOutcome.Respawned, entityId, newGeneration, ++_localCrewSeq, confirmedAuthoritative: true);
                    }
                }
            }
        }

        public void EnterSpectatorMode()
        {
            _isLocalSpectating = true;
            _spectateTargetEntityId = 0;
            CycleSpectatorTarget(0);
        }

        public void ExitSpectatorMode()
        {
            if (!_isLocalSpectating) return;
            _isLocalSpectating = false;
            _spectateTargetEntityId = 0;
            CombatNetworkVehicleAuthority local = FindLocalVehicle();
            if (local != null && local.VehicleAuthority != null && _aimCam != null)
            {
                _aimCam.BindVehicle(local.VehicleAuthority.CameraTarget, local.VehicleAuthority.TurretPivot, local.VehicleAuthority.transform);
            }
        }

        public bool CycleSpectatorTarget(int stepOffset)
        {
            CombatNetworkVehicleAuthority local = FindLocalVehicle();
            ulong localId = local != null ? local.CombatEntityId : 0UL;
            byte localTeam = local != null ? local.TeamId : (byte)0;
            _spectatorCandidates.Clear();
            for (int i = 0; i < _vehicles.Count; i++)
            {
                CombatNetworkVehicleAuthority v = _vehicles[i];
                if (v == null || !v.IsSpawned) continue;
                bool active = !v.IsDisplayDestroyedOrRespawning && !v.IsDisplayNeutralized;
                _spectatorCandidates.Add(new SpectatorCandidate(v.CombatEntityId, v.TeamId, active, isConnected: true));
            }

            if (!SpectatorEligibility.TrySelectTarget(_spectatorCandidates, localId, localTeam, ActiveRespawnPolicy.allowSpectateEnemies, _spectateTargetEntityId, stepOffset, out ulong chosen))
            {
                _spectateTargetEntityId = 0;
                return false;
            }

            if (chosen != _spectateTargetEntityId)
            {
                _spectateTargetEntityId = chosen;
                SpectatorTargetSwitches++;
                if (_vehicleByEntityId.TryGetValue((uint)chosen, out CombatNetworkVehicleAuthority tgt) && tgt != null && tgt.VehicleAuthority != null && _aimCam != null)
                {
                    _aimCam.BindVehicle(tgt.VehicleAuthority.CameraTarget, tgt.VehicleAuthority.TurretPivot, tgt.VehicleAuthority.transform);
                }
            }
            return true;
        }

        public string GetSpectatedTargetLabel()
        {
            if (_spectateTargetEntityId == 0) return "NO SURVIVING VEHICLES";
            if (_vehicleByEntityId.TryGetValue((uint)_spectateTargetEntityId, out CombatNetworkVehicleAuthority tgt) && tgt != null)
                return $"Team {tgt.TeamId} (ID {tgt.CombatEntityId})";
            return $"ID {_spectateTargetEntityId}";
        }

        [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Reliable)]
        private void BroadcastArenaResetClientRpc(uint newEpoch)
        {
            if (newEpoch <= _arenaResetEpoch && !IsServer) return;
            _arenaResetEpoch = newEpoch;
            _clientHitDedupe.Clear();
            _clientShotDedupe.Clear();
            _cosmeticProjByServerKey.Clear();
            LastClientHitShowTimer = 0f;
            LastClientHitEntityId = 0;
            _clientCosmeticProjectileSim?.Reset();
            _clientCosmeticAccum = 0f;
            visualPool?.ClearAll();
            _combatVfxPool?.ClearAll();
            _destructionVfxPool?.ClearAll();
            _combatAudio?.StopAll();
            _crewVoice?.ClearAndReset();
            _reloadCuePlayedLocal = false;
            _wasLocalReloading = false;
            ExitSpectatorMode();
            if (_aimCam != null) _aimCam.ClearFiringCameraKick();
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null)
                {
                    if (_vehicles[i].VehicleAuthority != null && _vehicles[i].VehicleAuthority.VisualRig != null)
                        _vehicles[i].VehicleAuthority.VisualRig.ResetBarrelRecoil();
                    _vehicles[i].ResetForArenaEpoch(newEpoch);
                }
            }
            if (targets != null)
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] != null) targets[i].ResetTarget();
                }
            }
        }

        private void ApplyHealthSnapshotClient(in VehicleHealthSnapshotNet snap, bool isReliable, uint epoch)
        {
            if (epoch < _arenaResetEpoch || snap.HasReservedFlags || snap.EntityId == 0) return;

            EnsureVehicleLookupPopulated();
            if (snap.Role == (byte)EntityCombatRole.Vehicle)
            {
                if (_vehicleByEntityId.TryGetValue(snap.EntityId, out CombatNetworkVehicleAuthority veh))
                {
                    veh.ApplySnapshotOnClient(in snap, isReliable, epoch);
                }
            }
            else if (snap.Role == (byte)EntityCombatRole.PracticeTarget && !IsServer)
            {
                if (_targetByEntityId.TryGetValue(snap.EntityId, out TrainingTargetPractice tgt) && tgt != null)
                {
                    tgt.ApplyAuthoritativeSnapshot(
                        snap.CurrentHp,
                        snap.MaxHp,
                        (EntityHealthStatus)snap.HealthStatus,
                        silent: snap.IsBaselineSync);
                }
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (LastClientHitShowTimer > 0f) LastClientHitShowTimer = Mathf.Max(0f, LastClientHitShowTimer - dt);

            // Play the single reload-latch cue once per local reload cycle (skipped while neutralized/destroyed).
            CombatNetworkVehicleAuthority localVeh = FindLocalVehicle();
            if (localVeh != null && localVeh.IsDisplayDestroyedOrRespawning)
            {
                if (!_isLocalSpectating) EnterSpectatorMode();
                // Ensure current spectated target is still alive & connected; handle Q/E switching.
                int step = 0;
                if (UnityEngine.InputSystem.Keyboard.current != null)
                {
                    if (UnityEngine.InputSystem.Keyboard.current.qKey.wasPressedThisFrame) step = -1;
                    else if (UnityEngine.InputSystem.Keyboard.current.eKey.wasPressedThisFrame) step = 1;
                }
                if (step != 0 || _spectateTargetEntityId == 0 ||
                    !_vehicleByEntityId.TryGetValue((uint)_spectateTargetEntityId, out CombatNetworkVehicleAuthority stgt) ||
                    stgt == null || !stgt.IsSpawned || stgt.IsDisplayDestroyedOrRespawning)
                {
                    CycleSpectatorTarget(step);
                }
            }
            else if (_isLocalSpectating)
            {
                ExitSpectatorMode();
            }

            bool localReloading = localVeh != null && !localVeh.IsDisplayNeutralized && !localVeh.IsDisplayDestroyedOrRespawning && localVeh.DisplayReloadState == ReloadState.Reloading;
            if (localReloading)
            {
                if (!_reloadCuePlayedLocal && localVeh.DisplayReloadRemainingSec <= 1.05f)
                {
                    _reloadCuePlayedLocal = true;
                    EnsureCombatPresentationBound();
                    _combatAudio?.PlayReload(localVeh.transform.position);
                }
            }
            else
            {
                if (_wasLocalReloading && localVeh != null && !localVeh.IsDisplayNeutralized && !localVeh.IsDisplayDestroyedOrRespawning)
                {
                    EnsureCombatPresentationBound();
                    _crewVoice?.NotifyOutcome(CrewVoiceOutcome.ReloadReady, localVeh.CombatEntityId, localVeh.DisplayLifecycleGeneration, ++_localCrewSeq, confirmedAuthoritative: true);
                }
                _reloadCuePlayedLocal = false;
            }
            _wasLocalReloading = localReloading;
            if (_clientCosmeticProjectileSim != null && visualPool != null)
            {
                // Fixed 60 Hz accumulator matches server HandleServerTick() Euler integration
                // to eliminate long-distance variable-dt drift between visible tracer and server hit.
                // Local geometry probe stops visual piercing only (zero damage authority).
                const float fixedDt = 1f / 60f;
                _clientCosmeticAccum += Mathf.Min(dt, 0.05f);
                int substeps = 0;
                while (_clientCosmeticAccum >= fixedDt && substeps < 4)
                {
                    _clientCosmeticAccum -= fixedDt;
                    substeps++;
                    _stepHitEvents.Clear();
                    _clientCosmeticProjectileSim.Step(fixedDt, _clientWorldProbe, _stepHitEvents);
                    if (_stepHitEvents.Count > 0 && _cosmeticProjByServerKey.Count > 0)
                    {
                        _tempRemoveKeys.Clear();
                        for (int h = 0; h < _stepHitEvents.Count; h++)
                        {
                            uint localId = _stepHitEvents[h].ProjectileId;
                            foreach (var kv in _cosmeticProjByServerKey)
                            {
                                if (kv.Value == localId) _tempRemoveKeys.Add(kv.Key);
                            }
                        }
                        for (int r = 0; r < _tempRemoveKeys.Count; r++) _cosmeticProjByServerKey.Remove(_tempRemoveKeys[r]);
                    }
                    _stepHitEvents.Clear();
                }
                visualPool.SyncFromSimulator(_clientCosmeticProjectileSim, dt);
            }

            if (IsServer && (Application.isEditor || Debug.isDebugBuild))
            {
                if (Keyboard.current != null && Keyboard.current.f5Key.wasPressedThisFrame)
                {
                    TriggerHostArenaReset();
                }
            }

            if (_cliActive && _cliReportWritten == false && (IsSpawned || !string.IsNullOrEmpty(_cliScenario)))
            {
                StepCliScenario(dt);
            }
        }

        private void ParseCliArgs()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-ironfrontier-combatnet-scenario" && i + 1 < args.Length) { _cliScenario = args[++i]; _cliActive = true; }
                else if (args[i] == "-ironfrontier-combatnet-role" && i + 1 < args.Length) _cliRole = args[++i];
                else if (args[i] == "-ironfrontier-combatnet-peer" && i + 1 < args.Length) _cliPeerId = args[++i];
                else if (args[i] == "-ironfrontier-combatnet-output" && i + 1 < args.Length) _cliOutputPath = args[++i];
                else if (args[i] == "-ironfrontier-combatnet-duration" && i + 1 < args.Length) float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliDurationSec);
                else if (args[i] == "-ironfrontier-combatnet-drop-every" && i + 1 < args.Length) int.TryParse(args[++i], out _cliDropEveryN);
                else if (args[i] == "-ironfrontier-combatnet-burst-drop" && i + 1 < args.Length) int.TryParse(args[++i], out _cliBurstDrop);
                else if (args[i] == "-ironfrontier-combatnet-capture" && i + 1 < args.Length) _cliCapturePath = args[++i];
                else if (args[i] == "-ironfrontier-combatnet-capture-at" && i + 1 < args.Length) float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliCaptureAtSec);
                else if (args[i] == "-ironfrontier-combatnet-reset-at" && i + 1 < args.Length) float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliResetAtSec);
                else if (args[i] == "-ironfrontier-combatnet-pvp-aim-host") _cliPvpAimAtHost = true;
                else if (args[i] == "-ironfrontier-combatnet-pvp-aim-c1") _cliPvpAimAtC1 = true;
            }
            if (_cliActive) Application.runInBackground = true;
        }

        private void StepCliScenario(float dt)
        {
            _cliElapsed += dt;
            _cliFrameCount++;
            if (_cliFrameMs.Count < 20000) _cliFrameMs.Add(dt * 1000f);

            CombatNetworkVehicleAuthority local = FindLocalVehicle();
            if (local != null && (_cliDropEveryN > 0 || _cliBurstDrop > 0) && !_cliBurstTestShotSent)
            {
                local.ConfigureLossInjection(_cliDropEveryN, _cliBurstDrop);
                _cliBurstTestShotSent = true;
            }

            bool pvpAimReady = false;
            float pvpAimYaw = 0f;
            float pvpAimErr = 180f;
            uint pvpTargetId = 0;
            if (local != null && (_cliPvpAimAtHost || _cliPvpAimAtC1))
            {
                pvpTargetId = _cliPvpAimAtHost ? CombatNetworkProtocol.FirstVehicleEntityId : (CombatNetworkProtocol.FirstVehicleEntityId + 1u);
                if (TryGetEntityWorldPosition(pvpTargetId, out Vector3 tPos) && local.VehicleAuthority != null)
                {
                    Vector3 from = local.VehicleAuthority.BarrelPivot != null ? local.VehicleAuthority.BarrelPivot.position : local.transform.position + Vector3.up * 1.8f;
                    Vector3 dir = (tPos + Vector3.up * 1.35f) - from;
                    CombatNetworkProtocol.DirectionToYawPitch(dir, out float y, out float p);
                    pvpAimYaw = y;
                    local.VehicleAuthority.SetAutoDriveAndAim(true, Vector2.zero, true, true, y, p);
                    float curYaw = local.VehicleAuthority.AuthoritativeState.YawDegrees + local.VehicleAuthority.AuthoritativeState.Turret.TurretYawLocalDeg;
                    pvpAimErr = Mathf.Abs(Mathf.DeltaAngle(curYaw, y));
                    pvpAimReady = pvpAimErr < 2.5f;
                }
            }

            if (IsServer && _cliResetAtSec > 0f && !_cliResetDone && _cliElapsed >= _cliResetAtSec)
            {
                _cliResetDone = true;
                TriggerHostArenaReset();
            }

            if (!_cliShotCaptured && !string.IsNullOrEmpty(_cliCapturePath) && _cliCaptureAtSec > 0f && _cliElapsed >= _cliCaptureAtSec)
            {
                _cliShotCaptured = true;
                string cdir = Path.GetDirectoryName(_cliCapturePath);
                if (!string.IsNullOrEmpty(cdir)) Directory.CreateDirectory(cdir);
                ScreenCapture.CaptureScreenshot(_cliCapturePath);
            }

            if (!_cliScenarioActionDone && _cliElapsed >= 2.5f && local != null)
            {
                if (_cliScenario == "combat-3p-damage-and-neutralize" || _cliScenario == "combat-3p-soak-300s")
                {
                    local.SetAutoFireOverride(true, pressNow: true, held: true);
                    _cliScenarioActionDone = true;
                }
                else if (_cliScenario == "combat-3p-pvp-damage-and-neutralize" && pvpAimReady && (_cliPvpAimAtHost || _cliElapsed >= 7.5f))
                {
                    Debug.Log($"[CombatNet.PvP.Aim] peer={_cliPeerId} localId={local.CombatEntityId} targetId={pvpTargetId} aimYaw={pvpAimYaw:F1} err={pvpAimErr:F2} t={_cliElapsed:F2}s");
                    local.SetAutoFireOverride(true, pressNow: true, held: true);
                    _cliScenarioActionDone = true;
                }
                else if (_cliScenario == "combat-3p-packet-loss-click-preservation")
                {
                    // Single click only (held=false) with 4-frame burst drop — MUST survive via 6-tick redundancy!
                    local.SetAutoFireOverride(true, pressNow: true, held: false);
                    _cliScenarioActionDone = true;
                }
                else if (_cliScenario == "combat-3p-rogue-and-invalid-rpc" && !IsServer)
                {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    local.SubmitRawIntentForTest(new CombatFireIntentNet { Sequence = 1, FirePressId = 1, ProtocolVersion = 99, Flags = 0 });
                    local.SubmitRawIntentForTest(new CombatFireIntentNet { Sequence = 2, FirePressId = 2, ProtocolVersion = CombatNetworkProtocol.Version, Flags = 0x04 });
                    local.SubmitRawIntentForTest(new CombatFireIntentNet { Sequence = 3, FirePressId = 3, ProtocolVersion = CombatNetworkProtocol.Version, Flags = 0x01 });
                    local.SubmitRawIntentForTest(new CombatFireIntentNet { Sequence = 3, FirePressId = 3, ProtocolVersion = CombatNetworkProtocol.Version, Flags = 0x01 });
#endif
                    _cliScenarioActionDone = true;
                }
                else if (_cliScenario == "combat-3p-disconnect-reconnect-and-host-shutdown")
                {
                    local.SetAutoFireOverride(true, pressNow: true, held: false);
                    _cliScenarioActionDone = true;
                }
            }

            if (!_cliReportWritten && _cliElapsed >= _cliDurationSec)
            {
                WriteCliMetricsReport();
            }
        }

        private void WriteCliMetricsReport()
        {
            if (_cliReportWritten || string.IsNullOrEmpty(_cliOutputPath)) return;
            _cliReportWritten = true;

            int remoteClients = NetworkManager != null ? Mathf.Max(0, NetworkManager.ConnectedClientsIds.Count - 1) : 0;
            int badProto = 0, resFlags = 0, rateLim = 0, stale = 0, redEcho = 0, unauth = 0, dropped = 0;
            int hpSamples = 0, hpDesync = 0, hpTransient = 0;
            int minVehHp = DamageProfile.DefaultVehicleMaxHealth;
            long clientTx = 0;
            CombatNetworkVehicleAuthority localV = FindLocalVehicle();
            for (int i = 0; i < _vehicles.Count; i++)
            {
                var v = _vehicles[i];
                if (v == null) continue;
                v.VerifyHealthConsistency(isReliableAnchor: true);
                hpSamples += v.HealthSamplesCompared;
                hpDesync += v.HealthDesyncEvents;
                hpTransient += v.HealthTransientDelays;
                int vHp = IsServer && v.ServerHealthSim != null ? v.ServerHealthSim.CurrentHp : v.DisplayCurrentHp;
                if (vHp < minVehHp) minVehHp = vHp;
                badProto += v.ServerValidator.BadProtocolCount;
                resFlags += v.ServerValidator.ReservedFlagsCount;
                rateLim += v.ServerValidator.RateLimitedCount;
                stale += v.ServerValidator.StaleOrDuplicateCount;
                redEcho += v.ServerValidator.RedundantPressEchoCount;
                unauth += v.ServerUnauthorizedCount;
                dropped += v.ClientDroppedIntentsCount;
                clientTx += v.ClientTxBytes;
            }
            bool hpAvail = hpSamples > 0;

            _cliFrameMs.Sort();
            float p99 = _cliFrameMs.Count > 0 ? _cliFrameMs[Mathf.Clamp((int)(_cliFrameMs.Count * 0.99f), 0, _cliFrameMs.Count - 1)] : 0f;
            float dur = Mathf.Max(0.01f, Time.realtimeSinceStartup - _cliStartWall);
            long rss = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;

            var report = new CombatNetMetricsReport
            {
                scenario = _cliScenario ?? "unknown",
                role = _cliRole ?? (IsServer ? "host" : "client"),
                peerId = _cliPeerId,
                timestampUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                appVersion = Application.version,
                connectedPlayers = NetworkManager != null ? NetworkManager.ConnectedClientsIds.Count : 0,
                durationSeconds = dur,
                averageFps = _cliFrameCount / dur,
                p99FrameTimeMs = p99,
                avgCombatSimCpuMs = _cliSimCpuSamples > 0 ? (float)(_cliSimCpuSumMs / _cliSimCpuSamples) : 0f,
                processManagedHeapDeltaBytes = Math.Max(0L, GC.GetTotalMemory(false) - _cliSimGcStart),
                combatSimGcMeasurementAvailable = false,
                combatSimGcAllocBytes = -1L,
                hostTxPayloadPerRecipientBytes = remoteClients > 0 ? AggregateHostTxBytes / remoteClients : 0,
                aggregateHostTxPayloadBytes = AggregateHostTxBytes,
                clientTxPayloadBytes = clientTx,
                initialSyncBurstBytes = InitialSyncBurstBytes,
                eventDrivenTxBytes = EventDrivenTxBytes,
                periodicHealthTxBytes = PeriodicHealthTxBytes,
                transportOverheadBytesAvailable = false,
                shotsFired = TotalShotsFired,
                hitsScored = TotalHitsScored,
                totalDamageDealt = TotalDamageDealt,
                targetsNeutralized = TargetsNeutralized,
                vehiclesNeutralized = VehiclesNeutralized,
                localPlayerHp = localV != null ? (IsServer && localV.ServerHealthSim != null ? localV.ServerHealthSim.CurrentHp : localV.DisplayCurrentHp) : -1,
                localPlayerNeutralized = localV != null && (IsServer && localV.ServerHealthSim != null ? localV.ServerHealthSim.IsNeutralized : localV.IsDisplayNeutralized),
                minVehicleHpObserved = minVehHp,
                arenaResetEpoch = _arenaResetEpoch,
                droppedIntentInjected = dropped,
                badProtocolCount = badProto,
                reservedFlagsCount = resFlags,
                rateLimitedCount = rateLim,
                staleOrDuplicateCount = stale,
                redundantPressEchoCount = redEcho,
                unauthorizedCount = unauth,
                duplicateHitEventsClient = ClientDuplicateHits,
                hpMeasurementAvailable = hpAvail,
                hpSamplesCompared = hpSamples,
                hpDesyncCount = hpAvail ? hpDesync : -1,
                hpTransientDelayCount = hpTransient,
                arenaResetCount = ArenaResetCount,
                processRssBytes = rss,
                errorCount = _errorCount,
                firstError = _firstError,
                scenarioPassed = _errorCount == 0,
                failureReason = _errorCount == 0 ? string.Empty : _firstError
            };

            string dir = Path.GetDirectoryName(_cliOutputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_cliOutputPath, JsonUtility.ToJson(report, true));
            Debug.Log($"[CombatNet] Wrote metrics report to {_cliOutputPath}");
        }
    }
}
