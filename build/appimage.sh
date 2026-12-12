#!/usr/bin/env bash
# Builds publish/TileSharp-x86_64.AppImage: the desktop app published self-contained for linux-x64 (so no .NET is
# needed to run it), packed with appimagetool. APPIMAGE_VERSION, if set, goes into the AppImage's metadata.
# RUNTIME_FILE, if set, is the AppImage runtime to embed; otherwise appimagetool downloads the latest one.
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
out=$root/publish
appdir=$out/TileSharp.AppDir
rm -rf "$appdir"

# MSBuild would take a VERSION variable as the assembly version
env -u VERSION dotnet publish "$root/TileSharp.Desktop" -c Release -r linux-x64 --self-contained -o "$appdir/usr/bin"

cat > "$appdir/AppRun" <<'EOF'
#!/bin/sh
here=$(dirname "$(readlink -f "$0")")
exec "$here/usr/bin/TileSharp.Desktop" "$@"
EOF
chmod +x "$appdir/AppRun"

cat > "$appdir/tilesharp.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=TileSharp
Comment=A map editor for 2D games
Exec=TileSharp.Desktop %F
Icon=tilesharp
Categories=Development;Graphics;
Terminal=false
EOF

cp "$root/TileSharp/Assets/tilesharp.svg" "$appdir/tilesharp.svg"
ln -sf tilesharp.svg "$appdir/.DirIcon"

ARCH=x86_64 VERSION=${APPIMAGE_VERSION:-} appimagetool ${RUNTIME_FILE:+--runtime-file "$RUNTIME_FILE"} "$appdir" "$out/TileSharp-x86_64.AppImage"
