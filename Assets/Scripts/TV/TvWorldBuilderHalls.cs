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
        public float Roof => floor + TunnelRoof;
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

    // The floor: a storey under the street at its middle (the same as its entrances', FitTunnelFloors)
    void HallFloors()
    {
        if (hallPlans == null) return;
        foreach (HallPlan h in hallPlans) h.floor = Plain(h.cx, h.cz) - TunnelRoof;
    }

    // The ground: dug down to the floor inside, up at the roof's top in a band round it behind its walls (the street
    // over the roof's edge), not at the entrances (their ramps, SunkRamps)
    void HallHeights()
    {
        if (hallPlans == null) return;
        foreach (HallPlan h in hallPlans)
        {
            float roof = h.Roof;
            int i0 = Math.Max(0, (int)Math.Floor(h.minx - 2f) + R), i1 = Math.Min(N - 1, (int)Math.Ceiling(h.maxx + 2f) + R);
            int j0 = Math.Max(0, (int)Math.Floor(h.minz - 2f) + R), j1 = Math.Min(N - 1, (int)Math.Ceiling(h.maxz + 2f) + R);
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int k = j * N + i;
                    float x = i - R, z = j - R;
                    if (TvTown.InPolygon(h.ring, x, z))
                    {
                        F[k] = Math.Min(F[k], h.floor);
                        clear[k] = -1f;
                        AsphaltAt(k, 1f);
                        continue;
                    }
                    if (NearWall(h, x, z) > 1.4f) continue;
                    bool atGap = false;
                    foreach (float[] g in h.gaps)
                        if ((x - g[0]) * (x - g[0]) + (z - g[1]) * (z - g[1]) <= (g[2] / 2f + 1.6f) * (g[2] / 2f + 1.6f)) atGap = true;
                    if (atGap) continue;
                    F[k] = Math.Max(F[k], roof);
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
        TvColor dark = TvColor.Hex("#3b3936");
        foreach (HallPlan h in hallPlans)
        {
            float roof = h.Roof;
            foreach (float[] w in h.walls)
            {
                var mine = new List<float[]>();
                for (int q = 0; q + 3 < w.Length; q += 2)
                {
                    float[] a = { w[q], w[q + 1], roof - 0.6f, h.floor - 0.4f }, b = { w[q + 2], w[q + 3], roof - 0.6f, h.floor - 0.4f };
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
            // The roof: a fan of triangles from the middle to each edge of the outline, its top the street's asphalt
            // level with the ground round it, its underside dark, its edge concrete
            float[] r = h.ring;
            for (int q = 0; q + 3 < r.Length; q += 2)
            {
                float ax = r[q], az = r[q + 1], bx = r[q + 2], bz = r[q + 3];
                if (!Inside((h.cx + ax + bx) / 3f, (h.cz + az + bz) / 3f, 0f)) continue;
                Tri(h.cx, roof, h.cz, ax, roof, az, bx, roof, bz, true, Asphalt);
                Tri(h.cx, roof - 0.6f, h.cz, ax, roof - 0.6f, az, bx, roof - 0.6f, bz, false, dark);
                // The edge: a face from the underside up to the top, outward
                float ex = bx - ax, ez = bz - az, el = (float)Math.Sqrt(ex * ex + ez * ez);
                if (el < 1e-3f) continue;
                float nx = ez / el, nz = -ex / el;
                if (nx * ((ax + bx) / 2f - h.cx) + nz * ((az + bz) / 2f - h.cz) < 0f) { nx = -nx; nz = -nz; }
                int v0 = townBuiltMesh.Vertex(ax, roof - 0.6f, az, nx, 0f, nz, concrete), v1 = townBuiltMesh.Vertex(bx, roof - 0.6f, bz, nx, 0f, nz, concrete);
                int v2 = townBuiltMesh.Vertex(bx, roof, bz, nx, 0f, nz, concrete), v3 = townBuiltMesh.Vertex(ax, roof, az, nx, 0f, nz, concrete);
                townBuiltMesh.triangles.AddRange(new[] { v0, v1, v2, v0, v2, v3, v0, v2, v1, v0, v3, v2 });
            }
        }
    }

    // A flat triangle facing up (or down)
    void Tri(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, bool up, TvColor col)
    {
        float ny = up ? 1f : -1f;
        int a = townBuiltMesh.Vertex(ax, ay, az, 0f, ny, 0f, col), b = townBuiltMesh.Vertex(bx, by, bz, 0f, ny, 0f, col), c = townBuiltMesh.Vertex(cx, cy, cz, 0f, ny, 0f, col);
        float cross = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
        // Facing up: the same turn as the railway's bed (TvWorldBuilderSunk.Railways); facing down the other way
        if ((cross < 0f) == up) townBuiltMesh.triangles.AddRange(new[] { a, b, c });
        else townBuiltMesh.triangles.AddRange(new[] { a, c, b });
    }

    // For the run-yourself world: each hall near the piece as floor, rise, then its outline x, z ...
    void ExportHalls()
    {
        if (hallPlans == null) return;
        foreach (HallPlan h in hallPlans)
        {
            if (h.maxx < -R - 50f || h.minx > R + 50f || h.maxz < -R - 50f || h.minz > R + 50f) continue;
            var a = new float[h.ring.Length + 2];
            a[0] = h.floor; a[1] = TunnelRoof;
            Array.Copy(h.ring, 0, a, 2, h.ring.Length);
            world.halls.Add(a);
        }
    }
}
