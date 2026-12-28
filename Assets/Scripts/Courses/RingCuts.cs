using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MapImport;
using UnityEngine;

// Where a control ring is opened up so it does not hide what the runner has to see (2026-12-28, Anders: on real
// competition maps the ring is cut over a stone, a knoll, a cliff or another small, important object that lies right
// under the line; contours, paths, walls and other long things are not cut for).
//
// An object counts as hidden when its middle lies under the ring's line, a short cliff when at least half of it does,
// a long one when the ring runs along it, and a small house when at least half of it is covered. The objects come from
// the map package (points.json, lines.json and the house outlines in world.bytes), read in the background: a ring drawn
// before they are ready is whole, and is cut as soon as they are (CourseRenderer, ContestReplay).
public sealed class RingCuts
{
    // A part of the ring left out, in radians counter-clockwise from east: from <= angle <= to (to may be over 2 pi)
    public struct Gap { public float from, to; }

    struct Spot { public float e, n, size; public bool minor; }     // size: the symbol's radius
    struct Shape { public float[] xy; public bool area; public float minE, minN, maxE, maxN; }

    const float Cell = 50f;
    const float MostCut = 0.35f;        // never more of the ring than this is left out
    const float MostCutMinor = 0.15f;   // bushes and trees only while less than this is
    const float Margin = 1.5f;          // clear on each side of the object. Metres at 1:15 000, like the sizes below
    const float ShortestArc = 5f;       // a shorter piece of ring between two gaps is left out too

    readonly float scale;               // 1 on a forest map, CourseRenderer.SprintSize on a sprint map
    readonly List<Spot> spots = new List<Spot>();
    readonly List<Shape> shapes = new List<Shape>();
    readonly Dictionary<long, List<int>> spotsIn = new Dictionary<long, List<int>>();
    readonly Dictionary<long, List<int>> shapesIn = new Dictionary<long, List<int>>();
    readonly Dictionary<(float e, float n, float radius), List<Gap>> known = new Dictionary<(float, float, float), List<Gap>>();

    // ---- The map's cuts, made once in the background ----

    static MapDefinition loadedFor;
    static Task<RingCuts> loading;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        loadedFor = null;
        loading = null;
    }

    // The cuts of a map; null while they are being read (ask again later). Main thread.
    public static RingCuts For(MapDefinition map)
    {
        if (map == null) return null;
        if (loadedFor != map || loading == null)
        {
            string points = map.pointsPath, lines = map.linesPath, grid = map.gridName;
            string world = MapPackages.IsPackagePath(grid) && grid.EndsWith("grid", StringComparison.Ordinal) ? grid.Substring(0, grid.Length - 4) + "world" : null;
            float scale = CourseRenderer.SizeFor(map);
            loadedFor = map;
            loading = Task.Run(() =>
            {
                // The race reads the same files as it starts: let it, and find them read already
                Thread.Sleep(1200);
                return Read(points, lines, world, scale);
            });
        }
        return loading.IsCompleted ? loading.Result : null;
    }

    static RingCuts Read(string pointsPath, string linesPath, string worldPath, float scale)
    {
        MapFeatures points = null, lines = null;
        WorldLayer world = null;
        try
        {
            points = MapFeatures.Load(pointsPath);
            lines = MapFeatures.Load(linesPath);
            if (worldPath != null) world = WorldLayer.FromBytes(MapPackages.LoadBytes(worldPath, ".bytes"));
        }
        catch (Exception e)
        {
            Debug.LogWarning("RingCuts: the rings stay whole where the map could not be read: " + e.Message);
        }
        try { return new RingCuts(points, lines, world, scale); }
        catch (Exception e)
        {
            Debug.LogWarning("RingCuts: the rings stay whole: " + e.Message);
            return new RingCuts(null, null, null, scale);
        }
    }

    // ---- What a ring is cut for ----

    // The radius of a point symbol (metres at 1:15 000), 0 = not cut for. minor: common things that are cut for last.
    // The numbers are ISOM 2017's: the import has translated older maps (SymbolRules.Isom2017Major).
    static float SizeOf(int symbol, out bool minor)
    {
        minor = symbol == 417 || symbol == 418 || symbol == 522;
        switch (symbol)
        {
            case 204: return 3f;                                    // boulder
            case 205: return 4.5f;                                  // large boulder
            case 206: case 207: return 5f;                          // gigantic boulder, boulder cluster
            case 201: case 202: return 5f;                          // the smallest cliff
            case 203: return 5f;                                    // rocky pit, cave
            case 109: return 3.75f;                                 // small knoll
            case 110: return 5f;                                    // elongated knoll
            case 111: case 112: return 5f;                          // small depression, pit
            case 115: return 5f;                                    // prominent landform feature
            case 303: case 311: case 312: case 313: return 5.5f;    // water hole, well, spring, water feature
            case 417: return 5.5f;                                  // large tree
            case 418: return 3.5f;                                  // bush or small tree
            case 419: return 5f;                                    // vegetation feature
            case 521: return 4.5f;                                  // the smallest building
            case 522: return 2.5f;                                  // pillar
            case 523: return 5.5f;                                  // small ruin
            case 524: return 7f;                                    // high tower
            case 525: case 526: case 527: return 5.5f;              // small tower, cairn, fodder rack
            case 520: case 530: case 531: case 539: return 5.5f;    // man-made feature (ring, x)
            case 542: case 545: case 552: return 5.5f;              // ancient monument, grave
        }
        return 0f;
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

    public RingCuts(MapFeatures points, MapFeatures lines, WorldLayer world, float scale)
    {
        this.scale = scale;
        if (points != null)
        {
            var size = new float[points.LayerCount];
            var minor = new bool[points.LayerCount];
            for (int l = 0; l < size.Length; l++) size[l] = SizeOf(Symbol(points.LayerName(l)), out minor[l]) * scale;
            for (int f = 0; f < points.Count; f++)
            {
                int layer = points.LayerIndex(f);
                if (size[layer] <= 0f || points.KindOf(f) != MapFeatures.Kind.Point || points.PartEnd(f) == points.FirstPart(f)) continue;
                Vector2 at = points.At(points.PartStart(points.FirstPart(f)));
                Into(spotsIn, at.x, at.y, at.x, at.y, spots.Count);
                spots.Add(new Spot { e = at.x, n = at.y, size = size[layer], minor = minor[layer] });
            }
        }
        if (lines != null)
        {
            var symbol = new int[lines.LayerCount];
            for (int l = 0; l < symbol.Length; l++) symbol[l] = Symbol(lines.LayerName(l));
            for (int f = 0; f < lines.Count; f++)
            {
                int s = symbol[lines.LayerIndex(f)];
                bool cliff = s == 201 || s == 202, outline = s == 206 || s == 521 || s == 523;
                if (!cliff && !outline) continue;
                for (int p = lines.FirstPart(f); p < lines.PartEnd(f); p++)
                {
                    if (lines.PartStart(p + 1) - lines.PartStart(p) < 2) continue;
                    float[] xy = lines.Floats(p);
                    int last = xy.Length - 2;
                    bool closed = xy.Length >= 8 && Mathf.Abs(xy[0] - xy[last]) + Mathf.Abs(xy[1] - xy[last + 1]) < 0.5f;
                    if (cliff || closed) AddShape(xy, !cliff);
                }
            }
        }
        if (world != null)
            foreach (WorldArea area in world.areas)
                if (area.kind == WorldAreaKind.House && !area.hole) AddShape(area.xy, true);
    }

    void AddShape(float[] xy, bool area)
    {
        if (xy == null || xy.Length < (area ? 6 : 4)) return;
        var shape = new Shape { xy = xy, area = area, minE = float.MaxValue, minN = float.MaxValue, maxE = float.MinValue, maxN = float.MinValue };
        for (int i = 0; i + 1 < xy.Length; i += 2)
        {
            shape.minE = Mathf.Min(shape.minE, xy[i]);
            shape.maxE = Mathf.Max(shape.maxE, xy[i]);
            shape.minN = Mathf.Min(shape.minN, xy[i + 1]);
            shape.maxN = Mathf.Max(shape.maxN, xy[i + 1]);
        }
        // A house wider than this is never mostly under the line
        if (area && Mathf.Max(shape.maxE - shape.minE, shape.maxN - shape.minN) > 40f * scale) return;
        Into(shapesIn, shape.minE, shape.minN, shape.maxE, shape.maxN, shapes.Count);
        shapes.Add(shape);
    }

    static long Key(int e, int n) => ((long)e << 32) ^ (uint)n;

    static void Into(Dictionary<long, List<int>> cells, float minE, float minN, float maxE, float maxN, int index)
    {
        for (int e = Mathf.FloorToInt(minE / Cell); e <= Mathf.FloorToInt(maxE / Cell); e++)
            for (int n = Mathf.FloorToInt(minN / Cell); n <= Mathf.FloorToInt(maxN / Cell); n++)
            {
                if (!cells.TryGetValue(Key(e, n), out List<int> list)) cells[Key(e, n)] = list = new List<int>();
                list.Add(index);
            }
    }

    static HashSet<int> Near(Dictionary<long, List<int>> cells, float e, float n, float reach)
    {
        var found = new HashSet<int>();
        for (int i = Mathf.FloorToInt((e - reach) / Cell); i <= Mathf.FloorToInt((e + reach) / Cell); i++)
            for (int k = Mathf.FloorToInt((n - reach) / Cell); k <= Mathf.FloorToInt((n + reach) / Cell); k++)
                if (cells.TryGetValue(Key(i, k), out List<int> list)) foreach (int index in list) found.Add(index);
        return found;
    }

    // ---- The gaps of one ring ----

    struct Wish { public float middle, half; public bool minor; }   // radians
    const float Turn = Mathf.PI * 2f;

    // centre and radius in the map's metres, to the middle of the line. In order round the ring, never overlapping.
    public List<Gap> Gaps(CoursePoint centre, float radius)
    {
        float e = (float)centre.e, n = (float)centre.n;
        if (known.TryGetValue((e, n, radius), out List<Gap> gaps)) return gaps;
        if (known.Count > 1000) known.Clear();      // a control dragged about in the course builder
        return known[(e, n, radius)] = Find(e, n, radius);
    }

    List<Gap> Find(float e, float n, float radius)
    {
        float half = CourseRenderer.LineWidthMeters * scale / 2f;
        float margin = Margin * scale;
        var wishes = new List<Wish>();

        foreach (int i in Near(spotsIn, e, n, radius + half + 2f * scale))
        {
            Spot spot = spots[i];
            float de = spot.e - e, dn = spot.n - n;
            // Its middle under the line, or as good as
            if (Mathf.Abs(Mathf.Sqrt(de * de + dn * dn) - radius) > half + 0.15f * spot.size) continue;
            wishes.Add(new Wish { middle = Mathf.Atan2(dn, de), half = (spot.size + margin) / radius, minor = spot.minor });
        }
        foreach (int i in Near(shapesIn, e, n, radius + half))
        {
            Shape shape = shapes[i];
            if (shape.area) House(shape, e, n, radius, half, margin, wishes);
            else Cliff(shape.xy, e, n, radius, half, margin, wishes);
        }
        if (wishes.Count == 0) return new List<Gap>();

        // The important things first, the narrowest first, as long as enough of the ring is left to be seen as a ring
        wishes.Sort((a, b) => a.minor != b.minor ? (a.minor ? 1 : -1) : a.half != b.half ? a.half.CompareTo(b.half) : a.middle.CompareTo(b.middle));
        var gaps = new List<Gap>();
        float shortest = ShortestArc * scale / radius;
        foreach (Wish wish in wishes)
        {
            List<Gap> more = With(gaps, wish, shortest);
            float cut = 0f;
            foreach (Gap gap in more) cut += gap.to - gap.from;
            if (cut <= Turn * (wish.minor ? MostCutMinor : MostCut)) gaps = more;
        }
        return gaps;
    }

    // A small house: the share of it that lies under the line, tried on a net of points
    static void House(Shape shape, float e, float n, float radius, float half, float margin, List<Wish> wishes)
    {
        const int net = 12;
        int inside = 0, covered = 0;
        float middle = float.NaN, low = 0f, high = 0f;
        for (int i = 0; i < net; i++)
            for (int k = 0; k < net; k++)
            {
                float x = Mathf.Lerp(shape.minE, shape.maxE, (i + 0.5f) / net), y = Mathf.Lerp(shape.minN, shape.maxN, (k + 0.5f) / net);
                if (!Inside(shape.xy, x, y)) continue;
                inside++;
                if (!Under(x, y, e, n, radius, half)) continue;
                covered++;
                Widen(Mathf.Atan2(y - n, x - e), ref middle, ref low, ref high);
            }
        if (inside == 0 || covered * 2 < inside) return;
        wishes.Add(new Wish { middle = middle + (low + high) / 2f, half = (high - low) / 2f + margin / radius });
    }

    // A cliff: every stretch of it under the line. Cut when the stretches are half of the cliff, or when one of them runs
    // along the ring for more than twice the line's width; a long cliff that just crosses the ring is seen anyway.
    static void Cliff(float[] xy, float e, float n, float radius, float half, float margin, List<Wish> wishes)
    {
        float step = half / 3f, length = 0f, hidden = 0f;
        var stretches = new List<(Wish wish, float length)>();
        float middle = float.NaN, low = 0f, high = 0f, run = 0f;
        void End()
        {
            if (run > 0f) stretches.Add((new Wish { middle = middle + (low + high) / 2f, half = (high - low) / 2f + margin / radius }, run));
            middle = float.NaN;
            low = high = run = 0f;
        }
        for (int i = 0; i + 3 < xy.Length; i += 2)
        {
            float ax = xy[i], ay = xy[i + 1], bx = xy[i + 2], by = xy[i + 3];
            float piece = Mathf.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            if (piece <= 0f) continue;
            length += piece;
            // A piece that can't reach the ring (long cliffs have thousands)
            if (Mathf.Min(ax, bx) > e + radius + half || Mathf.Max(ax, bx) < e - radius - half ||
                Mathf.Min(ay, by) > n + radius + half || Mathf.Max(ay, by) < n - radius - half)
            {
                End();
                continue;
            }
            int steps = Mathf.Max(1, Mathf.CeilToInt(piece / step));
            for (int k = 0; k < steps; k++)
            {
                float t = (k + 0.5f) / steps, x = ax + (bx - ax) * t, y = ay + (by - ay) * t;
                if (!Under(x, y, e, n, radius, half))
                {
                    End();
                    continue;
                }
                run += piece / steps;
                hidden += piece / steps;
                Widen(Mathf.Atan2(y - n, x - e), ref middle, ref low, ref high);
            }
        }
        End();
        bool most = hidden * 2f >= length;
        foreach (var (wish, along) in stretches)
            if (most || along > half * 4f) wishes.Add(wish);
    }

    static bool Under(float x, float y, float e, float n, float radius, float half) =>
        Mathf.Abs(Mathf.Sqrt((x - e) * (x - e) + (y - n) * (y - n)) - radius) <= half;

    // The angles seen so far, as the way from the first one
    static void Widen(float angle, ref float middle, ref float low, ref float high)
    {
        if (float.IsNaN(middle)) middle = angle;
        float way = Mathf.Repeat(angle - middle + Mathf.PI, Turn) - Mathf.PI;
        low = Mathf.Min(low, way);
        high = Mathf.Max(high, way);
    }

    static bool Inside(float[] xy, float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = xy.Length - 2; i + 1 < xy.Length; j = i, i += 2)
            if ((xy[i + 1] > y) != (xy[j + 1] > y) && x < (xy[j] - xy[i]) * (y - xy[i + 1]) / (xy[j + 1] - xy[i + 1]) + xy[i]) inside = !inside;
        return inside;
    }

    // The gaps with one more, those that meet (or leave hardly any ring between them) made one
    static List<Gap> With(List<Gap> gaps, Wish wish, float shortest)
    {
        float start = Mathf.Repeat(wish.middle - wish.half, Turn);
        var all = new List<Gap>(gaps) { new Gap { from = start, to = start + 2f * wish.half } };
        all.Sort((a, b) => a.from.CompareTo(b.from));
        var joined = new List<Gap>();
        foreach (Gap gap in all)
        {
            Gap last = joined.Count > 0 ? joined[joined.Count - 1] : default;
            if (joined.Count > 0 && gap.from <= last.to + shortest)
            {
                last.to = Mathf.Max(last.to, gap.to);
                joined[joined.Count - 1] = last;
            }
            else joined.Add(gap);
        }
        // Round the end: the last one may reach the first
        while (joined.Count > 1 && joined[joined.Count - 1].to + shortest >= joined[0].from + Turn)
        {
            Gap last = joined[joined.Count - 1];
            last.to = Mathf.Max(last.to, joined[0].to + Turn);
            joined[joined.Count - 1] = last;
            joined.RemoveAt(0);
        }
        return joined;
    }

    // The pieces of ring left between the gaps (from, to in radians); empty when there are no gaps: the ring is whole
    public static List<Gap> Arcs(List<Gap> gaps)
    {
        var arcs = new List<Gap>();
        for (int i = 0; gaps != null && i < gaps.Count; i++)
        {
            float to = i + 1 < gaps.Count ? gaps[i + 1].from : gaps[0].from + Turn;
            if (to > gaps[i].to) arcs.Add(new Gap { from = gaps[i].to, to = to });
        }
        return arcs;
    }
}
