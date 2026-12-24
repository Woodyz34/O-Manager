"""python3 finish.py <folder with portraits> <out folder> : the last touch, as a photographer's: a little lighter, more contrast,
and hairs that stick straight out are combed in."""
import os
import sys

import numpy as np
from PIL import Image, ImageFilter
from scipy.ndimage import label, maximum_filter, minimum_filter


def grade(im, light=1.15, contrast=0.24):
    a = np.asarray(im.convert("RGBA")).astype(np.float32) / 255
    x = np.clip(a[..., :3] * light, 0, 1)
    x = x * (1 - contrast) + contrast * (x * x * (3 - 2 * x))
    return Image.fromarray((np.dstack([x, a[..., 3:]]) * 255 + 0.5).astype(np.uint8), "RGBA")


def comb(im, tuft=21, reach=9):
    """Fades out tufts thinner than `tuft` pixels where they reach more than half of `reach` outside the rest of the hair."""
    im = im.convert("RGBA")
    alpha = im.getchannel("A")
    solid = maximum_filter(minimum_filter((np.asarray(alpha) > 90).astype(np.uint8) * 255, tuft), tuft)
    keep = Image.fromarray(maximum_filter(solid, reach)).filter(ImageFilter.GaussianBlur(3)).point(lambda v: min(255, v * 2))
    keep.paste(255, (0, int(im.height * 0.385), im.width, im.height))          # from the ears down strands may hang free
    a = np.asarray(alpha).astype(np.uint16) * np.asarray(keep) // 255
    parts, n = label(a > 25)                                         # and nothing floats loose in the air
    if n > 1:
        a[(parts != np.bincount(parts.ravel())[1:].argmax() + 1) & (parts > 0)] = 0
    im.putalpha(Image.fromarray(a.astype(np.uint8)))
    return im


if __name__ == "__main__":
    os.makedirs(sys.argv[2], exist_ok=True)
    for f in sorted(os.listdir(sys.argv[1])):
        if f.endswith(".png"):
            comb(grade(Image.open(os.path.join(sys.argv[1], f)))).save(os.path.join(sys.argv[2], f))
