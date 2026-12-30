using System;
using System.Collections.Generic;

// The street things of a town up close (2026-12-23, Anders: finer things in the town, but lighter to draw): parked cars
// with a rounded body, lamps, benches, bins, flower tubs, bicycles and café tables. The light runs softly over bent
// surfaces and breaks at the edges (Smooth), so few triangles look round; windows have the glass picture of the atlas,
// and flowers grow among leaves drawn as pictures. Each has a simpler shape for far off (TvShape.far, RunThings).

public partial class TvShapeBuilder
{
    // Four-cornered faces (four numbers each into v, x y z a corner; the last two the same: a triangle) with soft light
    // over the edges that bend less than about 45 degrees. Faces look away from (cx, cy, cz). color: each face's own;
    // corner: how light each corner is (dirt low down), or null.
    public void Smooth(List<float> v, List<int> faces, List<TvColor> color, float cx, float cy, float cz, Func<float, float> shade = null, float crease = 0.7f)
    {
        int count = faces.Count / 4;
        var fn = new float[count * 3];
        var at = new Dictionary<int, List<int>>();
        for (int f = 0; f < count; f++)
        {
            int a = faces[f * 4] * 3, b = faces[f * 4 + 1] * 3, q = faces[f * 4 + 2] * 3, d = faces[f * 4 + 3] * 3;
            // The normal from the two diagonals (also right for a face that is a little twisted)
            float ux = v[q] - v[a], uy = v[q + 1] - v[a + 1], uz = v[q + 2] - v[a + 2];
            float wx = v[d] - v[b], wy = v[d + 1] - v[b + 1], wz = v[d + 2] - v[b + 2];
            float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
            float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (l < 1e-9f) continue;
            float mx = (v[a] + v[b] + v[q] + v[d]) / 4f - cx, my = (v[a + 1] + v[b + 1] + v[q + 1] + v[d + 1]) / 4f - cy, mz = (v[a + 2] + v[b + 2] + v[q + 2] + v[d + 2]) / 4f - cz;
            if (nx * mx + ny * my + nz * mz < 0f)
            {
                l = -l;
                (faces[f * 4 + 1], faces[f * 4 + 3]) = (faces[f * 4 + 3], faces[f * 4 + 1]);
                if (faces[f * 4 + 1] == faces[f * 4 + 2]) (faces[f * 4], faces[f * 4 + 1], faces[f * 4 + 2], faces[f * 4 + 3]) = (faces[f * 4 + 3], faces[f * 4], faces[f * 4 + 1], faces[f * 4 + 1]);
            }
            fn[f * 3] = nx / l; fn[f * 3 + 1] = ny / l; fn[f * 3 + 2] = nz / l;
            for (int k = 0; k < 4; k++)
            {
                int c = faces[f * 4 + k];
                if (!at.TryGetValue(c, out var list)) at[c] = list = new List<int>();
                if (!list.Contains(f)) list.Add(f);
            }
        }
        var made = new Dictionary<(int, int, int), int>();
        var corner = new int[4];
        for (int f = 0; f < count; f++)
        {
            float nx = fn[f * 3], ny = fn[f * 3 + 1], nz = fn[f * 3 + 2];
            if (nx == 0f && ny == 0f && nz == 0f) continue;
            TvColor col = color[f];
            for (int k = 0; k < 4; k++)
            {
                int c = faces[f * 4 + k];
                float sx = 0f, sy = 0f, sz = 0f;
                int group = 0;
                List<int> round = at[c];
                for (int j = 0; j < round.Count; j++)
                {
                    int o = round[j] * 3;
                    if (fn[o] * nx + fn[o + 1] * ny + fn[o + 2] * nz < crease) continue;
                    sx += fn[o]; sy += fn[o + 1]; sz += fn[o + 2];
                    group |= 1 << (j & 31);
                }
                var key = (c, group, col.r << 16 | col.g << 8 | col.b);
                if (!made.TryGetValue(key, out corner[k]))
                {
                    float l = (float)Math.Sqrt(sx * sx + sy * sy + sz * sz);
                    float y = v[c * 3 + 1];
                    corner[k] = made[key] = V(v[c * 3], y, v[c * 3 + 2], sx / l, sy / l, sz / l, shade != null ? col.Shade(shade(y)) : col);
                }
            }
            t.Add(corner[0]); t.Add(corner[1]); t.Add(corner[2]);
            if (corner[3] != corner[2]) { t.Add(corner[0]); t.Add(corner[2]); t.Add(corner[3]); }
        }
    }

    int Corners => p.Count / 3;

    // The corners from `first` on lit as if they faced the sky: thin cloth seen from below, with the light through it
    void LitThrough(int first)
    {
        for (int i = first * 3; i < n.Count; i += 3) { n[i] *= -0.4f; n[i + 1] = 0.92f; n[i + 2] *= -0.4f; }
    }

    // A parasol's underside, n panels from the edge up to the pole
    public void Underside(float r, float edge, float top, int panels, TvColor color)
    {
        int first = Corners;
        for (int i = 0; i < panels; i++)
        {
            double a0 = i * 6.2831853 / panels, a1 = (i + 1) * 6.2831853 / panels;
            Triangle((float)Math.Cos(a0) * r, edge, (float)Math.Sin(a0) * r, (float)Math.Cos(a1) * r, edge, (float)Math.Sin(a1) * r, 0f, top, 0f, 0f, 5f, 0f, color);
        }
        LitThrough(first);
    }

    // Another shape put in at a height, s times its size, all of it in one colour (a figure cast in bronze) or its own
    public void Put(TvShape shape, float x, float y, float z, float s, TvColor? color = null)
    {
        int first = p.Count / 3;
        for (int i = 0; i < shape.positions.Length; i += 3)
            V(x + shape.positions[i] * s, y + shape.positions[i + 1] * s, z + shape.positions[i + 2] * s, shape.normals[i], shape.normals[i + 1], shape.normals[i + 2],
              color ?? new TvColor(shape.colors[i], shape.colors[i + 1], shape.colors[i + 2]));
        foreach (int k in shape.triangles) t.Add(first + k);
    }

    // A flat four-cornered face with one of the atlas' pictures over it, seen from (nx, ny, nz)'s side. p: its corners
    // in order round it, the first two at the bottom.
    public void Picture(float[] p4, float nx, float ny, float nz, int tile, TvColor low, TvColor high, float u0 = 0f, float u1 = 1f, float v0 = 0f, float v1 = 1f)
    {
        int a = VT(p4[0], p4[1], p4[2], nx, ny, nz, low, u0, v0, tile), b = VT(p4[3], p4[4], p4[5], nx, ny, nz, low, u1, v0, tile),
            q = VT(p4[6], p4[7], p4[8], nx, ny, nz, high, u1, v1, tile), d = VT(p4[9], p4[10], p4[11], nx, ny, nz, high, u0, v1, tile);
        float ux = p4[3] - p4[0], uy = p4[4] - p4[1], uz = p4[5] - p4[2], wx = p4[6] - p4[0], wy = p4[7] - p4[1], wz = p4[8] - p4[2];
        bool right = (uy * wz - uz * wy) * nx + (uz * wx - ux * wz) * ny + (ux * wy - uy * wx) * nz > 0f;
        t.Add(a); t.Add(right ? b : q); t.Add(right ? q : b);
        t.Add(a); t.Add(right ? q : d); t.Add(right ? d : q);
    }
}

public static partial class TvCityShapes
{
    // A flat face (corners in order) in one colour, or a shade between low and high, looking away from (cx, cy, cz)
    static void Flat(TvShapeBuilder b, float[] q, float cx, float cy, float cz, TvColor color)
    {
        var col = new List<TvColor> { color };
        b.Smooth(new List<float>(q), new List<int> { 0, 1, 2, 3 }, col, cx, cy, cz);
    }

    // A window or a windscreen in its frame: the four corners (bottom two first), the frame's width as shares of it
    static void Framed(TvShapeBuilder b, float[] q, float frameU, float frameLow, float frameTop, TvColor frame, bool far)
    {
        float ax = q[3] - q[0], ay = q[4] - q[1], az = q[5] - q[2], bx = q[9] - q[0], by = q[10] - q[1], bz = q[11] - q[2];
        float nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx, l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
        nx /= l; ny /= l; nz /= l;
        float cx = (q[0] + q[3] + q[6] + q[9]) / 4f, cy = (q[1] + q[4] + q[7] + q[10]) / 4f, cz = (q[2] + q[5] + q[8] + q[11]) / 4f;
        if (nx * cx + ny * (cy - 1f) + nz * cz < 0f) { nx = -nx; ny = -ny; nz = -nz; }
        float[] At(float u, float v)
        {
            var o = new float[3];
            for (int i = 0; i < 3; i++) o[i] = (q[i] * (1f - u) + q[3 + i] * u) * (1f - v) + (q[9 + i] * (1f - u) + q[6 + i] * u) * v;
            return o;
        }
        float[] g0 = At(frameU, frameLow), g1 = At(1f - frameU, frameLow), g2 = At(1f - frameU, 1f - frameTop), g3 = At(frameU, 1f - frameTop);
        // The glass: a dark inside and the sky in its upper part
        var glass = new float[12];
        for (int i = 0; i < 3; i++) { glass[i] = g0[i]; glass[3 + i] = g1[i]; glass[6 + i] = g2[i]; glass[9 + i] = g3[i]; }
        if (far)
        {
            b.Picture(q, nx, ny, nz, TvAtlas.Glass, new TvColor(120, 124, 128), new TvColor(150, 155, 160), 0.2f, 0.95f, 0.05f, 0.75f);
            return;
        }
        b.Picture(glass, nx, ny, nz, TvAtlas.Glass, new TvColor(120, 124, 128), new TvColor(170, 175, 180), 0.2f, 0.95f, 0.05f, 0.85f);
        var v = new List<float>();
        for (int i = 0; i < 12; i++) v.Add(q[i]);
        v.AddRange(g0); v.AddRange(g1); v.AddRange(g2); v.AddRange(g3);
        b.Smooth(v, new List<int> { 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7 }, new List<TvColor> { frame, frame, frame, frame },
                 cx - nx, cy - ny, cz - nz);
    }

    // ---- A parked car ----

    // What stands in a Swedish street: mostly white, grey, black and dark blue, now and then a red or a green one
    static readonly TvColor[] Paints =
    {
        TvColor.Hex("#dcdcd8"), TvColor.Hex("#5a5f64"), TvColor.Hex("#1f2225"), TvColor.Hex("#9a9fa2"), TvColor.Hex("#2c3747"), TvColor.Hex("#7e302c"),
        TvColor.Hex("#c9cbc9"), TvColor.Hex("#3b4046"), TvColor.Hex("#45564c"), TvColor.Hex("#6b88a0"), TvColor.Hex("#2b2e33"), TvColor.Hex("#b7a98c")
    };

    // Along x, its front at +x, about 4.3 m long and 1.76 m wide
    public static TvShape Car(TvRandom random, int look)
    {
        TvShape shape = CarShape(random, look, false);
        shape.far = CarShape(random, look, true);
        return shape;
    }

    static TvShape CarShape(TvRandom random, int look, bool far)
    {
        var b = new TvShapeBuilder(random);
        TvColor paint = Paints[look % Paints.Length], plastic = TvColor.Hex("#26282a"), lamp = TvColor.Hex("#dfe3e4"), rear = TvColor.Hex("#8f1f1c");
        int body = look % 7;                                // 0, 3: a small car, 1, 4: an estate, 2, 6: a saloon, 5: a van
        bool van = body == 5, estate = body == 1 || body == 4, saloon = body == 2 || body == 6;
        float l = van ? 2.4f : saloon || estate ? 2.25f : 2.0f, w = 0.88f, high = van ? 1.95f : estate ? 1.5f : 1.45f;
        float belt = van ? 1.05f : 0.93f, hood = van ? 1.02f : 0.9f;
        // The body: a ring of corners at each of these places along it (x, half width, underside, shoulder, top)
        float[][] st =
        {
            new[] { -l, 0.70f, 0.40f, 0.76f, belt - 0.12f }, new[] { -l + 0.12f, 0.82f, 0.28f, belt - 0.08f, belt - 0.02f },
            new[] { -l + 0.6f, w, 0.26f, belt - 0.03f, belt + 0.02f }, new[] { l - 1.35f, w, 0.26f, belt - 0.05f, belt + 0.01f },
            new[] { l - 0.55f, 0.86f, 0.26f, hood - 0.09f, hood - 0.03f }, new[] { l - 0.14f, 0.78f, 0.28f, hood - 0.2f, hood - 0.13f },
            new[] { l, 0.62f, 0.36f, hood - 0.27f, hood - 0.23f }
        };
        if (far) st = new[] { st[0], st[2], st[4], st[6] };
        const int R = 10;
        var v = new List<float>();
        foreach (float[] s in st)
        {
            float mid = 0.45f * s[2] + 0.55f * s[3];
            foreach (float side in new[] { -1f, 1f })
                for (int k = 0; k < 5; k++)
                {
                    int i = side < 0f ? k : 4 - k;
                    v.Add(s[0]);
                    v.Add(i == 0 ? s[2] : i == 1 ? s[2] + 0.1f : i == 2 ? mid : i == 3 ? s[3] : s[4]);
                    v.Add(side * s[1] * (i == 0 ? 0.9f : i == 1 ? 0.99f : i == 2 ? 1f : i == 3 ? 0.95f : 0.72f));
                }
        }
        var faces = new List<int>();
        var col = new List<TvColor>();
        int last = st.Length - 1;
        for (int s = 0; s < last; s++)
            for (int k = 0; k < R - 1; k++)
            {
                faces.Add(s * R + k); faces.Add(s * R + k + 1); faces.Add((s + 1) * R + k + 1); faces.Add((s + 1) * R + k);
                bool lamps = k == 2 || k == 6;
                col.Add(k == 0 || k == R - 2 ? plastic : lamps && s == last - 1 && !far ? lamp : lamps && s == 0 && !far ? rear : paint);
            }
        // Front and back: the bumper, the grille and the panel over it
        foreach (int s in new[] { 0, last })
            for (int k = 0; k < 4; k++)
            {
                faces.Add(s * R + k); faces.Add(s * R + k + 1); faces.Add(s * R + R - 2 - k); faces.Add(s * R + R - 1 - k);
                col.Add(k == 0 ? plastic : k == 1 && s == last ? TvColor.Hex("#1b1c1e") : k == 2 && far ? (s == 0 ? rear : lamp) : paint);
            }
        // Road dust low down
        b.Smooth(v, faces, col, 0f, 0.6f, 0f, y => 0.72f + 0.28f * Math.Min(1f, Math.Max(0f, (y - 0.2f) / 0.45f)));

        // The cabin
        float f0 = van ? l - 0.75f : l - 1.3f, f1 = van ? l - 1.25f : l - 2.05f;            // the windscreen's foot and top
        float r0 = van ? -l + 0.06f : saloon ? -l + 0.75f : -l + 0.16f, r1 = van ? -l + 0.16f : saloon ? -l + 1.3f : estate ? -l + 0.42f : -l + 0.6f;
        float wb = 0.8f, wt = van ? 0.74f : 0.6f, foot = belt - 0.02f, roof = high - 0.07f;
        TvColor pillar = paint.Shade(0.92f);
        Framed(b, new[] { f0, foot, -wb * 0.95f, f0, foot, wb * 0.95f, f1, roof, wt, f1, roof, -wt }, 0.05f, 0.03f, 0.06f, pillar, far);
        if (van)
            Flat(b, new[] { r0, foot, -wb, r0, foot, wb, r1, roof, wt, r1, roof, -wt }, 0f, 1.3f, 0f, paint);
        else Framed(b, new[] { r0, foot, -wb * 0.95f, r0, foot, wb * 0.95f, r1, roof, wt, r1, roof, -wt }, 0.07f, 0.1f, 0.1f, pillar, far);
        float mb = van ? f0 - 1.05f : (f0 + r0) * 0.5f - 0.02f, mt = van ? mb : (f1 + r1) * 0.5f;
        foreach (float z in new[] { -1f, 1f })
        {
            float bz = z * wb, tz = z * wt;
            if (far && !van)
            {
                Framed(b, new[] { r0, foot, bz, f0, foot, bz, f1, roof, tz, r1, roof, tz }, 0f, 0f, 0f, pillar, true);
                continue;
            }
            Framed(b, new[] { mb, foot, bz, f0, foot, bz, f1, roof, tz, mt, roof, tz }, 0.05f, 0.05f, 0.09f, pillar, far);
            if (van) Flat(b, new[] { r0, foot, bz, mb, foot, bz, mt, roof, tz, r1, roof, tz }, 0f, 1f, 0f, paint);
            else Framed(b, new[] { r0, foot, bz, mb, foot, bz, mt, roof, tz, r1, roof, tz }, 0.05f, 0.05f, 0.09f, pillar, false);
        }
        // The roof, a little domed
        float rm = (f1 + r1) * 0.5f, zi = wt * 0.72f;
        var rv = new List<float>
        {
            r1, roof, -wt, r1 + 0.12f, high - 0.01f, -zi, r1 + 0.12f, high - 0.01f, zi, r1, roof, wt,
            f1, roof, -wt, f1 - 0.18f, high - 0.01f, -zi, f1 - 0.18f, high - 0.01f, zi, f1, roof, wt
        };
        b.Smooth(rv, new List<int> { 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 0, 3, 2, 1, 4, 5, 6, 7 }, new List<TvColor> { paint, paint, paint, paint, paint }, rm, 1f, 0f, null, 0.5f);

        // The wheels in their dark arches
        int n = far ? 6 : 12;
        foreach (float x in new[] { -l + (van ? 0.8f : 0.72f), l - 0.78f })
            foreach (float z in new[] { -1f, 1f })
            {
                if (!far) Disc(b, x, 0.34f, z * (w + 0.004f), 0.385f, n, z, TvColor.Hex("#101112"), true);
                Disc(b, x, 0.31f, z * (w + 0.012f), 0.31f, n, z, Rubber, false);
                if (far) continue;
                // the tread under the car, seen from in front and behind
                b.Box(x - 0.11f, 0.004f, z * (w - 0.2f), x + 0.11f, 0.3f, z * w, Rubber);
                Disc(b, x, 0.31f, z * (w + 0.018f), 0.215f, 10, z, look % 3 == 0 ? TvColor.Hex("#7d8184") : TvColor.Hex("#a9adb0"), false, 0.45f);
            }
        if (far) return b.Done();
        // The gaps round the doors
        TvColor gap = paint.Shade(0.35f);
        foreach (float z in new[] { -1f, 1f })
            foreach (float x in van ? new[] { f0 - 0.15f, mb } : new[] { f0 - 0.12f, mb, r0 + 0.45f })
                Flat(b, new[] { x - 0.006f, 0.37f, z * (w + 0.003f), x + 0.006f, 0.37f, z * (w + 0.003f), x + 0.006f, belt - 0.03f, z * (w * 0.955f + 0.004f), x - 0.006f, belt - 0.03f, z * (w * 0.955f + 0.004f) }, x, 0.6f, 0f, gap);
        // Mirrors, number plates
        foreach (float z in new[] { -1f, 1f }) b.Box(f0 - 0.42f, belt + 0.04f, z * 0.82f, f0 - 0.28f, belt + 0.17f, z * 1.0f, van ? plastic : paint);
        Flat(b, new[] { l + 0.012f, 0.42f, -0.25f, l + 0.012f, 0.42f, 0.25f, l + 0.012f, 0.53f, 0.25f, l + 0.012f, 0.53f, -0.25f }, 0f, 0.5f, 0f, White);
        Flat(b, new[] { -l - 0.012f, 0.55f, -0.25f, -l - 0.012f, 0.55f, 0.25f, -l - 0.012f, 0.66f, 0.25f, -l - 0.012f, 0.66f, -0.25f }, 0f, 0.5f, 0f, White);
        return b.Done();
    }

    // A flat round disc standing square to z, seen from the side `out` (+1 or -1). half: only its upper half and a
    // little more. spokes > 0: every other piece that much darker.
    static void Disc(TvShapeBuilder b, float x, float y, float z, float r, int n, float side, TvColor color, bool half, float spokes = 0f)
    {
        float a0 = half ? -0.35f : 0f, a1 = half ? 3.4916f : 6.2831853f;
        for (int i = 0; i < n; i++)
        {
            float s = a0 + (a1 - a0) * i / n, e = a0 + (a1 - a0) * (i + 1) / n;
            b.Triangle(x, y, z, x + (float)Math.Cos(s) * r, y + (float)Math.Sin(s) * r, z, x + (float)Math.Cos(e) * r, y + (float)Math.Sin(e) * r, z,
                       x, y, z - side, spokes > 0f && i % 2 == 1 ? color.Shade(1f - spokes) : color);
        }
    }

    // ---- Flowers ----

    // Summer flowers in a pot, a tub or a basket, r wide, their foot at (x, y, z): leaves as crossing pictures and small
    // flower heads over them
    static void FlowerBush(TvShapeBuilder b, TvRandom random, float x, float y, float z, float r, float h, TvColor bloom, int heads, bool hang = false, int twigs = 0)
    {
        TvColor low = new TvColor(150, 150, 140), top = new TvColor(235, 235, 225);
        b.Star(x, y, z, 3, r * 2.2f, h, 0.25f, TvAtlas.Bilberry, low, top, random.Value() * 3.14f, 0.04f);
        // the round of leaves from above
        float a = random.Value() * 3.14f, ca = (float)Math.Cos(a) * r * 1.15f, sa = (float)Math.Sin(a) * r * 1.15f, up = y + h * 0.62f;
        if (twigs > 0) LeafCrown(b, random, x, y + h * 0.52f, z, r * 0.95f, h * 0.46f, twigs, r * 1.5f, TvAtlas.BroadLeaves, new TvColor(120, 134, 100), new TvColor(222, 232, 190));   // a tall plant: leaves all the way up instead
        else b.Card(x + sa, up, z - ca, ca, 0f, sa, -sa * 2f, 0f, ca * 2f, 0f, 1f, 0f, TvAtlas.BilberryTop, top, top);
        for (int i = 0; i < heads; i++)
        {
            float t = (i + 0.5f) / heads, an = i * 2.4f + a, d = r * 0.95f * (float)Math.Sqrt(t);
            float fx = x + (float)Math.Cos(an) * d, fz = z + (float)Math.Sin(an) * d, fy = y + h * (0.95f - 0.4f * t) - (hang ? 0.1f * t : 0f), s = 0.028f + 0.016f * random.Value();
            TvColor c = bloom.Shade(0.8f + 0.25f * random.Value());
            // a head: a little pyramid of four petals
            float ox = (float)Math.Cos(an) * 0.012f, oz = (float)Math.Sin(an) * 0.012f;
            for (int k = 0; k < 4; k++)
            {
                float k0 = an + k * 1.5708f, k1 = k0 + 1.5708f;
                b.Triangle(fx + (float)Math.Cos(k0) * s, fy, fz + (float)Math.Sin(k0) * s, fx + (float)Math.Cos(k1) * s, fy, fz + (float)Math.Sin(k1) * s,
                           fx + ox, fy + s * 0.6f, fz + oz, fx, fy - s, fz, c);
            }
        }
    }

    // A small clipped or potted tree's crown, r wide and ry high round (x, y, z): twigs of leaves as crossing pictures all
    // over it, dark inside and low down, light at the top
    static void LeafCrown(TvShapeBuilder b, TvRandom random, float x, float y, float z, float r, float ry, int twigs, float size, int tile, TvColor low, TvColor high)
    {
        for (int i = 0; i < twigs; i++)
        {
            // evenly spread over a ball
            float up = 1f - 2f * (i + 0.5f) / twigs, a = i * 2.39996f + random.Value() * 0.6f, round = (float)Math.Sqrt(1f - up * up), d = 0.55f + 0.35f * random.Value();
            float nx = (float)Math.Cos(a) * round, nz = (float)Math.Sin(a) * round;
            float px = x + nx * r * d, py = y + up * ry * d, pz = z + nz * r * d, s = size * (0.8f + 0.4f * random.Value());
            float t = 0.5f + 0.5f * up;
            TvColor c0 = low.Lerp(high, t * 0.7f), c1 = low.Lerp(high, 0.25f + 0.75f * t);
            for (int k = 0; k < 2; k++)
            {
                float ak = a + 0.8f + k * 1.5708f + random.Value() * 0.5f, ca = (float)Math.Cos(ak) * s * 0.5f, sa = (float)Math.Sin(ak) * s * 0.5f;
                float lx = (random.Value() - 0.5f) * 0.7f * s, lz = (random.Value() - 0.5f) * 0.7f * s;
                b.Card(px - lx * 0.5f, py - s * 0.5f, pz - lz * 0.5f, ca, 0f, sa, lx, s, lz, nx, up + 0.35f, nz, tile, c0, c1);
            }
        }
    }

    // An orange tree of the south: a short trunk, a dark round crown with oranges in it; none from look 8
    // on: winter (2026-12-26, Anders)
    public static TvShape OrangeTree(TvRandom random, int look)
    {
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            float h = 1.4f + 0.3f * (look % 3), r = 1.2f + 0.2f * (look % 2), y = h + r * 0.75f;
            float lean = 0.12f * (look % 4 - 1.5f);
            TvColor bark = new TvColor(150, 135, 120);
            b.Limb(new[] { 0f, -0.05f, 0f, lean * 0.4f, h * 0.55f, lean * 0.2f, lean, h * 1.15f, 0f }, new[] { 0.13f, 0.09f, 0.07f }, far ? 4 : 7, TvAtlas.BeechBark, 1f, 1.2f, new[] { bark.Shade(0.8f), bark, bark });
            if (!far)
                for (int k = 0; k < 4; k++)
                {
                    float a = k * 1.57f + look, c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                    b.Limb(lean, h * 1.05f, 0f, lean + c * r * 0.55f, y + 0.1f * k, s * r * 0.55f, 0.045f, 0.02f, 4, TvColor.Hex("#5b5145"));
                }
            LeafCrown(b, random, lean, y, 0f, r, r * 0.85f, far ? 14 : 44, far ? 1.25f : 0.8f, TvAtlas.BroadLeaves, new TvColor(86, 90, 74), new TvColor(190, 188, 160));
            for (int i = 0; i < (far || look >= 8 ? 0 : 16); i++)
            {
                float a = i * 2.4f, e = -0.5f + 1.3f * ((i * 7) % 10) / 10f, c = (float)Math.Cos(e) * r * 0.93f;
                b.Blob(0.045f, 1f, 0.95f, 1f, lean + (float)Math.Cos(a) * c, y + (float)Math.Sin(e) * r * 0.75f, (float)Math.Sin(a) * c, 0f, 0, false, TvColor.Hex("#d07a24"));
            }
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // Washing on a line across a lane, len long, along x round the middle (hung at the height it is placed): shirts,
    // towels and sheets that hang in soft folds from a line that sags
    public static TvShape WashingLine(TvRandom random, float len, int look)
    {
        TvColor[] cloth = { TvColor.Hex("#dcd8cf"), TvColor.Hex("#8796a5"), TvColor.Hex("#c9c1b2"), TvColor.Hex("#7d4f4a"), TvColor.Hex("#d3d6d6"), TvColor.Hex("#b7a37c"), TvColor.Hex("#5d6d62"), TvColor.Hex("#46505f") };
        var b = new TvShapeBuilder(random);
        float Sag(float x) { float u = 2f * x / len; return -0.045f * len * (1f - u * u); }
        for (int i = 0; i < 6; i++)
        {
            float x0 = -len / 2f + len * i / 6f, x1 = -len / 2f + len * (i + 1) / 6f;
            b.Limb(x0, Sag(x0), 0f, x1, Sag(x1), 0f, 0.008f, 0.008f, 3, TvColor.Hex("#c9c4b8"));
        }
        float at = -len / 2f + 0.35f;
        for (int k = 0; at < len / 2f - 0.6f; k++)
        {
            float w = 0.3f + 0.55f * random.Value(), h = 0.4f + 0.55f * random.Value();
            if (at + w > len / 2f - 0.25f) break;
            if (random.Value() < 0.8f)
            {
                TvColor c = cloth[(k * 3 + look) % cloth.Length].Shade(0.92f + 0.14f * random.Value());
                bool shirt = w < 0.55f && random.Value() < 0.6f;
                float turn = random.Value() * 6f;
                var v = new List<float>();
                var f = new List<int>();
                var cs = new List<TvColor>();
                const int N = 6;
                for (int j = 0; j <= 2; j++)
                    for (int i = 0; i <= N; i++)
                    {
                        float u = i / (float)N, x = at + w * u, d = j / 2f;
                        v.Add(x); v.Add(Sag(x) - h * d * (1f + 0.04f * (float)Math.Sin(turn + u * 7f)));
                        v.Add((float)Math.Sin(turn + u * 11f) * 0.045f * d + (float)Math.Sin(turn) * 0.06f * d);
                    }
                for (int j = 0; j < 2; j++)
                    for (int i = 0; i < N; i++)
                    {
                        // a shirt: the sleeves only at the top
                        if (shirt && j == 1 && (i == 0 || i == N - 1)) continue;
                        int o = j * (N + 1) + i;
                        f.AddRange(new[] { o, o + 1, o + N + 2, o + N + 1 });
                        cs.Add(c);
                    }
                b.Smooth(v, f, cs, at + w * 0.5f, -h * 0.5f, 3f, null, 0.3f);
            }
            at += w + 0.08f + 0.15f * random.Value();
        }
        return b.Done();
    }

    // A clay pot of flowers (or leaves only) r wide at (x, y, z)
    static void ClayPot(TvShapeBuilder b, TvRandom random, float x, float y, float z, float r, TvColor? bloom)
    {
        TvColor clay = PotClay.Shade(0.9f + 0.2f * random.Value());
        b.Tube(r * 0.66f, r * 0.95f, r * 1.45f, y, 8, clay.Shade(0.8f), clay, y, y + r, x, z);
        b.Tube(r * 1.06f, r * 1.08f, r * 0.28f, y + r * 1.35f, 8, clay, null, 0f, 1f, x, z);
        b.Cone(r * 0.98f, r * 0.05f, y + r * 1.5f, 8, TvColor.Hex("#352a21"), x, z);
        FlowerBush(b, random, x, y + r * 1.5f, z, r * 1.15f, r * 1.9f, bloom ?? Leaf, bloom == null ? 0 : 8);
    }

    // Two or three pots on the ground by a house
    public static TvShape PotCluster(TvRandom random, int look)
    {
        var b = new TvShapeBuilder(random);
        ClayPot(b, random, 0f, 0f, 0f, 0.2f, Blooms[0]);
        ClayPot(b, random, 0.42f, 0f, 0.1f, 0.14f, Blooms[look % Blooms.Length]);
        if (look % 2 == 0) ClayPot(b, random, 0.2f, 0f, 0.48f, 0.25f, null);
        return b.Done();
    }

    // The odd things of a town street, seen from TvOddThings: a figure in green bronze, one arm up; a tub with a tree
    public static void Statue(TvShapeBuilder b, float y, int look)
    {
        TvColor bronze = TvColor.Hex("#5a7a6c");
        b.Put(Figure(new TvRandom(look + 3), look * 4 + 2, false, Animate(Act.Wave, 2, look), 0), 0f, y, 0f, 1.25f, bronze);
    }

    public static void TreeTub(TvShapeBuilder b, int look)
    {
        var random = new TvRandom(look * 13 + 7);
        TvColor stone = TvColor.Hex("#857f77");
        b.Tube(0.78f, 0.95f, 0.62f, 0f, 14, stone.Shade(0.8f), stone, 0f, 0.5f);
        b.Tube(1.0f, 1.0f, 0.1f, 0.6f, 14, stone);
        b.Cone(1.0f, 0.02f, 0.7f, 14, stone.Shade(1.06f));
        b.Cone(0.86f, 0.09f, 0.7f, 14, TvColor.Hex("#3b3027"));
        for (int i = 0; i < 6; i++)
        {
            float a = i * 1.0472f;
            FlowerBush(b, random, (float)Math.Cos(a) * 0.55f, 0.72f, (float)Math.Sin(a) * 0.55f, 0.24f, 0.3f, Blooms[(look + i % 2) % Blooms.Length], 7);
        }
        TvColor bark = new TvColor(160, 145, 130);
        b.Limb(new[] { 0f, 0.65f, 0f, 0.03f, 1.4f, 0.02f, 0f, 2.3f, 0f }, new[] { 0.065f, 0.055f, 0.045f }, 7, TvAtlas.BeechBark, 1f, 1.2f, new[] { bark, bark, bark });
        LeafCrown(b, random, 0f, 2.65f, 0f, 0.85f, 0.8f, 36, 0.62f, TvAtlas.BroadLeaves, new TvColor(104, 106, 90), new TvColor(220, 214, 190));
    }

    // Flowers of a town's gardeners: geraniums, begonias, petunias; not every colour at once
    static readonly TvColor[] Blooms = { TvColor.Hex("#b52a38"), TvColor.Hex("#d9d2cf"), TvColor.Hex("#c77a93"), TvColor.Hex("#7a4a8c"), TvColor.Hex("#c9812f"), TvColor.Hex("#c8a63a") };

    // A big tub of flowers. look: which flowers; under 0: only the earth (winter)
    public static TvShape Planter(TvRandom random, int look = 0)
    {
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            TvColor stone = look % 2 == 0 ? TvColor.Hex("#8f8a82") : TvColor.Hex("#4a4d4c");
            int n = far ? 6 : 12;
            b.Tube(0.40f, 0.5f, 0.5f, 0f, n, stone.Shade(0.8f), stone, 0f, 0.4f);
            if (!far) b.Tube(0.54f, 0.54f, 0.07f, 0.45f, n, stone);
            b.Tube(0.54f, 0.44f, 0.001f, 0.52f, n, stone.Shade(1.08f));
            b.Cone(0.46f, 0.05f, 0.47f, n, TvColor.Hex("#3d3128"));
            if (look >= 0) FlowerBush(b, random, 0f, 0.5f, 0f, 0.46f, 0.42f, Blooms[look % Blooms.Length], far ? 0 : 22);
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // ---- The bed a street tree grows in ----

    // An open square in the paving round the trunk (2026-12-23: the trees stood straight up out of the asphalt): earth in a
    // frame of granite setts, under an iron grate (even looks) or with low green and a few flowers in it (odd)
    public static TvShape TreePit(TvRandom random, int look = 0)
    {
        const float Half = 0.92f, Hole = 0.34f, Under = -0.35f;
        bool grate = look % 2 == 0;
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            TvColor granite = TvColor.Hex("#8d8b86"), earth = TvColor.Hex("#3f342a"), iron = TvColor.Hex("#33302d");
            b.Box(-Half, Under, -Half, Half, grate ? -0.012f : 0.012f, Half, earth);
            // the frame: setts, each a shade and a hair's height of its own
            int stones = far ? 1 : 5;
            for (int side = 0; side < 4; side++)
                for (int i = 0; i < stones; i++)
                {
                    float a = -Half - 0.14f + (2f * Half + 0.14f) * i / stones, e = -Half - 0.14f + (2f * Half + 0.14f) * (i + 1) / stones - (far ? 0f : 0.012f);
                    float top = 0.03f + (far ? 0f : random.Range(-0.006f, 0.006f));
                    TvColor c = granite.Shade(far ? 1f : random.Range(0.82f, 1.1f));
                    if (side == 0) b.Box(a, Under, -Half - 0.14f, e, top, -Half, c);
                    else if (side == 1) b.Box(-e, Under, Half, -a, top, Half + 0.14f, c);
                    else if (side == 2) b.Box(-Half - 0.14f, Under, -e, -Half, top, -a, c);
                    else b.Box(Half, Under, a, Half + 0.14f, top, e, c);
                }
            if (grate)
            {
                // bars out from a ring round the trunk
                const int Bars = 11;
                if (far) { b.Box(-Half, -0.01f, -Half, Half, 0.012f, Half, iron.Shade(0.8f)); return b.Done(); }
                for (int i = 0; i < Bars; i++)
                {
                    float x = -Half + 2f * Half * (i + 0.5f) / Bars, w = 0.052f;
                    if (Math.Abs(x) > Hole) { b.Box(x - w, -0.01f, -Half, x + w, 0.018f, Half, iron); continue; }
                    b.Box(x - w, -0.01f, -Half, x + w, 0.018f, -Hole, iron);
                    b.Box(x - w, -0.01f, Hole, x + w, 0.018f, Half, iron);
                }
                foreach (float z in new[] { -Half + 0.03f, -Hole, Hole, Half - 0.03f }) b.Box(-Half, -0.01f, z - 0.03f, Half, 0.022f, z + 0.03f, iron.Shade(1.12f));
            }
            else if (look >= 0)
            {
                for (int i = 0; i < (far ? 4 : 9); i++)
                {
                    float a = i * (far ? 1.57f : 0.698f) + random.Range(-0.2f, 0.2f), r = random.Range(0.48f, 0.72f);
                    FlowerBush(b, random, (float)Math.Cos(a) * r, 0f, (float)Math.Sin(a) * r, random.Range(0.14f, 0.21f), random.Range(0.13f, 0.24f), Blooms[(look / 2 + i / 4) % Blooms.Length], far ? 0 : 5);
                }
            }
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // ---- Street lamp ----

    // A lamp on an iron post, its lantern at the end of an arm 0.85 m out, 4.2 m up (where TvWorld.lamps puts the
    // light). flowers: the colour of the flowers in its basket, or under 0 for none.
    public static TvShape StreetLamp(TvRandom random, int flowers = -1)
    {
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            int n = far ? 4 : 8;
            if (flowers >= 0)
            {
                b.Tube(0.1f, 0.25f, 0.24f, 2.68f, n, TvColor.Hex("#3a2f25"));
                FlowerBush(b, random, 0f, 2.82f, 0f, 0.38f, 0.36f, Blooms[flowers % Blooms.Length], far ? 0 : 12, true);
            }
            b.Tube(0.15f, 0.12f, 0.5f, 0f, n, Iron);
            if (!far)
            {
                b.Tube(0.12f, 0.075f, 0.1f, 0.5f, n, LampGreen);
                b.Tube(0.09f, 0.09f, 0.07f, 2.2f, n, Iron);
                b.Tube(0.05f, 0f, 0.14f, 4.62f, 6, LampGreen);
            }
            b.Tube(0.075f, 0.05f, 4.1f, far ? 0.5f : 0.56f, far ? 4 : 7, LampGreen);
            // The arm, bent like a shepherd's crook
            if (far) Beam(b, 0f, 4.5f, 0f, 0.85f, 4.72f, 0f, 0.05f, 0.05f, LampGreen);
            else
            {
                float px = 0f, py = 4.35f;
                for (int i = 1; i <= 5; i++)
                {
                    float a = i / 5f * 2.6f, x = 0.85f * (1f - (float)Math.Cos(a)) / 1.857f, y = 4.35f + 0.42f * (float)Math.Sin(a);
                    b.Limb(px, py, 0f, x, y, 0f, 0.03f, 0.03f, 5, LampGreen);
                    px = x; py = y;
                }
            }
            // The lantern: a hood, the glass and a rim
            b.Tube(0.07f, 0.04f, 0.13f, 4.44f, far ? 4 : 6, Iron, null, 0f, 1f, 0.85f, 0f);
            b.Tube(0.27f, 0.07f, 0.13f, 4.33f, far ? 6 : 10, Iron, null, 0f, 1f, 0.85f, 0f);
            b.Tube(0.09f, 0.19f, 0.27f, 4.08f, far ? 5 : 8, Glow, null, 0f, 1f, 0.85f, 0f);
            b.Tube(0.0f, 0.095f, 0.03f, 4.06f, far ? 4 : 6, Iron, null, 0f, 1f, 0.85f, 0f);
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // ---- Litter bin ----

    public static TvShape Bin(TvRandom random)
    {
        var b = new TvShapeBuilder(random);
        TvColor green = TvColor.Hex("#2f4a39");
        b.Tube(0.035f, 0.035f, 1.0f, 0f, 5, Steel);
        b.Tube(0.19f, 0.215f, 0.55f, 0.3f, 10, green.Shade(0.75f), green, 0.3f, 0.8f, 0f, 0.25f);
        b.Tube(0.225f, 0.225f, 0.05f, 0.82f, 10, green.Shade(0.8f), null, 0f, 1f, 0f, 0.25f);
        b.Tube(0.225f, 0.17f, 0.001f, 0.87f, 10, green.Shade(1.1f), null, 0f, 1f, 0f, 0.25f);
        b.Cone(0.18f, 0.03f, 0.8f, 8, TvColor.Hex("#151716"), 0f, 0.25f);
        return b.Done();
    }

    // ---- Park bench ----

    // Along x, facing -z: boards with a little space between them on two iron gables
    public static TvShape Bench(TvRandom random, int look = 0)
    {
        TvColor wood = look % 3 == 0 ? TvColor.Hex("#74604d") : look % 3 == 1 ? TvColor.Hex("#827d74") : TvColor.Hex("#47564c");
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            foreach (float x in new[] { -0.74f, 0.74f })
            {
                Beam(b, x, 0f, -0.24f, x, 0.44f, -0.17f, 0.05f, 0.05f, Iron);
                Beam(b, x, 0f, 0.27f, x, 0.44f, 0.18f, 0.05f, 0.05f, Iron);
                if (far) continue;
                Beam(b, x, 0.42f, -0.24f, x, 0.42f, 0.22f, 0.05f, 0.04f, Iron);
                Beam(b, x, 0.42f, 0.2f, x, 0.9f, 0.34f, 0.05f, 0.04f, Iron);
                Beam(b, x, 0.64f, -0.22f, x, 0.66f, 0.26f, 0.055f, 0.03f, Iron);
                Beam(b, x, 0.44f, -0.2f, x, 0.64f, -0.2f, 0.04f, 0.04f, Iron);
            }
            // A board: only what is seen of it (top, front and back, ends)
            void Board(float y0, float z0, float y1, float z1, float thick, TvColor c)
            {
                float dy = y1 - y0, dz = z1 - z0, len = (float)Math.Sqrt(dy * dy + dz * dz), ny = dz / len * thick, nz = -dy / len * thick;
                var v = new List<float>();
                foreach (float x in new[] { -0.93f, 0.93f })
                {
                    v.Add(x); v.Add(y0); v.Add(z0); v.Add(x); v.Add(y0 + ny); v.Add(z0 + nz);
                    v.Add(x); v.Add(y1 + ny); v.Add(z1 + nz); v.Add(x); v.Add(y1); v.Add(z1);
                }
                var f = new List<int> { 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7, 0, 1, 2, 3, 4, 5, 6, 7 };
                var cs = new List<TvColor> { c, c, c, c.Shade(0.7f), c.Shade(1.15f), c.Shade(1.15f) };
                b.Smooth(v, f, cs, 0f, (y0 + y1 + ny) / 2f, (z0 + z1 + nz) / 2f);
            }
            if (far)
            {
                Board(0.44f, -0.25f, 0.45f, 0.21f, 0.035f, wood);
                Board(0.56f, 0.24f, 0.9f, 0.34f, 0.03f, wood);
                return b.Done();
            }
            for (int i = 0; i < 4; i++)
                Board(0.44f + (i == 0 ? -0.012f : 0f), -0.25f + i * 0.118f, 0.44f, -0.25f + i * 0.118f + 0.1f, 0.035f, wood.Shade(0.88f + 0.22f * random.Value()));
            for (int i = 0; i < 3; i++)
            {
                float y = 0.56f + i * 0.122f, z = 0.235f + i * 0.036f;
                Board(y, z, y + 0.1f, z + 0.03f, 0.03f, wood.Shade(0.88f + 0.22f * random.Value()));
            }
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // ---- Bicycle ----

    // Along x: two thin wheels with a hint of spokes, a frame of round tubes, mudguards, a saddle and often a basket
    public static TvShape Bicycle(TvRandom random, int look)
    {
        TvColor[] frames = { TvColor.Hex("#22262a"), TvColor.Hex("#632f2f"), TvColor.Hex("#3a4b5a"), TvColor.Hex("#c8c5bb"), TvColor.Hex("#3c5b48"), TvColor.Hex("#7f8488") };
        TvColor frame = frames[look % frames.Length], chrome = TvColor.Hex("#9da1a3");
        bool lady = look % 2 == 0;
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            int n = far ? 8 : 14;
            foreach (float x in new[] { -0.54f, 0.54f })
            {
                // The tyre: a flat ring seen from both sides and a tread
                var v = new List<float>();
                var f = new List<int>();
                var c = new List<TvColor>();
                for (int i = 0; i < n; i++)
                {
                    float a = i * 6.2831853f / n, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
                    v.Add(x + ca * 0.345f); v.Add(0.345f + sa * 0.345f); v.Add(0f);
                    v.Add(x + ca * 0.315f); v.Add(0.345f + sa * 0.315f); v.Add(-0.018f);
                    v.Add(x + ca * 0.315f); v.Add(0.345f + sa * 0.315f); v.Add(0.018f);
                    v.Add(x + ca * 0.295f); v.Add(0.345f + sa * 0.295f); v.Add(0f);
                    int o = i * 4, e = (i + 1) % n * 4;
                    f.AddRange(new[] { o, o + 1, e + 1, e, o, o + 2, e + 2, e });
                    c.Add(Rubber); c.Add(Rubber);
                    if (far) continue;
                    f.AddRange(new[] { o + 1, o + 3, e + 3, e + 1, o + 2, o + 3, e + 3, e + 2 });
                    c.Add(chrome); c.Add(chrome);
                }
                b.Smooth(v, f, c, x, 0.345f, 0f, null, 0.3f);
                if (far) continue;
                for (int i = 0; i < 6; i++)
                {
                    float a = i * 1.0472f + 0.3f, s = 0.006f;
                    float ex = x + (float)Math.Cos(a) * 0.3f, ey = 0.345f + (float)Math.Sin(a) * 0.3f, px = -(float)Math.Sin(a) * s, py = (float)Math.Cos(a) * s;
                    foreach (float z in new[] { -1f, 1f })
                        b.Triangle(x + px, 0.345f + py, 0.012f * z, x - px, 0.345f - py, 0.012f * z, ex, ey, 0f, x, 0.345f, -z, chrome);
                }
            }
            int sides = far ? 3 : 5;
            void Rod(float ax, float ay, float az, float bx, float by, float bz, float r, TvColor col) => b.Limb(ax, ay, az, bx, by, bz, r, r, sides, col);
            Rod(-0.54f, 0.345f, 0f, -0.06f, 0.3f, 0f, 0.014f, frame);
            Rod(-0.06f, 0.3f, 0f, -0.2f, 0.88f, 0f, 0.017f, frame);
            Rod(-0.54f, 0.345f, 0f, -0.17f, 0.76f, 0f, 0.011f, frame);
            if (lady) Rod(-0.14f, 0.6f, 0f, 0.38f, 0.82f, 0f, 0.017f, frame);
            else Rod(-0.17f, 0.78f, 0f, 0.38f, 0.82f, 0f, 0.017f, frame);
            Rod(-0.06f, 0.3f, 0f, 0.4f, 0.74f, 0f, 0.019f, frame);
            Rod(0.54f, 0.345f, 0f, 0.36f, 1.0f, 0f, 0.016f, frame);
            Rod(0.36f, 1.0f, 0f, 0.3f, 1.02f, -0.27f, 0.012f, chrome);
            Rod(0.36f, 1.0f, 0f, 0.3f, 1.02f, 0.27f, 0.012f, chrome);
            b.Blob(0.1f, 1.35f, 0.38f, 0.75f, -0.24f, 0.91f, 0f, 0f, 0, false, TvColor.Hex("#2a2521"));
            if (far) return b.Done();
            foreach (float z in new[] { -1f, 1f })
            {
                Rod(0.3f, 1.02f, z * 0.27f, 0.2f, 1.0f, z * 0.29f, 0.016f, TvColor.Hex("#2a2521"));
                b.Box(-0.06f + z * 0.14f - 0.04f, 0.29f + z * 0.05f, z * 0.06f, -0.06f + z * 0.14f + 0.04f, 0.31f + z * 0.05f, z * 0.15f, TvColor.Hex("#2a2521"));
            }
            // The chain guard
            Flat(b, new[] { -0.5f, 0.3f, -0.03f, -0.02f, 0.24f, -0.03f, 0.0f, 0.38f, -0.03f, -0.5f, 0.39f, -0.03f }, 0f, 0.3f, 0f, frame.Shade(0.8f));
            // Rack or basket
            if (look % 3 != 1)
            {
                TvColor cane = TvColor.Hex("#7c6a52");
                b.Tube(0.12f, 0.17f, 0.22f, 0.78f, 8, cane.Shade(0.8f), cane, 0.78f, 1f, 0.6f, 0f);
                b.Tube(0.165f, 0.115f, -0.2f, 1.0f, 8, cane.Shade(0.45f), null, 0f, 1f, 0.6f, 0f);
            }
            b.Box(-0.72f, 0.72f, -0.06f, -0.3f, 0.735f, 0.06f, Iron);
            Rod(-0.54f, 0.345f, 0.05f, -0.62f, 0.72f, 0.05f, 0.007f, Iron);
            Rod(-0.54f, 0.345f, -0.05f, -0.62f, 0.72f, -0.05f, 0.007f, Iron);
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // ---- Café table ----

    // A round table under a parasol with two chairs
    public static TvShape CafeSet(TvRandom random, int look)
    {
        TvColor[] cloths = { TvColor.Hex("#cfc7b6"), TvColor.Hex("#7a4540"), TvColor.Hex("#4d5e53"), TvColor.Hex("#c4beb0"), TvColor.Hex("#4a5768"), TvColor.Hex("#a68c62") };
        TvColor cloth = cloths[look % cloths.Length], chair = look % 2 == 0 ? TvColor.Hex("#77634d") : TvColor.Hex("#3a4440");
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            b.Tube(0.03f, 0.03f, 0.7f, 0f, far ? 4 : 6, Iron);
            b.Tube(0.35f, 0.35f, 0.03f, 0.7f, far ? 6 : 14, TvColor.Hex("#c9c5bb"));
            b.Cone(0.35f, 0.004f, 0.73f, far ? 6 : 14, TvColor.Hex("#dedad0"));
            b.Tube(0.02f, 0.02f, 2.25f, 0.73f, 4, TvColor.Hex("#7a5a3a"));
            if (!far) b.Tube(0.25f, 0.2f, 0.07f, 0f, 8, TvColor.Hex("#6a6863"));
            // The parasol: eight panels that sag a little between the ribs, with a flap along the edge
            int n = far ? 6 : 16;
            var v = new List<float>();
            var f = new List<int>();
            var c = new List<TvColor>();
            for (int i = 0; i < n; i++)
            {
                float a = i * 6.2831853f / n, sag = !far && i % 2 == 1 ? 0.93f : 1f, x = (float)Math.Cos(a) * sag, z = (float)Math.Sin(a) * sag;
                v.Add(x * 0.72f); v.Add(2.72f - (sag < 1f ? 0.02f : 0f)); v.Add(z * 0.72f);
                v.Add(x * 1.4f); v.Add(2.42f); v.Add(z * 1.4f);
                v.Add(x * 1.41f); v.Add(2.26f); v.Add(z * 1.41f);
            }
            v.Add(0f); v.Add(2.96f); v.Add(0f);
            int top = v.Count / 3 - 1;
            for (int i = 0; i < n; i++)
            {
                int o = i * 3, e = (i + 1) % n * 3;
                f.AddRange(new[] { o, e, top, top, o + 1, e + 1, e, o, o + 2, e + 2, e + 1, o + 1 });
                c.Add(cloth); c.Add(cloth); c.Add(cloth.Shade(0.93f));
            }
            b.Smooth(v, f, c, 0f, 1.6f, 0f);
            // seen from below: the cloth in the shade, with the sun through it
            b.Underside(1.39f, 2.41f, 2.94f, 8, cloth.Shade(0.8f));
            foreach (float s in new[] { -1f, 1f })
            {
                float x = s * 0.62f;
                b.Box(x - 0.2f, 0.43f, -0.2f, x + 0.2f, 0.46f, 0.2f, chair);
                foreach (float z in new[] { -0.17f, 0.17f })
                {
                    b.Limb(x - s * 0.16f, 0.44f, z, x - s * 0.2f, 0f, z, 0.014f, 0.012f, far ? 3 : 5, Iron);
                    b.Limb(x + s * 0.24f, 0.9f, z * 0.95f, x + s * 0.2f, 0f, z, 0.014f, 0.012f, far ? 3 : 5, Iron);
                }
                for (int i = 0; i < (far ? 1 : 3); i++)
                    b.Box(x + s * 0.215f - 0.01f, 0.6f + i * 0.11f, -0.18f, x + s * 0.215f + 0.012f, (far ? 0.9f : 0.68f) + i * 0.11f, 0.18f, chair);
            }
            if (far) return b.Done();
            // Two cups and a glass with a flower
            b.Tube(0.03f, 0.042f, 0.06f, 0.735f, 7, White, null, 0f, 1f, 0.16f, 0.08f);
            b.Tube(0.03f, 0.042f, 0.06f, 0.735f, 7, White, null, 0f, 1f, -0.17f, -0.05f);
            b.Tube(0.022f, 0.026f, 0.1f, 0.735f, 6, TvColor.Hex("#8fa0a4"), null, 0f, 1f, -0.02f, -0.1f);
            b.Blob(0.032f, 1f, 0.8f, 1f, -0.02f, 0.88f, -0.1f, 0f, 0, false, Blooms[look % Blooms.Length]);
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }
}
