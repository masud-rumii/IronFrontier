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
        }
    }
}
