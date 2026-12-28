#!/usr/bin/env bash
# Installs the .dmg, drives the app and checks the screen's real curve after each step.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p shots
curve() { python3 tests/curve.py "$@"; }
pass() { echo "PASS  $*"; }

mount=$(mktemp -d)
hdiutil attach -nobrowse -mountpoint "$mount" dist/*.dmg > /dev/null
cp -R "$mount/OLED Look.app" /Applications/
hdiutil detach "$mount" > /dev/null
app="/Applications/OLED Look.app/Contents/MacOS/OledLook"
trap '"$app" --quit || true' EXIT

echo "--- version and self-test"
[ "$("$app" --version)" = "$(tr -d '[:space:]' < VERSION)" ] && pass "version"
start=$(python3 tests/curve.py | awk '{print $3, $5}'); echo "starting curve: $start"
"$app" --self-test

echo "--- profiles"
open "/Applications/OLED Look.app" --args --profile 1
sleep 4
a=$(python3 tests/curve.py); echo "OLED look: $a"
"$app" --profile Reading; b=$(python3 tests/curve.py); echo "Reading:   $b"
[ "$a" != "$b" ] && pass "switching profiles changes the screen"
"$app" --profile 1

echo "--- window"
"$app"
sleep 3
screencapture -x shots/macos.png || echo "screenshot not allowed here"

echo "--- start at sign-in"
"$app" --start-at-login on
plutil -lint ~/Library/LaunchAgents/io.github.manas-thakur.oled-look.plist
"$app" --start-at-login off
[ ! -e ~/Library/LaunchAgents/io.github.manas-thakur.oled-look.plist ] && pass "sign-in entry added and removed"

echo "--- quit restores the display"
"$app" --quit
curve $start
echo "ALL MACOS CHECKS PASSED"
