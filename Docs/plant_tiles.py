"""The forest's plants for the texture atlas (TvAtlas), rendered from real 3D models instead of painted
(2026-12-23, Anders: the forest as real as it can be, and lighter to draw).

Each plant is built needle by needle and leaf by leaf (plain triangles in metres), lit by a whole sky of small lights
that all cast shadows (so it is darker inside and between the leaves), seen straight on, and made into a 480 px cut-out
picture. The game then only needs a few flat cards for a branch or a bush, and they still hold thousands of needles.

usage: python3 Docs/plant_tiles.py atlas.png [names or all] [preview dir]     changes only those tiles of the atlas
needs: pip install moderngl numpy pillow scipy (works without a graphics card, Mesa llvmpipe)
"""
import math
import sys

import moderngl
import numpy as np
from PIL import Image

SIZE = 480          # a tile's picture
SS = 4              # drawn this many times bigger, then made smaller
LIGHTS = 56
rng = np.random.default_rng(1)


def seed(n):
    global rng
    rng = np.random.default_rng(n)


def U(a, b, n=None):
    return rng.uniform(a, b, n)


def rgb(h):
    """'#rrggbb' as linear light"""
    c = np.array([int(h[i:i + 2], 16) for i in (1, 3, 5)]) / 255.0
    return c ** 2.2


def unit(v):
    v = np.asarray(v, float)
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-9)


# ------------------------------------------------------------------ a model: triangles with normals and colours

class Model:
    def __init__(self):
        self.p, self.n, self.c, self.t = [], [], [], []       # t: how much light comes through (leaves)

    def tris(self, p, n, c, through=0.0):
        """p, n: (k, 3, 3); c: (k, 3, 3) or (3,)"""
        p = np.asarray(p, np.float32)
        self.p.append(p.reshape(-1, 3))
        self.n.append(np.broadcast_to(np.asarray(n, np.float32), p.shape).reshape(-1, 3))
        self.c.append(np.broadcast_to(np.asarray(c, np.float32), p.shape).reshape(-1, 3))
        self.t.append(np.full(len(p) * 3, through, np.float32))

    def data(self):
        return (np.concatenate(self.p), np.concatenate(self.n), np.concatenate(self.c), np.concatenate(self.t))

    def needles(self, base, direction, length, width, c0, c1, bend=0.0):
        """Many needles at once: base, direction (n, 3); length, width (n) in metres; colours at base and tip (n, 3)"""
        n = len(base)
        d = unit(direction)
        side = unit(np.cross(d, unit(rng.normal(size=(n, 3)))))
        nn = np.cross(side, d)
        L = np.broadcast_to(length, n)[:, None]
        w = np.broadcast_to(width, n)[:, None] * 0.5
        mid = base + d * L * 0.55 + nn * L * bend
        tip = base + d * L
        a, b = base - side * w * 0.8, base + side * w * 0.8
        e, f = mid - side * w, mid + side * w
        c0 = np.broadcast_to(c0, (n, 3))
        c1 = np.broadcast_to(c1, (n, 3))
        cm = (c0 + c1) / 2
        P = np.stack([np.stack([a, b, f], 1), np.stack([a, f, e], 1), np.stack([e, f, tip], 1)], 1).reshape(-1, 3, 3)
        # rounded across: the normals lean out at the edges
        na, nb = unit(nn - side * 0.7), unit(nn + side * 0.7)
        N = np.stack([np.stack([na, nb, nb], 1), np.stack([na, nb, na], 1), np.stack([na, nb, nn], 1)], 1).reshape(-1, 3, 3)
        C = np.stack([np.stack([c0, c0, cm], 1), np.stack([c0, cm, cm], 1), np.stack([cm, cm, c1], 1)], 1).reshape(-1, 3, 3)
        self.tris(P, N, C, 0.25)

    def tube(self, pts, r0, r1, c, sides=6):
        pts = np.asarray(pts, float)
        k = len(pts)
        c = np.asarray(c, float)
        tang = unit(np.gradient(pts, axis=0))
        up = np.array([0.0, 0.0, 1.0]) if abs(tang[0][2]) < 0.9 else np.array([1.0, 0, 0])
        u = unit(np.cross(tang, up))
        v = np.cross(tang, u)
        r = np.linspace(r0, r1, k)[:, None]
        rings, norms = [], []
        for i in range(sides + 1):
            a = i / sides * 2 * math.pi
            o = u * math.cos(a) + v * math.sin(a)
            rings.append(pts + o * r)
            norms.append(o)
        P, N = [], []
        for i in range(sides):
            a, b, na, nb = rings[i], rings[i + 1], norms[i], norms[i + 1]
            P += [np.stack([a[:-1], b[:-1], b[1:]], 1), np.stack([a[:-1], b[1:], a[1:]], 1)]
            N += [np.stack([na[:-1], nb[:-1], nb[1:]], 1), np.stack([na[:-1], nb[1:], na[1:]], 1)]
        P = np.concatenate(P)
        self.tris(P, np.concatenate(N), c * U(0.85, 1.1, (len(P), 1, 1)))

    def leaves(self, base, direction, normal, length, width, c, vein=None, fold=0.25, curl=0.2, profile='oval', teeth=0.0, steps=8, through=0.5, edge=None):
        """Many leaves at once: each a folded, curling blade. profile: oval, lance, egg (widest low), round, heart"""
        n = len(base)
        d = unit(direction)
        nn = np.broadcast_to(np.asarray(normal, float), (n, 3))
        nn = unit(nn - d * (nn * d).sum(1, keepdims=True) + 1e-6)
        s = np.cross(d, nn)
        L = np.broadcast_to(length, n)[:, None]
        W = np.broadcast_to(width, n)[:, None] * 0.5
        c = np.broadcast_to(np.asarray(c, float), (n, 3))
        vein = c * 1.35 if vein is None else np.broadcast_to(np.asarray(vein, float), (n, 3))
        edge = c if edge is None else np.broadcast_to(np.asarray(edge, float), (n, 3))
        cu = np.broadcast_to(curl, n)[:, None]
        rows = []
        for i in range(steps + 1):
            t = i / steps
            if profile == 'lance':
                w = math.sin(math.pi * t ** 0.8) ** 0.9
            elif profile == 'egg':
                w = math.sin(math.pi * t ** 0.62) ** 0.95
            elif profile == 'round':
                w = math.sqrt(max(0.0, 1 - (2 * t - 1) ** 2))
            elif profile == 'heart':
                w = 1.05 * math.sin(math.pi * t ** 0.5) ** 0.8
            else:
                w = math.sin(math.pi * t ** 0.85) ** 0.75
            if teeth and 0 < i < steps:
                w *= 1 + (teeth if i % 2 else -teeth)
            mid = base + d * L * t - nn * L * cu * t * t
            o = s * W * w
            up = nn * W * w * fold
            rows.append((mid, mid - o + up, mid + o + up))
        for i in range(steps):
            (m0, a0, b0), (m1, a1, b1) = rows[i], rows[i + 1]
            for (e0, e1, sg) in ((a0, a1, -1), (b0, b1, 1)):
                nl = unit(nn - s * sg * fold * 1.2 + d * cu * 2 * (i + .5) / steps)
                ne = np.repeat(nl[:, None], 3, 1)
                ce = c * 0.7 + edge * 0.3
                self.tris(np.stack([m0, e0, e1], 1), ne, np.stack([vein * 0.6 + c * 0.4, ce, ce], 1), through)
                self.tris(np.stack([m0, e1, m1], 1), ne, np.stack([vein * 0.6 + c * 0.4, ce, vein * 0.6 + c * 0.4], 1), through)

    def balls(self, at, r, c, n=8):
        """Small round things (berries, buds)"""
        th = np.linspace(0, math.pi, n // 2 + 1)
        ph = np.linspace(0, 2 * math.pi, n + 1)
        q = np.array([[[math.sin(a) * math.cos(b), math.cos(a), math.sin(a) * math.sin(b)] for b in ph] for a in th])
        T = []
        for i in range(n // 2):
            for j in range(n):
                T += [[q[i, j], q[i + 1, j], q[i + 1, j + 1]], [q[i, j], q[i + 1, j + 1], q[i, j + 1]]]
        T = np.array(T)
        for k in range(len(at)):
            self.tris(T * np.broadcast_to(r, len(at))[k] + at[k], T, np.broadcast_to(c, (len(at), 3))[k])


# ------------------------------------------------------------------ the picture

ctx = None
VS = '''#version 330
in vec3 p; in vec3 n; in vec3 c; in float t; uniform mat4 M; out vec3 N, C, P; out float T;
void main(){ gl_Position=M*vec4(p,1); N=n; C=c; P=p; T=t; }'''
FS = '''#version 330
in vec3 N, C, P; in float T; uniform mat4 S; uniform vec3 L; uniform sampler2DShadow D; uniform float mode, bias; out vec4 o;
void main(){ vec3 n=normalize(N); if(n.z<0.0) n=-n;
 if(mode>0.5){ o=vec4(C,1); return; }
 vec4 q=S*vec4(P+n*bias,1); vec3 k=q.xyz*0.5+0.5; float v=texture(D,vec3(k.xy,k.z-0.0015));
 float d=dot(n,L); float f=max(d,0.0)+T*max(-d,0.0)*0.8+T*0.15; o=vec4(vec3(f*v),1); }'''


def rot(l):
    l = unit(l)
    u = unit(np.cross([0.13, 1, 0.07], l))
    v = np.cross(l, u)
    return np.stack([u, v, l])


def picture(m, x0, x1, y0, y1, wrap=False, top_light=0.55, ambient=0.10, size=SIZE, front=0.35):
    """The model seen along -z (x right, y up), the window x0..x1, y0..y1. Returns colour (linear, lit) and cover."""
    global ctx
    if ctx is None:
        ctx = moderngl.create_standalone_context(backend='egl', require=330)
    P, N, C, T = m.data()
    if wrap:      # a repeating picture: the model again all round
        w, h = x1 - x0, y1 - y0
        S = [(i * w, j * h, 0) for i in (-1, 0, 1) for j in (-1, 0, 1)]
        P0 = P
        keep = []
        for s in S:
            Q = P0 + np.array(s, np.float32)
            tri = Q.reshape(-1, 3, 3)
            mg = 0.12 * w
            ok = (tri[..., 0].max(1) > x0 - mg) & (tri[..., 0].min(1) < x1 + mg) & (tri[..., 1].max(1) > y0 - mg) & (tri[..., 1].min(1) < y1 + mg)
            keep.append((tri[ok].reshape(-1, 3), np.repeat(ok, 3)))
        P = np.concatenate([k[0] for k in keep])
        N, C, T = (np.concatenate([a[k[1]] for k in keep]) for a in (N, C, T))
    pr = ctx.program(vertex_shader=VS, fragment_shader=FS)
    vb = ctx.buffer(np.hstack([P, N, C, T[:, None]]).astype('f4').tobytes())
    va = ctx.vertex_array(pr, [(vb, '3f 3f 3f 1f', 'p', 'n', 'c', 't')])
    W = size * SS
    lo, hi = P.min(0), P.max(0)
    zc, zr = (lo[2] + hi[2]) / 2, (hi[2] - lo[2]) / 2 + 0.01
    M = np.array([[2 / (x1 - x0), 0, 0, -(x1 + x0) / (x1 - x0)], [0, 2 / (y1 - y0), 0, -(y1 + y0) / (y1 - y0)], [0, 0, -1 / zr, zc / zr], [0, 0, 0, 1]])
    dep = ctx.depth_renderbuffer((W, W))
    col, acc = ctx.texture((W, W), 4, dtype='f2'), ctx.texture((W, W), 4, dtype='f2')
    fc, fa = ctx.framebuffer([col], dep), ctx.framebuffer([acc], dep)
    SR = 1536
    sd = ctx.depth_texture((SR, SR))
    sd.compare_func = '<='
    sf = ctx.framebuffer(depth_attachment=sd)
    ctx.enable(moderngl.DEPTH_TEST)
    ctx.depth_func = '<='
    pr['M'].write(M.T.astype('f4').tobytes())
    pr['mode'].value = 1.0
    if 'bias' in pr:
        pr['bias'].value = float((x1 - x0) * 0.0012)
    fc.use()
    fc.clear(0, 0, 0, 0)
    va.render()
    fa.clear(0, 0, 0, 0)
    g = np.random.default_rng(3)
    cen = (lo + hi) / 2
    rad = np.linalg.norm(hi - lo) / 2 * 1.01
    tot = 0.0
    for i in range(LIGHTS):
        # spread evenly over the half of the sky towards the viewer, more from above
        z = (i + 0.5) / LIGHTS
        a = i * 2.39996
        l = np.array([math.cos(a) * math.sqrt(1 - z * z), math.sin(a) * math.sqrt(1 - z * z), z])
        w = (1 - top_light) + top_light * max(0.0, l[1]) * 2 + front * l[2]
        R = rot(l)
        S = np.eye(4)
        S[:3, :3] = R / rad
        S[:3, 3] = -R @ cen / rad
        S[2] *= -1
        pr['mode'].value = 1.0
        pr['M'].write(S.T.astype('f4').tobytes())
        sf.use()
        sf.clear(depth=1.0)
        va.render()
        pr['mode'].value = 0.0
        pr['M'].write(M.T.astype('f4').tobytes())
        pr['S'].write(S.T.astype('f4').tobytes())
        pr['L'].value = tuple(l)
        sd.use(0)
        fa.use()
        ctx.enable(moderngl.BLEND)
        ctx.blend_func = moderngl.ONE, moderngl.ONE
        ctx.depth_mask = False if hasattr(ctx, 'depth_mask') else None
        # (f2 sums: every light scaled down)
        acc_scale = w / LIGHTS
        ctx.blend_func = moderngl.CONSTANT_COLOR if False else moderngl.ONE, moderngl.ONE
        va.render()
        ctx.disable(moderngl.BLEND)
        tot += 0.5 * 1.0
    C_ = np.frombuffer(col.read(), np.float16).reshape(W, W, 4)[::-1].astype(np.float32)
    A_ = np.frombuffer(acc.read(), np.float16).reshape(W, W, 4)[::-1].astype(np.float32)
    for o in (vb, va, dep, col, acc, fc, fa, sd, sf, pr):
        o.release()
    light = ambient + (1 - ambient) * A_[..., :1] / LIGHTS * 2.0
    rgbl = C_[..., :3] * light
    cover = (C_[..., 3:4] > 0).astype(np.float32)
    rgbl *= cover
    f = lambda a: a.reshape(size, SS, size, SS, -1).mean((1, 3))
    c, a = f(rgbl), f(cover)
    return c / np.maximum(a, 1e-4), a[..., 0]


def finish(c, a, gain=1.0, gamma=1.0, cut=1.25):
    """8 bit sRGB with alpha; the cover a little widened so thin needles do not vanish at the alpha cut"""
    c = np.clip(c * gain, 0, 1) ** (gamma / 2.2)
    out = np.dstack([c * 255, np.clip(a * cut, 0, 1) * 255])
    return Image.fromarray(np.clip(out + 0.5, 0, 255).astype(np.uint8), 'RGBA')


def bleed(img):
    """The clear pixels get the colour of the nearest leaves, so the smaller pictures have no dark edges"""
    from scipy.ndimage import gaussian_filter
    a = np.asarray(img).astype(np.float32)
    al = a[..., 3:4] / 255
    out = a[..., :3].copy()
    done = al[..., 0] > 0.35
    for s in (1.5, 4, 12, 40, 120):
        w = gaussian_filter(al[..., 0], s)
        f = np.dstack([gaussian_filter(a[..., k] * al[..., 0], s) for k in range(3)]) / np.maximum(w, 1e-5)[..., None]
        need = ~done & (w > 0.02)
        out[need] = f[need]
        done |= need
    return Image.fromarray(np.dstack([np.clip(out, 0, 255), a[..., 3:4]]).astype(np.uint8), 'RGBA')


# ------------------------------------------------------------------ helpers for growing things

def curve(p, d, length, k=8, wander=0.0, pull=(0, 0, 0)):
    """A line of k + 1 points from p along d, wandering a little and pulled (gravity, towards the light)"""
    p, d = np.array(p, float), unit(np.array(d, float))
    pts = [p.copy()]
    for _ in range(k):
        d = unit(d + rng.normal(size=3) * wander + np.array(pull) / k)
        p = p + d * length / k
        pts.append(p.copy())
    return np.array(pts)


def along(pts, t):
    pts = np.asarray(pts)
    f = np.clip(np.asarray(t, float), 0, 1) * (len(pts) - 1)
    i = np.minimum(f.astype(int), len(pts) - 2)
    f = (f - i)[..., None]
    return pts[i] * (1 - f) + pts[i + 1] * f, unit(pts[i + 1] - pts[i])


def shades(a, b, n, spread=0.12):
    """n colours between two (hex), each a little lighter or darker"""
    t = U(0, 1, n)[:, None]
    return (rgb(a) * (1 - t) + rgb(b) * t) * (1 + rng.normal(size=(n, 1)) * spread).clip(0.5, 1.6)


def around(d, angle, n=None):
    """Directions leaning `angle` (radians) out from d, all round it"""
    d = unit(d)
    r = unit(np.cross(d, unit(rng.normal(size=d.shape))))
    a = np.asarray(angle)[..., None]
    return d * np.cos(a) + r * np.sin(a)


# ------------------------------------------------------------------ the trees' branches (the branch grows from the bottom middle up)

def spruce_twig(m, pts, tip_len=0.05, per_m=1700, nl=0.018, light=1.0, flat=0.45):
    """Needles all round a spruce twig, denser above; the newest growth at the tip is lighter"""
    ln = np.linalg.norm(np.diff(pts, axis=0), axis=1).sum()
    n = max(12, int(ln * per_m))
    t = np.sort(U(0, 1, n))
    p, d = along(pts, t)
    dr = around(d, U(0.6, 1.15, n))
    dr[:, 2] = np.abs(dr[:, 2]) * 0.9 - 0.25 * flat        # most needles show on the upper side
    fresh = np.clip((t * ln - (ln - tip_len)) / tip_len, 0, 1)[:, None] * (0.8 if n % 7 == 0 else 0.15 + 0.05 * (n % 5))     # (all of them light looked like small leaves, 2026-12-23)
    c0 = shades('#283626', '#3a4a2e', n) * light
    c1 = shades('#43573a', '#5d7047', n) * light
    f0, f1 = shades('#566f38', '#6c8543', n) * light, shades('#7d9552', '#96ab64', n) * light
    m.needles(p, dr, nl * U(0.8, 1.15, n) * (1 - 0.35 * np.clip((t - 0.93) / 0.07, 0, 1)), 0.0024, c0 * (1 - fresh) + f0 * fresh, c1 * (1 - fresh) + f1 * fresh)
    m.tube(pts, 0.0022, 0.001, rgb('#6b4c34'), 4)


def spruce_branch(m, L=1.0, half=0.47, droop=0.0, gaps=0.0):
    main = curve((0, 0, 0), (0, 1, 0), L * 0.93, 14, 0.035)
    m.tube(main, 0.009, 0.002, rgb('#5c4432'))
    spruce_twig(m, main[5:], 0.07)
    n = 34
    for k in range(n):
        t = 0.04 + 0.9 * (k + U(-0.3, 0.3)) / n
        if rng.random() < gaps:
            continue
        side = 1 if k % 2 else -1
        p, d = along(main, t)
        # long side twigs low on the branch, short at the tip: a pointed, ragged leaf shape
        ln = half * (0.35 + 0.75 * math.sin(math.pi * min(1, (0.16 + 0.86 * t)) ** 0.9)) * U(0.65, 1.12) * (1.12 - 0.5 * t)
        a = U(0.75, 1.1)
        dd = np.array([side * math.sin(a), math.cos(a), U(-0.12, 0.1) - droop])
        tw = curve(p, dd, ln, 9, 0.05, (0, 0.25, -0.1))
        spruce_twig(m, tw, 0.045)
        for j in range(int(ln / 0.045)):
            tt = 0.18 + 0.72 * (j + U(0, 0.6)) / max(1, int(ln / 0.045))
            if tt > 0.95:
                continue
            q, dq = along(tw, tt)
            s2 = 1 if j % 2 else -1
            perp = np.array([-dq[1], dq[0], 0]) * s2
            l2 = ln * U(0.26, 0.5) * (1.1 - 0.75 * tt)
            spruce_twig(m, curve(q, dq * 0.75 + perp * 0.8 + np.array([0, 0, U(-0.2, 0.15)]), max(0.025, l2), 5, 0.05), 0.032)


def spruce_spray():
    seed(61)
    m = Model()
    spruce_branch(m)
    c, a = picture(m, -0.5, 0.5, -0.01, 0.99)
    return finish(c, a, 2.7)


def spruce_hang():
    """A spruce branch from the side: the twigs hang down like a curtain (v = 1 is the branch, u runs along it)"""
    seed(62)
    m = Model()
    # (bowed, ending inside the picture with ever shorter twigs: a straight edge right across and curtains cut off
    # upright at the sides were seen from close by, 2026-12-23)
    x = np.linspace(-0.47, 0.47, 15)
    main = np.stack([x, 0.94 - 0.30 * x ** 2 - 0.10 * np.abs(x) ** 1.3 + 0.012 * np.sin(x * 19) + 0.01 * np.sin(x * 43), np.zeros(15)], 1)
    m.tube(main, 0.0045, 0.002, rgb('#43352a'))
    spruce_twig(m, main, 0.08)
    for k in range(60):
        t = (k + U(0, 1)) / 60
        p, _ = along(main, t)
        ln = (0.60 + 0.18 * math.sin(t * 12.566)) * U(0.4, 1.15) * min(1, 0.12 + 3.2 * min(t, 1 - t))
        tw = curve(p + np.array([0, 0, U(-0.1, 0.1)]), (U(-0.3, 0.3) + (t - 0.5) * 0.5, -1, U(-0.3, 0.3)), ln, 9, 0.06, (0, -0.4, 0))
        spruce_twig(m, tw, 0.05, 1500, flat=0)
        for j in range(int(ln / 0.07)):
            q, dq = along(tw, U(0.1, 0.85))
            spruce_twig(m, curve(q, dq + np.array([U(-0.7, 0.7), 0, U(-0.5, 0.5)]), U(0.04, 0.13), 4, 0.05), 0.03, flat=0)
    c, a = picture(m, -0.5, 0.5, -0.02, 0.98)
    return finish(c, a, 2.8)


def pine_needles():
    """A Scots pine branch: bare in to the trunk, shoots with long paired needles in brushes at the ends"""
    seed(51)
    m = Model()
    bark = rgb('#8a5a3c')
    main = curve((0, 0, 0), (0.05, 1, 0), 0.74, 12, 0.07)
    m.tube(main, 0.011, 0.005, bark)

    def shoot(p, d, ln, old):
        pts = curve(p, d, ln, 7, 0.05, (0, 0.2, 0.25))
        m.tube(pts, 0.004, 0.003, bark)
        n = int(ln * 1900)
        t = U(0.05, 1, n) ** 0.8
        q, dq = along(pts, t)
        lean = U(0.35, 1.25, n) * (1.1 - 0.45 * t)
        dr = around(dq, lean)
        dr[:, 2] = np.where(dr[:, 2] < -0.3, -dr[:, 2] * 0.5, dr[:, 2])
        c0 = shades('#34472f', '#485b3a', n) * old
        c1 = shades('#637a4c', '#8b9d66', n) * old
        nl = U(0.024, 0.041, n)
        m.needles(q, dr, nl, 0.0019, c0, c1, 0.06)
        m.needles(q, around(dr, U(0.05, 0.2, n)), nl * U(0.9, 1.05, n), 0.0019, c0, c1, -0.05)
        if rng.random() < 0.15:
            m.balls(pts[-1:] + unit(pts[-1] - pts[-2]) * 0.004, 0.005, rgb('#a5673f'))

    # A rounded cloud of many small brushes, each standing for itself with sky between, on thin side branches (2026-12-23:
    # brushes in rows along the branches ran together to fingers far off, and the pine got an oak's lobed leaves)
    # (2026-12-30, Anders' photo up into the pines: the brushes stood evenly in rings and from below a branch was a firework.
    # Now they stand close in some places and far apart in others, with holes of sky, and point up more than out)
    lump = [np.array([U(-0.36, 0.36), U(0.3, 0.86), U(0.12, 0.2)]) for _ in range(15)]
    pts = []
    for _ in range(20000):
        q = np.array([U(-0.43, 0.43), U(0.18, 0.93)])
        r = math.hypot(q[0] / 0.42, (q[1] - 0.56) / 0.37)
        ragged = 0.86 + 0.1 * math.sin(5 * math.atan2(q[1] - 0.56, q[0]) + 1.3) + 0.08 * math.sin(11 * math.atan2(q[1] - 0.56, q[0]))
        near = min(math.hypot(q[0] - o[0], (q[1] - o[1]) * 1.25) / o[2] for o in lump)
        if r > ragged or near > 1.25:
            continue
        gap = 0.027 + 0.02 * near
        if any(math.hypot(*(q - o)) < gap for o in pts):
            continue
        pts.append(q)
        if len(pts) >= 330:
            break
    for q in pts:
        if rng.random() < 0.14:
            continue
        t = min(0.92, max(0.12, (q[1] - 0.1 - abs(q[0]) * 0.75) / 0.8))
        p, _ = along(main, t)
        end = np.array([q[0], q[1], U(-0.12, 0.14)])
        out = end - p
        ln = np.linalg.norm(out)
        if ln > 0.05 and rng.random() < 0.34:
            m.tube(curve(p, out + np.array([0, -0.1 * ln, 0]) - np.array([0, 0, 0.1]), ln * 0.95, 6, 0.05, (0, 0.25, 0)), 0.003, 0.0012, rgb('#5d4a34'))
        d = unit(out) * 0.6 + np.array([U(-0.7, 0.7), U(0.1, 0.9), U(-0.3, 0.8)])
        shoot(end - unit(d) * 0.02, d, U(0.038, 0.065), U(0.5, 1.2) * (0.8 + 0.2 * (end[2] > 0)))
    c, a = picture(m, -0.46, 0.46, 0.03, 0.95)
    return finish(c, a, 1.8)


def leafy_twigs(m, twigs, leaf, gap, size, colours, out=(0.5, 1.1), nz=0.75, stalk=0.01, twig_c='#5a4334', r=0.0022, **kw):
    """Alternate leaves along every twig"""
    B, D, N, L, C = [], [], [], [], []
    for pts in twigs:
        ln = np.linalg.norm(np.diff(pts, axis=0), axis=1).sum()
        m.tube(pts, r, r * 0.35, rgb(twig_c), 4)
        k = int(ln / gap)
        for i in range(k):
            t = 0.08 + 0.92 * (i + U(0, 0.6)) / k
            p, d = along(pts, min(1, t))
            s = 1 if i % 2 else -1
            a = U(*out) * s
            ca, sa = math.cos(a), math.sin(a)
            dd = np.array([d[0] * ca - d[1] * sa, d[0] * sa + d[1] * ca, d[2] + U(-0.35, 0.45)])
            B.append(p + unit(dd) * stalk)
            D.append(dd)
            N.append(np.array([U(-0.55, 0.55), U(-0.3, 0.6), nz * U(0.5, 1.2)]))
            L.append(size * U(0.65, 1.15))
    n = len(B)
    C = shades(colours[0], colours[1], n, 0.1)
    if len(colours) > 2:
        odd = rng.random(n) < 0.006
        C[odd] = rgb(colours[2])
    L = np.array(L)
    m.leaves(np.array(B), np.array(D), np.array(N), L, L * leaf[1], C, profile=leaf[0], **kw)


def birch_leaves():
    """Hanging birch twigs (v = 1 is where they hang from), 0.75 m of them side by side: a branch's worth, since the card is
    hung up 1.5 m wide. Long thin twigs of unlike length with sky between their ends, small leaves."""
    seed(71)
    m = Model()
    tw = []
    for k in range(30):
        x = -0.31 + 0.62 * (k + U(0.0, 1.0)) / 30
        ln = U(0.3, 0.76) * (1 - 2.6 * x * x) * (1.0 if k % 3 else 0.72)
        main = curve((x * 0.8, 0.735 - 1.7 * x * x - U(0, 0.1), U(-0.16, 0.16)), (U(-0.3, 0.3) + x * 0.8, -1, U(-0.2, 0.2)), ln, 12, 0.06, (0, -0.7, 0))
        tw.append(main)
        for j in range(5):
            p, d = along(main, U(0.08, 0.75))
            tw.append(curve(p, d + np.array([U(-0.8, 0.8), 0, U(-0.5, 0.5)]), U(0.07, 0.2), 6, 0.08, (0, -0.8, 0)))
    leafy_twigs(m, tw, ('heart', 0.76), 0.0165, 0.0265, ('#3b5524', '#6c833b', '#9c8f3c'), out=(0.35, 1.0), teeth=0.1, steps=7, fold=0.2, curl=0.2, r=0.0012, stalk=0.008)
    c, a = picture(m, -0.4, 0.4, -0.05, 0.75)
    return finish(c, a, 1.3)


def broad_leaves():
    """A leafy branch end of beech or oak, seen from outside the crown: leaves in layers facing the light"""
    seed(81)
    m = Model()
    tw = []
    for k in range(26):
        a = k * 2.4
        d = np.array([math.cos(a), math.sin(a), 0.25])
        # (spread over the whole round, not all from the middle: the arms looked like one big lobed leaf far off)
        r0 = 0.0 if k < 7 else 0.27 * math.sqrt((k - 6) / 20)
        p = np.array([0, 0, 0.0]) + d * (0.02 + r0) - np.array([0, 0, 0.11 * (k % 3)])
        main = curve(p, d + np.array([U(-0.7, 0.7), U(-0.7, 0.7), 0]) * (r0 > 0), min(U(0.2, 0.32), 0.375 - r0), 9, 0.08)
        tw.append(main)
        for j in range(5):
            q, dq = along(main, U(0.15, 0.85))
            tw.append(curve(q, dq + np.array([U(-1, 1), U(-1, 1), U(-0.2, 0.3)]), U(0.06, 0.13), 6, 0.08))
    leafy_twigs(m, tw, ('oval', 0.62), 0.022, 0.05, ('#3c5426', '#667d3c'), nz=1.4, steps=7, fold=0.14, curl=0.2, r=0.0022)
    c, a = picture(m, -0.4, 0.4, -0.4, 0.4)
    return finish(c, a, 1.3)


def rowan_leaves():
    """Rowan: feathered leaves of 13-15 leaflets, a few bunches of orange-red berries"""
    seed(91)
    m = Model()
    B, D, N, L = [], [], [], []
    for k in range(64):
        # (small leaves spread over the whole round: eight big ones looked like one lobed leaf far off, 2026-12-23)
        a = k * 2.4 + U(-0.2, 0.2)
        r0 = 0.27 * math.sqrt(k / 64) * U(0.9, 1.05)
        p = np.array([math.cos(a) * r0, math.sin(a) * r0, U(-0.12, 0.12)])
        b = a + U(-1.3, 1.3)
        st = curve(p, (math.cos(b), math.sin(b), U(-0.3, 0.45)), U(0.085, 0.13), 8, 0.03, (0, -0.25, -0.2))
        m.tube(st, 0.0016, 0.0008, rgb('#7d6a3a'), 4)
        for j in range(7):
            q, dq = along(st, 0.28 + 0.68 * j / 6)
            for s in (-1, 1):
                pe = np.array([-dq[1], dq[0], 0]) * s
                B.append(q); D.append(pe + dq * 0.35); N.append((U(-0.3, 0.3), U(-0.1, 0.4), 1)); L.append(0.034 * U(0.8, 1.1))
        B.append(st[-1]); D.append(dq); N.append((0, 0.2, 1)); L.append(0.032)
    n = len(B); L = np.array(L)
    m.leaves(np.array(B), np.array(D), np.array(N), L, L * 0.36, shades('#3c5526', '#6b8442', n, 0.14), profile='oval', teeth=0.12, steps=8, fold=0.2, curl=0.12)
    for (x, y) in ((-0.13, 0.12), (0.17, -0.06), (-0.04, -0.2)):
        q = np.array([x, y, 0.17]) + rng.normal(size=(26, 3)) * (0.016, 0.013, 0.01)
        m.balls(q, 0.0042, shades('#c2491a', '#d9601f', 26, 0.08), 6)
    c, a = picture(m, -0.36, 0.36, -0.36, 0.36)
    return finish(c, a, 1.3)


# ------------------------------------------------------------------ the undergrowth

def shrub(m, stems, h, spread, leaf, gap, size, colours, stem_c, top=0.55, branch=5, r=0.0016, berries=None, erect=0.35, **kw):
    tw = []
    for k in range(stems):
        x = U(-spread, spread)
        hh = h * U(0.7, 1.0) * (1 - 0.35 * (x / max(spread, 1e-6)) ** 2)
        main = curve((x * 0.8, -0.01, U(-0.6, 0.6) * spread), (x / max(spread, 1e-6) * erect + U(-0.2, 0.2), 1, U(-0.3, 0.3)), hh, 8, 0.12)
        m.tube(main, r * 1.4, r * 0.7, rgb(stem_c), 4)
        for j in range(branch):
            t = U(0.15 + 0.3 * (1 - top), 0.95)
            p, d = along(main, t)
            tw.append(curve(p, d * 0.8 + np.array([U(-1, 1), U(0, 0.6), U(-0.9, 0.9)]), hh * U(0.18, 0.42), 6, 0.12, (0, 0.5, 0)))
        tw.append(main[4:])
    leafy_twigs(m, tw, leaf, gap, size, colours, r=r * 0.7, twig_c=stem_c, **kw)
    if berries:
        q = [along(t, U(0.2, 1))[0] + rng.normal(size=3) * 0.006 + np.array([0, -0.004, 0.012]) for t in tw if rng.random() < berries[1]]
        if q:
            m.balls(np.array(q), berries[2], rgb(berries[0]) * U(0.8, 1.3, (len(q), 1)), 6)


BILBERRY = dict(leaf=('egg', 0.6), gap=0.0125, size=0.021, colours=('#43592a', '#728a42', '#7d5a2e'), stem_c='#6f8f38', stalk=0.001, fold=0.18, curl=0.12, steps=5, teeth=0.0, nz=0.8, out=(0.5, 1.2))


def bilberry():
    """Bilberry from the side, 0.4 m wide: thin green stems, many small light leaves"""
    seed(11)
    m = Model()
    shrub(m, 34, 0.30, 0.16, berries=('#23263f', 0.12, 0.0042), branch=6, **BILBERRY)
    c, a = picture(m, -0.2, 0.2, 0.0, 0.4, top_light=0.7)
    return finish(c, a, 1.3)


def bilberry_top():
    """The same from above, 0.4 m across, thinning out at the edge"""
    seed(12)
    m = Model()
    tw = []
    for k in range(300):
        a, r = k * 2.39996, 0.18 * math.sqrt(U(0, 1))
        p = np.array([math.cos(a) * r, math.sin(a) * r, U(-0.09, 0.0) - 1.5 * r * r])
        b = U(0, 6.283)
        tw.append(curve(p, (math.cos(b), math.sin(b), U(0.3, 1.2)), U(0.03, 0.07), 5, 0.12))
    kw = dict(BILBERRY); kw.pop('stem_c')
    leafy_twigs(m, tw, kw.pop('leaf'), kw.pop('gap') * 0.9, kw.pop('size'), kw.pop('colours'), twig_c='#6f8f38', r=0.0012, **dict(kw, nz=1.6))
    c, a = picture(m, -0.21, 0.21, -0.21, 0.21, top_light=0.0)
    return finish(c, a, 1.2)


# ------------------------------------------------------------------ sprigs for the 3D undergrowth (TvUndergrowth.cs)

def four(pictures):
    """Four small pictures in one tile: 0 lower left, 1 lower right, 2 upper left, 3 upper right"""
    h = SIZE // 2
    out = Image.new('RGBA', (SIZE, SIZE))
    for i, img in enumerate(pictures):
        out.paste(img, (i % 2 * h, (1 - i // 2) * h))
    return out


def small(m, x0, x1, y0, y1, gain, **kw):
    """A quarter picture, with a little empty room round it so that it never runs into its neighbours"""
    w, h = (x1 - x0) * 0.04, (y1 - y0) * 0.04
    c, a = picture(m, x0 - w, x1 + w, y0 - h * 0.4, y1 + h * 1.6, size=SIZE // 2, **kw)
    a = a.copy()
    a[:4] = a[-1:] = 0
    a[:, :4] = a[:, -4:] = 0
    return finish(c, a, gain, cut=1.45)


def fan(n, wide, h, lo=0.6, branch=2, at=(0.35, 0.75)):
    """Shoots that rise from one foot and spread to a crown wide across, each branching"""
    tw = []
    for k in range(n):
        x = (k + 0.5) / n * 2 - 1
        ln = h * (1 - 0.3 * x * x) * U(lo, 1.0)
        main = curve((x * wide * 0.12, 0, U(-0.01, 0.01)), (x * wide / h * 0.9, 1, U(-0.5, 0.5)), ln, 8, 0.07, (0, 0.4, 0))
        tw.append(main)
        for j in range(branch):
            p, d = along(main, U(*at))
            tw.append(curve(p, d + np.array([U(-0.9, 0.9), 0.2, U(-0.7, 0.7)]), ln * U(0.25, 0.45), 6, 0.08, (0, 0.4, 0)))
    return tw


def sprigs_low():
    """Bilberry, lingonberry, heather and crowberry: a few shoots of each, 0.16 m (lingon and crowberry 0.13 m)"""
    seed(41)
    m = Model()
    tw = fan(6, 0.055, 0.135)
    kw = dict(BILBERRY); kw.pop('stem_c')
    leafy_twigs(m, tw, kw.pop('leaf'), kw.pop('gap') * 0.8, kw.pop('size') * 0.95, kw.pop('colours')[:2], twig_c='#6f8f38', r=0.0011, **dict(kw, nz=1.1))
    a = small(m, -0.08, 0.08, 0.0, 0.16, 1.2)
    seed(42)
    m = Model()
    tw = fan(7, 0.05, 0.105, branch=1)
    leafy_twigs(m, tw, ('oval', 0.55), 0.0085, 0.017, ('#24451a', '#4a7228', '#7d9a45'), twig_c='#7a5a3a', r=0.001, stalk=0.001, fold=-0.15, curl=0.12, steps=5, nz=1.2, out=(0.5, 1.1), through=0.15)
    b = small(m, -0.065, 0.065, 0.0, 0.13, 1.35)
    seed(43)
    m = Model()
    heather_sprays(m, fan(11, 0.055, 0.15, branch=3), 0.5, 1500)
    c = small(m, -0.08, 0.08, 0.0, 0.16, 1.3)
    seed(44)
    m = Model()
    for st in fan(12, 0.05, 0.12, branch=2):
        m.tube(st, 0.0011, 0.0006, rgb('#7a4a34'), 4)
        n = 90
        q, d = along(st, U(0.1, 1, n))
        m.needles(q, around(d, U(0.7, 1.35, n)), 0.0085, 0.0025, shades('#2c4a20', '#43672c', n), shades('#567c34', '#86a850', n))
    return four([a, b, c, small(m, -0.065, 0.065, 0.0, 0.13, 1.4)])


def sprigs_high():
    """A tuft of grass (0.4 m), moss shoots (0.1 m), a raspberry shoot (0.34 m), wood sorrel from above (0.13 m)"""
    seed(45)
    m = Model()
    blades(m, 46, 0.42, 0.05, 0.0062, ('#4a6424', '#64802f'), ('#7f9a3c', '#a8b65a'), lean=0.75, dry=0.1)
    a = small(m, -0.2, 0.2, 0.0, 0.4, 1.3)
    seed(46)
    m = Model()
    for k in range(26):
        x = U(-0.036, 0.036)
        st = curve((x, 0, U(-0.02, 0.02)), (x * 9 + U(-0.4, 0.4), 1, U(-0.5, 0.5)), U(0.04, 0.085), 6, 0.1)
        n = 90
        q, d = along(st, U(0, 1, n))
        t = U(0, 1)
        c = rgb('#4c6e1e') * (1 - t) + rgb('#8ea83a') * t
        m.needles(q, around(d, U(0.5, 1.1, n)), 0.0095, 0.0023, c * 0.6, c * U(0.9, 1.35, (n, 1)))
    b = small(m, -0.05, 0.05, 0.0, 0.1, 1.3)
    seed(47)
    m = Model()
    main = curve((0, 0, 0), (0.12, 1, 0), 0.24, 8, 0.05)
    m.tube(main, 0.0028, 0.0015, rgb('#7d6a3e'), 5)
    for k in range(6):
        p, d = along(main, 0.25 + 0.15 * k)
        s = 1 if k % 2 else -1
        st = curve(p, d * 0.5 + np.array([s * (1.0 if k < 5 else 0.1), 0.1, U(-0.2, 0.5)]), 0.065, 5, 0.05)
        m.tube(st, 0.0012, 0.0009, rgb('#7f9348'), 4)
        e, dd = along(st, 1.0)
        an = np.array([-1.15, 0.0, 1.15])
        x, y = dd[0], dd[1]
        dirs = np.stack([x * np.cos(an) - y * np.sin(an), x * np.sin(an) + y * np.cos(an), np.full(3, -0.1)], 1)
        ln = np.array([0.062, 0.08, 0.062])
        m.leaves(np.repeat(e[None], 3, 0), dirs, (0, 0.15, 1), ln, ln * 0.68, shades('#48702a', '#7a9e40', 3), profile='egg', teeth=0.09, steps=12, fold=0.2, curl=0.15)
    c = small(m, -0.17, 0.17, 0.0, 0.34, 1.25)
    seed(48)
    m = Model()
    for k in range(34):
        an, r = U(0, 6.283), 0.052 * math.sqrt(U(0, 1))
        p = np.array([math.cos(an) * r, 0.065 + math.sin(an) * r, U(0.0, 0.03)])
        t0 = U(0, 6.283) + np.arange(3) * 2.094
        s = U(0.013, 0.018)
        m.leaves(np.repeat(p[None], 3, 0), np.stack([np.cos(t0), np.sin(t0), np.full(3, -0.15)], 1), (0, 0, 1), s, s * 1.15, shades('#4c7a22', '#7ca53e', 3), profile='heart', steps=6, fold=0.25, curl=0.15)
    return four([a, b, c, small(m, -0.068, 0.068, -0.003, 0.133, 1.2, top_light=0.0)])


def lingonberry():
    """Lingonberry from the side, 0.4 x 0.2 m: low, dark, glossy oval leaves with red berries"""
    seed(14)
    m = Model()
    shrub(m, 62, 0.19, 0.165, ('oval', 0.55), 0.0095, 0.018, ('#24451a', '#4a7228', '#7d9a45'), '#7a5a3a', branch=4, berries=('#b3121c', 0.1, 0.0042),
          stalk=0.001, fold=-0.15, curl=0.12, steps=5, nz=0.9, out=(0.5, 1.1), through=0.15)
    c, a = picture(m, -0.2, 0.2, 0.0, 0.2, top_light=0.7)
    return finish(c, a, 1.35)


def heather_sprays(m, tw, flower=0.5, per=1300):
    for pts in tw:
        ln = np.linalg.norm(np.diff(pts, axis=0), axis=1).sum()
        m.tube(pts, 0.0011, 0.0006, rgb('#6e5138'), 4)
        n = max(10, int(ln * per))
        t = U(0, 1, n)
        p, d = along(pts, t)
        fl = (t > 0.42) & (rng.random(n) < flower * 1.4) if flower > 0 and rng.random() < 0.85 else np.zeros(n, bool)
        g = ~fl
        if g.any():
            k = g.sum()
            m.needles(p[g], around(d[g], U(0.3, 0.8, k)), 0.0045, 0.0016, shades('#33471f', '#4c5f2c', k), shades('#5a6e34', '#7a8a48', k))
        if fl.any():
            k = fl.sum()
            c = shades('#8d5a86', '#b98ab0', k, 0.14)
            m.needles(p[fl], around(d[fl], U(0.7, 1.4, k)), 0.0062, 0.0042, c * 0.8, c * 1.15)


def heather():
    """Heather from the side, 0.4 m wide: many thin upright sprays, the upper half in small pale violet bells"""
    seed(15)
    m = Model()
    tw = []
    for k in range(80):
        x = U(-0.17, 0.17)
        h = U(0.16, 0.33) * (1 - 6 * x * x)
        main = curve((x * 0.6, 0, U(-0.1, 0.1)), (x * 3 + U(-0.2, 0.2), 1, U(-0.4, 0.4)), h, 9, 0.08)
        tw.append(main)
        for j in range(5):
            p, d = along(main, U(0.25, 0.8))
            tw.append(curve(p, d + np.array([U(-0.6, 0.6), 0.2, U(-0.5, 0.5)]), h * U(0.2, 0.4), 6, 0.07, (0, 0.5, 0)))
    heather_sprays(m, tw)
    c, a = picture(m, -0.2, 0.2, 0.0, 0.4, top_light=0.7)
    return finish(c, a, 1.3)


def heather_top():
    seed(16)
    m = Model()
    tw = []
    for k in range(520):
        a, r = U(0, 6.283), 0.175 * math.sqrt(U(0, 1))
        p = np.array([math.cos(a) * r, math.sin(a) * r, U(-0.08, 0) - 1.6 * r * r])
        tw.append(curve(p, (math.cos(a) * r * 4 + U(-0.4, 0.4), math.sin(a) * r * 4 + U(-0.4, 0.4), 1), U(0.05, 0.09), 5, 0.06))
    heather_sprays(m, tw, 0.45, 1100)
    c, a = picture(m, -0.21, 0.21, -0.21, 0.21, top_light=0.0)
    return finish(c, a, 1.2)


def blades(m, n, h, spread, w, c0, c1, lean=0.5, dry=0.0, seg=6, dry_c=('#a08c58', '#d6c490'), base=0.35):
    """Grass blades in arcs, all at once"""
    x = rng.normal(size=n) * spread * base
    z = rng.normal(size=n) * spread * base
    a = U(0, 6.283, n)
    H = h * U(0.45, 1.0, n)
    le = lean * U(0.1, 1.0, n) + np.abs(x) / max(spread, 1e-6) * 0.25
    out = np.stack([np.cos(a), np.zeros(n), np.sin(a) * 0.7], 1)
    out[:, 0] = out[:, 0] * 0.6 + np.sign(x) * 0.4 * (np.abs(x) > spread * 0.15)
    P0 = np.stack([x, np.zeros(n), z], 1)
    ca, cb = shades(*c0, n), shades(*c1, n)
    dr = rng.random(n) < dry
    if dr.any():
        ca[dr], cb[dr] = shades(dry_c[0], dry_c[1], dr.sum()) * 0.7, shades(dry_c[0], dry_c[1], dr.sum())
    yaw = U(-1.2, 1.2, n)
    s = np.stack([np.cos(yaw), np.zeros(n), np.sin(yaw)], 1)
    rows = []
    for i in range(seg + 1):
        t = i / seg
        q = P0 + np.array([0, 1, 0]) * (H * (t - 0.35 * le * t * t))[:, None] + out * (H * le * t * t)[:, None]
        rows.append((q, w * (1 - t ** 2.2) * 0.5 + 0.0002, ca * (1 - t) + cb * t))
    for i in range(seg):
        (q0, w0, k0), (q1, w1, k1) = rows[i], rows[i + 1]
        nn = unit(np.cross(s, q1 - q0))
        self_n = np.repeat(nn[:, None], 3, 1)
        a0, b0, a1, b1 = q0 - s * w0, q0 + s * w0, q1 - s * w1, q1 + s * w1
        m.tris(np.stack([a0, b0, b1], 1), self_n, np.stack([k0, k0, k1], 1), 0.4)
        m.tris(np.stack([a0, b1, a1], 1), self_n, np.stack([k0, k1, k1], 1), 0.4)


def seed_heads(m, n, h, spread, c, size=0.012, open_=0.5):
    for k in range(n):
        x = U(-spread, spread)
        st = curve((x * 0.4, 0, U(-0.05, 0.05)), (x, 1, U(-0.2, 0.2)), h * U(0.8, 1.0), 9, 0.04, (U(-0.4, 0.4), 0, 0))
        m.tube(st, 0.0011, 0.0006, rgb('#a59a5c'), 4)
        q, d = along(st, U(0.76, 1.0, 46))
        m.needles(q, around(d, U(0.2, open_, 46)), size, size * 0.24, shades(c[0], c[1], 46), shades(c[0], c[1], 46))


def grass():
    """A tussock of wavy hair-grass, 0.55 m: very thin arching blades, a few airy seed heads"""
    seed(17)
    m = Model()
    blades(m, 620, 0.42, 0.2, 0.0026, ('#3f5e22', '#5b7d2c'), ('#6f9336', '#93b04e'), 0.9, 0.12)
    seed_heads(m, 9, 0.54, 0.2, ('#a88f62', '#c9b487'))
    c, a = picture(m, -0.28, 0.28, 0.0, 0.56, top_light=0.7)
    return finish(c, a, 1.25, cut=1.7)


def meadow():
    """Broader meadow grass"""
    seed(18)
    m = Model()
    blades(m, 210, 0.5, 0.24, 0.0052, ('#3c6420', '#5a862c'), ('#79a238', '#9cbf52'), 0.7, 0.05)
    blades(m, 160, 0.3, 0.26, 0.0035, ('#3c6420', '#5a862c'), ('#79a238', '#9cbf52'), 0.9, 0.05)
    seed_heads(m, 12, 0.55, 0.22, ('#9a8c58', '#b8a872'), 0.009, 0.3)
    c, a = picture(m, -0.28, 0.28, 0.0, 0.56, top_light=0.7)
    return finish(c, a, 1.2, cut=1.5)


def sedge():
    """Bottle sedge and cotton grass of the marsh, 0.6 m: stiff upright blue-green blades, dead ones between"""
    seed(19)
    m = Model()
    blades(m, 260, 0.58, 0.2, 0.0036, ('#4c6430', '#6a7f3e'), ('#7f9550', '#a3ac64'), 0.35, 0.32)
    for k in range(5):
        x = U(-0.2, 0.2)
        st = curve((x * 0.5, 0, 0), (x, 1, 0), U(0.42, 0.57), 8, 0.03)
        m.tube(st, 0.001, 0.0007, rgb('#7f8a4c'), 4)
        q = np.repeat(st[-1:], 170, 0)
        d = unit(rng.normal(size=(170, 3)) + np.array([0.3, -0.35, 0]))
        m.needles(q, d, U(0.014, 0.028, 170), 0.0016, rgb('#d9d6cc'), rgb('#f1efe8'), 0.1)
    c, a = picture(m, -0.3, 0.3, 0.0, 0.6, top_light=0.7)
    return finish(c, a, 1.25, cut=1.5)


def fern():
    """One frond of a wood fern from above (v = 0 the stalk's foot): feather in feather"""
    seed(20)
    m = Model()
    L = 0.8
    main = curve((0, 0, 0), (0.0, 1, 0), L * 0.97, 24, 0.02, (0.12, 0, 0))
    m.tube(main, 0.004, 0.0012, rgb('#7d8a3c'))
    B, D, N, S = [], [], [], []
    # (sky between the side feathers: seen low over the ground they ran together to a scaly green dome, 2026-12-30)
    for i in range(17):
        t = 0.13 + 0.85 * (i / 16) ** 0.86
        k0 = max(0.0, (t - 0.13) / 0.85)
        w = 0.27 * min(1.0, 0.55 + 2.2 * k0) * (1 - k0) ** 0.75 + 0.012      # widest a quarter up, then a long point
        p, d = along(main, t)
        for s in (-1, 1):
            a = 1.32 - 0.5 * t
            dd = np.array([s * math.sin(a), math.cos(a), U(-0.12, 0.05)])
            pin = curve(p, dd, w * U(0.88, 1.05), 8, 0.02, (0, 0.22, -0.12))
            m.tube(pin, 0.0014, 0.0005, rgb('#7d9440'), 3)
            k = max(5, int(w / 0.0105))
            for j in range(k):
                q, dq = along(pin, (j + 0.6) / k)
                for s2 in (-1, 1):
                    pe = np.array([-dq[1], dq[0], 0]) * s2
                    B.append(q); D.append(pe + dq * 0.6); N.append((U(-0.2, 0.2), U(-0.1, 0.3), 1)); S.append(0.0150 * (1.0 - 0.62 * (j / k) ** 1.5) * min(1, 0.4 + w / 0.18))
    n = len(B); S = np.array(S)
    m.leaves(np.array(B), np.array(D), np.array(N), S, S * 0.62, shades('#446426', '#82a04a', n, 0.16), profile='oval', teeth=0.16, steps=5, fold=0.1, curl=0.1)
    c, a = picture(m, -0.26, 0.26, 0.0, 0.8)
    return finish(c, a, 1.2)


def crowberry():
    """Crowberry, 0.4 x 0.2 m: low mats of thin shoots with tiny dark needle leaves"""
    seed(21)
    m = Model()
    for k in range(210):
        x = U(-0.18, 0.18)
        st = curve((x * 0.8, 0, U(-0.1, 0.1)), (x * 2 + U(-0.6, 0.6), 1, U(-0.6, 0.6)), U(0.09, 0.2) * (1 - 11 * x * x), 8, 0.09, (0, 0.5, 0))
        m.tube(st, 0.0012, 0.0007, rgb('#7a4a34'), 4)
        n = 110
        q, d = along(st, U(0.1, 1, n))
        m.needles(q, around(d, U(0.7, 1.35, n)), 0.0085, 0.0025, shades('#2c4a20', '#43672c', n), shades('#567c34', '#86a850', n))
        if rng.random() < 0.12:
            m.balls(along(st, U(0.4, 0.9, 2))[0] + np.array([0, 0, 0.006]), 0.0035, rgb('#14131a'), 6)
    c, a = picture(m, -0.2, 0.2, 0.0, 0.2, top_light=0.7)
    return finish(c, a, 1.4)


def bog_shrub():
    """Marsh tea and bog bilberry, 0.5 m: open, upright, narrow leaves rolled at the edge"""
    seed(22)
    m = Model()
    shrub(m, 30, 0.44, 0.19, ('lance', 0.24), 0.0115, 0.034, ('#3c5a26', '#6f8a40', '#8d6a34'), '#7c5636', branch=5, stalk=0.002, fold=-0.3, curl=0.25, steps=5, nz=0.5, out=(0.4, 1.4), through=0.15)
    c, a = picture(m, -0.25, 0.25, 0.0, 0.5, top_light=0.7)
    return finish(c, a, 1.35)


def low_top(m, n, r, ln, draw):
    for k in range(n):
        a, q = k * 2.39996, r * math.sqrt((k + 0.5) / n) * U(0.96, 1.04)
        p = np.array([math.cos(a) * q, math.sin(a) * q, U(-0.05, 0.0) - 1.2 * q * q])
        b = U(0, 6.283)
        draw(m, curve(p, (math.cos(b), math.sin(b), U(0.4, 1.5)), U(*ln), 5, 0.12))


def lingon_top():
    """Lingonberry from above, 0.4 m across"""
    seed(27)
    m = Model()
    tw = []
    low_top(m, 330, 0.175, (0.03, 0.06), lambda m, c: tw.append(c))
    leafy_twigs(m, tw, ('oval', 0.55), 0.0085, 0.018, ('#24451a', '#4a7228', '#7d9a45'), twig_c='#7a5a3a', r=0.001, stalk=0.001, fold=-0.15, curl=0.12, steps=5, nz=1.7, out=(0.5, 1.1), through=0.15)
    at = np.array([t[-1] for t in tw if rng.random() < 0.09])
    m.balls(at + (0, 0, 0.008), 0.0042, rgb('#b3121c') * U(0.8, 1.3, (len(at), 1)), 6)
    c, a = picture(m, -0.2, 0.2, -0.2, 0.2, top_light=0.0)
    return finish(c, a, 1.3)


def crow_top():
    """Crowberry from above, 0.42 m across: a mat of thin leafy shoots"""
    seed(28)
    m = Model()

    def shoot(m, st):
        m.tube(st, 0.0012, 0.0007, rgb('#7a4a34'), 4)
        n = 46
        q, d = along(st, U(0.1, 1, n))
        m.needles(q, around(d, U(0.7, 1.35, n)), 0.0085, 0.0025, shades('#2c4a20', '#43672c', n), shades('#567c34', '#86a850', n))
    low_top(m, 620, 0.19, (0.04, 0.08), shoot)
    c, a = picture(m, -0.21, 0.21, -0.21, 0.21, top_light=0.0)
    return finish(c, a, 1.35, cut=1.4)


def moss_fringe():
    """Feather moss and haircap moss from the side, 0.3 x 0.1 m: a soft low fringe that breaks the smooth ground"""
    seed(23)
    m = Model()
    for k in range(420):
        x = U(-0.145, 0.145)
        h = U(0.02, 0.09) * (1 - 45 * max(0, abs(x) - 0.04) ** 2)
        st = curve((x, 0, U(-0.04, 0.04)), (U(-0.6, 0.6), 1, U(-0.4, 0.4)), max(0.012, h), 6, 0.1)
        n = 60
        q, d = along(st, U(0, 1, n))
        t = U(0, 1, 1)[0]
        c = (rgb('#4c6e1e') * (1 - t) + rgb('#8ea83a') * t)
        m.needles(q, around(d, U(0.5, 1.1, n)), 0.0065, 0.0014, c * 0.6, c * U(0.9, 1.35, (n, 1)))
    c, a = picture(m, -0.15, 0.15, 0.0, 0.1, top_light=0.8)
    return finish(c, a, 1.3, cut=1.5)


def feather(m, st, wide, gap, old, new, leaf=0.0045, thin=0.0011, flat=0.25, per=2600):
    """One feather moss shoot along the line st: side branches in two rows, each wrapped in tiny leaves, lighter at the tip"""
    ln = np.linalg.norm(np.diff(st, axis=0), axis=1).sum()
    c0, c1 = rgb(old), rgb(new)

    def dress(pts, a, b):
        n = max(6, int(np.linalg.norm(np.diff(pts, axis=0), axis=1).sum() * per))
        t = U(0, 1, n)
        q, d = along(pts, t)
        mix = (a + (b - a) * t)[:, None]
        c = (c0 * (1 - mix) + c1 * mix) * U(0.8, 1.25, (n, 1))
        m.needles(q, around(d, U(0.3, 0.8, n)), leaf * U(0.7, 1.2, n), thin, c * 0.6, c)

    dress(st, 0.1, 0.9)
    k = int(ln / gap)
    for i in range(k):
        t = (i + 0.5) / k
        p, d = along(st, t)
        side = unit(np.cross(d, np.array([0.0, 0.0, 1.0])))
        reach = wide * (0.25 + 0.75 * math.sin(math.pi * min(1.0, 0.18 + t * 0.82)) ** 0.7)
        for s in (-1, 1):
            out = d * U(0.45, 0.75) + side * s + np.array([0, 0, U(-flat, flat)])
            dress(curve(p, out, reach * U(0.8, 1.1), 4, 0.05, tuple(d * 0.5)), t * 0.6, 0.35 + t * 0.65)


def moss_sprigs():
    """What the moss is built of (TvUndergrowth.Moss): stair-step moss and big red stem moss lying over each other (0.12 m,
    from above), one shoot of it (0.08 m), a tuft of fork moss from the side (0.08 m), haircap moss stars from above (0.1 m)"""
    seed(51)
    m = Model()
    # shoots lying every way over each other, the lower ones in the shade of the upper; no middle and no round outline
    n = 58
    for k in range(n):
        lift = k / (n - 1)
        a, r = U(0, 6.283), 0.045 * math.sqrt(U(0, 1))
        ln, b = U(0.022, 0.036), a + U(-1.9, 1.9)
        x, y = math.cos(a) * r - math.cos(b) * ln * 0.5, 0.06 + math.sin(a) * r - math.sin(b) * ln * 0.5
        st = curve((x, y, 0.022 * lift), (math.cos(b), math.sin(b), 0.45), ln, 8, 0.06, (0, 0, -0.5))
        dark = 0.35 + 0.65 * lift
        old, new = ('#27380f', '#2c4214', '#223410')[k % 3], ('#a3ba48', '#b3bd55', '#8dab3e')[k % 3]
        first = len(m.c)
        feather(m, st, U(0.0048, 0.0068), 0.0027, old, new, leaf=0.0019, thin=0.0009, per=4200)
        for q in range(first, len(m.c)):
            m.c[q] = m.c[q] * dark
    a_ = small(m, -0.06, 0.06, 0.0, 0.12, 1.5, top_light=0.1)
    seed(52)
    m = Model()
    st = curve((0, 0.0, 0), (0.05, 1, 0), 0.076, 9, 0.05)
    m.tube(st, 0.0009, 0.0005, rgb('#7c3f22'), 4)
    feather(m, st, 0.022, 0.0052, '#2c4214', '#b0c050', leaf=0.0026, thin=0.0011, per=3600)
    for s in (-1, 1):
        p, d = along(st, 0.1)
        feather(m, curve(p, (s * 0.55, 1, 0.1), 0.05, 7, 0.05), 0.013, 0.0048, '#2c4214', '#9fb448', leaf=0.0026, thin=0.0011, per=3600)
    b_ = small(m, -0.04, 0.04, 0.0, 0.08, 1.3, top_light=0.3)
    seed(53)
    m = Model()
    for k in range(75):
        x = U(-0.022, 0.022)
        st = curve((x, 0, U(-0.015, 0.015)), (x * 14 + U(-0.2, 0.2), 1, U(-0.4, 0.4)), U(0.03, 0.052), 5, 0.07)
        n = 46
        q, d = along(st, U(0.05, 1, n))
        t = U(0, 1)
        c = rgb('#4d6a1f') * (1 - t) + rgb('#a2b24c') * t
        # long thin leaves all swept to one side
        m.needles(q, unit(around(d, U(0.2, 0.7, n)) + np.array([0.45, 0.1, 0])), 0.011, 0.0011, c * 0.5, c * U(0.9, 1.4, (n, 1)), bend=0.004)
    c_ = small(m, -0.034, 0.046, 0.0, 0.08, 1.35)
    seed(54)
    m = Model()
    for k in range(46):
        a, r = k * 2.4 + U(-0.3, 0.3), 0.043 * math.sqrt((k + 0.5) / 46)
        p = np.array([math.cos(a) * r, 0.05 + math.sin(a) * r, U(0, 0.03)])
        up = unit(np.array([U(-0.4, 0.4), U(-0.4, 0.4), 1.0]))
        for ring, (an, ln, c0, c1) in enumerate(((1.35, 0.0098, '#3c5a1c', '#5f7f2c'), (1.0, 0.0082, '#4c6e22', '#7f9c3a'), (0.55, 0.0055, '#6d8a30', '#b0bd58'))):
            n = 11 - ring * 2
            q = np.repeat((p + up * 0.003 * ring)[None], n, 0)
            m.needles(q, around(np.repeat(up[None], n, 0), np.full(n, an)), ln, 0.0019, rgb(c0), rgb(c1) * U(0.85, 1.2, (n, 1)))
    return four([a_, b_, c_, small(m, -0.05, 0.05, 0.0, 0.1, 1.25, top_light=0.1)])


def lichen_bush(m, p, d, ln, r, depth, spread=0.75):
    """Reindeer lichen: hollow grey-white branches that fork again and again, the finest tips bent over"""
    st = curve(p, d, ln, 3, 0.10)
    t = depth / 5
    m.tube(st, r, r * 0.8, rgb('#6f7a5a') * t + rgb('#c9cfb4') * (1 - t), 4)
    if depth == 0:
        return
    for k in range(2 if U(0, 1) < 0.6 else 3):
        lichen_bush(m, st[-1], around(unit(st[-1] - st[-2]), U(0.35, spread + 0.25)), ln * U(0.62, 0.85), r * 0.74, depth - 1, spread)


def lichen_sprigs():
    """Reindeer lichen (TvUndergrowth.Lichen): two cushions from above (0.12 m), two bushes from the side (0.086 m)"""
    out = []
    for n in (61, 62):
        seed(n)
        m = Model()
        for k in range(110):
            a, r = k * 2.4 + U(-0.4, 0.4), 0.046 * math.sqrt((k + 0.5) / 110)
            lichen_bush(m, (math.cos(a) * r, 0.06 + math.sin(a) * r, 0.016 * (1 - (r / 0.05) ** 2)), (math.cos(a) * r * 14, math.sin(a) * r * 14, 1), U(0.006, 0.009), 0.0013, 4)
        out.append(small(m, -0.06, 0.06, 0.0, 0.12, 1.0, top_light=0.1))
    for n in (63, 64):
        seed(n)
        m = Model()
        for k in range(13):
            x = U(-0.014, 0.014)
            lichen_bush(m, (x, 0, U(-0.01, 0.01)), (x * 22, 1, U(-0.3, 0.3)), U(0.011, 0.016), 0.0014, 5, 0.6)
        out.append(small(m, -0.043, 0.043, 0.0, 0.086, 1.2))
    return four(out)


def dry_branch(m, p, d, ln, r, needles, forks=6, wander=0.09, grey=None):
    """A dead branch with its twigs, part of the needles left on it, brown"""
    st = curve(p, d, ln, 9, wander)
    m.tube(st, r, r * 0.35, rgb(grey or '#6a594a') * U(0.8, 1.2), 5)
    for k in range(forks):
        q, e = along(st, U(0.15, 0.97))
        tw = curve(q, around(e, U(0.5, 1.1)) * np.array([1, 1, 0.35]), ln * U(0.12, 0.4), 6, wander * 1.3)
        m.tube(tw, r * 0.4, r * 0.18, rgb(grey or '#6f5c4a') * U(0.8, 1.2), 4)
        for j in range(3):
            q2, e2 = along(tw, U(0.25, 1.0))
            t2 = curve(q2, around(e2, U(0.4, 0.9)) * np.array([1, 1, 0.4]), ln * U(0.05, 0.14), 4, wander)
            m.tube(t2, r * 0.2, r * 0.12, rgb(grey or '#5d4d3f') * 0.9, 3)
            if needles:
                for line in (tw, t2):
                    n = int(np.linalg.norm(np.diff(line, axis=0), axis=1).sum() * 700 * U(0.2, 1.3))
                    if n > 1:
                        w, f = along(line, U(0.05, 1, n))
                        c = shades('#5a4326', '#a3763f' if U(0, 1) < 0.75 else '#66763a', n, 0.2)
                        m.needles(w, around(f, U(0.6, 1.1, n)), 0.016, 0.0019, c * 0.7, c)


def slash():
    """What the harvester leaves (1.6 m, from above): tops and branches thrown over each other, brown needles still on many"""
    seed(71)
    m = Model()
    for k in range(52):
        a, r = U(0, 6.283), 0.55 * math.sqrt(U(0, 1))
        b = U(0, 6.283)
        ln = U(0.45, 0.95)
        p = np.array([math.cos(a) * r - math.cos(b) * ln * 0.5, 0.8 + math.sin(a) * r - math.sin(b) * ln * 0.5, k * 0.007])
        p[0], p[1] = np.clip(p[0], -0.72, 0.72), np.clip(p[1], 0.08, 1.52)
        dry_branch(m, p, (math.cos(b), math.sin(b), 0.02), ln * 0.8, U(0.006, 0.016), k % 4 != 0, 7)
    c, a = picture(m, -0.8, 0.8, 0.0, 1.6, top_light=0.1)
    return finish(c, a, 1.35, cut=1.6)


def dead_twigs():
    """The bare lower branches of a spruce, seen from the side; they leave the trunk at the middle of the left edge"""
    seed(72)
    m = Model()
    for k, (y, d) in enumerate(((0.52, (1, 0.12, 0)), (0.47, (1, -0.16, 0.2)), (0.5, (1, 0.35, -0.2)))):
        dry_branch(m, (0, y, 0.02 * k), d, (0.92, 0.75, 0.6)[k], 0.0095, False, 13, 0.07, '#8d867b')
    c, a = picture(m, 0.0, 1.0, 0.0, 1.0)
    return finish(c, a, 1.3, cut=1.9)


def fallen_leaves():
    """Leaves on the ground, 1.0 x 0.5 m each: birch and aspen in the lower half, beech and oak in the upper"""
    out = Image.new('RGBA', (SIZE, SIZE))
    for half in (0, 1):
        seed(73 + half)
        m = Model()
        n = 95 if half == 0 else 70          # (more of them ran together to one orange patch, 2026-12-30)
        a, r = U(0, 6.283, n), np.sqrt(U(0, 1, n))
        at = np.stack([np.cos(a) * r * 0.45, 0.25 + np.sin(a) * r * 0.21, U(0, 0.03, n)], 1)
        b = U(0, 6.283, n)
        d = np.stack([np.cos(b), np.sin(b), U(-0.3, 0.3, n)], 1)
        up = np.stack([U(-0.45, 0.45, n), U(-0.45, 0.45, n), np.ones(n)], 1)
        if half == 0:
            ln, c = U(0.032, 0.046, n), shades('#4d3a26', '#9c7a40', n, 0.22)
            m.leaves(at, d, up, ln, ln * 0.8, c, profile='egg', teeth=0.07, steps=8, fold=0.2, curl=0.35)
        else:
            ln, c = U(0.055, 0.085, n), shades('#452f20', '#86603c', n, 0.22)
            m.leaves(at, d, up, ln, ln * 0.6, c, profile='oval', teeth=0.05, steps=9, fold=0.3, curl=0.5)
        nn = 200
        at = np.stack([U(-0.45, 0.45, nn), U(0.05, 0.45, nn), U(0, 0.01, nn)], 1)
        w = U(0, 6.283, nn)
        m.needles(at, np.stack([np.cos(w), np.sin(w), np.zeros(nn)], 1), 0.03, 0.0022, rgb('#5a4028'), rgb('#8a6238'))
        c, al = picture(m, -0.5, 0.5, -0.25, 0.75, top_light=0.1)
        img = finish(c, al, 1.0, cut=1.1).crop((0, SIZE // 4, SIZE, SIZE // 4 * 3))
        out.paste(img, (0, SIZE // 2 if half == 0 else 0))
    return out


def herbs():
    """Small forest herbs from above, 0.35 m: wood sorrel, may lily, chickweed wintergreen with its white stars"""
    seed(24)
    m = Model()
    for k in range(95):          # wood sorrel: three heart leaves
        a, r = U(0, 6.283), 0.15 * math.sqrt(U(0, 1))
        p = np.array([math.cos(a) * r, math.sin(a) * r, U(0.0, 0.03)])
        t0 = U(0, 6.283)
        an = t0 + np.arange(3) * 2.094
        s = U(0.013, 0.02)
        m.leaves(np.repeat(p[None], 3, 0), np.stack([np.cos(an), np.sin(an), np.full(3, -0.15)], 1), (0, 0, 1), s, s * 1.15, shades('#4c7a22', '#7ca53e', 3), profile='heart', steps=6, fold=0.25, curl=0.15)
    for k in range(12):          # may lily: one or two broad shining leaves
        a, r = U(0, 6.283), 0.14 * math.sqrt(U(0, 1))
        p = np.array([math.cos(a) * r, math.sin(a) * r, 0.045])
        b = U(0, 6.283)
        m.leaves(np.repeat(p[None], 2, 0), np.array([[math.cos(b), math.sin(b), -0.1], [math.cos(b + 2.6), math.sin(b + 2.6), 0.1]]), (0, 0, 1), U(0.045, 0.06), 0.036, shades('#38661d', '#669434', 2), profile='heart', steps=8, fold=0.2, curl=0.15)
    for k in range(6):           # chickweed wintergreen: a whorl of leaves and a white star
        a, r = U(0, 6.283), 0.14 * math.sqrt(U(0, 1))
        p = np.array([math.cos(a) * r, math.sin(a) * r, 0.06])
        an = U(0, 6) + np.arange(6) * 1.047
        m.leaves(np.repeat(p[None], 6, 0), np.stack([np.cos(an), np.sin(an), np.full(6, 0.0)], 1), (0, 0, 1), U(0.025, 0.036, 6), 0.013, shades('#4a7a26', '#7aa23c', 6), profile='lance', steps=6)
        an = an[0] + np.arange(7) * 0.8976
        m.leaves(np.repeat(p[None] + (0, 0, 0.02), 7, 0), np.stack([np.cos(an), np.sin(an), np.full(7, 0.1)], 1), (0, 0, 1), 0.009, 0.0055, rgb('#eeeee6'), profile='oval', steps=4)
    c, a = picture(m, -0.175, 0.175, -0.175, 0.175, top_light=0.0)
    return finish(c, a, 1.2)


def juniper():
    """A juniper shoot (the branch grows up): short stiff blue-green needles standing out in threes"""
    seed(25)
    m = Model()
    main = curve((0, 0, 0), (0, 1, 0), 0.40, 10, 0.05)
    tw = [main]
    for k in range(38):
        at = U(0.02, 0.92)
        p, d = along(main, at)
        s = rng.choice([-1, 1])
        b = curve(p, d * 0.9 + np.array([s * U(0.6, 1.3), 0, U(-0.6, 0.6)]), U(0.11, 0.24) * (1.0 - 0.68 * at ** 1.5), 6, 0.07, (0, 0.6, 0))
        tw.append(b)
        for j in range(3):
            q, dq = along(b, U(0.2, 0.8))
            tw.append(curve(q, dq + np.array([U(-0.8, 0.8), 0.2, U(-0.6, 0.6)]), U(0.04, 0.08), 4, 0.06, (0, 0.5, 0)))
    for pts in tw:
        ln = np.linalg.norm(np.diff(pts, axis=0), axis=1).sum()
        m.tube(pts, 0.0018, 0.001, rgb('#7a5a40'), 4)
        n = int(ln * 1500)
        q, d = along(pts, U(0, 1, n))
        m.needles(q, around(d, U(0.8, 1.25, n)), U(0.008, 0.013, n), 0.0021, shades('#38572e', '#4c6e3e', n), shades('#70965a', '#98b27e', n))
    c, a = picture(m, -0.23, 0.23, 0.0, 0.46)
    return finish(c, a, 1.4, cut=1.4)


def flowers():
    """A meadow's flowers among grass, 0.5 m: yarrow, buttercup, bluebell"""
    seed(26)
    m = Model()
    blades(m, 150, 0.32, 0.22, 0.0035, ('#3c6420', '#5a862c'), ('#79a238', '#9cbf52'), 0.8, 0.05)
    for k in range(16):
        x = U(-0.2, 0.2)
        st = curve((x * 0.6, 0, U(-0.08, 0.08)), (x, 1, U(-0.2, 0.2)), U(0.25, 0.48), 8, 0.05)
        m.tube(st, 0.0012, 0.0008, rgb('#66823a'), 4)
        top = st[-1]
        kind = k % 3
        if kind == 0:
            q = top + rng.normal(size=(60, 3)) * (0.02, 0.004, 0.02)
            m.balls(q, 0.0035, shades('#d9d6c8', '#f2f0e6', 60, 0.05), 6)
        elif kind == 1:
            an = np.arange(5) * 1.2566
            m.leaves(np.repeat(top[None], 5, 0), np.stack([np.cos(an), np.full(5, 0.35), np.sin(an)], 1), (0, 0.6, 1), 0.0125, 0.012, rgb('#e2b81a'), profile='round', steps=5)
        else:
            for j in range(4):
                q, d = along(st, 1 - 0.09 * j)
                b = unit(np.array([U(-1, 1), -0.8, U(0, 0.6)]))
                bp = q + np.array([b[0] * 0.012, 0, 0.006])
                m.leaves(np.repeat(bp[None], 5, 0), around(np.repeat(b[None], 5, 0), np.full(5, 0.4)), (0, 0.2, 1), 0.017, 0.009, shades('#5a5fae', '#8286cc', 5), profile='oval', steps=5)
    c, a = picture(m, -0.25, 0.25, 0.0, 0.5, top_light=0.7)
    return finish(c, a, 1.2, cut=1.4)


def fireweed():
    """Fireweed of the clear-cuts, 1.2 m high: upright stems with narrow leaves all round and a pink spire on top"""
    seed(31)
    m = Model()
    blades(m, 60, 0.4, 0.3, 0.005, ('#3c6420', '#5a862c'), ('#79a238', '#a8a45a'), 0.7, 0.2)
    for k in range(11):
        x = (k - 5) * 0.062 + U(-0.02, 0.02)
        st = curve((x * 0.9, 0, U(-0.15, 0.15)), (x * 0.5, 1, U(-0.1, 0.1)), U(0.8, 1.17), 14, 0.025)
        m.tube(st, 0.0035, 0.0012, rgb('#8a5a48'), 5)
        q, d = along(st, np.linspace(0.12, 0.72, 44))
        dr = around(d, U(0.7, 1.15, 44))
        m.leaves(q, dr, d * 0.4 + np.array([0, 0.2, 1.0]), 0.12 * np.linspace(1.05, 0.6, 44), 0.026, shades('#3f6a2a', '#6d9440', 44, 0.1), vein=rgb('#a9b878'), profile='lance', fold=0.15, curl=0.35, steps=6)
        n = 42
        t = np.linspace(0.73, 0.94, n)
        q, d = along(st, t)
        dr = around(d, np.linspace(1.5, 0.9, n))
        p = q + dr * np.linspace(0.024, 0.008, n)[:, None]
        for j in range(4):                                      # four petals to a flower
            m.leaves(p, unit(dr * 0.6 + rng.normal(size=(n, 3)) * 0.8), dr, np.linspace(0.019, 0.011, n), 0.014, shades('#a8347c', '#d468a8', n, 0.1), profile='round', steps=4, through=0.4)
        q, d = along(st, U(0.93, 1, 16))
        m.needles(q, around(d, U(0.3, 0.9, 16)), 0.018, 0.0035, rgb('#8a2f5c'), rgb('#a8446f'))
    c, a = picture(m, -0.4, 0.4, 0.0, 1.2, top_light=0.7)
    return finish(c, a, 1.25, cut=1.4)


def nettle():
    """Stinging nettle, 1.1 m: straight unbranched stems close together, pairs of dark toothed leaves, each pair across the
    one below, and thin greenish tassels hanging from under the upper ones"""
    seed(36)
    m = Model()
    for k in range(12):
        x = (k - 5.5) * 0.06 + U(-0.025, 0.025)
        st = curve((x * 0.9, 0, U(-0.15, 0.15)), (x * 0.45, 1, U(-0.1, 0.1)), U(0.72, 1.07), 14, 0.02)
        m.tube(st, 0.0036, 0.0014, rgb('#6d7a3c'), 5)
        pairs = 13
        for j in range(pairs):
            f = j / (pairs - 1)
            p, d = along(st, 0.16 + 0.82 * f)
            a = k * 1.3 + j * 1.571
            for e in (0, 3.1416):
                out = np.array([math.cos(a + e), 0.25 + 0.35 * f, math.sin(a + e)])
                pt = curve(p, out, 0.03 * (1.1 - 0.6 * f), 4, 0.03)
                m.tube(pt, 0.0011, 0.0009, rgb('#7d8a48'), 3)
                l = 0.125 * (1.0 - 0.55 * f ** 1.5) * U(0.88, 1.12)
                m.leaves(pt[-1][None], (out + np.array([0, -0.35, 0]))[None], np.array([[0.1, 0.75, 0.7]]), l, l * 0.6, shades('#2f5420', '#567c34', 1, 0.1),
                         vein=rgb('#7f9a56'), profile='egg', teeth=0.16, steps=13, fold=0.2, curl=0.35)
                if f > 0.4 and f < 0.95:
                    for q in range(3):
                        tas = curve(p, (math.cos(a + e + q * 0.7 - 0.7), 0.1, math.sin(a + e + q * 0.7 - 0.7)), U(0.035, 0.06), 6, 0.04, (0, -1.6, 0))
                        m.balls(tas[1:], 0.0028, shades('#98a662', '#b4bd80', len(tas) - 1, 0.08), 5)
    c, a = picture(m, -0.4, 0.4, 0.0, 1.1, top_light=0.7)
    return finish(c, a, 1.25, cut=1.3)


def raspberry():
    """Wild raspberry, 1 m: arching prickly canes, leaves of three or five toothed leaflets, a few red berries"""
    seed(32)
    m = Model()
    B, D, N, L, R = [], [], [], [], []
    for k in range(17):
        x = U(-0.3, 0.3)
        st = curve((x * 0.7, 0, U(-0.2, 0.2)), (x * 1.2, 1, U(-0.3, 0.3)), U(0.6, 1.0), 14, 0.05, (np.sign(x) * 0.5, -0.5, 0))
        m.tube(st, 0.0035, 0.0015, rgb('#8d6a48'), 5)
        for j in range(15):
            p, d = along(st, 0.12 + 0.86 * j / 14)
            b = around(d[None], np.array([U(0.8, 1.3)]))[0] + np.array([0, 0.15, 0.25])
            pt = curve(p, b, U(0.05, 0.085), 4, 0.05, (0, -0.2, 0))
            m.tube(pt, 0.0011, 0.0008, rgb('#8f8a4c'), 3)
            q, dq = pt[-1], unit(pt[-1] - pt[-2])
            up = np.array([U(-0.35, 0.35), U(0.2, 0.7), 1])
            sd = unit(np.cross(dq, up))
            for (f, side, l) in ((0.0, 0, 0.072), (-0.012, 1, 0.056), (-0.012, -1, 0.056)):
                B.append(q + dq * f); D.append(dq * (1 if side == 0 else 0.35) + sd * side); N.append(up); L.append(l * U(0.85, 1.15))
            if rng.random() < 0.09:
                R.append(q + np.array([0, -0.01, 0.03]))
    n = len(B); L = np.array(L)
    m.leaves(np.array(B), np.array(D), np.array(N), L, L * 0.66, shades('#38591f', '#658a38', n, 0.12), vein=shades('#7d9a4c', '#93ac60', n), profile='egg', teeth=0.09, steps=11, fold=0.18, curl=0.25)
    for r in R:
        m.balls(r + rng.normal(size=(16, 3)) * 0.0045, 0.0036, shades('#b3202c', '#d23c40', 16, 0.08), 6)
    c, a = picture(m, -0.5, 0.5, 0.0, 1.0, top_light=0.7)
    return finish(c, a, 1.3)


def reed():
    """Common reed at the water's edge, 1.9 m: straight stalks, long leaves all blown a little one way, brown plumes"""
    seed(33)
    m = Model()
    for k in range(30):
        x = U(-0.42, 0.42)
        h = U(1.2, 1.78)
        st = curve((x, 0, U(-0.2, 0.2)), (U(-0.07, 0.07), 1, U(-0.07, 0.07)), h, 14, 0.012)
        m.tube(st, 0.0045, 0.002, rgb('#a89a5c') if k % 3 == 0 else rgb('#8a9a50'), 5)
        n = 9
        t = np.linspace(0.18, 0.9, n) + U(-0.03, 0.03, n)
        for j in range(n):
            p, d = along(st, t[j])
            s = 1 if (j + k) % 2 else -1
            lf = curve(p, (s * 0.55 + 0.15, 1.0, U(-0.5, 0.5)), U(0.26, 0.42), 9, 0.03, (0.3 + s * 0.6, -0.9, 0))
            w = np.sin(np.pi * np.linspace(0.12, 1, 10) ** 0.6)[:, None] * 0.0105
            tg = unit(np.gradient(lf, axis=0))
            sd = unit(np.cross(tg, np.array([0.1, 0.2, 1.0])))
            nn = np.cross(sd, tg)
            nn *= np.sign(nn[:, 2:3] + 1e-6)
            a_, b_ = lf - sd * w, lf + sd * w
            c = shades('#5c7c34', '#94ab54', 1, 0.12)[0]
            if rng.random() < 0.12:
                c = rgb('#b8a468')
            m.tris(np.concatenate([np.stack([a_[:-1], b_[:-1], b_[1:]], 1), np.stack([a_[:-1], b_[1:], a_[1:]], 1)]),
                   np.concatenate([np.stack([nn[:-1], nn[:-1], nn[1:]], 1), np.stack([nn[:-1], nn[1:], nn[1:]], 1)]), c, 0.45)
        if k % 2 == 0:
            q, d = along(st, U(0.9, 1.0, 260))
            q = q + np.array([0.02, 0, 0])
            m.needles(q, d * 0.8 + rng.normal(size=(260, 3)) * 0.33 + np.array([0.35, 0, 0]), U(0.03, 0.075, 260), 0.003, rgb('#6f5644'), shades('#8f7560', '#b39c84', 260))
    c, a = picture(m, -0.68, 0.68, 0.0, 1.9, top_light=0.75)
    return finish(c, a, 1.25, cut=1.4)


def bracken():
    """One frond of bracken from above, 1 x 1 m: a broad triangle, three times feathered"""
    seed(34)
    m = Model()
    main = curve((0, 0, 0), (0.0, 1, 0), 0.97, 24, 0.015, (0.05, 0, 0))
    m.tube(main, 0.005, 0.0014, rgb('#8a8a44'))
    # (side fronds with sky between them, each a row of long toothed leaflets: a fine mist of tiny ones became one big leaf
    # a few metres off, 2026-12-23)
    B, D, N, S = [], [], [], []
    for i in range(11):
        k0 = i / 10
        t = 0.2 + 0.78 * k0 ** 0.8
        w = 0.47 * (1 - k0) ** 0.85 + 0.025
        p, d = along(main, t)
        for s in (-1, 1):
            a = 1.2 - 0.45 * k0
            side = curve(p, (s * math.sin(a), math.cos(a), U(-0.1, 0.05)), w * U(0.9, 1.05), 12, 0.012, (0, 0.3, -0.15))
            m.tube(side, 0.0024, 0.0007, rgb('#8a9648'), 3)
            nn = max(5, int(w / 0.021))
            for j in range(nn):
                kk = (j + 0.5) / nn
                q, dq = along(side, 0.05 + 0.95 * kk)
                for s2 in (-1, 1):
                    B.append(q); D.append(np.array([-dq[1], dq[0], U(-0.1, 0.1)]) * s2 + dq * 0.5)
                    N.append((U(-0.25, 0.25), U(-0.1, 0.3), 1)); S.append((0.043 * (1 - kk) ** 0.55 + 0.008) * min(1, 0.35 + w / 0.3) * U(0.9, 1.08))
    n = len(B); S = np.array(S)
    m.leaves(np.array(B), np.array(D), np.array(N), S, S * 0.36, shades('#4b6829', '#869f4a', n, 0.16), profile='oval', teeth=0.25, steps=9, fold=0.15, curl=0.12)
    c, a = picture(m, -0.5, 0.5, 0.0, 1.0)
    return finish(c, a, 1.2)


def horsetail():
    """Wood horsetail, 0.4 m: thin stems, each with whorls of fine drooping branches and air between them, in damp spruce
    forest (few stems and clear whorls: a close mist of them became green curtains, 2026-12-23)"""
    seed(35)
    m = Model()
    for k in range(8):
        x = -0.175 + 0.05 * k + U(-0.015, 0.015)
        tall = U(0.2, 0.39)
        st = curve((x, 0, U(-0.1, 0.1)), (U(-0.18, 0.18), 1, U(-0.1, 0.1)), tall, 12, 0.03)
        m.tube(st, 0.0026, 0.0013, rgb('#8c9660'), 5)
        n = int(5 + tall * 8)
        green = U(0.8, 1.12)
        for j in range(n):
            f = j / (n - 1)
            p, d = along(st, 0.34 + 0.64 * f)
            nb = int(U(7, 10))
            l = tall * 0.17 * (1.1 - 0.85 * f)
            for e in range(nb):
                a = e / nb * 6.283 + j * 0.7
                br = curve(p, (math.cos(a), 0.55, math.sin(a)), l * U(0.8, 1.2), 6, 0.03, (0, -1.5, 0))
                m.tube(br, 0.0019, 0.001, shades('#64902f', '#94b953', 1)[0] * green, 3)
                q, dq = along(br, U(0.35, 0.95, 3))
                m.needles(q, dq + rng.normal(size=(3, 3)) * 0.4 + np.array((0, -0.5, 0)), 0.013, 0.0017, rgb('#6f9b38') * green, rgb('#9cc05e') * green)
    c, a = picture(m, -0.21, 0.21, 0.0, 0.42, top_light=0.7)
    return finish(c, a, 1.1, cut=1.8)


# name: (tile number in TvAtlas, painter)
TILES = {
    'pine': (5, pine_needles), 'spruce': (6, spruce_spray), 'birch': (7, birch_leaves), 'broad': (8, broad_leaves),
    'bilberry': (9, bilberry), 'grass': (10, grass), 'fern': (11, fern), 'heather': (12, heather), 'lingonberry': (16, lingonberry),
    'sedge': (17, sedge), 'juniper': (18, juniper), 'flowers': (19, flowers), 'bilberrytop': (33, bilberry_top),
    'heathertop': (37, heather_top), 'sprigslow': (40, sprigs_low), 'sprigshigh': (63, sprigs_high),
    'sprucehang': (48, spruce_hang), 'rowan': (49, rowan_leaves), 'crowberry': (50, crowberry), 'bogshrub': (51, bog_shrub),
    'mosssprigs': (24, moss_sprigs), 'lichensprigs': (39, lichen_sprigs), 'slash': (36, slash), 'deadtwigs': (15, dead_twigs), 'leaves': (13, fallen_leaves), 'mossfringe': (52, moss_fringe), 'herbs': (53, herbs), 'meadow': (54, meadow), 'lingontop': (55, lingon_top), 'crowtop': (56, crow_top),
    'fireweed': (57, fireweed), 'nettle': (47, nettle), 'raspberry': (58, raspberry), 'reed': (59, reed), 'bracken': (60, bracken), 'horsetail': (61, horsetail),
}


def paint(name):
    return name, TILES[name][1]()


if __name__ == '__main__':
    from multiprocessing import get_context
    path, which = sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else 'all'
    prev = sys.argv[3] if len(sys.argv) > 3 else None
    names = list(TILES) if which == 'all' else which.split(',')
    Image.MAX_IMAGE_PIXELS = None
    atlas = Image.open(path).convert('RGBA') if path != '-' else None
    PAD, TILE = 16, 512
    with get_context('spawn').Pool(min(4, len(names))) as pool:
        for name, img in pool.imap(paint, names, 1):
            if prev:
                bg = Image.new('RGBA', img.size, (105, 95, 75, 255))
                bg.alpha_composite(img)
                bg.convert('RGB').save(f'{prev}/{name}.png')
            a = np.asarray(img)
            print(name, 'cover %.2f' % (a[..., 3] > 127).mean(), 'mean', a[a[..., 3] > 127][:, :3].mean(0).round(), flush=True)
            if atlas is not None:
                index, n = TILES[name][0], atlas.width // TILE
                img = bleed(img)
                tile = np.asarray(img.resize((TILE, TILE))).copy()
                tile[..., 3] = 0
                tile = Image.fromarray(tile, 'RGBA')
                tile.paste(img, (PAD, PAD))
                atlas.paste(tile, (index % n * TILE, index // n * TILE))
    if atlas is not None:
        atlas.save(path)
