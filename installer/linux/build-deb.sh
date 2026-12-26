#!/bin/sh
# Builds a Debian package (.deb) from the published Linux x64 folder.
# Usage: sh installer/linux/build-deb.sh [published-folder] [output-file]
set -eu

VERSION="1.0.0"
APP_ID="chowme-3d"
SOURCE_DIR="${1:-build/linux/Chowme-3D-linux-x64}"
OUTPUT_FILE="${2:-build/Chowme-3D-linux-x64.deb}"
STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT

if [ ! -f "$SOURCE_DIR/Chowme" ]; then
    echo "Chowme binary not found in $SOURCE_DIR" >&2
    echo "Usage: sh installer/linux/build-deb.sh [published-folder] [output-file]" >&2
    exit 1
fi
if ! command -v dpkg-deb >/dev/null 2>&1; then
    echo "dpkg-deb is required to build the package" >&2
    exit 1
fi

PKG="$STAGE/${APP_ID}_${VERSION}_amd64"
mkdir -p "$PKG/DEBIAN" "$PKG/opt/$APP_ID" "$PKG/usr/bin" "$PKG/usr/share/applications" \
         "$PKG/usr/share/icons/hicolor/256x256/apps" "$PKG/usr/share/doc/$APP_ID"

cp -R "$SOURCE_DIR/." "$PKG/opt/$APP_ID/"
rm -f "$PKG/opt/$APP_ID/chowme-3d.desktop"
chmod +x "$PKG/opt/$APP_ID/Chowme"
ln -s "/opt/$APP_ID/Chowme" "$PKG/usr/bin/$APP_ID"

ICON="$PKG/usr/share/icons/hicolor/256x256/apps/chowme.png"
if [ -f "$SOURCE_DIR/chowme.png" ]; then
    cp "$SOURCE_DIR/chowme.png" "$ICON"
elif [ -f "$SOURCE_DIR/Assets/logo.png" ]; then
    cp "$SOURCE_DIR/Assets/logo.png" "$ICON"
fi

cat > "$PKG/usr/share/applications/$APP_ID.desktop" <<EOF
[Desktop Entry]
Type=Application
Version=1.0
Name=Chowme 3D
Name[es]=Chowme 3D
GenericName=3D Model Viewer
GenericName[es]=Visor de modelos 3D
Comment=View and inspect 3D models with Vulkan
Comment[es]=Visualiza e inspecciona modelos 3D con Vulkan
Exec=/opt/$APP_ID/Chowme %f
Icon=chowme
Terminal=false
Categories=Graphics;3DGraphics;Viewer;
StartupWMClass=Chowme
MimeType=model/gltf-binary;model/gltf+json;model/vnd.collada+xml;model/stl;model/x.stl-binary;model/x.stl-ascii;model/obj;model/x-ply;model/vrm;model/x3d+xml;application/x-blender;application/x-fbx;application/x-pmx;
EOF

cat > "$PKG/usr/share/doc/$APP_ID/copyright" <<EOF
Format: https://www.debian.org/doc/packaging-manuals/copyright-format/1.0/
Upstream-Name: Chowme 3D

Files: *
Copyright: Richard A. Nunez V.
License: MIT
EOF

cat > "$PKG/DEBIAN/control" <<EOF
Package: $APP_ID
Version: $VERSION
Section: graphics
Priority: optional
Architecture: amd64
Installed-Size: $(du -sk "$PKG/opt/$APP_ID" | cut -f1)
Depends: libc6 (>= 2.38), libvulkan1, libx11-6, libfontconfig1, libfreetype6, libicu74 | libicu72 | libicu70 | libicu67
Maintainer: Richard A. Nunez V. <laruda@users.noreply.github.com>
Description: Fast, native, offline 3D model viewer
 Chowme 3D opens 3D models with PBR, Toon and Anime shading,
 plays animations, and supports VRM, PMX, glTF, FBX, OBJ, STL, USD
 and more. Built with Avalonia and Vulkan.
EOF

mkdir -p "$(dirname "$OUTPUT_FILE")"
dpkg-deb --root-owner-group --build "$PKG" "$OUTPUT_FILE" >/dev/null
echo "Package built: $OUTPUT_FILE"
dpkg-deb --info "$OUTPUT_FILE" | sed -n '1,12p'
