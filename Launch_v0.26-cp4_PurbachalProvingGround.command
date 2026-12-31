#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
APP_BIN="${SCRIPT_DIR}/Game/Builds/macOS/v0.26-cp4/IronFrontier.app/Contents/MacOS/IronFrontier"
if [[ ! -x "${APP_BIN}" ]]; then
  echo "ERROR: v0.26-cp4 executable not found at ${APP_BIN}" >&2
  exit 1
fi
exec "${APP_BIN}" -ironfrontier-scene PurbachalProvingGround -screen-width 1920 -screen-height 1080 -screen-fullscreen 0 "$@"
