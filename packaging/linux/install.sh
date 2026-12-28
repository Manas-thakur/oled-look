#!/usr/bin/env bash
# Installs OLED Look for the current user, no root needed.   ./install.sh [--uninstall]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
data=${XDG_DATA_HOME:-$HOME/.local/share}
app=$data/oled-look-app
bin=$HOME/.local/bin/oled-look
entry=$data/applications/oled-look.desktop
icon=$data/icons/hicolor/256x256/apps/oled-look.png

if [ -x "$app/OledLook" ]; then "$app/OledLook" --quit || true; fi
if [ "${1:-}" = --uninstall ]; then
  rm -rf "$app"
  rm -f "$bin" "$entry" "$icon" "${XDG_CONFIG_HOME:-$HOME/.config}/autostart/oled-look.desktop"
  echo "OLED Look removed. Your profiles are still in ${XDG_CONFIG_HOME:-$HOME/.config}/oled-look"
  exit 0
fi
rm -rf "$app"
mkdir -p "$data" "$(dirname "$bin")"
cp -r "$here/app" "$app"
ln -sf "$app/OledLook" "$bin"
install -Dm644 "$here/icon-256.png" "$icon"
install -Dm644 "$here/oled-look.desktop" "$entry"
sed -i "s|^Exec=.*|Exec=\"$app/OledLook\"|" "$entry"
echo "Installed. Open OLED Look from your app menu, or run: $bin"
