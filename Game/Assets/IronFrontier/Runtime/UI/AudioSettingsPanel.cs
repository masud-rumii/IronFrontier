using IronFrontier.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace IronFrontier.UI
{
    /// <summary>
    /// Lightweight persistent audio/voice/camera-shake settings overlay (AUD-004, VOICE-004, CAM-003).
    /// Press O to toggle; hidden by default so MinimalDynamic stays completely unobstructed.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AudioSettingsPanel : MonoBehaviour
    {
        [SerializeField] private VehicleAudioMixer vehicleMixer;
        [SerializeField] private CombatAudioCoordinator combatAudio;
        [SerializeField] private CrewVoiceCoordinator crewVoice;
        [SerializeField] private TrackedAimCameraController aimCamera;

        private readonly AudioSettingsModel _model = new AudioSettingsModel();
        private bool _visible;

        public AudioSettingsModel Settings => _model;
        public bool IsVisible => _visible;

        private void Start()
        {
            if (vehicleMixer == null) vehicleMixer = FindAnyObjectByType<VehicleAudioMixer>();
            if (combatAudio == null) combatAudio = FindAnyObjectByType<CombatAudioCoordinator>();
            if (crewVoice == null) crewVoice = FindAnyObjectByType<CrewVoiceCoordinator>();
            if (aimCamera == null) aimCamera = FindAnyObjectByType<TrackedAimCameraController>();
            _model.LoadFromPlayerPrefs();
            _model.ApplyTo(vehicleMixer, combatAudio, crewVoice, aimCamera);
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.oKey.wasPressedThisFrame)
            {
                _visible = !_visible;
            }
        }

        private void OnGUI()
        {
            if (!_visible) return;
            var box = new Rect(Screen.width - 300f, 52f, 282f, 286f);
            GUI.Box(box, "Audio & Camera Settings [O]");
            GUILayout.BeginArea(new Rect(box.x + 12f, box.y + 26f, box.width - 24f, box.height - 34f));

            bool dirty = false;
            float m = SliderRow("Master", _model.masterVolume, ref dirty);
            float v = SliderRow("Vehicle", _model.vehicleVolume, ref dirty);
            float c = SliderRow("Combat", _model.combatVolume, ref dirty);
            float cr = SliderRow("Crew Voice", _model.crewVoiceVolume, ref dirty);
            _model.SetMasterVolume(m);
            _model.SetVehicleVolume(v);
            _model.SetCombatVolume(c);
            _model.SetCrewVoiceVolume(cr);

            bool mut = GUILayout.Toggle(_model.muted, " Mute All Audio");
            if (mut != _model.muted) { _model.SetMuted(mut); dirty = true; }

            GUILayout.Space(6f);
            GUILayout.Label($"Crew Language: {_model.crewLanguage} (EN active, BN deferred)");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("English (16)")) { _model.SetCrewLanguage(CrewVoiceLanguage.English); dirty = true; }
            if (GUILayout.Button("বাংলা (Deferred)")) { _model.SetCrewLanguage(CrewVoiceLanguage.Bangla); dirty = true; }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label($"Firing Camera Shake: {_model.cameraShakeMode}");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Full")) { _model.SetCameraShakeMode(CameraShakeMode.Full); dirty = true; }
            if (GUILayout.Button("Reduced")) { _model.SetCameraShakeMode(CameraShakeMode.Reduced); dirty = true; }
            if (GUILayout.Button("Off")) { _model.SetCameraShakeMode(CameraShakeMode.Off); dirty = true; }
            GUILayout.EndHorizontal();

            if (dirty)
            {
                _model.ApplyTo(vehicleMixer, combatAudio, crewVoice, aimCamera);
                _model.SaveToPlayerPrefs();
            }

            GUILayout.EndArea();
        }

        private static float SliderRow(string label, float current, ref bool dirty)
        {
            GUILayout.Label($"{label}: {Mathf.RoundToInt(current * 100f)}%");
            float next = GUILayout.HorizontalSlider(current, 0f, 1f);
            if (Mathf.Abs(next - current) > 0.001f) dirty = true;
            return next;
        }
    }
}
