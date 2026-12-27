#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
BLENDER_BIN="${BLENDER_BIN:-/Applications/Blender.app/Contents/MacOS/Blender}"

if [[ ! -x "$BLENDER_BIN" ]]; then
  echo "ERROR: Blender executable not found at $BLENDER_BIN. Set BLENDER_BIN to override." >&2
  exit 1
fi

"$BLENDER_BIN" --background --python "$REPO_ROOT/scripts/asset_prep/prepare_abrams.py" -- \
  --input-fbx "$REPO_ROOT/IronFrontier-Assets/Abrams/Extracted/AbramsLow.fbx" \
  --textures-dir "$REPO_ROOT/IronFrontier-Assets/Abrams/Extracted/Textures" \
  --output-dir "$REPO_ROOT/IronFrontier-Assets/Abrams/Prepared" \
  "$@"
