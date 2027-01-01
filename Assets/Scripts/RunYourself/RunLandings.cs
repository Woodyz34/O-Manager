using System;
using System.Collections.Generic;
using MapImport;

// A place by the end of a stairs with its own height (RunLandings), in the 3D world (TvWorldBuilder.LandingHeights)
public class TvLanding
{
    public const float Cell = 0.5f;
    public float minE, minN;            // the middle of cell (0, 0)
    public int cols, rows;
    public bool[] inside;               // rows * cols, row 0 at the south
    public float level;
    public float[] climb;               // a ramp (RunTownFloors.Ramps): e, n, height at the one end, the same at the other; null = level

    public float LevelAt(double e, double n)
    {
        if (climb == null) return level;
        double dx = climb[3] - climb[0], dz = climb[4] - climb[1], t = ((e - climb[0]) * dx + (n - climb[1]) * dz) / Math.Max(1e-6, dx * dx + dz * dz);
        return climb[2] + (climb[5] - climb[2]) * (float)Math.Max(0.0, Math.Min(1.0, t));
    }

    public bool At(double e, double n)
    {
        int c = (int)Math.Round((e - minE) / Cell), r = (int)Math.Round((n - minN) / Cell);
        return c >= 0 && r >= 0 && c < cols && r < rows && inside[r * cols + c];
    }
}

// The landings of a town's stairs (2026-12-12, Anders on the covered way down from the Carignano bridge at 2929,1470:
// "nästan omöjligt att ta sig ned ... marken ska vara på den nivån istället", use the stairs to get as high as possible, the
// way may well stand a bit over the ground). The height grid has 2 m cells and a walled way is often no wider than that, so
// its cells are all wall, and its floor got the land's height between the streets: a drop of some metres where it opens
// onto the street, with stairs a few metres further in that hardly climbed. Worked out here from the map's lines, on half
// metre cells round each stairs' end:
//  - a short way between walls from a stairs out to a wide street is level with that street;
//  - a closed landing between two stairs lies so that the stairs on both sides of it climb equally steeply;
//  - an end on a wide street, or on a long walled way, keeps the height it has.
// Only where such a short way stood more than half a metre off its street; everything else is as it was.
public static class RunLandings
{
    const float Half = 14f;             // m: looked at so far round a stairs' end
    const float Wide = 2.3f;            // a place a circle of this radius has room in is a street or a yard, not a walled way
    const float WayMax = 45f;           // m2: a bigger walled way is a lane with heights of its own
    const float ClosedMax = 70f;        // m2: a bigger closed place is a yard
    const float Jump = 0.5f;
    const float Steepest = 1.15f;

    class Node
    {
        public int id = -1;             // a landing's number, -1: no landing (an end that keeps its height)
        public float level;
        public bool open;               // a landing that opens onto a street: at its level
        public bool off;                // ... and stood off it
        public TvLanding place;
    }

    public static List<TvLanding> Find(TvHeights g, WorldLayer layer, TvTown town, Action<string> log = null)
    {
        var made = new List<TvLanding>();
        if (g == null || g.h == null || layer == null || town == null || town.stairs.Count == 0) return made;
        // The walls, in squares
        const float Sq = 8f;
        var walls = new Dictionary<long, List<float[]>>();
        long Key(float e, float n) => (long)Math.Floor(e / Sq) * 1000003L + (long)Math.Floor(n / Sq);
        void Put(float ax, float az, float bx, float bz)
        {
            var s = new[] { ax, az, bx, bz };
            for (float n = (float)Math.Floor(Math.Min(az, bz) / Sq) * Sq; n <= Math.Max(az, bz); n += Sq)
                for (float e = (float)Math.Floor(Math.Min(ax, bx) / Sq) * Sq; e <= Math.Max(ax, bx); e += Sq)
                {
                    long k = Key(e + 0.01f, n + 0.01f);
                    if (!walls.TryGetValue(k, out var l)) walls[k] = l = new List<float[]>();
                    l.Add(s);
                }
        }
        foreach (WorldLine l in layer.lines)
        {
            switch (l.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.Cliff: case WorldLineKind.SmallCliff:
                case WorldLineKind.EarthBank: case WorldLineKind.Fence: case WorldLineKind.HighFence: case WorldLineKind.Hedge: case WorldLineKind.Barrier:
                    break;
                default:
                    continue;
            }
            if (l.xy == null) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2) Put((float)l.xy[q], (float)l.xy[q + 1], (float)l.xy[q + 2], (float)l.xy[q + 3]);
        }
        foreach (float[] t in town.tags)
            if (t != null) for (int q = 0; q + 3 < t.Length; q += 2) Put(t[q], t[q + 1], t[q + 2], t[q + 3]);

        float HeightAt(float e, float n)
        {
            float x = Math.Max(0f, Math.Min(g.cols - 1.001f, (e - g.minx) / g.cell)), y = Math.Max(0f, Math.Min(g.rows - 1.001f, (n - g.miny) / g.cell));
            int i = (int)x, j = (int)y;
            float u = x - i, v = y - j;
            int k = j * g.cols + i;
            return (g.h[k] * (1f - u) + g.h[k + 1] * u) * (1f - v) + (g.h[k + g.cols] * (1f - u) + g.h[k + g.cols + 1] * u) * v;
        }
        bool House(float e, float n)
        {
            for (int dy = -1; dy <= 1; dy += 2)
                for (int dx = -1; dx <= 1; dx += 2)
                {
                    int b = layer.At(e + dx * 0.4f, n + dy * 0.4f) & WorldCell.BaseMask;
                    if (b != WorldCell.Building && b != WorldCell.Water) return false;
                }
            return true;
        }

        // In a tunnel or just outside its mouth: the tunnel's own floor is the height there
        bool ByTunnel(float e, float n)
        {
            for (int q = 0; q < town.tunnels.Count; q++)
            {
                float[] t = town.tunnels[q];
                if (t == null || t.Length < 4) continue;
                float half = Math.Max(1.2f, (q < town.tunnelWidths.Count ? town.tunnelWidths[q] : 0f) / 2f) + 0.5f;
                for (int p = 0; p + 3 < t.Length; p += 2)
                {
                    float wx = t[p + 2] - t[p], wz = t[p + 3] - t[p + 1], wl = (float)Math.Sqrt(wx * wx + wz * wz);
                    if (wl < 0.05f) continue;
                    wx /= wl; wz /= wl;
                    float along = (e - t[p]) * wx + (n - t[p + 1]) * wz, off = Math.Abs(-(e - t[p]) * wz + (n - t[p + 1]) * wx);
                    if (off <= half && along >= -3f && along <= wl + 3f) return true;
                }
            }
            return false;
        }

        const float C5 = TvLanding.Cell;
        int D = (int)(2f * Half / C5) + 1;
        var segs = new List<float[]>();
        var shut = new bool[D * D];
        var room = new float[D * D];
        var wide = new bool[D * D];
        var seen = new bool[D * D];
        var found = new List<(double e, double n, Node node)>();    // a cell of each landing, to know it again from its other stairs

        Node End(int s, bool last)
        {
            float[] c = town.stairs[s];
            int a = last ? c.Length - 2 : 0, b = last ? c.Length - 4 : 2;
            float dx = c[a] - c[b], dz = c[a + 1] - c[b + 1], dl = (float)Math.Sqrt(dx * dx + dz * dz);
            if (dl < 0.05f) return null;
            dx /= dl; dz /= dl;
            float se = c[a] + dx * 0.9f, sn = c[a + 1] + dz * 0.9f;
            foreach (var f in found) if (f.node.place.At(se, sn)) return f.node;
            // (cells on a grid the whole map shares)
            float e0 = (float)Math.Round((se - Half) / C5) * C5, n0 = (float)Math.Round((sn - Half) / C5) * C5;
            segs.Clear();
            for (float n = n0 - Sq; n <= n0 + 2f * Half + Sq; n += Sq)
                for (float e = e0 - Sq; e <= e0 + 2f * Half + Sq; e += Sq)
                    if (walls.TryGetValue(Key(e, n), out var l)) foreach (float[] w in l) if (!segs.Contains(w)) segs.Add(w);
            float Near(float e, float n)
            {
                float best = 9f;
                foreach (float[] w in segs)
                {
                    float wx = w[2] - w[0], wz = w[3] - w[1], l2 = wx * wx + wz * wz;
                    float t = l2 > 1e-6f ? Math.Max(0f, Math.Min(1f, ((e - w[0]) * wx + (n - w[1]) * wz) / l2)) : 0f;
                    float qx = w[0] + wx * t - e, qz = w[1] + wz * t - n;
                    best = Math.Min(best, (float)Math.Sqrt(qx * qx + qz * qz));
                }
                return best;
            }
            bool Crosses(float ax, float az, float bx, float bz)
            {
                foreach (float[] w in segs)
                {
                    float d1 = (w[2] - w[0]) * (az - w[1]) - (w[3] - w[1]) * (ax - w[0]), d2 = (w[2] - w[0]) * (bz - w[1]) - (w[3] - w[1]) * (bx - w[0]);
                    float d3 = (bx - ax) * (w[1] - az) - (bz - az) * (w[0] - ax), d4 = (bx - ax) * (w[3] - az) - (bz - az) * (w[2] - ax);
                    if (d1 * d2 <= 0f && d3 * d4 <= 0f) return true;
                }
                return false;
            }
            // The cells in a house or on a stairs, and the room round each of the others
            for (int k = 0; k < D * D; k++)
            {
                float e = e0 + k % D * C5, n = n0 + k / D * C5;
                shut[k] = House(e, n);
                room[k] = shut[k] ? 0f : Near(e, n);
                wide[k] = false;
                seen[k] = false;
            }
            for (int q = 0; q < town.stairs.Count; q++)
            {
                float[] st = town.stairs[q];
                float half = Math.Max(0.6f, (q < town.stairWidths.Count && town.stairWidths[q] > 0.5f ? town.stairWidths[q] : 2f) / 2f);
                for (int p = 0; p + 3 < st.Length; p += 2)
                {
                    if (Math.Min(st[p], st[p + 2]) > e0 + 2f * Half + 2f || Math.Max(st[p], st[p + 2]) < e0 - 2f || Math.Min(st[p + 1], st[p + 3]) > n0 + 2f * Half + 2f || Math.Max(st[p + 1], st[p + 3]) < n0 - 2f) continue;
                    float wx = st[p + 2] - st[p], wz = st[p + 3] - st[p + 1], wl = (float)Math.Sqrt(wx * wx + wz * wz);
                    if (wl < 0.05f) continue;
                    wx /= wl; wz /= wl;
                    for (int k = 0; k < D * D; k++)
                    {
                        float x = e0 + k % D * C5 - st[p], z = n0 + k / D * C5 - st[p + 1], t = x * wx + z * wz, o = Math.Abs(-x * wz + z * wx);
                        // (a narrow way's stairs fill it from wall to wall)
                        if (t >= -0.1f && t <= wl + 0.1f && o <= half + 0.4f) shut[k] = true;
                    }
                }
            }
            int rr = (int)Math.Ceiling(Wide / C5);
            for (int k = 0; k < D * D; k++)
            {
                if (shut[k] || room[k] < Wide) continue;
                int i = k % D, j = k / D;
                // (no house, and no stairs, in the circle either)
                bool free = true;
                for (int dj = -rr; dj <= rr && free; dj++)
                    for (int di = -rr; di <= rr && free; di++)
                        if (di * di + dj * dj <= rr * rr && i + di >= 0 && j + dj >= 0 && i + di < D && j + dj < D && shut[(j + dj) * D + i + di]) free = false;
                if (!free) continue;
                for (int dj = -rr; dj <= rr; dj++)
                    for (int di = -rr; di <= rr; di++)
                        if (di * di + dj * dj <= rr * rr && i + di >= 0 && j + dj >= 0 && i + di < D && j + dj < D && room[(j + dj) * D + i + di] >= 0.3f) wide[(j + dj) * D + i + di] = true;
            }
            // (the cells right by a wall: only on the street's own side of it)
            for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k < D * D; k++)
                {
                    int i = k % D, j = k / D;
                    if (wide[k] || shut[k] || room[k] >= 0.3f || i == 0 || j == 0 || i == D - 1 || j == D - 1) continue;
                    foreach (int m in new[] { k + 1, k - 1, k + D, k - D })
                        if (wide[m] && !Crosses(e0 + i * C5, n0 + j * C5, e0 + m % D * C5, n0 + m / D * C5)) { wide[k] = true; break; }
                }
            var keeps = new Node { level = HeightAt(se, sn) };
            int from = (int)Math.Round((sn - n0) / C5) * D + (int)Math.Round((se - e0) / C5);
            if (shut[from])
            {
                int next = (int)Math.Round((sn + dz * 0.6f - n0) / C5) * D + (int)Math.Round((se + dx * 0.6f - e0) / C5);
                if (shut[next]) return keeps;
                from = next;
            }
            if (wide[from]) return keeps;
            // The walled place, out to where it opens
            var cells = new List<int>();
            var mouth = new List<int>();
            var todo = new Queue<int>();
            seen[from] = true;
            todo.Enqueue(from);
            while (todo.Count > 0)
            {
                int k = todo.Dequeue();
                int i = k % D, j = k / D;
                if (i == 0 || j == 0 || i == D - 1 || j == D - 1) return keeps;
                cells.Add(k);
                if (cells.Count * C5 * C5 > ClosedMax) return keeps;
                for (int d = 0; d < 4; d++)
                {
                    int m = k + (d == 0 ? 1 : d == 1 ? -1 : d == 2 ? D : -D);
                    if (seen[m] || shut[m]) continue;
                    if (Crosses(e0 + i * C5, n0 + j * C5, e0 + m % D * C5, n0 + m / D * C5)) continue;
                    seen[m] = true;
                    if (wide[m]) mouth.Add(m); else todo.Enqueue(m);
                }
            }
            if (cells.Count < 4) return keeps;
            foreach (int k in cells) if (ByTunnel(e0 + k % D * C5, n0 + k / D * C5)) return keeps;
            var node = new Node { id = found.Count, level = keeps.level, open = mouth.Count > 0 };
            if (node.open)
            {
                if (cells.Count * C5 * C5 > WayMax || mouth.Count < 2) return keeps;
                // The street's height there, at the nearest points of it with room round them
                float lo = float.MaxValue, hi = float.MinValue, sum = 0f;
                foreach (int m in mouth)
                {
                    float best = float.MaxValue, y = 0f;
                    for (int dj = -rr - 2; dj <= rr + 2; dj++)
                        for (int di = -rr - 2; di <= rr + 2; di++)
                        {
                            int i = m % D + di, j = m / D + dj;
                            if (i < 0 || j < 0 || i >= D || j >= D) continue;
                            int q = j * D + i;
                            if (!wide[q] || shut[q] || room[q] < Wide - 0.1f || di * di + dj * dj >= best) continue;
                            if (Crosses(e0 + m % D * C5, n0 + m / D * C5, e0 + i * C5, n0 + j * C5)) continue;
                            best = di * di + dj * dj;
                            y = HeightAt(e0 + i * C5, n0 + j * C5);
                        }
                    if (best == float.MaxValue) continue;
                    lo = Math.Min(lo, y); hi = Math.Max(hi, y); sum += y;
                }
                // (opening onto two streets at different heights: a way between them, as it is)
                if (hi < lo || hi - lo > 1.2f) return keeps;
                node.level = (lo + hi) / 2f;
                float mean = 0f;
                foreach (int k in cells) mean += HeightAt(e0 + k % D * C5, n0 + k / D * C5);
                node.off = Math.Abs(mean / cells.Count - node.level) > Jump;
            }
            int i0 = D, i1 = 0, j0 = D, j1 = 0;
            foreach (int k in cells) { i0 = Math.Min(i0, k % D); i1 = Math.Max(i1, k % D); j0 = Math.Min(j0, k / D); j1 = Math.Max(j1, k / D); }
            var place = new TvLanding { minE = e0 + i0 * C5, minN = n0 + j0 * C5, cols = i1 - i0 + 1, rows = j1 - j0 + 1 };
            place.inside = new bool[place.cols * place.rows];
            foreach (int k in cells) place.inside[(k / D - j0) * place.cols + k % D - i0] = true;
            node.place = place;
            found.Add((e0 + from % D * C5, n0 + from / D * C5, node));
            return node;
        }

        var ways = new List<(Node a, Node b, float len, int s)>();
        for (int s = 0; s < town.stairs.Count; s++)
        {
            float[] c = town.stairs[s];
            if (c == null || c.Length < 4) continue;
            float len = TvTown.Length(c);
            if (len < 0.5f) continue;
            Node a = End(s, false), b = End(s, true);
            if (a != null && b != null && a != b) ways.Add((a, b, len, s));
        }
        // Each set of stairs joined by closed landings, where a short way out to a street stood off it
        var done = new HashSet<int>();
        for (int w0 = 0; w0 < ways.Count; w0++)
        {
            if (done.Contains(w0)) continue;
            var group = new List<int> { w0 };
            done.Add(w0);
            for (int q = 0; q < group.Count; q++)
                for (int w = 0; w < ways.Count; w++)
                {
                    if (done.Contains(w)) continue;
                    var x = ways[group[q]]; var y = ways[w];
                    bool Meets(Node n) => n.id >= 0 && (n == y.a || n == y.b);
                    if (Meets(x.a) || Meets(x.b)) { done.Add(w); group.Add(w); }
                }
            bool off = false, held = false;
            foreach (int w in group) foreach (Node n in new[] { ways[w].a, ways[w].b }) { off |= n.open && n.off; held |= n.id < 0; }
            if (!off) continue;
            var free = new HashSet<Node>();
            var all = new HashSet<Node>();
            foreach (int w in group) foreach (Node n in new[] { ways[w].a, ways[w].b }) if (n.id >= 0) { all.Add(n); if (!n.open) free.Add(n); }
            for (int it = 0; it < 200; it++)
                foreach (Node n in free)
                {
                    float sw = 0f, sum = 0f;
                    foreach (int w in group)
                    {
                        Node o = ways[w].a == n ? ways[w].b : ways[w].b == n ? ways[w].a : null;
                        if (o == null) continue;
                        sw += 1f / ways[w].len; sum += o.level / ways[w].len;
                    }
                    if (sw > 0f) n.level = sum / sw;
                }
            float steepest = 0f;
            foreach (int w in group) steepest = Math.Max(steepest, Math.Abs(ways[w].a.level - ways[w].b.level) / ways[w].len);
            if (steepest > Steepest) { log?.Invoke($"landings: at {ways[w0].a.place?.minE:0},{ways[w0].a.place?.minN:0} too steep ({steepest:0.0}), left as it was"); continue; }
            foreach (Node n in all)
            {
                n.place.level = n.level;
                made.Add(n.place);
                log?.Invoke($"landings: {n.place.minE:0},{n.place.minN:0} {(n.open ? "level with its street" : "between its stairs")} at {n.level:0.0} m, steepest stairs {steepest:0.00}");
            }
        }
        return made;
    }
}
