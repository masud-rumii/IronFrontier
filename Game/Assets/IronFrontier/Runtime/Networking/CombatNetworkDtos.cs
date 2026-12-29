using System;
using IronFrontier.Simulation;
using Unity.Netcode;
using UnityEngine;

namespace IronFrontier.Networking
{
    public static class CombatNetworkProtocol
    {
        public const byte Version = 1;
        public const int MaxRedundantPressTicks = 6; // ~100 ms at 60 Hz
        public const double HeldInputTimeoutSeconds = 0.25;
        public const int MaxIntentsPerSecond = 60;
        public const int MaxBurstIntentsPer100Ms = 12;
        public const int MaxHardViolationsPerWindow = 50;
        public const int MaxRetiredEntityIds = 256;
        public const uint FirstVehicleEntityId = 1000u;

        /// <summary>RFC-1982 modular signed delta check for uint32 sequence/tick/event counters.</summary>
        public static bool IsNewerU32(uint candidate, uint reference) =>
            unchecked((int)(candidate - reference)) > 0;

        /// <summary>RFC-1982 modular signed delta check for uint16 FirePressId counters.</summary>
        public static bool IsNewerU16(ushort candidate, ushort reference) =>
            unchecked((short)(candidate - reference)) > 0;

        /// <summary>Monotonic non-zero increment skipping reserved 0 on wrap.</summary>
        public static uint NextNonZeroU32(ref uint counter)
        {
            counter = counter == uint.MaxValue ? 1u : counter + 1u;
            return counter;
        }

        /// <summary>Monotonic non-zero increment skipping reserved 0 on wrap.</summary>
        public static ushort NextNonZeroU16(ref ushort counter)
        {
            counter = counter == ushort.MaxValue ? (ushort)1 : (ushort)(counter + 1);
            return counter;
        }

        public static ushort QuantizeYawDeg(float yawDeg)
        {
            float wrapped = Mathf.Repeat(yawDeg, 360f);
            return (ushort)Mathf.Clamp(Mathf.RoundToInt((wrapped / 360f) * 65535f), 0, 65535);
        }

        public static float DequantizeYawDeg(ushort q) => (q / 65535f) * 360f;

        public static short QuantizePitchDeg(float pitchDeg)
        {
            float clamped = Mathf.Clamp(pitchDeg, -89f, 89f);
            return (short)Mathf.Clamp(Mathf.RoundToInt((clamped / 89f) * 32767f), short.MinValue, short.MaxValue);
        }

        public static float DequantizePitchDeg(short q) => (q / 32767f) * 89f;

        public static ushort QuantizeSpeedMps(float speedMps)
        {
            float clamped = Mathf.Clamp(speedMps, 0f, 500f);
            return (ushort)Mathf.Clamp(Mathf.RoundToInt((clamped / 500f) * 65535f), 0, 65535);
        }

        public static float DequantizeSpeedMps(ushort q) => (q / 65535f) * 500f;

        public static void DirectionToYawPitch(Vector3 dir, out float yawDeg, out float pitchDeg)
        {
            Vector3 n = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            yawDeg = Mathf.Repeat(Mathf.Atan2(n.x, n.z) * Mathf.Rad2Deg, 360f);
            pitchDeg = Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        public static Vector3 YawPitchToDirection(float yawDeg, float pitchDeg)
        {
            float yr = yawDeg * Mathf.Deg2Rad;
            float pr = pitchDeg * Mathf.Deg2Rad;
            float cp = Mathf.Cos(pr);
            return new Vector3(Mathf.Sin(yr) * cp, Mathf.Sin(pr), Mathf.Cos(yr) * cp).normalized;
        }
    }

    /// <summary>
    /// Client-to-server unreliable combat intent DTO (IF-011). Exact serialized size: 10 bytes.
    /// Carries intent only — zero client muzzle pose, damage, target ID, team ID, or sender claims.
    /// </summary>
    public struct CombatFireIntentNet : INetworkSerializable, IEquatable<CombatFireIntentNet>
    {
        public const int SerializedByteSize = 10;
        public const byte FlagHasFreshPress = 1 << 0;
        public const byte FlagFireHeld = 1 << 1;
        public const byte AllowedFlagsMask = FlagHasFreshPress | FlagFireHeld;

        public uint Sequence;
        public ushort FirePressId;
        public ushort ClientTickHint;
        public byte ProtocolVersion;
        public byte Flags;

        public bool HasFreshPress => (Flags & FlagHasFreshPress) != 0;
        public bool FireHeld => (Flags & FlagFireHeld) != 0;
        public bool HasReservedFlags => (Flags & ~AllowedFlagsMask) != 0;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Sequence);
            serializer.SerializeValue(ref FirePressId);
            serializer.SerializeValue(ref ClientTickHint);
            serializer.SerializeValue(ref ProtocolVersion);
            serializer.SerializeValue(ref Flags);
        }

        public bool Equals(CombatFireIntentNet other) =>
            Sequence == other.Sequence &&
            FirePressId == other.FirePressId &&
            ClientTickHint == other.ClientTickHint &&
            ProtocolVersion == other.ProtocolVersion &&
            Flags == other.Flags;

        public override bool Equals(object obj) => obj is CombatFireIntentNet other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Sequence, FirePressId, ClientTickHint, ProtocolVersion, Flags);
    }

    /// <summary>
    /// Server-to-all reliable authoritative shot confirmation DTO (IF-011). Exact serialized size: 28 bytes.
    /// Clients spawn cosmetic tracers ONLY from this authoritative event.
    /// </summary>
    public struct CombatShotEventNet : INetworkSerializable, IEquatable<CombatShotEventNet>
    {
        public const int SerializedByteSize = 28;

        public uint ProjectileId;
        public uint ShooterEntityId;
        public float MuzzlePosX;
        public float MuzzlePosY;
        public float MuzzlePosZ;
        public ushort DirYawQ;
        public short DirPitchQ;
        public ushort ReloadDurationMs;
        public ushort SpeedMpsQ;

        public Vector3 MuzzlePosition => new Vector3(MuzzlePosX, MuzzlePosY, MuzzlePosZ);
        public bool HasFinitePosition =>
            float.IsFinite(MuzzlePosX) && float.IsFinite(MuzzlePosY) && float.IsFinite(MuzzlePosZ);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref ProjectileId);
            serializer.SerializeValue(ref ShooterEntityId);
            serializer.SerializeValue(ref MuzzlePosX);
            serializer.SerializeValue(ref MuzzlePosY);
            serializer.SerializeValue(ref MuzzlePosZ);
            serializer.SerializeValue(ref DirYawQ);
            serializer.SerializeValue(ref DirPitchQ);
            serializer.SerializeValue(ref ReloadDurationMs);
            serializer.SerializeValue(ref SpeedMpsQ);
        }

        public bool Equals(CombatShotEventNet other) =>
            ProjectileId == other.ProjectileId &&
            ShooterEntityId == other.ShooterEntityId &&
            MuzzlePosX.Equals(other.MuzzlePosX) &&
            MuzzlePosY.Equals(other.MuzzlePosY) &&
            MuzzlePosZ.Equals(other.MuzzlePosZ) &&
            DirYawQ == other.DirYawQ &&
            DirPitchQ == other.DirPitchQ &&
            ReloadDurationMs == other.ReloadDurationMs &&
            SpeedMpsQ == other.SpeedMpsQ;

        public override bool Equals(object obj) => obj is CombatShotEventNet other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(ProjectileId, ShooterEntityId, DirYawQ, DirPitchQ, SpeedMpsQ);
    }

    /// <summary>
    /// Server-to-all reliable authoritative hit/damage event DTO (IF-011). Exact serialized size: 32 bytes.
    /// Reconciles earlier 24 B vs 32 B inconsistency explicitly (3 x float32 world hit position = 12 B).
    /// </summary>
    public struct CombatHitEventNet : INetworkSerializable, IEquatable<CombatHitEventNet>
    {
        public const int SerializedByteSize = 32;
        public const byte FlagBecameNeutralized = 1 << 0;
        public const byte FlagIsTargetVehicle = 1 << 1;
        public const byte AllowedFlagsMask = FlagBecameNeutralized | FlagIsTargetVehicle;

        public uint EventId;
        public uint ProjectileId;
        public uint AttackerEntityId;
        public uint TargetEntityId;
        public float HitPointX;
        public float HitPointY;
        public float HitPointZ;
        public ushort AppliedDamage;
        public byte HitKind;
        public byte Flags;

        public Vector3 HitPoint => new Vector3(HitPointX, HitPointY, HitPointZ);
        public bool BecameNeutralized => (Flags & FlagBecameNeutralized) != 0;
        public bool IsTargetVehicle => (Flags & FlagIsTargetVehicle) != 0;
        public bool HasReservedFlags => (Flags & ~AllowedFlagsMask) != 0;
        public bool HasFinitePosition =>
            float.IsFinite(HitPointX) && float.IsFinite(HitPointY) && float.IsFinite(HitPointZ);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref EventId);
            serializer.SerializeValue(ref ProjectileId);
            serializer.SerializeValue(ref AttackerEntityId);
            serializer.SerializeValue(ref TargetEntityId);
            serializer.SerializeValue(ref HitPointX);
            serializer.SerializeValue(ref HitPointY);
            serializer.SerializeValue(ref HitPointZ);
            serializer.SerializeValue(ref AppliedDamage);
            serializer.SerializeValue(ref HitKind);
            serializer.SerializeValue(ref Flags);
        }

        public bool Equals(CombatHitEventNet other) =>
            EventId == other.EventId &&
            ProjectileId == other.ProjectileId &&
            AttackerEntityId == other.AttackerEntityId &&
            TargetEntityId == other.TargetEntityId &&
            HitPointX.Equals(other.HitPointX) &&
            HitPointY.Equals(other.HitPointY) &&
            HitPointZ.Equals(other.HitPointZ) &&
            AppliedDamage == other.AppliedDamage &&
            HitKind == other.HitKind &&
            Flags == other.Flags;

        public override bool Equals(object obj) => obj is CombatHitEventNet other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(EventId, ProjectileId, TargetEntityId, AppliedDamage, HitKind, Flags);
    }

    /// <summary>
    /// Server-to-all unified health + reload snapshot DTO (IF-011). Exact serialized size: 20 bytes.
    /// Sent Unreliable at 10 Hz for vehicles and Reliable on damage, neutralization, shot commit, join, reconnect, reset.
    /// </summary>
    public struct VehicleHealthSnapshotNet : INetworkSerializable, IEquatable<VehicleHealthSnapshotNet>
    {
        public const int SerializedByteSize = 20;
        public const byte ReloadStateMask = 0x03;
        public const byte FlagIsBaselineSync = 1 << 2;
        public const byte AllowedMetaMask = ReloadStateMask | FlagIsBaselineSync;

        public uint ServerTick;
        public uint EntityId;
        public ushort CurrentHp;
        public ushort MaxHp;
        public ushort ReloadRemainingMs;
        public ushort ReloadDurationMs;
        public byte TeamId;
        public byte Role;
        public byte HealthStatus;
        public byte ReloadStateAndFlags;

        public ReloadState ReloadState => (ReloadState)(ReloadStateAndFlags & ReloadStateMask);
        public bool IsBaselineSync => (ReloadStateAndFlags & FlagIsBaselineSync) != 0;
        public bool HasReservedFlags => (ReloadStateAndFlags & ~AllowedMetaMask) != 0;

        public static byte PackMeta(ReloadState reloadState, bool isBaseline)
        {
            byte v = (byte)((int)reloadState & ReloadStateMask);
            if (isBaseline) v |= FlagIsBaselineSync;
            return v;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref ServerTick);
            serializer.SerializeValue(ref EntityId);
            serializer.SerializeValue(ref CurrentHp);
            serializer.SerializeValue(ref MaxHp);
            serializer.SerializeValue(ref ReloadRemainingMs);
            serializer.SerializeValue(ref ReloadDurationMs);
            serializer.SerializeValue(ref TeamId);
            serializer.SerializeValue(ref Role);
            serializer.SerializeValue(ref HealthStatus);
            serializer.SerializeValue(ref ReloadStateAndFlags);
        }

        public bool Equals(VehicleHealthSnapshotNet other) =>
            ServerTick == other.ServerTick &&
            EntityId == other.EntityId &&
            CurrentHp == other.CurrentHp &&
            MaxHp == other.MaxHp &&
            ReloadRemainingMs == other.ReloadRemainingMs &&
            ReloadDurationMs == other.ReloadDurationMs &&
            TeamId == other.TeamId &&
            Role == other.Role &&
            HealthStatus == other.HealthStatus &&
            ReloadStateAndFlags == other.ReloadStateAndFlags;

        public override bool Equals(object obj) => obj is VehicleHealthSnapshotNet other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(ServerTick, EntityId, CurrentHp, MaxHp, ReloadRemainingMs, ReloadStateAndFlags);
    }

    public enum CombatIntentValidationResult : byte
    {
        Accepted = 0,
        AcceptedRedundantEcho = 1,
        BadProtocol = 2,
        ReservedFlags = 3,
        RateLimited = 4,
        StaleOrDuplicateSequence = 5
    }

    /// <summary>
    /// Server-side zero-alloc validator for CombatFireIntentNet (IF-011).
    /// Handles protocol version, reserved flags, rate/burst limiting, RFC-1982 sequence wraparound,
    /// redundant FirePressId deduplication, and held-input timeout.
    /// </summary>
    public sealed class CombatFireIntentValidator
    {
        private readonly double[] _recentTimestamps = new double[128];
        private int _tsWrite;
        private int _tsCount;
        private bool _hasSequence;
        private uint _lastSequence;
        private ushort _lastProcessedPressId;
        private double _lastValidTimeSec = -1.0;

        public int BadProtocolCount { get; private set; }
        public int ReservedFlagsCount { get; private set; }
        public int RateLimitedCount { get; private set; }
        public int StaleOrDuplicateCount { get; private set; }
        public int RedundantPressEchoCount { get; private set; }
        public int HardViolationCount { get; private set; }

        public void Reset()
        {
            Array.Clear(_recentTimestamps, 0, _recentTimestamps.Length);
            _tsWrite = 0;
            _tsCount = 0;
            _hasSequence = false;
            _lastSequence = 0;
            _lastProcessedPressId = 0;
            _lastValidTimeSec = -1.0;
            BadProtocolCount = 0;
            ReservedFlagsCount = 0;
            RateLimitedCount = 0;
            StaleOrDuplicateCount = 0;
            RedundantPressEchoCount = 0;
            HardViolationCount = 0;
        }

        public CombatIntentValidationResult Validate(
            in CombatFireIntentNet intent,
            double nowSec,
            out bool isFreshPressAccepted)
        {
            isFreshPressAccepted = false;

            if (intent.ProtocolVersion != CombatNetworkProtocol.Version)
            {
                BadProtocolCount++;
                HardViolationCount++;
                return CombatIntentValidationResult.BadProtocol;
            }
            if (intent.HasReservedFlags)
            {
                ReservedFlagsCount++;
                HardViolationCount++;
                return CombatIntentValidationResult.ReservedFlags;
            }
            if (IsRateLimited(nowSec))
            {
                RateLimitedCount++;
                HardViolationCount++;
                return CombatIntentValidationResult.RateLimited;
            }

            if (_hasSequence && !CombatNetworkProtocol.IsNewerU32(intent.Sequence, _lastSequence))
            {
                StaleOrDuplicateCount++;
                return CombatIntentValidationResult.StaleOrDuplicateSequence;
            }

            RecordTimestamp(nowSec);
            _hasSequence = true;
            _lastSequence = intent.Sequence;
            _lastValidTimeSec = nowSec;

            if (intent.HasFreshPress && intent.FirePressId != 0)
            {
                if (_lastProcessedPressId == 0 || CombatNetworkProtocol.IsNewerU16(intent.FirePressId, _lastProcessedPressId))
                {
                    _lastProcessedPressId = intent.FirePressId;
                    isFreshPressAccepted = true;
                }
                else
                {
                    RedundantPressEchoCount++;
                    return CombatIntentValidationResult.AcceptedRedundantEcho;
                }
            }

            return CombatIntentValidationResult.Accepted;
        }

        public bool IsHeldTimedOut(double nowSec) =>
            _lastValidTimeSec >= 0.0 && (nowSec - _lastValidTimeSec) > CombatNetworkProtocol.HeldInputTimeoutSeconds;

        private bool IsRateLimited(double nowSec)
        {
            int within1Sec = 0;
            int within100Ms = 0;
            for (int i = 0; i < _tsCount; i++)
            {
                double dt = nowSec - _recentTimestamps[i];
                if (dt >= 0.0 && dt <= 1.0) within1Sec++;
                if (dt >= 0.0 && dt <= 0.1) within100Ms++;
            }
            return within1Sec >= CombatNetworkProtocol.MaxIntentsPerSecond ||
                   within100Ms >= CombatNetworkProtocol.MaxBurstIntentsPer100Ms;
        }

        private void RecordTimestamp(double nowSec)
        {
            _recentTimestamps[_tsWrite] = nowSec;
            _tsWrite = (_tsWrite + 1) % _recentTimestamps.Length;
            if (_tsCount < _recentTimestamps.Length) _tsCount++;
        }
    }

    /// <summary>
    /// Client-side bounded redundant single-click echo tracker (6 ticks / ~100 ms at 60 Hz).
    /// Terminates pending press ONLY on owning-player authoritative shot ack, focus loss, release,
    /// disconnect, or arena reset — never on unrelated health snapshots or other players' events.
    /// </summary>
    public sealed class CombatInputRedundancyTracker
    {
        private ushort _pendingPressId;
        private int _remainingEchoTicks;
        private uint _localSequence;

        public ushort PendingPressId => _pendingPressId;
        public int RemainingEchoTicks => _remainingEchoTicks;
        public bool HasPendingPress => _remainingEchoTicks > 0 && _pendingPressId != 0;

        public void Reset()
        {
            _pendingPressId = 0;
            _remainingEchoTicks = 0;
            _localSequence = 0;
        }

        public void OnFreshLocalPress()
        {
            CombatNetworkProtocol.NextNonZeroU16(ref _pendingPressId);
            _remainingEchoTicks = CombatNetworkProtocol.MaxRedundantPressTicks;
        }

        public void OnFocusLostOrReleased()
        {
            _remainingEchoTicks = 0;
        }

        public void OnOwnShotAcknowledged()
        {
            _remainingEchoTicks = 0;
        }

        public CombatFireIntentNet BuildNextIntent(bool fireHeld, ushort clientTickHint)
        {
            byte flags = 0;
            ushort pressId = 0;
            if (_remainingEchoTicks > 0 && _pendingPressId != 0)
            {
                flags |= CombatFireIntentNet.FlagHasFreshPress;
                pressId = _pendingPressId;
                _remainingEchoTicks--;
            }
            if (fireHeld) flags |= CombatFireIntentNet.FlagFireHeld;

            return new CombatFireIntentNet
            {
                Sequence = CombatNetworkProtocol.NextNonZeroU32(ref _localSequence),
                FirePressId = pressId,
                ClientTickHint = clientTickHint,
                ProtocolVersion = CombatNetworkProtocol.Version,
                Flags = flags
            };
        }
    }

    /// <summary>
    /// Fixed-capacity bounded deduplication ring (64 entries) for client/server short-window replay rejection.
    /// Does NOT claim unlimited lifetime replay protection.
    /// </summary>
    public sealed class BoundedCombatDedupeRing
    {
        private struct Entry
        {
            public uint AttackerId;
            public uint EventId;
            public bool Occupied;
        }

        private readonly Entry[] _entries;
        private int _writeIndex;

        public BoundedCombatDedupeRing(int capacity = 64)
        {
            _entries = new Entry[Mathf.Clamp(capacity, 8, 512)];
        }

        public void Clear()
        {
            Array.Clear(_entries, 0, _entries.Length);
            _writeIndex = 0;
        }

        /// <summary>Returns true if (attackerId, eventId) is new and records it; false if duplicate.</summary>
        public bool TryAccept(uint attackerId, uint eventId)
        {
            if (eventId == 0) return false;
            for (int i = 0; i < _entries.Length; i++)
            {
                if (_entries[i].Occupied &&
                    _entries[i].AttackerId == attackerId &&
                    _entries[i].EventId == eventId)
                {
                    return false;
                }
            }
            _entries[_writeIndex] = new Entry { AttackerId = attackerId, EventId = eventId, Occupied = true };
            _writeIndex = (_writeIndex + 1) % _entries.Length;
            return true;
        }
    }
}
