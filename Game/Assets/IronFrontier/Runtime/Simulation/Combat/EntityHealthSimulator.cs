using System;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Pure C#, Unity-independent health and bounded-damage state machine (IF-011 / v0.20).
    /// Zero per-step heap allocations using a fixed-capacity ring buffer for duplicate-event
    /// rejection. Shared between offline training and future server-authoritative combat.
    ///
    /// Rules:
    ///   - Health stays strictly bounded within [0, MaxHp].
    ///   - Reaching 0 HP transitions deterministically Alive -> Neutralized.
    ///   - Further damage against a Neutralized entity is rejected (AlreadyNeutralized).
    ///   - Self-damage and friendly fire are disabled unless explicitly enabled.
    ///   - TeamId 0 denotes a neutral practice target (never treated as same-team friendly fire).
    ///   - Non-zero EventId pairs (AttackerId, EventId) are deduplicated across the last 64 events.
    /// </summary>
    public sealed class EntityHealthSimulator
    {
        public const int DefaultDedupeCapacity = 64;

        private struct ProcessedEventKey
        {
            public ulong AttackerId;
            public uint EventId;
            public bool Occupied;
        }

        private readonly ProcessedEventKey[] _recentEvents;
        private int _recentWriteIndex;

        public ulong EntityId { get; private set; }
        public byte TeamId { get; private set; }
        public EntityCombatRole Role { get; private set; }
        public int MaxHp { get; private set; }
        public int CurrentHp { get; private set; }
        public EntityHealthStatus Status { get; private set; }
        public int TotalDamageReceived { get; private set; }
        public int HitCount { get; private set; }
        public int RejectedDamageCount { get; private set; }
        public float Health01 => MaxHp > 0 ? Math.Max(0f, Math.Min(1f, (float)CurrentHp / MaxHp)) : 0f;
        public bool IsNeutralized => Status == EntityHealthStatus.Neutralized;

        public EntityHealthSimulator(
            ulong entityId,
            byte teamId,
            EntityCombatRole role,
            int maxHp,
            int dedupeCapacity = DefaultDedupeCapacity)
        {
            if (maxHp <= 0) throw new ArgumentOutOfRangeException(nameof(maxHp), "maxHp must be positive.");
            int cap = Math.Max(8, Math.Min(512, dedupeCapacity));
            _recentEvents = new ProcessedEventKey[cap];
            Configure(entityId, teamId, role, maxHp);
        }

        public void Configure(ulong entityId, byte teamId, EntityCombatRole role, int maxHp)
        {
            if (maxHp <= 0) throw new ArgumentOutOfRangeException(nameof(maxHp), "maxHp must be positive.");
            EntityId = entityId;
            TeamId = teamId;
            Role = role;
            MaxHp = maxHp;
            Reset();
        }

        public void Reset()
        {
            CurrentHp = MaxHp;
            Status = EntityHealthStatus.Alive;
            TotalDamageReceived = 0;
            HitCount = 0;
            RejectedDamageCount = 0;
            _recentWriteIndex = 0;
            Array.Clear(_recentEvents, 0, _recentEvents.Length);
        }

        public bool ApplyDamage(
            in DamageRequest request,
            bool allowFriendlyFire,
            bool allowSelfDamage,
            out DamageResult result)
        {
            if (request.TargetId != EntityId)
            {
                return Reject(DamageRejectReason.InvalidEntity, out result);
            }
            if (request.Amount <= 0 || request.Amount > 100000)
            {
                return Reject(DamageRejectReason.InvalidAmount, out result);
            }
            if (request.EventId != 0 && IsDuplicateEvent(request.AttackerId, request.EventId))
            {
                return Reject(DamageRejectReason.DuplicateEvent, out result);
            }
            if (Status == EntityHealthStatus.Neutralized || CurrentHp <= 0)
            {
                return Reject(DamageRejectReason.AlreadyNeutralized, out result);
            }
            if (!allowSelfDamage && request.AttackerId != 0 && request.AttackerId == EntityId)
            {
                return Reject(DamageRejectReason.SelfDamageDisabled, out result);
            }
            if (!allowFriendlyFire && TeamId != 0 && request.AttackerTeamId != 0 && request.AttackerTeamId == TeamId)
            {
                return Reject(DamageRejectReason.FriendlyFireDisabled, out result);
            }

            if (request.EventId != 0)
            {
                RecordProcessedEvent(request.AttackerId, request.EventId);
            }

            int prevHp = CurrentHp;
            int applied = Math.Min(CurrentHp, request.Amount);
            CurrentHp = prevHp - applied;
            TotalDamageReceived += applied;
            HitCount++;

            bool becameNeutralized = false;
            if (CurrentHp <= 0)
            {
                CurrentHp = 0;
                Status = EntityHealthStatus.Neutralized;
                becameNeutralized = true;
            }

            result = new DamageResult(
                applied: true,
                rejectReason: DamageRejectReason.None,
                targetId: EntityId,
                appliedDamage: applied,
                previousHp: prevHp,
                currentHp: CurrentHp,
                maxHp: MaxHp,
                becameNeutralized: becameNeutralized,
                status: Status);
            return true;
        }

        public HealthStateSnapshot CaptureSnapshot()
        {
            return new HealthStateSnapshot(
                EntityId,
                TeamId,
                Role,
                CurrentHp,
                MaxHp,
                Status,
                TotalDamageReceived,
                HitCount,
                isValid: true);
        }

        private bool Reject(DamageRejectReason reason, out DamageResult result)
        {
            RejectedDamageCount++;
            result = new DamageResult(
                applied: false,
                rejectReason: reason,
                targetId: EntityId,
                appliedDamage: 0,
                previousHp: CurrentHp,
                currentHp: CurrentHp,
                maxHp: MaxHp,
                becameNeutralized: false,
                status: Status);
            return false;
        }

        private bool IsDuplicateEvent(ulong attackerId, uint eventId)
        {
            for (int i = 0; i < _recentEvents.Length; i++)
            {
                if (_recentEvents[i].Occupied &&
                    _recentEvents[i].AttackerId == attackerId &&
                    _recentEvents[i].EventId == eventId)
                {
                    return true;
                }
            }
            return false;
        }

        private void RecordProcessedEvent(ulong attackerId, uint eventId)
        {
            _recentEvents[_recentWriteIndex] = new ProcessedEventKey
            {
                AttackerId = attackerId,
                EventId = eventId,
                Occupied = true
            };
            _recentWriteIndex = (_recentWriteIndex + 1) % _recentEvents.Length;
        }
    }
}
