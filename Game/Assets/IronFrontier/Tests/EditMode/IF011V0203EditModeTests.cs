using System.Collections.Generic;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF011V0203EditModeTests
    {
        private sealed class FlatWallSlopeProbe : ITrackedEnvironmentProbe
        {
            public float SlopeGradeZ;
            public bool HasWallZ;
            public float WallZ;

            public bool TrySampleWheelGround(
                Vector3 rayOrigin,
                Vector3 rayDirection,
                float maxDistance,
                float walkableNormalMinY,
                bool allowFallbackCast,
                out float hitDistance,
                out Vector3 hitPoint,
                out Vector3 hitNormal,
                out SurfaceType surfaceType)
            {
                float gy = rayOrigin.z * SlopeGradeZ;
                hitPoint = new Vector3(rayOrigin.x, gy, rayOrigin.z);
                hitNormal = new Vector3(0f, 1f, -SlopeGradeZ).normalized;
                hitDistance = Mathf.Max(0f, rayOrigin.y - gy);
                surfaceType = SurfaceType.ConcreteRoad;
                return hitDistance <= maxDistance;
            }

            public bool TrySampleSinglePoint(
                Vector3 position,
                bool allowFallbackCast,
                float walkableNormalMinY,
                out float groundY,
                out Vector3 groundNormal)
            {
                groundY = position.z * SlopeGradeZ;
                groundNormal = new Vector3(0f, 1f, -SlopeGradeZ).normalized;
                return true;
            }

            public bool IsFootprintBlocked(
                Vector3 position,
                float yawDegrees,
                Vector3 halfExtents,
                float collisionHeight)
            {
                return HasWallZ && (position.z + halfExtents.z) > WallZ;
            }

            public bool SweepBox(
                Vector3 origin,
                Vector3 halfExtents,
                Vector3 direction,
                Quaternion orientation,
                float maxDistance,
                float walkableNormalMinY,
                out float hitDistance,
                out Vector3 hitNormal)
            {
                hitDistance = maxDistance;
                hitNormal = Vector3.zero;
                if (!HasWallZ || direction.z <= 0.001f) return false;
                float frontZ = origin.z + halfExtents.z;
                float distToWall = WallZ - frontZ;
                if (distToWall < maxDistance)
                {
                    hitDistance = Mathf.Max(0f, distToWall);
                    hitNormal = Vector3.back;
                    return true;
                }
                return false;
            }

            public bool ProbeSteepPoint(
                Vector3 probePos,
                float referenceY,
                float walkableNormalMinY,
                out Vector3 steepNormal)
            {
                steepNormal = Vector3.zero;
                return false;
            }
        }

        private static TrackedVehicleSimulator MakeAbramsSim(ITrackedEnvironmentProbe probe, Vector3 pos, float yaw = 0f)
        {
            var sim = new TrackedVehicleSimulator(TrackedVehicleProfile.CreateAbramsProfile(), probe)
            {
                DeferDynamicVelocityStop = true
            };
            sim.ResetState(pos, yaw, snapToStaticSag: true);
            return sim;
        }

        private static void StepWorld(List<VehicleContactEntry> entries, TrackedVehicleCommand[] cmds, VehicleContactProfile profile, int ticks)
        {
            var fps = new List<VehicleFootprint>(entries.Count);
            for (int t = 0; t < ticks; t++)
            {
                fps.Clear();
                for (int i = 0; i < entries.Count; i++) fps.Add(entries[i].Simulator.GetFootprint(entries[i].EntityId));
                for (int i = 0; i < entries.Count; i++)
                {
                    entries[i].Simulator.Step(cmds[i], 1f / 60f, entries[i].EntityId, fps);
                    fps[i] = entries[i].Simulator.GetFootprint(entries[i].EntityId);
                }
                VehicleContactResolver.ResolveAll(entries, profile, out _);
            }
        }

        [Test]
        public void MovingVsStationary_DisplacesStationaryWithoutOverlap()
        {
            var probe = new FlatWallSlopeProbe();
            var a = MakeAbramsSim(probe, new Vector3(0f, 0f, 0f), 0f);
            var b = MakeAbramsSim(probe, new Vector3(0f, 0f, 8.6f), 0f);
            var entries = new List<VehicleContactEntry> { new(1, a), new(2, b) };
            var cmds = new[]
            {
                new TrackedVehicleCommand(1, 1f, 0f, false),
                new TrackedVehicleCommand(1, 0f, 0f, false)
            };
            float bStartZ = b.Position.z;
            StepWorld(entries, cmds, VehicleContactProfile.CreateDefault(), 180);

            Assert.Greater(b.Position.z - bStartZ, 1.5f, "Stationary tank must be physically displaced by moving tank.");
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(a.GetFootprint(1), b.GetFootprint(2), 0f, out float ov, out _) && ov > 0.02f,
                $"Hulls must not persistently overlap (got {ov:F4}m).");
        }

        [Test]
        public void MovingVsMoving_BothRespondWithoutPinballBounce()
        {
            var probe = new FlatWallSlopeProbe();
            var a = MakeAbramsSim(probe, new Vector3(0f, 0f, -5.5f), 0f);
            var b = MakeAbramsSim(probe, new Vector3(0f, 0f, 5.5f), 180f);
            a.SetLinearVelocityDirectForTest(6f);
            b.SetLinearVelocityDirectForTest(6f);
            var entries = new List<VehicleContactEntry> { new(1, a), new(2, b) };
            var cmds = new[] { new TrackedVehicleCommand(1, 0f, 0f, false), new TrackedVehicleCommand(1, 0f, 0f, false) };

            StepWorld(entries, cmds, VehicleContactProfile.CreateDefault(), 90);

            Assert.Less(Mathf.Abs(a.ForwardSpeedMps), 3.0f, "Head-on contact must heavily damp speed (no pinball bounce).");
            Assert.Less(Mathf.Abs(b.ForwardSpeedMps), 3.0f, "Head-on contact must heavily damp both vehicles.");
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(a.GetFootprint(1), b.GetFootprint(2), 0f, out float ov, out _) && ov > 0.02f,
                $"Hulls must not overlap (got {ov:F4}m).");
        }

        [Test]
        public void NeutralizedVehicle_RemainsPushableButCannotSelfMove()
        {
            var probe = new FlatWallSlopeProbe();
            var a = MakeAbramsSim(probe, new Vector3(0f, 0f, 0f), 0f);
            var dead = MakeAbramsSim(probe, new Vector3(0f, 0f, 8.6f), 0f);
            var entries = new List<VehicleContactEntry> { new(1, a, false), new(2, dead, true) };
            var cmds = new[]
            {
                new TrackedVehicleCommand(1, 1f, 0f, false),
                new TrackedVehicleCommand(1, 0f, 0f, true) // server combat lockout applies serviceBrake
            };
            float deadStartZ = dead.Position.z;
            StepWorld(entries, cmds, VehicleContactProfile.CreateDefault(), 200);

            Assert.Greater(dead.Position.z - deadStartZ, 0.8f, "Neutralized tank must still be physically pushable.");
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(a.GetFootprint(1), dead.GetFootprint(2), 0f, out float ov, out _) && ov > 0.02f);
        }

        [Test]
        public void StaticObstaclePin_PreventsWallClippingAndVehicleOverlap()
        {
            var probe = new FlatWallSlopeProbe { HasWallZ = true, WallZ = 14.0f };
            var a = MakeAbramsSim(probe, new Vector3(0f, 0f, 0f), 0f);
            var b = MakeAbramsSim(probe, new Vector3(0f, 0f, 8.8f), 0f);
            var entries = new List<VehicleContactEntry> { new(1, a), new(2, b) };
            var cmds = new[] { new TrackedVehicleCommand(1, 1f, 0f, false), new TrackedVehicleCommand(1, 0f, 0f, false) };

            StepWorld(entries, cmds, VehicleContactProfile.CreateDefault(), 200);

            Assert.LessOrEqual(b.Position.z + b.Profile.footprintHalfLengthM, probe.WallZ + 0.08f, "Pinned vehicle must not pass through static wall.");
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(a.GetFootprint(1), b.GetFootprint(2), 0f, out float ov, out _) && ov > 0.02f,
                $"Pinned pair must not overlap (got {ov:F4}m).");
        }

        [Test]
        public void MultiVehicleChain_PropagatesMomentumWithoutOverlap()
        {
            var probe = new FlatWallSlopeProbe();
            var a = MakeAbramsSim(probe, new Vector3(0f, 0f, 0f), 0f);
            var b = MakeAbramsSim(probe, new Vector3(0f, 0f, 8.4f), 0f);
            var c = MakeAbramsSim(probe, new Vector3(0f, 0f, 16.8f), 0f);
            var entries = new List<VehicleContactEntry> { new(1, a), new(2, b), new(3, c) };
            var cmds = new[]
            {
                new TrackedVehicleCommand(1, 1f, 0f, false),
                new TrackedVehicleCommand(1, 0f, 0f, false),
                new TrackedVehicleCommand(1, 0f, 0f, false)
            };
            float cStartZ = c.Position.z;
            StepWorld(entries, cmds, VehicleContactProfile.CreateDefault(), 260);

            Assert.Greater(c.Position.z - cStartZ, 0.5f, "Third tank in chain must receive propagated contact push.");
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(a.GetFootprint(1), b.GetFootprint(2), 0f, out _, out _));
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(b.GetFootprint(2), c.GetFootprint(3), 0f, out _, out _));
        }

        [Test]
        public void SlopeContact_FollowsInclinedGroundHeightCleanly()
        {
            var probe = new FlatWallSlopeProbe { SlopeGradeZ = 0.10f };
            var a = MakeAbramsSim(probe, new Vector3(0f, 0f, 0f), 0f);
            var b = MakeAbramsSim(probe, new Vector3(0f, 0f, 8.5f), 0f);
            float bInitY = b.Position.y;
            float bInitZ = b.Position.z;
            var entries = new List<VehicleContactEntry> { new(1, a), new(2, b) };
            var cmds = new[] { new TrackedVehicleCommand(1, 1f, 0f, false), new TrackedVehicleCommand(1, 0f, 0f, false) };

            StepWorld(entries, cmds, VehicleContactProfile.CreateDefault(), 200);

            float movedZ = b.Position.z - bInitZ;
            Assert.Greater(movedZ, 0.6f, "Tank must be pushed uphill along slope.");
            Assert.Greater(b.Position.y - bInitY, movedZ * 0.05f, "Displaced tank Y must climb with terrain slope.");
        }

        [Test]
        public void ForcedOverlapRecovery_SeparatesCleanlyAndDeterministically()
        {
            var probe = new FlatWallSlopeProbe();
            var profile = VehicleContactProfile.CreateDefault();

            (Vector3 posA, Vector3 posB) RunOnce()
            {
                var a = MakeAbramsSim(probe, new Vector3(0f, 0f, 0f), 0f);
                var b = MakeAbramsSim(probe, new Vector3(0f, 0f, 4.0f), 0f); // heavy initial overlap!
                var entries = new List<VehicleContactEntry> { new(1, a), new(2, b) };
                var cmds = new[] { new TrackedVehicleCommand(1, 0f, 0f, false), new TrackedVehicleCommand(1, 0f, 0f, false) };
                StepWorld(entries, cmds, profile, 120);
                return (a.Position, b.Position);
            }

            var r1 = RunOnce();
            var r2 = RunOnce();
            Assert.AreEqual(r1.posA.x, r2.posA.x, 0.0001f, "Resolution must be deterministic across identical peers.");
            Assert.AreEqual(r1.posA.z, r2.posA.z, 0.0001f, "Resolution must be deterministic across identical peers.");
            Assert.AreEqual(r1.posB.x, r2.posB.x, 0.0001f);
            Assert.AreEqual(r1.posB.z, r2.posB.z, 0.0001f);
            var cfg = TrackedVehicleProfile.CreateAbramsProfile().ToFootprintConfig();
            Assert.IsFalse(
                VehicleFootprintCollision.TryComputeOverlap(
                    VehicleFootprint.FromPose(1, r1.posA, 0f, cfg),
                    VehicleFootprint.FromPose(2, r1.posB, 0f, cfg),
                    0f,
                    out float remOverlap,
                    out _),
                $"Overlapping hulls must separate cleanly via SAT minimum-translation axis (remOverlap={remOverlap:F4}m).");
        }

        [Test]
        public void StartupAudio_Further6DbReductionAndEngineBusGainRouting()
        {
            var profile = ScriptableObject.CreateInstance<TrackedVehicleAudioProfile>();
            Assert.AreEqual(0.18f, profile.startupVolume, 0.001f, "v0.20.3 must reduce startupVolume by a further 6 dB (0.36 -> 0.18).");
            Assert.Greater(profile.shutdownVolume, 0.50f, "Shutdown volume must remain preserved.");
            Assert.Greater(profile.engineBusGain, 0.5f);
            float effectiveGain = profile.startupVolume * profile.engineBusGain;
            Assert.Less(effectiveGain, 0.15f, "Startup routed through engineBusGain must stay gentle even for 3-window launches.");
            Object.DestroyImmediate(profile);
        }
    }
}
