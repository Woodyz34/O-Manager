"""How much of each plant's picture is empty at its edges: the table TvAtlas.Trims in TvFlora.cs.

A card is drawn over its whole face, also where the picture is clear, and a clear pixel costs as much as a leaf. So the
cards are cut to a four-sided shape just round what the picture shows (Card in TvFlora.cs), or a six-sided one, with a
corner half-way up each side, where the card is bent there anyway or where that leaves out much more. Run this after plant_tiles.py
has changed a tile; it writes the table straight into the file.

usage: python3 plant_trims.py ../Assets/Resources/Textures/TvForestAtlas.png ../Assets/Scripts/TV/TvFlora.cs
"""
import re
import sys

import numpy as np
from PIL import Image
from scipy.optimize import linprog

TILES = [5, 6, 7, 8, 9, 10, 11, 12, 16, 17, 18, 19] + list(range(48, 62))
TILES = [t for t in TILES if t not in (53, 55, 56)]          # (these lie flat and repeat both ways)
MARGIN = 0.02
STRAY = 1 / 150


def trim(a):
    """bottom v, top v, then left and right u at the bottom and at the top; then the six-sided shape's left and right u at
    the bottom, half-way up (v = 0.5) and at the top"""
    n = len(a)
    # (a few stray needle tips may go: one plant pixel in 150 at each edge)
    per_row = a.sum(1).cumsum() / a.sum()
    rows = np.nonzero((a.sum(1) > 1) & (per_row > STRAY) & (per_row < 1 - STRAY / 4))[0]
    v = 1 - (rows + 0.5) / n
    lo, hi = max(0.0, v.min() - MARGIN), min(1.0, v.max() + MARGIN)
    if lo < 0.06:
        lo = 0.0                                             # (the foot of a plant stands in the ground)
    left = np.array([np.quantile(np.nonzero(a[y])[0], STRAY) for y in rows]) / n - MARGIN
    right = np.array([np.quantile(np.nonzero(a[y])[0], 1 - STRAY) + 1 for y in rows]) / n + MARGIN
    t = (v - lo) / (hi - lo)

    def side(edge):
        """The line from (bottom) to (top), inside 0..1, that keeps left of `edge` everywhere and leaves out the most"""
        best = (0.0, 0.0)
        for b in np.linspace(0, 0.6, 61):
            # the highest top end that still keeps left of the edge
            room = np.where(t > 1e-3, (edge - b * (1 - t)) / np.maximum(t, 1e-3), 9.0)
            if (edge[t <= 1e-3] < b).any():
                continue
            e = min(0.6, room.min())
            if e >= 0 and b + e > sum(best):
                best = (b, e)
        return best
    l, r = side(left), side(1 - right)
    # The same with a corner at v = 0.5 as well: the three places along each side that leave out the most
    mid = (0.5 - lo) / (hi - lo)

    def bent(edge):
        low = t <= mid
        f = np.where(low, t / mid, (t - mid) / (1 - mid))
        # one row for each row of the picture: the line there <= the edge
        rows_ = np.stack([np.where(low, 1 - f, 0), np.where(low, f, 1 - f), np.where(low, 0, f)], 1)
        k = linprog([-mid, -1, -(1 - mid)], A_ub=rows_, b_ub=np.maximum(edge, 0), bounds=[(0, 0.6)] * 3)
        return np.maximum(k.x, 0)
    a, b = bent(left), bent(1 - right)
    return lo, hi, l[0], 1 - r[0], l[1], 1 - r[1], a[0], 1 - b[0], a[1], 1 - b[1], a[2], 1 - b[2]


def areas(k):
    mid = (0.5 - k[0]) / (k[1] - k[0])
    one = (k[1] - k[0]) * ((k[3] - k[2]) + (k[5] - k[4])) / 2
    w = [k[7] - k[6], k[9] - k[8], k[11] - k[10]]
    return one, (k[1] - k[0]) * (mid * (w[0] + w[1]) + (1 - mid) * (w[1] + w[2])) / 2


if __name__ == '__main__':
    Image.MAX_IMAGE_PIXELS = None
    atlas = np.asarray(Image.open(sys.argv[1]).convert('RGBA'))[..., 3]
    per = atlas.shape[1] // 512
    lines = []
    for t in TILES:
        y, x = t // per * 512 + 16, t % per * 512 + 16
        k = trim(atlas[y:y + 480, x:x + 480] > 60)
        print(t, ' '.join('%.2f' % q for q in k), 'area %.2f, with six sides %.2f' % areas(k))
        lines.append('        { %d, new[] { %s } },' % (t, ', '.join('%.3gf' % q for q in k)))
    s = open(sys.argv[2], newline='').read()
    nl = '\r\n' if '\r\n' in s else '\n'
    new, count = re.subn(r'(// <trims>\r?\n).*?([ \t]*// </trims>)', lambda m: m.group(1) + nl.join(lines) + nl + m.group(2), s, flags=re.S)
    if count != 1:
        sys.exit('no <trims> table in ' + sys.argv[2])
    open(sys.argv[2], 'w', newline='').write(new)
