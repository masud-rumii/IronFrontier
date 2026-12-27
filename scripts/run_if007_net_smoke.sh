#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
APP_BIN="${REPO_ROOT}/Game/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier"
SCENARIO="${1:-}"
shift || true

PORT=7777
OUT_BASE="${REPO_ROOT}/Game/Logs/if007/net-tracked"
DURATION_OVERRIDE=""
SNAPSHOT_HZ=30

while [[ $# -gt 0 ]]; do
  case "$1" in
    --port) PORT="$2"; shift 2 ;;
    --out-dir) OUT_BASE="$2"; shift 2 ;;
    --duration) DURATION_OVERRIDE="$2"; shift 2 ;;
    --snapshot-hz) SNAPSHOT_HZ="$2"; shift 2 ;;
    --app-bin) APP_BIN="$2"; shift 2 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

case "${SCENARIO}" in
  3player-soak|collision-3way|rogue-and-invalid-rpc|disconnect-reconnect|host-shutdown|4th-client-rejected) ;;
  *)
    echo "Usage: $0 <3player-soak|collision-3way|rogue-and-invalid-rpc|disconnect-reconnect|host-shutdown|4th-client-rejected> [--port N] [--out-dir DIR] [--duration SEC] [--snapshot-hz HZ]" >&2
    exit 2
    ;;
esac

if [[ ! -x "${APP_BIN}" ]]; then
  echo "FAIL: macOS app binary not found at ${APP_BIN}." >&2
  exit 2
fi

RUN_DIR="${OUT_BASE}/${SCENARIO}"
BARRIER_DIR="${RUN_DIR}/barrier"
rm -rf "${RUN_DIR}"
mkdir -p "${BARRIER_DIR}"

check_port_free() {
  python3 - "$1" <<'PY'
import socket, sys
port = int(sys.argv[1])
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
try:
    s.bind(("127.0.0.1", port))
except OSError as e:
    print(f"Port 127.0.0.1:{port} is busy: {e}", file=sys.stderr)
    sys.exit(1)
finally:
    s.close()
PY
}

check_port_free "${PORT}" || exit 2

STARTED_PIDS=()
RSS_SAMPLER_PID=""

cleanup() {
  if [[ -n "${RSS_SAMPLER_PID}" ]] && kill -0 "${RSS_SAMPLER_PID}" 2>/dev/null; then
    kill "${RSS_SAMPLER_PID}" 2>/dev/null || true
    wait "${RSS_SAMPLER_PID}" 2>/dev/null || true
  fi
  for pid in "${STARTED_PIDS[@]:-}"; do
    if [[ -n "${pid}" ]] && kill -0 "${pid}" 2>/dev/null; then
      kill -TERM "${pid}" 2>/dev/null || true
    fi
  done
  sleep 1
  for pid in "${STARTED_PIDS[@]:-}"; do
    if [[ -n "${pid}" ]] && kill -0 "${pid}" 2>/dev/null; then
      kill -KILL "${pid}" 2>/dev/null || true
    fi
  done
}
trap cleanup EXIT INT TERM

wait_for_file() {
  local path="$1"
  local timeout_s="$2"
  local start_s="${SECONDS}"
  while [[ ! -f "${path}" ]]; do
    if [[ $((SECONDS - start_s)) -ge "${timeout_s}" ]]; then
      echo "FAIL: Timed out waiting for ${path} after ${timeout_s}s" >&2
      return 1
    fi
    sleep 0.5
  done
  return 0
}

wait_for_log_marker() {
  local log_path="$1"
  local marker="$2"
  local timeout_s="$3"
  local start_s="${SECONDS}"
  while ! ([[ -f "${log_path}" ]] && grep -q "${marker}" "${log_path}"); do
    if [[ $((SECONDS - start_s)) -ge "${timeout_s}" ]]; then
      echo "FAIL: Timed out waiting for '${marker}' in ${log_path} after ${timeout_s}s" >&2
      return 1
    fi
    sleep 0.5
  done
  return 0
}

start_rss_sampler() {
  local out_csv="$1"
  shift
  local entries=("$@")
  echo "timestamp_utc,peer_id,pid,rss_kib" > "${out_csv}"
  (
    while true; do
      ts="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
      any_alive=0
      for item in "${entries[@]}"; do
        peer="${item%%:*}"
        pid="${item##*:}"
        if kill -0 "${pid}" 2>/dev/null; then
          any_alive=1
          rss="$(ps -o rss= -p "${pid}" 2>/dev/null | tr -d ' ' || true)"
          if [[ -n "${rss}" ]]; then
            echo "${ts},${peer},${pid},${rss}" >> "${out_csv}"
          fi
        fi
      done
      [[ "${any_alive}" -eq 0 ]] && break
      sleep 2
    done
  ) &
  RSS_SAMPLER_PID="$!"
}

wait_pid_code() {
  local pid="$1"
  local label="$2"
  local timeout_s="$3"
  local elapsed=0
  while kill -0 "${pid}" 2>/dev/null; do
    if [[ "${elapsed}" -ge "${timeout_s}" ]]; then
      echo "FAIL: Process ${label} (PID ${pid}) exceeded timeout ${timeout_s}s" >&2
      kill -TERM "${pid}" 2>/dev/null || true
      return 124
    fi
    sleep 1
    elapsed=$((elapsed + 1))
  done
  local code=0
  wait "${pid}" || code=$?
  echo "[IF-007 Net] ${label} exited with code ${code}"
  return "${code}"
}

WARMUP=4
MEASURE=14
HOST_EXTRA=()
C1_EXTRA=()
C2_EXTRA=()
SCENARIO_ARG="${SCENARIO}"
WAIT_TIMEOUT=180

case "${SCENARIO}" in
  3player-soak)
    WARMUP=5
    MEASURE="${DURATION_OVERRIDE:-300}"
    HOST_EXTRA=(-ironfrontier-tracked-net-capture "${RUN_DIR}/host-soak.png" -ironfrontier-tracked-net-autoaim)
    C1_EXTRA=(-ironfrontier-tracked-net-capture "${RUN_DIR}/client1-soak.png" -ironfrontier-tracked-net-autoaim)
    C2_EXTRA=(-ironfrontier-tracked-net-capture "${RUN_DIR}/client2-soak.png" -ironfrontier-tracked-net-autoaim)
    WAIT_TIMEOUT=$((MEASURE + 120))
    ;;
  collision-3way)
    WARMUP=3
    MEASURE="${DURATION_OVERRIDE:-13}"
    HOST_EXTRA=(-ironfrontier-tracked-net-capture "${RUN_DIR}/host-collision.png" -ironfrontier-tracked-net-autoaim)
    C1_EXTRA=(-ironfrontier-tracked-net-capture "${RUN_DIR}/client1-collision.png" -ironfrontier-tracked-net-autoaim)
    C2_EXTRA=(-ironfrontier-tracked-net-capture "${RUN_DIR}/client2-collision.png" -ironfrontier-tracked-net-autoaim)
    WAIT_TIMEOUT=90
    ;;
  rogue-and-invalid-rpc)
    WARMUP=2
    MEASURE="${DURATION_OVERRIDE:-7}"
    HOST_EXTRA=(-ironfrontier-tracked-net-autoaim)
    C1_EXTRA=(-ironfrontier-tracked-net-probe-rogue-rpc -ironfrontier-tracked-net-probe-invalid-cmd -ironfrontier-tracked-net-autoaim)
    C2_EXTRA=(-ironfrontier-tracked-net-probe-rogue-rpc -ironfrontier-tracked-net-probe-invalid-cmd -ironfrontier-tracked-net-autoaim)
    WAIT_TIMEOUT=75
    ;;
  disconnect-reconnect)
    WARMUP=2
    MEASURE="${DURATION_OVERRIDE:-15}"
    HOST_EXTRA=(-ironfrontier-tracked-net-capture "${RUN_DIR}/host-after-reconnect.png" -ironfrontier-tracked-net-autoaim)
    C1_EXTRA=(-ironfrontier-tracked-net-reconnect-at 2.0 -ironfrontier-tracked-net-autoaim)
    C2_EXTRA=(-ironfrontier-tracked-net-reconnect-at 7.0 -ironfrontier-tracked-net-autoaim)
    WAIT_TIMEOUT=90
    ;;
  host-shutdown)
    WARMUP=2
    MEASURE="${DURATION_OVERRIDE:-20}"
    C1_EXTRA=(-ironfrontier-tracked-net-quit-on-disconnect)
    C2_EXTRA=(-ironfrontier-tracked-net-quit-on-disconnect)
    WAIT_TIMEOUT=60
    ;;
  4th-client-rejected)
    WARMUP=2
    MEASURE="${DURATION_OVERRIDE:-12}"
    WAIT_TIMEOUT=75
    ;;
esac

HOST_MEASURE="${MEASURE}"
if [[ "${SCENARIO}" == "host-shutdown" ]]; then
  HOST_MEASURE=4
fi

echo "[IF-007 Net] Starting scenario '${SCENARIO}' on 127.0.0.1:${PORT} (warmup=${WARMUP}s, measure=${MEASURE}s, snapHz=${SNAPSHOT_HZ})..."

"${APP_BIN}" \
  -screen-width 960 -screen-height 540 -screen-fullscreen 0 \
  -ironfrontier-scene TrackedNetworkTest \
  -ironfrontier-tracked-net-host \
  -ironfrontier-tracked-net-peer-id host \
  -ironfrontier-tracked-net-scenario "${SCENARIO_ARG}" \
  -ironfrontier-tracked-net-port "${PORT}" \
  -ironfrontier-tracked-net-barrier "${BARRIER_DIR}" \
  -ironfrontier-tracked-net-metrics "${RUN_DIR}/host-metrics.json" \
  -ironfrontier-tracked-net-warmup "${WARMUP}" \
  -ironfrontier-tracked-net-measure "${HOST_MEASURE}" \
  -ironfrontier-tracked-net-expected 3 \
  -ironfrontier-tracked-net-target-fps 60 \
  -ironfrontier-tracked-net-snapshot-hz "${SNAPSHOT_HZ}" \
  "${HOST_EXTRA[@]+"${HOST_EXTRA[@]}"}" \
  -logFile "${RUN_DIR}/host.log" &
HOST_PID="$!"
STARTED_PIDS+=("${HOST_PID}")

wait_for_log_marker "${RUN_DIR}/host.log" "Host started on 127.0.0.1:${PORT}" 30
sleep 1.5

"${APP_BIN}" \
  -screen-width 960 -screen-height 540 -screen-fullscreen 0 \
  -ironfrontier-scene TrackedNetworkTest \
  -ironfrontier-tracked-net-client \
  -ironfrontier-tracked-net-peer-id client1 \
  -ironfrontier-tracked-net-scenario "${SCENARIO_ARG}" \
  -ironfrontier-tracked-net-port "${PORT}" \
  -ironfrontier-tracked-net-barrier "${BARRIER_DIR}" \
  -ironfrontier-tracked-net-metrics "${RUN_DIR}/client1-metrics.json" \
  -ironfrontier-tracked-net-warmup "${WARMUP}" \
  -ironfrontier-tracked-net-measure "${MEASURE}" \
  -ironfrontier-tracked-net-expected 3 \
  -ironfrontier-tracked-net-target-fps 60 \
  -ironfrontier-tracked-net-snapshot-hz "${SNAPSHOT_HZ}" \
  "${C1_EXTRA[@]+"${C1_EXTRA[@]}"}" \
  -logFile "${RUN_DIR}/client1.log" &
C1_PID="$!"
STARTED_PIDS+=("${C1_PID}")

wait_for_log_marker "${RUN_DIR}/client1.log" "Connected as ClientId=" 30
sleep 1.5

"${APP_BIN}" \
  -screen-width 960 -screen-height 540 -screen-fullscreen 0 \
  -ironfrontier-scene TrackedNetworkTest \
  -ironfrontier-tracked-net-client \
  -ironfrontier-tracked-net-peer-id client2 \
  -ironfrontier-tracked-net-scenario "${SCENARIO_ARG}" \
  -ironfrontier-tracked-net-port "${PORT}" \
  -ironfrontier-tracked-net-barrier "${BARRIER_DIR}" \
  -ironfrontier-tracked-net-metrics "${RUN_DIR}/client2-metrics.json" \
  -ironfrontier-tracked-net-warmup "${WARMUP}" \
  -ironfrontier-tracked-net-measure "${MEASURE}" \
  -ironfrontier-tracked-net-expected 3 \
  -ironfrontier-tracked-net-target-fps 60 \
  -ironfrontier-tracked-net-snapshot-hz "${SNAPSHOT_HZ}" \
  "${C2_EXTRA[@]+"${C2_EXTRA[@]}"}" \
  -logFile "${RUN_DIR}/client2.log" &
C2_PID="$!"
STARTED_PIDS+=("${C2_PID}")

start_rss_sampler "${RUN_DIR}/rss-samples.csv" "host:${HOST_PID}" "client1:${C1_PID}" "client2:${C2_PID}"

C3_RC="-1"
if [[ "${SCENARIO}" == "4th-client-rejected" ]]; then
  wait_for_file "${BARRIER_DIR}/measure-start.signal" 45
  sleep 1.5
  "${APP_BIN}" \
    -screen-width 960 -screen-height 540 -screen-fullscreen 0 \
    -ironfrontier-scene TrackedNetworkTest \
    -ironfrontier-tracked-net-client \
    -ironfrontier-tracked-net-peer-id client3 \
    -ironfrontier-tracked-net-port "${PORT}" \
    -ironfrontier-tracked-net-target-fps 60 \
    -ironfrontier-tracked-net-quit-on-disconnect \
    -ironfrontier-tracked-net-quit-after 6 \
    -ironfrontier-tracked-net-metrics "${RUN_DIR}/client3-metrics.json" \
    -logFile "${RUN_DIR}/client3.log" &
  C3_PID="$!"
  STARTED_PIDS+=("${C3_PID}")
  C3_RC=0
  wait_pid_code "${C3_PID}" "client3" 30 || C3_RC=$?
fi

if [[ "${SCENARIO}" == "host-shutdown" ]]; then
  HOST_RC=0; wait_pid_code "${HOST_PID}" "host" "${WAIT_TIMEOUT}" || HOST_RC=$?
  C1_RC=0; wait_pid_code "${C1_PID}" "client1" 30 || C1_RC=$?
  C2_RC=0; wait_pid_code "${C2_PID}" "client2" 30 || C2_RC=$?
  sleep 1
  check_port_free "${PORT}"
  echo "[IF-007 Net] Verified port 127.0.0.1:${PORT} is free after graceful Host shutdown."
else
  C1_RC=0; wait_pid_code "${C1_PID}" "client1" "${WAIT_TIMEOUT}" || C1_RC=$?
  C2_RC=0; wait_pid_code "${C2_PID}" "client2" "${WAIT_TIMEOUT}" || C2_RC=$?
  HOST_RC=0; wait_pid_code "${HOST_PID}" "host" "${WAIT_TIMEOUT}" || HOST_RC=$?
fi

python3 - "${SCENARIO}" "${RUN_DIR}" "${BARRIER_DIR}" "${HOST_MEASURE}" "${MEASURE}" "${HOST_RC}" "${C1_RC}" "${C2_RC}" "${C3_RC}" <<'PY'
import json, math, os, re, sys

scenario, run_dir, barrier_dir, host_measure_s, measure_s, host_rc, c1_rc, c2_rc, c3_rc = sys.argv[1:]
host_measure_s = float(host_measure_s)
measure_s = float(measure_s)
rcs = {"host": int(host_rc), "client1": int(c1_rc), "client2": int(c2_rc)}
if scenario == "4th-client-rejected":
    rcs["client3"] = int(c3_rc)
errors = []

BOOL_FIELDS = ["roleConfirmedConnected", "samplesTruncated", "rttAvailable", "soakComplete", "actualTransportPacketsAvailable", "transportOverheadBytesAvailable"]
INT_FIELDS = [
    "expectedPlayerCount", "connectedPlayerCount", "spawnedVehicleCount",
    "sampleCount", "totalFrameCount", "peerDisconnectEvents", "reconnectEvents",
    "unhandledErrorCount", "invalidCommandCount", "unauthorizedCommandCount",
    "nonFiniteCommandCount", "outOfRangeCommandCount", "staleSequenceCommandCount",
    "rateLimitedCommandCount", "appTxTotalBytes", "appRxTotalBytes",
]
NUM_FIELDS = [
    "durationSeconds", "averageFps", "averageFrameTimeMs", "minFrameTimeMs",
    "maxFrameTimeMs", "p99FrameTimeMs", "onePercentLowFps",
    "measuredServerTickRateHz", "measuredCommandTxRateHz", "perVehicleSnapshotPubRateHz", "aggregateSnapshotPubRateHz",
    "appTxBytesPerSec", "appRxBytesPerSec", "appTxMessagesPerSec", "appRxMessagesPerSec",
    "avgSimTickCpuMs", "avgPresentationFrameCpuMs", "avgAimErrorDeg",
    "maxObservedRemoteTurretSweepDeg", "minObservedRemoteBarrelPitchDeg", "maxObservedRemoteBarrelPitchDeg",
    "currentRttMs", "maxAuthoritativeOverlapMeters", "overlapToleranceMeters",
]

def load(name):
    p = os.path.join(run_dir, name)
    if not os.path.exists(p):
        errors.append(f"Missing metrics report: {p}")
        return None
    try:
        with open(p, encoding="utf-8-sig") as f:
            return json.load(f)
    except Exception as exc:
        errors.append(f"Invalid JSON in {p}: {exc}")
        return None

def validate_schema(name, rep, require_samples=True):
    if rep is None:
        return False
    ok = True
    for k in BOOL_FIELDS:
        if k not in rep or not isinstance(rep[k], bool):
            errors.append(f"{name}: missing/invalid bool '{k}'"); ok = False
    for k in INT_FIELDS:
        v = rep.get(k)
        if k not in rep or isinstance(v, bool) or not isinstance(v, int):
            errors.append(f"{name}: missing/invalid int '{k}' ({v!r})"); ok = False
    for k in NUM_FIELDS:
        v = rep.get(k)
        if k not in rep or isinstance(v, bool) or not isinstance(v, (int, float)) or not math.isfinite(float(v)):
            errors.append(f"{name}: missing/invalid finite num '{k}' ({v!r})"); ok = False
    if not ok:
        return False
    if rep["samplesTruncated"]:
        errors.append(f"{name}: samplesTruncated is true")
    elif rep["sampleCount"] != rep["totalFrameCount"]:
        errors.append(f"{name}: sampleCount ({rep['sampleCount']}) != totalFrameCount ({rep['totalFrameCount']})")
    if require_samples and rep["totalFrameCount"] <= 0:
        errors.append(f"{name}: totalFrameCount must be > 0")
    if rep["unhandledErrorCount"] != 0:
        errors.append(f"{name}: unhandledErrorCount={rep['unhandledErrorCount']} ({rep.get('firstErrorMessage')})")
    if rep["maxAuthoritativeOverlapMeters"] > rep["overlapToleranceMeters"]:
        errors.append(f"{name}: maxAuthoritativeOverlapMeters={rep['maxAuthoritativeOverlapMeters']} > {rep['overlapToleranceMeters']}")
    return True

def check_done_signals():
    for peer in ["host", "client1", "client2"]:
        dp = os.path.join(barrier_dir, f"done-{peer}.json")
        if not os.path.exists(dp):
            errors.append(f"Missing completion signal: {dp}")
            continue
        sig = json.load(open(dp, encoding="utf-8-sig"))
        if not sig.get("ok"):
            errors.append(f"Peer completion signal ok=false: {dp}")

def check_log_exceptions(log_name):
    p = os.path.join(run_dir, log_name)
    if not os.path.exists(p):
        errors.append(f"Missing log: {p}")
        return ""
    txt = open(p, encoding="utf-8", errors="replace").read()
    hits = [l for l in txt.splitlines() if re.search(r"(NullReferenceException|MissingReferenceException|Unhandled exception|ArgumentOutOfRangeException|DivideByZeroException|IndexOutOfRangeException)", l)]
    if hits:
        errors.append(f"Exceptions in {log_name}: {hits[:3]}")
    return txt

for k, rc in rcs.items():
    if rc != 0:
        errors.append(f"{k} exited with non-zero code {rc}")

host_log = check_log_exceptions("host.log")
c1_log = check_log_exceptions("client1.log")
c2_log = check_log_exceptions("client2.log")

host = load("host-metrics.json")
c1 = load("client1-metrics.json")
c2 = load("client2-metrics.json")

if scenario != "host-shutdown":
    check_done_signals()
    for name, rep in [("host", host), ("client1", c1), ("client2", c2)]:
        if not validate_schema(name, rep, require_samples=True):
            continue
        if not rep["roleConfirmedConnected"]:
            errors.append(f"{name}: roleConfirmedConnected is false")
        if not rep["soakComplete"]:
            errors.append(f"{name}: soakComplete=false ({rep.get('soakFailureReason')})")
        expected_dur = host_measure_s if name == "host" else measure_s
        if rep["durationSeconds"] + 0.25 < expected_dur:
            errors.append(f"{name}: durationSeconds={rep['durationSeconds']} < {expected_dur}")
        if rep["connectedPlayerCount"] != 3 or rep["spawnedVehicleCount"] != 3:
            errors.append(f"{name}: expected 3 players & 3 vehicles, got {rep['connectedPlayerCount']}/{rep['spawnedVehicleCount']}")
        if name != "host" and (not rep["rttAvailable"] or rep["currentRttMs"] < 0):
            errors.append(f"{name}: RTT invalid")
        print(f"[REPORT] {name}: role={rep['role']} players={rep['connectedPlayerCount']}/3 vehicles={rep['spawnedVehicleCount']} dur={rep['durationSeconds']:.2f}s frames={rep['totalFrameCount']} fps={rep['averageFps']:.2f} p99={rep['p99FrameTimeMs']:.2f}ms low1={rep['onePercentLowFps']:.2f} tickHz={rep['measuredServerTickRateHz']:.2f} tx={rep['appTxBytesPerSec']:.0f}B/s rx={rep['appRxBytesPerSec']:.0f}B/s rtt={rep['currentRttMs']}ms simMs={rep['avgSimTickCpuMs']:.4f} presMs={rep['avgPresentationFrameCpuMs']:.4f} simGC={rep['simGcAllocBytes']}B ov={rep['maxAuthoritativeOverlapMeters']:.4f}m aimErr={rep['avgAimErrorDeg']:.2f}deg remSweep={rep['maxObservedRemoteTurretSweepDeg']:.1f}deg remElev=[{rep['minObservedRemoteBarrelPitchDeg']:.1f},{rep['maxObservedRemoteBarrelPitchDeg']:.1f}] rej={rep['invalidCommandCount']} disc={rep['peerDisconnectEvents']} reconn={rep['reconnectEvents']} errs={rep['unhandledErrorCount']}")

if scenario in ("3player-soak", "collision-3way", "rogue-and-invalid-rpc"):
    for name, rep in [("host", host), ("client1", c1), ("client2", c2)]:
        if rep and rep.get("peerDisconnectEvents", -1) != 0:
            errors.append(f"{name}: unexpected disconnect(s) {rep.get('peerDisconnectEvents')}")

if scenario == "3player-soak":
    for name, rep in [("host", host), ("client1", c1), ("client2", c2)]:
        if rep and measure_s >= 300.0 and rep.get("durationSeconds", 0) < 300.0:
            errors.append(f"{name}: soak duration < 300s ({rep.get('durationSeconds')})")
        if rep and rep.get("maxObservedRemoteTurretSweepDeg", 0) < 90.0:
            errors.append(f"{name}: expected remote turret sweep >= 90 deg, got {rep.get('maxObservedRemoteTurretSweepDeg')}")
        if rep and (rep.get("maxObservedRemoteBarrelPitchDeg", -99) - rep.get("minObservedRemoteBarrelPitchDeg", 99)) < 4.0:
            errors.append(f"{name}: expected remote barrel pitch variation >= 4 deg")
    if host and abs(host.get("measuredServerTickRateHz", 0) - 60.0) > 5.0:
        errors.append(f"host tick rate out of range: {host.get('measuredServerTickRateHz')}")

elif scenario == "collision-3way":
    if host and host.get("maxAuthoritativeOverlapMeters", 1.0) > 0.001:
        errors.append(f"collision-3way auth overlap: {host.get('maxAuthoritativeOverlapMeters')}")

elif scenario == "rogue-and-invalid-rpc":
    if host:
        for field in ["unauthorizedCommandCount", "nonFiniteCommandCount", "outOfRangeCommandCount", "staleSequenceCommandCount", "rateLimitedCommandCount"]:
            if host.get(field, 0) <= 0:
                errors.append(f"Expected host {field} > 0, got {host.get(field)}")
        print(f"[RPC] Host rejections: total={host.get('invalidCommandCount')} unauth={host.get('unauthorizedCommandCount')} nanInf={host.get('nonFiniteCommandCount')} range={host.get('outOfRangeCommandCount')} stale={host.get('staleSequenceCommandCount')} rate={host.get('rateLimitedCommandCount')}")

elif scenario == "disconnect-reconnect":
    for p in ["reconnect-done-client1.json", "reconnect-done-client2.json"]:
        if not os.path.exists(os.path.join(barrier_dir, p)):
            errors.append(f"Missing reconnect signal: {p}")
    if host and host.get("peerDisconnectEvents", -1) != 2:
        errors.append(f"Expected host peerDisconnectEvents == 2, got {host.get('peerDisconnectEvents')}")
    for name, rep in [("client1", c1), ("client2", c2)]:
        if rep and rep.get("reconnectEvents", 0) != 1:
            errors.append(f"Expected {name} reconnectEvents == 1, got {rep.get('reconnectEvents')}")

elif scenario == "host-shutdown":
    if validate_schema("host", host, require_samples=True):
        if host["role"] != "Host" or not host["roleConfirmedConnected"]:
            errors.append(f"host: expected Host connected")
        if host["connectedPlayerCount"] != 3 or host["spawnedVehicleCount"] != 3:
            errors.append(f"host: expected 3 players & 3 vehicles before shutdown")
        if host["peerDisconnectEvents"] != 0:
            errors.append(f"host: unexpected peerDisconnectEvents={host['peerDisconnectEvents']}")
        print(f"[SHUTDOWN] host: rc={rcs['host']} role={host['role']} players={host['connectedPlayerCount']}/3 frames={host['totalFrameCount']} dur={host['durationSeconds']:.2f}s errs={host['unhandledErrorCount']}")
    for name, rep, log_txt in [("client1", c1, c1_log), ("client2", c2, c2_log)]:
        if not validate_schema(name, rep, require_samples=False):
            continue
        if rep["role"] != "Disconnected" or not rep["roleConfirmedConnected"]:
            errors.append(f"{name}: expected Disconnected with roleConfirmedConnected=true")
        if rep["peerDisconnectEvents"] < 1:
            errors.append(f"{name}: expected peerDisconnectEvents >= 1")
        if "Local client disconnected:" not in log_txt:
            errors.append(f"{name}: missing Local client disconnected log marker")
        print(f"[SHUTDOWN] {name}: rc={rcs[name]} role={rep['role']} disc={rep['peerDisconnectEvents']} errs={rep['unhandledErrorCount']}")

elif scenario == "4th-client-rejected":
    c3_log = check_log_exceptions("client3.log")
    if "Session full (max 3 players)." not in host_log and "Session full (max 3 players)." not in c3_log:
        errors.append("4th client rejection reason missing from logs")
    if host and host.get("peerDisconnectEvents", -1) != 1:
        errors.append(f"host: expected peerDisconnectEvents == 1, got {host.get('peerDisconnectEvents')}")
    for name, rep in [("client1", c1), ("client2", c2)]:
        if rep and rep.get("peerDisconnectEvents", -1) != 0:
            errors.append(f"{name}: unexpected disconnect(s) {rep.get('peerDisconnectEvents')}")
    c3 = load("client3-metrics.json")
    if validate_schema("client3", c3, require_samples=False):
        if c3["role"] != "Disconnected" or c3["roleConfirmedConnected"]:
            errors.append(f"client3 expected Disconnected & unconfirmed, got {c3['role']}/{c3['roleConfirmedConnected']}")
        if c3["connectedPlayerCount"] != 0 or c3["spawnedVehicleCount"] != 0:
            errors.append(f"client3 expected 0 players/vehicles")
        print(f"[REJECT] client3: rc={rcs['client3']} role={c3['role']} disc={c3['peerDisconnectEvents']} errs={c3['unhandledErrorCount']}")

if errors:
    print(f"FAIL [{scenario}]:", file=sys.stderr)
    for e in errors:
        print(f"  - {e}", file=sys.stderr)
    sys.exit(1)

print(f"PASS [{scenario}]")
PY
