using System.Text;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    public enum TacticalAimHudStyle
    {
        TacticalCurvedA = 0,
        MinimalMilitaryB = 1,
        ImmersiveCircularC = 2,
        LegacyReference = 3,
        MinimalDynamic = 4
    }

    /// <summary>
    /// Original IronFrontier integrated curved tactical aiming HUD (IF-010 redesign).
    /// Supports three clean visual alternatives (A provisional default, B minimal military,
    /// C immersive circular) plus an optional dev-only LegacyReference toggle pointing back
    /// to TrackedAimHud for side-by-side comparison.
    ///
    /// Design principles:
    ///   - Zero external assets: procedural SDF sprites + resolution-independent TacticalArcGraphic.
    ///   - Fine central crosshair (desired aim) + refined hollow barrel ring (actual bore projection).
    ///   - Left curved arc: smooth turret convergence / obstruction indicator.
    ///   - Right curved arc: smooth automatic-reload progress sweep.
    ///   - Crisp temporary diagonal X hit-confirmation marker + minimal READY / RELOADING text.
    ///   - Zero technical telemetry clutter (dir err, parallax px, turret deg, grounding stay in F9 dev overlay).
    /// </summary>
    [DefaultExecutionOrder(220)]
    [DisallowMultipleComponent]
    public sealed class TacticalAimHud : MonoBehaviour
    {
        public static readonly Color ReadyColor = new Color(0.36f, 0.88f, 0.56f, 0.92f);
        public static readonly Color AligningColor = new Color(0.92f, 0.95f, 0.98f, 0.88f);
        public static readonly Color ReloadingColor = new Color(0.95f, 0.70f, 0.28f, 0.92f);
        public static readonly Color WarningColor = new Color(0.96f, 0.44f, 0.26f, 0.95f);
        public static readonly Color HitColor = new Color(0.95f, 1.00f, 0.88f, 0.96f);
        public static readonly Color MinGreenColor = new Color(0.38f, 0.86f, 0.48f, 0.90f);
        public static readonly Color MinYellowColor = new Color(0.94f, 0.82f, 0.34f, 0.90f);
        public static readonly Color MinOrangeColor = new Color(0.94f, 0.46f, 0.22f, 0.94f);
        public static readonly Color MinDotColor = new Color(0.96f, 0.98f, 1.00f, 0.94f);
        private static readonly Color TrackBgColor = new Color(0.05f, 0.07f, 0.09f, 0.42f);
        private static readonly Color OuterRingColor = new Color(0.84f, 0.90f, 0.94f, 0.24f);
        private static readonly Color ShadowColor = new Color(0f, 0f, 0f, 0.58f);

        private const float MaxAlignmentSpanDeg = 45f;
        private const float HitMarkerDurationSec = 0.28f;
        private const float HitLabelDurationSec = 0.70f;

        [Header("Dependencies")]
        [SerializeField] private TrackedArticulatedVehicleAdapter vehicleAdapter;
        [SerializeField] private TrackedAimCameraController aimCamera;
        [SerializeField] private CombatTrainingController combatController;
        [SerializeField] private VehicleAudioVfxDiagnosticsHud diagnosticsHud;
        [SerializeField] private TrackedAimHud legacyHudReference;
        [SerializeField] private GameObject legacyHudCanvasRoot;
        [SerializeField] private GameObject legacyCombatPanelRoot;
        [SerializeField] private TacticalAimHudStyle activeStyle = TacticalAimHudStyle.MinimalDynamic;

        [Header("Reticle Roots")]
        [SerializeField] private RectTransform desiredCenterRoot;
        [SerializeField] private Image crosshairImage;
        [SerializeField] private RectTransform barrelRingRoot;
        [SerializeField] private Image barrelRingImage;
        [SerializeField] private MinimalReticleRingGraphic minimalRingGraphic;
        [SerializeField] private RectTransform hitMarkerRoot;
        [SerializeField] private Image hitMarkerImage;

        [Header("Curved Arcs")]
        [SerializeField] private TacticalArcGraphic leftTrackArc;
        [SerializeField] private TacticalArcGraphic leftFillArc;
        [SerializeField] private TacticalArcGraphic rightTrackArc;
        [SerializeField] private TacticalArcGraphic rightFillArc;
        [SerializeField] private TacticalArcGraphic outerRingTop;
        [SerializeField] private TacticalArcGraphic outerRingBottom;

        [Header("Compact Typography")]
        [SerializeField] private Text aimStateLabel;
        [SerializeField] private Text distanceLabel;
        [SerializeField] private InwardPointerPillGraphic distanceLabelBacking;
        [SerializeField] private Text reloadCountdownLabel;
        [SerializeField] private InwardPointerPillGraphic reloadCountdownBacking;
        [SerializeField] private Image aimStatePill;
        [SerializeField] private Text hitFlashLabel;
        [SerializeField] private Text topBadgeText;
        [SerializeField] private Text bottomLeftText;
        [SerializeField] private Text bottomRightText;

        [Header("IF-011 Health & Damage Feedback")]
        [SerializeField] private GameObject playerHpRoot;
        [SerializeField] private Image playerHpFillBar;
        [SerializeField] private Text playerHpText;
        [SerializeField] private GameObject targetHpRoot;
        [SerializeField] private Image targetHpFillBar;
        [SerializeField] private Text targetHpText;
        [SerializeField] private Text damagePopupText;
        [SerializeField] private Image damageVignetteImage;

        private readonly StringBuilder _sb = new StringBuilder(128);
        private Camera _cam;
        private Texture2D _crossTexA, _crossTexB, _crossTexC, _ringTex, _hitTex, _dotTex, _vignetteTex;
        private Sprite _crossSpriteA, _crossSpriteB, _crossSpriteC, _ringSprite, _hitSprite, _dotSprite, _vignetteSprite;

        private static readonly Color NumericBackingColor = new Color(0.05f, 0.07f, 0.10f, 0.48f);
        private static readonly Color HpHealthyColor = new Color(0.36f, 0.86f, 0.50f, 0.94f);
        private static readonly Color HpCautionColor = new Color(0.95f, 0.74f, 0.26f, 0.94f);
        private static readonly Color HpCriticalColor = new Color(0.94f, 0.30f, 0.22f, 0.96f);
        private static readonly Color TargetNeutralizedColor = new Color(0.54f, 0.58f, 0.62f, 0.90f);
        private static readonly Color TargetNeutralizedTextColor = new Color(0.92f, 0.94f, 0.96f, 0.96f);
        private static readonly Color DamagePopupColor = new Color(1.00f, 0.84f, 0.32f, 0.98f);
        public const float MinimalReloadOffsetX = -106f;
        public const float MinimalDistanceOffsetX = 110f;

        private readonly AimDispersionSimulator _dispersionSim = new AimDispersionSimulator();
        private float _prevTurretYawForBloom;
        private bool _hasPrevTurretYawForBloom;
        private int _lastShotsForBloom;
        private float _smoothedAlignFill = 1f;
        private float _smoothedReloadFill = 1f;
        private float _smoothedMinScale = 1f;
        private float _smoothedMinAngleDeg;
        public AimDispersionSimulator DispersionSimulator => _dispersionSim;
        private float _hitMarkerTimer;
        private float _lastKnownHitBanner;
        private float _targetHpShowTimer;
        private float _cornerTextTimer;
        private int _lastDisplayedDistanceM = -1;
        private int _lastDisplayedReloadTenths = -1;
        private int _lastDisplayedPlayerHp = -1;
        private int _lastDisplayedPlayerMaxHp = -1;
        private int _lastDisplayedTargetHp = -1;
        private bool _lastDisplayedTargetNeutralized;
        private int _lastDisplayedDamagePopup = -1;
        private bool _initialized;

        public TacticalAimHudStyle ActiveStyle => activeStyle;
        public string ActiveStyleShortName => activeStyle switch
        {
            TacticalAimHudStyle.TacticalCurvedA => "A",
            TacticalAimHudStyle.MinimalMilitaryB => "B",
            TacticalAimHudStyle.ImmersiveCircularC => "C",
            TacticalAimHudStyle.MinimalDynamic => "MinimalDynamic",
            _ => "Legacy"
        };
        public TrackedReticleVisualStatus CurrentAimStatus { get; private set; }
        public string CurrentAimLabelText => aimStateLabel != null && aimStateLabel.gameObject.activeSelf ? aimStateLabel.text : string.Empty;
        public bool IsAimStateLabelVisible => aimStateLabel != null && aimStateLabel.gameObject.activeSelf;
        public bool AreCurvedArcsVisible => (leftFillArc != null && leftFillArc.gameObject.activeSelf) || (rightFillArc != null && rightFillArc.gameObject.activeSelf);
        public string CurrentDistanceLabelText => distanceLabel != null && distanceLabel.gameObject.activeSelf ? distanceLabel.text : string.Empty;
        public bool IsDistanceLabelVisible => distanceLabel != null && distanceLabel.gameObject.activeSelf;
        public bool IsDistanceBackingVisible => distanceLabelBacking != null && distanceLabelBacking.gameObject.activeSelf;
        public InwardPointerPillGraphic DistanceBackingGraphic => distanceLabelBacking;
        public RectTransform DistanceLabelRect => distanceLabel != null ? distanceLabel.rectTransform : null;
        public string CurrentReloadCountdownText => reloadCountdownLabel != null && reloadCountdownLabel.gameObject.activeSelf ? reloadCountdownLabel.text : string.Empty;
        public bool IsReloadCountdownVisible => reloadCountdownLabel != null && reloadCountdownLabel.gameObject.activeSelf;
        public bool IsReloadBackingVisible => reloadCountdownBacking != null && reloadCountdownBacking.gameObject.activeSelf;
        public InwardPointerPillGraphic ReloadBackingGraphic => reloadCountdownBacking;
        public RectTransform ReloadCountdownRect => reloadCountdownLabel != null ? reloadCountdownLabel.rectTransform : null;
        public string CurrentPlayerHpText => playerHpText != null ? playerHpText.text : string.Empty;
        public float CurrentPlayerHpFill01 => playerHpFillBar != null ? playerHpFillBar.rectTransform.localScale.x : 1f;
        public bool IsPlayerHpVisible => playerHpRoot != null && playerHpRoot.activeSelf;
        public bool IsTargetHpVisible => targetHpRoot != null && targetHpRoot.activeSelf;
        public string CurrentTargetHpText => targetHpText != null && targetHpRoot != null && targetHpRoot.activeSelf ? targetHpText.text : string.Empty;
        public bool IsDamagePopupVisible => damagePopupText != null && damagePopupText.gameObject.activeSelf;
        public string CurrentDamagePopupText => damagePopupText != null && damagePopupText.gameObject.activeSelf ? damagePopupText.text : string.Empty;
        public bool IsDamageVignetteVisible => damageVignetteImage != null && damageVignetteImage.gameObject.activeSelf;
        public MinimalReticleRingGraphic MinimalRingGraphic => minimalRingGraphic;
        public bool IsMinimalRingGraphicVisible => minimalRingGraphic != null && minimalRingGraphic.gameObject.activeSelf;
        public int CurrentMinimalRingDotCount => minimalRingGraphic != null ? minimalRingGraphic.DotCount : 0;
        public float CurrentMinimalRingProgress01 => minimalRingGraphic != null ? minimalRingGraphic.Progress01 : 0f;
        public bool CurrentMinimalRingShowsRemainingArc => minimalRingGraphic != null && minimalRingGraphic.ShowRemainingArc;
        public float CurrentMovingRingRotationDeg => barrelRingRoot != null ? barrelRingRoot.localEulerAngles.z : 0f;
        public float CurrentMovingRingScale => barrelRingRoot != null ? barrelRingRoot.localScale.x : 1f;
        public Color CurrentMovingRingColor => activeStyle == TacticalAimHudStyle.MinimalDynamic && minimalRingGraphic != null
            ? minimalRingGraphic.DotColor
            : (barrelRingImage != null ? barrelRingImage.color : Color.white);
        public float CurrentLeftArcFill01 => leftFillArc != null ? leftFillArc.Fill01 : 0f;
        public float CurrentRightArcFill01 => rightFillArc != null ? rightFillArc.Fill01 : 0f;
        public float CurrentConvergenceErrorPx { get; private set; }
        public bool IsHitMarkerVisible => hitMarkerRoot != null && hitMarkerRoot.gameObject.activeSelf;
        public bool IsBarrelOffscreen { get; private set; }
        public Vector2 DesiredScreenPosition => desiredCenterRoot != null ? (Vector2)desiredCenterRoot.position : Vector2.zero;
        public Vector2 BarrelScreenPosition => barrelRingRoot != null ? (Vector2)barrelRingRoot.position : Vector2.zero;

        /// <summary>
        /// Pure convergence ratio [0..1] for the left curved alignment arc.
        /// 1.0 = aligned on target; decreases smoothly with angular error.
        /// </summary>
        public static float EvaluateAlignmentFill01(float angularErrorDeg)
        {
            return 1f - Mathf.Clamp01(Mathf.Max(0f, angularErrorDeg) / MaxAlignmentSpanDeg);
        }

        /// <summary>
        /// Pure formatting helper for the compact HUD B distance readout.
        /// Returns false when distance information is unavailable, non-finite, or non-positive.
        /// </summary>
        public static bool TryFormatDistanceLabel(bool hasValidHit, float distanceM, out int roundedMeters, out string formatted)
        {
            roundedMeters = -1;
            formatted = string.Empty;
            if (!hasValidHit || float.IsNaN(distanceM) || float.IsInfinity(distanceM) || distanceM < 0.5f || distanceM > 999f)
            {
                return false;
            }
            roundedMeters = Mathf.RoundToInt(distanceM);
            formatted = $"{roundedMeters} m";
            return true;
        }

        /// <summary>
        /// Pure numeric reload countdown formatter for MinimalDynamic (e.g. "2.4").
        /// Hidden when Ready or Disabled so no verbose text appears in normal play.
        /// </summary>
        public static bool TryFormatReloadCountdown(ReloadState state, float remainingSec, out int tenths, out string formatted)
        {
            tenths = -1;
            formatted = string.Empty;
            if (state != ReloadState.Reloading || float.IsNaN(remainingSec) || float.IsInfinity(remainingSec) || remainingSec <= 0.01f)
            {
                return false;
            }
            tenths = Mathf.Max(1, Mathf.RoundToInt(remainingSec * 10f));
            formatted = $"{tenths / 10}.{tenths % 10}";
            return true;
        }

        /// <summary>
        /// Pure MinimalDynamic color mapping using restrained green, yellow, and orange tones.
        /// </summary>
        public static Color EvaluateMinimalRingColor(TrackedReticleStatusEvaluation eval, ReloadState reloadState)
        {
            if (eval.IsObstructed || eval.IsMechanicalLimit || eval.IsOffscreen)
            {
                return MinOrangeColor;
            }
            if (reloadState == ReloadState.Reloading || eval.Status == TrackedReticleVisualStatus.Aligning)
            {
                return MinYellowColor;
            }
            return MinGreenColor;
        }

        /// <summary>
        /// Pure presentation-only breathing scale for the MinimalDynamic segmented aiming ring.
        /// Never alters projectile dispersion, hit guarantees, or simulation rules.
        /// </summary>
        public static float EvaluateMinimalRingScale(float angularErrorDeg, float speedKmh, bool warning)
        {
            float slewFactor = Mathf.Clamp01(Mathf.Max(0f, angularErrorDeg) / 25f);
            float moveFactor = Mathf.Clamp01(Mathf.Abs(speedKmh) / 45f);
            float extra = slewFactor * 0.24f + moveFactor * 0.14f + (warning ? 0.08f : 0f);
            return Mathf.Clamp(1.0f + extra, 1.0f, 1.38f);
        }

        /// <summary>
        /// Non-color visual distinction for obstructed/limited states in MinimalDynamic:
        /// rotates the segmented ring 45 deg into a diagonal diamond orientation.
        /// </summary>
        public static float EvaluateMinimalRingRotationDeg(TrackedReticleStatusEvaluation eval)
        {
            return (eval.IsObstructed || eval.IsMechanicalLimit || eval.IsOffscreen) ? 45f : 0f;
        }

        /// <summary>
        /// Pure status text helper keeping player-facing copy minimal and free of debug jargon.
        /// </summary>
        public static string EvaluateCompactStateText(
            TacticalAimHudStyle style,
            TrackedReticleStatusEvaluation eval,
            ReloadState reloadState,
            float reloadRemainingSec,
            FireRejectReason lastReject)
        {
            if (eval.IsObstructed || lastReject == FireRejectReason.BarrelObstructed)
            {
                return style == TacticalAimHudStyle.MinimalMilitaryB ? "BLOCKED" : "OBSTRUCTED";
            }
            if (eval.IsMechanicalLimit)
            {
                return style == TacticalAimHudStyle.MinimalMilitaryB ? "LIMIT" : "ELEV LIMIT";
            }
            if (reloadState == ReloadState.Reloading)
            {
                return style == TacticalAimHudStyle.MinimalMilitaryB
                    ? $"{reloadRemainingSec:F1}s"
                    : (style == TacticalAimHudStyle.ImmersiveCircularC
                        ? $"RELOADING · {reloadRemainingSec:F1}s"
                        : $"RELOADING {reloadRemainingSec:F1}s");
            }
            if (reloadState == ReloadState.Disabled)
            {
                return "DISABLED";
            }
            return "READY";
        }

        public void ConfigureReferences(
            TrackedArticulatedVehicleAdapter adapter,
            TrackedAimCameraController cam,
            CombatTrainingController combat,
            TrackedAimHud legacyHud,
            GameObject legacyCanvas,
            GameObject legacyCombatPanel,
            RectTransform centerRoot,
            Image crosshairImg,
            RectTransform barrelRoot,
            Image barrelImg,
            RectTransform hitRoot,
            Image hitImg,
            TacticalArcGraphic lTrack,
            TacticalArcGraphic lFill,
            TacticalArcGraphic rTrack,
            TacticalArcGraphic rFill,
            TacticalArcGraphic oTop,
            TacticalArcGraphic oBot,
            Text stateTxt,
            Image statePill,
            Text hitTxt,
            Text topBadge,
            Text botLeft,
            Text botRight)
        {
            vehicleAdapter = adapter;
            aimCamera = cam;
            combatController = combat;
            legacyHudReference = legacyHud;
            legacyHudCanvasRoot = legacyCanvas;
            legacyCombatPanelRoot = legacyCombatPanel;
            desiredCenterRoot = centerRoot;
            crosshairImage = crosshairImg;
            barrelRingRoot = barrelRoot;
            barrelRingImage = barrelImg;
            hitMarkerRoot = hitRoot;
            hitMarkerImage = hitImg;
            leftTrackArc = lTrack;
            leftFillArc = lFill;
            rightTrackArc = rTrack;
            rightFillArc = rFill;
            outerRingTop = oTop;
            outerRingBottom = oBot;
            aimStateLabel = stateTxt;
            aimStatePill = statePill;
            hitFlashLabel = hitTxt;
            topBadgeText = topBadge;
            bottomLeftText = botLeft;
            bottomRightText = botRight;
            _cam = cam != null ? cam.GetComponent<Camera>() : null;
        }

        public void SetStyle(TacticalAimHudStyle style)
        {
            activeStyle = style;
            if (!_initialized) InitializeVisuals();
            ApplyStyleGeometry();
            RefreshNow();
        }

        public void CycleStyle()
        {
            TacticalAimHudStyle next = activeStyle switch
            {
                TacticalAimHudStyle.MinimalDynamic => TacticalAimHudStyle.MinimalMilitaryB,
                TacticalAimHudStyle.MinimalMilitaryB => TacticalAimHudStyle.TacticalCurvedA,
                TacticalAimHudStyle.TacticalCurvedA => TacticalAimHudStyle.ImmersiveCircularC,
                TacticalAimHudStyle.ImmersiveCircularC => TacticalAimHudStyle.LegacyReference,
                _ => TacticalAimHudStyle.MinimalDynamic
            };
            SetStyle(next);
        }

        private void Awake()
        {
            if (vehicleAdapter == null) vehicleAdapter = FindAnyObjectByType<TrackedArticulatedVehicleAdapter>();
            if (aimCamera == null) aimCamera = FindAnyObjectByType<TrackedAimCameraController>();
            if (combatController == null) combatController = FindAnyObjectByType<CombatTrainingController>();
            if (diagnosticsHud == null) diagnosticsHud = FindAnyObjectByType<VehicleAudioVfxDiagnosticsHud>();
            if (legacyHudReference == null) legacyHudReference = FindAnyObjectByType<TrackedAimHud>(FindObjectsInactive.Include);
            _cam = aimCamera != null ? aimCamera.GetComponent<Camera>() : null;
            if (combatController != null && diagnosticsHud != null)
            {
                combatController.SetExternalUiBlockCheck(diagnosticsHud.IsPointerOverOverlay);
                diagnosticsHud.SetExtraDiagnosticsProvider(BuildDevDiagnosticsText);
            }

#if !UNITY_EDITOR
            if (Application.isEditor || Debug.isDebugBuild)
            {
                string[] args = System.Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (args[i] == "-ironfrontier-hud-style")
                    {
                        string v = args[i + 1].Trim().ToUpperInvariant();
                        if (v == "MINIMALDYNAMIC" || v == "D") activeStyle = TacticalAimHudStyle.MinimalDynamic;
                        else if (v == "A") activeStyle = TacticalAimHudStyle.TacticalCurvedA;
                        else if (v == "B") activeStyle = TacticalAimHudStyle.MinimalMilitaryB;
                        else if (v == "C") activeStyle = TacticalAimHudStyle.ImmersiveCircularC;
                        else if (v == "LEGACY") activeStyle = TacticalAimHudStyle.LegacyReference;
                    }
                }
            }
#endif

            InitializeVisuals();
            ApplyStyleGeometry();
        }

        private void OnDestroy()
        {
            DestroySpriteAndTex(ref _crossSpriteA, ref _crossTexA);
            DestroySpriteAndTex(ref _crossSpriteB, ref _crossTexB);
            DestroySpriteAndTex(ref _crossSpriteC, ref _crossTexC);
            DestroySpriteAndTex(ref _ringSprite, ref _ringTex);
            DestroySpriteAndTex(ref _hitSprite, ref _hitTex);
            DestroySpriteAndTex(ref _dotSprite, ref _dotTex);
            DestroySpriteAndTex(ref _vignetteSprite, ref _vignetteTex);
        }

        private static void DestroySpriteAndTex(ref Sprite s, ref Texture2D t)
        {
            if (s != null) { Destroy(s); s = null; }
            if (t != null) { Destroy(t); t = null; }
        }

        private void InitializeVisuals()
        {
            if (_initialized) return;
            _crossSpriteA = BuildCrosshairSprite(out _crossTexA, 128, tickLen: 22f, gap: 11f, stroke: 2.1f, centerDot: 2.8f, stadia: false);
            _crossSpriteB = BuildCrosshairSprite(out _crossTexB, 128, tickLen: 16f, gap: 15f, stroke: 1.5f, centerDot: 0f, stadia: false);
            _crossSpriteC = BuildCrosshairSprite(out _crossTexC, 128, tickLen: 24f, gap: 10f, stroke: 2.0f, centerDot: 2.6f, stadia: true);
            _ringSprite = BuildBarrelRingSprite(out _ringTex, 96);
            _hitSprite = BuildHitMarkerSprite(out _hitTex, 96);
            _dotSprite = BuildCenterDotSprite(out _dotTex, 32);
            _vignetteSprite = BuildDamageVignetteSprite(out _vignetteTex, 128);

            if (barrelRingImage != null) { barrelRingImage.sprite = _ringSprite; barrelRingImage.preserveAspect = true; }
            if (distanceLabelBacking != null) { distanceLabelBacking.SetDirection(false); distanceLabelBacking.color = NumericBackingColor; }
            if (reloadCountdownBacking != null) { reloadCountdownBacking.SetDirection(true); reloadCountdownBacking.color = NumericBackingColor; }
            if (damageVignetteImage != null) { damageVignetteImage.sprite = _vignetteSprite; damageVignetteImage.gameObject.SetActive(false); }
            if (targetHpRoot != null) targetHpRoot.SetActive(false);
            if (damagePopupText != null) damagePopupText.gameObject.SetActive(false);
            if (hitMarkerImage != null) { hitMarkerImage.sprite = _hitSprite; hitMarkerImage.preserveAspect = true; }
            if (hitMarkerRoot != null) hitMarkerRoot.gameObject.SetActive(false);
            if (hitFlashLabel != null) hitFlashLabel.gameObject.SetActive(false);
            _initialized = true;
        }

        private void ApplyStyleGeometry()
        {
            bool useLegacy = activeStyle == TacticalAimHudStyle.LegacyReference;
            if (legacyHudCanvasRoot != null) legacyHudCanvasRoot.SetActive(useLegacy);
            if (legacyCombatPanelRoot != null) legacyCombatPanelRoot.SetActive(useLegacy);

            if (desiredCenterRoot != null) desiredCenterRoot.gameObject.SetActive(!useLegacy);
            if (barrelRingRoot != null) barrelRingRoot.gameObject.SetActive(!useLegacy);
            if (topBadgeText != null) topBadgeText.gameObject.SetActive(!useLegacy);
            if (bottomLeftText != null) bottomLeftText.gameObject.SetActive(!useLegacy);
            if (bottomRightText != null) bottomRightText.gameObject.SetActive(!useLegacy);
            if (useLegacy)
            {
                if (hitMarkerRoot != null) hitMarkerRoot.gameObject.SetActive(false);
                if (hitFlashLabel != null) hitFlashLabel.gameObject.SetActive(false);
                if (distanceLabel != null) distanceLabel.gameObject.SetActive(false);
                if (distanceLabelBacking != null) distanceLabelBacking.gameObject.SetActive(false);
                if (reloadCountdownLabel != null) reloadCountdownLabel.gameObject.SetActive(false);
                if (reloadCountdownBacking != null) reloadCountdownBacking.gameObject.SetActive(false);
                if (minimalRingGraphic != null) minimalRingGraphic.gameObject.SetActive(false);
                if (playerHpRoot != null) playerHpRoot.SetActive(false);
                if (targetHpRoot != null) targetHpRoot.SetActive(false);
                if (damagePopupText != null) damagePopupText.gameObject.SetActive(false);
                if (damageVignetteImage != null) damageVignetteImage.gameObject.SetActive(false);
                return;
            }
            if (playerHpRoot != null) playerHpRoot.SetActive(true);

            bool isMinimalDynamic = activeStyle == TacticalAimHudStyle.MinimalDynamic;
            if (leftTrackArc != null) leftTrackArc.gameObject.SetActive(!isMinimalDynamic);
            if (leftFillArc != null) leftFillArc.gameObject.SetActive(!isMinimalDynamic);
            if (rightTrackArc != null) rightTrackArc.gameObject.SetActive(!isMinimalDynamic);
            if (rightFillArc != null) rightFillArc.gameObject.SetActive(!isMinimalDynamic);
            if (aimStateLabel != null) aimStateLabel.gameObject.SetActive(!isMinimalDynamic);
            if (barrelRingImage != null) barrelRingImage.enabled = !isMinimalDynamic;
            if (minimalRingGraphic != null) minimalRingGraphic.gameObject.SetActive(isMinimalDynamic);

            if (isMinimalDynamic)
            {
                if (outerRingTop != null) outerRingTop.gameObject.SetActive(false);
                if (outerRingBottom != null) outerRingBottom.gameObject.SetActive(false);
                if (aimStatePill != null) aimStatePill.gameObject.SetActive(false);
                if (hitFlashLabel != null) hitFlashLabel.gameObject.SetActive(false);

                if (crosshairImage != null)
                {
                    crosshairImage.sprite = _dotSprite;
                    crosshairImage.preserveAspect = true;
                    crosshairImage.rectTransform.sizeDelta = new Vector2(10f, 10f);
                    crosshairImage.color = MinDotColor;
                }
                if (minimalRingGraphic != null)
                {
                    minimalRingGraphic.SetGeometry(24.5f, 1.40f, MinimalReticleRingGraphic.DefaultDotCount);
                }
                if (barrelRingRoot != null)
                {
                    barrelRingRoot.sizeDelta = new Vector2(60f, 60f);
                    barrelRingRoot.localScale = Vector3.one;
                    barrelRingRoot.localRotation = Quaternion.identity;
                }
                if (distanceLabelBacking != null)
                {
                    distanceLabelBacking.SetDirection(false);
                    distanceLabelBacking.rectTransform.anchoredPosition = new Vector2(MinimalDistanceOffsetX, 0f);
                    distanceLabelBacking.rectTransform.sizeDelta = new Vector2(64f, 22f);
                    distanceLabelBacking.color = NumericBackingColor;
                }
                if (distanceLabel != null)
                {
                    distanceLabel.fontSize = 13;
                    distanceLabel.alignment = TextAnchor.MiddleCenter;
                    distanceLabel.color = new Color(0.95f, 0.97f, 0.99f, 0.94f);
                    distanceLabel.rectTransform.anchoredPosition = new Vector2(MinimalDistanceOffsetX + 3f, 0f);
                    distanceLabel.rectTransform.sizeDelta = new Vector2(56f, 22f);
                }
                if (reloadCountdownBacking != null)
                {
                    reloadCountdownBacking.SetDirection(true);
                    reloadCountdownBacking.rectTransform.anchoredPosition = new Vector2(MinimalReloadOffsetX, 0f);
                    reloadCountdownBacking.rectTransform.sizeDelta = new Vector2(54f, 22f);
                    reloadCountdownBacking.color = NumericBackingColor;
                }
                if (reloadCountdownLabel != null)
                {
                    reloadCountdownLabel.fontSize = 13;
                    reloadCountdownLabel.alignment = TextAnchor.MiddleCenter;
                    reloadCountdownLabel.color = MinYellowColor;
                    reloadCountdownLabel.rectTransform.anchoredPosition = new Vector2(MinimalReloadOffsetX - 3f, 0f);
                    reloadCountdownLabel.rectTransform.sizeDelta = new Vector2(46f, 22f);
                }
                _lastDisplayedDistanceM = -1;
                _lastDisplayedReloadTenths = -1;
                _smoothedMinScale = 1f;
                _smoothedMinAngleDeg = 0f;
                return;
            }

            // Classic curved HUD styles (A / B / C)
            if (barrelRingImage != null)
            {
                barrelRingImage.enabled = true;
                barrelRingImage.sprite = _ringSprite;
                barrelRingImage.preserveAspect = true;
            }
            if (barrelRingRoot != null)
            {
                barrelRingRoot.localScale = Vector3.one;
                barrelRingRoot.localRotation = Quaternion.identity;
            }
            if (reloadCountdownLabel != null && reloadCountdownLabel.gameObject.activeSelf)
            {
                reloadCountdownLabel.gameObject.SetActive(false);
            }
            if (reloadCountdownBacking != null && reloadCountdownBacking.gameObject.activeSelf)
            {
                reloadCountdownBacking.gameObject.SetActive(false);
            }
            if (distanceLabelBacking != null && distanceLabelBacking.gameObject.activeSelf)
            {
                distanceLabelBacking.gameObject.SetActive(false);
            }
            if (distanceLabel != null)
            {
                distanceLabel.alignment = TextAnchor.MiddleCenter;
                distanceLabel.rectTransform.sizeDelta = new Vector2(96f, 22f);
            }

            float radius;
            float thickness;
            float halfSpan;
            float ringSize;
            float crossSize;
            bool showOuter;
            bool showPill;
            Sprite crossSprite;
            int fontSize;
            float labelY;

            switch (activeStyle)
            {
                case TacticalAimHudStyle.MinimalMilitaryB:
                    radius = 74f; thickness = 2.6f; halfSpan = 34f; ringSize = 22f; crossSize = 52f;
                    showOuter = false; showPill = false; crossSprite = _crossSpriteB; fontSize = 13; labelY = -88f;
                    break;
                case TacticalAimHudStyle.ImmersiveCircularC:
                    radius = 90f; thickness = 4.6f; halfSpan = 68f; ringSize = 32f; crossSize = 68f;
                    showOuter = true; showPill = true; crossSprite = _crossSpriteC; fontSize = 13; labelY = -118f;
                    break;
                default: // TacticalCurvedA
                    radius = 86f; thickness = 4.0f; halfSpan = 48f; ringSize = 28f; crossSize = 60f;
                    showOuter = false; showPill = true; crossSprite = _crossSpriteA; fontSize = 14; labelY = -98f;
                    break;
            }

            if (crosshairImage != null)
            {
                crosshairImage.sprite = crossSprite;
                crosshairImage.preserveAspect = true;
                crosshairImage.rectTransform.sizeDelta = new Vector2(crossSize, crossSize);
            }
            if (barrelRingRoot != null)
            {
                barrelRingRoot.sizeDelta = new Vector2(ringSize, ringSize);
            }

            // Left arc: spans bottom-left -> top-left (180 + halfSpan down to 180 - halfSpan)
            float leftStart = 180f + halfSpan;
            float leftEnd = 180f - halfSpan;
            if (leftTrackArc != null) { leftTrackArc.SetArc(radius, thickness + 2.2f, leftStart, leftEnd, 36); leftTrackArc.SetFill(1f); leftTrackArc.color = TrackBgColor; }
            if (leftFillArc != null) { leftFillArc.SetArc(radius, thickness, leftStart, leftEnd, 36); }

            // Right arc: spans bottom-right -> top-right (-halfSpan up to +halfSpan)
            float rightStart = -halfSpan;
            float rightEnd = halfSpan;
            if (rightTrackArc != null) { rightTrackArc.SetArc(radius, thickness + 2.2f, rightStart, rightEnd, 36); rightTrackArc.SetFill(1f); rightTrackArc.color = TrackBgColor; }
            if (rightFillArc != null) { rightFillArc.SetArc(radius, thickness, rightStart, rightEnd, 36); }

            if (outerRingTop != null)
            {
                outerRingTop.gameObject.SetActive(showOuter);
                if (showOuter) { outerRingTop.SetArc(104f, 1.8f, 22f, 158f, 44); outerRingTop.SetFill(1f); outerRingTop.color = OuterRingColor; }
            }
            if (outerRingBottom != null)
            {
                outerRingBottom.gameObject.SetActive(showOuter);
                if (showOuter) { outerRingBottom.SetArc(104f, 1.8f, 202f, 338f, 44); outerRingBottom.SetFill(1f); outerRingBottom.color = OuterRingColor; }
            }

            if (aimStateLabel != null)
            {
                aimStateLabel.fontSize = fontSize;
                aimStateLabel.rectTransform.anchoredPosition = new Vector2(0f, labelY);
            }
            if (distanceLabel != null)
            {
                bool showDistanceSlot = activeStyle == TacticalAimHudStyle.MinimalMilitaryB;
                distanceLabel.fontSize = 14;
                distanceLabel.color = new Color(0.96f, 0.98f, 1.00f, 0.94f);
                distanceLabel.rectTransform.anchoredPosition = new Vector2(0f, 68f);
                if (!showDistanceSlot && distanceLabel.gameObject.activeSelf)
                {
                    distanceLabel.gameObject.SetActive(false);
                }
                _lastDisplayedDistanceM = -1;
            }
            if (aimStatePill != null)
            {
                aimStatePill.gameObject.SetActive(showPill);
                aimStatePill.rectTransform.anchoredPosition = new Vector2(0f, labelY);
                aimStatePill.rectTransform.sizeDelta = activeStyle == TacticalAimHudStyle.ImmersiveCircularC
                    ? new Vector2(154f, 24f)
                    : new Vector2(128f, 22f);
                aimStatePill.color = activeStyle == TacticalAimHudStyle.ImmersiveCircularC
                    ? new Color(0.05f, 0.07f, 0.09f, 0.62f)
                    : new Color(0.05f, 0.07f, 0.09f, 0.50f);
            }
        }

        private void LateUpdate()
        {
            if (Application.isEditor || Debug.isDebugBuild)
            {
                if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
                {
                    CycleStyle();
                }
            }

            if (activeStyle == TacticalAimHudStyle.LegacyReference)
            {
                return;
            }

            RefreshVisuals(Time.unscaledDeltaTime, forceText: false);
            UpdateOfflineSpectatorBanner();
        }

        public void RefreshNow()
        {
            if (activeStyle == TacticalAimHudStyle.LegacyReference)
            {
                if (legacyHudReference != null) legacyHudReference.RefreshNow();
                return;
            }
            RefreshVisuals(0.016f, forceText: true);
        }

        public void TriggerHitFeedback()
        {
            _hitMarkerTimer = HitMarkerDurationSec;
        }

        private string BuildDevDiagnosticsText()
        {
            if (vehicleAdapter == null || vehicleAdapter.Simulator == null) return string.Empty;
            TrackedVehicleAimStateSnapshot s = vehicleAdapter.CurrentState;
            CombatStateSnapshot c = combatController != null ? combatController.CurrentSnapshot : default;
            HealthStateSnapshot ph = combatController != null ? combatController.PlayerHealthSnapshot : default;
            string obs = vehicleAdapter.BarrelObstructed ? $"OBS {vehicleAdapter.BarrelObstructionDistanceM:F1}m" : $"{vehicleAdapter.BarrelObstructionDistanceM:F0}m CLEAR";
            return $"--- Aim / Combat Telemetry (Dev) ---\n" +
                   $"HUD Style: {ActiveStyleShortName} [F8] | Conv: {(aimCamera != null && aimCamera.UseAimPointConvergence ? "ON" : "OFF")}\n" +
                   $"HP: {ph.CurrentHp}/{ph.MaxHp} | DmgDealt: {(combatController != null ? combatController.TotalDamageDealt : 0)} | Neut: {(combatController != null ? combatController.TargetsNeutralizedCount : 0)}\n" +
                   $"Dir Err: {s.Turret.AngularErrorDeg:F2} deg | Offset: {CurrentConvergenceErrorPx:F1} px\n" +
                   $"Turret: {s.Turret.TurretYawLocalDeg:F1} deg | Elev: {s.Turret.BarrelPitchLocalDeg:F1} deg | {obs}\n" +
                   $"Grounded: {s.Vehicle.GroundedWheelCount}/12 | Grade: {s.Vehicle.GroundInclinationDegrees:F1} deg | Pool: {c.ActiveProjectileCount}/{c.PoolCapacity}";
        }

        private void RefreshVisuals(float dt, bool forceText)
        {
            if (vehicleAdapter == null || vehicleAdapter.Simulator == null) return;
            if (_cam == null && aimCamera != null) _cam = aimCamera.GetComponent<Camera>();

            TrackedVehicleAimStateSnapshot snap = vehicleAdapter.CurrentState;
            CombatStateSnapshot combat = combatController != null ? combatController.CurrentSnapshot : default;

            // Desired center reticle stays locked to screen center in aiming mode; follows preserved world point in free-look.
            if (desiredCenterRoot != null)
            {
                if (_cam != null && aimCamera != null && (aimCamera.IsFreeLooking || aimCamera.IsReturningFromFreeLook))
                {
                    desiredCenterRoot.position = ProjectClamped(_cam, aimCamera.DesiredAimWorldPoint, out _);
                }
                else
                {
                    desiredCenterRoot.anchoredPosition = Vector2.zero;
                }
            }

            bool barrelOffscreen = false;
            if (barrelRingRoot != null && _cam != null)
            {
                Vector3 barrelProj = ProjectClamped(_cam, vehicleAdapter.ActualBarrelAimWorldPoint, out barrelOffscreen);
                barrelRingRoot.position = barrelProj;
            }
            IsBarrelOffscreen = barrelOffscreen;
            CurrentConvergenceErrorPx = (desiredCenterRoot != null && barrelRingRoot != null)
                ? Vector2.Distance(desiredCenterRoot.position, barrelRingRoot.position)
                : 0f;

            TrackedReticleStatusEvaluation eval = TrackedAimHud.EvaluateReticleStatus(
                in snap.Turret,
                vehicleAdapter.BarrelObstructed,
                barrelOffscreen);
            CurrentAimStatus = eval.Status;

            // Color semantics: calm tactical tones, zero neon
            bool isMinimalDynamic = activeStyle == TacticalAimHudStyle.MinimalDynamic;
            ReloadState reloadState = combat.IsValid ? combat.ReloadState : ReloadState.Ready;
            float reloadRemSec = combat.IsValid ? combat.ReloadRemainingSeconds : 0f;

            float smooth = forceText ? 1f : (1f - Mathf.Exp(-14f * Mathf.Max(0.001f, dt)));

            if (isMinimalDynamic)
            {
                bool warn = eval.IsObstructed || eval.IsMechanicalLimit || eval.IsOffscreen;
                bool isReloading = combat.IsValid && reloadState == ReloadState.Reloading;
                float reloadProg = isReloading ? Mathf.Clamp01(combat.ReloadProgress01) : 1f;
                Color minCol = EvaluateMinimalRingColor(eval, reloadState);

                // Shared dynamic aiming-circle bloom & gradual settling (strictly independent of reload state).
                // NOTE: Drives visual reticle presentation only in v0.20.2 (shots stay deterministic pending Option 2).
                if (combat.IsValid && combat.ShotsFired < _lastShotsForBloom)
                {
                    _dispersionSim.Reset();
                    _lastShotsForBloom = combat.ShotsFired;
                }
                else if (combat.IsValid && combat.ShotsFired > _lastShotsForBloom)
                {
                    _dispersionSim.OnShotFired();
                    _lastShotsForBloom = combat.ShotsFired;
                }
                float curTurYaw = snap.Turret.TurretYawLocalDeg;
                float turRate = _hasPrevTurretYawForBloom && dt > 0.0005f
                    ? Mathf.Abs(Mathf.DeltaAngle(_prevTurretYawForBloom, curTurYaw)) / dt
                    : 0f;
                _prevTurretYawForBloom = curTurYaw;
                _hasPrevTurretYawForBloom = true;
                _dispersionSim.Step(dt, snap.Vehicle.ForwardSpeedMps, snap.Vehicle.YawRateDegPerSec, turRate);
                float vFov = _cam != null ? _cam.fieldOfView : 60f;
                float targetScale = _dispersionSim.EvaluateRingScale(vFov, Screen.height, 60f);
                if (warn) targetScale = Mathf.Min(2.65f, targetScale * 1.06f);
                float targetAngle = EvaluateMinimalRingRotationDeg(eval);
                _smoothedMinScale = Mathf.Lerp(_smoothedMinScale, targetScale, smooth);
                _smoothedMinAngleDeg = Mathf.LerpAngle(_smoothedMinAngleDeg, targetAngle, smooth);

                if (minimalRingGraphic != null)
                {
                    minimalRingGraphic.SetState(
                        reloadProg,
                        minCol,
                        MinimalReticleRingGraphic.DefaultRemainingArcColor,
                        newShowRemainingArc: isReloading,
                        newShowInnerTicks: true);
                }
                if (barrelRingRoot != null)
                {
                    barrelRingRoot.localScale = new Vector3(_smoothedMinScale, _smoothedMinScale, 1f);
                    barrelRingRoot.localRotation = Quaternion.Euler(0f, 0f, _smoothedMinAngleDeg);
                }
                if (crosshairImage != null) crosshairImage.color = MinDotColor;
            }
            else
            {
                Color alignColor = eval.Status == TrackedReticleVisualStatus.Warning
                    ? WarningColor
                    : (eval.Status == TrackedReticleVisualStatus.DirectionAligned ? ReadyColor : AligningColor);
                Color reloadColor = !combat.IsValid || reloadState == ReloadState.Ready
                    ? (eval.IsObstructed ? WarningColor : ReadyColor)
                    : (reloadState == ReloadState.Reloading ? ReloadingColor : WarningColor);

                float targetAlign = EvaluateAlignmentFill01(snap.Turret.AngularErrorDeg);
                float targetReload = combat.IsValid ? Mathf.Clamp01(combat.ReloadProgress01) : 1f;
                _smoothedAlignFill = Mathf.Lerp(_smoothedAlignFill, targetAlign, smooth);
                _smoothedReloadFill = Mathf.Lerp(_smoothedReloadFill, targetReload, smooth);

                if (leftFillArc != null)
                {
                    leftFillArc.SetFill(_smoothedAlignFill);
                    leftFillArc.color = alignColor;
                }
                if (rightFillArc != null)
                {
                    rightFillArc.SetFill(_smoothedReloadFill);
                    rightFillArc.color = reloadColor;
                }
                if (barrelRingImage != null)
                {
                    barrelRingImage.color = alignColor;
                }
                if (crosshairImage != null)
                {
                    crosshairImage.color = eval.Status == TrackedReticleVisualStatus.Warning
                        ? Color.Lerp(AligningColor, WarningColor, 0.35f)
                        : AligningColor;
                }
            }

            // Detect new target hits cleanly without event wiring leaks
            if (combatController != null)
            {
                float bannerRem = combatController.LastHitBannerRemaining;
                if (bannerRem > _lastKnownHitBanner + 0.05f && combatController.LastHitKind == CombatHitKind.TrainingTarget)
                {
                    _hitMarkerTimer = HitMarkerDurationSec;
                }
                _lastKnownHitBanner = bannerRem;
            }

            if (_hitMarkerTimer > 0f)
            {
                _hitMarkerTimer = Mathf.Max(0f, _hitMarkerTimer - dt);
                float k = _hitMarkerTimer / HitMarkerDurationSec;
                if (hitMarkerRoot != null)
                {
                    if (!hitMarkerRoot.gameObject.activeSelf) hitMarkerRoot.gameObject.SetActive(true);
                    float scale = Mathf.Lerp(1.22f, 0.92f, k);
                    hitMarkerRoot.localScale = new Vector3(scale, scale, 1f);
                }
                if (hitMarkerImage != null)
                {
                    Color hc = HitColor;
                    hc.a *= Mathf.Clamp01(k * 1.4f);
                    hitMarkerImage.color = hc;
                }
            }
            else if (hitMarkerRoot != null && hitMarkerRoot.gameObject.activeSelf)
            {
                hitMarkerRoot.gameObject.SetActive(false);
            }

            if (hitFlashLabel != null && combatController != null)
            {
                bool showHit = !isMinimalDynamic &&
                               combatController.LastHitBannerRemaining > (0.85f - HitLabelDurationSec) &&
                               combatController.LastHitKind == CombatHitKind.TrainingTarget;
                if (hitFlashLabel.gameObject.activeSelf != showHit) hitFlashLabel.gameObject.SetActive(showHit);
                if (showHit)
                {
                    hitFlashLabel.text = $"HIT · {combatController.LastHitDistanceM:F0} m";
                }
            }

            if (aimStateLabel != null && !isMinimalDynamic)
            {
                FireRejectReason liveReject = combatController != null && combatController.LastRejectFeedbackRemaining > 0f
                    ? combat.LastFireRejectReason
                    : FireRejectReason.None;
                string stateStr = EvaluateCompactStateText(
                    activeStyle,
                    eval,
                    reloadState,
                    reloadRemSec,
                    liveReject);
                aimStateLabel.text = stateStr;
                aimStateLabel.color = eval.Status == TrackedReticleVisualStatus.Warning
                    ? WarningColor
                    : (combat.IsValid && reloadState == ReloadState.Reloading ? ReloadingColor : ReadyColor);
            }

            if (reloadCountdownLabel != null)
            {
                UpdateReloadCountdownLabel(reloadState, reloadRemSec);
            }

            if (distanceLabel != null)
            {
                UpdateDistanceLabel();
            }

            if (combatController != null)
            {
                UpdateHealthAndDamageFeedback(dt);
            }

            _cornerTextTimer += dt;
            if (forceText || _cornerTextTimer >= 0.08f)
            {
                _cornerTextTimer = 0f;
                RefreshCornerLabels(in snap, in combat);
            }
        }

        private void UpdateHealthAndDamageFeedback(float dt)
        {
            // Player HP bar + compact numeric readout
            HealthStateSnapshot ph = combatController.PlayerHealthSnapshot;
            if (ph.IsValid)
            {
                if (playerHpFillBar != null)
                {
                    playerHpFillBar.rectTransform.localScale = new Vector3(Mathf.Clamp01(ph.Health01), 1f, 1f);
                    playerHpFillBar.color = EvaluateHpBarColor(ph.Health01);
                }
                if (playerHpText != null && (ph.CurrentHp != _lastDisplayedPlayerHp || ph.MaxHp != _lastDisplayedPlayerMaxHp))
                {
                    _lastDisplayedPlayerHp = ph.CurrentHp;
                    _lastDisplayedPlayerMaxHp = ph.MaxHp;
                    _sb.Clear();
                    _sb.Append(ph.CurrentHp).Append(" / ").Append(ph.MaxHp);
                    playerHpText.text = _sb.ToString();
                }
            }

            // Brief numeric damage popup (-250) near reticle on valid target damage
            float popupRem = combatController.LastDamagePopupRemaining;
            if (damagePopupText != null)
            {
                bool showPopup = popupRem > 0.01f && combatController.LastDamageDealtAmount > 0;
                if (damagePopupText.gameObject.activeSelf != showPopup) damagePopupText.gameObject.SetActive(showPopup);
                if (showPopup)
                {
                    int dmg = combatController.LastDamageDealtAmount;
                    if (dmg != _lastDisplayedDamagePopup)
                    {
                        _lastDisplayedDamagePopup = dmg;
                        _sb.Clear();
                        _sb.Append('-').Append(dmg);
                        damagePopupText.text = _sb.ToString();
                    }
                    float k = Mathf.Clamp01(popupRem / 0.65f);
                    damagePopupText.rectTransform.anchoredPosition = new Vector2(0f, Mathf.Lerp(58f, 34f, k));
                    Color pc = DamagePopupColor;
                    pc.a = Mathf.Clamp01(k * 1.4f);
                    damagePopupText.color = pc;
                }
                else
                {
                    _lastDisplayedDamagePopup = -1;
                }
            }

            // Subtle received-damage vignette pulse when player takes damage
            if (damageVignetteImage != null)
            {
                float recvRem = combatController.LastDamageReceivedRemaining;
                bool showVig = recvRem > 0.01f;
                if (damageVignetteImage.gameObject.activeSelf != showVig) damageVignetteImage.gameObject.SetActive(showVig);
                if (showVig)
                {
                    float kv = Mathf.Clamp01(recvRem / 0.45f);
                    damageVignetteImage.color = new Color(0.85f, 0.14f, 0.10f, kv * 0.36f);
                }
            }

            // Unobtrusive target health bar (shows briefly after hitting a target or while aiming at a damaged target)
            if (targetHpRoot != null)
            {
                if (popupRem > 0.01f) _targetHpShowTimer = 2.6f;
                else if (_targetHpShowTimer > 0f) _targetHpShowTimer = Mathf.Max(0f, _targetHpShowTimer - dt);

                TrainingTargetPractice tgt = combatController.LastHitTarget;
                bool aimedNearDamaged = false;
                if (tgt != null && aimCamera != null && aimCamera.DesiredAimHitSomething && tgt.CurrentHealth < tgt.MaxHealth)
                {
                    aimedNearDamaged = (aimCamera.DesiredAimWorldPoint - tgt.transform.position).sqrMagnitude < 25f;
                }

                bool showTargetHp = tgt != null && (_targetHpShowTimer > 0.01f || aimedNearDamaged);
                if (targetHpRoot.activeSelf != showTargetHp) targetHpRoot.SetActive(showTargetHp);
                if (showTargetHp)
                {
                    HealthStateSnapshot th = tgt.HealthSnapshot;
                    bool neut = th.Status == EntityHealthStatus.Neutralized;
                    if (targetHpFillBar != null)
                    {
                        targetHpFillBar.rectTransform.localScale = new Vector3(Mathf.Clamp01(th.Health01), 1f, 1f);
                        targetHpFillBar.color = neut ? TargetNeutralizedColor : EvaluateHpBarColor(th.Health01);
                    }
                    if (targetHpText != null && (th.CurrentHp != _lastDisplayedTargetHp || neut != _lastDisplayedTargetNeutralized))
                    {
                        _lastDisplayedTargetHp = th.CurrentHp;
                        _lastDisplayedTargetNeutralized = neut;
                        if (neut)
                        {
                            targetHpText.text = "NEUTRALIZED";
                            targetHpText.color = TargetNeutralizedTextColor;
                        }
                        else
                        {
                            _sb.Clear();
                            _sb.Append(th.CurrentHp).Append(" / ").Append(th.MaxHp);
                            targetHpText.text = _sb.ToString();
                            targetHpText.color = new Color(0.95f, 0.97f, 0.99f, 0.94f);
                        }
                    }
                }
            }
        }

        public static Color EvaluateHpBarColor(float health01)
        {
            if (health01 >= 0.50f) return HpHealthyColor;
            if (health01 >= 0.25f) return HpCautionColor;
            return HpCriticalColor;
        }

        private void UpdateReloadCountdownLabel(ReloadState state, float remainingSec)
        {
            if (activeStyle != TacticalAimHudStyle.MinimalDynamic)
            {
                if (reloadCountdownLabel.gameObject.activeSelf) reloadCountdownLabel.gameObject.SetActive(false);
                if (reloadCountdownBacking != null && reloadCountdownBacking.gameObject.activeSelf) reloadCountdownBacking.gameObject.SetActive(false);
                _lastDisplayedReloadTenths = -1;
                return;
            }

            if (state != ReloadState.Reloading || float.IsNaN(remainingSec) || float.IsInfinity(remainingSec) || remainingSec <= 0.01f)
            {
                if (reloadCountdownLabel.gameObject.activeSelf) reloadCountdownLabel.gameObject.SetActive(false);
                if (reloadCountdownBacking != null && reloadCountdownBacking.gameObject.activeSelf) reloadCountdownBacking.gameObject.SetActive(false);
                _lastDisplayedReloadTenths = -1;
                return;
            }

            int tenths = Mathf.Max(1, Mathf.RoundToInt(remainingSec * 10f));
            if (!reloadCountdownLabel.gameObject.activeSelf) reloadCountdownLabel.gameObject.SetActive(true);
            if (reloadCountdownBacking != null && !reloadCountdownBacking.gameObject.activeSelf) reloadCountdownBacking.gameObject.SetActive(true);
            if (tenths != _lastDisplayedReloadTenths)
            {
                _lastDisplayedReloadTenths = tenths;
                _sb.Clear();
                _sb.Append(tenths / 10).Append('.').Append(tenths % 10);
                reloadCountdownLabel.text = _sb.ToString();
            }
        }

        private void UpdateDistanceLabel()
        {
            bool isMin = activeStyle == TacticalAimHudStyle.MinimalDynamic;
            if ((activeStyle != TacticalAimHudStyle.MinimalMilitaryB && !isMin) || aimCamera == null)
            {
                if (distanceLabel.gameObject.activeSelf) distanceLabel.gameObject.SetActive(false);
                if (distanceLabelBacking != null && distanceLabelBacking.gameObject.activeSelf) distanceLabelBacking.gameObject.SetActive(false);
                _lastDisplayedDistanceM = -1;
                return;
            }

            bool hasHit = aimCamera.DesiredAimHitSomething;
            float distM = 0f;
            if (hasHit)
            {
                Vector3 origin = vehicleAdapter != null && vehicleAdapter.MuzzlePoint != null
                    ? vehicleAdapter.MuzzlePoint.position
                    : (vehicleAdapter != null ? vehicleAdapter.transform.position : aimCamera.transform.position);
                distM = Vector3.Distance(origin, aimCamera.DesiredAimWorldPoint);
            }

            if (!hasHit || float.IsNaN(distM) || float.IsInfinity(distM) || distM < 0.5f || distM > 999f)
            {
                if (distanceLabel.gameObject.activeSelf) distanceLabel.gameObject.SetActive(false);
                if (distanceLabelBacking != null && distanceLabelBacking.gameObject.activeSelf) distanceLabelBacking.gameObject.SetActive(false);
                _lastDisplayedDistanceM = -1;
                return;
            }

            int rounded = Mathf.RoundToInt(distM);
            if (!distanceLabel.gameObject.activeSelf) distanceLabel.gameObject.SetActive(true);
            if (distanceLabelBacking != null)
            {
                if (distanceLabelBacking.gameObject.activeSelf != isMin) distanceLabelBacking.gameObject.SetActive(isMin);
            }
            if (rounded != _lastDisplayedDistanceM)
            {
                _lastDisplayedDistanceM = rounded;
                _sb.Clear();
                _sb.Append(rounded).Append(" m");
                distanceLabel.text = _sb.ToString();
            }
        }

        private void RefreshCornerLabels(in TrackedVehicleAimStateSnapshot snap, in CombatStateSnapshot combat)
        {
            string viewLabel = aimCamera != null && aimCamera.ViewMode == TrackedAimViewMode.Gunner ? "Gunner" : "Third-Person";
            if (aimCamera != null && aimCamera.IsFreeLooking) viewLabel += " · Free-Look";

            if (topBadgeText != null)
            {
                _sb.Clear();
                _sb.Append("IronFrontier v").Append(Application.version).Append("  ·  ").Append(viewLabel);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                _sb.Append("  ·  HUD: ").Append(ActiveStyleShortName).Append(" [F8]");
#endif
                topBadgeText.text = _sb.ToString();
            }

            if (bottomLeftText != null)
            {
                _sb.Clear();
                if (activeStyle == TacticalAimHudStyle.MinimalDynamic)
                {
                    _sb.Append(snap.Vehicle.SpeedKmh.ToString("F0")).Append(" km/h");
                }
                else
                {
                    _sb.Append(snap.Vehicle.SpeedKmh.ToString("F0")).Append(" km/h  ·  ")
                       .Append(vehicleAdapter.ActiveHandlingPresetLabel)
                       .Append("\nWASD · LMB Fire · Shift View · RMB Look · F5 Reset · Esc");
                }
                bottomLeftText.text = _sb.ToString();
            }

            if (bottomRightText != null && combat.IsValid)
            {
                _sb.Clear();
                _sb.Append("Shots ").Append(combat.ShotsFired).Append("  ·  Hits ").Append(combat.HitsScored);
                bottomRightText.text = _sb.ToString();
            }
        }

        private static Vector3 ProjectClamped(Camera cam, Vector3 worldPos, out bool clamped)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            const float pad = 28f;
            float w = Screen.width;
            float h = Screen.height;
            clamped = false;

            if (sp.z < 0.05f)
            {
                clamped = true;
                sp.x = w - sp.x;
                sp.y = h - sp.y;
            }
            float cx = Mathf.Clamp(sp.x, pad, Mathf.Max(pad, w - pad));
            float cy = Mathf.Clamp(sp.y, pad, Mathf.Max(pad, h - pad));
            if (Mathf.Abs(cx - sp.x) > 0.5f || Mathf.Abs(cy - sp.y) > 0.5f) clamped = true;
            return new Vector3(cx, cy, 0f);
        }

        private static Sprite BuildCrosshairSprite(out Texture2D tex, int size, float tickLen, float gap, float stroke, float centerDot, bool stadia)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (size - 1) * 0.5f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float ax = Mathf.Abs(dx);
                    float ay = Mathf.Abs(dy);

                    float core = 0f;
                    float shadow = 0f;

                    // Horizontal & vertical ticks
                    float hTick = SegmentMask(ax, ay, gap, gap + tickLen, stroke * 0.5f);
                    float vTick = SegmentMask(ay, ax, gap, gap + tickLen, stroke * 0.5f);
                    float hSh = SegmentMask(ax, ay, gap - 1f, gap + tickLen + 1f, stroke * 0.5f + 1.2f);
                    float vSh = SegmentMask(ay, ax, gap - 1f, gap + tickLen + 1f, stroke * 0.5f + 1.2f);
                    core = Mathf.Max(core, Mathf.Max(hTick, vTick));
                    shadow = Mathf.Max(shadow, Mathf.Max(hSh, vSh));

                    if (centerDot > 0f)
                    {
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        core = Mathf.Max(core, Mathf.Clamp01(centerDot - d + 0.6f));
                        shadow = Mathf.Max(shadow, Mathf.Clamp01(centerDot + 1.3f - d + 0.6f));
                    }

                    if (stadia)
                    {
                        float s1 = SegmentMask(ay, Mathf.Abs(ax - (gap + 14f)), 0f, 4.5f, 0.7f);
                        float s2 = SegmentMask(ax, Mathf.Abs(dy + (gap + 12f)), 0f, 4.5f, 0.7f);
                        core = Mathf.Max(core, Mathf.Max(s1, s2) * 0.75f);
                        shadow = Mathf.Max(shadow, Mathf.Max(s1, s2) * 0.55f);
                    }

                    px[y * size + x] = BlendCoreShadow(core, shadow);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite BuildBarrelRingSprite(out Texture2D tex, int size)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (size - 1) * 0.5f;
            var px = new Color32[size * size];
            const float midR = 30f;
            const float halfStroke = 2.6f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float ringDist = Mathf.Abs(d - midR);
                    float core = Mathf.Clamp01(halfStroke - ringDist + 0.75f);
                    float shadow = Mathf.Clamp01(halfStroke + 1.5f - ringDist + 0.75f);

                    // 4 crisp cardinal micro-ticks inside the ring
                    float pipH = SegmentMask(Mathf.Abs(dx), Mathf.Abs(dy), midR - 6.5f, midR - 2.0f, 1.0f);
                    float pipV = SegmentMask(Mathf.Abs(dy), Mathf.Abs(dx), midR - 6.5f, midR - 2.0f, 1.0f);
                    core = Mathf.Max(core, Mathf.Max(pipH, pipV) * 0.9f);
                    shadow = Mathf.Max(shadow, Mathf.Max(pipH, pipV) * 0.65f);

                    px[y * size + x] = BlendCoreShadow(core, shadow);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite BuildHitMarkerSprite(out Texture2D tex, int size)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (size - 1) * 0.5f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    // Rotate 45 deg for crisp diagonal X hit confirmation ticks
                    float u = Mathf.Abs(dx * 0.70710678f + dy * 0.70710678f);
                    float v = Mathf.Abs(-dx * 0.70710678f + dy * 0.70710678f);
                    float c1 = SegmentMask(u, v, 14f, 29f, 1.6f);
                    float c2 = SegmentMask(v, u, 14f, 29f, 1.6f);
                    float s1 = SegmentMask(u, v, 13f, 30f, 2.8f);
                    float s2 = SegmentMask(v, u, 13f, 30f, 2.8f);
                    px[y * size + x] = BlendCoreShadow(Mathf.Max(c1, c2), Mathf.Max(s1, s2));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite BuildCenterDotSprite(out Texture2D tex, int size)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (size - 1) * 0.5f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float core = Mathf.Clamp01(4.8f - d + 0.7f);
                    float shadow = Mathf.Clamp01(7.8f - d + 0.8f);
                    px[y * size + x] = BlendCoreShadow(core, shadow);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite BuildDamageVignetteSprite(out Texture2D tex, int size)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float edge = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                    float rad = Mathf.Sqrt(nx * nx + ny * ny) * 0.72f;
                    float m = Mathf.Clamp01((Mathf.Max(edge, rad) - 0.52f) / 0.48f);
                    byte a = (byte)Mathf.RoundToInt(m * m * 255f);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static float SegmentMask(float along, float across, float start, float end, float halfWidth)
        {
            float mAlong = Mathf.Clamp01(along - start + 0.6f) * Mathf.Clamp01(end - along + 0.6f);
            float mAcross = Mathf.Clamp01(halfWidth - across + 0.6f);
            return mAlong * mAcross;
        }

        private static Color32 BlendCoreShadow(float core, float shadow)
        {
            float sA = shadow * ShadowColor.a;
            float outA = core + sA * (1f - core);
            if (outA <= 0.001f) return new Color32(0, 0, 0, 0);
            float c = core / outA;
            byte v = (byte)Mathf.RoundToInt(Mathf.Clamp01(c) * 255f);
            byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(outA) * 255f);
            return new Color32(v, v, v, a);
        }

        private GameObject _offlineSpecBanner;
        private Text _offlineSpecTitle;
        private Text _offlineSpecSub;

        private void UpdateOfflineSpectatorBanner()
        {
            bool show = combatController != null && (combatController.IsOfflineSpectating || combatController.PlayerLifecycle.IsDestroyedOrRespawning);
            if (!show)
            {
                if (_offlineSpecBanner != null && _offlineSpecBanner.activeSelf) _offlineSpecBanner.SetActive(false);
                return;
            }
            if (_offlineSpecBanner == null)
            {
                Canvas canvas = GetComponentInParent<Canvas>();
                Transform parent = canvas != null ? canvas.transform : transform;
                Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                _offlineSpecBanner = new GameObject("OfflineSpectatorBanner", typeof(RectTransform), typeof(Image));
                _offlineSpecBanner.transform.SetParent(parent, false);
                var bg = _offlineSpecBanner.GetComponent<Image>();
                bg.color = new Color(0.05f, 0.07f, 0.10f, 0.78f);
                bg.raycastTarget = false;
                var rt = bg.rectTransform;
                rt.anchorMin = new Vector2(0.5f, 1f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -24f);
                rt.sizeDelta = new Vector2(440f, 58f);

                var tGo = new GameObject("Title", typeof(RectTransform), typeof(Text));
                tGo.transform.SetParent(_offlineSpecBanner.transform, false);
                _offlineSpecTitle = tGo.GetComponent<Text>();
                _offlineSpecTitle.font = font;
                _offlineSpecTitle.fontSize = 15;
                _offlineSpecTitle.fontStyle = FontStyle.Bold;
                _offlineSpecTitle.alignment = TextAnchor.MiddleCenter;
                _offlineSpecTitle.color = new Color(1.0f, 0.85f, 0.35f, 1f);
                _offlineSpecTitle.raycastTarget = false;
                var trt = _offlineSpecTitle.rectTransform;
                trt.anchorMin = new Vector2(0f, 0.45f); trt.anchorMax = new Vector2(1f, 1f); trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;

                var sGo = new GameObject("Sub", typeof(RectTransform), typeof(Text));
                sGo.transform.SetParent(_offlineSpecBanner.transform, false);
                _offlineSpecSub = sGo.GetComponent<Text>();
                _offlineSpecSub.font = font;
                _offlineSpecSub.fontSize = 13;
                _offlineSpecSub.alignment = TextAnchor.MiddleCenter;
                _offlineSpecSub.color = Color.white;
                _offlineSpecSub.raycastTarget = false;
                var srt = _offlineSpecSub.rectTransform;
                srt.anchorMin = new Vector2(0f, 0f); srt.anchorMax = new Vector2(1f, 0.52f); srt.offsetMin = Vector2.zero; srt.offsetMax = Vector2.zero;
            }
            if (!_offlineSpecBanner.activeSelf) _offlineSpecBanner.SetActive(true);
            _offlineSpecTitle.text = $"SPECTATING · {combatController.GetOfflineSpectatedLabel()}";
            string respawnStr = combatController.ActiveRespawnPolicy.respawnEnabled
                ? (combatController.PlayerLifecycle.State == VehicleLifecycleState.Respawning
                    ? "RESPAWNING (waiting for clear spawn)"
                    : $"RESPAWN IN {combatController.PlayerLifecycle.RespawnRemainingSeconds:F1} s")
                : "NO RESPAWN (F5 Reset)";
            _offlineSpecSub.text = $"[Q / E] Switch Target  ·  {respawnStr}";
        }
    }
}
