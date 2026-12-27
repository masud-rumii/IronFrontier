using System.Collections;
using System.Collections.Generic;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    /// <summary>
    /// Comprehensive IF-008 obstacle-contact recovery & Agile (C) terrain regression tests
    /// exercising real Unity PhysX BoxColliders, UnityTrackedEnvironmentProbe, VehicleCollisionSolver,
    /// TrackedAimTest, and TrackedNetworkTest (covers all 12 required scenarios).
    /// </summary>
    public sealed class AbramsObstacleContactPlayModeTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();
        private const int EnvLayer = 9;
        private const int GroundLayer = 8;

        [TearDown]
        public void Cleanup()
        {
            for (int i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null) Object.Destroy(_created[i]);
            }
            _created.Clear();
        }

        private GameObject CreateBox(string name, Vector3 pos, Vector3 size, int layer, float yaw = 0f, SurfaceType? surf = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = layer;
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = size;
            if (surf.HasValue) go.AddComponent<TrackedSurfaceTag>().SetSurfaceType(surf.Value);
            _created.Add(go);
            return go;
        }

        private (TrackedArticulatedVehicleSimulator sim, UnityTrackedEnvironmentProbe probe) CreateRigSim(AbramsHandlingPreset preset = AbramsHandlingPreset.AgileC)
        {
            var probe = new UnityTrackedEnvironmentProbe((1 << GroundLayer) | (1 << EnvLayer), 1 << EnvLayer, null, null);
            var sim = new TrackedArticulatedVehicleSimulator(TrackedVehicleProfile.CreateAbramsProfile(preset), TurretAimProfile.CreateAbramsProfile(), probe);
            return (sim, probe);
        }

        private static bool IsStrictlyPenetrating(UnityTrackedEnvironmentProbe probe, TrackedVehicleProfile prof, Vector3 hullPos, float yaw, out float depth)
        {
            var cfg = prof.ToFootprintConfig();
            Vector3 gBase = new Vector3(hullPos.x, hullPos.y - (prof.RestRayLengthM - prof.staticSagTargetM), hullPos.z);
            return probe.TryEvaluateStaticContact(gBase, yaw, VehicleCollisionSolver.GetCollisionHalfExtents(cfg), cfg.collisionHeight, out depth, out _);
        }

        [UnityTest]
        public IEnumerator WallAndCorners_01_02_03_04_05_EscapeCleanlyWithoutDeadlock()
        {
            CreateBox("Ground", new Vector3(0f, -0.5f, 0f), new Vector3(120f, 1f, 120f), GroundLayer, 0f, SurfaceType.ConcreteRoad);
            CreateBox("Block", new Vector3(0f, 2f, 8f), new Vector3(4f, 4f, 2f), EnvLayer);
            yield return new WaitForFixedUpdate();
            Physics.SyncTransforms();

            var (sim, probe) = CreateRigSim();
            const float dt = 1f / 60f;
            uint seq = 1;

            // 1. Head-on wall contact -> reverse
            sim.ResetState(new Vector3(0f, 0f, 1.5f), 0f, true);
            for (int i = 0; i < 120; i++) sim.Step(new TrackedAimDriveCommand(seq++, 1f, 0f, false, false, 0f, 0f), dt, 1, null);
            Vector3 impactHeadOn = sim.Vehicle.Position;
            Assert.IsFalse(IsStrictlyPenetrating(probe, sim.VehicleProfile, impactHeadOn, sim.Vehicle.YawDegrees, out _), "Head-on impact must not penetrate.");
            for (int i = 0; i < 90; i++) sim.Step(new TrackedAimDriveCommand(seq++, -1f, 0f, false, false, 0f, 0f), dt, 1, null);
            Assert.Less(sim.Vehicle.Position.z, impactHeadOn.z - 1.5f, "1. Head-on reverse must escape cleanly.");

            // 2a. Front-left corner contact with steering scrape -> reverse & combined S+A / S+D
            sim.ResetState(new Vector3(-3.0f, 0f, 1.8f), 18f, true);
            for (int i = 0; i < 120; i++) sim.Step(new TrackedAimDriveCommand(seq++, 1f, 0.65f, false, false, 0f, 0f), dt, 1, null);
            Vector3 impactFL = sim.Vehicle.Position;
            float yawFL = sim.Vehicle.YawDegrees;
            for (int i = 0; i < 60; i++) sim.Step(new TrackedAimDriveCommand(seq++, -1f, 0f, false, false, 0f, 0f), dt, 1, null);
            Assert.Greater(Vector3.Distance(impactFL, sim.Vehicle.Position), 1.0f, "2a. Front-left corner reverse must escape.");

            // 2b. Front-right corner contact -> reverse
            sim.ResetState(new Vector3(3.0f, 0f, 1.8f), -18f, true);
            for (int i = 0; i < 120; i++) sim.Step(new TrackedAimDriveCommand(seq++, 1f, -0.65f, false, false, 0f, 0f), dt, 1, null);
            Vector3 impactFR = sim.Vehicle.Position;
            for (int i = 0; i < 60; i++) sim.Step(new TrackedAimDriveCommand(seq++, -1f, 0f, false, false, 0f, 0f), dt, 1, null);
            Assert.Greater(Vector3.Distance(impactFR, sim.Vehicle.Position), 1.0f, "2b. Front-right corner reverse must escape.");

            // 3. Rear-corner contact -> forward movement
            sim.ResetState(new Vector3(-2.8f, 0f, 13.8f), 18f, true);
            for (int i = 0; i < 120; i++) sim.Step(new TrackedAimDriveCommand(seq++, -1f, 0.4f, false, false, 0f, 0f), dt, 1, null);
            Vector3 impactRear = sim.Vehicle.Position;
            float yawRear = sim.Vehicle.YawDegrees;
            bool blkRear = sim.CurrentState.Vehicle.BlockedThisTick;
            for (int i = 0; i < 90; i++) sim.Step(new TrackedAimDriveCommand(seq++, 1f, 0f, false, false, 0f, 0f), dt, 1, null);
            Assert.Greater(Vector3.Distance(impactRear, sim.Vehicle.Position), 1.5f,
                $"3. Rear-corner forward must escape (impact={impactRear:F3}, yaw={yawRear:F1}, blk={blkRear}, end={sim.Vehicle.Position:F3}, endBlk={sim.CurrentState.Vehicle.BlockedThisTick}).");

            // 4 & 5. Turning away + combined reverse & steer (S+A and S+D) from corner contact
            foreach (float steer in new[] { -1f, 1f })
            {
                sim.Vehicle.SetHullPoseDirectForTest(impactFL, yawFL, 0f, 0f);
                sim.Vehicle.SetLinearVelocityDirectForTest(0f, 0f, 0f);
                for (int i = 0; i < 60; i++) sim.Step(new TrackedAimDriveCommand(seq++, -1f, steer, false, false, 0f, 0f), dt, 1, null);
                Assert.Greater(Vector3.Distance(impactFL, sim.Vehicle.Position), 0.8f, $"5. Combined reverse+steer ({steer}) must escape corner.");
            }
            sim.Vehicle.SetHullPoseDirectForTest(impactFL, yawFL, 0f, 0f);
            sim.Vehicle.SetLinearVelocityDirectForTest(0f, 0f, 0f);
            for (int i = 0; i < 60; i++) sim.Step(new TrackedAimDriveCommand(seq++, 0f, -1f, false, false, 0f, 0f), dt, 1, null);
            float turnedLeft = Mathf.Abs(Mathf.DeltaAngle(yawFL, sim.Vehicle.YawDegrees));
            sim.Vehicle.SetHullPoseDirectForTest(impactFL, yawFL, 0f, 0f);
            sim.Vehicle.SetLinearVelocityDirectForTest(0f, 0f, 0f);
            for (int i = 0; i < 60; i++) sim.Step(new TrackedAimDriveCommand(seq++, 0f, 1f, false, false, 0f, 0f), dt, 1, null);
            float turnedRight = Mathf.Abs(Mathf.DeltaAngle(yawFL, sim.Vehicle.YawDegrees));
            Assert.Greater(Mathf.Max(turnedLeft, turnedRight), 5f, "4. Turning away from obstacle corner must succeed.");
        }

        [UnityTest]
        public IEnumerator WallSlide_PenetrationRecovery_HighSpeedNoTunnel_AndRepeatedCycles_06_07_10_12()
        {
            CreateBox("Ground", new Vector3(0f, -0.5f, 0f), new Vector3(160f, 1f, 160f), GroundLayer, 0f, SurfaceType.ConcreteRoad);
            CreateBox("ThinWall", new Vector3(0f, 2f, 20f), new Vector3(20f, 4f, 0.5f), EnvLayer);
            CreateBox("SideWall", new Vector3(5.0f, 2f, -20f), new Vector3(1f, 4f, 40f), EnvLayer);
            yield return new WaitForFixedUpdate();
            Physics.SyncTransforms();

            var (sim, probe) = CreateRigSim();
            const float dt = 1f / 60f;
            uint seq = 1;

            // 6. Safe movement parallel to a wall (side clearance flush/near skin)
            sim.ResetState(new Vector3(2.49f, 0f, -30f), 0f, true);
            for (int i = 0; i < 120; i++) sim.Step(new TrackedAimDriveCommand(seq++, 1f, 0f, false, false, 0f, 0f), dt, 1, null);
            Assert.Greater(sim.Vehicle.Position.z, -24f, "6. Parallel drive alongside wall must glide cleanly.");
            Assert.IsFalse(IsStrictlyPenetrating(probe, sim.VehicleProfile, sim.Vehicle.Position, sim.Vehicle.YawDegrees, out _));

            // 7. Small initial numerical penetration (0.025m inside ThinWall) -> bounded recovery & escape, zero teleport
            Vector3 pinched = new Vector3(0f, 0.557f, 15.855f); // halfLen-skin=3.92 -> front=19.775 vs wall front=19.75 => 0.025m overlap
            sim.Vehicle.SetHullPoseDirectForTest(pinched, 0f, 0f, 0f);
            sim.Vehicle.SetLinearVelocityDirectForTest(0f, 0f, 0f);
            Assert.IsTrue(IsStrictlyPenetrating(probe, sim.VehicleProfile, pinched, 0f, out float startD));
            Assert.That(startD, Is.GreaterThan(0.005f).And.LessThan(0.05f));
            sim.Step(new TrackedAimDriveCommand(seq++, 0f, 0f, false, false, 0f, 0f), dt, 1, null);
            float stepMove = Vector3.Distance(pinched, sim.Vehicle.Position);
            Assert.LessOrEqual(stepMove, 0.05f, "7. Bounded recovery must never teleport.");
            for (int i = 0; i < 60; i++) sim.Step(new TrackedAimDriveCommand(seq++, -1f, 0f, false, false, 0f, 0f), dt, 1, null);
            Assert.Less(sim.Vehicle.Position.z, pinched.z - 1.5f, "7. Must reverse cleanly out of minor penetration.");
            Assert.IsFalse(IsStrictlyPenetrating(probe, sim.VehicleProfile, sim.Vehicle.Position, sim.Vehicle.YawDegrees, out _));

            // 10. High-speed contact against 0.5m thin wall (no tunnelling!)
            sim.ResetState(new Vector3(0f, 0f, -15f), 0f, true);
            sim.Vehicle.SetLinearVelocityDirectForTest(12.5f); // 45 km/h
            for (int i = 0; i < 240; i++) sim.Step(new TrackedAimDriveCommand(seq++, 1f, 0f, false, false, 0f, 0f), dt, 1, null);
            Assert.Less(sim.Vehicle.Position.z, 19.75f, "10. Tank must NEVER tunnel through 0.5m wall at 45 km/h.");
            Assert.IsFalse(IsStrictlyPenetrating(probe, sim.VehicleProfile, sim.Vehicle.Position, sim.Vehicle.YawDegrees, out _));

            // 12. Repeated real wall-contact & escape cycles (10 cycles!)
            for (int c = 0; c < 10; c++)
            {
                bool hitWall = false;
                for (int i = 0; i < 300; i++)
                {
                    var s = sim.Step(new TrackedAimDriveCommand(seq++, 1f, (c % 2 == 0 ? 0.08f : -0.08f), false, false, 0f, 0f), dt, 1, null);
                    if (s.Vehicle.BlockedThisTick) { hitWall = true; break; }
                }
                Assert.IsTrue(hitWall, $"12. Cycle {c} did not reach wall.");
                Assert.Less(sim.Vehicle.Position.z, 19.75f, $"12. Cycle {c} penetrated wall.");
                Vector3 contactPos = sim.Vehicle.Position;
                for (int i = 0; i < 90; i++) sim.Step(new TrackedAimDriveCommand(seq++, -1f, 0f, false, false, 0f, 0f), dt, 1, null);
                Assert.Greater(Vector3.Distance(contactPos, sim.Vehicle.Position), 1.5f, $"12. Cycle {c} stuck on reverse.");
                Assert.IsFalse(IsStrictlyPenetrating(probe, sim.VehicleProfile, sim.Vehicle.Position, sim.Vehicle.YawDegrees, out _));
            }
        }

        [UnityTest]
        public IEnumerator TwoAndThreeVehicleContact_AndMultiplayerRecovery_08_09_11()
        {
            CreateBox("Ground", new Vector3(0f, -0.5f, 0f), new Vector3(120f, 1f, 120f), GroundLayer, 0f, SurfaceType.ConcreteRoad);
            CreateBox("CenterBlock", new Vector3(0f, 2f, 8f), new Vector3(3.5f, 4f, 2f), EnvLayer);
            yield return new WaitForFixedUpdate();
            Physics.SyncTransforms();

            var (s1, _) = CreateRigSim();
            var (s2, _) = CreateRigSim();
            var (s3, _) = CreateRigSim();
            s1.ResetState(new Vector3(-5f, 0f, 0f), 90f, true);
            s2.ResetState(new Vector3(5f, 0f, 0f), 270f, true);
            s3.ResetState(new Vector3(0f, 0f, -10f), 0f, true);

            const float dt = 1f / 60f;
            var fps = new List<VehicleFootprint>(3);
            uint seq = 1;
            float maxOv = 0f;
            // 8 & 9. Converge all 3 Abrams tanks -> zero overlap -> reverse & escape cleanly
            for (int tick = 0; tick < 240; tick++)
            {
                fps.Clear();
                fps.Add(s1.GetFootprint(1)); fps.Add(s2.GetFootprint(2)); fps.Add(s3.GetFootprint(3));
                float thr = tick < 150 ? 1f : -1f;
                s1.Step(new TrackedAimDriveCommand(seq++, thr, 0f, false, false, 90f, 0f), dt, 1, fps); fps[0] = s1.GetFootprint(1);
                s2.Step(new TrackedAimDriveCommand(seq++, thr, 0f, false, false, 270f, 0f), dt, 2, fps); fps[1] = s2.GetFootprint(2);
                s3.Step(new TrackedAimDriveCommand(seq++, thr, 0f, false, false, 0f, 0f), dt, 3, fps); fps[2] = s3.GetFootprint(3);
                for (int a = 0; a < 3; a++)
                for (int b = a + 1; b < 3; b++)
                    if (VehicleFootprintCollision.TryComputeOverlap(fps[a], fps[b], 0f, out float ov, out _) && ov > maxOv) maxOv = ov;
            }
            Assert.LessOrEqual(maxOv, 0.001f, $"8/9. Max 3-vehicle overlap exceeded tolerance: {maxOv:F5}m");
            Assert.Less(s1.Vehicle.Position.x, -4.2f, "8/9. Vehicle 1 failed to reverse free.");
            Assert.Greater(s2.Vehicle.Position.x, 4.2f, "8/9. Vehicle 2 failed to reverse free.");

            // 11. TrackedAimTest + TrackedNetworkTest AgileC default & corner contact recovery
            SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            Assert.AreEqual(AbramsHandlingPreset.AgileC, adapter.ActiveHandlingPreset, "Default Abrams preset must be AgileC.");
            adapter.Simulator.ResetState(new Vector3(5.6f, 0f, -168.5f), 0f, true);
            for (int i = 0; i < 180; i++)
            {
                var c = new TrackedAimDriveCommand(seq++, 1f, 0.7f, false, false, 0f, 0f);
                adapter.StepFixedExternal(in c);
            }
            Vector3 cornerHit = adapter.CurrentState.Position;
            for (int i = 0; i < 60; i++)
            {
                var c = new TrackedAimDriveCommand(seq++, -1f, 0f, false, false, 0f, 0f);
                adapter.StepFixedExternal(in c);
            }
            Assert.Greater(Vector3.Distance(cornerHit, adapter.CurrentState.Position), 1.0f, "11. Real TrackedAimTest AimReferenceBlock_Close corner reverse must recover.");

            SceneManager.LoadScene("TrackedNetworkTest", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var nm = Object.FindAnyObjectByType<NetworkManager>();
            var netAuth = nm.NetworkConfig.PlayerPrefab.GetComponent<TrackedNetworkVehicleAuthority>();
            var agile = TrackedVehicleProfile.CreateAbramsProfile(AbramsHandlingPreset.AgileC);
            Assert.That(netAuth.VehicleProfile.movingSteerYawDamping, Is.EqualTo(agile.movingSteerYawDamping).Within(0.0001f));
            Assert.That(netAuth.VehicleProfile.maxTurnRateDegPerSec, Is.EqualTo(agile.maxTurnRateDegPerSec).Within(0.0001f));
            var sess = Object.FindAnyObjectByType<TrackedNetworkSessionController>();
            if (sess != null) sess.ShutdownSession();
            yield return null;
        }

        [UnityTest]
        public IEnumerator AgileC_OnConcreteGrassSlopesAndUnevenTerrain_StaysStable()
        {
            SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
            yield return null;
            yield return null;
            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            Assert.AreEqual(AbramsHandlingPreset.AgileC, adapter.ActiveHandlingPreset);
            uint seq = 1;
            Vector3[] starts = {
                new Vector3(0f, 0f, -180f),   // concrete road
                new Vector3(26f, 0f, -140f),  // grass
                new Vector3(-30f, 0f, -145f), // uneven bumps
                new Vector3(22f, 0f, -20f),   // uphill slope ramp
            };
            foreach (Vector3 st in starts)
            {
                adapter.Simulator.ResetState(st, 0f, true);
                for (int i = 0; i < 150; i++)
                {
                    float steer = i < 90 ? 0f : 0.6f;
                    var cmd = new TrackedAimDriveCommand(seq++, 0.9f, steer, false, false, 0f, 0f);
                    var snap = adapter.StepFixedExternal(in cmd);
                    Assert.IsTrue(snap.IsValid, $"Invalid state starting at {st} tick {i}.");
                }
                Assert.Greater(Vector3.Distance(st, adapter.CurrentState.Position), 2.5f, $"AgileC failed to progress from {st}.");
            }
        }
    }
}
