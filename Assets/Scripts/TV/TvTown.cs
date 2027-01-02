using System;
using System.Collections.Generic;
using System.Globalization;
using MapImport;

// The town of a sprint map in the run-yourself 3D world (2026-11-20, Anders: the sprint maps as a real town, a
// Swedish one or an old stone town of southern Europe, chosen with the map's terrain look). Worked out once for the
// whole map when the race loads, so every piece of the world agrees:
//  - which house is the church and which the town hall (Anders left it to the game: the church is a long house with
//    green or open land round it, the town hall a big house (at most 1500 m²) on the largest paved square);
//  - the bridges, tunnels, stairs and canopies, read from the map's lines (lines.json), which the world layer does
//    not keep.
// Plain C#, made on a background thread.
public partial class TvTown
{
    public TvCityShapes.Style style;
    // A building cell of the church and of the town hall (game coordinates); NaN when the map has none
    public double churchE = double.NaN, churchN = double.NaN, hallE = double.NaN, hallN = double.NaN;
    // Lines as e0, n0, e1, n1, ... in the game's coordinates; width: metres across (0 = not given)
    public readonly List<float[]> bridges = new List<float[]>(), tunnels = new List<float[]>(), stairs = new List<float[]>();
    public readonly List<float> stairWidths = new List<float>();
    public readonly List<int> stairFlags = new List<int>();      // TvBridges.Spiral; shorter than the list of stairs: 0
    // Metres between the two side lines of each bridge and tunnel (0 = drawn as one line)
    public readonly List<float> bridgeWidths = new List<float>(), tunnelWidths = new List<float>();
    // Per tunnel: TunnelSunk (the way under is dug down, the street over it keeps its height), else 0
    public readonly List<int> tunnelFlags = new List<int>();
    public const int TunnelSunk = 1;
    public const int TunnelHallGap = 2;     // an entrance of an underpass hall; the hall's index in halls << 8
    // A tunnel whose mouths are multi-level tags (MultiLevel: two tags facing each other, or a tunnel reaching out
    // through a tag): the way under a bridge or deck, its roof the street up on the bridge (TvWorldBuilderBridgeDecks)
    public const int TunnelTagged = 4;
    readonly HashSet<float[]> taggedTunnels = new HashSet<float[]>();

    // An underpass hall (UnderpassRings): its floor dug down a storey under the street, which runs on over its roof
    public class Hall
    {
        public float[] ring;                            // its outline, closed, the game's map coordinates
        public float cx, cz;                            // its middle
        public readonly List<float[]> walls = new List<float[]>();     // the map's arcs: its walls
        public readonly List<float[]> gaps = new List<float[]>();      // its entrances: middle x, z, width, out x, z
        // Over 0: a floor under a raised part (RunTownFloors.Under), this far under its top, level with the ground outside its
        // openings: nothing is dug, and no ramps
        public float rise;
        public float[][] street;                        // (its sides with the floor's level outside too)
        public float[][] free;                          // (its sides where one runs on over them on top)
        // Under the end of a street, its entrance a bridge's edge with the lower road straight outside (DashedRooms): the
        // street over it is measured in from that edge, where the ground drops
        public bool underStreet;
    }
    public readonly List<Hall> halls = new List<Hall>();
    // Even places with sharp edges (RunTownFloors.Plates): the outline, and a point in it whose landing (TvLanding) has the height
    public readonly List<(float[] ring, float e, float n)> plates = new List<(float[] ring, float e, float n)>();
    // A deck's edge with a railing of its own over a wall down to the street (RunTownFloors.Edges): e, n, e, n
    public readonly List<float[]> deckEdges = new List<float[]>();
    // Per bridge: TvBridges.Wood, Fenced, OverWater (0 for the map's own bridges: concrete with railings)
    public readonly List<int> bridgeFlags = new List<int>();
    // Multi-level tag lines ("Ingresso multilivello", 2026-11-25): the edges of a lower level, triangles on the left
    public readonly List<float[]> tags = new List<float[]>();
    // Outlines of canopies (roofs on posts, and passages under houses), closed
    public readonly List<float[]> canopies = new List<float[]>();
    // Covered passages with their mouths drawn as tag lines (MouthPairs): the deck over each, and a ramp up to it
    public readonly List<Deck> decks = new List<Deck>();
    // The map's contour interval (metres): how much a flight of stairs takes at most between two contours (0: not known)
    public float contourInterval;
    // The gardens and out-of-bounds areas as the map draws them (null on maps built before 2026-11-23: then the
    // straightened borders of the cells)
    public TvGardens gardens;

    // The same town with the style of another terrain look (the look can change in Edit map)
    public TvTown WithLook(TerrainLook look)
    {
        var t = (TvTown)MemberwiseClone();
        t.style = look != null && look.town == TerrainLook.OldStone ? TvCityShapes.Style.OldStone : TvCityShapes.Style.Swedish;
        return t;
    }

    // The town of a forest map's built-up areas (TvSuburbs): its style, church, town hall and gardens
    public static TvTown ForSuburbs(WorldLayer layer, TerrainLook look)
    {
        TvTown town = new TvTown().WithLook(look);
        try { town.Landmarks(layer); }
        catch (Exception) { }
        try { town.gardens = TvGardens.Make(layer); }
        catch (Exception) { town.gardens = null; }
        return town;
    }

    public static TvTown Make(WorldLayer layer, byte[] linesJson, TerrainLook look)
    {
        var town = new TvTown { style = look != null && look.town == TerrainLook.OldStone ? TvCityShapes.Style.OldStone : TvCityShapes.Style.Swedish };
        if (layer == null) return town;
        try { town.ReadLines(linesJson); }
        catch (Exception) { }
        try { town.StepFlights(); }
        catch (Exception) { }
        // The buildings' own area borders count as their outlines too (2026-11-26, Anders: some houses still had
        // zigzag walls). Only maps whose buildings have separate 521 outline lines had straight walls; a map drawing its
        // buildings as plain areas (Bergen, Oslo) had nothing for the walls to stand on. Kept by the world layer since
        // RulesVersion 10: a sprint map built before needs one save in Edit map.
        try
        {
            if (layer.areas != null)
                foreach (WorldArea a in layer.areas)
                    if (a.kind == WorldAreaKind.House && a.xy != null && a.xy.Length >= 6)
                    {
                        var xy = new float[a.xy.Length + 2];
                        Array.Copy(a.xy, xy, a.xy.Length);
                        xy[a.xy.Length] = a.xy[0];
                        xy[a.xy.Length + 1] = a.xy[1];
                        town.houseEdges.Add(xy);
                    }
        }
        catch (Exception) { }
        try { town.StitchCanopies(); }
        catch (Exception) { }
        // Bridges drawn with triangles along their sides: two levels, a way under them
        try { town.TaggedBridges(layer); }
        catch (Exception e) { UnityEngine.Debug.LogWarning("TvTown: tagged bridges: " + e.Message); }
        // Covered passages whose mouths the map draws with tags (ISSprOM 512.2), before the side lines are paired
        try { town.MouthPairs(layer); }
        catch (Exception) { town.decks.Clear(); }
        // Underpass halls drawn as a ring of dashed arcs (before the side lines are paired)
        List<(float[] xy, float w, int flags)> ringWays = null;
        try { ringWays = town.UnderpassRings(layer); }
        catch (Exception e) { UnityEngine.Debug.LogWarning("TvTown: underpass rings: " + e.Message); }
        // The same drawn as one dashed line all the way round, with a bridge line along its open side (TvTownLoneLines)
        try { ringWays = town.DashedRooms(layer, ringWays); }
        catch (Exception e) { UnityEngine.Debug.LogWarning("TvTown: dashed rooms: " + e.Message); }
        // The floors under a town's raised parts (a garage under a deck)
        try { RunTownFloors.AddUnders(layer, town); }
        catch (Exception e) { UnityEngine.Debug.LogWarning("TvTown: floors under: " + e.Message); }
        try { JoinPieces(town.tunnels); }
        catch (Exception) { }
        var sides = new List<float[]>(town.tunnels);
        var bridgeSides = new List<float[]>(town.bridges);
        try
        {
            PairSides(town.bridges, town.bridgeWidths);
            PairSides(town.tunnels, town.tunnelWidths, true, town.tags.Count > 0 ? (a, b) => town.OpeningBetween(layer, a, b) : (Func<float[], float[], int>)null);
        }
        catch (Exception) { }
        try { town.MultiLevel(layer); }
        catch (Exception) { }
        // Bridge lines and dashed lines left on their own: edges, mouths and abutments, not ways (TvTownLoneLines)
        try { town.LoneLines(layer, bridgeSides, sides); }
        catch (Exception e) { UnityEngine.Debug.LogWarning("TvTown: lone lines: " + e.Message); }
        try { town.DeckRoofs(layer, bridgeSides, sides); }
        catch (Exception e) { UnityEngine.Debug.LogWarning("TvTown: roofs on decks: " + e.Message); }
        // (after MultiLevel: it makes a tunnel between two tags that face each other, and stretches tunnels through their mouths)
        try { town.DropUnderHalls(); }
        catch (Exception) { }
        foreach (Deck d in town.decks)
        {
            town.tunnels.Add(new[] { d.ax, d.az, d.bx, d.bz });
            town.tunnelWidths.Add(d.width);
        }
        while (town.tunnelFlags.Count < town.tunnels.Count) town.tunnelFlags.Add(0);
        for (int i = 0; i < town.tunnels.Count; i++)
            if (town.taggedTunnels.Contains(town.tunnels[i])) town.tunnelFlags[i] |= TunnelTagged;
        town.DropInnerTunnels();
        town.SiblingWidths();
        town.CentreInOpenings();
        town.MouthSkews(sides);
        if (ringWays != null)
            foreach (var r in ringWays)
            {
                town.tunnels.Add(r.xy);
                town.tunnelWidths.Add(r.w);
                town.tunnelFlags.Add(r.flags);
            }
        while (town.bridgeFlags.Count < town.bridges.Count) town.bridgeFlags.Add(0);
        try { town.FindBays(layer); }
        catch (Exception) { town.bays.Clear(); }
        try { town.PathsOverWater(layer); }
        catch (Exception) { }
        try { town.Landmarks(layer); }
        catch (Exception) { }
        try { RevealUnderOutOfBounds(layer); }
        catch (Exception e) { UnityEngine.Debug.LogWarning("TvTown: ground under out-of-bounds: " + e.Message); }
        try { town.gardens = TvGardens.Make(layer); }
        catch (Exception) { town.gardens = null; }
        return town;
    }

    // ---- The ground under the map's out-of-bounds areas ----
    // The import makes every cell of an out-of-bounds area (the purple hatching, a map maker's forbidden area) a
    // garden, so the 3D town showed a green lawn there (2026-12-05, Anders on Bergen: the forbidden road under the
    // bridge is asphalt; "snitslade kanter och sen asfaltmark istället för det gröna"). The ground under it is not
    // kept, so it is taken from the land round the area: each such cell gets the kind of the nearest cell outside
    // that is not a garden, house or water (a road through the area comes out as paving, a park as lawn). Only the
    // olive gardens stay gardens. The runner is still kept out by the 2D race's grid and the area's outline
    // (RunTerrain), and the tape round it shows where it starts (RunWorld.BuildTape).
    static void RevealUnderOutOfBounds(WorldLayer layer)
    {
        if (layer.cells == null || layer.areas == null) return;
        int C = layer.cols, R = layer.rows;
        double cell = layer.cell;
        HousesUnderOutOfBounds(layer);
        var under = new HashSet<int>();
        foreach (WorldArea a in layer.areas)
        {
            if (a == null || a.kind != WorldAreaKind.OutOfBounds || a.hole || a.xy == null || a.xy.Length < 6) continue;
            int c0 = Math.Max(0, (int)Math.Floor((a.minE - layer.minE) / cell)), c1 = Math.Min(C - 1, (int)Math.Floor((a.maxE - layer.minE) / cell));
            int r0 = Math.Max(0, (int)Math.Floor((a.minN - layer.minN) / cell)), r1 = Math.Min(R - 1, (int)Math.Floor((a.maxN - layer.minN) / cell));
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    int k = r * C + c;
                    if ((layer.cells[k] & WorldCell.BaseMask) != WorldCell.Plot) continue;
                    double e = layer.minE + (c + 0.5) * cell, n = layer.minN + (r + 0.5) * cell;
                    if (InsideRing(a.xy, e, n)) under.Add(k);
                }
        }
        if (under.Count == 0) return;
        bool Source(int b) => b != WorldCell.Plot && b != WorldCell.Building && b != WorldCell.Water && b != WorldCell.Impassable;
        // Out from the area's edge, one ring of cells at a time (nearest outside ground first)
        var front = new List<int>();
        foreach (int k in under)
        {
            int c = k % C, r = k / C;
            for (int d = 0; d < 4; d++)
            {
                int nc = c + (d == 0 ? 1 : d == 1 ? -1 : 0), nr = r + (d == 2 ? 1 : d == 3 ? -1 : 0);
                if (nc < 0 || nr < 0 || nc >= C || nr >= R) continue;
                int nk = nr * C + nc;
                if (!under.Contains(nk) && Source(layer.cells[nk] & WorldCell.BaseMask)) { front.Add(k); break; }
            }
        }
        var next = new List<int>();
        // One counter for every cell (2026-12-08): a stackalloc in the loop below took new stack for each cell and
        // overflowed on a big map, and the error was swallowed, so nothing was revealed (Bergen's lawn under the roads)
        int[] count = new int[WorldCell.BaseMask + 1];
        while (front.Count > 0 && under.Count > 0)
        {
            // Each cell of this ring takes the commonest kind among its revealed or outside neighbours
            var set = new List<(int k, byte b)>();
            foreach (int k in front)
            {
                if (!under.Contains(k)) continue;
                int c = k % C, r = k / C;
                Array.Clear(count, 0, count.Length);
                int best = -1;
                for (int d = 0; d < 8; d++)
                {
                    int nc = c + (d == 0 || d == 4 || d == 5 ? 1 : d == 1 || d == 6 || d == 7 ? -1 : 0);
                    int nr = r + (d == 2 || d == 4 || d == 6 ? 1 : d == 3 || d == 5 || d == 7 ? -1 : 0);
                    if (nc < 0 || nr < 0 || nc >= C || nr >= R) continue;
                    int nk = nr * C + nc;
                    if (under.Contains(nk)) continue;
                    int b = layer.cells[nk] & WorldCell.BaseMask;
                    if (!Source(b)) continue;
                    count[b]++;
                    if (best < 0 || count[b] > count[best]) best = b;
                }
                if (best >= 0) set.Add((k, (byte)best));
            }
            next.Clear();
            foreach (var (k, b) in set)
            {
                if (!under.Remove(k)) continue;
                layer.cells[k] = (byte)((layer.cells[k] & ~WorldCell.BaseMask) | b);
                int c = k % C, r = k / C;
                for (int d = 0; d < 4; d++)
                {
                    int nc = c + (d == 0 ? 1 : d == 1 ? -1 : 0), nr = r + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nc < 0 || nr < 0 || nc >= C || nr >= R) continue;
                    int nk = nr * C + nc;
                    if (under.Contains(nk)) next.Add(nk);
                }
            }
            if (set.Count == 0) break;
            front.Clear();
            front.AddRange(next);
        }
    }

    // The houses under an out-of-bounds area (2027-01-01, Anders had heard that houses were sometimes not drawn at all in 3D):
    // since RulesVersion 26 the purple area lies over all other ground, so the import made the cells of a house in it a
    // garden too, and no house was built there; the 3D town showed flat ground where the map has a building (Bergen: 14
    // houses, the biggest 13 000 m2; on forest maps too, TvSuburbs.Find). The house's outline is kept (WorldAreaKind.House), so its cells are a house again.
    // The runner is kept out of the area as before (the 2D grid and the area's outline, RunTerrain).
    internal static void HousesUnderOutOfBounds(WorldLayer layer)
    {
        if (layer.cells == null || layer.areas == null) return;
        SmallHouses(layer);
        int C = layer.cols, R = layer.rows;
        double cell = layer.cell;
        var bounds = new List<WorldArea>();
        foreach (WorldArea a in layer.areas)
            if (a != null && a.kind == WorldAreaKind.OutOfBounds && !a.hole && a.xy != null && a.xy.Length >= 6) bounds.Add(a);
        if (bounds.Count == 0) return;
        for (int h = 0; h < layer.areas.Count; h++)
        {
            WorldArea house = layer.areas[h];
            if (house == null || house.kind != WorldAreaKind.House || house.hole || house.xy == null || house.xy.Length < 6) continue;
            // (its courtyards follow it in the list)
            int holesEnd = h + 1;
            while (holesEnd < layer.areas.Count && layer.areas[holesEnd] != null && layer.areas[holesEnd].kind == WorldAreaKind.House && layer.areas[holesEnd].hole) holesEnd++;
            foreach (WorldArea a in bounds)
            {
                if (a.maxE < house.minE || a.minE > house.maxE || a.maxN < house.minN || a.minN > house.maxN) continue;
                int c0 = Math.Max(0, (int)Math.Floor((house.minE - layer.minE) / cell)), c1 = Math.Min(C - 1, (int)Math.Floor((house.maxE - layer.minE) / cell));
                int r0 = Math.Max(0, (int)Math.Floor((house.minN - layer.minN) / cell)), r1 = Math.Min(R - 1, (int)Math.Floor((house.maxN - layer.minN) / cell));
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        int k = r * C + c;
                        if ((layer.cells[k] & WorldCell.BaseMask) != WorldCell.Plot) continue;
                        double e = layer.minE + (c + 0.5) * cell, n = layer.minN + (r + 0.5) * cell;
                        if (!InsideRing(house.xy, e, n) || !InsideRing(a.xy, e, n)) continue;
                        bool yard = false;
                        for (int y = h + 1; y < holesEnd && !yard; y++) yard = layer.areas[y].xy != null && InsideRing(layer.areas[y].xy, e, n);
                        if (!yard) layer.cells[k] = (byte)((layer.cells[k] & ~WorldCell.BaseMask) | WorldCell.Building);
                    }
            }
            h = holesEnd - 1;
        }
    }

    // A shed so small that no cell's middle lies in its outline (2 by 2 m at a slant on a 2 m grid): the import gave it no
    // house cell, and no house was built (2027-01-01, Kjesberget). The cell its middle is in is a house cell; the house
    // is then cut to its own outline (TvTownHouses.FineCells).
    static void SmallHouses(WorldLayer layer)
    {
        int C = layer.cols, R = layer.rows;
        double cell = layer.cell;
        foreach (WorldArea house in layer.areas)
        {
            if (house == null || house.kind != WorldAreaKind.House || house.hole || house.xy == null || house.xy.Length < 6) continue;
            if ((house.maxE - house.minE) * (house.maxN - house.minN) > 16 * cell * cell) continue;
            int c0 = Math.Max(0, (int)Math.Floor((house.minE - layer.minE) / cell)), c1 = Math.Min(C - 1, (int)Math.Floor((house.maxE - layer.minE) / cell));
            int r0 = Math.Max(0, (int)Math.Floor((house.minN - layer.minN) / cell)), r1 = Math.Min(R - 1, (int)Math.Floor((house.maxN - layer.minN) / cell));
            bool has = false;
            for (int r = r0; r <= r1 && !has; r++)
                for (int c = c0; c <= c1 && !has; c++)
                {
                    double e = layer.minE + (c + 0.5) * cell, n = layer.minN + (r + 0.5) * cell;
                    has = (layer.cells[r * C + c] & WorldCell.BaseMask) == WorldCell.Building && InsideRing(house.xy, e, n);
                }
            if (has) continue;
            // The middle of its outline
            double me = 0, mn = 0;
            int m = house.xy.Length / 2;
            for (int i = 0; i < m; i++) { me += house.xy[2 * i]; mn += house.xy[2 * i + 1]; }
            me /= m; mn /= m;
            int cc = (int)Math.Floor((me - layer.minE) / cell), rr = (int)Math.Floor((mn - layer.minN) / cell);
            if (cc < 0 || rr < 0 || cc >= C || rr >= R) continue;
            int k = rr * C + cc;
            int b = layer.cells[k] & WorldCell.BaseMask;
            if (b == WorldCell.Water || b == WorldCell.Paved || b == WorldCell.Building) continue;
            layer.cells[k] = (byte)((layer.cells[k] & ~WorldCell.BaseMask) | WorldCell.Building);
        }
    }

    static bool InsideRing(float[] xy, double e, double n)
    {
        bool inside = false;
        int m = xy.Length / 2;
        for (int i = 0, j = m - 1; i < m; j = i++)
        {
            double xi = xy[i * 2], yi = xy[i * 2 + 1], xj = xy[j * 2], yj = xy[j * 2 + 1];
            if ((yi > n) != (yj > n) && e < (xj - xi) * (n - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }

    // ---- The map's lines ----

    void ReadLines(byte[] json)
    {
        if (json == null || json.Length == 0) return;
        MapFeatures features = MapFeatures.Of(json);
        var kinds = new int[features.LayerCount];
        for (int i = 0; i < kinds.Length; i++) kinds[i] = Kind(features.LayerName(i));
        for (int f = 0; f < features.Count; f++)
        {
            int kind = kinds[features.LayerIndex(f)];
            if (kind == 0) continue;
            string name = features.Layer(f);
            for (int p = features.FirstPart(f); p < features.PartEnd(f); p++)
            {
                float[] xy = features.Floats(p);
                if (xy.Length < 4) continue;
                switch (kind)
                {
                    case 1: bridges.Add(xy); break;
                    case 2: tunnels.Add(xy); break;
                    case 3: stairs.Add(xy); stairWidths.Add(StairWidth(name)); break;
                    case 5: paths.Add(Path(xy, name)); break;
                    case 6:
                        pavedEdges.Add(xy);
                        string ln = name.ToLowerInvariant();
                        if (ln.Contains("step") || ln.Contains("steg")) stepLines.Add(xy);
                        break;
                    case 7: houseEdges.Add(xy); break;
                    case 8: tags.Add(xy); break;
                    case 4:
                        if (xy.Length >= 8 && Math.Abs(xy[0] - xy[xy.Length - 2]) < 0.6f && Math.Abs(xy[1] - xy[xy.Length - 1]) < 0.6f) canopies.Add(xy);
                        else canopyPieces.Add(xy);
                        break;
                }
            }
        }
    }

    // The single steps of a paved area (ISSprOM 501 "step or edge of paved area" drawn as a step, not an edge)
    readonly List<float[]> stepLines = new List<float[]>();

    // A flight of stairs drawn as its steps, one 501 line each, not as the stairway symbol (532): three or more short
    // straight lines side by side, about as long as each other and close together, become one stairway up their middle
    // (2026-12-10, Anders on the ML test map: the stairs down into the hall at 2968,1991 were not found, so its
    // entrance had no stairs)
    void StepFlights()
    {
        var steps = new List<(float ax, float az, float bx, float bz, float len)>();
        foreach (float[] c in stepLines)
        {
            float ax = c[0], az = c[1], bx = c[c.Length - 2], bz = c[c.Length - 1], len = Dist(ax, az, bx, bz);
            if (len < 1.2f || len > 12f || Length(c) > len * 1.05f) continue;
            steps.Add((ax, az, bx, bz, len));
        }
        int n = steps.Count;
        if (n < 3) return;
        // Two steps of one flight: parallel (within 10 degrees), 0.2-2.5 m apart, side by side over most of their length
        bool Same(int i, int j)
        {
            var a = steps[i]; var b = steps[j];
            float ux = (a.bx - a.ax) / a.len, uz = (a.bz - a.az) / a.len, vx = (b.bx - b.ax) / b.len, vz = (b.bz - b.az) / b.len;
            if (Math.Abs(ux * vx + uz * vz) < 0.985f) return false;
            if (Math.Max(a.len, b.len) > Math.Min(a.len, b.len) * 1.6f) return false;
            float mx = (b.ax + b.bx) / 2f - a.ax, mz = (b.az + b.bz) / 2f - a.az;
            float across = Math.Abs(-mx * uz + mz * ux), along = mx * ux + mz * uz;
            return across >= 0.2f && across <= 2.5f && along >= 0f && along <= a.len;
        }
        var group = new int[n];
        for (int i = 0; i < n; i++) group[i] = i;
        int Find(int i) { while (group[i] != i) i = group[i] = group[group[i]]; return i; }
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
                if (Same(i, j) || Same(j, i)) group[Find(i)] = Find(j);
        var flights = new Dictionary<int, List<int>>();
        for (int i = 0; i < n; i++)
        {
            if (!flights.TryGetValue(Find(i), out List<int> l)) flights[Find(i)] = l = new List<int>();
            l.Add(i);
        }
        foreach (List<int> f in flights.Values)
        {
            if (f.Count < 3) continue;
            var a = steps[f[0]];
            float ux = (a.bx - a.ax) / a.len, uz = (a.bz - a.az) / a.len, ox = -uz, oz = ux;
            float lo = float.MaxValue, hi = float.MinValue, cx = 0f, cz = 0f, width = 0f;
            foreach (int i in f)
            {
                var st = steps[i];
                float mx = (st.ax + st.bx) / 2f, mz = (st.az + st.bz) / 2f, off = (mx - a.ax) * ox + (mz - a.az) * oz;
                lo = Math.Min(lo, off); hi = Math.Max(hi, off);
                cx += mx; cz += mz; width += st.len;
            }
            cx /= f.Count; cz /= f.Count; width /= f.Count;
            float co = (cx - a.ax) * ox + (cz - a.az) * oz;
            stairs.Add(new[] { cx + ox * (lo - co), cz + oz * (lo - co), cx + ox * (hi - co), cz + oz * (hi - co) });
            stairWidths.Add(width);
        }
    }

    // The paths and roads: their width (the symbol's footprint, else the usual width of the kind) and whether paved
    public readonly List<TvBridges.PathLine> paths = new List<TvBridges.PathLine>();

    // The edge lines of the paved areas (ISSprOM 501.1 edge, "Konturlinje"): the 3D paving is cut along them
    public readonly List<float[]> pavedEdges = new List<float[]>();

    // The outlines of the buildings (ISSprOM 521, "Byggnad (konturlinje)"): the houses' outside walls stand on them
    // (2026-11-24, Anders: a straight house front on the map was a zigzag of the 2 m cells in 3D)
    public readonly List<float[]> houseEdges = new List<float[]>();

    // The box round each of the house edges (min x, min z, max x, max z), worked out the first time it is asked for
    volatile float[] houseEdgeBoxes;
    public float[] HouseEdgeBoxes()
    {
        float[] boxes = houseEdgeBoxes;
        if (boxes != null && boxes.Length == houseEdges.Count * 4) return boxes;
        boxes = new float[houseEdges.Count * 4];
        for (int k = 0; k < houseEdges.Count; k++)
        {
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            float[] xy = houseEdges[k];
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                x0 = Math.Min(x0, xy[i]); x1 = Math.Max(x1, xy[i]);
                z0 = Math.Min(z0, xy[i + 1]); z1 = Math.Max(z1, xy[i + 1]);
            }
            boxes[4 * k] = x0; boxes[4 * k + 1] = z0; boxes[4 * k + 2] = x1; boxes[4 * k + 3] = z1;
        }
        houseEdgeBoxes = boxes;
        return boxes;
    }

    static TvBridges.PathLine Path(float[] xy, string name)
    {
        string n = name.ToLowerInvariant();
        int code = 0;
        if (n.Length >= 3) int.TryParse(n.Substring(0, 3), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
        bool paved = code == 501 || code == 502 || code == 503 || n.Contains("belagd") || n.Contains("paved") || n.Contains("asfalt");
        float w = Footprint(name);
        if (w <= 0f)
            w = code == 502 ? 5f : code == 503 ? 4f : code == 504 ? 3f : code == 501 ? 2.6f : code == 505 ? 1.6f : code == 506 ? 1.2f : 0.9f;
        return new TvBridges.PathLine { xy = xy, width = w, paved = paved };
    }

    // A path drawn straight over water is a bridge (2026-11-22, Anders: on Tranås a footbridge drawn as a paved path
    // between two high fences, without the bridge symbol, was water in 3D and nobody got over it). TvBridges finds
    // the stretches; a paved path gets a concrete and asphalt bridge, any other path a wooden footbridge
    // (2026-11-23, Anders). Made when the world loads, so the maps need not be imported again.
    void PathsOverWater(WorldLayer layer)
    {
        foreach (TvBridges.Span s in TvBridges.OverWaterSpans(layer, paths, new List<float[]>(bridges)))
        {
            bridges.Add(s.xy);
            bridgeWidths.Add(s.width);
            bridgeFlags.Add(s.flags);
        }
        foreach (TvBridges.Span s in TvBridges.FencedOverWater(layer, new List<float[]>(bridges)))
        {
            bridges.Add(s.xy);
            bridgeWidths.Add(s.width);
            bridgeFlags.Add(s.flags);
        }
    }

    // Pieces of canopy outlines that are not closed on their own (2026-11-20: a map often draws one canopy as several
    // lines, and those canopies had no roof)
    readonly List<float[]> canopyPieces = new List<float[]>();

    // Joins the pieces end to end (ends within 0.6 m) into closed outlines
    void StitchCanopies()
    {
        var left = new List<List<float>>();
        foreach (float[] p in canopyPieces) left.Add(new List<float>(p));
        canopyPieces.Clear();
        bool Near(float ax, float az, float bx, float bz) => Math.Abs(ax - bx) < 0.6f && Math.Abs(az - bz) < 0.6f;
        while (left.Count > 0)
        {
            List<float> ring = left[left.Count - 1];
            left.RemoveAt(left.Count - 1);
            bool grew = true;
            while (grew && !(ring.Count >= 8 && Near(ring[0], ring[1], ring[ring.Count - 2], ring[ring.Count - 1])))
            {
                grew = false;
                float ex = ring[ring.Count - 2], ez = ring[ring.Count - 1];
                for (int k = 0; k < left.Count; k++)
                {
                    List<float> q = left[k];
                    bool head = Near(ex, ez, q[0], q[1]), tail = Near(ex, ez, q[q.Count - 2], q[q.Count - 1]);
                    if (!head && !tail) continue;
                    if (tail)
                    {
                        // Turn it round
                        var r = new List<float>(q.Count);
                        for (int i = q.Count - 2; i >= 0; i -= 2) { r.Add(q[i]); r.Add(q[i + 1]); }
                        q = r;
                    }
                    ring.AddRange(q.GetRange(2, q.Count - 2));
                    left.RemoveAt(k);
                    grew = true;
                    break;
                }
            }
            if (ring.Count >= 8 && Near(ring[0], ring[1], ring[ring.Count - 2], ring[ring.Count - 1])) { canopies.Add(ring.ToArray()); continue; }
            // An outline left open on one side, against a house's wall (2026-12-08: none of Bergen's canopy outlines
            // closed, so the town had no canopies at all): closed straight across when the gap is short beside its length
            if (ring.Count >= 6)
            {
                float len = Length(ring.ToArray());
                float gap = Dist(ring[0], ring[1], ring[ring.Count - 2], ring[ring.Count - 1]);
                if (gap <= Math.Min(15f, len * 0.35f))
                {
                    ring.Add(ring[0]); ring.Add(ring[1]);
                    canopies.Add(ring.ToArray());
                }
            }
        }
    }

    // ---- Multi-level maps (2026-11-25, Anders: the tunnels and the floors of the ML test map, Genoa, in 3D) ----
    // The same reading as the 2D grid (Tunnels.cs): a tag line is the edge of a lower level, nobody steps off it; tags
    // at the ends of a tunnel are its mouths, and two tag lines facing each other across a covered passage are the
    // mouths of a tunnel of their own (the road under a deck). In the world layer the tags were bridges (512): a way
    // over everything. Now the edges are high walls (the wall steps make the drop where the ground does) and the mouths
    // are gone (the tunnel's portal stands there).
    const float MouthOut = 0.3f;       // m: a tunnel ends at its tag lines, the bridge's edge (its roof stood out 1.5 m past it)

    void MultiLevel(WorldLayer layer)
    {
        if (tags.Count == 0) return;
        var mouth = new bool[tags.Count];
        // Lone dashed lines longer than 12 m are the edges of roofs and decks overhead here, not tunnels
        for (int i = tunnels.Count - 1; i >= 0; i--)
        {
            float[] c = tunnels[i];
            if (tunnelWidths[i] <= 0.5f && Dist(c[0], c[1], c[c.Length - 2], c[c.Length - 1]) > 12f)
            {
                tunnels.RemoveAt(i);
                tunnelWidths.RemoveAt(i);
            }
        }
        // Mouths of the map's tunnels: the tunnel reaches through them
        var edges = new List<int>();
        for (int i = 0; i < tunnels.Count; i++)
        {
            float[] c = tunnels[i];
            float ax = c[0], az = c[1], bx = c[c.Length - 2], bz = c[c.Length - 1];
            float len = Dist(ax, az, bx, bz);
            if (len < 1f) continue;
            float w = Math.Max(c.Length > 4 ? 7f : 3f, tunnelWidths[i]);
            // (a tunnel that bends: each mouth looked for straight on out of its own end)
            EndWays(c, out float ux, out float uz, out float vx, out float vz);
            var taken = (bool[])mouth.Clone();
            float pastA = MouthPast(ax, az, -ux, -uz, w, taken), pastB = MouthPast(bx, bz, vx, vz, w, taken);
            // (a dashed line with no other side to it and no tag across both its ends is the edge of a roof or a deck
            // overhead, not a way under it: its tags are free for the way between them; 2026-12-12, ML test 1972,2996)
            if (tunnelWidths[i] <= 0.5f && (pastA < 0f || pastB < 0f)) { edges.Add(i); continue; }
            mouth = taken;
            if (pastA < 0f && pastB < 0f) continue;
            float ea = pastA < 0f ? 0f : pastA + MouthOut, eb = pastB < 0f ? 0f : pastB + MouthOut;
            tunnels[i] = Lengthened(c, ea, eb);
            taggedTunnels.Add(tunnels[i]);
            // As wide as the map's opening: the gap between the tag lines either side of its mouths (2026-12-11, Anders:
            // the openings "är ju bredare än så ... de ska vara som kartan är")
            float open = Math.Min(OpeningWidth(ax, az, ux, uz), OpeningWidth(bx, bz, vx, vz));
            if (open < (c.Length > 4 && tunnelWidths[i] > 0.5f ? tunnelWidths[i] * 1.25f : 30f) && open > tunnelWidths[i]) tunnelWidths[i] = open;
        }
        var lone = new List<float[]>();
        for (int q = edges.Count - 1; q >= 0; q--)
        {
            lone.Add(tunnels[edges[q]]);
            tunnels.RemoveAt(edges[q]);
            tunnelWidths.RemoveAt(edges[q]);
        }
        // Two tag lines facing each other: each with its triangles (on its left) pointing away from the other
        for (int i = 0; i < tags.Count; i++)
        {
            if (mouth[i]) continue;
            float[] a = tags[i];
            float a1x = a[0], a1z = a[1], a2x = a[a.Length - 2], a2z = a[a.Length - 1];
            float la = Dist(a1x, a1z, a2x, a2z);
            if (la < 1.5f || la > 40f) continue;
            float ux = (a2x - a1x) / la, uz = (a2z - a1z) / la;
            float amx = (a1x + a2x) / 2f, amz = (a1z + a2z) / 2f;
            int best = -1;
            float bestApart = 60f;
            for (int j = 0; j < tags.Count; j++)
            {
                if (j == i || mouth[j]) continue;
                float[] b = tags[j];
                float b1x = b[0], b1z = b[1], b2x = b[b.Length - 2], b2z = b[b.Length - 1];
                float lb = Dist(b1x, b1z, b2x, b2z);
                if (lb < 1.5f || lb > 40f || Math.Min(la, lb) < 0.5f * Math.Max(la, lb)) continue;
                float vx = (b2x - b1x) / lb, vz = (b2z - b1z) / lb;
                if (Math.Abs(ux * vx + uz * vz) < 0.85f) continue;
                float bmx = (b1x + b2x) / 2f, bmz = (b1z + b2z) / 2f;
                float dx = bmx - amx, dz = bmz - amz;
                float apart = Math.Abs(-uz * dx + ux * dz), along = Math.Abs(ux * dx + uz * dz);
                if (apart < 2f || apart >= bestApart || along > 0.5f * Math.Min(la, lb)) continue;
                // b behind a (a's triangles point the other way), a behind b
                if (-uz * dx + ux * dz > -1f) continue;
                if (-vz * -dx + vx * -dz > -1f) continue;
                best = j;
                bestApart = apart;
            }
            if (best < 0) continue;
            float[] o = tags[best];
            float omx = (o[0] + o[o.Length - 2]) / 2f, omz = (o[1] + o[o.Length - 1]) / 2f;
            float ox = omx - amx, oz = omz - amz, ol = Math.Max(0.1f, (float)Math.Sqrt(ox * ox + oz * oz));
            ox /= ol; oz /= ol;
            tunnels.Add(new[] { amx - ox * MouthOut, amz - oz * MouthOut, omx + ox * MouthOut, omz + oz * MouthOut });
            tunnelWidths.Add(la);
            taggedTunnels.Add(tunnels[tunnels.Count - 1]);
            mouth[i] = mouth[best] = true;
        }
        // ... unless a tag at its one end is still free, in an opening between tags: a way in drawn with one side only
        foreach (float[] c in lone)
        {
            float ax = c[0], az = c[1], bx = c[c.Length - 2], bz = c[c.Length - 1], len = Dist(ax, az, bx, bz);
            if (len < 1f) continue;
            EndWays(c, out float ux, out float uz, out float vx, out float vz);
            float open = Math.Min(OpeningWidth(ax, az, ux, uz), OpeningWidth(bx, bz, vx, vz));
            if (open >= 30f) continue;
            float pastA = MouthPast(ax, az, -ux, -uz, 3f, mouth), pastB = MouthPast(bx, bz, vx, vz, 3f, mouth);
            if (pastA < 0f && pastB < 0f) continue;
            float ea = pastA < 0f ? 0f : pastA + MouthOut, eb = pastB < 0f ? 0f : pastB + MouthOut;
            tunnels.Add(Lengthened(c, ea, eb));
            tunnelWidths.Add(open);
            taggedTunnels.Add(tunnels[tunnels.Count - 1]);
        }
        // The world layer: the tag lines' own lines (512, a bridge there, or a wall) go, every one: the triangles only
        // say which way a runner can go under; they are nothing in the 3D world, no wall, no edge, no step (2026-12-11,
        // Anders: "Svarta trianglar har ingenting med 3D-världen att göra ... Den påverkar inte överhuvudtaget")
        if (layer?.lines == null) return;
        foreach (WorldLine line in layer.lines)
        {
            if ((line.kind != WorldLineKind.Bridge && line.kind != WorldLineKind.HighWall) || line.xy == null || line.xy.Length < 4) continue;
            for (int i = 0; i < tags.Count; i++)
            {
                float[] t = tags[i];
                // (the same line may have another number of points here: five tag lines stayed walls, two of them across the
                // mouth of a tunnel; 2026-12-12)
                if (Dist(t[0], t[1], line.xy[0], line.xy[1]) > 0.3f
                    || Dist(t[t.Length - 2], t[t.Length - 1], line.xy[line.xy.Length - 2], line.xy[line.xy.Length - 1]) > 0.3f) continue;
                int half = line.xy.Length / 4 * 2;
                if (!OnLine(t, line.xy[half], line.xy[half + 1], 0.5f)) continue;
                line.kind = WorldLineKind.None;
                break;
            }
        }
    }

    // ---- Bridges drawn with triangles along both sides (ISSprOM 512.1, 2027-01-01, Anders on Gooners University: the
    // footbridges over the streets, and the street over the railway at 1176,2014, lay flat on the asphalt) ----
    // The triangles point out from the bridge, to where the way under it opens: the same as two multi-level tag lines
    // facing away from each other. They were read as the two sides of a plain bridge, which over dry land is only a deck
    // on the ground. Here they become tag lines (their triangles on the left), so the way under them is made as on a
    // multi-level map, in 3D (MultiLevel) and in 2D (Tunnels.TagTunnels) alike. A tagged bridge line on its own that
    // starts where such a bridge ends is the open edge of the deck the bridge comes to, a tag line as well. The rest
    // (a tunnel's mouth drawn with this symbol, a narrow footbridge up to a door) stays as it was.
    public readonly List<float[]> taggedBridges = new List<float[]>();     // each one's middle line, from end to end
    public readonly List<float> taggedBridgeWidths = new List<float>();
    readonly List<float[]> taggedSides = new List<float[]>();

    // Whether a point (map metres) lies just outside such a bridge's side, over the way under it: never the bridge's street
    public bool BesideTaggedBridge(double e, double n)
    {
        foreach (float[] t in taggedSides)
        {
            float dx = t[t.Length - 2] - t[0], dz = t[t.Length - 1] - t[1], l = (float)Math.Sqrt(dx * dx + dz * dz);
            float px = (float)(e - t[0]), pz = (float)(n - t[1]), along = (px * dx + pz * dz) / l, left = (-px * dz + pz * dx) / l;
            if (left > 0.3f && left < 8f && along > -0.5f && along < l + 0.5f) return true;
        }
        return false;
    }

    void TaggedBridges(WorldLayer layer)
    {
        List<float[]> found = BridgeTags(layer, bridges, tunnels, taggedBridges, taggedBridgeWidths);
        if (found.Count == 0) return;
        tags.AddRange(found);
        taggedSides.AddRange(found);
        // (nothing of them in the 3D world itself, as MultiLevel has it with the other tag lines)
        foreach (WorldLine l in layer.lines)
            if (l.kind == WorldLineKind.Bridge && l.tags != 0 && l.xy != null && found.Exists(t => SameLine(t, l.xy) != 0)) l.kind = WorldLineKind.None;
    }

    // Whether the town made from this layer has such bridges (TaggedBridges has taken their lines)
    public static bool HasTaggedBridges(WorldLayer layer) =>
        layer?.lines != null && layer.lines.Exists(l => l.kind == WorldLineKind.None && l.tags != 0);

    // 1: the same line, -1: the same one the other way round, 0: another one
    static int SameLine(float[] a, float[] b)
    {
        int n = a.Length, m = b.Length;
        if (Dist(a[0], a[1], b[0], b[1]) < 0.3f && Dist(a[n - 2], a[n - 1], b[m - 2], b[m - 1]) < 0.3f) return 1;
        if (Dist(a[0], a[1], b[m - 2], b[m - 1]) < 0.3f && Dist(a[n - 2], a[n - 1], b[0], b[1]) < 0.3f) return -1;
        return 0;
    }

    const float NarrowestOverpass = 2.5f, WidestOverpass = 16f, ShortestOverpass = 8f;

    // The tagged lines among a map's bridge lines, taken out of the list: each turned so its triangles are on its left
    internal static List<float[]> BridgeTags(WorldLayer layer, List<float[]> bridges, List<float[]> tunnels, List<float[]> middles = null, List<float> widths = null)
    {
        var found = new List<float[]>();
        if (layer?.lines == null || bridges.Count == 0) return found;
        var line = new List<float[]>();
        var from = new List<int>();
        for (int i = 0; i < bridges.Count; i++)
        {
            foreach (WorldLine l in layer.lines)
            {
                if ((l.kind != WorldLineKind.Bridge && l.kind != WorldLineKind.None) || l.tags == 0 || l.xy == null || l.xy.Length < 4) continue;
                int same = SameLine(bridges[i], l.xy);
                if (same == 0) continue;
                line.Add(l.tags * same < 0 ? bridges[i] : Turned(bridges[i]));
                from.Add(i);
                break;
            }
        }
        int n = line.Count;
        var taken = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (taken[i]) continue;
            float[] a = line[i];
            float la = Dist(a[0], a[1], a[a.Length - 2], a[a.Length - 1]);
            if (la < ShortestOverpass) continue;
            float ux = (a[a.Length - 2] - a[0]) / la, uz = (a[a.Length - 1] - a[1]) / la;
            int best = -1;
            float bestApart = WidestOverpass;
            for (int j = 0; j < n; j++)
            {
                if (j == i || taken[j]) continue;
                float[] b = line[j];
                float lb = Dist(b[0], b[1], b[b.Length - 2], b[b.Length - 1]);
                if (lb < ShortestOverpass || Math.Min(la, lb) < 0.6f * Math.Max(la, lb)) continue;
                // The other way round (each has its triangles on its own left), to the right of a, side by side
                if (((b[b.Length - 2] - b[0]) * ux + (b[b.Length - 1] - b[1]) * uz) / lb > -0.9f) continue;
                float dx = (b[0] + b[b.Length - 2] - a[0] - a[a.Length - 2]) / 2f, dz = (b[1] + b[b.Length - 1] - a[1] - a[a.Length - 1]) / 2f;
                float apart = dx * uz - dz * ux, along = Math.Abs(dx * ux + dz * uz);
                if (apart < NarrowestOverpass || apart >= bestApart || along > 0.4f * Math.Min(la, lb)) continue;
                best = j;
                bestApart = apart;
            }
            if (best < 0) continue;
            float[] o = Turned(line[best]);
            var mid = new[] { (a[0] + o[0]) / 2f, (a[1] + o[1]) / 2f, (a[a.Length - 2] + o[o.Length - 2]) / 2f, (a[a.Length - 1] + o[o.Length - 1]) / 2f };
            // (a tunnel drawn there already, between its mouths: that one is the way)
            if (tunnels.Exists(t => DistToSeg((t[0] + t[t.Length - 2]) / 2f, (t[1] + t[t.Length - 1]) / 2f, mid[0], mid[1], mid[2], mid[3]) < bestApart)) continue;
            taken[i] = taken[best] = true;
            middles?.Add(mid);
            widths?.Add(bestApart);
        }
        if (!Array.Exists(taken, t => t)) return found;
        for (int i = 0; i < n; i++)
        {
            if (taken[i]) continue;
            float[] a = line[i];
            for (int j = 0; j < n && !taken[i]; j++)
                if (taken[j] && j != i)
                    foreach (int p in new[] { 0, a.Length - 2 })
                        foreach (int q in new[] { 0, line[j].Length - 2 })
                            if (Dist(a[p], a[p + 1], line[j][q], line[j][q + 1]) < 2f) taken[i] = true;
        }
        for (int i = n - 1; i >= 0; i--)
        {
            if (!taken[i]) continue;
            found.Add(line[i]);
            bridges.RemoveAt(from[i]);
        }
        return found;
    }

    static float[] Turned(float[] c)
    {
        var r = new float[c.Length];
        for (int i = 0; i + 1 < c.Length; i += 2) { r[i] = c[c.Length - 2 - i]; r[i + 1] = c[c.Length - 1 - i]; }
        return r;
    }

    // ---- Bent tunnels and bridges (2026-12-12, Anders: "Tunnlarna ska inte behöva vara raka, de ska följa kartan så
    // som kartan är ... Så som broar ska också kunna vara snea. Följ kartan") ----
    // A way drawn as two side lines keeps every bend both of them make: its middle line is a polyline, one straight
    // stretch between each two bends (TvWorldBuilderTown.PlanTunnels builds it stretch by stretch).

    const float BendKept = 0.5f;        // a line straying less than this from the straight one between two points is straight
    const float ShortStretch = 2f;      // no stretch of a bent way is shorter

    // The way a line runs at its start and at its end
    internal static void EndWays(float[] c, out float ax, out float az, out float bx, out float bz)
    {
        int n = c.Length;
        float la = Math.Max(1e-4f, Dist(c[0], c[1], c[2], c[3])), lb = Math.Max(1e-4f, Dist(c[n - 4], c[n - 3], c[n - 2], c[n - 1]));
        ax = (c[2] - c[0]) / la; az = (c[3] - c[1]) / la;
        bx = (c[n - 2] - c[n - 4]) / lb; bz = (c[n - 1] - c[n - 3]) / lb;
    }

    // The line run on straight ea metres before its start and eb past its end
    static float[] Lengthened(float[] c, float ea, float eb)
    {
        EndWays(c, out float ax, out float az, out float bx, out float bz);
        var r = (float[])c.Clone();
        int n = r.Length;
        r[0] -= ax * ea; r[1] -= az * ea;
        r[n - 2] += bx * eb; r[n - 1] += bz * eb;
        return r;
    }

    // The point at a share f of the way along a line, and the way it runs there
    internal static void PointAlong(float[] c, float f, out float x, out float z, out float ux, out float uz)
    {
        float want = Length(c) * f, done = 0f;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float l = Dist(c[q], c[q + 1], c[q + 2], c[q + 3]);
            if (done + l < want && q + 5 < c.Length || l < 1e-5f) { done += l; continue; }
            float t = Math.Max(0f, Math.Min(1f, (want - done) / l));
            ux = (c[q + 2] - c[q]) / l; uz = (c[q + 3] - c[q + 1]) / l;
            x = c[q] + (c[q + 2] - c[q]) * t; z = c[q + 1] + (c[q + 3] - c[q + 1]) * t;
            return;
        }
        x = c[c.Length - 2]; z = c[c.Length - 1]; ux = 1f; uz = 0f;
    }

    // ---- Mouths at a slant (2026-12-12, Anders: "Så de ska kunna vara snea och allting") ----
    // A street often crosses the way under it at an angle: the map's line across the mouth (the bridge's edge) then
    // runs at a slant to the way, and the two sides of the way end at different places. For each tunnel, at its start
    // and its end: how far on along the way (a to b) the mouth lies for each metre to the left of it.
    public readonly List<float[]> mouthSkews = new List<float[]>();

    void MouthSkews(List<float[]> sides)
    {
        mouthSkews.Clear();
        for (int i = 0; i < tunnels.Count; i++)
        {
            float[] c = tunnels[i];
            var s = new float[2];
            mouthSkews.Add(s);
            if (c.Length < 4 || (i < tunnelFlags.Count && (tunnelFlags[i] & (TunnelSunk | TunnelHallGap)) != 0)) continue;
            EndWays(c, out float ux, out float uz, out float vx, out float vz);
            float half = tunnelWidths[i] / 2f;
            if (half < 0.6f) continue;
            s[0] = SkewAt(sides, c[0], c[1], ux, uz, half);
            s[1] = SkewAt(sides, c[c.Length - 2], c[c.Length - 1], vx, vz, half);
        }
    }

    // The slant of the map's line across a mouth at (x, z), the way running (ux, uz)
    float SkewAt(List<float[]> sides, float x, float z, float ux, float uz, float half)
    {
        // A tag line across it
        float best = 4f, skew = 0f;
        bool found = false;
        foreach (float[] t in tags)
            for (int q = 0; q + 3 < t.Length; q += 2)
            {
                float dx = t[q + 2] - t[q], dz = t[q + 3] - t[q + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
                if (l < 0.5f) continue;
                float along = (dx * ux + dz * uz) / l, across = (-dx * uz + dz * ux) / l;
                if (Math.Abs(across) < 0.5f) continue;
                float d = DistToSeg(x, z, t[q], t[q + 1], t[q + 2], t[q + 3]);
                if (d >= best) continue;
                best = d; skew = along / across; found = true;
            }
        if (found) return Math.Max(-1.2f, Math.Min(1.2f, skew));
        // Or where its two sides end
        float sl = float.NaN, ol = 0f, dl = 1.5f, sr = float.NaN, or = 0f, dr = 1.5f;
        foreach (float[] t in sides)
            for (int e = 0; e < 2; e++)
            {
                float px = t[e == 0 ? 0 : t.Length - 2] - x, pz = t[e == 0 ? 1 : t.Length - 1] - z;
                float along = px * ux + pz * uz, o = -px * uz + pz * ux;
                if (Math.Abs(along) > half * 1.5f + 1f) continue;
                if (Math.Abs(o - half) < dl) { dl = Math.Abs(o - half); sl = along; ol = o; }
                if (Math.Abs(o + half) < dr) { dr = Math.Abs(o + half); sr = along; or = o; }
            }
        if (float.IsNaN(sl) || float.IsNaN(sr)) return 0f;
        return Math.Max(-1.2f, Math.Min(1.2f, (sl - sr) / (ol - or)));
    }

    // Only the points a line really bends at
    internal static float[] BendsOnly(float[] c)
    {
        int n = c.Length / 2;
        if (n <= 2) return c;
        var keep = new bool[n];
        keep[0] = keep[n - 1] = true;
        var stack = new Stack<(int a, int b)>();
        stack.Push((0, n - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            float worst = BendKept, dx = c[b * 2] - c[a * 2], dz = c[b * 2 + 1] - c[a * 2 + 1], l2 = dx * dx + dz * dz;
            int far = -1;
            for (int i = a + 1; i < b; i++)
            {
                float px = c[i * 2] - c[a * 2], pz = c[i * 2 + 1] - c[a * 2 + 1];
                float f = l2 < 1e-6f ? 0f : Math.Max(0f, Math.Min(1f, (px * dx + pz * dz) / l2));
                float d = (float)Math.Sqrt((px - dx * f) * (px - dx * f) + (pz - dz * f) * (pz - dz * f));
                if (d > worst) { worst = d; far = i; }
            }
            if (far < 0) continue;
            keep[far] = true;
            stack.Push((a, far));
            stack.Push((far, b));
        }
        var r = new List<float>();
        for (int i = 0; i < n; i++)
        {
            if (!keep[i]) continue;
            if (i > 0 && i < n - 1 && (Dist(r[r.Count - 2], r[r.Count - 1], c[i * 2], c[i * 2 + 1]) < ShortStretch
                                       || Dist(c[i * 2], c[i * 2 + 1], c[n * 2 - 2], c[n * 2 - 1]) < ShortStretch)) continue;
            r.Add(c[i * 2]); r.Add(c[i * 2 + 1]);
        }
        return r.ToArray();
    }

    // The middle line between two side lines, with the bends they make; apart: the metres between them (kept as it is
    // for a straight way)
    static float[] MiddleLine(float[] a, float[] o, ref float apart)
    {
        if ((o[o.Length - 2] - o[0]) * (a[a.Length - 2] - a[0]) + (o[o.Length - 1] - o[1]) * (a[a.Length - 1] - a[1]) < 0f)
        {
            var t = new float[o.Length];
            for (int i = 0; i + 1 < o.Length; i += 2) { t[i] = o[o.Length - 2 - i]; t[i + 1] = o[o.Length - 1 - i]; }
            o = t;
        }
        // One side goes round something of its own besides (2026-12-12, Oslo 7383,4236: the bridge's one line went on round
        // a whole landing, and the bridge bent back on itself): only its stretch beside the other is the bridge's
        // (a straight side drawn longer than the other is no detour)
        bool Round(float[] c) => Length(c) > 1.25f * Dist(c[0], c[1], c[c.Length - 2], c[c.Length - 1]);
        if (Length(a) > 1.4f * Length(o) + 2f && Round(a)) { float[] s = Beside(a, o, apart); if (s != null) { a = s; apart = DistToLine(o, (a[0] + a[a.Length - 2]) / 2f, (a[1] + a[a.Length - 1]) / 2f); } }
        else if (Length(o) > 1.4f * Length(a) + 2f && Round(o)) { float[] s = Beside(o, a, apart); if (s != null) { o = s; apart = DistToLine(a, (o[0] + o[o.Length - 2]) / 2f, (o[1] + o[o.Length - 1]) / 2f); } }
        var straight = new[] { (a[0] + o[0]) / 2f, (a[1] + o[1]) / 2f, (a[a.Length - 2] + o[o.Length - 2]) / 2f, (a[a.Length - 1] + o[o.Length - 1]) / 2f };
        if (a.Length == 4 && o.Length == 4) return straight;
        // Each point of one side with the nearest of the other, in order along both (the sides of a corner are not as long:
        // the inner corner goes with the outer one, not with a point as far along)
        float la = Length(a), lo = Length(o), each = Math.Max(0.5f, Math.Max(la, lo) / 600f);
        int n = Math.Max(2, (int)Math.Ceiling(la / each)), m = Math.Max(2, (int)Math.Ceiling(lo / each));
        var pa = new float[(n + 1) * 2];
        var po = new float[(m + 1) * 2];
        for (int i = 0; i <= n; i++) PointAlong(a, (float)i / n, out pa[i * 2], out pa[i * 2 + 1], out _, out _);
        for (int i = 0; i <= m; i++) PointAlong(o, (float)i / m, out po[i * 2], out po[i * 2 + 1], out _, out _);
        var cost = new float[n + 1, m + 1];
        for (int i = 0; i <= n; i++)
            for (int k = 0; k <= m; k++)
            {
                float before = i == 0 && k == 0 ? 0f : Math.Min(i > 0 ? cost[i - 1, k] : float.MaxValue, Math.Min(k > 0 ? cost[i, k - 1] : float.MaxValue, i > 0 && k > 0 ? cost[i - 1, k - 1] : float.MaxValue));
                cost[i, k] = before + Dist(pa[i * 2], pa[i * 2 + 1], po[k * 2], po[k * 2 + 1]);
            }
        var back = new List<(int i, int k)>();
        for (int i = n, k = m; ;)
        {
            back.Add((i, k));
            if (i == 0 && k == 0) break;
            float d = i > 0 && k > 0 ? cost[i - 1, k - 1] : float.MaxValue, u = i > 0 ? cost[i - 1, k] : float.MaxValue, l = k > 0 ? cost[i, k - 1] : float.MaxValue;
            if (d <= u && d <= l) { i--; k--; }
            else if (u <= l) i--;
            else k--;
        }
        back.Reverse();
        var mid = new float[back.Count * 2];
        for (int q = 0; q < back.Count; q++)
        {
            var (i, k) = back[q];
            mid[q * 2] = (pa[i * 2] + po[k * 2]) / 2f; mid[q * 2 + 1] = (pa[i * 2 + 1] + po[k * 2 + 1]) / 2f;
        }
        float[] bent = BendsOnly(mid);
        if (bent.Length <= 4) return straight;
        // Its width: from the middle to each side, the usual one along it
        var gaps = new List<float>();
        for (int q = 0; q <= 20; q++)
        {
            PointAlong(bent, q / 20f, out float x, out float z, out _, out _);
            gaps.Add(DistToLine(a, x, z) + DistToLine(o, x, z));
        }
        gaps.Sort();
        if (gaps.Count > 0) apart = gaps[gaps.Count / 2];
        return bent;
    }

    // The longest stretch of a line running beside another, shorter one, the same way (null: it does so for less than
    // 0.6 of the other's length)
    static float[] Beside(float[] c, float[] other, float apart)
    {
        int n = Math.Max(2, Math.Min(2000, (int)Math.Ceiling(Length(c) / 0.5f)));
        int from = -1, bestFrom = -1, bestTo = -1;
        for (int i = 0; i <= n + 1; i++)
        {
            bool beside = false;
            if (i <= n)
            {
                PointAlong(c, (float)i / n, out float x, out float z, out float ux, out float uz);
                float nd = float.MaxValue;
                for (int q = 0; q + 3 < other.Length; q += 2)
                {
                    float vx = other[q + 2] - other[q], vz = other[q + 3] - other[q + 1], l = (float)Math.Sqrt(vx * vx + vz * vz);
                    if (l < 1e-3f) continue;
                    float t = ((x - other[q]) * vx + (z - other[q + 1]) * vz) / l, f = Math.Max(0f, Math.Min(l, t));
                    float d = Dist(other[q] + vx / l * f, other[q + 1] + vz / l * f, x, z);
                    if (d >= nd) continue;
                    nd = d;
                    bool past = q == 0 && t < -2f || q + 4 >= other.Length && t > l + 2f;
                    beside = !past && d < Math.Max(12f, apart) && (ux * vx + uz * vz) / l > 0.8f;
                }
            }
            if (beside) { if (from < 0) from = i; continue; }
            if (from >= 0 && i - 1 - from > bestTo - bestFrom) { bestFrom = from; bestTo = i - 1; }
            from = -1;
        }
        if (bestFrom < 0 || (bestTo - bestFrom) * Length(c) / n < 0.6f * Length(other)) return null;
        var r = new List<float>();
        for (int i = bestFrom; i <= bestTo; i++) { PointAlong(c, (float)i / n, out float x, out float z, out _, out _); r.Add(x); r.Add(z); }
        return r.Count >= 4 ? BendsOnly(r.ToArray()) : null;
    }

    static float DistToLine(float[] c, float x, float z)
    {
        float best = float.MaxValue;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float vx = c[q + 2] - c[q], vz = c[q + 3] - c[q + 1], l2 = vx * vx + vz * vz;
            float f = l2 < 1e-6f ? 0f : Math.Max(0f, Math.Min(1f, ((x - c[q]) * vx + (z - c[q + 1]) * vz) / l2));
            best = Math.Min(best, Dist(c[q] + vx * f, c[q + 1] + vz * f, x, z));
        }
        return best;
    }

    // A covered way drawn with one stroke round it, up one side, across its end and down the other (Oslo): its middle
    // line and width, from the two halves of the stroke (null: not such a line)
    static float[] RoundStroke(float[] c, out float apart)
    {
        apart = 0f;
        float len = Length(c);
        if (c.Length < 8 || len < 10f || Dist(c[0], c[1], c[c.Length - 2], c[c.Length - 1]) > 0.35f * len) return null;
        var a = new List<float>();
        var o = new List<float>();
        float done = 0f;
        PointAlong(c, 0.5f, out float hx, out float hz, out _, out _);
        for (int q = 0; q + 1 < c.Length; q += 2)
        {
            if (q > 0) done += Dist(c[q - 2], c[q - 1], c[q], c[q + 1]);
            List<float> to = done < len / 2f ? a : o;
            to.Add(c[q]); to.Add(c[q + 1]);
        }
        a.Add(hx); a.Add(hz);
        var back = new List<float>();
        for (int q = o.Count - 2; q >= 0; q -= 2) { back.Add(o[q]); back.Add(o[q + 1]); }
        back.Add(hx); back.Add(hz);
        if (a.Count < 4 || back.Count < 4) return null;
        float[] mid = MiddleLine(a.ToArray(), back.ToArray(), ref apart);
        if (apart <= 0f)
        {
            var gaps = new List<float>();
            for (int q = 2; q <= 8; q++)
            {
                PointAlong(mid, q / 10f, out float x, out float z, out _, out _);
                gaps.Add(DistToLine(a.ToArray(), x, z) + DistToLine(back.ToArray(), x, z));
            }
            gaps.Sort();
            apart = gaps[gaps.Count / 2];
        }
        return apart >= 1.2f && apart <= 25f && Length(mid) >= 2f ? mid : null;
    }

    // Whether (x, z) lies within reach of the line
    static bool OnLine(float[] c, float x, float z, float reach)
    {
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float vx = c[q + 2] - c[q], vz = c[q + 3] - c[q + 1], l2 = vx * vx + vz * vz;
            float f = l2 < 1e-6f ? 0f : Math.Max(0f, Math.Min(1f, ((x - c[q]) * vx + (z - c[q + 1]) * vz) / l2));
            if (Dist(c[q] + vx * f, c[q + 1] + vz * f, x, z) <= reach) return true;
        }
        return false;
    }

    // A tag line across the end of a tunnel at (x, z), the tunnel going on away from (ox, oz) (outward): how far out
    // the tag lies (-1: none)
    float MouthPast(float x, float z, float ox, float oz, float width, bool[] mouth)
    {
        for (int i = 0; i < tags.Count; i++)
        {
            float[] t = tags[i];
            float t1x = t[0], t1z = t[1], t2x = t[t.Length - 2], t2z = t[t.Length - 1];
            float len = Dist(t1x, t1z, t2x, t2z);
            if (len < 0.5f || len > Math.Max(8f, width * 3f)) continue;
            float vx = (t2x - t1x) / len, vz = (t2z - t1z) / len;
            if (Math.Abs(vx * ox + vz * oz) > 0.7f) continue;            // across the tunnel, not along it
            // Its nearest point to the tunnel's end
            float k = Math.Max(0f, Math.Min(len, (x - t1x) * vx + (z - t1z) * vz));
            float nx = t1x + vx * k, nz = t1z + vz * k;
            if (Dist(nx, nz, x, z) > Math.Max(3f, width * 0.6f)) continue;
            float outward = ((t1x + t2x) / 2f - x) * ox + ((t1z + t2z) / 2f - z) * oz;
            if (outward < -3f) continue;
            mouth[i] = true;
            return Math.Max(0f, outward);
        }
        return -1f;
    }

    // The width of a tagged opening at (x, z), the way going along (ux, uz): from the nearest tag line end on one side
    // across it to the nearest on the other (each within 8 m); a big number when either side has none
    float OpeningWidth(float x, float z, float ux, float uz) => OpeningWidth(x, z, ux, uz, out _);

    // The middle of the mouth line across a tunnel's end at (x, z): a tag line within 4 m along, running across the way
    // (at least 2 m of it across); mid: how far to the left (-uz, ux) of (x, z) its middle lies
    bool MouthLineMid(float x, float z, float ux, float uz, out float mid, out float near)
    {
        mid = 0f;
        near = 0f;
        float best = float.MaxValue;
        foreach (float[] t in tags)
        {
            float x1 = t[0], z1 = t[1], x2 = t[t.Length - 2], z2 = t[t.Length - 1];
            float a1 = (x1 - x) * ux + (z1 - z) * uz, a2 = (x2 - x) * ux + (z2 - z) * uz;
            float c1 = -(x1 - x) * uz + (z1 - z) * ux, c2 = -(x2 - x) * uz + (z2 - z) * ux;
            if (Math.Abs(c2 - c1) < 2f || Math.Abs(a2 - a1) > Math.Abs(c2 - c1)) continue;
            float am = (a1 + a2) / 2f, cm = (c1 + c2) / 2f;
            if (Math.Abs(am) > 4f || Math.Min(c1, c2) > 1f || Math.Max(c1, c2) < -1f) continue;
            float d = Math.Abs(am) + Math.Abs(cm) * 0.2f;
            // near: how far out from (x, z) the line begins, on its side
            if (d < best) { best = d; mid = cm; near = cm >= 0f ? Math.Min(c1, c2) : -Math.Max(c1, c2); }
        }
        return best < float.MaxValue;
    }

    // ... and mid: where the middle of the gap lies across from (x, z), to the left (-uz, ux) of the way
    float OpeningWidth(float x, float z, float ux, float uz, out float mid)
    {
        mid = 0f;
        float left = float.MaxValue, right = float.MaxValue;
        foreach (float[] t in tags)
            for (int e = 0; e < 2; e++)
            {
                float ex = e == 0 ? t[0] : t[t.Length - 2], ez = e == 0 ? t[1] : t[t.Length - 1];
                float rx = ex - x, rz = ez - z;
                float along = Math.Abs(rx * ux + rz * uz), across = -rx * uz + rz * ux;
                if (along > 4f || Math.Abs(across) > 8f) continue;
                if (across > 0f) left = Math.Min(left, across);
                else right = Math.Min(right, -across);
            }
        if (left == float.MaxValue || right == float.MaxValue) return float.MaxValue;
        mid = (left - right) / 2f;
        return left + right;
    }

    static float Dist(float ax, float az, float bx, float bz) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    // ---- Covered passages drawn by their mouths (2026-12-03, Anders on Ängaryd Sprint: a ramp up over a road under
    // it; "taggarna visar vilken riktning öppningen är ... där det inte är taggar, där är det inte öppet") ----
    // ISSprOM 2019's underpass or tunnel (512.2) is a line with triangles on one side (WorldLine.tags), drawn where a
    // covered passage opens, the triangles out of the covered part. Two such lines facing away from each other are the
    // passage's two mouths: it runs straight across between them (not along them, as a pair of side lines). Another
    // tag line of the same covered part, with no opening, is where the upper level goes on (the top of a ramp). Walls
    // running out from both ends of that line hold a ramp up to the deck. Worked out once for the whole map, so every
    // piece of the world agrees.
    public class Deck
    {
        public float ax, az, bx, bz;        // the passage: from one mouth to the other, in the middle of it
        public float width;                 // the passage's width
        public float[] hull;                // the covered part: a closed polygon x, z, ... (no point repeated)
        public float aox, aoz, box, boz;    // each mouth's outward direction (out of the covered part)
        public readonly List<float[]> faces = new List<float[]>();    // the mouth lines beside the passage: the deck's faces
        public float[] rampA, rampB;        // a ramp's two side walls from the deck down to its foot (or null: no ramp)
        public float footX, footZ, topX, topZ; // the middle of the ramp's foot, and of its top at the deck

        // How far up the ramp a point is: 0 at its foot, 1 at the deck
        public float RampShare(float x, float z)
        {
            float dx = topX - footX, dz = topZ - footZ, l2 = dx * dx + dz * dz;
            if (l2 < 1e-4f) return 1f;
            return Math.Max(0f, Math.Min(1f, ((x - footX) * dx + (z - footZ) * dz) / l2));
        }
    }

    public static bool InPolygon(float[] ring, float x, float z)
    {
        bool inside = false;
        int n = ring.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float xi = ring[i * 2], zi = ring[i * 2 + 1], xj = ring[j * 2], zj = ring[j * 2 + 1];
            if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
        }
        return inside;
    }

    public static float DistToRing(float[] ring, float x, float z)
    {
        float best = float.MaxValue;
        int n = ring.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
            best = Math.Min(best, DistToSeg(x, z, ring[j * 2], ring[j * 2 + 1], ring[i * 2], ring[i * 2 + 1]));
        return best;
    }

    static float DistToSeg(float x, float z, float ax, float az, float bx, float bz)
    {
        float sx = bx - ax, sz = bz - az, l2 = sx * sx + sz * sz;
        float t = l2 > 1e-8f ? Math.Max(0f, Math.Min(1f, ((x - ax) * sx + (z - az) * sz) / l2)) : 0f;
        return Dist(x, z, ax + sx * t, az + sz * t);
    }

    void MouthPairs(WorldLayer layer)
    {
        if (layer?.lines == null || tunnels.Count < 2) return;
        // Each tunnel line's tag side, from its world line (the same line: its ends within 0.3 m)
        int n = tunnels.Count;
        var side = new int[n];
        int tagged = 0;
        for (int i = 0; i < n; i++)
        {
            float[] c = tunnels[i];
            foreach (WorldLine l in layer.lines)
            {
                if (l.kind != WorldLineKind.Bridge || l.tags == 0 || l.xy == null || l.xy.Length < 4) continue;
                float[] w = l.xy;
                bool same = Dist(c[0], c[1], w[0], w[1]) < 0.3f && Dist(c[c.Length - 2], c[c.Length - 1], w[w.Length - 2], w[w.Length - 1]) < 0.3f;
                bool turned = Dist(c[0], c[1], w[w.Length - 2], w[w.Length - 1]) < 0.3f && Dist(c[c.Length - 2], c[c.Length - 1], w[0], w[1]) < 0.3f;
                if (!same && !turned) continue;
                side[i] = same ? l.tags : -l.tags;
                tagged++;
                break;
            }
        }
        if (tagged < 2) return;
        // The outward direction of each tagged line (where its triangles point): +1 right of the line, -1 left
        var ox = new float[n]; var oz = new float[n]; var len = new float[n];
        for (int i = 0; i < n; i++)
        {
            float[] c = tunnels[i];
            float dx = c[c.Length - 2] - c[0], dz = c[c.Length - 1] - c[1];
            len[i] = (float)Math.Sqrt(dx * dx + dz * dz);
            if (side[i] == 0 || len[i] < 0.5f) { side[i] = 0; continue; }
            dx /= len[i]; dz /= len[i];
            ox[i] = side[i] > 0 ? dz : -dz;
            oz[i] = side[i] > 0 ? -dx : dx;
        }
        var used = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (side[i] == 0 || used[i]) continue;
            float[] a = tunnels[i];
            float amx = (a[0] + a[a.Length - 2]) / 2f, amz = (a[1] + a[a.Length - 1]) / 2f;
            int best = -1;
            float bestApart = 40f;
            for (int j = 0; j < n; j++)
            {
                if (j == i || side[j] == 0 || used[j]) continue;
                float[] b = tunnels[j];
                // Facing: the two mouths' outward directions opposite, each behind the other
                if (ox[i] * ox[j] + oz[i] * oz[j] > -0.85f) continue;
                float bmx = (b[0] + b[b.Length - 2]) / 2f, bmz = (b[1] + b[b.Length - 1]) / 2f;
                float apart = -((bmx - amx) * ox[i] + (bmz - amz) * oz[i]);
                float back = -((amx - bmx) * ox[j] + (amz - bmz) * oz[j]);
                if (apart < 1.5f || back < 1.5f || apart >= bestApart) continue;
                // Side by side across the passage: they overlap along their length
                float ux = -oz[i], uz = ox[i];
                float a0 = a[0] * ux + a[1] * uz, a1 = a[a.Length - 2] * ux + a[a.Length - 1] * uz;
                float b0 = b[0] * ux + b[1] * uz, b1 = b[b.Length - 2] * ux + b[b.Length - 1] * uz;
                float lo = Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)), hi = Math.Min(Math.Max(a0, a1), Math.Max(b0, b1));
                if (hi - lo < 0.8f) continue;
                best = j;
                bestApart = apart;
            }
            if (best < 0) continue;
            used[i] = used[best] = true;
            decks.Add(MakeDeck(layer, i, best, ox, oz, side, used));
        }
        if (decks.Count == 0) return;
        for (int i = n - 1; i >= 0; i--)
            if (used[i]) tunnels.RemoveAt(i);
    }

    Deck MakeDeck(WorldLayer layer, int i, int j, float[] ox, float[] oz, int[] side, bool[] used)
    {
        float[] a = tunnels[i], b = tunnels[j];
        float ux = -oz[i], uz = ox[i];
        float a0 = a[0] * ux + a[1] * uz, a1 = a[a.Length - 2] * ux + a[a.Length - 1] * uz;
        float b0 = b[0] * ux + b[1] * uz, b1 = b[b.Length - 2] * ux + b[b.Length - 1] * uz;
        // The covered passage where the two mouths overlap, and on to a house just beside it: the house's wall is the
        // passage's side (2026-12-04, Anders: "kolla så att det är tunnel hela den sträckan kartan säger", a gap of
        // open ground was left between the passage and the house)
        float lo = Math.Max(Math.Min(a0, a1), Math.Min(b0, b1)), hi = Math.Min(Math.Max(a0, a1), Math.Max(b0, b1));
        {
            float cx0 = (a[0] + a[a.Length - 2] + b[0] + b[b.Length - 2]) / 4f, cz0 = (a[1] + a[a.Length - 1] + b[1] + b[b.Length - 1]) / 4f;
            float c0 = cx0 * ux + cz0 * uz;
            float ExtendTo(float edge, float sign)
            {
                // To the house's outline where the map has one (its cells stand up to a cell off it)
                var dists = new List<float>();
                foreach (float f in new[] { 0.25f, 0.5f, 0.75f })
                {
                    float mx = (a[0] + a[a.Length - 2]) / 2f * (1f - f) + (b[0] + b[b.Length - 2]) / 2f * f;
                    float mz = (a[1] + a[a.Length - 1]) / 2f * (1f - f) + (b[1] + b[b.Length - 1]) / 2f * f;
                    float m = mx * ux + mz * uz, px = mx + ux * (edge - m), pz = mz + uz * (edge - m);
                    float t = RayToHouse(layer, px, pz, ux * sign, uz * sign, 2.6f);
                    if (t >= 0f) dists.Add(t);
                }
                if (dists.Count >= 2) { dists.Sort(); return edge + sign * dists[dists.Count / 2]; }
                for (float s = 0.25f; s <= 2.6f; s += 0.25f)
                {
                    float along = edge + sign * s;
                    int hits = 0;
                    foreach (float f in new[] { 0.25f, 0.5f, 0.75f })
                    {
                        // across the passage (between the two mouths) at this distance along the mouths
                        float mx = (a[0] + a[a.Length - 2]) / 2f * (1f - f) + (b[0] + b[b.Length - 2]) / 2f * f;
                        float mz = (a[1] + a[a.Length - 1]) / 2f * (1f - f) + (b[1] + b[b.Length - 1]) / 2f * f;
                        float m = mx * ux + mz * uz, px = mx + ux * (along - m), pz = mz + uz * (along - m);
                        if ((layer.At(px, pz) & WorldCell.BaseMask) == WorldCell.Building) hits++;
                    }
                    if (hits >= 2) return along - sign * 0.25f;
                }
                return edge;
            }
            if (hi > c0) hi = ExtendTo(hi, 1f);
            if (lo < c0) lo = ExtendTo(lo, -1f);
        }
        float mid = (lo + hi) / 2f, width = Math.Max(3f, hi - lo);
        // The passage's middle on each mouth line
        float PointOn(float[] c, float along, out float px, out float pz)
        {
            float c0 = c[0] * ux + c[1] * uz, c1 = c[c.Length - 2] * ux + c[c.Length - 1] * uz;
            float f = Math.Abs(c1 - c0) > 1e-4f ? (along - c0) / (c1 - c0) : 0.5f;
            px = c[0] + (c[c.Length - 2] - c[0]) * f;
            pz = c[1] + (c[c.Length - 1] - c[1]) * f;
            return f;
        }
        PointOn(a, mid, out float pax, out float paz);
        PointOn(b, mid, out float pbx, out float pbz);
        var d = new Deck { ax = pax, az = paz, bx = pbx, bz = pbz, width = width, aox = ox[i], aoz = oz[i], box = ox[j], boz = oz[j] };
        // The mouth lines beside the passage: the deck's faces
        foreach (float[] c in new[] { a, b })
        {
            float c0 = c[0] * ux + c[1] * uz, c1 = c[c.Length - 2] * ux + c[c.Length - 1] * uz;
            float gap0 = mid - width / 2f, gap1 = mid + width / 2f;
            float cmin = Math.Min(c0, c1), cmax = Math.Max(c0, c1);
            foreach (var (s0, s1) in new[] { (cmin, Math.Min(cmax, gap0)), (Math.Max(cmin, gap1), cmax) })
            {
                if (s1 - s0 < 0.4f) continue;
                PointOn(c, s0, out float x0, out float z0);
                PointOn(c, s1, out float x1, out float z1);
                d.faces.Add(new[] { x0, z0, x1, z1 });
            }
        }
        // The covered part: round the two mouths and the other lines of the same part (the deck's edges: tagged the
        // other way, or drawn with a plain symbol)
        var pts = new List<(float x, float z)> { (a[0], a[1]), (a[a.Length - 2], a[a.Length - 1]), (b[0], b[1]), (b[b.Length - 2], b[b.Length - 1]) };
        float[] first = Hull(pts);
        var edges = new List<float[]>();
        for (int k = 0; k < tunnels.Count; k++)
        {
            if (used[k]) continue;
            float[] c = tunnels[k];
            if (DistToRing(first, c[0], c[1]) > 2.5f && !InPolygon(first, c[0], c[1])) continue;
            if (DistToRing(first, c[c.Length - 2], c[c.Length - 1]) > 2.5f && !InPolygon(first, c[c.Length - 2], c[c.Length - 1])) continue;
            used[k] = true;
            edges.Add(c);
            pts.Add((c[0], c[1]));
            pts.Add((c[c.Length - 2], c[c.Length - 1]));
        }
        d.hull = Hull(pts);
        // A ramp: a wall running away from each end of a deck edge, the two side by side (the corridor between them as
        // wide all along; a wall that turns away, beside stairs, is not the ramp's)
        float bestDev = 3f;
        foreach (float[] e in edges)
        {
            foreach (float[] wa in WallsFrom(layer, e[0], e[1]))
                foreach (float[] wb in WallsFrom(layer, e[e.Length - 2], e[e.Length - 1]))
                {
                    if (wa.Length == wb.Length && wa[0] == wb[0] && wa[1] == wb[1]) continue;
                    float L = Math.Min(Length(wa), Length(wb));
                    if (L < 4f) continue;
                    float[] ca = Cut(wa, L), cb = Cut(wb, L);
                    float w0 = -1f, dev = 0f;
                    for (float sAlong = 0f; sAlong <= L + 0.01f; sAlong += 1f)
                    {
                        float[] one = Cut(ca, Math.Max(0.01f, sAlong));
                        float px = one[one.Length - 2], pz = one[one.Length - 1];
                        float wd = float.MaxValue;
                        for (int q = 0; q + 3 < cb.Length; q += 2) wd = Math.Min(wd, DistToSeg(px, pz, cb[q], cb[q + 1], cb[q + 2], cb[q + 3]));
                        if (w0 < 0f) w0 = wd;
                        dev = Math.Max(dev, Math.Abs(wd - w0));
                    }
                    if (dev >= bestDev - 0.01f && !(Math.Abs(dev - bestDev) < 0.01f && d.rampA != null && L > Length(d.rampA))) continue;
                    bestDev = dev;
                    d.rampA = ca;
                    d.rampB = cb;
                    d.footX = (ca[ca.Length - 2] + cb[cb.Length - 2]) / 2f;
                    d.footZ = (ca[ca.Length - 1] + cb[cb.Length - 1]) / 2f;
                    d.topX = (e[0] + e[e.Length - 2]) / 2f;
                    d.topZ = (e[1] + e[e.Length - 1]) / 2f;
                }
        }
        // Close the corner between the deck and the ramp: the start of each ramp wall gets a short wall over to the
        // nearest outer end of a face, or of the passage's edge on a mouth where no face goes on, so the drop beside the
        // deck is walled all the way round (2026-12-04, Anders: a hole in the wall and railing from the ramp to the top
        // of the tunnel, once the passage reached the house and that mouth had no face left)
        if (d.rampA != null)
        {
            var ends = new List<(float x, float z)>();
            foreach (float[] f in d.faces)
            {
                float da = DistToSeg(f[0], f[1], d.ax, d.az, d.bx, d.bz), db = DistToSeg(f[2], f[3], d.ax, d.az, d.bx, d.bz);
                ends.Add(da >= db ? (f[0], f[1]) : (f[2], f[3]));
            }
            foreach (float[] c in new[] { a, b })
                foreach (float s in new[] { -1f, 1f })
                {
                    PointOn(c, mid + s * width / 2f, out float ex, out float ez);
                    bool faced = false;
                    foreach (float[] f in d.faces)
                        if (Dist(f[0], f[1], ex, ez) < 0.15f || Dist(f[2], f[3], ex, ez) < 0.15f) faced = true;
                    if (!faced) ends.Add((ex, ez));
                }
            foreach (float[] w in new[] { d.rampA, d.rampB })
            {
                float bestW = 3f, bx = 0f, bz = 0f;
                foreach (var (ex, ez) in ends)
                {
                    float dw = Dist(ex, ez, w[0], w[1]);
                    if (dw < bestW) { bestW = dw; bx = ex; bz = ez; }
                }
                if (bestW < 3f && bestW > 0.2f) d.faces.Add(new[] { bx, bz, w[0], w[1] });
            }
        }
        // A face that stops short of a house goes on to its wall (2026-12-03, Anders: a gap of about a metre with
        // sloping ground between the wall by the tunnel and the house beside it)
        {
            int n = d.faces.Count;
            for (int k = 0; k < n; k++)
            {
                float[] f = d.faces[k];
                float da = DistToSeg(f[0], f[1], d.ax, d.az, d.bx, d.bz), db = DistToSeg(f[2], f[3], d.ax, d.az, d.bx, d.bz);
                bool outerA = da >= db;
                float ex = outerA ? f[0] : f[2], ez = outerA ? f[1] : f[3], px = outerA ? f[2] : f[0], pz = outerA ? f[3] : f[1];
                float dx = ex - px, dz = ez - pz, dl = (float)Math.Sqrt(dx * dx + dz * dz);
                if (dl < 0.3f) continue;
                dx /= dl; dz /= dl;
                bool joined = false;
                for (int q = n; q < d.faces.Count && !joined; q++)
                    if (Dist(d.faces[q][0], d.faces[q][1], ex, ez) < 0.05f) joined = true;
                if (joined) continue;
                for (float s = 0.3f; s <= 2.6f; s += 0.25f)
                {
                    byte cell = layer.At(ex + dx * s, ez + dz * s);
                    if ((cell & WorldCell.BaseMask) != WorldCell.Building) continue;
                    d.faces.Add(new[] { ex, ez, ex + dx * (s + 0.3f), ez + dz * (s + 0.3f) });
                    break;
                }
            }
        }
        return d;
    }

    // How far from (x, z) going (dx, dz) the first house outline of the map is, up to max metres (-1: none)
    static float RayToHouse(WorldLayer layer, float x, float z, float dx, float dz, float max)
    {
        float best = -1f;
        if (layer?.areas == null) return best;
        foreach (WorldArea ar in layer.areas)
        {
            if (ar.kind != WorldAreaKind.House || ar.xy == null || ar.xy.Length < 6) continue;
            if (x < ar.minE - max || x > ar.maxE + max || z < ar.minN - max || z > ar.maxN + max) continue;
            float[] p = ar.xy;
            int n = p.Length / 2;
            for (int k = 0; k < n; k++)
            {
                float ax = p[2 * k], az = p[2 * k + 1], bx = p[2 * ((k + 1) % n)], bz = p[2 * ((k + 1) % n) + 1];
                float ex = bx - ax, ez = bz - az, den = dx * ez - dz * ex;
                if (Math.Abs(den) < 1e-6f) continue;
                float t = ((ax - x) * ez - (az - z) * ex) / den, u = ((ax - x) * dz - (az - z) * dx) / den;
                if (t < 0f || t > max || u < 0f || u > 1f) continue;
                if (best < 0f || t < best) best = t;
            }
        }
        return best;
    }

    // The walls (and fences) of the map with an end within 3 m of (x, z): each one's points from that end
    static List<float[]> WallsFrom(WorldLayer layer, float x, float z)
    {
        var all = new List<float[]>();
        foreach (WorldLine l in layer.lines)
        {
            if (l.xy == null || l.xy.Length < 4) continue;
            if (l.kind != WorldLineKind.Wall && l.kind != WorldLineKind.HighWall && l.kind != WorldLineKind.HighFence && l.kind != WorldLineKind.Fence) continue;
            float[] w = l.xy;
            float d0 = Dist(x, z, w[0], w[1]), d1 = Dist(x, z, w[w.Length - 2], w[w.Length - 1]);
            if (Math.Min(d0, d1) >= 3f) continue;
            if (d0 <= d1) all.Add((float[])w.Clone());
            else
            {
                var r = new float[w.Length];
                for (int i = 0; i + 1 < w.Length; i += 2) { r[i] = w[w.Length - 2 - i]; r[i + 1] = w[w.Length - 1 - i]; }
                all.Add(r);
            }
        }
        return all;
    }

    // ---- Underpass halls drawn as a ring (2026-12-08, Anders on Bergen at the finish, E2967-3017 N1792-1837) ----
    // A pedestrian underpass under a big junction: the map draws the hall's edge as dashed covered-passage arcs (512)
    // round it, the gaps between them its entrances, with no tags. Each arc was built as a tunnel of its own, a
    // straight tube from its first point to its last, its mouths walled, standing in the street. Three or more
    // untagged tunnel lines whose ends join up into a closed ring are one hall instead: one open floor a storey under
    // the street, its outline exactly the map's (Anders: "det ska följa kartan exakt", not straight ways in a cross),
    // walls along the arcs, a roof slab over it all with the street on top, and a short way out through each entrance
    // with its ramp up to the street along the map's stairs (TvWorldBuilderTown.RampOut).
    const float RingGap = 15f;          // the widest entrance between two arcs of a ring
    const float MinGap = 1f;            // narrower: the arcs touch, one wall
    // A tunnel inside an underpass hall's outline is under the hall's roof already: the hall's floor is the way there,
    // and a tunnel of its own at another height (a raised road's roof 3.5 m over the hall's) stacked a second roof in
    // the same place, and the runner jumped from one to the other (2026-12-10, ML test 2316,2556: two lines inside the
    // ring, from one entrance to another: a tunnel between the two tags facing each other there). The same rule as the 2D grid (Tunnels.UnderHall).
    // (and a floor under a raised part of a town, RunTownFloors: its sides in order, the gaps between them its openings)
    internal void AddFloorUnder(float[][] sides, float rise, float[][] street, float[][] free)
    {
        var hall = new Hall { rise = rise, street = street, free = free };
        var ring = new List<float>();
        foreach (float[] w in sides) { hall.walls.Add((float[])w.Clone()); ring.AddRange(w); }
        ring.Add(ring[0]); ring.Add(ring[1]);
        hall.ring = ring.ToArray();
        double area = 0, sx = 0, sz = 0;
        for (int q = 0; q + 3 < ring.Count; q += 2)
        {
            double x = ring[q] - ring[0], z = ring[q + 1] - ring[1], x2 = ring[q + 2] - ring[0], z2 = ring[q + 3] - ring[1], cr = x * z2 - x2 * z;
            area += cr; sx += (x + x2) * cr; sz += (z + z2) * cr;
        }
        hall.cx = ring[0] + (float)(sx / (3 * area)); hall.cz = ring[1] + (float)(sz / (3 * area));
        for (int w = 0; w < sides.Length; w++)
        {
            float[] a = sides[w], b = sides[(w + 1) % sides.Length];
            float ax = a[a.Length - 2], az = a[a.Length - 1], dx = b[0] - ax, dz = b[1] - az, l = Math.Max(0.1f, (float)Math.Sqrt(dx * dx + dz * dz));
            float ox = -dz / l, oz = dx / l, mx = ax + dx / 2f, mz = az + dz / 2f;
            if (InPolygon(hall.ring, mx + ox * 0.5f, mz + oz * 0.5f)) { ox = -ox; oz = -oz; }
            hall.gaps.Add(new[] { mx, mz, l, ox, oz });
        }
        halls.Add(hall);
    }

    void DropUnderHalls()
    {
        if (halls.Count == 0) return;
        for (int i = tunnels.Count - 1; i >= 0; i--)
        {
            float[] c = tunnels[i];
            foreach (Hall h in halls)
            {
                if (!UnderHall(h.ring, c)) continue;
                tunnels.RemoveAt(i);
                if (i < tunnelWidths.Count) tunnelWidths.RemoveAt(i);
                if (i < tunnelFlags.Count) tunnelFlags.RemoveAt(i);
                break;
            }
        }
    }

    // Most of a line inside the ring: more than half of nine points along it, its middle among them (it may run on out
    // through an entrance at either end)
    internal static bool UnderHall(float[] ring, float[] c)
    {
        float len = Length(c);
        if (len < 1e-3f) return false;
        int inside = 0;
        bool middle = false;
        for (int s = 0; s <= 8; s++)
        {
            float want = len * s / 8f, done = 0f, x = c[c.Length - 2], z = c[c.Length - 1];
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float l = Dist(c[q], c[q + 1], c[q + 2], c[q + 3]);
                if (done + l >= want) { float f = l > 1e-4f ? (want - done) / l : 0f; x = c[q] + (c[q + 2] - c[q]) * f; z = c[q + 1] + (c[q + 3] - c[q + 1]) * f; break; }
                done += l;
            }
            if (!InPolygon(ring, x, z)) continue;
            inside++;
            if (s == 4) middle = true;
        }
        return middle && inside >= 5;
    }

    List<(float[] xy, float w, int flags)> UnderpassRings(WorldLayer layer)
    {
        // A piece drawn over another (every point of it within 0.5 m of the other line) is not a wall of its own:
        // Oslo 6000,4270 has two short copies over the ends of a passage's sides, which made a false ring across the
        // middle of the passage. One of two equal lines is kept. The same rule as the 2D grid (Tunnels.cs).
        for (int i = tunnels.Count - 1; i >= 0; i--)
            for (int j = 0; j < tunnels.Count; j++)
            {
                if (j == i || !Lies(tunnels[i], tunnels[j])) continue;
                if (j > i && Lies(tunnels[j], tunnels[i])) continue;    // equal: the later one goes
                tunnels.RemoveAt(i);
                break;
            }
        int n = tunnels.Count;
        if (n < 3) return null;
        // Each line's two ends; an end joins the nearest end of another line within RingGap, when that one's nearest
        // is this one too
        var ex = new float[2 * n];
        var ez = new float[2 * n];
        var ok = new bool[n];
        for (int i = 0; i < n; i++)
        {
            float[] c = tunnels[i];
            ex[2 * i] = c[0]; ez[2 * i] = c[1]; ex[2 * i + 1] = c[c.Length - 2]; ez[2 * i + 1] = c[c.Length - 1];
            float len = Length(c);
            ok[i] = len >= 3f && len <= 150f && Dist(c[0], c[1], c[c.Length - 2], c[c.Length - 1]) > 1.5f;
        }
        int Nearest(int e)
        {
            int best = -1;
            float bd = RingGap;
            for (int f = 0; f < 2 * n; f++)
            {
                if (f / 2 == e / 2 || !ok[f / 2]) continue;
                float d = Dist(ex[e], ez[e], ex[f], ez[f]);
                if (d < bd) { bd = d; best = f; }
            }
            return best;
        }
        var join = new int[2 * n];
        for (int e = 0; e < 2 * n; e++) join[e] = ok[e / 2] ? Nearest(e) : -1;
        for (int e = 0; e < 2 * n; e++) if (join[e] >= 0 && join[join[e]] != e) join[e] = -1;
        var done = new bool[n];
        var drop = new List<int>();
        List<(float[] xy, float w, int flags)> ways = null;
        for (int s = 0; s < n; s++)
        {
            if (done[s] || !ok[s]) continue;
            // Walk round: out of a line's far end, into the joined line, on through to its other end
            var order = new List<int> { s };
            var entry = new List<int> { 2 * s };   // the end each line is entered at, going round
            var gapsAt = new List<int>();          // the end each gap leaves from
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
            if (!closed || order.Count < 3) continue;
            // The gaps: their middles and widths, in order round the ring
            int k = gapsAt.Count;
            var gx = new float[k];
            var gz = new float[k];
            var gw = new float[k];
            float cx = 0f, cz = 0f;
            int open = 0;
            for (int g = 0; g < k; g++)
            {
                int a = gapsAt[g], b = join[a];
                gx[g] = (ex[a] + ex[b]) / 2f; gz[g] = (ez[a] + ez[b]) / 2f;
                gw[g] = Dist(ex[a], ez[a], ex[b], ez[b]);
                // Pieces that touch are one wall drawn in two, not an entrance (Oslo 6000,4270: a straight underpass
                // drawn in four pieces, two of its "gaps" 0 m wide); the same rule as the 2D grid (Tunnels.cs, MinGap)
                if (gw[g] < MinGap) continue;
                open++;
                cx += gx[g]; cz += gz[g];
            }
            // Any number of entrances (2026-12-08, Anders: one entrance and a room, or a way in, a hall and a way out,
            // is a hall too; it takes the shape the map draws)
            if (open < 1) continue;
            // Its outline (the arcs, each the way round, joined across the entrances), for its middle and its size
            var outline = new List<float>();
            for (int o = 0; o < order.Count; o++)
            {
                float[] c = tunnels[order[o]];
                bool fwd = entry[o] % 2 == 0;
                for (int q = 0; q < c.Length; q += 2)
                {
                    int src = fwd ? q : c.Length - 2 - q;
                    outline.Add(c[src]); outline.Add(c[src + 1]);
                }
            }
            outline.Add(outline[0]); outline.Add(outline[1]);
            // The middle of its area (the gaps' middles alone lie on one side when there are only one or two)
            double area2 = 0, sx = 0, sz = 0;
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int q = 0; q + 3 < outline.Count; q += 2)
            {
                float ax = outline[q], az = outline[q + 1], bx = outline[q + 2], bz = outline[q + 3];
                double cr = (double)ax * bz - (double)bx * az;
                area2 += cr; sx += (ax + bx) * cr; sz += (az + bz) * cr;
                x0 = Math.Min(x0, ax); x1 = Math.Max(x1, ax); z0 = Math.Min(z0, az); z1 = Math.Max(z1, az);
            }
            if (Math.Abs(area2) < 2 * 8.0 || x1 - x0 > 160f || z1 - z0 > 160f) continue;
            cx = (float)(sx / (3 * area2)); cz = (float)(sz / (3 * area2));
            // A covered way at street level under a house (the house over it, drawn round in dashed lines) is not
            // dug down: it stays a passage of the old kind
            if (layer != null)
            {
                int under = 0, all = 0;
                float[] ring0 = outline.ToArray();
                for (float x = x0; x <= x1; x += 1f)
                    for (float z = z0; z <= z1; z += 1f)
                    {
                        if (!InPolygon(ring0, x, z)) continue;
                        all++;
                        if ((layer.At(x, z) & WorldCell.BaseMask) == WorldCell.Building) under++;
                    }
                if (all == 0 || under * 2 >= all) continue;
            }
            drop.AddRange(order);
            if (ways == null) ways = new List<(float[], float, int)>();
            // The hall's outline exactly as the map draws it: the arcs, each the way round, the entrances straight across
            var hall = new Hall { cx = cx, cz = cz };
            var ring = new List<float>();
            for (int o = 0; o < order.Count; o++)
            {
                float[] c = tunnels[order[o]];
                bool fwd = entry[o] % 2 == 0;
                var arc = new float[c.Length];
                for (int q = 0; q < c.Length; q += 2)
                {
                    int src = fwd ? q : c.Length - 2 - q;
                    arc[q] = c[src]; arc[q + 1] = c[src + 1];
                }
                hall.walls.Add(arc);
                ring.AddRange(arc);
            }
            ring.Add(ring[0]); ring.Add(ring[1]);
            hall.ring = ring.ToArray();
            int hallIndex = halls.Count;
            halls.Add(hall);
            for (int g = 0; g < k; g++)
            {
                if (gw[g] < MinGap) continue;
                // A short way through each entrance, out from the hall: its ramp up to the street (TvWorldBuilderTown)
                int a = gapsAt[g], bb = join[a];
                float chx = ex[bb] - ex[a], chz = ez[bb] - ez[a], cl = Math.Max(0.1f, (float)Math.Sqrt(chx * chx + chz * chz));
                float ox = -chz / cl, oz = chx / cl;
                if (ox * (gx[g] - cx) + oz * (gz[g] - cz) < 0f) { ox = -ox; oz = -oz; }
                // Out is the side whose ground beyond the gap is outside the outline: away from the middle is wrong for a
                // bent hall (2026-12-11, ML test K1: the entrance's ramp was laid into the hall, the street side a cliff)
                bool outIn = InPolygon(hall.ring, gx[g] + ox * 1.5f, gz[g] + oz * 1.5f);
                bool backIn = InPolygon(hall.ring, gx[g] - ox * 1.5f, gz[g] - oz * 1.5f);
                if (outIn && !backIn) { ox = -ox; oz = -oz; }
                hall.gaps.Add(new[] { gx[g], gz[g], gw[g], ox, oz });
                ways.Add((new[] { gx[g] - ox * 0.6f, gz[g] - oz * 0.6f, gx[g] + ox * 0.6f, gz[g] + oz * 0.6f }, Math.Max(2.4f, Math.Min(12f, gw[g])), TunnelHallGap | (hallIndex << 8)));
            }
        }
        if (drop.Count == 0) return null;
        drop.Sort();
        for (int i = drop.Count - 1; i >= 0; i--) tunnels.RemoveAt(drop[i]);
        return ways;
    }

    // Every point of a (and the middle of each of its stretches) within 0.5 m of line b
    static bool Lies(float[] a, float[] b)
    {
        for (int q = 0; q + 1 < a.Length; q += 2)
        {
            if (NearLine(a[q], a[q + 1], b) > 0.5f) return false;
            if (q + 3 < a.Length && NearLine((a[q] + a[q + 2]) / 2f, (a[q + 1] + a[q + 3]) / 2f, b) > 0.5f) return false;
        }
        return true;
    }

    static float NearLine(float x, float z, float[] b)
    {
        float best = float.MaxValue;
        for (int q = 0; q + 3 < b.Length; q += 2) best = Math.Min(best, DistToSeg(x, z, b[q], b[q + 1], b[q + 2], b[q + 3]));
        return best;
    }

    internal static float Length(float[] c)
    {
        float s = 0f;
        for (int q = 0; q + 3 < c.Length; q += 2) s += Dist(c[q], c[q + 1], c[q + 2], c[q + 3]);
        return s;
    }

    // The first len metres of a line
    static float[] Cut(float[] c, float len)
    {
        var o = new List<float> { c[0], c[1] };
        float done = 0f;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float l = Dist(c[q], c[q + 1], c[q + 2], c[q + 3]);
            if (done + l >= len - 1e-3f)
            {
                float f = l > 1e-4f ? (len - done) / l : 0f;
                o.Add(c[q] + (c[q + 2] - c[q]) * f);
                o.Add(c[q + 1] + (c[q + 3] - c[q + 1]) * f);
                return o.ToArray();
            }
            o.Add(c[q + 2]); o.Add(c[q + 3]);
            done += l;
        }
        return o.ToArray();
    }

    // The convex hull of points, as a ring x, z, ...
    static float[] Hull(List<(float x, float z)> pts)
    {
        var p = new List<(float x, float z)>(pts);
        p.Sort((u, v) => u.x != v.x ? u.x.CompareTo(v.x) : u.z.CompareTo(v.z));
        if (p.Count < 3) { var r = new float[p.Count * 2]; for (int i = 0; i < p.Count; i++) { r[i * 2] = p[i].x; r[i * 2 + 1] = p[i].z; } return r; }
        var h = new List<(float x, float z)>();
        float Cross((float x, float z) o, (float x, float z) u, (float x, float z) v) => (u.x - o.x) * (v.z - o.z) - (u.z - o.z) * (v.x - o.x);
        for (int pass = 0; pass < 2; pass++)
        {
            int start = h.Count;
            for (int k = 0; k < p.Count; k++)
            {
                var q = pass == 0 ? p[k] : p[p.Count - 1 - k];
                while (h.Count >= start + 2 && Cross(h[h.Count - 2], h[h.Count - 1], q) <= 0f) h.RemoveAt(h.Count - 1);
                h.Add(q);
            }
            h.RemoveAt(h.Count - 1);
        }
        var ring = new float[h.Count * 2];
        for (int i = 0; i < h.Count; i++) { ring[i * 2] = h[i].x; ring[i * 2 + 1] = h[i].z; }
        return ring;
    }

    // A bridge or a tunnel is drawn as its two side lines (ISSprOM 512.1/512.2). Each pair becomes one line down the
    // middle, with the metres between the sides as its width (2026-11-20, Anders: a bridge was two narrow decks with
    // water between them, and nobody got over it).
    // wide: tunnels; two side lines of about the same length (at most 30 m) can be up to 25 m apart, as the 2D race
    // pairs them (Tunnels.Pair). 2026-12-05, Anders on Bergen (2052,3769): the road under the bridge is four lanes
    // wide (16 m lines 15 m apart) and was built as two narrow tunnels, one at each edge.
    // opening: how the way between two sides stands on the map at its ends (OpeningBetween): 2 open at both, 1 at one, 0 not
    // known, -1 walls across it. The surest ways are paired first, and no way goes between two walls.
    // The side of a tunnel drawn in pieces that lie over each other or meet end to end is one line (2026-12-29, Anders on
    // Bergen at 2690,2476: "två tunnlar ovanpå varandra ... men egentligen är det en enhetlig tunnel": the 28 m underpass is
    // drawn as two dashed frames of 21 m, 6 m apart along the way. As two tunnels one was dropped, and the other ended
    // inside the hill). Only straight pieces that run the same way, at most 0.6 m to the side of each other.
    public static void JoinPieces(List<float[]> lines)
    {
        for (int i = 0; i < lines.Count; i++)
            for (int j = 0; j < lines.Count; j++)
            {
                if (j == i || !Joined(lines[i], lines[j], out float[] one)) continue;
                lines[i] = one;
                lines.RemoveAt(j);
                if (j < i) i--;
                j = -1;
            }
    }

    static bool Joined(float[] a, float[] b, out float[] one)
    {
        one = null;
        if (a.Length < 4 || b.Length < 4) return false;
        // Along the longer of the two
        if (Dist(a[0], a[1], a[a.Length - 2], a[a.Length - 1]) < Dist(b[0], b[1], b[b.Length - 2], b[b.Length - 1])) { float[] s = a; a = b; b = s; }
        float ax = a[0], az = a[1], len = Dist(ax, az, a[a.Length - 2], a[a.Length - 1]);
        if (len < 2f) return false;
        float ux = (a[a.Length - 2] - ax) / len, uz = (a[a.Length - 1] - az) / len;
        for (int q = 2; q + 1 < a.Length; q += 2)
            if (Math.Abs(-(a[q] - ax) * uz + (a[q + 1] - az) * ux) > 0.5f) return false;
        float lo = float.MaxValue, hi = float.MinValue;
        for (int q = 0; q + 1 < b.Length; q += 2)
        {
            float dx = b[q] - ax, dz = b[q + 1] - az, t = dx * ux + dz * uz;
            if (Math.Abs(-dx * uz + dz * ux) > 0.6f) return false;
            lo = Math.Min(lo, t); hi = Math.Max(hi, t);
        }
        if (hi - lo < 0.5f || lo > len + 0.3f || hi < -0.3f) return false;
        if (lo >= 0f && hi <= len) { one = a; return true; }
        // From the outermost end to the outermost end, each at the point the map has there
        float bt0 = (b[0] - ax) * ux + (b[1] - az) * uz, bt1 = (b[b.Length - 2] - ax) * ux + (b[b.Length - 1] - az) * uz;
        int bl = bt0 < bt1 ? 0 : b.Length - 2, bh = bt0 < bt1 ? b.Length - 2 : 0;
        one = new[] { lo < 0f ? b[bl] : ax, lo < 0f ? b[bl + 1] : az, hi > len ? b[bh] : a[a.Length - 2], hi > len ? b[bh + 1] : a[a.Length - 1] };
        return true;
    }

    internal static void PairSides(List<float[]> lines, List<float> widths, bool wide = false, Func<float[], float[], int> opening = null)
    {
        var src = new List<float[]>(lines);
        lines.Clear();
        widths.Clear();
        var used = new bool[src.Count];
        var made = new (float[] line, float width)[src.Count];
        for (int sure = opening != null ? 2 : 0; sure >= 0; sure--)
        for (int i = 0; i < src.Count; i++)
        {
            if (used[i]) continue;
            float[] a = src[i];
            float ax1 = a[0], az1 = a[1], ax2 = a[a.Length - 2], az2 = a[a.Length - 1];
            float alen = (float)Math.Sqrt((ax2 - ax1) * (ax2 - ax1) + (az2 - az1) * (az2 - az1));
            if (alen < 0.5f) { used[i] = true; continue; }
            float ux = (ax2 - ax1) / alen, uz = (az2 - az1) / alen;
            float amx = (ax1 + ax2) / 2f, amz = (az1 + az2) / 2f;
            int best = -1;
            float bestGap = wide ? 25f : 12f;
            for (int j = 0; j < src.Count; j++)
            {
                if (used[j] || j == i) continue;
                float[] b = src[j];
                float bx1 = b[0], bz1 = b[1], bx2 = b[b.Length - 2], bz2 = b[b.Length - 1];
                float blen = (float)Math.Sqrt((bx2 - bx1) * (bx2 - bx1) + (bz2 - bz1) * (bz2 - bz1));
                if (blen < 0.5f) continue;
                // Running the same way, side by side: across, not along
                if (Math.Abs(ux * (bx2 - bx1) / blen + uz * (bz2 - bz1) / blen) < 0.8f) continue;
                float dx = (bx1 + bx2) / 2f - amx, dz = (bz1 + bz2) / 2f - amz;
                float alongGap = Math.Abs(dx * ux + dz * uz), across = Math.Abs(-dx * uz + dz * ux);
                if (alongGap > Math.Max(alen, blen) * 0.6f + 1f) continue;
                bool alike = Math.Min(alen, blen) >= 0.7f * Math.Max(alen, blen);
                // (a way under a narrow street is wider than it is long: two equal sides right across from each other, up
                // to 10 m apart; 2026-12-12, ML test 3127,2002: four bridges had two tunnels each, one for each side)
                // (and between two tags as wide as they stand)
                float maxAcross = sure == 2 ? 25f : Math.Max(wide && alike && alongGap < 1.5f ? 10f : 4f, Math.Max(alen, blen) * 1.2f);
                bool wideOk = wide && alen <= 30f && blen <= 30f && alike;
                if (across < 1.2f || across > Math.Min(wideOk ? 25f : 12f, maxAcross)) continue;
                if (across < bestGap && (opening == null || opening(a, b) >= sure)) { bestGap = across; best = j; }
            }
            if (best < 0 && sure > 0) continue;
            used[i] = true;
            if (best < 0)
            {
                float round = 0f;
                float[] inStroke = wide ? RoundStroke(a, out round) : null;
                made[i] = (inStroke ?? (wide ? BendsOnly(a) : a), inStroke != null ? round : 0f);
                continue;
            }
            used[best] = true;
            float[] o = src[best];
            // The ends: halfway between the sides' ends, so the way does not run out over the water past the bridge; between
            // them it bends as the sides do
            made[i] = (MiddleLine(a, o, ref bestGap), bestGap);
        }
        foreach (var (line, width) in made)
            if (line != null) { lines.Add(line); widths.Add(width); }
    }

    // How the map draws the two ends of a way between two side lines (2026-12-12, Anders under the Carignano bridge: "det
    // är bara då när det är taggar, det är då det kan bli en tunnel. Inte när det är mur. Då är det ju hårt material"): a
    // tag line across both ends 2, across one 1, a wall across both -1, anything else 0.
    int OpeningBetween(WorldLayer layer, float[] a, float[] b)
    {
        int n = a.Length, m = b.Length;
        bool turned = (a[n - 2] - a[0]) * (b[m - 2] - b[0]) + (a[n - 1] - a[1]) * (b[m - 1] - b[1]) < 0f;
        int tagged = 0, walled = 0;
        for (int e = 0; e < 2; e++)
        {
            int i = e == 0 ? 0 : n - 2, j = (e == 0) == turned ? m - 2 : 0;
            float x0 = a[i], z0 = a[i + 1], x1 = b[j], z1 = b[j + 1];
            float t = 0f, w = 0f;
            foreach (float[] c in tags) t = Math.Max(t, AcrossEnd(c, x0, z0, x1, z1));
            if (layer?.lines != null)
                foreach (WorldLine l in layer.lines)
                    if (l?.xy != null && (l.kind == WorldLineKind.Wall || l.kind == WorldLineKind.HighWall) && !IsTag(l.xy)
                        && l.maxE > Math.Min(x0, x1) - 2f && l.minE < Math.Max(x0, x1) + 2f && l.maxN > Math.Min(z0, z1) - 2f && l.minN < Math.Max(z0, z1) + 2f)
                        w = Math.Max(w, AcrossEnd(l.xy, x0, z0, x1, z1));
            if (t > 0.55f && t >= w) tagged++;
            else if (w > 0.55f) walled++;
        }
        return tagged > 0 ? tagged : walled == 2 ? -1 : 0;
    }

    bool IsTag(float[] c)
    {
        foreach (float[] t in tags)
            if (Dist(t[0], t[1], c[0], c[1]) < 0.3f && Dist(t[t.Length - 2], t[t.Length - 1], c[c.Length - 2], c[c.Length - 1]) < 0.3f) return true;
        return false;
    }

    // How much of a way's end, from (x0, z0) to (x1, z1), a line runs along (at most 2 m from it)
    static float AcrossEnd(float[] c, float x0, float z0, float x1, float z1)
    {
        float dx = x1 - x0, dz = z1 - z0, l = Dist(x0, z0, x1, z1);
        if (l < 0.5f) return 0f;
        dx /= l; dz /= l;
        int on = 0;
        const int Steps = 12;
        for (int i = 0; i < Steps; i++)
        {
            float px = x0 + dx * l * (i + 0.5f) / Steps, pz = z0 + dz * l * (i + 0.5f) / Steps;
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float vx = c[q + 2] - c[q], vz = c[q + 3] - c[q + 1], vl = Dist(c[q], c[q + 1], c[q + 2], c[q + 3]);
                if (vl < 0.05f || Math.Abs(vx * dx + vz * dz) < 0.7f * vl) continue;
                // (right beside the line itself, not past its end: the pier between two openings is no way)
                float t = ((px - c[q]) * vx + (pz - c[q + 1]) * vz) / vl, o = Math.Abs(-(px - c[q]) * vz + (pz - c[q + 1]) * vx) / vl;
                if (t < -0.2f || t > vl + 0.2f || o > 2f) continue;
                on++;
                break;
            }
        }
        return on / (float)Steps;
    }

    // 1 bridge, 2 tunnel or underpass, 3 stairs, 4 canopy outline, 5 path, 6 paved edge, 7 building outline,
    // 8 multi-level tag line, 0 anything else
    static int Kind(string name)
    {
        string n = name.ToLowerInvariant();
        int code = 0;
        if (n.Length >= 3) int.TryParse(n.Substring(0, 3), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
        if (SymbolRules.MultiLevelTag(n)) return 8;
        if (n.Contains("tunnel") || n.Contains("underpass") || n.Contains("genomgång")) return 2;
        if (code == 512 || n.Contains("bridge") || n.Contains("spång") || n.StartsWith("bro ") || n.Contains(" bro ") || n.Contains(" bro/")) return 1;
        if (n.Contains("skärmtak") || n.Contains("canopy") || n.Contains("overbygg") || n.Contains("tettoia")) return 4;
        // ("Scalette", "scalinata": Italian; 2026-12-12, ML test's 22 small stairs were no stairs. A 532 line with none of
        // these in its name is the stairs' outline there)
        if ((code == 532 && (n.Contains("stair") || n.Contains("trapp") || n.Contains("scal"))) || (n.Contains("trappa") && !n.Contains("kontur")) || (n.Contains("stairway") && !n.Contains("edge")))
            return 3;
        // A path or road (paved paths are drawn as lines of 501 too, but not the edges and steps of a paved area)
        if (code >= 502 && code <= 507) return 5;
        if (code == 501 && (n.Contains("stig") || n.Contains("footprint") || n.Contains("path") || n.Contains("väg"))
            && !n.Contains("kontur") && !n.Contains("edge") && !n.Contains("step") && !n.Contains("kant")) return 5;
        if ((code == 501 || code == 523) && (n.Contains("kontur") || n.Contains("edge") || n.Contains("kant"))) return 6;
        if (code == 521 && (n.Contains("kontur") || n.Contains("outline") || n.Contains("edge"))) return 7;
        return 0;
    }

    // A stairway's width from its symbol's name; "wide stairway" with no metres is as wide as ML test draws it (2 m
    // was used for narrow and wide alike; 0: not known, 2 m)
    static float StairWidth(string name)
    {
        float w = Footprint(name);
        return w <= 0f && name.ToLowerInvariant().Contains("wide stair") ? 3.2f : w;
    }

    // "Stairway, footprint: 1.6 m" -> 1.6
    // "Trapp, 3 m" -> 3 (2026-11-25: the Norwegian symbol set writes the width after a comma)
    static float Footprint(string name)
    {
        int colon = name.LastIndexOf(':');
        if (colon < 0)
        {
            var m = System.Text.RegularExpressions.Regex.Match(name, @"[\s,]([0-9]+(?:[.,][0-9]+)?)\s*m\s*\)?\s*$");
            if (!m.Success) return 0f;
            colon = m.Groups[1].Index - 1;
        }
        string rest = name.Substring(colon + 1).Replace("m", "").Replace(")", "").Trim().Replace(',', '.');
        return float.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out float w) && w > 0.5f && w < 20f ? w : 0f;
    }

    // ---- The church and the town hall ----

    void Landmarks(WorldLayer layer)
    {
        int cols = layer.cols, rows = layer.rows;
        byte[] cells = layer.cells;
        float cell = layer.cell;
        var seen = new bool[cells.Length];
        var stack = new Stack<int>();
        var groups = new List<(int first, int count, float cx, float cz, float len, float wid, float fill)>();
        var members = new List<int>();
        for (int start = 0; start < cells.Length; start++)
        {
            if (seen[start] || (cells[start] & WorldCell.BaseMask) != WorldCell.Building) continue;
            members.Clear();
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                int k = stack.Pop();
                members.Add(k);
                int c = k % cols, r = k / cols;
                for (int d = 0; d < 4; d++)
                {
                    int nc = c + (d == 0 ? 1 : d == 1 ? -1 : 0), nr = r + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nc < 0 || nr < 0 || nc >= cols || nr >= rows) continue;
                    int nk = nr * cols + nc;
                    if (!seen[nk] && (cells[nk] & WorldCell.BaseMask) == WorldCell.Building) { seen[nk] = true; stack.Push(nk); }
                }
            }
            if (members.Count < 8) continue;
            Shape(members, cols, cell, out float cx, out float cz, out float len, out float wid, out float fill);
            groups.Add((start, members.Count, cx, cz, len, wid, fill));
        }
        if (groups.Count < 6) return;

        // What lies round each house: paved squares and streets, or green and open land
        float Around(float cx, float cz, float reach, Func<int, bool> what)
        {
            int hits = 0, all = 0;
            for (float dz = -reach; dz <= reach; dz += 3f)
                for (float dx = -reach; dx <= reach; dx += 3f)
                {
                    if (dx * dx + dz * dz > reach * reach) continue;
                    int c = (int)((cx + dx) / cell), r = (int)((cz + dz) / cell);
                    if (c < 0 || r < 0 || c >= cols || r >= rows) continue;
                    all++;
                    if (what(cells[r * cols + c] & WorldCell.BaseMask)) hits++;
                }
            return all == 0 ? 0f : hits / (float)all;
        }
        int hall = -1, church = -1;
        float hallScore = 0f, churchScore = 0f;
        for (int g = 0; g < groups.Count; g++)
        {
            var h = groups[g];
            float area = h.count * cell * cell;
            if (area >= 300f && area <= 1500f && h.fill >= 0.72f)
            {
                float paved = Around(h.cx, h.cz, 22f + (float)Math.Sqrt(area) * 0.5f, k => k == WorldCell.Paved);
                float score = paved * (float)Math.Sqrt(area);
                if (score > hallScore) { hallScore = score; hall = g; }
            }
        }
        for (int g = 0; g < groups.Count; g++)
        {
            if (g == hall) continue;
            var h = groups[g];
            float area = h.count * cell * cell, ratio = h.len / Math.Max(1f, h.wid);
            if (area < 150f || area > 1600f || h.fill < 0.72f || ratio < 1.4f || ratio > 3.8f) continue;
            float green = Around(h.cx, h.cz, 25f, k => k == WorldCell.Open || k == WorldCell.OpenTrees || k == WorldCell.Plot || k == WorldCell.Forest || k == WorldCell.Cultivated);
            float paved = Around(h.cx, h.cz, 25f, k => k == WorldCell.Paved);
            float score = (green + 0.5f * paved) * (float)Math.Pow(area, 0.3);
            if (score > churchScore) { churchScore = score; church = g; }
        }
        if (hall >= 0)
        {
            int k = groups[hall].first;
            hallE = layer.minE + (k % cols + 0.5) * cell;
            hallN = layer.minN + (k / cols + 0.5) * cell;
        }
        if (church >= 0)
        {
            int k = groups[church].first;
            churchE = layer.minE + (k % cols + 0.5) * cell;
            churchN = layer.minN + (k / cols + 0.5) * cell;
        }
    }

    // The long axis of a group of cells, and how much of the rectangle along it the cells fill
    static void Shape(List<int> members, int cols, float cell, out float cx, out float cz, out float len, out float wid, out float fill)
    {
        double sx = 0, sz = 0;
        foreach (int k in members) { sx += k % cols; sz += k / cols; }
        double mx = sx / members.Count, mz = sz / members.Count;
        double xx = 0, zz = 0, xz = 0;
        foreach (int k in members)
        {
            double dx = k % cols - mx, dz = k / cols - mz;
            xx += dx * dx; zz += dz * dz; xz += dx * dz;
        }
        double a = 0.5 * Math.Atan2(2 * xz, xx - zz), ux = Math.Cos(a), uz = Math.Sin(a);
        double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
        foreach (int k in members)
        {
            double dx = k % cols - mx, dz = k / cols - mz, u = dx * ux + dz * uz, v = -dx * uz + dz * ux;
            u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
        }
        len = (float)((u1 - u0 + 1) * cell);
        wid = (float)((v1 - v0 + 1) * cell);
        if (wid > len) { float t = len; len = wid; wid = t; }
        fill = members.Count * cell * cell / Math.Max(1f, len * wid);
        cx = (float)((mx + 0.5) * cell);
        cz = (float)((mz + 0.5) * cell);
    }

    // A tunnel lying inside a wider one, along it (2026-12-11, Anders on ML test: T7 and T8 "det var inga tunnlar där
    // ... Det är väl bara T50 som är hela vägen från T7 till T8"): the same opening found twice from the map's lines.
    // The narrower one goes; the wide one is the opening.
    void DropInnerTunnels()
    {
        var drop = new bool[tunnels.Count];
        for (int i = 0; i < tunnels.Count; i++)
        {
            float[] a = tunnels[i];
            if (a.Length < 4 || (tunnelFlags[i] & (TunnelSunk | TunnelHallGap)) != 0) continue;
            float wi = i < tunnelWidths.Count ? tunnelWidths[i] : 0f;
            float ul = Length(a);
            if (ul < 0.5f) continue;
            PointAlong(a, 0.5f, out float mx, out float mz, out float ux, out float uz);
            for (int j = 0; j < tunnels.Count && !drop[i]; j++)
            {
                if (j == i || drop[j]) continue;
                float[] b = tunnels[j];
                float wj = j < tunnelWidths.Count ? tunnelWidths[j] : 0f;
                if (b.Length < 4 || (tunnelFlags[j] & (TunnelSunk | TunnelHallGap)) != 0) continue;
                // (the stretch of it nearest the middle of the other, of those running the same way)
                int near = 0;
                if (b.Length > 4)
                {
                    float nd = float.MaxValue;
                    for (int q = 0; q + 3 < b.Length; q += 2)
                    {
                        float vx = b[q + 2] - b[q], vz = b[q + 3] - b[q + 1], f = Math.Max(0f, Math.Min(1f, ((mx - b[q]) * vx + (mz - b[q + 1]) * vz) / Math.Max(1e-6f, vx * vx + vz * vz)));
                        float d = Dist(b[q] + vx * f, b[q + 1] + vz * f, mx, mz);
                        if (Math.Abs(ux * vx + uz * vz) < 0.8f * (float)Math.Sqrt(vx * vx + vz * vz)) continue;
                        if (d < nd) { nd = d; near = q; }
                    }
                }
                float bl = Dist(b[near], b[near + 1], b[near + 2], b[near + 3]);
                if (bl < 0.5f) continue;
                float bx = (b[near + 2] - b[near]) / bl, bz = (b[near + 3] - b[near + 1]) / bl;
                if (Math.Abs(ux * bx + uz * bz) < 0.8f) continue;
                float rx = mx - b[near], rz = mz - b[near + 1];
                float t = rx * bx + rz * bz, side = Math.Abs(-rx * bz + rz * bx);
                // The same tunnel twice, its sides drawn in more than one piece: one on top of the other, the shorter goes
                // (2026-12-12, Bergen 2686,2475)
                if (Math.Abs(ux * bx + uz * bz) > 0.97f && ul <= Length(b) && side < 1f && t > 0f && t < bl && Math.Abs(wi - wj) < 1.5f) { drop[i] = true; continue; }
                // Its middle inside the wide one's footprint
                if (wj < 6f || wj <= wi + 1f) continue;
                // (past a bend it goes on, half its width round the corner)
                float pastA = near > 0 ? wj / 2f : 1f, pastB = near + 4 < b.Length ? wj / 2f : 1f;
                if (t > -pastA && t < bl + pastB && side < wj / 2f + 0.5f) drop[i] = true;
            }
        }
        for (int i = tunnels.Count - 1; i >= 0; i--)
        {
            if (!drop[i]) continue;
            tunnels.RemoveAt(i);
            if (i < tunnelWidths.Count) tunnelWidths.RemoveAt(i);
            if (i < tunnelFlags.Count) tunnelFlags.RemoveAt(i);
        }
    }

    // A tagged opening whose width the map does not give (its mouths not between two tag ends) is as wide as the
    // nearest tagged opening alongside it, of the same bridge (2026-12-11, ML test: T10 beside T9)
    // A tagged tunnel in the middle of its opening: the mouth line across each end (its triangles along the opening) has
    // the opening's middle at its own middle. A tunnel drawn along one side of its opening lay half outside it, and a
    // runner got out past the map's wall (2026-12-11, Anders at T10 of the ML test, 2890,1494: "man ska inte kunna komma
    // in ... vänster om muren här ... hela den här muren ska flyttas då lite till höger")
    void CentreInOpenings()
    {
        for (int i = 0; i < tunnels.Count; i++)
        {
            int flags = i < tunnelFlags.Count ? tunnelFlags[i] : 0;
            if ((flags & TunnelTagged) == 0) continue;
            float[] c = tunnels[i];
            if (c == null || c.Length < 4) continue;
            float ax = c[0], az = c[1], bx = c[c.Length - 2], bz = c[c.Length - 1];
            float len = Dist(ax, az, bx, bz);
            if (len < 2f) continue;
            float ux = (bx - ax) / len, uz = (bz - az) / len;
            EndWays(c, out float eax, out float eaz, out float ebx, out float ebz);
            if (!MouthLineMid(ax, az, eax, eaz, out float ma, out float na) || !MouthLineMid(bx, bz, ebx, ebz, out float mb, out float nb)) continue;
            float hw = Math.Max(1.5f, (i < tunnelWidths.Count ? tunnelWidths[i] : 3f) / 2f);
            // (drawn along one side of its opening: each mouth line wholly to one side of it, the same side at both ends;
            // the line drawn is the opening's side, and the tunnel lies a half width in from it. A mouth line may run on
            // past the opening, along the pier beside it, so not its middle)
            if (Math.Sign(ma) != Math.Sign(mb) || na < -0.5f || nb < -0.5f || na > 1.5f || nb > 1.5f) continue;
            ma = mb = Math.Sign(ma) * hw;
            // (each end to the middle of its own mouth line)
            var moved = new float[c.Length];
            for (int q = 0; q + 1 < c.Length; q += 2)
            {
                if (c.Length > 4)
                {
                    // (a bent one: each point across from the way at its bend)
                    int p0 = Math.Max(0, q - 2), p1 = Math.Min(c.Length - 2, q + 2);
                    float l0 = q > 0 ? Dist(c[p0], c[p0 + 1], c[q], c[q + 1]) : 1f, l1 = q + 3 < c.Length ? Dist(c[q], c[q + 1], c[p1], c[p1 + 1]) : 1f;
                    float wx = (c[q] - c[p0]) / l0 + (c[p1] - c[q]) / l1, wz = (c[q + 1] - c[p0 + 1]) / l0 + (c[p1 + 1] - c[q + 1]) / l1;
                    float wl = Math.Max(0.1f, (float)Math.Sqrt(wx * wx + wz * wz));
                    moved[q] = c[q] - wz / wl * ma; moved[q + 1] = c[q + 1] + wx / wl * ma;
                    continue;
                }
                float f = Math.Max(0f, Math.Min(1f, ((c[q] - ax) * ux + (c[q + 1] - az) * uz) / len)), mid = ma + (mb - ma) * f;
                moved[q] = c[q] - uz * mid; moved[q + 1] = c[q + 1] + ux * mid;
            }
            if (taggedTunnels.Remove(c)) taggedTunnels.Add(moved);
            tunnels[i] = moved;
        }
    }

    void SiblingWidths()
    {
        for (int i = 0; i < tunnels.Count; i++)
        {
            if ((tunnelFlags[i] & TunnelTagged) == 0 || tunnelWidths[i] > 0.5f) continue;
            float[] a = tunnels[i];
            float mx = (a[0] + a[a.Length - 2]) / 2f, mz = (a[1] + a[a.Length - 1]) / 2f, best = 25f, w = 0f;
            for (int j = 0; j < tunnels.Count; j++)
            {
                if (j == i || (tunnelFlags[j] & TunnelTagged) == 0 || tunnelWidths[j] <= 0.5f || tunnelWidths[j] > 8f) continue;
                float[] b = tunnels[j];
                float d = Dist(mx, mz, (b[0] + b[b.Length - 2]) / 2f, (b[1] + b[b.Length - 1]) / 2f);
                if (d < best) { best = d; w = tunnelWidths[j]; }
            }
            if (w > 0f) tunnelWidths[i] = w;
        }
    }
}
