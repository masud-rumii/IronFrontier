using IronFrontier.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace IronFrontier.UI
{
    /// <summary>
    /// Development-only collapsible audio &amp; VFX diagnostics overlay (IF-009 / v0.16).
    /// Hidden by default so normal gameplay presentation stays clean; toggle with F9.
    /// Exposes mute (M), VFX toggle (V), startup/shutdown preview (J/K), bus scales,
    /// active voice/particle counts, listener count, and active audio profile ID.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleAudioVfxDiagnosticsHud : MonoBehaviour
    {
        [SerializeField] private VehicleAudioBudgetCoordinator coordinator;
        [SerializeField] private bool showOverlay;

        private float _engineVol = 1f;
        private float _mechVol = 1f;
        private float _surfVol = 1f;
        private float _impactVol = 1f;
        private Rect _windowRect = new Rect(16f, 180f, 368f, 336f);
        private Texture2D _bgTex;
        private string _hudFallbackStatus = "Idle";
        private System.Func<string> _extraDiagnosticsProvider;

        public bool IsOverlayVisible => showOverlay;
        public string CurrentPreviewStatus => FormatPreviewStatus(ResolveLocalAudioRig());

        public void SetExtraDiagnosticsProvider(System.Func<string> provider)
        {
            _extraDiagnosticsProvider = provider;
            _windowRect.height = provider != null ? 430f : 336f;
        }

        public bool IsPointerOverOverlay(Vector2 mouseScreenBottomUp)
        {
            if (!showOverlay || (!Application.isEditor && !Debug.isDebugBuild)) return false;
            Vector2 guiPos = new Vector2(mouseScreenBottomUp.x, Screen.height - mouseScreenBottomUp.y);
            return _windowRect.Contains(guiPos);
        }

        public void Configure(VehicleAudioBudgetCoordinator budgetCoordinator)
        {
            coordinator = budgetCoordinator;
        }

        private void Awake()
        {
            if (coordinator == null) coordinator = FindAnyObjectByType<VehicleAudioBudgetCoordinator>();
            if (Application.isEditor || Debug.isDebugBuild)
            {
                string[] args = System.Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "-ironfrontier-show-audio-diag") showOverlay = true;
                }
            }
        }

        private void Update()
        {
            if (!Application.isEditor && !Debug.isDebugBuild) return;
            if (Keyboard.current == null) return;
            if (Keyboard.current.f9Key.wasPressedThisFrame)
            {
                showOverlay = !showOverlay;
            }
            if (Keyboard.current.mKey.wasPressedThisFrame && coordinator != null && coordinator.AudioMixer != null)
            {
                coordinator.SetMasterMuted(!coordinator.AudioMixer.IsMuted);
            }
            if (Keyboard.current.vKey.wasPressedThisFrame && coordinator != null)
            {
                coordinator.SetGlobalVfxEnabled(!coordinator.GlobalVfxEnabled);
            }
            if (Keyboard.current.jKey.wasPressedThisFrame)
            {
                TriggerPreview(startup: true);
            }
            if (Keyboard.current.kKey.wasPressedThisFrame)
            {
                TriggerPreview(startup: false);
            }
        }

        private TrackedVehicleAudioRig ResolveLocalAudioRig()
        {
            if (coordinator != null)
            {
                TrackedVehicleAudioRig local = coordinator.GetLocalAudioRig();
                if (local != null) return local;
            }
            TrackedVehicleAudioRig[] rigs = FindObjectsByType<TrackedVehicleAudioRig>(FindObjectsInactive.Exclude);
            for (int i = 0; i < rigs.Length; i++)
            {
                if (rigs[i] != null && rigs[i].IsLocalVehicle) return rigs[i];
            }
            return null;
        }

        private void TriggerPreview(bool startup)
        {
            TrackedVehicleAudioRig rig = ResolveLocalAudioRig();
            if (rig == null)
            {
                _hudFallbackStatus = "Blocked (No Local Rig)";
                return;
            }
            _hudFallbackStatus = "Idle";
            if (startup) rig.TriggerStartupPreview();
            else rig.TriggerShutdownPreview();
        }

        private string FormatPreviewStatus(TrackedVehicleAudioRig rig)
        {
            if (rig == null) return _hudFallbackStatus;
            int duckPct = Mathf.RoundToInt((1f - Mathf.Clamp01(rig.EngineDuckMultiplier)) * 100f);
            return rig.ActiveEnginePreviewState switch
            {
                EnginePreviewState.Startup =>
                    $"{(rig.IsPreviewSpawnCue ? "SPAWN STARTUP" : "STARTUP")} {rig.PreviewElapsedSeconds:F1}/{rig.PreviewDurationSeconds:F1}s (duck {duckPct}%)",
                EnginePreviewState.Shutdown =>
                    $"SHUTDOWN {rig.PreviewElapsedSeconds:F1}/{rig.PreviewDurationSeconds:F1}s (duck {duckPct}%)",
                EnginePreviewState.Resuming =>
                    $"Resuming engine... (duck {duckPct}%)",
                _ => rig.LastPreviewStatus
            };
        }

        private void OnGUI()
        {
            if (!Application.isEditor && !Debug.isDebugBuild) return;
            if (!showOverlay || coordinator == null) return;
            if (_bgTex == null)
            {
                _bgTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _bgTex.SetPixel(0, 0, new Color(0.10f, 0.12f, 0.14f, 0.88f));
                _bgTex.Apply();
            }
            GUI.DrawTexture(_windowRect, _bgTex);
            GUILayout.BeginArea(_windowRect, GUIContent.none);
            GUILayout.Space(6f);
            GUILayout.Label("  IF-009 Audio / VFX Diag (F9)");
            GUILayout.Label($"Profile: {coordinator.ActiveProfileName}");
            GUILayout.Label($"Voices: {coordinator.ActiveRealVoiceCount} / {coordinator.MaxRealVoices} (L:{coordinator.ActiveLoopVoiceCount} S:{coordinator.ActiveOneShotVoiceCount} Drop:{coordinator.DroppedVoiceRequests})");
            GUILayout.Label($"Particles: {coordinator.ActiveParticleCount} / {coordinator.MaxActiveParticles} | Rigs: {coordinator.RegisteredAudioRigCount} (Culled:{coordinator.CulledRemoteRigCount})");
            GUILayout.Label($"Listeners: {coordinator.ActiveAudioListenerCount} | Focus:{coordinator.IsFocused} | UnfocusMute:{coordinator.IsUnfocusedMuted} | Pause:{coordinator.IsUserPaused}");

            VehicleAudioMixer mixer = coordinator.AudioMixer;
            bool muted = mixer != null && mixer.IsMuted;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(muted ? "Unmute (M)" : "Mute (M)"))
            {
                coordinator.SetMasterMuted(!muted);
            }
            if (GUILayout.Button(coordinator.GlobalVfxEnabled ? "VFX: ON (V)" : "VFX: OFF (V)"))
            {
                coordinator.SetGlobalVfxEnabled(!coordinator.GlobalVfxEnabled);
            }
            GUILayout.EndHorizontal();

            TrackedVehicleAudioRig localRig = ResolveLocalAudioRig();
            EnginePreviewState previewState = localRig != null ? localRig.ActiveEnginePreviewState : EnginePreviewState.None;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(previewState == EnginePreviewState.Startup ? "Startup (J) [*]" : "Startup (J)"))
            {
                TriggerPreview(startup: true);
            }
            if (GUILayout.Button(previewState == EnginePreviewState.Shutdown ? "Shutdown (K) [*]" : "Shutdown (K)"))
            {
                TriggerPreview(startup: false);
            }
            GUILayout.EndHorizontal();
            GUILayout.Label($"Preview: {FormatPreviewStatus(localRig)}");

            _engineVol = LabeledSlider("Engine", _engineVol);
            _mechVol = LabeledSlider("Mech", _mechVol);
            _surfVol = LabeledSlider("Surface", _surfVol);
            _impactVol = LabeledSlider("Impact", _impactVol);
            if (mixer != null)
            {
                mixer.SetBusScales(1f, _engineVol, _mechVol, _surfVol, _impactVol);
            }
            if (_extraDiagnosticsProvider != null)
            {
                GUILayout.Space(4f);
                GUILayout.Label(_extraDiagnosticsProvider());
            }
            GUILayout.EndArea();
        }

        private static float LabeledSlider(string label, float value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label}: {value:F2}", GUILayout.Width(96f));
            float v = GUILayout.HorizontalSlider(value, 0f, 1f);
            GUILayout.EndHorizontal();
            return v;
        }

        private void OnDestroy()
        {
            if (_bgTex != null)
            {
                if (Application.isPlaying) Destroy(_bgTex);
                else DestroyImmediate(_bgTex);
                _bgTex = null;
            }
        }
    }
}
