using System.Collections;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class IF009AudioVfxPlayModeTests
    {
        private static AudioClip MakeClip(string name, int samples = 4096) =>
            AudioClip.Create(name, samples, 1, 24000, false);

        private static TrackedVehicleAudioProfile MakeProfile()
        {
            var p = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            p.playStartupOnLocalSpawn = false;
            p.engineStartupClip = MakeClip("startup");
            p.engineShutdownClip = MakeClip("shutdown");
            p.engineIdleLoop = MakeClip("idle");
            p.engineLoadLoop = MakeClip("load");
            p.trackRollLoop = MakeClip("track");
            p.turretServoLoop = MakeClip("turret");
            p.barrelServoLoop = MakeClip("barrel");
            p.surfaceDefaultLoop = MakeClip("surf_def");
            p.surfaceConcreteLoop = MakeClip("surf_conc");
            p.surfaceDryEarthLoop = MakeClip("surf_earth");
            p.surfaceGrassLoop = MakeClip("surf_grass");
            p.suspensionCreakClips = new[] { MakeClip("susp") };
            p.obstacleThudClips = new[] { MakeClip("thud") };
            return p;
        }

        private static TrackedVehicleAimStateSnapshot MakeSnap(
            Vector3 pos,
            float fwd,
            float left,
            float right,
            float load,
            float turretYaw,
            float barrelPitch,
            SurfaceType surf = SurfaceType.DryEarth,
            bool blocked = false,
            bool recovered = false,
            bool airborne = false,
            float avgComp = 0.12f,
            ushort groundedMask = 0x0FFF)
        {
            TrackedWheelTelemetry12 w = default;
            w.GroundedMask = airborne ? (ushort)0 : groundedMask;
            for (int i = 0; i < 12; i++) w.SetCompression(i, avgComp);
            var v = new TrackedVehicleStateSnapshot(
                1, 1, pos, 0f, 0f, 0f, new Vector3(0f, 0f, fwd), fwd, 0f, 0f,
                left, right, load, 0f, surf, fwd > 0.1f ? TrackedDriveMode.Forward : (fwd < -0.1f ? TrackedDriveMode.Reverse : TrackedDriveMode.Coast),
                airborne ? 0 : 12, airborne, recovered, blocked, 441000f, 0f, in w, true);
            var t = new TurretAimState(turretYaw, barrelPitch, turretYaw, barrelPitch, 0f, true, false, false, true);
            return new TrackedVehicleAimStateSnapshot(in v, in t);
        }

        [UnityTest]
        public IEnumerator AudioRig_LifecycleTracksServoEventsAndWallSpamGating()
        {
            var coordGo = new GameObject("Coord");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            coord.SetAllowUnfocusedAudioForDev(true);
            var rigGo = new GameObject("Rig");
            var rig = rigGo.AddComponent<TrackedVehicleAudioRig>();
            var profile = MakeProfile();
            rig.Configure(profile, coord);
            rig.Initialize(isLocalVehicle: true);

            try
            {
                // Spawn frame suppresses phantom one-shots
                rig.ApplyState(MakeSnap(Vector3.zero, 6f, 6f, 6f, 0.8f, 0f, 0f, blocked: true), 1f / 60f, isLocal: true, suppressEvents: true);
                Assert.AreEqual(0, rig.TriggeredImpactCount);
                Assert.AreEqual(0, rig.TriggeredSuspensionCount);

                // Drive forward + rotate turret & barrel
                for (int i = 1; i <= 15; i++)
                {
                    rig.ApplyState(MakeSnap(Vector3.zero, 7f, 7f, 7f, 0.7f, i * 0.5f, i * 0.18f), 1f / 60f, isLocal: true);
                }
                Assert.Greater(rig.CurrentTrackVolume, 0.05f);
                Assert.Greater(rig.CurrentLoadVolume, 0.05f);
                Assert.IsTrue(rig.IsTurretServoActive);
                Assert.IsTrue(rig.IsBarrelServoActive);

                // Stop turret & barrel -> servos stop promptly
                for (int i = 0; i < 20; i++)
                {
                    rig.ApplyState(MakeSnap(Vector3.zero, 7f, 7f, 7f, 0.7f, 7.5f, 2.7f), 1f / 60f, isLocal: true);
                }
                Assert.IsFalse(rig.IsTurretServoActive);
                Assert.IsFalse(rig.IsBarrelServoActive);

                // Continuous wall press triggers ONLY ONE impact thud (no spam!)
                yield return new WaitForSeconds(0.3f);
                rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0.5f, 7.5f, 2.7f, blocked: true), 1f / 60f, isLocal: true);
                for (int i = 0; i < 40; i++)
                {
                    rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0.5f, 7.5f, 2.7f, blocked: true), 1f / 60f, isLocal: true);
                }
                Assert.AreEqual(1, rig.TriggeredImpactCount);

                // Suspension bounce triggers creak
                yield return new WaitForSeconds(0.3f);
                rig.ApplyState(MakeSnap(Vector3.zero, 2f, 2f, 2f, 0.3f, 7.5f, 2.7f, avgComp: 0.20f), 1f / 60f, isLocal: true);
                Assert.AreEqual(1, rig.TriggeredSuspensionCount);

                // Surface transition works smoothly
                rig.ApplyState(MakeSnap(Vector3.zero, 5f, 5f, 5f, 0.4f, 7.5f, 2.7f, surf: SurfaceType.GrassSoft), 1f / 60f, isLocal: true);
                Assert.AreEqual(SurfaceType.GrassSoft, rig.ActiveSurface);

                // RecoveredThisTick suppresses phantom thud even if blocked
                rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0.4f, 7.5f, 2.7f, blocked: true, recovered: true), 1f / 60f, isLocal: true);
                Assert.AreEqual(1, rig.TriggeredImpactCount);

                // Cleanup releases all voices
                rig.StopAllAudio();
                Assert.AreEqual(0, rig.TotalPlayingVoiceCount);
            }
            finally
            {
                Object.Destroy(rigGo);
                Object.Destroy(coordGo);
                Object.Destroy(profile);
            }
        }

        [UnityTest]
        public IEnumerator BudgetCoordinator_EnforcesMax28VoicesAcross10Vehicles()
        {
            var coordGo = new GameObject("Coord");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            coord.SetAllowUnfocusedAudioForDev(true);
            var profile = MakeProfile();
            var rigs = new GameObject[10];

            try
            {
                for (int i = 0; i < 10; i++)
                {
                    rigs[i] = new GameObject($"Veh_{i}");
                    rigs[i].transform.position = new Vector3(i * 6f, 0f, 0f);
                    var r = rigs[i].AddComponent<TrackedVehicleAudioRig>();
                    r.Configure(profile, coord);
                    r.Initialize(isLocalVehicle: i == 0);
                }

                coord.RefreshPrioritiesAndCounts();
                for (int f = 0; f < 10; f++)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        var r = rigs[i].GetComponent<TrackedVehicleAudioRig>();
                        r.ApplyState(MakeSnap(rigs[i].transform.position, 8f, 8f, 8f, 0.9f, f * 0.5f, f * 0.2f), 1f / 60f, isLocal: i == 0);
                    }
                    yield return null;
                }

                coord.RefreshPrioritiesAndCounts();
                Assert.LessOrEqual(coord.ActiveRealVoiceCount, 28, $"Exceeded 28-voice cap: {coord.ActiveRealVoiceCount}");
                Assert.Greater(coord.ActiveRealVoiceCount, 0);
            }
            finally
            {
                for (int i = 0; i < rigs.Length; i++) if (rigs[i] != null) Object.Destroy(rigs[i]);
                Object.Destroy(coordGo);
                Object.Destroy(profile);
            }
        }

        [UnityTest]
        public IEnumerator VfxRig_DirectionSurfaceGatingAndDistanceCulling()
        {
            var coordGo = new GameObject("Coord");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var listenerGo = new GameObject("Listener");
            listenerGo.AddComponent<AudioListener>();
            listenerGo.transform.position = Vector3.zero;
            var rigGo = new GameObject("VfxRig");
            var vfxProfile = ScriptableObject.CreateInstance<TrackedVehicleVfxProfile>();

            ParticleSystem MakePs(string name)
            {
                var g = new GameObject(name);
                g.transform.SetParent(rigGo.transform, false);
                return g.AddComponent<ParticleSystem>();
            }

            var vfx = rigGo.AddComponent<TrackedVehicleVfxRig>();
            vfx.ConfigureReferences(vfxProfile, MakePs("LD"), MakePs("RD"), MakePs("LDe"), MakePs("RDe"), MakePs("Ex"), coord);
            vfx.Initialize();

            try
            {
                // Forward on DryEarth -> rearward emission (-1)
                vfx.ApplyState(MakeSnap(new Vector3(0, 0, 5), 10f, 10f, 10f, 0.8f, 0f, 0f, surf: SurfaceType.DryEarth), 1f / 60f);
                Assert.AreEqual(-1f, vfx.LastLeftEmitDirSign);
                Assert.AreEqual(-1f, vfx.LastRightEmitDirSign);
                float dryRate = vfx.LastLeftDustRate;
                Assert.Greater(dryRate, 5f);

                // Reverse -> forward emission (+1)
                vfx.ApplyState(MakeSnap(new Vector3(0, 0, 5), -5f, -5f, -5f, 0.4f, 0f, 0f, surf: SurfaceType.DryEarth), 1f / 60f);
                Assert.AreEqual(1f, vfx.LastLeftEmitDirSign);
                Assert.AreEqual(1f, vfx.LastRightEmitDirSign);

                // Neutral turn -> opposite directions
                vfx.ApplyState(MakeSnap(new Vector3(0, 0, 5), 0f, 4f, -4f, 0.5f, 0f, 0f, surf: SurfaceType.DryEarth), 1f / 60f);
                Assert.AreEqual(-1f, vfx.LastLeftEmitDirSign);
                Assert.AreEqual(1f, vfx.LastRightEmitDirSign);

                // Concrete has lower dust than DryEarth
                vfx.ApplyState(MakeSnap(new Vector3(0, 0, 5), 10f, 10f, 10f, 0.8f, 0f, 0f, surf: SurfaceType.ConcreteRoad), 1f / 60f);
                Assert.Less(vfx.LastLeftDustRate, dryRate * 0.4f);

                // Airborne suppresses dust
                vfx.ApplyState(MakeSnap(new Vector3(0, 0, 5), 10f, 10f, 10f, 0.8f, 0f, 0f, airborne: true), 1f / 60f);
                Assert.AreEqual(0f, vfx.LastLeftDustRate);
                Assert.AreEqual(0f, vfx.LastRightDustRate);

                // Distance culling beyond 85m (first call triggers teleport guard; second evaluates distance culling)
                vfx.ApplyState(MakeSnap(new Vector3(0, 0, 120), 10f, 10f, 10f, 0.8f, 0f, 0f), 1f / 60f);
                vfx.ApplyState(MakeSnap(new Vector3(0, 0, 120), 10f, 10f, 10f, 0.8f, 0f, 0f), 1f / 60f);
                Assert.IsTrue(vfx.IsCulledByDistance);
                Assert.AreEqual(0f, vfx.LastLeftDustRate);

                // Suppress flag clears cleanly
                vfx.ApplyState(MakeSnap(new Vector3(0, 0, 5), 10f, 10f, 10f, 0.8f, 0f, 0f), 1f / 60f, suppressEvents: true);
                Assert.AreEqual(0, vfx.ActiveParticleCount);
                yield return null;
            }
            finally
            {
                Object.Destroy(rigGo);
                Object.Destroy(listenerGo);
                Object.Destroy(coordGo);
                Object.Destroy(vfxProfile);
            }
        }

        [UnityTest]
        public IEnumerator TrackedScenes_MaintainSingleAudioListenerAndWireAudioVfx()
        {
            foreach (string sceneName in new[] { "TrackedAimTest", "TrackedNetworkTest" })
            {
                var op = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
                while (!op.isDone) yield return null;
                yield return null;

                var listeners = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
                Assert.AreEqual(1, listeners.Length, $"{sceneName} must have exactly 1 active AudioListener.");
                var coord = Object.FindAnyObjectByType<VehicleAudioBudgetCoordinator>();
                Assert.IsNotNull(coord, $"{sceneName} missing VehicleAudioBudgetCoordinator.");
                var mixer = coord.AudioMixer;
                Assert.IsNotNull(mixer, $"{sceneName} missing VehicleAudioMixer.");
                if (mixer.Mixer != null)
                {
                    mixer.SetBusScales(0.8f, 0.5f, 0.4f, 0.3f, 0.2f);
                    Assert.IsTrue(mixer.HasMixerAsset, $"{sceneName} AudioMixer exposed volume parameters failed SetFloat!");
                    Assert.IsTrue(mixer.Mixer.GetFloat(VehicleAudioMixer.MasterVolumeParam, out float mv));
                    Assert.AreEqual(VehicleAudioMixer.LinearToDecibel(0.8f), mv, 0.05f);
                    Assert.IsTrue(mixer.Mixer.GetFloat(VehicleAudioMixer.EngineVolumeParam, out float ev));
                    Assert.AreEqual(VehicleAudioMixer.LinearToDecibel(0.5f), ev, 0.05f);
                    Assert.IsTrue(mixer.Mixer.GetFloat(VehicleAudioMixer.MechanicalVolumeParam, out float mcv));
                    Assert.AreEqual(VehicleAudioMixer.LinearToDecibel(0.4f), mcv, 0.05f);
                    Assert.IsTrue(mixer.Mixer.GetFloat(VehicleAudioMixer.SurfaceVolumeParam, out float sv));
                    Assert.AreEqual(VehicleAudioMixer.LinearToDecibel(0.3f), sv, 0.05f);
                    Assert.IsTrue(mixer.Mixer.GetFloat(VehicleAudioMixer.ImpactVolumeParam, out float iv));
                    Assert.AreEqual(VehicleAudioMixer.LinearToDecibel(0.2f), iv, 0.05f);
                    mixer.SetBusScales(1f, 1f, 1f, 1f, 1f);
                }

                if (sceneName == "TrackedAimTest")
                {
                    var localRig = coord.GetLocalAudioRig();
                    Assert.IsNotNull(localRig, "TrackedAimTest must register a local TrackedVehicleAudioRig.");
                    Assert.IsNotNull(localRig.EnginePreviewSource);
                    Assert.AreNotSame(localRig.EnginePreviewSource, localRig.MechOneShotSource);
                    if (mixer.EngineGroup != null)
                    {
                        Assert.AreSame(mixer.EngineGroup, localRig.EnginePreviewSource.outputAudioMixerGroup,
                            "Startup/shutdown preview source must route to EngineGroup (not MechanicalGroup).");
                    }
                    Assert.IsNotNull(localRig.AudioProfile.engineStartupClip);
                    Assert.IsNotNull(localRig.AudioProfile.engineShutdownClip);
                }
            }
        }

        [UnityTest]
        public IEnumerator EnginePreview_StartupAndShutdown_DuckResumeAndSurviveSuspensionBump()
        {
            var coordGo = new GameObject("Coord");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var mixer = coord.AudioMixer != null ? coord.AudioMixer : coordGo.AddComponent<VehicleAudioMixer>();
            coord.Configure(mixer, null);
            coord.SetAllowUnfocusedAudioForDev(true);
            var rigGo = new GameObject("Rig");
            var rig = rigGo.AddComponent<TrackedVehicleAudioRig>();
            var profile = MakeProfile();
            profile.engineStartupClip = MakeClip("startup_long", 48000);   // 2.0 s @ 24 kHz
            profile.engineShutdownClip = MakeClip("shutdown_long", 48000); // 2.0 s @ 24 kHz
            rig.Configure(profile, coord);
            rig.Initialize(isLocalVehicle: true);

            try
            {
                // Ramp up continuous idle/load loop first.
                for (int i = 0; i < 25; i++)
                {
                    rig.ApplyState(MakeSnap(Vector3.zero, 6f, 6f, 6f, 0.7f, 0f, 0f), 1f / 60f, isLocal: true, suppressEvents: i == 0);
                }
                Assert.Greater(rig.CurrentIdleVolume, 0.1f);
                Assert.Greater(rig.CurrentLoadVolume, 0.1f);

                // Trigger Startup preview -> ducks idle/load down cleanly.
                Assert.IsTrue(rig.TriggerStartupPreview());
                Assert.AreEqual(EnginePreviewState.Startup, rig.ActiveEnginePreviewState);
                Assert.IsTrue(rig.IsEnginePreviewPlaying);
                Assert.AreNotSame(rig.EnginePreviewSource, rig.MechOneShotSource);

                for (int i = 0; i < 20; i++)
                {
                    rig.ApplyState(MakeSnap(Vector3.zero, 6f, 6f, 6f, 0.7f, 0f, 0f, avgComp: 0.12f), 1f / 60f, isLocal: true);
                }
                Assert.Less(rig.EngineDuckMultiplier, 0.05f);
                Assert.Less(rig.CurrentIdleVolume, 0.05f);

                // Suspension creak mid-preview must NOT kill EnginePreviewSource.
                yield return new WaitForSeconds(0.02f);
                rig.ApplyState(MakeSnap(Vector3.zero, 6f, 6f, 6f, 0.7f, 0f, 0f, avgComp: 0.24f), 1f / 60f, isLocal: true);
                Assert.AreEqual(1, rig.TriggeredSuspensionCount);
                Assert.IsTrue(rig.IsEnginePreviewPlaying, "Suspension creak interrupted active startup preview!");

                // Advance past clip end + resume fade -> engine resumes cleanly.
                for (int i = 0; i < 180; i++)
                {
                    rig.ApplyState(MakeSnap(Vector3.zero, 6f, 6f, 6f, 0.7f, 0f, 0f, avgComp: 0.24f), 1f / 60f, isLocal: true);
                }
                Assert.AreEqual(EnginePreviewState.None, rig.ActiveEnginePreviewState);
                Assert.AreEqual(1f, rig.EngineDuckMultiplier, 0.001f);
                Assert.Greater(rig.CurrentIdleVolume, 0.1f);

                // Repeat for Shutdown preview (duck -> hold silence -> resume).
                Assert.IsTrue(rig.TriggerShutdownPreview());
                Assert.AreEqual(EnginePreviewState.Shutdown, rig.ActiveEnginePreviewState);
                for (int i = 0; i < 20; i++)
                {
                    rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0f, 0f, 0f, avgComp: 0.12f), 1f / 60f, isLocal: true);
                }
                Assert.AreEqual(0f, rig.EngineDuckMultiplier, 0.001f);

                for (int i = 0; i < 220; i++)
                {
                    rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0f, 0f, 0f, avgComp: 0.12f), 1f / 60f, isLocal: true);
                }
                Assert.AreEqual(EnginePreviewState.None, rig.ActiveEnginePreviewState);
                Assert.AreEqual(1f, rig.EngineDuckMultiplier, 0.001f);
                Assert.Greater(rig.CurrentIdleVolume, 0.1f);
            }
            finally
            {
                Object.Destroy(rigGo);
                Object.Destroy(coordGo);
                Object.Destroy(profile);
            }
        }

        [UnityTest]
        public IEnumerator EnginePreview_RapidRetrigger_ReusesSlotWithoutOverlap()
        {
            var coordGo = new GameObject("Coord");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var mixer = coord.AudioMixer != null ? coord.AudioMixer : coordGo.AddComponent<VehicleAudioMixer>();
            coord.Configure(mixer, null);
            coord.SetAllowUnfocusedAudioForDev(true);
            var rigGo = new GameObject("Rig");
            var rig = rigGo.AddComponent<TrackedVehicleAudioRig>();
            var profile = MakeProfile();
            profile.engineStartupClip = MakeClip("startup_long", 48000);
            profile.engineShutdownClip = MakeClip("shutdown_long", 48000);
            rig.Configure(profile, coord);
            rig.Initialize(isLocalVehicle: true);

            try
            {
                Assert.IsTrue(rig.TriggerStartupPreview());
                Assert.IsTrue(rig.TriggerStartupPreview());
                Assert.IsTrue(rig.TriggerShutdownPreview());
                Assert.IsTrue(rig.TriggerStartupPreview());

                Assert.AreEqual(EnginePreviewState.Startup, rig.ActiveEnginePreviewState);
                Assert.AreEqual(3, rig.TriggeredStartupCount);
                Assert.AreEqual(1, rig.TriggeredShutdownCount);
                Assert.AreEqual(1, rig.PlayingOneShotCount, "Repeated J/K presses must reuse one preview slot with zero overlap.");
                Assert.AreEqual(0, coord.DroppedVoiceRequests);
                yield return null;
            }
            finally
            {
                Object.Destroy(rigGo);
                Object.Destroy(coordGo);
                Object.Destroy(profile);
            }
        }

        [UnityTest]
        public IEnumerator EnginePreview_RespectsMutePauseUnfocusedBudgetAndEngineScale()
        {
            var coordGo = new GameObject("Coord");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var mixer = coord.AudioMixer != null ? coord.AudioMixer : coordGo.AddComponent<VehicleAudioMixer>();
            coord.Configure(mixer, null);
            coord.SetAllowUnfocusedAudioForDev(true);
            var rigGo = new GameObject("Rig");
            var rig = rigGo.AddComponent<TrackedVehicleAudioRig>();
            var profile = MakeProfile();
            profile.engineStartupClip = MakeClip("startup_long", 48000);
            profile.engineShutdownClip = MakeClip("shutdown_long", 48000);
            rig.Configure(profile, coord);
            rig.Initialize(isLocalVehicle: true);

            try
            {
                // Muted blocks new preview and does not duck.
                coord.SetMasterMuted(true);
                Assert.IsFalse(rig.TriggerStartupPreview());
                StringAssert.Contains("Muted", rig.LastPreviewStatus);
                Assert.AreEqual(1f, rig.EngineDuckMultiplier, 0.001f);

                // Unmute -> start -> mute mid-preview stops cleanly.
                coord.SetMasterMuted(false);
                Assert.IsTrue(rig.TriggerStartupPreview());
                coord.SetMasterMuted(true);
                rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0f, 0f, 0f), 1f / 60f, isLocal: true);
                Assert.AreEqual(EnginePreviewState.None, rig.ActiveEnginePreviewState);
                Assert.AreEqual(1f, rig.EngineDuckMultiplier, 0.001f);
                Assert.IsFalse(rig.IsEnginePreviewPlaying);
                StringAssert.Contains("Muted", rig.LastPreviewStatus);
                coord.SetMasterMuted(false);

                // Unfocused (without dev override) blocks preview.
                coord.SetAllowUnfocusedAudioForDev(false);
                coord.SetHasFocusForTest(false);
                Assert.IsFalse(rig.TriggerShutdownPreview());
                StringAssert.Contains("Unfocused", rig.LastPreviewStatus);
                coord.SetHasFocusForTest(true);
                coord.SetAllowUnfocusedAudioForDev(true);

                // Pause blocks new preview; pausing mid-preview holds elapsed timer.
                coord.SetUserPaused(true);
                Assert.IsFalse(rig.TriggerStartupPreview());
                StringAssert.Contains("Paused", rig.LastPreviewStatus);
                coord.SetUserPaused(false);
                Assert.IsTrue(rig.TriggerStartupPreview());
                rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0f, 0f, 0f), 0.05f, isLocal: true);
                float elapsedBeforePause = rig.PreviewElapsedSeconds;
                coord.SetUserPaused(true);
                rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0f, 0f, 0f), 0.05f, isLocal: true);
                Assert.AreEqual(elapsedBeforePause, rig.PreviewElapsedSeconds, 0.0001f);
                Assert.AreEqual(EnginePreviewState.Startup, rig.ActiveEnginePreviewState);
                coord.SetUserPaused(false);

                // Budget = 0 stops & blocks preview.
                rig.SetBudgetAllowance(0, 120f);
                rig.ApplyState(MakeSnap(Vector3.zero, 0f, 0f, 0f, 0f, 0f, 0f), 1f / 60f, isLocal: true);
                Assert.AreEqual(EnginePreviewState.None, rig.ActiveEnginePreviewState);
                Assert.IsFalse(rig.TriggerStartupPreview());
                StringAssert.Contains("Budget", rig.LastPreviewStatus);
                rig.SetBudgetAllowance(7, 0f);

                // Engine slider = 0 blocks preview clearly.
                mixer.SetBusScales(1f, 0f, 1f, 1f, 1f);
                Assert.IsFalse(rig.TriggerStartupPreview());
                StringAssert.Contains("Engine Vol 0", rig.LastPreviewStatus);
                mixer.SetBusScales(1f, 1f, 1f, 1f, 1f);
                yield return null;
            }
            finally
            {
                AudioListener.pause = false;
                AudioListener.volume = 1f;
                Object.Destroy(rigGo);
                Object.Destroy(coordGo);
                Object.Destroy(profile);
            }
        }
    }

    public sealed class IF009EnginePreviewInputPlayModeTests : InputTestFixture
    {
        [UnityTest]
        public IEnumerator DiagnosticsHud_JKShortcuts_WorkWithOverlayClosedAndTargetLocalRig()
        {
            // Disable any leftover HUD from a prior scene-loading test (e.g., TrackedNetworkTest) for isolation.
            var priorHuds = Object.FindObjectsByType<VehicleAudioVfxDiagnosticsHud>(FindObjectsInactive.Exclude);
            var priorEnabled = new bool[priorHuds.Length];
            for (int i = 0; i < priorHuds.Length; i++)
            {
                priorEnabled[i] = priorHuds[i].enabled;
                priorHuds[i].enabled = false;
            }

            Keyboard kb = InputSystem.AddDevice<Keyboard>();
            var coordGo = new GameObject("Coord");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var mixer = coord.AudioMixer != null ? coord.AudioMixer : coordGo.AddComponent<VehicleAudioMixer>();
            coord.Configure(mixer, null);
            coord.SetAllowUnfocusedAudioForDev(true);
            var hud = coordGo.AddComponent<VehicleAudioVfxDiagnosticsHud>();
            hud.Configure(coord);

            var profile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            profile.playStartupOnLocalSpawn = false;
            profile.engineStartupClip = AudioClip.Create("startup_in", 48000, 1, 24000, false);
            profile.engineShutdownClip = AudioClip.Create("shutdown_in", 48000, 1, 24000, false);

            var remoteGo = new GameObject("RemoteRig");
            var remote = remoteGo.AddComponent<TrackedVehicleAudioRig>();
            remote.Configure(profile, coord);
            remote.Initialize(isLocalVehicle: false);

            var localGo = new GameObject("LocalRig");
            var local = localGo.AddComponent<TrackedVehicleAudioRig>();
            local.Configure(profile, coord);
            local.Initialize(isLocalVehicle: true);

            try
            {
                Assert.IsFalse(hud.IsOverlayVisible, "Overlay should start hidden by default.");
                yield return null;

                // Press J with F9 overlay CLOSED -> triggers LOCAL rig only.
                Press(kb.jKey, queueEventOnly: true);
                yield return null;
                Assert.AreEqual(1, local.TriggeredStartupCount);
                Assert.AreEqual(0, remote.TriggeredStartupCount);
                Assert.AreEqual(EnginePreviewState.Startup, local.ActiveEnginePreviewState);
                StringAssert.StartsWith("STARTUP", hud.CurrentPreviewStatus);
                Release(kb.jKey, queueEventOnly: true);
                yield return null;

                // Press K with F9 overlay CLOSED -> switches cleanly to Shutdown on LOCAL rig only.
                Press(kb.kKey, queueEventOnly: true);
                yield return null;
                Assert.AreEqual(1, local.TriggeredShutdownCount);
                Assert.AreEqual(0, remote.TriggeredShutdownCount);
                Assert.AreEqual(EnginePreviewState.Shutdown, local.ActiveEnginePreviewState);
                StringAssert.StartsWith("SHUTDOWN", hud.CurrentPreviewStatus);
                Release(kb.kKey, queueEventOnly: true);
                yield return null;
            }
            finally
            {
                for (int i = 0; i < priorHuds.Length; i++)
                {
                    if (priorHuds[i] != null) priorHuds[i].enabled = priorEnabled[i];
                }
                Object.Destroy(localGo);
                Object.Destroy(remoteGo);
                Object.Destroy(coordGo);
                Object.Destroy(profile);
            }
        }
    }
}
