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
The repository root is initialized on `main` (no commits yet). `.gitignore` excludes `Game/Library/`, `Game/Temp/`, `Game/Obj/`, `Game/Build/`, `Game/Builds/`, `Game/Logs/`, `Game/UserSettings/`, `Game/MemoryCaptures/`, `Game/Recordings/`, IDE files, OS files, and secret/credential extensions. `.gitattributes` enforces LF endings for C# and Unity YAML assets.
