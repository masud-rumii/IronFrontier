# Archived Independent Review Record — IF-006 / v0.10

> **Independent architect decision (2026-12-26):** **APPROVED** for closeout (`IronFrontier-v0.10-ArchitectReview.zip`, `460` files, `18,873,798` bytes, SHA-256 `d881a9d71bd60d21be3c6a2ecf3d5e5e0b5246176f93ecdbf3abe52700084b75`; `53/53` EditMode, `56/56` PlayMode, `15/15` owner acceptance). Closeout subsequently addressed slope `opposingThrottle`, per-track combined traction ellipse clamping, and a separate `30 s` integrated rendered `1v/3v/10v` benchmark (`111/111` tests, tag `v0.10`).

# IronFrontier — IF-006 / v0.10 Independent Architect Review Package (Owner-Accepted `15/15`)

Date: 2026-12-26 | Base checkpoint: `main` @ `f9b84c4d5750b67c71706215d0e2b65e67b5ae65` (tag `v0.05`) | Unity: `6000.7.1f1` (`arm64`, Metal, standard Mono) | Host: Apple M4 Mac mini (`Mac16,10`), `16 GiB`, macOS `27.2` (`26B118`) | Status: **product owner acceptance approved (`15/15 PASS`); independent technical review pending (ADR-012 `proposed`; no commit/tag/push created)**

## 1. Owner Acceptance & Refinement Summary
- **Final owner acceptance (2026-12-26):** **`15/15 PASS`** — High-speed presentation `3/3`, Steering `5/5`, Acceleration & braking `3/3`, Collision & suspension `4/4`; additional observations: **None**; brake-before-reverse manually verified; heavy/responsive/believable feel preserved. *(Initial playtest `21 PASS, 1 FAIL, 1 NOT TESTED` preserved in `docs/releases/IF-006.md`.)*
- **Issue A (blur/lag @ `45 km/h`):** MotionBlur & TAA confirmed disabled. Added `PreviousState`/`InterpolationAlpha` tick interpolation (`TrackedLocalVehicleAuthority` + `TrackedVehicleAdapter`, `60 Hz` sim unchanged), pinned `CameraTarget` (`cameraTargetSmoothTime = 0`), and set `orbit.SetFollowSmoothTime(0.025f)` strictly on `VehicleDynamicsTest`. Uncapped zero-move frames **`93.46% → 0.0%`**, mean jump **`0.209 → 0.014 m`**, camera lag **`2.879 → 0.320 m`** (`120 FPS`: `49.86% → 0.0%`, lag `0.365 m`; `60 FPS`: max jump `0.418 → 0.259 m`, lag `0.424 m`).
- **Issue B (steering):** Configurable SI steering params (`movingSteerBrakeFactor=0.36`, `movingSteerOuterBoostFactor=0.35`, `highSpeedSteerScale=0.58`, `movingSteerYawDamping=1.45`, `neutralTurnYawDamping=0.85`, `idleYawDamping=2.8`). Turning radii `10/20/30/45 km/h`: **`17.52→11.21 m`**, **`33.79→18.75 m`**, **`53.29→26.80 m`**, **`79.77→40.84 m`** (`t50 = 0.300–0.400 s`); neutral turn preserved (`46.35 deg/s`).
- **Issue C (coasting):** Validated traction-limited neutral drivetrain drag (`engineBrakingForceN=32000`, `drivetrainViscousDragNsPerM=1200`). `45→0 km/h`: gravel **`242.95→62.41 m`** (`10.32 s`), earth **`169.82→56.59 m`**, grass **`126.75→50.45 m`**. Service brake preserved (`12.80 m`, `2.05 s`); brake-before-reverse **`true`**.
- **Issue D (roadside posts):** Restored non-trigger `BoxCollider`s (layer `9`) on all `34` `LaneMarker*` & `7` `BrakeMarker*` posts (`50` total `BoxCollider`s, `0` triggers); `TurnRing_*m` remains decorative. Thin-post penetration **`19.41 m → 0.0000 m`** (`residual 8.2e-16 m/s`, reverse escape `true`).

## 2. Verification Summary
- **Idempotency (`if006-setup.log`, `if006-idempotency.log`):** **PASS** (`changed=False`).
- **Automated tests:** **`53/53` EditMode (`0.317 s`) + `56/56` PlayMode (`8.791 s`) = `109/109` PASS** (`0` fail/skip/inc; `91` Phase 1 + `13` initial IF-006 + `5` new regression tests).
- **macOS ARM64 `v0.10` build (`if006-build-macos.log`):** **PASS** (`Mach-O arm64`, `CFBundleShortVersionString = 0.10`, `sizeBytes = 201,190,349`, disk `200,662,090 B` / `191.37 MiB` / `du 192M`, `9.99 s`, `0` CS errors/warnings, `3` legacy `UAC0009` `DEVELOPMENT_BUILD` warnings, `errors = 0`).
- **Scaled offline benchmarks (`1920×1080`, untruncated, `0 B` steady GC):** `1v` `0.0283 ms`/tick (`0.0273` avg / `0.0401` P99 per veh, `435.3 FPS`), `3v` `0.0826 ms`/tick (`0.0270` avg / `0.0463` P99, `442.3 FPS`), `10v` `0.3188 ms`/tick (`0.0316` avg / `0.0528` P99, `120` probes, `33` collQ, `441.3 FPS`, alloc `164.3 MiB` / res `561.6 MiB` / GC heap `4.56 MiB`).
- **Legacy `EnvironmentTest` benchmarks:** `720p` rerun **`969.61 FPS`** (`+1.02%` vs `v0.05`; earlier `2,498 ms` stall spike run retained in logs), `1080p` **`451.71 FPS`** (`-0.35%` vs `v0.05`).
- **Legacy `v0.05` `NetworkTest` regressions (`Game/Logs/if006/net/`):** **`6/6` PASS**, all `rc=0`, `0.0000 m` overlap, `0` errors (incl. `3player-soak` `2026-12-26T05:23:19Z` → `05:28:19Z`: `17,942–17,944` frames, `59.80–59.81 FPS`, `60.00 Hz` tick, `50 ms` RTT, RSS `439→447 / 437→438 / 27→436 MiB`; `rogue-and-invalid-rpc`: `449` rejections = `12` unauth + `6` nonFinite + `4` range + `343` stale + `84` rate).
- **Packages/metadata/hygiene/disk:** `manifest=46`, `lock=64`, `0` mismatches, `0` missing `.meta`, `0` tracked builds/caches/archives, `55` changed/untracked paths over `v0.05`, **`46Gi` free**.

## 3. Evidence Layout & Explicit Boundaries
- `Game/Logs/if006/before-refinement/` contains pre-refinement traces (`60`/`120`/uncapped), handling matrix, benchmarks, shots, net logs, and XMLs.
- `Game/Logs/if006/{trace,tracked,shots,env-benchmark,net}/` contains final post-refinement evidence.
- Note: `shots/tracked-{ramp-climb,bumps,thin-post-stop,high-speed}.png` show stale `10 Hz` HUD text from the preceding shot because `CaptureShot` waited 1 frame. Visual hull pose, wheel alignment, and flush post contact at `BrakeMarker_0m` are accurate.
- **Boundary:** Legacy kinematic multiplayer verification (`NetworkTest`, `6/6 PASS`) does **not** prove tracked-vehicle multiplayer — **actual three-player tracked-vehicle host/client integration is a mandatory IF-007 gate**. `10`-vehicle benchmark is offline only. Windows `x64` remains `BLOCKED`. No commit/tag/push created.
