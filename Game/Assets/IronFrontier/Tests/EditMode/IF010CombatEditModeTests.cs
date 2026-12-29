using System.Collections.Generic;
using IronFrontier.Simulation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF010CombatEditModeTests
    {
        private sealed class FakeCombatProbe : ICombatWorldProbe
        {
            public bool BlockBarrelClearance;
            public bool HasThinWallAtZ;
            public float WallZ;
            public CombatHitKind WallKind = CombatHitKind.TrainingTarget;
            public ulong WallTargetId = 7;

            public bool CheckBarrelClearance(Vector3 trunnionPos, Vector3 muzzlePos, ulong ownerId, out CombatWorldHit hit)
            {
                if (BlockBarrelClearance)
                {
                    hit = new CombatWorldHit(true, 0, CombatHitKind.Environment, Vector3.Lerp(trunnionPos, muzzlePos, 0.5f), Vector3.back, 1f);
                    return true;
                }
                hit = CombatWorldHit.None;
                return false;
            }

            public bool SweepSegment(Vector3 start, Vector3 end, ulong ownerId, out CombatWorldHit hit)
            {
                if (HasThinWallAtZ && start.z <= WallZ && end.z >= WallZ)
                {
                    float t = Mathf.Approximately(end.z, start.z) ? 0f : Mathf.Clamp01((WallZ - start.z) / (end.z - start.z));
                    Vector3 pt = Vector3.Lerp(start, end, t);
                    hit = new CombatWorldHit(true, WallTargetId, WallKind, pt, Vector3.back, Vector3.Distance(start, pt));
                    return true;
                }
                hit = CombatWorldHit.None;
                return false;
            }
        }

        [Test]
        public void WeaponProfile_ValidatesBoundsAndRejectsInvalidValues()
        {
            var p = WeaponProfile.CreateDefaultTrainingProfile();
            Assert.IsTrue(p.Validate(out string err), err);

            p.cooldownSeconds = 0f;
            Assert.IsFalse(p.Validate(out _));
            p.cooldownSeconds = float.NaN;
            Assert.IsFalse(p.Validate(out _));
            p.cooldownSeconds = 2.4f;

            p.poolCapacity = 1;
            Assert.IsFalse(p.Validate(out _));
            p.poolCapacity = 512;
            Assert.IsFalse(p.Validate(out _));
            p.poolCapacity = WeaponProfile.DefaultPoolCapacity;

            p.gravityScale = -0.1f;
            Assert.IsFalse(p.Validate(out _));
            p.gravityScale = 0.35f;

            Assert.IsTrue(p.Validate(out _));
        }

        [Test]
        public void WeaponFiring_CooldownAutomaticReloadAndHeldPolicy()
        {
            var profile = new WeaponProfile { cooldownSeconds = 1.0f, projectileSpeedMps = 100f, poolCapacity = 8, allowHeldAutoFire = true };
            var weapon = new WeaponFiringSimulator(profile);
            var pool = new ProjectileSimulator(profile.poolCapacity, profile.gravityScale);
            var probe = new FakeCombatProbe();

            // Fresh press fires and starts reload immediately.
            var press = new CombatCommand(1, firePressed: true, fireHeld: false);
            Assert.IsTrue(weapon.TryFire(in press, 1, 1, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out uint p1, out var r1, out _));
            Assert.Greater(p1, 0u);
            Assert.AreEqual(FireRejectReason.None, r1);
            Assert.AreEqual(ReloadState.Reloading, weapon.CurrentReloadState);
            Assert.AreEqual(1, weapon.ShotsFired);

            // Second attempt mid-reload is rejected.
            Assert.IsFalse(weapon.TryFire(in press, 1, 2, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out _, out var r2, out _));
            Assert.AreEqual(FireRejectReason.Reloading, r2);
            Assert.AreEqual(1, weapon.ShotsFired);

            // Automatic reload completes after cooldownSeconds.
            weapon.StepCooldown(0.6f);
            Assert.AreEqual(ReloadState.Reloading, weapon.CurrentReloadState);
            weapon.StepCooldown(0.5f);
            Assert.AreEqual(ReloadState.Ready, weapon.CurrentReloadState);

            // Held fire fires again when auto-fire-on-hold is enabled.
            var hold = new CombatCommand(3, firePressed: false, fireHeld: true);
            Assert.IsTrue(weapon.TryFire(in hold, 1, 3, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out uint p2, out _, out _));
            Assert.AreNotEqual(p1, p2);
            Assert.AreEqual(2, weapon.ShotsFired);

            // When allowHeldAutoFire is false, held alone does NOT fire.
            profile.allowHeldAutoFire = false;
            weapon.StepCooldown(1.1f);
            Assert.IsFalse(weapon.TryFire(in hold, 1, 4, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out _, out var rHold, out _));
            Assert.AreEqual(FireRejectReason.None, rHold);
            Assert.AreEqual(2, weapon.ShotsFired);
        }

        [Test]
        public void WeaponFiring_RejectsInvalidGameplayStateDisabledMovingAndBarrelObstruction()
        {
            var profile = new WeaponProfile { cooldownSeconds = 0.5f, allowFireWhileMoving = false, checkTrunnionToMuzzleClearance = true };
            var weapon = new WeaponFiringSimulator(profile);
            var pool = new ProjectileSimulator(8, 0.35f);
            var probe = new FakeCombatProbe();
            var cmd = new CombatCommand(1, firePressed: true, fireHeld: false, gameplayStateValid: false);

            Assert.IsFalse(weapon.TryFire(in cmd, 1, 1, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out _, out var rInactive, out _));
            Assert.AreEqual(FireRejectReason.InputInactive, rInactive);

            var moveCmd = new CombatCommand(2, firePressed: true, fireHeld: false, gameplayStateValid: true, vehicleIsMoving: true);
            Assert.IsFalse(weapon.TryFire(in moveCmd, 1, 2, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out _, out var rMove, out _));
            Assert.AreEqual(FireRejectReason.MovingBlocked, rMove);

            weapon.SetDisabled(true);
            var okCmd = new CombatCommand(3, firePressed: true, fireHeld: false, gameplayStateValid: true, vehicleIsMoving: false);
            Assert.IsFalse(weapon.TryFire(in okCmd, 1, 3, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out _, out var rDis, out _));
            Assert.AreEqual(FireRejectReason.Disabled, rDis);
            weapon.SetDisabled(false);

            // Trunnion-to-muzzle obstruction rejects shot cleanly without consuming cooldown.
            probe.BlockBarrelClearance = true;
            Assert.IsFalse(weapon.TryFire(in okCmd, 1, 4, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out _, out var rObs, out _));
            Assert.AreEqual(FireRejectReason.BarrelObstructed, rObs);
            Assert.AreEqual(ReloadState.Ready, weapon.CurrentReloadState);
            Assert.AreEqual(0, weapon.ShotsFired);

            // Invalid zero direction rejects cleanly.
            probe.BlockBarrelClearance = false;
            Assert.IsFalse(weapon.TryFire(in okCmd, 1, 5, Vector3.zero, Vector3.forward * 2f, Vector3.zero, probe, pool, out _, out var rPose, out _));
            Assert.AreEqual(FireRejectReason.InvalidPose, rPose);
        }

        [Test]
        public void ProjectilePool_ExhaustionRejectsWithoutOverwritingOrConsumingCooldown()
        {
            var profile = new WeaponProfile { cooldownSeconds = 0.05f, poolCapacity = 4 };
            var weapon = new WeaponFiringSimulator(profile);
            var pool = new ProjectileSimulator(4, 0f);
            var probe = new FakeCombatProbe();
            var cmd = new CombatCommand(1, true, false);

            for (int i = 0; i < 4; i++)
            {
                Assert.IsTrue(weapon.TryFire(in cmd, 1, (uint)(i + 1), Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out _, out _, out _));
                weapon.StepCooldown(0.1f);
            }
            Assert.AreEqual(4, pool.ActiveCount);
            Assert.AreEqual(4, weapon.ShotsFired);

            // 5th shot hits pool exhaustion -> rejected, cooldown stays Ready, ShotsFired stays 4, existing slots untouched!
            Assert.IsFalse(weapon.TryFire(in cmd, 1, 5, Vector3.zero, Vector3.forward * 2f, Vector3.forward, probe, pool, out _, out var reason, out _));
            Assert.AreEqual(FireRejectReason.PoolExhausted, reason);
            Assert.AreEqual(1, pool.PoolExhaustedCount);
            Assert.AreEqual(4, pool.ActiveCount);
            Assert.AreEqual(4, weapon.ShotsFired);
            Assert.AreEqual(ReloadState.Ready, weapon.CurrentReloadState);
            Assert.AreEqual(1u, pool.GetSlot(0).ProjectileId);
        }

        [Test]
        public void ProjectileSimulator_SweptSegment_PreventsTunnelingThroughThinTarget()
        {
            var pool = new ProjectileSimulator(8, gravityScale: 0f);
            var probe = new FakeCombatProbe { HasThinWallAtZ = true, WallZ = 10f, WallKind = CombatHitKind.TrainingTarget, WallTargetId = 42 };
            var events = new List<CombatHitEvent>(4);

            Assert.IsTrue(pool.TrySpawn(1, new Vector3(0f, 2f, 0f), new Vector3(0f, 0f, 500f), 2f, 200f, out uint pid));
            // Single step jumps from z=0 to z=25, sweeping straight across thin target at z=10!
            pool.Step(0.05f, probe, events);

            Assert.AreEqual(0, pool.ActiveCount);
            Assert.AreEqual(1, pool.TotalHitCount);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(pid, events[0].ProjectileId);
            Assert.AreEqual(CombatHitKind.TrainingTarget, events[0].HitKind);
            Assert.AreEqual(42UL, events[0].TargetId);
            Assert.AreEqual(10f, events[0].WorldPoint.z, 0.01f);
        }

        [Test]
        public void ProjectileSimulator_GravityExpiryAndResetConsistency()
        {
            var pool = new ProjectileSimulator(8, gravityScale: 1.0f);
            var events = new List<CombatHitEvent>(4);

            Assert.IsTrue(pool.TrySpawn(1, new Vector3(0f, 10f, 0f), new Vector3(0f, 0f, 20f), 0.2f, 500f, out _));
            pool.Step(0.1f, null, events);
            Assert.AreEqual(1, pool.ActiveCount);
            Assert.Less(pool.GetSlot(0).Position.y, 10f, "Gravity must curve projectile downward.");

            pool.Step(0.15f, null, events);
            Assert.AreEqual(0, pool.ActiveCount);
            Assert.AreEqual(1, pool.TotalExpiredCount);
            Assert.AreEqual(CombatHitKind.Expired, events[0].HitKind);

            pool.Reset();
            Assert.AreEqual(0, pool.ActiveCount);
            Assert.AreEqual(0, pool.TotalSpawnedCount);
            Assert.AreEqual(0, pool.TotalExpiredCount);
            Assert.AreEqual(0, pool.PoolExhaustedCount);
        }

        [Test]
        public void InputActions_AddsSeparateCombatMapAndPreservesFoundationMap()
        {
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>("Assets/IronFrontier/Settings/IronFrontierInput.inputactions");
            Assert.IsNotNull(asset);
            var foundation = asset.FindActionMap("Foundation", throwIfNotFound: false);
            var combat = asset.FindActionMap("Combat", throwIfNotFound: false);
            Assert.IsNotNull(foundation, "Foundation action map must remain intact.");
            Assert.IsNotNull(combat, "Combat action map must be added separately.");
            Assert.IsNotNull(foundation.FindAction("Move"));
            Assert.IsNotNull(foundation.FindAction("Look"));
            Assert.IsNotNull(foundation.FindAction("Zoom"));
            Assert.IsNotNull(foundation.FindAction("Pause"));
            var fire = combat.FindAction("FirePrimary");
            Assert.IsNotNull(fire);
            Assert.IsTrue(fire.bindings.Count >= 1);
            Assert.AreEqual("<Mouse>/leftButton", fire.bindings[0].path);
        }

        [Test]
        public void ReleaseStartup_ResolvesDefaultSceneCliOverridesAndWindowClamp()
        {
            // No custom args -> loads release-default gameplay scene ("CombatTest"), NOT legacy "EnvironmentTest".
            string scene = IronFrontier.Core.BootstrapSceneTransition.ResolveStartupScene(
                "EnvironmentTest", "CombatTest", new[] { "/path/IronFrontier" }, out bool bg, out bool hasRes);
            Assert.AreEqual("CombatTest", scene);
            Assert.IsFalse(bg);
            Assert.IsFalse(hasRes);

            // Explicit CLI override always wins over release default (preserves legacy scenes & automation).
            string cliScene = IronFrontier.Core.BootstrapSceneTransition.ResolveStartupScene(
                "EnvironmentTest", "CombatTest", new[] { "app", "-ironfrontier-scene", "EnvironmentTest" }, out bg, out hasRes);
            Assert.AreEqual("EnvironmentTest", cliScene);
            Assert.IsFalse(bg);

            string netScene = IronFrontier.Core.BootstrapSceneTransition.ResolveStartupScene(
                "EnvironmentTest", "CombatTest", new[] { "app", "-ironfrontier-scene", "TrackedNetworkTest", "-screen-width", "960" }, out bg, out hasRes);
            Assert.AreEqual("TrackedNetworkTest", netScene);
            Assert.IsTrue(bg);
            Assert.IsTrue(hasRes);

            // Empty release config falls back cleanly to legacy scene.
            string fallback = IronFrontier.Core.BootstrapSceneTransition.ResolveStartupScene(
                "EnvironmentTest", null, new[] { "app" }, out bg, out hasRes);
            Assert.AreEqual("EnvironmentTest", fallback);

            // Window clamp preserves 1920x1080 on large displays and shrinks safely on smaller displays.
            Assert.AreEqual(new Vector2Int(1920, 1080), IronFrontier.Core.BootstrapSceneTransition.ClampWindowResolution(1920, 1080, 2560, 1440));
            Assert.AreEqual(new Vector2Int(1280, 720), IronFrontier.Core.BootstrapSceneTransition.ClampWindowResolution(1920, 1080, 1280, 720));
        }

        [Test]
        public void ReticleParallaxOffset_ComputesExactScreenDistance()
        {
            Assert.AreEqual(0f, IronFrontier.UI.TrackedAimHud.EvaluateParallaxOffsetPx(new Vector2(960f, 540f), new Vector2(960f, 540f)), 0.001f);
            Assert.AreEqual(37f, IronFrontier.UI.TrackedAimHud.EvaluateParallaxOffsetPx(new Vector2(960f, 540f), new Vector2(960f, 503f)), 0.001f);
        }

        [Test]
        public void AimConvergence_ConvergesElevatedCameraOntoTargetAndFallsBackWhenTooClose()
        {
            // Target_01 sits at (0, 2.90, -140); elevated barrel pivot at (0, 1.93, -178.04).
            // Parallel camera pitch from (0, 3.81, -192) is ~ -1.0 deg (misses low!),
            // whereas converged barrel pitch aims straight up at +1.46 deg onto the target center!
            Vector3 target = new Vector3(0f, 2.90f, -140f);
            Vector3 barrelPivot = new Vector3(0f, 1.93f, -178.04f);
            IronFrontier.Presentation.TrackedAimCameraController.ResolveConvergedAngles(
                0f, -1.0f, target, desiredHitSomething: true, barrelPivot, 8.0f, out float yaw, out float pitch);
            Assert.AreEqual(0f, yaw, 0.05f);
            Assert.Greater(pitch, 1.2f, "Converged pitch must elevate above parallel camera angle onto target center.");
            Assert.Less(pitch, 1.8f);

            // Very close obstacle (< 8 m) safely falls back to parallel angle (no wild turret whips).
            Vector3 closeObstacle = new Vector3(0f, 2.0f, -174.0f);
            IronFrontier.Presentation.TrackedAimCameraController.ResolveConvergedAngles(
                22f, -3.0f, closeObstacle, desiredHitSomething: true, barrelPivot, 8.0f, out float fbYaw, out float fbPitch);
            Assert.AreEqual(22f, fbYaw, 0.001f);
            Assert.AreEqual(-3.0f, fbPitch, 0.001f);

            // Point behind camera ray also falls back cleanly.
            Vector3 behind = new Vector3(0f, 2.0f, -200.0f);
            IronFrontier.Presentation.TrackedAimCameraController.ResolveConvergedAngles(
                0f, 0f, behind, desiredHitSomething: true, barrelPivot, 8.0f, out float bYaw, out float bPitch);
            Assert.AreEqual(0f, bYaw, 0.001f);
            Assert.AreEqual(0f, bPitch, 0.001f);
        }

        [Test]
        public void TacticalAimHud_AlignmentFillCompactTextAndObstructionPrecedence()
        {
            Assert.AreEqual(1f, IronFrontier.UI.TacticalAimHud.EvaluateAlignmentFill01(0f), 0.001f);
            Assert.AreEqual(0.5f, IronFrontier.UI.TacticalAimHud.EvaluateAlignmentFill01(22.5f), 0.001f);
            Assert.AreEqual(0f, IronFrontier.UI.TacticalAimHud.EvaluateAlignmentFill01(90f), 0.001f);

            var aligned = new TurretAimState(0f, 0f, 0f, 0f, 0f, true, false, false, true);
            var ok = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in aligned, false, false);
            var obs = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in aligned, true, false);
            var lim = new TurretAimState(0f, 20f, 0f, 35f, 15f, false, true, false, true);
            var elev = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in lim, false, false);

            Assert.AreEqual("READY", IronFrontier.UI.TacticalAimHud.EvaluateCompactStateText(IronFrontier.UI.TacticalAimHudStyle.TacticalCurvedA, ok, ReloadState.Ready, 0f, FireRejectReason.None));
            Assert.AreEqual("RELOADING 1.8s", IronFrontier.UI.TacticalAimHud.EvaluateCompactStateText(IronFrontier.UI.TacticalAimHudStyle.TacticalCurvedA, ok, ReloadState.Reloading, 1.8f, FireRejectReason.None));
            Assert.AreEqual("OBSTRUCTED", IronFrontier.UI.TacticalAimHud.EvaluateCompactStateText(IronFrontier.UI.TacticalAimHudStyle.TacticalCurvedA, obs, ReloadState.Ready, 0f, FireRejectReason.None));
            Assert.AreEqual("BLOCKED", IronFrontier.UI.TacticalAimHud.EvaluateCompactStateText(IronFrontier.UI.TacticalAimHudStyle.MinimalMilitaryB, obs, ReloadState.Ready, 0f, FireRejectReason.None));
            Assert.AreEqual("1.8s", IronFrontier.UI.TacticalAimHud.EvaluateCompactStateText(IronFrontier.UI.TacticalAimHudStyle.MinimalMilitaryB, ok, ReloadState.Reloading, 1.8f, FireRejectReason.None));
            Assert.AreEqual("RELOADING · 1.8s", IronFrontier.UI.TacticalAimHud.EvaluateCompactStateText(IronFrontier.UI.TacticalAimHudStyle.ImmersiveCircularC, ok, ReloadState.Reloading, 1.8f, FireRejectReason.None));
            Assert.AreEqual("ELEV LIMIT", IronFrontier.UI.TacticalAimHud.EvaluateCompactStateText(IronFrontier.UI.TacticalAimHudStyle.TacticalCurvedA, elev, ReloadState.Ready, 0f, FireRejectReason.None));
            Assert.AreEqual("LIMIT", IronFrontier.UI.TacticalAimHud.EvaluateCompactStateText(IronFrontier.UI.TacticalAimHudStyle.MinimalMilitaryB, elev, ReloadState.Ready, 0f, FireRejectReason.None));
        }

        [Test]
        public void TacticalAimHud_DistanceLabelFormatsValidMetersAndHidesUnavailable()
        {
            Assert.IsTrue(IronFrontier.UI.TacticalAimHud.TryFormatDistanceLabel(true, 84.2f, out int m84, out string s84));
            Assert.AreEqual(84, m84);
            Assert.AreEqual("84 m", s84);

            Assert.IsTrue(IronFrontier.UI.TacticalAimHud.TryFormatDistanceLabel(true, 33.6f, out int m34, out string s34));
            Assert.AreEqual(34, m34);
            Assert.AreEqual("34 m", s34);

            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatDistanceLabel(false, 84f, out _, out string sNoHit));
            Assert.AreEqual(string.Empty, sNoHit);
            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatDistanceLabel(true, 0f, out _, out _));
            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatDistanceLabel(true, -5f, out _, out _));
            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatDistanceLabel(true, float.NaN, out _, out _));
            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatDistanceLabel(true, float.PositiveInfinity, out _, out _));
            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatDistanceLabel(true, 1200f, out _, out _));
        }

        [Test]
        public void MinimalDynamic_ReloadCountdownColorScaleAndNonColorCue()
        {
            // Numeric countdown formatter (compact "2.4", hidden when Ready/Disabled/zero).
            Assert.IsTrue(IronFrontier.UI.TacticalAimHud.TryFormatReloadCountdown(ReloadState.Reloading, 2.38f, out int t24, out string f24));
            Assert.AreEqual(24, t24);
            Assert.AreEqual("2.4", f24);
            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatReloadCountdown(ReloadState.Ready, 0f, out _, out _));
            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatReloadCountdown(ReloadState.Disabled, 1.5f, out _, out _));
            Assert.IsFalse(IronFrontier.UI.TacticalAimHud.TryFormatReloadCountdown(ReloadState.Reloading, 0f, out _, out _));

            // Restrained green / yellow / orange state colors + non-color 45 deg rotation cue.
            var aligned = new TurretAimState(0f, 0f, 0f, 0f, 0f, true, false, false, true);
            var aligning = new TurretAimState(10f, 0f, 0f, 0f, 10f, false, false, false, true);
            var evalOk = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in aligned, false, false);
            var evalSlew = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in aligning, false, false);
            var evalObs = IronFrontier.UI.TrackedAimHud.EvaluateReticleStatus(in aligned, true, false);

            Assert.AreEqual(IronFrontier.UI.TacticalAimHud.MinGreenColor, IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingColor(evalOk, ReloadState.Ready));
            Assert.AreEqual(IronFrontier.UI.TacticalAimHud.MinYellowColor, IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingColor(evalOk, ReloadState.Reloading));
            Assert.AreEqual(IronFrontier.UI.TacticalAimHud.MinYellowColor, IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingColor(evalSlew, ReloadState.Ready));
            Assert.AreEqual(IronFrontier.UI.TacticalAimHud.MinOrangeColor, IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingColor(evalObs, ReloadState.Ready));

            Assert.AreEqual(0f, IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingRotationDeg(evalOk), 0.001f);
            Assert.AreEqual(45f, IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingRotationDeg(evalObs), 0.001f);

            // Presentation-only breathing scale expands during slew / movement / warning.
            Assert.AreEqual(1.0f, IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingScale(0f, 0f, false), 0.001f);
            Assert.Greater(IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingScale(15f, 30f, false), 1.15f);
            Assert.Greater(IronFrontier.UI.TacticalAimHud.EvaluateMinimalRingScale(0f, 0f, true), 1.05f);
        }

        [Test]
        public void MinimalReticleRing_ProgressiveDotsAndRemainingArcMath()
        {
            // Dot count stays within requested 36-48 range and defaults to 40.
            Assert.GreaterOrEqual(IronFrontier.UI.MinimalReticleRingGraphic.DefaultDotCount, 36);
            Assert.LessOrEqual(IronFrontier.UI.MinimalReticleRingGraphic.DefaultDotCount, 48);

            // Start of reload: 0 lit dots, full remaining arc.
            IronFrontier.UI.MinimalReticleRingGraphic.EvaluateReloadSegments(0f, 40, true, out int d0, out float a0, out float rem0);
            Assert.AreEqual(0, d0);
            Assert.AreEqual(0f, a0, 0.001f);
            Assert.AreEqual(1f, rem0, 0.001f);

            // Early reload (20%): 8 illuminated dots, 80% remaining arc.
            IronFrontier.UI.MinimalReticleRingGraphic.EvaluateReloadSegments(0.20f, 40, true, out int d20, out float a20, out float rem20);
            Assert.AreEqual(8, d20);
            Assert.AreEqual(0f, a20, 0.001f);
            Assert.AreEqual(0.80f, rem20, 0.001f);

            // Mid reload (51.25%): 20 full dots, smooth 0.50 frontier alpha, 48.75% remaining arc.
            IronFrontier.UI.MinimalReticleRingGraphic.EvaluateReloadSegments(0.5125f, 40, true, out int dMid, out float aMid, out float remMid);
            Assert.AreEqual(20, dMid);
            Assert.AreEqual(0.50f, aMid, 0.001f);
            Assert.AreEqual(0.4875f, remMid, 0.001f);

            // Ready state: all 40 dots lit, zero remaining arc.
            IronFrontier.UI.MinimalReticleRingGraphic.EvaluateReloadSegments(1f, 40, false, out int dReady, out float aReady, out float remReady);
            Assert.AreEqual(40, dReady);
            Assert.AreEqual(0f, aReady, 0.001f);
            Assert.AreEqual(0f, remReady, 0.001f);

            // Wider symmetric spacing matches v0.18.4 layout target.
            Assert.LessOrEqual(IronFrontier.UI.TacticalAimHud.MinimalReloadOffsetX, -90f);
            Assert.GreaterOrEqual(IronFrontier.UI.TacticalAimHud.MinimalDistanceOffsetX, 90f);
        }
    }
}
