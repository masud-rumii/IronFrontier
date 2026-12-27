#!/usr/bin/env python3
"""
Reproducible, idempotent Blender Python preparation pipeline for IF-ASSET-001
(Low Poly Abrams Free Model by Lasha-Georgy Bajadze, CC BY 4.0).

Run via:
  /Applications/Blender.app/Contents/MacOS/Blender --background --python \
    scripts/asset_prep/prepare_abrams.py -- \
    --input-fbx IronFrontier-Assets/Abrams/Extracted/AbramsLow.fbx \
    --textures-dir IronFrontier-Assets/Abrams/Extracted/Textures \
    --output-dir IronFrontier-Assets/Abrams/Prepared

Zero hardcoded workstation paths. Never modifies input files or Abrams_Inspection.blend.
"""

import argparse
import hashlib
import json
import math
import os
import sys
from collections import defaultdict

import bmesh
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector


# Welded mesh island heuristics for separating barrel assembly from Abrams_Tower
# (in original fresh-import Blender world coordinates: +X forward, +Y left, +Z up).
BARREL_ISLAND_MIN_X = 3.25
BARREL_ISLAND_MAX_ABS_Y = 0.35
BARREL_ISLAND_MIN_Z = 1.50
BARREL_ISLAND_MAX_Z = 2.48


def parse_args():
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1:]
    else:
        argv = []
    parser = argparse.ArgumentParser(description="Prepare IF-ASSET-001 Abrams model for Unity URP.")
    parser.add_argument("--input-fbx", default="IronFrontier-Assets/Abrams/Extracted/AbramsLow.fbx")
    parser.add_argument("--textures-dir", default="IronFrontier-Assets/Abrams/Extracted/Textures")
    parser.add_argument("--output-dir", default="IronFrontier-Assets/Abrams/Prepared")
    parser.add_argument("--roughness-value", type=float, default=0.75)
    parser.add_argument("--hull-tex-size", type=int, default=2048)
    parser.add_argument("--track-tex-size", type=int, default=512)
    parser.add_argument("--no-renders", action="store_true")
    return parser.parse_args(argv)


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def ensure_dir(path):
    os.makedirs(path, exist_ok=True)
    return path


def load_image_array(path, non_color=False):
    img = bpy.data.images.load(path, check_existing=False)
    if non_color:
        img.colorspace_settings.name = "Non-Color"
    w, h = img.size
    arr = np.array(img.pixels[:], dtype=np.float32).reshape((h, w, 4))
    bpy.data.images.remove(img)
    return arr  # bottom-to-top rows (Blender UV v=0 at row 0)


def save_array_png(arr_rgba, out_path, non_color=False, has_alpha=False):
    h, w, c = arr_rgba.shape
    assert c in (3, 4)
    img = bpy.data.images.new(os.path.basename(out_path), width=w, height=h, alpha=has_alpha)
    img.colorspace_settings.name = "Non-Color" if non_color else "sRGB"
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[..., :3] = np.clip(arr_rgba[..., :3], 0.0, 1.0)
    if has_alpha and c == 4:
        rgba[..., 3] = np.clip(arr_rgba[..., 3], 0.0, 1.0)
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = out_path
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def box_downsample_2x(arr):
    h, w, c = arr.shape
    h2 = (h // 2) * 2
    w2 = (w // 2) * 2
    return arr[:h2, :w2].reshape(h2 // 2, 2, w2 // 2, 2, c).mean(axis=(1, 3))


def resize_bilinear(arr, target_h, target_w):
    h, w, c = arr.shape
    cur = arr
    # First box-downsample powers of 2 to avoid aliasing
    while cur.shape[0] >= target_h * 2 and cur.shape[1] >= target_w * 2:
        cur = box_downsample_2x(cur)
    ch, cw = cur.shape[:2]
    if ch == target_h and cw == target_w:
        return cur
    ys = np.linspace(0, ch - 1, target_h, dtype=np.float32)
    xs = np.linspace(0, cw - 1, target_w, dtype=np.float32)
    y0 = np.floor(ys).astype(np.int32)
    x0 = np.floor(xs).astype(np.int32)
    y1 = np.minimum(y0 + 1, ch - 1)
    x1 = np.minimum(x0 + 1, cw - 1)
    wy = (ys - y0)[:, None, None]
    wx = (xs - x0)[None, :, None]
    top = cur[y0][:, x0] * (1.0 - wx) + cur[y0][:, x1] * wx
    bot = cur[y1][:, x0] * (1.0 - wx) + cur[y1][:, x1] * wx
    return top * (1.0 - wy) + bot * wy


def renormalize_normal_map(rgb):
    n = rgb * 2.0 - 1.0
    # Clamp any tiny negative-Z baking artifacts safely upward before normalizing
    n[..., 2] = np.maximum(n[..., 2], 0.05)
    lens = np.linalg.norm(n, axis=-1, keepdims=True)
    lens = np.maximum(lens, 1e-6)
    n = n / lens
    return np.clip(n * 0.5 + 0.5, 0.0, 1.0)


def make_seamless_v_tile(arr, blend_px=4):
    """Cross-fade top and bottom rows over blend_px so V=0 joins V=1 seamlessly."""
    out = arr.copy()
    h = out.shape[0]
    b = min(blend_px, h // 8)
    if b <= 0:
        return out
    t = np.linspace(0.0, 0.5, b, dtype=np.float32)[:, None, None]
    # Cosine weight for smooth edge continuity
    w = 0.5 - 0.5 * np.cos(t * math.pi)
    bot = arr[:b].copy()
    top = arr[-b:].copy()
    out[:b] = bot * (1.0 - w) + top * w
    out[-b:] = top * (1.0 - w[::-1]) + bot * w[::-1]
    return out


def prepare_textures(textures_dir, tex_out_dir, hull_size, track_size, roughness_val):
    ensure_dir(tex_out_dir)
    info = {}

    # 1. Hull / body PBR textures (Abrams atlas -> 2048x2048 max)
    bc = load_image_array(os.path.join(textures_dir, "lowabramstexture_Abrams_BaseColor.png"), non_color=False)
    nm = load_image_array(os.path.join(textures_dir, "lowabramstexture_Abrams_Normal.png"), non_color=True)
    mt = load_image_array(os.path.join(textures_dir, "lowabramstexture_Abrams_Metallic.png"), non_color=True)

    bc_out = resize_bilinear(bc[..., :3], hull_size, hull_size)
    nm_out = renormalize_normal_map(resize_bilinear(nm[..., :3], hull_size, hull_size))
    mt_out = resize_bilinear(mt[..., :3], hull_size, hull_size)
    rg_out = np.full((hull_size, hull_size, 3), float(roughness_val), dtype=np.float32)

    # Unity URP Lit MetallicSmoothness: RGB = Metallic, A = Smoothness (1 - Roughness)
    ms_out = np.ones((hull_size, hull_size, 4), dtype=np.float32)
    ms_out[..., :3] = mt_out[..., 0:1]
    ms_out[..., 3] = 1.0 - rg_out[..., 0]

    body_paths = {
        "basecolor": os.path.join(tex_out_dir, "Abrams_Body_BaseColor.png"),
        "normal": os.path.join(tex_out_dir, "Abrams_Body_Normal.png"),
        "metallic": os.path.join(tex_out_dir, "Abrams_Body_Metallic.png"),
        "roughness": os.path.join(tex_out_dir, "Abrams_Body_Roughness.png"),
        "metallic_smoothness": os.path.join(tex_out_dir, "Abrams_Body_MetallicSmoothness.png"),
    }
    save_array_png(bc_out, body_paths["basecolor"], non_color=False, has_alpha=False)
    save_array_png(nm_out, body_paths["normal"], non_color=True, has_alpha=False)
    save_array_png(mt_out, body_paths["metallic"], non_color=True, has_alpha=False)
    save_array_png(rg_out, body_paths["roughness"], non_color=True, has_alpha=False)
    save_array_png(ms_out, body_paths["metallic_smoothness"], non_color=True, has_alpha=True)

    # Check renormalized normal quality
    nvec = nm_out * 2.0 - 1.0
    nlens = np.linalg.norm(nvec, axis=-1)
    info["body"] = {
        "resolution": [hull_size, hull_size],
        "roughness_replacement_value": roughness_val,
        "smoothness_packed_value": round(1.0 - roughness_val, 4),
        "normal_mean_len": round(float(nlens.mean()), 4),
        "normal_min_len": round(float(nlens.min()), 4),
        "files": {k: os.path.basename(v) for k, v in body_paths.items()},
    }

    # 2. Seamless tileable track strip (extracted from 1 crisp dual-pad shoe in Caterpillar atlas)
    t_bc = load_image_array(os.path.join(textures_dir, "Caterpilar_Bredley_Caterpillar_BaseColor.png"), non_color=False)
    t_nm = load_image_array(os.path.join(textures_dir, "Caterpilar_Bredley_Caterpillar_Normal.png"), non_color=True)
    t_mt = load_image_array(os.path.join(textures_dir, "Caterpilar_Bredley_Caterpillar_Metallic.png"), non_color=True)
    t_rg = load_image_array(os.path.join(textures_dir, "Caterpilar_Bredley_Caterpillar_Roughness.png"), non_color=True)

    # Note: Blender img.pixels row 0 = bottom (matches our verified crop from pad_test1.png:
    # dual rubber pads + central guide bolt/pin inside x=[1206..1512], y=[258..354] wait: pad_test1
    # was y=[220..380] and showed the full dual pad cleanly centered!)
    # Refine y seam edges dynamically around row 220..380 to hit exact dark inter-link gaps
    lum = t_bc[..., :3].mean(axis=-1)
    x0, x1 = 1205, 1513
    # Search for the clean inter-link dark seam just below and above the main pad
    row_l = lum[220:380, 1220:1495].mean(axis=1)
    y_bot = 220 + int(np.argmin(row_l[10:45]) + 10)   # lower gap (~242..261)
    y_top = 220 + int(np.argmin(row_l[110:155]) + 110) # upper gap (~344..364)
    # Fallback safeguard if crop height looks odd
    if not (75 <= (y_top - y_bot) <= 130):
        y_bot, y_top = 250, 344

    # Stack 3 clean links vertically so aspect ratio (~308 x 3*(y_top-y_bot) ≈ 308 x 290) is near 1:1
    # matching track width 0.710 m vs ~0.66 m tile length!
    def build_strip(src, is_normal=False):
        crop = src[y_bot:y_top, x0:x1, :3].copy()
        crop_s = make_seamless_v_tile(crop, blend_px=4)
        stacked = np.tile(crop_s, (3, 1, 1))
        # Subtle mirror-safety on horizontal side edges? Keep crisp dark link edges; just resize cleanly.
        resized = resize_bilinear(stacked, track_size, track_size)
        if is_normal:
            resized = renormalize_normal_map(resized)
        return resized

    tbc_out = build_strip(t_bc, is_normal=False)
    tnm_out = build_strip(t_nm, is_normal=True)
    tmt_out = build_strip(t_mt, is_normal=False)
    trg_out = build_strip(t_rg, is_normal=False)

    tms_out = np.ones((track_size, track_size, 4), dtype=np.float32)
    tms_out[..., :3] = tmt_out[..., 0:1]
    tms_out[..., 3] = 1.0 - trg_out[..., 0]

    track_paths = {
        "basecolor": os.path.join(tex_out_dir, "Abrams_Track_BaseColor.png"),
        "normal": os.path.join(tex_out_dir, "Abrams_Track_Normal.png"),
        "metallic": os.path.join(tex_out_dir, "Abrams_Track_Metallic.png"),
        "roughness": os.path.join(tex_out_dir, "Abrams_Track_Roughness.png"),
        "metallic_smoothness": os.path.join(tex_out_dir, "Abrams_Track_MetallicSmoothness.png"),
    }
    save_array_png(tbc_out, track_paths["basecolor"], non_color=False, has_alpha=False)
    save_array_png(tnm_out, track_paths["normal"], non_color=True, has_alpha=False)
    save_array_png(tmt_out, track_paths["metallic"], non_color=True, has_alpha=False)
    save_array_png(trg_out, track_paths["roughness"], non_color=True, has_alpha=False)
    save_array_png(tms_out, track_paths["metallic_smoothness"], non_color=True, has_alpha=True)

    tnvec = tnm_out * 2.0 - 1.0
    tnlens = np.linalg.norm(tnvec, axis=-1)
    info["track"] = {
        "resolution": [track_size, track_size],
        "source_crop_xy": [x0, x1, y_bot, y_top],
        "links_per_tile": 3,
        "source_crop_aspect_wh": round((x1 - x0) / (3.0 * (y_top - y_bot)), 4),
        "normal_mean_len": round(float(tnlens.mean()), 4),
        "normal_min_len": round(float(tnlens.min()), 4),
        "files": {k: os.path.basename(v) for k, v in track_paths.items()},
    }

    return body_paths, track_paths, info


def make_pbr_material(name, paths, roughness_override=None):
    mat = bpy.data.materials.new(name=name)
    # Blender 5.x enables node trees by default on newly created materials
    if not mat.node_tree:
        mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (500, 0)
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (180, 0)
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    def add_tex(path, non_color, y):
        node = nt.nodes.new("ShaderNodeTexImage")
        node.location = (-360, y)
        img = bpy.data.images.load(path, check_existing=True)
        img.colorspace_settings.name = "Non-Color" if non_color else "sRGB"
        node.image = img
        return node

    bc_node = add_tex(paths["basecolor"], False, 260)
    nt.links.new(bc_node.outputs["Color"], bsdf.inputs["Base Color"])

    mt_node = add_tex(paths["metallic"], True, 0)
    nt.links.new(mt_node.outputs["Color"], bsdf.inputs["Metallic"])

    if roughness_override is not None:
        bsdf.inputs["Roughness"].default_value = float(roughness_override)
    else:
        rg_node = add_tex(paths["roughness"], True, -240)
        nt.links.new(rg_node.outputs["Color"], bsdf.inputs["Roughness"])

    nm_tex = add_tex(paths["normal"], True, -500)
    nm_node = nt.nodes.new("ShaderNodeNormalMap")
    nm_node.location = (-60, -500)
    nm_node.inputs["Strength"].default_value = 1.0
    nt.links.new(nm_tex.outputs["Color"], nm_node.inputs["Color"])
    nt.links.new(nm_node.outputs["Normal"], bsdf.inputs["Normal"])

    return mat


def object_world_stats(obj):
    if obj.type != "MESH":
        return None
    m = obj.data
    tris = sum(max(0, len(p.vertices) - 2) for p in m.polygons)
    pts = [obj.matrix_world @ v.co for v in m.vertices]
    if pts:
        mn = [round(min(p[i] for p in pts), 4) for i in range(3)]
        mx = [round(max(p[i] for p in pts), 4) for i in range(3)]
    else:
        mn, mx = [0, 0, 0], [0, 0, 0]
    return {"verts": len(m.vertices), "polys": len(m.polygons), "tris": tris, "wmin": mn, "wmax": mx}


def detach_and_world_bake(obj, target_collection):
    """Unparent object while keeping exact world vertices; reset origin to world (0,0,0) later."""
    mw = obj.matrix_world.copy()
    obj.parent = None
    obj.matrix_world = Matrix.Identity(4)
    obj.data = obj.data.copy()
    obj.data.transform(mw)
    obj.data.update()
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    target_collection.objects.link(obj)
    return obj


def triangulate_mesh(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method="BEAUTY", ngon_method="BEAUTY")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()


def set_origin_to_world_point(obj, world_pt):
    delta = Matrix.Translation(-world_pt)
    obj.data.transform(delta)
    obj.location = world_pt.copy()
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.scale = (1.0, 1.0, 1.0)
    obj.matrix_world = Matrix.Translation(world_pt)
    obj.data.update()


def parent_keep_world(child, parent):
    bpy.context.view_layer.update()
    mw = child.matrix_world.copy()
    child.parent = parent
    child.matrix_parent_inverse = parent.matrix_world.inverted()
    child.matrix_world = mw
    bpy.context.view_layer.update()


def world_bbox(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return mn, mx


def separate_tower_islands(tower_obj):
    """
    Split Abrams_Tower into (turret_obj, barrel_obj, turret_ring_center, trunnion_center, muzzle_tip)
    using welded spatial islands so zero geometry is knife-cut.
    Called while vertices are still in fresh-import world coordinates (+X fwd, +Y left, +Z up).
    """
    bm = bmesh.new()
    bm.from_mesh(tower_obj.data)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()

    par = list(range(len(bm.verts)))

    def find(x):
        while par[x] != x:
            par[x] = par[par[x]]
            x = par[x]
        return x

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            par[ra] = rb

    pos_groups = defaultdict(list)
    for v in bm.verts:
        pos_groups[(round(v.co.x * 1000), round(v.co.y * 1000), round(v.co.z * 1000))].append(v.index)
    for grp in pos_groups.values():
        for i in range(len(grp) - 1):
            union(grp[i], grp[i + 1])
    for e in bm.edges:
        union(e.verts[0].index, e.verts[1].index)

    comps = defaultdict(list)
    for v in bm.verts:
        comps[find(v.index)].append(v.index)

    barrel_comp_ids = set()
    turret_ring_ctr = None
    mantlet_bounds = None
    tube_rear_bounds = None
    muzzle_x = -1e9
    bore_y = -0.0085
    bore_z = 1.936

    for cid, vidxs in comps.items():
        xs = [bm.verts[i].co.x for i in vidxs]
        ys = [bm.verts[i].co.y for i in vidxs]
        zs = [bm.verts[i].co.z for i in vidxs]
        mnx, mxx = min(xs), max(xs)
        mny, mxy = min(ys), max(ys)
        mnz, mxz = min(zs), max(zs)

        # Turret ring base island (v=36, circular ring under turret spanning X=[1.24..3.40])
        if 30 <= len(vidxs) <= 44 and 1.9 < (mxx - mnx) < 2.4 and 1.9 < (mxy - mny) < 2.4 and mxz < 1.75:
            turret_ring_ctr = Vector(((mnx + mxx) * 0.5, (mny + mxy) * 0.5, (mnz + mxz) * 0.5))

        # Barrel + bore evacuator + MRS + coax + mantlet
        if (
            mnx >= BARREL_ISLAND_MIN_X
            and max(abs(mny), abs(mxy)) <= BARREL_ISLAND_MAX_ABS_Y
            and mnz >= BARREL_ISLAND_MIN_Z
            and mxz <= BARREL_ISLAND_MAX_Z
        ):
            barrel_comp_ids.add(cid)
            if mxx > muzzle_x:
                muzzle_x = mxx
            # Identify rear barrel tube (X=[3.96..5.20]) for exact bore centerline
            if 3.9 < mnx < 4.05 and 5.1 < mxx < 5.3:
                tube_rear_bounds = (mnx, mxx, mny, mxy, mnz, mxz)
            # Identify mantlet shield (X=[3.30..4.13])
            if 3.25 < mnx < 3.40 and 4.0 < mxx < 4.25:
                mantlet_bounds = (mnx, mxx, mny, mxy, mnz, mxz)

    if tube_rear_bounds:
        _, _, mny, mxy, mnz, mxz = tube_rear_bounds
        bore_y = (mny + mxy) * 0.5
        bore_z = (mnz + mxz) * 0.5

    if mantlet_bounds:
        trunnion_x = (mantlet_bounds[0] + mantlet_bounds[1]) * 0.5
    elif tube_rear_bounds:
        trunnion_x = tube_rear_bounds[0]
    else:
        trunnion_x = 3.72

    if turret_ring_ctr is None:
        turret_ring_ctr = Vector((2.3185, bore_y, 1.604))

    trunnion_ctr = Vector((trunnion_x, bore_y, bore_z))
    muzzle_tip = Vector((muzzle_x, bore_y, bore_z))

    # Build two separate clean meshes preserving UVs & normals
    def build_subset_mesh(name, keep_barrel):
        bm_sub = bm.copy()
        bm_sub.verts.ensure_lookup_table()
        bm_sub.faces.ensure_lookup_table()
        to_del = []
        for f in bm_sub.faces:
            is_barrel = find(f.verts[0].index) in barrel_comp_ids
            if is_barrel != keep_barrel:
                to_del.append(f)
        bmesh.ops.delete(bm_sub, geom=to_del, context="FACES")
        # Remove loose verts left behind
        loose = [v for v in bm_sub.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm_sub, geom=loose, context="VERTS")
        me = bpy.data.meshes.new(name)
        bm_sub.to_mesh(me)
        bm_sub.free()
        obj = bpy.data.objects.new(name, me)
        return obj

    turret_obj = build_subset_mesh("Turret", keep_barrel=False)
    barrel_obj = build_subset_mesh("Barrel", keep_barrel=True)
    bm.free()

    return turret_obj, barrel_obj, turret_ring_ctr, trunnion_ctr, muzzle_tip, len(barrel_comp_ids)


def re_uv_track_loop(obj, tile_length_m=0.66):
    """
    Re-UV the closed-loop track band (Abrams_CaterpillarL/R) into a seamless continuous
    1D scrolling UV strip along loop arc-length (V wraps cleanly across an integer tile count).
    Works in Blender coordinates where X = longitudinal, Y = lateral, Z = up.
    Returns (perimeter_m, v_tile_count, meters_per_tile).
    """
    me = obj.data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    bm.faces.ensure_lookup_table()

    # Determine lateral min/max (outer vs inner side edges)
    ys = [v.co.y for v in bm.verts]
    y_min, y_max = min(ys), max(ys)
    y_mid = (y_min + y_max) * 0.5
    width = max(1e-4, y_max - y_min)

    # Compute center of track loop in (X, Z) to derive monotonic perimeter angle / station ordering
    xs = [v.co.x for v in bm.verts]
    zs = [v.co.z for v in bm.verts]
    cx = (min(xs) + max(xs)) * 0.5
    cz = (min(zs) + max(zs)) * 0.5

    # Trace ONE continuous side edge chain around the outer track face perimeter:
    # Build two separate chains on side_pos (y > y_mid): outer-surface loop vs inner-surface loop.
    # For each face, we map its loop vertices to:
    #   V = exact continuous arc-length parameter along the loop (wrapping seamlessly from 0..N_tiles)
    #   U = lateral coordinate [0..1] for tread/inner faces, or [0.00..0.06] for thin side thickness faces.
    side_pos = [v for v in bm.verts if v.co.y > y_mid]
    # Approximate radial distance from local hull track centerline to split outer vs inner belt skins
    # Instead of radial heuristic (elongated oval!), trace connected tread faces facing laterally away from y_mid:
    # Actually simplest exact geometric parameterization for a clean closed oval loop:
    # Order outer-perimeter stations using the actual tread faces (faces where |normal.y| < 0.5)!
    tread_faces = [f for f in bm.faces if abs(f.normal.y) < 0.5]
    # Separate outward-facing tread vs inward-facing belt lining via dot(normal, (x-cx, 0, z-cz))
    def is_outer_face(f):
        fc = f.calc_center_median()
        radial = Vector((fc.x - cx, 0.0, fc.z - cz))
        if radial.length < 1e-4:
            return False
        return f.normal.dot(radial) > 0.0

    # Walk outward-facing tread strip to measure exact loop stations & perimeter!
    outer_edges = defaultdict(list)
    for f in tread_faces:
        if not is_outer_face(f):
            continue
        # Edges lying in X-Z plane on y > y_mid
        for e in f.edges:
            if e.verts[0].co.y > y_mid and e.verts[1].co.y > y_mid:
                outer_edges[e.verts[0].index].append(e.verts[1].index)
                outer_edges[e.verts[1].index].append(e.verts[0].index)

    # Trace closed outer edge chain starting from bottom-center
    if not outer_edges:
        raise RuntimeError(f"Could not detect outer tread loop on {obj.name}")
    start_v = min(outer_edges.keys(), key=lambda vi: (bm.verts[vi].co.z, abs(bm.verts[vi].co.x - cx)))
    ordered = [start_v]
    prev = -1
    cur = start_v
    for _ in range(len(outer_edges) + 2):
        nxts = [x for x in outer_edges[cur] if x != prev]
        if not nxts:
            break
        nxt = nxts[0]
        if nxt == start_v:
            break
        prev, cur = cur, nxt
        ordered.append(nxt)

    # Ensure consistent forward-along-ground direction (bottom tangent goes toward -X so +V scrolls forward)
    if len(ordered) >= 2:
        p0 = bm.verts[ordered[0]].co
        p1 = bm.verts[ordered[1]].co
        if (p1.x - p0.x) > 0.0:
            ordered.reverse()

    cum_s = [0.0]
    for i in range(len(ordered)):
        a = bm.verts[ordered[i]].co
        b = bm.verts[ordered[(i + 1) % len(ordered)]].co
        cum_s.append(cum_s[-1] + math.hypot(b.x - a.x, b.z - a.z))
    perimeter = cum_s[-1]
    v_tiles = max(1, int(round(perimeter / tile_length_m)))
    meters_per_tile = perimeter / v_tiles

    # Station lookup list for projecting any loop vertex (inner, outer, or side) onto arc-length s in [0, perimeter)
    station_pts = [(bm.verts[vi].co.x, bm.verts[vi].co.z, cum_s[i]) for i, vi in enumerate(ordered)]

    def nearest_s(px, pz):
        best_d2 = 1e18
        best_s = 0.0
        for sx, sz, ss in station_pts:
            d2 = (px - sx) ** 2 + (pz - sz) ** 2
            if d2 < best_d2:
                best_d2 = d2
                best_s = ss
        return best_s

    # Ensure clean single UV layer named "UVMap"
    while len(bm.loops.layers.uv) > 0:
        bm.loops.layers.uv.remove(bm.loops.layers.uv[0])
    uv_layer = bm.loops.layers.uv.new("UVMap")

    for f in bm.faces:
        s_vals = [nearest_s(lp.vert.co.x, lp.vert.co.z) for lp in f.loops]
        # Unwrap across the closed perimeter seam (0 <-> perimeter) so NO face stretches backward!
        s_ref = s_vals[0]
        unwrapped = []
        for s in s_vals:
            diff = s - s_ref
            if diff > perimeter * 0.5:
                s -= perimeter
            elif diff < -perimeter * 0.5:
                s += perimeter
            unwrapped.append(s)

        is_side = abs(f.normal.y) >= 0.5
        for lp, s in zip(f.loops, unwrapped):
            v_coord = (s / perimeter) * v_tiles
            if is_side:
                # Map side steel rim cleanly onto dark edge band [0.00..0.05]
                u_coord = 0.02 + 0.03 * ((lp.vert.co.z - min(zs)) / max(1e-3, max(zs) - min(zs)))
            else:
                u_coord = (lp.vert.co.y - y_min) / width
            lp[uv_layer].uv = (u_coord, v_coord)

    bm.to_mesh(me)
    bm.free()
    me.update()
    return perimeter, v_tiles, meters_per_tile, len(ordered)


def build_lod_copy(src_root, lod_name, collection, wheel_ratio, body_ratio, drop_return_rollers=False):
    """Duplicate articulated hierarchy cleanly into a target LOD collection and decimate per-mesh."""
    # Map old objects -> cloned objects
    clone_map = {}

    def clone_recursive(obj, parent_clone):
        if drop_return_rollers and obj.name.startswith("ReturnRoller_"):
            return
        new_obj = obj.copy()
        new_obj.name = f"{obj.name}_{lod_name}" if obj.name != "Abrams_Root" else f"Abrams_Root_{lod_name}"
        if obj.type == "MESH":
            new_obj.data = obj.data.copy()
            new_obj.data.name = f"{obj.data.name}_{lod_name}"
        collection.objects.link(new_obj)
        if parent_clone is not None:
            new_obj.parent = parent_clone
            new_obj.matrix_parent_inverse = obj.matrix_parent_inverse.copy()
            new_obj.matrix_basis = obj.matrix_basis.copy()
        else:
            new_obj.matrix_world = obj.matrix_world.copy()
        clone_map[obj] = new_obj
        for ch in obj.children:
            clone_recursive(ch, new_obj)

    clone_recursive(src_root, None)

    # Apply targeted Decimate modifiers preserving silhouettes & UVs
    deps = bpy.context.evaluated_depsgraph_get()
    for orig, cln in clone_map.items():
        if cln.type != "MESH":
            continue
        nm = orig.name
        ratio = 1.0
        if nm.startswith(("RoadWheel_", "Idler_", "Sprocket_", "ReturnRoller_")):
            ratio = wheel_ratio
        elif nm in ("Hull", "Turret", "Barrel"):
            ratio = body_ratio
        elif nm.startswith("Track_"):
            ratio = 1.0  # Keep continuous UV loop exact!
        if ratio < 0.999:
            mod = cln.modifiers.new(name="LOD_Decimate", type="DECIMATE")
            mod.decimate_type = "COLLAPSE"
            mod.ratio = ratio
            mod.use_collapse_triangulate = True
            bpy.context.view_layer.objects.active = cln
            cln.select_set(True)
            bpy.ops.object.modifier_apply(modifier=mod.name)
            cln.select_set(False)
            # Re-clean loose vertices if any
            bm = bmesh.new()
            bm.from_mesh(cln.data)
            loose = [v for v in bm.verts if not v.link_faces]
            if loose:
                bmesh.ops.delete(bm, geom=loose, context="VERTS")
            bm.to_mesh(cln.data)
            bm.free()
            cln.data.update()

    return clone_map[src_root]


def count_hierarchy_tris(root):
    verts = 0
    tris = 0
    meshes = 0
    mats = set()

    def walk(o):
        nonlocal verts, tris, meshes
        if o.type == "MESH":
            meshes += 1
            verts += len(o.data.vertices)
            tris += sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
            for ms in o.material_slots:
                if ms.material:
                    mats.add(ms.material.name)
        for c in o.children:
            walk(c)

    walk(root)
    return {"meshes": meshes, "verts": verts, "tris": tris, "materials": sorted(mats)}


def set_collection_visible(target_col, visible):
    target_col.hide_render = not visible
    target_col.hide_viewport = not visible


def create_studio_lighting_and_ground(render_col):
    # Ground plane with subtle dark matte neutral finish for shadow contact check
    bpy.ops.mesh.primitive_plane_add(size=80.0, location=(0.0, 0.0, 0.0))
    ground = bpy.context.active_object
    ground.name = "StudioGround"
    for c in list(ground.users_collection):
        c.objects.unlink(ground)
    render_col.objects.link(ground)

    gmat = bpy.data.materials.new("StudioGroundMat")
    if not gmat.node_tree:
        gmat.use_nodes = True
    bsdf = gmat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.19, 0.20, 0.21, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.88
    ground.data.materials.append(gmat)

    # Neutral bright studio world
    world = bpy.data.worlds.new("StudioWorld")
    bpy.context.scene.world = world
    if not world.node_tree:
        world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.45, 0.50, 0.56, 1.0)
        bg.inputs["Strength"].default_value = 0.85

    def add_sun(name, energy, rot_deg, color=(1.0, 0.98, 0.94)):
        ld = bpy.data.lights.new(name=name, type="SUN")
        ld.energy = energy
        ld.color = color
        ld.angle = math.radians(4.0)
        lo = bpy.data.objects.new(name=name, object_data=ld)
        lo.rotation_euler = tuple(math.radians(a) for a in rot_deg)
        render_col.objects.link(lo)

    add_sun("KeySun", 3.6, (52.0, 0.0, 215.0), (1.0, 0.97, 0.91))
    add_sun("FillSun", 1.1, (65.0, 0.0, 45.0), (0.80, 0.88, 1.0))
    add_sun("RimSun", 1.0, (42.0, 0.0, 125.0), (0.95, 0.96, 1.0))

    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.clip_start = 0.05
    cam_data.clip_end = 200.0
    cam_obj = bpy.data.objects.new("PreviewCam", cam_data)
    render_col.objects.link(cam_obj)
    bpy.context.scene.camera = cam_obj
    return cam_obj


def aim_camera(cam_obj, loc, target, lens=45.0, ortho_scale=None):
    cam_obj.location = Vector(loc)
    direction = Vector(target) - Vector(loc)
    cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    if ortho_scale is not None:
        cam_obj.data.type = "ORTHO"
        cam_obj.data.ortho_scale = ortho_scale
    else:
        cam_obj.data.type = "PERSP"
        cam_obj.data.lens = lens


def render_previews(renders_dir, col_lod0, col_lod1, col_lod2, root_lod0, root_lod1, root_lod2, body_mat, roughness_val):
    ensure_dir(renders_dir)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1280
    scene.render.resolution_y = 720
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "AgX" if "AgX" in [i.identifier for i in scene.view_settings.bl_rna.properties["view_transform"].enum_items] else "Filmic"
    scene.view_settings.exposure = 0.0
    if hasattr(scene.eevee, "taa_render_samples"):
        scene.eevee.taa_render_samples = 32

    render_col = bpy.data.collections.new("RenderStudio")
    scene.collection.children.link(render_col)
    cam = create_studio_lighting_and_ground(render_col)

    set_collection_visible(col_lod0, True)
    set_collection_visible(col_lod1, False)
    set_collection_visible(col_lod2, False)

    def shoot(filename, loc, target, lens=45.0, ortho_scale=None):
        aim_camera(cam, loc, target, lens=lens, ortho_scale=ortho_scale)
        scene.render.filepath = os.path.join(renders_dir, filename)
        bpy.ops.render.render(write_still=True)

    # Note: tank in prepared Blender space faces -Y (front ~ y=-4.0 hull / -6.1 barrel, rear ~ y=+4.0), left = +X, right = -X, up = +Z
    # 1. Hero perspective 3/4 front-left
    shoot("01_perspective_3q.png", (8.2, -9.8, 3.8), (0.0, -0.7, 1.35), lens=42.0)
    # 2. Front orthographic
    shoot("02_front.png", (0.0, -14.0, 1.7), (0.0, 0.0, 1.7), ortho_scale=8.4)
    # 3. Rear orthographic
    shoot("03_rear.png", (0.0, 14.0, 1.7), (0.0, 0.0, 1.7), ortho_scale=8.4)
    # 4. Left side profile (verify ground contact, road wheel alignment, seamless track strip!)
    shoot("04_side_left.png", (15.0, -1.0, 1.65), (0.0, -1.0, 1.65), ortho_scale=13.5)
    # 5. Top-down orthographic
    shoot("05_top.png", (0.0, -1.0, 18.0), (0.0, -1.0, 1.0), ortho_scale=14.8)
    # 6. Close-up wheels & seamless track strip
    shoot("06_closeup_wheels_track.png", (5.4, -1.6, 0.85), (1.6, -0.4, 0.55), lens=50.0)

    # 7. Articulation test: turret yawed +45 deg toward camera (front-left), barrel elevated +20 deg
    turret_piv = next(c for c in root_lod0.children if c.name == "TurretPivot")
    barrel_piv = next(c for c in turret_piv.children if c.name == "BarrelPivot")
    turret_piv.rotation_euler = (0.0, 0.0, math.radians(45.0))
    barrel_piv.rotation_euler = (math.radians(-20.0), 0.0, 0.0)
    bpy.context.view_layer.update()
    shoot("07_articulation_yaw45_elev20.png", (8.8, -10.4, 4.0), (0.0, -0.7, 1.55), lens=42.0)

    # 8. Rear-deck clearance test: turret yawed 180 deg, barrel depressed -2 deg
    turret_piv.rotation_euler = (0.0, 0.0, math.radians(180.0))
    barrel_piv.rotation_euler = (math.radians(2.0), 0.0, 0.0)
    bpy.context.view_layer.update()
    shoot("08_articulation_rear_dep2.png", (8.4, 5.2, 2.55), (0.0, 2.0, 1.65), lens=48.0)

    # Reset turret & barrel to neutral
    turret_piv.rotation_euler = (0.0, 0.0, 0.0)
    barrel_piv.rotation_euler = (0.0, 0.0, 0.0)

    # 9. LOD comparison side-by-side (LOD0 left, LOD1 center, LOD2 right)
    set_collection_visible(col_lod1, True)
    set_collection_visible(col_lod2, True)
    root_lod0.location = (-5.2, 0.0, 0.0)
    root_lod1.location = (0.0, 0.0, 0.0)
    root_lod2.location = (5.2, 0.0, 0.0)
    shoot("09_lod_comparison.png", (11.5, -16.8, 6.2), (0.0, -0.8, 1.4), lens=42.0)

    root_lod0.location = (0.0, 0.0, 0.0)
    set_collection_visible(col_lod1, False)
    set_collection_visible(col_lod2, False)

    # 10. Roughness evaluation render (0.55 comparison vs default 0.75 in 01_perspective_3q.png)
    bsdf = next(n for n in body_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Roughness"].default_value = 0.55
    shoot("10_roughness_compare_055.png", (8.2, -9.8, 3.8), (0.0, -0.7, 1.35), lens=42.0)
    bsdf.inputs["Roughness"].default_value = float(roughness_val)

    # Clean up studio collection so Abrams_Prepared.blend contains only vehicle assets
    for o in list(render_col.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.collections.remove(render_col)
    if scene.world:
        w = scene.world
        scene.world = None
        bpy.data.worlds.remove(w)
    scene.camera = None


def export_hierarchy_fbx(root_obj, out_path, strip_suffix=""):
    """
    Export hierarchy in clean Unity Y-up coordinates with ZERO root -90X rotation hack:
      1. Clone hierarchy so Abrams_Prepared.blend stays standard Blender Z-up (-Y forward).
      2. Transform every mesh vertex and pivot offset by Rx(-90 deg):
           Blender (x, y, z) -> FBX (x, z, -y) [up=+Y, fwd=-Z, left=+X]
         which Unity's RH->LH importer reads natively as:
           (+Z forward, +Y up, +X right, -X left) with localRotation=(0,0,0) on EVERY node!
      3. Strip any _LOD1/_LOD2 suffixes cleanly so Unity logs zero inconsistent-LOD warnings.
    """
    bpy.ops.object.select_all(action="DESELECT")
    rx_neg90 = Matrix.Rotation(math.radians(-90.0), 4, "X")
    clones = []
    clone_map = {}
    saved_names = []

    def clone_rec(orig, parent_clone):
        # Compute aligned world position in FBX Y-up space
        w_pos = rx_neg90 @ orig.matrix_world.translation
        new_obj = orig.copy()
        new_obj.parent = None
        new_obj.matrix_parent_inverse = Matrix.Identity(4)
        new_obj.data = orig.data.copy() if orig.type == "MESH" else None
        if new_obj.type == "MESH":
            # Transform vertices directly into Y-up space relative to pivot (rotation-only rx_neg90)
            new_obj.data.transform(rx_neg90)
            new_obj.data.update()
        new_obj.location = (0.0, 0.0, 0.0)
        new_obj.rotation_euler = (0.0, 0.0, 0.0)
        new_obj.scale = (1.0, 1.0, 1.0)
        bpy.context.scene.collection.objects.link(new_obj)
        clones.append((orig, new_obj, w_pos))
        clone_map[orig] = new_obj
        if parent_clone is not None:
            new_obj.parent = parent_clone
        for ch in orig.children:
            clone_rec(ch, new_obj)

    clone_rec(root_obj, None)
    # Assign exact local translations relative to parent in Y-up space (rotation strictly 0,0,0!)
    for orig, cln, w_pos in clones:
        if orig.parent is None or orig.parent not in clone_map:
            cln.location = w_pos
        else:
            p_wpos = rx_neg90 @ orig.parent.matrix_world.translation
            cln.location = w_pos - p_wpos

    # Rename clones cleanly (temporarily moving colliding existing names aside)
    target_names = {}
    for orig, cln, _ in clones:
        nm = orig.name[: -len(strip_suffix)] if (strip_suffix and orig.name.endswith(strip_suffix)) else orig.name
        target_names[cln] = nm
    reserved = set(target_names.values())
    try:
        for obj in list(bpy.data.objects):
            if obj not in target_names and obj.name in reserved:
                saved_names.append((obj, obj.name))
                obj.name = f"__IF_TMP_{len(saved_names)}_{obj.name}"
        for cln, nm in target_names.items():
            cln.name = nm

        bpy.ops.object.select_all(action="DESELECT")
        for cln in target_names:
            cln.select_set(True)

        bpy.ops.export_scene.fbx(
            filepath=out_path,
            use_selection=True,
            global_scale=1.0,
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_ALL",
            axis_forward="-Z",
            axis_up="Y",
            use_space_transform=False,
            bake_space_transform=False,
            object_types={"EMPTY", "MESH"},
            use_mesh_modifiers=True,
            mesh_smooth_type="FACE",
            use_tspace=True,
            add_leaf_bones=False,
            bake_anim=False,
            path_mode="RELATIVE",
            embed_textures=False,
        )
    finally:
        for cln in list(target_names.keys()):
            me = cln.data if cln.type == "MESH" else None
            bpy.data.objects.remove(cln, do_unlink=True)
            if me is not None and me.users == 0:
                bpy.data.meshes.remove(me)
        for obj, orig_nm in reversed(saved_names):
            obj.name = orig_nm
        bpy.ops.object.select_all(action="DESELECT")


def main():
    args = parse_args()
    input_fbx = os.path.abspath(args.input_fbx)
    textures_dir = os.path.abspath(args.textures_dir)
    out_dir = ensure_dir(os.path.abspath(args.output_dir))
    tex_out_dir = ensure_dir(os.path.join(out_dir, "Textures"))
    renders_dir = ensure_dir(os.path.join(out_dir, "Renders"))

    print(f"=== IronFrontier Abrams Prep Pipeline (Blender {bpy.app.version_string}) ===")
    print(f"  Input FBX:  {input_fbx}")
    print(f"  Textures:   {textures_dir}")
    print(f"  Output Dir: {out_dir}")
    print(f"  Roughness:  {args.roughness_value}")

    # Step 1: Build optimized textures & seamless track strip
    body_tex_paths, track_tex_paths, tex_info = prepare_textures(
        textures_dir, tex_out_dir, args.hull_tex_size, args.track_tex_size, args.roughness_value
    )

    # Step 2: Reset scene and import original FBX fresh
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0

    bpy.ops.import_scene.fbx(filepath=input_fbx)

    before_stats = {"objects": len(bpy.data.objects), "meshes": 0, "verts": 0, "tris": 0, "materials": []}
    before_mats = set()
    for o in bpy.data.objects:
        if o.type == "MESH":
            st = object_world_stats(o)
            before_stats["meshes"] += 1
            before_stats["verts"] += st["verts"]
            before_stats["tris"] += st["tris"]
            for ms in o.material_slots:
                if ms.material:
                    before_mats.add(ms.material.name)
    before_stats["materials"] = sorted(before_mats)

    # Collect raw world bounds of Hull & tracks before transformation
    hull_raw = bpy.data.objects["Abrams_Hull"]
    hull_mn, hull_mx = world_bbox(hull_raw)
    cat_l_raw = bpy.data.objects["Abrams_CaterpillarL"]
    cat_l_mn, _ = world_bbox(cat_l_raw)
    # Shift so hull center is X=0, Y=0 and track bottom sits on Z=0
    hull_mid_x = (hull_mn.x + hull_mx.x) * 0.5
    hull_mid_y = (hull_mn.y + hull_mx.y) * 0.5
    ground_z = cat_l_mn.z
    shift_vec = Vector((-hull_mid_x, -hull_mid_y, -ground_z))
    # Rotate -90 deg around Z: raw +X fwd -> -Y fwd (Unity +Z via FBX axis_forward=-Z), raw +Y left -> +X (Unity -X)
    rot_m = Matrix.Rotation(math.radians(-90.0), 4, "Z")
    align_m = rot_m @ Matrix.Translation(shift_vec)

    # Create clean PBR materials
    body_mat = make_pbr_material("Mat_Abrams_Body", body_tex_paths, roughness_override=args.roughness_value)
    track_mat = make_pbr_material("Mat_Abrams_Track", track_tex_paths, roughness_override=None)

    col_lod0 = bpy.data.collections.new("LOD0")
    col_lod1 = bpy.data.collections.new("LOD1")
    col_lod2 = bpy.data.collections.new("LOD2")
    scene.collection.children.link(col_lod0)
    scene.collection.children.link(col_lod1)
    scene.collection.children.link(col_lod2)

    # Helper to detach raw objects into world-baked meshes before building hierarchy
    def grab_world(name):
        return detach_and_world_bake(bpy.data.objects[name], col_lod0)

    hull_obj = grab_world("Abrams_Hull")
    armor_obj = grab_world("Abrams_HullArmor")
    tower_obj = grab_world("Abrams_Tower")
    cat_l_obj = grab_world("Abrams_CaterpillarL")
    cat_r_obj = grab_world("Abrams_CaterpillarR")

    # Road wheels (6/side, front->rear: Rollers2..7), Idler (Rollers1), Sprocket (MainRoller), ReturnRollers (1..3)
    wheel_specs = []
    for side, r_prefix in (("L", "Abrams_Rollers"), ("R", "Abrams_RollersR")):
        for idx, orig_n in enumerate(range(2, 8), start=1):
            raw_nm = f"{r_prefix}{orig_n}" if side == "R" else f"{r_prefix}{orig_n}L"
            wheel_specs.append((f"RoadWheel_{side}_{idx:02d}", grab_world(raw_nm), "road_wheel", side, idx - 1))
        idler_raw = "Abrams_Rollers1L" if side == "L" else "Abrams_RollersR1"
        wheel_specs.append((f"Idler_{side}", grab_world(idler_raw), "idler", side, -1))
        sprocket_raw = f"M1A2_MainRoller{side}"
        wheel_specs.append((f"Sprocket_{side}", grab_world(sprocket_raw), "sprocket", side, -1))
        for rr in range(1, 4):
            wheel_specs.append((f"ReturnRoller_{side}_{rr:02d}", grab_world(f"Abrams_LittleRollers{rr}{side}"), "return_roller", side, rr - 1))

    # Delete obsolete raw stubs & frozen shoe meshes
    for dead_name in ("Abrams_CaterpillarCurveL", "Abrams_CaterpillarCurveR", "Abrams_CaterpillarAnimL", "Abrams_CaterpillarAnimR"):
        if dead_name in bpy.data.objects:
            bpy.data.objects.remove(bpy.data.objects[dead_name], do_unlink=True)

    # Separate barrel islands from tower BEFORE applying align_m (while in verified raw coords)
    turret_obj, barrel_obj, turret_ring_raw, trunnion_raw, muzzle_raw, barrel_island_count = separate_tower_islands(tower_obj)
    bpy.data.objects.remove(tower_obj, do_unlink=True)
    col_lod0.objects.link(turret_obj)
    col_lod0.objects.link(barrel_obj)

    # Re-UV both tracks BEFORE align_m (while X=fwd, Y=left, Z=up)
    perim_l, tiles_l, mpt_l, st_l = re_uv_track_loop(cat_l_obj, tile_length_m=0.66)
    perim_r, tiles_r, mpt_r, st_r = re_uv_track_loop(cat_r_obj, tile_length_m=0.66)
    cat_l_obj.name = "Track_L"
    cat_r_obj.name = "Track_R"

    # Join Hull + HullArmor into single clean Hull mesh
    bpy.ops.object.select_all(action="DESELECT")
    hull_obj.select_set(True)
    armor_obj.select_set(True)
    bpy.context.view_layer.objects.active = hull_obj
    bpy.ops.object.join()
    hull_obj.name = "Hull"
    hull_obj.data.name = "Hull_Mesh"
    bpy.ops.object.select_all(action="DESELECT")

    # Apply alignment transform (center hull, zero track bottom, -Y forward) to ALL meshes + key pivot points
    all_lod0_meshes = [hull_obj, turret_obj, barrel_obj, cat_l_obj, cat_r_obj] + [ws[1] for ws in wheel_specs]
    for obj in all_lod0_meshes:
        obj.data.transform(align_m)
        obj.data.update()
        triangulate_mesh(obj)

    # Assign clean materials (exactly 2 material slots across the entire tank!)
    for obj in all_lod0_meshes:
        obj.data.materials.clear()
        if obj in (cat_l_obj, cat_r_obj):
            obj.data.materials.append(track_mat)
        else:
            obj.data.materials.append(body_mat)

    # Transform key pivots into aligned coordinates
    turret_piv_pos = align_m @ turret_ring_raw
    trunnion_piv_pos = align_m @ trunnion_raw
    muzzle_piv_pos = align_m @ muzzle_raw

    # Build clean articulated hierarchy
    root = bpy.data.objects.new("Abrams_Root", None)
    root.empty_display_type = "ARROWS"
    root.empty_display_size = 1.0
    col_lod0.objects.link(root)

    parent_keep_world(hull_obj, root)
    parent_keep_world(cat_l_obj, root)
    parent_keep_world(cat_r_obj, root)

    turret_pivot = bpy.data.objects.new("TurretPivot", None)
    turret_pivot.empty_display_type = "CIRCLE"
    turret_pivot.empty_display_size = 1.1
    turret_pivot.location = turret_piv_pos
    col_lod0.objects.link(turret_pivot)
    parent_keep_world(turret_pivot, root)

    set_origin_to_world_point(turret_obj, turret_piv_pos)
    parent_keep_world(turret_obj, turret_pivot)

    barrel_pivot = bpy.data.objects.new("BarrelPivot", None)
    barrel_pivot.empty_display_type = "PLAIN_AXES"
    barrel_pivot.empty_display_size = 0.6
    barrel_pivot.location = trunnion_piv_pos
    col_lod0.objects.link(barrel_pivot)
    parent_keep_world(barrel_pivot, turret_pivot)

    set_origin_to_world_point(barrel_obj, trunnion_piv_pos)
    parent_keep_world(barrel_obj, barrel_pivot)

    muzzle_pt = bpy.data.objects.new("MuzzlePoint", None)
    muzzle_pt.empty_display_type = "SPHERE"
    muzzle_pt.empty_display_size = 0.15
    muzzle_pt.location = muzzle_piv_pos
    col_lod0.objects.link(muzzle_pt)
    parent_keep_world(muzzle_pt, barrel_pivot)

    wheels_l_grp = bpy.data.objects.new("Wheels_L", None)
    wheels_r_grp = bpy.data.objects.new("Wheels_R", None)
    col_lod0.objects.link(wheels_l_grp)
    col_lod0.objects.link(wheels_r_grp)
    parent_keep_world(wheels_l_grp, root)
    parent_keep_world(wheels_r_grp, root)

    wheel_manifest = []
    for clean_nm, wobj, role, side, sim_idx in wheel_specs:
        wobj.name = clean_nm
        wobj.data.name = f"{clean_nm}_Mesh"
        mn, mx = world_bbox(wobj)
        ctr = (mn + mx) * 0.5
        radius = max((mx.y - mn.y) * 0.5, (mx.z - mn.z) * 0.5)
        set_origin_to_world_point(wobj, ctr)
        parent_keep_world(wobj, wheels_l_grp if side == "L" else wheels_r_grp)
        wheel_manifest.append({
            "name": clean_nm,
            "role": role,
            "side": side,
            "sim_wheel_index": sim_idx,
            "blender_center_m": [round(ctr.x, 4), round(ctr.y, 4), round(ctr.z, 4)],
            "unity_approx_center_m": [round(-ctr.x, 4), round(ctr.z, 4), round(-ctr.y, 4)],
            "radius_m": round(radius, 4),
            "width_m": round(mx.x - mn.x, 4),
        })

    # Clean unused materials/images/meshes from imported FBX
    for mat in list(bpy.data.materials):
        if mat.name not in ("Mat_Abrams_Body", "Mat_Abrams_Track"):
            bpy.data.materials.remove(mat, do_unlink=True)
    for img in list(bpy.data.images):
        if img.users == 0:
            bpy.data.images.remove(img)
    for me in list(bpy.data.meshes):
        if me.users == 0:
            bpy.data.meshes.remove(me)

    bpy.context.view_layer.update()

    # Step 3: Build LOD1 (~8,000-9,500 tris) and LOD2 (~3,500-4,500 tris)
    root_lod1 = build_lod_copy(root, "LOD1", col_lod1, wheel_ratio=0.55, body_ratio=0.88, drop_return_rollers=False)
    root_lod2 = build_lod_copy(root, "LOD2", col_lod2, wheel_ratio=0.22, body_ratio=0.58, drop_return_rollers=True)
    bpy.context.view_layer.update()

    # Enforce hard budgets
    lod0_stats = count_hierarchy_tris(root)
    lod1_stats = count_hierarchy_tris(root_lod1)
    lod2_stats = count_hierarchy_tris(root_lod2)

    print(f"  LOD0: {lod0_stats}")
    print(f"  LOD1: {lod1_stats}")
    print(f"  LOD2: {lod2_stats}")

    assert lod0_stats["tris"] <= 20000, f"LOD0 exceeded 20k tris: {lod0_stats['tris']}"
    assert len(lod0_stats["materials"]) <= 4, f"Too many materials: {lod0_stats['materials']}"

    # Overall aligned hull + full vehicle dimensions in Unity coords (X right, Y up, Z forward)
    hull_a_mn, hull_a_mx = world_bbox(hull_obj)
    all_pts = []
    for o in all_lod0_meshes:
        all_pts.extend([o.matrix_world @ v.co for v in o.data.vertices])
    v_mn = Vector((min(p.x for p in all_pts), min(p.y for p in all_pts), min(p.z for p in all_pts)))
    v_mx = Vector((max(p.x for p in all_pts), max(p.y for p in all_pts), max(p.z for p in all_pts)))
    t_mn, t_mx = world_bbox(turret_obj)
    b_mn, b_mx = world_bbox(barrel_obj)

    # Note rear deck clearance check directly on aligned mesh!
    rear_deck_z = max(p.z for p in (hull_obj.matrix_world @ v.co for v in hull_obj.data.vertices) if p.y > 1.2)
    barrel_bot_offset_from_piv = b_mn.z - trunnion_piv_pos.z
    # Rear tip horizontal reach behind turret ring when turned 180 deg
    rear_barrel_tip_y = turret_piv_pos.y + (turret_piv_pos.y - b_mn.y)
    # Test minimum Y & Z of barrel over rear hull deck at -2 deg vs -8 deg
    def barrel_min_z_over_deck(dep_deg):
        rad = math.radians(dep_deg)
        # Rotate barrel vertices by +180 deg Z around turret_piv, then dep_deg downward pitch around trunnion
        min_z = 1e9
        for v in barrel_obj.data.vertices:
            wp = barrel_obj.matrix_world @ v.co
            rel = wp - trunnion_piv_pos
            # pitch downward: -Y moves downward (-Z)
            ny = rel.y * math.cos(rad) + rel.z * math.sin(rad)
            nz = -rel.y * math.sin(rad) + rel.z * math.cos(rad)
            # spin 180 around turret ring Z
            p2 = trunnion_piv_pos + Vector((rel.x, ny, nz))
            p_rear = Vector((2 * turret_piv_pos.x - p2.x, 2 * turret_piv_pos.y - p2.y, p2.z))
            if p_rear.y <= hull_a_mx.y:  # over hull deck
                if p_rear.z < min_z:
                    min_z = p_rear.z
        return min_z

    clr_neg8 = barrel_min_z_over_deck(-8.0) - rear_deck_z
    clr_neg2 = barrel_min_z_over_deck(-2.0) - rear_deck_z
    clr_0 = barrel_min_z_over_deck(0.0) - rear_deck_z

    # Step 4: Save Abrams_Prepared.blend first, then convert image paths to relative and re-save
    set_collection_visible(col_lod0, True)
    set_collection_visible(col_lod1, False)
    set_collection_visible(col_lod2, False)
    blend_out = os.path.join(out_dir, "Abrams_Prepared.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_out)
    bpy.ops.file.make_paths_relative()
    bpy.ops.wm.save_as_mainfile(filepath=blend_out)

    # Step 5: Export candidate FBX files (LOD0, LOD1, LOD2)
    set_collection_visible(col_lod1, True)
    set_collection_visible(col_lod2, True)
    fbx_lod0 = os.path.join(out_dir, "Abrams_LOD0.fbx")
    fbx_lod1 = os.path.join(out_dir, "Abrams_LOD1.fbx")
    fbx_lod2 = os.path.join(out_dir, "Abrams_LOD2.fbx")
    export_hierarchy_fbx(root, fbx_lod0)
    export_hierarchy_fbx(root_lod1, fbx_lod1, strip_suffix="_LOD1")
    export_hierarchy_fbx(root_lod2, fbx_lod2, strip_suffix="_LOD2")
    set_collection_visible(col_lod1, False)
    set_collection_visible(col_lod2, False)

    # Step 6: Render multi-angle previews (EEVEE)
    rendered_files = []
    if not args.no_renders:
        render_previews(renders_dir, col_lod0, col_lod1, col_lod2, root, root_lod1, root_lod2, body_mat, args.roughness_value)
        rendered_files = sorted(f for f in os.listdir(renders_dir) if f.endswith(".png"))
        # Re-save blend clean (without RenderStudio leftovers)
        bpy.ops.wm.save_as_mainfile(filepath=blend_out)

    # Step 7: Write reproducible manifest JSON
    outputs_to_hash = [blend_out, fbx_lod0, fbx_lod1, fbx_lod2] + list(body_tex_paths.values()) + list(track_tex_paths.values())
    checksums = {os.path.relpath(p, out_dir): {"bytes": os.path.getsize(p), "sha256": sha256_file(p)} for p in outputs_to_hash}

    # Estimated VRAM (explicitly marked ESTIMATED — BC7 / ASTC 6x6 w/ mipmaps = ~1.0 B/px * 1.333)
    hpx = args.hull_tex_size ** 2
    tpx = args.track_tex_size ** 2
    est_bc7_body_mib = (3 * hpx * 1.0 * (4.0 / 3.0)) / (1024 ** 2)
    est_bc7_track_mib = (3 * tpx * 1.0 * (4.0 / 3.0)) / (1024 ** 2)
    est_uncomp_mib = (3 * (hpx + tpx) * 4.0 * (4.0 / 3.0)) / (1024 ** 2)

    manifest = {
        "blender_version": bpy.app.version_string,
        "input_fbx_sha256": sha256_file(input_fbx),
        "scale_policy": "Option A (1:1 original proportions, 1 Blender unit = 1 m)",
        "axis_export": {"forward": "-Z", "up": "Y", "blender_tank_forward": "-Y", "unity_tank_forward": "+Z"},
        "before_stats": before_stats,
        "after_stats": {"LOD0": lod0_stats, "LOD1": lod1_stats, "LOD2": lod2_stats},
        "material_slots": lod0_stats["materials"],
        "barrel_islands_separated": barrel_island_count,
        "track_uv_mapping": {
            "L": {"perimeter_m": round(perim_l, 4), "v_tile_count": tiles_l, "meters_per_tile": round(mpt_l, 4), "stations": st_l},
            "R": {"perimeter_m": round(perim_r, 4), "v_tile_count": tiles_r, "meters_per_tile": round(mpt_r, 4), "stations": st_r},
        },
        "dimensions_unity_m": {
            "hull_width_x": round(hull_a_mx.x - hull_a_mn.x, 4),
            "hull_length_z": round(hull_a_mx.y - hull_a_mn.y, 4),
            "hull_height_min_y": round(hull_a_mn.z, 4),
            "hull_height_max_y": round(hull_a_mx.z, 4),
            "overall_width_x": round(v_mx.x - v_mn.x, 4),
            "overall_length_z": round(v_mx.y - v_mn.y, 4),
            "overall_height_y": round(v_mx.z - v_mn.z, 4),
            "turret_roof_max_y": round(max(p.z for p in (turret_obj.matrix_world @ v.co for v in turret_obj.data.vertices) if p.z < 2.8), 4),
            "turret_antenna_max_y": round(t_mx.z, 4),
            "front_barrel_overhang_past_hull_m": round(hull_a_mn.y - v_mn.y, 4),
            "rear_barrel_overhang_180deg_m": round(rear_barrel_tip_y - hull_a_mx.y, 4),
        },
        "pivots_unity_approx_m": {
            "TurretPivot": [round(-turret_piv_pos.x, 4), round(turret_piv_pos.z, 4), round(-turret_piv_pos.y, 4)],
            "BarrelPivot": [round(-trunnion_piv_pos.x, 4), round(trunnion_piv_pos.z, 4), round(-trunnion_piv_pos.y, 4)],
            "MuzzlePoint": [round(-muzzle_piv_pos.x, 4), round(muzzle_piv_pos.z, 4), round(-muzzle_piv_pos.y, 4)],
        },
        "rear_deck_clearance_check_m": {
            "rear_deck_max_y": round(rear_deck_z, 4),
            "barrel_bottom_rel_pivot_y": round(barrel_bot_offset_from_piv, 4),
            "clearance_at_neg8_deg": round(clr_neg8, 4),
            "clearance_at_neg2_deg": round(clr_neg2, 4),
            "clearance_at_0_deg": round(clr_0, 4),
        },
        "wheels": wheel_manifest,
        "textures": tex_info,
        "memory_estimates_mib": {
            "status": "ESTIMATED (Unity runtime memory not yet measured)",
            "compressed_bc7_astc_with_mips_body": round(est_bc7_body_mib, 2),
            "compressed_bc7_astc_with_mips_track": round(est_bc7_track_mib, 2),
            "compressed_bc7_astc_with_mips_total": round(est_bc7_body_mib + est_bc7_track_mib, 2),
            "uncompressed_rgba8_with_mips_staging": round(est_uncomp_mib, 2),
        },
        "renders": rendered_files,
        "outputs": checksums,
    }
    manifest_path = os.path.join(out_dir, "prep_manifest.json")
    with open(manifest_path, "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2)
    print(f"=== COMPLETE -> {manifest_path} ===")


if __name__ == "__main__":
    main()
