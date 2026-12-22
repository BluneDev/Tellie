#!/bin/bash
# Builds the Tellie AppImage on a machine that has VLC's libraries (libvlc5, vlc-plugin-*) and appimagetool.
# Usage: build-appimage.sh <publish folder> <output .AppImage> [work folder]
# <publish folder> is the output of: dotnet publish src/Tellie.App.Linux -c Release -r linux-x64 --self-contained
set -e
PUB=$(readlink -f "$1"); OUT=$(readlink -m "$2"); HERE=$(dirname "$(readlink -f "$0")")
WORK=${3:-$(mktemp -d)}
AD=$WORK/AppDir
rm -rf "$AD"; mkdir -p "$AD/usr/app" "$AD/usr/lib/vlc" "$(dirname "$OUT")"
cp -r "$PUB"/. "$AD/usr/app/"
chmod +x "$AD/usr/app/Tellie"
V=/usr/lib/x86_64-linux-gnu
cp -r $V/vlc/plugins "$AD/usr/lib/vlc/plugins"
rm -rf "$AD"/usr/lib/vlc/plugins/{lua,gui,visualization}
rm -f "$AD/usr/lib/vlc/plugins/plugins.dat"
# Every shared library the VLC core and its plugins need, except the ones a desktop always has (C library, X, GL, Wayland,
# and fonts: an older bundled fontconfig cannot read the settings of a newer system).
# libdrm and libXfixes stay in: VLC's H.264 decoder needs both.
EXCLUDE='^(libfontconfig|libfreetype|libharfbuzz|libexpat|libc|libm|libdl|libpthread|librt|libresolv|libutil|ld-linux.*|libX11|libxcb|libGL|libGLX|libGLdispatch|libEGL|libgbm|libwayland-.*|libgcc_s|libstdc\+\+|linux-vdso.*)\.so'
{ ldd $V/libvlc.so.5 $V/libvlccore.so.9; find "$AD/usr/lib/vlc/plugins" -name '*.so' -exec ldd {} +; } 2>/dev/null \
  | awk '/=> \//{print $3}' | sort -u | while read -r lib; do
      b=$(basename "$lib"); [[ "$b" =~ $EXCLUDE ]] && continue; cp -n "$lib" "$AD/usr/lib/"
  done
cp $V/libvlc.so.5* $V/libvlccore.so.9* "$AD/usr/lib/"
# A plugin cache beside the plugins, so VLC does not scan every file at each start.
LD_LIBRARY_PATH="$AD/usr/lib" $V/vlc/vlc-cache-gen "$AD/usr/lib/vlc/plugins" || echo "cache-gen failed (not fatal)"
cp "$HERE/AppRun" "$HERE/tellie.desktop" "$HERE/tellie.png" "$AD/"
chmod +x "$AD/AppRun"
ARCH=x86_64 appimagetool --appimage-extract-and-run "$AD" "$OUT"
ls -la "$OUT"
