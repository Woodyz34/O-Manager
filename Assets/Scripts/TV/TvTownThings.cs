using System;
using System.Collections.Generic;

// The street things of a town up close (2026-12-23, Anders: finer things in the town, but lighter to draw): parked cars
// (TvTownCars.cs), lamps, benches, bins, flower tubs, bicycles and café tables. The light runs softly over bent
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
    public int Count => p.Count / 3;

    // The colours of the corners from `first` on, changed by how high each lies (road dust, a pane darker at its foot)
    public void Tint(int first, Func<TvColor, float, TvColor> how)
    {
        for (int i = first * 3; i < c.Count; i += 3)
        {
            TvColor k = how(new TvColor(c[i], c[i + 1], c[i + 2]), p[i + 1]);
            c[i] = k.r; c[i + 1] = k.g; c[i + 2] = k.b;
        }
    }

    // A round bar along a bent line (x, y, z a point), lit softly also over the bends, its ends closed
    public void Bar(float[] pts, float[] r, int sides, TvColor color, bool closed = false)
    {
        int n = pts.Length / 3;
        var v = new List<float>();
        float px = 0f, py = 0f, pz = 0f;
        for (int i = 0; i < n; i++)
        {
            int a = closed ? (i + n - 1) % n : Math.Max(0, i - 1), e = closed ? (i + 1) % n : Math.Min(n - 1, i + 1);
            float dx = pts[e * 3] - pts[a * 3], dy = pts[e * 3 + 1] - pts[a * 3 + 1], dz = pts[e * 3 + 2] - pts[a * 3 + 2], l = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (l < 1e-6f) l = 1f;
            dx /= l; dy /= l; dz /= l;
            if (i == 0) { if (Math.Abs(dy) < 0.9f) { px = 0f; py = 1f; pz = 0f; } else { px = 1f; py = 0f; pz = 0f; } }
            // (square to the line, carried on from the point before so that the bar does not twist)
            float along = px * dx + py * dy + pz * dz;
            px -= along * dx; py -= along * dy; pz -= along * dz;
            l = (float)Math.Sqrt(px * px + py * py + pz * pz);
            if (l < 1e-5f) { px = dy; py = dz; pz = dx; l = 1f; }
            px /= l; py /= l; pz /= l;
            float qx = dy * pz - dz * py, qy = dz * px - dx * pz, qz = dx * py - dy * px, w = r[Math.Min(i, r.Length - 1)];
            for (int k = 0; k < sides; k++)
            {
                float t0 = 6.2831853f * k / sides, ca = (float)Math.Cos(t0) * w, sa = (float)Math.Sin(t0) * w;
                v.Add(pts[i * 3] + px * ca + qx * sa); v.Add(pts[i * 3 + 1] + py * ca + qy * sa); v.Add(pts[i * 3 + 2] + pz * ca + qz * sa);
            }
        }
        // (each stretch by itself: Smooth turns the faces away from one point)
        for (int i = 0; i < (closed ? n : n - 1); i++)
        {
            int e = (i + 1) % n;
            var cn = new int[sides * 2];
            for (int side = 0; side < 2; side++)
            {
                int o = side == 0 ? i : e;
                for (int k = 0; k < sides; k++)
                {
                    int j = o * sides + k;
                    float nx = v[j * 3] - pts[o * 3], ny = v[j * 3 + 1] - pts[o * 3 + 1], nz = v[j * 3 + 2] - pts[o * 3 + 2], l = Math.Max(1e-6f, (float)Math.Sqrt(nx * nx + ny * ny + nz * nz));
                    cn[side * sides + k] = i > 0 && side == 0 ? lastEnd[k] : V(v[j * 3], v[j * 3 + 1], v[j * 3 + 2], nx / l, ny / l, nz / l, color);
                }
            }
            for (int k = 0; k < sides; k++) lastEnd[k] = cn[sides + k];
            for (int k = 0; k < sides; k++)
            {
                int k1 = (k + 1) % sides;
                t.Add(cn[k]); t.Add(cn[sides + k1]); t.Add(cn[sides + k]);
                t.Add(cn[k]); t.Add(cn[k1]); t.Add(cn[sides + k1]);
            }
        }
        if (closed) return;
        foreach (int o in new[] { 0, n - 1 })
        {
            int e = o == 0 ? 1 : n - 2;
            for (int k = 1; k + 1 < sides; k++)
            {
                int j0 = o * sides, j1 = j0 + k, j2 = j1 + 1;
                Triangle(v[j0 * 3], v[j0 * 3 + 1], v[j0 * 3 + 2], v[j1 * 3], v[j1 * 3 + 1], v[j1 * 3 + 2], v[j2 * 3], v[j2 * 3 + 1], v[j2 * 3 + 2], pts[e * 3], pts[e * 3 + 1], pts[e * 3 + 2], color);
            }
        }
    }
    readonly int[] lastEnd = new int[24];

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

    // look: 0 a round green one with a hood, 1 a box of wooden slats, 2 two of steel side by side, for paper and the rest
    public static TvShape Bin(TvRandom random, int look = 0)
    {
        var b = new TvShapeBuilder(random);
        TvColor green = TvColor.Hex("#2f4a39"), dark = TvColor.Hex("#121413");
        if (look == 1)
        {
            foreach (float x in new[] { -0.24f, 0.24f }) foreach (float z in new[] { -0.24f, 0.24f }) b.Box(x - 0.025f, 0f, z - 0.025f, x + 0.025f, 0.92f, z + 0.025f, Iron);
            b.Box(-0.22f, 0.1f, -0.22f, 0.22f, 0.8f, 0.22f, dark);
            for (int s = 0; s < 4; s++)
                for (int i = 0; i < 5; i++)
                {
                    float u = -0.19f + i * 0.095f;
                    TvColor w = TvColor.Hex("#8a6a48").Shade(0.85f + 0.3f * random.Value());
                    if (s < 2) { float z = s == 0 ? -0.255f : 0.235f; b.Box(u - 0.038f, 0.09f, z, u + 0.038f, 0.82f, z + 0.02f, w); }
                    else { float x = s == 2 ? -0.255f : 0.235f; b.Box(x, 0.09f, u - 0.038f, x + 0.02f, 0.82f, u + 0.038f, w); }
                }
            b.Box(-0.29f, 0.92f, -0.29f, 0.29f, 0.96f, 0.29f, Iron);
            b.Tube(0.05f, 0.05f, 0.012f, 0.96f, 10, Steel);
            return b.Done();
        }
        if (look == 2)
        {
            foreach (float s in new[] { -1f, 1f })
            {
                float x = s * 0.27f;
                TvColor lid = s < 0f ? TvColor.Hex("#2f6f96") : TvColor.Hex("#3f4a44");
                b.Finish = TvShapeBuilder.Metal;
                b.Box(x - 0.24f, 0.06f, -0.2f, x + 0.24f, 0.98f, 0.2f, TvColor.Hex("#9ba0a2"));
                b.Finish = 0f;
                b.Box(x - 0.25f, 0.98f, -0.21f, x + 0.25f, 1.05f, 0.21f, lid);
                b.Box(x - 0.15f, 0.80f, -0.206f, x + 0.15f, s < 0f ? 0.85f : 0.93f, -0.2f, dark);
                b.Box(x - 0.24f, 0f, -0.18f, x + 0.24f, 0.06f, 0.18f, dark);
                b.Box(x - 0.07f, 0.46f, -0.206f, x + 0.07f, 0.60f, -0.2f, lid);
                b.Box(x - 0.045f, 0.495f, -0.209f, x + 0.045f, 0.565f, -0.206f, White);
            }
            return b.Done();
        }
        b.Tube(0.17f, 0.19f, 0.05f, 0f, 14, Iron);
        b.Tube(0.215f, 0.235f, 0.68f, 0.05f, 14, green.Shade(0.72f), green, 0.05f, 0.7f);
        foreach (float y in new[] { 0.1f, 0.66f }) b.Tube(0.228f + y * 0.018f, 0.228f + y * 0.018f, 0.03f, y, 14, green.Shade(0.6f));
        b.Tube(0.2f, 0.2f, 0.2f, 0.73f, 12, dark);
        foreach (float a in new[] { 0.6f, 2.54f, 3.74f, 5.68f }) b.Box((float)Math.Cos(a) * 0.215f - 0.02f, 0.72f, (float)Math.Sin(a) * 0.215f - 0.02f, (float)Math.Cos(a) * 0.215f + 0.02f, 0.95f, (float)Math.Sin(a) * 0.215f + 0.02f, green);
        b.Tube(0.25f, 0.245f, 0.03f, 0.93f, 14, green);
        b.Tube(0.245f, 0.14f, 0.08f, 0.96f, 14, green.Shade(1.1f));
        b.Tube(0.14f, 0.0f, 0.03f, 1.04f, 14, green.Shade(1.2f));
        b.Blob(0.022f, 1f, 1f, 1f, 0f, 1.09f, 0f, 0f, 0, false, Gold);
        // the town's little gilt shield on its front, and a bag's edge that hangs out
        b.Box(-0.045f, 0.42f, -0.245f, 0.045f, 0.52f, -0.228f, Gold);
        b.Tube(0.232f, 0.24f, 0.05f, 0.70f, 14, TvColor.Hex("#b9beb9"));
        return b.Done();
    }

    // ---- Park bench ----

    // Along x, facing -z. look: 0, 3 slats that curve over iron gables with scrolled arms; 1, 4 plain planks on blocks of
    // granite; 2, 5 a modern one of steel and pale wood, a small table for the coffee at its end. All sit alike (0.44 m)
    public static TvShape Bench(TvRandom random, int look = 0)
    {
        int kind = look % 3;
        TvColor wood = kind == 0 ? (look % 6 == 0 ? TvColor.Hex("#73533a") : TvColor.Hex("#37534a")) : kind == 1 ? TvColor.Hex("#837b6c") : TvColor.Hex("#9a7a55");
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            // A board: only what is seen of it (top, front and back, ends)
            void Board(float y0, float z0, float y1, float z1, float thick, TvColor c, float x0 = -0.93f, float x1 = 0.93f)
            {
                float dy = y1 - y0, dz = z1 - z0, len = (float)Math.Sqrt(dy * dy + dz * dz), ny = dz / len * thick, nz = -dy / len * thick;
                var v = new List<float>();
                foreach (float x in new[] { x0, x1 })
                {
                    v.Add(x); v.Add(y0); v.Add(z0); v.Add(x); v.Add(y0 + ny); v.Add(z0 + nz);
                    v.Add(x); v.Add(y1 + ny); v.Add(z1 + nz); v.Add(x); v.Add(y1); v.Add(z1);
                }
                var f = new List<int> { 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7, 0, 1, 2, 3, 4, 5, 6, 7 };
                var cs = new List<TvColor> { c, c, c, c.Shade(0.7f), c.Shade(1.15f), c.Shade(1.15f) };
                b.Smooth(v, f, cs, 0f, (y0 + y1 + ny) / 2f, (z0 + z1 + nz) / 2f);
            }
            TvColor Some() => wood.Shade(0.86f + 0.26f * random.Value());
            if (far)
            {
                Board(0.44f, -0.25f, 0.45f, 0.21f, 0.035f, wood);
                Board(0.56f, 0.24f, 0.9f, 0.34f, 0.03f, wood);
                foreach (float x in new[] { -0.74f, 0.74f })
                {
                    if (kind == 1) { b.Box(x - 0.09f, 0f, -0.22f, x + 0.09f, 0.44f, 0.22f, TvColor.Hex("#8f8c86")); continue; }
                    Beam(b, x, 0f, -0.24f, x, 0.44f, -0.17f, 0.05f, 0.05f, Iron);
                    Beam(b, x, 0f, 0.27f, x, 0.44f, 0.18f, 0.05f, 0.05f, Iron);
                }
                return b.Done();
            }
            if (kind == 1)
            {
                foreach (float x in new[] { -0.70f, 0.70f })
                {
                    b.Box(x - 0.10f, 0f, -0.23f, x + 0.10f, 0.42f, 0.22f, TvColor.Hex("#918e88").Shade(0.94f + 0.1f * random.Value()));
                    b.Box(x - 0.115f, 0f, -0.245f, x + 0.115f, 0.05f, 0.235f, TvColor.Hex("#7d7a75"));
                    Beam(b, x, 0.36f, 0.2f, x, 0.94f, 0.345f, 0.06f, 0.022f, Iron);
                }
                for (int i = 0; i < 3; i++) Board(0.435f, -0.255f + i * 0.163f, 0.435f, -0.255f + i * 0.163f + 0.148f, 0.05f, Some());
                for (int i = 0; i < 2; i++) Board(0.60f + i * 0.175f, 0.225f + i * 0.044f, 0.76f + i * 0.175f, 0.265f + i * 0.044f, 0.04f, Some());
                // bolts
                foreach (float x in new[] { -0.70f, 0.70f }) for (int i = 0; i < 3; i++) b.Box(x - 0.012f, 0.484f, -0.19f + i * 0.163f, x + 0.012f, 0.490f, -0.166f + i * 0.163f, Steel);
                return b.Done();
            }
            if (kind == 2)
            {
                b.Finish = TvShapeBuilder.Metal;
                foreach (float x in new[] { -0.72f, 0.72f })
                {
                    b.Bar(new[] { x, 0.01f, -0.24f, x, 0.36f, -0.24f, x, 0.415f, -0.19f, x, 0.415f, 0.16f, x, 0.50f, 0.22f, x, 0.92f, 0.34f }, new[] { 0.022f }, 7, Steel);
                    b.Bar(new[] { x, 0.01f, 0.20f, x, 0.41f, 0.14f }, new[] { 0.022f }, 7, Steel);
                    b.Bar(new[] { x, 0.38f, -0.24f, x, 0.60f, -0.25f, x, 0.655f, -0.21f, x, 0.655f, 0.25f }, new[] { 0.018f }, 7, Steel);
                }
                b.Finish = 0f;
                for (int i = 0; i < 9; i++) Board(0.437f - (i == 0 ? 0.014f : 0f), -0.265f + i * 0.053f, 0.437f, -0.265f + i * 0.053f + 0.041f, 0.03f, Some());
                for (int i = 0; i < 6; i++) { float y = 0.55f + i * 0.062f, z = 0.222f + i * 0.0177f; Board(y, z, y + 0.048f, z + 0.0137f, 0.028f, Some()); }
                foreach (float x in new[] { -0.72f, 0.72f }) b.Box(x - 0.035f, 0.665f, -0.20f, x + 0.035f, 0.69f, 0.22f, Some());
                return b.Done();
            }
            // The old kind: cast iron
            foreach (float x in new[] { -0.76f, 0.76f })
            {
                b.Bar(new[] { x, 0.0f, -0.30f, x, 0.03f, -0.26f, x, 0.22f, -0.20f, x, 0.41f, -0.225f, x, 0.42f, -0.12f, x, 0.415f, 0.14f, x, 0.50f, 0.225f, x, 0.72f, 0.285f, x, 0.93f, 0.365f, x, 0.96f, 0.41f }, new[] { 0.022f, 0.02f, 0.02f, 0.022f, 0.022f, 0.022f, 0.022f, 0.02f, 0.018f, 0.014f }, 6, Iron);
                b.Bar(new[] { x, 0.0f, 0.33f, x, 0.03f, 0.29f, x, 0.22f, 0.20f, x, 0.41f, 0.15f }, new[] { 0.022f, 0.02f, 0.02f, 0.02f }, 6, Iron);
                b.Bar(new[] { x, 0.12f, -0.225f, x, 0.17f, -0.05f, x, 0.17f, 0.08f, x, 0.12f, 0.24f }, new[] { 0.013f }, 5, Iron);
                // the arm, rolled up at its front end
                b.Bar(new[] { x, 0.42f, -0.20f, x, 0.55f, -0.235f, x, 0.64f, -0.215f, x, 0.655f, -0.10f, x, 0.665f, 0.08f, x, 0.70f, 0.27f }, new[] { 0.016f, 0.016f, 0.02f, 0.022f, 0.02f, 0.016f }, 6, Iron);
                b.Bar(new[] { x, 0.645f, -0.20f, x, 0.625f, -0.265f, x, 0.575f, -0.265f, x, 0.57f, -0.225f, x, 0.595f, -0.215f }, new[] { 0.016f, 0.014f, 0.012f, 0.01f, 0.008f }, 5, Iron);
            }
            // The slats follow the iron: the seat's front bends down, the back leans and rolls over at its top
            float[] ys = { 0.405f, 0.437f, 0.443f, 0.441f, 0.437f, 0.434f }, zs = { -0.285f, -0.235f, -0.155f, -0.075f, 0.005f, 0.085f };
            float[] ye = { 0.434f, 0.445f, 0.443f, 0.439f, 0.435f, 0.436f }, ze = { -0.245f, -0.168f, -0.088f, -0.008f, 0.072f, 0.15f };
            for (int i = 0; i < 6; i++) Board(ys[i], zs[i], ye[i], ze[i], 0.026f, Some());
            for (int i = 0; i < 5; i++)
            {
                float y = 0.54f + i * 0.083f, z = 0.215f + i * 0.026f;
                Board(y, z, y + 0.066f, z + (i == 4 ? 0.036f : 0.02f), 0.024f, Some());
            }
            // a small brass plate: given to the town by somebody
            if (look % 6 == 3) { b.Finish = TvShapeBuilder.Metal; Flat(b, new[] { -0.09f, 0.735f, 0.237f, 0.09f, 0.735f, 0.237f, 0.09f, 0.765f, 0.246f, -0.09f, 0.765f, 0.246f }, 0f, 0.75f, 2f, Gold); b.Finish = 0f; }
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // ---- Bicycle ----

    // Along x: round tyres on thin rims, crossing spokes, a frame of round tubes, chain and cranks, lamps, bell, mudguards.
    // look % 4: 0 a lady's with a basket, 1 a gentleman's with a rack and a bag, 2 a sporty one with bent handlebars, 3 with a child's seat
    public static TvShape Bicycle(TvRandom random, int look)
    {
        TvColor[] frames = { TvColor.Hex("#22262a"), TvColor.Hex("#8a2f2c"), TvColor.Hex("#2f5f86"), TvColor.Hex("#7fae9f"), TvColor.Hex("#c8c5bb"), TvColor.Hex("#3c5b48"), TvColor.Hex("#c08a2a") };
        TvColor frame = frames[look % frames.Length], chrome = TvColor.Hex("#b4b8ba"), leather = look % 3 == 0 ? TvColor.Hex("#7a4a26") : TvColor.Hex("#1f1c1a");
        int kind = look % 4;
        bool lady = kind == 0 || kind == 3, sport = kind == 2;
        TvShape Make(bool far)
        {
            var b = new TvShapeBuilder(random);
            int n = far ? 8 : 18, sides = far ? 3 : 6;
            const float R = 0.335f, Hub = 0.35f;
            void Rod(float ax, float ay, float az, float bx, float by, float bz, float r, TvColor col) => b.Limb(ax, ay, az, bx, by, bz, r, r, sides, col);
            void Ring(float x, float y, float r, float thick, int parts, int round, TvColor col, float z = 0f)
            {
                var q = new float[parts * 3];
                for (int i = 0; i < parts; i++) { float a = i * 6.2831853f / parts; q[i * 3] = x + (float)Math.Cos(a) * r; q[i * 3 + 1] = y + (float)Math.Sin(a) * r; q[i * 3 + 2] = z; }
                b.Bar(q, new[] { thick }, round, col, true);
            }
            foreach (float x in new[] { -0.54f, 0.54f })
            {
                Ring(x, Hub, R, sport ? 0.012f : 0.017f, n, far ? 3 : 5, Rubber);
                if (far) continue;
                b.Finish = TvShapeBuilder.Metal;
                Ring(x, Hub, R - 0.024f, 0.009f, n, 4, chrome);
                Rod(x, Hub, -0.045f, x, Hub, 0.045f, 0.018f, chrome);
                // (each spoke a thin blade seen from both sides, from one flange of the hub or the other)
                for (int i = 0; i < 18; i++)
                {
                    float a = i * 0.349066f, h = a + (i % 4 < 2 ? 0.9f : -0.9f), z = i % 2 == 0 ? 0.028f : -0.028f, s = 0.0022f;
                    float hx = x + (float)Math.Cos(h) * 0.02f, hy = Hub + (float)Math.Sin(h) * 0.02f, ex = x + (float)Math.Cos(a) * (R - 0.03f), ey = Hub + (float)Math.Sin(a) * (R - 0.03f);
                    float px = -(float)Math.Sin(a) * s, py = (float)Math.Cos(a) * s;
                    b.Triangle(hx + px, hy + py, z, hx - px, hy - py, z, ex, ey, 0f, x, Hub, z * 20f - z, chrome);
                }
                b.Finish = 0f;
                if (sport) continue;
                // the mudguard
                float g0 = x < 0f ? 0.35f : 0.75f, g1 = x < 0f ? 3.3f : 3.45f;
                var v = new List<float>();
                var f = new List<int>();
                var c = new List<TvColor>();
                for (int i = 0; i <= 10; i++)
                {
                    float a = g0 + (g1 - g0) * i / 10f, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
                    foreach (float z in new[] { -0.028f, 0f, 0.028f }) { float rr = R + (z == 0f ? 0.042f : 0.032f); v.Add(x + ca * rr); v.Add(Hub + sa * rr); v.Add(z); }
                    if (i == 10) break;
                    int o = i * 3;
                    f.AddRange(new[] { o, o + 1, o + 4, o + 3, o + 1, o + 2, o + 5, o + 4 });
                    c.Add(frame); c.Add(frame);
                }
                b.Finish = TvShapeBuilder.Paint;
                b.Smooth(v, f, c, x, Hub, 0f, null, 0.5f);
                b.Finish = 0f;
                Rod(x, Hub, 0.045f, x + (x < 0f ? -0.27f : -0.24f), Hub + 0.27f, 0.03f, 0.0045f, chrome);
            }
            if (!far) b.Finish = TvShapeBuilder.Paint;
            foreach (float z in far ? new[] { 0f } : new[] { -0.045f, 0.045f })
            {
                Rod(-0.54f, Hub, z, -0.07f, 0.29f, z * 0.6f, 0.010f, frame);
                Rod(-0.54f, Hub, z, -0.185f, 0.76f, z * 0.4f, 0.008f, frame);
                Rod(0.54f, Hub, z, 0.405f, 0.70f, z * 0.7f, 0.011f, frame);
            }
            Rod(-0.07f, 0.29f, 0f, -0.205f, 0.84f, 0f, 0.016f, frame);
            if (lady && !far) b.Bar(new[] { -0.12f, 0.50f, 0f, 0.05f, 0.49f, 0f, 0.22f, 0.58f, 0f, 0.375f, 0.80f, 0f }, new[] { 0.016f }, 6, frame);
            else if (lady) Rod(-0.14f, 0.55f, 0f, 0.38f, 0.80f, 0f, 0.016f, frame);
            else Rod(-0.19f, 0.78f, 0f, 0.38f, 0.83f, 0f, 0.016f, frame);
            Rod(-0.07f, 0.29f, 0f, 0.40f, 0.73f, 0f, 0.018f, frame);
            Rod(0.415f, 0.68f, 0f, 0.36f, 0.90f, 0f, 0.020f, frame);
            b.Finish = 0f;
            if (far)
            {
                Rod(0.36f, 1.02f, -0.27f, 0.36f, 1.02f, 0.27f, 0.013f, chrome);
                b.Blob(0.1f, 1.35f, 0.38f, 0.75f, -0.24f, 0.92f, 0f, 0f, 0, false, leather);
                if (kind == 0) b.Tube(0.12f, 0.17f, 0.22f, 0.80f, 5, TvColor.Hex("#8a7048"), null, 0f, 1f, 0.62f, 0f);
                return b.Done();
            }
            b.Finish = TvShapeBuilder.Metal;
            Rod(0.36f, 0.90f, 0f, 0.345f, 1.0f, 0f, 0.013f, chrome);
            Rod(-0.205f, 0.84f, 0f, -0.215f, 0.90f, 0f, 0.012f, chrome);
            if (sport) b.Bar(new[] { 0.34f, 0.80f, -0.20f, 0.45f, 0.82f, -0.215f, 0.48f, 0.90f, -0.21f, 0.43f, 0.97f, -0.2f, 0.345f, 0.985f, -0.15f, 0.345f, 0.985f, 0.15f, 0.43f, 0.97f, 0.2f, 0.48f, 0.90f, 0.21f, 0.45f, 0.82f, 0.215f, 0.34f, 0.80f, 0.20f }, new[] { 0.013f }, 6, TvColor.Hex("#2a2521"));
            else b.Bar(new[] { 0.16f, 1.02f, -0.30f, 0.27f, 1.045f, -0.27f, 0.345f, 1.04f, -0.14f, 0.355f, 1.0f, 0f, 0.345f, 1.04f, 0.14f, 0.27f, 1.045f, 0.27f, 0.16f, 1.02f, 0.30f }, new[] { 0.0115f }, 6, chrome);
            // the cranks and the chain wheel
            DiscBoth(b, -0.07f, 0.29f, 0.05f, 0.088f, 14, chrome.Shade(0.8f));
            Rod(-0.07f, 0.29f, 0.06f, 0.05f, 0.18f, 0.08f, 0.009f, chrome);
            Rod(-0.07f, 0.29f, -0.06f, -0.19f, 0.40f, -0.08f, 0.009f, chrome);
            Rod(-0.54f, Hub + 0.035f, 0.05f, -0.07f, 0.375f, 0.05f, 0.005f, chrome.Shade(0.4f));
            Rod(-0.54f, Hub - 0.035f, 0.05f, -0.07f, 0.205f, 0.05f, 0.005f, chrome.Shade(0.4f));
            Rod(-0.02f, 0.29f, 0.03f, 0.02f, 0.02f, 0.14f, 0.009f, chrome);     // (the stand)
            b.Finish = 0f;
            b.Box(0.005f, 0.165f, 0.085f, 0.10f, 0.19f, 0.17f, TvColor.Hex("#1f1f1f"));
            b.Box(-0.24f, 0.39f, -0.17f, -0.145f, 0.415f, -0.085f, TvColor.Hex("#1f1f1f"));
            if (!sport) foreach (float z in new[] { -1f, 1f }) Rod(0.25f, 1.043f, z * 0.277f, 0.145f, 1.016f, z * 0.303f, 0.017f, leather);
            // The saddle: broad behind, a nose in front, two springs
            b.Blob(0.085f, 1.05f, 0.42f, sport ? 0.8f : 1.2f, -0.28f, 0.925f, 0f, 0f, 1, false, leather);
            b.Blob(0.055f, 1.9f, 0.5f, 0.7f, -0.17f, 0.922f, 0f, 0f, 1, false, leather);
            // Lamps and a bell, a red reflector
            b.Finish = TvShapeBuilder.Metal;
            b.Limb(0.40f, 0.90f, 0f, 0.47f, 0.895f, 0f, 0.02f, 0.036f, 8, chrome);
            b.Blob(0.024f, 1f, 0.7f, 1f, 0.30f, 1.065f, -0.2f, 0f, 1, false, chrome);
            b.Finish = TvShapeBuilder.Pane;
            b.Blob(0.034f, 0.4f, 1f, 1f, 0.47f, 0.895f, 0f, 0f, 1, false, TvColor.Hex("#e8ece4"));
            b.Blob(0.026f, 0.6f, 1f, 1.3f, sport ? -0.214f : -0.828f, sport ? 0.80f : 0.60f, 0f, 0f, 1, false, TvColor.Hex("#b3201a"));
            b.Finish = 0f;
            if (!sport)
            {
                // The rack behind
                foreach (float z in new[] { -0.06f, 0f, 0.06f }) Rod(-0.84f, 0.745f, z, -0.26f, 0.755f, z, 0.005f, Iron);
                foreach (float x in new[] { -0.84f, -0.62f, -0.40f }) Rod(x, 0.748f, -0.06f, x, 0.748f, 0.06f, 0.005f, Iron);
                foreach (float z in new[] { -0.06f, 0.06f }) Rod(-0.54f, Hub, z * 0.8f, -0.72f, 0.745f, z, 0.005f, Iron);
            }
            if (kind == 0 || kind == 3)
            {
                // A wicker basket: hoops and staves, something in it
                TvColor cane = TvColor.Hex("#94764a");
                b.Tube(0.125f, 0.165f, 0.2f, 0.80f, 12, cane.Shade(0.55f), cane.Shade(0.8f), 0.8f, 1f, 0.62f, 0f);
                b.Tube(0.16f, 0.12f, -0.18f, 1.0f, 12, cane.Shade(0.4f), null, 0f, 1f, 0.62f, 0f);
                for (int i = 0; i < 4; i++) { float t = i / 3f; b.Tube(0.131f + 0.038f * t, 0.133f + 0.038f * t, 0.022f, 0.805f + 0.178f * t, 12, cane.Shade(i % 2 == 0 ? 1.12f : 0.95f), null, 0f, 1f, 0.62f, 0f); }
                b.Tube(0.12f, 0f, 0.001f, 0.90f, 10, TvColor.Hex("#5d6f4e"), null, 0f, 1f, 0.62f, 0f);
                if (look % 8 == 0) FlowerBush(b, random, 0.62f, 0.9f, 0f, 0.13f, 0.24f, Blooms[(look / 8 + 2) % Blooms.Length], 9);
                else foreach (float z in new[] { -0.05f, 0.03f }) b.Limb(0.58f, 0.86f, z, 0.70f, 1.13f, z * 1.8f, 0.026f, 0.022f, 7, TvColor.Hex("#c08a4a"));     // (two loaves)
            }
            if (kind == 1)
            {
                // A canvas bag over the rack
                TvColor cloth = TvColor.Hex("#5f6b4a");
                foreach (float z in new[] { -1f, 1f }) { b.Box(-0.78f, 0.44f, z * 0.07f, -0.42f, 0.74f, z * 0.19f, cloth); b.Box(-0.785f, 0.60f, z * 0.07f, -0.415f, 0.755f, z * 0.2f, cloth.Shade(0.8f)); b.Box(-0.62f, 0.56f, z * 0.195f, -0.58f, 0.66f, z * 0.206f, leather); }
            }
            if (kind == 3)
            {
                // A child's seat, with a small helmet left in it
                TvColor seat = TvColor.Hex("#3b4a5c");
                b.Box(-0.76f, 0.77f, -0.14f, -0.44f, 0.82f, 0.14f, seat);
                Beam(b, -0.76f, 0.80f, 0f, -0.84f, 1.20f, 0f, 0.28f, 0.04f, seat);
                foreach (float z in new[] { -0.15f, 0.15f }) b.Box(-0.78f, 0.82f, z - 0.015f, -0.52f, 0.98f, z + 0.015f, seat.Shade(0.85f));
                b.Finish = TvShapeBuilder.Paint;
                b.Blob(0.115f, 1.15f, 0.8f, 0.95f, -0.62f, 0.89f, 0f, 0f, 1, false, TvColor.Hex("#c9482e"));
                b.Finish = 0f;
            }
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }

    // A disc seen from both sides, square to z
    static void DiscBoth(TvShapeBuilder b, float x, float y, float z, float r, int n, TvColor color)
    {
        Disc(b, x, y, z + 0.002f, r, n, 1f, color, false);
        Disc(b, x, y, z - 0.002f, r, n, -1f, color, false);
    }

    // ---- Café table ----

    // A round table under a parasol with two chairs
    public static TvShape CafeSet(TvRandom random, int look)
    {
        TvColor[] cloths = { TvColor.Hex("#cfc7b6"), TvColor.Hex("#7a4540"), TvColor.Hex("#4d5e53"), TvColor.Hex("#c4beb0"), TvColor.Hex("#4a5768"), TvColor.Hex("#a68c62") };
        TvColor cloth = cloths[look % cloths.Length], chair = look % 3 == 0 ? TvColor.Hex("#6b4227") : look % 3 == 1 ? TvColor.Hex("#26302c") : TvColor.Hex("#8f3a2e"), seat = look % 3 == 0 ? TvColor.Hex("#c2a06a") : chair.Shade(1.25f);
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
                if (far)
                {
                    b.Box(x - 0.2f, 0.43f, -0.2f, x + 0.2f, 0.46f, 0.2f, chair);
                    foreach (float z in new[] { -0.17f, 0.17f })
                    {
                        b.Limb(x - s * 0.16f, 0.44f, z, x - s * 0.2f, 0f, z, 0.014f, 0.012f, 3, Iron);
                        b.Limb(x + s * 0.24f, 0.9f, z * 0.95f, x + s * 0.2f, 0f, z, 0.014f, 0.012f, 3, Iron);
                    }
                    b.Box(x + s * 0.205f, 0.6f, -0.18f, x + s * 0.227f, 0.9f, 0.18f, chair);
                    continue;
                }
                // A bentwood café chair: a round seat, its back one bent bar with another inside it
                b.Tube(0.195f, 0.205f, 0.03f, 0.43f, 16, chair.Shade(0.8f), null, 0f, 1f, x, 0f);
                b.Tube(0.205f, 0.19f, 0.012f, 0.46f, 16, chair, null, 0f, 1f, x, 0f);
                b.Tube(0.19f, 0f, 0.001f, 0.472f, 16, seat, null, 0f, 1f, x, 0f);
                foreach (float z in new[] { -1f, 1f }) b.Bar(new[] { x - s * 0.12f, 0.44f, z * 0.13f, x - s * 0.17f, 0.22f, z * 0.155f, x - s * 0.20f, 0f, z * 0.175f }, new[] { 0.015f, 0.014f, 0.012f }, 6, chair);
                b.Bar(new[] { x + s * 0.23f, 0f, -0.17f, x + s * 0.17f, 0.24f, -0.155f, x + s * 0.17f, 0.46f, -0.165f, x + s * 0.22f, 0.72f, -0.175f, x + s * 0.255f, 0.87f, -0.13f, x + s * 0.265f, 0.915f, 0f,
                              x + s * 0.255f, 0.87f, 0.13f, x + s * 0.22f, 0.72f, 0.175f, x + s * 0.17f, 0.46f, 0.165f, x + s * 0.17f, 0.24f, 0.155f, x + s * 0.23f, 0f, 0.17f }, new[] { 0.012f, 0.014f, 0.015f, 0.014f, 0.014f, 0.014f, 0.014f, 0.014f, 0.015f, 0.014f, 0.012f }, 6, chair);
                b.Bar(new[] { x + s * 0.175f, 0.46f, -0.08f, x + s * 0.21f, 0.66f, -0.095f, x + s * 0.235f, 0.78f, -0.06f, x + s * 0.24f, 0.81f, 0f, x + s * 0.235f, 0.78f, 0.06f, x + s * 0.21f, 0.66f, 0.095f, x + s * 0.175f, 0.46f, 0.08f }, new[] { 0.010f }, 6, chair);
                var hoop = new float[36];
                for (int i = 0; i < 12; i++) { float a = i * 0.5235988f; hoop[i * 3] = x + (float)Math.Cos(a) * 0.155f; hoop[i * 3 + 1] = 0.25f; hoop[i * 3 + 2] = (float)Math.Sin(a) * 0.155f; }
                b.Bar(hoop, new[] { 0.009f }, 5, chair, true);
            }
            if (far) return b.Done();
            // On the table: two cups on saucers with coffee in them, a plate with a cinnamon bun or a cake, a small vase
            foreach (float s in new[] { -1f, 1f })
            {
                float x = s * 0.18f, z = s * 0.07f;
                b.Tube(0.045f, 0.062f, 0.012f, 0.733f, 12, White, null, 0f, 1f, x, z);
                b.Tube(0.062f, 0.03f, 0.001f, 0.745f, 12, White, null, 0f, 1f, x, z);
                b.Tube(0.024f, 0.038f, 0.052f, 0.746f, 12, White, null, 0f, 1f, x, z);
                b.Tube(0.036f, 0f, 0.001f, 0.788f, 12, TvColor.Hex("#4a2c18"), null, 0f, 1f, x, z);
                b.Bar(new[] { x + 0.034f, 0.785f, z, x + 0.058f, 0.782f, z, x + 0.055f, 0.762f, z, x + 0.03f, 0.758f, z }, new[] { 0.005f }, 5, White);
            }
            b.Tube(0.06f, 0.085f, 0.012f, 0.733f, 14, White, null, 0f, 1f, 0.02f, 0.2f);
            b.Tube(0.085f, 0f, 0.001f, 0.745f, 14, White.Shade(0.96f), null, 0f, 1f, 0.02f, 0.2f);
            if (look % 2 == 0)
            {
                TvColor bun = TvColor.Hex("#a86a32");
                var roll = new float[27];
                for (int i = 0; i < 9; i++) { float a = i * 1.15f, q = 0.052f - i * 0.0055f; roll[i * 3] = 0.02f + (float)Math.Cos(a) * q; roll[i * 3 + 1] = 0.765f + i * 0.0035f; roll[i * 3 + 2] = 0.2f + (float)Math.Sin(a) * q; }
                b.Bar(roll, new[] { 0.02f }, 6, bun);
                for (int i = 0; i < 7; i++) { float a = i * 0.9f; b.Blob(0.006f, 1f, 0.7f, 1f, 0.02f + (float)Math.Cos(a) * 0.04f, 0.789f, 0.2f + (float)Math.Sin(a) * 0.04f, 0f, 0, false, White); }
            }
            else
            {
                b.Tube(0.042f, 0.042f, 0.045f, 0.746f, 12, TvColor.Hex("#d9b98a"), null, 0f, 1f, 0.02f, 0.2f);
                b.Tube(0.044f, 0.03f, 0.014f, 0.79f, 12, TvColor.Hex("#e8a8b4"), null, 0f, 1f, 0.02f, 0.2f);
                b.Blob(0.014f, 1f, 1f, 1f, 0.02f, 0.812f, 0.2f, 0f, 1, false, TvColor.Hex("#b02030"));
            }
            b.Finish = TvShapeBuilder.Pane;
            b.Tube(0.02f, 0.026f, 0.1f, 0.735f, 8, TvColor.Hex("#7f9aa0"), null, 0f, 1f, -0.06f, -0.17f);
            b.Finish = 0f;
            FlowerBush(b, random, -0.06f, 0.82f, -0.17f, 0.055f, 0.13f, Blooms[look % Blooms.Length], 5);
            return b.Done();
        }
        TvShape shape = Make(false);
        shape.far = Make(true);
        return shape;
    }
}
