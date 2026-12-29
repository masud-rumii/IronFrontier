using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF009AudioVfxEditModeTests
    {
        private static TrackedVehicleStateSnapshot MakeVeh(
            float fwdSpeed = 0f,
            float leftTrack = 0f,
            float rightTrack = 0f,
            float load = 0f,
            TrackedDriveMode mode = TrackedDriveMode.Coast,
            SurfaceType surf = SurfaceType.DryEarth,
            bool airborne = false,
            bool blocked = false,
            bool recovered = false,
            float avgComp = 0.12f,
            ushort groundedMask = 0x0FFF)
        {
            TrackedWheelTelemetry12 wheels = default;
            wheels.GroundedMask = groundedMask;
            for (int i = 0; i < 12; i++) wheels.SetCompression(i, avgComp);
            return new TrackedVehicleStateSnapshot(
                1, 1, Vector3.zero, 0f, 0f, 0f,
                new Vector3(0f, 0f, fwdSpeed), fwdSpeed, 0f, 0f,
                leftTrack, rightTrack, load, 0f, surf, mode,
                airborne ? 0 : 12, airborne, recovered, blocked,
                441000f, 0f, in wheels, isValid: true);
        }

        [Test]
        public void EngineIntensity_IncreasesWithLoadSpeedAndNeutralTurn()
        {
            var profile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            try
            {
                float idle = profile.ComputeTargetEngineIntensity(MakeVeh());
                float neutralTurn = profile.ComputeTargetEngineIntensity(MakeVeh(0f, 2.0f, -2.0f, 0.25f));
                float cruise = profile.ComputeTargetEngineIntensity(MakeVeh(8.0f, 8.0f, 8.0f, 0.45f, TrackedDriveMode.Forward));
                float fullLoad = profile.ComputeTargetEngineIntensity(MakeVeh(12.5f, 12.5f, 12.5f, 1.0f, TrackedDriveMode.Forward));

                Assert.That(idle, Is.EqualTo(0f).Within(0.001f));
                Assert.That(neutralTurn, Is.GreaterThan(0.30f));
                Assert.That(cruise, Is.GreaterThan(neutralTurn));
                Assert.That(fullLoad, Is.GreaterThan(cruise).And.LessThanOrEqualTo(1.0f));
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void FocusAndPausePolicy_MutesUnfocusedByDefault_AndRespectsDevOverride()
        {
            Assert.AreEqual(0f, VehicleAudioBudgetCoordinator.EvaluateTargetListenerVolume(hasFocus: false, allowUnfocusedDev: false, masterMuted: false, masterScale: 1f));
            Assert.AreEqual(0.8f, VehicleAudioBudgetCoordinator.EvaluateTargetListenerVolume(hasFocus: false, allowUnfocusedDev: true, masterMuted: false, masterScale: 0.8f), 0.001f);
            Assert.AreEqual(0f, VehicleAudioBudgetCoordinator.EvaluateTargetListenerVolume(hasFocus: true, allowUnfocusedDev: true, masterMuted: true, masterScale: 1f));
            Assert.AreEqual(0.6f, VehicleAudioBudgetCoordinator.EvaluateTargetListenerVolume(hasFocus: true, allowUnfocusedDev: false, masterMuted: false, masterScale: 0.6f), 0.001f);
        }

        [Test]
        public void AudioMixer_LinearToDecibel_ClampsSafely()
        {
            Assert.AreEqual(-80f, VehicleAudioMixer.LinearToDecibel(0f), 0.001f);
            Assert.AreEqual(-80f, VehicleAudioMixer.LinearToDecibel(-1f), 0.001f);
            Assert.AreEqual(0f, VehicleAudioMixer.LinearToDecibel(1f), 0.001f);
            Assert.That(VehicleAudioMixer.LinearToDecibel(0.5f), Is.EqualTo(-6.02f).Within(0.05f));
        }

        [Test]
        public void SurfaceLookup_ReturnsDistinctClipsAndVolumes()
        {
            var profile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            var cConc = AudioClip.Create("c_conc", 128, 1, 24000, false);
            var cDirt = AudioClip.Create("c_dirt", 128, 1, 24000, false);
            var cGrass = AudioClip.Create("c_grass", 128, 1, 24000, false);
            try
            {
                profile.surfaceConcreteLoop = cConc;
                profile.surfaceDryEarthLoop = cDirt;
                profile.surfaceGrassLoop = cGrass;
                profile.surfaceDefaultLoop = cDirt;

                Assert.AreSame(cConc, profile.GetSurfaceClip(SurfaceType.ConcreteRoad));
                Assert.AreSame(cDirt, profile.GetSurfaceClip(SurfaceType.DryEarth));
                Assert.AreSame(cGrass, profile.GetSurfaceClip(SurfaceType.GrassSoft));
                Assert.AreSame(cDirt, profile.GetSurfaceClip(SurfaceType.Default));
                Assert.Greater(profile.GetSurfaceBaseVolume(SurfaceType.DryEarth), profile.GetSurfaceBaseVolume(SurfaceType.ConcreteRoad));
            }
            finally
            {
                Object.DestroyImmediate(cConc);
                Object.DestroyImmediate(cDirt);
                Object.DestroyImmediate(cGrass);
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void VfxProfile_SurfaceScalesDifferCorrectly()
        {
            var vfx = ScriptableObject.CreateInstance<TrackedVehicleVfxProfile>();
            try
            {
                vfx.GetSurfaceSettings(SurfaceType.ConcreteRoad, out _, out float concDust, out float concDeb);
                vfx.GetSurfaceSettings(SurfaceType.DryEarth, out _, out float dirtDust, out float dirtDeb);
                vfx.GetSurfaceSettings(SurfaceType.GrassSoft, out _, out float grassDust, out float grassDeb);

                Assert.Greater(dirtDust, grassDust);
                Assert.Greater(grassDust, concDust);
                Assert.Greater(dirtDeb, concDeb);
                Assert.Greater(grassDeb, concDeb);
            }
            finally
            {
                Object.DestroyImmediate(vfx);
            }
        }

        [Test]
        public void AudioProfile_PreviewDefaults_AreValidAndAudible()
        {
            var profile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            try
            {
                Assert.That(profile.startupVolume, Is.GreaterThanOrEqualTo(0.30f).And.LessThanOrEqualTo(0.45f));
                Assert.That(profile.shutdownVolume, Is.GreaterThanOrEqualTo(0.65f).And.LessThanOrEqualTo(1.0f));
                Assert.That(profile.previewDuckFadeOutSeconds, Is.GreaterThan(0.05f).And.LessThanOrEqualTo(0.5f));
                Assert.That(profile.previewResumeFadeInSeconds, Is.GreaterThan(0.1f).And.LessThanOrEqualTo(1.5f));
                Assert.That(profile.previewShutdownSilenceHoldSeconds, Is.GreaterThanOrEqualTo(0f).And.LessThanOrEqualTo(1.5f));
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void BudgetCoordinator_GetLocalAudioRig_TargetsOnlyLocalRig()
        {
            var coordGo = new GameObject("Coord");
            var remoteGo = new GameObject("RemoteRig");
            var localGo = new GameObject("LocalRig");
            var profile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            try
            {
                var coord = coordGo.AddComponent<VehicleAudioBudgetCoordinator>();
                var remote = remoteGo.AddComponent<TrackedVehicleAudioRig>();
                var local = localGo.AddComponent<TrackedVehicleAudioRig>();
                remote.Configure(profile, coord);
                remote.SetIsLocalVehicle(false);
                local.Configure(profile, coord);
                local.SetIsLocalVehicle(true);

                coord.RegisterAudioRig(remote);
                Assert.IsNull(coord.GetLocalAudioRig(), "Remote-only registry must not return a remote rig as local.");

                coord.RegisterAudioRig(local);
                Assert.AreSame(local, coord.GetLocalAudioRig());
            }
            finally
            {
                Object.DestroyImmediate(localGo);
                Object.DestroyImmediate(remoteGo);
                Object.DestroyImmediate(coordGo);
                Object.DestroyImmediate(profile);
            }
        }
    }
}
