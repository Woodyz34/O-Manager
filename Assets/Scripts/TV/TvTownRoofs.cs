using System;
using System.Collections.Generic;

// The roofs of the town houses (2026-12-22, Anders: finer houses). Before, only a house with exactly four corners got a
// pitched roof and every other house a flat one, so from above and from a distance the town was a sheet of roofing felt.
// Now any outline gets one: the walls' lines move in at the pace of the slope (a "straight skeleton"), each line's track
// is its slope of the roof, and where they meet are the ridges, hips and valleys. A wall against a neighbour does not
// move, so there the roof ends in a gable against the neighbour's and a row of houses gets one long ridge along the
// street. A deep house's roof stops at a height and is flat on top, as on real city blocks.
public partial class TvWorldBuilder
{
    // Whether the house gets a sloping roof
    bool Pitched(HouseOutline o)
    {
        if (o.rings.Count != 1 || o.kind == TvCityShapes.Kind.Hall || o.kind == TvCityShapes.Kind.School) return false;
        if (o.kind == TvCityShapes.Kind.Apartments && o.look % 3 == 1) return false;
        if (o.roof == null && !o.roofTried)
        {
            o.roofTried = true;
            o.roof = RoofOf(o);
        }
        return o.roof != null;
    }

    // A piece of roof: a strip of one wall's slope between two moments of the lines' way in (heights over the eaves)
    struct RoofStrip
    {
        public int edge;
        public float ax, az, bx, bz, ha;       // the lower side, a to b along the wall
        public float cx, cz, dx, dz, hc;       // the upper side, c over b and d over a
    }

    class RoofShape
    {
        public readonly List<RoofStrip> strips = new List<RoofStrip>();
        public readonly List<List<(float x, float z)>> decks = new List<List<(float x, float z)>>();
        public readonly List<(float ax, float az, float bx, float bz, float nx, float nz, bool gable)> edges = new List<(float, float, float, float, float, float, bool)>();
        public float slope, deckAt, over, face = -0.999f;      // (face: how nearly face to face two walls are to meet in a ridge)
    }

    struct RoofCorner
    {
        public double x, z, vx, vz;
        public int edge;            // the wall that starts here
    }

    RoofShape RoofOf(HouseOutline o)
    {
        // Where two things happen at the very same moment on the way in (the legs of an L just as wide as each other) the
        // lines can come out wrong: then once more with the corners a few centimetres off, and last without the
        // smallest notches, which the eaves hide. Flat only when nothing of that gives a roof.
        List<(float x, float z)> corners = Corners(o.rings[0]);
        for (int go = 0; go < 10; go++)
        {
            var q = corners;
            if (go > 0 && Math.Abs(o.area) > 600f && !IsLandmark(o)) break;      // (a big one is as well flat)
            if (go >= 7)
            {
                if (corners.Count < 5) break;
                q = new List<(float x, float z)>(corners) { corners[0] };
                q = StraightenLoop(q, go == 7 ? 0.15f : go == 8 ? 0.3f : 0.5f);
                q.RemoveAt(q.Count - 1);
                if (q.Count == corners.Count) continue;
            }
            else if (go > 0)
            {
                q = new List<(float x, float z)>(corners);
                for (int i = 0; i < q.Count; i++) q[i] = (q[i].x + (TvRandom.Hash(i, go) - 0.5f) * 0.05f, q[i].z + (TvRandom.Hash(i + 50, go) - 0.5f) * 0.05f);
            }
            RoofShape shape = RoofOver(o, q, go % 3 == 0 ? -0.999f : go % 3 == 1 ? -0.99f : -0.99999f);
            if (shape != null) return shape;
        }
        return null;
    }

    RoofShape RoofOver(HouseOutline o, List<(float x, float z)> q, float face)
    {
        int n = q.Count;
        if (n < 3 || n > 40) return null;
        var shape = new RoofShape { face = face };
        int k0 = (o.look % 60 + 60) % 60;
        float area = Math.Abs(o.area);
        shape.slope = Old ? 0.42f : o.kind == TvCityShapes.Kind.Villa ? 0.62f + 0.05f * (k0 % 5) : o.kind == TvCityShapes.Kind.Apartments ? 0.40f : 0.70f + 0.06f * (k0 % 4);
        float most = (Old ? 2.6f : o.row ? 2.8f : o.kind == TvCityShapes.Kind.Apartments ? 2.6f : 4.4f) / shape.slope;
        if (IsLandmark(o))
        {
            shape.slope = Old ? 0.5f : o.kind == TvCityShapes.Kind.Church ? 1.1f : 0.6f;
            most = (o.kind == TvCityShapes.Kind.Church ? 9f : 5f) / shape.slope;
        }
        shape.over = 0.32f;
        // A villa and some town houses end in gables towards their short sides, the others in hips
        bool gables = o.kind == TvCityShapes.Kind.Church || o.kind != TvCityShapes.Kind.TownHall && (o.kind == TvCityShapes.Kind.Villa ? k0 % 4 != 0 : !Old && k0 % 3 == 0);
        for (int i = 0; i < n; i++)
        {
            var a = q[i]; var b = q[(i + 1) % n];
            float dx = b.x - a.x, dz = b.z - a.z, l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (l < 0.05f) return null;
            shape.edges.Add((a.x, a.z, b.x, b.z, dz / l, -dx / l, SharedShare(o, a, b) > 0.5f));
        }
        if (gables && n == 4)
        {
            float l0 = Length(shape.edges[0]) + Length(shape.edges[2]), l1 = Length(shape.edges[1]) + Length(shape.edges[3]);
            int g = l0 <= l1 ? 0 : 1;
            for (int i = g; i < 4; i += 2) { var e = shape.edges[i]; e.gable = true; shape.edges[i] = e; }
        }
        // A wall that goes almost straight on into the next cannot stand still while the next one moves
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < n; i++)
            {
                var e = shape.edges[i];
                if (!e.gable) continue;
                foreach (int j in new[] { (i + 1) % n, (i + n - 1) % n })
                {
                    var f = shape.edges[j];
                    float turn = Math.Abs(e.nx * f.nz - e.nz * f.nx);
                    if (!f.gable && turn < 0.5f) { e.gable = false; shape.edges[i] = e; }
                }
            }
        int still = 0;
        foreach (var e in shape.edges) if (e.gable) still++;
        if (still == n) return null;                    // shut in on all sides: flat
        if (!Shrink(shape, most)) return null;
        // The strips and the flat top together cover the house (and its eaves) exactly, or something went wrong
        double want = 0, got = 0;
        for (int i = 0; i < n; i++) want += ((double)q[i].x * q[(i + 1) % n].z - (double)q[(i + 1) % n].x * q[i].z) / 2.0;
        want += OverhangArea(shape);
        foreach (var s in shape.strips) got += Math.Abs((s.cx - s.ax) * (s.dz - s.bz) - (s.cz - s.az) * (s.dx - s.bx)) / 2.0;
        foreach (var d in shape.decks) { double a = 0; for (int i = 0; i < d.Count; i++) { var p = d[i]; var r = d[(i + 1) % d.Count]; a += p.x * r.z - r.x * p.z; } got += Math.Abs(a) / 2.0; }
        if (Math.Abs(got - want) > 0.02 * want + 0.3) return null;
        return shape;
    }

    static float Length((float ax, float az, float bx, float bz, float nx, float nz, bool gable) e) => (float)Math.Sqrt((e.bx - e.ax) * (e.bx - e.ax) + (e.bz - e.az) * (e.bz - e.az));

    double OverhangArea(RoofShape s)
    {
        double a = 0;
        foreach (var t in s.strips) if (t.ha < 0f) a += Math.Abs((t.cx - t.ax) * (t.dz - t.bz) - (t.cz - t.az) * (t.dx - t.bx)) / 2.0;
        return a;
    }

    // The way a corner between two walls moves when each wall moves in at its own pace (1, or 0 for a gable)
    static bool Speed(RoofShape s, int before, int after, out double vx, out double vz)
    {
        var a = s.edges[before]; var b = s.edges[after];
        double pa = a.gable ? 0 : -1, pb = b.gable ? 0 : -1;   // along the outward normals
        double det = (double)a.nx * b.nz - (double)a.nz * b.nx;
        if (Math.Abs(det) < 1e-3)
        {
            // Straight on: with the wall; two walls that meet face to face have closed on each other
            vx = pa * a.nx; vz = pa * a.nz;
            return (double)a.nx * b.nx + (double)a.nz * b.nz > 0 && pa == pb;
        }
        vx = (pa * b.nz - pb * a.nz) / det;
        vz = (a.nx * pb - b.nx * pa) / det;
        return true;
    }

    static bool SetSpeeds(RoofShape s, List<RoofCorner> loop)
    {
        for (int i = 0; i < loop.Count; i++)
        {
            var c = loop[i];
            if (!Speed(s, loop[(i + loop.Count - 1) % loop.Count].edge, c.edge, out c.vx, out c.vz)) return false;
            loop[i] = c;
        }
        return true;
    }

    static double LoopArea(List<RoofCorner> l)
    {
        double a = 0;
        for (int i = 0; i < l.Count; i++) { var p = l[i]; var q = l[(i + 1) % l.Count]; a += p.x * q.z - q.x * p.z; }
        return a / 2;
    }

    // Moves the walls' lines in until nothing is left (or `most` metres), writing down each line's track
    static bool Shrink(RoofShape s, float most)
    {
        int n = s.edges.Count;
        var start = new List<RoofCorner>();
        for (int i = 0; i < n; i++) start.Add(new RoofCorner { x = s.edges[i].ax, z = s.edges[i].az, edge = i });
        if (LoopArea(start) <= 0 || !SetSpeeds(s, start)) return false;
        foreach (var c in start) if (c.vx * c.vx + c.vz * c.vz > 60) return false;     // a needle of a corner
        // The eaves first: out over the street
        for (int i = 0; i < n; i++)
        {
            if (s.edges[i].gable) continue;
            var a = start[i]; var b = start[(i + 1) % n];
            Strip(s, i, a.x - a.vx * s.over, a.z - a.vz * s.over, b.x - b.vx * s.over, b.z - b.vz * s.over, -s.over, b.x, b.z, a.x, a.z, 0);
        }
        var loops = new List<(List<RoofCorner> c, double t)> { (start, 0) };
        int guard = 0;
        while (loops.Count > 0)
        {
            if (guard++ > 400) return false;
            var (loop, t0) = loops[loops.Count - 1];
            loops.RemoveAt(loops.Count - 1);
            int m = loop.Count;
            if (m < 3 || LoopArea(loop) < 0.02) continue;
            if (t0 >= most - 1e-4) { AddDeck(s, loop); s.deckAt = (float)t0; continue; }
            // The next thing to happen: a wall shrinks to nothing, or an inward corner runs into a wall across from it
            double next = most - t0;
            int split = -1, into = -1;
            for (int i = 0; i < m; i++)
            {
                var a = loop[i]; var b = loop[(i + 1) % m];
                var e = s.edges[a.edge];
                double ux = -e.nz, uz = e.nx;     // along the wall, a to b
                double len = (b.x - a.x) * ux + (b.z - a.z) * uz, pace = (b.vx - a.vx) * ux + (b.vz - a.vz) * uz;
                if (pace < -1e-9)
                {
                    double at = -len / pace;
                    if (at < next) { next = Math.Max(0, at); split = -1; }
                }
            }
            for (int i = 0; i < m; i++)
            {
                var v = loop[i];
                var p = s.edges[loop[(i + m - 1) % m].edge]; var e0 = s.edges[v.edge];
                if ((double)-p.nz * e0.nx - (double)p.nx * -e0.nz >= -1e-3) continue;     // turns in only
                for (int j = 0; j < m; j++)
                {
                    if (j == i || (j + 1) % m == i) continue;
                    var a = loop[j]; var b = loop[(j + 1) % m];
                    var e = s.edges[a.edge];
                    double dist = -((v.x - a.x) * e.nx + (v.z - a.z) * e.nz);             // in from the wall
                    double pace = -(v.vx * e.nx + v.vz * e.nz) - (e.gable ? 0 : 1);
                    if (pace > -1e-9 || dist < -1e-6) continue;
                    double at = dist / -pace;
                    if (at >= next - 1e-9 || at < 1e-7) continue;
                    double x = v.x + v.vx * at, z = v.z + v.vz * at;
                    double ax = a.x + a.vx * at, az = a.z + a.vz * at, bx = b.x + b.vx * at, bz = b.z + b.vz * at;
                    double ux = -e.nz, uz = e.nx, f0 = (x - ax) * ux + (z - az) * uz, f1 = (bx - x) * ux + (bz - z) * uz;
                    if (f0 < 1e-4 || f1 < 1e-4) continue;
                    next = at; split = i; into = j;
                }
            }
            // On to it: every wall's strip
            var moved = new List<RoofCorner>(m);
            foreach (var c in loop) { var d = c; d.x += c.vx * next; d.z += c.vz * next; moved.Add(d); }
            if (next > 1e-6)
                for (int i = 0; i < m; i++)
                    Strip(s, loop[i].edge, loop[i].x, loop[i].z, loop[(i + 1) % m].x, loop[(i + 1) % m].z, t0, moved[(i + 1) % m].x, moved[(i + 1) % m].z, moved[i].x, moved[i].z, t0 + next);
            double t1 = t0 + next;
            if (split >= 0)
            {
                // Cut in two where the corner met the wall
                var one = new List<RoofCorner>(); var two = new List<RoofCorner>();
                var cut = moved[split];
                for (int i = split; ; i = (i + 1) % m) { one.Add(moved[i]); if (i == into) break; }
                // (one: from the corner on to the wall it met, which now ends at the corner)
                two.Add(new RoofCorner { x = cut.x, z = cut.z, edge = moved[into].edge });
                for (int i = (into + 1) % m; i != split; i = (i + 1) % m) two.Add(moved[i]);
                foreach (var half in new[] { one, two }) if (!Push(s, loops, half, t1, most)) return false;
            }
            else if (!Push(s, loops, moved, t1, most)) return false;
        }
        return true;
    }

    // A loop back on the pile, without the walls that have shrunk to nothing
    static bool Push(RoofShape s, List<(List<RoofCorner> c, double t)> loops, List<RoofCorner> loop, double t, double most)
    {
        bool again = true;
        while (again && loop.Count >= 3)
        {
            again = false;
            for (int i = 0; i < loop.Count; i++)
            {
                var a = loop[i]; var b = loop[(i + 1) % loop.Count];
                double dx = b.x - a.x, dz = b.z - a.z;
                if (dx * dx + dz * dz > 1e-6) continue;
                // the wall from a to b is gone: b takes a's place
                loop.RemoveAt(i);
                again = true;
                break;
            }
            // Two walls face to face have met in a ridge with the end wall between them gone (the narrower leg of an L):
            // the loop runs out along that ridge and back. Back to where the shorter of the two ends; the roof stopped
            // here and was made flat (2027-01-01: every third villa, once they had the map's own corners)
            for (int i = 0; i < loop.Count && !again && loop.Count >= 3; i++)
            {
                int ip = (i + loop.Count - 1) % loop.Count, iq = (i + 1) % loop.Count;
                var p = loop[ip]; var v = loop[i]; var q = loop[iq];
                var e0 = s.edges[p.edge]; var e1 = s.edges[v.edge];
                if (e0.nx * e1.nx + e0.nz * e1.nz > s.face) continue;
                double lp = (p.x - v.x) * (p.x - v.x) + (p.z - v.z) * (p.z - v.z), lq = (q.x - v.x) * (q.x - v.x) + (q.z - v.z) * (q.z - v.z);
                if (lp <= lq) { p.edge = v.edge; loop[ip] = p; }
                loop.RemoveAt(i);
                again = true;
            }
        }
        if (loop.Count < 3 || LoopArea(loop) < 0.02) return true;
        if (t < most - 1e-4 && !SetSpeeds(s, loop))
        {
            // Two walls that run the same way (or face to face) next to each other: join them, or stop here with a flat top
            AddDeck(s, loop);
            s.deckAt = (float)t;
            return LoopArea(loop) < 3.0;
        }
        foreach (var c in loop) if (c.vx * c.vx + c.vz * c.vz > 2500) return LoopArea(loop) < 0.5;
        loops.Add((loop, t));
        return true;
    }

    static void AddDeck(RoofShape s, List<RoofCorner> loop)
    {
        var d = new List<(float x, float z)>();
        foreach (var c in loop) d.Add(((float)c.x, (float)c.z));
        s.decks.Add(d);
    }

    static void Strip(RoofShape s, int edge, double ax, double az, double bx, double bz, double ta, double cx, double cz, double dx, double dz, double tc)
    {
        s.strips.Add(new RoofStrip { edge = edge, ax = (float)ax, az = (float)az, bx = (float)bx, bz = (float)bz, ha = (float)ta, cx = (float)cx, cz = (float)cz, dx = (float)dx, dz = (float)dz, hc = (float)tc });
    }

    // What the roof is covered with
    (int tile, TvColor color) RoofLook(HouseOutline o)
    {
        int k = (o.look % 420 + 420) % 420;
        if (IsLandmark(o) && !Old) return o.kind == TvCityShapes.Kind.Church ? (TvTownAtlas.Slate, TvColor.Hex("#565a5e")) : (TvTownAtlas.SeamMetal, Verdigris);
        if (Old) return (TvTownAtlas.BarrelTiles, o.colour.roof.Lerp(TvColor.Hex("#a9775c"), 0.7f));
        TvColor[] clay = { TvColor.Hex("#96604c"), TvColor.Hex("#a36c55"), TvColor.Hex("#82503f"), TvColor.Hex("#575350"), TvColor.Hex("#8c6251") };
        TvColor[] sheet = { TvColor.Hex("#76928a"), TvColor.Hex("#4b5054"), TvColor.Hex("#8a8f91"), TvColor.Hex("#704339"), TvColor.Hex("#3a3d40") };
        if (o.kind == TvCityShapes.Kind.Villa || o.row) return (TvTownAtlas.Pantiles, clay[k % 5]);
        if (o.kind == TvCityShapes.Kind.Apartments) return k % 2 == 0 ? (TvTownAtlas.SeamMetal, sheet[k / 2 % 5]) : (TvTownAtlas.Pantiles, clay[k % 5]);
        switch (k % 7)
        {
            case 0: case 3: return (TvTownAtlas.SeamMetal, sheet[k / 7 % 5]);
            case 5: return (TvTownAtlas.Slate, TvColor.Hex("#6b7278"));
            default: return (TvTownAtlas.Pantiles, clay[k / 7 % 5]);
        }
    }

    void SlopedRoof(TvMesh m, HouseOutline o, int detail, HouseOutline[] all)
    {
        RoofShape s = o.roof;
        var look = RoofLook(o);
        var wall = WallLook(o);
        float eave = o.top + 0.02f, slope = s.slope, down = 1f / (float)Math.Sqrt(1f + slope * slope);
        foreach (RoofStrip p in s.strips)
        {
            var e = s.edges[p.edge];
            float y0 = eave + p.ha * slope, y1 = eave + p.hc * slope;
            bool noTop = Math.Abs(p.cx - p.dx) + Math.Abs(p.cz - p.dz) < 0.005f, noFoot = Math.Abs(p.bx - p.ax) + Math.Abs(p.bz - p.az) < 0.005f;
            if (noTop && noFoot) continue;
            if (e.gable)
            {
                // The wall under the roof's end
                PaintOn(wall.tile);
                if (noTop) Tri(m, p.ax, y0, p.az, p.bx, y0, p.bz, p.cx, y1, p.cz, e.nx, 0f, e.nz, wall.color);
                else Face(m, p.ax, y0, p.az, p.bx, y0, p.bz, p.cx, y1, p.cz, p.dx, y1, p.dz, e.nx, 0f, e.nz, wall.color);
                PaintOff();
                // (not towards a neighbour: the roofs meet there)
                if (detail > 0 && SharedShare(o, (e.ax, e.az), (e.bx, e.bz)) < 0.02f)
                {
                    Verge(m, o, s, e.nx, e.nz, p.ax, y0, p.az, p.dx, y1, p.dz, p.ha <= 0.001f, slope, look.tile, look.color);
                    Verge(m, o, s, e.nx, e.nz, p.bx, y0, p.bz, p.cx, y1, p.cz, p.ha <= 0.001f, slope, look.tile, look.color);
                }
                continue;
            }
            if (detail == 0 && p.ha < 0f) continue;       // far away: no eaves
            PaintOn(look.tile);
            float nx = e.nx * slope * down, nz = e.nz * slope * down;
            if (noTop) Tri(m, p.ax, y0, p.az, p.bx, y0, p.bz, p.cx, y1, p.cz, nx, down, nz, look.color);
            else if (noFoot) Tri(m, p.ax, y0, p.az, p.cx, y1, p.cz, p.dx, y1, p.dz, nx, down, nz, look.color);
            else Face(m, p.ax, y0, p.az, p.bx, y0, p.bz, p.cx, y1, p.cz, p.dx, y1, p.dz, nx, down, nz, look.color);
            PaintOff();
            if (p.ha < 0f)
            {
                // The eaves' underside, and the gutter along their edge
                TvColor soffit = o.colour.band;
                Face(m, p.ax, y0 - 0.02f, p.az, p.bx, y0 - 0.02f, p.bz, p.cx, y0 - 0.02f, p.cz, p.dx, y0 - 0.02f, p.dz, 0f, -1f, 0f, soffit);
                Face(m, p.ax, y0 - 0.1f, p.az, p.bx, y0 - 0.1f, p.bz, p.bx, y0 + 0.03f, p.bz, p.ax, y0 + 0.03f, p.az, e.nx, 0f, e.nz, detail > 1 ? soffit : Zinc);
                if (detail > 1) Gutter(m, p.ax, p.az, p.bx, p.bz, e.nx, e.nz, y0 - 0.02f, GutterColour(o));
            }
        }
        foreach (var d in s.decks)
        {
            PaintOn(look.tile == TvTownAtlas.SeamMetal ? TvTownAtlas.SeamMetal : TvTownAtlas.Felt);
            float y = eave + s.deckAt * slope;
            TvColor c = look.tile == TvTownAtlas.SeamMetal ? look.color : TvColor.Hex("#5c5f60");
            foreach (var (a, b, q) in EarClip(d)) Tri(m, a.x, y, a.z, b.x, y, b.z, q.x, y, q.z, 0f, 1f, 0f, c);
            PaintOff();
        }
        if (detail == 0) return;
        if (!IsLandmark(o)) RoofThings(m, o, s, look.tile, look.color, detail);
    }

    // A half-round gutter hung along the eaves: its outside in three faces, its dark inside seen from above
    static void Gutter(TvMesh m, float ax, float az, float bx, float bz, float nx, float nz, float top, TvColor c)
    {
        const float Wide = 0.13f, Deep = 0.09f;
        float o0 = 0.03f, o1 = Wide * 0.75f, y1 = top - Deep, y0 = top - Deep * 0.7f;
        void Side(float d0, float h0, float d1, float h1, float ox, float oy, TvColor k) =>
            Face(m, ax + nx * d0, h0, az + nz * d0, bx + nx * d0, h0, bz + nz * d0, bx + nx * d1, h1, bz + nz * d1, ax + nx * d1, h1, az + nz * d1, nx * ox, oy, nz * ox, k);
        Side(o1, y0, Wide, top, 0.96f, -0.28f, c);
        Side(o0, y1, o1, y0, 0.4f, -0.91f, c.Shade(0.92f));
        Side(0f, top - 0.01f, Wide, top - 0.01f, 0f, 1f, c.Shade(0.35f));
    }

    // Gutters and drainpipes: zinc, white or black sheet metal, on some red or brown
    static TvColor GutterColour(HouseOutline o)
    {
        switch (((o.look / 5) % 6 + 6) % 6)
        {
            case 0: return Zinc;
            case 1: return TvColor.Hex("#d9d8d2");
            case 2: return TvColor.Hex("#34373a");
            case 3: return TvColor.Hex("#8f9698");
            case 4: return TvColor.Hex("#5d3a30");
            default: return TvColor.Hex("#c9c9c4");
        }
    }

    // The roof's end over a gable: out over the wall, with a board along its edge and the boarding under it
    // (from the eaves' edge at the foot when low, else from this strip's foot)
    static void Verge(TvMesh m, HouseOutline o, RoofShape s, float nx, float nz, float ax, float ay, float az, float bx, float by, float bz, bool low, float slope, int tile, TvColor colour)
    {
        const float Out = 0.24f, High = 0.19f;
        float dx = bx - ax, dz = bz - az, l = (float)Math.Sqrt(dx * dx + dz * dz);
        if (l < 0.05f) return;
        dx /= l; dz /= l;
        if (low) { ax -= dx * s.over; az -= dz * s.over; ay -= s.over * slope; }
        float down = 1f / (float)Math.Sqrt(1f + slope * slope), ex = nx * Out, ez = nz * Out;
        TvColor board = o.colour.band;
        PaintOn(tile);
        Face(m, ax, ay, az, ax + ex, ay, az + ez, bx + ex, by, bz + ez, bx, by, bz, -dx * slope * down, down, -dz * slope * down, colour);
        PaintOff();
        Face(m, ax, ay - 0.03f, az, ax + ex, ay - 0.03f, az + ez, bx + ex, by - 0.03f, bz + ez, bx, by - 0.03f, bz, dx * slope * down, -down, dz * slope * down, board.Shade(0.85f));
        Face(m, ax + ex, ay - High, az + ez, bx + ex, by - High, bz + ez, bx + ex, by + 0.025f, bz + ez, ax + ex, ay + 0.025f, az + ez, nx, 0f, nz, board);
        // the board's cut end at the eaves
        if (low) Face(m, ax, ay - High, az, ax + ex, ay - High, az + ez, ax + ex, ay + 0.02f, az + ez, ax, ay + 0.02f, az, -dx, 0f, -dz, board.Shade(0.9f));
    }

    // Dormers on the slopes towards the street, and chimneys
    void RoofThings(TvMesh m, HouseOutline o, RoofShape s, int tile, TvColor colour, int detail)
    {
        float eave = o.top + 0.02f, slope = s.slope;
        int k0 = (o.look % 60 + 60) % 60, own = OwnNumber(o);
        // How far up each slope goes without a break (the first strip over the wall)
        if (!Old && o.kind == TvCityShapes.Kind.TownHouse && !o.row && k0 % 4 < 2 && slope > 0.65f)
        {
            for (int i = 0; i < s.edges.Count; i++)
            {
                var e = s.edges[i];
                float len = Length(e);
                if (e.gable || len < 5.5f) continue;
                float run = 0f;
                foreach (RoofStrip p in s.strips) if (p.edge == i) run = Math.Max(run, p.hc);
                if (run < 3.0f) continue;
                int count = Math.Max(1, (int)((len - 3.2f) / 3.6f));
                float ux = (e.bx - e.ax) / len, uz = (e.bz - e.az) / len;
                for (int k = 0; k < count; k++)
                {
                    float u = 1.9f + (len - 3.8f) * (k + 0.5f) / count;
                    float front = 0.55f, half = 0.72f, h = 1.35f, back = front + (h + 0.35f) / slope;
                    if (back > run - 0.1f || !OnSlope(s, i, u - half - 0.15f, back) || !OnSlope(s, i, u + half + 0.15f, back)) continue;
                    Dormer(m, o, e.ax + ux * u - e.nx * front, e.az + uz * u - e.nz * front, ux, uz, e.nx, e.nz, eave + front * slope, half, h, slope, tile, colour, own + k, k0 % 2 == 0);
                }
            }
        }
        // Chimneys: on the ridge or by it, where a slope ends
        int chimneys = Math.Abs(o.area) > 130f ? 2 : 1;
        if (o.kind == TvCityShapes.Kind.Apartments && k0 % 2 == 0) chimneys = 0;
        float best = 0f;
        foreach (RoofStrip p in s.strips) if (!s.edges[p.edge].gable) best = Math.Max(best, p.hc);
        for (int c = 0; c < chimneys; c++)
        {
            // the c-th of the long high strips
            float score = 0f, x = 0f, z = 0f, ax = 1f, az = 0f;
            foreach (RoofStrip p in s.strips)
            {
                var e = s.edges[p.edge];
                if (e.gable || p.hc < best * 0.7f) continue;
                float l = (float)Math.Sqrt((p.cx - p.dx) * (p.cx - p.dx) + (p.cz - p.dz) * (p.cz - p.dz));
                float want = l + p.hc;
                if (want <= score) continue;
                score = want;
                float t = chimneys == 1 ? 0.35f + 0.3f * TvRandom.Hash(o.look, c) : c == 0 ? 0.2f : 0.8f;
                x = p.dx + (p.cx - p.dx) * t; z = p.dz + (p.cz - p.dz) * t;
                ax = -e.nz; az = e.nx;
            }
            if (score <= 0f) break;
            float y = eave + best * slope;
            bool bricks = o.look % 2 == 0 && !Old;      // (the old town's are whitewashed)
            TvColor brick = bricks ? Bricks[0] : new TvColor(214, 206, 192);
            int with = bricks ? TvTownAtlas.Brick : TvTownAtlas.Plaster;
            Upright(m, x, z, ax, az, 0.42f, 0.32f, y - 1.4f, y + 0.95f, with, brick);
            Upright(m, x, z, ax, az, 0.5f, 0.4f, y + 0.95f, y + 1.07f, -1, Old ? TvColor.Hex("#8a6a58") : TvColor.Hex("#4a4b4c"));
            if (detail == 2) Upright(m, x, z, ax, az, 0.14f, 0.14f, y + 1.07f, y + 1.4f, -1, TvColor.Hex("#8c4a35"));
        }
    }

    // Whether the point u along wall i and `run` in from it lies on that wall's own slope
    static bool OnSlope(RoofShape s, int i, float u, float run)
    {
        var e = s.edges[i];
        float len = Length(e), x = e.ax + (e.bx - e.ax) / len * u - e.nx * run, z = e.az + (e.bz - e.az) / len * u - e.nz * run;
        foreach (RoofStrip p in s.strips)
        {
            if (p.edge != i) continue;
            float d1 = (p.bx - p.ax) * (z - p.az) - (p.bz - p.az) * (x - p.ax), d2 = (p.cx - p.bx) * (z - p.bz) - (p.cz - p.bz) * (x - p.bx);
            float d3 = (p.dx - p.cx) * (z - p.cz) - (p.dz - p.cz) * (x - p.cx), d4 = (p.ax - p.dx) * (z - p.dz) - (p.az - p.dz) * (x - p.dx);
            if (d1 >= -1e-3f && d2 >= -1e-3f && d3 >= -1e-3f && d4 >= -1e-3f) return true;
        }
        return false;
    }

    // An upright block (a chimney, a hut on a roof): four sides and a top; tile -1 plain
    static void Upright(TvMesh m, float x, float z, float ux, float uz, float hl, float hw, float y0, float y1, int tile, TvColor c)
    {
        if (tile >= 0) PaintOn(tile);
        float[] su = { -1, 1, 1, -1 }, sv = { -1, -1, 1, 1 };
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            float ax = x + ux * su[i] * hl - uz * sv[i] * hw, az = z + uz * su[i] * hl + ux * sv[i] * hw;
            float bx = x + ux * su[j] * hl - uz * sv[j] * hw, bz = z + uz * su[j] * hl + ux * sv[j] * hw;
            float mx = (ax + bx) / 2f - x, mz = (az + bz) / 2f - z, l = (float)Math.Sqrt(mx * mx + mz * mz);
            WallQuad(m, ax, az, bx, bz, mx / l, mz / l, y0, y1, c);
        }
        PaintOff();
        Face(m, x - ux * hl + uz * hw, y1, z - uz * hl - ux * hw, x + ux * hl + uz * hw, y1, z + uz * hl - ux * hw, x + ux * hl - uz * hw, y1, z + uz * hl + ux * hw, x - ux * hl - uz * hw, y1, z - uz * hl + ux * hw, 0f, 1f, 0f, c.Shade(0.8f));
    }

    // A dormer: (x, z) the middle of its front at the roof's height y there
    void Dormer(TvMesh m, HouseOutline o, float x, float z, float ux, float uz, float nx, float nz, float y, float half, float h, float slope, int tile, TvColor roof, int own, bool pointed)
    {
        TvColor cheek = tile == TvTownAtlas.SeamMetal ? roof : o.colour.wall.Lerp(new TvColor(255, 255, 255), 0.25f);
        float ax = x - ux * half, az = z - uz * half, bx = x + ux * half, bz = z + uz * half, top = y + h;
        var sg = new HouseSeg { ax = ax, az = az, bx = bx, bz = bz };
        var w = new Wall { sg = sg, ux = ux, uz = uz, nx = nx, nz = nz, len = half * 2f };
        // The front with its window (the small home window over a low sill), and the cheeks running back into the roof
        int frame = WindowLook(o).frame;
        Panel(m, w, 0f, half * 2f, y - 0.72f, y + h, 0f, cheek, TvTownAtlas.Panel(tile == TvTownAtlas.SeamMetal ? TvTownAtlas.SeamMetal : TvTownAtlas.Plaster, TvTownAtlas.HomeWindow, frame, own), TvTownAtlas.Measure(half * 2f, h + 0.72f), 0f, 1f, 0f, 1f);
        float back = h / slope;
        Tri(m, ax, y, az, ax, top, az, ax - nx * back, top, az - nz * back, -ux, 0f, -uz, cheek.Shade(0.95f));
        Tri(m, bx, y, bz, bx, top, bz, bx - nx * back, top, bz - nz * back, ux, 0f, uz, cheek.Shade(0.95f));
        float over = 0.14f;
        if (pointed)
        {
            // Its own little saddle roof, the ridge running back to the big one
            float rise = 0.55f, fx = x + nx * over, fz = z + nz * over, rb = (h + rise) / slope;
            foreach (float side in new[] { -1f, 1f })
            {
                float ex = ux * (half + over) * side, ez = uz * (half + over) * side, low = top - over * rise / half;
                float l = (float)Math.Sqrt(rise * rise + half * half), n1 = rise / l, n2 = half / l, eb = (low - y) / slope;
                PaintOn(tile);
                Face(m, fx + ex, low, fz + ez, fx, top + rise, fz, x - nx * rb, top + rise, z - nz * rb, x + ex - nx * eb, low, z + ez - nz * eb, ux * side * n1, n2, uz * side * n1, roof);
                PaintOff();
                Face(m, fx + ex, low - 0.02f, fz + ez, fx, top + rise - 0.02f, fz, x - nx * 0.05f, top + rise - 0.02f, z - nz * 0.05f, x + ex - nx * 0.05f, low - 0.02f, z + ez - nz * 0.05f, -ux * side * n1, -n2, -uz * side * n1, o.colour.band);
            }
            Tri(m, ax, top, az, bx, top, bz, x, top + rise, z, nx, 0f, nz, cheek);
        }
        else
        {
            // A lid sloping gently forward
            float rb = (h + 0.25f) / Math.Max(0.1f, slope);
            PaintOn(TvTownAtlas.SeamMetal);
            TvColor lid = tile == TvTownAtlas.SeamMetal ? roof : TvColor.Hex("#5b6063");
            Face(m, ax - ux * over + nx * over, top, az - uz * over + nz * over, bx + ux * over + nx * over, top, bz + uz * over + nz * over, bx + ux * over - nx * rb, top + 0.25f, bz + uz * over - nz * rb,
                 ax - ux * over - nx * rb, top + 0.25f, az - uz * over - nz * rb, nx * 0.1f, 0.99f, nz * 0.1f, lid);
            PaintOff();
            Face(m, ax - ux * over + nx * over, top - 0.12f, az - uz * over + nz * over, bx + ux * over + nx * over, top - 0.12f, bz + uz * over + nz * over, bx + ux * over + nx * over, top, bz + uz * over + nz * over,
                 ax - ux * over + nx * over, top, az - uz * over + nz * over, nx, 0f, nz, o.colour.band);
        }
    }

    // A flat roof with a low parapet round its edge towards the street
    void FlatRoof(TvMesh m, HouseOutline o, int detail, HouseOutline[] all)
    {
        TvCityShapes.Palette col = o.colour;
        TvColor felt = Old ? TvColor.Hex("#c9b08c") : TvColor.Hex("#6a6d6e");
        float y = o.top;
        // The roof: the outline cut into triangles (holes joined to the outside first)
        var outer = new List<(float x, float z)>();
        foreach (HouseSeg sg in o.rings[0]) outer.Add((sg.ax, sg.az));
        var holes = new List<List<(float x, float z)>>();
        for (int r = 1; r < o.rings.Count; r++)
        {
            var hole = new List<(float x, float z)>();
            foreach (HouseSeg sg in o.rings[r]) hole.Add((sg.ax, sg.az));
            holes.Add(hole);
        }
        var poly = JoinHoles(outer, holes);
        PaintOn(TvTownAtlas.Felt);
        foreach (var (a, b, c) in EarClip(poly))
            Tri(m, a.x, y, a.z, b.x, y, b.z, c.x, y, c.z, 0f, 1f, 0f, felt);
        PaintOff();
        if (detail == 0) return;
        var look = WallLook(o);
        // The parapet: a low wall on the edge, its inside, and the sheet metal on top of it
        foreach (var ring in o.rings)
            foreach (HouseSeg sg in ring)
            {
                // Against a neighbour about as high or higher: no parapet on that side (2026-12-18, Anders: the
                // two houses' parapets stood in the same place, and the edge flickered white and grey)
                if (sg.other > 0 && all != null && sg.other - 1 < all.Length)
                {
                    HouseOutline n = all[sg.other - 1];
                    if (n != null && n.top > y - 0.5f) continue;
                }
                float dx = sg.bx - sg.ax, dz = sg.bz - sg.az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.05f) continue;
                float ux = dx / len, uz = dz / len, nx = uz, nz = -ux;
                PaintOn(look.tile);
                WallQuad(m, sg.ax, sg.az, sg.bx, sg.bz, nx, nz, y, y + 0.45f, look.color);
                WallQuad(m, sg.ax, sg.az, sg.bx, sg.bz, -nx, -nz, y, y + 0.45f, look.color.Shade(0.9f), 0.2f);
                PaintOff();
                Face(m, sg.ax + nx * 0.03f, y + 0.45f, sg.az + nz * 0.03f, sg.bx + nx * 0.03f, y + 0.45f, sg.bz + nz * 0.03f, sg.bx - nx * 0.22f, y + 0.45f, sg.bz - nz * 0.22f, sg.ax - nx * 0.22f, y + 0.45f, sg.az - nz * 0.22f, 0f, 1f, 0f, Zinc);
            }
        // On top: the hut over the stairs, and the fans and pipes of the ventilation
        float area = Math.Abs(o.area);
        if (area < 60f || !PointIn(outer, o.cx, o.cz)) return;
        float ax2 = 1f, az2 = 0f, longest = 0f;
        foreach (HouseSeg sg in o.rings[0])
        {
            float dx = sg.bx - sg.ax, dz = sg.bz - sg.az, l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (l > longest) { longest = l; ax2 = dx / l; az2 = dz / l; }
        }
        bool Free(float x, float z, float r)
        {
            for (int i = 0; i < 6; i++) if (!PointIn(outer, x + r * (float)Math.Cos(i * 1.047f), z + r * (float)Math.Sin(i * 1.047f))) return false;
            foreach (var h in holes) if (PointIn(h, x, z)) return false;
            return true;
        }
        if (o.look % 2 == 0 && area > 140f && look.tile != TvTownAtlas.Boards && look.tile != TvTownAtlas.LapBoards && Free(o.cx, o.cz, 1.8f)) Upright(m, o.cx, o.cz, ax2, az2, 1.5f, 1.1f, y, y + 2.2f, look.tile, look.color.Shade(0.95f));
        if (detail < 2) return;
        int things = Math.Min(6, (int)(area / 90f));
        for (int i = 0; i < things; i++)
        {
            float a = TvRandom.Hash(o.look + i, 31) * 6.28f, r = (0.25f + 0.5f * TvRandom.Hash(i, o.look)) * (float)Math.Sqrt(area) * 0.6f;
            float x = o.cx + r * (float)Math.Cos(a), z = o.cz + r * (float)Math.Sin(a);
            if (r < 2.6f || !Free(x, z, 1.2f)) continue;
            if (i % 3 == 0) Upright(m, x, z, ax2, az2, 0.8f, 0.55f, y, y + 0.85f, TvTownAtlas.SeamMetal, TvColor.Hex("#b9bec0"));
            else Upright(m, x, z, ax2, az2, 0.14f, 0.14f, y, y + 0.7f, -1, Zinc);
        }
    }
}
