"""Paints eyes the way they look on people: a calm iris with a soft dark rim and a warmer ring round the pupil, and
whites that are not white. The layout is the one of MakeHuman's eye pictures (both eyes on one square)."""
import numpy as np
from scipy import ndimage

MIDDLES = ((0.7055, 0.2965), (0.2925, 0.7025))                      # of the irises on the square, from the top left
RIM = 0.113                                                         # their radius
# the iris, its rim, and the ring round the pupil (sRGB 0..1)
KINDS = {
    "blue": ((0.32, 0.40, 0.48), (0.11, 0.15, 0.20), (0.44, 0.47, 0.46)),
    "greyblue": ((0.35, 0.40, 0.44), (0.14, 0.18, 0.22), (0.48, 0.47, 0.42)),
    "grey": ((0.36, 0.39, 0.39), (0.15, 0.18, 0.20), (0.47, 0.44, 0.37)),
    "green": ((0.36, 0.41, 0.31), (0.13, 0.16, 0.12), (0.46, 0.38, 0.23)),
    "hazel": ((0.38, 0.31, 0.19), (0.15, 0.12, 0.08), (0.41, 0.26, 0.13)),
    "brown": ((0.27, 0.165, 0.095), (0.10, 0.06, 0.04), (0.33, 0.20, 0.11)),
    "darkbrown": ((0.155, 0.095, 0.065), (0.06, 0.04, 0.03), (0.19, 0.115, 0.07)),
}


def paint(kind, seed=0, size=1024, pupil=0.36, white=(0.80, 0.765, 0.735)):
    """The square of one pair of eyes, 0..1 sRGB."""
    rnd = np.random.default_rng(seed)
    y, x = (np.mgrid[0:size, 0:size] + 0.5) / size
    out = np.empty((size, size, 3))
    out[:] = white
    veil = ndimage.gaussian_filter(rnd.normal(size=(size, size)), size / 60)
    out *= 1 + (veil / np.abs(veil).max() * 0.03)[..., None]
    body, rim, ring = (np.array(c) for c in KINDS[kind])
    # fine threads running out from the pupil, all of nearly the same shade
    turn, deep = 1440, 128
    n = rnd.normal(size=(deep, turn))
    fine = ndimage.gaussian_filter(n, (14, 2.0), mode=("nearest", "wrap"))
    broad = ndimage.gaussian_filter(n, (22, 16), mode=("nearest", "wrap"))
    thread = fine / fine.std() * 0.075 + broad / broad.std() * 0.05
    edge = ndimage.gaussian_filter1d(rnd.normal(size=turn), 40, mode="wrap")
    edge = edge / edge.std() * 0.035
    for cx, cy in MIDDLES:
        dx, dy = x - cx, y - cy
        r = np.hypot(dx, dy) / RIM
        # the skin side of the ball is a little redder and darker
        side = np.clip((r - 1.3) / 1.1, 0, 1) * (r < 2.45)
        out *= 1 - side[..., None] * np.array([0.10, 0.19, 0.20])
        a = (np.arctan2(dy, dx) / (2 * np.pi) % 1) * turn
        k = np.clip((r - pupil) / (1 - pupil), 0, 1)
        t = ndimage.map_coordinates(thread, [k * (deep - 1), a], order=1, mode="wrap")
        e = edge[a.astype(int) % turn]
        near = np.clip(1 - (k + e) / 0.36, 0, 1) ** 1.2             # the warm ring
        far = np.clip((k - 0.66 + e * 0.5) / 0.34, 0, 1)            # the dark rim, soft inwards
        far = far * far * (3 - 2 * far)
        c = body * (1 - near[..., None]) + ring * near[..., None]
        c = c * (1 + t[..., None] * 1.4)
        c = c * (1 - 0.82 * far[..., None]) + rim * 0.82 * far[..., None]
        hole = np.clip((r - pupil) / 0.035 + 0.5, 0, 1)[..., None]
        c = c * hole + 0.012 * (1 - hole)
        on = np.clip((1.0 - r) / 0.10 + 0.5, 0, 1)[..., None]       # the rim melts into the white
        on = on * on * (3 - 2 * on)
        out = out * (1 - on) + c * on
    return np.clip(out, 0, 1)
