"""Bare weathered wood (tile 22) and a sawn stump's top with its year rings (tile 14) for the texture atlas (TvAtlas).

usage: python3 Docs/wood_tiles.py atlas.png [preview.png]     changes only those two tiles
"""
import math
import sys

import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, map_coordinates

S = 960


def noise(seed, cx, cy, octaves=5, fall=0.5):
    """Repeating value noise 0..1 with cx cells across and cy up"""
    g = np.random.default_rng(seed)
    c = np.arange(S, dtype=np.float32) / S
    y, x = np.meshgrid(c, c, indexing='ij')
    out, amp, tot = np.zeros((S, S), np.float32), 1.0, 0.0
    for _ in range(octaves):
        out += amp * map_coordinates(g.random((cy, cx)).astype(np.float32), [y * cy, x * cx], order=3, mode='grid-wrap')
        tot += amp
        amp *= fall
        cx, cy = cx * 2, cy * 2
    out /= tot
    return np.clip((out - out.mean()) / (out.std() * 4) + 0.5, 0, 1)


def col(h):
    return np.array([int(h[i:i + 2], 16) for i in (1, 3, 5)], np.float32) / 255


def mix(a, b, t):
    return a + (b - a) * np.asarray(t)[..., None]


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def light(rgb, h, k):
    """The picture lit from the left and above, by its height"""
    d = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) - 0.4 * (np.roll(h, -1, 0) - np.roll(h, 1, 0))
    return rgb * np.clip(1 + d * k, 0.45, 1.5)[..., None]


def bare_wood():
    """A dead trunk without bark, the grain along it: silver grey, drying cracks, brown where it rots"""
    wave = (noise(1, 3, 3, 3) - 0.5) * 60
    y, x = np.meshgrid(np.arange(S), np.arange(S), indexing='ij')
    def bend(a):
        return map_coordinates(a, [y, x + wave], order=1, mode='grid-wrap')
    grain = bend(noise(2, 70, 3, 4, 0.7))
    band = bend(noise(3, 9, 2, 4, 0.6))
    rgb = mix(col('#6f6a62'), col('#aaa59a'), 0.55 * grain + 0.45 * band)
    rgb = mix(rgb, col('#7a614a'), smooth(0.55, 0.85, noise(4, 4, 2, 5)) * 0.55)
    crack = np.zeros((S, S), np.float32)
    g = np.random.default_rng(5)
    for _ in range(70):
        cx, cy, ln, w = g.integers(S), g.integers(S), int(60 + 330 * g.random() ** 2), 0.8 + 3.2 * g.random() ** 2
        t = np.arange(ln)
        width = w * np.sin(np.pi * (t + 0.5) / ln)
        drift = np.cumsum(g.normal(0, 0.10, ln))
        for o in range(-5, 6):
            xx = np.round(cx + drift + o).astype(int)
            v = np.clip(width - abs(o) + 0.5, 0, 1)
            crack[(cy + t) % S, xx % S] = np.maximum(crack[(cy + t) % S, xx % S], v)
    crack = bend(crack)
    rgb = mix(rgb, col('#211c18'), np.clip(crack, 0, 1) * 0.9)
    h = gaussian_filter(grain, 1.0, mode='wrap') * 0.5 - gaussian_filter(crack, 1.2, mode='wrap') * 1.2
    return light(rgb, h, 1.6)


def rings():
    """The top of a stump, 1 across: year rings, cracks out from the middle, the bark round it"""
    c = (np.arange(S) + 0.5) / S * 2 - 1
    y, x = np.meshgrid(c, c, indexing='ij')
    a, r = np.arctan2(y + 0.05, x - 0.04), np.hypot(x - 0.04, y + 0.05)
    edge = 0.93 + 0.03 * np.sin(3 * a + 1) + 0.02 * np.sin(7 * a)
    out = np.hypot(x, y) / edge
    wob = r / edge * (1 + 0.05 * np.sin(a * 2 + 1) + 0.025 * np.sin(5 * a)) + 0.012 * (noise(11, 6, 6, 4) - 0.5)
    g = np.random.default_rng(12)
    years = np.cumsum(0.5 + g.random(64))
    years = years / years[-1]
    k = np.interp(wob, years, np.arange(64))
    f = k - np.floor(k)
    late = smooth(0.45, 0.97, f) * (1 - smooth(0.97, 1.0, f))
    rgb = mix(col('#cdb48a'), col('#8d6a42'), late * 0.75)
    rgb = mix(rgb, col('#a87a4c'), smooth(0.62, 0.5, wob) * 0.45)               # the darker heart
    rgb = rgb * (0.86 + 0.28 * noise(13, 40, 40, 4, 0.7))[..., None]
    saw = np.sin((x * 0.94 + y * 0.34) * 210) * 0.035 * noise(14, 5, 5)
    rgb = rgb * (1 + saw)[..., None]
    dark = np.zeros((S, S), np.float32)
    for i in range(11):
        b, ln, w = (i + 0.8 * g.random()) / 11 * 2 * math.pi, 0.25 + 0.7 * g.random(), 0.008 + 0.02 * g.random()
        d = np.abs(np.angle(np.exp(1j * (a - b - 0.025 * np.sin(r * 9 + b)))))
        dark = np.maximum(dark, smooth(1.0, 0.3, d * r / (w * np.clip(1.15 - r / ln, 0.01, 1))) * (r < ln) * (r > 0.03))
    rgb = mix(rgb, col('#2a1d13'), dark * 0.85)
    rgb = mix(rgb, col('#74705f'), smooth(0.45, 0.8, noise(15, 4, 4, 5)) * 0.45)        # greying
    bark = smooth(0.955, 0.985, out)
    rgb = mix(rgb, col('#43342a') * 0.9, bark)
    return rgb * (1 - 0.35 * smooth(0.90, 0.97, out) * (1 - bark))[..., None]


def tile(rgb):
    a = np.clip(rgb * 255 + 0.5, 0, 255).astype(np.uint8)
    a = np.asarray(Image.fromarray(a).resize((480, 480), Image.LANCZOS))
    return np.dstack([np.pad(a, ((16, 16), (16, 16), (0, 0)), 'wrap'), np.full((512, 512), 255, np.uint8)])


if __name__ == '__main__':
    Image.MAX_IMAGE_PIXELS = None
    pics = {22: tile(bare_wood()), 14: tile(rings())}
    if sys.argv[1] != '-':
        atlas = Image.open(sys.argv[1]).convert('RGBA')
        for i, p in pics.items():
            atlas.paste(Image.fromarray(p, 'RGBA'), (i % 8 * 512, i // 8 * 512))
        atlas.save(sys.argv[1])
    if len(sys.argv) > 2:
        Image.fromarray(np.hstack(list(pics.values()))[..., :3]).save(sys.argv[2])
