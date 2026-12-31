using System.IO;
using IronFrontier.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF014Checkpoint2EditModeTests
    {
        [Test]
        public void DesignCFiringAudio_IntegratedAndV024BaselinePreserved()
        {
            var bank = AssetDatabase.LoadAssetAtPath<CombatAudioBank>("Assets/IronFrontier/Resources/CombatAudioBank.asset");
            Assert.IsNotNull(bank, "CombatAudioBank.asset missing.");
            Assert.IsNotNull(bank.fireMain, "CombatAudioBank.fireMain must be assigned.");
            Assert.AreEqual("combat_fire_design_c", bank.fireMain.name, "Active firing clip must be approved Design C.");
            Assert.IsTrue(File.Exists("Assets/IronFrontier/Audio/Combat/combat_fire_main.wav"),
                "Original v0.24 combat_fire_main.wav must be preserved as historical comparison asset.");
        }

        [Test]
        public void AudioSettingsModel_BusesAreIndependentAndClampSafely()
        {
            var s = new AudioSettingsModel();
            s.SetMasterVolume(0.8f);
            s.SetVehicleVolume(0.3f);
            s.SetCombatVolume(1.5f);
            s.SetCrewVoiceVolume(-0.2f);
            s.SetMuted(true);
            s.SetCameraShakeMode(CameraShakeMode.Reduced);
            s.SetCrewLanguage(CrewVoiceLanguage.Bangla);

            Assert.AreEqual(0.8f, s.masterVolume, 1e-4f);
            Assert.AreEqual(0.3f, s.vehicleVolume, 1e-4f);
            Assert.AreEqual(1.0f, s.combatVolume, 1e-4f);
            Assert.AreEqual(0.0f, s.crewVoiceVolume, 1e-4f);
            Assert.IsTrue(s.muted);
            Assert.AreEqual(0.40f, s.GetCameraShakeMultiplier(), 1e-4f);
            Assert.AreEqual(CrewVoiceLanguage.Bangla, s.crewLanguage);

            // Modifying one bus must never change unrelated buses.
            s.SetVehicleVolume(0.95f);
            Assert.AreEqual(0.8f, s.masterVolume, 1e-4f);
            Assert.AreEqual(1.0f, s.combatVolume, 1e-4f);
            Assert.AreEqual(0.0f, s.crewVoiceVolume, 1e-4f);
        }

        [Test]
        public void CrewVoiceLogic_TruthTable_Dedupe_Cooldown_Priority_AndReset()
        {
            var logic = new CrewVoiceLogic();

            // Unconfirmed / ambiguous event MUST be rejected.
            Assert.AreEqual(CrewVoiceDecision.RejectedUnconfirmed,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.Miss, 1000UL, 0u, 1u, false, 1.0)));

            // Confirmed hit plays.
            Assert.AreEqual(CrewVoiceDecision.Play,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.HitDamage, 2UL, 0u, 10u, true, 2.0), 1.0));

            // Exact duplicate rejected.
            Assert.AreEqual(CrewVoiceDecision.RejectedDuplicate,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.HitDamage, 2UL, 0u, 10u, true, 5.0), 1.0));

            // Cooldown rejected.
            Assert.AreEqual(CrewVoiceDecision.RejectedCooldown,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.HitDamage, 2UL, 0u, 11u, true, 2.3), 1.0));

            // Lower priority reload ready rejected while HitDamage plays.
            Assert.AreEqual(CrewVoiceDecision.RejectedLowerPriority,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.ReloadReady, 1000UL, 0u, 12u, true, 2.4), 0.8));

            // Higher priority TargetDestroyed interrupts HitDamage immediately.
            Assert.AreEqual(CrewVoiceDecision.Play,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.TargetDestroyed, 2UL, 0u, 13u, true, 2.5), 1.2));
            Assert.AreEqual(1, logic.InterruptedCount);
            Assert.AreEqual(CrewVoiceOutcome.TargetDestroyed, logic.ActiveOutcome);

            // Reset clears active state, cooldowns, and dedupe.
            logic.Reset();
            Assert.IsFalse(logic.IsPlayingAt(2.6));
            Assert.AreEqual(CrewVoiceDecision.Play,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.HitDamage, 2UL, 0u, 10u, true, 2.6), 1.0));
        }

        [Test]
        public void CameraShakeMode_RespectsOffAndReducedWithoutAlteringDesiredAim()
        {
            var go = new GameObject("CamShakeTest");
            try
            {
                var cam = go.AddComponent<TrackedAimCameraController>();
                cam.SetDesiredAimDirect(42f, -3f);
                float yawBefore = cam.DesiredAimYawDeg;
                float pitchBefore = cam.DesiredAimPitchDeg;

                cam.SetShakeMode(CameraShakeMode.Off);
                cam.AddFiringCameraKick(1.0f, 0.25f, 0.3f);
                Assert.AreEqual(0f, cam.CurrentCameraKickPitchDeg, 1e-4f);
                Assert.AreEqual(yawBefore, cam.DesiredAimYawDeg, 1e-4f);
                Assert.AreEqual(pitchBefore, cam.DesiredAimPitchDeg, 1e-4f);

                cam.SetShakeMode(CameraShakeMode.Reduced);
                cam.AddFiringCameraKick(1.0f, 0.20f, 0.3f);
                Assert.AreEqual(CameraShakeMode.Reduced, cam.ShakeMode);
                Assert.AreEqual(yawBefore, cam.DesiredAimYawDeg, 1e-4f);
                Assert.AreEqual(pitchBefore, cam.DesiredAimPitchDeg, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void PurbachalTrainingSequence_ProvidesClearPromptsForAllSteps()
        {
            foreach (TrainingStepId step in System.Enum.GetValues(typeof(TrainingStepId)))
            {
                string prompt = PurbachalTrainingSequence.GetStepPrompt(step);
                Assert.IsFalse(string.IsNullOrWhiteSpace(prompt), $"Prompt empty for {step}");
            }
        }
    }
}
