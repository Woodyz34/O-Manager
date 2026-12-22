using System;
using System.Collections.Generic;

// The lines and edges nobody can cross, as lines instead of closed cells (2026-12-02, Anders: "rita och springa där
// man ska kunna rita, mellan två murar och sånt").
//
// Before, every impassable line (a wall, a high fence, a hedge, an impassable cliff) closed the 2 m cells it ran
// through, and a house or a garden closed every cell whose middle it covered. Two walls 1.5 m apart, a stair between
// walls or a strip between a house and a fence then often had no open cell left, so the line could not be drawn
// through and the runner could not run there. Passes with smaller cells opened some of them again, never all.
//
// Now the grid keeps only what the ground is (the speed of each cell), and here:
//  1. the impassable lines are taken as they are drawn (their middle line), with an opening where stairs, a bridge or
//     a tunnel, a crossing point or (on forest maps) a path goes through them;
//  2. the edges of the ground nobody can run on (houses, gardens and other out-of-bounds areas, lakes ...) are taken
//     as lines too, except where there is runnable ground on both sides (a street drawn over the olive green, a canopy);
//  3. a cell whose middle is in a house, a garden or a lake but which has runnable ground in it (the strip beside a
//     house, a narrow passage) is opened, and the runner stands in that runnable part of it (an offset from the middle);
//  4. every step from a cell to one of its 8 neighbours that crosses one of these lines is marked as blocked. The
//     runners (AStarPathfinder), the drawn line (ManualPathDrawer) and the other searches check these marks.
// Plain C#, safe on a background thread.
namespace MapImport
{
    public static class StepWalls
    {
        // Steps in the order AStarPathfinder uses: N, NE, E, SE, S, SW, W, NW (y up = north = the next row)
        public static readonly int[] DirX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        public static readonly int[] DirY = { 1, 1, 0, -1, -1, -1, 0, 1 };

        public static int Direction(int dx, int dy)
        {
            if (dx == 0) return dy > 0 ? 0 : 4;
            if (dx > 0) return dy > 0 ? 1 : dy == 0 ? 2 : 3;
            return dy < 0 ? 5 : dy == 0 ? 6 : 7;
        }

        // The small cells (a quarter of a cell each way) that tell where the runnable ground is, made a square of the
        // map at a time, so a big map needs little memory
        const int Fine = 4;
        // A piece of a cell smaller than this many small cells (a quarter of a square metre each on a sprint map) gets no
        // runner spot of its own
        const int MinPieceCells = 2;

        // A cell a wall cuts into pieces, with a runner spot for each piece other than the cell's own (main)
        public class PieceCell
        {
            public int cell;            // r * cols + c
            public ulong mask;          // 4 bits per small cell (row by row from the south-west): its piece, 0 = a wall or closed
            public byte main;           // the piece the cell's own runner spot is in
            public PieceSpot[] spots;
            public List<(int cell, int spot)>[] linkTo;   // per spot: the spots a step goes to (spot -1 = that cell's own)
        }

        public class PieceSpot
        {
            public byte piece;
            public float x, y;          // offset from the cell's middle, in cells
            public float speed;
            public bool dropped;
        }
        const int Tile = 300;
        const int TileMargin = 4;
        // How far a runner spot keeps from a wall, in cells (half a metre on a sprint map)
        const double Clearance = 0.25;

        public static void Apply(MapFile map, MapExtent extent, bool sprint, MapGrid2 g, Action<string> log)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double mpm = map.MetersPerMm;
            double scale = mpm / g.cellSize;   // paper mm -> cells
            double ox = extent.minX, oy = extent.minY;
            int rows = g.rows, cols = g.cols, n = rows * cols;
            double metre = 1.0 / g.cellSize;   // one metre, in cells

            // ---- 1. Impassable lines, with openings ----
            var lineSegs = new List<double[]>();
            var crossers = new List<(double[] seg, double half, double[] stairs)>();   // stairs: the ends of the stairs' line, else null
            var lineEnds = new List<double[]>();                                       // per wall segment, the ends of its whole line
            var discs = new List<double[]>();   // x, y, radius (cells): an opening
            foreach (MapObject o in map.objects)
            {
                if (o.symbol == null) continue;
                TerrainRule rule = SymbolRules.For(o.symbol, sprint, map.terrain);
                if (o.kind == SymbolKind.Point)
                {
                    if (rule.role != TerrainRole.Crossing || o.parts.Count == 0 || o.parts[0].Length < 2) continue;
                    discs.Add(new[] { (o.parts[0][0] - ox) * scale, (o.parts[0][1] - oy) * scale, Math.Max(2.5 * metre, 0.75) });
                    continue;
                }
                if (o.kind != SymbolKind.Line) continue;
                bool blocking = rule.role == TerrainRole.BlockingLine;
                // Stairs go through the wall, cliff or fence they cross on every map (ISOM 2017-2, 532); bridges and
                // tunnels too; on forest maps a path through a fence has a gate, even if it is not drawn
                bool crosses = rule.role == TerrainRole.Stairs || rule.role == TerrainRole.Bridge || (!sprint && rule.role == TerrainRole.Path);
                if (!blocking && !crosses) continue;
                double half = crosses ? GridBuilder.LineWidthMm(o.symbol) * scale / 2 : 0;
                foreach (double[] p in o.parts)
                {
                    if (p.Length < 4) continue;
                    double[] ends = { (p[0] - ox) * scale, (p[1] - oy) * scale, (p[p.Length - 2] - ox) * scale, (p[p.Length - 1] - oy) * scale };
                    for (int i = 0; i + 3 < p.Length; i += 2)
                    {
                        double[] seg = { (p[i] - ox) * scale, (p[i + 1] - oy) * scale, (p[i + 2] - ox) * scale, (p[i + 3] - oy) * scale };
                        if (blocking) { lineSegs.Add(seg); lineEnds.Add(ends); }
                        else crossers.Add((seg, half, rule.role == TerrainRole.Stairs ? ends : null));
                    }
                }
            }
            if (crossers.Count > 0 && lineSegs.Count > 0)
            {
                var byCell = new SegmentGrid(rows, cols, lineSegs);
                var seen = new HashSet<int>();
                foreach (var (seg, half, stairs) in crossers)
                {
                    seen.Clear();
                    double r = Math.Max(half + 0.3 * metre, 0.75);
                    GridBuilder.Supercover(seg[0], seg[1], seg[2], seg[3], cols, rows, (c, rr) =>
                    {
                        foreach (int k in byCell.At(c, rr))
                        {
                            if (!seen.Add(k)) continue;
                            if (!Cross(seg, lineSegs[k], out double x, out double y)) continue;
                            // A corner where the stairs' line only touches the wall, at the end of both: nothing goes
                            // through there (2026-12-22, Anders on ML test: routes ran through the wall beside the stairs)
                            if (stairs != null && AtEnd(stairs, x, y, CornerMeters * metre) && AtEnd(lineEnds[k], x, y, CornerMeters * metre)) continue;
                            discs.Add(new[] { x, y, r });
                        }
                    });
                }
            }
            var walls = new List<double[]>();
            int openings = CutOpenings(lineSegs, discs, rows, cols, walls);
            int lineWalls = walls.Count;

            // ---- 2. Edges of ground nobody can run on ----
            var edges = new List<double[]>();
            // Only on sprint maps (2026-12-03, Anders' second test): on a forest map's 10 m cells a 6 m road between two
            // gardens is narrower than a cell, its runner spots could not keep off the garden edges, and the road was
            // cut at junctions. Forest maps keep houses, gardens and lakes as closed cells (a cell a road crosses gets its
            // runner spot on the road), and only the
            // impassable lines (fences, walls, cliffs) are lines.
            foreach (MapObject o in sprint ? map.objects : new List<MapObject>())
            {
                if (o.kind != SymbolKind.Area || o.symbol == null) continue;
                TerrainRule rule = SymbolRules.For(o.symbol, sprint, map.terrain);
                bool closes = rule.role == TerrainRole.Blocked || (rule.role == TerrainRole.Ground && rule.speed <= 0.01f);
                if (!closes) continue;
                foreach (double[] p in o.parts)
                {
                    int count = p.Length / 2;
                    for (int i = 0; i < count; i++)
                    {
                        int j = (i + 1) % count;
                        if (j == 0 && p[0] == p[2 * i] && p[1] == p[2 * i + 1]) continue;   // the ring is closed already
                        double[] seg = { (p[2 * i] - ox) * scale, (p[2 * i + 1] - oy) * scale, (p[2 * j] - ox) * scale, (p[2 * j + 1] - oy) * scale };
                        if (seg[0] == seg[2] && seg[1] == seg[3]) continue;
                        // Only edges that come near the grid
                        if (Math.Max(seg[0], seg[2]) < -1 || Math.Min(seg[0], seg[2]) > cols + 1 ||
                            Math.Max(seg[1], seg[3]) < -1 || Math.Min(seg[1], seg[3]) > rows + 1) continue;
                        edges.Add(seg);
                    }
                }
            }
            // Along each edge a point every eighth of a cell; a point is part of the wall unless the ground is
            // runnable on both sides of it
            const double Spacing = 1.0 / (2 * Fine);
            const double Side = 0.75 / Fine;
            var edgeClosed = new bool[edges.Count][];
            var edgesInTile = new Dictionary<int, List<int>>();
            int tilesAcross = (cols + Tile - 1) / Tile;
            for (int k = 0; k < edges.Count; k++)
            {
                double[] e = edges[k];
                double len = Math.Sqrt((e[2] - e[0]) * (e[2] - e[0]) + (e[3] - e[1]) * (e[3] - e[1]));
                int samples = Math.Max(1, (int)Math.Ceiling(len / Spacing));
                edgeClosed[k] = new bool[samples + 1];
                for (int s = 0; s <= samples; s++) edgeClosed[k][s] = true;
                int tc0 = Math.Max(0, (int)Math.Floor(Math.Min(e[0], e[2]) / Tile)), tc1 = Math.Min(tilesAcross - 1, (int)Math.Floor(Math.Max(e[0], e[2]) / Tile));
                int tr0 = Math.Max(0, (int)Math.Floor(Math.Min(e[1], e[3]) / Tile)), tr1 = (int)Math.Floor(Math.Max(e[1], e[3]) / Tile);
                for (int tr = tr0; tr <= tr1; tr++)
                    for (int tc = tc0; tc <= tc1; tc++)
                    {
                        int key = tr * tilesAcross + tc;
                        if (!edgesInTile.TryGetValue(key, out List<int> list)) edgesInTile[key] = list = new List<int>();
                        list.Add(k);
                    }
            }

            // ---- 3. The small cells, a square of the map at a time ----
            // Every wall a step could cross while the runner spots are chosen: the impassable lines and all edges of
            // ground nobody can run on (where both sides are closed, no spot is near anyway)
            var allWalls = new List<double[]>(walls);
            allWalls.AddRange(edges);
            var allGrid = new SegmentGrid(rows, cols, allWalls);
            g.offsets = new Dictionary<int, (float x, float y)>();
            var pieceCells = new List<PieceCell>();
            int opened = 0, moved = 0;
            var linesInTile = new Dictionary<int, List<int>>();
            for (int k = 0; k < lineWalls; k++)
            {
                double[] e = walls[k];
                // The squares the line comes within the margin of
                double m = TileMargin + 1;
                int tc0 = Math.Max(0, (int)Math.Floor((Math.Min(e[0], e[2]) - m) / Tile)), tc1 = Math.Min(tilesAcross - 1, (int)Math.Floor((Math.Max(e[0], e[2]) + m) / Tile));
                int tr0 = Math.Max(0, (int)Math.Floor((Math.Min(e[1], e[3]) - m) / Tile)), tr1 = (int)Math.Floor((Math.Max(e[1], e[3]) + m) / Tile);
                for (int tr = tr0; tr <= tr1; tr++)
                    for (int tc = tc0; tc <= tc1; tc++)
                    {
                        int key = tr * tilesAcross + tc;
                        if (!linesInTile.TryGetValue(key, out List<int> list)) linesInTile[key] = list = new List<int>();
                        list.Add(k);
                    }
            }
            for (int r0 = 0; r0 < rows; r0 += Tile)
                for (int c0 = 0; c0 < cols; c0 += Tile)
                {
                    int r1 = Math.Min(rows, r0 + Tile), c1 = Math.Min(cols, c0 + Tile);
                    int mr0 = Math.Max(0, r0 - TileMargin), mc0 = Math.Max(0, c0 - TileMargin);
                    int mr1 = Math.Min(rows, r1 + TileMargin), mc1 = Math.Min(cols, c1 + TileMargin);
                    var part = new MapExtent
                    {
                        minX = extent.minX + mc0 * g.cellSize / mpm, maxX = extent.minX + mc1 * g.cellSize / mpm,
                        minY = extent.minY + mr0 * g.cellSize / mpm, maxY = extent.minY + mr1 * g.cellSize / mpm
                    };
                    MapGrid2 fine = GridBuilder.BuildSpeed(map, part, sprint, g.cellSize / Fine, null, false);
                    int fr = fine.rows, fc = fine.cols;

                    // Runnable at (x, y) (cells of g): a small cell with a speed, not outside the map
                    bool Open(double x, double y)
                    {
                        int c = (int)Math.Floor(x), r = (int)Math.Floor(y);
                        if (c < 0 || r < 0 || c >= cols || r >= rows || g.outside[r * cols + c]) return false;
                        int fx = (int)Math.Floor((x - mc0) * Fine), fy = (int)Math.Floor((y - mr0) * Fine);
                        return fx >= 0 && fy >= 0 && fx < fc && fy < fr && fine.speed[fy * fc + fx] > 0f;
                    }

                    // The impassable lines on the small cells (a thin chain of them), so the pieces of a cell a wall
                    // cuts apart are told apart
                    var wallMask = new bool[fr * fc];
                    if (linesInTile.TryGetValue((r0 / Tile) * tilesAcross + c0 / Tile, out List<int> tileLines))
                        foreach (int k in tileLines)
                        {
                            double[] w = walls[k];
                            GridBuilder.Supercover((w[0] - mc0) * Fine, (w[1] - mr0) * Fine, (w[2] - mc0) * Fine, (w[3] - mr0) * Fine, fc, fr,
                                (x, y) => wallMask[y * fc + x] = true);
                        }

                    // The pieces of every cell in the square (and its margin): its free small cells, joined side by side
                    int bw = mc1 - mc0, bh = mr1 - mr0;
                    var pieceOf = new sbyte[bw * bh * Fine * Fine];   // per small cell of the cell: piece number, -1 not free
                    var pieceCount = new byte[bw * bh];
                    var stack = new int[Fine * Fine];
                    for (int br = 0; br < bh; br++)
                        for (int bc = 0; bc < bw; bc++)
                        {
                            int cellAt = br * bw + bc, baseAt = cellAt * Fine * Fine;
                            bool outsideCell = g.outside[(br + mr0) * cols + bc + mc0];
                            for (int q = 0; q < Fine * Fine; q++)
                            {
                                int fy = br * Fine + q / Fine, fx = bc * Fine + q % Fine;
                                bool free = !outsideCell && fy < fr && fx < fc && fine.speed[fy * fc + fx] > 0f && !wallMask[fy * fc + fx];
                                pieceOf[baseAt + q] = (sbyte)(free ? 0 : -1);
                            }
                            byte pieces = 0;
                            for (int q = 0; q < Fine * Fine; q++)
                            {
                                if (pieceOf[baseAt + q] != 0) continue;
                                pieces++;
                                int top = 0;
                                stack[top++] = q;
                                pieceOf[baseAt + q] = (sbyte)pieces;
                                while (top > 0)
                                {
                                    int at = stack[--top];
                                    int qy = at / Fine, qx = at % Fine;
                                    for (int d = 0; d < 4; d++)
                                    {
                                        int ny = qy + (d == 0 ? 1 : d == 1 ? -1 : 0), nx = qx + (d == 2 ? 1 : d == 3 ? -1 : 0);
                                        if (ny < 0 || nx < 0 || ny >= Fine || nx >= Fine) continue;
                                        int nq = ny * Fine + nx;
                                        if (pieceOf[baseAt + nq] != 0) continue;
                                        pieceOf[baseAt + nq] = (sbyte)pieces;
                                        stack[top++] = nq;
                                    }
                                }
                            }
                            pieceCount[cellAt] = pieces;
                        }

                    // Where the runner stands in each cell of the square (and its margin). First in the piece nearest
                    // the cell's middle; then, where a wall cuts a cell in two or more pieces, in the piece that joins
                    // up most of the ground round the cell that is not joined up without it: a passage between two
                    // walls, the gap between the corner of a house and the end of a fence, a stair between walls. A
                    // runner spot is joined to a neighbour's when the straight step between the two crosses no wall.
                    int blockCells = bw * bh;
                    var score = new int[Fine * Fine + 1];
                    var spotQ = new int[blockCells];      // the small cell the runner stands on, -1: the middle, -2: no spot
                    var chosenPiece = new int[blockCells];
                    for (int cellAt = 0; cellAt < blockCells; cellAt++)
                    {
                        int br = cellAt / bw, bc = cellAt % bw, idx = (br + mr0) * cols + bc + mc0;
                        int pieces = pieceCount[cellAt], baseAt = cellAt * Fine * Fine;
                        if (pieces == 0) { spotQ[cellAt] = g.speed[idx] > 0.01f && !g.outside[idx] ? -1 : -2; continue; }
                        int nearest = NearestToMiddle(pieceOf, baseAt, out double nearestD);
                        int chosen = pieceOf[baseAt + nearest];
                        if (pieces >= 2)
                        {
                            for (int k = 1; k <= pieces; k++) score[k] = 0;
                            // Each neighbour cell beside it that touches only one of the pieces: a neighbour that is all
                            // one piece already has its runner spot on that ground (that piece is not needed here),
                            // a neighbour cut by a wall too has only this piece as its way on (a passage going on)
                            for (int d = 0; d < 4; d++)
                            {
                                int nbr = br + (d == 0 ? 1 : d == 1 ? -1 : 0), nbc = bc + (d == 2 ? 1 : d == 3 ? -1 : 0);
                                if (nbr < 0 || nbc < 0 || nbr >= bh || nbc >= bw) continue;
                                int theirPieces = pieceCount[nbr * bw + nbc];
                                if (theirPieces == 0) continue;
                                int nBase = (nbr * bw + nbc) * Fine * Fine;
                                int touched = 0;   // the one piece of this cell the neighbour touches (-1: more than one)
                                for (int k = 0; k < Fine; k++)
                                {
                                    // The small cell on this side of the border and the one across it
                                    int mine, theirs;
                                    if (d == 0) { mine = (Fine - 1) * Fine + k; theirs = k; }
                                    else if (d == 1) { mine = k; theirs = (Fine - 1) * Fine + k; }
                                    else if (d == 2) { mine = k * Fine + Fine - 1; theirs = k * Fine; }
                                    else { mine = k * Fine; theirs = k * Fine + Fine - 1; }
                                    int pm = pieceOf[baseAt + mine];
                                    if (pm <= 0 || pieceOf[nBase + theirs] <= 0) continue;
                                    touched = touched == 0 || touched == pm ? pm : -1;
                                }
                                if (touched > 0) score[touched] += theirPieces == 1 ? -1 : 1;
                            }
                            int best = chosen;
                            for (int k = 1; k <= pieces; k++) if (score[k] > score[best]) best = k;
                            chosen = best;
                        }
                        chosenPiece[cellAt] = chosen;
                        // (a cell whose middle is right on a wall, such as the edge of a road between two gardens on a
                        // forest map, has its spot moved off it: a step to or from a spot on a wall is always blocked)
                        int cc = bc + mc0, cr = br + mr0;
                        bool middleFree = nearestD < 0.5 / (Fine * Fine) + 1e-9 && chosen == pieceOf[baseAt + nearest] &&
                                          WallDistance(cc + 0.5, cr + 0.5, allGrid, allWalls) >= Clearance;
                        spotQ[cellAt] = middleFree && g.speed[idx] > 0f ? -1
                            : SpotIn(pieceOf, baseAt, chosen, q => WallDistance(cc + (q % Fine + 0.5) / Fine, cr + (q / Fine + 0.5) / Fine, allGrid, allWalls) >= Clearance);
                    }
                    double SpotX(int cellAt) => spotQ[cellAt] < 0 ? 0.5 : (spotQ[cellAt] % Fine + 0.5) / Fine;
                    double SpotY(int cellAt) => spotQ[cellAt] < 0 ? 0.5 : (spotQ[cellAt] / Fine + 0.5) / Fine;
                    // Whether the step from a spot in cell (bc, br) (x, y within it) to the spot of the neighbour
                    // (nbc, nbr) is free of walls
                    var stepSeg = new double[4];
                    bool FreeStep(int bc, int br, double x, double y, int nbc, int nbr)
                    {
                        int nAt = nbr * bw + nbc;
                        if (spotQ[nAt] == -2) return false;
                        stepSeg[0] = bc + mc0 + x; stepSeg[1] = br + mr0 + y;
                        stepSeg[2] = nbc + mc0 + SpotX(nAt); stepSeg[3] = nbr + mr0 + SpotY(nAt);
                        int c = bc + mc0, r = br + mr0, nc = nbc + mc0, nr = nbr + mr0;
                        return !HitsAny(stepSeg, allGrid, allWalls, c, r) && !HitsAny(stepSeg, allGrid, allWalls, nc, nr) &&
                               (c == nc || r == nr || (!HitsAny(stepSeg, allGrid, allWalls, nc, r) && !HitsAny(stepSeg, allGrid, allWalls, c, nr)));
                    }
                    var ringPart = new int[8];
                    var joined = new bool[8];
                    for (int r = r0; r < r1; r++)
                        for (int c = c0; c < c1; c++)
                        {
                            int br = r - mr0, bc = c - mc0, cellAt = br * bw + bc;
                            if (pieceCount[cellAt] < 2 || br == 0 || bc == 0 || br == bh - 1 || bc == bw - 1) continue;
                            // The ground round the cell: its eight neighbours, joined by the steps between them
                            for (int d = 0; d < 8; d++) ringPart[d] = spotQ[(br + DirY[d]) * bw + bc + DirX[d]] == -2 ? -1 : d;
                            for (bool changed = true; changed;)
                            {
                                changed = false;
                                for (int d = 0; d < 8; d++)
                                {
                                    if (ringPart[d] < 0) continue;
                                    foreach (int e in new[] { (d + 1) % 8, (d + 2) % 8 })
                                    {
                                        if (ringPart[e] < 0 || ringPart[e] == ringPart[d]) continue;
                                        // two apart round the ring, only N-E, E-S, S-W, W-N are neighbours (diagonally)
                                        if (e == (d + 2) % 8 && d % 2 == 1) continue;
                                        // (and a diagonal step needs the cell beside it open, as the searches: past a
                                        // garden corner the road round it is not joined up that way, 2026-12-03 Ängaryd
                                        // Forest, where a road cell beside a fence took its spot beyond the fence)
                                        int side = (d + 1) % 8;
                                        if (e == (d + 2) % 8 && spotQ[(br + DirY[side]) * bw + bc + DirX[side]] == -2) continue;
                                        int ac = bc + DirX[d], ar = br + DirY[d], ec = bc + DirX[e], er = br + DirY[e];
                                        int aAt = ar * bw + ac;
                                        if (!FreeStep(ac, ar, SpotX(aAt), SpotY(aAt), ec, er)) continue;
                                        int from = Math.Max(ringPart[d], ringPart[e]), to = Math.Min(ringPart[d], ringPart[e]);
                                        for (int f = 0; f < 8; f++) if (ringPart[f] == from) ringPart[f] = to;
                                        changed = true;
                                    }
                                }
                            }
                            int baseAt = cellAt * Fine * Fine;
                            int best = chosenPiece[cellAt], bestParts = -1, bestQ = spotQ[cellAt];
                            for (int k = 1; k <= pieceCount[cellAt]; k++)
                            {
                                int q = SpotIn(pieceOf, baseAt, k, qq => WallDistance(c + (qq % Fine + 0.5) / Fine, r + (qq / Fine + 0.5) / Fine, allGrid, allWalls) >= Clearance);
                                double x = (q % Fine + 0.5) / Fine, y = (q / Fine + 0.5) / Fine;
                                int parts = 0;
                                for (int d = 0; d < 8; d++) joined[d] = false;
                                for (int d = 0; d < 8; d++)
                                {
                                    if (ringPart[d] < 0) continue;
                                    // A diagonal step needs the cells beside it open (as the searches)
                                    if (DirX[d] != 0 && DirY[d] != 0 &&
                                        (spotQ[br * bw + bc + DirX[d]] == -2 || spotQ[(br + DirY[d]) * bw + bc] == -2)) continue;
                                    if (!FreeStep(bc, br, x, y, bc + DirX[d], br + DirY[d])) continue;
                                    if (!joined[ringPart[d]]) { joined[ringPart[d]] = true; parts++; }
                                }
                                // Another piece only when it joins up more (the first choice already finds passages)
                                if (parts > bestParts || (k == chosenPiece[cellAt] && parts == bestParts)) { best = k; bestParts = parts; bestQ = q; }
                            }
                            if (best == chosenPiece[cellAt]) continue;
                            chosenPiece[cellAt] = best;
                            spotQ[cellAt] = bestQ;
                        }
                    for (int r = r0; r < r1; r++)
                        for (int c = c0; c < c1; c++)
                        {
                            int idx = r * cols + c;
                            if (g.outside[idx]) continue;
                            int br = r - mr0, bc = c - mc0, cellAt = br * bw + bc;
                            int spot = spotQ[cellAt];
                            if (spot < 0) continue;   // the runner stands in the middle (or the cell stays as it is)
                            int fyS = br * Fine + spot / Fine, fxS = bc * Fine + spot % Fine;
                            if (g.speed[idx] <= 0f) opened++;
                            g.speed[idx] = fine.speed[fyS * fc + fxS];
                            g.kind[idx] = fine.kind[fyS * fc + fxS];
                            g.offsets[idx] = ((float)((spot % Fine + 0.5) / Fine - 0.5), (float)((spot / Fine + 0.5) / Fine - 0.5));
                            moved++;
                        }

                    // The other pieces of the cells a wall cuts (2026-12-10, Anders on ML test: "det måste vara ännu
                    // mindre remsor ... att man ska kunna få springa igenom och rita igenom"): each gets a runner spot
                    // of its own, so a strip between two walls that is narrower than a cell is ground a runner can
                    // be on, even where the cell's own spot is on the other side of a wall. Joined up below (step 5).
                    for (int r = r0; r < r1; r++)
                        for (int c = c0; c < c1; c++)
                        {
                            int idx = r * cols + c;
                            int br = r - mr0, bc = c - mc0, cellAt = br * bw + bc;
                            int pieces = pieceCount[cellAt];
                            if (g.outside[idx] || pieces < 2 || pieces > 15 || spotQ[cellAt] == -2) continue;
                            int baseAt = cellAt * Fine * Fine;
                            var pc = new PieceCell { cell = idx, main = (byte)chosenPiece[cellAt] };
                            for (int q = 0; q < Fine * Fine; q++)
                                if (pieceOf[baseAt + q] > 0) pc.mask |= (ulong)pieceOf[baseAt + q] << (4 * q);
                            var extras = new List<PieceSpot>();
                            for (int k = 1; k <= pieces; k++)
                            {
                                if (k == chosenPiece[cellAt]) continue;
                                int size = 0;
                                for (int q = 0; q < Fine * Fine; q++) if (pieceOf[baseAt + q] == k) size++;
                                if (size < MinPieceCells) continue;
                                int q2 = SpotIn(pieceOf, baseAt, k, qq => WallDistance(c + (qq % Fine + 0.5) / Fine, r + (qq / Fine + 0.5) / Fine, allGrid, allWalls) >= Clearance);
                                if (q2 < 0) continue;
                                int fyS = br * Fine + q2 / Fine, fxS = bc * Fine + q2 % Fine;
                                float sp = fine.speed[fyS * fc + fxS];
                                if (sp <= 0.01f) continue;
                                extras.Add(new PieceSpot { piece = (byte)k, x = (float)((q2 % Fine + 0.5) / Fine - 0.5), y = (float)((q2 / Fine + 0.5) / Fine - 0.5), speed = sp });
                            }
                            if (extras.Count == 0) continue;
                            pc.spots = extras.ToArray();
                            pieceCells.Add(pc);
                        }

                    // The edges in this square: where the ground is runnable on both sides, no wall
                    int tileKey = (r0 / Tile) * tilesAcross + c0 / Tile;
                    if (!edgesInTile.TryGetValue(tileKey, out List<int> inTile)) continue;
                    foreach (int k in inTile)
                    {
                        double[] e = edges[k];
                        bool[] closed = edgeClosed[k];
                        int samples = closed.Length - 1;
                        double ex = e[2] - e[0], ey = e[3] - e[1];
                        double len = Math.Sqrt(ex * ex + ey * ey);
                        double nx = -ey / len * Side, ny = ex / len * Side;
                        for (int s = 0; s <= samples; s++)
                        {
                            double t = (double)s / samples;
                            double x = e[0] + ex * t, y = e[1] + ey * t;
                            if (x < c0 || x >= c1 || y < r0 || y >= r1) continue;
                            if (Open(x + nx, y + ny) && Open(x - nx, y - ny)) closed[s] = false;
                        }
                    }
                }

            int edgeWalls = 0;
            for (int k = 0; k < edges.Count; k++)
            {
                double[] e = edges[k];
                bool[] closed = edgeClosed[k];
                int samples = closed.Length - 1;
                int s = 0;
                while (s <= samples)
                {
                    if (!closed[s]) { s++; continue; }
                    int from = s;
                    while (s <= samples && closed[s]) s++;
                    double t0 = Math.Max(0, (from - 0.5) / samples), t1 = Math.Min(1, (s - 0.5) / samples);
                    if (from == 0) t0 = 0;
                    if (s > samples) t1 = 1;
                    walls.Add(new[] { e[0] + (e[2] - e[0]) * t0, e[1] + (e[3] - e[1]) * t0, e[0] + (e[2] - e[0]) * t1, e[1] + (e[3] - e[1]) * t1 });
                    edgeWalls++;
                }
            }

            // ---- 4. Steps that cross a wall ----
            var wallGrid = new SegmentGrid(rows, cols, walls);
            var steps = new byte[n];
            int blockedSteps = 0;
            double NodeX(int c, int r) => g.offsets.TryGetValue(r * cols + c, out var o) ? c + 0.5 + o.x : c + 0.5;
            double NodeY(int c, int r) => g.offsets.TryGetValue(r * cols + c, out var o) ? r + 0.5 + o.y : r + 0.5;
            int[] forward = { 0, 1, 2, 7 };   // N, NE, E, NW: each step once, from the cell further south / west
            var seg2 = new double[4];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int a = r * cols + c;
                    if (g.speed[a] <= 0.01f) continue;
                    foreach (int d in forward)
                    {
                        int bc = c + DirX[d], br = r + DirY[d];
                        if (bc < 0 || br < 0 || bc >= cols || br >= rows) continue;
                        int b = br * cols + bc;
                        if (g.speed[b] <= 0.01f) continue;
                        bool diagonal = DirX[d] != 0 && DirY[d] != 0;
                        if (!wallGrid.Any(c, r) && !wallGrid.Any(bc, br) && (!diagonal || (!wallGrid.Any(bc, r) && !wallGrid.Any(c, br))))
                            continue;
                        seg2[0] = NodeX(c, r); seg2[1] = NodeY(c, r); seg2[2] = NodeX(bc, br); seg2[3] = NodeY(bc, br);
                        bool hit = HitsAny(seg2, wallGrid, walls, c, r) || HitsAny(seg2, wallGrid, walls, bc, br) ||
                                   (diagonal && (HitsAny(seg2, wallGrid, walls, bc, r) || HitsAny(seg2, wallGrid, walls, c, br)));
                        if (!hit) continue;
                        steps[a] |= (byte)(1 << d);
                        steps[b] |= (byte)(1 << ((d + 4) % 8));
                        blockedSteps++;
                    }
                }
            g.steps = steps;
            g.walls = walls;

            // ---- 5. The pieces' own spots joined to the spots round them ----
            // A step from a piece's spot to a spot in a cell beside it (the cell's own, or one of its pieces') is taken
            // when the straight line between them crosses no wall. A piece's spot joined to fewer than two others leads
            // nowhere a cell's own spot does not (a sliver behind a post): dropped.
            int extraLinks = 0, extraSpots = 0;
            if (pieceCells.Count > 0)
            {
                var byCell = new Dictionary<int, PieceCell>(pieceCells.Count);
                foreach (PieceCell pc in pieceCells) byCell[pc.cell] = pc;
                var seg3 = new double[4];
                var targets = new List<(int cell, int spot)>();
                foreach (PieceCell pc in pieceCells)
                {
                    int c = pc.cell % cols, r = pc.cell / cols;
                    for (int k = 0; k < pc.spots.Length; k++)
                    {
                        targets.Clear();
                        double ax = c + 0.5 + pc.spots[k].x, ay = r + 0.5 + pc.spots[k].y;
                        for (int d = 0; d < 8; d++)
                        {
                            int nc = c + DirX[d], nr = r + DirY[d];
                            if (nc < 0 || nr < 0 || nc >= cols || nr >= rows) continue;
                            int nIdx = nr * cols + nc;
                            bool diagonal = DirX[d] != 0 && DirY[d] != 0;
                            // the cell's own spot, then its pieces' spots
                            byCell.TryGetValue(nIdx, out PieceCell other);
                            int count = 1 + (other != null ? other.spots.Length : 0);
                            for (int j = 0; j < count; j++)
                            {
                                if (j == 0 && (g.speed[nIdx] <= 0.01f || g.outside[nIdx])) continue;
                                seg3[0] = ax; seg3[1] = ay;
                                seg3[2] = j == 0 ? NodeX(nc, nr) : nc + 0.5 + other.spots[j - 1].x;
                                seg3[3] = j == 0 ? NodeY(nc, nr) : nr + 0.5 + other.spots[j - 1].y;
                                bool hit = HitsAny(seg3, wallGrid, walls, c, r) || HitsAny(seg3, wallGrid, walls, nc, nr) ||
                                           (diagonal && (HitsAny(seg3, wallGrid, walls, nc, r) || HitsAny(seg3, wallGrid, walls, c, nr)));
                                if (!hit) targets.Add((nIdx, j - 1));
                            }
                        }
                        pc.linkTo = pc.linkTo ?? new List<(int cell, int spot)>[pc.spots.Length];
                        pc.linkTo[k] = new List<(int cell, int spot)>(targets);
                    }
                }
                // Drop the spots that lead nowhere new (and the links to them), until none is left to drop
                for (bool dropped = true; dropped;)
                {
                    dropped = false;
                    foreach (PieceCell pc in pieceCells)
                        for (int k = 0; k < pc.spots.Length; k++)
                        {
                            if (pc.spots[k].dropped) continue;
                            int live = 0;
                            foreach (var t in pc.linkTo[k])
                                if (t.spot < 0 || !byCell[t.cell].spots[t.spot].dropped) live++;
                            if (live >= 2) continue;
                            pc.spots[k].dropped = true;
                            dropped = true;
                        }
                }
                foreach (PieceCell pc in pieceCells)
                    for (int k = 0; k < pc.spots.Length; k++)
                    {
                        if (pc.spots[k].dropped) continue;
                        pc.linkTo[k].RemoveAll(t => t.spot >= 0 && byCell[t.cell].spots[t.spot].dropped);
                        extraSpots++;
                        extraLinks += pc.linkTo[k].Count;
                    }
                pieceCells.RemoveAll(pc => Array.TrueForAll(pc.spots, x => x.dropped));
            }
            g.pieceCells = pieceCells;
            log?.Invoke($"Walls as lines: {lineWalls} pieces of impassable lines ({openings} openings for stairs, bridges, gates), " +
                        $"{edgeWalls} pieces of edges, {opened} cells opened beside houses and edges, {moved} runner spots off a cell's middle, {blockedSteps} steps blocked, {extraSpots} more spots in cells cut into pieces ({extraLinks} steps), in {sw.ElapsedMilliseconds} ms");
        }

        // The free small cell of a cell nearest its middle
        static int NearestToMiddle(sbyte[] pieceOf, int baseAt, out double nearestD)
        {
            int nearest = -1;
            nearestD = double.MaxValue;
            for (int q = 0; q < Fine * Fine; q++)
            {
                if (pieceOf[baseAt + q] <= 0) continue;
                double dx = (q % Fine + 0.5) / Fine - 0.5, dy = (q / Fine + 0.5) / Fine - 0.5;
                double dd = dx * dx + dy * dy;
                if (dd < nearestD - 1e-9) { nearestD = dd; nearest = q; }
            }
            return nearest;
        }

        // Where in a piece of a cell the runner stands: the small cell of the piece nearest the piece's own middle
        static int SpotIn(sbyte[] pieceOf, int baseAt, int piece, Func<int, bool> clear = null)
        {
            // Away from the walls if the piece has room for that (a spot on a wall can't be stepped to or from)
            if (clear != null)
            {
                bool any = false;
                for (int q = 0; q < Fine * Fine && !any; q++) any = pieceOf[baseAt + q] == piece && clear(q);
                if (!any) clear = null;
            }
            double mx = 0, my = 0;
            int m = 0;
            for (int q = 0; q < Fine * Fine; q++)
                if (pieceOf[baseAt + q] == piece) { mx += q % Fine + 0.5; my += q / Fine + 0.5; m++; }
            mx /= m; my /= m;
            int spot = -1;
            double spotD = double.MaxValue;
            for (int q = 0; q < Fine * Fine; q++)
            {
                if (pieceOf[baseAt + q] != piece || (clear != null && !clear(q))) continue;
                double dx = q % Fine + 0.5 - mx, dy = q / Fine + 0.5 - my;
                if (dx * dx + dy * dy < spotD) { spotD = dx * dx + dy * dy; spot = q; }
            }
            return spot;
        }

        // How far (x, y) is from the nearest wall, in cells, looking no further than the cells round it
        static double WallDistance(double x, double y, SegmentGrid grid, List<double[]> walls)
        {
            double best = double.MaxValue;
            int c0 = (int)Math.Floor(x), r0 = (int)Math.Floor(y);
            for (int r = r0 - 1; r <= r0 + 1; r++)
                for (int c = c0 - 1; c <= c0 + 1; c++)
                    foreach (int k in grid.At(c, r))
                    {
                        double[] w = walls[k];
                        double dx = w[2] - w[0], dy = w[3] - w[1], len = dx * dx + dy * dy;
                        double t = len <= 0 ? 0 : Math.Max(0, Math.Min(1, ((x - w[0]) * dx + (y - w[1]) * dy) / len));
                        double ex = w[0] + t * dx - x, ey = w[1] + t * dy - y;
                        best = Math.Min(best, Math.Sqrt(ex * ex + ey * ey));
                    }
            return best;
        }

        static bool HitsAny(double[] s, SegmentGrid grid, List<double[]> walls, int c, int r)
        {
            foreach (int k in grid.At(c, r))
                if (Touches(s, walls[k])) return true;
            return false;
        }

        // Whether two segments cross or touch
        static bool Touches(double[] a, double[] b)
        {
            double d1 = Orient(b[0], b[1], b[2], b[3], a[0], a[1]);
            double d2 = Orient(b[0], b[1], b[2], b[3], a[2], a[3]);
            double d3 = Orient(a[0], a[1], a[2], a[3], b[0], b[1]);
            double d4 = Orient(a[0], a[1], a[2], a[3], b[2], b[3]);
            if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0))) return true;
            if (d1 == 0 && OnSegment(b, a[0], a[1])) return true;
            if (d2 == 0 && OnSegment(b, a[2], a[3])) return true;
            if (d3 == 0 && OnSegment(a, b[0], b[1])) return true;
            if (d4 == 0 && OnSegment(a, b[2], b[3])) return true;
            return false;
        }

        static double Orient(double ax, double ay, double bx, double by, double px, double py) => (bx - ax) * (py - ay) - (by - ay) * (px - ax);

        static bool OnSegment(double[] s, double x, double y) =>
            x >= Math.Min(s[0], s[2]) - 1e-12 && x <= Math.Max(s[0], s[2]) + 1e-12 && y >= Math.Min(s[1], s[3]) - 1e-12 && y <= Math.Max(s[1], s[3]) + 1e-12;

        // Stairs and a wall that meet this close to the end of both make a corner, not a way through
        public const float CornerMeters = 0.6f;

        static bool AtEnd(double[] ends, double x, double y, double within) =>
            (ends[0] - x) * (ends[0] - x) + (ends[1] - y) * (ends[1] - y) <= within * within
            || (ends[2] - x) * (ends[2] - x) + (ends[3] - y) * (ends[3] - y) <= within * within;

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

        // The pieces of the lines outside the openings (discs) go to walls; returns how many openings cut a line
        static int CutOpenings(List<double[]> segs, List<double[]> discs, int rows, int cols, List<double[]> walls)
        {
            // The openings, listed by the cells they cover
            var near = new Dictionary<int, List<int>>();
            for (int k = 0; k < discs.Count; k++)
            {
                double[] d = discs[k];
                int c0 = (int)Math.Floor(d[0] - d[2]), c1 = (int)Math.Floor(d[0] + d[2]);
                int r0 = (int)Math.Floor(d[1] - d[2]), r1 = (int)Math.Floor(d[1] + d[2]);
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        int key = r * (cols + 2) + c;   // cells just off the grid count too
                        if (!near.TryGetValue(key, out List<int> list)) near[key] = list = new List<int>();
                        list.Add(k);
                    }
            }
            var used = new HashSet<int>();
            var cut = new List<(double t0, double t1)>();
            var found = new HashSet<int>();
            foreach (double[] s in segs)
            {
                cut.Clear();
                found.Clear();
                if (near.Count > 0)
                {
                    // The cells along the segment (by hand: Supercover skips cells off the grid)
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(s[2] - s[0]), Math.Abs(s[3] - s[1])) * 2));
                    for (int i = 0; i <= steps; i++)
                    {
                        double t = (double)i / steps;
                        int c = (int)Math.Floor(s[0] + (s[2] - s[0]) * t), r = (int)Math.Floor(s[1] + (s[3] - s[1]) * t);
                        if (near.TryGetValue(r * (cols + 2) + c, out List<int> list)) foreach (int k in list) found.Add(k);
                    }
                }
                double dx = s[2] - s[0], dy = s[3] - s[1];
                double aa = dx * dx + dy * dy;
                foreach (int k in found)
                {
                    double[] d = discs[k];
                    if (aa < 1e-12) continue;
                    // |s0 + t*(dx,dy) - centre|^2 = r^2
                    double fx = s[0] - d[0], fy = s[1] - d[1];
                    double bb = 2 * (fx * dx + fy * dy), cc = fx * fx + fy * fy - d[2] * d[2];
                    double disc = bb * bb - 4 * aa * cc;
                    if (disc <= 0) continue;
                    double root = Math.Sqrt(disc);
                    double t0 = (-bb - root) / (2 * aa), t1 = (-bb + root) / (2 * aa);
                    if (t1 <= 0 || t0 >= 1) continue;
                    cut.Add((Math.Max(0, t0), Math.Min(1, t1)));
                    used.Add(k);
                }
                if (cut.Count == 0)
                {
                    walls.Add(s);
                    continue;
                }
                cut.Sort((a, b) => a.t0.CompareTo(b.t0));
                double at = 0;
                foreach (var (t0, t1) in cut)
                {
                    if (t0 > at) walls.Add(new[] { s[0] + dx * at, s[1] + dy * at, s[0] + dx * t0, s[1] + dy * t0 });
                    at = Math.Max(at, t1);
                }
                if (at < 1) walls.Add(new[] { s[0] + dx * at, s[1] + dy * at, s[2], s[3] });
            }
            return used.Count;
        }

        // Segments listed by the cells they pass through (one cell further on each side, so a segment along a cell's
        // edge is found from both cells), packed in arrays for quick looking up
        class SegmentGrid
        {
            readonly int rows, cols;
            readonly int[] start;   // cell -> first entry; start[cell + 1] -> end
            readonly int[] items;

            public SegmentGrid(int rows, int cols, List<double[]> segs)
            {
                this.rows = rows;
                this.cols = cols;
                int n = rows * cols;
                var count = new int[n + 1];
                var seen = new HashSet<int>();
                for (int k = 0; k < segs.Count; k++)
                {
                    seen.Clear();
                    foreach (int cell in Cells(segs[k])) if (seen.Add(cell)) count[cell]++;
                }
                start = new int[n + 1];
                for (int i = 0; i < n; i++) start[i + 1] = start[i] + count[i];
                items = new int[start[n]];
                var fill = new int[n];
                for (int k = 0; k < segs.Count; k++)
                {
                    seen.Clear();
                    foreach (int cell in Cells(segs[k]))
                        if (seen.Add(cell)) items[start[cell] + fill[cell]++] = k;
                }
            }

            // The cells a segment passes through, with a little room either way (a point on a cell's edge is in both)
            IEnumerable<int> Cells(double[] s)
            {
                const double Room = 1e-6;
                int c0 = (int)Math.Floor(Math.Min(s[0], s[2]) - Room), c1 = (int)Math.Floor(Math.Max(s[0], s[2]) + Room);
                int r0 = (int)Math.Floor(Math.Min(s[1], s[3]) - Room), r1 = (int)Math.Floor(Math.Max(s[1], s[3]) + Room);
                c0 = Math.Max(0, c0); r0 = Math.Max(0, r0); c1 = Math.Min(cols - 1, c1); r1 = Math.Min(rows - 1, r1);
                if (c1 - c0 <= 1 || r1 - r0 <= 1)
                {
                    // Short or along the grid: every cell of its box
                    for (int r = r0; r <= r1; r++)
                        for (int c = c0; c <= c1; c++) yield return r * cols + c;
                    yield break;
                }
                // Longer and slanted: the cells along it and their neighbours across
                var list = new List<int>();
                GridBuilder.Supercover(s[0], s[1], s[2], s[3], cols, rows, (c, r) =>
                {
                    for (int dr = -1; dr <= 1; dr++)
                        for (int dc = -1; dc <= 1; dc++)
                        {
                            int rr = r + dr, cc = c + dc;
                            if (rr >= 0 && cc >= 0 && rr < rows && cc < cols) list.Add(rr * cols + cc);
                        }
                });
                foreach (int cell in list) yield return cell;
            }

            public bool Any(int c, int r) => c >= 0 && r >= 0 && c < cols && r < rows && start[r * cols + c + 1] > start[r * cols + c];

            public IEnumerable<int> At(int c, int r)
            {
                if (c < 0 || r < 0 || c >= cols || r >= rows) yield break;
                int cell = r * cols + c;
                for (int i = start[cell]; i < start[cell + 1]; i++) yield return items[i];
            }
        }

        // ---- The file: appended to grid.bytes after the heights (older games read the grid and stop before it) ----

        public const int Magic = 0x50455453;   // "STEP"
        public const int Version = 1;

        public const int PiecesMagic = 0x43454950;   // "PIEC"

        // Node numbers: a cell's own spot is its index (r * cols + c); the pieces' spots follow, numbered from rows * cols
        // in the order written
        static void WritePieces(System.IO.BinaryWriter z, MapGrid2 g)
        {
            if (g.pieceCells == null || g.pieceCells.Count == 0) return;
            int n = g.rows * g.cols;
            var number = new Dictionary<(int, int), int>();
            int next = n;
            var cells = new List<PieceCell>(g.pieceCells);
            cells.Sort((a, b) => a.cell.CompareTo(b.cell));
            foreach (PieceCell pc in cells)
                for (int k = 0; k < pc.spots.Length; k++)
                    if (!pc.spots[k].dropped) number[(pc.cell, k)] = next++;
            z.Write(PiecesMagic);
            z.Write(1);
            z.Write(cells.Count);
            z.Write(next - n);
            foreach (PieceCell pc in cells)
            {
                z.Write(pc.cell);
                z.Write(pc.mask);
                z.Write(pc.main);
                int live = 0;
                foreach (PieceSpot ps in pc.spots) if (!ps.dropped) live++;
                z.Write((byte)live);
                for (int k = 0; k < pc.spots.Length; k++)
                {
                    PieceSpot ps = pc.spots[k];
                    if (ps.dropped) continue;
                    z.Write(ps.piece);
                    z.Write((sbyte)Math.Max(-127, Math.Min(127, Math.Round(ps.x * 254))));
                    z.Write((sbyte)Math.Max(-127, Math.Min(127, Math.Round(ps.y * 254))));
                    z.Write(ps.speed);
                    var links = pc.linkTo[k];
                    z.Write((byte)Math.Min(255, links.Count));
                    for (int j = 0; j < links.Count && j < 255; j++)
                        z.Write(links[j].spot < 0 ? links[j].cell : number[(links[j].cell, links[j].spot)]);
                }
            }
        }

        public static void Write(System.IO.BinaryWriter w, MapGrid2 g)
        {
            if (g.steps == null) return;
            w.Write(Magic);
            w.Write(Version);
            using (var ms = new System.IO.MemoryStream())
            {
                using (var zip = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
                using (var z = new System.IO.BinaryWriter(zip))
                {
                    z.Write(g.steps.Length);
                    z.Write(g.steps);
                    int count = g.offsets != null ? g.offsets.Count : 0;
                    z.Write(count);
                    if (count > 0)
                    {
                        var keys = new List<int>(g.offsets.Keys);
                        keys.Sort();
                        foreach (int idx in keys)
                        {
                            var o = g.offsets[idx];
                            z.Write(idx);
                            z.Write((sbyte)Math.Max(-127, Math.Min(127, Math.Round(o.x * 254))));
                            z.Write((sbyte)Math.Max(-127, Math.Min(127, Math.Round(o.y * 254))));
                        }
                    }
                    // The pieces' spots (2026-12-10), after the rest: a game made before reads what it knows and stops
                    WritePieces(z, g);
                }
                byte[] packed = ms.ToArray();
                w.Write(packed.Length);
                w.Write(packed);
            }
        }
    }
}
