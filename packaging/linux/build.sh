#!/usr/bin/env bash
# Builds the .deb, .rpm and .tar.gz into dist/.   Usage: packaging/linux/build.sh x64|arm64
# Needs the .NET 10 SDK, dpkg-deb and rpmbuild.
set -euo pipefail
cd "$(dirname "$0")/../.."
arch=${1:?x64 or arm64}
case $arch in
  x64) deb=amd64; rpm=x86_64 ;;
  arm64) deb=arm64; rpm=aarch64 ;;
  *) echo "Unknown architecture: $arch" >&2; exit 2 ;;
esac
version=$(tr -d '[:space:]' < VERSION)
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
mkdir -p dist

dotnet publish src/desktop/OledLook.csproj -c Release -r "linux-$arch" -o "$work/app"
chmod 755 "$work/app" "$work/app/OledLook"

root=$work/root
mkdir -p "$root/usr/bin" "$root/usr/lib"
cp -r "$work/app" "$root/usr/lib/oled-look"
ln -s ../lib/oled-look/OledLook "$root/usr/bin/oled-look"
install -Dm644 packaging/linux/oled-look.desktop "$root/usr/share/applications/oled-look.desktop"
install -Dm644 assets/icon-256.png "$root/usr/share/icons/hicolor/256x256/apps/oled-look.png"
install -Dm644 LICENSE "$root/usr/share/doc/oled-look/copyright"

# .deb
cp -r "$root" "$work/deb"
mkdir "$work/deb/DEBIAN"
cat > "$work/deb/DEBIAN/control" <<EOF
Package: oled-look
Version: $version
Architecture: $deb
Maintainer: Manas-thakur <Manas-thakur@users.noreply.github.com>
Installed-Size: $(du -sk "$root" | cut -f1)
Depends: libc6, libgcc-s1, libstdc++6, libx11-6, libxrandr2, libxcursor1, libxi6, libxext6, libice6, libsm6, libfontconfig1
Section: utils
Priority: optional
Homepage: https://github.com/Manas-thakur/oled-look
Description: Display profiles with deeper blacks and richer color
 Tray app that adjusts contrast, shadow depth, warmth, saturation and
 brightness, with profiles you can switch from anywhere.
EOF
dpkg-deb --root-owner-group --build "$work/deb" "dist/oled-look_${version}_$deb.deb"

# .rpm
cat > "$work/oled-look.spec" <<EOF
%global debug_package %{nil}
%global __os_install_post %{nil}
%global _build_id_links none
Name: oled-look
Version: $version
Release: 1
Summary: Display profiles with deeper blacks and richer color
License: MIT
URL: https://github.com/Manas-thakur/oled-look
AutoReqProv: no
Requires: glibc, libgcc, libstdc++, libX11, libXrandr, libXcursor, libXi, libXext, libICE, libSM, fontconfig
%description
Tray app that adjusts contrast, shadow depth, warmth, saturation and
brightness, with profiles you can switch from anywhere.
%install
cp -a $root/. %{buildroot}/
%files
%defattr(-,root,root,-)
/usr/lib/oled-look
/usr/bin/oled-look
/usr/share/applications/oled-look.desktop
/usr/share/icons/hicolor/256x256/apps/oled-look.png
/usr/share/doc/oled-look
EOF
rpmbuild -bb --quiet --target "$rpm" --define "_topdir $work/rpm" --define "_rpmdir $PWD/dist" \
  --define "_rpmfilename oled-look-$version.$rpm.rpm" "$work/oled-look.spec"

# .tar.gz for everything else
tar=$work/oled-look-$version
mkdir "$tar"
cp -r "$work/app" "$tar/app"
cp packaging/linux/oled-look.desktop assets/icon-256.png LICENSE "$tar/"
install -m755 packaging/linux/install.sh "$tar/install.sh"
tar -C "$work" --owner=0 --group=0 -czf "dist/oled-look-$version-linux-$arch.tar.gz" "oled-look-$version"
ls -l dist
