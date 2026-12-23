using System;
using System.Collections.Generic;
using MapImport;

// The ways over water in a town lie level from bank to bank (2026-12-23, Anders on Tranås by the north roundabout: a
// street between two lakes ran down to the water and up again; "helt platt ... från de punkterna som de sitter fast i på
// båda sidorna", "någon meter upp från vattnet"). The contours give no height for such a street: between two banks they
// only know the water, so the ground sank to it. Here, once when a map is loaded, before the pieces are built:
//  - a lake's surface is one level where it lies still (the contours let it climb against a street or a bank);
//  - a paved strip with water on both sides runs straight from the height of the one bank to the other's, never lower than
//    a metre over the water, and the streets up to it follow over their last 14 m;
//  - the land at a bridge's ends is as high as its deck has to be over the water, so the deck needs no ramps.
// Only the height grid is changed, so every piece, the runner, the people and the TV controls see the same ground.
public static class RunCauseways
{
    const float MostWide = 16f;         // from water to water across a street on a causeway
    const float OverWater = 1.1f;       // its least height over the map's height of the water
    const float WayIn = 14f, Verge = 5f;// how far in on land it is evened out: along paving, over grass
    const float LakeReach = 40f, LakeMost = 2f;     // a lake's surface: the lowest water within this reach, at most so much lower
    const float BankReach = 8f;         // the grass by a lowered water follows it down over this
    const float MostRaise = 4f;

    public static TvHeights Apply(TvHeights ground, WorldLayer layer, TvTown town, Action<string> log = null)
    {
        if (ground == null || ground.h == null || layer == null || town == null || ground.cell > 4f || ground.cell < 0.5f) return ground;
        int C = ground.cols, R = ground.rows, n = C * R;
        float cell = ground.cell;
        var kind = new byte[n];
        for (int r = 0; r < R; r++)
            for (int c = 0; c < C; c++)
                kind[r * C + c] = (byte)(layer.At(ground.minx + (double)c * cell, ground.miny + (double)r * cell) & WorldCell.BaseMask);
        int wet = DropPonds(kind, C, R, (int)(120f / (cell * cell)));
        if (wet == 0) return ground;
        var h = (float[])ground.h.Clone();
        var level = StillWater(h, kind, C, R, cell);
        int strips = 0, bridges = 0;
        bool[] byTunnel = ByTunnels(town, ground);
        // What is free to move, and what it is held to (NaN: the ground as it is)
        var strip = FindStrips(kind, C, R, cell, out strips);
        var hold = new float[n];
        for (int k = 0; k < n; k++) hold[k] = float.NaN;
        BridgeEnds(town, ground, h, level, kind, strip, hold, ref bridges);
        if (strips > 0 || bridges > 0) Level(h, level, kind, strip, hold, byTunnel, C, R, cell);
        log?.Invoke("causeways " + strips + ", bridges with raised ends " + bridges);
        return new TvHeights
        {
            cell = cell, minx = ground.minx, miny = ground.miny, rows = R, cols = C, h = h,
            land = ground.land, landings = ground.landings
        };
    }

    // Fountains, basins and garden ponds are not a lake: their cells count as land here. Returns the water cells left
    static int DropPonds(byte[] kind, int C, int R, int least)
    {
        int left = 0;
        var seen = new bool[kind.Length];
        var part = new List<int>();
        for (int s = 0; s < kind.Length; s++)
        {
            if (seen[s] || kind[s] != WorldCell.Water) continue;
            part.Clear();
            part.Add(s);
            seen[s] = true;
            for (int q = 0; q < part.Count; q++)
            {
                int k = part[q], c = k % C, r = k / C;
                for (int d = 0; d < 4; d++)
                {
                    int cc = c + (d == 0 ? 1 : d == 1 ? -1 : 0), rr = r + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (cc < 0 || rr < 0 || cc >= C || rr >= R) continue;
                    int m = rr * C + cc;
                    if (seen[m] || kind[m] != WorldCell.Water) continue;
                    seen[m] = true;
                    part.Add(m);
                }
            }
            if (part.Count < least) foreach (int k in part) kind[k] = WorldCell.Paved;
            else left += part.Count;
        }
        return left;
    }

    // The water's level at each water cell (NaN on land): the lowest water that can be reached within 40 m, evened out, so
    // a lake is flat and a river still falls along its way. The heights of the water and of the grass by it follow.
    static float[] StillWater(float[] h, byte[] kind, int C, int R, float cell)
    {
        int n = h.Length;
        var wet = new List<int>();
        var at = new int[n];
        for (int k = 0; k < n; k++)
        {
            at[k] = -1;
            int c = k % C, r = k / C;
            if (kind[k] == WorldCell.Water && c > 0 && r > 0 && c < C - 1 && r < R - 1) { at[k] = wet.Count; wet.Add(k); }
        }
        int m = wet.Count;
        var next = new int[m * 4];
        for (int i = 0; i < m; i++)
        {
            int k = wet[i];
            next[i * 4] = at[k + 1]; next[i * 4 + 1] = at[k - 1]; next[i * 4 + 2] = at[k + C]; next[i * 4 + 3] = at[k - C];
        }
        float[] a = new float[m], b = new float[m];
        for (int i = 0; i < m; i++) a[i] = h[wet[i]];
        int reach = (int)(LakeReach / cell);
        for (int pass = 0; pass < reach + 12; pass++)
        {
            for (int i = 0; i < m; i++)
            {
                float v = a[i], sum = a[i];
                int count = 1;
                for (int d = 0; d < 4; d++)
                {
                    int o = next[i * 4 + d];
                    if (o < 0) continue;
                    if (a[o] < v) v = a[o];
                    sum += a[o];
                    count++;
                }
                b[i] = pass < reach ? v : sum / count;
            }
            (a, b) = (b, a);
        }
        var level = new float[n];
        for (int k = 0; k < n; k++) level[k] = float.NaN;
        // How much lower the water came, carried in over the grass
        var down = new float[n];
        var dist = new float[n];
        for (int k = 0; k < n; k++) dist[k] = float.MaxValue;
        var ring = new Queue<int>();
        for (int i = 0; i < m; i++)
        {
            int k = wet[i];
            float v = Math.Max(a[i], h[k] - LakeMost);
            down[k] = h[k] - v;
            h[k] = level[k] = v;
            dist[k] = 0f;
            if (down[k] > 0.05f) ring.Enqueue(k);
        }
        while (ring.Count > 0)
        {
            int k = ring.Dequeue(), c = k % C, r = k / C;
            for (int d = 0; d < 4; d++)
            {
                int cc = c + (d == 0 ? 1 : d == 1 ? -1 : 0), rr = r + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (cc < 0 || rr < 0 || cc >= C || rr >= R) continue;
                int o = rr * C + cc;
                float far = dist[k] + cell;
                if (far >= BankReach || far >= dist[o] - 1e-3f || kind[o] == WorldCell.Water || kind[o] == WorldCell.Paved || kind[o] == WorldCell.Building) continue;
                dist[o] = far;
                down[o] = down[k];
                ring.Enqueue(o);
            }
        }
        for (int k = 0; k < n; k++)
            if (kind[k] != WorldCell.Water && dist[k] < BankReach) h[k] -= down[k] * (1f - dist[k] / BankReach);
        return level;
    }

    static readonly float[] AxisX = { 1f, 0.924f, 0.707f, 0.383f, 0f, -0.383f, -0.707f, -0.924f }, AxisZ = { 0f, 0.383f, 0.707f, 0.924f, 1f, 0.924f, 0.707f, 0.383f };

    // The land cells of the paved strips with water on both sides, that lead from one bank to another
    static bool[] FindStrips(byte[] kind, int C, int R, float cell, out int count)
    {
        int n = kind.Length;
        count = 0;
        var strip = new bool[n];
        // (only near water)
        var near = new bool[n];
        int reach = (int)(MostWide / cell);
        for (int k = 0; k < n; k++)
        {
            if (kind[k] != WorldCell.Water) continue;
            int c = k % C, r = k / C;
            if (c > 0 && c < C - 1 && r > 0 && r < R - 1 && kind[k - 1] == WorldCell.Water && kind[k + 1] == WorldCell.Water && kind[k - C] == WorldCell.Water && kind[k + C] == WorldCell.Water) continue;
            for (int rr = Math.Max(0, r - reach); rr <= Math.Min(R - 1, r + reach); rr++)
                for (int cc = Math.Max(0, c - reach); cc <= Math.Min(C - 1, c + reach); cc++) near[rr * C + cc] = true;
        }
        int steps = (int)(MostWide / (cell * 0.5f));
        for (int k = 0; k < n; k++)
        {
            if (!near[k] || kind[k] == WorldCell.Water || kind[k] == WorldCell.Building) continue;
            int c = k % C, r = k / C;
            for (int a = 0; a < 8 && !strip[k]; a++)
            {
                int hits = 0, way = 0;
                bool paved = kind[k] == WorldCell.Paved, shut = false;
                for (int side = -1; side <= 1; side += 2)
                    for (int s = 1; s <= steps - way; s++)
                    {
                        int cc = (int)Math.Round(c + AxisX[a] * side * s * 0.5f), rr = (int)Math.Round(r + AxisZ[a] * side * s * 0.5f);
                        if (cc < 0 || rr < 0 || cc >= C || rr >= R) break;
                        byte q = kind[rr * C + cc];
                        if (q == WorldCell.Building) { shut = true; break; }
                        if (q == WorldCell.Paved) paved = true;
                        if (q != WorldCell.Water) continue;
                        hits++;
                        way += s;
                        break;
                    }
                if (hits == 2 && paved && !shut) strip[k] = true;
            }
        }
        // Each strip in one piece: long enough, and with paving going on from it at two ends or more
        var seen = new bool[n];
        var part = new List<int>();
        for (int s0 = 0; s0 < n; s0++)
        {
            if (!strip[s0] || seen[s0]) continue;
            part.Clear();
            part.Add(s0);
            seen[s0] = true;
            int paved = 0;
            for (int q = 0; q < part.Count; q++)
            {
                int k = part[q];
                if (kind[k] == WorldCell.Paved) paved++;
                ForRound(k, C, R, o => { if (strip[o] && !seen[o]) { seen[o] = true; part.Add(o); } });
            }
            if (paved >= 4 && Ends(part, strip, kind, C, R, (int)(10f / cell)) >= 2) count++;
            else foreach (int k in part) strip[k] = false;
        }
        return strip;
    }

    static void ForRound(int k, int C, int R, Action<int> act)
    {
        int c = k % C, r = k / C;
        for (int dr = -1; dr <= 1; dr++)
            for (int dc = -1; dc <= 1; dc++)
                if ((dr != 0 || dc != 0) && c + dc >= 0 && r + dr >= 0 && c + dc < C && r + dr < R) act((r + dr) * C + c + dc);
    }

    // In how many separate places the paving goes on out of a strip
    static int Ends(List<int> part, bool[] strip, byte[] kind, int C, int R, int reach)
    {
        var dist = new Dictionary<int, int>();
        var out0 = new List<int>();
        foreach (int k in part) ForRound(k, C, R, o => { if (!strip[o] && kind[o] == WorldCell.Paved && !dist.ContainsKey(o)) { dist[o] = 1; out0.Add(o); } });
        for (int q = 0; q < out0.Count; q++)
        {
            int k = out0[q], d = dist[k];
            if (d >= reach) continue;
            ForRound(k, C, R, o => { if (!strip[o] && kind[o] == WorldCell.Paved && !dist.ContainsKey(o)) { dist[o] = d + 1; out0.Add(o); } });
        }
        int groups = 0;
        var seen = new HashSet<int>();
        foreach (int s in out0)
        {
            if (!seen.Add(s)) continue;
            var group = new List<int> { s };
            for (int q = 0; q < group.Count; q++) ForRound(group[q], C, R, o => { if (dist.ContainsKey(o) && seen.Add(o)) group.Add(o); });
            if (group.Count >= 3) groups++;
        }
        return groups;
    }

    // The cells by a tunnel's mouths and over it: they keep their heights (the way down to it is dug from them)
    static bool[] ByTunnels(TvTown town, TvHeights g)
    {
        var by = new bool[g.h.Length];
        for (int t = 0; t < town.tunnels.Count; t++)
        {
            float half = Math.Min(20f, (t < town.tunnelWidths.Count ? town.tunnelWidths[t] : 0f) / 2f) + 4f;
            Mark(town.tunnels[t], half, 8f);
        }
        for (int s = 0; s < town.stairs.Count; s++) Mark(town.stairs[s], (s < town.stairWidths.Count ? town.stairWidths[s] : 2f) / 2f + 2f, 2f);
        return by;

        void Mark(float[] xy, float half, float beyond)
        {
            for (int q = 0; q + 3 < xy.Length; q += 2)
            {
                double ax = xy[q], az = xy[q + 1], bx = xy[q + 2], bz = xy[q + 3], l = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (l < 0.01) continue;
                double ux = (bx - ax) / l, uz = (bz - az) / l, pad = half + beyond;
                int c0 = Math.Max(0, (int)((Math.Min(ax, bx) - pad - g.minx) / g.cell)), c1 = Math.Min(g.cols - 1, (int)((Math.Max(ax, bx) + pad - g.minx) / g.cell) + 1);
                int r0 = Math.Max(0, (int)((Math.Min(az, bz) - pad - g.miny) / g.cell)), r1 = Math.Min(g.rows - 1, (int)((Math.Max(az, bz) + pad - g.miny) / g.cell) + 1);
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        double x = g.minx + c * (double)g.cell - ax, z = g.miny + r * (double)g.cell - az, a = x * ux + z * uz, o = Math.Abs(-x * uz + z * ux);
                        if (a > -beyond && a < l + beyond && o < half) by[r * g.cols + c] = true;
                    }
            }
        }
    }

    // The land at a bridge's ends held at its deck's height over the water (TvWorldBuilder.ProfileOf)
    static void BridgeEnds(TvTown town, TvHeights g, float[] h, float[] level, byte[] kind, bool[] strip, float[] hold, ref int count)
    {
        int C = g.cols, R = g.rows;
        for (int b = 0; b < town.bridges.Count; b++)
        {
            float[] xy = town.bridges[b];
            int flags = b < town.bridgeFlags.Count ? town.bridgeFlags[b] : 0;
            float water = float.NaN;
            for (int q = 0; q + 3 < xy.Length; q += 2)
            {
                double l = Math.Sqrt((xy[q + 2] - xy[q]) * (double)(xy[q + 2] - xy[q]) + (xy[q + 3] - xy[q + 1]) * (double)(xy[q + 3] - xy[q + 1]));
                int parts = Math.Max(1, (int)(l / 1.5));
                for (int i = 0; i <= parts; i++)
                {
                    int c = (int)Math.Round((xy[q] + (xy[q + 2] - xy[q]) * (double)i / parts - g.minx) / g.cell), r = (int)Math.Round((xy[q + 1] + (xy[q + 3] - xy[q + 1]) * (double)i / parts - g.miny) / g.cell);
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            if (c + dc < 0 || r + dr < 0 || c + dc >= C || r + dr >= R) continue;
                            float v = level[(r + dr) * C + c + dc];
                            if (!float.IsNaN(v) && (float.IsNaN(water) || v > water)) water = v;
                        }
                }
            }
            if (float.IsNaN(water)) continue;
            float deck = water - TvWorldBuilder.LakeDrop + TvWorldBuilder.BridgeClear(flags);
            bool any = false;
            for (int e = 0; e < 2; e++)
            {
                float x = e == 0 ? xy[0] : xy[xy.Length - 2], z = e == 0 ? xy[1] : xy[xy.Length - 1];
                int c0 = (int)Math.Floor((x - g.minx) / g.cell), r0 = (int)Math.Floor((z - g.miny) / g.cell);
                if (c0 < 1 || r0 < 1 || c0 > C - 3 || r0 > R - 3) continue;
                if (g.At(x, z) >= deck) continue;
                if (deck - g.At(x, z) > 2.5f) continue;
                any = true;
                for (int r = r0; r <= r0 + 1; r++)
                    for (int c = c0; c <= c0 + 1; c++)
                    {
                        int k = r * C + c;
                        if (h[k] < deck) hold[k] = float.IsNaN(hold[k]) ? deck : Math.Max(hold[k], deck);
                    }
            }
            if (any) count++;
        }
    }

    // The heights of the strips, of the paving up to them and of the verges: as a plate held by the ground round it (the mean
    // of the neighbours, paving far stiffer than grass), which along a strip is the straight line between its banks
    static void Level(float[] h, float[] level, byte[] kind, bool[] strip, float[] hold, bool[] byTunnel, int C, int R, float cell)
    {
        int n = h.Length;
        var far = new float[n];
        for (int k = 0; k < n; k++) far[k] = float.MaxValue;
        var queue = new Queue<int>();
        for (int k = 0; k < n; k++)
            if (strip[k] || !float.IsNaN(hold[k])) { far[k] = 0f; queue.Enqueue(k); }
        while (queue.Count > 0)
        {
            int k = queue.Dequeue(), c = k % C, r = k / C;
            for (int d = 0; d < 4; d++)
            {
                int cc = c + (d == 0 ? 1 : d == 1 ? -1 : 0), rr = r + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (cc < 1 || rr < 1 || cc >= C - 1 || rr >= R - 1) continue;
                int o = rr * C + cc;
                if (kind[o] == WorldCell.Water || kind[o] == WorldCell.Building || Math.Abs(h[o] - h[k]) > cell * 0.6f) continue;
                float way = far[k] + cell * (kind[o] == WorldCell.Paved ? 1f : WayIn / Verge);
                if (way >= WayIn || way >= far[o] - 1e-3f) continue;
                far[o] = way;
                queue.Enqueue(o);
            }
        }
        var free = new List<int>();
        var solved = (float[])h.Clone();
        for (int k = 0; k < n; k++)
        {
            if (far[k] == float.MaxValue) continue;
            int c = k % C, r = k / C;
            if (c < 1 || r < 1 || c >= C - 1 || r >= R - 1) continue;
            if (!float.IsNaN(hold[k])) { solved[k] = hold[k]; continue; }
            if (byTunnel[k] || kind[k] == WorldCell.Water) continue;
            free.Add(k);
        }
        int[] step = { 1, -1, C, -C };
        for (int pass = 0; pass < 500; pass++)
        {
            float most = 0f;
            for (int i = 0; i < free.Count; i++)
            {
                int k = free[i];
                float sum = 0f, weight = 0f;
                bool paved = kind[k] == WorldCell.Paved;
                for (int d = 0; d < 4; d++)
                {
                    int o = k + step[d];
                    if (kind[o] == WorldCell.Water && float.IsNaN(hold[o]) || kind[o] == WorldCell.Building || Math.Abs(h[o] - h[k]) > cell * 0.6f) continue;
                    float w = paved && kind[o] == WorldCell.Paved ? 1f : strip[k] && strip[o] ? 0.5f : 0.04f;
                    sum += w * solved[o];
                    weight += w;
                }
                if (weight <= 0f) continue;
                float v = solved[k] + 1.85f * (sum / weight - solved[k]);
                most = Math.Max(most, Math.Abs(v - solved[k]));
                solved[k] = v;
            }
            if (most < 0.002f) break;
        }
        // Only ever higher, and a strip at least so high over the water beside it
        foreach (int k in free)
        {
            float v = solved[k];
            if (strip[k])
            {
                float water = WaterBy(level, k, C, R, (int)(MostWide / cell));
                if (!float.IsNaN(water)) v = Math.Max(v, water + OverWater);
            }
            if (v > h[k]) h[k] = Math.Min(v, h[k] + MostRaise);
        }
        for (int k = 0; k < n; k++) if (!float.IsNaN(hold[k]) && kind[k] != WorldCell.Water && hold[k] > h[k]) h[k] = hold[k];
    }

    // The highest water level within reach cells
    static float WaterBy(float[] level, int k, int C, int R, int reach)
    {
        int c = k % C, r = k / C;
        float best = float.NaN;
        for (int rr = Math.Max(0, r - reach); rr <= Math.Min(R - 1, r + reach); rr++)
            for (int cc = Math.Max(0, c - reach); cc <= Math.Min(C - 1, c + reach); cc++)
            {
                float v = level[rr * C + cc];
                if (!float.IsNaN(v) && (float.IsNaN(best) || v > best)) best = v;
            }
        return best;
    }
}
