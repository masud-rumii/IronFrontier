using System.Collections;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace IronFrontier.Tests.PlayMode
{
    public sealed class IF011HealthDamagePlayModeTests
    {
        [UnityTest]
        public IEnumerator CombatTest_TargetHealthDamageNeutralizationHudAndResetWorkDeterministically()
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

            // Inward-pointing translucent polygon backings wired in right directions.
            Assert.IsNotNull(tacHud.ReloadBackingGraphic);
            Assert.IsNotNull(tacHud.DistanceBackingGraphic);
            Assert.IsTrue(tacHud.ReloadBackingGraphic.PointRight, "Left reload polygon must point inward (right).");
            Assert.IsFalse(tacHud.DistanceBackingGraphic.PointRight, "Right distance polygon must point inward (left).");

            ctrl.enabled = false;
            ctrl.ResetTraining(resetVehicle: true);
            cam.SetExternalControl(true);
            cam.SetDesiredAimDirect(0f, -1.0f);
            Physics.SyncTransforms();
            cam.ResolveTurretAimAngles(adapter.BarrelPivot.position, out float yaw, out float pitch);
            for (int i = 0; i < 30; i++)
            {
                adapter.StepFixedExternal(new TrackedAimDriveCommand((uint)(i + 1), 0f, 0f, true, true, yaw, pitch));
                yield return null;
            }
            tacHud.RefreshNow();

            // Player HP starts at 1000 / 1000; Target_01 starts at 500 / 500.
            Assert.IsTrue(tacHud.IsPlayerHpVisible);
            Assert.AreEqual("1000 / 1000", tacHud.CurrentPlayerHpText);
            Assert.AreEqual(1f, tacHud.CurrentPlayerHpFill01, 0.001f);

            TrainingTargetPractice t1 = ctrl.Targets[0];
            Assert.AreEqual(500, t1.MaxHealth);
            Assert.AreEqual(500, t1.CurrentHealth);
            Assert.IsFalse(t1.IsNeutralized);

            // Shot 1: 250 HP damage -> target 250 / 500, popup "-250", target bar visible.
            ctrl.StepFixedExternal(new CombatCommand(1, firePressed: true, fireHeld: false));
            for (int i = 0; i < 30; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(2 + i), false, false));
            tacHud.RefreshNow();
            Assert.AreEqual(250, t1.CurrentHealth);
            Assert.IsFalse(t1.IsNeutralized);
            Assert.AreEqual(1, ctrl.WeaponSim.HitsScored);
            Assert.AreEqual(250, ctrl.TotalDamageDealt);
            Assert.IsTrue(tacHud.IsDamagePopupVisible);
            Assert.AreEqual("-250", tacHud.CurrentDamagePopupText);
            Assert.IsTrue(tacHud.IsTargetHpVisible);
            Assert.AreEqual("250 / 500", tacHud.CurrentTargetHpText);

            // Advance past 2.4 s reload, then Shot 2: target neutralized at 0 HP!
            for (int i = 0; i < 160; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(40 + i), false, false));
            ctrl.StepFixedExternal(new CombatCommand(200, firePressed: true, fireHeld: false));
            for (int i = 0; i < 30; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(201 + i), false, false));
            tacHud.RefreshNow();
            Assert.AreEqual(0, t1.CurrentHealth);
            Assert.IsTrue(t1.IsNeutralized);
            Assert.AreEqual(1, ctrl.TargetsNeutralizedCount);
            Assert.AreEqual(2, ctrl.WeaponSim.HitsScored);
            Assert.AreEqual(500, ctrl.TotalDamageDealt);
            Assert.AreEqual("NEUTRALIZED", tacHud.CurrentTargetHpText);

            // Shot 3 against neutralized target must NOT award extra damage or hits.
            for (int i = 0; i < 160; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(240 + i), false, false));
            ctrl.StepFixedExternal(new CombatCommand(400, firePressed: true, fireHeld: false));
            for (int i = 0; i < 30; i++) ctrl.StepFixedExternal(new CombatCommand((uint)(401 + i), false, false));
            Assert.AreEqual(0, t1.CurrentHealth);
            Assert.AreEqual(2, ctrl.WeaponSim.HitsScored, "Neutralized target must not inflate HitsScored.");
            Assert.AreEqual(500, ctrl.TotalDamageDealt, "Neutralized target must not award extra damage.");

            // Player received-damage: self-damage rejected, external enemy hit updates HP + vignette.
            var selfReq = new DamageRequest(900, 0, CombatTrainingController.PlayerEntityId, 1, CombatTrainingController.PlayerEntityId, 1, 250, CombatHitKind.Vehicle);
            Assert.IsFalse(ctrl.ApplyPlayerDamage(in selfReq, out var selfRes));
            Assert.AreEqual(DamageRejectReason.SelfDamageDisabled, selfRes.RejectReason);
            Assert.AreEqual(1000, ctrl.PlayerHealth.CurrentHp);

            Assert.IsTrue(ctrl.SimulateExternalTestHitOnPlayer(250));
            tacHud.RefreshNow();
            Assert.AreEqual(750, ctrl.PlayerHealth.CurrentHp);
            Assert.AreEqual("750 / 1000", tacHud.CurrentPlayerHpText);
            Assert.AreEqual(0.75f, tacHud.CurrentPlayerHpFill01, 0.001f);
            Assert.IsTrue(tacHud.IsDamageVignetteVisible);

            // F5 training reset restores everything cleanly.
            ctrl.ResetTraining(resetVehicle: true);
            tacHud.RefreshNow();
            Assert.AreEqual(1000, ctrl.PlayerHealth.CurrentHp);
            Assert.AreEqual("1000 / 1000", tacHud.CurrentPlayerHpText);
            Assert.AreEqual(500, t1.CurrentHealth);
            Assert.IsFalse(t1.IsNeutralized);
            Assert.AreEqual(0, ctrl.TotalDamageDealt);
            Assert.AreEqual(0, ctrl.TargetsNeutralizedCount);
            Assert.AreEqual(TacticalAimHudStyle.MinimalDynamic, tacHud.ActiveStyle);
        }
    }
}
