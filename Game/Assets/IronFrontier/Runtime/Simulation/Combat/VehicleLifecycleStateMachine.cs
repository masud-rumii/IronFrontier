using System;
using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Explicit authoritative vehicle lifecycle states (IF-013 / v0.24).
    /// Reusable across offline player, networked player, and future Phase 4 AI vehicles.
    /// Kept strictly independent of presentation effects.
    /// </summary>
    public enum VehicleLifecycleState : byte
    {
        Active = 0,
        Neutralized = 1,
        Destroyed = 2,
        Respawning = 3
    }

    /// <summary>
    /// Separates respawn/spectator policy from vehicle lifecycle so Training Mode (timed respawn),
    /// future Elimination (no respawn until next round), and Team modes share one state machine.
    /// </summary>
    [Serializable]
    public sealed class RespawnPolicy
    {
        public bool respawnEnabled = true;
        [Range(1f, 30f)] public float respawnDelaySeconds = 5.0f;
        public bool allowSpectateEnemies = true;
        [Range(0f, 3f)] public float neutralizedBeforeDestroySeconds = 0.0f;
        [Range(1f, 20f)] public float burningWreckDurationSeconds = 6.0f;
        [Range(0f, 15f)] public float extinguishedSmokeTailSeconds = 3.5f;

        public static RespawnPolicy CreateTrainingDefault() => new RespawnPolicy
        {
            respawnEnabled = true,
            respawnDelaySeconds = 5.0f,
            allowSpectateEnemies = true,
            neutralizedBeforeDestroySeconds = 0.0f,
            burningWreckDurationSeconds = 6.0f,
            extinguishedSmokeTailSeconds = 3.5f
        };

        public static RespawnPolicy CreateEliminationDefault() => new RespawnPolicy
        {
            respawnEnabled = false,
            respawnDelaySeconds = 0f,
            allowSpectateEnemies = false,
            neutralizedBeforeDestroySeconds = 0.0f,
            burningWreckDurationSeconds = 8.0f,
            extinguishedSmokeTailSeconds = 5.0f
        };
    }

    /// <summary>
    /// Idempotent, generation-guarded authoritative lifecycle state machine (IF-013 / v0.24).
    /// Duplicate, delayed, or stale events from an earlier lifecycle Generation are strictly rejected.
    /// </summary>
    public sealed class VehicleLifecycleStateMachine
    {
        private RespawnPolicy _policy;
        private uint _generation = 1u;
        private uint _destructionSeq;
        private uint _lastDestructionEventId;
        private float _stateTimer;
        private bool _destructionPlayedForGeneration;

        public VehicleLifecycleState State { get; private set; } = VehicleLifecycleState.Active;
        public RespawnPolicy Policy => _policy;
        public uint Generation => _generation;
        public uint LastDestructionEventId => _lastDestructionEventId;
        public float RespawnRemainingSeconds { get; private set; }
        public float StateElapsedSeconds => _stateTimer;
        public bool IsControlDisabled => State != VehicleLifecycleState.Active;
        public bool IsDestroyedOrRespawning => State == VehicleLifecycleState.Destroyed || State == VehicleLifecycleState.Respawning;
        public bool CanRespawnNow => State == VehicleLifecycleState.Respawning;
        public bool HasPlayedDestructionForGeneration => _destructionPlayedForGeneration;

        public VehicleLifecycleStateMachine(RespawnPolicy policy = null)
        {
            _policy = policy ?? RespawnPolicy.CreateTrainingDefault();
        }

        public void SetPolicy(RespawnPolicy policy)
        {
            _policy = policy ?? RespawnPolicy.CreateTrainingDefault();
        }

        /// <summary>
        /// Transitions Active -> Neutralized (or directly Destroyed when neutralizedBeforeDestroySeconds <= 0).
        /// Returns true only when state actually transitions.
        /// </summary>
        public bool OnZeroHealth(out bool enteredDestroyed, out uint destructionEventId)
        {
            enteredDestroyed = false;
            destructionEventId = 0u;
            if (State != VehicleLifecycleState.Active && State != VehicleLifecycleState.Neutralized)
            {
                return false;
            }

            if (State == VehicleLifecycleState.Active)
            {
                State = VehicleLifecycleState.Neutralized;
                _stateTimer = 0f;
            }

            if (_policy.neutralizedBeforeDestroySeconds <= 0.001f)
            {
                enteredDestroyed = TriggerDestroyed(out destructionEventId);
            }
            return true;
        }

        public bool TriggerDestroyed(out uint destructionEventId)
        {
            destructionEventId = 0u;
            if (State == VehicleLifecycleState.Destroyed || State == VehicleLifecycleState.Respawning)
            {
                return false;
            }
            State = VehicleLifecycleState.Destroyed;
            _stateTimer = 0f;
            if (!_destructionPlayedForGeneration)
            {
                _destructionPlayedForGeneration = true;
                _destructionSeq = _destructionSeq == uint.MaxValue ? 1u : _destructionSeq + 1u;
                _lastDestructionEventId = _destructionSeq;
            }
            destructionEventId = _lastDestructionEventId;
            RespawnRemainingSeconds = _policy.respawnEnabled ? Mathf.Max(0.5f, _policy.respawnDelaySeconds) : 0f;
            return true;
        }

        /// <summary>
        /// Validates an incoming destruction event from the network: rejects stale generation or duplicates.
        /// </summary>
        public bool TryAcceptNetworkDestruction(uint incomingGeneration, uint eventId)
        {
            if (incomingGeneration != _generation) return false;
            if (_destructionPlayedForGeneration && eventId == _lastDestructionEventId) return false;
            if (eventId == 0u) return false;
            State = VehicleLifecycleState.Destroyed;
            _stateTimer = 0f;
            _destructionPlayedForGeneration = true;
            _lastDestructionEventId = eventId;
            RespawnRemainingSeconds = _policy.respawnEnabled ? Mathf.Max(0.5f, _policy.respawnDelaySeconds) : 0f;
            return true;
        }

        public void Step(float dt, out bool enteredDestroyed, out uint destructionEventId, out bool readyToRespawn)
        {
            enteredDestroyed = false;
            destructionEventId = 0u;
            readyToRespawn = false;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return;

            _stateTimer += dt;
            if (State == VehicleLifecycleState.Neutralized && _policy.neutralizedBeforeDestroySeconds > 0.001f)
            {
                if (_stateTimer >= _policy.neutralizedBeforeDestroySeconds)
                {
                    enteredDestroyed = TriggerDestroyed(out destructionEventId);
                }
            }
            else if (State == VehicleLifecycleState.Destroyed && _policy.respawnEnabled)
            {
                RespawnRemainingSeconds = Mathf.Max(0f, RespawnRemainingSeconds - dt);
                if (RespawnRemainingSeconds <= 0.001f)
                {
                    State = VehicleLifecycleState.Respawning;
                    _stateTimer = 0f;
                    readyToRespawn = true;
                }
            }
            else if (State == VehicleLifecycleState.Respawning)
            {
                readyToRespawn = true;
            }
        }

        public void CompleteRespawn()
        {
            _generation = _generation == uint.MaxValue ? 1u : _generation + 1u;
            State = VehicleLifecycleState.Active;
            _stateTimer = 0f;
            RespawnRemainingSeconds = 0f;
            _destructionPlayedForGeneration = false;
        }

        public void ForceResetActive()
        {
            _generation = _generation == uint.MaxValue ? 1u : _generation + 1u;
            State = VehicleLifecycleState.Active;
            _stateTimer = 0f;
            RespawnRemainingSeconds = 0f;
            _destructionPlayedForGeneration = false;
            _lastDestructionEventId = 0u;
        }

        /// <summary>
        /// Late-join / reconnect snapshot sync without replaying expired destruction visuals.
        /// </summary>
        public void ApplySynchronizedState(VehicleLifecycleState state, uint generation, float respawnRemainingSec, bool markDestructionAlreadyPlayed)
        {
            if (generation < _generation) return;
            _generation = generation;
            State = state;
            RespawnRemainingSeconds = Mathf.Max(0f, respawnRemainingSec);
            if (state == VehicleLifecycleState.Active)
            {
                _destructionPlayedForGeneration = false;
            }
            else if (markDestructionAlreadyPlayed && (state == VehicleLifecycleState.Destroyed || state == VehicleLifecycleState.Respawning))
            {
                _destructionPlayedForGeneration = true;
            }
        }
    }

    public readonly struct SpectatorCandidate
    {
        public readonly ulong EntityId;
        public readonly byte TeamId;
        public readonly bool IsAliveAndActive;
        public readonly bool IsConnected;

        public SpectatorCandidate(ulong entityId, byte teamId, bool isAliveAndActive, bool isConnected)
        {
            EntityId = entityId;
            TeamId = teamId;
            IsAliveAndActive = isAliveAndActive;
            IsConnected = isConnected;
        }
    }

    /// <summary>
    /// Pure C# spectator target selector reusable across FFA training and future team-restricted modes.
    /// </summary>
    public static class SpectatorEligibility
    {
        public static bool IsEligible(in SpectatorCandidate c, ulong localEntityId, byte localTeamId, bool allowEnemies)
        {
            if (c.EntityId == 0 || c.EntityId == localEntityId) return false;
            if (!c.IsConnected || !c.IsAliveAndActive) return false;
            if (!allowEnemies && c.TeamId != localTeamId) return false;
            return true;
        }

        public static bool TrySelectTarget(
            IReadOnlyList<SpectatorCandidate> candidates,
            ulong localEntityId,
            byte localTeamId,
            bool allowEnemies,
            ulong currentTargetId,
            int stepOffset,
            out ulong selectedEntityId)
        {
            selectedEntityId = 0;
            if (candidates == null || candidates.Count == 0) return false;

            int currentEligibleIdx = -1;
            int eligibleCount = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                SpectatorCandidate c = candidates[i];
                if (!IsEligible(in c, localEntityId, localTeamId, allowEnemies)) continue;
                if (c.EntityId == currentTargetId) currentEligibleIdx = eligibleCount;
                eligibleCount++;
            }

            if (eligibleCount == 0) return false;
            int targetEligibleIdx = currentEligibleIdx < 0
                ? 0
                : ((currentEligibleIdx + stepOffset) % eligibleCount + eligibleCount) % eligibleCount;

            int seen = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                SpectatorCandidate c = candidates[i];
                if (!IsEligible(in c, localEntityId, localTeamId, allowEnemies)) continue;
                if (seen == targetEligibleIdx)
                {
                    selectedEntityId = c.EntityId;
                    return true;
                }
                seen++;
            }
            return false;
        }
    }
}
