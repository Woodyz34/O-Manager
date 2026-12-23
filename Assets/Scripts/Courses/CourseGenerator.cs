using System;
using System.Threading;
using System.Collections.Generic;
using UnityEngine;

// Where on a map a generated course may go. The grid covers a rectangle around the map, and everything outside
// the drawn map (and the legend, logo and north arrow) is stored as ordinary fast ground. So the drawn map is
// found from the grid itself: every cell that is not plain 1.0 ground is a map feature, the features are grown
// together, enclosed holes are filled, and the biggest piece is the map. Controls must lie in the part of it a
// runner can reach from everywhere else.
// Imported maps (OCAD/OOM) instead close every cell outside the drawn map (speed 0), so there the map is
// everything that is not closed ground reached from the grid's border.
public class MapPlayArea
{
    public int Rows { get; private set; }
    public int Cols { get; private set; }
    public bool[,] playable;          // walkable, inside the map and connected to the rest of the course area
    public int[,] distanceToOutside;  // cells to the nearest cell outside the drawn map (chessboard distance)
    public List<Vector2Int> cells = new List<Vector2Int>();

    public float CellMeters { get; private set; }

    const float CloseMeters = 60f;        // closes the gaps between map features at the map edge
    const float EdgeMarginForest = 50f;   // keep controls this far inside the map edge
    const float EdgeMarginSprint = 20f;

    static readonly Dictionary<string, MapPlayArea> cache = new Dictionary<string, MapPlayArea>();
    static readonly object cacheLock = new object();

    // After a map has been built again (its edge changed)
    public static void Forget(string mapId)
    {
        lock (cacheLock) cache.Remove(mapId ?? "");
    }

    public static MapPlayArea For(MapDefinition map, MapGrid grid)
    {
        lock (cacheLock)
        {
            if (!cache.TryGetValue(map.id, out MapPlayArea area))
            {
                area = new MapPlayArea(grid, map.gridSize, map.IsSprint);
                cache[map.id] = area;
            }
            return area;
        }
    }

    MapPlayArea() { }

    // The part of this area inside a polygon the player drew (corners in grid coordinates, x = column, y = row),
    // at least marginMeters inside its edge. Controls then stay inside it; the routes between them may still leave it.
    public MapPlayArea Within(IList<Vector2> gridPolygon, float marginMeters)
    {
        MapPlayArea area = new MapPlayArea { Rows = Rows, Cols = Cols, CellMeters = CellMeters };
        // The same rule as an out-of-bounds area: the cells whose centre is inside, and the cells the edge runs through
        float[,] mark = new float[Rows, Cols];
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                mark[i, j] = 1f;
        ForbiddenRaster.Close(mark, gridPolygon, false);
        bool[,] outsideDrawn = new bool[Rows, Cols];
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                outsideDrawn[i, j] = mark[i, j] > 0f;
        int[,] toDrawnEdge = area.Distance(outsideDrawn);
        int margin = Mathf.Max(0, Mathf.RoundToInt(marginMeters / CellMeters));

        area.distanceToOutside = new int[Rows, Cols];
        bool[,] candidate = new bool[Rows, Cols];
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
            {
                area.distanceToOutside[i, j] = Math.Min(distanceToOutside[i, j], toDrawnEdge[i, j]);
                candidate[i, j] = playable[i, j] && toDrawnEdge[i, j] > margin;
            }
        area.playable = area.Largest(candidate, (i, j) => true);
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                if (area.playable[i, j]) area.cells.Add(new Vector2Int(j, i));
        return area;
    }

    // The longest distance across the area in metres (the diagonal of the box round it)
    public float SpanMeters()
    {
        if (cells.Count == 0) return 0f;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (Vector2Int c in cells)
        {
            minX = Math.Min(minX, c.x); maxX = Math.Max(maxX, c.x);
            minY = Math.Min(minY, c.y); maxY = Math.Max(maxY, c.y);
        }
        return Mathf.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY)) * CellMeters;
    }

    public MapPlayArea(MapGrid grid, float cellMeters, bool sprint)
    {
        Rows = grid.Rows;
        Cols = grid.Cols;
        CellMeters = Mathf.Max(0.5f, cellMeters);
        int edgeMargin = Mathf.Max(1, Mathf.RoundToInt((sprint ? EdgeMarginSprint : EdgeMarginForest) / CellMeters));

        bool[,] mapped = new bool[Rows, Cols];
        if (ClosedOutside(grid))
        {
            // Imported map: the closed ground that can be reached from the border is outside the map
            bool[,] open = new bool[Rows, Cols];
            for (int i = 0; i < Rows; i++)
                for (int j = 0; j < Cols; j++)
                    open[i, j] = grid.speed[i, j] > 0.01f;
            bool[,] outside = FloodFromBorder(open);
            for (int i = 0; i < Rows; i++)
                for (int j = 0; j < Cols; j++)
                    mapped[i, j] = !outside[i, j];
        }
        else
        {
            int closeRadius = Mathf.Max(1, Mathf.RoundToInt(CloseMeters / CellMeters));
            bool[,] feature = new bool[Rows, Cols];
            for (int i = 0; i < Rows; i++)
                for (int j = 0; j < Cols; j++)
                    feature[i, j] = Mathf.Abs(grid.speed[i, j] - 1f) > 0.001f;

            // Close: grow the features, fill what they enclose, then shrink back
            int[,] toFeature = Distance(feature);
            bool[,] grown = new bool[Rows, Cols];
            for (int i = 0; i < Rows; i++)
                for (int j = 0; j < Cols; j++)
                    grown[i, j] = toFeature[i, j] <= closeRadius;
            bool[,] outside = FloodFromBorder(grown);
            int[,] toOutside = Distance(outside);
            for (int i = 0; i < Rows; i++)
                for (int j = 0; j < Cols; j++)
                    mapped[i, j] = toOutside[i, j] > closeRadius;
        }
        mapped = Largest(mapped, (i, j) => true);

        // Distance from the drawn map's edge, used to keep controls away from it
        bool[,] notMapped = new bool[Rows, Cols];
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                notMapped[i, j] = !mapped[i, j];
        distanceToOutside = Distance(notMapped);

        bool[,] candidate = new bool[Rows, Cols];
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                candidate[i, j] = distanceToOutside[i, j] > edgeMargin && grid.speed[i, j] > 0.01f;
        playable = Largest(candidate, (i, j) => true);
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                if (playable[i, j]) cells.Add(new Vector2Int(j, i));
    }

    // True when most of the grid's border is closed ground, as in maps imported from OCAD/OOM files
    static bool ClosedOutside(MapGrid grid)
    {
        int closed = 0, total = 0;
        for (int j = 0; j < grid.Cols; j++)
        {
            total += 2;
            if (grid.speed[0, j] <= 0.01f) closed++;
            if (grid.speed[grid.Rows - 1, j] <= 0.01f) closed++;
        }
        for (int i = 0; i < grid.Rows; i++)
        {
            total += 2;
            if (grid.speed[i, 0] <= 0.01f) closed++;
            if (grid.speed[i, grid.Cols - 1] <= 0.01f) closed++;
        }
        return closed * 2 > total;
    }

    // Distance from a cell to the drawn map's edge, in metres
    public float MetersToOutside(Vector2Int cell)
    {
        return distanceToOutside[cell.y, cell.x] * CellMeters;
    }

    public bool IsPlayable(Vector2Int cell)
    {
        return cell.x >= 0 && cell.y >= 0 && cell.x < Cols && cell.y < Rows && playable[cell.y, cell.x];
    }

    // Chessboard distance from every cell to the nearest marked cell (two-pass chamfer)
    int[,] Distance(bool[,] marked)
    {
        const int far = 1 << 20;
        int[,] d = new int[Rows, Cols];
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                d[i, j] = marked[i, j] ? 0 : far;
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
            {
                int v = d[i, j];
                if (i > 0) { v = Math.Min(v, d[i - 1, j] + 1); if (j > 0) v = Math.Min(v, d[i - 1, j - 1] + 1); if (j < Cols - 1) v = Math.Min(v, d[i - 1, j + 1] + 1); }
                if (j > 0) v = Math.Min(v, d[i, j - 1] + 1);
                d[i, j] = v;
            }
        for (int i = Rows - 1; i >= 0; i--)
            for (int j = Cols - 1; j >= 0; j--)
            {
                int v = d[i, j];
                if (i < Rows - 1) { v = Math.Min(v, d[i + 1, j] + 1); if (j > 0) v = Math.Min(v, d[i + 1, j - 1] + 1); if (j < Cols - 1) v = Math.Min(v, d[i + 1, j + 1] + 1); }
                if (j < Cols - 1) v = Math.Min(v, d[i, j + 1] + 1);
                d[i, j] = v;
            }
        return d;
    }

    // Cells not in 'blocked' that can be reached from the grid's border
    bool[,] FloodFromBorder(bool[,] blocked)
    {
        bool[,] seen = new bool[Rows, Cols];
        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                if ((i == 0 || j == 0 || i == Rows - 1 || j == Cols - 1) && !blocked[i, j])
                {
                    seen[i, j] = true;
                    queue.Enqueue(new Vector2Int(j, i));
                }
        while (queue.Count > 0)
        {
            Vector2Int p = queue.Dequeue();
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = p.x + dx, y = p.y + dy;
                    if (x < 0 || y < 0 || x >= Cols || y >= Rows || seen[y, x] || blocked[y, x]) continue;
                    seen[y, x] = true;
                    queue.Enqueue(new Vector2Int(x, y));
                }
        }
        return seen;
    }

    // The biggest 8-connected group of marked cells
    bool[,] Largest(bool[,] marked, Func<int, int, bool> extra)
    {
        int[,] label = new int[Rows, Cols];
        int best = 0, bestSize = 0, next = 0;
        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
            {
                if (!marked[i, j] || label[i, j] != 0) continue;
                next++;
                int size = 0;
                label[i, j] = next;
                queue.Enqueue(new Vector2Int(j, i));
                while (queue.Count > 0)
                {
                    Vector2Int p = queue.Dequeue();
                    size++;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = p.x + dx, y = p.y + dy;
                            if (x < 0 || y < 0 || x >= Cols || y >= Rows || label[y, x] != 0 || !marked[y, x]) continue;
                            label[y, x] = next;
                            queue.Enqueue(new Vector2Int(x, y));
                        }
                }
                if (size > bestSize) { bestSize = size; best = next; }
            }
        bool[,] result = new bool[Rows, Cols];
        for (int i = 0; i < Rows; i++)
            for (int j = 0; j < Cols; j++)
                result[i, j] = best != 0 && label[i, j] == best && extra(i, j);
        return result;
    }
}

// Makes a course on its own from a few choices: long, middle or sprint distance, the length and the number of controls.
// Long distance mixes short legs with a few long ones; middle distance only has short to medium-short legs;
// sprint has short legs and fits the 2 m grid of a sprint map.
// Every course it returns has been checked with the same A* the runners use, so all controls can be reached.
public static class CourseGenerator
{
    public enum Kind { Long, Middle, Sprint }

    public const float MinLengthKm = 1.5f;
    public const float MaxLengthKm = 20f;       // the longest course the game makes; still well under a second
    public const float SprintMinLengthKm = 0.5f;
    public const float SprintMaxLengthKm = 6f;
    public const float MinMetersPerControl = 50f; // at most one control per 50 m
    public const float SprintMinMetersPerControl = 40f;
    // The longest average leg allowed, which sets the fewest controls for a length. They were 500 / 800 / 250 m,
    // which forced e.g. 19 controls on a 9.7 km middle course. Longer legs take a little longer to check for route
    // choices and fit less well in a small drawn area, but the time budget still caps it (tested 2026-11-13).
    public const float MiddleMaxAverageLeg = 1000f;
    public const float LongMaxAverageLeg = 1600f;
    public const float SprintMaxAverageLeg = 500f;
    public const int MinControls = 1;
    const float MinLegMeters = 60f;
    const float SprintMinLegMeters = 40f;
    const float MinControlSpacing = 60f;        // two controls never closer than this
    const float SprintMinControlSpacing = 45f;   // closer controls overlap on the map
    const float MaxDetour = 2.0f;               // a leg's shortest route at most this many times the straight line
    const float SprintMaxDetour = 2.5f;         // houses and fences make sprint routes wind more
    const int Attempts = 60;
    // Laid at most this many times its length, for legs with a choice. With barriers a little is left for the controls
    // that are moved afterwards (SprintBarriers.LongerForChoice)
    const float LongerCourse = 1.3f, LongerWithBarriers = 1.2f;
    const float LongerLeg = 2.2f;               // and one leg

    public class Settings
    {
        public Kind kind = Kind.Middle;
        public float lengthKm = 4f;
        public int controls = 12;
        public int seed;
        public bool barriers;   // sprint: barrier lines that close the obvious straight way on some legs
        public int barrierLevel = 1;   // how many barriers: 1 a few (as before), 2 medium, 3 many, 4 extreme (SprintBarriers)
        public Progress progress;   // read by the AI course panel while the course is laid (another thread)
        // The part of the map the player drew round (map coordinates); null or fewer than 3 corners: the whole map
        public List<CoursePoint> region;
        public bool HasRegion => region != null && region.Count >= 3;
    }

    public class Result
    {
        public CourseData course;
        public string error;
        public float shortestLeg, longestLeg;
        public int routeChoiceLegs = -1;   // sprint: legs with two or more close route choices (-1: not checked)
        public int legCount;
        public int barriers;               // sprint: out-of-bounds barriers placed
    }

    // Sprint: a leg is fun when it has at least two route choices and the second fastest is at most this much
    // slower than the fastest (about 60-40 to 45-55: both are worth thinking about)
    public const float CloseChoice = 1.10f;
    const float GoodShare = 0.6f;               // a sprint course is good enough when this share of its legs is fun

    // What PlacePoints needs to check route choices on sprint legs
    // How far the laying has got, for the loading bar. The generator works against a time budget, so the time it
    // can take at most is known when it starts; it often finishes sooner, when a good enough course is found.
    public class Progress
    {
        long startedTicks;
        long budgetTicks;
        public void Start(double budgetSeconds)
        {
            Interlocked.Exchange(ref budgetTicks, TimeSpan.FromSeconds(budgetSeconds).Ticks);
            Interlocked.Exchange(ref startedTicks, DateTime.UtcNow.Ticks);
        }
        public bool Started => Interlocked.Read(ref startedTicks) > 0;
        public double Elapsed => Started ? new TimeSpan(DateTime.UtcNow.Ticks - Interlocked.Read(ref startedTicks)).TotalSeconds : 0;
        public double Budget => new TimeSpan(Interlocked.Read(ref budgetTicks)).TotalSeconds;
        // The player pressed Cancel: the generator stops at its next check and gives no course
        volatile bool cancelled;
        public void Cancel() => cancelled = true;
        public bool Cancelled => cancelled;
    }

    public const string CancelledText = "Cancelled. No course was made.";
    static bool Cancelled(Settings settings) => settings.progress != null && settings.progress.Cancelled;

    public static float MinLengthFor(Kind kind) => kind == Kind.Sprint ? SprintMinLengthKm : MinLengthKm;
    public static float MaxLengthFor(Kind kind) => kind == Kind.Sprint ? SprintMaxLengthKm : MaxLengthKm;
    public static float MinMetersPerControlFor(Kind kind) => kind == Kind.Sprint ? SprintMinMetersPerControl : MinMetersPerControl;

    public static int MaxControlsFor(float lengthKm) => MaxControlsFor(Kind.Middle, lengthKm);

    public static int MaxControlsFor(Kind kind, float lengthKm)
    {
        return Mathf.Clamp(Mathf.FloorToInt(lengthKm * 1000f / MinMetersPerControlFor(kind)), MinControls, CourseData.MaxControls);
    }

    public static int MinControlsFor(Kind kind, float lengthKm)
    {
        // Sprint legs average at most 250 m, middle distance legs at most 500 m and long distance legs at most 800 m,
        // so a longer course needs more controls
        float maxAverage = kind == Kind.Sprint ? SprintMaxAverageLeg : kind == Kind.Middle ? MiddleMaxAverageLeg : LongMaxAverageLeg;
        int needed = Mathf.CeilToInt(lengthKm * 1000f / maxAverage) - 1;
        return Mathf.Clamp(needed, MinControls, MaxControlsFor(kind, lengthKm));
    }

    public static string KindName(Kind kind) => kind == Kind.Long ? "Long" : kind == Kind.Sprint ? "Sprint" : "Middle";

    // The kinds of course a map can have: forest maps long and middle, sprint maps sprint, maps for both all three
    public static List<Kind> KindsFor(MapDefinition map)
    {
        List<Kind> kinds = new List<Kind>();
        if (map == null || map.IsForest) { kinds.Add(Kind.Long); kinds.Add(Kind.Middle); }
        if (map != null && map.IsSprint) kinds.Add(Kind.Sprint);
        return kinds;
    }

    // Can run off the main thread. The grid must already be loaded (MapGrid.Load uses Resources).
    public static Result Generate(MapDefinition map, MapGrid grid, Settings settings)
    {
        try { return GenerateHere(map, grid, settings); }
        finally { RouteChoiceGenerator.ForgetSpare(); }
    }

    static Result GenerateHere(MapDefinition map, MapGrid grid, Settings settings)
    {
        float length = Mathf.Clamp(settings.lengthKm, MinLengthFor(settings.kind), MaxLengthFor(settings.kind)) * 1000f;
        int controls = Mathf.Clamp(settings.controls, MinControlsFor(settings.kind, settings.lengthKm), MaxControlsFor(settings.kind, settings.lengthKm));
        MapPlayArea area = MapPlayArea.For(map, grid);
        if (area.cells.Count == 0)
        {
            return new Result { error = "This map has no area to lay a course on." };
        }
        string lengthText = (length / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km";
        string tooSmall = "The area you drew is too small for a " + lengthText + " course with " + controls
                          + " controls. Draw a bigger area, or choose a shorter course or fewer controls.";
        if (settings.HasRegion)
        {
            area = area.Within(ToGrid(map, settings.region), settings.kind == Kind.Sprint ? RegionMarginSprint : RegionMarginForest);
            if (area.cells.Count == 0)
            {
                return new Result { error = "The area you drew has no ground a course can use. Draw it over the map, round open ground, paths or forest." };
            }
            // Quick checks before trying: every control needs room of its own, and the legs must fit across the area
            float spacing = settings.kind == Kind.Sprint ? SprintMinControlSpacing : MinControlSpacing;
            float squareMeters = area.cells.Count * area.CellMeters * area.CellMeters;
            float averageLeg = length / (controls + 1);
            if (squareMeters < (controls + 2) * spacing * spacing * 1.2f || area.SpanMeters() < averageLeg * 0.9f)
            {
                return new Result { error = tooSmall };
            }
        }

        System.Random random = new System.Random(settings.seed);
        DateTime started = DateTime.UtcNow;
        // Sprint and forest alike: the same route choices as the route choice game, with its speed and clock (two
        // choices must differ by a number of race seconds, so they matter too). In the forest the generator uses its forest rules
        // (path round or straight through, left or right of a hill or a marsh); no barriers there.
        bool sprintKind = settings.kind == Kind.Sprint;
        var choices = new RouteChoiceGenerator(grid.speed, grid.slopes, map.CellSize, TerrainSpeedModel.RaceSpeedScale(sprintKind), PackRunning.GameSecondsPerSecond, sprintKind) { VariantSlower = VariantSlower };
        Result best = null;
        // Sprint with barriers: every course laid gets barriers on its dull legs, and the course is laid again
        // (keeping the best) while too few legs are fun even with barriers
        bool withBarriers = settings.barriers && settings.kind == Kind.Sprint;
        int level = LevelOf(settings);
        double budget = BarrierBudgets[level] * Mathf.Clamp(controls / 17f, 0.7f, 1.3f);   // (as long for each leg)
        // The most it takes: the course that is kept starts within startShare of the budget and is given all of it
        double startShare = level == 0 ? StartShareOpen : StartShare;
        settings.progress?.Start(budget * (1.0 + startShare) + 4.0);
        for (int attempt = 0; attempt < Attempts && (DateTime.UtcNow - started).TotalSeconds < budget * startShare; attempt++)
        {
            if (Cancelled(settings)) return new Result { error = CancelledText };
            List<float> legs = PlanLegs(settings.kind, length, controls + 1, random);
            // The course is laid one leg at a time (2026-12-21, Anders): each control where its leg has even route choices.
            // Then the controls are moved until every leg has a choice, and the legs are given their barriers
            LegByLeg legByLeg = new LegByLeg(map, grid, settings, budget, area);
            List<CoursePoint> points = PlacePoints(map, area, legs, sprintKind, choices, random, withBarriers, legByLeg);
            if (points == null)
            {
                continue;
            }

            CourseData course = new CourseData
            {
                id = "ai-" + CourseData.NewId(),
                name = "AI " + KindName(settings.kind) + " " + (length / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km",
                author = "AI",
                authorId = "",
                mapId = map.id,
                background = "",
                builtIn = false,
                createdAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                terrain = settings.kind == Kind.Sprint ? CourseData.Sprint : CourseData.Forest,
                start = points[0],
                finish = points[points.Count - 1],
                controls = points.GetRange(1, points.Count - 2)
            };

            // The final word: the same check the course builder uses
            CourseValidator.Result check = CourseValidator.Check(map, grid, course);
            if (!check.ok)
            {
                continue;
            }
            Result result = new Result { course = course, shortestLeg = float.MaxValue, legCount = legs.Count, routeChoiceLegs = legByLeg.EvenLegs };
            List<CoursePoint> all = course.AllPoints();
            for (int i = 1; i < all.Count; i++)
            {
                float leg = Distance(all[i - 1], all[i]);
                result.shortestLeg = Mathf.Min(result.shortestLeg, leg);
                result.longestLeg = Mathf.Max(result.longestLeg, leg);
            }
            // Controls moved until every leg has a choice (all kinds of courses), and the barriers
            result = legByLeg.Finish(result);
            if (Cancelled(settings)) return new Result { error = CancelledText };
            if (best == null || Better(result, best)) best = result;
            // Laid again only while too few legs have a choice and there is time. Without barriers there is nothing else to
            // spend the time on, so then every leg should have one
            if (best.routeChoiceLegs >= (level == 0 ? result.legCount : Mathf.CeilToInt(GoodShare * result.legCount))) return best;
        }
        if (Cancelled(settings)) return new Result { error = CancelledText };
        if (best != null) return best;
        if (settings.HasRegion) return new Result { error = "Could not fit a " + lengthText + " course with " + controls + " controls in the area you drew. Draw a bigger area, or choose a shorter course or fewer controls." };
        return new Result { error = (length / (controls + 1) > (settings.kind == Kind.Sprint ? 300f : 700f))
            ? "Could not make a course with these settings: the legs are too long to fit on this map. Try more controls or a shorter course."
            : "Could not make a course with these settings. Try a shorter course or fewer controls." };
    }

    // Even legs first on every level (Anders 2026-12-20), then the most barriers
    static bool Better(Result a, Result b) =>
        a.routeChoiceLegs > b.routeChoiceLegs || (a.routeChoiceLegs == b.routeChoiceLegs && a.barriers > b.barriers);
    // The most time for a course with 17 controls, by level (no barriers, a few, medium, many, extreme). It is done sooner as soon as
    // there is nothing more to try. 2026-12-23, Anders wants it quicker: a leg search takes a quarter less time, so about
    // two thirds of the time gives as many barriers as before
    static readonly double[] BarrierBudgets = { 20.0, 18.0, 30.0, 45.0, 65.0 };
    const double StartShare = 0.4;               // another course is started only this early in the time
    const double StartShareOpen = 0.8;           // ... without barriers, until every leg has a choice
    // 0: no barriers (a sprint course without them, or a forest course)
    static int LevelOf(Settings settings) =>
        settings.barriers && settings.kind == Kind.Sprint ? Mathf.Clamp(settings.barrierLevel, 1, SprintBarriers.MaxLevel) : 0;
    // Same rule as the route choice game: a variant of a faster choice must be close in time to count
    const float VariantSlower = RouteChoiceGenerator.Variants;

    // A course laid one leg at a time, then its controls moved and barriers added (SprintBarriers), see PlacePoints
    class LegByLeg
    {
        public const int Looked = 8;               // places for a control measured at a time
        public const int LookedMost = 48;          // ... and at most, while none of them has an even choice
        readonly MapDefinition map;
        readonly MapGrid grid;
        readonly Settings settings;
        readonly SprintBarriers planner;
        public int EvenLegs { get; private set; }

        public LegByLeg(MapDefinition map, MapGrid grid, Settings settings, double budget, MapPlayArea area)
        {
            this.map = map;
            this.grid = grid;
            this.settings = settings;
            planner = Planner(map, grid, settings, budget);
            // Where a control may be moved to: as when it was laid, and saved as whole metres in the same cell
            planner.PlaceOk = (number, cell) => area.IsPlayable(cell) && OpenAround(area, cell) && map.ToCell(CellCenter(map, cell)) == cell;
        }

        public void Begin(CoursePoint start, float askedMeters)
        {
            planner.AskedMeters = askedMeters;
            planner.Begin(map.ToCell(start));
        }

        // The place whose leg has the best route choices. onlyEven: -1 when none of them has an even choice
        public int Pick(CoursePoint from, List<CoursePoint> usable, float mostMeters, bool onlyEven)
        {
            var cells = new List<Vector2Int>();
            foreach (CoursePoint p in usable) cells.Add(map.ToCell(p));
            if (Cancelled(settings)) return -1;
            foreach (int i in planner.Order(cells, mostMeters, onlyEven))
            {
                if (!planner.Next(cells[i], out bool even)) continue;
                if (even) EvenLegs++;
                return i;
            }
            return -1;
        }

        public Result Finish(Result result)
        {
            List<SprintBarriers.Barrier> barriers = planner.Finish();
            foreach (string line in planner.Log) Debug.Log("AI course barriers: " + line);
            // (a course that no longer checks out keeps its old controls, and no barriers: they were made for the new ones)
            if (!TakePoints(result, planner.Points)) return result;
            result.routeChoiceLegs = planner.FunAfter;
            return Apply(map, grid, result, barriers, planner.FunAfter);
        }

        // The controls that were moved (SprintBarriers.MoveControls) into the course; false when it is not a good course then
        bool TakePoints(Result result, List<Vector2Int> cells)
        {
            CourseData course = result.course;
            List<CoursePoint> points = course.AllPoints();
            if (cells == null || cells.Count != points.Count) return true;
            bool moved = false;
            for (int i = 0; i < points.Count; i++)
            {
                if (map.ToCell(points[i]) == cells[i]) continue;
                points[i] = CellCenter(map, cells[i]);
                moved = true;
            }
            if (!moved) return true;
            CoursePoint start = course.start, finish = course.finish;
            List<CoursePoint> controls = course.controls;
            course.start = points[0];
            course.finish = points[points.Count - 1];
            course.controls = points.GetRange(1, points.Count - 2);
            CourseValidator.Result check = CourseValidator.Check(map, grid, course);
            if (!check.ok)
            {
                Debug.LogWarning("AI course barriers: the course with moved controls did not check out: " + check.message);
                course.start = start;
                course.finish = finish;
                course.controls = controls;
                return false;
            }
            result.shortestLeg = float.MaxValue;
            result.longestLeg = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                float leg = Distance(points[i - 1], points[i]);
                result.shortestLeg = Mathf.Min(result.shortestLeg, leg);
                result.longestLeg = Mathf.Max(result.longestLeg, leg);
            }
            return true;
        }
    }

    // The planner for a course's barriers, on a copy of the grid with its own route choice search
    static SprintBarriers Planner(MapDefinition map, MapGrid grid, Settings settings, double budget)
    {
        float cs = map.CellSize;
        int rows = grid.Rows, cols = grid.Cols;
        float[,] work = (float[,])grid.speed.Clone();
        RouteChoiceGenerator generator = new RouteChoiceGenerator(work, grid.slopes, cs, TerrainSpeedModel.RaceSpeedScale(settings.kind == Kind.Sprint), PackRunning.GameSecondsPerSecond, settings.kind == Kind.Sprint) { VariantSlower = VariantSlower };
        SprintBarriers planner = new SprintBarriers(work, generator, map.gridSize, CloseChoice, budget, g => ToGrid(map, rows, cols, ToPoint(map, rows, cols, g)), LevelOf(settings));
        planner.Stop = () => Cancelled(settings);
        // Another copy of the grid with its own search, for legs planned at the same time
        planner.SearchOn = copy => new RouteChoiceGenerator(copy, grid.slopes, cs, TerrainSpeedModel.RaceSpeedScale(settings.kind == Kind.Sprint), PackRunning.GameSecondsPerSecond, settings.kind == Kind.Sprint) { VariantSlower = VariantSlower };
        return planner;
    }

    // Grid coordinates (cell j spans j to j + 1) to the map's whole metres and back, as the corners are saved
    static CoursePoint ToPoint(MapDefinition map, int rows, int cols, Vector2 g)
    {
        float cs = map.CellSize;
        CoursePoint p = map.FromWorld(new Vector3(g.x * cs - cols * cs / 2f, g.y * cs - rows * cs / 2f, 0f));
        return new CoursePoint(Math.Round(p.e), Math.Round(p.n));
    }

    static Vector2 ToGrid(MapDefinition map, int rows, int cols, CoursePoint p)
    {
        float cs = map.CellSize;
        Vector3 w = map.ToWorld(p);
        return new Vector2(w.x / cs + cols / 2f, w.y / cs + rows / 2f);
    }

    // The barriers onto the course, as many as the lobby can carry; none when a control could not be reached
    static Result Apply(MapDefinition map, MapGrid grid, Result result, List<SprintBarriers.Barrier> barriers, int funAfter)
    {
        try
        {
            CourseData course = result.course;
            int rows = grid.Rows, cols = grid.Cols;
            course.forbidden = new List<ForbiddenArea>();
            if (barriers.Count == 0) return result;
            foreach (SprintBarriers.Barrier b in barriers)
            {
                ForbiddenArea area = new ForbiddenArea { line = true };
                foreach (Vector2 corner in b.corners) area.corners.Add(ToPoint(map, rows, cols, corner));
                course.forbidden.Add(area);
            }
            int count = barriers.Count;
            while (course.forbidden.Count > 0 && PackedText.Size(course.ToLobbyString()) > CourseData.MaxLobbyChars)
            {
                course.forbidden.RemoveAt(course.forbidden.Count - 1);
                count--;
            }
            CourseValidator.Result check = CourseValidator.Check(map, grid, course);
            if (!check.ok)
            {
                Debug.LogWarning("AI course barriers: the course with barriers did not check out: " + check.message);
                course.forbidden = new List<ForbiddenArea>();
                return result;
            }
            result.barriers = count;
            result.routeChoiceLegs = funAfter;
        }
        catch (Exception e)
        {
            Debug.LogWarning("AI course barriers failed: " + e.Message);
            if (result.course != null) result.course.forbidden = new List<ForbiddenArea>();
        }
        return result;
    }

    // Controls stay this far inside the edge of a drawn area, so their circles are inside it too
    const float RegionMarginForest = 25f;
    const float RegionMarginSprint = 8f;

    // Map coordinates to grid coordinates (cell j spans j to j + 1)
    static List<Vector2> ToGrid(MapDefinition map, List<CoursePoint> points)
    {
        float cs = map.CellSize;
        List<Vector2> grid = new List<Vector2>();
        foreach (CoursePoint p in points)
        {
            Vector3 w = map.ToWorld(p);
            grid.Add(new Vector2(w.x / cs + map.cols / 2f, w.y / cs + map.rows / 2f));
        }
        return grid;
    }

    // Leg lengths that add up to the course length
    static List<float> PlanLegs(Kind kind, float length, int legCount, System.Random random)
    {
        List<float> weights = new List<float>();
        float minLeg = kind == Kind.Sprint ? SprintMinLegMeters : MinLegMeters;
        // Short on average: about equally long, as the shortest ones would be too short for a route choice
        bool shortLegs = kind == Kind.Sprint && length / legCount < 150f;
        if (kind == Kind.Middle || kind == Kind.Sprint)
        {
            for (int i = 0; i < legCount; i++) weights.Add(shortLegs ? Range(random, 0.85f, 1.15f) : Range(random, 0.55f, 1.45f));
        }
        else
        {
            // About a quarter of the legs are long, the rest short; never all long
            int longLegs = Mathf.Clamp(Mathf.RoundToInt(legCount * 0.25f), 1, Mathf.Max(1, legCount - 2));
            for (int i = 0; i < legCount; i++) weights.Add(i < longLegs ? Range(random, 3f, 5f) : Range(random, 0.6f, 1.4f));
            Shuffle(weights, random);
            // Start and finish on short legs, as on a real long-distance course
            MoveShortTo(weights, 0);
            MoveShortTo(weights, legCount - 1);
        }

        // Scale to the length, keeping every leg at least the shortest leg allowed
        List<float> legs = new List<float>(weights);
        for (int round = 0; round < 6; round++)
        {
            float fixedSum = 0f, freeWeight = 0f;
            for (int i = 0; i < legCount; i++)
            {
                if (legs[i] < 0f) fixedSum += minLeg; else freeWeight += weights[i];
            }
            bool changed = false;
            for (int i = 0; i < legCount; i++)
            {
                if (legs[i] < 0f) continue;
                float leg = (length - fixedSum) * weights[i] / freeWeight;
                if (leg < minLeg) { legs[i] = -1f; changed = true; } else legs[i] = leg;
            }
            if (!changed) break;
        }
        for (int i = 0; i < legCount; i++) if (legs[i] < 0f) legs[i] = minLeg;
        return legs;
    }

    static void MoveShortTo(List<float> weights, int index)
    {
        if (weights[index] < 2f) return;
        for (int i = 0; i < weights.Count; i++)
        {
            if (weights[i] < 2f && i != 0 && i != weights.Count - 1)
            {
                (weights[i], weights[index]) = (weights[index], weights[i]);
                return;
            }
        }
    }

    // Walks the legs across the map: each control at the planned distance from the one before, in a direction
    // that stays inside the map, keeps away from earlier controls and, in the second half, turns back towards the start.
    // All distances are in metres, so the same rules work on 10 m forest grids and 2 m sprint grids.
    // Each leg is also checked for route choices (sprint and forest): of the best few places for the control, the first that
    // gives a close route choice is taken (else the best place), so most legs are fun and a few may be plain.
    static List<CoursePoint> PlacePoints(MapDefinition map, MapPlayArea area, List<float> legs, bool sprint,
                                         RouteChoiceGenerator choices, System.Random random, bool barriers, LegByLeg legByLeg)
    {
        float startRoom = sprint ? 40f : 150f;        // the start this far inside the map edge
        float roomWanted = sprint ? 60f : 250f;       // controls further inside than this score no better
        float spacing = sprint ? SprintMinControlSpacing : MinControlSpacing;
        float maxDetour = sprint ? SprintMaxDetour : MaxDetour;
        int blockedRadius = Mathf.Max(1, Mathf.RoundToInt((sprint ? 20f : 50f) / area.CellMeters));
        // Houses are everywhere on a sprint map. With barriers the course goes among the houses rather than in the
        // parks: barriers need narrow passages to close, and an open park has none.
        float blockedWeight = barriers ? -0.3f : sprint ? 0.5f : 1.5f;

        // The course is a journey (2026-12-20, Anders: not always round in a ball near the start): it starts near one
        // end of the area and heads for the other, zigzagging on the way. The ends: the two cells furthest apart
        // (roughly, from a sample).
        float total = 0f;
        foreach (float leg in legs) total += leg;
        CoursePoint endA = CellCenter(map, area.cells[random.Next(area.cells.Count)]), endB = endA;
        for (int sweep = 0; sweep < 2; sweep++)
        {
            CoursePoint from = sweep == 0 ? endA : endB;
            CoursePoint far = from;
            float farthest = -1f;
            for (int k = 0; k < 400; k++)
            {
                CoursePoint q = CellCenter(map, area.cells[random.Next(area.cells.Count)]);
                float d = Distance(from, q);
                if (d > farthest) { farthest = d; far = q; }
            }
            if (sweep == 0) endA = far; else endB = far;
        }
        if (random.Next(2) == 0) { CoursePoint t = endA; endA = endB; endB = t; }
        float axis = Distance(endA, endB);
        // How far along the course gets: about 45 % of the length run, never past the far end
        float journey = Mathf.Min(axis * 0.85f, total * JourneyShare);

        // Start somewhere with room around it (in a small drawn area: with as much room as there is), near one end
        CoursePoint start = default;
        bool found = false;
        for (int tries = 0; tries < 400 && !found; tries++)
        {
            Vector2Int cell = area.cells[random.Next(area.cells.Count)];
            float room = tries < 200 ? startRoom : tries < 300 ? startRoom / 3f : 0f;
            if (area.MetersToOutside(cell) < room || !OpenAround(area, cell)) continue;
            if (tries < 250 && Distance(CellCenter(map, cell), endA) > Mathf.Max(axis * 0.2f, 2f * spacing)) continue;
            start = CellCenter(map, cell);
            found = true;
        }
        if (!found) return null;
        float remaining = 0f;
        foreach (float leg in legs) remaining += leg;
        legByLeg.Begin(start, remaining);

        List<CoursePoint> points = new List<CoursePoint> { start };
        float laid = 0f;                 // the legs so far, straight
        double heading = random.NextDouble() * Math.PI * 2;

        for (int legIndex = 0; legIndex < legs.Count; legIndex++)
        {
            float leg = legs[legIndex];
            remaining -= leg;
            CoursePoint from = points[points.Count - 1];
            // Where on the way from one end to the other the course should be after this leg
            float done = 0f;
            for (int i = 0; i <= legIndex; i++) done += legs[i];
            CoursePoint aim = Lerp(start, endB, journey * done / Mathf.Max(1f, total) / Mathf.Max(1f, Distance(start, endB)));

            List<(double score, CoursePoint point)> options = new List<(double, CoursePoint)>();
            double Score(CoursePoint p, Vector2Int cell, double turn)
            {
                float nearest = float.MaxValue;
                for (int i = 0; i < points.Count; i++) nearest = Mathf.Min(nearest, Distance(points[i], p));
                if (nearest < spacing) return double.NaN;
                double score = random.NextDouble() * 0.6;
                score += Mathf.Min(area.MetersToOutside(cell), roomWanted) / roomWanted;  // room to the map edge
                score += Mathf.Min(nearest / (2f * leg + 1f), 1f);                        // spread out
                score -= Distance(p, aim) / (1.5f * leg + 1f);                            // on the way to the far end
                double turnSize = Math.Abs(turn);
                if (turnSize < 0.2 || turnSize > 2.4) score -= 0.4;                       // no straight runs or dog-legs
                score -= 0.5 * Crossings(points, from, p);                                // legs crossing earlier legs
                score -= blockedWeight * BlockedShare(area, cell, blockedRadius);         // built-up areas full of plots and houses
                return score;
            }
            // First the places where two ways from this control meet: a control there has two even route choices
            // (2026-12-20, Anders: find them, do not hope to hit them)
            {
                List<Vector2Int> spots = choices.EvenSpots(map.ToCell(from), leg * 0.7f, leg * 1.3f, sprint ? SprintSpotApart : ForestSpotApart, 30);
                foreach (Vector2Int spot in spots)
                {
                    if (!area.IsPlayable(spot) || !OpenAround(area, spot)) continue;
                    CoursePoint p = CellCenter(map, spot);
                    double turn = Math.Atan2(p.n - from.n, p.e - from.e) - heading;
                    while (turn > Math.PI) turn -= 2 * Math.PI;
                    while (turn < -Math.PI) turn += 2 * Math.PI;
                    double score = Score(p, spot, turn);
                    if (double.IsNaN(score)) continue;
                    options.Add((score + SpotBonus, p));
                }
            }
            // 40 directions at the planned length; when none of them fits (a small drawn area, or a map with little
            // open ground) up to 160 more, with the leg up to a quarter shorter or longer
            int spotOptions = options.Count;
            for (int k = 0; k < 200 && (k < 40 || options.Count == spotOptions); k++)
            {
                double turn = (random.NextDouble() * 2 - 1) * Math.PI * 0.85; // not straight back
                double angle = heading + turn;
                double reach = k < 40 ? leg : leg * Range(random, 0.75f, 1.25f);
                CoursePoint p = new CoursePoint(from.e + Math.Cos(angle) * reach, from.n + Math.Sin(angle) * reach);
                Vector2Int cell = map.ToCell(p);
                // Never right at the edge of a building, plot or fence: the runner must be able to stand there and
                // the line drawn from it must start on open ground
                if (!area.IsPlayable(cell) || !OpenAround(area, cell)) continue;
                double score = Score(p, cell, turn);
                if (double.IsNaN(score)) continue;
                options.Add((score, p));
            }
            if (options.Count == 0) return null;
            options.Sort((a, b) => b.score.CompareTo(a.score));

            // The best options. The search for their route choices also tells which have no way there, or only a big detour
            // (round a lake): before, one more search over the whole map did that, and took half of the laying (2026-12-22)
            // A few at a time until one of them has an even choice (2026-12-23, Anders: a choice on every leg; on short legs
            // often only one place in ten has it). None: the best of the first ones
            float mostMeters = leg * maxDetour + 2f * map.gridSize;
            List<CoursePoint> usable = new List<CoursePoint>();
            int pick = -1;
            for (int first = 0; first < Math.Min(LegByLeg.LookedMost, options.Count) && pick < 0; first += LegByLeg.Looked)
            {
                usable.Clear();
                for (int k = first; k < Math.Min(first + LegByLeg.Looked, options.Count); k++)
                    usable.Add(new CoursePoint(Math.Round(options[k].point.e), Math.Round(options[k].point.n))); // whole metres, like saved courses
                pick = legByLeg.Pick(from, usable, mostMeters, true);
            }
            // Still none: a longer leg. Two ways round something need room, and on a short course the legs often have none; the
            // course may get LongerCourse times as long for it
            float room = (barriers ? LongerWithBarriers : LongerCourse) * total - laid - remaining;
            if (pick < 0 && room > 0.15f * leg)
            {
                List<(double score, CoursePoint point)> longer = new List<(double, CoursePoint)>();
                foreach (Vector2Int spot in choices.EvenSpots(map.ToCell(from), leg * 1.1f, Mathf.Min(leg * LongerLeg, room), sprint ? SprintSpotApart : ForestSpotApart, 60))
                {
                    if (!area.IsPlayable(spot) || !OpenAround(area, spot)) continue;
                    CoursePoint p = CellCenter(map, spot);
                    double turn = Math.Atan2(p.n - from.n, p.e - from.e) - heading;
                    while (turn > Math.PI) turn -= 2 * Math.PI;
                    while (turn < -Math.PI) turn += 2 * Math.PI;
                    double score = Score(p, spot, turn);
                    if (!double.IsNaN(score)) longer.Add((score - Distance(from, p) / leg, p));
                }
                longer.Sort((a, b) => b.score.CompareTo(a.score));
                for (int first = 0; first < Math.Min(LegByLeg.LookedMost, longer.Count) && pick < 0; first += LegByLeg.Looked)
                {
                    usable.Clear();
                    for (int k = first; k < Math.Min(first + LegByLeg.Looked, longer.Count); k++)
                        usable.Add(new CoursePoint(Math.Round(longer[k].point.e), Math.Round(longer[k].point.n)));
                    pick = legByLeg.Pick(from, usable, mostMeters * LongerLeg, true);
                }
            }
            for (int first = 0; first < Math.Min(3 * LegByLeg.Looked, options.Count) && pick < 0; first += LegByLeg.Looked)
            {
                usable.Clear();
                for (int k = first; k < Math.Min(first + LegByLeg.Looked, options.Count); k++)
                    usable.Add(new CoursePoint(Math.Round(options[k].point.e), Math.Round(options[k].point.n)));
                pick = legByLeg.Pick(from, usable, mostMeters, false);
            }
            if (pick < 0) return null;
            CoursePoint chosen = usable[pick];
            heading = Math.Atan2(chosen.n - from.n, chosen.e - from.e);
            laid += Distance(from, chosen);
            points.Add(chosen);
        }
        return points;
    }

    // Every cell within about 3 m (at least the 8 cells round it) can be run on, so a control is never put on a
    // thin strip of open ground beside a house, a plot or a fence
    static bool OpenAround(MapPlayArea area, Vector2Int cell)
    {
        int r = Mathf.Max(1, Mathf.RoundToInt(3f / area.CellMeters));
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                if (!area.IsPlayable(new Vector2Int(cell.x + dx, cell.y + dy))) return false;
        return true;
    }

    // How many earlier legs the new leg from 'from' to 'to' crosses
    static int Crossings(List<CoursePoint> points, CoursePoint from, CoursePoint to)
    {
        int count = 0;
        for (int i = 1; i < points.Count - 1; i++)
        {
            if (SegmentsCross(points[i - 1], points[i], from, to)) count++;
        }
        return count;
    }

    static bool SegmentsCross(CoursePoint a, CoursePoint b, CoursePoint c, CoursePoint d)
    {
        double d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    static double Cross(CoursePoint a, CoursePoint b, CoursePoint p)
    {
        return (b.e - a.e) * (p.n - a.n) - (b.n - a.n) * (p.e - a.e);
    }

    // Share of the cells within a radius (50 m in forest, 20 m on sprint) that can not be walked on.
    // High in villages (plots, houses, fences).
    static float BlockedShare(MapPlayArea area, Vector2Int cell, int radius)
    {
        int blocked = 0, total = 0;
        int step = Mathf.Max(1, radius / 5);   // about 11 x 11 samples whatever the cell size
        for (int dy = -radius; dy <= radius; dy += step)
            for (int dx = -radius; dx <= radius; dx += step)
            {
                int x = cell.x + dx, y = cell.y + dy;
                if (x < 0 || y < 0 || x >= area.Cols || y >= area.Rows) continue;
                total++;
                if (!area.playable[y, x]) blocked++;
            }
        return total == 0 ? 1f : (float)blocked / total;
    }

    static CoursePoint CellCenter(MapDefinition map, Vector2Int cell)
    {
        float cs = map.CellSize;
        Vector3 world = new Vector3(cell.x * cs + cs / 2f - map.cols * cs / 2f, cell.y * cs + cs / 2f - map.rows * cs / 2f, 0f);
        CoursePoint p = map.FromWorld(world);
        return new CoursePoint(Math.Round(p.e), Math.Round(p.n));
    }

    // The course's journey: it gets this share of its length away from the start (2026-12-20)
    const float JourneyShare = 0.45f;
    // A place where two ways meet scores this much better than one found by chance, and the ways must run this far apart
    const double SpotBonus = 1.5;
    const float SprintSpotApart = 30f, ForestSpotApart = 70f;

    static CoursePoint Lerp(CoursePoint a, CoursePoint b, float t)
    {
        t = Mathf.Clamp01(t);
        return new CoursePoint(a.e + (b.e - a.e) * t, a.n + (b.n - a.n) * t);
    }

    static float Distance(CoursePoint a, CoursePoint b)
    {
        double de = a.e - b.e, dn = a.n - b.n;
        return (float)Math.Sqrt(de * de + dn * dn);
    }

    static float Range(System.Random random, float min, float max)
    {
        return min + (float)random.NextDouble() * (max - min);
    }

    static void Shuffle<T>(List<T> list, System.Random random)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
