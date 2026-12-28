using System;
using System.Collections.Generic;
using MapImport;

// How the course setter's own bridges look (TvCourseBridges says which kind stands where). They are among the piece's
// bridges (townLines, kind 1), so the runner, the water and the plants know them as any other bridge; only what is drawn is
// made here, along the deck's own slope (BridgeProfile) and part by part, each part by the piece of the world it lies in.
public partial class TvWorldBuilder
{
    // The land as it is under and beside a course bridge's deck: what is drawn there, while F has the deck the runner is on
    // (NaN: no such deck)
    float[] landUnder;

    // The course's bridges near this piece (TownLines)
    void CourseBridgeLines(Func<float[], float[]> local)
    {
        if (input.courseBridges == null) return;
        foreach (TvBridges.Span span in input.courseBridges)
        {
            float[] xz = local(span.xy);
            if (xz != null) townLines.Add((1, xz, span.width, span.flags));
        }
    }

    // The map's fences, walls and hedges with an opening where a course bridge goes through them
    void OpenForCourseBridges(List<(WorldLineKind kind, float[] xz)> list)
    {
        if (input.courseBridges == null || input.courseBridges.Count == 0) return;
        var decks = new List<(float[] line, float reach)>();
        foreach (TvBridges.Span span in input.courseBridges)
        {
            var xz = new float[span.xy.Length];
            bool near = false;
            for (int i = 0; i + 1 < xz.Length; i += 2)
            {
                xz[i] = (float)(span.xy[i] - input.centerE);
                xz[i + 1] = (float)(span.xy[i + 1] - input.centerN);
            }
            for (int i = 0; i + 3 < xz.Length; i += 2)
                near |= Math.Min(xz[i], xz[i + 2]) < R + 20f && Math.Max(xz[i], xz[i + 2]) > -R - 20f && Math.Min(xz[i + 1], xz[i + 3]) < R + 20f && Math.Max(xz[i + 1], xz[i + 3]) > -R - 20f;
            if (near) decks.Add((xz, BridgeWidth(span.width) / 2f + 0.35f));
        }
        if (decks.Count == 0) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            switch (list[i].kind)
            {
                case WorldLineKind.Fence: case WorldLineKind.RuinedFence: case WorldLineKind.HighFence: case WorldLineKind.Wall:
                case WorldLineKind.RuinedWall: case WorldLineKind.HighWall: case WorldLineKind.Hedge:
                    break;
                default:
                    continue;
            }
            WorldLineKind kind = list[i].kind;
            List<float[]> parts = TvCourseBridges.Without(list[i].xz, decks);
            if (parts.Count == 1 && parts[0] == list[i].xz) continue;
            list.RemoveAt(i);
            foreach (float[] part in parts) list.Insert(i, (kind, part));
        }
    }

    // The deck's height for the runner, a little wider than it is drawn: the heights lie a metre apart, and a narrow deck
    // would sag between them. What the land was is kept for the drawing (landUnder).
    void CourseBridgeHeights(float[] c, float half, BridgeProfile bp)
    {
        if (landUnder == null)
        {
            landUnder = new float[N * N];
            for (int k = 0; k < landUnder.Length; k++) landUnder[k] = float.NaN;
        }
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float ax = c[q], az = c[q + 1], s0 = bp.along[q / 2];
            float ux = c[q + 2] - ax, uz = c[q + 3] - az, len = Math.Max(0.01f, (float)Math.Sqrt(ux * ux + uz * uz));
            ux /= len; uz /= len;
            bool first = q == 0, last = q + 4 >= c.Length;
            ForNear(ax, az, c[q + 2], c[q + 3], half + 0.9f, (k, d, qx, qz) =>
            {
                float t = (k % N - R - ax) * ux + (k / N - R - az) * uz;
                if (first && t < 0f || last && t > len) return;      // (the land beyond its ends stays as it is)
                float deck = bp.At(s0 + (float)Math.Sqrt((qx - ax) * (qx - ax) + (qz - az) * (qz - az)));
                if (float.IsNaN(landUnder[k])) { landUnder[k] = F[k]; F[k] = deck; }
                else F[k] = Math.Max(F[k], deck);
            });
        }
    }

    // The land drawn at a corner by a course bridge: always a little under the deck
    float CourseLand(int k)
    {
        float land = Math.Min(landUnder[k], F[k] - 0.12f);
        if (lakeLevel != null && wLvl != null && wLvl[k] > 0f && !float.IsNaN(lakeLevel[k])) land = Math.Min(land, lakeLevel[k] - 0.4f);
        return land;
    }

    bool ByCourseBridge(int k) => landUnder != null && !float.IsNaN(landUnder[k]);

    // On or right beside a course bridge's deck (nothing grows or lies there)
    bool OnCourseBridge(float x, float z)
    {
        if (landUnder == null) return false;
        int i = (int)Math.Round(x) + R, j = (int)Math.Round(z) + R;
        return i >= 0 && j >= 0 && i < N && j < N && ByCourseBridge(j * N + i);
    }

    // Within reach of the deck of a course bridge, other than the one with this middle line
    bool OnCourseDeck(float x, float z, float reach, float[] but)
    {
        if (input.courseBridges == null || input.courseBridges.Count == 0 || townLines == null) return false;
        foreach (var l in townLines)
            if (l.kind == 1 && (l.flags & TvBridges.Course) != 0 && l.xz != but && TvBridges.OnLine(l.xz, x, z, BridgeWidth(l.w) / 2f + reach)) return true;
        return false;
    }

    // The same between the corners (a stream's bed)
    float CourseLandAt(float x, float z, float h)
    {
        if (landUnder == null || x < -R || x > R || z < -R || z > R) return h;
        int i = Math.Min(N - 2, (int)(x + R)), j = Math.Min(N - 2, (int)(z + R)), k = j * N + i;
        float u = x + R - i, v = z + R - j;
        float At(int q) => ByCourseBridge(q) ? CourseLand(q) : F[q];
        return (At(k) * (1f - u) + At(k + 1) * u) * (1f - v) + (At(k + N) * (1f - u) + At(k + N + 1) * u) * v;
    }

    // ---- What is drawn ----

    static readonly TvColor BoardC = TvColor.Hex("#93795a"), BoardOld = TvColor.Hex("#857862"), LogC = TvColor.Hex("#5a4632"),
        PostC = TvColor.Hex("#765a3d"), RailC = TvColor.Hex("#8a6c4a"), SteelC = TvColor.Hex("#2f3b38"), PierC = TvColor.Hex("#9b9993"),
        BeamC = TvColor.Hex("#4a4f50");

    void CourseBridge(float[] c, float w, int flags)
    {
        if (townBuiltMesh == null) townBuiltMesh = new TvMesh { name = input.town != null ? "Town bridges" : "Bridges" };
        BridgeProfile bp = ProfileOf(c, flags);
        bool plank = (flags & TvBridges.Plank) != 0, solid = (flags & TvBridges.Solid) != 0;
        float half = BridgeWidth(w) / 2f;
        int n = c.Length / 2;
        // The square direction at each corner of the line, so the parts meet at a bend
        var mx = new float[n];
        var mz = new float[n];
        for (int i = 0; i < n; i++)
        {
            float ux = 0f, uz = 0f, lx = 0f, lz = 0f;
            if (i > 0) { Unit(c, i - 1, out float a, out float b); ux += a; uz += b; lx = a; lz = b; }
            if (i + 1 < n) { Unit(c, i, out float a, out float b); ux += a; uz += b; lx = a; lz = b; }
            float l = (float)Math.Sqrt(ux * ux + uz * uz);
            if (l < 0.2f) { ux = lx; uz = lz; l = 1f; }
            ux /= l; uz /= l;
            float wide = 1f / Math.Max(0.5f, ux * lx + uz * lz);
            mx[i] = -uz * wide; mz[i] = ux * wide;
        }
        for (int i = 0; i + 1 < n; i++)
        {
            float len = bp.along[i + 1] - bp.along[i];
            if (len < 0.05f) continue;
            Unit(c, i, out float ux, out float uz);
            int parts = Math.Max(1, (int)Math.Round(len / 1.5f));
            for (int p = 0; p < parts; p++)
            {
                float t0 = (float)p / parts, t1 = (p + 1f) / parts;
                float x0 = Lerp(c[2 * i], c[2 * i + 2], t0), z0 = Lerp(c[2 * i + 1], c[2 * i + 3], t0);
                float x1 = Lerp(c[2 * i], c[2 * i + 2], t1), z1 = Lerp(c[2 * i + 1], c[2 * i + 3], t1);
                if (!Inside((x0 + x1) / 2f, (z0 + z1) / 2f, 0f)) continue;
                var s = new CourseSpan
                {
                    x0 = x0, z0 = z0, x1 = x1, z1 = z1, ux = ux, uz = uz,
                    y0 = bp.At(bp.along[i] + len * t0), y1 = bp.At(bp.along[i] + len * t1),
                    nx0 = p == 0 ? mx[i] : -uz, nz0 = p == 0 ? mz[i] : ux, nx1 = p == parts - 1 ? mx[i + 1] : -uz, nz1 = p == parts - 1 ? mz[i + 1] : ux,
                    len = len / parts, number = (int)Math.Round((bp.along[i] + len * t0) / 1.5f), first = i == 0 && p == 0, last = i + 2 == n && p == parts - 1
                };
                // No railing where another of the course's bridges meets this one
                bool Open(float side) => OnCourseDeck((x0 + x1) / 2f + side * (half + 0.12f) * -uz, (z0 + z1) / 2f + side * (half + 0.12f) * ux, 0.8f, c);
                s.openLeft = Open(1f);
                s.openRight = Open(-1f);
                if (plank) PlankPart(s, half); else if (solid) SolidPart(s, half); else WoodPart(s, half);
                if (plank) continue;
                // Its railings keep the runner on it
                foreach (float side in new[] { -1f, 1f })
                {
                    if (s.Open(side)) continue;
                    float o = side * (half + 0.12f);
                    world.AddWall(s.x0 + s.nx0 * o, s.z0 + s.nz0 * o, s.x1 + s.nx1 * o, s.z1 + s.nz1 * o);
                }
            }
        }
    }

    static void Unit(float[] c, int i, out float ux, out float uz)
    {
        ux = c[2 * i + 2] - c[2 * i];
        uz = c[2 * i + 3] - c[2 * i + 1];
        float l = Math.Max(1e-4f, (float)Math.Sqrt(ux * ux + uz * uz));
        ux /= l; uz /= l;
    }

    // One part of a deck, about 1.5 m: its middle line from (x0, z0) to (x1, z1), the deck's height at both ends, and which
    // way is square to it there (nx, nz)
    struct CourseSpan
    {
        public float x0, y0, z0, x1, y1, z1, ux, uz, nx0, nz0, nx1, nz1, len;
        public int number;
        public bool first, last;
        public bool openLeft, openRight;       // no railing on that side
        public bool Open(float side) => side > 0f ? openLeft : openRight;
    }

    // A beam or board along the part from t0 to t1 (0 .. 1), between a0 and a1 metres to its left, lo to hi over the deck
    void Beam(CourseSpan s, float t0, float t1, float a0, float a1, float lo, float hi, TvColor col, bool ends = true)
    {
        float X(float t, float a) => Lerp(s.x0, s.x1, t) + Lerp(s.nx0, s.nx1, t) * a;
        float Z(float t, float a) => Lerp(s.z0, s.z1, t) + Lerp(s.nz0, s.nz1, t) * a;
        float Y(float t) => Lerp(s.y0, s.y1, t);
        float slope = (s.y1 - s.y0) / Math.Max(0.1f, s.len), nl = (float)Math.Sqrt(1f + slope * slope);
        float upX = -s.ux * slope / nl, upZ = -s.uz * slope / nl, upY = 1f / nl;
        TvMesh m = townBuiltMesh;
        void Quad(float ta, float aa, float ya, float tb, float ab, float yb, float tc, float ac, float yc, float td, float ad, float yd, float nx, float ny, float nz)
        {
            int i0 = m.Vertex(X(ta, aa), Y(ta) + ya, Z(ta, aa), nx, ny, nz, col), i1 = m.Vertex(X(tb, ab), Y(tb) + yb, Z(tb, ab), nx, ny, nz, col);
            int i2 = m.Vertex(X(tc, ac), Y(tc) + yc, Z(tc, ac), nx, ny, nz, col), i3 = m.Vertex(X(td, ad), Y(td) + yd, Z(td, ad), nx, ny, nz, col);
            m.triangles.Add(i0); m.triangles.Add(i1); m.triangles.Add(i2); m.triangles.Add(i0); m.triangles.Add(i2); m.triangles.Add(i3);
        }
        float lx = -s.uz, lz = s.ux;       // to its left
        Quad(t0, a0, hi, t0, a1, hi, t1, a1, hi, t1, a0, hi, upX, upY, upZ);
        Quad(t0, a0, lo, t1, a0, lo, t1, a1, lo, t0, a1, lo, -upX, -upY, -upZ);
        Quad(t0, a1, lo, t1, a1, lo, t1, a1, hi, t0, a1, hi, lx, 0f, lz);
        Quad(t0, a0, lo, t0, a0, hi, t1, a0, hi, t1, a0, lo, -lx, 0f, -lz);
        if (!ends) return;
        Quad(t0, a0, lo, t0, a1, lo, t0, a1, hi, t0, a0, hi, -s.ux, 0f, -s.uz);
        Quad(t1, a0, lo, t1, a0, hi, t1, a1, hi, t1, a1, lo, s.ux, 0f, s.uz);
    }

    // An upright post at t along the part, a metres to its left, thick metres square
    void Post(in CourseSpan s, float t, float a, float lo, float hi, float thick, TvColor col)
    {
        float h = thick / 2f, dt = h / Math.Max(0.1f, s.len);
        Beam(s, t - dt, t + dt, a - h, a + h, lo, hi, col);
    }

    // A few planks laid on logs, close to the ground: over a stream, a ditch or a marsh
    void PlankPart(in CourseSpan s, float half)
    {
        const int Boards = 4;
        float each = half * 2f / Boards;
        // The logs across, on the ground
        Beam(s, 0.42f, 0.42f + 0.18f / s.len, -half - 0.12f, half + 0.12f, -0.24f, -0.03f, LogC);
        for (int b = 0; b < Boards; b++)
        {
            float tone = 0.86f + 0.24f * TvRandom.Hash(s.number / 2 + b * 31, 7 + b);
            float over = s.first || s.last ? 0f : 0.004f * ((s.number + b) % 2);
            float a = -half + b * each;
            Beam(s, 0f, 1f, a + 0.012f, a + each - 0.012f, -0.035f, 0.02f + over, BoardOld.Shade(tone), s.first || s.last || (s.number + b) % 2 == 0);
        }
    }

    // A wooden bridge: planks across on two beams, handrails, and posts down into the water
    void WoodPart(in CourseSpan s, float half)
    {
        foreach (float side in new[] { -1f, 1f }) Beam(s, 0f, 1f, side * (half - 0.22f) - 0.08f, side * (half - 0.22f) + 0.08f, -0.32f, -0.05f, LogC, false);
        Planks(s, half, 0.2f, BoardC);
        foreach (float side in new[] { -1f, 1f })
        {
            float o = side * (half - 0.02f);
            // Its legs, every other part
            if (s.number % 2 == 0) Post(s, 0.5f, side * (half - 0.22f), -2.6f, -0.3f, 0.17f, LogC.Shade(0.85f));
            if (s.Open(side)) continue;
            Post(s, 0.5f, o, -0.3f, 1.02f, 0.1f, PostC);
            if (s.first) Post(s, 0.05f, o, -0.5f, 1.02f, 0.1f, PostC);
            if (s.last) Post(s, 0.95f, o, -0.5f, 1.02f, 0.1f, PostC);
            Beam(s, 0f, 1f, o - 0.07f, o + 0.07f, 1.0f, 1.06f, RailC);
            Beam(s, 0f, 1f, o - 0.025f, o + 0.025f, 0.48f, 0.6f, RailC.Shade(0.94f), false);
        }
        if (s.number % 2 == 0) Beam(s, 0.5f - 0.08f / s.len, 0.5f + 0.08f / s.len, -half + 0.1f, half - 0.1f, -0.5f, -0.32f, LogC.Shade(0.9f));
    }

    // A solid bridge over a lake: steel beams on concrete piers, a deck of thick planks and a steel railing
    void SolidPart(in CourseSpan s, float half)
    {
        foreach (float a in new[] { -half + 0.45f, half - 0.45f }) Beam(s, 0f, 1f, a - 0.12f, a + 0.12f, -0.62f, -0.08f, BeamC, false);
        Planks(s, half, 0.25f, BoardOld);
        foreach (float side in new[] { -1f, 1f })
        {
            float o = side * (half - 0.08f);
            // The kerb along the edge, the posts and the rails
            Beam(s, 0f, 1f, side * half - 0.09f, side * half + 0.09f, -0.24f, s.Open(side) ? 0f : 0.14f, BeamC, false);
            if (s.Open(side)) continue;
            Post(s, 0.5f, o, 0.1f, 1.12f, 0.08f, SteelC);
            Beam(s, 0f, 1f, o - 0.045f, o + 0.045f, 1.1f, 1.17f, SteelC, s.first || s.last);
            foreach (float up in new[] { 0.36f, 0.6f, 0.84f }) Beam(s, 0f, 1f, o - 0.015f, o + 0.015f, up, up + 0.035f, SteelC, false);
        }
        // A pier every nine metres, and an abutment on the land at each end
        if (s.number % 6 == 3 && !s.first && !s.last)
        {
            float t = 0.45f / s.len;
            Beam(s, 0.5f - t, 0.5f + t, -half + 0.05f, half - 0.05f, -1.0f, -0.62f, PierC);
            foreach (float side in new[] { -1f, 1f }) Post(s, 0.5f, side * (half - 0.55f), -4f, -1.0f, 0.6f, PierC.Shade(0.92f));
        }
        if (s.first) Beam(s, -0.2f, 0.25f, -half - 0.15f, half + 0.15f, -1.6f, -0.09f, PierC);
        if (s.last) Beam(s, 0.75f, 1.2f, -half - 0.15f, half + 0.15f, -1.6f, -0.09f, PierC);
    }

    void Planks(in CourseSpan s, float half, float wide, TvColor col)
    {
        int count = Math.Max(1, (int)Math.Round(s.len / wide));
        float gap = 0.012f / s.len;
        for (int k = 0; k < count; k++)
        {
            float tone = 0.86f + 0.24f * TvRandom.Hash(s.number * 17 + k, 3);
            Beam(s, (float)k / count + gap, (k + 1f) / count - gap, -half, half, -0.05f, 0.02f, col.Shade(tone));
        }
    }
}
