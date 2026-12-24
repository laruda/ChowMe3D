"""Generates Chowme's logo PNGs and Windows icon from the master artwork.

Put the square master image at tools/logo-source.png (RGBA, at least 768x768)
and run this script. It writes every logo size used by the app and installer.
"""
from __future__ import annotations

import os
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "src", "Chowme", "Assets")
SOURCE = os.path.join(ROOT, "tools", "logo-source.png")
os.makedirs(ASSETS, exist_ok=True)


def main():
    master = Image.open(SOURCE).convert("RGBA")
    if master.width != master.height:
        side = min(master.width, master.height)
        left = (master.width - side) // 2
        top = (master.height - side) // 2
        master = master.crop((left, top, left + side, top + side))

    def resized(size: int) -> Image.Image:
        return master.resize((size, size), Image.LANCZOS)

    resized(512).save(os.path.join(ASSETS, "logo.png"))
    resized(512).save(os.path.join(ASSETS, "logo-512.png"))
    resized(768).save(os.path.join(ASSETS, "logo-768.png"))
    # Application icon with all standard Windows sizes.
    ico_sizes = [(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (24, 24), (16, 16)]
    resized(256).save(os.path.join(ASSETS, "app.ico"), format="ICO", sizes=ico_sizes)
    print("logo written to", ASSETS)


if __name__ == "__main__":
    main()
