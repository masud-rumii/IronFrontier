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
            Assert.AreEqual("0.18", cfg.releaseVersion);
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
            Assert.AreEqual(TacticalAimHudStyle.MinimalMilitaryB, tacHud.ActiveStyle, "MinimalMilitaryB (Design B) must be the default CombatTest aiming HUD.");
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
            Assert.AreEqual(TacticalAimHudStyle.MinimalMilitaryB, tacHud.ActiveStyle, "Gunner view must keep HUD Design B active.");
            Assert.AreEqual(TrackedReticleVisualStatus.DirectionAligned, tacHud.CurrentAimStatus);
            Assert.Less(tacHud.CurrentConvergenceErrorPx, 12f, "Converged gunner barrel marker must nest cleanly onto central crosshair.");

            // Training reset (F5) must preserve whichever HUD design is currently active.
            ctrl.ResetTraining(resetVehicle: true);
            Assert.AreEqual(TacticalAimHudStyle.MinimalMilitaryB, tacHud.ActiveStyle);
            tacHud.SetStyle(TacticalAimHudStyle.ImmersiveCircularC);
            ctrl.ResetTraining(resetVehicle: true);
            Assert.AreEqual(TacticalAimHudStyle.ImmersiveCircularC, tacHud.ActiveStyle, "Training reset must not override selected HUD style.");
            tacHud.SetStyle(TacticalAimHudStyle.MinimalMilitaryB);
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
