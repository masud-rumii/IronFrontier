using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    public enum ReloadState
    {
        Ready = 0,
        Reloading = 1,
        Disabled = 2
    }

    public enum FireRejectReason
    {
        None = 0,
        NotReady = 1,
        Reloading = 2,
        Disabled = 3,
        InputInactive = 4,
        MovingBlocked = 5,
        BarrelObstructed = 6,
        PoolExhausted = 7,
        InvalidPose = 8
    }

    public enum CombatHitKind
    {
        None = 0,
        Terrain = 1,
        Environment = 2,
        TrainingTarget = 3,
        Vehicle = 4,
        Expired = 5
    }

    public readonly struct CombatCommand : IEquatable<CombatCommand>
    {
        public readonly uint Sequence;
        public readonly bool FirePressed;
        public readonly bool FireHeld;
        public readonly bool GameplayStateValid;
        public readonly bool VehicleIsMoving;

        public CombatCommand(
            uint sequence,
            bool firePressed,
            bool fireHeld,
            bool gameplayStateValid = true,
            bool vehicleIsMoving = false)
        {
            Sequence = sequence;
            FirePressed = firePressed;
            FireHeld = fireHeld;
            GameplayStateValid = gameplayStateValid;
            VehicleIsMoving = vehicleIsMoving;
        }

        public bool WantsFire(bool allowHeldAutoFire) =>
            FirePressed || (allowHeldAutoFire && FireHeld);

        public bool Equals(CombatCommand other) =>
            Sequence == other.Sequence &&
            FirePressed == other.FirePressed &&
            FireHeld == other.FireHeld &&
            GameplayStateValid == other.GameplayStateValid &&
            VehicleIsMoving == other.VehicleIsMoving;

        public override bool Equals(object obj) => obj is CombatCommand other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Sequence, FirePressed, FireHeld, GameplayStateValid, VehicleIsMoving);
    }

    public struct ProjectileState
    {
        public uint ProjectileId;
        public ulong OwnerId;
        public Vector3 Position;
        public Vector3 PreviousPosition;
        public Vector3 Velocity;
        public float AgeSeconds;
        public float MaxLifetimeSeconds;
        public float DistanceTraveledM;
        public float MaxRangeM;
        public bool Active;
    }

    public readonly struct CombatWorldHit
    {
        public readonly bool Hit;
        public readonly ulong TargetId;
        public readonly CombatHitKind HitKind;
        public readonly Vector3 Point;
        public readonly Vector3 Normal;
        public readonly float Distance;

        public CombatWorldHit(bool hit, ulong targetId, CombatHitKind hitKind, Vector3 point, Vector3 normal, float distance)
        {
            Hit = hit;
            TargetId = targetId;
            HitKind = hitKind;
            Point = point;
            Normal = normal;
            Distance = distance;
        }

        public static CombatWorldHit None => default;
    }

    public readonly struct CombatHitEvent
    {
        public readonly uint EventId;
        public readonly uint ProjectileId;
        public readonly ulong OwnerId;
        public readonly ulong TargetId;
        public readonly CombatHitKind HitKind;
        public readonly Vector3 WorldPoint;
        public readonly Vector3 WorldNormal;
        public readonly bool IsValid;

        public CombatHitEvent(
            uint eventId,
            uint projectileId,
            ulong ownerId,
            ulong targetId,
            CombatHitKind hitKind,
            Vector3 worldPoint,
            Vector3 worldNormal)
        {
            EventId = eventId;
            ProjectileId = projectileId;
            OwnerId = ownerId;
            TargetId = targetId;
            HitKind = hitKind;
            WorldPoint = worldPoint;
            WorldNormal = worldNormal;
            IsValid = true;
        }
    }

    public readonly struct CombatStateSnapshot
    {
        public readonly ReloadState ReloadState;
        public readonly float ReloadRemainingSeconds;
        public readonly float ReloadDurationSeconds;
        public readonly float ReloadProgress01;
        public readonly int ShotsFired;
        public readonly int HitsScored;
        public readonly int PoolExhaustedCount;
        public readonly int ActiveProjectileCount;
        public readonly int PoolCapacity;
        public readonly uint LastShotTick;
        public readonly FireRejectReason LastFireRejectReason;
        public readonly bool IsValid;

        public CombatStateSnapshot(
            ReloadState reloadState,
            float reloadRemainingSeconds,
            float reloadDurationSeconds,
            int shotsFired,
            int hitsScored,
            int poolExhaustedCount,
            int activeProjectileCount,
            int poolCapacity,
            uint lastShotTick,
            FireRejectReason lastFireRejectReason,
            bool isValid = true)
        {
            ReloadState = reloadState;
            ReloadRemainingSeconds = reloadRemainingSeconds;
            ReloadDurationSeconds = reloadDurationSeconds;
            ReloadProgress01 = reloadDurationSeconds > 0.0001f
                ? (reloadState == ReloadState.Ready ? 1f : Mathf.Clamp01(1f - reloadRemainingSeconds / reloadDurationSeconds))
                : 1f;
            ShotsFired = shotsFired;
            HitsScored = hitsScored;
            PoolExhaustedCount = poolExhaustedCount;
            ActiveProjectileCount = activeProjectileCount;
            PoolCapacity = poolCapacity;
            LastShotTick = lastShotTick;
            LastFireRejectReason = lastFireRejectReason;
            IsValid = isValid;
        }
    }
}
