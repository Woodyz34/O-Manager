"""The ground of the forest's paths (tile 43 of TvForestAtlas.png), 1.2 m that repeats: trodden earth with grit in it and
stones that stick up out of it. Alpha holds how high a stone stands (0: bare earth), so the shader (TvPath.cginc) shows many
stones on a cart track and hardly any on a small path in the moss.

usage: python3 Docs/path_tile.py TvForestAtlas.png [preview.png]    (run it after Docs/rock_tiles.py)
needs: pip install numpy scipy pillow, and Docs/bark_tiles.py beside it
"""
import math
import sys

import numpy as np
from PIL import Image

from bark_tiles import S, blur, col, mix, noise, smooth

PAD = 16


def stones(seed=4300):
    """Height 0..1 of the stones, the shade of each, and the dark line of earth round them"""
    g = np.random.default_rng(seed)
    high, shade = np.zeros((S, S), np.float32), np.zeros((S, S, 3), np.float32)
    dark = np.zeros((S, S), np.float32)
    mm = S / 1200
    sizes = [g.uniform(38, 62) for _ in range(7)] + [g.uniform(18, 36) for _ in range(34)] + [g.uniform(8, 16) for _ in range(190)] + [g.uniform(4, 8) for _ in range(520)]
    greys = [col(c) for c in ('#8b8881', '#77746d', '#9a958b', '#8d8073', '#6c6a66', '#a39c90')]
    taken = np.zeros((S, S), bool)
    for r in sizes:
        r *= mm
        n = int(r * 2.2) + 3
        for _ in range(12):
            cx, cy = g.integers(0, S, 2)
            if not taken[cy, cx]:
                break
        else:
            continue
        a, flat = g.uniform(0, math.pi), g.uniform(0.6, 0.95)
        y, x = np.mgrid[-n:n + 1, -n:n + 1].astype(np.float32)
        u, v = (x * math.cos(a) + y * math.sin(a)) / r, (y * math.cos(a) - x * math.sin(a)) / (r * flat)
        t = np.arctan2(v, u)
        # broken stones: a few flat sides, no two alike
        edge = 1 + sum(g.uniform(-0.22, 0.22) / k * np.cos(k * t + g.uniform(0, 6.28)) for k in (2, 3, 4, 5, 7))
        d = np.sqrt(u * u + v * v) / edge
        dome = np.clip(1 - d ** 3.2, 0, 1) ** 0.6 * (1 + 0.25 * (u * g.uniform(-1, 1) + v * g.uniform(-1, 1)))
        iy, ix = (np.arange(-n, n + 1) + cy) % S, (np.arange(-n, n + 1) + cx) % S
        at = np.ix_(iy, ix)
        # how early this one shows as the path gets stonier: the big ones last
        stand = np.clip(g.uniform(0.45, 1.0) * dome, 0, 1)
        c = greys[g.integers(len(greys))] * g.uniform(0.8, 1.12)
        m = (d < 1) & (stand > high[at])
        h, s = high[at], shade[at]
        h[m] = stand[m]
        s[m] = c
        high[at], shade[at] = h, s
        taken[at] |= d < 1.15
        dk = dark[at]
        dark[at] = np.maximum(dk, np.clip(1 - np.abs(d - 1.02) / 0.22, 0, 1) * min(1, r / (10 * mm)))
    return high, shade, dark


def ground(seed=4350):
    high, shade, dark = stones()
    rgb = mix(col('#7c7c7c'), col('#a8a8a8'), noise(seed, 7, 7, 6, 0.62))
    # grit and crumbs of earth
    rgb = rgb * (0.80 + 0.40 * noise(seed + 1, 130, 130, 3, 0.75))[..., None]
    rgb = mix(rgb, col('#565656'), smooth(0.62, 0.78, noise(seed + 2, 48, 48, 3, 0.6)) * 0.55)
    rgb = mix(rgb, col('#c4c4c4'), smooth(0.70, 0.80, noise(seed + 3, 90, 90, 2, 0.6)) * 0.45)
    rgb = mix(rgb, col('#3c3c3c'), dark * 0.3)
    m = smooth(0.02, 0.10, high)
    grain = (0.82 + 0.30 * noise(seed + 4, 100, 100, 3, 0.7))[..., None]
    rgb = mix(rgb, shade * grain * (0.72 + 0.34 * np.clip(high, 0, 1))[..., None], m)
    return np.clip(rgb, 0, 1), np.clip(high, 0, 1)


if __name__ == '__main__':
    rgb, high = ground()
    inner = 512 - 2 * PAD
    k = Image.fromarray((rgb * 255).astype(np.uint8)).resize((inner, inner), Image.LANCZOS)
    a = Image.fromarray((high * 255).astype(np.uint8)).resize((inner, inner), Image.LANCZOS)
    big = np.pad(np.dstack([np.asarray(k), np.asarray(a)]), ((PAD, PAD), (PAD, PAD), (0, 0)), 'wrap')
    atlas = Image.open(sys.argv[1]).convert('RGBA')
    atlas.paste(Image.fromarray(big, 'RGBA'), (43 % 8 * 512, 43 // 8 * 512))
    atlas.save(sys.argv[1])
    if len(sys.argv) > 2:
        Image.fromarray(np.hstack([big[..., :3], np.repeat(big[..., 3:], 3, 2)])).save(sys.argv[2])
