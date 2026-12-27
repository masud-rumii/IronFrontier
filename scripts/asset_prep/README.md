# IF-008 Asset Preparation Pipeline (`IF-ASSET-001` — Abrams)

Reproducible, version-controlled Blender Python preparation script for `Low Poly Abrams Free Model` (CC BY 4.0, Lasha-Georgy Bajadze).

## Usage

```bash
chmod +x scripts/asset_prep/run_abrams_prep.sh
./scripts/asset_prep/run_abrams_prep.sh
```

Override Blender path if installed elsewhere:

```bash
BLENDER_BIN=/path/to/Blender ./scripts/asset_prep/run_abrams_prep.sh --roughness-value 0.75
```

## Design Guarantees

- **Non-destructive:** Reads `IronFrontier-Assets/Abrams/Extracted/` only; never modifies `Original/`, `Extracted/`, `License/`, or `Working/Abrams_Inspection.blend`.
- **Idempotent:** Re-running overwrites `IronFrontier-Assets/Abrams/Prepared/` cleanly with identical geometry and outputs.
- **No hardcoded workstation paths:** Repo-relative paths via `run_abrams_prep.sh` or CLI flags.
- **Documented modifications:** Centering/re-orienting (`-Y` fwd in Blender → `+Z` fwd in Unity), Option A `1:1` proportions, welded-island barrel separation, turret-ring/trunnion/wheel pivot centering, continuous closed-loop track UV remapping with seamless tiled single-link texture, `0.75` preview roughness replacement for missing `lowabramstexture_Abrams_Roughness.png`, `2K`/`512` downsampling with normal renormalization, URP `MetallicSmoothness` alpha packing, and `LOD0`–`LOD2` generation.
