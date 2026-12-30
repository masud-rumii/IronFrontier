using System.Collections.Generic;
using IronFrontier.Simulation;
using NUnit.Framework;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF013DestructionRespawnTests
    {
        [Test]
        public void Lifecycle_ZeroHealthToDestroyed_DedupeAndRespawnGenerationIncrement()
        {
            var policy = RespawnPolicy.CreateTrainingDefault();
            policy.respawnDelaySeconds = 5.0f;
            var sm = new VehicleLifecycleStateMachine(policy);
            Assert.AreEqual(VehicleLifecycleState.Active, sm.State);
            Assert.AreEqual(1u, sm.Generation);
            Assert.IsFalse(sm.IsControlDisabled);

            Assert.IsTrue(sm.OnZeroHealth(out bool destroyed, out uint evt1));
            Assert.IsTrue(destroyed);
            Assert.AreNotEqual(0u, evt1);
            Assert.AreEqual(VehicleLifecycleState.Destroyed, sm.State);
            Assert.IsTrue(sm.IsControlDisabled);

            // Duplicate zero-health call must NOT emit another destruction.
            Assert.IsFalse(sm.OnZeroHealth(out bool destroyed2, out uint evt2));
            Assert.IsFalse(destroyed2);
            Assert.AreEqual(0u, evt2);

            // Duplicate network destruction suppressed.
            Assert.IsFalse(sm.TryAcceptNetworkDestruction(sm.Generation, evt1));

            // Advance 5 s -> readyToRespawn.
            bool ready = false;
            for (int i = 0; i < 310; i++)
            {
                sm.Step(1f / 60f, out _, out _, out bool r);
                if (r) ready = true;
            }
            Assert.IsTrue(ready);
            Assert.AreEqual(VehicleLifecycleState.Respawning, sm.State);

            // Complete respawn bumps generation so stale pre-respawn event is rejected.
            uint oldGen = sm.Generation;
            sm.CompleteRespawn();
            Assert.AreEqual(VehicleLifecycleState.Active, sm.State);
            Assert.AreEqual(oldGen + 1u, sm.Generation);
            Assert.IsFalse(sm.IsControlDisabled);
            Assert.IsFalse(sm.TryAcceptNetworkDestruction(oldGen, evt1), "Stale pre-respawn event must be rejected.");
        }

        [Test]
        public void Lifecycle_EliminationPolicy_NeverRespawnsUntilForceReset()
        {
            var sm = new VehicleLifecycleStateMachine(RespawnPolicy.CreateEliminationDefault());
            Assert.IsTrue(sm.OnZeroHealth(out bool d, out _));
            Assert.IsTrue(d);

            for (int i = 0; i < 600; i++)
            {
                sm.Step(1f / 60f, out _, out _, out bool r);
                Assert.IsFalse(r, "Elimination policy must never auto-respawn.");
            }
            Assert.AreEqual(VehicleLifecycleState.Destroyed, sm.State);

            sm.ForceResetActive();
            Assert.AreEqual(VehicleLifecycleState.Active, sm.State);
            Assert.IsFalse(sm.IsControlDisabled);
        }

        [Test]
        public void Lifecycle_LateJoinSync_DoesNotReplayExpiredDestruction()
        {
            var sm = new VehicleLifecycleStateMachine(RespawnPolicy.CreateTrainingDefault());
            sm.ApplySynchronizedState(VehicleLifecycleState.Destroyed, generation: 3u, respawnRemainingSec: 2.0f, markDestructionAlreadyPlayed: true);
            Assert.AreEqual(VehicleLifecycleState.Destroyed, sm.State);
            Assert.AreEqual(3u, sm.Generation);
            Assert.IsTrue(sm.HasPlayedDestructionForGeneration);
            Assert.IsFalse(sm.TryAcceptNetworkDestruction(2u, 99u), "Older generation must be ignored.");
        }

        [Test]
        public void SpectatorEligibility_FfaTeamFilterDisconnectAndEmptyPool()
        {
            var list = new List<SpectatorCandidate>
            {
                new SpectatorCandidate(1000, 1, isAliveAndActive: false, isConnected: true),  // local dead
                new SpectatorCandidate(1001, 1, isAliveAndActive: true,  isConnected: true),  // teammate alive
                new SpectatorCandidate(1002, 2, isAliveAndActive: true,  isConnected: true),  // enemy alive
                new SpectatorCandidate(1003, 2, isAliveAndActive: true,  isConnected: false), // disconnected enemy
            };

            // FFA allows enemies, cycles cleanly, skips dead & disconnected.
            Assert.IsTrue(SpectatorEligibility.TrySelectTarget(list, 1000, 1, allowEnemies: true, 0, 0, out ulong t1));
            Assert.AreEqual(1001UL, t1);
            Assert.IsTrue(SpectatorEligibility.TrySelectTarget(list, 1000, 1, allowEnemies: true, t1, 1, out ulong t2));
            Assert.AreEqual(1002UL, t2);
            Assert.IsTrue(SpectatorEligibility.TrySelectTarget(list, 1000, 1, allowEnemies: true, t2, 1, out ulong t3));
            Assert.AreEqual(1001UL, t3);

            // Team-restricted future mode excludes enemy 1002.
            Assert.IsTrue(SpectatorEligibility.TrySelectTarget(list, 1000, 1, allowEnemies: false, 1001, 1, out ulong teamOnly));
            Assert.AreEqual(1001UL, teamOnly);

            // Empty / all dead returns false safely.
            var none = new List<SpectatorCandidate> { new SpectatorCandidate(1000, 1, false, true) };
            Assert.IsFalse(SpectatorEligibility.TrySelectTarget(none, 1000, 1, true, 1001, 0, out ulong emptyRes));
            Assert.AreEqual(0UL, emptyRes);
        }
    }
}
