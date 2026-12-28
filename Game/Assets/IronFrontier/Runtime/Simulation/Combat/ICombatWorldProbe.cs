using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Minimal probe interface decoupling pure C# projectile simulation from Unity Physics.
    /// Zero allocations required by implementations.
    /// </summary>
    public interface ICombatWorldProbe
    {
        bool CheckBarrelClearance(Vector3 trunnionPos, Vector3 muzzlePos, ulong ownerId, out CombatWorldHit hit);
        bool SweepSegment(Vector3 start, Vector3 end, ulong ownerId, out CombatWorldHit hit);
    }
}
