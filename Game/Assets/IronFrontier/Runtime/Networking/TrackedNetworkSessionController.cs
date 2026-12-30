using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace IronFrontier.Networking
{
    [Serializable]
    public sealed class TrackedNetworkMetricsReport
    {
        public string role;
        public string peerId;
        public bool roleConfirmedConnected;
        public int expectedPlayerCount;
        public string timestampUtc;
        public string measurementStartUtc;
        public string measurementEndUtc;
        public string unityVersion;
        public string deviceModel;
        public string graphicsDeviceName;
        public int windowWidth;
        public int windowHeight;
        public int renderWidth;
        public int renderHeight;
        public int targetFrameRate;
        public int vSyncCount;
        public ushort port;
        public ulong localClientId;
        public int connectedPlayerCount;
        public int spawnedVehicleCount;
        public float durationSeconds;
        public int sampleCount;
        public int totalFrameCount;
        public bool samplesTruncated;
        public float averageFps;
        public float averageFrameTimeMs;
        public float minFrameTimeMs;
        public float maxFrameTimeMs;
        public float p99FrameTimeMs;
        public float onePercentLowFps;
        public float measuredServerTickRateHz;
        public float measuredCommandTxRateHz;
        public float perVehicleSnapshotPubRateHz;
        public float aggregateSnapshotPubRateHz;
        public float snapshotPublishRateConfiguredHz;
        public float appTxBytesPerSec;
        public float appRxBytesPerSec;
        public float appTxMessagesPerSec;
        public float appRxMessagesPerSec;
        public long appTxTotalBytes;
        public long appRxTotalBytes;
        public bool actualTransportPacketsAvailable;
        public bool transportOverheadBytesAvailable;
        public float avgSimTickCpuMs;
        public float avgPresentationFrameCpuMs;
        public long simGcAllocBytes;
        public long currentRttMs;
        public bool rttAvailable;
        public float maxAuthoritativeOverlapMeters;
        public float maxPresentationOverlapMeters;
        public float overlapToleranceMeters;
        public float localTurretYawDeg;
        public float localBarrelPitchDeg;
        public float localDesiredAimYawDeg;
        public float localDesiredAimPitchDeg;
        public float avgAimErrorDeg;
        public float minObservedRemoteTurretDeltaDeg;
        public float maxObservedRemoteTurretDeltaDeg;
        public float maxObservedRemoteTurretSweepDeg;
        public float minObservedRemoteBarrelPitchDeg;
        public float maxObservedRemoteBarrelPitchDeg;
        public int invalidCommandCount;
        public int unauthorizedCommandCount;
        public int nonFiniteCommandCount;
        public int outOfRangeCommandCount;
        public int staleSequenceCommandCount;
        public int rateLimitedCommandCount;
        public int peerDisconnectEvents;
        public int reconnectEvents;
        public int unhandledErrorCount;
        public string firstErrorMessage;
        public long totalAllocatedMemoryBytes;
        public long totalReservedMemoryBytes;
        public long gcTotalMemoryBytes;
        public bool soakComplete;
        public string soakFailureReason;
    }

    /// <summary>
    /// Loopback-only (127.0.0.1:7777, max 3 players) NGO 3.2.1 session controller for TrackedNetworkTest (IF-007).
    /// Keeps legacy NetworkSessionController and NetworkTest completely untouched.
    /// Drives all spawned TrackedNetworkVehicleAuthority instances deterministically on a single 60 Hz
    /// NetworkTickSystem.Tick in ascending NetworkObjectId order with immediate footprint updates.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrackedNetworkSessionController : MonoBehaviour
    {
        public const string LoopbackAddress = "127.0.0.1";
        public const ushort DefaultPort = 7777;
        public const float OverlapToleranceM = 0.001f;

        [Header("Scene Dependencies")]
        [SerializeField] private NetworkManager networkManager;
        [SerializeField] private UnityTransport transport;
        [SerializeField] private TrackedAimCameraController aimCamera;
        [SerializeField] private PlayerInputReader inputReader;

        [Header("Session Settings")]
        [SerializeField] private ushort port = DefaultPort;
        [SerializeField] [Range(1, 3)] private int maxPlayers = 3;
        [SerializeField] private Vector3[] spawnPositions =
        {
            new Vector3(-10f, 0f, 0f),
            new Vector3(10f, 0f, 0f),
            new Vector3(0f, 0f, -14f)
        };
        [SerializeField] private float[] spawnYawDegrees = { 0f, 0f, 0f };
        [SerializeField] private float snapshotPublishRateHz = 30f;
        [SerializeField] private bool useDynamicVehicleContact = true;
        [SerializeField] private VehicleContactProfile contactProfile = new VehicleContactProfile();

        private readonly List<TrackedNetworkVehicleAuthority> _vehicles = new List<TrackedNetworkVehicleAuthority>(4);
        private readonly List<VehicleFootprint> _sharedFootprints = new List<VehicleFootprint>(4);
        private readonly List<VehicleContactEntry> _contactEntries = new List<VehicleContactEntry>(10);
        private VehicleContactResult _lastContactResult;
        public VehicleContactResult LastContactResult => _lastContactResult;
        public VehicleContactProfile ContactProfile => contactProfile;
        private readonly float[] _frameSamples = new float[65536];
        private readonly Stopwatch _simWatch = new Stopwatch();
        private readonly Stopwatch _presWatch = new Stopwatch();

        private bool _tickSubscribed;
        private int _nextSpawnIndex;
        private int _serverTickCount;
        private double _simCpuTotalMs;
        private double _presCpuTotalMs;
        private long _simGcBytesTotal;
        private int _peerDisconnectEvents;
        private int _reconnectEvents;
        private int _unhandledErrorCount;
        private string _firstErrorMessage = string.Empty;
        private float _maxAuthOverlap;
        private float _maxVisOverlap;
        private double _aimErrSum;
        private int _aimErrSamples;
        private float _maxRemoteTurretDelta;
        private float _minRemoteTurretDelta = 999f;
        private float _maxRemoteTurretSweep;
        private float _minRemoteBarrelPitch = 999f;
        private float _maxRemoteBarrelPitch = -999f;
        private readonly Dictionary<ulong, float> _lastRemoteTurretYaw = new Dictionary<ulong, float>(4);
        private readonly Dictionary<ulong, float> _remoteTurretSweep = new Dictionary<ulong, float>(4);

        // CLI automation & barrier state
        private bool _cliActive;
        private string _cliRole = string.Empty;
        private string _cliPeerId = "host";
        private string _cliScenario = string.Empty;
        private string _cliBarrierDir = string.Empty;
        private string _cliMetricsPath = string.Empty;
        private string _cliCapturePath = string.Empty;
        private float _cliWarmupSec = 3f;
        private float _cliMeasureSec = 10f;
        private float _cliConnectTimeoutSec = 35f;
        private float _cliReconnectAtSec = -1f;
        private float _cliQuitAfterSec = -1f;
        private int _cliExpectedPlayers = 3;
        private int _cliTargetFps = 60;
        private bool _cliQuitOnDisconnect;
        private bool _cliProbeRogue;
        private bool _cliProbeInvalid;
        private bool _cliProbesSent;
        private bool _cliReconnectDone;
        private bool _cliReconnectSignalWritten;
        private bool _cliMeasureStarted;
        private bool _cliReportWritten;
        private bool _cliWaitingDone;
        private bool _cliReadyWritten;
        private bool _cliWarmupStarted;
        private float _cliWarmupStartTime;
        private bool _cliShotDone;
        private bool _everConfirmedConnected;
        private string _cliFailureReason = string.Empty;
        private float _cliStartTime;
        private float _cliMeasureStartTime;
        private float _cliMeasureElapsed;
        private int _cliSampleCount;
        private int _cliTotalFrames;
        private bool _cliSamplesTruncated;
        private string _cliMeasureStartUtc = string.Empty;
        private bool _deferredReconnect;
        private float _deferredReconnectTime;
        private bool _autoAimEnabled;

        public NetworkSessionRole Role { get; private set; } = NetworkSessionRole.Disconnected;
        public TrackedNetworkVehicleAuthority LocalVehicle { get; private set; }
        public event Action<TrackedNetworkVehicleAuthority> LocalVehicleChanged;
        public int MaxPlayers => maxPlayers;
        public int ConnectedPlayerCount => networkManager != null && networkManager.IsServer ? networkManager.ConnectedClientsIds.Count : (_vehicles.Count > 0 ? _vehicles.Count : 0);
        public int SpawnedVehicleCount => _vehicles.Count;
        public string LastStatusMessage { get; private set; } = "Disconnected";
        public float MaxAuthoritativeOverlapMeters => _maxAuthOverlap;
        public int UnhandledErrorCount => _unhandledErrorCount;
        public int TotalRejectedCommands
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < _vehicles.Count; i++) if (_vehicles[i] != null) sum += _vehicles[i].RejectedCommandCount;
                return sum;
            }
        }
        public float AppTxBytesPerSec => ComputeTotalAppRate(tx: true);
        public float AppRxBytesPerSec => ComputeTotalAppRate(tx: false);

        public void Configure(
            NetworkManager nm,
            UnityTransport utp,
            TrackedAimCameraController cam,
            PlayerInputReader reader,
            ushort listenPort = DefaultPort,
            int maxPeerCount = 3)
        {
            networkManager = nm;
            transport = utp;
            aimCamera = cam;
            inputReader = reader;
            port = listenPort;
            maxPlayers = Mathf.Clamp(maxPeerCount, 1, 3);
        }

        public void SetSpawnConfiguration(Vector3[] positions, float[] yawDegrees)
        {
            spawnPositions = positions;
            spawnYawDegrees = yawDegrees;
        }

        /// <summary>
        /// Selects an unobstructed, non-overlapping respawn pose for an existing vehicle entity.
        /// Returns false when every configured and fallback slot is occupied (never spawns inside tanks/walls).
        /// </summary>
        public bool TrySelectSafeRespawnPosition(
            TrackedNetworkVehicleAuthority selfVeh,
            LayerMask obstacleMask,
            out Vector3 spawnPos,
            out float spawnYaw)
        {
            spawnPos = Vector3.zero;
            spawnYaw = 0f;
            if (spawnPositions == null || spawnPositions.Length == 0) return false;

            VehicleSimulationConfig cfg = selfVeh != null && selfVeh.VehicleProfile != null
                ? selfVeh.VehicleProfile.ToFootprintConfig()
                : GetConfiguredFootprintConfig();
            ulong selfId = selfVeh != null ? selfVeh.NetworkObjectId : 0UL;
            Vector3 boxHalf = new Vector3(cfg.footprintHalfWidth, cfg.collisionBoxHalfHeight, cfg.footprintHalfLength);

            int startIdx = _nextSpawnIndex % spawnPositions.Length;
            _nextSpawnIndex++;

            // 1. Check configured spawn points first.
            for (int k = 0; k < spawnPositions.Length; k++)
            {
                int idx = (startIdx + k) % spawnPositions.Length;
                Vector3 candidate = spawnPositions[idx];
                float yaw = spawnYawDegrees != null && idx < spawnYawDegrees.Length ? spawnYawDegrees[idx] : 0f;
                if (TryResolveRespawnPose(candidate, yaw, selfId, cfg, boxHalf, obstacleMask, out Vector3 snapped))
                {
                    spawnPos = snapped;
                    spawnYaw = yaw;
                    return true;
                }
            }

            // 2. Fallback ring around first spawn point.
            Vector3 anchor = spawnPositions[0];
            for (int r = 1; r <= 3; r++)
            {
                float radius = r * 12f;
                for (int a = 0; a < 8; a++)
                {
                    float rad = (a * 45f) * Mathf.Deg2Rad;
                    Vector3 candidate = anchor + new Vector3(Mathf.Cos(rad) * radius, 0f, Mathf.Sin(rad) * radius);
                    if (TryResolveRespawnPose(candidate, 0f, selfId, cfg, boxHalf, obstacleMask, out Vector3 snapped))
                    {
                        spawnPos = snapped;
                        spawnYaw = 0f;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Environment-only obstacle layer mask (excludes Terrain layer 8 and Vehicle layer 10 so
        /// sloped terrain never causes false spawn rejection; vehicle overlap is checked via exact SAT).
        /// </summary>
        public const int EnvironmentObstacleLayerMask = 1 << 9;
        public const int GroundRaycastLayerMask = 1 << 8; // Terrain ground only (never snap respawn onto obstacle roofs)

        public static bool IsRespawnEnvironmentBoxClear(Vector3 groundPos, float yaw, Vector3 boxHalf, int rawObstacleMask)
        {
            int envOnlyMask = rawObstacleMask & EnvironmentObstacleLayerMask;
            if (envOnlyMask == 0) return true;
            return !Physics.CheckBox(groundPos + Vector3.up * (boxHalf.y + 0.35f), boxHalf, Quaternion.Euler(0f, yaw, 0f), envOnlyMask, QueryTriggerInteraction.Ignore);
        }

        private bool IsRespawnPoseClear(
            Vector3 candidate,
            float yaw,
            ulong selfId,
            VehicleSimulationConfig cfg,
            Vector3 boxHalf,
            LayerMask obstacleMask)
        {
            return TryResolveRespawnPose(candidate, yaw, selfId, cfg, boxHalf, obstacleMask, out _);
        }

        private bool TryResolveRespawnPose(
            Vector3 candidate,
            float yaw,
            ulong selfId,
            VehicleSimulationConfig cfg,
            Vector3 boxHalf,
            LayerMask obstacleMask,
            out Vector3 groundSnapped)
        {
            groundSnapped = candidate;
            if (Physics.Raycast(candidate + Vector3.up * 25f, Vector3.down, out RaycastHit hit, 60f, GroundRaycastLayerMask, QueryTriggerInteraction.Ignore))
            {
                groundSnapped = hit.point;
            }
            var fp = VehicleFootprint.FromPose(selfId, groundSnapped, yaw, cfg);
            for (int i = 0; i < _vehicles.Count; i++)
            {
                TrackedNetworkVehicleAuthority other = _vehicles[i];
                if (other == null || other.NetworkObjectId == selfId) continue;
                if (VehicleFootprintCollision.TryComputeOverlap(fp, other.GetAuthoritativeFootprint(), cfg.collisionSkin + 0.5f, out _, out _))
                    return false;
            }
            return IsRespawnEnvironmentBoxClear(groundSnapped, yaw, boxHalf, obstacleMask.value);
        }

        private VehicleSimulationConfig GetConfiguredFootprintConfig()
        {
            if (networkManager != null && networkManager.NetworkConfig != null && networkManager.NetworkConfig.PlayerPrefab != null)
            {
                var prefabAuth = networkManager.NetworkConfig.PlayerPrefab.GetComponent<TrackedNetworkVehicleAuthority>();
                if (prefabAuth != null && prefabAuth.VehicleProfile != null)
                {
                    return prefabAuth.VehicleProfile.ToFootprintConfig();
                }
            }
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null && _vehicles[i].VehicleProfile != null)
                {
                    return _vehicles[i].VehicleProfile.ToFootprintConfig();
                }
            }
            return new TrackedVehicleProfile().ToFootprintConfig();
        }

        public bool TrySelectSafeSpawnPosition(out Vector3 chosenPos, out float chosenYaw)
        {
            chosenPos = Vector3.zero;
            chosenYaw = 0f;
            if (spawnPositions == null || spawnPositions.Length == 0) return false;

            VehicleSimulationConfig cfg = GetConfiguredFootprintConfig();

            for (int offset = 0; offset < spawnPositions.Length; offset++)
            {
                int idx = (_nextSpawnIndex + offset) % spawnPositions.Length;
                Vector3 candidate = spawnPositions[idx];
                float yaw = (spawnYawDegrees != null && idx < spawnYawDegrees.Length) ? spawnYawDegrees[idx] : 0f;
                var candFp = VehicleFootprint.FromPose(999999UL, candidate, yaw, cfg);

                bool blocked = false;
                for (int v = 0; v < _vehicles.Count; v++)
                {
                    if (_vehicles[v] == null) continue;
                    VehicleFootprint other = _vehicles[v].GetAuthoritativeFootprint();
                    if (VehicleFootprintCollision.TryComputeOverlap(candFp, other, 0.25f, out _, out _))
                    {
                        blocked = true;
                        break;
                    }
                }

                if (!blocked)
                {
                    _nextSpawnIndex = (idx + 1) % spawnPositions.Length;
                    chosenPos = candidate;
                    chosenYaw = yaw;
                    return true;
                }
            }

            return false;
        }

        public void RegisterVehicle(TrackedNetworkVehicleAuthority v)
        {
            if (v == null || _vehicles.Contains(v)) return;
            v.SetSnapshotPublishRateHz(snapshotPublishRateHz);
            _vehicles.Add(v);
            _vehicles.Sort((a, b) => a.NetworkObjectId.CompareTo(b.NetworkObjectId));
            if (v.IsOwner)
            {
                LocalVehicle = v;
                LocalVehicleChanged?.Invoke(v);
            }
        }

        public void UnregisterVehicle(TrackedNetworkVehicleAuthority v)
        {
            _vehicles.Remove(v);
            if (v != null && v == LocalVehicle)
            {
                LocalVehicle = null;
                LocalVehicleChanged?.Invoke(null);
            }
        }

        public bool StartHostSession()
        {
            if (networkManager == null || transport == null) return false;
            Application.runInBackground = true;
            transport.SetConnectionData(forceOverrideCommandLineArgs: true, LoopbackAddress, port, LoopbackAddress);
            networkManager.NetworkConfig.ConnectionApproval = true;
            networkManager.ConnectionApprovalCallback = HandleConnectionApproval;
            bool ok = networkManager.StartHost();
            Role = ok ? NetworkSessionRole.Host : NetworkSessionRole.Disconnected;
            LastStatusMessage = ok ? $"Hosting {LoopbackAddress}:{port}" : "Host start failed (port busy?)";
            if (ok)
            {
                _everConfirmedConnected = true;
                EnsureTickSubscription();
                Debug.Log($"[IF-007 Net] Host started on {LoopbackAddress}:{port} (maxPlayers={maxPlayers}).");
            }
            return ok;
        }

        public bool StartClientSession()
        {
            if (networkManager == null || transport == null) return false;
            Application.runInBackground = true;
            transport.SetConnectionData(forceOverrideCommandLineArgs: true, LoopbackAddress, port, LoopbackAddress);
            bool ok = networkManager.StartClient();
            Role = ok ? NetworkSessionRole.Connecting : NetworkSessionRole.Disconnected;
            LastStatusMessage = ok ? $"Connecting {LoopbackAddress}:{port}" : "Client start failed";
            return ok;
        }

        public void ReconnectAsClient()
        {
            if (networkManager == null) return;
            _reconnectEvents++;
            networkManager.Shutdown();
            _deferredReconnect = true;
            _deferredReconnectTime = Time.realtimeSinceStartup + 0.5f;
        }

        public void ShutdownSession()
        {
            if (networkManager != null && (networkManager.IsListening || networkManager.ShutdownInProgress))
            {
                networkManager.Shutdown();
            }
            UnsubscribeTick();
            Role = NetworkSessionRole.Disconnected;
            LastStatusMessage = "Disconnected";
        }

        public bool TryGetCurrentRttMs(out long rttMs)
        {
            rttMs = -1;
            if (networkManager == null || transport == null || !networkManager.IsClient || networkManager.IsServer) return false;
            rttMs = (long)transport.GetCurrentRtt(NetworkManager.ServerClientId);
            return true;
        }

        public static bool ShouldWaitForAllPeersBeforeShutdown(string scenario, bool isHost)
        {
            return !(string.Equals(scenario, "host-shutdown", StringComparison.OrdinalIgnoreCase) && isHost);
        }

        private void HandleConnectionApproval(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            if (networkManager.ConnectedClientsIds.Count >= maxPlayers)
            {
                response.Approved = false;
                response.CreatePlayerObject = false;
                response.Reason = $"Session full (max {maxPlayers} players).";
                Debug.Log($"[IF-007 Net] Rejected client {request.ClientNetworkId}: {response.Reason}");
                return;
            }

            if (!TrySelectSafeSpawnPosition(out Vector3 spawnPos, out float spawnYaw))
            {
                response.Approved = false;
                response.CreatePlayerObject = false;
                response.Reason = "No clear spawn position available.";
                Debug.LogWarning($"[IF-007 Net] Rejected client {request.ClientNetworkId}: {response.Reason}");
                return;
            }

            response.Approved = true;
            response.CreatePlayerObject = true;
            response.Position = spawnPos;
            response.Rotation = Quaternion.Euler(0f, spawnYaw, 0f);
        }

        private void Awake()
        {
            if (networkManager == null) networkManager = FindAnyObjectByType<NetworkManager>();
            if (transport == null && networkManager != null) transport = networkManager.GetComponent<UnityTransport>();
            if (aimCamera == null) aimCamera = FindAnyObjectByType<TrackedAimCameraController>();
            if (inputReader == null) inputReader = FindAnyObjectByType<PlayerInputReader>();
            Application.logMessageReceived += HandleLogMessage;
        }

        private void Start()
        {
            if (networkManager != null)
            {
                networkManager.OnClientConnectedCallback += HandleClientConnected;
                networkManager.OnClientDisconnectCallback += HandleClientDisconnected;
            }

            ParseCliArgs();
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= HandleLogMessage;
            UnsubscribeTick();
            if (networkManager != null)
            {
                networkManager.OnClientConnectedCallback -= HandleClientConnected;
                networkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
            }
        }

        private void HandleLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error)
            {
                _unhandledErrorCount++;
                if (string.IsNullOrEmpty(_firstErrorMessage)) _firstErrorMessage = condition;
            }
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (networkManager != null && clientId == networkManager.LocalClientId && !networkManager.IsServer)
            {
                Role = NetworkSessionRole.Client;
                _everConfirmedConnected = true;
                LastStatusMessage = $"Connected (clientId={clientId})";
                Debug.Log($"[IF-007 Net] Connected as ClientId={clientId}.");
            }
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            _peerDisconnectEvents++;
            if (networkManager != null && !networkManager.IsServer && clientId == networkManager.LocalClientId && !_deferredReconnect)
            {
                Role = NetworkSessionRole.Disconnected;
                string reason = networkManager.DisconnectReason;
                LastStatusMessage = string.IsNullOrEmpty(reason) ? "Disconnected from host." : reason;
                Debug.Log($"[IF-007 Net] Local client disconnected: {LastStatusMessage}");
                if (_cliActive && _cliQuitOnDisconnect && !_cliReportWritten)
                {
                    WriteMetricsReport(soakComplete: false);
                    WriteBarrierDone(ok: true);
                    Application.Quit(0);
                }
            }
        }

        private void EnsureTickSubscription()
        {
            if (_tickSubscribed || networkManager == null || networkManager.NetworkTickSystem == null) return;
            networkManager.NetworkTickSystem.Tick += HandleServerTick;
            _tickSubscribed = true;
        }

        private void UnsubscribeTick()
        {
            if (!_tickSubscribed || networkManager == null || networkManager.NetworkTickSystem == null) return;
            networkManager.NetworkTickSystem.Tick -= HandleServerTick;
            _tickSubscribed = false;
        }

        private void HandleServerTick()
        {
            if (networkManager == null || !networkManager.IsServer) return;
            float fixedDt = 1f / 60f;
            _vehicles.Sort((a, b) => a.NetworkObjectId.CompareTo(b.NetworkObjectId));
            _sharedFootprints.Clear();
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null) _sharedFootprints.Add(_vehicles[i].GetAuthoritativeFootprint());
            }

            long g0 = GC.GetAllocatedBytesForCurrentThread();
            _simWatch.Restart();
            bool useContact = useDynamicVehicleContact && contactProfile != null && contactProfile.enabled && _vehicles.Count >= 2;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                TrackedNetworkVehicleAuthority v = _vehicles[i];
                if (v == null || !v.IsSpawned) continue;
                TrackedVehicleSimulator vSim = v.AuthoritativeVehicleSimulator;
                if (vSim != null) vSim.DeferDynamicVelocityStop = useContact;
                v.StepServerTick(fixedDt, _sharedFootprints, publishImmediately: !useContact);
                _sharedFootprints[i] = v.GetAuthoritativeFootprint();
            }

            if (useContact)
            {
                _contactEntries.Clear();
                for (int i = 0; i < _vehicles.Count; i++)
                {
                    TrackedNetworkVehicleAuthority v = _vehicles[i];
                    if (v == null || !v.IsSpawned) continue;
                    TrackedVehicleSimulator vSim = v.AuthoritativeVehicleSimulator;
                    if (vSim == null) continue;
                    _contactEntries.Add(new VehicleContactEntry(v.NetworkObjectId, vSim, v.IsServerCombatLockout));
                }
                VehicleContactResolver.ResolveAll(_contactEntries, contactProfile, out _lastContactResult);
                for (int i = 0; i < _vehicles.Count; i++)
                {
                    TrackedNetworkVehicleAuthority v = _vehicles[i];
                    if (v == null || !v.IsSpawned) continue;
                    v.FinalizeAndPublishServerTick();
                }
            }
            _simWatch.Stop();

            if (_cliMeasureStarted)
            {
                _serverTickCount++;
                _simCpuTotalMs += _simWatch.Elapsed.TotalMilliseconds;
                _simGcBytesTotal += GC.GetAllocatedBytesForCurrentThread() - g0;
            }
        }

        private void Update()
        {
            if (_deferredReconnect && networkManager != null && !networkManager.IsListening && !networkManager.ShutdownInProgress && Time.realtimeSinceStartup >= _deferredReconnectTime)
            {
                _deferredReconnect = false;
                StartClientSession();
            }

            // Track overlaps & aim convergence continuously once vehicles exist.
            if (_vehicles.Count > 0)
            {
                MeasurePairwiseOverlapsAndAim();
            }

            if (_cliActive)
            {
                UpdateCliDriver();
            }
        }

        private void MeasurePairwiseOverlapsAndAim()
        {
            VehicleSimulationConfig fallbackCfg = GetConfiguredFootprintConfig();
            double presFrameSum = 0.0;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                TrackedNetworkVehicleAuthority a = _vehicles[i];
                if (a == null) continue;
                presFrameSum += a.LastPresentationMs;
                if (_cliMeasureStarted && a.IsOwner)
                {
                    _aimErrSum += a.PresentedState.Turret.AngularErrorDeg;
                    _aimErrSamples++;
                }
                if (_cliMeasureStarted && !a.IsOwner)
                {
                    float tYaw = a.PresentedState.Turret.TurretYawLocalDeg;
                    float bPitch = a.PresentedState.Turret.BarrelPitchLocalDeg;
                    if (tYaw < _minRemoteTurretDelta) _minRemoteTurretDelta = tYaw;
                    if (tYaw > _maxRemoteTurretDelta) _maxRemoteTurretDelta = tYaw;
                    if (bPitch < _minRemoteBarrelPitch) _minRemoteBarrelPitch = bPitch;
                    if (bPitch > _maxRemoteBarrelPitch) _maxRemoteBarrelPitch = bPitch;

                    ulong oid = a.NetworkObjectId;
                    if (_lastRemoteTurretYaw.TryGetValue(oid, out float prevYaw))
                    {
                        float step = Mathf.Abs(Mathf.DeltaAngle(prevYaw, tYaw));
                        float accum = _remoteTurretSweep.TryGetValue(oid, out float existing) ? existing + step : step;
                        _remoteTurretSweep[oid] = accum;
                        if (accum > _maxRemoteTurretSweep) _maxRemoteTurretSweep = accum;
                    }
                    _lastRemoteTurretYaw[oid] = tYaw;
                }

                for (int j = i + 1; j < _vehicles.Count; j++)
                {
                    TrackedNetworkVehicleAuthority b = _vehicles[j];
                    if (b == null) continue;
                    if (VehicleFootprintCollision.TryComputeOverlap(a.GetAuthoritativeFootprint(), b.GetAuthoritativeFootprint(), 0f, out float authD, out _))
                    {
                        if (authD > _maxAuthOverlap) _maxAuthOverlap = authD;
                    }
                    VehicleSimulationConfig cfgA = a.VehicleProfile != null ? a.VehicleProfile.ToFootprintConfig() : fallbackCfg;
                    VehicleSimulationConfig cfgB = b.VehicleProfile != null ? b.VehicleProfile.ToFootprintConfig() : fallbackCfg;
                    var fpA = VehicleFootprint.FromPose(a.NetworkObjectId, a.transform.position, a.transform.eulerAngles.y, cfgA);
                    var fpB = VehicleFootprint.FromPose(b.NetworkObjectId, b.transform.position, b.transform.eulerAngles.y, cfgB);
                    if (VehicleFootprintCollision.TryComputeOverlap(fpA, fpB, 0f, out float visD, out _))
                    {
                        if (visD > _maxVisOverlap) _maxVisOverlap = visD;
                    }
                }
            }

            if (_cliMeasureStarted)
            {
                _presCpuTotalMs += presFrameSum;
            }
        }

        private void ParseCliArgs()
        {
            if (Application.isEditor) return;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-ironfrontier-tracked-net-host": _cliActive = true; _cliRole = "host"; break;
                    case "-ironfrontier-tracked-net-client": _cliActive = true; _cliRole = "client"; break;
                    case "-ironfrontier-tracked-net-peer-id" when i + 1 < args.Length: _cliPeerId = args[++i]; break;
                    case "-ironfrontier-tracked-net-scenario" when i + 1 < args.Length: _cliScenario = args[++i]; break;
                    case "-ironfrontier-tracked-net-barrier" when i + 1 < args.Length: _cliBarrierDir = args[++i]; break;
                    case "-ironfrontier-tracked-net-metrics" when i + 1 < args.Length: _cliMetricsPath = args[++i]; break;
                    case "-ironfrontier-tracked-net-capture" when i + 1 < args.Length: _cliCapturePath = args[++i]; break;
                    case "-ironfrontier-tracked-net-port" when i + 1 < args.Length: ushort.TryParse(args[++i], out port); break;
                    case "-ironfrontier-tracked-net-warmup" when i + 1 < args.Length: float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliWarmupSec); break;
                    case "-ironfrontier-tracked-net-measure" when i + 1 < args.Length: float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliMeasureSec); break;
                    case "-ironfrontier-tracked-net-expected" when i + 1 < args.Length: int.TryParse(args[++i], out _cliExpectedPlayers); break;
                    case "-ironfrontier-tracked-net-target-fps" when i + 1 < args.Length: int.TryParse(args[++i], out _cliTargetFps); break;
                    case "-ironfrontier-tracked-net-snapshot-hz" when i + 1 < args.Length: float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out snapshotPublishRateHz); break;
                    case "-ironfrontier-tracked-net-reconnect-at" when i + 1 < args.Length: float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliReconnectAtSec); break;
                    case "-ironfrontier-tracked-net-quit-after" when i + 1 < args.Length: float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliQuitAfterSec); break;
                    case "-ironfrontier-tracked-net-quit-on-disconnect": _cliQuitOnDisconnect = true; break;
                    case "-ironfrontier-tracked-net-probe-rogue-rpc": _cliProbeRogue = true; break;
                    case "-ironfrontier-tracked-net-probe-invalid-cmd": _cliProbeInvalid = true; break;
                    case "-ironfrontier-tracked-net-autoaim": _autoAimEnabled = true; break;
                }
            }

            if (!_cliActive) return;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = _cliTargetFps;
            Application.runInBackground = true;
            _cliStartTime = Time.realtimeSinceStartup;

            if (_cliRole == "host") StartHostSession();
            else if (_cliRole == "client") StartClientSession();
        }

        private void UpdateCliDriver()
        {
            if (_cliReportWritten)
            {
                if (_cliWaitingDone && CanProceedToShutdown())
                {
                    ShutdownSession();
                    Application.Quit(0);
                }
                return;
            }

            if (_cliQuitAfterSec > 0f && Time.realtimeSinceStartup - _cliStartTime >= _cliQuitAfterSec)
            {
                WriteMetricsReport(soakComplete: false);
                WriteBarrierDone(ok: true);
                ShutdownSession();
                Application.Quit(0);
                return;
            }

            bool allReady = (Role == NetworkSessionRole.Host || Role == NetworkSessionRole.Client) && _vehicles.Count >= _cliExpectedPlayers;
            if (!_cliReadyWritten && allReady)
            {
                _cliReadyWritten = true;
                if (!string.IsNullOrEmpty(_cliBarrierDir))
                {
                    Directory.CreateDirectory(_cliBarrierDir);
                    File.WriteAllText(Path.Combine(_cliBarrierDir, $"ready-{_cliPeerId}.json"), $"{{\"peer\":\"{_cliPeerId}\",\"vehicles\":{_vehicles.Count}}}", new UTF8Encoding(false));
                }
            }

            if (!_cliReadyWritten && Time.realtimeSinceStartup - _cliStartTime > _cliConnectTimeoutSec)
            {
                _unhandledErrorCount++;
                _firstErrorMessage = "Timed out waiting for expected connected vehicles.";
                _cliFailureReason = _firstErrorMessage;
                WriteMetricsReport(soakComplete: false);
                WriteBarrierDone(ok: false);
                ShutdownSession();
                Application.Quit(1);
                return;
            }

            if (!_cliMeasureStarted)
            {
                if (!_cliReadyWritten) return;

                if (_cliRole == "host" && !string.IsNullOrEmpty(_cliBarrierDir))
                {
                    string sigPath = Path.Combine(_cliBarrierDir, "measure-start.signal");
                    if (!File.Exists(sigPath))
                    {
                        bool allPeersReady =
                            File.Exists(Path.Combine(_cliBarrierDir, "ready-host.json")) &&
                            File.Exists(Path.Combine(_cliBarrierDir, "ready-client1.json")) &&
                            File.Exists(Path.Combine(_cliBarrierDir, "ready-client2.json"));
                        if (!allPeersReady)
                        {
                            if (Time.realtimeSinceStartup - _cliStartTime > _cliConnectTimeoutSec)
                            {
                                _unhandledErrorCount++;
                                _firstErrorMessage = "Host timed out waiting for ready signals from all peers.";
                                _cliFailureReason = _firstErrorMessage;
                                WriteMetricsReport(soakComplete: false);
                                WriteBarrierDone(ok: false);
                                ShutdownSession();
                                Application.Quit(1);
                            }
                            return;
                        }

                        if (!_cliWarmupStarted)
                        {
                            _cliWarmupStarted = true;
                            _cliWarmupStartTime = Time.realtimeSinceStartup;
                            return;
                        }
                        if (Time.realtimeSinceStartup - _cliWarmupStartTime < _cliWarmupSec)
                        {
                            return;
                        }

                        File.WriteAllText(sigPath, $"{{\"startUtc\":\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\"}}", new UTF8Encoding(false));
                    }
                }

                bool go = string.IsNullOrEmpty(_cliBarrierDir) || File.Exists(Path.Combine(_cliBarrierDir, "measure-start.signal"));
                if (go)
                {
                    _cliMeasureStarted = true;
                    _cliMeasureStartTime = Time.realtimeSinceStartup;
                    _cliMeasureStartUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                    _serverTickCount = 0;
                    _simCpuTotalMs = 0.0;
                    _presCpuTotalMs = 0.0;
                    _simGcBytesTotal = 0;
                    _maxAuthOverlap = 0f;
                    _maxVisOverlap = 0f;
                    _aimErrSum = 0.0;
                    _aimErrSamples = 0;
                    _minRemoteTurretDelta = 999f;
                    _maxRemoteTurretDelta = 0f;
                    _maxRemoteTurretSweep = 0f;
                    _minRemoteBarrelPitch = 999f;
                    _maxRemoteBarrelPitch = -999f;
                    _lastRemoteTurretYaw.Clear();
                    _remoteTurretSweep.Clear();
                    for (int i = 0; i < _vehicles.Count; i++) if (_vehicles[i] != null) _vehicles[i].ResetTelemetryCounters();
                }
                return;
            }

            float fdt = Time.unscaledDeltaTime;
            _cliMeasureElapsed += fdt;
            _cliTotalFrames++;
            if (_cliSampleCount < _frameSamples.Length) _frameSamples[_cliSampleCount++] = fdt;
            else _cliSamplesTruncated = true;

            // Deterministic driving + turret articulation script (exercises yaw wraparound 359->1 & elevation -8/+20).
            TrackedNetworkVehicleAuthority ownVeh = FindOwnVehicle();
            if (ownVeh != null && (_autoAimEnabled || !string.IsNullOrEmpty(_cliScenario)))
            {
                float t = _cliMeasureElapsed;
                bool isCollision = _cliScenario == "collision-3way";
                Vector2 move;
                bool brake = false;
                if (isCollision)
                {
                    if (t < 6.0f)
                    {
                        // Actively steer toward world origin (0, 0, 0) from (-10,0,0), (10,0,0), (0,0,-14) for genuine 3-way contact!
                        Vector3 toCenter = new Vector3(-ownVeh.transform.position.x, 0f, -ownVeh.transform.position.z);
                        float dist = toCenter.magnitude;
                        float targetYaw = Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg;
                        float yawErr = Mathf.DeltaAngle(ownVeh.transform.eulerAngles.y, targetYaw);
                        float steer = Mathf.Clamp(yawErr / 25f, -1f, 1f);
                        move = new Vector2(steer, dist > 2.2f ? 0.85f : 0.4f);
                    }
                    else if (t < 9.5f)
                    {
                        // Reverse cleanly away from near-contact.
                        move = new Vector2(0f, -0.65f);
                    }
                    else
                    {
                        move = Vector2.zero;
                        brake = true;
                    }
                }
                else
                {
                    move = new Vector2(Mathf.Sin(t * 0.45f) * 0.45f, (t % 12f) < 6f ? 0.65f : -0.45f);
                    brake = (t % 12f) > 5.2f && (t % 12f) < 5.9f;
                }

                float peerPhase = _cliPeerId == "host" ? 0f : (_cliPeerId == "client1" ? 120f : 240f);
                // Smoothly sweep through 0/360 wraparound and full elevation band.
                float targetAimYaw = Mathf.Repeat(peerPhase + t * 28f, 360f);
                float targetAimPitch = Mathf.Sin(t * 0.7f + peerPhase * 0.01f) * 14f;
                ownVeh.SetAutoDriveAndAim(true, move, brake, true, targetAimYaw, targetAimPitch);
            }

            // Optional disconnect/reconnect test.
            if (!_cliReconnectDone && _cliReconnectAtSec > 0f && _cliMeasureElapsed >= _cliReconnectAtSec && _cliRole == "client")
            {
                _cliReconnectDone = true;
                ReconnectAsClient();
            }
            if (_cliReconnectDone && !_cliReconnectSignalWritten && !_deferredReconnect && Role == NetworkSessionRole.Client && _vehicles.Count >= _cliExpectedPlayers)
            {
                _cliReconnectSignalWritten = true;
                if (!string.IsNullOrEmpty(_cliBarrierDir))
                {
                    Directory.CreateDirectory(_cliBarrierDir);
                    File.WriteAllText(Path.Combine(_cliBarrierDir, $"reconnect-done-{_cliPeerId}.json"), $"{{\"peer\":\"{_cliPeerId}\",\"ok\":true}}", new UTF8Encoding(false));
                }
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Optional real remote RPC security probes (dev builds + loopback only).
            if (!_cliProbesSent && (_cliProbeRogue || _cliProbeInvalid) && _cliMeasureElapsed >= 1.0f && _cliRole == "client")
            {
                _cliProbesSent = true;
                SendDiagnosticProbes();
            }
#endif

            if (!_cliShotDone && !string.IsNullOrEmpty(_cliCapturePath) && _cliMeasureElapsed >= Mathf.Min(_cliMeasureSec * 0.5f, 4f))
            {
                _cliShotDone = true;
                Directory.CreateDirectory(Path.GetDirectoryName(_cliCapturePath));
                ScreenCapture.CaptureScreenshot(_cliCapturePath);
            }

            bool reconnectReady = !_cliReconnectDone || _cliReconnectSignalWritten;
            if (_cliMeasureElapsed >= _cliMeasureSec && reconnectReady)
            {
                bool ok = _unhandledErrorCount == 0 && !_cliSamplesTruncated;
                if (!ok && string.IsNullOrEmpty(_cliFailureReason))
                {
                    _cliFailureReason = _cliSamplesTruncated ? "Sample buffer truncated." : _firstErrorMessage;
                }
                WriteMetricsReport(soakComplete: ok);
                WriteBarrierDone(ok: ok);
                _cliWaitingDone = true;
                if (CanProceedToShutdown())
                {
                    ShutdownSession();
                    Application.Quit(0);
                }
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void SendDiagnosticProbes()
        {
            TrackedNetworkVehicleAuthority own = FindOwnVehicle();
            uint baseSeq = 50000;
            if (_cliProbeRogue)
            {
                for (int i = 0; i < _vehicles.Count; i++)
                {
                    TrackedNetworkVehicleAuthority target = _vehicles[i];
                    if (target == null || target.IsOwner) continue;
                    // Send rogue drive AND rogue aim RPCs targeting another player's vehicle!
                    target.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, 1f, 1f, false, true, 180f, 15f), isLoopback: true);
                    target.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, -1f, -0.5f, true, true, 270f, -8f), isLoopback: true);
                    target.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, 0.5f, 0f, false, true, 45f, 12f), isLoopback: true);
                }
            }
            if (_cliProbeInvalid && own != null)
            {
                own.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, float.NaN, 0f, false, true, 0f, 0f), isLoopback: true);
                own.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, 0f, float.PositiveInfinity, false, true, 0f, 0f), isLoopback: true);
                own.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, 0f, 0f, false, true, float.NaN, 0f), isLoopback: true);
                own.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, 0f, 0f, false, true, 0f, float.NegativeInfinity), isLoopback: true);
                own.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, 5.0f, 0f, false, true, 0f, 0f), isLoopback: true);
                own.SubmitRawCommandForTest(new TrackedAimDriveCommand(baseSeq++, 0f, 0f, false, true, 0f, 95f), isLoopback: true);
                // Reserved command flag bit (0x04) must be rejected without silent truncation.
                var reservedFlagCmd = TrackedVehicleCommandNet.FromCommand(new TrackedAimDriveCommand(baseSeq++, 0f, 0f, false, true, 45f, 0f));
                reservedFlagCmd.Flags |= 0x04;
                own.SubmitRawCommandNetForTest(in reservedFlagCmd, isLoopback: true);
                // Stale sequence (1 < current)
                own.SubmitRawCommandForTest(new TrackedAimDriveCommand(1, 1f, 0f, false, true, 90f, 0f), isLoopback: true);
                // Rate-limit burst (160 rapid commands)
                for (uint k = 0; k < 160; k++)
                {
                    own.SubmitRawCommandForTest(new TrackedAimDriveCommand(60000 + k, 0f, 0f, false, true, k % 360, 0f), isLoopback: true);
                }
            }
        }
#endif

        private TrackedNetworkVehicleAuthority FindOwnVehicle()
        {
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null && _vehicles[i].IsOwner) return _vehicles[i];
            }
            return null;
        }

        private float ComputeTotalAppRate(bool tx)
        {
            float dur = Mathf.Max(0.1f, _cliMeasureElapsed);
            long bytes = 0;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] == null) continue;
                bytes += tx ? _vehicles[i].AppTxBytes : _vehicles[i].AppRxBytes;
            }
            return bytes / dur;
        }

        private void WriteBarrierDone(bool ok)
        {
            if (string.IsNullOrEmpty(_cliBarrierDir)) return;
            Directory.CreateDirectory(_cliBarrierDir);
            File.WriteAllText(Path.Combine(_cliBarrierDir, $"done-{_cliPeerId}.json"), $"{{\"peer\":\"{_cliPeerId}\",\"ok\":{(ok ? "true" : "false")}}}", new UTF8Encoding(false));
        }

        private bool CanProceedToShutdown()
        {
            if (string.IsNullOrEmpty(_cliBarrierDir)) return true;
            if (!ShouldWaitForAllPeersBeforeShutdown(_cliScenario, _cliRole == "host")) return true;
            string[] expected = { "host", "client1", "client2" };
            for (int i = 0; i < expected.Length; i++)
            {
                if (!File.Exists(Path.Combine(_cliBarrierDir, $"done-{expected[i]}.json"))) return false;
            }
            return true;
        }

        private void WriteMetricsReport(bool soakComplete)
        {
            _cliReportWritten = true;
            if (string.IsNullOrEmpty(_cliMetricsPath)) return;

            Array.Sort(_frameSamples, 0, _cliSampleCount);
            float dur = Mathf.Max(0.001f, _cliMeasureElapsed);
            float sumMs = 0f;
            for (int i = 0; i < _cliSampleCount; i++) sumMs += _frameSamples[i] * 1000f;
            float avgMs = _cliSampleCount > 0 ? sumMs / _cliSampleCount : 0f;
            float minMs = _cliSampleCount > 0 ? _frameSamples[0] * 1000f : 0f;
            float maxMs = _cliSampleCount > 0 ? _frameSamples[_cliSampleCount - 1] * 1000f : 0f;
            float p99Ms = _cliSampleCount > 0 ? _frameSamples[Mathf.Clamp(Mathf.CeilToInt(_cliSampleCount * 0.99f) - 1, 0, _cliSampleCount - 1)] * 1000f : 0f;
            int slowN = Mathf.Max(1, Mathf.CeilToInt(_cliSampleCount * 0.01f));
            float slowSum = 0f;
            for (int i = Mathf.Max(0, _cliSampleCount - slowN); i < _cliSampleCount; i++) slowSum += _frameSamples[i] * 1000f;
            float low1 = slowSum > 0.0001f ? 1000f / (slowSum / slowN) : 0f;

            long txB = 0, rxB = 0;
            int txM = 0, rxM = 0, sentCmd = 0, pubSnap = 0;
            int rej = 0, unauth = 0, nonFin = 0, range = 0, stale = 0, rate = 0;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                TrackedNetworkVehicleAuthority v = _vehicles[i];
                if (v == null) continue;
                txB += v.AppTxBytes; rxB += v.AppRxBytes;
                txM += v.AppTxMessages; rxM += v.AppRxMessages;
                sentCmd += v.SentCommandsCount; pubSnap += v.PublishedSnapshotsCount;
                rej += v.RejectedCommandCount; unauth += v.UnauthorizedCount;
                nonFin += v.NonFiniteCount; range += v.OutOfRangeCount;
                stale += v.StaleSequenceCount; rate += v.RateLimitedCount;
            }

            TrackedNetworkVehicleAuthority own = FindOwnVehicle();
            bool rttOk = TryGetCurrentRttMs(out long rtt);
            var report = new TrackedNetworkMetricsReport
            {
                role = Role.ToString(),
                peerId = _cliPeerId,
                roleConfirmedConnected = _everConfirmedConnected,
                expectedPlayerCount = _cliExpectedPlayers,
                timestampUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                measurementStartUtc = _cliMeasureStartUtc,
                measurementEndUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                deviceModel = SystemInfo.deviceModel,
                graphicsDeviceName = SystemInfo.graphicsDeviceName,
                windowWidth = Screen.width,
                windowHeight = Screen.height,
                renderWidth = aimCamera != null && aimCamera.CameraComponent != null ? aimCamera.CameraComponent.pixelWidth : Screen.width,
                renderHeight = aimCamera != null && aimCamera.CameraComponent != null ? aimCamera.CameraComponent.pixelHeight : Screen.height,
                targetFrameRate = Application.targetFrameRate,
                vSyncCount = QualitySettings.vSyncCount,
                port = port,
                localClientId = networkManager != null ? networkManager.LocalClientId : 0,
                connectedPlayerCount = ConnectedPlayerCount,
                spawnedVehicleCount = _vehicles.Count,
                durationSeconds = _cliMeasureElapsed,
                sampleCount = _cliSampleCount,
                totalFrameCount = _cliTotalFrames,
                samplesTruncated = _cliSamplesTruncated,
                averageFps = _cliTotalFrames / dur,
                averageFrameTimeMs = avgMs,
                minFrameTimeMs = minMs,
                maxFrameTimeMs = maxMs,
                p99FrameTimeMs = p99Ms,
                onePercentLowFps = low1,
                measuredServerTickRateHz = _serverTickCount / dur,
                measuredCommandTxRateHz = sentCmd / dur,
                perVehicleSnapshotPubRateHz = _vehicles.Count > 0 ? (pubSnap / dur) / _vehicles.Count : 0f,
                aggregateSnapshotPubRateHz = pubSnap / dur,
                snapshotPublishRateConfiguredHz = snapshotPublishRateHz,
                appTxBytesPerSec = txB / dur,
                appRxBytesPerSec = rxB / dur,
                appTxMessagesPerSec = txM / dur,
                appRxMessagesPerSec = rxM / dur,
                appTxTotalBytes = txB,
                appRxTotalBytes = rxB,
                actualTransportPacketsAvailable = false,
                transportOverheadBytesAvailable = false,
                avgSimTickCpuMs = _serverTickCount > 0 ? (float)(_simCpuTotalMs / _serverTickCount) : 0f,
                avgPresentationFrameCpuMs = _cliTotalFrames > 0 ? (float)(_presCpuTotalMs / _cliTotalFrames) : 0f,
                simGcAllocBytes = _simGcBytesTotal,
                currentRttMs = rtt,
                rttAvailable = rttOk,
                maxAuthoritativeOverlapMeters = _maxAuthOverlap,
                maxPresentationOverlapMeters = _maxVisOverlap,
                overlapToleranceMeters = OverlapToleranceM,
                localTurretYawDeg = own != null ? own.PresentedState.Turret.TurretYawLocalDeg : 0f,
                localBarrelPitchDeg = own != null ? own.PresentedState.Turret.BarrelPitchLocalDeg : 0f,
                localDesiredAimYawDeg = own != null ? own.PresentedState.Turret.DesiredAimYawWorldDeg : 0f,
                localDesiredAimPitchDeg = own != null ? own.PresentedState.Turret.DesiredAimPitchWorldDeg : 0f,
                avgAimErrorDeg = _aimErrSamples > 0 ? (float)(_aimErrSum / _aimErrSamples) : 0f,
                minObservedRemoteTurretDeltaDeg = _minRemoteTurretDelta < 900f ? _minRemoteTurretDelta : 0f,
                maxObservedRemoteTurretDeltaDeg = _maxRemoteTurretDelta,
                maxObservedRemoteTurretSweepDeg = _maxRemoteTurretSweep,
                minObservedRemoteBarrelPitchDeg = _minRemoteBarrelPitch < 900f ? _minRemoteBarrelPitch : 0f,
                maxObservedRemoteBarrelPitchDeg = _maxRemoteBarrelPitch > -900f ? _maxRemoteBarrelPitch : 0f,
                invalidCommandCount = rej,
                unauthorizedCommandCount = unauth,
                nonFiniteCommandCount = nonFin,
                outOfRangeCommandCount = range,
                staleSequenceCommandCount = stale,
                rateLimitedCommandCount = rate,
                peerDisconnectEvents = _peerDisconnectEvents,
                reconnectEvents = _reconnectEvents,
                unhandledErrorCount = _unhandledErrorCount,
                firstErrorMessage = _firstErrorMessage,
                totalAllocatedMemoryBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong(),
                totalReservedMemoryBytes = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong(),
                gcTotalMemoryBytes = GC.GetTotalMemory(false),
                soakComplete = soakComplete,
                soakFailureReason = _cliFailureReason
            };

            Directory.CreateDirectory(Path.GetDirectoryName(_cliMetricsPath));
            File.WriteAllText(_cliMetricsPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
        }
    }
}
