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
                    if self.ear.find_nearest(Vector(P[i]), 0.045 if self.p["woman"] else 0.08)[0] is not None:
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
    n = hr.noise3(P, p["seed"] + 50, 6.0)[:, 0] * 0.03 + hr.noise3(P, p["seed"] + 51, 22.0)[:, 0] * 0.035 * p.get("edge", 0.8)
    return arch * (1 - k) + behind * k + n


def lines(field, h, G, GR, cov, seed=0, count=COUNT, side=None, gside=None, **k):
    R, N = h.roots(cov, count, 100 + seed)
    k.setdefault("wild", 0.012)
    for n in ("clump", "face_wide"):
        if callable(k.get(n)):
            k[n] = k[n](R)
    if k.get("vary"):
        a = k["vary"].get("amount")
        k["vary"] = {**k["vary"], "amount": a(R) if callable(a) else a}
    S, shade = hr.fill(field, G, GR, R, h.seed + seed, side=None if side is None else side(R), gside=gside, **k)
    return S, shade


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
        S, shade = lines(F, h, G, R, cov, side=side, gside=gs, **k)
        out.append(("Hair", S, 0.0021, 0.35, shade))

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

    # ---- a man's haircut: clipped sides that fade out towards the ears, and longer locks on top ----
    def on_top(R):
        """0 the clipped sides and back .. 1 the long top."""
        r = np.abs(R[:, 0]) / h.fw
        t = smooth(0.44, 0.70, R[:, 2]) * (1 - 0.6 * smooth(0.50, 0.68, r))
        t = np.maximum(t, smooth(0.50, 0.34, r) * smooth(0.42, 0.55, R[:, 2]) * (R[:, 1] < 0))
        return t * (1 - 0.5 * smooth(0.35, 0.75, R[:, 1]) * smooth(0.95, 0.55, R[:, 2]))

    def haircut(top, comb, vol, sidelen=(0.022, 0.11), lift=0.8, gravity=0.25, stiff=1.5, locks=110, clump=0.78, vary=None, edge=0.55, wander=0.12, back=0.0, amount=None, **k):
        """top(R) the length up there, comb(P, R, s, t) its way, vol(R) how high it lies."""
        cov = h.cover(front, nape=-0.20 - back, burn=-0.14, temple=temple, soft=0.10)
        R, N = h.roots(cov, 3600)
        t = on_top(R)
        a = smooth(-0.22, 0.50, R[:, 2])
        clip = sidelen[0] + (sidelen[1] - sidelen[0]) * a
        rise = smooth(-0.02, 0.16, R[:, 2] - h.hairline(R, front, -0.20, -0.14, temple))
        r = np.abs(R[:, 0]) / h.fw
        trim = 1 - 0.55 * smooth(0.30, 0.60, r)                     # shorter towards the sides, or it hangs out over them like a mushroom
        L = clip * (1 - t) + top(R) * trim * t * (edge + (1 - edge) * rise)
        def way(P, R0, s):
            low = np.column_stack([R[:, 0] * 0.1, np.full(len(P), 0.45), np.full(len(P), -0.9)])
            over = (smooth(0.46, 0.68, np.abs(P[:, 0]) / h.fw) * smooth(0.1, 0.5, s) if s else np.zeros(len(P)))[:, None]
            up = comb(P, R, s, t)
            up = up * (1 - over) + np.column_stack([np.zeros(len(P)), np.full(len(P), 0.5), np.full(len(P), -1.0)]) * over
            return up * t[:, None] + low * (1 - t)[:, None]
        li = lift(R) if callable(lift) else np.full(len(R), lift)
        G = hr.grow(F, R, N, L, way, 0.12 * (1 - t) + li * t, gravity, (0.005 + 0.013 * a) * (1 - t) + 0.85 * vol(R) * (0.4 + 0.6 * trim) * t * (0.4 + 0.6 * rise) * h.rng.uniform(0.45, 1.0, len(R)),
                    steps=20, stiff=stiff, seed=h.seed, wander=0.05)
        G = hr.smooth_guides(G, R, 1, 5)
        S, shade = lines(F, h, G, R, cov, clump=lambda Q: clump * on_top(Q), clump_size=locks, vary={**(vary or {}), "amount": amount or on_top}, count=int(COUNT * 1.15),
                         **{"clump_pow": 0.9, "wild": 0.0035, "stray": 0.006, "cut": (0.68, 1.0), **k})
        shade = shade * (1 + 0.9 * (1 - on_top(S[:, 0])))           # clipped hair is the dark part near the roots
        out.append(("Hair", S, 0.0020, 0.30, shade))
        return out, front

    cols = lambda P, *v: np.column_stack([np.broadcast_to(np.asarray(q, float), len(P)) for q in v])
    fore = lambda R: smooth(0.15, -0.55, R[:, 1])                    # 1 at the forehead .. 0 behind the crown
    if style in ("crop", "fade_crop"):                               # short and choppy, brought forward to a rough fringe
        L = rng.uniform(0.26, 0.34)
        return haircut(lambda R: L * (0.85 + 0.25 * fore(R)), lambda P, R, s, t: cols(P, 0.35 * flip + R[:, 0] * 0.35, -0.95, 0.10 - 0.35 * s),
                       lambda R: np.full(len(R), 0.085), sidelen=(0.010, 0.050) if style == "fade_crop" else (0.02, 0.08), lift=1.1, stiff=1.6, locks=75, clump=0.82,
                       vary=dict(yaw=0.40, rise=0.045, size=(0.7, 1.2), bend=0.03), edge=0.75, wild=0.005)
    if style == "buzz":                                              # clipped short all over, down to the skin round the ears
        return haircut(lambda R: np.full(len(R), 0.11), lambda P, R, s, t: cols(P, 0.15 * flip + R[:, 0] * 0.3, -0.9, -0.15), lambda R: np.full(len(R), 0.022),
                       sidelen=(0.010, 0.045), lift=0.45, stiff=1.4, locks=45, clump=0.50, vary=dict(yaw=0.22, rise=0.008, size=(0.75, 1.15)), edge=0.6, wild=0.003)
    if style == "side":                                              # a side parting, swept over with body at the front
        part = -0.34 * flip * h.fw
        L = rng.uniform(0.50, 0.62)
        def comb(P, R, s, t):
            m = smooth(-0.05, 0.05, (R[:, 0] - part) * flip)
            return cols(P, flip * (0.95 * m - 0.45 * (1 - m)), 0.10 + 0.55 * smooth(0.1, -0.6, R[:, 1]) * (0.3 + s) + 0.6 * (1 - m), 0.55 * (1 - 1.6 * s) * fore(R) * m)
        return haircut(lambda R: L * (0.55 + 0.45 * fore(R)) * (0.35 + 0.65 * smooth(-0.08, 0.10, (R[:, 0] - part) * flip)), comb,
                       lambda R: 0.05 + 0.13 * fore(R) * smooth(-0.05, 0.30, (R[:, 0] - part) * flip), lift=lambda R: 0.6 + 0.9 * fore(R), stiff=1.7, locks=150,
                       clump=0.72, vary=dict(yaw=0.16, rise=0.045, size=(0.85, 1.1), bend=0.03), sidelen=(0.02, 0.09), edge=0.7)
    if style in ("quiff", "slick"):                                  # up and back from the forehead
        q = style == "quiff"
        L = rng.uniform(0.50, 0.60) if q else rng.uniform(0.62, 0.74)
        return haircut(lambda R: L * (0.60 + 0.40 * fore(R)), lambda P, R, s, t: cols(P, (0.32 * flip if q else 0.10 * flip) + R[:, 0] * 0.30, 0.55 + 0.6 * s, (1.1 if q else 0.55) * (1 - 1.3 * s) * fore(R)),
                       lambda R: (0.05 + 0.17 * fore(R)) if q else (0.045 + 0.085 * fore(R)), lift=lambda R: 0.5 + (2.2 if q else 1.1) * fore(R), stiff=2.0, locks=130, clump=0.80,
                       vary=dict(yaw=0.20 if q else 0.12, rise=0.06 if q else 0.035, size=(0.78, 1.15), bend=0.045), sidelen=(0.012, 0.065) if q else (0.02, 0.09), edge=0.85)
    if style in ("messy", "fluffy"):                                 # tousled: every lock its own way
        L = rng.uniform(0.44, 0.54)
        def comb(P, R, s, t):
            w = hr.noise3(R, h.seed + 9, 2.2)
            return cols(P, 0.55 * flip + w[:, 0] * 0.6 + R[:, 0] * 0.4, -0.45 + w[:, 1] * 0.5, 0.45 - 1.1 * s)
        return haircut(lambda R: L * (0.85 + 0.15 * fore(R)), comb, lambda R: np.full(len(R), 0.13), lift=1.5, gravity=lambda s: 0.2 + 0.6 * s, stiff=1.6, locks=120, clump=0.80, blend=0.016, cut=(0.60, 1.0),
                       vary=dict(yaw=0.36, rise=0.065, size=(0.65, 1.15), bend=0.05), sidelen=(0.025, 0.10), edge=0.8)
    if style == "curly":                                             # real curls on top, short round the ears
        L = 0.62 if woman else rng.uniform(0.46, 0.54)
        def comb(P, R, s, t):
            w = hr.noise3(R, h.seed + 9, 2.5)
            return cols(P, R[:, 0] * 0.9 + w[:, 0] * 0.6, -0.30 + w[:, 1] * 0.6, 0.6 - 1.4 * s)
        return haircut(lambda R: np.full(len(R), L), comb, lambda R: np.full(len(R), 0.15), lift=1.6, gravity=lambda s: 0.2 + 0.5 * s, stiff=1.6, locks=150, clump=0.94, clump_pow=0.35,
                       vary=dict(yaw=0.5, rise=0.10, size=(0.7, 1.15), bend=0.02), sidelen=(0.04, 0.22), amount=lambda Q: np.maximum(on_top(Q), 0.55 * smooth(-0.05, 0.35, Q[:, 2])), edge=0.9, curl=0.050, turns=1.7, wild=0.006, stray=0.02)
    if style == "mullet":                                            # short round the ears, long in the neck
        L = rng.uniform(0.52, 0.62)
        neck = lambda R: smooth(0.10, 0.45, R[:, 1]) * smooth(0.55, 0.10, R[:, 2])
        def comb(P, R, s, t):
            w = hr.noise3(R, h.seed + 9, 2.2)
            return cols(P, 0.80 * flip + w[:, 0] * 0.3, 0.15 + w[:, 1] * 0.3 + 0.4 * smooth(0.1, -0.6, R[:, 1]) * s, (0.75 - 1.5 * s) * (0.4 + 0.6 * fore(R)))
        haircut(lambda R: np.full(len(R), L), comb, lambda R: np.full(len(R), 0.11), lift=1.3, gravity=lambda s: 0.2 + 0.6 * s, stiff=1.6, locks=120, clump=0.80, blend=0.016, cut=(0.60, 1.0),
                vary=dict(yaw=0.28, rise=0.055, size=(0.7, 1.15), bend=0.05), sidelen=(0.02, 0.10), edge=0.8)
        cov = lambda P: h.cover(front, -0.55, -0.1)(P) * smooth(0.05, 0.30, P[:, 1]) * smooth(0.62, 0.35, P[:, 2])
        R, N = h.roots(cov, 1200, 7)
        G = hr.grow(F, R, N, 0.55 + 0.45 * smooth(0.5, -0.2, R[:, 2]), lambda P, R0, s: cols(P, R[:, 0] * 0.45, 0.35 - 0.5 * s, -1.0), 0.5, 0.8, h.rng.uniform(0.02, 0.07, len(R)), steps=24, stiff=1.6, seed=h.seed + 3, wander=0.1)
        S, shade = lines(F, h, G, R, cov, seed=8, count=16000, clump=0.7, clump_size=110, vary=dict(yaw=0.2, rise=0.03, size=(0.7, 1.1), bend=0.05), wave=0.03, waves=1.4, cut=(0.65, 1.0))
        out.append(("Neck", S, 0.0020, 0.30, shade))
        return out, front

    # ---- longer hair that falls ----
    def falling(length, part, sweep, thick, face, gravity, bang=None, wave=0.0, waves=1.6, tuck=0.0, clump=0.5, layers=(0.8, 1.0), wide=0.47, nape=-0.5, behind=0.0, curl=0.0,
                turns=4.0, wander=0.10, guides=3000, burn=-0.1, under=0.0, count=COUNT, roll=None):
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
        lift = 0.35 + 1.0 * near
        own = lambda Q: wide * (1 + 0.16 * hr.noise3(Q, h.seed + 21, 5.0)[:, 0] + 0.10 * smooth(0.55, 0.30, Q[:, 2]))
        rank = rank * (1 - 0.45 * smooth(0.30, 0.62, np.abs(R[:, 0])))
        G = hr.grow(F, R, N, L, comb, lift, gravity, thick * rank, steps=44, stiff=1.7, face=face, seed=h.seed, face_wide=own(R), wander=wander, way=sd)
        G = hr.smooth_guides(G, R, 2, 7, sd)
        S, shade = lines(F, h, G, R, cov, side=lambda Q: np.where(Q[:, 0] - part >= 0, 1.0, -1.0), gside=sd, clump=clump, clump_size=150, wild=0.016, stray=0.006, vary=dict(yaw=0.05, rise=0.035, size=(0.86, 1.03), bend=0.03),
                      cut=layers, wave=wave, waves=waves, curl=curl, turns=turns, count=count, face=face, face_wide=own, roll=roll)
        out.append(("Hair", S, 0.0021, 0.4, shade))

    if style == "middle":       # a man's curtains
        L = rng.uniform(0.50, 0.66)
        falling(lambda R: L * (0.35 + 0.65 * smooth(-0.3, 0.5, R[:, 2])), 0.03 * flip, 0.9, 0.050, 0.9, lambda s: 0.8 + 2.4 * s, wave=0.02, waves=1.2, wide=0.50, layers=(0.7, 1.0), nape=-0.36, under=0.3)
        return out, front
    if style in ("long", "long_side", "curtain", "wavy", "bob", "lob"):
        L = {"long": 2.75, "long_side": 2.65, "curtain": 2.55, "wavy": 2.75, "bob": 1.30, "lob": 1.75}[style] * rng.uniform(0.92, 1.05)
        part = {"long": 0.02, "curtain": 0.0, "bob": 0.10, "lob": 0.18}.get(style, 0.28) * flip * h.fw
        # soft waves that start below the eyes: big in wavy hair, hardly there in sleek
        roll = {"wavy": (0.105, 0.95, 0.10, 0.45), "curtain": (0.075, 1.15, 0.0, 0.40), "long_side": (0.070, 1.25, -0.05, 0.40), "lob": (0.055, 0.85, 0.05, 0.45),
                "bob": (0.030, 1.10, 0.0, 0.35)}.get(style, (0.030, 1.40, -0.1, 0.35))
        def length(R):
            f = smooth(-0.30, -0.6, R[:, 1]) * smooth(0.45, 0.6, R[:, 2])
            cut = {"curtain": 0.42, "long": 0.15, "wavy": 0.25, "long_side": 0.22}.get(style, 0.05)      # layers round the face
            return L * (1 - cut * f * h.rng.uniform(0.6, 1.0, len(R))) - 0.35 * smooth(0.2, -0.4, R[:, 2]) * (0.3 if style in ("bob", "lob") else 1)
        falling(length, part, 0.8, {"wavy": 0.13, "long": 0.075}.get(style, 0.10), 1.0, lambda s: 0.5 + 2.2 * smooth(0.0, 0.25, s), roll=roll,
                clump=0.62 if style == "wavy" else 0.45, tuck=0.0, wide=p["face_half"] * 0.90, under=0.55 if style in ("bob", "lob") else 0.10,
                layers=(0.84, 1.0), wander=0.06, count=int(COUNT * 1.35))
        return out, front

    # ---- gathered hair: combed back over the head to a tie ----
    crown = h.V[np.argmax(h.V[:, 2] - 0.0)]
    tie = {"pony": (0.0, 0.78, 0.55), "bubble": (0.0, 0.80, 0.45), "side_pony": (0.12 * flip, 0.80, 0.02), "low_pony": (0.05 * flip, 0.80, -0.10), "bun": (0.0, 0.46, 0.93),
           "messy_bun": (0.0, 0.42, 0.95), "braids": None}[style]
    front += 0.03
    p["edge"] = 0.15                                                # drawn back tight the edge is even, only thin
    cov = h.cover(front, -0.52, -0.02, temple * 0.6, 0.30)
    R, N = h.roots(cov, 3000)
    part = 0.0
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
    # (from the forehead it goes up over the crown, or it would hang down as a fringe)
    C = (R + T) / 2
    C[:, 0] = R[:, 0] * 0.85 + T[:, 0] * 0.15
    C[:, 2] += (h.top + 0.25 - C[:, 2]) * smooth(0.25, 0.60, R[:, 2]) * smooth(0.5, -0.1, R[:, 1]) * smooth(0.75, 0.35, T[:, 2])
    if style in ("bubble", "side_pony", "low_pony"):                # a low tail: parted, and drawn over the temples to the back
        part = 0.10 * flip * h.fw
        sd = np.where(R[:, 0] >= part, 1.0, -1.0)
        f = smooth(0.30, -0.45, R[:, 1]) * smooth(0.20, 0.45, R[:, 2])
        C[:, 0] = C[:, 0] * (1 - f) + sd * (0.62 + 0.35 * np.abs(R[:, 0])) * h.fw * f
        C[:, 1] = C[:, 1] * (1 - f) + (R[:, 1] * 0.75 + 0.02) * f
        C[:, 2] = C[:, 2] * (1 - f) + (R[:, 2] * 0.80 + 0.12) * f
    G = R[:, None] * ((1 - s) ** 2)[None, :, None] + C[:, None] * (2 * s * (1 - s))[None, :, None] + T[:, None] * (s ** 2)[None, :, None]
    loose = 0.055 if style in ("bun", "pony") else 0.085
    # soft strands side by side, and a little height over the crown
    off = loose * (0.35 + 0.65 * smooth(-0.6, 0.6, hr.noise3(R, h.seed + 31, 4.5)[:, 0])) * (0.55 + 0.8 * smooth(0.55, 0.95, R[:, 2])) * h.rng.uniform(0.5, 1.0, len(R))
    for _ in range(5):
        Q = G[:, 1:].reshape(-1, 3)
        d, g = F(Q)
        want = (off[:, None] * smooth(0, 0.35, s[1:])[None, :] * (1 - 0.3 * s[1:])[None, :] + 0.006).ravel()
        Q = Q + g * np.maximum(0, want - d)[:, None]
        G[:, 1:] = Q.reshape(len(R), -1, 3)
        G[:, 1:-1] = 0.25 * G[:, :-2] + 0.5 * G[:, 1:-1] + 0.25 * G[:, 2:]
    S, shade = lines(F, h, G, R, cov, side=None if sd is None else (lambda Q: np.where(Q[:, 0] >= part, 1.0, -1.0)), gside=sd, clump=0.35, clump_size=170, wild=0.009, stray=0.03, cut=(0.96, 1.0))
    out.append(("Hair", S, 0.0021, 0.8))
    # the fine short hairs that make a real hairline soft
    edge = lambda P: smooth(-0.06, 0.02, P[:, 2] - h.hairline(P, front, -0.52, -0.02, temple * 0.6)) * smooth(0.09, 0.03, P[:, 2] - h.hairline(P, front, -0.52, -0.02, temple * 0.6)) * (P[:, 1] < 0.1)
    S, shade = lines(F, h, G, R, edge, seed=14, count=2600, side=None if sd is None else (lambda Q: np.where(Q[:, 0] >= part, 1.0, -1.0)), gside=sd, clump=0.1, clump_size=60, wild=0.010, cut=(0.10, 0.5))
    out.append(("Baby", S, 0.0010, 0.25, shade * 0.75))
    # wisps loose at the temples and the forehead
    wc = h.cover(front - 0.02, -0.5, -0.02, temple)
    WR, WN = h.roots(lambda P: wc(P) * (1 - smooth(0.02, 0.12, P[:, 2] - h.hairline(P, front, -0.5, -0.02, temple))) * (P[:, 1] < 0.0), 130, 7)
    WG = hr.grow(F, WR, WN, h.rng.uniform(0.06, 0.20, len(WR)), lambda P, R, s: np.column_stack([np.sign(R[:, 0]) * 0.7, np.full(len(P), 0.3), np.full(len(P), -0.2 - 1.2 * s)]), 0.5, 1.4,
                 np.full(len(WR), 0.02), steps=12, seed=h.seed, wander=0.5)
    out.append(("Wisps", WG, 0.0011, 0.3, np.full(len(WG), 0.5)))
    # and a strand on each side that has slipped out and frames the face
    fc = lambda P: wc(P) * smooth(0.10, 0.04, np.abs(np.abs(P[:, 0]) / p["face_half"] - 0.76)) * smooth(0.30, 0.14, np.abs(P[:, 2] - 0.36)) * (P[:, 1] < 0.0)
    SR, SN = h.roots(fc, 160, 9)
    if len(SR) > 20 and style not in ("bun", "pony"):
        long = h.rng.uniform(0.75, 1.15) * np.where(SR[:, 0] < 0, 1.0, h.rng.uniform(0.6, 1.0))
        SG = hr.grow(F, SR, SN, long * h.rng.uniform(0.8, 1.0, len(SR)), lambda P, R, s: np.column_stack([np.sign(R[:, 0]) * (0.55 - 0.9 * s), np.full(len(P), -0.35 + 0.3 * s), np.full(len(P), -0.9)]), 0.7, 1.2,
                     h.rng.uniform(0.02, 0.06, len(SR)), steps=30, seed=h.seed + 4, wander=0.08, face=1.0, face_wide=p["face_half"] * 0.84)
        S, shade = lines(F, h, SG, SR, fc, seed=12, count=1100, clump=0.72, clump_size=360, wild=0.008, roll=(0.045, 0.75, 0.3, 0.3), cut=(0.84, 1.0), face=1.0, face_wide=p["face_half"] * 0.82)
        out.append(("Strands", S, 0.0020, 0.3, shade))
    t = T[0]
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
        return np.where(lip[:, None], np.column_stack([np.tanh(R0[:, 0] / 0.05) * 0.8, np.full(len(R0), 0.1), np.full(len(R0), -0.6)]),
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
