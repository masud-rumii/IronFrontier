using IronFrontier.Networking;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    /// <summary>
    /// Focused IF-008 geometry-stage regression tests verifying Abrams-specific profile isolation,
    /// semantic box-center bounds, 6-wheel contact mapping, collision envelopes, spawn separation,
    /// finite-rate rear-deck clearance (+1.0 deg), and network DTO/profile consistency.
    /// </summary>
    public sealed class AbramsGeometryProfileTests
    {
        private sealed class FlatProbe : ITrackedEnvironmentProbe
        {
            public float GroundY;
            public SurfaceType Surface = SurfaceType.DryEarth;
            public Bounds? BlockingBox;

            public bool TrySampleSinglePoint(Vector3 pos, bool allowFallbackCast, float minY, out float gy, out Vector3 gn)
            {
                gy = GroundY;
                gn = Vector3.up;
                return true;
            }

            public bool IsFootprintBlocked(Vector3 pos, float yaw, Vector3 halfExt, float collisionHeight)
            {
                if (!BlockingBox.HasValue) return false;
                Vector3 center = pos + Vector3.up * collisionHeight;
                Bounds query = new Bounds(center, halfExt * 2f);
                return BlockingBox.Value.Intersects(query);
            }

            public bool SweepBox(Vector3 origin, Vector3 halfExt, Vector3 dir, Quaternion ori, float maxDist, float minY, out float hitDist, out Vector3 hitNormal)
            {
                hitDist = maxDist;
                hitNormal = Vector3.up;
                if (!BlockingBox.HasValue) return false;
                // Sample along sweep direction against BlockingBox for deterministic test coverage
                for (int i = 0; i <= 16; i++)
                {
                    float d = maxDist * (i / 16f);
                    Bounds q = new Bounds(origin + dir.normalized * d, halfExt * 2f);
                    if (BlockingBox.Value.Intersects(q))
                    {
                        hitDist = d;
                        hitNormal = -dir.normalized;
                        return true;
                    }
                }
                return false;
            }

            public bool ProbeSteepPoint(Vector3 p, float refY, float minY, out Vector3 steepN)
            {
                steepN = Vector3.up;
                return false;
            }

            public bool TrySampleWheelGround(Vector3 mountPos, Vector3 castDir, float maxDist, float minY, bool fallback,
                out float hitDist, out Vector3 hitPt, out Vector3 hitNormal, out SurfaceType surf)
            {
                float d = (GroundY - mountPos.y) / castDir.y;
                if (d < 0f || d > maxDist)
                {
                    hitDist = maxDist;
                    hitPt = Vector3.zero;
                    hitNormal = Vector3.up;
                    surf = Surface;
                    return false;
                }
                hitDist = d;
                hitPt = mountPos + castDir * d;
                hitNormal = Vector3.up;
                surf = Surface;
                return true;
            }
        }

        [Test]
        public void PrototypeAndLegacyProfiles_RemainUnchanged()
        {
            var proto = new TrackedVehicleProfile();
            Assert.That(proto.footprintHalfWidthM, Is.EqualTo(1.75f).Within(0.0001f));
            Assert.That(proto.footprintHalfLengthM, Is.EqualTo(2.55f).Within(0.0001f));
            Assert.That(proto.trackSpacingM, Is.EqualTo(2.80f).Within(0.0001f));
            Assert.That(proto.trackLengthM, Is.EqualTo(4.60f).Within(0.0001f));
            Assert.That(proto.wheelRadiusM, Is.EqualTo(0.35f).Within(0.0001f));
            Assert.That(proto.collisionHeightM, Is.EqualTo(1.20f).Within(0.0001f));
            Assert.That(proto.collisionBoxHalfHeightM, Is.EqualTo(0.60f).Within(0.0001f));

            var protoTurret = new TurretAimProfile();
            Assert.That(protoTurret.rearDeckMinElevationDeg, Is.EqualTo(-2.0f).Within(0.0001f));

            var legacyCfg = new VehicleSimulationConfig();
            Assert.That(legacyCfg.footprintHalfWidth, Is.EqualTo(1.55f).Within(0.0001f));
            Assert.That(legacyCfg.footprintHalfLength, Is.EqualTo(2.25f).Within(0.0001f));
            Assert.That(legacyCfg.collisionHeight, Is.EqualTo(1.20f).Within(0.0001f));
            Assert.That(legacyCfg.collisionBoxHalfHeight, Is.EqualTo(0.60f).Within(0.0001f));
        }

        [Test]
        public void AbramsProfile_HasValidatedGeometryAndPreservesDrivingTuning()
        {
            var proto = new TrackedVehicleProfile();
            var abrams = TrackedVehicleProfile.CreateAbramsProfile();
            Assert.IsTrue(abrams.TryValidate(out string err), err);

            Assert.That(abrams.footprintHalfWidthM, Is.EqualTo(2.00f).Within(0.0001f));
            Assert.That(abrams.footprintHalfLengthM, Is.EqualTo(4.00f).Within(0.0001f));
            Assert.That(abrams.trackSpacingM, Is.EqualTo(3.13f).Within(0.0001f));
            Assert.That(abrams.trackLengthM, Is.EqualTo(4.53f).Within(0.0001f));
            Assert.That(abrams.wheelRadiusM, Is.EqualTo(0.427f).Within(0.0001f));
            Assert.That(abrams.wheelsPerSide, Is.EqualTo(6));

            // Semantic invariant: box spans [collisionHeight - halfHeight, collisionHeight + halfHeight]
            float boxBottom = abrams.collisionHeightM - abrams.collisionBoxHalfHeightM;
            float boxTop = abrams.collisionHeightM + abrams.collisionBoxHalfHeightM;
            Assert.That(boxBottom, Is.EqualTo(0.60f).Within(0.001f), "Must still catch 1.4m brake markers and low barriers.");
            Assert.That(boxTop, Is.EqualTo(1.80f).Within(0.001f), "Must cover 1.766m Abrams hull top.");

            // Unchanged driving feel parameters
            Assert.That(abrams.massKg, Is.EqualTo(proto.massKg));
            Assert.That(abrams.enginePowerHp, Is.EqualTo(proto.enginePowerHp));
            Assert.That(abrams.drivetrainEfficiency, Is.EqualTo(proto.drivetrainEfficiency));
            Assert.That(abrams.maxForwardSpeedMps, Is.EqualTo(proto.maxForwardSpeedMps));
            Assert.That(abrams.maxReverseSpeedMps, Is.EqualTo(proto.maxReverseSpeedMps));
            Assert.That(abrams.maxServiceBrakeForceN, Is.EqualTo(proto.maxServiceBrakeForceN));
            Assert.That(abrams.springStiffnessNPerM, Is.EqualTo(proto.springStiffnessNPerM));
            Assert.That(abrams.dampingNsPerM, Is.EqualTo(proto.dampingNsPerM));
            Assert.That(abrams.collisionSkinM, Is.EqualTo(proto.collisionSkinM));
        }

        [Test]
        public void AbramsProfile_WheelMountsAndSuspensionEquilibrium_MatchGeometry()
        {
            var abrams = TrackedVehicleProfile.CreateAbramsProfile();
            var probe = new FlatProbe { GroundY = 0f };
            var sim = new TrackedVehicleSimulator(abrams, probe);
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);

            // Verify 6 wheels/side lateral & longitudinal spans
            Vector3 l0 = sim.GetWheelLocalMount(0);
            Vector3 l5 = sim.GetWheelLocalMount(5);
            Vector3 r0 = sim.GetWheelLocalMount(6);
            Assert.That(r0.x - l0.x, Is.EqualTo(3.13f).Within(0.001f));
            Assert.That(l0.z - l5.z, Is.EqualTo(4.53f).Within(0.001f));

            // Footprint ground base Y remains 0.000 at equilibrium; all 12 wheels grounded
            Assert.That(sim.GetFootprint(1).Position.y, Is.EqualTo(0f).Within(0.005f));
            Assert.That(sim.GroundedWheelCount, Is.EqualTo(12));

            // Settle for 2 seconds with neutral input -> zero NaN, stable static sag
            float dt = abrams.FixedDeltaTime;
            TrackedVehicleStateSnapshot s = default;
            for (int i = 0; i < 120; i++)
            {
                s = sim.Step(new TrackedVehicleCommand((uint)(i + 1), 0f, 0f, false), dt);
            }
            Assert.IsTrue(s.IsValid);
            Assert.That(s.GroundedWheelCount, Is.EqualTo(12));
            Assert.That(s.Position.y, Is.EqualTo(abrams.RestRayLengthM - abrams.staticSagTargetM).Within(0.03f));
        }

        [Test]
        public void AbramsProfile_CollisionEnvelopeAndBrakeMarkerHeight_BlockCorrectly()
        {
            var abrams = TrackedVehicleProfile.CreateAbramsProfile();
            var cfg = abrams.ToFootprintConfig();
            Assert.That(cfg.footprintRadius, Is.EqualTo(Mathf.Sqrt(2f * 2f + 4f * 4f)).Within(0.001f));

            // Vehicle-to-vehicle head-on overlap vs clearance (two 8.0m-long Abrams hulls)
            var a = VehicleFootprint.FromPose(1, Vector3.zero, 0f, cfg);
            var bOverlap = VehicleFootprint.FromPose(2, new Vector3(0f, 0f, 7.95f), 0f, cfg);
            var bClear = VehicleFootprint.FromPose(2, new Vector3(0f, 0f, 8.10f), 0f, cfg);
            Assert.IsTrue(VehicleFootprintCollision.TryComputeOverlap(a, bOverlap, 0f, out float depthOverlap, out _));
            Assert.Greater(depthOverlap, 0f);
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(a, bClear, 0f, out _, out _));

            // Side-to-side (two 4.0m-wide Abrams hulls)
            var cOverlap = VehicleFootprint.FromPose(3, new Vector3(3.95f, 0f, 0f), 0f, cfg);
            var cClear = VehicleFootprint.FromPose(3, new Vector3(4.10f, 0f, 0f), 0f, cfg);
            Assert.IsTrue(VehicleFootprintCollision.TryComputeOverlap(a, cOverlap, 0f, out float sideDepth, out _));
            Assert.Greater(sideDepth, 0f);
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(a, cClear, 0f, out _, out _));

            // 1.4m tall brake marker (VehicleDynamicsTest height) must block Abrams hull box
            var markerProbe = new FlatProbe { BlockingBox = new Bounds(new Vector3(0f, 0.7f, 6.0f), new Vector3(0.35f, 1.4f, 0.35f)) };
            Assert.IsTrue(markerProbe.IsFootprintBlocked(new Vector3(0f, 0f, 2.5f), 0f, VehicleCollisionSolver.GetCollisionHalfExtents(cfg), cfg.collisionHeight));

            // Near-contact corner escape remains unblocked when retreating
            var cornerOther = new[] { VehicleFootprint.FromPose(2, new Vector3(4.02f, 0f, 8.02f), 15f, cfg) };
            int q = 0;
            VehicleMoveResult res = VehicleCollisionSolver.MoveWithObstacleSweep(cfg, new FlatProbe(), Vector3.zero, 0f, new Vector3(0f, 0f, -0.5f), 1, cornerOther, ref q);
            Assert.IsFalse(res.AnyBlocked);
            Assert.Less(res.Position.z, -0.4f);
        }

        [Test]
        public void AbramsProfile_TrackedNetworkSpawns_HaveFullRotationClearance()
        {
            var cfg = TrackedVehicleProfile.CreateAbramsProfile().ToFootprintConfig();
            Vector3[] spawns = { new Vector3(-10f, 0f, 0f), new Vector3(10f, 0f, 0f), new Vector3(0f, 0f, -14f) };

            // Every pair must stay strictly non-overlapping across arbitrary 360-degree spawn headings
            float[] yaws = { 0f, 45f, 90f, 135f, 180f, 270f };
            for (int i = 0; i < spawns.Length; i++)
            {
                for (int j = i + 1; j < spawns.Length; j++)
                {
                    foreach (float yi in yaws)
                    {
                        foreach (float yj in yaws)
                        {
                            var fa = VehicleFootprint.FromPose((ulong)(i + 1), spawns[i], yi, cfg);
                            var fb = VehicleFootprint.FromPose((ulong)(j + 1), spawns[j], yj, cfg);
                            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(fa, fb, 0f, out float ov, out _),
                                $"Overlap ({ov:F4}m) between spawn {i} ({yi} deg) and spawn {j} ({yj} deg).");
                        }
                    }
                }
            }
        }

        [Test]
        public void AbramsTurretProfile_RearDeckClearance_CoordinatesBothDirectionsWithoutSnapping()
        {
            var tp = TurretAimProfile.CreateAbramsProfile();
            Assert.IsTrue(tp.TryValidate(out string err), err);
            Assert.That(tp.rearDeckMinElevationDeg, Is.EqualTo(1.0f).Within(0.0001f));

            const float dt = 1f / 60f;
            float maxElevStep = tp.barrelElevationDegPerSec * dt + 0.001f;

            foreach (float targetYaw in new[] { 180f, 200f, 160f })
            {
                var sim = new TurretAimSimulator(tp);
                sim.ResetState(0f, 0f, -8f);
                float prevElev = sim.BarrelPitchLocalDeg;
                bool enteredRear = false;

                for (int tick = 0; tick < 600; tick++)
                {
                    TurretAimState st = sim.Step(0f, 0f, 0f, true, targetYaw, -8f, dt);
                    Assert.LessOrEqual(Mathf.Abs(st.BarrelPitchLocalDeg - prevElev), maxElevStep,
                        $"Barrel snapped during rear-deck crossing toward {targetYaw} deg at tick {tick}.");
                    prevElev = st.BarrelPitchLocalDeg;

                    float fromFront = Mathf.Abs(Mathf.DeltaAngle(0f, st.TurretYawLocalDeg));
                    if (fromFront >= tp.rearDeckStartYawDeg)
                    {
                        enteredRear = true;
                        Assert.GreaterOrEqual(st.BarrelPitchLocalDeg, tp.rearDeckMinElevationDeg - 0.01f,
                            "Barrel inside restricted sector dropped below +1.0 deg clearance limit.");
                    }
                }
                Assert.IsTrue(enteredRear, $"Turret failed to enter restricted sector toward {targetYaw} deg.");
                Assert.That(sim.BarrelPitchLocalDeg, Is.EqualTo(1.0f).Within(0.05f));

                // Traverse back to front (0 deg) and verify barrel depresses smoothly back to -8 deg
                for (int tick = 0; tick < 600; tick++)
                {
                    TurretAimState st = sim.Step(0f, 0f, 0f, true, 0f, -8f, dt);
                    Assert.LessOrEqual(Mathf.Abs(st.BarrelPitchLocalDeg - prevElev), maxElevStep);
                    prevElev = st.BarrelPitchLocalDeg;
                }
                Assert.That(sim.BarrelPitchLocalDeg, Is.EqualTo(-8.0f).Within(0.05f));
            }
        }

        [Test]
        public void AbramsProfile_ServerClientAndDtoRoundTrip_StayConsistent()
        {
            var probe = new FlatProbe { GroundY = 0f };
            var serverSim = new TrackedArticulatedVehicleSimulator(
                TrackedVehicleProfile.CreateAbramsProfile(),
                TurretAimProfile.CreateAbramsProfile(),
                probe);
            var replaySim = new TrackedArticulatedVehicleSimulator(
                TrackedVehicleProfile.CreateAbramsProfile(),
                TurretAimProfile.CreateAbramsProfile(),
                probe);

            serverSim.ResetState(new Vector3(-10f, 0f, 0f), 0f);
            replaySim.ResetState(new Vector3(-10f, 0f, 0f), 0f);

            const float dt = 1f / 60f;
            TrackedVehicleAimStateSnapshot sA = default;
            TrackedVehicleAimStateSnapshot sB = default;
            for (int i = 1; i <= 420; i++)
            {
                var cmd = new TrackedAimDriveCommand((uint)i, 0.8f, 0.25f, false, true, 180f, -8f);
                sA = serverSim.Step(in cmd, dt, 1, null);
                sB = replaySim.Step(in cmd, dt, 1, null);
            }

            Assert.That(Vector3.Distance(sA.Vehicle.Position, sB.Vehicle.Position), Is.LessThan(0.0001f));
            Assert.That(sA.Turret.BarrelPitchLocalDeg, Is.EqualTo(sB.Turret.BarrelPitchLocalDeg).Within(0.0001f));
            Assert.GreaterOrEqual(sA.Turret.BarrelPitchLocalDeg, 0.99f);

            Assert.IsTrue(TrackedVehicleStateNet.TryFromSnapshot(in sA, out TrackedVehicleStateNet dto));
            TrackedVehicleAimStateSnapshot decoded = dto.ToSnapshot();
            Assert.That(Vector3.Distance(decoded.Vehicle.Position, sA.Vehicle.Position), Is.LessThan(0.01f));
            Assert.That(decoded.Turret.TurretYawLocalDeg, Is.EqualTo(sA.Turret.TurretYawLocalDeg).Within(0.02f));
            Assert.That(decoded.Turret.BarrelPitchLocalDeg, Is.EqualTo(sA.Turret.BarrelPitchLocalDeg).Within(0.01f));
        }

        [Test]
        public void SessionSpawnSafety_UsesAbramsFootprintInsteadOfPrototypeDefaults()
        {
            // Verify Abrams (2.00 x 4.00m) vs prototype (1.75 x 2.55m) clearance gap caught in IF-008 disconnect-reconnect:
            // Two hulls nose-to-tail at 7.4m apart would falsely pass under 1.75x2.55m (sum=5.10m + 0.25m = 5.35m)
            // yet physically overlap by 0.60m under Abrams 2.00x4.00m (sum=8.00m + 0.25m = 8.25m).
            var protoCfg = new TrackedVehicleProfile().ToFootprintConfig();
            var abramsCfg = TrackedVehicleProfile.CreateAbramsProfile().ToFootprintConfig();
            var candProto = VehicleFootprint.FromPose(1, Vector3.zero, 0f, protoCfg);
            var occAbrams = VehicleFootprint.FromPose(2, new Vector3(0f, 0f, 7.4f), 0f, abramsCfg);
            Assert.IsFalse(VehicleFootprintCollision.TryComputeOverlap(candProto, occAbrams, 0.25f, out _, out _),
                "Prototype candidate box misses the overlap (why hardcoded 1.75x2.55 caused 0.66m spawn overlap).");

            var candAbrams = VehicleFootprint.FromPose(1, Vector3.zero, 0f, abramsCfg);
            Assert.IsTrue(VehicleFootprintCollision.TryComputeOverlap(candAbrams, occAbrams, 0.25f, out float ov, out _),
                "Abrams candidate box must reject occupied spawn.");
            Assert.Greater(ov, 0.5f);
        }

        [Test]
        public void AbramsHandlingPresets_ABC_AreIsolatedAndBalancedBIsResponsiveAndMonotonic()
        {
            var proto = new TrackedVehicleProfile();
            var a = TrackedVehicleProfile.CreateAbramsProfile(AbramsHandlingPreset.BaselineA);
            var b = TrackedVehicleProfile.CreateAbramsProfile(AbramsHandlingPreset.BalancedB);
            var c = TrackedVehicleProfile.CreateAbramsProfile(AbramsHandlingPreset.AgileC);
            var defAbrams = TrackedVehicleProfile.CreateAbramsProfile();
            Assert.That(defAbrams.movingSteerYawDamping, Is.EqualTo(c.movingSteerYawDamping).Within(0.0001f));
            Assert.That(defAbrams.maxTurnRateDegPerSec, Is.EqualTo(c.maxTurnRateDegPerSec).Within(0.0001f));
            Assert.IsTrue(a.TryValidate(out string ea), ea);
            Assert.IsTrue(b.TryValidate(out string eb), eb);
            Assert.IsTrue(c.TryValidate(out string ec), ec);

            // Prototype remains completely unchanged
            Assert.That(proto.movingSteerYawDamping, Is.EqualTo(1.45f).Within(0.001f));
            Assert.That(proto.highSpeedSteerScale, Is.EqualTo(0.58f).Within(0.001f));
            Assert.That(b.massKg, Is.EqualTo(a.massKg));
            Assert.That(b.enginePowerHp, Is.EqualTo(a.enginePowerHp));
            Assert.That(b.maxForwardSpeedMps, Is.EqualTo(a.maxForwardSpeedMps));
            Assert.That(b.maxReverseSpeedMps, Is.EqualTo(a.maxReverseSpeedMps));
            Assert.That(b.maxServiceBrakeForceN, Is.EqualTo(a.maxServiceBrakeForceN));

            const float dt = 1f / 60f;
            float[] speeds = { 5f, 10f, 20f, 30f, 40f, 44.5f };
            float prevRadiusB = 0f;
            foreach (float kmh in speeds)
            {
                (float rA, float t90A, float yawA) = MeasureTurn(a, kmh, SurfaceType.DryEarth, dt);
                (float rB, float t90B, float yawB) = MeasureTurn(b, kmh, SurfaceType.DryEarth, dt);
                (float rC, float t90C, float yawC) = MeasureTurn(c, kmh, SurfaceType.DryEarth, dt);

                Assert.Greater(yawB, yawA * 1.3f, $"Balanced B should turn noticeably faster than Baseline A at {kmh} km/h.");
                Assert.Less(t90B, t90A * 0.8f, $"Balanced B should complete 90-deg turn faster than A at {kmh} km/h.");
                Assert.Greater(yawC, yawB, $"Agile C should turn faster than Balanced B at {kmh} km/h.");
                Assert.Greater(rB, prevRadiusB, $"Balanced B turning radius must widen monotonically with speed at {kmh} km/h.");
                prevRadiusB = rB;
                Assert.IsFalse(float.IsNaN(rA) || float.IsNaN(rB) || float.IsNaN(rC));
            }

            // Low-grip stability check (no NaN, bounded lateral slip, finite yaw rate)
            var lowGrip = TrackedVehicleProfile.CreateAbramsProfile(AbramsHandlingPreset.BalancedB);
            lowGrip.surfaceTraction.dryEarth = new SurfaceTractionParams(0.25f, 0.22f, 0.03f);
            var lgSim = new TrackedVehicleSimulator(lowGrip, new FlatProbe { GroundY = 0f, Surface = SurfaceType.DryEarth });
            lgSim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            lgSim.SetLinearVelocityDirectForTest(10f);
            for (int i = 1; i <= 180; i++)
            {
                var s = lgSim.Step(new TrackedVehicleCommand((uint)i, 1f, 1f), dt);
                Assert.IsTrue(s.IsValid);
                Assert.Less(Mathf.Abs(s.LateralSpeedMps), 12f);
                Assert.LessOrEqual(Mathf.Abs(s.YawRateDegPerSec), lowGrip.maxTurnRateDegPerSec + 0.1f);
            }
        }

        [Test]
        public void AbramsCollisionBox_BlocksLowBarriersAtOrAbove060m_AndDocumentsLowerClearance()
        {
            var abrams = TrackedVehicleProfile.CreateAbramsProfile();
            var cfg = abrams.ToFootprintConfig();
            Vector3 halfExt = VehicleCollisionSolver.GetCollisionHalfExtents(cfg);

            // 0.80m low concrete barrier blocks [0.60..1.80m] box
            var lowBarrier = new FlatProbe { BlockingBox = new Bounds(new Vector3(0f, 0.40f, 6.0f), new Vector3(2.0f, 0.80f, 0.5f)) };
            Assert.IsTrue(lowBarrier.IsFootprintBlocked(new Vector3(0f, 0f, 2.5f), 0f, halfExt, cfg.collisionHeight));

            // 1.40m brake marker blocks box
            var marker = new FlatProbe { BlockingBox = new Bounds(new Vector3(0f, 0.70f, 6.0f), new Vector3(0.35f, 1.40f, 0.35f)) };
            Assert.IsTrue(marker.IsFootprintBlocked(new Vector3(0f, 0f, 2.5f), 0f, halfExt, cfg.collisionHeight));

            // 2.40m cover block blocks box
            var cover = new FlatProbe { BlockingBox = new Bounds(new Vector3(0f, 1.20f, 6.0f), new Vector3(3.0f, 2.40f, 1.5f)) };
            Assert.IsTrue(cover.IsFootprintBlocked(new Vector3(0f, 0f, 2.5f), 0f, halfExt, cfg.collisionHeight));

            // 0.40m curb sits below the 0.60m intentional bump-clearance floor (documented limitation)
            var lowCurb = new FlatProbe { BlockingBox = new Bounds(new Vector3(0f, 0.20f, 6.0f), new Vector3(3.0f, 0.40f, 0.5f)) };
            Assert.IsFalse(lowCurb.IsFootprintBlocked(new Vector3(0f, 0f, 2.5f), 0f, halfExt, cfg.collisionHeight));
        }

        private static (float radius, float t90, float steadyYaw) MeasureTurn(TrackedVehicleProfile prof, float kmh, SurfaceType surf, float dt)
        {
            var sim = new TrackedVehicleSimulator(prof, new FlatProbe { GroundY = 0f, Surface = surf });
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            float targetMps = kmh / 3.6f;
            sim.SetLinearVelocityDirectForTest(targetMps);
            float accum = 0f, t90 = -1f, yawSum = 0f;
            for (int i = 1; i <= 360; i++)
            {
                float thr = kmh >= 43f ? 1f : Mathf.Clamp(0.75f + (targetMps - sim.ForwardSpeedMps) * 0.35f, 0.15f, 1f);
                var s = sim.Step(new TrackedVehicleCommand((uint)i, thr, 1f), dt);
                float yr = Mathf.Abs(s.YawRateDegPerSec);
                accum += yr * dt;
                if (t90 < 0f && accum >= 90f) t90 = i * dt;
                if (i > 150 && i <= 180) yawSum += yr;
            }
            float steadyYaw = yawSum / 30f;
            float r = Mathf.Abs(sim.ForwardSpeedMps) / (steadyYaw * Mathf.Deg2Rad);
            return (r, t90, steadyYaw);
        }
    }
}
