using System;
using System.Collections.Generic;
using MapImport;

// Underpass halls (TvTown.Hall, 2026-12-08, Anders on Bergen at the finish: "tunneln ska följa formen som visas på
// kartan ... det är liksom öppen planyta där nere ... det ska följa kartan exakt"): one open floor a storey under the
// street, its outline exactly the map's arcs and entrances. The floor is dug down to the street's height at the hall's
// middle less TunnelRoof; concrete walls stand along the arcs from the floor up under a roof slab, which covers the
// whole hall with the street on top. Each entrance is a short sunk way (TunnelPlan.hallGap) with its ramp up to the
// street (RampOut: along the map's stairs). The run-yourself runner has two levels over the hall (TvWorld.halls): on its
// floor, or up on the street.
public partial class TvWorldBuilder
{
    class HallPlan
    {
        public float[] ring;                    // its outline, closed, the piece's metres
        public List<float[]> walls;             // the arcs, the piece's metres
        public List<float[]> gaps;              // the entrances: middle x, z (the piece's metres), width
        public float cx, cz, floor;
        public float minx, minz, maxx, maxz;
        // The roof's top: the street over it, at each corner of the outline (tops[i] for ring point i) and at the
        // middle (the map's own heights, so every piece builds the same roof)
        public float[] tops;
        public float midTop;
    }
    List<HallPlan> hallPlans;

    float[] LocalXZ(float[] xy)
    {
        var c = new float[xy.Length];
        for (int i = 0; i + 1 < xy.Length; i += 2)
        {
            c[i] = (float)(xy[i] - input.centerE);
            c[i + 1] = (float)(xy[i + 1] - input.centerN);
        }
        return c;
    }

    void PlanHalls()
    {
        hallPlans = new List<HallPlan>();
        if (input.town == null) return;
        foreach (TvTown.Hall h in input.town.halls)
        {
            var hp = new HallPlan { ring = LocalXZ(h.ring), walls = new List<float[]>(), gaps = new List<float[]>(), cx = (float)(h.cx - input.centerE), cz = (float)(h.cz - input.centerN) };
            foreach (float[] w in h.walls) hp.walls.Add(LocalXZ(w));
            foreach (float[] g in h.gaps) hp.gaps.Add(new[] { (float)(g[0] - input.centerE), (float)(g[1] - input.centerN), g[2] });
            hp.minx = hp.minz = float.MaxValue; hp.maxx = hp.maxz = float.MinValue;
            for (int i = 0; i + 1 < hp.ring.Length; i += 2)
            {
                hp.minx = Math.Min(hp.minx, hp.ring[i]); hp.maxx = Math.Max(hp.maxx, hp.ring[i]);
                hp.minz = Math.Min(hp.minz, hp.ring[i + 1]); hp.maxz = Math.Max(hp.maxz, hp.ring[i + 1]);
            }
            hallPlans.Add(hp);
        }
    }

    HallPlan HallAt(float x, float z, float pad)
    {
        if (hallPlans == null) return null;
        foreach (HallPlan h in hallPlans)
        {
            if (x < h.minx - pad || x > h.maxx + pad || z < h.minz - pad || z > h.maxz + pad) continue;
            if (TvTown.InPolygon(h.ring, x, z)) return h;
            if (pad > 0f && TvTown.DistToRing(h.ring, x, z) <= pad) return h;
        }
        return null;
    }

    // The roof follows the street over it, which may slope (2026-12-08, Bergen: 1.9 m across the junction; one level
    // roof stood 1.3 m up out of the street on one side and 0.6 m under it on the other). The floor is one level, a
    // storey under the lowest of it; the entrances' floors and roofs are the hall's (FitTunnelFloors).
    void HallFloors()
    {
        if (hallPlans == null) return;
        foreach (HallPlan h in hallPlans)
        {
            int n = h.ring.Length / 2;
            h.tops = new float[n];
            h.midTop = Plain(h.cx, h.cz);
            float low = h.midTop;
            for (int i = 0; i < n; i++)
            {
                h.tops[i] = Plain(h.ring[2 * i], h.ring[2 * i + 1]);
                low = Math.Min(low, h.tops[i]);
            }
            h.floor = low - TunnelRoof;
        }
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (!p.hallGap || p.hall < 0 || p.hall >= hallPlans.Count) continue;
            HallPlan h = hallPlans[p.hall];
            p.fa = p.fb = FloorAt(h, p.ax, p.az);
            p.rise = Math.Max(TunnelRoof, Plain(p.ax, p.az) - p.fa);
        }
    }

    // The floor at a point of the hall: one level, a storey under the lowest street over it, as long as the street is
    // about level; where the street climbs (a hall under a slope) the floor climbs with it, never more than
    // MaxHallDepth under the street (2026-12-11, Anders: "tunnlarna får luta om det behövs, men hyfsat platt"; the ML
    // test's south hall lay 12 m under its uphill entrance, whose stairs could not reach down to it)
    const float MaxHallDepth = TunnelRoof + 1.5f;
    float FloorAt(HallPlan h, float x, float z) => Math.Max(h.floor, HallTop(h, x, z) - MaxHallDepth);

    // The roof's top at a point of the hall: smooth between the street's heights along its whole outline
    static float HallTop(HallPlan h, float x, float z) => RingTop(h.ring, h.tops, h.midTop, x, z);

    // The height at a point inside a closed ring (x, z, ...), given at each ring point: the mean value of the outline seen
    // from the point, even and exact at the edge whatever the outline's shape. (2026-12-31: it was a fan of triangles from the hall's
    // middle, which only covers an outline whose every corner can be seen from the middle. The halls on the maps bend
    // round corners: ML test's at 2940,1998 had 550 m2 of roof out in the street and 550 m2 of open pit.)
    // Outside the ring: the nearest edge's height
    internal static float RingTop(float[] ring, float[] tops, float midTop, float x, float z)
    {
        int n = ring.Length / 2;
        if (n > 1 && Math.Abs(ring[0] - ring[2 * n - 2]) < 1e-4f && Math.Abs(ring[1] - ring[2 * n - 1]) < 1e-4f) n--;
        if (n < 3) return midTop;
        double sum = 0, all = 0;
        float bestD = float.MaxValue, edge = midTop;
        bool inside = false;
        for (int i = 0; i < n; i++)
        {
            int j = i + 1 == n ? 0 : i + 1;
            float ax = ring[2 * i], az = ring[2 * i + 1], bx = ring[2 * j], bz = ring[2 * j + 1];
            float d = DistSeg(x, z, ax, az, bx, bz, out float qx, out float qz);
            if (d < bestD)
            {
                bestD = d;
                double l = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)), s = Math.Sqrt((qx - ax) * (qx - ax) + (qz - az) * (qz - az));
                edge = tops[i] + (tops[j] - tops[i]) * (float)(l > 1e-6 ? s / l : 0);
            }
            if ((bz > z) != (az > z) && x < (ax - bx) * (z - bz) / (az - bz) + bx) inside = !inside;
        }
        if (!inside || bestD < 0.02f) return edge;
        // Each edge gives its two ends their share (Hormann and Floater's way, without angles)
        for (int i = 0; i < n; i++)
        {
            int j = i + 1 == n ? 0 : i + 1;
            double ax = ring[2 * i] - x, az = ring[2 * i + 1] - z, bx = ring[2 * j] - x, bz = ring[2 * j + 1] - z;
            double ra = Math.Sqrt(ax * ax + az * az), rb = Math.Sqrt(bx * bx + bz * bz), area = ax * bz - az * bx, dot = ax * bx + az * bz;
            if (Math.Abs(area) < 1e-9) continue;
            double wa = (rb - dot / ra) / area, wb = (ra - dot / rb) / area;
            sum += wa * tops[i] + wb * tops[j];
            all += wa + wb;
        }
        return Math.Abs(all) < 1e-9 ? edge : (float)(sum / all);
    }

    // The ground: dug down to the floor inside, up at the roof's top in a band round it behind its walls (the street
    // over the roof's edge), not at the entrances (their ramps, SunkRamps)
    void HallHeights()
    {
        if (hallPlans == null) return;
        foreach (HallPlan h in hallPlans)
        {
            int i0 = Math.Max(0, (int)Math.Floor(h.minx - 2f) + R), i1 = Math.Min(N - 1, (int)Math.Ceiling(h.maxx + 2f) + R);
            int j0 = Math.Max(0, (int)Math.Floor(h.minz - 2f) + R), j1 = Math.Min(N - 1, (int)Math.Ceiling(h.maxz + 2f) + R);
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int k = j * N + i;
                    float x = i - R, z = j - R;
                    if (TvTown.InPolygon(h.ring, x, z))
                    {
                        F[k] = Math.Min(F[k], FloorAt(h, x, z));
                        clear[k] = -1f;
                        if (Base(CellAt(x, z)) != WorldCell.Paved) AsphaltAt(k, 1f);
                        continue;
                    }
                    if (NearWall(h, x, z) > 1.4f) continue;
                    bool atGap = false;
                    foreach (float[] g in h.gaps)
                        if ((x - g[0]) * (x - g[0]) + (z - g[1]) * (z - g[1]) <= (g[2] / 2f + 1.6f) * (g[2] / 2f + 1.6f)) atGap = true;
                    if (atGap) continue;
                    // The street up to the roof's edge, at the map's own height there (as the roof's corners)
                    F[k] = Plain(x, z);
                    clear[k] = -1f;
                }
        }
    }

    // How far a point is from the hall's walls (its arcs; not the entrances)
    static float NearWall(HallPlan h, float x, float z)
    {
        float best = float.MaxValue;
        foreach (float[] w in h.walls)
            for (int q = 0; q + 3 < w.Length; q += 2)
                best = Math.Min(best, DistSeg(x, z, w[q], w[q + 1], w[q + 2], w[q + 3], out _, out _));
        return best;
    }

    // The ground cut straight along its walls (TvWorldBuilderSteps): the floor inside, the street outside
    void HallSteps(ref int id)
    {
        if (hallPlans == null) return;
        foreach (HallPlan h in hallPlans)
            foreach (float[] w in h.walls)
            {
                id++;
                int n = w.Length / 2;
                for (int q = 0; q + 1 < n; q++)
                    AddStep(w[q * 2], w[q * 2 + 1], w[q * 2 + 2], w[q * 2 + 3], id, true, 0, true, q > 0, q + 2 < n);
            }
    }

    // Its walls along the arcs and its roof slab over the whole hall. Each piece builds what stands on its own square.
    void HallStructures(TvColor concrete)
    {
        if (hallPlans == null) return;
        if (townBuiltMesh == null) townBuiltMesh = new TvMesh { name = "Town bridges" };
        foreach (HallPlan h in hallPlans)
        {
            foreach (float[] w in h.walls)
            {
                var mine = new List<float[]>();
                for (int q = 0; q + 3 < w.Length; q += 2)
                {
                    float[] a = { w[q], w[q + 1], HallTop(h, w[q], w[q + 1]) - 0.6f, FloorAt(h, w[q], w[q + 1]) - 0.4f }, b = { w[q + 2], w[q + 3], HallTop(h, w[q + 2], w[q + 3]) - 0.6f, FloorAt(h, w[q + 2], w[q + 3]) - 0.4f };
                    if (Inside((a[0] + b[0]) / 2f, (a[1] + b[1]) / 2f, 0f))
                    {
                        if (mine.Count == 0) mine.Add(a);
                        mine.Add(b);
                    }
                    else
                    {
                        WallRun(townBuiltMesh, mine, WallHalf, concrete);
                        mine.Clear();
                    }
                }
                WallRun(townBuiltMesh, mine, WallHalf, concrete);
            }
            // The roof over the outline whatever its shape: its top the street (RoofTop), its underside and its edge concrete
            // (A few centimetres out over the street's edge, so no thin dark crack shows between them; 2026-12-10)
            float[] r = h.ring;
            var pts = new List<(float x, float z)>();
            for (int q = 0; q + 1 < r.Length; q += 2)
                if (pts.Count == 0 || Math.Abs(pts[pts.Count - 1].x - r[q]) + Math.Abs(pts[pts.Count - 1].z - r[q + 1]) > 0.02f) pts.Add((r[q], r[q + 1]));
            while (pts.Count > 1 && Math.Abs(pts[0].x - pts[pts.Count - 1].x) + Math.Abs(pts[0].z - pts[pts.Count - 1].z) <= 0.02f) pts.RemoveAt(pts.Count - 1);
            foreach (var (a, b, c) in EarClip(pts)) RoofTop(h, a.x, a.z, b.x, b.z, c.x, c.z, concrete.Shade(1.05f));
            for (int q = 0; q + 3 < r.Length; q += 2)
            {
                float ax = r[q], az = r[q + 1], bx = r[q + 2], bz = r[q + 3];
                if (!Inside((ax + bx) / 2f, (az + bz) / 2f, 0f)) continue;
                float ta = h.tops[q / 2], tb = h.tops[q / 2 + 1];
                // The edge: a face from the underside up to the top, outward
                float ex = bx - ax, ez = bz - az, el = (float)Math.Sqrt(ex * ex + ez * ez);
                if (el < 1e-3f) continue;
                float nx = ez / el, nz = -ex / el;
                if (TvTown.InPolygon(r, (ax + bx) / 2f + nx * 0.05f, (az + bz) / 2f + nz * 0.05f)) { nx = -nx; nz = -nz; }
                // (a lip over the crack)
                {
                    int l0 = RoofLip(ax, ta, az), l1 = RoofLip(bx, tb, bz), l2 = RoofLip(bx + nx * 0.08f, tb, bz + nz * 0.08f), l3 = RoofLip(ax + nx * 0.08f, ta, az + nz * 0.08f);
                    hallRoofMesh.triangles.AddRange(new[] { l0, l1, l2, l0, l2, l3, l0, l2, l1, l0, l3, l2 });
                }
                int v0 = townBuiltMesh.Vertex(ax, ta - 0.6f, az, nx, 0f, nz, concrete), v1 = townBuiltMesh.Vertex(bx, tb - 0.6f, bz, nx, 0f, nz, concrete);
                int v2 = townBuiltMesh.Vertex(bx, tb, bz, nx, 0f, nz, concrete), v3 = townBuiltMesh.Vertex(ax, ta, az, nx, 0f, nz, concrete);
                townBuiltMesh.triangles.AddRange(new[] { v0, v1, v2, v0, v2, v3, v0, v2, v1, v0, v3, v2 });
                world.AddBlock(ax, az, bx, bz, 0.05f, ta - 0.6f, tb - 0.6f, ta, tb);
            }
        }
    }

    // The street on the roof (2026-12-08, Bergen: a smooth light grey slab, unlike the street round it): one of the
    // roof's triangles cut into the ground's own 1 m squares, each corner coloured as the ground's corners there
    // (the town's paving, its shading), drawn with the paved ground's grain (the mesh "Ground paved")
    TvMesh hallRoofMesh;

    TvMesh HallRoofMesh() => hallRoofMesh ??= new TvMesh { name = "Ground paved", castShadows = false, group = TvMesh.Near };

    int RoofLip(float x, float y, float z) => HallRoofMesh().Vertex(x, y, z, 0f, 1f, 0f, GroundColour(x, z));

    void RoofTop(HallPlan h, float cx, float cz, float ax, float az, float bx, float bz, TvColor under)
    {
        HallRoofMesh();
        float d = (az - bz) * (cx - bx) + (bx - ax) * (cz - bz);
        if (Math.Abs(d) < 1e-6f) return;
        int i0 = (int)Math.Floor(Math.Min(cx, Math.Min(ax, bx))), i1 = (int)Math.Floor(Math.Max(cx, Math.Max(ax, bx)));
        int j0 = (int)Math.Floor(Math.Min(cz, Math.Min(az, bz))), j1 = (int)Math.Floor(Math.Max(cz, Math.Max(az, bz)));
        var poly = new List<float>(16);
        var next = new List<float>(16);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                if (!Inside(i + 0.5f, j + 0.5f, 0f)) continue;
                poly.Clear();
                poly.AddRange(new[] { cx, cz, ax, az, bx, bz });
                // The triangle cut to the square (each side of it in turn)
                for (int side = 0; side < 4 && poly.Count >= 6; side++)
                {
                    next.Clear();
                    int n = poly.Count / 2;
                    for (int e = 0; e < n; e++)
                    {
                        float px = poly[2 * e], pz = poly[2 * e + 1], qx = poly[2 * ((e + 1) % n)], qz = poly[2 * ((e + 1) % n) + 1];
                        float dp = Edge(side, px, pz, i, j), dq = Edge(side, qx, qz, i, j);
                        if (dp >= 0f) { next.Add(px); next.Add(pz); }
                        if ((dp >= 0f) != (dq >= 0f))
                        {
                            float t = dp / (dp - dq);
                            next.Add(px + (qx - px) * t); next.Add(pz + (qz - pz) * t);
                        }
                    }
                    poly.Clear();
                    poly.AddRange(next);
                }
                int m = poly.Count / 2;
                if (m < 3) continue;
                var ids = new int[m];
                var low = new int[m];
                for (int v = 0; v < m; v++)
                {
                    float x = poly[2 * v], z = poly[2 * v + 1];
                    float y = HallTop(h, x, z);
                    ids[v] = hallRoofMesh.Vertex(x, y, z, 0f, 1f, 0f, GroundColour(x, z));
                    // The ceiling seen from the floor: lit concrete (it was nearly black, facing away from the light)
                    low[v] = townBuiltMesh.Vertex(x, y - 0.6f, z, 0f, 1f, 0f, under);
                }
                float cross = (poly[2] - poly[0]) * (poly[5] - poly[1]) - (poly[3] - poly[1]) * (poly[4] - poly[0]);
                for (int v = 1; v + 1 < m; v++)
                {
                    // Facing up: the same turn as Tri
                    int s = cross < 0f ? v : v + 1, t = cross < 0f ? v + 1 : v;
                    hallRoofMesh.triangles.AddRange(new[] { ids[0], ids[s], ids[t] });
                    townBuiltMesh.triangles.AddRange(new[] { low[0], low[t], low[s] });
                }
            }
    }

    // How far inside one side of the square (i, j) a point is
    static float Edge(int side, float x, float z, int i, int j) => side == 0 ? x - i : side == 1 ? i + 1 - x : side == 2 ? z - j : j + 1 - z;

    // The ground's colour at a point (its corners' colours mixed), as the street is drawn there
    TvColor GroundColour(float x, float z)
    {
        float fx = Math.Max(0f, Math.Min(N - 1.001f, x + R)), fz = Math.Max(0f, Math.Min(N - 1.001f, z + R));
        int i = (int)fx, j = (int)fz;
        float u = fx - i, v = fz - j;
        List<byte> c = groundMesh != null ? groundMesh.colors : null;
        if (c == null || c.Count < N * N * 3) return Asphalt;
        float r = 0f, g = 0f, b = 0f;
        int[] ks = { j * N + i, j * N + i + 1, (j + 1) * N + i, (j + 1) * N + i + 1 };
        float[] ws = { (1f - u) * (1f - v), u * (1f - v), (1f - u) * v, u * v };
        for (int q = 0; q < 4; q++)
        {
            r += c[ks[q] * 3] * ws[q]; g += c[ks[q] * 3 + 1] * ws[q]; b += c[ks[q] * 3 + 2] * ws[q];
        }
        return new TvColor((byte)Math.Round(r), (byte)Math.Round(g), (byte)Math.Round(b));
    }

    // A triangle facing up (or down), its normal as if level (the roof slopes little); ny: the normal's y, if not
    // the way it faces
    void Tri(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, bool up, TvColor col, float ny = 0f)
    {
        if (ny == 0f) ny = up ? 1f : -1f;
        int a = townBuiltMesh.Vertex(ax, ay, az, 0f, ny, 0f, col), b = townBuiltMesh.Vertex(bx, by, bz, 0f, ny, 0f, col), c = townBuiltMesh.Vertex(cx, cy, cz, 0f, ny, 0f, col);
        float cross = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
        // Facing up: the same turn as the railway's bed (TvWorldBuilderSunk.Railways); facing down the other way
        if ((cross < 0f) == up) townBuiltMesh.triangles.AddRange(new[] { a, b, c });
        else townBuiltMesh.triangles.AddRange(new[] { a, c, b });
    }

    // For the run-yourself world: each hall near the piece as floor, middle x, z, the roof's top there, then its
    // outline x, z, ... (closed) and after it the roof's top at each outline point
    void ExportHalls()
    {
        if (hallPlans == null) return;
        foreach (HallPlan h in hallPlans)
        {
            if (h.maxx < -R - 50f || h.minx > R + 50f || h.maxz < -R - 50f || h.minz > R + 50f) continue;
            int n = h.ring.Length / 2;
            var a = new float[4 + h.ring.Length + n];
            a[0] = h.floor; a[1] = h.cx; a[2] = h.cz; a[3] = h.midTop;
            Array.Copy(h.ring, 0, a, 4, h.ring.Length);
            Array.Copy(h.tops, 0, a, 4 + h.ring.Length, n);
            world.halls.Add(a);
        }
    }
}
