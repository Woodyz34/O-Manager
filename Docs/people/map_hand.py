"""Makes the hand that holds the map in run-yourself (Assets/Resources/Hands) from Anders' own photo of 2026-12-29.

    python3 Docs/people/map_hand.py PHOTO.jpeg OUT_FOLDER

MapHand.png       the thumb, the back of the hand and the wrist, over the map, with a soft shadow on the paper. Bare: what the
                  strap covers on the photo is filled in with skin
MapHandUnder.png  the first finger's side of the hand, behind the map, carried on in under the paper
MapHandStrap.png  the strap (and, weakly, the nail, so it stays light on darker skin)
All three have the same frame: pixels of the photo's cut-out, CROP. The skin is evened out to the skin tone REF; the game
multiplies it by the runner's own (RunHandPicture). The photo itself is not in the repository.
"""
import os
import sys

import cv2
import numpy as np

CROP = (326, 1270, 944, 924)            # x, y, width, height in the photo of 2576 x 2194
MORE = 300                              # rows of wrist added under the photo's lower edge
REF = (240, 200, 166)
# The thumb's joint on the cut-out, the way the thumb points from it, how many degrees it is turned, and over how far it bends
JOINT, AXIS, TURN, BEND = (432, 470), (0.55, -0.835), 15, 85
RNG = np.random.default_rng(3)


def outline(points, h, w, smooth=True):
    """A closed curve through the points (Catmull-Rom), filled, 4 times as fine and scaled down: 0..1."""
    p = np.array(points, float)
    if smooth:
        q = []
        for i in range(len(p)):
            a, b, c, d = p[i - 1], p[i], p[(i + 1) % len(p)], p[(i + 2) % len(p)]
            for t in np.linspace(0, 1, 12, endpoint=False):
                q.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
        p = np.array(q)
    m = np.zeros((h * 4, w * 4), np.uint8)
    cv2.fillPoly(m, [np.int32(np.round(p * 4))], 255)
    return cv2.resize(m, (w, h), interpolation=cv2.INTER_AREA).astype(np.float32) / 255


def lin(c):
    c = c.astype(np.float32) / 255
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def gamma(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055) * 255


def blur(a, s):
    return cv2.GaussianBlur(a, (0, 0), s)


def bleed(img, known, s=6.0):
    """Colours carried out over the edge, so no background shines through where the edge is half clear."""
    k = known.astype(np.float32)
    out, have = img * k[..., None], k.copy()
    for r in (1.5, 3, 6, 14, 40, 120):
        f, g = blur(out, r), blur(have, r)
        fill = f / np.maximum(g, 1e-4)[..., None]
        new = (have < 0.5) & (g > 0.02)
        out[new], have[new] = fill[new], 1
    return out


def fill_skin(img, hole, valid, patch):
    """Skin over a hole: the light evenly on from its edges, the fine grain from a patch of skin beside."""
    ys, xs = np.nonzero(hole)
    y0, y1, x0, x1 = ys.min() - 60, ys.max() + 60, xs.min() - 60, xs.max() + 60
    part, h, v = img[y0:y1, x0:x1].copy(), hole[y0:y1, x0:x1], (valid & ~hole)[y0:y1, x0:x1]
    soft = blur(part * v[..., None], 7) / np.maximum(blur(v.astype(np.float32), 7), 1e-3)[..., None]
    low = bleed(soft, v)
    for _ in range(2500):                                       # Laplace, held by the skin round the hole
        n = blur(low, 2.0)
        low = np.where((h | ~v)[..., None], n, soft)
    # (beside a strap the skin is in its shadow: lighter, and the colour nearer the hand's own)
    whole = img[valid].mean(0)
    l = low.mean(2, keepdims=True)
    deep = np.clip(cv2.distanceTransform(h.astype(np.uint8), cv2.DIST_L2, 5) / 34, 0, 1)
    deep = (deep * deep * (3 - 2 * deep))[..., None]
    low = low + ((0.4 * low + 0.6 * (whole / whole.mean()) * l) * 1.1 - low) * deep
    px, py = patch
    tex = img[py:py + h.shape[0], px:px + h.shape[1]]
    grain = tex / np.maximum(blur(tex, 9), 1e-3)
    done = low * (1 + (np.clip(grain, 0.7, 1.3) - 1) * 1.2)
    mix = np.clip(blur(h.astype(np.float32), 5.0) * 2, 0, 1)[..., None]
    mix = np.maximum(mix, h[..., None])
    img[y0:y1, x0:x1] = part * (1 - mix) + done * mix
    return img


def main(photo, folder):
    x, y, w, h = CROP
    a = cv2.imread(photo)[y:y + h, x:x + w, ::-1]
    F = lambda pts: [(p[0] / 1.6, p[1] / 1.6) for p in pts]     # drawn on the cut-out 1.6 times as large
    low = 1478
    hand = F([(1038, 86), (1078, 99), (1106, 130), (1119, 170), (1116, 220), (1101, 286), (1077, 346), (1050, 404), (1021, 456), (996, 508),
              (955, 590), (912, 680), (880, 745), (868, 800), (860, 850), (846, 900), (841, 1000), (838, 1090), (833, 1160), (819, 1250),
              (795, 1340), (772, 1410), (756, 1475), (744, 1560), (20, 1620), (48, 1478), (68, 1380), (86, 1220), (98, 1060), (106, 930), (117, 800),
              (126, 740), (124, 610), (140, 566), (212, 492), (330, 425), (443, 357), (520, 420), (548, 520), (560, 632), (613, 572), (698, 457), (762, 370),
              (790, 310), (850, 215), (905, 135), (965, 96)])
    # The first finger's side, over the edge of the map: from the web between it and the thumb out to the left
    under = F([(20, 730), (300, 700), (480, 690), (556, 655), (640, 560), (640, 250), (443, 250), (20, 400)])
    strap = F([(524, 330), (560, 336), (612, 342), (654, 320), (690, 350), (757, 380), (860, 418), (960, 470), (1008, 505), (1016, 535), (960, 588),
               (914, 650), (882, 727), (842, 730), (760, 690), (690, 652), (620, 622), (550, 600), (482, 580), (468, 530), (476, 460), (496, 390)])
    nail = F([(925, 135), (980, 108), (1050, 115), (1095, 150), (1100, 210), (1085, 270), (1060, 305), (1010, 300), (940, 262), (903, 225), (902, 180)])
    H = h + MORE
    img = np.zeros((H, w, 3), np.float32)
    img[:h] = lin(a)
    # On below the photo: the wrist mirrored in its lower edge, between its own two sides
    left = lambda r: np.interp(r, [660, 862, 924, 1300], [66, 43, 30, 6])
    right = lambda r: np.interp(r, [725, 837, 881, 920, 1300], [519, 496, 484, 471, 396])
    rows, cols = np.mgrid[0:H, 0:w].astype(np.float32)
    back = np.where(rows < h - 8, rows, 2 * (h - 8) - rows)
    t = (cols - left(rows)) / (right(rows) - left(rows))
    src = left(back) + t * (right(back) - left(back))
    beyond = cv2.remap(img, src.astype(np.float32), back.astype(np.float32), cv2.INTER_CUBIC, borderMode=cv2.BORDER_REPLICATE)
    img[h - 8:] = beyond[h - 8:]
    whole = outline(hand, H, w)
    # (the photo's edge pixels hold some of what is behind: a little inside)
    sides = outline([(left(840), 840), (left(870), 870)] + [(left(r), r) for r in range(900, H + 40, 40)] + [(right(r), r) for r in range(H + 20, 820, -20)], H, w, False)
    whole = np.where(rows > h - 12, sides, whole)
    band, nailed, over = outline(strap, H, w), outline(nail, H, w), outline(under, H, w, False)
    # What the photo shows of the skin: not under the strap, and at the first finger only to the edge of the map
    paper = outline(F([(440, 340), (446, 450), (462, 560), (474, 600), (520, 618), (552, 636), (585, 585), (735, 372), (700, 250), (440, 250)]), H, w, False) > 0.02
    grown = cv2.dilate((band > 0.02).astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (31, 31))) > 0
    thread = outline(F([(826, 366), (890, 372), (890, 432), (826, 420)]), H, w, False) > 0.1
    clear = outline(F([(470, 575), (560, 600), (600, 625), (585, 648), (540, 640), (500, 620)]), H, w, False) > 0.1
    skin = cv2.erode(((whole > 0.99) & ~paper).astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (11, 11))) > 0
    known = skin & ~grown & ~thread & ~clear
    # The strap out of the photo before the skin is filled in
    strip = bleed(img, cv2.erode((band > 0.99).astype(np.uint8), np.ones((3, 3), np.uint8)) > 0)
    nails = img.copy()
    print("skin", known.sum())
    hole = (cv2.dilate((whole > 0).astype(np.uint8), np.ones((5, 5), np.uint8)) > 0) & ~known & (rows < 560) & (rows > 150)
    # only what is hidden, not the thin edge all round
    hidden = cv2.dilate((grown | thread | clear | paper).astype(np.uint8), np.ones((3, 3), np.uint8)) > 0
    img = fill_skin(img, hole & hidden, skin & ~hidden, (120, 560))
    img = bleed(img, cv2.erode((whole > 0.99).astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (11, 11))) > 0)
    # To the skin tone the game multiplies: the strong light from the side evened out a little, no brighter than white
    m = whole > 0.99
    mean = img[m].mean(0)
    lum = img @ np.array([0.2126, 0.7152, 0.0722], np.float32)
    wide = blur(np.where(m, lum, 0), 90) / np.maximum(blur(m.astype(np.float32), 90), 1e-3)
    even = (lum[m].mean() / np.maximum(wide, 1e-3)) ** 0.45
    ref = lin(np.array(REF, np.uint8))
    def shoulder(c):
        # (by the brightness: the colour stays)
        l = c @ np.array([0.2126, 0.7152, 0.0722], np.float32)
        return c * (np.where(l < 0.6, l, 0.6 + 0.4 * np.tanh((l - 0.6) / 0.4)) / np.maximum(l, 1e-4))[..., None]
    ratio = np.where(m[..., None], even[..., None], even[..., None])
    tone = shoulder(img / mean * 0.62 * ratio) * ref
    gain = 0.62 * ref.mean() / mean.mean()
    grey = shoulder(strip * gain * ratio * 0.85)
    fair = shoulder(nails / mean * 0.62 * ratio) * ref
    print("mean skin", gamma(mean), "->", gamma(tone[m].mean(0)))

    def save(name, rgb, alpha):
        out = np.dstack([gamma(rgb), np.clip(alpha, 0, 1) * 255]).round().astype(np.uint8)
        cv2.imwrite(os.path.join(folder, name), out[:, :, [2, 1, 0, 3]])

    under = np.clip(blur(over, 1.5) * 1.02 + (cols < 340) * (rows < 520) * (rows > 330), 0, 1) * (rows < 520)
    if TURN:
        # The thumb turned a little outwards in its own joint (2026-12-29, Anders: it covered the compass's black edge). The skin
        # over the joint goes with it more and more, from the back of the hand to the strap
        turn = lambda a: cv2.remap(a.astype(np.float32), *way, cv2.INTER_CUBIC, borderMode=cv2.BORDER_CONSTANT if a.ndim == 2 else cv2.BORDER_REPLICATE)
        fx, fy = cols.copy(), rows.copy()
        for _ in range(25):
            s = np.clip(((fx - JOINT[0]) * AXIS[0] + (fy - JOINT[1]) * AXIS[1] + BEND) / (2 * BEND), 0, 1)
            g = s * s * (3 - 2 * s) * np.radians(TURN)
            dx, dy = cols - JOINT[0], rows - JOINT[1]
            nx, ny = JOINT[0] + dx * np.cos(g) - dy * np.sin(g), JOINT[1] + dx * np.sin(g) + dy * np.cos(g)
            fx, fy = fx * 0.4 + nx * 0.6, fy * 0.4 + ny * 0.6
        way = fx.astype(np.float32), fy.astype(np.float32)
        tone, grey, fair, whole, over, band, nailed, under = (turn(a) for a in (tone, grey, fair, whole, over, band, nailed, under))
        whole, over, band, nailed = (np.clip(a, 0, 1) for a in (whole, over, band, nailed))
    front = np.clip(whole * (1 - blur(over, 1.5)), 0, 1)
    # The shadow on the paper: only over the map, not out in the air to the left of it
    edge = np.clip((cols - (290 - np.clip(rows - 380, 0, 2000) * 0.05)) / 26, 0, 1)
    def shadow(solid):
        shade = np.zeros_like(front)
        for dx, dy, s, k in ((5, 4, 4, 0.34), (16, 12, 14, 0.24)):
            moved = cv2.warpAffine(solid, np.float32([[1, 0, dx], [0, 1, dy]]), (w, H))
            shade = 1 - (1 - shade) * (1 - blur(moved, s) * k)
        return shade * edge
    shade = shadow(front)
    total = front + shade * (1 - front)
    rgb = tone * (front / np.maximum(total, 1e-4))[..., None]
    save("MapHand.png", rgb, total)
    save("MapHandUnder.png", tone, whole * np.clip(under, 0, 1))
    k = np.clip(blur(nailed, 3) * 1.1 - 0.1, 0, 1) * 0.45
    total = band + k * (1 - band)
    cast = np.clip(shadow(np.maximum(front, band)) - shade, 0, 1) * (1 - front) * (1 - total)
    rgb = grey * band[..., None] + fair * (k * (1 - band))[..., None]
    save("MapHandStrap.png", rgb / np.maximum(total + cast, 1e-4)[..., None], total + cast)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
