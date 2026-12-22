# IronFrontier — Foundation Test Controls (IF-002 / v0.02)

Controls are defined in `Game/Assets/IronFrontier/Settings/IronFrontierInput.inputactions` (Action Map: `Foundation`, Control Scheme: `KeyboardMouse`).

## Keyboard & Mouse Bindings

| Action | Input Type | Bindings | Behavior |
|---|---|---|---|
| **Move** | `Vector2` (held) | `W`/`A`/`S`/`D` or Arrow keys | Moves `PlaceholderTankRoot` along the ground plane (world XZ), normalized so diagonal movement matches cardinal speed. Stops immediately on release, pause, or focus loss. |
| **Look** | `Vector2` (delta) | Mouse movement (`<Mouse>/delta`) | Orbits `ThirdPersonOrbitCamera` around `CameraTarget` (yaw unrestricted, pitch clamped `10°–75°`). Does **not** rotate or move the placeholder tank. |
| **Zoom** | `Axis` (delta) | Mouse scroll wheel (`<Mouse>/scroll/y`) | Zooms camera distance smoothly between `4 m` and `16 m` (default `8 m`). |
| **Pause** | `Button` (edge-triggered) | `Escape` | Toggles pause/resume once per press (holding `Escape` does not repeatedly toggle). Pressing `Escape` while paused resumes input and re-locks the cursor when focused. |

## Focus, Pause, and Cursor Behavior
- **Active & focused:** Mouse cursor is locked and hidden for smooth camera orbit (`ThirdPersonOrbitCamera`); HUD reads `State: Input Active`.
- **Paused (`Escape`):** Movement, Look, and Zoom are ignored; cursor unlocks and becomes visible; HUD reads `State: Paused`.
- **Application focus lost / suspended:** Held `Move` input and transient `Look`/`Zoom` deltas are cleared immediately; cursor unlocks and becomes visible; HUD reads `State: Unfocused`.
- **Focus regained while a movement key is still held:** Movement stays suppressed until the key is released and pressed again, preventing stuck movement after switching applications.

## Scope Note
`PlaceholderTestTarget` movement is intentionally temporary for IF-002 camera testing only. Real vehicle physics, turret rotation, and combat controls are deferred to Phase 2+.
