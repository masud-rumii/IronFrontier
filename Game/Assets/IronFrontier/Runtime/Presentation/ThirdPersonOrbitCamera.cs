using IronFrontier.Input;
using UnityEngine;

namespace IronFrontier.Presentation
{
    /// <summary>
    /// Independent third-person orbit, follow, and zoom camera for IF-002 foundation testing.
    /// Never rotates or moves the target transform. Mouse delta and scroll wheel are not
    /// multiplied by Time.deltaTime. Collision avoidance is deferred to IF-003.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class ThirdPersonOrbitCamera : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private Transform cameraTarget;
        [SerializeField] private PlayerInputReader inputReader;

        [Header("Distance (metres)")]
        [SerializeField] private float defaultDistance = 8f;
        [SerializeField] private float minDistance = 4f;
        [SerializeField] private float maxDistance = 16f;

        [Header("Elevation (degrees)")]
        [SerializeField] private float defaultElevationDegrees = 25f;
        [SerializeField] private float minElevationDegrees = 10f;
        [SerializeField] private float maxElevationDegrees = 75f;

        [Header("Optics & Follow")]
        [SerializeField] private float fieldOfView = 60f;
        [SerializeField] private float followSmoothTime = 0.15f;

        [Header("Sensitivity")]
        [SerializeField] private float mouseSensitivity = 0.15f;
        [SerializeField] private float zoomSensitivity = 1.0f;

        [Header("Cursor")]
        [SerializeField] private bool manageCursorState = true;

        private Camera _camera;
        private float _yawDegrees;
        private float _elevationDegrees;
        private float _distance;
        private Vector3 _smoothedPivot;
        private Vector3 _pivotVelocity;
        private bool _pivotInitialized;
        private bool _lastInputActive;

        public float YawDegrees => _yawDegrees;
        public float ElevationDegrees => _elevationDegrees;
        public float Distance => _distance;
        public float MinDistance => minDistance;
        public float MaxDistance => maxDistance;
        public float MinElevationDegrees => minElevationDegrees;
        public float MaxElevationDegrees => maxElevationDegrees;
        public float DefaultDistance => defaultDistance;
        public float DefaultElevationDegrees => defaultElevationDegrees;
        public float FieldOfView => fieldOfView;
        public float FollowSmoothTime => followSmoothTime;

        public void Configure(Transform target, PlayerInputReader reader, bool shouldManageCursor = true)
        {
            cameraTarget = target;
            inputReader = reader;
            manageCursorState = shouldManageCursor;
            ValidateConfiguration();
            ResetView();
        }

        public void ResetView()
        {
            ValidateConfiguration();
            _yawDegrees = 0f;
            _elevationDegrees = ClampElevation(defaultElevationDegrees, minElevationDegrees, maxElevationDegrees);
            _distance = ClampDistance(defaultDistance, minDistance, maxDistance);
            _pivotVelocity = Vector3.zero;

            if (cameraTarget != null)
            {
                _smoothedPivot = cameraTarget.position;
                _pivotInitialized = true;
            }
            else
            {
                _pivotInitialized = false;
            }

            ApplyCameraTransform();
        }

        public void ApplyOrbitInput(Vector2 lookDelta)
        {
            _yawDegrees = NormalizeYaw(_yawDegrees + lookDelta.x * mouseSensitivity);
            _elevationDegrees = ClampElevation(
                _elevationDegrees - lookDelta.y * mouseSensitivity,
                minElevationDegrees,
                maxElevationDegrees);
        }

        public void ApplyZoomInput(float zoomDelta)
        {
            _distance = ClampDistance(
                _distance - zoomDelta * zoomSensitivity,
                minDistance,
                maxDistance);
        }

        public static float ClampDistance(float value, float min, float max)
        {
            return Mathf.Clamp(value, min, max);
        }

        public static float ClampElevation(float value, float min, float max)
        {
            return Mathf.Clamp(value, min, max);
        }

        public static float NormalizeYaw(float yaw)
        {
            return Mathf.Repeat(yaw, 360f);
        }

        public void ValidateConfiguration()
        {
            minDistance = Mathf.Max(0.5f, minDistance);
            maxDistance = Mathf.Max(minDistance, maxDistance);
            defaultDistance = ClampDistance(defaultDistance, minDistance, maxDistance);

            minElevationDegrees = Mathf.Clamp(minElevationDegrees, -89f, 89f);
            maxElevationDegrees = Mathf.Clamp(maxElevationDegrees, minElevationDegrees, 89f);
            defaultElevationDegrees = ClampElevation(defaultElevationDegrees, minElevationDegrees, maxElevationDegrees);

            fieldOfView = Mathf.Clamp(fieldOfView, 20f, 120f);
            followSmoothTime = Mathf.Max(0f, followSmoothTime);
            mouseSensitivity = Mathf.Max(0.001f, mouseSensitivity);
            zoomSensitivity = Mathf.Max(0.001f, zoomSensitivity);
        }

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            ValidateConfiguration();
            if (_camera != null)
            {
                _camera.fieldOfView = fieldOfView;
            }

            ResetView();
        }

        private void OnEnable()
        {
            ApplyCursorState(inputReader != null && inputReader.IsInputActive);
        }

        private void OnDisable()
        {
            if (manageCursorState)
            {
                UnlockCursor();
            }
        }

        private void OnValidate()
        {
            ValidateConfiguration();
            if (_camera == null)
            {
                _camera = GetComponent<Camera>();
            }

            if (_camera != null)
            {
                _camera.fieldOfView = fieldOfView;
            }
        }

        private void LateUpdate()
        {
            if (inputReader != null)
            {
                bool active = inputReader.IsInputActive;
                if (active != _lastInputActive)
                {
                    ApplyCursorState(active);
                    _lastInputActive = active;
                }

                if (active)
                {
                    Vector2 lookDelta = inputReader.ConsumeLookDelta();
                    float zoomDelta = inputReader.ConsumeZoomDelta();

                    if (lookDelta.sqrMagnitude > 0f)
                    {
                        ApplyOrbitInput(lookDelta);
                    }

                    if (!Mathf.Approximately(zoomDelta, 0f))
                    {
                        ApplyZoomInput(zoomDelta);
                    }
                }
            }

            if (cameraTarget != null)
            {
                if (!_pivotInitialized)
                {
                    _smoothedPivot = cameraTarget.position;
                    _pivotInitialized = true;
                }
                else if (followSmoothTime <= 0.0001f)
                {
                    _smoothedPivot = cameraTarget.position;
                    _pivotVelocity = Vector3.zero;
                }
                else
                {
                    _smoothedPivot = Vector3.SmoothDamp(
                        _smoothedPivot,
                        cameraTarget.position,
                        ref _pivotVelocity,
                        followSmoothTime);
                }
            }

            ApplyCameraTransform();
        }

        private void ApplyCameraTransform()
        {
            if (!_pivotInitialized && cameraTarget != null)
            {
                _smoothedPivot = cameraTarget.position;
                _pivotInitialized = true;
            }

            Quaternion orbitRotation = Quaternion.Euler(_elevationDegrees, _yawDegrees, 0f);
            Vector3 offset = orbitRotation * new Vector3(0f, 0f, -_distance);
            transform.position = _smoothedPivot + offset;
            transform.rotation = orbitRotation;
        }

        private void ApplyCursorState(bool active)
        {
            if (!manageCursorState || Application.isBatchMode)
            {
                return;
            }

            if (active)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            else
            {
                UnlockCursor();
            }
        }

        private static void UnlockCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
