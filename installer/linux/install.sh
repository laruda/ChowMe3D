#!/bin/sh
# Install or remove Chowme 3D for the current Linux user.
# Usage:
#   sh installer/linux/install.sh [published-folder]
#   sh installer/linux/install.sh --uninstall
set -eu

APP_ID="chowme-3d"
DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
INSTALL_DIR="$DATA_HOME/$APP_ID"
APP_DIR="$DATA_HOME/applications"
ICON_DIR="$DATA_HOME/icons/hicolor/256x256/apps"

if [ "${1:-}" = "--uninstall" ]; then
    rm -rf "$INSTALL_DIR"
    rm -f "$APP_DIR/$APP_ID.desktop"
    rm -f "$ICON_DIR/chowme.png"
    if command -v update-desktop-database >/dev/null 2>&1; then
        update-desktop-database "$APP_DIR" >/dev/null 2>&1 || true
    fi
    echo "Chowme 3D removed from $INSTALL_DIR"
    exit 0
fi

SOURCE_DIR="${1:-build/linux/Chowme-3D-linux-x64}"
if [ ! -f "$SOURCE_DIR/Chowme" ]; then
    echo "Chowme binary not found in $SOURCE_DIR" >&2
    echo "Usage: sh installer/linux/install.sh [published-folder]" >&2
    exit 1
fi

mkdir -p "$INSTALL_DIR" "$APP_DIR" "$ICON_DIR"
cp -R "$SOURCE_DIR/." "$INSTALL_DIR/"
chmod +x "$INSTALL_DIR/Chowme"

if [ -f "$SOURCE_DIR/chowme.png" ]; then
    cp "$SOURCE_DIR/chowme.png" "$ICON_DIR/chowme.png"
elif [ -f "$SOURCE_DIR/Assets/logo.png" ]; then
    cp "$SOURCE_DIR/Assets/logo.png" "$ICON_DIR/chowme.png"
fi

cat > "$APP_DIR/$APP_ID.desktop" <<EOF
[Desktop Entry]
Type=Application
Version=1.0
Name=Chowme 3D
Name[es]=Chowme 3D
GenericName=3D Model Viewer
GenericName[es]=Visor de modelos 3D
Comment=View and inspect 3D models with Vulkan
Comment[es]=Visualiza e inspecciona modelos 3D con Vulkan
Exec="$INSTALL_DIR/Chowme" %f
Icon=chowme
Terminal=false
Categories=Graphics;3DGraphics;Viewer;
StartupWMClass=Chowme
MimeType=model/gltf-binary;model/gltf+json;model/vnd.collada+xml;model/stl;model/x.stl-binary;model/x.stl-ascii;model/obj;model/x-ply;model/vrm;model/x3d+xml;application/x-blender;application/x-fbx;application/x-pmx;
EOF
chmod +x "$APP_DIR/$APP_ID.desktop"

if command -v update-desktop-database >/dev/null 2>&1; then
    update-desktop-database "$APP_DIR" >/dev/null 2>&1 || true
fi
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
    gtk-update-icon-cache -f -t "$DATA_HOME/icons/hicolor" >/dev/null 2>&1 || true
fi

echo "Chowme 3D installed in $INSTALL_DIR"
echo "Launch it from the applications menu or run: $INSTALL_DIR/Chowme"
