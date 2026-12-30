using System.Text;
using IronFrontier.Presentation;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Minimal combat interaction HUD for IF-010 / v0.18 (CombatTest.unity).
    /// Displays Ready / Reloading state, reload progress bar, shot &amp; hit counters,
    /// transient hit confirmation banner, pool count, and concise control hints.
    /// Zero combat damage, HP, wreck, or Phase 3+ UI redesign elements.
    /// </summary>
    [DefaultExecutionOrder(210)]
    [DisallowMultipleComponent]
    public sealed class CombatInteractionHud : MonoBehaviour
    {
        private static readonly Color ReadyColor = new Color(0.28f, 0.90f, 0.42f, 1f);
        private static readonly Color ReloadingColor = new Color(0.96f, 0.68f, 0.22f, 1f);
        private static readonly Color BlockedColor = new Color(0.92f, 0.34f, 0.28f, 1f);

        [SerializeField] private CombatTrainingController combatController;
        [SerializeField] private VehicleAudioVfxDiagnosticsHud diagnosticsHud;
        [SerializeField] private Text statusText;
        [SerializeField] private Image reloadFillBar;
        [SerializeField] private Text hitBannerText;
        [SerializeField] private float refreshIntervalSeconds = 0.05f;

        private readonly StringBuilder _sb = new StringBuilder(192);
        private float _refreshTimer;
        private GameObject _spectatorBannerRoot;
        private Text _spectatorTitleText;
        private Text _spectatorSubText;
        public bool IsOfflineSpectatorBannerVisible => _spectatorBannerRoot != null && _spectatorBannerRoot.activeSelf;

        public string CurrentStatusText => statusText != null ? statusText.text : string.Empty;
        public string CurrentHitBannerText => hitBannerText != null && hitBannerText.gameObject.activeSelf ? hitBannerText.text : string.Empty;
        public float CurrentReloadFill01 => reloadFillBar != null ? reloadFillBar.rectTransform.localScale.x : 0f;

        public void Configure(
            CombatTrainingController controller,
            VehicleAudioVfxDiagnosticsHud diagHud,
            Text label,
            Image reloadBar,
            Text hitBanner)
        {
            combatController = controller;
            diagnosticsHud = diagHud;
            statusText = label;
            reloadFillBar = reloadBar;
            hitBannerText = hitBanner;
            BindUiBlockCheck();
        }

        private void Awake()
        {
            if (combatController == null) combatController = FindAnyObjectByType<CombatTrainingController>();
            if (diagnosticsHud == null) diagnosticsHud = FindAnyObjectByType<VehicleAudioVfxDiagnosticsHud>();
            BindUiBlockCheck();
            EnsureOfflineSpectatorBanner();
        }

        private void EnsureOfflineSpectatorBanner()
        {
            if (_spectatorBannerRoot != null) return;
            Canvas canvas = GetComponentInParent<Canvas>();
            Transform parent = canvas != null ? canvas.transform : transform;
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _spectatorBannerRoot = new GameObject("OfflineSpectatorBanner", typeof(RectTransform), typeof(Image));
            _spectatorBannerRoot.transform.SetParent(parent, false);
            var bg = _spectatorBannerRoot.GetComponent<Image>();
            bg.color = new Color(0.05f, 0.07f, 0.10f, 0.78f);
            bg.raycastTarget = false;
            var rt = bg.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -24f);
            rt.sizeDelta = new Vector2(440f, 58f);

            var tGo = new GameObject("Title", typeof(RectTransform), typeof(Text));
            tGo.transform.SetParent(_spectatorBannerRoot.transform, false);
            _spectatorTitleText = tGo.GetComponent<Text>();
            _spectatorTitleText.font = font;
            _spectatorTitleText.fontSize = 15;
            _spectatorTitleText.fontStyle = FontStyle.Bold;
            _spectatorTitleText.alignment = TextAnchor.MiddleCenter;
            _spectatorTitleText.color = new Color(1.0f, 0.85f, 0.35f, 1f);
            _spectatorTitleText.raycastTarget = false;
            var trt = _spectatorTitleText.rectTransform;
            trt.anchorMin = new Vector2(0f, 0.45f); trt.anchorMax = new Vector2(1f, 1f); trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;

            var sGo = new GameObject("Sub", typeof(RectTransform), typeof(Text));
            sGo.transform.SetParent(_spectatorBannerRoot.transform, false);
            _spectatorSubText = sGo.GetComponent<Text>();
            _spectatorSubText.font = font;
            _spectatorSubText.fontSize = 13;
            _spectatorSubText.alignment = TextAnchor.MiddleCenter;
            _spectatorSubText.color = Color.white;
            _spectatorSubText.raycastTarget = false;
            var srt = _spectatorSubText.rectTransform;
            srt.anchorMin = new Vector2(0f, 0f); srt.anchorMax = new Vector2(1f, 0.52f); srt.offsetMin = Vector2.zero; srt.offsetMax = Vector2.zero;
            _spectatorBannerRoot.SetActive(false);
        }

        private void BindUiBlockCheck()
        {
            if (combatController != null && diagnosticsHud != null)
            {
                combatController.SetExternalUiBlockCheck(diagnosticsHud.IsPointerOverOverlay);
            }
        }

        private void LateUpdate()
        {
            if (combatController == null) return;
            _refreshTimer += Time.unscaledDeltaTime;
            if (_refreshTimer < refreshIntervalSeconds) return;
            _refreshTimer = 0f;
            RefreshNow();
        }

        public void RefreshNow()
        {
            if (combatController == null || combatController.WeaponSim == null) return;
            CombatStateSnapshot s = combatController.CurrentSnapshot;
            if (!s.IsValid) return;

            if (reloadFillBar != null)
            {
                reloadFillBar.rectTransform.localScale = new Vector3(Mathf.Clamp01(s.ReloadProgress01), 1f, 1f);
                reloadFillBar.color = s.ReloadState == ReloadState.Ready
                    ? ReadyColor
                    : (s.ReloadState == ReloadState.Reloading ? ReloadingColor : BlockedColor);
            }

            if (statusText != null)
            {
                _sb.Clear();
                _sb.Append("COMBAT TRAINING (IF-010)\n");
                _sb.Append("Weapon: ");
                switch (s.ReloadState)
                {
                    case ReloadState.Ready:
                        _sb.Append("READY");
                        break;
                    case ReloadState.Reloading:
                        _sb.Append("RELOADING ").Append(s.ReloadRemainingSeconds.ToString("F1")).Append("s");
                        break;
                    default:
                        _sb.Append("DISABLED");
                        break;
                }
                if (s.LastFireRejectReason == FireRejectReason.BarrelObstructed) _sb.Append(" | OBS BLOCKED");
                else if (s.LastFireRejectReason == FireRejectReason.PoolExhausted) _sb.Append(" | POOL FULL");
                _sb.Append('\n');
                _sb.Append("Shots: ").Append(s.ShotsFired).Append(" | Hits: ").Append(s.HitsScored);
                _sb.Append(" | Pool: ").Append(s.ActiveProjectileCount).Append('/').Append(s.PoolCapacity).Append('\n');
                _sb.Append("LMB Fire (from O Barrel) | F5 Reset");
                statusText.text = _sb.ToString();
            }

            if (hitBannerText != null)
            {
                bool showHit = combatController.LastHitBannerRemaining > 0f &&
                               combatController.LastHitKind == CombatHitKind.TrainingTarget;
                if (hitBannerText.gameObject.activeSelf != showHit)
                {
                    hitBannerText.gameObject.SetActive(showHit);
                }
                if (showHit)
                {
                    hitBannerText.text = $"HIT! Target #{combatController.LastHitTargetId} ({combatController.LastHitDistanceM:F0} m)";
                }
            }

            if (_spectatorBannerRoot != null)
            {
                bool showSpec = combatController.IsOfflineSpectating || combatController.PlayerLifecycle.IsDestroyedOrRespawning;
                if (_spectatorBannerRoot.activeSelf != showSpec) _spectatorBannerRoot.SetActive(showSpec);
                if (showSpec)
                {
                    _spectatorTitleText.text = $"SPECTATING · {combatController.GetOfflineSpectatedLabel()}";
                    string respawnStr = combatController.ActiveRespawnPolicy.respawnEnabled
                        ? (combatController.PlayerLifecycle.State == VehicleLifecycleState.Respawning
                            ? "RESPAWNING (waiting for clear spawn)"
                            : $"RESPAWN IN {combatController.PlayerLifecycle.RespawnRemainingSeconds:F1} s")
                        : "NO RESPAWN (F5 Reset)";
                    _spectatorSubText.text = $"[Q / E] Switch Target  ·  {respawnStr}";
                }
            }
        }
    }
}
