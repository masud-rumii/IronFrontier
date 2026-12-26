using System;
using IronFrontier.Networking;
using IronFrontier.Simulation;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class TrackedTurretAndNetworkTests
    {
        private sealed class FlatProbe : ITrackedEnvironmentProbe
        {
            public float GroundY;
            public Vector3 GroundNormal = Vector3.up;
            public SurfaceType Surface = SurfaceType.ConcreteRoad;

            public bool TrySampleSinglePoint(Vector3 pos, bool allowFallbackCast, float minY, out float gy, out Vector3 gn)
            {
                gy = GroundY;
                gn = GroundNormal;
                return true;
            }

            public bool IsFootprintBlocked(Vector3 pos, float yaw, Vector3 halfExt, float h) => false;

            public bool SweepBox(Vector3 origin, Vector3 halfExt, Vector3 dir, Quaternion ori, float maxDist, float minY, out float hitDist, out Vector3 hitNormal)
            {
                hitDist = maxDist;
                hitNormal = Vector3.up;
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
                // Plane intersection at y = GroundY
                float denom = castDir.y;
                if (Mathf.Abs(denom) < 0.0001f)
                {
                    hitDist = maxDist;
                    hitPt = Vector3.zero;
                    hitNormal = GroundNormal;
                    surf = Surface;
                    return false;
                }
                float d = (GroundY - mountPos.y) / denom;
                if (d < 0f || d > maxDist)
                {
                    hitDist = maxDist;
                    hitPt = Vector3.zero;
                    hitNormal = GroundNormal;
                    surf = Surface;
                    return false;
                }
                hitDist = d;
                hitPt = mountPos + castDir * d;
                hitNormal = GroundNormal;
                surf = Surface;
                return true;
            }
        }

        [Test]
        public void TurretAimProfile_RejectsInvalidValues()
        {
            var p = new TurretAimProfile();
            Assert.IsTrue(p.TryValidate(out string err), err);

            p.turretTraverseDegPerSec = 0f;
            Assert.IsFalse(p.TryValidate(out _));
            Assert.Throws<ArgumentException>(() => new TurretAimSimulator(p));

            p = new TurretAimProfile { barrelElevationDegPerSec = float.NaN };
            Assert.IsFalse(p.TryValidate(out _));

            p = new TurretAimProfile { minBarrelElevationDeg = 5f, maxBarrelElevationDeg = 10f };
            Assert.IsFalse(p.TryValidate(out _));

            p = new TurretAimProfile { rearDeckMinElevationDeg = -20f };
            Assert.IsFalse(p.TryValidate(out _));
        }

        [Test]
        public void TurretAimSimulator_RespectsFiniteTraverseAndElevationRates()
        {
            var sim = new TurretAimSimulator(new TurretAimProfile
            {
                turretTraverseDegPerSec = 30f,
                barrelElevationDegPerSec = 12f,
                minBarrelElevationDeg = -8f,
                maxBarrelElevationDeg = 20f
            });
            sim.ResetState(0f, 0f, 0f);

            const float dt = 1f / 60f;
            TurretAimState s = sim.Step(0f, 0f, 0f, true, 90f, 20f, dt);
            Assert.That(s.TurretYawLocalDeg, Is.EqualTo(0.5f).Within(0.01f), "30 deg/s * 1/60s = 0.5 deg/tick");
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(0.2f).Within(0.01f), "12 deg/s * 1/60s = 0.2 deg/tick");
            Assert.IsFalse(s.IsAligned);

            // After 3 seconds (180 ticks), turret should reach 90 deg and barrel 20 deg.
            for (int i = 1; i < 180; i++)
            {
                s = sim.Step(0f, 0f, 0f, true, 90f, 20f, dt);
            }
            Assert.That(s.TurretYawLocalDeg, Is.EqualTo(90f).Within(0.05f));
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(20f).Within(0.05f));
            Assert.IsTrue(s.IsAligned);
        }

        [Test]
        public void TurretAimSimulator_PositiveElevationRaisesBarrelWorldY()
        {
            Vector3 level = TurretAimSimulator.GetBarrelWorldDirection(0f, 0f, 0f, 0f, 0f);
            Vector3 elevated = TurretAimSimulator.GetBarrelWorldDirection(0f, 0f, 0f, 0f, 15f);
            Vector3 depressed = TurretAimSimulator.GetBarrelWorldDirection(0f, 0f, 0f, 0f, -8f);

            Assert.That(level.y, Is.EqualTo(0f).Within(0.001f));
            Assert.That(elevated.y, Is.GreaterThan(0.25f), "Positive barrel pitch MUST lift barrel UP (+Y).");
            Assert.That(depressed.y, Is.LessThan(-0.13f), "Negative barrel pitch MUST depress barrel DOWN (-Y).");
            Assert.That(TurretAimSimulator.DirectionFromWorldAngles(0f, 15f).y, Is.EqualTo(elevated.y).Within(0.001f));
        }

        [Test]
        public void TurretAimSimulator_ShortestArcWrapAndExact180Deterministic()
        {
            Assert.That(TurretAimSimulator.ComputeShortestYawDelta(355f, 5f), Is.EqualTo(10f).Within(0.001f));
            Assert.That(TurretAimSimulator.ComputeShortestYawDelta(5f, 355f), Is.EqualTo(-10f).Within(0.001f));
            Assert.That(TurretAimSimulator.ComputeShortestYawDelta(0f, 180f), Is.EqualTo(180f).Within(0.001f));
            Assert.That(TurretAimSimulator.ComputeShortestYawDelta(90f, 270f), Is.EqualTo(180f).Within(0.001f));

            var sim = new TurretAimSimulator();
            sim.ResetState(0f, 358f, 0f);
            TurretAimState s = sim.Step(0f, 0f, 0f, true, 4f, 0f, 0.25f);
            Assert.That(s.TurretYawLocalDeg, Is.EqualTo(4f).Within(0.05f), "Should wrap shortest arc across 0/360.");

            sim.ResetState(0f, 0f, 0f);
            s = sim.Step(0f, 0f, 0f, true, 180f, 0f, 1f / 60f);
            Assert.That(s.TurretYawLocalDeg, Is.GreaterThan(0f).And.LessThan(1f), "Exact 180 must deterministically traverse clockwise (+yaw).");
        }

        [Test]
        public void TurretAimSimulator_MechanicalLimitsAndRearDeckSelfClearance()
        {
            var sim = new TurretAimSimulator();
            // Front sector allows full -8 deg depression.
            sim.ResetState(0f, 0f, 0f);
            TurretAimState s = default;
            for (int i = 0; i < 120; i++) s = sim.Step(0f, 0f, 0f, true, 0f, -25f, 1f / 60f);
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(-8f).Within(0.01f));
            Assert.IsTrue(s.AtElevationLimit);
            Assert.IsFalse(s.AtSelfClearanceLimit);

            // Rear deck sector (>= 145 deg from front) clamps depression to -2 deg.
            sim.ResetState(0f, 175f, 0f);
            for (int i = 0; i < 120; i++) s = sim.Step(0f, 0f, 0f, true, 175f, -8f, 1f / 60f);
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(-2f).Within(0.01f));
            Assert.IsTrue(s.AtSelfClearanceLimit);
            Assert.IsTrue(s.AtElevationLimit);
        }

        [Test]
        public void TurretAimSimulator_WorldSpaceStabilizationAcrossHullYawPitchRoll()
        {
            var sim = new TurretAimSimulator();
            sim.ResetState(0f, 0f, 0f);
            // Desired world direction: yaw 25 deg, pitch +6 deg.
            const float targetYaw = 25f;
            const float targetPitch = 6f;
            // Hull rotates right +20 deg, pitches nose UP (-5 Unity X), rolls right (-6 Unity Z).
            TurretAimState s = default;
            for (int i = 0; i < 180; i++)
            {
                s = sim.Step(-5f, 20f, -6f, true, targetYaw, targetPitch, 1f / 60f);
            }

            Vector3 desiredWorld = TurretAimSimulator.DirectionFromWorldAngles(targetYaw, targetPitch);
            Vector3 actualWorld = TurretAimSimulator.GetBarrelWorldDirection(-5f, 20f, -6f, s.TurretYawLocalDeg, s.BarrelPitchLocalDeg);
            Assert.That(Vector3.Angle(actualWorld, desiredWorld), Is.LessThan(0.5f));
            Assert.IsTrue(s.IsAligned);
        }

        [Test]
        public void TurretAimSimulator_AbsentAimPreservesLastValidDirection()
        {
            var sim = new TurretAimSimulator();
            sim.ResetState(0f, 0f, 0f);
            for (int i = 0; i < 60; i++) sim.Step(0f, 0f, 0f, true, 40f, 5f, 1f / 60f);
            float keptYaw = sim.DesiredAimYawWorldDeg;
            float keptPitch = sim.DesiredAimPitchWorldDeg;

            // Send absent aim (hasNewAimTarget = false) with bogus angles; desired aim must remain preserved.
            TurretAimState s = sim.Step(0f, 0f, 0f, false, 299f, -44f, 1f / 60f);
            Assert.That(s.DesiredAimYawWorldDeg, Is.EqualTo(keptYaw).Within(0.001f));
            Assert.That(s.DesiredAimPitchWorldDeg, Is.EqualTo(keptPitch).Within(0.001f));
        }

        [Test]
        public void CommandValidator_EnforcesOwnershipRangesWrapSeqRateAndStaleTimeout()
        {
            var val = new TrackedVehicleCommandValidator(maxCommandsPerSecond: 120, staleInputTimeoutSeconds: 0.25);

            // Wrong owner
            Assert.IsFalse(val.Validate(2UL, 1UL, new TrackedAimDriveCommand(1, 0f, 0f, false, true, 10f, 0f), 1.0, out _, out var r));
            Assert.AreEqual(CommandRejectReason.UnauthorizedOwner, r);

            // Non-finite
            Assert.IsFalse(val.Validate(1UL, 1UL, new TrackedAimDriveCommand(1, float.NaN, 0f, false, false, 0f, 0f), 1.0, out _, out r));
            Assert.AreEqual(CommandRejectReason.NonFiniteValue, r);
            Assert.IsFalse(val.Validate(1UL, 1UL, new TrackedAimDriveCommand(1, 0f, 0f, false, true, 0f, float.PositiveInfinity), 1.0, out _, out r));
            Assert.AreEqual(CommandRejectReason.NonFiniteValue, r);

            // Out of range
            Assert.IsFalse(val.Validate(1UL, 1UL, new TrackedAimDriveCommand(1, 1.5f, 0f, false, false, 0f, 0f), 1.0, out _, out r));
            Assert.AreEqual(CommandRejectReason.OutOfRange, r);
            Assert.IsFalse(val.Validate(1UL, 1UL, new TrackedAimDriveCommand(1, 0f, 0f, false, true, 0f, 95f), 1.0, out _, out r));
            Assert.AreEqual(CommandRejectReason.OutOfRange, r);

            // Wrap-safe sequence near uint.MaxValue
            Assert.IsTrue(val.Validate(1UL, 1UL, new TrackedAimDriveCommand(uint.MaxValue - 1, 0.5f, 0f, false, true, 30f, 4f), 1.0, out _, out r));
            Assert.IsTrue(val.Validate(1UL, 1UL, new TrackedAimDriveCommand(2, 0.5f, 0f, false, true, 35f, 4f), 1.05, out _, out r));
            // Duplicate / stale rejected
            Assert.IsFalse(val.Validate(1UL, 1UL, new TrackedAimDriveCommand(2, 0.5f, 0f, false, true, 35f, 4f), 1.1, out _, out r));
            Assert.AreEqual(CommandRejectReason.StaleOrDuplicateSequence, r);

            // Stale timeout after 0.25s without commands
            Assert.IsFalse(val.IsInputStale(1.2));
            Assert.IsTrue(val.IsInputStale(1.4));

            // Rate limit burst
            uint seq = 10;
            int rateRej = 0;
            for (int i = 0; i < 160; i++)
            {
                if (!val.Validate(1UL, 1UL, new TrackedAimDriveCommand(seq++, 0f, 0f, false, false, 0f, 0f), 1.1, out _, out r) &&
                    r == CommandRejectReason.RateLimited)
                {
                    rateRej++;
                }
            }
            Assert.Greater(rateRej, 0);
        }

        [Test]
        public void SharedOfflineAndServerSimulation_ProduceIdenticalState()
        {
            var probeA = new FlatProbe();
            var probeB = new FlatProbe();
            var simA = new TrackedArticulatedVehicleSimulator(new TrackedVehicleProfile(), new TurretAimProfile(), probeA);
            var simB = new TrackedArticulatedVehicleSimulator(new TrackedVehicleProfile(), new TurretAimProfile(), probeB);
            var localAuth = new TrackedArticulatedLocalAuthority(simA);

            localAuth.ResetVehicle(Vector3.zero, 15f, snapToStaticSag: true);
            simB.ResetState(Vector3.zero, 15f, snapToStaticSag: true);

            const float dt = 1f / 60f;
            for (int i = 1; i <= 180; i++)
            {
                var cmd = new TrackedAimDriveCommand((uint)i, 0.7f, Mathf.Sin(i * 0.05f) * 0.35f, false, true, (i * 1.5f) % 360f, Mathf.Sin(i * 0.04f) * 10f);
                var sA = localAuth.StepFixed(in cmd, 1UL);
                var sB = simB.Step(in cmd, dt, 1UL);
                Assert.That((sA.Position - sB.Position).magnitude, Is.LessThan(0.0001f));
                Assert.That(sA.YawDegrees, Is.EqualTo(sB.YawDegrees).Within(0.0001f));
                Assert.That(sA.Turret.TurretYawLocalDeg, Is.EqualTo(sB.Turret.TurretYawLocalDeg).Within(0.0001f));
                Assert.That(sA.Turret.BarrelPitchLocalDeg, Is.EqualTo(sB.Turret.BarrelPitchLocalDeg).Within(0.0001f));
            }
        }

        [Test]
        public void NetworkDtos_MatchExactFastBufferWriterByteSizesAndQuantizationBounds()
        {
            var cmd = TrackedVehicleCommandNet.FromCommand(new TrackedAimDriveCommand(42u, 0.75f, -0.25f, true, true, 123.4f, 7.5f));
            using (var w = new FastBufferWriter(128, Allocator.Temp))
            {
                w.WriteNetworkSerializable(in cmd);
                Assert.AreEqual(TrackedVehicleCommandNet.SerializedByteSize, w.Length,
                    $"Command DTO serialized length must match constant ({TrackedVehicleCommandNet.SerializedByteSize} B).");
                Assert.AreEqual(21, w.Length);
            }

            var probe = new FlatProbe();
            var sim = new TrackedArticulatedVehicleSimulator(new TrackedVehicleProfile(), new TurretAimProfile(), probe);
            sim.ResetState(new Vector3(12.34f, 0f, -56.78f), 359.5f, snapToStaticSag: true);
            var orig = sim.Step(new TrackedAimDriveCommand(7u, 0.6f, 0.2f, false, true, 359.8f, 11.2f), 1f / 60f, 1UL);

            Assert.IsTrue(TrackedVehicleStateNet.TryFromSnapshot(in orig, out TrackedVehicleStateNet dto));
            using (var w = new FastBufferWriter(256, Allocator.Temp))
            {
                w.WriteNetworkSerializable(in dto);
                Assert.AreEqual(TrackedVehicleStateNet.SerializedByteSize, w.Length,
                    $"State DTO serialized length must match constant ({TrackedVehicleStateNet.SerializedByteSize} B).");
                Assert.AreEqual(61, w.Length);

                using var r = new FastBufferReader(w, Allocator.Temp);
                r.ReadNetworkSerializable(out TrackedVehicleStateNet roundDto);
                Assert.AreEqual(dto, roundDto);
                TrackedVehicleAimStateSnapshot round = roundDto.ToSnapshot();
                Assert.That((round.Position - orig.Position).magnitude, Is.LessThan(0.001f));
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(round.YawDegrees, orig.YawDegrees)), Is.LessThan(0.02f));
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(round.Turret.TurretYawLocalDeg, orig.Turret.TurretYawLocalDeg)), Is.LessThan(0.02f));
                Assert.That(Mathf.Abs(round.Turret.BarrelPitchLocalDeg - orig.Turret.BarrelPitchLocalDeg), Is.LessThan(0.01f));
                Assert.That(Mathf.Abs(round.Vehicle.Wheels.C0 - orig.Vehicle.Wheels.C0), Is.LessThan(0.002f));
            }

            // Non-finite state rejected
            var badVs = new TrackedVehicleStateSnapshot(1, 1, new Vector3(float.NaN, 0f, 0f), 0, 0, 0, Vector3.zero, 0, 0, 0, 0, 0, 0, 0, SurfaceType.ConcreteRoad, TrackedDriveMode.Coast, 12, false, false, false, 0, 0, default, true);
            var badSnap = new TrackedVehicleAimStateSnapshot(in badVs, orig.Turret);
            Assert.IsFalse(TrackedVehicleStateNet.TryFromSnapshot(in badSnap, out _));
        }

        [Test]
        public void SnapshotInterpolator_HandlesOrderWrapUnderflowOverflowAndCoherentLerp()
        {
            var interp = new TrackedSnapshotInterpolator();
            Assert.IsFalse(interp.Evaluate(1.0, out _));

            TrackedVehicleAimStateSnapshot MakeSnap(uint tick, float z, float yaw, float turretYaw, float barrelPitch)
            {
                TrackedWheelTelemetry12 w = default;
                w.GroundedMask = 0x0FFF;
                w.SetCompression(0, 0.12f);
                var vs = new TrackedVehicleStateSnapshot(tick, tick, new Vector3(0, 0, z), yaw, 0, 0, Vector3.forward * 2f, 2f, 0, 0, 2f, 2f, 0.3f, 0, SurfaceType.ConcreteRoad, TrackedDriveMode.Forward, 12, false, false, false, 440000, 0, in w, true);
                var ts = new TurretAimState(turretYaw, barrelPitch, turretYaw, barrelPitch, 0f, true, false, false, true);
                return new TrackedVehicleAimStateSnapshot(in vs, in ts);
            }

            // Wrap-safe push near uint.MaxValue
            Assert.IsTrue(interp.Push(MakeSnap(uint.MaxValue, 0f, 358f, 356f, 0f), 1.0));
            // Duplicate / stale rejected
            Assert.IsFalse(interp.Push(MakeSnap(uint.MaxValue, 99f, 0f, 0f, 0f), 1.1));
            Assert.IsFalse(interp.Push(MakeSnap(uint.MaxValue - 1, 99f, 0f, 0f, 0f), 1.2));
            // Wrapped newer tick accepted
            Assert.IsTrue(interp.Push(MakeSnap(1, 2f, 2f, 4f, 10f), 2.0));

            // Coherent midpoint lerp (all parts share t = 0.5, wrap-safe!)
            Assert.IsTrue(interp.Evaluate(1.5, out var mid));
            Assert.That(mid.Position.z, Is.EqualTo(1f).Within(0.01f));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(mid.YawDegrees, 0f)), Is.LessThan(0.1f));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(mid.Turret.TurretYawLocalDeg, 0f)), Is.LessThan(0.1f));
            Assert.That(mid.Turret.BarrelPitchLocalDeg, Is.EqualTo(5f).Within(0.01f));

            // Underflow clamps to oldest; overflow clamps to newest
            Assert.IsTrue(interp.Evaluate(0.0, out var under));
            Assert.That(under.Position.z, Is.EqualTo(0f).Within(0.001f));
            Assert.IsTrue(interp.Evaluate(10.0, out var over));
            Assert.That(over.Position.z, Is.EqualTo(2f).Within(0.001f));

            // Overflow ring (> 16 entries) stays bounded
            for (uint t = 2; t <= 30; t++) interp.Push(MakeSnap(t, t, 0f, 0f, 0f), 2.0 + t * 0.1);
            Assert.AreEqual(16, interp.BufferedCount);

            interp.Reset();
            Assert.IsFalse(interp.HasSample);
            Assert.AreEqual(0, interp.BufferedCount);
        }

        [Test]
        public void ArticulatedSimulator_ZeroSteadyStateHeapAllocations()
        {
            var probe = new FlatProbe();
            var sim = new TrackedArticulatedVehicleSimulator(new TrackedVehicleProfile(), new TurretAimProfile(), probe);
            sim.ResetState(Vector3.zero, 0f, snapToStaticSag: true);
            var cmd = new TrackedAimDriveCommand(1u, 0.5f, 0.1f, false, true, 45f, 6f);
            // Warmup
            for (int i = 0; i < 30; i++) sim.Step(in cmd, 1f / 60f, 1UL);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 120; i++) sim.Step(in cmd, 1f / 60f, 1UL);
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0L, alloc, $"Articulated tracked simulation must allocate 0 bytes in steady state, got {alloc}.");
        }

        [Test]
        public void ReticleStatusPriority_AmberOverridesGreenAndWhiteInAllWarningStates()
        {
            var alignedClear = new TurretAimState(0f, 0f, 0f, 0f, 0.1f, isAligned: true, atElevationLimit: false, atSelfClearanceLimit: false, isValid: true);
            var aligning = new TurretAimState(0f, 0f, 20f, 0f, 20f, isAligned: false, atElevationLimit: false, atSelfClearanceLimit: false, isValid: true);
            var alignedElevLim = new TurretAimState(0f, 20f, 0f, 25f, 0.2f, isAligned: true, atElevationLimit: true, atSelfClearanceLimit: false, isValid: true);
            var alignedDeckLim = new TurretAimState(175f, -2f, 175f, -8f, 0.2f, isAligned: true, atElevationLimit: true, atSelfClearanceLimit: true, isValid: true);

            // 1. Valid direction alignment without warning => GREEN (DIRECTION ALIGNED)
            var ok = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in alignedClear, obstructed: false, behindOrOffscreen: false);
            Assert.AreEqual(IronFrontier.UI.TrackedReticleVisualStatus.DirectionAligned, ok.Status);
            Assert.AreEqual(IronFrontier.UI.TrackedAimHud.ReticleGreenColor, ok.Color);
            Assert.AreEqual("DIRECTION ALIGNED", ok.Label);

            // 2. Direction aligned BUT obstructed => AMBER (OBSTRUCTED) -- fixes architect-reported precedence defect!
            var obsAligned = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in alignedClear, obstructed: true, behindOrOffscreen: false);
            Assert.AreEqual(IronFrontier.UI.TrackedReticleVisualStatus.Warning, obsAligned.Status);
            Assert.AreEqual(IronFrontier.UI.TrackedAimHud.ReticleAmberColor, obsAligned.Color);
            Assert.AreEqual("OBSTRUCTED", obsAligned.Label);

            // 3. Direction aligned BUT elevation limit => AMBER (ELEVATION LIMIT)
            var elevWarn = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in alignedElevLim, obstructed: false, behindOrOffscreen: false);
            Assert.AreEqual(IronFrontier.UI.TrackedReticleVisualStatus.Warning, elevWarn.Status);
            Assert.AreEqual(IronFrontier.UI.TrackedAimHud.ReticleAmberColor, elevWarn.Color);
            Assert.AreEqual("ELEVATION LIMIT", elevWarn.Label);

            // 4. Direction aligned BUT rear-deck clearance limit => AMBER (REAR-DECK LIMIT)
            var deckWarn = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in alignedDeckLim, obstructed: false, behindOrOffscreen: false);
            Assert.AreEqual(IronFrontier.UI.TrackedReticleVisualStatus.Warning, deckWarn.Status);
            Assert.AreEqual(IronFrontier.UI.TrackedAimHud.ReticleAmberColor, deckWarn.Color);
            Assert.AreEqual("REAR-DECK LIMIT", deckWarn.Label);

            // 5. Direction aligned BUT off-screen/behind-camera => AMBER (OFF-SCREEN)
            var offWarn = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in alignedClear, obstructed: false, behindOrOffscreen: true);
            Assert.AreEqual(IronFrontier.UI.TrackedReticleVisualStatus.Warning, offWarn.Status);
            Assert.AreEqual(IronFrontier.UI.TrackedAimHud.ReticleAmberColor, offWarn.Color);
            Assert.AreEqual("OFF-SCREEN", offWarn.Label);

            // 6. Still aligning, no warnings => WHITE (ALIGNING)
            var slew = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in aligning, obstructed: false, behindOrOffscreen: false);
            Assert.AreEqual(IronFrontier.UI.TrackedReticleVisualStatus.Aligning, slew.Status);
            Assert.AreEqual(IronFrontier.UI.TrackedAimHud.ReticleWhiteColor, slew.Color);
            Assert.AreEqual("ALIGNING", slew.Label);

            // 7. Still aligning AND obstructed => AMBER (OBSTRUCTED) beats WHITE
            var obsSlew = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in aligning, obstructed: true, behindOrOffscreen: false);
            Assert.AreEqual(IronFrontier.UI.TrackedReticleVisualStatus.Warning, obsSlew.Status);
            Assert.AreEqual(IronFrontier.UI.TrackedAimHud.ReticleAmberColor, obsSlew.Color);
            Assert.AreEqual("OBSTRUCTED", obsSlew.Label);

            // 8. Obstruction + limit + off-screen simultaneously => AMBER (OBSTRUCTED primary) with all warning flags preserved
            var multi = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in alignedDeckLim, obstructed: true, behindOrOffscreen: true);
            Assert.AreEqual(IronFrontier.UI.TrackedReticleVisualStatus.Warning, multi.Status);
            Assert.AreEqual(IronFrontier.UI.TrackedAimHud.ReticleAmberColor, multi.Color);
            Assert.AreEqual("OBSTRUCTED", multi.Label);
            Assert.IsTrue(multi.IsObstructed && multi.IsMechanicalLimit && multi.IsOffscreen);
        }

        [Test]
        public void TurretAimSimulator_RearDeckBoundaryCrossingClockwiseAndRelease_NeverSnapsBarrel()
        {
            const float dt = 1f / 60f;
            float maxPitchStep = 12f * dt + 0.002f;
            var sim = new TurretAimSimulator();
            sim.ResetState(0f, 140f, -8f);

            float prevBarrel = -8f;
            TurretAimState s = sim.CurrentState;
            for (int i = 0; i < 240; i++)
            {
                s = sim.Step(0f, 0f, 0f, true, 175f, -8f, dt);
                float barrelDelta = Mathf.Abs(s.BarrelPitchLocalDeg - prevBarrel);
                Assert.That(barrelDelta, Is.LessThanOrEqualTo(maxPitchStep),
                    $"Tick {i}: barrel snapped by {barrelDelta:F4} deg (> {maxPitchStep:F4} deg limit) crossing clockwise into rear-deck sector.");
                if (Mathf.Abs(Mathf.DeltaAngle(0f, s.TurretYawLocalDeg)) >= 145f)
                {
                    Assert.That(s.BarrelPitchLocalDeg, Is.GreaterThanOrEqualTo(-2.01f),
                        $"Tick {i}: self-hull clearance violated at yaw={s.TurretYawLocalDeg:F2}, barrel={s.BarrelPitchLocalDeg:F2}");
                }
                prevBarrel = s.BarrelPitchLocalDeg;
            }
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(s.TurretYawLocalDeg, 175f)), Is.LessThan(0.5f), "Must traverse into rear deck without deadlock.");
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(-2f).Within(0.05f));

            // Release back outside rear deck (counterclockwise exit) and confirm smooth depression to -8 deg.
            for (int i = 0; i < 240; i++)
            {
                s = sim.Step(0f, 0f, 0f, true, 120f, -8f, dt);
                float barrelDelta = Mathf.Abs(s.BarrelPitchLocalDeg - prevBarrel);
                Assert.That(barrelDelta, Is.LessThanOrEqualTo(maxPitchStep), $"Exit tick {i}: barrel snapped by {barrelDelta:F4} deg.");
                prevBarrel = s.BarrelPitchLocalDeg;
            }
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(s.TurretYawLocalDeg, 120f)), Is.LessThan(0.5f));
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(-8f).Within(0.05f));
        }

        [Test]
        public void TurretAimSimulator_RearDeckBoundaryCrossingCounterclockwiseAndExact180_NeverSnapsBarrel()
        {
            const float dt = 1f / 60f;
            float maxPitchStep = 12f * dt + 0.002f;
            var sim = new TurretAimSimulator();

            // Counterclockwise entry (220 -> 185 deg) & exit (185 -> 240 deg)
            sim.ResetState(0f, 220f, -8f);
            float prevBarrel = -8f;
            TurretAimState s = sim.CurrentState;
            for (int i = 0; i < 240; i++)
            {
                s = sim.Step(0f, 0f, 0f, true, 185f, -8f, dt);
                Assert.That(Mathf.Abs(s.BarrelPitchLocalDeg - prevBarrel), Is.LessThanOrEqualTo(maxPitchStep));
                if (Mathf.Abs(Mathf.DeltaAngle(0f, s.TurretYawLocalDeg)) >= 145f)
                {
                    Assert.That(s.BarrelPitchLocalDeg, Is.GreaterThanOrEqualTo(-2.01f));
                }
                prevBarrel = s.BarrelPitchLocalDeg;
            }
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(s.TurretYawLocalDeg, 185f)), Is.LessThan(0.5f));
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(-2f).Within(0.05f));

            // Mid-climb reversal test: cancel entering rear deck halfway up and confirm smooth return.
            sim.ResetState(0f, 144f, -8f);
            prevBarrel = -8f;
            for (int i = 0; i < 15; i++)
            {
                s = sim.Step(0f, 0f, 0f, true, 170f, -8f, dt);
                Assert.That(Mathf.Abs(s.BarrelPitchLocalDeg - prevBarrel), Is.LessThanOrEqualTo(maxPitchStep));
                prevBarrel = s.BarrelPitchLocalDeg;
            }
            Assert.That(s.BarrelPitchLocalDeg, Is.GreaterThan(-7.5f).And.LessThan(-2.5f), "Barrel should be mid-climb at boundary.");
            for (int i = 0; i < 120; i++)
            {
                s = sim.Step(0f, 0f, 0f, true, 100f, -8f, dt);
                Assert.That(Mathf.Abs(s.BarrelPitchLocalDeg - prevBarrel), Is.LessThanOrEqualTo(maxPitchStep));
                prevBarrel = s.BarrelPitchLocalDeg;
            }
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(s.TurretYawLocalDeg, 100f)), Is.LessThan(0.5f));
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(-8f).Within(0.05f));

            // Exact 180-degree ambiguity starting depressed: deterministic clockwise crossing with zero snap.
            sim.ResetState(0f, 0f, -8f);
            prevBarrel = -8f;
            bool movedClockwise = false;
            for (int i = 0; i < 480; i++)
            {
                s = sim.Step(0f, 0f, 0f, true, 180f, -8f, dt);
                if (i == 0) movedClockwise = s.TurretYawLocalDeg > 0f && s.TurretYawLocalDeg < 2f;
                Assert.That(Mathf.Abs(s.BarrelPitchLocalDeg - prevBarrel), Is.LessThanOrEqualTo(maxPitchStep));
                if (Mathf.Abs(Mathf.DeltaAngle(0f, s.TurretYawLocalDeg)) >= 145f)
                {
                    Assert.That(s.BarrelPitchLocalDeg, Is.GreaterThanOrEqualTo(-2.01f));
                }
                prevBarrel = s.BarrelPitchLocalDeg;
            }
            Assert.IsTrue(movedClockwise, "Exact 180 must start clockwise.");
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(s.TurretYawLocalDeg, 180f)), Is.LessThan(0.5f));
            Assert.That(s.BarrelPitchLocalDeg, Is.EqualTo(-2f).Within(0.05f));
        }

        [Test]
        public void CommandDtoAndValidator_RejectReservedFlagBitsWithoutSilentTruncation()
        {
            var valid = TrackedVehicleCommandNet.FromCommand(new TrackedAimDriveCommand(1u, 0.5f, 0f, true, true, 30f, 5f));
            Assert.IsFalse(valid.HasReservedFlags);
            Assert.AreEqual(TrackedVehicleCommandNet.AllowedFlagsMask, valid.Flags);
            Assert.AreEqual(21, TrackedVehicleCommandNet.SerializedByteSize);

            var validator = new TrackedVehicleCommandValidator();
            foreach (byte badFlag in new byte[] { 0x04, 0x08, 0x80, 0xFF })
            {
                var dto = valid;
                dto.Flags = badFlag;
                Assert.IsTrue(dto.HasReservedFlags, $"Flag byte 0x{badFlag:X2} must be flagged as reserved.");
                Assert.IsFalse(validator.RejectReservedFlags(1UL, 1UL, out var ownerReason));
                Assert.AreEqual(CommandRejectReason.OutOfRange, ownerReason);
                Assert.IsFalse(validator.RejectReservedFlags(2UL, 1UL, out var rogueReason));
                Assert.AreEqual(CommandRejectReason.UnauthorizedOwner, rogueReason);
            }
            Assert.AreEqual(4, validator.OutOfRangeCount);
            Assert.AreEqual(4, validator.UnauthorizedCount);
        }
    }
}
