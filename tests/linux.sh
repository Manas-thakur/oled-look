#!/usr/bin/env bash
# Drives the installed Linux app on a virtual screen and checks the screen's real curve after each step.
# Needs: xvfb openbox xdotool imagemagick x11-xserver-utils python3-dbus python3-gi dbus xterm
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p shots
export DISPLAY=:99 HOME; HOME=$(mktemp -d)
unset WAYLAND_DISPLAY XDG_CONFIG_HOME
curve() { python3 tests/curve.py "$@"; }
pass() { echo "PASS  $*"; }
fail() { echo "FAIL  $*"; exit 1; }
# -noreset: otherwise the virtual screen forgets its curve whenever its last program closes.
Xvfb :99 -screen 0 1280x900x24 -noreset > /dev/null 2>&1 &
for _ in $(seq 50); do xrandr > /dev/null 2>&1 && break; sleep 0.2; done
xrandr > /dev/null
openbox > /dev/null 2>&1 &
sleep 1
trap 'kill $(jobs -p) 2> /dev/null || true' EXIT

echo "--- version and self-test"
[ "$(oled-look --version)" = "$(tr -d '[:space:]' < VERSION)" ] || fail "version"; pass "version"
oled-look --self-test
curve 0.102 0.102

echo "--- profiles"
oled-look --profile 1 > shots/app.log 2>&1 & app=$!
curve 0.076 0.076
oled-look --profile Reading; curve 0.102 0.081
oled-look --off; curve 0.102 0.102; oled-look --list | grep -q '^\* 0  Original' || fail "off shows the original"; pass "off shows the original"
oled-look --toggle; curve 0.102 0.081
if oled-look --profile Nonsense 2> /dev/null; then echo "FAIL  unknown profile accepted"; exit 1; else pass "unknown profile refused"; fi

echo "--- shortcut from another app"
xdotool key ctrl+alt+shift+1
curve 0.076 0.076
oled-look --list | grep -q '^\* 1  OLED look' || fail "shortcut selected OLED look"; pass "shortcut selected OLED look"
xdotool key ctrl+alt+shift+0; curve 0.102 0.102
xdotool key ctrl+alt+shift+0; curve 0.076 0.076; pass "shortcut 0 turns it off and on"

echo "--- window"
oled-look
sleep 3
import -window root shots/linux.png
xdotool search --name '^OLED Look$' > /dev/null || fail "window open"; pass "window open"
win=$(xdotool search --onlyvisible --name '^OLED Look$' | tail -1)
click() { xdotool mousemove --window "$win" "$1" "$2" click 1; sleep 1; }
saved() { grep -Eq "$1" "$HOME/.config/oled-look/profiles.json"; }
click 90 668; click 917 125; import -window root shots/linux-automation.png
saved '"ScheduleOn": *true' || fail "schedule switch works by mouse"; pass "schedule switch works by mouse"
click 917 125; saved '"ScheduleOn": *false' || fail "schedule switch turns off again"; pass "schedule switch turns off again"
click 90 707; import -window root shots/linux-settings.png
click 917 148; saved '"Fade": *false' || fail "settings page opens and its fade switch works"; pass "settings page opens and its fade switch works"
click 917 148
oled-look --profile 1
xdotool key alt+F4; sleep 1
if xdotool search --onlyvisible --name '^OLED Look$' > /dev/null; then echo "FAIL  window still open"; exit 1; fi
curve 0.076 0.076
oled-look --profile Reading; curve 0.102 0.081; oled-look --profile 1; pass "still running after the window closes"

echo "--- curve wiped by the system comes back"
xrandr --output "$(xrandr | awk '/ connected/{print $1; exit}')" --gamma 1:1:1
python3 tests/curve.py
sleep 5
curve 0.076 0.076

echo "--- many requests at once"
bash tests/hammer.sh oled-look "$app" "$HOME/.config/oled-look"
curve 0.076 0.076

echo "--- crash: the next run still knows the original"
kill -9 "$app"; sleep 1
curve 0.076 0.076
oled-look --tray >> shots/app.log 2>&1 &
sleep 4
oled-look --quit
curve 0.102 0.102

echo "--- damaged settings come back from the last good copy"
oled-look --profile Reading >> shots/app.log 2>&1 & sleep 3; oled-look --quit
: > "$HOME/.config/oled-look/profiles.json"
oled-look --list | grep -q '^\* 4  Reading' || fail "settings recovered"; pass "settings recovered"

echo "--- a profile for one app"
python3 - "$HOME/.config/oled-look/profiles.json" <<'PY'
import json, sys
s = json.load(open(sys.argv[1]))
s["AppsOn"], s["Apps"] = True, [{"App": "xterm", "Profile": "Reading"}]
json.dump(s, open(sys.argv[1], "w"))
PY
oled-look --profile 1 >> shots/app.log 2>&1 &
curve 0.076 0.076
xterm & term=$!
curve 0.102 0.081
kill $term
curve 0.076 0.076
oled-look --quit
curve 0.102 0.102; pass "the app's profile comes and goes with it"

echo "--- normal stop signal restores the display"
oled-look --profile 1 >> shots/app.log 2>&1 & app=$!
curve 0.076 0.076
kill -TERM "$app"
curve 0.102 0.102
for t in 0.1 0.3 0.5 0.6 0.7 0.8 0.9 1.0 1.2 1.5; do   # also at any moment while it is starting
  oled-look --profile 1 >> shots/app.log 2>&1 & app=$!
  sleep $t; kill -TERM "$app" 2> /dev/null || true
  for _ in $(seq 100); do kill -0 "$app" 2> /dev/null || break; sleep 0.1; done
  ! kill -0 "$app" 2> /dev/null || fail "stopped $t s after starting, but still running"
  curve 0.102 0.102 > /dev/null || fail "stopped $t s after starting, and the display wasn't restored"
done
pass "a stop signal while starting restores the display too"

echo "--- start at sign-in"
oled-look --start-at-login on
grep '^Exec="/usr/lib/oled-look/OledLook" --tray$' "$HOME/.config/autostart/oled-look.desktop"
oled-look --start-at-login off
[ ! -e "$HOME/.config/autostart/oled-look.desktop" ] || fail "sign-in entry added and removed"; pass "sign-in entry added and removed"

echo "--- updating itself"
python3 tests/release.py 8765 dist/*linux-*.tar.gz & server=$!
for _ in $(seq 50); do curl -sf http://127.0.0.1:8765/good.json > /dev/null && break; sleep 0.2; done
tar -xzf dist/*linux-*.tar.gz -C "$HOME"; "$HOME"/oled-look-*/install.sh > /dev/null
own=$HOME/.local/share/oled-look-app; before=$(stat -c %i "$own")
export OLEDLOOK_UPDATES=http://127.0.0.1:8765/bad.json
"$own/OledLook" --update | tee shots/update.txt || true
grep -q "match its checksum" shots/update.txt || fail "a wrong checksum is refused"
[ "$(stat -c %i "$own")" = "$before" ] || fail "a wrong checksum changes nothing"; pass "a wrong checksum changes nothing"
export OLEDLOOK_UPDATES=http://127.0.0.1:8765/good.json
"$own/OledLook" --profile 1 >> shots/app.log 2>&1 & app=$!
curve 0.076 0.076
"$own/OledLook" --update | tee shots/update.txt
grep -q "Version 99.0.0 is installed" shots/update.txt && grep -q Restarted shots/update.txt || fail "update installed"
[ "$(stat -c %i "$own")" != "$before" ] || fail "app folder replaced"; pass "update installed"
for _ in $(seq 50); do kill -0 "$app" 2> /dev/null || break; sleep 0.2; done
if kill -0 "$app" 2> /dev/null; then fail "old version closed"; fi; pass "old version closed"
sleep 3; "$own/OledLook" --profile Reading; curve 0.102 0.081; pass "new version is running"
[ ! -e "$HOME/.local/share/.oled-look-old" ] || fail "old version cleaned up"; pass "old version cleaned up"
"$own/OledLook" --quit; curve 0.102 0.102
oled-look --update | tee shots/update.txt
grep -q "Version 99.0.0 is available" shots/update.txt || fail "system packages only get told"; pass "system packages only get told"
unset OLEDLOOK_UPDATES; kill $server

echo "--- GNOME Wayland calls, against a stand-in service"
dbus-run-session -- bash -c 'python3 tests/mutter_mock.py & sleep 2; WAYLAND_DISPLAY=stand-in oled-look --self-test; r=$?; kill %1; exit $r'

echo "--- other Wayland desktops get a clear message"
r=0; dbus-run-session -- env WAYLAND_DISPLAY=none oled-look --self-test || r=$?
[ $r = 3 ] || fail "unsupported desktop explained"; pass "unsupported desktop explained"
[ ! -s shots/app.log ] || { echo "App output:"; cat shots/app.log; }
echo "ALL LINUX CHECKS PASSED"
