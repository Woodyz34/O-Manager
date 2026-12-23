"""Heads with a real person's measures.

MakeHuman's sliders reach far outside what people look like (jaws as wide as the skull, tiny staring eyes). Here a head
is instead measured the way anthropologists do it (Farkas' tables of young adults, in shares of the width between the
cheek bones), a person draws measures of their own from the spread real people have, and solve() turns the sliders until
the head has them. The portraits and the 3D people share it.
"""
import numpy as np
from scipy.interpolate import PchipInterpolator

# measure: (men mean, women mean, spread); all divided by the width over the cheek bones
AIM = {
    "face": (0.850, 0.835, 0.028),      # root of the nose (between the eyes) to under the chin
    "head": (1.660, 1.640, 0.030),      # crown to under the chin
    "jaw": (0.820, 0.780, 0.020),       # over the jaw's corners, at the height of the mouth
    "chin": (0.535, 0.500, 0.025),      # across the chin, half way from the lower lip down
    "fore": (0.935, 0.935, 0.014),      # over the forehead, above the brows
    "inner": (0.238, 0.245, 0.010),     # between the inner corners of the eyes
    "outer": (0.650, 0.665, 0.012),     # between the outer corners
    "open": (0.072, 0.077, 0.004),      # between the lids
    "nose_w": (0.255, 0.240, 0.012),
    "nose_h": (0.345, 0.335, 0.014),    # root to under the nose
    "mouth_w": (0.365, 0.355, 0.014),
    "lips": (0.115, 0.135, 0.012),      # the red of both lips
    "mouth_y": (0.495, 0.480, 0.013),   # root of the nose to the line between the lips
}
# the sliders that may turn: name of the slider without its -incr/-decr ending
PAIRS = ("head/head-scale-vert decr incr", "head/head-scale-horiz decr incr", "forehead/forehead-scale-vert decr incr",
         "forehead/forehead-temple decr incr", "chin/chin-bones decr incr", "chin/chin-width decr incr", "chin/chin-height decr incr",
         "chin/chin-jaw-drop decr incr", "nose/nose-scale-horiz decr incr", "nose/nose-scale-vert decr incr", "nose/nose-nostrils-width decr incr",
         "nose/nose-width3 decr incr", "mouth/mouth-scale-horiz decr incr", "mouth/mouth-scale-vert decr incr", "mouth/mouth-trans down up",
         "nose/nose-trans down up", "mouth/mouth-lowerlip-height decr incr", "mouth/mouth-upperlip-height decr incr",
         "eyes/*-eye-scale decr incr", "eyes/*-eye-trans in out", "eyes/*-eye-height1 decr incr", "eyes/*-eye-height2 decr incr", "eyes/*-eye-height3 decr incr",
         "cheek/*-cheek-bones decr incr", "cheek/*-cheek-volume decr incr", "cheek/*-cheek-inner decr incr",
         "head/head-fat decr incr", "head/head-triangular", "head/head-oval", "head/head-invertedtriangular", "head/head-square")

# corners of the mesh hm08 at the measured places
MARK = {"root": 133, "base": 312, "mouth": 474, "under": 492, "lip": 455, "menton": 991, "lid": 6785, "low": 6828, "corner": 7129, "wing": 11669}


class Faces:
    def __init__(self, H):
        self.H = H
        V = H.V
        top = lambda n: self._most(n)
        self.inner, self.outer = top("eyes/l-eye-corner1-up"), top("eyes/l-eye-corner2-up")
        if V[self.inner, 0] > V[self.outer, 0]:
            self.inner, self.outer = self.outer, self.inner
        skin = np.zeros(len(V), bool)
        skin[np.unique(H.faces)] = True
        ear = np.zeros(len(V), bool)
        for n in ("ears/l-ear-scale-incr", "ears/r-ear-scale-incr", "ears/l-ear-wing-incr", "ears/r-ear-wing-incr"):
            i, d = H.delta(n)
            ear[i[np.linalg.norm(d, axis=1) > 1e-3]] = True
        ear &= V[:, 2] < 0.72                                            # the cheek just before the ear counts
        self.head = skin & ~ear & (V[:, 1] > 6.0)
        mid = np.nonzero(skin & (np.abs(V[:, 0]) < 1e-3) & (V[:, 2] > 0.5) & (V[:, 1] > 5.5))[0]
        self.mid = mid[np.argsort(-V[mid, 1])]
        self.faces = H.faces[self.head[H.faces].all(1)]
        self.skin = skin
        e = np.concatenate([self.faces[:, [k, (k + 1) % 4]] for k in range(4)])
        self.edges = np.unique(np.sort(e, axis=1), axis=0)
        self.names, self.steps = [], []
        for row in PAIRS:
            name, *ends = row.split()
            for sides in [[name.replace("*", s) for s in "lr"] if "*" in name else [name]]:
                for end in (ends or [""]):
                    self.steps.append([s + ("-" + end if end else "") for s in sides])
                self.names.append(name)
        # only the corners that are measured take part while the sliders turn
        self.keep = np.unique(np.concatenate([self.edges.ravel(), list(MARK.values()), [self.inner, self.outer]]))
        self.at = np.full(len(V), -1)
        self.at[self.keep] = np.arange(len(self.keep))
        self.small = self.at[self.edges]
        self.moves = []
        for names in self.steps:
            D = np.zeros((len(V), 3))
            for n in names:
                self.H.add(D, n, 1.0)
            self.moves.append(D[self.keep])
        self.moves = np.array(self.moves)

    def _most(self, name):
        i, d = self.H.delta(name)
        return int(i[np.argmax(np.linalg.norm(d, axis=1))])

    def _wide(self, P, y, front=-9.0):
        """The width of the head at a height."""
        a, b = P[self.small[:, 0]], P[self.small[:, 1]]
        cut = (a[:, 1] - y) * (b[:, 1] - y) <= 0
        a, b = a[cut], b[cut]
        t = (y - a[:, 1]) / np.where(np.abs(b[:, 1] - a[:, 1]) < 1e-9, 1e-9, b[:, 1] - a[:, 1])
        p = a + (b - a) * np.clip(t, 0, 1)[:, None]
        return 2 * p[p[:, 2] > front, 0].max()

    def measure(self, P):
        """The measures of AIM on the kept corners P."""
        m = {k: P[self.at[i]] for k, i in MARK.items()}
        inn, out = P[self.at[self.inner]], P[self.at[self.outer]]
        eye, mouth, chin = (inn[1] + out[1]) / 2, m["mouth"][1], m["menton"][1]
        w = max(self._wide(P, eye - (eye - m["base"][1]) * k) for k in (0.3, 0.5, 0.7))
        root = m["root"][1]
        return np.array([(root - chin) / w, (P[:, 1].max() - chin) / w, self._wide(P, mouth) / w,
                         self._wide(P, (m["under"][1] + chin) / 2, m["menton"][2] - 0.05) / w, self._wide(P, eye + 0.45 * (root - m["base"][1]) + 0.12, 0.5) / w,
                         2 * inn[0] / w, 2 * out[0] / w, (m["lid"][1] - m["low"][1]) / w, 2 * m["wing"][0] / w, (root - m["base"][1]) / w,
                         2 * m["corner"][0] / w, (m["lip"][1] - m["under"][1]) / w, (root - mouth) / w])

    def mean(self, woman):
        return np.array([a[1 if woman else 0] for a in AIM.values()])

    def aims(self, rnd, woman, spread=1.0):
        """A person's own measures, drawn from the spread of real people."""
        return np.array([a[1 if woman else 0] + max(-1.6, min(1.6, rnd.gauss(0, 1))) * a[2] * spread for a in AIM.values()])

    def places(self, P):
        """The heights the head is stretched between, and the head's half widths at some of them."""
        m = {k: P[self.at[i]] for k, i in MARK.items()}
        eye = (P[self.at[self.inner]][1] + P[self.at[self.outer]][1]) / 2
        root, base = m["root"][1], m["base"][1]
        cheek = max((eye - (eye - base) * k for k in (0.3, 0.5, 0.7)), key=lambda y: self._wide(P, y))
        return {"crown": P[:, 1].max(), "fore": eye + 0.45 * (root - base) + 0.12, "root": root, "cheek": cheek, "base": base,
                "mouth": m["mouth"][1], "half": (m["under"][1] + m["menton"][1]) / 2, "menton": m["menton"][1]}

    def stretch(self, V, aim):
        """The whole head drawn smoothly longer or shorter, wider or narrower, height by height."""
        a = dict(zip(AIM, aim))
        P = V[self.keep]
        at, now = self.places(P), dict(zip(AIM, self.measure(P)))
        w = self._wide(P, at["cheek"])
        y0 = [at[k] for k in ("menton", "mouth", "base", "root", "crown")]
        root = at["root"]
        y1 = [root - a["face"] * w, root - a["mouth_y"] * w, root - a["nose_h"] * w, root, root - a["face"] * w + a["head"] * w]
        up = PchipInterpolator([y0[0] - 3.0, y0[0] - 1.2] + y0 + [y0[-1] + 1], [y0[0] - 3.0 - y0[0] + y1[0], y0[0] - 1.2 - y0[0] + y1[0]] + y1 + [y1[-1] + 1])
        y = [at[k] for k in ("menton", "half", "mouth", "cheek", "fore", "crown")]
        k = [a[n] / now[n] for n in ("chin", "jaw", "fore")]
        side = PchipInterpolator([y[0] - 1.0, y[0] - 0.3] + y + [y[-1] + 1], [1, (1 + k[0]) / 2, k[0], k[0], k[1], 1, k[2], (1 + k[2]) / 2, 1])
        lo = y[0] - 1.0
        head = V[:, 1] > lo
        V[head, 0] *= side(np.clip(V[head, 1], lo, y[-1] + 1))
        drop = y1[0] - y0[0]                                        # below the chin everything follows it: the neck keeps its length
        V[:, 1] = np.where(V[:, 1] > y0[0] - 1.2, up(np.clip(V[:, 1], y0[0] - 3.0, y0[-1] + 1)), V[:, 1] + drop)

    def turn(self, V, aim, rows, rounds, stiff):
        """Turns the sliders (in place on V) towards the measures named by rows."""
        base, w = V[self.keep], np.zeros(len(self.steps))
        size = np.array([a[2] for a in AIM.values()])
        P = base
        for _ in range(rounds):
            now = self.measure(P)
            J = np.array([(self.measure(P + d * 0.05) - now) / 0.05 for d in self.moves]).T / size[:, None] * rows[:, None]
            miss = (aim - now) / size * rows
            free = np.ones(len(w), bool)
            for _ in range(6):                                      # least squares, sliders held near nought and none below it
                A = J[:, free]
                new = np.zeros(len(w))
                new[free] = np.linalg.solve(A.T @ A + stiff * np.eye(free.sum()), A.T @ (miss + J @ w))
                bad = new < -1e-6
                if not bad.any():
                    break
                free &= ~bad
            w = np.clip(w + 0.7 * (np.clip(new, 0, 0.8) - w), 0, 0.8)
            P = base + np.tensordot(w, self.moves, 1)
        for names, k in zip(self.steps, w):
            for n in names:
                self.H.add(V, n, k)

    def solve(self, V, aim):
        """Gives the head on V the measures. Returns how many spreads each one is off."""
        size = np.array([a[2] for a in AIM.values()])
        self.turn(V, aim, np.ones(len(AIM)), 6, 6.0)
        fine = np.array([1.0 if k in ("inner", "outer", "open", "nose_w", "mouth_w", "lips") else 0.3 for k in AIM])
        for _ in range(2):
            self.stretch(V, aim)
            self.turn(V, aim, fine, 5, 1.0)
        self.stretch(V, aim)
        return dict(zip(AIM, ((self.measure(V[self.keep]) - aim) / size).round(2).tolist()))
