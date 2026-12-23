# The leafy trees' bare twigs in winter: two pictures in the forest atlas (Assets/Resources/Textures/TvForestAtlas.png),
# tile 41 twigs spreading from the middle (oak, aspen, rowan, sallow), tile 42 a birch's thin twigs hanging down.
# In winter TvAtlasLit draws them on the cards that carry leaves in summer (2026-12-23).
#   python3 Docs/winter_twigs.py            writes the two tiles into the atlas
#   python3 Docs/winter_twigs.py out.png    only a preview
import math, os, random, sys
from PIL import Image, ImageDraw

SIZE, PAD, UP = 512, 16, 4
ATLAS = os.path.join(os.path.dirname(__file__), '..', 'Assets', 'Resources', 'Textures', 'TvForestAtlas.png')


def twig(draw, rnd, x, y, a, length, wide, depth, bend, fork, drop, tint):
    """One twig from x, y in the direction a, with side twigs; drop: how strongly it turns down."""
    n = max(4, int(length / 62))
    for i in range(n):
        step = length / n
        a += rnd.uniform(-bend, bend)
        if drop:
            d = math.atan2(math.sin(math.pi / 2 - a), math.cos(math.pi / 2 - a))
            a += d * drop
        nx, ny = x + math.cos(a) * step, y + math.sin(a) * step
        w = wide * (1 - 0.6 * i / n)
        s = rnd.uniform(0.85, 1.15)
        c = tuple(int(min(255, t * s)) for t in tint) + (255,)
        draw.line((x, y, nx, ny), fill=c, width=max(1, round(w)))
        r = w / 2
        draw.ellipse((nx - r, ny - r, nx + r, ny + r), fill=c)
        x, y = nx, ny
        if depth > 0 and i > 0 and rnd.random() < fork:
            side = rnd.choice((-1, 1)) * rnd.uniform(0.45, 0.95)
            twig(draw, rnd, x, y, a + side, length * rnd.uniform(0.35, 0.6), w * 0.74, depth - 1, bend, fork, drop, tint)


def tile(kind):
    big = SIZE * UP
    im = Image.new('RGBA', (big, big), (0, 0, 0, 0))
    draw, rnd = ImageDraw.Draw(im), random.Random(41 + kind)
    if kind == 0:
        tint = (84, 72, 62)
        for k in range(8):
            a = k * math.tau / 8 + rnd.uniform(-0.25, 0.25)
            twig(draw, rnd, big / 2 + rnd.uniform(-60, 60), big / 2 + rnd.uniform(-60, 60), a, big * rnd.uniform(0.36, 0.47), 34, 3, 0.2, 0.52, 0, tint)
    else:
        tint = (84, 62, 60)
        for k in range(15):
            x = big * (0.1 + 0.8 * (k + rnd.uniform(0.1, 0.9)) / 15)
            a = math.pi / 2 + (x / big - 0.5) * -1.9
            twig(draw, rnd, big * 0.5 + (x - big * 0.5) * 0.55, big * rnd.uniform(0.05, 0.2), a, big * rnd.uniform(0.5, 0.78), 20, 2, 0.1, 0.2, 0.3, tint)
    inner = SIZE - 2 * PAD
    small = im.resize((SIZE, SIZE), Image.LANCZOS)
    # nothing in the padding, and the empty parts in the twigs' own colour (the smaller sizes blend it in)
    alpha = Image.new('L', (SIZE, SIZE), 0)
    alpha.paste(small.getchannel('A').crop((PAD, PAD, PAD + inner, PAD + inner)), (PAD, PAD))
    solid = Image.new('RGBA', (SIZE, SIZE), tint + (255,))
    solid.alpha_composite(small)
    solid.putalpha(alpha)
    return solid


if __name__ == '__main__':
    tiles = [tile(0), tile(1)]
    if len(sys.argv) > 1:
        show = Image.new('RGBA', (SIZE * 2, SIZE), (225, 230, 238, 255))
        for i, t in enumerate(tiles):
            show.alpha_composite(t, (SIZE * i, 0))
        show.convert('RGB').save(sys.argv[1])
    else:
        Image.MAX_IMAGE_PIXELS = None
        atlas = Image.open(ATLAS).convert('RGBA')
        for i, t in enumerate(tiles):
            n = 41 + i
            atlas.paste(t, (n % 8 * SIZE, n // 8 * SIZE))
        atlas.save(ATLAS)
