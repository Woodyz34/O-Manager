using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MapImport;

// The houses a map draws as areas, each one on its own (2026-12-16, Anders and a tester on Oslo: houses grew into the
// narrow lanes between them so a lane open on the map could not be run through, and two houses stood inside each
// other). The 3D town is built from the world layer's 2 m cells, and a lane narrower than two cells has no open cell
// of its own: the cells on both sides are house cells and touch, so the two houses became one block. With the map's
// own outlines each house cell knows which house it belongs to:
//  - Label(e, n, reach): the house whose outline holds a point, else the nearest one within reach; -1 none.
//  - Touching(a, b, ...): two houses meet (a terraced row: built together) or have a lane between them (kept apart).
//  - InLane(e, n): a point outside every house, with two different houses close on either side: a lane.
// Read from the world layer's House outlines (WorldLayer.areas, maps built since RulesVersion 9/10). Plain C#: made
// once for a layer and read from any thread.
public class TvMapHouses
{
    class Poly
    {
        public float[] xy;
        public List<float[]> holes;
        public float minE, minN, maxE, maxN;
        public float area;       // without its courtyards
        public float fill;       // how much of that smallest rectangle it fills: 1 a plain rectangle
        public float longHalf;   // half the long side of the smallest rectangle round it (TvWorldBuilder.ForestHouses)
    }

    readonly List<Poly> polys = new List<Poly>();
    const float Bucket = 16f;
    readonly double minE, minN;
    readonly int cols, rows;
    readonly List<int>[] buckets;

    static readonly ConditionalWeakTable<WorldLayer, TvMapHouses> known = new ConditionalWeakTable<WorldLayer, TvMapHouses>();
    static readonly TvMapHouses none = new TvMapHouses();

    TvMapHouses() { buckets = new List<int>[0]; }

    // Null when the layer keeps no house outlines (an old map: everything as before)
    public static TvMapHouses For(WorldLayer layer)
    {
        if (layer == null || layer.areas == null || layer.areas.Count == 0) return null;
        TvMapHouses h;
        lock (known)
        {
            if (!known.TryGetValue(layer, out h))
            {
                h = Make(layer) ?? none;
                known.Add(layer, h);
            }
        }
        return h == none ? null : h;
    }

    static TvMapHouses Make(WorldLayer layer)
    {
        var h = new TvMapHouses(layer);
        return h.polys.Count == 0 ? null : h;
    }

    TvMapHouses(WorldLayer layer)
    {
        minE = layer.minE;
        minN = layer.minN;
        Poly last = null;
        WorldAreaKind lastKind = WorldAreaKind.None;
        foreach (WorldArea a in layer.areas)
        {
            if (a == null || a.xy == null || a.xy.Length < 6) continue;
            if (a.hole)
            {
                // A courtyard inside the house before it
                if (last != null && lastKind == WorldAreaKind.House) { (last.holes ?? (last.holes = new List<float[]>())).Add(a.xy); last.area -= Math.Abs(Shoelace(a.xy)); }
                continue;
            }
            lastKind = a.kind;
            last = null;
            if (a.kind != WorldAreaKind.House) continue;
            var p = new Poly { xy = a.xy, minE = a.minE, minN = a.minN, maxE = a.maxE, maxN = a.maxN };
            p.longHalf = LongHalf(a.xy, out float box);
            p.area = Math.Abs(Shoelace(a.xy));
            p.fill = box > 0f ? p.area / box : 1f;
            polys.Add(p);
            last = p;
        }
        cols = Math.Max(1, (int)Math.Ceiling(layer.cols * layer.cell / Bucket) + 1);
        rows = Math.Max(1, (int)Math.Ceiling(layer.rows * layer.cell / Bucket) + 1);
        buckets = new List<int>[cols * rows];
        for (int r = 0; r < polys.Count; r++)
        {
            Poly p = polys[r];
            int i0 = Col(p.minE - 3), i1 = Col(p.maxE + 3), j0 = Row(p.minN - 3), j1 = Row(p.maxN + 3);
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                    (buckets[j * cols + i] ?? (buckets[j * cols + i] = new List<int>())).Add(r);
        }
    }

    int Col(double e) => Math.Max(0, Math.Min(cols - 1, (int)Math.Floor((e - minE) / Bucket)));
    int Row(double n) => Math.Max(0, Math.Min(rows - 1, (int)Math.Floor((n - minN) / Bucket)));

    // The house whose outline holds the point; -1 none
    public int At(double e, double n)
    {
        List<int> list = buckets[Row(n) * cols + Col(e)];
        if (list == null) return -1;
        float x = (float)e, z = (float)n;
        foreach (int r in list)
            if (Holds(polys[r], x, z)) return r;
        return -1;
    }

    // The house whose outline holds the point, else the one whose outline is nearest within reach; -1 none
    public int Label(double e, double n, float reach)
    {
        int at = At(e, n);
        if (at >= 0) return at;
        List<int> list = buckets[Row(n) * cols + Col(e)];
        if (list == null) return -1;
        float x = (float)e, z = (float)n, best = reach;
        int found = -1;
        foreach (int r in list)
        {
            float d = EdgeDist(polys[r], x, z, best);
            if (d < best) { best = d; found = r; }
        }
        return found;
    }

    // Metres from the point to house r's outline (up to within)
    public float EdgeDist(int r, double e, double n, float within) => r < 0 || r >= polys.Count ? within : EdgeDist(polys[r], (float)e, (float)n, within);

    // Outside every house, with two different houses within reach of it: a lane (or a gap) between them
    public bool InLane(double e, double n, float reach)
    {
        if (At(e, n) >= 0) return false;
        List<int> list = buckets[Row(n) * cols + Col(e)];
        if (list == null) return false;
        float x = (float)e, z = (float)n;
        int first = -1;
        foreach (int r in list)
        {
            if (EdgeDist(polys[r], x, z, reach) >= reach) continue;
            if (first < 0) first = r;
            else if (!Touching(first, r, x, z)) return true;
        }
        return false;
    }

    // Two houses meet near (e, n) (their outlines within 0.4 m of each other there): one block, built together
    public bool Touching(int a, int b, double e, double n)
    {
        if (a == b) return true;
        if (a < 0 || b < 0 || a >= polys.Count || b >= polys.Count) return true;
        Poly pa = polys[a], pb = polys[b];
        if (pa.maxE + 0.5f < pb.minE || pb.maxE + 0.5f < pa.minE || pa.maxN + 0.5f < pb.minN || pb.maxN + 0.5f < pa.minN) return false;
        // Where their outlines come nearest to each other within a few metres of the point
        float x = (float)e, z = (float)n, best = float.MaxValue;
        float[] xy = pa.xy;
        int c = xy.Length / 2;
        for (int k = 0; k < c; k++)
        {
            float px = xy[2 * k], pz = xy[2 * k + 1];
            int q = (k + 1) % c;
            // Points along each side of a, near the place asked about
            float qx = xy[2 * q], qz = xy[2 * q + 1];
            float len = (float)Math.Sqrt((qx - px) * (qx - px) + (qz - pz) * (qz - pz));
            int steps = Math.Max(1, (int)(len / 0.5f));
            for (int s = 0; s <= steps; s++)
            {
                float sx = px + (qx - px) * s / steps, sz = pz + (qz - pz) * s / steps;
                if ((sx - x) * (sx - x) + (sz - z) * (sz - z) > 16f) continue;
                float d = EdgeDist(pb, sx, sz, 1f);
                if (d < best) best = d;
                if (best < 0.4f) return true;
            }
        }
        return best < 0.4f;
    }

    public int Count => polys.Count;

    // House r's outline (courtyards not counted), and half its long side
    public float[] Outline(int r) => polys[r].xy;
    public List<float[]> Holes(int r) => polys[r].holes;
    public bool Holds(int r, double e, double n) => Holds(polys[r], (float)e, (float)n);
    public float AreaOf(int r) => polys[r].area;
    public (float minE, float minN, float maxE, float maxN) Box(int r) => (polys[r].minE, polys[r].minN, polys[r].maxE, polys[r].maxN);
    public float LongHalfOf(int r) => polys[r].longHalf;

    // The place on house r's outline nearest to (e, n)
    public (double e, double n) Nearest(int r, double e, double n)
    {
        float[] xy = polys[r].xy;
        int c = xy.Length / 2;
        double best = double.MaxValue, fe = e, fn = n;
        for (int k = 0; k < c; k++)
        {
            int q = (k + 1) % c;
            double ax = xy[2 * k], az = xy[2 * k + 1], dx = xy[2 * q] - ax, dz = xy[2 * q + 1] - az, l2 = dx * dx + dz * dz;
            double t = l2 > 1e-8 ? Math.Max(0, Math.Min(1, ((e - ax) * dx + (n - az) * dz) / l2)) : 0;
            double px = ax + dx * t, pz = az + dz * t, d = (px - e) * (px - e) + (pz - n) * (pz - n);
            if (d < best) { best = d; fe = px; fn = pz; }
        }
        return (fe, fn);
    }

    // The forest builds a house of its own to the shape of a building no longer than this (TvWorldBuilder.ForestHouses)
    public bool ForestBuilt(int r, float maxHalf) => r >= 0 && r < polys.Count && polys[r].longHalf <= maxHalf;

    // A building a forest map's plain cottage (a rectangle, ForestHouses) is not the shape of: an L, a notch, a slanted
    // end, a big one. It gets a town's house on its own outline wherever it stands (2027-01-01, Anders: every building
    // exactly as on the map)
    public bool OwnShape(int r) => r >= 0 && r < polys.Count && polys[r].area >= 4f && (polys[r].fill < 0.94f || polys[r].longHalf > 25f);

    // One of those within reach of a place
    public bool OwnShapeNear(double e, double n, float reach)
    {
        foreach (Poly p in polys)
            if (p.minE < e + reach && p.maxE > e - reach && p.minN < n + reach && p.maxN > n - reach && p.area >= 4f && (p.fill < 0.94f || p.longHalf > 25f)) return true;
        return false;
    }

    static float Shoelace(float[] xy)
    {
        double a = 0;
        int n = xy.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++) a += ((double)xy[2 * j] - xy[0]) * ((double)xy[2 * i + 1] - xy[1]) - ((double)xy[2 * i] - xy[0]) * ((double)xy[2 * j + 1] - xy[1]);
        return (float)(a / 2);
    }

    static bool Holds(Poly p, float x, float z)
    {
        if (x < p.minE || x > p.maxE || z < p.minN || z > p.maxN) return false;
        if (!In(p.xy, x, z)) return false;
        if (p.holes != null)
            foreach (float[] h in p.holes)
                if (In(h, x, z)) return false;
        return true;
    }

    static bool In(float[] xy, float x, float z)
    {
        bool inside = false;
        int n = xy.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float xi = xy[2 * i], zi = xy[2 * i + 1], xj = xy[2 * j], zj = xy[2 * j + 1];
            if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
        }
        return inside;
    }

    static float EdgeDist(Poly p, float x, float z, float within)
    {
        if (x < p.minE - within || x > p.maxE + within || z < p.minN - within || z > p.maxN + within) return within;
        float best = within;
        float[] xy = p.xy;
        int c = xy.Length / 2;
        for (int k = 0; k < c; k++)
        {
            int q = (k + 1) % c;
            float d = Seg(x, z, xy[2 * k], xy[2 * k + 1], xy[2 * q], xy[2 * q + 1]);
            if (d < best) best = d;
        }
        return best;
    }

    static float Seg(float px, float pz, float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
        float t = l2 > 1e-8f ? Math.Max(0f, Math.Min(1f, ((px - ax) * dx + (pz - az) * dz) / l2)) : 0f;
        float qx = ax + dx * t - px, qz = az + dz * t - pz;
        return (float)Math.Sqrt(qx * qx + qz * qz);
    }

    // Half the long side of the smallest rectangle round an outline (as ForestHouses fits it)
    static float LongHalf(float[] xy, out float box)
    {
        box = 0f;
        int n = xy.Length / 2;
        float best = float.MaxValue, half = 0f;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            float ex = xy[j * 2] - xy[i * 2], ez = xy[j * 2 + 1] - xy[i * 2 + 1], l = (float)Math.Sqrt(ex * ex + ez * ez);
            if (l < 0.2f) continue;
            ex /= l; ez /= l;
            float lu = float.MaxValue, hu = float.MinValue, lv = float.MaxValue, hv = float.MinValue;
            for (int k = 0; k < n; k++)
            {
                float px = xy[k * 2] - xy[0], pz = xy[k * 2 + 1] - xy[1];
                float pu = px * ex + pz * ez, pv = -px * ez + pz * ex;
                lu = Math.Min(lu, pu); hu = Math.Max(hu, pu);
                lv = Math.Min(lv, pv); hv = Math.Max(hv, pv);
            }
            float area = (hu - lu) * (hv - lv);
            if (area < best) { best = area; half = Math.Max(hu - lu, hv - lv) * 0.5f; }
        }
        box = best == float.MaxValue ? 0f : best;
        return best == float.MaxValue ? 0f : half;
    }
}
