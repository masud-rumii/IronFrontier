using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF011V0202EditModeTests
    {
        [Test]
        public void AimDispersionSimulator_ExpandsOnMoveYawTurretShotAndSettlesGradually()
        {
            var sim = new AimDispersionSimulator(AimDispersionProfile.CreateDefault());
            float baseDeg = sim.Profile.baseDispersionDeg;
            Assert.AreEqual(baseDeg, sim.CurrentDispersionDeg, 0.001f);

            // Movement expands circle beyond settled base.
            for (int i = 0; i < 30; i++) sim.Step(1f / 60f, 10f, 0f, 0f);
            float movingDeg = sim.CurrentDispersionDeg;
            Assert.Greater(movingDeg, baseDeg + 0.8f);

            // Hull yaw + turret traverse adds additional bloom.
            for (int i = 0; i < 30; i++) sim.Step(1f / 60f, 10f, 25f, 30f);
            Assert.Greater(sim.CurrentDispersionDeg, movingDeg + 0.4f);

            // Stopping gradually settles back toward baseDispersionDeg (not instant snap).
            sim.Step(1f / 60f, 0f, 0f, 0f);
            Assert.Greater(sim.CurrentDispersionDeg, baseDeg + 0.5f, "Must settle gradually, not snap instantly.");
            for (int i = 0; i < 240; i++) sim.Step(1f / 60f, 0f, 0f, 0f);
            Assert.AreEqual(baseDeg, sim.CurrentDispersionDeg, 0.05f);

            // Shot impulse spikes bloom and clamps cleanly to maxDispersionDeg.
            sim.OnShotFired();
            Assert.Greater(sim.CurrentDispersionDeg, baseDeg + 1.0f);
            for (int i = 0; i < 10; i++) sim.OnShotFired();
            Assert.LessOrEqual(sim.CurrentDispersionDeg, sim.Profile.maxDispersionDeg + 0.001f);

            // Moderate driving (~15 km/h = 4.17 m/s) must visibly expand the ring at both 720p and 1080p.
            var driveSim = new AimDispersionSimulator(AimDispersionProfile.CreateDefault());
            for (int i = 0; i < 60; i++) driveSim.Step(1f / 60f, 4.17f, 0f, 0f);
            float drive720 = driveSim.EvaluateRingScale(60f, 720f, 60f);
            float drive1080 = driveSim.EvaluateRingScale(60f, 1080f, 60f);
            Assert.Greater(drive720, 1.15f, "15 km/h driving must visibly expand MinimalDynamic ring at 720p.");
            Assert.AreEqual(drive720, drive1080, 0.001f, "CanvasScaler-relative ring scale must stay resolution-independent.");

            // Gunner FOV (40 deg) magnifies the aiming ring compared to Third-Person (60 deg).
            float tpScale = sim.EvaluateRingScale(60f, 1080f, 60f);
            float gunnerScale = sim.EvaluateRingScale(40f, 1080f, 60f);
            Assert.Greater(gunnerScale, tpScale);
        }

        [Test]
        public void WeaponProfile_DefaultMaxRangeM_IsSharedConsistentConstant()
        {
            var profile = WeaponProfile.CreateDefaultTrainingProfile();
            Assert.AreEqual(280f, WeaponProfile.DefaultMaxRangeM, 0.001f);
            Assert.AreEqual(WeaponProfile.DefaultMaxRangeM, profile.maxRangeM, 0.001f);
        }

        [Test]
        public void Fixed60HzProjectileStep_MatchesExactlyAcrossSimulatedClients()
        {
            var a = new ProjectileSimulator(16, 0.35f);
            var b = new ProjectileSimulator(16, 0.35f);
            Assert.IsTrue(a.TrySpawn(1000UL, Vector3.zero, Vector3.forward * 135f, 2.5f, WeaponProfile.DefaultMaxRangeM, out _));
            Assert.IsTrue(b.TrySpawn(1000UL, Vector3.zero, Vector3.forward * 135f, 2.5f, WeaponProfile.DefaultMaxRangeM, out _));
            for (int i = 0; i < 120; i++)
            {
                a.Step(1f / 60f, null, null);
                b.Step(1f / 60f, null, null);
            }
            Assert.AreEqual(a.GetSlot(0).Position.x, b.GetSlot(0).Position.x, 0.0001f);
            Assert.AreEqual(a.GetSlot(0).Position.y, b.GetSlot(0).Position.y, 0.0001f);
            Assert.AreEqual(a.GetSlot(0).Position.z, b.GetSlot(0).Position.z, 0.0001f);
        }

        [Test]
        public void AudioProfile_StartupVolumeReducedRoughly6DbWithoutChangingShutdown()
        {
            var profile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            Assert.AreEqual(0.36f, profile.startupVolume, 0.001f);
            Assert.Greater(profile.shutdownVolume, 0.50f, "Shutdown volume must remain preserved.");
            Object.DestroyImmediate(profile);
        }
    }
}
