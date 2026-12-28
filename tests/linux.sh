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
eval "$(xdotool search --name '^OLED Look$' getwindowgeometry --shell | grep -E '^(X|Y|HEIGHT)=')"
xdotool mousemove $((X + 90)) $((Y + HEIGHT - 76)) click 1; sleep 1
xdotool mousemove $((X + 917)) $((Y + 125)) click 1; sleep 1; import -window root shots/linux-automation.png
xdotool mousemove $((X + 917)) $((Y + 125)) click 1; sleep 1; oled-look --profile 1
xdotool mousemove $((X + 90)) $((Y + HEIGHT - 34)) click 1; sleep 1; import -window root shots/linux-settings.png
xdotool key alt+F4; sleep 1
if xdotool search --onlyvisible --name '^OLED Look$' > /dev/null; then echo "FAIL  window still open"; exit 1; fi
curve 0.076 0.076
oled-look --profile Reading; curve 0.102 0.081; oled-look --profile 1; pass "still running after the window closes"

echo "--- curve wiped by the system comes back"
xrandr --output "$(xrandr | awk '/ connected/{print $1; exit}')" --gamma 1:1:1
python3 tests/curve.py
sleep 5
curve 0.076 0.076

echo "--- crash: the next run still knows the original"
kill -9 "$app"; sleep 1
curve 0.076 0.076
oled-look --tray >> shots/app.log 2>&1 &
sleep 4
oled-look --quit
curve 0.102 0.102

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

echo "--- start at sign-in"
oled-look --start-at-login on
grep '^Exec="/usr/lib/oled-look/OledLook" --tray$' "$HOME/.config/autostart/oled-look.desktop"
oled-look --start-at-login off
[ ! -e "$HOME/.config/autostart/oled-look.desktop" ] || fail "sign-in entry added and removed"; pass "sign-in entry added and removed"

echo "--- GNOME Wayland calls, against a stand-in service"
dbus-run-session -- bash -c 'python3 tests/mutter_mock.py & sleep 2; WAYLAND_DISPLAY=stand-in oled-look --self-test; r=$?; kill %1; exit $r'

echo "--- other Wayland desktops get a clear message"
r=0; dbus-run-session -- env WAYLAND_DISPLAY=none oled-look --self-test || r=$?
[ $r = 3 ] || fail "unsupported desktop explained"; pass "unsupported desktop explained"
[ ! -s shots/app.log ] || { echo "App output:"; cat shots/app.log; }
echo "ALL LINUX CHECKS PASSED"
