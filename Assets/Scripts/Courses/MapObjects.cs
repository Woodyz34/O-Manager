using System;
using System.Collections.Generic;
using UnityEngine;

// The places on a map where a course setter puts controls: a boulder, a knoll, the foot of a cliff, a path junction, the
// corner of a house ... For the AI course's choice "Controls on real map objects" (2026-12-30, Anders: not only in the
// middle of nowhere). Read from the same points and lines as the rest of the game's rules (MapFeatures; the numbers are
// ISOM 2017's, the import has translated older maps), and house corners, marshes and clearings from the package's
// ground kinds. Every object kept has ground a runner can stand on right beside it.
public class MapObjects
{
    public struct Spot
    {
        public CoursePoint at;       // where the control stands: at the object, whole metres
        public Vector2Int cell;      // the grid cell of that point
        public string what;          // "boulder"
    }

    readonly Dictionary<Vector2Int, Spot> byCell = new Dictionary<Vector2Int, Spot>();
    readonly List<Spot> all = new List<Spot>();
    readonly Dictionary<Vector2Int, List<Spot>> buckets = new Dictionary<Vector2Int, List<Spot>>();
    const int Bucket = 16;           // cells
    readonly MapDefinition map;
    readonly MapPlayArea area;
    readonly bool sprint;
    readonly byte[] kinds;           // the package's ground kinds (null when it has none)

    public int Count => all.Count;
    public IReadOnlyList<Spot> All => all;
    public bool TryGet(Vector2Int cell, out Spot spot) => byCell.TryGetValue(cell, out spot);

    // The objects within some cells of a cell, nearest first
    public List<Spot> Near(Vector2Int cell, int cells)
    {
        var found = new List<Spot>();
        for (int by = Down(cell.y - cells); by <= Down(cell.y + cells); by++)
            for (int bx = Down(cell.x - cells); bx <= Down(cell.x + cells); bx++)
                if (buckets.TryGetValue(new Vector2Int(bx, by), out List<Spot> here))
                    foreach (Spot s in here)
                        if ((s.cell - cell).sqrMagnitude <= cells * cells) found.Add(s);
        found.Sort((a, b) => (a.cell - cell).sqrMagnitude.CompareTo((b.cell - cell).sqrMagnitude));
        return found;
    }

    static int Down(int v) => v >= 0 ? v / Bucket : (v - Bucket + 1) / Bucket;

    // Any thread. A map without points and lines gives an empty list
    public MapObjects(MapDefinition map, MapPlayArea area, bool sprint)
    {
        this.map = map;
        this.area = area;
        this.sprint = sprint;
        try { kinds = LoadKinds(); }
        catch (Exception e) { Debug.LogWarning("MapObjects: the map's ground could not be read: " + e.Message); }
        try
        {
            MapFeatures lines = MapFeatures.Load(map.linesPath);
            ReadWalls(lines);
            AddPoints(MapFeatures.Load(map.pointsPath));
            AddLines(lines);
        }
        catch (Exception e) { Debug.LogWarning("MapObjects: the map's objects could not be read: " + e.Message); }
        try { AddGround(); }
        catch (Exception e) { Debug.LogWarning("MapObjects: the map's ground could not be read: " + e.Message); }
        foreach (Spot s in all)
        {
            var key = new Vector2Int(Down(s.cell.x), Down(s.cell.y));
            if (!buckets.TryGetValue(key, out List<Spot> here)) buckets[key] = here = new List<Spot>();
            here.Add(s);
        }
    }

    // ---- What a control can stand at ----

    static string PointName(int symbol)
    {
        switch (symbol)
        {
            case 109: case 110: return "knoll";
            case 111: return "small depression";
            case 112: return "pit";
            case 115: return "landform";
            case 201: case 202: return "cliff";
            case 203: return "rocky pit";
            case 204: return "boulder";
            case 205: case 206: return "large boulder";
            case 207: return "boulder cluster";
            case 303: return "waterhole";
            case 308: return "small marsh";
            case 311: return "well or fountain";
            case 312: return "spring";
            case 313: return "water feature";
            case 417: return "large tree";
            case 418: return "bush or tree";
            case 419: return "vegetation feature";
            case 512: return "footbridge";
            case 519: return "crossing point";
            case 521: return "building";
            case 522: return "pillar";
            case 523: return "ruin";
            case 524: case 525: return "tower";
            case 526: return "cairn";
            case 527: return "fodder rack";
            case 530: case 531: case 539: return "man-made feature";
        }
        return null;
    }

    enum Family { None, Road, Path, Water, Barrier, Cliff, Stairs, Contour, Edge }

    static Family FamilyOf(int symbol)
    {
        switch (symbol)
        {
            case 101: case 102: case 103: return Family.Contour;
            case 105: case 106: case 410: case 513: case 514: case 515: case 516: case 517: case 518: case 529: return Family.Barrier;
            case 201: case 202: case 104: return Family.Cliff;
            case 304: case 305: case 306: case 309: return Family.Water;
            case 415: return Family.Edge;
            case 501: case 502: return Family.Road;     // (only for the paths that end at one)
            case 503: case 504: case 505: case 506: case 507: case 508: return Family.Path;
            case 532: return Family.Stairs;
        }
        return Family.None;
    }

    static string BarrierName(int symbol)
    {
        switch (symbol)
        {
            case 105: case 106: return "earth wall";
            case 410: return "hedge";
            case 516: case 517: case 518: return "fence";
        }
        return "wall";
    }

    static int Symbol(string layer)
    {
        int n = 0;
        for (int i = 0; i < 3; i++)
        {
            if (layer == null || i >= layer.Length || layer[i] < '0' || layer[i] > '9') return 0;
            n = n * 10 + (layer[i] - '0');
        }
        return n;
    }

    void AddPoints(MapFeatures points)
    {
        if (points == null) return;
        for (int f = 0; f < points.Count; f++)
        {
            if (points.KindOf(f) != MapFeatures.Kind.Point || points.PartEnd(f) == points.FirstPart(f)) continue;
            string what = PointName(Symbol(points.Layer(f)));
            if (what == "building") { BesideHouse(points.At(points.PartStart(points.FirstPart(f)))); continue; }
            if (what != null) Add(points.At(points.PartStart(points.FirstPart(f))), what);
        }
    }

    // ---- Lines: where they meet, cross, bend and end ----

    class Line { public Vector2[] p; public int symbol; public Family family; public float length; public bool closed; }

    const float MeetMeters = 4f;       // a line's end this close to another line has met it
    const float HashMeters = 20f;

    void AddLines(MapFeatures features)
    {
        if (features == null) return;
        var lines = new List<Line>();
        for (int f = 0; f < features.Count; f++)
        {
            if (features.KindOf(f) != MapFeatures.Kind.Line && features.KindOf(f) != MapFeatures.Kind.MultiLine) continue;
            int symbol = Symbol(features.Layer(f));
            Family family = FamilyOf(symbol);
            if (family == Family.None) continue;
            for (int part = features.FirstPart(f); part < features.PartEnd(f); part++)
            {
                Vector2[] p = features.Line(part);
                if (p == null) continue;
                float length = 0f;
                for (int i = 1; i < p.Length; i++) length += Vector2.Distance(p[i - 1], p[i]);
                if (length < 1f) continue;
                lines.Add(new Line { p = p, symbol = symbol, family = family, length = length, closed = p.Length > 3 && Vector2.Distance(p[0], p[p.Length - 1]) < 1f });
            }
        }

        // The pieces of the lines that can meet, by where they are
        var pieces = new Dictionary<Vector2Int, List<(int line, int i)>>();
        for (int l = 0; l < lines.Count; l++)
        {
            Family family = lines[l].family;
            if (family != Family.Road && family != Family.Path && family != Family.Water && family != Family.Barrier) continue;
            Vector2[] p = lines[l].p;
            for (int i = 1; i < p.Length; i++)
            {
                int x0 = Mathf.FloorToInt((Mathf.Min(p[i - 1].x, p[i].x) - MeetMeters) / HashMeters), x1 = Mathf.FloorToInt((Mathf.Max(p[i - 1].x, p[i].x) + MeetMeters) / HashMeters);
                int y0 = Mathf.FloorToInt((Mathf.Min(p[i - 1].y, p[i].y) - MeetMeters) / HashMeters), y1 = Mathf.FloorToInt((Mathf.Max(p[i - 1].y, p[i].y) + MeetMeters) / HashMeters);
                if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 4000) continue;   // (one piece across the whole map: a mistake in the file)
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var key = new Vector2Int(x, y);
                        if (!pieces.TryGetValue(key, out var here)) pieces[key] = here = new List<(int, int)>();
                        here.Add((l, i));
                    }
            }
        }

        for (int l = 0; l < lines.Count; l++)
        {
            Line line = lines[l];
            switch (line.family)
            {
                case Family.Path: case Family.Water:
                    if (!line.closed) { Junction(lines, pieces, l, line.p[0]); Junction(lines, pieces, l, line.p[line.p.Length - 1]); }
                    break;
                case Family.Barrier:
                    if (!line.closed && line.length >= 5f)
                    {
                        Add(line.p[0], BarrierName(line.symbol) + " end");
                        Add(line.p[line.p.Length - 1], BarrierName(line.symbol) + " end");
                    }
                    if (BarrierName(line.symbol) == "fence") Bends(line, 6f, 50f, null, FenceCorner);
                    else Bends(line, 6f, 50f, BarrierName(line.symbol) + " corner");
                    break;
                case Family.Edge:
                    Bends(line, 10f, 60f, "vegetation corner");
                    break;
                case Family.Cliff:
                    Add(Along(line, line.length / 2f), line.symbol == 104 ? "earth bank" : "cliff");
                    if (line.length >= 30f && !line.closed)
                    {
                        Add(line.p[0], line.symbol == 104 ? "earth bank" : "cliff end");
                        Add(line.p[line.p.Length - 1], line.symbol == 104 ? "earth bank" : "cliff end");
                    }
                    break;
                case Family.Stairs:
                    Add(line.p[0], "stairway");
                    Add(line.p[line.p.Length - 1], "stairway");
                    break;
                case Family.Contour:
                    if (sprint) break;
                    // A small ring is a hill or a hollow of its own; a sharp bend is a spur or a re-entrant
                    if (line.closed && line.length <= 160f)
                    {
                        Vector2 sum = Vector2.zero;
                        for (int i = 1; i < line.p.Length; i++) sum += line.p[i];
                        Add(sum / (line.p.Length - 1), "small hill or hollow");
                    }
                    else if (line.symbol != 103) Bends(line, 25f, 100f, "spur or re-entrant");
                    break;
            }
        }

        // Where a path crosses a stream, a wall or a fence, or two of a kind cross
        foreach (var here in pieces.Values)
            for (int a = 0; a < here.Count; a++)
                for (int b = a + 1; b < here.Count; b++)
                {
                    if (here[a].line == here[b].line) continue;
                    Line one = lines[here[a].line], two = lines[here[b].line];
                    if (one.family == Family.Road || two.family == Family.Road) continue;
                    if (one.family != Family.Path && two.family != Family.Path && one.family != two.family) continue;
                    if (one.family == Family.Barrier && two.family == Family.Barrier) continue;
                    if (!Meet(one.p[here[a].i - 1], one.p[here[a].i], two.p[here[b].i - 1], two.p[here[b].i], out Vector2 at)) continue;
                    Family other = one.family == Family.Path ? two.family : one.family;
                    Add(at, other == Family.Path ? "path crossing" : other == Family.Barrier ? "path through " + BarrierName(one.family == Family.Barrier ? one.symbol : two.symbol)
                            : one.family == two.family ? "stream junction" : "path and stream crossing");
                }
    }

    // A line's end is a junction when three or more ways lead out from it (two: the same path, drawn in two parts)
    void Junction(List<Line> lines, Dictionary<Vector2Int, List<(int line, int i)>> pieces, int own, Vector2 end)
    {
        Family family = lines[own].family;
        if (!pieces.TryGetValue(new Vector2Int(Mathf.FloorToInt(end.x / HashMeters), Mathf.FloorToInt(end.y / HashMeters)), out var here)) return;
        int arms = 1;
        var seen = new HashSet<int> { own };
        foreach ((int l, int i) in here)
        {
            bool road = family == Family.Path && lines[l].family == Family.Road;
            if (seen.Contains(l) || (lines[l].family != family && !road)) continue;
            Vector2 a = lines[l].p[i - 1], ab = lines[l].p[i] - a;
            float t = Mathf.Clamp01(Vector2.Dot(end - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            if (Vector2.Distance(a + ab * t, end) > MeetMeters) continue;
            if (road) { arms += 2; seen.Add(l); continue; }
            seen.Add(l);
            Vector2[] p = lines[l].p;
            bool atEnd = !lines[l].closed && (Vector2.Distance(p[0], end) <= MeetMeters || Vector2.Distance(p[p.Length - 1], end) <= MeetMeters);
            arms += atEnd ? 1 : 2;
        }
        if (arms >= 3) Add(end, family == Family.Path ? "path junction" : "stream junction");
        else if (arms == 1 && family == Family.Path && lines[own].length >= 20f) Add(end, "path end");
    }

    static bool Meet(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 at)
    {
        at = a;
        Vector2 r = b - a, s = d - c;
        float cross = r.x * s.y - r.y * s.x;
        if (Mathf.Abs(cross) < 1e-6f) return false;
        Vector2 ac = c - a;
        float t = (ac.x * s.y - ac.y * s.x) / cross, u = (ac.x * r.y - ac.y * r.x) / cross;
        if (t < 0f || t > 1f || u < 0f || u > 1f) return false;
        at = a + r * t;
        return true;
    }

    static Vector2 Along(Line line, float meters)
    {
        for (int i = 1; i < line.p.Length; i++)
        {
            float d = Vector2.Distance(line.p[i - 1], line.p[i]);
            if (d >= meters) return Vector2.Lerp(line.p[i - 1], line.p[i], d > 0f ? meters / d : 0f);
            meters -= d;
        }
        return line.p[line.p.Length - 1];
    }

    // Every place where the line turns at least 'degrees' from 'reach' metres before to 'reach' metres after: the sharpest
    // point of each such bend
    void Bends(Line line, float reach, float degrees, string what, Action<Vector2, Vector2> put = null)
    {
        if (line.length < 2f * reach) return;
        float step = reach / 4f;
        int n = Mathf.Min(4000, Mathf.FloorToInt(line.length / step));
        var p = new Vector2[n + 1];
        // (walked once, so a long line takes no longer than its corners)
        int at = 1;
        float before = 0f, piece = Vector2.Distance(line.p[0], line.p[1]);
        for (int k = 0; k <= n; k++)
        {
            float m = k * step;
            while (m > before + piece && at < line.p.Length - 1)
            {
                before += piece;
                at++;
                piece = Vector2.Distance(line.p[at - 1], line.p[at]);
            }
            p[k] = Vector2.Lerp(line.p[at - 1], line.p[at], piece > 0f ? Mathf.Clamp01((m - before) / piece) : 0f);
        }
        int best = -1;
        float bestTurn = 0f;
        for (int k = 4; k <= n - 4; k++)
        {
            float turn = Vector2.Angle(p[k] - p[k - 4], p[k + 4] - p[k]);
            if (turn >= degrees && turn > bestTurn) { best = k; bestTurn = turn; }
            if (best >= 0 && (k - best >= 4 || k == n - 4))
            {
                // (the two ways the line leaves the corner, together, point to the inside of it)
                if (put != null) put(p[best], ((p[best - 4] - p[best]).normalized + (p[best + 4] - p[best]).normalized).normalized);
                else Add(p[best], what);
                best = -1;
                bestTurn = 0f;
            }
        }
    }

    // The corner of a fence has two places for a control, never on the fence itself: inside the corner and outside it
    // (2026-12-31, Anders). Each a few metres from the fence, so there is no doubt which side it is on
    void FenceCorner(Vector2 corner, Vector2 inside)
    {
        if (inside.sqrMagnitude < 0.5f) return;
        Beside(corner, inside, "inside of a fence corner");
        Beside(corner, -inside, "outside of a fence corner");
    }

    // A house drawn with the smallest symbol: at one of its corners, never on the house
    void BesideHouse(Vector2 house)
    {
        foreach (Vector2 way in new[] { new Vector2(1f, 1f), new Vector2(-1f, 1f), new Vector2(-1f, -1f), new Vector2(1f, -1f) })
            if (Beside(house, way.normalized, "house corner")) return;
    }

    // As near a place as there is room, straight out from it, in another cell than its own, with nothing in between: the
    // corner of a house in a garden is no place for a control in the street outside the garden
    bool Beside(Vector2 from, Vector2 way, string what)
    {
        bool fine = area.CellMeters < 4f;
        float first = fine ? 3f : 7f, last = fine ? 7f : 15f;
        CoursePoint own = new CoursePoint(from.x, from.y);
        if (!map.Contains(own)) return false;
        // (the garden may begin right at the wall)
        for (float d = 1f; what == "house corner" && fine && d < first; d += 1f)
            if (Shut(map.ToCell(new CoursePoint(from.x + way.x * d, from.y + way.y * d)))) return false;
        for (float d = first; d <= last; d += 1f)
        {
            CoursePoint at = new CoursePoint(Math.Round(from.x + way.x * d), Math.Round(from.y + way.y * d));
            if (!map.Contains(at)) return false;
            Vector2Int cell = map.ToCell(at);
            if (cell == map.ToCell(own)) continue;
            Vector2 to = new Vector2((float)at.e, (float)at.n);
            if (!Room(cell) || Closest(walls, to, fine ? 1.5f : 3f) < (fine ? 1.5f : 3f))
            {
                if (fine && d >= 4f && Shut(cell)) return false;
                continue;
            }
            // (from a metre out: the corner itself is on the wall)
            if (Crosses(from + way, to)) return false;
            Keep(at, cell, what);
            return true;
        }
        return false;
    }

    // Ground nobody may enter that is not a house: a garden, water, out of bounds
    bool Shut(Vector2Int cell) => !area.IsPlayable(cell) && (kinds == null || cell.x < 0 || cell.y < 0 || cell.x >= area.Cols || cell.y >= area.Rows
                                                             || kinds[cell.y * area.Cols + cell.x] != MapImport.GroundKind.Building);

    // The pieces of the walls, fences, hedges and big cliffs, and of the roads, by where they are
    readonly Dictionary<Vector2Int, List<(Vector2 a, Vector2 b)>> walls = new Dictionary<Vector2Int, List<(Vector2, Vector2)>>(), roads = new Dictionary<Vector2Int, List<(Vector2, Vector2)>>();

    void ReadWalls(MapFeatures features)
    {
        if (features == null) return;
        for (int f = 0; f < features.Count; f++)
        {
            if (features.KindOf(f) != MapFeatures.Kind.Line && features.KindOf(f) != MapFeatures.Kind.MultiLine) continue;
            int symbol = Symbol(features.Layer(f));
            bool road = symbol >= 501 && symbol <= 504;
            if (!road && symbol != 201 && FamilyOf(symbol) != Family.Barrier) continue;
            for (int part = features.FirstPart(f); part < features.PartEnd(f); part++)
            {
                Vector2[] p = features.Line(part);
                for (int i = 1; p != null && i < p.Length; i++)
                {
                    int x0 = Mathf.FloorToInt(Mathf.Min(p[i - 1].x, p[i].x) / HashMeters), x1 = Mathf.FloorToInt(Mathf.Max(p[i - 1].x, p[i].x) / HashMeters);
                    int y0 = Mathf.FloorToInt(Mathf.Min(p[i - 1].y, p[i].y) / HashMeters), y1 = Mathf.FloorToInt(Mathf.Max(p[i - 1].y, p[i].y) / HashMeters);
                    if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 4000) continue;
                    var into = road ? roads : walls;
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            var key = new Vector2Int(x, y);
                            if (!into.TryGetValue(key, out var here)) into[key] = here = new List<(Vector2, Vector2)>();
                            here.Add((p[i - 1], p[i]));
                        }
                }
            }
        }
    }

    // How far it is to the nearest of the lines, when that is nearer than 'within' (at most HashMeters)
    static float Closest(Dictionary<Vector2Int, List<(Vector2 a, Vector2 b)>> lines, Vector2 p, float within)
    {
        float best = float.MaxValue;
        for (int y = Mathf.FloorToInt((p.y - within) / HashMeters); y <= Mathf.FloorToInt((p.y + within) / HashMeters); y++)
            for (int x = Mathf.FloorToInt((p.x - within) / HashMeters); x <= Mathf.FloorToInt((p.x + within) / HashMeters); x++)
                if (lines.TryGetValue(new Vector2Int(x, y), out var here))
                    foreach ((Vector2 a, Vector2 b) in here)
                    {
                        Vector2 ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                        best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
                    }
        return best;
    }

    // Is there a wall or a fence between two places near each other?
    bool Crosses(Vector2 from, Vector2 to)
    {
        for (int y = Mathf.FloorToInt(Mathf.Min(from.y, to.y) / HashMeters); y <= Mathf.FloorToInt(Mathf.Max(from.y, to.y) / HashMeters); y++)
            for (int x = Mathf.FloorToInt(Mathf.Min(from.x, to.x) / HashMeters); x <= Mathf.FloorToInt(Mathf.Max(from.x, to.x) / HashMeters); x++)
                if (walls.TryGetValue(new Vector2Int(x, y), out var here))
                    foreach ((Vector2 a, Vector2 b) in here)
                        if (Meet(from, to, a, b, out _)) return true;
        return false;
    }

    // ---- From the ground kinds: house corners (sprint), small marshes and clearings (forest) ----

    byte[] LoadKinds()
    {
        if (string.IsNullOrEmpty(map.gridName) || !map.gridName.EndsWith("grid", StringComparison.Ordinal)) return null;
        byte[] read = MapPackages.LoadBytes(map.gridName.Substring(0, map.gridName.Length - 4) + "kinds", ".bytes");
        return read != null && read.Length == area.Rows * area.Cols ? read : null;
    }

    void AddGround()
    {
        if (kinds == null) return;
        int rows = area.Rows, cols = area.Cols;
        if (area.CellMeters < 4f) HouseCorners(rows, cols);
        else
        {
            Patches(rows, cols, k => k == MapImport.GroundKind.Marsh || k == MapImport.GroundKind.IndistinctMarsh, null, "marsh");
            // A small yellow place in the forest, and a small white one in the green. Never a strip along a road or a stream,
            // or a corner of a field (2026-12-31, Anders)
            Patches(rows, cols, k => k == MapImport.GroundKind.Open || k == MapImport.GroundKind.RoughOpen, k => k == MapImport.GroundKind.Forest || Green(k), "clearing");
            Patches(rows, cols, k => k == MapImport.GroundKind.Forest, Green, "white clearing");
        }
    }

    static bool Green(byte k) => k == MapImport.GroundKind.LightGreen || k == MapImport.GroundKind.Green || k == MapImport.GroundKind.DarkGreen;

    // A house cell with much less house round it than along a straight wall stands at a corner that sticks out
    void HouseCorners(int rows, int cols)
    {
        const int R = 4;
        bool House(int x, int y) => x >= 0 && y >= 0 && x < cols && y < rows && kinds[y * cols + x] == MapImport.GroundKind.Building;
        var corners = new List<(int count, int x, int y, Vector2 away)>();
        for (int y = 1; y < rows - 1; y++)
            for (int x = 1; x < cols - 1; x++)
            {
                if (!House(x, y) || (House(x - 1, y) && House(x + 1, y)) || (House(x, y - 1) && House(x, y + 1))) continue;
                int count = 0, sx = 0, sy = 0;
                for (int dy = -R; dy <= R; dy++)
                    for (int dx = -R; dx <= R; dx++)
                        if (House(x + dx, y + dy)) { count++; sx += dx; sy += dy; }
                // (81 cells: a right-angled corner has about 25, a straight wall about 45; fewer than 12 is a small shed)
                if (count >= 12 && count <= 31) corners.Add((count, x, y, new Vector2(-sx, -sy)));
            }
        // The sharpest cell of each corner
        corners.Sort((a, b) => a.count.CompareTo(b.count));
        var taken = new HashSet<Vector2Int>();
        foreach ((int _, int x, int y, Vector2 away) in corners)
        {
            bool near = false;
            for (int dy = -R; dy <= R && !near; dy++)
                for (int dx = -R; dx <= R && !near; dx++)
                    near = taken.Contains(new Vector2Int(x + dx, y + dy));
            if (near) continue;
            taken.Add(new Vector2Int(x, y));
            // Straight out from the corner, away from the house (the map's north is up in the grid too)
            if (away.sqrMagnitude > 0.5f) Beside(MiddleOf(new Vector2(x + 0.5f, y + 0.5f)), away.normalized, "house corner");
        }
    }

    // Patches of at most 30 cells (about 50 x 50 m): small enough to be one thing on the map. around: what most of the
    // ground round it must be, for a patch that has to stand out by itself and not be a strip (null: anything)
    void Patches(int rows, int cols, Func<byte, bool> member, Func<byte, bool> around, string what)
    {
        const int Most = 30;
        const float AroundShare = 0.75f, LongestShape = 3f;
        var cells = new List<int>();
        var seen = new bool[rows * cols];
        var stack = new Stack<int>();
        for (int s = 0; s < seen.Length; s++)
        {
            if (seen[s] || !member(kinds[s])) continue;
            int n = 0, edge = 0, fits = 0;
            float sx = 0f, sy = 0f;
            cells.Clear();
            seen[s] = true;
            stack.Push(s);
            while (stack.Count > 0)
            {
                int c = stack.Pop(), x = c % cols, y = c / cols;
                n++; sx += x; sy += y;
                if (n <= Most) cells.Add(c);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
                        int k = ny * cols + nx;
                        if (!member(kinds[k])) { edge++; if (around != null && around(kinds[k])) fits++; continue; }
                        if (seen[k]) continue;
                        seen[k] = true;
                        stack.Push(k);
                    }
            }
            if (n < (what == "white clearing" ? 3 : 2) || n > Most) continue;
            sx /= n; sy /= n;
            if (around != null && (fits < AroundShare * edge || Longness(cells, cols, sx, sy) > LongestShape)) continue;
            // The cell of the patch nearest its middle (the middle of a bent one is outside it)
            int best = cells[0];
            float nearest = float.MaxValue;
            foreach (int c in cells)
            {
                float dx = c % cols - sx, dy = c / cols - sy, d = dx * dx + dy * dy;
                if (d < nearest) { nearest = d; best = c; }
            }
            if (around == null) { Add(MiddleOf(new Vector2(sx + 0.5f, sy + 0.5f)), what); continue; }
            var middle = new Vector2Int(best % cols, best / cols);
            if (!Room(middle)) continue;
            Vector2 at = MiddleOf(new Vector2(middle.x + 0.5f, middle.y + 0.5f));
            if (Closest(roads, at, 12f) < 12f) continue;      // the verge of a road
            Add(at, what);
        }
    }

    // How many times longer than wide a patch is (from its spread along and across; a square is 1)
    static float Longness(List<int> cells, int cols, float mx, float my)
    {
        float xx = 1f / 12f, yy = 1f / 12f, xy = 0f;     // (a single cell has a spread of its own)
        foreach (int c in cells)
        {
            float dx = c % cols - mx, dy = c / cols - my;
            xx += dx * dx / cells.Count; yy += dy * dy / cells.Count; xy += dx * dy / cells.Count;
        }
        float half = (xx + yy) / 2f, root = Mathf.Sqrt(Mathf.Max(0f, (xx - yy) * (xx - yy) / 4f + xy * xy));
        return Mathf.Sqrt((half + root) / Mathf.Max(1e-3f, half - root));
    }

    // Grid coordinates (cell j spans j to j + 1) to map coordinates
    Vector2 MiddleOf(Vector2 g)
    {
        CoursePoint p = Point(g);
        return new Vector2((float)p.e, (float)p.n);
    }

    CoursePoint Point(Vector2 g)
    {
        float cs = map.CellSize;
        return map.FromWorld(new Vector3(g.x * cs - map.cols * cs / 2f, g.y * cs - map.rows * cs / 2f, 0f));
    }

    // ---- A control at the object ----

    float ReachMeters => area.CellMeters < 4f ? 7f : 12f;   // from the object to where the control may stand

    // The control stands on the object, or, when that is a house, a wall or a cliff nobody stands on, on the nearest open
    // ground beside it
    void Add(Vector2 e, string what)
    {
        CoursePoint exact = new CoursePoint(Math.Round(e.x), Math.Round(e.y));
        if (!map.Contains(exact)) return;
        Vector2Int middle = map.ToCell(exact);
        if (Room(middle)) { Keep(exact, middle, what); return; }
        int r = Mathf.CeilToInt(ReachMeters / area.CellMeters);
        float best = ReachMeters + 0.01f;
        CoursePoint bestAt = default;
        Vector2Int bestCell = default;
        // Half a metre of the cell is left on each side, so a rounded metre is still in it
        float cs = map.CellSize, edge = Mathf.Min(0.45f, 0.6f / area.CellMeters);
        Vector3 w = map.ToWorld(new CoursePoint(e.x, e.y));
        Vector2 g = new Vector2(w.x / cs + map.cols / 2f, w.y / cs + map.rows / 2f);
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                var cell = new Vector2Int(middle.x + dx, middle.y + dy);
                Vector2 in01 = new Vector2(Mathf.Clamp(g.x, cell.x + edge, cell.x + 1f - edge), Mathf.Clamp(g.y, cell.y + edge, cell.y + 1f - edge));
                float d = Vector2.Distance(in01, g) * area.CellMeters;
                if (d >= best || !Room(cell)) continue;
                CoursePoint at = Point(in01);
                at = new CoursePoint(Math.Round(at.e), Math.Round(at.n));
                if (map.ToCell(at) != cell) continue;
                best = d;
                bestAt = at;
                bestCell = cell;
            }
        if (best <= ReachMeters) Keep(bestAt, bestCell, what);
    }

    // Open ground to stand on, and all round it. Never on a house
    bool Room(Vector2Int cell)
    {
        if (kinds != null && area.IsPlayable(cell) && kinds[cell.y * area.Cols + cell.x] == MapImport.GroundKind.Building) return false;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (!area.IsPlayable(new Vector2Int(cell.x + dx, cell.y + dy))) return false;
        return true;
    }

    void Keep(CoursePoint at, Vector2Int cell, string what)
    {
        if (byCell.ContainsKey(cell)) return;   // (points come first: a boulder by a path is a boulder)
        var spot = new Spot { at = at, cell = cell, what = what };
        byCell[cell] = spot;
        all.Add(spot);
    }
}
