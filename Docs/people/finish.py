"""python3 finish.py <folder with portraits> <out folder> : the last touch, as a photographer's: a little lighter, more contrast."""
import os
import sys

import numpy as np
from PIL import Image


def grade(im, light=1.15, contrast=0.24):
    a = np.asarray(im.convert("RGBA")).astype(np.float32) / 255
    x = np.clip(a[..., :3] * light, 0, 1)
    x = x * (1 - contrast) + contrast * (x * x * (3 - 2 * x))
    return Image.fromarray((np.dstack([x, a[..., 3:]]) * 255 + 0.5).astype(np.uint8), "RGBA")


if __name__ == "__main__":
    os.makedirs(sys.argv[2], exist_ok=True)
    for f in sorted(os.listdir(sys.argv[1])):
        if f.endswith(".png"):
            grade(Image.open(os.path.join(sys.argv[1], f))).save(os.path.join(sys.argv[2], f))
