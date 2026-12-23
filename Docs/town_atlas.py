"""Paints the town texture atlas for O-Manager's 3D world (TvTownAtlas in TV/TvTownAtlas.cs).

4 x 4 tiles of 512 px; each tile has 16 px padding round a 480 px picture that repeats both ways. RGB is the colour,
near white where the house's own colour is multiplied on it; A is the height (0 deep .. 1 high), which the shader
(TvTownLit) reads as relief, and as "how much mortar" on brick and stone.

usage: python3 town_atlas.py out.png [tile previews dir]
"""
import os
import sys

import numpy as np
from PIL import Image

TILE, PAD, N = 512, 16, 4
S = TILE - 2 * PAD          # 480


def noise(beta, seed, aspect=(1.0, 1.0), size=S):
    """Periodic noise with a 1/f^beta spectrum, mean 0, spread about 1. aspect (1, 0.1): streaks up and down."""
    g = np.random.default_rng(seed)
    w = g.normal(size=(size, size)) + 1j * g.normal(size=(size, size))
    fy = np.fft.fftfreq(size)[:, None] * aspect[0]
    fx = np.fft.fftfreq(size)[None, :] * aspect[1]
    f = np.sqrt(fx * fx + fy * fy)
    f[0, 0] = 1.0
    a = 1.0 / f ** beta
    a[0, 0] = 0
    n = np.real(np.fft.ifft2(w * a))
    return n / n.std()


def band(f0, seed, aspect=(1.0, 1.0), width=0.4):
    """Periodic noise of one feature size: about f0 waves across the picture. Mean 0, spread 1."""
    g = np.random.default_rng(seed)
    w = g.normal(size=(S, S)) + 1j * g.normal(size=(S, S))
    fy = np.fft.fftfreq(S, 1.0 / S)[:, None] * aspect[1]
    fx = np.fft.fftfreq(S, 1.0 / S)[None, :] * aspect[0]
    f = np.sqrt(fx * fx + fy * fy)
    a = np.exp(-((np.log(np.maximum(f, 1e-6)) - np.log(f0)) / width) ** 2)
    a[0, 0] = 0
    n = np.real(np.fft.ifft2(w * a))
    return n / n.std()


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


Y, X = np.mgrid[0:S, 0:S].astype(np.float64) + 0.5
UP = S - Y                    # up the wall, px


def blur(a, r):
    fy = np.fft.fftfreq(S)[:, None]
    fx = np.fft.fftfreq(S)[None, :]
    return np.real(np.fft.ifft2(np.fft.fft2(a) * np.exp(-2 * (np.pi * r) ** 2 * (fx * fx + fy * fy))))


def shade(h, strength=1.0, r=5):
    """Darker in the hollows (the light that does not get down there), a touch lighter on the edges."""
    return 1.0 + np.clip((h - blur(h, r)) * strength, -0.5, 0.18)


def rgb(v, tint=(1, 1, 1)):
    v = np.asarray(v)
    if v.ndim == 2:
        v = v[..., None] * np.asarray(tint)
    return np.clip(v, 0, 1)


def hx(s):
    s = s.lstrip('#')
    return np.array([int(s[i:i + 2], 16) / 255 for i in (0, 2, 4)])


def rects(cols, rows, shift, gap, seed, wobble=0.0, corner=2.5):
    """A running bond: the distance in from the edge of each block (px, < 0 in the joint), its number and its random."""
    w, h = S / cols, S / rows
    wx = X + (band(9, seed + 5) * wobble if wobble else 0)
    wy = UP + (band(9, seed + 6) * wobble if wobble else 0)
    row = np.floor(wy / h)
    xx = wx + (row % 2) * shift * w
    c = np.floor(xx / w)
    fx, fy = xx - c * w, wy - row * h
    dx = w / 2 - gap / 2 - np.abs(fx - w / 2)
    dy = h / 2 - gap / 2 - np.abs(fy - h / 2)
    # rounded corners
    qx, qy = np.minimum(dx - corner, 0), np.minimum(dy - corner, 0)
    d = np.minimum(np.minimum(dx, dy), corner - np.hypot(qx, qy))
    ident = (np.mod(row, rows) * cols + np.mod(c, cols)).astype(int)
    r = np.random.default_rng(seed).random((cols * rows, 4))
    return d, ident, r[ident], fx / w, fy / h


# ------------------------------------------------------------------ walls

def plaster():
    """Lime plaster floated by hand: fine sand grain, soft swells of the float, a few hair cracks, rain-washed tone."""
    fine = noise(0.35, 1)
    swell = noise(1.7, 2)
    streak = noise(1.4, 3, (1.0, 0.18))
    h = 0.6 + 0.06 * fine + 0.05 * swell + 0.03 * band(26, 4)
    crack = np.abs(band(5, 6, width=0.55))
    cr = smooth(0.012, 0.0, crack) * smooth(0.9, 1.9, noise(1.8, 8))
    h -= cr * 0.25
    v = 0.93 + 0.016 * fine + 0.022 * swell + 0.02 * streak - 0.16 * cr
    c = v[..., None] * (1 + 0.012 * noise(1.6, 9)[..., None] * np.array([1.0, 0.1, -1.0]))
    return rgb(c), h


def brick():
    """8 x 24 bricks (0.24 x 0.075 m): each its own burn, soft arrises, joints a little back."""
    d, ident, r, fx, fy = rects(8, 24, 0.5, 3.0, 11, 0.22, 1.6)
    f = smooth(-0.5, 1.8, d)
    face = 0.05 * noise(0.5, 12) + 0.018 * band(40, 13)
    h = f * (0.78 + 0.12 * (r[..., 0] - 0.5) + face * 0.6) + (1 - f) * (0.2 + 0.05 * noise(0.3, 14))
    burn = 0.80 + 0.22 * r[..., 1] - 0.16 * smooth(0.86, 1.0, r[..., 2]) + face * 0.7
    warm = (r[..., 3] - 0.5)[..., None] * np.array([0.05, 0.0, -0.07])
    c = burn[..., None] + warm
    mortar = (0.86 + 0.03 * noise(0.4, 15))[..., None] * np.ones(3)
    c = c * f[..., None] + mortar * (1 - f[..., None])
    return rgb(c * shade(h, 0.5, 4)[..., None]), h


def boards(vertical=True):
    """Painted boards: standing with battens over the joints (lockpanel), or lying and lapped."""
    n = 12 if vertical else 13
    t = X if vertical else UP
    along = UP if vertical else X
    w = S / n
    k = np.floor(t / w)
    f = t / w - k
    r = np.random.default_rng(21 if vertical else 22).random((n, 4))[np.mod(k, n).astype(int)]
    asp = (1.0, 0.06) if vertical else (0.06, 1.0)
    grain = noise(0.8, 23 if vertical else 24, asp)
    if vertical:
        bat = smooth(0.5, 0.42, np.abs(f - 0.5) * 1.0 + 0.0) * 0 + smooth(0.17, 0.14, np.abs(f - 0.5))
        h = 0.45 + 0.4 * bat
        edge = np.exp(-((np.abs(f - 0.5) - 0.19) / 0.03) ** 2)
    else:
        h = 0.25 + 0.6 * (1 - f)                    # each board leans out over the one below
        edge = np.exp(-(f - 1.0) ** 2 / 0.004) + 0.4 * np.exp(-f ** 2 / 0.0012)
        bat = 0
    h = h + 0.018 * grain
    v = 0.92 + 0.045 * (r[..., 0] - 0.5) + 0.016 * grain - 0.34 * edge + 0.02 * noise(1.6, 25)
    # worn paint in small flakes
    worn = smooth(2.1, 2.9, noise(1.1, 26, asp)) * 0.09
    # a nail here and there
    return rgb(v - worn), h


def concrete():
    """Cast concrete elements 1.5 x 1.5 m (2 a picture): board marks, pores, rain streaks, open joints."""
    d, ident, r, fx, fy = rects(2, 2, 0.0, 4.0, 31, 0, 1.5)
    f = smooth(-0.5, 1.5, d)
    pore = smooth(2.4, 3.0, band(70, 32))
    h = f * (0.75 + 0.02 * noise(0.8, 33) - 0.3 * pore) + (1 - f) * 0.05
    v = 0.86 + 0.05 * (r[..., 0] - 0.5) + 0.025 * noise(1.4, 34) + 0.03 * noise(1.5, 35, (1, 0.1)) - 0.12 * pore
    v = v * f + 0.36 * (1 - f)
    return rgb(v), h


def metal_wall():
    """Trapezoid sheet, ribs 0.2 m apart (10 a picture of 2 m)."""
    f = np.mod(X / (S / 10), 1.0)
    top = smooth(0.5, 0.36, np.abs(f - 0.5) + 0.0) * 1.0
    h = 0.25 + 0.55 * smooth(0.12, 0.24, f) * smooth(0.88, 0.76, f)
    slope = np.gradient(h, axis=1)
    v = 0.88 - 2.2 * slope + 0.012 * noise(1.5, 41, (1, 0.15)) - 0.10 * (h < 0.35)
    seam = smooth(1.5, 0.0, np.abs(UP - S / 2))
    screw = 0
    return rgb(v - 0.25 * seam), h - 0.1 * seam + 0 * top + screw


def voro(count, seed, sx=1.0, sy=1.0, relax=6):
    g = np.random.default_rng(seed)
    p = g.random((count, 2)) * S
    xs, ys = X[::8, ::8].ravel(), Y[::8, ::8].ravel()
    for _ in range(relax):
        dx = xs[:, None] - p[None, :, 0]
        dy = ys[:, None] - p[None, :, 1]
        dx -= S * np.round(dx / S)
        dy -= S * np.round(dy / S)
        own = np.argmin((dx * sx) ** 2 + (dy * sy) ** 2, 1)
        for k in range(count):
            m = own == k
            if m.any():
                p[k] = np.mod(p[k] + [dx[m, k].mean(), dy[m, k].mean()], S)
    wx, wy = X + 2 * band(9, seed + 1), Y + 2 * band(9, seed + 2)
    f1 = np.full((S, S), 1e9)
    f2 = f1.copy()
    who = np.zeros((S, S), int)
    for k in range(count):
        dx = wx - p[k, 0]
        dy = wy - p[k, 1]
        dx -= S * np.round(dx / S)
        dy -= S * np.round(dy / S)
        d = np.hypot(dx * sx, dy * sy)
        near = d < f1
        f2 = np.where(near, f1, np.minimum(f2, d))
        who = np.where(near, k, who)
        f1 = np.where(near, d, f1)
    return f2 - f1, who, g.random((count, 4))[who]


def rubble():
    """Natural stone wall: stones of all sizes laid flat, wide lime joints."""
    e, who, r = voro(62, 51, 1.0, 1.75)
    f = smooth(3.0, 11.0, e)
    face = 0.06 * noise(0.9, 52) + 0.02 * band(30, 53)
    h = f * (0.62 + 0.25 * r[..., 0] + face) + (1 - f) * (0.18 + 0.04 * noise(0.4, 54))
    pal = np.stack([hx(q) for q in ('#a89c88', '#93897a', '#b5aa95', '#8a8379', '#a59681', '#9c9891')])
    c = pal[(r[..., 1] * 5.99).astype(int)] * (0.98 + 0.2 * r[..., 2] + face)[..., None]
    mortar = hx('#c9bfa9') * (0.92 + 0.04 * noise(0.5, 55))[..., None]
    c = c * f[..., None] + mortar * (1 - f[..., None])
    return rgb(c * shade(h, 0.8, 5)[..., None]), h


def granite():
    """Dressed granite blocks (0.8 x 0.4 m; 2 x 4 a picture of 1.6 m): speckled, tight joints."""
    d, ident, r, fx, fy = rects(2, 4, 0.5, 3.5, 61, 0, 2.5)
    f = smooth(-0.5, 3.5, d)
    speck = noise(0.15, 62)
    h = f * (0.75 + 0.05 * noise(0.7, 63) + 0.08 * (r[..., 0] - 0.5)) + (1 - f) * 0.12
    v = 0.74 + 0.10 * (r[..., 1] - 0.5) + 0.05 * speck + 0.03 * noise(1.3, 64) - 0.13 * (noise(0.2, 65) > 1.7)
    c = v[..., None] * np.array([1.0, 0.985, 0.96]) + (noise(0.2, 66) > 1.9)[..., None] * 0.08
    c = c * f[..., None] + 0.42 * (1 - f[..., None])
    return rgb(c), h


# ------------------------------------------------------------------ roofs (v runs up the slope)

def pantiles(cols, rows, seed, barrel=False):
    """Clay tiles in courses: an S curve across each tile, each course lapped over the one below, every tile its own burn."""
    w, h0 = S / cols, S / rows
    row = np.floor(UP / h0)
    g = np.random.default_rng(seed)
    jig = g.random((rows, cols, 5))
    c0 = np.floor(X / w)
    j = jig[np.mod(row, rows).astype(int), np.mod(c0, cols).astype(int)]
    fx = X / w - c0
    fy = UP / h0 - row + (j[..., 3] - 0.5) * 0.06
    if barrel:
        wave = np.where(fx < 0.56, np.sqrt(np.clip(1 - ((fx - 0.28) / 0.28) ** 2, 0, 1)), -0.25 * np.sqrt(np.clip(1 - ((fx - 0.78) / 0.22) ** 2, 0, 1)))
    else:
        wave = 0.5 + 0.5 * np.cos((fx - 0.22) * 2 * np.pi) ** 1 * np.where(np.abs(fx - 0.22) < 0.5, 1, 1)
        wave = wave ** 1.5
    lap = 1 - np.clip(fy, 0, 1)                      # the lower edge lies on top of the course below
    h = 0.12 + 0.48 * np.clip(wave, 0, 1) + 0.28 * lap + 0.02 * noise(0.6, seed + 1)
    front = np.exp(-(np.clip(fy, 0, 1) - 1.0) ** 2 / 0.006)      # the shadow under the course above
    side = np.exp(-((fx - (0.60 if barrel else 0.62)) / 0.07) ** 2)
    v = 0.86 + 0.2 * (j[..., 0] - 0.5) + 0.03 * noise(0.6, seed + 2) + 0.035 * noise(1.6, seed + 3)
    v = v * (1 - 0.55 * front) * (1 - 0.35 * side) * (0.86 + 0.18 * np.clip(wave, 0, 1))
    c = v[..., None] * (1 + (j[..., 1] - 0.5)[..., None] * np.array([0.05, -0.03, -0.12]))
    moss = smooth(1.1, 2.2, noise(1.3, seed + 4) + 0.8 * front + 0.3 * side)[..., None] * 0.35
    c = c * (1 - moss) + np.array([0.52, 0.55, 0.42]) * moss
    return rgb(c), h


def seam_metal():
    """Sheet metal roof with standing seams 0.6 m apart (4 a picture of 2.4 m), sheets lapped, faded in patches."""
    f = np.mod(X / (S / 4), 1.0)
    seam = np.exp(-((f - 0.5) / 0.022) ** 2)
    n = 4
    k = np.floor(X / (S / n)).astype(int)
    r = np.random.default_rng(81).random((n, 2))
    fold = np.zeros((S, S))
    for q in range(n):
        for at in (r[q, 0], r[q, 0] + 0.5):
            y0 = np.mod(at, 1) * S
            fold += np.where(k == q, np.exp(-((np.mod(UP - y0 + S / 2, S) - S / 2) / 1.6) ** 2), 0)
    h = 0.35 + 0.5 * seam + 0.12 * fold + 0.02 * noise(1.6, 82)
    shadow = np.exp(-((f - 0.555) / 0.025) ** 2)
    v = 0.86 + 0.06 * (r[k, 1] - 0.5) + 0.02 * noise(1.5, 83, (1, 0.2)) + 0.012 * noise(0.6, 84) + 0.08 * seam - 0.28 * shadow - 0.13 * fold
    return rgb(v), h


def felt():
    """Roofing felt: strips a metre wide, lapped, fine grit, damp stains."""
    f = np.mod(X / (S / 3), 1.0)
    lap = smooth(0.012, 0.0, np.minimum(f, 1 - f))
    h = 0.5 + 0.03 * noise(0.2, 91) - 0.15 * lap
    v = 0.78 + 0.03 * noise(0.15, 92) + 0.045 * noise(1.7, 93) - 0.22 * lap
    v -= 0.07 * smooth(0.8, 1.6, noise(1.9, 94))
    return rgb(v), h


def slate():
    d, ident, r, fx, fy = rects(10, 16, 0.5, 1.6, 101, 0, 0.8)
    f = smooth(-0.3, 1.0, d)
    h = 0.25 + 0.5 * (1 - fy) * f + 0.03 * noise(0.8, 102)
    v = 0.80 + 0.22 * (r[..., 0] - 0.5) + 0.03 * noise(0.9, 103, (1, 0.4))
    v *= 1 - 0.45 * np.exp(-(fy - 1.0) ** 2 / 0.006)
    c = v[..., None] * (1 + (r[..., 1] - 0.5)[..., None] * np.array([0.06, 0.0, -0.05]))
    return rgb(c * (0.55 + 0.45 * f)[..., None]), h


# ------------------------------------------------------------------ the ground by the houses

def slabs():
    """Concrete paving slabs 0.4 m (6 x 6 a picture of 2.4 m)."""
    d, ident, r, fx, fy = rects(6, 6, 0.5, 2.4, 111, 0, 1.5)
    f = smooth(-0.4, 1.6, d)
    h = f * (0.7 + 0.1 * (r[..., 0] - 0.5)) + (1 - f) * 0.2
    v = 0.84 + 0.10 * (r[..., 1] - 0.5) + 0.035 * noise(0.3, 112) + 0.04 * noise(1.6, 113)
    v -= 0.1 * smooth(1.4, 2.4, noise(1.2, 114))
    return rgb(v * (0.5 + 0.5 * f)), h


def setts():
    """Small granite setts in rows (16 x 16 a picture of 1.6 m)."""
    d, ident, r, fx, fy = rects(15, 16, 0.5, 4.0, 121, 1.0, 5.0)
    f = smooth(-0.6, 5.0, d)
    h = f * (0.7 + 0.2 * (r[..., 0] - 0.5)) + 0.1
    v = 0.76 + 0.24 * (r[..., 1] - 0.5) + 0.05 * noise(0.3, 122)
    c = v[..., None] * (1 + (r[..., 2] - 0.5)[..., None] * np.array([0.10, 0.0, -0.08]))
    return rgb(c * (0.42 + 0.58 * f)[..., None]), h


def planks():
    """Oiled or painted planks across (doors, benches, decks): 8 a picture."""
    w = S / 8
    k = np.floor(X / w).astype(int)
    f = X / w - k
    r = np.random.default_rng(131).random((8, 3))[k]
    g = noise(0.9, 132, (1, 0.05))
    gap = smooth(0.035, 0.0, np.minimum(f, 1 - f))
    h = 0.6 - 0.4 * gap + 0.03 * g
    v = 0.86 + 0.12 * (r[..., 0] - 0.5) + 0.045 * g
    return rgb(v * (1 - 0.6 * gap)), h


TILES = [plaster, brick, boards, lambda: boards(False), concrete, metal_wall, rubble, granite,
         lambda: pantiles(8, 6, 71), seam_metal, felt, slate, lambda: pantiles(9, 5, 75, True), slabs, setts, planks]
NAMES = ['plaster', 'brick', 'boards', 'lapboards', 'concrete', 'metal', 'rubble', 'granite', 'pantiles', 'seam', 'felt', 'slate', 'barrel', 'slabs', 'setts', 'planks']


def main():
    out = sys.argv[1]
    prev = sys.argv[2] if len(sys.argv) > 2 else None
    atlas = np.zeros((TILE * N, TILE * N, 4), np.uint8)
    for i, make in enumerate(TILES):
        c, h = make()
        a = np.dstack([c, np.clip(h, 0, 1)])
        a = (a * 255 + 0.5).astype(np.uint8)
        a = np.pad(a, ((PAD, PAD), (PAD, PAD), (0, 0)), mode='wrap')
        y, x = (i // N) * TILE, (i % N) * TILE
        atlas[y:y + TILE, x:x + TILE] = a
        print(NAMES[i], 'mean', c.mean().round(3), 'height', h.min().round(2), h.max().round(2))
    Image.fromarray(atlas, 'RGBA').save(out)
    if prev:
        os.makedirs(prev, exist_ok=True)
        Image.fromarray(atlas[..., :3]).save(os.path.join(prev, 'colour.png'))
        Image.fromarray(atlas[..., 3]).save(os.path.join(prev, 'height.png'))


if __name__ == '__main__':
    main()
