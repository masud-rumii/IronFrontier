#!/usr/bin/env bash
set -euo pipefail

# Official IronFrontier v0.24 (IF-013) Accepted Release Launcher.
# Explicitly resolves to the accepted v0.24-rc2 binary (NOT the earlier unaccepted v0.24 bundle).
# No rebuild was performed to remove the rc2 suffix; verifies executable SHA-256 before launch.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_BUNDLE="${REPO_ROOT}/Game/Builds/macOS/v0.24-rc2/IronFrontier.app"
APP_BIN="${APP_BUNDLE}/Contents/MacOS/IronFrontier"
EXPECTED_EXE_SHA256="fd4a73938c04c23c5df37b3a5c65c4bb177d82428b3e39464c485e7de493b316"
LOG_ROOT="${REPO_ROOT}/Game/Logs/interactive/v0.24-accepted-$(date +%Y%m%d-%H%M%S)"
PORT="${IRONFRONTIER_PORT:-7777}"

if [[ ! -x "${APP_BIN}" ]]; then
  echo "ERROR: Accepted v0.24 (v0.24-rc2) binary not found at ${APP_BIN}"
  exit 1
fi

ACTUAL_SHA="$(shasum -a 256 "${APP_BIN}" | awk '{print $1}')"
if [[ "${ACTUAL_SHA}" != "${EXPECTED_EXE_SHA256}" ]]; then
  echo "ERROR: Executable SHA-256 mismatch!"
  echo "  Expected: ${EXPECTED_EXE_SHA256}"
  echo "  Actual:   ${ACTUAL_SHA}"
  exit 3
fi

STALE="$(pgrep -f "IronFrontier.app/Contents/MacOS/IronFrontier" || true)"
if [[ -n "${STALE}" ]]; then
  echo "WARNING: Existing IronFrontier process(es) detected (PIDs: ${STALE//$'\n'/ })."
  echo "Close them first to avoid port/GPU contention."
  exit 2
fi

mkdir -p "${LOG_ROOT}"
echo "Launching Official IronFrontier v0.24 (accepted v0.24-rc2 binary, SHA-256 verified) — 3P Localhost CombatNetworkTest (127.0.0.1:${PORT})"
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
