#!/usr/bin/env bash
# Builds CheeseCAD-x86_64.AppImage (or just the AppDir when appimagetool isn't installed).
#   packaging/appimage/build-appimage.sh [out-dir]
# Needs: .NET SDK, the native shims (cmake -S native -B native/build && cmake --build native/build),
# OCCT/TBB from the system (they are copied in). Get appimagetool from
# https://github.com/AppImage/appimagetool/releases and put it on PATH to produce the .AppImage.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
out="${1:-$root/artifacts/appimage}"
appdir="$out/CheeseCAD.AppDir"
lib="$appdir/usr/lib/cheesecad"
rid=linux-x64

rm -rf "$appdir"
mkdir -p "$lib" "$appdir/usr/bin" "$appdir/usr/share/applications" "$appdir/usr/share/icons/hicolor/scalable/apps" "$appdir/usr/share/mime/packages"

[[ -f "$root/native/build/lib/libcheese_occt.so" ]] || cmake --build "$root/native/build"
for project in CheeseCAD.App CheeseCAD.Cli; do
  dotnet publish "$root/src/$project" -c Release -r "$rid" --self-contained -p:PublishSingleFile=false -o "$lib" --nologo -v quiet
done

# Bundle every shared library the native shims need, except the base system ones every
# desktop has (glibc, libstdc++, GL/X11/fonts must come from the host for drivers to work).
skip='^(linux-vdso|ld-linux|libc\.|libm\.|libdl\.|libpthread\.|librt\.|libstdc\+\+|libgcc_s|libGL|libEGL|libGLX|libGLdispatch|libX|libxcb|libfontconfig|libfreetype|libz\.|libglib|libpcre|libharfbuzz|libpng|libbrotli|libgraphite|libbz2|liblzma|libXau|libexpat|libuuid)'
for so in "$lib"/libcheese_*.so; do
  ldd "$so" | awk '$3 ~ /^\// {print $1, $3}' | while read -r name path; do
    [[ "$name" =~ $skip ]] || cp -nL "$path" "$lib/"
  done
done

cat > "$appdir/AppRun" <<'RUN'
#!/bin/sh
here="$(dirname "$(readlink -f "$0")")"
export LD_LIBRARY_PATH="$here/usr/lib/cheesecad${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
export DOTNET_BUNDLE_EXTRACT_BASE_DIR="${XDG_CACHE_HOME:-$HOME/.cache}/cheesecad"
# `cheesecad.AppImage cli ...` runs the command-line tool.
if [ "$1" = "cli" ]; then shift; exec "$here/usr/lib/cheesecad/cheese" "$@"; fi
exec "$here/usr/lib/cheesecad/CheeseCAD.App" "$@"
RUN
chmod +x "$appdir/AppRun"
ln -s ../lib/cheesecad/CheeseCAD.App "$appdir/usr/bin/cheesecad"

id=io.github.cheesecad.CheeseCAD
cp "$root/packaging/linux/$id.desktop" "$appdir/usr/share/applications/"
cp "$root/packaging/linux/$id.desktop" "$appdir/"
cp "$root/packaging/linux/cheesecad.svg" "$appdir/usr/share/icons/hicolor/scalable/apps/$id.svg"
cp "$root/packaging/linux/cheesecad.svg" "$appdir/$id.svg"
cp "$root/packaging/linux/$id.mime.xml" "$appdir/usr/share/mime/packages/$id.xml"
cp "$root/LICENSE" "$appdir/usr/lib/cheesecad/LICENSE"

echo "AppDir: $appdir ($(du -sh "$appdir" | cut -f1))"
if command -v appimagetool >/dev/null; then
  ARCH=x86_64 appimagetool --no-appstream "$appdir" "$out/CheeseCAD-x86_64.AppImage"
  echo "AppImage: $out/CheeseCAD-x86_64.AppImage"
else
  echo "appimagetool not on PATH: run $appdir/AppRun directly, or install appimagetool to pack it."
fi
