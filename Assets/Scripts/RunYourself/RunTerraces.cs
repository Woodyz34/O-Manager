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
        log?.Invoke($"terraces: {made} parts made flat ({stepLines} walls and cliffs)");
        return new TvHeights { cell = g.cell, minx = g.minx, miny = g.miny, rows = R, cols = C, h = h };
    }
}
