#!/usr/bin/env bash
set -euo pipefail
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_BIN="${REPO_ROOT}/Game/Builds/macOS/v0.20/IronFrontier.app/Contents/MacOS/IronFrontier"

if [[ ! -x "${APP_BIN}" ]]; then
  echo "ERROR: Build not found at ${APP_BIN}"
  exit 1
fi

echo "Launching IronFrontier v0.20 3-Player Localhost CombatNetworkTest (127.0.0.1:7777)..."
"${APP_BIN}" -screen-fullscreen 0 -screen-width 960 -screen-height 540 -ironfrontier-scene CombatNetworkTest -ironfrontier-combatnet-role host -ironfrontier-combatnet-scenario interactive &
sleep 1.8
"${APP_BIN}" -screen-fullscreen 0 -screen-width 960 -screen-height 540 -ironfrontier-scene CombatNetworkTest -ironfrontier-combatnet-role client -ironfrontier-combatnet-scenario interactive &
sleep 0.8
"${APP_BIN}" -screen-fullscreen 0 -screen-width 960 -screen-height 540 -ironfrontier-scene CombatNetworkTest -ironfrontier-combatnet-role client -ironfrontier-combatnet-scenario interactive &
echo "All 3 windows launched. Close the Host window when finished."
wait
