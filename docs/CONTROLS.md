# IronFrontier — Foundation Test Controls (IF-002 / v0.02)

Controls are defined in `Game/Assets/IronFrontier/Settings/IronFrontierInput.inputactions` (Action Map: `Foundation`, Control Scheme: `KeyboardMouse`).

## Keyboard & Mouse Bindings

| Action | Input Type | Bindings | Behavior |
|---|---|---|---|
| **Move** | `Vector2` (held) | `W`/`A`/`S`/`D` or Arrow keys | **`FoundationTest` (`PlaceholderTestTarget`):** World-XZ ground translation (normalized diagonals).<br>**`EnvironmentTest` (`TerrainPlaceholderTarget`, IF-003):** Kinematic heading-relative hull steering — `W`/`Up` forward (`8.0 m/s`), `S`/`Down` reverse (`5.5 m/s`), `A`/`Left` rotate hull left (`60°/s`), `D`/`Right` rotate hull right (`60°/s`); supports in-place rotation and simultaneous turning + movement with zero sideways strafing. Stops immediately on release, pause, or focus loss. |
| **Look** | `Vector2` (delta) | Mouse movement (`<Mouse>/delta`) | Orbits `ThirdPersonOrbitCamera` around `CameraTarget` (yaw unrestricted, pitch clamped `10°–75°`). Does **not** rotate or move the placeholder tank. |
| **Zoom** | `Axis` (delta) | Mouse scroll wheel (`<Mouse>/scroll/y`) | Zooms camera distance smoothly between `4 m` and `16 m` (default `8 m`). |
| **Pause** | `Button` (edge-triggered) | `Escape` | Toggles pause/resume once per press (holding `Escape` does not repeatedly toggle). Pressing `Escape` while paused resumes input and re-locks the cursor when focused. |
| **Start Benchmark** *(IF-003 `EnvironmentTest`)* | Keyboard | `F9` | Starts the opt-in `10 s` warmup + `60 s` measured road-loop benchmark (`env_road_loop_v1`), suspending player input during capture. |
| **Cancel Benchmark** *(IF-003 `EnvironmentTest`)* | Keyboard | `F10` | Cancels an active benchmark immediately and restores exact player pose and control. |

## Focus, Pause, and Cursor Behavior
- **Active & focused:** Mouse cursor is locked and hidden for smooth camera orbit (`ThirdPersonOrbitCamera`); HUD reads `State: Input Active`.
- **Paused (`Escape`):** Movement, Look, and Zoom are ignored; cursor unlocks and becomes visible; HUD reads `State: Paused`.
- **Application focus lost / suspended:** Held `Move` input and transient `Look`/`Zoom` deltas are cleared immediately; cursor unlocks and becomes visible; HUD reads `State: Unfocused`.
- **Focus regained while a movement key is still held:** Movement stays suppressed until the key is released and pressed again, preventing stuck movement after switching applications.

## Scope Note
`PlaceholderTestTarget` and `TerrainPlaceholderTarget` / `NetworkVehicleAuthority` movement are intentionally temporary for Phase 1 camera, terrain, and networking verification. Real vehicle physics, turret rotation, and combat controls are deferred to Phase 2+.

## IF-004 Network Test Controls (`NetworkTest.unity`)
| Control | Action | Behavior |
|---|---|---|
| **WASD / Arrow keys** | Drive / Turn | Submits normalized throttle & steer commands (`30 Hz` + immediate neutral on release/pause/focus loss) to the server-authoritative `NetworkVehicleAuthority`. Controls **only** the local player's owned vehicle. |
| **Mouse movement** | Orbit | Orbits the local player's `ThirdPersonOrbitCamera` independently of hull rotation. |
| **Scroll wheel** | Zoom | Zooms camera distance smoothly (`4–16 m`). |
| **Escape** | Toggle local pause / cursor | Unlocks cursor so HUD buttons are clickable and pauses **local input only** — does **not** set `Time.timeScale = 0` or pause the authoritative server session. |
| **Host / Client / Disconnect** | Session buttons | Starts loopback Host (`127.0.0.1:7777`), connects as loopback Client, or disconnects cleanly. Cursor stays unlocked while disconnected or paused. |

When an application window loses focus, held movement clears and sends neutral commands so only that player stops; an unfocused Host continues simulating connected remote clients.

In IF-005 (`v0.05`, accepted for macOS loopback scope), `NetworkTest` supports up to `3` loopback players (`127.0.0.1:7777`, spawns `(-8,0,0)`, `(8,0,0)`, `(0,0,-10)`): local vehicle is olive green, remote peers are slate-blue and muted-amber. If two vehicles are flush face-to-face (`0.08 m` skin gap), in-place turning legitimately clips the rectangular corner arc (`3.093 m > 2.55 m`); hold `S` (or `S+A` / `S+D`) to reverse briefly until the corner clears, then turn and drive normally. Development diagnostic CLI flags (`-ironfrontier-net-probe-rogue-rpc`, `-ironfrontier-net-probe-invalid-cmd`) are compiled out of non-development builds and are not exposed in gameplay UI.

## IF-006 Tracked Vehicle Controls (`VehicleDynamicsTest.unity`, `v0.10`)
| Control | Action | Behavior |
|---|---|---|
| **W / Up** | Throttle forward | Accelerates up to `45 km/h` (`12.5 m/s`) using mass/power/traction curve; brakes first if reversing. |
| **S / Down** | Brake / reverse | Service-brakes when moving forward (`> 0.25 m/s` on flat/downhill), then reverses up to `18 km/h` (`5.0 m/s`). |
| **A / D (Left / Right)** | Differential steering | Counter-rotates tracks in place (neutral turn, `~46 deg/s` dry gravel); feathers/brakes inner track proportionally at speed for wider arcs. |
| **Release W / S** | Neutral coast | Preserves momentum under rolling resistance and aerodynamic drag; traction-limited parking hold engages below `0.25 m/s`. |
| **Space** | Service brake *(tracked-only)* | Applies full service brake (`260 kN`, clamped by surface grip) without modifying legacy scenes. |
| **R** | Reset *(dev-only)* | Resets authoritative pose, velocities, input, suspension history, and camera target to spawn. |
| **Mouse / Scroll** | Orbit / Zoom | Independent smoothed orbit & zoom (`4–16 m`). |
| **Escape** | Pause / Resume | Freezes tracked simulation cleanly and resets accumulator so resume never jumps. |


## IF-007 Articulated Turret & Aiming Controls (`TrackedAimTest.unity` & `TrackedNetworkTest.unity`, `v0.12`)
Applies to articulated tracked-vehicle scenes **only** (legacy `FoundationTest`, `EnvironmentTest`, `NetworkTest`, and `VehicleDynamicsTest` remain unchanged):

| Control | Action | Behavior |
|---|---|---|
| **W / S / A / D** | Drive / Steer | Same `TrackedVehicleSimulator` handling (`45 / 18 km/h`, brake-before-reverse, neutral turn) |
| **Space** | Service brake | Full traction-limited service brake |
| **Mouse movement** | Aim | Adjusts desired world-space aim direction (camera orbits when holding `RMB`) |
| **Hold Right Mouse Button (`RMB`)** | Free-look | Orbits camera while preserving desired world aim; smooth return on release with zero snap or aim delta |
| **Shift** | Aiming view toggle | Smoothly switches `ThirdPerson` (`FOV 60°`, `4–18 m`) ↔ `Gunner` (`FOV 40°`) |
| **Scroll wheel** | Zoom | Third-person camera distance (`4–18 m`) |
| **Escape** | Pause / Release cursor | Unlocks cursor (local-only in `TrackedNetworkTest`; freezes offline sim in `TrackedAimTest`) |
| **R** *(offline `TrackedAimTest`)* | Reset | Resets vehicle, suspension, turret, barrel, and camera to spawn |
