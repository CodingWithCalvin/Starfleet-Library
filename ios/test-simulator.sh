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
xcrun simctl boot "$destination" 2>/dev/null || true
dotnet run --project tests/StarfleetLibrary.Server.Tests -c Release -- --browser >work/ios/fixture.log 2>&1 &
fixture=$!
trap 'kill "$fixture" 2>/dev/null || true' EXIT
for ((i=0;i<240;i++)); do
  if grep -q BROWSER_FIXTURE_READY work/ios/fixture.log; then break; fi
  if ! kill -0 "$fixture" 2>/dev/null; then tail -50 work/ios/fixture.log; exit 1; fi
  sleep 1
done
grep -q BROWSER_FIXTURE_READY work/ios/fixture.log || { echo "Fixture startup timed out"; exit 1; }
# Xcode strips TEST_RUNNER_ before passing these temporary fixture credentials to XCTest.
export TEST_RUNNER_STARFLEET_TEST_SERVER=http://localhost:5268
export TEST_RUNNER_LIBRARY_FIXTURE_EMAIL="$(jq -r .loginEmail work/browser-fixture.json)"
export TEST_RUNNER_LIBRARY_FIXTURE_PASSWORD="$(jq -r .loginPassword work/browser-fixture.json)"
xcodebuild test -project "$project" -scheme "$scheme" -configuration Debug \
  -destination "platform=iOS Simulator,id=$destination" -parallel-testing-enabled NO \
  -derivedDataPath work/ios/simulator
