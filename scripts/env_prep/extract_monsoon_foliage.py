#!/usr/bin/env python3
"""
IronFrontier IF-014 CP5 — Selective Foliage & Scrap Asset Extractor for Operation Monsoon.

Extracts ONLY approved, zero-cost, owner-supplied assets (already licensed under Standard Unity
Asset Store EULA and recorded in templates/ASSET_REGISTER.csv as IF-ASSET-009 & IF-ASSET-010):
  From Japanese Garden 2 Free.unitypackage:
    - Sakura Summer broadleaf cutout trees (Big_01, Mid_01, Mid_05, Small_01)
    - BlackPine Green branching conifers (Big_01, Mid_01, Small_02)
    - Boxwood Spring shrub cluster (01)
    - PaintedFern Spring fern cluster (01)
    - Rock A_03 (LOD0/LOD1)
    - Only referenced albedo/normal PNGs (downsampled to 1024px leaves, 512px bark!)
    - Strips BroccoTreeController script references & removes opaque billboard LOD_3 usage at builder time
  From Metal and Concrete Barriers.unitypackage:
    - Metal_Element_1/2/3/4.fbx (construction rebar/scrap elements)

Writes raw SHA-256 provenance to IronFrontier-Assets/Env/if014_cp5_monsoon_extract_manifest.json.
Never modifies source archives. Zero downloads. Zero vendor scripts imported.
"""

import hashlib
import json
import os
import re
import subprocess
import tarfile
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
JG_PKG = REPO_ROOT / "IronFrontier-Assets" / "Env" / "UnityStore" / "Bamboo" / "Japanese Garden 2 Free.unitypackage"
BAR_PKG = REPO_ROOT / "IronFrontier-Assets" / "Env" / "UnityStore" / "Barriers" / "Metal and Concrete Barriers.unitypackage"
RAW_STAGE = REPO_ROOT / "IronFrontier-Assets" / "Env" / "OperationMonsoonStage"
OUT_ROOT = REPO_ROOT / "Game" / "Assets" / "IronFrontier" / "Environments" / "OperationMonsoon" / "Imported"

JG_WANT = {
    # Prefabs (embedded LOD_0/1/2 meshes)
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Trees/Sakura/Tree_Sakura_Big_Summer_01.prefab": "Prefabs/Tree_Sakura_Big_Summer_01.prefab",
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Trees/Sakura/Tree_Sakura_Mid_Summer_01.prefab": "Prefabs/Tree_Sakura_Mid_Summer_01.prefab",
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Trees/Sakura/Tree_Sakura_Mid_Summer_05.prefab": "Prefabs/Tree_Sakura_Mid_Summer_05.prefab",
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Trees/Sakura/Tree_Sakura_Small_Summer_01.prefab": "Prefabs/Tree_Sakura_Small_Summer_01.prefab",
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Trees/BlackPine/Tree_BlackPine_Big_Green_01.prefab": "Prefabs/Tree_BlackPine_Big_Green_01.prefab",
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Trees/BlackPine/Tree_BlackPine_Mid_Green_01.prefab": "Prefabs/Tree_BlackPine_Mid_Green_01.prefab",
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Trees/BlackPine/Tree_BlackPine_Small_Green_02.prefab": "Prefabs/Tree_BlackPine_Small_Green_02.prefab",
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Plants/Boxwood/Plant_Boxwood_Spring_01.prefab": "Prefabs/Plant_Boxwood_Spring_01.prefab",
    "Assets/Waldemarst/FreeJapaneseGarden/Prefabs/Plants/PaintedFern/Plant_PaintedFern_Spring_01.prefab": "Prefabs/Plant_PaintedFern_Spring_01.prefab",
    # Extra Rock
    "Assets/Waldemarst/FreeJapaneseGarden/Models/Misc/Rocks/FJG_Rock_A_03_LOD0.fbx": "Rocks/FJG_Rock_A_03_LOD0.fbx",
    "Assets/Waldemarst/FreeJapaneseGarden/Models/Misc/Rocks/FJG_Rock_A_03_LOD1.fbx": "Rocks/FJG_Rock_A_03_LOD1.fbx",
    # Textures (albedo + normal only; resized to 1024 / 512 for lean GPU memory)
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Trees/Sakura_Summer_001/T_FJG_Sakura_Summer_001_Atlas_Albedo.png": "Textures/sakura_summer_leaf_albedo.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Trees/Sakura_Summer_001/T_FJG_Sakura_Summer_001_Atlas_Normals.png": "Textures/sakura_summer_leaf_normal.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Trees/T_FJG_Tree_Sakura_Bark_A_Albedo.png": "Textures/sakura_bark_albedo.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Trees/T_FJG_Tree_Sakura_Bark_A_Normal.png": "Textures/sakura_bark_normal.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Trees/BlackPine_Green_001/T_FJG_BlackPine_Green_001_Atlas_Albedo.png": "Textures/blackpine_leaf_albedo.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Trees/BlackPine_Green_001/T_FJG_BlackPine_Green_001_Atlas_Normal.png": "Textures/blackpine_leaf_normal.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Trees/T_FJG_Tree_BlackPine_Bark_Albedo.png": "Textures/blackpine_bark_albedo.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Trees/T_FJG_Tree_BlackPine_Bark_Normal.png": "Textures/blackpine_bark_normal.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Plants/Boxwood_Spring_001/T_FJG_Boxwood_Spring_000_Atlas_Albedo.png": "Textures/boxwood_leaf_albedo.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Plants/Boxwood_Spring_001/T_FJG_Boxwood_Spring_000_Atlas_Normals.png": "Textures/boxwood_leaf_normal.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Plants/PaintedFern_Spring_001/T_FJG_PaintedFern_Spring_001_Atlas_Albedo.png": "Textures/fern_leaf_albedo.png",
    "Assets/Waldemarst/FreeJapaneseGarden/Textures/Plants/PaintedFern_Spring_001/T_FJG_PaintedFern_Spring_001_Atlas_Normals.png": "Textures/fern_leaf_normal.png",
}

BAR_WANT = {
    "Assets/Abandoned World/Metal and Concrete Barrier/Meshes/Metal_Element_1.fbx": "Scrap/Metal_Element_1.fbx",
    "Assets/Abandoned World/Metal and Concrete Barrier/Meshes/Metal_Element_2.fbx": "Scrap/Metal_Element_2.fbx",
    "Assets/Abandoned World/Metal and Concrete Barrier/Meshes/Metal_Element_3.fbx": "Scrap/Metal_Element_3.fbx",
    "Assets/Abandoned World/Metal and Concrete Barrier/Meshes/Metal_Element_4.fbx": "Scrap/Metal_Element_4.fbx",
}

# Remove BroccoTreeController MonoBehaviour script blocks from prefabs so zero missing-script warnings ever fire
BROCCO_GUID = "78a31a250215e9c0594b33e767459729"


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def strip_brocco_script(yaml_text: str) -> str:
    # Split Unity YAML documents on '--- !u!' preserving exact mesh/GameObject/Transform docs
    # Replace MonoBehaviour components referencing BROCCO_GUID with disabled placeholder removal or drop reference
    docs = re.split(r"(?=^--- !u!)", yaml_text, flags=re.M)
    removed_ids = set()
    kept = []
    for d in docs:
        if d.startswith("--- !u!114 ") and BROCCO_GUID in d:
            m = re.match(r"^--- !u!114 &(-?\d+)", d)
            if m:
                removed_ids.add(m.group(1))
            continue
        kept.append(d)
    joined = "".join(kept)
    for rid in removed_ids:
        # Remove dangling component entry from GameObject m_Component list
        joined = re.sub(rf"\n\s*-\s*component:\s*\{{fileID:\s*{re.escape(rid)}\}}", "", joined)
    return joined


def resize_png_if_needed(src: Path, dst: Path, max_dim: int):
    dst.parent.mkdir(parents=True, exist_ok=True)
    subprocess.run(
        ["sips", "-Z", str(max_dim), "-s", "format", "png", str(src), "--out", str(dst)],
        check=True,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    )


def extract_package(pkg_path: Path, want_map: dict, manifest_entries: list, pkg_label: str):
    if not pkg_path.exists():
        raise FileNotFoundError(f"Package not found: {pkg_path}")
    print(f"Scanning {pkg_path.name} ({len(want_map)} wanted items)...")
    with tarfile.open(pkg_path, "r:gz") as tf:
        members_by_guid = {}
        guid_for_path = {}
        for m in tf.getmembers():
            parts = m.name.split("/")
            if len(parts) == 2:
                g, k = parts
                members_by_guid.setdefault(g, {})[k] = m
                if k == "pathname":
                    p = tf.extractfile(m).read().decode("utf-8", "replace").splitlines()[0].strip()
                    if p in want_map:
                        guid_for_path[p] = g

        missing = set(want_map.keys()) - set(guid_for_path.keys())
        if missing:
            print(f"  WARNING missing {len(missing)} items: {sorted(missing)}")

        for pkg_rel, out_rel in want_map.items():
            g = guid_for_path.get(pkg_rel)
            if not g or "asset" not in members_by_guid.get(g, {}):
                continue
            raw_bytes = tf.extractfile(members_by_guid[g]["asset"]).read()
            stage_file = RAW_STAGE / pkg_label / out_rel
            stage_file.parent.mkdir(parents=True, exist_ok=True)
            stage_file.write_bytes(raw_bytes)
            src_sha = hashlib.sha256(raw_bytes).hexdigest()

            out_file = OUT_ROOT / out_rel
            out_file.parent.mkdir(parents=True, exist_ok=True)

            if out_rel.endswith(".png"):
                # Leaf atlases: 1024px (crisp cutout detail); bark: 512px (saves huge VRAM)
                max_dim = 512 if "bark" in out_rel.lower() else 1024
                resize_png_if_needed(stage_file, out_file, max_dim)
            elif out_rel.endswith(".prefab"):
                cleaned = strip_brocco_script(raw_bytes.decode("utf-8", "replace"))
                out_file.write_text(cleaned, encoding="utf-8")
            else:
                out_file.write_bytes(raw_bytes)

            out_sha = sha256_file(out_file)
            manifest_entries.append({
                "sourcePackage": pkg_path.name,
                "sourceInternalPath": pkg_rel,
                "sourceGuid": g,
                "sourceSha256": src_sha,
                "sourceBytes": len(raw_bytes),
                "outputPath": str(out_file.relative_to(REPO_ROOT)),
                "outputSha256": out_sha,
                "outputBytes": out_file.stat().st_size,
            })
            print(f"  OK {out_rel:44s} ({len(raw_bytes)/1048576:5.2f} MB -> {out_file.stat().st_size/1048576:5.2f} MB)")


def main():
    OUT_ROOT.mkdir(parents=True, exist_ok=True)
    RAW_STAGE.mkdir(parents=True, exist_ok=True)
    entries = []
    extract_package(JG_PKG, JG_WANT, entries, "JapaneseGarden")
    extract_package(BAR_PKG, BAR_WANT, entries, "Barriers")

    total_out = sum(e["outputBytes"] for e in entries)
    manifest = {
        "milestone": "IF-014-CP5",
        "purpose": "Operation Monsoon cutout foliage & construction scrap derivatives",
        "entries": entries,
        "totalOutputBytes": total_out,
        "totalOutputMiB": round(total_out / 1048576.0, 2),
    }
    manifest_path = REPO_ROOT / "IronFrontier-Assets" / "Env" / "if014_cp5_monsoon_extract_manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print(f"\nDONE: {len(entries)} assets extracted/prepared, total={total_out/1048576.0:.2f} MiB -> {manifest_path}")


if __name__ == "__main__":
    main()

