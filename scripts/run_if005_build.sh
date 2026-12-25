#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
PROJECT_DIR="${REPO_ROOT}/Game"
UNITY_VERSION="6000.7.1f1"
UNITY_BIN="${UNITY_BIN:-/Applications/Unity/Hub/Editor/${UNITY_VERSION}/Unity.app/Contents/MacOS/Unity}"
PLAYBACK_ENGINES_DIR="$(cd "$(dirname "${UNITY_BIN}")/../../.." && pwd)/PlaybackEngines"
OUT_DIR="${PROJECT_DIR}/Logs/if005"
WITH_WINDOWS=0
SKIP_SETUP=0
SKIP_TESTS=0
SKIP_MAC_BUILD=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --with-windows) WITH_WINDOWS=1; shift ;;
    --skip-setup) SKIP_SETUP=1; shift ;;
    --skip-tests) SKIP_TESTS=1; shift ;;
    --skip-mac-build) SKIP_MAC_BUILD=1; shift ;;
    --out-dir) OUT_DIR="$2"; shift 2 ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done

mkdir -p "${OUT_DIR}"

if [[ ! -x "${UNITY_BIN}" ]]; then
  echo "FAIL: Unity editor not found at ${UNITY_BIN}" >&2
  exit 2
fi

if [[ ! -d "${PROJECT_DIR}/Assets" ]]; then
  echo "FAIL: Unity project not found at ${PROJECT_DIR}" >&2
  exit 2
fi

# Check available disk space in GiB (minimum 8 GiB reserve; warn below 15 GiB).
FREE_GIB=$(df -k "${PROJECT_DIR}" | awk 'NR==2 {printf "%d", $4/1024/1024}')
echo "[IF-005 Build] Available disk: ${FREE_GIB} GiB"
if [[ "${FREE_GIB}" -lt 8 ]]; then
  echo "FAIL: Insufficient disk space (${FREE_GIB} GiB < 8 GiB safety reserve)." >&2
  exit 2
elif [[ "${FREE_GIB}" -lt 15 ]]; then
  echo "WARN: Available disk (${FREE_GIB} GiB) is below 15 GiB recommended threshold." >&2
fi

export XDG_CACHE_HOME="${XDG_CACHE_HOME:-${HOME}/Library/Caches}"

check_log_clean() {
  local log_path="$1"
  if grep -Eq "(error CS[0-9]+|warning CS[0-9]+|NullReferenceException|MissingReferenceException)" "${log_path}"; then
    echo "FAIL: Compiler errors/warnings or exceptions found in ${log_path}:" >&2
    grep -E "(error CS[0-9]+|warning CS[0-9]+|NullReferenceException|MissingReferenceException)" "${log_path}" | head -n 20 >&2
    exit 1
  fi
}

if [[ "${SKIP_SETUP}" -eq 0 ]]; then
  echo "[IF-005 Build] 1/5 Running NetworkTestSetup.ConfigureAndVerify (setup pass)..."
  "${UNITY_BIN}" -batchmode -nographics -quit \
    -projectPath "${PROJECT_DIR}" \
    -executeMethod IronFrontier.Editor.NetworkTestSetup.ConfigureAndVerify \
    -logFile "${OUT_DIR}/if005-setup.log"
  check_log_clean "${OUT_DIR}/if005-setup.log"

  echo "[IF-005 Build] 2/5 Running NetworkTestSetup.ConfigureAndVerify (idempotency pass)..."
  "${UNITY_BIN}" -batchmode -nographics -quit \
    -projectPath "${PROJECT_DIR}" \
    -executeMethod IronFrontier.Editor.NetworkTestSetup.ConfigureAndVerify \
    -logFile "${OUT_DIR}/if005-idempotency.log"
  check_log_clean "${OUT_DIR}/if005-idempotency.log"

  for marker in "Bootstrap scene already valid" "EnvironmentTest scene already valid" "NetworkPlaceholderTank prefab already valid" "NetworkTest scene already valid" "changed=False"; do
    if ! grep -q "${marker}" "${OUT_DIR}/if005-idempotency.log"; then
      echo "FAIL: Idempotency marker missing ('${marker}') in ${OUT_DIR}/if005-idempotency.log" >&2
      exit 1
    fi
  done
  echo "[IF-005 Build] Idempotency PASS (all scenes/prefabs reported no changes)."
else
  echo "[IF-005 Build] Skipping setup/idempotency (--skip-setup)."
fi

if [[ "${SKIP_TESTS}" -eq 0 ]]; then
  echo "[IF-005 Build] 3/5 Running EditMode tests..."
  "${UNITY_BIN}" -batchmode -nographics \
    -projectPath "${PROJECT_DIR}" \
    -runTests -testPlatform EditMode \
    -testResults "${OUT_DIR}/if005-editmode.xml" \
    -logFile "${OUT_DIR}/if005-editmode.log"
  python3 - "${OUT_DIR}/if005-editmode.xml" <<'PY'
import sys, xml.etree.ElementTree as ET
r = ET.parse(sys.argv[1]).getroot()
print(f"[IF-005 EditMode] result={r.attrib['result']} total={r.attrib['total']} passed={r.attrib['passed']} failed={r.attrib['failed']} skipped={r.attrib['skipped']} inconclusive={r.attrib['inconclusive']} duration={float(r.attrib['duration']):.3f}s")
if r.attrib['result'] != 'Passed' or int(r.attrib['failed']) != 0:
    sys.exit(1)
PY

  echo "[IF-005 Build] 4/5 Running PlayMode tests..."
  "${UNITY_BIN}" -batchmode -nographics \
    -projectPath "${PROJECT_DIR}" \
    -runTests -testPlatform PlayMode \
    -testResults "${OUT_DIR}/if005-playmode.xml" \
    -logFile "${OUT_DIR}/if005-playmode.log"
  python3 - "${OUT_DIR}/if005-playmode.xml" <<'PY'
import sys, xml.etree.ElementTree as ET
r = ET.parse(sys.argv[1]).getroot()
print(f"[IF-005 PlayMode] result={r.attrib['result']} total={r.attrib['total']} passed={r.attrib['passed']} failed={r.attrib['failed']} skipped={r.attrib['skipped']} inconclusive={r.attrib['inconclusive']} duration={float(r.attrib['duration']):.3f}s")
if r.attrib['result'] != 'Passed' or int(r.attrib['failed']) != 0:
    sys.exit(1)
PY
else
  echo "[IF-005 Build] Skipping tests (--skip-tests)."
fi

if [[ "${SKIP_MAC_BUILD}" -eq 0 ]]; then
  echo "[IF-005 Build] 5/5 Building native macOS ARM64 Development app..."
  "${UNITY_BIN}" -batchmode -nographics -quit \
    -projectPath "${PROJECT_DIR}" \
    -executeMethod IronFrontier.Editor.DesktopBuildPipeline.BuildMacOS \
    -logFile "${OUT_DIR}/if005-build-macos.log"
  check_log_clean "${OUT_DIR}/if005-build-macos.log"
  APP_BIN="${PROJECT_DIR}/Builds/macOS/IronFrontier.app/Contents/MacOS/IronFrontier"
  if [[ ! -x "${APP_BIN}" ]]; then
    echo "FAIL: Built macOS binary missing at ${APP_BIN}" >&2
    exit 1
  fi
  echo "[IF-005 Build] macOS build PASS: $(file "${APP_BIN}") | size=$(du -sh "${PROJECT_DIR}/Builds/macOS/IronFrontier.app" | awk '{print $1}')"
else
  echo "[IF-005 Build] Skipping macOS build (--skip-mac-build)."
fi

if [[ "${WITH_WINDOWS}" -eq 1 ]]; then
  if [[ ! -d "${PLAYBACK_ENGINES_DIR}/WindowsStandaloneSupport" ]]; then
    echo "BLOCKED: windows-mono module is not installed at ${PLAYBACK_ENGINES_DIR}/WindowsStandaloneSupport." >&2
    echo "Install 'Windows Build Support (Mono)' via Unity Hub for Unity ${UNITY_VERSION} after explicit owner approval." >&2
    exit 3
  fi
  echo "[IF-005 Build] Building Windows x64 Mono Development player..."
  "${UNITY_BIN}" -batchmode -nographics -quit \
    -projectPath "${PROJECT_DIR}" \
    -executeMethod IronFrontier.Editor.DesktopBuildPipeline.BuildWindows64 \
    -logFile "${OUT_DIR}/if005-build-windows.log"
  check_log_clean "${OUT_DIR}/if005-build-windows.log"
  WIN_EXE="${PROJECT_DIR}/Builds/Windows64/IronFrontier.exe"
  if [[ ! -f "${WIN_EXE}" ]]; then
    echo "FAIL: Built Windows executable missing at ${WIN_EXE}" >&2
    exit 1
  fi
  echo "[IF-005 Build] Windows build PASS: ${WIN_EXE} | size=$(du -sh "${PROJECT_DIR}/Builds/Windows64" | awk '{print $1}')"
fi

FREE_AFTER_GIB=$(df -k "${PROJECT_DIR}" | awk 'NR==2 {printf "%d", $4/1024/1024}')
echo "[IF-005 Build] Complete. Available disk after build: ${FREE_AFTER_GIB} GiB"
