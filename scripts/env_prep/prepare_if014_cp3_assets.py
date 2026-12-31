#!/usr/bin/env python3
"""
IronFrontier IF-014 Checkpoint 3 — Reproducible Selective Environmental Asset Preparation.

Reads downloaded originals under gitignored IronFrontier-Assets/Env/ strictly read-only.
Writes ONLY selected, URP-ready derivatives into:
  Game/Assets/IronFrontier/Environments/Purbachal/Imported/

Zero .blend imports, zero demo scenes, zero vendor scripts, zero unapproved packages.
Uses Blender 5.3.1 headless exclusively for:
  1. GLB -> FBX (LOD0 + LOD1 decimated) + PNG texture extraction for TropicalTrees (Banyan, Kapok, Banana)
  2. EXR/TGA/JPG -> PNG + packed MetallicSmoothness / Cutout RGBA maps for Poly Haven & Barriers
Uses Python stdlib tarfile streaming exclusively for selective extraction from .unitypackage archives.
"""

from __future__ import annotations

import hashlib
import json
import pathlib
import shutil
import subprocess
import tarfile

REPO_ROOT = pathlib.Path(__file__).resolve().parents[2]
ENV_SRC = REPO_ROOT / "IronFrontier-Assets" / "Env"
OUT_ROOT = REPO_ROOT / "Game" / "Assets" / "IronFrontier" / "Environments" / "Purbachal" / "Imported"
MANIFEST_OUT = ENV_SRC / "if014_cp3_import_manifest.json"
BLENDER = "/Applications/Blender.app/Contents/MacOS/Blender"


def sha256_file(path: pathlib.Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def extract_unitypackage_selective(pkg_path: pathlib.Path, want_paths: set[str], dest_map: dict[str, pathlib.Path]) -> list[dict]:
    """Stream-extract ONLY explicitly requested asset paths from a .unitypackage tarball."""
    extracted = []
    with tarfile.open(pkg_path, "r:gz") as tf:
        guid_to_path: dict[str, str] = {}
        members_by_name = {m.name: m for m in tf.getmembers()}
        for name, m in members_by_name.items():
            if name.endswith("/pathname"):
                txt = tf.extractfile(m).read().decode("utf-8", "replace").splitlines()[0].strip()
                guid = name.split("/")[0]
                guid_to_path[guid] = txt
        for guid, asset_path in guid_to_path.items():
            if asset_path not in want_paths:
                continue
            member_key = f"{guid}/asset"
            if member_key not in members_by_name:
                continue
            dst = dest_map[asset_path]
            dst.parent.mkdir(parents=True, exist_ok=True)
            with tf.extractfile(members_by_name[member_key]) as src_f, dst.open("wb") as out_f:
                shutil.copyfileobj(src_f, out_f)
            extracted.append({
                "source_pkg": str(pkg_path.relative_to(REPO_ROOT)),
                "pkg_entry": asset_path,
                "dest": str(dst.relative_to(REPO_ROOT)),
                "bytes": dst.stat().st_size,
                "sha256": sha256_file(dst),
            })
    return extracted


BLENDER_HELPER = r"""
import bpy, os, sys, pathlib, math

args = sys.argv[sys.argv.index("--") + 1:]
out_root = pathlib.Path(args[0])
env_src = pathlib.Path(args[1])

def save_resized_png(img_path, dst_path, max_dim=1024, colorspace='sRGB'):
    dst_path.parent.mkdir(parents=True, exist_ok=True)
    im = bpy.data.images.load(str(img_path), check_existing=False)
    im.colorspace_settings.name = colorspace
    w, h = im.size
    if max(w, h) > max_dim:
        s = max_dim / max(w, h)
        im.scale(max(1, int(round(w * s))), max(1, int(round(h * s))))
    im.filepath_raw = str(dst_path)
    im.file_format = 'PNG'
    im.save()
    bpy.data.images.remove(im)

def pack_rgba_cutout(diff_path, alpha_path, dst_path, max_dim=1024):
    dst_path.parent.mkdir(parents=True, exist_ok=True)
    d = bpy.data.images.load(str(diff_path), check_existing=False)
    a = bpy.data.images.load(str(alpha_path), check_existing=False)
    w, h = d.size
    if max(w, h) > max_dim:
        s = max_dim / max(w, h)
        nw, nh = max(1, int(round(w * s))), max(1, int(round(h * s)))
        d.scale(nw, nh); a.scale(nw, nh)
        w, h = nw, nh
    elif a.size[0] != w or a.size[1] != h:
        a.scale(w, h)
    dp = list(d.pixels)
    ap = list(a.pixels)
    out_px = [0.0] * (w * h * 4)
    for i in range(0, w * h * 4, 4):
        out_px[i] = dp[i]
        out_px[i + 1] = dp[i + 1]
        out_px[i + 2] = dp[i + 2]
        out_px[i + 3] = ap[i] # red channel holds cutout mask
    out_im = bpy.data.images.new("cutout_tmp", width=w, height=h, alpha=True)
    out_im.pixels.foreach_set(out_px)
    out_im.filepath_raw = str(dst_path)
    out_im.file_format = 'PNG'
    out_im.save()
    bpy.data.images.remove(d); bpy.data.images.remove(a); bpy.data.images.remove(out_im)

def pack_metallic_smoothness(rough_path, dst_path, metal_val=0.0, max_dim=1024, metal_path=None):
    dst_path.parent.mkdir(parents=True, exist_ok=True)
    r = bpy.data.images.load(str(rough_path), check_existing=False)
    r.colorspace_settings.name = 'Non-Color'
    w, h = r.size
    if max(w, h) > max_dim:
        s = max_dim / max(w, h)
        nw, nh = max(1, int(round(w * s))), max(1, int(round(h * s)))
        r.scale(nw, nh)
        w, h = nw, nh
    rp = list(r.pixels)
    mp = None
    if metal_path and pathlib.Path(metal_path).exists():
        m = bpy.data.images.load(str(metal_path), check_existing=False)
        m.colorspace_settings.name = 'Non-Color'
        if m.size[0] != w or m.size[1] != h: m.scale(w, h)
        mp = list(m.pixels)
        bpy.data.images.remove(m)
    out_px = [0.0] * (w * h * 4)
    for i in range(0, w * h * 4, 4):
        mv = mp[i] if mp is not None else metal_val
        sm = max(0.0, min(1.0, 1.0 - rp[i]))
        out_px[i] = mv; out_px[i + 1] = mv; out_px[i + 2] = mv; out_px[i + 3] = sm
    out_im = bpy.data.images.new("ms_tmp", width=w, height=h, alpha=True)
    out_im.colorspace_settings.name = 'Non-Color'
    out_im.pixels.foreach_set(out_px)
    out_im.filepath_raw = str(dst_path)
    out_im.file_format = 'PNG'
    out_im.save()
    bpy.data.images.remove(r); bpy.data.images.remove(out_im)

# 1. Poly Haven PBR material sets (1024px for crisp real-time perf + compact repo size)
ph_sets = [
    ("Asphalt02", "asphalt_02", "jpg"),
    ("Concrete006", "concrete_wall_006", "exr"),
    ("RedBrick", "red_brick", "exr"),
    ("SparseGrass", "sparse_grass", "exr"),
    ("RedLaterite", "red_laterite_soil_stones", "exr"),
]
for folder, prefix, r_ext in ph_sets:
    tdir = env_src / "PolyHaven" / folder / "textures"
    odir = out_root / "PolyHaven" / folder
    save_resized_png(tdir / f"{prefix}_diff_2k.jpg", odir / f"{prefix}_diff.png", 1024, 'sRGB')
    save_resized_png(tdir / f"{prefix}_nor_gl_2k.exr", odir / f"{prefix}_nor_gl.png", 1024, 'Non-Color')
    pack_metallic_smoothness(tdir / f"{prefix}_rough_2k.{r_ext}", odir / f"{prefix}_metallic_smooth.png", 0.0, 1024)
    print(f"[PREP] PolyHaven {folder} done")

# 2. Poly Haven 3D Grass & Shrub cutout RGBA maps + normals
for folder, prefix in [("GrassMedium02", "grass_medium_02"), ("Shrub02", "shrub_02")]:
    tdir = env_src / "PolyHaven" / folder / "textures"
    odir = out_root / "PolyHaven" / folder
    pack_rgba_cutout(tdir / f"{prefix}_diff_2k.jpg", tdir / f"{prefix}_alpha_2k.png", odir / f"{prefix}_albedo_alpha.png", 1024)
    save_resized_png(tdir / f"{prefix}_nor_gl_2k.exr", odir / f"{prefix}_nor_gl.png", 1024, 'Non-Color')
    print(f"[PREP] PolyHaven cutout {folder} done")

# 3. Barriers TGA -> PNG + packed MetallicSmoothness
bdir = out_root / "Barriers" / "Textures"
if (bdir / "Metal_Concrete_Barrier_BaseColor.tga").exists():
    save_resized_png(bdir / "Metal_Concrete_Barrier_BaseColor.tga", bdir / "barrier_albedo.png", 1024, 'sRGB')
    save_resized_png(bdir / "Metal_Concrete_Barrier_Normal.tga", bdir / "barrier_normal.png", 1024, 'Non-Color')
    pack_metallic_smoothness(
        bdir / "Metal_Concrete_Barrier_Roughness.tga",
        bdir / "barrier_metallic_smooth.png",
        metal_val=0.0,
        max_dim=1024,
        metal_path=str(bdir / "Metal_Concrete_Barrier_Metallic.tga"),
    )
    for tga in bdir.glob("*.tga"):
        tga.unlink()
    print("[PREP] Barriers textures converted to PNG & TGAs cleaned from Game/")

# 4. TropicalTrees GLB -> FBX LOD0 + LOD1 + extracted PNG textures (scaled to real metres, ground Y=0!)
trees = [
    ("Banyan", "banyan-tree.glb", "BanyanTree", 11.0, 0.50, 0.22),
    ("Kapok", "kapok-tree.glb", "KapokTree", 12.5, 0.50, 0.22),
    ("Banana", "banana-plant-tree.glb", "BananaPlant", 4.6, 0.45, 0.20),
]
for folder, fn, out_name, target_height_m, lod0_ratio, lod1_ratio in trees:
    glb = env_src / "TropicalTrees" / folder / fn
    odir = out_root / "TropicalTrees" / folder
    odir.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(glb))

    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    if not meshes:
        print(f"[WARN] No meshes in {glb}")
        continue
    # Join all meshes if multiple
    bpy.ops.object.select_all(action='DESELECT')
    for o in meshes: o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = out_name

    # Export embedded images cleanly to PNGs (diffuse + normal + smoothness from ORM G channel)
    for im in list(bpy.data.images):
        nm = im.name.lower()
        if "diffuse" in nm or "base" in nm or "color" in nm:
            im.scale(min(1024, im.size[0]), min(1024, im.size[1]))
            im.filepath_raw = str(odir / f"{out_name}_diff.png")
            im.file_format = 'PNG'
            im.save()
        elif "normal" in nm:
            im.scale(min(1024, im.size[0]), min(1024, im.size[1]))
            im.filepath_raw = str(odir / f"{out_name}_nor.png")
            im.file_format = 'PNG'
            im.save()
        elif "orm" in nm:
            w, h = min(512, im.size[0]), min(512, im.size[1])
            im.scale(w, h)
            px = list(im.pixels)
            ms = [0.0] * (w * h * 4)
            for i in range(0, w * h * 4, 4):
                metal = px[i + 2]
                rough = px[i + 1]
                sm = max(0.0, min(0.65, 1.0 - rough)) # keep organic foliage non-glossy
                ms[i] = metal; ms[i + 1] = metal; ms[i + 2] = metal; ms[i + 3] = sm
            out_im = bpy.data.images.new("ms_tree", width=w, height=h, alpha=True)
            out_im.colorspace_settings.name = 'Non-Color'
            out_im.pixels.foreach_set(ms)
            out_im.filepath_raw = str(odir / f"{out_name}_metallic_smooth.png")
            out_im.file_format = 'PNG'
            out_im.save()
            bpy.data.images.remove(out_im)

    # Apply transforms, scale to real target height, place base center at (0,0,0) in Blender Z-up
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    xs = [v.co.x for v in obj.data.vertices]
    ys = [v.co.y for v in obj.data.vertices]
    zs = [v.co.z for v in obj.data.vertices]
    cur_h = max(0.01, max(zs) - min(zs))
    scale_f = target_height_m / cur_h
    obj.scale = (scale_f, scale_f, scale_f)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    xs = [v.co.x for v in obj.data.vertices]
    ys = [v.co.y for v in obj.data.vertices]
    zs = [v.co.z for v in obj.data.vertices]
    cx = 0.5 * (min(xs) + max(xs))
    cy = 0.5 * (min(ys) + max(ys))
    min_z = min(zs)
    for v in obj.data.vertices:
        v.co.x -= cx; v.co.y -= cy; v.co.z -= min_z
    obj.data.update()

    # Export LOD0 & LOD1 decimated FBXs (clean normals, zero embedded huge textures)
    for lod_name, ratio in [("LOD0", lod0_ratio), ("LOD1", lod1_ratio)]:
        dup = obj.copy()
        dup.data = obj.data.copy()
        dup.name = f"{out_name}_{lod_name}"
        bpy.context.collection.objects.link(dup)
        bpy.ops.object.select_all(action='DESELECT')
        dup.select_set(True)
        bpy.context.view_layer.objects.active = dup
        mod = dup.modifiers.new(name="Dec", type='DECIMATE')
        mod.ratio = ratio
        bpy.ops.object.modifier_apply(modifier=mod.name)
        tris = sum(len(p.vertices) - 2 for p in dup.data.polygons)
        fbx_path = odir / f"{out_name}_{lod_name}.fbx"
        bpy.ops.export_scene.fbx(
            filepath=str(fbx_path),
            use_selection=True,
            axis_forward='-Z',
            axis_up='Y',
            apply_unit_scale=True,
            apply_scale_options='FBX_SCALE_ALL',
            mesh_smooth_type='FACE',
            embed_textures=False,
        )
        print(f"[PREP] Tree {out_name}_{lod_name}: tris={tris} height={target_height_m}m -> {fbx_path.name}")
        bpy.data.objects.remove(dup, do_unlink=True)
"""


def main() -> None:
    if OUT_ROOT.exists():
        shutil.rmtree(OUT_ROOT)
    OUT_ROOT.mkdir(parents=True, exist_ok=True)

    records: list[dict] = []

    # 1. Copy HDRI directly (CC0)
    hdri_src = ENV_SRC / "PolyHaven" / "HDRI" / "kloofendal_48d_partly_cloudy_puresky_2k.hdr"
    hdri_dst = OUT_ROOT / "PolyHaven" / "HDRI" / hdri_src.name
    hdri_dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(hdri_src, hdri_dst)
    records.append({"src": str(hdri_src.relative_to(REPO_ROOT)), "dst": str(hdri_dst.relative_to(REPO_ROOT)), "bytes": hdri_dst.stat().st_size, "sha256": sha256_file(hdri_dst)})

    # 2. Copy Poly Haven GrassMedium02 & Shrub02 FBXs
    for folder, fn in [("GrassMedium02", "grass_medium_02_2k.fbx"), ("Shrub02", "shrub_02_2k.fbx")]:
        src = ENV_SRC / "PolyHaven" / folder / fn
        dst = OUT_ROOT / "PolyHaven" / folder / fn
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src, dst)
        records.append({"src": str(src.relative_to(REPO_ROOT)), "dst": str(dst.relative_to(REPO_ROOT)), "bytes": dst.stat().st_size, "sha256": sha256_file(dst)})

    # 3. Selective extraction from Metal and Concrete Barriers.unitypackage (NO demo scene!)
    barrier_pkg = ENV_SRC / "UnityStore" / "Barriers" / "Metal and Concrete Barriers.unitypackage"
    b_base = "Assets/Abandoned World/Metal and Concrete Barrier"
    b_wants = {
        f"{b_base}/Meshes/Concrete_Barrier_1.fbx": OUT_ROOT / "Barriers" / "Meshes" / "Concrete_Barrier_1.fbx",
        f"{b_base}/Meshes/Concrete_Barrier_2.fbx": OUT_ROOT / "Barriers" / "Meshes" / "Concrete_Barrier_2.fbx",
        f"{b_base}/Meshes/Concrete_Barrier_3.fbx": OUT_ROOT / "Barriers" / "Meshes" / "Concrete_Barrier_3.fbx",
        f"{b_base}/Meshes/Metal_Barrier_1.fbx": OUT_ROOT / "Barriers" / "Meshes" / "Metal_Barrier_1.fbx",
        f"{b_base}/Meshes/Metal_Barrier_2.fbx": OUT_ROOT / "Barriers" / "Meshes" / "Metal_Barrier_2.fbx",
        f"{b_base}/Textures/Metal_Concrete_Barrier_BaseColor.tga": OUT_ROOT / "Barriers" / "Textures" / "Metal_Concrete_Barrier_BaseColor.tga",
        f"{b_base}/Textures/Metal_Concrete_Barrier_Metallic.tga": OUT_ROOT / "Barriers" / "Textures" / "Metal_Concrete_Barrier_Metallic.tga",
        f"{b_base}/Textures/Metal_Concrete_Barrier_Normal.tga": OUT_ROOT / "Barriers" / "Textures" / "Metal_Concrete_Barrier_Normal.tga",
        f"{b_base}/Textures/Metal_Concrete_Barrier_Roughness.tga": OUT_ROOT / "Barriers" / "Textures" / "Metal_Concrete_Barrier_Roughness.tga",
    }
    records.extend(extract_unitypackage_selective(barrier_pkg, set(b_wants.keys()), b_wants))

    # 4. Selective extraction from Japanese Garden 2 Free.unitypackage (ONLY Bamboo, Fern, Boxwood, Rocks + their PNGs!)
    jg_pkg = ENV_SRC / "UnityStore" / "Bamboo" / "Japanese Garden 2 Free.unitypackage"
    jg_base = "Assets/Waldemarst/FreeJapaneseGarden"
    jg_wants = {
        f"{jg_base}/Prefabs/Trees/Bamboo/Tree_Bamboo_Big_Green_01.prefab": OUT_ROOT / "Bamboo" / "Tree_Bamboo_Big_Green_01.prefab",
        f"{jg_base}/Prefabs/Trees/Bamboo/Tree_Bamboo_Mid_Green_01.prefab": OUT_ROOT / "Bamboo" / "Tree_Bamboo_Mid_Green_01.prefab",
        f"{jg_base}/Textures/Trees/Bamboo_Green_001/T_FJG_Bamboo_Green_001_Atlas_Albedo.png": OUT_ROOT / "Bamboo" / "Textures" / "bamboo_leaf_albedo.png",
        f"{jg_base}/Textures/Trees/Bamboo_Green_001/T_FJG_Bamboo_Green_001_Atlas_Normals.png": OUT_ROOT / "Bamboo" / "Textures" / "bamboo_leaf_normal.png",
        f"{jg_base}/Textures/Trees/T_FJG_Tree_Bamboo_Albedo.png": OUT_ROOT / "Bamboo" / "Textures" / "bamboo_bark_albedo.png",
        f"{jg_base}/Textures/Trees/T_FJG_Tree_Bamboo_Normal.png": OUT_ROOT / "Bamboo" / "Textures" / "bamboo_bark_normal.png",
        f"{jg_base}/Models/Misc/Rocks/FJG_Rock_A_01_LOD0.fbx": OUT_ROOT / "Rocks" / "FJG_Rock_A_01_LOD0.fbx",
        f"{jg_base}/Models/Misc/Rocks/FJG_Rock_A_01_LOD1.fbx": OUT_ROOT / "Rocks" / "FJG_Rock_A_01_LOD1.fbx",
        f"{jg_base}/Models/Misc/Rocks/FJG_Rock_A_02_LOD0.fbx": OUT_ROOT / "Rocks" / "FJG_Rock_A_02_LOD0.fbx",
        f"{jg_base}/Models/Misc/Rocks/FJG_Rock_A_02_LOD1.fbx": OUT_ROOT / "Rocks" / "FJG_Rock_A_02_LOD1.fbx",
    }
    records.extend(extract_unitypackage_selective(jg_pkg, set(jg_wants.keys()), jg_wants))

    # 5. Run Blender headless to convert GLB trees, EXR/TGA PBR maps, and cutout alpha maps
    helper_file = ENV_SRC / "_cp3_blender_prep.py"
    helper_file.write_text(BLENDER_HELPER, encoding="utf-8")
    try:
        subprocess.run(
            [BLENDER, "--background", "--python", str(helper_file), "--", str(OUT_ROOT), str(ENV_SRC)],
            check=True,
        )
    finally:
        if helper_file.exists():
            helper_file.unlink()

    # 6. Inventory final prepared files + SHA-256
    final_files = []
    total_bytes = 0
    for p in sorted(OUT_ROOT.rglob("*")):
        if p.is_file():
            sz = p.stat().st_size
            total_bytes += sz
            final_files.append({
                "path": str(p.relative_to(REPO_ROOT)),
                "bytes": sz,
                "sha256": sha256_file(p),
            })

    manifest = {
        "milestone": "IF-014 Checkpoint 3",
        "total_imported_bytes": total_bytes,
        "total_imported_mib": round(total_bytes / 1048576.0, 2),
        "extraction_records": records,
        "prepared_files": final_files,
    }
    MANIFEST_OUT.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"DONE: {len(final_files)} files, {total_bytes/1048576.0:.2f} MiB total -> {OUT_ROOT}")


if __name__ == "__main__":
    main()
