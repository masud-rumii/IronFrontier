# IronFrontier — IF-006 / v0.10 Final Closeout Review Package (`v0.10`)

Date: 2026-12-26 | Branch: `main` | Tag: **`v0.10`** (base `v0.05` / `f9b84c4d5750b67c71706215d0e2b65e67b5ae65`) | Unity: `6000.7.1f1` (`arm64`, Metal, standard Mono) | Host: Apple M4 Mac mini (`Mac16,10`), `16 GiB`, macOS `27.2` (`26B118`) | Status: **accepted & closed for macOS ARM64 offline scope (ADR-012 `accepted`)**

## 1. Approvals & Closeout Summary
- Initial owner playtest: **`21 PASS, 1 FAIL, 1 NOT TESTED`** | Final correction owner acceptance: **`15/15 PASS`** (`2026-12-26`).
- Independent architect review of `IronFrontier-v0.10-ArchitectReview.zip` (`460` files, `18,873,798` B, SHA-256 `d881a9d71bd60d21be3c6a2ecf3d5e5e0b5246176f93ecdbf3abe52700084b75`) approved and archived at `docs/reviews/IF-006-ARCHITECT_REVIEW.md`.
- Closeout fixes preserved normal accepted driving identically: slope-independent `opposingThrottle` + gravity-aware `stopForce`, per-track `ClampPassiveToEllipse` (`<= 1.0000` verified on all 6 traction cases), and separate `30 s` integrated rendered-vehicle benchmark (`1v/3v/10v`).

## 2. Final Verification Summary (`Game/Logs/if006/closeout/`)
- **Idempotency:** **PASS** (`changed=False` × 2).
- **Automated tests:** **`55/55` EditMode (`0.381 s`) + `56/56` PlayMode (`8.794 s`) = `111/111` PASS**.
- **macOS ARM64 build:** **PASS** (`CFBundleShortVersionString = 0.10`, `sizeBytes = 201,205,989`, disk `191.38 MiB`, `8.28 s`, `0` CS errors/warnings, `errors = 0`, `3` non-blocking legacy `UAC0009` warnings).
- **Simulation-only `1v/3v/10v` (`6 s`, `1080p`):** `10v` `0.3079 ms`/tick (`537.14 FPS`, `0 B` GC).
- **Integrated rendered `1v/3v/10v` (`30 s` steady, `1080p`, all visible):** `1v` `480.80 FPS` (`184` draws, `0.0353 ms`/tick, `0/0 B` GC), `3v` `464.57 FPS` (`331` draws, `0.0924 ms`/tick, `0/0 B` GC), **`10v` `453.65 FPS`** (`779` draws, `77,351` tris, `0.3384 ms`/tick sim, `0.0046 ms`/veh/frame pres, `0/0 B` GC, `0.0000 m` overlap, screenshot `tracked-integrated-10v.png`).
- **Legacy `EnvironmentTest`:** `720p` rerun **`965.61 FPS`** (`+0.60%` vs `v0.05`; earlier `6,515.7 ms` OS stall retained), `1080p` **`453.47 FPS`** (`+0.04%`).
- **Legacy kinematic `NetworkTest` (`6/6 PASS`, `0.0000 m` ov, `0` errors):** incl. `300.02 s` soak (`2026-12-26T06:49:39Z` → `06:54:39Z`, `17,939–17,941` frames, `59.79–59.80 FPS`, `60.00 Hz` tick, `50 ms` RTT, RSS `439→404 / 439→421 / 28→435 MiB`), `rogue-and-invalid-rpc` (`501` rej).
- **Packages/metadata/disk:** `manifest=46`, `lock=64`, `0` mismatches, `0` missing `.meta`, **`46Gi` free**.

## 3. Explicit Non-Claims
- Legacy kinematic `NetworkTest` does **not** prove tracked-vehicle multiplayer (**IF-007 gate**, separate networking scene).
- `10v` benchmarks are offline only. Windows `x64` build & runtime remain `BLOCKED`.
