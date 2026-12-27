# IF-008 / v0.14 — `IF-ASSET-001` (*Abrams*) Asset Preparation Report

**Date:** `2026-12-27`  
**Baseline preserved:** Branch `main`, commit `57302fbe5cd21312b1fa39aa0149718f27331ab3`, annotated tag `v0.12`. Zero Unity scenes, scripts, physics, aiming, or networking files modified. No raw asset archives committed. Free disk: `43Gi` (`/System/Volumes/Data`).

---

## Stage A — Licensing & Provenance Verification (`PASS`)

- **Archived owner screenshots** in `IronFrontier-Assets/Abrams/License/`:
  - `Sketchfab_License_2026-12-27.png` (`371,822 B`, SHA-256 `5f46e020efaa09d99b3fd8f4db0f72699df431a5d3426db2c8a5f08936cb4a69`) — shows `15.6k` tris, `9.2k` verts, `License: CC Attribution`, 19 tags, **no `NoAI` tag**.
  - `CC_BY_4.0_2026-12-27.png` (`213,496 B`, SHA-256 `4526d3859bdb30d2f31ff80dab8e335351b6a4e2a4d784eb65cc44c84bb37749`) — canonical CC BY 4.0 deed (`https://creativecommons.org/licenses/by/4.0/`).
- **Official Sketchfab API v3 verification** (`GET https://api.sketchfab.com/v3/models/ee925340fd0249bfac6f766c7eb81abd` → `HTTP 200`):
  - `license`: `label = "CC Attribution"`, `fullName = "Creative Commons Attribution"`, `slug = "by"`, `url = "http://creativecommons.org/licenses/by/4.0/"`, `requirements = "Author must be credited. Commercial use is allowed."`
  - `tags`: 19 tags — **zero `NoAI` / `noai` tag**.
  - `isDownloadable = true`, `isProtected = false`, `price = null`, `animationCount = 0`, `materialCount = 2`, **`textureCount = 7`**.
- **Attribution & register updated:**
  - Created `IronFrontier-Assets/Abrams/License/ATTRIBUTION_AND_MODIFICATIONS.md`.
  - Updated [ASSET_REGISTER.csv](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/templates/ASSET_REGISTER.csv) with `IF-ASSET-001` (`PREPARED - AWAITING ARCHITECT REVIEW`).
- **AI-assisted processing & commercial use:** Permitted under CC BY 4.0 (with credit, license link, and modification notice) with zero `NoAI` restriction.

---

## Stage B — Blender Environment & Original Source Check (`PASS`)

- **Blender executable:** `/Applications/Blender.app/Contents/MacOS/Blender`
- **Version:** `Blender 5.3.1` (build `2026-12-08`, hash `6dba84d904e6`, Darwin Release), embedded Python `3.13.13`, NumPy `2.3.4`, render engine `BLENDER_EEVEE`. Background `--background --python` execution verified.
- **`Abrams_Inspection.blend` reconciliation:** Matches raw FBX 7400 evaluation identically — `31` objects, `15,587` tris, `2` active materials (`Abrams`, `Bredley_Caterpillar` + unused default `Material`), `0` actions, `0` armatures. Note: `Abrams_Inspection.blend` references external `//../../../../../Downloads/low-poly-abrams-free-model/...` paths; left completely untouched.
- **Official source check for `.blend` / missing roughness map:** Sketchfab API (`user=gsr19891`) shows only 2 free downloadable uploads (`Low Poly Abrams Free Model`, `Low Poly M2 Bradley Free Model`); the Abrams upload itself lists `textureCount: 7` and `animationCount: 0`. Confirming both the missing `lowabramstexture_Abrams_Roughness.png` and the rigged `.blend` described in the listing text are **absent from the official Sketchfab upload**.
- **Original checksums verified unchanged:**
  - `low-poly-abrams-free-model.zip`: `f3fae07a6f311151466827642ab0e126564b5a5eb3a7a44e38d3a0506187e9e7`
  - `AbramsLow.fbx`: `e4e7f301264b58c9d4a3cb95d4c6b45b5a0565da18cad0af0878d3a6dac8a666`
  - Native 4K normal-map check: `Abrams_Normal` `mean|N| = 1.002` (`min = 0.989`, `75,252` neg-Z border/strip pixels); `Caterpillar_Normal` `mean|N| = 1.003` (`min = 0.989`, `1,532` neg-Z pixels).

---

## Stage C — Reproducible Preparation Pipeline & Results (`PASS`)

Pipeline scripts (version-controlled, zero hardcoded workstation paths, idempotent, non-destructive):
- [prepare_abrams.py](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/scripts/asset_prep/prepare_abrams.py)
- [run_abrams_prep.sh](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/scripts/asset_prep/run_abrams_prep.sh)
- [README.md](file:///Users/mmrumii/Desktop/IronFrontier-Blueprint/scripts/asset_prep/README.md)

Executed `./scripts/asset_prep/run_abrams_prep.sh` → exit code `0` (`27s`), zero warnings, `Total files 7 | Changed 0 | Failed 0` relative texture paths inside `Abrams_Prepared.blend`.

### Before vs. After Asset Statistics

| Metric | Original `AbramsLow.fbx` | Prepared `LOD0` | Prepared `LOD1` | Prepared `LOD2` | Budget / Target |
| --- | ---: | ---: | ---: | ---: | --- |
| Meshes | 31 (incl. 2 dead curves) | **27** | 27 | 21 (return rollers dropped) | — |
| Vertices | 9,255 | **6,551** | 4,517 | 2,512 | — |
| Triangles | 15,587 | **11,891** | **8,014** | **4,243** | `LOD0 ≤ 20k`, `LOD1 8–9.5k`, `LOD2 3.5–4.5k` (**PASS**) |
| Material slots | 2 | **2** (`Mat_Abrams_Body`, `Mat_Abrams_Track`) | 2 | 2 | `≤ 4` (**PASS**) |
| Max texture res | `4096×4096` (7 PNGs, 139.5 MB) | **`2048×2048` body, `512×512` track** | shared | shared | `≤ 2048×2048` (**PASS**) |
| Track animation | Non-scrollable atlas/islands | **Continuous 1D UV (`23` tiles, `0.6739 m/tile`, `15.4995 m` loop)** | shared | shared | Seamless UV scroll (**PASS**) |
| Articulated pivots | Merged barrel, offset turret ring, unapplied hull `R/S` | **9 barrel islands split; `TurretPivot`, `BarrelPivot`, `MuzzlePoint`, 22 wheel origins centered** | matching | matching (minus 6 return rollers) | Clean Unity rig (**PASS**) |

### Texture Memory (Estimated vs. Runtime Measured)

- **ESTIMATED GPU VRAM (BC7 / ASTC 6×6 w/ mipmaps, 3 URP Lit runtime maps per material):**
  - Body (`2048×2048`: `BaseColor`, `MetallicSmoothness`, `Normal`): **`16.0 MiB`**
  - Track (`512×512`: `BaseColor`, `MetallicSmoothness`, `Normal`): **`1.0 MiB`**
  - **Total estimated compressed GPU VRAM: `17.0 MiB`** (budget: `< 48 MiB` — **64.6% headroom**).
- **ESTIMATED uncompressed RGBA8 w/ mipmaps staging:** `68.0 MiB`.
- **Actual Unity runtime GPU memory:** **NOT YET MEASURED** (requires Unity import after architect review).

### Exported FBX Binary Verification (`Abrams_LOD0.fbx`, `982,108 B`)

Verified independently via Python FBX 7400 parser:
- `GlobalSettings`: `UpAxis=Y+`, `FrontAxis=Z+`, `CoordAxis=X+`, `UnitScaleFactor=100.0`.
- `Abrams_Root`: `T=(0,0,0), R=(-90,0,0), S=(1,1,1)` (standard Blender `axis_forward='-Z', axis_up='Y'` Unity export; Unity neutralizes `-90° X` to `+Z` forward, `+Y` up, `+X` right).
- `TurretPivot`: `T=(0, -0.563, 1.597)` (Unity `[0, 1.597, +0.563]`).
- `BarrelPivot` (child of `TurretPivot`): `T=(0, -1.400, 0.332)` (world Unity `[0, 1.929, +1.963]`).
- `MuzzlePoint` (child of `BarrelPivot`): `T=(0, -4.172, 0)` (world Unity `[0, 1.929, +6.134]`).
- `RoadWheel_L_01`: `T=(1.565, -2.394, 0.478)`, `R=(0,0,0), S=(1,1,1)` (all 22 wheel pivots exact center, spin axis = local `X`).
- `27` Geometry nodes, `33` Model nodes (`27` meshes + `6` Empties), `2` Materials, `7` linked Textures.

### Generated Outputs (`IronFrontier-Assets/Abrams/Prepared/`)

Verified directly via `shasum -a 256` and `ls -la` (also recorded in `IronFrontier-Assets/Abrams/Prepared/prep_manifest.json`):
- `Abrams_Prepared.blend`: `669,290 B`, SHA-256 `2ab9aa3ae6df9a6cae83a29644d1c8ebe6498c90ae2fac22595e7f045886beaf`
- `Abrams_LOD0.fbx`: `982,108 B`, SHA-256 `8c72a88f90c547f41dd26f6eb6d253a1215e3a3375334f1fbf38850b063058c9`
- `Abrams_LOD1.fbx`: `782,668 B`, SHA-256 `943aa582dfc2db7bca9caf4016a5a3e48224701a25e0a1e2085a81d344d41e45`
- `Abrams_LOD2.fbx`: `477,036 B`, SHA-256 `e2a882dbe64a84c5be7668844973728394efd78ff988e19d7d9d537a49c15eac`
- `Textures/`: 5 body maps (`2048×2048`, normals renormalized `mean|N|=1.0, min|N|=1.0`) + 5 seamless track maps (`512×512`, crop `x=[1205..1513], y=[242..344]`, 3 links/tile, aspect `1.0065:1`, normals `mean|N|=1.0, min|N|=1.0`).
- `Renders/`: 10 `1280×720` EEVEE preview PNGs (`01_perspective_3q.png` through `10_roughness_compare_055.png`).

### Visual Inspection Findings (All 10 Renders Inspected)

1. **Overall & Grounding (`01`, `02`, `03`, `04`):** Authentic M1A2 Abrams silhouette, crisp desert-tan weathered armor, flush ground contact at `Y = 0.000`, symmetrical front/rear/side profile.
2. **Wheels & Seamless Track (`06_closeup_wheels_track.png`):** Crisp dual rubber pads and steel link pins wrap continuously around the track loop with zero seam and clean inner contact against road wheels.
3. **Articulation (`07_articulation_yaw45_elev20.png`):** `+45°` turret yaw & `+20°` barrel elevation pivot cleanly with zero gaps or tearing (`MuzzlePoint` rises `+1.427 m` = exact `4.172·sin(20°)`).
4. **Rear-Deck Clearance (`08_articulation_rear_dep2.png`):** Confirmed via exact Blender vertex test (excluding mantlet): at `yaw = 180°`, **`-2°` depression grazes the rear engine grille edge by `-0.065 m`**; **`0.0°` clears by `+0.009 m`** (details in Stage D proposal).
5. **LOD Silhouette (`09_lod_comparison.png`):** `LOD0` (`11,891`), `LOD1` (`8,014`), and `LOD2` (`4,243`) silhouettes are nearly indistinguishable at medium distance.
6. **Roughness Evaluation (`01` `0.75` vs. `10` `0.55`):** `0.75` reads more authentically as dusty flat CARC military armor paint; `0.55` introduces a slight damp/plastic sheen across flat turret cheeks. Recommendation: keep **`0.75`** baseline (optional later polish: lower roughness `~0.42` only on high-metallic steel areas).
7. **Minor Render Framing Caveat:** `02_front`/`03_rear` crop the upper tips of the whip antennas (`4.48 m`), and `05_top` slightly crops the extreme barrel tip & rear edge due to `16:9` aspect ratio (`ortho_scale` is horizontal width); geometry itself is intact and verified numerically (`10.1335 m × 3.9986 m × 4.4759 m`).

---

## Changed-File Inventory

- **Created (version-controlled scripts & docs, NOT committed yet):**
  - `scripts/asset_prep/prepare_abrams.py`
  - `scripts/asset_prep/run_abrams_prep.sh`
  - `scripts/asset_prep/README.md`
  - `docs/asset-prep/IF-008-ABRAMS-PREP-REPORT.md`
  - `docs/asset-prep/IF-008-GEOMETRY-PROFILE-PROPOSAL.md`
- **Updated (authorized by Stage A):**
  - `templates/ASSET_REGISTER.csv` (added `IF-ASSET-001` row)
- **Generated outside Git-tracked Unity project (`IronFrontier-Assets/`, untouched originals):**
  - `IronFrontier-Assets/Abrams/License/ATTRIBUTION_AND_MODIFICATIONS.md`
  - `IronFrontier-Assets/Abrams/Prepared/` (`Abrams_Prepared.blend`, `Abrams_LOD0/1/2.fbx`, `Textures/`, `Renders/`, `prep_manifest.json`)
- **Unchanged:** All `v0.12` code, Unity scenes, prefabs, packages, tests, `docs/STATUS.md`, `Original/`, `Extracted/`, and `Working/Abrams_Inspection.blend`.

---

## Outstanding Risks & Limitations

1. **Unity import & runtime validation NOT yet run** (prohibited in this milestone): Blender→Unity FBX orientation (`-90° X` neutralization), wheel spin direction, barrel elevation sign, URP Lit normal polarity (`+Y` OpenGL), and actual runtime VRAM/SRP Batcher draw calls must be confirmed on import.
2. **`.gitignore` gap:** `IronFrontier-Assets/` (`~160+ MB` raw + prepared assets) is currently untracked and **not** listed in `.gitignore`. Add it when authorized before future commits to prevent committing raw archives.
3. **Rear-deck barrel clearance:** Actual `Abrams` gun tube grazes the rear engine deck by `6.5 cm` at `-2°` (Stage D recommends raising `rearDeckMinElevationDeg` from `-2°` to `0°` or `+1°`).
4. **Uniform `0.75` roughness:** Bare steel details (sprocket teeth, muzzle ring, rails) look matte compared to painted armor; acceptable baseline, optional metal-masked refinement later.
5. **Eagle decals on turret cheeks:** Source texture includes black eagle silhouettes and `A-65` hull markings; acceptable for `IF-008` prototype/foundation, review art direction before shipping.
6. **Blender `.blend1` backup file:** `Abrams_Prepared.blend1` (`667,973 B`) is created automatically by Blender on the second relative-path save; ignore/exclude during Unity import.
