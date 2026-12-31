using System;
using System.Collections.Generic;
using MapImport;

// What the ground does to the runner in the run-yourself game mode (RunSession): how quick it is, how rough (the map
// shakes more, and a tired runner stumbles more easily), what it sounds like, and where the runner cannot go at all.
// Read from the map's world layer (what grows in every 2 m cell, and its lines), with the map's own terrain speed
// sliders (TerrainSpeeds, set at import), so the ground is as quick here as in the rest of the game.
// Plain C#: made on a background thread when the race loads.
public class RunTerrain
{
    public enum Surface : byte { Forest, Open, Rough, Thicket, Marsh, Water, Road, Path, Paved, Rock, Sand }

    public struct Ground
    {
        public float speed;       // compared with white forest at the middle of every slider (1)
        public float rough;       // 0.3 on a road, 1 in white forest, up to 1.7 in a thicket or a boulder field
        public Surface surface;
        public bool blocked;      // nobody gets through: a lake, a house, a garden, impassable dark green, outside the map
        public bool stairs;       // on stairs: quick up, slow down (RunPlayer.Speed)
        public bool ditch;        // in a ditch with water at the bottom: only heard (RunPlayer.Heard), it is quicker than a stream
    }

    readonly WorldLayer layer;
    readonly TvHeights heights;
    readonly TerrainSpeeds speeds;
    readonly float asphalt;         // how quick asphalt is on this map
    readonly bool sprintTown;       // a sprint map: no path is quicker than the asphalt
    readonly double maxE, maxN;

    // The lines that matter to a runner, cut into pieces and sorted into squares, so a place only looks at a few
    const float Bucket = 16f;
    readonly int bucketCols, bucketRows;
    readonly List<int>[] buckets;
    readonly List<Piece> pieces = new List<Piece>();

    struct Piece
    {
        public WorldLineKind kind;
        public float ax, az, bx, bz;     // metres from the layer's lower left corner
        public float way;                // a bridge or tunnel: metres from its middle line that are on it
        public int line;                 // which line it is a piece of
        // The line really ends at a / b (not a bend, not joined to another line): its end is square there, as the map
        // draws it, so the runner may pass close by the end (a gap between two walls) (RunTerrain.Hits)
        public bool capA, capB;
        public bool ice;                 // a frozen lake's bank: no barrier (Shore)
    }

    // Bridges and tunnels of a town (TvTown): a way over water and through houses, fences and walls
    const WorldLineKind BridgeKind = (WorldLineKind)250, TunnelKind = (WorldLineKind)251;
    // The course setter's uncrossable boundaries and bridges (ForbiddenArea), and the stairs of a town
    const WorldLineKind CourseLineKind = (WorldLineKind)252, CourseBridgeKind = (WorldLineKind)253, TownStairsKind = (WorldLineKind)254;
    // The paths and paved ways of a town as the map draws them: where one runs, the 2D grid's 2 m cells do not shut it
    // (only the 3D walls, fences, houses and water do)
    const WorldLineKind TownPathKind = (WorldLineKind)255;
    // The walls round a deck (TvTown.Deck faces): shut even beside the deck's own tunnel lines (ways)
    const WorldLineKind DeckWallKind = (WorldLineKind)249;

    // The 2D race's own grid: on a sprint map it says where the runner may go (2026-11-20). Null when the scene has none.
    readonly TvPassable passable;
    // A sprint map (a town) imported before the Impassable cell: its dark green (ISSprOM 410) is impassable
    readonly bool oldSprintGreen;
    // The course setter's out-of-bounds areas, in metres from the layer's lower left corner
    readonly List<float[]> outOfBounds = new List<float[]>();

    // The 2D race's speeds for the kinds of ground (WorldCell), for maps whose layer does not keep them cell by cell
    readonly float[] areaSpeed = new float[16];
    readonly float marshSpeed, undergrowthSpeed, stonyFactor, boulderFactor;

    // A forest map: its tunnels open the way under, not the ground on top of them (RoofClosed)
    readonly bool forestTunnels;

    // The gardens and out-of-bounds areas as the map draws them (maps built from 2026-11-23), or null
    readonly TvGardens gardens;
    readonly TvMapHouses mapHouses;   // a town's houses by the map's own outlines (HouseOver)
    readonly bool hasImpassableOutlines, hasWaterOutlines;   // the map keeps these outlines (RulesVersion 23 on)

    static bool IsWay(WorldLineKind k) => k == BridgeKind || k == TunnelKind || k == CourseBridgeKind || k == WorldLineKind.Bridge;
    static bool IsStairs(WorldLineKind k) => k == WorldLineKind.Stairs || k == TownStairsKind;

    // forbidden: the course's out-of-bounds areas, uncrossable boundaries and bridges (the same ones the 2D runners keep to)
    public RunTerrain(WorldLayer layer, TvHeights heights, TerrainSpeeds speeds, TvTown town = null, List<ForbiddenArea> forbidden = null,
                      TvPassable passable = null)
    {
        this.layer = layer;
        this.passable = passable;
        gardens = town != null ? town.gardens : null;
        mapHouses = town != null ? TvMapHouses.For(layer) : null;
        hasImpassableOutlines = gardens != null && gardens.Has(WorldAreaKind.Impassable);
        hasWaterOutlines = gardens != null && gardens.Has(WorldAreaKind.Water);
        this.heights = heights;
        this.speeds = speeds ?? new TerrainSpeeds();
        sprintTown = passable != null && passable.sprint;
        asphalt = this.speeds.Asphalt(sprintTown);
        // One list of speeds for 2D and 3D (2026-12-30: grass in a town was 1.15 here and 1.3 in the 2D race)
        float Area(int major) => SymbolRules.AreaSpeed(major, sprintTown, this.speeds);
        areaSpeed[WorldCell.Open] = Area(401);
        areaSpeed[WorldCell.OpenTrees] = Area(402);
        areaSpeed[WorldCell.RoughOpen] = Area(403);
        areaSpeed[WorldCell.RoughOpenTrees] = Area(404);
        areaSpeed[WorldCell.LightGreen] = Area(406);
        areaSpeed[WorldCell.Green] = Area(408);
        areaSpeed[WorldCell.DarkGreen] = SymbolRules.AreaSpeed(410, false, this.speeds);
        areaSpeed[WorldCell.Cultivated] = Area(412);
        areaSpeed[WorldCell.Sand] = Area(213);
        areaSpeed[WorldCell.BareRock] = Area(214);
        marshSpeed = Area(308);
        undergrowthSpeed = Area(407);
        stonyFactor = Area(210);
        boulderFactor = Area(208);
        // A sprint map's world layer from before 2026-11-20 has no Impassable cells: its dark green is ISSprOM 410
        oldSprintGreen = town != null && layer.version < 2;
        maxE = layer.minE + layer.cols * layer.cell;
        maxN = layer.minN + layer.rows * layer.cell;
        bucketCols = Math.Max(1, (int)Math.Ceiling(layer.cols * layer.cell / Bucket));
        bucketRows = Math.Max(1, (int)Math.Ceiling(layer.rows * layer.cell / Bucket));
        buckets = new List<int>[bucketCols * bucketRows];
        var all = new List<(WorldLineKind kind, float[] xy)>();
        var wayHalf = new Dictionary<float[], float>();
        foreach (WorldLine line in layer.lines)
            if (line.xy != null && Matters(line.kind)) all.Add((line.kind, line.xy));
        if (town != null)
        {
            // A bridge or tunnel drawn as two side lines is one line down its middle, as wide as the sides are apart
            for (int b = 0; b < town.bridges.Count; b++)
            {
                all.Add((BridgeKind, town.bridges[b]));
                if (b < town.bridgeWidths.Count && town.bridgeWidths[b] > 0.5f)
                {
                    // Between fences (TvBridges.Fenced): the fences stay where they are, the way ends short of them
                    bool fenced = b < town.bridgeFlags.Count && (town.bridgeFlags[b] & TvBridges.Fenced) != 0;
                    wayHalf[town.bridges[b]] = fenced ? Math.Max(0.6f, Math.Min(5f, town.bridgeWidths[b] / 2f) - 0.35f) : Math.Min(5f, town.bridgeWidths[b] / 2f) + 0.2f;
                }
            }
            for (int b = 0; b < town.tunnels.Count; b++)
            {
                all.Add((TunnelKind, town.tunnels[b]));
                if (b < town.tunnelWidths.Count && town.tunnelWidths[b] > 0.5f) wayHalf[town.tunnels[b]] = Math.Min(20f, town.tunnelWidths[b] / 2f);
            }
            // The walls round a deck (TvTown.Deck faces, and the corners over to its ramp): nobody walks off the deck
            // through them down to the street (2026-12-04, Anders at Ängaryd: the runner went through the railing)
            foreach (TvTown.Deck d in town.decks)
                foreach (float[] f in d.faces) all.Add((DeckWallKind, f));
            foreach (float[] xy in town.stairs) all.Add((TownStairsKind, xy));
            foreach (TvBridges.PathLine path in town.paths)
            {
                all.Add((TownPathKind, path.xy));
                wayHalf[path.xy] = Math.Max(1f, Math.Min(8f, path.width / 2f));
            }
        }
        else
        {
            // A forest map: footbridges over streams and lakes where the paths cross them, and the map's own bridges
            foreach (TvBridges.Span span in TvBridges.Forest(layer))
            {
                all.Add((BridgeKind, span.xy));
                wayHalf[span.xy] = Math.Min(5f, span.width / 2f) + 0.2f;
            }
            // Its underpasses (TvUnderpasses), from one mouth to the other: what the map has on top (an out-of-bounds strip
            // along the railway, a fence, a cliff) does not close the way under (2026-12-12, Anders on Bondberget at
            // 3448,4211 and 2927,4145: the tunnels stood open in 3D, but nobody got into them)
            foreach (TvUnderpasses.Underpass u in TvUnderpasses.Forest(layer))
            {
                float[] through = TvUnderpasses.Through(layer, u);
                all.Add((TunnelKind, through));
                wayHalf[through] = u.half;
            }
            forestTunnels = true;
        }
        // The course's bridges: the way along each as drawn (out to the shore), and what is built there as wide as its deck
        List<float[]> courseBridges = ForbiddenAreas.BridgeLines(forbidden);
        foreach (float[] way in TvCourseBridges.Ways(layer, town != null, courseBridges)) all.Add((CourseBridgeKind, way));
        foreach (TvBridges.Span span in TvCourseBridges.Make(layer, town, courseBridges))
        {
            all.Add((CourseBridgeKind, span.xy));
            wayHalf[span.xy] = span.width / 2f + 0.2f;
        }
        if (forbidden != null)
        {
            foreach (ForbiddenArea area in forbidden)
            {
                if (area == null || !area.IsValid || area.bridge) continue;
                var xy = new float[area.corners.Count * 2 + (area.line ? 0 : 2)];
                for (int k = 0; k < area.corners.Count; k++)
                {
                    xy[2 * k] = (float)area.corners[k].e;
                    xy[2 * k + 1] = (float)area.corners[k].n;
                }
                if (area.line)
                {
                    all.Add((CourseLineKind, xy));
                    continue;
                }
                // An area: its border is a line nobody crosses, and inside it is closed
                xy[xy.Length - 2] = xy[0];
                xy[xy.Length - 1] = xy[1];
                all.Add((CourseLineKind, xy));
                var local = new float[xy.Length];
                for (int k = 0; k + 1 < xy.Length; k += 2)
                {
                    local[k] = (float)(xy[k] - layer.minE);
                    local[k + 1] = (float)(xy[k + 1] - layer.minN);
                }
                outOfBounds.Add(local);
            }
        }
        for (int li = 0; li < all.Count; li++)
        {
            var line = all[li];
            int last = line.xy.Length - 4;
            bool ring = line.xy.Length >= 6 && line.xy[0] == line.xy[line.xy.Length - 2] && line.xy[1] == line.xy[line.xy.Length - 1];
            for (int i = 0; i + 3 < line.xy.Length; i += 2)
            {
                var p = new Piece
                {
                    kind = line.kind,
                    line = li,
                    capA = i == 0 && !ring,
                    capB = i == last && !ring,
                    way = wayHalf.TryGetValue(line.xy, out float wh) ? (line.kind == TownPathKind ? wh : Math.Max(0.8f, wh)) : 1.4f,
                    ax = (float)(line.xy[i] - layer.minE), az = (float)(line.xy[i + 1] - layer.minN),
                    bx = (float)(line.xy[i + 2] - layer.minE), bz = (float)(line.xy[i + 3] - layer.minN)
                };
                p.ice = ExtraModes.Snow && p.kind == WorldLineKind.Barrier && Shore(p);
                int index = pieces.Count;
                pieces.Add(p);
                float Pad = Math.Max(4f, p.way + 1f);
                int i0 = Math.Max(0, (int)((Math.Min(p.ax, p.bx) - Pad) / Bucket)), i1 = Math.Min(bucketCols - 1, (int)((Math.Max(p.ax, p.bx) + Pad) / Bucket));
                int j0 = Math.Max(0, (int)((Math.Min(p.az, p.bz) - Pad) / Bucket)), j1 = Math.Min(bucketRows - 1, (int)((Math.Max(p.az, p.bz) + Pad) / Bucket));
                for (int j = j0; j <= j1; j++)
                    for (int k = i0; k <= i1; k++)
                        (buckets[j * bucketCols + k] ?? (buckets[j * bucketCols + k] = new List<int>())).Add(index);
            }
        }
        Joints(town);
    }

    // The bank line of a lake or an uncrossable marsh, which most maps draw round the water as a line nobody crosses.
    // Under snow the water is ice to run on, so its bank stops nobody either (2026-12-28, Anders on Skärsjön: in winter
    // one could not get down onto the ice). Told from other barriers by the water right beside it; one that also has a
    // garden or an out-of-bounds area beside it stays closed.
    bool Shore(Piece p)
    {
        float dx = p.bx - p.ax, dz = p.bz - p.az, length = (float)Math.Sqrt(dx * dx + dz * dz);
        int parts = Math.Max(1, (int)Math.Ceiling(length / layer.cell));
        for (int i = 0; i < parts; i++)
        {
            float t = (i + 0.5f) / parts;
            double e = layer.minE + p.ax + dx * t, n = layer.minN + p.az + dz * t;
            bool water = false;
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    int cell = layer.At(e + x * layer.cell, n + y * layer.cell) & WorldCell.BaseMask;
                    if (cell == WorldCell.Water) water = true;
                    else if (cell == WorldCell.Plot) return false;
                }
            if (!water) return false;
        }
        return true;
    }

    // ---- Where a line ends at another (2026-11-27, Anders: in a 3D sprint one often could not get between two walls) ----
    // The runner passes close by a wall's or fence's end (RunTerrain.Hits). Where the map draws a line ending against
    // another line or a house, though, there is no gap: the mapper only ended it a little short of the other's middle
    // (the drawn lines overlap). Such an end is joined to the other with a short piece of its own kind, so nobody
    // slips through there; a real opening, one that shows on the map, is left open.

    // About half the width the map draws a line of this kind (sprint maps, 1:4000), in metres: an end closer to the
    // other line's middle than this and a little more touches it on the map
    static float DrawnHalf(WorldLineKind k)
    {
        switch (k)
        {
            case WorldLineKind.HighWall: return 0.65f;
            case WorldLineKind.Hedge: return 0.75f;
            case WorldLineKind.HighFence: return 0.5f;
            case WorldLineKind.Cliff: return 0.3f;
            default: return 0.2f;
        }
    }

    // A visible gap narrower than this (metres) is no way through: half a metre is an eighth of a millimetre on the map
    // (1:4000), too little to see; the drawn widths are rough, so this also covers a mapper's wider symbols
    const float JoinGap = 0.5f;

    void Joints(TvTown town)
    {
        // The houses' outlines, only to find the ends that meet a house (the house walls themselves stop the runner, RunWorld)
        var houses = new List<Piece>();
        var houseBuckets = new Dictionary<int, List<int>>();
        if (town != null)
            foreach (float[] xy in town.houseEdges)
            {
                if (xy == null) continue;
                for (int i = 0; i + 3 < xy.Length; i += 2)
                {
                    var h = new Piece
                    {
                        ax = (float)(xy[i] - layer.minE), az = (float)(xy[i + 1] - layer.minN),
                        bx = (float)(xy[i + 2] - layer.minE), bz = (float)(xy[i + 3] - layer.minN)
                    };
                    int index = houses.Count;
                    houses.Add(h);
                    int i0 = (int)Math.Floor((Math.Min(h.ax, h.bx) - 2f) / Bucket), i1 = (int)Math.Floor((Math.Max(h.ax, h.bx) + 2f) / Bucket);
                    int j0 = (int)Math.Floor((Math.Min(h.az, h.bz) - 2f) / Bucket), j1 = (int)Math.Floor((Math.Max(h.az, h.bz) + 2f) / Bucket);
                    for (int j = j0; j <= j1; j++)
                        for (int k = i0; k <= i1; k++)
                        {
                            int key = j * 100003 + k;
                            if (!houseBuckets.TryGetValue(key, out List<int> list)) houseBuckets[key] = list = new List<int>();
                            list.Add(index);
                        }
                }
            }
        int count = pieces.Count;
        var joins = new List<Piece>();
        for (int index = 0; index < count; index++)
        {
            Piece p = pieces[index];
            if (!Squared(p.kind) || (!p.capA && !p.capB)) continue;
            for (int end = 0; end < 2; end++)
            {
                if (end == 0 ? !p.capA : !p.capB) continue;
                float x = end == 0 ? p.ax : p.bx, z = end == 0 ? p.az : p.bz;
                float best = float.MaxValue, qx = 0f, qz = 0f;
                List<int> near = BucketAt(x, z);
                if (near != null)
                    foreach (int other in near)
                    {
                        Piece o = pieces[other];
                        if (o.line == p.line || !Impassable(o.kind)) continue;
                        float d = Nearest(x, z, o, out float nx, out float nz, out float t);
                        // Against the other's square end (two walls in a row with a gap between): the map shows
                        // the whole gap, none of it hidden under the other's width
                        bool square = Squared(o.kind) && ((t <= 0f && o.capA) || (t >= 1f && o.capB));
                        if (d < (square ? 0f : DrawnHalf(o.kind)) + JoinGap && d < best) { best = d; qx = nx; qz = nz; }
                    }
                if (houseBuckets.TryGetValue((int)Math.Floor(z / Bucket) * 100003 + (int)Math.Floor(x / Bucket), out List<int> hs))
                    foreach (int other in hs)
                    {
                        float d = Nearest(x, z, houses[other], out float nx, out float nz, out _);
                        if (d < DrawnHalf(WorldLineKind.None) + JoinGap && d < best) { best = d; qx = nx; qz = nz; }
                    }
                if (best == float.MaxValue) continue;
                // Joined: the end is round again (as a bend is), and a piece of the same kind closes the gap
                if (end == 0) p.capA = false; else p.capB = false;
                if (best > 0.02f) joins.Add(new Piece { kind = p.kind, line = p.line, ax = x, az = z, bx = qx, bz = qz, way = 1.4f });
            }
            pieces[index] = p;
        }
        foreach (Piece j in joins)
        {
            int index = pieces.Count;
            pieces.Add(j);
            int i0 = Math.Max(0, (int)((Math.Min(j.ax, j.bx) - 4f) / Bucket)), i1 = Math.Min(bucketCols - 1, (int)((Math.Max(j.ax, j.bx) + 4f) / Bucket));
            int j0 = Math.Max(0, (int)((Math.Min(j.az, j.bz) - 4f) / Bucket)), j1 = Math.Min(bucketRows - 1, (int)((Math.Max(j.az, j.bz) + 4f) / Bucket));
            for (int r = j0; r <= j1; r++)
                for (int k = i0; k <= i1; k++)
                    (buckets[r * bucketCols + k] ?? (buckets[r * bucketCols + k] = new List<int>())).Add(index);
        }
    }

    // The nearest point of a piece to (x, z) (t: 0 at a, 1 at b), and how far it is
    static float Nearest(float x, float z, Piece p, out float nx, out float nz, out float t)
    {
        float dx = p.bx - p.ax, dz = p.bz - p.az, l = dx * dx + dz * dz;
        t = l > 0f ? ((x - p.ax) * dx + (z - p.az) * dz) / l : 0f;
        t = t < 0f ? 0f : t > 1f ? 1f : t;
        nx = p.ax + dx * t;
        nz = p.az + dz * t;
        return (float)Math.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z));
    }

    static bool Matters(WorldLineKind kind)
    {
        switch (kind)
        {
            case WorldLineKind.WideRoad: case WorldLineKind.Road: case WorldLineKind.Track: case WorldLineKind.Footpath:
            case WorldLineKind.SmallPath: case WorldLineKind.FaintPath: case WorldLineKind.Ride: case WorldLineKind.Railway: case WorldLineKind.Tram:
            case WorldLineKind.Stream: case WorldLineKind.SmallStream: case WorldLineKind.Ditch: case WorldLineKind.NarrowMarsh:
            case WorldLineKind.Cliff: case WorldLineKind.SmallCliff: case WorldLineKind.HighFence: case WorldLineKind.HighWall:
            case WorldLineKind.Wall: case WorldLineKind.RuinedWall: case WorldLineKind.Fence: case WorldLineKind.RuinedFence: case WorldLineKind.Log:
            case WorldLineKind.Hedge: case WorldLineKind.Barrier: case WorldLineKind.Stairs: case WorldLineKind.Bridge:
                return true;
            default:
                return false;
        }
    }

    // ---- Heights ----

    // The map's own heights (without the small bumps the 3D pieces add); used before a piece is built
    public float MapHeight(double e, double n) => heights != null ? heights.At(e, n) : 0f;

    public bool OnMap(double e, double n) => e > layer.minE + 1 && n > layer.minN + 1 && e < maxE - 1 && n < maxN - 1;

    // ---- The ground at a place ----

    public Ground At(double e, double n) => At(e, n, true);

    bool OpenBesideOutline(byte cell, double e, double n)
    {
        int b = cell & WorldCell.BaseMask;
        WorldAreaKind kind = b == WorldCell.Impassable ? WorldAreaKind.Impassable
                           : b == WorldCell.Water ? WorldAreaKind.Water : WorldAreaKind.None;
        if (kind == WorldAreaKind.None || gardens == null) return false;
        if (!(kind == WorldAreaKind.Impassable ? hasImpassableOutlines : hasWaterOutlines)) return false;
        return gardens.EdgeDist(e, n, 2.6f, kind) < 2.6f && !gardens.Inside(e, n, kind);
    }

    // On asphalt the 3D world draws where the map's 2 m cell is something else (the smooth edges of streets, a tarmac
    // road's full width, a paved path drawn as a line): the runner runs and sounds as on asphalt there (2026-12-17)
    public void OnDrawnPaving(ref Ground g)
    {
        if (g.blocked || g.stairs || g.surface == Surface.Paved || g.surface == Surface.Road || g.surface == Surface.Water) return;
        g.speed = Math.Max(g.speed, asphalt);
        g.rough = Math.Min(g.rough, 0.3f);
        g.surface = Surface.Paved;
    }

    // tunnels false: as if there were none, the ground on top of them
    Ground At(double e, double n, bool tunnels)
    {
        var g = new Ground { speed = 1f, rough = 1f, surface = Surface.Forest };
        if (!OnMap(e, n))
        {
            g.blocked = true;
            return g;
        }
        byte cell = layer.At(e, n);
        float forest = speeds.Ground(TerrainKind.Forest, 1f);
        switch (cell & WorldCell.BaseMask)
        {
            case WorldCell.Open: g.speed = areaSpeed[WorldCell.Open]; g.rough = 0.7f; g.surface = Surface.Open; break;
            case WorldCell.OpenTrees: g.speed = areaSpeed[WorldCell.OpenTrees]; g.rough = 0.75f; g.surface = Surface.Open; break;
            case WorldCell.RoughOpen: g.speed = areaSpeed[WorldCell.RoughOpen]; g.rough = 1.3f; g.surface = Surface.Rough; break;
            case WorldCell.RoughOpenTrees: g.speed = areaSpeed[WorldCell.RoughOpenTrees]; g.rough = 1.25f; g.surface = Surface.Rough; break;
            case WorldCell.LightGreen: g.speed = areaSpeed[WorldCell.LightGreen]; g.rough = 1.35f; g.surface = Surface.Thicket; break;
            case WorldCell.Green: g.speed = areaSpeed[WorldCell.Green]; g.rough = 1.55f; g.surface = Surface.Thicket; break;
            case WorldCell.DarkGreen:
                g.speed = areaSpeed[WorldCell.DarkGreen]; g.rough = 1.7f; g.surface = Surface.Thicket;
                if (oldSprintGreen) g.blocked = true;   // ISSprOM 410: impassable vegetation (maps imported before the Impassable cell)
                break;
            case WorldCell.Cultivated: g.speed = areaSpeed[WorldCell.Cultivated]; g.rough = 0.8f; g.surface = Surface.Open; break;
            // In Snow a lake is frozen and can be run on (2026-12-17, Anders chose it): ice with snow, about as quick as
            // open land
            case WorldCell.Water:
                if (ExtraModes.Snow) { g.speed = speeds.Ground(TerrainKind.Open, 1.05f); g.rough = 0.7f; g.surface = Surface.Water; }
                // (a stream's little pool is waded like the stream, WorldLayer.Ford)
                else if ((passable == null || !passable.sprint) && layer.Ford(e, n)) { g.speed = 0.6f * forest; g.rough = 1.3f; g.surface = Surface.Water; }
                else { g.blocked = true; g.surface = Surface.Water; }
                break;
            case WorldCell.BareRock: g.speed = areaSpeed[WorldCell.BareRock]; g.rough = 0.8f; g.surface = Surface.Rock; break;
            case WorldCell.Sand: g.speed = areaSpeed[WorldCell.Sand]; g.rough = 0.8f; g.surface = Surface.Sand; break;
            case WorldCell.Paved: g.speed = asphalt; g.rough = 0.3f; g.surface = Surface.Paved; break;
            case WorldCell.Building: g.blocked = true; g.surface = Surface.Paved; break;
            case WorldCell.Plot: g.blocked = true; g.surface = Surface.Open; break;   // a private garden: out of bounds
            case WorldCell.Impassable: g.blocked = true; g.rough = 1.7f; g.surface = Surface.Thicket; break;
            default: g.speed = forest; g.rough = 1f; g.surface = Surface.Forest; break;
        }
        // The map says how quick the 2D race is right here (maps built with RulesVersion 31 on): the same speed, whatever the
        // kind of ground. Shallow water is waded, as in 2D.
        float same = layer.GroundSpeed(e, n);
        bool exact = false;
        bool water = (cell & WorldCell.BaseMask) == WorldCell.Water;
        if (same > 0f && (water ? g.blocked : !g.blocked))   // (ice and a stream's pool are open already, with speeds of their own)
        {
            exact = true;
            g.speed = same;
            if (g.blocked) { g.blocked = false; g.rough = 1.3f; }
        }
        if (g.speed <= 0.02f) g.blocked = true;
        if (passable != null && passable.sprint)
        {
            // A town: closed exactly where the 2D race is closed. Where the map is open but the 3D world has a
            // house, water or a garden (a passage the 2D game opens), the runner runs on paving.
            bool onWay = OnWay(e, n);
            bool closed = passable.Closed(e, n) && !onWay;
            // A street or path the map draws over a garden is a way through it, as in the 2D grid (GridBuilder), though the
            // garden's outline goes on under it (2026-12-23, Ängaryd at 1546,2682: a street 8 m wide shut in its middle)
            bool street = !onWay && StreetOverGarden(cell, e, n);
            if (street) closed = false;
            // A frozen lake (Snow) is open, though the 2D race keeps it closed
            if (closed && ExtraModes.Snow && (cell & WorldCell.BaseMask) == WorldCell.Water && !passable.Purple(e, n)) closed = false;
            // Right beside an open cell, where the 3D ground itself is open (no house, water or garden) and the course
            // has not closed it, the 3D walls and fences decide (TvPassable.NearOpen: narrow gaps and footbridges)
            if (closed && !g.blocked && !passable.Purple(e, n)
                && (passable.NearOpen(e, n, passable.CellSize * 0.8) || OnTownPath(e, n) || passable.ClosedByLine(e, n))) closed = false;
            // Along a garden's edge the map's own straight line decides, not the zigzag of the 2 m cells (2026-11-23,
            // Anders): the hedge, wall or fence stands on the line, and the runner stops at it
            if (gardens != null && !street && !passable.Purple(e, n) && gardens.Near(e, n, 2.6f))
            {
                // A house's outline too, but not over a tunnel or passage through it (2026-12-03, Anders: the passage
                // under the house at Tranås 1327,1968 had an invisible wall: it lies inside the house's outline)
                // Under a hall an out-of-bounds area drawn over it closes only the street on top (TvPassable.StreetClosed;
                // RunPlayer.TunnelBlocks stops a runner there on the roof), not the floor (2026-12-10, ML test)
                // A hall's floor under a house or garden drawn over it: open too (the 2D grid opens the hall's cells; the
                // house stands on the street over the roof, 2026-12-11, ML test north hall at 2911,1996)
                bool underHall = passable.StreetClosed(e, n) || passable.InHall(e, n);
                // A way the 2D grid has through a house, though no tunnel stands there in 3D: open at the house's edge as
                // well as further in (2026-12-31, the way in under the houses at 4113,1376 in Bergen had an invisible wall)
                if (!onWay && !underHall && gardens.Inside(e, n)
                    && !(gardens.Inside(e, n, WorldAreaKind.House) && passable.WayThrough(e, n, (we, wn) => gardens.Inside(we, wn, WorldAreaKind.House))))
                    closed = true;
                else if ((cell & WorldCell.BaseMask) == WorldCell.Plot) closed = false;
                // A house cell of the 2 m grid that reaches out over the house's wall on the map, into a street or a
                // narrow lane (2026-12-16, Oslo: lanes open on the map could not be run through): outside every house
                // outline the ground is open, and the house's own walls stop the runner (TvTownHouses)
                else if ((cell & WorldCell.BaseMask) == WorldCell.Building && !passable.Purple(e, n)) closed = false;
                // The same for impassable vegetation and water (2026-12-17, Anders: "omöjligt att springa igenom bara om det
                // är omöjligt på kartan, och att 2 meter gridet inte bestämmer"): a closed cell of theirs, outside their
                // outline on the map and near it, is open ground (maps saved with RulesVersion 23 on keep these outlines)
                else if (closed && !passable.Purple(e, n) && OpenBesideOutline(cell, e, n)) closed = false;
            }
            if (g.blocked && !closed)
            {
                exact = same > 0f;
                g.speed = exact ? same : asphalt;
                g.rough = 0.3f;
                g.surface = Surface.Paved;
            }
            g.blocked = closed;
            if (closed) return g;
        }
        // A road or path drawn across an out-of-bounds area (olive green) may be run on (2026-12-03, Anders on Ängaryd
        // Forest at 2280,3006: an asphalt road through the olive area had an invisible wall)
        bool roadOpens = g.blocked && (cell & WorldCell.BaseMask) == WorldCell.Plot;
        if (outOfBounds.Count > 0)
        {
            float ox = (float)(e - layer.minE), oz = (float)(n - layer.minN);
            foreach (float[] poly in outOfBounds)
            {
                if (Inside(poly, ox, oz)) { g.blocked = true; roadOpens = false; break; }
            }
        }
        if ((cell & WorldCell.Marsh) != 0)
        {
            // (never quicker than the marsh alone, as in GridBuilder)
            if (!exact) g.speed = Math.Min(marshSpeed, g.speed * marshSpeed / Math.Max(0.05f, forest));
            g.rough = Math.Max(g.rough, 1.35f);
            g.surface = Surface.Marsh;
        }
        if ((cell & WorldCell.Undergrowth) != 0)
        {
            if (!exact) g.speed = Math.Min(g.speed, undergrowthSpeed);
            g.rough = Math.Max(g.rough, 1.3f);
            if (g.surface == Surface.Forest) g.surface = Surface.Rough;
        }
        if ((cell & WorldCell.Stony) != 0)
        {
            if (!exact) g.speed *= stonyFactor;
            g.rough = Math.Max(g.rough, 1.45f);
        }
        if ((cell & WorldCell.Boulders) != 0)
        {
            if (!exact) g.speed *= boulderFactor;
            g.rough = Math.Max(g.rough, 1.6f);
        }

        // Roads, paths and streams close by
        float x = (float)(e - layer.minE), z = (float)(n - layer.minN);
        List<int> near = BucketAt(x, z);
        if (near == null) return g;
        // Through water only the slowest one counts, once (2026-11-26, Anders on Fossum: a stream took ages to cross:
        // each piece of its line slowed the runner again where two met, 0.4 x 0.4 = 0.16 of the speed)
        float wetSpeed = 1f;
        bool frozen = ExtraModes.Snow;
        if (roadOpens)
        {
            foreach (int index in near)
            {
                Piece p = pieces[index];
                float half = RoadHalf(p.kind);
                if (half > 0f && Dist(x, z, p) <= half) { g.blocked = false; g.speed = 0.01f; g.rough = 2f; break; }
            }
        }
        foreach (int index in near)
        {
            Piece p = pieces[index];
            float d = Dist(x, z, p);
            switch (p.kind)
            {
                case WorldLineKind.WideRoad: OnTrack(ref g, d, 3f, Way(TerrainKind.Road, 1.5f * SymbolRules.WayBoost), 0.3f, Surface.Road); break;
                case WorldLineKind.Road: OnTrack(ref g, d, 2.2f, Way(TerrainKind.Road, 1.4f * SymbolRules.WayBoost), 0.32f, Surface.Road); break;
                case WorldLineKind.Track: OnTrack(ref g, d, 1.7f, Way(TerrainKind.Road, 1.35f * SymbolRules.WayBoost), 0.4f, Surface.Path); break;
                case WorldLineKind.Footpath: OnTrack(ref g, d, 1.1f, Way(TerrainKind.Path, 1.25f * SymbolRules.WayBoost), 0.5f, Surface.Path); break;
                case WorldLineKind.SmallPath: OnTrack(ref g, d, 0.9f, Way(TerrainKind.Path, 1.2f * SymbolRules.WayBoost), 0.55f, Surface.Path); break;
                case WorldLineKind.FaintPath: OnTrack(ref g, d, 0.8f, Way(TerrainKind.Path, 1.1f * SymbolRules.WayBoost), 0.65f, Surface.Path); break;
                case WorldLineKind.Ride: OnTrack(ref g, d, 1.8f, Way(TerrainKind.Path, 1.15f * SymbolRules.WayBoost), 0.7f, Surface.Open); break;
                case WorldLineKind.Railway: OnTrack(ref g, d, 2.4f, 1.3f, 0.9f, Surface.Rock); break;
                // Tram rails lie flush in the street: as fast as the road
                case WorldLineKind.Tram: OnTrack(ref g, d, 1.6f, Way(TerrainKind.Road, 1.4f), 0.32f, Surface.Road); break;
                // A crossable stream is only a little slower than a small one (2026-11-26, Anders)
                // In Snow the streams are frozen (2026-12-17, Anders): ice with snow on it, only a little slower
                case WorldLineKind.SmallStream:
                    if (d < 0.7f) { wetSpeed = Math.Min(wetSpeed, frozen ? 0.92f : 0.7f); g.rough = Math.Max(g.rough, 1.3f); g.surface = Surface.Water; }
                    break;
                case WorldLineKind.Stream:
                    if (d < 1.4f) { wetSpeed = Math.Min(wetSpeed, frozen ? 0.9f : 0.6f); g.rough = Math.Max(g.rough, 1.4f); g.surface = Surface.Water; }
                    break;
                case WorldLineKind.Ditch:
                    if (d < 0.6f) { wetSpeed = Math.Min(wetSpeed, 0.85f); g.rough = Math.Max(g.rough, 1.2f); g.ditch = !frozen; }
                    break;
                case WorldLineKind.NarrowMarsh:
                    if (d < 1.2f) { wetSpeed = Math.Min(wetSpeed, 0.8f); g.rough = Math.Max(g.rough, 1.3f); g.surface = Surface.Marsh; }
                    break;
            }
        }
        g.speed *= wetSpeed;
        // On a bridge or in a tunnel: a hard, quick way, whatever is under or round it
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (!IsWay(p.kind) || (!tunnels && p.kind == TunnelKind)) continue;
            if (Dist(x, z, p) > p.way) continue;
            g.blocked = false;
            g.speed = Math.Max(g.speed, asphalt);
            g.rough = 0.3f;
            g.surface = Surface.Paved;
            break;
        }
        // On stairs: up as quick as a road, down slowly (2026-11-20, Anders; RunPlayer.Speed slows the way down)
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (!IsStairs(p.kind) || Dist(x, z, p) > 1.2f) continue;
            g.blocked = false;
            g.speed = SymbolRules.StairsSpeed * forest;
            g.stairs = true;
            g.rough = 1.2f;
            g.surface = Surface.Paved;
            break;
        }
        return g;
    }

    // On a bridge or in a tunnel
    bool OnWay(double e, double n)
    {
        float x = (float)(e - layer.minE), z = (float)(n - layer.minN);
        List<int> near = BucketAt(x, z);
        if (near == null) return false;
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (IsWay(p.kind) && Dist(x, z, p) <= p.way) return true;
        }
        return false;
    }

    // On a street or path drawn over a garden (olive green), where the 2D grid lets a runner through. Not where a house or
    // an out-of-bounds area lies there too, nor where the course has closed it.
    bool StreetOverGarden(byte cell, double e, double n)
    {
        int b = cell & WorldCell.BaseMask;
        if (gardens == null || b == WorldCell.Building || b == WorldCell.Water || b == WorldCell.Impassable) return false;
        if (passable.Purple(e, n) || !gardens.Inside(e, n, WorldAreaKind.Garden) || !OnTownPath(e, n)) return false;
        if (gardens.Inside(e, n, WorldAreaKind.House) || gardens.Inside(e, n, WorldAreaKind.OutOfBounds)) return false;
        return !passable.Closed(e, n) || passable.NearOpen(e, n, passable.CellSize * 0.8);
    }

    // On a path or paved way of a town, as the map draws it
    bool OnTownPath(double e, double n)
    {
        float x = (float)(e - layer.minE), z = (float)(n - layer.minN);
        List<int> near = BucketAt(x, z);
        if (near == null) return false;
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (p.kind == TownPathKind && Dist(x, z, p) <= p.way) return true;
            // (stairs too: the 2D grid opens them over a garden just the same, 2026-12-23, Oslo at 1833,3090)
            if (IsStairs(p.kind) && Dist(x, z, p) <= 1.2f) return true;
        }
        return false;
    }

    // How far from its middle a road or path is run on (the same widths as OnTrack below); 0 for any other line
    static float RoadHalf(WorldLineKind k)
    {
        switch (k)
        {
            case WorldLineKind.WideRoad: return 3f;
            case WorldLineKind.Road: return 2.2f;
            case WorldLineKind.Track: return 1.7f;
            case WorldLineKind.Footpath: return 1.1f;
            case WorldLineKind.SmallPath: return 0.9f;
            case WorldLineKind.FaintPath: return 0.8f;
            case WorldLineKind.Ride: return 1.8f;       // (not a railway: SymbolRules, keepsClosed)
            default: return 0f;
        }
    }

    float Way(TerrainKind kind, float normal)
    {
        float speed = speeds.Line(kind, normal);
        return sprintTown ? Math.Min(speed, asphalt) : speed;
    }

    static void OnTrack(ref Ground g, float d, float half, float speed, float rough, Surface surface)
    {
        if (d > half || g.blocked) return;
        if (speed > g.speed || rough < g.rough)
        {
            g.speed = Math.Max(g.speed, speed);
            g.rough = Math.Min(g.rough, rough);
            g.surface = surface;
        }
    }

    // ---- Where the runner cannot go ----

    // Out of bounds on the street over a hall, open on its floor (TvPassable.StreetClosed)
    // or a house or garden drawn over the hall (it stands on the street; the floor under it is open, as in 2D)
    public bool StreetClosed(double e, double n) => passable != null
        && (passable.StreetClosed(e, n) || (gardens != null && passable.InHall(e, n) && gardens.Inside(e, n)));

    // On top of a forest map's tunnel: closed as the map has it there (an out-of-bounds strip along the railway), though
    // the way under is open (RunPlayer.TunnelBlocks)
    // In a town: a forbidden area drawn on the street over the way (2026-12-12, Anders on the ML test map at 3378,1830, solid
    // purple on a bridge: "förbjudet på övervåningen och undervåningen kan man springa igenom")
    public bool RoofClosed(double e, double n) => forestTunnels ? At(e, n, false).blocked
        : (gardens != null && gardens.Inside(e, n, WorldAreaKind.OutOfBounds)) || HouseOver(e, n);

    // Out of bounds drawn on the street right beside a town's tunnel (2026-12-27, Anders on the ML test map at 3037,1644):
    // the tunnel's way is a little wider than its roof, and in that strip the purple area was open
    public bool ClosedBesideTunnel(double e, double n)
    {
        if (forestTunnels || gardens == null || !gardens.Inside(e, n, WorldAreaKind.OutOfBounds)) return false;
        float x = (float)(e - layer.minE), z = (float)(n - layer.minN);
        List<int> near = BucketAt(x, z);
        if (near == null) return false;
        bool tunnel = false;
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (IsStairs(p.kind) ? Dist(x, z, p) <= 1.2f : (p.kind == BridgeKind || p.kind == CourseBridgeKind) && Dist(x, z, p) <= p.way) return false;
            // (the map's own dashed side lines, plain Bridge lines, each have a way of 1.4 m round them too)
            if (p.kind != TunnelKind) continue;
            // In the middle of the way itself it is not beside it (2026-12-31: at 2769,3069 on Bergen the tunnel's roof stops
            // before the map's own line does, and an invisible wall stood right across the way in)
            float d = Dist(x, z, p);
            if (d <= p.way * 0.55f) return false;
            if (d <= p.way + 2f) tunnel = true;
        }
        return tunnel;
    }

    // A house stands over a town's tunnel here (dark grey on the map): the runner goes through under it, never on top
    // (2026-12-26, Anders in Tranås at 1318,1943: "du ska inte kunna springa på toppen av tunnlar om det är mörkgrått").
    // A canopy (light grey) is no house: under it, on the tunnel's roof, one runs as on the street
    public bool HouseOver(double e, double n) => !forestTunnels && mapHouses != null && mapHouses.At(e, n) >= 0;

    // Beside a town's tunnel inside the house that stands over it (2026-12-27, Anders on the ML test map at 3044,1658: from
    // the canopy's terrace one ran along the tunnel's edge into the house, whose walls are not drawn from inside, so it
    // was invisible). The map's dashed side lines open 1.4 m of the house round them; the way itself is only in the tunnel.
    // A quarter of a metre in from the house's wall, so nobody is stopped at the tunnel's mouth.
    public bool HouseBesideTunnel(double e, double n)
    {
        const double In = 0.25;
        if (!HouseOver(e, n) || !HouseOver(e + In, n) || !HouseOver(e - In, n) || !HouseOver(e, n + In) || !HouseOver(e, n - In)) return false;
        float x = (float)(e - layer.minE), z = (float)(n - layer.minN);
        List<int> near = BucketAt(x, z);
        if (near == null) return false;
        bool tunnel = false, close = false, dashed = false;
        foreach (int index in near)
        {
            Piece p = pieces[index];
            float d = Dist(x, z, p);
            if (IsStairs(p.kind) ? d <= 1.2f : (p.kind == BridgeKind || p.kind == CourseBridgeKind) && d <= p.way) return false;
            if (p.kind == WorldLineKind.Bridge && d <= p.way) dashed = true;
            if (p.kind != TunnelKind) continue;
            if (d <= p.way + 2.5f) tunnel = true;
            if (d <= p.way + 7f) close = true;    // (a side line that runs on past the tunnel, 2860,1531)
        }
        // (or into a small house by the tunnel, shut on the 2D map too: 2305,2540)
        return tunnel || dashed && (close || passable != null && passable.Closed(e, n));
    }

    // True when a runner reach metres wide cannot stand here: impassable ground, an impassable cliff, a high fence or wall
    public bool Blocked(double e, double n, float reach) => Blocked(e, n, reach, null);

    // reaches: given how high a thing stands over the ground at (e, n) in the 3D world, does it reach up to the runner?
    // A wall or house down on the ground under a bridge stands far below a runner on the deck, so it is not in the way
    // there; one drawn on the bridge itself stands on the deck and still is (2026-12-18, Anders on ML test: "de murarna
    // ska inte sticka upp och orsaka någonting på toppen av bron", but a maze on a bridge must still work)
    public bool Blocked(double e, double n, float reach, Func<float, bool> reaches)
    {
        Ground spot = At(e, n);
        if (spot.blocked && (reaches == null || reaches(CellHeight(spot)))) return true;
        float x = (float)(e - layer.minE), z = (float)(n - layer.minN);
        List<int> near = BucketAt(x, z);
        if (near == null) return false;
        // The course's own barriers first: they stop a runner on stairs, on a bridge and in a tunnel too
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (p.kind == CourseLineKind && Hits(x, z, p, reach) && !OnCourseBridge(near, x, z)) return true;
        }
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if ((IsWay(p.kind) && Dist(x, z, p) < p.way) || (IsStairs(p.kind) && Dist(x, z, p) < 1.2f)) return false;
        }
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (Impassable(p.kind) && !p.ice && Hits(x, z, p, reach) && (reaches == null || reaches(LineHeight(p.kind))))
                return true;
        }
        return false;
    }

    // The course setter's barriers close stairs, bridges and tunnels as they do in 2D. Before 2026-12-29 everything beside
    // the middle of such a way was open, the barriers drawn right across it too: one ran straight through the tape (Anders:
    // "kolla om man på riktigt kan det"). Only the course's own bridges lead over them, as in 2D (ForbiddenAreas.OpenBridges).
    bool OnCourseBridge(List<int> near, float x, float z)
    {
        foreach (int index in near)
            if (pieces[index].kind == CourseBridgeKind && Dist(x, z, pieces[index]) < pieces[index].way) return true;
        return false;
    }

    // About how high the 3D world builds what blocks the runner, over the ground it stands on
    static float CellHeight(Ground g) => g.surface == Surface.Water ? 0.5f : g.surface == Surface.Paved ? 5f : 2f;

    static float LineHeight(WorldLineKind k)
    {
        if (k == CourseLineKind || k == DeckWallKind) return 1000f;    // always in the way
        switch (k)
        {
            case WorldLineKind.Cliff: return 2.5f;
            case WorldLineKind.Barrier: return 1.2f;
            default: return 2f;     // a high wall, fence or hedge
        }
    }

    // How far from a line's middle the runner (reach metres to its side) stops: its own reach and about half of what
    // the 3D world builds there (TvWorldBuilder.Structures: a high wall 0.68 m wide with its cap, a hedge about 1 m, a
    // fence's posts and mesh), so the eyes stay just out of it. Before 2026-11-27 every line kept 0.45 m and a high
    // wall or hedge also had solids of 0.55 and 0.6 m round it (0.85-0.9 m from its middle): two walls 1.5 m apart on
    // the map, an opening that shows, were shut in 3D.
    static float Side(WorldLineKind k, float reach)
    {
        switch (k)
        {
            case WorldLineKind.HighWall: return reach + 0.3f;
            case WorldLineKind.Hedge: return reach + 0.45f;
            case WorldLineKind.Cliff: return Math.Max(0.45f, reach + 0.2f);
            default: return reach + 0.1f;       // a high fence, tape, a course boundary
        }
    }

    // Lines whose ends are square, as the map draws them (a cliff tapers off, so it keeps a round end)
    static bool Squared(WorldLineKind k) => k == WorldLineKind.HighWall || k == WorldLineKind.HighFence || k == WorldLineKind.Hedge;

    // The runner at (x, z) is too close to a piece of a blocking line. Beside the line it keeps Side(); past a real
    // end of the line (capA/capB) only its own reach and a little more, so it gets through the gap between two
    // walls or a wall and a house that the map shows (2026-11-27, Anders)
    static bool Hits(float x, float z, Piece p, float reach)
    {
        float side = Side(p.kind, reach);
        float dx = p.bx - p.ax, dz = p.bz - p.az, len = (float)Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-4f) return (x - p.ax) * (x - p.ax) + (z - p.az) * (z - p.az) < side * side;
        float ux = dx / len, uz = dz / len;
        float u = (x - p.ax) * ux + (z - p.az) * uz, v = Math.Abs(-(x - p.ax) * uz + (z - p.az) * ux);
        if (u >= 0f && u <= len) return v < side;
        float over = u < 0f ? -u : u - len;
        bool square = Squared(p.kind) && (u < 0f ? p.capA : p.capB);
        if (!square) return over * over + v * v < side * side;
        // Past the square end: kept reach and 5 cm from its end face, and round its corners
        float end = reach + 0.05f;
        if (over >= end) return false;
        if (v <= side - end) return true;
        float cv = v - (side - end);
        return over * over + cv * cv < end * end;
    }

    // True when the step from a to b goes over something a runner jumps (a stone wall, a fence, a fallen trunk), or
    // through an impassable cliff, fence or wall (then blocked is true)
    // A small cliff (smallCliff true) is a passable rock face of about 1.5 m: a runner jumps down it or climbs up it
    public bool Crosses(double ae, double an, double be, double bn, out float height, out bool blocked, out bool smallCliff)
    {
        height = 0f;
        blocked = false;
        smallCliff = false;
        float ax = (float)(ae - layer.minE), az = (float)(an - layer.minN), bx = (float)(be - layer.minE), bz = (float)(bn - layer.minN);
        List<int> near = BucketAt((ax + bx) / 2f, (az + bz) / 2f);
        if (near == null) return false;
        bool any = false;
        // A deck's walls and the course's barriers first: the deck's own tunnel lines run along its walls, and on a way
        // nothing else is in the way
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (p.kind == CourseLineKind && OnCourseBridge(near, (ax + bx) / 2f, (az + bz) / 2f)) continue;
            if ((p.kind != DeckWallKind && p.kind != CourseLineKind) || !Intersect(ax, az, bx, bz, p.ax, p.az, p.bx, p.bz)) continue;
            blocked = true;
            return true;
        }
        // Through a tunnel, over a bridge or on stairs nothing is in the way
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if ((IsWay(p.kind) || IsStairs(p.kind)) && Dist((ax + bx) / 2f, (az + bz) / 2f, p) < Math.Max(1.6f, p.way)) return false;
        }
        foreach (int index in near)
        {
            Piece p = pieces[index];
            if (p.ice) continue;
            float h;
            switch (p.kind)
            {
                case WorldLineKind.Wall: h = 0.8f; break;
                case WorldLineKind.RuinedWall: h = 0.4f; break;
                case WorldLineKind.Fence: h = 1f; break;
                case WorldLineKind.RuinedFence: h = 0.6f; break;
                case WorldLineKind.Log: h = 0.45f; break;
                case WorldLineKind.Cliff: case WorldLineKind.HighFence: case WorldLineKind.HighWall:
                case WorldLineKind.Hedge: case WorldLineKind.Barrier: case CourseLineKind: case DeckWallKind: h = -1f; break;
                case WorldLineKind.SmallCliff: h = -2f; break;
                default: continue;
            }
            if (!Intersect(ax, az, bx, bz, p.ax, p.az, p.bx, p.bz)) continue;
            if (h == -2f) smallCliff = true;
            else if (h < 0f) blocked = true;
            else height = Math.Max(height, h);
            any = true;
        }
        return any;
    }

    // Within a metre and a bit of a passable cliff's line
    public bool BySmallCliff(double e, double n)
    {
        float x = (float)(e - layer.minE), z = (float)(n - layer.minN);
        List<int> near = BucketAt(x, z);
        if (near == null) return false;
        foreach (int index in near)
            if (pieces[index].kind == WorldLineKind.SmallCliff && Dist(x, z, pieces[index]) < 1.3f) return true;
        return false;
    }

    // How far the nearest line of this kind group is, for the sounds and for the hurdles ahead (null = far)
    List<int> BucketAt(float x, float z)
    {
        int i = (int)(x / Bucket), j = (int)(z / Bucket);
        if (i < 0 || j < 0 || i >= bucketCols || j >= bucketRows) return null;
        return buckets[j * bucketCols + i];
    }

    // Lines nobody gets over or through
    static bool Impassable(WorldLineKind k) =>
        k == WorldLineKind.Cliff || k == WorldLineKind.HighFence || k == WorldLineKind.HighWall || k == WorldLineKind.Hedge
        || k == WorldLineKind.Barrier || k == CourseLineKind || k == DeckWallKind;

    // Even-odd test: is (x, z) inside the closed ring xy (x0, z0, x1, z1, ...)?
    static bool Inside(float[] xy, float x, float z)
    {
        bool inside = false;
        int count = xy.Length / 2;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            float xi = xy[2 * i], zi = xy[2 * i + 1], xj = xy[2 * j], zj = xy[2 * j + 1];
            if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
        }
        return inside;
    }

    static float Dist(float px, float pz, Piece p)
    {
        float dx = p.bx - p.ax, dz = p.bz - p.az, l = dx * dx + dz * dz;
        float t = l > 0f ? ((px - p.ax) * dx + (pz - p.az) * dz) / l : 0f;
        t = t < 0f ? 0f : t > 1f ? 1f : t;
        float qx = p.ax + dx * t - px, qz = p.az + dz * t - pz;
        return (float)Math.Sqrt(qx * qx + qz * qz);
    }

    static bool Intersect(float ax, float az, float bx, float bz, float cx, float cz, float dx, float dz)
    {
        float d1 = Cross(cx, cz, dx, dz, ax, az), d2 = Cross(cx, cz, dx, dz, bx, bz);
        float d3 = Cross(ax, az, bx, bz, cx, cz), d4 = Cross(ax, az, bx, bz, dx, dz);
        return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) && ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
    }

    static float Cross(float ax, float az, float bx, float bz, float px, float pz) => (bx - ax) * (pz - az) - (bz - az) * (px - ax);
}
