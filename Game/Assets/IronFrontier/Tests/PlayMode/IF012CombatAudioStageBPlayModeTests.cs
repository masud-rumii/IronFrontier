using System.Collections;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class IF012CombatAudioStageBPlayModeTests
    {
        [UnityTest]
        public IEnumerator CombatAudioBank_LoadsAll5ApprovedClipsWithin4MiBTotalBudget()
        {
            var coordGo = new GameObject("BudgetCoord_StageB");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var audGo = new GameObject("CombatAudio_StageB");
            var aud = audGo.AddComponent<CombatAudioCoordinator>();
            aud.Configure(null, coord);
            aud.Initialize();
            yield return null;

            Assert.IsTrue(aud.HasAllApprovedClipsLoaded, "All 5 approved IF-012 Stage B combat clips must load from CombatAudioBank.");
            long combatBytes = aud.EstimatedLoadedClipPcmBytes;
            const long existingAbramsRuntimeBytes = 1601608L; // IF-ASSET-002 measured runtime bytes (1.527 MiB)
            const long fourMiB = 4L * 1024L * 1024L;
            Assert.Less(combatBytes, 600_000L, $"Combat clips PCM estimate too large: {combatBytes}B");
            Assert.Less(existingAbramsRuntimeBytes + combatBytes, fourMiB,
                $"Cumulative audio memory exceeds 4 MiB target: {(existingAbramsRuntimeBytes + combatBytes) / 1048576f:F3} MiB");

            // Duplicate suppression for fire & impact events
            Assert.IsTrue(aud.PlayFire(42UL, 7u, Vector3.zero, isLocal: true));
            Assert.IsFalse(aud.PlayFire(42UL, 7u, Vector3.zero, isLocal: true), "Duplicate fire audio event must be suppressed.");
            Assert.IsTrue(aud.PlayImpact(42UL, 11u, Vector3.forward * 20f, CombatHitKind.Vehicle));
            Assert.IsFalse(aud.PlayImpact(42UL, 11u, Vector3.forward * 20f, CombatHitKind.Vehicle), "Duplicate impact audio event must be suppressed.");
            Assert.AreEqual(2, aud.DuplicateEventsSuppressed);

            // Clean stop clears active voices & dedupe ring so post-reset eventId plays again
            aud.StopAll();
            yield return null;
            Assert.AreEqual(0, aud.ActiveVoiceCount);
            Assert.IsTrue(aud.PlayFire(42UL, 7u, Vector3.zero, isLocal: true));

            // Pause & mute lifecycle guards
            coord.SetUserPaused(true);
            Assert.IsFalse(aud.PlayFire(42UL, 8u, Vector3.zero, isLocal: true), "Paused state must block combat audio.");
            coord.SetUserPaused(false);
            coord.SetHasFocusForTest(false);
            Assert.IsFalse(aud.PlayFire(42UL, 9u, Vector3.zero, isLocal: true), "Unfocused muted state must block combat audio.");
            coord.SetHasFocusForTest(true);

            // Engine startup audio non-regression check
            var engProfile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            Assert.AreEqual(0.18f, engProfile.startupVolume, 0.001f, "Startup audio must remain at reduced 0.18 gain.");
            Object.DestroyImmediate(engProfile);

            Object.Destroy(audGo);
            Object.Destroy(coordGo);
            yield return null;
        }
    }
}
