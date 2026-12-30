using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Reusable, strictly read-only presentation rig consuming interpolated TrackedVehicleAimStateSnapshot
    /// (IF-008). Drives hull pitch/roll, turret yaw, barrel elevation, 12 road-wheel suspension offsets and
    /// spins, idlers, sprockets, return rollers, independent left/right track UV scrolling, and subtle
    /// peer identification strips.
    ///
    /// - Zero simulation/physics mutations; zero Animator competition.
    /// - Zero shared mutable animation state across vehicle instances.
    /// - Zero per-frame heap allocations.
    /// - Supports both per-vehicle cloned Materials (SRP Batcher friendly) and MaterialPropertyBlock
    ///   so rendering cost can be benchmarked directly.
    /// - Cleans up all runtime-created materials in OnDestroy().
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrackedVehicleVisualRig : MonoBehaviour
    {
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
        private static readonly int MetallicGlossMapId = Shader.PropertyToID("_MetallicGlossMap");
        private static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BumpMapStId = Shader.PropertyToID("_BumpMap_ST");
        private static readonly int MetallicGlossMapStId = Shader.PropertyToID("_MetallicGlossMap_ST");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Header("Profile & Articulation Pivots")]
        [SerializeField] private TrackedVehicleVisualProfile visualProfile;
        [SerializeField] private Transform visualHull;
        [SerializeField] private Transform modelOffset;
        [SerializeField] private Transform turretPivot;
        [SerializeField] private Transform barrelPivot;
        [SerializeField] private Transform muzzlePoint;
        [SerializeField] private LODGroup lodGroup;

        [Header("Wheels (0..5 Left front->rear, 6..11 Right front->rear)")]
        [SerializeField] private Transform[] roadWheels = new Transform[TrackedVehicleProfile.TotalWheelCount];
        [SerializeField] private Transform idlerL;
        [SerializeField] private Transform idlerR;
        [SerializeField] private Transform sprocketL;
        [SerializeField] private Transform sprocketR;
        [SerializeField] private Transform[] returnRollersL = new Transform[3];
        [SerializeField] private Transform[] returnRollersR = new Transform[3];

        [Header("Tracks & Subtle Peer Identification Renderers")]
        [SerializeField] private Renderer[] leftTrackRenderers;
        [SerializeField] private Renderer[] rightTrackRenderers;
        [SerializeField] private Renderer[] peerAccentRenderers;

        // Per-instance runtime state (strictly non-static, zero sharing across vehicles).
        private Vector3[] _roadWheelBasePos;
        private float[] _roadWheelSpinDeg;
        private float _idlerSpinDegL;
        private float _idlerSpinDegR;
        private float _sprocketSpinDegL;
        private float _sprocketSpinDegR;
        private float[] _returnSpinDegL;
        private float[] _returnSpinDegR;
        private float _trackOffsetVL;
        private float _trackOffsetVR;
        private bool _initialized;
        private PeerTintStrategy _activeStrategy;
        private Color _currentAccentColor;
        private bool _hasAccentColor;

        private Material[] _runtimeLeftTrackMats;
        private Material[] _runtimeRightTrackMats;
        private Material[] _runtimePeerAccentMats;
        private MaterialPropertyBlock _mpbLeft;
        private MaterialPropertyBlock _mpbRight;
        private MaterialPropertyBlock _mpbPeer;
        private Vector3 _barrelBaseLocalPos;
        private bool _hasBarrelBaseLocalPos;
        private float _recoilDistM;
        private float _recoilKickInSec = 0.055f;
        private float _recoilRecoverSec = 0.42f;
        private float _recoilElapsed = -1f;
        public float CurrentBarrelRecoilOffsetM { get; private set; }

        public void TriggerBarrelRecoil(float distanceM = 0.34f, float kickInSec = 0.055f, float recoverSec = 0.42f)
        {
            if (barrelPivot == null) return;
            if (!_hasBarrelBaseLocalPos)
            {
                _barrelBaseLocalPos = barrelPivot.localPosition;
                _hasBarrelBaseLocalPos = true;
            }
            _recoilDistM = Mathf.Clamp(distanceM, 0f, 0.85f);
            _recoilKickInSec = Mathf.Max(0.01f, kickInSec);
            _recoilRecoverSec = Mathf.Max(0.05f, recoverSec);
            _recoilElapsed = 0f;
        }

        public void ResetBarrelRecoil()
        {
            _recoilElapsed = -1f;
            CurrentBarrelRecoilOffsetM = 0f;
            if (barrelPivot != null && _hasBarrelBaseLocalPos)
            {
                barrelPivot.localPosition = _barrelBaseLocalPos;
            }
        }

        public TrackedVehicleVisualProfile VisualProfile => visualProfile;
        public Transform VisualHull => visualHull;
        public Transform ModelOffset => modelOffset;
        public Transform TurretPivot => turretPivot;
        public Transform BarrelPivot => barrelPivot;
        public Transform MuzzlePoint => muzzlePoint;
        public LODGroup LodGroup => lodGroup;
        public Transform[] RoadWheels => roadWheels;
        public Renderer[] LeftTrackRenderers => leftTrackRenderers;
        public Renderer[] RightTrackRenderers => rightTrackRenderers;
        public Renderer[] PeerAccentRenderers => peerAccentRenderers;
        public float LeftTrackUvOffset => _trackOffsetVL;
        public float RightTrackUvOffset => _trackOffsetVR;
        public PeerTintStrategy ActivePeerTintStrategy => _activeStrategy;
        public int RuntimeMaterialInstanceCount =>
            (_runtimeLeftTrackMats != null ? _runtimeLeftTrackMats.Length : 0) +
            (_runtimeRightTrackMats != null ? _runtimeRightTrackMats.Length : 0) +
            (_runtimePeerAccentMats != null ? _runtimePeerAccentMats.Length : 0);

        public float GetRoadWheelSpinDeg(int index) =>
            _roadWheelSpinDeg != null && index >= 0 && index < _roadWheelSpinDeg.Length ? _roadWheelSpinDeg[index] : 0f;

        public float GetIdlerSpinDeg(bool isLeft) => isLeft ? _idlerSpinDegL : _idlerSpinDegR;
        public float GetSprocketSpinDeg(bool isLeft) => isLeft ? _sprocketSpinDegL : _sprocketSpinDegR;

        public void ConfigureReferences(
            TrackedVehicleVisualProfile profile,
            Transform hull,
            Transform turret,
            Transform barrel,
            Transform muzzle,
            LODGroup group,
            Transform[] twelveRoadWheels,
            Transform leftIdler,
            Transform rightIdler,
            Transform leftSprocket,
            Transform rightSprocket,
            Transform[] leftReturns,
            Transform[] rightReturns,
            Renderer[] leftTracks,
            Renderer[] rightTracks,
            Renderer[] accentStrips,
            Transform modelOffsetRoot = null)
        {
            visualProfile = profile;
            visualHull = hull;
            modelOffset = modelOffsetRoot;
            turretPivot = turret;
            barrelPivot = barrel;
            muzzlePoint = muzzle;
            lodGroup = group;
            roadWheels = twelveRoadWheels;
            idlerL = leftIdler;
            idlerR = rightIdler;
            sprocketL = leftSprocket;
            sprocketR = rightSprocket;
            returnRollersL = leftReturns;
            returnRollersR = rightReturns;
            leftTrackRenderers = leftTracks;
            rightTrackRenderers = rightTracks;
            peerAccentRenderers = accentStrips;
            CleanupRuntimeMaterials();
            _initialized = false;
        }

        public void SetStrategyOverride(PeerTintStrategy strategy)
        {
            if (_initialized && _activeStrategy == strategy) return;
            CleanupRuntimeMaterials();
            _initialized = false;
            InitializeInternal(strategy);
            if (_hasAccentColor) SetPeerAccentColor(_currentAccentColor);
        }

        public void Initialize()
        {
            if (_initialized) return;
            PeerTintStrategy strat = visualProfile != null ? visualProfile.peerTintStrategy : PeerTintStrategy.ClonedMaterial;
            InitializeInternal(strat);
        }

        private void Awake()
        {
            Initialize();
        }

        private void InitializeInternal(PeerTintStrategy strategy)
        {
            _activeStrategy = strategy;
            _roadWheelBasePos = new Vector3[TrackedVehicleProfile.TotalWheelCount];
            _roadWheelSpinDeg = new float[TrackedVehicleProfile.TotalWheelCount];
            _returnSpinDegL = new float[returnRollersL != null ? returnRollersL.Length : 0];
            _returnSpinDegR = new float[returnRollersR != null ? returnRollersR.Length : 0];

            if (roadWheels != null)
            {
                for (int i = 0; i < roadWheels.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    if (roadWheels[i] != null) _roadWheelBasePos[i] = roadWheels[i].localPosition;
                }
            }

            if (strategy == PeerTintStrategy.ClonedMaterial)
            {
                _runtimeLeftTrackMats = CloneTrackMaterialSet(leftTrackRenderers, "TrackL_Inst");
                _runtimeRightTrackMats = CloneTrackMaterialSet(rightTrackRenderers, "TrackR_Inst");
                _runtimePeerAccentMats = CloneTrackMaterialSet(peerAccentRenderers, "PeerAccent_Inst");
            }
            else
            {
                _mpbLeft = new MaterialPropertyBlock();
                _mpbRight = new MaterialPropertyBlock();
                _mpbPeer = new MaterialPropertyBlock();
            }

            _initialized = true;
            ApplyModelGroundOffset();
            if (!_hasAccentColor && visualProfile != null)
            {
                SetPeerAccentColor(visualProfile.defaultAccentColor);
            }
        }

        private void ApplyModelGroundOffset()
        {
            if (modelOffset != null && visualProfile != null)
            {
                Vector3 lp = modelOffset.localPosition;
                modelOffset.localPosition = new Vector3(lp.x, visualProfile.VisualModelOffsetY, lp.z);
            }
        }

        public void SetPeerAccentColor(Color color)
        {
            if (!_initialized) Initialize();
            _currentAccentColor = color;
            _hasAccentColor = true;
            if (peerAccentRenderers == null || peerAccentRenderers.Length == 0) return;

            if (_activeStrategy == PeerTintStrategy.ClonedMaterial && _runtimePeerAccentMats != null)
            {
                for (int i = 0; i < _runtimePeerAccentMats.Length; i++)
                {
                    Material m = _runtimePeerAccentMats[i];
                    if (m != null) m.SetColor(BaseColorId, color);
                }
            }
            else
            {
                if (_mpbPeer == null) _mpbPeer = new MaterialPropertyBlock();
                for (int i = 0; i < peerAccentRenderers.Length; i++)
                {
                    Renderer r = peerAccentRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(_mpbPeer);
                    _mpbPeer.SetColor(BaseColorId, color);
                    r.SetPropertyBlock(_mpbPeer);
                }
            }
        }

        public void ResetAnimationState()
        {
            if (!_initialized) Initialize();
            for (int i = 0; i < _roadWheelSpinDeg.Length; i++) _roadWheelSpinDeg[i] = 0f;
            _idlerSpinDegL = 0f;
            _idlerSpinDegR = 0f;
            _sprocketSpinDegL = 0f;
            _sprocketSpinDegR = 0f;
            if (_returnSpinDegL != null) for (int i = 0; i < _returnSpinDegL.Length; i++) _returnSpinDegL[i] = 0f;
            if (_returnSpinDegR != null) for (int i = 0; i < _returnSpinDegR.Length; i++) _returnSpinDegR[i] = 0f;
            _trackOffsetVL = 0f;
            _trackOffsetVR = 0f;
            ApplyTrackUvOffsets();
        }

        public void ApplyState(in TrackedVehicleAimStateSnapshot s, float dt, bool immediate = false)
        {
            if (!_initialized) Initialize();
            if (immediate) ResetAnimationState();

            if (visualHull != null)
            {
                visualHull.localRotation = Quaternion.Euler(s.PitchDegrees, 0f, s.RollDegrees);
            }
            ApplyModelGroundOffset();
            if (turretPivot != null)
            {
                turretPivot.localRotation = Quaternion.Euler(0f, s.Turret.TurretYawLocalDeg, 0f);
            }
            if (barrelPivot != null)
            {
                if (!_hasBarrelBaseLocalPos)
                {
                    _barrelBaseLocalPos = barrelPivot.localPosition;
                    _hasBarrelBaseLocalPos = true;
                }
                barrelPivot.localRotation = Quaternion.Euler(-s.Turret.BarrelPitchLocalDeg, 0f, 0f);
                if (_recoilElapsed >= 0f)
                {
                    float stepR = immediate || float.IsNaN(dt) || dt < 0f ? 0f : dt;
                    _recoilElapsed += stepR;
                    if (_recoilElapsed < _recoilKickInSec)
                    {
                        float t = Mathf.Clamp01(_recoilElapsed / _recoilKickInSec);
                        CurrentBarrelRecoilOffsetM = _recoilDistM * t;
                    }
                    else if (_recoilElapsed < _recoilKickInSec + _recoilRecoverSec)
                    {
                        float t = Mathf.Clamp01((_recoilElapsed - _recoilKickInSec) / _recoilRecoverSec);
                        CurrentBarrelRecoilOffsetM = _recoilDistM * (1f - t) * (1f - t);
                    }
                    else
                    {
                        _recoilElapsed = -1f;
                        CurrentBarrelRecoilOffsetM = 0f;
                    }
                    barrelPivot.localPosition = _barrelBaseLocalPos + new Vector3(0f, 0f, -CurrentBarrelRecoilOffsetM);
                }
            }

            float vLeft = s.Vehicle.LeftTrackSpeedMps;
            float vRight = s.Vehicle.RightTrackSpeedMps;
            float stepDt = immediate || float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f ? 0f : dt;

            float roadRadius = visualProfile != null ? Mathf.Max(0.05f, visualProfile.roadWheelRadiusM) : 0.427f;
            float idlerRadius = visualProfile != null ? Mathf.Max(0.05f, visualProfile.idlerRadiusM) : 0.3631f;
            float sprocketRadius = visualProfile != null ? Mathf.Max(0.05f, visualProfile.sprocketRadiusM) : 0.4439f;
            float returnRadius = visualProfile != null ? Mathf.Max(0.02f, visualProfile.returnRollerRadiusM) : 0.0978f;
            float spinSign = visualProfile != null ? visualProfile.wheelLocalSpinSign : 1f;
            float sag = visualProfile != null ? visualProfile.staticSagTargetM : 0.12f;
            float maxOff = visualProfile != null ? visualProfile.maxSuspensionOffsetM : 0.25f;
            float tileLen = visualProfile != null ? Mathf.Max(0.05f, visualProfile.trackTileLengthM) : 0.6739f;
            float uvSign = visualProfile != null ? visualProfile.trackUvScrollSign : 1f;

            // 12 road wheels (suspension offset + independent track-driven spin).
            if (roadWheels != null)
            {
                float dDegL = (vLeft / roadRadius) * stepDt * Mathf.Rad2Deg * spinSign;
                float dDegR = (vRight / roadRadius) * stepDt * Mathf.Rad2Deg * spinSign;
                for (int i = 0; i < roadWheels.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    Transform w = roadWheels[i];
                    if (w == null) continue;
                    float comp = s.Vehicle.Wheels.GetCompression(i);
                    float yOff = Mathf.Clamp(comp - sag, -maxOff, maxOff);
                    Vector3 basePos = _roadWheelBasePos[i];
                    w.localPosition = new Vector3(basePos.x, basePos.y + yOff, basePos.z);

                    bool isLeft = i < TrackedVehicleProfile.WheelsPerSideConstant;
                    _roadWheelSpinDeg[i] = Mathf.Repeat(_roadWheelSpinDeg[i] + (isLeft ? dDegL : dDegR), 360f);
                    w.localRotation = Quaternion.Euler(_roadWheelSpinDeg[i], 0f, 0f);
                }
            }

            // Idlers & sprockets (spin-only, fixed vertical mount).
            _idlerSpinDegL = Mathf.Repeat(_idlerSpinDegL + (vLeft / idlerRadius) * stepDt * Mathf.Rad2Deg * spinSign, 360f);
            _idlerSpinDegR = Mathf.Repeat(_idlerSpinDegR + (vRight / idlerRadius) * stepDt * Mathf.Rad2Deg * spinSign, 360f);
            if (idlerL != null) idlerL.localRotation = Quaternion.Euler(_idlerSpinDegL, 0f, 0f);
            if (idlerR != null) idlerR.localRotation = Quaternion.Euler(_idlerSpinDegR, 0f, 0f);

            _sprocketSpinDegL = Mathf.Repeat(_sprocketSpinDegL + (vLeft / sprocketRadius) * stepDt * Mathf.Rad2Deg * spinSign, 360f);
            _sprocketSpinDegR = Mathf.Repeat(_sprocketSpinDegR + (vRight / sprocketRadius) * stepDt * Mathf.Rad2Deg * spinSign, 360f);
            if (sprocketL != null) sprocketL.localRotation = Quaternion.Euler(_sprocketSpinDegL, 0f, 0f);
            if (sprocketR != null) sprocketR.localRotation = Quaternion.Euler(_sprocketSpinDegR, 0f, 0f);

            // Return rollers (spin-only; dropped on LOD2 cleanly).
            float retDegL = (vLeft / returnRadius) * stepDt * Mathf.Rad2Deg * spinSign;
            float retDegR = (vRight / returnRadius) * stepDt * Mathf.Rad2Deg * spinSign;
            if (returnRollersL != null)
            {
                for (int i = 0; i < returnRollersL.Length; i++)
                {
                    if (returnRollersL[i] == null) continue;
                    _returnSpinDegL[i] = Mathf.Repeat(_returnSpinDegL[i] + retDegL, 360f);
                    returnRollersL[i].localRotation = Quaternion.Euler(_returnSpinDegL[i], 0f, 0f);
                }
            }
            if (returnRollersR != null)
            {
                for (int i = 0; i < returnRollersR.Length; i++)
                {
                    if (returnRollersR[i] == null) continue;
                    _returnSpinDegR[i] = Mathf.Repeat(_returnSpinDegR[i] + retDegR, 360f);
                    returnRollersR[i].localRotation = Quaternion.Euler(_returnSpinDegR[i], 0f, 0f);
                }
            }

            // Independent left/right track UV scrolling (wrapped to [0, 1) to prevent long-soak precision drift).
            if (stepDt > 0f)
            {
                _trackOffsetVL = Mathf.Repeat(_trackOffsetVL + (vLeft * stepDt / tileLen) * uvSign, 1f);
                _trackOffsetVR = Mathf.Repeat(_trackOffsetVR + (vRight * stepDt / tileLen) * uvSign, 1f);
            }
            ApplyTrackUvOffsets();
        }

        private void ApplyTrackUvOffsets()
        {
            if (_activeStrategy == PeerTintStrategy.ClonedMaterial)
            {
                Vector2 offL = new Vector2(0f, _trackOffsetVL);
                Vector2 offR = new Vector2(0f, _trackOffsetVR);
                SetMaterialArrayOffset(_runtimeLeftTrackMats, offL);
                SetMaterialArrayOffset(_runtimeRightTrackMats, offR);
            }
            else
            {
                ApplyPropertyBlockOffset(leftTrackRenderers, _mpbLeft, _trackOffsetVL);
                ApplyPropertyBlockOffset(rightTrackRenderers, _mpbRight, _trackOffsetVR);
            }
        }

        private static void SetMaterialArrayOffset(Material[] mats, Vector2 offset)
        {
            if (mats == null) return;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                m.SetTextureOffset(BaseMapId, offset);
                m.SetTextureOffset(BumpMapId, offset);
                m.SetTextureOffset(MetallicGlossMapId, offset);
            }
        }

        private static void ApplyPropertyBlockOffset(Renderer[] renderers, MaterialPropertyBlock mpb, float vOffset)
        {
            if (renderers == null || mpb == null) return;
            Vector4 st = new Vector4(1f, 1f, 0f, vOffset);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(mpb);
                mpb.SetVector(BaseMapStId, st);
                mpb.SetVector(BumpMapStId, st);
                mpb.SetVector(MetallicGlossMapStId, st);
                r.SetPropertyBlock(mpb);
            }
        }

        private static Material[] CloneTrackMaterialSet(Renderer[] renderers, string suffix)
        {
            if (renderers == null || renderers.Length == 0) return null;
            // All LOD renderers on the same track side share ONE cloned material instance per vehicle.
            Material source = null;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].sharedMaterial != null)
                {
                    source = renderers[i].sharedMaterial;
                    break;
                }
            }
            if (source == null) return null;
            Material clone = new Material(source)
            {
                name = $"{source.name}_{suffix}",
                enableInstancing = source.enableInstancing
            };
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null) renderers[i].sharedMaterial = clone;
            }
            return new[] { clone };
        }

        public void CleanupRuntimeMaterials()
        {
            DestroyMaterialArray(ref _runtimeLeftTrackMats);
            DestroyMaterialArray(ref _runtimeRightTrackMats);
            DestroyMaterialArray(ref _runtimePeerAccentMats);
        }

        private static void DestroyMaterialArray(ref Material[] mats)
        {
            if (mats == null) return;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                if (Application.isPlaying) Destroy(mats[i]);
                else DestroyImmediate(mats[i]);
            }
            mats = null;
        }

        private void OnDestroy()
        {
            CleanupRuntimeMaterials();
        }
    }
}
