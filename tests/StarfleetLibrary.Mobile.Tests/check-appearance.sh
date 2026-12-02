#!/usr/bin/env bash
set -euo pipefail

# The same app PID handles every change. No launch/termination between steps.
DEVICE="$1"
APP_PID="$2"
DATA=$(xcrun simctl get_app_container "$DEVICE" com.calvin.starfleetlibrary.mobile data)
COMMANDS="$DATA/Documents/appearance-smoke"
mkdir -p "$COMMANDS"

check_theme() {
  local step="$1" mode="$2" expected="$3" screen="${4:-current}" os="${5:-none}"
  printf '%s:%s:%s:%s:%s' "$step" "$mode" "$expected" "$screen" "$os" > "$COMMANDS/request.tmp"
  mv "$COMMANDS/request.tmp" "$COMMANDS/request"
  for attempt in {1..45}; do
    kill -0 "$APP_PID"
    if [ -f "$COMMANDS/result" ] && grep -q "^$step:" "$COMMANDS/result"; then
      cat "$COMMANDS/result"
      grep -q "^$step:PASS$" "$COMMANDS/result"
      xcrun simctl io "$DEVICE" screenshot "artifacts/simulator/iPhone-live-$step.png"
      return
    fi
    sleep 2
  done
  echo "Timed out checking $step" >&2
  exit 1
}

check_theme dark Dark Dark
check_theme light Light Light
check_theme system-light System Light
xcrun simctl ui "$DEVICE" appearance dark
check_theme system-dark observe Dark current Dark
check_theme pinned-light Light Light
xcrun simctl ui "$DEVICE" appearance light
check_theme pinned-light-os-light observe Light current Light
xcrun simctl ui "$DEVICE" appearance dark
check_theme pinned-light-os-dark observe Light current Dark
check_theme return-system System Dark
check_theme draft-light Light Light editor
check_theme draft-dark Dark Dark
check_theme draft-system System Dark
xcrun simctl ui "$DEVICE" appearance light
check_theme draft-system-light observe Light current Light
check_theme filters-dark Dark Dark filters
check_theme filters-light Light Light filters
check_theme guide Light Light guide
check_theme guide-filters Dark Dark guidefilters
check_theme guide-closed Light Light guide
check_theme friend-collection observe Light friends
check_theme friend-closed observe Light guide
