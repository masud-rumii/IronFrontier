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
    /// Opt-in standalone CLI benchmark and gameplay screenshot harness for IF-008 Abrams validation.
    /// Activated strictly by --abrams-bench or --abrams-shots; zero overhead during normal play.
    /// </summary>
    public sealed class AbramsStandaloneBenchmark : MonoBehaviour
    {
        [Serializable]
        private sealed class BenchRow
        {
            public string strategy;
            public int resolutionW;
            public int resolutionH;
            public int vehicleCount;
            public float durationSeconds;
            public int frameCount;
            public float averageFps;
            public float avgFrameTimeMs;
            public float p99FrameTimeMs;
            public float onePercentLowFps;
            public float maxFrameTimeMs;
            public float avgDrawCalls;
            public float avgBatches;
            public float avgSetPassCalls;
            public float avgTriangles;
            public float avgVertices;
            public float avgGcAllocBytesPerFrame;
            public float avgSimGcBytesPerFrame;
            public float avgVisualGcBytesPerFrame;
            public float avgAudioGcBytesPerFrame;
            public float avgVfxGcBytesPerFrame;
            public float avgSimCpuMsPerFrame;
            public float avgPresCpuMsPerFrame;
            public float avgAudioCpuMsPerFrame;
            public float avgVfxCpuMsPerFrame;
            public float avgActiveVoices;
            public int maxActiveVoices;
            public float avgActiveParticles;
            public int maxActiveParticles;
            public int activeAudioListeners;
            public long uniqueAudioClipRuntimeBytes;
            public long audioClipDecodedPcmBytes;
            public long audioClipCompressedBytes;
            public int estimatedLod0Count;
            public int estimatedLod1Count;
            public int estimatedLod2Count;
            public int runtimeMaterialInstances;
            public long vehicleTextureMemoryBytes;
            public long totalAllocatedMemoryBytes;
            public long totalReservedMemoryBytes;
            public long processRssBytes;
            public float totalVehicleDisplacementM;
        }

        [Serializable]
        private sealed class BenchReport
        {
            public string timestampUtc;
            public string unityVersion;
            public string operatingSystem;
            public string deviceModel;
            public string graphicsDeviceName;
            public float lodBias;
            public int vSyncCount;
            public int targetFrameRate;
            public bool drawRecValid;
            public bool batchRecValid;
            public bool spRecValid;
            public bool triRecValid;
            public bool gcRecValid;
            public BenchRow[] rows;
        }

        private string _benchOut;
        private string _shotsDir;
        private int _benchW = 1920;
        private int _benchH = 1080;
        private float _benchSeconds = 12f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void TryBoot()
        {
            string[] args = Environment.GetCommandLineArgs();
            string benchOut = GetArg(args, "--abrams-bench");
            string shotsDir = GetArg(args, "--abrams-shots");
            if (string.IsNullOrEmpty(benchOut) && string.IsNullOrEmpty(shotsDir)) return;

            Application.runInBackground = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            var bst = FindAnyObjectByType<IronFrontier.Core.BootstrapSceneTransition>();
            if (bst != null) bst.enabled = false;

            Debug.Log($"[AbramsBench] TryBoot args='{string.Join(" ", args)}' bench='{benchOut}' shots='{shotsDir}'");

            var go = new GameObject("AbramsStandaloneBenchmark");
            DontDestroyOnLoad(go);
            var runner = go.AddComponent<AbramsStandaloneBenchmark>();
            runner._benchOut = benchOut;
            runner._shotsDir = shotsDir;
            if (int.TryParse(GetArg(args, "--bench-w"), out int bw) && bw > 0) runner._benchW = bw;
            if (int.TryParse(GetArg(args, "--bench-h"), out int bh) && bh > 0) runner._benchH = bh;
            if (float.TryParse(GetArg(args, "--bench-sec"), out float bs) && bs > 1f) runner._benchSeconds = bs;
        }

        private static string GetArg(string[] args, string key)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return null;
        }

        private IEnumerator Start()
        {
            Application.runInBackground = true;
            Debug.Log($"[AbramsBench] Start activeScene='{SceneManager.GetActiveScene().name}'");
            if (SceneManager.GetActiveScene().name != "TrackedAimTest")
            {
                SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
                yield return null;
                yield return null;
            }
            yield return null;
            yield return null;
            Debug.Log($"[AbramsBench] Ready in scene='{SceneManager.GetActiveScene().name}'");

            var baseAdapter = FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var aimCam = FindAnyObjectByType<TrackedAimCameraController>();
            if (baseAdapter == null || baseAdapter.VisualRig == null)
            {
                Debug.LogError("[AbramsStandaloneBenchmark] TrackedAimTest missing Abrams visual rig!");
                Application.Quit(2);
                yield break;
            }

            // Disable base HUD cursor lock / input interference
            if (aimCam != null) aimCam.SetExternalControl(true);
            baseAdapter.SetExternalControl(true, new TrackedAimDriveCommand(1, 0f, 0f, false, true, 0f, 0f));
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (!string.IsNullOrEmpty(_shotsDir))
            {
                yield return CaptureScreenshots(baseAdapter, aimCam, _shotsDir);
            }

            if (!string.IsNullOrEmpty(_benchOut))
            {
                yield return RunBenchmarks(baseAdapter, aimCam, _benchOut);
            }

            Debug.Log("[AbramsStandaloneBenchmark] COMPLETE.");
            Application.Quit(0);
        }

        private sealed class SimUnit
        {
            public GameObject Root;
            public TrackedVehicleVisualRig Rig;
            public TrackedVehicleAudioRig AudioRig;
            public TrackedVehicleVfxRig VfxRig;
            public TrackedArticulatedVehicleSimulator Sim;
            public Vector3 SpawnPos;
            public float SpawnYaw;
            public int Index;
        }

        private SimUnit SpawnAbramsClone(TrackedArticulatedVehicleAdapter template, Terrain terrain, Vector3 pos, float yaw, int idx, PeerTintStrategy strat)
        {
            var root = new GameObject($"BenchAbrams_{idx}");
            var visGo = Instantiate(template.VisualRig.gameObject, root.transform);
            visGo.name = "AbramsVisual";
            visGo.transform.localPosition = Vector3.zero;
            visGo.transform.localRotation = Quaternion.identity;
            visGo.transform.localScale = Vector3.one;
            visGo.SetActive(true);

            var rig = visGo.GetComponent<TrackedVehicleVisualRig>();
            rig.Initialize();
            rig.SetStrategyOverride(strat);
            Color accent = idx % 3 == 0
                ? rig.VisualProfile.defaultAccentColor
                : (idx % 3 == 1 ? rig.VisualProfile.remoteAccentColor : rig.VisualProfile.secondaryRemoteAccentColor);
            rig.SetPeerAccentColor(accent);

            var audioRig = visGo.GetComponent<TrackedVehicleAudioRig>();
            var vfxRig = visGo.GetComponent<TrackedVehicleVfxRig>();
            var coord = VehicleAudioBudgetCoordinator.FindOrCreateInScene();
            if (audioRig != null)
            {
                audioRig.Configure(audioRig.AudioProfile, coord, visGo.transform.Find("AudioRoot"));
                audioRig.Initialize(isLocalVehicle: idx == 0);
            }
            if (vfxRig != null)
            {
                vfxRig.Initialize();
            }

            var probe = new UnityTrackedEnvironmentProbe((1 << 8) | (1 << 9), 1 << 9, null, terrain);
            var sim = new TrackedArticulatedVehicleSimulator(TrackedVehicleProfile.CreateAbramsProfile(), TurretAimProfile.CreateAbramsProfile(), probe);
            sim.ResetState(pos, yaw, snapToStaticSag: true);
            var s0 = sim.CurrentState;
            root.transform.SetPositionAndRotation(s0.Position, Quaternion.Euler(0f, s0.YawDegrees, 0f));
            rig.ApplyState(in s0, 0f, immediate: true);
            if (audioRig != null) audioRig.ApplyState(in s0, 0f, isLocal: idx == 0, suppressEvents: true);
            if (vfxRig != null) vfxRig.ApplyState(in s0, 0f, suppressEvents: true);

            return new SimUnit { Root = root, Rig = rig, AudioRig = audioRig, VfxRig = vfxRig, Sim = sim, SpawnPos = pos, SpawnYaw = yaw, Index = idx };
        }

        private IEnumerator CaptureScreenshots(TrackedArticulatedVehicleAdapter adapter, TrackedAimCameraController aimCam, string dir)
        {
            Directory.CreateDirectory(dir);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            for (int i = 0; i < 6; i++) yield return null;

            Camera cam = aimCam.CameraComponent != null ? aimCam.CameraComponent : aimCam.GetComponent<Camera>();
            // Temporarily hide base adapter so our clean clone controls exact poses without camera fighting
            adapter.gameObject.SetActive(false);
            Debug.Log($"[AbramsBench] CaptureScreenshots -> {dir}");

            var terrain = Terrain.activeTerrain;
            var u0 = SpawnAbramsClone(adapter, terrain, new Vector3(0f, 0f, -180f), 0f, 0, PeerTintStrategy.ClonedMaterial);
            var u1 = SpawnAbramsClone(adapter, terrain, new Vector3(-6.4f, 0f, -171.5f), 15f, 1, PeerTintStrategy.ClonedMaterial);
            var u2 = SpawnAbramsClone(adapter, terrain, new Vector3(6.4f, 0f, -171.5f), -15f, 2, PeerTintStrategy.ClonedMaterial);
            u1.Root.SetActive(false);
            u2.Root.SetActive(false);

            aimCam.enabled = false;
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            cam.targetTexture = rt;

            IEnumerator Shot(string file, Vector3 pos, Vector3 lookAt, float fov = 52f)
            {
                cam.fieldOfView = fov;
                cam.transform.position = pos;
                cam.transform.LookAt(lookAt, Vector3.up);
                yield return null;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, file), tex.EncodeToPNG());
                RenderTexture.active = null;
                Debug.Log($"[AbramsBench] Saved shot {file}");
            }

            Vector3 p0 = u0.Root.transform.position;
            yield return Shot("if008_01_third_person.png", p0 + new Vector3(0f, 4.1f, -12.5f), p0 + new Vector3(0f, 1.9f, 4.0f), 58f);
            yield return Shot("if008_02_front_3q.png", p0 + new Vector3(-7.5f, 3.3f, 9.2f), p0 + new Vector3(0f, 1.3f, 0.5f), 45f);
            yield return Shot("if008_03_rear.png", p0 + new Vector3(6.8f, 3.0f, -9.0f), p0 + new Vector3(0f, 1.4f, -0.5f), 45f);
            yield return Shot("if008_04_side.png", p0 + new Vector3(-13.2f, 1.9f, 0.8f), p0 + new Vector3(0f, 1.4f, 0.8f), 40f);

            // Step forward movement + turret +50 deg + barrel +18 deg + animated wheels/tracks
            for (int tick = 1; tick <= 180; tick++)
            {
                var cmd = new TrackedAimDriveCommand((uint)tick, 0.9f, 0f, false, true, 50f, 18f);
                var s = u0.Sim.Step(in cmd, 1f / 60f, 1, null);
                u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f));
                u0.Rig.ApplyState(in s, 1f / 60f, false);
            }
            p0 = u0.Root.transform.position;
            yield return Shot("if008_05_moving_turret_elev.png", p0 + new Vector3(-8.5f, 3.8f, 9.5f), p0 + new Vector3(0.5f, 1.5f, 0.5f), 48f);

            // Close-up of road wheels & animated rubber-pad track
            yield return Shot("if008_06_closeup_wheels_track.png", p0 + new Vector3(-5.0f, 0.85f, 1.5f), p0 + new Vector3(-1.55f, 0.45f, 0.4f), 46f);

            // Neutral turn + turret swept toward rear (commanding -8 deg -> clamped smoothly to +1.0 deg!)
            for (int tick = 181; tick <= 600; tick++)
            {
                var cmd = new TrackedAimDriveCommand((uint)tick, 0f, 0.75f, false, true, u0.Sim.Vehicle.YawDegrees + 180f, -8f);
                var s = u0.Sim.Step(in cmd, 1f / 60f, 1, null);
                u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f));
                u0.Rig.ApplyState(in s, 1f / 60f, false);
            }
            p0 = u0.Root.transform.position;
            var rearState = u0.Sim.CurrentState;
            Debug.Log($"[AbramsBench] Rear-deck pose: turretLocalYaw={rearState.Turret.TurretYawLocalDeg:F2}deg barrelPitch={rearState.Turret.BarrelPitchLocalDeg:F2}deg selfClearanceLimit={rearState.Turret.AtSelfClearanceLimit} elevLimit={rearState.Turret.AtElevationLimit}");
            Quaternion yRot = Quaternion.Euler(0f, u0.Sim.Vehicle.YawDegrees, 0f);
            yield return Shot("if008_07_rear_deck_pos1_clearance.png", p0 + yRot * new Vector3(-6.2f, 2.35f, -3.5f), p0 + yRot * new Vector3(0f, 1.6f, -2.0f), 42f);

            // Gunner view from turret mount
            Transform tp = u0.Rig.TurretPivot;
            yield return Shot("if008_08_gunner_view.png", tp.TransformPoint(new Vector3(0f, 1.18f, 1.65f)), tp.TransformPoint(new Vector3(0f, 1.25f, 25f)), 40f);

            // Three simultaneous Abrams with olive / slate-blue / muted-amber peer stripes
            u0.Sim.ResetState(new Vector3(0f, 0f, -180f), 0f);
            var resetS0 = u0.Sim.CurrentState;
            u0.Root.transform.SetPositionAndRotation(resetS0.Position, Quaternion.Euler(0f, resetS0.YawDegrees, 0f));
            u0.Rig.ApplyState(in resetS0, 0f, immediate: true);
            u1.Root.SetActive(true);
            u2.Root.SetActive(true);
            yield return Shot("if008_09_three_vehicles_peers.png", new Vector3(0f, 6.2f, -193.5f), new Vector3(0f, 1.5f, -175f), 55f);

            // Far distance LOD view showing all 3 vehicles across transition threshold
            yield return Shot("if008_10_lod_distance.png", new Vector3(0f, 14f, -238f), new Vector3(0f, 1.5f, -175f), 52f);

            // Ground-contact diagnostic shots & exact world-space measurements across terrain conditions
            u1.Root.SetActive(false);
            u2.Root.SetActive(false);
            var gLog = new System.Text.StringBuilder();
            void LogGround(string tag, SimUnit u)
            {
                Vector3 up = u.Root.transform.position;
                float gy = terrain != null ? terrain.SampleHeight(up) + terrain.transform.position.y : 0f;
                float minL = float.MaxValue, minR = float.MaxValue;
                foreach (var r in u.Rig.LeftTrackRenderers)
                {
                    if (r == null) continue;
                    float y = ComputeWorldMinY(r);
                    if (y < minL) minL = y;
                }
                foreach (var r in u.Rig.RightTrackRenderers)
                {
                    if (r == null) continue;
                    float y = ComputeWorldMinY(r);
                    if (y < minR) minR = y;
                }
                string line = $"[{tag}] rootY={up.y:F4} groundY={gy:F4} minL={minL:F4} minR={minR:F4} gapL={minL - gy:F4} gapR={minR - gy:F4} pitch={u.Sim.CurrentState.PitchDegrees:F2} roll={u.Sim.CurrentState.RollDegrees:F2} surf={u.Sim.CurrentState.Vehicle.DominantSurface} grounded={u.Sim.CurrentState.Vehicle.GroundedWheelCount}/12 modelOffY={(u.Rig.ModelOffset != null ? u.Rig.ModelOffset.localPosition.y : 999f):F4}";
                gLog.AppendLine(line);
                Debug.Log("[GroundVerify] " + line);
            }

            // 1. Stationary flat concrete (with red ground reference ruler at terrain Y)
            u0.Sim.ResetState(new Vector3(0f, 0f, -180f), 0f, snapToStaticSag: true);
            var gs0 = u0.Sim.CurrentState;
            u0.Root.transform.SetPositionAndRotation(gs0.Position, Quaternion.Euler(0f, gs0.YawDegrees, 0f));
            u0.Rig.ApplyState(in gs0, 0f, immediate: true);
            LogGround("stationary_concrete", u0);

            var markerRoot = new GameObject("_GroundDiagMarkers");
            Shader diagShader = Shader.Find("Universal Render Pipeline/Lit");
            if (diagShader == null && u0.Rig.PeerAccentRenderers != null && u0.Rig.PeerAccentRenderers.Length > 0 && u0.Rig.PeerAccentRenderers[0].sharedMaterial != null)
                diagShader = u0.Rig.PeerAccentRenderers[0].sharedMaterial.shader;
            var redMat = new Material(diagShader);
            redMat.SetColor("_BaseColor", new Color(1f, 0.12f, 0.12f));
            float gy0 = terrain != null ? terrain.SampleHeight(u0.Root.transform.position) + terrain.transform.position.y : 0f;
            var barG = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(barG.GetComponent<Collider>());
            barG.transform.SetParent(markerRoot.transform);
            barG.transform.position = new Vector3(u0.Root.transform.position.x - 1.98f, gy0 + 0.01f, u0.Root.transform.position.z);
            barG.transform.localScale = new Vector3(0.06f, 0.02f, 10.5f);
            barG.GetComponent<Renderer>().sharedMaterial = redMat;
            for (int z = -4; z <= 4; z++)
            {
                var tick = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(tick.GetComponent<Collider>());
                tick.transform.SetParent(markerRoot.transform);
                tick.transform.position = new Vector3(u0.Root.transform.position.x - 2.15f, gy0 + 0.02f, u0.Root.transform.position.z + z);
                tick.transform.localScale = new Vector3(0.30f, 0.04f, 0.04f);
                tick.GetComponent<Renderer>().sharedMaterial = redMat;
            }
            p0 = u0.Root.transform.position;
            yield return Shot("after_side_ground.png", new Vector3(p0.x - 11.5f, gy0 + 0.55f, p0.z + 0.2f), new Vector3(p0.x, gy0 + 0.85f, p0.z + 0.2f), 30f);
            yield return Shot("after_closeup_ground.png", new Vector3(p0.x - 5.2f, gy0 + 0.30f, p0.z + 0.8f), new Vector3(p0.x - 1.55f, gy0 + 0.35f, p0.z + 0.5f), 36f);
            Destroy(markerRoot);
            Destroy(redMat);

            // 2. Forward, Reverse, Neutral turn, Grass surface transition
            for (int t = 1; t <= 120; t++) { var s = u0.Sim.Step(new TrackedAimDriveCommand((uint)t, 1f, 0f, false, false, 0f, 0f), 1f / 60f, 1, null); u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f)); u0.Rig.ApplyState(in s, 1f / 60f, false); }
            LogGround("forward_concrete", u0);
            for (int t = 121; t <= 240; t++) { var s = u0.Sim.Step(new TrackedAimDriveCommand((uint)t, -1f, 0f, false, false, 0f, 0f), 1f / 60f, 1, null); u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f)); u0.Rig.ApplyState(in s, 1f / 60f, false); }
            LogGround("reverse_concrete", u0);
            u0.Sim.ResetState(new Vector3(0f, 0f, -180f), 0f, snapToStaticSag: true);
            for (int t = 1; t <= 90; t++) { var s = u0.Sim.Step(new TrackedAimDriveCommand((uint)t, 0f, 1f, false, false, 0f, 0f), 1f / 60f, 1, null); u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f)); u0.Rig.ApplyState(in s, 1f / 60f, false); }
            LogGround("neutral_turn_concrete", u0);
            u0.Sim.ResetState(new Vector3(-30f, 0f, -145f), 0f, snapToStaticSag: true);
            for (int t = 1; t <= 180; t++) { var s = u0.Sim.Step(new TrackedAimDriveCommand((uint)t, 0.7f, 0f, false, false, 0f, 0f), 1f / 60f, 1, null); u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f)); u0.Rig.ApplyState(in s, 1f / 60f, false); }
            LogGround("uneven_bumps", u0);
            u0.Sim.ResetState(new Vector3(26f, 0f, -140f), 0f, snapToStaticSag: true);
            for (int t = 1; t <= 90; t++) { var s = u0.Sim.Step(new TrackedAimDriveCommand((uint)t, 0.7f, 0f, false, false, 0f, 0f), 1f / 60f, 1, null); u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f)); u0.Rig.ApplyState(in s, 1f / 60f, false); }
            LogGround("grass_surface", u0);
            // 3. Drive uphill onto TrackedAimTest ramp area (x=+22, z=-25..+40) & capture slope contact shot
            u0.Sim.ResetState(new Vector3(22f, 0f, -20f), 0f, snapToStaticSag: true);
            for (int t = 1; t <= 240; t++) { var s = u0.Sim.Step(new TrackedAimDriveCommand((uint)t, 0.85f, 0f, false, false, 0f, 0f), 1f / 60f, 1, null); u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f)); u0.Rig.ApplyState(in s, 1f / 60f, false); }
            LogGround("ramp_uphill", u0);
            Vector3 ps = u0.Root.transform.position;
            yield return Shot("after_slope_ground.png", ps + new Vector3(-9.5f, 1.2f, 0.5f), ps + new Vector3(0f, 0.2f, 0f), 38f);
            // Side slope orientation (90 deg across ramp)
            u0.Sim.ResetState(ps, 90f, snapToStaticSag: true);
            for (int t = 1; t <= 60; t++) { var s = u0.Sim.Step(new TrackedAimDriveCommand((uint)t, 0f, 0f, true, false, 0f, 0f), 1f / 60f, 1, null); u0.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f)); u0.Rig.ApplyState(in s, 1f / 60f, false); }
            LogGround("side_slope", u0);
            File.WriteAllText(Path.Combine(dir, "ground_verify_standalone.txt"), gLog.ToString());

            // IF-009 VFX showcase shots: keep Camera.main within culling range BEFORE stepping so emitters run naturally!
            var vfxUnit = u0;
            var vfxCoord = VehicleAudioBudgetCoordinator.FindOrCreateInScene();
            vfxCoord.SetGlobalVfxEnabled(true);
            // 1. Forward drive on GrassSoft (x=28, z=-140..~-115)
            vfxUnit.Sim.ResetState(new Vector3(28f, 0f, -140f), 0f, snapToStaticSag: true);
            cam.transform.position = new Vector3(18f, 4.0f, -140f);
            if (vfxUnit.VfxRig != null) vfxUnit.VfxRig.ClearAll();
            for (int t = 1; t <= 160; t++)
            {
                var s = vfxUnit.Sim.Step(new TrackedAimDriveCommand((uint)t, 0.9f, 0f, false, true, 0f, 2f), 1f / 60f, 1, null);
                vfxUnit.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f));
                vfxUnit.Rig.ApplyState(in s, 1f / 60f, false);
                cam.transform.position = s.Position + new Vector3(-9.5f, 3.6f, -11.5f);
                if (vfxUnit.VfxRig != null) vfxUnit.VfxRig.ApplyState(in s, 1f / 60f, false);
                foreach (var emitter in vfxUnit.Root.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (emitter.isPlaying || emitter.isEmitting) emitter.Simulate(1f / 60f, false, false, true);
                }
            }
            Vector3 pv = vfxUnit.Root.transform.position;
            Debug.Log($"[VfxShot] forward surf={vfxUnit.VfxRig.ActiveSurface} particles={vfxUnit.VfxRig.ActiveParticleCount} L={vfxUnit.VfxRig.LastLeftDustRate:F1} R={vfxUnit.VfxRig.LastRightDustRate:F1} culled={vfxUnit.VfxRig.IsCulledByDistance}");
            yield return Shot("if009_01_forward_dust_trail.png", pv + new Vector3(-9.5f, 3.6f, -11.5f), pv + new Vector3(0f, 1.0f, -1.5f), 50f);

            // 2. Reverse direction dust
            for (int t = 161; t <= 260; t++)
            {
                var s = vfxUnit.Sim.Step(new TrackedAimDriveCommand((uint)t, -0.9f, 0f, false, true, 0f, 2f), 1f / 60f, 1, null);
                vfxUnit.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f));
                vfxUnit.Rig.ApplyState(in s, 1f / 60f, false);
                cam.transform.position = s.Position + new Vector3(-9.0f, 3.3f, 10.5f);
                if (vfxUnit.VfxRig != null) vfxUnit.VfxRig.ApplyState(in s, 1f / 60f, false);
                foreach (var emitter in vfxUnit.Root.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (emitter.isPlaying || emitter.isEmitting) emitter.Simulate(1f / 60f, false, false, true);
                }
            }
            pv = vfxUnit.Root.transform.position;
            Debug.Log($"[VfxShot] reverse surf={vfxUnit.VfxRig.ActiveSurface} particles={vfxUnit.VfxRig.ActiveParticleCount} L={vfxUnit.VfxRig.LastLeftDustRate:F1} dirL={vfxUnit.VfxRig.LastLeftEmitDirSign}");
            yield return Shot("if009_02_reverse_dust.png", pv + new Vector3(-9.0f, 3.3f, 10.5f), pv + new Vector3(0f, 1.0f, 1.0f), 50f);

            // 3. Neutral turn dust burst on GrassSoft
            vfxUnit.Sim.ResetState(new Vector3(28f, 0f, -140f), 0f, snapToStaticSag: true);
            cam.transform.position = new Vector3(17f, 4.2f, -150f);
            if (vfxUnit.VfxRig != null) vfxUnit.VfxRig.ClearAll();
            for (int t = 1; t <= 110; t++)
            {
                var s = vfxUnit.Sim.Step(new TrackedAimDriveCommand((uint)t, 0f, 0.9f, false, true, 35f, 4f), 1f / 60f, 1, null);
                vfxUnit.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f));
                vfxUnit.Rig.ApplyState(in s, 1f / 60f, false);
                cam.transform.position = s.Position + new Vector3(-11.0f, 4.2f, -10.0f);
                if (vfxUnit.VfxRig != null) vfxUnit.VfxRig.ApplyState(in s, 1f / 60f, false);
                foreach (var emitter in vfxUnit.Root.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (emitter.isPlaying || emitter.isEmitting) emitter.Simulate(1f / 60f, false, false, true);
                }
            }
            pv = vfxUnit.Root.transform.position;
            Debug.Log($"[VfxShot] neutral surf={vfxUnit.VfxRig.ActiveSurface} particles={vfxUnit.VfxRig.ActiveParticleCount} L={vfxUnit.VfxRig.LastLeftDustRate:F1} dirL={vfxUnit.VfxRig.LastLeftEmitDirSign} dirR={vfxUnit.VfxRig.LastRightEmitDirSign}");
            yield return Shot("if009_03_grass_neutral_turn_dust.png", pv + new Vector3(-11.0f, 4.2f, -10.0f), pv + new Vector3(0f, 1.2f, 0f), 52f);

            // 4. Subtle dust on ConcreteRoad
            vfxUnit.Sim.ResetState(new Vector3(0f, 0f, -180f), 0f, snapToStaticSag: true);
            cam.transform.position = new Vector3(-9.5f, 3.6f, -191.5f);
            if (vfxUnit.VfxRig != null) vfxUnit.VfxRig.ClearAll();
            for (int t = 1; t <= 160; t++)
            {
                var s = vfxUnit.Sim.Step(new TrackedAimDriveCommand((uint)t, 0.9f, 0f, false, true, 0f, 2f), 1f / 60f, 1, null);
                vfxUnit.Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f));
                vfxUnit.Rig.ApplyState(in s, 1f / 60f, false);
                cam.transform.position = s.Position + new Vector3(-9.5f, 3.6f, -11.5f);
                if (vfxUnit.VfxRig != null) vfxUnit.VfxRig.ApplyState(in s, 1f / 60f, false);
                foreach (var emitter in vfxUnit.Root.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (emitter.isPlaying || emitter.isEmitting) emitter.Simulate(1f / 60f, false, false, true);
                }
            }
            pv = vfxUnit.Root.transform.position;
            Debug.Log($"[VfxShot] concrete surf={vfxUnit.VfxRig.ActiveSurface} particles={vfxUnit.VfxRig.ActiveParticleCount} L={vfxUnit.VfxRig.LastLeftDustRate:F1}");
            yield return Shot("if009_04_concrete_subtle_dust.png", pv + new Vector3(-9.5f, 3.6f, -11.5f), pv + new Vector3(0f, 1.0f, -1.5f), 50f);

            cam.targetTexture = null;
            Destroy(rt);
            Destroy(tex);
            Destroy(u0.Root);
            Destroy(u1.Root);
            Destroy(u2.Root);
            aimCam.enabled = true;
            adapter.gameObject.SetActive(true);
        }

        private IEnumerator RunBenchmarks(TrackedArticulatedVehicleAdapter adapter, TrackedAimCameraController aimCam, string outPath)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1; // Uncapped for true GPU/CPU scaling measurement
            Screen.SetResolution(_benchW, _benchH, FullScreenMode.Windowed);
            for (int i = 0; i < 8; i++) yield return null;

            Camera cam = aimCam.CameraComponent != null ? aimCam.CameraComponent : aimCam.GetComponent<Camera>();
            aimCam.enabled = false;
            adapter.gameObject.SetActive(false);
            Debug.Log($"[AbramsBench] RunBenchmarks target={_benchW}x{_benchH} actual={Screen.width}x{Screen.height} dur={_benchSeconds:F1}s lodBias={QualitySettings.lodBias:F2}");

            var terrain = Terrain.activeTerrain;
            var rows = new List<BenchRow>();
            long vehicleTexMem = MeasureUniqueVehicleTextureBytes(adapter.VisualRig);
            var coord = VehicleAudioBudgetCoordinator.FindOrCreateInScene();
            coord.SetAllowUnfocusedAudioForDev(true);
            MeasureUniqueAudioClipMemory(adapter.VisualRig.GetComponent<TrackedVehicleAudioRig>(), out long audioRuntimeBytes, out long audioDecodedEstBytes, out long audioCompressedEstBytes);

            var drawRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            var batchRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            var spRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            var triRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            var vertRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Vertices Count");
            var gcRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");

            int[] counts = { 1, 3, 10 };
            PeerTintStrategy[] strategies = { PeerTintStrategy.ClonedMaterial, PeerTintStrategy.MaterialPropertyBlock };

            foreach (PeerTintStrategy strat in strategies)
            {
                foreach (int count in counts)
                {
                    var units = new List<SimUnit>(count);
                    var fps = new List<VehicleFootprint>(count);
                    for (int i = 0; i < count; i++)
                    {
                        int col = i % 5;
                        int row = i / 5;
                        Vector3 pos = new Vector3((col - (Mathf.Min(count, 5) - 1) * 0.5f) * 9.5f, 0f, -182f + row * 14f);
                        units.Add(SpawnAbramsClone(adapter, terrain, pos, 0f, i, strat));
                    }

                    // Position camera framing all vehicles cleanly
                    float camDist = count == 1 ? 15f : (count == 3 ? 28f : 52f);
                    float camY = count == 1 ? 5f : (count == 3 ? 9f : 18f);
                    cam.fieldOfView = 55f;
                    cam.transform.position = new Vector3(0f, camY, -182f - camDist);
                    cam.transform.LookAt(new Vector3(0f, 1.5f, count > 5 ? -175f : -182f), Vector3.up);

                    // Warmup 2.0 seconds
                    float warmEnd = Time.realtimeSinceStartup + 2.0f;
                    uint tick = 0;
                    float simAccum = 0f;
                    const float fixedDt = 1f / 60f;
                    while (Time.realtimeSinceStartup < warmEnd)
                    {
                        float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
                        simAccum += dt;
                        while (simAccum >= fixedDt)
                        {
                            simAccum -= fixedDt;
                            tick++;
                            StepUnits(units, fps, tick, fixedDt);
                        }
                        ApplyUnitVisuals(units, dt);
                        yield return null;
                    }

                    // Measurement phase
                    var frameTimes = new List<float>(8192);
                    double drawSum = 0, batchSum = 0, spSum = 0, triSum = 0, vertSum = 0, gcSum = 0;
                    double simMsSum = 0, presMsSum = 0, audioMsSum = 0, vfxMsSum = 0;
                    double simGcSum = 0, visGcSum = 0, audioGcSum = 0, vfxGcSum = 0;
                    double voiceSum = 0, partSum = 0;
                    int maxVoices = 0, maxParts = 0;
                    var sw = new Stopwatch();
                    int recFrames = 0;
                    int lod0c = 0, lod1c = 0, lod2c = 0;
                    Vector3[] startPos = new Vector3[count];
                    for (int i = 0; i < count; i++) startPos[i] = units[i].Root.transform.position;

                    float startT = Time.realtimeSinceStartup;
                    float endT = startT + _benchSeconds;
                    while (Time.realtimeSinceStartup < endT)
                    {
                        float dt = Time.unscaledDeltaTime;
                        frameTimes.Add(dt * 1000f);
                        float stepDt = Mathf.Min(0.05f, dt);
                        simAccum += stepDt;
                        long gc0 = GC.GetAllocatedBytesForCurrentThread();
                        sw.Restart();
                        while (simAccum >= fixedDt)
                        {
                            simAccum -= fixedDt;
                            tick++;
                            StepUnits(units, fps, tick, fixedDt);
                        }
                        sw.Stop();
                        long gc1 = GC.GetAllocatedBytesForCurrentThread();
                        simMsSum += sw.Elapsed.TotalMilliseconds;
                        simGcSum += (gc1 - gc0);

                        gc0 = GC.GetAllocatedBytesForCurrentThread();
                        sw.Restart();
                        ApplyUnitVisuals(units, stepDt);
                        sw.Stop();
                        gc1 = GC.GetAllocatedBytesForCurrentThread();
                        presMsSum += sw.Elapsed.TotalMilliseconds;
                        visGcSum += (gc1 - gc0);

                        gc0 = GC.GetAllocatedBytesForCurrentThread();
                        sw.Restart();
                        for (int i = 0; i < units.Count; i++)
                        {
                            if (units[i].AudioRig != null)
                            {
                                var s = units[i].Sim.CurrentState;
                                units[i].AudioRig.ApplyState(in s, stepDt, isLocal: i == 0, suppressEvents: false);
                            }
                        }
                        sw.Stop();
                        gc1 = GC.GetAllocatedBytesForCurrentThread();
                        audioMsSum += sw.Elapsed.TotalMilliseconds;
                        audioGcSum += (gc1 - gc0);

                        gc0 = GC.GetAllocatedBytesForCurrentThread();
                        sw.Restart();
                        for (int i = 0; i < units.Count; i++)
                        {
                            if (units[i].VfxRig != null)
                            {
                                var s = units[i].Sim.CurrentState;
                                units[i].VfxRig.ApplyState(in s, stepDt, suppressEvents: false);
                            }
                        }
                        sw.Stop();
                        gc1 = GC.GetAllocatedBytesForCurrentThread();
                        vfxMsSum += sw.Elapsed.TotalMilliseconds;
                        vfxGcSum += (gc1 - gc0);

                        yield return null;

                        if (drawRec.Valid) drawSum += drawRec.LastValue;
                        if (batchRec.Valid) batchSum += batchRec.LastValue;
                        if (spRec.Valid) spSum += spRec.LastValue;
                        if (triRec.Valid) triSum += triRec.LastValue;
                        if (vertRec.Valid) vertSum += vertRec.LastValue;
                        if (gcRec.Valid) gcSum += gcRec.LastValue;
                        int vNow = coord.ActiveRealVoiceCount;
                        int pNow = coord.ActiveParticleCount;
                        voiceSum += vNow;
                        partSum += pNow;
                        if (vNow > maxVoices) maxVoices = vNow;
                        if (pNow > maxParts) maxParts = pNow;
                        recFrames++;
                    }
                    float totalDur = Time.realtimeSinceStartup - startT;

                    // Estimate LOD distribution at final frame based on screen height vs camera (QualitySettings.lodBias weighted)
                    float lodBias = QualitySettings.lodBias;
                    for (int i = 0; i < count; i++)
                    {
                        var lg = units[i].Rig.LodGroup;
                        float dist = Vector3.Distance(cam.transform.position, units[i].Root.transform.position);
                        float relH = (lg.size / Mathf.Max(0.1f, 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad))) * lodBias;
                        var lods = lg.GetLODs();
                        if (relH >= lods[0].screenRelativeTransitionHeight) lod0c++;
                        else if (relH >= lods[1].screenRelativeTransitionHeight) lod1c++;
                        else lod2c++;
                    }

                    frameTimes.Sort();
                    int n = frameTimes.Count;
                    float avgMs = totalDur * 1000f / Mathf.Max(1, n);
                    float p99Ms = frameTimes[Mathf.Clamp((int)(n * 0.99f), 0, n - 1)];
                    float maxMs = frameTimes[n - 1];
                    int onePctStart = Mathf.Clamp((int)(n * 0.99f), 0, n - 1);
                    double onePctSum = 0;
                    for (int i = onePctStart; i < n; i++) onePctSum += frameTimes[i];
                    float onePctLowFps = onePctSum > 0.001 ? 1000f / (float)(onePctSum / (n - onePctStart)) : 0f;

                    int matInst = 0;
                    float totalDisp = 0f;
                    for (int i = 0; i < count; i++)
                    {
                        matInst += units[i].Rig.RuntimeMaterialInstanceCount;
                        totalDisp += Vector3.Distance(startPos[i], units[i].Root.transform.position);
                    }

                    rows.Add(new BenchRow
                    {
                        strategy = strat.ToString(),
                        resolutionW = Screen.width,
                        resolutionH = Screen.height,
                        vehicleCount = count,
                        durationSeconds = totalDur,
                        frameCount = n,
                        averageFps = n / Mathf.Max(0.001f, totalDur),
                        avgFrameTimeMs = avgMs,
                        p99FrameTimeMs = p99Ms,
                        onePercentLowFps = onePctLowFps,
                        maxFrameTimeMs = maxMs,
                        avgDrawCalls = (float)(drawSum / Mathf.Max(1, recFrames)),
                        avgBatches = (float)(batchSum / Mathf.Max(1, recFrames)),
                        avgSetPassCalls = (float)(spSum / Mathf.Max(1, recFrames)),
                        avgTriangles = (float)(triSum / Mathf.Max(1, recFrames)),
                        avgVertices = (float)(vertSum / Mathf.Max(1, recFrames)),
                        avgGcAllocBytesPerFrame = (float)(gcSum / Mathf.Max(1, recFrames)),
                        avgSimGcBytesPerFrame = (float)(simGcSum / Mathf.Max(1, recFrames)),
                        avgVisualGcBytesPerFrame = (float)(visGcSum / Mathf.Max(1, recFrames)),
                        avgAudioGcBytesPerFrame = (float)(audioGcSum / Mathf.Max(1, recFrames)),
                        avgVfxGcBytesPerFrame = (float)(vfxGcSum / Mathf.Max(1, recFrames)),
                        avgSimCpuMsPerFrame = (float)(simMsSum / Mathf.Max(1, recFrames)),
                        avgPresCpuMsPerFrame = (float)(presMsSum / Mathf.Max(1, recFrames)),
                        avgAudioCpuMsPerFrame = (float)(audioMsSum / Mathf.Max(1, recFrames)),
                        avgVfxCpuMsPerFrame = (float)(vfxMsSum / Mathf.Max(1, recFrames)),
                        avgActiveVoices = (float)(voiceSum / Mathf.Max(1, recFrames)),
                        maxActiveVoices = maxVoices,
                        avgActiveParticles = (float)(partSum / Mathf.Max(1, recFrames)),
                        maxActiveParticles = maxParts,
                        activeAudioListeners = coord.ActiveAudioListenerCount,
                        uniqueAudioClipRuntimeBytes = audioRuntimeBytes,
                        audioClipDecodedPcmBytes = audioDecodedEstBytes,
                        audioClipCompressedBytes = audioCompressedEstBytes,
                        estimatedLod0Count = lod0c,
                        estimatedLod1Count = lod1c,
                        estimatedLod2Count = lod2c,
                        runtimeMaterialInstances = matInst,
                        vehicleTextureMemoryBytes = vehicleTexMem,
                        totalAllocatedMemoryBytes = Profiler.GetTotalAllocatedMemoryLong(),
                        totalReservedMemoryBytes = Profiler.GetTotalReservedMemoryLong(),
                        processRssBytes = Process.GetCurrentProcess().WorkingSet64,
                        totalVehicleDisplacementM = totalDisp
                    });

                    Debug.Log($"[AbramsBench] {strat} {count}v @{Screen.width}x{Screen.height}: {n / Mathf.Max(0.001f, totalDur):F1} FPS | p99={p99Ms:F2}ms | draws={drawSum / Mathf.Max(1, recFrames):F0} | gc={gcSum / Mathf.Max(1, recFrames):F0}B/f (sim={simGcSum/Mathf.Max(1,recFrames):F0},vis={visGcSum/Mathf.Max(1,recFrames):F0},aud={audioGcSum/Mathf.Max(1,recFrames):F0},vfx={vfxGcSum/Mathf.Max(1,recFrames):F0}) | v={maxVoices}/28 | p={maxParts}/500 | audMs={audioMsSum/Mathf.Max(1,recFrames):F3}");

                    for (int i = 0; i < units.Count; i++) Destroy(units[i].Root);
                    yield return null;
                    GC.Collect();
                    yield return null;
                }
            }

            bool drawValid = drawRec.Valid, batchValid = batchRec.Valid, spValid = spRec.Valid, triValid = triRec.Valid, gcValid = gcRec.Valid;
            drawRec.Dispose();
            batchRec.Dispose();
            spRec.Dispose();
            triRec.Dispose();
            vertRec.Dispose();
            gcRec.Dispose();

            var report = new BenchReport
            {
                timestampUtc = DateTime.UtcNow.ToString("o"),
                unityVersion = Application.unityVersion,
                operatingSystem = SystemInfo.operatingSystem,
                deviceModel = SystemInfo.deviceModel,
                graphicsDeviceName = SystemInfo.graphicsDeviceName,
                lodBias = QualitySettings.lodBias,
                vSyncCount = QualitySettings.vSyncCount,
                targetFrameRate = Application.targetFrameRate,
                drawRecValid = drawValid,
                batchRecValid = batchValid,
                spRecValid = spValid,
                triRecValid = triValid,
                gcRecValid = gcValid,
                rows = rows.ToArray()
            };
            string outDir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
            File.WriteAllText(outPath, JsonUtility.ToJson(report, true));
            Debug.Log($"[AbramsBench] Saved {outPath}");
        }

        private static void StepUnits(List<SimUnit> units, List<VehicleFootprint> fps, uint tick, float dt)
        {
            fps.Clear();
            for (int i = 0; i < units.Count; i++) fps.Add(units[i].Sim.GetFootprint((ulong)(i + 1)));
            float phase = (tick * dt) % 10f;
            for (int i = 0; i < units.Count; i++)
            {
                float throttle = phase < 5f ? 0.55f : -0.45f;
                float steer = (i % 2 == 0 ? 0.35f : -0.35f) * (phase < 5f ? 1f : -0.6f);
                float aimYaw = Mathf.Repeat(tick * 0.6f + i * 36f, 360f);
                float aimPitch = Mathf.Sin(tick * 0.02f + i) * 12f + 4f;
                var cmd = new TrackedAimDriveCommand(tick, throttle, steer, false, true, aimYaw, aimPitch);
                units[i].Sim.Step(in cmd, dt, (ulong)(i + 1), fps);
                fps[i] = units[i].Sim.GetFootprint((ulong)(i + 1));
            }
        }

        private static void ApplyUnitVisuals(List<SimUnit> units, float dt)
        {
            for (int i = 0; i < units.Count; i++)
            {
                var s = units[i].Sim.CurrentState;
                units[i].Root.transform.SetPositionAndRotation(s.Position, Quaternion.Euler(0f, s.YawDegrees, 0f));
                units[i].Rig.ApplyState(in s, dt, immediate: false);
            }
        }

        private static void MeasureUniqueAudioClipMemory(TrackedVehicleAudioRig rig, out long runtimeBytes, out long decodedEstBytes, out long compressedEstBytes)
        {
            long rt = 0, dec = 0, comp = 0;
            AudioSettings.GetDSPBufferSize(out int dspBuf, out int dspNum);
            Debug.Log($"[AudioMem] DSP buffer={dspBuf}x{dspNum} sampleRate={AudioSettings.outputSampleRate}");
            var dspProbe = new ProfilerRecorder(ProfilerCategory.Audio, "AudioManager.Update");
            Debug.Log($"[AudioMem] ProfilerCategory.Audio 'AudioManager.Update' valid={dspProbe.Valid}");
            dspProbe.Dispose();
            if (rig != null && rig.AudioProfile != null)
            {
                var p = rig.AudioProfile;
                var seen = new HashSet<AudioClip>();
                void Add(AudioClip c)
                {
                    if (c == null || !seen.Add(c)) return;
                    long rm = Profiler.GetRuntimeMemorySizeLong(c);
                    rt += rm;
                    long pcm = (long)c.samples * c.channels * 2L;
                    if (c.loadType == AudioClipLoadType.DecompressOnLoad) dec += pcm;
                    else comp += (long)(c.length * 12000f); // ~96 kbps Vorbis estimate
                    Debug.Log($"[AudioMem] clip={c.name} load={c.loadType} freq={c.frequency} dur={c.length:F2}s rtBytes={rm} pcmEst={pcm}");
                }
                Add(p.engineStartupClip);
                Add(p.engineShutdownClip);
                Add(p.engineIdleLoop);
                Add(p.engineLoadLoop);
                Add(p.trackRollLoop);
                Add(p.turretServoLoop);
                Add(p.barrelServoLoop);
                Add(p.surfaceDefaultLoop);
                Add(p.surfaceConcreteLoop);
                Add(p.surfaceDryEarthLoop);
                Add(p.surfaceGrassLoop);
                if (p.suspensionCreakClips != null) foreach (var c in p.suspensionCreakClips) Add(c);
                if (p.obstacleThudClips != null) foreach (var c in p.obstacleThudClips) Add(c);
            }
            runtimeBytes = rt;
            decodedEstBytes = dec;
            compressedEstBytes = comp;
            Debug.Log($"[AudioMem] TOTAL runtimeBytes={rt} ({rt/1048576f:F3} MiB) decodedLoadPcmEst={dec} ({dec/1048576f:F3} MiB) compressedVorbisEst={comp} ({comp/1048576f:F3} MiB)");
        }

        private static long MeasureUniqueVehicleTextureBytes(TrackedVehicleVisualRig rig)
        {
            var seen = new HashSet<Texture>();
            long total = 0;
            foreach (Renderer r in rig.GetComponentsInChildren<Renderer>(true))
            {
                if (r.sharedMaterial == null) continue;
                foreach (string prop in r.sharedMaterial.GetTexturePropertyNames())
                {
                    Texture t = r.sharedMaterial.GetTexture(prop);
                    if (t != null && seen.Add(t)) total += Profiler.GetRuntimeMemorySizeLong(t);
                }
            }
            return total;
        }

        private static float ComputeWorldMinY(Renderer r)
        {
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return r.bounds.min.y;
            Bounds lb = mf.sharedMesh.bounds;
            Vector3 c = lb.center;
            Vector3 e = lb.extents;
            float minY = float.MaxValue;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                float y = r.transform.TransformPoint(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z)).y;
                if (y < minY) minY = y;
            }
            return minY;
        }
    }
}
#endif
