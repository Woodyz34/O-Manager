"""The people's hands (build_people.py): the same bending, joint by joint, as the player's own detailed hands (hands3d/hand.py), done on
each body's own hands, both sides."""
import os

import numpy as np

HERE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "hands3d")
SOURCE = open(os.path.join(HERE, "hand.py")).read().replace("np.load('/home/user/h3/base.npz')", "BASE")
ARM = ("finger", "metacarpal", "wrist", "lowerarm")

# joint angles: a finger is (spread, knuckle, middle joint, end joint); the thumb (three turns at its root, middle, end)
OPEN = {1: (-8, -22, 12, 8, 8), 2: (4, -10, 8, 5), 3: (1, -10, 8, 5), 4: (-3, -9, 9, 5), 5: (-8, -8, 10, 6)}
LOOSE = {1: (6, 8, 8, 12, 16), 2: (2, 8, 26, 14), 3: (0, 14, 31, 16), 4: (-2, 18, 34, 18), 5: (-5, 21, 34, 18)}


def saved(name):
    v = np.load(os.path.join(HERE, name + ".npz"))["pose"]
    p = {1: tuple(v[:5])}
    for f in range(2, 6):
        p[f] = tuple(v[5 + 4 * (f - 2):9 + 4 * (f - 2)])
    p["cup"] = v[24]
    return p                                                        # (without its wrist: that is the game's own)


MATCH = {**saved("match"), 3: (0, 60, 76, 36), 4: (-1, 64, 78, 38), 5: (-4, 66, 76, 36)}   # (seen from all sides: the ends not in the palm)
POSES = {"fist": saved("fist"), "loose": LOOSE, "open": OPEN, "map": saved("under"), "torch": saved("torch"),
         "lantern": saved("lantern"), "match": MATCH}
HELD = ("map", "torch", "lantern", "match")                         # turned at the wrist to lie as the game's hand bone does


class Hands:
    """One body's hands. H: MakeHuman, W: its corners' weights, V: the body unposed."""

    def __init__(self, H, W, V):
        self.sides = []
        for side, m in ((".L", 1.0), (".R", -1.0)):
            names = [b for b in H.bones if b.endswith(side) and b.startswith(ARM)]
            w = W[:, [H.bones.index(b) for b in names]]
            share = w.sum(1)
            used = np.nonzero(share > 0.001)[0]
            whole = share > 0.5
            back = np.full(len(V), -1)
            back[used] = np.arange(len(used))
            q = [f for f in H.faces if all(whole[f])]
            flip = np.array([m, 1, 1])
            joint = lambda b, e: H.joint(V, b + e) if b + e in H.joints else np.zeros(3)
            base = dict(arm=np.array([n[:-2] + ".L" for n in names]), V=V[used] * flip, W=np.maximum(w[used], 1e-9), F=back[np.array(q)],
                        UV=None, FU=None, JH=np.array([joint(b, "____head") for b in names]) * flip, JT=np.array([joint(b, "____tail") for b in names]) * flip)
            ns = {"BASE": base}
            exec(compile(SOURCE, "hand.py", "exec"), ns)
            self.sides.append((ns, used, share[used, None], flip))

    def frame(self):
        """The left hand's own axes (rows, unposed): out of the palm, from the wrist to the middle knuckle, to the little finger;
        and the same against the frame hand.py works in."""
        ns = self.sides[0][0]
        y = ns["unit"](ns["JH"][ns["A"]["finger3-1"]])
        z = np.array([0, 0, 1.0])
        z = ns["unit"](z - y * (z @ y))
        return np.array([np.cross(y, z), y, z]), ns["R0"]

    def posed(self, V, name, turn):
        """The body V (unposed) with both hands in a pose. turn: the wrist's turn that lays the hand along the game's bone."""
        out = V.copy()
        for ns, used, share, flip in self.sides:
            pose = dict(POSES[name])
            here = (V[used] * flip - ns["w0"]) @ ns["R0"].T * ns["S"]
            mats = ns["mats"]
            if name in HELD:
                pose["turn"] = turn
            q = ns["skin"](pose, ns["short"](here, ns["W"]))            # (the thumb a little shorter than MakeHuman's)
            out[used] += (((q - here) / ns["S"]) @ ns["R0"]) * flip * share
        return out
