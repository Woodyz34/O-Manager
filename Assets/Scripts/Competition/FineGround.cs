using System;
using System.Collections.Generic;
using MapImport;

// The ground of a forest map in 2 m cells, for routes that follow the paths and the forest edges exactly
// (2026-12-20, Anders: on the 10 m grid a route cut corners off the paths and through the corner of a green area,
// since a 10 m cell is all path or all white forest, whatever covers its middle).
//
// The map's world layer (world.bytes, made by the import for the 3D world) already says for every 2 m cell what grows
// there (white forest, light/mid/dark green, open land, field, clear-cut, marsh ...) and has every path, road, stream,
// wall and fence as a line. How fast each of those is comes from the map's own 10 m grid: a 10 m cell that is all one
// kind of ground has that ground's speed (with the player's terrain sliders, stony ground and all), and the cells a
// line passes through show what the line does (a path is faster, a wall slower). So no map has to be built again.
//
// Only a small piece round a route is made at a time (Cut): the route choice game finds the routes on the 10 m grid as
// before, then searches each one again in 2 m cells within a corridor round it (RouteChoiceGenerator.Refine).
// Plain C#, safe on a background thread.
public class FineGround
{
    public readonly WorldLayer layer;
    public readonly float cell;             // metres (2)
    public readonly float coarseMeters;     // the 10 m grid's cell, metres
    public readonly double gridE, gridN;    // map metres of the 10 m grid's lower left corner

    readonly float[] ground = new float[256];   // speed of each world cell value (ground kind + marsh/stony flags)
    readonly bool[] known = new bool[256];

    enum Mode : byte { None, Path, Slow, Block }
    readonly Mode[] mode = new Mode[64];
    readonly float[] value = new float[64];     // Path: its speed; Slow: the share of the ground's speed in the 10 m grid
    readonly List<WorldLine> lines = new List<WorldLine>();

    // Below this the ground is closed (as RouteChoiceGenerator and AStarPathfinder)
    const float Closed = 0.01f;

    FineGround(WorldLayer layer, float coarseMeters, double gridE, double gridN)
    {
        this.layer = layer;
        cell = layer.cell;
        this.coarseMeters = coarseMeters;
        this.gridE = gridE;
        this.gridN = gridN;
    }

    // Null when the map has no world layer or its grid is no coarser than the layer (sprint maps: 2 m already)
    public static FineGround Make(WorldLayer layer, float[,] coarse, float coarseMeters, double gridE, double gridN)
    {
        if (layer == null || layer.cells == null || coarse == null) return null;
        if (coarseMeters < 2f * layer.cell - 0.01f) return null;
        var fine = new FineGround(layer, coarseMeters, gridE, gridN);
        fine.LearnGround(coarse);
        fine.LearnLines(coarse);
        return fine;
    }

    // ---- What everything is worth, from the 10 m grid ----

    void LearnGround(float[,] coarse)
    {
        int rows = coarse.GetLength(0), cols = coarse.GetLength(1);
        int k = Math.Max(1, (int)Math.Round(coarseMeters / cell));
        var bins = new int[256, 402];       // speeds in hundredths, 401 = closed
        var count = new int[256];
        for (int r = 0; r < rows; r++)
        {
            double n0 = gridN + r * coarseMeters;
            int fr0 = (int)Math.Round((n0 - layer.minN) / cell);
            if (fr0 < 0 || fr0 + k > layer.rows) continue;
            for (int c = 0; c < cols; c++)
            {
                double e0 = gridE + c * coarseMeters;
                int fc0 = (int)Math.Round((e0 - layer.minE) / cell);
                if (fc0 < 0 || fc0 + k > layer.cols) continue;
                byte first = layer.cells[fr0 * layer.cols + fc0];
                bool same = true;
                for (int y = 0; y < k && same; y++)
                    for (int x = 0; x < k; x++)
                        if (layer.cells[(fr0 + y) * layer.cols + fc0 + x] != first) { same = false; break; }
                if (!same) continue;
                float v = coarse[r, c];
                bins[first, v <= Closed ? 401 : Math.Min(400, (int)Math.Round(v * 100f))]++;
                count[first]++;
            }
        }
        // By the kind of ground alone, for values with too few whole cells (marsh on a rare kind ...)
        var baseBins = new int[16, 402];
        var baseCount = new int[16];
        for (int b = 0; b < 256; b++)
        {
            for (int i = 0; i < 402; i++) baseBins[b & WorldCell.BaseMask, i] += bins[b, i];
            baseCount[b & WorldCell.BaseMask] += count[b];
        }
        for (int b = 0; b < 256; b++)
        {
            // Only water, houses, gardens and impassable vegetation can be closed ground: closed cells of other kinds
            // are closed for reasons of their own (beyond the map's edge, which is white forest in the layer)
            int kind = b & WorldCell.BaseMask;
            bool canClose = kind == WorldCell.Water || kind == WorldCell.Building || kind == WorldCell.Plot || kind == WorldCell.Impassable;
            if (count[b] - (canClose ? 0 : bins[b, 401]) >= 4) { ground[b] = Median(bins, b, count[b], canClose); known[b] = true; }
            else if (baseCount[kind] - (canClose ? 0 : baseBins[kind, 401]) >= 4)
            {
                var one = new int[1, 402];
                for (int i = 0; i < 402; i++) one[0, i] = baseBins[kind, i];
                ground[b] = Median(one, 0, baseCount[kind], canClose);
                known[b] = true;
            }
        }
    }

    // The middle speed of one value's cells; closed when most of them are closed (a lake, houses)
    static float Median(int[,] bins, int b, int total, bool canClose)
    {
        if (canClose && bins[b, 401] * 2 > total) return 0f;
        int open = total - bins[b, 401], seen = 0;
        for (int i = 0; i <= 400; i++)
        {
            seen += bins[b, i];
            if (seen * 2 >= open) return i / 100f;
        }
        return 0f;
    }

    static bool Blocking(WorldLineKind k) =>
        k == WorldLineKind.Cliff || k == WorldLineKind.HighWall || k == WorldLineKind.HighFence || k == WorldLineKind.Hedge || k == WorldLineKind.Barrier;

    static bool Way(WorldLineKind k) =>
        k == WorldLineKind.WideRoad || k == WorldLineKind.Road || k == WorldLineKind.Track || k == WorldLineKind.Footpath ||
        k == WorldLineKind.SmallPath || k == WorldLineKind.FaintPath || k == WorldLineKind.Ride || k == WorldLineKind.Bridge || k == WorldLineKind.Stairs;

    void LearnLines(float[,] coarse)
    {
        int rows = coarse.GetLength(0), cols = coarse.GetLength(1);
        var speeds = new List<float>[64];
        var shares = new List<float>[64];
        var grounds = new List<float>[64];
        foreach (WorldLine line in layer.lines)
        {
            int k = (int)line.kind & 0x3F;
            if (line.kind == WorldLineKind.None || line.xy == null || line.xy.Length < 4) continue;
            if (speeds[k] == null) { speeds[k] = new List<float>(); shares[k] = new List<float>(); grounds[k] = new List<float>(); }
            if (speeds[k].Count > 20000) continue;
            for (int i = 0; i + 3 < line.xy.Length; i += 2)
            {
                double ae = line.xy[i], an = line.xy[i + 1], be = line.xy[i + 2], bn = line.xy[i + 3];
                double len = Math.Sqrt((be - ae) * (be - ae) + (bn - an) * (bn - an));
                int steps = Math.Max(1, (int)Math.Ceiling(len / cell));
                for (int s = 0; s < steps; s++)
                {
                    double t = (s + 0.5) / steps, e = ae + (be - ae) * t, n = an + (bn - an) * t;
                    int c = (int)Math.Floor((e - gridE) / coarseMeters), r = (int)Math.Floor((n - gridN) / coarseMeters);
                    if (c < 0 || r < 0 || c >= cols || r >= rows) continue;
                    byte b = layer.At(e, n);
                    if (!known[b]) continue;
                    float v = coarse[r, c], g = ground[b];
                    if (v <= Closed) continue;
                    speeds[k].Add(v);
                    grounds[k].Add(g);
                    if (g > Closed) shares[k].Add(v / g);
                }
            }
        }
        for (int k = 0; k < 64; k++)
        {
            WorldLineKind kind = (WorldLineKind)k;
            if (Blocking(kind)) { mode[k] = Mode.Block; continue; }
            if (speeds[k] == null || speeds[k].Count < 8) continue;
            float v = Middle(speeds[k]), g = Middle(grounds[k]);
            // Only paths, roads, bridges and stairs are ways of their own; any other line (a stream, a wall, a ditch)
            // can only make the ground it crosses slower
            if (Way(kind))
            {
                if (v > g * 1.03f || kind == WorldLineKind.Bridge || kind == WorldLineKind.Stairs) { mode[k] = Mode.Path; value[k] = v; }
                continue;
            }
            float share = shares[k].Count >= 8 ? Middle(shares[k]) : 1f;
            if (share < 0.95f) { mode[k] = Mode.Slow; value[k] = share; }
        }
        foreach (WorldLine line in layer.lines)
            if (line.xy != null && line.xy.Length >= 4 && mode[(int)line.kind & 0x3F] != Mode.None) lines.Add(line);
    }

    static float Middle(List<float> list)
    {
        list.Sort();
        return list[list.Count / 2];
    }

    // What it learned, for the log
    public string Describe()
    {
        var sb = new System.Text.StringBuilder("FineGround: ground");
        for (int b = 0; b < 256; b++) if (known[b]) sb.Append(' ').Append(b).Append('=').Append(ground[b].ToString("0.00"));
        sb.Append("; lines");
        for (int k = 0; k < 64; k++) if (mode[k] != Mode.None) sb.Append(' ').Append((WorldLineKind)k).Append('=').Append(mode[k]).Append(' ').Append(value[k].ToString("0.00"));
        return sb.ToString();
    }

    // ---- A piece of it ----

    public class Patch
    {
        public int c0, r0, cols, rows;      // the layer's cells it covers
        public float[,] speed;              // [row, col], row 0 at the south
    }

    // The 2 m cells between two corners (map metres). coarseAt: the 10 m grid's speed at a place (with the course's
    // out-of-bounds areas closed), below 0 outside the part of it that is searched.
    public Patch Cut(double e0, double n0, double e1, double n1, Func<double, double, float> coarseAt)
    {
        int c0 = Math.Max(0, (int)Math.Floor((e0 - layer.minE) / cell)), r0 = Math.Max(0, (int)Math.Floor((n0 - layer.minN) / cell));
        int c1 = Math.Min(layer.cols - 1, (int)Math.Floor((e1 - layer.minE) / cell)), r1 = Math.Min(layer.rows - 1, (int)Math.Floor((n1 - layer.minN) / cell));
        if (c1 <= c0 || r1 <= r0) return null;
        int w = c1 - c0 + 1, h = r1 - r0 + 1;
        if ((long)w * h > 4000000) return null;
        var p = new Patch { c0 = c0, r0 = r0, cols = w, rows = h, speed = new float[h, w] };
        var lineClosed = new bool[w * h];
        var closedAlong = new float[w * h];     // direction (radians, 0..pi) of the line that closed a cell
        var outside = new bool[w * h];          // closed by the 10 m grid for a reason the layer does not know

        for (int y = 0; y < h; y++)
        {
            double n = layer.minN + (r0 + y + 0.5) * cell;
            for (int x = 0; x < w; x++)
            {
                double e = layer.minE + (c0 + x + 0.5) * cell;
                byte b = layer.cells[(r0 + y) * layer.cols + c0 + x];
                float cv = coarseAt(e, n);
                float s = known[b] ? ground[b] : Math.Max(0f, cv);
                if (cv < 0f) { s = 0f; outside[y * w + x] = true; }
                else if (cv <= Closed && s > Closed)
                {
                    // The 10 m cell is closed although the ground in its middle can be run on: closed for a reason of its
                    // own (the course's out-of-bounds areas, the map's edge, an island nobody gets to): all of it stays closed
                    double me = gridE + (Math.Floor((e - gridE) / coarseMeters) + 0.5) * coarseMeters;
                    double mn = gridN + (Math.Floor((n - gridN) / coarseMeters) + 0.5) * coarseMeters;
                    byte middle = layer.At(me, mn);
                    float ms = known[middle] ? ground[middle] : 0f;
                    if (ms > Closed) { s = 0f; outside[y * w + x] = true; }
                }
                p.speed[y, x] = s;
            }
        }

        double minE = layer.minE + c0 * cell, minN = layer.minN + r0 * cell;
        double maxE = minE + w * cell, maxN = minN + h * cell;
        float ratio = coarseMeters / cell;
        // Slow lines, then the lines nobody crosses, then the paths
        for (int pass = 0; pass < 3; pass++)
        {
            Mode want = pass == 0 ? Mode.Slow : pass == 1 ? Mode.Block : Mode.Path;
            foreach (WorldLine line in lines)
            {
                int k = (int)line.kind & 0x3F;
                if (mode[k] != want) continue;
                if (line.maxE < minE - cell || line.minE > maxE + cell || line.maxN < minN - cell || line.minN > maxN + cell) continue;
                for (int i = 0; i + 3 < line.xy.Length; i += 2)
                {
                    double ae = line.xy[i], an = line.xy[i + 1], be = line.xy[i + 2], bn = line.xy[i + 3];
                    float along = (float)Math.Atan2(bn - an, be - ae);
                    if (along < 0f) along += (float)Math.PI;
                    if (along >= (float)Math.PI) along -= (float)Math.PI;
                    // A slow line is two cells wide, so a diagonal step can't jump it; the others are the cells it touches
                    double reach = want == Mode.Slow ? 1.0 : 0.71;
                    ForCells(ae, an, be, bn, reach, c0, r0, w, h, (x, y) =>
                    {
                        int idx = y * w + x;
                        if (outside[idx]) return;
                        float s = p.speed[y, x];
                        if (want == Mode.Slow)
                        {
                            // Crossing it costs what it costs on the 10 m grid (one cell at the slow speed there), spread
                            // over the about 1.5 cells a crossing goes through here
                            if (s <= Closed) return;
                            float extra = ratio / 1.5f * (1f / value[k] - 1f);
                            p.speed[y, x] = Math.Min(s, s / (1f + Math.Max(0f, extra)));
                        }
                        else if (want == Mode.Block)
                        {
                            if (!lineClosed[idx]) closedAlong[idx] = along;
                            p.speed[y, x] = 0f;
                            lineClosed[idx] = true;
                        }
                        else
                        {
                            byte b = layer.cells[(r0 + y) * layer.cols + c0 + x];
                            bool building = (b & WorldCell.BaseMask) == WorldCell.Building && line.kind != WorldLineKind.Bridge;
                            if (building) return;
                            if (lineClosed[idx])
                            {
                                // A path through a fence goes through a gate in it; a path along a fence opens nothing
                                float turn = Math.Abs(along - closedAlong[idx]);
                                if (turn > Math.PI / 2) turn = (float)Math.PI - turn;
                                if (turn < Math.PI / 6) return;
                                lineClosed[idx] = false;
                            }
                            p.speed[y, x] = Math.Max(s, value[k]);
                        }
                    });
                }
            }
        }
        return p;
    }

    // Every cell of the patch whose middle is within reach (cells) of a straight piece of line
    void ForCells(double ae, double an, double be, double bn, double reach, int c0, int r0, int w, int h, Action<int, int> visit)
    {
        double ax = (ae - layer.minE) / cell - 0.5 - c0, ay = (an - layer.minN) / cell - 0.5 - r0;
        double bx = (be - layer.minE) / cell - 0.5 - c0, by = (bn - layer.minN) / cell - 0.5 - r0;
        int x0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, bx) - reach)), x1 = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(ax, bx) + reach));
        int y0 = Math.Max(0, (int)Math.Floor(Math.Min(ay, by) - reach)), y1 = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(ay, by) + reach));
        double dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy, r2 = reach * reach;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double t = len2 > 1e-9 ? Math.Max(0, Math.Min(1, ((x - ax) * dx + (y - ay) * dy) / len2)) : 0;
                double qx = ax + dx * t - x, qy = ay + dy * t - y;
                if (qx * qx + qy * qy <= r2) visit(x, y);
            }
    }

    // ---- For the loaded race ----

    static FineGround cached;
    static object cachedGrid;

    // The fine ground of the loaded map, made once per grid; null for sprint maps, maps without a world layer, or
    // while it is not made yet. Load() must have been called on the main thread first.
    public static FineGround For(float[,] coarse) => cachedGrid == coarse ? cached : null;

    static byte[] pendingWorld;
    static float[,] pendingGrid;
    static float pendingMeters;
    static double pendingE, pendingN;

    // Main thread: reads the map's world layer file (Resources can only be read there). Then Build() on any thread.
    public static void Load(MapDefinition map, float[,] coarse, float coarseMeters)
    {
        if (coarse == null || map == null || cachedGrid == coarse) return;
        if (pendingGrid == coarse && pendingWorld != null) return;   // read already, being made
        pendingWorld = null;
        pendingGrid = null;
        if (coarseMeters < 4f || string.IsNullOrEmpty(map.linesPath) || !map.linesPath.EndsWith("lines")) return;
        try { pendingWorld = MapPackages.LoadBytes(map.linesPath.Substring(0, map.linesPath.Length - 5) + "world", ".bytes"); }
        catch (Exception) { pendingWorld = null; }
        if (pendingWorld == null) return;
        pendingGrid = coarse;
        pendingMeters = coarseMeters;
        // The grid's minx/miny are the middle of its first cell
        pendingE = map.minx - coarseMeters / 2.0;
        pendingN = map.miny - coarseMeters / 2.0;
    }

    // Any thread: makes the fine ground from what Load read; the loaded map's, or null
    public static FineGround Build(float[,] coarse)
    {
        lock (typeof(FineGround))
        {
            if (cachedGrid == coarse) return cached;
            if (pendingGrid != coarse || pendingWorld == null) return null;
            FineGround made = null;
            try { made = Make(WorldLayer.FromBytes(pendingWorld), coarse, pendingMeters, pendingE, pendingN); }
            catch (Exception e) { UnityEngine.Debug.LogWarning("FineGround: " + e.Message); }
            cached = made;
            cachedGrid = coarse;
            pendingWorld = null;
            return made;
        }
    }
}
