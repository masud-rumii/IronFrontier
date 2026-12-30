# Architecture decision log
Baseline decisions:
- ADR-001 (accepted, 2026-12-21, owner authorization for IF-001): Unity 6 LTS `6000.7.1f1` (`d6f3d73be958`, Apple Silicon `arm64`) + URP `17.7.0`, standard Mono backend, Input System `6.7.0` (core package), Test Framework `1.9.0`, uGUI `2.7.0`, Visual Studio Editor `2.0.29`. Exact versions locked in `Game/Packages/packages-lock.json` and documented in `docs/SETUP.md`.
- ADR-002 (accepted, 2026-12-25, Phase 1 / v0.05 closeout, macOS loopback scope): GameObject-based implementation; no project-authored DOTS/ECS in Phase 1. *(Transitive vendor runtime dependency `com.unity.entities 6.7.0` is pulled automatically by `com.unity.netcode.gameobjects 3.2.1` → `com.unity.netcode 7.2.0`; zero IronFrontier ECS components or systems exist.)*
- ADR-003 (accepted, 2026-12-25, Phase 1 / v0.05 closeout, macOS loopback scope): Shared local/server simulation (`IronFrontier.Runtime.Simulation`); Netcode for GameObjects `3.2.1` + Unity Transport `6.7.0`, loopback-only `127.0.0.1:7777`. Detailed selection and validation recorded in accepted ADR-010 and ADR-011. *(Does not authorize WAN/LAN exposure or claim 5v5 readiness.)*
- ADR-004 (accepted, 2026-12-21, owner authorization for IF-001): Zero paid assets; external assets only after provenance review.
- ADR-005 (accepted for IF-002 matrix, 2026-12-22): Desktop targets are macOS (`ARM64`, Mono, Metal — built in IF-002; Intel/Universal deferred) and Windows (`x64`, Mono — build pipeline configured, module install and runtime test deferred/BLOCKED until authorized and Windows host available).

## Recorded entries

### ADR-008 — Standalone development startup flow (`BootstrapSceneTransition`)
- **Date:** 2026-12-22 (accepted 2026-12-23 at IF-002 closeout)
- **Status:** accepted
- **Context:** `Bootstrap.unity` must remain index `0` and minimal for IF-001 compatibility while standalone development builds should automatically enter `FoundationTest.unity` with a single active camera and audio listener.
- **Options:** (a) Replace `Bootstrap.unity` at index `0` with `FoundationTest.unity` (breaks IF-001 test); (b) Add a persistent singleton bootstrapper; (c) Add a minimal `BootstrapSceneTransition` component in `Bootstrap.unity` with `loadOnlyOutsideEditor = true` calling `SceneManager.LoadScene("FoundationTest", LoadSceneMode.Single)`.
- **Decision:** Option (c). Preserves all 6 IF-001 EditMode tests untouched, keeps `Bootstrap.unity` minimal in Editor Play Mode, avoids persistent singletons, and guarantees exactly one active camera and audio listener after transition.
- **Consequences:** Opening `FoundationTest.unity` directly works standalone in Editor Play Mode; launching the standalone `.app` enters `Bootstrap` then immediately transitions to `FoundationTest`.
- **Approving owner:** Project owner & architect (IF-002 approval and closeout, 2026-12-23)
- **Related milestone:** IF-002

### ADR-009 — IF-003 deterministic terrain, layers, shadow distance, and startup target
- **Date:** 2026-12-23
- **Status:** accepted (2026-12-23, macOS scope)
- **Context:** IF-003 needs a reproducible `256×256 m` test terrain with reliable self-collision exclusion, overhead-arch ground clearance, readable terrain shadows, repeatable Metal benchmarks, and automatic launch into `EnvironmentTest` without regressing `FoundationTest`.
- **Decision:** Keep `PlaceholderTestTarget` untouched and add `TerrainPlaceholderTarget` (`EnvironmentTest` only); add layers `Terrain` (`8`), `Environment` (`9`), `PlayerPlaceholder` (`10`); enable `ThirdPersonOrbitCamera` collision avoidance only in `EnvironmentTest`; raise `PC_RPAsset.m_ShadowDistance` from `50 m` to `100 m`; point `BootstrapSceneTransition` to `EnvironmentTest` (`loadOnlyOutsideEditor = true`) while preserving `[0] Bootstrap`, `[1] FoundationTest`, `[2] EnvironmentTest`; preallocate `131,072` benchmark samples (`~512 KB`) and support opt-in `-ironfrontier-benchmark*` CLI flags outputting to `Application.persistentDataPath/Benchmarks/` (or explicit directory).
- **Consequences:** All 25 prior tests remain valid (two startup tests explicitly reflect the new default target while retaining `FoundationTest` transition coverage); zero new packages or external assets; macOS M4 baseline benchmarks run untruncated at both `720p` and `1080p`. Post-playtest corrections (2026-12-23): (1) refined `TerrainGenerator` (eliminated `79°` road canyon & `56–73°` ramp side-skirts; `maxSlope = 33.03°`, zero cells `> 35°`), fixed `TerrainData` asset-creation-before-`SetAlphamaps` splat persistence, added terrain-height floor & arena-bounds enforcement to `ThirdPersonOrbitCamera`, added footprint sampling, `36°` traversability limit, `34°` visual tilt limit, and short-first `SnapToGroundImmediate()` to `TerrainPlaceholderTarget`, and added opt-in `-ironfrontier-capture-shots` CLI mode; (2) per owner playtest finding, switched `TerrainPlaceholderTarget` (`EnvironmentTest` only; `PlaceholderTestTarget` / `FoundationTest` preserved) to kinematic heading-relative hull steering (`W`/`S` forward/reverse `8.0`/`5.5 m/s`, `A`/`D` rotate `60°/s`, zero strafing, rotated `OverlapBox`/`BoxCast` collision, rotated 5-point ground sampling, hull-local tilt) and updated `EnvironmentBenchmarkRunner` to steer along the waypoint loop; (3) at closeout, added actual horizontal distance/waypoint/lap/meaningful-traversal reporting and a finalization guard ensuring control restoration on cancel, disable, and I/O failure.
- **Approving owner:** Product owner (`23/23` manual tests) & independent architect (IF-003 approval and closeout, 2026-12-23, macOS scope; Windows deferred/`BLOCKED`)
- **Related milestone:** IF-003

### ADR-010 — Shared simulation extraction and NGO `3.2.1` + Unity Transport `6.7.0`
- **Date:** 2026-12-23 (accepted 2026-12-25 at IF-004 closeout)
- **Status:** accepted (2026-12-25, macOS loopback scope)
- **Context:** IF-004 requires a single shared simulation driving both local offline and online host/client play on Unity `6000.7.1f1`, with official released networking packages only, GameObject/MonoBehaviour gameplay, loopback-only test sessions, and strict server command validation.
- **Options:** (a) Force NGO `2.x` (targets Unity `6000.0–6000.6`, incompatible with `6000.7.1f1` bundled packages); (b) Install preview/fork packages (prohibited); (c) Install Unity `6000.7.1f1`-bundled `com.unity.netcode.gameobjects 3.2.1` + builtin `com.unity.transport 6.7.0`, accept its mandatory transitive `com.unity.netcode 7.2.0` / `com.unity.entities 6.7.0` vendor runtime prerequisite while keeping all project code pure GameObject/MonoBehaviour/C#, extract `VehicleKinematicSimulator` into dependency-free `IronFrontier.Runtime.Simulation`, and implement `NetworkVehicleAuthority` + `NetworkSessionController` in `IronFrontier.Runtime.Networking`.
- **Decision:** Option (c). Use modern NGO `3.2.1` `[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone, Delivery = RpcDelivery.Unreliable)]` (because `[ServerRpc(RequireOwnership=...)]` is `[Obsolete(..., error: true)]`) with explicit server-side `rpcParams.Receive.SenderClientId == OwnerClientId` validation so invalid/non-owner calls are rejected and counted; replicate authoritative state via server-write `NetworkVariable<VehicleStateNet>` (no competing `NetworkTransform`); bind `UnityTransport` strictly to `127.0.0.1:7777` (`forceOverrideCommandLineArgs: true`, max `2` players); run a single `60 Hz` tick (`NetworkTickSystem.Tick` online, bounded accumulator offline); keep `EnvironmentTest` as default standalone target with opt-in `-ironfrontier-scene NetworkTest` and `[3] NetworkTest.unity`. At closeout (2026-12-25), spawn safety was tightened via `TrySelectSafeSpawnPosition` so exhausted or missing spawn configurations reject connection approval cleanly instead of spawning at an occupied default position.
- **Consequences:** `packages-lock.json` grows `57 → 64` packages (`0` Relay/Lobby/Matchmaker/Services SDK); NGO generates `DefaultNetworkPrefabs.asset`, `NetcodeConfig.asset`, and `ProjectSettings/{EntitiesClientSettings,NetCodeClientAndServerSettings,NetCodeServerSettings}.asset`; `Game/Library/PackageCache` is `724M`; standalone `.app` grows `180M → 191M` (`+11M`); `EnvironmentTest` allocated memory grows ~`35 MiB` (`129.1 → 164.1 MiB` at `720p`). Zero duplicated movement logic; `PlaceholderTestTarget` and `FoundationTest` untouched; no authored ECS components or systems. Windows build/runtime, complete connected dual-/three-process performance metrics, WAN testing, prediction/reconciliation, and production collision geometry remain deferred to IF-005+.
- **Approving owner:** Product owner (`16/16` manual acceptance) & independent architect (IF-004 approval and closeout, 2026-12-25, macOS loopback scope; Windows deferred/`BLOCKED`)
- **Related milestone:** IF-004

### ADR-011 — IF-005 three-player loopback harness, background startup transition, near-contact escape, and dev-only probes
- **Date:** 2026-12-25 (accepted 2026-12-25 at IF-005 / Phase 1 closeout)
- **Status:** accepted (2026-12-25, macOS ARM64 loopback scope)
- **Context:** IF-005 requires Host + two independent remote clients as separate macOS processes, a coordinated ≥300 s soak with zero premature `Connecting`-state reports, clean disconnect/reconnect, real wire-level negative RPC probing without weakening permissions or polluting release builds, hardened exit-code/completion verification, resolution of near-contact skin-graze/multi-vehicle collision deadlocks discovered in owner playtesting, and reproducible local automation scripts.
- **Decision:** (a) Expand `NetworkTest` to `maxPlayers = 3` with 3rd spawn `(0, 0, -10)` facing `0°` and deterministic remote peer colors (olive local, slate-blue / muted-amber remote; zero simulation changes). (b) Set `Application.runInBackground = true` in `BootstrapSceneTransition.Start()` strictly when launched with `-ironfrontier-scene NetworkTest` or `-ironfrontier-net-{host,client}` so unfocused secondary macOS processes never block in `NSApplicationMain` after unloading `Bootstrap`. (c) Defer `StartClient()` inside `ReconnectAsClient()` until `!networkManager.IsListening && !networkManager.ShutdownInProgress`. (d) Coordinate multi-process soak/scenarios via local barrier files (`ready-<peer>.json` → `go.signal` → warmup → `measure-start.signal` → continuous measurement → flush metrics & `done-<peer>.json`), enforcing `ShouldWaitForAllPeersBeforeShutdown` on **every** peer except Host in `host-shutdown`, strict JSON schema/type/finiteness validation, scenario-specific expected disconnect counts, and explicit exit-code `0` checks on every launched process (including `client3` in `4th-client-rejected` and all three peers in `host-shutdown`). (e) Guard `SubmitRawCommandForTest` and `-ironfrontier-net-probe-{rogue-rpc,invalid-cmd}` with `#if UNITY_EDITOR || DEVELOPMENT_BUILD` + `LoopbackAddress` check, and report unavailable metrics honestly (`rttAvailable=false`/`-1` on Host, `processMemoryAvailable` via `WorkingSet64` + OS `ps` RSS sampling). (f) Fix near-contact false-positive collision deadlocks in `VehicleKinematicSimulator.cs` via per-neighbor `IsDynamicPoseTransitionAllowed` (preserving `1.75 × 2.55 m`, `collisionSkin = 0.08 m`, `SeparationProgressEpsilon = 0.00001f`), `NonWorseningEpsilon = 0.000001f` for parallel skin-graze translation, partial tangent-slide binary search, and finer graze-escape yaw steps while keeping flush face-to-face corner-radius blocking. (g) Ship local automation scripts `scripts/run_if005_build.sh` and `scripts/run_if005_net_smoke.sh`.
- **Consequences:** All **`91/91`** tests (`42/42` EditMode + `49/49` PlayMode), idempotency, macOS ARM64 build (`191M`), all **`6/6` final-binary standalone scenarios** (including final-binary `300.02–300.03 s` 3-process soak with `0.0000 m` overlap and `0` errors), and final offline `EnvironmentTest` benchmarks (`720p`: `959.86 FPS`, `1080p`: `453.30 FPS`) pass. Zero new packages (`46` manifest / `64` locked) or external assets. Windows `x64` build (`windows-mono` uninstalled) and Windows runtime remain deferred/`BLOCKED`. Three-player localhost verification does not establish `5v5`, LAN, WAN, anti-cheat, or final tank physics readiness.
- **Approving owner:** Product owner (original `18/19` playtest + subsequent confirmation of corrected near-contact behavior) & independent architect (IF-005 approval and Phase 1 closeout, 2026-12-25, macOS ARM64 loopback scope; Windows deferred/`BLOCKED`)
- **Related milestone:** IF-005

### ADR-006 — Lean URP package manifest & Git/serialization baseline
- **Date:** 2026-12-21
- **Status:** accepted
- **Context:** Unity's local `com.unity.template.urp-blank-17.3.2.tgz` includes `com.unity.collab-proxy` (Unity Version Control) and `com.unity.ide.rider`, neither used on this Git + VS Code workstation. Early project setup also needs deterministic text serialization and safe ignores on a storage-constrained machine.
- **Options:** (a) Keep full template manifest; (b) Remove unused `collab-proxy` and `ide.rider` packages while preserving URP assets/GUIDs, explicitly pin `com.unity.test-framework`, enable Force Text + Visible Meta Files, and initialize Git on `main`.
- **Decision:** Option (b). Remove `com.unity.collab-proxy` and `com.unity.ide.rider`; keep URP assets and GUIDs untouched; explicitly list `com.unity.test-framework` `1.9.0`; enforce Force Text and Visible Meta Files; configure `.gitignore` and `.gitattributes`.
- **Consequences:** Cleaner 57-package graph (`Game/` = `1.0G` vs `1.2G` with auto-added extras) and no unused analytics/purchasing warnings. Any later package additions require explicit approval.
- **Approving owner:** Project owner (IF-001 implementation authorization, 2026-12-21)
- **Related milestone:** IF-001

### ADR-007 — `XDG_CACHE_HOME` for Unity `6000.7.1f1` CLI batchmode
- **Date:** 2026-12-21 (approved 2026-12-22)
- **Status:** accepted (scoped strictly to the Unity CLI process)
- **Context:** Running Unity `6000.7.1f1` batchmode script compilation from the macOS shell without `XDG_CACHE_HOME` failed in `Bee.Stevedore.Program.StevedoreConfig.GlobalConfig.get_CacheFolder()` with `'cache-folder' could not be inferred from environment`.
- **Options:** (a) Create a global `Stevedore.conf` outside the repo; (b) Pass `XDG_CACHE_HOME="$HOME/Library/Caches"` per Unity CLI invocation and document it in `docs/SETUP.md`.
- **Decision:** Option (b) — scoped strictly to the Unity CLI process invocation; no global shell profile, environment, or `Stevedore.conf` modification.
- **Consequences:** Reproducible CLI commands include `XDG_CACHE_HOME="$HOME/Library/Caches"`. Re-evaluate if a future approved Unity 6.7 patch resolves the issue.
- **Approving owner:** Project owner (IF-001 final acceptance audit instructions, 2026-12-22)
- **Related milestone:** IF-001

### ADR-012 — Approach A custom fixed-step tracked vehicle simulation (`IF-006`)
- **Date:** 2026-12-26 (accepted 2026-12-26 at IF-006 / `v0.10` closeout)
- **Status:** accepted (2026-12-26, macOS ARM64 offline scope)
- **Context:** Phase 2 requires realistic mass-driven tracked vehicle handling, spring-damper suspension, differential steering, terrain-dependent traction, and future turret/multiplayer integration while preserving Phase 1's dependency-free `IronFrontier.Runtime.Simulation`, single `60 Hz` tick authority, exact SAT collision safety, and fast EditMode testability.
- **Options:** (a) **Approach A:** custom fixed-step (`60 Hz`) tracked vehicle simulation with `12` raycast spring-damper suspension wheels, explicit SI forces, symplectic Euler integration, and shared `VehicleCollisionSolver` reuse; (b) **Approach B:** narrowly scoped single-hull `Rigidbody` with custom suspension and track forces.
- **Decision:** Option (a), keeping `VehicleKinematicSimulator` frozen as the `v0.05` regression reference. Approach B remains documented as a fallback only if Approach A fails stability, handling, or performance criteria. Extract shared stateless `VehicleCollisionSolver` from `VehicleKinematicSimulator` (behavior-preserving) so collision logic is never duplicated. Zero new Unity packages. Post-playtest & closeout refinements (2026-12-26): added `PreviousState`/`InterpolationAlpha` tick interpolation in `TrackedLocalVehicleAuthority`/`TrackedVehicleAdapter` with single `0.025 s` camera follow filter in `VehicleDynamicsTest`, exposed configurable SI steering & traction-limited neutral drivetrain drag parameters (`engineBrakingForceN = 32000`, `drivetrainViscousDragNsPerM = 1200`, `movingSteerBrakeFactor = 0.36`, `movingSteerOuterBoostFactor = 0.35`, `highSpeedSteerScale = 0.58`, `movingSteerYawDamping = 1.45`), restored solid non-trigger `BoxCollider`s on layer `9` for upright roadside posts (`LaneMarker*`, `BrakeMarker*`; flat `TurnRing_*m` remains decorative), removed `gravLongN` bypass guards from `opposingThrottle` with gravity-aware `stopForce`, and clamped per-track passive resistance inside the remaining unit friction ellipse (`ClampPassiveToEllipse`).
- **Consequences:** Pure C# EditMode physics tests run deterministically in milliseconds (`55/55` EditMode + `56/56` PlayMode = `111/111 PASS`); integrated `30 s` rendered `10v` benchmark achieves **`453.65 FPS`** (`0.3384 ms`/tick sim, `0 B` sim/pres GC, `0.0000 m` overlap); future prediction/reconciliation (Phase 6) can re-step one vehicle without cloning a PhysX scene; no cross-platform physics determinism is claimed (server remains authoritative). Planar OBB collision limits under pitch/roll/heave and lumped yaw-scrub model approximations are documented in `docs/VEHICLE-DYNAMICS.md`. Real 3-player tracked-vehicle host/client integration is deferred to a mandatory IF-007 gate (separate networking scene preserving frozen `NetworkTest`).
- **Approving owner:** Product owner (`15/15 PASS`, 2026-12-26; initial `21/1/1` preserved) & independent architect (IF-006 review approval & closeout, 2026-12-26, macOS ARM64 offline scope; Windows deferred/`BLOCKED`)
- **Related milestone:** IF-006

### ADR-013 — Shared turret/aim stabilization and separate tracked-vehicle networking scene (`IF-007`)
- **Date:** 2026-12-26 (accepted 2026-12-26 at IF-007 / `v0.12` closeout)
- **Status:** accepted (2026-12-26, macOS ARM64 offline & 3-player localhost scope)
- **Context:** IF-007 introduces independent turret yaw, barrel elevation, world-space stabilization, aiming camera views, dual-reticle HUD, and actual 3-player tracked-vehicle loopback multiplayer while preserving frozen Phase 1 (`NetworkTest`) and IF-006 (`VehicleDynamicsTest`) regression baselines.
- **Options:** (a) Replace `NetworkTest` in place with tracked vehicles; (b) Keep `NetworkTest` (`[3]`) and `VehicleDynamicsTest` (`[4]`) frozen and add separate `[5] TrackedNetworkTest.unity` + offline `[6] TrackedAimTest.unity`, composing `TrackedVehicleSimulator` + `TurretAimSimulator` in pure C# (`references: []`) with quantized DTOs (`21 B` cmd / `61 B` state) and coherent single-timestamp interpolation.
- **Decision:** Option (b). Keep `UI → Networking → Presentation → Simulation → Core` DAG strictly intact (UI binds `TrackedAimHud` via `TrackedNetworkSessionController.LocalVehicleChanged`). Use `[Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone, Delivery = RpcDelivery.Unreliable)]` with application-level `TrackedVehicleCommandValidator`, `30 Hz` unreliable client commands repeating neutral, configurable `30 Hz` default snapshots, `100 ms` remote buffer, and `1`-tick host interpolation. Positive `BarrelPitchLocalDeg` maps to negative Unity local X rotation (`UP`). External barrel remains non-blocking with a read-only obstruction raycast. Reticle HUD (`TrackedAimHud`, `[DefaultExecutionOrder(200)]`) enforces `Amber (OBSTRUCTED / ELEVATION LIMIT / REAR-DECK LIMIT / OFF-SCREEN) > Green (DIRECTION ALIGNED) > White (ALIGNING)`.
- **Consequences:** All `129` prior tests + `3` closeout tests pass (**`132/132`**); closeout binary coordinates rear-deck clearance at finite `12°/s`, rejects reserved command flags (`AllowedFlagsMask = 0x03`, `range=6` verified over real loopback RPC), clarifies telemetry (`perVehicleSnapshotPubRateHz = 30.00`, `aggregateSnapshotPubRateHz = 90.01`, `appTxMessagesPerSec = 180.01`, `actualTransportPacketsAvailable = false`, `transportOverheadBytesAvailable = false`), and passes `6/6` tracked (`300.01 s` soak `59.78–59.79 FPS`, `10,981 B/s` app TX, `simGC=0 B`, `0.0000 m` ov), `60 Hz` cmp (`21,960 B/s`), `6/6` legacy (`300.02 s` soak), `10v` rendered (`448.77 FPS`), and `EnvironmentTest` (`929.86` / `453.48 FPS`). Does not prove WAN, 5v5, prediction/reconciliation, combat, Windows `x64`, or physical barrel collision readiness. Zero new Unity packages.
- **Approving owner:** Product owner (`5/5` initial + **`20/20` final PASS**, 2026-12-26) & independent architect (IF-007 review approval & closeout, 2026-12-26, macOS ARM64 offline & 3-player localhost scope; Windows deferred/`BLOCKED`).
- **Related milestone:** IF-007

### ADR-014 — Swept-segment abstract projectiles & simplified target proxies (`Phase 3`)
- **Date:** 2026-12-28
- **Status:** accepted in principle (Phase 3 Blueprint approval; `IF-010` authorized)
- **Context:** Phase 3 needs fun, responsive tank combat without PhysX rigidbody projectile tunneling or heavy armor/module simulation complexity.
- **Decision:** Use fixed `60 Hz` segment-swept (`prev → next`) abstract projectiles (`ProjectileSimulator`, `ICombatWorldProbe`) with light configurable gravity, testing against terrain, obstacles, training target boxes, and (from `IF-011`) simplified hull/turret proxy boxes. Defer armor zones, ricochet angles, and module damage.
- **Consequences:** Zero tunneling, deterministic EditMode unit testing, zero PhysX projectile instability, and low CPU overhead (`≤ 0.05 ms`/veh/tick target).
- **Approving owner:** Independent architect & product owner (Phase 3 Blueprint approval, 2026-12-28)
- **Related milestone:** IF-010–IF-015

### ADR-015 — Freeze Phase 2 `21 B` / `61 B` DTOs; compose separate combat networking (`Phase 3`)
- **Date:** 2026-12-28
- **Status:** accepted in principle (detailed combat serialization contract requires separate approval before `IF-011`)
- **Context:** `TrackedTurretAndNetworkTests.cs` locks `TrackedVehicleCommandNet.AllowedFlagsMask == 0x03`, and `TrackedVehicleStateNet.PackedMeta` has only `3` free bits (`13..15`).
- **Decision:** Leave existing `21 B` and `61 B` DTOs and `[5] TrackedNetworkTest` / `[6] TrackedAimTest` unchanged. Introduce composed combat RPCs/state DTOs + protocol version check inside a separate combat networking scene once approved for `IF-011`.
- **Consequences:** Zero regression risk to Phase 2 tests and scenes; near-zero idle combat bandwidth.
- **Approving owner:** Independent architect & product owner (Phase 3 Blueprint approval, 2026-12-28)
- **Related milestone:** IF-011–IF-015

### ADR-016 — Explicit combat sub-budgets within `28` voices, `500` particles & `4.0 MiB` audio RAM (`Phase 3`)
- **Date:** 2026-12-28
- **Status:** accepted in principle
- **Context:** `v0.16` uses `22/28` real voices, `44/500` particles, and `1.527 MiB` audio RAM at `10v`. Combat audio/VFX must not starve ambient cues or exceed existing budgets.
- **Decision:** Preserve global `≤ 28` voices (`≥ 6` combat burst reserve via priority stealing of farthest remote loop), `≤ 500` particles (`≤ 220` ambient / `≥ 280` combat reserve), and cumulative vehicle + combat audio clip memory `≤ 4.0 MiB`.
- **Consequences:** Guarantees local gunfire and hit confirms remain audible and visible during `10v` skirmishes.
- **Approving owner:** Independent architect & product owner (Phase 3 Blueprint approval, 2026-12-28)
- **Related milestone:** IF-012–IF-015

### ADR-017 — Auto-reload, `F5` training reset, and matched `64/64` projectile pool policy (`IF-010`)
- **Date:** 2026-12-28
- **Status:** accepted
- **Context:** Resolve input conflict (`R` reset in existing scenes vs reload), reconcile `32`/`64` visual vs sim pool capacity, and define deterministic pool exhaustion behavior.
- **Decision:** Single-shell main gun uses automatic reload (`cooldownSeconds = 2.4 s` default; fresh press & held `LMB` fire when `Ready`); preserve `R` reset in `TrackedAimTest`, use `F5` for training restart in `CombatTest`. Match `ProjectileSimulator` and `ProjectileVisualPool` 1:1 at `64` slots; on exhaustion reject cleanly (`PoolExhausted`) without overwriting active projectiles, consuming cooldown, or incrementing `ShotsFired`.
- **Consequences:** Clean input UX, predictable memory, zero silent dropped projectiles, zero impact on existing test scenes.
- **Approving owner:** Independent architect & product owner (IF-010 authorization, 2026-12-28)
- **Related milestone:** IF-010

New entry format: ID, date, status (proposed/accepted/superseded), context, options, decision, consequences, approving owner, related milestone. Do not silently overwrite prior decisions.

## Stage B Governance Adoption Note (2026-12-30)
- **Master Blueprint v1.0 integrated** as immutable governance snapshot at `docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/` (all prior ADRs `ADR-001`–`ADR-017` preserved unchanged; crosswalk recorded in [REQUIREMENTS_CROSSWALK.csv](REQUIREMENTS_CROSSWALK.csv)).
- **Status note on `ADR-014`–`ADR-016`:** Approved *in principle* (2026-12-28) and exercised through `v0.18.4`–`v0.22` (`IF-011-NETWORK-CONTRACT.md` implemented for `IF-011` DTOs `10/28/32/20 B`). Formal promotion of `ADR-014`–`ADR-016` from *accepted in principle* to *accepted* requires explicit architect sign-off during Phase 3 closeout (do not retroactively rewrite prior entries).
