# IronFrontier — Shared Simulation & Networking Architecture (IF-004 / v0.04)

This document describes the IF-004 / v0.04 local loopback multiplayer foundation. All IronFrontier gameplay code remains pure GameObject / MonoBehaviour / modular C#; no ECS components or systems are authored by this project.

## 1. Approved Networking Dependencies (`Game/Packages/`)
Verified against the local Unity `6000.7.1f1` (`d6f3d73be958`) Editor bundled manifest and resolved lock file (`57 → 64` total locked packages; `0` removed, `0` upgraded):

| Package | Version | Source | Depth | Role |
|---|---|---|---|---|
| `com.unity.netcode.gameobjects` | `3.2.1` | registry | 0 | GameObject-based replication, RPCs, `NetworkObject`, `NetworkVariable`, `NetworkTickSystem` |
| `com.unity.transport` | `6.7.0` | builtin | 0 | Low-level UDP transport (`UnityTransport`), loopback-bound in IF-004 |
| `com.unity.netcode` | `7.2.0` | registry | 1 | Transitive runtime dependency of NGO `3.2.1` |
| `com.unity.entities` | `6.7.0` | builtin | 2 | Transitive vendor runtime dependency of `com.unity.netcode` `7.2.0` (no project ECS authored) |
| `com.unity.mathematics` | `1.4.0` | builtin | 1 | Transitive dependency |
| `com.unity.modules.hierarchy` | `1.0.0` | builtin | 3 | Transitive builtin module |
| `com.unity.scriptablebuildpipeline` | `4.0.3` | registry | 3 | Transitive build dependency |

Excluded (not installed): Relay, Lobby, Matchmaker, Multiplayer Services SDK, preview/git branches, cloud hosting, or third-party assets.
NGO `3.2.1` also auto-generated `Game/Assets/DefaultNetworkPrefabs.asset`, `Game/Assets/NetcodeConfig.asset`, and `Game/ProjectSettings/{EntitiesClientSettings,NetCodeClientAndServerSettings,NetCodeServerSettings}.asset`.

## 2. Assembly Architecture
Explicit dependency boundaries prevent networking, input, camera, UI, or Editor code from leaking into simulation:

```text
IronFrontier.Runtime.Simulation  (references: [])
  ├── VehicleCommand.cs                 // normalized throttle/steer + wrap-safe sequence comparison
  ├── VehicleStateSnapshot.cs           // authoritative state snapshot DTO
  ├── VehicleSimulationConfig.cs        // shared speeds, footprint, slope, arena, tick rate
  ├── VehicleFootprint.cs               // authoritative OBB footprint & exact 2D XZ SAT collision
  ├── IVehicleEnvironmentProbe.cs       // ground-height & obstacle-sweep abstraction
  ├── VehicleKinematicSimulator.cs      // extracted IF-003 movement + dynamic vehicle collision
  ├── VehicleCommandValidator.cs        // owner, finite/range, sequence, rate-cap, stale timeout
  ├── IVehicleAuthority.cs              // authority boundary contract
  └── LocalVehicleAuthority.cs          // bounded 60 Hz accumulator for offline play

IronFrontier.Runtime.Presentation  (adds Simulation)
  ├── UnityTerrainEnvironmentProbe.cs   // PhysX/Terrain probe (self-exclusion, TerrainCollider skip)
  └── TerrainPlaceholderTarget.cs       // thin offline adapter over VehicleKinematicSimulator

IronFrontier.Runtime.Networking  (Simulation, Input, Presentation, NGO, Transport)
  ├── NetworkDtos.cs                    // VehicleCommandNet & VehicleStateNet wire structs
  ├── SnapshotInterpolator.cs           // 16-slot zero-alloc remote snapshot buffer (100 ms delay)
  ├── NetworkVehicleAuthority.cs        // NGO 3.2.1 server-authoritative adapter (60 Hz tick)
  └── NetworkSessionController.cs       // loopback 127.0.0.1:7777 lifecycle, spawn, CLI flags

IronFrontier.Runtime.UI  (adds Simulation, Networking, Unity.Netcode.Runtime)
  └── NetworkStatusHud.cs               // 0.25 s throttled diagnostics + Host/Client/Disconnect
```

`PlaceholderTestTarget.cs` and `FoundationTest.unity` remain unmodified from v0.02/v0.03.

## 3. Shared Simulation Design
- **Single implementation:** Offline `EnvironmentTest` (`TerrainPlaceholderTarget` + `LocalVehicleAuthority`) and online `NetworkTest` (`NetworkVehicleAuthority`) both advance vehicles through `VehicleKinematicSimulator.Step(...)`.
- **One step per call:** `VehicleKinematicSimulator` does not read `Time.deltaTime` or hold an internal accumulator.
  - Offline: `LocalVehicleAuthority` accumulates frame delta and advances at `60 Hz` (`maxCatchUpSteps = 4`).
  - Online: `NetworkSessionController` subscribes **once** to `NetworkManager.NetworkTickSystem.Tick`, sorts active vehicles in deterministic ascending `NetworkObjectId` order, and calls `vehicle.StepServerTick(fixedDt, _authoritativeFootprints)` (never inside `FixedUpdate`).
- **Authoritative vehicle-to-vehicle collision (`VehicleFootprint.cs`):**
  - Uses exact 2D XZ Separating Axis Theorem (SAT) oriented-bounding-box (OBB) collision with vertical extent filtering and zero Unity Physics / visual-transform coupling.
  - Matches the actual `NetworkPlaceholderTank` visual track envelope (`footprintHalfWidth = 1.75 m`, `footprintHalfLength = 2.55 m`, `collisionSkin = 0.08 m`).
  - Immediately updates each vehicle's footprint in `_authoritativeFootprints` after its step inside the same `60 Hz` tick so head-on movers resolve against current authoritative states, not stale tick `N-1` or interpolated client visuals.
  - Sub-steps (`≤ 0.12 m`, up to `16` substeps) with 6-iteration binary search stop hulls flush with zero tunneling; prevents forward, reverse, and rotational intersection; permits moves/rotations that strictly reduce overlap (`SeparationProgressEpsilon = 0.00001f`) to escape any near-tangency skin graze or initial penetration without deadlock. Note: when flush face-to-face (`gap = 0.08 m`), reversing is legitimately required before turning in place because the rectangular corner radius (`3.093 m`) exceeds both `halfWidth` (`1.75 m`) and `halfLength` (`2.55 m`).
  - `TrySelectSafeSpawnPosition` checks preferred and fallback spawn points against occupied authoritative vehicle footprints and static `Environment` colliders; despawned/disconnected vehicles are removed immediately. If spawn configuration is absent/empty or every candidate and fallback position is occupied, it returns `false` explicitly and `HandleConnectionApproval` rejects the connection with `"No clear spawn position available."` (never spawning at an occupied position).
- **Preserved IF-003 behavior:** Forward (`8.0 m/s`) / reverse (`5.5 m/s`), hull rotation (`60°/s`), in-place rotation, simultaneous turning + movement, zero strafing, rotated 5-point footprint ground sampling, ground clearance, `36°` traversability slope limit, rotated `OverlapBox`/`BoxCast` obstacle collision, arena boundary containment, and safe fallback on failed ground queries. `TerrainPlaceholderTarget.SimulateStep` and `MoveWithStaticObstacleSweep` use a `1e-6f` epsilon so headless runs exceeding `10,000 FPS` never skip sub-steps.

## 4. Authority, Ownership & RPC Validation
- **Modern NGO `3.2.1` RPC API:** `[ServerRpc(RequireOwnership = ...)]` is `[Obsolete(..., error: true)]` in NGO `3.2.1`. `NetworkVehicleAuthority` uses:
  ```csharp
  [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone, Delivery = RpcDelivery.Unreliable)]
  ```
  with explicit server-side ownership validation against `rpcParams.Receive.SenderClientId == OwnerClientId` so unauthorized packets are rejected *and* counted in `RejectedCommandCount`.
- **Authoritative state:** Written exclusively by the server via `NetworkVariable<VehicleStateNet>` (`ReadPermission.Everyone`, `WritePermission.Server`) and `NetworkVariable<int> _rejectedCommandCountNet`. There is no competing `NetworkTransform`.
- **Validation rules (`VehicleCommandValidator`):**
  - Sender identity from NGO transport metadata matches `OwnerClientId` (never trust payload).
  - `Throttle` and `Steer` are finite (`!NaN`, `!Infinity`) and within `[-1, 1]`.
  - Wrap-safe sequence check (`IsSequenceNewer`) rejects duplicate and stale sequences.
  - Server-side per-client rate cap (`120` commands/second).
  - Stale-input timeout (`250 ms`) neutralizes movement if commands stop arriving.
  - Validation state resets cleanly on disconnect.
- **Host direct validated path:** On `IsServer && IsOwner`, `SubmitCommand` invokes `ProcessServerCommand(LocalClientId, cmd)` directly (bypassing unnecessary RPC serialization while executing the exact same `VehicleCommandValidator` ownership, finite, range, sequence, and rate checks). Remote clients still submit via `Rpc(SendTo.Server)`.
- **Presentation separation & smoothness:**
  - Root `transform` stores **authoritative state only** (server ticks on Host; latest received snapshot on remote Client). Zero interpolation writes touch root `transform`.
  - `visualModel` and `cameraTarget` are strictly pinned to the smoothed presentation pose (including inside `ApplyAuthoritativePose` so parent movement never introduces a mid-frame jump between `PreUpdate`/`Update` and `LateUpdate`).
  - **Host presentation:** interpolates `visualModel` + `cameraTarget` between previous and current authoritative `60 Hz` ticks (`alpha = clamp01((now - _lastAuthTickTime) / fixedDt)` — at most `16.67 ms`, zero remote snapshot buffering, zero extrapolation overshoot).
  - **Remote client presentation:** interpolates buffered snapshots (`SnapshotInterpolator`, `100 ms` delay, snaps late initial snapshot, drops out-of-order ticks, resets on spawn/despawn/reconnect).
  - Script execution order is explicit: `[DefaultExecutionOrder(-10)]` on `NetworkVehicleAuthority` / `TerrainPlaceholderTarget`, `[DefaultExecutionOrder(100)]` on `ThirdPersonOrbitCamera`.
  - While `cameraTarget == null` (Disconnected / Connecting), `ThirdPersonOrbitCamera` preserves the scene overview pose `(0, 14, -24)` instead of collapsing near `Vector3.zero`.
  - Own tank uses olive (`localHullColor`); remote tank uses slate-blue (`remoteHullColor`) via `MaterialPropertyBlock`.

## 5. Wire DTOs (`NetworkDtos.cs`)
- **`VehicleCommandNet`** (`INetworkSerializable`, client → server intent only — no position, rotation, deltaTime, or claimed sender ID): `uint Sequence`, `float Throttle`, `float Steer`.
- **`VehicleStateNet`** (`INetworkSerializable`, `IEquatable<VehicleStateNet>`, server → everyone): `uint Tick`, `Vector3 Position`, `float YawDegrees`, `Quaternion VisualLocalTilt`, `bool IsGrounded`, `uint LastProcessedSequence`, `ulong OwnerClientId`.

## 6. Default Frequencies & Tuning (Development Baseline)
| Parameter | Default | Notes |
|---|---|---|
| Fixed simulation tick | `60 Hz` | `NetworkTickSystem` online; bounded accumulator offline |
| Client command send rate | `30 Hz` | Plus immediate neutral command on release/pause/focus loss + neutral heartbeat |
| Network tick / state publication | `60 Hz` | Up to 60 Hz server-write `NetworkVariable` updates |
| Max accepted command rate | `120 / s` per client | Server-side clock |
| Stale-input timeout | `250 ms` | Server zeroes throttle/steer when silent |
| Remote interpolation delay | `100 ms` | `SnapshotInterpolator` (`16` ring slots, zero per-frame allocs) |

## 7. Session Lifecycle, Loopback Security & Pause/Focus
- **Loopback-only transport:** `UnityTransport.SetConnectionData(true, "127.0.0.1", port, "127.0.0.1")` (`forceOverrideCommandLineArgs: true`). Default port `7777` (configurable). Never binds to `0.0.0.0`, LAN, or internet interfaces.
- **Player limit & spawns:** `ConnectionApprovalCallback` caps sessions at `maxPlayers = 2` and assigns distinct valid spawns `(-8, 0, 0)` and `(+8, 0, 0)`.
- **Clean lifecycle:** Handles port conflicts, failed connections, rejected clients, host shutdown, client disconnect, and repeated connect/disconnect/reconnect cycles without duplicating `NetworkObject`s, cameras, `AudioListener`s, or `PlayerInputReader`s.
- **Multiplayer pause & focus:** `Application.runInBackground = true` during active `NetworkTest` sessions. `Time.timeScale` is **never** set to `0`. `Escape` unlocks/relocks cursor and pauses only local input; losing window focus clears only that player's commands while the host continues simulating remote clients.
- **Build Settings order:** `[0] Bootstrap.unity` → `[1] FoundationTest.unity` → `[2] EnvironmentTest.unity` (default standalone target) → `[3] NetworkTest.unity`.

## 8. Running Two Standalone macOS Instances (Host + Client)
Ensure `Game/Builds/macOS/IronFrontier.app` is built (`IronFrontier -> Build -> Build macOS (ARM64 Dev)`). Run from the repository root in two Terminal windows (or background with distinct log files):

```bash
mkdir -p Game/Logs/manual-nettest

# Terminal 1 — Host (listens on 127.0.0.1:7777 only)
./Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier \
  -screen-width 960 -screen-height 540 -screen-fullscreen 0 \
  -ironfrontier-scene NetworkTest \
  -ironfrontier-net-host \
  -ironfrontier-net-port 7777 \
  -logFile "$(pwd)/Game/Logs/manual-nettest/host.log"

# Terminal 2 — Client (connects to 127.0.0.1:7777)
./Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier \
  -screen-width 960 -screen-height 540 -screen-fullscreen 0 \
  -ironfrontier-scene NetworkTest \
  -ironfrontier-net-client \
  -ironfrontier-net-port 7777 \
  -logFile "$(pwd)/Game/Logs/manual-nettest/client.log"
```

Optional CLI flags for scripted verification (`NetworkSessionController.cs`):
- `-ironfrontier-net-quit-after <seconds>` — cleanly shuts down and exits after `<seconds>`
- `-ironfrontier-net-capture <path.png>` — captures a PNG right before exit
- `-ironfrontier-net-metrics <path.json>` — writes `NetworkMetricsReport` JSON right before exit (`131,072` preallocated samples, independent `totalFrameCount`, `samplesTruncated`, `min`/`max`/`p99`/`1% low`, authoritative & presentation overlap checks)
- `-ironfrontier-net-trace <path.csv>` — writes per-frame authoritative vs visual vs camera pose trace (`16,384` preallocated rows)
- `-ironfrontier-net-target-fps <N>` — disables VSync and sets `Application.targetFrameRate = N` (`60`, `120`, `-1`)
- `-ironfrontier-net-autodrive <throttle>,<steer>` — supplies constant normalized driving intent

To close cleanly: click **Disconnect** in the HUD or close each window (`Cmd+Q` / window close button). Always disconnect the Client or close Host cleanly so port `7777` is released before restarting. Note: on macOS, launching two copies of the exact same `.app` in the exact same instant can occasionally stall one instance on `Unloading 7 Unused Serialized files`; start Host first and wait ~`2 s` before starting Client.

## 9. Known Limitations & Future Multiplayer Requirements
- **Localhost ≠ internet:** Loopback tests (`127.0.0.1`, ~`27 ms` frame-paced RTT in dev build) do not prove WAN/internet readiness, packet loss resilience, jitter handling, NAT traversal, or bandwidth scaling.
- **No client-side prediction or reconciliation yet:** Remote clients experience input → server tick → snapshot → `100 ms` interpolation latency (~`130–180 ms` round-trip feel even locally). Prediction, reconciliation, lag compensation, and rollback are deferred beyond IF-004.
- **No ramming / mass-based pushing / damage:** Vehicle-to-vehicle collision is kinematic blocking/flush stopping with gentle tangent slide only (no momentum transfer, impact damage, or suspension).
- **macOS simultaneous-launch stall observation:** Launching two instances of the identical development `.app` bundle at the exact same moment occasionally caused one instance to pause on `Unloading 7 Unused Serialized files` before completing scene initialization; staggered startup (`Host` first, wait `~2 s`, then `Client`) worked reliably in manual playtesting.
- **CLI disconnect-exit behavior:** When Host shuts down while a scripted Client is still waiting on `-ironfrontier-net-quit-after`, the Client transitions cleanly to `Disconnected` and stays open (interactive behavior).
- **Kinematic placeholder movement only:** No Rigidbody/suspension physics, turrets, projectiles, hit validation, damage, score, or anti-cheat beyond command validation.
- **Windows target deferred:** `windows-mono` module is not installed; Windows builds and cross-OS interop tests remain `BLOCKED`.
- **Complete connected-client metrics deferred to IF-005:** In the final IF-004 corrected-build automated capture, `Game/Logs/if004-final-nettest/dual-client.json` reported `Connecting`, `0` players, and `0` measured frames (not a valid connected-client performance measurement). Full connected host and client performance verification across all three processes is required in IF-005.
- **Three-player verification & production geometry deferred:** IF-004 validated up to 2 peers (`Host + 1 Client`) with placeholder OBB collision geometry; 3-peer sessions (`Host + 2 Clients`), unauthorized remote RPC rejection across distinct processes, and 5-minute stability soak are IF-005 scope. Final production collision geometry is deferred beyond Phase 1.
- **Future phases require:** Dedicated server / relay / NAT traversal decision, authentication, server-side hit/damage authority, client-side prediction/reconciliation, bandwidth profiling with >2 clients, packet-loss/latency simulation tests, and security review before any non-loopback binding.
