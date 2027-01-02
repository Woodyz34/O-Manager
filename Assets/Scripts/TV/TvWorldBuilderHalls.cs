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
        public List<float[]> free = new List<float[]>();    // (its sides where one runs on over them on top)
        public List<float[]> street;            // (of such a floor: its sides with the same level outside)
        public bool underStreet;                // (TvTown.Hall.underStreet)
        public float rise;                      // over 0: a floor under a raised part (TvTown.Hall.rise), nothing dug down
    }
    List<HallPlan> hallPlans;
    List<HallPlan> platePlans;                  // (RunTownFloors.Plates: only the outline and its tops)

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
            var hp = new HallPlan { ring = LocalXZ(h.ring), walls = new List<float[]>(), gaps = new List<float[]>(), cx = (float)(h.cx - input.centerE), cz = (float)(h.cz - input.centerN), rise = h.rise, underStreet = h.underStreet, street = new List<float[]>() };
            if (h.street != null) foreach (float[] s in h.street) hp.street.Add(LocalXZ(s));
            if (h.free != null) foreach (float[] s in h.free) hp.free.Add(LocalXZ(s));
            foreach (float[] w in h.walls) hp.walls.Add(LocalXZ(w));
            foreach (float[] g in h.gaps) hp.gaps.Add(new[] { (float)(g[0] - input.centerE), (float)(g[1] - input.centerN), g[2], g[3], g[4] });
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
            if (h.rise > 0f)
            {
                // Its top at each corner as it lies a little in from the edge, where the ground drops
                h.midTop = AtStairs(h.cx, h.cz);
                float lowest = h.midTop;
                for (int i = 0; i < n; i++)
                {
                    float sum = 0f;
                    int all = 0;
                    for (int q = 0; q < 16; q++)
                    {
                        float x = h.ring[2 * i] + 1.1f * (float)Math.Cos(q * Math.PI / 8), z = h.ring[2 * i + 1] + 1.1f * (float)Math.Sin(q * Math.PI / 8);
                        if (TvTown.InPolygon(h.ring, x, z) && TvTown.DistToRing(h.ring, x, z) > 0.45f) { sum += AtStairs(x, z); all++; }
                    }
                    h.tops[i] = all > 0 ? sum / all : h.midTop;
                    // (a deck's plane, RunTownFloors.Decks: exactly as it lies)
                    for (int q = 0; q < 16; q++)
                    {
                        float x = h.ring[2 * i] + 0.8f * (float)Math.Cos(q * Math.PI / 8), z = h.ring[2 * i + 1] + 0.8f * (float)Math.Sin(q * Math.PI / 8);
                        if (!TvTown.InPolygon(h.ring, x, z) || !(LandingHere(x, z) is TvLanding on)) continue;
                        h.tops[i] = on.LevelAt(input.centerE + h.ring[2 * i], input.centerN + h.ring[2 * i + 1]) - baseHeight;
                        break;
                    }
                    lowest = Math.Min(lowest, h.tops[i]);
                }
                h.floor = lowest - h.rise;
                continue;
            }
            h.midTop = Plain(h.cx, h.cz);
            float low = h.midTop;
            for (int i = 0; i < n; i++)
            {
                float tx = h.ring[2 * i], tz = h.ring[2 * i + 1];
                if (h.underStreet)
                {
                    // (a little in from the edge: outside it lies the lower road)
                    float ix = h.cx - tx, iz = h.cz - tz, il = (float)Math.Sqrt(ix * ix + iz * iz);
                    if (il > 6f) { tx += ix / il * 3.5f; tz += iz / il * 3.5f; }
                }
                h.tops[i] = Plain(tx, tz);
                low = Math.Min(low, h.tops[i]);
            }
            h.floor = low - TunnelRoof;
            // (its floor is the lower road's, which runs straight in)
            if (h.underStreet)
                foreach (float[] g in h.gaps) h.floor = Math.Min(h.floor, Plain(g[0] + g[3] * 4f, g[1] + g[4] * 4f));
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
    float FloorAt(HallPlan h, float x, float z) => h.rise > 0f ? HallTop(h, x, z) - h.rise : h.underStreet ? h.floor : Math.Max(h.floor, HallTop(h, x, z) - MaxHallDepth);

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
        HallGround();
        PlateHeights();
    }

    void HallGround()
    {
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
                    if (h.rise > 0f)
                    {
                        // Out through an opening the ground runs on level; the rest keeps its own height
                        foreach (float[] g in h.gaps)
                        {
                            float dx = x - g[0], dz = z - g[1], o = dx * g[3] + dz * g[4], a = Math.Abs(dx * g[4] - dz * g[3]);
                            if (o >= -0.6f && o <= 2f && a <= g[2] / 2f + 0.4f) { F[k] = Math.Min(F[k], FloorAt(h, g[0], g[1]) + 0.1f * Math.Max(0f, o)); clear[k] = -1f; if (Base(CellAt(x, z)) != WorldCell.Paved) AsphaltAt(k, 1f); }
                        }
                        // ... and no cone of earth up to the raised part's corner outside its walls
                        foreach (float[] s in h.street)
                            for (int q = 0; q + 3 < s.Length; q += 2)
                                if (DistSeg(x, z, s[q], s[q + 1], s[q + 2], s[q + 3], out float qx, out float qz) <= 2f && StairDist(x, z) > 1f)
                                    F[k] = Math.Min(F[k], FloorAt(h, qx, qz) + 0.45f);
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

    // ---- Even places and straight stairs built exactly (RunTownFloors.Plates, Steps; 2027-01-01, Anders on Gooners University:
    // heaps of asphalt by the walls, notches by the stairs) ----
    // The ground's 1 m squares cannot follow ways 2 m wide between walls with a floor's drop beside them. So these places are
    // drawn as slabs with the map's own corners, the ground lies just under them, cut along their edges, and a runner
    // stands on them (TvWorld.plates).
    const float PlateUnder = 0.06f;

    TvLanding LandingHere(float x, float z) => input.heights?.landings?.Find(l => l.At(input.centerE + x, input.centerN + z));

    bool PlateLanding(TvLanding l) => input.town != null && input.town.plates.Count > 0 && input.town.plates.Exists(p => l.At(p.e, p.n) && input.heights.landings.Find(o => o.At(p.e, p.n)) == l);

    void PlatePlans()
    {
        platePlans = new List<HallPlan>();
        foreach (var (ring, e, n) in input.town.plates)
        {
            TvLanding on = input.heights?.landings?.Find(l => l.At(e, n));
            if (on == null) continue;
            var closed = new List<float>(ring) { ring[0], ring[1] };
            var p = new HallPlan { ring = LocalXZ(closed.ToArray()), minx = float.MaxValue, minz = float.MaxValue, maxx = float.MinValue, maxz = float.MinValue, rise = 1f };
            p.tops = new float[closed.Count / 2];
            for (int i = 0; i < p.tops.Length; i++)
            {
                p.tops[i] = on.LevelAt(closed[2 * i], closed[2 * i + 1]) - baseHeight;
                p.minx = Math.Min(p.minx, p.ring[2 * i]); p.maxx = Math.Max(p.maxx, p.ring[2 * i]);
                p.minz = Math.Min(p.minz, p.ring[2 * i + 1]); p.maxz = Math.Max(p.maxz, p.ring[2 * i + 1]);
            }
            p.midTop = on.LevelAt(e, n) - baseHeight;
            if (p.maxx > -R - 3f && p.minx < R + 3f && p.maxz > -R - 3f && p.minz < R + 3f) platePlans.Add(p);
        }
    }

    // Straight stairs of that kind: their ends' heights are the landing's they lie on
    void SolidLevels(StairPlan p, int flags)
    {
        if ((flags & TvBridges.ExactStairs) == 0) return;
        TvLanding on = LandingHere((p.lx + p.tx) / 2f, (p.lz + p.tz) / 2f);
        if (on == null) return;
        p.solid = true;
        float a = on.LevelAt(input.centerE + p.c[0], input.centerN + p.c[1]) - baseHeight, b = on.LevelAt(input.centerE + p.c[p.c.Length - 2], input.centerN + p.c[p.c.Length - 1]) - baseHeight;
        p.sign = b >= a ? 1 : -1;
        p.hLow = Math.Min(a, b);
        p.hHigh = Math.Max(a, b);
        p.atLanding[0] = p.atLanding[1] = true;
    }

    static float[] SolidRing(StairPlan p)
    {
        float[] c = p.c;
        float dx = c[2] - c[0], dz = c[3] - c[1], l = Math.Max(0.01f, (float)Math.Sqrt(dx * dx + dz * dz)), ox = -dz / l * p.half, oz = dx / l * p.half;
        return new[] { c[0] + ox, c[1] + oz, c[2] + ox, c[3] + oz, c[2] - ox, c[3] - oz, c[0] - ox, c[1] - oz, c[0] + ox, c[1] + oz };
    }

    // On a narrow way between walls built so: no lamp or bench in it
    bool OnPlate(float x, float z) => platePlans != null && platePlans.Exists(p => TvTown.InPolygon(p.ring, x, z));

    bool OnSolidStairs(float x, float z, float pad) =>
        stairPlans != null && stairPlans.Exists(s => s.solid && DistSeg(x, z, s.lx, s.lz, s.tx, s.tz, out _, out _) < s.half + pad);

    void PlateHeights()
    {
        if (input.town == null || input.town.plates.Count == 0) return;
        PlatePlans();
        void Under(float[] ring, Func<float, float, float> y, float under = PlateUnder)
        {
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    float x = i - R, z = j - R;
                    if (!TvTown.InPolygon(ring, x, z)) continue;
                    F[j * N + i] = y(x, z) - under;
                    clear[j * N + i] = -1f;
                    if (Base(CellAt(x, z)) != WorldCell.Paved) AsphaltAt(j * N + i, 1f);
                }
        }
        // (further under a ramp: at its foot the last of the ground's squares goes on up past the bend)
        foreach (HallPlan p in platePlans) Under(p.ring, (x, z) => HallTop(p, x, z), Array.Exists(p.tops, t => Math.Abs(t - p.tops[0]) > 0.3f) ? 0.5f : PlateUnder);
        if (stairPlans != null)
            foreach (StairPlan s in stairPlans)
                if (s.solid)
                    Under(SolidRing(s), (x, z) =>
                    {
                        float t = ((x - s.lx) * (s.tx - s.lx) + (z - s.lz) * (s.tz - s.lz)) / Math.Max(0.01f, s.total * s.total);
                        return s.hLow + (s.hHigh - s.hLow) * Math.Max(0f, Math.Min(1f, t));
                    });
    }

    // The ground cut along their edges
    void PlateSteps(ref int id)
    {
        if (platePlans == null) return;
        var rings = new List<float[]>();
        foreach (HallPlan p in platePlans) rings.Add(p.ring);
        if (stairPlans != null) foreach (StairPlan s in stairPlans) if (s.solid) rings.Add(SolidRing(s));
        foreach (float[] r in rings)
        {
            id++;
            for (int q = 0; q + 3 < r.Length; q += 2) AddStep(r[q], r[q + 1], r[q + 2], r[q + 3], id, true, 0, true, true, true);
        }
    }

    void PlateStructures(TvColor concrete)
    {
        if (platePlans == null) return;
        foreach (HallPlan p in platePlans)
        {
            float[] r = p.ring;
            var pts = new List<(float x, float z)>();
            for (int q = 0; q + 3 < r.Length; q += 2) pts.Add((r[q], r[q + 1]));
            foreach (var (a, b, c) in EarClip(pts))
            {
                RoofTop(p, a.x, a.z, b.x, b.z, c.x, c.z, concrete);
                world.plates.AddRange(new[] { a.x, HallTop(p, a.x, a.z), a.z, b.x, HallTop(p, b.x, b.z), b.z, c.x, HallTop(p, c.x, c.z), c.z });
            }
            for (int q = 0; q + 3 < r.Length; q += 2)
            {
                float ax = r[q], az = r[q + 1], bx = r[q + 2], bz = r[q + 3], ex = bx - ax, ez = bz - az, el = (float)Math.Sqrt(ex * ex + ez * ez);
                if (el < 1e-3f || !Inside((ax + bx) / 2f, (az + bz) / 2f, 0f)) continue;
                float nx = ez / el, nz = -ex / el, ta = p.tops[q / 2], tb = p.tops[q / 2 + 1];
                if (TvTown.InPolygon(r, (ax + bx) / 2f + nx * 0.05f, (az + bz) / 2f + nz * 0.05f)) { nx = -nx; nz = -nz; }
                int v0 = townBuiltMesh.Vertex(ax, ta - 0.6f, az, nx, 0f, nz, concrete), v1 = townBuiltMesh.Vertex(bx, tb - 0.6f, bz, nx, 0f, nz, concrete);
                int v2 = townBuiltMesh.Vertex(bx, tb, bz, nx, 0f, nz, concrete), v3 = townBuiltMesh.Vertex(ax, ta, az, nx, 0f, nz, concrete);
                townBuiltMesh.triangles.AddRange(new[] { v0, v1, v2, v0, v2, v3, v0, v2, v1, v0, v3, v2 });
            }
        }
    }

    // A door in a house's wall with one of those places or stairs right before it, or one that the ground there stands high
    // over: none (2027-01-01, Anders: the step of a door lay in the stairs, a door's roof in the ramp)
    bool DoorShut(float x, float z, float nx, float nz, float foot)
    {
        if (input.town == null || input.town.plates.Count == 0) return false;
        foreach (float d in new[] { 0.5f, 1.2f })
            if (LandingHere(x + nx * d, z + nz * d) is TvLanding l)
            {
                if (Math.Abs(l.LevelAt(input.centerE + x + nx * d, input.centerN + z + nz * d) - baseHeight - foot) > 0.8f) return true;
                if (stairPlans != null && stairPlans.Exists(s => s.solid && TvTown.InPolygon(SolidRing(s), x + nx * d, z + nz * d))) return true;
            }
        return false;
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
        PlateSteps(ref id);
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
                    int l0 = RoofLip(ax, ta, az, h), l1 = RoofLip(bx, tb, bz, h), l2 = RoofLip(bx + nx * 0.08f, tb, bz + nz * 0.08f, h), l3 = RoofLip(ax + nx * 0.08f, ta, az + nz * 0.08f, h);
                    hallRoofMesh.triangles.AddRange(new[] { l0, l1, l2, l0, l2, l3, l0, l2, l1, l0, l3, l2 });
                }
                int v0 = townBuiltMesh.Vertex(ax, ta - 0.6f, az, nx, 0f, nz, concrete), v1 = townBuiltMesh.Vertex(bx, tb - 0.6f, bz, nx, 0f, nz, concrete);
                int v2 = townBuiltMesh.Vertex(bx, tb, bz, nx, 0f, nz, concrete), v3 = townBuiltMesh.Vertex(ax, ta, az, nx, 0f, nz, concrete);
                townBuiltMesh.triangles.AddRange(new[] { v0, v1, v2, v0, v2, v3, v0, v2, v1, v0, v3, v2 });
                world.AddBlock(ax, az, bx, bz, 0.05f, ta - 0.6f, tb - 0.6f, ta, tb);
            }
            if (h.rise > 0f) OpeningRails(h, concrete);
        }
        PlateStructures(concrete);
        DeckEdges();
    }

    // A railing on top along each opening with a drop under it (not where the top runs on level outside: the deck by stairs)
    void OpeningRails(HallPlan h, TvColor concrete)
    {
        var rail = new TvColor(58, 60, 64);
        foreach (float[] g in h.gaps)
        {
            float top = HallTop(h, g[0], g[1]), x = g[0] - g[3] * 0.15f, z = g[1] - g[4] * 0.15f, half = g[2] / 2f + 0.1f;
            if (!Inside(x, z, 0f)) continue;
            var b = new TvShapeBuilder(random);
            b.Box(-half, 0f, -0.12f, half, 0.18f, 0.12f, concrete);
            for (float o = -half + 0.06f; o <= half; o += Math.Max(0.5f, (2f * half - 0.12f) / Math.Max(1f, (float)Math.Round(2f * half / 1.5f)))) b.Box(o - 0.03f, 0.18f, -0.03f, o + 0.03f, 1.1f, 0.03f, rail);
            b.Box(-half, 1.05f, -0.04f, half, 1.12f, 0.04f, rail);
            b.Box(-half, 0.62f, -0.025f, half, 0.67f, 0.025f, rail);
            // (along the opening: x across its way out)
            float ax = g[4], az = -g[3];
            townBuiltMesh.Add(b.Done(), x, top, z, 1f, 1f, 1f, (float)Math.Atan2(-az, ax));
            world.AddBlock(x - ax * half, z - az * half, x + ax * half, z + az * half, 0.12f, top, top, top + 1.12f, top + 1.12f);
        }
        // ... and along its walls with the street below on the other side (2027-01-01, Anders: "saknas det räcke")
        foreach (float[] w in h.walls)
            for (int q = 0; q + 3 < w.Length; q += 2)
            {
                float ax = w[q], az = w[q + 1], bx = w[q + 2], bz = w[q + 3], mx = (ax + bx) / 2f, mz = (az + bz) / 2f, len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                bool On(List<float[]> sides)
                {
                    foreach (float[] s in sides)
                        for (int k = 0; k + 3 < s.Length; k += 2) if (DistSeg(mx, mz, s[k], s[k + 1], s[k + 2], s[k + 3], out _, out _) < 0.4f) return true;
                    return false;
                }
                if (len < 0.5f || !On(h.street) || On(h.free) || !Inside(mx, mz, 0f)) continue;
                float ux = (bx - ax) / len, uz = (bz - az) / len, ix = -uz, iz = ux;
                if (!TvTown.InPolygon(h.ring, mx + ix * 0.3f, mz + iz * 0.3f)) { ix = -ix; iz = -iz; }
                ax += ix * 0.15f; az += iz * 0.15f; bx += ix * 0.15f; bz += iz * 0.15f;
                float ya = HallTop(h, ax, az), yb = HallTop(h, bx, bz);
                DeckRail(ax, az, ya, bx, bz, yb, rail);
            }
    }

    void DeckRail(float ax, float az, float ya, float bx, float bz, float yb, TvColor rail)
    {
        float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)), ux = (bx - ax) / len, uz = (bz - az) / len;
        var b = new TvShapeBuilder(random);
        int posts = Math.Max(1, (int)Math.Round(len / 1.5f));
        for (int k = 0; k < posts; k++)
        {
            float s = len * k / posts, t = len * (k + 1) / posts, ys = (yb - ya) * k / posts, yt = (yb - ya) * (k + 1) / posts;
            b.Limb(ux * s, ys, uz * s, ux * s, ys + 1.1f, uz * s, 0.03f, 0.03f, 5, rail);
            if (k == posts - 1) b.Limb(ux * t, yt, uz * t, ux * t, yt + 1.1f, uz * t, 0.03f, 0.03f, 5, rail);
            b.Limb(ux * s, ys + 1.1f, uz * s, ux * t, yt + 1.1f, uz * t, 0.035f, 0.035f, 5, rail);
            b.Limb(ux * s, ys + 0.62f, uz * s, ux * t, yt + 0.62f, uz * t, 0.02f, 0.02f, 4, rail);
        }
        townBuiltMesh.Add(b.Done(), ax, ya, az, 1f, 1f, 1f, 0f);
        world.AddBlock(ax, az, bx, bz, 0.1f, ya, yb, ya + 1.12f, yb + 1.12f);
    }

    // The edges of decks with a railing of their own (TvTown.deckEdges): the railing, a kerb under it and the wall down
    void DeckEdges()
    {
        if (input.town == null) return;
        foreach (float[] g in input.town.deckEdges)
        {
            float[] p = LocalXZ(g);
            if (!Inside((p[0] + p[2]) / 2f, (p[1] + p[3]) / 2f, 0f) || input.heights == null) continue;
            float len = (float)Math.Sqrt((p[2] - p[0]) * (p[2] - p[0]) + (p[3] - p[1]) * (p[3] - p[1]));
            float ux = (p[2] - p[0]) / len, uz = (p[3] - p[1]) / len;
            // (the deck's side: where its plane is)
            float ix = -uz, iz = ux;
            TvLanding On(float s) => input.heights.Sloping(input.centerE + (p[0] + p[2]) / 2f + ix * s, input.centerN + (p[1] + p[3]) / 2f + iz * s);
            TvLanding deck = On(1f), other = On(-1f);
            if (deck == null || other != null && other.LevelAt(g[0], g[1]) > deck.LevelAt(g[0], g[1])) { ix = -ix; iz = -iz; deck = other; }
            if (deck == null) continue;
            float ya = deck.LevelAt(g[0], g[1]) - baseHeight, yb = deck.LevelAt(g[2], g[3]) - baseHeight;
            TvColor concrete = TvColor.Hex("#b9b6ae");
            for (float s = 0f; s < len - 0.01f; s += 1f)
            {
                float e = Math.Min(len, s + 1f), y0 = Lerp(ya, yb, s / len), y1 = Lerp(ya, yb, e / len);
                float x0 = p[0] + ux * s, z0 = p[1] + uz * s, x1 = p[0] + ux * e, z1 = p[1] + uz * e;
                Box4(x0, z0, x1, z1, Math.Min(y0, y1) - 4.6f, y0 + 0.12f, y1 + 0.12f);
            }
            void Box4(float x0, float z0, float x1, float z1, float foot, float t0, float t1)
            {
                const float W = 0.17f;
                float ax = x0 + ix * W, az = z0 + iz * W, bx = x1 + ix * W, bz = z1 + iz * W, cx = x1 - ix * W, cz = z1 - iz * W, dx = x0 - ix * W, dz = z0 - iz * W;
                Face(townBuiltMesh, ax, t0, az, bx, t1, bz, cx, t1, cz, dx, t0, dz, 0f, 1f, 0f, concrete.Shade(1.05f));
                Face(townBuiltMesh, ax, foot, az, bx, foot, bz, bx, t1, bz, ax, t0, az, ix, 0f, iz, concrete);
                Face(townBuiltMesh, dx, foot, dz, cx, foot, cz, cx, t1, cz, dx, t0, dz, -ix, 0f, -iz, concrete);
                Face(townBuiltMesh, ax, foot, az, dx, foot, dz, dx, t0, dz, ax, t0, az, -ux, 0f, -uz, concrete);
                Face(townBuiltMesh, bx, foot, bz, cx, foot, cz, cx, t1, cz, bx, t1, bz, ux, 0f, uz, concrete);
            }
            world.AddBlock(p[0], p[1], p[2], p[3], 0.17f, ya - 4.6f, yb - 4.6f, ya + 0.12f, yb + 0.12f);
            DeckRail(p[0], p[1], ya + 0.1f, p[2], p[3], yb + 0.1f, TvColor.Hex("#2a2b2d"));
        }
    }

    // The street on the roof (2026-12-08, Bergen: a smooth light grey slab, unlike the street round it): one of the
    // roof's triangles cut into the ground's own 1 m squares, each corner coloured as the ground's corners there
    // (the town's paving, its shading), drawn with the paved ground's grain (the mesh "Ground paved")
    TvMesh hallRoofMesh;

    TvMesh HallRoofMesh() => hallRoofMesh ??= new TvMesh { name = "Ground paved", castShadows = false, group = TvMesh.Near };

    // The land over a tunnel through a hill (HillLid), drawn as the ground round it
    TvMesh lidMesh;
    TvMesh LidMesh() => lidMesh ??= new TvMesh { name = "Ground", castShadows = false, group = TvMesh.Near };

    int RoofLip(float x, float y, float z, HallPlan h = null) => HallRoofMesh().Vertex(x, y, z, 0f, 1f, 0f, GroundColour(x, z, h));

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
                    ids[v] = hallRoofMesh.Vertex(x, y, z, 0f, 1f, 0f, GroundColour(x, z, h));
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
    // (on a raised part of a town, RunTownFloors: of its own paving only, not of the green bed below its edge)
    TvColor GroundColour(float x, float z, HallPlan h = null)
    {
        float fx = Math.Max(0f, Math.Min(N - 1.001f, x + R)), fz = Math.Max(0f, Math.Min(N - 1.001f, z + R));
        int i = (int)fx, j = (int)fz;
        float u = fx - i, v = fz - j;
        List<byte> c = groundMesh != null ? groundMesh.colors : null;
        if (c == null || c.Count < N * N * 3) return Asphalt;
        float r = 0f, g = 0f, b = 0f;
        int[] ks = { j * N + i, j * N + i + 1, (j + 1) * N + i, (j + 1) * N + i + 1 };
        float[] ws = { (1f - u) * (1f - v), u * (1f - v), (1f - u) * v, u * v };
        if (h != null && h.rise > 0f)
        {
            float sum = 0f;
            for (int q = 0; q < 4; q++) { if (!TvTown.InPolygon(h.ring, ks[q] % N - R, ks[q] / N - R)) ws[q] = 0f; sum += ws[q]; }
            if (sum < 0.01f) return Asphalt;
            for (int q = 0; q < 4; q++) ws[q] /= sum;
        }
        for (int q = 0; q < 4; q++)
        {
            r += c[ks[q] * 3] * ws[q]; g += c[ks[q] * 3 + 1] * ws[q]; b += c[ks[q] * 3 + 2] * ws[q];
        }
        // (the floor over a raised one is paved: no green from the beds beside it)
        if (h != null && h.rise > 0f && g > r + 6f && g > b + 6f) return Asphalt;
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
