using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MapImport;

// Whose garden is whose in a sprint town (2026-12-26, Anders: every house its own private garden, the olive green shared
// out between the houses, the border about half way between two neighbours; every garden its own kind of hedge, wall or
// fence, but never two kinds of fence, of wall or of hedge in one garden, and a border two gardens share is of one kind
// all along; and things of its own in each: apple trees, flower beds, a fountain, benches, a path, a slide).
//  - A garden's cells belong to the house that is nearest to them, reached through the garden. A shed or garage belongs
//    to the nearest home.
//  - Borders: the lines between two houses' cells, laid where it is equally far to both, straightened.
//  - Kinds: a border takes a kind one of its two gardens already has, if the other can have it too.
// Worked out once for the whole map, so every piece of the world agrees. Everything is inside the olive green, which
// nobody runs in, so no street gets narrower.
public class TvPlots
{
    public enum Edge { Open, Hedge, LowHedge, Picket, PicketColour, PicketBrick, Plank, Slats, Iron, Stone, BlocksBed, BlocksGravel, Boulders, Bed }

    // A kind of edge and its looks (colour, height)
    public struct Style
    {
        public Edge kind;
        public int look;
    }

    public class Plot
    {
        public int house;                       // the home, in TvMapHouses
        public readonly List<int> houses = new List<int>();     // with its sheds and garages
        public bool rows;                       // a terrace, a block of flats, a school
        public float area;                      // square metres
        public double e, n;                     // its middle
        public Style front;                     // towards streets, paths and parks
        public Style? hedge, fence, wall;       // the one kind of each it has
        public Path path;                       // from the street to the house, or null
        public Path drive;                      // from the street in beside the house, a car's width, or null
        public Patio patio;                     // against the house, or null
        public int planting;                    // what grows in the beds along its edges: 0 none, 1 perennials, 2 roses, 3 shrubs
        public bool frontBeds, sideBeds;        // ... inside the edge towards the street, along the neighbours'
    }

    // A terrace of boards or slabs against the house (2026-12-30, Anders: finer gardens), with its table, grill and pots
    public class Patio
    {
        public double e, n;                     // the middle of its side by the wall
        public float ue, un;                    // away from the wall
        public float wide, deep;
        public int look;
    }

    public class Path
    {
        public double e0, n0, e1, n1;           // at the street, at the house
        public float width;
        public int look;                        // gravel, slabs, bricks, planks
    }

    public class Border
    {
        public int a, b;                        // the two gardens
        public float[] xy;                      // e0, n0, e1, n1, ...
        public Style style;
    }

    public struct Item
    {
        public TvCityShapes.Garden kind;
        public float e, n, yaw;
        public int look;
    }

    public readonly List<Plot> plots = new List<Plot>();
    public readonly List<Border> borders = new List<Border>();
    public readonly List<Item> items = new List<Item>();

    readonly WorldLayer layer;
    readonly TvMapHouses houses;
    readonly TvGardens gardens;
    readonly int cols, rows;
    readonly double cell, minE, minN;
    readonly ushort[] owner;                    // per cell of the layer: the plot + 1, 0 none

    const float ShedArea = 60f, ShedReach = 20f, Straighten = 1.6f, Careful = 0.4f, ShortBorder = 2f, LongestPath = 28f;

    // (the southern town has its own kinds: [1])
    static readonly ConditionalWeakTable<WorldLayer, TvPlots>[] known = { new ConditionalWeakTable<WorldLayer, TvPlots>(), new ConditionalWeakTable<WorldLayer, TvPlots>() };
    static readonly TvPlots none = new TvPlots();

    TvPlots() { }

    // Null for a map without the houses' or gardens' outlines (built before 2026-11-23)
    public static TvPlots For(WorldLayer layer, TvGardens gardens, bool old)
    {
        if (layer == null || gardens == null) return null;
        lock (known)
        {
            ConditionalWeakTable<WorldLayer, TvPlots> made = known[old ? 1 : 0];
            if (!made.TryGetValue(layer, out TvPlots p))
            {
                p = none;
                try
                {
                    TvMapHouses houses = TvMapHouses.For(layer);
                    if (houses != null && gardens.Has(WorldAreaKind.Garden) && houses.Count < ushort.MaxValue) p = new TvPlots(layer, houses, gardens, old);
                }
                catch (Exception e) { UnityEngine.Debug.LogWarning("TvPlots: " + e.Message); }
                made.Add(layer, p);
            }
            return p == none ? null : p;
        }
    }

    // The garden a place is in, by its cell or (at a garden's edge) the cells round it; null none
    public Plot At(double e, double n)
    {
        int i = IndexAt(e, n);
        return i < 0 ? null : plots[i];
    }

    public int IndexAt(double e, double n)
    {
        int c = (int)Math.Floor((e - minE) / cell), r = (int)Math.Floor((n - minN) / cell);
        int own = Owner(c, r);
        if (own >= 0) return own;
        double best = double.MaxValue;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                int o = Owner(c + x, r + y);
                if (o < 0) continue;
                double de = MidE(c + x) - e, dn = MidN(r + y) - n, d = de * de + dn * dn;
                if (d < best) { best = d; own = o; }
            }
        return own;
    }

    int Owner(int c, int r) => c < 0 || r < 0 || c >= cols || r >= rows ? -1 : owner[r * cols + c] - 1;
    double MidE(int c) => minE + (c + 0.5) * cell;
    double MidN(int r) => minN + (r + 0.5) * cell;
    int Ground(int c, int r) => layer.Cell(c, r) & WorldCell.BaseMask;

    TvPlots(WorldLayer layer, TvMapHouses houses, TvGardens gardens, bool old)
    {
        this.layer = layer;
        this.houses = houses;
        this.gardens = gardens;
        cols = layer.cols;
        rows = layer.rows;
        cell = layer.cell;
        minE = layer.minE;
        minN = layer.minN;
        owner = new ushort[cols * rows];
        int[] homeOf = Homes();
        Share(homeOf);
        Measure();
        Lines();
        Kinds(old);
        var walls = Walls();
        Paths(walls);
        if (!old) Drives(walls);
        Patios(walls);
        Plantings(old);
        Things(old);
    }

    // ---- Whose cell ----

    // Each house's plot, or -1: a small building belongs to the nearest home, and one far from any home to nobody
    int[] Homes()
    {
        int count = houses.Count;
        var area = new float[count];
        var box = new float[count][];
        for (int r = 0; r < count; r++)
        {
            float[] xy = houses.Outline(r);
            float twice = 0f;
            var b = new[] { float.MaxValue, float.MaxValue, float.MinValue, float.MinValue };
            for (int k = 0, q = xy.Length / 2 - 1; k < xy.Length / 2; q = k++)
            {
                twice += (xy[2 * q] - xy[0]) * (xy[2 * k + 1] - xy[1]) - (xy[2 * k] - xy[0]) * (xy[2 * q + 1] - xy[1]);
                b[0] = Math.Min(b[0], xy[2 * k]); b[1] = Math.Min(b[1], xy[2 * k + 1]);
                b[2] = Math.Max(b[2], xy[2 * k]); b[3] = Math.Max(b[3], xy[2 * k + 1]);
            }
            area[r] = Math.Abs(twice) * 0.5f;
            box[r] = b;
        }
        var home = new int[count];
        for (int r = 0; r < count; r++)
        {
            home[r] = -1;
            if (area[r] < ShedArea) continue;
            home[r] = plots.Count;
            var plot = new Plot { house = r, rows = area[r] > 380f || houses.LongHalfOf(r) > 12.5f };
            plot.houses.Add(r);
            plots.Add(plot);
        }
        // (the homes by 64 m squares: every shed asked every home, a second on a map of a whole city)
        var near = new Dictionary<long, List<int>>();
        for (int h = 0; h < plots.Count; h++)
        {
            float[] b = box[plots[h].house];
            foreach (long key in Squares(b[0] - 2 * ShedReach, b[1] - 2 * ShedReach, b[2] + 2 * ShedReach, b[3] + 2 * ShedReach)) Add(near, key, h);
        }
        for (int r = 0; r < count; r++)
        {
            if (area[r] >= ShedArea) continue;
            float best = ShedReach;
            int found = -1;
            float[] xy = houses.Outline(r);
            if (!near.TryGetValue(Square(xy[0], xy[1]), out List<int> homes)) continue;
            foreach (int h in homes)
            {
                float[] b = box[plots[h].house];
                if (b[0] > box[r][2] + best || b[2] < box[r][0] - best || b[1] > box[r][3] + best || b[3] < box[r][1] - best) continue;
                for (int k = 0; k + 1 < xy.Length; k += 2)
                {
                    float d = houses.EdgeDist(plots[h].house, xy[k], xy[k + 1], best);
                    if (d < best) { best = d; found = h; }
                }
            }
            if (found < 0) continue;
            home[r] = found;
            plots[found].houses.Add(r);
        }
        return home;
    }

    const float Side = 64f;

    static long Square(double e, double n) => ((long)Math.Floor(e / Side) << 32) ^ (uint)(int)Math.Floor(n / Side);

    static IEnumerable<long> Squares(double e0, double n0, double e1, double n1)
    {
        for (int j = (int)Math.Floor(n0 / Side); j <= (int)Math.Floor(n1 / Side); j++)
            for (int i = (int)Math.Floor(e0 / Side); i <= (int)Math.Floor(e1 / Side); i++)
                yield return ((long)i << 32) ^ (uint)j;
    }

    static void Add<T>(Dictionary<long, List<T>> map, long key, T what)
    {
        if (!map.TryGetValue(key, out List<T> list)) map[key] = list = new List<T>();
        list.Add(what);
    }

    float DistTo(int plot, double e, double n, float within)
    {
        foreach (int r in plots[plot].houses) within = houses.EdgeDist(r, e, n, within);
        return within;
    }

    // From every house out through the garden round it; then each cell to the nearest house among its neighbours' ones
    void Share(int[] homeOf)
    {
        const float Far = 60f;
        var dist = new Dictionary<int, float>();
        var queue = new Queue<int>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                if (Ground(c, r) != WorldCell.Plot) continue;
                bool byHouse = false;
                for (int k = 0; k < 9 && !byHouse; k++) byHouse = Ground(c + k % 3 - 1, r + k / 3 - 1) == WorldCell.Building;
                if (!byHouse) continue;
                int at = houses.Label(MidE(c), MidN(r), (float)cell * 2f);
                if (at < 0 || homeOf[at] < 0) continue;
                int i = r * cols + c;
                owner[i] = (ushort)(homeOf[at] + 1);
                dist[i] = DistTo(homeOf[at], MidE(c), MidN(r), Far);
                queue.Enqueue(i);
            }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue(), c = i % cols, r = i / cols, own = owner[i] - 1;
            for (int k = 0; k < 9; k++)
            {
                int cc = c + k % 3 - 1, rr = r + k / 3 - 1, j = rr * cols + cc;
                if (k == 4 || cc < 0 || rr < 0 || cc >= cols || rr >= rows || owner[j] == own + 1 || Ground(cc, rr) != WorldCell.Plot) continue;
                float d = DistTo(own, MidE(cc), MidN(rr), Far);
                if (d >= Far || (dist.TryGetValue(j, out float now) && d >= now - 1e-3f)) continue;
                owner[j] = (ushort)(own + 1);
                dist[j] = d;
                queue.Enqueue(j);
            }
        }
    }

    void Measure()
    {
        for (int i = 0; i < owner.Length; i++)
        {
            if (owner[i] == 0) continue;
            Plot p = plots[owner[i] - 1];
            p.area += (float)(cell * cell);
            p.e += MidE(i % cols);
            p.n += MidN(i / cols);
        }
        foreach (Plot p in plots)
        {
            double count = p.area / (cell * cell);
            if (count < 0.5) continue;
            p.e /= count;
            p.n /= count;
        }
    }

    // ---- Borders ----

    // Where a side between two cells of different gardens is equally far from both houses
    void Lines()
    {
        // The crossing on each side between two cells: key = the cell * 2 (+ 1: the side up), value = the place
        var pieces = new Dictionary<long, List<(long from, long to)>>();
        var places = new Dictionary<long, (float e, float n)>();
        long Cross(int c0, int r0, int c1, int r1)
        {
            long key = ((long)(r0 * cols + c0) << 1) | (uint)(r1 != r0 ? 1 : 0);
            if (places.ContainsKey(key)) return key;
            int a = Owner(c0, r0), b = Owner(c1, r1);
            const float Far = 80f;
            float d0 = DistTo(b, MidE(c0), MidN(r0), Far) - DistTo(a, MidE(c0), MidN(r0), Far);
            float d1 = DistTo(a, MidE(c1), MidN(r1), Far) - DistTo(b, MidE(c1), MidN(r1), Far);
            float t = d0 > 0f && d1 > 0f ? d0 / (d0 + d1) : 0.5f;
            places[key] = ((float)(MidE(c0) + (MidE(c1) - MidE(c0)) * t), (float)(MidN(r0) + (MidN(r1) - MidN(r0)) * t));
            return key;
        }
        var ids = new int[4];
        var sides = new long[4];
        for (int r = 0; r + 1 < rows; r++)
            for (int c = 0; c + 1 < cols; c++)
            {
                ids[0] = Owner(c, r); ids[1] = Owner(c + 1, r); ids[2] = Owner(c + 1, r + 1); ids[3] = Owner(c, r + 1);
                if (ids[0] == ids[1] && ids[1] == ids[2] && ids[2] == ids[3]) continue;
                int found = 0;
                for (int k = 0; k < 4; k++)
                {
                    int a = ids[k], b = ids[(k + 1) % 4];
                    sides[k] = -1;
                    if (a < 0 || b < 0 || a == b) continue;
                    sides[k] = k == 0 ? Cross(c, r, c + 1, r) : k == 1 ? Cross(c + 1, r, c + 1, r + 1) : k == 2 ? Cross(c, r + 1, c + 1, r + 1) : Cross(c, r, c, r + 1);
                    found++;
                }
                if (found == 0) continue;
                // (one side only: the border goes out of the garden here, or into a house: the ends are drawn out below)
                if (found == 1) { for (int k = 0; k < 4; k++) if (sides[k] >= 0) Piece(ids[k], ids[(k + 1) % 4], sides[k], sides[k]); continue; }
                bool two = false;
                for (int k = 0; k < 4 && !two; k++)
                    for (int q = k + 1; q < 4 && found == 2; q++)
                    {
                        if (sides[k] < 0 || sides[q] < 0) continue;
                        int a = ids[k], b = ids[(k + 1) % 4], a2 = ids[q], b2 = ids[(q + 1) % 4];
                        if ((a != a2 || b != b2) && (a != b2 || b != a2)) continue;
                        Piece(a, b, sides[k], sides[q]);
                        two = true;
                        break;
                    }
                if (two) continue;
                // Three gardens or more meet: every border to the middle of them
                float me = 0f, mn = 0f;
                for (int k = 0; k < 4; k++) if (sides[k] >= 0) { me += places[sides[k]].e / found; mn += places[sides[k]].n / found; }
                long mid = -2 - (long)(r * cols + c);
                places[mid] = (me, mn);
                for (int k = 0; k < 4; k++) if (sides[k] >= 0) Piece(ids[k], ids[(k + 1) % 4], sides[k], mid);
            }
        void Piece(int a, int b, long from, long to)
        {
            long key = ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
            if (!pieces.TryGetValue(key, out var list)) pieces[key] = list = new List<(long, long)>();
            list.Add((from, to));
        }
        var keys = new List<long>(pieces.Keys);
        keys.Sort();
        foreach (long key in keys)
        {
            var next = new Dictionary<long, List<long>>();
            void Join(long a, long b)
            {
                if (!next.TryGetValue(a, out var l)) next[a] = l = new List<long>();
                if (a != b && !l.Contains(b)) l.Add(b);
            }
            foreach (var (from, to) in pieces[key]) { Join(from, to); Join(to, from); }
            var used = new HashSet<long>();
            var starts = new List<long>(next.Keys);
            // From the ends first, then what goes round
            starts.Sort((x, y) => { int cx = next[x].Count == 2 ? 1 : 0, cy = next[y].Count == 2 ? 1 : 0; return cx != cy ? cx.CompareTo(cy) : x.CompareTo(y); });
            foreach (long start in starts)
            {
                if (!used.Add(start)) continue;
                var chain = new List<long> { start };
                for (long at = start; ;)
                {
                    long go = long.MinValue;
                    foreach (long o in next[at]) if (!used.Contains(o)) { go = o; break; }
                    if (go == long.MinValue) break;
                    used.Add(go);
                    chain.Add(go);
                    at = go;
                }
                if (chain.Count < 2) continue;
                var pts = new List<(float e, float n)>();
                foreach (long k in chain) pts.Add(places[k]);
                Border border = Straight(pts, chain[0] >= 0, chain[chain.Count - 1] >= 0);
                if (border == null) continue;
                border.a = (int)(key >> 32);
                border.b = (int)(key & 0xffffffff);
                borders.Add(border);
            }
        }
    }

    // As few straight stretches as the line needs, its loose ends drawn out to the garden's edge or the house's wall
    Border Straight(List<(float e, float n)> pts, bool looseStart, bool looseEnd)
    {
        // (following the middle closely where straight ones would run into a house or over a street)
        List<(float e, float n)> p = Reduced(pts, Straighten);
        if (!Clear(p)) p = Reduced(pts, Careful);
        if (looseStart) p[0] = Out(p[1], p[0]);
        if (looseEnd) p[p.Count - 1] = Out(p[p.Count - 2], p[p.Count - 1]);
        float len = 0f;
        for (int i = 0; i + 1 < p.Count; i++) len += Far(p[i], p[i + 1]);
        if (len < ShortBorder) return null;
        var xy = new float[p.Count * 2];
        for (int i = 0; i < p.Count; i++) { xy[2 * i] = p[i].e; xy[2 * i + 1] = p[i].n; }
        return new Border { xy = xy };
    }

    static List<(float e, float n)> Reduced(List<(float e, float n)> pts, float off)
    {
        var keep = new bool[pts.Count];
        keep[0] = keep[pts.Count - 1] = true;
        Fewer(pts, 0, pts.Count - 1, keep, off);
        var p = new List<(float e, float n)>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) p.Add(pts[i]);
        return p;
    }

    // Inside the garden all the way (but its two ends)
    bool Clear(List<(float e, float n)> p)
    {
        for (int i = 0; i + 1 < p.Count; i++)
        {
            float len = Far(p[i], p[i + 1]);
            int n = (int)(len / 0.7f);
            for (int k = i == 0 ? 3 : 0; k < n - (i + 2 == p.Count ? 2 : 0); k++)
                if (!In(p[i].e + (p[i + 1].e - p[i].e) * k / n, p[i].n + (p[i + 1].n - p[i].n) * k / n)) return false;
        }
        return true;
    }

    static float Far((float e, float n) a, (float e, float n) b) => (float)Math.Sqrt((a.e - b.e) * (a.e - b.e) + (a.n - b.n) * (a.n - b.n));

    (float e, float n) Out((float e, float n) from, (float e, float n) end)
    {
        float len = Far(from, end);
        if (len < 0.05f) return end;
        float ue = (end.e - from.e) / len, un = (end.n - from.n) / len;
        const float Step = 0.1f, Most = 3f;
        // (a crossing just outside the outline comes back in)
        float at = 0f;
        while (at > -Math.Min(1.5f, len - 0.2f) && !In(end.e + ue * at, end.n + un * at)) at -= Step;
        if (at < 0f) return (end.e + ue * at, end.n + un * at);
        while (at < Most && In(end.e + ue * (at + Step), end.n + un * (at + Step))) at += Step;
        return at >= Most - Step ? end : (end.e + ue * at, end.n + un * at);
    }

    bool In(double e, double n) => gardens.Inside(e, n, WorldAreaKind.Garden) && houses.At(e, n) < 0;

    static void Fewer(List<(float e, float n)> p, int a, int b, bool[] keep, float off)
    {
        if (b <= a + 1) return;
        float de = p[b].e - p[a].e, dn = p[b].n - p[a].n, l2 = Math.Max(1e-6f, de * de + dn * dn), best = -1f;
        int at = -1;
        for (int i = a + 1; i < b; i++)
        {
            float t = Math.Max(0f, Math.Min(1f, ((p[i].e - p[a].e) * de + (p[i].n - p[a].n) * dn) / l2));
            float d = Far(p[i], (p[a].e + de * t, p[a].n + dn * t));
            if (d > best) { best = d; at = i; }
        }
        if (best <= off) return;
        keep[at] = true;
        Fewer(p, a, at, keep, off);
        Fewer(p, at, b, keep, off);
    }

    // ---- Kinds ----

    // (2026-12-30, Anders: "alltid något typ av staket, mur eller häck mot vägen": no open lawn, flower bed or row of stones
    // as an edge any more, not by terraces and flats either)
    static readonly (Edge kind, int weight)[] VillaFronts =
    {
        (Edge.Hedge, 25), (Edge.LowHedge, 9), (Edge.Picket, 15), (Edge.PicketColour, 7), (Edge.PicketBrick, 6), (Edge.Plank, 4), (Edge.Slats, 7), (Edge.Iron, 6),
        (Edge.Stone, 10), (Edge.BlocksBed, 8), (Edge.BlocksGravel, 3)
    };
    static readonly (Edge kind, int weight)[] RowFronts = { (Edge.LowHedge, 32), (Edge.Hedge, 26), (Edge.Iron, 14), (Edge.Picket, 8), (Edge.Slats, 6), (Edge.Stone, 7), (Edge.BlocksBed, 7) };
    static readonly (Edge kind, int weight)[] OldFronts = { (Edge.Stone, 56), (Edge.Iron, 20), (Edge.Hedge, 24) };
    // Between two gardens there is always something, and nothing that needs a front
    static readonly (Edge kind, int weight)[] Between = { (Edge.Hedge, 34), (Edge.LowHedge, 8), (Edge.Picket, 14), (Edge.PicketColour, 6), (Edge.Plank, 14), (Edge.Slats, 12), (Edge.Stone, 12) };
    static readonly (Edge kind, int weight)[] OldBetween = { (Edge.Stone, 60), (Edge.Hedge, 30), (Edge.Iron, 10) };

    static bool IsHedge(Edge k) => k == Edge.Hedge || k == Edge.LowHedge;
    static bool IsFence(Edge k) => k == Edge.Picket || k == Edge.PicketColour || k == Edge.PicketBrick || k == Edge.Plank || k == Edge.Slats || k == Edge.Iron;
    static bool IsWall(Edge k) => k == Edge.Stone || k == Edge.BlocksBed || k == Edge.BlocksGravel;

    static Edge Pick((Edge kind, int weight)[] table, float h)
    {
        int total = 0;
        foreach (var t in table) total += t.weight;
        h *= total;
        foreach (var t in table)
        {
            if (h < t.weight) return t.kind;
            h -= t.weight;
        }
        return table[0].kind;
    }

    float Dice(int plot, int what)
    {
        Plot p = plots[plot];
        return TvRandom.Hash((int)Math.Floor(p.e) * 7 + what * 1013, (int)Math.Floor(p.n) * 5 - what * 577);
    }

    static Style? Has(Plot p, Edge k) => IsHedge(k) ? p.hedge : IsFence(k) ? p.fence : IsWall(k) ? p.wall : null;

    static void Give(Plot p, Style s)
    {
        if (IsHedge(s.kind)) p.hedge = s;
        else if (IsFence(s.kind)) p.fence = s;
        else if (IsWall(s.kind)) p.wall = s;
    }

    // Whether the garden can have it: it has none of that sort yet, or this very one
    static bool Can(Plot p, Style s)
    {
        Style? has = Has(p, s.kind);
        return has == null || (has.Value.kind == s.kind && has.Value.look == s.look);
    }

    void Kinds(bool old)
    {
        for (int i = 0; i < plots.Count; i++)
        {
            Plot p = plots[i];
            p.front = new Style { kind = Pick(old ? OldFronts : p.rows ? RowFronts : VillaFronts, Dice(i, 1)), look = (int)(Dice(i, 2) * 997f) };
            Give(p, p.front);
        }
        // Two gardens may meet along several stretches: one kind for them all
        var done = new Dictionary<long, Style>();
        var options = new List<Style>();
        foreach (Border b in borders)
        {
            long key = ((long)b.a << 32) | (uint)b.b;
            if (done.TryGetValue(key, out Style same)) { b.style = same; continue; }
            Plot p = plots[b.a], q = plots[b.b];
            options.Clear();
            foreach (Plot from in new[] { p, q })
                foreach (Style? s in new[] { from.hedge, from.fence, from.wall })
                    if (s != null && Can(p, s.Value) && Can(q, s.Value)) options.Add(s.Value);
            float h = TvRandom.Hash(b.a * 31 + 5, b.b * 17 - 9), h2 = TvRandom.Hash(b.a * 13 - 7, b.b * 41 + 3);
            Style style;
            if (options.Count > 0) style = options[Math.Min(options.Count - 1, (int)(h * options.Count))];
            else
            {
                // Something new to both of them; when they have one of every sort already, only a flower bed
                style = new Style { kind = Edge.Bed, look = (int)(h2 * 997f) };
                for (int t = 0; t < 12; t++)
                {
                    var s = new Style { kind = Pick(old ? OldBetween : Between, TvRandom.Hash(b.a * 31 + 5 + t * 101, b.b * 17 - 9)), look = (int)(h2 * 997f) };
                    if (Can(p, s) && Can(q, s)) { style = s; break; }
                }
            }
            Give(p, style);
            Give(q, style);
            b.style = style;
            done[key] = style;
        }
    }

    // ---- The path from the street ----

    // The straight parts of the map's walls and fences, by 64 m squares
    Dictionary<long, List<(float ae, float an, float be, float bn)>> Walls()
    {
        var walls = new Dictionary<long, List<(float, float, float, float)>>();
        foreach (WorldLine l in layer.lines)
            switch (l.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.Fence: case WorldLineKind.HighFence: case WorldLineKind.Hedge:
                case WorldLineKind.Cliff: case WorldLineKind.SmallCliff: case WorldLineKind.EarthWall: case WorldLineKind.Barrier:
                    for (int q = 0; q + 3 < l.xy.Length; q += 2)
                    {
                        float ae = l.xy[q], an = l.xy[q + 1], be = l.xy[q + 2], bn = l.xy[q + 3];
                        foreach (long key in Squares(Math.Min(ae, be) - 1, Math.Min(an, bn) - 1, Math.Max(ae, be) + 1, Math.Max(an, bn) + 1)) Add(walls, key, (ae, an, be, bn));
                    }
                    break;
            }
        return walls;
    }

    void Paths(Dictionary<long, List<(float ae, float an, float be, float bn)>> walls)
    {
        // The cells at each garden's edge towards a street, the nearest to the house first
        var gates = new List<(float score, int c, int r, int dc, int dr)>[plots.Count];
        for (int r = 1; r + 1 < rows; r++)
            for (int c = 1; c + 1 < cols; c++)
            {
                int own = Owner(c, r);
                if (own < 0) continue;
                for (int k = 0; k < 4; k++)
                {
                    int dc = k == 0 ? 1 : k == 1 ? -1 : 0, dr = k == 2 ? 1 : k == 3 ? -1 : 0, ground = Ground(c + dc, r + dr);
                    if (ground == WorldCell.Plot || ground == WorldCell.Building || ground == WorldCell.Water || ground == WorldCell.Impassable) continue;
                    float d = houses.EdgeDist(plots[own].house, MidE(c), MidN(r), LongestPath);
                    if (d < 1.5f || d >= LongestPath) continue;
                    (gates[own] ?? (gates[own] = new List<(float, int, int, int, int)>())).Add((d + (ground == WorldCell.Paved ? 0f : 9f), c, r, dc, dr));
                }
            }
        for (int i = 0; i < plots.Count; i++)
        {
            if (gates[i] == null) continue;
            Plot p = plots[i];
            gates[i].Sort((x, y) => x.score != y.score ? x.score.CompareTo(y.score) : x.r != y.r ? x.r.CompareTo(y.r) : x.c.CompareTo(y.c));
            for (int g = 0; g < Math.Min(12, gates[i].Count) && p.path == null; g++)
            {
                var (_, c, r, dc, dr) = gates[i][g];
                double e = MidE(c), n = MidN(r);
                for (int s = 0; s < 30 && gardens.Inside(e, n, WorldAreaKind.Garden); s++) { e += dc * 0.1; n += dr * 0.1; }
                var (he, hn) = houses.Nearest(p.house, e, n);
                double len = Math.Sqrt((he - e) * (he - e) + (hn - n) * (hn - n));
                if (len < 1.8 || len > LongestPath) continue;
                bool good = true;
                for (double s = 0.4; s < len - 0.3 && good; s += 0.4)
                {
                    double pe = e + (he - e) * s / len, pn = n + (hn - n) * s / len;
                    good = In(pe, pn) && IndexAt(pe, pn) == i;
                }
                if (!good) continue;
                foreach (long key in Squares(Math.Min(e, he), Math.Min(n, hn), Math.Max(e, he), Math.Max(n, hn)))
                    if (good && walls.TryGetValue(key, out var parts))
                        foreach (var w in parts)
                            if (Meet(e, n, he, hn, w.ae, w.an, w.be, w.bn)) { good = false; break; }
                if (!good) continue;
                p.path = new Path { e0 = e, n0 = n, e1 = he, n1 = hn, width = p.rows ? 1.6f : 0.95f + 0.35f * Dice(i, 4), look = (int)(Dice(i, 5) * 997f) };
            }
        }
    }

    // Whether two straights cross, or come within a hand's breadth of it at the first one's start
    static bool Meet(double ae, double an, double be, double bn, double ce, double cn, double de, double dn)
    {
        ae -= (be - ae) * 0.1; an -= (bn - an) * 0.1;
        double Side(double pe, double pn, double qe, double qn, double e, double n) => (qe - pe) * (n - pn) - (qn - pn) * (e - pe);
        return Side(ae, an, be, bn, ce, cn) > 0 != Side(ae, an, be, bn, de, dn) > 0 && Side(ce, cn, de, dn, ae, an) > 0 != Side(ce, cn, de, dn, be, bn) > 0;
    }

    // ---- The drive and the terrace ----

    public const float DriveWidth = 2.7f;
    const float ShortDrive = 5.6f, LongDrive = 13f;

    // A drive in from the street beside the house, for a garden that has room for one
    void Drives(Dictionary<long, List<(float ae, float an, float be, float bn)>> walls)
    {
        const float Half = DriveWidth / 2f;
        var gates = new List<(float order, int c, int r, int dc, int dr)>[plots.Count];
        for (int r = 1; r + 1 < rows; r++)
            for (int c = 1; c + 1 < cols; c++)
            {
                int own = Owner(c, r);
                if (own < 0 || plots[own].rows || plots[own].area < 150f || Dice(own, 8) > 0.6f) continue;
                for (int k = 0; k < 4; k++)
                {
                    int dc = k == 0 ? 1 : k == 1 ? -1 : 0, dr = k == 2 ? 1 : k == 3 ? -1 : 0;
                    if (Ground(c + dc, r + dr) != WorldCell.Paved) continue;
                    (gates[own] ?? (gates[own] = new List<(float, int, int, int, int)>())).Add((TvRandom.Hash(c * 7 + 3, r * 5 - 11), c, r, dc, dr));
                    break;
                }
            }
        // (every garden for itself: on all the computer's cores)
        System.Threading.Tasks.Parallel.For(0, plots.Count, i =>
        {
            if (gates[i] == null) return;
            Plot p = plots[i];
            gates[i].Sort((x, y) => x.order != y.order ? x.order.CompareTo(y.order) : x.r != y.r ? x.r.CompareTo(y.r) : x.c.CompareTo(y.c));
            float best = 0f;
            int found = 0;
            for (int g = 0; g < Math.Min(16, gates[i].Count) && found < 4; g++)
            {
                var (_, c, r, dc, dr) = gates[i][g];
                for (int a = -2; a <= 2; a++)
                {
                    double turn = Math.Atan2(-dr, -dc) + a * 0.27, ue = Math.Cos(turn), un = Math.Sin(turn);
                    // (told by the cells first: most ways in run into the house or a neighbour)
                    if (Owner((int)Math.Floor((MidE(c) + ue * 3.5 - minE) / cell), (int)Math.Floor((MidN(r) + un * 3.5 - minN) / cell)) != i
                        || Owner((int)Math.Floor((MidE(c) + ue * 5.5 - minE) / cell), (int)Math.Floor((MidN(r) + un * 5.5 - minN) / cell)) != i) continue;
                    // Where it comes out: both its sides at nearly the same place, on paving
                    double Edge(double off)
                    {
                        double e = MidE(c) - un * off, n = MidN(r) + ue * off;
                        double s = 0;
                        if (gardens.Inside(e, n, WorldAreaKind.Garden)) { while (s > -4 && gardens.Inside(e + ue * (s - 0.2), n + un * (s - 0.2), WorldAreaKind.Garden)) s -= 0.2; return s <= -4 ? double.NaN : s; }
                        while (s < 4 && !gardens.Inside(e + ue * s, n + un * s, WorldAreaKind.Garden)) s += 0.2;
                        return s >= 4 ? double.NaN : s;
                    }
                    double left = Edge(Half), right = Edge(-Half);
                    if (!(Math.Abs(left - right) < 0.9)) continue;
                    double mid = Edge(0);
                    if (!(Math.Abs(left - mid) < 0.5 && Math.Abs(right - mid) < 0.5)) continue;
                    double e0 = MidE(c) + ue * mid, n0 = MidN(r) + un * mid;
                    if ((layer.At(e0 - ue * 1.5, n0 - un * 1.5) & WorldCell.BaseMask) != WorldCell.Paved) continue;
                    // How far in there is room
                    float len = 0f, by = 9f;
                    for (float s = 0.6f; s <= LongDrive; s += 0.6f)
                    {
                        bool room = true;
                        for (int side = -1; side <= 1 && room; side++)
                        {
                            double pe = e0 + ue * s - un * side * (Half + 0.35), pn = n0 + un * s + ue * side * (Half + 0.35);
                            room = In(pe, pn) && IndexAt(pe, pn) == i && (p.path == null || ToPath(p.path, pe, pn) > p.path.width / 2f + 0.3f);
                        }
                        if (!room) break;
                        len = s;
                        by = Math.Min(by, houses.EdgeDist(p.house, e0 + ue * s, n0 + un * s, 9f));
                    }
                    if (len < ShortDrive) continue;
                    double e1 = e0 + ue * len, n1 = n0 + un * len;
                    float score = 1f + Math.Min(len, 10f) * 0.1f - by * 0.2f + 0.3f * gates[i][g].order;
                    if (score <= best || AcrossWalls(walls, e0 - un * Half, n0 + ue * Half, e1 - un * Half, n1 + ue * Half) || AcrossWalls(walls, e0 + un * Half, n0 - ue * Half, e1 + un * Half, n1 - ue * Half)
                        || AcrossWalls(walls, e0, n0, e1, n1)) continue;
                    best = score;
                    found++;
                    p.drive = new Path { e0 = e0, n0 = n0, e1 = e1, n1 = n1, width = DriveWidth, look = (int)(Dice(i, 9) * 997f) };
                }
            }
        });
    }

    static bool AcrossWalls(Dictionary<long, List<(float ae, float an, float be, float bn)>> walls, double e0, double n0, double e1, double n1)
    {
        foreach (long key in Squares(Math.Min(e0, e1), Math.Min(n0, n1), Math.Max(e0, e1), Math.Max(n0, n1)))
            if (walls.TryGetValue(key, out var parts))
                foreach (var w in parts)
                    if (Meet(e0, n0, e1, n1, w.ae, w.an, w.be, w.bn)) return true;
        return false;
    }

    // The terrace: along a wall of the house with room in front of it, away from the street and in the sun when it can be
    void Patios(Dictionary<long, List<(float ae, float an, float be, float bn)>> walls)
    {
        System.Threading.Tasks.Parallel.For(0, plots.Count, i =>
        {
            Plot p = plots[i];
            if (p.area < 70f || p.rows && houses.LongHalfOf(p.house) > 22f || Dice(i, 11) > 0.85f) return;
            float[] xy = houses.Outline(p.house);
            int count = xy.Length / 2;
            float wish = 3.6f + 1.4f * Dice(i, 12), deep = 2.9f + 0.7f * Dice(i, 13);
            var spots = new List<(float score, double e, double n, float ue, float un, float wide, float deep)>();
            for (int k = 0; k < count; k++)
            {
                int q = (k + 1) % count;
                float ae = xy[2 * k], an = xy[2 * k + 1], de = xy[2 * q] - ae, dn = xy[2 * q + 1] - an, len = (float)Math.Sqrt(de * de + dn * dn);
                if (len < 3.4f) continue;
                de /= len; dn /= len;
                float wide = Math.Min(len - 0.5f, wish), ue = dn, un = -de;
                if (houses.At(ae + de * len / 2f + ue * 0.4f, an + dn * len / 2f + un * 0.4f) >= 0) { ue = -ue; un = -un; }
                for (int at = 0; at < 3; at++)
                {
                    if (at > 0 && len - wide < 1.5f) break;
                    float mid = len / 2f + (at == 0 ? 0f : at == 1 ? -1f : 1f) * (len - wide - 0.5f) / 2f;
                    double e = ae + de * mid, n = an + dn * mid;
                    float score = wide * 0.35f - un * 0.7f + 0.5f * TvRandom.Hash(i * 3 + at, k * 7 + 5);
                    if (p.path != null) score += Math.Min(12f, Far(((float)e, (float)n), ((float)p.path.e0, (float)p.path.n0))) * 0.12f;
                    spots.Add((score, e, n, ue, un, wide, deep));
                }
            }
            spots.Sort((x, y) => x.score != y.score ? y.score.CompareTo(x.score) : x.e != y.e ? x.e.CompareTo(y.e) : x.n.CompareTo(y.n));
            foreach (var t in spots)
            {
                if (!Room(i, t.e, t.n, t.ue, t.un, t.wide, t.deep)) continue;
                double de = -t.un, dn = t.ue, h = t.wide / 2f, e0 = t.e + t.ue * 0.3, n0 = t.n + t.un * 0.3, e1 = t.e + t.ue * t.deep, n1 = t.n + t.un * t.deep;
                if (AcrossWalls(walls, e0 - de * h, n0 - dn * h, e1 + de * h, n1 + dn * h) || AcrossWalls(walls, e0 + de * h, n0 + dn * h, e1 - de * h, n1 - dn * h)) continue;
                p.patio = new Patio { e = t.e, n = t.n, ue = t.ue, un = t.un, wide = t.wide, deep = t.deep, look = (int)(Dice(i, 14) * 997f) };
                break;
            }
        });
    }

    // All of a terrace and a little round it in garden i, clear of its path and drive (its outer corners first)
    bool Room(int i, double e, double n, float ue, float un, float wide, float deep)
    {
        Plot p = plots[i];
        for (int o = 4; o >= 0; o--)
            for (int s = 0; s < 5; s++)
            {
                double off = 0.35 + (deep + 0.3) * o / 4, side = wide * ((s * 4 % 5) / 4.0 - 0.5), pe = e - un * side + ue * off, pn = n + ue * side + un * off;
                if (IndexAt(pe, pn) != i || !In(pe, pn) || p.path != null && ToPath(p.path, pe, pn) < p.path.width / 2f + 0.25f || p.drive != null && ToPath(p.drive, pe, pn) < DriveWidth / 2f + 0.25f) return false;
            }
        return true;
    }

    // Beds along the hedges and fences
    void Plantings(bool old)
    {
        for (int i = 0; i < plots.Count; i++)
        {
            Plot p = plots[i];
            float h = Dice(i, 15);
            if (p.area < 45f || h > (p.rows ? 0.55f : 0.8f)) continue;
            p.planting = old ? 1 : 1 + (int)(Dice(i, 16) * 2.99f);
            float w = Dice(i, 17);
            p.frontBeds = w < 0.65f;
            p.sideBeds = w > 0.4f;
        }
    }

    // On the terrace, or within gap of it
    public static bool OnPatio(Patio t, double e, double n, float gap)
    {
        double de = e - t.e, dn = n - t.n, o = de * t.ue + dn * t.un, s = Math.Abs(dn * t.ue - de * t.un);
        return o > -gap && o < t.deep + gap && s < t.wide / 2f + gap;
    }

    // ---- What each garden has of its own ----

    static readonly (TvCityShapes.Garden kind, int weight)[] VillaThings =
    {
        (TvCityShapes.Garden.Apple, 26), (TvCityShapes.Garden.RoundBed, 18), (TvCityShapes.Garden.Bench, 14), (TvCityShapes.Garden.Fountain, 2), (TvCityShapes.Garden.Slide, 9),
        (TvCityShapes.Garden.Table, 20), (TvCityShapes.Garden.Trampoline, 9), (TvCityShapes.Garden.Flag, 7), (TvCityShapes.Garden.Washing, 7), (TvCityShapes.Garden.Greenhouse, 8),
        (TvCityShapes.Garden.Beds, 10), (TvCityShapes.Garden.Grill, 8), (TvCityShapes.Garden.Wood, 6), (TvCityShapes.Garden.Swing, 8), (TvCityShapes.Garden.Barrow, 6),
        (TvCityShapes.Garden.Sandpit, 7), (TvCityShapes.Garden.Goal, 6), (TvCityShapes.Garden.Arbour, 5),
        (TvCityShapes.Garden.Lilac, 20), (TvCityShapes.Garden.Maple, 9), (TvCityShapes.Garden.Boxwood, 9), (TvCityShapes.Garden.Thujas, 9), (TvCityShapes.Garden.Berries, 13),
        (TvCityShapes.Garden.Rockery, 11), (TvCityShapes.Garden.Pond, 7), (TvCityShapes.Garden.Loungers, 9), (TvCityShapes.Garden.BirdBath, 8), (TvCityShapes.Garden.Compost, 6),
        (TvCityShapes.Garden.FirePit, 7), (TvCityShapes.Garden.Mower, 6)
    };
    static readonly (TvCityShapes.Garden kind, int weight)[] RowThings =
    {
        (TvCityShapes.Garden.Apple, 18), (TvCityShapes.Garden.RoundBed, 22), (TvCityShapes.Garden.Bench, 26), (TvCityShapes.Garden.Fountain, 2), (TvCityShapes.Garden.Slide, 10),
        (TvCityShapes.Garden.Table, 14), (TvCityShapes.Garden.Swing, 10), (TvCityShapes.Garden.Sandpit, 12), (TvCityShapes.Garden.Washing, 6),
        (TvCityShapes.Garden.Lilac, 22), (TvCityShapes.Garden.Maple, 12), (TvCityShapes.Garden.Boxwood, 10), (TvCityShapes.Garden.Rockery, 8), (TvCityShapes.Garden.Arbour, 5)
    };
    static readonly (TvCityShapes.Garden kind, int weight)[] OldThings =
    {
        (TvCityShapes.Garden.Orange, 30), (TvCityShapes.Garden.RoundBed, 18), (TvCityShapes.Garden.Bench, 22), (TvCityShapes.Garden.Fountain, 18), (TvCityShapes.Garden.Table, 16), (TvCityShapes.Garden.Arbour, 12),
        (TvCityShapes.Garden.Boxwood, 16), (TvCityShapes.Garden.BirdBath, 8)
    };

    // What stands along the edges and in the corners of a garden, not out on its lawn
    static bool ByEdge(TvCityShapes.Garden k) => k == TvCityShapes.Garden.Lilac || k == TvCityShapes.Garden.Thujas || k == TvCityShapes.Garden.Berries || k == TvCityShapes.Garden.Compost
        || k == TvCityShapes.Garden.Wood || k == TvCityShapes.Garden.Greenhouse || k == TvCityShapes.Garden.Beds || k == TvCityShapes.Garden.Rockery || k == TvCityShapes.Garden.Arbour
        || k == TvCityShapes.Garden.Maple || k == TvCityShapes.Garden.Barrow;

    void Things(bool old)
    {
        // How far each cell is from the edge of its garden, roughly (metres)
        var room = new float[cols * rows];
        const float Dia = 1.414f;
        for (int pass = 0; pass < 2; pass++)
            for (int k = 0; k < owner.Length; k++)
            {
                int i = pass == 0 ? k : owner.Length - 1 - k, c = i % cols, r = i / cols;
                if (owner[i] == 0) continue;
                int s = pass == 0 ? -1 : 1;
                float d = pass == 0 ? 1e6f : room[i];
                void From(int cc, int rr, float step)
                {
                    bool same = Owner(cc, rr) == owner[i] - 1;
                    d = Math.Min(d, same ? room[rr * cols + cc] + step * (float)cell : step * (float)cell * 0.5f);
                }
                From(c + s, r, 1f); From(c, r + s, 1f); From(c + s, r + s, Dia); From(c - s, r + s, Dia);
                room[i] = d;
            }
        var cells = new List<int>[plots.Count];
        for (int i = 0; i < owner.Length; i++)
            if (owner[i] != 0 && room[i] > 1.4f) (cells[owner[i] - 1] ?? (cells[owner[i] - 1] = new List<int>())).Add(i);
        var placed = new List<(float e, float n, float r)>();
        for (int i = 0; i < plots.Count; i++)
        {
            if (cells[i] == null) continue;
            Plot p = plots[i];
            var table = old ? OldThings : p.rows ? RowThings : VillaThings;
            int most = Math.Min(p.rows ? 11 : 12, 1 + (int)(p.area / (p.rows ? 75f : 36f) + Dice(i, 6)));
            placed.Clear();
            var had = new HashSet<TvCityShapes.Garden>();
            int apples = 0, bushes = 0;
            // (the terrace has its own table and grill)
            if (p.patio != null) { had.Add(TvCityShapes.Garden.Table); had.Add(TvCityShapes.Garden.Grill); }
            float beds = p.planting > 0 ? 0.9f : 0f;
            for (int t = 0; t < most * 3 && placed.Count < most; t++)
            {
                TvCityShapes.Garden kind = table[0].kind;
                int total = 0;
                foreach (var w in table) total += w.weight;
                float h = Dice(i, 20 + t) * total;
                foreach (var w in table) { kind = w.kind; if (h < w.weight) break; h -= w.weight; }
                // (one of each, but apple trees and benches come two or three together)
                bool tree = kind == TvCityShapes.Garden.Apple || kind == TvCityShapes.Garden.Orange;
                if (!had.Add(kind) && !(tree && apples < 3) && !(kind == TvCityShapes.Garden.Lilac && bushes < 3) && !(p.rows && kind == TvCityShapes.Garden.Bench)) continue;
                if (tree) apples++;
                if (kind == TvCityShapes.Garden.Lilac) bushes++;
                float need = TvCityShapes.GardenRoom(kind);
                int best = -1;
                float bestScore = float.MinValue;
                foreach (int k in cells[i])
                {
                    if (room[k] < need + 0.8f + beds) continue;
                    float e = (float)MidE(k % cols), n = (float)MidN(k / cols);
                    bool free = p.path == null || ToPath(p.path, e, n) > need + 0.7f + p.path.width / 2f;
                    free = free && (p.drive == null || ToPath(p.drive, e, n) > need + 0.4f + DriveWidth / 2f) && (p.patio == null || !OnPatio(p.patio, e, n, need + 0.4f));
                    for (int q = 0; q < placed.Count && free; q++)
                        free = Far((e, n), (placed[q].e, placed[q].n)) > need + placed[q].r + 0.8f;
                    if (!free) continue;
                    float score = TvRandom.Hash(k * 7 + t * 31, k / 3 - t * 17);
                    // A bench and a table near the house, a trampoline and a goal a bit away
                    if (kind == TvCityShapes.Garden.Bench || kind == TvCityShapes.Garden.Table || kind == TvCityShapes.Garden.Grill) score -= DistTo(i, e, n, 20f) * 0.08f;
                    if (ByEdge(kind)) score -= (room[k] - need) * 0.35f;
                    if (score > bestScore) { bestScore = score; best = k; }
                }
                if (best < 0) continue;
                var at = (e: (float)MidE(best % cols), n: (float)MidN(best / cols));
                float yaw = TvRandom.Hash(best, 77) * 6.283f;
                // Benches, tables and slides turn their backs to the house or stand along it
                if (kind == TvCityShapes.Garden.Bench || kind == TvCityShapes.Garden.Arbour || kind == TvCityShapes.Garden.Slide || kind == TvCityShapes.Garden.Loungers)
                {
                    var (he, hn) = houses.Nearest(p.house, at.e, at.n);
                    yaw = (float)Math.Atan2(at.e - he, at.n - hn);
                }
                placed.Add((at.e, at.n, need));
                items.Add(new Item { kind = kind, e = at.e, n = at.n, yaw = yaw, look = (int)(TvRandom.Hash(best + 5, i) * 8f) });
            }
        }
        items.Sort((x, y) => x.e.CompareTo(y.e));
    }

    static float ToPath(Path p, double e, double n)
    {
        double de = p.e1 - p.e0, dn = p.n1 - p.n0, t = Math.Max(0, Math.Min(1, ((e - p.e0) * de + (n - p.n0) * dn) / Math.Max(1e-6, de * de + dn * dn)));
        de = p.e0 + de * t - e; dn = p.n0 + dn * t - n;
        return (float)Math.Sqrt(de * de + dn * dn);
    }
}
