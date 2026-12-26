using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using IronFrontier.Simulation;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Opt-in development benchmark and handling measurement runner for VehicleDynamicsTest (IF-006).
    /// Measures:
    ///   - Real-terrain handling metrics (0->45 km/h accel, caps, brake dist, coast gravel vs grass,
    ///     neutral/high-speed turn rate, 30-deg climb, 20-deg park hold, static sag, bump settle).
    ///   - 1-, 3-, and 10-vehicle offline simulation + render benchmarks (CPU ms avg/P99, total tick ms,
    ///     ground probes, collision queries, FPS, memory, steady-state GC allocations, truncation).
    /// Zero automatic execution during normal startup.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrackedVehicleBenchmarkRunner : MonoBehaviour
    {
        [Serializable]
        public sealed class TurnMetricEntry
        {
            public float targetSpeedKmh;
            public float steadySpeedKmh;
            public float steadyYawRateDegPerSec;
            public float turningRadiusMeters;
            public float responseTime3DegPerSec;
            public float responseTime50PctSteady;
        }

        [Serializable]
        public sealed class CoastMetricEntry
        {
            public string surface;
            public float startSpeedKmh;
            public float distanceMeters;
            public float timeSeconds;
            public float minSpeedSeenMps;
        }

        [Serializable]
        public sealed class ThinPostCollisionResult
        {
            public string postName;
            public bool lowSpeedBlocked;
            public bool maxSpeedBlocked;
            public bool reverseBlocked;
            public bool turnBlocked;
            public float maxSpeedClosestFrontX;
            public float postInnerFaceX;
            public float penetrationMeters;
            public float residualSpeedAfterContactMps;
            public bool reverseEscapeSucceeded;
        }

        [Serializable]
        public sealed class HandlingMetricsReport
        {
            public string timestampUtc;
            public string unityVersion;
            public string deviceModel;
            public string graphicsDeviceName;
            public float accel0To45GravelSeconds;
            public float maxForwardGravelKmh;
            public float maxReverseGravelKmh;
            public float brake45To0GravelMeters;
            public float brake45To0GravelSeconds;
            public bool brakeBeforeReverseVerified;
            public float coast45GravelMeters;
            public float coast45GrassMeters;
            public float neutralTurnGravelDegPerSec;
            public float highSpeedTurnGravelDegPerSec;
            public float ramp30ClimbSpeedKmh;
            public float ramp20ParkHoldDriftMeters;
            public float staticSagMeters;
            public float bumpSettleSeconds;
            public float maxPenetrationMeters;
            public TurnMetricEntry[] turnMetrics;
            public CoastMetricEntry[] coastMetrics;
            public ThinPostCollisionResult[] thinPostResults;
        }

        [Serializable]
        public sealed class FrameTraceSummary
        {
            public string timestampUtc;
            public string label;
            public int targetFps;
            public int vSyncCount;
            public int windowWidth;
            public int windowHeight;
            public string phase;
            public int frames;
            public float durationSeconds;
            public float averageFps;
            public float avgFrameTimeMs;
            public float minFrameTimeMs;
            public float maxFrameTimeMs;
            public float p99FrameTimeMs;
            public float onePercentLowFps;
            public float maxRootJumpPerFrameM;
            public float meanMovingRootJumpM;
            public float zeroMoveFrameRatio;
            public float maxRootToVisualDeltaM;
            public float avgCameraLagBehindNominalM;
            public float maxCameraLagBehindNominalM;
            public float speedEndKmh;
        }

        [Serializable]
        public sealed class FrameTraceBundle
        {
            public FrameTraceSummary[] summaries;
        }

        private sealed class FlatGravelProbe : ITrackedEnvironmentProbe
        {
            public bool TrySampleWheelGround(Vector3 mountWorldPos, Vector3 castDirection, float maxDistance, float walkableNormalMinY, bool allowFallbackCast, out float hitDistance, out Vector3 hitPoint, out Vector3 hitNormal, out SurfaceType surfaceType)
            {
                hitDistance = Mathf.Max(0f, mountWorldPos.y);
                hitPoint = new Vector3(mountWorldPos.x, 0f, mountWorldPos.z);
                hitNormal = Vector3.up;
                surfaceType = SurfaceType.ConcreteRoad;
                return hitDistance <= maxDistance;
            }
            public bool TrySampleSinglePoint(Vector3 position, bool allowFallbackCast, float walkableNormalMinY, out float groundY, out Vector3 groundNormal)
            {
                groundY = 0f; groundNormal = Vector3.up; return true;
            }
            public bool IsFootprintBlocked(Vector3 position, float yawDegrees, Vector3 halfExtents, float collisionHeight) => false;
            public bool SweepBox(Vector3 origin, Vector3 halfExtents, Vector3 direction, Quaternion orientation, float maxDistance, float walkableNormalMinY, out float hitDistance, out Vector3 hitNormal)
            {
                hitDistance = float.MaxValue; hitNormal = Vector3.zero; return false;
            }
            public bool ProbeSteepPoint(Vector3 probePos, float referenceY, float walkableNormalMinY, out Vector3 steepNormal)
            {
                steepNormal = Vector3.up; return false;
            }
        }

        [Serializable]
        public sealed class TrackedBenchReport
        {
            public string timestampUtc;
            public string unityVersion;
            public string deviceModel;
            public string graphicsDeviceName;
            public int vehicleCount;
            public int windowWidth;
            public int windowHeight;
            public float durationSeconds;
            public int totalFrames;
            public int sampleCount;
            public bool samplesTruncated;
            public float averageFps;
            public float averageFrameTimeMs;
            public float p99FrameTimeMs;
            public float onePercentLowFps;
            public int totalSimTicks;
            public float avgTickTotalSimMs;
            public float avgPerVehicleSimMs;
            public float p99PerVehicleSimMs;
            public int avgGroundProbesPerTick;
            public int avgCollisionQueriesPerTick;
            public long steadyStateGcAllocBytes;
            public long totalAllocatedMemoryBytes;
            public long totalReservedMemoryBytes;
            public long gcTotalMemoryBytes;
            public float averageVehicleDisplacementMeters;
        }

        [Serializable]
        public sealed class IntegratedBenchReport
        {
            public string timestampUtc;
            public string benchmarkKind = "integrated-rendered-vehicles";
            public string unityVersion;
            public string deviceModel;
            public string graphicsDeviceName;
            public int renderedVehicleCount;
            public int minVisibleVehicles;
            public float avgVisibleVehicles;
            public int windowWidth;
            public int windowHeight;
            public int renderWidth;
            public int renderHeight;
            public float warmupSeconds;
            public float durationSeconds;
            public int totalFrames;
            public int sampleCount;
            public bool samplesTruncated;
            public float averageFps;
            public float averageFrameTimeMs;
            public float p99FrameTimeMs;
            public float onePercentLowFps;
            public int totalSimTicksAllVehicles;
            public float avgTickTotalSimMs;
            public float avgPerVehicleSimMs;
            public float p99PerVehicleSimMs;
            public float avgPresentationMsPerVehiclePerFrame;
            public int avgGroundProbesPerTick;
            public int avgCollisionQueriesPerTick;
            public long totalSimGcAllocBytes;
            public long totalPresentationGcAllocBytes;
            public bool drawCallsAvailable;
            public bool trianglesAvailable;
            public float avgDrawCalls;
            public float avgTriangles;
            public long totalAllocatedMemoryBytes;
            public long totalReservedMemoryBytes;
            public long gcTotalMemoryBytes;
            public float averageVehicleDisplacementMeters;
            public float maxAuthoritativeOverlapMeters;
            public string screenshotPath;
        }

        [SerializeField] private TrackedVehicleAdapter primaryVehicle;
        [SerializeField] private GameObject extraVehiclePrefabOrTemplate;

        private bool _cliTriggered;
        private string _outDir = string.Empty;
        private string _shotsDir = string.Empty;
        private string _traceDir = string.Empty;
        private int _targetFps = -1;
        private float _integratedSeconds = 30.0f;
        private bool _quitWhenDone;
        private readonly Plane[] _frustumPlanes = new Plane[6];

        public void Configure(TrackedVehicleAdapter primary)
        {
            primaryVehicle = primary;
        }

        private void Start()
        {
            if (Application.isEditor || _cliTriggered)
            {
                return;
            }

            string[] args = Environment.GetCommandLineArgs();
            bool runBench = false;
            bool runIntegratedBench = false;
            bool runShots = false;
            bool runTrace = false;
            bool runHandlingOnly = false;
            int width = 1280;
            int height = 720;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-ironfrontier-tracked-bench":
                        runBench = true;
                        break;
                    case "-ironfrontier-tracked-integrated-bench":
                        runIntegratedBench = true;
                        break;
                    case "-ironfrontier-tracked-integrated-seconds" when i + 1 < args.Length:
                        if (float.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedSec) && parsedSec > 0f)
                        {
                            _integratedSeconds = parsedSec;
                        }
                        break;
                    case "-ironfrontier-tracked-handling":
                        runHandlingOnly = true;
                        break;
                    case "-ironfrontier-tracked-output" when i + 1 < args.Length:
                        _outDir = args[++i];
                        break;
                    case "-ironfrontier-tracked-trace" when i + 1 < args.Length:
                        runTrace = true;
                        _traceDir = args[++i];
                        break;
                    case "-ironfrontier-tracked-fps" when i + 1 < args.Length:
                        int.TryParse(args[++i], out _targetFps);
                        break;
                    case "-ironfrontier-tracked-width" when i + 1 < args.Length:
                        int.TryParse(args[++i], out width);
                        break;
                    case "-ironfrontier-tracked-height" when i + 1 < args.Length:
                        int.TryParse(args[++i], out height);
                        break;
                    case "-ironfrontier-tracked-shots" when i + 1 < args.Length:
                        runShots = true;
                        _shotsDir = args[++i];
                        break;
                    case "-ironfrontier-tracked-quit":
                        _quitWhenDone = true;
                        break;
                }
            }

            if (runBench || runIntegratedBench || runShots || runTrace || runHandlingOnly)
            {
                _cliTriggered = true;
                Screen.SetResolution(width, height, FullScreenMode.Windowed);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = _targetFps > 0 ? _targetFps : -1;
                if (string.IsNullOrEmpty(_outDir))
                {
                    _outDir = Path.Combine(Application.persistentDataPath, "TrackedBenchmarks");
                }

                StartCoroutine(RunCliSequence(runBench, runIntegratedBench, runHandlingOnly, runShots, runTrace, width, height));
            }
        }

        private System.Collections.IEnumerator RunCliSequence(bool runBench, bool runIntegratedBench, bool runHandlingOnly, bool runShots, bool runTrace, int width, int height)
        {
            yield return null;
            yield return null;
            Directory.CreateDirectory(_outDir);

            if (runShots && !string.IsNullOrEmpty(_shotsDir))
            {
                Directory.CreateDirectory(_shotsDir);
                yield return CaptureShot(Path.Combine(_shotsDir, "tracked-spawn-hud.png"));

                if (primaryVehicle != null)
                {
                    ThirdPersonOrbitCamera orbit = FindAnyObjectByType<ThirdPersonOrbitCamera>();
                    primaryVehicle.ResetAtPose(new Vector3(48f, 0f, -35f), 0f);
                    for (int i = 0; i < 180; i++) primaryVehicle.StepFixedExternal(new TrackedVehicleCommand((uint)(i + 1), 1f, 0f));
                    primaryVehicle.SyncPresentation(0f, immediate: true);
                    if (orbit != null) { orbit.SetPoseDirect(28f, 22f, 11f); orbit.ResetView(); orbit.SetPoseDirect(28f, 22f, 11f); }
                    yield return CaptureShot(Path.Combine(_shotsDir, "tracked-ramp-climb.png"));

                    primaryVehicle.ResetAtPose(new Vector3(-30f, 0f, -152f), 0f);
                    for (int i = 0; i < 120; i++) primaryVehicle.StepFixedExternal(new TrackedVehicleCommand((uint)(i + 1), 0.75f, 0f));
                    primaryVehicle.SyncPresentation(0f, immediate: true);
                    if (orbit != null) { orbit.SetPoseDirect(62f, 16f, 9f); orbit.ResetView(); orbit.SetPoseDirect(62f, 16f, 9f); }
                    yield return CaptureShot(Path.Combine(_shotsDir, "tracked-bumps.png"));

                    // Thin roadside post contact shot (BrakeMarker_0m at x = -11.2, z = 0)
                    primaryVehicle.ResetAtPose(new Vector3(-6.0f, 0f, 0f), 270f);
                    for (int i = 0; i < 120; i++) primaryVehicle.StepFixedExternal(new TrackedVehicleCommand((uint)(i + 1), 1f, 0f));
                    primaryVehicle.SyncPresentation(0f, immediate: true);
                    if (orbit != null) { orbit.SetPoseDirect(320f, 18f, 9f); orbit.ResetView(); orbit.SetPoseDirect(320f, 18f, 9f); }
                    yield return CaptureShot(Path.Combine(_shotsDir, "tracked-thin-post-stop.png"));

                    // High-speed straight lane shot (45 km/h)
                    primaryVehicle.ResetAtPose(new Vector3(0f, 0f, -190f), 0f);
                    primaryVehicle.Simulator.SetLinearVelocityDirectForTest(12.5f);
                    for (int i = 0; i < 30; i++) primaryVehicle.StepFixedExternal(new TrackedVehicleCommand((uint)(i + 1), 1f, 0f));
                    primaryVehicle.SyncPresentation(0f, immediate: true);
                    if (orbit != null) { orbit.ResetView(); }
                    yield return CaptureShot(Path.Combine(_shotsDir, "tracked-high-speed.png"));

                    primaryVehicle.ResetToSpawn();
                    if (orbit != null) orbit.ResetView();
                }
            }

            if (runTrace && primaryVehicle != null && !string.IsNullOrEmpty(_traceDir))
            {
                Directory.CreateDirectory(_traceDir);
                yield return RunPresentationTraceSuite(_traceDir, width, height);
            }

            if ((runBench || runHandlingOnly) && primaryVehicle != null)
            {
                RunHandlingMeasurementSuite(_outDir);
            }

            if (runBench && primaryVehicle != null)
            {
                yield return RunScaledBenchmark(1, width, height, 6.0f, _outDir);
                yield return RunScaledBenchmark(3, width, height, 6.0f, _outDir);
                yield return RunScaledBenchmark(10, width, height, 6.0f, _outDir);
            }

            if (runIntegratedBench && primaryVehicle != null)
            {
                yield return RunIntegratedRenderedBenchmark(1, width, height, 3.0f, _integratedSeconds, _outDir);
                yield return RunIntegratedRenderedBenchmark(3, width, height, 3.0f, _integratedSeconds, _outDir);
                yield return RunIntegratedRenderedBenchmark(10, width, height, 3.0f, _integratedSeconds, _outDir);
            }

            if (_quitWhenDone)
            {
                yield return null;
                Application.Quit(0);
            }
        }

        private System.Collections.IEnumerator RunPresentationTraceSuite(string traceDir, int width, int height)
        {
            ThirdPersonOrbitCamera orbit = FindAnyObjectByType<ThirdPersonOrbitCamera>();
            string fpsLabel = _targetFps > 0 ? $"fps{_targetFps}" : "uncapped";
            var summaries = new List<FrameTraceSummary>(3);

            if (orbit != null) orbit.SetExternalControl(true);

            // Phase 1: stationary (1.5 s)
            yield return CaptureTracePhase(traceDir, fpsLabel, "stationary", 0f, 1.5f, width, height, orbit, summaries);
            // Phase 2: low speed (~15 km/h = 4.17 m/s, 2.5 s)
            yield return CaptureTracePhase(traceDir, fpsLabel, "low_speed", 4.17f, 2.5f, width, height, orbit, summaries);
            // Phase 3: max speed (~45 km/h = 12.5 m/s, 3.0 s)
            yield return CaptureTracePhase(traceDir, fpsLabel, "max_speed", 12.5f, 3.0f, width, height, orbit, summaries);

            if (orbit != null) orbit.SetExternalControl(false);
            primaryVehicle.SetExternalControl(false, TrackedVehicleCommand.Neutral(0));
            primaryVehicle.ResetToSpawn();
            if (orbit != null) orbit.ResetView();

            var bundle = new FrameTraceBundle { summaries = summaries.ToArray() };
            string jsonPath = Path.Combine(traceDir, $"trace-{fpsLabel}.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(bundle, true), new UTF8Encoding(false));
            Debug.Log($"[IF-006 Trace] Saved {jsonPath}");
        }

        private System.Collections.IEnumerator CaptureTracePhase(
            string traceDir,
            string fpsLabel,
            string phase,
            float initSpeedMps,
            float durationSeconds,
            int width,
            int height,
            ThirdPersonOrbitCamera orbit,
            List<FrameTraceSummary> summaries)
        {
            primaryVehicle.ResetAtPose(new Vector3(0f, 0f, -190f), 0f);
            float throttle = initSpeedMps > 8f ? 1.0f : (initSpeedMps > 0.5f ? 0.35f : 0f);
            if (initSpeedMps > 0.01f)
            {
                primaryVehicle.Simulator.SetLinearVelocityDirectForTest(initSpeedMps);
            }
            primaryVehicle.SetExternalControl(true, new TrackedVehicleCommand(1, throttle, 0f));
            if (orbit != null) { orbit.ResetView(); orbit.SetPoseDirect(0f, 25f, 8f); }

            // Warmup 0.5 s so camera & speed stabilize before measuring.
            float warmupEnd = Time.realtimeSinceStartup + 0.5f;
            uint seq = 10;
            while (Time.realtimeSinceStartup < warmupEnd)
            {
                primaryVehicle.SetExternalControl(true, new TrackedVehicleCommand(seq++, throttle, 0f));
                yield return null;
            }

            Vector3 nominalCamOffset = orbit != null
                ? Quaternion.Euler(orbit.ElevationDegrees, orbit.YawDegrees, 0f) * Vector3.back * orbit.Distance
                : new Vector3(0f, 3.4f, -7.25f);

            var csv = new StringBuilder(65536);
            csv.AppendLine("frame,unscaledDtMs,simTick,rootPosX,rootPosY,rootPosZ,rootStepJumpM,visualDeltaM,camTargetPosZ,camPosZ,camLagM,yawDeg,pitchDeg,rollDeg,speedKmh");

            var frameTimesMs = new List<float>(4096);
            int frames = 0;
            int zeroMoveFrames = 0;
            float maxRootJump = 0f;
            float sumMovingJump = 0f;
            int movingFrames = 0;
            float maxVisualDelta = 0f;
            float sumCamLag = 0f;
            float maxCamLag = 0f;
            float elapsed = 0f;
            Vector3 prevRootPos = primaryVehicle.transform.position;
            Transform visHull = primaryVehicle.transform.Find("VisualHull");
            Transform camTgt = primaryVehicle.CameraTarget;

            while (elapsed < durationSeconds)
            {
                primaryVehicle.SetExternalControl(true, new TrackedVehicleCommand(seq++, throttle, 0f));
                yield return null;

                float fdt = Time.unscaledDeltaTime;
                elapsed += fdt;
                float fdtMs = fdt * 1000f;
                frameTimesMs.Add(fdtMs);
                frames++;

                Vector3 rootPos = primaryVehicle.transform.position;
                float jump = Vector3.Distance(rootPos, prevRootPos);
                prevRootPos = rootPos;
                if (jump > maxRootJump) maxRootJump = jump;
                if (jump < 0.0005f) zeroMoveFrames++;
                else { sumMovingJump += jump; movingFrames++; }

                float visDelta = visHull != null ? Vector3.Distance(visHull.position, rootPos) : 0f;
                if (visDelta > maxVisualDelta) maxVisualDelta = visDelta;

                Vector3 tgtPos = camTgt != null ? camTgt.position : (rootPos + Vector3.up * 1.15f);
                Vector3 camPos = orbit != null ? orbit.transform.position : tgtPos + nominalCamOffset;
                Vector3 idealCamPos = (rootPos + Vector3.up * 1.15f) + nominalCamOffset;
                // Positive lag means camera trails behind the tank's forward (+Z) motion.
                float camLag = idealCamPos.z - camPos.z;
                sumCamLag += camLag;
                if (Mathf.Abs(camLag) > Mathf.Abs(maxCamLag)) maxCamLag = camLag;

                TrackedVehicleStateSnapshot s = primaryVehicle.CurrentState;
                csv.Append(frames).Append(',')
                   .Append(fdtMs.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                   .Append(s.Tick).Append(',')
                   .Append(rootPos.x.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                   .Append(rootPos.y.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                   .Append(rootPos.z.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                   .Append(jump.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                   .Append(visDelta.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                   .Append(tgtPos.z.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                   .Append(camPos.z.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                   .Append(camLag.ToString("F4", CultureInfo.InvariantCulture)).Append(',')
                   .Append(s.YawDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                   .Append(s.PitchDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                   .Append(s.RollDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
                   .Append(s.SpeedKmh.ToString("F2", CultureInfo.InvariantCulture)).Append('\n');
            }

            string csvPath = Path.Combine(traceDir, $"trace-{fpsLabel}-{phase}.csv");
            File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(false));

            frameTimesMs.Sort();
            float sumMs = 0f;
            for (int i = 0; i < frameTimesMs.Count; i++) sumMs += frameTimesMs[i];
            float avgMs = frames > 0 ? sumMs / frames : 0f;
            float minMs = frames > 0 ? frameTimesMs[0] : 0f;
            float maxMs = frames > 0 ? frameTimesMs[frames - 1] : 0f;
            float p99Ms = frames > 0 ? frameTimesMs[Mathf.Clamp(Mathf.CeilToInt(frames * 0.99f) - 1, 0, frames - 1)] : 0f;
            int slowN = Mathf.Max(1, Mathf.CeilToInt(frames * 0.01f));
            float slowSum = 0f;
            for (int i = frames - slowN; i < frames; i++) slowSum += frameTimesMs[i];
            float low1 = slowSum > 0.0001f ? 1000f / (slowSum / slowN) : 0f;

            var summary = new FrameTraceSummary
            {
                timestampUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                label = fpsLabel,
                targetFps = _targetFps,
                vSyncCount = QualitySettings.vSyncCount,
                windowWidth = width,
                windowHeight = height,
                phase = phase,
                frames = frames,
                durationSeconds = elapsed,
                averageFps = elapsed > 0.001f ? frames / elapsed : 0f,
                avgFrameTimeMs = avgMs,
                minFrameTimeMs = minMs,
                maxFrameTimeMs = maxMs,
                p99FrameTimeMs = p99Ms,
                onePercentLowFps = low1,
                maxRootJumpPerFrameM = maxRootJump,
                meanMovingRootJumpM = movingFrames > 0 ? sumMovingJump / movingFrames : 0f,
                zeroMoveFrameRatio = frames > 0 ? (float)zeroMoveFrames / frames : 0f,
                maxRootToVisualDeltaM = maxVisualDelta,
                avgCameraLagBehindNominalM = frames > 0 ? sumCamLag / frames : 0f,
                maxCameraLagBehindNominalM = maxCamLag,
                speedEndKmh = primaryVehicle.CurrentState.SpeedKmh
            };
            summaries.Add(summary);
            Debug.Log($"[IF-006 Trace {fpsLabel}/{phase}] fps={summary.averageFps:F1} avg={avgMs:F2}ms p99={p99Ms:F2}ms maxJump={maxRootJump:F3}m zeroMove={summary.zeroMoveFrameRatio * 100f:F1}% camLagAvg={summary.avgCameraLagBehindNominalM:F3}m spd={summary.speedEndKmh:F1}km/h");
        }

        private System.Collections.IEnumerator CaptureShot(string path)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(path);
            Debug.Log($"[IF-006] Screenshot captured: {path}");
            yield return null;
        }

        public HandlingMetricsReport RunHandlingMeasurementSuite(string outDir)
        {
            var r = new HandlingMetricsReport
            {
                timestampUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                deviceModel = SystemInfo.deviceModel,
                graphicsDeviceName = SystemInfo.graphicsDeviceName
            };

            TrackedVehicleProfile prof = primaryVehicle.Profile.Clone();
            UnityTrackedEnvironmentProbe probe = primaryVehicle.Probe;
            var sim = new TrackedVehicleSimulator(prof, probe);
            float dt = prof.FixedDeltaTime;

            // 1. Flat gravel acceleration lane (x = 0, z = -190 -> +190, yaw = 0)
            sim.ResetState(new Vector3(0f, 0f, -190f), 0f, snapToStaticSag: true);
            for (int i = 0; i < 60; i++) sim.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), dt);
            r.staticSagMeters = sim.CurrentState.Wheels.AverageCompression;

            r.accel0To45GravelSeconds = -1f;
            for (int i = 0; i < 900; i++)
            {
                TrackedVehicleStateSnapshot s = sim.Step(new TrackedVehicleCommand((uint)(i + 100), 1f, 0f), dt);
                if (s.SpeedKmh > r.maxForwardGravelKmh) r.maxForwardGravelKmh = s.SpeedKmh;
                if (r.accel0To45GravelSeconds < 0f && s.SpeedKmh >= 44.0f) r.accel0To45GravelSeconds = (i + 1) * dt;
            }

            // 2. Service braking from top speed (distance + time)
            float brakeStartZ = sim.Position.z;
            int brakeTicks = 0;
            for (int i = 0; i < 300; i++)
            {
                brakeTicks++;
                TrackedVehicleStateSnapshot s = sim.Step(new TrackedVehicleCommand((uint)(i + 1100), 0f, 0f, serviceBrake: true), dt);
                if (s.ForwardSpeedMps <= 0.05f) break;
            }
            r.brake45To0GravelMeters = sim.Position.z - brakeStartZ;
            r.brake45To0GravelSeconds = brakeTicks * dt;

            // 2b. Brake-before-reverse check (S while moving forward > 0.25 m/s)
            sim.SetLinearVelocityDirectForTest(10.0f);
            TrackedVehicleStateSnapshot bbr = sim.Step(new TrackedVehicleCommand(1450, -1f, 0f), dt);
            r.brakeBeforeReverseVerified = bbr.DriveMode == TrackedDriveMode.Braking && bbr.ForwardSpeedMps > 0f;

            // 3. Reverse cap on gravel
            sim.ResetState(new Vector3(0f, 0f, 0f), 0f, snapToStaticSag: true);
            for (int i = 0; i < 480; i++)
            {
                TrackedVehicleStateSnapshot s = sim.Step(new TrackedVehicleCommand((uint)(i + 1500), -1f, 0f), dt);
                if (s.ForwardSpeedMps < 0f && s.SpeedKmh > r.maxReverseGravelKmh) r.maxReverseGravelKmh = s.SpeedKmh;
            }

            // 4. Neutral coasting matrix: 20/30/45 km/h on Gravel (x=0), Earth (x=-100), Grass (x=-65)
            float[] coastSpeedsKmh = { 20f, 30f, 45f };
            var coastList = new List<CoastMetricEntry>(9);
            uint seqBase = 2000;
            foreach (var surfInfo in new[] { (name: "Gravel", x: 0f, z: -180f), (name: "Earth", x: -100f, z: 45f), (name: "Grass", x: -65f, z: -180f) })
            {
                foreach (float spdKmh in coastSpeedsKmh)
                {
                    float startMps = spdKmh / 3.6f;
                    sim.ResetState(new Vector3(surfInfo.x, 0f, surfInfo.z), 0f, snapToStaticSag: true);
                    sim.SetLinearVelocityDirectForTest(startMps);
                    float zStart = sim.Position.z;
                    float minV = startMps;
                    int cTicks = 0;
                    for (int i = 0; i < 3000; i++)
                    {
                        cTicks++;
                        TrackedVehicleStateSnapshot s = sim.Step(TrackedVehicleCommand.Neutral(seqBase++), dt);
                        if (s.ForwardSpeedMps < minV) minV = s.ForwardSpeedMps;
                        if (s.ForwardSpeedMps <= 0.02f) break;
                    }
                    float dist = sim.Position.z - zStart;
                    coastList.Add(new CoastMetricEntry
                    {
                        surface = surfInfo.name,
                        startSpeedKmh = spdKmh,
                        distanceMeters = dist,
                        timeSeconds = cTicks * dt,
                        minSpeedSeenMps = minV
                    });
                    if (surfInfo.name == "Gravel" && Mathf.Approximately(spdKmh, 45f)) r.coast45GravelMeters = dist;
                    if (surfInfo.name == "Grass" && Mathf.Approximately(spdKmh, 45f)) r.coast45GrassMeters = dist;
                }
            }
            r.coastMetrics = coastList.ToArray();

            // 5. Neutral turn on gravel pad + steady turning matrix at 10, 20, 30, 45 km/h (unobstructed flat dry gravel)
            sim.ResetState(new Vector3(0f, 0f, -40f), 0f, snapToStaticSag: true);
            for (int i = 0; i < 120; i++) sim.Step(new TrackedVehicleCommand((uint)(i + 8000), 0f, 1f), dt);
            r.neutralTurnGravelDegPerSec = sim.YawRateDegPerSec;

            var flatGravelSim = new TrackedVehicleSimulator(prof, new FlatGravelProbe());
            float[] turnSpeedsKmh = { 10f, 20f, 30f, 45f };
            var turnList = new List<TurnMetricEntry>(4);
            foreach (float targetKmh in turnSpeedsKmh)
            {
                float targetMps = targetKmh / 3.6f;
                flatGravelSim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
                flatGravelSim.SetLinearVelocityDirectForTest(targetMps);
                // Throttle tuned loosely to hold speed roughly near target during full steer;
                // at 45 km/h full throttle (1.0), lower speeds proportional throttle.
                var yawHistory = new float[180];
                float resp3Deg = -1f;
                for (int i = 0; i < 180; i++) // 3.0 s full right steer with speed-holding throttle
                {
                    float speedErr = targetMps - flatGravelSim.ForwardSpeedMps;
                    float throttle = targetKmh >= 44f ? 1.0f : Mathf.Clamp(0.75f + speedErr * 0.35f, 0.15f, 1.0f);
                    TrackedVehicleStateSnapshot s = flatGravelSim.Step(new TrackedVehicleCommand(seqBase++, throttle, 1f), dt);
                    yawHistory[i] = Mathf.Abs(s.YawRateDegPerSec);
                    if (resp3Deg < 0f && yawHistory[i] >= 3.0f) resp3Deg = (i + 1) * dt;
                }
                float steadyYaw = 0f;
                for (int i = 150; i < 180; i++) steadyYaw += yawHistory[i];
                steadyYaw /= 30f;
                float steadySpeedMps = Mathf.Abs(flatGravelSim.ForwardSpeedMps);
                float omegaRad = steadyYaw * Mathf.Deg2Rad;
                float radius = omegaRad > 0.001f ? steadySpeedMps / omegaRad : 9999f;
                float resp50 = -1f;
                if (steadyYaw > 0.5f)
                {
                    for (int i = 0; i < 180; i++)
                    {
                        if (yawHistory[i] >= steadyYaw * 0.5f) { resp50 = (i + 1) * dt; break; }
                    }
                }
                turnList.Add(new TurnMetricEntry
                {
                    targetSpeedKmh = targetKmh,
                    steadySpeedKmh = steadySpeedMps * 3.6f,
                    steadyYawRateDegPerSec = steadyYaw,
                    turningRadiusMeters = radius,
                    responseTime3DegPerSec = resp3Deg,
                    responseTime50PctSteady = resp50
                });
                if (Mathf.Approximately(targetKmh, 45f)) r.highSpeedTurnGravelDegPerSec = steadyYaw;
            }
            r.turnMetrics = turnList.ToArray();

            // 5b. Thin roadside railing post collision checks (BrakeMarker_0m width 0.35 m, LaneMarker_0 width 0.50 m)
            var postResults = new List<ThinPostCollisionResult>(2);
            foreach (var post in new[] { (name: "BrakeMarker_0m", px: -11.2f, pz: 0f, hw: 0.175f), (name: "LaneMarker_0", px: -13.0f, pz: 0f, hw: 0.25f) })
            {
                float innerFaceX = post.px + post.hw; // tank approaches from right (x = -5.5, yaw = 270 -> heading -X)
                var pr = new ThinPostCollisionResult { postName = post.name, postInnerFaceX = innerFaceX };

                // Low speed approach (2 m/s)
                sim.ResetState(new Vector3(innerFaceX + 4.5f, 0f, post.pz), 270f, snapToStaticSag: true);
                sim.SetLinearVelocityDirectForTest(2.0f);
                for (int i = 0; i < 180; i++) sim.Step(new TrackedVehicleCommand(seqBase++, 0.35f, 0f), dt);
                float lowFrontX = sim.Position.x - prof.footprintHalfLengthM;
                pr.lowSpeedBlocked = lowFrontX >= innerFaceX - 0.05f;

                // Max speed approach (45 km/h = 12.5 m/s)
                sim.ResetState(new Vector3(innerFaceX + 8.0f, 0f, post.pz), 270f, snapToStaticSag: true);
                sim.SetLinearVelocityDirectForTest(12.5f);
                for (int i = 0; i < 120; i++) sim.Step(new TrackedVehicleCommand(seqBase++, 1.0f, 0f), dt);
                float maxFrontX = sim.Position.x - prof.footprintHalfLengthM;
                pr.maxSpeedClosestFrontX = maxFrontX;
                pr.maxSpeedBlocked = maxFrontX >= innerFaceX - 0.05f;
                pr.penetrationMeters = Mathf.Max(0f, innerFaceX - maxFrontX);
                pr.residualSpeedAfterContactMps = Mathf.Abs(sim.ForwardSpeedMps);
                if (pr.penetrationMeters > r.maxPenetrationMeters) r.maxPenetrationMeters = pr.penetrationMeters;

                // Safe reverse escape from contact
                float xBeforeRev = sim.Position.x;
                for (int i = 0; i < 60; i++) sim.Step(new TrackedVehicleCommand(seqBase++, -1.0f, 0f), dt);
                pr.reverseEscapeSucceeded = sim.Position.x > xBeforeRev + 0.5f;

                // Reverse approach into post (yaw = 90 -> heading +X, reversing toward -X)
                sim.ResetState(new Vector3(innerFaceX + 6.0f, 0f, post.pz), 90f, snapToStaticSag: true);
                sim.SetLinearVelocityDirectForTest(-5.0f);
                for (int i = 0; i < 180; i++) sim.Step(new TrackedVehicleCommand(seqBase++, -1.0f, 0f), dt);
                float revBackX = sim.Position.x - prof.footprintHalfLengthM;
                pr.reverseBlocked = revBackX >= innerFaceX - 0.05f;

                // Turn near post corner: run 180 ticks (3.0 s) so corner sweeps across post face.
                sim.ResetState(new Vector3(innerFaceX + 2.6f, 0f, post.pz + 1.0f), 270f, snapToStaticSag: true);
                bool anyTurnBlocked = false;
                for (int i = 0; i < 180; i++)
                {
                    TrackedVehicleStateSnapshot s = sim.Step(new TrackedVehicleCommand(seqBase++, 0f, -1.0f), dt);
                    if (s.BlockedThisTick) anyTurnBlocked = true;
                }
                pr.turnBlocked = anyTurnBlocked;
                postResults.Add(pr);
            }
            r.thinPostResults = postResults.ToArray();

            // 6. 30-degree ramp climb (x = 48, z = -30 -> +40)
            sim.ResetState(new Vector3(48f, 0f, -35f), 0f, snapToStaticSag: true);
            for (int i = 0; i < 360; i++) sim.Step(new TrackedVehicleCommand((uint)(i + 8500), 1f, 0f), dt);
            r.ramp30ClimbSpeedKmh = sim.CurrentState.SpeedKmh;

            // 7. 20-degree park hold (x = 34, z = 0)
            sim.ResetState(new Vector3(34f, 0f, -10f), 0f, snapToStaticSag: true);
            float p0z = sim.Position.z;
            for (int i = 0; i < 120; i++) sim.Step(TrackedVehicleCommand.Neutral((uint)(i + 9000)), dt);
            r.ramp20ParkHoldDriftMeters = Mathf.Abs(sim.Position.z - p0z);

            // 8. Bump settle time (drop +0.10 m on flat pad)
            sim.ResetState(new Vector3(0f, 0f, -40f), 0f, snapToStaticSag: true);
            float eqY = sim.Position.y;
            sim.SetHullPoseDirectForTest(new Vector3(0f, eqY + 0.10f, -40f), 0f);
            sim.SetLinearVelocityDirectForTest(0f, 0f, -0.3f);
            r.bumpSettleSeconds = -1f;
            int stableTicks = 0;
            for (int i = 0; i < 180; i++)
            {
                sim.Step(TrackedVehicleCommand.Neutral((uint)(i + 9500)), dt);
                if (Mathf.Abs(sim.Position.y - eqY) < 0.015f && Mathf.Abs(sim.VerticalVelocityMps) < 0.05f)
                {
                    stableTicks++;
                    if (stableTicks >= 10 && r.bumpSettleSeconds < 0f) r.bumpSettleSeconds = (i + 1) * dt;
                }
                else
                {
                    stableTicks = 0;
                }
            }

            string jsonPath = Path.Combine(outDir, "handling-metrics.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(r, true), new UTF8Encoding(false));
            string csvPath = Path.Combine(outDir, "handling-metrics.csv");
            File.WriteAllText(csvPath,
                "metric,value\n" +
                $"accel_0_to_45_gravel_s,{r.accel0To45GravelSeconds:F3}\n" +
                $"max_forward_gravel_kmh,{r.maxForwardGravelKmh:F3}\n" +
                $"max_reverse_gravel_kmh,{r.maxReverseGravelKmh:F3}\n" +
                $"brake_45_to_0_gravel_m,{r.brake45To0GravelMeters:F3}\n" +
                $"coast_45_gravel_m,{r.coast45GravelMeters:F3}\n" +
                $"coast_45_grass_m,{r.coast45GrassMeters:F3}\n" +
                $"neutral_turn_gravel_deg_s,{r.neutralTurnGravelDegPerSec:F3}\n" +
                $"high_speed_turn_gravel_deg_s,{r.highSpeedTurnGravelDegPerSec:F3}\n" +
                $"ramp30_climb_speed_kmh,{r.ramp30ClimbSpeedKmh:F3}\n" +
                $"ramp20_park_hold_drift_m,{r.ramp20ParkHoldDriftMeters:F4}\n" +
                $"static_sag_m,{r.staticSagMeters:F4}\n" +
                $"bump_settle_s,{r.bumpSettleSeconds:F3}\n",
                new UTF8Encoding(false));
            Debug.Log($"[IF-006 Handling] accel={r.accel0To45GravelSeconds:F2}s fwd={r.maxForwardGravelKmh:F2} rev={r.maxReverseGravelKmh:F2} brake={r.brake45To0GravelMeters:F2}m coastG={r.coast45GravelMeters:F1}m coastGr={r.coast45GrassMeters:F1}m nTurn={r.neutralTurnGravelDegPerSec:F1}deg/s hsTurn={r.highSpeedTurnGravelDegPerSec:F1}deg/s r30={r.ramp30ClimbSpeedKmh:F2}km/h parkDrift={r.ramp20ParkHoldDriftMeters:F3}m sag={r.staticSagMeters:F4}m settle={r.bumpSettleSeconds:F2}s");
            return r;
        }

        private System.Collections.IEnumerator RunScaledBenchmark(int vehicleCount, int width, int height, float measureSeconds, string outDir)
        {
            var sims = new TrackedVehicleSimulator[vehicleCount];
            var startPos = new Vector3[vehicleCount];
            var fpsList = new List<VehicleFootprint>(vehicleCount);
            UnityTrackedEnvironmentProbe probe = primaryVehicle.Probe;
            TrackedVehicleProfile prof = primaryVehicle.Profile.Clone();

            for (int i = 0; i < vehicleCount; i++)
            {
                sims[i] = new TrackedVehicleSimulator(prof, probe);
                float x = (i - (vehicleCount - 1) * 0.5f) * 6.5f;
                startPos[i] = new Vector3(x, 0f, -150f);
                sims[i].ResetState(startPos[i], 0f, snapToStaticSag: true);
                fpsList.Add(sims[i].GetFootprint((ulong)(i + 1)));
            }

            // Warmup 1 s
            float dt = prof.FixedDeltaTime;
            for (int w = 0; w < 60; w++)
            {
                for (int i = 0; i < vehicleCount; i++)
                {
                    sims[i].Step(new TrackedVehicleCommand((uint)(w + 1), 0.7f, 0.1f * (i % 2 == 0 ? 1f : -1f)), dt, (ulong)(i + 1), fpsList);
                    fpsList[i] = sims[i].GetFootprint((ulong)(i + 1));
                }
            }

            var frameTimes = new float[16384];
            var perVehicleSimMs = new List<double>(vehicleCount * 512);
            int sampleCount = 0;
            int totalFrames = 0;
            bool truncated = false;
            int totalTicks = 0;
            double totalSimMs = 0.0;
            long totalProbes = 0;
            long totalCollQueries = 0;

            float elapsed = 0f;
            float accum = 0f;
            uint seq = 100;
            long simGcAllocTotal = 0;
            var sw = new Stopwatch();
            var tickSw = new Stopwatch();

            // Measurement loop
            while (elapsed < measureSeconds)
            {
                yield return null;
                float fdt = Time.unscaledDeltaTime;
                elapsed += fdt;
                totalFrames++;
                if (sampleCount < frameTimes.Length) frameTimes[sampleCount++] = fdt;
                else truncated = true;

                accum += Mathf.Min(fdt, dt * 4f);
                while (accum >= dt)
                {
                    accum -= dt;
                    totalTicks++;
                    seq++;
                    tickSw.Restart();
                    for (int i = 0; i < vehicleCount; i++)
                    {
                        var cmd = new TrackedVehicleCommand(seq, 0.8f, 0.08f * Mathf.Sin(elapsed + i));
                        long g0 = GC.GetAllocatedBytesForCurrentThread();
                        sw.Restart();
                        sims[i].Step(cmd, dt, (ulong)(i + 1), fpsList);
                        sw.Stop();
                        simGcAllocTotal += GC.GetAllocatedBytesForCurrentThread() - g0;
                        fpsList[i] = sims[i].GetFootprint((ulong)(i + 1));
                        perVehicleSimMs.Add(sw.Elapsed.TotalMilliseconds);
                        totalProbes += sims[i].LastStepGroundProbes;
                        totalCollQueries += sims[i].LastStepCollisionQueries;
                    }
                    tickSw.Stop();
                    totalSimMs += tickSw.Elapsed.TotalMilliseconds;
                }
            }

            long gcAfter = simGcAllocTotal;
            long gcBefore = 0;
            float avgDisp = 0f;
            for (int i = 0; i < vehicleCount; i++)
            {
                Vector3 d = sims[i].Position - startPos[i];
                d.y = 0f;
                avgDisp += d.magnitude;
            }
            avgDisp /= vehicleCount;

            Array.Sort(frameTimes, 0, sampleCount);
            float avgFps = totalFrames / Mathf.Max(0.001f, elapsed);
            float sumMs = 0f;
            for (int i = 0; i < sampleCount; i++) sumMs += frameTimes[i] * 1000f;
            float avgFrameMs = sampleCount > 0 ? sumMs / sampleCount : 0f;
            float p99FrameMs = sampleCount > 0 ? frameTimes[Mathf.Clamp(Mathf.CeilToInt(sampleCount * 0.99f) - 1, 0, sampleCount - 1)] * 1000f : 0f;
            int slowN = Mathf.Max(1, Mathf.CeilToInt(sampleCount * 0.01f));
            float slowSum = 0f;
            for (int i = sampleCount - slowN; i < sampleCount; i++) slowSum += frameTimes[i] * 1000f;
            float low1 = slowSum > 0.0001f ? 1000f / (slowSum / slowN) : 0f;

            perVehicleSimMs.Sort();
            double sumV = 0.0;
            for (int i = 0; i < perVehicleSimMs.Count; i++) sumV += perVehicleSimMs[i];
            double avgVehMs = perVehicleSimMs.Count > 0 ? sumV / perVehicleSimMs.Count : 0.0;
            double p99VehMs = perVehicleSimMs.Count > 0 ? perVehicleSimMs[Mathf.Clamp(Mathf.CeilToInt(perVehicleSimMs.Count * 0.99f) - 1, 0, perVehicleSimMs.Count - 1)] : 0.0;

            var report = new TrackedBenchReport
            {
                timestampUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                deviceModel = SystemInfo.deviceModel,
                graphicsDeviceName = SystemInfo.graphicsDeviceName,
                vehicleCount = vehicleCount,
                windowWidth = width,
                windowHeight = height,
                durationSeconds = elapsed,
                totalFrames = totalFrames,
                sampleCount = sampleCount,
                samplesTruncated = truncated,
                averageFps = avgFps,
                averageFrameTimeMs = avgFrameMs,
                p99FrameTimeMs = p99FrameMs,
                onePercentLowFps = low1,
                totalSimTicks = totalTicks,
                avgTickTotalSimMs = totalTicks > 0 ? (float)(totalSimMs / totalTicks) : 0f,
                avgPerVehicleSimMs = (float)avgVehMs,
                p99PerVehicleSimMs = (float)p99VehMs,
                avgGroundProbesPerTick = totalTicks > 0 ? (int)(totalProbes / totalTicks) : 0,
                avgCollisionQueriesPerTick = totalTicks > 0 ? (int)(totalCollQueries / totalTicks) : 0,
                steadyStateGcAllocBytes = gcAfter - gcBefore,
                totalAllocatedMemoryBytes = Profiler.GetTotalAllocatedMemoryLong(),
                totalReservedMemoryBytes = Profiler.GetTotalReservedMemoryLong(),
                gcTotalMemoryBytes = GC.GetTotalMemory(false),
                averageVehicleDisplacementMeters = avgDisp
            };

            string path = Path.Combine(outDir, $"tracked-bench-{vehicleCount}v.json");
            File.WriteAllText(path, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log($"[IF-006 Bench {vehicleCount}v] fps={report.averageFps:F1} avgMs={report.averageFrameTimeMs:F3} p99Ms={report.p99FrameTimeMs:F3} simTick={report.avgTickTotalSimMs:F4}ms perVeh={report.avgPerVehicleSimMs:F4}ms p99Veh={report.p99PerVehicleSimMs:F4}ms probes={report.avgGroundProbesPerTick} collQ={report.avgCollisionQueriesPerTick} gcAlloc={report.steadyStateGcAllocBytes}B disp={report.averageVehicleDisplacementMeters:F1}m");
        }

        private System.Collections.IEnumerator RunIntegratedRenderedBenchmark(
            int vehicleCount,
            int width,
            int height,
            float warmupSeconds,
            float measureSeconds,
            string outDir)
        {
            ThirdPersonOrbitCamera orbit = FindAnyObjectByType<ThirdPersonOrbitCamera>();
            Camera mainCam = orbit != null ? orbit.GetComponent<Camera>() : Camera.main;
            bool prevOrbitEnabled = orbit != null && orbit.enabled;
            Vector3 prevCamPos = mainCam != null ? mainCam.transform.position : Vector3.zero;
            Quaternion prevCamRot = mainCam != null ? mainCam.transform.rotation : Quaternion.identity;

            if (orbit != null)
            {
                orbit.SetExternalControl(true);
                orbit.enabled = false;
            }

            // Open flat grass zone east of all ramps & obstacles: x in [90, 160], z in [-140, +140].
            const float centerX = 125f;
            const float centerZ = -40f;
            var adapters = new TrackedVehicleAdapter[vehicleCount];
            var clones = new List<GameObject>(Mathf.Max(0, vehicleCount - 1));
            var spawnPositions = new Vector3[vehicleCount];
            var footprints = new List<VehicleFootprint>(vehicleCount);
            var renderersPerVehicle = new Renderer[vehicleCount][];

            for (int i = 0; i < vehicleCount; i++)
            {
                int col = i % 5;
                int row = i / 5;
                int colsInRow = Mathf.Min(5, vehicleCount - row * 5);
                float x = centerX + (col - (colsInRow - 1) * 0.5f) * 9.0f;
                float z = centerZ + (vehicleCount > 5 ? (row == 0 ? -5.0f : 5.0f) : 0f);
                spawnPositions[i] = new Vector3(x, 0f, z);

                TrackedVehicleAdapter adapter;
                if (i == 0)
                {
                    adapter = primaryVehicle;
                }
                else
                {
                    GameObject cloneGo = Instantiate(primaryVehicle.gameObject);
                    cloneGo.name = $"IntegratedBenchTank_{i}";
                    clones.Add(cloneGo);
                    adapter = cloneGo.GetComponent<TrackedVehicleAdapter>();
                    adapter.DetachCameraTarget();
                }

                adapter.SetReadLocalInput(false);
                adapter.ResetAtPose(spawnPositions[i], 0f);
                adapter.EnablePerfTelemetry = true;
                adapters[i] = adapter;
                footprints.Add(adapter.Simulator.GetFootprint((ulong)(i + 1)));
                renderersPerVehicle[i] = adapter.GetComponentsInChildren<Renderer>(false);
            }

            for (int i = 0; i < vehicleCount; i++)
            {
                adapters[i].SetDynamicObstacles(footprints, (ulong)(i + 1), i);
            }

            // Elevated showcase camera keeping all 1..10 vehicles completely inside frustum throughout patrol loop.
            if (mainCam != null)
            {
                mainCam.transform.position = new Vector3(centerX, 24f, centerZ - 46f);
                mainCam.transform.LookAt(new Vector3(centerX, 0.5f, centerZ + 4f));
            }

            ProfilerRecorder drawRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            ProfilerRecorder triRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");

            float[] frameTimes = new float[65536];
            var perVehicleSimSamples = new List<double>(vehicleCount * 2048);
            int sampleCount = 0;
            int totalFrames = 0;
            bool truncated = false;
            int totalTicksAll = 0;
            double sumFrameSimMs = 0.0;
            double sumPresMsPerVeh = 0.0;
            long totalSimGc = 0;
            long totalPresGc = 0;
            long totalProbes = 0;
            long totalCollQueries = 0;
            int minVisible = vehicleCount;
            long sumVisible = 0;
            long sumDraws = 0;
            long validDraws = 0;
            long sumTris = 0;
            long validTris = 0;
            float maxOverlap = 0f;
            float[] dispAccumulator = new float[vehicleCount];
            Vector3[] prevPos = new Vector3[vehicleCount];
            for (int i = 0; i < vehicleCount; i++) prevPos[i] = adapters[i].Simulator.Position;

            // Deterministic patrol driving (single TrackedVehicleAdapter.Update scheduler per vehicle).
            uint seq = 1;
            float runTime = 0f;
            bool measuring = false;
            float measureElapsed = 0f;
            bool capturedShot = false;
            string shotPath = string.Empty;

            while (measureElapsed < measureSeconds)
            {
                seq++;
                float phase = runTime % 8.0f;
                float baseThrottle = phase < 3.0f ? 0.55f : (phase < 4.0f ? 0f : (phase < 7.0f ? -0.55f : 0f));
                bool serviceBrake = (phase >= 3.0f && phase < 3.8f) || (phase >= 7.0f && phase < 7.8f);
                for (int i = 0; i < vehicleCount; i++)
                {
                    float steer = (i % 2 == 0 ? 1f : -1f) * (Mathf.Abs(baseThrottle) > 0.1f ? 0.14f : 0f);
                    adapters[i].SetExternalControl(true, new TrackedVehicleCommand(seq, baseThrottle, steer, serviceBrake));
                }

                yield return null;

                float fdt = Time.unscaledDeltaTime;
                runTime += fdt;
                if (!measuring)
                {
                    if (runTime >= warmupSeconds)
                    {
                        measuring = true;
                        for (int i = 0; i < vehicleCount; i++) prevPos[i] = adapters[i].Simulator.Position;
                    }
                    continue;
                }

                measureElapsed += fdt;
                totalFrames++;
                if (sampleCount < frameTimes.Length) frameTimes[sampleCount++] = fdt;
                else truncated = true;

                // Per-frame sim/presentation telemetry collected from each vehicle's own Update() execution.
                double frameSimMs = 0.0;
                double framePresMs = 0.0;
                int frameTicksMax = 0;
                for (int i = 0; i < vehicleCount; i++)
                {
                    TrackedVehicleAdapter a = adapters[i];
                    frameSimMs += a.LastAdvanceSimMs;
                    framePresMs += a.LastPresentationMs;
                    totalSimGc += a.LastAdvanceSimGcBytes;
                    totalPresGc += a.LastPresentationGcBytes;
                    totalProbes += a.LastAdvanceProbes;
                    totalCollQueries += a.LastAdvanceCollisionQueries;
                    totalTicksAll += a.LastAdvanceTicks;
                    if (a.LastAdvanceTicks > frameTicksMax) frameTicksMax = a.LastAdvanceTicks;
                    if (a.LastAdvanceTicks > 0)
                    {
                        perVehicleSimSamples.Add(a.LastAdvanceSimMs / a.LastAdvanceTicks);
                    }

                    Vector3 currP = a.Simulator.Position;
                    Vector3 delta = currP - prevPos[i];
                    delta.y = 0f;
                    dispAccumulator[i] += delta.magnitude;
                    prevPos[i] = currP;
                    footprints[i] = a.Simulator.GetFootprint((ulong)(i + 1));
                }
                sumFrameSimMs += frameSimMs;
                sumPresMsPerVeh += framePresMs / vehicleCount;

                // Authoritative pairwise overlap check.
                for (int aIdx = 0; aIdx < vehicleCount; aIdx++)
                {
                    for (int bIdx = aIdx + 1; bIdx < vehicleCount; bIdx++)
                    {
                        if (VehicleFootprintCollision.TryComputeOverlap(footprints[aIdx], footprints[bIdx], 0f, out float depth, out _))
                        {
                            if (depth > maxOverlap) maxOverlap = depth;
                        }
                    }
                }

                // Frustum visibility check for every rendered vehicle.
                int visCount = 0;
                if (mainCam != null)
                {
                    GeometryUtility.CalculateFrustumPlanes(mainCam, _frustumPlanes);
                    for (int i = 0; i < vehicleCount; i++)
                    {
                        Renderer[] rs = renderersPerVehicle[i];
                        bool anyVis = false;
                        for (int r = 0; r < rs.Length; r++)
                        {
                            if (rs[r] != null && GeometryUtility.TestPlanesAABB(_frustumPlanes, rs[r].bounds))
                            {
                                anyVis = true;
                                break;
                            }
                        }
                        if (anyVis) visCount++;
                    }
                }
                if (visCount < minVisible) minVisible = visCount;
                sumVisible += visCount;

                if (drawRec.Valid && drawRec.LastValue > 0) { sumDraws += drawRec.LastValue; validDraws++; }
                if (triRec.Valid && triRec.LastValue > 0) { sumTris += triRec.LastValue; validTris++; }

                // Capture one representative mid-run screenshot for the 10-vehicle configuration.
                if (vehicleCount == 10 && !capturedShot && measureElapsed >= 2.0f)
                {
                    capturedShot = true;
                    shotPath = Path.Combine(outDir, "tracked-integrated-10v.png");
                    yield return CaptureShot(shotPath);
                }
            }

            bool drawsAvail = drawRec.Valid && validDraws > 0;
            bool trisAvail = triRec.Valid && validTris > 0;
            drawRec.Dispose();
            triRec.Dispose();

            Array.Sort(frameTimes, 0, sampleCount);
            float avgFps = totalFrames / Mathf.Max(0.001f, measureElapsed);
            float sumMs = 0f;
            for (int i = 0; i < sampleCount; i++) sumMs += frameTimes[i] * 1000f;
            float avgFrameMs = sampleCount > 0 ? sumMs / sampleCount : 0f;
            float p99FrameMs = sampleCount > 0 ? frameTimes[Mathf.Clamp(Mathf.CeilToInt(sampleCount * 0.99f) - 1, 0, sampleCount - 1)] * 1000f : 0f;
            int slowN = Mathf.Max(1, Mathf.CeilToInt(sampleCount * 0.01f));
            float slowSum = 0f;
            for (int i = sampleCount - slowN; i < sampleCount; i++) slowSum += frameTimes[i] * 1000f;
            float low1 = slowSum > 0.0001f ? 1000f / (slowSum / slowN) : 0f;

            perVehicleSimSamples.Sort();
            double sumV = 0.0;
            for (int i = 0; i < perVehicleSimSamples.Count; i++) sumV += perVehicleSimSamples[i];
            double avgVehMs = perVehicleSimSamples.Count > 0 ? sumV / perVehicleSimSamples.Count : 0.0;
            double p99VehMs = perVehicleSimSamples.Count > 0 ? perVehicleSimSamples[Mathf.Clamp(Mathf.CeilToInt(perVehicleSimSamples.Count * 0.99f) - 1, 0, perVehicleSimSamples.Count - 1)] : 0.0;

            float avgDisp = 0f;
            for (int i = 0; i < vehicleCount; i++) avgDisp += dispAccumulator[i];
            avgDisp /= vehicleCount;

            float avgTicksPerFrame = totalFrames > 0 ? (float)totalTicksAll / totalFrames : 0f;
            float avgTicksGlobal = avgTicksPerFrame / vehicleCount;

            var report = new IntegratedBenchReport
            {
                timestampUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                deviceModel = SystemInfo.deviceModel,
                graphicsDeviceName = SystemInfo.graphicsDeviceName,
                renderedVehicleCount = vehicleCount,
                minVisibleVehicles = minVisible,
                avgVisibleVehicles = totalFrames > 0 ? (float)sumVisible / totalFrames : 0f,
                windowWidth = width,
                windowHeight = height,
                renderWidth = mainCam != null ? mainCam.pixelWidth : Screen.width,
                renderHeight = mainCam != null ? mainCam.pixelHeight : Screen.height,
                warmupSeconds = warmupSeconds,
                durationSeconds = measureElapsed,
                totalFrames = totalFrames,
                sampleCount = sampleCount,
                samplesTruncated = truncated,
                averageFps = avgFps,
                averageFrameTimeMs = avgFrameMs,
                p99FrameTimeMs = p99FrameMs,
                onePercentLowFps = low1,
                totalSimTicksAllVehicles = totalTicksAll,
                avgTickTotalSimMs = avgTicksGlobal > 0.0001f ? (float)((sumFrameSimMs / totalFrames) / avgTicksGlobal) : 0f,
                avgPerVehicleSimMs = (float)avgVehMs,
                p99PerVehicleSimMs = (float)p99VehMs,
                avgPresentationMsPerVehiclePerFrame = totalFrames > 0 ? (float)(sumPresMsPerVeh / totalFrames) : 0f,
                avgGroundProbesPerTick = totalTicksAll > 0 ? (int)((totalProbes * vehicleCount) / totalTicksAll) : 0,
                avgCollisionQueriesPerTick = totalTicksAll > 0 ? (int)((totalCollQueries * vehicleCount) / totalTicksAll) : 0,
                totalSimGcAllocBytes = totalSimGc,
                totalPresentationGcAllocBytes = totalPresGc,
                drawCallsAvailable = drawsAvail,
                trianglesAvailable = trisAvail,
                avgDrawCalls = drawsAvail ? (float)sumDraws / validDraws : -1f,
                avgTriangles = trisAvail ? (float)sumTris / validTris : -1f,
                totalAllocatedMemoryBytes = Profiler.GetTotalAllocatedMemoryLong(),
                totalReservedMemoryBytes = Profiler.GetTotalReservedMemoryLong(),
                gcTotalMemoryBytes = GC.GetTotalMemory(false),
                averageVehicleDisplacementMeters = avgDisp,
                maxAuthoritativeOverlapMeters = maxOverlap,
                screenshotPath = shotPath
            };

            string path = Path.Combine(outDir, $"tracked-integrated-{vehicleCount}v.json");
            File.WriteAllText(path, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log($"[IF-006 Integrated {vehicleCount}v] vis={report.minVisibleVehicles}/{report.avgVisibleVehicles:F2}/{vehicleCount} fps={report.averageFps:F1} p99Ms={report.p99FrameTimeMs:F2} low1={report.onePercentLowFps:F1} draws={report.avgDrawCalls:F0} tris={report.avgTriangles:F0} simTick={report.avgTickTotalSimMs:F4}ms perVeh={report.avgPerVehicleSimMs:F4}ms presPerVeh={report.avgPresentationMsPerVehiclePerFrame:F4}ms simGC={report.totalSimGcAllocBytes}B presGC={report.totalPresentationGcAllocBytes}B disp={report.averageVehicleDisplacementMeters:F1}m ov={report.maxAuthoritativeOverlapMeters:F4}m");

            // Restore scene state cleanly.
            primaryVehicle.EnablePerfTelemetry = false;
            primaryVehicle.SetExternalControl(false, TrackedVehicleCommand.Neutral(0));
            primaryVehicle.SetDynamicObstacles(null, 1, -1);
            primaryVehicle.SetReadLocalInput(true);
            primaryVehicle.ResetToSpawn();
            for (int i = 0; i < clones.Count; i++)
            {
                if (clones[i] != null) Destroy(clones[i]);
            }

            if (mainCam != null)
            {
                mainCam.transform.SetPositionAndRotation(prevCamPos, prevCamRot);
            }
            if (orbit != null)
            {
                orbit.enabled = prevOrbitEnabled;
                orbit.SetExternalControl(false);
                orbit.ResetView();
            }
        }
    }
}
