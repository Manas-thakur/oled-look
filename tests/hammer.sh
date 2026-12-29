#!/usr/bin/env bash
# Sends the running app many requests, several at a time, and checks that it stays alive, stays small and logs nothing.
#   hammer.sh APP PID SETTINGS_FOLDER
set -euo pipefail
app=$1 pid=$2 data=$3
size() { ps -o rss= -p "$pid" | tr -d ' '; }
round() { for i in $(seq "$1"); do ("$app" "${@:2}" > /dev/null 2>&1 || true) & done; }
burst() { for n in 1 2 3 4 5; do round 1 --profile $n; round 1 --toggle; round 1; round 1 --list; wait_all; done; }
wait_all() { for j in $(jobs -p); do wait "$j" 2> /dev/null || true; done; }
burst; sleep 1; before=$(size)
end=$((SECONDS + 25)); n=0
while [ $SECONDS -lt $end ]; do burst; n=$((n + 20)); done
sleep 1
kill -0 "$pid" 2> /dev/null || { echo "FAIL  the app died after $n requests"; cat "$data/errors.log" 2> /dev/null; exit 1; }
after=$(size)
[ ! -e "$data/errors.log" ] || { echo "FAIL  errors were logged"; head -40 "$data/errors.log"; exit 1; }
[ "$after" -lt $((before * 3 / 2 + 60000)) ] || { echo "FAIL  memory grew from $before to $after KB"; exit 1; }
"$app" --on; "$app" --profile 1
echo "PASS  still running after $n requests, memory $((before / 1024)) -> $((after / 1024)) MB"
