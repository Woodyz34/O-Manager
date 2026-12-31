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

    // The course setter's own bridges (e0, n0, e1, n1, ... in map metres): open whatever is under them (2026-12-28: the
    // 2 m cells knew only the map, so a route could not go over a lake on a bridge the course has)
    List<float[]> bridges = new List<float[]>();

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
        var unseen = new bool[w * h];           // outside the part that is searched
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
                // A stream's little pool can be waded, as in the 10 m grid
                if (s <= Closed && cv > Closed && (b & WorldCell.BaseMask) == WorldCell.Water && layer.Ford(e, n)) s = Math.Min(cv, 0.6f);
                if (cv < 0f) { s = 0f; outside[y * w + x] = unseen[y * w + x] = true; }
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
        var slowed = new float[w * h];          // how many times longer a slow line makes the way over a cell
        // Slow lines, then the lines nobody crosses, then the paths
        for (int pass = 0; pass < 3; pass++)
        {
            if (pass == 1) SlowDown(p, slowed, ratio);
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
                            slowed[idx] = Math.Max(slowed[idx], extra);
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
        foreach (float[] b in bridges)
            for (int i = 0; i + 3 < b.Length; i += 2)
                ForCells(b[i], b[i + 1], b[i + 2], b[i + 3], 0.9, c0, r0, w, h, (x, y) =>
                {
                    if (!unseen[y * w + x]) p.speed[y, x] = Math.Max(p.speed[y, x], ForbiddenAreas.BridgeSpeed);
                });
        return p;
    }

    // The slow lines' cost put into the cells. Where they lie thick (a quarry, ruins, a block of fences: more than half of
    // a 10 m cell covered) each of them costs less, so that crossing the cell takes no longer than on the 10 m grid, which
    // is slowed once however many lines there are. Before, every single line cost as much as a lone one, and the runner
    // crept through such a place ten times too slowly, 900 m in 28 minutes (2026-12-31, test races on Kjesberget)
    void SlowDown(Patch p, float[] slowed, float ratio)
    {
        int Block(double at, double from) => (int)Math.Floor((at - from) / coarseMeters);
        double e0 = layer.minE + (p.c0 + 0.5) * cell, n0 = layer.minN + (p.r0 + 0.5) * cell;
        int bx = Block(e0, gridE), by = Block(n0, gridN);
        int across = Block(e0 + (p.cols - 1) * cell, gridE) - bx + 1, up = Block(n0 + (p.rows - 1) * cell, gridN) - by + 1;
        var covered = new int[across * up];
        var cells = new int[across * up];
        var col = new int[p.cols];
        for (int x = 0; x < p.cols; x++) col[x] = Block(e0 + x * cell, gridE) - bx;
        for (int y = 0; y < p.rows; y++)
        {
            int row = (Block(n0 + y * cell, gridN) - by) * across;
            for (int x = 0; x < p.cols; x++)
            {
                cells[row + col[x]]++;
                if (slowed[y * p.cols + x] > 0f) covered[row + col[x]]++;
            }
        }
        float least = Math.Min(1f, 1.5f / ratio);
        for (int y = 0; y < p.rows; y++)
        {
            int row = (Block(n0 + y * cell, gridN) - by) * across;
            for (int x = 0; x < p.cols; x++)
            {
                float extra = slowed[y * p.cols + x];
                if (extra <= 0f || p.speed[y, x] <= Closed) continue;
                float share = (float)covered[row + col[x]] / cells[row + col[x]];
                float thick = Math.Max(0f, Math.Min(1f, (share - 0.5f) * 2f));
                p.speed[y, x] /= 1f + extra * (1f + (least - 1f) * thick);
            }
        }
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
    // ---- Lines on the exact path (2026-12-20, Anders: "strecket är inte helt på stigen, någon meter ifrån") ----
    // A route searched in 2 m cells runs through the cells a path covers, so its line can lie a metre or so beside the
    // path as drawn on the map, and a straight piece of it cuts the path's bends. Where a route runs along a road or a
    // path, its line is moved onto the map's own line of that road or path; where it leaves or joins one, it goes
    // straight from the path to where it was going. Only the line is moved: its time stays as searched.
    const double SnapMeters = 3.0;        // a route this close to a path, running along it, is on it
    const double SnapAlongMeters = 6.0;   // ... for at least this far (a route crossing a path stays as it was)
    const double SnapCosine = 0.75;       // ... and running along it: at most about 40 degrees off its direction
    const double SnapBucket = 25.0;       // metres: the size of the squares the path pieces are filed in
    const double SnapStep = 1.0;          // metres between the points looked at along a route
    const double SnapKeep = 0.25;         // metres: a point the line can do without is left out (Douglas-Peucker)

    volatile Dictionary<long, List<int>> wayBuckets;     // path pieces by square: index into wayPieces (4 floats a piece)
    List<double> wayPieces;

    static long BucketKey(long x, long y) => (x << 32) ^ (y & 0xFFFFFFFFL);

    void FileWays()
    {
        var pieces = new List<double>();
        var buckets = new Dictionary<long, List<int>>();
        var ways = new List<float[]>(bridges);
        foreach (WorldLine line in lines)
            if (mode[(int)line.kind & 0x3F] == Mode.Path && line.kind != WorldLineKind.Stairs) ways.Add(line.xy);
        foreach (float[] xy in ways)
        {
            for (int i = 0; i + 3 < xy.Length; i += 2)
            {
                double ae = xy[i], an = xy[i + 1], be = xy[i + 2], bn = xy[i + 3];
                if (ae == be && an == bn) continue;
                int index = pieces.Count / 4;
                pieces.Add(ae); pieces.Add(an); pieces.Add(be); pieces.Add(bn);
                long x0 = (long)Math.Floor((Math.Min(ae, be) - SnapMeters) / SnapBucket), x1 = (long)Math.Floor((Math.Max(ae, be) + SnapMeters) / SnapBucket);
                long y0 = (long)Math.Floor((Math.Min(an, bn) - SnapMeters) / SnapBucket), y1 = (long)Math.Floor((Math.Max(an, bn) + SnapMeters) / SnapBucket);
                for (long y = y0; y <= y1; y++)
                    for (long x = x0; x <= x1; x++)
                    {
                        long key = BucketKey(x, y);
                        if (!buckets.TryGetValue(key, out List<int> list)) buckets[key] = list = new List<int>();
                        list.Add(index);
                    }
            }
        }
        wayPieces = pieces;
        wayBuckets = buckets;
    }

    // The nearest point on a path within SnapMeters that runs about along (de, dn) (a unit direction), or false
    bool OnWay(double e, double n, double de, double dn, out double se, out double sn)
    {
        se = e; sn = n;
        if (!wayBuckets.TryGetValue(BucketKey((long)Math.Floor(e / SnapBucket), (long)Math.Floor(n / SnapBucket)), out List<int> list)) return false;
        double best = SnapMeters * SnapMeters;
        bool found = false;
        foreach (int i in list)
        {
            double ae = wayPieces[i * 4], an = wayPieces[i * 4 + 1], be = wayPieces[i * 4 + 2], bn = wayPieces[i * 4 + 3];
            double ue = be - ae, un = bn - an, len2 = ue * ue + un * un;
            double t = Math.Max(0.0, Math.Min(1.0, ((e - ae) * ue + (n - an) * un) / len2));
            double pe = ae + ue * t, pn = an + un * t, d2 = (pe - e) * (pe - e) + (pn - n) * (pn - n);
            if (d2 >= best) continue;
            double along = Math.Abs(ue * de + un * dn) / Math.Sqrt(len2);
            if (along < SnapCosine) continue;
            best = d2; se = pe; sn = pn; found = true;
        }
        return found;
    }

    // The line of a route (10 m grid coordinates, cell middles on whole numbers) with the parts that run along a road
    // or path moved onto it. values: one for each piece of the line (or null); valuesOut: the same for the new line's
    // pieces. The line as it was when no part runs along a path.
    public List<UnityEngine.Vector2> OnWays(List<UnityEngine.Vector2> grid, List<float> values, out List<float> valuesOut)
    {
        valuesOut = values;
        if (grid == null || grid.Count < 2) return grid;
        if (wayBuckets == null) lock (this) { if (wayBuckets == null) FileWays(); }
        if (wayPieces.Count == 0) return grid;
        // The line in map metres, every SnapStep, with the piece each point is on
        var e = new List<double>(); var n = new List<double>(); var piece = new List<int>(); var keep = new List<bool>();
        for (int i = 0; i + 1 < grid.Count; i++)
        {
            double ae = gridE + (grid[i].x + 0.5) * coarseMeters, an = gridN + (grid[i].y + 0.5) * coarseMeters;
            double be = gridE + (grid[i + 1].x + 0.5) * coarseMeters, bn = gridN + (grid[i + 1].y + 0.5) * coarseMeters;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((be - ae) * (be - ae) + (bn - an) * (bn - an)) / SnapStep));
            for (int s = 0; s < steps; s++)
            {
                double t = (double)s / steps;
                e.Add(ae + (be - ae) * t); n.Add(an + (bn - an) * t); piece.Add(i); keep.Add(s == 0);
            }
        }
        e.Add(gridE + (grid[grid.Count - 1].x + 0.5) * coarseMeters); n.Add(gridN + (grid[grid.Count - 1].y + 0.5) * coarseMeters);
        piece.Add(grid.Count - 2); keep.Add(true);
        int count = e.Count;
        var se = new double[count]; var sn = new double[count]; var on = new bool[count];
        for (int k = 1; k + 1 < count; k++)   // the ends stay where they are: at the controls
        {
            double de = e[k + 1] - e[k - 1], dn = n[k + 1] - n[k - 1], d = Math.Sqrt(de * de + dn * dn);
            if (d < 1e-6) continue;
            on[k] = OnWay(e[k], n[k], de / d, dn / d, out se[k], out sn[k]);
        }
        // Only runs along a path at least SnapAlongMeters long
        bool moved = false;
        for (int k = 0; k < count;)
        {
            if (!on[k]) { k++; continue; }
            int j = k;
            while (j + 1 < count && on[j + 1]) j++;
            if ((j - k) * SnapStep >= SnapAlongMeters)
            {
                for (int m = k; m <= j; m++) { e[m] = se[m]; n[m] = sn[m]; keep[m] = false; }
                moved = true;
            }
            k = j + 1;
        }
        if (!moved) return grid;
        // The points the line needs (the old corners off the paths, and enough of the paths' bends)
        var need = new bool[count];
        need[0] = need[count - 1] = true;
        for (int k = 0; k < count; k++) if (keep[k] && (k == 0 || !on[k - 1] || !on[k])) need[k] = true;
        Simplify(e, n, need, 0, count - 1);
        var line = new List<UnityEngine.Vector2>();
        List<float> outValues = values != null ? new List<float>() : null;
        int last = 0;
        for (int k = 0; k < count; k++)
        {
            if (!need[k]) continue;
            // (a new piece has the value of the old piece it starts on)
            if (line.Count > 0 && outValues != null) outValues.Add(values[Math.Min(values.Count - 1, Math.Max(0, piece[last]))]);
            last = k;
            line.Add(new UnityEngine.Vector2((float)((e[k] - gridE) / coarseMeters - 0.5), (float)((n[k] - gridN) / coarseMeters - 0.5)));
        }
        valuesOut = outValues;
        return line;
    }

    // Douglas-Peucker between points a and b (both needed): marks the points that keep the line within SnapKeep
    static void Simplify(List<double> e, List<double> n, bool[] need, int a, int b)
    {
        var stack = new Stack<KeyValuePair<int, int>>();
        stack.Push(new KeyValuePair<int, int>(a, b));
        while (stack.Count > 0)
        {
            var part = stack.Pop();
            int i0 = part.Key, i1 = part.Value;
            if (i1 - i0 < 2) continue;
            double ue = e[i1] - e[i0], un = n[i1] - n[i0], len = Math.Sqrt(ue * ue + un * un);
            double worst = -1.0; int at = -1;
            for (int k = i0 + 1; k < i1; k++)
            {
                double d = len < 1e-9 ? Math.Sqrt((e[k] - e[i0]) * (e[k] - e[i0]) + (n[k] - n[i0]) * (n[k] - n[i0]))
                                      : Math.Abs((e[k] - e[i0]) * un - (n[k] - n[i0]) * ue) / len;
                if (need[k]) { at = k; worst = double.MaxValue; break; }
                if (d > worst) { worst = d; at = k; }
            }
            if (at < 0 || worst <= SnapKeep) continue;
            need[at] = true;
            stack.Push(new KeyValuePair<int, int>(i0, at));
            stack.Push(new KeyValuePair<int, int>(at, i1));
        }
    }

    static object cachedGrid;

    // The fine ground of the loaded map, made once per grid; null for sprint maps, maps without a world layer, or
    // while it is not made yet. Load() must have been called on the main thread first.
    public static FineGround For(float[,] coarse) => cachedGrid == coarse ? cached : null;

    static byte[] pendingWorld;
    static float[,] pendingGrid;
    static float pendingMeters;
    static double pendingE, pendingN;
    static List<float[]> pendingBridges;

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
        pendingBridges = new List<float[]>(ForbiddenAreas.CompetitionBridges);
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
            if (made != null) made.bridges = pendingBridges;
            cached = made;
            cachedGrid = coarse;
            pendingWorld = null;
            return made;
        }
    }
}
