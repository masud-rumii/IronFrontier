# Architecture decision log
Baseline decisions:
- ADR-001 (accepted, 2026-12-21, owner authorization for IF-001): Unity 6 LTS `6000.7.1f1` (`d6f3d73be958`, Apple Silicon `arm64`) + URP `17.7.0`, standard Mono backend, Input System `6.7.0` (core package), Test Framework `1.9.0`, uGUI `2.7.0`, Visual Studio Editor `2.0.29`. Exact versions locked in `Game/Packages/packages-lock.json` and documented in `docs/SETUP.md`.
- ADR-002 (proposed): GameObject-based implementation; no DOTS/ECS in Phase 1.
- ADR-003 (proposed): Shared local/server simulation; Netcode for GameObjects + Unity Transport candidate for IF-004, local transport only.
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

New entry format: ID, date, status (proposed/accepted/superseded), context, options, decision, consequences, approving owner, related milestone. Do not silently overwrite prior decisions.
