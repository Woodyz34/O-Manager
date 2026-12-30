"""Makes the people of the 3D views: Assets/Resources/People/People.bytes (the meshes) and the two pictures beside it.

    python3 Docs/people/build_people.py [out folder]      (needs numpy scipy pillow moderngl meshoptimizer; no GPU)

The bodies, faces, hair, clothes and shoes are MakeHuman's (CC0, see mh.py). Three bodies (man, woman, child) are put in
one rest pose; each piece of clothing, hair and skin is fitted to each body, thinned to three levels of detail, and
hung on the game's 16 bones (TvHuman). Small changes of shape (morphs: jaw, nose, cheeks, age, weight...) are kept
beside the corners, so the game can make every person's face and build its own. The game reads it in TV/TvPeopleData.cs.

The pictures hold no colours of clothes or people: RGB is how much lighter or darker, redder or paler the place is than
the person's own colour (0.4 linear = the same), alpha is where the second colour goes (stripes, brows, the iris); on
hair alpha is where there is hair. The second picture is the relief (a normal map).
"""
import ctypes
import os
import struct
import sys

import bpy                                                          # noqa: F401  (brings mathutils)
import moderngl
import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage
from scipy.spatial import cKDTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import meshoptimizer as mo                                          # noqa: E402

import hands                                                        # noqa: E402
import faces                                                        # noqa: E402
import iris                                                         # noqa: E402
import mh                                                           # noqa: E402

# the package calls its C library without saying the arguments' types
_z, _p, _f = ctypes.c_size_t, ctypes.c_void_p, ctypes.c_float
_lib = sys.modules["meshoptimizer.simplifier"].lib
_lib.meshopt_simplifyWithAttributes.argtypes = [_p, _p, _z, _p, _z, _z, _p, _z, _p, _z, _p, _z, _f, ctypes.c_uint, _p]
_lib.meshopt_simplifyWithAttributes.restype = _z
_lib.meshopt_simplifySloppy.argtypes = [_p, _p, _z, _p, _z, _z, _z, _f, _p]
_lib.meshopt_simplifySloppy.restype = _z

Image.MAX_IMAGE_PIXELS = None
SIZE = 2048                       # the pictures' side
NEUTRAL = 0.4
H = mh.Human()
FACES = faces.Faces(H)
BONES = ["Pelvis", "Spine", "Neck", "Head", "ThighL", "ThighR", "ShinL", "ShinR", "FootL", "FootR",
         "UpperL", "UpperR", "ForeL", "ForeR", "HandL", "HandR"]


def smooth(a, b, x):
    t = np.clip((np.asarray(x, float) - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def norm(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-12)


def srgb_lin(a):
    return np.where(a > 0.04045, ((a + 0.055) / 1.055) ** 2.4, a / 12.92)


def lin_srgb(a):
    a = np.clip(a, 0, 1)
    return np.where(a > 0.0031308, 1.055 * a ** (1 / 2.4) - 0.055, a * 12.92)


# ---------- the skeleton ----------

PARENT = {b["name"]: b["parent"] for b in H.meta["bones"]}


def under(bone):
    """The bone and every bone hanging on it."""
    out = {bone}
    grew = True
    while grew:
        grew = False
        for b, p in PARENT.items():
            if p in out and b not in out:
                out.add(b)
                grew = True
    return out


W = np.zeros((len(H.V), len(H.bones)), np.float32)                  # every corner's weight on MakeHuman's bones
for v in range(min(len(H.V), len(H.w_off) - 1)):
    a, b = H.w_off[v], H.w_off[v + 1]
    W[v, H.w_bone[a:b]] = H.w_val[a:b]
W /= np.maximum(W.sum(1, keepdims=True), 1e-6)
UNDER = {b: np.array([n in under(b) for n in H.bones]) for b in PARENT}


def game_bone(name):
    """Which of the game's 16 bones a MakeHuman bone goes to."""
    s = 0 if name.endswith(".L") else 1
    n = name.split(".")[0]
    if n in ("root", "pelvis", "spine05", "spine04"):
        return 0
    if n in ("spine03", "spine02", "breast"):
        return 1
    if n in ("spine01", "clavicle", "shoulder01"):
        return 1
    if n in ("neck01", "neck02"):
        return 2
    for key, b in (("upperleg", 4), ("lowerleg", 6), ("foot", 8), ("toe", 8), ("upperarm", 10), ("lowerarm", 12),
                   ("wrist", 14), ("metacarpal", 14), ("finger", 14)):
        if n.startswith(key):
            return b + s
    return 3


TO16 = np.zeros((len(H.bones), 16), np.float32)
for k, name in enumerate(H.bones):
    TO16[k, game_bone(name)] = 1
W16 = W @ TO16


def rot(axis, angle):
    axis = np.asarray(axis, float) / np.linalg.norm(axis)
    c, s = np.cos(angle), np.sin(angle)
    K = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
    return np.eye(3) + s * K + (1 - c) * K @ K


def between(a, b):
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    ax = np.cross(a, b)
    return rot(ax if np.linalg.norm(ax) > 1e-6 else (1, 0, 0), np.arccos(np.clip(a @ b, -1, 1)))


class Pose:
    """Bends the MakeHuman body into the game's rest pose. Worked out once on the average body and then used for its
    morphs too, so a morph never moves the bones."""

    def __init__(self, V):
        self.ops = []
        J = {n: H.joint(V, n) for n in H.joints}
        self.J = J

        def turn(bone, R):
            self.ops.append((UNDER[bone], J[bone + "____head"].copy(), R))
            p = J[bone + "____head"].copy()
            for b in under(bone):
                for end in ("____head", "____tail"):
                    if b + end in J and not (b == bone and end == "____head"):
                        J[b + end] = R @ (J[b + end] - p) + p
        for s, d in ((".L", 1), (".R", -1)):
            # legs under the hips, the feet ahead
            leg = J["lowerleg01" + s + "____head"] - J["upperleg01" + s + "____head"]
            turn("upperleg01" + s, between(leg, np.array([d * 0.01, -1.0, 0.02]) * np.linalg.norm(leg)))
            shin = J["foot" + s + "____head"] - J["lowerleg01" + s + "____head"]
            turn("lowerleg01" + s, between(shin, np.array([d * 0.0, -1.0, -0.05])))
            foot = J["toe2-1" + s + "____head"] - J["foot" + s + "____head"]
            want = np.array([d * 0.10 * np.hypot(foot[0], foot[2]), 0, np.hypot(foot[0], foot[2])])
            ang = np.arctan2(want[0], want[2]) - np.arctan2(foot[0], foot[2])
            turn("foot" + s, rot((0, 1, 0), ang))
            foot = J["toe2-1" + s + "____head"] - J["foot" + s + "____head"]
            pitch = np.arctan2(foot[1], foot[2])
            turn("foot" + s, rot((1, 0, 0), pitch - self.foot_pitch(V)))
            # arms closer to the sides, a little bent
            arm = J["lowerarm01" + s + "____head"] - J["upperarm01" + s + "____head"]
            turn("shoulder01" + s, rot((0, 0, 1), -d * np.radians(6)))
            turn("upperarm01" + s, between(arm, np.array([d * 0.36, -1.0, -0.04])))
            fore = J["wrist" + s + "____head"] - J["lowerarm01" + s + "____head"]
            turn("lowerarm01" + s, between(fore, np.array([d * 0.22, -1.0, 0.16])))

    @staticmethod
    def foot_pitch(V):
        j = {n: H.joint(V, n) for n in ("toe2-1.L____head", "foot.L____head")}
        f = j["toe2-1.L____head"] - j["foot.L____head"]
        return np.arctan2(f[1], np.hypot(f[0], f[2]))

    def __call__(self, V, w):
        """V: places; w: their weights on MakeHuman's bones."""
        P = V.copy()
        for mask, p, R in self.ops:
            k = w[:, mask].sum(1)
            m = k > 1e-4
            if m.any():
                q = P[m] - p
                P[m] = P[m] + (q @ R.T - q) * k[m, None]
        return P


# ---------- the three bodies and their morphs ----------

def add(*parts):
    def f(V):
        V = V.copy()
        for name, w in parts:
            names = [name.replace("/x-", "/l-"), name.replace("/x-", "/r-")] if "/x-" in name else [name]
            for n in names:
                H.add(V, n, w)
        return V
    return f


MORPHS = {
    "heavy": None, "strong": None, "old": None,
    "jaw": add(("head/head-square", 0.5), ("chin/chin-width-incr", 0.6), ("chin/chin-bones-incr", 0.4)),
    "narrow": add(("head/head-scale-horiz-decr", 0.7), ("head/head-oval", 0.5)),
    "noselong": add(("nose/nose-scale-vert-incr", 0.55), ("nose/nose-scale-depth-incr", 0.55), ("nose/nose-hump-incr", 0.4)),
    "nosewide": add(("nose/nose-scale-horiz-incr", 0.6), ("nose/nose-volume-incr", 0.5)),
    "nosetip": add(("nose/nose-point-width-decr", 0.5), ("nose/nose-curve-concave", 0.25)),
    "chin": add(("chin/chin-prominent-incr", 0.6), ("chin/chin-height-incr", 0.6)),
    "cheeks": add(("cheek/x-cheek-volume-incr", 0.7), ("cheek/x-cheek-bones-incr", 0.6)),
    "eyes": add(("eyes/x-eye-scale-incr", 0.45), ("eyes/x-eye-corner2-up", 0.5)),
    "brow": add(("eyebrows/eyebrows-trans-up", 0.7), ("eyebrows/eyebrows-angle-up", 0.4), ("forehead/forehead-trans-forward", 0.3)),
    "lips": add(("mouth/mouth-lowerlip-volume-incr", 0.6), ("mouth/mouth-upperlip-volume-incr", 0.6), ("mouth/mouth-scale-horiz-decr", 0.4)),
    "smile": None,
    # the hands (hands.py): open, half open, and round what they hold; TvPeopleData reads them in 16 bits
    "open": None, "loose": None, "map": None, "torch": None, "lantern": None, "match": None,
}
HOLDS = ("open", "loose", "map", "torch", "lantern", "match")


def smile(V, s):
    u = lambda n, w: H.add(V, "expression/units/caucasian/" + n, w * s)
    u("mouth-corner-puller", 0.6)
    for side in ("left", "right"):
        u(f"eye-{side}-slit", 0.25)
        u(f"eyebrows-{side}-inner-up", 0.12)


class Body:
    def __init__(self, name):
        self.name = name
        base = {"man": dict(gender=1, muscle=0.55, weight=0.38, ideal=0.75),
                "woman": dict(gender=0, muscle=0.54, weight=0.38, ideal=0.6, cup=0.38, firm=0.85),
                "child": dict(gender=0.5, muscle=0.5, weight=0.45, age="child")}[name]

        def make(**k):
            V = H.body(**{**base, **k})
            if name != "child":
                H.add(V, "neck/neck-scale-horiz-decr", 0.35 if name == "man" else 0.2)
                H.add(V, "torso/torso-scale-horiz-decr", 0.35 if name == "man" else 0.2)
                for side in "lr":                                   # a runner's shoulders, not a wrestler's
                    H.add(V, f"armslegs/{side}-upperarm-shoulder-muscle-decr", 0.5)
                H.add(V, "eyebrows/eyebrows-angle-up", 0.45 if name == "woman" else 0.2)
                for side in "lr":                                   # full cheeks
                    H.add(V, f"cheek/{side}-cheek-volume-incr", 0.25)
                if name == "woman":                                 # Anders' favourite nose and mouth of the portraits
                    for t, k in (("nose/nose-septumangle-incr", 0.4), ("nose/nose-nostrils-angle-up", 0.25), ("nose/nose-scale-vert-incr", 0.1), ("nose/nose-trans-down", 0.12), ("nose/nose-volume-decr", 0.1),
                                 ("mouth/mouth-lowerlip-volume-incr", 0.2), ("mouth/mouth-upperlip-volume-incr", 0.2)):
                        H.add(V, t, k)
            smile(V, 0.6)
            return V
        self.V0 = make()
        self.pose = Pose(self.V0)
        self.hands = hands.Hands(H, W, self.V0)
        self.morphs = {}
        for m, f in MORPHS.items():
            if name == "child" and m in ("old", "strong", "jaw"):
                continue
            if m == "heavy":
                self.morphs[m] = make(weight=0.78)
            elif m == "strong":
                self.morphs[m] = make(muscle=0.85)
            elif m == "old":
                o = make(age="old")
                w = smooth(5.6, 6.6, self.V0[:, 1])[:, None]
                self.morphs[m] = self.V0 + (o - self.V0) * w * 0.7
            elif m == "smile":
                V = self.V0.copy()
                smile(V, 0.6)
                self.morphs[m] = V
            elif m in HOLDS:
                self.morphs[m] = self.V0
            else:
                self.morphs[m] = f(self.V0)
        P = self.pose(self.V0, W)
        self.P = P
        self.turn = self.wrist()
        shoe = mh.Proxy("shoes_shoes05")
        self.floor = self.fit(shoe, self.V0)[:, 1].min()
        self.top = P[:13380, 1].max()
        self.unit = 1.0 / (self.top - self.floor)                   # the whole person 1 high

    def wrist(self):
        """How the hand turns at the wrist to lie as the game's hand bone (TvHuman.Frames: y to the middle knuckle, x as near the
        shoulders' right as it can)."""
        J = self.J
        flip = np.array([-1, 1, 1])
        x = np.array([1.0, 0, 0])
        for a, b in (("upperarm01", "lowerarm01"), ("lowerarm01", "wrist"), ("wrist", "finger3-1")):
            y = norm((J(b + ".L") - J(a + ".L")) * flip)
            z = norm(np.cross(x, y))
            x = np.cross(y, z)
        G, R0 = self.hands.frame()
        arm = np.eye(3)
        for mask, p, R in self.pose.ops:
            if mask[H.bones.index("wrist.L")]:
                arm = R @ arm
        E = np.diag(flip) @ arm @ R0.T
        T = E.T @ np.array([x, y, z]).T @ G
        print(self.name, "wrist turned %.1f degrees" % np.degrees(np.arccos(np.clip((np.trace(T) - 1) / 2, -1, 1))))
        return T

    def fit(self, proxy, V):
        w = (W[proxy.refs] * proxy.w[:, :, None]).sum(1)
        w = np.maximum(w, 0)
        w /= np.maximum(w.sum(1, keepdims=True), 1e-6)
        return self.pose(proxy.verts(V), w)

    def out(self, P):
        """To the game's space: x to the right (MakeHuman has it to the left), the soles at 0, one high."""
        q = (P - np.array([0, self.floor, self.J("upperleg01.L")[2]])) * self.unit
        return q * np.array([-1, 1, 1])

    def J(self, n):
        return self.pose.J[n + "____head"]

    def joints(self):
        """The game's rest rig, one high: hip, waist, chest, neckTop, then hipJ, knee, ankle, toe, shoulder, elbow,
        wrist and hand, left and right."""
        J = self.J
        hipy = J("upperleg01.L")[1]
        hz = J("upperleg01.L")[2]
        chest_y = J("upperarm01.L")[1]
        waist_y = hipy + (chest_y - hipy) * 0.40
        eye = J("eye.L")
        neck_top = np.array([0, eye[1] - 0.80 * (1.0 if self.name != "child" else 0.9), J("neck03")[2] - 0.05])
        spine = lambda y: np.interp(y, [J("spine04")[1], J("spine02")[1], J("spine01")[1], J("neck01")[1]],
                                    [J("spine04")[2], J("spine02")[2], J("spine01")[2], J("neck01")[2]])
        out = [np.array([0, hipy, hz]), np.array([0, waist_y, hz * 0.6 + spine(waist_y) * 0.4]),
               np.array([0, chest_y, J("upperarm01.L")[2]]), neck_top]
        toe = lambda s: np.array([J("toe2-1" + s)[0], self.floor + 0.28, J("toe2-1" + s)[2]])
        hand = lambda s: J("wrist" + s) + norm(J("finger3-1" + s) - J("wrist" + s)) * np.linalg.norm(J("finger3-1.L") - J("wrist.L")) * 1.9
        for s in (".L", ".R"):                                      # MakeHuman's left is the game's left (-x)
            pass
        for f in (lambda s: J("upperleg01" + s), lambda s: J("lowerleg01" + s), lambda s: J("foot" + s), toe,
                  lambda s: J("upperarm01" + s), lambda s: J("lowerarm01" + s), lambda s: J("wrist" + s), hand):
            out += [f(".L"), f(".R")]
        return self.out(np.array(out))


# ---------- pieces ----------

def split(faces, fuv):
    """Corners as (place, picture place) pairs and the triangles between them."""
    d, tri = {}, []
    for f, u in zip(faces, fuv):
        i = [d.setdefault((int(a), int(b)), len(d)) for a, b in zip(f, u)]
        for k in range(1, len(i) - 1):
            if len({i[0], i[k], i[k + 1]}) == 3 and len({f[0], f[k], f[k + 1]}) == 3:
                tri.append((i[0], i[k], i[k + 1]))
    k = np.array(list(d))
    return k[:, 0], k[:, 1], np.array(tri, np.int64)


def parts_of(proxy):
    """The separate bits of a fitted thing."""
    par = list(range(len(proxy.refs)))

    def find(a):
        while par[a] != a:
            par[a] = par[par[a]]
            a = par[a]
        return a
    for q in proxy.faces:
        for b in q[1:]:
            par[find(b)] = find(q[0])
    r = np.array([find(i) for i in range(len(par))])
    return [set(np.nonzero(r == c)[0].tolist()) for c in np.unique(r)]


class Piece:
    """verts(V): its corners' places (unposed) on a body V. uv: where in its own picture. sheet: the picture's name."""

    def __init__(self, name, sheet, kind, faces, fuv, uvs, place, weights, budget, bodies=("man", "woman", "child"), prepare=None):
        self.name, self.sheet, self.kind = name, sheet, kind
        self.src, k, self.tri = split(faces, fuv)
        self.uv = np.asarray(uvs)[k].astype(float)
        self.place, self.weights, self.budget, self.bodies, self.prepare = place, weights, budget, bodies, prepare


PROXY = {}


def proxy(name):
    if name not in PROXY:
        PROXY[name] = mh.Proxy(name)
    return PROXY[name]


def of_proxy(name, sheet, kind, pname, budget, pick=None, cut=None, bodies=("man", "woman", "child"), uv=None, prepare=None):
    p = proxy(pname)
    faces, fuv = p.faces, p.face_uvs
    if pick is not None:
        bits = parts_of(p)
        keep = set().union(*[bits[i] for i in pick])
        z = [(f, u) for f, u in zip(faces, fuv) if f[0] in keep]
        faces, fuv = [a for a, _ in z], [b for _, b in z]
    if cut is not None:
        z = [(f, u) for f, u in zip(faces, fuv) if cut(p, f)]
        faces, fuv = [a for a, _ in z], [b for _, b in z]
    w = (W[p.refs] * p.w[:, :, None]).sum(1)
    w = np.maximum(w, 0)
    w /= np.maximum(w.sum(1, keepdims=True), 1e-6)
    uvs = p.uvs if uv is None else uv(p.uvs)
    return Piece(name, sheet, kind, faces, fuv, uvs, p.verts, w, budget, bodies, prepare)


AVG = H.V                                                           # the average body, to pick parts by place
C = AVG[H.faces].mean(1)
FUV = H.uvs[H.face_uvs].mean(1)
REG = np.array([np.bincount(H.regions[f], minlength=12).argmax() for f in H.faces])


def lips_shut(faces):
    """Strips over the opening between the lips (the mouth's inside is left out), so a smile never shows the sky."""
    edges = {}
    for q in faces:
        for a, b in zip(q, q[1:] + q[:1]):
            edges[a[0], b[0]] = (a, b)
    rim = {b: (bb, aa) for (a, b), (aa, bb) in edges.items() if (b, a) not in edges
           and abs(AVG[a, 0]) < 0.4 and 6.4 < AVG[a, 1] < 6.85 and AVG[a, 2] > 1.1}
    at = max(rim, key=lambda i: AVG[i, 0])
    loop = []
    while at in rim and len(loop) < 200:
        loop.append(rim[at][0])
        at = rim[at][1][0]
        if at == loop[0][0]:
            break
    n = len(loop)
    print("lips", n, "of", len(rim))
    return [tuple(dict.fromkeys((loop[i], loop[i + 1], loop[n - 2 - i], loop[n - 1 - i]))) for i in range((n - 1) // 2)]


def of_skin(name, sheet, keep, budget, uv, prepare=None):
    faces, fuv = H.faces[keep], H.face_uvs[keep]
    f2 = [tuple(dict.fromkeys(zip(f.tolist(), u.tolist()))) for f, u in zip(faces, fuv)]
    if name == "head":
        f2 += lips_shut(f2)
    return Piece(name, sheet, "skin", [[a for a, _ in q] for q in f2], [[b for _, b in q] for q in f2], uv(H.uvs), lambda V: V, W, budget, prepare=prepare)


def along(V, a, b, P):
    """How far along the bone from joint a (0) to b (1) the places lie."""
    p, q = H.joint(V, a + "____head"), H.joint(V, b + "____head")
    d = q - p
    return (P - p) @ d / (d @ d)


FOLD_U, FOLD_V = 0.3804, 0.4844                                     # the body's and the head's middle lines in the skin picture
fold_head = lambda uv: np.column_stack([uv[:, 0], FOLD_V - np.abs(uv[:, 1] - FOLD_V)])
fold_body = lambda uv: np.column_stack([FOLD_U - np.abs(uv[:, 0] - FOLD_U), uv[:, 1]])
fold_hand = lambda uv: np.column_stack([0.5622 - np.abs(uv[:, 0] - 0.5622), uv[:, 1]])


ARM = W16[H.faces][:, :, 10:].mean(1).sum(1) > 0.4                 # the faces that follow the arms


def shrink_below_neck(body, V, P, N):
    """What is under the collar lies a little under the cloth."""
    neck, top = H.joint(V, "neck01____head")[1], H.joint(V, "head____tail")[1]
    n0, t0 = H.joint(AVG, "neck01____head")[1], H.joint(AVG, "head____tail")[1]
    y = n0 + (V[:, 1] - neck) * (t0 - n0) / (top - neck)            # as on the average body (a child is shorter)
    k = smooth(5.75, 5.35, y)
    return P - N * (0.09 * k + 0.13 * smooth(5.5, 5.0, y))[:, None]


def shirt_cut(limit):
    """A long sleeve cut short: only the faces above limit along the upper arm."""
    def f(p, face):
        if not hasattr(p, "avg"):
            p.avg = p.verts(AVG)
        c = p.avg[list(face)].mean(0)
        for s in (".L", ".R"):
            if (c[0] > 1.7) == (s == ".L") and abs(c[0]) > 1.7 and along(AVG, "upperarm01" + s, "lowerarm01" + s, c[None])[0] > limit:
                return False
        return True
    return f


def leg_cut(limit):
    """Trousers cut to shorts: only the faces above limit along the thigh."""
    def f(p, face):
        if not hasattr(p, "avg"):
            p.avg = p.verts(AVG)
        c = p.avg[list(face)].mean(0)
        s = ".L" if c[0] > 0 else ".R"
        return along(AVG, "upperleg01" + s, "lowerleg01" + s, c[None])[0] < limit
    return f


def hem(piece, inner):
    """The lower edge of shorts: level round each leg, and standing out from it a little."""
    t = piece.src[piece.tri]
    e = np.sort(np.concatenate([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]]), axis=1)
    u, n = np.unique(e, axis=0, return_counts=True)
    edge = np.unique(u[n == 1])

    def f(body, V, P, N):
        P = inner(body, V, P, N)
        for s, m in ((".L", 1), (".R", -1)):
            a, b = H.joint(V, "upperleg01" + s + "____head"), H.joint(V, "lowerleg01" + s + "____head")
            mine = np.nonzero(P[:, 0] * m > 0)[0]
            k = along(V, "upperleg01" + s, "lowerleg01" + s, P[mine])
            i = np.isin(mine, edge) & (k > 0.35)
            P[mine[i]] += (b - a) * (k[i].mean() - k[i])[:, None]
            out = P[mine] - (a + (b - a) * np.clip(k, 0, 1)[:, None])
            P[mine] += out * (0.10 * smooth(0.25, 0.65, k))[:, None]
        return P
    return f


def arms(lo, hi):
    out = np.zeros(len(H.faces), bool)
    for s, m in ((".L", C[:, 0] > 1.5), (".R", C[:, 0] < -1.5)):
        t = along(AVG, "upperarm01" + s, "lowerarm01" + s, C)
        t2 = along(AVG, "lowerarm01" + s, "wrist" + s, C)
        a, b = H.joint(AVG, "upperarm01" + s + "____head"), H.joint(AVG, "wrist" + s + "____head")
        far = np.linalg.norm(np.cross(C - a, norm(b - a)), axis=1)  # (the hips lie beside the arm too)
        out |= m & ARM & np.isin(REG, (2, 4, 5, 6)) & (t > lo) & (t2 < hi) & ((far < 1.5) | (t2 > 0.1))
    return out


def legs(lo, hi):
    out = np.zeros(len(H.faces), bool)
    for s, m in ((".L", C[:, 0] > 0), (".R", C[:, 0] < 0)):
        t = along(AVG, "upperleg01" + s, "lowerleg01" + s, C)
        t2 = along(AVG, "lowerleg01" + s, "foot" + s, C)
        out |= m & np.isin(REG, (3, 7, 8, 9)) & (t > lo) & (t2 < hi)
    return out


def hug(limit, loose=0.3, belly=0.0, least=0.03):
    """Cloth nearer the body: what stands out more than limit (decimetres) keeps only part (loose) of the rest, and no
    place lies closer than least. belly: how much further out it may hang below the ribs (a top worn outside)."""
    def f(body, V, P, N):
        from mathutils import Vector
        from mathutils.bvhtree import BVHTree
        t = getattr(f, "trees", {}).get(id(V))
        if t is None:
            keep = [q for q, r in zip(H.faces.tolist(), range(len(H.faces))) if not (SOCKET[r] or MOUTH[r])]
            t = BVHTree.FromPolygons(V[:13380].tolist(), keep)
            f.trees = {id(V): t}
            f.hold = V
        hips = H.joint(V, "upperleg01.L____head")[1]
        chest = H.joint(V, "upperarm01.L____head")[1]
        out = P.copy()
        for i, p in enumerate(P):
            q, n, _, d = t.find_nearest(Vector(p))
            q, n = np.array(q), np.array(n)
            d = d if (p - q) @ n >= 0 else -d
            k = belly * float(smooth(hips + (chest - hips) * 0.62, hips + 0.3, p[1])) * float(abs(p[0]) < 2.6)
            top, low = limit + k, least + k * 0.55
            new = top + (d - top) * loose if d > top else max(d, low)
            way = (p - q) / d if d > 0.01 else n
            out[i] = q + way * new
        return out
    return f


def under_sleeve(body, V, P, N):
    """The arm is a little thinner where a short sleeve ends, or it comes through when the arm is lifted."""
    k = np.zeros(len(P))
    for s, m in ((".L", 1), (".R", -1)):
        i = np.nonzero(P[:, 0] * m > 1.0)[0]
        k[i] = smooth(0.72, 0.50, along(V, "upperarm01" + s, "lowerarm01" + s, P[i]))
    return P - N * (0.17 * k)[:, None]


def under_shorts(body, V, P, N):
    """The thighs, drawn in under the shorts: bent legs came out through the cloth (2026-12-28, Anders)."""
    P = P - N * 0.02
    for s, m in ((".L", 1), (".R", -1)):
        a, b = H.joint(V, "upperleg01" + s + "____head"), H.joint(V, "lowerleg01" + s + "____head")
        mine = np.nonzero(P[:, 0] * m > 0)[0]
        k = along(V, "upperleg01" + s, "lowerleg01" + s, P[mine])
        out = P[mine] - (a + (b - a) * np.clip(k, 0, 1)[:, None])
        P[mine] -= out * (0.42 * (1 - smooth(0.36, 0.56, k)))[:, None]
    return P


def push(amount):
    return lambda body, V, P, N: P + N * amount


UVX, UVY = FUV[:, 0], 1 - FUV[:, 1]
FACE = (UVX > 0.63) & (UVY > 0.17) & (UVY < 0.86)
SOCKET = (UVX < 0.16) & (UVY > 0.35) & (UVY < 0.46)
MOUTH = (UVX > 0.74) & (UVY > 0.855)
CHEST = (REG <= 2) & (C[:, 1] > 5.0) & (np.abs(C[:, 0]) < 1.15) & ~SOCKET & ~MOUTH & (np.arange(len(C)) < 1e9)

HAIR = {   # the game's hair: MakeHuman's hair, which bodies
    "short": ("hair_culturalibre_hair_02", ("man", "child")),
    "swept": ("hair_short02", ("man", "woman", "child")),
    "messy": ("hair_short01", ("man", "child")),
    "side": ("hair_short04", ("man", "woman")),
    "long": ("hair_long01", ("woman", "child")),
    "pony": ("hair_ponytail01", ("woman", "child")),
    "bun": ("hair_rehmanpolanski_hair_bun_brown", ("man", "woman")),
    "bob": ("hair_toigo_curled_under_bob", ("woman", "child")),
    "bangs": ("hair_toigo_blunt_bob_with_bangs", ("woman", "child")),
    "braid": ("hair_braid01", ("woman", "child")),
    # 2026-12-30: more of them, as orienteers wear it. The second name in HAIR_OF: whose picture and shape it is made from
    "curly": ("hair_afro01", ("man", "woman")),
    "braids": ("hair_elvs_double_mh_braid", ("woman",)),
    "french": ("hair_elvs_french_braid_variation", ("woman",)),
    "crop": ("hair_short04", ("man",)),
    "fade": ("hair_short01", ("man",)),
    "high": ("hair_ponytail01", ("woman",)),
}
HAIR_OF = {"crop": "side", "fade": "messy", "high": "pony"}        # made from another one's shape, with its picture
# Hair that swings: where the tail begins (decimetres up on the body), and how far down it is loose
TAIL = {"pony": (7.3, 6.7), "high": (7.3, 6.7), "braid": (6.0, 5.4), "braids": (6.0, 5.4), "french": (6.0, 5.4)}


def tail_of(piece):
    """Which of the corners of a hair piece are the tail (its strands hang from the back of the head)."""
    n = piece.src.max() + 1
    up = np.arange(n)

    def top(i):
        while up[i] != i:
            up[i] = up[up[i]]
            i = up[i]
        return i
    for a, b, c in piece.src[piece.tri].tolist():
        up[top(b)] = top(a)
        up[top(c)] = top(a)
    bit = np.array([top(i) for i in range(n)])
    P = piece.place(AVG)
    out = np.zeros(len(P), bool)
    for b in np.unique(bit[piece.src]):
        i = np.nonzero(bit == b)[0]
        # (high: the ponytail's strands reach up to the tie; the braids' hang wholly below the head)
        out[i] = P[i, 1].min() < 5.75 and P[i, 2].max() < 0.1 and np.median(P[i, 1]) < 6.9
    return out


def lifted(piece):
    """A ponytail tied higher up, standing out more from the head."""
    tail = tail_of(piece)

    def f(body, V, P, N):
        top, low = P[tail, 1].max(), P[tail, 1].min()
        o = np.array([0, top - 0.12, P[tail][P[tail, 1] > top - 0.3][:, 2].mean()])
        q = P[tail] - o
        k = 1 - smooth(0, top - low, -q[:, 1]) * 0.55              # (the end falls down again)
        a = 0.62 * k
        y, z = q[:, 1] * np.cos(a) - q[:, 2] * np.sin(a) * -1, q[:, 1] * np.sin(a) + q[:, 2] * np.cos(a)
        P = P.copy()
        P[tail] = np.column_stack([q[:, 0], y, z]) + o + (0, 0.24, 0.17)
        return P
    return f


def clipped(sides, top):
    """Cut short: hair within so far (decimetres) of the scalp, at the sides and on top."""
    def f(body, V, P, N):
        crown = V[:13380, 1].max()
        near, far = hug(sides, 0.10, 0, 0.018)(body, V, P, N), hug(top, 0.35, 0, 0.018)(body, V, P, N)
        k = smooth(crown - 0.50, crown - 0.16, P[:, 1])[:, None]
        return near * (1 - k) + far * k
    return f


def shell(P, tri, src, centre, rounds):
    """A simple closed shape round short hair, for far away: a ball's corners moved out to the hair (picked among its corners)."""
    import bmesh
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=rounds, radius=1.0)
    ways, faces = np.array([v.co[:] for v in bm.verts]), np.array([[v.index for v in q.verts] for q in bm.faces])
    bm.free()
    tree = BVHTree.FromPolygons(P.tolist(), tri.tolist())
    used = np.unique(tri)
    from scipy.spatial import cKDTree
    near = cKDTree(P[used])
    reach = np.linalg.norm(P[used] - centre, axis=1).max() * 1.2
    hit, at = np.zeros(len(ways), bool), np.zeros((len(ways), 3))
    for i, w in enumerate(ways):
        h = tree.ray_cast(Vector(centre + w * reach), Vector(-w), reach)[0]
        hit[i] = h is not None
        at[i] = h if hit[i] else centre + w * np.linalg.norm(P[used] - centre, axis=1).mean()
    pick = src[used[near.query(at)[1]]]                             # one corner for each place, whatever its picture
    t = pick[faces[hit[faces].sum(1) >= 2]]
    t = t[(t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 0] != t[:, 2])]
    out = np.cross(P[t[:, 1]] - P[t[:, 0]], P[t[:, 2]] - P[t[:, 0]])
    turned = (out * (P[t].mean(1) - centre)).sum(1) < 0
    whole = (np.cross(P[tri[:, 1]] - P[tri[:, 0]], P[tri[:, 2]] - P[tri[:, 0]]) * (P[tri].mean(1) - centre)).sum() < 0
    t[turned != whole] = t[turned != whole][:, ::-1]
    return t


# Triangles of a piece in a crowd far off (the fourth level)
CROWD = {"head": 44, "eyes": 8, "hands": 16, "arms": 20, "legs": 40, "thighs": 16, "socks": 28, "shirt": 90, "shirtshort": 72, "tights": 80, "shorts": 50,
         "jeans": 70, "tee": 70, "buttoned": 70, "jacket": 90, "trainers": 36, "leather": 36, "ankles": 10, "skirt": 40, "bib0": 4, "bib1": 4, "bib2": 4}


def pieces():
    adult = ("man", "woman")
    out = [
        of_skin("head", "head", (FACE | CHEST) & (np.isin(REG, (0, 1)) | CHEST) & ~SOCKET & ~MOUTH, (3000, 460, 110), lambda uv: np.where((uv[:, :1] > 0.63), fold_head(uv), fold_body(uv) + [0, 0]), shrink_below_neck),
        of_proxy("eyes", "eyes", "eye", "eyes_low-poly", (150, 70, 8)),
        of_skin("hands", "hands", (REG == 6) | arms(0, 1.6) & ~arms(0, 0.93), (2800, 640, 44), lambda uv: np.where(uv[:, 1:] < 0.2, fold_hand(uv), fold_body(uv))),
        of_skin("arms", "body", arms(0.38, 1.0), (620, 170, 44), fold_body, under_sleeve),
        of_skin("legs", "body", legs(0.18, 0.97), (760, 200, 110), fold_body, under_shorts),
        of_skin("thighs", "body", legs(0.18, 0.32), (400, 110, 60), fold_body, under_shorts),   # with long socks on
        of_skin("socks", "body", legs(1.02, 0.99) & legs(0.9, 0.99), (420, 110, 64), fold_body, push(0.09)),
        of_proxy("shirt", "shirt", "cloth", "outfit_male_casualsuit02", (1500, 420, 230), [1], prepare=hug(0.09, 0.25, 0.16, 0.05)),
        of_proxy("shirtshort", "shirt", "cloth", "outfit_male_casualsuit02", (1050, 310, 170), [1], shirt_cut(0.52), prepare=hug(0.12, 0.3, 0.16, 0.05)),
        of_proxy("tights", "tights", "cloth", "outfit_female_sportsuit01", (1100, 330, 200), [1], prepare=hug(0.05, 0.2, 0, 0.035)),
        of_proxy("shorts", "shorts", "cloth", "outfit_male_casualsuit02", (620, 190, 130), [0], leg_cut(0.62), prepare=hug(0.12, 0.7, 0, 0.05)),
        of_proxy("jeans", "jeans", "cloth", "outfit_male_casualsuit02", (1100, 330, 170), [0], prepare=hug(0.10, 0.6, 0, 0.045)),
        of_proxy("tee", "tee", "cloth", "outfit_male_casualsuit06", (1100, 430, 150), [0], prepare=hug(0.28, 0.7, 0.34, 0.08)),
        of_proxy("buttoned", "buttoned", "cloth", "outfit_male_casualsuit03", (1700, 440, 130), [0], bodies=adult),
        of_proxy("jacket", "jacket", "cloth", "outfit_male_casualsuit05", (2300, 560, 150), [0, 1, 2], bodies=adult),
        of_proxy("trainers", "trainers", "cloth", "shoes_shoes05", (900, 210, 90), [0, 1]),
        of_proxy("leather", "leather", "cloth", "shoes_shoes01", (900, 210, 80), [0, 1]),
        of_proxy("ankles", "trainers", "cloth", "shoes_shoes05", (150, 110, 30), [2, 3], prepare=hug(0.10, 0.0, 0, 0.08)),
    ]
    for q in out:
        if q.name in ("ankles", "socks"):
            q.prepare = level_rim(q, q.prepare, "lowerleg01", "foot")
    for q in out:
        if q.name in ("tee", "jacket", "shorts", "jeans", "buttoned", "shirt", "shirtshort"):
            drop_lining(q)
    for q in out:
        if q.name == "shorts":
            q.prepare = hem(q, q.prepare)
    out.append(skirt())
    out += [bib(k, next(p for p in out if p.name == "shirt")) for k in range(3)]
    for n, (p, bodies) in HAIR.items():
        q = of_proxy("hair_" + n, "hair_" + HAIR_OF.get(n, n), "hair", p, {"crop": (900, 420, 120), "braid": (2100, 1300, 170), "braids": (2300, 1300, 170), "french": (2300, 1300, 170)}.get(n, (2100, 620, 170)), bodies=bodies)
        if n == "crop":
            q.prepare = clipped(0.012, 0.03)
        elif n == "fade":
            q.prepare = clipped(0.012, 0.16)
        elif n == "high":
            q.prepare = lifted(q)
        if n in TAIL:
            q.tail = tail_of(q)
        out.append(q)
    for q in out:
        q.budget = tuple(q.budget) + (CROWD.get(q.name, 56),)
    return out


def level_rim(piece, inner, a, b, at=None):
    """The upper edge round each leg (along the bone from a to b) lies in one plane, or it looks torn."""
    t = piece.src[piece.tri]
    e = np.sort(np.concatenate([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]]), axis=1)
    u, n = np.unique(e, axis=0, return_counts=True)
    edge = np.unique(u[n == 1])

    def f(body, V, P, N):
        P = P.copy()
        for s, m in ((".L", 1), (".R", -1)):
            i = edge[P[edge, 0] * m > 0]
            k = along(V, a + s, b + s, P[i])
            i, k = i[k < k.min() + (k.max() - k.min()) * 0.4], k[k < k.min() + (k.max() - k.min()) * 0.4]
            d = H.joint(V, b + s + "____head") - H.joint(V, a + s + "____head")
            P[i] += d * ((k.mean() if at is None else at) - k)[:, None]
        return inner(body, V, P, N)
    return f


def drop_lining(piece):
    """The clothes' inner sides (turned to the body) are never seen, and stand in the way of thinning."""
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    P = piece.place(AVG)[piece.src]
    f = P[piece.tri]
    n, c = norm(np.cross(f[:, 1] - f[:, 0], f[:, 2] - f[:, 0])), f.mean(1)
    body = BVHTree.FromPolygons(AVG[:13380].tolist(), H.faces.tolist())
    way = np.array([body.find_nearest(Vector(q))[1] for q in c])
    inner = (n * way).sum(1) < -0.25
    print("lining", piece.name, "%d of %d" % (inner.sum(), len(inner)))
    if 0.03 < inner.mean() < 0.6:
        piece.tri = piece.tri[~inner]
        used, inv = np.unique(piece.tri, return_inverse=True)
        piece.src, piece.uv, piece.tri = piece.src[used], piece.uv[used], inv.reshape(-1, 3)


def bib(k, shirt):
    """A third of the number bib (one digit wide), lying on the top's chest; which digit is chosen by moving its picture
    place along the row of digits (TvPeopleData)."""
    nx, ny = 3, 4
    wide, high = 1.75, 1.35
    uvs = np.array([(i / nx, j / ny) for j in range(ny + 1) for i in range(nx + 1)])
    faces = [(j * (nx + 1) + i, j * (nx + 1) + i + 1, (j + 1) * (nx + 1) + i + 1, (j + 1) * (nx + 1) + i) for j in range(ny) for i in range(nx)]
    hits = {}

    def place(V):
        from mathutils import Vector
        from mathutils.bvhtree import BVHTree
        if id(V) not in hits:
            q = shirt.place(V)
            n = np.zeros((len(q), 3))
            n[shirt.src] = corner_normals(q[shirt.src], shirt.tri, shirt.src)
            hits.clear()
            hits[id(V)] = shirt.prepare(None, V, q, n), V
        q = hits[id(V)][0]
        t = BVHTree.FromPolygons(q.tolist(), shirt.src[shirt.tri].tolist())
        low, top = H.joint(V, "upperleg01.L____head")[1], H.joint(V, "upperarm01.L____head")[1]
        y0 = low + (top - low) * 0.56 - high / 2
        size = (top - low) / (H.joint(AVG, "upperarm01.L____head")[1] - H.joint(AVG, "upperleg01.L____head")[1])
        out = []
        f.near = []
        for u, v in uvs:                                            # the person's right is on the reader's left
            x = (-wide / 2 + (k + u) * wide / 3) * size
            y = y0 + v * high * size
            at, m, tri, _ = t.ray_cast(Vector((x, y, 6.0)), Vector((0, 0, -1)))
            out.append(np.array(at) + np.array([0, 0, 0.05]))
            f.near.append(shirt.src[shirt.tri[tri]])
        return np.array(out)

    def f():
        pass
    place(AVG)
    by_place = np.zeros((shirt.src.max() + 1, len(H.bones)))
    by_place[:len(shirt.weights)] = shirt.weights
    w = np.array([by_place[t].mean(0) for t in f.near])
    return Piece(f"bib{k}", "digits", "cloth", faces, faces, uvs, place, w, (24, 24, 8))


RINGS, ROUND = 9, 28


def skirt():
    """An A-line skirt to the knees, made here: rings round the hips and the thighs, wider downwards."""
    heights = np.linspace(1.75, -2.6, RINGS)
    ang = np.linspace(0, 2 * np.pi, ROUND, endpoint=False)
    faces, fuv = [], []
    uvs = np.array([(j / ROUND, 1 - i / (RINGS - 1)) for i in range(RINGS) for j in range(ROUND + 1)])
    for i in range(RINGS - 1):
        for j in range(ROUND):
            a, b, u = i * ROUND + j, i * ROUND + (j + 1) % ROUND, i * (ROUND + 1) + j
            faces.append((a, a + ROUND, b + ROUND, b))
            fuv.append((u, u + ROUND + 1, u + ROUND + 2, u + 1))

    def place(V):
        B = V[:13380]
        torso = B[np.abs(B[:, 0]) < 2.6]
        rows, last = [], np.zeros(ROUND)
        for i, y in enumerate(heights):
            slab = torso[np.abs(torso[:, 1] - y) < 0.35]
            c = np.array([0, 0.5 * (slab[:, 2].min() + slab[:, 2].max())])
            d = np.column_stack([np.sin(ang), np.cos(ang)])
            reach = ((slab[:, [0, 2]] - c) @ d.T).max(0) + 0.30     # how far the body reaches each way
            reach = np.maximum(reach, last) if i > 3 else reach
            reach = reach + 0.05 * max(0, i - 2) + 0.10 * max(0, i - 2) / 6 * np.cos(ang * 7 + 0.6)
            last = reach - 0.02
            rows.append(np.column_stack([c[0] + d[:, 0] * reach, np.full(ROUND, y), c[1] + d[:, 1] * reach]))
        return np.vstack(rows)
    w = np.zeros((RINGS * ROUND, len(H.bones)))
    side = 0.5 + 0.5 * np.sin(np.tile(ang, RINGS))                  # 1 at the person's left
    k = np.repeat(smooth(1.0, -1.2, heights), ROUND) * 0.85
    w[:, H.bones.index("spine05")] = 1 - k
    w[:, H.bones.index("upperleg01.L")] = k * side
    w[:, H.bones.index("upperleg01.R")] = k * (1 - side)
    return Piece("skirt", "skirt", "cloth", faces, fuv, uvs, place, w, (504, 250, 100), ("woman",))


def corner_normals(P, tri, place):
    """Smooth normals: corners at the same place on the piece share theirs."""
    f = np.cross(P[tri[:, 1]] - P[tri[:, 0]], P[tri[:, 2]] - P[tri[:, 0]])
    m = np.zeros((place.max() + 1, 3))
    for i in range(3):
        np.add.at(m, place[tri[:, i]], f)
    return norm(m[place])


def thin(P, N, uv, tri, want):
    """Fewer triangles between the same corners (the corners kept stay where they were)."""
    if len(tri) <= want:
        return tri
    size = np.ptp(P, axis=0).max()
    q = ((P - P.min(0)) / size).astype(np.float32)
    att = np.hstack([N, uv]).astype(np.float32)
    area = lambda t: np.linalg.norm(np.cross(P[t[:, 1]] - P[t[:, 0]], P[t[:, 2]] - P[t[:, 0]]), axis=1).sum()
    whole, best, tried = area(tri), tri, []
    # gently; also across the pictures' seams; dropping tiny loose bits; caring less for the picture. Never so that a
    # part of the piece is lost if another way keeps it (the area tells)
    enough = 0.86 if want >= 300 else 0.72 if want >= 100 else 0.55
    for options, k in ((0, 1.0), (32, 1.0), (8, 1.0), (8 | 32, 1.0), (32, 0.25), (8 | 32, 0.25), (32, 0.0), (8 | 32, 0.0)):
        dst = np.zeros(tri.size, np.uint32)
        n = mo.simplify_with_attributes(dst, tri.astype(np.uint32).ravel(), q, att, np.array([0.25, 0.25, 0.25, 0.6, 0.6], np.float32) * k,
                                        target_index_count=int(want) * 3, target_error=1.0, options=options)
        out = dst[:n].reshape(-1, 3).astype(np.int64)
        if n < 3:
            continue
        tried.append((area(out) / whole, out))
        if len(out) <= want * 1.15 and tried[-1][0] > enough:
            return out
    if not tried:
        return tri
    good = [t for t in tried if t[0] > enough]
    best = min(good, key=lambda t: len(t[1]))[1] if good else max(tried, key=lambda t: t[0])[1]
    return best


# ---------- the pictures ----------

GL = moderngl.create_standalone_context(backend="egl")


def paint_uv(uv, tri, values, w, h, grow=6):
    """Draws a piece flat in its own picture: values (n, k<=4) at the corners, blended between. Returns (h, w, 4) with the
    first row at the top, spread a little outside the edges, and where it was drawn."""
    prog = GL.program(vertex_shader="#version 330\nin vec2 u;in vec4 a;out vec4 b;void main(){gl_Position=vec4(u*2-1,0,1);b=a;}",
                      fragment_shader="#version 330\nin vec4 b;out vec4 f;out float c;void main(){f=b;c=1.;}")
    a = np.zeros((len(uv), 4), np.float32)
    a[:, :values.shape[1]] = values
    vb = GL.buffer(np.hstack([uv.astype(np.float32), a]).tobytes())
    va = GL.vertex_array(prog, [(vb, "2f 4f", "u", "a")], GL.buffer(tri.astype(np.int32).tobytes()))
    t, m = GL.texture((w, h), 4, dtype="f4"), GL.texture((w, h), 1, dtype="f4")
    fb = GL.framebuffer([t, m])
    fb.use()
    fb.clear()
    GL.disable(moderngl.CULL_FACE | moderngl.DEPTH_TEST)
    va.render()
    img = np.frombuffer(t.read(), np.float32).reshape(h, w, 4)[::-1].copy()
    mask = np.frombuffer(m.read(), np.float32).reshape(h, w)[::-1] > 0.5
    if grow and mask.any():
        d, (i, j) = ndimage.distance_transform_edt(~mask, return_indices=True)
        img = img[i, j]
    return img, mask


def picture(name, box, w, h, alpha=False):
    """A part (x0, y0, x1, y1 from the top, 0..1) of one of MakeHuman's pictures, w x h, linear."""
    im = Image.open(mh.texture(name))
    im = im.convert("RGBA")
    W0, H0 = im.size
    im = im.resize((w, h), Image.LANCZOS, box=(box[0] * W0, box[1] * H0, box[2] * W0, box[3] * H0))
    a = np.asarray(im).astype(np.float32) / 255
    out = srgb_lin(a[..., :3])
    return np.dstack([out, a[..., 3]]) if alpha else out


def light(c):
    return c @ np.array([0.2126, 0.7152, 0.0722])


def folds(seed, h, w, X):
    """The relief of soft folds in cloth: X (h, w, 3) is the place on the body in decimetres."""
    rng = np.random.default_rng(seed)
    out = np.zeros((h, w))
    warp = np.zeros_like(X)
    for k in range(3):
        A = rng.normal(size=(3, 3)) * 0.9
        warp += np.sin(X @ A + rng.uniform(0, 6.3, 3)) * 0.35
    Y = X + warp
    for k in range(6):
        d = norm(rng.normal(size=3) * np.array([1.0, 0.55, 0.7]))
        f = rng.uniform(1.6, 5.0)
        r = 1 - np.abs(np.sin(Y @ d * f + rng.uniform(0, 6.3)))
        out += r ** 4 / f * (0.6 + 0.4 * np.sin(X @ rng.normal(size=3) * 0.8))
    return out


def relief(height, per_pixel):
    """A normal map from a height picture (first row on top): height in decimetres, per_pixel a pixel's size."""
    gy, gx = np.gradient(height)
    n = np.dstack([-gx / per_pixel, gy / per_pixel, np.ones_like(gx)])
    return norm(n)


def noise(h, w, seed, size):
    rng = np.random.default_rng(seed)
    a = ndimage.gaussian_filter(rng.normal(size=(h, w)), size, mode="wrap")
    return a / a.std()


class Sheet:
    """One rectangle of the atlas: what part of its own 0..1 picture it shows, and its pixels."""

    def __init__(self, box, w, h):
        self.box, self.w, self.h = box, w, h                        # box from the top left
        self.rgb = np.full((h, w, 3), NEUTRAL, np.float32)
        self.a = np.zeros((h, w), np.float32)
        self.n = np.dstack([np.zeros((h, w, 2)), np.ones((h, w))]).astype(np.float32)

    def local(self, uv):
        """uv (v up) in the piece's own picture to 0..1 in this rectangle (v up)."""
        x0, y0, x1, y1 = self.box
        return np.column_stack([(uv[:, 0] - x0) / (x1 - x0), 1 - ((1 - uv[:, 1]) - y0) / (y1 - y0)])


def draw_on_mask(sheet, piece):
    return paint_uv(sheet.local(piece.uv), piece.tri, np.ones((len(piece.uv), 1)), sheet.w, sheet.h, 0)[1]


def border(piece):
    """The corners on the piece's open edges."""
    t = piece.src[piece.tri]
    e = np.sort(np.vstack([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]]), axis=1)
    u, n = np.unique(e, axis=0, return_counts=True)
    return np.nonzero(np.isin(piece.src, u[n == 1]))[0]


def draw_on(sheet, piece, values):
    return paint_uv(sheet.local(piece.uv), piece.tri, values, sheet.w, sheet.h)


def shade_of(V, tri, src, count=48):
    """How open each place is to the sky (0..1): fewer free ways out in folds, under the arms, under the chin."""
    from mathutils.bvhtree import BVHTree
    from mathutils import Vector
    P = V[src]
    t = BVHTree.FromPolygons([tuple(p) for p in P], [tuple(map(int, f)) for f in tri])
    N = corner_normals(P, tri, src)
    first = np.unique(src, return_index=True)[1]
    rng = np.random.default_rng(3)
    D = norm(rng.normal(size=(count, 3)))
    out = np.ones(src.max() + 1)
    for i in first:
        n, p = N[i], P[i] + N[i] * 0.03
        d = D * np.sign(D @ n)[:, None]
        c = d @ n
        free = sum(ck for dk, ck in zip(d, c) if t.ray_cast(Vector(p), Vector(dk), 2.5)[0] is None)
        out[i if False else src[i]] = free / c.sum()
    return out[src]


def skin_sheet(sheet, piece, body, file, bare_scalp=None):
    """The photographed skin as light and dark round its own middle tone."""
    c = picture(file, sheet.box, sheet.w, sheet.h)
    mid = np.median(picture(file, (0.70, 0.42, 0.95, 0.50), 128, 64).reshape(-1, 3), axis=0)
    r = c / mid
    r = 1 + (r - 1) * 0.85
    sheet.rgb = np.clip(r * NEUTRAL, 0, 1).astype(np.float32)
    return c


WRIST = {}                                                          # where the bit of arm by the hand finds its colour (hand_sheet)


def hand_sheet(sheet, piece):
    """The skin of the player's own hands (Resources/Hands, hands3d/skin2.py), smaller. Alpha: the nails (their colour is the skin's
    second one, TvHuman.Wears)."""
    own = os.path.join(HERE, "..", "..", "Assets", "Resources", "Hands")
    pic = np.asarray(Image.open(os.path.join(own, "HandSkin.png")).convert("RGBA")).astype(np.float32) / 255
    rel = np.asarray(Image.open(os.path.join(own, "HandRelief.png")).convert("RGB")).astype(np.float32) / 255
    x0, y0, x1, y1 = sheet.box
    u, v = np.meshgrid(x0 + (np.arange(sheet.w) + 0.5) / sheet.w * (x1 - x0), 1 - y0 - (np.arange(sheet.h) + 0.5) / sheet.h * (y1 - y0))
    u = 0.5622 + np.abs(0.5622 - u)                                 # (the player's hand is the other half of the skin's picture)
    k = 0.985 / (0.765 - 0.568)                                     # hands3d/tex.py: lay
    at = [(1 - ((v - 0.006) * k + 0.006)) * pic.shape[0] - 0.5, ((u - 0.568) * k + 0.007) * pic.shape[1] - 0.5]
    step = pic.shape[1] * k * (x1 - x0) / sheet.w                   # how many of its points go to one here
    get = lambda q: np.dstack([ndimage.map_coordinates(ndimage.gaussian_filter(q[..., c], step * 0.42), at, order=1, mode="nearest") for c in range(q.shape[2])])
    r = get(srgb_lin(pic[..., :3])) / 0.62
    nail = np.clip(get(rel[..., 2:])[..., 0], 0, 1)
    sheet.rgb = np.clip(np.where(nail[..., None] > 0.5, r, 1 + (r - 1) * 1.1) * NEUTRAL, 0, 1).astype(np.float32)
    s = get(rel[..., :2]) * 2 - 1
    s = s * np.array([-1.6, 1.6])                                   # (that other half, so the other way across)
    sheet.n = norm(np.dstack([s, np.ones(s.shape[:2])])).astype(np.float32)
    sheet.a = nail.astype(np.float32)
    # The bit of arm by the hand lies elsewhere in the skin's picture: it gets the arm's own colour from a spot no hand uses
    used = ndimage.distance_transform_edt(draw_on_mask(sheet, piece) == 0)
    used[:12] = used[-12:] = 0
    used[:, :12] = used[:, -12:] = 0
    i, j = np.unravel_index(used.argmax(), used.shape)
    uv = sheet.local(piece.uv)
    arm = piece.uv[(uv < -0.02).any(1) | (uv > 1.02).any(1)]
    skin = "skin_young_caucasian_male_bare.jpg"
    mid = np.median(picture(skin, (0.70, 0.42, 0.95, 0.50), 128, 64).reshape(-1, 3), axis=0)
    whole = picture(skin, (0, 0, 1, 1), 1024, 1024)
    c = whole[np.clip(((1 - arm[:, 1]) * 1024).astype(int), 0, 1023), np.clip((arm[:, 0] * 1024).astype(int), 0, 1023)].mean(0) / mid
    print("the wrist's spot", used.max(), c)
    spot = np.zeros(sheet.a.shape, bool)
    spot[i - 8:i + 9, j - 8:j + 9] = True
    sheet.rgb[spot], sheet.a[spot], sheet.n[spot] = (1 + (c - 1) * 0.85) * NEUTRAL, 0, (0, 0, 1)
    sheet.keep = spot
    WRIST["uv"] = [(j + 0.5) / sheet.w, 1 - (i + 0.5) / sheet.h]


def head_sheet(sheet, piece, body, sex):
    V = body.V0
    bare = f"skin_young_caucasian_{sex}_bare.jpg"
    c = skin_sheet(sheet, piece, body, bare)
    painted = picture(f"skin_young_caucasian_{sex}.jpg", sheet.box, sheet.w, sheet.h)
    P = V[piece.src]
    pos, mask = draw_on(sheet, piece, P)
    # only the face's own islands (the bit of chest under the collar shares the picture)
    ao = shade_of(V, piece.tri, piece.src)
    ao, _ = draw_on(sheet, piece, ao[:, None])
    sheet.rgb *= (0.45 + 0.55 * smooth(0.1, 0.85, ao[..., :1])).astype(np.float32)
    grey = light(sheet.rgb)[..., None] / light(NEUTRAL * np.ones(3)) * NEUTRAL * np.ones(3)
    sheet.rgb = (grey + (sheet.rgb - grey) * 0.62).astype(np.float32)   # the photographs' blotches and red lids, calmer
    # lips a little redder, cheeks warmer
    x, y, z = np.abs(pos[..., 0]), pos[..., 1], pos[..., 2]
    eye = body.V0[H.joints["eye.L____head"]].mean(0)
    cheek = np.exp(-(((x - 0.42) / 0.22) ** 2 + ((y - eye[1] + 0.36) / 0.2) ** 2)) * (z > 0.9)
    sheet.rgb *= 1 - cheek[..., None] * np.array([-0.03, 0.10, 0.08])
    # brows and lashes: seen straight from the front and laid on the skin
    look = 1024
    lo, hi = np.array([-0.8, eye[1] - 0.55]), np.array([0.8, eye[1] + 0.75])

    def front(pname, file):
        p = proxy(pname)
        q = p.verts(V)
        src, k, tri = split(p.faces, p.face_uvs)
        uv, _ = paint_uv((q[src][:, :2] - lo) / (hi - lo), tri, p.uvs[k], look, look, 0)
        t = np.asarray(Image.open(mh.texture(file)).convert("RGBA")).astype(float)[..., 3] / 255
        i = np.clip(((1 - uv[..., 1]) * t.shape[0]).astype(int), 0, t.shape[0] - 1)
        j = np.clip((uv[..., 0] * t.shape[1]).astype(int), 0, t.shape[1] - 1)
        a = t[i, j] * (np.abs(uv[..., :2]).sum(-1) > 0)
        a = ndimage.gaussian_filter(a, 0.7)
        u = ((pos[..., 0] - lo[0]) / (hi - lo)[0] * look, (1 - (pos[..., 1] - lo[1]) / (hi - lo)[1]) * look)
        return ndimage.map_coordinates(a, [u[1], u[0]], order=1, cval=0) * (z > 0.7) * mask
    brow = front("eyebrows_eyebrow012" if sex == "male" else "eyebrows_eyebrow001", "eyebrows_eyebrow012.png" if sex == "male" else "eyebrows_eyebrow004.png")
    lash = front("eyelashes_eyelashes02", "eyelashes_eyelashes02.png")
    sheet.rgb *= (1 - 0.85 * np.clip(lash, 0, 1) * (1.0 if sex == "female" else 0.65))[..., None]
    # the scalp's stubble is the difference between the two skins; beard: chin, jaw and lip
    scalp = np.clip((light(c) - light(painted)) / np.maximum(light(c), 0.05) * 2.6, 0, 1) * (pos[..., 1] > eye[1] - 0.45)
    scalp = ndimage.gaussian_filter(scalp, 1.2) * smooth(eye[1] + 0.25, eye[1] + 0.55, pos[..., 1] + 0.75 * smooth(0.7, 0.2, z))
    mouth = H.joint(V, "oris05____head")[1] - 0.05
    grain = 0.75 + 0.25 * np.clip(noise(sheet.h, sheet.w, 4, 0.8), -1.5, 1.5)
    top = mouth + 0.02 + 0.52 * smooth(0.28, 0.72, x)
    beard = smooth(0.08, -0.10, y - top) * smooth(mouth - 1.05, mouth - 0.72, y + 0.25 * smooth(0.9, 0.3, z)) * smooth(-0.05, 0.25, z)
    beard *= 1 - np.exp(-((x / 0.30) ** 4 + ((y - mouth) / 0.13) ** 4))
    tash = np.exp(-((x / 0.34) ** 4 + ((y - mouth - 0.21) / 0.075) ** 4)) * (z > 1.0)
    beard = np.clip(np.maximum(beard, tash) * grain, 0, 1)
    full = np.maximum(np.clip(brow * 1.15, 0, 1), np.clip(scalp, 0, 1))
    sheet.a = np.where(full > 0.04, 0.5 + 0.5 * full, 0.5 * beard).astype(np.float32)
    # in the eyes' openings an eye is painted, for heads far off that have no eyeballs
    holes, count = ndimage.label(~draw_on_mask(sheet, piece))
    edge = set(np.unique(np.concatenate([holes[0], holes[-1], holes[:, 0], holes[:, -1]])))
    for k in range(1, count + 1):
        hole = holes == k
        if k in edge or not 0.0002 < hole.mean() < 0.02:
            continue
        yy, xx = np.nonzero(hole)
        at = pos[yy, xx].mean(0)
        if abs(at[1] - eye[1]) > 0.25:
            continue
        d = np.hypot((np.arange(sheet.h)[:, None] - yy.mean()) / np.ptp(yy), (np.arange(sheet.w)[None] - xx.mean()) / np.ptp(yy))
        iris = smooth(0.62, 0.5, d)[..., None]
        paint = NEUTRAL * (1.35 * (1 - iris) + 0.32 * iris) * np.array([0.9, 1.0, 1.1])
        sheet.rgb = np.where(hole[..., None], paint, sheet.rgb).astype(np.float32)
        sheet.a[hole] = 0
        sheet.keep = getattr(sheet, "keep", np.zeros_like(hole)) | hole
    bump = light(c) / np.maximum(ndimage.gaussian_filter(light(c), 6), 1e-3)
    sheet.n = relief(bump * (0.012 if sex == "male" else 0.006), 0.0045 * 512 / sheet.w * 0.7).astype(np.float32)


def eye_sheet(sheet):
    """Iris and white as shares of the person's own colours, with the shade the lids throw on the ball."""
    n = max(sheet.w, sheet.h)
    big = iris.paint("grey", 3, n * 2)
    lum = light(big)
    yy, xx = (np.mgrid[:n * 2, :n * 2] + 0.5) / (n * 2)
    r, shade = np.full_like(lum, 9.0), np.ones_like(lum)
    for cx, cy in iris.MIDDLES:
        d = np.hypot(xx - cx, yy - cy) / iris.RIM
        mine = d < 2.4
        up, side = (cy - yy) / iris.RIM, np.abs(xx - cx) / iris.RIM
        dark = 0.12 + 0.60 * smooth(-0.1, 0.8, up) + 0.22 * smooth(-0.55, -1.1, up) + 0.38 * smooth(0.9, 2.0, side)
        shade = np.where(mine, 1 - np.clip(dark, 0, 0.75), shade)
        r = np.where(mine, d, r)
    k = smooth(1.05, 0.95, r)
    mid = np.median(lum[(r > 0.5) & (r < 0.7)])
    on = np.clip(lum / mid, 0, 1.5) * 1.05                          # the person's iris colour, its rim and threads
    white = big / 0.80 * 0.60
    rgb = ((1 - k[..., None]) * white + (k * on)[..., None]) * shade[..., None] * NEUTRAL
    im = lambda a: np.asarray(Image.fromarray(a.astype(np.float32)).resize((sheet.w, sheet.h), Image.BOX))
    sheet.rgb = np.stack([im(rgb[..., c]) for c in range(3)], axis=-1).astype(np.float32)
    sheet.a = im(k).astype(np.float32)


def shirt_sheet(sheet, piece, body, design):
    """A knitted sports top; the second colour in one of five designs."""
    P = piece.place(AVG)[piece.src]
    pos, mask = draw_on(sheet, piece, P)
    X, Y, Z = pos[..., 0], pos[..., 1], pos[..., 2]
    ax = np.abs(X)

    def s(d):                                                       # inside where d < 0, soft over a pixel or two
        gy, gx = np.gradient(d)
        return np.clip(0.5 - d / np.clip(np.hypot(gx, gy), 1e-4, 12.0 / sheet.w) / 1.6, 0, 1)
    arm = np.zeros_like(X)
    for side in (".L", ".R"):
        t = along(AVG, "upperarm01" + side, "lowerarm01" + side, pos[..., :3])
        t2 = along(AVG, "lowerarm01" + side, "wrist" + side, pos[..., :3])
        m = (X > 0) == (side == ".L")
        arm = np.where(m, np.where(t < 1, t, 1 + np.maximum(t2, 0)), arm)
    sleeve = s(0.02 - (ax - 1.45 - np.maximum(0, 5.3 - Y) * 0.05)) * (ax > 1.2)
    raglan = s(-(ax - 0.62 - (6.0 - Y) * 0.72)) * (Y > 3.4)
    a = np.zeros_like(X)
    if design == 1:                                                 # a chevron over the chest, raglan sleeves
        v = Y - (4.35 + ax * 0.62)
        a = np.maximum(np.maximum(s(-0.30 - v), s(np.abs(v + 0.62) - 0.11)), raglan)
    elif design == 2:                                               # a sweep across, the sleeves with rings
        v = Y - (3.9 + X * 0.55 * np.sign(Z + 0.2) + 0.10 * X * X)
        a = np.maximum(s(np.abs(v) - 0.60), np.maximum(s(np.abs(v - 0.95) - 0.07), s(np.abs(v + 0.95) - 0.07))) * (1 - raglan)
        a = np.maximum(a, s(np.abs(arm - 0.35) - 0.05) * raglan)
    elif design == 3:                                               # panels down the sides and a yoke
        side_line = 1.05 + 0.28 * np.cos((Y - 2.6) * 1.1)
        a = np.maximum(s(side_line - ax) * (1 - raglan), s(5.15 + 0.12 * ax - Y))
    elif design == 4:                                               # three bands, plain sleeves with a stripe on top
        for k, (y0, w) in enumerate(((4.55, 0.34), (3.95, 0.16), (3.55, 0.08))):
            a = np.maximum(a, s(np.abs(Y - y0) - w) * (1 - raglan))
        a = np.maximum(a, s(np.abs(Z + 0.35) - 0.16) * raglan * (Y > 0))
    rim = piece.src[np.unique(border(piece))]                       # the collar: beside the top's upper edge
    rim = piece.place(AVG)[rim[piece.place(AVG)[rim][:, 1] > 5.0]]
    rim_far = cKDTree(rim).query(pos[..., :3].reshape(-1, 3))[0].reshape(X.shape)
    collar = s(rim_far - 0.24) * (Y > 4.8)
    a = a * (1 - collar) + collar * (1.0 if design else 0.0)
    cuff = s(1.93 - arm) * (ax > 2.5)
    if design:
        a = np.maximum(a * (1 - cuff), cuff)
    h = folds(11 + design, sheet.h, sheet.w, pos[..., :3]) * 0.10
    h *= 0.35 + 0.65 * np.maximum(smooth(3.4, 2.0, Y), np.maximum(np.exp(-((arm - 1.0) / 0.25) ** 2) * (ax > 2), np.exp(-((ax - 1.55) / 0.5) ** 2 - ((Y - 4.6) / 0.7) ** 2)))
    seam = np.exp(-((ax - 0.62 - (6.0 - Y) * 0.72) / 0.035) ** 2) * (Y > 3.4) * 0.012
    h = h - seam - 0.02 * np.exp(-((rim_far - 0.24) / 0.03) ** 2) * (Y > 4.8)
    cloth_look(sheet, piece, h, mask, 0.55, 0.05, body)
    sheet.a = np.clip(a, 0, 1).astype(np.float32)


def cloth_look(sheet, piece, height, mask, depth, weave, body=None):
    """The relief, and the light and dark it makes: hollows darker, ridges lighter; the weave as fine grain."""
    scale = 0.0155 * 512 / sheet.w
    broad = ndimage.gaussian_filter(height, 7 * sheet.w / 512)
    cavity = np.clip((height - broad) * 14, -1, 1)
    n = relief(ndimage.gaussian_filter(height, 0.8), scale)
    sheet.n = np.where(mask[..., None], n, sheet.n).astype(np.float32)
    g = 1 + 0.30 * depth * cavity + weave * np.clip(noise(sheet.h, sheet.w, 5, 0.6), -2, 2) * 0.5 + 0.03 * noise(sheet.h, sheet.w, 6, 9)
    ao = shade_of(piece.place(AVG), piece.tri, piece.src, 32)
    ao, _ = draw_on(sheet, piece, ao[:, None])
    g = g * (0.62 + 0.38 * smooth(0.15, 0.8, ao[..., 0]))
    sheet.rgb = np.clip(NEUTRAL * g[..., None] * np.ones(3), 0, 1).astype(np.float32)


def photo_sheet(sheet, file, normal=None, mid=None, keep=0.0, limit=2.3, blur_logo=None):
    """A photographed piece as light and dark round its middle."""
    c = picture(file, sheet.box, sheet.w, sheet.h)
    l = light(c)
    inside = l > 0.004
    m = mid or np.median(l[inside])
    r = np.clip(l / m, 0.12, limit)[..., None] * np.ones(3)
    sheet.rgb = np.clip(r * NEUTRAL, 0, 1).astype(np.float32)
    if normal:
        n = picture(normal, sheet.box, sheet.w, sheet.h)
        n = lin_srgb(n) * 2 - 1
        sheet.n = norm(n).astype(np.float32)
    return c


def drawn_out(q, way, reach):
    """A picture drawn out along the strands: the mean over `reach` pixels each way (way: x, y per pixel, length 1)."""
    h, w = q.shape
    total, count = q.copy(), 1
    for sign in (1, -1):
        y, x = np.mgrid[0:h, 0:w].astype(np.float32)
        d = way * sign
        for _ in range(reach):
            at = np.array([y.ravel(), x.ravel()])
            step = np.stack([ndimage.map_coordinates(way[..., k], at, order=0, mode="nearest").reshape(h, w) for k in (0, 1)], -1)
            step *= np.where((step * d).sum(-1, keepdims=True) < 0, -1, 1)      # a strand has no front or back: go on the same way
            d = step
            x, y = x + d[..., 0], y + d[..., 1]
            total += ndimage.map_coordinates(q, np.array([y.ravel(), x.ravel()]), order=1, mode="nearest").reshape(h, w)
            count += 1
    return total / count


def hair_sheet(sheet, pname):
    f = mh.texture(pname + "_dye.png")
    im = Image.open(f).convert("RGBA")
    a = np.asarray(im).astype(np.float32) / 255
    # colours under see-through places come from the nearest hair, so no light rim shows
    solid = a[..., 3] > 0.35
    i, j = ndimage.distance_transform_edt(~solid, return_indices=True)[1]
    rgb = a[i, j, :3]
    x0, y0, x1, y1 = [int(round(v * s)) for v, s in zip(sheet.box, (a.shape[1], a.shape[0]) * 2)]
    get = lambda q: np.asarray(Image.fromarray((np.clip(q[y0:y1, x0:x1], 0, 1) * 255).astype(np.uint8)).resize((sheet.w, sheet.h), Image.LANCZOS)).astype(np.float32) / 255
    l = light(srgb_lin(get(rgb)))
    al = get(a[..., 3])
    l = l / max(np.median(l[al > 0.6]), 0.02)
    # Which way the hair lies: along the edges in its picture. Then strands are drawn that way, thin and thick
    g = ndimage.gaussian_filter
    L = np.log(l + 0.05)
    gx, gy = g(L, 1.0, order=(0, 1)), g(L, 1.0, order=(1, 0))
    if pname == "hair_long01":                                      # (a pale picture with hardly any strands: straight down)
        way = np.dstack([np.zeros_like(l), np.ones_like(l)])
    else:
        xx, yy, xy = g(gx * gx, 6), g(gy * gy, 6), g(gx * gy, 6)
        turn = 0.5 * np.arctan2(2 * xy, xx - yy) + np.pi / 2
        way = np.dstack([np.cos(turn), np.sin(turn)])
    way = way.astype(np.float32)
    rng = np.random.default_rng(5)
    unit = lambda q: (q - q.mean()) / q.std()
    strand = unit(drawn_out(g(rng.normal(size=l.shape), 0.55).astype(np.float32), way, 26))
    lock = unit(drawn_out(g(rng.normal(size=l.shape), 2.6).astype(np.float32), way, 30))
    if pname == "hair_long01":
        l = l / np.maximum(g(l, 40), 0.05) ** 0.75
        l = l * (0.92 + 0.12 * np.cos(np.linspace(0, 9, l.shape[0]))[:, None])
        l /= max(np.median(l[al > 0.6]), 0.02)
    if pname == "hair_elvs_double_mh_braid":                        # (its braids are painted much darker than the hair on the head)
        m = (al > 0.35).astype(np.float32)
        l = l / np.maximum(g(l * m, 30) / np.maximum(g(m, 30), 0.02), 0.08) ** 0.9
        l /= max(np.median(l[al > 0.6]), 0.02)
    l = 1 + (l - 1) * 0.8
    # broad locks, each a shade of its own, dark in the gaps between them; the roots darker than the tips
    broad = unit(drawn_out(g(rng.normal(size=l.shape), 5.5).astype(np.float32), way, 34))
    l = l * np.exp(0.17 * strand + 0.25 * lock + 0.17 * broad - 0.22 * np.clip(-lock - 0.6, 0, 2))
    # Where the hair thins out it ends in strands, not in a line
    soft = g(al, 3.0)
    sheet.a = np.clip(soft + (0.17 * strand + 0.13 * lock) * np.clip(4 * soft * (1 - soft), 0, 1), 0, 1).astype(np.float32)
    l = np.clip(l, 0.16, 2.3)
    sheet.rgb = (l[..., None] * NEUTRAL * np.ones(3)).astype(np.float32)
    sheet.n = relief(0.012 * strand + 0.034 * lock + 0.020 * broad, 0.045 * 512 / sheet.w).astype(np.float32)


def digit_sheet(sheet):
    """The ten digits in a row, dark on a white bib with a strip of the club's colour (alpha 1 is the ink)."""
    from PIL import ImageDraw, ImageFont
    big = 4
    im = Image.new("L", (sheet.w * big, sheet.h * big), 0)
    d = ImageDraw.Draw(im)
    cell = sheet.w * big / 10
    for font in ("DejaVuSans-Bold.ttf", "LiberationSans-Bold.ttf", "Arial Bold.ttf"):
        try:
            face = ImageFont.truetype(font, int(cell * 1.12))
            break
        except OSError:
            face = None
    for k in range(10):
        d.text((cell * (k + 0.5), sheet.h * big * 0.56), str(k), 255, face, anchor="mm")
    sheet.a = np.asarray(im.resize((sheet.w, sheet.h), Image.BOX)).astype(np.float32) / 255
    y = np.linspace(0, 1, sheet.h)[:, None]
    sheet.a = np.maximum(sheet.a, ((y < 0.13) | (y > 0.965)).astype(np.float32))
    sheet.rgb[:] = NEUTRAL


def uv_box(uv, pad=0.006):
    lo, hi = uv.min(0), uv.max(0)
    return (max(0, lo[0] - pad), max(0, 1 - hi[1] - pad), min(1, hi[0] + pad), min(1, 1 - lo[1] + pad))


def pack(sizes, side):
    """Puts rectangles in a square, tallest first (skyline)."""
    sky = [(0, 0, side)]
    out = {}
    for name in sorted(sizes, key=lambda n: (-sizes[n][1], -sizes[n][0])):
        w, h = sizes[name]
        best = None
        for i in range(len(sky)):
            x = sky[i][0]
            if x + w > side:
                break
            y, left, j = 0, w, i
            while left > 0:
                y = max(y, sky[j][1])
                left -= sky[j][2]
                j += 1
            if y + h <= side and (best is None or (y, x) < best[:2]):
                best = (y, x)
        if best is None:
            return None
        y, x = best
        out[name] = (x, y)
        new = []
        for sx, sy, sw in sky:
            if sx + sw <= x or sx >= x + w:
                new.append((sx, sy, sw))
                continue
            if sx < x:
                new.append((sx, sy, x - sx))
            if sx + sw > x + w:
                new.append((x + w, sy, sx + sw - x - w))
        new.append((x, y + h, w))
        sky = sorted(new)
    return out


# ---------- all of it ----------

SHEETS = {   # pixels wide for each piece's part of its picture (the height follows), at full size
    "head": 700, "eyes": 150, "hands": 440, "body": 250, "tights": 300, "shorts": 260, "jeans": 480, "tee": 420, "buttoned": 420,
    "digits": 480, "jacket": 520, "trainers": 270, "leather": 230, "skirt": 200,
}


def build(out):
    bodies = {n: Body(n) for n in ("man", "woman", "child")}
    allp = pieces()
    by = {}
    for p in allp:
        by.setdefault(p.sheet, []).append(p)
    boxes = {s: uv_box(np.vstack([p.uv for p in ps])) for s, ps in by.items()}
    todo = {}
    for s in by:
        if s == "digits":
            boxes[s] = (0, 0, 1, 0.18)
        if s == "head":
            boxes[s] = uv_box(np.vstack([q.uv[q.uv[:, 0] > 0.63] for q in by[s]]))
        if s == "hands":
            boxes[s] = uv_box(np.vstack([q.uv[q.uv[:, 1] < 0.2] for q in by[s]]))
        names = [("head_m", "head"), ("head_f", "head")] if s == "head" else [(f"shirt{d}", s) for d in range(5)] if s == "shirt" else [(s, s)]
        for n, k in names:
            todo[n] = k
    scale = 1.0
    while True:
        sizes = {}
        for n, s in todo.items():
            x0, y0, x1, y1 = boxes[s]
            if s.startswith("hair_"):
                continue
            w = SHEETS.get(s, 430 if s == "shirt" else 300) * scale
            sizes[n] = (int(w) + 8, int(w * (y1 - y0) / (x1 - x0)) + 8)
        sizes["plain"] = (16, 16)
        at = pack(sizes, SIZE)
        if at:
            break
        scale *= 0.985
    print("atlas scale %.2f" % scale)
    # the hair has a picture of its own, as sharp as fits
    scale = 1.4
    while True:
        hair = {}
        for n, s in todo.items():
            if s.startswith("hair_"):
                x0, y0, x1, y1 = boxes[s]
                hair[n] = (int(600 * scale) + 8, int(600 * scale * (y1 - y0) / (x1 - x0)) + 8)
        spots = pack(hair, SIZE)
        if spots:
            break
        scale *= 0.985
    print("hair scale %.2f" % scale)
    sizes.update(hair)
    at.update(spots)
    man = bodies["man"]
    sheets = {}
    for n, s in todo.items():
        sh = Sheet(boxes[s], sizes[n][0] - 8, sizes[n][1] - 8)
        sheets[n] = sh
        p = by[s][0]
        if s == "head":
            head_sheet(sh, p, bodies["man" if n == "head_m" else "woman"], "male" if n == "head_m" else "female")
        elif s == "eyes":
            eye_sheet(sh)
        elif s == "hands":
            hand_sheet(sh, p)
        elif s == "body":
            skin_sheet(sh, p, man, "skin_young_caucasian_male_bare.jpg")
        elif s == "shirt":
            shirt_sheet(sh, p, man, int(n[-1]))
        elif s == "tights":
            P = p.place(AVG)[p.src]
            pos, mask = draw_on(sh, p, P)
            h = folds(31, sh.h, sh.w, pos[..., :3]) * 0.05 * (0.25 + np.exp(-((pos[..., 1] + 3.7) / 0.6) ** 2) + np.exp(-((pos[..., 1] + 6.6) / 0.6) ** 2))
            cloth_look(sh, p, h, mask, 0.6, 0.03)
            c = light(picture("outfit_female_sportsuit01_dye.jpg", sh.box, sh.w, sh.h))
            sh.a = smooth(0.6, 0.85, c).astype(np.float32) * mask
        elif s == "shorts":
            pos, mask = draw_on(sh, p, p.place(AVG)[p.src])
            h = folds(37, sh.h, sh.w, pos[..., :3]) * 0.10
            cloth_look(sh, p, h, mask, 0.7, 0.03)
            ax = np.abs(pos[..., 0])
            sh.a = (np.clip((ax - 1.62) / 0.03, 0, 1) * (np.abs(pos[..., 2] - 0.1) < 0.28)).astype(np.float32)
        elif s == "jeans":
            photo_sheet(sh, "outfit_male_casualsuit02_dye.jpg", "outfit_male_casualsuit02_normal.jpg", limit=1.6)
        elif s == "tee":
            pos, mask = draw_on(sh, p, p.place(AVG)[p.src])
            h = folds(41, sh.h, sh.w, pos[..., :3]) * 0.09
            cloth_look(sh, p, h, mask, 0.6, 0.03)
            n0 = lin_srgb(picture("outfit_male_casualsuit06_normal.jpg", sh.box, sh.w, sh.h)) * 2 - 1
            sh.n = norm(sh.n * 0.5 + norm(n0) * np.array([1, 1, 0.6])).astype(np.float32)
        elif s == "buttoned":
            c = photo_sheet(sh, "outfit_male_casualsuit03_solid.jpg", "outfit_male_casualsuit03_normal.jpg", limit=1.5)
            d = light(picture("outfit_male_casualsuit03_dye.jpg", sh.box, sh.w, sh.h))
            sh.a = smooth(0.35, 0.75, d).astype(np.float32) * 0.8
        elif s == "jacket":
            photo_sheet(sh, "outfit_male_casualsuit05.jpg", "outfit_male_casualsuit05_normal.jpg", limit=2.0)
        elif s == "trainers":
            c = photo_sheet(sh, "outfit_shoes05.jpg", mid=0.42, limit=1.7)
            l = light(c)
            sh.a = np.zeros_like(l)
            x0, y0, x1, y1 = sh.box
            yy = np.linspace(y0, y1, sh.h)[:, None] * np.ones(sh.w)
            xx = np.linspace(x0, x1, sh.w)[None] * np.ones((sh.h, 1))
            sole = (yy < 0.29) & (xx > 0.22)
            sh.a = (sole & (l > 0.02)).astype(np.float32)
            sock = (yy > 0.84) & (xx > 0.74)
            sh.rgb[sock] = (c[sock] / np.median(l[sock]) * NEUTRAL).clip(0, 1)
            sh.rgb[sole & (l > 0.02)] = NEUTRAL
        elif s == "skirt":
            yy, xx = np.mgrid[:sh.h, :sh.w] / np.array([sh.h, sh.w])[:, None, None]
            h = 0.10 * (np.sin(xx * 6.283 * 14 + np.sin(yy * 3) * 0.6) + 0.5 * np.sin(xx * 6.283 * 23 + 1)) * smooth(0.1, 0.6, yy)
            sh.n = relief(h, 0.02 * 512 / sh.w).astype(np.float32)
            sh.rgb = (NEUTRAL * (1 + 1.5 * h + 0.02 * noise(sh.h, sh.w, 9, 0.7))[..., None] * np.ones(3)).astype(np.float32)
        elif s == "digits":
            digit_sheet(sh)
        elif s == "leather":
            photo_sheet(sh, "outfit_shoes01.jpg", mid=0.16, limit=2.0)
        elif s.startswith("hair_"):
            hair_sheet(sh, HAIR[s[5:]][0])
    blank_outside(sheets, by, todo)
    plain = sheets["plain"] = Sheet((0, 0, 1, 1), 8, 8)
    col = write_pictures(out, sheets, at)
    write_meshes(out, bodies, allp, sheets, at, col)


def blank_outside(sheets, by, todo):
    """What no piece uses in its picture: plain, blended from the nearest used place (no writing, no seams)."""
    for n, sh in sheets.items():
        m = np.zeros((sh.h, sh.w), bool)
        for p in by[todo[n]]:
            if todo[n] == "digits":
                m[:] = True
            m |= paint_uv(sh.local(p.uv), p.tri, np.ones((len(p.uv), 1)), sh.w, sh.h, 0)[1]
        m = ndimage.binary_dilation(m, iterations=2) | getattr(sh, "keep", False)
        if m.any():
            i, j = ndimage.distance_transform_edt(~m, return_indices=True)[1]
            sh.rgb = sh.rgb[i, j]
            if not n.startswith("hair_"):
                sh.a = sh.a[i, j]
            sh.n = sh.n[i, j]


def write_pictures(out, sheets, at):
    col = np.zeros((SIZE, SIZE, 4), np.float32)
    nor = np.zeros((SIZE, SIZE, 3), np.float32)
    col[..., :3], nor[..., 2] = NEUTRAL, 1
    hair = np.zeros((SIZE, SIZE, 4), np.float32)                    # light (its root), the relief's x and y, where there is hair
    hair[..., :3] = NEUTRAL ** 0.5, 0.5, 0.5
    pad = lambda q: np.pad(q, ((4, 4), (4, 4), (0, 0)), "edge")
    for n, sh in sheets.items():
        x, y = at[n]
        if n.startswith("hair_"):
            q = np.dstack([np.sqrt(np.clip(sh.rgb[..., 0], 0, 1)), sh.n[..., :2] * 0.5 + 0.5, sh.a])
            hair[y:y + sh.h + 8, x:x + sh.w + 8] = pad(q)
            continue
        col[y:y + sh.h + 8, x:x + sh.w + 8] = pad(np.dstack([sh.rgb, sh.a]))
        nor[y:y + sh.h + 8, x:x + sh.w + 8] = pad(sh.n)
    rgb = lin_srgb(col[..., :3])
    img = (np.dstack([rgb, np.clip(col[..., 3], 0, 1)]) * 255 + 0.5).astype(np.uint8)
    Image.fromarray(img, "RGBA").save(os.path.join(out, "PeopleAtlas.png"))
    Image.fromarray((np.clip(hair, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(os.path.join(out, "PeopleHair.png"))
    n = Image.fromarray(((norm(nor) * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8), "RGB").resize((SIZE // 2, SIZE // 2), Image.BOX)
    n.save(os.path.join(out, "PeopleRelief.png"))
    shine = (lin_srgb(np.repeat(np.clip(hair[..., :1], 0, 1) ** 2, 3, 2)) * 255 + 0.5).astype(np.uint8)
    return img, np.dstack([shine, img[..., 3:]])


def hair_low(p):
    """How far down the hair reaches that is not a tail."""
    q = p.place(AVG)[p.src]
    return q[~p.tail[p.src], 1].min() if hasattr(p, "tail") else q[:, 1].min()


def near_hair(P, N, hair, tri, J):
    """0..1 at each corner of the head: under the hair or right beside it (so the hairline fades into the skin)."""
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    t = BVHTree.FromPolygons(hair.tolist(), tri.tolist())
    out = np.zeros(len(P))
    dm = 0.0585                                                     # a decimetre, for a person one high
    for i in np.nonzero(P[:, 1] > J[3][1])[0]:
        p, n = Vector(P[i]), Vector(N[i])
        d = t.find_nearest(p)[3]
        under = t.ray_cast(p - n * 0.02 * dm, n, 0.25 * dm)[0] is not None
        out[i] = max(0.9 if under else 0.0, 0.75 * float(smooth(0.13, 0.0, d / dm)))
    return out


def write_meshes(out, bodies, allp, sheets, at, col):
    """People.bytes: see TvPeopleData.cs, which reads it."""
    b = bytearray()
    names = list(MORPHS)
    s = lambda t: struct.pack("<B", len(t)) + t.encode()
    b += b"OMP2" + struct.pack("<BB", len(bodies), len(names))
    for m in names:
        b += s(m)
    # where each picture lies in the atlas: x0 y0 x1 y1 (v up)
    b += struct.pack("<B", len(sheets))
    order = list(sheets)
    for n in order:
        x, y = at[n]
        sh = sheets[n]
        b += s(n) + struct.pack("<4f", (x + 4) / SIZE, 1 - (y + 4 + sh.h) / SIZE, (x + 4 + sh.w) / SIZE, 1 - (y + 4) / SIZE)
    total = {}
    for bn, body in bodies.items():
        J = body.joints()
        b += s(bn) + J.astype("<f4").tobytes()
        mine = [p for p in allp if bn in p.bodies]
        b += struct.pack("<H", len(mine) * 4)
        roots = {}                                                  # how much hair's roots and shade colour the skin at each head corner
        for p in mine:
            sheet = {"head": "head_f" if bn == "woman" else "head_m", "shirt": "shirt0"}.get(p.sheet, p.sheet)

            def place(V, pose=body.pose, hand="fist"):
                if p.name == "hands":
                    V = body.hands.posed(V, hand, body.turn)
                q = p.place(V)
                if p.prepare:
                    N = corner_normals(q[p.src], p.tri, p.src)
                    n1 = np.zeros((len(q), 3))
                    n1[p.src] = N
                    q = p.prepare(body, V, q, n1)
                return body.out(pose(q, p.weights))[p.src]
            P = place(body.V0)
            tri = p.tri[:, [0, 2, 1]]                               # mirrored: turned the other way
            N = corner_normals(P, tri, p.src)
            if p.kind == "hair":                                    # lit as the head it lies on, with some of each lock's own shape
                away = P - (J[3] + (0, 0.05, 0))
                away[:, 1] = np.maximum(away[:, 1], 0.1 * np.hypot(away[:, 0], away[:, 2]) * np.sign(away[:, 1]))   # (what hangs below the head faces out, not
                N = norm(norm(N) * 0.45 + norm(away) * 0.75)                                                       # down: tails and long hair were dark)
            uv = sheets[sheet].local(p.uv)
            if p.sheet == "hands" or p.sheet == "head":             # a few corners reach onto the body's skin: any plain skin
                far = (uv < -0.02).any(1) | (uv > 1.02).any(1)
                uv[far] = WRIST["uv"] if p.sheet == "hands" else [0.93, 0.90]
            if p.sheet == "digits":                                 # the first digit's cell, a little inside it
                uv = np.column_stack([0.003 + p.uv[:, 0] * 0.094, 0.02 + p.uv[:, 1] * 0.96])
            uv = np.clip(uv, 0, 1)
            M = {}
            for m, V in body.morphs.items():
                if m in HOLDS and p.name != "hands":
                    continue
                d = place(V, hand=m if m in HOLDS else "fist") - P
                if np.abs(d).max() > 0.0006:
                    M[names.index(m)] = d
            w = p.weights @ TO16
            w = w[p.src]
            if p.kind == "hair":                                    # hair on the head; only what hangs low follows the neck and back
                y = P[:, 1]
                ny = J[3][1]
                k = smooth(ny + 0.005, ny - 0.07, y) * 0.75
                w = np.zeros((len(w), 21))
                w[:, 3], w[:, 2] = 1 - k, k * smooth(ny - 0.16, ny - 0.05, y)
                w[:, 1] = k - w[:, 2]
                if p.name[5:] in TAIL:                              # a tail or a braid swings on a bone of its own (TvHuman.Tail)
                    y0, y1 = TAIL[p.name[5:]]
                    t = smooth(y0, y1, p.place(AVG)[p.src, 1]) * p.tail[p.src]
                    w *= (1 - t)[:, None]
                    w[p.tail[p.src], 3] += w[p.tail[p.src], 1:3].sum(1)
                    w[p.tail[p.src], 1:3] = 0
                    w[:, 20] = t
            if p.name == "head":
                skin_at, skin_n, skin_used = P, N, []
            if p.kind == "hair":
                roots[p.name] = near_hair(skin_at, skin_n, P, tri, J)
            for lod in range(4):
                far = lod >= 2 and (p.kind == "hair" or p.name in ("tee", "shorts", "jacket", "skirt"))
                if far:                                             # far off: one closed shape in the hair's colour, no see-through picture
                    _, first, inv = np.unique(p.src, return_index=True, return_inverse=True)
                    weld = first[inv]
                    t = weld[tri]
                    t = t[(t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 0] != t[:, 2])]
                    if p.kind == "hair" and hair_low(p) > 5.6:       # short hair, or the hair on the head above a tail
                        tail = getattr(p, "tail", np.zeros(p.src.max() + 1, bool))[p.src]
                        hangs = tail[t].all(1)
                        t = np.vstack([shell(P, t[~hangs], np.arange(len(P)), J[3] + (0, 0.05, 0), 3 if lod == 2 else 2)]
                                      + ([thin(P, N, uv * 0, t[hangs], 70 if lod == 2 else 18)] if hangs.any() else []))
                    else:
                        t = thin(P, N, uv * 0, t, p.budget[lod])
                else:
                    t = tri
                    if p.name == "head" and lod >= 2:               # what is under the collar is left out
                        t = tri[AVG[p.src[tri], 1].min(1) > 5.35]
                    if p.name == "hands":                           # judged with the fingers out, where each is seen on its own
                        flat = place(body.V0, hand="open")
                        t = thin(flat, corner_normals(flat, tri, p.src), uv, t, p.budget[lod])
                    else:
                        t = thin(P, N, uv, t, p.budget[lod])
                used, inv = np.unique(t, return_inverse=True)
                t = inv.reshape(t.shape)
                t = mo_cache(t, len(used))
                total[bn, lod, p.name] = (len(t), len(used))
                if p.name == "head":
                    skin_used.append(used)
                q, n, u, g = P[used], N[used], uv[used], w[used]
                if p.name.startswith("bib") and lod:                # and the shirt under the bib is flatter
                    q = q + np.array([0, 0, np.sign(n[:, 2].mean())]) * 0.004 * lod
                if p.kind == "hair" and lod:           # fewer corners cut the corners: a little further out, or the scalp shows
                    way = q - (J[3] + (0, 0.07, 0))         # (from the middle of the head, so the locks stay together)
                    q = q + norm(way) * (0.0035 * lod * smooth(J[3][1] + 0.03, J[3][1] + 0.07, q[:, 1]))[:, None]
                if lod >= 2:                   # few corners: the light follows the simple shape
                    n = norm(n * 0.5 + corner_normals(q, t, np.unique(p.src[used], return_inverse=True)[1]))
                top = np.argsort(-g, axis=1)[:, :2]
                g2 = np.take_along_axis(g, top, 1)
                g2 /= g2.sum(1, keepdims=True)
                lo, hi = q.min(0), q.max(0)
                span = np.maximum(hi - lo, 1e-6)
                b += s(p.name) + struct.pack("<BBHHB", lod, 0 if far else {"cloth": 0, "skin": 1, "hair": 2, "eye": 3}[p.kind], len(used), len(t),
                                                order.index("plain" if far else sheet))
                b += np.concatenate([lo, span]).astype("<f4").tobytes()
                b += np.round((q - lo) / span * 65535).astype("<u2").tobytes()
                b += np.round(n * 127).astype("i1").tobytes()
                if far:
                    u = np.full_like(u, 0.5)
                b += np.round(u * 65535).astype("<u2").tobytes()
                sh, (x, y) = sheets["plain" if far else sheet], at["plain" if far else sheet]
                px = np.clip(x + 4 + (u[:, 0] * sh.w).astype(int), 0, SIZE - 1)
                py = np.clip(y + 4 + ((1 - u[:, 1]) * sh.h).astype(int), 0, SIZE - 1)
                b += col[p.kind == "hair" and not far][py, px].astype("u1").tobytes()             # the picture's colour there, for people drawn without it
                b += top.astype("u1").tobytes() + np.round(g2[:, 0] * 255).astype("u1").tobytes()
                b += t.astype("<u2").tobytes()
                mine_m = {k: d for k, d in M.items() if lod < 3 or names[k] not in HOLDS}   # (nobody sees the fingers in a crowd)
                b += struct.pack("<B", len(mine_m))
                for k, d in mine_m.items():
                    d = d[used]
                    big = max(np.abs(d).max(), 1e-6)
                    b += struct.pack("<Bf", k, big)
                    b += np.round(d / big * 32767).astype("<i2").tobytes() if names[k] in HOLDS else np.round(d / big * 127).astype("i1").tobytes()
        b += struct.pack("<B", len(roots))
        for n, a in roots.items():
            b += s(n)
            for used in skin_used:
                b += np.round(a[used] * 255).astype("u1").tobytes()
    open(os.path.join(out, "People.bytes"), "wb").write(bytes(b))
    print("People.bytes %.2f MB" % (len(b) / 1e6))
    for lod in range(4):
        print("man", lod, {n: v for (bn, l, n), v in total.items() if bn == "man" and l == lod})


def mo_cache(t, n):
    d = np.zeros(t.size, np.uint32)
    mo.optimize_vertex_cache(d, t.astype(np.uint32).ravel(), vertex_count=n)
    return d.reshape(-1, 3).astype(np.int64)


if __name__ == "__main__":
    target = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "..", "..", "Assets", "Resources", "People")
    os.makedirs(target, exist_ok=True)
    build(target)
