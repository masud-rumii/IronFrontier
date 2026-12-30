using System;
using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    public enum CombatImpactVisualKind
    {
        None = 0,
        Ground = 1,
        Metal = 2,
        Environment = 3
    }

    /// <summary>
    /// Shared, bounded-pool procedural combat VFX system for offline CombatTest and multiplayer
    /// CombatNetworkTest (IF-012 / v0.22).
    /// Zero external assets, zero runtime Instantiate/Destroy, zero steady-state heap allocations:
    ///   - 8 pooled muzzle flash billboards + brief point-light illumination + firing smoke bursts.
    ///   - 12 pooled impact particle bursts + metallic flash quads (ground dust, metal sparks, concrete chips).
    ///   - Bounded 64-entry event deduplication ring keyed by (entityId, eventId).
    ///   - Distance-based LOD (full &lt; 85 m, reduced &lt; 175 m, culled &gt;= 175 m).
    ///   - Hard global particle cap cooperation with VehicleAudioBudgetCoordinator (&lt;= 500 total).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatVfxPool : MonoBehaviour
    {
        private const int DedupeRingSize = 64;
        private const int MaxSharedPoolParticles = 240; // leaves >= 260 inside the 500 global budget for vehicle dust/exhaust

        private struct MuzzleSlot
        {
            public GameObject Root;
            public Transform Transform;
            public MeshRenderer QuadRenderer;
            public Light FlashLight;
            public float RemainingSec;
            public float DurationSec;
            public float PeakIntensity;
            public float BaseScale;
        }

        private struct ImpactFlashSlot
        {
            public GameObject Root;
            public Transform Transform;
            public float RemainingSec;
            public float DurationSec;
            public float BaseScale;
        }

        private struct EventKey
        {
            public ulong EntityId;
            public uint EventId;
            public bool Valid;
        }

        [SerializeField] private CombatPresentationProfile profile = new CombatPresentationProfile();
        [SerializeField] private VehicleAudioBudgetCoordinator budgetCoordinator;
        [SerializeField] private Transform listenerOverride;

        private MuzzleSlot[] _muzzleSlots;
        private ImpactFlashSlot[] _impactFlashes;
        private ParticleSystem _firingSmokePs;
        private ParticleSystem _groundDustPs;
        private ParticleSystem _metalSparkPs;
        private ParticleSystem _envImpactPs;

        private Texture2D _flashTex;
        private Texture2D _softDustTex;
        private Material _muzzleFlashMat;
        private Material _impactFlashMat;
        private Material _smokeMat;
        private Material _dustMat;
        private Material _sparkMat;
        private Material _envMat;
        private Mesh _quadMesh;

        private EventKey[] _muzzleDedupe = new EventKey[DedupeRingSize];
        private EventKey[] _impactDedupe = new EventKey[DedupeRingSize];
        private int _muzzleDedupeCursor;
        private int _impactDedupeCursor;
        private int _muzzleCursor;
        private int _impactFlashCursor;
        private bool _initialized;

        public CombatPresentationProfile Profile => profile ?? (profile = CombatPresentationProfile.CreateDefault());
        public int ActiveParticleCount { get; private set; }
        public int ActiveMuzzleFlashes { get; private set; }
        public int ActiveImpactFlashes { get; private set; }
        public int PlayedMuzzleCount { get; private set; }
        public int PlayedImpactCount { get; private set; }
        public int DuplicateEventsSuppressed { get; private set; }
        public int CulledByDistanceCount { get; private set; }
        public int PoolExhaustedCount { get; private set; }
        public int MuzzlePoolCapacity => _muzzleSlots != null ? _muzzleSlots.Length : 0;
        public int ImpactPoolCapacity => _impactFlashes != null ? _impactFlashes.Length : 0;

        public void Configure(CombatPresentationProfile newProfile, VehicleAudioBudgetCoordinator coordinator = null)
        {
            profile = newProfile ?? CombatPresentationProfile.CreateDefault();
            if (coordinator != null) budgetCoordinator = coordinator;
        }

        public void SetBudgetCoordinator(VehicleAudioBudgetCoordinator coordinator)
        {
            budgetCoordinator = coordinator;
        }

        public static CombatVfxPool FindOrCreateInScene(string objectName = "CombatVfxPool")
        {
            var existing = FindAnyObjectByType<CombatVfxPool>();
            if (existing != null) return existing;
            var go = new GameObject(objectName);
            return go.AddComponent<CombatVfxPool>();
        }

        private void Awake()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (_initialized) return;
            if (profile == null) profile = CombatPresentationProfile.CreateDefault();
            if (budgetCoordinator == null) budgetCoordinator = FindAnyObjectByType<VehicleAudioBudgetCoordinator>();

            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            _flashTex = BuildStarGlowTexture(64);
            _softDustTex = BuildSoftCircleTexture(64);
            _quadMesh = BuildQuadMesh();

            _muzzleFlashMat = CreateUnlitMat(particleShader, _flashTex, profile.muzzleFlashColor, additive: true);
            _impactFlashMat = CreateUnlitMat(particleShader, _flashTex, new Color(1f, 0.84f, 0.42f, 0.92f), additive: true);
            _smokeMat = CreateUnlitMat(particleShader, _softDustTex, new Color(0.76f, 0.75f, 0.72f, 0.46f), additive: false);
            _dustMat = CreateUnlitMat(particleShader, _softDustTex, new Color(0.68f, 0.54f, 0.36f, 0.56f), additive: false);
            _sparkMat = CreateUnlitMat(particleShader, _flashTex, new Color(1.0f, 0.78f, 0.28f, 0.95f), additive: true);
            _envMat = CreateUnlitMat(particleShader, _softDustTex, new Color(0.78f, 0.79f, 0.80f, 0.52f), additive: false);

            int mCount = Mathf.Clamp(profile.muzzleSlotPoolSize, 2, 16);
            _muzzleSlots = new MuzzleSlot[mCount];
            for (int i = 0; i < mCount; i++)
            {
                var go = new GameObject($"MuzzleFlash_{i}");
                go.transform.SetParent(transform, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = _quadMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _muzzleFlashMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                var lt = go.AddComponent<Light>();
                lt.type = LightType.Point;
                lt.color = profile.muzzleLightColor;
                lt.range = Mathf.Max(2f, profile.muzzleLightRangeM);
                lt.intensity = 0f;
                lt.shadows = LightShadows.None;
                lt.enabled = false;
                go.SetActive(false);

                _muzzleSlots[i] = new MuzzleSlot
                {
                    Root = go,
                    Transform = go.transform,
                    QuadRenderer = mr,
                    FlashLight = lt,
                    BaseScale = profile.muzzleFlashScale
                };
            }

            int iCount = Mathf.Clamp(profile.impactSlotPoolSize, 4, 24);
            _impactFlashes = new ImpactFlashSlot[iCount];
            for (int i = 0; i < iCount; i++)
            {
                var go = new GameObject($"ImpactFlash_{i}");
                go.transform.SetParent(transform, false);
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = _quadMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _impactFlashMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                go.SetActive(false);
                _impactFlashes[i] = new ImpactFlashSlot
                {
                    Root = go,
                    Transform = go.transform,
                    BaseScale = 1.15f
                };
            }

            _firingSmokePs = CreateSharedEmitter("PS_FiringSmoke", _smokeMat, maxParticles: 64, startSize: 0.72f, startSpeed: 7.5f, life: 0.85f, gravity: -0.05f, coneAngle: 22f);
            _groundDustPs = CreateSharedEmitter("PS_GroundDust", _dustMat, maxParticles: 80, startSize: 0.85f, startSpeed: 5.5f, life: 1.05f, gravity: 0.18f, coneAngle: 42f);
            _metalSparkPs = CreateSharedEmitter("PS_MetalSparks", _sparkMat, maxParticles: 60, startSize: 0.24f, startSpeed: 10.5f, life: 0.36f, gravity: 0.95f, coneAngle: 52f);
            _envImpactPs = CreateSharedEmitter("PS_EnvImpact", _envMat, maxParticles: 56, startSize: 0.62f, startSpeed: 4.8f, life: 0.75f, gravity: 0.25f, coneAngle: 38f);

            _initialized = true;
            if (budgetCoordinator != null) budgetCoordinator.RegisterCombatVfxPool(this);
        }

        public bool PlayMuzzleShot(ulong entityId, uint eventId, Vector3 worldPos, Vector3 worldForward)
        {
            if (!_initialized) Initialize();
            if (eventId != 0 && !TryRecordEvent(_muzzleDedupe, ref _muzzleDedupeCursor, entityId, eventId))
            {
                DuplicateEventsSuppressed++;
                return false;
            }
            if (!profile.enableMuzzleFlash) return false;

            float dist = DistanceToListener(worldPos);
            if (dist >= profile.cullDistanceM)
            {
                CulledByDistanceCount++;
                return false;
            }

            bool fullLod = dist < profile.farLodDistanceM;
            int idx = _muzzleCursor;
            _muzzleCursor = (_muzzleCursor + 1) % _muzzleSlots.Length;
            ref MuzzleSlot slot = ref _muzzleSlots[idx];
            if (slot.RemainingSec > 0f) PoolExhaustedCount++;

            Vector3 fwd = worldForward.sqrMagnitude > 0.0001f ? worldForward.normalized : Vector3.forward;
            slot.Transform.position = worldPos;
            Camera cam = Camera.main;
            if (cam != null) slot.Transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
            else slot.Transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
            slot.BaseScale = profile.muzzleFlashScale;
            slot.Transform.localScale = Vector3.one * slot.BaseScale;
            slot.DurationSec = Mathf.Max(0.03f, profile.muzzleFlashDurationSec);
            slot.RemainingSec = slot.DurationSec;
            slot.PeakIntensity = fullLod ? profile.muzzleLightIntensity : 0f;
            slot.Root.SetActive(true);
            if (slot.FlashLight != null)
            {
                slot.FlashLight.enabled = fullLod && slot.PeakIntensity > 0.01f;
                slot.FlashLight.intensity = slot.PeakIntensity;
            }

            int smokeReq = fullLod ? profile.firingSmokeBurst : Mathf.Max(2, profile.firingSmokeBurst / 2);
            EmitBurstBounded(_firingSmokePs, worldPos + fwd * 0.25f, fwd, smokeReq);

            PlayedMuzzleCount++;
            RecountParticles();
            return true;
        }

        public bool PlayImpact(ulong entityId, uint eventId, Vector3 worldPos, Vector3 surfaceNormal, CombatHitKind hitKind)
        {
            if (!_initialized) Initialize();
            CombatImpactVisualKind visualKind = ClassifyImpactKind(hitKind);
            if (visualKind == CombatImpactVisualKind.None) return false;

            if (eventId != 0 && !TryRecordEvent(_impactDedupe, ref _impactDedupeCursor, entityId, eventId))
            {
                DuplicateEventsSuppressed++;
                return false;
            }

            float dist = DistanceToListener(worldPos);
            if (dist >= profile.cullDistanceM)
            {
                CulledByDistanceCount++;
                return false;
            }

            bool fullLod = dist < profile.farLodDistanceM;
            Vector3 nrm = surfaceNormal.sqrMagnitude > 0.0001f ? surfaceNormal.normalized : Vector3.up;

            // Brief flash billboard on metal / target / close impacts.
            if (visualKind == CombatImpactVisualKind.Metal || fullLod)
            {
                int idx = _impactFlashCursor;
                _impactFlashCursor = (_impactFlashCursor + 1) % _impactFlashes.Length;
                ref ImpactFlashSlot slot = ref _impactFlashes[idx];
                if (slot.RemainingSec > 0f) PoolExhaustedCount++;
                slot.Transform.position = worldPos + nrm * 0.08f;
                Camera cam = Camera.main;
                if (cam != null) slot.Transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
                slot.BaseScale = visualKind == CombatImpactVisualKind.Metal ? 1.25f : 0.85f;
                slot.Transform.localScale = Vector3.one * slot.BaseScale;
                slot.DurationSec = 0.09f;
                slot.RemainingSec = 0.09f;
                slot.Root.SetActive(true);
            }

            switch (visualKind)
            {
                case CombatImpactVisualKind.Ground:
                    EmitBurstBounded(_groundDustPs, worldPos + nrm * 0.08f, nrm, fullLod ? profile.groundDustBurst : Mathf.Max(3, profile.groundDustBurst / 2));
                    break;
                case CombatImpactVisualKind.Metal:
                    EmitBurstBounded(_metalSparkPs, worldPos + nrm * 0.06f, nrm, fullLod ? profile.metalSparkBurst : Mathf.Max(3, profile.metalSparkBurst / 2));
                    EmitBurstBounded(_envImpactPs, worldPos + nrm * 0.10f, nrm, fullLod ? 5 : 2);
                    break;
                case CombatImpactVisualKind.Environment:
                    EmitBurstBounded(_envImpactPs, worldPos + nrm * 0.08f, nrm, fullLod ? profile.envImpactBurst : Mathf.Max(3, profile.envImpactBurst / 2));
                    break;
            }

            PlayedImpactCount++;
            RecountParticles();
            return true;
        }

        public static CombatImpactVisualKind ClassifyImpactKind(CombatHitKind hitKind)
        {
            switch (hitKind)
            {
                case CombatHitKind.Vehicle:
                case CombatHitKind.TrainingTarget:
                    return CombatImpactVisualKind.Metal;
                case CombatHitKind.Terrain:
                    return CombatImpactVisualKind.Ground;
                case CombatHitKind.Environment:
                    return CombatImpactVisualKind.Environment;
                default:
                    return CombatImpactVisualKind.None;
            }
        }

        private void EmitBurstBounded(ParticleSystem ps, Vector3 pos, Vector3 dir, int requestedCount)
        {
            if (ps == null || requestedCount <= 0) return;
            int globalCap = budgetCoordinator != null ? budgetCoordinator.MaxActiveParticles : VehicleAudioBudgetCoordinator.DefaultMaxActiveParticles;
            int currentGlobal = budgetCoordinator != null ? budgetCoordinator.ActiveParticleCount : ActiveParticleCount;
            int poolRoom = Mathf.Max(0, MaxSharedPoolParticles - ActiveParticleCount);
            int globalRoom = Mathf.Max(0, globalCap - currentGlobal);
            int emitCount = Mathf.Min(requestedCount, Mathf.Min(poolRoom, globalRoom));
            if (emitCount <= 0)
            {
                PoolExhaustedCount++;
                return;
            }

            ps.transform.position = pos;
            ps.transform.rotation = Quaternion.LookRotation(dir.sqrMagnitude > 0.0001f ? dir : Vector3.up);
            ps.Emit(emitCount);
        }

        private void LateUpdate()
        {
            if (!_initialized) return;
            float dt = Time.unscaledDeltaTime;
            int activeM = 0;
            int activeI = 0;
            Camera cam = Camera.main;
            Quaternion billRot = cam != null ? Quaternion.LookRotation(cam.transform.forward, cam.transform.up) : Quaternion.identity;

            for (int i = 0; i < _muzzleSlots.Length; i++)
            {
                ref MuzzleSlot s = ref _muzzleSlots[i];
                if (s.RemainingSec <= 0f) continue;
                s.RemainingSec -= dt;
                if (s.RemainingSec <= 0f)
                {
                    s.RemainingSec = 0f;
                    if (s.FlashLight != null) { s.FlashLight.intensity = 0f; s.FlashLight.enabled = false; }
                    s.Root.SetActive(false);
                    continue;
                }
                activeM++;
                float t = Mathf.Clamp01(s.RemainingSec / s.DurationSec);
                float eased = t * t;
                s.Transform.rotation = billRot;
                s.Transform.localScale = Vector3.one * (s.BaseScale * Mathf.Lerp(0.45f, 1.15f, t));
                if (s.FlashLight != null && s.FlashLight.enabled) s.FlashLight.intensity = s.PeakIntensity * eased;
            }

            for (int i = 0; i < _impactFlashes.Length; i++)
            {
                ref ImpactFlashSlot s = ref _impactFlashes[i];
                if (s.RemainingSec <= 0f) continue;
                s.RemainingSec -= dt;
                if (s.RemainingSec <= 0f)
                {
                    s.RemainingSec = 0f;
                    s.Root.SetActive(false);
                    continue;
                }
                activeI++;
                float t = Mathf.Clamp01(s.RemainingSec / s.DurationSec);
                s.Transform.rotation = billRot;
                s.Transform.localScale = Vector3.one * (s.BaseScale * Mathf.Lerp(0.3f, 1.1f, t));
            }

            ActiveMuzzleFlashes = activeM;
            ActiveImpactFlashes = activeI;
            RecountParticles();
        }

        public void ClearAll()
        {
            if (!_initialized) return;
            for (int i = 0; i < _muzzleSlots.Length; i++)
            {
                _muzzleSlots[i].RemainingSec = 0f;
                if (_muzzleSlots[i].FlashLight != null) { _muzzleSlots[i].FlashLight.intensity = 0f; _muzzleSlots[i].FlashLight.enabled = false; }
                if (_muzzleSlots[i].Root != null) _muzzleSlots[i].Root.SetActive(false);
            }
            for (int i = 0; i < _impactFlashes.Length; i++)
            {
                _impactFlashes[i].RemainingSec = 0f;
                if (_impactFlashes[i].Root != null) _impactFlashes[i].Root.SetActive(false);
            }
            StopClearPs(_firingSmokePs);
            StopClearPs(_groundDustPs);
            StopClearPs(_metalSparkPs);
            StopClearPs(_envImpactPs);
            Array.Clear(_muzzleDedupe, 0, _muzzleDedupe.Length);
            Array.Clear(_impactDedupe, 0, _impactDedupe.Length);
            _muzzleDedupeCursor = 0;
            _impactDedupeCursor = 0;
            ActiveMuzzleFlashes = 0;
            ActiveImpactFlashes = 0;
            ActiveParticleCount = 0;
        }

        private void RecountParticles()
        {
            int c = 0;
            if (_firingSmokePs != null) c += _firingSmokePs.particleCount;
            if (_groundDustPs != null) c += _groundDustPs.particleCount;
            if (_metalSparkPs != null) c += _metalSparkPs.particleCount;
            if (_envImpactPs != null) c += _envImpactPs.particleCount;
            ActiveParticleCount = c;
        }

        private float DistanceToListener(Vector3 pos)
        {
            Transform lt = listenerOverride;
            if (lt == null && Camera.main != null) lt = Camera.main.transform;
            return lt != null ? Vector3.Distance(lt.position, pos) : 0f;
        }

        private static bool TryRecordEvent(EventKey[] ring, ref int cursor, ulong entityId, uint eventId)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                if (ring[i].Valid && ring[i].EntityId == entityId && ring[i].EventId == eventId)
                    return false;
            }
            ring[cursor] = new EventKey { EntityId = entityId, EventId = eventId, Valid = true };
            cursor = (cursor + 1) % ring.Length;
            return true;
        }

        private static void StopClearPs(ParticleSystem ps)
        {
            if (ps == null) return;
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private ParticleSystem CreateSharedEmitter(string name, Material mat, int maxParticles, float startSize, float startSpeed, float life, float gravity, float coneAngle)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.65f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(startSpeed * 0.45f, startSpeed);
            main.startSize = new ParticleSystem.MinMaxCurve(startSize * 0.6f, startSize);
            main.gravityModifier = gravity;
            var em = ps.emission;
            em.enabled = false;
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = coneAngle;
            sh.radius = 0.12f;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.7f, 1f, 1.8f));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            return ps;
        }

        private static Material CreateUnlitMat(Shader shader, Texture2D tex, Color tint, bool additive)
        {
            var mat = new Material(shader);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f);
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            if (additive)
            {
                mat.EnableKeyword("_BLENDMODE_ADD");
                mat.DisableKeyword("_ALPHAMODULATE_ON");
            }
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return mat;
        }

        private static Mesh BuildQuadMesh()
        {
            var mesh = new Mesh { name = "IF012_ProceduralQuad" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateNormals();
            return mesh;
        }

        private static Texture2D BuildSoftCircleTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            float inv = 1f / (size - 1);
            var cols = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float fy = (y * inv) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float fx = (x * inv) * 2f - 1f;
                    float r = Mathf.Clamp01(1f - Mathf.Sqrt(fx * fx + fy * fy));
                    byte a = (byte)Mathf.RoundToInt(r * r * 255f);
                    cols[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildStarGlowTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            float inv = 1f / (size - 1);
            var cols = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float fy = (y * inv) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float fx = (x * inv) * 2f - 1f;
                    float d = Mathf.Sqrt(fx * fx + fy * fy);
                    float core = Mathf.Clamp01(1f - d);
                    float cross = Mathf.Max(
                        Mathf.Clamp01(1f - Mathf.Abs(fx) * 5.5f) * Mathf.Clamp01(1f - Mathf.Abs(fy)),
                        Mathf.Clamp01(1f - Mathf.Abs(fy) * 5.5f) * Mathf.Clamp01(1f - Mathf.Abs(fx)));
                    float v = Mathf.Clamp01(core * core * 0.85f + cross * 0.45f);
                    byte a = (byte)Mathf.RoundToInt(v * 255f);
                    cols[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false, true);
            return tex;
        }

        private void OnDestroy()
        {
            if (budgetCoordinator != null) budgetCoordinator.UnregisterCombatVfxPool(this);
            if (_muzzleFlashMat != null) Destroy(_muzzleFlashMat);
            if (_impactFlashMat != null) Destroy(_impactFlashMat);
            if (_smokeMat != null) Destroy(_smokeMat);
            if (_dustMat != null) Destroy(_dustMat);
            if (_sparkMat != null) Destroy(_sparkMat);
            if (_envMat != null) Destroy(_envMat);
            if (_flashTex != null) Destroy(_flashTex);
            if (_softDustTex != null) Destroy(_softDustTex);
            if (_quadMesh != null) Destroy(_quadMesh);
        }
    }
}
