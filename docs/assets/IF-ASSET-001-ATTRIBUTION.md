# Attribution & Modification Record — `IF-ASSET-001` (*Low Poly Abrams Free Model*)

## Source & License Provenance

- **Asset ID:** `IF-ASSET-001`
- **Asset Name:** Low Poly Abrams Free Model (*Professional Low Poly M1 Abrams & M2 Bradley Pack (FREE)* — Abrams model)
- **Creator:** Lasha-Georgy Bajadze (`@gsr19891`) — `https://sketchfab.com/gsr19891`
- **Source URL:** `https://sketchfab.com/3d-models/low-poly-abrams-free-model-ee925340fd0249bfac6f766c7eb81abd`
- **Official API Verification:** `https://api.sketchfab.com/v3/models/ee925340fd0249bfac6f766c7eb81abd` (`HTTP 200`, queried `2026-12-27`)
- **Published Date (Sketchfab):** `2026-02-19T21:12:41.479123Z`
- **Download Date (Owner):** `2026-12-27` (verify exact original browser download timestamp if earlier)
- **Purchase Cost:** `$0` (`price: null`, `isDownloadable: true`, `isProtected: false`)
- **License:** Creative Commons Attribution 4.0 International (**CC BY 4.0**)
- **License URL:** `https://creativecommons.org/licenses/by/4.0/` (API returned `http://creativecommons.org/licenses/by/4.0/`, slug `by`)
- **License Requirements:** Author must be credited, link to CC BY 4.0 license provided, and modifications indicated. Commercial use and adaptation are permitted. No additional legal restrictions may be applied.
- **`NoAI` Restriction Check:** **CLEAR** — zero `NoAI` / `noai` tag appears in either the owner's Sketchfab listing screenshot or the official Sketchfab API v3 `tags` list (19 tags verified: `armored`, `us`, `army`, `ready`, `Tank`, `m2`, `IFV`, `m1a2`, `ultralowpoly`, `game`, `vehicle`, `lowpoly`, `low`, `poly`, `military`, `animated`, `war`, `material`, `gameready`).

## Archived License Evidence

| File | Size (B) | SHA-256 |
| --- | ---: | --- |
| `Sketchfab_License_2026-12-27.png` | 371,822 | `5f46e020efaa09d99b3fd8f4db0f72699df431a5d3426db2c8a5f08936cb4a69` |
| `CC_BY_4.0_2026-12-27.png` | 213,496 | `4526d3859bdb30d2f31ff80dab8e335351b6a4e2a4d784eb65cc44c84bb37749` |

## Required In-Game / Credits Attribution Text

> "Low Poly Abrams Free Model" by Lasha-Georgy Bajadze (`https://sketchfab.com/3d-models/low-poly-abrams-free-model-ee925340fd0249bfac6f766c7eb81abd`), licensed under Creative Commons Attribution 4.0 International (`https://creativecommons.org/licenses/by/4.0/`). Modified for IronFrontier: re-centered and re-oriented for Unity (`+Z` forward, `Y` up), turret/barrel/wheel pivots separated and centered, n-gons triangulated, track meshes re-UV'd with a seamless tiled strip derived from the included track texture, missing hull roughness map replaced with a uniform `0.75` roughness baseline, textures optimized to `2048×2048` / `512×512` with URP MetallicSmoothness packing and renormalized normals, and `LOD1`/`LOD2` decimated variants generated.

## Documented Modifications (via `scripts/asset_prep/prepare_abrams.py`, Blender `5.3.1`)

1. **Preserved originals:** `Original/low-poly-abrams-free-model.zip`, `Extracted/AbramsLow.fbx`, `Extracted/Textures/*.png`, and `Working/Abrams_Inspection.blend` were left completely untouched.
2. **Removed non-game stubs:** Deleted 2 dead 0-poly curve objects (`Abrams_CaterpillarCurveL/R`) and replaced 2 frozen multi-island track link meshes (`Abrams_CaterpillarAnimL/R`, `3,696` tris) with continuous UV-scrolling ribbons derived from `Abrams_CaterpillarL/R`.
3. **Normalized transforms & alignment (Option A `1:1` proportions):** Shifted hull center to `(0, 0)` and track ground contact to `0.000 m`; rotated `-90° Z` in Blender so tank faces `-Y` (Unity `+Z` forward, `+Y` up, `+X` right via FBX export `axis_forward='-Z', axis_up='Y'`); unified `Hull` + `HullArmor` into `Hull` (`840` tris); triangulated n-gons on `Hull`, `Turret`, and `Barrel`.
4. **Separated articulation & centered pivots:** Split `9` welded gun-barrel/mantlet/MRS/coax islands from `Abrams_Tower` into `Barrel` under `BarrelPivot` (trunnion bore axis) with child `MuzzlePoint`; re-centered `TurretPivot` on the hull turret ring center (`+0.363 m` forward from raw origin); centered all 22 wheel/idler/sprocket/return-roller origins on exact geometric axle centers (`R=(0,0,0), S=(1,1,1)`).
5. **Re-UV'd continuous track strips:** Mapped `Track_L` and `Track_R` (`15.4995 m` perimeter, `32` stations) to `23` integer seamless `V` tiles (`0.6739 m/tile`) so UV scrolling produces zero seam.
6. **Generated replacement roughness & optimized PBR textures:** Downsampled `Abrams` textures from `4096×4096` to `2048×2048` (normals renormalized to unit length `1.0000`). Because `lowabramstexture_Abrams_Roughness.png` is missing at the source (confirmed on Sketchfab API `textureCount: 7`), generated `Abrams_Body_Roughness.png` (`0.75` uniform preview candidate) and packed Unity URP `Abrams_Body_MetallicSmoothness.png` (`A = 0.25`). Cropped one clean dual-pad link (`x=[1205..1513], y=[242..344]`) from `Caterpilar_Bredley_Caterpillar_*`, applied 4 px cosine vertical edge blend, stacked 3 links vertically (`1.007:1` aspect), downsampled to `512×512` (renormalized normals), and packed `Abrams_Track_MetallicSmoothness.png`.
7. **Consolidated materials:** Reduced to 2 clean materials (`Mat_Abrams_Body`, `Mat_Abrams_Track`).
8. **Generated LOD meshes:** `LOD0` (`11,891` tris), `LOD1` (`8,014` tris, wheel ratio `0.55`, body ratio `0.88`), `LOD2` (`4,243` tris, wheel ratio `0.22`, body ratio `0.58`, return rollers removed).
9. **Exported artifacts:** `Abrams_Prepared.blend` (relative texture paths), `Abrams_LOD0.fbx`, `Abrams_LOD1.fbx`, `Abrams_LOD2.fbx`, 10 EEVEE preview renders, and `prep_manifest.json` with SHA-256 checksums.
