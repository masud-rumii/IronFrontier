using System.Collections;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    /// <summary>
    /// Focused regression tests for IF-013 final engineering corrections:
    ///   - FIX-013-01: Offline lifecycle parity (Active -> Destroyed -> Spectator Q/E -> Timed Respawn -> Active + F5 reset)
    ///   - FIX-013-02: Meaningful health consistency verification & deliberate desync detection
    ///   - FIX-013-03: Destruction VFX cleanup on disconnect/respawn (zero orphan flames/smoke/lights/dedupe)
    ///   - FIX-013-04: Respawn obstacle check excludes Terrain layer 8 (allows flat & sloped, blocks Environment layer 9)
    /// </summary>
    public sealed class IF013FinalCorrectionsPlayModeTests
    {
        [UnityTest]
        public IEnumerator Fix01301_OfflineLifecycle_DestructionSpectatorTimedRespawnAndReset()
        {
            var ctrlGo = new GameObject("CombatCtrl_FIX01301");
            var ctrl = ctrlGo.AddComponent<CombatTrainingController>();
            var poolGo = new GameObject("VisualPool_FIX01301");
            var pool = poolGo.AddComponent<ProjectileVisualPool>();
            ctrl.Configure(adapter: null, reader: null, pool: pool, practiceTargets: null);
            var policy = RespawnPolicy.CreateTrainingDefault();
            policy.respawnDelaySeconds = 1.0f;
            ctrl.SetRespawnPolicy(policy);

            var survA = new GameObject("SurvA");
            var survB = new GameObject("SurvB");
            ctrl.SetOfflineSpectatorVehicles(new[] { survA.transform, survB.transform });
            yield return null;

            Assert.AreEqual(VehicleLifecycleState.Active, ctrl.PlayerLifecycle.State);
            Assert.IsFalse(ctrl.IsOfflineSpectating);
            uint genBeforeDeath = ctrl.PlayerLifecycle.Generation;

            // Kill player offline -> enters Destroyed, disables controls, enters spectator mode.
            Assert.IsTrue(ctrl.SimulateExternalTestHitOnPlayer(ctrl.DamageConfig.vehicleMaxHealth));
            Assert.AreEqual(VehicleLifecycleState.Destroyed, ctrl.PlayerLifecycle.State);
            Assert.IsTrue(ctrl.PlayerLifecycle.IsControlDisabled);
            Assert.IsTrue(ctrl.IsOfflineSpectating);
            Assert.AreEqual(2000UL, ctrl.OfflineSpectateTargetId);

            // Q/E switching cycles cleanly between surviving vehicles.
            Assert.IsTrue(ctrl.CycleOfflineSpectatorTarget(1));
            Assert.AreEqual(2001UL, ctrl.OfflineSpectateTargetId);
            Assert.IsTrue(ctrl.CycleOfflineSpectatorTarget(1));
            Assert.AreEqual(2000UL, ctrl.OfflineSpectateTargetId);

            // Step fixed ticks past 1.0 s -> auto-respawn completes, restores HP/controls/exits spectator.
            for (int i = 0; i < 75; i++)
            {
                ctrl.StepFixedExternal(new CombatCommand((uint)(i + 1), false, false, true, false), 1f / 60f);
            }
            Assert.AreEqual(VehicleLifecycleState.Active, ctrl.PlayerLifecycle.State);
            Assert.AreEqual(ctrl.DamageConfig.vehicleMaxHealth, ctrl.PlayerHealth.CurrentHp);
            Assert.IsFalse(ctrl.PlayerLifecycle.IsControlDisabled);
            Assert.IsFalse(ctrl.IsOfflineSpectating);
            Assert.AreEqual(1, ctrl.OfflineRespawnCount);
            Assert.AreEqual(genBeforeDeath + 1u, ctrl.PlayerLifecycle.Generation);

            // Empty spectator pool fallback handles zero surviving vehicles cleanly.
            ctrl.SetOfflineSpectatorVehicles(new Transform[0]);
            Assert.IsTrue(ctrl.SimulateExternalTestHitOnPlayer(ctrl.DamageConfig.vehicleMaxHealth));
            Assert.IsTrue(ctrl.IsOfflineSpectating);
            Assert.AreEqual(0UL, ctrl.OfflineSpectateTargetId);
            Assert.AreEqual("NO SURVIVING VEHICLES", ctrl.GetOfflineSpectatedLabel());

            // F5 reset restores Active state & increments generation.
            ctrl.ResetTraining(resetVehicle: false);
            Assert.AreEqual(VehicleLifecycleState.Active, ctrl.PlayerLifecycle.State);
            Assert.IsFalse(ctrl.IsOfflineSpectating);
            Assert.AreEqual(ctrl.DamageConfig.vehicleMaxHealth, ctrl.PlayerHealth.CurrentHp);

            if (ctrl.DestructionVfxPool != null) Object.Destroy(ctrl.DestructionVfxPool.gameObject);
            if (ctrl.CombatVfxPool != null) Object.Destroy(ctrl.CombatVfxPool.gameObject);
            if (ctrl.CombatAudio != null) Object.Destroy(ctrl.CombatAudio.gameObject);
            Object.Destroy(survA);
            Object.Destroy(survB);
            Object.Destroy(poolGo);
            Object.Destroy(ctrlGo);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Fix01302_HealthConsistency_DetectsDeliberateDesyncAndIgnoresTransientLag()
        {
            var go = new GameObject("VehAuth_FIX01302");
            go.AddComponent<Unity.Netcode.NetworkObject>();
            go.AddComponent<TrackedNetworkVehicleAuthority>();
            var auth = go.AddComponent<CombatNetworkVehicleAuthority>();
            yield return null;

            // Reliable anchor establishes expected HP = 750.
            var relSnap = new VehicleHealthSnapshotNet
            {
                ServerTick = 10,
                EntityId = 1000,
                CurrentHp = 750,
                MaxHp = 1000,
                HealthStatus = (byte)EntityHealthStatus.Alive,
                Role = (byte)EntityCombatRole.Vehicle
            };
            auth.ApplySnapshotOnClient(in relSnap, isReliable: true, epoch: 0u);
            Assert.AreEqual(0, auth.HealthDesyncEvents);
            Assert.Greater(auth.HealthSamplesCompared, 0);

            // Transient unreliable lag (older/different HP) increments HealthTransientDelays, NOT desync.
            var unrelSnap = relSnap;
            unrelSnap.ServerTick = 12;
            unrelSnap.CurrentHp = 500;
            auth.ApplySnapshotOnClient(in unrelSnap, isReliable: false, epoch: 0u);
            Assert.AreEqual(0, auth.HealthDesyncEvents);
            Assert.Greater(auth.HealthTransientDelays, 0);

            // Deliberate persistent mismatch MUST be detected.
            auth.InjectHealthDesyncForTest(250);
            Assert.Greater(auth.HealthDesyncEvents, 0, "Deliberate health mismatch must increment HealthDesyncEvents.");

            Object.Destroy(go);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Fix01303_DestructionCleanup_RepeatedCyclesAndDisconnectReuseLeaveZeroOrphans()
        {
            var poolGo = new GameObject("DestrPool_FIX01303");
            var pool = poolGo.AddComponent<DestructionVfxPool>();
            pool.Initialize();
            yield return null;

            for (int cycle = 1; cycle <= 3; cycle++)
            {
                Assert.IsTrue(pool.PlayDestruction(1001UL, (uint)cycle, Vector3.forward * 12f));
                Assert.AreEqual(1, pool.ActiveSlotCount);
                // Simulate disconnect cleanup for entity 1001 -> must clear slot, lights, particles, and dedupe.
                pool.ClearForEntity(1001UL);
                yield return null;
                Assert.AreEqual(0, pool.ActiveSlotCount);
                Assert.AreEqual(0, pool.ActiveParticleCount);
                Assert.AreEqual(0, pool.ActiveDynamicLightCount);
            }

            // Reusing same (entityId, eventId) after disconnect cleanup must work without stale suppression.
            Assert.IsTrue(pool.PlayDestruction(1001UL, 1u, Vector3.forward * 12f));
            pool.ClearAll();
            yield return null;
            Assert.AreEqual(0, pool.ActiveSlotCount);

            Object.Destroy(poolGo);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Fix01304_RespawnObstacleMask_IgnoresTerrainLayer8AndBlocksEnvironmentLayer9()
        {
            var terrainBox = GameObject.CreatePrimitive(PrimitiveType.Cube);
            terrainBox.layer = 8; // Terrain
            terrainBox.transform.position = new Vector3(200f, 0.25f, 200f);
            terrainBox.transform.localScale = new Vector3(20f, 1.0f, 20f);

            var envWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            envWall.layer = 9; // Environment obstacle
            envWall.transform.position = new Vector3(260f, 1.5f, 200f);
            envWall.transform.localScale = new Vector3(4f, 3f, 4f);

            Physics.SyncTransforms();
            yield return null;

            Vector3 half = new Vector3(1.9f, 1.3f, 3.8f);
            int fullMask = (1 << 8) | (1 << 9) | (1 << 10);

            // Terrain layer 8 alone MUST NOT block respawn even if raw mask passed layer 8.
            Assert.IsTrue(TrackedNetworkSessionController.IsRespawnEnvironmentBoxClear(new Vector3(200f, 0.75f, 200f), 0f, half, fullMask),
                "Valid flat/sloped Terrain layer 8 must never cause false spawn rejection.");

            // Solid Environment obstacle on layer 9 MUST block respawn.
            Assert.IsFalse(TrackedNetworkSessionController.IsRespawnEnvironmentBoxClear(new Vector3(260f, 0.0f, 200f), 0f, half, fullMask),
                "Solid Environment obstacle layer 9 must block respawn.");

            // Clear ground after moving obstacle away MUST pass again.
            envWall.transform.position = new Vector3(320f, 1.5f, 200f);
            Physics.SyncTransforms();
            Assert.IsTrue(TrackedNetworkSessionController.IsRespawnEnvironmentBoxClear(new Vector3(260f, 0.0f, 200f), 0f, half, fullMask));

            Object.Destroy(terrainBox);
            Object.Destroy(envWall);
            yield return null;
        }
    }
}
