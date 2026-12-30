using System;
using System.Collections.Generic;
using MapImport;

// What stands on the lawns of a town's gardens (2026-12-23, Anders: everything still more real; behind their hedges the
// gardens were empty): a table with chairs, a trampoline, a flag pole, a drying rack, a playhouse, a greenhouse, beds of
// vegetables, a grill, a stack of firewood, a swing, a wheelbarrow, a sandpit, a football goal. Each in a few looks, made
// once and drawn as copies (RunThings) like the street's things.
public static partial class TvCityShapes
{
    public enum Garden { Table, Trampoline, Flag, Washing, Playhouse, Greenhouse, Beds, Grill, Wood, Swing, Barrow, Sandpit, Goal,
        // (2026-12-26, Anders: what makes each garden somebody's own; Playhouse is not used any more: houses are on the map)
        Apple, RoundBed, Bench, Fountain, Slide, Arbour, Orange,
        // (2026-12-30, Anders: finer gardens. Thujas and Berries are rows of GardenPlant, laid out by TvWorldBuilder.GardenThings)
        Lilac, Maple, Boxwood, Thujas, Berries, Rockery, Pond, Loungers, BirdBath, Compost, FirePit, Mower }

    public const int GardenKinds = 13;

    // How much room it takes: half its length and width
    public static float GardenRoom(Garden kind)
    {
        switch (kind)
        {
            case Garden.Table: return 1.7f;
            case Garden.Trampoline: return 1.9f;
            case Garden.Flag: return 0.6f;
            case Garden.Washing: return 1.5f;
            case Garden.Playhouse: return 1.5f;
            case Garden.Greenhouse: return 1.8f;
            case Garden.Beds: return 1.7f;
            case Garden.Swing: return 1.7f;
            case Garden.Sandpit: return 1.1f;
            case Garden.Goal: return 1.4f;
            case Garden.Apple: return 1.7f;
            case Garden.Orange: return 1.6f;
            case Garden.RoundBed: return 1.3f;
            case Garden.Bench: return 1.0f;
            case Garden.Fountain: return 1.4f;
            case Garden.Slide: return 1.7f;
            case Garden.Arbour: return 1.4f;
            case Garden.Lilac: return 1.4f;
            case Garden.Maple: return 1.5f;
            case Garden.Boxwood: return 1.0f;
            case Garden.Thujas: return 1.5f;
            case Garden.Berries: return 1.6f;
            case Garden.Rockery: return 1.3f;
            case Garden.Pond: return 1.5f;
            case Garden.Loungers: return 1.4f;
            case Garden.BirdBath: return 0.6f;
            case Garden.FirePit: return 1.7f;
            case Garden.Mower: return 0.7f;
            default: return 0.9f;
        }
    }

    static readonly TvColor GTimber = TvColor.Hex("#8f7a5e"), GGrey = TvColor.Hex("#8b867b"), GDark = TvColor.Hex("#2f3132"), GSteel = TvColor.Hex("#9da2a3"),
        GWhite = TvColor.Hex("#e9e6dc"), GEarth = TvColor.Hex("#44362a");

    // A bed along a house wall, 1.5 m of it: dark soil inside a row of stones, sheet edging or none, with low flowers in
    // front and bushes behind them. The wall is on the -z side
    public static TvShape HouseBed(int seed, int look)
    {
        TvShape Make(bool far)
        {
            var r = new TvRandom(seed);
            var b = new TvShapeBuilder(r);
            const float Half = 0.76f, Deep = 0.62f;
            b.Box(-Half, -0.3f, 0f, Half, 0.05f, Deep, GEarth.Shade(look % 2 == 0 ? 1f : 0.85f));
            int edge = look % 3;
            if (edge == 0)
                for (int i = 0; i < (far ? 1 : 5); i++)
                {
                    float w = far ? 2f * Half : 2f * Half / 5f, x = -Half + w * i;
                    b.Box(x + 0.008f, -0.3f, Deep, x + w - 0.008f, 0.08f + (far ? 0f : r.Range(-0.02f, 0.03f)), Deep + r.Range(0.10f, 0.15f), TvColor.Hex("#938f88").Shade(r.Range(0.78f, 1.12f)));
                }
            else if (edge == 1) b.Box(-Half, -0.3f, Deep, Half, 0.12f, Deep + 0.035f, GTimber.Shade(0.8f));
            TvColor one = Blooms[look % Blooms.Length], two = Blooms[(look * 3 + 1) % Blooms.Length];
            for (int i = 0; i < (far ? 2 : 3); i++)
                FlowerBush(b, r, -0.5f + i * (far ? 1f : 0.5f) + r.Range(-0.08f, 0.08f), 0.03f, r.Range(0.20f, 0.28f), r.Range(0.17f, 0.25f), r.Range(0.45f, 0.95f), one, far ? 3 : 4 + look % 2);
            for (int i = 0; i < (far ? 2 : 5); i++)
                FlowerBush(b, r, -0.6f + i * (far ? 1.2f : 0.3f) + r.Range(-0.06f, 0.06f), 0.03f, r.Range(0.44f, 0.54f), r.Range(0.09f, 0.13f), r.Range(0.13f, 0.24f), i % 2 == 0 ? two : one, far ? 0 : 2);
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // The plants and stones along a garden's edge: 1 a shrub, 2 a flowering plant, 3 a big stone, 5 a thuja, 6 a shrub
    // in winter, its twigs bare
    public static TvShape GardenPlant(int seed, int what, int look)
    {
        TvShape Make(bool far)
        {
            var r = new TvRandom(seed);
            var b = new TvShapeBuilder(r);
            TvColor bloom = Blooms[look % Blooms.Length];
            switch (what)
            {
                case 1:
                {
                    // leaves in several tufts round a middle, some in bloom (currant, rose, hydrangea, spirea)
                    int tile = new[] { TvAtlas.BogShrub, TvAtlas.Raspberry, TvAtlas.Rowan, TvAtlas.BogShrub }[look % 4];
                    TvColor low = new TvColor(135, 140, 125), top = new TvColor(232, 236, 222);
                    b.Star(0f, -0.04f, 0f, far ? 2 : 4, 1.05f, 0.92f, 0.3f, tile, low, top, r.Value() * 3f, 0.05f);
                    for (int i = 0; i < (far ? 0 : 5); i++)
                    {
                        float a = i * 1.2566f + r.Range(-0.3f, 0.3f), d = r.Range(0.2f, 0.32f);
                        b.Star((float)Math.Cos(a) * d, -0.04f, (float)Math.Sin(a) * d, 2, r.Range(0.5f, 0.7f), r.Range(0.5f, 0.8f), 0.3f, tile, low, top.Shade(r.Range(0.85f, 1f)), r.Value() * 3f, 0.05f);
                    }
                    if (look % 2 == 0) FlowerBush(b, r, 0f, 0.05f, 0f, 0.42f, 0.78f, bloom, far ? 4 : 11);
                    break;
                }
                case 2:
                    FlowerBush(b, r, 0f, 0f, 0f, r.Range(0.18f, 0.25f), r.Range(0.28f, 0.5f), bloom, far ? 3 : 7);
                    break;
                case 3:
                    b.Rock(r.Range(0.4f, 0.56f), r.Range(0.28f, 0.42f), r.Range(0.34f, 0.46f), 0.12f, far ? 0 : 1, 5 + look % 4, 0.3f, TvColor.Hex(look % 2 == 0 ? "#a5a29b" : "#97938c"), TvColor.Hex("#667a3a"), 0.08f, 0.15f, -0.35f, true);
                    break;
                case 6:
                    for (int i = 0; i < (far ? 4 : 11); i++)
                    {
                        float a = i * 2.4f, d = 0.1f + 0.42f * (float)Math.Sqrt((i + 0.5f) / 11f), h = r.Range(0.55f, 0.95f) - d * 0.4f, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
                        TvColor twig = TvColor.Hex(look % 3 == 0 ? "#6e3a2e" : "#5d4c3b").Shade(r.Range(0.8f, 1.2f));
                        b.Limb(ca * 0.05f, -0.05f, sa * 0.05f, ca * d * 0.6f, h * 0.55f, sa * d * 0.6f, 0.012f, 0.008f, 3, twig);
                        b.Limb(ca * d * 0.6f, h * 0.55f, sa * d * 0.6f, ca * d, h, sa * d, 0.008f, 0.003f, 3, twig);
                        if (!far) b.Limb(ca * d * 0.6f, h * 0.55f, sa * d * 0.6f, (float)Math.Cos(a + 0.7f) * d, h * 0.9f, (float)Math.Sin(a + 0.7f) * d, 0.007f, 0.003f, 3, twig);
                    }
                    break;
                default:
                    // a thuja: narrow, thick, a little uneven
                    b.Cone(0.2f, 1.7f, 0f, far ? 5 : 8, TvColor.Hex("#1b3018"));
                    for (int i = 0; i < 6; i++)
                        for (int k = 0; k < (far ? 1 : 3); k++)
                        {
                            float a = i * 0.9f + k * 2.094f, d = far ? 0f : 0.24f - 0.034f * i;
                            b.Star((float)Math.Cos(a) * d, i * 0.3f - 0.08f, (float)Math.Sin(a) * d, 2, (far ? 1.1f : 0.72f) - 0.08f * i, 0.72f, 0.1f, TvAtlas.SpruceSpray,
                                   new TvColor(120, 145, 100).Shade(0.75f + 0.07f * i), new TvColor(190, 220, 150), a + r.Value(), 0.05f);
                        }
                    break;
            }
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // Two metres of what grows in a bed along a hedge or a fence, which stands on its -z side: 1 perennials, high ones behind
    // low ones, 2 roses with lavender at their feet, 3 flowering shrubs
    public static TvShape BorderPlants(int seed, int what, int look)
    {
        TvShape Make(bool far)
        {
            var r = new TvRandom(seed);
            var b = new TvShapeBuilder(r);
            TvColor one = Blooms[look % Blooms.Length], two = Blooms[(look * 3 + 1) % Blooms.Length], three = Blooms[(look * 5 + 2) % Blooms.Length], lavender = TvColor.Hex("#76629c");
            float X(int i, int n) => -1f + (i + 0.5f) * 2f / n + r.Range(-0.07f, 0.07f);
            if (what == 3)
            {
                int tile = new[] { TvAtlas.Raspberry, TvAtlas.Rowan, TvAtlas.BogShrub }[look % 3];
                for (int i = 0; i < 2; i++)
                {
                    float x = X(i, 2), s = r.Range(0.85f, 1.15f);
                    b.Star(x, -0.04f, -0.08f, far ? 2 : 4, 0.95f * s, 0.85f * s, 0.3f, tile, new TvColor(130, 138, 118), new TvColor(228, 234, 212), r.Value() * 3f, 0.08f);
                    if (!far) b.Star(x + 0.3f, -0.04f, 0.08f, 2, 0.6f, 0.55f * s, 0.3f, tile, new TvColor(130, 138, 118), new TvColor(214, 224, 198), r.Value() * 3f, 0.05f);
                    if ((look + i) % 2 == 0) FlowerBush(b, r, x, 0.05f, -0.05f, 0.36f, 0.72f * s, one, far ? 3 : 9);
                }
                for (int i = 0; i < (far ? 2 : 4); i++) FlowerBush(b, r, X(i, far ? 2 : 4), 0f, 0.27f, 0.17f, r.Range(0.14f, 0.24f), two, far ? 1 : 3);
                return b.Done();
            }
            int high = far ? 2 : what == 2 ? 3 : 4, low = far ? 2 : 6;
            for (int i = 0; i < high; i++)
                FlowerBush(b, r, X(i, high), 0f, r.Range(-0.2f, -0.06f), (what == 2 ? 0.27f : r.Range(0.2f, 0.27f)) * (far ? 1.35f : 1f), what == 2 ? r.Range(0.6f, 0.8f) : r.Range(0.5f, 0.95f), what == 2 || i % 2 == 0 ? one : two, far ? 2 : 9, false, far ? 3 : 9);
            for (int i = 0; i < low; i++)
                FlowerBush(b, r, X(i, low), 0f, r.Range(0.2f, 0.3f), r.Range(0.12f, 0.17f), what == 2 ? r.Range(0.26f, 0.34f) : r.Range(0.14f, 0.32f), what == 2 ? lavender : i % 3 == 0 ? two : three, far ? 1 : 5);
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // Its foot goes a little down into the ground, for a lawn is never quite level
    public static TvShape GardenThing(int seed, Garden kind, int look)
    {
        if (kind == Garden.Orange) return OrangeTree(new TvRandom(seed), look);
        if (kind == Garden.Bench) return Bench(new TvRandom(seed), look);
        TvShape shape = GardenThing(new TvRandom(seed), kind, look, false);
        // (from far away without the net's threads, the gaps and the split wood)
        if (kind == Garden.Table || kind == Garden.Trampoline || kind == Garden.Wood || kind == Garden.Goal || kind == Garden.Washing || kind == Garden.Beds
            || kind == Garden.Apple || kind == Garden.RoundBed || kind == Garden.Arbour || kind == Garden.Fountain || kind >= Garden.Lilac) shape.far = GardenThing(new TvRandom(seed), kind, look, true);
        return shape;
    }

    static TvShape GardenThing(TvRandom r, Garden kind, int look, bool plain)
    {
        var b = new TvShapeBuilder(r);
        const float Down = -0.25f;
        TvColor wood = look % 3 == 0 ? GTimber : look % 3 == 1 ? GGrey : GWhite;
        switch (kind)
        {
            case Garden.Table:
            {
                // boards with gaps, four chairs, on some a parasol
                if (plain) b.Box(-0.8f, 0.70f, -0.44f, 0.8f, 0.73f, 0.44f, wood);
                else for (int i = 0; i < 6; i++) b.Box(-0.8f, 0.70f, -0.44f + i * 0.15f, 0.8f, 0.73f, -0.44f + i * 0.15f + 0.135f, wood.Shade(r.Range(0.9f, 1.08f)));
                foreach (float x in new[] { -0.7f, 0.7f })
                    foreach (float z in new[] { -0.36f, 0.36f }) b.Box(x - 0.035f, Down, z - 0.035f, x + 0.035f, 0.70f, z + 0.035f, wood.Shade(0.85f));
                for (int k = 0; k < 4; k++)
                {
                    float x = (k % 2 == 0 ? -0.42f : 0.42f) + r.Range(-0.08f, 0.08f), s = k < 2 ? -1f : 1f, z = s * r.Range(0.68f, 0.92f);
                    b.Box(x - 0.23f, 0.40f, z - 0.22f, x + 0.23f, 0.44f, z + 0.22f, wood);
                    if (plain) { b.Box(x - 0.23f, 0.44f, z + s * 0.19f - 0.015f, x + 0.23f, 0.92f, z + s * 0.19f + 0.015f, wood.Shade(0.85f)); continue; }
                    for (int q = 0; q < 4; q++) b.Box(x - 0.23f + q * 0.12f, 0.44f, z + s * 0.19f - 0.015f, x - 0.13f + q * 0.12f, 0.92f, z + s * 0.19f + 0.015f, wood.Shade(0.95f));
                    foreach (float lx in new[] { -0.2f, 0.2f })
                        foreach (float lz in new[] { -0.19f, 0.19f }) b.Box(x + lx - 0.02f, Down, z + lz - 0.02f, x + lx + 0.02f, 0.40f, z + lz + 0.02f, wood.Shade(0.8f));
                }
                if (look % 2 == 0)
                {
                    TvColor cloth = new[] { TvColor.Hex("#d8cdb4"), TvColor.Hex("#8f3b34"), TvColor.Hex("#3e5a48"), TvColor.Hex("#c9c4b8") }[look / 2 % 4];
                    b.Tube(0.025f, 0.02f, 2.4f, 0f, 6, GTimber);
                    b.Cone(1.35f, 0.42f, 2.0f, 8, cloth);
                    b.Underside(1.34f, 2.0f, 2.38f, 8, cloth.Shade(0.6f));
                }
                break;
            }
            case Garden.Trampoline:
            {
                const int Legs = 6, Sides = 18;
                float rad = 1.55f;
                TvColor pad = look % 3 == 0 ? TvColor.Hex("#2f6a45") : look % 3 == 1 ? TvColor.Hex("#2f5378") : GDark;
                b.Tube(rad, rad, 0.02f, 0.78f, Sides, GDark);
                b.Tube(rad - 0.26f, 0.05f, 0.004f, 0.80f, Sides, TvColor.Hex("#1c1d1f"));
                b.Tube(rad, rad - 0.26f, 0.012f, 0.80f, Sides, pad, pad.Shade(1.1f));
                for (int k = 0; k < Legs; k++)
                {
                    float a = k * 6.2832f / Legs, a2 = a + 6.2832f / Legs, cx = (float)Math.Cos(a) * rad, cz = (float)Math.Sin(a) * rad;
                    b.Limb(cx, Down, cz, cx, 0.8f, cz, 0.022f, 0.022f, 5, GSteel);
                    // the net's posts bow out a little, a rope along their tops, and the net as a few thin lines
                    b.Limb(cx * 1.04f, 0.8f, cz * 1.04f, cx * 1.04f, 2.55f, cz * 1.04f, 0.026f, 0.02f, 5, pad);
                    if (plain) continue;
                    float ex = (float)Math.Cos(a2) * rad, ez = (float)Math.Sin(a2) * rad;
                    foreach (float y in new[] { 1.25f, 1.7f, 2.15f, 2.5f }) b.Limb(cx, y, cz, ex, y, ez, 0.006f, 0.006f, 3, GDark);
                    for (int q = 1; q < 6; q++) { float t = q / 6f, x = cx + (ex - cx) * t, z = cz + (ez - cz) * t; b.Limb(x, 0.82f, z, x, 2.5f, z, 0.004f, 0.004f, 3, GDark); }
                }
                break;
            }
            case Garden.Flag:
            {
                b.Box(-0.22f, Down, -0.22f, 0.22f, 0.12f, 0.22f, TvColor.Hex("#9c968c"));
                b.Tube(0.055f, 0.032f, 7.2f, 0.12f, 8, GWhite);
                b.Blob(0.07f, 1f, 1f, 1f, 0f, 7.38f, 0f, 0f, 0, false, TvColor.Hex("#c9a23a"));
                // a pennant hanging down along the pole, blue with a yellow edge
                TvColor blue = TvColor.Hex("#2b5c93"), yellow = TvColor.Hex("#e0b53a");
                float px = 0.05f, py = 7.1f, w = 0.30f;
                for (int i = 0; i < 7; i++)
                {
                    float nx = px + 0.10f + 0.03f * (float)Math.Sin(i * 1.7f + look), ny = py - 0.36f, nw = w * 0.84f, dz0 = 0.05f * (float)Math.Sin(i * 1.3f + look), dz1 = 0.05f * (float)Math.Sin((i + 1) * 1.3f + look);
                    foreach (float side in new[] { -1f, 1f })
                    {
                        b.Triangle(px, py, dz0, px + w * 0.5f, py - 0.05f, dz0, nx, ny, dz1, px, py, dz0 - side, blue);
                        b.Triangle(px + w * 0.5f, py - 0.05f, dz0, nx + nw * 0.5f, ny - 0.05f, dz1, nx, ny, dz1, px, py, dz0 - side, blue);
                        b.Triangle(px + w * 0.5f, py - 0.05f, dz0, px + w, py - 0.1f, dz0, nx + nw * 0.5f, ny - 0.05f, dz1, px, py, dz0 - side, yellow);
                        b.Triangle(px + w, py - 0.1f, dz0, nx + nw, ny - 0.1f, dz1, nx + nw * 0.5f, ny - 0.05f, dz1, px, py, dz0 - side, yellow);
                    }
                    px = nx; py = ny; w = nw;
                }
                break;
            }
            case Garden.Washing:
            {
                // a rotary drying rack, some washing on it
                b.Limb(0f, Down, 0f, 0f, 1.85f, 0f, 0.028f, 0.024f, 6, GSteel);
                for (int k = 0; k < 4; k++)
                {
                    float a = k * 1.5708f, a2 = a + 1.5708f, c = (float)Math.Cos(a), s = (float)Math.Sin(a), c2 = (float)Math.Cos(a2), s2 = (float)Math.Sin(a2);
                    b.Limb(0f, 1.15f, 0f, c * 1.35f, 1.95f, s * 1.35f, 0.014f, 0.012f, 4, GSteel);
                    for (int q = 0; q < 4; q++)
                    {
                        float d = 0.42f + q * 0.29f, y = 1.15f + 0.8f * d / 1.35f;
                        b.Limb(c * d, y, s * d, c2 * d, y, s2 * d, 0.004f, 0.004f, 3, GWhite);
                        if (r.Value() < 0.35f || q == 0) continue;
                        float t0 = r.Range(0.12f, 0.3f), t1 = r.Range(0.6f, 0.86f), drop = r.Range(0.35f, 0.75f);
                        TvColor cloth = new[] { TvColor.Hex("#e4e2dc"), TvColor.Hex("#5a6f8f"), TvColor.Hex("#a3524a"), TvColor.Hex("#c9b27c"), TvColor.Hex("#6b7f6a"), TvColor.Hex("#3b3f48") }[(int)(r.Value() * 5.99f)];
                        float x0 = c * d + (c2 - c) * d * t0, z0 = s * d + (s2 - s) * d * t0, x1 = c * d + (c2 - c) * d * t1, z1 = s * d + (s2 - s) * d * t1, mx = (c + c2) * 0.03f, mz = (s + s2) * 0.03f;
                        foreach (float side in new[] { -1f, 1f })
                        {
                            float ix = x0 - (c + c2) * side, iz = z0 - (s + s2) * side;
                            b.Triangle(x0, y, z0, x1, y, z1, x0 + mx, y - drop, z0 + mz, ix, y, iz, cloth);
                            b.Triangle(x1, y, z1, x1 + mx, y - drop, z1 + mz, x0 + mx, y - drop, z0 + mz, ix, y, iz, cloth.Shade(0.93f));
                        }
                    }
                }
                break;
            }
            case Garden.Playhouse:
            {
                TvColor wall = new[] { TvColor.Hex("#8c3a2c"), TvColor.Hex("#c7a552"), TvColor.Hex("#5f7f93"), TvColor.Hex("#8c3a2c") }[look % 4];
                const float Hx = 1.0f, Hz = 0.8f, Top = 1.25f;
                b.Box(-Hx, Down, -Hz, Hx, Top, Hz, wall);
                // boards: a thin dark joint now and then
                for (int i = 1; i < 10; i++) { float x = -Hx + i * 0.2f; b.Box(x - 0.012f, 0.1f, -Hz - 0.012f, x + 0.012f, Top, -Hz, wall.Shade(0.8f)); b.Box(x - 0.012f, 0.1f, Hz, x + 0.012f, Top, Hz + 0.012f, wall.Shade(0.8f)); }
                foreach (float x in new[] { -Hx, Hx }) foreach (float z in new[] { -Hz, Hz }) b.Box(x - 0.05f, 0f, z - 0.05f, x + 0.05f, Top - 0.07f, z + 0.05f, GWhite);
                // gables and a roof that reaches out
                foreach (float x in new[] { -Hx, Hx }) b.Triangle(x, Top, -Hz, x, Top, Hz, x, Top + 0.62f, 0f, 0f, Top, 0f, wall);
                TvColor roof = look % 2 == 0 ? TvColor.Hex("#3c3b3a") : TvColor.Hex("#8a4a36");
                foreach (float z in new[] { -1f, 1f })
                {
                    float ez = z * (Hz + 0.16f), ey = Top - 0.12f, py = Top + 0.66f;
                    foreach (float up in new[] { -1f, 1f })
                    {
                        TvColor c = up < 0f ? roof : roof.Shade(0.6f);
                        b.Triangle(-Hx - 0.15f, ey, ez, Hx + 0.15f, ey, ez, Hx + 0.15f, py, 0f, 0f, ey + up * 9f, 0f, c);
                        b.Triangle(-Hx - 0.15f, ey, ez, Hx + 0.15f, py, 0f, -Hx - 0.15f, py, 0f, 0f, ey + up * 9f, 0f, c);
                    }
                }
                // a door and windows with white frames
                b.Box(-0.72f, 0.02f, -Hz - 0.03f, -0.18f, 1.08f, -Hz, GWhite);
                b.Box(-0.67f, 0.04f, -Hz - 0.04f, -0.23f, 1.03f, -Hz, look % 2 == 0 ? TvColor.Hex("#33506a") : TvColor.Hex("#3f5a45"));
                b.Box(0.15f, 0.5f, -Hz - 0.03f, 0.7f, 1.0f, -Hz, GWhite);
                foreach (float x in new[] { 0.20f, 0.45f }) b.Box(x, 0.55f, -Hz - 0.036f, x + 0.2f, 0.95f, -Hz, TvColor.Hex("#26313a"));
                break;
            }
            case Garden.Greenhouse:
            {
                TvColor frame = look % 2 == 0 ? TvColor.Hex("#d9dcd8") : TvColor.Hex("#37453c"), glass = TvColor.Hex("#9fb3ad"), dim = TvColor.Hex("#71867f");
                const float Hx = 1.5f, Hz = 1.0f, Top = 1.5f, Ridge = 2.2f;
                b.Box(-Hx, Down, -Hz, Hx, 0.18f, Hz, TvColor.Hex("#8c8881"));
                // the panes, each a little unlike the next (what grows behind them shows as green)
                for (int i = 0; i < 5; i++)
                {
                    float x0 = -Hx + i * 0.6f, x1 = x0 + 0.6f;
                    foreach (float s in new[] { -1f, 1f })
                    {
                        TvColor low = dim.Lerp(TvColor.Hex("#4f6f3f"), r.Range(0.2f, 0.7f)), up = glass.Shade(r.Range(0.92f, 1.08f));
                        b.Box(x0, 0.18f, s * Hz - 0.01f, x1, 0.95f, s * Hz + 0.01f, low);
                        b.Box(x0, 0.95f, s * Hz - 0.01f, x1, Top, s * Hz + 0.01f, up);
                        b.Triangle(x0, Top, s * Hz, x1, Top, s * Hz, x1, Ridge, 0f, x0, Top - 2f, 0f, up.Shade(1.06f));
                        b.Triangle(x0, Top, s * Hz, x1, Ridge, 0f, x0, Ridge, 0f, x0, Top - 2f, 0f, up.Shade(1.06f));
                        b.Limb(x0, 0.18f, s * Hz, x0, Top, s * Hz, 0.018f, 0.018f, 4, frame);
                        b.Limb(x0, Top, s * Hz, x0, Ridge, 0f, 0.018f, 0.018f, 4, frame);
                    }
                }
                foreach (float s in new[] { -1f, 1f })
                {
                    b.Box(s * Hx - 0.01f, 0.18f, -Hz, s * Hx + 0.01f, Top, Hz, dim.Shade(1.05f));
                    b.Triangle(s * Hx, Top, -Hz, s * Hx, Top, Hz, s * Hx, Ridge, 0f, 0f, Top, 0f, glass);
                    foreach (float z in new[] { -Hz, -0.36f, 0.36f, Hz }) b.Limb(s * Hx * 1.005f, 0.18f, z, s * Hx * 1.005f, Math.Abs(z) > 0.9f ? Top : 1.95f, z, 0.02f, 0.02f, 4, frame);
                    b.Limb(s * Hx, Top, -Hz, s * Hx, Ridge, 0f, 0.02f, 0.02f, 4, frame);
                    b.Limb(s * Hx, Top, Hz, s * Hx, Ridge, 0f, 0.02f, 0.02f, 4, frame);
                    b.Limb(-Hx, Top, s * Hz, Hx, Top, s * Hz, 0.022f, 0.022f, 4, frame);
                }
                b.Limb(-Hx, Ridge, 0f, Hx, Ridge, 0f, 0.025f, 0.025f, 4, frame);
                break;
            }
            case Garden.Beds:
            {
                // pallet collars with earth, rows of something green in each
                int many = 2 + look % 2;
                for (int k = 0; k < many; k++)
                {
                    float cx = (k - (many - 1) / 2f) * 1.12f, h = 0.2f + 0.19f * ((look + k) % 2);
                    TvColor t = GTimber.Shade(r.Range(0.8f, 1.05f));
                    b.Box(cx - 0.42f, Down, -0.62f, cx + 0.42f, h, -0.60f, t); b.Box(cx - 0.42f, Down, 0.60f, cx + 0.42f, h, 0.62f, t);
                    b.Box(cx - 0.42f, Down, -0.62f, cx - 0.40f, h, 0.62f, t.Shade(0.94f)); b.Box(cx + 0.40f, Down, -0.62f, cx + 0.42f, h, 0.62f, t.Shade(0.94f));
                    b.Box(cx - 0.40f, Down, -0.60f, cx + 0.40f, h - 0.05f, 0.60f, GEarth);
                    int kind2 = (look + k) % 3;
                    for (int q = 0; q < (plain ? 2 : 6); q++)
                        FlowerBush(b, r, cx + (q % 2 == 0 ? -0.19f : 0.19f), h - 0.05f, -0.4f + q / 2 * 0.4f, r.Range(0.10f, 0.15f), kind2 == 0 ? r.Range(0.12f, 0.2f) : r.Range(0.22f, 0.4f), Blooms[(look + k) % Blooms.Length], kind2 == 2 ? 4 : 0);
                }
                break;
            }
            case Garden.Grill:
            {
                foreach (float a in new[] { 0.3f, 2.4f, 4.5f }) b.Limb((float)Math.Cos(a) * 0.3f, Down, (float)Math.Sin(a) * 0.3f, (float)Math.Cos(a) * 0.14f, 0.62f, (float)Math.Sin(a) * 0.14f, 0.012f, 0.012f, 4, GSteel);
                TvColor pot = look % 3 == 1 ? TvColor.Hex("#6e2a24") : TvColor.Hex("#1f2022");
                b.Tube(0.12f, 0.27f, 0.17f, 0.60f, 14, pot.Shade(0.8f), pot);
                b.Tube(0.285f, 0.285f, 0.02f, 0.77f, 14, GSteel);
                b.Tube(0.28f, 0.20f, 0.12f, 0.79f, 14, pot, pot.Shade(1.25f));
                b.Tube(0.20f, 0.02f, 0.06f, 0.91f, 14, pot.Shade(1.25f), pot.Shade(1.5f));
                b.Box(-0.06f, 0.99f, -0.015f, 0.06f, 1.01f, 0.015f, GTimber);
                // a small table beside it
                b.Box(0.45f, 0.72f, -0.22f, 0.85f, 0.75f, 0.22f, wood);
                foreach (float x in new[] { 0.48f, 0.82f }) foreach (float z in new[] { -0.19f, 0.19f }) b.Box(x - 0.015f, Down, z - 0.015f, x + 0.015f, 0.72f, z + 0.015f, wood.Shade(0.8f));
                break;
            }
            case Garden.Wood:
            {
                // split wood stacked between two posts, a tin roof on it
                foreach (float x in new[] { -0.95f, 0.95f }) b.Box(x - 0.04f, Down, -0.18f, x + 0.04f, 1.25f, 0.18f, GGrey);
                if (plain) b.Box(-0.91f, 0f, -0.17f, 0.91f, 0.98f, 0.17f, TvColor.Hex("#96794f"));
                else for (int row = 0; row < 8; row++)
                    for (int i = 0; i < 13; i++)
                    {
                        if (row > 6 && r.Value() < 0.4f) continue;
                        float x = -0.84f + i * 0.14f + (row % 2) * 0.03f + r.Range(-0.012f, 0.012f), y = 0.06f + row * 0.13f, d = r.Range(-0.02f, 0.03f);
                        float w = r.Range(0.05f, 0.064f), t = r.Range(0.045f, 0.058f);
                        b.Box(x - w, y - t, -0.178f - d, x + w, y + t, 0.178f + d, TvColor.Hex(r.Value() < 0.3f ? "#a98a63" : "#c2a274").Shade(r.Range(0.62f, 1.1f)));
                    }
                if (!plain) b.Box(-0.91f, 0f, -0.15f, 0.91f, 0.92f, 0.15f, TvColor.Hex("#3a3027"));
                b.Box(-1.08f, 1.25f, -0.3f, 1.08f, 1.28f, 0.3f, look % 2 == 0 ? TvColor.Hex("#5b5f60") : TvColor.Hex("#7a3b30"));
                break;
            }
            case Garden.Swing:
            {
                TvColor beam = look % 2 == 0 ? GTimber : TvColor.Hex("#3f6b8e");
                foreach (float x in new[] { -1.4f, 1.4f }) foreach (float z in new[] { -0.8f, 0.8f }) b.Limb(x, Down, z * 1.1f, x, 2.1f, 0f, 0.05f, 0.05f, 6, beam);
                b.Limb(-1.5f, 2.1f, 0f, 1.5f, 2.1f, 0f, 0.055f, 0.055f, 6, beam.Shade(0.9f));
                foreach (float x in new[] { -0.6f, 0.55f })
                {
                    float lean = r.Range(-0.12f, 0.12f);
                    foreach (float s in new[] { -0.19f, 0.19f }) b.Limb(x + s, 2.1f, 0f, x + s, 0.46f, lean, 0.008f, 0.008f, 3, GWhite);
                    b.Box(x - 0.22f, 0.43f, lean - 0.09f, x + 0.22f, 0.465f, lean + 0.09f, x < 0f ? TvColor.Hex("#a83a32") : GDark);
                }
                break;
            }
            case Garden.Barrow:
            {
                TvColor tub = look % 2 == 0 ? TvColor.Hex("#3f6b4a") : TvColor.Hex("#8d9294");
                b.Limb(-0.75f, 0.52f, -0.24f, 0.55f, 0.22f, -0.08f, 0.018f, 0.018f, 5, GDark);
                b.Limb(-0.75f, 0.52f, 0.24f, 0.55f, 0.22f, 0.08f, 0.018f, 0.018f, 5, GDark);
                foreach (float z in new[] { -0.2f, 0.2f }) b.Limb(-0.3f, 0.4f, z, -0.34f, Down, z, 0.016f, 0.016f, 4, GDark);
                b.Limb(0.55f, 0.2f, -0.05f, 0.55f, 0.2f, 0.05f, 0.2f, 0.2f, 12, GDark);
                foreach (float z in new[] { -1f, 1f }) b.Triangle(-0.42f, 0.66f, z * 0.32f, 0.5f, 0.62f, z * 0.32f, -0.2f, 0.36f, z * 0.2f, 0f, 0.5f, 0f, tub);
                foreach (float z in new[] { -1f, 1f }) b.Triangle(0.5f, 0.62f, z * 0.32f, 0.25f, 0.33f, z * 0.18f, -0.2f, 0.36f, z * 0.2f, 0f, 0.5f, 0f, tub);
                b.Box(-0.36f, 0.36f, -0.24f, 0.4f, 0.6f, 0.24f, look % 3 == 0 ? GEarth : TvColor.Hex("#5d7a3a"));
                break;
            }
            case Garden.Sandpit:
            {
                b.Box(-0.9f, Down, -0.9f, 0.9f, 0.10f, 0.9f, TvColor.Hex("#c9b585"));
                foreach (float s in new[] { -1f, 1f })
                {
                    b.Box(-1.02f, Down, s * 0.96f - 0.09f, 1.02f, 0.24f, s * 0.96f + 0.09f, wood);
                    b.Box(s * 0.96f - 0.09f, Down, -0.88f, s * 0.96f + 0.09f, 0.24f, 0.88f, wood.Shade(0.95f));
                }
                b.Cone(0.3f, 0.2f, 0.10f, 9, TvColor.Hex("#c0ab7c"), -0.3f, 0.2f);
                b.Tube(0.07f, 0.10f, 0.16f, 0.10f, 9, TvColor.Hex("#b5392f"), null, 0f, 1f, 0.35f, 0.25f);
                b.Box(0.1f, 0.10f, -0.5f, 0.36f, 0.22f, -0.36f, TvColor.Hex("#d9a92e"));
                b.Limb(0.45f, 0.12f, -0.2f, 0.62f, 0.13f, 0.05f, 0.012f, 0.03f, 4, TvColor.Hex("#2f6fa8"));
                break;
            }
            case Garden.Apple:
            {
                // an old fruit tree: a short leaning trunk forking low, a wide crown, fruit (from look 8 on: winter, none)
                float h = 1.0f + 0.25f * (look % 3), wide = 1.35f + 0.2f * (look % 2), y = h + wide * 0.72f, lean = 0.16f * (look % 4 - 1.5f);
                TvColor bark = new TvColor(140, 132, 120);
                b.Limb(new[] { 0f, Down, 0f, lean * 0.4f, h * 0.6f, lean * 0.3f, lean, h * 1.08f, 0f }, new[] { 0.16f, 0.12f, 0.10f }, plain ? 4 : 7, TvAtlas.BeechBark, 1f, 1.2f, new[] { bark.Shade(0.75f), bark, bark });
                for (int k = 0; k < (plain ? 3 : 5); k++)
                {
                    float a = k * 1.2566f + look, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                    b.Limb(lean, h, 0f, lean + c * wide * 0.6f, y + 0.08f * (k % 3), s * wide * 0.6f, 0.06f, 0.02f, 4, TvColor.Hex("#5b5145"));
                }
                LeafCrown(b, r, lean, y, 0f, wide, wide * 0.72f, plain ? 14 : 46, plain ? 1.3f : 0.85f, TvAtlas.BroadLeaves, new TvColor(112, 124, 92), new TvColor(222, 226, 192));
                TvColor fruit = new[] { TvColor.Hex("#a8322a"), TvColor.Hex("#b9a53a"), TvColor.Hex("#8aa03c"), TvColor.Hex("#5a2f52") }[look % 4];
                for (int i = 0; i < (plain || look >= 8 ? 0 : 20); i++)
                {
                    float a = i * 2.4f, e = -0.6f + 1.2f * ((i * 7) % 10) / 10f, c = (float)Math.Cos(e) * wide * 0.95f;
                    b.Blob(0.042f, 1f, 0.95f, 1f, lean + (float)Math.Cos(a) * c, y + (float)Math.Sin(e) * wide * 0.68f, (float)Math.Sin(a) * c, 0f, 0, false, fruit.Shade(0.85f + 0.03f * (i % 9)));
                }
                // a few windfalls in the grass
                for (int i = 0; i < (plain || look >= 8 ? 0 : 5); i++)
                    b.Blob(0.04f, 1f, 0.9f, 1f, (float)Math.Cos(i * 1.9f) * (0.5f + 0.17f * i), 0.03f, (float)Math.Sin(i * 1.9f) * (0.5f + 0.17f * i), 0f, 0, false, fruit.Shade(0.8f));
                break;
            }
            case Garden.RoundBed:
            {
                // a round flower bed in the lawn, stones round it, tall flowers in the middle
                const float Out = 1.05f;
                b.Tube(Out, Out * 0.9f, 0.32f, Down, plain ? 8 : 14, GEarth, GEarth);
                b.Tube(Out * 0.9f, 0.05f, 0.08f, Down + 0.32f, plain ? 8 : 14, GEarth, GEarth);
                int stones = plain ? 0 : 17;
                for (int i = 0; i < stones; i++)
                {
                    float a = i * 6.2832f / stones, s = r.Range(0.13f, 0.18f);
                    b.Blob(s, 1f, 0.75f, 1f, (float)Math.Cos(a) * Out, 0.03f, (float)Math.Sin(a) * Out, 0.1f, 0, true, TvColor.Hex("#938f88").Shade(r.Range(0.78f, 1.12f)));
                }
                if (look >= 8) break;
                TvColor one = Blooms[look % Blooms.Length], two = Blooms[(look * 3 + 1) % Blooms.Length], three = Blooms[(look * 5 + 2) % Blooms.Length];
                FlowerBush(b, r, 0f, 0.1f, 0f, 0.32f, 0.85f, one, plain ? 4 : 10);
                for (int i = 0; i < (plain ? 4 : 6); i++) { float a = i * 6.2832f / (plain ? 4 : 6); FlowerBush(b, r, (float)Math.Cos(a) * 0.45f, 0.08f, (float)Math.Sin(a) * 0.45f, 0.21f, r.Range(0.4f, 0.55f), two, plain ? 3 : 5); }
                for (int i = 0; i < (plain ? 0 : 11); i++) { float a = i * 0.5712f; FlowerBush(b, r, (float)Math.Cos(a) * 0.79f, 0.04f, (float)Math.Sin(a) * 0.79f, 0.12f, r.Range(0.15f, 0.24f), i % 2 == 0 ? three : one, 2); }
                break;
            }
            case Garden.Fountain:
            {
                // a stone basin with water, a stem and a bowl, the water running over (from look 8 on: winter, dry)
                TvColor stone = TvColor.Hex(look % 2 == 0 ? "#b5b0a5" : "#a8a49c"), water = TvColor.Hex("#4e6d74"), spray = TvColor.Hex("#dfe8ea");
                int n = plain ? 8 : 18;
                b.Tube(1.02f, 1.0f, 0.68f, Down, n, stone.Shade(0.85f), stone);
                b.Tube(1.08f, 1.08f, 0.09f, 0.40f, n, stone, stone.Shade(1.06f));
                b.Tube(0.99f, 0.02f, 0.012f, 0.40f, n, look >= 8 ? stone.Shade(0.8f) : water, look >= 8 ? stone.Shade(0.8f) : water);
                b.Tube(0.17f, 0.10f, 0.62f, 0.48f, plain ? 5 : 10, stone.Shade(0.9f), stone);
                b.Tube(0.12f, 0.46f, 0.15f, 1.08f, n, stone.Shade(0.9f), stone);
                b.Tube(0.44f, 0.02f, 0.01f, 1.20f, n, look >= 8 ? stone.Shade(0.8f) : water, look >= 8 ? stone.Shade(0.8f) : water);
                b.Tube(0.05f, 0.03f, 0.2f, 1.22f, 6, stone, stone);
                if (look >= 8 || plain) break;
                for (int i = 0; i < 6; i++)
                {
                    // a thin stream from the rim down to the basin, and one up from the middle falling out
                    float a = i * 1.0472f, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                    b.Limb(c * 0.46f, 1.22f, s * 0.46f, c * 0.56f, 1.02f, s * 0.56f, 0.012f, 0.010f, 3, spray);
                    b.Limb(c * 0.56f, 1.02f, s * 0.56f, c * 0.61f, 0.5f, s * 0.61f, 0.010f, 0.008f, 3, spray);
                    b.Limb(0f, 1.42f, 0f, c * 0.1f, 1.62f, s * 0.1f, 0.010f, 0.009f, 3, spray);
                    b.Limb(c * 0.1f, 1.62f, s * 0.1f, c * 0.26f, 1.24f, s * 0.26f, 0.009f, 0.007f, 3, spray);
                }
                break;
            }
            case Garden.Slide:
            {
                // a ladder up to a small platform and a slide down from it, along z
                TvColor frame = TvColor.Hex(look % 2 == 0 ? "#8f7a5e" : "#4d6f8c"), chute = new[] { TvColor.Hex("#b5392f"), TvColor.Hex("#d9a92e"), TvColor.Hex("#2f6fa8"), TvColor.Hex("#4f8a45") }[look % 4];
                foreach (float x in new[] { -0.27f, 0.27f })
                {
                    b.Limb(x, Down, -1.5f, x, 1.3f, -1.0f, 0.032f, 0.032f, 6, frame);
                    b.Limb(x, 1.3f, -1.0f, x, 1.95f, -0.85f, 0.028f, 0.028f, 6, frame);
                    b.Limb(x, Down, -0.42f, x, 1.95f, -0.45f, 0.032f, 0.032f, 6, frame);
                    b.Limb(x, 1.95f, -0.85f, x, 1.95f, -0.45f, 0.028f, 0.028f, 6, frame);
                }
                for (int i = 0; i < 4; i++) { float t = (i + 0.9f) / 5f; b.Limb(-0.27f, 1.3f * t, -1.5f + 0.5f * (1.3f * t + 0.25f) / 1.55f, 0.27f, 1.3f * t, -1.5f + 0.5f * (1.3f * t + 0.25f) / 1.55f, 0.02f, 0.02f, 5, frame); }
                b.Box(-0.29f, 1.24f, -1.0f, 0.29f, 1.3f, -0.4f, frame.Shade(0.95f));
                // the chute: steep, then level at its foot
                float[] cz = { -0.42f, 0.95f, 1.5f }, cy = { 1.3f, 0.34f, 0.27f };
                for (int i = 0; i < 2; i++)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        float up = side == 0 ? 0f : -0.03f, look2 = side == 0 ? -5f : 5f;
                        TvColor c = chute.Shade(side == 0 ? 1.08f : 0.7f);
                        b.Triangle(-0.24f, cy[i] + up, cz[i], 0.24f, cy[i] + up, cz[i], 0.24f, cy[i + 1] + up, cz[i + 1], 0f, look2, 0f, c);
                        b.Triangle(-0.24f, cy[i] + up, cz[i], 0.24f, cy[i + 1] + up, cz[i + 1], -0.24f, cy[i + 1] + up, cz[i + 1], 0f, look2, 0f, c);
                    }
                    foreach (float x in new[] { -0.25f, 0.25f }) b.Limb(x, cy[i] + 0.08f, cz[i], x, cy[i + 1] + 0.08f, cz[i + 1], 0.045f, 0.045f, 5, chute);
                }
                foreach (float x in new[] { -0.2f, 0.2f }) b.Limb(x, Down, 1.3f, x, 0.27f, 1.3f, 0.025f, 0.025f, 5, frame);
                break;
            }
            case Garden.Arbour:
            {
                // a rose arch with climbing plants over it and a seat under
                TvColor post = look % 2 == 0 ? GWhite : GTimber;
                foreach (float x in new[] { -0.8f, 0.8f }) foreach (float z in new[] { -0.35f, 0.35f }) b.Box(x - 0.045f, Down, z - 0.045f, x + 0.045f, 2.1f, z + 0.045f, post);
                foreach (float z in new[] { -0.35f, 0.35f }) b.Box(-1.0f, 2.1f, z - 0.03f, 1.0f, 2.2f, z + 0.03f, post);
                for (int i = 0; i < 7; i++) b.Box(-0.9f + i * 0.3f - 0.02f, 2.2f, -0.5f, -0.9f + i * 0.3f + 0.02f, 2.27f, 0.5f, post.Shade(0.96f));
                b.Box(-0.74f, 0.4f, -0.3f, 0.74f, 0.45f, 0.1f, post.Shade(0.92f));
                b.Box(-0.74f, 0.55f, -0.33f, 0.74f, 0.95f, -0.3f, post.Shade(0.96f));
                if (look >= 8) break;
                for (int i = 0; i < (plain ? 4 : 12); i++)
                {
                    // up both sides and over the top
                    float t = (i + 0.5f) / (plain ? 4f : 12f), x = t < 0.35f ? -0.85f : t > 0.65f ? 0.85f : -0.85f + 1.7f * (t - 0.35f) / 0.3f, y = t < 0.35f ? t / 0.35f * 2f : t > 0.65f ? (1f - t) / 0.35f * 2f : 2.15f;
                    FlowerBush(b, r, x, y, r.Range(-0.25f, 0.25f), 0.26f, 0.42f, Blooms[look % Blooms.Length], plain ? 2 : 5);
                }
                break;
            }
            case Garden.Lilac:
            {
                // a big flowering bush, taller than a man: lilac, mock orange, guelder rose; several stems, leaves to the ground
                float wide = 1.05f + 0.12f * (look % 3), tall = 1.2f + 0.14f * (look % 4);
                for (int k = 0; k < (plain ? 3 : 7); k++)
                {
                    float a = k * 0.8976f + look, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                    b.Limb(c * 0.12f, Down, s * 0.12f, c * wide * 0.6f, tall * 1.3f, s * wide * 0.6f, 0.032f, 0.012f, 4, TvColor.Hex("#6a5d4e"));
                }
                LeafCrown(b, r, 0f, tall * 0.98f, 0f, wide, tall, plain ? 14 : 44, plain ? 1.25f : 0.8f, TvAtlas.BroadLeaves, new TvColor(96, 112, 84), new TvColor(208, 220, 176));
                if (look >= 8) break;
                TvColor bloom = new[] { TvColor.Hex("#9a7bb0"), TvColor.Hex("#e6e2d8"), TvColor.Hex("#7e5796"), TvColor.Hex("#d9a3b4") }[look % 4];
                for (int i = 0; i < (plain ? 5 : 46); i++)
                {
                    // upright clusters, more of them high up
                    float up = 0.95f - 1.25f * (i + 0.5f) / (plain ? 5 : 46), a = i * 2.4f, round = (float)Math.Sqrt(1f - up * up) * wide * 0.98f, y = tall * 0.98f + up * tall * 0.97f;
                    b.Blob(plain ? 0.13f : r.Range(0.045f, 0.065f), 0.85f, 2.3f, 0.85f, (float)Math.Cos(a) * round, y, (float)Math.Sin(a) * round, 0.3f, 0, true, bloom.Shade(r.Range(0.85f, 1.1f)));
                }
                break;
            }
            case Garden.Maple:
            {
                // a small ornamental tree with dark red leaves, a low wide crown on two or three stems
                float wide = 1.3f, y = 1.95f + 0.1f * (look % 3);
                for (int k = 0; k < 3; k++)
                {
                    float a = k * 2.0944f + look, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                    b.Limb(new[] { c * 0.05f, Down, s * 0.05f, c * 0.2f, 0.9f, s * 0.2f, c * 0.65f, y, s * 0.65f }, new[] { 0.075f, 0.055f, 0.025f }, plain ? 4 : 6, TvAtlas.BeechBark, 1f, 1.2f,
                           new[] { new TvColor(118, 108, 98), new TvColor(130, 120, 110), new TvColor(130, 120, 110) });
                }
                LeafCrown(b, r, 0f, y, 0f, wide, 0.8f, plain ? 14 : 46, plain ? 1.1f : 0.72f, TvAtlas.BroadLeaves, new TvColor(150, 52, 46), new TvColor(255, 116, 92));
                break;
            }
            case Garden.Boxwood:
            {
                // clipped box: balls of different sizes and a cone, set in gravel
                b.Tube(0.95f, 0.9f, 0.3f, Down, plain ? 7 : 12, TvColor.Hex("#8c8781"), TvColor.Hex("#8c8781"));
                TvColor low = new TvColor(84, 104, 76), high = new TvColor(182, 204, 146);
                void Ball(float x, float z, float q)
                {
                    b.Blob(q * 0.86f, 1f, 1f, 1f, x, q * 0.92f, z, 0f, plain ? 0 : 1, false, TvColor.Hex("#2f4426"));
                    LeafCrown(b, r, x, q * 0.92f, z, q, q, plain ? 7 : 24, q * 0.85f, TvAtlas.BroadLeaves, low, high);
                }
                Ball(-0.35f, 0.2f, 0.42f);
                Ball(0.42f, 0.32f, 0.3f);
                if (look % 2 == 0) Ball(0.12f, -0.45f, 0.26f);
                else for (int i = 0; i < (plain ? 3 : 7); i++) { float t = i / (plain ? 3f : 7f); LeafCrown(b, r, 0.12f, 0.15f + t * 1.05f, -0.45f, 0.34f * (1f - t) + 0.05f, 0.14f, plain ? 3 : 6, 0.32f, TvAtlas.BroadLeaves, low, high); }
                break;
            }
            case Garden.Rockery:
            {
                // a mound of stones with low flowers between them
                b.Tube(1.15f, 0.55f, 0.55f, Down, plain ? 7 : 11, GEarth, GEarth.Shade(1.1f));
                int stones = plain ? 6 : 13;
                for (int i = 0; i < stones; i++)
                {
                    float a = i * 2.4f, d = 0.25f + 0.85f * (float)Math.Sqrt((i + 0.5f) / stones), s = r.Range(0.17f, 0.32f), y = 0.32f * (1f - d) + 0.02f;
                    b.Blob(s, r.Range(1f, 1.4f), r.Range(0.6f, 0.9f), r.Range(0.9f, 1.2f), (float)Math.Cos(a) * d, y, (float)Math.Sin(a) * d, 0.16f, 0, true, TvColor.Hex(i % 3 == 0 ? "#8b867e" : "#9d9890").Shade(r.Range(0.85f, 1.1f)));
                }
                if (look >= 8) break;
                for (int i = 0; i < (plain ? 4 : 11); i++)
                {
                    float a = i * 2.4f + 1.2f, d = 0.95f * (float)Math.Sqrt((i + 0.5f) / (plain ? 4 : 11));
                    FlowerBush(b, r, (float)Math.Cos(a) * d, 0.26f * (1f - d) + 0.03f, (float)Math.Sin(a) * d, r.Range(0.12f, 0.2f), r.Range(0.14f, 0.3f), Blooms[(look + i) % Blooms.Length], plain ? 2 : 5);
                }
                break;
            }
            case Garden.Pond:
            {
                // a small pond in a ring of flat stones, reeds at one side and lily pads (from look 8 on: ice)
                int n = plain ? 9 : 16;
                b.Tube(1.2f, 1.2f, 0.27f, Down, n, GDark, look >= 8 ? TvColor.Hex("#aebcc2") : TvColor.Hex("#33474a"));
                for (int i = 0; i < n; i++)
                {
                    float a = i * 6.2832f / n, s = r.Range(0.2f, 0.27f);
                    b.Blob(s, 1.15f, 0.36f, 1f, (float)Math.Cos(a) * 1.22f, 0.04f, (float)Math.Sin(a) * 1.22f, 0.14f, 0, true, TvColor.Hex("#928d85").Shade(r.Range(0.8f, 1.12f)));
                }
                for (int i = 0; i < (plain ? 2 : 5); i++) { float a = 0.4f + i * 0.28f; b.Star((float)Math.Cos(a) * 0.95f, 0f, (float)Math.Sin(a) * 0.95f, 2, 0.45f, r.Range(0.6f, 0.95f), 0.08f, TvAtlas.BogShrub, new TvColor(120, 132, 100), new TvColor(214, 222, 170), a, 0.03f); }
                if (look >= 8 || plain) break;
                for (int i = 0; i < 6; i++)
                {
                    float a = 2.6f + i * 0.55f, d = 0.45f + 0.09f * (i * 3 % 5), x = (float)Math.Cos(a) * d, z = (float)Math.Sin(a) * d;
                    b.Tube(0.12f, 0.12f, 0.008f, 0.025f, 7, TvColor.Hex("#4c6b34"), TvColor.Hex("#5b7d3d"), 0f, 1f, x, z);
                    if (i % 3 == 0) b.Blob(0.05f, 1f, 0.7f, 1f, x, 0.07f, z, 0f, 0, true, TvColor.Hex("#e7d9dd"));
                }
                break;
            }
            case Garden.Loungers:
            {
                // two sun beds with cushions and a parasol between them (from look 8 on: winter, folded away under a cover)
                if (look >= 8) { b.Box(-0.45f, Down, -0.9f, 0.45f, 0.62f, 0.9f, TvColor.Hex("#5b625c")); break; }
                TvColor cushion = new[] { TvColor.Hex("#d9d3c4"), TvColor.Hex("#5f7d8c"), TvColor.Hex("#8a9a7b"), TvColor.Hex("#c79a5a") }[look % 4];
                foreach (float x in new[] { -0.62f, 0.62f })
                {
                    foreach (float sx in new[] { -0.28f, 0.28f }) foreach (float z in new[] { -0.8f, 0.05f, 0.85f }) b.Box(x + sx - 0.025f, Down, z - 0.025f, x + sx + 0.025f, 0.3f, z + 0.025f, wood.Shade(0.85f));
                    b.Box(x - 0.31f, 0.27f, -0.25f, x + 0.31f, 0.32f, 0.95f, wood);
                    b.Box(x - 0.28f, 0.32f, -0.25f, x + 0.28f, 0.4f, 0.93f, cushion);
                    // the back, raised
                    foreach (float up in new[] { 0f, 0.075f })
                        foreach (float side in new[] { -1f, 1f })
                        {
                            TvColor c = up > 0f ? cushion : wood.Shade(0.8f);
                            b.Triangle(x - 0.28f, 0.33f + up, -0.25f, x + 0.28f, 0.33f + up, -0.25f, x + 0.28f, 0.78f + up, -0.86f, x, 0.5f - side * 5f, -0.5f - side * 3f, c);
                            b.Triangle(x - 0.28f, 0.33f + up, -0.25f, x + 0.28f, 0.78f + up, -0.86f, x - 0.28f, 0.78f + up, -0.86f, x, 0.5f - side * 5f, -0.5f - side * 3f, c);
                        }
                }
                TvColor cloth = new[] { TvColor.Hex("#e3dcc8"), TvColor.Hex("#3e5a48"), TvColor.Hex("#b8563f") }[look % 3];
                b.Tube(0.024f, 0.02f, 2.55f, Down, 6, GTimber);
                b.Cone(1.2f, 0.38f, 1.98f, 8, cloth);
                b.Underside(1.19f, 1.98f, 2.32f, 8, cloth.Shade(0.6f));
                break;
            }
            case Garden.BirdBath:
            {
                TvColor stone = TvColor.Hex(look % 2 == 0 ? "#b0aba0" : "#9e9a92");
                int n = plain ? 6 : 12;
                b.Tube(0.22f, 0.18f, 0.35f, Down, n, stone.Shade(0.9f), stone);
                b.Tube(0.09f, 0.07f, 0.62f, 0.1f, n, stone.Shade(0.95f), stone);
                b.Tube(0.1f, 0.34f, 0.1f, 0.7f, n, stone.Shade(0.88f), stone);
                b.Tube(0.3f, 0.02f, 0.006f, 0.79f, n, TvColor.Hex("#54707a"), TvColor.Hex("#5f7d86"));
                if (look >= 8) break;
                for (int i = 0; i < (plain ? 2 : 5); i++) { float a = i * 1.2566f; FlowerBush(b, r, (float)Math.Cos(a) * 0.36f, 0f, (float)Math.Sin(a) * 0.36f, 0.16f, r.Range(0.18f, 0.32f), Blooms[look % Blooms.Length], plain ? 2 : 4); }
                break;
            }
            case Garden.Compost:
            {
                // two bins of boards, one with grass and leaves in it
                foreach (float x in new[] { -0.52f, 0.52f })
                {
                    for (int i = 0; i < (plain ? 1 : 4); i++)
                    {
                        float y0 = plain ? 0f : i * 0.22f, y1 = plain ? 0.84f : y0 + 0.17f;
                        TvColor t = GGrey.Shade(r.Range(0.82f, 1.05f));
                        foreach (float s in new[] { -0.45f, 0.45f }) { b.Box(x - 0.48f, y0, s - 0.015f, x + 0.48f, y1, s + 0.015f, t); b.Box(x + s - 0.015f, y0, -0.45f, x + s + 0.015f, y1, 0.45f, t.Shade(0.93f)); }
                    }
                    foreach (float sx in new[] { -0.44f, 0.44f }) foreach (float sz in new[] { -0.44f, 0.44f }) b.Box(x + sx - 0.035f, Down, sz - 0.035f, x + sx + 0.035f, 0.9f, sz + 0.035f, GGrey.Shade(0.8f));
                    b.Box(x - 0.43f, Down, -0.43f, x + 0.43f, x < 0f ? 0.62f : 0.35f, 0.43f, x < 0f ? TvColor.Hex("#5a6136") : TvColor.Hex("#45372b"));
                }
                break;
            }
            case Garden.FirePit:
            {
                // a ring of stones with charred logs, stumps to sit on round it
                int n = plain ? 6 : 10;
                b.Tube(0.42f, 0.4f, 0.28f, Down, n, TvColor.Hex("#3a3632"), TvColor.Hex("#2b2825"));
                for (int i = 0; i < n; i++) { float a = i * 6.2832f / n; b.Blob(0.15f, 1.1f, 0.85f, 1f, (float)Math.Cos(a) * 0.46f, 0.06f, (float)Math.Sin(a) * 0.46f, 0.14f, 0, true, TvColor.Hex("#8d8982").Shade(r.Range(0.75f, 1.1f))); }
                for (int i = 0; i < (plain ? 1 : 3); i++) { float a = i * 1.05f + 0.3f, c = (float)Math.Cos(a) * 0.28f, s = (float)Math.Sin(a) * 0.28f; b.Limb(-c, 0.07f + i * 0.05f, -s, c, 0.12f + i * 0.05f, s, 0.05f, 0.045f, 5, TvColor.Hex("#3b2f27")); }
                for (int i = 0; i < 4; i++)
                {
                    float a = i * 1.5708f + 0.4f + look, c = (float)Math.Cos(a) * 1.35f, s = (float)Math.Sin(a) * 1.35f, q = r.Range(0.17f, 0.22f);
                    b.Tube(q * 1.05f, q, 0.68f, Down, plain ? 6 : 10, TvColor.Hex("#6d5a47"), TvColor.Hex("#b7966a"), 0f, 1f, c, s);
                }
                break;
            }
            case Garden.Mower:
            {
                // a robot mower by its station (from look 8 on: winter, only the station)
                b.Box(-0.3f, Down, -0.45f, 0.3f, 0.025f, 0.4f, GDark);
                b.Box(-0.2f, 0.02f, -0.45f, 0.2f, 0.34f, -0.33f, GDark.Shade(1.2f));
                if (look >= 8) break;
                TvColor body = look % 3 == 0 ? TvColor.Hex("#d9702c") : look % 3 == 1 ? TvColor.Hex("#5f6b66") : TvColor.Hex("#3d6a45");
                b.Blob(0.3f, 0.86f, 0.42f, 1.15f, 0f, 0.17f, 0.12f, 0f, plain ? 0 : 1, false, body);
                b.Box(-0.09f, 0.26f, -0.02f, 0.09f, 0.31f, 0.16f, GDark);
                if (!plain) foreach (float x in new[] { -0.24f, 0.24f }) b.Limb(x - 0.03f, 0.13f, -0.06f, x + 0.03f, 0.13f, -0.06f, 0.12f, 0.12f, 10, GDark);
                break;
            }
            default:
            {
                // a small football goal, its net as thin lines, and a ball
                foreach (float x in new[] { -1.2f, 1.2f })
                {
                    b.Limb(x, Down, 0f, x, 1.3f, 0f, 0.035f, 0.035f, 6, GWhite);
                    b.Limb(x, 1.3f, 0f, x, 0.02f, 0.75f, 0.015f, 0.015f, 4, GWhite);
                    b.Limb(x, 0.02f, 0f, x, 0.02f, 0.75f, 0.015f, 0.015f, 4, GWhite);
                }
                b.Limb(-1.2f, 1.3f, 0f, 1.2f, 1.3f, 0f, 0.035f, 0.035f, 6, GWhite);
                for (int i = 1; i < 12 && !plain; i++) b.Limb(-1.2f + i * 0.2f, 1.3f, 0f, -1.2f + i * 0.2f, 0.02f, 0.75f, 0.004f, 0.004f, 3, GWhite);
                for (int i = 1; i <= 6 && !plain; i++) { float t = i / 6f; b.Limb(-1.2f, 1.3f - 1.28f * t, 0.75f * t, 1.2f, 1.3f - 1.28f * t, 0.75f * t, 0.004f, 0.004f, 3, GWhite); }
                b.Blob(0.11f, 1f, 1f, 1f, 0.5f, 0.11f, -1.1f, 0f, 1, false, GWhite);
                break;
            }
        }
        return b.Done();
    }
}

public partial class TvWorldBuilder
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, TvShape> gardenShapes = new System.Collections.Concurrent.ConcurrentDictionary<int, TvShape>();

    // Zebra crossings, now and then, from one pavement over the street to the other (2026-12-23): worn white bars painted
    // on the asphalt, each lying as the street lies. Only paint: nobody runs into it
    void Crossings()
    {
        if (Old || input.snow || input.town == null || yardMesh == null) return;
        const float Step = 7f, Kerb = 2.15f, Half = 1.35f, Bar = 0.5f, Up = 0.022f;
        TvColor paint = TvColor.Hex("#b9b7ae");
        int i0 = (int)Math.Floor((-R + ox) / Step), i1 = (int)Math.Ceiling((R + ox) / Step), j0 = (int)Math.Floor((-R + oz) / Step), j1 = (int)Math.Ceiling((R + oz) / Step);
        // The nearest house wall facing the street
        float Wall(float x, float z, float reach, out float nx, out float nz)
        {
            float best = reach;
            nx = nz = 0f;
            foreach (HouseSeg w in streetWalls)
            {
                float ex = w.bx - w.ax, ez = w.bz - w.az, l2 = ex * ex + ez * ez;
                if (l2 < 1e-4f) continue;
                float t = Math.Max(0f, Math.Min(1f, ((x - w.ax) * ex + (z - w.az) * ez) / l2)), dx = w.ax + ex * t - x, dz = w.az + ez * t - z, d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d >= best || d < 1e-3f) continue;
                best = d; nx = dx / d; nz = dz / d;
            }
            return best;
        }
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                if (TvRandom.Hash(i * 13 + 5, j * 7 - 91) > 0.5f) continue;
                float x = (i + 0.5f) * Step - ox, z = (j + 0.5f) * Step - oz;
                if (Math.Abs(x) > R - 6f || Math.Abs(z) > R - 6f || !Street(x, z)) continue;
                if (suburbPass && !input.suburbs.Has(input.centerE + x, input.centerN + z)) continue;
                if (Wall(x, z, 8f, out float nx, out float nz) < Kerb + 1f || nx == 0f && nz == 0f) continue;
                // From kerb to kerb
                float To(float s)
                {
                    for (float d = 0.5f; d < 8f; d += 0.25f)
                    {
                        float px = x + nx * d * s, pz = z + nz * d * s;
                        if (!Street(px, pz)) return -1f;
                        if (Wall(px, pz, Kerb, out _, out _) < Kerb) return d - 0.25f;
                    }
                    return -1f;
                }
                float a = To(1f), b = To(-1f);
                if (a < 0f || b < 0f || a + b < 3.8f || a + b > 8.5f) continue;
                float ux = -nz, uz = nx;        // along the street
                bool good = TownLineDist(x, z, 1) > 7f && TownLineDist(x, z, 2) > 6f && TownLineDist(x, z, 3) > 6f && TownLineDist(x, z, 4) > 6f
                    && !InsideCanopy(x, z) && !OnSunkWay(x, z, 5f) && !NearFlag(x, z, 6f) && !NearWallLine(x, z, 5f) && FarFrom(x, z, 28f, 12);
                // (the street goes on both ways, and nothing stands on it here)
                for (float s = -7f; s <= 7f && good; s += 1f)
                    for (float q = -b; q <= a && good; q += 1f) good = Street(x + ux * s + nx * q, z + uz * s + nz * q);
                if (!good) continue;
                foreach (var p in townPlaced)
                {
                    float dx = p.x - x, dz = p.z - z, s = dx * ux + dz * uz, q = dx * nx + dz * nz;
                    if (Math.Abs(s) < Half + 0.6f && q < a + 0.5f && q > -b - 0.5f && p.kind != 9) { good = false; break; }
                }
                int bars = (int)((a + b + Bar) / (2f * Bar));
                float from = -b + (a + b - (2 * bars - 1) * Bar) / 2f;
                float HAt(float s, float q) => H(x + ux * s + nx * q, z + uz * s + nz * q);
                for (int k = 0; k < bars && good; k++)
                {
                    float q = from + (2 * k + 0.5f) * Bar;
                    good = Math.Abs(HAt(-Half, q) + HAt(Half, q) - 2f * HAt(0f, q)) < 0.05f;
                }
                if (!good) continue;
                yardTo = yardNear;
                for (int k = 0; k < bars; k++)
                {
                    float q0 = from + 2 * k * Bar, q1 = q0 + Bar;
                    for (int m = 0; m < 3; m++)
                    {
                        float s0 = -Half + m * Half * 2f / 3f, s1 = s0 + Half * 2f / 3f;
                        Face(yardTo, x + ux * s0 + nx * q0, HAt(s0, q0) + Up, z + uz * s0 + nz * q0, x + ux * s1 + nx * q0, HAt(s1, q0) + Up, z + uz * s1 + nz * q0,
                             x + ux * s1 + nx * q1, HAt(s1, q1) + Up, z + uz * s1 + nz * q1, x + ux * s0 + nx * q1, HAt(s0, q1) + Up, z + uz * s0 + nz * q1, 0f, 1f, 0f,
                             paint.Shade(0.9f + 0.1f * TvRandom.Hash(i + k * 5, j)));
                    }
                }
                yardTo = yardMesh;
                Mark(x, z, 0.1f, 12);
            }
    }

    // Flower beds along a home's walls where its garden comes right up to them: here and there, some metres long
    void HouseBeds(HouseOutline o)
    {
        if (Old || input.snow || o.row || (o.kind != TvCityShapes.Kind.Villa && o.kind != TvCityShapes.Kind.TownHouse)) return;
        const float Long = 1.5f;
        foreach (HouseSeg sg in o.rings[0])
        {
            float dx = sg.bx - sg.ax, dz = sg.bz - sg.az, len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (sg.other > 0 || len < 3.4f) continue;
            float ux = dx / len, uz = dz / len, nx = uz, nz = -ux;
            float h = TvRandom.Hash(KeyE(sg.ax) * 3 + 11, KeyN(sg.az) * 5 + 7), h2 = TvRandom.Hash(KeyE(sg.bx) + 91, KeyN(sg.bz) * 3 + 2);
            if (h > 0.6f) continue;
            // (clear of the wall's ends, where the drainpipes come down)
            int most = (int)((len - 1.1f) / Long), n = Math.Max(1, (int)(most * (0.35f + 0.65f * h2) + 0.5f)), look = (int)(TvRandom.Hash(o.look + 5, KeyE(sg.ax)) * 12f);
            float from = 0.55f + (len - 1.1f - n * Long) * (h / 0.6f);
            for (int k = 0; k < n; k++)
            {
                float u = from + (k + 0.5f) * Long, x = sg.ax + ux * u + nx * 0.07f, z = sg.az + uz * u + nz * 0.07f;
                float low = float.MaxValue, high = float.MinValue;
                bool ground = true;
                for (int q = 0; q < 6 && ground; q++)
                {
                    float px = x + ux * (q % 3 - 1) * 0.75f + nx * (q < 3 ? 0.25f : 0.9f), pz = z + uz * (q % 3 - 1) * 0.75f + nz * (q < 3 ? 0.25f : 0.9f), y = H(px, pz);
                    int cell = Base(CellAt(px, pz));
                    ground = q < 3 ? cell == WorldCell.Plot || cell == WorldCell.Building : cell == WorldCell.Plot;
                    low = Math.Min(low, y); high = Math.Max(high, y);
                }
                if (!ground || high - low > 0.15f || OnPatio(x + nx * 0.4f, z + nz * 0.4f, 0.5f) || OnPathLine(x + nx * 0.4f, z + nz * 0.4f, 0.5f) || NearFlag(x, z, 3f) || TownLineDist(x, z, 1) < 3f || StairDist(x, z) < 1.5f) continue;
                int key = 4096 + look * 4 + (KeyE(x) + KeyN(z) + k & 3);
                TvShape shape = gardenShapes.GetOrAdd(key, k2 => TvCityShapes.HouseBed(k2 * 31 + 7, (k2 - 4096) / 4));
                // (it comes out along +z: turned so that this is away from the wall)
                TownThing(shape, x, low * 0.7f + high * 0.3f, z, 1f, 1f, 1f, (float)Math.Atan2(nx, nz));
                Mark(x + nx * 0.4f, z + nz * 0.4f, 0.8f, 9);
            }
        }
    }

    static TvShape GardenShape(TvCityShapes.Garden kind, int look) =>
        gardenShapes.GetOrAdd((int)kind * 16 + look, k => TvCityShapes.GardenThing(k * 37 + 5, (TvCityShapes.Garden)(k / 16), k % 16));

    // The things on the lawns: each garden's own (TvPlots), and in gardens nobody has worked out (a forest map, an old map)
    // as before. Spots on a lattice of whole map metres, so each is the same in every piece that sees it;
    // only well inside a garden, clear of its edge, its house, the trees and the paths
    void GardenThings()
    {
        if (input.town == null) return;
        TvPlots plots = Plots;
        if (plots != null)
            foreach (TvPlots.Item item in plots.items)
            {
                float x = (float)(item.e - input.centerE), z = (float)(item.n - input.centerN);
                if (x > R) break;       // (they lie in order of e)
                if (!Inside(x, z, 0f)) continue;
                TvCityShapes.Garden kind = item.kind;
                int look = item.look;
                if (input.snow)
                {
                    // (no washing or vegetables, nothing in bloom, no fruit, a dry fountain)
                    if (kind == TvCityShapes.Garden.Washing || kind == TvCityShapes.Garden.Beds || kind == TvCityShapes.Garden.Sandpit || kind == TvCityShapes.Garden.RoundBed) continue;
                    if (kind >= TvCityShapes.Garden.Apple) look += 8;
                }
                float room = TvCityShapes.GardenRoom(kind), low = float.MaxValue, high = float.MinValue;
                if (kind == TvCityShapes.Garden.Thujas || kind == TvCityShapes.Garden.Berries)
                {
                    // A row of plants, each on its own ground
                    if (OnPathLine(x, z, room) || NearWallLine(x, z, room) || TownKeepOut(x, z, room) || !Free(x, z, room + 0.2f)) continue;
                    float ca = (float)Math.Cos(item.yaw), sa = (float)Math.Sin(item.yaw), each = kind == TvCityShapes.Garden.Thujas ? 0.8f : 1f;
                    int many = kind == TvCityShapes.Garden.Thujas ? 4 : 3;
                    for (int k = 0; k < many; k++)
                    {
                        float off = (k - (many - 1) / 2f) * each, px = x + ca * off, pz = z + sa * off;
                        YardThing(kind == TvCityShapes.Garden.Thujas ? 5 : 1, item.look + k * (kind == TvCityShapes.Garden.Thujas ? 1 : 4), px, H(px, pz), pz, kind == TvCityShapes.Garden.Thujas ? 1f + 0.12f * (k * 5 % 3) : 1.1f, k * 1.7f);
                    }
                    Mark(x, z, room, 9);
                    continue;
                }
                for (int k = 0; k < 8; k++)
                {
                    float a = k * 0.785398f, y = H(x + (float)Math.Cos(a) * room * 0.8f, z + (float)Math.Sin(a) * room * 0.8f);
                    low = Math.Min(low, y); high = Math.Max(high, y);
                }
                bool tree = kind == TvCityShapes.Garden.Apple || kind == TvCityShapes.Garden.Orange || kind == TvCityShapes.Garden.Lilac || kind == TvCityShapes.Garden.Maple;
                if (high - low > (tree ? 1.2f : 0.5f)) continue;
                if (OnPathLine(x, z, room) || NearFlag(x, z, 4f) || NearWallLine(x, z, room) || TownKeepOut(x, z, tree ? 1.2f : room) || !Free(x, z, room + 0.2f)) continue;
                TownThing(GardenShape(kind, look), x, (tree ? H(x, z) : (H(x, z) + low) / 2f) + 0.01f, z, 1f, 1f, 1f, item.yaw);
                Mark(x, z, room, 9);
            }
        if (input.town.style == TvCityShapes.Style.OldStone) return;
        const float Step = 6f;
        int i0 = (int)Math.Floor((-R + ox) / Step), i1 = (int)Math.Ceiling((R + ox) / Step), j0 = (int)Math.Floor((-R + oz) / Step), j1 = (int)Math.Ceiling((R + oz) / Step);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float h = TvRandom.Hash(i * 5 + 301, j * 3 - 77), h2 = TvRandom.Hash(i * 3 - 19, j * 7 + 41), h3 = TvRandom.Hash(i + 577, j - 211), h4 = TvRandom.Hash(i * 11 + 3, j * 13 + 8);
                if (h > 0.34f) continue;
                float x = (i + 0.2f + 0.6f * h2) * Step - ox, z = (j + 0.2f + 0.6f * h4) * Step - oz;
                if (!Inside(x, z, 0f) || Base(CellAt(x, z)) != WorldCell.Plot) continue;
                if (plots != null && plots.At(input.centerE + x, input.centerN + z) != null) continue;
                if (suburbPass && !input.suburbs.Has(input.centerE + x, input.centerN + z)) continue;
                // (counted out over the lattice so that neighbours differ, no two flag poles or playhouses side by side)
                const int Kinds = TvCityShapes.GardenKinds;
                int turn = (int)(TvRandom.Hash((int)Math.Floor(i / 8f) * 7 + 5, (int)Math.Floor(j / 8f) * 11 - 3) * Kinds);
                var kind = (TvCityShapes.Garden)((((i + 5 * j + turn) % Kinds) + Kinds) % Kinds);
                // (tables are the commonest; no washing out in the snow)
                if (kind == TvCityShapes.Garden.Playhouse) kind = TvCityShapes.Garden.Bench;     // (houses are on the map)
                if (h3 < 0.12f) kind = TvCityShapes.Garden.Table;
                if (input.snow && (kind == TvCityShapes.Garden.Washing || kind == TvCityShapes.Garden.Beds || kind == TvCityShapes.Garden.Sandpit)) kind = TvCityShapes.Garden.Wood;
                float room = TvCityShapes.GardenRoom(kind), low = float.MaxValue, high = float.MinValue;
                bool clearOf = true, house = false;
                for (int k = 0; k < 16 && clearOf; k++)
                {
                    float a = k * 0.392699f, d = k % 2 == 0 ? room : room + 0.9f, px = x + (float)Math.Cos(a) * d, pz = z + (float)Math.Sin(a) * d;
                    clearOf = Base(CellAt(px, pz)) == WorldCell.Plot;
                    if (k % 2 != 0) continue;
                    float y = H(px, pz);
                    low = Math.Min(low, y); high = Math.Max(high, y);
                }
                // (someone lives here: a house within some metres, not a field of allotments)
                for (int k = 0; k < 24 && clearOf && !house; k++)
                {
                    float a = k * 0.785398f, d = 5f + k / 8 * 4f;
                    house = Base(CellAt(x + (float)Math.Cos(a) * d, z + (float)Math.Sin(a) * d)) == WorldCell.Building;
                }
                if (!clearOf || !house || high - low > 0.45f) continue;
                if (ClearAt(x, z) < room + 0.4f || OnPathLine(x, z, room) || NearFlag(x, z, 4f) || NearWallLine(x, z, room) || TownKeepOut(x, z, room) || !Free(x, z, room + 0.4f)) continue;
                TvShape shape = GardenShape(kind, (int)(TvRandom.Hash(i + 71, j * 3 + 5) * 8f));
                TownThing(shape, x, (H(x, z) + low) / 2f + 0.01f, z, 1f, 1f, 1f, h2 * 6.283f);
                // (a forest map's gardens may be run through)
                if (suburbPass) world.solids.Add(new TvSolid { x = x, z = z, r = kind == TvCityShapes.Garden.Flag ? 0.15f : room * 0.7f });
                Mark(x, z, room, 9);
            }
    }
}
