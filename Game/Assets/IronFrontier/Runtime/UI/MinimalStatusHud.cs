using System.Text;
using IronFrontier.Input;
using IronFrontier.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Minimal uGUI status HUD for FoundationTest (IF-002) and EnvironmentTest (IF-003).
    /// Zero per-frame string formatting: base text updates only on state change, and optional
    /// performance diagnostics refresh on a modest fixed interval using a reusable StringBuilder.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MinimalStatusHud : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private Text statusText;
        [SerializeField] private EnvironmentBenchmarkRunner benchmarkRunner;

        [Header("Labels")]
        [SerializeField] private string versionLabel = "IronFrontier v0.02";
        [SerializeField] private string sceneLabel = "Foundation Test";

        [Header("Optional Diagnostics (IF-003)")]
        [SerializeField] private bool showDiagnostics;
        [SerializeField] [Min(0.1f)] private float diagnosticsRefreshInterval = 0.5f;

        private readonly StringBuilder _builder = new StringBuilder(256);
        private bool _initialized;
        private bool _lastPaused;
        private bool _lastHasFocus;
        private BenchmarkState _lastBenchmarkState;
        private float _diagAccumTime;
        private int _diagFrameCount;
        private float _lastFps;
        private float _lastFrameMs;

        public bool ShowDiagnostics => showDiagnostics;
        public string VersionLabel => versionLabel;
        public string SceneLabel => sceneLabel;

        public void Configure(PlayerInputReader reader, Text textComponent)
        {
            inputReader = reader;
            statusText = textComponent;
            _initialized = false;
            RefreshDisplay(force: true);
        }

        public void ConfigureEnvironmentMode(
            PlayerInputReader reader,
            Text textComponent,
            EnvironmentBenchmarkRunner runner,
            string version = "IronFrontier v0.04",
            string scene = "Environment Test",
            bool enableDiagnostics = true,
            float refreshInterval = 0.5f)
        {
            inputReader = reader;
            statusText = textComponent;
            benchmarkRunner = runner;
            versionLabel = version;
            sceneLabel = scene;
            showDiagnostics = enableDiagnostics;
            diagnosticsRefreshInterval = Mathf.Max(0.1f, refreshInterval);
            _initialized = false;
            RefreshDisplay(force: true);
        }

        public void SetDiagnosticsVisible(bool visible)
        {
            if (showDiagnostics == visible)
            {
                return;
            }

            showDiagnostics = visible;
            RefreshDisplay(force: true);
        }

        private void OnEnable()
        {
            _initialized = false;
            _diagAccumTime = 0f;
            _diagFrameCount = 0;
            RefreshDisplay(force: true);
        }

        private void LateUpdate()
        {
            if (showDiagnostics)
            {
                _diagAccumTime += Time.unscaledDeltaTime;
                _diagFrameCount++;

                if (_diagAccumTime >= diagnosticsRefreshInterval)
                {
                    _lastFps = _diagFrameCount / _diagAccumTime;
                    _lastFrameMs = (_diagAccumTime / _diagFrameCount) * 1000f;
                    _diagAccumTime = 0f;
                    _diagFrameCount = 0;
                    RefreshDisplay(force: true);
                    return;
                }
            }

            RefreshDisplay(force: false);
        }

        private void RefreshDisplay(bool force)
        {
            if (statusText == null)
            {
                return;
            }

            bool paused = inputReader != null && inputReader.IsPaused;
            bool hasFocus = inputReader == null || inputReader.HasFocus;
            BenchmarkState benchState = benchmarkRunner != null ? benchmarkRunner.State : BenchmarkState.Idle;

            if (!force &&
                _initialized &&
                paused == _lastPaused &&
                hasFocus == _lastHasFocus &&
                benchState == _lastBenchmarkState)
            {
                return;
            }

            _initialized = true;
            _lastPaused = paused;
            _lastHasFocus = hasFocus;
            _lastBenchmarkState = benchState;

            _builder.Clear();
            _builder.AppendLine(versionLabel);
            _builder.AppendLine(sceneLabel);

            if (!hasFocus)
            {
                _builder.AppendLine("State: Unfocused");
            }
            else if (paused)
            {
                _builder.AppendLine("State: Paused");
            }
            else
            {
                _builder.AppendLine("State: Input Active");
            }

            _builder.AppendLine();
            _builder.AppendLine("WASD: Move");
            _builder.AppendLine("Mouse: Orbit");
            _builder.AppendLine("Scroll: Zoom");
            _builder.Append("Escape: Pause/Resume");

            if (showDiagnostics)
            {
                _builder.AppendLine();
                _builder.AppendLine();
                _builder.Append("FPS: ");
                _builder.Append(Mathf.RoundToInt(_lastFps));
                _builder.Append(" | Frame: ");
                _builder.Append(_lastFrameMs.ToString("F1"));
                _builder.AppendLine(" ms");

                _builder.Append("Benchmark: ");
                _builder.AppendLine(benchState.ToString());
                _builder.Append("F9: Start | F10: Cancel");
            }

            statusText.text = _builder.ToString();
        }
    }
}
