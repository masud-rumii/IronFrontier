#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
APP="$ROOT/Game/Builds/macOS/v0.26-cp5/IronFrontier.app"
if [ ! -d "$APP" ]; then
  echo "ERROR: Build not found at $APP"
  exit 1
fi
echo "Launching IronFrontier v0.26-cp5 — Operation Monsoon: Abandoned District..."
echo "Controls: WASD drive | Mouse aim | LMB fire | RMB free-look | Shift gunner view | O audio/crew settings | F5 reset"
open -n "$APP" --args -ironfrontier-scene OperationMonsoon -screen-width 1920 -screen-height 1080 -screen-fullscreen 0

