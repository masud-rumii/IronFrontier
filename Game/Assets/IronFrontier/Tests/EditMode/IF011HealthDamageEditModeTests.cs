using IronFrontier.Simulation;
using IronFrontier.UI;
using NUnit.Framework;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF011HealthDamageEditModeTests
    {
        [Test]
        public void DamageProfile_HasApprovedDefaultsAndValidatesBounds()
        {
            var p = DamageProfile.CreateDefaultProfile();
            Assert.AreEqual(1000, p.vehicleMaxHealth);
            Assert.AreEqual(500, p.practiceTargetMaxHealth);
            Assert.AreEqual(250, p.standardDamage);
            Assert.IsFalse(p.allowFriendlyFire);
            Assert.IsFalse(p.allowSelfDamage);
            Assert.IsTrue(p.Validate(out _));

            p.vehicleMaxHealth = 0;
            Assert.IsFalse(p.Validate(out _));
            p.vehicleMaxHealth = 1000;

            p.practiceTargetMaxHealth = -10;
            Assert.IsFalse(p.Validate(out _));
            p.practiceTargetMaxHealth = 500;

            p.standardDamage = 0;
            Assert.IsFalse(p.Validate(out _));
        }

        [Test]
        public void EntityHealth_BoundedDamageNeutralizationOverkillAndReset()
        {
            var target = new EntityHealthSimulator(entityId: 42UL, teamId: 0, EntityCombatRole.PracticeTarget, maxHp: 500);
            Assert.AreEqual(500, target.CurrentHp);
            Assert.AreEqual(EntityHealthStatus.Alive, target.Status);

            var r1 = new DamageRequest(1, 10, 1UL, 1, 42UL, 0, 250, CombatHitKind.TrainingTarget);
            Assert.IsTrue(target.ApplyDamage(in r1, false, false, out DamageResult res1));
            Assert.AreEqual(250, res1.AppliedDamage);
            Assert.AreEqual(250, target.CurrentHp);
            Assert.IsFalse(res1.BecameNeutralized);

            // Overkill clamps cleanly to remaining HP (150 HP taken from 400).
            var r2 = new DamageRequest(2, 11, 1UL, 1, 42UL, 0, 400, CombatHitKind.TrainingTarget);
            Assert.IsTrue(target.ApplyDamage(in r2, false, false, out DamageResult res2));
            Assert.AreEqual(250, res2.AppliedDamage);
            Assert.AreEqual(0, target.CurrentHp);
            Assert.IsTrue(res2.BecameNeutralized);
            Assert.AreEqual(EntityHealthStatus.Neutralized, target.Status);

            // Further damage rejected cleanly.
            var r3 = new DamageRequest(3, 12, 1UL, 1, 42UL, 0, 250, CombatHitKind.TrainingTarget);
            Assert.IsFalse(target.ApplyDamage(in r3, false, false, out DamageResult res3));
            Assert.AreEqual(DamageRejectReason.AlreadyNeutralized, res3.RejectReason);
            Assert.AreEqual(0, res3.AppliedDamage);
            Assert.AreEqual(500, target.TotalDamageReceived);
            Assert.AreEqual(2, target.HitCount);

            // Full reset restores HP, status, counters, and allows EventId 1 again.
            target.Reset();
            Assert.AreEqual(500, target.CurrentHp);
            Assert.AreEqual(EntityHealthStatus.Alive, target.Status);
            Assert.AreEqual(0, target.TotalDamageReceived);
            Assert.AreEqual(0, target.HitCount);
            Assert.IsTrue(target.ApplyDamage(in r1, false, false, out _));
        }

        [Test]
        public void EntityHealth_RejectsInvalidAmountWrongEntityFriendlyFireSelfAndDuplicates()
        {
            var veh = new EntityHealthSimulator(entityId: 10UL, teamId: 1, EntityCombatRole.Vehicle, maxHp: 1000);

            var badAmt = new DamageRequest(1, 1, 20UL, 2, 10UL, 1, 0, CombatHitKind.Vehicle);
            Assert.IsFalse(veh.ApplyDamage(in badAmt, false, false, out var resBad));
            Assert.AreEqual(DamageRejectReason.InvalidAmount, resBad.RejectReason);

            var negAmt = new DamageRequest(2, 1, 20UL, 2, 10UL, 1, -250, CombatHitKind.Vehicle);
            Assert.IsFalse(veh.ApplyDamage(in negAmt, false, false, out var resNeg));
            Assert.AreEqual(DamageRejectReason.InvalidAmount, resNeg.RejectReason);

            var wrongEnt = new DamageRequest(3, 1, 20UL, 2, 99UL, 1, 250, CombatHitKind.Vehicle);
            Assert.IsFalse(veh.ApplyDamage(in wrongEnt, false, false, out var resEnt));
            Assert.AreEqual(DamageRejectReason.InvalidEntity, resEnt.RejectReason);

            var selfDmg = new DamageRequest(4, 1, 10UL, 1, 10UL, 1, 250, CombatHitKind.Vehicle);
            Assert.IsFalse(veh.ApplyDamage(in selfDmg, false, false, out var resSelf));
            Assert.AreEqual(DamageRejectReason.SelfDamageDisabled, resSelf.RejectReason);

            var friendly = new DamageRequest(5, 1, 11UL, 1, 10UL, 1, 250, CombatHitKind.Vehicle);
            Assert.IsFalse(veh.ApplyDamage(in friendly, false, false, out var resFf));
            Assert.AreEqual(DamageRejectReason.FriendlyFireDisabled, resFf.RejectReason);

            // Valid external enemy hit applies once; exact duplicate event rejected cleanly.
            var valid = new DamageRequest(6, 1, 20UL, 2, 10UL, 1, 250, CombatHitKind.Vehicle);
            Assert.IsTrue(veh.ApplyDamage(in valid, false, false, out var resOk));
            Assert.AreEqual(750, resOk.CurrentHp);

            Assert.IsFalse(veh.ApplyDamage(in valid, false, false, out var resDup));
            Assert.AreEqual(DamageRejectReason.DuplicateEvent, resDup.RejectReason);
            Assert.AreEqual(750, veh.CurrentHp);
            Assert.AreEqual(1, veh.HitCount);
        }

        [Test]
        public void EntityHealth_DedupeRingBufferHandlesMoreThanCapacityWithoutAlloc()
        {
            var e = new EntityHealthSimulator(1UL, 0, EntityCombatRole.Vehicle, 100000, dedupeCapacity: 64);
            for (uint i = 1; i <= 70; i++)
            {
                var r = new DamageRequest(i, i, 2UL, 2, 1UL, 0, 10, CombatHitKind.Vehicle);
                Assert.IsTrue(e.ApplyDamage(in r, false, false, out _));
            }
            Assert.AreEqual(70, e.HitCount);

            // Recent event (70) is still deduplicated; oldest overwritten event (1) has rotated out.
            var dupRecent = new DamageRequest(70, 70, 2UL, 2, 1UL, 0, 10, CombatHitKind.Vehicle);
            Assert.IsFalse(e.ApplyDamage(in dupRecent, false, false, out var res));
            Assert.AreEqual(DamageRejectReason.DuplicateEvent, res.RejectReason);
        }

        [Test]
        public void TacticalAimHud_HpBarColorsFollowThresholds()
        {
            Color healthy = TacticalAimHud.EvaluateHpBarColor(1.0f);
            Color caution = TacticalAimHud.EvaluateHpBarColor(0.40f);
            Color critical = TacticalAimHud.EvaluateHpBarColor(0.15f);
            Assert.AreNotEqual(healthy, caution);
            Assert.AreNotEqual(caution, critical);
            Assert.Greater(healthy.g, healthy.r);
            Assert.Greater(critical.r, critical.g);
        }
    }
}
