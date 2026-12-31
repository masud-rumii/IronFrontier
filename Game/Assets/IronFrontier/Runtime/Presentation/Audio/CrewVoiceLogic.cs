using System;
using System.Collections.Generic;

namespace IronFrontier.Presentation
{
    public enum CrewVoiceOutcome
    {
        ReloadReady = 0,
        Respawned = 1,
        Miss = 2,
        NoDamage = 3,
        HitDamage = 4,
        PlayerDamaged = 5,
        TargetDestroyed = 6,
        PlayerDestroyed = 7
    }

    public readonly struct CrewVoiceEvent
    {
        public readonly CrewVoiceOutcome Outcome;
        public readonly ulong EntityId;
        public readonly uint Generation;
        public readonly uint EventId;
        public readonly bool ConfirmedAuthoritative;
        public readonly double TimeSeconds;

        public CrewVoiceEvent(
            CrewVoiceOutcome outcome,
            ulong entityId,
            uint generation,
            uint eventId,
            bool confirmedAuthoritative,
            double timeSeconds)
        {
            Outcome = outcome;
            EntityId = entityId;
            Generation = generation;
            EventId = eventId;
            ConfirmedAuthoritative = confirmedAuthoritative;
            TimeSeconds = timeSeconds;
        }
    }

    public enum CrewVoiceDecision
    {
        Play = 0,
        RejectedUnconfirmed = 1,
        RejectedDuplicate = 2,
        RejectedCooldown = 3,
        RejectedLowerPriority = 4,
        RejectedStale = 5
    }

    /// <summary>
    /// Pure C# authoritative crew-voice priority, cooldown, deduplication, stale-generation,
    /// non-repeating variant selection, and interruption engine (VOICE-001, VOICE-003).
    /// Zero UnityEngine dependencies so every edge case is strictly EditMode unit-testable.
    /// </summary>
    public sealed class CrewVoiceLogic
    {
        private const int DedupeCapacity = 128;

        private struct DedupeKey : IEquatable<DedupeKey>
        {
            public CrewVoiceOutcome Outcome;
            public ulong EntityId;
            public uint Generation;
            public uint EventId;
            public bool Valid;

            public bool Equals(DedupeKey other) =>
                Valid && other.Valid &&
                Outcome == other.Outcome &&
                EntityId == other.EntityId &&
                Generation == other.Generation &&
                EventId == other.EventId;
        }

        private readonly DedupeKey[] _dedupe = new DedupeKey[DedupeCapacity];
        private int _dedupeCursor;
        private readonly Dictionary<CrewVoiceOutcome, double> _lastPlayedTime = new Dictionary<CrewVoiceOutcome, double>();
        private readonly Dictionary<CrewVoiceOutcome, int> _lastVariantIndex = new Dictionary<CrewVoiceOutcome, int>();
        private readonly Dictionary<ulong, uint> _maxSeenGenerationByEntity = new Dictionary<ulong, uint>();
        private bool _isPlaying;
        private int _activePriority;
        private double _activeEndTime;
        private double _lastResetTime = -1.0;

        public bool IsPlayingAt(double nowSec) => _isPlaying && nowSec < _activeEndTime;
        public CrewVoiceOutcome ActiveOutcome { get; private set; }
        public int AcceptedCount { get; private set; }
        public int InterruptedCount { get; private set; }
        public int RejectedUnconfirmedCount { get; private set; }
        public int RejectedDuplicateCount { get; private set; }
        public int RejectedCooldownCount { get; private set; }
        public int RejectedPriorityCount { get; private set; }
        public int RejectedStaleCount { get; private set; }

        public static int GetPriority(CrewVoiceOutcome outcome)
        {
            switch (outcome)
            {
                case CrewVoiceOutcome.PlayerDestroyed: return 100;
                case CrewVoiceOutcome.TargetDestroyed: return 90;
                case CrewVoiceOutcome.PlayerDamaged: return 80;
                case CrewVoiceOutcome.HitDamage: return 70;
                case CrewVoiceOutcome.NoDamage: return 60;
                case CrewVoiceOutcome.Miss: return 50;
                case CrewVoiceOutcome.Respawned: return 40;
                case CrewVoiceOutcome.ReloadReady: return 20;
                default: return 0;
            }
        }

        public static double GetCooldownSeconds(CrewVoiceOutcome outcome)
        {
            switch (outcome)
            {
                case CrewVoiceOutcome.PlayerDestroyed: return 3.0;
                case CrewVoiceOutcome.TargetDestroyed: return 1.5;
                case CrewVoiceOutcome.PlayerDamaged: return 2.0;
                case CrewVoiceOutcome.HitDamage: return 1.2;
                case CrewVoiceOutcome.NoDamage: return 1.5;
                case CrewVoiceOutcome.Miss: return 2.0;
                case CrewVoiceOutcome.Respawned: return 4.0;
                case CrewVoiceOutcome.ReloadReady: return 8.0;
                default: return 2.0;
            }
        }

        /// <summary>
        /// Peeks the next variant index without mutating state so rejected events (cooldown/duplicate/
        /// priority/unconfirmed) never cause the next accepted announcement to repeat a clip.
        /// Call CommitVariant() only after TrySubmit() returns CrewVoiceDecision.Play.
        /// </summary>
        public int PeekNextVariant(CrewVoiceOutcome outcome, int variantCount, int seedOffset = 0)
        {
            if (variantCount <= 1) return 0;
            if (!_lastVariantIndex.TryGetValue(outcome, out int prev))
            {
                return Math.Abs(seedOffset) % variantCount;
            }
            int next = (prev + 1 + (variantCount > 2 ? Math.Abs(seedOffset) % (variantCount - 1) : 0)) % variantCount;
            if (next == prev) next = (prev + 1) % variantCount;
            return next;
        }

        public void CommitVariant(CrewVoiceOutcome outcome, int chosenIndex)
        {
            _lastVariantIndex[outcome] = chosenIndex;
        }

        public int PickNextVariant(CrewVoiceOutcome outcome, int variantCount, int seedOffset = 0)
        {
            int next = PeekNextVariant(outcome, variantCount, seedOffset);
            CommitVariant(outcome, next);
            return next;
        }

        public CrewVoiceDecision TrySubmit(in CrewVoiceEvent ev, double estimatedClipDurationSec = 1.1)
        {
            // Strict rule: never announce unconfirmed outcomes or misses inferred from network silence.
            if (!ev.ConfirmedAuthoritative)
            {
                RejectedUnconfirmedCount++;
                return CrewVoiceDecision.RejectedUnconfirmed;
            }

            // Reject stale events predating the last reset or belonging to an older entity generation.
            if (_lastResetTime >= 0.0 && ev.TimeSeconds < _lastResetTime)
            {
                RejectedStaleCount++;
                return CrewVoiceDecision.RejectedStale;
            }
            if (ev.EntityId != 0 && _maxSeenGenerationByEntity.TryGetValue(ev.EntityId, out uint maxGen) && ev.Generation < maxGen)
            {
                RejectedStaleCount++;
                return CrewVoiceDecision.RejectedStale;
            }

            // Check dedupe FIRST so a late/replayed duplicate event with a newer timestamp
            // never prematurely clears the currently playing voice cue.
            var key = new DedupeKey
            {
                Outcome = ev.Outcome,
                EntityId = ev.EntityId,
                Generation = ev.Generation,
                EventId = ev.EventId,
                Valid = true
            };
            if (ev.EventId != 0 && ContainsDedupe(in key))
            {
                RejectedDuplicateCount++;
                return CrewVoiceDecision.RejectedDuplicate;
            }

            if (ev.TimeSeconds >= _activeEndTime)
            {
                _isPlaying = false;
                _activePriority = 0;
            }

            // Suppress redundant HitDamage when TargetDestroyed is already playing or played immediately before for the same shot.
            if (ev.Outcome == CrewVoiceOutcome.HitDamage && _isPlaying && ActiveOutcome == CrewVoiceOutcome.TargetDestroyed)
            {
                RejectedPriorityCount++;
                return CrewVoiceDecision.RejectedLowerPriority;
            }

            if (_lastPlayedTime.TryGetValue(ev.Outcome, out double lastT) &&
                ev.TimeSeconds - lastT < GetCooldownSeconds(ev.Outcome))
            {
                RejectedCooldownCount++;
                return CrewVoiceDecision.RejectedCooldown;
            }

            int prio = GetPriority(ev.Outcome);
            if (_isPlaying && prio <= _activePriority)
            {
                RejectedPriorityCount++;
                return CrewVoiceDecision.RejectedLowerPriority;
            }

            if (_isPlaying && prio > _activePriority)
            {
                InterruptedCount++;
            }

            if (ev.EventId != 0)
            {
                _dedupe[_dedupeCursor] = key;
                _dedupeCursor = (_dedupeCursor + 1) % DedupeCapacity;
            }
            if (ev.EntityId != 0)
            {
                if (!_maxSeenGenerationByEntity.TryGetValue(ev.EntityId, out uint g) || ev.Generation > g)
                    _maxSeenGenerationByEntity[ev.EntityId] = ev.Generation;
            }

            _lastPlayedTime[ev.Outcome] = ev.TimeSeconds;
            ActiveOutcome = ev.Outcome;
            _activePriority = prio;
            _isPlaying = true;
            _activeEndTime = ev.TimeSeconds + Math.Max(0.2, estimatedClipDurationSec);
            AcceptedCount++;
            return CrewVoiceDecision.Play;
        }

        public void Reset(double resetTimeSeconds = -1.0)
        {
            for (int i = 0; i < _dedupe.Length; i++) _dedupe[i] = default;
            _dedupeCursor = 0;
            _lastPlayedTime.Clear();
            _maxSeenGenerationByEntity.Clear();
            _isPlaying = false;
            _activePriority = 0;
            _activeEndTime = 0.0;
            _lastResetTime = resetTimeSeconds;
        }

        private bool ContainsDedupe(in DedupeKey key)
        {
            for (int i = 0; i < _dedupe.Length; i++)
            {
                if (_dedupe[i].Equals(key)) return true;
            }
            return false;
        }
    }
}
