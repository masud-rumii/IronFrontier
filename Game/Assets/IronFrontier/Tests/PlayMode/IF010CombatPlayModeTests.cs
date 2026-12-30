using System.Collections;
using IronFrontier.Input;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class IF010CombatPlayModeTests
    {
        [UnityTest]
        public IEnumerator CombatTest_LoadsWithSingleListenerSixTargetsPool64AndPreservedAbramsRig()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var listeners = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude);
            Assert.AreEqual(1, listeners.Length, "CombatTest must keep exactly 1 active AudioListener.");

            var targets = Object.FindObjectsByType<TrainingTargetPractice>(FindObjectsInactive.Exclude);
            Assert.AreEqual(6, targets.Length, "CombatTest must contain 6 practice targets.");

            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            Assert.IsNotNull(ctrl);
            Assert.IsNotNull(ctrl.WeaponSim);
            Assert.IsNotNull(ctrl.ProjectileSim);
            Assert.IsNotNull(ctrl.VisualPool);
            Assert.AreEqual(WeaponProfile.DefaultPoolCapacity, ctrl.ProjectileSim.Capacity);
            Assert.AreEqual(ctrl.ProjectileSim.Capacity, ctrl.VisualPool.Capacity, "Sim and visual pools must share matched 64-slot capacity.");

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(adapter.VisualRig);
            Assert.AreEqual(AbramsHandlingPreset.AgileC, adapter.ActiveHandlingPreset);

            var cam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            Assert.IsNotNull(cam);
            Assert.AreEqual(TrackedAimViewMode.ThirdPerson, cam.ViewMode);

            var hud = Object.FindAnyObjectByType<CombatInteractionHud>(FindObjectsInactive.Include);
            Assert.IsNotNull(hud);
            hud.RefreshNow();
            StringAssert.Contains("READY", hud.CurrentStatusText);
            StringAssert.Contains("Shots: 0 | Hits: 0", hud.CurrentStatusText);
        }

        [UnityTest]
        public IEnumerator CombatTest_FireHitsPracticeTargetIncrementsCountersAndResetsCleanly()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var hud = Object.FindAnyObjectByType<CombatInteractionHud>(FindObjectsInactive.Include);
            Assert.IsNotNull(ctrl);
            Assert.IsNotNull(adapter);

            // Disable normal Update loop during deterministic manual step test so real wall time can't interfere.
            ctrl.enabled = false;
            ctrl.ResetTraining(resetVehicle: true);
            Physics.SyncTransforms();

            // Aim turret straight at Target_01 (40 m downrange along +Z).
            adapter.SetExternalControl(true, new TrackedAimDriveCommand(1, 0f, 0f, true, true, 0f, 0f));
            for (int i = 0; i < 6; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(i + 1), 0f, 0f, true, true, 0f, 0f));
            }
            Physics.SyncTransforms();

            // Fire one shot directly toward Target_01 at z=-140 (from z=-180).
            ctrl.StepFixedExternal(new CombatCommand(1, firePressed: true, fireHeld: false));
            Assert.AreEqual(1, ctrl.WeaponSim.ShotsFired);
            Assert.AreEqual(ReloadState.Reloading, ctrl.WeaponSim.CurrentReloadState);
            Assert.AreEqual(1, ctrl.ProjectileSim.ActiveCount);
            Assert.AreEqual(1, ctrl.VisualPool.ActiveVisualCount);

            // Step until projectile reaches 40 m target (~0.30s @ 135 m/s).
            for (int i = 0; i < 45; i++)
            {
                ctrl.StepFixedExternal(new CombatCommand((uint)(i + 2), false, false));
            }

            Assert.AreEqual(1, ctrl.WeaponSim.HitsScored, "Shot downrange at z=-140 must hit Target_01.");
            Assert.AreEqual(CombatHitKind.TrainingTarget, ctrl.LastHitKind);
            Assert.AreEqual(1UL, ctrl.LastHitTargetId);
            Assert.AreEqual(0, ctrl.ProjectileSim.ActiveCount);

            hud.RefreshNow();
            StringAssert.Contains("Shots: 1 | Hits: 1", hud.CurrentStatusText);
            StringAssert.Contains("HIT! Target #1", hud.CurrentHitBannerText);

            // Complete reload and verify Ready returns.
            for (int i = 0; i < 160; i++)
            {
                ctrl.StepFixedExternal(new CombatCommand((uint)(100 + i), false, false));
            }
            Assert.AreEqual(ReloadState.Ready, ctrl.WeaponSim.CurrentReloadState);

            // Training reset clears counters, pool, flashes, and target HitCount cleanly.
            ctrl.ResetTraining(resetVehicle: true);
            Assert.AreEqual(0, ctrl.WeaponSim.ShotsFired);
            Assert.AreEqual(0, ctrl.WeaponSim.HitsScored);
            Assert.AreEqual(0, ctrl.ProjectileSim.ActiveCount);
            Assert.AreEqual(0, ctrl.VisualPool.ActiveVisualCount);
            Assert.AreEqual(0f, ctrl.LastHitBannerRemaining, 0.0001f);
            foreach (var t in ctrl.Targets) Assert.AreEqual(0, t.HitCount);
            hud.RefreshNow();
            StringAssert.Contains("Shots: 0 | Hits: 0", hud.CurrentStatusText);
            StringAssert.Contains("READY", hud.CurrentStatusText);
        }

        [UnityTest]
        public IEnumerator TrackedAimTest_PreservedWithoutCombatControllerAndSingleListener()
        {
            var op = SceneManager.LoadSceneAsync("TrackedAimTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            Assert.AreEqual(1, Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude).Length);
            Assert.IsNull(Object.FindAnyObjectByType<CombatTrainingController>(), "TrackedAimTest must remain untouched without CombatTrainingController.");
            Assert.IsNotNull(Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>());
        }

        [UnityTest]
        public IEnumerator ReleaseStartupConfig_LoadsCombatTestWithTacticalAimHudAndConvergedAiming()
        {
            var cfg = IronFrontier.Core.BootstrapSceneTransition.LoadReleaseConfig();
            Assert.IsNotNull(cfg, "Resources/ReleaseStartupConfig.asset must exist.");
            Assert.AreEqual("CombatTest", cfg.defaultGameplayScene);
            Assert.AreEqual("0.24-rc2", cfg.releaseVersion);
            Assert.AreEqual(1920, cfg.defaultWindowWidth);
            Assert.AreEqual(1080, cfg.defaultWindowHeight);
            Assert.IsTrue(cfg.defaultWindowed);

            var op = SceneManager.LoadSceneAsync(cfg.defaultGameplayScene, LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var cam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            var tacHud = Object.FindAnyObjectByType<TacticalAimHud>();
            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            Assert.IsNotNull(cam);
            Assert.IsNotNull(tacHud);
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(ctrl);

            Assert.IsTrue(cam.UseAimPointConvergence, "CombatTest must enable opt-in aim-point convergence.");
            Assert.AreEqual(TacticalAimHudStyle.MinimalDynamic, tacHud.ActiveStyle, "MinimalDynamic must be the provisional default CombatTest aiming HUD.");
            Assert.AreEqual("MinimalDynamic", tacHud.ActiveStyleShortName);
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);
            Assert.AreEqual("B", tacHud.ActiveStyleShortName);
            Assert.Greater(cam.transform.position.y, 3.2f, "Third-person camera must sit clearly above the 2.694 m Abrams turret roof.");

            // Third-person spawn aiming converges barrel directly onto Target_01.
            cam.SetExternalControl(true);
            cam.SetViewMode(TrackedAimViewMode.ThirdPerson);
            cam.SetDesiredAimDirect(0f, -1.0f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yawTp, out float pitchTp);
            adapter.SetExternalControl(true, new TrackedAimDriveCommand(1, 0f, 0f, true, true, yawTp, pitchTp));
            for (int i = 0; i < 30; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(i + 1), 0f, 0f, true, true, yawTp, pitchTp));
                yield return null;
            }
            tacHud.RefreshNow();
            Assert.AreEqual(TrackedReticleVisualStatus.DirectionAligned, tacHud.CurrentAimStatus);
            StringAssert.Contains("READY", tacHud.CurrentAimLabelText);
            Assert.AreEqual(1f, tacHud.CurrentLeftArcFill01, 0.05f);
            Assert.AreEqual(1f, tacHud.CurrentRightArcFill01, 0.05f);
            Assert.Less(tacHud.CurrentConvergenceErrorPx, 12f, "Converged third-person barrel marker must nest cleanly onto central crosshair.");

            // Switching to Gunner view preserves desired aim point and converges tightly.
            Vector3 desiredWorld = cam.DesiredAimWorldPoint;
            cam.SetViewMode(TrackedAimViewMode.Gunner);
            for (int i = 0; i < 20; i++) yield return null;
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yawGun, out float pitchGun);
            Assert.Less(Vector3.Distance(desiredWorld, cam.DesiredAimWorldPoint), 3.0f,
                "Camera mode transition must preserve player world aiming intent.");
            adapter.SetExternalControl(true, new TrackedAimDriveCommand(100, 0f, 0f, true, true, yawGun, pitchGun));
            for (int i = 0; i < 15; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(101 + i), 0f, 0f, true, true, yawGun, pitchGun));
                yield return null;
            }
            tacHud.RefreshNow();
            Assert.AreEqual(TacticalAimHudStyle.MinimalMilitaryB, tacHud.ActiveStyle, "HUD B remains selectable in Gunner view.");
            Assert.AreEqual(TrackedReticleVisualStatus.DirectionAligned, tacHud.CurrentAimStatus);
            Assert.Less(tacHud.CurrentConvergenceErrorPx, 12f, "Converged gunner barrel marker must nest cleanly onto central crosshair.");

            // Training reset (F5) must preserve whichever HUD design is currently active.
            ctrl.ResetTraining(resetVehicle: true);
            Assert.AreEqual(TacticalAimHudStyle.MinimalMilitaryB, tacHud.ActiveStyle);
            tacHud.SetStyle(TacticalAimHudStyle.ImmersiveCircularC);
            ctrl.ResetTraining(resetVehicle: true);
            Assert.AreEqual(TacticalAimHudStyle.ImmersiveCircularC, tacHud.ActiveStyle, "Training reset must not override selected HUD style.");
            tacHud.SetStyle(TacticalAimHudStyle.MinimalDynamic);
        }

        [UnityTest]
        public IEnumerator CombatTest_TacticalHudReloadArcHitMarkerStylesAndScaling()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var tacHud = Object.FindAnyObjectByType<TacticalAimHud>();
            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var cam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            Assert.IsNotNull(tacHud);
            Assert.IsNotNull(ctrl);
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(cam);
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);

            // Verify CanvasScaler configuration for clean 720p / 1080p / 1440p scaling.
            var scaler = tacHud.GetComponent<UnityEngine.UI.CanvasScaler>();
            Assert.IsNotNull(scaler);
            Assert.AreEqual(UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize, scaler.uiScaleMode);
            Assert.AreEqual(new Vector2(1920f, 1080f), scaler.referenceResolution);
            Assert.AreEqual(0.5f, scaler.matchWidthOrHeight, 0.001f);

            // Fire straight downrange to verify reload arc drops then recovers, and hit marker flashes.
            ctrl.enabled = false;
            ctrl.ResetTraining(resetVehicle: true);
            cam.SetExternalControl(true);
            cam.SetDesiredAimDirect(0f, -1.0f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yaw, out float pitch);
            for (int i = 0; i < 20; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(i + 1), 0f, 0f, true, true, yaw, pitch));
            }
            Physics.SyncTransforms();

            ctrl.StepFixedExternal(new CombatCommand(1, firePressed: true, fireHeld: false));
            tacHud.RefreshNow();
            // MinimalMilitaryB shows the compact numeric countdown (e.g. "2.4s") rather than verbose "RELOADING".
            StringAssert.IsMatch(@"^\d+\.\ds$", tacHud.CurrentAimLabelText);
            Assert.Less(tacHud.CurrentRightArcFill01, 0.25f, "Right curved reload arc must reset cleanly on fire.");

            for (int i = 0; i < 45; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(i + 2), false, false));
            tacHud.RefreshNow();
            Assert.AreEqual(1, ctrl.WeaponSim.HitsScored, "Converged third-person shot must hit Target_01!");
            Assert.IsTrue(tacHud.IsHitMarkerVisible, "Diagonal hit confirmation marker must flash on target hit.");

            // Style switching A -> B -> C -> LegacyReference -> A works cleanly.
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);
            Assert.AreEqual("B", tacHud.ActiveStyleShortName);
            tacHud.SetStyle(TacticalAimHudStyle.ImmersiveCircularC);
            Assert.AreEqual("C", tacHud.ActiveStyleShortName);
            tacHud.SetStyle(TacticalAimHudStyle.LegacyReference);
            Assert.AreEqual("Legacy", tacHud.ActiveStyleShortName);
            tacHud.SetStyle(TacticalAimHudStyle.TacticalCurvedA);
            Assert.AreEqual("A", tacHud.ActiveStyleShortName);
        }

        [UnityTest]
        public IEnumerator CombatTest_HudBDistanceLabelShowsInBothViewsHidesOnSkyAndPreservesLayout()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var tacHud = Object.FindAnyObjectByType<TacticalAimHud>();
            var cam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            Assert.IsNotNull(tacHud);
            Assert.IsNotNull(cam);
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);
            Assert.AreEqual(TacticalAimHudStyle.MinimalMilitaryB, tacHud.ActiveStyle);
            Assert.IsNotNull(tacHud.DistanceLabelRect, "HUD B must wire a compact DistanceLabel.");
            Assert.Greater(tacHud.DistanceLabelRect.anchoredPosition.y, 40f, "Distance label must sit cleanly above central reticle/arcs.");

            // Aim at Target_01 in Third-Person -> valid distance label shown (e.g. "34 m").
            cam.SetExternalControl(true);
            cam.SetViewMode(TrackedAimViewMode.ThirdPerson);
            cam.SetDesiredAimDirect(0f, -1.0f);
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsTrue(tacHud.IsDistanceLabelVisible);
            StringAssert.IsMatch(@"^\d+ m$", tacHud.CurrentDistanceLabelText);

            // Switch to Gunner view on Target_01 -> distance label still visible and formatted cleanly.
            cam.SetViewMode(TrackedAimViewMode.Gunner);
            for (int i = 0; i < 16; i++) yield return null;
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsTrue(tacHud.IsDistanceLabelVisible);
            StringAssert.IsMatch(@"^\d+ m$", tacHud.CurrentDistanceLabelText);

            // Aim high into open sky -> no hit -> distance label hides cleanly.
            cam.SetDesiredAimDirect(0f, 30f);
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsFalse(tacHud.IsDistanceLabelVisible, "Distance label must hide when no valid hit distance exists.");

            // Dev comparison styles A/C/Legacy stay available and hide HUD-B-only distance label cleanly.
            cam.SetDesiredAimDirect(0f, -1.0f);
            Physics.SyncTransforms();
            tacHud.SetStyle(TacticalAimHudStyle.TacticalCurvedA);
            Assert.IsFalse(tacHud.IsDistanceLabelVisible);
            tacHud.SetStyle(TacticalAimHudStyle.ImmersiveCircularC);
            Assert.IsFalse(tacHud.IsDistanceLabelVisible);
            tacHud.SetStyle(TacticalAimHudStyle.LegacyReference);
            Assert.IsFalse(tacHud.IsDistanceLabelVisible);
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);
            Assert.IsTrue(tacHud.IsDistanceLabelVisible);
        }

        [UnityTest]
        public IEnumerator CombatTest_NearbyPracticeTargetIsNotBlockedWhileRealObstacleRemainsBlocked()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            var cam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            var tacHud = Object.FindAnyObjectByType<TacticalAimHud>();
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(ctrl);
            Assert.IsNotNull(cam);
            Assert.IsNotNull(tacHud);
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);

            // 1) Move tank close to Target_01 (z=-158 -> ~18 m from hull, ~12 m from muzzle; inside <25 m threshold!).
            adapter.Authority.ResetVehicle(new Vector3(0f, 0f, -158f), 0f, snapToStaticSag: true);
            cam.SetExternalControl(true);
            cam.SetViewMode(TrackedAimViewMode.ThirdPerson);
            cam.SetDesiredAimDirect(0f, -1.5f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yawTgt, out float pitchTgt);
            for (int i = 0; i < 30; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(i + 1), 0f, 0f, true, true, yawTgt, pitchTgt));
                yield return null;
            }
            Physics.SyncTransforms();
            tacHud.RefreshNow();

            Assert.Less(adapter.BarrelObstructionDistanceM, 25f, "Tank muzzle must be inside 25 m of Target_01 for this regression test.");
            Assert.IsFalse(adapter.BarrelObstructed, "A nearby valid TrainingTargetPractice must NOT trigger environmental obstruction.");
            Assert.AreEqual("READY", tacHud.CurrentAimLabelText, "HUD B must display READY (not BLOCKED) when aiming at a nearby practice target.");
            Assert.IsTrue(tacHud.IsDistanceLabelVisible, "Distance label must be visible on a nearby practice target.");
            StringAssert.IsMatch(@"^\d+ m$", tacHud.CurrentDistanceLabelText);

            // 2) Aim from spawn toward genuine environmental obstacle block (AimReferenceBlock_Close at +8, 2, -162).
            adapter.ResetToSpawn();
            cam.SetDesiredAimDirect(24f, 0f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yawBlk, out float pitchBlk);
            for (int i = 0; i < 80; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(100 + i), 0f, 0f, true, true, yawBlk, pitchBlk));
                yield return null;
            }
            Physics.SyncTransforms();
            tacHud.RefreshNow();

            Assert.IsTrue(adapter.BarrelObstructed, "Genuine environmental concrete block within 25 m MUST still trigger obstruction.");
            Assert.AreEqual("BLOCKED", tacHud.CurrentAimLabelText, "HUD B must display BLOCKED when barrel hits a real obstacle < 25 m.");
            Assert.IsTrue(tacHud.IsDistanceLabelVisible, "Distance label must stay visible in BLOCKED state when hit distance is valid.");
            StringAssert.IsMatch(@"^\d+ m$", tacHud.CurrentDistanceLabelText);
        }

        [UnityTest]
        public IEnumerator CombatTest_OwnerReported20mTargetIsReadyAndAllSixTargetCollidersRegistered()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            var cam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            var tacHud = Object.FindAnyObjectByType<TacticalAimHud>();
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(ctrl);
            Assert.IsNotNull(cam);
            Assert.IsNotNull(tacHud);
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);

            // Verify every collider (Panel & Stand) on all 6 practice targets is recognized as non-obstructing.
            Assert.AreEqual(6, ctrl.Targets.Length);
            foreach (var tgt in ctrl.Targets)
            {
                Assert.IsNotNull(tgt);
                var cols = tgt.GetComponentsInChildren<Collider>(true);
                Assert.GreaterOrEqual(cols.Length, 2, $"Target {tgt.name} must have Stand + Panel colliders.");
                foreach (var c in cols)
                {
                    Assert.IsTrue(ctrl.IsTargetCollider(c), $"Collider {tgt.name}/{c.name} must be classified as a valid practice target.");
                }
            }

            // Reproduce exact owner-reported 20 m scenario against Target_01 (z=-140; muzzle sits ~6.1 m ahead of root -> root z=-167).
            adapter.Authority.ResetVehicle(new Vector3(0f, 0f, -167f), 0f, snapToStaticSag: true);
            cam.SetExternalControl(true);
            cam.SetViewMode(TrackedAimViewMode.ThirdPerson);
            cam.SetDesiredAimDirect(0f, -1.2f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yaw, out float pitch);
            for (int i = 0; i < 30; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(i + 1), 0f, 0f, true, true, yaw, pitch));
                yield return null;
            }
            Physics.SyncTransforms();
            tacHud.RefreshNow();

            Assert.AreEqual(20, Mathf.RoundToInt(adapter.BarrelObstructionDistanceM), "Test setup must reproduce ~20 m target distance.");
            Assert.IsFalse(adapter.BarrelObstructed, "20 m practice target must NOT trigger environmental obstruction.");
            Assert.AreEqual("READY", tacHud.CurrentAimLabelText, "HUD B must display READY (never BLOCKED) at 20 m on a practice target.");
            int expectedTpM = Mathf.RoundToInt(Vector3.Distance(adapter.MuzzlePoint.position, cam.DesiredAimWorldPoint));
            Assert.That(expectedTpM, Is.InRange(19, 21));
            Assert.AreEqual($"{expectedTpM} m", tacHud.CurrentDistanceLabelText);

            // Switch to Gunner view at 20 m -> still READY + exact displayed meters.
            cam.SetViewMode(TrackedAimViewMode.Gunner);
            for (int i = 0; i < 20; i++) yield return null;
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsFalse(adapter.BarrelObstructed);
            Assert.AreEqual("READY", tacHud.CurrentAimLabelText);
            int expectedGunM = Mathf.RoundToInt(Vector3.Distance(adapter.MuzzlePoint.position, cam.DesiredAimWorldPoint));
            Assert.That(expectedGunM, Is.InRange(19, 21));
            Assert.AreEqual($"{expectedGunM} m", tacHud.CurrentDistanceLabelText);
        }

        [UnityTest]
        public IEnumerator CombatTest_CloseRange2mPointBlankGroundAndUnlatchWorkReliably()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            var cam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            var tacHud = Object.FindAnyObjectByType<TacticalAimHud>();
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(ctrl);
            Assert.IsNotNull(cam);
            Assert.IsNotNull(tacHud);
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);

            Assert.LessOrEqual(cam.MinConvergenceDistanceM, 2.0f, "CombatTest convergence must stay active well inside 8 m.");
            ctrl.enabled = false;
            cam.SetExternalControl(true);

            // A) Very close range (~2 m from muzzle to Target_01 panel at z=-140.4 -> root z=-148.5):
            //    Must stay converged, show READY (never BLOCKED), and ACTUALLY hit Target_01 in both TP and Gunner!
            ctrl.ResetTraining(resetVehicle: false);
            adapter.Authority.ResetVehicle(new Vector3(0f, 0f, -148.5f), 0f, snapToStaticSag: true);
            cam.SetViewMode(TrackedAimViewMode.ThirdPerson);
            cam.SetDesiredAimDirect(0f, -4.0f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yaw2m, out float pitch2m);
            for (int i = 0; i < 60; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(i + 1), 0f, 0f, true, true, yaw2m, pitch2m));
                yield return null;
            }
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsFalse(adapter.BarrelObstructed, "2 m valid practice target must not trigger obstruction.");
            Assert.AreEqual("READY", tacHud.CurrentAimLabelText);
            Assert.IsTrue(tacHud.IsDistanceLabelVisible);

            ctrl.StepFixedExternal(new CombatCommand(1, firePressed: true, fireHeld: false));
            for (int i = 0; i < 20; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(i + 2), false, false));
            Assert.AreEqual(1, ctrl.WeaponSim.ShotsFired, "Very close 2 m target must allow firing.");
            Assert.AreEqual(1, ctrl.WeaponSim.HitsScored, "Very close 2 m target shot must actually hit.");

            // Gunner view at same 2 m range stays READY with valid distance label.
            cam.SetViewMode(TrackedAimViewMode.Gunner);
            for (int i = 0; i < 16; i++) yield return null;
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsFalse(adapter.BarrelObstructed);
            Assert.IsTrue(tacHud.IsDistanceLabelVisible);

            // B) Point-blank barrel touching Target_01 (z=-144.2 -> panel sits inside trunnion->muzzle):
            //    Must fire cleanly and immediately register hit on the target face (never blocked by target itself!).
            ctrl.ResetTraining(resetVehicle: false);
            cam.SetViewMode(TrackedAimViewMode.ThirdPerson);
            adapter.Authority.ResetVehicle(new Vector3(0f, 0f, -144.2f), 0f, snapToStaticSag: true);
            cam.SetDesiredAimDirect(0f, 0f);
            Physics.SyncTransforms();
            for (int i = 0; i < 20; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(200 + i), 0f, 0f, true, true, 0f, 2f));
            }
            Physics.SyncTransforms();
            ctrl.StepFixedExternal(new CombatCommand(10, firePressed: true, fireHeld: false));
            Assert.AreEqual(1, ctrl.WeaponSim.ShotsFired, "Point-blank valid target must not block firing.");
            Assert.AreEqual(1, ctrl.WeaponSim.HitsScored, "Point-blank shot must register contact hit immediately.");
            Assert.AreEqual(0, ctrl.ProjectileSim.ActiveCount, "Point-blank resolved projectile must retire cleanly.");

            // C) Flat ground road (< 25 m) looking slightly down must NOT show false BLOCKED.
            adapter.ResetToSpawn();
            cam.SetDesiredAimDirect(0f, -10f);
            Physics.SyncTransforms();
            for (int i = 0; i < 60; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(300 + i), 0f, 0f, true, true, 0f, -8f));
            }
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsFalse(adapter.BarrelObstructed, "Flat ground road beyond muzzle must not trigger false BLOCKED.");

            // D) Genuine concrete obstacle inside trunnion->muzzle MUST block firing, AND stale BLOCKED
            //    must cleanly unlatch back to READY after moving onto a clear target (never stuck!).
            ctrl.ResetTraining(resetVehicle: false);
            adapter.Authority.ResetVehicle(new Vector3(8f, 0f, -168.0f), 0f, snapToStaticSag: true);
            Physics.SyncTransforms();
            for (int i = 0; i < 20; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(400 + i), 0f, 0f, true, true, 0f, 0f));
            }
            Physics.SyncTransforms();
            ctrl.StepFixedExternal(new CombatCommand(20, firePressed: true, fireHeld: false));
            Assert.AreEqual(0, ctrl.WeaponSim.ShotsFired, "Concrete wall inside trunnion->muzzle must block firing.");
            Assert.AreEqual(FireRejectReason.BarrelObstructed, ctrl.WeaponSim.LastRejectReason);
            Assert.Greater(ctrl.LastRejectFeedbackRemaining, 0f);

            // Move to clear 2 m Target_01 shot and advance 0.5 s -> stale reject must clear to READY!
            adapter.Authority.ResetVehicle(new Vector3(0f, 0f, -148.5f), 0f, snapToStaticSag: true);
            adapter.SyncPresentation(0f, immediate: true, alpha: 1f);
            cam.SetDesiredAimDirect(0f, -4f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yBack, out float pBack);
            for (int i = 0; i < 40; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(500 + i), 0f, 0f, true, true, yBack, pBack));
                ctrl.StepFixedExternal(new CombatCommand((uint)(500 + i), false, false));
            }
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.AreEqual(0f, ctrl.LastRejectFeedbackRemaining, 0.0001f);
            Assert.AreEqual("READY", tacHud.CurrentAimLabelText, "Stale BarrelObstructed reject must never latch BLOCKED after aiming at a clear target.");

            // E) Medium / distant target sanity check (Target_05 at 125 m).
            adapter.ResetToSpawn();
            cam.SetDesiredAimDirect(2f, -0.5f);
            Physics.SyncTransforms();
            for (int i = 0; i < 40; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(600 + i), 0f, 0f, true, true, 2f, 0.5f));
            }
            Physics.SyncTransforms();
            Assert.IsFalse(adapter.BarrelObstructed);
        }

        [UnityTest]
        public IEnumerator CombatTest_MinimalDynamicDefaultZeroClutterCountdownDistanceAndNonColorWarning()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            var cam = Object.FindAnyObjectByType<TrackedAimCameraController>();
            var tacHud = Object.FindAnyObjectByType<TacticalAimHud>();
            Assert.IsNotNull(adapter);
            Assert.IsNotNull(ctrl);
            Assert.IsNotNull(cam);
            Assert.IsNotNull(tacHud);

            // Default style is MinimalDynamic; large curved gauges & READY/BLOCKED/ALIGNING text are hidden.
            Assert.AreEqual(TacticalAimHudStyle.MinimalDynamic, tacHud.ActiveStyle);
            Assert.IsFalse(tacHud.AreCurvedArcsVisible, "MinimalDynamic must hide fixed curved alignment/reload gauges.");
            Assert.IsFalse(tacHud.IsAimStateLabelVisible, "MinimalDynamic must hide READY/BLOCKED/ALIGNING labels.");
            Assert.IsNotNull(tacHud.DistanceLabelRect);
            Assert.IsNotNull(tacHud.ReloadCountdownRect);
            Assert.IsNotNull(tacHud.MinimalRingGraphic, "v0.18.4 MinimalDynamic must use MinimalReticleRingGraphic.");
            Assert.IsTrue(tacHud.IsMinimalRingGraphicVisible);
            Assert.GreaterOrEqual(tacHud.CurrentMinimalRingDotCount, 36);
            Assert.LessOrEqual(tacHud.CurrentMinimalRingDotCount, 48);
            Assert.Greater(tacHud.DistanceLabelRect.anchoredPosition.x, 90f, "Distance must sit cleanly right of center dot with wider spacing.");
            Assert.Less(tacHud.ReloadCountdownRect.anchoredPosition.x, -90f, "Reload countdown must sit cleanly left of center dot with wider spacing.");

            // Aim at Target_01 -> green aligned dotted ring (no remaining arc), distance+backing visible, countdown+backing hidden while Ready.
            ctrl.enabled = false;
            ctrl.ResetTraining(resetVehicle: true);
            cam.SetExternalControl(true);
            cam.SetDesiredAimDirect(0f, -1.0f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float y, out float p);
            for (int i = 0; i < 30; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(i + 1), 0f, 0f, true, true, y, p));
                yield return null;
            }
            tacHud.RefreshNow();
            Assert.IsTrue(tacHud.IsDistanceLabelVisible);
            Assert.IsTrue(tacHud.IsDistanceBackingVisible);
            StringAssert.IsMatch(@"^\d+ m$", tacHud.CurrentDistanceLabelText);
            Assert.IsFalse(tacHud.IsReloadCountdownVisible, "Reload countdown stays hidden while Ready.");
            Assert.IsFalse(tacHud.IsReloadBackingVisible, "Reload backing hides cleanly while Ready.");
            Assert.AreEqual(TacticalAimHud.MinGreenColor, tacHud.CurrentMovingRingColor);
            Assert.IsFalse(tacHud.CurrentMinimalRingShowsRemainingArc, "Ready state must hide remaining orange/red arc.");
            Assert.AreEqual(1f, tacHud.CurrentMinimalRingProgress01, 0.001f);
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, tacHud.CurrentMovingRingRotationDeg), 1f);

            // Fire -> progressive reload animation synchronizes continuously across early, middle, and late reload -> Ready!
            ctrl.StepFixedExternal(new CombatCommand(1, firePressed: true, fireHeld: false));
            tacHud.RefreshNow();
            Assert.IsTrue(tacHud.IsReloadCountdownVisible);
            Assert.IsTrue(tacHud.IsReloadBackingVisible);
            Assert.IsTrue(tacHud.CurrentMinimalRingShowsRemainingArc, "Reloading must display contrasting remaining arc.");
            Assert.AreEqual(TacticalAimHud.MinYellowColor, tacHud.CurrentMovingRingColor);
            float pEarly = tacHud.CurrentMinimalRingProgress01;
            StringAssert.IsMatch(@"^\d+\.\d$", tacHud.CurrentReloadCountdownText);

            // Advance ~1.1 s (middle of 2.4 s reload)
            for (int i = 0; i < 66; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(10 + i), false, false));
            tacHud.RefreshNow();
            float pMid = tacHud.CurrentMinimalRingProgress01;
            Assert.Greater(pMid, pEarly + 0.35f, "Reload dot progress must advance smoothly during reload.");
            Assert.IsTrue(tacHud.CurrentMinimalRingShowsRemainingArc);

            // Advance ~0.9 s (late reload ~2.0 s elapsed)
            for (int i = 0; i < 54; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(80 + i), false, false));
            tacHud.RefreshNow();
            float pLate = tacHud.CurrentMinimalRingProgress01;
            Assert.Greater(pLate, pMid + 0.25f);
            Assert.Less(pLate, 0.99f);

            // Advance past 2.4 s -> clean transition back to Ready!
            for (int i = 0; i < 36; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(140 + i), false, false));
            tacHud.RefreshNow();
            Assert.IsFalse(tacHud.IsReloadCountdownVisible);
            Assert.IsFalse(tacHud.IsReloadBackingVisible);
            Assert.IsFalse(tacHud.CurrentMinimalRingShowsRemainingArc);
            Assert.AreEqual(1f, tacHud.CurrentMinimalRingProgress01, 0.001f);
            Assert.AreEqual(TacticalAimHud.MinGreenColor, tacHud.CurrentMovingRingColor);

            // Open sky -> distance and its translucent backing both hide cleanly.
            cam.SetDesiredAimDirect(0f, 30f);
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsFalse(tacHud.IsDistanceLabelVisible);
            Assert.IsFalse(tacHud.IsDistanceBackingVisible);

            // Genuine concrete obstacle -> orange color + 45 deg non-color rotation cue.
            adapter.ResetToSpawn();
            cam.SetDesiredAimDirect(24f, 0f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yo, out float po);
            for (int i = 0; i < 80; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(100 + i), 0f, 0f, true, true, yo, po));
                yield return null;
            }
            Physics.SyncTransforms();
            tacHud.RefreshNow();
            Assert.IsTrue(adapter.BarrelObstructed);
            Assert.AreEqual(TacticalAimHud.MinOrangeColor, tacHud.CurrentMovingRingColor);
            Assert.AreEqual(45f, Mathf.DeltaAngle(0f, tacHud.CurrentMovingRingRotationDeg), 2f);

            // Gunner view & F5 reset preserve MinimalDynamic.
            cam.SetViewMode(TrackedAimViewMode.Gunner);
            for (int i = 0; i < 16; i++) yield return null;
            ctrl.ResetTraining(resetVehicle: true);
            Assert.AreEqual(TacticalAimHudStyle.MinimalDynamic, tacHud.ActiveStyle);
            Assert.IsFalse(tacHud.AreCurvedArcsVisible);
            Assert.IsFalse(tacHud.IsAimStateLabelVisible);

            // Comparison HUD B stays intact and selectable (and hides MinimalReticleRingGraphic + numeric backings).
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);
            Assert.IsTrue(tacHud.AreCurvedArcsVisible);
            Assert.IsTrue(tacHud.IsAimStateLabelVisible);
            Assert.IsFalse(tacHud.IsMinimalRingGraphicVisible);
            Assert.IsFalse(tacHud.IsDistanceBackingVisible);
            Assert.IsFalse(tacHud.IsReloadBackingVisible);
            tacHud.SetStyle(TacticalAimHudStyle.MinimalDynamic);
            Assert.IsTrue(tacHud.IsMinimalRingGraphicVisible);
        }
    }

    public sealed class IF010CombatInputPlayModeTests : InputTestFixture
    {
        [UnityTest]
        public IEnumerator CombatInput_RespectsFocusPauseAndFreshPressAfterFocusLoss()
        {
            var op = SceneManager.LoadSceneAsync("CombatTest", LoadSceneMode.Single);
            while (!op.isDone) yield return null;
            yield return null;

            Mouse mouse = InputSystem.AddDevice<Mouse>();
            Keyboard kb = InputSystem.AddDevice<Keyboard>();
            var reader = Object.FindAnyObjectByType<PlayerInputReader>();
            Assert.IsNotNull(reader);
            var go = reader.gameObject;
            var ctrl = Object.FindAnyObjectByType<CombatTrainingController>();
            if (ctrl != null) ctrl.enabled = false;
            var adapter = Object.FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (adapter != null) adapter.enabled = false;

            try
            {
                Assert.IsTrue(reader.HasCombatMap, "PlayerInputReader must load the separate Combat action map.");
                yield return null;

                // Normal LMB press sets pending + held.
                Press(mouse.leftButton, queueEventOnly: true);
                yield return null;
                Assert.IsTrue(reader.IsFireHeld);
                Assert.IsTrue(reader.ConsumeFirePressed());
                Assert.IsFalse(reader.ConsumeFirePressed());

                // Pause (Esc) clears combat input and blocks new presses.
                Press(kb.escapeKey, queueEventOnly: true);
                yield return null;
                Assert.IsTrue(reader.IsPaused);
                Assert.IsFalse(reader.IsFireHeld);
                Assert.IsFalse(reader.ConsumeFirePressed());
                Release(kb.escapeKey, queueEventOnly: true);
                Release(mouse.leftButton, queueEventOnly: true);
                yield return null;

                // Unpause -> focus loss while holding LMB -> returning still blocks until fresh click.
                reader.SetPaused(false);
                Press(mouse.leftButton, queueEventOnly: true);
                yield return null;
                go.SendMessage("OnApplicationFocus", false);
                yield return null;
                Assert.IsFalse(reader.IsFireHeld);
                go.SendMessage("OnApplicationFocus", true);
                yield return null;
                Assert.IsFalse(reader.IsFireHeld, "Held LMB across focus loss must not misfire upon refocus.");

                // Releasing and pressing fresh works cleanly.
                Release(mouse.leftButton, queueEventOnly: true);
                yield return null;
                Press(mouse.leftButton, queueEventOnly: true);
                yield return null;
                Assert.IsTrue(reader.IsFireHeld);
                Assert.IsTrue(reader.ConsumeFirePressed());
            }
            finally
            {
                Release(mouse.leftButton, queueEventOnly: true);
                Release(kb.escapeKey, queueEventOnly: true);
                if (reader != null) reader.SetPaused(false);
            }
        }
    }
}
