using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Everything on the map a runner can read itself in on (stones, knolls, paths, streams ...), in metres, for the
// forest mistakes (ForestMistakes). Built once per map from the same GeoJSON files GeoJsonSpawner reads.
// Each object gets a group (same kind of thing: "a stone", "a small path") and a clarity: how easy it is to see
// and to be sure of, from 1 (a big road, a lake) down to 0.15 (a vegetation boundary).
public static class MapFeatureIndex
{
    public struct Point { public Vector2 p; public int group; public float clarity; public float unique; }
    public struct Sample { public Vector2 p; public int line; public int group; public float clarity; public float see; public bool distinct; public bool roadSure; public bool junction; }
    // The edge of ground nobody can enter (houses, gardens, olive green, lakes): clear to see.
    // small = a house or a plot, which has a shape of its own; the map edge or a big lake does not.
    public struct AreaEdge { public Vector2 p; public int area; public bool small; public int size; }
    // A hill top with at least 12 m rise over the ground round it. size = how far from the top you still feel on it.
    public struct Hill { public Vector2 p; public float height; public float clarity; public float size; }

    public static List<Point> points = new List<Point>();
    public static List<Sample> samples = new List<Sample>();
    public static List<AreaEdge> areas = new List<AreaEdge>();
    public static List<Hill> hills = new List<Hill>();
    static float[,] speed, heights;
    static int rows, cols; static float cellMetres;
    public static bool Ready { get; private set; }

    // Spatial hash, 25 m buckets
    const float Bucket = 25f;
    // A place in a bucket, with its position beside its number: a search looks at very many of them
    struct Near { public Vector2 p; public int i; }
    static readonly Dictionary<long, List<Near>> pointBuckets = new Dictionary<long, List<Near>>();
    static readonly Dictionary<long, List<Near>> sampleBuckets = new Dictionary<long, List<Near>>();
    static readonly Dictionary<long, List<Near>> areaBuckets = new Dictionary<long, List<Near>>();
    public const int LineGroupOffset = 10000;   // signature keys: points by group, lines by group + this

    // World position <-> metres (1 world unit = metresPerUnit metres, the grid's cell size times 100)
    public static float metresPerUnit = 100f;

    // ---- the kinds of objects, by ISOM 2017 code (the first three digits of the layer name) ----
    // Every point and line symbol of ISOM 2017-2 has a row here. see = from how far (metres) a line is noticed;
    // most lines only when you cross or run on them.
    static bool Classify(string layer, bool line, out int group, out float clarity, out float see)
    {
        group = 0; clarity = 0f; see = 4f;
        if (string.IsNullOrEmpty(layer) || layer.Length < 3 || !int.TryParse(layer.Substring(0, 3), out int code)) return false;
        int full = 0;
        if (layer.Length >= 6) int.TryParse(layer.Substring(0, 6), out full);
        group = code;
        if (!line)
        {
            switch (code)
            {
                // land forms
                case 104: clarity = 0.3f; return true;                          // earth bank (shortest size)
                case 109: clarity = 0.45f; return true;                         // small knoll
                case 110: group = 109; clarity = 0.45f; return true;            // small elongated knoll
                case 111: clarity = 0.3f; return true;                          // small depression
                case 112: clarity = 0.35f; return true;                         // pit
                case 113: clarity = 0.2f; return true;                          // broken ground
                case 115: clarity = 0.35f; return true;                         // prominent landform feature
                // rock and boulders
                case 202: clarity = 0.35f; return true;                         // cliff (shortest size)
                case 203: clarity = 0.5f; return true;                          // rocky pit, cave
                case 204: clarity = 0.35f; return true;                         // boulder
                case 205: clarity = 0.6f; return true;                          // large boulder
                case 206: group = 205; clarity = 0.75f; return true;            // gigantic boulder
                case 207: clarity = 0.5f; return true;                          // boulder cluster
                case 208: case 209: group = 208; clarity = 0.2f; return true;   // boulder field
                // water and marsh
                case 303: clarity = 0.4f; return true;                          // waterhole
                case 308: clarity = 0.3f; return true;                          // marsh (smallest size)
                case 311: clarity = 0.4f; return true;                          // well, fountain, water tank
                case 312: clarity = 0.25f; return true;                         // spring
                case 313: clarity = 0.35f; return true;                         // prominent water feature
                // vegetation
                case 417: clarity = 0.35f; return true;                         // prominent large tree
                case 418: clarity = 0.25f; return true;                         // prominent bush or tree
                case 419: clarity = 0.35f; return true;                         // prominent vegetation feature
                // man-made
                case 512: clarity = 0.7f; return true;                          // footbridge
                case 519: clarity = 0.5f; return true;                          // crossing point
                case 521: clarity = 0.9f; return true;                          // building (smallest size)
                case 522: group = 521; clarity = 0.8f; return true;             // canopy
                case 523: clarity = 0.55f; return true;                         // ruin
                case 524: clarity = 0.9f; return true;                          // high tower
                case 525: clarity = 0.6f; return true;                          // small tower
                case 526: clarity = full == 526000 ? 0.3f : 0.2f; return true;  // cairn
                case 527: clarity = 0.5f; return true;                          // fodder rack
                case 530: clarity = 0.4f; return true;                          // prominent man-made feature (ring)
                case 531: clarity = 0.4f; return true;                          // prominent man-made feature (x)
            }
            return false;
        }
        switch (code)
        {
            // land forms
            case 104: clarity = 0.4f; return true;                              // earth bank
            case 105: clarity = 0.5f; return true;                              // earth wall
            case 106: group = 105; clarity = 0.3f; return true;                 // ruined earth wall
            case 107: clarity = 0.5f; return true;                              // erosion gully
            case 108: group = 107; clarity = 0.3f; return true;                 // small erosion gully
            // rock
            case 201: clarity = 0.75f; see = 8f; return true;                   // impassable cliff
            case 202: clarity = 0.4f; return true;                              // cliff
            case 215: clarity = 0.5f; return true;                              // trench
            // water
            case 301: clarity = 1.0f; see = 25f; return true;                   // lake shore, uncrossable river
            case 304: clarity = 0.8f; return true;                              // crossable watercourse
            case 305: clarity = 0.5f; return true;                              // small crossable watercourse
            case 306: clarity = 0.3f; return true;                              // minor / seasonal water channel
            case 307: clarity = 0.6f; return true;                              // uncrossable marsh edge
            case 309: clarity = 0.25f; return true;                             // narrow marsh
            // vegetation
            case 415: clarity = 0.45f; return true;                             // distinct cultivation boundary
            case 416: clarity = 0.2f; return true;                              // distinct vegetation boundary
            // roads and paths
            case 501: case 502: group = 501; clarity = 1.0f; see = 10f; return true;   // wide road
            case 503: clarity = 0.9f; see = 8f; return true;                    // road
            case 504: clarity = 0.9f; see = 6f; return true;                    // vehicle track
            case 505: clarity = 0.8f; return true;                              // footpath
            case 506: clarity = 0.6f; return true;                              // small footpath
            case 507: clarity = 0.35f; return true;                             // less distinct small footpath
            case 508: clarity = 0.4f; return true;                              // narrow ride
            case 509: clarity = 1.0f; see = 15f; return true;                   // railway
            case 510: clarity = 0.8f; see = 20f; return true;                   // power line, cableway, ski lift
            case 511: clarity = 1.0f; see = 40f; return true;                   // major power line
            case 512: clarity = 0.8f; return true;                              // bridge, tunnel
            // walls and fences
            case 513: clarity = 0.6f; return true;                              // wall
            case 514: group = 513; clarity = 0.4f; return true;                 // ruined wall
            case 515: clarity = 0.9f; see = 8f; return true;                    // impassable wall
            case 516: clarity = 0.7f; return true;                              // fence
            case 517: group = 516; clarity = 0.4f; return true;                 // ruined fence
            case 518: clarity = 0.9f; see = 8f; return true;                    // impassable fence
            case 523: clarity = 0.5f; return true;                              // ruin
            case 528: clarity = 0.6f; return true;                              // prominent line feature
            case 529: clarity = 0.85f; see = 8f; return true;                   // prominent impassable line feature
            case 532: clarity = 0.7f; return true;                              // stairway
        }
        return false;
    }
    public const int BigCliff = 2010;      // an impassable cliff, or a passable one at least 40 m long
    public const int Pylon = 5100;         // a pylon of a power line
    // Lines whose corners you can tell where you are from (a field corner, a bend of a wall or a fence)
    static bool HasCorners(int g) => g == 415 || g == 513 || g == 515 || g == 516 || g == 518 || g == 529 || g == 105;

    public struct Mapping
    {
        public int rows, cols; public float cellSize, minx, miny, maxx, maxy;
        // Same as GeoJsonSpawner's mapping, without rounding to the cell, in metres
        public Vector2 ToMetres(float x, float y, float mpu)
        {
            float u = (x - minx) / (maxx - minx), v = (y - miny) / (maxy - miny);
            float wx = u * (cols - 1) * cellSize + cellSize / 2f - cols * cellSize / 2f;
            float wy = v * (rows - 1) * cellSize + cellSize / 2f - rows * cellSize / 2f;
            return new Vector2(wx * mpu, wy * mpu);
        }
    }

    // Runs in a background thread
    public static void Build(List<MapFeatures> files, Mapping map, float mpu, float[,] speedGrid, float[,] heightGrid, byte[] kinds = null, int generation = -1)
    {
        if (generation >= 0 && generation != Generation) return;   // another map has been loaded since
        Ready = false;
        var pts = new List<Point>(); var smp = new List<Sample>();
        int lineId = 0;
        foreach (MapFeatures data in files)
        {
            for (int f = 0; f < data.Count; f++)
            {
                MapFeatures.Kind type = data.KindOf(f);
                if ((type != MapFeatures.Kind.Point && type != MapFeatures.Kind.Line) || data.PartEnd(f) == data.FirstPart(f)) continue;
                string layer = data.Layer(f);
                int first0 = data.PartStart(data.FirstPart(f)), count = data.PartStart(data.PartEnd(f)) - first0;
                if (type == MapFeatures.Kind.Point && Classify(layer, false, out int g, out float cl, out float _))
                {
                    Vector2 at = data.At(first0);
                    pts.Add(new Point { p = map.ToMetres(at.x, at.y, mpu), group = g, clarity = cl });
                }
                else if (type == MapFeatures.Kind.Line && count >= 2 && Classify(layer, true, out int lg, out float lc, out float see))
                {
                    int id = lineId++;
                    var corners = new List<Vector2>(count);
                    float length = 0f;
                    for (int i = 0; i < count; i++)
                    {
                        Vector2 at = data.At(first0 + i);
                        corners.Add(map.ToMetres(at.x, at.y, mpu));
                        if (i > 0) length += Vector2.Distance(corners[i - 1], corners[i]);
                    }
                    // A big cliff is something else than the many small ones
                    if (lg == 201 || (lg == 202 && length >= 40f)) { lg = BigCliff; lc = Mathf.Max(lc, 0.65f); see = 8f; }
                    int first = smp.Count;
                    Vector2 prev = corners[0];
                    for (int i = 1; i < corners.Count; i++)
                    {
                        Vector2 next = corners[i];
                        float d = Vector2.Distance(prev, next);
                        int k = Mathf.Max(1, (int)(d / 5f));
                        for (int s = 0; s < k; s++)
                            smp.Add(new Sample { p = Vector2.Lerp(prev, next, s / (float)k), line = id, group = lg, clarity = lc, see = see });
                        prev = next;
                    }
                    smp.Add(new Sample { p = prev, line = id, group = lg, clarity = lc, see = see });
                    // A sharp bend (a field corner, a corner of a fence): a place on the line you can tell
                    if (HasCorners(lg))
                        for (int k = first + 3; k < smp.Count - 3; k++)
                        {
                            Vector2 a = smp[k].p - smp[k - 3].p, b = smp[k + 3].p - smp[k].p;
                            if (a.sqrMagnitude < 36f || b.sqrMagnitude < 36f) continue;
                            if (Vector2.Dot(a.normalized, b.normalized) < 0.55f) { Sample q = smp[k]; q.distinct = true; smp[k] = q; }
                        }
                    // The pylons of a power line, where the map picture and the 3D world have them
                    if (lg == 510 || lg == 511)
                    {
                        var xy = new double[corners.Count * 2];
                        for (int i = 0; i < corners.Count; i++) { xy[2 * i] = corners[i].x; xy[2 * i + 1] = corners[i].y; }
                        foreach (var pole in MapImport.PowerPoles.Along(xy))
                            pts.Add(new Point { p = new Vector2((float)pole.x, (float)pole.y), group = Pylon, clarity = 0.7f });
                    }
                }
            }
        }
        lock (pointBuckets)
        {
            // A build for the map of an earlier race that finishes late must not replace (or stand in for) this map's
            if (generation >= 0 && generation != Generation) return;
            metresPerUnit = mpu;
            points = pts; samples = smp;
            Fill(pointBuckets, pts.Count, i => pts[i].p);
            Fill(sampleBuckets, smp.Count, i => smp[i].p);
            var near = new List<int>();
            // How many of the same kind within 80 m: one of five stones is hard to tell apart
            for (int i = 0; i < pts.Count; i++)
            {
                QueryPoints(pts[i].p, 80f, near);
                int same = 0;
                foreach (int j in near) if (pts[j].group == pts[i].group) same++;
                Point q = pts[i]; q.unique = 1f / Mathf.Max(1, same); pts[i] = q;
            }
            // A place on a line you can be sure of: a junction, or something clear right by it
            for (int i = 0; i < smp.Count; i++)
            {
                bool distinct = smp[i].distinct;   // a corner of the line itself
                QuerySamples(smp[i].p, 12f, near);
                foreach (int j in near) if (smp[j].line != smp[i].line && smp[j].clarity >= 0.35f) { distinct = true; break; }
                if (!distinct)
                {
                    QueryPoints(smp[i].p, 12f, near);
                    foreach (int j in near) if (pts[j].clarity >= 0.35f) { distinct = true; break; }
                }
                Sample q = smp[i]; q.distinct = distinct; smp[i] = q;
            }
            readability.Clear();
            BuildGround(speedGrid, heightGrid, map.cellSize * mpu);
            BuildZones(kinds, smp);
            BuildSides(smp);
            // Places on a road you are 100 % sure of: houses and gardens right by it, or a junction that is the only
            // one round here or has something clear right by it. Other junctions can be mixed up with each other.
            for (int i = 0; i < smp.Count; i++)
            {
                if (!IsRoad(smp[i].group)) continue;
                bool sure = false, junction = false;
                Vector2 ti = Tangent(smp, i);
                QuerySamples(smp[i].p, 12f, near);
                foreach (int j in near)
                {
                    if (smp[j].line == smp[i].line || !(IsRoad(smp[j].group) || smp[j].group == 505)) continue;
                    Vector2 tj = Tangent(smp, j);
                    // not the other edge line of the same road
                    if (ti != Vector2.zero && tj != Vector2.zero && Mathf.Abs(Vector2.Dot(ti, tj)) < 0.8f) { junction = true; break; }
                }
                QueryAreas(smp[i].p, 25f, near);
                foreach (int j in near) if (areas[j].size < 300) { sure = true; break; }
                if (junction && !sure)
                {
                    QueryPoints(smp[i].p, 15f, near);
                    foreach (int j in near) if (pts[j].clarity >= 0.6f) { sure = true; break; }
                }
                if (sure || junction) { Sample q = smp[i]; q.roadSure = sure; q.junction = junction; smp[i] = q; }
            }
            // A junction with no other junction within 300 m: you know which one it is
            // (looked for among the junctions only: every place on a line within 300 m took 6 s in the middle of Tranås)
            var junctions = new List<Vector2>();
            for (int i = 0; i < smp.Count; i++) if (smp[i].junction) junctions.Add(smp[i].p);
            for (int i = 0; i < smp.Count; i++)
            {
                if (!smp[i].junction || smp[i].roadSure) continue;
                bool other = false;
                foreach (Vector2 p in junctions)
                {
                    float d = (p - smp[i].p).sqrMagnitude;
                    if (d > 40f * 40f && d <= 300f * 300f) { other = true; break; }
                }
                if (!other) { Sample q = smp[i]; q.roadSure = true; smp[i] = q; }
            }
            // A place on a line next to a house or a plot is one you can be sure of too
            for (int i = 0; i < smp.Count; i++)
            {
                if (smp[i].distinct) continue;
                QueryAreas(smp[i].p, 25f, near);
                foreach (int j in near) if (areas[j].small) { Sample q = smp[i]; q.distinct = true; smp[i] = q; break; }
            }
        }
        if (generation >= 0 && generation != Generation) return;
        Ready = true;
    }

    // Each Clear starts a new build: a build started before it is thrown away when it finishes
    static int generation;
    public static int Generation => generation;
    public static int Clear() { Ready = false; return System.Threading.Interlocked.Increment(ref generation); }

    // ---- from the grid: areas you cannot enter, hills, how open the ground is ----
    public static Vector2 CellMetres(int r, int c)
        => new Vector2((c + 0.5f - cols / 2f) * cellMetres, (r + 0.5f - rows / 2f) * cellMetres);
    static bool CellOf(Vector2 m, out int r, out int c)
    {
        c = Mathf.FloorToInt(m.x / cellMetres + cols / 2f); r = Mathf.FloorToInt(m.y / cellMetres + rows / 2f);
        bool inside = r >= 0 && c >= 0 && r < rows && c < cols;
        r = Mathf.Clamp(r, 0, rows - 1); c = Mathf.Clamp(c, 0, cols - 1);
        return inside;
    }

    static void BuildGround(float[,] grid, float[,] height, float cellM)
    {
        speed = grid; cellMetres = cellM;
        areas = new List<AreaEdge>(); hills = new List<Hill>(); areaBuckets.Clear();
        if (grid == null) { heights = null; return; }
        rows = grid.GetLength(0); cols = grid.GetLength(1);
        heights = height != null && height.GetLength(0) == rows && height.GetLength(1) == cols ? height : null;
        // Closed ground in pieces (4-neighbour flood fill)
        int[,] label = new int[rows, cols];
        var size = new List<int> { 0 };
        var stack = new Stack<int>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                if (grid[r, c] > 0.05f || label[r, c] != 0) continue;
                int id = size.Count, n = 0; size.Add(0);
                label[r, c] = id; stack.Push(r * cols + c);
                while (stack.Count > 0)
                {
                    int k = stack.Pop(), rr = k / cols, cc = k % cols; n++;
                    if (rr > 0 && label[rr - 1, cc] == 0 && grid[rr - 1, cc] <= 0.05f) { label[rr - 1, cc] = id; stack.Push(k - cols); }
                    if (rr < rows - 1 && label[rr + 1, cc] == 0 && grid[rr + 1, cc] <= 0.05f) { label[rr + 1, cc] = id; stack.Push(k + cols); }
                    if (cc > 0 && label[rr, cc - 1] == 0 && grid[rr, cc - 1] <= 0.05f) { label[rr, cc - 1] = id; stack.Push(k - 1); }
                    if (cc < cols - 1 && label[rr, cc + 1] == 0 && grid[rr, cc + 1] <= 0.05f) { label[rr, cc + 1] = id; stack.Push(k + 1); }
                }
                size[id] = n;
            }
        for (int r = 1; r < rows - 1; r++)
            for (int c = 1; c < cols - 1; c++)
            {
                int id = label[r, c];
                if (id == 0 || size[id] < 3) continue;
                if (grid[r - 1, c] > 0.05f || grid[r + 1, c] > 0.05f || grid[r, c - 1] > 0.05f || grid[r, c + 1] > 0.05f)
                    areas.Add(new AreaEdge { p = CellMetres(r, c), area = id, small = size[id] < 2000, size = size[id] });
            }
        Fill(areaBuckets, areas.Count, i => areas[i].p);
        if (heights == null) return;
        // Hill tops: highest within 100 m, at least 12 m over the lowest ground within 200 m
        float[,] high = Filter(heights, 10, true), low = Filter(heights, 20, false);
        var tops = new List<Hill>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                float h = heights[r, c], rise = h - low[r, c];
                if (grid[r, c] <= 0.05f || h < high[r, c] - 0.01f || rise < 12f) continue;
                Vector2 p = CellMetres(r, c);
                bool dup = false;
                foreach (var t in tops) if ((t.p - p).sqrMagnitude < 60f * 60f) { dup = true; break; }
                if (dup) continue;
                tops.Add(new Hill { p = p, height = h, clarity = Mathf.Min(0.95f, rise / 30f), size = Mathf.Clamp(rise * 2.5f, 30f, 80f) });
            }
        hills = tops;
    }

    // ---- zones: pieces of ground that look different from the forest round them (a marsh, a field, a green
    // thicket, a boulder field). You notice when you come to one, and on the map you ask "which marsh is this?".
    // From the package's kinds.bytes (written by the map import); maps imported before that get it from the speeds.
    public struct ZoneEdge { public Vector2 p; public int zone; }
    public struct Zone { public int cls; public int size; public float clarity; public float see; }
    public static List<ZoneEdge> zoneEdges = new List<ZoneEdge>();
    public static List<Zone> zones = new List<Zone>();
    public const int ZoneKeyOffset = 20000;   // signature keys of zones: this + the class
    static int[,] zoneOf;
    static readonly Dictionary<long, List<Near>> zoneBuckets = new Dictionary<long, List<Near>>();

    // Kinds that read as the same thing on the map (0 = nothing to read: forest, and closed ground which has its own rules)
    static int ZoneClass(byte kind)
    {
        switch (kind)
        {
            case MapImport.GroundKind.Open: case MapImport.GroundKind.Cultivated: return 1;
            case MapImport.GroundKind.RoughOpen: case MapImport.GroundKind.OpenTrees: return 3;
            case MapImport.GroundKind.LightGreen: return 5;
            case MapImport.GroundKind.Green: return 6;
            case MapImport.GroundKind.DarkGreen: return 7;
            case MapImport.GroundKind.Marsh: case MapImport.GroundKind.UncrossableMarsh: return 8;
            case MapImport.GroundKind.IndistinctMarsh: return 9;
            case MapImport.GroundKind.ShallowWater: return 12;
            case MapImport.GroundKind.Paved: return 15;
            case MapImport.GroundKind.Stony: return 16;
            case MapImport.GroundKind.BoulderField: return 17;
            case MapImport.GroundKind.BareRock: return 18;
            case MapImport.GroundKind.Sand: return 19;
            case MapImport.GroundKind.BrokenGround: return 20;
            case MapImport.GroundKind.Orchard: return 21;
        }
        return 0;
    }
    // How easy a zone is to notice and be sure of, and from how far. A field is seen from far away; a marsh you
    // often have to stand in to know it is one; light green without a clear edge is hard to tell from the forest.
    static void ZoneLook(int cls, out float clarity, out float see)
    {
        switch (cls)
        {
            case 1: clarity = 0.9f; see = 30f; return;
            case 3: clarity = 0.7f; see = 20f; return;
            case 5: clarity = 0.2f; see = 2f; return;
            case 6: clarity = 0.35f; see = 3f; return;
            case 7: clarity = 0.5f; see = 5f; return;
            case 8: clarity = 0.35f; see = 4f; return;
            case 9: clarity = 0.2f; see = 2f; return;
            case 12: clarity = 0.6f; see = 10f; return;
            case 15: clarity = 0.9f; see = 15f; return;
            case 16: clarity = 0.25f; see = 3f; return;
            case 17: clarity = 0.4f; see = 8f; return;
            case 18: clarity = 0.3f; see = 6f; return;
            case 19: clarity = 0.5f; see = 8f; return;
            case 20: clarity = 0.25f; see = 3f; return;
            case 21: clarity = 0.7f; see = 15f; return;
        }
        clarity = 0f; see = 0f;
    }

    static void BuildZones(byte[] kinds, List<Sample> smp)
    {
        zoneEdges = new List<ZoneEdge>(); zones = new List<Zone> { new Zone() }; zoneOf = null; zoneBuckets.Clear();
        if (speed == null) return;
        var cls = new byte[rows, cols];
        if (kinds != null && kinds.Length == rows * cols)
        {
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    if (speed[r, c] > 0.05f) cls[r, c] = (byte)ZoneClass(kinds[r * cols + c]);
        }
        else
        {
            // An older package: the import gave every kind of ground its own speed, so the speed tells the kind,
            // except in the cells a path, a wall or a fence runs through
            var onLine = new bool[rows, cols];
            foreach (var s in smp)
            {
                int g = s.group;
                if (!((g >= 501 && g <= 509) || g == 513 || g == 516 || g == 532)) continue;
                if (CellOf(s.p, out int r, out int c)) onLine[r, c] = true;
            }
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    float v = speed[r, c];
                    if (onLine[r, c] || v <= 0.05f) continue;
                    byte k = 0;
                    if (Mathf.Abs(v - 1.3f) < 0.02f) k = 1;
                    else if (Mathf.Abs(v - 1.2f) < 0.02f) k = 3;
                    else if (Mathf.Abs(v - 0.7f) < 0.02f) k = 5;
                    else if (Mathf.Abs(v - 0.6f) < 0.02f) k = 6;
                    else if (Mathf.Abs(v - 0.8f) < 0.02f) k = 8;
                    else if (Mathf.Abs(v - 0.9f) < 0.02f) k = 9;
                    else if (Mathf.Abs(v - 0.85f) < 0.02f) k = 16;
                    cls[r, c] = k;
                }
            // Under a path: the ground is what it is on both sides of it
            for (int r = 1; r < rows - 1; r++)
                for (int c = 1; c < cols - 1; c++)
                {
                    if (!onLine[r, c]) continue;
                    byte a = cls[r - 1, c], b = cls[r + 1, c], l = cls[r, c - 1], rt = cls[r, c + 1];
                    if (a != 0 && a == b && !onLine[r - 1, c] && !onLine[r + 1, c]) cls[r, c] = a;
                    else if (l != 0 && l == rt && !onLine[r, c - 1] && !onLine[r, c + 1]) cls[r, c] = l;
                }
        }
        var id = new int[rows, cols];
        var stack = new Stack<int>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                byte k = cls[r, c];
                if (k == 0 || id[r, c] != 0) continue;
                int z = zones.Count, n = 0;
                id[r, c] = z; stack.Push(r * cols + c);
                while (stack.Count > 0)
                {
                    int q = stack.Pop(), rr = q / cols, cc = q % cols; n++;
                    if (rr > 0 && id[rr - 1, cc] == 0 && cls[rr - 1, cc] == k) { id[rr - 1, cc] = z; stack.Push(q - cols); }
                    if (rr < rows - 1 && id[rr + 1, cc] == 0 && cls[rr + 1, cc] == k) { id[rr + 1, cc] = z; stack.Push(q + cols); }
                    if (cc > 0 && id[rr, cc - 1] == 0 && cls[rr, cc - 1] == k) { id[rr, cc - 1] = z; stack.Push(q - 1); }
                    if (cc < cols - 1 && id[rr, cc + 1] == 0 && cls[rr, cc + 1] == k) { id[rr, cc + 1] = z; stack.Push(q + 1); }
                }
                ZoneLook(k, out float clarity, out float see);
                zones.Add(new Zone { cls = k, size = n, clarity = clarity, see = see });
            }
        var near = new List<int>();
        var clearEdge = new bool[zones.Count];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int z = id[r, c];
                if (z == 0) continue;
                bool edge = r == 0 || c == 0 || r == rows - 1 || c == cols - 1
                            || id[r - 1, c] != z || id[r + 1, c] != z || id[r, c - 1] != z || id[r, c + 1] != z;
                if (!edge) continue;
                Vector2 p = CellMetres(r, c);
                zoneEdges.Add(new ZoneEdge { p = p, zone = z });
                // Green with a drawn vegetation boundary has an edge you can see
                int k = zones[z].cls;
                if ((k == 5 || k == 6 || k == 7) && !clearEdge[z])
                {
                    QuerySamples(p, cellMetres, near);
                    foreach (int j in near) if (smp[j].group == 416 || smp[j].group == 415) { clearEdge[z] = true; break; }
                }
            }
        for (int z = 1; z < zones.Count; z++)
            if (clearEdge[z]) { Zone q = zones[z]; q.clarity = Mathf.Max(q.clarity, 0.5f); q.see = Mathf.Max(q.see, 6f); zones[z] = q; }
        zoneOf = id;
        Fill(zoneBuckets, zoneEdges.Count, i => zoneEdges[i].p);
    }
    public static void QueryZones(Vector2 c, float r, List<int> result) => Query(zoneBuckets, c, r, result);
    // The zone you stand in (0 = none)
    public static int ZoneAt(Vector2 m)
    {
        if (zoneOf == null) return 0;
        return CellOf(m, out int r, out int c) ? zoneOf[r, c] : 0;
    }
    public static float CellSizeMetres => cellMetres;

    // ---- the shape of the ground ----
    // Which way and how steeply the ground rises (metres per metre), over about 40 m
    public static Vector2 Slope(Vector2 m)
    {
        if (heights == null) return Vector2.zero;
        float d = Mathf.Max(20f, 2f * cellMetres);
        return new Vector2(HeightAt(m + new Vector2(d, 0f)) - HeightAt(m - new Vector2(d, 0f)),
                           HeightAt(m + new Vector2(0f, d)) - HeightAt(m - new Vector2(0f, d))) / (2f * d);
    }
    // Running along the top of a ridge or the bottom of a valley: the ground itself shows the way, like a path does.
    // You would have to run down off the ridge (or up out of the valley) to go wrong.
    public static bool OnTerrainLine(Vector2 m, Vector2 direction)
    {
        if (heights == null || direction.sqrMagnitude < 1e-6f) return false;
        Vector2 n = new Vector2(-direction.y, direction.x).normalized;
        float h = HeightAt(m);
        float a = HeightAt(m + n * 25f) - h, b = HeightAt(m - n * 25f) - h;
        return (a <= -2.5f && b <= -2.5f) || (a >= 2.5f && b >= 2.5f);
    }

    // Is there a thing of this kind (a signature key: a point group, a line group + LineGroupOffset, a zone class
    // + ZoneKeyOffset) within r of a place?
    static readonly List<int> hasTmp = new List<int>();
    public static bool HasKind(int key, Vector2 p, float r)
    {
        if (key >= ZoneKeyOffset)
        {
            int cls = key - ZoneKeyOffset;
            int z = ZoneAt(p);
            if (z != 0 && zones[z].cls == cls) return true;
            QueryZones(p, r, hasTmp);
            foreach (int i in hasTmp) if (zones[zoneEdges[i].zone].cls == cls) return true;
            return false;
        }
        if (key >= LineGroupOffset)
        {
            QuerySamples(p, r, hasTmp);
            foreach (int i in hasTmp) if (samples[i].group == key - LineGroupOffset) return true;
            return false;
        }
        QueryPoints(p, r, hasTmp);
        foreach (int i in hasTmp) if (points[i].group == key) return true;
        return false;
    }

    // ---- sides of roads and big paths: crossing one is something you always notice, so you know which side of it you are on
    static int[,] side;
    static void BuildSides(List<Sample> smp)
    {
        side = null;
        if (speed == null) return;
        var road = new bool[rows, cols];
        foreach (var s in smp)
        {
            if (s.group != 501 && s.group != 503 && s.group != 504 && s.group != 505 && s.group != 509) continue;   // roads, big paths, railways
            CellOf(s.p, out int r, out int c);
            for (int dr = -1; dr <= 1; dr++)
                for (int dc = -1; dc <= 1; dc++)
                {
                    int y = r + dr, x = c + dc;
                    if (y >= 0 && x >= 0 && y < rows && x < cols) road[y, x] = true;
                }
        }
        var lab = new int[rows, cols]; int next = 0;
        var stack = new Stack<int>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                if (lab[r, c] != 0 || road[r, c] || speed[r, c] <= 0.05f) continue;
                int id = ++next; lab[r, c] = id; stack.Push(r * cols + c);
                while (stack.Count > 0)
                {
                    int k = stack.Pop(), rr = k / cols, cc = k % cols;
                    for (int d = 0; d < 4; d++)
                    {
                        int y = rr + (d == 0 ? -1 : d == 1 ? 1 : 0), x = cc + (d == 2 ? -1 : d == 3 ? 1 : 0);
                        if (y < 0 || x < 0 || y >= rows || x >= cols || lab[y, x] != 0 || road[y, x] || speed[y, x] <= 0.05f) continue;
                        lab[y, x] = id; stack.Push(y * cols + x);
                    }
                }
            }
        side = lab;
    }
    static bool IsRoad(int group) => group == 501 || group == 503 || group == 504;
    static readonly List<int> tanNear = new List<int>();
    static Vector2 Tangent(List<Sample> smp, int i)
    {
        QuerySamples(smp[i].p, 15f, tanNear);
        Vector2 far = smp[i].p; float best = 0f;
        foreach (int k in tanNear)
            if (smp[k].line == smp[i].line && (smp[k].p - smp[i].p).sqrMagnitude > best) { best = (smp[k].p - smp[i].p).sqrMagnitude; far = smp[k].p; }
        return best > 0f ? (far - smp[i].p).normalized : Vector2.zero;
    }
    public static int SideOf(Vector2 m)
    {
        if (side == null) return 0;
        CellOf(m, out int r, out int c);
        var count = new Dictionary<int, int>(); int best = 0, bestN = 0;
        for (int dr = -3; dr <= 3; dr++)
            for (int dc = -3; dc <= 3; dc++)
            {
                int y = r + dr, x = c + dc;
                if (y < 0 || x < 0 || y >= rows || x >= cols || side[y, x] == 0) continue;
                int id = side[y, x]; count.TryGetValue(id, out int n); count[id] = ++n;
                if (n > bestN) { bestN = n; best = id; }
            }
        return best;
    }
    // On the same side of every road (unknown counts as the same)
    public static bool SameSide(Vector2 a, Vector2 b)
    {
        int sa = SideOf(a), sb = SideOf(b);
        return sa == 0 || sb == 0 || sa == sb;
    }

    // Max (or min) over a square window of +-w cells, done one direction at a time
    static float[,] Filter(float[,] a, int w, bool max)
    {
        int R = a.GetLength(0), C = a.GetLength(1);
        var t = new float[R, C]; var o = new float[R, C];
        for (int r = 0; r < R; r++)
            for (int c = 0; c < C; c++)
            {
                float v = a[r, c];
                for (int k = Mathf.Max(0, c - w); k <= Mathf.Min(C - 1, c + w); k++) v = max ? Mathf.Max(v, a[r, k]) : Mathf.Min(v, a[r, k]);
                t[r, c] = v;
            }
        for (int c = 0; c < C; c++)
            for (int r = 0; r < R; r++)
            {
                float v = t[r, c];
                for (int k = Mathf.Max(0, r - w); k <= Mathf.Min(R - 1, r + w); k++) v = max ? Mathf.Max(v, t[k, c]) : Mathf.Min(v, t[k, c]);
                o[r, c] = v;
            }
        return o;
    }

    public static float HeightAt(Vector2 m)
    {
        if (heights == null) return 0f;
        CellOf(m, out int r, out int c); return heights[r, c];
    }
    // Open ground (fields, open land): the mean speed round it is high
    public static bool Open(Vector2 m)
    {
        if (speed == null) return false;
        CellOf(m, out int r, out int c);
        float sum = 0f; int n = 0;
        for (int dr = -2; dr <= 2; dr++)
            for (int dc = -2; dc <= 2; dc++)
            {
                int y = r + dr, x = c + dc;
                if (y < 0 || x < 0 || y >= rows || x >= cols) continue;
                sum += speed[y, x]; n++;
            }
        return n > 0 && sum / n >= 1.15f;
    }
    // How hilly it is right here (0 flat .. 1 clear slopes and knolls): the contours you can read
    public static float Relief(Vector2 m)
    {
        if (heights == null) return 0f;
        CellOf(m, out int r, out int c);
        float sum = 0f, sq = 0f; int n = 0;
        for (int dr = -2; dr <= 2; dr++)
            for (int dc = -2; dc <= 2; dc++)
            {
                int y = r + dr, x = c + dc;
                if (y < 0 || x < 0 || y >= rows || x >= cols) continue;
                float h = heights[y, x]; sum += h; sq += h * h; n++;
            }
        if (n == 0) return 0f;
        float mean = sum / n, sd = Mathf.Sqrt(Mathf.Max(0f, sq / n - mean * mean));
        return Mathf.Min(1f, sd / 4f);
    }
    // How far away a thing of clarity c at q can be seen from p: further in open ground and from high ground
    public static float Sight(Vector2 p, Vector2 q, float c, float groundSpeed)
    {
        float baseRange = (6f + 18f * c) * (Open(p) ? 2.5f : Mathf.Min(1f, groundSpeed));
        float dh = HeightAt(p) - HeightAt(q);
        return baseRange * Mathf.Clamp(1f + dh / 8f, 0.6f, 2.5f);
    }

    static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
    static void Fill(Dictionary<long, List<Near>> buckets, int n, Func<int, Vector2> pos)
    {
        buckets.Clear();
        for (int i = 0; i < n; i++)
        {
            Vector2 p = pos(i);
            long k = Key(Mathf.FloorToInt(p.x / Bucket), Mathf.FloorToInt(p.y / Bucket));
            if (!buckets.TryGetValue(k, out var list)) buckets[k] = list = new List<Near>();
            list.Add(new Near { p = p, i = i });
        }
    }
    static void Query(Dictionary<long, List<Near>> buckets, Vector2 c, float r, List<int> result)
    {
        result.Clear();
        int x0 = Mathf.FloorToInt((c.x - r) / Bucket), x1 = Mathf.FloorToInt((c.x + r) / Bucket);
        int y0 = Mathf.FloorToInt((c.y - r) / Bucket), y1 = Mathf.FloorToInt((c.y + r) / Bucket);
        float r2 = r * r;
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (buckets.TryGetValue(Key(x, y), out var list))
                    foreach (Near n in list)
                        {
                        float dx = n.p.x - c.x, dy = n.p.y - c.y;
                        if (dx * dx + dy * dy <= r2) result.Add(n.i);
                    }
    }
    public static void QueryPoints(Vector2 c, float r, List<int> result) => Query(pointBuckets, c, r, result);
    public static void QuerySamples(Vector2 c, float r, List<int> result) => Query(sampleBuckets, c, r, result);
    public static void QueryAreas(Vector2 c, float r, List<int> result) => Query(areaBuckets, c, r, result);

    // ---- how easy the ground round a place is to read (clear, unique things within 40 m) ----
    static readonly Dictionary<long, float> readability = new Dictionary<long, float>();
    static readonly List<int> tmp = new List<int>();
    public static float Readability(Vector2 m)
    {
        long k = Key(Mathf.FloorToInt(m.x / 10f), Mathf.FloorToInt(m.y / 10f));
        if (readability.TryGetValue(k, out float r)) return r;
        Vector2 c = new Vector2((Mathf.Floor(m.x / 10f) + 0.5f) * 10f, (Mathf.Floor(m.y / 10f) + 0.5f) * 10f);
        r = 0f;
        QueryPoints(c, 40f, tmp);
        foreach (int i in tmp) r += points[i].clarity * points[i].unique;
        var best = new Dictionary<int, float>();
        QuerySamples(c, 40f, tmp);
        foreach (int i in tmp) if (!best.TryGetValue(samples[i].line, out float b) || samples[i].clarity > b) best[samples[i].line] = samples[i].clarity;
        foreach (float b in best.Values) r += b;
        // A marsh, a field or a thicket to read on, and ground with clear slopes
        var zs = new HashSet<int>();
        QueryZones(c, 40f, tmp);
        foreach (int i in tmp) if (zs.Add(zoneEdges[i].zone)) r += 0.7f * zones[zoneEdges[i].zone].clarity;
        r += 1.5f * Relief(c);
        readability[k] = r;
        return r;
    }

    // A line you can follow without a compass (a path, a stream, a fence ...) within 7 m
    public static bool OnHandrail(Vector2 m)
    {
        QuerySamples(m, 7f, tmp);
        foreach (int i in tmp) if (samples[i].clarity >= 0.5f) return true;
        // The edge of a field
        QueryZones(m, cellMetres, tmp);
        foreach (int i in tmp) if (zones[zoneEdges[i].zone].clarity >= 0.7f) return true;
        return false;
    }

    // What you see round a place: kinds of clear things and how many of each
    public static Dictionary<int, int> Signature(Vector2 m, float r = 35f)
    {
        var sig = new Dictionary<int, int>();
        QueryPoints(m, r, tmp);
        foreach (int i in tmp)
        {
            if (points[i].clarity < 0.3f) continue;
            sig.TryGetValue(points[i].group, out int n); sig[points[i].group] = n + 1;
        }
        var lines = new Dictionary<int, int>();
        QuerySamples(m, r, tmp);
        foreach (int i in tmp) if (samples[i].clarity >= 0.35f) lines[samples[i].line] = samples[i].group;
        foreach (int g in lines.Values)
        {
            sig.TryGetValue(g + LineGroupOffset, out int n); sig[g + LineGroupOffset] = n + 1;
        }
        // The control stands by a marsh, in green, on a field ...
        QueryZones(m, r, tmp);
        foreach (int i in tmp)
        {
            Zone z = zones[zoneEdges[i].zone];
            if (z.clarity >= 0.3f) sig[z.cls + ZoneKeyOffset] = 1;
        }
        return sig;
    }

    public static float Similarity(Dictionary<int, int> a, Dictionary<int, int> b)
    {
        float min = 0f, max = 0f;
        var keys = new HashSet<int>(a.Keys); keys.UnionWith(b.Keys);
        if (keys.Count == 0) return 1f;
        foreach (int k in keys)
        {
            a.TryGetValue(k, out int x); b.TryGetValue(k, out int y);
            min += Mathf.Min(x, y); max += Mathf.Max(x, y);
        }
        return max > 0f ? min / max : 1f;
    }
}
