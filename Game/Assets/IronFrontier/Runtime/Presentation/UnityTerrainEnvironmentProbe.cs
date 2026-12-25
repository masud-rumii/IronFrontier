using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// PhysX and Unity Terrain implementation of IVehicleEnvironmentProbe with preallocated
    /// non-alloc query buffers, self-collider exclusion, and TerrainCollider overlap skipping
    /// so steep terrain slopes are evaluated via downward raycasts only.
    /// </summary>
    public sealed class UnityTerrainEnvironmentProbe : IVehicleEnvironmentProbe
    {
        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];
        private readonly Collider[] _overlapBuffer = new Collider[8];

        private LayerMask _groundMask;
        private LayerMask _obstacleMask;
        private Collider[] _selfColliders;
        private float _shortCastStartAbove = 2.5f;
        private float _shortCastDistance = 12f;
        private float _fallbackCastAbove = 30f;
        private float _fallbackCastDistance = 80f;

        public UnityTerrainEnvironmentProbe(
            LayerMask groundMask,
            LayerMask obstacleMask,
            Collider[] selfColliders = null,
            float shortCastStartAbove = 2.5f,
            float shortCastDistance = 12f,
            float fallbackCastAbove = 30f,
            float fallbackCastDistance = 80f)
        {
            Configure(groundMask, obstacleMask, selfColliders, shortCastStartAbove, shortCastDistance, fallbackCastAbove, fallbackCastDistance);
        }

        public void Configure(
            LayerMask groundMask,
            LayerMask obstacleMask,
            Collider[] selfColliders = null,
            float shortCastStartAbove = 2.5f,
            float shortCastDistance = 12f,
            float fallbackCastAbove = 30f,
            float fallbackCastDistance = 80f)
        {
            _groundMask = groundMask;
            _obstacleMask = obstacleMask;
            _selfColliders = selfColliders;
            _shortCastStartAbove = Mathf.Max(0.5f, shortCastStartAbove);
            _shortCastDistance = Mathf.Max(2f, shortCastDistance);
            _fallbackCastAbove = Mathf.Max(5f, fallbackCastAbove);
            _fallbackCastDistance = Mathf.Max(10f, fallbackCastDistance);
        }

        public bool TrySampleSinglePoint(
            Vector3 position,
            bool allowFallbackCast,
            float walkableNormalMinY,
            out float groundY,
            out Vector3 groundNormal)
        {
            groundY = 0f;
            groundNormal = Vector3.up;
            if (_groundMask == 0)
            {
                return false;
            }

            float castAbove = allowFallbackCast ? _fallbackCastAbove : _shortCastStartAbove;
            float castDistance = allowFallbackCast ? _fallbackCastDistance : _shortCastDistance;
            Vector3 origin = new Vector3(position.x, position.y + castAbove, position.z);

            int hitCount = Physics.RaycastNonAlloc(
                origin,
                Vector3.down,
                _hitBuffer,
                castDistance,
                _groundMask,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsSelfCollider(hit.collider) || hit.normal.y < walkableNormalMinY)
                {
                    continue;
                }

                if (hit.distance < bestDistance)
                {
                    bestDistance = hit.distance;
                    groundY = hit.point.y;
                    groundNormal = hit.normal;
                    found = true;
                }
            }

            return found;
        }

        public bool IsFootprintBlocked(
            Vector3 position,
            float yawDegrees,
            Vector3 halfExtents,
            float collisionHeight)
        {
            if (_obstacleMask == 0)
            {
                return false;
            }

            Vector3 boxCenter = position + Vector3.up * collisionHeight;
            Quaternion orientation = Quaternion.Euler(0f, yawDegrees, 0f);

            int overlapCount = Physics.OverlapBoxNonAlloc(
                boxCenter,
                halfExtents,
                _overlapBuffer,
                orientation,
                _obstacleMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < overlapCount; i++)
            {
                Collider col = _overlapBuffer[i];
                if (col == null || IsSelfCollider(col) || col is TerrainCollider)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        public bool SweepBox(
            Vector3 origin,
            Vector3 halfExtents,
            Vector3 direction,
            Quaternion orientation,
            float maxDistance,
            float walkableNormalMinY,
            out float hitDistance,
            out Vector3 hitNormal)
        {
            hitDistance = float.MaxValue;
            hitNormal = Vector3.zero;
            if (_obstacleMask == 0)
            {
                return false;
            }

            int hitCount = Physics.BoxCastNonAlloc(
                origin,
                halfExtents,
                direction,
                _hitBuffer,
                orientation,
                maxDistance,
                _obstacleMask,
                QueryTriggerInteraction.Ignore);

            bool blocked = false;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsSelfCollider(hit.collider) || hit.collider is TerrainCollider)
                {
                    continue;
                }

                if (hit.normal.y >= walkableNormalMinY)
                {
                    continue;
                }

                if (hit.distance < hitDistance)
                {
                    hitDistance = hit.distance;
                    hitNormal = hit.normal;
                    blocked = true;
                }
            }

            return blocked;
        }

        public bool ProbeSteepPoint(
            Vector3 probePos,
            float referenceY,
            float walkableNormalMinY,
            out Vector3 steepNormal)
        {
            steepNormal = Vector3.up;
            if (_groundMask == 0)
            {
                return false;
            }

            Vector3 origin = new Vector3(probePos.x, referenceY + _shortCastStartAbove + 1.5f, probePos.z);
            int hitCount = Physics.RaycastNonAlloc(
                origin,
                Vector3.down,
                _hitBuffer,
                _shortCastDistance,
                _groundMask,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float bestDist = float.MaxValue;
            RaycastHit closest = default;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = _hitBuffer[i];
                if (IsSelfCollider(hit.collider))
                {
                    continue;
                }

                if (hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    closest = hit;
                    found = true;
                }
            }

            if (found && closest.normal.y < walkableNormalMinY && closest.point.y >= referenceY - 0.1f)
            {
                steepNormal = closest.normal;
                return true;
            }

            return false;
        }

        private bool IsSelfCollider(Collider col)
        {
            if (col == null || _selfColliders == null)
            {
                return false;
            }

            for (int i = 0; i < _selfColliders.Length; i++)
            {
                if (_selfColliders[i] == col)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
