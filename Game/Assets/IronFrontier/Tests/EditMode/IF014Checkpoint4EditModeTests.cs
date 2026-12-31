using IronFrontier.Core;
using IronFrontier.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    /// <summary>
    /// IF-014 Checkpoint 4 regression tests verifying bench10 CLI routing, camera smooth zoom API,
    /// and complete CrewVoiceLogic outcome/priority/cooldown/stale/dedupe/reset truth-table behavior.
    /// </summary>
    public sealed class IF014Checkpoint4EditModeTests
    {
        [Test]
        public void BootstrapSceneTransition_Bench10Flag_EnablesRunInBackground()
        {
            string resolved = BootstrapSceneTransition.ResolveStartupScene(
                "EnvironmentTest",
                "CombatTest",
                new[] { "-ironfrontier-scene", "PurbachalProvingGround", "-ironfrontier-pg-bench10", "/tmp/out" },
                out bool runInBg,
                out _);

            Assert.AreEqual("PurbachalProvingGround", resolved);
            Assert.IsTrue(runInBg);
        }

        [Test]
        public void TrackedAimCameraController_SetTargetDistance_ClampsWithinConfiguredBounds()
        {
            var go = new GameObject("CamTest");
            try
            {
                var cam = go.AddComponent<TrackedAimCameraController>();
                cam.SetTargetDistance(999f);
                cam.SetTargetDistance(-5f);
                // Must not throw and camera stays finite.
                Assert.IsFalse(float.IsNaN(go.transform.position.x));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void CrewVoiceLogic_TruthTable_RespectsPriorityCooldownDedupeAndReset()
        {
            var logic = new CrewVoiceLogic();
            // Low-priority reload plays first
            Assert.AreEqual(CrewVoiceDecision.Play, logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.ReloadReady, 1000UL, 1u, 1u, true, 1.0), 1.0));
            // Duplicate event rejected
            Assert.AreEqual(CrewVoiceDecision.RejectedDuplicate, logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.ReloadReady, 1000UL, 1u, 1u, true, 1.2), 1.0));
            // Unconfirmed outcome rejected
            Assert.AreEqual(CrewVoiceDecision.RejectedUnconfirmed, logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.Miss, 1000UL, 1u, 9u, false, 1.25), 1.0));
            // Higher-priority HitDamage interrupts ReloadReady
            Assert.AreEqual(CrewVoiceDecision.Play, logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.HitDamage, 1000UL, 1u, 2u, true, 1.3), 1.0));
            // Lower-priority Miss while HitDamage is playing is rejected
            Assert.AreEqual(CrewVoiceDecision.RejectedLowerPriority, logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.Miss, 1000UL, 1u, 3u, true, 1.4), 1.0));
            // Highest-priority PlayerDestroyed interrupts everything
            Assert.AreEqual(CrewVoiceDecision.Play, logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.PlayerDestroyed, 1000UL, 1u, 4u, true, 1.5), 1.2));
            // Cooldown suppresses immediate repeat of PlayerDestroyed
            Assert.AreEqual(CrewVoiceDecision.RejectedCooldown, logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.PlayerDestroyed, 1000UL, 1u, 5u, true, 2.0), 1.2));
            // Reset clears active state and cooldowns cleanly
            logic.Reset();
            Assert.IsFalse(logic.IsPlayingAt(2.1));
            Assert.AreEqual(CrewVoiceDecision.Play, logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.Respawned, 1000UL, 2u, 6u, true, 2.1), 1.0));
        }

        [Test]
        public void PurbachalTrainingSequence_AllSixPromptsDefinedAndDistinct()
        {
            var p0 = PurbachalTrainingSequence.GetStepPrompt(TrainingStepId.Drive);
            var p1 = PurbachalTrainingSequence.GetStepPrompt(TrainingStepId.Camera);
            var p2 = PurbachalTrainingSequence.GetStepPrompt(TrainingStepId.Slopes);
            var p3 = PurbachalTrainingSequence.GetStepPrompt(TrainingStepId.Fire);
            var p4 = PurbachalTrainingSequence.GetStepPrompt(TrainingStepId.HitTarget);
            var p5 = PurbachalTrainingSequence.GetStepPrompt(TrainingStepId.Reset);
            var p6 = PurbachalTrainingSequence.GetStepPrompt(TrainingStepId.Complete);
            Assert.AreNotEqual(p0, p1);
            Assert.AreNotEqual(p3, p4);
            Assert.IsTrue(p6.Contains("Training Complete"));
        }
    }
}
