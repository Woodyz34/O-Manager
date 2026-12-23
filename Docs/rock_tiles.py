"""Stones and cliffs (2026-12-23: pale winding lines on the old granite looked drawn on). Repeats both ways, and holds
nothing big that would be seen to come back: the big patches, moss and lichen are in the shader (TvAtlasLit).

usage: python3 Docs/rock_tiles.py TvForestAtlas.png    (tiles 20, 21 and the path, 23; run it after Docs/forest_atlas.py)
needs: pip install numpy scipy pillow, and Docs/bark_tiles.py beside it
"""
import sys

import numpy as np
from PIL import Image

from bark_tiles import S, X, Y, blur, cells, col, light, mix, noise, rnd, smooth, tile


def specks(rgb, seed, dark, pale):
    """The grains of granite: black mica, white quartz and a little pink feldspar, a few millimetres each"""
    a, b, c = noise(seed, 120, 120, 2, 0.8), noise(seed + 1, 110, 110, 2, 0.8), noise(seed + 2, 80, 80, 2, 0.8)
    rgb = mix(rgb, col('#4a4946'), smooth(0.66, 0.8, a) * dark)
    rgb = mix(rgb, col('#d2d0c8'), smooth(0.64, 0.8, b) * pale)
    return mix(rgb, col('#a88f80'), smooth(0.66, 0.8, c) * pale * 0.6)


def crust(rgb, h, seed, colour, share, amount):
    """Crust lichen: small scales in loose groups, a hair thicker than the stone"""
    m = smooth(share, share + 0.05, noise(seed, 9, 9, 6, 0.62)) * smooth(0.3, 0.5, noise(seed + 1, 60, 60, 3, 0.7))
    return mix(rgb, col(colour) * (0.85 + 0.3 * noise(seed + 2, 90, 90, 2))[..., None], m * amount), h + m * 0.05


def granite(seed=700):
    """A boulder, 0.9 m: grainy and uneven, worn by ice"""
    lumps = noise(seed, 5, 5, 6, 0.55)
    pits = smooth(0.62, 0.85, noise(seed + 1, 34, 34, 3, 0.6))
    h = 0.8 * lumps + 0.22 * noise(seed + 2, 45, 45, 4, 0.7) - 0.14 * pits
    rgb = mix(col('#85827c'), col('#aaa79f'), noise(seed + 3, 7, 7, 5, 0.6))
    rgb = mix(rgb, col('#9c9084'), smooth(0.5, 0.8, noise(seed + 4, 6, 6, 5)) * 0.5)
    rgb = specks(rgb, seed + 10, 0.6, 0.55)
    rgb, h = crust(rgb, h, seed + 20, '#b9bcae', 0.66, 0.6)
    rgb, h = crust(rgb, h, seed + 30, '#5d5e58', 0.68, 0.6)
    rgb, h = crust(rgb, h, seed + 40, '#a3a366', 0.82, 0.4)
    return light(rgb, blur(h, 0.8), 5.0, 0.5) * 1.12


def cliff(seed=800):
    """A rock face, 3.6 m: broken along layers that lie nearly level and joints that stand nearly upright"""
    wx = (noise(seed + 1, 4, 4, 5) - 0.5) * 0.10
    wy = (noise(seed + 2, 4, 4, 5) - 0.5) * 0.10
    rough = noise(seed + 3, 24, 24, 5, 0.65) - 0.5
    e, k = cells(seed + 4, 5, 7, X + wx + rough * 0.015, Y + wy + rough * 0.012, 1.3)
    f, m = cells(seed + 5, 11, 16, X + wx * 1.5 + rough * 0.02, Y + wy * 1.5 + rough * 0.015, 1.3)
    # blocks standing out more or less, the joints between them only faint, here and there (black lines looked like a pattern, Anders)
    gape = smooth(0.45, 0.7, noise(seed + 6, 6, 6, 4))
    h = 0.55 * rnd(k, seed + 7) + 0.2 * rnd(m, seed + 8) + 0.5 * noise(seed + 9, 6, 9, 6, 0.55) + 0.2 * rough
    h = blur(h, 2.0) - 0.13 * gape * (1 - smooth(0.0, 0.03, e)) - 0.05 * (1 - smooth(0.0, 0.05, f)) * gape
    rgb = mix(col('#817e78'), col('#a5a29a'), noise(seed + 10, 6, 6, 6, 0.6) * 0.7 + 0.3 * rnd(k, seed + 11))
    rgb = mix(rgb, col('#94846f'), smooth(0.55, 0.85, noise(seed + 12, 7, 5, 5)) * 0.45)
    rgb = specks(rgb, seed + 20, 0.3, 0.3)
    rgb, h = crust(rgb, h, seed + 30, '#b7baad', 0.64, 0.6)
    rgb, h = crust(rgb, h, seed + 40, '#55564f', 0.66, 0.6)
    return light(rgb, blur(h, 0.7), 6.0, 0.6) * 1.12


def path(seed=900):
    """A trodden path, 2 m: packed brown earth with darker damp patches and a few brown needles. No pale stones or needles:
    they stood out as white dots along its edges (Anders). Its sides fray into the undergrowth (returns alpha too)"""
    rgb = mix(col('#54422f'), col('#75614a'), noise(seed, 6, 6, 6, 0.6))
    rgb = mix(rgb, col('#463626'), smooth(0.5, 0.75, noise(seed + 1, 4, 4, 5)) * 0.6)
    rgb = rgb * (0.88 + 0.24 * noise(seed + 2, 110, 110, 2, 0.7))[..., None]
    rgb = mix(rgb, col('#3c2c1e'), smooth(0.68, 0.76, noise(seed + 3, 16, 120, 2, 0.6)) * 0.5)
    rgb = mix(rgb, col('#7d5f40'), smooth(0.7, 0.78, noise(seed + 4, 120, 16, 2, 0.6)) * 0.4)
    edge = np.minimum(X, 1 - X)
    limit = 0.04 + 0.24 * (0.6 * noise(seed + 5, 8, 8, 5, 0.6) + 0.4 * noise(seed + 6, 30, 30, 3, 0.7))
    near = smooth(limit + 0.14, limit, edge)
    rgb = mix(rgb, col('#38371f'), near * 0.7)
    h = 0.6 * noise(seed + 7, 9, 9, 6, 0.6) + 0.1 * noise(seed + 8, 60, 60, 3, 0.7)
    rgb = light(rgb, blur(h, 1.0), 3.0, 0.4)
    a = np.pad((smooth(limit - 0.015, limit + 0.015, edge) * 255).astype(np.uint8), 32, 'wrap')
    picture = tile(rgb).convert('RGBA')
    picture.putalpha(Image.fromarray(a))
    return picture


if __name__ == '__main__':
    atlas = Image.open(sys.argv[1]).convert('RGBA')
    n = atlas.width // 512
    for i, paint in ((20, granite), (21, cliff)):
        atlas.paste(tile(paint()).resize((512, 512), Image.LANCZOS).convert('RGBA'), (i % n * 512, i // n * 512))
    # (colour and cut-out made smaller each by itself: the earth's colour goes on under the cut-out edge)
    r, g, b, a = [c.resize((512, 512), Image.LANCZOS) for c in path().split()]
    atlas.paste(Image.merge('RGBA', (r, g, b, a)), (23 % n * 512, 23 // n * 512))
    atlas.save(sys.argv[1])
