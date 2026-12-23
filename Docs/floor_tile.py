"""The forest floor's own detail (Resources/Textures/TvForestFloor.png), 2.5 m of ground that repeats.

The picture is multiplied on the ground's colour (TvVertexLit, _FloorTex), as linear numbers: 1/2.2 of full white leaves the
colour as it is. Red, green and blue hold the bare floor: pine and spruce needles, birch leaves, twigs, bark flakes and cone
scales lying on each other. Alpha holds the moss: thousands of small feathery shoots. The shader takes the moss where
the ground is green and the needles where it is brown.

usage: python3 floor_tile.py out.png [preview.png]
"""
import math
import sys

import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import gaussian_filter, map_coordinates

S = 2048                    # 2.5 m, 1.2 mm a pixel
MM = S / 2500
FULL = 2.2                  # what full white stands for

rng = np.random.default_rng(20261223)


def noise(seed, cells, octaves=5, fall=0.5, size=S):
    """Repeating value noise 0..1"""
    g = np.random.default_rng(seed)
    c = np.arange(size, dtype=np.float32) / size
    y, x = np.meshgrid(c, c, indexing='ij')
    out, amp, tot = np.zeros((size, size), np.float32), 1.0, 0.0
    for _ in range(octaves):
        a = g.random((cells, cells)).astype(np.float32)
        out += amp * map_coordinates(a, [y * cells, x * cells], order=3, mode='grid-wrap')
        tot += amp
        amp *= fall
        cells *= 2
    out /= tot
    return np.clip((out - out.mean()) / (out.std() * 4) + 0.5, 0, 1)


def blur(a, s):
    return gaussian_filter(a, s, mode='wrap')


# ---------------------------------------------------------------- the moss

def shoot(g, length):
    """One feathery moss shoot from above: height 0..1 on a small square, 0 outside"""
    k = 3
    n = int(length * 1.5) * k
    im = Image.new('L', (n, n), 0)
    d = ImageDraw.Draw(im)
    a = g.random() * 2 * math.pi
    x, y = n / 2 - math.cos(a) * length * k * 0.5, n / 2 - math.sin(a) * length * k * 0.5
    bend = (g.random() - 0.5) * 0.07
    steps = 13
    for i in range(steps):
        t = i / steps
        nx, ny = x + math.cos(a) * length * k / steps, y + math.sin(a) * length * k / steps
        side = length * k * 0.36 * math.sin(math.pi * min(1, t * 0.85 + 0.2)) ** 0.8
        for s in (-1, 1):
            b = a + s * (1.0 + g.random() * 0.25)
            ex, ey = x + math.cos(b) * side, y + math.sin(b) * side
            d.line([x, y, ex, ey], fill=int(125 + 60 * t + g.random() * 40), width=int(1.7 * k))
        x, y = nx, ny
        a += bend
        d.line([x, y, x - math.cos(a) * length * k / steps, y - math.sin(a) * length * k / steps], fill=int(190 + 60 * t), width=int(1.6 * k))
    return np.asarray(im.resize((n // k, n // k), Image.LANCZOS), np.float32) / 255


def moss():
    g = np.random.default_rng(5)
    stamps = [shoot(g, (38 + 34 * g.random()) * MM) for _ in range(90)]
    h = np.zeros((S, S), np.float32)            # the height of what lies on top
    tone = np.ones((S, S), np.float32)
    lift = noise(11, 14, 4)
    for i in range(15000):
        s = stamps[g.integers(len(stamps))]
        n = len(s)
        cy, cx = g.integers(S), g.integers(S)
        ys, xs = (cy + np.arange(n)) % S, (cx + np.arange(n)) % S
        base = 0.55 * lift[cy, cx] + 0.55 * g.random()
        z = np.where(s > 0.12, base + s * 0.5, 0)
        ix = np.ix_(ys, xs)
        old = h[ix]
        over = z > old
        h[ix] = np.where(over, z, old)
        tone[ix] = np.where(over, (0.55 + 0.75 * s) * (0.8 + 0.4 * g.random()), tone[ix])
    deep = np.clip(1.15 - (blur(h, 4) - h) * 1.6 - (blur(h, 14) - h) * 0.9, 0.25, 1.5)
    side = np.clip(1 + (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.35 + (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.35, 0.6, 1.5)
    out = tone * deep * side * (0.45 + 1.1 * noise(12, 9, 5, 0.6))
    return out / out.mean()


# ---------------------------------------------------------------- the needles

def col(h):
    """sRGB -> linear"""
    c = np.array([int(h[i:i + 2], 16) for i in (1, 3, 5)], np.float32) / 255
    return c ** 2.2


class Floor:
    def __init__(self):
        n = noise(21, 8, 6, 0.6)
        crumb = noise(22, 128, 4, 0.75)
        a, b = col('#3a2c20'), col('#6a5340')
        self.rgb = (a + (b - a) * (n * 0.6 + crumb * 0.4)[..., None]) * (0.6 + 0.8 * crumb[..., None])

    def lay(self, count, draw, colours, shade=0.5, soft=2.2):
        """One layer of things: what is under them darkens round them, then they are drawn. Painted at twice the size"""
        k = 2
        big = Image.new('RGBA', (S * k, S * k), (0, 0, 0, 0))
        d = ImageDraw.Draw(big)
        for _ in range(count):
            x, y = rng.random() * S, rng.random() * S
            state = rng.bit_generator.state
            reach = 110 * MM
            xs = [0] + ([S] if x < reach else []) + ([-S] if x > S - reach else [])
            ys = [0] + ([S] if y < reach else []) + ([-S] if y > S - reach else [])
            for ox in xs:
                for oy in ys:
                    rng.bit_generator.state = state
                    c = colours[rng.integers(len(colours))]
                    v = 0.7 + 0.6 * rng.random()
                    fill = tuple(int(min(255, int(c[i:i + 2], 16) * v)) for i in (1, 3, 5)) + (255,)
                    draw(d, (x + ox) * k, (y + oy) * k, MM * k, fill)
        a = np.asarray(big.resize((S, S), Image.BOX), np.float32) / 255
        m = a[..., 3]
        under = np.clip(np.roll(blur(m, soft), (int(soft), int(soft)), (0, 1)) * 1.5, 0, 1) * shade
        self.rgb *= (1 - under)[..., None]
        c = (a[..., :3] / np.maximum(m, 1e-3)[..., None]) ** 2.2
        self.rgb += (c - self.rgb) * m[..., None]


def pine_needles(d, x, y, mm, fill):
    """Two needles from one sheath, 4-6 cm"""
    a, l = rng.random() * 6.283, (38 + 22 * rng.random()) * mm
    for s in (-1, 1):
        b, pts, px, py = a + s * (0.02 + 0.10 * rng.random()), [(x, y)], x, y
        curve = (rng.random() - 0.5) * 0.12
        for _ in range(5):
            px, py = px + math.cos(b) * l / 5, py + math.sin(b) * l / 5
            b += curve
            pts.append((px, py))
        d.line(pts, fill=fill, width=max(2, round(1.7 * mm)))


def spruce_needle(d, x, y, mm, fill):
    a, l = rng.random() * 6.283, (11 + 8 * rng.random()) * mm
    d.line([x, y, x + math.cos(a) * l, y + math.sin(a) * l], fill=fill, width=max(2, round(1.8 * mm)))


def leaf(d, x, y, mm, fill):
    """A birch leaf, 3-4 cm, with its middle rib"""
    a, l = rng.random() * 6.283, (26 + 14 * rng.random()) * mm
    w = l * (0.32 + 0.12 * rng.random())
    ca, sa = math.cos(a), math.sin(a)
    pts = []
    for t in np.linspace(0, 1, 9):
        pts.append((t, math.sin(math.pi * t ** 0.65) ** 0.9))
    ring = [(t, h) for t, h in pts] + [(t, -h) for t, h in pts[::-1]]
    d.polygon([(x + ca * t * l - sa * h * w, y + sa * t * l + ca * h * w) for t, h in ring], fill=fill)
    dark = tuple(int(c * 0.6) for c in fill[:3]) + (255,)
    d.line([x, y, x + ca * l, y + sa * l], fill=dark, width=max(1, round(0.9 * mm)))


def twig(d, x, y, mm, fill):
    a, l, w = rng.random() * 6.283, (50 + 55 * rng.random()) * mm, 2.2 + 3 * rng.random()
    n = 8
    for i in range(n):
        nx, ny = x + math.cos(a) * l / n, y + math.sin(a) * l / n
        d.line([x, y, nx, ny], fill=fill, width=max(2, round(w * mm * (1 - 0.6 * i / n))))
        if rng.random() < 0.35:
            b, s = a + rng.choice([-1, 1]) * (0.5 + 0.5 * rng.random()), l * 0.2 * rng.random()
            d.line([nx, ny, nx + math.cos(b) * s, ny + math.sin(b) * s], fill=fill, width=max(2, round(1.4 * mm)))
        x, y = nx, ny
        a += (rng.random() - 0.5) * 0.45


def flake(d, x, y, mm, fill):
    """A flake of pine bark or a cone's scale"""
    r, a = (4 + 9 * rng.random() ** 2) * mm, rng.random() * 6.283
    pts = []
    for i in range(7):
        b = a + i * 6.283 / 7
        q = r * (0.65 + 0.5 * rng.random())
        pts.append((x + math.cos(b) * q, y + math.sin(b) * q * 0.7))
    d.polygon(pts, fill=fill)


def litter():
    f = Floor()
    old = ['#5c4432', '#6b4d36', '#7a583c', '#4e3b2d', '#83634a']
    new = ['#a5764a', '#b98a58', '#8f6540', '#c49a68', '#7c583a']
    f.lay(9000, spruce_needle, old, 0.35, 1.5)
    f.lay(3200, pine_needles, old, 0.4)
    f.lay(700, flake, ['#7a5440', '#5e4536', '#94705a'], 0.6)
    f.lay(110, leaf, ['#6e5134', '#7d6440', '#5c4630'], 0.6, 3)
    f.lay(10000, spruce_needle, old + new, 0.35, 1.5)
    f.lay(2600, pine_needles, old + new, 0.45)
    f.lay(130, twig, ['#5b4c40', '#6d5b4c', '#4a3b30'], 0.7, 3)
    f.lay(70, leaf, ['#a08045', '#8a6a3c', '#b0924e', '#74553a'], 0.7, 3)
    f.lay(3500, spruce_needle, new, 0.4, 1.5)
    f.lay(900, pine_needles, new, 0.5)
    lum = f.rgb @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    out = f.rgb / lum.mean()
    # the ground's own colour gives the brown: here only what differs from the floor's average colour
    mean = out.reshape(-1, 3).mean(0)
    out = (out / (0.25 + 0.75 * mean)) ** 0.72          # (a softer contrast: seen at a slant, the dark humus would take over)
    return out / out.mean() * 1.08


if __name__ == '__main__':
    from multiprocessing import Pool
    with Pool(2) as pool:
        m, l = pool.apply_async(moss), pool.apply_async(litter)
        a = np.dstack([l.get(), m.get()[..., None]])
    a = np.clip(a / FULL * 255 + 0.5, 0, 255).astype(np.uint8)
    Image.fromarray(a, 'RGBA').save(sys.argv[1])
    if len(sys.argv) > 2:
        c = a.astype(np.float32) / 255 * FULL
        brown, green = col('#6b5230') * c[..., :3], col('#5b7430') * c[..., 3:]
        out = np.hstack([brown[:1000, :1000], green[:1000, :1000]])
        Image.fromarray((np.clip(out, 0, 1) ** (1 / 2.2) * 255).astype(np.uint8)).save(sys.argv[2])
