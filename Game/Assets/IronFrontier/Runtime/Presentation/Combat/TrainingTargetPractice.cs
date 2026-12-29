using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Primitive practice target extended with deterministic health, bounded damage,
    /// subtle neutralized visual state, and full F5 reset (IF-011 / v0.20).
    /// No final destruction explosions or respawn lifecycle yet (deferred to IF-013).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrainingTargetPractice : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [SerializeField] private ulong targetId = 1;
        [SerializeField] private string displayLabel = "Target";
        [SerializeField] private int maxHealth = DamageProfile.DefaultPracticeTargetMaxHealth;
        [SerializeField] private Renderer targetRenderer;
        [SerializeField] private Color idleColor = new Color(0.86f, 0.34f, 0.16f, 1f);
        [SerializeField] private Color hitFlashColor = new Color(0.98f, 0.86f, 0.24f, 1f);
        [SerializeField] private Color neutralizedColor = new Color(0.22f, 0.24f, 0.27f, 1f);
        [SerializeField] private float flashDurationSeconds = 0.30f;
        [SerializeField] private float pulseScaleFactor = 1.12f;
        [SerializeField] private float neutralizedTiltDeg = 16f;

        private EntityHealthSimulator _healthSim;
        private MaterialPropertyBlock _mpb;
        private Transform _panelTransform;
        private Quaternion _basePanelLocalRot = Quaternion.identity;
        private Vector3 _baseLocalScale;
        private float _flashRemaining;
        private uint _syntheticEventSeq;
        private bool _initialized;

        public ulong TargetId => targetId;
        public string DisplayLabel => displayLabel;
        public EntityHealthSimulator HealthSim => _healthSim;
        public int MaxHealth => _healthSim != null ? _healthSim.MaxHp : maxHealth;
        public int CurrentHealth => _healthSim != null ? _healthSim.CurrentHp : maxHealth;
        public float Health01 => _healthSim != null ? _healthSim.Health01 : 1f;
        public bool IsNeutralized => _healthSim != null && _healthSim.IsNeutralized;
        public HealthStateSnapshot HealthSnapshot => _healthSim != null ? _healthSim.CaptureSnapshot() : default;
        public int HitCount => _healthSim != null ? _healthSim.HitCount : 0;
        public int LastDamageTaken { get; private set; }
        public bool IsFlashing => _flashRemaining > 0f;

        public void Configure(ulong id, string label, Renderer rend, Color normalColor, int configuredMaxHp = DamageProfile.DefaultPracticeTargetMaxHealth)
        {
            targetId = id;
            displayLabel = label;
            targetRenderer = rend;
            idleColor = normalColor;
            maxHealth = Mathf.Max(1, configuredMaxHp);
            _initialized = false;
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
            _panelTransform = targetRenderer != null ? targetRenderer.transform : transform;
            _basePanelLocalRot = _panelTransform.localRotation;
            _baseLocalScale = transform.localScale;
            _mpb = new MaterialPropertyBlock();
            int hp = Mathf.Max(1, maxHealth);
            if (_healthSim == null)
            {
                _healthSim = new EntityHealthSimulator(targetId, teamId: 0, EntityCombatRole.PracticeTarget, hp);
            }
            else
            {
                _healthSim.Configure(targetId, teamId: 0, EntityCombatRole.PracticeTarget, hp);
            }
            LastDamageTaken = 0;
            ApplyVisualRestingState();
            _initialized = true;
        }

        public bool ApplyDamage(in DamageRequest request, bool allowFriendlyFire, bool allowSelfDamage, out DamageResult result)
        {
            if (!_initialized) Initialize();
            bool applied = _healthSim.ApplyDamage(in request, allowFriendlyFire, allowSelfDamage, out result);
            if (!applied) return false;

            LastDamageTaken = result.AppliedDamage;
            _flashRemaining = flashDurationSeconds;
            ApplyColor(hitFlashColor);
            transform.localScale = _baseLocalScale * pulseScaleFactor;
            if (result.BecameNeutralized && _panelTransform != null && _panelTransform != transform)
            {
                _panelTransform.localRotation = _basePanelLocalRot * Quaternion.Euler(neutralizedTiltDeg, 0f, 0f);
            }
            return true;
        }

        public void RegisterHit(int damageAmount = DamageProfile.DefaultStandardDamage)
        {
            if (!_initialized) Initialize();
            var req = new DamageRequest(
                eventId: ++_syntheticEventSeq,
                projectileId: _syntheticEventSeq,
                attackerId: 1000UL,
                attackerTeamId: 1,
                targetId: targetId,
                targetTeamId: 0,
                amount: damageAmount,
                hitKind: CombatHitKind.TrainingTarget);
            ApplyDamage(in req, allowFriendlyFire: false, allowSelfDamage: false, out _);
        }

        /// <summary>
        /// Applies authoritative server-replicated health state on remote clients without
        /// local damage authority or hit-flash replay during silent baseline sync.
        /// </summary>
        public void ApplyAuthoritativeSnapshot(int currentHp, int maxHpVal, EntityHealthStatus status, bool silent)
        {
            if (!_initialized) Initialize();
            int clampedMax = Mathf.Max(1, maxHpVal);
            int clampedCur = Mathf.Clamp(currentHp, 0, clampedMax);
            bool tookDamage = !silent && clampedCur < CurrentHealth;
            if (_healthSim != null && _healthSim.MaxHp != clampedMax)
            {
                _healthSim.Configure(targetId, teamId: 0, EntityCombatRole.PracticeTarget, clampedMax);
            }
            if (_healthSim != null)
            {
                _healthSim.Reset();
                int lost = clampedMax - clampedCur;
                if (lost > 0)
                {
                    var syncReq = new DamageRequest(0u, 0u, 1000UL, 1, targetId, 0, lost, CombatHitKind.TrainingTarget);
                    _healthSim.ApplyDamage(in syncReq, false, false, out _);
                }
            }
            if (status == EntityHealthStatus.Neutralized || clampedCur == 0)
            {
                if (_panelTransform != null && _panelTransform != transform)
                {
                    _panelTransform.localRotation = _basePanelLocalRot * Quaternion.Euler(neutralizedTiltDeg, 0f, 0f);
                }
            }
            else if (_panelTransform != null && _panelTransform != transform)
            {
                _panelTransform.localRotation = _basePanelLocalRot;
            }
            if (tookDamage)
            {
                _flashRemaining = flashDurationSeconds;
                ApplyColor(hitFlashColor);
                transform.localScale = _baseLocalScale * pulseScaleFactor;
            }
            else
            {
                _flashRemaining = 0f;
                transform.localScale = _baseLocalScale;
                ApplyVisualRestingState();
            }
        }

        public void ResetTarget()
        {
            if (!_initialized) Initialize();
            if (_healthSim != null) _healthSim.Reset();
            LastDamageTaken = 0;
            _flashRemaining = 0f;
            _syntheticEventSeq = 0;
            transform.localScale = _baseLocalScale;
            if (_panelTransform != null && _panelTransform != transform)
            {
                _panelTransform.localRotation = _basePanelLocalRot;
            }
            ApplyVisualRestingState();
        }

        private void Update()
        {
            if (_flashRemaining <= 0f) return;
            _flashRemaining -= Time.deltaTime;
            if (_flashRemaining <= 0f)
            {
                _flashRemaining = 0f;
                transform.localScale = _baseLocalScale;
                ApplyVisualRestingState();
            }
            else
            {
                float t = _flashRemaining / Mathf.Max(0.01f, flashDurationSeconds);
                Color restColor = GetRestingColor();
                transform.localScale = Vector3.Lerp(_baseLocalScale, _baseLocalScale * pulseScaleFactor, t);
                ApplyColor(Color.Lerp(restColor, hitFlashColor, t));
            }
        }

        private Color GetRestingColor()
        {
            if (IsNeutralized) return neutralizedColor;
            if (_healthSim != null && _healthSim.CurrentHp < _healthSim.MaxHp)
            {
                // Subtle darkening proportional to damage taken so injured targets read immediately.
                return Color.Lerp(idleColor * 0.58f, idleColor, _healthSim.Health01);
            }
            return idleColor;
        }

        private void ApplyVisualRestingState()
        {
            Color c = GetRestingColor();
            c.a = 1f;
            ApplyColor(c);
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
