using IronFrontier.Input;
using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Minimal uGUI status HUD for IF-002 Foundation Test.
    /// Rebuilds the displayed string only when pause or focus state changes (no per-frame allocs).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MinimalStatusHud : MonoBehaviour
    {
        private const string ActiveText =
            "IronFrontier v0.02\n" +
            "Foundation Test\n" +
            "State: Input Active\n\n" +
            "WASD: Move\n" +
            "Mouse: Orbit\n" +
            "Scroll: Zoom\n" +
            "Escape: Pause/Resume";

        private const string PausedText =
            "IronFrontier v0.02\n" +
            "Foundation Test\n" +
            "State: Paused\n\n" +
            "WASD: Move\n" +
            "Mouse: Orbit\n" +
            "Scroll: Zoom\n" +
            "Escape: Pause/Resume";

        private const string UnfocusedText =
            "IronFrontier v0.02\n" +
            "Foundation Test\n" +
            "State: Unfocused\n\n" +
            "WASD: Move\n" +
            "Mouse: Orbit\n" +
            "Scroll: Zoom\n" +
            "Escape: Pause/Resume";

        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] private Text statusText;

        private bool _initialized;
        private bool _lastPaused;
        private bool _lastHasFocus;

        public void Configure(PlayerInputReader reader, Text textComponent)
        {
            inputReader = reader;
            statusText = textComponent;
            _initialized = false;
            RefreshDisplay(force: true);
        }

        private void OnEnable()
        {
            _initialized = false;
            RefreshDisplay(force: true);
        }

        private void LateUpdate()
        {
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

            if (!force && _initialized && paused == _lastPaused && hasFocus == _lastHasFocus)
            {
                return;
            }

            _initialized = true;
            _lastPaused = paused;
            _lastHasFocus = hasFocus;

            if (!hasFocus)
            {
                statusText.text = UnfocusedText;
            }
            else if (paused)
            {
                statusText.text = PausedText;
            }
            else
            {
                statusText.text = ActiveText;
            }
        }
    }
}
