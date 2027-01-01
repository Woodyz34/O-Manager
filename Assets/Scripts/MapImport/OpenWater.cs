using System;
using System.Collections.Generic;

namespace MapImport
{
    // Water with no black edge can be waded (2026-12-31, Anders on Illern: a small pond, "301.1 Göl (liten yta)", in a
    // marsh stopped the runner like a lake, in 2D and in 3D, though it has no black bank line). ISOM: the black bank line
    // is what tells that a body of water must not be crossed. So uncrossable water (301) that has no black line round
    // it is read as shallow water (302): slow, waded, still drawn and shown as water.
    //
    // A lake is often drawn as several areas that touch (a big lake cut into pieces, an island's lake), with the bank line
    // only on the outer shore. The pieces are taken together: one body of water, judged by its whole shore.
    public static class OpenWater
    {
        // Share of the shore that a black line must follow for the water to stay uncrossable
        public const double BankShare = 0.2;
        const double Near = 0.25;            // mm on the paper: a line this close to the shore follows it
        const int MaxPixels = 24000000;      // the raster below, at most
        // A body of water bigger than this is a lake, bank line or not (2027-01-01, Anders on Delsjön: one could swim
        // across whole lakes in summer; that mapper draws no bank lines at all). Illern's pond in the marsh is ~450 m2.
        public const double MaxWadedM2 = 1000;

        // Gives every area of uncrossable water with no black bank a copy of its symbol that is shallow water.
        // Returns how many areas were changed.
        public static int Mark(MapFile map, Action<string> log = null)
        {
            var water = new List<MapObject>();
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (MapObject o in map.objects)
            {
                if (o.kind != SymbolKind.Area || o.symbol == null || o.parts.Count == 0) continue;
                if (SymbolRules.Isom2017Major(o.symbol) != 301 || GridBuilder.IsDecoration(o.symbol)) continue;
                water.Add(o);
                foreach (double[] p in o.parts)
                    for (int i = 0; i + 1 < p.Length; i += 2)
                    {
                        minX = Math.Min(minX, p[i]); maxX = Math.Max(maxX, p[i]);
                        minY = Math.Min(minY, p[i + 1]); maxY = Math.Max(maxY, p[i + 1]);
                    }
            }
            if (water.Count == 0) return 0;

            // A raster over all the water, a pixel 0.1 mm (finer than any line's width) or coarser on a huge map
            double pad = 1.0;
            minX -= pad; minY -= pad; maxX += pad; maxY += pad;
            double px = 0.1;
            while ((maxX - minX) / px * ((maxY - minY) / px) > MaxPixels) px *= 1.25;
            int cols = (int)Math.Ceiling((maxX - minX) / px) + 1, rows = (int)Math.Ceiling((maxY - minY) / px) + 1;
            double scale = 1.0 / px;

            // Which body of water each pixel belongs to: the areas, numbered, then joined where they touch
            var owner = new int[rows * cols];
            for (int i = 0; i < owner.Length; i++) owner[i] = -1;
            var parent = new int[water.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
            for (int w = 0; w < water.Count; w++)
            {
                int k = w;
                GridBuilder.FillCells(water[w].parts, minX, minY, scale, cols, rows, (r, c) =>
                {
                    int idx = r * cols + c;
                    if (owner[idx] >= 0) parent[Find(owner[idx])] = Find(k);
                    owner[idx] = k;
                });
            }
            // Pieces that touch, or nearly (a pixel's neighbours), are one body
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int a = owner[r * cols + c];
                    if (a < 0) continue;
                    for (int y = 0; y <= 2; y++)
                        for (int x = -2; x <= 2; x++)
                        {
                            if (y == 0 && x <= 0) continue;
                            int rr = r + y, cc = c + x;
                            if (rr >= rows || cc < 0 || cc >= cols) continue;
                            int b = owner[rr * cols + cc];
                            if (b >= 0 && b != a) parent[Find(b)] = Find(a);
                        }
                }

            // The black lines that make a bank: the bank line itself, and every black line that stops a runner (an
            // impassable wall or fence along a harbour)
            var bank = new bool[rows * cols];
            int reach = Math.Max(1, (int)Math.Ceiling(Near * scale));
            foreach (MapObject o in map.objects)
            {
                if (o.kind != SymbolKind.Line || !IsBankLine(map, o.symbol)) continue;
                double half = o.symbol.line != null ? Math.Max(o.symbol.line.width, o.symbol.line.doubleWidth) / 2 : 0;
                int r2 = reach + (int)Math.Ceiling(half * scale);
                foreach (double[] p in o.parts)
                    for (int i = 0; i + 3 < p.Length; i += 2) Segment(p[i], p[i + 1], p[i + 2], p[i + 3], r2);
            }
            // An area symbol with a black border of its own
            foreach (MapObject o in water)
            {
                MapSymbol border = o.symbol.area?.border;
                if (border == null || !BlackLine(map, border)) continue;
                int r2 = reach + (int)Math.Ceiling(border.line.width / 2 * scale);
                foreach (double[] p in o.parts)
                    for (int i = 0; i + 1 < p.Length; i += 2)
                    {
                        int j = (i + 2) % p.Length;
                        if (j + 1 < p.Length) Segment(p[i], p[i + 1], p[j], p[j + 1], r2);
                    }
            }
            void Segment(double ax, double ay, double bx, double by, int r2)
            {
                if (Math.Max(ax, bx) < minX || Math.Min(ax, bx) > maxX || Math.Max(ay, by) < minY || Math.Min(ay, by) > maxY) return;
                double len = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                int steps = Math.Max(1, (int)Math.Ceiling(len * scale));
                for (int s = 0; s <= steps; s++)
                {
                    double t = (double)s / steps;
                    int c0 = (int)Math.Floor((ax + (bx - ax) * t - minX) * scale), r0 = (int)Math.Floor((ay + (by - ay) * t - minY) * scale);
                    for (int y = -r2; y <= r2; y++)
                        for (int x = -r2; x <= r2; x++)
                        {
                            if (x * x + y * y > r2 * r2) continue;
                            int rr = r0 + y, cc = c0 + x;
                            if (rr >= 0 && cc >= 0 && rr < rows && cc < cols) bank[rr * cols + cc] = true;
                        }
                }
            }

            // Pieces drawn edge to edge leave a thin gap between their fills: closed, so it is no shore
            var filled = (int[])owner.Clone();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    if (owner[r * cols + c] >= 0) continue;
                    int At(int rr, int cc) => rr < 0 || cc < 0 || rr >= rows || cc >= cols ? -1 : owner[rr * cols + cc];
                    int l = Math.Max(At(r, c - 1), At(r, c - 2)), rt = Math.Max(At(r, c + 1), At(r, c + 2));
                    int d = Math.Max(At(r - 1, c), At(r - 2, c)), u = Math.Max(At(r + 1, c), At(r + 2, c));
                    if (l >= 0 && rt >= 0) filled[r * cols + c] = l;
                    else if (d >= 0 && u >= 0) filled[r * cols + c] = d;
                }

            // Each body's shore: water pixels with land beside them; how many of them a black line follows
            var shore = new Dictionary<int, int>();
            var banked = new Dictionary<int, int>();
            var size = new Dictionary<int, int>();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int a = filled[r * cols + c];
                    if (a < 0) continue;
                    int whole = Find(a);
                    size[whole] = size.TryGetValue(whole, out int z) ? z + 1 : 1;
                    bool edge = false;
                    for (int y = -1; y <= 1 && !edge; y++)
                        for (int x = -1; x <= 1 && !edge; x++)
                        {
                            int rr = r + y, cc = c + x;
                            if (rr < 0 || cc < 0 || rr >= rows || cc >= cols || filled[rr * cols + cc] < 0) edge = true;
                        }
                    if (!edge) continue;
                    int body = Find(a);
                    shore[body] = shore.TryGetValue(body, out int n) ? n + 1 : 1;
                    if (bank[r * cols + c]) banked[body] = banked.TryGetValue(body, out int m) ? m + 1 : 1;
                }

            // Shallow copies of the symbols, one per symbol
            var copies = new Dictionary<MapSymbol, MapSymbol>();
            int nextKey = 0;
            foreach (int key in map.symbols.Keys) nextKey = Math.Max(nextKey, key + 1);
            int changed = 0;
            var bodies = new HashSet<int>();
            for (int w = 0; w < water.Count; w++)
            {
                MapObject o = water[w];
                string name = (o.symbol.name ?? "").ToLowerInvariant();
                if (SymbolRules.IsForbiddenArea(o.symbol) || GridBuilder.IsDecoration(o.symbol) || name.Contains("otillåten") || name.Contains("forbidden")) continue;
                if (LakeName(name)) continue;
                int body = Find(w);
                int all = shore.TryGetValue(body, out int s) ? s : 0;
                int black = banked.TryGetValue(body, out int b) ? b : 0;
                if (all == 0 || black >= BankShare * all) continue;
                double m = px * map.MetersPerMm;
                if ((size.TryGetValue(body, out int pixels) ? pixels : 0) * m * m > MaxWadedM2) continue;
                if (!copies.TryGetValue(o.symbol, out MapSymbol copy))
                {
                    copy = o.symbol.Copy();
                    copy.key = nextKey++;
                    copy.major = 302;
                    copy.oldNumbers = false;
                    map.symbols[copy.key] = copy;
                    copies[o.symbol] = copy;
                }
                o.symbol = copy;
                changed++;
                bodies.Add(body);
            }
            if (changed > 0) log?.Invoke($"Small water with no black bank line, waded as shallow water: {changed} areas in {bodies.Count} places");
            return changed;
        }

        // Named as a big lake by the mapper: "Stor sjöyta", "Dominerande ... vattenyta 70%", "Dominant uncrossable body of water"
        static bool LakeName(string name) =>
            name.Contains("stor sjö") || name.Contains("dominer") || name.Contains("dominant") || name.Contains("large lake");

        static bool BlackColor(MapFile map, int c)
        {
            if (c < 0 || c >= map.colors.Count) return false;
            MapColor k = map.colors[c];
            return k.r < 90 && k.g < 90 && k.b < 90;
        }

        static bool BlackLine(MapFile map, MapSymbol s)
        {
            if (s?.line == null) return false;
            return BlackColor(map, s.line.color) || BlackColor(map, s.line.leftColor) || BlackColor(map, s.line.rightColor);
        }

        static bool IsBankLine(MapFile map, MapSymbol s)
        {
            if (s == null || !BlackLine(map, s)) return false;
            int major = SymbolRules.Isom2017Major(s);
            if (major == 301 || major == 307) return true;
            return SymbolRules.For(s, false).role == TerrainRole.BlockingLine || SymbolRules.For(s, true).role == TerrainRole.BlockingLine;
        }
    }
}
