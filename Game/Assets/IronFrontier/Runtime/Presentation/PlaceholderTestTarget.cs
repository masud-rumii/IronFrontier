using IronFrontier.Input;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Bounded, frame-rate-independent placeholder target movement for IF-002 camera testing.
    /// Explicitly temporary: will be replaced by real vehicle simulation in Phase 2.
    /// Independent of camera orientation so orbiting the camera never moves or rotates the target.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlaceholderTestTarget : MonoBehaviour
    {
        [SerializeField] private PlayerInputReader inputReader;
        [SerializeField] [Min(0f)] private float moveSpeed = 6f;
        [SerializeField] [Min(1f)] private float arenaHalfExtent = 40f;

        public float MoveSpeed => moveSpeed;
        public float ArenaHalfExtent => arenaHalfExtent;

        public void Configure(PlayerInputReader reader, float speed = 6f, float halfExtent = 40f)
        {
            inputReader = reader;
            moveSpeed = Mathf.Max(0f, speed);
            arenaHalfExtent = Mathf.Max(1f, halfExtent);
        }

        private void OnValidate()
        {
            moveSpeed = Mathf.Max(0f, moveSpeed);
            arenaHalfExtent = Mathf.Max(1f, arenaHalfExtent);
        }

        private void Update()
        {
            if (inputReader == null || !inputReader.IsInputActive)
            {
                return;
            }

            Vector2 move = inputReader.Move;
            if (move.sqrMagnitude <= 0f)
            {
                return;
            }

            Vector3 position = transform.position;
            position.x = Mathf.Clamp(position.x + move.x * moveSpeed * Time.deltaTime, -arenaHalfExtent, arenaHalfExtent);
            position.z = Mathf.Clamp(position.z + move.y * moveSpeed * Time.deltaTime, -arenaHalfExtent, arenaHalfExtent);
            transform.position = position;
        }
    }
}
