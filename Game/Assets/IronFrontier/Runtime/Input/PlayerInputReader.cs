using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace IronFrontier.Input
{
    /// <summary>
    /// Reads IronFrontier Input System actions into a normalized, focus- and pause-aware state.
    /// Transient Look and Zoom deltas accumulate until consumed and are cleared on pause,
    /// focus loss, suspension, or disable.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerInputReader : MonoBehaviour
    {
        private const string ActionMapName = "Foundation";
        private const string CombatActionMapName = "Combat";
        private const string MoveActionName = "Move";
        private const string LookActionName = "Look";
        private const string ZoomActionName = "Zoom";
        private const string PauseActionName = "Pause";
        private const string FirePrimaryActionName = "FirePrimary";

        [SerializeField] private InputActionAsset inputActionsAsset;

        private InputActionAsset _runtimeActions;
        private InputActionMap _actionMap;
        private InputActionMap _combatActionMap;
        private InputAction _moveAction;
        private InputAction _lookAction;
        private InputAction _zoomAction;
        private InputAction _pauseAction;
        private InputAction _fireAction;

        private Vector2 _rawMove;
        private Vector2 _move;
        private Vector2 _pendingLookDelta;
        private float _pendingZoomDelta;
        private bool _isPaused;
        private bool _hasFocus = true;
        private bool _isSuspended;
        private bool _pauseKeyHeld;
        private bool _requireFreshMoveAfterFocusLoss;
        private bool _fireHeld;
        private bool _firePressedPending;
        private bool _requireFreshFireAfterFocusLoss;
        private bool _isSubscribed;

        public bool IsPaused => _isPaused;
        public bool HasFocus => _hasFocus && !_isSuspended;
        public bool IsInputActive => isActiveAndEnabled && HasFocus && !_isPaused;
        public Vector2 Move => IsInputActive ? _move : Vector2.zero;
        public Vector2 PendingLookDelta => IsInputActive ? _pendingLookDelta : Vector2.zero;
        public float PendingZoomDelta => IsInputActive ? _pendingZoomDelta : 0f;
        public bool HasCombatMap => _combatActionMap != null && _fireAction != null;
        public bool IsFireHeld => IsInputActive && !_requireFreshFireAfterFocusLoss && _fireHeld;
        public bool FirePressedPending => IsInputActive && !_requireFreshFireAfterFocusLoss && _firePressedPending;

        public bool ConsumeFirePressed()
        {
            if (!IsInputActive || _requireFreshFireAfterFocusLoss)
            {
                _firePressedPending = false;
                return false;
            }
            bool pressed = _firePressedPending;
            _firePressedPending = false;
            return pressed;
        }

        public PlayerInputSnapshot CurrentSnapshot =>
            new PlayerInputSnapshot(Move, PendingLookDelta, PendingZoomDelta, _isPaused, HasFocus);

        public void ConfigureAsset(InputActionAsset asset)
        {
            if (inputActionsAsset == asset && _runtimeActions != null)
            {
                return;
            }

            ClearAllInput();
            _pauseKeyHeld = false;
            _requireFreshMoveAfterFocusLoss = false;
            TeardownActions();
            inputActionsAsset = asset;

            if (isActiveAndEnabled && inputActionsAsset != null)
            {
                InitializeAndEnableActions();
            }
        }

        public Vector2 ConsumeLookDelta()
        {
            if (!IsInputActive)
            {
                _pendingLookDelta = Vector2.zero;
                return Vector2.zero;
            }

            Vector2 delta = _pendingLookDelta;
            _pendingLookDelta = Vector2.zero;
            return delta;
        }

        public float ConsumeZoomDelta()
        {
            if (!IsInputActive)
            {
                _pendingZoomDelta = 0f;
                return 0f;
            }

            float delta = _pendingZoomDelta;
            _pendingZoomDelta = 0f;
            return delta;
        }

        public void SetPaused(bool paused)
        {
            if (_isPaused == paused)
            {
                return;
            }

            _isPaused = paused;
            ClearTransientDeltas();

            if (_isPaused)
            {
                _move = Vector2.zero;
            }
            else if (!_requireFreshMoveAfterFocusLoss && _rawMove.sqrMagnitude > 0f)
            {
                _move = PlayerInputSnapshot.NormalizeClamped(_rawMove);
            }
        }

        public void TogglePause()
        {
            SetPaused(!_isPaused);
        }

        public void ClearAllInput()
        {
            _rawMove = Vector2.zero;
            _move = Vector2.zero;
            ClearTransientDeltas();
        }

        private void ClearTransientDeltas()
        {
            _pendingLookDelta = Vector2.zero;
            _pendingZoomDelta = 0f;
            _firePressedPending = false;
        }

        private void ClearCombatInput(bool requireFreshPress)
        {
            _fireHeld = false;
            _firePressedPending = false;
            _requireFreshFireAfterFocusLoss = requireFreshPress;
        }

        private void OnEnable()
        {
            _hasFocus = Application.isFocused || Application.isBatchMode;
            _isSuspended = false;
            InitializeAndEnableActions();
        }

        private void OnDisable()
        {
            ClearAllInput();
            ClearCombatInput(requireFreshPress: false);
            _pauseKeyHeld = false;
            _requireFreshMoveAfterFocusLoss = false;
            TeardownActions();
        }

        private void OnDestroy()
        {
            TeardownActions();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            _hasFocus = hasFocus;
            ClearTransientDeltas();

            if (!hasFocus)
            {
                _move = Vector2.zero;
                _pauseKeyHeld = false;
                _requireFreshMoveAfterFocusLoss = true;
                ClearCombatInput(requireFreshPress: true);
            }
            else
            {
                HandleFocusOrResume();
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            _isSuspended = pauseStatus;
            ClearTransientDeltas();

            if (pauseStatus)
            {
                _move = Vector2.zero;
                _pauseKeyHeld = false;
                _requireFreshMoveAfterFocusLoss = true;
                ClearCombatInput(requireFreshPress: true);
            }
            else if (_hasFocus)
            {
                HandleFocusOrResume();
            }
        }

        private void HandleFocusOrResume()
        {
            // Ignore any movement keys still physically held at the moment focus/execution returns.
            if (_moveAction != null)
            {
                Vector2 liveMove = _moveAction.ReadValue<Vector2>();
                _rawMove = liveMove;
                _requireFreshMoveAfterFocusLoss = liveMove.sqrMagnitude > 0.0001f;
            }
            else
            {
                _rawMove = Vector2.zero;
                _requireFreshMoveAfterFocusLoss = false;
            }

            if (_fireAction != null)
            {
                bool liveFire = _fireAction.ReadValue<float>() > 0.5f;
                _fireHeld = false;
                _firePressedPending = false;
                _requireFreshFireAfterFocusLoss = liveFire;
            }
            else
            {
                ClearCombatInput(requireFreshPress: false);
            }

            _move = Vector2.zero;
        }

        private void InitializeAndEnableActions()
        {
            if (inputActionsAsset == null)
            {
                Debug.LogWarning("[IronFrontier.Input] PlayerInputReader has no InputActionAsset assigned.");
                return;
            }

            if (_runtimeActions == null)
            {
                _runtimeActions = Instantiate(inputActionsAsset);
                _actionMap = _runtimeActions.FindActionMap(ActionMapName, true);
                _moveAction = _actionMap.FindAction(MoveActionName, true);
                _lookAction = _actionMap.FindAction(LookActionName, true);
                _zoomAction = _actionMap.FindAction(ZoomActionName, true);
                _pauseAction = _actionMap.FindAction(PauseActionName, true);

                // Optional Combat map preserves compatibility with legacy test InputActionAssets.
                _combatActionMap = _runtimeActions.FindActionMap(CombatActionMapName, throwIfNotFound: false);
                _fireAction = _combatActionMap != null ? _combatActionMap.FindAction(FirePrimaryActionName, throwIfNotFound: false) : null;
            }

            Subscribe();
            _actionMap.Enable();
            if (_combatActionMap != null) _combatActionMap.Enable();
        }

        private void Subscribe()
        {
            if (_isSubscribed || _moveAction == null)
            {
                return;
            }

            _moveAction.performed += OnMove;
            _moveAction.canceled += OnMoveCanceled;
            _pauseAction.started += OnPauseStarted;
            _pauseAction.canceled += OnPauseCanceled;
            if (_fireAction != null)
            {
                _fireAction.started += OnFireStarted;
                _fireAction.canceled += OnFireCanceled;
            }
            InputSystem.onAfterUpdate += OnAfterInputUpdate;
            _isSubscribed = true;
        }

        private void Unsubscribe()
        {
            InputSystem.onAfterUpdate -= OnAfterInputUpdate;
            if (!_isSubscribed || _moveAction == null)
            {
                _isSubscribed = false;
                return;
            }

            _moveAction.performed -= OnMove;
            _moveAction.canceled -= OnMoveCanceled;
            _pauseAction.started -= OnPauseStarted;
            _pauseAction.canceled -= OnPauseCanceled;
            if (_fireAction != null)
            {
                _fireAction.started -= OnFireStarted;
                _fireAction.canceled -= OnFireCanceled;
            }
            _isSubscribed = false;
        }

        private void TeardownActions()
        {
            Unsubscribe();

            if (_combatActionMap != null)
            {
                _combatActionMap.Disable();
            }

            if (_actionMap != null)
            {
                _actionMap.Disable();
            }

            if (_runtimeActions != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_runtimeActions);
                }
                else
                {
                    DestroyImmediate(_runtimeActions);
                }
            }

            _runtimeActions = null;
            _actionMap = null;
            _combatActionMap = null;
            _moveAction = null;
            _lookAction = null;
            _zoomAction = null;
            _pauseAction = null;
            _fireAction = null;
        }

        private void OnMove(InputAction.CallbackContext context)
        {
            _rawMove = context.ReadValue<Vector2>();

            if (_requireFreshMoveAfterFocusLoss)
            {
                // Release guard only once the held direction changes back to zero first.
                if (_rawMove.sqrMagnitude <= 0.0001f)
                {
                    _requireFreshMoveAfterFocusLoss = false;
                }

                _move = Vector2.zero;
                return;
            }

            _move = IsInputActive ? PlayerInputSnapshot.NormalizeClamped(_rawMove) : Vector2.zero;
        }

        private void OnMoveCanceled(InputAction.CallbackContext context)
        {
            _rawMove = Vector2.zero;
            _move = Vector2.zero;
            _requireFreshMoveAfterFocusLoss = false;
        }

        private void OnAfterInputUpdate()
        {
            if (this == null)
            {
                InputSystem.onAfterUpdate -= OnAfterInputUpdate;
                return;
            }
            if (!IsInputActive || _lookAction == null || _zoomAction == null)
            {
                return;
            }

            // Sample cumulative DeltaControl values once per dynamic/manual update
            // to avoid triangular double-counting when multiple events occur in one update
            // (e.g., separated by a button event that prevents FastMouse.MergeForward).
            InputUpdateType updateType = InputState.currentUpdateType;
            if ((updateType & (InputUpdateType.Dynamic | InputUpdateType.Manual)) == 0)
            {
                return;
            }

            Vector2 lookDelta = _lookAction.ReadValue<Vector2>();
            if (lookDelta.sqrMagnitude > 0f)
            {
                _pendingLookDelta += lookDelta;
            }

            float zoomDelta = _zoomAction.ReadValue<float>();
            if (!Mathf.Approximately(zoomDelta, 0f))
            {
                _pendingZoomDelta += zoomDelta;
            }
        }

        private void OnPauseStarted(InputAction.CallbackContext context)
        {
            if (!HasFocus || _pauseKeyHeld)
            {
                return;
            }

            // Edge-triggered: Escape toggles pause/resume once per key press even while paused.
            _pauseKeyHeld = true;
            TogglePause();
        }

        private void OnPauseCanceled(InputAction.CallbackContext context)
        {
            _pauseKeyHeld = false;
        }

        private void OnFireStarted(InputAction.CallbackContext context)
        {
            if (!IsInputActive)
            {
                _fireHeld = false;
                _firePressedPending = false;
                return;
            }
            if (_requireFreshFireAfterFocusLoss)
            {
                return;
            }
            _fireHeld = true;
            _firePressedPending = true;
        }

        private void OnFireCanceled(InputAction.CallbackContext context)
        {
            _fireHeld = false;
            _requireFreshFireAfterFocusLoss = false;
        }
    }
}
