using IronFrontier.Core;
using IronFrontier.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF014FoundationEditModeTests
    {
        [Test]
        public void ReleaseStartupConfig_PreservesCombatTestDefaultLaunch()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<ReleaseStartupConfig>(
                "Assets/IronFrontier/Resources/ReleaseStartupConfig.asset");
            Assert.IsNotNull(cfg, "ReleaseStartupConfig.asset must exist.");
            Assert.AreEqual("CombatTest", cfg.defaultGameplayScene,
                "IF-014 Checkpoint 1 must preserve ordinary no-argument launch into CombatTest.");
        }

        [Test]
        public void BootstrapSceneTransition_ResolvesExplicitPurbachalAndRouteFlag()
        {
            string scene = BootstrapSceneTransition.ResolveStartupScene(
                legacyFallbackScene: "EnvironmentTest",
                releaseDefaultScene: "CombatTest",
                commandLineArgs: new[] { "IronFrontier", "-ironfrontier-scene", "PurbachalProvingGround", "-ironfrontier-pg-route", "/tmp/pg" },
                shouldRunInBackground: out bool runInBg,
                hasExplicitResolutionArgs: out _);

            Assert.AreEqual("PurbachalProvingGround", scene);
            Assert.IsTrue(runInBg, "-ironfrontier-pg-route must enable runInBackground for automated capture.");
        }

        [Test]
        public void DevAudioMixCapture_StopsCleanlyWithoutFrames()
        {
            var go = new GameObject("DevAudioMixCaptureTest");
            try
            {
                var cap = go.AddComponent<DevAudioMixCapture>();
                bool flushed = cap.StopAndFlush(out float peak, out float rms, out int clips, out double dur);
                Assert.IsFalse(flushed, "StopAndFlush with no captured frames should report false safely.");
                Assert.AreEqual(0, clips);
                Assert.AreEqual(0.0, dur, 1e-6);
                Assert.Less(peak, -90f);
                Assert.Less(rms, -90f);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
