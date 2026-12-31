using System;
using System.Collections.Generic;

// The map's high tower (ISOM 524, a ring with a cross in it) as a radio and TV mast: a lattice of steel some 40 m high in red and
// white, with aerials at the top (2026-12-31, Anders: "så det inte ser ut som ett jakttorn, utan mer som en riktig mast", to be seen
// from far off). The small tower (525) is still the hunting stand it was.
// In the run-yourself world every mast of the map is drawn on its own (RunWorldMasts), also far beyond the view distance; at a TV
// control it is part of the piece. Plain C# (no Unity): the offline pictures use the same shapes and the same sums.
public static class TvMast
{
    public const float Steel = 40f;             // metres of lattice; the aerial on top reaches Height
    public const float Height = 44.5f;
    public const float Solid = 1.3f;            // what a runner goes round (the control's flag stands just outside, within reach)
    const float Foot = 1.0f, Top = 0.42f;       // half its width at the ground and at the top
    const float Panel = 2f;                     // metres between the level bars
    const int Bands = 7;                        // red at the bottom and at the top

    // Whole; plainer, with fewer and thicker bars; and one filled post, for where a bar is much thinner than a dot
    public const int Levels = 3;
    const float WholeTo = 80f, PlainerTo = 260f;

    static readonly TvColor Red = TvColor.Hex("#c23a2c"), White = TvColor.Hex("#e9e7e0"), Zinc = TvColor.Hex("#8d9499"), Aerial = TvColor.Hex("#dfe2e2"),
        Dark = TvColor.Hex("#3a4044"), Concrete = TvColor.Hex("#a3a099");
    static readonly TvShape[] shapes = new TvShape[Levels];

    public static TvShape Shape(int level)
    {
        lock (shapes) return shapes[level] ??= Make(level);
    }

    // How it is turned: its own way at every place
    public static float Yaw(double e, double n) => TvRandom.Hash((int)Math.Floor(e), (int)Math.Floor(n)) * 1.5708f;

    static float Half(float y) => Foot + (Top - Foot) * Math.Max(0f, Math.Min(1f, y / Steel));
    static TvColor Paint(float y) => ((int)Math.Max(0f, Math.Min(Bands - 1, y / Steel * Bands)) & 1) == 0 ? Red : White;

    static TvShape Make(int level)
    {
        var b = new TvShapeBuilder(new TvRandom(524));
        float[] cx = { -1f, 1f, 1f, -1f }, cz = { -1f, -1f, 1f, 1f };
        void Bar(float ax, float ay, float az, float bx, float by, float bz, float w, TvColor c)
            => b.Limb(ax, ay, az, bx, by, bz, w * 0.5f, w * 0.5f, level == 0 ? 5 : 4, c);
        // The bands do not end where a panel does: the legs change colour there, the bars go by their middle
        const float Band = Steel / Bands;
        if (level == 2)
        {
            for (int i = 0; i < Bands; i++)
            {
                float y0 = i * Band, y1 = y0 + Band;
                b.Tube(Half(y0) * 1.05f, Half(y1) * 1.05f, Band + (i == 0 ? 1.2f : 0f), i == 0 ? -1.2f : y0, 4, Paint(y0 + 0.1f));
            }
            b.Tube(0.75f, 0.75f, 2.2f, 34.6f, 6, Aerial);
            b.Tube(0.16f, 0.1f, Height - Steel, Steel, 4, Red);
        }
        else
        {
            float leg = level == 0 ? 0.13f : 0.26f, bar = level == 0 ? 0.055f : 0.15f, step = level == 0 ? Panel : Panel * 2f;
            for (int k = 0; k < 4; k++)
            {
                int m = (k + 1) % 4;
                for (int i = 0; i < Bands; i++)
                {
                    float y0 = i == 0 ? -1.2f : i * Band, y1 = (i + 1) * Band, h0 = Half(y0), h1 = Half(y1);
                    Bar(cx[k] * h0, y0, cz[k] * h0, cx[k] * h1, y1, cz[k] * h1, leg, Paint(y1 - 0.1f));
                }
                // The side from this leg to the next: a level bar at each panel and a cross in it
                for (float y = 0f; y < Steel - 0.1f; y += step)
                {
                    float h0 = Half(y), h1 = Half(y + step);
                    TvColor c = Paint(y + step * 0.5f);
                    Bar(cx[k] * h0, y, cz[k] * h0, cx[m] * h1, y + step, cz[m] * h1, bar, c);
                    Bar(cx[m] * h0, y, cz[m] * h0, cx[k] * h1, y + step, cz[k] * h1, bar, c);
                    Bar(cx[k] * h1, y + step, cz[k] * h1, cx[m] * h1, y + step, cz[m] * h1, bar, Paint(y + step - 0.1f));
                }
                if (level == 0) b.Box(cx[k] * Foot - 0.28f, -1.2f, cz[k] * Foot - 0.28f, cx[k] * Foot + 0.28f, 0.16f, cz[k] * Foot + 0.28f, Concrete);
            }
            if (level == 0)
            {
                // The ladder up its middle with the cables beside it, and the box they come from
                foreach (float x in new[] { -0.2f, 0.2f }) Bar(x, 0f, 0f, x, Steel, 0f, 0.045f, Zinc);
                for (float y = 0.4f; y < Steel; y += 0.4f) b.Box(-0.2f, y - 0.012f, -0.012f, 0.2f, y + 0.012f, 0.012f, Zinc);
                b.Box(-0.09f, 0.4f, 0.1f, 0.09f, 34f, 0.15f, Dark);
                b.Box(-0.42f, -0.4f, 0.14f, 0.42f, 1.5f, 0.6f, Zinc);
                b.Box(-0.45f, 1.5f, 0.11f, 0.45f, 1.56f, 0.63f, Dark);
            }
            // Mobile aerials, three to a ring, in two rings
            foreach (float y in new[] { 34.6f, 31f })
                for (int k = 0; k < 3; k++)
                {
                    float a = 0.4f + k * 2.0944f, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), r = 0.95f, w = 0.17f, d = 0.08f;
                    Bar(0f, y + 0.4f, 0f, ca * r, y + 0.4f, sa * r, 0.07f, Zinc);
                    Bar(0f, y + 1.8f, 0f, ca * r, y + 1.8f, sa * r, 0.07f, Zinc);
                    TvCityShapes.Beam(b, ca * (r + d), y, sa * (r + d), ca * (r + d), y + 2.2f, sa * (r + d), w * 2f, d * 3f, Aerial);
                }
            // Two radio link drums on its side
            Drum(b, 0.9f, 27.4f, 0.62f, level);
            Drum(b, 3.6f, 24.6f, 0.45f, level);
            // The aerial on top: a pole with short rods across
            b.Tube(0.09f, 0.05f, Height - Steel, Steel, level == 0 ? 8 : 5, White);
            for (int i = 0; i < 4; i++)
            {
                float y = Steel + 1f + i * 0.85f;
                Bar(-0.6f, y, 0f, 0.6f, y, 0f, 0.05f, Zinc);
                Bar(0f, y, -0.6f, 0f, y, 0.6f, 0.05f, Zinc);
            }
        }
        // The warning lights, at the top and half way up: they shine at night (TvNight.cginc knows a lamp's glass by its colour; the
        // masts' own material makes them red)
        float glass = level == 0 ? 0.16f : level == 1 ? 0.24f : 0.5f;
        b.Tube(glass, glass * 0.7f, glass * 2f, Height, 8, TvLamps.Glow);
        for (int k = 0; k < 4; k++)
        {
            float h = Half(Steel * 0.5f) + glass;
            b.Tube(glass, glass * 0.7f, glass * 2f, Steel * 0.5f, 6, TvLamps.Glow, null, 0f, 1f, cx[k] * h, cz[k] * h);
        }
        return FromTheTop(b.Done());
    }

    static void Drum(TvShapeBuilder b, float a, float y, float r, int level)
    {
        float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), h = Half(y);
        b.Limb(0f, y, 0f, ca * (h + 0.3f), y, sa * (h + 0.3f), 0.05f, 0.05f, 5, Zinc);
        b.Limb(ca * (h + 0.3f), y, sa * (h + 0.3f), ca * (h + 0.7f), y, sa * (h + 0.7f), r, r, level == 0 ? 16 : 8, Aerial);
        // (its two ends: very flat cones)
        b.Limb(ca * (h + 0.7f), y, sa * (h + 0.7f), ca * (h + 0.76f), y, sa * (h + 0.76f), r, 0.01f, level == 0 ? 16 : 8, White);
        b.Limb(ca * (h + 0.3f), y, sa * (h + 0.3f), ca * (h + 0.24f), y, sa * (h + 0.24f), r, 0.01f, level == 0 ? 16 : 8, Zinc);
    }

    // The highest triangles first, so that only the top of it can be drawn (Cut)
    static TvShape FromTheTop(TvShape s)
    {
        int n = s.triangles.Length / 3;
        var high = new float[n];
        var order = new int[n];
        for (int i = 0; i < n; i++)
        {
            order[i] = i;
            high[i] = -Highest(s, i);
        }
        Array.Sort(high, order);
        var t = new int[n * 3];
        for (int i = 0; i < n; i++) Array.Copy(s.triangles, order[i] * 3, t, i * 3, 3);
        s.triangles = t;
        return s;
    }

    static float Highest(TvShape s, int triangle)
    {
        float y = float.MinValue;
        for (int i = 0; i < 3; i++) y = Math.Max(y, s.positions[s.triangles[triangle * 3 + i] * 3 + 1]);
        return y;
    }

    // How many of its indices to draw when nothing of it below this height is to be seen (what a triangle still has below it is in
    // the haze: Drowned)
    public static int Cut(TvShape s, float from)
    {
        int a = 0, b = s.triangles.Length / 3;
        while (a < b)
        {
            int m = (a + b) / 2;
            if (Highest(s, m) > from) a = m + 1; else b = m;
        }
        return a * 3;
    }

    // ---- Floodlights ----
    // Three high towers or more in a row or a ring, each at most Apart from the next, are not masts but the lights round a sports ground
    // (Öjersjö has four along each side of its pitch, all drawn with this symbol). ce, cn: the middle of them, where they point.
    const float Apart = 75f;
    public const float LightHeight = 18f;

    public static bool Floodlight(MapImport.WorldLayer layer, double e, double n, out float ce, out float cn)
    {
        var left = new List<MapImport.WorldPoint>();
        foreach (MapImport.WorldPoint p in layer.points) if (p.kind == MapImport.WorldPointKind.Tower) left.Add(p);
        var group = new List<(double e, double n)> { (e, n) };
        left.RemoveAll(p => Math.Abs(p.e - e) < 0.25 && Math.Abs(p.n - n) < 0.25);
        ce = cn = 0f;
        double se = 0.0, sn = 0.0;
        for (int i = 0; i < group.Count; i++)
        {
            (double ge, double gn) = group[i];
            se += ge;
            sn += gn;
            for (int k = left.Count - 1; k >= 0; k--)
            {
                double de = left[k].e - ge, dn = left[k].n - gn;
                if (de * de + dn * dn > Apart * Apart) continue;
                group.Add((left[k].e, left[k].n));
                left.RemoveAt(k);
            }
        }
        ce = (float)(se / group.Count);
        cn = (float)(sn / group.Count);
        return group.Count >= 3;
    }

    static TvShape light;

    // It stands at 0, 0 and shines along z
    public static TvShape LightShape()
    {
        lock (shapes)
        {
            if (light != null) return light;
            var b = new TvShapeBuilder(new TvRandom(18));
            b.Box(-0.4f, -0.8f, -0.4f, 0.4f, 0.12f, 0.4f, Concrete);
            b.Tube(0.17f, 0.09f, LightHeight, 0f, 8, Zinc);
            for (int row = 0; row < 2; row++)
            {
                float y = LightHeight - 0.25f - row * 0.85f;
                b.Box(-1.35f, y - 0.05f, -0.05f, 1.35f, y + 0.05f, 0.05f, Zinc);
                for (int i = 0; i < 4; i++)
                {
                    float x = -1.05f + i * 0.7f;
                    // (tilted down towards the pitch)
                    TvCityShapes.Beam(b, x, y + 0.02f, 0.06f, x, y - 0.12f, 0.3f, 0.5f, 0.5f, Dark);
                    TvCityShapes.Beam(b, x, y - 0.12f, 0.3f, x, y - 0.13f, 0.32f, 0.44f, 0.44f, Aerial);
                }
            }
            return light = b.Done();
        }
    }

    // ---- How it is drawn from where the runner is ----

    public struct Seen
    {
        public bool shown;
        public int level;
        public float near;      // drawn this much nearer to the eye and this much smaller: the same in the picture, but within what the camera draws
        public float wide;      // made wider, so that it is never thinner than a couple of dots
        public float from;      // the height it is seen from: hills and trees out where nothing else is drawn any more stand in front of the rest
    }

    public const float Farthest = 3000f;

    // known: Seen.from as it was a moment ago, not to work it out in every frame.
    // eyeE, eyeN, eyeY: the eyes (heights as the map's own), view: how far the world is drawn, zoom: how much closer a zoomed in view looks
    public static Seen Look(MapImport.WorldLayer layer, TvHeights heights, double e, double n, float foot, double eyeE, double eyeN, float eyeY, float view, float zoom, float known = float.NaN)
    {
        double de = e - eyeE, dn = n - eyeN;
        float d = (float)Math.Sqrt(de * de + dn * dn), seen = d / Math.Max(1f, zoom), edge = view * 0.95f;
        var s = new Seen { near = 1f, wide = Math.Max(1f, seen / 450f), level = seen < WholeTo ? 0 : seen < PlainerTo ? 1 : 2 };
        if (d > Farthest) return s;
        s.shown = true;
        if (d <= edge) return s;
        s.near = edge / d;
        if (!float.IsNaN(known))
        {
            s.from = known;
            s.shown = known < Height;
            return s;
        }
        float steepest = float.MinValue;
        for (float m = edge; m < d - 20f; m += 20f)
        {
            double pe = eyeE + de * m / d, pn = eyeN + dn * m / d;
            steepest = Math.Max(steepest, ((heights != null ? heights.At(pe, pn) : 0f) + Cover(layer, pe, pn) - eyeY) / m);
        }
        s.from = steepest > float.MinValue ? eyeY + steepest * d - foot : 0f;
        s.shown = s.from < Height;
        return s;
    }

    // About how high what grows or stands there reaches
    static float Cover(MapImport.WorldLayer layer, double e, double n)
    {
        switch (layer.At(e, n) & MapImport.WorldCell.BaseMask)
        {
            case MapImport.WorldCell.Forest: return 15f;
            case MapImport.WorldCell.LightGreen: case MapImport.WorldCell.Green: case MapImport.WorldCell.DarkGreen: case MapImport.WorldCell.Impassable: return 10f;
            case MapImport.WorldCell.Building: return 8f;
            default: return 0f;
        }
    }

    // The haze starts and ends here for a mast this far off, much further out than for the rest: it is to be seen from far away.
    // (worked out for where it is drawn: Seen.near)
    public static void Haze(float view, float near, out float start, out float end)
    {
        start = Math.Max(150f, view * 0.5f) * near;
        end = Math.Max(2400f, view * 2f) * near;
    }

    // The ground out there is not drawn, only haze: the lowest that is seen of a mast beyond the view comes softly up out of it. How many
    // of its own metres the haze reaches above what is seen of it (more than a few, and it hung in the air over a level field)
    public static float Drowned(float near) => near < 1f ? 0.05f + 4f * Math.Min(1f, (1f - near) / 0.3f) : 0f;
}
