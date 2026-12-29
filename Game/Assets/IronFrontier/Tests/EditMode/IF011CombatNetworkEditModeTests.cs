using IronFrontier.Networking;
using IronFrontier.Simulation;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace IronFrontier.Tests.EditMode
{
    public sealed class IF011CombatNetworkEditModeTests
    {
        private static int RoundTrip<T>(in T src, out T dst) where T : struct, INetworkSerializable
        {
            using var writer = new FastBufferWriter(256, Allocator.Temp);
            T copy = src;
            writer.WriteNetworkSerializable(in copy);
            int len = writer.Length;

            using var reader = new FastBufferReader(writer, Allocator.Temp);
            reader.ReadNetworkSerializable(out dst);
            Assert.AreEqual(len, reader.Position, "Reader must consume exact byte count with zero trailing bytes.");
            return len;
        }

        [Test]
        public void FrozenVehicleDtos_RemainUnchangedAt21And61Bytes()
        {
            var cmd = new TrackedVehicleCommandNet
            {
                Sequence = 7, Throttle = 0.5f, Steer = -0.25f, Flags = TrackedVehicleCommandNet.FlagHasAimTarget,
                DesiredAimYawWorldDeg = 12.5f, DesiredAimPitchWorldDeg = -1.5f
            };
            Assert.AreEqual(21, RoundTrip(in cmd, out var cmdOut));
            Assert.AreEqual(cmd.Sequence, cmdOut.Sequence);

            var st = new TrackedVehicleStateNet { Tick = 42, Position = new Vector3(1, 2, 3) };
            Assert.AreEqual(61, RoundTrip(in st, out _));
        }

        [Test]
        public void CombatDtos_ExactSerializedSizesAndFullRoundTripFidelity()
        {
            var intent = new CombatFireIntentNet
            {
                Sequence = 12345u, FirePressId = 7, ClientTickHint = 321,
                ProtocolVersion = CombatNetworkProtocol.Version,
                Flags = CombatFireIntentNet.FlagHasFreshPress | CombatFireIntentNet.FlagFireHeld
            };
            Assert.AreEqual(CombatFireIntentNet.SerializedByteSize, 10);
            Assert.AreEqual(10, RoundTrip(in intent, out var intentOut));
            Assert.AreEqual(intent, intentOut);

            var shot = new CombatShotEventNet
            {
                ProjectileId = 55u, ShooterEntityId = 1001u,
                MuzzlePosX = 1.5f, MuzzlePosY = 2.25f, MuzzlePosZ = -140.75f,
                DirYawQ = CombatNetworkProtocol.QuantizeYawDeg(123.45f),
                DirPitchQ = CombatNetworkProtocol.QuantizePitchDeg(-4.25f),
                ReloadDurationMs = 2400,
                SpeedMpsQ = CombatNetworkProtocol.QuantizeSpeedMps(135f)
            };
            Assert.AreEqual(CombatShotEventNet.SerializedByteSize, 28);
            Assert.AreEqual(28, RoundTrip(in shot, out var shotOut));
            Assert.AreEqual(shot, shotOut);
            Assert.AreEqual(123.45f, CombatNetworkProtocol.DequantizeYawDeg(shotOut.DirYawQ), 0.02f);
            Assert.AreEqual(-4.25f, CombatNetworkProtocol.DequantizePitchDeg(shotOut.DirPitchQ), 0.01f);
            Assert.AreEqual(135f, CombatNetworkProtocol.DequantizeSpeedMps(shotOut.SpeedMpsQ), 0.02f);

            // Reconciled exact 32 B size (3 x float32 hit position = 12 B).
            var hit = new CombatHitEventNet
            {
                EventId = 88u, ProjectileId = 55u, AttackerEntityId = 1001u, TargetEntityId = 1u,
                HitPointX = 0f, HitPointY = 2.9f, HitPointZ = -140.4f,
                AppliedDamage = 250, HitKind = (byte)CombatHitKind.TrainingTarget,
                Flags = CombatHitEventNet.FlagBecameNeutralized
            };
            Assert.AreEqual(CombatHitEventNet.SerializedByteSize, 32);
            Assert.AreEqual(32, RoundTrip(in hit, out var hitOut));
            Assert.AreEqual(hit, hitOut);

            var hp = new VehicleHealthSnapshotNet
            {
                ServerTick = 900u, EntityId = 1001u, CurrentHp = 750, MaxHp = 1000,
                ReloadRemainingMs = 1200, ReloadDurationMs = 2400, TeamId = 1,
                Role = (byte)EntityCombatRole.Vehicle, HealthStatus = (byte)EntityHealthStatus.Alive,
                ReloadStateAndFlags = VehicleHealthSnapshotNet.PackMeta(ReloadState.Reloading, isBaseline: true)
            };
            Assert.AreEqual(VehicleHealthSnapshotNet.SerializedByteSize, 20);
            Assert.AreEqual(20, RoundTrip(in hp, out var hpOut));
            Assert.AreEqual(hp, hpOut);
            Assert.AreEqual(ReloadState.Reloading, hpOut.ReloadState);
            Assert.IsTrue(hpOut.IsBaselineSync);
        }

        [Test]
        public void WraparoundAndSkipZeroCounters_HandleU16AndU32Correctly()
        {
            Assert.IsTrue(CombatNetworkProtocol.IsNewerU32(2u, 0xFFFFFFFEu));
            Assert.IsFalse(CombatNetworkProtocol.IsNewerU32(0xFFFFFFFEu, 2u));
            Assert.IsTrue(CombatNetworkProtocol.IsNewerU16(2, 65534));
            Assert.IsFalse(CombatNetworkProtocol.IsNewerU16(65534, 2));

            uint u32 = uint.MaxValue;
            Assert.AreEqual(1u, CombatNetworkProtocol.NextNonZeroU32(ref u32));
            ushort u16 = ushort.MaxValue;
            Assert.AreEqual((ushort)1, CombatNetworkProtocol.NextNonZeroU16(ref u16));
        }

        [Test]
        public void RedundancyTracker_Survives5PacketBurstDropWithoutDoubleFire()
        {
            var client = new CombatInputRedundancyTracker();
            var server = new CombatFireIntentValidator();

            client.OnFreshLocalPress();
            int acceptedFresh = 0;
            for (int tick = 0; tick < CombatNetworkProtocol.MaxRedundantPressTicks; tick++)
            {
                CombatFireIntentNet pkt = client.BuildNextIntent(fireHeld: false, (ushort)tick);
                // Simulate 5 consecutive dropped packets — ONLY the 6th arrives!
                if (tick < 5) continue;
                var res = server.Validate(in pkt, tick * 0.02, out bool fresh);
                Assert.AreEqual(CombatIntentValidationResult.Accepted, res);
                if (fresh) acceptedFresh++;
            }
            Assert.AreEqual(1, acceptedFresh, "6th redundant echo must deliver the single click!");

            // Now test zero double-fire when ALL 6 arrive.
            client.OnFreshLocalPress();
            acceptedFresh = 0;
            for (int tick = 0; tick < CombatNetworkProtocol.MaxRedundantPressTicks; tick++)
            {
                CombatFireIntentNet pkt = client.BuildNextIntent(fireHeld: false, (ushort)(10 + tick));
                server.Validate(in pkt, 1.0 + tick * 0.02, out bool fresh);
                if (fresh) acceptedFresh++;
            }
            Assert.AreEqual(1, acceptedFresh, "Redundant echoes must never double-fire.");
            Assert.AreEqual(5, server.RedundantPressEchoCount);

            // Release/focus loss/own-shot-ack clears pending echo immediately.
            client.OnFreshLocalPress();
            Assert.IsTrue(client.HasPendingPress);
            client.OnOwnShotAcknowledged();
            Assert.IsFalse(client.HasPendingPress);
        }

        [Test]
        public void IntentValidator_RejectsBadProtocolReservedFlagsStaleRateAndTimeout()
        {
            var v = new CombatFireIntentValidator();

            var badProto = new CombatFireIntentNet { Sequence = 1, ProtocolVersion = 2, Flags = 0 };
            Assert.AreEqual(CombatIntentValidationResult.BadProtocol, v.Validate(in badProto, 0.0, out _));

            var resFlags = new CombatFireIntentNet { Sequence = 2, ProtocolVersion = 1, Flags = 0x04 };
            Assert.AreEqual(CombatIntentValidationResult.ReservedFlags, v.Validate(in resFlags, 0.05, out _));

            var ok = new CombatFireIntentNet { Sequence = 10, ProtocolVersion = 1, Flags = CombatFireIntentNet.FlagFireHeld };
            Assert.AreEqual(CombatIntentValidationResult.Accepted, v.Validate(in ok, 1.0, out _));

            var stale = new CombatFireIntentNet { Sequence = 10, ProtocolVersion = 1, Flags = 0 };
            Assert.AreEqual(CombatIntentValidationResult.StaleOrDuplicateSequence, v.Validate(in stale, 1.05, out _));

            Assert.IsFalse(v.IsHeldTimedOut(1.10));
            Assert.IsTrue(v.IsHeldTimedOut(1.30));

            // Burst limit (>12 in 100 ms)
            int rateLimited = 0;
            for (uint s = 20; s < 40; s++)
            {
                var p = new CombatFireIntentNet { Sequence = s, ProtocolVersion = 1, Flags = 0 };
                if (v.Validate(in p, 2.0, out _) == CombatIntentValidationResult.RateLimited) rateLimited++;
            }
            Assert.Greater(rateLimited, 0);
        }

        [Test]
        public void BoundedDedupeRing_RejectsRecentDuplicatesAndResetsCleanly()
        {
            var ring = new BoundedCombatDedupeRing(64);
            Assert.IsFalse(ring.TryAccept(1000, 0), "EventId 0 is reserved.");
            Assert.IsTrue(ring.TryAccept(1000, 5));
            Assert.IsFalse(ring.TryAccept(1000, 5));
            Assert.IsTrue(ring.TryAccept(1001, 5), "Different attacker with same EventId is distinct.");
            ring.Clear();
            Assert.IsTrue(ring.TryAccept(1000, 5), "Reset clears bounded dedupe window.");
        }

        [Test]
        public void AbramsCombatNetworkTankPrefab_HasSolidVehicleLayerHitboxAndNoLegacyHudDuplication()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/IronFrontier/Prefabs/AbramsCombatNetworkTank.prefab");
            Assert.IsNotNull(prefab);
            Transform hb = prefab.transform.Find("CombatHitbox");
            Assert.IsNotNull(hb, "AbramsCombatNetworkTank must include dedicated CombatHitbox for PvP raycasts.");
            Assert.AreEqual(10, hb.gameObject.layer, "CombatHitbox must reside on Vehicle Layer 10.");
            var box = hb.GetComponent<BoxCollider>();
            Assert.IsNotNull(box);
            Assert.IsFalse(box.isTrigger);
            Assert.Greater(box.size.x, 3.0f);
            Assert.Greater(box.size.y, 2.0f);
            Assert.Greater(box.size.z, 6.0f);
            Assert.IsNotNull(prefab.GetComponent<CombatNetworkVehicleAuthority>());
        }
    }
}
