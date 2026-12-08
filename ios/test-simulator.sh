#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p work/ios
project=ios/StarfleetLibrary.xcodeproj
scheme=StarfleetLibrary
xcrun simctl list devices available -j >work/ios/devices.json
destination=$(jq -r '[.devices | to_entries[] | select(.key | contains("SimRuntime.iOS-")) | .value[] |
  select(.isAvailable and (.name | startswith("iPhone")))] | first | .udid // empty' work/ios/devices.json)
if [[ -z "$destination" ]]; then
  xcrun simctl list runtimes
  echo "Install an iPhone simulator runtime in Xcode." >&2
  exit 1
fi
fixture_project=tests/StarfleetLibrary.Server.Tests/StarfleetLibrary.Server.Tests.csproj
dotnet build "$fixture_project" -c Release --nologo
xcrun simctl boot "$destination" 2>/dev/null || true
fixture_log=work/ios/fixture.log
dotnet run --project "$fixture_project" -c Release --no-build --no-restore -- --browser >"$fixture_log" 2>&1 &
fixture=$!
trap 'kill "$fixture" 2>/dev/null || true' EXIT

# Fixture failures can include session cookies. Only print the names of completed checks.
fixture_progress() {
  grep '^PASS ' "$fixture_log" | tail -n 3 >&2 || true
}

deadline=$((SECONDS + 360))
until grep -Fxq BROWSER_FIXTURE_READY "$fixture_log"; do
  if ! kill -0 "$fixture" 2>/dev/null; then
    status=0
    wait "$fixture" || status=$?
    echo "Fixture exited before readiness (status $status)." >&2
    fixture_progress
    exit 1
  fi
  if (( SECONDS >= deadline )); then
    echo "Fixture readiness timed out after six minutes." >&2
    fixture_progress
    exit 1
  fi
  sleep 1
done
# Xcode strips TEST_RUNNER_ before passing these temporary fixture credentials to XCTest.
export TEST_RUNNER_STARFLEET_TEST_SERVER=http://localhost:5268
export TEST_RUNNER_LIBRARY_FIXTURE_EMAIL="$(jq -r .loginEmail work/browser-fixture.json)"
export TEST_RUNNER_LIBRARY_FIXTURE_PASSWORD="$(jq -r .loginPassword work/browser-fixture.json)"
export TEST_RUNNER_LIBRARY_FIXTURE_ADMIN_SESSION="$(jq -er .cookie work/browser-fixture.json)"
xcodebuild test -project "$project" -scheme "$scheme" -configuration Debug \
  -destination "platform=iOS Simulator,id=$destination" -parallel-testing-enabled NO \
  -derivedDataPath work/ios/simulator
