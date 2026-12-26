using System;
using IronFrontier.Simulation;
using Unity.Netcode;
using UnityEngine;

namespace IronFrontier.Networking
{
    /// <summary>
    /// Unreliable client-to-server wire DTO for tracked driving + turret aiming intent (IF-007).
    /// Measured serialized payload: 21 bytes (Sequence u32 + Throttle f32 + Steer f32 + Flags u8 +
    /// DesiredAimYawWorldDeg f32 + DesiredAimPitchWorldDeg f32). No client position, hit points,
    /// target IDs, deltaTime, or claimed sender identity.
    /// </summary>
    public struct TrackedVehicleCommandNet : INetworkSerializable
    {
        public const int SerializedByteSize = 21;
        public const byte FlagServiceBrake = 1 << 0;
        public const byte FlagHasAimTarget = 1 << 1;
        public const byte AllowedFlagsMask = FlagServiceBrake | FlagHasAimTarget;

        public uint Sequence;
        public float Throttle;
        public float Steer;
        public byte Flags;
        public float DesiredAimYawWorldDeg;
        public float DesiredAimPitchWorldDeg;

        public bool ServiceBrake => (Flags & FlagServiceBrake) != 0;
        public bool HasAimTarget => (Flags & FlagHasAimTarget) != 0;
        public bool HasReservedFlags => (Flags & ~AllowedFlagsMask) != 0;

        public TrackedAimDriveCommand ToCommand() => new TrackedAimDriveCommand(
            Sequence,
            Throttle,
            Steer,
            ServiceBrake,
            HasAimTarget,
            DesiredAimYawWorldDeg,
            DesiredAimPitchWorldDeg);

        public static TrackedVehicleCommandNet FromCommand(in TrackedAimDriveCommand command)
        {
            byte flags = 0;
            if (command.ServiceBrake) flags |= FlagServiceBrake;
            if (command.HasAimTarget) flags |= FlagHasAimTarget;
            return new TrackedVehicleCommandNet
            {
                Sequence = command.Sequence,
                Throttle = command.Throttle,
                Steer = command.Steer,
                Flags = flags,
                DesiredAimYawWorldDeg = command.DesiredAimYawWorldDeg,
                DesiredAimPitchWorldDeg = command.DesiredAimPitchWorldDeg
            };
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Sequence);
            serializer.SerializeValue(ref Throttle);
            serializer.SerializeValue(ref Steer);
            serializer.SerializeValue(ref Flags);
            serializer.SerializeValue(ref DesiredAimYawWorldDeg);
            serializer.SerializeValue(ref DesiredAimPitchWorldDeg);
        }
    }

    /// <summary>
    /// Compact quantized server-to-client authoritative tracked vehicle + turret snapshot DTO (IF-007).
    /// Excludes redundant OwnerClientId (supplied by NetworkObject ownership).
    /// Measured serialized payload: 61 bytes.
    ///
    /// Quantization scales & error bounds:
    ///   - Unsigned angles [0, 360): u16 -> ~0.00549 deg/step (hull yaw, turret yaw, desired yaw).
    ///   - Signed tilt/elev [-45, +45]: i16 -> ~0.00137 deg/step (hull pitch/roll, barrel pitch).
    ///   - Signed world pitch [-89, +89]: i16 -> ~0.00272 deg/step.
    ///   - Signed speeds [-25, +25] m/s: i16 -> ~0.00076 m/s/step.
    ///   - Signed yaw rate [-90, +90] deg/s: i16 -> ~0.00275 deg/s/step.
    ///   - Wheel compression [0, 0.25] m: u8 -> ~0.98 mm/step (12 wheels).
    ///   - EngineLoad [0, 1]: u8 -> ~0.39%/step.
    /// </summary>
    public struct TrackedVehicleStateNet : INetworkSerializable, IEquatable<TrackedVehicleStateNet>
    {
        public const int SerializedByteSize = 61;
        public const float MaxSpeedRangeMps = 25f;
        public const float MaxYawRateRangeDegPerSec = 90f;
        public const float MaxTiltRangeDeg = 45f;
        public const float MaxWorldPitchRangeDeg = 89f;
        public const float MaxWheelTravelM = 0.25f;

        public uint Tick;
        public uint LastProcessedSequence;
        public Vector3 Position;
        public ushort HullYawQ;
        public short HullPitchQ;
        public short HullRollQ;
        public short FwdSpeedQ;
        public short LatSpeedQ;
        public short YawRateQ;
        public short LeftTrackSpeedQ;
        public short RightTrackSpeedQ;
        public ushort TurretYawQ;
        public short BarrelPitchQ;
        public ushort DesiredYawQ;
        public short DesiredPitchQ;
        public byte W0, W1, W2, W3, W4, W5, W6, W7, W8, W9, W10, W11;
        public ushort GroundedMask;
        public ushort PackedMeta;
        public byte EngineLoadQ;

        public bool IsValidState => (PackedMeta & (1 << 9)) != 0;

        public static bool TryFromSnapshot(in TrackedVehicleAimStateSnapshot snap, out TrackedVehicleStateNet dto)
        {
            dto = default;
            if (!snap.IsValid) return false;

            TrackedVehicleStateSnapshot v = snap.Vehicle;
            TurretAimState t = snap.Turret;
            if (!IsFinite(v.Position.x) || !IsFinite(v.Position.y) || !IsFinite(v.Position.z) ||
                !IsFinite(v.YawDegrees) || !IsFinite(v.PitchDegrees) || !IsFinite(v.RollDegrees) ||
                !IsFinite(v.ForwardSpeedMps) || !IsFinite(v.LateralSpeedMps) || !IsFinite(v.YawRateDegPerSec) ||
                !IsFinite(v.LeftTrackSpeedMps) || !IsFinite(v.RightTrackSpeedMps) ||
                !IsFinite(t.TurretYawLocalDeg) || !IsFinite(t.BarrelPitchLocalDeg) ||
                !IsFinite(t.DesiredAimYawWorldDeg) || !IsFinite(t.DesiredAimPitchWorldDeg))
            {
                return false;
            }

            ushort meta = 0;
            meta |= (ushort)((int)v.DriveMode & 0x7);
            meta |= (ushort)(((int)v.DominantSurface & 0x7) << 3);
            if (v.IsAirborne) meta |= 1 << 6;
            if (v.RecoveredThisTick) meta |= 1 << 7;
            if (v.BlockedThisTick) meta |= 1 << 8;
            meta |= 1 << 9; // IsValidState
            if (t.IsAligned) meta |= 1 << 10;
            if (t.AtElevationLimit) meta |= 1 << 11;
            if (t.AtSelfClearanceLimit) meta |= 1 << 12;

            dto = new TrackedVehicleStateNet
            {
                Tick = v.Tick,
                LastProcessedSequence = v.LastProcessedSequence,
                Position = v.Position,
                HullYawQ = QuantizeAngle360(v.YawDegrees),
                HullPitchQ = QuantizeSigned(v.PitchDegrees, MaxTiltRangeDeg),
                HullRollQ = QuantizeSigned(v.RollDegrees, MaxTiltRangeDeg),
                FwdSpeedQ = QuantizeSigned(v.ForwardSpeedMps, MaxSpeedRangeMps),
                LatSpeedQ = QuantizeSigned(v.LateralSpeedMps, MaxSpeedRangeMps),
                YawRateQ = QuantizeSigned(v.YawRateDegPerSec, MaxYawRateRangeDegPerSec),
                LeftTrackSpeedQ = QuantizeSigned(v.LeftTrackSpeedMps, MaxSpeedRangeMps),
                RightTrackSpeedQ = QuantizeSigned(v.RightTrackSpeedMps, MaxSpeedRangeMps),
                TurretYawQ = QuantizeAngle360(t.TurretYawLocalDeg),
                BarrelPitchQ = QuantizeSigned(t.BarrelPitchLocalDeg, MaxTiltRangeDeg),
                DesiredYawQ = QuantizeAngle360(t.DesiredAimYawWorldDeg),
                DesiredPitchQ = QuantizeSigned(t.DesiredAimPitchWorldDeg, MaxWorldPitchRangeDeg),
                W0 = QuantizeWheel(v.Wheels.C0),
                W1 = QuantizeWheel(v.Wheels.C1),
                W2 = QuantizeWheel(v.Wheels.C2),
                W3 = QuantizeWheel(v.Wheels.C3),
                W4 = QuantizeWheel(v.Wheels.C4),
                W5 = QuantizeWheel(v.Wheels.C5),
                W6 = QuantizeWheel(v.Wheels.C6),
                W7 = QuantizeWheel(v.Wheels.C7),
                W8 = QuantizeWheel(v.Wheels.C8),
                W9 = QuantizeWheel(v.Wheels.C9),
                W10 = QuantizeWheel(v.Wheels.C10),
                W11 = QuantizeWheel(v.Wheels.C11),
                GroundedMask = v.Wheels.GroundedMask,
                PackedMeta = meta,
                EngineLoadQ = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(v.EngineLoad) * 255f), 0, 255)
            };
            return true;
        }

        public TrackedVehicleAimStateSnapshot ToSnapshot()
        {
            TrackedWheelTelemetry12 wheels = new TrackedWheelTelemetry12
            {
                C0 = DequantizeWheel(W0), C1 = DequantizeWheel(W1), C2 = DequantizeWheel(W2), C3 = DequantizeWheel(W3),
                C4 = DequantizeWheel(W4), C5 = DequantizeWheel(W5), C6 = DequantizeWheel(W6), C7 = DequantizeWheel(W7),
                C8 = DequantizeWheel(W8), C9 = DequantizeWheel(W9), C10 = DequantizeWheel(W10), C11 = DequantizeWheel(W11),
                GroundedMask = GroundedMask
            };

            int groundedCount = 0;
            for (int i = 0; i < 12; i++) if ((GroundedMask & (1 << i)) != 0) groundedCount++;

            float hullYaw = DequantizeAngle360(HullYawQ);
            float hullPitch = DequantizeSigned(HullPitchQ, MaxTiltRangeDeg);
            float hullRoll = DequantizeSigned(HullRollQ, MaxTiltRangeDeg);
            float fwd = DequantizeSigned(FwdSpeedQ, MaxSpeedRangeMps);
            float lat = DequantizeSigned(LatSpeedQ, MaxSpeedRangeMps);
            float turretYaw = DequantizeAngle360(TurretYawQ);
            float barrelPitch = DequantizeSigned(BarrelPitchQ, MaxTiltRangeDeg);
            float desiredYaw = DequantizeAngle360(DesiredYawQ);
            float desiredPitch = DequantizeSigned(DesiredPitchQ, MaxWorldPitchRangeDeg);

            Vector3 worldVel = Quaternion.Euler(0f, hullYaw, 0f) * new Vector3(lat, 0f, fwd);
            var vs = new TrackedVehicleStateSnapshot(
                Tick,
                LastProcessedSequence,
                Position,
                hullYaw,
                hullPitch,
                hullRoll,
                worldVel,
                fwd,
                lat,
                DequantizeSigned(YawRateQ, MaxYawRateRangeDegPerSec),
                DequantizeSigned(LeftTrackSpeedQ, MaxSpeedRangeMps),
                DequantizeSigned(RightTrackSpeedQ, MaxSpeedRangeMps),
                EngineLoadQ / 255f,
                0f,
                (SurfaceType)((PackedMeta >> 3) & 0x7),
                (TrackedDriveMode)(PackedMeta & 0x7),
                groundedCount,
                (PackedMeta & (1 << 6)) != 0,
                (PackedMeta & (1 << 7)) != 0,
                (PackedMeta & (1 << 8)) != 0,
                0f,
                0f,
                in wheels,
                IsValidState);

            Vector3 actualDir = TurretAimSimulator.GetBarrelWorldDirection(hullPitch, hullYaw, hullRoll, turretYaw, barrelPitch);
            Vector3 desiredDir = TurretAimSimulator.DirectionFromWorldAngles(desiredYaw, desiredPitch);
            float angErr = Vector3.Angle(actualDir, desiredDir);

            var ts = new TurretAimState(
                turretYaw,
                barrelPitch,
                desiredYaw,
                desiredPitch,
                angErr,
                (PackedMeta & (1 << 10)) != 0,
                (PackedMeta & (1 << 11)) != 0,
                (PackedMeta & (1 << 12)) != 0,
                IsValidState);

            return new TrackedVehicleAimStateSnapshot(in vs, in ts);
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Tick);
            serializer.SerializeValue(ref LastProcessedSequence);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref HullYawQ);
            serializer.SerializeValue(ref HullPitchQ);
            serializer.SerializeValue(ref HullRollQ);
            serializer.SerializeValue(ref FwdSpeedQ);
            serializer.SerializeValue(ref LatSpeedQ);
            serializer.SerializeValue(ref YawRateQ);
            serializer.SerializeValue(ref LeftTrackSpeedQ);
            serializer.SerializeValue(ref RightTrackSpeedQ);
            serializer.SerializeValue(ref TurretYawQ);
            serializer.SerializeValue(ref BarrelPitchQ);
            serializer.SerializeValue(ref DesiredYawQ);
            serializer.SerializeValue(ref DesiredPitchQ);
            serializer.SerializeValue(ref W0);
            serializer.SerializeValue(ref W1);
            serializer.SerializeValue(ref W2);
            serializer.SerializeValue(ref W3);
            serializer.SerializeValue(ref W4);
            serializer.SerializeValue(ref W5);
            serializer.SerializeValue(ref W6);
            serializer.SerializeValue(ref W7);
            serializer.SerializeValue(ref W8);
            serializer.SerializeValue(ref W9);
            serializer.SerializeValue(ref W10);
            serializer.SerializeValue(ref W11);
            serializer.SerializeValue(ref GroundedMask);
            serializer.SerializeValue(ref PackedMeta);
            serializer.SerializeValue(ref EngineLoadQ);
        }

        public bool Equals(TrackedVehicleStateNet other)
        {
            return Tick == other.Tick &&
                   LastProcessedSequence == other.LastProcessedSequence &&
                   Position.Equals(other.Position) &&
                   HullYawQ == other.HullYawQ &&
                   HullPitchQ == other.HullPitchQ &&
                   HullRollQ == other.HullRollQ &&
                   FwdSpeedQ == other.FwdSpeedQ &&
                   LatSpeedQ == other.LatSpeedQ &&
                   YawRateQ == other.YawRateQ &&
                   LeftTrackSpeedQ == other.LeftTrackSpeedQ &&
                   RightTrackSpeedQ == other.RightTrackSpeedQ &&
                   TurretYawQ == other.TurretYawQ &&
                   BarrelPitchQ == other.BarrelPitchQ &&
                   DesiredYawQ == other.DesiredYawQ &&
                   DesiredPitchQ == other.DesiredPitchQ &&
                   W0 == other.W0 && W1 == other.W1 && W2 == other.W2 && W3 == other.W3 &&
                   W4 == other.W4 && W5 == other.W5 && W6 == other.W6 && W7 == other.W7 &&
                   W8 == other.W8 && W9 == other.W9 && W10 == other.W10 && W11 == other.W11 &&
                   GroundedMask == other.GroundedMask &&
                   PackedMeta == other.PackedMeta &&
                   EngineLoadQ == other.EngineLoadQ;
        }

        public override bool Equals(object obj) => obj is TrackedVehicleStateNet other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Tick, Position, HullYawQ, TurretYawQ, BarrelPitchQ, GroundedMask, PackedMeta);

        public static ushort QuantizeAngle360(float deg) =>
            (ushort)Mathf.Clamp(Mathf.RoundToInt(Mathf.Repeat(deg, 360f) / 360f * 65535f), 0, 65535);
        public static float DequantizeAngle360(ushort q) => (q / 65535f) * 360f;
        public static short QuantizeSigned(float value, float maxAbs) =>
            (short)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(value, -maxAbs, maxAbs) / maxAbs * 32767f), -32767, 32767);
        public static float DequantizeSigned(short q, float maxAbs) => (q / 32767f) * maxAbs;
        public static byte QuantizeWheel(float compM) =>
            (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp(compM, 0f, MaxWheelTravelM) / MaxWheelTravelM * 255f), 0, 255);
        public static float DequantizeWheel(byte q) => (q / 255f) * MaxWheelTravelM;
        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
