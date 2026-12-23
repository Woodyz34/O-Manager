"""The one picture all the undergrowth's 3D plants share (TvUndergrowth.cs, tile 62): the left half a leaf from its foot
(below) to its tip, the right half the fine lines along a blade of grass or a stem. Nearly white: the corners colour it.

usage: python3 Docs/leaf_sheet.py TvForestAtlas.png
needs: pip install numpy scipy pillow, and Docs/bark_tiles.py beside it
"""
import sys

import numpy as np
from PIL import Image

from bark_tiles import S, X, Y, blur, noise, smooth, tile


def sheet():
    up = 1 - Y
    # the leaf: a pale middle rib, side veins that slant up towards the edge, the halves shaded a little differently
    u = X * 2 - 0.5
    side = np.abs(u)
    rib = np.exp(-(side / 0.022) ** 2)
    phase = (up * 7 - side * 3.2) % 1.0
    vein = np.exp(-((phase - 0.5) / 0.09) ** 2) * smooth(0.5, 0.05, side)
    leaf = 0.86 + 0.06 * np.sign(u) - 0.1 * vein + 0.16 * rib + 0.1 * (noise(5, 14, 14, 4, 0.6) - 0.5) - 0.12 * smooth(0.36, 0.5, side)
    # the blade: lines along it, a lighter keel in the middle
    w = X * 2 - 1.5
    lines = noise(9, 90, 2, 3, 0.6)
    blade = 0.8 + 0.22 * (lines - 0.5) + 0.12 * np.exp(-(w / 0.07) ** 2)
    g = np.where(X < 0.5, leaf, blade)
    g = np.clip(blur(g, 1.0), 0, 1)
    warm = (0.05 * rib * (X < 0.5))[..., None]
    return np.stack([g, g, g * 0.94], -1) + warm


if __name__ == '__main__':
    atlas = Image.open(sys.argv[1]).convert('RGBA')
    n = atlas.width // 512
    atlas.paste(tile(sheet()).resize((512, 512), Image.LANCZOS).convert('RGBA'), (62 % n * 512, 62 // n * 512))
    atlas.save(sys.argv[1])
