using System.Collections;
using IronFrontier.Input;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.UI;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class TrackedAimAndNetworkPlayModeTests
    {
        [UnityTest]
        public IEnumerator TrackedAimTest_LoadsWithSingleCameraListenerAndArticulatedHierarchy()
        {
            SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            Assert.AreEqual(1, Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude).Length);
            Assert.AreEqual(1, Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude).Length);

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var aimCam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            var hud = Object.FindAnyObjectByType<TrackedAimHud>();
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(aimCam);
            Assert.IsNotNull(hud);
            Assert.IsNotNull(adapter.TurretPivot);
            Assert.IsNotNull(adapter.BarrelPivot);
            Assert.IsNotNull(adapter.MuzzlePoint);

            // Verify mathematically + in live Transform hierarchy: positive barrel elevation lifts MuzzlePoint.y!
            adapter.ResetToSpawn();
            float baseMuzzleY = adapter.MuzzlePoint.position.y;
            var cmd = new IronFrontier.Simulation.TrackedAimDriveCommand(1u, 0f, 0f, true, true, 0f, 15f);
            for (int i = 0; i < 90; i++)
            {
                adapter.StepFixedExternal(in cmd);
            }
            yield return null;
            Assert.Greater(adapter.MuzzlePoint.position.y, baseMuzzleY + 0.4f,
                "Positive barrel elevation must physically lift MuzzlePoint in world +Y.");
        }

        [UnityTest]
        public IEnumerator TrackedAimCamera_FreeLookPreservesDesiredAimAndGunnerModeToggles()
        {
            SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var aimCam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            Assert.IsNotNull(aimCam);
            aimCam.SetExternalControl(true);
            aimCam.ResetView(20f, 5f);

            float savedYaw = aimCam.DesiredAimYawDeg;
            float savedPitch = aimCam.DesiredAimPitchDeg;
            aimCam.SetFreeLookState(true);
            aimCam.ApplyLookDelta(new Vector2(300f, 100f));
            Assert.IsTrue(aimCam.IsFreeLooking);
            Assert.AreEqual(savedYaw, aimCam.DesiredAimYawDeg, 0.01f, "Free-look must preserve desired aim yaw.");
            Assert.AreEqual(savedPitch, aimCam.DesiredAimPitchDeg, 0.01f, "Free-look must preserve desired aim pitch.");
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(aimCam.CameraYawDeg, savedYaw)), 10f);

            // Release RMB: starts smooth return toward preserved aim without snapping desired aim.
            aimCam.SetFreeLookState(false);
            Assert.IsTrue(aimCam.IsReturningFromFreeLook);
            Assert.AreEqual(savedYaw, aimCam.DesiredAimYawDeg, 0.01f);

            // Toggle Gunner mode smoothly.
            Assert.AreEqual(TrackedAimViewMode.ThirdPerson, aimCam.ViewMode);
            aimCam.ToggleViewMode();
            Assert.AreEqual(TrackedAimViewMode.Gunner, aimCam.ViewMode);

            // Close aim reference block obstruction check when aiming straight at (+8, 2, -162) from (0, 0, -180)
            adapter.ResetToSpawn();
            var aimBlock = new IronFrontier.Simulation.TrackedAimDriveCommand(2u, 0f, 0f, true, true, 24f, 4f);
            for (int i = 0; i < 80; i++) adapter.StepFixedExternal(in aimBlock);
            yield return null;
            Assert.IsTrue(adapter.BarrelObstructed, "Aiming toward AimReferenceBlock_Close (<25 m) should flag BarrelObstructed.");
        }

        [UnityTest]
        public IEnumerator TrackedNetworkTest_WiresIndex5Max3PlayersAndExhaustsSpawnsSafely()
        {
            SceneManager.LoadScene("TrackedNetworkTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            Assert.AreEqual(1, Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude).Length);
            Assert.AreEqual(1, Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude).Length);

            var nm = Object.FindAnyObjectByType<NetworkManager>();
            var session = Object.FindAnyObjectByType<TrackedNetworkSessionController>();
            Assert.IsNotNull(nm);
            Assert.IsNotNull(session);
            Assert.AreEqual(3, session.MaxPlayers);
            Assert.IsNotNull(nm.NetworkConfig.PlayerPrefab);
            Assert.IsNotNull(nm.NetworkConfig.PlayerPrefab.GetComponent<TrackedNetworkVehicleAuthority>());

            // Verify spawn exhaustion rejects safely when no clear spawn exists.
            session.SetSpawnConfiguration(new Vector3[0], new float[0]);
            Assert.IsFalse(session.TrySelectSafeSpawnPosition(out _, out _));

            // Shutdown check
            session.ShutdownSession();
            yield return null;
        }

        [UnityTest]
        public IEnumerator TrackedAimHud_CoherentExecutionOrderParallaxAndObstructionPrecedence()
        {
            // Verify frame ordering: Vehicle (-10) < Camera (100) < HUD (200) -> zero 1-frame reticle lag!
            var vehOrder = ((DefaultExecutionOrder)System.Attribute.GetCustomAttribute(typeof(TrackedArticulatedVehicleAdapter), typeof(DefaultExecutionOrder))).order;
            var netOrder = ((DefaultExecutionOrder)System.Attribute.GetCustomAttribute(typeof(TrackedNetworkVehicleAuthority), typeof(DefaultExecutionOrder))).order;
            var camOrder = ((DefaultExecutionOrder)System.Attribute.GetCustomAttribute(typeof(TrackedAimCameraController), typeof(DefaultExecutionOrder))).order;
            var hudOrder = ((DefaultExecutionOrder)System.Attribute.GetCustomAttribute(typeof(TrackedAimHud), typeof(DefaultExecutionOrder))).order;
            Assert.Less(vehOrder, camOrder);
            Assert.Less(netOrder, camOrder);
            Assert.Greater(hudOrder, camOrder);

            SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var aimCam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            var hud = Object.FindAnyObjectByType<TrackedAimHud>();
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(aimCam);
            Assert.IsNotNull(hud);
            aimCam.SetExternalControl(true);

            // A) Distant clear sky aim in Third-Person: aligned, unobstructed => GREEN + DIRECTION ALIGNED.
            adapter.ResetToSpawn();
            aimCam.ResetView(0f, 10f);
            var clearCmd = new IronFrontier.Simulation.TrackedAimDriveCommand(1u, 0f, 0f, true, true, 0f, 10f);
            for (int i = 0; i < 80; i++) adapter.StepFixedExternal(in clearCmd);
            yield return null;
            hud.RefreshNow();
            Assert.IsTrue(adapter.CurrentState.Turret.IsAligned);
            Assert.IsFalse(adapter.BarrelObstructed);
            Assert.AreEqual(TrackedReticleVisualStatus.DirectionAligned, hud.CurrentReticleStatus);
            Assert.AreEqual(TrackedAimHud.ReticleGreenColor, hud.CurrentReticleColor);
            StringAssert.Contains("DIRECTION ALIGNED", hud.CurrentStatusText);

            // B) Nearby AimReferenceBlock_Close (+8, 2, -162) from (0, 0, -180) in Third-Person:
            //    even when IsAligned == true, OBSTRUCTED => AMBER (never green!), and real parallax remains visible!
            aimCam.SetDesiredAimDirect(24f, 4f);
            var blockCmd = new IronFrontier.Simulation.TrackedAimDriveCommand(2u, 0f, 0f, true, true, 24f, 4f);
            for (int i = 0; i < 90; i++) adapter.StepFixedExternal(in blockCmd);
            yield return null;
            hud.RefreshNow();
            Assert.IsTrue(adapter.CurrentState.Turret.IsAligned, "Turret should be direction-aligned onto the block angle.");
            Assert.IsTrue(adapter.BarrelObstructed, "AimReferenceBlock_Close (<25 m) must trigger obstruction.");
            Assert.AreEqual(TrackedReticleVisualStatus.Warning, hud.CurrentReticleStatus);
            Assert.AreEqual(TrackedAimHud.ReticleAmberColor, hud.CurrentReticleColor);
            StringAssert.Contains("OBSTRUCTED", hud.CurrentStatusText);
            Assert.Greater(Vector2.Distance(hud.CurrentBarrelScreenPosition, hud.CurrentDesiredScreenPosition), 1.0f,
                "Nearby Third-Person aim must retain genuine camera-to-barrel parallax instead of artificially centering the barrel marker.");

            // C) Gunner mode on nearby block + while moving forward: still AMBER OBSTRUCTED and coherent.
            aimCam.SetViewMode(TrackedAimViewMode.Gunner);
            var moveCmd = new IronFrontier.Simulation.TrackedAimDriveCommand(3u, 0.35f, 0f, false, true, 24f, 4f);
            for (int i = 0; i < 30; i++) adapter.StepFixedExternal(in moveCmd);
            yield return null;
            yield return null;
            hud.RefreshNow();
            Assert.AreEqual(TrackedAimViewMode.Gunner, aimCam.ViewMode);
            Assert.IsTrue(adapter.BarrelObstructed);
            Assert.AreEqual(TrackedReticleVisualStatus.Warning, hud.CurrentReticleStatus);
            Assert.AreEqual(TrackedAimHud.ReticleAmberColor, hud.CurrentReticleColor);

            // D) Gunner mode distant clear aim: GREEN + DIRECTION ALIGNED; free-look keeps desired aim intact.
            aimCam.SetDesiredAimDirect(0f, 12f);
            var farCmd = new IronFrontier.Simulation.TrackedAimDriveCommand(4u, 0f, 0f, true, true, 0f, 12f);
            for (int i = 0; i < 90; i++) adapter.StepFixedExternal(in farCmd);
            yield return null;
            hud.RefreshNow();
            Assert.IsTrue(adapter.CurrentState.Turret.IsAligned);
            Assert.IsFalse(adapter.BarrelObstructed);
            Assert.AreEqual(TrackedReticleVisualStatus.DirectionAligned, hud.CurrentReticleStatus);
            Assert.AreEqual(TrackedAimHud.ReticleGreenColor, hud.CurrentReticleColor);

            float keptYaw = aimCam.DesiredAimYawDeg;
            aimCam.SetFreeLookState(true);
            aimCam.ApplyLookDelta(new Vector2(200f, 0f));
            yield return null;
            hud.RefreshNow();
            Assert.AreEqual(keptYaw, aimCam.DesiredAimYawDeg, 0.01f);
            aimCam.SetFreeLookState(false);
            Assert.IsTrue(aimCam.IsReturningFromFreeLook);
        }

        [UnityTest]
        public IEnumerator TrackedAimHud_ExternalNetworkProviderEnforcesAmberWhenObstructedAndGreenWhenClear()
        {
            SceneManager.LoadScene("TrackedNetworkTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var hud = Object.FindAnyObjectByType<TrackedAimHud>();
            var aimCam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            Assert.IsNotNull(hud);
            Assert.IsNotNull(aimCam);

            Vector3 farAhead = aimCam.transform.position + aimCam.transform.forward * 120f;
            var alignedTurret = new IronFrontier.Simulation.TurretAimState(0f, 0f, 0f, 0f, 0.05f, true, false, false, true);
            var vs = new IronFrontier.Simulation.TrackedVehicleStateSnapshot(1, 1, Vector3.zero, 0f, 0f, 0f, Vector3.zero, 0f, 0f, 0f, 0f, 0f, 0f, 0f, IronFrontier.Simulation.SurfaceType.ConcreteRoad, IronFrontier.Simulation.TrackedDriveMode.Coast, 12, false, false, false, 0f, 0f, default, true);
            var snap = new IronFrontier.Simulation.TrackedVehicleAimStateSnapshot(in vs, in alignedTurret);

            bool obs = true;
            hud.SetExternalProviders(aimCam, () => snap, () => (farAhead, obs, 12.4f));
            hud.RefreshNow();
            Assert.AreEqual(TrackedReticleVisualStatus.Warning, hud.CurrentReticleStatus);
            Assert.AreEqual(TrackedAimHud.ReticleAmberColor, hud.CurrentReticleColor);
            StringAssert.Contains("OBSTRUCTED", hud.CurrentStatusText);

            obs = false;
            hud.RefreshNow();
            Assert.AreEqual(TrackedReticleVisualStatus.DirectionAligned, hud.CurrentReticleStatus);
            Assert.AreEqual(TrackedAimHud.ReticleGreenColor, hud.CurrentReticleColor);
            StringAssert.Contains("DIRECTION ALIGNED", hud.CurrentStatusText);

            hud.ClearExternalProviders();
        }
    }
}
