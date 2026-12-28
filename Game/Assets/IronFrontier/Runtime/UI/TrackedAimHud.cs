using System.Text;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    public enum TrackedReticleVisualStatus
    {
        Aligning = 0,
        DirectionAligned = 1,
        Warning = 2
    }

    public readonly struct TrackedReticleStatusEvaluation
    {
        public readonly TrackedReticleVisualStatus Status;
        public readonly Color Color;
        public readonly string Label;
        public readonly bool IsObstructed;
        public readonly bool IsMechanicalLimit;
        public readonly bool IsOffscreen;

        public TrackedReticleStatusEvaluation(
            TrackedReticleVisualStatus status,
            Color color,
            string label,
            bool isObstructed,
            bool isMechanicalLimit,
            bool isOffscreen)
        {
            Status = status;
            Color = color;
            Label = label;
            IsObstructed = isObstructed;
            IsMechanicalLimit = isMechanicalLimit;
            IsOffscreen = isOffscreen;
        }
    }

    /// <summary>
    /// Minimal dual-reticle & status HUD for articulated tracked vehicles (IF-007 / v0.12).
    /// Supports both offline (TrackedArticulatedVehicleAdapter) and networked local players via
    /// SetExternalProviders. Zero combat elements (no health, ammo, or targets).
    /// Runs at execution order 200 (after vehicle -10 and camera 100) so both reticles project
    /// through the current frame's coherent camera matrix with zero 1-frame lag.
    ///
    /// Reticle visual status precedence:
    ///   1. Amber: Obstruction, mechanical limitation (elevation/rear-deck), or off-screen/behind-camera.
    ///   2. Green: Valid 3D angular alignment without obstruction, limitation, or off-screen clamping.
    ///   3. White: Turret/barrel is still aligning.
    /// </summary>
    [DefaultExecutionOrder(200)]
    [DisallowMultipleComponent]
    public sealed class TrackedAimHud : MonoBehaviour
    {
        public static readonly Color ReticleGreenColor = new Color(0.28f, 0.90f, 0.42f, 0.95f);
        public static readonly Color ReticleAmberColor = new Color(0.96f, 0.62f, 0.22f, 0.92f);
        public static readonly Color ReticleWhiteColor = new Color(0.95f, 0.95f, 0.95f, 0.85f);

        [SerializeField] private TrackedArticulatedVehicleAdapter offlineVehicle;
        [SerializeField] private TrackedAimCameraController aimCamera;
        [SerializeField] private RectTransform desiredReticle;
        [SerializeField] private RectTransform barrelReticle;
        [SerializeField] private Image barrelReticleImage;
        [SerializeField] private Text statusText;
        [SerializeField] private Image[] wheelBars = new Image[TrackedVehicleProfile.TotalWheelCount];
        [SerializeField] private float textRefreshIntervalSeconds = 0.1f;

        private readonly StringBuilder _sb = new StringBuilder(384);
        private float _textTimer;
        private Camera _cam;
        private Texture2D _ringTex;
        private Sprite _ringSprite;

        // Optional external bindings for TrackedNetworkTest local player without coupling UI to a single adapter.
        private System.Func<TrackedVehicleAimStateSnapshot> _stateProvider;
        private System.Func<(Vector3 hitPoint, bool obstructed, float distM)> _barrelProvider;
        private bool _lastBarrelOffscreen;

        public TrackedReticleVisualStatus CurrentReticleStatus { get; private set; }
        public Color CurrentReticleColor { get; private set; } = ReticleWhiteColor;
        public string CurrentReticleLabel { get; private set; } = "ALIGNING";
        public string CurrentStatusText => statusText != null ? statusText.text : string.Empty;
        public Vector2 CurrentBarrelScreenPosition => barrelReticle != null ? (Vector2)barrelReticle.position : Vector2.zero;
        public Vector2 CurrentDesiredScreenPosition => desiredReticle != null ? (Vector2)desiredReticle.position : Vector2.zero;
        public float CurrentParallaxOffsetPx { get; private set; }
        public float CurrentBarrelRangeM { get; private set; }
        public bool IsParallaxNoticeable => CurrentReticleStatus == TrackedReticleVisualStatus.DirectionAligned && CurrentParallaxOffsetPx >= ParallaxLabelThresholdPx;
        public bool IsBarrelOffscreen => _lastBarrelOffscreen;

        public const float ParallaxLabelThresholdPx = 8f;

        /// <summary>
        /// Computes honest camera-to-barrel screen-space parallax offset without distorting either reticle.
        /// </summary>
        public static float EvaluateParallaxOffsetPx(Vector2 desiredScreenPos, Vector2 barrelScreenPos)
        {
            return Vector2.Distance(desiredScreenPos, barrelScreenPos);
        }

        /// <summary>
        /// Pure status-priority evaluation shared by runtime rendering and automated tests.
        /// Precedence: Amber (obstructed / limit / offscreen) > Green (direction aligned) > White (aligning).
        /// Angular alignment is kept distinct from projected aim-point coincidence.
        /// </summary>
        public static TrackedReticleStatusEvaluation EvaluateReticleStatus(
            in TurretAimState turret,
            bool obstructed,
            bool behindOrOffscreen)
        {
            bool atLimit = turret.AtElevationLimit || turret.AtSelfClearanceLimit;
            if (obstructed || atLimit || behindOrOffscreen)
            {
                string label = obstructed
                    ? "OBSTRUCTED"
                    : (turret.AtSelfClearanceLimit
                        ? "REAR-DECK LIMIT"
                        : (turret.AtElevationLimit ? "ELEVATION LIMIT" : "OFF-SCREEN"));
                return new TrackedReticleStatusEvaluation(
                    TrackedReticleVisualStatus.Warning,
                    ReticleAmberColor,
                    label,
                    obstructed,
                    atLimit,
                    behindOrOffscreen);
            }

            if (turret.IsAligned)
            {
                return new TrackedReticleStatusEvaluation(
                    TrackedReticleVisualStatus.DirectionAligned,
                    ReticleGreenColor,
                    "DIRECTION ALIGNED",
                    false,
                    false,
                    false);
            }

            return new TrackedReticleStatusEvaluation(
                TrackedReticleVisualStatus.Aligning,
                ReticleWhiteColor,
                "ALIGNING",
                false,
                false,
                false);
        }

        public void Configure(
            TrackedArticulatedVehicleAdapter offline,
            TrackedAimCameraController cam,
            RectTransform desiredMarker,
            RectTransform barrelMarker,
            Image barrelImg,
            Text label,
            Image[] bars)
        {
            offlineVehicle = offline;
            aimCamera = cam;
            desiredReticle = desiredMarker;
            barrelReticle = barrelMarker;
            barrelReticleImage = barrelImg;
            statusText = label;
            wheelBars = bars;
            _cam = cam != null ? cam.GetComponent<Camera>() : null;
        }

        private void Awake()
        {
            EnsureBarrelRingSprite();
        }

        private void OnDestroy()
        {
            if (_ringSprite != null) Destroy(_ringSprite);
            if (_ringTex != null) Destroy(_ringTex);
        }

        private void EnsureBarrelRingSprite()
        {
            if (barrelReticleImage == null || barrelReticleImage.sprite != null) return;
            const int size = 64;
            _ringTex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = (size - 1) * 0.5f;
            const float outerR = 26f;
            const float innerR = 20f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float outerA = Mathf.Clamp01(outerR - d + 0.75f);
                    float innerA = Mathf.Clamp01(d - innerR + 0.75f);
                    byte a = (byte)Mathf.RoundToInt(Mathf.Min(outerA, innerA) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }
            _ringTex.SetPixels32(pixels);
            _ringTex.Apply(false, makeNoLongerReadable: true);
            _ringSprite = Sprite.Create(_ringTex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            barrelReticleImage.sprite = _ringSprite;
            barrelReticleImage.preserveAspect = true;
            if (barrelReticle != null) barrelReticle.sizeDelta = new Vector2(30f, 30f);
        }

        public void SetExternalProviders(
            TrackedAimCameraController cam,
            System.Func<TrackedVehicleAimStateSnapshot> stateProvider,
            System.Func<(Vector3 hitPoint, bool obstructed, float distM)> barrelProvider)
        {
            aimCamera = cam;
            _cam = cam != null ? cam.GetComponent<Camera>() : null;
            _stateProvider = stateProvider;
            _barrelProvider = barrelProvider;
        }

        public void ClearExternalProviders()
        {
            _stateProvider = null;
            _barrelProvider = null;
        }

        private void LateUpdate()
        {
            RefreshReticlesAndHud(forceTextRefresh: false);
        }

        public void RefreshNow()
        {
            RefreshReticlesAndHud(forceTextRefresh: true);
        }

        private void RefreshReticlesAndHud(bool forceTextRefresh)
        {
            bool hasOffline = offlineVehicle != null && offlineVehicle.Simulator != null;
            bool hasExternal = _stateProvider != null && _barrelProvider != null;
            if (!hasOffline && !hasExternal)
            {
                if (desiredReticle != null) desiredReticle.gameObject.SetActive(false);
                if (barrelReticle != null) barrelReticle.gameObject.SetActive(false);
                _lastBarrelOffscreen = false;
                return;
            }

            if (_cam == null && aimCamera != null) _cam = aimCamera.GetComponent<Camera>();
            TrackedVehicleAimStateSnapshot snap = hasExternal ? _stateProvider() : offlineVehicle.CurrentState;
            var barrelInfo = hasExternal
                ? _barrelProvider()
                : (offlineVehicle.ActualBarrelAimWorldPoint, offlineVehicle.BarrelObstructed, offlineVehicle.BarrelObstructionDistanceM);

            TrackedReticleStatusEvaluation eval = UpdateReticles(in snap, barrelInfo.Item1, barrelInfo.Item2);

            _textTimer += Time.unscaledDeltaTime;
            if (forceTextRefresh || _textTimer >= textRefreshIntervalSeconds)
            {
                _textTimer = 0f;
                RefreshStatusText(in snap, in eval, barrelInfo.Item2, barrelInfo.Item3);
            }
        }

        private TrackedReticleStatusEvaluation UpdateReticles(in TrackedVehicleAimStateSnapshot snap, Vector3 barrelWorldHit, bool obstructed)
        {
            if (desiredReticle != null)
            {
                desiredReticle.gameObject.SetActive(true);
                // Desired reticle stays centered on camera aim ray in aiming mode;
                // during free-look it projects the preserved desired world aim point.
                if (_cam != null && aimCamera != null && (aimCamera.IsFreeLooking || aimCamera.IsReturningFromFreeLook))
                {
                    Vector3 proj = ProjectClamped(_cam, aimCamera.DesiredAimWorldPoint, out _);
                    desiredReticle.position = proj;
                }
                else
                {
                    desiredReticle.anchoredPosition = Vector2.zero;
                }
            }

            bool behindOrOffscreen = false;
            if (barrelReticle != null && _cam != null)
            {
                barrelReticle.gameObject.SetActive(true);
                Vector3 proj = ProjectClamped(_cam, barrelWorldHit, out behindOrOffscreen);
                barrelReticle.position = proj;
            }

            _lastBarrelOffscreen = behindOrOffscreen;
            CurrentParallaxOffsetPx = (desiredReticle != null && barrelReticle != null)
                ? EvaluateParallaxOffsetPx(desiredReticle.position, barrelReticle.position)
                : 0f;
            TrackedReticleStatusEvaluation eval = EvaluateReticleStatus(in snap.Turret, obstructed, behindOrOffscreen);
            CurrentReticleStatus = eval.Status;
            CurrentReticleColor = eval.Color;
            CurrentReticleLabel = eval.Label;

            if (barrelReticleImage != null)
            {
                barrelReticleImage.color = eval.Color;
            }

            return eval;
        }

        private static Vector3 ProjectClamped(Camera cam, Vector3 worldPos, out bool clampedOrBehind)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            const float pad = 26f;
            float w = Screen.width;
            float h = Screen.height;
            clampedOrBehind = false;

            if (sp.z < 0.05f)
            {
                clampedOrBehind = true;
                sp.x = w - sp.x;
                sp.y = h - sp.y;
            }

            float cx = Mathf.Clamp(sp.x, pad, Mathf.Max(pad, w - pad));
            float cy = Mathf.Clamp(sp.y, pad, Mathf.Max(pad, h - pad));
            if (Mathf.Abs(cx - sp.x) > 0.5f || Mathf.Abs(cy - sp.y) > 0.5f)
            {
                clampedOrBehind = true;
            }

            return new Vector3(cx, cy, 0f);
        }

        private void RefreshStatusText(in TrackedVehicleAimStateSnapshot s, in TrackedReticleStatusEvaluation eval, bool obstructed, float obsDist)
        {
            CurrentBarrelRangeM = obsDist;
            if (statusText != null)
            {
                string viewStr = aimCamera != null ? aimCamera.ViewMode.ToString() : "ThirdPerson";
                string freeStr = aimCamera != null && aimCamera.IsFreeLooking ? " | FREE-LOOK" : "";
                string dirStr = s.Turret.IsAligned ? "DIRECTION ALIGNED" : "ALIGNING";
                string obsStr = obstructed ? $"OBS {obsDist:F1}m" : "CLEAR";

                _sb.Clear();
                _sb.Append("IronFrontier v").Append(Application.version);
                if (offlineVehicle != null)
                {
                    _sb.Append(" | Handling: ").Append(offlineVehicle.ActiveHandlingPresetLabel);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    _sb.Append(" [H]");
#endif
                }
                _sb.Append('\n');
                _sb.Append("View: ").Append(viewStr).Append(freeStr).Append('\n');
                _sb.Append("Aim: ").Append(eval.Label);
                if (eval.Status == TrackedReticleVisualStatus.Warning)
                {
                    _sb.Append(" | ").Append(dirStr);
                }
                else if (eval.Status == TrackedReticleVisualStatus.DirectionAligned && CurrentParallaxOffsetPx >= ParallaxLabelThresholdPx)
                {
                    _sb.Append(" | PARALLAX ").Append(obsDist.ToString("F0")).Append("m (").Append(CurrentParallaxOffsetPx.ToString("F0")).Append("px)");
                }
                if (eval.IsObstructed && eval.IsMechanicalLimit)
                {
                    _sb.Append(" | ").Append(s.Turret.AtSelfClearanceLimit ? "REAR-DECK LIMIT" : "ELEVATION LIMIT");
                }
                if ((eval.IsObstructed || eval.IsMechanicalLimit) && eval.IsOffscreen)
                {
                    _sb.Append(" | OFF-SCREEN");
                }
                _sb.Append(" (dir err ").Append(s.Turret.AngularErrorDeg.ToString("F2")).Append(" deg)\n");
                _sb.Append("Turret: ").Append(s.Turret.TurretYawLocalDeg.ToString("F1")).Append(" deg | Elev: ").Append(s.Turret.BarrelPitchLocalDeg.ToString("F1")).Append(" deg | ").Append(obsStr).Append('\n');
                _sb.Append("Reticles: + Desired Dir | O Actual Barrel\n");
                _sb.Append("Speed: ").Append(s.Vehicle.SpeedKmh.ToString("F1")).Append(" km/h | Mode: ").Append(s.Vehicle.DriveMode).Append(" | Grounded: ").Append(s.Vehicle.GroundedWheelCount).Append("/12\n");
                _sb.Append("Surface: ").Append(s.Vehicle.DominantSurface).Append(" | Grade: ").Append(s.Vehicle.GroundInclinationDegrees.ToString("F1")).Append(" deg\n");
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                _sb.Append("WASD | Space Brake | Mouse Aim | RMB Look | Shift View | H Preset | Esc");
#else
                _sb.Append("WASD | Space Brake | Mouse Aim | RMB Look | Shift View | Esc");
#endif
                statusText.text = _sb.ToString();
            }

            if (wheelBars != null)
            {
                const float travel = 0.25f;
                for (int i = 0; i < wheelBars.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    Image img = wheelBars[i];
                    if (img == null) continue;
                    bool g = s.Vehicle.Wheels.IsGrounded(i);
                    float ratio = g ? Mathf.Clamp01(s.Vehicle.Wheels.GetCompression(i) / travel) : 0f;
                    img.rectTransform.localScale = new Vector3(1f, Mathf.Max(0.08f, ratio), 1f);
                    img.color = g
                        ? Color.Lerp(new Color(0.28f, 0.72f, 0.36f), new Color(0.92f, 0.65f, 0.22f), ratio)
                        : new Color(0.45f, 0.45f, 0.48f);
                }
            }
        }
    }
}
