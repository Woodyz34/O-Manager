using System;
using System.Collections.Generic;
using MapImport;
using UnityEngine;

// Fences nobody can cross, as the lines the map draws them with (2026-11-30, Ängaryd forest test).
//
// The drawn line was only checked against the grid's 10 m cells, and that made fences hit and miss on forest maps:
//  - where a road runs beside a fence the import opens the fence's cells for the road (GridBuilder.OpenPathsAlongLines),
//    so a line drawn over the fence onto the road met no closed cell at all and went straight over;
//  - where the cells were closed, the line was quietly sent round through the nearest gap within 100 m, so zigzags
//    over the fence were accepted wherever there was a gap close by, and stopped elsewhere.
// ManualPathDrawer now also checks each drawn piece against these lines: a line that clearly crosses a fence and
// carries on beyond it is stopped at once. Gates, crossing points, tunnels, bridges, paths through the fence and the
// open ends of a fence are left alone (the grid decides there, as before).
public static class FenceLines
{
    public struct Hit
    {
        public int line;        // which fence line (index into Fences.lines)
        public int piece;       // which piece of it
        public float t;         // where along the drawn piece (0..1)
        public Vector2 at;      // where (map coordinates)
    }

    public class Fences
    {
        // Everything is kept relative to the map's corner, so the sums stay small on maps in national coordinates
        public double originE, originN;
        public Vector2 Local(CoursePoint p) => new Vector2((float)(p.e - originE), (float)(p.n - originN));
        public readonly List<Vector2[]> lines = new List<Vector2[]>();
        // Places where a fence may be crossed: (a, b, reach) = within reach metres of the piece a-b
        public readonly List<(Vector2 a, Vector2 b, float reach)> openings = new List<(Vector2, Vector2, float)>();
        readonly Dictionary<Vector2Int, List<(int, int)>> buckets = new Dictionary<Vector2Int, List<(int, int)>>();
        readonly Dictionary<Vector2Int, List<int>> openingBuckets = new Dictionary<Vector2Int, List<int>>();
        const float Bucket = 25f;

        static Vector2Int B(Vector2 p) => new Vector2Int(Mathf.FloorToInt(p.x / Bucket), Mathf.FloorToInt(p.y / Bucket));

        internal void Index()
        {
            for (int l = 0; l < lines.Count; l++)
            {
                Vector2[] line = lines[l];
                for (int i = 0; i + 1 < line.Length; i++) AddToBuckets(buckets, line[i], line[i + 1], 0f, (l, i));
            }
            for (int k = 0; k < openings.Count; k++) AddToBuckets(openingBuckets, openings[k].a, openings[k].b, openings[k].reach, k);
        }

        static void AddToBuckets<T>(Dictionary<Vector2Int, List<T>> into, Vector2 a, Vector2 b, float grow, T item)
        {
            Vector2Int lo = B(Vector2.Min(a, b) - Vector2.one * grow), hi = B(Vector2.Max(a, b) + Vector2.one * grow);
            for (int x = lo.x; x <= hi.x; x++)
            {
                for (int y = lo.y; y <= hi.y; y++)
                {
                    var key = new Vector2Int(x, y);
                    if (!into.TryGetValue(key, out List<T> list)) into[key] = list = new List<T>();
                    list.Add(item);
                }
            }
        }

        // Every place the drawn piece p0-p1 crosses a fence, nearest p0 first
        public void Crossings(Vector2 p0, Vector2 p1, List<Hit> hits)
        {
            hits.Clear();
            Vector2Int lo = B(Vector2.Min(p0, p1)), hi = B(Vector2.Max(p0, p1));
            for (int x = lo.x; x <= hi.x; x++)
            {
                for (int y = lo.y; y <= hi.y; y++)
                {
                    if (!buckets.TryGetValue(new Vector2Int(x, y), out var list)) continue;
                    foreach ((int l, int i) in list)
                    {
                        Vector2[] line = lines[l];
                        if (!Cross(p0, p1, line[i], line[i + 1], out float t, out Vector2 at)) continue;
                        bool seen = false;
                        foreach (Hit h in hits) if (h.line == l && h.piece == i) { seen = true; break; }
                        if (!seen) hits.Add(new Hit { line = l, piece = i, t = t, at = at });
                    }
                }
            }
            hits.Sort((a, b) => a.t.CompareTo(b.t));
            // A line through a corner of the fence (or where two fence pieces meet, or one fence drawn twice) hits
            // two pieces at the same spot: that is one crossing
            for (int k = hits.Count - 1; k > 0; k--)
            {
                if (Vector2.Distance(hits[k].at, hits[k - 1].at) < 0.2f) hits.RemoveAt(k);
            }
        }

        // On a bridge the course setter drew (e0, n0, e1, n1, ... in the map's metres): the way over the fence is there
        public bool OnBridge(List<float[]> bridges, Vector2 p, float reach)
        {
            foreach (float[] b in bridges)
                for (int i = 0; i + 3 < b.Length; i += 2)
                {
                    var a = new Vector2((float)(b[i] - originE), (float)(b[i + 1] - originN));
                    var c = new Vector2((float)(b[i + 2] - originE), (float)(b[i + 3] - originN));
                    if (Vector2.Distance(p, Nearest(p, a, c)) <= reach) return true;
                }
            return false;
        }

        // A gate, a crossing point, a tunnel, a bridge, a path through the fence or the open end of a fence near p
        public bool NearOpening(Vector2 p)
        {
            if (!openingBuckets.TryGetValue(B(p), out List<int> list)) return false;
            foreach (int k in list)
            {
                var (a, b, reach) = openings[k];
                if (Vector2.Distance(p, Nearest(p, a, b)) <= reach) return true;
            }
            return false;
        }

        // How far p is from fence line l (metres), and on which side of it (+1 / -1, as Side for its pieces). Where
        // the nearest point is a corner of the fence, the side is taken across the corner (both pieces' normals), so
        // a point just round a bend is not put on the wrong side.
        public float Distance(int l, Vector2 p, out int side)
        {
            Vector2[] line = lines[l];
            float best = float.MaxValue;
            int at = 0;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                float d = Vector2.Distance(p, Nearest(p, line[i], line[i + 1]));
                if (d >= best) continue;
                best = d;
                at = i;
            }
            Vector2 a = line[at], b = line[at + 1];
            Vector2 q = Nearest(p, a, b);
            Vector2 normal = Normal(a, b);
            if ((q - a).sqrMagnitude < 1e-8f && at > 0) normal += Normal(line[at - 1], a);
            else if ((q - b).sqrMagnitude < 1e-8f && at + 2 < line.Length) normal += Normal(b, line[at + 2]);
            float dot = Vector2.Dot(p - q, normal);
            side = dot > 0f ? 1 : dot < 0f ? -1 : 0;
            return best;
        }

        // How far along fence line l the point at on its piece is (metres from its start)
        public float Along(int l, int piece, Vector2 at)
        {
            Vector2[] line = lines[l];
            float sum = 0f;
            for (int i = 0; i < piece && i + 1 < line.Length; i++) sum += Vector2.Distance(line[i], line[i + 1]);
            return sum + Vector2.Distance(line[Mathf.Min(piece, line.Length - 1)], at);
        }

        // How far apart two places along fence line l are (round the shorter way on a fence that closes on itself)
        public float AlongGap(int l, float a, float b)
        {
            float gap = Mathf.Abs(a - b);
            Vector2[] line = lines[l];
            if (Vector2.Distance(line[0], line[line.Length - 1]) > 0.01f) return gap;
            float total = Along(l, line.Length - 2, line[line.Length - 1]);
            return Mathf.Min(gap, total - gap);
        }
    }

    public static int Side(Vector2 a, Vector2 b, Vector2 p)
    {
        float cross = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
        return cross > 0f ? 1 : cross < 0f ? -1 : 0;
    }

    // The left-hand normal of a-b (the +1 side of Side)
    static Vector2 Normal(Vector2 a, Vector2 b)
    {
        Vector2 d = b - a;
        float l = d.magnitude;
        return l < 1e-6f ? Vector2.zero : new Vector2(-d.y, d.x) / l;
    }

    static Vector2 Nearest(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float l2 = ab.sqrMagnitude;
        if (l2 < 1e-8f) return a;
        return a + ab * Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
    }

    static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out float t, out Vector2 at)
    {
        t = 0f;
        at = a;
        Vector2 r = b - a, s = d - c;
        float den = r.x * s.y - r.y * s.x;
        if (Mathf.Abs(den) < 1e-9f) return false;
        Vector2 q = c - a;
        t = (q.x * s.y - q.y * s.x) / den;
        float u = (q.x * r.y - q.y * r.x) / den;
        if (t < 0f || t > 1f || u < 0f || u > 1f) return false;
        at = a + r * t;
        return true;
    }

    // Openings: a crossing point or a tunnel drawn as a point, a path or road that crosses the fence, a bridge or
    // tunnel drawn as lines, and the free end of a fence (the gap beside it)
    const float PointReach = 20f;
    const float PathReach = 12f;
    public const float BridgeReach = 12f;
    const float EndReach = 6f;
    const float Touching = 1.5f;   // a fence end this close to another blocking line is joined to it (no gap)

    static readonly Dictionary<string, Fences> cache = new Dictionary<string, Fences>();

    // The map's fences, or null when it has none (sprint maps, maps without map objects)
    public static Fences For(MapDefinition map)
    {
        if (map == null || map.IsSprint || string.IsNullOrEmpty(map.linesPath)) return null;
        string key = map.linesPath + "|" + map.editedAt;
        if (cache.TryGetValue(key, out Fences known)) return known;
        Fences fences = null;
        try
        {
            fences = Build(map);
        }
        catch (Exception e)
        {
            Debug.LogWarning("FenceLines: could not read the fences of " + map.displayName + ": " + e.Message);
            fences = null;
        }
        cache[key] = fences;
        return fences;
    }

    static Fences Build(MapDefinition map)
    {
        MapFeatures features = MapFeatures.Load(map.linesPath);
        if (features == null) return null;
        var fences = new Fences { originE = map.minx, originN = map.miny };
        var paths = new List<Vector2[]>();
        var blocking = new List<Vector2[]>();   // every blocking line (walls, cliffs, houses ... and the fences)
        var role = new Dictionary<string, (TerrainRole role, bool fence)>();
        for (int f = 0; f < features.Count; f++)
        {
            string layer = features.Layer(f);
            if (!role.TryGetValue(layer, out var r))
            {
                TerrainRole rr = Passages.Rule(layer, false).role;
                r = (rr, rr == TerrainRole.BlockingLine && IsFence(layer));
                role[layer] = r;
            }
            bool isPath = r.role == TerrainRole.Path || r.role == TerrainRole.Stairs;
            bool isBridge = r.role == TerrainRole.Bridge;
            bool isBlocking = r.role == TerrainRole.BlockingLine;
            if (!isPath && !isBridge && !isBlocking) continue;
            foreach (Vector2[] line in Lines(features, f, fences))
            {
                if (r.fence) fences.lines.Add(line);
                if (isBlocking) blocking.Add(line);
                if (isPath) paths.Add(line);
                if (isBridge)
                    for (int i = 0; i + 1 < line.Length; i++) fences.openings.Add((line[i], line[i + 1], BridgeReach));
            }
        }
        if (fences.lines.Count == 0) return null;

        // Gates, crossing points and tunnels drawn as points
        if (!string.IsNullOrEmpty(map.pointsPath))
        {
            MapFeatures points = MapFeatures.Load(map.pointsPath);
            if (points != null)
            {
                var pointRole = new Dictionary<string, bool>();
                for (int f = 0; f < points.Count; f++)
                {
                    string layer = points.Layer(f);
                    if (!pointRole.TryGetValue(layer, out bool opens))
                    {
                        opens = PointOpens(layer);
                        pointRole[layer] = opens;
                    }
                    if (!opens) continue;
                    if (points.KindOf(f) != MapFeatures.Kind.Point || points.PartEnd(f) == points.FirstPart(f)) continue;
                    int c = points.PartStart(points.FirstPart(f));
                    var p = new Vector2((float)(points.X(c) - fences.originE), (float)(points.Y(c) - fences.originN));
                    fences.openings.Add((p, p, PointReach));
                }
            }
        }

        // Paths and roads that cross a fence (the import opens the fence there as well)
        foreach (Vector2[] fence in fences.lines)
        {
            Vector2 lo = fence[0], hi = fence[0];
            foreach (Vector2 p in fence) { lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p); }
            foreach (Vector2[] path in paths)
            {
                for (int i = 0; i + 1 < path.Length; i++)
                {
                    Vector2 a = path[i], b = path[i + 1];
                    if (Mathf.Max(a.x, b.x) < lo.x || Mathf.Min(a.x, b.x) > hi.x || Mathf.Max(a.y, b.y) < lo.y || Mathf.Min(a.y, b.y) > hi.y) continue;
                    for (int k = 0; k + 1 < fence.Length; k++)
                    {
                        if (Cross(a, b, fence[k], fence[k + 1], out _, out Vector2 at)) fences.openings.Add((at, at, PathReach));
                    }
                }
            }
        }

        // The free ends of the fences: the gap beside them is a way through
        foreach (Vector2[] fence in fences.lines)
        {
            if (Vector2.Distance(fence[0], fence[fence.Length - 1]) < 0.01f) continue;   // a closed ring has no ends
            foreach (Vector2 end in new[] { fence[0], fence[fence.Length - 1] })
            {
                if (!Joined(end, fence, blocking)) fences.openings.Add((end, end, EndReach));
            }
        }

        fences.Index();
        Debug.Log($"FenceLines: {fences.lines.Count} fence lines and {fences.openings.Count} openings on {map.displayName}");
        return fences;
    }

    static bool Joined(Vector2 end, Vector2[] own, List<Vector2[]> blocking)
    {
        foreach (Vector2[] other in blocking)
        {
            if (other == own) continue;
            for (int i = 0; i + 1 < other.Length; i++)
            {
                Vector2 a = other[i], b = other[i + 1];
                if (end.x < Mathf.Min(a.x, b.x) - Touching || end.x > Mathf.Max(a.x, b.x) + Touching ||
                    end.y < Mathf.Min(a.y, b.y) - Touching || end.y > Mathf.Max(a.y, b.y) + Touching) continue;
                if (Vector2.Distance(end, Nearest(end, a, b)) < Touching) return true;
            }
        }
        return false;
    }

    // A fence of any kind that the import says nobody can cross. Walls, cliffs, hedges, building outlines and
    // out-of-bounds edges are not fences: drawing by them stays as before.
    static bool IsFence(string layer)
    {
        if (layer == null || layer.Length < 6 || !int.TryParse(layer.Substring(0, 3), out int major)) return false;
        string name = layer.Length > 7 ? layer.Substring(7).ToLowerInvariant() : "";
        if (name.Contains("mur") || name.Contains("wall") || name.Contains("tunnel") || name.Contains("genomgång") ||
            name.Contains("passage")) return false;
        if (name.Contains("staket") || name.Contains("stängsel") || name.Contains("stangsel") || name.Contains("fence") ||
            name.Contains("railing") || name.Contains("räcke") || name.Contains("gjerde") || name.Contains("hegn")) return true;
        return major == 516 || major == 518 || major == 522 || major == 524;
    }

    // A point symbol the import opens a fence for (gate, crossing point) or a tunnel or footbridge drawn as a point
    static bool PointOpens(string layer)
    {
        if (layer == null || layer.Length < 6 || !int.TryParse(layer.Substring(0, 6), out int number)) return false;
        int major = number / 1000;
        string name = layer.Length > 7 ? layer.Substring(7).ToLowerInvariant() : "";
        if (major == 512 || name.Contains("tunnel") || name.Contains("genomgång") || name.Contains("grind") ||
            name.Contains("gate") || name.Contains("crossing") || name.Contains("passage")) return true;
        var symbol = new MapSymbol
        {
            major = major,
            minor = number % 1000,
            name = name,
            kind = SymbolKind.Point,
        };
        symbol.code = symbol.major + (symbol.minor > 0 ? "." + symbol.minor : "");
        try
        {
            return SymbolRules.For(symbol, false).role == TerrainRole.Crossing;
        }
        catch (Exception)
        {
            return false;
        }
    }

    static IEnumerable<Vector2[]> Lines(MapFeatures features, int f, Fences fences)
    {
        if (features.KindOf(f) != MapFeatures.Kind.Line && features.KindOf(f) != MapFeatures.Kind.MultiLine) yield break;
        for (int p = features.FirstPart(f); p < features.PartEnd(f); p++)
        {
            int from = features.PartStart(p), n = features.PartStart(p + 1) - from;
            if (n < 2) continue;
            var points = new Vector2[n];
            for (int i = 0; i < n; i++)
                points[i] = new Vector2((float)(features.X(from + i) - fences.originE), (float)(features.Y(from + i) - fences.originN));
            yield return points;
        }
    }
}
