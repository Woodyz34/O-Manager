"""The hair styles of the portraits, combed on the heads with hair.py."""
import math

import numpy as np
from mathutils import Vector

import hair as hr
from hair import norm, smooth

COUNT = 42000            # hairs on a head


class Head:
    """What a style needs to know of the person's head."""

    def __init__(self, p, V, quads):
        F = np.concatenate([quads[:, [0, 1, 2]], quads[:, [0, 2, 3]]])
        F = F[(F[:, 0] != F[:, 1]) & (F[:, 1] != F[:, 2]) & (F[:, 0] != F[:, 2])]
        self.p, self.V, self.F, self.seed = p, V, F, p["seed"] * 977 + int(p["woman"])
        self.field = hr.Field(V, F)
        top = V[F][:, :, 2].min(1) > -0.75
        self.FH = F[top]
        self.fw = p["face_w"]
        self.top = float(V[np.unique(F), 2].max())
        self.ear = p.get("mh_ear")
        self.rng = np.random.default_rng(self.seed)

    def hairline(self, P, front, nape=-0.36, burn=-0.12, temple=0.0):
        return hairline(self.p, P, front, nape, burn, temple)

    def cover(self, front, nape=-0.36, burn=-0.12, temple=0.0, soft=0.12):
        def f(P):
            c = smooth(-0.01, soft, P[:, 2] - self.hairline(P, front, nape, burn, temple))
            if self.ear is not None:
                near = (np.abs(P[:, 0]) > 0.55 * self.fw) & (np.abs(P[:, 1]) < 0.45) & (P[:, 2] < 0.35)
                for i in np.nonzero(near)[0]:
                    if self.ear.find_nearest(Vector(P[i]), 0.02)[0] is not None:
                        c[i] = 0
            return c
        return f

    def roots(self, cover, count, seed=0):
        return hr.roots_on(self.V, self.FH, cover, count, self.seed + seed)


def hairline(p, P, front, nape=-0.36, burn=-0.12, temple=0.0):
    """How low the hair grows at the places P. Seen from the front it is a round arch: nearly level over the middle of
    the forehead, down past the end of the brow at the temples, then a sideburn before the ear. A man's corners go up
    a little (temple). Behind, it goes over the ears and down the nape. Uneven, as real ones are."""
    x = np.abs(P[:, 0]) / p["face_half"]                            # 0 the middle, 1 as wide as the cheek bones
    a = np.degrees(np.arctan2(np.abs(P[:, 0]) / p["face_w"], -P[:, 1] + 1e-6))      # 0 in front, 90 the ears, 180 behind
    brow = 0.11 + 0.26 * p["face_half"]
    drop = front - brow
    arch = np.interp(x, (0, 0.25, 0.45, 0.60, 0.72, 0.80, 0.86, 0.90, 0.95, 1.1),
                     (front, front - 0.02 * drop, front - 0.10 * drop + temple * 0.8, front - 0.30 * drop + temple, front - 0.66 * drop + temple * 0.6, brow, 0.12, 0.02, burn, burn))
    behind = np.interp(a, (84, 90, 112, 126, 180), (burn, 0.12, 0.05, nape, nape))
    k = smooth(80, 90, a)
    n = hr.noise3(P, p["seed"] + 50, 6.0)[:, 0] * 0.03 + hr.noise3(P, p["seed"] + 51, 22.0)[:, 0] * 0.035
    return arch * (1 - k) + behind * k + n


def lines(field, h, G, GR, cov, seed=0, count=COUNT, side=None, gside=None, **k):
    R, N = h.roots(cov, count, 100 + seed)
    k.setdefault("wild", 0.012)
    if callable(k.get("face_wide")):
        k["face_wide"] = k["face_wide"](R)
    return hr.fill(field, G, GR, R, h.seed + seed, side=None if side is None else side(R), gside=gside, **k), R


def make(h, style):
    """Returns (list of (name, strands, root radius, tip share), front hairline, look), where the front hairline is the
    height of the hair at the middle of the forehead."""
    p, rng, F = h.p, h.rng, h.field
    woman = p["woman"]
    front = 0.11 + p["face_half"] * (rng.uniform(0.74, 0.80) if woman else rng.uniform(0.76, 0.83)) + (0.03 if p.get("recede") else 0.0)
    temple = (0.0 if woman else rng.uniform(0.02, 0.06)) + (0.05 if p.get("recede") else 0.0)
    flip = 1.0 if rng.uniform() < 0.5 else -1.0
    out = []

    def short(length, comb, lift, thick, gravity=0.3, stiff=1.6, nape=-0.36, burn=-0.12, guides=2600, wander=0.3, side=None, face=0.0, cov=None, **k):
        """Short hair: every place its own length and combing."""
        cov = cov or h.cover(front, nape, burn, temple)
        R, N = h.roots(cov, guides)
        n = R.shape[0]
        rise = smooth(-0.02, 0.22, R[:, 2] - h.hairline(R, front, nape, burn, temple))
        G = hr.grow(F, R, N, length(R) * (0.55 + 0.45 * rise), comb, lift(R) if callable(lift) else np.full(n, lift), gravity, thick(R) * (0.35 + 0.65 * rise) * h.rng.uniform(0.35, 1.0, n),
                    steps=16, stiff=stiff, seed=h.seed, wander=wander, face=face)
        gs = side(R) if side else None
        S, _ = lines(F, h, G, R, cov, side=side, gside=gs, **k)
        out.append(("Hair", S, 0.0021, 0.35))

    def sides(R, z0=0.30, z1=0.70):
        """0 on the short sides and back .. 1 on the top."""
        r = np.abs(R[:, 0]) / h.fw
        t = smooth(z0, z1, R[:, 2]) * (1 - 0.45 * smooth(0.46, 0.68, r))
        back = smooth(0.35, 0.8, R[:, 1])
        return t * (1 - 0.55 * back * smooth(0.75, 0.35, R[:, 2]))

    down = np.array([0.0, 0.25, -1.0])
    if style == "bald":
        front = 3.0
        cov0 = h.cover(0.6, -0.42, -0.02)
        cov = lambda P: cov0(P) * smooth(0.42, 0.28, P[:, 2])
        short(lambda R: np.full(len(R), 0.03), lambda P, R, s: np.tile(down, (len(P), 1)), 0.4, lambda R: np.full(len(R), 0.008), cov=cov, clump=0.0, wild=0.004)
        return out, front
    if style == "buzz":
        short(lambda R: 0.035 + 0.035 * sides(R), lambda P, R, s: np.column_stack([P[:, 0] * 0.4, np.where(P[:, 2] > 0.6, -0.6, 0.3), np.full(len(P), -0.5)]),
              0.9, lambda R: 0.012 + 0.02 * sides(R), clump=0.1, wild=0.006, wander=0.15)
        return out, front
    if style in ("crop", "fade_crop"):
        fade = style == "fade_crop"
        def comb(P, R, s):
            return np.column_stack([R[:, 0] * 0.25 + 0.15 * flip, np.where(R[:, 2] > 0.5, -1.0, 0.25), np.where(R[:, 2] > 0.5, 0.05, -0.8)])
        short(lambda R: (0.02 if fade else 0.05) + (0.17 if fade else 0.13) * sides(R, 0.25, 0.6) * (0.8 + 0.4 * h.rng.uniform(size=len(R))), comb, 0.8,
              lambda R: 0.008 + 0.075 * sides(R, 0.25, 0.65), clump=0.55, clump_size=40, wander=0.55, wild=0.010)
        return out, front
    if style in ("side", "quiff", "slick"):
        part = -0.30 * flip * h.fw if style == "side" else None
        big = {"side": 0.125, "quiff": 0.16, "slick": 0.10}[style]
        def comb(P, R, s):
            t = sides(R)
            back = smooth(0.0, 0.5, R[:, 1])
            if style == "side":
                # swept over from the parting; the narrow side is combed back and down. No sharp seam between them.
                m = smooth(-0.16, 0.10, (R[:, 0] - part) * flip)
                top = np.column_stack([flip * m, 0.30 + 0.35 * back + 0.5 * (1 - m), -0.5 * (1 - m)])
            elif style == "quiff":
                top = np.column_stack([0.30 * flip + R[:, 0] * 0.2, np.full(len(P), 0.75), 0.75 * (1 - s) * smooth(0.2, -0.5, R[:, 1])])
            else:
                top = np.column_stack([R[:, 0] * 0.25, np.full(len(P), 1.0), np.zeros(len(P))])
            low = np.column_stack([R[:, 0] * 0.1, np.full(len(P), 0.55), np.full(len(P), -0.8)])
            # past the edge of the head the hair turns down along it (no wings)
            over = smooth(0.50, 0.78, np.abs(P[:, 0]) / h.fw)[:, None]
            top = top * (1 - over) + np.column_stack([np.zeros(len(P)), np.full(len(P), 0.45), np.full(len(P), -1.3)]) * over
            return top * t[:, None] + low * (1 - t)[:, None]
        L = {"side": 0.46, "quiff": 0.52, "slick": 0.60}[style]
        def length(R):
            t = sides(R)
            t = t * (1 - 0.6 * smooth(0.40, 0.66, np.abs(R[:, 0]) / h.fw)) if style == "quiff" else t
            if part is not None:                                    # short at the sides, or it stands out over the ears
                t = t * (1 - 0.9 * smooth(0.40, 0.66, np.abs(R[:, 0]) / h.fw)) * (0.35 + 0.65 * smooth(-0.15, 0.05, (R[:, 0] - part) * flip))
            return 0.05 + (L - 0.05) * t ** 1.3
        def thick(R):
            t = sides(R)
            f = smooth(0.1, -0.55, R[:, 1])
            if part is not None:                                    # flat at the parting and on its narrow side
                t = t * (0.30 + 0.70 * smooth(-0.10, 0.30, (R[:, 0] - part) * flip))
            return 0.010 + big * t * (0.55 + 0.45 * f)
        short(length, comb, (lambda R: 0.7 + 1.3 * sides(R) * smooth(0.1, -0.5, R[:, 1])) if style == "quiff" else 0.35 if style == "slick" else 0.45, thick, gravity=0.25, stiff=1.5,
              clump=0.85, clump_size=130, clump_pow=0.8, wander=0.14 if style != "slick" else 0.08, wild=0.007, stray=0.01, cut=(0.7, 1.0))
        return out, front
    if style in ("messy", "fluffy"):
        def comb(P, R, s):
            t = sides(R)
            w = hr.noise3(R, h.seed + 9, 3.0)
            top = np.column_stack([0.60 * flip + w[:, 0] * 0.55, -0.45 + w[:, 1] * 0.45, 0.05 - 0.5 * s + 0 * t])
            low = np.column_stack([R[:, 0] * 0.1 + w[:, 0] * 0.2, 0.35 + w[:, 1] * 0.3, np.full(len(P), -0.8)])
            return top * t[:, None] + low * (1 - t)[:, None]
        L = 0.42 if style == "messy" else 0.55
        trim = lambda R: 1 - 0.7 * smooth(0.42, 0.70, np.abs(R[:, 0]) / h.fw)      # no wings over the ears
        short(lambda R: 0.07 + (L - 0.07) * sides(R) * trim(R) * (0.75 + 0.5 * h.rng.uniform(size=len(R))), comb, lambda R: 0.45 + 0.55 * sides(R),
              lambda R: 0.012 + (0.105 if style == "messy" else 0.13) * sides(R) * trim(R), gravity=lambda s: 0.2 + 0.9 * s, stiff=1.4, clump=0.92, clump_size=130,
              clump_pow=0.7, wander=0.28, wild=0.007, stray=0.012, cut=(0.65, 1.0), wave=0.02 if style == "messy" else 0.035, waves=2.2)
        return out, front
    if style == "curly":
        t0 = 0.5 if woman else 0.25
        def comb(P, R, s):
            t = sides(R)
            w = hr.noise3(R, h.seed + 9, 2.5)
            top = np.column_stack([R[:, 0] * 0.9 + w[:, 0] * 0.6, -0.25 + w[:, 1] * 0.7, 0.3 - 0.8 * s + 0 * t])
            low = np.column_stack([R[:, 0] * 0.7 + w[:, 0] * 0.3, 0.2 + w[:, 1] * 0.3, np.full(len(P), -0.5)])
            return top * t[:, None] + low * (1 - t)[:, None]
        k = 1.0 if not woman else 0.95
        lo = 0.08 if not woman else 0.55
        short(lambda R: k * (lo + (0.28 - lo * 0.5) * sides(R)) * (0.8 + 0.4 * h.rng.uniform(size=len(R))), comb, 1.4,
              lambda R: (0.02 if not woman else 0.10) + k * 0.13 * sides(R), gravity=lambda s: 0.2 + t0 * s, stiff=1.6, clump=0.97, clump_size=130, clump_pow=0.4,
              wander=0.35, wild=0.005, stray=0.015, curl=0.042 if not woman else 0.040, turns=2.2 if not woman else 5.0, cut=(0.7, 1.0))
        return out, front

    # ---- longer hair that falls ----
    def falling(length, part, sweep, thick, face, gravity, bang=None, wave=0.0, waves=1.6, tuck=0.0, clump=0.5, layers=(0.8, 1.0), wide=0.47, nape=-0.5, behind=0.0, curl=0.0,
                turns=4.0, wander=0.10, guides=3000, burn=-0.1, under=0.0, count=COUNT):
        cov = h.cover(front, nape, burn, temple * 0.6)
        R, N = h.roots(cov, guides)
        sd = np.sign(R[:, 0] - part)
        sd[sd == 0] = 1
        L = length(R) if callable(length) else np.full(len(R), float(length))
        rank = h.rng.uniform(0.2, 1.0, len(R))
        near = np.exp(-np.abs(R[:, 0] - part) / 0.25) * smooth(0.45, 0.8, R[:, 2])
        rank = np.clip(rank * 0.6 + near * 0.6, 0.1, 1.1)
        def comb(P, R0, s):
            on = smooth(0.15, 0.45, P[:, 2])
            f = smooth(0.15, -0.5, R0[:, 1])
            a = np.column_stack([sd * sweep * smooth(0.95, 0.55, np.abs(P[:, 0]) / h.fw), 0.35 * f + 0.10 + behind * (1 - 0.0 * s) + 0 * on, np.full(len(P), -0.15)])
            b = np.column_stack([-np.sign(P[:, 0]) * under * smooth(0.6, 1.0, s) * np.ones(len(P)), np.full(len(P), behind * 0.6) + 0.9 * smooth(-0.15, 0.25, R0[:, 1]) * smooth(0.0, -0.6, P[:, 2]), np.full(len(P), -0.6)])
            v = a * on[:, None] + b * (1 - on)[:, None]
            if tuck > 0:                                            # drawn back over the temples and behind the ears
                k = tuck * smooth(0.34, 0.16, P[:, 1]) * smooth(0.62, 0.40, P[:, 2]) * smooth(-0.32, -0.12, P[:, 2])
                v = v * (1 - 0.8 * k)[:, None] + np.column_stack([np.zeros(len(P)), np.full(len(P), 2.6), np.full(len(P), -0.55)]) * k[:, None]
            return v
        lift = 0.25 + 0.6 * near
        own = lambda Q: wide * (1 + 0.16 * hr.noise3(Q, h.seed + 21, 5.0)[:, 0] + 0.10 * smooth(0.55, 0.30, Q[:, 2]))
        rank = rank * (1 - 0.45 * smooth(0.30, 0.62, np.abs(R[:, 0])))
        G = hr.grow(F, R, N, L, comb, lift, gravity, thick * rank, steps=44, stiff=1.7, face=face, seed=h.seed, face_wide=own(R), wander=wander, way=sd)
        G = hr.smooth_guides(G, R, 2, 7, sd)
        S, R2 = lines(F, h, G, R, cov, side=lambda Q: np.where(Q[:, 0] - part >= 0, 1.0, -1.0), gside=sd, clump=clump, clump_size=110, wild=0.018, stray=0.004,
                      cut=layers, wave=wave, waves=waves, curl=curl, turns=turns, count=count, face=face, face_wide=own)
        out.append(("Hair", S, 0.0021, 0.4))

    if style == "middle":       # a man's curtains
        L = rng.uniform(0.50, 0.66)
        falling(lambda R: L * (0.35 + 0.65 * smooth(-0.3, 0.5, R[:, 2])), 0.03 * flip, 0.9, 0.050, 0.9, lambda s: 0.8 + 2.4 * s, wave=0.02, waves=1.2, wide=0.50, layers=(0.7, 1.0), nape=-0.36, under=0.3)
        return out, front
    if style == "mullet":
        def length(R):
            back = smooth(0.05, 0.5, R[:, 1])
            return 0.10 + 0.32 * sides(R) + back * 0.75 * smooth(0.75, 0.0, R[:, 2]) + back * 0.25
        def comb(P, R, s):
            t = sides(R)
            top = np.column_stack([0.45 * flip + R[:, 0] * 0.5, np.full(len(P), 0.8), np.full(len(P), 0.0)])
            low = np.column_stack([R[:, 0] * 0.35, np.full(len(P), 0.30), np.full(len(P), -0.9)])
            return top * t[:, None] + low * (1 - t)[:, None]
        short(length, comb, lambda R: 0.6 + 1.0 * sides(R), lambda R: 0.02 + 0.13 * sides(R) + 0.05 * smooth(0.2, 0.6, R[:, 1]), gravity=lambda s: 0.2 + 0.8 * s, stiff=1.4,
              clump=0.6, clump_size=70, wander=0.14, wild=0.007, cut=(0.75, 1.0), wave=0.03, waves=1.5, nape=-0.55)
        return out, front
    if style in ("long", "long_side", "curtain", "wavy", "bob", "lob"):
        L = {"long": 2.35, "long_side": 2.3, "curtain": 2.2, "wavy": 2.35, "bob": 1.22, "lob": 1.60}[style] * rng.uniform(0.93, 1.05)
        part = {"long": 0.02, "curtain": 0.0, "bob": 0.02, "lob": 0.18}.get(style, 0.28) * flip * h.fw
        wave = {"wavy": 0.075, "curtain": 0.045, "long_side": 0.045, "lob": 0.035}.get(style, 0.022) * rng.uniform(0.8, 1.2)
        def length(R):
            f = smooth(-0.35, -0.6, R[:, 1]) * smooth(0.45, 0.6, R[:, 2])
            cut = {"curtain": 0.45, "long": 0.12, "wavy": 0.12}.get(style, 0.05)
            return L * (1 - cut * f) - 0.35 * smooth(0.2, -0.4, R[:, 2]) * (0.3 if style in ("bob", "lob") else 1)
        falling(length, part, 0.8, 0.042 if style != "wavy" else 0.060, 1.0, lambda s: 0.5 + 2.2 * smooth(0.0, 0.25, s), wave=wave, waves=1.25 if style == "wavy" else 0.8,
                clump=0.55 if style == "wavy" else 0.35, tuck=p.get("tuck", 0.0), wide=p["face_half"] * (0.80 + 0.20 * p.get("tuck", 0.0)), under=0.5 if style in ("bob", "lob") else 0.05, layers=(0.82, 1.0) if style in ("bob", "lob") else (0.62, 1.0), count=int(COUNT * 1.25))
        return out, front

    # ---- gathered hair: combed back over the head to a tie ----
    crown = h.V[np.argmax(h.V[:, 2] - 0.0)]
    tie = {"pony": (0.0, 0.78, 0.55), "bubble": (0.0, 0.80, 0.45), "side_pony": (0.12 * flip, 0.80, 0.02), "low_pony": (0.05 * flip, 0.80, -0.10), "bun": (0.0, 0.46, 0.93),
           "messy_bun": (0.0, 0.42, 0.95), "braids": None}[style]
    front -= 0.01
    cov = h.cover(front, -0.52, -0.02, temple * 0.6, 0.18)
    R, N = h.roots(cov, 3000)
    if style == "braids":
        ties = np.array([[-0.60, 0.42, -0.38], [0.60, 0.42, -0.38]])
        T = ties[(R[:, 0] > 0).astype(int)]
        sd = np.where(R[:, 0] > 0, 1.0, -1.0)
    else:
        T = np.tile(np.array(tie, float), (len(R), 1))
        # on the skin
        d, g = F(T[:1])
        T = T - g * (d - 0.05)[:, None]
        sd = None
    # over the head to the tie: straight lines pushed out onto the skin
    s = np.linspace(0, 1, 24)
    G = R[:, None] * (1 - s)[None, :, None] + T[:, None] * s[None, :, None]
    loose = 0.055 if style in ("messy_bun", "bubble") else 0.03
    off = loose * h.rng.uniform(0.2, 1.0, len(R))
    for _ in range(5):
        Q = G[:, 1:].reshape(-1, 3)
        d, g = F(Q)
        want = (off[:, None] * smooth(0, 0.35, s[1:])[None, :] * (1 - 0.3 * s[1:])[None, :] + 0.006).ravel()
        Q = Q + g * np.maximum(0, want - d)[:, None]
        G[:, 1:] = Q.reshape(len(R), -1, 3)
        G[:, 1:-1] = 0.25 * G[:, :-2] + 0.5 * G[:, 1:-1] + 0.25 * G[:, 2:]
    S, _ = lines(F, h, G, R, cov, side=None if sd is None else (lambda Q: np.where(Q[:, 0] > 0, 1.0, -1.0)), gside=sd, clump=0.08, clump_size=60, wild=0.007, stray=0.02, cut=(0.96, 1.0))
    out.append(("Hair", S, 0.0021, 0.8))
    # wisps loose at the temples and the forehead
    wc = h.cover(front - 0.02, -0.5, -0.02, temple)
    WR, WN = h.roots(lambda P: wc(P) * (1 - smooth(0.02, 0.12, P[:, 2] - h.hairline(P, front, -0.5, -0.02, temple))) * (P[:, 1] < 0.0), 130, 7)
    WG = hr.grow(F, WR, WN, h.rng.uniform(0.08, 0.34, len(WR)), lambda P, R, s: np.column_stack([np.sign(R[:, 0]) * 0.7, np.full(len(P), 0.3), np.full(len(P), -0.2 - 1.2 * s)]), 0.5, 1.4,
                 np.full(len(WR), 0.02), steps=12, seed=h.seed, wander=0.5)
    out.append(("Wisps", WG, 0.0017, 0.3))
    t = T[0]
    shoulder = lambda x: 0.0
    if style in ("side_pony", "low_pony", "bubble"):
        # forward over the shoulder
        sx = flip if tie[0] == 0 else np.sign(tie[0])
        path = [t, t + (0.06 * sx, 0.12, -0.05), (0.42 * sx, 0.72, -0.55), (0.66 * sx, 0.30, -0.92), (0.66 * sx, -0.18, -1.12), (0.60 * sx, -0.42, -1.45), (0.56 * sx, -0.50, -1.85)]
        path = settle(F, path, 0.13)
        if style == "bubble":
            ext = hr.tail(t, path, 0.15, 9000, h.seed + 3, n=70, tip=0.7)
            q = np.linspace(0, 1, 70)
            pinch = 1 - 0.55 * sum(np.exp(-((q - c) / 0.025) ** 2) for c in (0.0, 0.25, 0.48, 0.7, 0.9))
            c = ext.mean(0)
            ext = c[None] + (ext - c[None]) * pinch[None, :, None]
        else:
            ext = hr.tail(t, path, 0.15, 9000, h.seed + 3, n=60, wave=0.03 if rng.uniform() < 0.6 else 0.0, waves=1.4, tip=0.4)
        out.append(("Tail", ext, 0.0022, 0.4))
    elif style == "pony":
        sx = flip
        path = [t, t + (0.05 * sx, 0.18, 0.10), t + (0.18 * sx, 0.30, -0.15), (0.50 * sx, 0.95, -0.25), (0.66 * sx, 0.70, -0.75), (0.70 * sx, 0.45, -1.25)]
        out.append(("Tail", hr.tail(t, path, 0.15, 9000, h.seed + 3, n=60, wave=0.05, waves=1.5, tip=0.4), 0.0022, 0.4))
    elif style in ("bun", "messy_bun"):
        c = t + np.array([0.0, 0.05, 0.12])
        rad = 0.17 if style == "bun" else 0.20
        m = 9000
        a0 = h.rng.uniform(0, 6.283, m)
        tilt = h.rng.normal(0, 0.25 if style == "bun" else 0.6, (m, 2))
        w = np.linspace(0, 1, 40)
        r0 = np.sqrt(h.rng.uniform(0.15, 1, m))
        ang = a0[:, None] + w[None, :] * 5.0
        ring = rad * (0.62 + 0.38 * r0)[:, None]
        h0 = h.rng.uniform(-1, 1, m) * np.sqrt(1 - (r0 * 0.8) ** 2)
        P = np.stack([np.cos(ang) * ring, np.sin(ang) * ring, h0[:, None] * rad * 0.62 + (np.cos(ang) * tilt[:, :1] + np.sin(ang) * tilt[:, 1:]) * rad * 0.5], -1)
        # leaning back a little, so it is seen from the front
        lean = 0.5
        y, z = P[..., 1] * math.cos(lean) + P[..., 2] * math.sin(lean), -P[..., 1] * math.sin(lean) + P[..., 2] * math.cos(lean)
        P[..., 1], P[..., 2] = y, z
        P = P + c + h.rng.normal(size=(m, 1, 3)) * 0.012 + hr.noise3((P * 6).reshape(-1, 3), h.seed, 1.0).reshape(P.shape) * (0.008 if style == "bun" else 0.03)
        out.append(("Bun", P, 0.0022, 0.6))
    elif style == "braids":
        for k, sx in ((0, -1.0), (1, 1.0)):
            q = ties[k]
            path = settle(F, [q, q + (0.05 * sx, -0.10, -0.18), (0.66 * sx, 0.10, -0.88), (0.62 * sx, -0.22, -1.12), (0.56 * sx, -0.42, -1.45), (0.52 * sx, -0.48, -1.72)], 0.085)
            out.append(("Braid%d" % k, hr.braid(path, 0.105, 8000, h.seed + 20 + k), 0.0022, 0.6))
    return out, front


def beard(h, kind):
    """The hairs of a beard or a moustache."""
    p, V = h.p, h.V
    mid = V[(np.abs(V[:, 0]) < 0.08) & (V[:, 1] < 0.3) & (V[:, 2] < p["mouth_z"] - 0.12) & (V[:, 2] > -1.4)]
    zs = np.arange(p["mouth_z"] - 0.15, -1.3, -0.02)                # down the middle of the chin until it turns in to the neck
    prof = np.array([mid[np.abs(mid[:, 2] - z) < 0.05][:, 1].min(initial=9.0) for z in zs])
    tip = prof[:8].min()
    under = np.nonzero(prof > tip + 0.16)[0]
    chin = zs[under[0]] if len(under) else p["chin_z"]
    m = p["mouth_z"]

    def cover(P):
        x = np.abs(P[:, 0])
        n = hr.noise3(P, h.seed + 70, 9.0)[:, 0] * 0.05
        lip = smooth(0.25, 0.17, x) * smooth(m + 0.015, m + 0.05, P[:, 2]) * smooth(m + 0.17, m + 0.10, P[:, 2] + 0.25 * x)
        if kind == "moustache":
            return lip * (P[:, 1] < 0.0)
        top = m + 0.02 + 0.30 * smooth(0.18, 0.62, x) + n
        cheek = smooth(0.0, 0.26, top - P[:, 2]) * smooth(0.06, -0.08, P[:, 1] + 0.5 * np.maximum(0, m + 0.05 - P[:, 2]) * -1.0)
        neck = smooth(-0.14, 0.10, P[:, 2] - (chin + 0.30 * smooth(0.15, 0.5, x) + n))
        bare = smooth(0.24, 0.19, x) * smooth(m - 0.17, m - 0.12, P[:, 2]) * smooth(m + 0.06, m + 0.02, P[:, 2])
        soul = smooth(0.05, 0.03, x) * smooth(m - 0.08, m - 0.12, P[:, 2])
        return np.clip(np.maximum(cheek * neck * (1 - bare * (1 - soul)), lip * 0.9), 0, 1) * (P[:, 1] < 0.45)

    z = V[h.F][:, :, 2]
    R, N = hr.roots_on(V, h.F[(z.max(1) < 0.3) & (z.min(1) > -1.5)], cover, 5000 if kind == "moustache" else 17000, h.seed + 71)
    c = cover(R)
    long = {"full": 0.095, "short": 0.045, "moustache": 0.075}.get(kind, 0.055)
    L = long * (0.35 + 0.65 * c) * h.rng.uniform(0.6, 1.15, len(R))
    lip = (np.abs(R[:, 0]) < 0.25) & (R[:, 2] > m)

    def comb(P, R0, s):
        return np.where(lip[:, None], np.column_stack([np.sign(R0[:, 0]) * 0.9, np.full(len(R0), 0.1), np.full(len(R0), -0.6)]),
                        np.column_stack([-R0[:, 0] * 0.25, np.full(len(R0), -0.1), np.full(len(R0), -1.0)]))
    return hr.grow(h.field, R, N, L, comb, 0.55, 0.3, h.rng.uniform(0.004, 0.022, len(R)) * (2.0 if kind == "full" else 1.0), steps=8, stiff=1.5, seed=h.seed, wander=0.45)


def settle(field, path, gap):
    """A path laid on the body: resampled, and pushed out of the skin."""
    P = np.asarray([np.asarray(q, float) for q in path])
    seg = np.concatenate([[0], np.linalg.norm(np.diff(P, axis=0), axis=1).cumsum()])
    s = np.linspace(0, seg[-1], 40)
    P = np.stack([np.interp(s, seg, P[:, k]) for k in range(3)], 1)
    for _ in range(12):
        d, g = field(P[1:])
        P[1:] = P[1:] + g * np.maximum(0, gap * smooth(0, 0.2, np.linspace(0, 1, 39)) - d)[:, None]
        P[1:-1] = 0.25 * P[:-2] + 0.5 * P[1:-1] + 0.25 * P[2:]
    return P
