using System;
using System.Collections.Generic;
using MapImport;

// The built-up areas of a forest map (2026-12-23, Anders: "om det är minst 10 hus som sitter nära varandra ... då ska det
// vara en stad och bygga upp det som man gör i 3D-sprint. Men det ska inte vara så att det ska vara lyxiga hus mitt i
// skogen"). In them the 3D world builds the sprint towns' houses, street things, gardens and people; everywhere else the
// forest stays as it is, with its simple cottages.
// What a town is: houses with at most Gap metres between one and the next belong together. Together they are a town when
// they are ten or more; or four or more with big buildings among them (a school, an industrial area, blocks of flats); or a
// few with streets and paving over a third of the ground among them. A farm with its barns is none. The town reaches Around
// metres out from its houses.
// Worked out once for a map, from the world layer alone, so every piece of the world agrees. Plain C#.
public class TvSuburbs
{
    const float Gap = 34f, Around = 22f, PavedShare = 0.3f;
    const float Coarse = 4f;

    public class Area
    {
        public double e, n;             // its middle
        public int houses;
        public float weight, paved;     // what the houses count for; the share of paving among them
        public bool town;
    }

    public readonly List<Area> areas = new List<Area>();
    public TvTown town;                 // the style of its houses; no bridges, tunnels or stairs of its own
    bool[] inside;

    // The same areas with the style of another terrain look
    public TvSuburbs WithLook(TerrainLook look)
    {
        var s = (TvSuburbs)MemberwiseClone();
        s.town = town.WithLook(look);
        return s;
    }

    int cols, rows;
    double minE, minN;

    public bool Has(double e, double n)
    {
        int i = (int)Math.Floor((e - minE) / Coarse), j = (int)Math.Floor((n - minN) / Coarse);
        return i >= 0 && j >= 0 && i < cols && j < rows && inside[j * cols + i];
    }

    // Whether any of it lies in the square round a point
    public bool Near(double e, double n, double reach)
    {
        int i0 = Math.Max(0, (int)Math.Floor((e - reach - minE) / Coarse)), i1 = Math.Min(cols - 1, (int)Math.Floor((e + reach - minE) / Coarse));
        int j0 = Math.Max(0, (int)Math.Floor((n - reach - minN) / Coarse)), j1 = Math.Min(rows - 1, (int)Math.Floor((n + reach - minN) / Coarse));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                if (inside[j * cols + i]) return true;
        return false;
    }

    // Null when the map has none
    public static TvSuburbs Find(WorldLayer layer, TerrainLook look)
    {
        if (layer == null || layer.cells == null) return null;
        // (the houses under an out-of-bounds area are houses here too)
        TvTown.HousesUnderOutOfBounds(layer);
        var s = new TvSuburbs { minE = layer.minE, minN = layer.minN };
        float c = layer.cell;
        int C = layer.cols, Rw = layer.rows;
        s.cols = (int)Math.Ceiling(C * c / Coarse) + 1;
        s.rows = (int)Math.Ceiling(Rw * c / Coarse) + 1;
        int n = s.cols * s.rows;
        // The houses: joined building cells
        var weight = new float[n];
        var count = new int[n];
        var home = new bool[n];
        var paving = new bool[n];
        var seen = new bool[C * Rw];
        var todo = new Stack<int>();
        int found = 0;
        for (int start = 0; start < seen.Length; start++)
        {
            int kind = layer.cells[start] & WorldCell.BaseMask;
            if (kind == WorldCell.Paved) paving[s.At(start % C, start / C, c)] = true;
            if (kind != WorldCell.Building || seen[start]) continue;
            int cellsOf = 0;
            seen[start] = true;
            todo.Push(start);
            while (todo.Count > 0)
            {
                int k = todo.Pop(), ci = k % C, cj = k / C;
                cellsOf++;
                home[s.At(ci, cj, c)] = true;
                if (ci > 0) Try(k - 1);
                if (ci < C - 1) Try(k + 1);
                if (cj > 0) Try(k - C);
                if (cj < Rw - 1) Try(k + C);
            }
            float m2 = cellsOf * c * c;
            weight[s.At(start % C, start / C, c)] += m2 < 20f ? 0.4f : 1f + Math.Min(4f, m2 / 400f);
            count[s.At(start % C, start / C, c)]++;
            found++;
        }
        void Try(int k)
        {
            if (seen[k] || (layer.cells[k] & WorldCell.BaseMask) != WorldCell.Building) return;
            seen[k] = true;
            todo.Push(k);
        }
        if (found < 4) return null;
        // The streets drawn as lines
        foreach (WorldLine l in layer.lines)
        {
            if (l.kind != WorldLineKind.WideRoad && l.kind != WorldLineKind.Road && l.kind != WorldLineKind.Tram) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2)
            {
                float dx = l.xy[q + 2] - l.xy[q], dz = l.xy[q + 3] - l.xy[q + 1];
                int steps = Math.Max(1, (int)(Math.Sqrt(dx * dx + dz * dz) / (Coarse * 0.7f)));
                for (int i = 0; i <= steps; i++)
                {
                    int a = (int)((l.xy[q] + dx * i / steps - s.minE) / Coarse), b = (int)((l.xy[q + 1] + dz * i / steps - s.minN) / Coarse);
                    if (a >= 0 && b >= 0 && a < s.cols && b < s.rows) paving[b * s.cols + a] = true;
                }
            }
        }
        // The houses that belong together: their surroundings, half the gap wide, meet
        bool[] joined = s.Widen(home, Gap / 2f);
        var mark = new int[n];
        var parts = new List<Area>();
        var ground = new List<int>();
        for (int start = 0; start < n; start++)
        {
            if (!joined[start] || mark[start] != 0) continue;
            var area = new Area();
            parts.Add(area);
            int id = parts.Count, all = 0, hard = 0;
            double se = 0, sn = 0;
            mark[start] = id;
            todo.Push(start);
            while (todo.Count > 0)
            {
                int k = todo.Pop(), ci = k % s.cols, cj = k / s.cols;
                all++;
                if (paving[k]) hard++;
                area.weight += weight[k];
                area.houses += count[k];
                se += ci; sn += cj;
                if (ci > 0) Join(k - 1);
                if (ci < s.cols - 1) Join(k + 1);
                if (cj > 0) Join(k - s.cols);
                if (cj < s.rows - 1) Join(k + s.cols);
            }
            void Join(int k)
            {
                if (!joined[k] || mark[k] != 0) return;
                mark[k] = id;
                todo.Push(k);
            }
            area.paved = hard / (float)all;
            area.e = s.minE + (se / all + 0.5) * Coarse;
            area.n = s.minN + (sn / all + 0.5) * Coarse;
            area.town = area.houses >= 10 && area.weight >= 8f || area.houses >= 4 && area.weight >= 16f || area.weight >= 5f && area.paved >= PavedShare;
        }
        bool any = false;
        for (int k = 0; k < n; k++)
        {
            home[k] &= mark[k] > 0 && parts[mark[k] - 1].town;
            any |= home[k];
        }
        foreach (Area a in parts) if (a.houses > 1) s.areas.Add(a);
        if (!any) return null;
        s.inside = s.Widen(home, Around);
        s.town = TvTown.ForSuburbs(layer, look);
        return s;
    }

    int At(int ci, int cj, float c) => (int)(cj * c / Coarse) * cols + (int)(ci * c / Coarse);

    // Every cell within reach metres of a set one (nearest set cell by two sweeps along the rows, then the columns)
    bool[] Widen(bool[] set, float reach)
    {
        int r = (int)Math.Floor(reach / Coarse);
        var row = new int[set.Length];
        const int Far = 1 << 14;
        for (int j = 0; j < rows; j++)
        {
            int d = Far;
            for (int i = 0; i < cols; i++) { d = set[j * cols + i] ? 0 : Math.Min(Far, d + 1); row[j * cols + i] = d; }
            d = Far;
            for (int i = cols - 1; i >= 0; i--) { d = set[j * cols + i] ? 0 : Math.Min(Far, d + 1); row[j * cols + i] = Math.Min(row[j * cols + i], d); }
        }
        var wide = new bool[set.Length];
        float r2 = reach * reach / (Coarse * Coarse);
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
                for (int o = -r; o <= r && !wide[j * cols + i]; o++)
                {
                    int jj = j + o;
                    if (jj < 0 || jj >= rows) continue;
                    int d = row[jj * cols + i];
                    if (d <= r && d * d + o * o <= r2) wide[j * cols + i] = true;
                }
        return wide;
    }
}
