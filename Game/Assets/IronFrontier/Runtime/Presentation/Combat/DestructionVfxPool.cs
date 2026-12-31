using System;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Bounded-pool, multi-stage cinematic vehicle destruction VFX system (IF-013 / v0.24).
    /// Uses selective Mirza Beig flipbooks (16x8 explosions + 8x16 animated smoke) with procedural
    /// ember/debris fallbacks when assets are absent. Zero runtime Instantiate/Destroy, zero opaque
    /// squares, zero magenta shaders, and strict cooperation with the global 500-particle budget.
    ///
    /// Stages per destroyed vehicle slot:
    ///   A (0.0-1.5 s): Bright animated fireball flipbook + dynamic point light + embers + cosmetic debris.
    ///   B (0.2-3.5 s): Expanding thick animated dark smoke plume (8x16 flipbook).
    ///   C (0.5-burnEnd): Residual flames + rising smoke tracking the wreck transform, tapering down cleanly.
    ///   D (burnEnd+): Extinguished — emission stops cleanly, residual particles expire naturally.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DestructionVfxPool : MonoBehaviour
    {
        public const int MaxSimultaneousSlots = 4;
        private const int DedupeRingSize = 64;
        private const int MaxDestructionParticlesBudget = 210; // leaves >= 290 inside global 500 cap

        private struct WreckSlot
        {
            public bool Active;
            public ulong EntityId;
            public uint EventId;
            public Transform FollowTarget;
            public Vector3 AnchorPos;
            public float ElapsedSec;
            public float BurnDurationSec;
            public float SmokeTailSec;
            public float LightRemainingSec;
            public float LightDurationSec;
            public float LightPeakIntensity;
            public float NextFirePulseAt;
            public float NextSmokePulseAt;
            public Light FlashLight;
            public ParticleSystem FireballPs;
            public ParticleSystem DarkSmokePs;
        }

        private struct EventKey
        {
            public ulong EntityId;
            public uint EventId;
            public bool Valid;
        }

        [SerializeField] private VehicleAudioBudgetCoordinator budgetCoordinator;
        [SerializeField] private float fullLodDistanceM = 95f;
        [SerializeField] private float cullDistanceM = 185f;
        [SerializeField] private float defaultBurnDurationSec = 6.0f;
        [SerializeField] private float defaultSmokeTailSec = 3.5f;

        private DestructionVfxAssets _assets;
        private WreckSlot[] _slots;
        private ParticleSystem _embersPs;
        private ParticleSystem _debrisPs;
        private ParticleSystem _shockwavePs;
        private Texture2D _fallbackFireTex;
        private Texture2D _fallbackSmokeTex;
        private Texture2D _sparkTex;
        private Material _fireballMat01;
        private Material _fireballMat02;
        private Material _smokeMat;
        private Material _emberMat;
        private Material _debrisMat;
        private readonly EventKey[] _dedupe = new EventKey[DedupeRingSize];
        private int _dedupeCursor;
        private int _slotCursor;
        private bool _initialized;

        public bool HasFlipbookAssets =>
            _assets != null && _assets.explosionFlipbook01 != null && _assets.smokeFlipbook8x16 != null;
        public int ActiveSlotCount
        {
            get
            {
                if (_slots == null) return 0;
                int c = 0;
                for (int i = 0; i < _slots.Length; i++) if (_slots[i].Active) c++;
                return c;
            }
        }
        public int ActiveDynamicLightCount
        {
            get
            {
                if (_slots == null) return 0;
                int c = 0;
                for (int i = 0; i < _slots.Length; i++) if (_slots[i].FlashLight != null && _slots[i].FlashLight.enabled) c++;
                return c;
            }
        }
        public int ActiveParticleCount { get; private set; }
        public int PeakActiveParticles { get; private set; }
        public int PlayedDestructionCount { get; private set; }
        public int DuplicateEventsSuppressed { get; private set; }
        public int PoolCapacity => _slots != null ? _slots.Length : 0;

        public void SetBudgetCoordinator(VehicleAudioBudgetCoordinator coordinator) => budgetCoordinator = coordinator;

        public static DestructionVfxPool FindOrCreateInScene(string name = "DestructionVfxPool")
        {
            var existing = FindAnyObjectByType<DestructionVfxPool>();
            if (existing != null) return existing;
            var go = new GameObject(name);
            return go.AddComponent<DestructionVfxPool>();
        }

        private void Awake()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (_initialized) return;
            if (budgetCoordinator == null) budgetCoordinator = FindAnyObjectByType<VehicleAudioBudgetCoordinator>();
            _assets = Resources.Load<DestructionVfxAssets>("DestructionVfxAssets");

            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            _fallbackFireTex = BuildSoftGlowTexture(64);
            _fallbackSmokeTex = BuildSoftSmokeTexture(64);
            _sparkTex = BuildSoftGlowTexture(32);

            Texture2D fb1 = _assets != null && _assets.explosionFlipbook01 != null ? _assets.explosionFlipbook01 : _fallbackFireTex;
            Texture2D fb2 = _assets != null && _assets.explosionFlipbook02 != null ? _assets.explosionFlipbook02 : fb1;
            Texture2D smk = _assets != null && _assets.smokeFlipbook8x16 != null ? _assets.smokeFlipbook8x16 : _fallbackSmokeTex;

            _fireballMat01 = CreateUrpParticleMat(shader, fb1, Color.white, additive: false);
            _fireballMat02 = CreateUrpParticleMat(shader, fb2, Color.white, additive: false);
            _smokeMat = CreateUrpParticleMat(shader, smk, new Color(0.20f, 0.19f, 0.18f, 0.80f), additive: false);
            _emberMat = CreateUrpParticleMat(shader, _sparkTex, new Color(1.0f, 0.68f, 0.22f, 0.96f), additive: true);
            _debrisMat = CreateUrpParticleMat(shader, _fallbackSmokeTex, new Color(0.12f, 0.11f, 0.10f, 0.95f), additive: false);

            int tilesExpX = (_assets != null && _assets.explosionFlipbook01 != null) ? 16 : 1;
            int tilesExpY = (_assets != null && _assets.explosionFlipbook01 != null) ? 8 : 1;
            int tilesSmkX = (_assets != null && _assets.smokeFlipbook8x16 != null) ? 8 : 1;
            int tilesSmkY = (_assets != null && _assets.smokeFlipbook8x16 != null) ? 16 : 1;

            _slots = new WreckSlot[MaxSimultaneousSlots];
            for (int i = 0; i < MaxSimultaneousSlots; i++)
            {
                var root = new GameObject($"DestructionSlot_{i}");
                root.transform.SetParent(transform, false);

                var lt = root.AddComponent<Light>();
                lt.type = LightType.Point;
                lt.color = new Color(1.0f, 0.64f, 0.24f, 1f);
                lt.range = 28f;
                lt.intensity = 0f;
                lt.shadows = LightShadows.None;
                lt.enabled = false;

                Material fireMat = (i % 2 == 0) ? _fireballMat01 : _fireballMat02;
                ParticleSystem fbPs = CreateFlipbookEmitter(root.transform, "Fireball", fireMat, tilesExpX, tilesExpY, maxParticles: 16, life: 1.85f, size: 9.0f, upSpeed: 1.6f, grav: -0.02f);
                ParticleSystem smPs = CreateFlipbookEmitter(root.transform, "DarkSmoke", _smokeMat, tilesSmkX, tilesSmkY, maxParticles: 24, life: 3.4f, size: 6.4f, upSpeed: 2.3f, grav: -0.08f);

                _slots[i] = new WreckSlot
                {
                    FlashLight = lt,
                    FireballPs = fbPs,
                    DarkSmokePs = smPs
                };
            }

            _embersPs = CreateBurstEmitter("PS_DestructionEmbers", _emberMat, maxParticles: 40, size: 0.34f, speed: 15.5f, life: 1.25f, grav: 0.85f, coneAngle: 64f, stretch: true);
            _debrisPs = CreateBurstEmitter("PS_DestructionDebris", _debrisMat, maxParticles: 28, size: 0.56f, speed: 11.2f, life: 1.35f, grav: 1.45f, coneAngle: 58f, stretch: false);
            _shockwavePs = CreateFlipbookEmitter(transform, "PS_DestructionShockwave", _smokeMat, tilesSmkX, tilesSmkY, maxParticles: 16, life: 1.85f, size: 4.8f, upSpeed: 0.9f, grav: 0.05f);

            _initialized = true;
            if (budgetCoordinator != null) budgetCoordinator.RegisterDestructionVfxPool(this);
        }

        public bool PlayDestruction(
            ulong entityId,
            uint eventId,
            Vector3 worldPos,
            Transform followTarget = null,
            float burnDurationSec = -1f,
            float smokeTailSec = -1f)
        {
            if (!_initialized) Initialize();
            if (eventId != 0 && !TryRecordEvent(entityId, eventId))
            {
                DuplicateEventsSuppressed++;
                return false;
            }

            float dist = DistanceToListener(worldPos);
            if (dist >= cullDistanceM)
            {
                return false;
            }
            bool fullLod = dist < fullLodDistanceM;

            // Reuse existing slot if retriggered for same entity; else round-robin oldest/inactive slot.
            int chosen = -1;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Active && _slots[i].EntityId == entityId) { chosen = i; break; }
            }
            if (chosen < 0)
            {
                for (int i = 0; i < _slots.Length; i++)
                {
                    if (!_slots[i].Active) { chosen = i; break; }
                }
            }
            if (chosen < 0)
            {
                chosen = _slotCursor;
                _slotCursor = (_slotCursor + 1) % _slots.Length;
            }

            ref WreckSlot s = ref _slots[chosen];
            Vector3 centerPos = worldPos + Vector3.up * 1.45f;
            s.Active = true;
            s.EntityId = entityId;
            s.EventId = eventId;
            s.FollowTarget = followTarget;
            s.AnchorPos = centerPos;
            s.ElapsedSec = 0f;
            s.BurnDurationSec = burnDurationSec > 0f ? burnDurationSec : defaultBurnDurationSec;
            s.SmokeTailSec = smokeTailSec >= 0f ? smokeTailSec : defaultSmokeTailSec;
            s.LightDurationSec = fullLod ? 0.78f : 0f;
            s.LightRemainingSec = s.LightDurationSec;
            s.LightPeakIntensity = fullLod ? 16.5f : 0f;
            s.NextFirePulseAt = 0.38f;
            s.NextSmokePulseAt = 0.22f;

            if (s.FlashLight != null)
            {
                s.FlashLight.range = 34f;
                s.FlashLight.transform.position = centerPos + Vector3.up * 1.2f;
                s.FlashLight.enabled = fullLod;
                s.FlashLight.intensity = s.LightPeakIntensity;
            }

            // Stage A — Primary animated cinematic fireball + embers + cosmetic debris + ground shockwave dust ring.
            EmitBounded(s.FireballPs, centerPos, Quaternion.identity, 1, sizeOverride: fullLod ? 11.4f : 8.2f, lifeOverride: 2.1f);
            EmitBounded(s.FireballPs, centerPos + new Vector3(0.55f, 0.45f, -0.40f), Quaternion.identity, 1, sizeOverride: fullLod ? 8.2f : 5.8f, lifeOverride: 1.6f);
            EmitBounded(_embersPs, centerPos, Quaternion.LookRotation(Vector3.up), fullLod ? 24 : 10, sizeOverride: 0f, lifeOverride: 0f);
            EmitBounded(_debrisPs, centerPos, Quaternion.LookRotation(Vector3.up), fullLod ? 12 : 5, sizeOverride: 0f, lifeOverride: 0f);
            if (fullLod && _shockwavePs != null)
            {
                for (int k = 0; k < 8; k++)
                {
                    float a = (k / 8f) * Mathf.PI * 2f;
                    Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    var ep = new ParticleSystem.EmitParams
                    {
                        position = worldPos + Vector3.up * 0.4f + d * 1.8f,
                        velocity = d * 6.8f + Vector3.up * 0.9f,
                        startSize = 4.6f,
                        startLifetime = 1.65f,
                    };
                    _shockwavePs.Emit(ep, 1);
                }
            }

            // Stage B — Initial dark billowing smoke kick.
            EmitBounded(s.DarkSmokePs, centerPos + Vector3.up * 0.6f, Quaternion.identity, fullLod ? 2 : 1, sizeOverride: 7.0f, lifeOverride: 3.4f);

            PlayedDestructionCount++;
            RecountParticles();
            return true;
        }

        public void ClearForEntity(ulong entityId)
        {
            if (!_initialized) return;
            for (int i = 0; i < _slots.Length; i++)
            {
                ref WreckSlot s = ref _slots[i];
                if (!s.Active || s.EntityId != entityId) continue;
                DeactivateSlot(ref s, clearParticles: true);
            }
            for (int i = 0; i < _dedupe.Length; i++)
            {
                if (_dedupe[i].Valid && _dedupe[i].EntityId == entityId) _dedupe[i].Valid = false;
            }
            // FIX-013-03: If no active wreck slots remain, clear shared ember/debris emitters so zero orphans linger.
            if (ActiveSlotCount == 0)
            {
                if (_embersPs != null) _embersPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (_debrisPs != null) _debrisPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (_shockwavePs != null) _shockwavePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            RecountParticles();
        }

        public void ClearAll()
        {
            if (!_initialized) return;
            for (int i = 0; i < _slots.Length; i++)
            {
                DeactivateSlot(ref _slots[i], clearParticles: true);
            }
            if (_embersPs != null) _embersPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (_debrisPs != null) _debrisPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (_shockwavePs != null) _shockwavePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            Array.Clear(_dedupe, 0, _dedupe.Length);
            _dedupeCursor = 0;
            ActiveParticleCount = 0;
            PeakActiveParticles = 0;
        }

        private void LateUpdate()
        {
            if (!_initialized) return;
            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < _slots.Length; i++)
            {
                ref WreckSlot s = ref _slots[i];
                if (!s.Active) continue;
                s.ElapsedSec += dt;
                if (s.FollowTarget != null) s.AnchorPos = s.FollowTarget.position + Vector3.up * 1.45f;

                if (s.FlashLight != null && s.LightRemainingSec > 0f)
                {
                    s.LightRemainingSec -= dt;
                    if (s.LightRemainingSec <= 0f)
                    {
                        s.LightRemainingSec = 0f;
                        s.FlashLight.intensity = 0f;
                        s.FlashLight.enabled = false;
                    }
                    else
                    {
                        float t = Mathf.Clamp01(s.LightRemainingSec / Mathf.Max(0.05f, s.LightDurationSec));
                        s.FlashLight.transform.position = s.AnchorPos + Vector3.up * 1.0f;
                        s.FlashLight.intensity = s.LightPeakIntensity * t * t;
                    }
                }

                float totalActiveWindow = s.BurnDurationSec + s.SmokeTailSec;
                bool fullLod = DistanceToListener(s.AnchorPos) < fullLodDistanceM;

                // Stage C — Residual burning wreck flames (tapering down).
                if (s.ElapsedSec < s.BurnDurationSec && s.ElapsedSec >= s.NextFirePulseAt)
                {
                    float fade = 1f - Mathf.Clamp01(s.ElapsedSec / s.BurnDurationSec);
                    EmitBounded(s.FireballPs, s.AnchorPos + Vector3.up * 0.25f, Quaternion.identity, 1, sizeOverride: Mathf.Lerp(2.4f, 4.6f, fade), lifeOverride: 1.35f);
                    s.NextFirePulseAt = s.ElapsedSec + (fullLod ? Mathf.Lerp(0.95f, 0.45f, fade) : 1.15f);
                }

                // Stage B/C/D — Animated rising dark smoke tapering to extinguished wreck.
                if (s.ElapsedSec < totalActiveWindow && s.ElapsedSec >= s.NextSmokePulseAt)
                {
                    float smokeFade = 1f - Mathf.Clamp01(s.ElapsedSec / totalActiveWindow);
                    EmitBounded(s.DarkSmokePs, s.AnchorPos + Vector3.up * 0.9f, Quaternion.identity, 1, sizeOverride: Mathf.Lerp(3.2f, 6.2f, smokeFade), lifeOverride: 3.1f);
                    s.NextSmokePulseAt = s.ElapsedSec + (fullLod ? Mathf.Lerp(1.25f, 0.55f, smokeFade) : 1.45f);
                }

                if (s.ElapsedSec >= totalActiveWindow + 3.5f)
                {
                    DeactivateSlot(ref s, clearParticles: false);
                }
            }
            RecountParticles();
        }

        private void EmitBounded(ParticleSystem ps, Vector3 pos, Quaternion rot, int count, float sizeOverride, float lifeOverride)
        {
            if (ps == null || count <= 0) return;
            int globalCap = budgetCoordinator != null ? budgetCoordinator.MaxActiveParticles : VehicleAudioBudgetCoordinator.DefaultMaxActiveParticles;
            int currentGlobal = budgetCoordinator != null ? budgetCoordinator.ActiveParticleCount : ActiveParticleCount;
            int poolRoom = Mathf.Max(0, MaxDestructionParticlesBudget - ActiveParticleCount);
            int globalRoom = Mathf.Max(0, globalCap - currentGlobal);
            int allow = Mathf.Min(count, Mathf.Min(poolRoom, globalRoom));
            if (allow <= 0) return;

            var emitParams = new ParticleSystem.EmitParams
            {
                position = pos,
                applyShapeToPosition = true
            };
            if (sizeOverride > 0.01f) emitParams.startSize = sizeOverride;
            if (lifeOverride > 0.01f) emitParams.startLifetime = lifeOverride;
            ps.transform.SetPositionAndRotation(pos, rot);
            ps.Emit(emitParams, allow);
        }

        private void RecountParticles()
        {
            int c = 0;
            if (_slots != null)
            {
                for (int i = 0; i < _slots.Length; i++)
                {
                    if (_slots[i].FireballPs != null) c += _slots[i].FireballPs.particleCount;
                    if (_slots[i].DarkSmokePs != null) c += _slots[i].DarkSmokePs.particleCount;
                }
            }
            if (_embersPs != null) c += _embersPs.particleCount;
            if (_debrisPs != null) c += _debrisPs.particleCount;
            if (_shockwavePs != null) c += _shockwavePs.particleCount;
            ActiveParticleCount = c;
            if (c > PeakActiveParticles) PeakActiveParticles = c;
        }

        private static void DeactivateSlot(ref WreckSlot s, bool clearParticles)
        {
            s.Active = false;
            s.EntityId = 0;
            s.EventId = 0;
            s.FollowTarget = null;
            s.LightRemainingSec = 0f;
            if (s.FlashLight != null) { s.FlashLight.intensity = 0f; s.FlashLight.enabled = false; }
            if (clearParticles)
            {
                if (s.FireballPs != null) s.FireballPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (s.DarkSmokePs != null) s.DarkSmokePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private float DistanceToListener(Vector3 pos)
        {
            return Camera.main != null ? Vector3.Distance(Camera.main.transform.position, pos) : 0f;
        }

        private bool TryRecordEvent(ulong entityId, uint eventId)
        {
            for (int i = 0; i < _dedupe.Length; i++)
            {
                if (_dedupe[i].Valid && _dedupe[i].EntityId == entityId && _dedupe[i].EventId == eventId)
                    return false;
            }
            _dedupe[_dedupeCursor] = new EventKey { EntityId = entityId, EventId = eventId, Valid = true };
            _dedupeCursor = (_dedupeCursor + 1) % _dedupe.Length;
            return true;
        }

        private static ParticleSystem CreateFlipbookEmitter(Transform parent, string name, Material mat, int tilesX, int tilesY, int maxParticles, float life, float size, float upSpeed, float grav)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.startLifetime = life;
            main.startSize = size;
            main.startSpeed = upSpeed;
            main.gravityModifier = grav;
            var em = ps.emission;
            em.enabled = false;
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.55f;
            if (tilesX > 1 || tilesY > 1)
            {
                var tex = ps.textureSheetAnimation;
                tex.enabled = true;
                tex.numTilesX = tilesX;
                tex.numTilesY = tilesY;
                tex.animation = ParticleSystemAnimationType.WholeSheet;
                tex.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, 0.99f));
                tex.cycleCount = 1;
            }
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = mat;
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            return ps;
        }

        private ParticleSystem CreateBurstEmitter(string name, Material mat, int maxParticles, float size, float speed, float life, float grav, float coneAngle, bool stretch = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.55f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.45f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.55f, size);
            main.gravityModifier = grav;
            var em = ps.emission;
            em.enabled = false;
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = coneAngle;
            sh.radius = 0.9f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = mat;
            rend.renderMode = stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            if (stretch)
            {
                rend.velocityScale = 0.085f;
                rend.lengthScale = 2.6f;
            }
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            return ps;
        }

        private static Material CreateUrpParticleMat(Shader shader, Texture2D tex, Color tint, bool additive)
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

        private static Texture2D BuildSoftGlowTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            float inv = 1f / (size - 1);
            var cols = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float fy = y * inv * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float fx = x * inv * 2f - 1f;
                    float r = Mathf.Clamp01(1f - Mathf.Sqrt(fx * fx + fy * fy));
                    cols[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(r * r * 255f));
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildSoftSmokeTexture(int size) => BuildSoftGlowTexture(size);

        private void OnDestroy()
        {
            if (budgetCoordinator != null) budgetCoordinator.UnregisterDestructionVfxPool(this);
            if (_fireballMat01 != null) Destroy(_fireballMat01);
            if (_fireballMat02 != null) Destroy(_fireballMat02);
            if (_smokeMat != null) Destroy(_smokeMat);
            if (_emberMat != null) Destroy(_emberMat);
            if (_debrisMat != null) Destroy(_debrisMat);
            if (_fallbackFireTex != null) Destroy(_fallbackFireTex);
            if (_fallbackSmokeTex != null) Destroy(_fallbackSmokeTex);
            if (_sparkTex != null) Destroy(_sparkTex);
        }
    }
}
