# IronFrontier — Test Environment Documentation (IF-003 / v0.03)

Scene: `Game/Assets/IronFrontier/Scenes/EnvironmentTest.unity` (Build Settings index `2`).
Generator: `Game/Assets/IronFrontier/Editor/TerrainGenerator.cs` + `EnvironmentTestSetup.cs`.
Menu command: **IronFrontier → Environment → Configure Environment Test (IF-003)** (idempotent, preserves GUIDs).

## Terrain Specification
- **Dimensions:** `256 × 256 m` (`1 Unity unit = 1 metre`), vertical range `40 m`
- **Heightmap resolution:** `257 × 257` (`1 m` per sample)
- **Alphamap resolution:** `256 × 256` (3 `TerrainLayer` channels: Grass, Earth, Gravel Road)
- **Fixed seed:** `20260301` (`TerrainGenerator.DefaultSeed`)
- **Base flat elevation:** `2.0 m` (`y = 0.05` normalized)
- **Saved asset:** `Game/Assets/IronFrontier/Settings/Environment/TestTerrainData.asset`

## Zones & Coordinates (XZ metres)
| Zone | Coordinates | Key properties |
|---|---|---|
| **A. Flat training area** | Center `(128, 128)`, radius `32 m` | Exact `y = 2.0 m` height, spawn at `(128, 2.0, 128)`, 8 `FlatPadMarkers` around perimeter |
| **B. Slope testing ramps** | East side `x ∈ [176, 230]`, climbing `+X` | Nominal `10°` (`z=166`, run `22 m`, halfWidth `5.5 m`), `20°` (`z=128`, run `18 m`, halfWidth `5.5 m`), `30°` (`z=88`, run `12 m`, halfWidth `5.5 m`); `10 m` plateau + symmetric descent; wide eased side embankments (`max(12 m, rise × 3.1)`) combined by max delta so diagonal corners stay `≤ 33.03°` |
| **C. Hills & ridges** | West/northwest `x ∈ [0, 118]`, `z ∈ [54, 256]` | Seeded smooth 2-octave value noise + broad Gaussian ridges (`min=1.29 m`, `max=21.92 m`, zero cells `> 35°`, max slope `33.03°` across the entire map) |
| **D. Uneven ground** | South `x ∈ [100, 146]`, `z ∈ [62, 90]` | Deterministic sinusoidal bumps (`~0.65 m` half-span around `y = 2.0 m`, clear of south road) |
| **E. Road network / benchmark loop** | Closed loop, width `7 m` (`±3.5 m` + `22 m` shoulder) | `458.1 m` graded & painted gravel road (`env_road_loop_v1`), following the natural west hill flanks (`lerp(saddle, natural, 0.72)`) with zero trenching |
| **F. Primitive structures** | North flat apron (`z ≈ 174`, `18 m` feather) + north road (`z = 212`) | `OverheadArch` at `(121, 212)` (`8.2 m` clear gap, `5.5 m` clearance under deck, embedded below min footprint corner), `NarrowPassage` at `(128, 174)` (exact `6.0 m` gap), `CoverBlocks` at `(110, 174)`, `PillarArcade` at `(146, 174)` |
| **G. Boundaries** | Perimeter of `256 × 256 m` | Continuous `BoxCollider` walls (inner faces at `x=2, 254`, `z=2, 254`, height `24 m`) + visible marker posts every `32 m` |

## Procedural Textures & Materials (Zero External Assets)
All `256×256` PNG textures under `Game/Assets/IronFrontier/Settings/EnvironmentTextures/` use mipmaps, repeat wrap, trilinear filtering, `anisoLevel = 4`, and sRGB:
- `ProceduralGrass.png` → `GrassLayer.terrainlayer` (`12×12 m` tile)
- `ProceduralEarth.png` → `EarthLayer.terrainlayer` (`10×10 m` tile)
- `ProceduralGravelRoad.png` → `GravelRoadLayer.terrainlayer` (`6×6 m` tile)
- `ProceduralConcrete.png` → `EnvConcrete.mat`, `EnvBoundary.mat` (URP Lit)
- `ProceduralMetal.png` → `EnvMetal.mat` (URP Lit, metallic `0.7`)
- `ProceduralWood.png` → `EnvWood.mat` (URP Lit)
- `EnvTerrain.mat` (`Universal Render Pipeline/Terrain/Lit`)
- `EnvSkybox.mat` (`Skybox/Procedural`)

*Placeholder note:* Low-resolution procedural textures appear slightly blocky up close; they are intentionally lightweight placeholders for IF-003.

## Collision Layers (`ProjectSettings/TagManager.asset`)
| Index | Layer | Used by |
|---|---|---|
| `8` | `Terrain` | `TestTerrain` (`TerrainCollider`) |
| `9` | `Environment` | `EnvironmentStructures`, `PerimeterBoundaries` |
| `10` | `PlayerPlaceholder` | `PlaceholderTankRoot` and children (self-excluded from raycasts/sweeps) |

## Startup Configuration
- Build Settings order: `[0]` `Bootstrap.unity`, `[1]` `FoundationTest.unity`, `[2]` `EnvironmentTest.unity` (all enabled).
- `Bootstrap.unity` has `BootstrapSceneTransition` configured to `targetSceneName = "EnvironmentTest"`, `loadOnlyOutsideEditor = true`.
- Standalone macOS builds launch `Bootstrap` → `EnvironmentTest` automatically with one active `Camera` and one active `AudioListener`.
- `FoundationTest.unity` remains intact and directly playable in the Unity Editor.

## Temporary Movement & Camera Collision Limitations
- `TerrainPlaceholderTarget.cs` is **temporary IF-003 kinematic heading-relative placeholder movement** (will be replaced in Phase 2): `W`/`Up` forward (`8.0 m/s`), `S`/`Down` reverse (`5.5 m/s`), `A`/`Left` and `D`/`Right` rotate hull left/right (`60°/s`, supports in-place rotation and simultaneous turning + movement, zero sideways strafing). No `Rigidbody`, no suspension, no differential track simulation, no turret controls, no inertia/armor/damage. `PlaceholderTestTarget.cs` (`FoundationTest.unity`) retains its original IF-002 world-XZ behavior.
- Ground sampling uses **rotated 5-point footprint sampling** (center + 4 track corners at `±1.55 m × ±2.25 m` rotated by hull yaw) with short downward cast (`+2.5 m`) first (including inside `SnapToGroundImmediate()`) so driving or snapping under the `5.5 m` overhead arch never places the tank onto the roof, with a fallback cast (`+30 m`) only when the short cast misses. Visual tilt is transformed into hull-local space (`Quaternion.Inverse(yawRot) * clampedWorldTilt * yawRot`) up to `maxVisualTiltDegrees = 34°` (`heightSmoothTime = 0.03 s` + anti-sink floor clamp).
- Collision and bounds use the **rotated hull footprint**: `OverlapBoxNonAlloc` blocks turning into obstacles or arena walls (`ResolveAllowedYaw` with half-step fallback), oriented `BoxCastNonAlloc` sweeps forward/reverse movement against `Environment` obstacles (skipping `TerrainCollider` to avoid PhysX initial-overlap false blocking), `IsLeadingSlopeNonTraversable` probes the rotated leading 3-point hull edge against `maxTraversableSlopeDegrees = 36°` (`walkableNormalMinY ≈ 0.809`), and `ClampToArena` computes exact rotated XZ half-extents (`boundaryMargin = 4 m`).
- `ThirdPersonOrbitCamera` collision avoidance is **enabled only in `EnvironmentTest.unity`** (`radius = 0.35 m`, `padding = 0.25 m`, `preferredMinCollisionDistance = 1.5 m`, `recoverySmoothTime = 0.12 s`, `terrainForClearance = TestTerrain`, `minTerrainClearance = 0.6 m`, `minPivotTerrainClearance = 0.5 m`, `clampToArenaBounds = true`, `arenaBoundaryPadding = 1.0 m`). Pivot and final post-smoothing camera positions are both clamped above `Terrain.SampleHeight` + near-clip clearance and ray-sampled against single-sided terrain backfaces so the camera cannot drop beneath terrain. Physical clearance strictly overrides `preferredMinCollisionDistance`; user requested zoom distance is preserved while obstructed.

## Benchmark Methodology & Controls (`EnvironmentBenchmarkRunner.cs`)
- **Opt-in only** (never runs automatically during normal startup).
- **Controls:** `F9` starts benchmark, `F10` cancels and restores player pose/control.
- **Route:** `env_road_loop_v1` (`458.1 m` closed loop, `seed = 20260301`, target speed `8 m/s`).
- **Timing:** `10.0 s` warmup + `60.0 s` measured interval. Preallocated `131,072`-sample array (`~512 KB`, tracks `totalFrameCount` and `samplesTruncated` separately). Zero encoding, serialization, or file I/O during measurement.
- **1% low FPS definition:** `1000 / mean(slowest ceil(1%) frame times in ms)`.
- **Output location:** `Application.persistentDataPath/Benchmarks/` (on macOS typically `~/Library/Application Support/IronFrontier/IronFrontier/Benchmarks/`), or custom directory passed via `-ironfrontier-benchmark-output <dir>`. Writes `.json`, `.csv`, and a deterministic post-measurement scenic `.png` screenshot. Never writes into the `.app` bundle.
- **Reproducible CLI invocation (standalone macOS `.app`):**
  ```bash
  Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier \
    -ironfrontier-benchmark \
    -ironfrontier-benchmark-width 1920 \
    -ironfrontier-benchmark-height 1080 \
    -ironfrontier-benchmark-output "$(pwd)/Game/Logs/if003-benchmark" \
    -ironfrontier-benchmark-quit \
    -logFile "$(pwd)/Game/Logs/if003-benchmark-1080p.log"
  ```
