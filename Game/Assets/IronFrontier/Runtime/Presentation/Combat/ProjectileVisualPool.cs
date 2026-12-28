using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Preallocated, zero-runtime-allocation visual pool matching ProjectileSimulator capacity 1:1
    /// (default 64 slots) plus a small fixed impact-marker pool (16 spheres) for unmistakable hit
    /// visibility during IF-010 before final IF-012 VFX/audio assets are introduced.
    /// Zero Instantiate/Destroy calls during gameplay.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ProjectileVisualPool : MonoBehaviour
    {
        private const int ImpactMarkerPoolSize = 16;

        [SerializeField] private Material projectileMaterial;
        [SerializeField] private Material impactTargetMaterial;
        [SerializeField] private Material impactEnvMaterial;
        [SerializeField] private int poolCapacity = WeaponProfile.DefaultPoolCapacity;
        [SerializeField] private Vector3 tracerScale = new Vector3(0.22f, 0.22f, 1.85f);
        [SerializeField] private float impactMarkerDurationSeconds = 0.28f;
        [SerializeField] private float impactMarkerRadius = 0.48f;

        private Transform[] _tracerTransforms;
        private GameObject[] _tracerObjects;
        private Transform[] _impactTransforms;
        private Renderer[] _impactRenderers;
        private float[] _impactTimers;
        private int _impactCursor;
        private bool _initialized;

        public int Capacity => _tracerObjects != null ? _tracerObjects.Length : 0;
        public int ActiveVisualCount { get; private set; }
        public int ActiveImpactMarkerCount { get; private set; }

        public void ConfigureMaterials(Material tracerMat, Material hitTargetMat, Material hitEnvMat, int capacity = WeaponProfile.DefaultPoolCapacity)
        {
            projectileMaterial = tracerMat;
            impactTargetMaterial = hitTargetMat;
            impactEnvMaterial = hitEnvMat;
            poolCapacity = Mathf.Clamp(capacity, WeaponProfile.MinPoolCapacity, WeaponProfile.MaxPoolCapacity);
        }

        public void Initialize(int capacityOverride = -1)
        {
            if (_initialized) return;
            int cap = capacityOverride > 0 ? capacityOverride : poolCapacity;
            cap = Mathf.Clamp(cap, WeaponProfile.MinPoolCapacity, WeaponProfile.MaxPoolCapacity);

            _tracerTransforms = new Transform[cap];
            _tracerObjects = new GameObject[cap];
            for (int i = 0; i < cap; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = $"ProjTracer_{i:D2}";
                var col = go.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
                var rend = go.GetComponent<Renderer>();
                if (rend != null)
                {
                    if (projectileMaterial != null) rend.sharedMaterial = projectileMaterial;
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    rend.receiveShadows = false;
                }
                go.transform.SetParent(transform, false);
                go.transform.localScale = tracerScale;
                go.SetActive(false);
                _tracerTransforms[i] = go.transform;
                _tracerObjects[i] = go;
            }

            _impactTransforms = new Transform[ImpactMarkerPoolSize];
            _impactRenderers = new Renderer[ImpactMarkerPoolSize];
            _impactTimers = new float[ImpactMarkerPoolSize];
            for (int i = 0; i < ImpactMarkerPoolSize; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = $"ImpactMarker_{i:D2}";
                var col = go.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
                var rend = go.GetComponent<Renderer>();
                if (rend != null)
                {
                    if (impactEnvMaterial != null) rend.sharedMaterial = impactEnvMaterial;
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    rend.receiveShadows = false;
                }
                go.transform.SetParent(transform, false);
                go.transform.localScale = Vector3.one * (impactMarkerRadius * 2f);
                go.SetActive(false);
                _impactTransforms[i] = go.transform;
                _impactRenderers[i] = rend;
            }

            _initialized = true;
        }

        public void SyncFromSimulator(ProjectileSimulator sim, float dt)
        {
            if (!_initialized) Initialize(sim != null ? sim.Capacity : poolCapacity);

            int active = 0;
            if (sim != null)
            {
                int count = Mathf.Min(_tracerObjects.Length, sim.Capacity);
                for (int i = 0; i < count; i++)
                {
                    ref readonly ProjectileState p = ref sim.GetSlot(i);
                    GameObject go = _tracerObjects[i];
                    if (p.Active)
                    {
                        if (!go.activeSelf) go.SetActive(true);
                        Transform tr = _tracerTransforms[i];
                        tr.position = p.Position;
                        if (p.Velocity.sqrMagnitude > 0.01f)
                        {
                            tr.rotation = Quaternion.LookRotation(p.Velocity.normalized, Vector3.up);
                        }
                        active++;
                    }
                    else if (go.activeSelf)
                    {
                        go.SetActive(false);
                    }
                }
            }
            ActiveVisualCount = active;

            int activeMarkers = 0;
            for (int i = 0; i < _impactTimers.Length; i++)
            {
                if (_impactTimers[i] <= 0f) continue;
                _impactTimers[i] -= dt;
                if (_impactTimers[i] <= 0f)
                {
                    _impactTimers[i] = 0f;
                    _impactTransforms[i].gameObject.SetActive(false);
                }
                else
                {
                    float norm = _impactTimers[i] / Mathf.Max(0.01f, impactMarkerDurationSeconds);
                    float scale = Mathf.Lerp(impactMarkerRadius * 0.6f, impactMarkerRadius * 2.4f, 1f - norm);
                    _impactTransforms[i].localScale = Vector3.one * scale;
                    activeMarkers++;
                }
            }
            ActiveImpactMarkerCount = activeMarkers;
        }

        public void ShowImpactMarker(Vector3 worldPos, bool hitTrainingTarget)
        {
            if (!_initialized) Initialize(poolCapacity);
            int idx = _impactCursor;
            _impactCursor = (_impactCursor + 1) % _impactTransforms.Length;
            Transform tr = _impactTransforms[idx];
            tr.position = worldPos;
            tr.localScale = Vector3.one * (impactMarkerRadius * 1.4f);
            if (_impactRenderers[idx] != null)
            {
                Material m = hitTrainingTarget && impactTargetMaterial != null ? impactTargetMaterial : impactEnvMaterial;
                if (m != null) _impactRenderers[idx].sharedMaterial = m;
            }
            _impactTimers[idx] = impactMarkerDurationSeconds;
            tr.gameObject.SetActive(true);
        }

        public void ClearAll()
        {
            if (!_initialized) return;
            for (int i = 0; i < _tracerObjects.Length; i++)
            {
                if (_tracerObjects[i] != null) _tracerObjects[i].SetActive(false);
            }
            for (int i = 0; i < _impactTimers.Length; i++)
            {
                _impactTimers[i] = 0f;
                if (_impactTransforms[i] != null) _impactTransforms[i].gameObject.SetActive(false);
            }
            ActiveVisualCount = 0;
            ActiveImpactMarkerCount = 0;
            _impactCursor = 0;
        }
    }
}
