using System;
using System.Collections.Generic;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Fixed-capacity, zero-allocation virtual projectile pool and swept-segment stepper (IF-010 / v0.18).
    /// Explicit pool exhaustion policy: rejects new spawns cleanly without overwriting in-flight
    /// projectiles, incrementing PoolExhaustedCount so capacity pressure is always observable.
    /// </summary>
    public sealed class ProjectileSimulator
    {
        private const float BaseGravityMps2 = 9.81f;

        private readonly ProjectileState[] _slots;
        private readonly float _gravityScale;
        private uint _nextProjectileId = 1;
        private uint _nextEventId = 1;
        private int _activeCount;

        public int Capacity => _slots.Length;
        public int ActiveCount => _activeCount;
        public int PoolExhaustedCount { get; private set; }
        public int TotalSpawnedCount { get; private set; }
        public int TotalExpiredCount { get; private set; }
        public int TotalHitCount { get; private set; }
        public int LastStepSweepCount { get; private set; }

        public ProjectileSimulator(int capacity = WeaponProfile.DefaultPoolCapacity, float gravityScale = 0.35f)
        {
            if (capacity < WeaponProfile.MinPoolCapacity || capacity > WeaponProfile.MaxPoolCapacity)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), $"Capacity must be in [{WeaponProfile.MinPoolCapacity}, {WeaponProfile.MaxPoolCapacity}].");
            }
            if (float.IsNaN(gravityScale) || float.IsInfinity(gravityScale) || gravityScale < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(gravityScale), "gravityScale must be finite and non-negative.");
            }
            _slots = new ProjectileState[capacity];
            _gravityScale = gravityScale;
        }

        public ref readonly ProjectileState GetSlot(int index) => ref _slots[index];

        /// <summary>
        /// Immediately retires a freshly spawned projectile and records a real surface contact hit
        /// (used for point-blank shots where a valid practice target lies inside trunnion->muzzle).
        /// </summary>
        public bool TryResolveImmediateHit(uint projectileId, in CombatWorldHit hit, out CombatHitEvent evt)
        {
            evt = default;
            if (!hit.Hit) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active || _slots[i].ProjectileId != projectileId) continue;
                ProjectileState p = _slots[i];
                p.Position = hit.Point;
                p.Active = false;
                _slots[i] = p;
                _activeCount--;
                TotalHitCount++;
                evt = new CombatHitEvent(NextEventId(), p.ProjectileId, p.OwnerId, hit.TargetId, hit.HitKind, hit.Point, hit.Normal);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Immediately retires an active cosmetic projectile by ID at the confirmed impact point
        /// (used by network clients so tracers never continue through tanks or targets after a hit).
        /// </summary>
        public bool TryTerminateAtPoint(uint projectileId, Vector3 impactPoint)
        {
            if (projectileId == 0) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active || _slots[i].ProjectileId != projectileId) continue;
                ProjectileState p = _slots[i];
                p.Position = impactPoint;
                p.Active = false;
                _slots[i] = p;
                _activeCount--;
                TotalHitCount++;
                return true;
            }
            return false;
        }

        public bool TrySpawn(
            ulong ownerId,
            Vector3 origin,
            Vector3 velocity,
            float maxLifetimeSeconds,
            float maxRangeM,
            out uint projectileId)
        {
            projectileId = 0;
            if (!IsFinite(origin) || !IsFinite(velocity) || velocity.sqrMagnitude < 0.01f ||
                !IsFinite(maxLifetimeSeconds) || maxLifetimeSeconds <= 0f ||
                !IsFinite(maxRangeM) || maxRangeM <= 0f)
            {
                return false;
            }

            int freeIdx = -1;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active)
                {
                    freeIdx = i;
                    break;
                }
            }

            if (freeIdx < 0)
            {
                PoolExhaustedCount++;
                return false;
            }

            projectileId = _nextProjectileId++;
            if (_nextProjectileId == 0) _nextProjectileId = 1;

            _slots[freeIdx] = new ProjectileState
            {
                ProjectileId = projectileId,
                OwnerId = ownerId,
                Position = origin,
                PreviousPosition = origin,
                Velocity = velocity,
                AgeSeconds = 0f,
                MaxLifetimeSeconds = maxLifetimeSeconds,
                DistanceTraveledM = 0f,
                MaxRangeM = maxRangeM,
                Active = true
            };
            _activeCount++;
            TotalSpawnedCount++;
            return true;
        }

        public void Step(float dt, ICombatWorldProbe probe, List<CombatHitEvent> eventsOut)
        {
            LastStepSweepCount = 0;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return;

            float gravY = -BaseGravityMps2 * _gravityScale;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active) continue;

                ProjectileState p = _slots[i];
                Vector3 prev = p.Position;
                p.Velocity.y += gravY * dt;
                Vector3 next = prev + p.Velocity * dt;
                Vector3 seg = next - prev;
                float segLen = seg.magnitude;

                p.PreviousPosition = prev;
                p.AgeSeconds += dt;
                p.DistanceTraveledM += segLen;

                if (probe != null && segLen > 0.0001f)
                {
                    LastStepSweepCount++;
                    if (probe.SweepSegment(prev, next, p.OwnerId, out CombatWorldHit hit) && hit.Hit)
                    {
                        p.Position = hit.Point;
                        p.Active = false;
                        _slots[i] = p;
                        _activeCount--;
                        TotalHitCount++;
                        eventsOut?.Add(new CombatHitEvent(
                            NextEventId(), p.ProjectileId, p.OwnerId, hit.TargetId, hit.HitKind, hit.Point, hit.Normal));
                        continue;
                    }
                }

                if (p.AgeSeconds >= p.MaxLifetimeSeconds || p.DistanceTraveledM >= p.MaxRangeM)
                {
                    p.Position = next;
                    p.Active = false;
                    _slots[i] = p;
                    _activeCount--;
                    TotalExpiredCount++;
                    eventsOut?.Add(new CombatHitEvent(
                        NextEventId(), p.ProjectileId, p.OwnerId, 0, CombatHitKind.Expired, next, Vector3.up));
                    continue;
                }

                p.Position = next;
                _slots[i] = p;
            }
        }

        public void Reset()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i] = default;
            }
            _activeCount = 0;
            _nextProjectileId = 1;
            _nextEventId = 1;
            PoolExhaustedCount = 0;
            TotalSpawnedCount = 0;
            TotalExpiredCount = 0;
            TotalHitCount = 0;
            LastStepSweepCount = 0;
        }

        private uint NextEventId()
        {
            uint id = _nextEventId++;
            if (_nextEventId == 0) _nextEventId = 1;
            return id;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
    }
}
