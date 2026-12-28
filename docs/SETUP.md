# IronFrontier — Local Development Setup (`Game/`)

This guide documents the exact IF-001 / v0.01 environment, pinned versions, and reproducible commands for opening, configuring, and testing the Unity project under `Game/`.

## Environment Baseline
- **Machine:** Apple M4 Mac mini, 16 GiB unified memory (`arm64`)
- **OS:** macOS `27.2` (`BuildVersion: 26B118`)
- **Unity Editor:** `6000.7.1f1` (`d6f3d73be958`, Unity 6.7 LTS, Apple Silicon `arm64`)
- **Unity Hub:** `/Applications/Unity Hub.app`
- **Scripting Backend:** Standard Mono (desktop default; only template's Android entry overrides to IL2CPP)
- **Render Pipeline:** Universal Render Pipeline (`com.unity.render-pipelines.universal` `17.7.0`, active `PC_RPAsset` / `Mobile_RPAsset` in `QualitySettings.asset`)
- **Input Handling:** Input System core package (`activeInputHandler: 1`)
- **Serialization / VCS:** `Force Text` (`m_SerializationMode: 2`), `Visible Meta Files`
- **Source Template:** Built-in `com.unity.template.urp-blank-17.3.2.tgz`

## Installed vs Missing Unity Modules (`6000.7.1f1`)
- **Installed:** `MacStandaloneSupport` (Mono dev/non-dev for `arm64`, `x64`, `x64arm64`), `WebGLSupport` (unused by IronFrontier).
- **Not installed (deferred to IF-002):** `windows-mono` (`Windows Build Support (Mono)`, ~421 MB download / ~1,059 MB installed). Install later via **Unity Hub -> Installs -> `6000.7.1f1` -> gear icon -> Add modules**.
- **Other tools:** `git 2.50.1`, `python3`, Visual Studio Code (`/Applications/Visual Studio Code.app`). Full Xcode is not installed (CommandLineTools only; sufficient for Mono standalone builds).

## Direct Manifest Dependencies (`Game/Packages/manifest.json`)
All resolved versions are locked in `Game/Packages/packages-lock.json`.

| Package | Version | Source | Notes |
|---|---|---|---|
| `com.unity.ide.visualstudio` | `2.0.29` | registry | IDE support |
| `com.unity.inputsystem` | `6.7.0` | builtin | Core package in Unity 6.7 |
| `com.unity.render-pipelines.universal` | `17.7.0` | builtin | Active render pipeline |
| `com.unity.test-framework` | `1.9.0` | builtin | Explicit EditMode/PlayMode test runner |
| `com.unity.ugui` | `2.7.0` | builtin | Template default UI |
| `com.unity.modules.*` (39 entries) | `1.0.0` | builtin | Standard Unity engine modules |

Unused template defaults (`com.unity.collab-proxy`, `com.unity.ide.rider`) were removed. No networking, monetization, analytics, DOTS/ECS, or external assets are installed in IF-001.

## Resolved Transitive Non-Module Packages (`packages-lock.json`)
| Package | Version | Depth | Source |
|---|---|---|---|
| `com.unity.burst` | `2.0.0` | 2 | builtin |
| `com.unity.collections` | `6.7.0` | 2 | builtin |
| `com.unity.ext.nunit` | `2.1.1` | 1 | builtin |
| `com.unity.graph-authoring` | `1.0.0` | 2 | builtin |
| `com.unity.nuget.mono-cecil` | `1.11.6` | 3 | registry |
| `com.unity.profiling.core` | `1.0.3` | 2 | builtin |
| `com.unity.render-pipelines.core` | `17.7.0` | 1 | builtin |
| `com.unity.render-pipelines.universal-config` | `17.7.0` | 1 | builtin |
| `com.unity.searcher` | `4.9.5` | 2 | registry |
| `com.unity.shadergraph` | `17.7.0` | 1 | builtin |
| `com.unity.test-framework.performance` | `6.7.0` | 3 | builtin |

## Opening the Project in Unity Hub
1. Confirm Unity Hub is signed in with an active license (free Unity Personal is sufficient) and disk space is healthy (at least 15 GiB free recommended; 25 GiB+ preferred).
2. In **Unity Hub -> Projects -> Add -> Add project from disk**, select the repository's `Game/` directory.
3. Open with Unity `6000.7.1f1`.
4. Open `Assets/IronFrontier/Scenes/Bootstrap.unity` and verify the scene contains `Main Camera`, `Directional Light`, and `IronFrontierBootstrap`.
5. Run menu item **IronFrontier -> Foundation -> Configure and Verify** at any time to non-destructively verify serialization, active URP pipeline, `Bootstrap.unity`, and Build Settings.

## Command-Line Setup and EditMode Tests (macOS)
Ensure `Game/Logs/` exists first, and set `XDG_CACHE_HOME` to avoid the `Bee.Stevedore` `'cache-folder'` crash observed in headless `6000.7.1f1` runs:

```bash
mkdir -p Game/Logs

# Idempotent setup + compile check
XDG_CACHE_HOME="$HOME/Library/Caches" \
  "/Applications/Unity/Hub/Editor/6000.7.1f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -nographics -quit \
  -projectPath "$(pwd)/Game" \
  -executeMethod IronFrontier.Editor.FoundationSetup.ConfigureAndVerify \
  -logFile "$(pwd)/Game/Logs/if001-setup.log"

# EditMode smoke tests
XDG_CACHE_HOME="$HOME/Library/Caches" \
  "/Applications/Unity/Hub/Editor/6000.7.1f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -nographics \
  -projectPath "$(pwd)/Game" \
  -runTests -testPlatform EditMode \
  -testResults "$(pwd)/Game/Logs/if001-editmode.xml" \
  -logFile "$(pwd)/Game/Logs/if001-editmode.log"
```

## Known Unity `6000.7.1f1` Issues & Local Observations
- **Observed locally — `Bee.Stevedore` cache-folder error in CLI batchmode:** Without `XDG_CACHE_HOME` set, `ScriptCompilationBuildProgram.exe` failed with `Bee.Stevedore.Program.HumaneException: 'cache-folder' could not be inferred from environment, nor was it configured in Stevedore.conf`. Passing `XDG_CACHE_HOME="$HOME/Library/Caches"` resolved it cleanly.
- **Observed locally — `updateDependencies` without `ProjectVersion.txt`:** If an initial project creation aborts before writing `ProjectSettings/ProjectVersion.txt`, a subsequent launch runs `Update Mode: updateDependencies` and injects extra packages (`com.unity.purchasing`, `com.unity.analytics`, `com.unity.collab-proxy`, `com.unity.ide.rider`, `com.unity.2d.*`, `com.unity.ai.navigation`, `com.unity.timeline`, `com.unity.xr.legacyinputhelpers`, `com.unity.multiplayer.center`). Once `ProjectVersion.txt` is present, cleaning `manifest.json` and regenerating `packages-lock.json` yields a clean 57-package graph.
- **Observed locally — headless licensing log line:** `[Licensing::Module] Error: Access token is unavailable; failed to update` appears in batchmode logs while local `UnityEntitlementLicense.xml` resolves entitlements cleanly (`Successfully resolved entitlement details`).
- **Unity `6000.7.1f1` official known issues (relevant to IronFrontier):**
  - `UUM-163863` (Burst): Burst compilation force-disabled in MPPM Virtual Players when entering Play Mode (relevant when evaluating IF-004/IF-005).
  - `UUM-165903` (Cache Server): Accelerator V2 restricted to Hub-launched Editors (excludes `-batchmode`).
  - `UUM-166252` (Content Directory): Editor exits without crash report if Play Mode loads a content directory whose root asset references URP Global Settings.
  - `UUM-164727` (Metal): macOS Editor window maximize/restore memory leak.
  - `UUM-167274` (Mono): `CS0433` error when Api Compatibility Level is `.NET Framework`.
  - `UUM-168088` (uGUI): Custom `ILayoutElement`/`LayoutGroup` scripts from `6000.3` fail to compile on `6000.6+`.
  - `UUM-167223` (Content Build): Mesh vertex data stripped in Addressables builds with Optimize Mesh Data enabled.
  - `UUM-164737` (CoreCLR): Custom animation clip curves lost with `ModelImporter.clipAnimations` (CoreCLR not used in IronFrontier; sticking to standard Mono).

## Git Hygiene
The repository root is initialized on `main` (baseline tag `v0.01`). `.gitignore` excludes root `/[Ll]ibrary/`, `/[Tt]emp/`, `/IronFrontier-*-ArchitectReview.zip`, `Game/Library/`, `Game/Temp/`, `Game/Obj/`, `Game/Build/`, `Game/Builds/`, `Game/Logs/`, `Game/UserSettings/`, `Game/MemoryCaptures/`, `Game/Recordings/`, IDE files, OS files, and secret/credential extensions. `.gitattributes` enforces LF endings for C# and Unity YAML assets.

## IF-002 Controls, Scenes, and Desktop Builds
- **Controls reference:** See [CONTROLS.md](CONTROLS.md).
- **Scenes (Build Settings order):**
  - `[0]` `Assets/IronFrontier/Scenes/Bootstrap.unity` — minimal IF-001 bootstrap; contains `BootstrapSceneTransition` (`loadOnlyOutsideEditor = true`) so standalone builds automatically transition to `FoundationTest` with one active camera and audio listener while Editor Play Mode on `Bootstrap.unity` stays minimal.
  - `[1]` `Assets/IronFrontier/Scenes/FoundationTest.unity` — ground plane, labeled primitive `PlaceholderTankRoot`, `CameraTarget`, `Main Camera` (`ThirdPersonOrbitCamera`), `Directional Light`, `InputController` (`PlayerInputReader`), and `MinimalStatusHud` (uGUI).
- **Editor menu commands:**
  - `IronFrontier -> Foundation -> Configure Foundation Test (IF-002)` (idempotent, preserves existing Inspector tuning)
  - `IronFrontier -> Build -> Build macOS (ARM64 Dev)` (outputs `Game/Builds/macOS/IronFrontier.app`, `1280x720` windowed, Mono, Metal)
  - `IronFrontier -> Build -> Build Windows (x64 Dev)` (configured for `Game/Builds/Windows64/IronFrontier.exe`; requires installing `windows-mono` first)

```bash
# IF-002 idempotent setup + compile check
XDG_CACHE_HOME="$HOME/Library/Caches" \
  "/Applications/Unity/Hub/Editor/6000.7.1f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -nographics -quit \
  -projectPath "$(pwd)/Game" \
  -executeMethod IronFrontier.Editor.FoundationTestSetup.ConfigureAndVerify \
  -logFile "$(pwd)/Game/Logs/if002-idempotency.log"

# PlayMode tests
XDG_CACHE_HOME="$HOME/Library/Caches" \
  "/Applications/Unity/Hub/Editor/6000.7.1f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -nographics \
  -projectPath "$(pwd)/Game" \
  -runTests -testPlatform PlayMode \
  -testResults "$(pwd)/Game/Logs/if002-playmode-final.xml" \
  -logFile "$(pwd)/Game/Logs/if002-playmode-final.log"

# macOS ARM64 Mono Metal Development smoke build
XDG_CACHE_HOME="$HOME/Library/Caches" \
  "/Applications/Unity/Hub/Editor/6000.7.1f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -nographics -quit \
  -projectPath "$(pwd)/Game" \
  -executeMethod IronFrontier.Editor.DesktopBuildPipeline.BuildMacOS \
  -logFile "$(pwd)/Game/Logs/if002-build-macos.log"
```

| Target | Architecture / Backend / Graphics | Build Status (v0.05 / Phase 1) | Runtime Status (v0.05 / Phase 1) |
|---|---|---|---|
| macOS | `ARM64` / Mono / Metal (`Development`, `1280x720` windowed) | **PASS** (`Game/Builds/macOS/IronFrontier.app`, `191M`, `0` warn/err) | **PASS** (`91/91` automated tests, `6/6` final-binary 3-/4-process scenarios incl. `300 s` soak, final `720p`/`1080p` Metal benchmarks) |
| Windows | `x64` / Mono (`Development`) | **BLOCKED** (`windows-mono` module not installed) | **BLOCKED** (no Windows x64 host/VM available) |

## IF-003 Environment Test & Benchmark Commands
See [ENVIRONMENT.md](ENVIRONMENT.md) for full terrain zones, layers, materials, and benchmark specs.

- **Build Settings order:** `[0] Bootstrap.unity` → `[1] FoundationTest.unity` → `[2] EnvironmentTest.unity`
- **Editor menu:** `IronFrontier -> Environment -> Configure Environment Test (IF-003)` (idempotent)
- **Standalone benchmark output:** `Application.persistentDataPath/Benchmarks/` (macOS: `~/Library/Application Support/IronFrontier/IronFrontier/Benchmarks/`), or override with `-ironfrontier-benchmark-output <dir>`.

```bash
# IF-003 idempotent setup + compile check
XDG_CACHE_HOME="$HOME/Library/Caches" \
  "/Applications/Unity/Hub/Editor/6000.7.1f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -nographics -quit \
  -projectPath "$(pwd)/Game" \
  -executeMethod IronFrontier.Editor.EnvironmentTestSetup.ConfigureAndVerify \
  -logFile "$(pwd)/Game/Logs/if003-idempotency.log"

# Run standalone macOS Metal benchmark at 1920x1080
"$(pwd)/Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier" \
  -ironfrontier-benchmark \
  -ironfrontier-benchmark-width 1920 \
  -ironfrontier-benchmark-height 1080 \
  -ironfrontier-benchmark-output "$(pwd)/Game/Logs/if003-benchmark" \
  -ironfrontier-benchmark-quit \
  -logFile "$(pwd)/Game/Logs/if003-benchmark-1080p-final.log"
```

## IF-004 Networking Packages, Scene, and Dual-Process Commands
See [NETWORKING.md](NETWORKING.md) for the full architecture, wire DTOs, tick rates, and loopback security configuration.

- **Added manifest dependencies (total locked packages: `57 → 64`):**
  - `com.unity.netcode.gameobjects`: `3.2.1` (registry, bundled with Unity `6000.7.1f1`)
  - `com.unity.transport`: `6.7.0` (builtin)
  - Transitive vendor prerequisites: `com.unity.netcode 7.2.0`, `com.unity.entities 6.7.0` (no project ECS authored), `com.unity.mathematics 1.4.0`, `com.unity.modules.hierarchy 1.0.0`, `com.unity.scriptablebuildpipeline 4.0.3`.
- **Build Settings order:** `[0] Bootstrap.unity` → `[1] FoundationTest.unity` → `[2] EnvironmentTest.unity` (default standalone target) → `[3] NetworkTest.unity`.
- **Editor menu:** `IronFrontier -> Networking -> Configure Network Test (IF-004)` (idempotent).
- **Bundle version:** `0.04` (`ProjectSettings.asset`).
- **Standalone scene override:** pass `-ironfrontier-scene NetworkTest` alongside `-ironfrontier-net-host` or `-ironfrontier-net-client` (loopback `127.0.0.1:7777` only; see [NETWORKING.md](NETWORKING.md#8-running-two-standalone-macos-instances-host--client)).

```bash
# IF-004 idempotent setup + compile check
XDG_CACHE_HOME="$HOME/Library/Caches" \
  "/Applications/Unity/Hub/Editor/6000.7.1f1/Unity.app/Contents/MacOS/Unity" \
  -batchmode -nographics -quit \
  -projectPath "$(pwd)/Game" \
  -executeMethod IronFrontier.Editor.NetworkTestSetup.ConfigureAndVerify \
  -logFile "$(pwd)/Game/Logs/if004-idempotency.log"
```

## IF-005 / v0.05 Automation Scripts & Platform Gate
- **Bundle version:** `0.05` (`ProjectSettings.asset`, `EnvironmentTest`, `NetworkTest`).
- **Build & test pipeline:** `./scripts/run_if005_build.sh` (runs setup, idempotency pass verifying `no changes` / `changed=False`, EditMode, PlayMode, native ARM64 macOS build; pass `--with-windows` only after owner-approved installation of `windows-mono` — returns exit code `3` and `BLOCKED:` when absent; supports `--skip-setup`, `--skip-tests`, `--skip-mac-build`, `--out-dir`).
- **Three-process network smoke harness:** `./scripts/run_if005_net_smoke.sh <3player-soak|collision-3way|rogue-and-invalid-rpc|disconnect-reconnect|host-shutdown|4th-client-rejected>` (supports `--port`, `--out-dir`, `--duration`). Uses coordinated `ready-*` / `go.signal` / `measure-start.signal` / `done-*` barriers (all peers except Host in `host-shutdown` wait for all `done-*.json` signals before tearing down), verifies exit code `0` on every launched process (including `host-shutdown` and `client3` in `4th-client-rejected`), validates strict JSON schema/types/finiteness, enforces scenario-specific expected disconnect counts, and passes `-ironfrontier-net-quit-on-disconnect` to `client3`.
- **Windows Build Support (`6000.7.1f1` `modules.json`):** Requires `windows-mono` (`Windows Build Support (Mono)`, `421 MB` download / `1,059 MB` installed; not `windows-coreclr` or `windows-server`). Currently **not installed**; installing it on macOS requires separate owner authorization and enables cross-compilation only (Windows runtime verification requires a compatible Windows x64 host/VM). Note: unused `WebGLSupport` occupies `6.5G` in `PlaybackEngines` (do not delete without owner approval).
- **Standalone benchmark path note:** Unity macOS standalone apps run with `cwd = Game/Builds/macOS/`, so pass an **absolute** path to `-ironfrontier-benchmark-output` and `-logFile` when running offline benchmarks directly.

## IF-006 / v0.10 Tracked Vehicle Scene & Launch Commands
- **Build Settings order:** `[0] Bootstrap.unity` → `[1] FoundationTest.unity` → `[2] EnvironmentTest.unity` *(default standalone startup preserved)* → `[3] NetworkTest.unity` *(legacy kinematic multiplayer preserved)* → `[4] VehicleDynamicsTest.unity` *(opt-in via `-ironfrontier-scene VehicleDynamicsTest`)*.
- **Editor menu:** `IronFrontier -> Vehicles -> Configure Vehicle Dynamics Test (IF-006)` (idempotent).
- **Bundle version:** `0.10` (`DesktopBuildPipeline.cs` / `CFBundleShortVersionString`); legacy HUD labels on `EnvironmentTest` / `NetworkTest` remain `v0.05` intentionally so all `91` Phase 1 tests pass unchanged.

```bash
# Launch standalone VehicleDynamicsTest (1920x1080 windowed)
Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier \
  -screen-width 1920 -screen-height 1080 -screen-fullscreen 0 \
  -ironfrontier-scene VehicleDynamicsTest \
  -logFile "$(pwd)/Game/Logs/if006/manual-vehicle.log"

# Run opt-in handling metrics + 1/3/10-vehicle offline benchmark
Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier \
  -ironfrontier-scene VehicleDynamicsTest \
  -ironfrontier-tracked-bench \
  -ironfrontier-tracked-width 1920 -ironfrontier-tracked-height 1080 \
  -ironfrontier-tracked-output "$(pwd)/Game/Logs/if006/tracked" \
  -ironfrontier-tracked-quit \
  -logFile "$(pwd)/Game/Logs/if006/tracked/tracked-bench.log"
```

- **Unity `6000.7.1f1` `SerializationBackendV2` note:** Every `MonoBehaviour` class must live in its own `.cs` file matching its class name (`TrackedSurfaceTag.cs`); co-locating a `MonoBehaviour` inside another script caused a standalone Player `level4` out-of-bounds read crash (Editor PlayMode passed).


## IF-007 / `v0.12` Scenes & Verification Commands
- **Build Settings order:** `[0] Bootstrap`, `[1] FoundationTest`, `[2] EnvironmentTest` *(legacy fixture pin)*, `[3] NetworkTest`, `[4] VehicleDynamicsTest`, `[5] TrackedNetworkTest`, `[6] TrackedAimTest`, `[7] CombatTest` *(IF-010 / `v0.18` default double-click startup)*.
- **Idempotent setups:** `IronFrontier.Editor.TrackedNetworkTestSetup.ConfigureAndVerify`, `IronFrontier.Editor.TrackedAimTestSetup.ConfigureAndVerify`, and `IronFrontier.Editor.CombatTestSetup.BuildAndVerify`.
- **Smoke automation:** `./scripts/run_if007_net_smoke.sh <3player-soak|collision-3way|rogue-and-invalid-rpc|disconnect-reconnect|host-shutdown|4th-client-rejected> [--snapshot-hz 30|60]`.
- **Legacy regression:** `./scripts/run_if005_net_smoke.sh <scenario> --out-dir Game/Logs/if007/net-legacy`.

## Release-Default Standalone Startup Policy (`IF-010 / v0.18+`)
Double-clicking a built `IronFrontier.app` (no custom arguments or `.command` launcher) MUST open that release's primary gameplay scene directly without breaking Phase 1 `Bootstrap.unity → EnvironmentTest` regression fixtures:
- **Authoritative constants:** `DesktopBuildPipeline.cs` (`AppVersion`, `MacBuildNumber`, `DefaultGameplayScene`, `DefaultWindowWidth`, `DefaultWindowHeight`).
- **Runtime asset:** `Game/Assets/IronFrontier/Resources/ReleaseStartupConfig.asset` (generated and validated by `DesktopBuildPipeline.EnsureAndValidateReleaseStartupConfig()`, throwing if `DefaultGameplayScene` is missing or disabled in `EditorBuildSettings`).
- **Scene resolution priority (`BootstrapSceneTransition.ResolveStartupScene`):** CLI `-ironfrontier-scene <name>` > `ReleaseStartupConfig.defaultGameplayScene` > legacy `Bootstrap.unity` `targetSceneName` (`EnvironmentTest`).
- **Window clamping (`ClampWindowResolution`):** Applies `1920×1080` windowed where supported, clamped to display bounds.
- **Requirement for every future milestone:** Update the `DesktopBuildPipeline` release constants, rebuild `ReleaseStartupConfig.asset`, and verify one clean **no-argument** launch of the versioned `.app` bundle before handoff.
