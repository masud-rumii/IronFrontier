using IronFrontier.Simulation;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Reusable, strictly read-only environmental VFX rig (IF-009 / v0.16).
    /// Drives persistent preallocated Unity ParticleSystem emitters for independent left/right
    /// track dust, subtle surface debris, neutral-turn dust, and subtle turbine exhaust haze.
    ///
    /// - Zero runtime Instantiate/Destroy per burst; zero steady-state managed allocations.
    /// - Gated by grounded wheels per track side (0..5 left, 6..11 right).
    /// - Emits opposite to track travel direction (forward, reverse, neutral turns).
    /// - Suppresses phantom bursts on spawn, reconnect, and RecoveredThisTick snaps.
    /// - Distance-culled and capped against the global 500-particle budget.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrackedVehicleVfxRig : MonoBehaviour
    {
        private const int LeftGroundedMask = 0x003F;   // bits 0..5
        private const int RightGroundedMask = 0x0FC0;  // bits 6..11

        [SerializeField] private TrackedVehicleVfxProfile vfxProfile;
        [SerializeField] private VehicleAudioBudgetCoordinator budgetCoordinator;
        [SerializeField] private ParticleSystem leftDust;
        [SerializeField] private ParticleSystem rightDust;
        [SerializeField] private ParticleSystem leftDebris;
        [SerializeField] private ParticleSystem rightDebris;
        [SerializeField] private ParticleSystem exhaustHaze;

        private bool _initialized;
        private bool _externallyEnabled = true;
        private bool _engineActive = true;
        private bool _hasPrevPos;
        private Vector3 _prevPos;
        private int _maxBudgetParticles = 120;
        private float _lastDistanceM;
        private SurfaceType _activeSurface = SurfaceType.Default;

        public TrackedVehicleVfxProfile VfxProfile => vfxProfile;
        public bool IsEnabled => _externallyEnabled;
        public bool IsEngineActive => _engineActive;
        public SurfaceType ActiveSurface => _activeSurface;
        public float LastLeftDustRate { get; private set; }
        public float LastRightDustRate { get; private set; }
        public float LastLeftDebrisRate { get; private set; }
        public float LastRightDebrisRate { get; private set; }
        public float LastExhaustRate { get; private set; }
        public float LastLeftEmitDirSign { get; private set; }
        public float LastRightEmitDirSign { get; private set; }
        public bool IsCulledByDistance { get; private set; }

        public int ActiveParticleCount =>
            (leftDust != null ? leftDust.particleCount : 0) +
            (rightDust != null ? rightDust.particleCount : 0) +
            (leftDebris != null ? leftDebris.particleCount : 0) +
            (rightDebris != null ? rightDebris.particleCount : 0) +
            (exhaustHaze != null ? exhaustHaze.particleCount : 0);

        public void ConfigureReferences(
            TrackedVehicleVfxProfile profile,
            ParticleSystem lDust,
            ParticleSystem rDust,
            ParticleSystem lDebris,
            ParticleSystem rDebris,
            ParticleSystem exhaust,
            VehicleAudioBudgetCoordinator coordinator = null)
        {
            vfxProfile = profile;
            leftDust = lDust;
            rightDust = rDust;
            leftDebris = lDebris;
            rightDebris = rDebris;
            exhaustHaze = exhaust;
            budgetCoordinator = coordinator;
            _initialized = true;
            ApplyPerEmitterCaps();
        }

        public void SetExternallyEnabled(bool enabled)
        {
            _externallyEnabled = enabled;
            if (!enabled) ClearAll();
        }

        /// <summary>
        /// Controls engine-driven exhaust emission lifecycle (e.g., neutralized vehicles stop
        /// emitting exhaust haze immediately and resume cleanly on arena reset).
        /// </summary>
        public void SetEngineActive(bool active)
        {
            _engineActive = active;
            if (!active)
            {
                SetRateZero(exhaustHaze);
                LastExhaustRate = 0f;
            }
        }

        public void SetMaxParticleBudget(int rigMaxParticles)
        {
            int clamped = Mathf.Clamp(rigMaxParticles, 10, 500);
            if (_maxBudgetParticles == clamped) return;
            _maxBudgetParticles = clamped;
            ApplyPerEmitterCaps();
        }

        public void Initialize()
        {
            if (budgetCoordinator == null)
            {
                budgetCoordinator = VehicleAudioBudgetCoordinator.FindOrCreateInScene();
            }
            _initialized = true;
            ApplyPerEmitterCaps();
            if (budgetCoordinator != null) budgetCoordinator.RegisterVfxRig(this);
        }

        private void Awake()
        {
            Initialize();
        }

        private void OnEnable()
        {
            if (_initialized && budgetCoordinator != null) budgetCoordinator.RegisterVfxRig(this);
        }

        private void OnDisable()
        {
            ClearAll();
            if (budgetCoordinator != null) budgetCoordinator.UnregisterVfxRig(this);
        }

        private void OnDestroy()
        {
            ClearAll();
            if (budgetCoordinator != null) budgetCoordinator.UnregisterVfxRig(this);
        }

        public void ClearAll()
        {
            ClearEmitter(leftDust);
            ClearEmitter(rightDust);
            ClearEmitter(leftDebris);
            ClearEmitter(rightDebris);
            ClearEmitter(exhaustHaze);
            LastLeftDustRate = LastRightDustRate = LastLeftDebrisRate = LastRightDebrisRate = LastExhaustRate = 0f;
            _hasPrevPos = false;
        }

        public void ApplyState(in TrackedVehicleAimStateSnapshot s, float dt, bool suppressEvents = false)
        {
            if (vfxProfile == null) return;
            if (!_initialized) Initialize();

            if (!_externallyEnabled || !s.IsValid)
            {
                StopEmissionOnly();
                return;
            }

            bool teleported = _hasPrevPos && (s.Position - _prevPos).sqrMagnitude > 4.0f;
            _prevPos = s.Position;
            _hasPrevPos = true;

            if (suppressEvents || s.Vehicle.RecoveredThisTick || teleported)
            {
                ClearAll();
                _prevPos = s.Position;
                _hasPrevPos = true;
                return;
            }

            if (budgetCoordinator != null)
            {
                _lastDistanceM = Vector3.Distance(budgetCoordinator.GetListenerPosition(), s.Position);
            }
            else
            {
                _lastDistanceM = 0f;
            }

            if (_lastDistanceM > vfxProfile.cullDistanceM)
            {
                IsCulledByDistance = true;
                StopEmissionOnly();
                return;
            }

            IsCulledByDistance = false;
            float distScale = _lastDistanceM <= vfxProfile.reduceDistanceM
                ? 1f
                : Mathf.Clamp01(1f - (_lastDistanceM - vfxProfile.reduceDistanceM) / Mathf.Max(1f, vfxProfile.cullDistanceM - vfxProfile.reduceDistanceM));

            _activeSurface = s.Vehicle.DominantSurface;
            vfxProfile.GetSurfaceSettings(_activeSurface, out Color surfColor, out float dustScale, out float debrisScale);

            float vL = s.Vehicle.LeftTrackSpeedMps;
            float vR = s.Vehicle.RightTrackSpeedMps;
            float absL = Mathf.Abs(vL);
            float absR = Mathf.Abs(vR);
            bool leftGrounded = (s.Vehicle.Wheels.GroundedMask & LeftGroundedMask) != 0 && !s.Vehicle.IsAirborne;
            bool rightGrounded = (s.Vehicle.Wheels.GroundedMask & RightGroundedMask) != 0 && !s.Vehicle.IsAirborne;
            bool isNeutralTurn = absL > 0.25f && absR > 0.25f && (vL * vR < 0f);
            float neutralBoost = isNeutralTurn ? (1f + vfxProfile.neutralTurnDustBoost) : 1f;
            float maxSpd = Mathf.Max(1f, vfxProfile.referenceMaxSpeedMps);

            // Emit behind track travel direction: forward (+v) kicks dust backward (-Z), reverse (-v) kicks forward (+Z).
            LastLeftEmitDirSign = vL >= 0f ? -1f : 1f;
            LastRightEmitDirSign = vR >= 0f ? -1f : 1f;

            float normL = leftGrounded && absL >= vfxProfile.minTrackSpeedMps ? Mathf.Clamp01(absL / maxSpd) : 0f;
            float normR = rightGrounded && absR >= vfxProfile.minTrackSpeedMps ? Mathf.Clamp01(absR / maxSpd) : 0f;

            LastLeftDustRate = normL * vfxProfile.maxDustRatePerTrack * dustScale * neutralBoost * distScale;
            LastRightDustRate = normR * vfxProfile.maxDustRatePerTrack * dustScale * neutralBoost * distScale;
            LastLeftDebrisRate = normL * vfxProfile.maxDebrisRatePerTrack * debrisScale * neutralBoost * distScale;
            LastRightDebrisRate = normR * vfxProfile.maxDebrisRatePerTrack * debrisScale * neutralBoost * distScale;

            UpdateTrackEmitter(leftDust, LastLeftDustRate, surfColor, vL, vfxProfile.leftTrackEmitterLocalPos, vfxProfile.leftFrontEmitterLocalZ);
            UpdateTrackEmitter(rightDust, LastRightDustRate, surfColor, vR, vfxProfile.rightTrackEmitterLocalPos, vfxProfile.rightFrontEmitterLocalZ);
            UpdateTrackEmitter(leftDebris, LastLeftDebrisRate, surfColor, vL, vfxProfile.leftTrackEmitterLocalPos, vfxProfile.leftFrontEmitterLocalZ);
            UpdateTrackEmitter(rightDebris, LastRightDebrisRate, surfColor, vR, vfxProfile.rightTrackEmitterLocalPos, vfxProfile.rightFrontEmitterLocalZ);

            if (exhaustHaze != null)
            {
                float load = Mathf.Clamp01(s.Vehicle.EngineLoad);
                LastExhaustRate = (_engineActive && vfxProfile.enableExhaustHaze)
                    ? Mathf.Lerp(vfxProfile.exhaustIdleRate, vfxProfile.exhaustFullLoadRate, load) * distScale
                    : 0f;
                var em = exhaustHaze.emission;
                em.rateOverTime = LastExhaustRate;
                var main = exhaustHaze.main;
                main.startColor = vfxProfile.exhaustColor;
                if (LastExhaustRate > 0.05f && !exhaustHaze.isPlaying) exhaustHaze.Play(false);
                else if (LastExhaustRate <= 0.05f && exhaustHaze.isEmitting) exhaustHaze.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        private void ApplyPerEmitterCaps()
        {
            // Split rig allowance: 35% per dust, 10% per debris, 10% exhaust (sum <= 100%).
            int dustCap = Mathf.Max(4, Mathf.RoundToInt(_maxBudgetParticles * 0.35f));
            int debrisCap = Mathf.Max(2, Mathf.RoundToInt(_maxBudgetParticles * 0.10f));
            int exhaustCap = Mathf.Max(2, Mathf.RoundToInt(_maxBudgetParticles * 0.10f));
            SetCap(leftDust, dustCap);
            SetCap(rightDust, dustCap);
            SetCap(leftDebris, debrisCap);
            SetCap(rightDebris, debrisCap);
            SetCap(exhaustHaze, exhaustCap);
        }

        private void StopEmissionOnly()
        {
            SetRateZero(leftDust);
            SetRateZero(rightDust);
            SetRateZero(leftDebris);
            SetRateZero(rightDebris);
            SetRateZero(exhaustHaze);
            LastLeftDustRate = LastRightDustRate = LastLeftDebrisRate = LastRightDebrisRate = LastExhaustRate = 0f;
        }

        private static void UpdateTrackEmitter(ParticleSystem ps, float rate, Color color, float trackSpeedMps, Vector3 rearPos, Vector3 frontPos)
        {
            if (ps == null) return;
            Transform t = ps.transform;
            if (trackSpeedMps >= 0f)
            {
                t.localPosition = rearPos;
                t.localRotation = Quaternion.Euler(-18f, 180f, 0f);
            }
            else
            {
                t.localPosition = frontPos;
                t.localRotation = Quaternion.Euler(-18f, 0f, 0f);
            }

            var main = ps.main;
            main.startColor = color;
            main.startSpeed = Mathf.Lerp(1.0f, 3.6f, Mathf.Clamp01(Mathf.Abs(trackSpeedMps) / 12.5f));
            var em = ps.emission;
            em.rateOverTime = rate;

            if (rate > 0.05f)
            {
                if (!ps.isPlaying) ps.Play(false);
            }
            else if (ps.isEmitting)
            {
                ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        private static void SetCap(ParticleSystem ps, int cap)
        {
            if (ps == null) return;
            var main = ps.main;
            main.maxParticles = cap;
        }

        private static void SetRateZero(ParticleSystem ps)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = 0f;
            if (ps.isEmitting) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        private static void ClearEmitter(ParticleSystem ps)
        {
            if (ps == null) return;
            var em = ps.emission;
            em.rateOverTime = 0f;
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }
}
