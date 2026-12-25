using System;
using UnityEngine;

namespace IronFrontier.Simulation
{
    /// <summary>
    /// Shared kinematic simulation configuration used identically by offline local authority
    /// and server/host network authority.
    /// </summary>
    [Serializable]
    public sealed class VehicleSimulationConfig
    {
        public float moveSpeed = 8f;
        public float reverseSpeed = 5.5f;
        public float rotationSpeedDegreesPerSecond = 60f;

        public Vector2 arenaMin = Vector2.zero;
        public Vector2 arenaMax = new Vector2(256f, 256f);
        public float boundaryMargin = 4f;

        public float footprintRadius = 1.8f;
        public float footprintHalfWidth = 1.55f;
        public float footprintHalfLength = 2.25f;
        public float collisionHeight = 1.2f;
        public float collisionBoxHalfHeight = 0.6f;
        public float collisionSkin = 0.08f;
        public float maxTraversableSlopeDegrees = 36f;

        public float fallbackGroundY = 2.0f;
        public float heightSmoothTime = 0.03f;
        public float maxGroundPenetrationBeforeClamp = 0.06f;

        public bool enableVisualTilt = true;
        public float maxVisualTiltDegrees = 34f;
        public float tiltSmoothSpeed = 10f;

        public int fixedTickRate = 60;
        public int maxCatchUpSteps = 4;

        public float WalkableNormalMinY => Mathf.Cos(maxTraversableSlopeDegrees * Mathf.Deg2Rad);
        public float FixedDeltaTime => 1f / Mathf.Max(1, fixedTickRate);

        public void Validate()
        {
            moveSpeed = Mathf.Max(0f, moveSpeed);
            reverseSpeed = Mathf.Max(0f, reverseSpeed);
            rotationSpeedDegreesPerSecond = Mathf.Max(0f, rotationSpeedDegreesPerSecond);

            footprintRadius = Mathf.Max(0.25f, footprintRadius);
            footprintHalfWidth = Mathf.Max(0.25f, footprintHalfWidth);
            footprintHalfLength = Mathf.Max(0.25f, footprintHalfLength);
            collisionHeight = Mathf.Max(0.2f, collisionHeight);
            collisionBoxHalfHeight = Mathf.Max(0.15f, collisionBoxHalfHeight);
            collisionSkin = Mathf.Max(0.01f, collisionSkin);
            maxTraversableSlopeDegrees = Mathf.Clamp(maxTraversableSlopeDegrees, 10f, 60f);

            boundaryMargin = Mathf.Max(footprintRadius + 0.25f, boundaryMargin);
            if (arenaMax.x < arenaMin.x + boundaryMargin * 2f)
            {
                arenaMax.x = arenaMin.x + boundaryMargin * 2f + 1f;
            }

            if (arenaMax.y < arenaMin.y + boundaryMargin * 2f)
            {
                arenaMax.y = arenaMin.y + boundaryMargin * 2f + 1f;
            }

            heightSmoothTime = Mathf.Max(0f, heightSmoothTime);
            maxGroundPenetrationBeforeClamp = Mathf.Max(0f, maxGroundPenetrationBeforeClamp);
            maxVisualTiltDegrees = Mathf.Clamp(maxVisualTiltDegrees, 0f, 45f);
            tiltSmoothSpeed = Mathf.Max(0.5f, tiltSmoothSpeed);

            fixedTickRate = Mathf.Clamp(fixedTickRate, 15, 120);
            maxCatchUpSteps = Mathf.Clamp(maxCatchUpSteps, 1, 8);
        }

        public VehicleSimulationConfig Clone()
        {
            var copy = (VehicleSimulationConfig)MemberwiseClone();
            copy.Validate();
            return copy;
        }
    }
}
