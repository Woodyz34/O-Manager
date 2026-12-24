"""The placeholder portraits (Resources/Basbilder), round 8: real skin, eyes, brows and lashes.

The faces are MakeHuman's (CC0, see mh.py): the whole base mesh with its photographed skins, fitted eyes, brows and
lashes, and its face expressions for the smiles. The hair, the beards and the tops grow as before from
Docs/blender_basbilder.py, which this script imports and builds on.

    python3 Docs/people/portraits.py <out folder> [first] [last] [Herr|Dam]      (needs pip install bpy)

QUICK=1 for small test pictures, STYLE=<name> to force a hair style.
"""
import math
import os
import random
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.dirname(HERE)]

import bpy                                                          # noqa: E402
import numpy as np                                                  # noqa: E402
from mathutils import Matrix, Vector                                # noqa: E402

import blender_basbilder as bb                                      # noqa: E402
import faces                                                        # noqa: E402
import iris                                                         # noqa: E402
import mh                                                           # noqa: E402
import styles as st                                                 # noqa: E402

H = mh.Human()
FACES = faces.Faces(H)
BODY = H.faces                                                      # quads of the skin (the helpers have none)
SC = bb.MH_SCALE
REST = 0.4
HAIR_LIGHT = 500.0


# ---------- the MakeHuman data in the shape blender_basbilder wants ----------

def mh_data():
    if not bb._MH:
        V = H.V.copy()
        keep = (V[BODY, 1].min(axis=1) > 2.3)
        bb._MH.update(verts=V, faces=BODY[keep].astype(np.int32), face_uvs=H.face_uvs[keep],
                      joints={"l-eye": H.joints["eye.L____head"], "r-eye": H.joints["eye.R____head"],
                              "l-shoulder": H.joints["upperarm01.L____head"], "r-shoulder": H.joints["upperarm01.R____head"]})
        targets = {}
        for name in H.targets:
            group, _, base = name.partition("/")
            if group in ("macrodetails", "breast", "expression", "stomach", "armslegs"):
                continue
            key = base[2:] if base[:2] in ("l-", "r-") else base
            targets.setdefault(key, []).append(name)
        bb._MH["targets"] = targets
    return bb._MH


def mh_add(V, name, w):
    for full in mh_data()["targets"].get(name, ()):
        H.add(V, full, w)


bb.mh_data = mh_data
bb.mh_add = mh_add
_targets_get = lambda name: [H.delta(n) for n in mh_data()["targets"][name]]


def express(V, p):
    """The smile: the corners of the mouth pulled out and up, the cheeks lifting under the eyes, maybe teeth."""
    s = p["smile"]
    race = "caucasian"
    u = lambda n, w: H.add(V, f"expression/units/{race}/{n}", w)
    u("mouth-corner-puller", (0.6 if p["teeth"] else 0.66) * s)
    for side in ("left", "right"):
        u(f"eye-{side}-slit", (0.32 if p["woman"] else 0.15) * s)
        u(f"eyebrows-{side}-up", p["brows_up"])
        u(f"eyebrows-{side}-inner-up", 0.2 if p["woman"] else 0.0)
    if p["teeth"]:
        u("mouth-upward-retraction", 0.45 * s)
        u("mouth-open", 0.13 * s)
    else:
        u("mouth-elevation", 0.10 * s)


def mh_verts(p):
    V = H.body(p["mh_gender"], p["mh_muscle"], p["mh_weight"], p["mh_race"], ideal=0.8, cup=0.35, firm=0.8)
    for key, value in p["mh_sliders"].items():
        bb.mh_slider(V, key, value * p["face_mix"])
    if p["age"] > 0:
        # a little of the middle-aged face
        old = H.body(p["mh_gender"], p["mh_muscle"], p["mh_weight"], p["mh_race"], age="old", cup=0.35, firm=0.8)
        head = np.clip((H.V[:, 1] - 5.6) / 0.8, 0, 1)[:, None]
        new = H.body(p["mh_gender"], p["mh_muscle"], p["mh_weight"], p["mh_race"], cup=0.35, firm=0.8)
        V += (old - new) * head * p["age"]
    # (the measures of faces.py are not used here: turned that far the faces became eggs with staring eyes)
    # the flesh on the bones: full cheeks, no hollows under the cheek bones
    for side in "lr":
        H.add(V, f"cheek/{side}-cheek-volume-incr", p["full"])
    H.add(V, "neck/neck-scale-horiz-decr", 0.30)
    P = V[FACES.keep]
    p["face_half"] = FACES._wide(P, FACES.places(P)["cheek"]) * SC / 2
    express(V, p)
    J = mh_data()["joints"]
    for side, j in ((1, "l-shoulder"), (-1, "r-shoulder")):         # the arms down
        c = V[J[j]].mean(axis=0)
        w = np.clip((V[:, 0] * side - (c[0] * side - 0.5)) / 0.7, 0, 1)
        w = w * w * (3 - 2 * w) * (V[:, 1] < c[1] + 0.6)
        a = -side * math.radians(34) * w
        dx, dy = V[:, 0] - c[0], V[:, 1] - c[1]
        V[:, 0] = c[0] + dx * np.cos(a) - dy * np.sin(a)
        V[:, 1] = c[1] + dx * np.sin(a) + dy * np.cos(a)
    p["mh_raw"] = V
    eye = (V[J["l-eye"]].mean(axis=0) + V[J["r-eye"]].mean(axis=0)) / 2
    p["mh_eye0"] = eye
    return ours(V, eye)


def ours(V, eye):
    out = np.empty_like(V)
    out[:, 0] = V[:, 0] * SC
    out[:, 1] = -(V[:, 2] - (eye[2] - bb.MH_EYE_DEPTH)) * SC
    out[:, 2] = (V[:, 1] - eye[1]) * SC + 0.11
    return out


bb.mh_verts = mh_verts

# mh_setup reads the ear target straight from the table
_setup = bb.mh_setup


def mh_setup(p):
    t = mh_data()["targets"]
    names = t["ear-wing-incr"]
    t["ear-wing-incr"] = [H.delta(n) for n in names]
    try:
        _setup(p)
    finally:
        t["ear-wing-incr"] = names


bb.mh_setup = mh_setup


# ---------- meshes with their pictures ----------

def mesh_object(name, V, faces, uvs, face_uvs, mat, sub=0):
    used = sorted({int(i) for f in faces for i in f})
    remap = {v: k for k, v in enumerate(used)}
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(V[i]) for i in used], [], [tuple(remap[int(i)] for i in f) for f in faces])
    layer = me.uv_layers.new(name="UVMap")
    layer.data.foreach_set("uv", np.array([uvs[i] for f in face_uvs for i in f], np.float32).ravel())
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    obj = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(obj)
    me.materials.append(mat)
    if sub:
        bb.subsurf(obj, sub)
    return obj


def image_node(nt, file, color=True):
    img = bpy.data.images.load(mh.texture(file), check_existing=True)
    img.colorspace_settings.name = "sRGB" if color else "Non-Color"
    n = nt.nodes.new("ShaderNodeTexImage")
    n.image = img
    n.interpolation = "Cubic"
    return n


def mean_linear(file, box=(0.55, 0.42, 0.98, 0.72)):
    """The mean skin colour of the face in a skin picture (linear)."""
    from PIL import Image
    im = Image.open(mh.texture(file)).convert("RGB")
    w, h = im.size
    a = np.asarray(im.crop((int(box[0] * w), int(box[1] * h), int(box[2] * w), int(box[3] * h))).resize((64, 64))) / 255.0
    return np.median(np.where(a > 0.04045, ((a + 0.055) / 1.055) ** 2.4, a / 12.92).reshape(-1, 3), axis=0)


def mix_rgb(nt, kind, fac, a, b):
    n = nt.nodes.new("ShaderNodeMix")
    n.data_type = "RGBA"
    n.blend_type = kind
    for i, v in ((0, fac), (6, a), (7, b)):
        if isinstance(v, (int, float)):
            n.inputs[i].default_value = v
        elif isinstance(v, (tuple, list, np.ndarray)):
            n.inputs[i].default_value = (*[float(x) for x in v], 1)
        else:
            nt.links.new(v, n.inputs[i])
    return n.outputs[2]


def skin_material(p):
    """The photographed skin, turned to the person's tone, with light going into it."""
    mat = bpy.data.materials.new("Skin")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    tex = image_node(nt, p["skin_file"])
    want = np.array(bb.srgb_to_lin(p["skin"]))
    gain = want / mean_linear(p["skin_file"])
    gain = (1 + (gain - 1) * 0.6) * np.array([0.93, 0.80, 0.68])
    light = float((mean_linear(p["skin_file"]) * gain) @ (0.2126, 0.7152, 0.0722))
    gain = gain * min(1.0, 0.40 / light)                            # nobody is chalk white
    # the photograph's own freckles and shades a little stronger, round its middle tone
    deep = nt.nodes.new("ShaderNodeGamma")
    strong = 1.1 if p["woman"] else 1.3
    deep.inputs[1].default_value = strong
    nt.links.new(tex.outputs[0], deep.inputs[0])
    gain = gain * mean_linear(p["skin_file"]) ** (1 - strong)
    col = mix_rgb(nt, "MULTIPLY", 1.0, deep.outputs[0], tuple(np.clip(gain, 0.4, 3.0)))
    # the lips a little redder and the cheeks warm, from the place on the face
    rest = nt.nodes.new("ShaderNodeAttribute")
    rest.attribute_name = "rest"
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(rest.outputs["Vector"], sep.inputs[0])
    X, Y, Z = (bb.S(nt, sep.outputs[i]) for i in range(3))
    blush = bb.S(nt, bb.node(nt, "ShaderNodeValue").outputs[0]) * 0.0
    for s in (-1, 1):
        blush = blush + bb.blob_mask(X, Z, Y, s * 0.36, (p["nose_z"] + p["eye_z"]) / 2 - 0.07, 0.22, 0.17, 1.0)
    col = mix_rgb(nt, "MULTIPLY", (blush * (0.5 if p["woman"] else 0.35)).out, col, (1.05, 0.80, 0.78))
    # no dark rings round the eyes
    rested = bb.S(nt, bb.node(nt, "ShaderNodeValue").outputs[0]) * 0.0
    for s in (-1, 1):
        rested = rested + bb.blob_mask(X, Z, Y, s * 0.31, p["eye_z"], 0.24, 0.17, 1.0)
    col = mix_rgb(nt, "MULTIPLY", (rested * REST).min(1.0).out, col, (1.22, 1.38, 1.42))
    # the scalp under the hair takes the roots' colour (and a man's chin his beard's), as fine dark dots
    dots = bb.node(nt, "ShaderNodeTexNoise", Scale=230.0, Detail=2.0)
    nt.links.new(rest.outputs["Vector"], dots.inputs["Vector"])
    dots = bb.S(nt, dots.outputs[0])
    for name, amount in (("scalp", 0.95), ("shaven", p["shaven"])):
        a = nt.nodes.new("ShaderNodeAttribute")
        a.attribute_name = name
        cover = bb.S(nt, a.outputs["Fac"]) * amount
        cover = (cover * (0.45 + 1.1 * dots)).min(1.0) if name == "shaven" else (cover * (0.7 + 0.6 * dots)).min(1.0)
        root = np.array(bb.srgb_to_lin(p["hair_rgb"]))
        root = root * 0.5 + root.mean() * 0.25 if name == "shaven" else root * 0.55
        col = mix_rgb(nt, "MIX", cover.out, col, tuple(root))
    nt.links.new(col, bsdf.inputs["Base Color"])
    bsdf.inputs["Subsurface Weight"].default_value = 1.0
    bsdf.inputs["Subsurface Scale"].default_value = 0.007
    bsdf.inputs["Subsurface Radius"].default_value = (1.0, 0.50, 0.32)
    bsdf.inputs["IOR"].default_value = 1.42
    tzone = (bb.blob_mask(X, Z, Y, 0.0, 0.45, 0.45, 0.3, 1.0) + bb.blob_mask(X, Z, Y, 0.0, p["nose_z"] + 0.05, 0.12, 0.25, 1.0)
             + bb.blob_mask(X, Z, Y, 0.0, p["mouth_z"], 0.2, 0.07, 0.8)).min(1.0)
    spots = bb.node(nt, "ShaderNodeTexNoise", Scale=60.0, Detail=4.0)
    rough = 0.52 - tzone * 0.12 + (bb.S(nt, spots.outputs[0]) - 0.5) * 0.15
    nt.links.new(rough.out, bsdf.inputs["Roughness"])
    # the relief: the picture's own fine detail, and pores
    bw = nt.nodes.new("ShaderNodeRGBToBW")
    nt.links.new(tex.outputs[0], bw.inputs[0])
    b0 = bb.node(nt, "ShaderNodeBump", Strength=0.7, Distance=0.012)
    nt.links.new(bw.outputs[0], b0.inputs["Height"])
    pores = bb.node(nt, "ShaderNodeTexVoronoi", Scale=300.0)
    nt.links.new(rest.outputs["Vector"], pores.inputs["Vector"])
    b1 = bb.node(nt, "ShaderNodeBump", Strength=0.2, Distance=0.002)
    nt.links.new(pores.outputs["Distance"], b1.inputs["Height"])
    nt.links.new(b0.outputs[0], b1.inputs["Normal"])
    nt.links.new(b1.outputs[0], bsdf.inputs["Normal"])
    return mat


bb.skin_material = skin_material


def card_material(name, file, color=None, dark=1.0, rough=0.6, alpha=1.0):
    """Hair painted on a see-through card (brows, lashes)."""
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    tex = image_node(nt, file)
    if color is None:
        nt.links.new(tex.outputs[0], bsdf.inputs["Base Color"])
    else:
        bsdf.inputs["Base Color"].default_value = (*[c * dark for c in color], 1)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Specular IOR Level"].default_value = 0.2
    nt.links.new((bb.S(nt, tex.outputs[1]) * alpha).out, bsdf.inputs["Alpha"])
    return mat


def fitted(p, proxy, mat, sub=0, name=None):
    pr = mh.Proxy(proxy)
    if proxy.startswith("eyes_"):                                   # the head was stretched, the balls stay round
        W = pr.verts(p["mh_raw"])
        for side in (W[:, 0] > 0, W[:, 0] < 0):
            mid = (W[side].min(0) + W[side].max(0)) / 2
            wide = np.ptp(W[side], axis=0)
            W[side] = mid + (W[side] - mid) * ((wide[0] * wide[1]) ** 0.5 / wide) ** np.array([1, 1, 0])
        return mesh_object(name or proxy, ours(W, p["mh_eye0"]), pr.faces, pr.uvs, pr.face_uvs, mat, sub)
    V = ours(pr.verts(p["mh_raw"]), p["mh_eye0"])
    return mesh_object(name or proxy, V, pr.faces, pr.uvs, pr.face_uvs, mat, sub)


def make_eyes(p, skin_mat, hair_mat):
    objs = []
    # the eyeballs with their photographed irises, and a wet clear front
    mat = bpy.data.materials.new("Eye")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    tex = image_node(nt, p["eye_file"])
    own = bpy.data.images.new("Iris", 1024, 1024)
    rgb = iris.paint(p["iris"], p["seed"] * 2 + p["woman"])[::-1]
    own.pixels.foreach_set(np.concatenate([rgb, np.ones((1024, 1024, 1))], axis=2).astype(np.float32).ravel())
    painted = nt.nodes.new("ShaderNodeTexImage")
    painted.image = own
    nt.links.new(painted.outputs[0], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.25
    bsdf.inputs["Subsurface Weight"].default_value = 0.3
    bsdf.inputs["Subsurface Scale"].default_value = 0.01
    out = nt.nodes["Material Output"]
    clear = nt.nodes.new("ShaderNodeBsdfTransparent")
    gloss = nt.nodes.new("ShaderNodeBsdfGlossy")
    gloss.inputs["Roughness"].default_value = 0.03
    fres = nt.nodes.new("ShaderNodeFresnel")
    fres.inputs["IOR"].default_value = 1.38
    front = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(fres.outputs[0], front.inputs[0])
    nt.links.new(clear.outputs[0], front.inputs[1])
    nt.links.new(gloss.outputs[0], front.inputs[2])
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(tex.outputs[1], mix.inputs[0])
    nt.links.new(front.outputs[0], mix.inputs[1])
    nt.links.new(bsdf.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs[0])
    objs.append(fitted(p, "eyes_high-poly", mat, 1))
    lash = card_material("Lash", f"eyelashes_{p['lash']}.png", (0.012, 0.008, 0.006), alpha=0.5 if p["woman"] else 0.45)
    objs.append(fitted(p, "eyelashes_" + p["lash"], lash))
    if p["teeth"]:
        t = bpy.data.materials.new("Teeth")
        t.use_nodes = True
        b = t.node_tree.nodes["Principled BSDF"]
        img = image_node(t.node_tree, "teeth_teeth_base.png")
        t.node_tree.links.new(mix_rgb(t.node_tree, "MULTIPLY", 1.0, img.outputs[0], (0.95, 0.92, 0.86)), b.inputs["Base Color"])
        b.inputs["Roughness"].default_value = 0.25
        objs.append(fitted(p, "teeth_teeth_base", t, 1))
    return objs


bb.make_eyes = make_eyes


def make_brows(p, mat):
    rgb = np.array(bb.srgb_to_lin(p["hair_rgb"]))
    rgb = rgb * 0.6 + rgb.mean() * 0.4                              # brows are greyer and darker than the hair
    dark = 0.5 if rgb.mean() > 0.1 else 0.8
    m = card_material("Brows", f"eyebrows_{p['brow_file']}.png", tuple(rgb), dark)
    return fitted(p, "eyebrows_" + p["brow_file"], m)


bb.make_brows = make_brows


def make_mh_body(p, skin_mat):
    V = p["mh_V"].copy()
    pivot = np.array((0, 0.1, -0.6))
    R = np.array(Matrix.Rotation(math.radians(p["turn"]), 3, "Z") @ Matrix.Rotation(math.radians(p["tilt"]), 3, "X"))
    w = np.clip((V[:, 2] + 1.2) / 0.5, 0, 1)
    w = w * w * (3 - 2 * w)
    V = V * (1 - w[:, None]) + ((V - pivot) @ R.T + pivot) * w[:, None]
    R0, d = p["mh_V"], mh_data()
    c = R0[d["faces"]].mean(axis=1)
    under = (c[:, 2] < -1.3 + 0.1 * np.clip((c[:, 1] + 0.1) / 0.5, 0, 1)) | ((np.abs(c[:, 0]) > 0.8) & (c[:, 2] < -1.15))
    chest = (c[:, 2] > -1.75) & (c[:, 1] < 0.05) & (np.abs(c[:, 0]) < 0.55)
    keep = ~under | chest
    obj = mesh_object("Body", V, d["faces"][keep], H.uvs, d["face_uvs"][keep], skin_mat)
    used = sorted({int(i) for f in d["faces"][keep] for i in f})
    rest = obj.data.attributes.new("rest", "FLOAT_VECTOR", "POINT")
    rest.data.foreach_set("vector", R0[used].astype(np.float32).ravel())
    for name, a in (("scalp", scalp_cover(p, R0[used])), ("shaven", [shaven_cover(p, Vector(q)) for q in R0[used]])):
        at = obj.data.attributes.new(name, "FLOAT", "POINT")
        at.data.foreach_set("value", np.asarray(a, np.float32))
    bb.subsurf(obj, 2)
    p["mh_world"] = V
    return obj


bb.make_mh_body = make_mh_body


# ---------- the top ----------

def jersey_material(p):
    """A printed orienteering top in knitted sports cloth: crisp panels, raglan sleeves, a ribbed collar, soft folds."""
    base, second, trim = (bb.srgb_to_lin(c) for c in p["jersey"])
    mat, bsdf = bb.principled("Jersey", base, rough=0.85, sheen=0.35)
    bsdf.inputs["Specular IOR Level"].default_value = 0.12
    nt = mat.node_tree
    tex = bb.node(nt, "ShaderNodeTexCoord")
    sep = bb.node(nt, "ShaderNodeSeparateXYZ")
    nt.links.new(tex.outputs["Object"], sep.inputs[0])
    X, Y, Z = (bb.S(nt, sep.outputs[i]) for i in range(3))
    ax, Xd, thin = X.abs(), X * p["design_flip"], 0.004
    dark = tuple(v * 0.5 for v in base)
    layers = []
    if p["design"] == "split":
        edge = Z - (Xd * 0.9 - 0.05)
        layers.append((edge.below(0.0, thin), second))
        for k, off in enumerate((0.05, 0.11, 0.17)):
            layers.append(((edge - off).abs().below(0.016 - 0.004 * k, thin), trim))
    elif p["design"] == "chevron":
        v = Z - (ax * 0.55 - 0.28)
        layers.append((v.abs().below(0.13, thin), second))
        layers.append(((v.abs() - 0.145).abs().below(0.014, thin), trim))
        layers.append(((v + 0.30).abs().below(0.05, thin), second))
        layers.append(((v + 0.42).abs().below(0.02, thin), second))
    else:
        # a sweeping curve with thin lines following it
        line = Z - (Xd * 0.42 + Xd * Xd * 0.18 - 0.16)
        layers.append((line.abs().below(0.17, thin), second))
        layers.append(((line - 0.21).abs().below(0.014, thin), trim))
        layers.append(((line + 0.22).abs().below(0.025, thin), trim))
        layers.append(((line + 0.31).abs().below(0.02, thin), dark))
    seam = ax - 0.42 - (0.86 - Z) * 0.95
    sleeve = second if p["design"] != "split" else dark
    layers.append((seam.above(0.0, thin), sleeve))
    layers.append(((seam - 0.02).abs().below(0.016, thin), trim))
    # the opening for the neck
    front = Y.below(0.02, 0.10)
    if p["neckline"] == "v":
        cut, depth = ax * 0.80 + (0.86 - Z), 0.50
    else:
        cut, depth = (X * X / 0.27 + (Z - 0.80) * (Z - 0.80) / 0.17) * 0.55, 0.55
    back = (Z - 0.80 - Y * 0.10)
    inside = (cut.below(depth, 0.004) * front).max(back.above(0.0, 0.004))
    band = 0.055
    rib = ((cut - depth - band * 0.5).abs().below(band * 0.5, 0.004) * front).max((back + 0.03).abs().below(0.03, 0.004) * Y.above(0.02, 0.05))
    layers.append((rib, trim if sum(trim) < 2.6 else second))
    # the control flag on the chest
    fx, fz = X - 0.52, Z - 0.30
    for r, c in ((0.082, (0.92, 0.92, 0.9)),):
        flag = fx.abs().max(fz.abs()).below(r, thin) * Y.below(-0.2, 0.05)
        layers.append((flag, c))
        layers.append((flag * (fz - fx).above(0.0, thin), bb.srgb_to_lin((0.93, 0.36, 0.03))))
    color = bb.paint_layers(nt, base, layers)
    # washed and worn a little: the cloth is not one flat colour
    worn = bb.node(nt, "ShaderNodeTexNoise", Scale=2.2, Detail=5.0)
    nt.links.new(tex.outputs["Object"], worn.inputs["Vector"])
    k = 0.90 + 0.2 * bb.S(nt, worn.outputs[0])
    grey = nt.nodes.new("ShaderNodeCombineColor")
    for i in range(3):
        nt.links.new(k.out, grey.inputs[i])
    nt.links.new(mix_rgb(nt, "MULTIPLY", 1.0, color, grey.outputs[0]), bsdf.inputs["Base Color"])
    out = nt.nodes["Material Output"]
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(inside.out, mix.inputs[0])
    nt.links.new(bsdf.outputs[0], mix.inputs[1])
    nt.links.new(nt.nodes.new("ShaderNodeBsdfTransparent").outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs[0])
    # the knit, and the seams pressed in
    knit = bb.node(nt, "ShaderNodeTexVoronoi", Scale=150.0)
    nt.links.new(tex.outputs["Object"], knit.inputs["Vector"])
    b1 = bb.node(nt, "ShaderNodeBump", Strength=0.12, Distance=0.004)
    nt.links.new(knit.outputs["Distance"], b1.inputs["Height"])
    groove = (seam.abs().below(0.007, 0.006) + rib * 0.0) * -1.0 + rib * (0.5 + 0.5 * bb.S(nt, knit.outputs["Distance"]))
    b2 = bb.node(nt, "ShaderNodeBump", Strength=0.6, Distance=0.012)
    nt.links.new(groove.out, b2.inputs["Height"])
    nt.links.new(b1.outputs[0], b2.inputs["Normal"])
    nt.links.new(b2.outputs[0], bsdf.inputs["Normal"])
    return mat


bb.jersey_material = jersey_material


def make_mh_jersey(p, jersey_mat):
    """The top hangs from the shoulders and the chest: the body's own shape smoothed as cloth, with folds."""
    V, d = p["mh_world"], mh_data()
    F = d["faces"]
    c = p["mh_V"][F].mean(axis=1)
    F = F[c[:, 2] < -0.72 + 0.1 * np.clip(c[:, 1], 0, 1)]
    used = np.unique(F)
    remap = -np.ones(len(V), int)
    remap[used] = np.arange(len(used))
    me = bpy.data.meshes.new("Torso")
    me.from_pydata([tuple(V[i]) for i in used], [], [tuple(remap[i] for i in f) for f in F])
    bm = bb.bmesh.new()
    bm.from_mesh(me)
    chest = [v for v in bm.verts if not v.is_boundary and v.co.z < -1.45 and v.co.y < 0.2 and abs(v.co.x) < 1.0]
    inner = [v for v in bm.verts if not v.is_boundary]
    for k in range(60):
        bb.bmesh.ops.smooth_vert(bm, verts=inner if k < 8 else chest, factor=0.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    bb.bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=2, use_grid_fill=True, smooth=0.6)
    bm.to_mesh(me)
    bm.free()
    me.update()
    from mathutils.bvhtree import BVHTree
    body = BVHTree.FromPolygons([tuple(v) for v in V], [tuple(f) for f in d["faces"]])
    loc = Vector((0, 0.18, -1.78))
    pts = np.array([v.co for v in me.vertices])
    nor = np.array([v.normal for v in me.vertices])
    pts = pts + nor * folds(pts, p["seed"])[:, None]
    for v, q in zip(me.vertices, pts):
        q = Vector(q)
        off = 0.022 + 0.02 * bb.smooth(-1.3, -1.9, q.z)
        for _ in range(3):
            near, n, _, _ = body.find_nearest(q)
            if near is None or (q - near).dot(n) >= off:
                break
            q = near + n * off
        v.co = q - loc
    me.polygons.foreach_set("use_smooth", [True] * len(me.polygons))
    obj = bpy.data.objects.new("Torso", me)
    bpy.context.collection.objects.link(obj)
    obj.location = loc
    me.materials.append(jersey_mat)
    sol = obj.modifiers.new("Solid", "SOLIDIFY")
    sol.thickness, sol.offset = 0.014, -1.0
    bb.subsurf(obj, 1)
    return obj


bb.make_mh_jersey = make_mh_jersey


def folds(P, seed):
    """How far the cloth lifts: soft folds running from the armpits to the chest and down the sides."""
    rng = np.random.default_rng(seed)
    out = np.zeros(len(P))
    ax = np.abs(P[:, 0])
    for side in (-1, 1):
        m = P[:, 0] * side
        # rays from the armpit across the chest
        ox, oz = 0.98, -1.72
        a = np.arctan2(P[:, 2] - oz, -(m - ox))
        r = np.hypot(P[:, 2] - oz, m - ox)
        for _ in range(5):
            a0 = rng.uniform(-0.9, 0.75)
            w = rng.uniform(0.06, 0.13)
            reach = rng.uniform(0.35, 0.8)
            out += 0.030 * np.exp(-((a - a0 - 0.25 * np.sin(r * 4 + a0 * 9)) / w) ** 2) * st.smooth(0.03, 0.2, r) * (1 - st.smooth(reach * 0.5, reach, r)) * (m > -0.1)
    n = st.hr.noise3(P * np.array([1.0, 1.0, 0.45]), seed, 2.0)[:, 0] * 0.5 + st.hr.noise3(P * np.array([1.0, 1.0, 0.5]), seed + 3, 4.5)[:, 1] * 0.25
    out += 0.022 * n * st.smooth(-1.15, -1.7, P[:, 2])
    sl = st.smooth(1.0, 1.25, ax)
    out += 0.02 * sl * np.sin(P[:, 2] * 17 + ax * 9 + 2 * n)
    return out


# ---------- the hair (hair.py, styles.py) ----------

def hair_object(name, strands, mat, radius, tip, shade=None):
    ob = bb.hair_object(name, strands, mat, radius / bb.THIN, tip)
    if shade is not None:                                           # how light each hair is, for hair_material
        ob.data.attributes.new("shade", "FLOAT", "CURVE").data.foreach_set("value", np.asarray(shade, np.float32))
    return ob


def hair_material(p):
    """Melanin hair: dark at the roots, bleached towards the tips, every lock a shade of its own."""
    mat = _hair_material(p)
    nt = mat.node_tree
    h = next(n for n in nt.nodes if n.type == "BSDF_HAIR_PRINCIPLED")
    mel, red, _ = p["hair_col"]
    info = nt.nodes.new("ShaderNodeHairInfo")
    at = nt.nodes.new("ShaderNodeAttribute")
    at.attribute_name = "shade"
    s = bb.S(nt, info.outputs["Intercept"])
    own = bb.S(nt, at.outputs["Fac"])
    own = own + own.below(0.01, 0.005) * 1.0                        # (beards and lashes have no shade)
    k = (1.45 - 0.75 * s) if p["woman"] else (1.30 - 0.50 * s)
    nt.links.new((k * own * mel).min(1.0).out, h.inputs["Melanin"])
    h.inputs["Melanin Redness"].default_value = max(red, 0.55) if mel < 0.5 and red > 0.05 else red
    h.inputs["Roughness"].default_value = 0.26
    h.inputs["Radial Roughness"].default_value = 0.42
    h.inputs["Coat"].default_value = 0.0
    h.inputs["Random Color"].default_value = 0.08
    h.inputs["Random Roughness"].default_value = 0.1
    return mat


_hair_material, bb.hair_material = bb.hair_material, hair_material


def hair_light(objs):
    """A soft lamp above that only the hair sees: the sheen over the crown, and depth between the locks."""
    lamp = _light("HairTop", (1.2, -1.6, 6.0), HAIR_LIGHT, 2.2, (1.0, 0.97, 0.92), (0, 0, 0.7))
    only = bpy.data.collections.new("HairOnly")
    for ob in objs:
        only.objects.link(ob)
    lamp.light_linking.receiver_collection = only


def style_for(p):
    head = st.Head(p, p["mh_V"], mh_data()["faces"])
    parts, front = st.make(head, p["hair"])
    p["front"] = front
    objs = []
    for name, strands, radius, tip, *shade in parts:
        shade = shade[0] if shade else np.random.default_rng(p["seed"]).lognormal(0, 0.12, len(strands))
        if bb.QUICK:
            strands, shade = strands[::2], shade[::2]
            radius *= 1.4
        objs.append(hair_object(name, strands, p["hair_mat"], radius, tip, shade))
    hair_light(objs)
    return objs, 0.0


bb.style_for = style_for


def make_beard(p, mat):
    if p["beard"] not in ("full", "short", "moustache"):
        return []
    strands = st.beard(st.Head(p, p["mh_V"], mh_data()["faces"]), p["beard"])
    return [bb.hair_object("Beard", strands, mat, 0.0024 / bb.THIN, 0.35)]


bb.make_beard = make_beard


def scalp_cover(p, P):
    if p["front"] > 2:
        return st.smooth(0.42, 0.25, P[:, 2]) * st.smooth(0.0, 0.1, P[:, 2] - st.hairline(p, P, 0.6, -0.42, -0.02)) * 0.8
    return st.smooth(-0.04, 0.12, P[:, 2] - st.hairline(p, P, p["front"], -0.5, -0.1, 0.03)) * (P[:, 2] > -0.75)


def shaven_cover(p, q):
    if p["woman"] or q.y > 0.35:
        return 0.0
    z = bb.face_z(p, q.z)
    x = abs(q.x)
    top = -0.40 + 0.26 * bb.smooth(0.15, 0.6, x)
    chin = bb.smooth(-0.06, 0.16, top - z) * bb.smooth(-1.25, -0.95, z)
    lip = (1 - bb.smooth(0.17, 0.24, x)) * bb.smooth(-0.43, -0.40, z) * (1 - bb.smooth(-0.34, -0.30, z))
    mouth = (1 - bb.smooth(0.2, 0.26, x)) * bb.smooth(-0.56, -0.52, z) * (1 - bb.smooth(-0.43, -0.40, z))
    return max(chin * (1 - mouth), lip)


# ---------- who they are ----------

SKIN_FILES = {("caucasian", True): ["young_caucasian_female", "young_caucasian_female2", "young_caucasian_female"],
              ("caucasian", False): ["young_caucasian_male", "young_caucasian_male2", "middleage_caucasian_male"],
              ("asian", True): ["young_asian_female"], ("asian", False): ["young_asian_male"],
              ("african", True): ["young_african_female"], ("african", False): ["young_african_male"]}
IRISES = {(0.20, 0.38, 0.58): ["blue", "greyblue", "blue"], (0.25, 0.40, 0.22): ["green", "hazel"],
          (0.30, 0.17, 0.08): ["brown", "hazel"], (0.12, 0.07, 0.04): ["darkbrown", "brown"], (0.38, 0.45, 0.50): ["grey", "greyblue"]}


# Anders' favourites: the nose of the old Dam 20 (small and soft; never short and turned up: that is a snout) and the mouth of Dam 21
NOSE = {"scale-horiz": -0.05, "scale-vert": 0.16, "scale-depth": -0.10, "hump": -0.08, "point-width": 0.0, "flaring": -0.10, "nostrils-width": -0.10, "point": -0.05,
        "nostrils-angle": 0.7, "greek": 0.11, "curve": -0.10, "trans": -0.20, "volume": -0.05, "width1": 0.0, "width2": 0.0, "septumangle": 0.85}
MOUTH = {"scale-horiz": -0.09, "lowerlip-volume": 0.41, "upperlip-volume": 0.39, "cupidsbow": 0.1, "trans": 0.0, "angles": 0.16, "lowerlip-height": 0.0,
         "upperlip-height": 0.2, "philtrum-volume": 0.15, "laugh-lines": -0.31}


def person(seed, woman):
    p = bb.person(seed, woman)
    rnd = random.Random(seed * 101 + 7 * woman)
    if p["mh_race"].get("asian"):                                   # (half way between two peoples was no natural face)
        p["mh_race"] = {**p["mh_race"], "caucasian": p["mh_race"]["caucasian"] + p["mh_race"]["asian"], "asian": 0.0}
    race = max(p["mh_race"], key=p["mh_race"].get)
    if p["mh_race"].get("asian", 0) >= 0.5:
        race = "asian"
    p["skin_file"] = "skin_" + rnd.choice(SKIN_FILES[(race, woman)]) + "_bare.jpg"
    p["smile"] = max(0.6, min(1.0, p["smile"]))
    p["shaven"] = {"stubble": 0.42, "full": 0.5, "short": 0.5}.get(p["beard"], rnd.uniform(0.03, 0.12))
    p["eye_file"] = "eyes_grey.png"                                 # (its see-through front; the colours are iris.py's)
    p["iris"] = rnd.choice(IRISES[p["eye"]])
    p["lash"] = rnd.choice(("eyelashes01", "eyelashes02", "eyelashes04") if woman else ("eyelashes03",))
    p["brow_file"] = "eyebrow%03d" % rnd.choice((1, 1, 10, 10) if woman else (1, 9, 12, 12))
    a = "eyebrows/eyebrows-angle"                                   # brows that slope inwards look angry
    p["mh_sliders"][a] = min(max(p["mh_sliders"].get(a, 0.0), 0.15 if woman else 0.06), 0.22 if woman else 0.16)
    if woman:
        for part, liked in (("nose/nose-", NOSE), ("mouth/mouth-", MOUTH)):
            for k, v in liked.items():
                p["mh_sliders"][part + k] = p["mh_sliders"].get(part + k, 0.0) * (0.45 if part[0] == "n" else 0.9) + v * (1.2 if part[0] == "n" else 0.9)
    p["face_mix"] = 0.6                                             # near the people the body was measured on
    p["mh_weight"] = 0.52 + (p["mh_weight"] - 0.25) * 0.9           # nobody is skinny
    p["full"] = rnd.uniform(0.1, 0.4)
    p["tuck"] = rnd.choice((1.0, 1.0, 1.0, 0.7))                    # the hair behind the ears, or nearly
    p["age"] = rnd.uniform(0.0, 0.12) if woman else rnd.uniform(0.0, 0.22)
    p["brows_up"] = rnd.uniform(0.0, 0.15)
    p["teeth"] = False
    if not os.environ.get("STYLE"):                                 # two styles that never look natural
        p["hair"] = {"bald": "buzz", "braids": rnd.choice(("wavy", "side_pony")), "middle": ("messy", "messy", "quiff")[seed % 3], "fluffy": "messy" if not woman else "fluffy"}.get(p["hair"], p["hair"])
        if woman and p["hair"] == "curly":                          # (stood out like a mop)
            p["hair"] = "long_side"
        if not woman and race == "african":                         # what grows on them
            p["hair"] = ("fade_crop", "buzz")[seed % 2]
            p["hair_col"], p["hair_rgb"] = (0.92, 0.25, (0.07, 0.05, 0.04)), (0.07, 0.05, 0.04)
    if os.environ.get("TEETH"):
        p["teeth"] = os.environ["TEETH"] == "1"
    return p


_light = bb.light


def light(name, loc, energy, size, color=(1, 1, 1), target=(0, 0, 0.1)):
    """The lamps behind only draw a thin edge of light on the hair, not a halo; the front ones are softer."""
    gain = {"Rim": 0.09, "Rim2": 0.14, "Fill": 1.9, "Bounce": 0.6}.get(name, 1.45)
    if name == "Key":                                               # from above, so nose, lids, lips and chin throw their shade
        loc = (loc[0] * 0.85, loc[1], loc[2] + 1.1)
    ob = _light(name, loc, energy * gain, size * (0.85 if name == "Key" else 1.0), color, target)
    if name in ("Fill", "Bounce"):                                  # only the main lamp is mirrored in the eyes: a clear black pupil
        bpy.data.objects[name].visible_glossy = False
    return ob


bb.light = light


def main():
    a = sys.argv[1:]
    out = os.path.abspath(a[0] if a else ".")
    first, last = int(a[1]) if len(a) > 1 else 1, int(a[2]) if len(a) > 2 else 30
    only = a[3] if len(a) > 3 else None
    os.makedirs(out, exist_ok=True)
    for i in range(first, last + 1):
        for woman, prefix in ((False, "Herr"), (True, "Dam")):
            if only in (None, prefix):
                bb.render_person(person(i, woman), os.path.join(out, f"{prefix}_{i:02d}.png"))
                print(prefix, i, flush=True)


if __name__ == "__main__":
    main()
