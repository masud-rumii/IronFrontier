using UnityEngine;
using UnityEngine.Audio;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Lightweight wrapper around Unity's AudioMixer asset (IF-009 / v0.16) exposing safe
    /// linear-to-dB bus scaling and headless/test fallback scalars.
    /// Zero per-frame allocations; only pushes AudioMixer floats when values change.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleAudioMixer : MonoBehaviour
    {
        public const string MasterVolumeParam = "MasterVolumeDb";
        public const string EngineVolumeParam = "EngineVolumeDb";
        public const string MechanicalVolumeParam = "MechanicalVolumeDb";
        public const string SurfaceVolumeParam = "SurfaceVolumeDb";
        public const string ImpactVolumeParam = "ImpactVolumeDb";

        [Header("Optional Unity AudioMixer Asset & Groups")]
        [SerializeField] private AudioMixer audioMixer;
        [SerializeField] private AudioMixerGroup masterGroup;
        [SerializeField] private AudioMixerGroup engineGroup;
        [SerializeField] private AudioMixerGroup mechanicalGroup;
        [SerializeField] private AudioMixerGroup surfaceGroup;
        [SerializeField] private AudioMixerGroup impactGroup;

        [Header("Runtime Bus Scales (Linear 0..1)")]
        [SerializeField, Range(0f, 1f)] private float masterScale = 1f;
        [SerializeField, Range(0f, 1f)] private float engineScale = 1f;
        [SerializeField, Range(0f, 1f)] private float mechanicalScale = 1f;
        [SerializeField, Range(0f, 1f)] private float surfaceScale = 1f;
        [SerializeField, Range(0f, 1f)] private float impactScale = 1f;
        [SerializeField] private bool masterMuted;

        private bool _dirty = true;
        private bool _hasExposedParams;

        public AudioMixer Mixer => audioMixer;
        public AudioMixerGroup MasterGroup => masterGroup;
        public AudioMixerGroup EngineGroup => engineGroup;
        public AudioMixerGroup MechanicalGroup => mechanicalGroup;
        public AudioMixerGroup SurfaceGroup => surfaceGroup;
        public AudioMixerGroup ImpactGroup => impactGroup;

        public float MasterScale => masterMuted ? 0f : masterScale;
        public float EngineScale => engineScale;
        public float MechanicalScale => mechanicalScale;
        public float SurfaceScale => surfaceScale;
        public float ImpactScale => impactScale;
        public bool IsMuted => masterMuted;

        public bool HasMixerAsset => audioMixer != null && _hasExposedParams;

        public static float LinearToDecibel(float linear)
        {
            return linear <= 0.0001f ? -80f : Mathf.Clamp(20f * Mathf.Log10(linear), -80f, 0f);
        }

        public void Configure(
            AudioMixer mixer,
            AudioMixerGroup master,
            AudioMixerGroup engine,
            AudioMixerGroup mechanical,
            AudioMixerGroup surface,
            AudioMixerGroup impact)
        {
            audioMixer = mixer;
            masterGroup = master;
            engineGroup = engine;
            mechanicalGroup = mechanical;
            surfaceGroup = surface;
            impactGroup = impact;
            _dirty = true;
            ApplyNowIfDirty();
        }

        public void SetMuted(bool muted)
        {
            if (masterMuted == muted) return;
            masterMuted = muted;
            _dirty = true;
            ApplyNowIfDirty();
        }

        public void SetBusScales(float master, float engine, float mechanical, float surface, float impact)
        {
            master = Mathf.Clamp01(master);
            engine = Mathf.Clamp01(engine);
            mechanical = Mathf.Clamp01(mechanical);
            surface = Mathf.Clamp01(surface);
            impact = Mathf.Clamp01(impact);
            if (Mathf.Approximately(master, masterScale) &&
                Mathf.Approximately(engine, engineScale) &&
                Mathf.Approximately(mechanical, mechanicalScale) &&
                Mathf.Approximately(surface, surfaceScale) &&
                Mathf.Approximately(impact, impactScale))
            {
                return;
            }
            masterScale = master;
            engineScale = engine;
            mechanicalScale = mechanical;
            surfaceScale = surface;
            impactScale = impact;
            _dirty = true;
            ApplyNowIfDirty();
        }

        public void ApplyNowIfDirty()
        {
            if (!_dirty) return;
            _dirty = false;
            if (audioMixer == null)
            {
                _hasExposedParams = false;
                return;
            }
            bool ok = audioMixer.SetFloat(MasterVolumeParam, LinearToDecibel(masterMuted ? 0f : masterScale));
            ok &= audioMixer.SetFloat(EngineVolumeParam, LinearToDecibel(engineScale));
            ok &= audioMixer.SetFloat(MechanicalVolumeParam, LinearToDecibel(mechanicalScale));
            ok &= audioMixer.SetFloat(SurfaceVolumeParam, LinearToDecibel(surfaceScale));
            ok &= audioMixer.SetFloat(ImpactVolumeParam, LinearToDecibel(impactScale));
            _hasExposedParams = ok;
        }
    }
}
