using System;
using System.Collections.Generic;
using MapImport;

// Where water runs on the map, and how loud and how far off it is heard (2026-12-26, Anders: running water is always to be
// heard, a small stream as now, much water or a steep fall louder and from further away). No Unity here, so it is worked
// out on a background thread (RunAmbience).
//
// Two kinds: the map's streams, and rivers and canals that the map draws as an area of water (they were silent before):
// the narrow, long parts of its lakes. A pond, a lake or a dock lies still.
public class RunWaterSound
{
    const float Every = 6f;             // metres between two places along a stream
    const float SlopeOver = 24f;        // metres of stream its fall is measured over
    const float Steep = 0.14f;          // a fall that makes it as loud as it gets
    const float Far = 95f;              // the longest reach

    struct Spot { public float e, n, loud, reach; }

    const float Square = 100f;          // the spots lie in squares as wide as the longest reach, or wider
    readonly Dictionary<(int, int), List<Spot>> squares = new Dictionary<(int, int), List<Spot>>();
    public int Count { get; private set; }

    public RunWaterSound(WorldLayer layer, TvHeights heights, bool town)
    {
        foreach (WorldLine l in layer.lines)
            if (l.kind == WorldLineKind.Stream || l.kind == WorldLineKind.SmallStream) Along(l, heights);
        Rivers(layer, town);
    }

    // flow: 0 a small stream, 1 a big one; fall: metres down a metre
    void Add(float e, float n, float flow, float fall)
    {
        float rush = Math.Min(1f, Math.Max(0f, fall - 0.01f) / (Steep - 0.01f));
        var key = ((int)Math.Floor(e / Square), (int)Math.Floor(n / Square));
        if (!squares.TryGetValue(key, out List<Spot> list)) squares[key] = list = new List<Spot>();
        list.Add(new Spot { e = e, n = n, loud = Math.Min(1f, 0.6f + 0.07f * flow + 0.33f * rush), reach = Math.Min(Far, 40f + 14f * flow + 42f * rush) });
        Count++;
    }

    void Along(WorldLine l, TvHeights heights)
    {
        float[] c = l.xy;
        int points = c.Length / 2;
        if (points < 2) return;
        var at = new float[points];
        for (int i = 1; i < points; i++)
        {
            float dx = c[i * 2] - c[i * 2 - 2], dy = c[i * 2 + 1] - c[i * 2 - 1];
            at[i] = at[i - 1] + (float)Math.Sqrt(dx * dx + dy * dy);
        }
        float length = at[points - 1];
        if (length < 0.5f) return;
        void Place(float s, out float e, out float n)
        {
            int i = 1;
            while (i < points - 1 && at[i] < s) i++;
            float t = at[i] > at[i - 1] ? Math.Max(0f, Math.Min(1f, (s - at[i - 1]) / (at[i] - at[i - 1]))) : 0f;
            e = c[i * 2 - 2] + (c[i * 2] - c[i * 2 - 2]) * t;
            n = c[i * 2 - 1] + (c[i * 2 + 1] - c[i * 2 - 1]) * t;
        }
        int spots = Math.Max(1, (int)Math.Round(length / Every));
        for (int k = 0; k < spots; k++)
        {
            float s = (k + 0.5f) * length / spots, from = Math.Max(0f, s - SlopeOver / 2f), to = Math.Min(length, s + SlopeOver / 2f);
            float fall = 0f;
            if (heights != null && to - from > 3f)
            {
                Place(from, out float ae, out float an);
                Place(to, out float be, out float bn);
                // (a stub of a stream says little about the slope)
                fall = Math.Abs(heights.At(ae, an) - heights.At(be, bn)) / Math.Max(to - from, SlopeOver / 2f);
            }
            Place(s, out float e, out float n);
            Add(e, n, l.kind == WorldLineKind.Stream ? 1f : 0f, fall);
        }
    }

    // ---- Rivers drawn as areas ----

    const float NarrowHalf = 13f;       // metres from the middle to the bank: a brook or a canal
    const float WidestHalf = 40f;       // a big river, which has to be longer to be one; wider is a lake

    void Rivers(WorldLayer layer, bool town)
    {
        int cols = layer.cols, rows = layer.rows;
        float cell = layer.cell;
        var wet = new bool[cols * rows];
        bool any = false;
        for (int i = 0; i < wet.Length; i++) any |= wet[i] = (layer.cells[i] & WorldCell.BaseMask) == WorldCell.Water;
        if (!any) return;
        // Under a bridge and on both sides of a jetty it is the same water
        float gap = 5f / cell;
        float[] open = Distance(cols, rows, i => wet[i]);
        open = Distance(cols, rows, i => open[i] > gap);
        for (int i = 0; i < wet.Length; i++) wet[i] |= open[i] > gap;
        // How far each cell of water is from land (chamfer, in cells); off the map counts as more water
        float[] shore = Distance(cols, rows, i => !wet[i]);
        var taken = new bool[wet.Length];
        Narrows(NarrowHalf, 60f, 5f);
        Narrows(WidestHalf, 300f, 7f);

        void Narrows(float half, float shortest, float slim)
        {
            // The lakes: everything within that far of a cell too far from land
            float wide = half / cell;
            float[] lake = Distance(cols, rows, i => wet[i] && shore[i] > wide);
            bool River(int i) => wet[i] && lake[i] > wide;
            var seen = new bool[wet.Length];
            // (the sea along a town map's edge is as long and narrow, but has the edge on its other side)
            bool[] outside = town && half > NarrowHalf ? Outside(layer) : null;
            var stack = new Stack<int>();
            var cells = new List<int>();
            for (int start = 0; start < seen.Length; start++)
            {
                if (seen[start] || taken[start] || !River(start)) continue;
                cells.Clear();
                seen[start] = true;
                stack.Push(start);
                int x0 = cols, x1 = 0, y0 = rows, y1 = 0;
                bool edge = false;
                var lakes = new List<int>();        // where it meets a lake
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), x = i % cols, y = i / cols;
                    cells.Add(i);
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                    if (x == 0 || y == 0 || x == cols - 1 || y == rows - 1) edge = true;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
                        int j = ny * cols + nx;
                        if (!seen[j] && River(j)) { seen[j] = true; stack.Push(j); }
                        else if (wet[j] && !River(j)) lakes.Add(j);
                    }
                }
                // One place every few metres along its middle: the cell furthest from land in each small square
                int step = Math.Max(1, (int)Math.Round(8f / cell));
                var middle = new Dictionary<long, int>();
                foreach (int i in cells)
                {
                    long key = ((long)(i / cols / step) << 32) | (uint)(i % cols / step);
                    if (!middle.TryGetValue(key, out int best) || shore[i] > shore[best]) middle[key] = i;
                }
                float deep = 0f;
                foreach (int i in cells) deep += shore[i];
                // (across a river the cells lie a quarter of its width from land on average)
                float width = Math.Max(cell, 4f * (deep / cells.Count - 0.5f) * cell), length = cells.Count * cell * cell / width;
                float ex = (x1 - x0 + 1) * cell, ey = (y1 - y0 + 1) * cell, across = (float)Math.Sqrt(ex * ex + ey * ey);
                if (across < shortest || length < slim * width) continue;
                if (outside != null)
                {
                    int land = 0, off = 0;
                    foreach (int i in cells)
                    {
                        int x = i % cols, y = i / cols;
                        if (x == 0 || y == 0 || x == cols - 1 || y == rows - 1) { land++; off++; continue; }
                        for (int k = 0; k < 4; k++)
                        {
                            int j = i + (k == 0 ? 1 : k == 1 ? -1 : k == 2 ? cols : -cols);
                            if (wet[j]) continue;
                            land++;
                            if (outside[j]) off++;
                        }
                    }
                    if (off > land * 0.2f) continue;
                }
                // A bay or a dock: it meets the lake at one end, and the other is a shore
                if (lakes.Count > 0 && !edge && across < 160f && Spread(lakes, cols) * cell < across * 0.5f) continue;
                // (a harbour's basins side by side open to the sea all along)
                if (!edge && lakes.Count * cell > 5f * width) continue;
                foreach (int i in cells) taken[i] = true;
                float flow = Math.Min(2f, 0.8f + width / 12f);
                foreach (int i in middle.Values)
                    Add((float)(layer.minE + (i % cols + 0.5) * cell), (float)(layer.minN + (i / cols + 0.5) * cell), flow, 0f);
            }
        }
    }

    // What lies outside a town map: plain white all the way in from the edge
    static bool[] Outside(WorldLayer layer)
    {
        int cols = layer.cols, rows = layer.rows;
        var seen = new bool[cols * rows];
        var stack = new Stack<int>();
        void Take(int i) { if (!seen[i] && layer.cells[i] == WorldCell.Forest) { seen[i] = true; stack.Push(i); } }
        for (int x = 0; x < cols; x++) { Take(x); Take((rows - 1) * cols + x); }
        for (int y = 0; y < rows; y++) { Take(y * cols); Take(y * cols + cols - 1); }
        while (stack.Count > 0)
        {
            int i = stack.Pop(), x = i % cols;
            if (x > 0) Take(i - 1);
            if (x < cols - 1) Take(i + 1);
            if (i >= cols) Take(i - cols);
            if (i < cols * (rows - 1)) Take(i + cols);
        }
        return seen;
    }

    // How far apart the outermost of some cells lie (cells)
    static float Spread(List<int> cells, int cols)
    {
        int x0 = int.MaxValue, x1 = 0, y0 = int.MaxValue, y1 = 0;
        foreach (int i in cells)
        {
            x0 = Math.Min(x0, i % cols); x1 = Math.Max(x1, i % cols);
            y0 = Math.Min(y0, i / cols); y1 = Math.Max(y1, i / cols);
        }
        return (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
    }

    // Every cell's distance to the nearest one that is asked for (cells, near enough round)
    static float[] Distance(int cols, int rows, Func<int, bool> from)
    {
        const float Aslant = 1.4142f;
        var d = new float[cols * rows];
        for (int i = 0; i < d.Length; i++) d[i] = from(i) ? 0f : 1e6f;
        void Take(int i, int j, float way) { if (d[j] + way < d[i]) d[i] = d[j] + way; }
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                int i = y * cols + x;
                if (x > 0) Take(i, i - 1, 1f);
                if (y > 0) Take(i, i - cols, 1f);
                if (x > 0 && y > 0) Take(i, i - cols - 1, Aslant);
                if (x < cols - 1 && y > 0) Take(i, i - cols + 1, Aslant);
            }
        for (int y = rows - 1; y >= 0; y--)
            for (int x = cols - 1; x >= 0; x--)
            {
                int i = y * cols + x;
                if (x < cols - 1) Take(i, i + 1, 1f);
                if (y < rows - 1) Take(i, i + cols, 1f);
                if (x < cols - 1 && y < rows - 1) Take(i, i + cols + 1, Aslant);
                if (x > 0 && y < rows - 1) Take(i, i + cols - 1, Aslant);
            }
        return d;
    }

    // ---- What one hears ----

    // How loud the water is at a place (0..1), and from which way it comes (a vector east and north, 1 long when it all comes
    // from one side, 0 in the middle of it)
    public float Hear(float e, float n, out float way, out float north)
    {
        float loudest = 0f, sum = 0f;
        way = north = 0f;
        int x = (int)Math.Floor(e / Square), y = (int)Math.Floor(n / Square);
        for (int i = x - 1; i <= x + 1; i++)
            for (int j = y - 1; j <= y + 1; j++)
            {
                if (!squares.TryGetValue((i, j), out List<Spot> list)) continue;
                foreach (Spot s in list)
                {
                    float dx = s.e - e, dy = s.n - n, d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d >= s.reach) continue;
                    // (the last metres to the bank make no difference: the places lie some metres apart)
                    float close = 1f - Math.Max(0f, d - Every / 2f) / (s.reach - Every / 2f), loud = s.loud * close * close;
                    loudest = Math.Max(loudest, loud);
                    sum += loud * loud;
                    float share = loud * loud * Math.Min(1f, d / 8f) / Math.Max(0.1f, d);
                    way += dx * share;
                    north += dy * share;
                }
            }
        if (sum > 0f) { way /= sum; north /= sum; }
        return loudest;
    }
}
