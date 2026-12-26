# Architect Review Packet — IronFrontier `v0.12` (IF-007)

- **Baseline:** `v0.10` (`969c3874f689fa8137ced513cbc4a4bc1be26415`, branch `main`, `0` remotes)
- **Status:** Product owner accepted (**`20/20 PASS`** + initial aiming **`5/5 PASS`**, zero additional observations); full final-binary verification complete in `Game/Logs/if007/final-v012/`. **ADR-013 remains `proposed`. No Git commit, tag, or push created.** Awaiting final independent architect approval.
- **Modified tracked Unity files vs `v0.10`:** `5` (`DefaultNetworkPrefabs.asset`, `DesktopBuildPipeline.cs`, `BootstrapSceneTransition.cs`, `EditorBuildSettings.asset`, `ProjectSettings.asset` — zero legacy scenes, prefabs, simulators, cameras, or HUDs modified; see `Game/Logs/if007/GIT_DIFF_STAT_v0.10.txt`).

## Key Evidence Included (`Game/Logs/if007/final-v012/` + preserved prior runs)
- **Release report & specs:** `docs/releases/IF-007.md`, `docs/TURRET-AND-AIMING.md`, `docs/NETWORKING.md`, `docs/DECISIONS.md` (ADR-013 `proposed`).
- **Automated tests (`final-v012/`):** `if007-editmode.xml` (**`68/68 PASS`**), `if007-playmode.xml` (**`61/61 PASS`**) — **`129/129 PASS`** (all `126` prior + `3` reticle priority/timing tests).
- **Setup idempotency & build:** `final-v012/setup-{net,aim}.log` (`changed=False` × 2), `final-v012/build-macos.log` (`v0.12`, `arm64`, **`201,527,974 B`**, `4.09s`, `0` errors, `0` warnings incremental; `6` `UAC0009` on clean rebuild).
- **IF-007 `TrackedNetworkTest` (`final-v012/net-tracked/`):** **ALL `6/6` PASS** on final binary incl. **`300.01 s` `3player-soak`** (`59.79–59.80 FPS`, `60.00 Hz`, `10,981 B/s` Host app payload TX / `5,490 B/s` Client app RX / `630 B/s` Client app TX, `simGC=0 B`, `0.0000 m` ov, `8,416–8,541°` remote turret sweep, `[-8.0, +15.4]` elev, `0` disconnects, `0` errors) + `rss-samples.csv` + `final-v012/net-tracked-60hz/` (`21,951 B/s` Host app TX). *Bandwidth audit:* NGO `3.2.1` / UTP `6.7.0` expose **app DTO payload only**; NGO/UTP/UDP wire bytes explicitly unavailable (`transportOverheadBytesAvailable = false`).
- **Legacy `NetworkTest` regressions (`final-v012/net-legacy/`):** **ALL `6/6` PASS** on final binary incl. `300.02–300.03 s` soak (`59.80–59.81 FPS`, `60.00 Hz`, `0.0000 m` ov, `0` errs) — strictly separated from tracked evidence.
- **Controlled `EnvironmentTest` comparison:** `final-v012/env-benchmark/` **`720p`: `965.19 FPS` (`p99=1.828 ms`, `-0.04%` vs `v0.10`), `1080p`: `449.99 FPS` (`p99=2.670 ms`, `-0.77%` vs `v0.10`)** (zero diff vs `v0.10`; earlier noisy `601.61`/`834.16`/`384.02` runs preserved in `env-benchmark/`).
- **Handling & integrated `30 s` rendered benchmarks (`final-v012/integrated/`):** Handling identical to `v0.10` (`9.48 s`, `45.16`/`18.36 km/h`, `12.80 m` brake, `62.41 m` coast, `46.35°/s`, `7.53 km/h` `30°`, `0.0000 m` post pen); `1v` `480.38 FPS`, `3v` `469.79 FPS`, **`10v` `458.42 FPS`** (`0.3274 ms`/tick sim, `0 B` sim/pres GC, `0.0000 m` ov).
- **Screenshots:** `final-v012/shots/tracked-aim-offline.png`, `final-v012/net-tracked/3player-soak/{host,client1,client2}-soak.png`, `reticle-refine/net-tracked/collision-3way/{host,client1,client2}-collision.png`, `final-v012/integrated/tracked-integrated-10v.png`.

## Review Focus Requested
1. Confirm `IronFrontier.Runtime.Simulation` (`references: []`) and `UI → Networking → Presentation → Simulation → Core` DAG purity.
2. Review `TurretAimSimulator` conventions (`positive elev = -X`, shortest-arc + deterministic `+180°`, hull-local intermediate frame, rear-deck `-2°` clamp).
3. Review `TrackedNetworkDtos` (`21 B` cmd / `61 B` state verified via `FastBufferWriter`) and `TrackedSnapshotInterpolator` coherent single-timestamp lerp.
4. Review `TrackedAimCameraController` free-look preservation + `TrackedAimHud` (`[DefaultExecutionOrder(200)]`, `Amber > Green > White` precedence, procedural hollow ring, parallax retained).
5. Note deferred Windows `x64` (`BLOCKED`), non-blocking behind-camera ring inversion UX note, `transportOverheadBytesAvailable = false` NGO/UTP API limitation, and `UAC0009` `DEVELOPMENT_BUILD` diagnostic probe warnings.
