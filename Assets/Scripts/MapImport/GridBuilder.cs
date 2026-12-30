using System;
using System.Collections.Generic;

// Turns a map file into the walkability grid the runners use: one speed per cell (0 = can't be entered) and a
// ground height per cell for uphill and downhill.
//
// Order of work, each step on top of the one before:
//   1. areas (forest, open land, marsh, lakes, buildings ...), the colour drawn on top wins, like on the paper
//   1b. stony ground and boulder fields slow down the ground under them
//   2. walls and fences that take a moment to cross
//   3. paths and roads: every cell a path line passes through gets the path's speed, so a path has no slow gaps
//   4. impassable lines (cliffs, high fences, impassable walls) do not close cells: they are kept as lines, together
//      with the edges of the ground nobody can run on (houses, gardens, lakes ...), see StepWalls (2026-12-02)
//   5. bridges and crossing points open the way again
//   6. everything outside the map is closed: beyond the edge of what is drawn, under white "mask" areas that
//      mappers put over the parts that are not part of the map, under symbols named as a club badge or logo, and
//      under small groups of drawn things out in the white margin (logos, the legend, a sponsor)
//   7. StepWalls: cells a house, a garden or a lake only partly covers are opened where they have room, and every
//      step from one cell to the next that crosses an impassable line or edge is marked as blocked
//   8. small runnable islands nobody can get to from the rest of the map are closed (the legend, a badge)
namespace MapImport
{
    public class MapGrid2
    {
        public int rows, cols;
        public float cellSize;          // metres
        public double minE, minN;       // ground coordinates (metres) of the grid's lower left corner
        public float[] speed;           // rows * cols, row 0 at the south
        public float[] height;          // metres, relative
        public byte[] kind;             // rows * cols, what the ground is (GroundKind): marsh, open land, green ...
        public bool hasHeights;
        public bool[] outside;          // rows * cols: outside the map (MarkOutside, the map edge), never opened again
        // StepWalls (2026-12-02): per cell, bit d set = the step in direction d (N, NE, E, SE, S, SW, W, NW, as
        // AStarPathfinder) crosses an impassable line or edge; null on grids made without it
        public byte[] steps;
        // Where in the cell a runner stands, for cells whose middle is not free (a house corner, a narrow passage):
        // cell index -> offset from the cell's middle, in cells (-0.5 .. 0.5)
        public Dictionary<int, (float x, float y)> offsets;
        // The walls StepWalls found (x0, y0, x1, y1 in cells, cell (c, r) spans c..c+1, r..r+1); not saved, for checks
        public List<double[]> walls;
        // Cells a wall cuts into pieces (StepWalls, 2026-12-10): which piece each small cell is in, and a runner spot of
        // its own for each piece other than the one the cell's spot is in (a strip between two walls narrower than a
        // cell); null on grids made without it
        public List<StepWalls.PieceCell> pieceCells;

        public float Speed(int row, int col) => speed[row * cols + col];
    }

    public static class GridBuilder
    {
        // The most cells a map's grid may have
        const double MaxCells = 400e6;

        public static MapGrid2 Build(MapFile map, MapExtent extent, bool sprint, float cellSize, Action<string> log = null)
        {
            // Impassable lines do not close cells any more: they are lines, like in the 3D world (2026-12-02, Anders:
            // a stair or a gap between two walls must be drawable and runnable wherever the cells happen to lie)
            MapGrid2 g = BuildSpeed(map, extent, sprint, cellSize, log);

            // 7. The lines and edges nobody can cross, and the cells a house, a garden or a lake only partly covers
            StepWalls.Apply(map, extent, sprint, g, log);

            // 8. Small islands: runnable bits that can't be reached from the rest of the map (a club badge or the
            //    legend in the white margin, a courtyard shut in by buildings) are closed, so nothing can be put there
            int islands = CloseIslands(g, out int islandCells);
            if (islands > 0) log?.Invoke($"Islands: {islands} small parts that can't be reached closed ({islandCells} cells)");

            // Heights from the contour lines
            var sw = System.Diagnostics.Stopwatch.StartNew();
            g.height = ContourHeights.Build(map, extent, g.rows, g.cols, cellSize, out g.hasHeights, log);
            log?.Invoke($"Heights from contours: {(g.hasHeights ? "done" : "no contours found")} in {sw.ElapsedMilliseconds} ms");
            return g;
        }

        // Steps 1 to 6: the speed of every cell
        // markOutside false: the cells outside the map are not worked out (the small cells StepWalls looks at a piece of
        // the map with; it takes outside from the big grid)
        public static MapGrid2 BuildSpeed(MapFile map, MapExtent extent, bool sprint, float cellSize, Action<string> log, bool markOutside = true)
        {
            double mpm = map.MetersPerMm;
            var g = new MapGrid2
            {
                cellSize = cellSize,
                minE = extent.minX * mpm,
                minN = extent.minY * mpm
            };
            double colsWanted = Math.Ceiling(extent.Width * mpm / cellSize);
            double rowsWanted = Math.Ceiling(extent.Height * mpm / cellSize);
            // A map file with something drawn far away from the rest (or a damaged file) would ask for a grid of
            // billions of cells: say so instead of running out of memory
            if (double.IsNaN(colsWanted) || double.IsNaN(rowsWanted) || colsWanted * rowsWanted > MaxCells)
            {
                throw new System.IO.InvalidDataException("The map is too big for the game (" +
                    Math.Round(extent.Width * mpm / 1000.0, 1) + " x " + Math.Round(extent.Height * mpm / 1000.0, 1) +
                    " km). Is something drawn far outside the map? Set a map edge around the part to use.");
            }
            g.cols = Math.Max(2, (int)colsWanted);
            g.rows = Math.Max(2, (int)rowsWanted);
            int n = g.rows * g.cols;
            g.speed = new float[n];
            g.kind = new byte[n];
            g.outside = new bool[n];
            var hard = new bool[n];           // buildings, out of bounds, impassable lines: paths don't open them
            var path = new bool[n];
            var building = new bool[n];
            var purple = new bool[n];         // the course setter's out-of-bounds area: no street under it opens it
            for (int i = 0; i < n; i++) g.speed[i] = 1f;

            // Paper mm -> cell coordinates
            double scale = mpm / cellSize;
            double ox = extent.minX, oy = extent.minY;

            // 1. Areas, bottom colour first, and the stony ground on them
            Areas(map, sprint, g, ox, oy, scale, hard, building, purple);

            // 2. Walls and fences
            // A cell is slowed once, by the slowest line in it (2026-12-30): it used to be slowed again for every bend of the
            // line, so a winding fence came out at 0.3 where a straight one is 0.8
            var slow = new Dictionary<int, float>();
            ForLines(map, sprint, TerrainRole.SlowLine, g, ox, oy, scale, (idx, rule) =>
            {
                if (!slow.TryGetValue(idx, out float share) || rule.speed < share) slow[idx] = rule.speed;
            });
            foreach (KeyValuePair<int, float> s in slow)
                if (g.speed[s.Key] > 0f) g.speed[s.Key] = Math.Min(g.speed[s.Key], Math.Max(0.3f, g.speed[s.Key] * s.Value));

            // 3. Paths
            // A path drawn over an out-of-bounds area is a way through it (sprint maps draw streets as wide lines
            // on top of the olive green), so only buildings, impassable lines and the purple out-of-bounds area keep a
            // path out.
            ForLines(map, sprint, TerrainRole.Path, g, ox, oy, scale, (idx, rule) =>
            {
                if (building[idx] || purple[idx]) return;
                g.speed[idx] = Math.Max(g.speed[idx], rule.speed);
                hard[idx] = false;
                path[idx] = true;
            });
            // 3b. Stairs (ISOM / ISSprOM 532): a way up or down with its own speed (quick up, slow down: the kind
            //     tells StairsSlopes which cells are stairs), so the speed of the stairs is set, not the quicker of the two
            var stairs = new bool[n];
            ForLines(map, sprint, TerrainRole.Stairs, g, ox, oy, scale, (idx, rule) =>
            {
                if (building[idx] || purple[idx]) return;
                g.speed[idx] = rule.speed;
                g.kind[idx] = GroundKind.Stairs;
                hard[idx] = false;
                stairs[idx] = true;
            });

            // 4. Impassable lines: kept as lines (StepWalls), they close no cells

            // 5. Bridges and crossing points
            ForLines(map, sprint, TerrainRole.Bridge, g, ox, oy, scale, (idx, rule) =>
            {
                if (purple[idx]) return;
                g.speed[idx] = Math.Max(g.speed[idx], rule.speed);
                hard[idx] = false;
            });
            foreach (MapObject o in map.objects)
            {
                if (o.kind != SymbolKind.Point) continue;
                TerrainRule rule = SymbolRules.For(o.symbol, sprint, map.terrain);
                if (rule.role != TerrainRole.Crossing) continue;
                int c = (int)Math.Floor((o.parts[0][0] - ox) * scale);
                int r = (int)Math.Floor((o.parts[0][1] - oy) * scale);
                int reach = sprint ? 1 : 0;
                for (int dr = -reach; dr <= reach; dr++)
                    for (int dc = -reach; dc <= reach; dc++)
                    {
                        int rr = r + dr, cc = c + dc;
                        if (rr < 0 || cc < 0 || rr >= g.rows || cc >= g.cols) continue;
                        int idx = rr * g.cols + cc;
                        g.speed[idx] = Math.Max(g.speed[idx], rule.speed);
                    }
            }

            // 6. Outside the map
            if (!markOutside) return g;
            int closed = MarkOutside(map, g, ox, oy, scale, sprint);
            // The parts of the map the player left out (not finished)
            if (map.boundary != null && map.boundary.Length >= 6)
            {
                for (int r = 0; r < g.rows; r++)
                {
                    double y = oy + (r + 0.5) / scale;
                    for (int c = 0; c < g.cols; c++)
                    {
                        int idx = r * g.cols + c;
                        if (!MapBoundary.Inside(map.boundary, ox + (c + 0.5) / scale, y))
                        {
                            g.outside[idx] = true;
                            if (g.speed[idx] <= 0f) continue;
                            g.speed[idx] = 0f;
                            closed++;
                        }
                    }
                }
            }
            log?.Invoke($"Outside the map: {closed} of {n} cells closed");
            return g;
        }

        // Step 1: the speed (and kind) of the ground itself, from the areas of the map; g.speed starts as white forest.
        // hard, building and purple may be null when nobody asks for them.
        static void Areas(MapFile map, bool sprint, MapGrid2 g, double ox, double oy, double scale, bool[] hard, bool[] building, bool[] purple)
        {
            int n = g.rows * g.cols;
            // 1. Areas, bottom colour first
            var areas = new List<(int prio, int order, MapObject obj, TerrainRule rule)>();
            int order = 0;
            foreach (MapObject o in map.objects)
            {
                if (o.kind != SymbolKind.Area) continue;
                TerrainRule rule = SymbolRules.For(o.symbol, sprint, map.terrain);
                // Areas that only tell what the ground looks like (broken ground, a boulder field) are kept for the
                // runners' map reading even when they do not change the speed
                if (rule.role != TerrainRole.Ground && rule.role != TerrainRole.Blocked && GroundKind.Of(o.symbol) == GroundKind.Forest) continue;
                // The purple out-of-bounds area on top of every other area, whatever the map's colour order says
                areas.Add((SymbolRules.IsPurpleOutOfBounds(o.symbol) ? -1 : TopColor(o.symbol), order++, o, rule));
            }
            areas.Sort((a, b) => a.prio != b.prio ? b.prio.CompareTo(a.prio) : a.order.CompareTo(b.order));
            // Marsh adds to the vegetation it lies in or under (2026-12-20, Anders: a green marsh is tougher than
            // either one alone; before, the marsh drawn on top took the green's place and made it quicker)
            var marsh = new float[n];
            foreach (var a in areas)
            {
                if (a.rule.role == TerrainRole.Ground && SymbolRules.KindOf(a.obj.symbol) == TerrainKind.Marsh)
                {
                    byte marshKind = GroundKind.Of(a.obj.symbol);
                    FillArea(g, a.obj.parts, ox, oy, scale, (idx) =>
                    {
                        g.kind[idx] = marshKind;
                        marsh[idx] = marsh[idx] > 0f ? Math.Min(marsh[idx], a.rule.speed) : a.rule.speed;
                    });
                    continue;
                }
                bool isBuilding = a.rule.role == TerrainRole.Blocked && SymbolRules.IsBuilding(a.obj.symbol);
                bool isHard = a.rule.role == TerrainRole.Blocked && (isBuilding || SymbolRules.IsOutOfBounds(a.obj.symbol));
                bool setsSpeed = a.rule.role == TerrainRole.Ground || a.rule.role == TerrainRole.Blocked;
                bool isPurple = a.rule.role == TerrainRole.Blocked && SymbolRules.IsPurpleOutOfBounds(a.obj.symbol);
                byte kind = GroundKind.Of(a.obj.symbol);
                FillArea(g, a.obj.parts, ox, oy, scale, (idx) =>
                {
                    // Plain forest (white) drawn over something else takes its place; a pattern without a meaning does not
                    if (setsSpeed || kind != GroundKind.Forest) g.kind[idx] = kind;
                    if (!setsSpeed) return;
                    g.speed[idx] = a.rule.speed;
                    if (hard != null) hard[idx] = isHard;
                    if (building != null) building[idx] = isBuilding;
                    if (purple != null) purple[idx] = isPurple;
                });
            }

            // The marsh as a share of white forest's speed, times the ground: never quicker than the marsh alone
            float forestSpeed = Math.Max(0.05f, (map.terrain ?? TerrainSpeeds.Default).ForestSpeed());
            for (int i = 0; i < n; i++)
            {
                if (marsh[i] <= 0f || g.speed[i] <= 0f) continue;
                g.speed[i] = Math.Max(0.05f, Math.Min(marsh[i], g.speed[i] * marsh[i] / forestSpeed));
            }

            // 1b. Stony ground: slower than the ground it lies on
            foreach (MapObject o in map.objects)
            {
                if (o.kind != SymbolKind.Area) continue;
                TerrainRule rule = SymbolRules.For(o.symbol, sprint, map.terrain);
                if (rule.role != TerrainRole.SlowArea) continue;
                FillArea(g, o.parts, ox, oy, scale, (idx) =>
                {
                    if (g.speed[idx] > 0f) g.speed[idx] = Math.Max(0.05f, g.speed[idx] * rule.speed);
                });
            }
        }

        // The speed of the ground itself (no walls, no paths) in cells of any size, a hundredth a step, 0 = closed: the world
        // layer keeps it, so the 3D run is exactly as quick on every kind of ground as the 2D race (2026-12-30, Anders'
        // rule: always the same speed). A big map is taken a strip at a time, to save memory.
        public static byte[] GroundSpeeds(MapFile map, bool sprint, int cols, int rows, double ox, double oy, double scale)
        {
            var all = new byte[rows * cols];
            int strip = Math.Max(64, 4000000 / Math.Max(1, cols));
            for (int r0 = 0; r0 < rows; r0 += strip)
            {
                var g = new MapGrid2 { cols = cols, rows = Math.Min(strip, rows - r0) };
                int n = g.rows * cols;
                g.speed = new float[n];
                g.kind = new byte[n];
                for (int i = 0; i < n; i++) g.speed[i] = 1f;
                Areas(map, sprint, g, ox, oy + r0 / scale, scale, null, null, null);
                for (int i = 0; i < n; i++)
                    all[r0 * cols + i] = g.speed[i] <= 0.01f ? (byte)0 : (byte)Math.Max(1, Math.Min(255, (int)Math.Round(g.speed[i] * 100f)));
            }
            return all;
        }

        // The colour of a symbol that is highest up in the drawing order (smallest index)
        public static int TopColor(MapSymbol s)
        {
            int best = int.MaxValue;
            void Take(int c) { if (c >= 0 && c < best) best = c; }
            void FromSymbol(MapSymbol x)
            {
                if (x == null) return;
                if (x.area != null)
                {
                    Take(x.area.fillColor);
                    Take(x.area.hatchColor);
                    if (x.area.pattern != null) foreach (SymbolElement e in x.area.pattern) Take(e.color);
                }
                if (x.parts != null) foreach (MapSymbol p in x.parts) if (p.kind == SymbolKind.Area) FromSymbol(p);
            }
            FromSymbol(s);
            if (best == int.MaxValue) best = s.mainColor >= 0 ? s.mainColor : 1000;
            return best;
        }

        static void ForLines(MapFile map, bool sprint, TerrainRole role, MapGrid2 g, double ox, double oy, double scale,
                             Action<int, TerrainRule> visit)
        {
            foreach (MapObject o in map.objects)
            {
                if (o.kind != SymbolKind.Line && o.kind != SymbolKind.Area) continue;
                TerrainRule rule = SymbolRules.For(o.symbol, sprint, map.terrain);
                if (o.kind == SymbolKind.Area)
                {
                    // An area's outline can be a blocking line (lake shore drawn as part of a combined symbol)
                    continue;
                }
                if (rule.role != role) continue;
                // Lines wider than a cell (streets on sprint maps) cover several cells across
                double halfCells = role == TerrainRole.Path || role == TerrainRole.Stairs
                    ? LineWidthMm(o.symbol) * scale / 2 : 0;
                int offsets = (int)Math.Floor(halfCells / 0.5);
                foreach (double[] p in o.parts)
                {
                    for (int i = 0; i + 3 < p.Length; i += 2)
                    {
                        double x0 = (p[i] - ox) * scale, y0 = (p[i + 1] - oy) * scale;
                        double x1 = (p[i + 2] - ox) * scale, y1 = (p[i + 3] - oy) * scale;
                        Supercover(x0, y0, x1, y1, g.cols, g.rows, (c, r) => visit(r * g.cols + c, rule));
                        if (offsets == 0) continue;
                        double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
                        if (len < 1e-9) continue;
                        double nx = -(y1 - y0) / len, ny = (x1 - x0) / len;
                        for (int k = 1; k <= offsets; k++)
                        {
                            double d = Math.Min(k * 0.5, halfCells);
                            for (int side = -1; side <= 1; side += 2)
                            {
                                Supercover(x0 + nx * d * side, y0 + ny * d * side, x1 + nx * d * side, y1 + ny * d * side,
                                    g.cols, g.rows, (c, r) => visit(r * g.cols + c, rule));
                            }
                        }
                    }
                }
            }
        }

        // Where two segments cross, if they do
        static bool Cross(double[] a, double[] b, out double x, out double y)
        {
            x = y = 0;
            double rx = a[2] - a[0], ry = a[3] - a[1], sx = b[2] - b[0], sy = b[3] - b[1];
            double den = rx * sy - ry * sx;
            if (Math.Abs(den) < 1e-12) return false;
            double qx = b[0] - a[0], qy = b[1] - a[1];
            double t = (qx * sy - qy * sx) / den, u = (qx * ry - qy * rx) / den;
            if (t < 0 || t > 1 || u < 0 || u > 1) return false;
            x = a[0] + t * rx;
            y = a[1] + t * ry;
            return true;
        }

        // How wide a line symbol is drawn on paper, mm
        internal static double LineWidthMm(MapSymbol s)
        {
            LineStyle l = s.line;
            if (l == null && s.parts != null) foreach (MapSymbol p in s.parts) if (p.line != null) { l = p.line; break; }
            if (l == null) return 0;
            double w = l.width;
            if (l.doubleWidth > 0) w = Math.Max(w, l.doubleWidth + l.leftWidth + l.rightWidth);
            return w;
        }

        // Closes the cells outside the map. A cell is outside when it is under a white mask area (an area symbol of
        // 600 and up filled with white, drawn over the terrain), or when it can be reached from the edge of the grid
        // without coming within reach of anything drawn on the map (50 m on forest maps, 20 m on sprint maps).
        public static int MarkOutside(MapFile map, MapGrid2 g, double ox, double oy, double scale, bool sprint)
        {
            int rows = g.rows, cols = g.cols, n = rows * cols;
            var covered = new bool[n];
            var outside = new bool[n];
            double step = 0.5 / scale;   // half a cell, in paper mm
            foreach (MapObject o in map.objects)
            {
                MapSymbol s = o.symbol;
                if (s == null) continue;
                // A club badge or logo is often drawn with map symbols ("Blå för klubbmärke" 302.1): it is not ground
                if (IsDecoration(s))
                {
                    if (o.kind == SymbolKind.Area) FillCells(o.parts, ox, oy, scale, cols, rows, (r, c) => outside[r * cols + c] = true);
                    continue;
                }
                if (o.kind == SymbolKind.Area && s.major >= 600 && IsWhiteFill(map, s))
                {
                    FillCells(o.parts, ox, oy, scale, cols, rows, (r, c) => outside[r * cols + c] = true);
                    continue;
                }
                if (!MapExtent.IsTerrain(s)) continue;
                foreach (double[] p in o.parts)
                {
                    int count = p.Length / 2;
                    for (int i = 0; i < count; i++)
                    {
                        double x0 = p[2 * i], y0 = p[2 * i + 1];
                        Mark(covered, (x0 - ox) * scale, (y0 - oy) * scale, cols, rows);
                        if (i + 1 >= count) continue;
                        double x1 = p[2 * i + 2], y1 = p[2 * i + 3];
                        int steps = (int)Math.Ceiling(MapGeometry.Dist(x0, y0, x1, y1) / step);
                        for (int k = 1; k < steps; k++)
                        {
                            double t = k / (double)steps;
                            Mark(covered, (x0 + (x1 - x0) * t - ox) * scale, (y0 + (y1 - y0) * t - oy) * scale, cols, rows);
                        }
                    }
                }
                if (o.kind == SymbolKind.Area)
                {
                    FillCells(o.parts, ox, oy, scale, cols, rows, (r, c) => covered[r * cols + c] = true);
                }
            }

            int reach = Math.Max(1, (int)Math.Round((sprint ? 20.0 : 50.0) / g.cellSize));
            // Logos, the legend and the like out in the white margin: small groups of drawn things set apart from the map
            CloseMarginGroups(covered, outside, rows, cols, reach);
            bool[] far = FarFromDrawn(covered, rows, cols, reach);
            // Back towards the drawn map by the same distance, so the edge of the map is the edge of what is drawn
            int[] fromFar = Distance(far, rows, cols, reach + 2);
            int closed = 0;
            for (int i = 0; i < n; i++)
            {
                bool isOutside = outside[i] || (fromFar[i] <= reach + 1 && !covered[i]);
                if (!isOutside) continue;
                g.outside[i] = true;
                g.speed[i] = 0f;
                closed++;
            }
            return closed;
        }

        // Symbols for what is printed round the map, not the terrain, going by their names. Mappers often draw a club
        // badge with copies of map symbols ("Blå för klubbmärke", "Röd för klubbmärke"), so the number does not tell.
        static readonly string[] DecorationWords =
        {
            "klubbmärke", "klubbmarke", "klubbemblem", "logo", "logga", "emblem", "sponsor", "reklam",
            "teckenförklaring", "teckenforklaring", "legend", "kartfakta", "copyright"
        };

        public static bool IsDecoration(MapSymbol s)
        {
            if (s == null || string.IsNullOrEmpty(s.name)) return false;
            string name = s.name.ToLowerInvariant();
            foreach (string word in DecorationWords)
                if (name.Contains(word)) return true;
            return false;
        }

        // Closes every part of the open ground that is cut off from the main part of the map and is much smaller than
        // it (under 3 %), moving like the runners do (8 ways, no cutting a corner between two closed cells, not over a
        // line or edge StepWalls blocked). Nobody can
        // run there from the rest of the map, so a start or control there could never be reached anyway.
        public static int CloseIslands(MapGrid2 g, out int closedCells)
        {
            closedCells = 0;
            int rows = g.rows, cols = g.cols, n = rows * cols;
            var label = new int[n];
            var sizes = new List<int> { 0 };
            var stack = new Stack<int>();
            for (int start = 0; start < n; start++)
            {
                if (label[start] != 0 || g.speed[start] <= 0.01f) continue;
                int id = sizes.Count, size = 0;
                label[start] = id;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int idx = stack.Pop();
                    size++;
                    int r = idx / cols, c = idx % cols;
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            if (dr == 0 && dc == 0) continue;
                            int rr = r + dr, cc = c + dc;
                            if (rr < 0 || cc < 0 || rr >= rows || cc >= cols) continue;
                            int j = rr * cols + cc;
                            if (label[j] != 0 || g.speed[j] <= 0.01f) continue;
                            if (dr != 0 && dc != 0 && (g.speed[r * cols + cc] <= 0.01f || g.speed[rr * cols + c] <= 0.01f)) continue;
                            if (g.steps != null && (g.steps[idx] & (1 << StepWalls.Direction(dc, dr))) != 0) continue;
                            label[j] = id;
                            stack.Push(j);
                        }
                }
                sizes.Add(size);
            }
            int largest = 0;
            for (int i = 1; i < sizes.Count; i++) largest = Math.Max(largest, sizes[i]);
            int keepFrom = (int)Math.Ceiling(largest * 0.03);
            var close = new bool[sizes.Count];
            int islands = 0;
            for (int i = 1; i < sizes.Count; i++)
            {
                if (sizes[i] >= keepFrom) continue;
                close[i] = true;
                islands++;
            }
            if (islands == 0) return 0;
            for (int i = 0; i < n; i++)
            {
                if (label[i] == 0 || !close[label[i]]) continue;
                g.speed[i] = 0f;
                closedCells++;
            }
            return islands;
        }

        // Cells that can be reached from the edge of the grid without coming within reach of anything drawn
        static bool[] FarFromDrawn(bool[] covered, int rows, int cols, int reach)
        {
            int n = rows * cols;
            int[] near = Distance(covered, rows, cols, reach + 1);
            var far = new bool[n];
            var queue = new Queue<int>();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    if (r != 0 && c != 0 && r != rows - 1 && c != cols - 1) continue;
                    int idx = r * cols + c;
                    if (near[idx] > reach && !far[idx]) { far[idx] = true; queue.Enqueue(idx); }
                }
            while (queue.Count > 0)
            {
                int idx = queue.Dequeue();
                int r = idx / cols, c = idx % cols;
                for (int d = 0; d < 4; d++)
                {
                    int rr = r + (d == 0 ? 1 : d == 1 ? -1 : 0), cc = c + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (rr < 0 || cc < 0 || rr >= rows || cc >= cols) continue;
                    int j = rr * cols + cc;
                    if (far[j] || near[j] <= reach) continue;
                    far[j] = true;
                    queue.Enqueue(j);
                }
            }
            return far;
        }

        // A club badge, a sponsor's logo or the legend printed in the white margin is drawn, so the white paper round
        // it would count as ground. The drawn cells are put in groups (things within a quarter of the reach of each
        // other, 10 m on a forest map, belong together); a group much smaller than the map itself (under 5 % of the biggest) that lies out in the
        // white margin, next to paper that is far from the map, is taken off the map: its cells are closed and it no
        // longer counts as drawn. A lone stone in a big white forest is not touched, since it is not near the margin.
        // Returns how many groups were taken off.
        static int CloseMarginGroups(bool[] covered, bool[] outside, int rows, int cols, int reach)
        {
            int n = rows * cols;
            int link = Math.Max(1, reach / 4);
            int[] toDrawn = Distance(covered, rows, cols, link + 1);
            var group = new int[n];
            var drawnCount = new List<int> { 0 };
            var stack = new Stack<int>();
            for (int start = 0; start < n; start++)
            {
                if (group[start] != 0 || toDrawn[start] > link) continue;
                int id = drawnCount.Count, count = 0;
                group[start] = id;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int idx = stack.Pop();
                    if (covered[idx]) count++;
                    int r = idx / cols, c = idx % cols;
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            int rr = r + dr, cc = c + dc;
                            if (rr < 0 || cc < 0 || rr >= rows || cc >= cols) continue;
                            int j = rr * cols + cc;
                            if (group[j] != 0 || toDrawn[j] > link) continue;
                            group[j] = id;
                            stack.Push(j);
                        }
                }
                drawnCount.Add(count);
            }
            int groups = drawnCount.Count - 1;
            if (groups < 2) return 0;
            int biggest = 0;
            for (int i = 1; i <= groups; i++) biggest = Math.Max(biggest, drawnCount[i]);
            int smallBelow = Math.Max(1, (int)(biggest * 0.05));
            var small = new bool[groups + 1];
            bool any = false;
            for (int i = 1; i <= groups; i++)
            {
                small[i] = drawnCount[i] < smallBelow;
                any |= small[i];
            }
            if (!any) return 0;

            // The white margin as it would be without the small groups
            var mapOnly = new bool[n];
            for (int i = 0; i < n; i++) mapOnly[i] = covered[i] && !small[group[i]];
            bool[] far = FarFromDrawn(mapOnly, rows, cols, reach);
            int[] toFar = Distance(far, rows, cols, reach + 3);
            var inMargin = new bool[groups + 1];
            for (int i = 0; i < n; i++)
            {
                if (covered[i] && small[group[i]] && toFar[i] <= reach + 2) inMargin[group[i]] = true;
            }
            int taken = 0;
            for (int i = 1; i <= groups; i++) if (inMargin[i]) taken++;
            if (taken == 0) return 0;
            for (int i = 0; i < n; i++)
            {
                if (!covered[i] || !inMargin[group[i]]) continue;
                covered[i] = false;
                outside[i] = true;
            }
            return taken;
        }

        static void Mark(bool[] cells, double cx, double cy, int cols, int rows)
        {
            int c = (int)Math.Floor(cx), r = (int)Math.Floor(cy);
            if (c >= 0 && r >= 0 && c < cols && r < rows) cells[r * cols + c] = true;
        }

        static bool IsWhiteFill(MapFile map, MapSymbol s)
        {
            if (s.area == null || s.area.fillColor < 0 || s.area.fillColor >= map.colors.Count) return false;
            MapColor color = map.colors[s.area.fillColor];
            return color.r >= 245 && color.g >= 245 && color.b >= 245;
        }

        // Steps (8 directions) from each cell to the nearest marked cell, counted up to limit
        static int[] Distance(bool[] marked, int rows, int cols, int limit)
        {
            int n = rows * cols;
            var dist = new int[n];
            var queue = new Queue<int>();
            for (int i = 0; i < n; i++)
            {
                if (marked[i]) { dist[i] = 0; queue.Enqueue(i); }
                else dist[i] = limit;
            }
            while (queue.Count > 0)
            {
                int idx = queue.Dequeue();
                int d0 = dist[idx];
                if (d0 + 1 >= limit) continue;
                int r = idx / cols, c = idx % cols;
                for (int dr = -1; dr <= 1; dr++)
                    for (int dc = -1; dc <= 1; dc++)
                    {
                        int rr = r + dr, cc = c + dc;
                        if (rr < 0 || cc < 0 || rr >= rows || cc >= cols) continue;
                        int j = rr * cols + cc;
                        if (dist[j] > d0 + 1) { dist[j] = d0 + 1; queue.Enqueue(j); }
                    }
            }
            return dist;
        }

        // The cells of a line drawn one cell per step along its longer direction (like Bresenham): neighbouring cells of
        // the chain can touch only at a corner
        public static void ThinLine(double x0, double y0, double x1, double y1, int cols, int rows, Action<int, int> visit)
        {
            double dx = x1 - x0, dy = y1 - y0;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) * 2));
            int lastX = int.MinValue, lastY = int.MinValue;
            for (int k = 0; k <= steps; k++)
            {
                double t = k / (double)steps;
                int cx = (int)Math.Floor(x0 + dx * t), cy = (int)Math.Floor(y0 + dy * t);
                if (cx == lastX && cy == lastY) continue;
                lastX = cx; lastY = cy;
                if (cx >= 0 && cy >= 0 && cx < cols && cy < rows) visit(cx, cy);
            }
        }

        // Every cell a straight line passes through, in order (Amanatides & Woo)
        public static void Supercover(double x0, double y0, double x1, double y1, int cols, int rows, Action<int, int> visit)
        {
            int cx = (int)Math.Floor(x0), cy = (int)Math.Floor(y0);
            int ex = (int)Math.Floor(x1), ey = (int)Math.Floor(y1);
            double dx = x1 - x0, dy = y1 - y0;
            int stepX = dx > 0 ? 1 : -1, stepY = dy > 0 ? 1 : -1;
            double tMaxX = dx != 0 ? ((stepX > 0 ? cx + 1 - x0 : x0 - cx) / Math.Abs(dx)) : double.MaxValue;
            double tMaxY = dy != 0 ? ((stepY > 0 ? cy + 1 - y0 : y0 - cy) / Math.Abs(dy)) : double.MaxValue;
            double tDeltaX = dx != 0 ? 1 / Math.Abs(dx) : double.MaxValue;
            double tDeltaY = dy != 0 ? 1 / Math.Abs(dy) : double.MaxValue;
            int guard = Math.Abs(ex - cx) + Math.Abs(ey - cy) + 2;
            for (int k = 0; k < guard; k++)
            {
                if (cx >= 0 && cy >= 0 && cx < cols && cy < rows) visit(cx, cy);
                if (cx == ex && cy == ey) break;
                if (tMaxX < tMaxY) { tMaxX += tDeltaX; cx += stepX; }
                else { tMaxY += tDeltaY; cy += stepY; }
            }
        }

        // Calls fill(index) for every cell whose centre is inside the area (even-odd over all rings)
        public static void FillArea(MapGrid2 g, List<double[]> rings, double ox, double oy, double scale, Action<int> fill)
        {
            FillCells(rings, ox, oy, scale, g.cols, g.rows, (r, c) => fill(r * g.cols + c));
        }

        public static void FillCells(List<double[]> rings, double ox, double oy, double scale, int cols, int rows, Action<int, int> fill)
        {
            double minY = double.MaxValue, maxY = double.MinValue;
            foreach (double[] p in rings)
                for (int i = 1; i < p.Length; i += 2) { minY = Math.Min(minY, p[i]); maxY = Math.Max(maxY, p[i]); }
            int r0 = Math.Max(0, (int)Math.Floor((minY - oy) * scale - 0.5));
            int r1 = Math.Min(rows - 1, (int)Math.Ceiling((maxY - oy) * scale));
            var xs = new List<double>();
            for (int r = r0; r <= r1; r++)
            {
                double y = oy + (r + 0.5) / scale;   // cell centre on paper
                xs.Clear();
                foreach (double[] p in rings)
                {
                    int n = p.Length / 2;
                    for (int i = 0, j = n - 1; i < n; j = i++)
                    {
                        double yi = p[2 * i + 1], yj = p[2 * j + 1];
                        if ((yi > y) != (yj > y))
                        {
                            xs.Add(p[2 * i] + (p[2 * j] - p[2 * i]) * (y - yi) / (yj - yi));
                        }
                    }
                }
                if (xs.Count < 2) continue;
                xs.Sort();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    // Cells whose centre (c + 0.5) lies between the two crossings
                    int c0 = Math.Max(0, (int)Math.Ceiling((xs[k] - ox) * scale - 0.5));
                    int c1 = Math.Min(cols - 1, (int)Math.Floor((xs[k + 1] - ox) * scale - 0.5));
                    for (int c = c0; c <= c1; c++) fill(r, c);
                }
            }
        }
    }
}
