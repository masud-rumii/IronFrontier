# IronFrontier

**IronFrontier** is a fictional tactical tank combat game built with Unity 6 LTS (`6000.7.1f1`), Universal Render Pipeline (`17.7.0`), C#, and Netcode for GameObjects (`3.2.1`) targeting macOS and Windows PC. The creative direction adopts a Bangladesh-inspired, fictionalized environment strategy with zero-cost commercially usable assets.

- **Current accepted release (`main`):** **`v0.22`** (`a0da4e3`, annotated tag `v0.22`, macOS ARM64 offline & 3-player localhost scope).
- **Active branch:** `if-013/destruction-respawn` (`IF-013 / v0.24` engineering closeout preparation — **not yet merged/tagged/owner-accepted**).
- **Next planned milestone (NOT YET AUTHORIZED):** `IF-014 / v0.26` (cohesive combat AV, crew voice, Purbachal Proving Ground).

## Canonical Source of Truth

| Category | Canonical Location |
|---|---|
| Agent governance rules | [AGENTS.md](AGENTS.md) |
| Immutable Master Blueprint v1.0 | [docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/README.md](docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/README.md) |
| Core requirements & quality gates | [CORE_REQUIREMENTS.md](docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/01-Product/CORE_REQUIREMENTS.md), [QUALITY_GATES.md](docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/02-Quality/QUALITY_GATES.md) |
| Forward roadmap | [MASTER_ROADMAP.md](docs/Blueprint/IronFrontier-Master-Blueprint-v1.0/01-Product/MASTER_ROADMAP.md) |
| Living completion status & history | [docs/STATUS.md](docs/STATUS.md), [docs/ROADMAP.md](docs/ROADMAP.md), [CHANGELOG.md](CHANGELOG.md) |
| Requirement traceability crosswalk | [docs/REQUIREMENTS_CROSSWALK.csv](docs/REQUIREMENTS_CROSSWALK.csv) |
| Technical architecture & ADRs | [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/DECISIONS.md](docs/DECISIONS.md) |
| Domain technical docs | [COMBAT.md](docs/COMBAT.md), [AUDIO-VFX.md](docs/AUDIO-VFX.md), [NETWORKING.md](docs/NETWORKING.md), [VEHICLE-DYNAMICS.md](docs/VEHICLE-DYNAMICS.md), [TURRET-AND-AIMING.md](docs/TURRET-AND-AIMING.md), [SETUP.md](docs/SETUP.md), [CONTROLS.md](docs/CONTROLS.md), [ENVIRONMENT.md](docs/ENVIRONMENT.md) |
| Living asset provenance register | [templates/ASSET_REGISTER.csv](templates/ASSET_REGISTER.csv) |
| Release / milestone / review history | [docs/releases/](docs/releases/), [docs/milestones/](docs/milestones/), [docs/reviews/](docs/reviews/) |
| Unified QA runner | `Tools/QA/run.sh` (see [Tools/QA/README.md](Tools/QA/README.md)) |

## Repository Layout
- `Game/` — Unity 6 URP project (scenes, prefabs, C# runtime/editor/tests, locked packages).
- `scripts/` — Reproducible asset/audio preparation pipelines and legacy standalone multiplayer harnesses.
- `Tools/QA/` — Portable autonomous QA Runner (`run.sh` and helpers; run outputs stay under gitignored `Tools/QA/Reports/`).
- `docs/` — Living docs, immutable Master Blueprint snapshot, asset prep records, milestones, releases, and reviews.
- `IronFrontier-Assets/` — Gitignored local raw downloads and working files (never committed).

## Quick Verification
```sh
# Verify immutable Master Blueprint checksums
(cd docs/Blueprint/IronFrontier-Master-Blueprint-v1.0 && shasum -a 256 -c MANIFEST.sha256)

# Run unified QA runner (example)
./Tools/QA/run.sh --suite smoke --app-bin Game/Builds/macOS/v0.24/IronFrontier.app
```

> Historical Phase 1 setup instructions are preserved in [docs/SETUP.md](docs/SETUP.md).
