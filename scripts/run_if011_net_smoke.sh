#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
APP_BIN="${REPO_ROOT}/Game/Builds/macOS/v0.20-rc2/IronFrontier.app/Contents/MacOS/IronFrontier"
SCENARIO="${1:-}"
shift || true

PORT=7777
OUT_BASE="${REPO_ROOT}/Game/Logs/if011/net-combat"
DURATION_OVERRIDE=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --port) PORT="$2"; shift 2 ;;
    --out-dir) OUT_BASE="$2"; shift 2 ;;
    --duration) DURATION_OVERRIDE="$2"; shift 2 ;;
    --app-bin) APP_BIN="$2"; shift 2 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

case "${SCENARIO}" in
  combat-3p-connect-and-baseline|combat-3p-damage-and-neutralize|combat-3p-pvp-damage-and-neutralize|combat-3p-packet-loss-click-preservation|combat-3p-rogue-and-invalid-rpc|combat-3p-disconnect-reconnect-and-host-shutdown|combat-3p-soak-300s) ;;
  *)
    echo "Usage: $0 <combat-3p-connect-and-baseline|combat-3p-damage-and-neutralize|combat-3p-pvp-damage-and-neutralize|combat-3p-packet-loss-click-preservation|combat-3p-rogue-and-invalid-rpc|combat-3p-disconnect-reconnect-and-host-shutdown|combat-3p-soak-300s> [--port N] [--out-dir DIR] [--duration SEC] [--app-bin PATH]" >&2
    exit 2
    ;;
esac

if [[ ! -x "${APP_BIN}" ]]; then
  echo "FAIL: app binary missing at ${APP_BIN}" >&2
  exit 2
fi

DUR=8
[[ "${SCENARIO}" == "combat-3p-pvp-damage-and-neutralize" ]] && DUR=18
[[ "${SCENARIO}" == "combat-3p-soak-300s" ]] && DUR=300
[[ -n "${DURATION_OVERRIDE}" ]] && DUR="${DURATION_OVERRIDE}"

RUN_DIR="${OUT_BASE}/${SCENARIO}"
rm -rf "${RUN_DIR}"
mkdir -p "${RUN_DIR}"

PIDS=()
cleanup() {
  for p in "${PIDS[@]:-}"; do
    [[ -n "${p}" ]] && kill -TERM "${p}" 2>/dev/null || true
  done
  sleep 0.5
  for p in "${PIDS[@]:-}"; do
    [[ -n "${p}" ]] && kill -KILL "${p}" 2>/dev/null || true
  done
}
trap cleanup EXIT INT TERM

EXTRA_HOST_ARGS=()
EXTRA_C1_ARGS=()
EXTRA_C2_ARGS=()
if [[ "${SCENARIO}" == "combat-3p-packet-loss-click-preservation" ]]; then
  EXTRA_C1_ARGS+=(-ironfrontier-combatnet-burst-drop 4)
  EXTRA_C2_ARGS+=(-ironfrontier-combatnet-burst-drop 4)
elif [[ "${SCENARIO}" == "combat-3p-pvp-damage-and-neutralize" ]]; then
  EXTRA_HOST_ARGS+=(-ironfrontier-combatnet-pvp-aim-c1)
  EXTRA_C1_ARGS+=(-ironfrontier-combatnet-pvp-aim-host)
  EXTRA_C2_ARGS+=(-ironfrontier-combatnet-pvp-aim-c1)
fi

HCMD=(
  "${APP_BIN}" -screen-fullscreen 0 -screen-width 960 -screen-height 540
  -ironfrontier-scene CombatNetworkTest -ironfrontier-net-role host -ironfrontier-net-port "${PORT}"
  -ironfrontier-combatnet-scenario "${SCENARIO}" -ironfrontier-combatnet-role host -ironfrontier-combatnet-peer host
  -ironfrontier-combatnet-duration "${DUR}" -ironfrontier-combatnet-output "${RUN_DIR}/host.json"
  -logFile "${RUN_DIR}/host.log"
)
if [[ ${#EXTRA_HOST_ARGS[@]} -gt 0 ]]; then HCMD+=("${EXTRA_HOST_ARGS[@]}"); fi
"${HCMD[@]}" &
PIDS+=($!)
sleep 2.0

for CID in c1 c2; do
  CMD=(
    "${APP_BIN}" -screen-fullscreen 0 -screen-width 960 -screen-height 540
    -ironfrontier-scene CombatNetworkTest -ironfrontier-net-role client -ironfrontier-net-port "${PORT}"
    -ironfrontier-combatnet-scenario "${SCENARIO}" -ironfrontier-combatnet-role client -ironfrontier-combatnet-peer "${CID}"
    -ironfrontier-combatnet-duration "${DUR}" -ironfrontier-combatnet-output "${RUN_DIR}/${CID}.json"
    -logFile "${RUN_DIR}/${CID}.log"
  )
  if [[ "${CID}" == "c1" && ${#EXTRA_C1_ARGS[@]} -gt 0 ]]; then CMD+=("${EXTRA_C1_ARGS[@]}"); fi
  if [[ "${CID}" == "c2" && ${#EXTRA_C2_ARGS[@]} -gt 0 ]]; then CMD+=("${EXTRA_C2_ARGS[@]}"); fi
  "${CMD[@]}" &
  PIDS+=($!)
  sleep 0.8
done

# Wait for all 3 JSON reports (bounded timeout = DUR + 25s).
DEADLINE=$((SECONDS + DUR + 25))
while (( SECONDS < DEADLINE )); do
  if [[ -f "${RUN_DIR}/host.json" && -f "${RUN_DIR}/c1.json" && -f "${RUN_DIR}/c2.json" ]]; then
    break
  fi
  sleep 0.5
done

# Gracefully terminate processes after reports flushed.
for p in "${PIDS[@]}"; do kill -TERM "${p}" 2>/dev/null || true; done
wait "${PIDS[@]}" 2>/dev/null || true

python3 - "${SCENARIO}" "${RUN_DIR}" <<'PY'
import json, os, sys
scen, run_dir = sys.argv[1], sys.argv[2]
reports = {}
for peer in ("host", "c1", "c2"):
    p = os.path.join(run_dir, f"{peer}.json")
    if not os.path.isfile(p):
        print(f"FAIL [{scen}]: missing {p}")
        sys.exit(1)
    with open(p) as f:
        reports[peer] = json.load(f)

h = reports["host"]
print(f"=== {scen} ===")
for k, r in reports.items():
    print(f"  {k}: conn={r['connectedPlayers']} fps={r['averageFps']:.1f} p99={r['p99FrameTimeMs']:.2f}ms "
          f"shots={r['shotsFired']} hits={r['hitsScored']} dmg={r['totalDamageDealt']} "
          f"txAgg={r['aggregateHostTxPayloadBytes']}B txCli={r['clientTxPayloadBytes']}B "
          f"base={r['initialSyncBurstBytes']}B per={r['periodicHealthTxBytes']}B evt={r['eventDrivenTxBytes']}B "
          f"rss={r['processRssBytes']//(1024*1024)}MiB errs={r['errorCount']}")
    if r["errorCount"] > 0:
        print(f"FAIL [{scen}]: {k} had error: {r['firstError']}")
        sys.exit(1)

if h["connectedPlayers"] < 3:
    print(f"FAIL [{scen}]: expected 3 connected players on host, got {h['connectedPlayers']}")
    sys.exit(1)
# FIX-013-02: Require genuine health consistency measurements (never accept unavailable/-1 or desyncs).
for k, r in reports.items():
    if not r.get("hpMeasurementAvailable", False) or r.get("hpSamplesCompared", 0) < 1:
        print(f"FAIL [{scen}]: {k} missing health consistency measurement (avail={r.get('hpMeasurementAvailable')} samples={r.get('hpSamplesCompared')})")
        sys.exit(1)
    if r.get("hpDesyncCount", -1) != 0:
        print(f"FAIL [{scen}]: {k} reported hpDesyncCount={r.get('hpDesyncCount')} (expected 0)")
        sys.exit(1)
if scen == "combat-3p-packet-loss-click-preservation" and h["shotsFired"] < 1:
    print(f"FAIL [{scen}]: expected >=1 shot surviving 4-frame burst drop, got {h['shotsFired']}")
    sys.exit(1)
if scen == "combat-3p-rogue-and-invalid-rpc" and (h["badProtocolCount"] < 1 or h["reservedFlagsCount"] < 1 or h["staleOrDuplicateCount"] < 1):
    print(f"FAIL [{scen}]: invalid RPC rejections missing: badProto={h['badProtocolCount']} resFlags={h['reservedFlagsCount']} stale={h['staleOrDuplicateCount']}")
    sys.exit(1)
if scen == "combat-3p-damage-and-neutralize" and h["shotsFired"] < 1:
    print(f"FAIL [{scen}]: expected live shots fired")
    sys.exit(1)
if scen == "combat-3p-pvp-damage-and-neutralize":
    host_log = open(os.path.join(run_dir, "host.log"), errors="replace").read()
    pvp_lines = [ln.strip() for ln in host_log.splitlines() if "[CombatNet.PvP] HIT" in ln]
    print(f"  PvP check: hostHp={reports['host'].get('localPlayerHp')} c1Hp={reports['c1'].get('localPlayerHp')} c2Hp={reports['c2'].get('localPlayerHp')} vehNeut={h.get('vehiclesNeutralized')} pvpHits={len(pvp_lines)}")
    for ln in pvp_lines:
        print(f"    {ln}")
    c1_was_destroyed = any("-> 1001(" in ln and "neut=True" in ln for ln in pvp_lines) or (reports["c1"].get("localPlayerHp", 1000) == 0 and reports["c1"].get("localPlayerNeutralized", False))
    if h.get("vehiclesNeutralized", 0) < 1 or not c1_was_destroyed:
        print(f"FAIL [{scen}]: expected C1 destroyed/neutralized (log neut=True or 0 HP), got c1Hp={reports['c1'].get('localPlayerHp')} neut={reports['c1'].get('localPlayerNeutralized')} vehNeut={h.get('vehiclesNeutralized')}")
        sys.exit(1)
    if reports["host"].get("localPlayerHp", 1000) >= 1000:
        print(f"FAIL [{scen}]: expected Host HP < 1000 from C1->Host hit, got {reports['host'].get('localPlayerHp')}")
        sys.exit(1)
    has_h2c1 = any("1000(" in ln and "-> 1001(" in ln for ln in pvp_lines)
    has_c12h = any("1001(" in ln and "-> 1000(" in ln for ln in pvp_lines)
    has_c22c1 = any("1002(" in ln and "-> 1001(" in ln for ln in pvp_lines)
    if not (has_h2c1 and has_c12h and has_c22c1):
        print(f"FAIL [{scen}]: missing PvP hit direction(s): Host->C1={has_h2c1} C1->Host={has_c12h} C2->C1={has_c22c1}")
        sys.exit(1)

print(f"PASS [{scen}]")
PY
