using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Immutable zero-allocation value struct representing articulated turret and barrel state (IF-007).
    /// Positive BarrelPitchLocalDeg raises barrel UP toward +Y.
    /// </summary>
    [Serializable]
    public readonly struct TurretAimState : IEquatable<TurretAimState>
    {
        public readonly float TurretYawLocalDeg;
        public readonly float BarrelPitchLocalDeg;
        public readonly float DesiredAimYawWorldDeg;
        public readonly float DesiredAimPitchWorldDeg;
        public readonly float AngularErrorDeg;
        public readonly bool IsAligned;
        public readonly bool AtElevationLimit;
        public readonly bool AtSelfClearanceLimit;
        public readonly bool IsValid;

        public TurretAimState(
            float turretYawLocalDeg,
            float barrelPitchLocalDeg,
            float desiredAimYawWorldDeg,
            float desiredAimPitchWorldDeg,
            float angularErrorDeg,
            bool isAligned,
            bool atElevationLimit,
            bool atSelfClearanceLimit,
            bool isValid = true)
        {
            TurretYawLocalDeg = turretYawLocalDeg;
            BarrelPitchLocalDeg = barrelPitchLocalDeg;
            DesiredAimYawWorldDeg = desiredAimYawWorldDeg;
            DesiredAimPitchWorldDeg = desiredAimPitchWorldDeg;
            AngularErrorDeg = angularErrorDeg;
            IsAligned = isAligned;
            AtElevationLimit = atElevationLimit;
            AtSelfClearanceLimit = atSelfClearanceLimit;
            IsValid = isValid;
        }

        public bool Equals(TurretAimState other)
        {
            return TurretYawLocalDeg.Equals(other.TurretYawLocalDeg) &&
                   BarrelPitchLocalDeg.Equals(other.BarrelPitchLocalDeg) &&
                   DesiredAimYawWorldDeg.Equals(other.DesiredAimYawWorldDeg) &&
                   DesiredAimPitchWorldDeg.Equals(other.DesiredAimPitchWorldDeg) &&
                   AngularErrorDeg.Equals(other.AngularErrorDeg) &&
                   IsAligned == other.IsAligned &&
                   AtElevationLimit == other.AtElevationLimit &&
                   AtSelfClearanceLimit == other.AtSelfClearanceLimit &&
                   IsValid == other.IsValid;
        }

        public override bool Equals(object obj) => obj is TurretAimState other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(TurretYawLocalDeg, BarrelPitchLocalDeg, DesiredAimYawWorldDeg, DesiredAimPitchWorldDeg, IsAligned, IsValid);
    }
}
