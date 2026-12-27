using System.Text;
using IronFrontier.Networking;
using IronFrontier.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Minimal development HUD for TrackedNetworkTest (IF-007 / v0.12).
    /// Exposes loopback Host / Client / Disconnect buttons and 0.25 s throttled diagnostics.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrackedNetworkStatusHud : MonoBehaviour
    {
        [SerializeField] private TrackedNetworkSessionController session;
        [SerializeField] private TrackedAimHud aimHud;
        [SerializeField] private TrackedAimCameraController aimCamera;
        [SerializeField] private Text statusText;
        [SerializeField] private Button hostButton;
        [SerializeField] private Button clientButton;
        [SerializeField] private Button disconnectButton;
        [SerializeField] private float refreshIntervalSeconds = 0.25f;

        private readonly StringBuilder _sb = new StringBuilder(384);
        private float _timer;

        public void Configure(
            TrackedNetworkSessionController controller,
            Text label,
            Button hostBtn,
            Button clientBtn,
            Button disconnectBtn,
            TrackedAimHud hud = null,
            TrackedAimCameraController cam = null)
        {
            session = controller;
            statusText = label;
            hostButton = hostBtn;
            clientButton = clientBtn;
            disconnectButton = disconnectBtn;
            aimHud = hud;
            aimCamera = cam;
            BindButtons();
        }

        private void OnEnable()
        {
            if (session != null)
            {
                session.LocalVehicleChanged += HandleLocalVehicleChanged;
                HandleLocalVehicleChanged(session.LocalVehicle);
            }
        }

        private void OnDisable()
        {
            if (session != null)
            {
                session.LocalVehicleChanged -= HandleLocalVehicleChanged;
            }
        }

        private void HandleLocalVehicleChanged(TrackedNetworkVehicleAuthority vehicle)
        {
            if (aimHud == null) return;
            if (vehicle != null)
            {
                aimHud.SetExternalProviders(
                    aimCamera,
                    () => vehicle.PresentedState,
                    () => (vehicle.ActualBarrelAimWorldPoint, vehicle.BarrelObstructed, vehicle.BarrelObstructionDistanceM));
            }
            else
            {
                aimHud.ClearExternalProviders();
            }
        }

        private void Start()
        {
            BindButtons();
            Refresh();
        }

        private void BindButtons()
        {
            if (hostButton != null)
            {
                hostButton.onClick.RemoveAllListeners();
                hostButton.onClick.AddListener(() => { if (session != null) session.StartHostSession(); });
            }
            if (clientButton != null)
            {
                clientButton.onClick.RemoveAllListeners();
                clientButton.onClick.AddListener(() => { if (session != null) session.StartClientSession(); });
            }
            if (disconnectButton != null)
            {
                disconnectButton.onClick.RemoveAllListeners();
                disconnectButton.onClick.AddListener(() => { if (session != null) session.ShutdownSession(); });
            }
        }

        private void Update()
        {
            _timer += Time.unscaledDeltaTime;
            if (_timer >= refreshIntervalSeconds)
            {
                _timer = 0f;
                Refresh();
            }
        }

        public void Refresh()
        {
            if (statusText == null || session == null) return;
            _sb.Clear();
            _sb.Append("IronFrontier v").Append(Application.version).AppendLine(" | TrackedNetworkTest (127.0.0.1:7777)");
            _sb.Append("Role: ").Append(session.Role)
               .Append(" | Players: ").Append(session.ConnectedPlayerCount).Append('/').Append(session.MaxPlayers)
               .Append(" | Vehicles: ").Append(session.SpawnedVehicleCount).Append('\n');
            _sb.Append("RTT: ").Append(session.TryGetCurrentRttMs(out long rtt) ? $"{rtt} ms" : "N/A")
               .Append(" | App TX/RX: ").Append(session.AppTxBytesPerSec.ToString("F0")).Append(" / ").Append(session.AppRxBytesPerSec.ToString("F0")).Append(" B/s\n");
            _sb.Append("Rejected: ").Append(session.TotalRejectedCommands)
               .Append(" | Max Ov: ").Append(session.MaxAuthoritativeOverlapMeters.ToString("F4")).Append(" m")
               .Append(" | Errs: ").Append(session.UnhandledErrorCount).Append('\n');
            _sb.Append("Status: ").Append(session.LastStatusMessage);
            statusText.text = _sb.ToString();
        }
    }
}
