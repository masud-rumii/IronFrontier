using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Configurable fictional game aiming-circle bloom and settling parameters (v0.20.2).
    /// Intentionally abstract game-design tuning rather than real-world weapon dispersion tables.
    /// Zero Unity runtime scene dependencies.
    /// </summary>
    [Serializable]
    public sealed class AimDispersionProfile
    {
        public float baseDispersionDeg = 0.42f;
        public float maxDispersionDeg = 3.20f;
        public float movementBloomPerMps = 0.14f;
        public float hullYawBloomPerDegPerSec = 0.032f;
        public float turretTraverseBloomPerDegPerSec = 0.025f;
        public float shotBloomImpulseDeg = 1.45f;
        public float settleTimeSeconds = 1.65f;

        public static AimDispersionProfile CreateDefault() => new AimDispersionProfile();

        public bool Validate(out string error)
        {
            if (float.IsNaN(baseDispersionDeg) || float.IsInfinity(baseDispersionDeg) || baseDispersionDeg <= 0.01f)
            {
                error = "baseDispersionDeg must be finite and > 0.01.";
                return false;
            }
            if (float.IsNaN(maxDispersionDeg) || float.IsInfinity(maxDispersionDeg) || maxDispersionDeg < baseDispersionDeg)
            {
                error = "maxDispersionDeg must be >= baseDispersionDeg.";
                return false;
            }
            if (float.IsNaN(settleTimeSeconds) || float.IsInfinity(settleTimeSeconds) || settleTimeSeconds <= 0.05f)
            {
                error = "settleTimeSeconds must be finite and > 0.05.";
                return false;
            }
            error = null;
            return true;
        }
    }

    /// <summary>
    /// Pure C# dynamic aiming-circle simulator shared identically across offline CombatTest and
    /// multiplayer CombatNetworkTest (v0.20.2).
    /// Strictly independent of weapon reload state/countdown.
    /// NOTE: In v0.20.2 this drives the visual reticle bloom only; shots remain deterministic
    /// until Option 2 (server-seeded authoritative cone dispersion) receives separate review.
    /// </summary>
    public sealed class AimDispersionSimulator
    {
        private readonly AimDispersionProfile _profile;
        private float _currentDeg;
        private float _targetDeg;

        public AimDispersionProfile Profile => _profile;
        public float CurrentDispersionDeg => _currentDeg;
        public float TargetDispersionDeg => _targetDeg;
        public float NormalizedBloom01
        {
            get
            {
                float span = Mathf.Max(0.001f, _profile.maxDispersionDeg - _profile.baseDispersionDeg);
                return Mathf.Clamp01((_currentDeg - _profile.baseDispersionDeg) / span);
            }
        }

        public AimDispersionSimulator(AimDispersionProfile profile = null)
        {
            _profile = profile ?? AimDispersionProfile.CreateDefault();
            if (!_profile.Validate(out string err))
            {
                throw new ArgumentException($"Invalid AimDispersionProfile: {err}", nameof(profile));
            }
            Reset();
        }

        public void Reset()
        {
            _currentDeg = _profile.baseDispersionDeg;
            _targetDeg = _profile.baseDispersionDeg;
        }

        public void OnShotFired()
        {
            _currentDeg = Mathf.Min(_profile.maxDispersionDeg, _currentDeg + Mathf.Max(0f, _profile.shotBloomImpulseDeg));
        }

        public float Step(float dt, float forwardSpeedMps, float hullYawRateDegPerSec, float turretAngularRateDegPerSec)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) return _currentDeg;

            float moveAdd = Mathf.Abs(forwardSpeedMps) * Mathf.Max(0f, _profile.movementBloomPerMps);
            float hullAdd = Mathf.Abs(hullYawRateDegPerSec) * Mathf.Max(0f, _profile.hullYawBloomPerDegPerSec);
            float turAdd = Mathf.Abs(turretAngularRateDegPerSec) * Mathf.Max(0f, _profile.turretTraverseBloomPerDegPerSec);
            _targetDeg = Mathf.Clamp(_profile.baseDispersionDeg + moveAdd + hullAdd + turAdd, _profile.baseDispersionDeg, _profile.maxDispersionDeg);

            if (_currentDeg < _targetDeg)
            {
                // Expand responsively when moving/traversing so motion feedback feels immediate.
                float expandAlpha = 1f - Mathf.Exp(-10f * dt);
                _currentDeg = Mathf.Lerp(_currentDeg, _targetDeg, expandAlpha);
            }
            else
            {
                // Settle gradually toward steady-state minimum (90% settled in ~settleTimeSeconds).
                float decayRate = 2.302585f / Mathf.Max(0.05f, _profile.settleTimeSeconds);
                float settleAlpha = 1f - Mathf.Exp(-decayRate * dt);
                _currentDeg = Mathf.Lerp(_currentDeg, _targetDeg, settleAlpha);
            }

            _currentDeg = Mathf.Clamp(_currentDeg, _profile.baseDispersionDeg, _profile.maxDispersionDeg);
            return _currentDeg;
        }

        /// <summary>
        /// Maps angular dispersion half-angle (degrees) to MinimalDynamic ring scale factor.
        /// Both CombatTest and CombatNetworkTest use CanvasScaler.ScaleWithScreenSize (1920x1080),
        /// so scaling excess dispersion relative to baseDispersionDeg stays resolution-independent
        /// while expanding proportionally with camera FOV (Gunner view magnifies the ring).
        /// </summary>
        public float EvaluateRingScale(float cameraVerticalFovDeg, float screenHeightPx = 1080f, float baseRingDiameterPx = 60f)
        {
            float halfFovRad = Mathf.Clamp(cameraVerticalFovDeg, 10f, 120f) * 0.5f * Mathf.Deg2Rad;
            float tanHalfFov = Mathf.Max(0.05f, Mathf.Tan(halfFovRad));
            float excessDeg = Mathf.Max(0f, _currentDeg - _profile.baseDispersionDeg);
            float fovFactor = Mathf.Clamp(Mathf.Tan(30f * Mathf.Deg2Rad) / tanHalfFov, 1.0f, 1.75f);
            float scale = 1.0f + excessDeg * 0.42f * fovFactor;
            return Mathf.Clamp(scale, 1.0f, 2.65f);
        }
    }
}
