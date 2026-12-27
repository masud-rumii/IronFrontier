using System.Collections;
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
    public sealed class AbramsVisualIntegrationPlayModeTests
    {
        [UnityTest]
        public IEnumerator TrackedAimTest_UsesRealisticAbramsRigAndDrivesTracksWheelsAndTurret()
        {
            SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(adapter.VisualRig, "TrackedAimTest must bind TrackedVehicleVisualRig.");
            Assert.IsNotNull(adapter.VisualRig.LodGroup);
            Assert.AreEqual(3, adapter.VisualRig.LodGroup.GetLODs().Length);
            Assert.That(adapter.VehicleProfile.footprintHalfWidthM, Is.EqualTo(2.00f).Within(0.001f));
            Assert.That(adapter.VehicleProfile.footprintHalfLengthM, Is.EqualTo(4.00f).Within(0.001f));
            Assert.That(adapter.TurretProfile.rearDeckMinElevationDeg, Is.EqualTo(1.0f).Within(0.001f));

            adapter.ResetToSpawn();
            float baseUvL = adapter.VisualRig.LeftTrackUvOffset;
            float baseWheelSpin = adapter.VisualRig.GetRoadWheelSpinDeg(0);
            var cmd = new TrackedAimDriveCommand(1u, 1.0f, 0f, false, true, 40f, 12f);
            for (int i = 0; i < 60; i++)
            {
                adapter.StepFixedExternal(in cmd);
            }
            yield return null;

            Assert.AreNotEqual(baseUvL, adapter.VisualRig.LeftTrackUvOffset, "Forward drive must scroll track UV.");
            Assert.AreNotEqual(baseWheelSpin, adapter.VisualRig.GetRoadWheelSpinDeg(0), "Forward drive must rotate road wheels.");
            Assert.Greater(adapter.VisualRig.TurretPivot.localEulerAngles.y, 10f);
        }

        [UnityTest]
        public IEnumerator TrackedNetworkTest_BindsAbramsPrefabWithVisualRigAndProfiles()
        {
            SceneManager.LoadScene("TrackedNetworkTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var nm = Object.FindAnyObjectByType<NetworkManager>();
            Assert.IsNotNull(nm);
            var prefab = nm.NetworkConfig.PlayerPrefab;
            Assert.IsNotNull(prefab);
            var auth = prefab.GetComponent<TrackedNetworkVehicleAuthority>();
            Assert.IsNotNull(auth);
            Assert.IsNotNull(auth.VisualRig);
            Assert.That(auth.VehicleProfile.footprintHalfWidthM, Is.EqualTo(2.00f).Within(0.001f));
            Assert.That(auth.VehicleProfile.footprintHalfLengthM, Is.EqualTo(4.00f).Within(0.001f));
            Assert.That(auth.TurretProfile.rearDeckMinElevationDeg, Is.EqualTo(1.0f).Within(0.001f));

            var session = Object.FindAnyObjectByType<TrackedNetworkSessionController>();
            if (session != null) session.ShutdownSession();
            yield return null;
        }

        [UnityTest]
        public IEnumerator VisualRig_PlayModeDestroy_AutomaticallyCleansUpClonedMaterials()
        {
            SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            Assert.IsNotNull(adapter?.VisualRig);
            var clone = Object.Instantiate(adapter.VisualRig.gameObject);
            var cloneRig = clone.GetComponent<TrackedVehicleVisualRig>();
            yield return null;
            Assert.Greater(cloneRig.RuntimeMaterialInstanceCount, 0);
            Material matRef = cloneRig.LeftTrackRenderers[0].sharedMaterial;
            Assert.IsTrue(matRef != null);

            Object.Destroy(clone);
            yield return null;
            yield return null;
            Assert.IsTrue(matRef == null, "OnDestroy must destroy runtime-cloned materials cleanly.");
        }

        [UnityTest]
        public IEnumerator TrackedAimTest_AbramsTracksArePhysicallyGrounded_AcrossLodsAndMotion()
        {
            SceneManager.LoadScene("TrackedAimTest", LoadSceneMode.Single);
            yield return null;
            yield return null;

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var terrain = Terrain.activeTerrain;
            Assert.IsNotNull(adapter?.VisualRig);
            Assert.IsNotNull(terrain);

            adapter.ResetToSpawn();
            AssertAllTrackLodsGrounded(adapter, terrain, "StationarySpawn", 0.015f);

            // Forward motion on flat ConcreteRoad
            var fwd = new TrackedAimDriveCommand(1u, 1.0f, 0f, false, false, 0f, 0f);
            for (int i = 0; i < 90; i++) adapter.StepFixedExternal(in fwd);
            yield return null;
            AssertAllTrackLodsGrounded(adapter, terrain, "ForwardDrive", 0.03f);

            // Neutral turn in place
            adapter.ResetToSpawn();
            var turn = new TrackedAimDriveCommand(2u, 0f, 1.0f, false, false, 0f, 0f);
            for (int i = 0; i < 60; i++) adapter.StepFixedExternal(in turn);
            yield return null;
            AssertAllTrackLodsGrounded(adapter, terrain, "NeutralTurn", 0.02f);

            // Reverse motion
            var rev = new TrackedAimDriveCommand(3u, -1.0f, 0f, false, false, 0f, 0f);
            for (int i = 0; i < 60; i++) adapter.StepFixedExternal(in rev);
            yield return null;
            AssertAllTrackLodsGrounded(adapter, terrain, "ReverseDrive", 0.03f);

            // Respawn / reset returns strictly to equilibrium flush ground contact
            adapter.ResetToSpawn();
            yield return null;
            AssertAllTrackLodsGrounded(adapter, terrain, "AfterRespawn", 0.015f);

            // Live handling preset toggle A/B/C works without restarting or shifting ground contact
            adapter.SetHandlingPreset(AbramsHandlingPreset.BaselineA);
            Assert.AreEqual(AbramsHandlingPreset.BaselineA, adapter.ActiveHandlingPreset);
            adapter.SetHandlingPreset(AbramsHandlingPreset.AgileC);
            Assert.AreEqual(AbramsHandlingPreset.AgileC, adapter.ActiveHandlingPreset);
            adapter.SetHandlingPreset(AbramsHandlingPreset.BalancedB);
            Assert.AreEqual(AbramsHandlingPreset.BalancedB, adapter.ActiveHandlingPreset);
            AssertAllTrackLodsGrounded(adapter, terrain, "AfterPresetSwitch", 0.015f);
        }

        private static void AssertAllTrackLodsGrounded(TrackedArticulatedVehicleAdapter adapter, Terrain terrain, string phase, float tolM)
        {
            float groundY = terrain.SampleHeight(adapter.transform.position) + terrain.transform.position.y;
            Assert.IsNotNull(adapter.VisualRig.ModelOffset, $"{phase}: ModelOffset must be assigned.");
            foreach (Renderer r in adapter.VisualRig.LeftTrackRenderers)
            {
                if (r == null) continue;
                float minY = ComputeWorldMinYFromMesh(r);
                Assert.That(minY, Is.EqualTo(groundY).Within(tolM), $"{phase}: Left track '{r.name}' minY={minY:F4} vs groundY={groundY:F4}.");
            }
            foreach (Renderer r in adapter.VisualRig.RightTrackRenderers)
            {
                if (r == null) continue;
                float minY = ComputeWorldMinYFromMesh(r);
                Assert.That(minY, Is.EqualTo(groundY).Within(tolM), $"{phase}: Right track '{r.name}' minY={minY:F4} vs groundY={groundY:F4}.");
            }
        }

        private static float ComputeWorldMinYFromMesh(Renderer r)
        {
            var mf = r.GetComponent<MeshFilter>();
            Assert.IsNotNull(mf?.sharedMesh);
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
