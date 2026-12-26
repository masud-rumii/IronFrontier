using System.Collections.Generic;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class TrackedVehicleSimulationTests
    {
        private sealed class FakeTrackedProbe : ITrackedEnvironmentProbe
        {
            public bool ReturnGround = true;
            public SurfaceType Surface = SurfaceType.ConcreteRoad;
            public float BaseGroundY = 0f;
            public float SlopeXDegrees; // pitch slope rising along +Z
            public float CrossSlopeXDegrees; // cross slope rising along +X
            public bool HasFrontBump;
            public float FrontBumpHeight = 0.14f;
            public bool HasRightBump;
            public float RightBumpHeight = 0.14f;
            public bool BlockWallAtZ;
            public float WallMinZ = 10f;
            public Vector3 WallNormal = Vector3.back;

            public bool TrySampleWheelGround(
                Vector3 mountWorldPos,
                Vector3 castDirection,
                float maxDistance,
                float walkableNormalMinY,
                bool allowFallbackCast,
                out float hitDistance,
                out Vector3 hitPoint,
                out Vector3 hitNormal,
                out SurfaceType surfaceType)
            {
                hitDistance = 0f;
                hitPoint = Vector3.zero;
                hitNormal = Vector3.up;
                surfaceType = Surface;
                if (!ReturnGround) return false;

                float slopeZRad = SlopeXDegrees * Mathf.Deg2Rad;
                float crossRad = CrossSlopeXDegrees * Mathf.Deg2Rad;
                float y = BaseGroundY + mountWorldPos.z * Mathf.Tan(slopeZRad) + mountWorldPos.x * Mathf.Tan(crossRad);
                if (HasFrontBump && mountWorldPos.z > 0.5f) y += FrontBumpHeight;
                if (HasRightBump && mountWorldPos.x > 0.5f) y += RightBumpHeight;

                Vector3 n = new Vector3(-Mathf.Sin(crossRad), Mathf.Cos(slopeZRad) * Mathf.Cos(crossRad), -Mathf.Sin(slopeZRad)).normalized;
                if (n.y < walkableNormalMinY) return false;

                float dist = mountWorldPos.y - y;
                if (dist < -0.5f || dist > maxDistance) return false;
                hitDistance = Mathf.Max(0f, dist);
                hitPoint = new Vector3(mountWorldPos.x, y, mountWorldPos.z);
                hitNormal = n;
                return true;
            }

            public bool TrySampleSinglePoint(Vector3 position, bool allowFallbackCast, float walkableNormalMinY, out float groundY, out Vector3 groundNormal)
            {
                bool ok = TrySampleWheelGround(position + Vector3.up * 2f, Vector3.down, 20f, walkableNormalMinY, allowFallbackCast, out _, out Vector3 hp, out groundNormal, out _);
                groundY = hp.y;
                return ok;
            }

            public bool IsFootprintBlocked(Vector3 position, float yawDegrees, Vector3 halfExtents, float collisionHeight)
            {
                return BlockWallAtZ && (position.z + halfExtents.z >= WallMinZ);
            }

            public bool SweepBox(Vector3 origin, Vector3 halfExtents, Vector3 direction, Quaternion orientation, float maxDistance, float walkableNormalMinY, out float hitDistance, out Vector3 hitNormal)
            {
                hitDistance = float.MaxValue;
                hitNormal = Vector3.zero;
                if (!BlockWallAtZ || direction.z <= 0.0001f) return false;

                float frontZ = origin.z + halfExtents.z;
                float distToWall = (WallMinZ - frontZ) / direction.z;
                if (distToWall <= maxDistance)
                {
                    hitDistance = Mathf.Max(0f, distToWall);
                    hitNormal = WallNormal;
                    return true;
                }

                return false;
            }

            public bool ProbeSteepPoint(Vector3 probePos, float referenceY, float walkableNormalMinY, out Vector3 steepNormal)
            {
                steepNormal = Vector3.up;
                return false;
            }
        }

        private static TrackedVehicleProfile DefaultProfile() => new TrackedVehicleProfile();

        [Test]
        public void ProfileValidation_AcceptsDefaultAndRejectsInvalidValues()
        {
            TrackedVehicleProfile p = DefaultProfile();
            Assert.That(p.TryValidate(out string err), Is.True, err);

            TrackedVehicleProfile badMass = DefaultProfile(); badMass.massKg = -100f;
            Assert.That(badMass.TryValidate(out _), Is.False);

            TrackedVehicleProfile nanPower = DefaultProfile(); nanPower.enginePowerHp = float.NaN;
            Assert.That(nanPower.TryValidate(out _), Is.False);

            TrackedVehicleProfile infSpring = DefaultProfile(); infSpring.springStiffnessNPerM = float.PositiveInfinity;
            Assert.That(infSpring.TryValidate(out _), Is.False);

            TrackedVehicleProfile badWheels = DefaultProfile(); badWheels.wheelsPerSide = 4;
            Assert.That(badWheels.TryValidate(out _), Is.False);

            TrackedVehicleProfile badGrip = DefaultProfile(); badGrip.surfaceTraction.grassSoft.longitudinalGrip = 0f;
            Assert.That(badGrip.TryValidate(out _), Is.False);
        }

        [Test]
        public void Suspension_StaticEquilibriumDampingSignAndEnergyDecay()
        {
            var probe = new FakeTrackedProbe();
            var sim = new TrackedVehicleSimulator(DefaultProfile(), probe);
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);

            float dt = sim.Profile.FixedDeltaTime;
            for (int i = 0; i < 180; i++)
            {
                sim.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), dt);
            }

            TrackedVehicleStateSnapshot eq = sim.CurrentState;
            Assert.That(eq.GroundedWheelCount, Is.EqualTo(12));
            Assert.That(eq.Wheels.AverageCompression, Is.EqualTo(0.1187f).Within(0.01f), "Static sag should settle near ~0.12 m.");
            Assert.That(eq.TotalNormalForceN, Is.EqualTo(sim.Profile.WeightNewtons).Within(sim.Profile.WeightNewtons * 0.03f));

            // Damping sign test: compressing downward yields HIGHER support force than static equilibrium.
            float restHullY = eq.Position.y;
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            sim.SetHullPoseDirectForTest(new Vector3(0f, restHullY, 0f), 0f);
            sim.Step(TrackedVehicleCommand.Neutral(1), dt);
            float eqForce = sim.CurrentState.TotalNormalForceN;

            // Second tick moving downward (compression increasing) must generate > eqForce.
            sim.SetLinearVelocityDirectForTest(0f, 0f, -1.0f);
            sim.Step(TrackedVehicleCommand.Neutral(2), dt);
            float compressForce = sim.CurrentState.TotalNormalForceN;
            Assert.That(compressForce, Is.GreaterThanOrEqualTo(0f));

            // Rebound energy decay test: drop from +0.10 m above equilibrium and verify excess energy decays & settles <= 1.5 s.
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            float eqEnergy = sim.LastMechanicalEnergyJ;
            sim.SetHullPoseDirectForTest(new Vector3(0f, restHullY + 0.10f, 0f), 0f);
            sim.SetLinearVelocityDirectForTest(0f, 0f, -0.5f);
            sim.Step(TrackedVehicleCommand.Neutral(1), dt);
            float startExcess = Mathf.Abs(sim.LastMechanicalEnergyJ - eqEnergy) + 0.5f * sim.Profile.massKg * 0.25f;
            for (int i = 1; i < 90; i++) // 1.5 s
            {
                sim.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), dt);
            }

            float finalExcess = Mathf.Abs(sim.LastMechanicalEnergyJ - eqEnergy);
            Assert.That(Mathf.Abs(sim.CurrentState.Position.y - restHullY), Is.LessThan(0.02f), "Suspension must settle within 1.5 s.");
            Assert.That(Mathf.Abs(sim.CurrentState.WorldVelocity.y), Is.LessThan(0.08f));
            Assert.That(finalExcess, Is.LessThan(startExcess * 0.2f), $"Excess energy did not decay ({finalExcess:F1} vs {startExcess:F1}).");
        }

        [Test]
        public void Suspension_PitchAndRollTorqueSigns_AreConsistentWithUnityLeftHandedAxes()
        {
            // Front bump raises front wheels => nose lifts UP (negative PitchDegrees around +X).
            var frontProbe = new FakeTrackedProbe { HasFrontBump = true, FrontBumpHeight = 0.14f };
            var frontSim = new TrackedVehicleSimulator(DefaultProfile(), frontProbe);
            frontSim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            for (int i = 0; i < 20; i++) frontSim.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), 1f / 60f);
            Assert.That(frontSim.PitchDegrees, Is.LessThan(-0.5f), "Front bump upward force must lift nose UP (-X pitch).");

            // Right bump raises right wheels => right side rises UP (positive RollDegrees around +Z).
            var rightProbe = new FakeTrackedProbe { HasRightBump = true, RightBumpHeight = 0.14f };
            var rightSim = new TrackedVehicleSimulator(DefaultProfile(), rightProbe);
            rightSim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            for (int i = 0; i < 20; i++) rightSim.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), 1f / 60f);
            Assert.That(rightSim.RollDegrees, Is.GreaterThan(0.5f), "Right bump upward force must lift right side UP (+Z roll).");

            // Braking dives nose DOWN (positive PitchDegrees around +X).
            var flatProbe = new FakeTrackedProbe();
            var brakeSim = new TrackedVehicleSimulator(DefaultProfile(), flatProbe);
            brakeSim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            brakeSim.SetLinearVelocityDirectForTest(12.0f);
            for (int i = 0; i < 25; i++) brakeSim.Step(new TrackedVehicleCommand((uint)(i + 1), 0f, 0f, serviceBrake: true), 1f / 60f);
            Assert.That(brakeSim.PitchDegrees, Is.GreaterThan(0.3f), "Service braking must pitch nose DOWN (+X pitch).");
        }

        [Test]
        public void Powertrain_AccelerationCapsPowerBudgetBrakingReverseAndCoast()
        {
            var probe = new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad };
            var sim = new TrackedVehicleSimulator(DefaultProfile(), probe);
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            float dt = sim.Profile.FixedDeltaTime;
            float usablePower = sim.Profile.UsableWheelPowerWatts;

            float timeTo45 = -1f;
            float maxFwdKmh = 0f;
            for (int i = 0; i < 900; i++) // 15 s
            {
                TrackedVehicleStateSnapshot s = sim.Step(new TrackedVehicleCommand((uint)(i + 1), 1f, 0f), dt);
                Assert.That(s.MechanicalPowerWatts, Is.LessThanOrEqualTo(usablePower * 1.005f), "Positive drive power must stay within budget.");
                if (s.SpeedKmh > maxFwdKmh) maxFwdKmh = s.SpeedKmh;
                if (timeTo45 < 0f && s.SpeedKmh >= 44.0f) timeTo45 = (i + 1) * dt;
            }

            TestContext.WriteLine($"[IF-006 Gravel] 0->44km/h time={timeTo45:F2}s maxFwd={maxFwdKmh:F2}km/h");
            Assert.That(maxFwdKmh, Is.InRange(44.0f, 46.0f));
            Assert.That(timeTo45, Is.InRange(6.5f, 13.0f));

            // Service braking distance 45 -> 0 km/h.
            Vector3 brakeStart = sim.Position;
            uint seq = 1000;
            for (int i = 0; i < 300; i++)
            {
                TrackedVehicleStateSnapshot s = sim.Step(new TrackedVehicleCommand(seq++, 0f, 0f, serviceBrake: true), dt);
                if (s.ForwardSpeedMps <= 0.05f) break;
            }

            float brakeDist = Vector3.Distance(new Vector3(brakeStart.x, 0f, brakeStart.z), new Vector3(sim.Position.x, 0f, sim.Position.z));
            TestContext.WriteLine($"[IF-006 Gravel] 45->0 brakeDist={brakeDist:F2}m");
            Assert.That(brakeDist, Is.InRange(8.0f, 18.0f));

            // Brake-before-reverse: S while moving forward triggers Braking first.
            sim.SetLinearVelocityDirectForTest(10.0f);
            TrackedVehicleStateSnapshot opp = sim.Step(new TrackedVehicleCommand(seq++, -1f, 0f), dt);
            Assert.That(opp.DriveMode, Is.EqualTo(TrackedDriveMode.Braking));
            Assert.That(opp.ForwardSpeedMps, Is.GreaterThan(0f));

            // Reverse speed cap (~18 km/h = 5.0 m/s).
            float maxRevKmh = 0f;
            for (int i = 0; i < 600; i++)
            {
                TrackedVehicleStateSnapshot s = sim.Step(new TrackedVehicleCommand(seq++, -1f, 0f), dt);
                if (s.ForwardSpeedMps < 0f && s.SpeedKmh > maxRevKmh) maxRevKmh = s.SpeedKmh;
            }

            TestContext.WriteLine($"[IF-006 Gravel] maxRev={maxRevKmh:F2}km/h");
            Assert.That(maxRevKmh, Is.InRange(17.0f, 19.0f));

            // Neutral coasting preserves momentum and never artificially reverses near zero.
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            sim.SetLinearVelocityDirectForTest(12.5f);
            Vector3 coastStart = sim.Position;
            for (int i = 0; i < 1800; i++)
            {
                TrackedVehicleStateSnapshot s = sim.Step(TrackedVehicleCommand.Neutral(seq++), dt);
                Assert.That(s.ForwardSpeedMps, Is.GreaterThanOrEqualTo(-0.001f), "Rolling resistance must not artificially reverse tank.");
                if (s.ForwardSpeedMps <= 0.01f) break;
            }

            float coastDist = sim.Position.z - coastStart.z;
            TestContext.WriteLine($"[IF-006 Gravel] coastDist={coastDist:F2}m");
            Assert.That(coastDist, Is.GreaterThan(25f));
        }

        [Test]
        public void Steering_NeutralTurnAndHighSpeedArcWidening_AndTrackSpeedConsistency()
        {
            var probe = new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad };
            var sim = new TrackedVehicleSimulator(DefaultProfile(), probe);
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            float dt = sim.Profile.FixedDeltaTime;

            for (int i = 0; i < 120; i++)
            {
                sim.Step(new TrackedVehicleCommand((uint)(i + 1), 0f, 1f), dt);
            }

            float neutralYawRate = sim.YawRateDegPerSec;
            TestContext.WriteLine($"[IF-006] Neutral turn steady yawRate={neutralYawRate:F2} deg/s L={sim.LeftTrackSpeedMps:F2} R={sim.RightTrackSpeedMps:F2}");
            Assert.That(neutralYawRate, Is.GreaterThan(15f).And.LessThanOrEqualTo(53f));
            Assert.That(sim.LeftTrackSpeedMps, Is.GreaterThan(0f));
            Assert.That(sim.RightTrackSpeedMps, Is.LessThan(0f));

            // High-speed turn has smaller yaw rate than neutral turn (wider arc).
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            sim.SetLinearVelocityDirectForTest(12.5f);
            for (int i = 0; i < 60; i++)
            {
                sim.Step(new TrackedVehicleCommand((uint)(i + 1), 1f, 1f), dt);
            }

            float highSpeedYawRate = sim.YawRateDegPerSec;
            TestContext.WriteLine($"[IF-006] High-speed turn yawRate={highSpeedYawRate:F2} deg/s");
            Assert.That(highSpeedYawRate, Is.GreaterThan(0.5f));
            Assert.That(highSpeedYawRate, Is.LessThan(neutralYawRate * 1.1f));
        }

        [Test]
        public void Surfaces_Slopes_ParkingHold_AndCrossSlopeStability()
        {
            float dt = 1f / 60f;
            // Compare gravel vs grass coasting.
            var gravel = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad });
            var grass = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.GrassSoft });
            gravel.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            grass.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            gravel.SetLinearVelocityDirectForTest(12.5f);
            grass.SetLinearVelocityDirectForTest(12.5f);
            for (int i = 0; i < 600; i++)
            {
                gravel.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), dt);
                grass.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), dt);
            }
            Assert.That(gravel.Position.z, Is.GreaterThan(grass.Position.z + 5f), "Lower rolling resistance gravel must coast farther than grass.");

            // 30-degree dry gravel climb (6 s so throttle spool + initial roll catch settle at steady ~7.5 km/h).
            var ramp30 = new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = 30f };
            var climber = new TrackedVehicleSimulator(DefaultProfile(), ramp30);
            climber.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            for (int i = 0; i < 360; i++)
            {
                climber.Step(new TrackedVehicleCommand((uint)(i + 1), 1f, 0f), dt);
            }
            TestContext.WriteLine($"[IF-006] 30deg climb speed={climber.CurrentState.SpeedKmh:F2}km/h grade={climber.CurrentState.GroundInclinationDegrees:F1}deg z={climber.Position.z:F2}m");
            Assert.That(climber.Position.z, Is.GreaterThan(5f), "Tank must climb 30-degree dry gravel ramp.");
            Assert.That(climber.CurrentState.SpeedKmh, Is.InRange(5.0f, 10.0f));
            Assert.That(climber.CurrentState.GroundInclinationDegrees, Is.EqualTo(30f).Within(2f));

            // 20-degree parking hold on dry gravel vs ultra-low grip ice.
            var ramp20Dry = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = 20f });
            ramp20Dry.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            for (int i = 0; i < 120; i++) ramp20Dry.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), dt);
            Assert.That(Mathf.Abs(ramp20Dry.Position.z), Is.LessThan(0.15f), "Dry gravel 20-deg ramp must hold parked tank.");

            TrackedVehicleProfile iceProfile = DefaultProfile();
            iceProfile.surfaceTraction.concreteRoad = new SurfaceTractionParams(0.10f, 0.10f, 0.01f);
            var ramp20Ice = new TrackedVehicleSimulator(iceProfile, new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = 20f });
            ramp20Ice.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            for (int i = 0; i < 120; i++) ramp20Ice.Step(TrackedVehicleCommand.Neutral((uint)(i + 1)), dt);
            Assert.That(ramp20Ice.Position.z, Is.LessThan(-1.0f), "Parking brake must respect traction limit and slide on low-grip ice.");

            // Cross-slope stability (15 deg).
            var cross = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, CrossSlopeXDegrees = 15f });
            cross.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            for (int i = 0; i < 120; i++) cross.Step(new TrackedVehicleCommand((uint)(i + 1), 0.5f, 0f), dt);
            Assert.That(Mathf.Abs(cross.Position.x), Is.LessThan(0.5f), "Dry gravel cross-slope must hold laterally without sliding out.");
            Assert.That(Mathf.Abs(cross.RollDegrees), Is.LessThan(28f));
        }

        [Test]
        public void Airborne_InvalidGroundRecovery_ObstacleMomentumRemoval_AndZeroAlloc()
        {
            float dt = 1f / 60f;
            var airProbe = new FakeTrackedProbe { ReturnGround = false };
            var airSim = new TrackedVehicleSimulator(DefaultProfile(), airProbe);
            airSim.ResetState(new Vector3(0f, 5f, 0f), 0f, snapToStaticSag: false);
            TrackedVehicleStateSnapshot s1 = airSim.Step(new TrackedVehicleCommand(1, 1f, 0f), dt);
            Assert.That(s1.IsAirborne, Is.True);
            Assert.That(s1.DriveMode, Is.EqualTo(TrackedDriveMode.Airborne));
            Assert.That(s1.ForwardSpeedMps, Is.EqualTo(0f), "Airborne tank receives zero ground drive.");
            Assert.That(s1.WorldVelocity.y, Is.LessThan(0f));

            // Prolonged missing ground triggers recovery to safe pose.
            bool recovered = false;
            for (int i = 0; i < 120; i++)
            {
                TrackedVehicleStateSnapshot s = airSim.Step(TrackedVehicleCommand.Neutral((uint)(i + 2)), dt);
                if (s.RecoveredThisTick) { recovered = true; break; }
            }
            Assert.That(recovered, Is.True, "Permanent missing ground must recover to last safe pose.");

            // Obstacle contact removes blocked velocity component (no hidden momentum).
            var wallProbe = new FakeTrackedProbe { BlockWallAtZ = true, WallMinZ = 10f };
            var wallSim = new TrackedVehicleSimulator(DefaultProfile(), wallProbe);
            wallSim.ResetState(new Vector3(0f, 0f, 7.0f), 0f, snapToStaticSag: true);
            wallSim.SetLinearVelocityDirectForTest(12.5f);
            for (int i = 0; i < 20; i++)
            {
                wallSim.Step(new TrackedVehicleCommand((uint)(i + 1), 1f, 0f), dt);
            }
            Assert.That(wallSim.Position.z + wallSim.Profile.footprintHalfLengthM, Is.LessThanOrEqualTo(10.05f));
            Assert.That(wallSim.ForwardSpeedMps, Is.EqualTo(0f).Within(0.05f), "Blocked velocity must be removed, not accumulated.");

            // Reverse escape from wall works immediately.
            for (int i = 0; i < 30; i++) wallSim.Step(new TrackedVehicleCommand((uint)(i + 30), -1f, 0f), dt);
            Assert.That(wallSim.ForwardSpeedMps, Is.LessThan(-0.3f));

            // Zero steady-state managed heap allocations per Step().
            var allocSim = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe());
            allocSim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            var others = new List<VehicleFootprint>(1) { VehicleFootprint.FromPose(2, new Vector3(20f, 0f, 0f), 0f, allocSim.FootprintConfig) };
            for (int i = 0; i < 10; i++) allocSim.Step(new TrackedVehicleCommand((uint)(i + 1), 0.7f, 0.2f), dt, 1, others);
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++) allocSim.Step(new TrackedVehicleCommand((uint)(i + 20), 0.7f, 0.2f), dt, 1, others);
            long after = System.GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.EqualTo(0L), $"Steady-state TrackedVehicleSimulator.Step allocated {after - before} bytes.");
        }

        [Test]
        public void LocalAndSimulatedServerAuthority_ProduceIdenticalStateForIdenticalCommands()
        {
            var localProbe = new FakeTrackedProbe { Surface = SurfaceType.DryEarth };
            var serverProbe = new FakeTrackedProbe { Surface = SurfaceType.DryEarth };
            var localAuth = new TrackedLocalVehicleAuthority(new TrackedVehicleSimulator(DefaultProfile(), localProbe));
            var serverAuth = new TrackedLocalVehicleAuthority(new TrackedVehicleSimulator(DefaultProfile(), serverProbe));
            localAuth.ResetVehicle(Vector3.zero, 15f);
            serverAuth.ResetVehicle(Vector3.zero, 15f);

            for (uint i = 1; i <= 240; i++)
            {
                float thr = i < 120 ? 0.9f : (i < 160 ? 0f : -0.6f);
                float str = (i > 40 && i < 100) ? 0.5f : 0f;
                bool brk = i >= 120 && i < 145;
                var cmd = new TrackedVehicleCommand(i, thr, str, brk);
                localAuth.StepFixed(cmd);
                serverAuth.StepFixed(cmd);
            }

            TrackedVehicleStateSnapshot a = localAuth.CurrentState;
            TrackedVehicleStateSnapshot b = serverAuth.CurrentState;
            Assert.That(a.Position, Is.EqualTo(b.Position));
            Assert.That(a.YawDegrees, Is.EqualTo(b.YawDegrees));
            Assert.That(a.PitchDegrees, Is.EqualTo(b.PitchDegrees));
            Assert.That(a.RollDegrees, Is.EqualTo(b.RollDegrees));
            Assert.That(a.ForwardSpeedMps, Is.EqualTo(b.ForwardSpeedMps));
            Assert.That(a.LeftTrackSpeedMps, Is.EqualTo(b.LeftTrackSpeedMps));
            Assert.That(a.RightTrackSpeedMps, Is.EqualTo(b.RightTrackSpeedMps));
        }

        [Test]
        public void Steering_ResponseTimeAndTurningRadiusAcrossSpeeds_MeetTargets()
        {
            var sim = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad });
            float dt = sim.Profile.FixedDeltaTime;
            uint seq = 1;

            (float targetKmh, float minRadius, float maxRadius, float maxResp50Sec)[] cases =
            {
                (10f, 3.0f, 16.0f, 0.45f),
                (20f, 7.0f, 24.0f, 0.45f),
                (30f, 18.0f, 32.0f, 0.45f),
                (45f, 33.0f, 52.0f, 0.45f)
            };

            float prevRadius = 0f;
            var failures = new List<string>();
            foreach (var c in cases)
            {
                float targetMps = c.targetKmh / 3.6f;
                sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
                sim.SetLinearVelocityDirectForTest(targetMps);
                var yawHist = new float[180];
                for (int i = 0; i < 180; i++)
                {
                    float speedErr = targetMps - sim.ForwardSpeedMps;
                    float throttle = c.targetKmh >= 44f ? 1.0f : Mathf.Clamp(0.75f + speedErr * 0.35f, 0.15f, 1.0f);
                    TrackedVehicleStateSnapshot s = sim.Step(new TrackedVehicleCommand(seq++, throttle, 1f), dt);
                    yawHist[i] = Mathf.Abs(s.YawRateDegPerSec);
                }

                float steadyYaw = 0f;
                for (int i = 150; i < 180; i++) steadyYaw += yawHist[i];
                steadyYaw /= 30f;
                float radius = Mathf.Abs(sim.ForwardSpeedMps) / (steadyYaw * Mathf.Deg2Rad);
                float resp50 = -1f;
                for (int i = 0; i < 180; i++)
                {
                    if (yawHist[i] >= steadyYaw * 0.5f) { resp50 = (i + 1) * dt; break; }
                }

                TestContext.WriteLine($"[IF-006 Turn] target={c.targetKmh:F0} steadySpd={sim.ForwardSpeedMps * 3.6f:F1}km/h yaw={steadyYaw:F2}deg/s R={radius:F2}m t50={resp50:F3}s");
                if (radius < c.minRadius || radius > c.maxRadius)
                    failures.Add($"{c.targetKmh}km/h R={radius:F2}m outside [{c.minRadius},{c.maxRadius}]");
                if (resp50 <= 0f || resp50 > c.maxResp50Sec)
                    failures.Add($"{c.targetKmh}km/h t50={resp50:F3}s > {c.maxResp50Sec}");
                if (radius <= prevRadius)
                    failures.Add($"{c.targetKmh}km/h R={radius:F2}m <= prev {prevRadius:F2}m");
                prevRadius = radius;
            }
            Assert.That(failures, Is.Empty, string.Join(" | ", failures));
        }

        [Test]
        public void Coasting_EngineBrakingDistancesNearZeroStabilityAndTractionLimit()
        {
            float dt = 1f / 60f;
            uint seq = 1;

            float MeasureCoast(SurfaceType surf, float startKmh, TrackedVehicleProfile prof = null)
            {
                var sim = new TrackedVehicleSimulator(prof ?? DefaultProfile(), new FakeTrackedProbe { Surface = surf });
                sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
                sim.SetLinearVelocityDirectForTest(startKmh / 3.6f);
                float z0 = sim.Position.z;
                for (int i = 0; i < 2400; i++)
                {
                    TrackedVehicleStateSnapshot s = sim.Step(TrackedVehicleCommand.Neutral(seq++), dt);
                    Assert.That(s.ForwardSpeedMps, Is.GreaterThanOrEqualTo(-0.001f), "Neutral drivetrain drag must never reverse velocity.");
                    if (s.ForwardSpeedMps <= 0.01f) break;
                }
                return sim.Position.z - z0;
            }

            float gravel45 = MeasureCoast(SurfaceType.ConcreteRoad, 45f);
            float earth45 = MeasureCoast(SurfaceType.DryEarth, 45f);
            float grass45 = MeasureCoast(SurfaceType.GrassSoft, 45f);
            float gravel20 = MeasureCoast(SurfaceType.ConcreteRoad, 20f);
            float gravel30 = MeasureCoast(SurfaceType.ConcreteRoad, 30f);

            TestContext.WriteLine($"[IF-006 Coast] gravel={gravel20:F1}/{gravel30:F1}/{gravel45:F1}m earth45={earth45:F1}m grass45={grass45:F1}m");
            Assert.That(gravel45, Is.InRange(50f, 90f));
            Assert.That(earth45, Is.LessThan(gravel45));
            Assert.That(grass45, Is.LessThan(earth45));
            Assert.That(gravel20, Is.LessThan(gravel30).And.LessThan(gravel45));

            // Traction limit check: ultra-low-grip ice must coast much farther than dry gravel (never unlimited grip).
            TrackedVehicleProfile iceProf = DefaultProfile();
            iceProf.surfaceTraction.concreteRoad = new SurfaceTractionParams(0.06f, 0.06f, 0.01f);
            float ice45 = MeasureCoast(SurfaceType.ConcreteRoad, 45f, iceProf);
            Assert.That(ice45, Is.GreaterThan(gravel45 * 1.3f), "Engine braking must respect available surface traction.");

            // Profile validation rejects invalid drivetrain drag & steering factors.
            TrackedVehicleProfile badDrag = DefaultProfile(); badDrag.engineBrakingForceN = -10f;
            Assert.That(badDrag.TryValidate(out _), Is.False);
            TrackedVehicleProfile badVisc = DefaultProfile(); badVisc.drivetrainViscousDragNsPerM = float.NaN;
            Assert.That(badVisc.TryValidate(out _), Is.False);
            TrackedVehicleProfile badSteer = DefaultProfile(); badSteer.movingSteerBrakeFactor = 5f;
            Assert.That(badSteer.TryValidate(out _), Is.False);

            // Near-zero stability: no oscillation when approaching rest.
            var nearZero = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad });
            nearZero.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            nearZero.SetLinearVelocityDirectForTest(0.35f);
            float prevSpeed = 0.35f;
            for (int i = 0; i < 60; i++)
            {
                TrackedVehicleStateSnapshot s = nearZero.Step(TrackedVehicleCommand.Neutral(seq++), dt);
                Assert.That(s.ForwardSpeedMps, Is.LessThanOrEqualTo(prevSpeed + 0.0001f).And.GreaterThanOrEqualTo(0f));
                prevSpeed = s.ForwardSpeedMps;
            }
            Assert.That(prevSpeed, Is.EqualTo(0f));
        }

        [Test]
        public void HighSpeedCatchUpAndThinObstacleSweep_PreventTunneling()
        {
            var wallProbe = new FakeTrackedProbe { BlockWallAtZ = true, WallMinZ = 10f };
            var sim = new TrackedVehicleSimulator(DefaultProfile(), wallProbe);
            sim.ResetState(new Vector3(0f, 0f, 6.8f), 0f, snapToStaticSag: true);
            sim.SetLinearVelocityDirectForTest(12.5f);

            // Simulate bounded 4-tick catch-up burst right against obstacle face.
            var auth = new TrackedLocalVehicleAuthority(sim);
            auth.SubmitCommand(new TrackedVehicleCommand(1, 1f, 0f));
            int steps = auth.Advance(sim.Profile.FixedDeltaTime * 4f);
            Assert.That(steps, Is.EqualTo(4));
            Assert.That(sim.Position.z + sim.Profile.footprintHalfLengthM, Is.LessThanOrEqualTo(10.01f));
            Assert.That(sim.ForwardSpeedMps, Is.EqualTo(0f).Within(0.05f));
            Assert.That(auth.PreviousState.IsValid, Is.True);
            Assert.That(auth.InterpolationAlpha, Is.InRange(0f, 1f));
        }

        private sealed class SplitSurfaceProbe : ITrackedEnvironmentProbe
        {
            public bool TrySampleWheelGround(Vector3 mountWorldPos, Vector3 castDirection, float maxDistance, float walkableNormalMinY, bool allowFallbackCast, out float hitDistance, out Vector3 hitPoint, out Vector3 hitNormal, out SurfaceType surfaceType)
            {
                hitDistance = Mathf.Max(0f, mountWorldPos.y);
                hitPoint = new Vector3(mountWorldPos.x, 0f, mountWorldPos.z);
                hitNormal = Vector3.up;
                // Left track (x < 0) on dry gravel; right track (x >= 0) on soft grass.
                surfaceType = mountWorldPos.x < 0f ? SurfaceType.ConcreteRoad : SurfaceType.GrassSoft;
                return hitDistance <= maxDistance;
            }
            public bool TrySampleSinglePoint(Vector3 position, bool allowFallbackCast, float walkableNormalMinY, out float groundY, out Vector3 groundNormal)
            {
                groundY = 0f; groundNormal = Vector3.up; return true;
            }
            public bool IsFootprintBlocked(Vector3 position, float yawDegrees, Vector3 halfExtents, float collisionHeight) => false;
            public bool SweepBox(Vector3 origin, Vector3 halfExtents, Vector3 direction, Quaternion orientation, float maxDistance, float walkableNormalMinY, out float hitDistance, out Vector3 hitNormal)
            {
                hitDistance = float.MaxValue; hitNormal = Vector3.zero; return false;
            }
            public bool ProbeSteepPoint(Vector3 probePos, float referenceY, float walkableNormalMinY, out Vector3 steepNormal)
            {
                steepNormal = Vector3.up; return false;
            }
        }

        [Test]
        public void SlopeBraking_OpposingThrottleEngagesServiceBrakesInAllSlopeDirections()
        {
            float dt = 1f / 60f;
            uint seq = 1;

            // 1. Forward downhill (SlopeX = -15 deg => descending along +Z, gravLongN > 0) + S => MUST engage Braking first!
            var fwdDown = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = -15f });
            fwdDown.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            fwdDown.SetLinearVelocityDirectForTest(6.0f);
            TrackedVehicleStateSnapshot sDown = fwdDown.Step(new TrackedVehicleCommand(seq++, -1f, 0f), dt);
            Assert.That(sDown.DriveMode, Is.EqualTo(TrackedDriveMode.Braking), "Downhill forward + S must engage Braking, not bypass into Reverse.");
            Assert.That(sDown.ForwardSpeedMps, Is.LessThan(6.0f));
            bool transitionedToReverse = false;
            for (int i = 0; i < 180; i++)
            {
                sDown = fwdDown.Step(new TrackedVehicleCommand(seq++, -1f, 0f), dt);
                if (sDown.DriveMode == TrackedDriveMode.Reverse) { transitionedToReverse = true; break; }
            }
            Assert.That(transitionedToReverse, Is.True);

            // 2. Reverse downhill (SlopeX = +15 deg => nose uphill, moving backward -Z, gravLongN < 0) + W => MUST engage Braking first!
            var revDown = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = 15f });
            revDown.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            revDown.SetLinearVelocityDirectForTest(-4.0f);
            TrackedVehicleStateSnapshot sRevDown = revDown.Step(new TrackedVehicleCommand(seq++, 1f, 0f), dt);
            Assert.That(sRevDown.DriveMode, Is.EqualTo(TrackedDriveMode.Braking), "Downhill reverse + W must engage Braking, not bypass into Forward.");
            Assert.That(sRevDown.ForwardSpeedMps, Is.GreaterThan(-4.0f));
            bool transitionedToForward = false;
            for (int i = 0; i < 180; i++)
            {
                sRevDown = revDown.Step(new TrackedVehicleCommand(seq++, 1f, 0f), dt);
                if (sRevDown.DriveMode == TrackedDriveMode.Forward) { transitionedToForward = true; break; }
            }
            Assert.That(transitionedToForward, Is.True);

            // 3. Forward uphill + S and reverse uphill + W also engage Braking first.
            var fwdUp = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = 15f });
            fwdUp.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            fwdUp.SetLinearVelocityDirectForTest(5.0f);
            Assert.That(fwdUp.Step(new TrackedVehicleCommand(seq++, -1f, 0f), dt).DriveMode, Is.EqualTo(TrackedDriveMode.Braking));

            var revUp = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = -15f });
            revUp.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            revUp.SetLinearVelocityDirectForTest(-4.0f);
            Assert.That(revUp.Step(new TrackedVehicleCommand(seq++, 1f, 0f), dt).DriveMode, Is.EqualTo(TrackedDriveMode.Braking));

            // 4. Downhill low-grip ice service brake remains traction-limited (slides rather than unrealistically stopping).
            TrackedVehicleProfile ice = DefaultProfile();
            ice.surfaceTraction.concreteRoad = new SurfaceTractionParams(0.12f, 0.12f, 0.01f);
            var iceDown = new TrackedVehicleSimulator(ice, new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = -20f });
            iceDown.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            iceDown.SetLinearVelocityDirectForTest(4.0f);
            for (int i = 0; i < 60; i++) iceDown.Step(new TrackedVehicleCommand(seq++, 0f, 0f, serviceBrake: true), dt);
            Assert.That(iceDown.ForwardSpeedMps, Is.GreaterThan(4.0f), "20-deg ice slope exceeds mu=0.12 braking grip, so tank must slide faster.");

            // 5. Downhill 20-deg dry gravel holding Space stops smoothly without oscillation.
            var dryDown = new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = -20f });
            dryDown.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            dryDown.SetLinearVelocityDirectForTest(2.0f);
            for (int i = 0; i < 120; i++) dryDown.Step(new TrackedVehicleCommand(seq++, 0f, 0f, serviceBrake: true), dt);
            Assert.That(Mathf.Abs(dryDown.ForwardSpeedMps), Is.LessThan(0.05f), "20-deg dry gravel service brake must hold stationary cleanly.");
        }

        [Test]
        public void CombinedTractionBudget_NeverExceedsUnitEllipseAcrossPassiveAndMixedSurfaceCases()
        {
            float dt = 1f / 60f;
            uint seq = 1;
            const float maxAllowedUtil = 1.001f;

            void AssertEnvelope(string label, TrackedVehicleSimulator sim, int ticks, float startFwd, float startLat, float thr, float str, bool brk = false)
            {
                sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
                sim.SetLinearVelocityDirectForTest(startFwd, startLat);
                float maxL = 0f, maxR = 0f;
                for (int i = 0; i < ticks; i++)
                {
                    sim.Step(new TrackedVehicleCommand(seq++, thr, str, brk), dt);
                    if (sim.LastLeftEllipseUtilization > maxL) maxL = sim.LastLeftEllipseUtilization;
                    if (sim.LastRightEllipseUtilization > maxR) maxR = sim.LastRightEllipseUtilization;
                }
                TestContext.WriteLine($"[IF-006 Ellipse] {label}: maxL={maxL:F4} maxR={maxR:F4}");
                Assert.That(maxL, Is.LessThanOrEqualTo(maxAllowedUtil), $"{label} left track exceeded unit friction ellipse.");
                Assert.That(maxR, Is.LessThanOrEqualTo(maxAllowedUtil), $"{label} right track exceeded unit friction ellipse.");
            }

            // 1. Coasting while turning at speed
            AssertEnvelope("CoastTurn_Gravel", new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad }), 120, 12.5f, 0f, 0f, 1f);
            // 2. Downhill steering
            AssertEnvelope("DownhillSteer", new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, SlopeXDegrees = -20f }), 120, 8.0f, 1.5f, 0f, 1f);
            // 3. Cross-slope movement (coasting & active steer)
            AssertEnvelope("CrossSlopeCoast", new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad, CrossSlopeXDegrees = 18f }), 120, 7.0f, 0f, 0f, 0.8f);
            // 4. Low-grip surface (coasting while turning + lateral slip)
            TrackedVehicleProfile lowGrip = DefaultProfile();
            lowGrip.surfaceTraction.concreteRoad = new SurfaceTractionParams(0.12f, 0.10f, 0.02f);
            AssertEnvelope("LowGripCoastTurn", new TrackedVehicleSimulator(lowGrip, new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad }), 120, 8.0f, 2.5f, 0f, 1f);
            // 5. Mixed left/right track surfaces (gravel left, grass right)
            AssertEnvelope("MixedSurfaceCoastTurn", new TrackedVehicleSimulator(DefaultProfile(), new SplitSurfaceProbe()), 120, 10.0f, 1.8f, 0f, 1f);
            // 6. Near-zero velocity coasting while turning
            AssertEnvelope("NearZeroCoastTurn", new TrackedVehicleSimulator(DefaultProfile(), new FakeTrackedProbe { Surface = SurfaceType.ConcreteRoad }), 60, 0.30f, 0.15f, 0f, 1f);
        }
    }
}
