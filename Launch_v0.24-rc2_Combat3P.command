#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_BIN="${REPO_ROOT}/Game/Builds/macOS/v0.24-rc2/IronFrontier.app/Contents/MacOS/IronFrontier"
LOG_ROOT="${REPO_ROOT}/Game/Logs/interactive/v0.24-rc2-$(date +%Y%m%d-%H%M%S)"
PORT="${IRONFRONTIER_PORT:-7777}"

if [[ ! -x "${APP_BIN}" ]]; then
  echo "ERROR: v0.24-rc2 build not found at ${APP_BIN}"
  exit 1
fi

STALE="$(pgrep -f "IronFrontier.app/Contents/MacOS/IronFrontier" || true)"
if [[ -n "${STALE}" ]]; then
  echo "WARNING: Existing IronFrontier process(es) detected (PIDs: ${STALE//$'\n'/ })."
  echo "Close them first to avoid port/GPU contention."
  exit 2
fi

mkdir -p "${LOG_ROOT}"
echo "Launching IronFrontier v0.24-rc2 (IF-013 Final Candidate) 3-Player Localhost CombatNetworkTest (127.0.0.1:${PORT})"
echo "Per-process Player logs: ${LOG_ROOT}/{host,c1,c2}.log"

PIDS=()
cleanup() {
  for p in "${PIDS[@]:-}"; do
    [[ -n "${p}" ]] && kill -TERM "${p}" 2>/dev/null || true
  done
  wait "${PIDS[@]:-}" 2>/dev/null || true
}
trap cleanup EXIT INT TERM

"${APP_BIN}" -screen-fullscreen 0 -screen-width 960 -screen-height 540 \
  -ironfrontier-scene CombatNetworkTest -ironfrontier-net-port "${PORT}" \
  -ironfrontier-combatnet-role host -ironfrontier-combatnet-scenario interactive \
  -logFile "${LOG_ROOT}/host.log" &
PIDS+=($!)
sleep 2.0

"${APP_BIN}" -screen-fullscreen 0 -screen-width 960 -screen-height 540 \
  -ironfrontier-scene CombatNetworkTest -ironfrontier-net-port "${PORT}" \
  -ironfrontier-combatnet-role client -ironfrontier-combatnet-scenario interactive \
  -logFile "${LOG_ROOT}/c1.log" &
PIDS+=($!)
sleep 1.0

"${APP_BIN}" -screen-fullscreen 0 -screen-width 960 -screen-height 540 \
  -ironfrontier-scene CombatNetworkTest -ironfrontier-net-port "${PORT}" \
  -ironfrontier-combatnet-role client -ironfrontier-combatnet-scenario interactive \
  -logFile "${LOG_ROOT}/c2.log" &
PIDS+=($!)

echo "All 3 windows launched (PIDs: ${PIDS[*]}). Close the Host window or press Ctrl+C to exit cleanly."
wait "${PIDS[0]}" 2>/dev/null || true
