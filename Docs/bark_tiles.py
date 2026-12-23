"""The trees' bark as height maps lit from the side (2026-12-23, Anders: the trees as real as they can be). Repeats both
ways. The shader (TvAtlasLit) reads light and dark as height, so cracks are dark and the edges that stand out light.

usage: python3 Docs/bark_tiles.py TvBarkHD.png TvForestAtlas.png [preview.png]
  writes the sharp atlas (3 x 2 tiles of 1024: pine low, pine high, spruce, birch, beech, pine low 2) and the same
  pictures at half the size into tiles 0-4 and 35 of the forest atlas
needs: pip install numpy scipy pillow
"""
import math
import sys

import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter, map_coordinates
from scipy.spatial import cKDTree

S = 960            # a picture (32 px of itself all round it in the atlas)
Y, X = np.mgrid[0:S, 0:S].astype(np.float32) / S


def noise(seed, fx, fy, octaves=5, fall=0.5):
    """Repeating value noise 0..1: fx cells across, fy cells up, then twice as fine ..."""
    g = np.random.default_rng(seed)
    out, amp, tot = np.zeros((S, S), np.float32), 1.0, 0.0
    for _ in range(octaves):
        a = g.random((max(1, int(fy)), max(1, int(fx)))).astype(np.float32)
        out += amp * map_coordinates(a, [Y * a.shape[0], X * a.shape[1]], order=3, mode='grid-wrap')
        tot += amp
        amp *= fall
        fx, fy = fx * 2, fy * 2
    out /= tot
    return np.clip((out - out.mean()) / (out.std() * 4) + 0.5, 0, 1)


def blur(a, sy, sx=None):
    return gaussian_filter(a, (sy, sy if sx is None else sx), mode='wrap')


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def col(h):
    return np.array([int(h[i:i + 2], 16) for i in (1, 3, 5)], np.float32) / 255


def mix(a, b, t):
    t = np.asarray(t)
    return a + (b - a) * (t[..., None] if t.ndim == 2 else t)


def cells(seed, nx, ny, x, y, jitter=0.9):
    """Repeating cells on a jittered grid (nx across, ny up): distance to the nearest crack in cells' widths, cell id"""
    g = np.random.default_rng(seed)
    j, i = np.mgrid[0:ny, 0:nx]
    px = (i + 0.5 + (j % 2) * 0.5 + (g.random(i.shape) - 0.5) * jitter).ravel()
    py = (j + 0.5 + (g.random(i.shape) - 0.5) * jitter).ravel()
    P = np.concatenate([np.stack([px + a * nx, py + b * ny], 1) for a in (-1, 0, 1) for b in (-1, 0, 1)])
    ids = np.tile(np.arange(len(px)), 9)
    q = np.stack([(x % 1.0).ravel() * nx, (y % 1.0).ravel() * ny], 1)
    d, k = cKDTree(P).query(q, k=2, workers=-1)
    A, B = P[k[:, 0]], P[k[:, 1]]
    # the distance to the line half way between the two nearest middles
    e = ((q - (A + B) / 2) * (A - B)).sum(1) / np.maximum(np.linalg.norm(A - B, axis=1), 1e-6)
    return np.abs(e).reshape(S, S).astype(np.float32), ids[k[:, 0]].reshape(S, S)


def rnd(ids, seed):
    return np.random.default_rng(seed).random(int(ids.max()) + 1).astype(np.float32)[ids]


def light(rgb, h, strength, ao, aspect=1.0):
    """The colour lit from the upper left on the height h, darker down in the cracks. aspect: metres per pixel up / across"""
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * strength
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * strength / aspect
    n = 1 / np.sqrt(1 + gx * gx + gy * gy)
    d = (gx * 0.45 + gy * 0.5 + 0.75) * n / 0.75
    occ = np.clip((blur(h, 5) - h) * 1.2 + (blur(h, 14) - h) * 1.2, 0, 1)
    return rgb * np.clip(d, 0.45, 1.5)[..., None] * (1 - ao * occ)[..., None]


def pine_low(seed):
    """Old Scots pine, 0.4 m round and 0.8 m up: long rounded plates of thin scales, soft uneven furrows between"""
    wx = (noise(seed + 1, 3, 4, 5) - 0.5) * 0.2 + (noise(seed + 2, 16, 20, 4) - 0.5) * 0.05
    wy = (noise(seed + 3, 4, 3, 5) - 0.5) * 0.16 + (noise(seed + 4, 14, 18, 4) - 0.5) * 0.04
    rough = noise(seed + 5, 22, 34, 5, 0.65) - 0.5
    e, k = cells(seed + 6, 8, 5, X + wx, Y + wy, 1.25)
    open_ = noise(seed + 7, 5, 4, 4)                           # where the furrow gapes and where the plates have grown together
    plate = smooth(-0.02, 0.10 + 0.34 * open_, e + rough * 0.16)
    # three layers of thin scales, each with its own cracks and its own shade
    lay, tone = np.zeros((S, S), np.float32), np.zeros((S, S), np.float32)
    for i, (nx, ny) in enumerate(((14, 13), (20, 22), (30, 34))):
        f, m = cells(seed + 10 + i, nx, ny, X + wx * (1.3 + i * 0.5) + rough * 0.03, Y + wy * (1.3 + i * 0.5) + rough * 0.03, 1.2)
        up = rnd(m, seed + 20 + i)
        lay += smooth(0.0, 0.07, f) * (0.3 + 0.7 * up) * (0.5, 0.32, 0.2)[i]
        tone += up * (0.4, 0.35, 0.25)[i]
    h = plate * (0.62 + 0.5 * lay) + 0.10 * lay + rough * 0.05
    t = np.clip(tone * 0.75 + (noise(seed + 30, 4, 4, 5) - 0.5) * 0.7 + 0.12, 0, 1)
    base = mix(col('#6f5a4b'), col('#a4917f'), t)
    base = mix(base, col('#9a6a4c'), smooth(0.5, 0.75, tone * 0.5 + noise(seed + 31, 6, 5, 5) * 0.5) * 0.55)
    base = mix(base, col('#a3a197'), smooth(0.55, 0.8, noise(seed + 32, 3, 4, 6, 0.6)) * plate * 0.45)
    furrow = mix(col('#54402f'), col('#8a6248'), noise(seed + 33, 10, 12, 5))
    rgb = mix(furrow, base, smooth(0.15, 0.85, plate))
    rgb = rgb * (0.84 + 0.32 * noise(seed + 34, 60, 80, 3, 0.8))[..., None]
    return light(rgb, blur(h, 0.7), 6.0, 0.8, 2.0) * 1.12


def pine_high(seed=300):
    """High up a pine, 0.45 m: smooth orange with thin papery flakes curling loose"""
    wx, wy = (noise(seed, 4, 4, 4) - 0.5) * 0.14, (noise(seed + 1, 4, 4, 4) - 0.5) * 0.1
    n = noise(seed + 2, 5, 9, 5)
    level = noise(seed + 3, 7, 12, 5, 0.55) * 3.2 + (noise(seed + 4, 3, 4, 3) - 0.5)
    fl = np.floor(level)
    fr = level - fl
    h = (fl + smooth(0.0, 0.12, fr) * 0.75 + fr * 0.25) / 4
    e, k = cells(seed + 5, 9, 14, X + wx, Y + wy)
    h = h + 0.05 * smooth(0.0, 0.08, e)
    t = rnd((fl - fl.min()).astype(int) * 7 % 11 + (k % 13) * 11, seed + 6)
    rgb = mix(col('#a5663f'), col('#c68c60'), np.clip(n * 0.7 + t * 0.4, 0, 1))
    rgb = mix(rgb, col('#e0ad7c'), smooth(0.16, 0.02, fr) * 0.55)                 # the pale curling edges
    rgb = mix(rgb, col('#8f5a3c'), smooth(0.62, 0.8, noise(seed + 7, 4, 6, 5)) * 0.5)
    rgb = mix(rgb, col('#a08a76'), smooth(0.68, 0.85, noise(seed + 8, 3, 4, 5)) * 0.5)
    rgb = rgb * (0.9 + 0.2 * noise(seed + 9, 40, 70, 3, 0.8))[..., None]
    return light(rgb, blur(h, 0.8), 9.0, 0.6)


def spruce(seed=400):
    """Norway spruce, 0.4 m: thin roundish scales of 1-3 cm, their lower edges lifting, grey over red-brown"""
    wx, wy = (noise(seed, 6, 6, 4) - 0.5) * 0.08, (noise(seed + 1, 6, 6, 4) - 0.5) * 0.08
    r = noise(seed + 2, 30, 30, 4, 0.6)
    h = np.zeros((S, S), np.float32)
    top = np.zeros((S, S), np.float32)
    ids = np.zeros((S, S), np.int64)
    for i, (nx, ny) in enumerate(((13, 17), (19, 23))):
        e, k = cells(seed + 5 + i, nx, ny, X + wx + (r - 0.5) * 0.012, Y + wy + (r - 0.5) * 0.012)
        up = rnd(k, seed + 7 + i)
        # each scale slopes: thick at its lower edge, thin above
        g = np.random.default_rng(seed + 5 + i)
        s = smooth(0.0, 0.1, e + (r - 0.5) * 0.06) * (0.35 + 0.65 * up)
        lay = s > h
        h = np.where(lay, s, h)
        ids = np.where(lay, k + i * 1000, ids)
        top = np.where(lay, e, top)
    tone = rnd(ids, seed + 11)
    rgb = mix(col('#75685d'), col('#a19488'), np.clip(tone * 0.7 + noise(seed + 12, 5, 6, 5) * 0.4, 0, 1))
    rgb = mix(rgb, col('#8d6450'), smooth(0.7, 0.95, rnd(ids, seed + 13)) * 0.6)
    rgb = mix(col('#3d302a'), rgb, smooth(0.05, 0.4, h))
    rgb = mix(rgb, col('#a9ab9e'), smooth(0.6, 0.72, noise(seed + 14, 4, 5, 6, 0.6)) * 0.5)      # crust lichen
    rgb = rgb * (0.86 + 0.28 * noise(seed + 15, 50, 50, 3, 0.8))[..., None]
    return light(rgb, blur(h + 0.12 * r, 0.8), 3.5, 0.75)


def birch(seed=500):
    """Silver birch, 0.5 m round and 1 m up: warm white paper, fine dark pores in level rows, grey bands, now and then a
    rough black diamond where the bark has burst"""
    n = noise(seed, 4, 8, 5)
    rgb = mix(col('#e2ddd2'), col('#f0ece2'), n)
    rgb = mix(rgb, col('#cdb9a2'), smooth(0.6, 0.85, noise(seed + 1, 4, 7, 5)) * 0.35)           # salmon under the paper
    rgb = mix(rgb, col('#b9b5ad'), smooth(0.62, 0.8, noise(seed + 2, 3, 14, 5)) * 0.4)          # grey bands
    h = 0.5 + 0.25 * (noise(seed + 3, 4, 60, 4) - 0.5)
    g = np.random.default_rng(seed + 4)
    dark = np.zeros((S, S), np.float32)

    def spot(cx, cy, w, t, a, bend=0.0, ragged=0.0):
        """One dark mark w wide, t high (pixels)"""
        x0, x1, y0, y1 = int(cx - w), int(cx + w) + 1, int(cy - t * 3 - abs(bend)) - 2, int(cy + t * 3 + abs(bend)) + 3
        yy, xx = np.mgrid[y0:y1, x0:x1].astype(np.float32)
        u = (xx - cx) / w
        c = cy + bend * u * u
        half = t * np.clip(1 - u * u, 0, 1) ** 0.7
        if ragged:
            half = half * (1 + ragged * (jag[yy.astype(int) % S, xx.astype(int) % S] - 0.5) * 2)
        v = a * smooth(half + 0.9, half - 0.9, np.abs(yy - c)) * (np.abs(u) < 1)
        iy, ix = yy.astype(int) % S, xx.astype(int) % S
        dark[iy, ix] = np.maximum(dark[iy, ix], v)
    jag = noise(seed + 5, 60, 30, 3, 0.7)
    rows = g.random(46) * S
    for _ in range(620):                                   # pores: in rows round the trunk
        y = rows[g.integers(46)] + g.normal() * 3
        spot(g.random() * S, y, 6 + g.random() ** 3 * 70, 0.8 + g.random() * 1.6, 0.4 + 0.5 * g.random())
    for _ in range(2):                                      # an old branch: a soft arch, never a drawn line
        spot(g.random() * S, g.random() * S, 60 + 50 * g.random(), 3 + 4 * g.random(), 0.8, 16 + 14 * g.random(), 1.0)
    # burst diamonds: black, cracked, wider than high in the picture's metres
    burst = np.zeros((S, S), np.float32)
    big = noise(seed + 6, 20, 20, 4, 0.6)
    for _ in range(4):
        cx, cy, w, t = g.random(), g.random(), 0.05 + 0.08 * g.random(), 0.02 + 0.035 * g.random()
        dx, dy = np.abs((X - cx + 0.5) % 1 - 0.5) / w, np.abs((Y - cy + 0.5) % 1 - 0.5) / t
        burst = np.maximum(burst, smooth(1.15, 0.65, dx + dy + (big - 0.5) * 1.8))
    e, k = cells(seed + 7, 22, 16, X + (big - 0.5) * 0.05, Y + (big - 0.5) * 0.04)
    crack = smooth(0.0, 0.16, e)
    rgb = mix(rgb, mix(col('#1d1916'), col('#5b514a'), crack * (0.3 + 0.7 * rnd(k, seed + 8))), burst)
    rgb = mix(rgb, col('#2f2a27'), dark * (1 - burst))
    # paper edges peeling: a light rim over a shadow
    lv = noise(seed + 9, 3, 26, 4) * 6
    fr = lv - np.floor(lv)
    rgb = rgb * (1 + 0.05 * smooth(0.1, 0.0, fr) - 0.12 * smooth(0.93, 1.0, fr))[..., None]
    h = h + 0.12 * np.floor(lv) / 6 - dark * 0.1 + burst * (crack * 0.35 - 0.1)
    return light(rgb, blur(h, 0.8), 4.0, 0.4, 2.0)


def beech(seed=600):
    """Beech and aspen, 0.6 m: smooth grey, faint level wrinkles, pale crust lichen, small dark warts"""
    n = noise(seed, 4, 6, 6)
    rgb = mix(col('#7e7f77'), col('#a5a59b'), n)
    w = noise(seed + 1, 9, 26, 4)
    h = 0.4 * w + 0.3 * noise(seed + 2, 9, 9, 4)
    li = noise(seed + 3, 5, 5, 6, 0.62)
    m = smooth(0.58, 0.64, li)
    rgb = mix(rgb, col('#bdbfb2'), m * 0.6)
    rgb = mix(rgb, col('#8d9573'), smooth(0.62, 0.8, noise(seed + 4, 3, 4, 6, 0.6)) * 0.5)
    rgb = mix(rgb, col('#5f5f58'), smooth(0.64, 0.84, noise(seed + 5, 3, 7, 5)) * 0.5)
    e, k = cells(seed + 6, 26, 26, X, Y)
    wart = smooth(0.40, 0.5, e + (w - 0.5) * 0.12) * (rnd(k, seed + 7) > 0.7)
    rgb = mix(rgb, col('#4a4841'), wart * 0.7)
    rgb = rgb * (0.9 + 0.2 * noise(seed + 8, 60, 60, 3, 0.8))[..., None]
    return light(rgb, blur(h + m * 0.05 + wart * 0.1, 0.9), 2.2, 0.3)


def tile(rgb):
    """1024 px: the picture with 32 px of itself all round"""
    a = np.clip(rgb * 255 + 0.5, 0, 255).astype(np.uint8)
    return Image.fromarray(np.pad(a, ((32, 32), (32, 32), (0, 0)), 'wrap'))


if __name__ == '__main__':
    from multiprocessing import Pool
    Image.MAX_IMAGE_PIXELS = None
    jobs = [(pine_low, 100), (pine_high, 300), (spruce, 400), (birch, 500), (beech, 600), (pine_low, 200)]
    with Pool(3) as pool:
        pics = [tile(r.get()) for r in [pool.apply_async(f, (s,)) for f, s in jobs]]
    hd = Image.new('RGB', (3072, 2048))
    for i, p in enumerate(pics):
        hd.paste(p, (i % 3 * 1024, i // 3 * 1024))
    hd.save(sys.argv[1])
    atlas = Image.open(sys.argv[2]).convert('RGBA')
    n = atlas.width // 512
    for i, p in zip((0, 1, 2, 3, 4, 35), pics):
        atlas.paste(p.resize((512, 512), Image.LANCZOS).convert('RGBA'), (i % n * 512, i // n * 512))
    atlas.save(sys.argv[2])
    if len(sys.argv) > 3:
        hd.resize((1536, 1024), Image.LANCZOS).save(sys.argv[3])
