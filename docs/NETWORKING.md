# IronFrontier — Shared Simulation & Networking Architecture (IF-004 / IF-005, v0.05)

This document describes the Phase 1 local loopback multiplayer foundation (`v0.04` foundation + `v0.05` three-player verification & automation). All IronFrontier gameplay code remains pure GameObject / MonoBehaviour / modular C#; no ECS components or systems are authored by this project.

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
  - Sub-steps (`≤ 0.12 m`, up to `16` substeps) with 6-iteration binary search stop hulls flush with zero tunneling; prevents forward, reverse, and rotational intersection; evaluates each neighbor individually (`IsDynamicPoseTransitionAllowed`) so physical overlap never starts/worsens, skin entry stays blocked, strict separation (`SeparationProgressEpsilon = 0.00001f`) always passes, and strictly parallel non-worsening translation inside skin (`NonWorseningEpsilon = 0.000001f`, `phys == 0`) passes; binary-searches partial clear tangent slides and uses finer graze-escape yaw steps (`{1, 0.5, 0.25, 0.125, 0.0625}`) only when escaping an existing skin graze. Note: when flush face-to-face (`gap = 0.08 m`), reversing (`S` or `S+A`/`S+D`) is legitimately required before turning in place because the rectangular corner radius (`3.093 m`) exceeds both `halfWidth` (`1.75 m`) and `halfLength` (`2.55 m`).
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
  - Own tank uses olive (`localHullColor`); remote peers use deterministic distinguishable colors (slate-blue `remoteHullColor` and muted-amber `secondaryRemoteHullColor`) via `MaterialPropertyBlock` with zero simulation changes.
- **Framework-level vs application-level RPC rejection:** NGO `3.2.1` routes `InvokePermission.Everyone` packets past framework ownership filtering so our application-level `VehicleCommandValidator` explicitly checks `rpcParams.Receive.SenderClientId == OwnerClientId`, rejects unauthorized attempts, and tracks counts by reason (`UnauthorizedCount`, `NonFiniteCount`, `OutOfRangeCount`, `StaleSequenceCount`, `RateLimitedCount`). Diagnostic command injection (`SubmitRawCommandForTest` and `-ironfrontier-net-probe-{rogue-rpc,invalid-cmd}`) is compiled out of non-development builds (`#if UNITY_EDITOR || DEVELOPMENT_BUILD`), requires explicit CLI opt-in, and verifies `LoopbackAddress` (`127.0.0.1`) before sending.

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
- **Player limit & spawns:** `ConnectionApprovalCallback` caps sessions at `maxPlayers = 3` (rejecting a 4th peer with `"Session full (max 3 players)."`) and assigns distinct validated spawns `(-8, 0, 0)`, `(+8, 0, 0)`, and `(0, 0, -10)` facing `0°`.
- **Clean lifecycle & background launching (IF-005):** Handles port conflicts, failed connections, rejected clients, graceful host shutdown, client disconnect, and repeated connect/disconnect/reconnect cycles without duplicating `NetworkObject`s, cameras, `AudioListener`s, or `PlayerInputReader`s. `BootstrapSceneTransition` enables `Application.runInBackground = true` when launched with `-ironfrontier-scene NetworkTest` or `-ironfrontier-net-{host,client}` so unfocused macOS secondary processes do not pause in `NSApplicationMain` after unloading `Bootstrap`. `ReconnectAsClient()` defers `StartClient()` until the first `Update()` where `!networkManager.IsListening && !networkManager.ShutdownInProgress`.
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
- **IF-005 automated barrier & scenario harness:** `scripts/run_if005_net_smoke.sh <scenario>` coordinates Host + Client 1 + Client 2 via `<run-dir>/barrier/` (`ready-<peer>.json` → `go.signal` → warmup → `measure-start.signal` → soak/scenario → flush metrics & `done-<peer>.json`). `NetworkSessionController.ShouldWaitForAllPeersBeforeShutdown` ensures **every** peer (Host and Clients) waits for all three `done-*.json` signals before calling `Shutdown()`, except Host in `host-shutdown` (eliminating early-exit races in `disconnect-reconnect`). The validator checks exit codes (`0`) on every launched process (including `host`, `client1`, `client2` in `host-shutdown` and `client3` in `4th-client-rejected`), strict JSON schema/type/finiteness, untruncated samples (`sampleCount == totalFrameCount`), scenario-specific expected disconnect counts (`0` on uninterrupted scenarios, `1` on Host in `4th-client-rejected`, `2` on Host in `disconnect-reconnect`, `1` on clients in `host-shutdown`), zero unhandled errors, and overlap `≤ 0.001 m`.
- **Complete IF-005 final-binary connected metrics achieved on macOS:** On the hardened, post-collision-fix `v0.05` binary, all three processes recorded synchronized `300.02–300.03 s` soak metrics (`2026-12-25T16:49:42Z` → `16:54:42Z`, `17,938–17,946` frames, `truncated=False`, `59.79–59.81 FPS`, `60.00 Hz` tick/pub, `50 ms` client RTT, `0.0000 m` max authoritative & presentation overlap, `0` disconnects, `0` errors) and all 5 remaining scenarios passed (incl. `rogue-and-invalid-rpc` `506` host rejections: `12` unauth, `6` nanInf, `4` range, `347` stale, `137` rate-limited). *(Historical notes: pre-collision-fix `v0.05` `300 s` soak is superseded by this final-binary run; IF-004's `Game/Logs/if004-final-nettest/dual-client.json` remains archived as `Connecting`/`0` frames and is not counted as connected metrics.)*
- **Three-player localhost ≠ 5v5, LAN, or WAN:** Loopback `127.0.0.1` testing (`3` peers, `~17–50 ms` frame-paced RTT in dev build) does not establish production `5v5` (`10`-player), LAN, or internet/WAN readiness, cross-platform runtime acceptance, or production anti-cheat readiness. Final tank physics and production collision geometry remain deferred beyond Phase 1.
- **Future phases require:** Dedicated server / relay / NAT traversal decision, authentication, server-side hit/damage authority, client-side prediction/reconciliation, bandwidth profiling with >2 clients, packet-loss/latency simulation tests, and security review before any non-loopback binding.


## 9. IF-007 / `v0.12` Tracked-Vehicle Multiplayer (`TrackedNetworkTest.unity`, Build Index `5`)
Separate from frozen legacy `NetworkTest.unity` (`[3]`), `TrackedNetworkTest.unity` runs up to `3` loopback players (`127.0.0.1:7777`, spawns `(-10,0,0)`, `(10,0,0)`, `(0,0,-14)`) over the shared `TrackedArticulatedVehicleSimulator` (`60 Hz` ascending `NetworkObjectId` ticks, `30 Hz` unreliable `21 B` commands repeating neutral with `AllowedFlagsMask = 0x03`, configurable **`30 Hz` per-vehicle** quantized `61 B` snapshots = **`~90/s` aggregate for 3 vehicles**, `100 ms` remote buffer, coherent single-timestamp interpolation). **Application payload counters only:** `perVehicleSnapshotPubRateHz = 30.00`, `aggregateSnapshotPubRateHz = 90.01`, `appTxMessagesPerSec = 180.01` (Host) / `30.00` (Client), `appTxBytesPerSec = 10,981 B/s` (`21,960 B/s` at `60 Hz` cmp). `actualTransportPacketsAvailable = false` and `transportOverheadBytesAvailable = false` (NGO `3.2.1` `INetworkMetrics`/`INetworkHooks` and UTP `6.7.0` `AnalyticsLayer` are internal; `com.unity.multiplayer.tools` not installed). See [TURRET-AND-AIMING.md](TURRET-AND-AIMING.md) and [IF-007.md](releases/IF-007.md).

## 10. IF-011 – IF-013 Combat Networking (`CombatNetworkTest.unity`, `v0.20`–`v0.24`)
- **Frozen Phase 2 contracts preserved:** `TrackedVehicleCommandNet` (`21 B`) and `TrackedVehicleStateNet` (`61 B`) remain unchanged.
- **Composed combat DTOs (`CombatNetworkDtos.cs`, verified exact sizes):** `CombatFireIntentNet` (`10 B`, unreliable with 6-tick redundancy), `CombatShotEventNet` (`28 B`), `CombatHitEventNet` (`32 B`), `VehicleHealthSnapshotNet` (`20 B`). Full wire contract: [IF-011-NETWORK-CONTRACT.md](milestones/IF-011-NETWORK-CONTRACT.md).
- **IF-013 Lifecycle Sync (`v0.24`, `IN_PROGRESS`):** `CombatNetworkVehicleAuthority` adds `NetworkVariable`s (`_lifecycleStateNet`, `_lifecycleGenNet`, `_respawnRemNet`) so late-joining/reconnecting clients adopt current state without replaying expired destruction VFX; reliable RPCs `BroadcastDestructionClientRpc` and `BroadcastRespawnClientRpc` (epoch- & generation-guarded) synchronize transitions. Localhost 3P only — LAN/WAN deferred to Phase 6. See [IF-013.md](releases/IF-013.md).
