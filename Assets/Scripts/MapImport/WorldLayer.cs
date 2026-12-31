using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

// What the terrain is made of, in enough detail to build a 3D world of a small part of the map (the view of a TV
// control, TV/TvWorldBuilder.cs). The walkability grid only knows how quick each 10 m cell is; this keeps, for
// every 2 m cell, what grows there (white forest, the greens, open land, marsh, bare rock ...), and the stones,
// knolls, cliffs, paths, streams, walls and power lines as the map file has them.
// Written by the map import as world.bytes in the map's package. Plain C#, safe on a background thread.
namespace MapImport
{
    public static class WorldCell
    {
        // The low four bits: what the ground is
        public const byte Forest = 0, Open = 1, RoughOpen = 2, OpenTrees = 3, RoughOpenTrees = 4, LightGreen = 5, Green = 6,
            DarkGreen = 7, Cultivated = 8, Water = 9, BareRock = 10, Sand = 11, Paved = 12, Building = 13, Plot = 14,
            Impassable = 15;   // impassable vegetation (ISSprOM 410, the Swedish 411): looks like dark green, nobody gets through
        public const byte BaseMask = 0x0F;
        // Things drawn on top of the ground
        public const byte Marsh = 0x10, Undergrowth = 0x20, Stony = 0x40, Boulders = 0x80;
    }

    public enum WorldPointKind : byte
    {
        None = 0, Boulder, LargeBoulder, BoulderCluster, BoulderField, StonyGround, Knoll, LongKnoll, Depression, Pit,
        RockyPit, Cairn, BigTree, Bush, Spring, Well, WaterHole, Tower, SmallTower, FodderRack, Feature, RootStock,
        // Since 2026-11-20 the X of a man-made feature (530, 531) apart from the brown landform X (115); Feature is what
        // older packages have for all three
        ManMade, Landform,
        // Since 2026-11-26 (RulesVersion 8; Anders on Fossum: two small buildings were missing in 3D): a building or a
        // ruin too small to draw as an area, which the map draws as a point (521 / 523 "Minimum")
        SmallBuilding, SmallRuin
    }

    public enum WorldLineKind : byte
    {
        None = 0, Cliff, SmallCliff, EarthBank, EarthWall, Gully, Stream, SmallStream, Ditch, NarrowMarsh,
        WideRoad, Road, Track, Footpath, SmallPath, FaintPath, Ride, Railway, PowerLine, MajorPowerLine,
        Wall, RuinedWall, HighWall, Fence, RuinedFence, HighFence, Log,
        // 2026-11-20: the same passability as the 2D grid (SymbolRules)
        Hedge,      // impassable vegetation drawn as a line (ISSprOM 410.1, 411)
        Barrier,    // any other line nobody may cross (out-of-bounds boundary, uncrossable water's edge, impassable pipeline)
        Stairs,     // a stairway: up or down, over the cliff or wall it crosses, slowly
        Bridge,     // a bridge or tunnel (512) and a crossing point (710): a way over or through
        // 2026-12-08 (RulesVersion 19; Anders in Bergen: a tram line built as a railway with ballast, its underpass
        // dug down beside a house): tram rails in the street (a map maker's own 509 "trikkeskinner", "tram", "spårväg")
        Tram
    }

    public struct WorldPoint
    {
        public WorldPointKind kind;
        public float e, n;          // metres, the game's map coordinates
        public float angle;         // degrees, counter-clockwise
    }

    public class WorldLine
    {
        public WorldLineKind kind;
        public float[] xy;          // e0, n0, e1, n1, ...
        public float minE, minN, maxE, maxN;
        // A cliff's or earth bank's tags as its symbol draws them (layers from version 4, 2026-11-28): +1 on the right of
        // the line as drawn, -1 on the left, 0 none or not known. The tags point down the slope.
        public sbyte tags;

        public void Bounds()
        {
            minE = minN = float.MaxValue;
            maxE = maxN = float.MinValue;
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                if (xy[i] < minE) minE = xy[i];
                if (xy[i] > maxE) maxE = xy[i];
                if (xy[i + 1] < minN) minN = xy[i + 1];
                if (xy[i + 1] > maxN) maxN = xy[i + 1];
            }
        }
    }

    // The outline of an area the 3D town needs exactly (2026-11-23, Anders: the gardens were the zigzag of the 2 m
    // cells; on the map they are straight): a garden (olive green, ISSprOM 520) or ground out of bounds (709, 714,
    // a map maker's own forbidden area). One ring per part of the area (holes too), in the game's map metres.
    // House (2026-11-26): a building's outline on a forest map, so the 3D world builds the house to its shape
    public enum WorldAreaKind : byte { None = 0, Garden = 1, OutOfBounds = 2, House = 3,
        // (RulesVersion 23, sprint maps) only to open what the 2 m cells close beside them (RunTerrain)
        Impassable = 4, Water = 5 }

    public class WorldArea
    {
        public WorldAreaKind kind;
        public bool hole;           // a hole in the area before it (a house standing in a garden)
        public float[] xy;          // e0, n0, e1, n1, ... closed (the last point joins the first)
        public float minE, minN, maxE, maxN;

        public void Bounds()
        {
            minE = minN = float.MaxValue;
            maxE = maxN = float.MinValue;
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                if (xy[i] < minE) minE = xy[i];
                if (xy[i] > maxE) maxE = xy[i];
                if (xy[i + 1] < minN) minN = xy[i + 1];
                if (xy[i + 1] > maxN) maxN = xy[i + 1];
            }
        }
    }

    public class WorldLayer
    {
        public const float CellSize = 2f;
        const int Magic = 0x444C574F;   // "OWLD"
        const int PlainMagic = 0x504C574F;   // "OWLP": the same, not deflated (Unpacked)
        // 2 (2026-11-20): built with the passability rules of the 2D grid (Impassable cells, Hedge, Barrier, Stairs, Bridge)
        // 3 (2026-11-23): the outlines of gardens and out-of-bounds areas (areas)
        // 4 (2026-11-28): which side a cliff's tags are on (WorldLine.tags), in the line kind's two top bits
        const int Version = 4;
        public int version = Version;
        const long MaxCells = 120000000;

        public float cell = CellSize;
        public int cols, rows;
        public double minE, minN;       // the lower left corner of cell (0, 0), in the game's map coordinates
        public byte[] cells;            // rows * cols, row 0 at the south
        // The 2D race's speed of the ground in each cell, in hundredths (GridBuilder.GroundSpeeds; 0 = closed), or null in
        // layers made before RulesVersion 31. Last in the file, where older versions of the game do not look.
        public byte[] ground;
        public List<WorldPoint> points = new List<WorldPoint>();
        public List<WorldLine> lines = new List<WorldLine>();
        public List<WorldArea> areas = new List<WorldArea>();   // empty in layers made before version 3
        // Not in world.bytes: a forest map's tunnel point symbols (e0, n0, e1, n1 ...), from the package's points.json
        // when the map is read (TvUnderpasses.ReadPoints)
        public float[] tunnelPoints;
        // Not in world.bytes: the map's edge as the player drew it at the import (e0, n0, e1, n1 ... in the game's map
        // metres, closed), or null when the whole file is the map (TvWorldData, from map.json). The 3D world's fog
        // thickens towards it (RunWorld.EdgeFog).
        public float[] edge;

        // Whether a place is open water (a lake, a pond, a wide river), for the run-yourself ground (RunContours); null
        // without a layer
        public static Func<double, double, bool> LakeTest(WorldLayer layer)
        {
            if (layer == null || layer.cells == null) return null;
            return (e, n) => (layer.At(e, n) & WorldCell.BaseMask) == WorldCell.Water;
        }

        // What is at a place; outside the layer it is plain forest
        public byte At(double e, double n)
        {
            int c = (int)Math.Floor((e - minE) / cell), r = (int)Math.Floor((n - minN) / cell);
            if (c < 0 || r < 0 || c >= cols || r >= rows) return WorldCell.Forest;
            return cells[r * cols + c];
        }

        // The 2D race's speed of the ground at a place; 0 where it is closed there or the layer does not say
        public float GroundSpeed(double e, double n)
        {
            if (ground == null) return 0f;
            int c = (int)Math.Floor((e - minE) / cell), r = (int)Math.Floor((n - minN) / cell);
            return c < 0 || r < 0 || c >= cols || r >= rows ? 0f : ground[r * cols + c] / 100f;
        }

        // The same by the cell's own numbers
        public byte Cell(int c, int r) => c < 0 || r < 0 || c >= cols || r >= rows ? WorldCell.Forest : cells[r * cols + c];

        // ---- Streams on forest maps ----

        const int WidestFord = 4;           // cells from the middle to the bank: about 15 m across
        const int LargestFord = 150;        // cells (600 m2)
        const float WidestGap = 15f;
        HashSet<int> fords;

        // Where a stream widens into a little pool, drawn as a water area between two pieces of the stream with no bank
        // line round it: waded like the stream, not a lake that stops the runner (2026-12-26, Anders on southern Illern
        // at 7276,1478: stuck in a stream that could be run through 10 m to either side)
        public bool Ford(double e, double n)
        {
            int c = (int)Math.Floor((e - minE) / cell), r = (int)Math.Floor((n - minN) / cell);
            if (c < 0 || r < 0 || c >= cols || r >= rows) return false;
            lock (points) if (fords == null) fords = FindFords();
            return fords.Contains(r * cols + c);
        }

        HashSet<int> FindFords()
        {
            var found = new HashSet<int>();
            var seen = new HashSet<int>();
            var banks = new List<WorldLine>();
            foreach (WorldLine l in lines) if (l.kind == WorldLineKind.Barrier) banks.Add(l);
            foreach (WorldLine l in lines)
            {
                if ((l.kind != WorldLineKind.Stream && l.kind != WorldLineKind.SmallStream) || l.xy.Length < 4) continue;
                for (int side = 0; side < 2; side++)
                {
                    int p = side == 0 ? 0 : l.xy.Length - 2;
                    int ec = (int)Math.Floor((l.xy[p] - minE) / cell), er = (int)Math.Floor((l.xy[p + 1] - minN) / cell);
                    for (int r = er - 2; r <= er + 2; r++)
                        for (int c = ec - 2; c <= ec + 2; c++)
                            if (IsOpenWater(c, r) && !seen.Contains(r * cols + c)) Pool(c, r, banks, seen, found);
                }
            }
            return found;
        }

        // Open water, not an uncrossable marsh
        bool IsOpenWater(int c, int r) => (Cell(c, r) & (WorldCell.BaseMask | WorldCell.Marsh)) == WorldCell.Water;

        // The whole pool round a cell: a ford when it is small, narrow and has no impassable bank
        void Pool(int c0, int r0, List<WorldLine> banks, HashSet<int> seen, HashSet<int> found)
        {
            var pool = new List<int> { r0 * cols + c0 };
            var own = new HashSet<int>(pool);
            bool small = true;
            for (int i = 0; i < pool.Count && small; i++)
            {
                int c = pool[i] % cols, r = pool[i] / cols;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                        if (IsOpenWater(c + x, r + y) && own.Add((r + y) * cols + c + x)) pool.Add((r + y) * cols + c + x);
                small = pool.Count <= LargestFord;
            }
            seen.UnionWith(own);
            if (!small) return;
            foreach (int k in pool)
            {
                int c = k % cols, r = k / cols;
                bool wide = true;
                for (int y = -WidestFord; y <= WidestFord && wide; y++)
                    for (int x = -WidestFord; x <= WidestFord && wide; x++)
                        if (x * x + y * y <= WidestFord * WidestFord && !IsOpenWater(c + x, r + y)) wide = false;
                if (wide) return;
                double e = minE + (c + 0.5) * cell, n = minN + (r + 0.5) * cell;
                foreach (WorldLine b in banks)
                {
                    if (e < b.minE - 4 || e > b.maxE + 4 || n < b.minN - 4 || n > b.maxN + 4) continue;
                    for (int i = 0; i + 3 < b.xy.Length; i += 2)
                        if (ToSegment(e, n, b.xy[i], b.xy[i + 1], b.xy[i + 2], b.xy[i + 3]) < 4) return;
                }
            }
            found.UnionWith(own);
        }

        static double ToSegment(double e, double n, double ae, double an, double be, double bn)
        {
            double ue = be - ae, un = bn - an, len = ue * ue + un * un;
            double t = len < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((e - ae) * ue + (n - an) * un) / len));
            double de = e - ae - ue * t, dn = n - an - un * t;
            return Math.Sqrt(de * de + dn * dn);
        }

        // Map makers often leave a stream out where a path crosses it. The two pieces are joined under the path, so the
        // water runs on and the path gets its footbridge (TvBridges.Forest) (2026-12-26, Anders on southern Illern)
        // Roads are left alone: there the stream goes through a culvert.
        public void JoinStreams()
        {
            var ends = new List<(WorldLine line, float e, float n, float de, float dn)>();
            var ways = new List<WorldLine>();
            foreach (WorldLine l in lines)
            {
                int last = l.xy.Length - 2;
                if (last < 2) continue;
                if (l.kind == WorldLineKind.Track || l.kind == WorldLineKind.Footpath || l.kind == WorldLineKind.SmallPath || l.kind == WorldLineKind.FaintPath || l.kind == WorldLineKind.Ride) ways.Add(l);
                if (l.kind != WorldLineKind.Stream && l.kind != WorldLineKind.SmallStream) continue;
                ends.Add((l, l.xy[0], l.xy[1], l.xy[0] - l.xy[2], l.xy[1] - l.xy[3]));
                ends.Add((l, l.xy[last], l.xy[last + 1], l.xy[last] - l.xy[last - 2], l.xy[last + 1] - l.xy[last - 1]));
            }
            ends.Sort((x, y) => x.e.CompareTo(y.e));
            var used = new bool[ends.Count];
            for (int i = 0; i < ends.Count; i++)
            {
                if (used[i]) continue;
                int best = -1;
                float bestGap = WidestGap;
                for (int j = i + 1; j < ends.Count && ends[j].e - ends[i].e <= WidestGap; j++)
                {
                    if (used[j] || ends[j].line == ends[i].line) continue;
                    float ge = ends[j].e - ends[i].e, gn = ends[j].n - ends[i].n, gap = (float)Math.Sqrt(ge * ge + gn * gn);
                    // (ends that meet, or nearly, are one stream already)
                    if (gap < 1f || gap >= bestGap) continue;
                    if (!Onward(ends[i].de, ends[i].dn, ge, gn) || !Onward(ends[j].de, ends[j].dn, -ge, -gn)) continue;
                    if (!Crossed(ways, ends[i].e, ends[i].n, ends[j].e, ends[j].n)) continue;
                    best = j;
                    bestGap = gap;
                }
                if (best < 0) continue;
                used[i] = used[best] = true;
                WorldLine from = ends[i].line, to = ends[best].line;
                if (from.kind != to.kind || from == to)
                {
                    var join = new WorldLine { kind = WorldLineKind.SmallStream, xy = new[] { ends[i].e, ends[i].n, ends[best].e, ends[best].n } };
                    join.Bounds();
                    lines.Add(join);
                    continue;
                }
                // One stream of the two, so the water has no break where they meet
                float[] first = Facing(from.xy, ends[i].e, ends[i].n, true), second = Facing(to.xy, ends[best].e, ends[best].n, false);
                var whole = new float[first.Length + second.Length];
                first.CopyTo(whole, 0);
                second.CopyTo(whole, first.Length);
                from.xy = whole;
                from.Bounds();
                lines.Remove(to);
                for (int k = 0; k < ends.Count; k++)
                    if (ends[k].line == to) ends[k] = (from, ends[k].e, ends[k].n, ends[k].de, ends[k].dn);
            }
        }

        // A line turned so that it ends (or starts) at one of its two ends
        static float[] Facing(float[] xy, float e, float n, bool last)
        {
            int p = last ? xy.Length - 2 : 0;
            if (xy[p] == e && xy[p + 1] == n) return xy;
            var turned = new float[xy.Length];
            for (int i = 0; i < xy.Length; i += 2)
            {
                turned[i] = xy[xy.Length - 2 - i];
                turned[i + 1] = xy[xy.Length - 1 - i];
            }
            return turned;
        }

        // Less than 60 degrees between two directions
        static bool Onward(float ae, float an, float be, float bn) =>
            ae * be + an * bn > 0.5 * Math.Sqrt((ae * ae + an * an) * (be * be + bn * bn));

        static bool Crossed(List<WorldLine> ways, float ae, float an, float be, float bn)
        {
            float Side(float pe, float pn, float qe, float qn, float e, float n) => (qe - pe) * (n - pn) - (qn - pn) * (e - pe);
            foreach (WorldLine w in ways)
            {
                if (w.maxE < Math.Min(ae, be) || w.minE > Math.Max(ae, be) || w.maxN < Math.Min(an, bn) || w.minN > Math.Max(an, bn)) continue;
                for (int i = 0; i + 3 < w.xy.Length; i += 2)
                {
                    float ce = w.xy[i], cn = w.xy[i + 1], de = w.xy[i + 2], dn = w.xy[i + 3];
                    if (Side(ae, an, be, bn, ce, cn) > 0 != Side(ae, an, be, bn, de, dn) > 0 && Side(ce, cn, de, dn, ae, an) > 0 != Side(ce, cn, de, dn, be, bn) > 0) return true;
                }
            }
            return false;
        }

        // ---- From a map file ----

        // extent: the part of the paper the map's grid covers (after the map edge); offE/offN: what the package adds
        // to the paper's metres to get the game's coordinates (MapPackageInfo.offsetEast/offsetNorth)
        // sprint: the map is a sprint map (impassable vegetation, hedges)
        public static WorldLayer Build(MapFile map, MapExtent extent, double offE, double offN, bool sprint = false)
        {
            double mpm = map.MetersPerMm;
            var w = new WorldLayer();
            double width = extent.Width * mpm, height = extent.Height * mpm;
            // A huge map gets bigger cells rather than no layer
            while (Math.Ceiling(width / w.cell) * Math.Ceiling(height / w.cell) > MaxCells) w.cell *= 2f;
            w.cols = Math.Max(1, (int)Math.Ceiling(width / w.cell));
            w.rows = Math.Max(1, (int)Math.Ceiling(height / w.cell));
            w.minE = extent.minX * mpm + offE;
            w.minN = extent.minY * mpm + offN;
            w.cells = new byte[w.rows * w.cols];

            // Areas, bottom colour first, the way they lie on the paper
            var areas = new List<(int prio, int order, MapObject obj, byte set, byte flag, bool clear)>();
            int order = 0;
            foreach (MapObject o in map.objects)
            {
                if (o.kind != SymbolKind.Area || o.symbol == null) continue;
                if (!AreaRule(o.symbol, sprint, out byte set, out byte flag, out bool clear)) continue;
                areas.Add((SymbolRules.IsPurpleOutOfBounds(o.symbol) ? -1 : GridBuilder.TopColor(o.symbol), order++, o, set, flag, clear));
                // Sprint maps too since RulesVersion 10 (2026-11-26, Anders: some town houses still had zigzag walls): a map
                // that draws its buildings as areas without separate outline lines (Bergen, Oslo) gave the 3D town only
                // the 2 m cells to go by, and a slanting wall became a staircase
                if (set == WorldCell.Building) w.KeepOutline(o, WorldAreaKind.House, mpm, offE, offN);
                if (set == WorldCell.Plot) w.KeepOutline(o, SymbolRules.Isom2017Major(o.symbol) == 520 ? WorldAreaKind.Garden : WorldAreaKind.OutOfBounds, mpm, offE, offN);
                // Sprint maps: impassable vegetation and water too, so in 3D their edge is where the map draws it, not
                // the 2 m cells' (2026-12-17, Anders: "omöjligt att springa igenom bara om det är omöjligt på kartan")
                if (sprint && set == WorldCell.Impassable) w.KeepOutline(o, WorldAreaKind.Impassable, mpm, offE, offN);
                if (sprint && set == WorldCell.Water) w.KeepOutline(o, WorldAreaKind.Water, mpm, offE, offN);
            }
            areas.Sort((a, b) => a.prio != b.prio ? b.prio.CompareTo(a.prio) : a.order.CompareTo(b.order));
            double scale = mpm / w.cell;
            byte[] cells = w.cells;
            int cols = w.cols;
            foreach (var a in areas)
            {
                byte set = a.set, flag = a.flag;
                bool clear = a.clear;
                GridBuilder.FillCells(a.obj.parts, extent.minX, extent.minY, scale, w.cols, w.rows, (r, c) =>
                {
                    int i = r * cols + c;
                    if (set != 255) cells[i] = (byte)((clear ? 0 : cells[i] & ~WorldCell.BaseMask) | set);
                    cells[i] |= flag;
                });
            }

            w.ground = GridBuilder.GroundSpeeds(map, sprint, w.cols, w.rows, extent.minX, extent.minY, scale);

            double[] edge = map.boundary != null && map.boundary.Length >= 6 ? map.boundary : null;
            foreach (MapObject o in map.objects)
            {
                if (o.symbol == null || o.parts.Count == 0) continue;
                if (o.kind == SymbolKind.Point)
                {
                    WorldPointKind kind = PointKind(o.symbol);
                    if (kind == WorldPointKind.None) continue;
                    double x = o.parts[0][0], y = o.parts[0][1];
                    if (x < extent.minX || y < extent.minY || x > extent.maxX || y > extent.maxY) continue;
                    if (edge != null && !MapBoundary.Inside(edge, x, y)) continue;
                    w.points.Add(new WorldPoint { kind = kind, e = (float)(x * mpm + offE), n = (float)(y * mpm + offN), angle = (float)o.angle });
                }
                else if (o.kind == SymbolKind.Line)
                {
                    WorldLineKind kind = LineKind(o.symbol, sprint);
                    if (kind == WorldLineKind.None) continue;
                    foreach (double[] part in o.parts)
                    {
                        List<double[]> pieces = edge != null ? MapBoundary.ClipLine(part, edge) : new List<double[]> { part };
                        foreach (double[] p in pieces)
                        {
                            if (p.Length < 4) continue;
                            var line = new WorldLine { kind = kind, xy = new float[p.Length], tags = TagSide(o.symbol, kind) };
                            for (int i = 0; i + 1 < p.Length; i += 2)
                            {
                                line.xy[i] = (float)(p[i] * mpm + offE);
                                line.xy[i + 1] = (float)(p[i + 1] * mpm + offN);
                            }
                            line.Bounds();
                            // Lines wholly outside the grid are no use
                            if (line.maxE < w.minE || line.maxN < w.minN || line.minE > w.minE + w.cols * w.cell || line.minN > w.minN + w.rows * w.cell) continue;
                            w.lines.Add(line);
                        }
                    }
                }
            }
            return w;
        }

        // An area's outline, every part a ring of its own, points closer than 0.3 m dropped
        void KeepOutline(MapObject o, WorldAreaKind kind, double mpm, double offE, double offN)
        {
            for (int part = 0; part < o.parts.Count; part++)
            {
                double[] p = o.parts[part];
                if (p == null || p.Length < 6) continue;
                var pts = new List<float>(p.Length);
                for (int i = 0; i + 1 < p.Length; i += 2)
                {
                    float e = (float)(p[i] * mpm + offE), n = (float)(p[i + 1] * mpm + offN);
                    int c = pts.Count;
                    if (c >= 2 && Math.Abs(pts[c - 2] - e) + Math.Abs(pts[c - 1] - n) < 0.3f) continue;
                    pts.Add(e);
                    pts.Add(n);
                }
                // Closed: the last point is not the first again
                int k = pts.Count;
                if (k >= 4 && Math.Abs(pts[0] - pts[k - 2]) + Math.Abs(pts[1] - pts[k - 1]) < 0.3f) pts.RemoveRange(k - 2, 2);
                if (pts.Count < 6) continue;
                var area = new WorldArea { kind = kind, hole = part > 0, xy = pts.ToArray() };
                area.Bounds();
                if (area.maxE < minE || area.maxN < minN || area.minE > minE + cols * cell || area.minN > minN + rows * cell) continue;
                areas.Add(area);
            }
        }

        // What an area symbol does to the cells under it. set = 255: the ground stays, only the flag is added.
        static bool AreaRule(MapSymbol s, bool sprint, out byte set, out byte flag, out bool clear)
        {
            set = 255;
            flag = 0;
            clear = false;
            if (SymbolRules.IsBuilding(s)) { set = WorldCell.Building; clear = true; return true; }
            if (GroundKind.Of(s) == GroundKind.Canopy) { set = WorldCell.Paved; clear = true; return true; }
            bool blocked = SymbolRules.For(s, sprint).role == TerrainRole.Blocked;
            switch (SymbolRules.Isom2017Major(s))
            {
                case 307: set = WorldCell.Water; flag = WorldCell.Marsh; clear = true; return true;   // uncrossable marsh
                case 410: case 411:
                    if (blocked) { set = WorldCell.Impassable; return true; }
                    break;
                case 709: case 714: set = WorldCell.Plot; clear = true; return true;               // out of bounds
            }
            switch (SymbolRules.Isom2017Major(s))
            {
                case 208: case 209: flag = WorldCell.Boulders; return true;
                case 210: case 211: case 212: flag = WorldCell.Stony; return true;
                case 213: set = WorldCell.Sand; clear = true; return true;
                case 214: set = WorldCell.BareRock; clear = true; return true;
                case 301: case 302: set = WorldCell.Water; clear = true; return true;
                case 307: case 308: case 310: flag = WorldCell.Marsh; return true;
                case 401: set = WorldCell.Open; return true;
                case 402: set = WorldCell.OpenTrees; return true;
                case 403: set = WorldCell.RoughOpen; return true;
                case 404: set = WorldCell.RoughOpenTrees; return true;
                case 405: set = WorldCell.Forest; return true;
                case 406: set = WorldCell.LightGreen; return true;
                case 407: case 409: flag = WorldCell.Undergrowth; return true;
                case 408: case 411: set = WorldCell.Green; return true;
                case 410: set = WorldCell.DarkGreen; return true;
                case 412: set = WorldCell.Cultivated; return true;
                case 413: case 414: set = WorldCell.OpenTrees; return true;
                case 501: case 522: set = WorldCell.Paved; clear = true; return true;
                case 520: set = WorldCell.Plot; clear = true; return true;
            }
            // A map maker's own symbol for ground nobody may enter (named so; e.g. 999): out of bounds like a garden
            if (blocked && SymbolRules.IsForbiddenArea(s)) { set = WorldCell.Plot; clear = true; return true; }
            return false;
        }

        static WorldPointKind PointKind(MapSymbol s)
        {
            string name = (s.name ?? "").ToLowerInvariant();
            if (name.Contains("rotvälta") || name.Contains("root stock") || name.Contains("rootstock")) return WorldPointKind.RootStock;
            int contourMajor = SymbolRules.Isom2017Major(s);
            // A knoll or a hollow too small to draw as a ring, drawn as a point of the contour symbols (2026-11-27: Nya
            // Slogebo has 101.2 "Höjd (minimimått)", 101.3 "Grop (minimimått)", 103.2 "Hjälpkurvehöjd", ...). The slope
            // ticks are points of the same symbols and are left alone.
            if (contourMajor >= 101 && contourMajor <= 103 && !(name.Contains("lutning") || name.Contains("streck") || name.Contains("slope") || name.Contains("tick")))
            {
                if (name.Contains("grop") || name.Contains("sänk") || name.Contains("depression") || name.Contains("hollow") || name.Contains("pit")) return WorldPointKind.Depression;
                if (name.Contains("höjd") || name.Contains("kulle") || name.Contains("knoll") || name.Contains("hill")) return WorldPointKind.Knoll;
            }
            switch (contourMajor)
            {
                case 109: return WorldPointKind.Knoll;
                case 110: return WorldPointKind.LongKnoll;
                case 111: return WorldPointKind.Depression;
                case 112: return WorldPointKind.Pit;
                case 203: return WorldPointKind.RockyPit;
                case 204: return WorldPointKind.Boulder;
                case 205: return WorldPointKind.LargeBoulder;
                case 207: return WorldPointKind.BoulderCluster;
                case 208: case 209: return WorldPointKind.BoulderField;
                case 210: case 211: case 212: return WorldPointKind.StonyGround;
                case 303: return WorldPointKind.WaterHole;
                case 311: return WorldPointKind.Well;
                case 312: return WorldPointKind.Spring;
                case 417: return WorldPointKind.BigTree;
                case 418: return WorldPointKind.Bush;
                case 524: return WorldPointKind.Tower;
                case 525: return WorldPointKind.SmallTower;
                case 526: return WorldPointKind.Cairn;
                case 527: return WorldPointKind.FodderRack;
                case 115: return WorldPointKind.Landform;
                case 530: case 531: return WorldPointKind.ManMade;
                case 521: return WorldPointKind.SmallBuilding;
                case 523: return WorldPointKind.SmallRuin;
            }
            return WorldPointKind.None;
        }

        // Which side of a cliff's or earth bank's line its symbol draws the tags (+1 right of the line as drawn, -1 left,
        // 0 none): the symbol's own elements along the line, x along it and y to its left (as MapPainter draws them).
        // 2026-11-28, Anders: always know which way a cliff faces from its tags.
        // A bridge or tunnel line (512) too (2026-12-03, Anders: "taggarna visar vilken riktning öppningen är"): ISSprOM
        // 2019's underpass or tunnel (512.2) is a line with triangles on one side, drawn across a covered passage's mouth,
        // the triangles out of the covered part (TvTown.MouthPairs). A plain pair of side lines has no triangles (0).
        static sbyte TagSide(MapSymbol s, WorldLineKind kind)
        {
            if (kind != WorldLineKind.Cliff && kind != WorldLineKind.SmallCliff && kind != WorldLineKind.EarthBank && kind != WorldLineKind.Bridge) return 0;
            double sum = 0;
            void Add(LineStyle l)
            {
                if (l == null || l.midElements == null) return;
                foreach (SymbolElement e in l.midElements)
                    if (e.y != null)
                        foreach (double y in e.y) sum += y;
            }
            Add(s.line);
            if (s.parts != null) foreach (MapSymbol part in s.parts) Add(part.line);
            return sum < -0.05 ? (sbyte)1 : sum > 0.05 ? (sbyte)-1 : (sbyte)0;
        }

        // A tram line among the railways (509), by its symbol's name (Bergen: 509.2 "Trikkeskinner")
        static bool IsTram(MapSymbol s, string name)
        {
            if (name.Contains("trikk") || name.Contains("tram") || name.Contains("spårväg") || name.Contains("sparvag")
                || name.Contains("sporvogn") || name.Contains("spårvagn") || name.Contains("straßenbahn") || name.Contains("strassenbahn")
                || name.Contains("raitiotie") || name.Contains("ratikka")) return true;
            return false;
        }

        static WorldLineKind LineKind(MapSymbol s, bool sprint)
        {
            string name = (s.name ?? "").ToLowerInvariant();
            if (name.Contains("vindfäl") || name.Contains("windfall") || name.Contains("fallen tree")) return WorldLineKind.Log;
            // A multi-level map's tag line (2026-11-25): the edge of a lower level, a wall nobody climbs (TvTown takes
            // away the ones at a tunnel's mouth)
            if (SymbolRules.MultiLevelTag(name)) return WorldLineKind.HighWall;
            if (SymbolRules.IsPoleMark(s)) return WorldLineKind.None;   // the bars across a power line, not wires
            TerrainRole role = SymbolRules.For(s, sprint).role;
            if (role == TerrainRole.Stairs) return WorldLineKind.Stairs;
            int major = SymbolRules.Isom2017Major(s);
            if (role == TerrainRole.Bridge || major == 512) return WorldLineKind.Bridge;
            if (role == TerrainRole.BlockingLine && (major == 410 || major == 411 || major == 421)) return WorldLineKind.Hedge;
            // The 3D runner jumps an ordinary wall or fence, but one the 2D rules say is impassable stays impassable
            if (role == TerrainRole.BlockingLine && (major == 513 || major == 516)) return major == 513 ? WorldLineKind.HighWall : WorldLineKind.HighFence;
            // A watercourse nobody may cross ("Opasserbart vattendrag") stops the 3D runner like the bank of a lake
            if (role == TerrainRole.BlockingLine && (major == 304 || major == 305)) return WorldLineKind.Barrier;
            switch (major)
            {
                case 104: return WorldLineKind.EarthBank;
                case 105: case 106: return WorldLineKind.EarthWall;
                case 107: case 108: return WorldLineKind.Gully;
                case 201: return WorldLineKind.Cliff;
                case 202: return WorldLineKind.SmallCliff;
                case 304: return WorldLineKind.Stream;
                case 305: return WorldLineKind.SmallStream;
                case 306: return WorldLineKind.Ditch;
                case 309: return WorldLineKind.NarrowMarsh;
                case 502: return WorldLineKind.WideRoad;
                case 503: return WorldLineKind.Road;
                case 504: return WorldLineKind.Track;
                case 505: return WorldLineKind.Footpath;
                case 506: return WorldLineKind.SmallPath;
                case 507: return WorldLineKind.FaintPath;
                case 508: return WorldLineKind.Ride;
                case 509: return IsTram(s, name) ? WorldLineKind.Tram : WorldLineKind.Railway;
                case 510: return WorldLineKind.PowerLine;
                case 511: return WorldLineKind.MajorPowerLine;
                case 513: return WorldLineKind.Wall;
                case 514: return WorldLineKind.RuinedWall;
                case 515: return WorldLineKind.HighWall;
                case 516: return WorldLineKind.Fence;
                case 517: return WorldLineKind.RuinedFence;
                case 518: return WorldLineKind.HighFence;
            }
            // Building outlines are closed by the building itself; every other impassable line is a barrier
            if (role == TerrainRole.BlockingLine && major != 521 && major != 526) return WorldLineKind.Barrier;
            return WorldLineKind.None;
        }

        // ---- The file ----

        public byte[] ToBytes()
        {
            using (var ms = new MemoryStream())
            {
                using (var head = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
                {
                    head.Write(Magic);
                    head.Write(Version);
                }
                using (var zip = new DeflateStream(ms, CompressionLevel.Optimal, true))
                using (var w = new BinaryWriter(zip))
                {
                    w.Write(cell);
                    w.Write(cols);
                    w.Write(rows);
                    w.Write(minE);
                    w.Write(minN);
                    w.Write(cells);
                    w.Write(points.Count);
                    foreach (WorldPoint p in points)
                    {
                        w.Write((byte)p.kind);
                        w.Write(p.e);
                        w.Write(p.n);
                        w.Write(p.angle);
                    }
                    w.Write(lines.Count);
                    foreach (WorldLine line in lines)
                    {
                        w.Write((byte)((byte)line.kind | (line.tags > 0 ? 0x40 : line.tags < 0 ? 0x80 : 0)));
                        w.Write(line.xy.Length);
                        var raw = new byte[line.xy.Length * 4];
                        Buffer.BlockCopy(line.xy, 0, raw, 0, raw.Length);
                        w.Write(raw);
                    }
                    w.Write(areas.Count);
                    foreach (WorldArea area in areas)
                    {
                        w.Write((byte)((byte)area.kind | (area.hole ? 0x80 : 0)));
                        w.Write(area.xy.Length);
                        var raw = new byte[area.xy.Length * 4];
                        Buffer.BlockCopy(area.xy, 0, raw, 0, raw.Length);
                        w.Write(raw);
                    }
                    w.Write((byte)(ground != null && ground.Length == cells.Length ? 1 : 0));
                    if (ground != null && ground.Length == cells.Length) w.Write(ground);
                }
                return ms.ToArray();
            }
        }

        // null when the bytes are not a world layer this version of the game reads
        // The same without the deflating, for the game's own maps (MapPack): the installer presses it smaller by itself,
        // and it reads faster. FromBytes takes both.
        public static byte[] Unpacked(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 12 || BitConverter.ToInt32(bytes, 0) != Magic) return bytes;
            using (var plain = new MemoryStream(bytes.Length * 4))
            {
                plain.Write(BitConverter.GetBytes(PlainMagic), 0, 4);
                plain.Write(bytes, 4, 4);
                using (var zip = new DeflateStream(new MemoryStream(bytes, 8, bytes.Length - 8), CompressionMode.Decompress)) zip.CopyTo(plain);
                return plain.ToArray();
            }
        }

        public static WorldLayer FromBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 12) return null;
            try
            {
                int fileVersion = BitConverter.ToInt32(bytes, 4);
                int magic = BitConverter.ToInt32(bytes, 0);
                if ((magic != Magic && magic != PlainMagic) || fileVersion < 1 || fileVersion > Version) return null;
                using (var ms = new MemoryStream(bytes, 8, bytes.Length - 8))
                using (Stream zip = magic == PlainMagic ? (Stream)ms : new DeflateStream(ms, CompressionMode.Decompress))
                using (var r = new BinaryReader(zip))
                {
                    var w = new WorldLayer { version = fileVersion, cell = r.ReadSingle(), cols = r.ReadInt32(), rows = r.ReadInt32(), minE = r.ReadDouble(), minN = r.ReadDouble() };
                    if (w.cell <= 0f || w.cols <= 0 || w.rows <= 0 || (long)w.cols * w.rows > MaxCells) return null;
                    w.cells = ReadAll(r, w.cols * w.rows);
                    int pointCount = r.ReadInt32();
                    if (pointCount < 0 || pointCount > 5000000) return null;
                    for (int i = 0; i < pointCount; i++)
                    {
                        w.points.Add(new WorldPoint { kind = (WorldPointKind)r.ReadByte(), e = r.ReadSingle(), n = r.ReadSingle(), angle = r.ReadSingle() });
                    }
                    int lineCount = r.ReadInt32();
                    if (lineCount < 0 || lineCount > 5000000) return null;
                    for (int i = 0; i < lineCount; i++)
                    {
                        byte kindByte = r.ReadByte();
                        var line = new WorldLine { kind = (WorldLineKind)(fileVersion >= 4 ? kindByte & 0x3F : kindByte) };
                        if (fileVersion >= 4) line.tags = (sbyte)((kindByte & 0x40) != 0 ? 1 : (kindByte & 0x80) != 0 ? -1 : 0);
                        int n = r.ReadInt32();
                        if (n < 0 || n > 4000000) return null;
                        byte[] raw = ReadAll(r, n * 4);
                        line.xy = new float[n];
                        Buffer.BlockCopy(raw, 0, line.xy, 0, raw.Length);
                        line.Bounds();
                        w.lines.Add(line);
                    }
                    if (fileVersion >= 3)
                    {
                        int areaCount = r.ReadInt32();
                        if (areaCount < 0 || areaCount > 2000000) return null;
                        for (int i = 0; i < areaCount; i++)
                        {
                            byte head = r.ReadByte();
                            var area = new WorldArea { kind = (WorldAreaKind)(head & 0x7F), hole = (head & 0x80) != 0 };
                            int n = r.ReadInt32();
                            if (n < 0 || n > 4000000) return null;
                            byte[] raw = ReadAll(r, n * 4);
                            area.xy = new float[n];
                            Buffer.BlockCopy(raw, 0, area.xy, 0, raw.Length);
                            area.Bounds();
                            w.areas.Add(area);
                        }
                        // Layers made before RulesVersion 31 end here
                        var more = new byte[1];
                        if (r.Read(more, 0, 1) == 1 && more[0] == 1) w.ground = ReadAll(r, w.cols * w.rows);
                    }
                    return w;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        // A deflate stream hands out the bytes a piece at a time
        static byte[] ReadAll(BinaryReader r, int count)
        {
            var buffer = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = r.Read(buffer, got, count - got);
                if (n <= 0) throw new EndOfStreamException();
                got += n;
            }
            return buffer;
        }
    }
}
