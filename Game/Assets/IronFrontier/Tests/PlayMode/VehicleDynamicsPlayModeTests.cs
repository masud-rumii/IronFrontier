using System.Collections;
using System.Collections.Generic;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class VehicleDynamicsPlayModeTests
    {
        private const string SceneName = "VehicleDynamicsTest";

        [UnityTest]
        public IEnumerator VehicleDynamicsTest_SceneWiring_HasSingleCameraListenerAndHud()
        {
            AsyncOperation op = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return op;
            yield return null;
            yield return null;

            Camera[] cams = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
            AudioListener[] listeners = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
            TrackedVehicleAdapter adapter = Object.FindAnyObjectByType<TrackedVehicleAdapter>();
            TrackedTelemetryHud hud = Object.FindAnyObjectByType<TrackedTelemetryHud>();
            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            ThirdPersonOrbitCamera orbit = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();

            Assert.That(cams.Length, Is.EqualTo(1));
            Assert.That(listeners.Length, Is.EqualTo(1));
            Assert.That(adapter, Is.Not.Null);
            Assert.That(adapter.Simulator, Is.Not.Null);
            Assert.That(hud, Is.Not.Null);
            Assert.That(terrain, Is.Not.Null);
            Assert.That(orbit, Is.Not.Null);
            Assert.That(adapter.CurrentState.GroundedWheelCount, Is.EqualTo(12));
        }

        [UnityTest]
        public IEnumerator VehicleDynamicsTest_TerrainLayerMapping_DetectsGravelEarthAndGrass()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;

            TrackedVehicleAdapter adapter = Object.FindAnyObjectByType<TrackedVehicleAdapter>();
            Assert.That(adapter, Is.Not.Null);
            UnityTrackedEnvironmentProbe probe = adapter.Probe;
            Assert.That(probe, Is.Not.Null);

            bool hitGravel = probe.TrySampleWheelGround(new Vector3(0f, 3f, -180f), Vector3.down, 10f, 0.5f, false, out _, out _, out _, out SurfaceType sGravel);
            bool hitEarth = probe.TrySampleWheelGround(new Vector3(-100f, 3f, 0f), Vector3.down, 10f, 0.5f, false, out _, out _, out _, out SurfaceType sEarth);
            bool hitGrass = probe.TrySampleWheelGround(new Vector3(-55f, 3f, -100f), Vector3.down, 10f, 0.5f, false, out _, out _, out _, out SurfaceType sGrass);

            Assert.That(hitGravel, Is.True);
            Assert.That(sGravel, Is.EqualTo(SurfaceType.ConcreteRoad));
            Assert.That(hitEarth, Is.True);
            Assert.That(sEarth, Is.EqualTo(SurfaceType.DryEarth));
            Assert.That(hitGrass, Is.True);
            Assert.That(sGrass, Is.EqualTo(SurfaceType.GrassSoft));
        }

        [UnityTest]
        public IEnumerator VehicleDynamicsTest_DriveBrakeResetPauseAndFocusLoss_WorkCleanly()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;

            TrackedVehicleAdapter adapter = Object.FindAnyObjectByType<TrackedVehicleAdapter>();
            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            adapter.ResetAtPose(new Vector3(0f, 0f, -180f), 0f);
            Vector3 startPos = adapter.CurrentState.Position;

            // Accelerate forward via external command.
            for (uint i = 1; i <= 120; i++)
            {
                adapter.StepFixedExternal(new TrackedVehicleCommand(i, 1f, 0f));
            }
            Assert.That(adapter.CurrentState.Position.z, Is.GreaterThan(startPos.z + 3f));
            Assert.That(adapter.CurrentState.ForwardSpeedMps, Is.GreaterThan(2f));

            // Service brake slows vehicle decisively.
            float speedBeforeBrake = adapter.CurrentState.ForwardSpeedMps;
            for (uint i = 121; i <= 180; i++)
            {
                adapter.StepFixedExternal(new TrackedVehicleCommand(i, 0f, 0f, serviceBrake: true));
            }
            Assert.That(adapter.CurrentState.ForwardSpeedMps, Is.LessThan(speedBeforeBrake * 0.4f));

            // Pause freezes simulation cleanly.
            adapter.SetExternalControl(false, TrackedVehicleCommand.Neutral(0));
            reader.SetPaused(true);
            Vector3 pausedPos = adapter.CurrentState.Position;
            for (int f = 0; f < 5; f++) yield return null;
            Assert.That(Vector3.Distance(adapter.CurrentState.Position, pausedPos), Is.LessThan(0.01f));
            reader.SetPaused(false);

            // Reset restores spawn pose, zero velocity, grounded suspension.
            adapter.ResetToSpawn();
            Assert.That(Vector3.Distance(adapter.CurrentState.Position, startPos), Is.LessThan(0.15f));
            Assert.That(adapter.CurrentState.ForwardSpeedMps, Is.EqualTo(0f));
            Assert.That(adapter.CurrentState.GroundedWheelCount, Is.EqualTo(12));
        }

        [UnityTest]
        public IEnumerator VehicleDynamicsTest_OneThreeAndTenVehicles_SpawnNonOverlappingAndTraverse()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;

            TrackedVehicleAdapter adapter = Object.FindAnyObjectByType<TrackedVehicleAdapter>();
            UnityTrackedEnvironmentProbe probe = adapter.Probe;
            TrackedVehicleProfile prof = adapter.Profile.Clone();

            foreach (int count in new[] { 1, 3, 10 })
            {
                var sims = new TrackedVehicleSimulator[count];
                var footprints = new List<VehicleFootprint>(count);
                for (int i = 0; i < count; i++)
                {
                    sims[i] = new TrackedVehicleSimulator(prof, probe);
                    float x = (i - (count - 1) * 0.5f) * 6.5f;
                    sims[i].ResetState(new Vector3(x, 0f, -150f), 0f, snapToStaticSag: true);
                    footprints.Add(sims[i].GetFootprint((ulong)(i + 1)));
                }

                // Verify initial non-overlap.
                for (int a = 0; a < count; a++)
                {
                    for (int b = a + 1; b < count; b++)
                    {
                        Assert.That(VehicleFootprintCollision.TryComputeOverlap(footprints[a], footprints[b], 0f, out _, out _), Is.False);
                    }
                }

                // Step 120 ticks (2 s).
                float dt = prof.FixedDeltaTime;
                for (uint t = 1; t <= 120; t++)
                {
                    for (int i = 0; i < count; i++)
                    {
                        sims[i].Step(new TrackedVehicleCommand(t, 0.8f, 0f), dt, (ulong)(i + 1), footprints);
                        footprints[i] = sims[i].GetFootprint((ulong)(i + 1));
                    }
                }

                for (int i = 0; i < count; i++)
                {
                    Assert.That(sims[i].Position.z, Is.GreaterThan(-148f), $"Vehicle {i}/{count} failed to traverse forward.");
                    Assert.That(sims[i].GroundedWheelCount, Is.EqualTo(12));
                }
            }
        }

        [UnityTest]
        public IEnumerator VehicleDynamicsTest_FocusLossCameraFollowAndObstacleContact_WorkCleanly()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;

            TrackedVehicleAdapter adapter = Object.FindAnyObjectByType<TrackedVehicleAdapter>();
            PlayerInputReader reader = Object.FindAnyObjectByType<PlayerInputReader>();
            ThirdPersonOrbitCamera orbit = Object.FindAnyObjectByType<ThirdPersonOrbitCamera>();

            // Camera stays paired with smoothed CameraTarget while moving across frames.
            adapter.ResetAtPose(new Vector3(0f, 0f, -180f), 0f);
            orbit.ResetView();
            Vector3 camStart = orbit.transform.position;
            adapter.SetExternalControl(true, new TrackedVehicleCommand(1, 1f, 0f));
            for (uint i = 1; i <= 90; i++)
            {
                adapter.StepFixedExternal(new TrackedVehicleCommand(i, 1f, 0f));
            }
            float waitUntil = Time.realtimeSinceStartup + 0.35f;
            while (Time.realtimeSinceStartup < waitUntil)
            {
                yield return null;
            }
            Assert.That(orbit.transform.position.z, Is.GreaterThan(camStart.z + 1f));

            // Focus loss clears active movement safely without runaway stepping.
            adapter.SetExternalControl(false, TrackedVehicleCommand.Neutral(0));
            reader.SendMessage("OnApplicationFocus", false);
            Vector3 lostPos = adapter.CurrentState.Position;
            for (int f = 0; f < 5; f++) yield return null;
            Assert.That(Vector3.Distance(adapter.CurrentState.Position, lostPos), Is.LessThan(0.01f));
            reader.SendMessage("OnApplicationFocus", true);

            // Static wall obstacle stops vehicle cleanly without tunneling.
            adapter.ResetAtPose(new Vector3(-50f, 0f, 52f), 0f);
            for (uint i = 1; i <= 240; i++)
            {
                adapter.StepFixedExternal(new TrackedVehicleCommand(i, 1f, 0f));
            }
            Assert.That(adapter.CurrentState.Position.z + adapter.Profile.footprintHalfLengthM, Is.LessThanOrEqualTo(59.15f),
                "Vehicle must stop flush against WallTarget (front face z = 59.0 m).");
        }

        [UnityTest]
        public IEnumerator VehicleDynamicsTest_ThinRoadsideRailingPosts_BlockAllApproachesAndKeepRingsDecorative()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;

            GameObject brakePost = GameObject.Find("BrakeMarker_0m");
            GameObject lanePost = GameObject.Find("LaneMarker_0");
            GameObject turnRing = GameObject.Find("TurnRing_5m");
            Assert.That(brakePost, Is.Not.Null);
            Assert.That(lanePost, Is.Not.Null);
            Assert.That(turnRing, Is.Not.Null);

            BoxCollider brakeCol = brakePost.GetComponent<BoxCollider>();
            BoxCollider laneCol = lanePost.GetComponent<BoxCollider>();
            Assert.That(brakeCol, Is.Not.Null.And.Property("isTrigger").False);
            Assert.That(laneCol, Is.Not.Null.And.Property("isTrigger").False);
            Assert.That(brakePost.layer, Is.EqualTo(9));
            Assert.That(lanePost.layer, Is.EqualTo(9));
            Assert.That(turnRing.GetComponentsInChildren<Collider>().Length, Is.EqualTo(0),
                "Flat TurnRing ground paint markers remain intentionally decorative.");

            TrackedVehicleAdapter adapter = Object.FindAnyObjectByType<TrackedVehicleAdapter>();
            float halfLen = adapter.Profile.footprintHalfLengthM;

            foreach (var post in new[] { (x: -11.2f, hw: 0.175f), (x: -13.0f, hw: 0.25f) })
            {
                float innerFaceX = post.x + post.hw;

                // Max forward speed (45 km/h) into thin post.
                adapter.ResetAtPose(new Vector3(innerFaceX + 8.0f, 0f, 0f), 270f);
                adapter.Simulator.SetLinearVelocityDirectForTest(12.5f);
                for (uint i = 1; i <= 120; i++) adapter.StepFixedExternal(new TrackedVehicleCommand(i, 1f, 0f));
                float frontX = adapter.CurrentState.Position.x - halfLen;
                Assert.That(frontX, Is.GreaterThanOrEqualTo(innerFaceX - 0.02f), $"Tunneled through post at x={post.x}.");
                Assert.That(Mathf.Abs(adapter.CurrentState.ForwardSpeedMps), Is.LessThan(0.15f), "Hidden velocity must not accumulate against post.");

                // Safe reverse escape works immediately.
                float xBeforeRev = adapter.CurrentState.Position.x;
                for (uint i = 200; i < 260; i++) adapter.StepFixedExternal(new TrackedVehicleCommand(i, -1f, 0f));
                Assert.That(adapter.CurrentState.Position.x, Is.GreaterThan(xBeforeRev + 0.5f));

                // Reverse into thin post.
                adapter.ResetAtPose(new Vector3(innerFaceX + 6.0f, 0f, 0f), 90f);
                adapter.Simulator.SetLinearVelocityDirectForTest(-5.0f);
                for (uint i = 300; i < 480; i++) adapter.StepFixedExternal(new TrackedVehicleCommand(i, -1f, 0f));
                float backX = adapter.CurrentState.Position.x - halfLen;
                Assert.That(backX, Is.GreaterThanOrEqualTo(innerFaceX - 0.02f), $"Reverse tunneled through post at x={post.x}.");

                // Turning into post corner: run 180 ticks (3.0 s) so neutral turn sweeps corner across post face.
                adapter.ResetAtPose(new Vector3(innerFaceX + 2.6f, 0f, 1.0f), 270f);
                bool anyTurnBlock = false;
                for (uint i = 500; i < 680; i++)
                {
                    TrackedVehicleStateSnapshot s = adapter.StepFixedExternal(new TrackedVehicleCommand(i, 0f, -1f));
                    if (s.BlockedThisTick) anyTurnBlock = true;
                }
                Assert.That(anyTurnBlock, Is.True, $"Turning near post at x={post.x} must detect corner contact (final yaw={adapter.CurrentState.YawDegrees:F1}).");
            }
        }

        [UnityTest]
        public IEnumerator VehicleDynamicsTest_PresentationInterpolationAndSingleWriter_WorkCleanly()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            yield return null;

            TrackedVehicleAdapter[] adapters = Object.FindObjectsByType<TrackedVehicleAdapter>(FindObjectsInactive.Exclude);
            ThirdPersonOrbitCamera[] orbits = Object.FindObjectsByType<ThirdPersonOrbitCamera>(FindObjectsInactive.Exclude);
            Assert.That(adapters.Length, Is.EqualTo(1));
            Assert.That(orbits.Length, Is.EqualTo(1));

            TrackedVehicleAdapter adapter = adapters[0];
            Assert.That(adapter.GetComponentsInChildren<Rigidbody>().Length, Is.EqualTo(0), "No competing Rigidbody writers allowed.");
            Assert.That(orbits[0].FollowSmoothTime, Is.LessThanOrEqualTo(0.05f), "Single lightweight follow filter expected.");

            adapter.ResetAtPose(new Vector3(0f, 0f, -180f), 0f);
            adapter.Simulator.SetLinearVelocityDirectForTest(12.5f);
            adapter.StepFixedExternal(new TrackedVehicleCommand(1, 1f, 0f));

            // Interpolate across 0.25, 0.50, 0.75, 1.00 between PreviousState and CurrentState.
            float zPrev = -999f;
            foreach (float alpha in new[] { 0.25f, 0.5f, 0.75f, 1.0f })
            {
                adapter.SyncPresentation(0.004f, immediate: false, alpha: alpha);
                float zCurr = adapter.transform.position.z;
                Assert.That(zCurr, Is.GreaterThan(zPrev), $"Interpolated pose must advance monotonically at alpha={alpha}.");
                Assert.That(Vector3.Distance(adapter.CameraTarget.position, adapter.transform.position + Vector3.up * 1.15f),
                    Is.LessThan(0.01f), "CameraTarget must track interpolated hull without stacked lag.");
                zPrev = zCurr;
            }
            Assert.That(adapter.transform.position.z, Is.EqualTo(adapter.CurrentState.Position.z).Within(0.001f));
        }
    }
}
