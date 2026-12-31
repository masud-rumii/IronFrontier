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
    /// Shared, bounded-pool cinematic combat VFX system (IF-012 / substantially redesigned IF-014 CP5).
    /// Zero runtime Instantiate/Destroy, zero steady-state allocations:
    ///   - 8 pooled 3D multi-lobe muzzle blasts (incandescent core billboard + axial flame jet planes +
    ///     bilateral muzzle-brake side jets + warm PointLight illumination).
    ///   - Flipbook-textured muzzle fireball burst + curling gunsmoke plume (Mirza Beig IF-ASSET-005).
    ///   - Ground overpressure shockwave dust kick beneath the barrel (raycast-gated to terrain/road).
    ///   - Hot stretched ember streaks kicked from muzzle and metal hits.
    ///   - Distinct multi-layered Metal / Dirt-Laterite / Concrete-Masonry impacts with debris &amp; sparks.
    ///   - 64-entry event dedupe ring, distance LOD, hard cooperation with global 500-particle cap.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CombatVfxPool : MonoBehaviour
    {
        private const int DedupeRingSize = 64;
        private const int MaxSharedPoolParticles = 240; // leaves >= 260 inside global 500 budget

        private struct MuzzleSlot
        {
            public GameObject Root;
            public Transform Transform;
            public Transform CoreBillboard;
            public Transform AxialJetRoot;
            public Transform SideJetRoot;
            public Light FlashLight;
            public Vector3 Forward;
            public float RemainingSec;
            public float DurationSec;
            public float PeakIntensity;
            public float BaseScale;
            public float AxialLen;
            public float SideWidth;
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

        private DestructionVfxAssets _flipbooks;
        private MuzzleSlot[] _muzzleSlots;
        private ImpactFlashSlot[] _impactFlashes;
        private ParticleSystem _muzzleBlastFlipPs;
        private ParticleSystem _firingSmokePs;
        private ParticleSystem _muzzleShockDustPs;
        private ParticleSystem _muzzleEmberPs;
        private ParticleSystem _groundDustPs;
        private ParticleSystem _groundClodPs;
        private ParticleSystem _metalSparkPs;
        private ParticleSystem _metalSmokePs;
        private ParticleSystem _envImpactPs;
        private ParticleSystem _envChipPs;

        private Texture2D _coreFlashTex;
        private Texture2D _plumeJetTex;
        private Texture2D _softDustTex;
        private Texture2D _sparkStreakTex;
        private Material _muzzleCoreMat;
        private Material _muzzleJetMat;
        private Material _impactFlashMat;
        private Material _blastFlipMat;
        private Material _smokeFlipMat;
        private Material _shockDustMat;
        private Material _dirtPlumeMat;
        private Material _dirtClodMat;
        private Material _sparkMat;
        private Material _metalSmokeMat;
        private Material _envDustMat;
        private Material _envChipMat;
        private Mesh _quadMesh;
        private Mesh _axialCrossMesh;

        private readonly EventKey[] _muzzleDedupe = new EventKey[DedupeRingSize];
        private readonly EventKey[] _impactDedupe = new EventKey[DedupeRingSize];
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
        public bool HasFlipbookEnhancements => _flipbooks != null && _flipbooks.explosionFlipbook01 != null && _flipbooks.smokeFlipbook8x16 != null;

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
            _flipbooks = Resources.Load<DestructionVfxAssets>("DestructionVfxAssets");

            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            _coreFlashTex = BuildMultiLobeFlashTexture(256);
            _plumeJetTex = BuildFlameJetTexture(256, 128);
            _softDustTex = BuildSoftSmokePuffTexture(128);
            _sparkStreakTex = BuildSparkStreakTexture(64, 16);
            _quadMesh = BuildQuadMesh();
            _axialCrossMesh = BuildAxialCrossedPlumeMesh();

            Texture2D expTex = _flipbooks != null && _flipbooks.explosionFlipbook01 != null ? _flipbooks.explosionFlipbook01 : _coreFlashTex;
            Texture2D smkTex = _flipbooks != null && _flipbooks.smokeFlipbook8x16 != null ? _flipbooks.smokeFlipbook8x16 : _softDustTex;
            int expTilesX = _flipbooks != null && _flipbooks.explosionFlipbook01 != null ? 16 : 1;
            int expTilesY = _flipbooks != null && _flipbooks.explosionFlipbook01 != null ? 8 : 1;
            int smkTilesX = _flipbooks != null && _flipbooks.smokeFlipbook8x16 != null ? 8 : 1;
            int smkTilesY = _flipbooks != null && _flipbooks.smokeFlipbook8x16 != null ? 16 : 1;

            _muzzleCoreMat = CreateUnlitMat(particleShader, _coreFlashTex, new Color(1.0f, 0.88f, 0.52f, 0.96f), additive: true, doubleSided: true);
            _muzzleJetMat = CreateUnlitMat(particleShader, _plumeJetTex, new Color(1.0f, 0.66f, 0.20f, 0.72f), additive: true, doubleSided: true);
            _impactFlashMat = CreateUnlitMat(particleShader, _coreFlashTex, new Color(1.0f, 0.86f, 0.44f, 0.98f), additive: true, doubleSided: true);
            _blastFlipMat = CreateUnlitMat(particleShader, expTex, new Color(1.0f, 0.92f, 0.78f, 0.96f), additive: false, doubleSided: false);
            _smokeFlipMat = CreateUnlitMat(particleShader, smkTex, new Color(0.56f, 0.53f, 0.49f, 0.68f), additive: false, doubleSided: false);
            _shockDustMat = CreateUnlitMat(particleShader, smkTex, new Color(0.62f, 0.51f, 0.39f, 0.56f), additive: false, doubleSided: false);
            _dirtPlumeMat = CreateUnlitMat(particleShader, smkTex, new Color(0.46f, 0.34f, 0.23f, 0.82f), additive: false, doubleSided: false);
            _dirtClodMat = CreateUnlitMat(particleShader, _softDustTex, new Color(0.24f, 0.16f, 0.10f, 0.95f), additive: false, doubleSided: false);
            _sparkMat = CreateUnlitMat(particleShader, _sparkStreakTex, new Color(1.0f, 0.84f, 0.34f, 1.0f), additive: true, doubleSided: false);
            _metalSmokeMat = CreateUnlitMat(particleShader, smkTex, new Color(0.28f, 0.27f, 0.26f, 0.62f), additive: false, doubleSided: false);
            _envDustMat = CreateUnlitMat(particleShader, smkTex, new Color(0.70f, 0.68f, 0.63f, 0.72f), additive: false, doubleSided: false);
            _envChipMat = CreateUnlitMat(particleShader, _softDustTex, new Color(0.36f, 0.33f, 0.29f, 0.95f), additive: false, doubleSided: false);

            int mCount = Mathf.Clamp(profile.muzzleSlotPoolSize, 2, 16);
            _muzzleSlots = new MuzzleSlot[mCount];
            for (int i = 0; i < mCount; i++)
            {
                var root = new GameObject($"MuzzleBlast_{i}");
                root.transform.SetParent(transform, false);

                // 1) Camera-facing incandescent core billboard
                var coreGo = new GameObject("CoreBillboard");
                coreGo.transform.SetParent(root.transform, false);
                coreGo.AddComponent<MeshFilter>().sharedMesh = _quadMesh;
                var coreMr = coreGo.AddComponent<MeshRenderer>();
                coreMr.sharedMaterial = _muzzleCoreMat;
                coreMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                coreMr.receiveShadows = false;

                // 2) Axial forward flame cone (crossed X/Y planes along barrel +Z!)
                var axialGo = new GameObject("AxialFlameJet");
                axialGo.transform.SetParent(root.transform, false);
                axialGo.AddComponent<MeshFilter>().sharedMesh = _axialCrossMesh;
                var axialMr = axialGo.AddComponent<MeshRenderer>();
                axialMr.sharedMaterial = _muzzleJetMat;
                axialMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                axialMr.receiveShadows = false;

                // 3) Bilateral muzzle-brake pressure flare jets (visible dramatically from rear TP & gunner!)
                var sideGo = new GameObject("SideBlastJets");
                sideGo.transform.SetParent(root.transform, false);
                var leftJet = new GameObject("LeftJet");
                leftJet.transform.SetParent(sideGo.transform, false);
                leftJet.transform.localRotation = Quaternion.Euler(-12f, -72f, 14f);
                leftJet.AddComponent<MeshFilter>().sharedMesh = _axialCrossMesh;
                var ljMr = leftJet.AddComponent<MeshRenderer>();
                ljMr.sharedMaterial = _muzzleJetMat;
                ljMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                ljMr.receiveShadows = false;

                var rightJet = new GameObject("RightJet");
                rightJet.transform.SetParent(sideGo.transform, false);
                rightJet.transform.localRotation = Quaternion.Euler(-12f, 72f, -14f);
                rightJet.AddComponent<MeshFilter>().sharedMesh = _axialCrossMesh;
                var rjMr = rightJet.AddComponent<MeshRenderer>();
                rjMr.sharedMaterial = _muzzleJetMat;
                rjMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                rjMr.receiveShadows = false;

                // 4) Dynamic warm PointLight illuminating turret, hull, road & nearby ruins
                var lt = root.AddComponent<Light>();
                lt.type = LightType.Point;
                lt.color = profile.muzzleLightColor;
                lt.range = Mathf.Max(4f, profile.muzzleLightRangeM);
                lt.intensity = 0f;
                lt.shadows = LightShadows.None;
                lt.enabled = false;
                root.SetActive(false);

                _muzzleSlots[i] = new MuzzleSlot
                {
                    Root = root,
                    Transform = root.transform,
                    CoreBillboard = coreGo.transform,
                    AxialJetRoot = axialGo.transform,
                    SideJetRoot = sideGo.transform,
                    FlashLight = lt,
                    BaseScale = profile.muzzleFlashScale,
                    AxialLen = profile.muzzleAxialPlumeLengthM,
                    SideWidth = profile.muzzleSideJetWidthM
                };
            }

            int iCount = Mathf.Clamp(profile.impactSlotPoolSize, 4, 24);
            _impactFlashes = new ImpactFlashSlot[iCount];
            for (int i = 0; i < iCount; i++)
            {
                var go = new GameObject($"ImpactFlash_{i}");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _quadMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _impactFlashMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                go.SetActive(false);
                _impactFlashes[i] = new ImpactFlashSlot
                {
                    Root = go,
                    Transform = go.transform,
                    BaseScale = 2.0f
                };
            }

            // Flipbook-driven cinematic emitters (all strictly bounded inside MaxSharedPoolParticles = 240)
            _muzzleBlastFlipPs = CreateFlipbookEmitter("PS_MuzzleBlastFlip", _blastFlipMat, expTilesX, expTilesY, maxParticles: 16, startSize: 3.1f, startSpeed: 3.4f, life: 0.28f, gravity: -0.02f, coneAngle: 14f, sizeGrowEnd: 1.45f, stretch: false);
            _firingSmokePs = CreateFlipbookEmitter("PS_FiringSmoke", _smokeFlipMat, smkTilesX, smkTilesY, maxParticles: 40, startSize: 1.45f, startSpeed: 8.8f, life: 1.65f, gravity: -0.09f, coneAngle: 26f, sizeGrowEnd: 2.95f, stretch: false);
            _muzzleShockDustPs = CreateFlipbookEmitter("PS_MuzzleShockDust", _shockDustMat, smkTilesX, smkTilesY, maxParticles: 36, startSize: 1.85f, startSpeed: 7.2f, life: 1.45f, gravity: 0.04f, coneAngle: 82f, sizeGrowEnd: 2.40f, stretch: false);
            _muzzleEmberPs = CreateFlipbookEmitter("PS_MuzzleEmbers", _sparkMat, 1, 1, maxParticles: 24, startSize: 0.16f, startSpeed: 22.0f, life: 0.34f, gravity: 0.85f, coneAngle: 24f, sizeGrowEnd: 0.3f, stretch: true);

            _groundDustPs = CreateFlipbookEmitter("PS_GroundDust", _dirtPlumeMat, smkTilesX, smkTilesY, maxParticles: 42, startSize: 2.2f, startSpeed: 7.5f, life: 1.85f, gravity: 0.12f, coneAngle: 32f, sizeGrowEnd: 2.55f, stretch: false);
            _groundClodPs = CreateFlipbookEmitter("PS_GroundClods", _dirtClodMat, 1, 1, maxParticles: 24, startSize: 0.24f, startSpeed: 11.5f, life: 0.95f, gravity: 1.45f, coneAngle: 40f, sizeGrowEnd: 0.8f, stretch: false);

            _metalSparkPs = CreateFlipbookEmitter("PS_MetalSparks", _sparkMat, 1, 1, maxParticles: 36, startSize: 0.20f, startSpeed: 18.0f, life: 0.42f, gravity: 1.05f, coneAngle: 56f, sizeGrowEnd: 0.25f, stretch: true);
            _metalSmokePs = CreateFlipbookEmitter("PS_MetalSmoke", _metalSmokeMat, smkTilesX, smkTilesY, maxParticles: 16, startSize: 1.6f, startSpeed: 3.4f, life: 1.35f, gravity: -0.07f, coneAngle: 35f, sizeGrowEnd: 2.15f, stretch: false);

            _envImpactPs = CreateFlipbookEmitter("PS_EnvImpact", _envDustMat, smkTilesX, smkTilesY, maxParticles: 28, startSize: 1.75f, startSpeed: 6.2f, life: 1.35f, gravity: 0.14f, coneAngle: 44f, sizeGrowEnd: 2.3f, stretch: false);
            _envChipPs = CreateFlipbookEmitter("PS_EnvChips", _envChipMat, 1, 1, maxParticles: 18, startSize: 0.20f, startSpeed: 10.0f, life: 0.85f, gravity: 1.55f, coneAngle: 48f, sizeGrowEnd: 0.7f, stretch: false);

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
            slot.Forward = fwd;
            slot.Transform.SetPositionAndRotation(worldPos, Quaternion.LookRotation(fwd, Vector3.up));
            slot.BaseScale = profile.muzzleFlashScale;
            slot.AxialLen = profile.muzzleAxialPlumeLengthM;
            slot.SideWidth = profile.muzzleSideJetWidthM;
            slot.DurationSec = Mathf.Max(0.05f, profile.muzzleFlashDurationSec);
            slot.RemainingSec = slot.DurationSec;
            slot.PeakIntensity = fullLod ? profile.muzzleLightIntensity : profile.muzzleLightIntensity * 0.45f;

            Camera cam = Camera.main;
            if (slot.CoreBillboard != null)
            {
                slot.CoreBillboard.rotation = cam != null ? Quaternion.LookRotation(cam.transform.forward, cam.transform.up) : Quaternion.LookRotation(fwd, Vector3.up);
                slot.CoreBillboard.localScale = Vector3.one * slot.BaseScale;
            }
            if (slot.AxialJetRoot != null)
            {
                slot.AxialJetRoot.localScale = new Vector3(1.55f, 1.55f, slot.AxialLen);
            }
            if (slot.SideJetRoot != null)
            {
                slot.SideJetRoot.localScale = new Vector3(slot.SideWidth * 0.55f, 1.15f, 1.15f);
            }

            slot.Root.SetActive(true);
            if (slot.FlashLight != null)
            {
                slot.FlashLight.range = Mathf.Max(4f, profile.muzzleLightRangeM);
                slot.FlashLight.enabled = slot.PeakIntensity > 0.05f;
                slot.FlashLight.intensity = slot.PeakIntensity;
            }

            // 1) Turbulent animated orange fireball burst right at muzzle exit
            EmitBurstBounded(_muzzleBlastFlipPs, worldPos + fwd * 0.70f, fwd, fullLod ? 2 : 1, sizeOverride: 3.1f);
            // 2) Billowing warm-grey propellant smoke drifting upward & slightly away
            EmitBurstBounded(_firingSmokePs, worldPos + fwd * 0.55f, (fwd + Vector3.up * 0.22f).normalized, fullLod ? profile.firingSmokeBurst : Mathf.Max(3, profile.firingSmokeBurst / 2));
            // 3) High-velocity glowing ember streaks
            if (fullLod) EmitBurstBounded(_muzzleEmberPs, worldPos + fwd * 0.4f, fwd, profile.muzzleEmberBurst);
            // 4) Ground overpressure shockwave dust ring right below barrel mouth!
            if (profile.enableGroundShockwaveDust && fullLod)
            {
                if (Physics.Raycast(worldPos + Vector3.up * 0.4f, Vector3.down, out RaycastHit gHit, 6.5f, (1 << 8) | (1 << 9), QueryTriggerInteraction.Ignore))
                {
                    EmitShockwaveRing(_muzzleShockDustPs, gHit.point + Vector3.up * 0.22f, fwd, profile.muzzleShockDustBurst);
                }
            }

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

            // Flash billboard
            if (visualKind == CombatImpactVisualKind.Metal || fullLod)
            {
                int idx = _impactFlashCursor;
                _impactFlashCursor = (_impactFlashCursor + 1) % _impactFlashes.Length;
                ref ImpactFlashSlot slot = ref _impactFlashes[idx];
                if (slot.RemainingSec > 0f) PoolExhaustedCount++;
                slot.Transform.position = worldPos + nrm * 0.12f;
                Camera cam = Camera.main;
                if (cam != null) slot.Transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
                slot.BaseScale = visualKind == CombatImpactVisualKind.Metal ? 2.45f : 1.55f;
                slot.Transform.localScale = Vector3.one * slot.BaseScale;
                slot.DurationSec = visualKind == CombatImpactVisualKind.Metal ? 0.13f : 0.10f;
                slot.RemainingSec = slot.DurationSec;
                slot.Root.SetActive(true);
            }

            switch (visualKind)
            {
                case CombatImpactVisualKind.Ground:
                    EmitBurstBounded(_groundDustPs, worldPos + Vector3.up * 0.25f, Vector3.up, fullLod ? profile.groundDustBurst : Mathf.Max(4, profile.groundDustBurst / 2));
                    if (fullLod) EmitBurstBounded(_groundClodPs, worldPos + Vector3.up * 0.18f, Vector3.up, 10);
                    EmitBurstBounded(_muzzleBlastFlipPs, worldPos + Vector3.up * 0.35f, Vector3.up, 1, sizeOverride: 2.2f);
                    break;
                case CombatImpactVisualKind.Metal:
                    EmitBurstBounded(_metalSparkPs, worldPos + nrm * 0.10f, nrm, fullLod ? profile.metalSparkBurst : Mathf.Max(6, profile.metalSparkBurst / 2));
                    EmitBurstBounded(_muzzleBlastFlipPs, worldPos + nrm * 0.20f, nrm, fullLod ? 2 : 1, sizeOverride: 2.65f);
                    EmitBurstBounded(_metalSmokePs, worldPos + nrm * 0.25f, (nrm + Vector3.up * 0.45f).normalized, fullLod ? 6 : 3);
                    break;
                case CombatImpactVisualKind.Environment:
                    EmitBurstBounded(_envImpactPs, worldPos + nrm * 0.18f, nrm, fullLod ? profile.envImpactBurst : Mathf.Max(4, profile.envImpactBurst / 2));
                    if (fullLod) EmitBurstBounded(_envChipPs, worldPos + nrm * 0.12f, nrm, 9);
                    EmitBurstBounded(_muzzleBlastFlipPs, worldPos + nrm * 0.18f, nrm, 1, sizeOverride: 1.9f);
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

        private void EmitBurstBounded(ParticleSystem ps, Vector3 pos, Vector3 dir, int requestedCount, float sizeOverride = 0f)
        {
            if (ps == null || requestedCount <= 0) return;
            int emitCount = ComputeAllowedEmitCount(requestedCount);
            if (emitCount <= 0) return;

            ps.transform.position = pos;
            ps.transform.rotation = Quaternion.LookRotation(dir.sqrMagnitude > 0.0001f ? dir : Vector3.up);
            if (sizeOverride > 0.01f)
            {
                var ep = new ParticleSystem.EmitParams { position = pos, startSize = sizeOverride, applyShapeToPosition = true };
                ps.Emit(ep, emitCount);
            }
            else
            {
                ps.Emit(emitCount);
            }
        }

        private void EmitShockwaveRing(ParticleSystem ps, Vector3 groundPos, Vector3 barrelFwd, int requestedCount)
        {
            if (ps == null || requestedCount <= 0) return;
            int allow = ComputeAllowedEmitCount(requestedCount);
            if (allow <= 0) return;
            Vector3 flatFwd = new Vector3(barrelFwd.x, 0f, barrelFwd.z);
            if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
            flatFwd.Normalize();

            for (int i = 0; i < allow; i++)
            {
                float frac = (float)i / allow;
                float angle = (frac - 0.5f) * Mathf.PI * 1.45f; // fan out forward & both flanks around muzzle blast
                Vector3 dir = Quaternion.AngleAxis(angle * Mathf.Rad2Deg, Vector3.up) * flatFwd;
                float speed = UnityEngine.Random.Range(4.8f, 9.2f);
                var ep = new ParticleSystem.EmitParams
                {
                    position = groundPos + dir * UnityEngine.Random.Range(0.4f, 1.4f),
                    velocity = dir * speed + Vector3.up * UnityEngine.Random.Range(0.4f, 1.6f),
                    startSize = UnityEngine.Random.Range(1.5f, 2.5f),
                    startLifetime = UnityEngine.Random.Range(0.85f, 1.45f),
                };
                ps.Emit(ep, 1);
            }
        }

        private int ComputeAllowedEmitCount(int requestedCount)
        {
            int globalCap = budgetCoordinator != null ? budgetCoordinator.MaxActiveParticles : VehicleAudioBudgetCoordinator.DefaultMaxActiveParticles;
            int currentGlobal = budgetCoordinator != null ? budgetCoordinator.ActiveParticleCount : ActiveParticleCount;
            int poolRoom = Mathf.Max(0, MaxSharedPoolParticles - ActiveParticleCount);
            int globalRoom = Mathf.Max(0, globalCap - currentGlobal);
            int emitCount = Mathf.Min(requestedCount, Mathf.Min(poolRoom, globalRoom));
            if (emitCount <= 0) PoolExhaustedCount++;
            return emitCount;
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
                float t = Mathf.Clamp01(s.RemainingSec / s.DurationSec); // 1 -> 0
                float flashCurve = Mathf.Pow(t, 0.72f);
                float lightCurve = t * t * t;
                if (s.CoreBillboard != null)
                {
                    s.CoreBillboard.rotation = billRot;
                    s.CoreBillboard.localScale = Vector3.one * (s.BaseScale * Mathf.Lerp(0.35f, 1.18f, flashCurve));
                }
                if (s.AxialJetRoot != null)
                {
                    float w = Mathf.Lerp(0.35f, 1.65f, flashCurve);
                    s.AxialJetRoot.localScale = new Vector3(w, w, s.AxialLen * Mathf.Lerp(0.28f, 1.15f, t));
                }
                if (s.SideJetRoot != null)
                {
                    float sw = s.SideWidth * 0.55f * Mathf.Lerp(0.25f, 1.18f, flashCurve);
                    float sy = Mathf.Lerp(0.25f, 1.25f, t);
                    s.SideJetRoot.localScale = new Vector3(sw, sy, sy);
                }
                if (s.FlashLight != null && s.FlashLight.enabled) s.FlashLight.intensity = s.PeakIntensity * lightCurve;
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
                s.Transform.localScale = Vector3.one * (s.BaseScale * Mathf.Lerp(0.28f, 1.15f, t));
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
            StopClearPs(_muzzleBlastFlipPs);
            StopClearPs(_firingSmokePs);
            StopClearPs(_muzzleShockDustPs);
            StopClearPs(_muzzleEmberPs);
            StopClearPs(_groundDustPs);
            StopClearPs(_groundClodPs);
            StopClearPs(_metalSparkPs);
            StopClearPs(_metalSmokePs);
            StopClearPs(_envImpactPs);
            StopClearPs(_envChipPs);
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
            if (_muzzleBlastFlipPs != null) c += _muzzleBlastFlipPs.particleCount;
            if (_firingSmokePs != null) c += _firingSmokePs.particleCount;
            if (_muzzleShockDustPs != null) c += _muzzleShockDustPs.particleCount;
            if (_muzzleEmberPs != null) c += _muzzleEmberPs.particleCount;
            if (_groundDustPs != null) c += _groundDustPs.particleCount;
            if (_groundClodPs != null) c += _groundClodPs.particleCount;
            if (_metalSparkPs != null) c += _metalSparkPs.particleCount;
            if (_metalSmokePs != null) c += _metalSmokePs.particleCount;
            if (_envImpactPs != null) c += _envImpactPs.particleCount;
            if (_envChipPs != null) c += _envChipPs.particleCount;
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

        private ParticleSystem CreateFlipbookEmitter(
            string name,
            Material mat,
            int tilesX,
            int tilesY,
            int maxParticles,
            float startSize,
            float startSpeed,
            float life,
            float gravity,
            float coneAngle,
            float sizeGrowEnd,
            bool stretch)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.72f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(startSpeed * 0.50f, startSpeed);
            main.startSize = new ParticleSystem.MinMaxCurve(startSize * 0.70f, startSize);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, stretch ? 0f : Mathf.PI * 2f);
            main.gravityModifier = gravity;
            var em = ps.emission;
            em.enabled = false;
            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = coneAngle;
            sh.radius = 0.16f;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.75f, 1f, sizeGrowEnd));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.88f, 0.86f, 0.84f), 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.80f, 0.35f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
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
            rend.renderMode = stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            if (stretch)
            {
                rend.velocityScale = 0.065f;
                rend.lengthScale = 2.4f;
            }
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
            return ps;
        }

        private static Material CreateUnlitMat(Shader shader, Texture2D tex, Color tint, bool additive, bool doubleSided)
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
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", doubleSided ? 0f : 2f);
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
            var mesh = new Mesh { name = "IF014_Quad" };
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

        /// <summary>Crossed longitudinal flame plume along +Z (0..1) so muzzle blast reads volumetrically from every camera angle.</summary>
        private static Mesh BuildAxialCrossedPlumeMesh()
        {
            var mesh = new Mesh { name = "IF014_AxialPlume" };
            mesh.vertices = new[]
            {
                // Horizontal plane
                new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f), new Vector3(0.5f, 0f, 1f), new Vector3(-0.5f, 0f, 1f),
                // Vertical plane
                new Vector3(0f, -0.5f, 0f), new Vector3(0f, 0.5f, 0f), new Vector3(0f, 0.5f, 1f), new Vector3(0f, -0.5f, 1f),
                // Diagonal 45 plane
                new Vector3(-0.35f, -0.35f, 0f), new Vector3(0.35f, 0.35f, 0f), new Vector3(0.35f, 0.35f, 1f), new Vector3(-0.35f, -0.35f, 1f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
            };
            mesh.triangles = new[]
            {
                0, 2, 1, 0, 3, 2,
                4, 6, 5, 4, 7, 6,
                8, 10, 9, 8, 11, 10,
            };
            mesh.RecalculateNormals();
            return mesh;
        }

        private static Texture2D BuildMultiLobeFlashTexture(int size)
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
                    float r = Mathf.Sqrt(fx * fx + fy * fy);
                    float ang = Mathf.Atan2(fy, fx);
                    // Organic asymmetric ragged star spikes + bright hot core
                    float lobes = 0.72f
                        + 0.22f * Mathf.Cos(ang * 5f + 0.4f)
                        + 0.16f * Mathf.Sin(ang * 9f - 0.8f)
                        + 0.10f * Mathf.Cos(ang * 14f);
                    float rayMask = Mathf.Clamp01(1f - r / Mathf.Max(0.25f, lobes));
                    float core = Mathf.Clamp01(1f - r * 2.2f);
                    float intensity = Mathf.Clamp01(core * core * 1.4f + Mathf.Pow(rayMask, 2.2f) * 0.92f);
                    // Color temperature shift: white-hot core -> golden yellow -> fiery deep orange tips
                    float temp = Mathf.Clamp01(core * 1.35f + rayMask * 0.35f);
                    byte cr = 255;
                    byte cg = (byte)Mathf.RoundToInt(Mathf.Lerp(118f, 250f, temp));
                    byte cb = (byte)Mathf.RoundToInt(Mathf.Lerp(28f, 215f, core * core));
                    byte ca = (byte)Mathf.RoundToInt(intensity * 255f);
                    cols[y * size + x] = new Color32(cr, cg, cb, ca);
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildFlameJetTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var cols = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (y / (float)(h - 1)) * 2f - 1f; // -1..1 across plume width
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1); // 0 = muzzle mouth, 1 = tip
                    float spread = Mathf.Lerp(0.18f, 0.92f, Mathf.Pow(u, 0.55f));
                    float edgeNoise = 0.86f + 0.14f * Mathf.Sin(u * 26f + v * 9f);
                    float radial = Mathf.Clamp01(1f - Mathf.Abs(v) / (spread * edgeNoise));
                    float axial = Mathf.Clamp01(Mathf.Pow(u, 0.18f) * Mathf.Pow(1f - u, 1.45f) * 2.2f);
                    float intensity = Mathf.Clamp01(Mathf.Pow(radial, 1.8f) * axial);
                    float hotCore = Mathf.Clamp01((1f - u * 1.4f) * (1f - Mathf.Abs(v) * 2.4f));
                    byte cr = 255;
                    byte cg = (byte)Mathf.RoundToInt(Mathf.Lerp(105f, 248f, Mathf.Clamp01(hotCore + intensity * 0.45f)));
                    byte cb = (byte)Mathf.RoundToInt(Mathf.Lerp(22f, 210f, hotCore * hotCore));
                    byte ca = (byte)Mathf.RoundToInt(intensity * 255f);
                    cols[y * w + x] = new Color32(cr, cg, cb, ca);
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildSoftSmokePuffTexture(int size)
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
                    float d = Mathf.Sqrt(fx * fx + fy * fy);
                    float n = 0.85f + 0.15f * Mathf.Sin(fx * 7f) * Mathf.Cos(fy * 6.5f);
                    float a = Mathf.Clamp01(1f - d / n);
                    byte ab = (byte)Mathf.RoundToInt(a * a * 255f);
                    cols[y * size + x] = new Color32(255, 255, 255, ab);
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false, true);
            return tex;
        }

        private static Texture2D BuildSparkStreakTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var cols = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (y / (float)(h - 1)) * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x / (float)(w - 1)) * 2f - 1f;
                    float a = Mathf.Clamp01(1f - u * u) * Mathf.Clamp01(1f - v * v);
                    cols[y * w + x] = new Color32(255, 240, 190, (byte)Mathf.RoundToInt(a * a * 255f));
                }
            }
            tex.SetPixels32(cols);
            tex.Apply(false, true);
            return tex;
        }

        private void OnDestroy()
        {
            if (budgetCoordinator != null) budgetCoordinator.UnregisterCombatVfxPool(this);
            if (_muzzleCoreMat != null) Destroy(_muzzleCoreMat);
            if (_muzzleJetMat != null) Destroy(_muzzleJetMat);
            if (_impactFlashMat != null) Destroy(_impactFlashMat);
            if (_blastFlipMat != null) Destroy(_blastFlipMat);
            if (_smokeFlipMat != null) Destroy(_smokeFlipMat);
            if (_shockDustMat != null) Destroy(_shockDustMat);
            if (_dirtPlumeMat != null) Destroy(_dirtPlumeMat);
            if (_dirtClodMat != null) Destroy(_dirtClodMat);
            if (_sparkMat != null) Destroy(_sparkMat);
            if (_metalSmokeMat != null) Destroy(_metalSmokeMat);
            if (_envDustMat != null) Destroy(_envDustMat);
            if (_envChipMat != null) Destroy(_envChipMat);
            if (_coreFlashTex != null) Destroy(_coreFlashTex);
            if (_plumeJetTex != null) Destroy(_plumeJetTex);
            if (_softDustTex != null) Destroy(_softDustTex);
            if (_sparkStreakTex != null) Destroy(_sparkStreakTex);
            if (_quadMesh != null) Destroy(_quadMesh);
            if (_axialCrossMesh != null) Destroy(_axialCrossMesh);
        }
    }
}
