using System;
using System.Globalization;
using System.IO;
using System.Text;
using IronFrontier.Input;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace IronFrontier.Presentation
{
    public enum BenchmarkState
    {
        Idle,
        Warmup,
        Measuring,
        Completed,
        Cancelled
    }

    [Serializable]
    public sealed class BenchmarkReportData
    {
        public int seed;
        public string routeId;
        public string timestampUtc;
        public string unityVersion;
        public string operatingSystem;
        public string deviceModel;
        public string processorType;
        public int systemMemoryMB;
        public string graphicsDeviceName;
        public string graphicsDeviceType;
        public int windowWidth;
        public int windowHeight;
        public int renderWidth;
        public int renderHeight;
        public string fullScreenMode;
        public string qualityLevel;
        public string urpAssetName;
        public float renderScale;
        public int msaaSamples;
        public float shadowDistance;
        public int shadowCascadeCount;
        public int vSyncCount;
        public int targetFrameRate;
        public float warmupDurationSeconds;
        public float configuredMeasuredDurationSeconds;
        public float actualMeasuredDurationSeconds;
        public int sampleCount;
        public int totalFrameCount;
        public bool samplesTruncated;
        public float actualHorizontalDistanceMeters;
        public int waypointsReached;
        public int completedRouteLaps;
        public bool meaningfulRouteTraversal;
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
        public long lastDrawCalls;
        public long lastTriangles;
        public bool drawCallsAvailable;
        public bool trianglesAvailable;
        public int validDrawCallSamples;
        public int validTriangleSamples;
        public bool countersSupported;
        public string screenshotPath;
        public string reportJsonPath;
        public string reportCsvPath;
    }

    /// <summary>
    /// Lightweight, opt-in deterministic performance benchmark for EnvironmentTest (IF-003).
    /// Preallocates sample storage before capture; performs no encoding, serialization, or file I/O
    /// during the measured interval. Never runs automatically on normal startup unless explicitly
    /// launched with -ironfrontier-benchmark.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnvironmentBenchmarkRunner : MonoBehaviour
    {
        private const int MaxPreallocatedSamples = 131072; // ~512 KB, covers up to ~2,184 FPS for 60 s.

        [Header("Dependencies")]
        [SerializeField] private TerrainPlaceholderTarget target;
        [SerializeField] private ThirdPersonOrbitCamera orbitCamera;
        [SerializeField] private PlayerInputReader inputReader;

        [Header("Benchmark Configuration")]
        [SerializeField] private int terrainSeed = 20260301;
        [SerializeField] private string routeId = "env_road_loop_v1";
        [SerializeField] [Min(0.1f)] private float warmupDurationSeconds = 10f;
        [SerializeField] [Min(0.1f)] private float measuredDurationSeconds = 60f;
        [SerializeField] [Min(0.5f)] private float targetSpeedMetersPerSecond = 8f;
        [SerializeField] private Vector3[] routeWaypoints = new[]
        {
            new Vector3(128f, 2f, 96f),
            new Vector3(166f, 2f, 96f),
            new Vector3(166f, 2f, 166f),
            new Vector3(148f, 2f, 196f),
            new Vector3(106f, 2f, 196f),
            new Vector3(72f, 2f, 174f),
            new Vector3(68f, 2f, 128f),
            new Vector3(84f, 2f, 88f),
            new Vector3(128f, 2f, 64f),
            new Vector3(128f, 2f, 96f)
        };

        [Header("Output")]
        [SerializeField] private bool enableFileOutput = true;
        [SerializeField] private bool captureScreenshotAfterMeasurement = true;

        private float[] _frameTimeSamples;
        private float[] _sortedSamples;
        private int _sampleCount;
        private int _totalFrameCount;
        private bool _samplesTruncated;
        private bool _waitingForScreenshotExit;
        private bool _isFinalizing;
        private Coroutine _finalizationCoroutine;
        private int _currentWaypointIndex;
        private int _waypointsReached;
        private int _completedRouteLaps;
        private float _stateElapsed;
        private float _measuredElapsed;
        private float _routeDistanceTravelled;
        private float _actualMeasuredHorizontalDistanceMeters;
        private float _cameraBaseYaw;
        private BenchmarkState _state = BenchmarkState.Idle;

        private Vector3 _savedTargetPosition;
        private Quaternion _savedTargetRotation;
        private Quaternion _savedVisualRotation;
        private float _savedYaw;
        private float _savedElevation;
        private float _savedDistance;
        private bool _hasSavedState;
        private bool _quitWhenComplete;
        private bool _disableInputDuringBenchmark = true;
        private string _outputDirectoryOverride;
        private string _captureShotsDirectory;
        private bool _captureShotsQuit;

        private ProfilerRecorder _drawCallsRecorder;
        private ProfilerRecorder _trianglesRecorder;
        private long _lastDrawCalls = -1;
        private long _lastTriangles = -1;
        private int _validDrawCallSamples;
        private int _validTriangleSamples;
        private bool _countersSupported;

        private BenchmarkReportData _lastReport;

        public BenchmarkState State => _state;
        public bool IsRunning => _state == BenchmarkState.Warmup || _state == BenchmarkState.Measuring;
        public bool IsFinalizing => _isFinalizing;
        public int SampleCount => _sampleCount;
        public float ElapsedMeasuredSeconds => _measuredElapsed;
        public float ActualMeasuredHorizontalDistanceMeters => _actualMeasuredHorizontalDistanceMeters;
        public int WaypointsReached => _waypointsReached;
        public int CompletedRouteLaps => _completedRouteLaps;
        public string RouteId => routeId;
        public int TerrainSeed => terrainSeed;
        public float WarmupDurationSeconds => warmupDurationSeconds;
        public float MeasuredDurationSeconds => measuredDurationSeconds;
        public BenchmarkReportData LastReport => _lastReport;
        public Vector3[] RouteWaypoints => routeWaypoints;

        public void Configure(
            TerrainPlaceholderTarget placeholderTarget,
            ThirdPersonOrbitCamera cameraController,
            PlayerInputReader reader,
            Vector3[] waypoints,
            int seed,
            string benchmarkRouteId = "env_road_loop_v1",
            float warmupSeconds = 10f,
            float measureSeconds = 60f,
            float speedMetersPerSecond = 8f)
        {
            target = placeholderTarget;
            orbitCamera = cameraController;
            inputReader = reader;
            if (waypoints != null && waypoints.Length >= 2)
            {
                routeWaypoints = waypoints;
            }

            terrainSeed = seed;
            routeId = benchmarkRouteId;
            warmupDurationSeconds = Mathf.Max(0.1f, warmupSeconds);
            measuredDurationSeconds = Mathf.Max(0.1f, measureSeconds);
            targetSpeedMetersPerSecond = Mathf.Max(0.5f, speedMetersPerSecond);
        }

        public void SetFileOutputEnabled(bool enabledState, bool captureScreenshot = true)
        {
            enableFileOutput = enabledState;
            captureScreenshotAfterMeasurement = captureScreenshot;
        }

        public void SetOutputDirectoryOverride(string directoryPath)
        {
            _outputDirectoryOverride = directoryPath;
        }

        public void StartBenchmark()
        {
            if (IsRunning || _isFinalizing || target == null || orbitCamera == null || routeWaypoints == null || routeWaypoints.Length < 2)
            {
                return;
            }

            EnsureBuffersAllocated();

            // Save player state so completion or cancellation restores exact control and pose.
            _savedTargetPosition = target.transform.position;
            _savedTargetRotation = target.transform.rotation;
            _savedVisualRotation = target.VisualModel != null ? target.VisualModel.localRotation : Quaternion.identity;
            _savedYaw = orbitCamera.YawDegrees;
            _savedElevation = orbitCamera.ElevationDegrees;
            _savedDistance = orbitCamera.Distance;
            _hasSavedState = true;

            if (_disableInputDuringBenchmark)
            {
                target.SetExternalControl(true);
                orbitCamera.SetExternalControl(true);
                if (inputReader != null)
                {
                    inputReader.ClearAllInput();
                }
            }

            _state = BenchmarkState.Warmup;
            _stateElapsed = 0f;
            _measuredElapsed = 0f;
            _sampleCount = 0;
            _totalFrameCount = 0;
            _samplesTruncated = false;
            _waitingForScreenshotExit = false;
            _isFinalizing = false;
            _currentWaypointIndex = 1;
            _waypointsReached = 0;
            _completedRouteLaps = 0;
            _routeDistanceTravelled = 0f;
            _actualMeasuredHorizontalDistanceMeters = 0f;
            _cameraBaseYaw = 0f;
            _lastDrawCalls = -1;
            _lastTriangles = -1;

            target.transform.position = routeWaypoints[0];
            Vector3 initialDir = routeWaypoints[1] - routeWaypoints[0];
            initialDir.y = 0f;
            if (initialDir.sqrMagnitude > 0.01f)
            {
                target.SetHeadingDirect(Mathf.Atan2(initialDir.x, initialDir.z) * Mathf.Rad2Deg);
            }

            target.SnapToGroundImmediate();
            orbitCamera.SetPoseDirect(0f, 25f, 10f);

            _lastDrawCalls = -1;
            _lastTriangles = -1;
            _validDrawCallSamples = 0;
            _validTriangleSamples = 0;
            StartProfilerRecorders();
            Debug.Log($"[IronFrontier.Benchmark] Started route='{routeId}' seed={terrainSeed} warmup={warmupDurationSeconds:F1}s measure={measuredDurationSeconds:F1}s.");
        }

        public void CancelBenchmark()
        {
            if (!IsRunning && !_isFinalizing)
            {
                return;
            }

            if (_finalizationCoroutine != null)
            {
                StopCoroutine(_finalizationCoroutine);
                _finalizationCoroutine = null;
            }

            _waitingForScreenshotExit = false;
            _isFinalizing = false;
            StopProfilerRecorders();
            RestorePlayerControl();
            _state = BenchmarkState.Cancelled;
            Debug.Log("[IronFrontier.Benchmark] Benchmark cancelled; player control restored.");
        }

        private void Awake()
        {
            EnsureBuffersAllocated();
            ApplyCliOptionsIfPresent();
        }

        private void OnDisable()
        {
            if (_finalizationCoroutine != null)
            {
                StopCoroutine(_finalizationCoroutine);
                _finalizationCoroutine = null;
            }

            bool wasActive = IsRunning || _isFinalizing;
            _waitingForScreenshotExit = false;
            _isFinalizing = false;
            StopProfilerRecorders();
            if (wasActive)
            {
                RestorePlayerControl();
                _state = BenchmarkState.Cancelled;
            }
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (!IsRunning && !_isFinalizing && keyboard.f9Key.wasPressedThisFrame)
                {
                    StartBenchmark();
                    return;
                }

                if ((IsRunning || _isFinalizing) && keyboard.f10Key.wasPressedThisFrame)
                {
                    CancelBenchmark();
                    return;
                }
            }

            if (!IsRunning)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            AdvanceRoute(Mathf.Min(dt, 0.1f));

            if (_state == BenchmarkState.Warmup)
            {
                _stateElapsed += dt;
                if (_stateElapsed >= warmupDurationSeconds)
                {
                    _state = BenchmarkState.Measuring;
                    _stateElapsed = 0f;
                    _measuredElapsed = 0f;
                    _sampleCount = 0;
                    _totalFrameCount = 0;
                    _samplesTruncated = false;
                    _waypointsReached = 0;
                    _completedRouteLaps = 0;
                    _actualMeasuredHorizontalDistanceMeters = 0f;
                    Debug.Log("[IronFrontier.Benchmark] Warmup complete; beginning measured interval.");
                }
            }
            else if (_state == BenchmarkState.Measuring)
            {
                _totalFrameCount++;
                if (_sampleCount < _frameTimeSamples.Length)
                {
                    _frameTimeSamples[_sampleCount] = dt;
                    _sampleCount++;
                }
                else
                {
                    _samplesTruncated = true;
                }

                _measuredElapsed += dt;
                SampleCounters();

                if (_measuredElapsed >= measuredDurationSeconds)
                {
                    CompleteBenchmark();
                }
            }
        }

        private void AdvanceRoute(float dt)
        {
            if (target == null || orbitCamera == null || routeWaypoints == null || routeWaypoints.Length < 2)
            {
                return;
            }

            Vector3 current = target.transform.position;
            Vector3 waypoint = routeWaypoints[_currentWaypointIndex];
            Vector3 toTarget = new Vector3(waypoint.x - current.x, 0f, waypoint.z - current.z);
            float dist = toTarget.magnitude;

            if (dist < 4.0f)
            {
                int prevWaypoint = _currentWaypointIndex;
                int nextWaypoint = (_currentWaypointIndex + 1) % routeWaypoints.Length;
                bool closedLoopWrap = nextWaypoint == 0 &&
                                      Vector3.Distance(routeWaypoints[0], routeWaypoints[routeWaypoints.Length - 1]) < 4.0f;
                if (closedLoopWrap)
                {
                    nextWaypoint = routeWaypoints.Length > 2 ? 1 : 0;
                }

                _currentWaypointIndex = nextWaypoint;
                if (_state == BenchmarkState.Measuring)
                {
                    _waypointsReached++;
                    if (closedLoopWrap || nextWaypoint == 0 || (prevWaypoint == routeWaypoints.Length - 1 && nextWaypoint < prevWaypoint))
                    {
                        _completedRouteLaps++;
                    }
                }

                waypoint = routeWaypoints[_currentWaypointIndex];
                toTarget = new Vector3(waypoint.x - current.x, 0f, waypoint.z - current.z);
                dist = toTarget.magnitude;
            }

            if (dist > 0.01f)
            {
                Vector3 dir = toTarget / dist;
                float desiredYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                float yawError = Mathf.DeltaAngle(target.HeadingDegrees, desiredYaw);
                float steer = Mathf.Clamp(yawError / 20f, -1f, 1f);

                float effectiveSpeed = target.MoveSpeed > 0.01f ? target.MoveSpeed : targetSpeedMetersPerSecond;
                float inputScale = Mathf.Clamp01(targetSpeedMetersPerSecond / effectiveSpeed);
                float turnSlowdown = Mathf.Clamp(1f - Mathf.Abs(yawError) / 110f, 0.3f, 1f);
                float throttle = inputScale * turnSlowdown;

                Vector3 beforePos = target.transform.position;
                target.SimulateStep(new Vector2(steer, throttle), dt);
                Vector3 afterPos = target.transform.position;
                float actualStepXZ = Mathf.Sqrt(
                    (afterPos.x - beforePos.x) * (afterPos.x - beforePos.x) +
                    (afterPos.z - beforePos.z) * (afterPos.z - beforePos.z));

                _routeDistanceTravelled += actualStepXZ;
                if (_state == BenchmarkState.Measuring)
                {
                    _actualMeasuredHorizontalDistanceMeters += actualStepXZ;
                }
            }

            // Deterministic gentle camera orbit along the route.
            _cameraBaseYaw = Mathf.Repeat(_cameraBaseYaw + 6f * dt, 360f);
            float elevation = 24f + Mathf.Sin(_routeDistanceTravelled * 0.02f) * 6f;
            orbitCamera.SetPoseDirect(_cameraBaseYaw, elevation, 10f);
        }

        private void CompleteBenchmark()
        {
            StopProfilerRecorders();

            int count = _sampleCount;
            int totalFrames = _totalFrameCount > 0 ? _totalFrameCount : count;
            float duration = _measuredElapsed;
            float sum = 0f;
            float minDt = count > 0 ? float.MaxValue : 0f;
            float maxDt = 0f;

            for (int i = 0; i < count; i++)
            {
                float s = _frameTimeSamples[i];
                _sortedSamples[i] = s;
                sum += s;
                if (s < minDt) minDt = s;
                if (s > maxDt) maxDt = s;
            }

            Array.Sort(_sortedSamples, 0, count);

            float avgFrameMs = count > 0 ? (sum / count) * 1000f : 0f;
            float avgFps = duration > 0f ? totalFrames / duration : 0f;

            int p99Index = count > 0 ? Mathf.Clamp(Mathf.CeilToInt(count * 0.99f) - 1, 0, count - 1) : 0;
            float p99Ms = count > 0 ? _sortedSamples[p99Index] * 1000f : 0f;

            // 1% low FPS = 1 / average of the slowest 1% frame times (minimum 1 sample).
            int worstCount = count > 0 ? Mathf.Max(1, Mathf.CeilToInt(count * 0.01f)) : 0;
            float worstSum = 0f;
            for (int i = count - worstCount; i < count; i++)
            {
                worstSum += _sortedSamples[i];
            }

            float avgWorstMs = worstCount > 0 ? (worstSum / worstCount) * 1000f : 0f;
            float onePercentLowFps = avgWorstMs > 0f ? 1000f / avgWorstMs : 0f;

            UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

            float minMeaningfulDist = measuredDurationSeconds >= 5f
                ? 25f
                : Mathf.Max(0.25f, measuredDurationSeconds * 0.5f);
            bool meaningfulTraversal = _actualMeasuredHorizontalDistanceMeters >= minMeaningfulDist &&
                                       (measuredDurationSeconds < 5f || _waypointsReached >= 1);

            _lastReport = new BenchmarkReportData
            {
                seed = terrainSeed,
                routeId = routeId,
                timestampUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                operatingSystem = SystemInfo.operatingSystem,
                deviceModel = SystemInfo.deviceModel,
                processorType = SystemInfo.processorType,
                systemMemoryMB = SystemInfo.systemMemorySize,
                graphicsDeviceName = SystemInfo.graphicsDeviceName,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                windowWidth = Screen.width,
                windowHeight = Screen.height,
                renderWidth = Camera.main != null ? Camera.main.pixelWidth : Screen.width,
                renderHeight = Camera.main != null ? Camera.main.pixelHeight : Screen.height,
                fullScreenMode = Screen.fullScreenMode.ToString(),
                qualityLevel = QualitySettings.names[QualitySettings.GetQualityLevel()],
                urpAssetName = urp != null ? urp.name : "none",
                renderScale = urp != null ? urp.renderScale : 1f,
                msaaSamples = urp != null ? urp.msaaSampleCount : 1,
                shadowDistance = urp != null ? urp.shadowDistance : QualitySettings.shadowDistance,
                shadowCascadeCount = urp != null ? urp.shadowCascadeCount : QualitySettings.shadowCascades,
                vSyncCount = QualitySettings.vSyncCount,
                targetFrameRate = Application.targetFrameRate,
                warmupDurationSeconds = warmupDurationSeconds,
                configuredMeasuredDurationSeconds = measuredDurationSeconds,
                actualMeasuredDurationSeconds = duration,
                sampleCount = count,
                totalFrameCount = totalFrames,
                samplesTruncated = _samplesTruncated,
                actualHorizontalDistanceMeters = _actualMeasuredHorizontalDistanceMeters,
                waypointsReached = _waypointsReached,
                completedRouteLaps = _completedRouteLaps,
                meaningfulRouteTraversal = meaningfulTraversal,
                averageFps = avgFps,
                averageFrameTimeMs = avgFrameMs,
                minFrameTimeMs = minDt * 1000f,
                maxFrameTimeMs = maxDt * 1000f,
                p99FrameTimeMs = p99Ms,
                onePercentLowFps = onePercentLowFps,
                onePercentLowMethod = "1000 / mean(slowest ceil(1%) frame times in ms)",
                totalAllocatedMemoryBytes = Profiler.GetTotalAllocatedMemoryLong(),
                totalReservedMemoryBytes = Profiler.GetTotalReservedMemoryLong(),
                gcTotalMemoryBytes = GC.GetTotalMemory(false),
                lastDrawCalls = _validDrawCallSamples > 0 ? _lastDrawCalls : -1,
                lastTriangles = _validTriangleSamples > 0 ? _lastTriangles : -1,
                drawCallsAvailable = _validDrawCallSamples > 0,
                trianglesAvailable = _validTriangleSamples > 0,
                validDrawCallSamples = _validDrawCallSamples,
                validTriangleSamples = _validTriangleSamples,
                countersSupported = _countersSupported
            };

            // File I/O and screenshot encoding strictly happen AFTER the measured interval completes.
            if (enableFileOutput)
            {
                try
                {
                    WriteReportFilesAndPreparePaths(_lastReport);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[IronFrontier.Benchmark] Failed to write benchmark output files: {ex.Message}");
                    RestorePlayerControl();
                    _isFinalizing = false;
                    _state = BenchmarkState.Completed;
                    LogCompleted(_lastReport);
                    if (_quitWhenComplete)
                    {
                        Application.Quit(1);
                    }

                    return;
                }

                if (!string.IsNullOrEmpty(_lastReport.screenshotPath) && !Application.isBatchMode && isActiveAndEnabled)
                {
                    _isFinalizing = true;
                    _finalizationCoroutine = StartCoroutine(CaptureScenicScreenshotAndFinish(_lastReport.screenshotPath));
                    return;
                }
            }

            RestorePlayerControl();
            _isFinalizing = false;
            _state = BenchmarkState.Completed;
            LogCompleted(_lastReport);

            if (_quitWhenComplete)
            {
                Application.Quit(0);
            }
        }

        private void LogCompleted(BenchmarkReportData report)
        {
            Debug.Log(
                $"[IronFrontier.Benchmark] Completed: {report.totalFrameCount} frames " +
                $"(stored={report.sampleCount}, truncated={report.samplesTruncated}) in {report.actualMeasuredDurationSeconds:F2}s, " +
                $"dist={report.actualHorizontalDistanceMeters:F1}m, waypoints={report.waypointsReached}, laps={report.completedRouteLaps}, meaningful={report.meaningfulRouteTraversal}, " +
                $"avgFPS={report.averageFps:F1}, avgMs={report.averageFrameTimeMs:F2}, p99Ms={report.p99FrameTimeMs:F2}, " +
                $"1%LowFPS={report.onePercentLowFps:F1}, res={report.windowWidth}x{report.windowHeight}, json={report.reportJsonPath}.");
        }

        private System.Collections.IEnumerator CaptureScenicScreenshotAndFinish(string screenshotPath)
        {
            if (_waitingForScreenshotExit)
            {
                yield break;
            }

            _waitingForScreenshotExit = true;
            _isFinalizing = true;

            try
            {
                // Place tank & camera cleanly at the flat training area looking toward structures, slopes, and sky.
                if (target != null)
                {
                    target.transform.position = new Vector3(128f, 2f, 128f);
                    target.SetHeadingDirect(0f);
                    target.SnapToGroundImmediate();
                }

                if (orbitCamera != null)
                {
                    orbitCamera.ResetView();
                    orbitCamera.SetPoseDirect(yawDegrees: 22f, elevationDegrees: 18f, distance: 12f);
                }

                yield return null;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(screenshotPath);
                yield return null;
                yield return null;
            }
            finally
            {
                RestorePlayerControl();
                _waitingForScreenshotExit = false;
                _isFinalizing = false;
                _finalizationCoroutine = null;
                _state = BenchmarkState.Completed;
                LogCompleted(_lastReport);
            }

            if (_quitWhenComplete)
            {
                Application.Quit(0);
            }
        }

        private void WriteReportFilesAndPreparePaths(BenchmarkReportData report)
        {
            string baseDir = !string.IsNullOrWhiteSpace(_outputDirectoryOverride)
                ? _outputDirectoryOverride
                : Path.Combine(Application.persistentDataPath, "Benchmarks");

            Directory.CreateDirectory(baseDir);

            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string stem = $"if003-benchmark-{report.windowWidth}x{report.windowHeight}-{stamp}";
            string jsonPath = Path.Combine(baseDir, stem + ".json");
            string csvPath = Path.Combine(baseDir, stem + ".csv");
            string screenshotPath = Path.Combine(baseDir, stem + ".png");

            report.reportJsonPath = jsonPath;
            report.reportCsvPath = csvPath;
            report.screenshotPath = captureScreenshotAfterMeasurement && !Application.isBatchMode
                ? screenshotPath
                : string.Empty;

            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), Encoding.UTF8);

            var csv = new StringBuilder(512);
            csv.AppendLine("metric,value");
            csv.Append("seed,").Append(report.seed).AppendLine();
            csv.Append("routeId,").AppendLine(report.routeId);
            csv.Append("timestampUtc,").AppendLine(report.timestampUtc);
            csv.Append("unityVersion,").AppendLine(report.unityVersion);
            csv.Append("windowResolution,").Append(report.windowWidth).Append('x').Append(report.windowHeight).AppendLine();
            csv.Append("qualityLevel,").AppendLine(report.qualityLevel);
            csv.Append("urpAssetName,").AppendLine(report.urpAssetName);
            csv.Append("renderScale,").AppendLine(report.renderScale.ToString("F3", CultureInfo.InvariantCulture));
            csv.Append("vSyncCount,").Append(report.vSyncCount).AppendLine();
            csv.Append("sampleCount,").Append(report.sampleCount).AppendLine();
            csv.Append("totalFrameCount,").Append(report.totalFrameCount).AppendLine();
            csv.Append("samplesTruncated,").Append(report.samplesTruncated).AppendLine();
            csv.Append("actualHorizontalDistanceMeters,").AppendLine(report.actualHorizontalDistanceMeters.ToString("F3", CultureInfo.InvariantCulture));
            csv.Append("waypointsReached,").Append(report.waypointsReached).AppendLine();
            csv.Append("completedRouteLaps,").Append(report.completedRouteLaps).AppendLine();
            csv.Append("meaningfulRouteTraversal,").Append(report.meaningfulRouteTraversal).AppendLine();
            csv.Append("actualMeasuredDurationSeconds,").AppendLine(report.actualMeasuredDurationSeconds.ToString("F3", CultureInfo.InvariantCulture));
            csv.Append("averageFps,").AppendLine(report.averageFps.ToString("F2", CultureInfo.InvariantCulture));
            csv.Append("averageFrameTimeMs,").AppendLine(report.averageFrameTimeMs.ToString("F3", CultureInfo.InvariantCulture));
            csv.Append("minFrameTimeMs,").AppendLine(report.minFrameTimeMs.ToString("F3", CultureInfo.InvariantCulture));
            csv.Append("maxFrameTimeMs,").AppendLine(report.maxFrameTimeMs.ToString("F3", CultureInfo.InvariantCulture));
            csv.Append("p99FrameTimeMs,").AppendLine(report.p99FrameTimeMs.ToString("F3", CultureInfo.InvariantCulture));
            csv.Append("onePercentLowFps,").AppendLine(report.onePercentLowFps.ToString("F2", CultureInfo.InvariantCulture));
            csv.Append("lastDrawCalls,").Append(report.drawCallsAvailable ? report.lastDrawCalls.ToString(CultureInfo.InvariantCulture) : "UNAVAILABLE").AppendLine();
            csv.Append("lastTriangles,").Append(report.trianglesAvailable ? report.lastTriangles.ToString(CultureInfo.InvariantCulture) : "UNAVAILABLE").AppendLine();
            csv.Append("drawCallsAvailable,").Append(report.drawCallsAvailable).AppendLine();
            csv.Append("trianglesAvailable,").Append(report.trianglesAvailable).AppendLine();
            File.WriteAllText(csvPath, csv.ToString(), Encoding.UTF8);
        }

        private void RestorePlayerControl()
        {
            if (target != null)
            {
                target.SetExternalControl(false);
                if (_hasSavedState)
                {
                    target.transform.position = _savedTargetPosition;
                    target.transform.rotation = _savedTargetRotation;
                    if (target.VisualModel != null)
                    {
                        target.VisualModel.localRotation = _savedVisualRotation;
                    }
                }
            }

            if (orbitCamera != null)
            {
                orbitCamera.SetExternalControl(false);
                if (_hasSavedState)
                {
                    orbitCamera.SetPoseDirect(_savedYaw, _savedElevation, _savedDistance);
                }
            }

            if (inputReader != null)
            {
                inputReader.ClearAllInput();
            }

            _hasSavedState = false;
        }

        private void EnsureBuffersAllocated()
        {
            if (_frameTimeSamples == null || _frameTimeSamples.Length != MaxPreallocatedSamples)
            {
                _frameTimeSamples = new float[MaxPreallocatedSamples];
                _sortedSamples = new float[MaxPreallocatedSamples];
            }
        }

        private void StartProfilerRecorders()
        {
            StopProfilerRecorders();
            _drawCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            _trianglesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            _countersSupported = _drawCallsRecorder.Valid || _trianglesRecorder.Valid;
        }

        private void SampleCounters()
        {
            if (_drawCallsRecorder.Valid)
            {
                long val = _drawCallsRecorder.LastValue;
                if (val > 0)
                {
                    _lastDrawCalls = val;
                    _validDrawCallSamples++;
                }
            }

            if (_trianglesRecorder.Valid)
            {
                long val = _trianglesRecorder.LastValue;
                if (val > 0)
                {
                    _lastTriangles = val;
                    _validTriangleSamples++;
                }
            }
        }

        private void StopProfilerRecorders()
        {
            if (_drawCallsRecorder.Valid)
            {
                _drawCallsRecorder.Dispose();
            }

            if (_trianglesRecorder.Valid)
            {
                _trianglesRecorder.Dispose();
            }
        }

        private void ApplyCliOptionsIfPresent()
        {
            if (Application.isEditor)
            {
                return;
            }

            string[] args = System.Environment.GetCommandLineArgs();
            bool autoStart = false;
            int width = 0;
            int height = 0;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-ironfrontier-benchmark":
                        autoStart = true;
                        break;
                    case "-ironfrontier-benchmark-quit":
                        _quitWhenComplete = true;
                        break;
                    case "-ironfrontier-benchmark-width" when i + 1 < args.Length:
                        int.TryParse(args[++i], out width);
                        break;
                    case "-ironfrontier-benchmark-height" when i + 1 < args.Length:
                        int.TryParse(args[++i], out height);
                        break;
                    case "-ironfrontier-benchmark-output" when i + 1 < args.Length:
                        _outputDirectoryOverride = args[++i];
                        break;
                    case "-ironfrontier-capture-shots" when i + 1 < args.Length:
                        _captureShotsDirectory = args[++i];
                        break;
                    case "-ironfrontier-capture-quit":
                        _captureShotsQuit = true;
                        break;
                }
            }

            if (width >= 640 && height >= 360)
            {
                Screen.SetResolution(width, height, FullScreenMode.Windowed);
            }

            if (!string.IsNullOrWhiteSpace(_captureShotsDirectory))
            {
                StartCoroutine(CaptureVerificationShotsRoutine(_captureShotsDirectory));
                return;
            }

            if (autoStart)
            {
                StartCoroutine(StartAfterOneFrame());
            }
        }

        private System.Collections.IEnumerator CaptureVerificationShotsRoutine(string outDir)
        {
            Directory.CreateDirectory(outDir);
            yield return null;
            yield return null;

            Terrain terrain = Terrain.activeTerrain;
            Camera mainCam = Camera.main;
            if (mainCam == null || target == null || orbitCamera == null)
            {
                Debug.LogError("[IronFrontier.Capture] Missing camera, target, or orbitCamera.");
                if (_captureShotsQuit) Application.Quit(1);
                yield break;
            }

            target.SetExternalControl(true);
            orbitCamera.SetExternalControl(true);

            // Helper: capture real runtime camera (collision avoidance active)
            System.Collections.IEnumerator CaptureOrbitShot(string fileName, float tx, float tz, float hullYaw, float yaw, float elev, float dist)
            {
                float ty = terrain != null ? terrain.SampleHeight(new Vector3(tx, 0f, tz)) + terrain.transform.position.y : 2f;
                target.transform.position = new Vector3(tx, ty, tz);
                target.SetHeadingDirect(hullYaw);
                target.SnapToGroundImmediate();
                orbitCamera.enabled = true;
                orbitCamera.ResetView();
                orbitCamera.SetPoseDirect(yaw, elev, dist);
                for (int f = 0; f < 4; f++) yield return null;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(outDir, fileName));
                yield return null;
                yield return null;
            }

            // Helper: capture fixed diagnostic viewpoint (temporarily suspends orbit camera for exact before/after angles)
            System.Collections.IEnumerator CaptureFixedShot(string fileName, Vector3 camPos, Vector3 lookAt, float tx, float tz, float hullYaw)
            {
                float ty = terrain != null ? terrain.SampleHeight(new Vector3(tx, 0f, tz)) + terrain.transform.position.y : 2f;
                target.transform.position = new Vector3(tx, ty, tz);
                target.SetHeadingDirect(hullYaw);
                target.SnapToGroundImmediate();
                orbitCamera.enabled = false;
                mainCam.transform.position = camPos;
                mainCam.transform.LookAt(lookAt);
                yield return null;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(outDir, fileName));
                yield return null;
                yield return null;
                orbitCamera.enabled = true;
            }

            float westRoadY = terrain != null ? terrain.SampleHeight(new Vector3(55f, 0f, 162f)) : 5f;
            float archY = terrain != null ? terrain.SampleHeight(new Vector3(121f, 0f, 212f)) : 2.66f;

            // 1. Flat training area (real orbit camera)
            yield return CaptureOrbitShot("after-flat-training-area.png", 128f, 128f, 0f, 22f, 18f, 12f);

            // 2. West hills & road overview (exact before/after match)
            yield return CaptureFixedShot("after-west-hills-road.png", new Vector3(88f, 28f, 154f), new Vector3(52f, 10f, 184f), 56f, 174f, 0f);

            // 3. West road level (exact before/after match)
            yield return CaptureFixedShot("after-west-road-level.png", new Vector3(55f, westRoadY + 3.0f, 162f), new Vector3(53f, westRoadY + 4.0f, 190f), 54f, 178f, 5f);

            // 4. 30-degree ramp side skirt (exact before/after match)
            yield return CaptureFixedShot("after-ramp30-sideskirt.png", new Vector3(196f, 9f, 64f), new Vector3(190f, 6f, 96f), 182f, 88f, 90f);

            // 5. All 3 slopes overview (10, 20, 30 deg)
            yield return CaptureFixedShot("after-slopes-overview.png", new Vector3(148f, 34f, 128f), new Vector3(194f, 5f, 128f), 185f, 128f, 90f);

            // 6. Uneven ground traversal (south quadrant)
            yield return CaptureOrbitShot("after-uneven-ground.png", 124f, 76f, 90f, 35f, 16f, 10f);

            // 7. Road transitions approaching OverheadArch (hull aimed west along north road)
            yield return CaptureFixedShot("after-road-transitions.png", new Vector3(146f, archY + 5.5f, 212f), new Vector3(114f, archY + 2.5f, 212f), 124f, 212f, 270f);

            // 8. Real TerrainPlaceholderTarget grounded & pitched uphill on 30-degree ramp
            yield return CaptureFixedShot("after-tank-on-ramp30.png", new Vector3(182f, 7.6f, 79f), new Vector3(182f, 6.2f, 88f), 182f, 88f, 90f);

            // 9. Real camera minimum zoom near west hillside
            yield return CaptureOrbitShot("after-camera-min-zoom.png", 56f, 180f, 0f, 90f, 14f, 4f);

            // 10. Real camera maximum zoom low elevation against west hillside
            yield return CaptureOrbitShot("after-camera-max-zoom-terrain.png", 56f, 180f, 0f, 90f, 10f, 16f);

            // 11. Real camera near NarrowPassage wall (hull aligned east along passage)
            yield return CaptureOrbitShot("after-camera-narrow-passage.png", 128f, 174f, 90f, 0f, 16f, 12f);

            // 12. Real camera under OverheadArch looking steeply upward toward arch deck/pillar
            yield return CaptureOrbitShot("after-camera-overhead-arch.png", 121f, 212f, 270f, 0f, 45f, 12f);

            // 13. Real camera low on west slope near previous backface failure site
            yield return CaptureOrbitShot("after-camera-west-slope-guard.png", 44f, 186f, 30f, 120f, 10f, 16f);

            // 14. Real camera & grounded posts pushed against west battlefield boundary
            yield return CaptureOrbitShot("after-boundary-west.png", 6f, 160f, 0f, 90f, 16f, 14f);

            // Log ground clearance stats from the real orbit camera at key stress positions
            Debug.Log("[IronFrontier.Capture] All 14 verification screenshots saved to " + outDir);

            target.SetExternalControl(false);
            orbitCamera.SetExternalControl(false);
            if (_captureShotsQuit)
            {
                Application.Quit(0);
            }
        }

        private System.Collections.IEnumerator StartAfterOneFrame()
        {
            yield return null;
            yield return null;
            StartBenchmark();
        }
    }
}
