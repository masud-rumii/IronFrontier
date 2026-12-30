using System.Collections;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class IF012CombatPresentationPlayModeTests
    {
        [UnityTest]
        public IEnumerator CombatVfxPool_LifecycleDedupePoolWrapAndParticleBudget()
        {
            var coordGo = new GameObject("BudgetCoord_Test");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var vfxGo = new GameObject("CombatVfxPool_Test");
            var vfx = vfxGo.AddComponent<CombatVfxPool>();
            var profile = CombatPresentationProfile.CreateDefault();
            profile.muzzleSlotPoolSize = 4;
            profile.impactSlotPoolSize = 4;
            profile.cullDistanceM = 1000f;
            vfx.Configure(profile, coord);
            vfx.Initialize();
            yield return null;

            // 1. Muzzle shot + duplicate suppression
            Assert.IsTrue(vfx.PlayMuzzleShot(10UL, 1u, Vector3.zero, Vector3.forward));
            Assert.IsFalse(vfx.PlayMuzzleShot(10UL, 1u, Vector3.zero, Vector3.forward), "Duplicate muzzle event must be suppressed.");
            Assert.AreEqual(1, vfx.PlayedMuzzleCount);
            Assert.AreEqual(1, vfx.DuplicateEventsSuppressed);

            // 2. Impact classification parity (Vehicle/TrainingTarget -> Metal, Ground -> Ground, Obstacle -> Environment)
            Assert.AreEqual(CombatImpactVisualKind.Metal, CombatVfxPool.ClassifyImpactKind(CombatHitKind.Vehicle));
            Assert.AreEqual(CombatImpactVisualKind.Metal, CombatVfxPool.ClassifyImpactKind(CombatHitKind.TrainingTarget));
            Assert.AreEqual(CombatImpactVisualKind.Ground, CombatVfxPool.ClassifyImpactKind(CombatHitKind.Terrain));
            Assert.AreEqual(CombatImpactVisualKind.Environment, CombatVfxPool.ClassifyImpactKind(CombatHitKind.Environment));

            Assert.IsTrue(vfx.PlayImpact(10UL, 101u, Vector3.forward * 20f, Vector3.up, CombatHitKind.Terrain));
            Assert.IsFalse(vfx.PlayImpact(10UL, 101u, Vector3.forward * 20f, Vector3.up, CombatHitKind.Terrain), "Duplicate impact event must be suppressed.");
            Assert.AreEqual(2, vfx.DuplicateEventsSuppressed);

            // 3. Bounded pool wrap & global 500 particle cap stress
            for (uint i = 2; i < 40; i++)
            {
                vfx.PlayMuzzleShot(10UL, i, Vector3.zero, Vector3.forward);
                vfx.PlayImpact(10UL, 200u + i, Vector3.forward * 15f, Vector3.up, i % 2 == 0 ? CombatHitKind.Vehicle : CombatHitKind.Environment);
            }
            yield return null;
            Assert.LessOrEqual(vfx.ActiveParticleCount, VehicleAudioBudgetCoordinator.DefaultMaxActiveParticles,
                "Combat VFX pool must strictly respect the global 500 particle budget.");
            Assert.Greater(vfx.PoolExhaustedCount, 0, "Overflowing bounded pool must wrap safely and record exhaustion.");

            // 4. Clean reset / disconnect cleanup
            vfx.ClearAll();
            yield return null;
            Assert.AreEqual(0, vfx.ActiveParticleCount);
            Assert.AreEqual(0, vfx.ActiveMuzzleFlashes);
            Assert.AreEqual(0, vfx.ActiveImpactFlashes);
            // Event ring cleared on reset so post-reset eventId=1 plays cleanly again.
            Assert.IsTrue(vfx.PlayMuzzleShot(10UL, 1u, Vector3.zero, Vector3.forward));

            Object.Destroy(vfxGo);
            Object.Destroy(coordGo);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CombatAudioCoordinator_EnforcesVoicePoolCapAndCleanup()
        {
            var coordGo = new GameObject("BudgetCoord_AudioTest");
            var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
            var audGo = new GameObject("CombatAudio_Test");
            var aud = audGo.AddComponent<CombatAudioCoordinator>();
            var profile = CombatPresentationProfile.CreateDefault();
            profile.maxCombatAudioVoices = 3;
            aud.Configure(profile, coord);
            var clip = AudioClip.Create("TestBeep", 4410, 1, 44100, false);
            aud.SetPlaceholderOrApprovedClips(clip, clip, clip, clip, clip);
            aud.Initialize();
            yield return null;

            for (int i = 0; i < 8; i++)
            {
                aud.PlayFire(Vector3.zero, isLocal: i == 0);
            }
            Assert.LessOrEqual(aud.ActiveVoiceCount, 3, "Combat audio must stay strictly within bounded voice pool.");

            aud.StopAll();
            yield return null;
            Assert.AreEqual(0, aud.ActiveVoiceCount);

            Object.Destroy(audGo);
            Object.Destroy(coordGo);
            Object.Destroy(clip);
            yield return null;
        }

        [UnityTest]
        public IEnumerator BarrelRecoilAndCameraKick_ArePresentationOnlyAndResetCleanly()
        {
            // 1. Barrel recoil
            var root = new GameObject("RecoilRig_Test");
            var hull = new GameObject("Hull").transform; hull.SetParent(root.transform, false);
            var turret = new GameObject("Turret").transform; turret.SetParent(hull, false);
            var barrel = new GameObject("Barrel").transform; barrel.SetParent(turret, false);
            barrel.localPosition = new Vector3(0f, 0.2f, 1.0f);
            var rig = root.AddComponent<TrackedVehicleVisualRig>();
            rig.ConfigureReferences(null, hull, turret, barrel, null, null, null, null, null, null, null, null, null, null, null, null);
            rig.Initialize();

            rig.TriggerBarrelRecoil(0.34f, 0.05f, 0.40f);
            var snap = new TrackedVehicleAimStateSnapshot();
            rig.ApplyState(in snap, 0.05f, immediate: false);
            Assert.Less(barrel.localPosition.z, 0.72f, "Barrel must recoil rearward on shot.");
            Assert.Greater(rig.CurrentBarrelRecoilOffsetM, 0.25f);

            rig.ResetBarrelRecoil();
            Assert.AreEqual(1.0f, barrel.localPosition.z, 0.001f, "Barrel recoil must reset cleanly to rest position.");
            Assert.AreEqual(0f, rig.CurrentBarrelRecoilOffsetM, 0.001f);

            // 2. Subtle camera kick (presentation-only, does not alter desired aim)
            var camGo = new GameObject("CamKick_Test", typeof(Camera));
            var target = new GameObject("Target").transform;
            var camCtrl = camGo.AddComponent<TrackedAimCameraController>();
            camCtrl.Configure(target, turret, null, root.transform, null, 0, 0, new Vector2(-100, -100), new Vector2(100, 100), false);
            float yawBefore = camCtrl.DesiredAimYawDeg;
            float pitchBefore = camCtrl.DesiredAimPitchDeg;
            camCtrl.AddFiringCameraKick(0.65f, 0.14f, 0.28f);
            camCtrl.ClearFiringCameraKick();
            Assert.AreEqual(0f, camCtrl.CurrentCameraKickPitchDeg, 0.001f);
            Assert.AreEqual(0f, camCtrl.CurrentCameraKickBackM, 0.001f);
            Assert.AreEqual(yawBefore, camCtrl.DesiredAimYawDeg, 0.001f, "Camera kick must never alter desired aim yaw.");
            Assert.AreEqual(pitchBefore, camCtrl.DesiredAimPitchDeg, 0.001f, "Camera kick must never alter desired aim pitch.");

            Object.Destroy(camGo);
            Object.Destroy(target.gameObject);
            Object.Destroy(root);
            yield return null;
        }
    }
}
