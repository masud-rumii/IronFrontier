using System;
using System.IO;
using IronFrontier.Core;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IronFrontier.Tests.EditMode
{
    /// <summary>
    /// IF-014 CP5 targeted regressions covering:
    ///   - All 16 supplied English crew voice recordings wired in CrewVoiceBank (Bangla cleanly deferred).
    ///   - Non-repeating per-outcome variant alternation, stale-generation rejection, TargetDestroyed
    ///     precedence over HitDamage, and unconfirmed miss suppression.
    ///   - Redesigned CombatVfxPool initialization, dedupe, and clean reset.
    ///   - OperationMonsoon scene routing while preserving CombatTest no-arg default launch.
    ///   - OperationMonsoon scene exclusions (zero Banyan/Kapok mushroom canopy instances).
    /// </summary>
    public sealed class IF014Checkpoint5EditModeTests
    {
        [Test]
        public void CrewVoiceBank_HasAll16EnglishClipsAndDeferredEmptyBangla()
        {
            var bank = AssetDatabase.LoadAssetAtPath<CrewVoiceBank>("Assets/IronFrontier/Resources/CrewVoiceBank.asset");
            Assert.IsNotNull(bank, "CrewVoiceBank.asset must exist at Resources/CrewVoiceBank.asset.");
            Assert.AreEqual(16, bank.englishClips.CountTotalClips(), "Expected exactly 16 integrated English crew voice clips.");
            Assert.IsTrue(bank.englishClips.HasAllCoreOutcomes(2), "Every one of the 8 core outcomes must have 2 English clip variants.");
            Assert.AreEqual(0, bank.banglaClips.CountTotalClips(), "Bangla bank must stay empty until fluent licensed recordings are approved.");

            foreach (CrewVoiceOutcome oc in Enum.GetValues(typeof(CrewVoiceOutcome)))
            {
                AudioClip[] arr = bank.englishClips.GetArray(oc);
                Assert.AreEqual(2, arr.Length);
                Assert.IsNotNull(arr[0]);
                Assert.IsNotNull(arr[1]);
                Assert.AreNotEqual(arr[0].name, arr[1].name, $"Variants for {oc} must be distinct.");
                Assert.Greater(arr[0].length, 0.4f);
                Assert.Greater(arr[1].length, 0.4f);
                Assert.AreEqual(1, arr[0].channels, "Crew voice clip must be mono.");
            }
        }

        [Test]
        public void CrewVoiceLogic_AlternatesVariants_RejectsStale_AndTargetDestroyedPrecedence()
        {
            var logic = new CrewVoiceLogic();

            // Two-variant alternation must never repeat consecutively, and rejected events must NOT consume a variant.
            int p1 = logic.PeekNextVariant(CrewVoiceOutcome.ReloadReady, 2, 0);
            Assert.AreEqual(CrewVoiceDecision.Play,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.ReloadReady, 100UL, 1u, 1u, true, 1.0), 1.0));
            logic.CommitVariant(CrewVoiceOutcome.ReloadReady, p1);
            int pRejected = logic.PeekNextVariant(CrewVoiceOutcome.ReloadReady, 2, 0);
            Assert.AreNotEqual(p1, pRejected);
            // Cooldown reject MUST NOT call CommitVariant, so next accepted call uses pRejected (NOT p1)!
            Assert.AreEqual(CrewVoiceDecision.RejectedCooldown,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.ReloadReady, 100UL, 1u, 2u, true, 2.5), 1.0));
            int p2 = logic.PeekNextVariant(CrewVoiceOutcome.ReloadReady, 2, 0);
            Assert.AreEqual(pRejected, p2, "Rejected cooldown event must not flip next variant selection.");
            Assert.AreEqual(CrewVoiceDecision.Play,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.ReloadReady, 100UL, 1u, 3u, true, 12.0), 1.0));
            logic.CommitVariant(CrewVoiceOutcome.ReloadReady, p2);
            Assert.AreNotEqual(p1, p2);

            // TargetDestroyed accepted on gen 2, then older gen 1 rejected as stale.
            Assert.AreEqual(CrewVoiceDecision.Play,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.TargetDestroyed, 100UL, 2u, 10u, true, 5.0), 1.5));
            Assert.AreEqual(CrewVoiceDecision.RejectedStale,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.PlayerDamaged, 100UL, 1u, 11u, true, 5.2), 1.0));

            // Redundant HitDamage suppressed while TargetDestroyed is active.
            Assert.AreEqual(CrewVoiceDecision.RejectedLowerPriority,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.HitDamage, 101UL, 0u, 12u, true, 5.3), 1.0));

            // Reset at t=10 rejects events timestamped prior to reset as stale.
            logic.Reset(resetTimeSeconds: 10.0);
            Assert.AreEqual(CrewVoiceDecision.RejectedStale,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.Respawned, 100UL, 3u, 13u, true, 9.5), 1.0));
            Assert.AreEqual(CrewVoiceDecision.Play,
                logic.TrySubmit(new CrewVoiceEvent(CrewVoiceOutcome.Respawned, 100UL, 3u, 14u, true, 10.1), 1.0));
        }

        [Test]
        public void BootstrapSceneTransition_RoutesOperationMonsoonFlags_PreservesCombatTestDefault()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<ReleaseStartupConfig>("Assets/IronFrontier/Resources/ReleaseStartupConfig.asset");
            Assert.IsNotNull(cfg);
            Assert.AreEqual("CombatTest", cfg.defaultGameplayScene, "No-arg default launch MUST remain CombatTest.");

            string[] flags = { "-ironfrontier-om-route", "-ironfrontier-om-showcase", "-ironfrontier-om-bench10", "-ironfrontier-om-audition" };
            foreach (string flag in flags)
            {
                string resolved = BootstrapSceneTransition.ResolveStartupScene(
                    "EnvironmentTest",
                    cfg.defaultGameplayScene,
                    new[] { "-ironfrontier-scene", "OperationMonsoon", flag, "/tmp/om" },
                    out bool runInBg,
                    out _);
                Assert.AreEqual("OperationMonsoon", resolved, $"Failed routing for {flag}");
                Assert.IsTrue(runInBg, $"Expected runInBackground for {flag}");
            }
        }

        [Test]
        public void CombatVfxPool_RedesignedMuzzleAndImpacts_DedupeAndCleanReset()
        {
            var go = new GameObject("CP5_CombatVfxTest");
            try
            {
                var pool = go.AddComponent<CombatVfxPool>();
                pool.Initialize();
                Assert.GreaterOrEqual(pool.MuzzlePoolCapacity, 4);
                Assert.IsTrue(pool.PlayMuzzleShot(1000UL, 77u, Vector3.up * 2f, Vector3.forward));
                Assert.IsFalse(pool.PlayMuzzleShot(1000UL, 77u, Vector3.up * 2f, Vector3.forward), "Duplicate muzzle event must be suppressed.");
                Assert.IsTrue(pool.PlayImpact(1000UL, 78u, Vector3.forward * 20f, Vector3.up, CombatHitKind.Terrain));
                Assert.IsTrue(pool.PlayImpact(1000UL, 79u, Vector3.forward * 30f, Vector3.back, CombatHitKind.TrainingTarget));
                Assert.IsTrue(pool.PlayImpact(1000UL, 80u, Vector3.forward * 40f, Vector3.back, CombatHitKind.Environment));
                Assert.AreEqual(1, pool.DuplicateEventsSuppressed);

                pool.ClearAll();
                Assert.AreEqual(0, pool.ActiveMuzzleFlashes);
                Assert.AreEqual(0, pool.ActiveImpactFlashes);
                Assert.AreEqual(0, pool.ActiveParticleCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void OperationMonsoonScene_Registered_AndExcludesRepetitiveMushroomTrees()
        {
            const string scenePath = "Assets/IronFrontier/Scenes/OperationMonsoon.unity";
            Assert.IsTrue(File.Exists(scenePath), "OperationMonsoon.unity must exist.");

            bool inBuild = false;
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
            {
                if (s.path == scenePath && s.enabled) inBuild = true;
            }
            Assert.IsTrue(inBuild, "OperationMonsoon.unity must be enabled in EditorBuildSettings.");

            string yaml = File.ReadAllText(scenePath);
            Assert.IsFalse(yaml.Contains("PF_BanyanTree"), "OperationMonsoon must NOT use repetitive Banyan mushroom-canopy trees.");
            Assert.IsFalse(yaml.Contains("PF_KapokTree"), "OperationMonsoon must NOT use repetitive Kapok mushroom-canopy trees.");
            Assert.IsTrue(yaml.Contains("OperationMonsoonRouteRunner"), "OperationMonsoon must wire OperationMonsoonRouteRunner.");
            Assert.IsTrue(yaml.Contains("CrewVoiceCoordinator"), "OperationMonsoon must wire CrewVoiceCoordinator.");
            Assert.IsTrue(File.Exists("Assets/IronFrontier/Scenes/PurbachalProvingGround.unity"), "PurbachalProvingGround must remain preserved.");
        }
    }
}
