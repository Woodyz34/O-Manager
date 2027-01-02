using System;
using System.Collections.Generic;
using UnityEngine;

// Tunnels and underpasses (ISSprOM 512.2 "Tunnel el. genomgång under mark"), 2026-11-15.
//
// A tunnel is drawn as its two side lines across a road, a railway or a fenced street. The grid has one level, so the
// import only opened the cells under the two side lines (the bridge rule). On a sprint map those are thin diagonal
// lines of 2 m cells, and the runners and the drawn line could not get through (no corner-cutting past fences).
//
// Here, when a map's grid is loaded, every tunnel gets a solid passage between its side lines through the fences and
// walls it goes under. Two levels (2026-11-16, TwoLevels): the road above a tunnel stays open to walk along, and the
// way through the tunnel goes straight on under it. Who goes into the tunnel stays in it to its other end, and who is
// on the road can not drop down into it (no 90 degree turn from the tunnel up onto the road). Before, walls along the
// tunnel's sides cut the road above in two.
//
// Bridges and footbridges (512.1 "Bro / Spång") get the same passage between their side lines, without walls (the
// water or road under them is closed anyway): a narrow bridge drawn at a slant was, like the tunnels, only a thin
// chain of cells touching at the corners, and nobody could get over it.
//
// Multi-level maps (2026-11-25, the Italian "ML test" map): the entrances to the lower level are drawn as lines of
// small triangles ("tags", "Ingresso multilivello"), with the triangles on the left of the line pointing out of the
// covered part. They were read as bridges, so every tag line opened a way through the walls under it, and the routes
// jumped down from the upper level wherever there were tags. Now:
//  - a tag line is a level edge nobody can cross (only stairs go through it);
//  - where tags close the end of a tunnel (its two dashed side lines, or two tag lines facing each other across a
//    covered passage), the tunnel is a way through them: in at one end, straight through, out at the other, never out
//    to the side and never down from the road above (TwoLevels). Who stays on top crosses over it as before.
public static class Tunnels
{
    struct Tunnel
    {
        public Vector2 a1, a2, b1, b2;   // side line a from a1 to a2, side line b from b1 (near a1) to b2 (near a2)
        public bool walls;               // a tunnel (true) or a bridge
        public bool across;              // forest map brackets: the way goes from one bracket to the other (see Oriented)
        public bool tagged;              // multi-level tags close its ends: open the way right through them
        public bool mouths;              // two tunnel point symbols (an older forest map): a way from one to the other
        public bool lone;                // one side line on a sprint map, nothing to pair it with (see LevelEdge)
        public bool single;              // the same for a bridge: a way along it, unless the map's grid has it as an edge
        public bool deck;                // the passage under a deck between two tagged mouth lines: its sides are the deck's
        public bool bridge;              // the way under a bridge drawn with triangles (BridgesWithTags): the bridge over it is open
    }

    struct Tag
    {
        public Vector2 from, to;         // the line; its triangles are on the left, pointing out of the covered part
        public Vector2[] points;         // the whole line (a long level edge bends)
        public bool mouth;               // closes the end of a tunnel
        public bool bridge;              // one side of a bridge drawn with triangles (BridgesWithTags)
    }

    static readonly Dictionary<string, List<Tunnel>> cache = new Dictionary<string, List<Tunnel>>();
    static readonly Dictionary<string, List<Tag>> tagCache = new Dictionary<string, List<Tag>>();
    static readonly Dictionary<string, List<Vector2[]>> stairsCache = new Dictionary<string, List<Vector2[]>>();
    // Underpass halls (FindHalls): each one's arcs in order round it, each the way round (map metres)
    static readonly Dictionary<string, List<List<Vector2[]>>> hallCache = new Dictionary<string, List<List<Vector2[]>>>();
    // The floors under raised parts of a town (RunTownFloors), on the few maps that have them
    static readonly Dictionary<string, List<RunTownFloors.Under>> underCache = new Dictionary<string, List<RunTownFloors.Under>>();

    // After a map has been built again (its objects may have changed)
    public static void Forget(string linesPath)
    {
        cache.Remove(linesPath);
        tagCache.Remove(linesPath);
        stairsCache.Remove(linesPath);
        hallCache.Remove(linesPath);
        underCache.Remove(linesPath);
    }

    // gridName is "<package root>grid"; the map objects are in "<package root>lines"
    public static void Apply(string gridName, float[,] speed)
    {
        if (speed == null) return;
        // A grid without tunnels forgets the levels of an earlier grid of the same size
        TwoLevels.Register(new TwoLevels(speed.GetLength(0), speed.GetLength(1)));
        if (string.IsNullOrEmpty(gridName) || !gridName.EndsWith("grid")) return;
        MapDefinition map = null;
        foreach (MapDefinition m in MapDefinition.All)
        {
            if (m != null && m.gridName == gridName) { map = m; break; }
        }
        if (map == null || string.IsNullOrEmpty(map.linesPath)) return;
        MapImport.WorldLayer layer = WallLines.Layer(map, speed);
        Load(map);
        List<Vector2[]> flights = stairsCache.TryGetValue(map.linesPath, out List<Vector2[]> drawn) ? drawn : new List<Vector2[]>();
        int corners = WallLines.CloseCorners(map, layer, flights, speed);
        if (corners > 0) Debug.Log($"Walls: closed at {corners} places beside stairs on {map.displayName}");
        OpenWays(map, gridName, speed);
        WallLines.Make(map, layer, flights, speed);
        WallLines.ForgetLayer();
    }

    static void OpenWays(MapDefinition map, string gridName, float[,] speed)
    {
        List<Tunnel> tunnels = Load(map);
        List<Tag> tags = tagCache.TryGetValue(map.linesPath, out List<Tag> t) ? t : new List<Tag>();
        List<List<Vector2[]>> halls = hallCache.TryGetValue(map.linesPath, out List<List<Vector2[]>> h) ? h : new List<List<Vector2[]>>();
        if (tunnels.Count == 0 && tags.Count == 0 && halls.Count == 0 && !underCache.ContainsKey(map.linesPath)) return;
        // A lone bridge line that is the edge of a street over another (TvTownLoneLines; shut in the map's grid) is no way
        GridSteps drawnSteps = GridSteps.For(speed.GetLength(0), speed.GetLength(1));
        if (drawnSteps != null)
            tunnels = tunnels.FindAll(b => !b.single || !drawnSteps.ShutAcross(CellF(map, speed.GetLength(1), speed.GetLength(0), (b.a1 + b.b1) / 2f),
                                                                               CellF(map, speed.GetLength(1), speed.GetLength(0), (b.a2 + b.b2) / 2f), speed));
        // The level edges first, so the tunnels through them are opened again as their own way below
        var tagShut = new HashSet<Vector2Int>();
        var tagLine = new Dictionary<Vector2Int, (Vector2, Vector2)>();
        int shut = tags.Count > 0 ? CloseTags(map, speed, tags, tagShut, tagLine) : 0;
        int tied = tags.Count > 0 ? TieTagEnds(map, speed, tags) : 0;
        int opened = 0;
        TwoLevels levels = new TwoLevels(speed.GetLength(0), speed.GetLength(1));
        houseAreas = HouseAreas(gridName);
        ShutOverTunnels(map, gridName, speed, tunnels);
        foreach (Tunnel tunnel in tunnels) if (!tunnel.walls) opened += Open(map, speed, tunnel, levels, tagShut, tagLine);
        int edges = 0;
        foreach (Tunnel tunnel in tunnels)
        {
            if (!tunnel.walls) continue;
            if (tunnel.lone && LevelEdge(map, speed, tunnel)) { edges++; continue; }
            opened += Open(map, speed, tunnel, levels, tagShut, tagLine);
        }
        int rowsN = speed.GetLength(0), colsN = speed.GetLength(1);
        foreach (List<Vector2[]> hall in halls)
        {
            var arcs = new List<Vector2[]>();
            foreach (Vector2[] arc in hall)
            {
                var c = new Vector2[arc.Length];
                for (int i = 0; i < arc.Length; i++) c[i] = CellF(map, colsN, rowsN, arc[i]);
                arcs.Add(c);
            }
            levels.AddHall(arcs);
        }
        List<RunTownFloors.Under> unders = underCache.TryGetValue(map.linesPath, out List<RunTownFloors.Under> u) ? u : new List<RunTownFloors.Under>();
        foreach (RunTownFloors.Under under in unders)
        {
            var arcs = new List<Vector2[]>();
            foreach (float[] side in under.Walls) arcs.Add(CellLine(map, colsN, rowsN, side));
            var free = new List<Vector2[]>();
            foreach (float[] side in under.Free) free.Add(CellLine(map, colsN, rowsN, side));
            levels.AddHall(arcs, true, free);
        }
        // The walls drawn as lines (GridSteps; a tunnel's dashed sides are among them) do not stop a step into, out of
        // or inside a hall: its own rules do, by level (TwoLevels.StepOne: from the floor out only through an
        // entrance, from the street over a wall). As a tunnel's way opens them (Open, 2026-12-10, Oslo 3753,2264: the
        // mouth of a tunnel made a hall could not be reached past its dashed side's end)
        if (halls.Count > 0 || unders.Count > 0)
        {
            GridSteps hallSteps = GridSteps.For(rowsN, colsN);
            if (hallSteps != null)
                foreach (int k in levels.HallCells)
                {
                    int cx = k % colsN, cy = k / colsN;
                    if (levels.InRaised(k)) { OpenUnder(map, hallSteps, levels, unders, cx, cy, colsN, rowsN); continue; }
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            if (dx != 0 || dy != 0) hallSteps.Open(cx, cy, dx, dy);
                }
            int under = FloorUnderPurple(map, gridName, speed, levels, colsN);
            if (under > 0) Debug.Log($"Tunnels: {under} hall cells closed on the street only (out of bounds over the hall)");
        }
        houseAreas = null;
        // (the heights are read with the grid, just before)
        levels.SetGround(GridBinary.LastHeights, speed, map.gridSize);
        TwoLevels.Register(levels);
        Debug.Log($"Tunnels and bridges: {tunnels.Count} on {map.displayName}, {opened} cells opened, {edges} level edges, {levels.HallCount} underpass halls"
            + (tags.Count > 0 ? $"; {tags.Count} multi-level tag lines, {shut} cells closed, {deckEdges} pairs left as deck edges, {tied} tag ends tied to walls" : ""));
    }

    // The import opens a wall 1.5 m round where a tunnel's dashed side crosses it, as where a bridge goes through it. But
    // the tunnel goes under the wall: on top the wall stands unbroken. It is closed there again, and Open below lets the
    // tunnel's own runners under it (2026-12-26, Anders on ML test at 3029,1638: from the street the routes went down at
    // the tunnel's side and up again on the terrace behind the wall)
    static void ShutOverTunnels(MapDefinition map, string gridName, float[,] speed, List<Tunnel> tunnels)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        GridSteps steps = GridSteps.For(rows, cols);
        MapImport.WorldLayer world = WallLines.LayerOf(gridName.Substring(0, gridName.Length - 4));
        if (steps == null || world == null || map.gridSize > 4f) return;
        var walls = new List<MapImport.WorldLine>();
        var ways = new List<MapImport.WorldLine>();
        foreach (MapImport.WorldLine l in world.lines)
        {
            if (WallLines.Impassable(l.kind)) walls.Add(l);
            else if (l.kind == MapImport.WorldLineKind.Bridge || l.kind == MapImport.WorldLineKind.Stairs) ways.Add(l);
        }
        // The side of a tunnel at this place, away from its mouths (there the wall ends, or stands over the mouth)
        bool TunnelSide(Vector2 p)
        {
            foreach (Tunnel t in tunnels)
            {
                if (!t.walls || t.lone || t.mouths || t.deck) continue;
                if (OnSide(p, t.a1, t.a2) || OnSide(p, t.b1, t.b2)) return true;
            }
            return false;
        }
        bool OnSide(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float length = ab.magnitude;
            if (length < 2f * MouthMeters) return false;
            float along = Vector2.Dot(p - a, ab) / length;
            return along > MouthMeters && along < length - MouthMeters && Mathf.Abs(ab.x * (p.y - a.y) - ab.y * (p.x - a.x)) / length < 1.5f;
        }
        Vector2 Corner(MapImport.WorldLine l, int i) => new Vector2(l.xy[i], l.xy[i + 1]);
        float reach = Mathf.Max(1.5f, 0.75f * map.gridSize) + 0.2f;
        foreach (MapImport.WorldLine wall in walls)
        {
            List<Vector2> under = null, through = null;
            foreach (MapImport.WorldLine way in ways)
            {
                if (way.minE > wall.maxE || way.maxE < wall.minE || way.minN > wall.maxN || way.maxN < wall.minN) continue;
                for (int i = 0; i + 3 < wall.xy.Length; i += 2)
                    for (int j = 0; j + 3 < way.xy.Length; j += 2)
                    {
                        if (!WallLines.Cross(Corner(wall, i), Corner(wall, i + 2), Corner(way, j), Corner(way, j + 2), out Vector2 p)) continue;
                        if (way.kind == MapImport.WorldLineKind.Bridge && TunnelSide(p)) (under = under ?? new List<Vector2>()).Add(p);
                        else (through = through ?? new List<Vector2>()).Add(p);
                    }
            }
            if (under == null) continue;
            for (int i = 0; i + 3 < wall.xy.Length; i += 2)
            {
                Vector2 a = Corner(wall, i), b = Corner(wall, i + 2);
                int pieces = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 0.5f));
                for (int k = 0; k < pieces; k++)
                {
                    Vector2 p0 = Vector2.Lerp(a, b, (float)k / pieces), p1 = Vector2.Lerp(a, b, (k + 1f) / pieces), mid = (p0 + p1) / 2f;
                    if (!under.Exists(p => Vector2.Distance(p, mid) <= reach)) continue;
                    if (through != null && through.Exists(p => Vector2.Distance(p, mid) <= reach)) continue;
                    steps.BlockAcross(CellF(map, cols, rows, p0), CellF(map, cols, rows, p1));
                }
            }
        }
    }
    const float MouthMeters = 1.5f;

    static Vector2[] CellLine(MapDefinition map, int cols, int rows, float[] xy)
    {
        var c = new Vector2[xy.Length / 2];
        for (int i = 0; i < c.Length; i++) c[i] = CellF(map, cols, rows, new Vector2(xy[2 * i], xy[2 * i + 1]));
        return c;
    }

    // The steps in a floor under a raised part of a town (RunTownFloors.Under): free inside it, out through its openings and
    // over the sides that are only the edge of the floor below; the walls round the raised part stand on both levels
    static void OpenUnder(MapDefinition map, GridSteps steps, TwoLevels levels, List<RunTownFloors.Under> unders, int x, int y, int cols, int rows)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                bool open = levels.InRaised((y + dy) * cols + x + dx);
                Vector2 a = new Vector2(x + 0.5f, y + 0.5f), b = new Vector2(x + dx + 0.5f, y + dy + 0.5f);
                for (int u = 0; u < unders.Count && !open; u++)
                {
                    RunTownFloors.Under under = unders[u];
                    for (int w = 0; w < under.Walls.Length && !open; w++)
                    {
                        float[] s = under.Walls[w], e = under.Walls[(w + 1) % under.Walls.Length];
                        Vector2[] gap = CellLine(map, cols, rows, new[] { s[s.Length - 2], s[s.Length - 1], e[0], e[1] });
                        open = WallLines.Cross(a, b, gap[0], gap[1], out _);
                    }
                    foreach (float[] free in under.Free)
                    {
                        Vector2[] f = CellLine(map, cols, rows, free);
                        if (!open) open = WallLines.Cross(a, b, f[0], f[1], out _);
                    }
                }
                if (open) steps.Open(x, y, dx, dy);
            }
    }


    // The map's house outlines (the world layer's areas), for the tunnels that go under a house (CloseUnderHouses)
    static List<MapImport.WorldArea> houseAreas;

    static List<MapImport.WorldArea> HouseAreas(string gridName)
    {
        var list = new List<MapImport.WorldArea>();
        MapImport.WorldLayer world = WallLines.LayerOf(gridName.Substring(0, gridName.Length - 4));
        if (world != null)
            foreach (MapImport.WorldArea a in world.areas)
                if (a.kind == MapImport.WorldAreaKind.House && !a.hole) { a.Bounds(); list.Add(a); }
        return list;
    }

    static bool InHouse(Vector2 p)
    {
        if (houseAreas == null) return false;
        foreach (MapImport.WorldArea a in houseAreas)
            if (p.x >= a.minE && p.x <= a.maxE && p.y >= a.minN && p.y <= a.maxN && InArea(a.xy, p.x, p.y)) return true;
        return false;
    }

    // A hall's cells that the map closes though their ground is paving (not a house, water or a garden): an
    // out-of-bounds area drawn over the hall (purple, ISSprOM 709 or 520 with 512.3). It forbids the street on top;
    // the floor under it is run on, in 2D as in 3D (2026-12-10, Anders on the ML test map: "på ovansidan är det
    // förbjudet, men undersidan är okej"). Opened at the speed of the hall's other floor, for the floor only.
    static int FloorUnderPurple(MapDefinition map, string gridName, float[,] speed, TwoLevels levels, int cols)
    {
        string pkg = gridName.Substring(0, gridName.Length - 4);
        byte[] kinds = MapPackages.LoadBytes(pkg + "kinds", ".bytes");
        if (kinds != null && kinds.Length != speed.Length) kinds = null;
        // The map's out-of-bounds outlines (the world layer's areas, as the 3D town reads them: TvGardens)
        var purple = new List<MapImport.WorldArea>();
        MapImport.WorldLayer world = WallLines.LayerOf(pkg);
        if (world != null)
            foreach (MapImport.WorldArea a in world.areas)
                if (a.kind == MapImport.WorldAreaKind.OutOfBounds && !a.hole) purple.Add(a);
        int rows = speed.GetLength(0);
        float sum = 0f;
        int open = 0;
        var under = new List<int>();
        foreach (int k in levels.HallCells)
        {
            int x = k % cols, y = k / cols;
            float sp = speed[y, x];
            if (sp > 0f) { sum += sp; open++; }
            bool shut = false;
            if (sp <= 0f && kinds != null)
            {
                byte kind = kinds[k];
                shut = kind == MapImport.GroundKind.Paved || kind == MapImport.GroundKind.OutOfBounds
                    || kind == MapImport.GroundKind.Stairs || kind == MapImport.GroundKind.Open;
            }
            if (!shut && purple.Count > 0)
            {
                // The cell's middle in map metres (MapDefinition.ToCell the other way)
                float e = (float)(map.minx + (double)x / Math.Max(1, cols - 1) * (map.maxx - map.minx));
                float n = (float)(map.miny + (double)y / Math.Max(1, rows - 1) * (map.maxy - map.miny));
                foreach (MapImport.WorldArea a in purple)
                    if (InArea(a.xy, e, n)) { shut = true; break; }
            }
            if (shut) under.Add(k);
        }
        if (under.Count == 0) return 0;
        float floor = open > 0 ? sum / open : 1f;
        foreach (int k in under)
        {
            if (speed[k / cols, k % cols] <= 0f) speed[k / cols, k % cols] = floor;
            levels.FloorOnly(k);
        }
        return under.Count;
    }

    static bool InArea(float[] xy, float x, float z)
    {
        bool inside = false;
        int n = xy.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float xi = xy[2 * i], zi = xy[2 * i + 1], xj = xy[2 * j], zj = xy[2 * j + 1];
            if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
        }
        return inside;
    }

    static List<Tunnel> Load(MapDefinition map)
    {
        if (cache.TryGetValue(map.linesPath, out List<Tunnel> known)) return known;
        List<Tunnel> tunnels = new List<Tunnel>();
        List<Tag> tags = new List<Tag>();
        List<Vector2[]> stairs = new List<Vector2[]>();
        cache[map.linesPath] = tunnels;
        tagCache[map.linesPath] = tags;
        var halls = new List<List<Vector2[]>>();
        hallCache[map.linesPath] = halls;
        var sideLines = new List<Vector2[]>();
        stairsCache[map.linesPath] = stairs;
        List<(Vector2 from, Vector2 to)> sides = new List<(Vector2, Vector2)>();
        List<(Vector2 from, Vector2 to)> bridgeSides = new List<(Vector2, Vector2)>();
        try
        {
            MapFeatures features = MapFeatures.Load(map.linesPath);
            if (features == null) return tunnels;
            // What each layer is: 1 tag, 2 stairs, 3 tunnel, 4 bridge, 0 nothing to do with levels
            var levelOf = new byte[features.LayerCount];
            for (int l = 0; l < levelOf.Length; l++)
            {
                string layer = features.LayerName(l);
                levelOf[l] = (byte)(IsTag(layer) ? 1 : IsStairs(layer) ? 2 : IsTunnel(layer) ? 3 : IsBridge(layer) ? 4 : 0);
            }
            for (int f = 0; f < features.Count; f++)
            {
                byte level = levelOf[features.LayerIndex(f)];
                if (level == 0 || features.KindOf(f) != MapFeatures.Kind.Line || features.PartEnd(f) == features.FirstPart(f)) continue;
                Vector2[] line = features.Line(features.FirstPart(f));
                if (line == null) continue;
                bool tag = level == 1, stair = level == 2, tunnel = level == 3;
                if (tag || stair)
                {
                    if (stair) stairs.Add(line);
                    else tags.Add(new Tag { from = line[0], to = line[line.Length - 1], points = line });
                    continue;
                }
                Vector2 first = line[0], last = line[line.Length - 1];
                if (Vector2.Distance(first, last) < 1f) continue;
                (tunnel ? sides : bridgeSides).Add((first, last));
                if (tunnel) sideLines.Add(line);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("Tunnels: could not read " + map.linesPath + ": " + e.Message);
            return tunnels;
        }

        // Older forest maps (OCAD 8, ISOM 2000) draw a tunnel as two point symbols, one at each end, on either side of
        // the road or railway it goes under (2026-12-03, Ängaryd: a line went in under the road and turned up onto it)
        if (!string.IsNullOrEmpty(map.pointsPath)) PointTunnels(map, tunnels);

        // Tunnel lines with tags of their own (ISSprOM 512.2 drawn with its triangles): two facing each other are the
        // mouths of a covered passage, the way runs from one to the other under the deck between them
        bool multiLevel = map.IsSprint && tags.Count > 0;
        int overhead = DropOverhead(map, tags);
        if (overhead > 0) Debug.Log($"Tunnels: {overhead} tag lines are the edges of a deck on pillars, open ground under it");
        if (map.IsSprint && bridgeSides.Count >= 2) BridgesWithTags(map, bridgeSides, sides, tags);
        // A ring of dashed arcs round an underpass hall: no tunnels of their own (TwoLevels.AddHall)
        if (map.IsSprint && sides.Count >= 2) FindHalls(map, sides, sideLines, halls, tags);
        if (map.IsSprint) FloorsUnder(map, sides, bridgeSides, tags);
        if (map.IsSprint) JoinPieces(sides);
        if (map.IsSprint && sides.Count >= 2) TaggedMouths(map, sides, tags, tunnels);

        // (on a multi-level map a long lone dashed line is the edge of a roof or deck overhead, not a tunnel)
        Pair(sides, true, tunnels, !map.IsSprint, multiLevel);
        Pair(bridgeSides, false, tunnels, false, false);
        if (tags.Count > 0) TagTunnels(tunnels, tags);
        if (halls.Count > 0) UnderHall(tunnels, halls);
        // (openings of one such floor are not the two mouths of a tunnel of their own through it)
        if (underCache.TryGetValue(map.linesPath ?? "", out List<RunTownFloors.Under> floors))
            tunnels.RemoveAll(t => t.mouths && floors.Exists(u => RunTownFloors.Reaches(u, (t.a1 + t.b1) / 2f) && RunTownFloors.Reaches(u, (t.a2 + t.b2) / 2f)
                || RunTownFloors.Reaches(u, (t.a1 + t.a2 + t.b1 + t.b2) / 4f)));
        return tunnels;
    }

    // The floors under raised parts of a town, known by hand (RunTownFloors): the map's lines along them are their edges
    static void FloorsUnder(MapDefinition map, List<(Vector2 from, Vector2 to)> sides, List<(Vector2 from, Vector2 to)> bridgeSides, List<Tag> tags)
    {
        if (string.IsNullOrEmpty(map.linesPath) || !map.linesPath.EndsWith("lines")) return;
        RunTownFloors.Town town = RunTownFloors.Of(WallLines.LayerOf(map.linesPath.Substring(0, map.linesPath.Length - 5)));
        if (town?.Unders == null) return;
        var unders = new List<RunTownFloors.Under>(town.Unders);
        underCache[map.linesPath] = unders;
        bool Edge(Vector2 a, Vector2 b) => unders.Exists(u => RunTownFloors.Along(u, new[] { a.x, a.y, b.x, b.y }));
        sides.RemoveAll(l => Edge(l.from, l.to));
        bridgeSides.RemoveAll(l => Edge(l.from, l.to));
        tags.RemoveAll(t => Edge(t.from, t.to));
    }

    // Bridges drawn with triangles along both sides (ISSprOM 512.1, 2027-01-01, Anders on Gooners University at 1178,1992:
    // "man ska inte kunna ... svänga ner höger ut på vägen under"): their sides are level edges with the way under them
    // going from the one to the other, as two tag lines facing away from each other are. The same rule as the 3D town
    // (TvTown.BridgeTags).
    static void BridgesWithTags(MapDefinition map, List<(Vector2 from, Vector2 to)> bridgeSides, List<(Vector2 from, Vector2 to)> tunnelSides, List<Tag> tags)
    {
        if (string.IsNullOrEmpty(map.linesPath) || !map.linesPath.EndsWith("lines")) return;
        MapImport.WorldLayer layer = WallLines.LayerOf(map.linesPath.Substring(0, map.linesPath.Length - 5));
        if (layer == null) return;
        List<float[]> Flat(List<(Vector2 from, Vector2 to)> lines) => lines.ConvertAll(l => new[] { l.from.x, l.from.y, l.to.x, l.to.y });
        List<float[]> bridges = Flat(bridgeSides);
        List<float[]> found = TvTown.BridgeTags(layer, bridges, Flat(tunnelSides));
        if (found.Count == 0) return;
        foreach (float[] t in found)
        {
            Vector2 from = new Vector2(t[0], t[1]), to = new Vector2(t[2], t[3]);
            tags.Add(new Tag { from = from, to = to, points = new[] { from, to }, bridge = true });
        }
        bridgeSides.Clear();
        foreach (float[] b in bridges) bridgeSides.Add((new Vector2(b[0], b[1]), new Vector2(b[2], b[3])));
    }

    // A tunnel inside a hall's outline is under the hall's roof: the hall's floor is the way there, no way of its own
    // (2026-12-10, ML test 2316,2556: the passage between two tags facing each other inside the hall). The same rule
    // as the 3D town (TvTown.DropUnderHalls).
    static void UnderHall(List<Tunnel> tunnels, List<List<Vector2[]>> halls)
    {
        var rings = new List<float[]>();
        foreach (List<Vector2[]> hall in halls)
        {
            var r = new List<float>();
            foreach (Vector2[] arc in hall) foreach (Vector2 v in arc) { r.Add(v.x); r.Add(v.y); }
            rings.Add(r.ToArray());
        }
        for (int i = tunnels.Count - 1; i >= 0; i--)
        {
            Tunnel t = tunnels[i];
            if (!t.walls || t.mouths) continue;
            Vector2 a = (t.a1 + t.b1) / 2f, b = (t.a2 + t.b2) / 2f;
            float[] c = { a.x, a.y, b.x, b.y };
            foreach (float[] ring in rings)
                if (TvTown.UnderHall(ring, c)) { tunnels.RemoveAt(i); break; }
        }
    }

    // ---- Underpass halls drawn as a ring (2026-12-08, Anders on Bergen at the finish) ----
    // The same rule as the 3D town (TvTown.UnderpassRings), so the 2D lines and the 3D world see the same hall: three
    // or more tunnel lines whose ends join up (each end with the nearest end of another line within RingGap, both
    // ways) into a closed ring with at least one entrance.
    const float RingGap = 15f;
    const float MinGap = 1f;          // narrower than this two lines' ends touch: one wall, no entrance

    static void FindHalls(MapDefinition map, List<(Vector2 from, Vector2 to)> sides, List<Vector2[]> lines, List<List<Vector2[]>> halls, List<Tag> tags)
    {
        MapImport.WorldLayer layer = null;
        if (!string.IsNullOrEmpty(map.linesPath) && map.linesPath.EndsWith("lines"))
            layer = WallLines.LayerOf(map.linesPath.Substring(0, map.linesPath.Length - 5));
        int n = lines.Count;
        if (n != sides.Count || n < 2) return;
        var ends = new Vector2[2 * n];
        var ok = new bool[n];
        for (int i = 0; i < n; i++)
        {
            Vector2[] c = lines[i];
            ends[2 * i] = c[0];
            ends[2 * i + 1] = c[c.Length - 1];
            float len = 0f;
            for (int q = 0; q + 1 < c.Length; q++) len += Vector2.Distance(c[q], c[q + 1]);
            ok[i] = len >= 3f && len <= 150f && Vector2.Distance(c[0], c[c.Length - 1]) > 1.5f;
        }
        // A line drawn again over part of another (every point of it within half a metre of the other) is no wall of
        // its own (2026-12-08, Oslo 6000,4270: two short pieces over the ends of a passage's sides closed a "ring"
        // through the middle of the passage)
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n && ok[i]; j++)
                if (j != i && ok[j] && Lies(lines[i], lines[j]) && (!Lies(lines[j], lines[i]) || j < i)) ok[i] = false;
        var join = new int[2 * n];
        for (int e = 0; e < 2 * n; e++)
        {
            join[e] = -1;
            if (!ok[e / 2]) continue;
            float bd = RingGap;
            for (int f = 0; f < 2 * n; f++)
            {
                if (f / 2 == e / 2 || !ok[f / 2]) continue;
                float d = Vector2.Distance(ends[e], ends[f]);
                if (d < bd) { bd = d; join[e] = f; }
            }
        }
        for (int e = 0; e < 2 * n; e++) if (join[e] >= 0 && join[join[e]] != e) join[e] = -1;
        var done = new bool[n];
        var drop = new List<int>();
        for (int s = 0; s < n; s++)
        {
            if (done[s] || !ok[s]) continue;
            var order = new List<int> { s };
            var entry = new List<int> { 2 * s };
            var gapsAt = new List<int>();
            int at = 2 * s + 1;
            bool closed = false;
            for (int guard = 0; guard < n; guard++)
            {
                int to = join[at];
                if (to < 0) break;
                gapsAt.Add(at);
                int line = to / 2;
                if (line == s) { closed = to == 2 * s; break; }
                if (order.Contains(line)) break;
                order.Add(line);
                entry.Add(to);
                at = to ^ 1;
            }
            foreach (int l in order) done[l] = true;
            if (!closed || order.Count < 2) continue;
            // An ordinary tunnel, its two sides joined across its mouths, is a hall too (2026-12-10, Anders: "Där det
            // ska vara öppet. Och ingångar där det ska vara ingångar"): walls along its sides, its mouths the entrances.
            // Not one whose mouths the map draws with tags (a covered passage under a deck, TaggedMouths) nor one with
            // a side drawn with triangles of its own: those keep their own rules. The same rule as TvTown.UnderpassRings.
            if (order.Count == 2 && (TaggedSide(layer, lines[order[0]]) || TaggedSide(layer, lines[order[1]])
                || gapsAt.Exists(a => NearTag(tags, (ends[a] + ends[join[a]]) / 2f, 4f))
                || Branches(lines, order, ends) || gapsAt.Exists(a => Continues(order, ends, a, join[a]))
                || Bends(lines[order[0]]) > 0.5f || Bends(lines[order[1]]) > 0.5f)) continue;
            // Only real openings are entrances: two lines whose ends touch (under a metre apart) are one wall drawn in
            // two pieces. Any number of entrances, one or more (2026-12-08, Anders: one entrance and a room, or a way
            // in, a hall and a way out, is a hall too; it takes the shape the map draws). The same rules as the 3D
            // town (TvTown.UnderpassRings): an area of 8 m² or more, at most 160 m across, not under houses.
            int open = gapsAt.FindAll(a => Vector2.Distance(ends[a], ends[join[a]]) >= MinGap).Count;
            if (open < 1) continue;
            var outline = new List<Vector2>();
            for (int o = 0; o < order.Count; o++)
            {
                Vector2[] c = lines[order[o]];
                bool fwd = entry[o] % 2 == 0;
                for (int q = 0; q < c.Length; q++) outline.Add(c[fwd ? q : c.Length - 1 - q]);
            }
            outline.Add(outline[0]);
            double area2 = 0;
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            for (int q = 0; q + 1 < outline.Count; q++)
            {
                Vector2 pa = outline[q], pb = outline[q + 1];
                area2 += (double)pa.x * pb.y - (double)pb.x * pa.y;
                x0 = Mathf.Min(x0, pa.x); x1 = Mathf.Max(x1, pa.x); y0 = Mathf.Min(y0, pa.y); y1 = Mathf.Max(y1, pa.y);
            }
            if (Math.Abs(area2) < 2 * 8.0 || x1 - x0 > 160f || y1 - y0 > 160f) continue;
            // A covered way at street level under a house (the house over it, drawn round in dashed lines) is a
            // passage of the old kind
            if (layer != null)
            {
                int under = 0, all = 0;
                for (float x = x0; x <= x1; x += 1f)
                    for (float y = y0; y <= y1; y += 1f)
                    {
                        if (!InOutline(outline, x, y)) continue;
                        all++;
                        if ((layer.At(x, y) & MapImport.WorldCell.BaseMask) == MapImport.WorldCell.Building) under++;
                    }
                if (all == 0 || under * 2 >= all) continue;
                // A passage through a house (houses along both its sides outside, the way itself kept open by the
                // import) is a way of the old kind too (Tranås 1327,1968)
                if (order.Count == 2)
                {
                    int house = 0, beside = 0;
                    foreach (int o in order)
                    {
                        Vector2[] c = lines[o];
                        for (int q = 0; q + 1 < c.Length; q++)
                        {
                            Vector2 d = c[q + 1] - c[q];
                            if (d.magnitude < 0.5f) continue;
                            Vector2 m = (c[q] + c[q + 1]) / 2f, nrm = new Vector2(-d.y, d.x).normalized * 2f;
                            foreach (Vector2 pt in new[] { m + nrm, m - nrm })
                            {
                                if (InOutline(outline, pt.x, pt.y)) continue;
                                beside++;
                                if ((layer.At(pt.x, pt.y) & MapImport.WorldCell.BaseMask) == MapImport.WorldCell.Building) house++;
                            }
                        }
                    }
                    if (beside > 0 && house * 2 >= beside) continue;
                }
            }
            // Each wall the lines between two entrances, joined (gapsAt[o] is the end of line order[o] that the next
            // line joins)
            var arcs = new List<Vector2[]>();
            var wall = new List<Vector2>();
            for (int o = 0; o < order.Count; o++)
            {
                Vector2[] c = (Vector2[])lines[order[o]].Clone();
                if (entry[o] % 2 != 0) Array.Reverse(c);
                wall.AddRange(c);
                int a = gapsAt[o];
                if (Vector2.Distance(ends[a], ends[join[a]]) >= MinGap)
                {
                    arcs.Add(wall.ToArray());
                    wall.Clear();
                }
            }
            // The lines after the last entrance run on into the first wall
            if (wall.Count > 0 && arcs.Count > 0)
            {
                wall.AddRange(arcs[0]);
                arcs[0] = wall.ToArray();
            }
            halls.Add(arcs);
            drop.AddRange(order);
        }
        // A piece drawn again over a hall's wall goes with it (as TvTown.UnderpassRings drops it): left alone it was
        // taken for a level edge, a wall across the street beside the hall (2026-12-10, Oslo 3753,2264)
        int walls = drop.Count;
        for (int i = 0; i < n; i++)
            if (!drop.Contains(i))
                for (int d = 0; d < walls; d++)
                    if (Lies(lines[i], lines[drop[d]])) { drop.Add(i); break; }
        drop.Sort();
        for (int i = drop.Count - 1; i >= 0; i--)
        {
            sides.RemoveAt(drop[i]);
            lines.RemoveAt(drop[i]);
        }
    }

    // Another tunnel line ending within 2 m of the two sides: a branch or a crossing (Tranås: a passage forking
    // under the houses), whose ways would be walled off from it; it keeps the old ways
    static bool Branches(List<Vector2[]> lines, List<int> order, Vector2[] ends)
    {
        for (int e = 0; e < ends.Length; e++)
        {
            if (order.Contains(e / 2)) continue;
            foreach (int o in order)
            {
                Vector2[] c = lines[o];
                for (int q = 0; q + 1 < c.Length; q++)
                {
                    Vector2 ab = c[q + 1] - c[q];
                    float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(ends[e] - c[q], ab) / ab.sqrMagnitude);
                    if (Vector2.Distance(ends[e], c[q] + ab * t) < 2f) return true;
                }
            }
        }
        return false;
    }

    // Another tunnel line ending in or just out from a mouth: the tunnel goes on there (Bergen 1030,285: a tunnel
    // drawn in two pieces end to end), and the two would be walled off from each other at the joint
    static bool Continues(List<int> order, Vector2[] ends, int a, int b)
    {
        Vector2 m = (ends[a] + ends[b]) / 2f;
        float r = Mathf.Max(8f, Vector2.Distance(ends[a], ends[b]) + 4f);
        for (int e = 0; e < ends.Length; e++)
            if (!order.Contains(e / 2) && Vector2.Distance(ends[e], m) <= r) return true;
        return false;
    }

    // How far a line bends off the straight line between its ends (m). A tunnel with a bent side stays a way of the
    // old kind: the 3D world builds every tunnel as a straight tube from mouth to mouth (TvTown.PairSides), so only a
    // straight one has its walls on the dashed lines in both (2026-12-10: two in Bergen, 2 and 3 m off, one in Oslo,
    // 0.9 m; the rest under half a metre)
    static float Bends(Vector2[] c)
    {
        Vector2 a = c[0], ab = c[c.Length - 1] - a;
        float worst = 0f;
        foreach (Vector2 p in c)
        {
            float u = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            worst = Mathf.Max(worst, Vector2.Distance(p, a + ab * u));
        }
        return worst;
    }

    // A tunnel side the map draws with triangles of its own (ISSprOM 512.2): a mouth of a covered passage
    static bool TaggedSide(MapImport.WorldLayer layer, Vector2[] c)
    {
        if (layer?.lines == null) return false;
        Vector2 a = c[0], b = c[c.Length - 1];
        foreach (MapImport.WorldLine l in layer.lines)
        {
            if (l.tags == 0 || l.xy == null || l.xy.Length < 4) continue;
            Vector2 w0 = new Vector2(l.xy[0], l.xy[1]), w1 = new Vector2(l.xy[l.xy.Length - 2], l.xy[l.xy.Length - 1]);
            if ((Vector2.Distance(a, w0) < 0.3f && Vector2.Distance(b, w1) < 0.3f) || (Vector2.Distance(a, w1) < 0.3f && Vector2.Distance(b, w0) < 0.3f))
                return true;
        }
        return false;
    }

    // A tag line (multi-level, ISSprOM 512.2) passing within r of p
    static bool NearTag(List<Tag> tags, Vector2 p, float r)
    {
        if (tags == null) return false;
        foreach (Tag t in tags)
            for (int i = 0; i + 1 < t.points.Length; i++)
            {
                Vector2 a = t.points[i], ab = t.points[i + 1] - a;
                float u = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                if (Vector2.Distance(p, a + ab * u) <= r) return true;
            }
        return false;
    }

    // The point half way along a line
    // Every point of a, and the middle of each of its stretches, within 0.5 m of the line b (as TvTown)
    static bool Lies(Vector2[] a, Vector2[] b)
    {
        var pts = new List<Vector2>(a);
        for (int q = 0; q + 1 < a.Length; q++) pts.Add((a[q] + a[q + 1]) / 2f);
        foreach (Vector2 p in pts)
        {
            float best = float.MaxValue;
            for (int q = 0; q + 1 < b.Length; q++)
            {
                Vector2 ab = b[q + 1] - b[q];
                float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - b[q], ab) / ab.sqrMagnitude) : 0f;
                best = Mathf.Min(best, Vector2.Distance(p, b[q] + ab * t));
            }
            if (best > 0.5f) return false;
        }
        return true;
    }

    static bool InOutline(List<Vector2> ring, float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            Vector2 a = ring[i], b = ring[j];
            if ((a.y > y) != (b.y > y) && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }

    // A side drawn in pieces that lie over each other or meet end to end is one line, as in the 3D town (TvTown.JoinPieces)
    static void JoinPieces(List<(Vector2 from, Vector2 to)> sides)
    {
        var lines = new List<float[]>(sides.Count);
        foreach (var s in sides) lines.Add(new[] { s.from.x, s.from.y, s.to.x, s.to.y });
        TvTown.JoinPieces(lines);
        if (lines.Count == sides.Count) return;
        sides.Clear();
        foreach (float[] c in lines) sides.Add((new Vector2(c[0], c[1]), new Vector2(c[2], c[3])));
    }

    // The two side lines of a tunnel (or a bridge) run side by side, a few metres apart
    // brackets: a forest map's tunnel (ISOM 512), drawn as two short brackets on either side of the road above it
    // multiLevel: a multi-level sprint map, where a lone dashed line longer than LoneMax is the edge of something
    // overhead, not a tunnel (elsewhere lone lines keep their 3 m way: Bergen's X-shaped underpass is four lone curves)
    const float LoneMax = 12f;

    static void Pair(List<(Vector2 from, Vector2 to)> sides, bool walls, List<Tunnel> tunnels, bool brackets, bool multiLevel)
    {
        bool[] used = new bool[sides.Count];
        for (int i = 0; i < sides.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            Vector2 a1 = sides[i].from, a2 = sides[i].to;
            Vector2 mid = (a1 + a2) / 2f;
            float length = Vector2.Distance(a1, a2);
            int best = -1;
            float bestDistance = Mathf.Min(15f, Mathf.Max(4f, length * 0.8f));
            // A forest map (ISOM 512) draws the two short brackets on either side of the road the tunnel goes under, as
            // far apart as the road is wide, often further than they are long (2026-11-20, Illern: 7 m brackets 21 m
            // apart): look up to 30 m away for a bracket running the same way, straight across from this one
            if (brackets) bestDistance = 30f;
            // A wide underpass has its side lines further apart than that (2026-11-25, Bergen: 16 m side lines 15 m
            // apart): two lines running the same way, mostly side by side, up to wideMax apart
            float wideMax = Mathf.Min(25f, Mathf.Max(4f, length * 1.2f));
            float bestScore = float.MaxValue;
            Vector2 way = (a2 - a1).normalized;
            for (int j = 0; j < sides.Count; j++)
            {
                if (used[j]) continue;
                Vector2 otherMid = (sides[j].from + sides[j].to) / 2f;
                float d = Vector2.Distance(mid, otherMid);
                float score = float.MaxValue;
                if (brackets)
                {
                    Vector2 other = (sides[j].to - sides[j].from).normalized;
                    if (Mathf.Abs(Vector2.Dot(way, other)) < 0.7f) continue;
                    if (d > 0.01f && Mathf.Abs(Vector2.Dot(way, (otherMid - mid) / d)) > 0.75f) continue;
                    if (d < bestDistance) score = d;
                }
                else if (d < bestDistance)
                {
                    // Two side lines (or two mouths) of one tunnel run the same way (2026-12-03, Ängaryd: a short line
                    // at the side of an underpass was paired with the long mouth line at right angles to it, and the
                    // way ran sideways out of the underpass onto the level above)
                    Vector2 other = sides[j].to - sides[j].from;
                    if (!walls || other.sqrMagnitude < 0.01f || Mathf.Abs(Vector2.Dot(way, other.normalized)) >= 0.7f) score = d;
                }
                else if (length <= 30f && SideBySide(sides[i], sides[j], out float apart) && apart <= wideMax)
                {
                    // (only short lines of about the same length: the two edges of a roof along a street are not a tunnel)
                    float otherLength = Vector2.Distance(sides[j].from, sides[j].to);
                    if (otherLength <= 30f && Mathf.Min(length, otherLength) >= 0.7f * Mathf.Max(length, otherLength))
                        score = bestDistance + apart;   // after any pair the plain rule finds
                }
                if (score < bestScore) { bestScore = score; best = j; }
            }
            Tunnel tunnel = new Tunnel { a1 = a1, a2 = a2, walls = walls, across = brackets };
            if (best >= 0)
            {
                used[best] = true;
                Vector2 b1 = sides[best].from, b2 = sides[best].to;
                if (Vector2.Distance(a1, b1) + Vector2.Distance(a2, b2) > Vector2.Distance(a1, b2) + Vector2.Distance(a2, b1))
                {
                    Vector2 t = b1; b1 = b2; b2 = t;
                }
                tunnel.b1 = b1;
                tunnel.b2 = b2;
            }
            else
            {
                // A long lone dashed line on a sprint map is the edge of a roof or a deck overhead (2026-11-25, ML
                // test: a 70 m line along an arcade): a 3 m way along it ran through the walls beside it
                if (multiLevel && length > LoneMax) continue;
                // Only one line: a 3 m wide way along it
                tunnel.across = false;
                tunnel.lone = walls && !brackets;
                tunnel.single = !walls;
                Vector2 across = Vector2.Perpendicular((a2 - a1).normalized) * 1.5f;
                tunnel.a1 = a1 + across; tunnel.a2 = a2 + across;
                tunnel.b1 = a1 - across; tunnel.b2 = a2 - across;
            }
            tunnels.Add(tunnel);
        }
    }

    // A tag line with pillars behind it (on the covered side, away from its triangles) is the edge of a deck that stands
    // on them: the map draws the ground under the deck, pillars and all, so the runner is on the lower level on both
    // sides of the line and runs straight through under it (2026-12-22, Anders on the ML test map: the elevated road
    // along Genoa's harbour stood as a wall across the town, and no leg could go under it). A deck without pillars drawn
    // is a bridge whose top is the map's own ground (2878,1511): its tags stay level edges.
    const float PillarBehind = 20f;     // m: a pillar at most this far behind the line, beside it

    static int DropOverhead(MapDefinition map, List<Tag> tags)
    {
        if (tags.Count == 0 || string.IsNullOrEmpty(map.pointsPath)) return 0;
        var pillars = new List<Vector2>();
        try
        {
            MapFeatures features = MapFeatures.Load(map.pointsPath);
            if (features == null) return 0;
            var isPillar = new bool[features.LayerCount];
            for (int l = 0; l < isPillar.Length; l++)
            {
                string layer = features.LayerName(l).ToLowerInvariant();
                isPillar[l] = layer.StartsWith("522") || layer.Contains("pillar");
            }
            for (int f = 0; f < features.Count; f++)
                if (isPillar[features.LayerIndex(f)] && features.KindOf(f) == MapFeatures.Kind.Point && features.PartEnd(f) > features.FirstPart(f))
                    pillars.Add(features.At(features.PartStart(features.FirstPart(f))));
        }
        catch (Exception e)
        {
            Debug.LogWarning("Tunnels: could not read " + map.pointsPath + ": " + e.Message);
            return 0;
        }
        return tags.RemoveAll(tag => pillars.Exists(p => Behind(tag, p)));
    }

    // Whether p lies beside the tag line, on its covered side (right of the line), within PillarBehind
    static bool Behind(Tag tag, Vector2 p)
    {
        float nearest = PillarBehind;
        bool behind = false;
        for (int i = 0; i + 1 < tag.points.Length; i++)
        {
            Vector2 a = tag.points[i], ab = tag.points[i + 1] - a;
            float l2 = ab.sqrMagnitude;
            if (l2 < 1e-6f) continue;
            float t = Vector2.Dot(p - a, ab) / l2;
            if (t < 0f || t > 1f) continue;
            float off = (ab.x * (p.y - a.y) - ab.y * (p.x - a.x)) / Mathf.Sqrt(l2);
            if (Mathf.Abs(off) >= nearest) continue;
            nearest = Mathf.Abs(off);
            behind = off < 0f;
        }
        return behind;
    }

    // Tunnel point symbols in pairs, each the nearest other one within PointPairMax: a 3 m way from one to the other
    const float PointPairMax = 40f;

    static void PointTunnels(MapDefinition map, List<Tunnel> tunnels)
    {
        var points = new List<Vector2>();
        try
        {
            MapFeatures features = MapFeatures.Load(map.pointsPath);
            if (features == null) return;
            var isTunnel = new bool[features.LayerCount];
            for (int l = 0; l < isTunnel.Length; l++)
                isTunnel[l] = IsTunnel(features.LayerName(l)) || TvUnderpasses.PointTunnel(features.LayerName(l));
            for (int f = 0; f < features.Count; f++)
            {
                if (!isTunnel[features.LayerIndex(f)] || features.KindOf(f) != MapFeatures.Kind.Point || features.PartEnd(f) == features.FirstPart(f)) continue;
                Vector2 at = features.At(features.PartStart(features.FirstPart(f)));
                // (a symbol drawn twice on the same place is one: the second took another tunnel's mouth; 2026-12-12)
                if (!points.Exists(p => Vector2.Distance(p, at) < 2f)) points.Add(at);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("Tunnels: could not read " + map.pointsPath + ": " + e.Message);
            return;
        }
        bool[] used = new bool[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            if (used[i]) continue;
            int best = -1;
            float bestDistance = PointPairMax;
            for (int j = 0; j < points.Count; j++)
            {
                if (j == i || used[j]) continue;
                float d = Vector2.Distance(points[i], points[j]);
                if (d >= 1f && d < bestDistance) { bestDistance = d; best = j; }
            }
            if (best < 0) continue;
            used[i] = used[best] = true;
            Vector2 a = points[i], b = points[best];
            Vector2 across = Vector2.Perpendicular((b - a).normalized) * 1.5f;
            tunnels.Add(new Tunnel { a1 = a + across, a2 = b + across, b1 = a - across, b2 = b - across, walls = true, mouths = true });
        }
    }

    // Two lines running the same way (within about 30 degrees), side by side for at least half the shorter one;
    // apart = how far the middle of the second is from the first line, straight across
    static bool SideBySide((Vector2 from, Vector2 to) a, (Vector2 from, Vector2 to) b, out float apart)
    {
        apart = float.MaxValue;
        Vector2 da = a.to - a.from, db = b.to - b.from;
        float la = da.magnitude, lb = db.magnitude;
        if (la < 0.5f || lb < 0.5f) return false;
        Vector2 u = da / la;
        if (Mathf.Abs(Vector2.Dot(u, db / lb)) < 0.85f) return false;
        float s0 = Vector2.Dot(b.from - a.from, u), s1 = Vector2.Dot(b.to - a.from, u);
        float overlap = Mathf.Min(la, Mathf.Max(s0, s1)) - Mathf.Max(0f, Mathf.Min(s0, s1));
        if (overlap < 0.5f * Mathf.Min(la, lb)) return false;
        Vector2 n = Vector2.Perpendicular(u);
        apart = Mathf.Abs(Vector2.Dot((b.from + b.to) / 2f - a.from, n));
        return true;
    }

    // ---- Multi-level tags ----

    // A ramp or deck over a passage (2026-12-03, Anders on Ängaryd Sprint: the line could not be drawn straight through
    // under the ramp, along the tags; the two tunnel lines at its mouths were paired as the sides of a tunnel running
    // across the passage, the wrong way). The 2D lines have no tags; the world layer has them (WorldLine.tags, the
    // same line: its ends within 0.3 m). Two tagged lines facing each other, each with its triangles pointing away from
    // the other, are mouths: a tunnel from one to the other through the middle of where they overlap. The other tunnel
    // lines of the same deck (its edges, both ends near a mouth) are no tunnels of their own.
    static void TaggedMouths(MapDefinition map, List<(Vector2 from, Vector2 to)> sides, List<Tag> tags, List<Tunnel> tunnels)
    {
        if (string.IsNullOrEmpty(map.linesPath) || !map.linesPath.EndsWith("lines")) return;
        MapImport.WorldLayer layer = WallLines.LayerOf(map.linesPath.Substring(0, map.linesPath.Length - 5));
        if (layer?.lines == null) return;
        // Each side line's outward direction (where its triangles point), or zero
        int n = sides.Count;
        var outward = new Vector2[n];
        int tagged = 0;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = sides[i].from, b = sides[i].to;
            foreach (MapImport.WorldLine l in layer.lines)
            {
                if (l.kind != MapImport.WorldLineKind.Bridge || l.tags == 0 || l.xy == null || l.xy.Length < 4) continue;
                Vector2 w0 = new Vector2(l.xy[0], l.xy[1]), w1 = new Vector2(l.xy[l.xy.Length - 2], l.xy[l.xy.Length - 1]);
                bool same = Vector2.Distance(a, w0) < 0.3f && Vector2.Distance(b, w1) < 0.3f;
                bool turned = Vector2.Distance(a, w1) < 0.3f && Vector2.Distance(b, w0) < 0.3f;
                if (!same && !turned) continue;
                int side = same ? l.tags : -l.tags;      // +1 right of a->b, -1 left
                Vector2 u = (b - a).normalized;
                outward[i] = side > 0 ? new Vector2(u.y, -u.x) : new Vector2(-u.y, u.x);
                tagged++;
                break;
            }
        }
        if (tagged < 2) return;
        var used = new bool[n];
        var mouths = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (used[i] || outward[i] == Vector2.zero) continue;
            Vector2 a0 = sides[i].from, a1 = sides[i].to, am = (a0 + a1) / 2f;
            int best = -1;
            float bestApart = 40f;
            for (int j = 0; j < n; j++)
            {
                if (j == i || used[j] || outward[j] == Vector2.zero) continue;
                if (Vector2.Dot(outward[i], outward[j]) > -0.85f) continue;
                Vector2 bm = (sides[j].from + sides[j].to) / 2f;
                float apart = -Vector2.Dot(bm - am, outward[i]), back = -Vector2.Dot(am - bm, outward[j]);
                if (apart < 1.5f || back < 1.5f || apart >= bestApart) continue;
                Vector2 u = new Vector2(-outward[i].y, outward[i].x);
                float p0 = Vector2.Dot(a0, u), p1 = Vector2.Dot(a1, u), q0 = Vector2.Dot(sides[j].from, u), q1 = Vector2.Dot(sides[j].to, u);
                float lo = Mathf.Max(Mathf.Min(p0, p1), Mathf.Min(q0, q1)), hi = Mathf.Min(Mathf.Max(p0, p1), Mathf.Max(q0, q1));
                if (hi - lo < 0.8f) continue;
                best = j;
                bestApart = apart;
            }
            if (best < 0) continue;
            used[i] = used[best] = true;
            mouths.Add(i);
            mouths.Add(best);
            // The passage through the middle of the overlap, at least 3 m wide
            Vector2 across = new Vector2(-outward[i].y, outward[i].x);
            float pa0 = Vector2.Dot(sides[i].from, across), pa1 = Vector2.Dot(sides[i].to, across);
            float pb0 = Vector2.Dot(sides[best].from, across), pb1 = Vector2.Dot(sides[best].to, across);
            // Where the two mouths overlap, and on to a house just beside it (2026-12-04, Anders: a line drawn from the
            // deck above went out sideways past the passage, through the gap left before the house, down to the ground
            // below; the 3D deck the same, TvTown.MakeDeck)
            float olo = Mathf.Max(Mathf.Min(pa0, pa1), Mathf.Min(pb0, pb1)), ohi = Mathf.Min(Mathf.Max(pa0, pa1), Mathf.Max(pb0, pb1));
            {
                Vector2 ma = (sides[i].from + sides[i].to) / 2f, mb = (sides[best].from + sides[best].to) / 2f;
                float c0 = Vector2.Dot((ma + mb) / 2f, across);
                float ExtendTo(float edge, float sign)
                {
                    // To the house's outline where the map has one (its cells stand up to a cell off it)
                    var dists = new List<float>();
                    foreach (float f in new[] { 0.25f, 0.5f, 0.75f })
                    {
                        Vector2 m = Vector2.Lerp(ma, mb, f);
                        Vector2 q = m + across * (edge - Vector2.Dot(m, across));
                        float t = RayToHouse(layer, q, across * sign, 2.6f);
                        if (t >= 0f) dists.Add(t);
                    }
                    if (dists.Count >= 2) { dists.Sort(); return edge + sign * dists[dists.Count / 2]; }
                    for (float st = 0.25f; st <= 2.6f; st += 0.25f)
                    {
                        float along = edge + sign * st;
                        int hits = 0;
                        foreach (float f in new[] { 0.25f, 0.5f, 0.75f })
                        {
                            Vector2 m = Vector2.Lerp(ma, mb, f);
                            Vector2 q = m + across * (along - Vector2.Dot(m, across));
                            if ((layer.At(q.x, q.y) & MapImport.WorldCell.BaseMask) == MapImport.WorldCell.Building) hits++;
                        }
                        if (hits >= 2) return along - sign * 0.25f;
                    }
                    return edge;
                }
                if (ohi > c0) ohi = ExtendTo(ohi, 1f);
                if (olo < c0) olo = ExtendTo(olo, -1f);
            }
            float mid = (olo + ohi) / 2f, half = Mathf.Max(3f, ohi - olo) / 2f;
            Vector2 OnLine((Vector2 from, Vector2 to) c)
            {
                float c0 = Vector2.Dot(c.from, across), c1 = Vector2.Dot(c.to, across);
                float f = Mathf.Abs(c1 - c0) > 1e-4f ? (mid - c0) / (c1 - c0) : 0.5f;
                return Vector2.Lerp(c.from, c.to, f);
            }
            Vector2 pa = OnLine(sides[i]), pb = OnLine(sides[best]);
            Vector2 dir = (pb - pa).normalized * 1.5f;
            tunnels.Add(new Tunnel { a1 = pa - across * half - dir, a2 = pb - across * half + dir, b1 = pa + across * half - dir, b2 = pb + across * half + dir,
                                     walls = true, tagged = true, deck = true });
        }
        if (mouths.Count == 0) return;
        // The mouth lines are level edges (closed, the tunnel opens its own way through them); the deck's other lines go
        var drop = new bool[n];
        foreach (int i in mouths)
        {
            drop[i] = true;
            Vector2 a = sides[i].from, b = sides[i].to;
            if (outward[i] != Vector2.zero && Vector2.Dot(new Vector2(-(b - a).y, (b - a).x), outward[i]) < 0f) { Vector2 t = a; a = b; b = t; }
            tags.Add(new Tag { from = a, to = b, points = new[] { a, b }, mouth = true });
        }
        for (int k = 0; k < n; k++)
        {
            if (drop[k]) continue;
            bool NearMouth(Vector2 p)
            {
                foreach (int i in mouths)
                    if (Vector2.Distance(Nearest(sides[i].from, sides[i].to, p), p) <= 2.5f) return true;
                return false;
            }
            if (NearMouth(sides[k].from) && NearMouth(sides[k].to)) drop[k] = true;
        }
        for (int k = n - 1; k >= 0; k--) if (drop[k]) sides.RemoveAt(k);
    }

    // How far from p going dir the first house outline of the map is, up to max metres (-1: none)
    static float RayToHouse(MapImport.WorldLayer layer, Vector2 p, Vector2 dir, float max)
    {
        float best = -1f;
        if (layer?.areas == null) return best;
        foreach (MapImport.WorldArea ar in layer.areas)
        {
            if (ar.kind != MapImport.WorldAreaKind.House || ar.xy == null || ar.xy.Length < 6) continue;
            if (p.x < ar.minE - max || p.x > ar.maxE + max || p.y < ar.minN - max || p.y > ar.maxN + max) continue;
            float[] xy = ar.xy;
            int n = xy.Length / 2;
            for (int k = 0; k < n; k++)
            {
                Vector2 a = new Vector2(xy[2 * k], xy[2 * k + 1]), b = new Vector2(xy[2 * ((k + 1) % n)], xy[2 * ((k + 1) % n) + 1]);
                Vector2 e = b - a;
                float den = dir.x * e.y - dir.y * e.x;
                if (Mathf.Abs(den) < 1e-6f) continue;
                float t = ((a.x - p.x) * e.y - (a.y - p.y) * e.x) / den, u = ((a.x - p.x) * dir.y - (a.y - p.y) * dir.x) / den;
                if (t < 0f || t > max || u < 0f || u > 1f) continue;
                if (best < 0f || t < best) best = t;
            }
        }
        return best;
    }

    // Tag lines at the ends of a tunnel are its mouths: the tunnel gets the way right through them. Tag lines facing
    // each other across a covered passage (no dashed side lines) make a tunnel of their own.
    static void TagTunnels(List<Tunnel> tunnels, List<Tag> tags)
    {
        deckEdges = 0;
        for (int i = 0; i < tunnels.Count; i++)
        {
            Tunnel t = tunnels[i];
            if (!t.walls || t.a1 == t.b1) continue;
            bool first = MouthAt(tags, t.a1, t.b1, t.a2 - t.a1, out float pastFirst);
            bool last = MouthAt(tags, t.a2, t.b2, t.a1 - t.a2, out float pastLast);
            // An end in a gap between two tag lines that go on along the same edge (the edge of a deck the tunnel
            // goes under): that is a mouth too, so the way reaches past the deck's edge. Without it the way stopped
            // on the deck's edge and who came out of it stood on the deck (ML test 2876,1511, 2026-12-21: from under
            // the bridge up onto it)
            if (!first && GapMouth(tags, (t.a1 + t.b1) / 2f)) first = true;
            if (!last && GapMouth(tags, (t.a2 + t.b2) / 2f)) last = true;
            if (!first && !last) continue;
            t.tagged = true;
            // Reach a little past the tags, so the way goes right through the cells they close
            Vector2 dir = ((t.a2 + t.b2) - (t.a1 + t.b1)).normalized;
            float reach = 1.5f;
            if (first) { t.a1 -= dir * (pastFirst + reach); t.b1 -= dir * (pastFirst + reach); }
            if (last) { t.a2 += dir * (pastLast + reach); t.b2 += dir * (pastLast + reach); }
            tunnels[i] = t;
        }

        // Two tag lines facing each other: each with its triangles pointing away from the other
        for (int i = 0; i < tags.Count; i++)
        {
            Tag a = tags[i];
            if (a.mouth) continue;
            float la = Vector2.Distance(a.from, a.to);
            if (la < 1.5f || la > 40f) continue;
            Vector2 ua = (a.to - a.from) / la;
            Vector2 outA = Vector2.Perpendicular(ua);   // left of the line: where its triangles point
            Vector2 midA = (a.from + a.to) / 2f;
            int best = -1;
            float bestApart = 60f;
            for (int j = 0; j < tags.Count; j++)
            {
                if (j == i || tags[j].mouth) continue;
                Tag b = tags[j];
                float lb = Vector2.Distance(b.from, b.to);
                if (lb < 1.5f || lb > 40f || Mathf.Min(la, lb) < 0.5f * Mathf.Max(la, lb)) continue;
                if (!SideBySide((a.from, a.to), (b.from, b.to), out float apart) || apart < 2f || apart >= bestApart) continue;
                Vector2 midB = (b.from + b.to) / 2f;
                Vector2 ub = (b.to - b.from) / lb;
                // b lies behind a (opposite to a's triangles), and b's triangles point away from a
                if (Vector2.Dot(midB - midA, outA) > -1f) continue;
                if (Vector2.Dot(midA - midB, Vector2.Perpendicular(ub)) > -1f) continue;
                best = j;
                bestApart = apart;
            }
            if (best < 0) continue;
            // Both lines go on along the same line past a short gap: they are the two edges of a deck or a bridge
            // with the road running along between them, not the mouths of a passage under it (ML test 2880,1510,
            // Anders 2026-12-21: the road on the bridge is the top level; ways made across the bridge from one edge
            // to the other opened holes in its edges, and the route came up onto the bridge from under it)
            if (GoesOn(tags, i) && GoesOn(tags, best))
            {
                deckEdges++;
                continue;
            }
            Tag other = tags[best];
            Vector2 b1 = other.from, b2 = other.to;
            if (Vector2.Distance(a.from, b1) > Vector2.Distance(a.from, b2)) { Vector2 s = b1; b1 = b2; b2 = s; }
            // The way runs from tag a to tag b: side line one from a.from to b1, side line two from a.to to b2
            Vector2 a1 = a.from, a2 = a.to;
            if (a.bridge && other.bridge)
            {
                // (under a bridge straight across it: its two sides seldom begin and end right across from each other)
                float s0 = Mathf.Max(0f, Vector2.Dot(b1 - a.from, ua)), s1 = Mathf.Min(la, Vector2.Dot(b2 - a.from, ua));
                if (s1 - s0 > 0.75f * la)
                {
                    Vector2 From(Vector2 p, Vector2 q, float s)
                    {
                        float ps = Vector2.Dot(p - a.from, ua), qs = Vector2.Dot(q - a.from, ua);
                        return Vector2.LerpUnclamped(p, q, (s - ps) / (qs - ps));
                    }
                    a1 = a.from + ua * s0; a2 = a.from + ua * s1;
                    Vector2 c1 = From(b1, b2, s0), c2 = From(b1, b2, s1);
                    b1 = c1; b2 = c2;
                }
            }
            Vector2 dir = ((b1 + b2) - (a1 + a2)).normalized * 1.5f;
            tunnels.Add(new Tunnel { a1 = a1 - dir, a2 = b1 + dir, b1 = a2 - dir, b2 = b2 + dir, walls = true, tagged = true, bridge = a.bridge && other.bridge });
            a.mouth = true;
            other.mouth = true;
            tags[i] = a;
            tags[best] = other;
        }
    }

    // Whether the ends of two tag lines lie close to this point (on either side of it): a tunnel's end in the gap
    // between them
    static bool GapMouth(List<Tag> tags, Vector2 end)
    {
        int near = 0;
        foreach (Tag tag in tags)
            if (Vector2.Distance(tag.from, end) < GapMouthMeters || Vector2.Distance(tag.to, end) < GapMouthMeters) near++;
        return near >= 2;
    }

    const float GapMouthMeters = 3f;

    static int deckEdges;   // facing tag lines left as the edges of a deck (GoesOn), for the log

    // Whether another tag line goes on from one of this one's ends along the same line (within GoOnGap, its direction
    // within 15 degrees and off the line by at most 1 m)
    static bool GoesOn(List<Tag> tags, int i)
    {
        Tag a = tags[i];
        float la = Vector2.Distance(a.from, a.to);
        if (la < 0.01f) return false;
        Vector2 u = (a.to - a.from) / la;
        for (int j = 0; j < tags.Count; j++)
        {
            if (j == i) continue;
            Tag b = tags[j];
            float lb = Vector2.Distance(b.from, b.to);
            if (lb < 1.5f) continue;
            Vector2 v = (b.to - b.from) / lb;
            if (Mathf.Abs(Vector2.Dot(u, v)) < 0.966f) continue;
            float gap = Mathf.Min(Mathf.Min(Vector2.Distance(a.from, b.from), Vector2.Distance(a.from, b.to)),
                                  Mathf.Min(Vector2.Distance(a.to, b.from), Vector2.Distance(a.to, b.to)));
            if (gap > GoOnGap) continue;
            // On the same line: b's middle off a's line by at most 1 m, and beyond a's end, not beside it
            Vector2 mid = (b.from + b.to) / 2f - a.from;
            float off = Mathf.Abs(mid.x * u.y - mid.y * u.x);
            float along = Vector2.Dot(mid, u);
            if (off > 1f || (along > 0f && along < la)) continue;
            return true;
        }
        return false;
    }

    const float GoOnGap = 4f;

    // A tag line across the end of a tunnel (from side line point p to side line point q, the tunnel going on
    // 'inward' from there). past = how far beyond the end, outward, the tag line lies.
    static bool MouthAt(List<Tag> tags, Vector2 p, Vector2 q, Vector2 inward, out float past)
    {
        past = 0f;
        Vector2 end = (p + q) / 2f;
        float width = Vector2.Distance(p, q);
        Vector2 across = width > 0.01f ? (q - p) / width : Vector2.zero;
        Vector2 inDir = inward.normalized;
        for (int i = 0; i < tags.Count; i++)
        {
            Tag tag = tags[i];
            float length = Vector2.Distance(tag.from, tag.to);
            if (length < 0.5f || length > Mathf.Max(8f, width * 3f)) continue;
            Vector2 u = (tag.to - tag.from) / length;
            if (across != Vector2.zero && Mathf.Abs(Vector2.Dot(u, across)) < 0.7f) continue;
            // Its nearest point to the end of the tunnel, close beside it
            Vector2 near = Nearest(tag.from, tag.to, end);
            float off = Vector2.Distance(near, end);
            if (off > Mathf.Max(3f, width * 0.6f)) continue;
            float outward = -Vector2.Dot((tag.from + tag.to) / 2f - end, inDir);
            if (outward < -3f) continue;   // well inside the tunnel: not its end
            past = Mathf.Max(past, outward);
            tag.mouth = true;
            tags[i] = tag;
            return true;
        }
        return false;
    }

    static Vector2 Nearest(Vector2 a, Vector2 b, Vector2 p)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return a + ab * t;
    }

    // Every cell a tag line runs through is closed (a level edge: no stepping off it, no jumping down), but not where
    // stairs cross it. A tunnel's mouth is opened again by Open, as the tunnel's own way.
    static int CloseTags(MapDefinition map, float[,] speed, List<Tag> tags, HashSet<Vector2Int> shutCells,
        Dictionary<Vector2Int, (Vector2, Vector2)> lineOf)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        HashSet<Vector2Int> stairCells = new HashSet<Vector2Int>();
        if (stairsCache.TryGetValue(map.linesPath, out List<Vector2[]> stairs))
        {
            foreach (Vector2[] line in stairs)
                for (int i = 0; i + 1 < line.Length; i++) Cover(CellF(map, cols, rows, line[i]), CellF(map, cols, rows, line[i + 1]), stairCells);
        }
        HashSet<Vector2Int> cells = new HashSet<Vector2Int>();
        // Each cell also keeps the piece of tag line nearest its middle: which side of the level edge a step is on
        var bit = new HashSet<Vector2Int>();
        var nearest = new Dictionary<Vector2Int, float>();
        foreach (Tag tag in tags)
            for (int i = 0; i + 1 < tag.points.Length; i++)
            {
                Vector2 a = CellF(map, cols, rows, tag.points[i]), b = CellF(map, cols, rows, tag.points[i + 1]);
                bit.Clear();
                Cover(a, b, bit);
                foreach (Vector2Int c in bit)
                {
                    cells.Add(c);
                    float d = DistanceToSegment(new Vector2(c.x + 0.5f, c.y + 0.5f), a, b);
                    if (nearest.TryGetValue(c, out float was) && was <= d) continue;
                    nearest[c] = d;
                    lineOf[c] = (a, b);
                }
            }
        int shut = 0;
        foreach (Vector2Int c in cells)
        {
            if (c.x < 0 || c.y < 0 || c.x >= cols || c.y >= rows || stairCells.Contains(c)) continue;
            if (speed[c.y, c.x] <= 0.01f) continue;
            speed[c.y, c.x] = 0f;
            shutCells.Add(c);
            shut++;
        }
        return shut;
    }

    // A level edge that stops just short of a wall (2026-12-21, Anders on the ML test map: a route on the street went up
    // onto the bridge through a 0.7 m gap between the end of the deck's tag line and the impassable wall beside it; the
    // only way up is the long way round). Where a wall crosses the tag line carried on TieMeters past its end, the steps
    // across that piece are blocked too, so the edge meets the wall. A wall is a blocked step, between the spots of two
    // cells, so it can lie up to a cell beyond the wall's own line: it is looked for that much further out.
    const float TieMeters = 1.2f;

    static int TieTagEnds(MapDefinition map, float[,] speed, List<Tag> tags)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        GridSteps steps = GridSteps.For(rows, cols);
        if (steps == null) return 0;
        float cell = Mathf.Max(0.5f, map.gridSize);
        float reach = TieMeters / cell, look = reach + 1f;
        Vector2 Spot(int x, int y) => new Vector2(x + 0.5f, y + 0.5f) + steps.Offset(x, y);
        float Side(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        var crossing = new List<(int x, int y, int dx, int dy)>();
        int tied = 0;
        foreach (Tag tag in tags)
        {
            if (tag.points == null || tag.points.Length < 2) continue;
            for (int end = 0; end < 2; end++)
            {
                Vector2 p = CellF(map, cols, rows, end == 0 ? tag.points[0] : tag.points[tag.points.Length - 1]);
                Vector2 before = CellF(map, cols, rows, end == 0 ? tag.points[1] : tag.points[tag.points.Length - 2]);
                Vector2 u = p - before;
                if (u.sqrMagnitude < 1e-6f) continue;
                // Straight on past the end, and right and left of it: any wall (whichever way it goes) or closed ground
                // (a garden, out of bounds) just there is joined to the tag's end, so nobody gets up or down between
                // them (2026-12-21, Anders on the ML test map: a slit between a tag's end and the wall beside it let a
                // route through to the other level). Only at the ends, never along the middle of the tag line.
                u = u.normalized;
                bool any = false;
                foreach (float turn in TieTurns)
                {
                    Vector2 d = Turn(u, turn);
                    if (TieOne(steps, speed, p, p + d * reach, p + d * look, crossing, Spot, Side)) any = true;
                }
                if (any) tied++;
            }
        }
        return tied;
    }
    static readonly float[] TieTurns = { 0f, 90f, -90f };

    // A closed cell right next to the tag's end is most likely the tag line's own (CloseTags): not something to tie to
    static bool TagCell(float[,] speed, int x, int y, Vector2 end) => Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), end) < 0.75f;

    static Vector2 Turn(Vector2 v, float degrees)
    {
        float r = degrees * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
        return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
    }

    // One look from a tag's end: if a wall's blocked step lies within 'far', every open step crossing p..q is blocked
    static bool TieOne(GridSteps steps, float[,] speed, Vector2 p, Vector2 q, Vector2 far, List<(int x, int y, int dx, int dy)> crossing,
                       Func<int, int, Vector2> Spot, Func<Vector2, Vector2, Vector2, float> Side)
    {
        int rows = steps.rows, cols = steps.cols;
        {
            {
                crossing.Clear();
                bool wall = false;
                // Closed ground on the way out to 'far' (not the tag's own closed cells at p) counts as a wall too
                for (float t = 0.25f; t <= 1f && !wall; t += 0.125f)
                {
                    Vector2 c = Vector2.Lerp(p, far, t);
                    int cx = Mathf.FloorToInt(c.x), cy = Mathf.FloorToInt(c.y);
                    if (cx < 0 || cy < 0 || cx >= cols || cy >= rows) continue;
                    if (cx == Mathf.FloorToInt(p.x) && cy == Mathf.FloorToInt(p.y)) continue;
                    if (speed[cy, cx] <= 0.01f && !TagCell(speed, cx, cy, p)) wall = true;
                }
                int x0 = Mathf.FloorToInt(Mathf.Min(p.x, far.x)) - 2, x1 = Mathf.FloorToInt(Mathf.Max(p.x, far.x)) + 2;
                int y0 = Mathf.FloorToInt(Mathf.Min(p.y, far.y)) - 2, y1 = Mathf.FloorToInt(Mathf.Max(p.y, far.y)) + 2;
                for (int y = Mathf.Max(0, y0); y <= Mathf.Min(rows - 1, y1); y++)
                    for (int x = Mathf.Max(0, x0); x <= Mathf.Min(cols - 1, x1); x++)
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0) continue;
                                int tx = x + dx, ty = y + dy;
                                if (tx < 0 || ty < 0 || tx >= cols || ty >= rows) continue;
                                Vector2 a = Spot(x, y), b = Spot(tx, ty);
                                if (steps.Blocked(x, y, dx, dy))
                                {
                                    if (Side(a, b, p) * Side(a, b, far) < 0f && Side(p, far, a) * Side(p, far, b) < 0f) wall = true;
                                }
                                else if (Side(a, b, p) * Side(a, b, q) < 0f && Side(p, q, a) * Side(p, q, b) < 0f) crossing.Add((x, y, dx, dy));
                            }
                if (!wall || crossing.Count == 0) return false;
                foreach (var c in crossing) steps.Block(c.x, c.y, c.dx, c.dy);
                return true;
            }
        }
    }

    static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    // Map metres to cell coordinates (cell (x, y) has its centre at x + 0.5, y + 0.5)
    static Vector2 CellF(MapDefinition map, int cols, int rows, Vector2 p)
    {
        Vector3 w = map.ToWorld(new CoursePoint(p.x, p.y));
        return new Vector2(w.x / map.CellSize + cols / 2f, w.y / map.CellSize + rows / 2f);
    }

    // Every cell a line (in cell coordinates) touches, and on a diagonal step both cells beside it, so nothing slips
    // through at a corner
    static void Cover(Vector2 a, Vector2 b, HashSet<Vector2Int> cells)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) * 4f));
        Vector2Int last = new Vector2Int(int.MinValue, 0);
        for (int s = 0; s <= steps; s++)
        {
            Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
            Vector2Int c = new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y));
            if (c == last) continue;
            if (last.x != int.MinValue && last.x != c.x && last.y != c.y)
            {
                cells.Add(new Vector2Int(last.x, c.y));
                cells.Add(new Vector2Int(c.x, last.y));
            }
            cells.Add(c);
            last = c;
        }
    }

    // ISSprOM 2019-2 has no symbol for it; maps that show several levels draw their own: "Ingresso multilivello",
    // "Multi-level entrance", "Flernivå" ... (SymbolRules.MultiLevelTag)
    static bool IsTag(string layer) => layer.Length >= 3 && MapImport.SymbolRules.MultiLevelTag(layer.ToLowerInvariant());

    // Stairs by name ("Trapp", "Stairway", "Scalette"; ML test: "Step or edge of paved area, narrow stairway"), or a
    // 532 line that is not the edge of a paved area
    static bool IsStairs(string layer)
    {
        string lower = layer.ToLowerInvariant();
        if (lower.Contains("kontur") || lower.Contains("kantlinje")) return false;   // "Konturlinje och trappa", "Trappsteg eller kantlinje": every paved edge of the map
        if (lower.Contains("trapp") || lower.Contains("stair") || lower.Contains("scalett") || lower.Contains("scalinat")) return true;
        return lower.StartsWith("532") && !lower.Contains("kontur") && !lower.Contains("edge") && !lower.Contains("outline");
    }

    static bool IsTunnel(string layer)
    {
        if (layer.Length < 3) return false;
        string lower = layer.ToLowerInvariant();
        bool named = lower.Contains("tunnel") || lower.Contains("genomgång") || lower.Contains("underpass") || lower.Contains("under mark");
        return named && (lower.StartsWith("512") || lower.StartsWith("518") || lower.StartsWith("531") || lower.StartsWith("532"));
    }

    // 512.1 bridge / footbridge (not the tunnel, 512.2)
    static bool IsBridge(string layer)
    {
        if (!layer.StartsWith("512") || IsTunnel(layer) || IsTag(layer)) return false;
        string lower = layer.ToLowerInvariant();
        return !lower.Contains("tunnel") && !lower.Contains("genomgång");
    }

    // Which way a tunnel goes. A sprint map draws its two side lines along it (ISSprOM 512.2); a forest map draws two
    // short brackets across it, one each side of the road above (ISOM 512, the picture in the standard: a path and a
    // stream under a road). Read the wrong way round, the way ran along the road, and a path through the tunnel
    // came in from its side, which the two levels do not allow, so the route could not be drawn through (2026-11-20).
    // The right way is the one with open ground at both ends and closed ground (or the road) in the middle.
    // Sprint maps keep their side lines as they are; forest brackets are turned, unless the ground clearly says the
    // way runs along them (open at both ends that way, not the other).
    static Tunnel Oriented(MapDefinition map, float[,] speed, Tunnel t)
    {
        if (!t.across) return t;
        Tunnel across = new Tunnel { a1 = t.a1, a2 = t.b1, b1 = t.a2, b2 = t.b2, walls = t.walls, tagged = t.tagged, mouths = t.mouths };
        int keep = EndScore(map, speed, t), turn = EndScore(map, speed, across);
        return keep > turn + 1 ? t : across;
    }

    // 2 for each end of the way with ground a runner can stand on just beyond it, and 1 when the middle is closed
    static int EndScore(MapDefinition map, float[,] speed, Tunnel t)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        float metresPerCell = Mathf.Max(0.5f, map.gridSize);
        bool Open(Vector2 p)
        {
            Vector2Int c = map.ToCell(new CoursePoint(p.x, p.y));
            return c.x >= 0 && c.y >= 0 && c.x < cols && c.y < rows && speed[c.y, c.x] > 0.01f;
        }
        Vector2 start = (t.a1 + t.b1) / 2f, end = (t.a2 + t.b2) / 2f;
        Vector2 dir = end - start;
        float length = dir.magnitude;
        if (length < 0.01f) return 0;
        dir /= length;
        int score = 0;
        // Just beyond each end, a cell or two out
        for (int k = 1; k <= 2; k++)
        {
            if (Open(start - dir * metresPerCell * k)) { score += 2; break; }
        }
        for (int k = 1; k <= 2; k++)
        {
            if (Open(end + dir * metresPerCell * k)) { score += 2; break; }
        }
        bool closedInside = false;
        for (int i = 1; i < 8 && !closedInside; i++)
        {
            if (!Open(Vector2.Lerp(start, end, i / 8f))) closedInside = true;
        }
        if (closedInside) score += 1;
        return score;
    }

    // A lone side line on a sprint map with nothing closed under it is the edge of a covered passage below the ground
    // beside it (2026-12-03, Ängaryd: a ramp down between two walls into a short underpass, its far side drawn as one
    // tunnel line with triangles; the runner went in down the ramp and out over that line onto the ground above, a
    // floor higher): when both its ends are at a wall or a house, the steps across it are blocked, reaching on a metre
    // past each end so the gap at the corner is closed too. False (and nothing done) otherwise, when there are closed
    // cells or walls under it (the passage under a house: Open makes it a way) or the map has no walls as lines.
    static bool LevelEdge(MapDefinition map, float[,] speed, Tunnel t)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        GridSteps steps = GridSteps.For(rows, cols);
        if (steps == null) return false;
        float metresPerCell = Mathf.Max(0.5f, map.gridSize);
        Vector2 p = (t.a1 + t.b1) / 2f, q = (t.a2 + t.b2) / 2f;
        float length = Vector2.Distance(p, q);
        if (length < 2f) return false;   // a short mark, often across the mouth of a tunnel beside it
        Vector2 u = (q - p) / length;
        bool Closed(Vector2Int c) => c.x < 0 || c.y < 0 || c.x >= cols || c.y >= rows || speed[c.y, c.x] <= 0.01f;
        Vector2Int Cell(Vector2 m) => map.ToCell(new CoursePoint(m.x, m.y));
        int alongSteps = Mathf.Max(2, Mathf.CeilToInt(length / (metresPerCell * 0.4f)));
        for (int k = 1; k < 4; k++)
        {
            Vector2Int last = new Vector2Int(int.MinValue, 0);
            for (int i = 0; i <= alongSteps; i++)
            {
                Vector2 m = Vector2.Lerp(Vector2.Lerp(t.a1, t.a2, i / (float)alongSteps), Vector2.Lerp(t.b1, t.b2, i / (float)alongSteps), k / 4f);
                Vector2Int c = Cell(m);
                if (Closed(c)) return false;
                // (a wall across it: a tunnel through the wall, Open makes it a way)
                if (last.x != int.MinValue && last != c && Mathf.Abs(c.x - last.x) <= 1 && Mathf.Abs(c.y - last.y) <= 1 && steps.Blocked(last, c)) return false;
                last = c;
            }
        }
        // A wall or a house just past an end: reach on to it
        bool NearWall(Vector2 end)
        {
            Vector2Int c = Cell(end);
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    Vector2Int n = new Vector2Int(c.x + dx, c.y + dy);
                    if (Closed(n)) return true;
                    for (int sy = -1; sy <= 1; sy++)
                        for (int sx = -1; sx <= 1; sx++)
                            if (steps.Blocked(n.x, n.y, sx, sy)) return true;
                }
            return false;
        }
        // Only a line from a wall or a house to another closes anything off (an edge with an open end is walked round
        // anyway; and a road over an underpass runs on past the ends of its side lines)
        if (!NearWall(p - u * metresPerCell * 0.5f) || !NearWall(q + u * metresPerCell * 0.5f)) return false;
        p -= u * 1f;
        q += u * 1f;

        // Every step whose straight line (between where the runners stand in the two cells) crosses the line
        Vector2 cp = CellF(map, cols, rows, p), cq = CellF(map, cols, rows, q);
        Vector2 Spot(int x, int y) => new Vector2(x + 0.5f, y + 0.5f) + steps.Offset(x, y);
        float Side(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        int x0 = Mathf.FloorToInt(Mathf.Min(cp.x, cq.x)) - 2, x1 = Mathf.FloorToInt(Mathf.Max(cp.x, cq.x)) + 2;
        int y0 = Mathf.FloorToInt(Mathf.Min(cp.y, cq.y)) - 2, y1 = Mathf.FloorToInt(Mathf.Max(cp.y, cq.y)) + 2;
        for (int y = Mathf.Max(0, y0); y <= Mathf.Min(rows - 1, y1); y++)
            for (int x = Mathf.Max(0, x0); x <= Mathf.Min(cols - 1, x1); x++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        Vector2 a = Spot(x, y), b = Spot(x + dx, y + dy);
                        if (Side(a, b, cp) * Side(a, b, cq) < 0f && Side(cp, cq, a) * Side(cp, cq, b) < 0f)
                            steps.Block(x, y, dx, dy);
                    }
        return true;
    }

    // Opens the passage and puts up the walls. Returns how many cells were opened.
    static int Open(MapDefinition map, float[,] speed, Tunnel t, TwoLevels levels, HashSet<Vector2Int> tagShut,
        Dictionary<Vector2Int, (Vector2, Vector2)> tagLine)
    {
        int rows = speed.GetLength(0), cols = speed.GetLength(1);
        float metresPerCell = Mathf.Max(0.5f, map.gridSize);
        if (t.b1 != t.b2) t = Oriented(map, speed, t);
        if (t.mouths)
        {
            // Point tunnels reach one cell out past each point, so their mouths are the cells just outside the road
            // they go under, never the road itself
            Vector2 da = (t.a2 - t.a1).normalized * metresPerCell, db = (t.b2 - t.b1).normalized * metresPerCell;
            t.a1 -= da; t.a2 += da; t.b1 -= db; t.b2 += db;
        }
        if (!t.walls)
        {
            // A bridge reaches one cell onto the shore at each end, past the shore line
            Vector2 da = (t.a2 - t.a1).normalized * metresPerCell, db = (t.b2 - t.b1).normalized * metresPerCell;
            t.a1 -= da; t.a2 += da; t.b1 -= db; t.b2 += db;
        }
        float length = Mathf.Max(Vector2.Distance(t.a1, t.a2), Vector2.Distance(t.b1, t.b2));
        float width = Mathf.Max(Vector2.Distance(t.a1, t.b1), Vector2.Distance(t.a2, t.b2));
        int alongSteps = Mathf.Max(2, Mathf.CeilToInt(length / (metresPerCell * 0.4f)));
        int acrossSteps = Mathf.Max(2, Mathf.CeilToInt(width / (metresPerCell * 0.4f)));

        Vector2 At(float along, float across)
        {
            Vector2 a = Vector2.Lerp(t.a1, t.a2, along);
            Vector2 b = Vector2.Lerp(t.b1, t.b2, along);
            return Vector2.LerpUnclamped(a, b, across);
        }
        Vector2Int Cell(Vector2 p) => map.ToCell(new CoursePoint(p.x, p.y));
        bool Inside(Vector2Int c) => c.x >= 0 && c.y >= 0 && c.x < cols && c.y < rows;

        // A tunnel through a house (2026-12-17, Anders on the ML test map: grey and white stripes over a tunnel inside
        // the house's outline are still the house; "man ska inte kunna rita i 2D" over it, only through the tunnel). The
        // map draws the stripes over the house, so the grid has paving there: inside the house's outline, between the
        // tunnel's sides and away from its mouths, the cells are closed, and so the tunnel's own way below only.
        if (t.walls && houseAreas != null && houseAreas.Count > 0)
        {
            for (int k = 1; k < acrossSteps; k++)
            {
                float across = k / (float)acrossSteps;
                if (across < 0.2f || across > 0.8f) continue;
                for (int i = 0; i <= alongSteps; i++)
                {
                    float along = i / (float)alongSteps;
                    if (along * length < 1f || (1f - along) * length < 1f) continue;
                    Vector2 p = At(along, across);
                    if (!InHouse(p)) continue;
                    Vector2Int c = Cell(p);
                    if (Inside(c) && speed[c.y, c.x] > 0.01f) speed[c.y, c.x] = 0f;
                }
            }
        }

        // Where along the tunnel the ground is closed (the fences, walls and the road edges it goes under). On maps
        // with walls as lines (GridSteps, 2026-12-02) a fence or a wall closes no cells: there the steps across it are
        // blocked, and the cells on both sides of it are the way's own (2026-12-03, Anders: no line could be drawn
        // through a tunnel under a road with walls, and with no way found the runner turned up onto the road)
        GridSteps steps = GridSteps.For(rows, cols);
        HashSet<Vector2Int> overWall = new HashSet<Vector2Int>();
        float closedFrom = 2f, closedTo = -1f;
        for (int k = 1; k < acrossSteps; k++)
        {
            Vector2Int last = new Vector2Int(int.MinValue, 0);
            for (int i = 0; i <= alongSteps; i++)
            {
                float along = i / (float)alongSteps;
                Vector2Int c = Cell(At(along, k / (float)acrossSteps));
                if (!Inside(c)) continue;
                bool closed = speed[c.y, c.x] <= 0.01f;
                if (steps != null && last.x != int.MinValue && last != c)
                {
                    // (a diagonal step checked both ways round, as the passage below adds the cell beside it)
                    Vector2Int side = new Vector2Int(last.x, c.y);
                    bool blocked = last.x != c.x && last.y != c.y
                        ? (steps.Blocked(last, side) || steps.Blocked(side, c)) && (steps.Blocked(last, new Vector2Int(c.x, last.y)) || steps.Blocked(new Vector2Int(c.x, last.y), c))
                        : steps.Blocked(last, c);
                    if (blocked)
                    {
                        overWall.Add(last);
                        overWall.Add(c);
                        closed = true;
                    }
                }
                last = c;
                if (!closed) continue;
                closedFrom = Mathf.Min(closedFrom, along);
                closedTo = Mathf.Max(closedTo, along);
            }
        }
        // Nothing closed under it: it is open already. A tunnel from point symbols under an open road still gets its
        // way, with the cells at its two mouths as its own (in at one end, straight through under the road, out at the
        // other; the road over it stays open in the middle)
        if (closedTo < 0f && !t.mouths) return 0;

        // The passage: every cell between the side lines, and on a diagonal step the cell beside it as well, so the
        // way is joined up without cutting corners
        HashSet<Vector2Int> passage = new HashSet<Vector2Int>();
        bool narrow = t.bridge && length - 3f < 4f * metresPerCell;
        for (int k = 0; k <= acrossSteps; k++)
        {
            // (under a deck all of it, to its sides: the deck above has no room beside it to step down to the ground)
            // (under a narrow bridge drawn with triangles too: its own tag lines close it from end to end)
            float across = acrossSteps <= 2 ? 0.5f : narrow ? Mathf.LerpUnclamped(-1.5f / width, 1f + 1.5f / width, k / (float)acrossSteps) : t.deck ? Mathf.Lerp(0.03f, 0.97f, k / (float)acrossSteps) : Mathf.Lerp(0.15f, 0.85f, k / (float)acrossSteps);
            Vector2Int last = new Vector2Int(int.MinValue, 0);
            for (int i = 0; i <= alongSteps; i++)
            {
                Vector2Int c = Cell(At(i / (float)alongSteps, across));
                if (!Inside(c)) continue;
                if (last.x != int.MinValue && last.x != c.x && last.y != c.y) passage.Add(new Vector2Int(last.x, c.y));
                passage.Add(c);
                last = c;
            }
        }

        // The way's own cells (closed before: under the fence, the wall, over the water) and the cells it shares with
        // the ground above or below (the road over a tunnel, the path under a bridge)
        Vector2 CellF(Vector2 p)
        {
            Vector3 w = map.ToWorld(new CoursePoint(p.x, p.y));
            return new Vector2(w.x / map.CellSize + cols / 2f, w.y / map.CellSize + rows / 2f);
        }
        Vector2 from = CellF((t.a1 + t.b1) / 2f), to = CellF((t.a2 + t.b2) / 2f);
        var own = new List<Vector2Int>();
        var shared = new List<Vector2Int>();
        HashSet<Vector2Int> mouthCells = new HashSet<Vector2Int>();
        if (closedTo < 0f)
        {
            for (int k = 1; k < acrossSteps; k++)
            {
                mouthCells.Add(Cell(At(0f, k / (float)acrossSteps)));
                mouthCells.Add(Cell(At(1f, k / (float)acrossSteps)));
            }
            bool middle = false;
            foreach (Vector2Int c in passage) if (!mouthCells.Contains(c) && speed[c.y, c.x] > 0.01f) middle = true;
            if (!middle) return 0;   // too short for the grid: no room for the road between the mouths
        }
        foreach (Vector2Int c in passage)
        {
            if (speed[c.y, c.x] <= 0.01f || overWall.Contains(c) || mouthCells.Contains(c)) own.Add(c);
            else shared.Add(c);
        }
        // What is on top of a tagged way (2026-12-10, Anders on the ML test map: "kolla på att man inte ska kunna rita i
        // tunnlarna om du är på våningen ovanför ... då är det förbjuden mark. Du ska bara kunna rita där bron"; and
        // a line along a road over a covered passage stopped where it touched the road's edge, the tag line). A cell
        // of the way has ground on top a runner can be on when the ground goes on out to both sides of the way, across
        // it: the road over a passage (or the path under a bridge) goes on beyond its sides, a house over a passage has
        // house beside it. The tag line's own cells are then the edge of the road above, not only the mouth below.
        var roofOpen = new List<Vector2Int>();
        var roofShut = new List<Vector2Int>();
        if (t.tagged)
        {
            Vector2 axis = to - from;
            Vector2 sideDir = axis.sqrMagnitude > 1e-6f ? new Vector2(-axis.y, axis.x).normalized : new Vector2(1f, 0f);
            float half = 0f;
            foreach (Vector2Int c in passage) half = Mathf.Max(half, Mathf.Abs(Vector2.Dot(new Vector2(c.x + 0.5f, c.y + 0.5f) - from, sideDir)));
            bool OutTo(Vector2Int c, float dir)
            {
                Vector2 p = new Vector2(c.x + 0.5f, c.y + 0.5f);
                for (float d = 0.5f; d <= 2f * half + 4f; d += 0.5f)
                {
                    Vector2 q = p + sideDir * dir * d;
                    Vector2Int n = new Vector2Int(Mathf.FloorToInt(q.x), Mathf.FloorToInt(q.y));
                    if (!Inside(n)) return false;
                    if (passage.Contains(n) || tagShut.Contains(n)) continue;
                    return speed[n.y, n.x] > 0.01f;
                }
                return false;
            }
            // The bridge itself, between its two sides, whatever lies beyond its ends (a house, a wall beside the stairs)
            Vector2 edge = CellF(t.b1) - CellF(t.a1), over = new Vector2(-edge.y, edge.x).normalized;
            if (Vector2.Dot(axis, over) < 0f) over = -over;
            float reached = 1.5f / metresPerCell * Vector2.Dot(axis.normalized, over), far = Vector2.Dot(axis, over);
            bool OnBridge(Vector2Int c)
            {
                float d = Vector2.Dot(new Vector2(c.x + 0.5f, c.y + 0.5f) - from, over);
                return d > reached - 0.35f && d < far - reached + 0.35f;
            }
            foreach (Vector2Int c in passage)
            {
                if (t.bridge)
                {
                    if (tagShut.Contains(c) && OnBridge(c)) roofOpen.Add(c);
                    continue;
                }
                bool onTop = !overWall.Contains(c) && OutTo(c, 1f) && OutTo(c, -1f);
                bool ownCell = speed[c.y, c.x] <= 0.01f || overWall.Contains(c) || mouthCells.Contains(c);
                if (ownCell) { if (onTop && tagShut.Contains(c)) roofOpen.Add(c); }
                else if (!onTop) roofShut.Add(c);
            }
        }
        // The tag line through such a cell is still the edge between the levels (2026-12-10, Anders on the ML test map:
        // a line drawn on the lower street went up through the tag cell at a bridge's end onto the street beside it,
        // over the wall with triangles, and down again). The ground on top of the way is on the side of the line where
        // the way's middle is: on top a runner may step on and off the cell only on that side.
        var roofEdges = new List<(Vector2Int, Vector2, Vector2)>();
        if (roofOpen.Count > 0)
        {
            Vector2 middle = Vector2.zero;
            int count = 0;
            foreach (Vector2Int c in passage) if (!tagShut.Contains(c)) { middle += new Vector2(c.x + 0.5f, c.y + 0.5f); count++; }
            middle = count > 0 ? middle / count : (from + to) / 2f;
            foreach (Vector2Int c in roofOpen)
            {
                if (!tagShut.Contains(c) || !tagLine.TryGetValue(c, out (Vector2 a, Vector2 b) line)) continue;
                Vector2 along = line.b - line.a;
                if (along.sqrMagnitude < 1e-6f) continue;
                Vector2 inward = new Vector2(-along.y, along.x).normalized;
                float side = Vector2.Dot(middle - line.a, inward);
                if (Mathf.Abs(side) < 0.5f) continue;   // the way's middle on the line itself: no side to keep to
                roofEdges.Add((c, line.a, side > 0f ? inward : -inward));
            }
        }
        // A cell beside a wall over the way is the way's own (so its runners go on under the wall), but on top it is
        // ground like any other, the road up to its edge (2026-12-10, ML test map: a line drawn along a road over a
        // narrow passage stopped as a turn down into it wherever it touched the cell by the road's edge). On top the
        // wall stays shut: the steps through it are the way's only (TwoLevels).
        foreach (Vector2Int c in overWall)
            if (passage.Contains(c) && speed[c.y, c.x] > 0.01f && !mouthCells.Contains(c) && !roofOpen.Contains(c)) roofOpen.Add(c);
        int opened = 0;
        foreach (Vector2Int c in own)
        {
            if (speed[c.y, c.x] > 0.01f) continue;
            speed[c.y, c.x] = 1.2f;
            opened++;
        }
        // Through the walls it goes under: the steps between its cells are open (TwoLevels keeps the road above out of
        // the way's own cells, and the way's runners in it)
        var underOnly = new List<(Vector2Int, Vector2Int)>();
        if (steps != null && overWall.Count > 0)
        {
            foreach (Vector2Int c in passage)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if ((dx != 0 || dy != 0) && passage.Contains(new Vector2Int(c.x + dx, c.y + dy)) &&
                            (own.Contains(c) || own.Contains(new Vector2Int(c.x + dx, c.y + dy))))
                        {
                            if (steps.Blocked(c, new Vector2Int(c.x + dx, c.y + dy))) underOnly.Add((c, new Vector2Int(c.x + dx, c.y + dy)));
                            steps.Open(c.x, c.y, dx, dy);
                        }
                    }
        }
        levels.Add(from, to, own, shared, t.tagged, roofOpen, roofShut, underOnly, roofEdges, t.walls, t.bridge);
        return opened;
    }
}
