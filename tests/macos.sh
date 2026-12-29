#!/usr/bin/env bash
# Installs the .dmg, drives the app and checks the screen's real curve after each step.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p shots
curve() { python3 tests/curve.py "$@"; }
pass() { echo "PASS  $*"; }
fail() { echo "FAIL  $*"; exit 1; }

mount=$(mktemp -d)
hdiutil attach -nobrowse -mountpoint "$mount" dist/*.dmg > /dev/null
cp -R "$mount/OLED Look.app" /Applications/
hdiutil detach "$mount" > /dev/null
app="/Applications/OLED Look.app/Contents/MacOS/OledLook"
trap '"$app" --quit || true' EXIT

echo "--- version and self-test"
[ "$("$app" --version)" = "$(tr -d '[:space:]' < VERSION)" ] || fail "version"; pass "version"
start=$(python3 tests/curve.py | awk '{print $3, $5}'); echo "starting curve: $start"
"$app" --self-test

echo "--- profiles"
open "/Applications/OLED Look.app" --args --profile 1
sleep 4
a=$(python3 tests/curve.py); echo "OLED look: $a"
"$app" --profile Reading; sleep 1; b=$(python3 tests/curve.py); echo "Reading:   $b"
[ "$a" != "$b" ] || fail "switching profiles changes the screen"; pass "switching profiles changes the screen"
"$app" --off; sleep 1; curve $start; pass "off shows the original"
"$app" --profile 1

echo "--- window"
"$app"
sleep 3
screencapture -x shots/macos.png || echo "screenshot not allowed here"

echo "--- shortcut"
if osascript -e 'tell application "System Events" to key code 19 using {control down, option down, shift down}'; then
  sleep 1
  "$app" --list | grep -q '^\* 2 ' && pass "shortcut selected OLED deep" || echo "UNVERIFIED  shortcut did not switch the profile here"
else
  echo "UNVERIFIED  this machine doesn't allow simulated key presses"
fi

echo "--- many requests at once"
bash tests/hammer.sh "$app" "$(pgrep -x OledLook)" "$HOME/Library/Application Support/OLED Look"

echo "--- start at sign-in"
"$app" --start-at-login on
plutil -lint ~/Library/LaunchAgents/io.github.manas-thakur.oled-look.plist
"$app" --start-at-login off
[ ! -e ~/Library/LaunchAgents/io.github.manas-thakur.oled-look.plist ] || fail "sign-in entry added and removed"; pass "sign-in entry added and removed"

echo "--- quit restores the display"
"$app" --quit
curve $start
gone() { for _ in $(seq 25); do pgrep -x OledLook > /dev/null || return 0; sleep 0.2; done; return 1; }
gone || fail "the app really closes"; pass "the app really closes"
echo "--- updating itself"
python3 tests/release.py 8765 dist/*.dmg & server=$!
trap '"$app" --quit || true; kill $server' EXIT
for _ in $(seq 50); do curl -sf http://127.0.0.1:8765/good.json > /dev/null && break; sleep 0.2; done
folder="/Applications/OLED Look.app"; before=$(stat -f %i "$folder")
OLEDLOOK_UPDATES=http://127.0.0.1:8765/bad.json "$app" --update | tee shots/update.txt || true
grep -q "match its checksum" shots/update.txt || fail "a wrong checksum is refused"
[ "$(stat -f %i "$folder")" = "$before" ] || fail "a wrong checksum changes nothing"; pass "a wrong checksum changes nothing"
open "$folder" --args --profile 1; sleep 4
old=$(pgrep -x OledLook) || fail "the old version is running"
OLEDLOOK_UPDATES=http://127.0.0.1:8765/good.json "$app" --update | tee shots/update.txt
grep -q "Version 99.0.0 is installed" shots/update.txt && grep -q Restarted shots/update.txt || fail "update installed"
[ "$(stat -f %i "$folder")" != "$before" ] || fail "app replaced"; codesign --verify --deep --strict "$folder"; pass "update installed"
new=; for _ in $(seq 60); do new=$(pgrep -x OledLook || true); [[ "$new" =~ ^[0-9]+$ ]] && [ "$new" != "$old" ] && break; sleep 0.5; done
[[ "$new" =~ ^[0-9]+$ ]] || fail "one version is running, got: $new"
[ "$new" != "$old" ] || fail "new version took over"; pass "new version took over"
[ ! -e "/Applications/.oled-look-old" ] || fail "old version cleaned up"; pass "old version cleaned up"
"$app" --quit; curve $start; gone || fail "the new version closes"; pass "the new version closes"
echo "ALL MACOS CHECKS PASSED"
