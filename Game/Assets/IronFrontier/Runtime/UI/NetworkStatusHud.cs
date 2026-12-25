using System.Text;
using IronFrontier.Input;
using IronFrontier.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Minimal uGUI diagnostic & session control overlay for IF-004 NetworkTest.
    /// Refreshes text at a modest 0.25 s interval to avoid per-frame string churn.
    /// Keeps cursor unlocked while disconnected or locally paused so Host/Client/Disconnect buttons stay clickable.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetworkStatusHud : MonoBehaviour
    {
        [SerializeField] private NetworkSessionController sessionController;
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private Text statusText;
        [SerializeField] private Button hostButton;
        [SerializeField] private Button clientButton;
        [SerializeField] private Button disconnectButton;
        [SerializeField] [Min(0.1f)] private float refreshIntervalSeconds = 0.25f;

        private readonly StringBuilder _sb = new StringBuilder(384);
        private float _refreshTimer;

        public Text StatusText => statusText;

        public void Configure(
            NetworkSessionController session,
            PlayerInputReader reader,
            Text text,
            Button hostBtn,
            Button clientBtn,
            Button disconnectBtn)
        {
            sessionController = session;
            inputReader = reader;
            statusText = text;
            hostButton = hostBtn;
            clientButton = clientBtn;
            disconnectButton = disconnectBtn;
            WireButtons();
            RefreshDisplay();
        }

        private void Awake()
        {
            WireButtons();
        }

        private void OnEnable()
        {
            _refreshTimer = 0f;
            RefreshDisplay();
        }

        private void Update()
        {
            if (!Application.isBatchMode && sessionController != null &&
                (sessionController.Role == NetworkSessionRole.Disconnected ||
                 (inputReader != null && !inputReader.IsInputActive)))
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            _refreshTimer += Time.unscaledDeltaTime;
            if (_refreshTimer >= refreshIntervalSeconds)
            {
                _refreshTimer = 0f;
                RefreshDisplay();
            }
        }

        private void WireButtons()
        {
            if (hostButton != null)
            {
                hostButton.onClick.RemoveListener(OnHostClicked);
                hostButton.onClick.AddListener(OnHostClicked);
            }

            if (clientButton != null)
            {
                clientButton.onClick.RemoveListener(OnClientClicked);
                clientButton.onClick.AddListener(OnClientClicked);
            }

            if (disconnectButton != null)
            {
                disconnectButton.onClick.RemoveListener(OnDisconnectClicked);
                disconnectButton.onClick.AddListener(OnDisconnectClicked);
            }
        }

        private void OnHostClicked()
        {
            sessionController?.StartHost();
            RefreshDisplay();
        }

        private void OnClientClicked()
        {
            sessionController?.StartClient();
            RefreshDisplay();
        }

        private void OnDisconnectClicked()
        {
            sessionController?.Disconnect();
            RefreshDisplay();
        }

        public void RefreshDisplay()
        {
            if (statusText == null)
            {
                return;
            }

            _sb.Clear();
            _sb.AppendLine("IronFrontier v0.04");
            _sb.AppendLine("Network Test (Loopback)");

            if (sessionController == null)
            {
                _sb.Append("Session: Unavailable");
                statusText.text = _sb.ToString();
                return;
            }

            NetworkSessionRole role = sessionController.Role;
            bool connected = role == NetworkSessionRole.Host || role == NetworkSessionRole.Client;
            NetworkVehicleAuthority local = sessionController.LocalVehicle;

            _sb.Append("Status: ").AppendLine(role.ToString());
            _sb.Append("Endpoint: 127.0.0.1:").Append(sessionController.Port).AppendLine();
            _sb.Append("Local ClientId: ").Append(sessionController.LocalClientId).AppendLine();
            _sb.Append("Players: ").Append(sessionController.ConnectedPlayerCount)
               .Append(" / ").Append(sessionController.MaxPlayers).AppendLine();
            _sb.Append("Local Vehicle: ").AppendLine(local != null ? $"Owned (id={local.NetworkObjectId})" : "None");
            _sb.Append("Server Tick: ").Append(local != null ? local.ServerTick : 0).AppendLine();
            _sb.Append("Last Seq: ").Append(local != null ? local.LastProcessedSequence : 0).AppendLine();
            _sb.Append("Rejected Cmds: ").Append(sessionController.TotalRejectedCommands).AppendLine();
            _sb.Append("RTT: ").Append(sessionController.CurrentRttMs).AppendLine(" ms");

            if (inputReader != null)
            {
                string inputLabel = inputReader.IsPaused ? "Paused (Escape)" : (inputReader.IsInputActive ? "Active" : "Unfocused");
                _sb.Append("Input: ").AppendLine(inputLabel);
            }

            if (!string.IsNullOrEmpty(sessionController.LastError))
            {
                _sb.Append("Note: ").AppendLine(sessionController.LastError);
            }

            _sb.AppendLine();
            _sb.Append("WASD: Drive/Turn | Mouse: Orbit | Esc: Cursor");
            statusText.text = _sb.ToString();

            if (hostButton != null) hostButton.interactable = role == NetworkSessionRole.Disconnected;
            if (clientButton != null) clientButton.interactable = role == NetworkSessionRole.Disconnected;
            if (disconnectButton != null) disconnectButton.interactable = connected || role == NetworkSessionRole.Connecting;
        }
    }
}
