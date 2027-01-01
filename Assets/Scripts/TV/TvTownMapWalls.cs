using System;
using System.Collections.Generic;
using MapImport;

// The houses' walls on the map's own outlines (2027-01-01, Anders: "byggnaden ska vara exakt som på kartan ... fast det finns
// grid så vill jag verkligen ha alla byggnader ska vara exakt ... jag vill att det ska bli de här hacken"). From the cells,
// straightened, a small notch was gone, a shed of 1.5 by 4 m became a wedge, and two buildings side by side were one.
//
// Each building the map draws as an area is taken by itself. Its cells still decide how it is cut into houses (a long
// row, a deep block, the wings of a school: SplitHouses), and its outline is cut along the very same lines, so the houses
// together are the map's building to the centimetre and two of them share one straight wall.
// A building with a passage or a tunnel through it, or one the 2D race lets a runner into, keeps the walls from its cells
// (TvTownHouses.BuildBlockHouses): there the cells know what is open.
public partial class TvWorldBuilder
{
    // One side of a straight cut: what has x * nx + z * nz under d (or over it)
    struct HouseCut
    {
        public double nx, nz, d;
        public bool over;
    }

    // While a building is cut along its outline: the cuts made so far; null for one that keeps its cells' walls
    List<HouseCut> cutting;
    List<HouseCut[]> blockCuts;                                  // for each of the block's houses; null: from the cells
    List<List<List<(float x, float z)>>> blockWalls;             // its rings, the outside first; null: from the cells

    List<List<(float x, float z)>> HouseParts(List<(float x, float z)> pts) =>
        cutting != null ? new List<List<(float x, float z)>> { pts } : Parts(pts);

    void Cut(double nx, double nz, double d, bool over) => cutting?.Add(new HouseCut { nx = nx, nz = nz, d = d, over = over });
    void Uncut(int n = 1) { if (cutting != null) cutting.RemoveRange(cutting.Count - n, n); }

    // The small buildings none of whose cells is a house cell, each by the one cell given to it (LoneHouses)
    readonly Dictionary<long, int> loneCells = new Dictionary<long, int>();

    long CellKey(double e, double n) => (long)Math.Floor((n - layer.minN) / layer.cell) * 1000003L + (long)Math.Floor((e - layer.minE) / layer.cell);

    // The map's building a house cell belongs to
    int HouseAt(TvMapHouses mh, double e, double n) => loneCells.TryGetValue(CellKey(e, n), out int r) ? r : mh.Label(e, n, layer.cell * 0.75f);

    // Whether a building of a forest map is built as a town's (InSuburb): one in a built-up area, or of a shape of its own
    bool TownBuilt(TvMapHouses mh, int r)
    {
        var b = mh.Box(r);
        return input.suburbs.Has((b.minE + b.maxE) * 0.5f, (b.minN + b.maxN) * 0.5f) || mh.OwnShape(r);
    }

    // A shed of 2 by 2 m whose cell is no house cell: the 2D race's grid lets a runner through there, it stands in the lane
    // between two houses or by a fence, or the cell is a street (2027-01-01, Anders: "jag vill även att de här små husen
    // 2x2 meter, att de också får en husruta"). The cell its middle is in is its house cell all the same.
    void LoneHouses(TvMapHouses mh, bool[] isHouse, int[] label, int cells, double e0, double n0)
    {
        loneCells.Clear();
        double c = layer.cell, minE = layer.minE + e0 * c, minN = layer.minN + n0 * c, maxE = minE + cells * c, maxN = minN + cells * c;
        var has = new HashSet<int>();
        foreach (int r in label) if (r >= 0) has.Add(r);
        for (int r = 0; r < mh.Count; r++)
        {
            var b = mh.Box(r);
            if (b.minE < minE || b.maxE > maxE || b.minN < minN || b.maxN > maxN || mh.AreaOf(r) > 60f || mh.AreaOf(r) < 0.5f || has.Contains(r)) continue;
            if (suburbPass && !TownBuilt(mh, r)) continue;
            double e = 0, n = 0;
            float[] xy = mh.Outline(r);
            for (int k = 0; k < xy.Length; k += 2) { e += xy[k]; n += xy[k + 1]; }
            e /= xy.Length / 2; n /= xy.Length / 2;
            int in_ = mh.At(e, n);
            if (in_ >= 0 && in_ != r) continue;                        // drawn inside another building (or twice)
            if (TownLineDist((float)(e - input.centerE), (float)(n - input.centerN), 2) < 1.8f) continue;     // over a tunnel
            int i = (int)Math.Floor((e - minE) / c), j = (int)Math.Floor((n - minN) / c);
            if (i < 0 || j < 0 || i >= cells || j >= cells || isHouse[j * cells + i]) continue;
            isHouse[j * cells + i] = true;
            label[j * cells + i] = r;
            loneCells[CellKey(e, n)] = r;
        }
    }

    // The block's buildings one by one
    void MapBuildings(List<(float x, float z)> pts, List<(float x, float z)> arch, TvMapHouses mh)
    {
        float c = layer.cell;
        long Key(double e, double n) => (long)Math.Floor((n - layer.minN) / c) * 1000003L + (long)Math.Floor((e - layer.minE) / c);
        var open = new HashSet<long>();
        foreach (var p in arch) open.Add(Key(input.centerE + p.x, input.centerN + p.z));
        var of = new SortedDictionary<int, List<(float x, float z)>>();
        var rest = new List<(float x, float z)>();
        foreach (var p in pts)
        {
            int r = HouseAt(mh, input.centerE + p.x, input.centerN + p.z);
            if (r < 0) { rest.Add(p); continue; }
            if (!of.TryGetValue(r, out var mine)) of[r] = mine = new List<(float x, float z)>();
            mine.Add(p);
        }
        var exact = new Dictionary<int, List<List<(float x, float z)>>>();
        foreach (int r in new List<int>(of.Keys))
        {
            // Its cells can lie in two blocks (a road or a canopy drawn over its middle): built whole by the first
            if (mapBuilt.Contains(r)) { of.Remove(r); continue; }
            var rings = MapRings(mh, r);
            if (rings == null) continue;
            // All the cells with their middle in the building, also those that are something else on the grid; but where the
            // 2D race lets a runner in, or a passage is drawn by its cells alone, the cells' walls leave the way open
            double e0 = double.MaxValue, n0 = double.MaxValue, e1 = double.MinValue, n1 = double.MinValue;
            foreach (var p in rings[0])
            {
                e0 = Math.Min(e0, input.centerE + p.x); e1 = Math.Max(e1, input.centerE + p.x);
                n0 = Math.Min(n0, input.centerN + p.z); n1 = Math.Max(n1, input.centerN + p.z);
            }
            var whole = new List<(float x, float z)>();
            int race = 0;
            bool passage = false, sprint = input.passable != null && input.passable.sprint;
            for (double j = Math.Floor((n0 - layer.minN) / c); j <= Math.Floor((n1 - layer.minN) / c) && !passage; j++)
                for (double i = Math.Floor((e0 - layer.minE) / c); i <= Math.Floor((e1 - layer.minE) / c) && !passage; i++)
                {
                    double e = layer.minE + (i + 0.5) * c, n = layer.minN + (j + 0.5) * c;
                    if (!mh.Holds(r, e, n)) continue;
                    var p = ((float)(e - input.centerE), (float)(n - input.centerN));
                    if (open.Contains(Key(e, n)) || TownLineDist(p.Item1, p.Item2, 2) < 1.8f) { passage = InTunnel(p.Item1, p.Item2, 1.5f) == null; continue; }
                    whole.Add(p);
                    if (sprint && input.passable.NoHouse(e, n)) race++;
                }
            if (passage || race > whole.Count * 0.15f && !loneCells.ContainsValue(r)) continue;
            if (whole.Count > 0) of[r] = whole;
            exact[r] = rings;
            mapBuilt.Add(r);
        }
        // What keeps the walls of its cells: cut as one, as before
        foreach (var kv in of) if (!exact.ContainsKey(kv.Key)) rest.AddRange(kv.Value);
        if (rest.Count > 0) foreach (var part in Parts(rest)) SplitHouses(part, 0);

        // A row of homes the map draws one by one: one look for the row (RowHouses)
        int row = -1, rowFloors = 0;
        if (exact.Count >= 3 && rest.Count == 0 && landmark < 0)
        {
            Fit f = FitCells(pts);
            bool small = true;
            foreach (var kv in of) small &= kv.Value.Count * c * c < 150f;
            if (small && f.wid <= 13f && f.len >= 18f && f.fill >= 0.75f && GardenNear(f))
            {
                int hx = KeyE(f.cx), hz = KeyN(f.cz);
                rowFloors = TvRandom.Hash(hx - 19, hz - 63) < 0.55f ? 1 : 2;
                groups.Add(new HouseGroup { look = (int)(TvRandom.Hash(hx + 41, hz + 7) * 997f), floors = rowFloors, kind = TvCityShapes.Kind.TownHouse, row = true });
                row = groups.Count - 1;
            }
        }
        foreach (var kv in exact)
        {
            foreach (var part in OffTunnels(kv.Value, of[kv.Key]))
            {
                var mine = part.pts;
                int from = blockHouses.Count;
                cutting = new List<HouseCut>();
                try
                {
                    if (row >= 0)
                    {
                        placingGroup = row;
                        placingFloors = rowFloors;
                        try { PlaceHouse(mine, TvCityShapes.Kind.TownHouse); }
                        finally { placingGroup = -1; }
                    }
                    else if (kv.Key == landmark) PlaceHouse(mine, landmarkKind);
                    else
                    {
                        // A house in a garden is one house whatever its shape, an L with one roof
                        Fit f = FitCells(mine);
                        // (and so is one standing alone in a forest, up to a barn)
                        bool lone = suburbPass && !input.suburbs.Has(input.centerE + f.cx, input.centerN + f.cz);
                        if (mine.Count * c * c < (lone ? 700f : 260f) && (lone || GardenNear(f))) PlaceHouse(mine, TvCityShapes.Kind.TownHouse, f);
                        else SplitHouses(mine, 0);
                    }
                }
                finally { cutting = null; }
                CutOutline(part.rings, from);
            }
        }
    }

    // The buildings built whole on the map's outline in this round (Buildings)
    readonly HashSet<int> mapBuilt = new HashSet<int>();
    // While a block with the town's church or town hall is built: which of the map's buildings it is
    int landmark = -1;
    TvCityShapes.Kind landmarkKind;

    // A building with the tunnels' ways cut out of it: a passage through a house leaves a house on each side, and its walls
    // stand right at the passage's (the house over it is Arches'). Each part with the cells in it.
    List<(List<List<(float x, float z)>> rings, List<(float x, float z)> pts)> OffTunnels(List<List<(float x, float z)>> rings, List<(float x, float z)> pts)
    {
        var parts = new List<List<List<(float x, float z)>>> { rings };
        PlanTunnels();
        bool cutAny = false;
        foreach (TunnelPlan p in tunnelPlans)
        {
            float edge = p.half + 0.35f;
            double ox = -p.uz, oz = p.ux, at = p.ax * ox + p.az * oz;
            HouseCut Side(float o, bool over) => new HouseCut { nx = ox, nz = oz, d = at + o, over = over };
            // (a mouth at a slant: the line across it turned as the mouth is)
            HouseCut End(float t, float skew, bool over)
            {
                double ex = p.ux - skew * ox, ez = p.uz - skew * oz, l = Math.Sqrt(ex * ex + ez * ez);
                return new HouseCut { nx = ex / l, nz = ez / l, d = ((p.ax * ex + p.az * ez) + t) / l, over = over };
            }
            var next = new List<List<List<(float x, float z)>>>();
            foreach (var part in parts)
            {
                // What the way takes out of it
                List<List<(float x, float z)>> Clip(params HouseCut[] cuts)
                {
                    var q = part;
                    foreach (HouseCut cut in cuts) { q = ClipRings(q, cut); if (q == null) return null; }
                    return q;
                }
                HouseCut left = Side(edge, true), right = Side(-edge, false), inA = Side(edge, false), inB = Side(-edge, true);
                HouseCut a0 = End(0.2f, p.skewA, false), a1 = End(0.2f, p.skewA, true), b0 = End(p.len - 0.2f, p.skewB, true), b1 = End(p.len - 0.2f, p.skewB, false);
                var way = Clip(inA, inB, a1, b1);
                if (way == null || Sum(way) < 0.3) { next.Add(part); continue; }
                var bits = new[] { Clip(left), Clip(right), Clip(inA, inB, a0), Clip(inA, inB, b0) };
                if (Array.Exists(bits, b => b == null)) { next.Add(part); continue; }
                cutAny = true;
                foreach (var b in bits) if (Sum(b) >= 1.0) next.Add(b);
            }
            parts = next;
        }
        var result = new List<(List<List<(float x, float z)>> rings, List<(float x, float z)> pts)>();
        if (!cutAny) { result.Add((rings, pts)); return result; }
        foreach (var part in parts)
            foreach (var outer in part)
            {
                if (RingArea(outer) < 1f) continue;
                var own = new List<List<(float x, float z)>> { outer };
                foreach (var hole in part) if (RingArea(hole) < 0f && PointIn(outer, hole[0].x, hole[0].z)) own.Add(hole);
                var mine = pts.FindAll(q => PointIn(outer, q.x, q.z));
                if (mine.Count == 0)
                {
                    var q = outer[0];
                    mine.Add(((float)(layer.minE + (Math.Floor((input.centerE + q.x - layer.minE) / layer.cell) + 0.5) * layer.cell - input.centerE),
                              (float)(layer.minN + (Math.Floor((input.centerN + q.z - layer.minN) / layer.cell) + 0.5) * layer.cell - input.centerN)));
                }
                result.Add((own, mine));
            }
        return result;

        double Sum(List<List<(float x, float z)>> q) { double a = 0; foreach (var l in q) a += RingArea(l); return a; }
    }

    // The outline cut as the houses from `from` on were; the pieces of the outline are those houses' walls
    void CutOutline(List<List<(float x, float z)>> rings, int from)
    {
        int to = blockHouses.Count;
        double whole = 0, got = 0;
        foreach (var r in rings) whole += RingArea(r);
        var found = new List<(int house, List<List<(float x, float z)>> rings, double area)>();
        for (int h = from; h < to; h++)
        {
            var loops = rings;
            foreach (HouseCut cut in blockCuts[h])
            {
                loops = ClipRings(loops, cut);
                if (loops == null) return;                 // (an outline that crosses itself: the cells' walls)
            }
            var outers = new List<List<List<(float x, float z)>>>();
            foreach (var l in loops) { float a = RingArea(l); got += a; if (a > 0f) outers.Add(new List<List<(float x, float z)>> { l }); }
            foreach (var l in loops)
                if (RingArea(l) < 0f)
                    foreach (var o in outers) if (PointIn(o[0], l[0].x, l[0].z)) { o.Add(l); break; }
            foreach (var o in outers) { double a = 0; foreach (var l in o) a += RingArea(l); found.Add((h, o, a)); }
        }
        if (Math.Abs(got - whole) > 0.02 * whole + 0.1) return;
        for (int h = from; h < to; h++)
        {
            var mine = found.FindAll(q => q.house == h);
            mine.Sort((a, b) => b.area.CompareTo(a.area));
            if (mine.Count == 0) continue;
            var pts = blockHouses[h].pts;
            blockWalls[h] = mine[0].rings;
            // The cut left more than one piece of the outline on this side (the two legs of a U): each is a house
            for (int k = 1; k < mine.Count; k++)
            {
                if (mine[k].area < 1.0) continue;
                var own = pts.FindAll(p => PointIn(mine[k].rings[0], p.x, p.z));
                if (own.Count == 0 || own.Count == pts.Count)
                {
                    var q = mine[k].rings[0][0];
                    own = new List<(float x, float z)> { ((float)(layer.minE + (Math.Floor((input.centerE + q.x - layer.minE) / layer.cell) + 0.5) * layer.cell - input.centerE),
                                                          (float)(layer.minN + (Math.Floor((input.centerN + q.z - layer.minN) / layer.cell) + 0.5) * layer.cell - input.centerN)) };
                }
                else pts.RemoveAll(p => PointIn(mine[k].rings[0], p.x, p.z));
                blockHouses.Add((own, blockHouses[h].kind));
                blockGroup.Add(blockGroup[h]);
                blockFloors.Add(blockFloors[h]);
                blockCuts.Add(null);
                blockWalls.Add(mine[k].rings);
            }
        }
    }

    // The building's outline and courtyards in the piece's metres; null when it is no real area
    List<List<(float x, float z)>> MapRings(TvMapHouses mh, int r)
    {
        var outer = MapRing(mh.Outline(r), true);
        if (outer == null) return null;
        var rings = new List<List<(float x, float z)>> { outer };
        if (mh.Holes(r) != null)
            foreach (float[] xy in mh.Holes(r))
            {
                var hole = MapRing(xy, false);
                if (hole != null) rings.Add(hole);
            }
        return rings;
    }

    // Turning left (an outside) or right (a courtyard); points less than 6 cm off the line between the others left out
    List<(float x, float z)> MapRing(float[] xy, bool outside)
    {
        int c = xy == null ? 0 : xy.Length / 2;
        var ring = new List<(float x, float z)>(c + 1);
        for (int k = 0; k < c; k++)
        {
            var p = ((float)(xy[2 * k] - input.centerE), (float)(xy[2 * k + 1] - input.centerN));
            if (ring.Count == 0 || Math.Abs(ring[ring.Count - 1].x - p.Item1) + Math.Abs(ring[ring.Count - 1].z - p.Item2) > 0.03f) ring.Add(p);
        }
        while (ring.Count > 1 && Math.Abs(ring[0].x - ring[ring.Count - 1].x) + Math.Abs(ring[0].z - ring[ring.Count - 1].z) <= 0.03f) ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3) return null;
        if (ring.Count > 4)
        {
            ring.Add(ring[0]);
            ring = StraightenLoop(ring, 0.06f);
            ring.RemoveAt(ring.Count - 1);
            if (ring.Count < 3) return null;
        }
        float a = RingArea(ring);
        if (Math.Abs(a) < 0.5f) return null;
        if (a > 0f != outside) ring.Reverse();
        return ring;
    }

    static float RingArea(List<(float x, float z)> ring)
    {
        double a = 0;
        for (int i = 0; i < ring.Count; i++) { var p = ring[i]; var q = ring[(i + 1) % ring.Count]; a += (double)p.x * q.z - (double)q.x * p.z; }
        return (float)(a / 2);
    }

    // The part of an area (its outsides turning left, its holes right) on one side of a straight line
    static List<List<(float x, float z)>> ClipRings(List<List<(float x, float z)>> rings, HouseCut cut)
    {
        var result = new List<List<(float x, float z)>>();
        var chains = new List<List<(float x, float z)>>();
        var ends = new List<(double t, int chain, bool start)>();
        double Side((float x, float z) p)
        {
            double s = p.x * cut.nx + p.z * cut.nz - cut.d;
            if (Math.Abs(s) < 1e-4) s = 1e-4;              // (a corner on the line is on its far side, for both halves)
            return cut.over ? s : -s;
        }
        double Along((float x, float z) p) => -p.x * cut.nz + p.z * cut.nx;
        foreach (var ring in rings)
        {
            int n = ring.Count, first = -1;
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                bool here = Side(ring[i]) > 0, next = Side(ring[(i + 1) % n]) > 0;
                any |= here;
                if (!here && next) first = i;
            }
            if (first < 0) { if (any) result.Add(ring); continue; }
            List<(float x, float z)> chain = null;
            for (int k = 0; k < n; k++)
            {
                var a = ring[(first + k) % n]; var b = ring[(first + k + 1) % n];
                double sa = Side(a), sb = Side(b);
                if (sa > 0 && chain != null) { }
                if (sa > 0 == sb > 0) { if (sb > 0) chain.Add(b); continue; }
                double t = sa / (sa - sb);
                var x = ((float)(a.x + (b.x - a.x) * t), (float)(a.z + (b.z - a.z) * t));
                if (sb > 0)
                {
                    chain = new List<(float x, float z)> { x, b };
                    chains.Add(chain);
                    ends.Add((Along(x), chains.Count - 1, true));
                }
                else { chain.Add(x); ends.Add((Along(x), chains.Count - 1, false)); }
            }
        }
        if (chains.Count == 0) return result;
        // Along the line the area is between the first crossing and the second, the third and the fourth ...
        ends.Sort((a, b) => a.t.CompareTo(b.t));
        var after = new int[chains.Count];
        for (int i = 0; i < ends.Count; i += 2)
        {
            if (i + 1 >= ends.Count || ends[i].start == ends[i + 1].start) return null;
            var (end, start) = ends[i].start ? (ends[i + 1].chain, ends[i].chain) : (ends[i].chain, ends[i + 1].chain);
            after[end] = start;
        }
        var used = new bool[chains.Count];
        for (int s = 0; s < chains.Count; s++)
        {
            if (used[s]) continue;
            var loop = new List<(float x, float z)>();
            for (int k = s; !used[k]; k = after[k]) { used[k] = true; loop.AddRange(chains[k]); }
            var clean = new List<(float x, float z)>();
            foreach (var p in loop) if (clean.Count == 0 || Math.Abs(clean[clean.Count - 1].x - p.x) + Math.Abs(clean[clean.Count - 1].z - p.z) > 0.005f) clean.Add(p);
            if (clean.Count >= 3) result.Add(clean);
        }
        return result;
    }

    // The houses with an outline of their own get it as their walls, each stretch with the house on its other side
    void MapWalls(List<(List<(float x, float z)> pts, TvCityShapes.Kind kind)> houses, HouseOutline[] outlines)
    {
        if (blockWalls == null) return;
        int H = houses.Count;
        bool Has(int h) => h < blockWalls.Count && blockWalls[h] != null;
        var box = new (float x0, float z0, float x1, float z1)[H];
        bool some = false;
        for (int h = 0; h < H; h++)
        {
            if (!Has(h)) continue;
            some = true;
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            foreach (var p in blockWalls[h][0]) { x0 = Math.Min(x0, p.x); x1 = Math.Max(x1, p.x); z0 = Math.Min(z0, p.z); z1 = Math.Max(z1, p.z); }
            box[h] = (x0, z0, x1, z1);
        }
        if (!some) return;
        int Beside(float x, float z, int self)
        {
            for (int h = 0; h < H; h++)
            {
                if (h == self || !Has(h) || x < box[h].x0 || x > box[h].x1 || z < box[h].z0 || z > box[h].z1 || !PointIn(blockWalls[h][0], x, z)) continue;
                bool yard = false;
                for (int r = 1; r < blockWalls[h].Count && !yard; r++) yard = PointIn(blockWalls[h][r], x, z);
                if (!yard) return h + 1;
            }
            return 0;
        }
        for (int h = 0; h < H; h++)
        {
            if (!Has(h))
            {
                // Beside a house on the map's outline the walls do not meet exactly: both have theirs whole
                if (outlines[h] == null) continue;
                foreach (var ring in outlines[h].rings)
                    for (int i = 0; i < ring.Count; i++)
                        if (ring[i].other > 0 && Has(ring[i].other - 1)) { var sg = ring[i]; sg.other = 0; ring[i] = sg; }
                continue;
            }
            var o = new HouseOutline { kind = houses[h].kind };
            foreach (var p in houses[h].pts) { o.cx += p.x; o.cz += p.z; }
            o.cx /= houses[h].pts.Count;
            o.cz /= houses[h].pts.Count;
            if (blockGroup != null && h < blockGroup.Count) o.group = blockGroup[h];
            foreach (var ring in blockWalls[h])
            {
                var segs = new List<HouseSeg>();
                for (int q = 0; q < ring.Count; q++)
                {
                    var a = ring[q]; var b = ring[(q + 1) % ring.Count];
                    float dx = b.x - a.x, dz = b.z - a.z, len = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (len < 0.005f) continue;
                    // (the house is on the left, the other side on the right)
                    float ox = dz / len * 0.15f, oz = -dx / len * 0.15f;
                    int At(float t) => Beside(a.x + dx * t + ox, a.z + dz * t + oz, h);
                    int steps = Math.Max(1, (int)Math.Round(len / 0.5f));
                    float done = 0f, was = 0.5f / steps;
                    int other = At(was);
                    for (int s = 1; s <= steps; s++)
                    {
                        float t = (s + 0.5f) / steps;
                        int now = s < steps ? At(t) : -1;
                        if (now == other) { was = t; continue; }
                        float end = 1f;
                        if (s < steps)
                        {
                            float lo = was, hi = t;
                            for (int k = 0; k < 7; k++) { float mid = (lo + hi) / 2f; if (At(mid) == other) lo = mid; else hi = mid; }
                            end = hi;
                        }
                        segs.Add(new HouseSeg { ax = a.x + dx * done, az = a.z + dz * done, bx = a.x + dx * end, bz = a.z + dz * end, other = other });
                        done = end;
                        other = now;
                        was = t;
                    }
                }
                if (segs.Count >= 3) o.rings.Add(segs);
            }
            if (o.rings.Count == 0) continue;
            foreach (var ring in o.rings) o.area += Area(ring);
            outlines[h] = o;
        }
    }
}
