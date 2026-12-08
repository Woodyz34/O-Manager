using System;
using System.Collections.Generic;
using MapImport;

// Terraces in a town (2026-12-03, Anders, question 11: "move the height difference between the contours to walls and
// stairs, everywhere"). Between two contours the contour field slopes evenly from one to the other. Where walls, cliffs
// or earth banks cut that band into parts, the drop belongs at them: a part that touches only the lower contour is flat
// at the lower contour's height, a part that touches only the upper contour is flat at the upper one's, and the wall
// between them holds the whole step. A part that touches both contours (the wall stops short, the slope goes round it)
// keeps its even slope, and so does a part with no wall across the slope beside it. Stairs do not part the land: their
// sides are not a drop (the steps themselves climb from the low part to the high one, PlanStairs).
// Not changed: walls running down the slope (a strip beside a climbing street), parts spanning more than one band,
// parts bigger than MaxArea, maps with contours more than 3 m apart. Worked out on the whole map's height grid once,
// so every 3D piece (run-yourself and the TV controls, RunGround) sees the same ground.
public static class RunTerraces
{
    const float MaxStep = 3f;            // a retaining wall at most 3 m (question 16): bigger intervals stay sloped
    const float MaxArea = 6000f;         // m2: bigger parts are open land, not a yard or a terrace
    const byte Contour = 1, Step = 2, Block = 4;
    const float NearWall = 8f;           // m: the ground off the flat level must lie this near a wall or cliff

    public static TvHeights Apply(TvHeights g, List<RunContourField.Line> contours, WorldLayer layer, float eq, Action<string> log = null)
    {
        if (g == null || g.h == null || layer == null || contours == null || eq <= 0.5f || eq > MaxStep) return g;
        int C = g.cols, R = g.rows;
        float res = g.cell;
        var mark = new byte[C * R];

        void Mark(double e0, double n0, double e1, double n1, byte what)
        {
            double len = Math.Sqrt((e1 - e0) * (e1 - e0) + (n1 - n0) * (n1 - n0));
            int steps = Math.Max(1, (int)Math.Ceiling(len / (res * 0.4)));
            for (int s = 0; s <= steps; s++)
            {
                double t = (double)s / steps;
                int i = (int)Math.Round((e0 + (e1 - e0) * t - g.minx) / res), j = (int)Math.Round((n0 + (n1 - n0) * t - g.miny) / res);
                if (i < 0 || j < 0 || i >= C || j >= R) continue;
                mark[j * C + i] |= what;
            }
        }

        foreach (RunContourField.Line l in contours)
        {
            if (l.formLine || l.xy == null) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2) Mark(l.xy[q], l.xy[q + 1], l.xy[q + 2], l.xy[q + 3], Contour);
            if (l.closed && l.xy.Length >= 4) Mark(l.xy[l.xy.Length - 2], l.xy[l.xy.Length - 1], l.xy[0], l.xy[1], Contour);
        }
        int stepLines = 0;
        foreach (WorldLine l in layer.lines)
        {
            switch (l.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall:
                case WorldLineKind.Cliff: case WorldLineKind.SmallCliff: case WorldLineKind.EarthBank:
                    break;
                default:
                    continue;
            }
            if (l.xy == null) continue;
            stepLines++;
            for (int q = 0; q + 3 < l.xy.Length; q += 2) Mark(l.xy[q], l.xy[q + 1], l.xy[q + 2], l.xy[q + 3], Step);
        }
        if (stepLines == 0) return g;
        // Houses and water keep their own heights and part the land like a wall does (without making a step)
        for (int j = 0; j < R; j++)
            for (int i = 0; i < C; i++)
            {
                int b = layer.At(g.minx + i * res, g.miny + j * res) & WorldCell.BaseMask;
                if (b == WorldCell.Building || b == WorldCell.Water) mark[j * C + i] |= Block;
            }

        var h = (float[])g.h.Clone();
        var seen = new bool[C * R];
        var cells = new List<int>();
        var stack = new Stack<int>();
        var levels = new List<float>();
        int maxCells = (int)(MaxArea / (res * res)), made = 0;
        for (int start = 0; start < C * R; start++)
        {
            if (seen[start] || mark[start] != 0) continue;
            cells.Clear(); levels.Clear();
            int steps = 0, sideSteps = 0;
            float lo = float.MaxValue, hi = float.MinValue;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int k = stack.Pop();
                cells.Add(k);
                lo = Math.Min(lo, g.h[k]); hi = Math.Max(hi, g.h[k]);
                int i = k % C, j = k / C;
                for (int d = 0; d < 4; d++)
                {
                    int ni = i + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = j + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (ni < 0 || nj < 0 || ni >= C || nj >= R) continue;
                    int nk = nj * C + ni;
                    byte m = mark[nk];
                    if (m == 0)
                    {
                        if (!seen[nk]) { seen[nk] = true; stack.Push(nk); }
                        continue;
                    }
                    if ((m & Step) != 0)
                    {
                        // Only a wall across the slope holds a drop: one running down the slope (beside a street that
                        // climbs) does not, else the street would turn into a staircase of flat pieces
                        float gx = g.h[j * C + Math.Min(C - 1, i + 1)] - g.h[j * C + Math.Max(0, i - 1)];
                        float gz = g.h[Math.Min(R - 1, j + 1) * C + i] - g.h[Math.Max(0, j - 1) * C + i];
                        float gl = (float)Math.Sqrt(gx * gx + gz * gz);
                        float across = gl > 1e-3f ? Math.Abs((ni - i) * gx + (nj - j) * gz) / gl : 1f;
                        if (across > 0.6f) steps++;
                        else sideSteps++;
                    }
                    else if ((m & Contour) != 0) levels.Add(g.h[nk]);
                }
            }
            // Only a part that a wall, stairs or cliff really borders: some metres of it, and a fair share of the edge
            // (a wall's end touching a corner of a big part is not the drop's place)
            if (cells.Count > maxCells || cells.Count < 6 || levels.Count < 2) continue;
            if (steps * res < 6f || steps < (steps + sideSteps + levels.Count) / 5) continue;
            // Mostly walls down the slope (a strip between walls beside a climbing street): no terrace
            if (sideSteps > steps * 1.5f) continue;
            // A long narrow strip between walls is a ramp or a walled way, not a terrace (2026-12-08, Anders on Bergen
            // at 3026,1777: the asphalt ramp between two walls was lifted up to 3 m in a hump, the land round it flat):
            // it keeps the contours' even slope
            if (Strip(cells, C, res)) continue;
            levels.Sort();
            float cLo = levels[0], cHi = levels[levels.Count - 1];
            if (cHi - cLo > eq * 0.5f) continue;                     // touches both contours: the slope stays
            if (hi - lo > eq * 1.05f) continue;                      // more than one band (a knoll, a hollow, a long climbing street)
            float level = levels[levels.Count / 2];
            // The contour really borders it (some metres of it), and the part lies all on one side of that contour,
            // between it and the next one: the contour is the part's lowest or its highest ground
            if (levels.Count * res < 4f) continue;
            if (Math.Min(Math.Abs(level - lo), Math.Abs(level - hi)) > eq * 0.25f) continue;
            // The drop must land at the walls: every part of it well off the flat level lies by a wall, stairs or cliff
            // (else the step would come at a house's side or the edge of a paved area instead)
            bool byWalls = true;
            int r = (int)Math.Ceiling(NearWall / res);
            foreach (int k in cells)
            {
                if (Math.Abs(g.h[k] - level) < eq * 0.25f) continue;
                int ci = k % C, cj = k / C;
                bool near = false;
                for (int dj = -r; dj <= r && !near; dj++)
                    for (int di = -r; di <= r && !near; di++)
                    {
                        int ni = ci + di, nj = cj + dj;
                        if (ni >= 0 && nj >= 0 && ni < C && nj < R && (mark[nj * C + ni] & Step) != 0) near = true;
                    }
                if (!near) { byWalls = false; break; }
            }
            if (!byWalls) continue;
            foreach (int k in cells) h[k] = level;
            made++;
        }
        int yards = Yards(g, h, mark, layer);
        log?.Invoke($"terraces: {made} parts made flat ({stepLines} walls and cliffs), {yards} small yards up or down stairs");
        return new TvHeights { cell = g.cell, minx = g.minx, miny = g.miny, rows = R, cols = C, h = h };
    }

    const float StripWidth = 7f;         // m: a part narrower than this on average, and long, is a walled way
    static bool Strip(List<int> cells, int C, float res)
    {
        // Its length: the longest distance across its cells' extent; its mean width: area over length
        int i0 = int.MaxValue, i1 = int.MinValue, j0 = int.MaxValue, j1 = int.MinValue;
        foreach (int k in cells)
        {
            int i = k % C, j = k / C;
            if (i < i0) i0 = i; if (i > i1) i1 = i; if (j < j0) j0 = j; if (j > j1) j1 = j;
        }
        float len = (float)Math.Sqrt((i1 - i0 + 1) * (i1 - i0 + 1) + (j1 - j0 + 1) * (j1 - j0 + 1)) * res;
        float width = cells.Count * res * res / Math.Max(res, len);
        return len >= 12f && width < StripWidth && len >= width * 3f;
    }

    // ---- Small yards up a flight of stairs (2026-12-05, Anders on Bergen: "när det finns en trappa som leder upp till
    // ett väldigt litet område ... höj inte upp den delen som är till hela trottoaren, hela staden, utan höj upp
    // innergården") ----
    // Stairs between a whole street (open land that goes on and on) and a small yard closed in by houses and walls: the
    // yard is the part that lies higher, never the street. The whole yard is made one flat level a flight above the
    // street (or below it, a sunken yard, when the contours already put it lower); the street keeps its height. The
    // stairs then climb from the street to the yard (PlanStairs reads these heights), and the walls round the yard hold
    // the step.
    const float YardMax = 900f;          // m2: a yard at most this big
    const float StreetMin = 3000f;       // m2: the other end opens onto at least this much land
    const float FlightMin = 0.45f, FlightMax = 3f;
    const int YardMinCells = 4;          // a pocket of a cell or two by a door is a landing, not a yard
    public static List<float> FoundYards;    // checks outside the game: set a list to get e, n, cells, street, level of each

    static int Yards(TvHeights g, float[] h, byte[] mark, WorldLayer layer)
    {
        int C = g.cols, R = g.rows;
        float res = g.cell;
        // The stairs part the land here too, so the two ends are not one area round the flight's own side
        var stairs = new List<float[]>();
        var block = new bool[C * R];
        for (int k = 0; k < C * R; k++) block[k] = (mark[k] & (Step | Block)) != 0;
        foreach (WorldLine l in layer.lines)
        {
            if (l.kind != WorldLineKind.Stairs || l.xy == null || l.xy.Length < 4) continue;
            var xy = new float[l.xy.Length];
            for (int q = 0; q < xy.Length; q++) xy[q] = (float)l.xy[q];
            stairs.Add(xy);
            for (int q = 0; q + 3 < xy.Length; q += 2)
            {
                double len = Math.Sqrt((xy[q + 2] - xy[q]) * (xy[q + 2] - xy[q]) + (xy[q + 3] - xy[q + 1]) * (xy[q + 3] - xy[q + 1]));
                int steps = Math.Max(1, (int)Math.Ceiling(len / (res * 0.4)));
                for (int s = 0; s <= steps; s++)
                {
                    double t = (double)s / steps;
                    int i = (int)Math.Round((xy[q] + (xy[q + 2] - xy[q]) * t - g.minx) / res), j = (int)Math.Round((xy[q + 1] + (xy[q + 3] - xy[q + 1]) * t - g.miny) / res);
                    if (i >= 0 && j >= 0 && i < C && j < R) block[j * C + i] = true;
                }
            }
        }
        int yardMax = (int)(YardMax / (res * res)), streetMin = (int)(StreetMin / (res * res));
        var seen = new int[C * R];
        int stamp = 0, made = 0;
        var stack = new Stack<int>();
        var area = new List<int>();

        // The open cell just beyond an end of a flight (from (ax, az) away from (bx, bz)), or -1
        int Beyond(float ax, float az, float bx, float bz)
        {
            float dx = ax - bx, dz = az - bz, dl = (float)Math.Sqrt(dx * dx + dz * dz);
            if (dl < 1e-3f) return -1;
            dx /= dl; dz /= dl;
            for (float d = res * 0.8f; d <= res * 2.6f; d += res * 0.4f)
            {
                int i = (int)Math.Round((ax + dx * d - g.minx) / res), j = (int)Math.Round((az + dz * d - g.miny) / res);
                if (i < 0 || j < 0 || i >= C || j >= R) return -1;
                if (!block[j * C + i]) return j * C + i;
            }
            return -1;
        }

        // The land reached from a cell without crossing a wall, house, water or stairs, up to limit cells (more: open land)
        int Flood(int from, int limit, List<int> into)
        {
            into.Clear();
            stamp++;
            stack.Clear();
            seen[from] = stamp;
            stack.Push(from);
            while (stack.Count > 0)
            {
                int k = stack.Pop();
                into.Add(k);
                if (into.Count > limit) return into.Count;
                int i = k % C, j = k / C;
                for (int d = 0; d < 4; d++)
                {
                    int ni = i + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = j + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (ni < 0 || nj < 0 || ni >= C || nj >= R) continue;
                    int nk = nj * C + ni;
                    if (block[nk] || seen[nk] == stamp) continue;
                    seen[nk] = stamp;
                    stack.Push(nk);
                }
            }
            return into.Count;
        }

        // The lines that part the land, as segments (e0, n0, e1, n1): walls, cliffs, banks and stairs
        var parts = new List<float[]>();
        foreach (WorldLine l in layer.lines)
        {
            switch (l.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.Cliff: case WorldLineKind.SmallCliff:
                case WorldLineKind.EarthBank: case WorldLineKind.Stairs: case WorldLineKind.HighFence: case WorldLineKind.Hedge: case WorldLineKind.Barrier:
                    break;
                default:
                    continue;
            }
            if (l.xy == null) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2) parts.Add(new[] { (float)l.xy[q], (float)l.xy[q + 1], (float)l.xy[q + 2], (float)l.xy[q + 3] });
        }
        bool CrossesPart(float ax, float az, float bx, float bz)
        {
            float x0 = Math.Min(ax, bx), x1 = Math.Max(ax, bx), z0 = Math.Min(az, bz), z1 = Math.Max(az, bz);
            foreach (float[] s in parts)
            {
                if (Math.Max(s[0], s[2]) < x0 || Math.Min(s[0], s[2]) > x1 || Math.Max(s[1], s[3]) < z0 || Math.Min(s[1], s[3]) > z1) continue;
                float d1 = (s[2] - s[0]) * (az - s[1]) - (s[3] - s[1]) * (ax - s[0]), d2 = (s[2] - s[0]) * (bz - s[1]) - (s[3] - s[1]) * (bx - s[0]);
                float d3 = (bx - ax) * (s[1] - az) - (bz - az) * (s[0] - ax), d4 = (bx - ax) * (s[3] - az) - (bz - az) * (s[2] - ax);
                if (d1 * d2 <= 0f && d3 * d4 <= 0f) return true;
            }
            return false;
        }
        // An area left open corner to corner (2026-12-08, Anders on Bergen at 3026,1777: the walled way south from the
        // stairs, 4.5 m wide, was on the 2 m cells joined only corner to corner, so its south end looked like a closed
        // yard of 52 m2 and was lifted a flight, 3 m, over the street): a free cell beyond a corner of the area, both
        // cells beside that corner blocked, and no wall, cliff or stairs on the map between the two and no house at the
        // corner. Then the area is not closed in.
        bool Leaks(List<int> cellsIn)
        {
            var set = new HashSet<int>(cellsIn);
            foreach (int k in cellsIn)
            {
                int i = k % C, j = k / C;
                for (int di = -1; di <= 1; di += 2)
                    for (int dj = -1; dj <= 1; dj += 2)
                    {
                        int ni = i + di, nj = j + dj;
                        if (ni < 0 || nj < 0 || ni >= C || nj >= R) continue;
                        int nk = nj * C + ni;
                        if (block[nk] || set.Contains(nk)) continue;
                        if (!block[j * C + ni] || !block[nj * C + i]) continue;
                        float ax = g.minx + i * res, az = g.miny + j * res, bx = g.minx + ni * res, bz = g.miny + nj * res;
                        int b = layer.At((ax + bx) / 2.0, (az + bz) / 2.0) & WorldCell.BaseMask;
                        if (b == WorldCell.Building || b == WorldCell.Water) continue;
                        if (!CrossesPart(ax, az, bx, bz)) return true;
                    }
            }
            return false;
        }

        var yardCells = new List<int>();
        foreach (float[] c in stairs)
        {
            int n = c.Length / 2;
            float ax = c[0], az = c[1], bx = c[c.Length - 2], bz = c[c.Length - 1];
            float total = 0f;
            for (int q = 0; q + 3 < c.Length; q += 2) total += (float)Math.Sqrt((c[q + 2] - c[q]) * (c[q + 2] - c[q]) + (c[q + 3] - c[q + 1]) * (c[q + 3] - c[q + 1]));
            if (total < 1f) continue;
            int ka = Beyond(ax, az, c[2], c[3]), kb = Beyond(bx, bz, c[c.Length - 4], c[c.Length - 3]);
            if (ka < 0 || kb < 0) continue;
            int sa = Flood(ka, streetMin, area);
            bool aYard = sa <= yardMax;
            if (aYard) { yardCells.Clear(); yardCells.AddRange(area); }
            int sb = Flood(kb, streetMin, area);
            bool bYard = sb <= yardMax;
            if (aYard == bYard) continue;
            if (aYard ? sb <= streetMin : sa <= streetMin) continue;     // the other end is not a whole street
            if (!aYard) { yardCells.Clear(); yardCells.AddRange(area); }
            if (yardCells.Count < YardMinCells) continue;
            // Not closed after all: the 2 m cells of two walls close together left the way on only corner to corner
            if (Leaks(yardCells)) continue;
            // Another flight into the same yard: a way through, not a yard up one flight
            int street = aYard ? kb : ka;
            bool through = false;
            foreach (float[] o in stairs)
            {
                if (o == c) continue;
                foreach (int ko in new[] { Beyond(o[0], o[1], o[2], o[3]), Beyond(o[o.Length - 2], o[o.Length - 1], o[o.Length - 4], o[o.Length - 3]) })
                    if (ko >= 0 && yardCells.Contains(ko)) through = true;
                if (through) break;
            }
            if (through) continue;
            float streetH = h[street];
            double mean = 0;
            foreach (int k in yardCells) mean += h[k];
            mean /= yardCells.Count;
            float flight = Math.Max(FlightMin, Math.Min(FlightMax, total * 0.55f));
            // Up, unless the contours already put the yard clearly lower (a sunken yard, a cellar way)
            float level = mean < streetH - 0.5f ? streetH - flight : streetH + flight;
            foreach (int k in yardCells) h[k] = level;
            made++;
            FoundYards?.AddRange(new[] { (ax + bx) / 2f, (az + bz) / 2f, yardCells.Count, streetH, level });
        }
        return made;
    }
}
