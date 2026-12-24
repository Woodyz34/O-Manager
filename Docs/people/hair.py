"""Real hair for the portraits: tens of thousands of single hairs, grown all at once with numpy.

A few thousand guide hairs grow from the scalp in small steps: each step follows the style's combing, bends under
gravity and is kept outside the head, neck and shoulders by a distance field. Every real hair then follows its three
nearest guides, gathers a little into locks, and gets its own small waywardness.

Our space: x to the picture's right, -y towards the viewer, z up; the eyes at z = 0.11, a head about 1.4 wide.
"""
import math

import numpy as np
from scipy.spatial import cKDTree


def smooth(a, b, v):
    t = np.clip((np.asarray(v, float) - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def norm(v):
    return v / (np.linalg.norm(v, axis=-1, keepdims=True) + 1e-9)


def noise3(P, seed=0, freq=1.0):
    """Cheap smooth noise -1..1 (three of them side by side), from a few turned sines."""
    rng = np.random.default_rng(seed)
    out = np.zeros(P.shape)
    for k in range(4):
        A = rng.normal(size=(3, 3)) * freq * (1.0 + 0.6 * k)
        out += np.sin(P @ A + rng.uniform(0, 6.3, 3)) / (1 + k * 0.7)
    return out / 2.2


class Field:
    """Distance to the skin (negative inside) on a grid."""

    def __init__(self, V, F, lo=(-1.5, -1.25, -2.3), hi=(1.5, 1.35, 1.4), h=0.03):
        A, B, C = V[F[:, 0]], V[F[:, 1]], V[F[:, 2]]
        rng = np.random.default_rng(1)
        N = np.cross(B - A, C - A)
        area = np.linalg.norm(N, axis=1) / 2
        cnt = np.maximum(3, (area / 0.0004).astype(int))
        i = np.repeat(np.arange(len(F)), cnt)
        r1, r2 = rng.uniform(size=(2, len(i)))
        s = np.sqrt(r1)
        P = A[i] * (1 - s)[:, None] + B[i] * (s * (1 - r2))[:, None] + C[i] * (s * r2)[:, None]
        n = norm(N)[i]
        self.lo, self.h = np.array(lo), h
        ax = [np.arange(lo[k], hi[k], h) for k in range(3)]
        self.shape = tuple(len(a) for a in ax)
        G = np.stack(np.meshgrid(*ax, indexing="ij"), -1).reshape(-1, 3)
        d, j = cKDTree(P).query(G, k=4, workers=-1)
        side = np.einsum("nkj,nkj->nk", G[:, None] - P[j], n[j])
        w = 1 / (d + 1e-4)
        sign = np.sign((side * w).sum(1))
        self.d = (d[:, 0] * sign).reshape(self.shape)

    def __call__(self, P):
        """Distance and outward direction at the points."""
        q = (P - self.lo) / self.h
        i = np.clip(np.floor(q).astype(int), 0, np.array(self.shape) - 2)
        f = np.clip(q - i, 0, 1)
        c = [self.d[i[:, 0] + a, i[:, 1] + b, i[:, 2] + e] for a in (0, 1) for b in (0, 1) for e in (0, 1)]
        x, y, z = f.T
        c00, c01 = c[0] * (1 - z) + c[1] * z, c[2] * (1 - z) + c[3] * z
        c10, c11 = c[4] * (1 - z) + c[5] * z, c[6] * (1 - z) + c[7] * z
        d0, d1 = c00 * (1 - y) + c01 * y, c10 * (1 - y) + c11 * y
        d = d0 * (1 - x) + d1 * x
        gx = (d1 - d0)
        gy = (c01 - c00) * (1 - x) + (c11 - c10) * x
        gz = ((c[1] - c[0]) * (1 - y) + (c[3] - c[2]) * y) * (1 - x) + ((c[5] - c[4]) * (1 - y) + (c[7] - c[6]) * y) * x
        return d, norm(np.stack([gx, gy, gz], 1))


def face_out(P, amount, wide=0.47, side=None):
    """Keeps hanging hair out of the face: a soft invisible egg in front of it. side: which way each point gives way
    (a hair never jumps across the face)."""
    wide = np.broadcast_to(wide, len(P))                            # (one number, or each hair's own: no edge like a curtain's)
    q = (P - np.array([0.0, -0.80, -0.22])) / np.column_stack([wide, np.full(len(P), 0.62), np.full(len(P), 0.80)])
    l = np.linalg.norm(q, axis=1)
    m = l < 1
    if m.any():
        side = np.where(P[m, 0] < 0, -1.0, 1.0) if side is None else side[m]
        need = np.sqrt(np.clip(1 - q[m, 1] ** 2 - q[m, 2] ** 2, 0, 1)) * wide[m] - P[m, 0] * side
        P[m, 0] += side * np.maximum(0, need) * amount
    return P


def roots_on(V, F, cover, count, seed):
    """Even random places on the skin where cover(points) says hair grows, with their normals."""
    rng = np.random.default_rng(seed)
    A, B, C = V[F[:, 0]], V[F[:, 1]], V[F[:, 2]]
    N = np.cross(B - A, C - A)
    area = np.linalg.norm(N, axis=1)
    mid = (A + B + C) / 3
    ok = cover(mid) > -0.5
    area = area * ok
    out_p, out_n = [], []
    got = 0
    for _ in range(12):
        i = rng.choice(len(F), size=count * 2, p=area / area.sum())
        r1, r2 = rng.uniform(size=(2, len(i)))
        s = np.sqrt(r1)
        P = A[i] * (1 - s)[:, None] + B[i] * (s * (1 - r2))[:, None] + C[i] * (s * r2)[:, None]
        keep = rng.uniform(size=len(i)) < np.clip(cover(P), 0, 1)
        out_p.append(P[keep]); out_n.append(norm(N[i[keep]]))
        got += keep.sum()
        if got >= count:
            break
    return np.concatenate(out_p)[:count], np.concatenate(out_n)[:count]


def grow(field, R, N, length, comb, lift, gravity, thick, steps=36, stiff=2.2, face=0.0, seed=0, face_wide=0.47, wander=0.12, way=None):
    """Guide hairs (count, steps, 3). comb(P, R, s) is the way the comb drags the hair at P; lift how steeply it
    leaves the scalp; gravity(s) the pull down; thick how far the hair lies off the skin (one number a hair)."""
    P = R.copy()
    way = np.where(R[:, 0] < 0, -1.0, 1.0) if way is None else way
    out = [P.copy()]
    L = np.asarray(length, float).reshape(-1, 1)
    v = norm(N * np.asarray(lift).reshape(-1, 1) + norm(comb(P, R, 0.0)))
    wob = noise3(R, seed, 2.2) * wander
    for i in range(1, steps):
        s = i / (steps - 1)
        g = np.asarray(gravity(s) if callable(gravity) else gravity).reshape(-1, 1)
        v = norm(v * stiff + comb(P, R, s) * (1 - 0.0) + np.array([0, 0, -1.0]) * g + wob)
        Q = P + v * L / (steps - 1)
        d, n = field(Q)
        want = thick * smooth(0, 0.25, s) * (0.65 + 0.35 * smooth(0, 1, 1 - s)) + 0.006
        push = np.maximum(0, want - d)
        Q = Q + n * np.minimum(push, 0.12)[:, None]
        if face > 0:
            Q = face_out(Q, face, face_wide, way)
        v = norm(v * 0.4 + norm(Q - P) * 0.6)
        P = P + norm(Q - P) * L / (steps - 1)
        out.append(P.copy())
    return np.stack(out, 1)


def smooth_guides(G, R, rounds=2, k=6, same=None):
    """Neighbouring guides agree a little more with each other."""
    key = R if same is None else np.column_stack([R, same * 2.0])
    j = cKDTree(key).query(key, k=k)[1]
    D = G - G[:, :1]
    for _ in range(rounds):
        D = 0.5 * D + 0.5 * D[j].mean(1)
    return G[:, :1] + D


def fill(field, G, GR, R, seed, side=None, gside=None, clump=0.45, clump_size=28, clump_pow=1.3, stray=0.02, wild=0.012,
         cut=(0.82, 1.0), curl=0.0, turns=3.0, wave=0.0, waves=2.0, tip_clump=0.0, face=0.0, face_wide=0.47, vary=None, roll=None, blend=0.012):
    """The real hairs between the guides, and how light each one is (1 = the person's colour; a lock shares its shade).
    vary: what makes the locks individuals. yaw (radians) they turn from the combing, rise how far they stand up from
    their neighbours, size (shortest, longest), bend how far they swing sideways, amount(root) 0..1 where on the head.
    blend: how far the hairs of neighbouring locks reach in among each other.
    roll: big soft waves that lie beside each other all round the head: size, length of a wave, the height they start at,
    how much each lock goes its own way."""
    rng = np.random.default_rng(seed)
    n = G.shape[1]
    s = np.linspace(0, 1, n)
    a, b = (GR, R) if side is None else (np.column_stack([GR, gside * 2.0]), np.column_stack([R, side * 2.0]))
    d, j = cKDTree(a).query(b, k=3)
    w = 1 / (d + 0.015) ** 1.5 * rng.uniform(0.5, 1.5, d.shape)
    w /= w.sum(1, keepdims=True)
    D = G - G[:, :1]
    H = np.einsum("hk,hknx->hnx", w, D[j])
    # own length: the hair ends early along the same curve
    keep = rng.uniform(cut[0], cut[1], len(R)) ** 1.0
    t = keep[:, None] * s[None, :] * (n - 1)
    i0 = np.clip(t.astype(int), 0, n - 2)
    f = (t - i0)[..., None]
    row = np.arange(len(R))[:, None]
    H = H[row, i0] * (1 - f) + H[row, i0 + 1] * f
    # waves: neighbouring locks swing together
    if wave > 0:
        arc = np.linalg.norm(np.diff(H, axis=1), axis=2).cumsum(1)
        arc = np.concatenate([np.zeros((len(R), 1)), arc], 1)
        ph = noise3(R, seed + 5, 1.6)
        amp = wave * smooth(0.15, 0.7, arc)
        for ax, q in ((0, 0.0), (1, 1.3)):
            H[..., ax] += amp * np.sin(arc * waves * 6.283 + ph[:, ax][:, None] * 2.5 + q)
    # locks: hairs are drawn to the middle hair of their lock towards the tip
    c = rng.choice(len(R), max(4, len(R) // clump_size), replace=False)
    key = b
    lock = c[cKDTree(key[c]).query(key + np.pad(rng.normal(0, blend, R.shape), ((0, 0), (0, key.shape[1] - 3))))[1]]
    if vary:
        k = np.ones(len(R)) if vary.get("amount") is None else np.asarray(vary["amount"])
        nl = field(R + 0.0)[1]
        yaw = np.clip(rng.normal(0, 1, len(R)), -2, 2) * vary.get("yaw", 0.0) * k
        rise = rng.uniform(-0.25, 1.0, len(R)) * vary.get("rise", 0.0) * k
        lo, hi = vary.get("size", (1.0, 1.0))
        size = 1 + (rng.uniform(lo, hi, len(R)) - 1) * k
        bend = rng.uniform(0.4, 1.0, len(R)) * vary.get("bend", 0.0) * k
        ph, fr = rng.uniform(0, 6.283, len(R)), rng.uniform(0.5, 1.1, len(R)) * vary.get("bends", 1.0)
        ax, th = nl[lock][:, None], (yaw[lock][:, None] * s[None, :] ** 0.7)[..., None]
        H = H * np.cos(th) + np.cross(np.broadcast_to(ax, H.shape), H) * np.sin(th) + ax * (H * ax).sum(-1, keepdims=True) * (1 - np.cos(th))
        H = H * size[lock][:, None, None] + ax * (rise[lock][:, None] * np.sin(np.minimum(s, 0.8)[None, :] / 0.8 * 1.571))[..., None]
        along = norm(H[lock][:, -1] - H[lock][:, n // 3])
        sideways = norm(np.cross(nl[lock], along))[:, None]
        swing = bend[lock][:, None] * (np.sin(ph[lock][:, None] + s[None, :] * fr[lock][:, None] * 6.283) - np.sin(ph[lock])[:, None]) * smooth(0, 0.5, s)[None, :]
        H = H + sideways * swing[..., None]
    k = np.asarray(vary["amount"]) if vary and vary.get("amount") is not None else np.ones(len(R))
    shade = np.exp(rng.normal(0, 0.10, len(R)))[lock] * np.exp(rng.normal(0, 0.10, len(R)))
    P = R[:, None] + H
    clump = np.broadcast_to(clump, len(R))[:, None]
    pull = clump * rng.uniform(0.35, 1.0, len(R))[:, None] * s[None, :] ** clump_pow + tip_clump * smooth(0.6, 1, s)[None, :]
    P = P + (P[lock] - P) * np.clip(pull, 0, 0.97)[..., None]
    if curl > 0:
        T = norm(np.gradient(P[lock], axis=1))
        ref = norm(rng.normal(size=(len(R), 3)))[lock][:, None]
        u = norm(np.cross(T, np.broadcast_to(ref, T.shape)))
        q = np.cross(T, u)
        ph = (rng.uniform(0, 6.3, len(R))[lock] + rng.normal(0, 0.35, len(R)))[:, None]
        tn = turns * rng.uniform(0.75, 1.25, len(R))[lock][:, None]
        ang = ph + s[None, :] * tn * 6.283
        rad = curl * k[lock][:, None] * rng.uniform(0.7, 1.2, len(R))[lock][:, None] * smooth(0, 0.3, s)[None, :] * rng.uniform(0.8, 1.2, len(R))[:, None]
        P = P + (u * np.cos(ang)[..., None] + q * np.sin(ang)[..., None]) * rad[..., None]
    if roll:
        size, long, top, loose = roll
        sd = np.where(R[:, 0] < 0, -1.0, 1.0) if side is None else side
        own = (hr_n := noise3(R, seed + 5, 1.6))[:, 0] * 0.6 + rng.normal(0, loose, len(R))[lock] + rng.normal(0, 0.10, len(R))
        a = (top - P[..., 2]) / long * 6.283 * (1 + 0.10 * hr_n[:, 1])[:, None] + own[:, None] + np.where(sd < 0, 0.0, 1.9)[:, None]
        amp = size * smooth(0.0, 0.7, top - P[..., 2]) * rng.uniform(0.75, 1.2, len(R))[lock][:, None]
        out = norm(P[lock] * np.array([1.0, 1.0, 0.0]) - np.array([0.0, 0.25, 0.0]))        # away from the neck, and along the head
        P = P + (out * np.cos(a)[..., None] + np.stack([-out[..., 1], out[..., 0], out[..., 2]], -1) * sd[:, None, None] * np.sin(a)[..., None]) * amp[..., None]
    # every hair its own way, and a few that will not lie down
    own = rng.normal(size=(len(R), 1, 3)) * wild * (s[None, :, None] ** 1.2) * 1.5
    ph = rng.uniform(0, 6.3, (len(R), 1, 3))
    fr = rng.uniform(1.0, 3.5, (len(R), 1, 3))
    own = own + wild * np.sin(s[None, :, None] * fr * 6.283 + ph) * s[None, :, None]
    fly = rng.uniform(size=len(R)) < stray
    own[fly] *= 2.5
    P = P + own
    flat = P[:, 1:].reshape(-1, 3)
    if face > 0:
        way = np.where(R[:, 0] < 0, -1.0, 1.0) if side is None else side
        flat = face_out(flat, face, np.repeat(np.broadcast_to(face_wide, len(R)), n - 1), np.repeat(way, n - 1))
    d, g = field(flat)
    flat = flat + g * np.maximum(0, 0.005 - d)[:, None]
    P[:, 1:] = flat.reshape(len(R), n - 1, 3)
    return P, shade


def tail(start, path, radius, count, seed, n=48, wave=0.0, waves=2.0, wild=0.02, tip=0.35, flat=0.75):
    """A bundle of hairs along a path (a pony tail): thin at the tie, full below it, thin at the tip."""
    rng = np.random.default_rng(seed)
    path = np.asarray(path, float)
    seg = np.concatenate([[0], np.linalg.norm(np.diff(path, axis=0), axis=1).cumsum()])
    s = np.linspace(0, 1, n)
    C = np.stack([np.interp(s * seg[-1], seg, path[:, k]) for k in range(3)], 1)
    for _ in range(6):
        C[1:-1] = (C[:-2] + C[1:-1] * 2 + C[2:]) / 4
    T = norm(np.gradient(C, axis=0))
    u = norm(np.cross(T, np.array([0.0, 1.0, 0.05])))
    q = np.cross(T, u)
    a = rng.uniform(0, 6.283, count)
    r = np.sqrt(rng.uniform(0, 1, count))
    full = radius * (0.35 + 0.65 * smooth(0, 0.22, s)) * (1 - (1 - tip) * smooth(0.55, 1.0, s))
    keep = rng.uniform(0.72, 1.0, count)
    lock = rng.integers(0, 40, count)
    la, lr = rng.uniform(0, 6.283, 40), np.sqrt(rng.uniform(0, 1, 40))
    mixin = 0.6 * s[None, :]
    px = (r * np.cos(a))[:, None] * (1 - mixin) + (lr * np.cos(la))[lock][:, None] * mixin
    py = (r * np.sin(a))[:, None] * (1 - mixin) + (lr * np.sin(la))[lock][:, None] * mixin
    P = C[None] + u[None] * (px * full)[..., None] + q[None] * (py * full * flat)[..., None]
    if wave:
        ph = rng.uniform(-0.5, 0.5, 40)[lock][:, None]
        P[..., 0] += wave * np.sin(s[None, :] * waves * 6.283 + ph) * smooth(0.1, 0.5, s)
        P[..., 1] += wave * 0.7 * np.sin(s[None, :] * waves * 6.283 + ph + 1.4) * smooth(0.1, 0.5, s)
    P += wild * rng.normal(size=(count, 1, 3)) * s[None, :, None]
    t = keep[:, None] * s[None, :] * (n - 1)
    i0 = np.clip(t.astype(int), 0, n - 2)
    f = (t - i0)[..., None]
    row = np.arange(count)[:, None]
    return P[row, i0] * (1 - f) + P[row, i0 + 1] * f


def braid(path, radius, count, seed, n=90, turns=6.0, tip=0.45):
    """Three strands laid over each other along a path."""
    rng = np.random.default_rng(seed)
    path = np.asarray(path, float)
    seg = np.concatenate([[0], np.linalg.norm(np.diff(path, axis=0), axis=1).cumsum()])
    s = np.linspace(0, 1, n)
    C = np.stack([np.interp(s * seg[-1], seg, path[:, k]) for k in range(3)], 1)
    for _ in range(10):
        C[1:-1] = (C[:-2] + C[1:-1] * 2 + C[2:]) / 4
    T = norm(np.gradient(C, axis=0))
    u = norm(np.cross(T, np.array([0.0, 1.0, 0.05])))
    q = np.cross(T, u)
    k = rng.integers(0, 3, count)
    ph = k * 2.0944
    th = s[None, :] * turns * 6.283 + ph[:, None]
    size = radius * (1 - (1 - tip) * s)
    end = smooth(0.9, 0.95, s)                                      # the tie, and the loose tuft below it
    cx = np.sin(th) * 0.62 * (1 - end)
    cy = np.sin(2 * th) * 0.33 * (1 - end)
    a, r = rng.uniform(0, 6.283, count), np.sqrt(rng.uniform(0, 1, count))
    px = cx + (r * np.cos(a))[:, None] * (0.50 - 0.1 * end)
    py = cy + (r * np.sin(a))[:, None] * (0.42 - 0.1 * end)
    tie = 1 - 0.55 * np.exp(-((s - 0.92) / 0.012) ** 2)
    P = C[None] + (u[None] * px[..., None] + q[None] * py[..., None]) * (size * tie)[None, :, None]
    P += rng.normal(size=(count, 1, 3)) * 0.006
    return P
