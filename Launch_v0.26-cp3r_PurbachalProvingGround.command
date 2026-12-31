#!/usr/bin/env bash
set -euo pipefail

# IronFrontier IF-014 CP3R — Purbachal Refined Composition & Integrated Combat Launcher (v0.26-cp3r).
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_EXE="${REPO_ROOT}/Game/Builds/macOS/v0.26-cp3r/IronFrontier.app/Contents/MacOS/IronFrontier"
LOG_PATH="${REPO_ROOT}/Game/Logs/if014/cp3r_owner_launch.log"

if [[ ! -x "${APP_EXE}" ]]; then
  echo "ERROR: v0.26-cp3r executable not found at ${APP_EXE}" >&2
  exit 1
fi

mkdir -p "$(dirname "${LOG_PATH}")"
echo "Launching Purbachal Proving Ground (v0.26-cp3r Refined Composition, 1920x1080)..."
exec "${APP_EXE}" \
  -ironfrontier-scene PurbachalProvingGround \
  -screen-width 1920 \
  -screen-height 1080 \
  -screen-fullscreen 0 \
  -logFile "${LOG_PATH}"
