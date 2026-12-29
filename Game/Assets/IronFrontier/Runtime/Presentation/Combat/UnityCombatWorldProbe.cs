using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Non-allocating Unity Physics adapter implementing ICombatWorldProbe (IF-010 / v0.18).
    /// Sweeps trunnion-to-muzzle clearance and projectile flight segments against terrain,
    /// environment obstacles, vehicles, and practice targets while ignoring shooter self-colliders.
    /// </summary>
    public sealed class UnityCombatWorldProbe : ICombatWorldProbe
    {
        private const int TerrainLayer = 8;
        private const int EnvironmentLayer = 9;
        private const int VehicleLayer = 10;

        private readonly LayerMask _hitMask;
        private readonly Collider[] _ignoredColliders;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        public UnityCombatWorldProbe(LayerMask hitMask, Collider[] ignoredSelfColliders)
        {
            _hitMask = hitMask;
            _ignoredColliders = ignoredSelfColliders;
        }

        public bool CheckBarrelClearance(Vector3 trunnionPos, Vector3 muzzlePos, ulong ownerId, out CombatWorldHit hit)
        {
            if (!SweepInternal(trunnionPos, muzzlePos, out hit))
            {
                return false;
            }
            // Point-blank valid practice targets must remain engageable (resolved cleanly at contact).
            // Genuine walls, obstacles, vehicles, and terrain still block barrel clearance.
            if (hit.HitKind == CombatHitKind.TrainingTarget)
            {
                hit = CombatWorldHit.None;
                return false;
            }
            return true;
        }

        public bool SweepSegment(Vector3 start, Vector3 end, ulong ownerId, out CombatWorldHit hit)
        {
            return SweepInternal(start, end, out hit);
        }

        private bool SweepInternal(Vector3 start, Vector3 end, out CombatWorldHit hit)
        {
            hit = CombatWorldHit.None;
            Vector3 delta = end - start;
            float dist = delta.magnitude;
            if (dist <= 0.0001f) return false;

            Vector3 dir = delta / dist;
            int count = Physics.RaycastNonAlloc(start, dir, _hits, dist, _hitMask, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            int bestIdx = -1;

            for (int i = 0; i < count; i++)
            {
                Collider col = _hits[i].collider;
                if (col == null || IsIgnored(col)) continue;
                if (_hits[i].distance < bestDist)
                {
                    bestDist = _hits[i].distance;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0) return false;

            RaycastHit h = _hits[bestIdx];
            var target = h.collider.GetComponentInParent<TrainingTargetPractice>();
            if (target != null)
            {
                hit = new CombatWorldHit(true, target.TargetId, CombatHitKind.TrainingTarget, h.point, h.normal, h.distance);
                return true;
            }

            int layer = h.collider.gameObject.layer;
            CombatHitKind kind = layer == TerrainLayer
                ? CombatHitKind.Terrain
                : (layer == VehicleLayer ? CombatHitKind.Vehicle : (layer == EnvironmentLayer ? CombatHitKind.Environment : CombatHitKind.Environment));
            hit = new CombatWorldHit(true, 0, kind, h.point, h.normal, h.distance);
            return true;
        }

        private bool IsIgnored(Collider col)
        {
            if (_ignoredColliders == null) return false;
            for (int i = 0; i < _ignoredColliders.Length; i++)
            {
                if (_ignoredColliders[i] == col) return true;
            }
            return false;
        }
    }
}
