#if !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using IronFrontier.Simulation;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Opt-in standalone CLI benchmark for IF-010 / v0.18 10-vehicle combat interaction overhead.
    /// Measures combat simulation CPU, visual pool presentation CPU, active/pooled counts,
    /// managed GC allocations (sim/pool/total), RSS, and frame-time percentiles at 1080p.
    /// Activated strictly by --combat-bench; zero overhead during normal gameplay.
    /// </summary>
    public sealed class CombatStandaloneBenchmark : MonoBehaviour
    {
        [Serializable]
        private sealed class Report
        {
            public string timestampUtc;
            public string unityVersion;
            public string appVersion;
            public string deviceModel;
            public int resolutionW;
            public int resolutionH;
            public int vehicleCount;
            public int poolCapacity;
            public float durationSeconds;
            public int frameCount;
            public float averageFps;
            public float avgFrameTimeMs;
            public float p99FrameTimeMs;
            public float onePercentLowFps;
            public float maxFrameTimeMs;
            public float avgCombatSimCpuMsPerFrame;
            public float avgCombatPresCpuMsPerFrame;
            public float avgCombatSimGcBytesPerFrame;
            public float avgCombatPresGcBytesPerFrame;
            public float avgTotalGcBytesPerFrame;
            public int totalShotsFired;
            public int totalHitsRecorded;
            public int poolExhaustedCount;
            public int peakActiveProjectiles;
            public int peakVisualTracers;
            public int activeAudioListeners;
            public long processRssBytes;
        }

        private string _outPath;
        private int _w = 1920;
        private int _h = 1080;
        private float _seconds = 10f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void TryBoot()
        {
            string[] args = Environment.GetCommandLineArgs();
            string outPath = GetArg(args, "--combat-bench");
            if (string.IsNullOrEmpty(outPath)) return;

            Application.runInBackground = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            var bst = FindAnyObjectByType<IronFrontier.Core.BootstrapSceneTransition>();
            if (bst != null) bst.enabled = false;

            var go = new GameObject("CombatStandaloneBenchmark");
            DontDestroyOnLoad(go);
            var runner = go.AddComponent<CombatStandaloneBenchmark>();
            runner._outPath = outPath;
            if (int.TryParse(GetArg(args, "--bench-w"), out int bw) && bw > 0) runner._w = bw;
            if (int.TryParse(GetArg(args, "--bench-h"), out int bh) && bh > 0) runner._h = bh;
            if (float.TryParse(GetArg(args, "--bench-sec"), out float bs) && bs > 1f) runner._seconds = bs;
        }

        private IEnumerator Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Screen.SetResolution(_w, _h, FullScreenMode.Windowed);

            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;
            yield return null;

            // Spawn 9 additional Abrams visual clones alongside the scene's player Abrams (total = 10 rendered vehicles).
            var playerAdapter = FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var combatCtrl = FindAnyObjectByType<CombatTrainingController>();
            var playerRig = playerAdapter != null ? playerAdapter.VisualRig : null;
            var clones = new List<GameObject>(9);
            if (playerRig != null)
            {
                for (int i = 0; i < 9; i++)
                {
                    int row = i / 3;
                    int col = (i % 3) - 1;
                    Vector3 pos = new Vector3(col * 9f + (row == 0 ? 12f : 0f), 0f, -180f - (row + 1) * 14f);
                    if (Terrain.activeTerrain != null) pos.y = Terrain.activeTerrain.SampleHeight(pos) + Terrain.activeTerrain.transform.position.y;
                    var clone = Instantiate(playerRig.gameObject, pos, Quaternion.identity);
                    clone.name = $"BenchAbrams_{i}";
                    var ar = clone.GetComponent<TrackedVehicleAudioRig>();
                    if (ar != null) ar.enabled = false;
                    clones.Add(clone);
                }
            }

            // Use a rapid-fire benchmark profile (0.12s cooldown) inside the 64-slot shared pool to stress firing/pooling.
            var weapons = new WeaponFiringSimulator[10];
            var benchProfile = new WeaponProfile
            {
                profileId = "Bench_Stress",
                cooldownSeconds = 0.25f,
                projectileSpeedMps = 110f,
                gravityScale = 0.35f,
                maxRangeM = 280f,
                maxLifetimeSeconds = 2.4f,
                poolCapacity = WeaponProfile.DefaultPoolCapacity,
                checkTrunnionToMuzzleClearance = false
            };
            for (int i = 0; i < 10; i++) weapons[i] = new WeaponFiringSimulator(benchProfile);
            var projSim = new ProjectileSimulator(WeaponProfile.DefaultPoolCapacity, benchProfile.gravityScale);
            var pool = combatCtrl != null ? combatCtrl.VisualPool : null;
            var probe = new UnityCombatWorldProbe((1 << 8) | (1 << 9), null);
            var eventsBuf = new List<CombatHitEvent>(32);

            // Disable normal CombatTrainingController Update so benchmark owns the 64-slot pool cleanly.
            if (combatCtrl != null) combatCtrl.enabled = false;
            if (playerAdapter != null) playerAdapter.SetExternalControl(true, TrackedAimDriveCommand.NeutralKeepAim(1));

            // Warmup 1.5s
            float warmup = 0f;
            while (warmup < 1.5f)
            {
                warmup += Time.unscaledDeltaTime;
                StepBench(weapons, projSim, pool, probe, eventsBuf, Time.unscaledDeltaTime, 0, out _, out _, out _, out _);
                yield return null;
            }

            var gcRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            var frameMs = new List<float>(8192);
            double simMsSum = 0, presMsSum = 0;
            long simGcSum = 0, presGcSum = 0, totalGcSum = 0;
            int totalGcFrames = 0, peakActive = 0, peakVisual = 0, totalShots = 0, totalHits = 0;
            float elapsed = 0f;
            uint tick = 1;

            while (elapsed < _seconds)
            {
                float dt = Time.unscaledDeltaTime;
                elapsed += dt;
                frameMs.Add(dt * 1000f);
                tick++;

                StepBench(weapons, projSim, pool, probe, eventsBuf, Mathf.Min(dt, 0.05f), tick, out double sm, out double pm, out long sg, out long pg);
                simMsSum += sm;
                presMsSum += pm;
                simGcSum += sg;
                presGcSum += pg;
                if (gcRec.Valid) { totalGcSum += gcRec.LastValue; totalGcFrames++; }
                if (projSim.ActiveCount > peakActive) peakActive = projSim.ActiveCount;
                if (pool != null && pool.ActiveVisualCount > peakVisual) peakVisual = pool.ActiveVisualCount;
                yield return null;
            }
            gcRec.Dispose();

            for (int i = 0; i < weapons.Length; i++) totalShots += weapons[i].ShotsFired;
            totalHits = projSim.TotalHitCount;

            frameMs.Sort();
            int n = frameMs.Count;
            float p99 = n > 0 ? frameMs[Mathf.Clamp((int)(n * 0.99f), 0, n - 1)] : 0f;
            float maxMs = n > 0 ? frameMs[n - 1] : 0f;
            float avgMs = elapsed * 1000f / Mathf.Max(1, n);
            int lowCount = Mathf.Max(1, n / 100);
            float lowSum = 0f;
            for (int i = n - lowCount; i < n; i++) lowSum += frameMs[i];
            float onePctLowFps = lowSum > 0f ? 1000f / (lowSum / lowCount) : 0f;

            var rep = new Report
            {
                timestampUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                appVersion = Application.version,
                deviceModel = SystemInfo.deviceModel,
                resolutionW = _w,
                resolutionH = _h,
                vehicleCount = 1 + clones.Count,
                poolCapacity = projSim.Capacity,
                durationSeconds = elapsed,
                frameCount = n,
                averageFps = n / Mathf.Max(0.0001f, elapsed),
                avgFrameTimeMs = avgMs,
                p99FrameTimeMs = p99,
                onePercentLowFps = onePctLowFps,
                maxFrameTimeMs = maxMs,
                avgCombatSimCpuMsPerFrame = (float)(simMsSum / Mathf.Max(1, n)),
                avgCombatPresCpuMsPerFrame = (float)(presMsSum / Mathf.Max(1, n)),
                avgCombatSimGcBytesPerFrame = (float)(simGcSum / (double)Mathf.Max(1, n)),
                avgCombatPresGcBytesPerFrame = (float)(presGcSum / (double)Mathf.Max(1, n)),
                avgTotalGcBytesPerFrame = totalGcFrames > 0 ? (float)(totalGcSum / (double)totalGcFrames) : 0f,
                totalShotsFired = totalShots,
                totalHitsRecorded = totalHits,
                poolExhaustedCount = projSim.PoolExhaustedCount,
                peakActiveProjectiles = peakActive,
                peakVisualTracers = peakVisual,
                activeAudioListeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude).Length,
                processRssBytes = Process.GetCurrentProcess().WorkingSet64
            };

            string dir = Path.GetDirectoryName(_outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(_outPath, JsonUtility.ToJson(rep, true));
            Debug.Log($"[CombatBench] DONE fps={rep.averageFps:F1} p99={rep.p99FrameTimeMs:F2}ms low1={rep.onePercentLowFps:F1} simMs={rep.avgCombatSimCpuMsPerFrame:F4} presMs={rep.avgCombatPresCpuMsPerFrame:F4} simGC={rep.avgCombatSimGcBytesPerFrame:F1}B presGC={rep.avgCombatPresGcBytesPerFrame:F1}B shots={totalShots} hits={totalHits} peakActive={peakActive}/{projSim.Capacity} poolExh={projSim.PoolExhaustedCount} listeners={rep.activeAudioListeners}");
            Application.Quit(0);
        }

        private static readonly Stopwatch _sw = new Stopwatch();

        private static void StepBench(
            WeaponFiringSimulator[] weapons,
            ProjectileSimulator projSim,
            ProjectileVisualPool pool,
            UnityCombatWorldProbe probe,
            List<CombatHitEvent> eventsBuf,
            float dt,
            uint tick,
            out double simMs,
            out double presMs,
            out long simGc,
            out long presGc)
        {
            long g0 = GC.GetAllocatedBytesForCurrentThread();
            _sw.Restart();
            for (int i = 0; i < weapons.Length; i++)
            {
                weapons[i].StepCooldown(dt);
                Vector3 origin = new Vector3(-20f + i * 4.5f, 2.5f, -180f);
                var cmd = new CombatCommand(tick, false, true, true, false);
                weapons[i].TryFire(in cmd, (ulong)(i + 1), tick, origin, origin + Vector3.forward * 2.5f, new Vector3(0f, 0.05f, 1f), probe, projSim, out _, out _, out _);
            }
            eventsBuf.Clear();
            projSim.Step(dt, probe, eventsBuf);
            _sw.Stop();
            simMs = _sw.Elapsed.TotalMilliseconds;
            simGc = GC.GetAllocatedBytesForCurrentThread() - g0;

            long g1 = GC.GetAllocatedBytesForCurrentThread();
            _sw.Restart();
            if (pool != null) pool.SyncFromSimulator(projSim, dt);
            _sw.Stop();
            presMs = _sw.Elapsed.TotalMilliseconds;
            presGc = GC.GetAllocatedBytesForCurrentThread() - g1;
        }

        private static string GetArg(string[] args, string key)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == key) return args[i + 1];
            }
            return null;
        }
    }
}
#endif
