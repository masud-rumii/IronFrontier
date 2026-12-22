using UnityEngine;

namespace IronFrontier.Input
{
    /// <summary>
    /// Immutable normalized input state produced by <see cref="PlayerInputReader"/>.
    /// Independent of movement, camera, networking, or UI implementations.
    /// </summary>
    public readonly struct PlayerInputSnapshot
    {
        public Vector2 Move { get; }
        public Vector2 LookDelta { get; }
        public float ZoomDelta { get; }
        public bool IsPaused { get; }
        public bool HasFocus { get; }

        public bool IsInputActive => HasFocus && !IsPaused;

        public PlayerInputSnapshot(Vector2 move, Vector2 lookDelta, float zoomDelta, bool isPaused, bool hasFocus)
        {
            Move = NormalizeClamped(move);
            LookDelta = lookDelta;
            ZoomDelta = zoomDelta;
            IsPaused = isPaused;
            HasFocus = hasFocus;
        }

        public static Vector2 NormalizeClamped(Vector2 raw)
        {
            return raw.sqrMagnitude > 1f ? raw.normalized : raw;
        }
    }
}
