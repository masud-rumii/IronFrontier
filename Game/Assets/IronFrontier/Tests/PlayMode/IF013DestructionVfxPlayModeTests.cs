using System.Collections;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class IF013DestructionVfxPlayModeTests
    {
        [UnityTest]
        public IEnumerator DestructionVfxPool_LoadsFlipbooksDeduplicatesCapsParticlesAndCleansUp()
        {
            var coordGo = new GameObject("Coord_IF013");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var poolGo = new GameObject("DestructionPool_IF013");
            var pool = poolGo.AddComponent<DestructionVfxPool>();
            pool.SetBudgetCoordinator(coord);
            pool.Initialize();
            yield return null;

            Assert.IsTrue(pool.HasFlipbookAssets, "Selective Mirza Beig explosion + smoke flipbooks must load from DestructionVfxAssets.");

            // Trigger destruction + duplicate suppression right near active camera (or origin if headless).
            Vector3 nearPos = Camera.main != null ? Camera.main.transform.position + Vector3.forward * 15f : Vector3.forward * 15f;
            Assert.IsTrue(pool.PlayDestruction(10UL, 1u, nearPos));
            Assert.IsFalse(pool.PlayDestruction(10UL, 1u, nearPos), "Duplicate destruction event must be suppressed.");
            Assert.AreEqual(1, pool.PlayedDestructionCount);
            Assert.AreEqual(1, pool.DuplicateEventsSuppressed);
            Assert.AreEqual(1, pool.ActiveSlotCount);

            // Simultaneous 4-vehicle destruction stays strictly bounded inside global 500 particle cap.
            for (ulong i = 20; i < 24; i++)
            {
                pool.PlayDestruction(i, (uint)i, nearPos + new Vector3((i - 20) * 10f, 0f, 8f));
            }
            yield return null;
            Assert.LessOrEqual(pool.ActiveSlotCount, DestructionVfxPool.MaxSimultaneousSlots);
            Assert.LessOrEqual(pool.ActiveParticleCount, VehicleAudioBudgetCoordinator.DefaultMaxActiveParticles,
                "Simultaneous destructions must stay inside global 500 particle budget.");

            // Per-entity cleanup (respawn) clears cleanly.
            pool.ClearForEntity(10UL);
            pool.ClearAll();
            yield return null;
            Assert.AreEqual(0, pool.ActiveSlotCount);
            Assert.AreEqual(0, pool.ActiveParticleCount);
            Assert.AreEqual(0, pool.ActiveDynamicLightCount);

            Object.Destroy(poolGo);
            Object.Destroy(coordGo);
            yield return null;
        }

        [UnityTest]
        public IEnumerator DestructionAudio_LoadsExplosionClipWithin4MiBTotalAndDeduplicates()
        {
            var coordGo = new GameObject("Coord_IF013_Audio");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var audGo = new GameObject("CombatAudio_IF013");
            var aud = audGo.AddComponent<CombatAudioCoordinator>();
            aud.Initialize();
            yield return null;

            Assert.IsTrue(aud.HasAllApprovedClipsLoaded, "All 6 approved combat+destruction clips must load from CombatAudioBank.");
            long combatBytes = aud.EstimatedLoadedClipPcmBytes;
            const long existingAbramsBytes = 1601608L; // IF-ASSET-002 (1.527 MiB)
            const long fourMiB = 4L * 1024L * 1024L;
            Assert.Less(existingAbramsBytes + combatBytes, fourMiB,
                $"Cumulative audio memory exceeds 4 MiB target: {(existingAbramsBytes + combatBytes) / 1048576f:F3} MiB");

            Assert.IsTrue(aud.PlayTankExplosion(10UL, 55u, Vector3.zero, isLocal: true));
            Assert.IsFalse(aud.PlayTankExplosion(10UL, 55u, Vector3.zero, isLocal: true), "Duplicate tank explosion audio must be suppressed.");
            Assert.AreEqual(1, aud.PlayedExplosionsCount);
            Assert.AreEqual(1, aud.DuplicateEventsSuppressed);

            aud.StopAll();
            yield return null;
            Assert.AreEqual(0, aud.ActiveVoiceCount);

            // Startup volume non-regression check.
            var engProfile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            Assert.AreEqual(0.18f, engProfile.startupVolume, 0.001f);
            Object.DestroyImmediate(engProfile);

            Object.Destroy(audGo);
            Object.Destroy(coordGo);
            yield return null;
        }
    }
}
