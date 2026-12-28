using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Primitive practice target for IF-010 / v0.18 combat interaction testing.
    /// Provides clear visual hit confirmation (color flash + subtle scale pulse) via
    /// MaterialPropertyBlock without HP, damage, destruction, or material cloning.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrainingTargetPractice : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [SerializeField] private ulong targetId = 1;
        [SerializeField] private string displayLabel = "Target";
        [SerializeField] private Renderer targetRenderer;
        [SerializeField] private Color idleColor = new Color(0.86f, 0.34f, 0.16f, 1f);
        [SerializeField] private Color hitFlashColor = new Color(0.24f, 0.96f, 0.56f, 1f);
        [SerializeField] private float flashDurationSeconds = 0.30f;
        [SerializeField] private float pulseScaleFactor = 1.12f;

        private MaterialPropertyBlock _mpb;
        private Vector3 _baseLocalScale;
        private float _flashRemaining;
        private bool _initialized;

        public ulong TargetId => targetId;
        public string DisplayLabel => displayLabel;
        public int HitCount { get; private set; }
        public bool IsFlashing => _flashRemaining > 0f;

        public void Configure(ulong id, string label, Renderer rend, Color normalColor)
        {
            targetId = id;
            displayLabel = label;
            targetRenderer = rend;
            idleColor = normalColor;
            Initialize();
        }

        private void Awake()
        {
            Initialize();
        }

        public void Initialize()
        {
            if (_initialized) return;
            if (targetRenderer == null) targetRenderer = GetComponentInChildren<Renderer>();
            _baseLocalScale = transform.localScale;
            _mpb = new MaterialPropertyBlock();
            ApplyColor(idleColor);
            _initialized = true;
        }

        public void RegisterHit()
        {
            if (!_initialized) Initialize();
            HitCount++;
            _flashRemaining = flashDurationSeconds;
            ApplyColor(hitFlashColor);
            transform.localScale = _baseLocalScale * pulseScaleFactor;
        }

        public void ResetTarget()
        {
            if (!_initialized) Initialize();
            HitCount = 0;
            _flashRemaining = 0f;
            transform.localScale = _baseLocalScale;
            ApplyColor(idleColor);
        }

        private void Update()
        {
            if (_flashRemaining <= 0f) return;
            _flashRemaining -= Time.deltaTime;
            if (_flashRemaining <= 0f)
            {
                _flashRemaining = 0f;
                transform.localScale = _baseLocalScale;
                ApplyColor(idleColor);
            }
            else
            {
                float t = _flashRemaining / Mathf.Max(0.01f, flashDurationSeconds);
                transform.localScale = Vector3.Lerp(_baseLocalScale, _baseLocalScale * pulseScaleFactor, t);
                ApplyColor(Color.Lerp(idleColor, hitFlashColor, t));
            }
        }

        private void ApplyColor(Color c)
        {
            if (targetRenderer == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _mpb.SetColor(BaseColorId, c);
            _mpb.SetColor(ColorId, c);
            targetRenderer.SetPropertyBlock(_mpb);
        }
    }
}
