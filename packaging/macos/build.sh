#!/usr/bin/env bash
# Builds "OLED Look.app" and its .dmg into dist/.   Usage: packaging/macos/build.sh arm64|x64
# Needs the .NET 10 SDK and Xcode command line tools.
set -euo pipefail
cd "$(dirname "$0")/../.."
arch=${1:?arm64 or x64}
version=$(tr -d '[:space:]' < VERSION)
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
mkdir -p dist

dotnet publish src/desktop/OledLook.csproj -c Release -r "osx-$arch" -o "$work/app"

app="$work/dmg/OLED Look.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$work/icon.iconset"
cp -R "$work/app/." "$app/Contents/MacOS/"
chmod 755 "$app/Contents/MacOS/OledLook"
for s in 16 32 128 256 512; do
  sips -z $s $s assets/icon.png --out "$work/icon.iconset/icon_${s}x$s.png" > /dev/null
  sips -z $((s * 2)) $((s * 2)) assets/icon.png --out "$work/icon.iconset/icon_${s}x$s@2x.png" > /dev/null
done
cp LICENSE "$app/Contents/Resources/"
iconutil -c icns "$work/icon.iconset" -o "$app/Contents/Resources/icon.icns"
cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>OLED Look</string>
<key>CFBundleDisplayName</key><string>OLED Look</string>
<key>CFBundleIdentifier</key><string>io.github.manas-thakur.oled-look</string>
<key>CFBundleExecutable</key><string>OledLook</string>
<key>CFBundleIconFile</key><string>icon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>$version</string>
<key>CFBundleVersion</key><string>$version</string>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>LSUIElement</key><true/>
<key>NSHighResolutionCapable</key><true/>
</dict></plist>
EOF
plutil -lint "$app/Contents/Info.plist"

# Signed without an Apple developer certificate, so macOS asks the user to approve the first launch.
find "$app/Contents/MacOS" -name '*.dylib' -exec codesign --force -s - {} \;
codesign --force -s - "$app"
codesign --verify --deep --strict "$app"

ln -s /Applications "$work/dmg/Applications"
dmg="dist/OLED-Look-$version-macos-$([ "$arch" = arm64 ] && echo apple-silicon || echo intel).dmg"
# hdiutil guesses the size and sometimes guesses too low, so give it room. It is also sometimes briefly busy.
size=$(( $(du -sm "$work/dmg" | cut -f1) + 40 ))
for try in 1 2 3; do
  hdiutil create -size "${size}m" -volname "OLED Look" -srcfolder "$work/dmg" -ov -format UDZO "$dmg" && break
  [ $try = 3 ] && exit 1
  sleep 5
done
ls -l dist
