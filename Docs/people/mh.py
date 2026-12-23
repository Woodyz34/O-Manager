"""Reads MakeHuman's CC0 data (base mesh, shape targets, skins, eyes, hair, shoes) for the people of the game.

The data is not in the repository (100 MB). It comes from the npm package ara3d-data 1.4.0 (CC0-1.0, see its
assets/LICENSE.txt: MakeHuman's assets were released under CC0 in September 2020). fetch() downloads it once:

    python3 Docs/people/mh.py            # downloads to ~/.cache/o-manager-people and prints what is there

or point MH_ASSETS at an unpacked assets folder.
"""
import gzip
import io
import json
import os
import struct
import tarfile
import urllib.request

import numpy as np

URL = "https://registry.npmjs.org/ara3d-data/-/ara3d-data-1.4.0.tgz"
CACHE = os.path.expanduser("~/.cache/o-manager-people")
TYPES = {"Uint32Array": "<u4", "Uint16Array": "<u2", "Uint8Array": "u1", "Float32Array": "<f4",
         "Int16Array": "<i2", "Int32Array": "<i4", "Int8Array": "i1"}


def assets():
    path = os.environ.get("MH_ASSETS") or os.path.join(CACHE, "package", "assets")
    if not os.path.exists(os.path.join(path, "base.pack")):
        os.makedirs(CACHE, exist_ok=True)
        with urllib.request.urlopen(URL) as r:
            tarfile.open(fileobj=io.BytesIO(r.read())).extractall(CACHE, filter="data")
    return path


def texture(name):
    return os.path.join(assets(), "textures", name)


def pack(path):
    """A .pack file: gzip of "MHP1", the length of a JSON header, the header and the raw arrays it names."""
    data = gzip.decompress(open(os.path.join(assets(), path), "rb").read())
    if data[:4] != b"MHP1":
        raise ValueError(path + " is not an asset pack")
    n = struct.unpack("<I", data[4:8])[0]
    head, body = json.loads(data[8:8 + n]), data[8 + n:]
    return head["meta"], {a["name"]: np.frombuffer(body, TYPES[a["type"]], a["length"], a["offset"]) for a in head["arrays"]}


def three(v):
    """MakeHuman's min/average/max split of a 0..1 slider."""
    lo, hi = max(0.0, (0.5 - v) * 2), max(0.0, (v - 0.5) * 2)
    return {"min": lo, "average": 1 - lo - hi, "max": hi}


class Proxy:
    """Something fitted to the body: hair, eyes, brows, shoes. verts(V) puts it on the body V."""

    def __init__(self, name):
        self.meta, a = pack("proxies/" + name + ".pack")
        self.refs = a["refs"].reshape(-1, 3).astype(int)
        self.w = a["weights"].reshape(-1, 3).astype(float)
        self.off = a["offsets"].reshape(-1, 3).astype(float)
        self.uvs = a["uvs"].reshape(-1, 2)
        self.hides = a["deleteVerts"].astype(int)
        self.faces, self.face_uvs, k = [], [], 0
        for s in a["faceSizes"].tolist():
            f, u = a["faceVerts"][k:k + s].tolist(), a["faceUVs"][k:k + s].tolist()
            k += s
            first = [n for n in range(s) if f[n] not in f[:n]]
            if len(first) > 2:
                self.faces.append(tuple(f[n] for n in first))
                self.face_uvs.append(tuple(u[n] for n in first))

    def verts(self, V):
        sc = np.array([abs(V[a, ax] - V[b, ax]) / d for ax, (a, b, d) in enumerate(self.meta["scale"])])
        return (V[self.refs] * self.w[:, :, None]).sum(1) + self.off * sc


class Human:
    """The base mesh hm08: decimetres, y up, facing +z, +x the person's left."""

    def __init__(self):
        self.meta, a = pack("base.pack")
        self.V = a["positions"].reshape(-1, 3).astype(np.float64)
        self.regions = a["regions"]
        self.faces = a["faceVerts"].reshape(-1, 4).astype(int)
        self.face_uvs = a["faceUVs"].reshape(-1, 4).astype(int)
        self.uvs = a["uvs"].reshape(-1, 2)
        self.w_off, self.w_bone, self.w_val = a["wOff"].astype(int), a["wBone"].astype(int), a["wVal"]
        self.bones = [b["name"] for b in self.meta["bones"]]
        self.joints = {k: np.array(v) for k, v in self.meta["joints"].items()}
        tmeta, self._t = pack("targets.pack")
        self.targets = tmeta["targets"]
        self._cache = {}

    def delta(self, name):
        """The corners a target moves and how far."""
        if name not in self._cache:
            a, n, scale = self.targets[name]
            d = np.zeros((n, 3))
            for c, ax in enumerate("xyz"):
                raw = self._t[ax + "lo"][a:a + n].astype(np.int64) | (self._t[ax + "hi"][a:a + n].astype(np.int64) << 8)
                v = np.cumsum(raw) & 65535
                d[:, c] = np.where(v > 32767, v - 65536, v) * scale
            self._cache[name] = (np.cumsum(self._t["idx"][a:a + n].astype(np.int64)), d)
        return self._cache[name]

    def add(self, V, name, w):
        if abs(w) > 1e-6:
            i, d = self.delta(name)
            np.add.at(V, i, d * w)

    def body(self, gender, muscle=0.5, weight=0.5, race=None, age="young", height=0.5, ideal=0.5, cup=0.4, firm=0.6, V=None):
        """A body of the macro sliders (gender 0 woman .. 1 man; the others 0..1)."""
        V = (self.V if V is None else V).copy()
        race = race or {"caucasian": 1.0}
        for g, gw in (("female", 1 - gender), ("male", gender)):
            for m, mw in three(muscle).items():
                for w, ww in three(weight).items():
                    k = gw * mw * ww
                    self.add(V, f"macrodetails/universal-{g}-{age}-{m}muscle-{w}weight", k)
                    h = three(height)
                    for part, hw in (("minheight", h["min"]), ("maxheight", h["max"])):
                        self.add(V, f"macrodetails/height/{g}-{age}-{m}muscle-{w}weight-{part}", k * hw)
                    self.add(V, f"macrodetails/proportions/{g}-{age}-{m}muscle-{w}weight-idealproportions", k * max(0.0, ideal * 2 - 1))
                    if g == "female":
                        for c, cw in three(cup).items():
                            for f, fw in three(firm).items():
                                n = f"breast/female-{age}-{m}muscle-{w}weight-{c}cup-{f}firmness"
                                if n in self.targets:
                                    self.add(V, n, k * cw * fw)
            for r, rw in race.items():
                self.add(V, f"macrodetails/{r}-{g}-{age}", gw * rw)
        # what a sports top flattens: the small close-meshed places on the chest are drawn even with what is round them
        if not hasattr(self, "_even"):
            F = self.faces
            c, size = self.V[F].mean(1), np.linalg.norm(self.V[F[:, 0]] - self.V[F[:, 2]], axis=1)
            front = np.nonzero((c[:, 2] > 0.5) & (c[:, 1] > 2.5) & (c[:, 1] < 5) & (c[:, 0] > 0))[0]
            mid = c[front[np.argsort(size[front])[:24]]].mean(0)
            at = np.minimum(np.linalg.norm(self.V - mid, axis=1), np.linalg.norm(self.V - mid * np.array([-1, 1, 1]), axis=1))
            near = [set() for _ in range(len(self.V))]
            for f in F.tolist():
                for k in range(4):
                    near[f[k]].update((f[k - 1], f[(k + 1) % 4]))
            self._even = [(i, [j for j in near[i] if j != i]) for i in np.nonzero(at < 0.36)[0].tolist() if near[i]]
        for _ in range(80):
            new = [V[n].mean(0) for _, n in self._even]
            V[[i for i, _ in self._even]] = new
        return V

    def joint(self, V, name):
        return V[self.joints[name]].mean(axis=0)


if __name__ == "__main__":
    h = Human()
    print(assets(), len(h.V), "corners", len(h.targets), "targets", np.unique(h.regions, return_counts=True))
