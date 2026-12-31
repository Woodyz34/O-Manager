using System;
using System.Collections.Generic;
using MapImport;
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
        public CoursePoint at;       // where the runner stands to punch: open ground at the object, whole metres
        public CoursePoint mark;     // where the control is on the map: exactly on the object (2026-12-31, Anders: the middle
                                     // of the circle on the corner of the house, not a little away from it)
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
    readonly WorldLayer world;       // the ground in 2 m cells, and which way each cliff faces (null when the package has none)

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
        try { world = LoadWorld(); }
        catch (Exception e) { Debug.LogWarning("MapObjects: the map's ground could not be read: " + e.Message); }
        try
        {
            MapFeatures lines = MapFeatures.Load(map.linesPath);
            ReadWalls(lines);
            AddPoints(MapFeatures.Load(map.pointsPath));
            AddCliffs();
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
            if (what == "building" && world != null) continue;      // at its corner: HouseCorners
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
            if (symbol == 510 || symbol == 511) AddPylons(features, f);
            if (family == Family.None || (cliffsDone && (symbol == 201 || symbol == 202))) continue;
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

    // The poles of a power line, where the map picture has its short bars
    void AddPylons(MapFeatures features, int f)
    {
        for (int part = features.FirstPart(f); part < features.PartEnd(f); part++)
        {
            Vector2[] p = features.Line(part);
            if (p == null || p.Length < 2) continue;
            var xy = new double[2 * p.Length];
            for (int i = 0; i < p.Length; i++) { xy[2 * i] = p[i].x; xy[2 * i + 1] = p[i].y; }
            foreach ((double x, double y, double _) in PowerPoles.Along(xy)) Add(new Vector2((float)x, (float)y), "power line pole");
        }
    }

    // Above a cliff and below it are two places, never on the cliff (2026-12-31, Anders). From the world layer, which knows
    // which side the cliff's tags are on: they point down the slope. Most cliffs are drawn without tags: there the map's
    // heights 12 m to each side tell
    bool cliffsDone;

    void AddCliffs()
    {
        if (world == null) return;
        TvHeights heights = TvHeights.Read(MapPackages.LoadBytes(map.gridName, ".bytes"));
        foreach (WorldLine l in world.lines)
        {
            if ((l.kind != WorldLineKind.Cliff && l.kind != WorldLineKind.SmallCliff) || l.xy.Length < 4) continue;
            cliffsDone = true;
            var p = new Vector2[l.xy.Length / 2];
            for (int i = 0; i < p.Length; i++) p[i] = new Vector2(l.xy[2 * i], l.xy[2 * i + 1]);
            var line = new Line { p = p };
            for (int i = 1; i < p.Length; i++) line.length += Vector2.Distance(p[i - 1], p[i]);
            if (line.length < 1f) continue;
            Vector2 middle = Along(line, line.length / 2f);
            float reach = Mathf.Min(3f, line.length / 2f);
            Vector2 along = (Along(line, line.length / 2f + reach) - Along(line, line.length / 2f - reach)).normalized;
            var right = new Vector2(along.y, -along.x);
            int down = l.tags;
            if (down == 0 && heights != null && heights.h != null)
            {
                Vector2 a = middle + right * 12f, b = middle - right * 12f;
                float higher = heights.At(a.x, a.y) - heights.At(b.x, b.y);
                if (Mathf.Abs(higher) >= 1f) down = higher < 0f ? 1 : -1;
            }
            bool any = false;
            if (right.sqrMagnitude > 0.5f)
                foreach (int side in new[] { 1, -1 })
                    any |= Beside(middle, right * side, down == 0 ? "side of a cliff" : down == side ? "foot of a cliff" : "top of a cliff");
            if (!any) Add(middle, "cliff");
            if (line.length >= 30f && Vector2.Distance(p[0], p[p.Length - 1]) >= 1f)
            {
                Add(p[0], "cliff end");
                Add(p[p.Length - 1], "cliff end");
            }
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
                // The corner itself: the line's own point there, when it has one
                Vector2 corner = p[best];
                float nearest = step * step;
                foreach (Vector2 v in line.p)
                    if ((v - p[best]).sqrMagnitude < nearest) { nearest = (v - p[best]).sqrMagnitude; corner = v; }
                // (the two ways the line leaves the corner, together, point to the inside of it)
                if (put != null) put(corner, ((p[best - 4] - corner).normalized + (p[best + 4] - corner).normalized).normalized);
                else Add(corner, what);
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

    // Where the runner stands: as near a place as there is room, straight out from it, in another cell than its own, with
    // nothing in between (the corner of a house in a garden is no place for a control punched from the street outside the
    // garden). The control itself is on the corner of a house, and else just beside the thing, straight out
    bool Beside(Vector2 from, Vector2 way, string what)
    {
        bool fine = area.CellMeters < 4f, house = what == "house corner";
        float first = fine ? 2f : 5f, last = fine ? 7f : 15f;
        CoursePoint own = new CoursePoint(from.x, from.y);
        if (!map.Contains(own)) return false;
        // (the garden may begin right at the wall)
        for (float d = 1f; house && d < 4f; d += 1f)
            if (Private(from + way * d) || (fine && d < 3f && Shut(map.ToCell(new CoursePoint(from.x + way.x * d, from.y + way.y * d))))) return false;
        CoursePoint mark = house ? new CoursePoint(Math.Round(from.x), Math.Round(from.y)) : JustBeside(from, way, fine ? 2f : 4f);
        if (!house && Private(new Vector2((float)mark.e, (float)mark.n))) return false;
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
            // (from half a metre out: the corner itself is on the wall)
            if (Crosses(from + way * 0.5f, to)) return false;
            Keep(mark, at, cell, what);
            return true;
        }
        return false;
    }

    // In a garden or out of bounds, or in a house
    bool Private(Vector2 e)
    {
        int ground = world != null ? world.At(e.x, e.y) & WorldCell.BaseMask : WorldCell.Forest;
        return ground == WorldCell.Plot || ground == WorldCell.Building;
    }

    // The whole metre that lies best straight out from a place, about so far from it (a course is saved in whole metres)
    static CoursePoint JustBeside(Vector2 from, Vector2 way, float meters)
    {
        Vector2 ideal = from + way * meters;
        var best = new CoursePoint(Math.Round(ideal.x), Math.Round(ideal.y));
        float least = float.MaxValue;
        for (int e = Mathf.FloorToInt(ideal.x) - 1; e <= Mathf.FloorToInt(ideal.x) + 2; e++)
            for (int n = Mathf.FloorToInt(ideal.y) - 1; n <= Mathf.FloorToInt(ideal.y) + 2; n++)
            {
                Vector2 off = new Vector2(e - from.x, n - from.y);
                float along = Vector2.Dot(off, way), aside = Mathf.Abs(off.x * way.y - off.y * way.x);
                if (along < meters * 0.6f) continue;
                float cost = 3f * aside + Mathf.Abs(along - meters);
                if (cost < least) { least = cost; best = new CoursePoint(e, n); }
            }
        return best;
    }

    // Ground nobody may enter that is not a house: a garden, water, out of bounds
    bool Shut(Vector2Int cell) => !area.IsPlayable(cell) && (kinds == null || cell.x < 0 || cell.y < 0 || cell.x >= area.Cols || cell.y >= area.Rows
                                                             || kinds[cell.y * area.Cols + cell.x] != GroundKind.Building);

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

    // ---- From the ground: house corners and passages (sprint), small marshes, clearings and field corners (forest) ----

    byte[] LoadKinds()
    {
        if (string.IsNullOrEmpty(map.gridName) || !map.gridName.EndsWith("grid", StringComparison.Ordinal)) return null;
        byte[] read = MapPackages.LoadBytes(map.gridName.Substring(0, map.gridName.Length - 4) + "kinds", ".bytes");
        return read != null && read.Length == area.Rows * area.Cols ? read : null;
    }

    WorldLayer LoadWorld()
    {
        if (string.IsNullOrEmpty(map.gridName) || !map.gridName.EndsWith("grid", StringComparison.Ordinal)) return null;
        return WorldLayer.FromBytes(MapPackages.LoadBytes(map.gridName.Substring(0, map.gridName.Length - 4) + "world", ".bytes"));
    }

    void AddGround()
    {
        if (world != null) HouseCorners();
        if (area.CellMeters < 4f)
        {
            if (kinds == null) return;
            HousePassages(area.Rows, area.Cols);
        }
        else if (world != null && world.cells != null) Patches();
    }

    // The corners that stick out, from the houses' own outlines
    void HouseCorners()
    {
        const float Look = 3f, Apart = 5f;       // metres along the walls the corner is judged by; between two corners
        foreach (WorldArea house in world.areas)
        {
            int count = house.xy.Length / 2;
            if (house.kind != WorldAreaKind.House || house.hole || count < 3) continue;
            var p = new Vector2[count];
            float around = 0f, twice = 0f;
            for (int i = 0; i < count; i++) p[i] = new Vector2(house.xy[2 * i], house.xy[2 * i + 1]);
            for (int i = 0; i < count; i++)
            {
                Vector2 a = p[i] - p[0], b = p[(i + 1) % count] - p[0];
                twice += a.x * b.y - a.y * b.x;
                around += Vector2.Distance(p[i], p[(i + 1) % count]);
            }
            if (around < 4f * Look) continue;
            // So far along the walls from a corner, one way or the other
            Vector2 Along(int from, int step)
            {
                float left = Look;
                int i = from;
                for (int k = 0; k < count; k++)
                {
                    int next = (i + step + count) % count;
                    float d = Vector2.Distance(p[i], p[next]);
                    if (d >= left) return Vector2.Lerp(p[i], p[next], left / d);
                    left -= d;
                    i = next;
                }
                return p[i];
            }
            var corners = new List<(float turn, int i, Vector2 way)>();
            for (int i = 0; i < count; i++)
            {
                Vector2 before = p[i] - Along(i, -1), after = Along(i, 1) - p[i];
                float turn = Vector2.Angle(before, after);
                if (turn < 50f || turn > 140f || (before.x * after.y - before.y * after.x) * twice <= 0f) continue;
                corners.Add((turn, i, (before.normalized - after.normalized).normalized));
            }
            corners.Sort((a, b) => b.turn.CompareTo(a.turn));
            var kept = new List<Vector2>();
            foreach ((float _, int i, Vector2 way) in corners)
            {
                bool near = false;
                foreach (Vector2 k in kept) near |= Vector2.Distance(k, p[i]) < Apart;
                // (another house against it: no corner)
                Vector2 beside = p[i] + way * 1.5f;
                if (near || (world.At(beside.x, beside.y) & WorldCell.BaseMask) == WorldCell.Building) continue;
                kept.Add(p[i]);
                Beside(p[i], way, "house corner");
            }
        }
        // A house drawn with the smallest symbol (0.5 mm: 7.5 m in the forest, 2 m in town): one of its corners
        float half = area.CellMeters < 4f ? 1f : 3.75f;
        foreach (WorldPoint small in world.points)
        {
            if (small.kind != WorldPointKind.SmallBuilding) continue;
            for (int k = 0; k < 4; k++)
            {
                float angle = (small.angle + 45f + 90f * k) * Mathf.Deg2Rad;
                var way = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                if (Beside(new Vector2(small.e, small.n) + way * half * 1.414f, way, "house corner")) break;
            }
        }
    }

    // The passage between two houses that stand near each other: one place for each pair of houses, in the middle of the
    // passage, where one can run in at one end and out at the other (2026-12-31, Anders). A long one is a street, and the
    // middle of a street is nowhere in particular
    void HousePassages(int rows, int cols)
    {
        const int Widest = 4;            // cells: 8 m from wall to wall
        const int Through = 4;           // cells free each way along the passage
        const float Shortest = 2f, Longest = 10f;    // cells from its middle to its ends: 8 to 40 m long
        var house = new int[rows * cols];     // 0: no house, else the house's number
        int houses = 0;
        var stack = new Stack<int>();
        for (int s = 0; s < house.Length; s++)
        {
            if (house[s] != 0 || kinds[s] != GroundKind.Building) continue;
            house[s] = ++houses;
            stack.Push(s);
            while (stack.Count > 0)
            {
                int c = stack.Pop(), x = c % cols, y = c / cols;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
                        int k = ny * cols + nx;
                        if (house[k] != 0 || kinds[k] != GroundKind.Building) continue;
                        house[k] = houses;
                        stack.Push(k);
                    }
            }
        }
        // The first house in a direction, and how many cells away
        int First(int x, int y, int dx, int dy, out int far)
        {
            for (far = 1; far <= Widest; far++)
            {
                int nx = x + dx * far, ny = y + dy * far;
                if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) return 0;
                if (house[ny * cols + nx] != 0) return house[ny * cols + nx];
                if (!area.IsPlayable(new Vector2Int(nx, ny))) return 0;
            }
            return 0;
        }
        var passages = new Dictionary<(int, int), List<Vector2Int>>();
        var ways = new[] { new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(1, 1), new Vector2Int(1, -1) };
        for (int y = 1; y < rows - 1; y++)
            for (int x = 1; x < cols - 1; x++)
            {
                if (house[y * cols + x] != 0 || !area.IsPlayable(new Vector2Int(x, y))) continue;
                foreach (Vector2Int way in ways)
                {
                    int one = First(x, y, way.x, way.y, out int a);
                    if (one == 0) continue;
                    int two = First(x, y, -way.x, -way.y, out int b);
                    if (two == 0 || two == one || Mathf.Abs(a - b) > 1) continue;
                    if ((a + b - 1) * way.magnitude > Widest) continue;
                    bool open = true;
                    for (int k = 1; k <= Through && open; k++)
                        open = area.IsPlayable(new Vector2Int(x - way.y * k, y + way.x * k)) && area.IsPlayable(new Vector2Int(x + way.y * k, y - way.x * k));
                    if (!open) continue;
                    // (a fence or a wall along it: not between the two houses)
                    Vector2 here = MiddleOf(new Vector2(x + 0.5f, y + 0.5f));
                    if (Closest(walls, here, 1.5f) < 1.5f || Crosses(here, MiddleOf(new Vector2(x + 0.5f + way.x * (a - 0.5f), y + 0.5f + way.y * (a - 0.5f))))
                        || Crosses(here, MiddleOf(new Vector2(x + 0.5f - way.x * (b - 0.5f), y + 0.5f - way.y * (b - 0.5f))))) continue;
                    var pair = one < two ? (one, two) : (two, one);
                    if (!passages.TryGetValue(pair, out List<Vector2Int> cells)) passages[pair] = cells = new List<Vector2Int>();
                    cells.Add(new Vector2Int(x, y));
                    break;
                }
            }
        foreach (List<Vector2Int> cells in passages.Values)
        {
            Vector2 middle = Vector2.zero;
            foreach (Vector2Int c in cells) middle += new Vector2(c.x, c.y) / cells.Count;
            float reach = 0f;
            foreach (Vector2Int c in cells) reach = Mathf.Max(reach, Vector2.Distance(new Vector2(c.x, c.y), middle));
            if (reach < Shortest || reach > Longest) continue;       // (two corners that nearly meet; a street)
            Vector2Int best = cells[0];
            foreach (Vector2Int c in cells)
                if ((new Vector2(c.x, c.y) - middle).sqrMagnitude < (new Vector2(best.x, best.y) - middle).sqrMagnitude) best = c;
            CoursePoint at = Point(new Vector2(best.x + 0.5f, best.y + 0.5f));
            at = new CoursePoint(Math.Round(at.e), Math.Round(at.n));
            if (!map.Contains(at) || map.ToCell(at) != best) continue;
            Keep(at, at, best, "passage between two houses");
        }
    }

    // Small places on a forest map: a marsh, a yellow place in the forest, a white one in the green; and the corners of big
    // yellow fields. From the 2 m cells of the world layer: the grid's 10 m cells cannot tell 30 m2 from 200.
    // How small (2026-12-31, Anders: "maybe less than 50 m2 or so", 3 000 was huge): at most 100 m2, about 10 x 10 m. The
    // game's nine forest maps have 60 marshes under 50 m2, 600 under 100 and 2 300 under 200.
    const float LargestSmall = 100f, SmallestSmall = 20f, SmallestWhite = 40f, SmallestField = 3000f;   // m2

    void Patches()
    {
        const float AroundShare = 0.75f, LongestShape = 3f;
        int rows = world.rows, cols = world.cols;
        float cellArea = world.cell * world.cell;
        byte[] ground = world.cells;
        var group = new byte[256];       // 1 marsh, 2 yellow, 3 white, 4 green, 0 anything else
        for (int b = 0; b < 256; b++)
        {
            int kind = b & WorldCell.BaseMask;
            if ((b & WorldCell.Marsh) != 0) group[b] = (byte)(kind == WorldCell.Water ? 0 : 1);
            else if (kind == WorldCell.Open || kind == WorldCell.RoughOpen || kind == WorldCell.Cultivated) group[b] = 2;
            else if (kind == WorldCell.Forest) group[b] = 3;
            else if (kind == WorldCell.LightGreen || kind == WorldCell.Green || kind == WorldCell.DarkGreen) group[b] = 4;
        }
        var state = new byte[rows * cols];   // 1: seen, 2: in a big field
        var cells = new List<int>();
        for (int s = 0; s < state.Length; s++)
        {
            byte own = group[ground[s]];
            if (state[s] != 0 || own == 0 || own == 4) continue;
            int edge = 0, fits = 0;
            cells.Clear();
            cells.Add(s);
            state[s] = 1;
            for (int i = 0; i < cells.Count; i++)
            {
                int c = cells[i], x = c % cols, y = c / cols;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
                        int k = ny * cols + nx;
                        byte other = group[ground[k]];
                        if (other != own) { edge++; if (other == 4 || (own == 2 && other == 3)) fits++; }
                        else if (state[k] == 0) { state[k] = 1; cells.Add(k); }
                    }
            }
            float size = cells.Count * cellArea;
            if (own == 2 && size >= SmallestField) foreach (int c in cells) state[c] = 2;
            if (size > LargestSmall || size < (own == 3 ? SmallestWhite : SmallestSmall)) continue;
            // Never a strip along a road or a stream; a clearing has to stand out from what is round it
            if (own != 1 && fits < AroundShare * edge) continue;
            float sx = 0f, sy = 0f;
            foreach (int c in cells) { sx += (float)(c % cols) / cells.Count; sy += (float)(c / cols) / cells.Count; }
            if (Longness(cells, cols, sx, sy) > LongestShape) continue;
            // The cell of the patch nearest its middle (the middle of a bent one is outside it)
            int best = cells[0];
            float nearest = float.MaxValue;
            foreach (int c in cells)
            {
                float dx = c % cols - sx, dy = c / cols - sy, d = dx * dx + dy * dy;
                if (d < nearest) { nearest = d; best = c; }
            }
            // Its very middle, when that is in it
            int inMiddle = Mathf.RoundToInt(sy) * cols + Mathf.RoundToInt(sx);
            Vector2 at = group[ground[inMiddle]] == own ? PlaceOf(sx, sy) : PlaceOf(best % cols, best / cols);
            if (own != 1 && Closest(roads, at, 12f) < 12f) continue;      // the verge of a road
            Stand(at, own == 1 ? "marsh" : own == 2 ? "clearing" : "white clearing");
        }
        FieldCorners(state, group);
    }

    Vector2 PlaceOf(float x, float y) => new Vector2((float)(world.minE + (x + 0.5) * world.cell), (float)(world.minN + (y + 0.5) * world.cell));

    // Exactly there or not at all (Add would step out of a small marsh to the nearest open ground)
    void Stand(Vector2 e, string what)
    {
        CoursePoint at = new CoursePoint(Math.Round(e.x), Math.Round(e.y));
        if (map.Contains(at) && Room(map.ToCell(at))) Keep(at, at, map.ToCell(at), what);
    }

    // Where a big yellow field has a corner that points out into the forest: much less field round the place than along a
    // straight edge (there half of it), and the field widens from it
    void FieldCorners(byte[] state, byte[] group)
    {
        const int R = 10;                // cells: 20 m
        const float Sharpest = 0.12f, Bluntest = 0.32f, Lean = 0.5f, ForestShare = 0.75f;
        int rows = world.rows, cols = world.cols;
        var corners = new List<(float share, int x, int y, Vector2 inward)>();
        for (int y = R; y < rows - R; y++)
            for (int x = R; x < cols - R; x++)
            {
                int c = y * cols + x;
                if (state[c] != 2 || (state[c - 1] == 2 && state[c + 1] == 2) || (state[c - cols] == 2 && state[c + cols] == 2)) continue;
                int field = 0, all = 0, forest = 0, sx = 0, sy = 0;
                for (int dy = -R; dy <= R; dy += 2)
                    for (int dx = -R; dx <= R; dx += 2)
                    {
                        if (dx * dx + dy * dy > R * R) continue;
                        all++;
                        int k = c + dy * cols + dx;
                        if (state[k] == 2) { field++; sx += dx; sy += dy; }
                        else if (group[world.cells[k]] >= 3) forest++;
                    }
                float share = (float)field / all;
                if (share < Sharpest || share > Bluntest || forest < ForestShare * (all - field)) continue;
                var inward = new Vector2((float)sx / field, (float)sy / field);
                if (inward.magnitude < Lean * R) continue;
                // (28 m in, the field is all round: not the end of a strip along a road or a stream)
                inward = inward.normalized;
                int mx = x + Mathf.RoundToInt(inward.x * 14f), my = y + Mathf.RoundToInt(inward.y * 14f);
                if (mx < 6 || my < 6 || mx >= cols - 6 || my >= rows - 6) continue;
                int wide = 0, looked = 0;
                for (int dy = -6; dy <= 6; dy += 2)
                    for (int dx = -6; dx <= 6; dx += 2) { looked++; if (state[(my + dy) * cols + mx + dx] == 2) wide++; }
                if (wide < 0.9f * looked) continue;
                corners.Add((share, x, y, inward));
            }
        // The sharpest cell of each corner; the control stands a few metres in on the field
        corners.Sort((a, b) => a.share.CompareTo(b.share));
        var near = new HashSet<Vector2Int>();
        foreach ((float _, int x, int y, Vector2 inward) in corners)
        {
            var block = new Vector2Int(x / R, y / R);
            bool close = false;
            for (int dy = -1; dy <= 1 && !close; dy++)
                for (int dx = -1; dx <= 1 && !close; dx++) close = near.Contains(new Vector2Int(block.x + dx, block.y + dy));
            if (close) continue;
            near.Add(block);
            Vector2 at = PlaceOf(x + inward.x * 1.5f, y + inward.y * 1.5f);
            if (Closest(roads, at, 12f) < 12f) continue;
            Add(at, "corner of a field");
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

    // The control is exactly on the object. The runner punches it from there, or, when that is a wall or a cliff nobody
    // stands on, from the nearest open ground beside it
    void Add(Vector2 e, string what)
    {
        CoursePoint exact = new CoursePoint(Math.Round(e.x), Math.Round(e.y));
        if (!map.Contains(exact)) return;
        Vector2Int middle = map.ToCell(exact);
        if (Room(middle)) { Keep(exact, exact, middle, what); return; }
        // (never on a house)
        if (world != null && (world.At(exact.e, exact.n) & WorldCell.BaseMask) == WorldCell.Building) return;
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
        if (best <= ReachMeters) Keep(exact, bestAt, bestCell, what);
    }

    // Open ground to stand on, and all round it. Never on a house
    bool Room(Vector2Int cell)
    {
        if (kinds != null && area.IsPlayable(cell) && kinds[cell.y * area.Cols + cell.x] == GroundKind.Building) return false;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (!area.IsPlayable(new Vector2Int(cell.x + dx, cell.y + dy))) return false;
        return true;
    }

    void Keep(CoursePoint mark, CoursePoint at, Vector2Int cell, string what)
    {
        if (byCell.ContainsKey(cell)) return;   // (points come first: a boulder by a path is a boulder)
        var spot = new Spot { at = map.ToCell(mark) == cell ? mark : at, mark = mark, cell = cell, what = what };
        byCell[cell] = spot;
        all.Add(spot);
    }
}
