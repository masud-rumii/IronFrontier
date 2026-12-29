using System.Text;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Unified MinimalDynamic multiplayer combat HUD for CombatNetworkTest (IF-011 / v0.20).
    /// Achieves visual parity with accepted offline CombatTest MinimalDynamic:
    ///   - Exactly one active local aiming HUD (suppresses legacy TrackedAimHud & TrackedNetworkStatusHud).
    ///   - Fixed white center dot + moving 40-dot progressive ring + inward-pointing left reload & right distance polygons.
    ///   - Diagonal green X hit marker + rising -250 popup + target HP bar (practice targets & enemy vehicles).
    ///   - Unobstructed player HP bar bottom-left + clean corner labels + subtle received-damage vignette.
    ///   - Technical network/combat diagnostics consolidated behind F9 toggle (hidden by default).
    /// </summary>
    [DefaultExecutionOrder(225)]
    [DisallowMultipleComponent]
    public sealed class CombatNetworkHud : MonoBehaviour
    {
        private static readonly Color HealthyCol = new Color(0.36f, 0.86f, 0.50f, 0.94f);
        private static readonly Color CautionCol = new Color(0.95f, 0.74f, 0.26f, 0.94f);
        private static readonly Color CriticalCol = new Color(0.94f, 0.30f, 0.22f, 0.96f);
        private static readonly Color NeutBarCol = new Color(0.46f, 0.49f, 0.54f, 0.90f);
        private static readonly Color NeutTextCol = new Color(0.92f, 0.94f, 0.96f, 0.96f);
        private static readonly Color ShadowCol = new Color(0f, 0f, 0f, 0.62f);

        [Header("Dependencies")]
        [SerializeField] private CombatNetworkSessionController session;
        [SerializeField] private TrackedNetworkSessionController vehicleSession;
        [SerializeField] private TrackedAimCameraController aimCamera;

        [Header("MinimalDynamic Aiming")]
        [SerializeField] private RectTransform desiredCenterRoot;
        [SerializeField] private Image centerDotImage;
        [SerializeField] private RectTransform barrelRingRoot;
        [SerializeField] private MinimalReticleRingGraphic ringGraphic;
        [SerializeField] private RectTransform hitMarkerRoot;
        [SerializeField] private Image hitMarkerImage;
        [SerializeField] private InwardPointerPillGraphic reloadBacking;
        [SerializeField] private Text reloadText;
        [SerializeField] private InwardPointerPillGraphic distanceBacking;
        [SerializeField] private Text distanceText;

        [Header("Health & Feedback")]
        [SerializeField] private Image hpFillBar;
        [SerializeField] private Text hpText;
        [SerializeField] private GameObject targetHpRoot;
        [SerializeField] private Image targetHpFillBar;
        [SerializeField] private Text targetHpText;
        [SerializeField] private Text damagePopupText;
        [SerializeField] private Image damageVignette;

        [Header("Clean Corners & F9 Diagnostics")]
        [SerializeField] private Text cornerTopText;
        [SerializeField] private Text cornerSpeedText;
        [SerializeField] private Text cornerStatsText;
        [SerializeField] private GameObject f9DiagPanel;
        [SerializeField] private Text f9DiagText;

        private readonly StringBuilder _sb = new StringBuilder(192);
        private Camera _cam;
        private Texture2D _dotTex, _hitTex, _vigTex;
        private Sprite _dotSprite, _hitSprite, _vigSprite;
        private int _lastHp = -1;
        private bool _lastNeut;
        private int _lastReloadTenths = -1;
        private int _lastDistM = -1;
        private int _lastPopupDmg = -1;
        private int _lastTgtHp = -1;
        private bool _lastTgtNeut;
        private float _cornerTimer;
        private float _smoothedScale = 1f;
        private float _smoothedAngleDeg;
        private bool _f9Open;

        public bool IsF9DiagnosticsOpen => _f9Open;
        public string CurrentPlayerHpText => hpText != null ? hpText.text : string.Empty;
        public bool IsTargetHpVisible => targetHpRoot != null && targetHpRoot.activeSelf;
        public string CurrentTargetHpText => targetHpText != null && targetHpRoot != null && targetHpRoot.activeSelf ? targetHpText.text : string.Empty;
        public bool IsDistanceVisible => distanceText != null && distanceText.gameObject.activeSelf;

        private void Awake()
        {
            if (session == null) session = FindAnyObjectByType<CombatNetworkSessionController>();
            if (vehicleSession == null) vehicleSession = FindAnyObjectByType<TrackedNetworkSessionController>();
            if (aimCamera == null) aimCamera = FindAnyObjectByType<TrackedAimCameraController>();
            _cam = aimCamera != null ? aimCamera.GetComponent<Camera>() : null;

            // Guarantee exactly one active local aiming HUD and zero legacy debug panel overlap.
            SuppressLegacyOverlays();

            _dotSprite = BuildDotSprite(out _dotTex, 32);
            _hitSprite = BuildHitMarkerSprite(out _hitTex, 96);
            _vigSprite = BuildVignetteSprite(out _vigTex, 64);

            if (centerDotImage != null) { centerDotImage.sprite = _dotSprite; centerDotImage.preserveAspect = true; centerDotImage.color = TacticalAimHud.MinDotColor; }
            if (hitMarkerImage != null) { hitMarkerImage.sprite = _hitSprite; hitMarkerImage.preserveAspect = true; }
            if (hitMarkerRoot != null) hitMarkerRoot.gameObject.SetActive(false);
            if (damageVignette != null) { damageVignette.sprite = _vigSprite; damageVignette.gameObject.SetActive(false); }
            if (targetHpRoot != null) targetHpRoot.SetActive(false);
            if (damagePopupText != null) damagePopupText.gameObject.SetActive(false);
            if (reloadBacking != null) { reloadBacking.SetDirection(true); reloadBacking.gameObject.SetActive(false); }
            if (reloadText != null) reloadText.gameObject.SetActive(false);
            if (distanceBacking != null) { distanceBacking.SetDirection(false); distanceBacking.gameObject.SetActive(false); }
            if (distanceText != null) distanceText.gameObject.SetActive(false);
            if (f9DiagPanel != null) f9DiagPanel.SetActive(false);
        }

        private static void SuppressLegacyOverlays()
        {
            var legacyAims = FindObjectsByType<TrackedAimHud>(FindObjectsInactive.Include);
            for (int i = 0; i < legacyAims.Length; i++)
            {
                if (legacyAims[i] != null && legacyAims[i].gameObject.activeSelf)
                {
                    legacyAims[i].gameObject.SetActive(false);
                }
            }
            var legacyNets = FindObjectsByType<TrackedNetworkStatusHud>(FindObjectsInactive.Include);
            for (int i = 0; i < legacyNets.Length; i++)
            {
                if (legacyNets[i] != null && legacyNets[i].gameObject.activeSelf)
                {
                    legacyNets[i].gameObject.SetActive(false);
                }
            }
        }

        private void OnDestroy()
        {
            if (_dotSprite != null) Destroy(_dotSprite);
            if (_dotTex != null) Destroy(_dotTex);
            if (_hitSprite != null) Destroy(_hitSprite);
            if (_hitTex != null) Destroy(_hitTex);
            if (_vigSprite != null) Destroy(_vigSprite);
            if (_vigTex != null) Destroy(_vigTex);
        }

        private void LateUpdate()
        {
            if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
            {
                _f9Open = !_f9Open;
                if (f9DiagPanel != null) f9DiagPanel.SetActive(_f9Open);
            }

            if (session == null) session = CombatNetworkSessionController.ActiveInstance;
            CombatNetworkVehicleAuthority local = session != null ? session.FindLocalVehicle() : null;
            if (local == null) return;

            if (_cam == null && aimCamera != null) _cam = aimCamera.GetComponent<Camera>();
            TrackedNetworkVehicleAuthority tv = local.VehicleAuthority;
            float dt = Mathf.Max(0.001f, Time.unscaledDeltaTime);
            float smooth = 1f - Mathf.Exp(-14f * dt);

            // 1. Center dot & moving barrel reticle projection
            if (desiredCenterRoot != null)
            {
                if (_cam != null && aimCamera != null && (aimCamera.IsFreeLooking || aimCamera.IsReturningFromFreeLook))
                    desiredCenterRoot.position = ProjectClamped(_cam, aimCamera.DesiredAimWorldPoint, out _);
                else
                    desiredCenterRoot.anchoredPosition = Vector2.zero;
            }

            bool barrelOffscreen = false;
            if (barrelRingRoot != null && _cam != null && tv != null)
            {
                barrelRingRoot.position = ProjectClamped(_cam, tv.ActualBarrelAimWorldPoint, out barrelOffscreen);
            }

            TrackedVehicleAimStateSnapshot vSnap = tv != null ? tv.PresentedState : default;
            var eval = TrackedAimHud.EvaluateReticleStatus(
                in vSnap.Turret,
                (tv != null && tv.BarrelObstructed) || local.IsDisplayNeutralized,
                barrelOffscreen);
            bool warn = eval.IsObstructed || eval.IsMechanicalLimit || eval.IsOffscreen;
            bool reloading = local.DisplayReloadState == ReloadState.Reloading;

            Color dotCol = TacticalAimHud.EvaluateMinimalRingColor(eval, local.DisplayReloadState);

            float targetScale = TacticalAimHud.EvaluateMinimalRingScale(
                vSnap.IsValid ? vSnap.Turret.AngularErrorDeg : 0f,
                vSnap.IsValid ? vSnap.Vehicle.SpeedKmh : 0f,
                warn);
            float targetAngle = TacticalAimHud.EvaluateMinimalRingRotationDeg(eval);
            _smoothedScale = Mathf.Lerp(_smoothedScale, targetScale, smooth);
            _smoothedAngleDeg = Mathf.LerpAngle(_smoothedAngleDeg, targetAngle, smooth);

            if (ringGraphic != null)
            {
                ringGraphic.SetState(reloading ? local.DisplayReloadProgress01 : 1f, dotCol, MinimalReticleRingGraphic.DefaultRemainingArcColor, reloading, true);
            }
            if (barrelRingRoot != null)
            {
                barrelRingRoot.localScale = new Vector3(_smoothedScale, _smoothedScale, 1f);
                barrelRingRoot.localRotation = Quaternion.Euler(0f, 0f, _smoothedAngleDeg);
            }

            // 2. Left inward-pointing reload countdown (shared helper with offline TacticalAimHud)
            if (reloadText != null)
            {
                bool showReload = TacticalAimHud.TryFormatReloadCountdown(local.DisplayReloadState, local.DisplayReloadRemainingSec, out int tenths, out string formattedReload);
                if (reloadText.gameObject.activeSelf != showReload) reloadText.gameObject.SetActive(showReload);
                if (reloadBacking != null && reloadBacking.gameObject.activeSelf != showReload) reloadBacking.gameObject.SetActive(showReload);
                if (showReload)
                {
                    if (tenths != _lastReloadTenths)
                    {
                        _lastReloadTenths = tenths;
                        reloadText.text = formattedReload;
                    }
                }
                else _lastReloadTenths = -1;
            }

            // 3. Right inward-pointing distance label (shared helper with offline TacticalAimHud)
            if (distanceText != null && aimCamera != null)
            {
                bool hasHit = aimCamera.DesiredAimHitSomething;
                float distM = 0f;
                if (hasHit)
                {
                    Vector3 origin = tv != null && tv.MuzzlePoint != null ? tv.MuzzlePoint.position : local.transform.position;
                    distM = Vector3.Distance(origin, aimCamera.DesiredAimWorldPoint);
                }
                bool showDist = TacticalAimHud.TryFormatDistanceLabel(hasHit, distM, out int rounded, out string formattedDist);
                if (distanceText.gameObject.activeSelf != showDist) distanceText.gameObject.SetActive(showDist);
                if (distanceBacking != null && distanceBacking.gameObject.activeSelf != showDist) distanceBacking.gameObject.SetActive(showDist);
                if (showDist)
                {
                    if (rounded != _lastDistM)
                    {
                        _lastDistM = rounded;
                        distanceText.text = formattedDist;
                    }
                }
                else _lastDistM = -1;
            }

            // 4. Diagonal X hit marker
            if (hitMarkerRoot != null)
            {
                float hm = local.ClientHitMarkerTimer;
                bool showHm = hm > 0.01f;
                if (hitMarkerRoot.gameObject.activeSelf != showHm) hitMarkerRoot.gameObject.SetActive(showHm);
                if (showHm)
                {
                    float k = hm / 0.28f;
                    float sc = Mathf.Lerp(1.22f, 0.92f, k);
                    hitMarkerRoot.localScale = new Vector3(sc, sc, 1f);
                    if (hitMarkerImage != null)
                    {
                        Color hc = TacticalAimHud.HitColor;
                        hc.a *= Mathf.Clamp01(k * 1.4f);
                        hitMarkerImage.color = hc;
                    }
                }
            }

            // 5. Player HP bar + numeric / crisp off-white NEUTRALIZED status
            bool neut = local.IsDisplayNeutralized;
            int hp = local.DisplayCurrentHp;
            int maxHp = Mathf.Max(1, local.DisplayMaxHp);
            float hp01 = local.DisplayHealth01;
            if (hpFillBar != null)
            {
                hpFillBar.rectTransform.localScale = new Vector3(hp01, 1f, 1f);
                hpFillBar.color = neut ? NeutBarCol : TacticalAimHud.EvaluateHpBarColor(hp01);
            }
            if (hpText != null && (hp != _lastHp || neut != _lastNeut))
            {
                _lastHp = hp;
                _lastNeut = neut;
                if (neut)
                {
                    hpText.text = "NEUTRALIZED";
                    hpText.color = NeutTextCol;
                }
                else
                {
                    _sb.Clear();
                    _sb.Append(hp).Append(" / ").Append(maxHp);
                    hpText.text = _sb.ToString();
                    hpText.color = Color.white;
                }
            }

            // 6. Authoritative target/enemy-vehicle HP bar above reticle
            if (targetHpRoot != null)
            {
                uint tgtId = session.LastClientHitEntityId;
                int tCur = 0, tMax = 1;
                bool tNeut = false;
                bool showTgt = session.LastClientHitShowTimer > 0.01f &&
                               session.TryGetAuthoritativeEntityHealth(tgtId, out tCur, out tMax, out tNeut, out _);
                if (targetHpRoot.activeSelf != showTgt) targetHpRoot.SetActive(showTgt);
                if (showTgt)
                {
                    float t01 = tMax > 0 ? Mathf.Clamp01((float)tCur / tMax) : 0f;
                    if (targetHpFillBar != null)
                    {
                        targetHpFillBar.rectTransform.localScale = new Vector3(t01, 1f, 1f);
                        targetHpFillBar.color = tNeut ? NeutBarCol : TacticalAimHud.EvaluateHpBarColor(t01);
                    }
                    if (targetHpText != null && (tCur != _lastTgtHp || tNeut != _lastTgtNeut))
                    {
                        _lastTgtHp = tCur;
                        _lastTgtNeut = tNeut;
                        if (tNeut)
                        {
                            targetHpText.text = "NEUTRALIZED";
                            targetHpText.color = NeutTextCol;
                        }
                        else
                        {
                            _sb.Clear();
                            _sb.Append(tCur).Append(" / ").Append(tMax);
                            targetHpText.text = _sb.ToString();
                            targetHpText.color = new Color(0.95f, 0.97f, 0.99f, 0.95f);
                        }
                    }
                }
                else
                {
                    _lastTgtHp = -1;
                }
            }

            // 7. Damage popup (-250) & subtle received-damage vignette
            if (damagePopupText != null)
            {
                bool showPop = local.ClientDamagePopupTimer > 0.01f && local.ClientLastDamageDealt > 0;
                if (damagePopupText.gameObject.activeSelf != showPop) damagePopupText.gameObject.SetActive(showPop);
                if (showPop)
                {
                    if (local.ClientLastDamageDealt != _lastPopupDmg)
                    {
                        _lastPopupDmg = local.ClientLastDamageDealt;
                        _sb.Clear();
                        _sb.Append('-').Append(_lastPopupDmg);
                        damagePopupText.text = _sb.ToString();
                    }
                    float k = Mathf.Clamp01(local.ClientDamagePopupTimer / 0.65f);
                    damagePopupText.rectTransform.anchoredPosition = new Vector2(0f, Mathf.Lerp(58f, 34f, k));
                    damagePopupText.color = new Color(1f, 0.84f, 0.32f, Mathf.Clamp01(k * 1.4f));
                }
                else _lastPopupDmg = -1;
            }

            if (damageVignette != null)
            {
                bool showVig = local.ClientDamageReceivedTimer > 0.01f;
                if (damageVignette.gameObject.activeSelf != showVig) damageVignette.gameObject.SetActive(showVig);
                if (showVig)
                {
                    float kv = Mathf.Clamp01(local.ClientDamageReceivedTimer / 0.45f);
                    damageVignette.color = new Color(0.85f, 0.14f, 0.10f, kv * 0.36f);
                }
            }

            // 8. Clean minimal corner labels + optional F9 diagnostics panel
            _cornerTimer += dt;
            if (_cornerTimer >= 0.12f)
            {
                _cornerTimer = 0f;
                string viewLabel = aimCamera != null && aimCamera.ViewMode == TrackedAimViewMode.Gunner ? "Gunner" : "Third-Person";
                if (cornerTopText != null)
                {
                    _sb.Clear();
                    _sb.Append("IronFrontier v").Append(Application.version).Append("  ·  ").Append(viewLabel)
                       .Append("  ·  Team ").Append(local.TeamId);
#if UNITY_EDITOR || DEBUG
                    _sb.Append("  ·  [F9] Diagnostics");
#endif
                    cornerTopText.text = _sb.ToString();
                }
                if (cornerSpeedText != null)
                {
                    _sb.Clear();
                    _sb.Append((vSnap.IsValid ? vSnap.Vehicle.SpeedKmh : 0f).ToString("F0")).Append(" km/h");
                    cornerSpeedText.text = _sb.ToString();
                }
                if (cornerStatsText != null)
                {
                    int shotsShown = session.IsServer ? session.TotalShotsFired : local.ClientConfirmedShots;
                    int hitsShown = session.IsServer ? session.TotalHitsScored : local.ClientConfirmedHits;
                    _sb.Clear();
                    _sb.Append("Shots ").Append(shotsShown).Append("  ·  Hits ").Append(hitsShown);
                    cornerStatsText.text = _sb.ToString();
                }
                if (_f9Open && f9DiagText != null && vehicleSession != null)
                {
                    string rtt = vehicleSession.TryGetCurrentRttMs(out long rttMs) ? $"{rttMs} ms" : "N/A";
                    _sb.Clear();
                    _sb.Append("CombatNet Diagnostics [F9]\n")
                       .Append("Role: ").Append(vehicleSession.Role).Append(" | Players: ").Append(vehicleSession.ConnectedPlayerCount).Append('/').Append(vehicleSession.MaxPlayers).Append('\n')
                       .Append("RTT: ").Append(rtt).Append(" | Entity: ").Append(local.CombatEntityId).Append(" (Team ").Append(local.TeamId).Append(")\n")
                       .Append("HP: ").Append(local.DisplayCurrentHp).Append('/').Append(local.DisplayMaxHp).Append(" | Epoch: ").Append(session.ArenaResetEpoch).Append('\n')
                       .Append("Host TX: ").Append(session.AggregateHostTxBytes).Append(" B | Dmg: ").Append(session.TotalDamageDealt).Append('\n')
                       .Append("Neut Tgt/Veh: ").Append(session.TargetsNeutralized).Append('/').Append(session.VehiclesNeutralized).Append('\n')
                       .Append("Host [F5]: Reset Arena | [Shift]: View | [RMB]: Look");
                    f9DiagText.text = _sb.ToString();
                }
            }
        }

        private static Vector3 ProjectClamped(Camera cam, Vector3 worldPos, out bool clamped)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            const float pad = 28f;
            clamped = false;
            if (sp.z < 0.05f) { clamped = true; sp.x = Screen.width - sp.x; sp.y = Screen.height - sp.y; }
            float cx = Mathf.Clamp(sp.x, pad, Mathf.Max(pad, Screen.width - pad));
            float cy = Mathf.Clamp(sp.y, pad, Mathf.Max(pad, Screen.height - pad));
            if (Mathf.Abs(cx - sp.x) > 0.5f || Mathf.Abs(cy - sp.y) > 0.5f) clamped = true;
            return new Vector3(cx, cy, 0f);
        }

        private static Sprite BuildDotSprite(out Texture2D tex, int size)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            float half = (size - 1) * 0.5f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half));
                float core = Mathf.Clamp01(4.8f - d + 0.7f);
                float sh = Mathf.Clamp01(7.8f - d + 0.8f);
                float sA = sh * ShadowCol.a;
                float outA = core + sA * (1f - core);
                byte v = outA > 0.001f ? (byte)Mathf.RoundToInt(Mathf.Clamp01(core / outA) * 255f) : (byte)0;
                px[y * size + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(Mathf.Clamp01(outA) * 255f));
            }
            tex.SetPixels32(px); tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite BuildHitMarkerSprite(out Texture2D tex, int size)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            float half = (size - 1) * 0.5f;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x - half, dy = y - half;
                float u = Mathf.Abs(dx * 0.7071f + dy * 0.7071f);
                float v = Mathf.Abs(-dx * 0.7071f + dy * 0.7071f);
                float c1 = Mathf.Clamp01(u - 13.4f) * Mathf.Clamp01(29.6f - u) * Mathf.Clamp01(2.2f - v);
                float c2 = Mathf.Clamp01(v - 13.4f) * Mathf.Clamp01(29.6f - v) * Mathf.Clamp01(2.2f - u);
                float core = Mathf.Max(c1, c2);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(core) * 255f));
            }
            tex.SetPixels32(px); tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite BuildVignetteSprite(out Texture2D tex, int size)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float edge = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                    float m = Mathf.Clamp01((edge - 0.55f) / 0.45f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(m * m * 255f));
                }
            }
            tex.SetPixels32(px); tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
