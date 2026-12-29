"""Makes the thumb compass of run-yourself (Assets/Resources/Hands/Compass*.png) from Anders' own photo of 2026-12-29.

    python3 Docs/people/map_compass.py PHOTO.jpeg OUT_FOLDER

CompassCapsule.png  the capsule's silver ring as it is on the photo, clear glass in it and its shadow on the map round it
CompassNeedle.png   the needle: two bars, red to the north and white to the south, the map seen between them, and the photo's own hub
CompassPlate.png    the clear plate with its lines; the orange stripes are the photo's
Measures in millimetres as in RunCompassArt. The photo itself is not in the repository.
"""
import math
import os
import sys

import cv2
import numpy as np

CROP = (326, 1270, 944, 924)
MIDDLE = (732, 487)                     # the capsule on the cut-out
D = 33.0                                # its width
ROUND = 1.3                             # the capsule's picture is this much wider than the capsule
N = 16                                  # dots a millimetre
PLATE = (63.0, 72.0, 13.0, 34.0)        # width, height, where the thumb is
OUTLINE = [(23, 35.8), (25.5, 36.2), (25.7, 8), (43, 6.5), (47.5, 5.5), (47.5, -5.5), (44.5, -19), (32.5, -28), (25.7, -32.2), (21.5, -27),
           (11, -13.5), (-7.5, -5.5), (-11, 2.5), (-1, 13.8), (-1, 30.5)]


def blur(a, s):
    return cv2.GaussianBlur(a, (0, 0), s)


class Sheet:
    """A picture put together layer by layer (colours 0..255, premultiplied)."""

    def __init__(self, w, h):
        self.c, self.a = np.zeros((h, w, 3), np.float32), np.zeros((h, w), np.float32)

    def over(self, colour, alpha):
        alpha = np.clip(alpha, 0, 1)
        self.c = np.asarray(colour, np.float32) * alpha[..., None] + self.c * (1 - alpha[..., None])
        self.a = alpha + self.a * (1 - alpha)

    def save(self, path):
        rgb = self.c / np.maximum(self.a, 1e-4)[..., None]
        out = np.dstack([rgb[..., ::-1], self.a * 255]).clip(0, 255).round().astype(np.uint8)
        cv2.imwrite(path, out)


def capsule(photo, folder):
    s = int(D * ROUND * N)
    yy, xx = np.mgrid[0:s, 0:s].astype(np.float32) + 0.5 - s / 2
    r, t = np.hypot(xx, yy) / (D * N / 2), np.arctan2(yy, xx)
    out = Sheet(s, s)
    disc = np.clip((1 - r) * D * N / 2 + 0.5, 0, 1).astype(np.float32)
    for dx, dy, soft, k in ((0.35, 0.35, 0.5, 0.42), (1.1, 1.2, 1.5, 0.34)):
        cast = blur(cv2.warpAffine(disc, np.float32([[1, 0, dx * N], [0, 1, dy * N]]), (s, s)), soft * N)
        out.over((12, 16, 14), cast * k * np.clip((r - 0.97) * 40, 0, 1))
    # Glass and liquid: hardly any colour, hazy towards the wall, which stands a little inside the ring
    out.over((222, 232, 226), disc * 0.10)
    out.over((120, 130, 122), disc * 0.42 * np.clip((r - 0.70) / 0.2, 0, 1) ** 2)
    light = 0.5 + 0.5 * np.cos(t - math.radians(-125))
    out.over((18, 24, 22), disc * 0.40 * np.exp(-((r - 0.875) / 0.028) ** 2) * light)            # the ring's shadow falls in
    out.over((250, 252, 248), disc * 0.34 * np.exp(-((r - 0.80) / 0.022) ** 2) * np.clip(np.cos(t - math.radians(20)), 0, 1) ** 3)
    # What the window behind mirrors in the glass
    sheen = np.exp(-(((xx * 0.8 + yy * 0.6) / (D * N) + 0.21) / 0.10) ** 2) * np.clip((0.80 - r) / 0.12, 0, 1)
    out.over((255, 255, 255), sheen * 0.16)
    for x, y, a, b, k in ((0.56, 0.44, 0.035, 0.09, 0.85), (0.66, 0.02, 0.012, 0.13, 0.6), (-0.10, -0.70, 0.05, 0.02, 0.45)):
        u, v = xx / (D * N / 2) - x, yy / (D * N / 2) - y
        w = math.atan2(y, x)
        p, q = u * math.cos(w) + v * math.sin(w), -u * math.sin(w) + v * math.cos(w)
        out.over((255, 255, 252), k * np.exp(-(p / a) ** 2 - (q / b) ** 2))
    # The ring, straight from the photo: from its inner edge to its outer, both a little oval there
    inner, outer = (577, 604, 474, 503), (580, 594, 508, 545)       # x, y, half widths, 3 times as large, from 200 up and left of MIDDLE
    q = np.clip((r - 0.900) / (1 - 0.900), -0.2, 1.1)
    e = [inner[k] + (outer[k] - inner[k]) * q for k in range(4)]
    mx = (e[0] + e[2] * np.cos(t)) / 3 + MIDDLE[0] - 200
    my = (e[1] + e[3] * np.sin(t)) / 3 + MIDDLE[1] - 200
    ring = cv2.remap(photo, mx.astype(np.float32), my.astype(np.float32), cv2.INTER_CUBIC).astype(np.float32)
    # evened out along the ring (the photo's own dots), and with the metal's own colour
    p = cv2.warpPolar(ring, (int(s * 0.75), 2160), (s / 2, s / 2), s * 0.75, cv2.WARP_POLAR_LINEAR)
    p = cv2.GaussianBlur(np.vstack([p[-60:], p, p[:60]]), (1, 41), 0.1, sigmaY=9)[60:-60]
    ring = cv2.warpPolar(p, (s, s), (s / 2, s / 2), s * 0.75, cv2.WARP_POLAR_LINEAR | cv2.WARP_INVERSE_MAP)
    grey = ring @ np.float32([0.3, 0.59, 0.11])
    ring = (grey[..., None] * 0.65 + ring * 0.35)
    low = np.percentile(ring[(r > 0.9) & (r < 0.99)], 4)
    ring = 84 + (ring - low) * 0.95
    band = np.clip((r - 0.900) * D * N / 2 + 0.5, 0, 1) * disc
    out.over(ring, band)
    out.over((30, 34, 32), 0.65 * np.exp(-((r - 0.900) / 0.006) ** 2) * disc)
    out.over((40, 44, 42), 0.5 * np.exp(-((r - 0.997) / 0.007) ** 2) * disc)
    out.save(os.path.join(folder, "CompassCapsule.png"))


def needle(photo, folder):
    """7 x 28 mm, the north up. Straightened out from the photo; its bars are cleaned of the photo's jagged edges."""
    k = 4                                                           # drawn so much finer
    w, h = 7 * N, 28 * N
    f = lambda x, y: (MIDDLE[0] - 200 + x / 3, MIDDLE[1] - 200 + y / 3)
    wide, long = 4.94 * N, 24.0 * N
    x0, x1, y0, y1 = (w - wide) / 2, (w + wide) / 2, (h - long) / 2, (h + long) / 2
    M = cv2.getPerspectiveTransform(np.float32([f(378, 932), f(275, 812), f(815, 250), f(922, 358)]), np.float32([(x0, y0), (x1, y0), (x1, y1), (x0, y1)]))
    real = cv2.warpPerspective(photo, M, (w, h), flags=cv2.INTER_CUBIC).astype(np.float32) * 1.28
    middle, slot, line = w / 2, 0.62 * N, 0.17 * N
    part = 0.585 * long + y0                                        # where the red meets the white
    def shape(points):
        m = np.zeros((h * k, w * k), np.uint8)
        cv2.fillPoly(m, [np.int32(np.round(np.float32(points) * k))], 255)
        return cv2.resize(m, (w, h), interpolation=cv2.INTER_AREA).astype(np.float32) / 255
    tip, notch = 0.5 * N, 0.45 * N
    whole = shape([(x0, y0 + tip), (middle, y0 - 0.1 * N), (x1, y0 + tip), (x1, y1), (x0, y1)])
    gap = shape([(middle - slot, y0 + 0.25 * N), (middle, y0 + 0.1 * N), (middle + slot, y0 + 0.25 * N), (middle + slot, y1 - line), (middle - slot, y1 - line)])
    reds = shape([(x0, 0), (x1, 0), (x1, part + notch), (middle, part - notch), (x0, part + notch)])
    out = Sheet(w, h)
    bars = np.clip(whole - gap, 0, 1)
    for s, a in ((0.16, 0.45), (0.32, 0.35)):
        out.over((10, 12, 12), blur(bars, s * N) * a)
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    # the grain and the light of the photo on the bars' own colours, a little rounded over each bar
    grain = blur(real, 1.2).mean(2)
    fine = np.clip(grain / np.maximum(blur(real, 5).mean(2), 1), 0.965, 1.035)[..., None]
    across = np.abs(xx + 0.5 - middle)
    round_ = 1.06 - 0.16 * np.clip((across - slot) / (wide / 2 - slot), 0, 1) ** 2 + 0.05 * (0.5 - yy / h)
    red, white = np.float32([196, 26, 16]), np.float32([219, 221, 213])
    colour = (red * reds[..., None] + white * (1 - reds[..., None])) * fine * round_[..., None]
    out.over(colour, bars)
    # The white block in the gap, on the south side of the hub
    block = shape([(middle - slot, part - 3.1 * N), (middle + slot, part - 3.1 * N), (middle + slot, part - 0.45 * N), (middle - slot, part - 0.45 * N)])
    out.over(white * 0.98, block)
    dark = np.float32([26, 24, 22])
    edge = lambda m: np.clip(m - cv2.erode(m, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5))), 0, 1)
    out.over(dark, np.maximum(edge(whole), edge(gap)) * 0.85)
    out.over(dark, np.exp(-((yy - (part + notch - np.clip(1 - across / (wide / 2), 0, 1) * 2 * notch)) / 1.2) ** 2) * bars * 0.75)
    # The hub: the photo's own
    cx, cy = w / 2, h / 2 - 0.1 * N
    hub = np.clip(1.25 - np.hypot(xx - cx, (yy - cy) * 0.80) / (1.55 * N), 0, 1)
    out.over(np.clip(real + (real - blur(real, 2.5)) * 0.9, 0, 250), np.clip(hub * 3.2, 0, 1))
    out.save(os.path.join(folder, "CompassNeedle.png"))


def plate(photo, folder):
    pw, ph, ox, oy = PLATE
    w, h, k = int(pw * N), int(ph * N), 4
    at = lambda x, y: ((x + ox) * N, h - (y + oy) * N)
    big = np.zeros((h * k // 2, w * k // 2), np.uint8)
    cv2.fillPoly(big, [np.int32([(p[0] * k / 2, p[1] * k / 2) for p in (at(*q) for q in OUTLINE)])], 255)
    body = blur(cv2.resize(big, (w, h), interpolation=cv2.INTER_AREA).astype(np.float32) / 255, 0.35 * N)
    body = np.clip((body - 0.5) * 9 + 0.5, 0, 1)                    # corners a little rounded
    inside = cv2.distanceTransform((body > 0.5).astype(np.uint8), cv2.DIST_L2, 5) / N
    out = Sheet(w, h)
    out.over((14, 18, 16), blur(cv2.warpAffine(body, np.float32([[1, 0, 0.5 * N], [0, 1, 0.5 * N]]), (w, h)), 0.55 * N) * (1 - body) * 0.38)
    out.over((226, 236, 232), body * 0.20)
    # The cut edge of clear plastic: dark where it turns the light away, bright beside
    gy, gx = np.gradient(blur(body, 0.4 * N))
    lit = np.clip(0.5 + (gx * 0.6 + gy * 0.8) * N * 0.9, 0, 1)
    out.over((92, 104, 100), body * np.exp(-((inside - 0.10) / 0.15) ** 2) * 0.60)
    out.over((255, 255, 255), body * np.exp(-((inside - 0.50) / 0.13) ** 2) * (0.12 + 0.50 * lit))
    out.over((120, 132, 126), body * np.exp(-((inside - 0.95) / 0.22) ** 2) * 0.14)
    def line(a, b, half, colour, alpha=1.0):
        m = np.zeros((h, w), np.uint8)
        p, q = at(*a), at(*b)
        cv2.line(m, tuple(int(round(v * 16)) for v in p), tuple(int(round(v * 16)) for v in q), 255, max(1, int(round(half * 2 * N))), cv2.LINE_AA, 4)
        out.over(colour, m.astype(np.float32) / 255 * alpha)
    line((25.45, 35.7), (25.45, -31.4), 0.2, (24, 24, 26), 0.95)
    line((21.8, 33.5), (21.8, -26.4), 0.16, (214, 112, 40), 0.9)
    # The orange stripes with their black sides, from the photo (corners there: upper left, upper right, lower right, lower left)
    for quad, x, top, low in ((((458, 47), (480, 47), (472, 226), (446, 221)), -1.1, 30.4, 14.4), (((884, 321), (908, 321), (905, 372), (884, 372)), 45.4, 5.6, -5.4)):
        a, b = at(x, top), at(x + 1.75, low)
        W, H = int(b[0] - a[0]), int(b[1] - a[1])
        M = cv2.getPerspectiveTransform(np.float32(quad), np.float32([(0, 0), (W, 0), (W, H), (0, H)]))
        real = np.clip(cv2.warpPerspective(photo, M, (W, H), flags=cv2.INTER_CUBIC).astype(np.float32) * 1.08, 0, 255)
        full, mask = np.zeros((h, w, 3), np.float32), np.zeros((h, w), np.float32)
        X, Y = int(a[0]), int(a[1])
        full[Y:Y + H, X:X + W] = real
        mask[Y + 1:Y + H - 1, X + 1:X + W - 1] = 1
        out.over((10, 12, 12), blur(mask, 0.35 * N) * 0.4)
        out.over(full, np.clip(blur(mask, 0.8), 0, 1) * mask)
    out.save(os.path.join(folder, "CompassPlate.png"))


if __name__ == "__main__":
    x, y, w, h = CROP
    cut = cv2.imread(sys.argv[1])[y:y + h, x:x + w, ::-1].copy()
    capsule(cut, sys.argv[2])
    needle(cut, sys.argv[2])
    plate(cut, sys.argv[2])
