using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Pure C# firing &amp; automatic reload state machine (IF-010 / v0.18).
    /// Zero Unity scene dependencies; zero per-tick allocations.
    /// Single-shell main gun policy: fires on fresh press OR held input (when allowHeldAutoFire is true),
    /// strictly enforcing cooldownSeconds and automatically reloading after each valid shot.
    /// Pool exhaustion rejects cleanly without consuming cooldown or incrementing ShotsFired.
    /// </summary>
    public sealed class WeaponFiringSimulator
    {
        private readonly WeaponProfile _profile;
        private ReloadState _reloadState = ReloadState.Ready;
        private float _reloadRemaining;
        private bool _externallyDisabled;
        private uint _lastShotTick;
        private FireRejectReason _lastRejectReason = FireRejectReason.None;

        public WeaponProfile Profile => _profile;
        public ReloadState CurrentReloadState => _externallyDisabled ? ReloadState.Disabled : _reloadState;
        public float ReloadRemainingSeconds => _reloadRemaining;
        public int ShotsFired { get; private set; }
        public int HitsScored { get; private set; }
        public int RejectedFireAttempts { get; private set; }
        public uint LastShotTick => _lastShotTick;
        public FireRejectReason LastRejectReason => _lastRejectReason;

        public WeaponFiringSimulator(WeaponProfile profile)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            if (!_profile.Validate(out string err))
            {
                throw new ArgumentException($"Invalid WeaponProfile: {err}", nameof(profile));
            }
        }

        public void SetDisabled(bool disabled)
        {
            _externallyDisabled = disabled;
        }

        public void RecordTargetHit()
        {
            HitsScored++;
        }

        public void StepCooldown(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return;
            if (_externallyDisabled) return;

            if (_reloadState == ReloadState.Reloading)
            {
                _reloadRemaining -= dt;
                if (_reloadRemaining <= 0.0001f)
                {
                    _reloadRemaining = 0f;
                    _reloadState = ReloadState.Ready;
                }
            }
        }

        public bool TryFire(
            in CombatCommand command,
            ulong ownerId,
            uint currentTick,
            Vector3 trunnionWorldPos,
            Vector3 muzzleWorldPos,
            Vector3 fireDirection,
            ICombatWorldProbe probe,
            ProjectileSimulator projectiles,
            out uint spawnedProjectileId,
            out FireRejectReason reason,
            out CombatWorldHit muzzleBlockedHit)
        {
            spawnedProjectileId = 0;
            muzzleBlockedHit = CombatWorldHit.None;

            if (!command.WantsFire(_profile.allowHeldAutoFire))
            {
                reason = FireRejectReason.None;
                return false;
            }

            if (_externallyDisabled)
            {
                return Reject(FireRejectReason.Disabled, out reason);
            }

            if (!command.GameplayStateValid)
            {
                return Reject(FireRejectReason.InputInactive, out reason);
            }

            if (!_profile.allowFireWhileMoving && command.VehicleIsMoving)
            {
                return Reject(FireRejectReason.MovingBlocked, out reason);
            }

            if (_reloadState != ReloadState.Ready)
            {
                return Reject(FireRejectReason.Reloading, out reason);
            }

            if (projectiles == null || !IsFinite(trunnionWorldPos) || !IsFinite(muzzleWorldPos) ||
                !IsFinite(fireDirection) || fireDirection.sqrMagnitude < 0.01f)
            {
                return Reject(FireRejectReason.InvalidPose, out reason);
            }

            Vector3 dir = fireDirection.normalized;
            if (_profile.checkTrunnionToMuzzleClearance && probe != null &&
                probe.CheckBarrelClearance(trunnionWorldPos, muzzleWorldPos, ownerId, out CombatWorldHit clearHit) &&
                clearHit.Hit)
            {
                muzzleBlockedHit = clearHit;
                return Reject(FireRejectReason.BarrelObstructed, out reason);
            }

            Vector3 velocity = dir * _profile.projectileSpeedMps;
            if (!projectiles.TrySpawn(ownerId, muzzleWorldPos, velocity, _profile.maxLifetimeSeconds, _profile.maxRangeM, out spawnedProjectileId))
            {
                return Reject(FireRejectReason.PoolExhausted, out reason);
            }

            // Commit shot & enter automatic reload ONLY after projectile successfully enters the pool.
            _reloadState = ReloadState.Reloading;
            _reloadRemaining = _profile.cooldownSeconds;
            _lastShotTick = currentTick;
            _lastRejectReason = FireRejectReason.None;
            ShotsFired++;
            reason = FireRejectReason.None;
            return true;
        }

        public CombatStateSnapshot CaptureSnapshot(ProjectileSimulator projectiles)
        {
            return new CombatStateSnapshot(
                CurrentReloadState,
                _reloadRemaining,
                _profile.cooldownSeconds,
                ShotsFired,
                HitsScored,
                projectiles != null ? projectiles.PoolExhaustedCount : 0,
                projectiles != null ? projectiles.ActiveCount : 0,
                projectiles != null ? projectiles.Capacity : _profile.poolCapacity,
                _lastShotTick,
                _lastRejectReason,
                isValid: true);
        }

        public void Reset()
        {
            _reloadState = ReloadState.Ready;
            _reloadRemaining = 0f;
            _externallyDisabled = false;
            _lastShotTick = 0;
            _lastRejectReason = FireRejectReason.None;
            ShotsFired = 0;
            HitsScored = 0;
            RejectedFireAttempts = 0;
        }

        private bool Reject(FireRejectReason r, out FireRejectReason reason)
        {
            _lastRejectReason = r;
            RejectedFireAttempts++;
            reason = r;
            return false;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
    }
}
