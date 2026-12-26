using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Ground surface material category used by TrackedVehicleSimulator to look up
    /// traction and rolling resistance without runtime string comparisons or allocations.
    /// </summary>
    public enum SurfaceType
    {
        Default = 0,
        ConcreteRoad = 1,
        DryEarth = 2,
        GrassSoft = 3
    }

    /// <summary>
    /// Physical traction and resistance parameters for a terrain surface.
    /// All coefficients are dimensionless ratios.
    /// </summary>
    [Serializable]
    public struct SurfaceTractionParams
    {
        [Min(0.05f)] public float longitudinalGrip;
        [Min(0.05f)] public float lateralGrip;
        [Min(0.0f)] public float rollingResistance;

        public SurfaceTractionParams(float longitudinalGrip, float lateralGrip, float rollingResistance)
        {
            this.longitudinalGrip = longitudinalGrip;
            this.lateralGrip = lateralGrip;
            this.rollingResistance = rollingResistance;
        }

        public bool IsValid(out string error)
        {
            if (!IsFinite(longitudinalGrip) || longitudinalGrip < 0.05f || longitudinalGrip > 2.5f)
            {
                error = $"longitudinalGrip out of valid range [0.05, 2.5]: {longitudinalGrip}";
                return false;
            }

            if (!IsFinite(lateralGrip) || lateralGrip < 0.05f || lateralGrip > 2.5f)
            {
                error = $"lateralGrip out of valid range [0.05, 2.5]: {lateralGrip}";
                return false;
            }

            if (!IsFinite(rollingResistance) || rollingResistance < 0f || rollingResistance > 0.5f)
            {
                error = $"rollingResistance out of valid range [0.0, 0.5]: {rollingResistance}";
                return false;
            }

            error = string.Empty;
            return true;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }

    /// <summary>
    /// Configurable, zero-allocation surface traction lookup table for tracked vehicles.
    /// </summary>
    [Serializable]
    public sealed class SurfaceTractionTable
    {
        public SurfaceTractionParams defaultSurface = new SurfaceTractionParams(0.75f, 0.46f, 0.038f);
        public SurfaceTractionParams concreteRoad = new SurfaceTractionParams(0.78f, 0.48f, 0.032f);
        public SurfaceTractionParams dryEarth = new SurfaceTractionParams(0.72f, 0.45f, 0.045f);
        public SurfaceTractionParams grassSoft = new SurfaceTractionParams(0.58f, 0.38f, 0.062f);

        public SurfaceTractionParams GetParams(SurfaceType surface)
        {
            return surface switch
            {
                SurfaceType.ConcreteRoad => concreteRoad,
                SurfaceType.DryEarth => dryEarth,
                SurfaceType.GrassSoft => grassSoft,
                _ => defaultSurface
            };
        }

        public bool TryValidate(out string error)
        {
            if (!defaultSurface.IsValid(out error)) { error = "defaultSurface: " + error; return false; }
            if (!concreteRoad.IsValid(out error)) { error = "concreteRoad: " + error; return false; }
            if (!dryEarth.IsValid(out error)) { error = "dryEarth: " + error; return false; }
            if (!grassSoft.IsValid(out error)) { error = "grassSoft: " + error; return false; }
            error = string.Empty;
            return true;
        }

        public SurfaceTractionTable Clone()
        {
            return (SurfaceTractionTable)MemberwiseClone();
        }
    }
}
