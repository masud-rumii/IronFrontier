# IronFrontier Unified Autonomous QA Runner (`Tools/QA/`)

Portable, stdlib-only QA orchestrator wrapping existing Unity Test Framework, standalone macOS app CLI routes, `scripts/run_if011_net_smoke.sh`, and benchmark tooling. Zero hardcoded workstation paths; zero modifications to existing builds or production authority.

## Usage
```sh
# Smoke (Unity EditMode/PlayMode XML + ordinary no-argument native launch)
./Tools/QA/run.sh --suite smoke --app-bin Game/Builds/macOS/v0.24/IronFrontier.app

# Gameplay deterministic offline route + rendered capture
./Tools/QA/run.sh --suite gameplay --app-bin Game/Builds/macOS/v0.24/IronFrontier.app

# Presentation media integrity (PNG + WAV PCM clipping; live AV capture marked BLOCKED)
./Tools/QA/run.sh --suite presentation --app-bin Game/Builds/macOS/v0.24/IronFrontier.app

# Multiplayer (6 actual 3-process localhost scenarios via scripts/run_if011_net_smoke.sh)
./Tools/QA/run.sh --suite multiplayer --app-bin Game/Builds/macOS/v0.24/IronFrontier.app

# Performance (>= 3 comparable 1080p runs)
./Tools/QA/run.sh --suite performance --app-bin Game/Builds/macOS/v0.24/IronFrontier.app --perf-runs 3

# Full release orchestration
./Tools/QA/run.sh --suite release --app-bin Game/Builds/macOS/v0.24/IronFrontier.app

# Strict JSON validation check (QA-008 #7)
./Tools/QA/run.sh --validate-json path/to/report.json
```

## Outputs (`Tools/QA/Reports/<run-id>/`, gitignored)
- `QA_REPORT.json` — Master Blueprint v1.0 schema (`template: false`), full provenance & G01–G10 gate states.
- `REQUIREMENTS_TRACEABILITY.csv` — Generated from `docs/REQUIREMENTS_CROSSWALK.csv`.
- `SUMMARY.md` — Human-readable verdict and blocker summary.
- `bundle_manifest.sha256` — Sorted SHA-256 hash of every regular file in the `.app` bundle.
- `media_index.json` — PNG dimension/hash verification, WAV PCM peak/clipping analysis, and honest capability blockers.
- Raw logs, test XMLs, scenario JSONs, screenshots, and benchmark JSONs.

## Known Limitations
- **Video/audio capture:** `ffmpeg`, `ffprobe`, and `sox` are not installed; automated native video/loopback audio capture is honestly marked `BLOCKED`.
- **Subjective audio listening:** Always `PENDING` human owner / fluent reviewer.
- **Windows / LAN / WAN:** Unavailable on this Mac; never inferred from macOS localhost runs.
