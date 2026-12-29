using System.Collections;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class IF011CombatNetworkPlayModeTests
    {
        [UnityTest]
        public IEnumerator CombatNetworkTest_HasSingleMinimalDynamicHudZeroLegacyClutterAndVehicleHitbox()
        {
            var op = SceneManager.LoadSceneAsync("CombatNetworkTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            // Exactly ONE active local CombatNetworkHud; ZERO active legacy aiming/debug HUDs.
            var combatHuds = Object.FindObjectsByType<CombatNetworkHud>(FindObjectsInactive.Exclude);
            var legacyAims = Object.FindObjectsByType<TrackedAimHud>(FindObjectsInactive.Exclude);
            var legacyNets = Object.FindObjectsByType<TrackedNetworkStatusHud>(FindObjectsInactive.Exclude);
            Assert.AreEqual(1, combatHuds.Length, "CombatNetworkTest must have exactly 1 active CombatNetworkHud.");
            Assert.AreEqual(0, legacyAims.Length, "Legacy TrackedAimHud must be inactive so no duplicate reticle renders.");
            Assert.AreEqual(0, legacyNets.Length, "Legacy TrackedNetworkStatusHud must be inactive so no debug panel obscures Player HP.");
            Assert.IsFalse(combatHuds[0].IsF9DiagnosticsOpen, "F9 diagnostics must be hidden by default.");

            // Verify CombatNetworkSessionController is wired in scene (prefab CombatHitbox verified deterministically in EditMode).
            var sess = Object.FindAnyObjectByType<CombatNetworkSessionController>();
            Assert.IsNotNull(sess, "CombatNetworkTest must include CombatNetworkSessionController.");

            // Exactly 1 AudioListener and 1 active Camera in scene (zero duplicate listener/camera contention).
            var listeners = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
            var cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude);
            Assert.AreEqual(1, listeners.Length, "CombatNetworkTest must have exactly 1 active AudioListener.");
            Assert.AreEqual(1, cameras.Length, "CombatNetworkTest must have exactly 1 active Camera.");

            // Shared convergence config must match offline CombatTest exactly.
            var aimCam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            Assert.IsNotNull(aimCam);
            Assert.IsTrue(aimCam.UseAimPointConvergence, "CombatNetworkTest must enable aim-point convergence matching offline CombatTest.");
            Assert.AreEqual(1.2f, aimCam.MinConvergenceDistanceM, 0.01f);

            // UnityCombatWorldProbe must resolve enemy vehicle entity IDs and ignore shooter self-hitbox.
            var tankA = new GameObject("TestTankA");
            tankA.layer = 10;
            tankA.transform.position = new Vector3(0f, 1.35f, 0f);
            var colA = tankA.AddComponent<BoxCollider>();
            colA.size = new Vector3(3.9f, 2.7f, 7.8f);

            var tankB = new GameObject("TestTankB");
            tankB.layer = 10;
            tankB.transform.position = new Vector3(0f, 1.35f, 20f);
            var colB = tankB.AddComponent<BoxCollider>();
            colB.size = new Vector3(3.9f, 2.7f, 7.8f);

            Physics.SyncTransforms();
            var probe = new UnityCombatWorldProbe(1 << 10, null, c => c == colA ? 1000UL : (c == colB ? 1001UL : 0UL));

            // Self-hitbox is ignored; ray from inside TankA hits TankB with TargetId = 1001!
            Assert.IsTrue(probe.SweepSegment(new Vector3(0f, 1.35f, 0f), new Vector3(0f, 1.35f, 30f), 1000UL, out CombatWorldHit hit));
            Assert.AreEqual(CombatHitKind.Vehicle, hit.HitKind);
            Assert.AreEqual(1001UL, hit.TargetId, "Probe must return resolved enemy Vehicle entity ID, never 0.");

            // Point-blank barrel clearance ignores enemy vehicle (resolves hit immediately instead of blocking).
            Assert.IsFalse(probe.CheckBarrelClearance(new Vector3(0f, 1.35f, 15f), new Vector3(0f, 1.35f, 21f), 1000UL, out _));

            // Reverse shot (TankB -> TankA) resolves TargetId = 1000!
            Assert.IsTrue(probe.SweepSegment(new Vector3(0f, 1.35f, 20f), new Vector3(0f, 1.35f, -5f), 1001UL, out CombatWorldHit revHit));
            Assert.AreEqual(CombatHitKind.Vehicle, revHit.HitKind);
            Assert.AreEqual(1000UL, revHit.TargetId);

            Object.Destroy(tankA);
            Object.Destroy(tankB);

            // Replicated target snapshot applies faithfully and resets cleanly (silent baseline vs damage).
            var tgt = Object.FindAnyObjectByType<TrainingTargetPractice>();
            Assert.IsNotNull(tgt);
            tgt.ApplyAuthoritativeSnapshot(250, 500, EntityHealthStatus.Alive, silent: true);
            Assert.AreEqual(250, tgt.CurrentHealth);
            Assert.IsFalse(tgt.IsFlashing, "Silent baseline sync must not trigger hit flash.");
            tgt.ApplyAuthoritativeSnapshot(0, 500, EntityHealthStatus.Neutralized, silent: false);
            Assert.IsTrue(tgt.IsNeutralized);
            tgt.ApplyAuthoritativeSnapshot(500, 500, EntityHealthStatus.Alive, silent: true);
            Assert.AreEqual(500, tgt.CurrentHealth);
            Assert.IsFalse(tgt.IsNeutralized);

            // Cosmetic projectile terminates immediately on confirmed hit and clears completely on reset.
            var pool = Object.FindAnyObjectByType<ProjectileVisualPool>();
            Assert.IsNotNull(pool);
            pool.Initialize(64);
            var sim = new ProjectileSimulator(64, 0.35f);
            Assert.IsTrue(sim.TrySpawn(1000UL, new Vector3(0f, 1.5f, 0f), new Vector3(0f, 0f, 100f), 3f, 220f, out uint pId));
            pool.SyncFromSimulator(sim, 0.016f);
            Assert.AreEqual(1, sim.ActiveCount);
            Assert.AreEqual(1, pool.ActiveVisualCount);
            Assert.IsTrue(sim.TryTerminateAtPoint(pId, new Vector3(0f, 1.5f, 18f)));
            Assert.AreEqual(0, sim.ActiveCount, "Confirmed hit must immediately retire cosmetic projectile.");
            pool.SyncFromSimulator(sim, 0.0f);
            Assert.AreEqual(0, pool.ActiveVisualCount, "Tracer visual must deactivate immediately on confirmed hit.");
            // Duplicate/late termination is a safe no-op.
            Assert.IsFalse(sim.TryTerminateAtPoint(pId, new Vector3(0f, 1.5f, 20f)));
            // Unique composite projectile keys across shooters.
            Assert.AreNotEqual(
                CombatNetworkSessionController.MakeProjectileKey(1000u, 7u),
                CombatNetworkSessionController.MakeProjectileKey(1001u, 7u));
            // Pool ClearAll removes any active markers & tracers on reset/teardown.
            pool.ShowImpactMarker(new Vector3(0f, 1.5f, 18f), true);
            pool.SyncFromSimulator(sim, 0.016f);
            Assert.AreEqual(1, pool.ActiveImpactMarkerCount);
            pool.ClearAll();
            Assert.AreEqual(0, pool.ActiveVisualCount);
            Assert.AreEqual(0, pool.ActiveImpactMarkerCount);

            // Valid practice target collider must not trigger close-range environmental obstruction warning.
            var tgtCol = tgt.GetComponentInChildren<Collider>();
            Assert.IsTrue(sess.IsNonObstructingCombatCollider(tgtCol), "Valid practice target must not trigger BLOCKED reticle.");

            // Stage B: neutralized engine audio & exhaust lifecycle + restoration.
            var audioGo = new GameObject("TestAudioRig");
            var audioRig = audioGo.AddComponent<TrackedVehicleAudioRig>();
            Assert.IsTrue(audioRig.IsEnginePowered);
            audioRig.SetEnginePowered(false);
            Assert.IsFalse(audioRig.IsEnginePowered);
            audioRig.SetEnginePowered(true);
            Assert.IsTrue(audioRig.IsEnginePowered);
            Object.Destroy(audioGo);

            var vfxGo = new GameObject("TestVfxRig");
            var vfxRig = vfxGo.AddComponent<TrackedVehicleVfxRig>();
            Assert.IsTrue(vfxRig.IsEngineActive);
            vfxRig.SetEngineActive(false);
            Assert.IsFalse(vfxRig.IsEngineActive);
            Assert.AreEqual(0f, vfxRig.LastExhaustRate);
            vfxRig.SetEngineActive(true);
            Assert.IsTrue(vfxRig.IsEngineActive);
            Object.Destroy(vfxGo);

            // Stage B: anti-wallhack LOS check hides occluded vehicle health indicators (test above arena geometry at y=25).
            var testCamGo = new GameObject("TestObsCam");
            var testCam = testCamGo.AddComponent<Camera>();
            testCam.transform.position = new Vector3(0f, 25f, 0f);
            testCam.transform.LookAt(new Vector3(0f, 25f, 20f));
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.layer = 9;
            wall.transform.position = new Vector3(0f, 25f, 10f);
            wall.transform.localScale = new Vector3(6f, 4f, 1f);
            Physics.SyncTransforms();
            Assert.IsFalse(CombatNetworkHud.IsHealthTargetVisible(testCam, new Vector3(0f, 25f, 20f), 160f, 300f, out _),
                "Solid obstacle between camera and vehicle must hide health indicator.");
            wall.transform.position = new Vector3(50f, 25f, 10f);
            Physics.SyncTransforms();
            Assert.IsTrue(CombatNetworkHud.IsHealthTargetVisible(testCam, new Vector3(0f, 25f, 20f), 160f, 300f, out _),
                "Clear line of sight within range and reticle radius must reveal vehicle health.");
            Assert.IsFalse(CombatNetworkHud.IsHealthTargetVisible(testCam, new Vector3(0f, 25f, 200f), 160f, 300f, out _),
                "Vehicle beyond max visibility range must stay hidden.");

            // Overhead bar eligibility: every valid remote vehicle gets its own hull-anchored bar
            // (local player vehicle uses bottom-left HP bar instead; reticle bar is practice-target only).
            Assert.IsFalse(CombatNetworkHud.ShouldShowOverheadBar(0u, 1000u));
            Assert.IsFalse(CombatNetworkHud.ShouldShowOverheadBar(1000u, 1000u));
            Assert.IsTrue(CombatNetworkHud.ShouldShowOverheadBar(1001u, 1000u));
            Assert.IsTrue(CombatNetworkHud.ShouldShowOverheadBar(1002u, 1000u));

            Object.Destroy(wall);
            Object.Destroy(testCamGo);
        }
    }
}
