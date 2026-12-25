using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace IronFrontier.Networking
{
    public enum NetworkSessionRole
    {
        Disconnected,
        Host,
        Client,
        Connecting
    }

    [Serializable]
    public sealed class NetworkMetricsReport
    {
        public string role;
        public string peerId;
        public bool roleConfirmedConnected;
        public int expectedPlayerCount;
        public string timestampUtc;
        public string measurementStartUtc;
        public string measurementEndUtc;
        public string unityVersion;
        public string operatingSystem;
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
        public string onePercentLowMethod;
        public long totalAllocatedMemoryBytes;
        public long totalReservedMemoryBytes;
        public long gcTotalMemoryBytes;
        public long processMemoryBytes;
        public bool processMemoryAvailable;
        public float measuredServerTickRateHz;
        public float measuredCommandTxRateHz;
        public float measuredStatePubRateHz;
        public long currentRttMs;
        public bool rttAvailable;
        public int invalidCommandCount;
        public int unauthorizedCommandCount;
        public int nonFiniteCommandCount;
        public int outOfRangeCommandCount;
        public int staleSequenceCommandCount;
        public int rateLimitedCommandCount;
        public int peerDisconnectEvents;
        public int reconnectEvents;
        public bool anyAuthoritativeVehicleOverlap;
        public float maxAuthoritativeOverlapMeters;
        public float finalAuthoritativeOverlapMeters;
        public bool anyPresentationVehicleOverlap;
        public float maxPresentationOverlapMeters;
        public float finalPresentationOverlapMeters;
        public float overlapToleranceMeters;
        public int unhandledErrorCount;
        public string firstErrorMessage;
        public bool soakCompleted;
        public string soakFailureReason;
        public int diagnosticProbesSent;
        public string vehicleStatesSummary;
        public string perVehicleBreakdown;
    }

    /// <summary>
    /// Loopback-only (127.0.0.1) session lifecycle manager for IF-004 NetworkTest.
    /// - Drives the single server-side 60 Hz NetworkTickSystem callback in deterministic ascending
    ///   NetworkObjectId order so vehicle-to-vehicle collisions always resolve against current
    ///   authoritative states (never stale interpolated client visuals).
    /// - Validates spawn positions against both occupied authoritative vehicle footprints and static
    ///   environment colliders so joining/reconnecting players never spawn overlapping.
    /// - Tracks totalFrameCount independently from preallocated sample storage (131,072 samples)
    ///   with accurate truncation reporting and optional per-frame pose trace export.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetworkSessionController : MonoBehaviour
    {
        public const string LoopbackAddress = "127.0.0.1";
        public const ushort DefaultPort = 7777;
        public const int DefaultMaxPlayers = 3;
        public const float OverlapToleranceMeters = 0.001f;
        public const int MaxFrameSamples = 131072;
        private const int MaxTraceSamples = 16384;

        private enum CliPhase
        {
            Inactive,
            WaitingForPeers,
            WarmingUp,
            Measuring,
            WaitingForPeersDone,
            Completed,
            Failed
        }

        private struct FrameTraceEntry
        {
            public int Frame;
            public float Elapsed;
            public float DtMs;
            public Vector3 AuthPos;
            public float AuthYaw;
            public Vector3 VisPos;
            public float VisYaw;
            public Vector3 CamPos;
            public uint Tick;
            public int IsServer;
            public int IsOwner;
        }

        [Header("Dependencies")]
        [SerializeField] private NetworkManager networkManager;
        [SerializeField] private UnityTransport unityTransport;
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private ThirdPersonOrbitCamera orbitCamera;

        [Header("Session Settings")]
        [SerializeField] private ushort port = DefaultPort;
        [SerializeField] [Range(1, 8)] private int maxPlayers = DefaultMaxPlayers;
        [SerializeField] private LayerMask spawnObstacleMask = 1 << 9;
        [SerializeField] private Vector3[] spawnPositions =
        {
            new Vector3(-8f, 0f, 0f),
            new Vector3(8f, 0f, 0f),
            new Vector3(0f, 0f, -10f)
        };
        [SerializeField] private float[] spawnYaws = { 0f, 0f, 0f };

        private static readonly Vector3[] FallbackSpawnOffsets =
        {
            new Vector3(0f, 0f, -8f),
            new Vector3(-8f, 0f, -8f),
            new Vector3(8f, 0f, -8f),
            new Vector3(-16f, 0f, 0f),
            new Vector3(16f, 0f, 0f),
            new Vector3(-16f, 0f, -8f),
            new Vector3(16f, 0f, -8f),
            new Vector3(0f, 0f, -16f),
            new Vector3(-8f, 0f, -16f),
            new Vector3(8f, 0f, -16f),
            new Vector3(0f, 0f, 0f)
        };

        private readonly List<NetworkVehicleAuthority> _spawnedVehicles = new List<NetworkVehicleAuthority>(4);
        private readonly List<VehicleFootprint> _authoritativeFootprints = new List<VehicleFootprint>(4);
        private readonly List<VehicleFootprint> _presentationFootprints = new List<VehicleFootprint>(4);
        private readonly Collider[] _spawnOverlapBuffer = new Collider[8];

        private bool _callbacksRegistered;
        private bool _serverTickSubscribed;
        private int _nextSpawnIndex;
        private NetworkSessionRole _role = NetworkSessionRole.Disconnected;
        private string _lastError = string.Empty;
        private NetworkVehicleAuthority _localVehicle;
        private bool _previousRunInBackground;
        private bool _pendingReconnectStart;

        // Preallocated frame statistics buffers (mirrors EnvironmentBenchmarkRunner methodology).
        private readonly float[] _frameSamples = new float[MaxFrameSamples];
        private readonly float[] _sortedFrameSamples = new float[MaxFrameSamples];
        private readonly FrameTraceEntry[] _traceSamples = new FrameTraceEntry[MaxTraceSamples];
        private int _sampleCount;
        private int _totalFrameCount;
        private bool _samplesTruncated;
        private int _traceCount;

        // CLI verification / metrics / barrier state (active only when explicit CLI flags are passed).
        private bool _cliAutoDrive;
        private Vector2 _cliAutoDriveInput;
        private float _cliQuitAfterSeconds;
        private string _cliCapturePath;
        private float _cliCaptureAtSeconds = -1f;
        private string _cliMetricsPath;
        private string _cliTracePath;
        private int _cliTargetFps;
        private bool _hasCliTargetFps;
        private string _cliBarrierDir;
        private string _cliPeerId = "peer";
        private string[] _cliExpectedPeers = { "host", "client1", "client2" };
        private int _cliWaitPlayers;
        private float _cliWarmupSeconds = 5f;
        private float _cliMeasureSeconds;
        private float _cliConnectTimeoutSeconds = 30f;
        private string _cliScenario = "none";
        private bool _cliRequireContinuous;
        private bool _cliQuitOnDisconnect;
        private bool _cliProbeRogueRpc;
        private bool _cliProbeInvalidCmd;
        private float _cliReconnectAfterSeconds = -1f;
        private bool _cliReconnectTriggered;
        private bool _cliReconnectConfirmed;
        private bool _cliProbesExecuted;
        private int _diagnosticProbesSent;
        private bool _cliLogSubscribed;
        private bool _wasEverConnected;
        private int _peerDisconnectEvents;
        private int _reconnectEvents;
        private int _unhandledErrorCount;
        private string _firstErrorMessage = string.Empty;
        private float _peakAuthOverlapMeters;
        private float _peakVisOverlapMeters;
        private string _measurementStartUtc = string.Empty;
        private string _measurementEndUtc = string.Empty;
        private bool _soakCompleted;
        private string _soakFailureReason = string.Empty;
        private CliPhase _cliPhase = CliPhase.Inactive;
        private float _cliPhaseElapsed;
        private bool _readyFileWritten;
        private float _cliElapsed;
        private bool _cliCaptured;
        private bool _cliMetricsWritten;
        private int _startServerTicks;
        private int _startSentCommands;
        private int _startPublishedStates;
        private float _metricsStartTime;
        private bool _metricsStarted;
        private int _warmNormalFrames;

        public NetworkSessionRole Role => _role;
        public string LastError => _lastError;
        public ushort Port => port;
        public int MaxPlayers => maxPlayers;
        public int PeerDisconnectEvents => _peerDisconnectEvents;
        public int ReconnectEvents => _reconnectEvents;
        public int UnhandledErrorCount => _unhandledErrorCount;
        public float PeakAuthoritativeOverlapMeters => _peakAuthOverlapMeters;
        public float PeakPresentationOverlapMeters => _peakVisOverlapMeters;
        public bool SoakCompleted => _soakCompleted;
        public NetworkVehicleAuthority LocalVehicle => _localVehicle;
        public IReadOnlyList<NetworkVehicleAuthority> SpawnedVehicles => _spawnedVehicles;
        public int ConnectedPlayerCount => networkManager != null && networkManager.IsServer
            ? networkManager.ConnectedClientsIds.Count
            : (_role == NetworkSessionRole.Client && networkManager != null && networkManager.IsConnectedClient
                ? _spawnedVehicles.Count
                : 0);
        public ulong LocalClientId => networkManager != null ? networkManager.LocalClientId : 0;
        public bool IsRttAvailable => networkManager != null && unityTransport != null && networkManager.IsClient && !networkManager.IsServer;
        public ulong CurrentRttMs
        {
            get
            {
                if (!IsRttAvailable)
                {
                    return 0;
                }

                return unityTransport.GetCurrentRtt(NetworkManager.ServerClientId);
            }
        }

        public int TotalRejectedCommands
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < _spawnedVehicles.Count; i++)
                {
                    if (_spawnedVehicles[i] != null)
                    {
                        sum += _spawnedVehicles[i].RejectedCommandCount;
                    }
                }

                return sum;
            }
        }

        public void Configure(
            NetworkManager manager,
            UnityTransport transport,
            PlayerInputReader reader,
            ThirdPersonOrbitCamera cameraController,
            ushort listenPort = DefaultPort,
            int maxPlayerCount = DefaultMaxPlayers)
        {
            networkManager = manager;
            unityTransport = transport;
            inputReader = reader;
            orbitCamera = cameraController;
            port = listenPort;
            maxPlayers = Mathf.Clamp(maxPlayerCount, 1, 8);
        }

        public void SetPort(ushort listenPort)
        {
            port = listenPort;
        }

        public bool StartHost()
        {
            _lastError = string.Empty;
            if (!EnsureDependencies())
            {
                return false;
            }

            if (networkManager.IsListening)
            {
                _lastError = "Session is already active.";
                return false;
            }

            ConfigureLoopbackTransport();
            RegisterCallbacks();
            _nextSpawnIndex = 0;
            _spawnedVehicles.Clear();
            _authoritativeFootprints.Clear();
            _localVehicle = null;

            bool started;
            try
            {
                started = networkManager.StartHost();
            }
            catch (Exception ex)
            {
                _lastError = $"Host failed to start on {LoopbackAddress}:{port}: {ex.Message}";
                UnregisterCallbacks();
                _role = NetworkSessionRole.Disconnected;
                Debug.LogWarning($"[IronFrontier.Net] {_lastError}");
                return false;
            }

            if (!started)
            {
                _lastError = $"Host failed to bind {LoopbackAddress}:{port} (port may already be in use).";
                UnregisterCallbacks();
                _role = NetworkSessionRole.Disconnected;
                Debug.LogWarning($"[IronFrontier.Net] {_lastError}");
                return false;
            }

            SubscribeServerTick();
            _role = NetworkSessionRole.Host;
            Debug.Log($"[IronFrontier.Net] Host started on {LoopbackAddress}:{port} (TickRate={networkManager.NetworkConfig.TickRate}Hz, maxPlayers={maxPlayers}).");
            return true;
        }

        public bool StartClient()
        {
            _lastError = string.Empty;
            if (!EnsureDependencies())
            {
                return false;
            }

            if (networkManager.IsListening)
            {
                _lastError = "Session is already active.";
                return false;
            }

            ConfigureLoopbackTransport();
            RegisterCallbacks();
            _spawnedVehicles.Clear();
            _authoritativeFootprints.Clear();
            _localVehicle = null;

            bool started;
            try
            {
                started = networkManager.StartClient();
            }
            catch (Exception ex)
            {
                _lastError = $"Client failed to start connecting to {LoopbackAddress}:{port}: {ex.Message}";
                UnregisterCallbacks();
                _role = NetworkSessionRole.Disconnected;
                Debug.LogWarning($"[IronFrontier.Net] {_lastError}");
                return false;
            }

            if (!started)
            {
                _lastError = $"Client failed to start connecting to {LoopbackAddress}:{port}.";
                UnregisterCallbacks();
                _role = NetworkSessionRole.Disconnected;
                Debug.LogWarning($"[IronFrontier.Net] {_lastError}");
                return false;
            }

            _role = NetworkSessionRole.Connecting;
            Debug.Log($"[IronFrontier.Net] Client connecting to {LoopbackAddress}:{port}.");
            return true;
        }

        public void Disconnect()
        {
            Shutdown();
        }

        public void Shutdown()
        {
            _pendingReconnectStart = false;
            UnsubscribeServerTick();
            if (networkManager != null && networkManager.IsListening)
            {
                networkManager.Shutdown();
            }

            UnregisterCallbacks();
            _spawnedVehicles.Clear();
            _authoritativeFootprints.Clear();
            _presentationFootprints.Clear();
            _localVehicle = null;
            _role = NetworkSessionRole.Disconnected;
            _nextSpawnIndex = 0;

            if (inputReader != null)
            {
                inputReader.ClearAllInput();
            }

            if (orbitCamera != null)
            {
                orbitCamera.Configure(null, inputReader, shouldManageCursor: false);
            }

            Debug.Log("[IronFrontier.Net] Session shut down; state reset.");
        }

        public bool ReconnectAsClient()
        {
            _reconnectEvents++;
            Shutdown();
            if (networkManager != null && (networkManager.IsListening || networkManager.ShutdownInProgress))
            {
                // NGO finishes teardown asynchronously; defer StartClient until the next Update where ShutdownInProgress is false.
                _pendingReconnectStart = true;
                return true;
            }

            return StartClient();
        }

        /// <summary>
        /// Pure readiness predicate used by the IF-005 multi-process barrier and unit tests.
        /// Never treats Connecting or Disconnected states as ready for soak measurement.
        /// </summary>
        public static bool EvaluateBarrierReadiness(
            NetworkSessionRole role,
            int connectedPlayerCount,
            int spawnedVehicleCount,
            int expectedPlayers,
            bool hasLocalVehicle)
        {
            if (expectedPlayers <= 0)
            {
                return false;
            }

            bool roleConnected = role == NetworkSessionRole.Host || role == NetworkSessionRole.Client;
            return roleConnected &&
                   hasLocalVehicle &&
                   connectedPlayerCount >= expectedPlayers &&
                   spawnedVehicleCount >= expectedPlayers;
        }

        /// <summary>
        /// Pure soak pass/fail evaluator enforcing non-zero frames, full duration, untruncated samples,
        /// zero unhandled errors, and authoritative overlap tolerance.
        /// </summary>
        public static bool EvaluateSoakPass(
            bool roleConfirmedConnected,
            int totalFrameCount,
            float measuredDurationSeconds,
            float requiredDurationSeconds,
            bool samplesTruncated,
            int unhandledErrorCount,
            float maxAuthoritativeOverlapMeters,
            float overlapToleranceMeters,
            out string failureReason)
        {
            if (!roleConfirmedConnected)
            {
                failureReason = "Peer never reached connected ready state.";
                return false;
            }

            if (totalFrameCount <= 0)
            {
                failureReason = "Zero frames measured during connected interval.";
                return false;
            }

            if (measuredDurationSeconds + 0.05f < requiredDurationSeconds)
            {
                failureReason = $"Incomplete measurement duration ({measuredDurationSeconds:F2}s < {requiredDurationSeconds:F2}s).";
                return false;
            }

            if (samplesTruncated)
            {
                failureReason = "Frame sample buffer truncated during measurement.";
                return false;
            }

            if (unhandledErrorCount > 0)
            {
                failureReason = $"Encountered {unhandledErrorCount} unhandled error(s)/exception(s).";
                return false;
            }

            if (maxAuthoritativeOverlapMeters > overlapToleranceMeters)
            {
                failureReason = $"Authoritative vehicle overlap exceeded tolerance ({maxAuthoritativeOverlapMeters:F4}m > {overlapToleranceMeters:F4}m).";
                return false;
            }

            failureReason = string.Empty;
            return true;
        }

        /// <summary>
        /// Returns whether a peer must wait for every expected peer to flush its done report
        /// before shutting down the transport. Only Host in host-shutdown disconnects
        /// intentionally before clients finish.
        /// </summary>
        public static bool ShouldWaitForAllPeersBeforeShutdown(string scenario, NetworkSessionRole role)
        {
            return !(role == NetworkSessionRole.Host &&
                     string.Equals(scenario, "host-shutdown", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Computes frame statistics cleanly from totalFrameCount (never capped sampleCount)
        /// and stored samples (with explicit samplesTruncated reporting). Public for unit tests.
        /// </summary>
        public static void ComputeFrameStatistics(
            float[] samples,
            int sampleCount,
            int totalFrameCount,
            float durationSeconds,
            bool samplesTruncated,
            float[] sortScratch,
            out float averageFps,
            out float averageFrameTimeMs,
            out float minFrameTimeMs,
            out float maxFrameTimeMs,
            out float p99FrameTimeMs,
            out float onePercentLowFps)
        {
            float safeDuration = Mathf.Max(0.001f, durationSeconds);
            averageFps = totalFrameCount / safeDuration;

            if (sampleCount <= 0 || samples == null)
            {
                averageFrameTimeMs = 0f;
                minFrameTimeMs = 0f;
                maxFrameTimeMs = 0f;
                p99FrameTimeMs = 0f;
                onePercentLowFps = 0f;
                return;
            }

            int count = Mathf.Min(sampleCount, samples.Length);
            float[] sorted = sortScratch != null && sortScratch.Length >= count ? sortScratch : new float[count];
            float sum = 0f;
            float min = float.MaxValue;
            float max = 0f;
            for (int i = 0; i < count; i++)
            {
                float s = samples[i];
                sorted[i] = s;
                sum += s;
                if (s < min) min = s;
                if (s > max) max = s;
            }

            Array.Sort(sorted, 0, count);
            averageFrameTimeMs = (sum / count) * 1000f;
            minFrameTimeMs = min * 1000f;
            maxFrameTimeMs = max * 1000f;

            int p99Idx = Mathf.Clamp(Mathf.CeilToInt(count * 0.99f) - 1, 0, count - 1);
            p99FrameTimeMs = sorted[p99Idx] * 1000f;

            int slowestCount = Mathf.Max(1, Mathf.CeilToInt(count * 0.01f));
            float slowestSum = 0f;
            for (int i = count - slowestCount; i < count; i++)
            {
                slowestSum += sorted[i];
            }

            float slowestMeanMs = (slowestSum / slowestCount) * 1000f;
            onePercentLowFps = slowestMeanMs > 0.0001f ? 1000f / slowestMeanMs : 0f;
            _ = samplesTruncated;
        }

        public bool TrySelectSafeSpawnPosition(int preferredSlot, out Vector3 spawnPosition, out float yawDegrees)
        {
            spawnPosition = Vector3.zero;
            yawDegrees = 0f;
            RebuildAuthoritativeFootprints();

            var defaultConfig = new VehicleSimulationConfig
            {
                footprintHalfWidth = 1.75f,
                footprintHalfLength = 2.55f,
                collisionHeight = 1.2f,
                collisionBoxHalfHeight = 0.6f,
                collisionSkin = 0.08f
            };

            if (spawnPositions != null && spawnPositions.Length > 0)
            {
                int slotCount = spawnPositions.Length;
                int startSlot = ((preferredSlot % slotCount) + slotCount) % slotCount;
                for (int offset = 0; offset < slotCount; offset++)
                {
                    int idx = (startSlot + offset) % slotCount;
                    Vector3 candidate = spawnPositions[idx];
                    float candidateYaw = spawnYaws != null && idx < spawnYaws.Length ? spawnYaws[idx] : 0f;
                    if (IsSpawnClear(candidate, candidateYaw, defaultConfig))
                    {
                        spawnPosition = candidate;
                        yawDegrees = candidateYaw;
                        return true;
                    }
                }
            }

            for (int i = 0; i < FallbackSpawnOffsets.Length; i++)
            {
                Vector3 candidate = FallbackSpawnOffsets[i];
                if (IsSpawnClear(candidate, 0f, defaultConfig))
                {
                    spawnPosition = candidate;
                    yawDegrees = 0f;
                    return true;
                }
            }

            return false;
        }

        internal void NotifyVehicleSpawned(NetworkVehicleAuthority vehicle)
        {
            if (vehicle == null)
            {
                return;
            }

            if (!_spawnedVehicles.Contains(vehicle))
            {
                _spawnedVehicles.Add(vehicle);
            }

            if (vehicle.IsOwner)
            {
                _localVehicle = vehicle;
                vehicle.BindSessionDependencies(this, inputReader);
                if (orbitCamera != null)
                {
                    orbitCamera.Configure(vehicle.CameraTarget, inputReader, shouldManageCursor: true);
                }

                if (_cliAutoDrive)
                {
                    vehicle.SetAutoDriveOverride(true, _cliAutoDriveInput);
                }
            }
            else
            {
                vehicle.BindSessionDependencies(this, null);
            }

            RebuildAuthoritativeFootprints();
        }

        internal void NotifyVehicleDespawned(NetworkVehicleAuthority vehicle)
        {
            if (vehicle == null)
            {
                return;
            }

            _spawnedVehicles.Remove(vehicle);
            if (_localVehicle == vehicle)
            {
                _localVehicle = null;
                if (orbitCamera != null)
                {
                    orbitCamera.Configure(null, inputReader, shouldManageCursor: false);
                }
            }

            RebuildAuthoritativeFootprints();
        }

        private void Awake()
        {
            _previousRunInBackground = Application.runInBackground;
            // Host must keep stepping simulation and accepting remote commands while unfocused.
            Application.runInBackground = true;
            // Never set Time.timeScale = 0 for multiplayer pause.
            Time.timeScale = 1f;
        }

        private void Start()
        {
            ApplyCliArgsIfPresent();
        }

        private void OnDestroy()
        {
            if (_cliLogSubscribed)
            {
                Application.logMessageReceived -= HandleUnityLog;
                _cliLogSubscribed = false;
            }

            Shutdown();
            Application.runInBackground = _previousRunInBackground;
        }

        private void HandleUnityLog(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception)
            {
                return;
            }

            _unhandledErrorCount++;
            if (string.IsNullOrEmpty(_firstErrorMessage))
            {
                _firstErrorMessage = $"{type}: {condition}";
            }
        }

        private void Update()
        {
            if (_pendingReconnectStart && networkManager != null && !networkManager.IsListening && !networkManager.ShutdownInProgress)
            {
                _pendingReconnectStart = false;
                StartClient();
            }

            if (_cliPhase != CliPhase.Inactive)
            {
                UpdateBarrierCli();
                return;
            }

            if (networkManager == null || (_role != NetworkSessionRole.Host && _role != NetworkSessionRole.Client && _role != NetworkSessionRole.Connecting))
            {
                bool shouldExitRejected = (_cliQuitOnDisconnect || _cliQuitAfterSeconds > 0f) &&
                                          (_wasEverConnected || !string.IsNullOrEmpty(_lastError));
                if (shouldExitRejected && !string.IsNullOrEmpty(_cliMetricsPath) && !_cliMetricsWritten)
                {
                    _cliMetricsWritten = true;
                    WriteCliMetrics(_cliMetricsPath);
                    Application.Quit(_unhandledErrorCount == 0 ? 0 : 2);
                }

                return;
            }

            if (_cliQuitAfterSeconds <= 0f && string.IsNullOrEmpty(_cliCapturePath) && string.IsNullOrEmpty(_cliMetricsPath) && string.IsNullOrEmpty(_cliTracePath))
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            // Skip cold Metal/shader initialization stall frames before starting CLI measurement windows.
            if (!_metricsStarted)
            {
                if (_role == NetworkSessionRole.Host || _role == NetworkSessionRole.Client)
                {
                    if (dt < 0.5f)
                    {
                        _warmNormalFrames++;
                    }

                    if (_warmNormalFrames >= 2)
                    {
                        BeginMeasurementWindow();
                    }
                }
                else
                {
                    _cliElapsed += Mathf.Min(dt, 0.25f);
                }
            }
            else
            {
                _cliElapsed += dt;
                RecordFrameSample(dt);
                SampleRunningOverlaps();
            }

            if (!_cliCaptured && !string.IsNullOrEmpty(_cliCapturePath) && _cliElapsed >= Mathf.Max(2f, _cliQuitAfterSeconds - 1.0f))
            {
                CaptureScreenshotSafe(_cliCapturePath);
            }

            if (!_cliMetricsWritten && (!string.IsNullOrEmpty(_cliMetricsPath) || !string.IsNullOrEmpty(_cliTracePath)) &&
                _cliElapsed >= Mathf.Max(2f, _cliQuitAfterSeconds - 0.5f))
            {
                _cliMetricsWritten = true;
                if (_metricsStarted)
                {
                    _measurementEndUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                }

                if (!string.IsNullOrEmpty(_cliMetricsPath))
                {
                    WriteCliMetrics(_cliMetricsPath);
                }

                if (!string.IsNullOrEmpty(_cliTracePath))
                {
                    WriteCliTrace(_cliTracePath);
                }
            }

            if (_cliQuitAfterSeconds > 0f && _cliElapsed >= _cliQuitAfterSeconds)
            {
                Shutdown();
                Application.Quit(0);
            }
        }

        private void BeginMeasurementWindow()
        {
            _metricsStarted = true;
            _metricsStartTime = Time.unscaledTime;
            _measurementStartUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            _measurementEndUtc = string.Empty;
            _cliElapsed = 0f;
            _cliPhaseElapsed = 0f;
            _sampleCount = 0;
            _totalFrameCount = 0;
            _samplesTruncated = false;
            _traceCount = 0;
            _peakAuthOverlapMeters = 0f;
            _peakVisOverlapMeters = 0f;
            _startServerTicks = _localVehicle != null ? _localVehicle.ServerTicksExecuted : 0;
            _startSentCommands = _localVehicle != null ? _localVehicle.SentCommandsCount : 0;
            _startPublishedStates = _localVehicle != null ? _localVehicle.PublishedStatesCount : 0;
            SampleRunningOverlaps();
        }

        private void RecordFrameSample(float dt)
        {
            _totalFrameCount++;
            if (_sampleCount < _frameSamples.Length)
            {
                _frameSamples[_sampleCount] = dt;
                _sampleCount++;
            }
            else
            {
                _samplesTruncated = true;
            }
        }

        private void CaptureScreenshotSafe(string path)
        {
            if (_cliCaptured || string.IsNullOrEmpty(path))
            {
                return;
            }

            _cliCaptured = true;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            ScreenCapture.CaptureScreenshot(path);
            Debug.Log($"[IronFrontier.Net] Screenshot requested: {path}");
        }

        private void UpdateBarrierCli()
        {
            float dt = Time.unscaledDeltaTime;
            _cliPhaseElapsed += dt;
            int expectedPlayers = _cliWaitPlayers > 0 ? _cliWaitPlayers : maxPlayers;

            if (_cliPhase == CliPhase.WaitingForPeers)
            {
                if (EvaluateBarrierReadiness(_role, ConnectedPlayerCount, _spawnedVehicles.Count, expectedPlayers, _localVehicle != null))
                {
                    if (!_readyFileWritten)
                    {
                        _readyFileWritten = true;
                        TryWriteSignalFile($"ready-{_cliPeerId}.json",
                            $"{{\"peerId\":\"{_cliPeerId}\",\"role\":\"{_role}\",\"clientId\":{LocalClientId},\"players\":{ConnectedPlayerCount},\"vehicles\":{_spawnedVehicles.Count}}}");
                        Debug.Log($"[IronFrontier.Net] Barrier READY written for {_cliPeerId} ({ConnectedPlayerCount}/{expectedPlayers} players).");
                    }

                    if (_role == NetworkSessionRole.Host)
                    {
                        if (AllSignalFilesExist("ready-", _cliExpectedPeers))
                        {
                            TryWriteSignalFile("go.signal",
                                $"{{\"warmupSeconds\":{_cliWarmupSeconds.ToString(CultureInfo.InvariantCulture)},\"measureSeconds\":{_cliMeasureSeconds.ToString(CultureInfo.InvariantCulture)}}}");
                            _cliPhase = CliPhase.WarmingUp;
                            _cliPhaseElapsed = 0f;
                            _warmNormalFrames = 0;
                            Debug.Log("[IronFrontier.Net] All peers ready; Host issued go.signal.");
                        }
                    }
                    else if (SignalFileExists("go.signal"))
                    {
                        _cliPhase = CliPhase.WarmingUp;
                        _cliPhaseElapsed = 0f;
                        _warmNormalFrames = 0;
                        Debug.Log($"[IronFrontier.Net] {_cliPeerId} received go.signal; entering warmup.");
                    }
                }

                if (_cliPhase == CliPhase.WaitingForPeers && _cliPhaseElapsed >= _cliConnectTimeoutSeconds)
                {
                    FailBarrierCli($"Connection or peer readiness timeout after {_cliPhaseElapsed:F1}s (role={_role}, players={ConnectedPlayerCount}/{expectedPlayers}, vehicles={_spawnedVehicles.Count}).");
                }

                return;
            }

            if (_cliPhase == CliPhase.WarmingUp)
            {
                if (dt < 0.5f)
                {
                    _warmNormalFrames++;
                }

                if (_cliRequireContinuous && !EvaluateBarrierReadiness(_role, ConnectedPlayerCount, _spawnedVehicles.Count, expectedPlayers, _localVehicle != null))
                {
                    FailBarrierCli($"Lost connectivity during warmup (role={_role}, players={ConnectedPlayerCount}/{expectedPlayers}, vehicles={_spawnedVehicles.Count}).");
                    return;
                }

                if (_cliPhaseElapsed >= _cliWarmupSeconds && _warmNormalFrames >= 2)
                {
                    if (_role == NetworkSessionRole.Host)
                    {
                        TryWriteSignalFile("measure-start.signal", $"{{\"startUtc\":\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\"}}");
                        BeginMeasurementWindow();
                        _cliPhase = CliPhase.Measuring;
                        Debug.Log($"[IronFrontier.Net] Host issued measure-start.signal; measuring {_cliMeasureSeconds:F1}s.");
                    }
                    else if (SignalFileExists("measure-start.signal"))
                    {
                        BeginMeasurementWindow();
                        _cliPhase = CliPhase.Measuring;
                        Debug.Log($"[IronFrontier.Net] {_cliPeerId} started measuring {_cliMeasureSeconds:F1}s.");
                    }
                }

                if (_cliPhase == CliPhase.WarmingUp && _cliPhaseElapsed >= _cliWarmupSeconds + 30f)
                {
                    FailBarrierCli($"Timed out waiting for measure-start.signal after {_cliPhaseElapsed:F1}s.");
                }

                return;
            }

            if (_cliPhase == CliPhase.Measuring)
            {
                // In host-shutdown test, Client exits cleanly with metrics once Host disconnects it.
                if (_cliQuitOnDisconnect && _role == NetworkSessionRole.Disconnected && _wasEverConnected)
                {
                    FinalizeAndWriteBarrierReport(success: _unhandledErrorCount == 0, reason: string.Empty);
                    _cliPhase = CliPhase.Completed;
                    Shutdown();
                    Application.Quit(_unhandledErrorCount == 0 ? 0 : 2);
                    return;
                }

                if (_cliRequireContinuous && !EvaluateBarrierReadiness(_role, ConnectedPlayerCount, _spawnedVehicles.Count, expectedPlayers, _localVehicle != null))
                {
                    FailBarrierCli($"Unexpected disconnect or missing peer during continuous measurement at {_cliPhaseElapsed:F1}s (role={_role}, players={ConnectedPlayerCount}/{expectedPlayers}, vehicles={_spawnedVehicles.Count}).");
                    return;
                }

                RecordFrameSample(dt);
                _cliElapsed = _cliPhaseElapsed;
                SampleRunningOverlaps();
                ApplyScenarioControls(_cliPhaseElapsed);

                if (_cliReconnectAfterSeconds > 0f && !_cliReconnectTriggered && _cliPhaseElapsed >= _cliReconnectAfterSeconds)
                {
                    _cliReconnectTriggered = true;
                    Debug.Log($"[IronFrontier.Net] {_cliPeerId} executing scripted disconnect/reconnect at {_cliPhaseElapsed:F2}s.");
                    ReconnectAsClient();
                }

                if ((_cliProbeRogueRpc || _cliProbeInvalidCmd) && !_cliProbesExecuted && _cliPhaseElapsed >= 1.0f)
                {
                    _cliProbesExecuted = true;
                    ExecuteDiagnosticProbes();
                }

                float captureTrigger = _cliCaptureAtSeconds >= 0f
                    ? _cliCaptureAtSeconds
                    : Mathf.Max(0.5f, _cliMeasureSeconds - 2.0f);
                if (!_cliCaptured && !string.IsNullOrEmpty(_cliCapturePath) && _cliPhaseElapsed >= captureTrigger)
                {
                    CaptureScreenshotSafe(_cliCapturePath);
                }

                if (_cliPhaseElapsed >= _cliMeasureSeconds)
                {
                    float duration = Mathf.Max(0.001f, Time.unscaledTime - _metricsStartTime);
                    bool evalOk = true;
                    string evalReason = string.Empty;
                    if (_cliRequireContinuous)
                    {
                        evalOk = EvaluateSoakPass(
                            roleConfirmedConnected: true,
                            totalFrameCount: _totalFrameCount,
                            measuredDurationSeconds: duration,
                            requiredDurationSeconds: _cliMeasureSeconds,
                            samplesTruncated: _samplesTruncated,
                            unhandledErrorCount: _unhandledErrorCount,
                            maxAuthoritativeOverlapMeters: _peakAuthOverlapMeters,
                            overlapToleranceMeters: OverlapToleranceMeters,
                            out evalReason);
                    }
                    else if (_unhandledErrorCount > 0)
                    {
                        evalOk = false;
                        evalReason = $"Encountered {_unhandledErrorCount} unhandled error(s)/exception(s).";
                    }

                    FinalizeAndWriteBarrierReport(evalOk, evalReason);
                    TryWriteSignalFile($"done-{_cliPeerId}.json",
                        $"{{\"peerId\":\"{_cliPeerId}\",\"ok\":{(evalOk ? "true" : "false")},\"frames\":{_totalFrameCount},\"duration\":{duration.ToString("F3", CultureInfo.InvariantCulture)}}}");

                    if (ShouldWaitForAllPeersBeforeShutdown(_cliScenario, _role))
                    {
                        _cliPhase = CliPhase.WaitingForPeersDone;
                        _cliPhaseElapsed = 0f;
                        Debug.Log($"[IronFrontier.Net] {_cliPeerId} finished measuring (ok={evalOk}); waiting for all peer done signals.");
                    }
                    else
                    {
                        _cliPhase = evalOk ? CliPhase.Completed : CliPhase.Failed;
                        Debug.Log($"[IronFrontier.Net] Host executing graceful shutdown scenario (ok={evalOk}).");
                        Shutdown();
                        Application.Quit(evalOk ? 0 : 2);
                    }
                }

                return;
            }

            if (_cliPhase == CliPhase.WaitingForPeersDone)
            {
                if (AllSignalFilesExist("done-", _cliExpectedPeers))
                {
                    bool finalOk = _soakCompleted && _unhandledErrorCount == 0;
                    _cliPhase = finalOk ? CliPhase.Completed : CliPhase.Failed;
                    Debug.Log($"[IronFrontier.Net] All peer reports flushed; {_cliPeerId} shutting down (ok={finalOk}).");
                    Shutdown();
                    Application.Quit(finalOk ? 0 : 2);
                }
                else if (_cliPhaseElapsed >= 30f)
                {
                    Debug.LogWarning($"[IronFrontier.Net] {_cliPeerId} timed out waiting for peer done signals.");
                    _cliPhase = CliPhase.Failed;
                    Shutdown();
                    Application.Quit(2);
                }
            }
        }

        private void ApplyScenarioControls(float elapsed)
        {
            if (_localVehicle == null)
            {
                return;
            }

            if (string.Equals(_cliScenario, "soak", StringComparison.OrdinalIgnoreCase))
            {
                float t = elapsed % 30f;
                Vector2 cmd = Vector2.zero; // (steer, throttle)
                if (t < 4f)
                {
                    if (_cliPeerId == "host") cmd = new Vector2(0.75f, 0f);
                    else if (_cliPeerId == "client1") cmd = new Vector2(-0.75f, 0f);
                    else cmd = new Vector2(0f, 0.4f);
                }
                else if (t < 9f)
                {
                    cmd = new Vector2(0f, 0.8f);
                }
                else if (t < 12f)
                {
                    cmd = Vector2.zero;
                }
                else if (t < 16f)
                {
                    cmd = new Vector2(0f, -0.8f);
                }
                else if (t < 20f)
                {
                    cmd = new Vector2(0.9f, 0f);
                }
                else if (t < 24f)
                {
                    cmd = new Vector2(0f, -0.45f);
                }
                else
                {
                    cmd = Vector2.zero;
                }

                _localVehicle.SetAutoDriveOverride(true, cmd);
            }
            else if (string.Equals(_cliScenario, "collision-3way", StringComparison.OrdinalIgnoreCase))
            {
                Vector2 cmd = Vector2.zero;
                if (elapsed < 1.5f)
                {
                    if (_cliPeerId == "host") cmd = new Vector2(1.0f, 0f);
                    else if (_cliPeerId == "client1") cmd = new Vector2(-1.0f, 0f);
                    else cmd = new Vector2(0f, 0.55f);
                }
                else if (elapsed < 5.5f)
                {
                    cmd = new Vector2(0f, 1.0f);
                }
                else if (elapsed < 7.0f)
                {
                    cmd = Vector2.zero;
                }
                else if (elapsed < 9.0f)
                {
                    cmd = new Vector2(0f, -1.0f);
                }
                else if (elapsed < 11.0f)
                {
                    if (_cliPeerId == "host") cmd = new Vector2(0.8f, 0.3f);
                    else if (_cliPeerId == "client1") cmd = new Vector2(-0.8f, 0.3f);
                    else cmd = new Vector2(0.8f, 0.0f);
                }
                else
                {
                    cmd = Vector2.zero;
                }

                _localVehicle.SetAutoDriveOverride(true, cmd);
            }
            else if (!_cliAutoDrive)
            {
                _localVehicle.SetAutoDriveOverride(true, Vector2.zero);
            }
        }

        private void ExecuteDiagnosticProbes()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (unityTransport == null || !string.Equals(unityTransport.ConnectionData.Address, LoopbackAddress, StringComparison.Ordinal))
            {
                Debug.LogWarning("[IronFrontier.Net] Diagnostic probes refused: transport is not loopback-bound.");
                return;
            }

            if (_cliProbeRogueRpc)
            {
                for (int i = 0; i < _spawnedVehicles.Count; i++)
                {
                    NetworkVehicleAuthority target = _spawnedVehicles[i];
                    if (target == null || target.IsOwner || !target.IsSpawned)
                    {
                        continue;
                    }

                    target.SubmitRawCommandForTest(70001u, 1.0f, 0.0f);
                    target.SubmitRawCommandForTest(70002u, -1.0f, 0.5f);
                    target.SubmitRawCommandForTest(70003u, 0.0f, 1.0f);
                    _diagnosticProbesSent += 3;
                    Debug.Log($"[IronFrontier.Net] Rogue RPC probe sent by {_cliPeerId} (clientId={LocalClientId}) targeting netObj={target.NetworkObjectId} owner={target.OwnerClientId}.");
                }
            }

            if (_cliProbeInvalidCmd && _localVehicle != null && _localVehicle.IsOwner && _localVehicle.IsSpawned)
            {
                uint baseSeq = _localVehicle.NextLocalCommandSequence + 100u;
                _localVehicle.SubmitRawCommandForTest(baseSeq + 1u, float.NaN, 0f);
                _localVehicle.SubmitRawCommandForTest(baseSeq + 2u, 0f, float.PositiveInfinity);
                _localVehicle.SubmitRawCommandForTest(baseSeq + 3u, float.NegativeInfinity, 0f);
                _localVehicle.SubmitRawCommandForTest(baseSeq + 4u, 5.0f, 0f);
                _localVehicle.SubmitRawCommandForTest(baseSeq + 5u, 0f, -2.5f);
                _localVehicle.SubmitRawCommandForTest(1u, 0.5f, 0f);
                uint dupSeq = _localVehicle.LastProcessedSequence;
                _localVehicle.SubmitRawCommandForTest(dupSeq, 0.5f, 0f);
                _diagnosticProbesSent += 7;

                // Rate-limit burst: 160 neutral commands in a single frame (>120/s server cap).
                uint burstStart = baseSeq + 10u;
                for (uint k = 0; k < 160u; k++)
                {
                    _localVehicle.SubmitRawCommandForTest(burstStart + k, 0f, 0f);
                }

                _diagnosticProbesSent += 160;
                Debug.Log($"[IronFrontier.Net] Invalid + rate-burst RPC probes sent by {_cliPeerId} (totalSent={_diagnosticProbesSent}).");
            }
#endif
        }

        private void FinalizeAndWriteBarrierReport(bool success, string reason)
        {
            _soakCompleted = success;
            _soakFailureReason = reason ?? string.Empty;
            _measurementEndUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            _cliMetricsWritten = true;
            if (!string.IsNullOrEmpty(_cliMetricsPath))
            {
                WriteCliMetrics(_cliMetricsPath);
            }

            if (!string.IsNullOrEmpty(_cliTracePath))
            {
                WriteCliTrace(_cliTracePath);
            }
        }

        private void FailBarrierCli(string reason)
        {
            Debug.LogError($"[IronFrontier.Net] Barrier CLI FAILED ({_cliPeerId}): {reason}");
            _cliPhase = CliPhase.Failed;
            FinalizeAndWriteBarrierReport(success: false, reason: reason);
            TryWriteSignalFile($"done-{_cliPeerId}.json", $"{{\"peerId\":\"{_cliPeerId}\",\"ok\":false,\"reason\":\"failed\"}}");
            Shutdown();
            Application.Quit(2);
        }

        private bool SignalFileExists(string fileName)
        {
            return !string.IsNullOrEmpty(_cliBarrierDir) && File.Exists(Path.Combine(_cliBarrierDir, fileName));
        }

        private bool AllSignalFilesExist(string prefix, string[] peers)
        {
            if (string.IsNullOrEmpty(_cliBarrierDir) || peers == null || peers.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < peers.Length; i++)
            {
                if (!File.Exists(Path.Combine(_cliBarrierDir, prefix + peers[i] + ".json")))
                {
                    return false;
                }
            }

            return true;
        }

        private void TryWriteSignalFile(string fileName, string content)
        {
            if (string.IsNullOrEmpty(_cliBarrierDir))
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(_cliBarrierDir);
                string finalPath = Path.Combine(_cliBarrierDir, fileName);
                string tmpPath = finalPath + ".tmp";
                File.WriteAllText(tmpPath, content, new UTF8Encoding(false));
                if (File.Exists(finalPath))
                {
                    File.Delete(finalPath);
                }

                File.Move(tmpPath, finalPath);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[IronFrontier.Net] Failed writing signal {fileName}: {ex.Message}");
            }
        }

        private void LateUpdate()
        {
            if (!_metricsStarted)
            {
                return;
            }

            SampleRunningOverlaps();

            if (string.IsNullOrEmpty(_cliTracePath) || _localVehicle == null || _traceCount >= MaxTraceSamples)
            {
                return;
            }

            Vector3 camPos = orbitCamera != null ? orbitCamera.transform.position : Vector3.zero;
            _traceSamples[_traceCount++] = new FrameTraceEntry
            {
                Frame = _totalFrameCount,
                Elapsed = _cliElapsed,
                DtMs = Time.unscaledDeltaTime * 1000f,
                AuthPos = _localVehicle.CurrentState.Position,
                AuthYaw = _localVehicle.CurrentState.YawDegrees,
                VisPos = _localVehicle.PresentationPosition,
                VisYaw = _localVehicle.PresentationYawDegrees,
                CamPos = camPos,
                Tick = _localVehicle.ServerTick,
                IsServer = _localVehicle.IsServer ? 1 : 0,
                IsOwner = _localVehicle.IsOwner ? 1 : 0
            };
        }

        private void SampleRunningOverlaps()
        {
            ComputeVehicleOverlaps(out _, out float authDepth, out _, out float visDepth);
            if (authDepth > _peakAuthOverlapMeters)
            {
                _peakAuthOverlapMeters = authDepth;
            }

            if (visDepth > _peakVisOverlapMeters)
            {
                _peakVisOverlapMeters = visDepth;
            }
        }

        private void OnServerNetworkTick()
        {
            if (networkManager == null || !networkManager.IsServer)
            {
                return;
            }

            float fixedDt = networkManager.NetworkConfig.TickRate > 0
                ? 1f / networkManager.NetworkConfig.TickRate
                : (1f / 60f);

            // Deterministic server-side collision resolution order: ascending NetworkObjectId.
            SortSpawnedVehiclesByObjectId();
            RebuildAuthoritativeFootprints();

            for (int i = 0; i < _spawnedVehicles.Count; i++)
            {
                NetworkVehicleAuthority v = _spawnedVehicles[i];
                if (v == null || !v.IsSpawned)
                {
                    continue;
                }

                v.StepServerTick(fixedDt, _authoritativeFootprints);

                // Immediately reflect this vehicle's updated authoritative pose before stepping the next vehicle.
                VehicleFootprint updated = v.GetAuthoritativeFootprint();
                for (int j = 0; j < _authoritativeFootprints.Count; j++)
                {
                    if (_authoritativeFootprints[j].Id == updated.Id)
                    {
                        _authoritativeFootprints[j] = updated;
                        break;
                    }
                }
            }

            if (_metricsStarted)
            {
                SampleRunningOverlaps();
            }
        }

        private void SortSpawnedVehiclesByObjectId()
        {
            for (int i = 1; i < _spawnedVehicles.Count; i++)
            {
                NetworkVehicleAuthority key = _spawnedVehicles[i];
                ulong keyId = key != null ? key.NetworkObjectId : ulong.MaxValue;
                int j = i - 1;
                while (j >= 0)
                {
                    ulong cmpId = _spawnedVehicles[j] != null ? _spawnedVehicles[j].NetworkObjectId : ulong.MaxValue;
                    if (cmpId <= keyId)
                    {
                        break;
                    }

                    _spawnedVehicles[j + 1] = _spawnedVehicles[j];
                    j--;
                }

                _spawnedVehicles[j + 1] = key;
            }
        }

        private void RebuildAuthoritativeFootprints()
        {
            _authoritativeFootprints.Clear();
            for (int i = 0; i < _spawnedVehicles.Count; i++)
            {
                NetworkVehicleAuthority v = _spawnedVehicles[i];
                if (v != null && v.IsSpawned)
                {
                    _authoritativeFootprints.Add(v.GetAuthoritativeFootprint());
                }
            }
        }

        private bool IsSpawnClear(Vector3 position, float yawDegrees, VehicleSimulationConfig cfg)
        {
            VehicleFootprint candidate = VehicleFootprint.FromPose(ulong.MaxValue, position, yawDegrees, cfg);
            if (VehicleFootprintCollision.OverlapsAny(candidate, _authoritativeFootprints, ulong.MaxValue, padding: 0.35f))
            {
                return false;
            }

            if (spawnObstacleMask != 0)
            {
                Vector3 center = position + Vector3.up * cfg.collisionHeight;
                Vector3 halfExtents = new Vector3(cfg.footprintHalfWidth, cfg.collisionBoxHalfHeight, cfg.footprintHalfLength);
                int hits = Physics.OverlapBoxNonAlloc(
                    center,
                    halfExtents,
                    _spawnOverlapBuffer,
                    Quaternion.Euler(0f, yawDegrees, 0f),
                    spawnObstacleMask,
                    QueryTriggerInteraction.Ignore);
                for (int i = 0; i < hits; i++)
                {
                    if (_spawnOverlapBuffer[i] != null && !(_spawnOverlapBuffer[i] is TerrainCollider))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private void ComputeVehicleOverlaps(
            out bool anyAuthOverlap,
            out float maxAuthOverlap,
            out bool anyVisOverlap,
            out float maxVisOverlap)
        {
            anyAuthOverlap = false;
            maxAuthOverlap = 0f;
            anyVisOverlap = false;
            maxVisOverlap = 0f;

            _authoritativeFootprints.Clear();
            _presentationFootprints.Clear();
            for (int i = 0; i < _spawnedVehicles.Count; i++)
            {
                NetworkVehicleAuthority v = _spawnedVehicles[i];
                if (v != null && v.IsSpawned)
                {
                    _authoritativeFootprints.Add(v.GetAuthoritativeFootprint());
                    _presentationFootprints.Add(v.GetPresentationFootprint());
                }
            }

            for (int i = 0; i < _authoritativeFootprints.Count; i++)
            {
                for (int j = i + 1; j < _authoritativeFootprints.Count; j++)
                {
                    if (VehicleFootprintCollision.TryComputeOverlap(_authoritativeFootprints[i], _authoritativeFootprints[j], 0f, out float authDepth, out _) &&
                        authDepth > maxAuthOverlap)
                    {
                        maxAuthOverlap = authDepth;
                        anyAuthOverlap = true;
                    }

                    if (VehicleFootprintCollision.TryComputeOverlap(_presentationFootprints[i], _presentationFootprints[j], 0f, out float visDepth, out _) &&
                        visDepth > maxVisOverlap)
                    {
                        maxVisOverlap = visDepth;
                        anyVisOverlap = true;
                    }
                }
            }
        }

        private bool EnsureDependencies()
        {
            if (networkManager == null)
            {
                networkManager = GetComponent<NetworkManager>();
            }

            if (unityTransport == null && networkManager != null)
            {
                unityTransport = networkManager.GetComponent<UnityTransport>();
            }

            if (networkManager == null || unityTransport == null)
            {
                _lastError = "NetworkManager or UnityTransport is missing.";
                return false;
            }

            return true;
        }

        private void ConfigureLoopbackTransport()
        {
            unityTransport.SetConnectionData(forceOverrideCommandLineArgs: true, LoopbackAddress, port, LoopbackAddress);
            networkManager.NetworkConfig.TickRate = 60;
            networkManager.NetworkConfig.ConnectionApproval = true;
            networkManager.NetworkConfig.ForceSamePrefabs = false;
        }

        private void SubscribeServerTick()
        {
            if (_serverTickSubscribed || networkManager == null || networkManager.NetworkTickSystem == null)
            {
                return;
            }

            networkManager.NetworkTickSystem.Tick += OnServerNetworkTick;
            _serverTickSubscribed = true;
        }

        private void UnsubscribeServerTick()
        {
            if (!_serverTickSubscribed || networkManager == null || networkManager.NetworkTickSystem == null)
            {
                _serverTickSubscribed = false;
                return;
            }

            networkManager.NetworkTickSystem.Tick -= OnServerNetworkTick;
            _serverTickSubscribed = false;
        }

        private void RegisterCallbacks()
        {
            if (_callbacksRegistered || networkManager == null)
            {
                return;
            }

            networkManager.ConnectionApprovalCallback = HandleConnectionApproval;
            networkManager.OnClientConnectedCallback += HandleClientConnected;
            networkManager.OnClientDisconnectCallback += HandleClientDisconnected;
            networkManager.OnTransportFailure += HandleTransportFailure;
            _callbacksRegistered = true;
        }

        private void UnregisterCallbacks()
        {
            if (!_callbacksRegistered || networkManager == null)
            {
                _callbacksRegistered = false;
                return;
            }

            networkManager.ConnectionApprovalCallback = null;
            networkManager.OnClientConnectedCallback -= HandleClientConnected;
            networkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
            networkManager.OnTransportFailure -= HandleTransportFailure;
            _callbacksRegistered = false;
        }

        private void HandleConnectionApproval(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            int currentCount = networkManager.ConnectedClientsIds.Count;
            if (currentCount >= maxPlayers)
            {
                response.Approved = false;
                response.CreatePlayerObject = false;
                response.Reason = $"Session full (max {maxPlayers} players).";
                Debug.Log($"[IronFrontier.Net] Rejected client {request.ClientNetworkId}: {response.Reason}");
                return;
            }

            if (!TrySelectSafeSpawnPosition(_nextSpawnIndex, out Vector3 spawnPos, out float spawnYaw))
            {
                response.Approved = false;
                response.CreatePlayerObject = false;
                response.Reason = "No clear spawn position available.";
                response.Pending = false;
                Debug.LogWarning($"[IronFrontier.Net] Rejected client {request.ClientNetworkId}: {response.Reason}");
                return;
            }

            _nextSpawnIndex++;
            response.Approved = true;
            response.CreatePlayerObject = true;
            response.Position = spawnPos;
            response.Rotation = Quaternion.Euler(0f, spawnYaw, 0f);
            response.Pending = false;
        }

        private void HandleClientConnected(ulong clientId)
        {
            if (networkManager != null && clientId == networkManager.LocalClientId && !networkManager.IsServer)
            {
                _role = NetworkSessionRole.Client;
                _wasEverConnected = true;
                Debug.Log($"[IronFrontier.Net] Connected as ClientId={clientId}.");
                if (_cliReconnectTriggered && !_cliReconnectConfirmed)
                {
                    _cliReconnectConfirmed = true;
                    TryWriteSignalFile($"reconnect-done-{_cliPeerId}.json", $"{{\"peerId\":\"{_cliPeerId}\",\"clientId\":{clientId}}}");
                }
            }
            else if (networkManager != null && networkManager.IsServer)
            {
                if (clientId == networkManager.LocalClientId)
                {
                    _wasEverConnected = true;
                }

                Debug.Log($"[IronFrontier.Net] Peer connected on server: ClientId={clientId} (total={networkManager.ConnectedClientsIds.Count}).");
            }
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            if (networkManager == null)
            {
                return;
            }

            if (!networkManager.IsServer && clientId == networkManager.LocalClientId)
            {
                _peerDisconnectEvents++;
                string reason = networkManager.DisconnectReason;
                _lastError = string.IsNullOrEmpty(reason) ? "Disconnected from host." : reason;
                _role = NetworkSessionRole.Disconnected;
                _spawnedVehicles.Clear();
                _authoritativeFootprints.Clear();
                _presentationFootprints.Clear();
                _localVehicle = null;
                UnregisterCallbacks();
                if (inputReader != null)
                {
                    inputReader.ClearAllInput();
                }

                if (orbitCamera != null)
                {
                    orbitCamera.Configure(null, inputReader, shouldManageCursor: false);
                }

                Debug.Log($"[IronFrontier.Net] Local client disconnected: {_lastError}");
            }
            else if (networkManager.IsServer)
            {
                _peerDisconnectEvents++;
                Debug.Log($"[IronFrontier.Net] Peer disconnected: ClientId={clientId}.");
            }
        }

        private void HandleTransportFailure()
        {
            _lastError = $"Transport failure on {LoopbackAddress}:{port}.";
            Debug.LogWarning($"[IronFrontier.Net] {_lastError}");
            Shutdown();
        }

        private void ApplyCliArgsIfPresent()
        {
            if (Application.isEditor)
            {
                return;
            }

            string[] args = Environment.GetCommandLineArgs();
            bool launchHost = false;
            bool launchClient = false;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-ironfrontier-net-host":
                        launchHost = true;
                        break;
                    case "-ironfrontier-net-client":
                        launchClient = true;
                        break;
                    case "-ironfrontier-net-port" when i + 1 < args.Length:
                        if (ushort.TryParse(args[++i], out ushort parsedPort) && parsedPort > 0)
                        {
                            port = parsedPort;
                        }

                        break;
                    case "-ironfrontier-net-quit-after" when i + 1 < args.Length:
                        float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliQuitAfterSeconds);
                        break;
                    case "-ironfrontier-net-capture" when i + 1 < args.Length:
                        _cliCapturePath = args[++i];
                        break;
                    case "-ironfrontier-net-capture-at" when i + 1 < args.Length:
                        float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliCaptureAtSeconds);
                        break;
                    case "-ironfrontier-net-metrics" when i + 1 < args.Length:
                        _cliMetricsPath = args[++i];
                        break;
                    case "-ironfrontier-net-trace" when i + 1 < args.Length:
                        _cliTracePath = args[++i];
                        break;
                    case "-ironfrontier-net-target-fps" when i + 1 < args.Length:
                        if (int.TryParse(args[++i], out int parsedFps))
                        {
                            _cliTargetFps = parsedFps;
                            _hasCliTargetFps = true;
                        }

                        break;
                    case "-ironfrontier-net-barrier-dir" when i + 1 < args.Length:
                        _cliBarrierDir = args[++i];
                        break;
                    case "-ironfrontier-net-peer-id" when i + 1 < args.Length:
                        _cliPeerId = args[++i];
                        break;
                    case "-ironfrontier-net-expected-peers" when i + 1 < args.Length:
                        _cliExpectedPeers = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries);
                        break;
                    case "-ironfrontier-net-wait-players" when i + 1 < args.Length:
                        int.TryParse(args[++i], out _cliWaitPlayers);
                        break;
                    case "-ironfrontier-net-warmup" when i + 1 < args.Length:
                        float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliWarmupSeconds);
                        break;
                    case "-ironfrontier-net-measure" when i + 1 < args.Length:
                        float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliMeasureSeconds);
                        break;
                    case "-ironfrontier-net-connect-timeout" when i + 1 < args.Length:
                        float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliConnectTimeoutSeconds);
                        break;
                    case "-ironfrontier-net-scenario" when i + 1 < args.Length:
                        _cliScenario = args[++i];
                        break;
                    case "-ironfrontier-net-require-continuous":
                        _cliRequireContinuous = true;
                        break;
                    case "-ironfrontier-net-quit-on-disconnect":
                        _cliQuitOnDisconnect = true;
                        break;
                    case "-ironfrontier-net-reconnect-after" when i + 1 < args.Length:
                        float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out _cliReconnectAfterSeconds);
                        break;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    case "-ironfrontier-net-probe-rogue-rpc":
                        _cliProbeRogueRpc = true;
                        break;
                    case "-ironfrontier-net-probe-invalid-cmd":
                        _cliProbeInvalidCmd = true;
                        break;
#endif
                    case "-ironfrontier-net-autodrive" when i + 1 < args.Length:
                        string[] parts = args[++i].Split(',');
                        if (parts.Length == 2 &&
                            float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float thr) &&
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float str))
                        {
                            _cliAutoDrive = true;
                            _cliAutoDriveInput = new Vector2(str, thr);
                        }

                        break;
                }
            }

            if (_hasCliTargetFps)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = _cliTargetFps;
            }

            bool cliActive = launchHost || launchClient || !string.IsNullOrEmpty(_cliBarrierDir) || !string.IsNullOrEmpty(_cliMetricsPath);
            if (cliActive && !_cliLogSubscribed)
            {
                _unhandledErrorCount = 0;
                _firstErrorMessage = string.Empty;
                Application.logMessageReceived += HandleUnityLog;
                _cliLogSubscribed = true;
            }

            if (!string.IsNullOrEmpty(_cliBarrierDir))
            {
                if (_cliMeasureSeconds <= 0f)
                {
                    _cliMeasureSeconds = 10f;
                }

                _cliPhase = CliPhase.WaitingForPeers;
                _cliPhaseElapsed = 0f;
                _readyFileWritten = false;
                _soakCompleted = false;
                _soakFailureReason = string.Empty;
            }

            if (launchHost)
            {
                StartHost();
            }
            else if (launchClient)
            {
                StartClient();
            }
        }

        private void WriteCliMetrics(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                float duration = _metricsStarted ? Mathf.Max(0.001f, Time.unscaledTime - _metricsStartTime) : 0.001f;

                ComputeFrameStatistics(
                    _frameSamples,
                    _sampleCount,
                    _totalFrameCount,
                    duration,
                    _samplesTruncated,
                    _sortedFrameSamples,
                    out float avgFps,
                    out float avgFrameMs,
                    out float minFrameMs,
                    out float maxFrameMs,
                    out float p99FrameMs,
                    out float onePctLowFps);

                int serverTicks = _localVehicle != null ? _localVehicle.ServerTicksExecuted - _startServerTicks : 0;
                int sentCmds = _localVehicle != null ? _localVehicle.SentCommandsCount - _startSentCommands : 0;
                int pubStates = _localVehicle != null ? _localVehicle.PublishedStatesCount - _startPublishedStates : 0;

                ComputeVehicleOverlaps(out bool anyFinalAuthOverlap, out float finalAuthOverlap, out bool anyFinalVisOverlap, out float finalVisOverlap);
                float maxAuthOverlap = Mathf.Max(_peakAuthOverlapMeters, finalAuthOverlap);
                float maxVisOverlap = Mathf.Max(_peakVisOverlapMeters, finalVisOverlap);
                bool anyAuthOverlap = maxAuthOverlap > 0f || anyFinalAuthOverlap;
                bool anyVisOverlap = maxVisOverlap > 0f || anyFinalVisOverlap;

                int totalUnauth = 0;
                int totalNonFinite = 0;
                int totalOutOfRange = 0;
                int totalStale = 0;
                int totalRateLimited = 0;
                var sb = new StringBuilder(192);
                var breakdown = new StringBuilder(256);
                for (int i = 0; i < _spawnedVehicles.Count; i++)
                {
                    NetworkVehicleAuthority v = _spawnedVehicles[i];
                    if (v == null) continue;
                    totalUnauth += v.UnauthorizedCommandCount;
                    totalNonFinite += v.NonFiniteCommandCount;
                    totalOutOfRange += v.OutOfRangeCommandCount;
                    totalStale += v.StaleSequenceCommandCount;
                    totalRateLimited += v.RateLimitedCommandCount;
                    if (i > 0)
                    {
                        sb.Append("; ");
                        breakdown.Append("; ");
                    }

                    Vector3 p = v.CurrentState.Position;
                    Vector3 vp = v.PresentationPosition;
                    sb.Append($"owner={v.OwnerClientId} auth=({p.x:F2},{p.y:F2},{p.z:F2}) vis=({vp.x:F2},{vp.y:F2},{vp.z:F2}) yaw={v.CurrentState.YawDegrees:F1} tick={v.ServerTick} seq={v.LastProcessedSequence}");
                    breakdown.Append($"netObj={v.NetworkObjectId},owner={v.OwnerClientId},rej={v.RejectedCommandCount},unauth={v.UnauthorizedCommandCount},nanInf={v.NonFiniteCommandCount},range={v.OutOfRangeCommandCount},stale={v.StaleSequenceCommandCount},rate={v.RateLimitedCommandCount}");
                }

                long processMemBytes = -1;
                bool processMemAvail = false;
                try
                {
                    long ws = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
                    if (ws > 0)
                    {
                        processMemBytes = ws;
                        processMemAvail = true;
                    }
                }
                catch
                {
                    processMemBytes = -1;
                    processMemAvail = false;
                }

                bool rttAvail = IsRttAvailable;
                long rttValue = rttAvail ? (long)CurrentRttMs : -1L;

                var report = new NetworkMetricsReport
                {
                    role = _role.ToString(),
                    peerId = _cliPeerId,
                    roleConfirmedConnected = _metricsStarted,
                    expectedPlayerCount = _cliWaitPlayers > 0 ? _cliWaitPlayers : maxPlayers,
                    timestampUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    measurementStartUtc = _measurementStartUtc,
                    measurementEndUtc = _measurementEndUtc,
                    unityVersion = Application.unityVersion,
                    operatingSystem = SystemInfo.operatingSystem,
                    deviceModel = SystemInfo.deviceModel,
                    graphicsDeviceName = SystemInfo.graphicsDeviceName,
                    windowWidth = Screen.width,
                    windowHeight = Screen.height,
                    renderWidth = Camera.main != null ? Camera.main.pixelWidth : Screen.width,
                    renderHeight = Camera.main != null ? Camera.main.pixelHeight : Screen.height,
                    targetFrameRate = Application.targetFrameRate,
                    vSyncCount = QualitySettings.vSyncCount,
                    port = port,
                    localClientId = LocalClientId,
                    connectedPlayerCount = ConnectedPlayerCount,
                    spawnedVehicleCount = _spawnedVehicles.Count,
                    durationSeconds = duration,
                    sampleCount = _sampleCount,
                    totalFrameCount = _totalFrameCount,
                    samplesTruncated = _samplesTruncated,
                    averageFps = avgFps,
                    averageFrameTimeMs = avgFrameMs,
                    minFrameTimeMs = minFrameMs,
                    maxFrameTimeMs = maxFrameMs,
                    p99FrameTimeMs = p99FrameMs,
                    onePercentLowFps = onePctLowFps,
                    onePercentLowMethod = "1000 / mean(slowest ceil(1%) frame times in ms)",
                    totalAllocatedMemoryBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong(),
                    totalReservedMemoryBytes = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong(),
                    gcTotalMemoryBytes = GC.GetTotalMemory(false),
                    processMemoryBytes = processMemBytes,
                    processMemoryAvailable = processMemAvail,
                    measuredServerTickRateHz = _metricsStarted ? serverTicks / duration : 0f,
                    measuredCommandTxRateHz = _metricsStarted ? sentCmds / duration : 0f,
                    measuredStatePubRateHz = _metricsStarted ? pubStates / duration : 0f,
                    currentRttMs = rttValue,
                    rttAvailable = rttAvail,
                    invalidCommandCount = TotalRejectedCommands,
                    unauthorizedCommandCount = totalUnauth,
                    nonFiniteCommandCount = totalNonFinite,
                    outOfRangeCommandCount = totalOutOfRange,
                    staleSequenceCommandCount = totalStale,
                    rateLimitedCommandCount = totalRateLimited,
                    peerDisconnectEvents = _peerDisconnectEvents,
                    reconnectEvents = _reconnectEvents,
                    anyAuthoritativeVehicleOverlap = anyAuthOverlap,
                    maxAuthoritativeOverlapMeters = maxAuthOverlap,
                    finalAuthoritativeOverlapMeters = finalAuthOverlap,
                    anyPresentationVehicleOverlap = anyVisOverlap,
                    maxPresentationOverlapMeters = maxVisOverlap,
                    finalPresentationOverlapMeters = finalVisOverlap,
                    overlapToleranceMeters = OverlapToleranceMeters,
                    unhandledErrorCount = _unhandledErrorCount,
                    firstErrorMessage = _firstErrorMessage,
                    soakCompleted = _soakCompleted,
                    soakFailureReason = _soakFailureReason,
                    diagnosticProbesSent = _diagnosticProbesSent,
                    vehicleStatesSummary = sb.ToString(),
                    perVehicleBreakdown = breakdown.ToString()
                };

                File.WriteAllText(path, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
                Debug.Log($"[IronFrontier.Net] Metrics written to {path} (peer={_cliPeerId} ok={_soakCompleted} players={report.connectedPlayerCount}/{report.expectedPlayerCount} frames={report.totalFrameCount} dur={duration:F2}s maxAuthOv={maxAuthOverlap:F4}m maxVisOv={maxVisOverlap:F4}m errs={_unhandledErrorCount} rej={report.invalidCommandCount})");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[IronFrontier.Net] Failed writing metrics: {ex.Message}");
            }
        }

        private void WriteCliTrace(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                var sb = new StringBuilder(_traceCount * 96 + 128);
                sb.AppendLine("frame,elapsed_s,dt_ms,auth_x,auth_z,auth_yaw,vis_x,vis_z,vis_yaw,cam_x,cam_y,cam_z,tick,is_server,is_owner");
                for (int i = 0; i < _traceCount; i++)
                {
                    FrameTraceEntry e = _traceSamples[i];
                    sb.Append(e.Frame).Append(',')
                      .Append(e.Elapsed.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.DtMs.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.AuthPos.x.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.AuthPos.z.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.AuthYaw.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.VisPos.x.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.VisPos.z.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.VisYaw.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.CamPos.x.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.CamPos.y.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.CamPos.z.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                      .Append(e.Tick).Append(',')
                      .Append(e.IsServer).Append(',')
                      .Append(e.IsOwner).AppendLine();
                }

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                Debug.Log($"[IronFrontier.Net] Frame trace written to {path} ({_traceCount} frames).");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[IronFrontier.Net] Failed writing trace: {ex.Message}");
            }
        }
    }
}
