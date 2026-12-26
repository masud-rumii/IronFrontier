using IronFrontier.Presentation;
using IronFrontier.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Minimal development telemetry HUD for VehicleDynamicsTest (IF-006 / v0.10).
    /// Displays speed, mode, engine load, L/R track speeds, ground surface/inclination,
    /// hull pitch/roll, grounded wheel count, and 12 suspension compression indicator bars.
    /// Throttled to ~10 Hz (0.1 s). Zero production menus or decorative UI.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrackedTelemetryHud : MonoBehaviour
    {
        [SerializeField] private TrackedVehicleAdapter vehicle;
        [SerializeField] private Text summaryText;
        [SerializeField] private Image[] wheelBars = new Image[TrackedVehicleProfile.TotalWheelCount];
        [SerializeField] private float refreshIntervalSeconds = 0.1f;

        private float _timer;
        private readonly System.Text.StringBuilder _sb = new System.Text.StringBuilder(320);

        public void Configure(TrackedVehicleAdapter adapter, Text label, Image[] bars)
        {
            vehicle = adapter;
            summaryText = label;
            wheelBars = bars;
            RefreshNow();
        }

        private void Update()
        {
            _timer += Time.unscaledDeltaTime;
            if (_timer >= refreshIntervalSeconds)
            {
                _timer = 0f;
                RefreshNow();
            }
        }

        public void RefreshNow()
        {
            if (vehicle == null || vehicle.Simulator == null)
            {
                return;
            }

            TrackedVehicleStateSnapshot s = vehicle.CurrentState;
            float travel = Mathf.Max(0.01f, vehicle.Simulator.Profile.suspensionTravelM);

            if (summaryText != null)
            {
                _sb.Clear();
                _sb.AppendLine("IronFrontier v0.10");
                _sb.AppendLine("Vehicle Dynamics Test");
                _sb.Append("Speed: ").Append(s.SpeedKmh.ToString("F1")).Append(" km/h | Mode: ").Append(s.DriveMode).Append('\n');
                _sb.Append("Engine Load: ").Append((s.EngineLoad * 100f).ToString("F0")).Append("% | Grounded: ").Append(s.GroundedWheelCount).Append("/12\n");
                _sb.Append("Tracks L/R: ").Append(s.LeftTrackSpeedMps.ToString("F2")).Append(" / ").Append(s.RightTrackSpeedMps.ToString("F2")).Append(" m/s\n");
                _sb.Append("Surface: ").Append(s.DominantSurface).Append(" | Grade: ").Append(s.GroundInclinationDegrees.ToString("F1")).Append(" deg\n");
                _sb.Append("Pitch/Roll: ").Append(s.PitchDegrees.ToString("F1")).Append(" / ").Append(s.RollDegrees.ToString("F1")).Append(" deg\n");
                _sb.Append("Controls: WASD Drive | Space Brake | R Reset | Esc Pause");
                summaryText.text = _sb.ToString();
            }

            if (wheelBars != null)
            {
                for (int i = 0; i < wheelBars.Length && i < TrackedVehicleProfile.TotalWheelCount; i++)
                {
                    Image img = wheelBars[i];
                    if (img == null) continue;
                    bool grounded = s.Wheels.IsGrounded(i);
                    float ratio = grounded ? Mathf.Clamp01(s.Wheels.GetCompression(i) / travel) : 0f;
                    img.rectTransform.localScale = new Vector3(1f, Mathf.Max(0.08f, ratio), 1f);
                    img.color = grounded
                        ? Color.Lerp(new Color(0.28f, 0.72f, 0.36f), new Color(0.92f, 0.65f, 0.22f), ratio)
                        : new Color(0.45f, 0.45f, 0.48f);
                }
            }
        }
    }
}
