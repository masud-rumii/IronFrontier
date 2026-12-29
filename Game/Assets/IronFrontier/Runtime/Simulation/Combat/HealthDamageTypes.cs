using System;

namespace IronFrontier.Simulation
{
    public enum EntityCombatRole : byte
    {
        Vehicle = 0,
        PracticeTarget = 1
    }

    public enum EntityHealthStatus : byte
    {
        Alive = 0,
        Neutralized = 1
    }

    public enum DamageRejectReason : byte
    {
        None = 0,
        AlreadyNeutralized = 1,
        InvalidAmount = 2,
        FriendlyFireDisabled = 3,
        SelfDamageDisabled = 4,
        DuplicateEvent = 5,
        InvalidEntity = 6
    }

    /// <summary>
    /// Configurable abstract game health/damage parameters for IF-011 / v0.20.
    /// Provisional balancing values — not real-world weapon or armor specifications.
    /// </summary>
    [Serializable]
    public sealed class DamageProfile
    {
        public const int DefaultVehicleMaxHealth = 1000;
        public const int DefaultPracticeTargetMaxHealth = 500;
        public const int DefaultStandardDamage = 250;

        public int vehicleMaxHealth = DefaultVehicleMaxHealth;
        public int practiceTargetMaxHealth = DefaultPracticeTargetMaxHealth;
        public int standardDamage = DefaultStandardDamage;
        public bool allowFriendlyFire;
        public bool allowSelfDamage;

        public static DamageProfile CreateDefaultProfile() => new DamageProfile();

        public bool Validate(out string error)
        {
            if (vehicleMaxHealth <= 0 || vehicleMaxHealth > 100000)
            {
                error = $"vehicleMaxHealth out of range: {vehicleMaxHealth}";
                return false;
            }
            if (practiceTargetMaxHealth <= 0 || practiceTargetMaxHealth > 100000)
            {
                error = $"practiceTargetMaxHealth out of range: {practiceTargetMaxHealth}";
                return false;
            }
            if (standardDamage <= 0 || standardDamage > 100000)
            {
                error = $"standardDamage out of range: {standardDamage}";
                return false;
            }
            error = string.Empty;
            return true;
        }
    }

    public readonly struct DamageRequest : IEquatable<DamageRequest>
    {
        public readonly uint EventId;
        public readonly uint ProjectileId;
        public readonly ulong AttackerId;
        public readonly byte AttackerTeamId;
        public readonly ulong TargetId;
        public readonly byte TargetTeamId;
        public readonly int Amount;
        public readonly CombatHitKind HitKind;

        public DamageRequest(
            uint eventId,
            uint projectileId,
            ulong attackerId,
            byte attackerTeamId,
            ulong targetId,
            byte targetTeamId,
            int amount,
            CombatHitKind hitKind)
        {
            EventId = eventId;
            ProjectileId = projectileId;
            AttackerId = attackerId;
            AttackerTeamId = attackerTeamId;
            TargetId = targetId;
            TargetTeamId = targetTeamId;
            Amount = amount;
            HitKind = hitKind;
        }

        public bool Equals(DamageRequest other) =>
            EventId == other.EventId &&
            ProjectileId == other.ProjectileId &&
            AttackerId == other.AttackerId &&
            AttackerTeamId == other.AttackerTeamId &&
            TargetId == other.TargetId &&
            TargetTeamId == other.TargetTeamId &&
            Amount == other.Amount &&
            HitKind == other.HitKind;

        public override bool Equals(object obj) => obj is DamageRequest other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(EventId, ProjectileId, AttackerId, TargetId, Amount, HitKind);
    }

    public readonly struct DamageResult
    {
        public readonly bool Applied;
        public readonly DamageRejectReason RejectReason;
        public readonly ulong TargetId;
        public readonly int AppliedDamage;
        public readonly int PreviousHp;
        public readonly int CurrentHp;
        public readonly int MaxHp;
        public readonly bool BecameNeutralized;
        public readonly EntityHealthStatus Status;

        public DamageResult(
            bool applied,
            DamageRejectReason rejectReason,
            ulong targetId,
            int appliedDamage,
            int previousHp,
            int currentHp,
            int maxHp,
            bool becameNeutralized,
            EntityHealthStatus status)
        {
            Applied = applied;
            RejectReason = rejectReason;
            TargetId = targetId;
            AppliedDamage = appliedDamage;
            PreviousHp = previousHp;
            CurrentHp = currentHp;
            MaxHp = maxHp;
            BecameNeutralized = becameNeutralized;
            Status = status;
        }
    }

    public readonly struct HealthStateSnapshot
    {
        public readonly ulong EntityId;
        public readonly byte TeamId;
        public readonly EntityCombatRole Role;
        public readonly int CurrentHp;
        public readonly int MaxHp;
        public readonly float Health01;
        public readonly EntityHealthStatus Status;
        public readonly int TotalDamageReceived;
        public readonly int HitCount;
        public readonly bool IsValid;

        public HealthStateSnapshot(
            ulong entityId,
            byte teamId,
            EntityCombatRole role,
            int currentHp,
            int maxHp,
            EntityHealthStatus status,
            int totalDamageReceived,
            int hitCount,
            bool isValid = true)
        {
            EntityId = entityId;
            TeamId = teamId;
            Role = role;
            CurrentHp = currentHp;
            MaxHp = maxHp;
            Health01 = maxHp > 0 ? Math.Max(0f, Math.Min(1f, (float)currentHp / maxHp)) : 0f;
            Status = status;
            TotalDamageReceived = totalDamageReceived;
            HitCount = hitCount;
            IsValid = isValid;
        }
    }
}
