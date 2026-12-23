"""Paints the words over the town's shops for O-Manager's 3D world (TvTownAtlas.Sign in TV/TvTownAtlas.cs).

Two columns of 16 words, each in a field of 512 x 64 px. The picture is grey: how far a point is from the edge of its
letter (0.5 = on the edge, white inside), so the shader TvTownLit draws the letters sharp however near one stands.

usage: python3 town_signs.py out.png
"""
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy.ndimage import distance_transform_edt

W, H, UP, REACH = 512, 64, 4, 6.0      # field, drawn so many times larger, and px from the edge to black or white
SERIF = "/usr/share/fonts/truetype/liberation/LiberationSerif-Bold.ttf"
ITALIC = "/usr/share/fonts/truetype/liberation/LiberationSerif-BoldItalic.ttf"
SANS = "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf"
SOFT = "/usr/share/fonts/truetype/crosextra/Carlito-Bold.ttf"

# The first 24 stand over the shops of a Nordic town, the last 8 over those of an old southern one
WORDS = [
    ("BAGERI", SERIF), ("Kafé", ITALIC), ("BOKHANDEL", SERIF), ("Blommor", ITALIC), ("SKOR", SANS), ("FRISÖR", SOFT),
    ("GLASS", SANS), ("Konditori", ITALIC), ("URMAKARE", SERIF), ("CYKLAR", SANS), ("TYG & GARN", SERIF), ("JÄRNHANDEL", SANS),
    ("PIZZERIA", SOFT), ("Leksaker", ITALIC), ("OPTIK", SANS), ("ANTIKT", SERIF), ("MUSIK", SOFT), ("SPORT", SANS),
    ("KLÄDER", SERIF), ("Te & kaffe", ITALIC), ("BISTRO", SERIF), ("SKRÄDDERI", SOFT), ("KARTOR & KOMPASSER", SOFT), ("GULDSMED", SERIF),
    ("PANADERÍA", SERIF), ("Café", ITALIC), ("BODEGA", SERIF), ("LIBRERÍA", SOFT), ("Flores", ITALIC), ("FARMACIA", SANS),
    ("MERCADO", SERIF), ("TAPAS", SOFT),
]


def field(word, font):
    big = Image.new("L", (W * UP, H * UP), 0)
    d = ImageDraw.Draw(big)
    spaced = word == word.upper()
    size = 60 * UP
    while True:
        f = ImageFont.truetype(font, size)
        # capitals a little apart, as a sign painter sets them
        gap = size * 0.06 if spaced else 0
        wide = sum(d.textlength(ch, font=f) + gap for ch in word) - gap if gap else d.textlength(word, font=f)
        top, bottom = f.getbbox("H")[1], f.getbbox("H")[3]
        over, under = f.getbbox(word)[1], f.getbbox(word)[3]        # with its rings, accents and tails
        if wide <= (W - 24) * UP and bottom - top <= 40 * UP and under - over <= (H - 8) * UP:
            break
        size -= 4
    x, y = (W * UP - wide) / 2, (H * UP - (bottom - top)) / 2 - top
    y = min(max(y, 4 * UP - over), (H - 4) * UP - under)
    if gap:
        for ch in word:
            d.text((x, y), ch, font=f, fill=255)
            x += d.textlength(ch, font=f) + gap
    else:
        d.text((x, y), word, font=f, fill=255)
    a = np.asarray(big) > 127
    dist = (distance_transform_edt(a) - distance_transform_edt(~a)) / UP
    return np.clip(0.5 + dist / (2 * REACH), 0, 1).reshape(H, UP, W, UP).mean(axis=(1, 3))


def main():
    out = np.zeros((16 * H, 2 * W))
    for i, (word, font) in enumerate(WORDS):
        r, c = i % 16, i // 16
        out[r * H:(r + 1) * H, c * W:(c + 1) * W] = field(word, font)
    Image.fromarray((out * 255 + 0.5).astype(np.uint8)).save(sys.argv[1])


if __name__ == "__main__":
    main()
