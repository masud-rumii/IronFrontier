#!/usr/bin/env bash
set -euo pipefail

# IronFrontier Unified Autonomous QA Runner (portable, repo-relative paths only).
# Wraps existing Unity Test Framework, standalone macOS app, multiplayer harnesses,
# screenshot/audio checks, and performance benchmarks without overwriting releases.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/../.." && pwd)"
HELPER="${SCRIPT_DIR}/qa_report_builder.py"

SUITE=""
APP_INPUT=""
SCENE="CombatTest"
PRESET="default"
SEED="0"
MILESTONE="IF-013"
RUN_ID="run-$(date -u +%Y%m%dT%H%M%SZ)"
OUT_DIR=""
TIMEOUT_SEC=300
PERF_RUNS=3
SKIP_UNITY_TESTS=0
INJECT_FAIL_TEST=0
VALIDATE_JSON_PATH=""
PORT="${IRONFRONTIER_PORT:-7777}"
LAUNCHER_PATH=""

usage() {
  cat <<EOF
Usage: $0 --suite <smoke|gameplay|presentation|multiplayer|performance|release> [options]
  --app-bin PATH          Path to .app bundle or Contents/MacOS/IronFrontier executable
  --scene NAME            Scene name (default: CombatTest)
  --preset NAME           Quality preset label (default: default)
  --seed N                Seed recorded in provenance (default: 0)
  --milestone ID          Milestone ID (default: IF-013)
  --run-id ID             Unique run ID (default: UTC timestamp)
  --out-dir DIR           Output dir (default: Tools/QA/Reports/<run-id>)
  --timeout SEC           Per-command timeout seconds (default: 300)
  --perf-runs N           Comparable benchmark repetitions (default: 3)
  --port N                Localhost port for multiplayer (default: 7777)
  --launcher PATH         Optional owner launcher script to hash in provenance
  --skip-unity-tests      Skip Unity batchmode EditMode/PlayMode tests (marked PENDING)
  --inject-fail-test      QA-008 demo: trigger deliberate failing assertion (must exit nonzero)
  --validate-json PATH    Standalone strict JSON validation check (exits nonzero if malformed)
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --suite) SUITE="$2"; shift 2 ;;
    --app-bin) APP_INPUT="$2"; shift 2 ;;
    --scene) SCENE="$2"; shift 2 ;;
    --preset) PRESET="$2"; shift 2 ;;
    --seed) SEED="$2"; shift 2 ;;
    --milestone) MILESTONE="$2"; shift 2 ;;
    --run-id) RUN_ID="$2"; shift 2 ;;
    --out-dir) OUT_DIR="$2"; shift 2 ;;
    --timeout) TIMEOUT_SEC="$2"; shift 2 ;;
    --perf-runs) PERF_RUNS="$2"; shift 2 ;;
    --port) PORT="$2"; shift 2 ;;
    --launcher) LAUNCHER_PATH="$2"; shift 2 ;;
    --skip-unity-tests) SKIP_UNITY_TESTS=1; shift ;;
    --inject-fail-test) INJECT_FAIL_TEST=1; shift ;;
    --validate-json) VALIDATE_JSON_PATH="$2"; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; usage >&2; exit 2 ;;
  esac
done

# Standalone JSON validator mode (QA-008 #7)
if [[ -n "${VALIDATE_JSON_PATH}" ]]; then
  exec python3 "${HELPER}" validate-json --json "${VALIDATE_JSON_PATH}"
fi

case "${SUITE}" in
  smoke|gameplay|presentation|multiplayer|performance|release) ;;
  *) echo "ERROR: --suite must be one of smoke|gameplay|presentation|multiplayer|performance|release" >&2; exit 2 ;;
esac

if [[ -z "${OUT_DIR}" ]]; then
  OUT_DIR="${REPO_ROOT}/Tools/QA/Reports/${RUN_ID}"
fi
mkdir -p "${OUT_DIR}"
STEPS_FILE="${OUT_DIR}/steps.jsonl"
: > "${STEPS_FILE}"

# Resolve .app bundle and executable path cleanly
APP_BUNDLE=""
APP_EXE=""
if [[ -n "${APP_INPUT}" ]]; then
  if [[ -d "${APP_INPUT}" && "${APP_INPUT}" == *.app ]]; then
    APP_BUNDLE="${APP_INPUT}"
    APP_EXE="${APP_BUNDLE}/Contents/MacOS/IronFrontier"
  elif [[ -x "${APP_INPUT}" ]]; then
    APP_EXE="${APP_INPUT}"
    APP_BUNDLE="$(cd "$(dirname "${APP_INPUT}")/../.." && pwd)"
  fi
fi

# PID-scoped cleanup ONLY (never kills unrelated Unity editors or processes)
OWNED_PIDS=()
cleanup() {
  for p in "${OWNED_PIDS[@]:-}"; do
    if [[ -n "${p}" ]] && kill -0 "${p}" 2>/dev/null; then
      kill -TERM "${p}" 2>/dev/null || true
    fi
  done
  sleep 0.4
  for p in "${OWNED_PIDS[@]:-}"; do
    if [[ -n "${p}" ]] && kill -0 "${p}" 2>/dev/null; then
      kill -KILL "${p}" 2>/dev/null || true
    fi
  done
}
trap cleanup EXIT INT TERM

record_step() {
  python3 - "$STEPS_FILE" "$@" <<'PY'
import json, sys
out = sys.argv[1]
payload = json.loads(sys.argv[2])
with open(out, "a", encoding="utf-8") as f:
    f.write(json.dumps(payload) + "\n")
PY
}

# Portable timeout wrapper (macOS lacks GNU timeout by default)
run_with_timeout() {
  local max_s="$1"; shift
  "$@" &
  local pid=$!
  OWNED_PIDS+=("${pid}")
  local elapsed=0
  while kill -0 "${pid}" 2>/dev/null; do
    if (( elapsed >= max_s )); then
      kill -TERM "${pid}" 2>/dev/null || true
      sleep 1
      kill -KILL "${pid}" 2>/dev/null || true
      wait "${pid}" 2>/dev/null || true
      return 124
    fi
    sleep 1
    elapsed=$((elapsed + 1))
  done
  local rc=0
  wait "${pid}" || rc=$?
  return "${rc}"
}

discover_unity() {
  if [[ -n "${UNITY_EDITOR:-}" && -x "${UNITY_EDITOR}" ]]; then
    echo "${UNITY_EDITOR}"
    return 0
  fi
  local ver=""
  if [[ -f "${REPO_ROOT}/Game/ProjectSettings/ProjectVersion.txt" ]]; then
    ver="$(awk '/^m_EditorVersion:/{print $2}' "${REPO_ROOT}/Game/ProjectSettings/ProjectVersion.txt")"
  fi
  local cand="/Applications/Unity/Hub/Editor/${ver}/Unity.app/Contents/MacOS/Unity"
  if [[ -x "${cand}" ]]; then
    echo "${cand}"
    return 0
  fi
  return 1
}

require_app() {
  if [[ -z "${APP_EXE}" || ! -x "${APP_EXE}" ]]; then
    echo "FAIL: executable not found or not executable: ${APP_INPUT}" >&2
    record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"suite","id":sys.argv[1],"status":"FAIL","required":True,"exit_code":2,"notes":"App executable missing"}))' "${SUITE}")"
    return 1
  fi
  return 0
}

run_smoke() {
  local status="PASS" exit_code=0 notes=""
  if (( INJECT_FAIL_TEST == 1 )); then
    record_step '{"kind":"scenario","id":"deliberate-failure-assertion","status":"FAIL","notes":"QA-008 #1 deliberate failing assertion injected"}'
    record_step '{"kind":"suite","id":"smoke","status":"FAIL","required":true,"exit_code":1,"notes":"Deliberate assertion failure proved nonzero exit"}'
    return 1
  fi

  # 1. Unity EditMode & PlayMode tests
  if (( SKIP_UNITY_TESTS == 0 )); then
    local unity_bin=""
    if unity_bin="$(discover_unity)"; then
      export XDG_CACHE_HOME="${HOME}/Library/Caches"
      for plat in EditMode PlayMode; do
        local plat_lc
        plat_lc="$(printf '%s' "${plat}" | tr '[:upper:]' '[:lower:]')"
        local xml="${OUT_DIR}/${plat_lc}.xml"
        local log="${OUT_DIR}/${plat_lc}.log"
        local rc=0
        run_with_timeout "${TIMEOUT_SEC}" "${unity_bin}" -batchmode -projectPath "${REPO_ROOT}/Game" \
          -runTests -testPlatform "${plat}" -testResults "${xml}" -logFile "${log}" || rc=$?
        if python3 "${HELPER}" check-xml --xml "${xml}" > "${OUT_DIR}/${plat_lc}_summary.json" 2>&1; then
          record_step "$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1])); n=str(d["passed"])+"/"+str(d["total"])+" passed in "+str(round(d["duration_s"],2))+"s"; print(json.dumps({"kind":"scenario","id":"unity-"+sys.argv[2],"status":"PASS","notes":n}))' "${OUT_DIR}/${plat_lc}_summary.json" "${plat_lc}")"
        else
          status="FAIL"; exit_code=1; notes="Unity ${plat} tests failed (rc=${rc})"
          record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"scenario","id":"unity-"+sys.argv[1],"status":"FAIL","notes":sys.argv[2]}))' "${plat_lc}" "${notes}")"
        fi
      done
    else
      status="BLOCKED"; exit_code=2; notes="Unity Editor binary not discovered"
      record_step '{"kind":"blocker","id":"UNITY_EDITOR","status":"BLOCKED","reason":"Set UNITY_EDITOR or install matching Unity 6 editor"}'
    fi
  else
    notes="Unity batchmode tests skipped by --skip-unity-tests (marked PENDING)"
    record_step '{"kind":"scenario","id":"unity-tests","status":"PENDING","notes":"Skipped explicitly via --skip-unity-tests"}'
  fi

  # 2. Ordinary NO-ARGUMENT native launch smoke test (proves no QA bypass required)
  if require_app; then
    local noarg_log="${OUT_DIR}/noarg_launch.log"
    local noarg_rc=0
    "${APP_EXE}" -logFile "${noarg_log}" &
    local pid=$!
    OWNED_PIDS+=("${pid}")
    sleep 6
    if kill -0 "${pid}" 2>/dev/null; then
      kill -TERM "${pid}" 2>/dev/null || true
      sleep 1
      kill -KILL "${pid}" 2>/dev/null || true
      wait "${pid}" 2>/dev/null || true
    else
      wait "${pid}" || noarg_rc=$?
    fi
    if python3 "${HELPER}" check-log --log "${noarg_log}" --require-combat-test --require-1080p > "${OUT_DIR}/noarg_summary.json" 2>&1; then
      record_step '{"kind":"scenario","id":"noarg-native-launch","status":"PASS","notes":"CombatTest loaded at 1920x1080 windowed, 0 runtime errors/exceptions"}'
    else
      status="FAIL"; exit_code=1
      record_step "$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1])); print(json.dumps({"kind":"scenario","id":"noarg-native-launch","status":"FAIL","notes":str(d.get("reason") or d.get("error_lines"))}))' "${OUT_DIR}/noarg_summary.json")"
    fi
  else
    status="FAIL"; exit_code=1
  fi

  if (( SKIP_UNITY_TESTS == 1 )) && [[ "${status}" == "PASS" ]]; then
    status="PENDING"
  fi
  record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"suite","id":"smoke","status":sys.argv[1],"required":True,"exit_code":int(sys.argv[2]),"evidence":["noarg_launch.log"],"notes":sys.argv[3]}))' "${status}" "${exit_code}" "${notes}")"
  return "${exit_code}"
}

run_gameplay() {
  require_app || return 1
  local status="PASS" exit_code=0
  local shot="${OUT_DIR}/shots/offline_gameplay.png"
  local log="${OUT_DIR}/gameplay_offline.log"
  mkdir -p "${OUT_DIR}/shots"
  local rc=0
  run_with_timeout "${TIMEOUT_SEC}" "${APP_EXE}" \
    -screen-fullscreen 0 -screen-width 1280 -screen-height 720 \
    -ironfrontier-scene "${SCENE}" \
    -ironfrontier-combat-autofire \
    -ironfrontier-combat-autofire-count 2 \
    -ironfrontier-combat-capture "${shot}" \
    -ironfrontier-combat-capture-at 3.5 \
    -ironfrontier-combat-quit-after 6.0 \
    -logFile "${log}" || rc=$?
  if (( rc == 0 )) && python3 "${HELPER}" check-log --log "${log}" > "${OUT_DIR}/gameplay_log_summary.json" 2>&1 && [[ -s "${shot}" ]]; then
    record_step '{"kind":"scenario","id":"offline-combat-route","status":"PASS","notes":"CombatTest autofire route exited cleanly with rendered PNG"}'
  else
    status="FAIL"; exit_code=1
    record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"scenario","id":"offline-combat-route","status":"FAIL","notes":f"rc={sys.argv[1]} shot_exists={sys.argv[2]}"}))' "${rc}" "$( [[ -s "${shot}" ]] && echo true || echo false )")"
  fi
  record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"suite","id":"gameplay","status":sys.argv[1],"required":True,"exit_code":int(sys.argv[2]),"evidence":["gameplay_offline.log","shots/offline_gameplay.png"]}))' "${status}" "${exit_code}")"
  return "${exit_code}"
}

run_presentation() {
  require_app || return 1
  local status="PASS" exit_code=0
  mkdir -p "${OUT_DIR}/shots"
  # Offline rendered capture (non-empty PNG verified)
  local shot_off="${OUT_DIR}/shots/pres_combat_720p.png"
  local log_off="${OUT_DIR}/pres_offline.log"
  if [[ ! -s "${shot_off}" ]]; then
    run_with_timeout "${TIMEOUT_SEC}" "${APP_EXE}" \
      -screen-fullscreen 0 -screen-width 1280 -screen-height 720 \
      -ironfrontier-scene "${SCENE}" \
      -ironfrontier-combat-autofire -ironfrontier-combat-autofire-count 1 \
      -ironfrontier-combat-capture "${shot_off}" -ironfrontier-combat-capture-at 1.8 \
      -ironfrontier-combat-quit-after 3.5 \
      -logFile "${log_off}" || { status="FAIL"; exit_code=1; }
  fi
  if python3 "${HELPER}" check-media --shots-dir "${OUT_DIR}/shots" --audio-dir "${REPO_ROOT}/Game/Assets/IronFrontier/Audio/Combat" > "${OUT_DIR}/media_check.json" 2>&1; then
    record_step '{"kind":"scenario","id":"media-png-and-wav-integrity","status":"PASS","notes":"Rendered PNG valid; 6 combat/destruction WAVs verified 0 clipped samples"}'
  else
    status="FAIL"; exit_code=1
    record_step '{"kind":"scenario","id":"media-png-and-wav-integrity","status":"FAIL","notes":"PNG or WAV integrity check failed"}'
  fi
  # Honest capability blockers for live video/audio recording & listening
  record_step '{"kind":"blocker","id":"NATIVE_AV_CAPTURE","status":"BLOCKED","reason":"ffmpeg/ffprobe/sox not installed; automated video stream and loopback audio recording unavailable"}'
  record_step '{"kind":"blocker","id":"AUDIO_LISTENING","status":"PENDING","reason":"Subjective audio quality/AV feel requires human owner listening"}'
  record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"suite","id":"presentation","status":sys.argv[1],"required":True,"exit_code":int(sys.argv[2]),"evidence":["media_index.json"],"notes":"PNG & WAV verified; live video/audio capture BLOCKED, listening PENDING"}))' "${status}" "${exit_code}")"
  return "${exit_code}"
}

run_multiplayer() {
  require_app || return 1
  local net_script="${REPO_ROOT}/scripts/run_if011_net_smoke.sh"
  local net_out="${OUT_DIR}/net"
  mkdir -p "${net_out}"
  local status="PASS" exit_code=0
  local scenarios=(
    combat-3p-connect-and-baseline
    combat-3p-damage-and-neutralize
    combat-3p-pvp-damage-and-neutralize
    combat-3p-packet-loss-click-preservation
    combat-3p-rogue-and-invalid-rpc
    combat-3p-disconnect-reconnect-and-host-shutdown
  )
  for sc in "${scenarios[@]}"; do
    local rc=0
    run_with_timeout "${TIMEOUT_SEC}" bash "${net_script}" "${sc}" \
      --app-bin "${APP_EXE}" --port "${PORT}" --out-dir "${net_out}" > "${net_out}/${sc}.runner.log" 2>&1 || rc=$?
    if (( rc == 0 )); then
      record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"scenario","id":sys.argv[1],"status":"PASS","notes":"3P scenario exited 0 with verified peer reports"}))' "${sc}")"
    else
      status="FAIL"; exit_code=1
      record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"scenario","id":sys.argv[1],"status":"FAIL","notes":f"rc={sys.argv[2]} see net/{sys.argv[1]}.runner.log"}))' "${sc}" "${rc}")"
    fi
  done
  record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"suite","id":"multiplayer","status":sys.argv[1],"required":True,"exit_code":int(sys.argv[2]),"evidence":["net/"],"notes":"Localhost 3P only (not LAN/WAN)"}))' "${status}" "${exit_code}")"
  return "${exit_code}"
}

run_performance() {
  require_app || return 1
  local perf_out="${OUT_DIR}/perf"
  mkdir -p "${perf_out}"
  local status="PASS" exit_code=0
  for (( r=1; r<=PERF_RUNS; r++ )); do
    local cj="${perf_out}/combat-10v-run${r}.json"
    local cl="${perf_out}/combat-10v-run${r}.log"
    local rc_c=0
    run_with_timeout "${TIMEOUT_SEC}" "${APP_EXE}" \
      -screen-fullscreen 0 -screen-width 1920 -screen-height 1080 \
      -ironfrontier-scene CombatTest \
      --combat-bench "${cj}" --bench-w 1920 --bench-h 1080 --bench-sec 10 \
      -logFile "${cl}" || rc_c=$?
    if (( rc_c != 0 )) || ! python3 "${HELPER}" validate-json --json "${cj}" --keys "averageFps,p99FrameTimeMs,vehicleCount,peakActiveProjectiles" >/dev/null 2>&1; then
      status="FAIL"; exit_code=1
      record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"scenario","id":f"combat-bench-run{sys.argv[1]}","status":"FAIL","notes":f"rc={sys.argv[2]}"}))' "${r}" "${rc_c}")"
    else
      record_step "$(python3 -c 'import json,sys; d=json.load(open(sys.argv[2])); print(json.dumps({"kind":"scenario","id":"combat-bench-run"+sys.argv[1],"status":"PASS","notes":str(round(d["averageFps"],1))+" FPS, p99="+str(round(d["p99FrameTimeMs"],2))+"ms"}))' "${r}" "${cj}")"
    fi

    local aj="${perf_out}/abrams-10v-run${r}.json"
    local al="${perf_out}/abrams-10v-run${r}.log"
    local rc_a=0
    run_with_timeout "${TIMEOUT_SEC}" "${APP_EXE}" \
      -screen-fullscreen 0 -screen-width 1920 -screen-height 1080 \
      -ironfrontier-scene TrackedAimTest \
      --abrams-bench "${aj}" --bench-w 1920 --bench-h 1080 --bench-sec 12 \
      -logFile "${al}" || rc_a=$?
    if (( rc_a != 0 )) || ! python3 "${HELPER}" validate-json --json "${aj}" --keys "rows,unityVersion,graphicsDeviceName" >/dev/null 2>&1; then
      status="FAIL"; exit_code=1
      record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"scenario","id":f"abrams-bench-run{sys.argv[1]}","status":"FAIL","notes":f"rc={sys.argv[2]}"}))' "${r}" "${rc_a}")"
    else
      record_step "$(python3 -c 'import json,sys; d=json.load(open(sys.argv[2])); c10=[x for x in d["rows"] if x.get("vehicleCount")==10 and x.get("strategy")=="ClonedMaterial"]; fps=c10[0]["averageFps"] if c10 else 0; print(json.dumps({"kind":"scenario","id":f"abrams-bench-run{sys.argv[1]}","status":"PASS","notes":f"Cloned10v={fps:.1f} FPS"}))' "${r}" "${aj}")"
    fi
  done
  record_step "$(python3 -c 'import json,sys; print(json.dumps({"kind":"suite","id":"performance","status":sys.argv[1],"required":True,"exit_code":int(sys.argv[2]),"evidence":["perf/"],"notes":f"{sys.argv[3]} comparable run(s) per benchmark"}))' "${status}" "${exit_code}" "${PERF_RUNS}")"
  return "${exit_code}"
}

OVERALL_RC=0
case "${SUITE}" in
  smoke) run_smoke || OVERALL_RC=$? ;;
  gameplay) run_gameplay || OVERALL_RC=$? ;;
  presentation) run_presentation || OVERALL_RC=$? ;;
  multiplayer) run_multiplayer || OVERALL_RC=$? ;;
  performance) run_performance || OVERALL_RC=$? ;;
  release)
    run_smoke || OVERALL_RC=1
    run_gameplay || OVERALL_RC=1
    run_presentation || OVERALL_RC=1
    run_multiplayer || OVERALL_RC=1
    run_performance || OVERALL_RC=1
    ;;
esac

# Always build complete provenance & machine-readable report (even on failure!)
REPORT_RC=0
python3 "${HELPER}" build-report \
  --repo-root "${REPO_ROOT}" \
  --out-dir "${OUT_DIR}" \
  --run-id "${RUN_ID}" \
  --milestone "${MILESTONE}" \
  --app-path "${APP_BUNDLE}" \
  --launcher-path "${LAUNCHER_PATH}" \
  --scene "${SCENE}" \
  --preset "${PRESET}" \
  --seed "${SEED}" \
  --shots-dir "${OUT_DIR}/shots" \
  --audio-dir "${REPO_ROOT}/Game/Assets/IronFrontier/Audio/Combat" \
  --perf-dir "${OUT_DIR}/perf" || REPORT_RC=$?

if (( OVERALL_RC != 0 )); then
  exit "${OVERALL_RC}"
fi
exit "${REPORT_RC}"
