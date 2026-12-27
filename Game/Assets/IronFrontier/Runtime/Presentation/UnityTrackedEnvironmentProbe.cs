using System.Collections.Generic;
using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// PhysX + Unity Terrain implementation of ITrackedEnvironmentProbe (IF-006).
    /// Caches Terrain alphamap dominant SurfaceType and static TrackedSurfaceTag instance IDs
    /// outside the hot loop for zero steady-state allocations during driving.
    /// Preserves short-first vertical raycasts (OverheadArch safe) and TerrainCollider box-skip.
    /// </summary>
    public sealed class UnityTrackedEnvironmentProbe : ITrackedEnvironmentProbe, IStaticContactProbe
    {
        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];
        private readonly Collider[] _overlapBuffer = new Collider[16];
        private readonly Collider[] _candidateBuffer = new Collider[24];
        private readonly Dictionary<EntityId, SurfaceType> _colliderSurfaceCache = new Dictionary<EntityId, SurfaceType>(32);

        private LayerMask _groundMask;
        private LayerMask _obstacleMask;
        private Collider[] _selfColliders;

        // Cached terrain alphamap surface lookup (1 byte per splat texel; zero allocations per query).
        private Terrain _cachedTerrain;
        private TerrainCollider _cachedTerrainCollider;
        private Vector3 _terrainPos;
        private Vector3 _terrainSize;
        private int _alphaWidth;
        private int _alphaHeight;
        private byte[] _cachedSurfaceGrid;

        public UnityTrackedEnvironmentProbe(
            LayerMask groundMask,
            LayerMask obstacleMask,
            Collider[] selfColliders = null,
            Terrain terrain = null,
            SurfaceType[] terrainLayerSurfaces = null)
        {
            Configure(groundMask, obstacleMask, selfColliders);
            if (terrain != null)
            {
                CacheTerrain(terrain, terrainLayerSurfaces);
            }

            RebuildColliderSurfaceCache();
        }

        public void Configure(LayerMask groundMask, LayerMask obstacleMask, Collider[] selfColliders)
        {
            _groundMask = groundMask;
            _obstacleMask = obstacleMask;
            _selfColliders = selfColliders;
        }

        public void CacheTerrain(Terrain terrain, SurfaceType[] layerSurfaces = null)
        {
            _cachedTerrain = terrain;
            _cachedTerrainCollider = terrain != null ? terrain.GetComponent<TerrainCollider>() : null;
            _cachedSurfaceGrid = null;
            _alphaWidth = 0;
            _alphaHeight = 0;

            if (terrain == null || terrain.terrainData == null)
            {
                return;
            }

            TerrainData data = terrain.terrainData;
            _terrainPos = terrain.transform.position;
            _terrainSize = data.size;
            _alphaWidth = data.alphamapWidth;
            _alphaHeight = data.alphamapHeight;
            int layers = data.alphamapLayers;
            if (_alphaWidth <= 0 || _alphaHeight <= 0 || layers <= 0)
            {
                return;
            }

            float[,,] alpha = data.GetAlphamaps(0, 0, _alphaWidth, _alphaHeight);
            _cachedSurfaceGrid = new byte[_alphaWidth * _alphaHeight];

            for (int z = 0; z < _alphaHeight; z++)
            {
                for (int x = 0; x < _alphaWidth; x++)
                {
                    int bestLayer = 0;
                    float bestWeight = -1f;
                    for (int l = 0; l < layers; l++)
                    {
                        float w = alpha[z, x, l];
                        if (w > bestWeight)
                        {
                            bestWeight = w;
                            bestLayer = l;
                        }
                    }

                    SurfaceType s = SurfaceType.Default;
                    if (layerSurfaces != null && bestLayer < layerSurfaces.Length)
                    {
                        s = layerSurfaces[bestLayer];
                    }
                    else
                    {
                        s = bestLayer switch
                        {
                            0 => SurfaceType.GrassSoft,
                            1 => SurfaceType.DryEarth,
                            2 => SurfaceType.ConcreteRoad,
                            _ => SurfaceType.Default
                        };
                    }

                    _cachedSurfaceGrid[z * _alphaWidth + x] = (byte)s;
                }
            }
        }

        public void RebuildColliderSurfaceCache()
        {
            _colliderSurfaceCache.Clear();
            TrackedSurfaceTag[] tags = Object.FindObjectsByType<TrackedSurfaceTag>(FindObjectsInactive.Exclude);
            for (int i = 0; i < tags.Length; i++)
            {
                TrackedSurfaceTag tag = tags[i];
                if (tag == null) continue;
                Collider col = tag.GetComponent<Collider>();
                if (col != null)
                {
                    _colliderSurfaceCache[col.GetEntityId()] = tag.SurfaceType;
                }
            }
        }

        public bool TrySampleWheelGround(
            Vector3 mountWorldPos,
            Vector3 castDirection,
            float maxDistance,
            float walkableNormalMinY,
            bool allowFallbackCast,
            out float hitDistance,
            out Vector3 hitPoint,
            out Vector3 hitNormal,
            out SurfaceType surfaceType)
        {
            hitDistance = 0f;
            hitPoint = Vector3.zero;
            hitNormal = Vector3.up;
            surfaceType = SurfaceType.Default;

            if (_groundMask == 0)
            {
                return false;
            }

            Vector3 origin = allowFallbackCast ? mountWorldPos + Vector3.up * 10f : mountWorldPos;
            float dist = allowFallbackCast ? maxDistance + 40f : maxDistance;

            int count = Physics.RaycastNonAlloc(
                origin,
                castDirection,
                _hitBuffer,
                dist,
                _groundMask,
                QueryTriggerInteraction.Ignore);

            bool found = false;
            float bestDist = float.MaxValue;
            Collider bestCol = null;
            for (int i = 0; i < count; i++)
            {
                RaycastHit h = _hitBuffer[i];
                if (h.collider == null || IsSelfCollider(h.collider)) continue;
                if (h.normal.y < walkableNormalMinY) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    hitPoint = h.point;
                    hitNormal = h.normal;
                    bestCol = h.collider;
                    found = true;
                }
            }

            if (!found)
            {
                return false;
            }

            hitDistance = allowFallbackCast ? bestDist - 10f : bestDist;
            surfaceType = ResolveSurfaceType(bestCol, hitPoint);
            return true;
        }

        public bool TrySampleSinglePoint(
            Vector3 position,
            bool allowFallbackCast,
            float walkableNormalMinY,
            out float groundY,
            out Vector3 groundNormal)
        {
            bool ok = TrySampleWheelGround(
                position + Vector3.up * 2.5f,
                Vector3.down,
                allowFallbackCast ? 80f : 12f,
                walkableNormalMinY,
                allowFallbackCast,
                out _,
                out Vector3 hp,
                out groundNormal,
                out _);
            groundY = hp.y;
            return ok;
        }

        public bool IsFootprintBlocked(Vector3 position, float yawDegrees, Vector3 halfExtents, float collisionHeight)
        {
            if (_obstacleMask == 0)
            {
                return false;
            }

            Vector3 center = position + Vector3.up * collisionHeight;
            Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
            int count = Physics.OverlapBoxNonAlloc(center, halfExtents, _overlapBuffer, rot, _obstacleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider col = _overlapBuffer[i];
                if (col == null || IsSelfCollider(col) || col is TerrainCollider) continue;
                if (_colliderSurfaceCache.ContainsKey(col.GetEntityId())) continue; // tagged walkable ramp/pad surface
                return true;
            }

            return false;
        }

        public bool TryEvaluateStaticContact(
            Vector3 position,
            float yawDegrees,
            Vector3 halfExtents,
            float collisionHeight,
            out float maxPenetration,
            out Vector3 separationNormal)
        {
            maxPenetration = 0f;
            separationNormal = Vector3.zero;
            if (_obstacleMask == 0) return false;

            Vector3 queryExt = halfExtents + new Vector3(0.02f, 0f, 0.02f);
            Vector3 center = position + Vector3.up * collisionHeight;
            Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
            int count = Physics.OverlapBoxNonAlloc(center, queryExt, _overlapBuffer, rot, _obstacleMask, QueryTriggerInteraction.Ignore);
            VehicleFootprint tankFp = BuildTankFootprint(position, yawDegrees, halfExtents, collisionHeight);

            for (int i = 0; i < count; i++)
            {
                Collider col = _overlapBuffer[i];
                if (!IsBlockingStaticCollider(col)) continue;
                if (TryComputeStaticColliderOverlap(tankFp, col, out float depth, out Vector3 sepDir) &&
                    depth > maxPenetration)
                {
                    maxPenetration = depth;
                    separationNormal = sepDir;
                }
            }

            return maxPenetration > 0f;
        }

        public bool IsStaticPoseTransitionAllowed(
            Vector3 startPos,
            float startYaw,
            Vector3 candidatePos,
            float candidateYaw,
            Vector3 halfExtents,
            float collisionHeight,
            bool allowParallelSlide,
            out Vector3 blockingNormal)
        {
            blockingNormal = Vector3.zero;
            if (_obstacleMask == 0) return true;

            Vector3 queryExt = halfExtents + new Vector3(0.02f, 0f, 0.02f);
            int total = 0;
            int c1 = Physics.OverlapBoxNonAlloc(startPos + Vector3.up * collisionHeight, queryExt, _overlapBuffer, Quaternion.Euler(0f, startYaw, 0f), _obstacleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < c1 && total < _candidateBuffer.Length; i++)
            {
                Collider col = _overlapBuffer[i];
                if (!IsBlockingStaticCollider(col)) continue;
                _candidateBuffer[total++] = col;
            }
            int c2 = Physics.OverlapBoxNonAlloc(candidatePos + Vector3.up * collisionHeight, queryExt, _overlapBuffer, Quaternion.Euler(0f, candidateYaw, 0f), _obstacleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < c2 && total < _candidateBuffer.Length; i++)
            {
                Collider col = _overlapBuffer[i];
                if (!IsBlockingStaticCollider(col)) continue;
                bool dup = false;
                for (int k = 0; k < total; k++) { if (_candidateBuffer[k] == col) { dup = true; break; } }
                if (!dup) _candidateBuffer[total++] = col;
            }

            if (total == 0) return true;

            VehicleFootprint startFp = BuildTankFootprint(startPos, startYaw, halfExtents, collisionHeight);
            VehicleFootprint candFp = BuildTankFootprint(candidatePos, candidateYaw, halfExtents, collisionHeight);
            bool blocked = false;
            float worstPenalty = 0f;

            for (int i = 0; i < total; i++)
            {
                Collider col = _candidateBuffer[i];
                bool hasCand = TryComputeStaticColliderOverlap(candFp, col, out float candDepth, out Vector3 candNormal);
                if (!hasCand || candDepth <= 0f) continue;

                bool hasStart = TryComputeStaticColliderOverlap(startFp, col, out float startDepth, out _);
                if (!hasStart || startDepth <= 0f)
                {
                    blocked = true;
                    if (candDepth > worstPenalty) { worstPenalty = candDepth; blockingNormal = candNormal; }
                    continue;
                }

                if (candDepth < startDepth - VehicleCollisionSolver.SeparationProgressEpsilon) continue;
                if (allowParallelSlide && candDepth <= startDepth + VehicleCollisionSolver.NonWorseningEpsilon) continue;

                blocked = true;
                if (candDepth > worstPenalty) { worstPenalty = candDepth; blockingNormal = candNormal; }
            }

            return !blocked;
        }

        private bool IsBlockingStaticCollider(Collider col)
        {
            if (col == null || IsSelfCollider(col) || col is TerrainCollider) return false;
            if (_colliderSurfaceCache.ContainsKey(col.GetEntityId())) return false;
            return true;
        }

        private static VehicleFootprint BuildTankFootprint(Vector3 pos, float yawDeg, Vector3 halfExtents, float collisionHeight)
        {
            var cfg = new VehicleSimulationConfig
            {
                footprintHalfWidth = halfExtents.x,
                footprintHalfLength = halfExtents.z,
                collisionHeight = collisionHeight,
                collisionBoxHalfHeight = halfExtents.y,
                collisionSkin = 0f
            };
            return VehicleFootprint.FromPose(0UL, pos, yawDeg, cfg);
        }

        private static bool TryComputeStaticColliderOverlap(
            VehicleFootprint tankFp,
            Collider col,
            out float depth,
            out Vector3 sepNormal)
        {
            depth = 0f;
            sepNormal = Vector3.zero;
            VehicleFootprint obsFp;
            if (col is BoxCollider bc)
            {
                Transform t = bc.transform;
                if (Mathf.Abs(t.up.y) > 0.999f)
                {
                    Vector3 wc = t.TransformPoint(bc.center);
                    Vector3 ls = t.lossyScale;
                    float obsHalfY = Mathf.Abs(bc.size.y * ls.y) * 0.5f;
                    var obsCfg = new VehicleSimulationConfig
                    {
                        footprintHalfWidth = Mathf.Abs(bc.size.x * ls.x) * 0.5f,
                        footprintHalfLength = Mathf.Abs(bc.size.z * ls.z) * 0.5f,
                        collisionHeight = 0f,
                        collisionBoxHalfHeight = obsHalfY,
                        collisionSkin = 0f
                    };
                    obsFp = VehicleFootprint.FromPose(1UL, wc, t.eulerAngles.y, obsCfg);
                }
                else
                {
                    Bounds wb = col.bounds;
                    var obsCfg = new VehicleSimulationConfig { footprintHalfWidth = wb.extents.x, footprintHalfLength = wb.extents.z, collisionHeight = 0f, collisionBoxHalfHeight = wb.extents.y, collisionSkin = 0f };
                    obsFp = VehicleFootprint.FromPose(1UL, wb.center, 0f, obsCfg);
                }
            }
            else
            {
                Bounds wb = col.bounds;
                var obsCfg = new VehicleSimulationConfig { footprintHalfWidth = wb.extents.x, footprintHalfLength = wb.extents.z, collisionHeight = 0f, collisionBoxHalfHeight = wb.extents.y, collisionSkin = 0f };
                obsFp = VehicleFootprint.FromPose(1UL, wb.center, 0f, obsCfg);
            }

            return VehicleFootprintCollision.TryComputeOverlap(tankFp, obsFp, 0f, out depth, out sepNormal);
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

            int count = Physics.BoxCastNonAlloc(origin, halfExtents, direction, _hitBuffer, orientation, maxDistance, _obstacleMask, QueryTriggerInteraction.Ignore);
            bool blocked = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit h = _hitBuffer[i];
                if (h.collider == null || IsSelfCollider(h.collider) || h.collider is TerrainCollider) continue;
                if (h.normal.y >= walkableNormalMinY) continue;
                if (_colliderSurfaceCache.ContainsKey(h.collider.GetEntityId()) && h.normal.y >= 0.4f) continue;

                if (h.distance < hitDistance)
                {
                    hitDistance = h.distance;
                    hitNormal = h.normal;
                    blocked = true;
                }
            }

            return blocked;
        }

        public bool ProbeSteepPoint(Vector3 probePos, float referenceY, float walkableNormalMinY, out Vector3 steepNormal)
        {
            steepNormal = Vector3.up;
            if (_groundMask == 0)
            {
                return false;
            }

            Vector3 origin = new Vector3(probePos.x, referenceY + 2.5f, probePos.z);
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, _hitBuffer, 8f, _groundMask, QueryTriggerInteraction.Ignore);
            bool foundSteep = false;
            float bestDist = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                RaycastHit h = _hitBuffer[i];
                if (h.collider == null || IsSelfCollider(h.collider)) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    steepNormal = h.normal;
                    foundSteep = h.normal.y < walkableNormalMinY && h.point.y >= referenceY - 0.1f;
                }
            }

            return foundSteep;
        }

        public SurfaceType ResolveSurfaceType(Collider col, Vector3 worldPoint)
        {
            if (col == null)
            {
                return SurfaceType.Default;
            }

            if (_cachedTerrainCollider != null && col == _cachedTerrainCollider && _cachedSurfaceGrid != null && _terrainSize.x > 0.01f && _terrainSize.z > 0.01f)
            {
                float u = Mathf.Clamp01((worldPoint.x - _terrainPos.x) / _terrainSize.x);
                float v = Mathf.Clamp01((worldPoint.z - _terrainPos.z) / _terrainSize.z);
                int ix = Mathf.Clamp(Mathf.FloorToInt(u * (_alphaWidth - 1)), 0, _alphaWidth - 1);
                int iz = Mathf.Clamp(Mathf.FloorToInt(v * (_alphaHeight - 1)), 0, _alphaHeight - 1);
                return (SurfaceType)_cachedSurfaceGrid[iz * _alphaWidth + ix];
            }

            if (_colliderSurfaceCache.TryGetValue(col.GetEntityId(), out SurfaceType tagged))
            {
                return tagged;
            }

            return SurfaceType.ConcreteRoad;
        }

        private bool IsSelfCollider(Collider col)
        {
            if (_selfColliders == null) return false;
            for (int i = 0; i < _selfColliders.Length; i++)
            {
                if (_selfColliders[i] == col) return true;
            }

            return false;
        }
    }
}
