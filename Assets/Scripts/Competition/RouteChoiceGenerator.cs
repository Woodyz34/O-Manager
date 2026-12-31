using System.Collections.Generic;
using UnityEngine;

// One route choice on a leg: the cells of the route and what it costs the speed-100 runner
public class RouteChoice
{
    public List<Vector2Int> cells;  // the grid cells A* found (used to tell routes apart)
    public List<Vector2> points;    // the smooth line shown and timed, in grid coordinates
    public float sharpestTurn;      // degrees; a runner never turns right round on a real route choice
    public float seconds;   // race time (game seconds) for the speed-100 runner
    public float meters;    // length of the route
    public int colour;      // index into RouteChoiceGame.Colours
    public float side;      // average distance left (-) or right (+) of the straight line, in cells
    public bool crossesBlocked; // route analysis: the line goes over ground nobody can run on (a building, a fence ...)
}

// The route choices of one leg (index 1 = start to control 1), in the order they are shown: from left to right
// as seen from the control you leave
public class RouteChoiceLeg
{
    public int leg;
    public List<RouteChoice> choices = new List<RouteChoice>();
    public string skipped;  // why this leg has no question, or null

    public int Fastest
    {
        get
        {
            int best = 0;
            for (int i = 1; i < choices.Count; i++) if (choices[i].seconds < choices[best].seconds) best = i;
            return best;
        }
    }
}

// Finds 2 to 4 clearly different routes on a leg for the route choice game. Plain C# with no Unity objects, so it
// runs on a background thread.
//
// How: first the fastest route. Then parts of it are closed off in turn (a fifth of it at a time, along the whole leg)
// and the fastest way round is searched again; that finds the other side of a block, the next street, the path through
// the park. The same is done with the first choices found. Besides that, the fastest time from the start to every
// point of the map round the leg, and from every point to the goal, is worked out once (Dijkstra both ways). The fastest route through any point is then known at once. Points are
// taken cheapest first, skipping points close to a route already taken, so every route found runs somewhere new:
// left, right, straight on, along a road or across the open. Each is the real fastest way through its point,
// on roads and paths before and after. All routes are timed with the speed-100 runner, including slope and the speed lost
// in turns (as AgentMovement runs). Routes that mostly run in the same place, or take nearly the same time as one
// already picked, are left out, so the choices are spread out and worth thinking about.
public class RouteChoiceGenerator
{
    const int MaxCandidates = 20;          // different routes timed per leg before picking
    const int MaxTries = 600;              // points tried per leg
    const float MinGapSeconds = 2f;        // two choices must differ at least this much (race seconds)...
    const float MinGapShare = 0.02f;       // ...and at least this share of the fastest time
    // Choices slower than this x the fastest are too easy to rule out. In the forest a slow choice is usually a
    // long way round that nobody would take, so there the cap is tighter (two good choices are enough)
    const float MaxSlowerSprint = 1.2f;
    const float MaxSlowerForest = 1.12f;
    // Forest: how much slower a choice may be than a faster one depends on how far apart they run. Only a small
    // bubble off the other way (never further apart than BubbleShare of the leg) must be nearly as fast, since it is
    // easy to see which is best; a choice that goes clearly its own way (WideShare) may be slower.
    const float BubbleShare = 0.12f, WideShare = 0.25f;
    const float BubbleSlower = 1.03f, MiddleSlower = 1.07f, WideSlower = 1.12f;
    // A way round on the other side (left when all choices go right, or the other way round) may be this much slower
    // again: a left-or-right question is the best kind to practise, even when one side is clearly worse
    const float OtherSideSlower = 1.1f;
    const float ViaReach = 0.95f;          // a route may go its own way anywhere from 5 % to 95 % along the leg
    const float MaxTurn = 135f;            // routes with a sharper turn than this (out and back) are left out
    // Two routes may share most of the leg (everyone runs the same street at first), but somewhere they must part
    // properly: a stretch at least DivergeShare of the leg long where they are at least SpreadShare of the leg apart
    const float DivergeShare = 0.15f;
    const float SpreadShare = 0.10f;
    const float MinDivergeMeters = 50f;
    const float MinSpreadMeters = 35f;
    const float MinSameMeters = 8f;        // closer than this to another route counts as running in the same place
    const float LocalShare = 0.15f;        // round its point, a route must be the fastest way over this share of the leg's time
    const float LocalSlack = 1.05f;        // (5 % slower still counts as the fastest way)
    const float TurnAcceleration = 2f;     // as AgentMovement.TurnAcceleration (world units per second²)
    const float TurnWindowMeters = 20f;    // as AgentMovement.TurnWindowMeters

    static readonly int[] DirX = { 0, 1, 1, 1, 0, -1, -1, -1 };
    static readonly int[] DirY = { 1, 1, 0, -1, -1, -1, 0, 1 };
    static readonly string[] DirNames = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    readonly float[,] speed;
    readonly float[][,] slopes = new float[8][,];
    readonly Vector2Int slopeAt;       // where this window starts in the slopes
    float leastCost = 1f;              // the lowest cost of one cell step in the window, for the A* estimate (0: not yet known)

    // The fastest ground and the best slope in the window: the estimate in Path must never be more than the real cost,
    // or A* can open the same cells again and again (sprint ground goes up to 1.5)
    float LeastCost()
    {
        float fastest = 0.05f;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (speed[y, x] <= 0.01f) continue;
                float best = 0f;
                for (int d = 0; d < 8; d++) best = Mathf.Max(best, slopes[d] != null ? slopes[d][y + slopeAt.y, x + slopeAt.x] : 1f);
                fastest = Mathf.Max(fastest, speed[y, x] * best);
            }
        }
        return 1f / fastest;
    }
    readonly float cellSize;     // world units
    readonly float cellMeters;
    readonly float baseSpeed;    // world units per real second for the speed-100 runner
    readonly float gameSecondsPerSecond;
    readonly int width, height;
    readonly float MaxSlower;
    readonly bool forest;
    // How fast ground nobody can run on counts when a line goes over it anyway (only drawn lines in route analysis do)
    public float BlockedSpeed { get; set; } = 0.05f;
    // Every user of the generator (route choice game, AI course, route analysis) uses the same rules: Variants.
    // When above 0: a choice that runs along a faster choice for a good part of the way (VariantShare) is only a
    // variant of it (both go the same side), so it may be at most this much slower than that one to be shown at all.
    // A choice that meets a faster one in the middle of the leg (and leaves it again) is not shown either: the
    // runner can change between the two there, so it is no way of its own. Choices that really go different ways
    // keep the wide MaxSlower limit. The route choice game and the AI course both use Variants.
    public const float Variants = 1.10f;
    // Tunnels and bridges (TwoLevels, 2026-11-25): the searches know which level a runner is on, as AStarPathfinder
    // does. Into a tunnel only at its ends, straight through it, and never down into it from the road above (or up
    // out of it). Before, the route choice game ignored the levels and its routes turned out of a tunnel sideways.
    // A search state is a cell (level 0) or cell + cellCount (level 1, on the way); null when the window has none.
    TwoLevels levels;
    Vector2Int levelOffset;     // where the window starts in the whole grid
    bool[] wayCell;             // the window's cells that belong to a tunnel or a bridge
    int[] viaState;             // Trees: the level each cell is best passed on (its search state), or null
    // The walls as lines (GridSteps, maps imported since 2026-12-02): a step that crosses one is not taken
    GridSteps steps;
    Vector2Int stepOffset;      // where the window starts in the whole grid
    // The same walls as they are drawn (sprint maps): the shown lines keep beside them. Null: only the steps are known
    WallLines walls;

    bool WallBetween(int cx, int cy, int nx, int ny) =>
        steps != null && steps.Blocked(cx + stepOffset.x, cy + stepOffset.y, nx - cx, ny - cy);

    public float VariantSlower { get; set; } = Variants;
    const float VariantShare = 0.3f;
    const float MostShared = 0.75f;

    // Forest maps (2026-12-20, Anders: routes cut corners off the paths and through the corner of a green area): every
    // route found on the 10 m grid is searched again in 2 m cells within a corridor round it, on the ground and the
    // exact path lines of the map's world layer (FineGround), and shown and timed that way. Null: 10 m only.
    public FineGround Fine { get; set; }
    Vector2Int gridOffset;      // where this window starts in the whole grid

    public RouteChoiceGenerator(float[,] speedGrid, Dictionary<string, float[,]> slopeFactors, float cellSize,
                                float baseSpeed, float gameSecondsPerSecond, bool sprint)
    {
        MaxSlower = sprint ? MaxSlowerSprint : MaxSlowerForest;
        forest = !sprint;
        speed = speedGrid;
        height = speedGrid.GetLength(0);
        width = speedGrid.GetLength(1);
        if (slopeFactors != null)
        {
            for (int d = 0; d < 8; d++) slopeFactors.TryGetValue(DirNames[d], out slopes[d]);
        }
        this.cellSize = cellSize;
        cellMeters = cellSize / MapDefinition.WorldUnitsPerMeter;
        this.baseSpeed = baseSpeed;
        this.gameSecondsPerSecond = gameSecondsPerSecond;
        TwoLevels twoLevels = TwoLevels.For(height, width);
        levels = twoLevels != null && twoLevels.Any ? twoLevels : null;
        steps = GridSteps.For(height, width);
        walls = steps != null ? WallLines.For(height, width) : null;
    }

    // A copy of a part of the grid
    RouteChoiceGenerator(RouteChoiceGenerator full, int x0, int y0, int w, int h)
    {
        width = w;
        height = h;
        speed = Cut(full.speed, x0, y0, w, h);
        steps = full.steps;
        walls = full.walls;
        stepOffset = full.stepOffset + new Vector2Int(x0, y0);
        Fine = full.Fine;
        gridOffset = full.gridOffset + new Vector2Int(x0, y0);
        // (the slopes never change, so they are not copied: the window reads them in the whole grid)
        for (int d = 0; d < 8; d++) slopes[d] = full.slopes[d];
        slopeAt = full.slopeAt + new Vector2Int(x0, y0);
        leastCost = 0f;   // worked out when a search asks for it (LeastCost)
        if (full.levels != null)
        {
            levelOffset = full.levelOffset + new Vector2Int(x0, y0);
            wayCell = new bool[w * h];
            bool any = false;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (full.levels.IsWay(x + levelOffset.x, y + levelOffset.y)) { wayCell[y * w + x] = true; any = true; }
            if (any) levels = full.levels;
            else wayCell = null;
        }
        int states = levels != null ? 2 * w * h : w * h;
        gScore = Rent(spareFloats, states);
        cameFrom = Rent(spareInts, states);
        closed = Rent(spareInts, states);
        System.Array.Clear(closed, 0, states);
        cellSize = full.cellSize;
        cellMeters = full.cellMeters;
        baseSpeed = full.baseSpeed;
        gameSecondsPerSecond = full.gameSecondsPerSecond;
        MaxSlower = full.MaxSlower;
        forest = full.forest;
        BlockedSpeed = full.BlockedSpeed;
        VariantSlower = full.VariantSlower;
    }

    // The 2 m search of one route (Refine): the cells of a corridor round it, with no levels or wall steps of its own
    // (the walls are closed cells there)
    RouteChoiceGenerator(RouteChoiceGenerator coarse, float[,] fineSpeed, float[][,] fineSlopes, float ratio)
    {
        speed = fineSpeed;
        height = fineSpeed.GetLength(0);
        width = fineSpeed.GetLength(1);
        for (int d = 0; d < 8; d++) slopes[d] = fineSlopes[d];
        leastCost = 0f;   // worked out when a search asks for it (LeastCost)
        gScore = Rent(spareFloats, width * height);
        cameFrom = Rent(spareInts, width * height);
        closed = Rent(spareInts, width * height);
        System.Array.Clear(closed, 0, width * height);
        cellSize = coarse.cellSize * ratio;
        cellMeters = coarse.cellMeters * ratio;
        baseSpeed = coarse.baseSpeed;
        gameSecondsPerSecond = coarse.gameSecondsPerSecond;
        MaxSlower = coarse.MaxSlower;
        forest = coarse.forest;
        BlockedSpeed = coarse.BlockedSpeed;
        VariantSlower = coarse.VariantSlower;
        straightSlack = FineStraightSlack;
    }

    const float FineReachCells = 1.5f;  // the corridor reaches this many 10 m cells to each side of the route (at least 15 m)
    const float FineWorst = 1.3f;       // a 2 m route this much slower than the 10 m one found no way through: keep 10 m

    // The 2 m generator of this whole window (Fine), or null: no fine ground, or a tunnel or bridge in the window (the
    // 2 m cells know no levels)
    RouteChoiceGenerator FineWindow(out FineGround.Patch patch)
    {
        patch = null;
        FineGround fine = Fine;
        if (fine == null || cellMeters < 4f) return null;
        if (wayCell != null) return null;
        float cm = cellMeters, fc = fine.cell;
        double e0 = fine.gridE + gridOffset.x * (double)cm, n0 = fine.gridN + gridOffset.y * (double)cm;
        patch = fine.Cut(e0, n0, e0 + width * (double)cm - 0.01, n0 + height * (double)cm - 0.01, (e, n) =>
        {
            int x = (int)System.Math.Floor((e - fine.gridE) / cm) - gridOffset.x, y = (int)System.Math.Floor((n - fine.gridN) / cm) - gridOffset.y;
            if (x < 0 || y < 0 || x >= width || y >= height) return -1f;
            return speed[y, x];
        });
        if (patch == null) return null;
        int w = patch.cols, h = patch.rows;
        float[][,] fineSlopes = FineSlopes(fine, patch.c0, patch.r0, w, h);
        return new RouteChoiceGenerator(this, patch.speed, fineSlopes, fc / cm);
    }

    // Uphill and downhill of each 2 m cell of a patch: blended from the four nearest 10 m cells (bilinear). Taken
    // straight from the 10 m cell the 2 m cell lies in, the slope changed in steps at the 10 m cells' edges, and the
    // 2 m routes ran along those edges in right-angled zigzags (Anders 2026-12-20: "väldigt zigzag på slutet")
    float[][,] FineSlopes(FineGround fine, int c0, int r0, int w, int h)
    {
        float[][,] fineSlopes = new float[8][,];
        float cm = cellMeters, fc = fine.cell;
        int[] x0 = new int[w];
        float[] tx = new float[w];
        for (int x = 0; x < w; x++)
        {
            double e = fine.layer.minE + (c0 + x + 0.5) * fc;
            float gx = (float)((e - fine.gridE) / cm) - 0.5f - gridOffset.x;
            int fx = Mathf.FloorToInt(gx);
            tx[x] = gx - fx;
            x0[x] = fx;
        }
        // The five 2 m rows between two rows of 10 m cells blend the same two rows: each of those is spread out over the
        // 2 m columns once (2026-12-30)
        float[] lo = new float[w], hi = new float[w], row = new float[w];
        for (int d = 0; d < 8; d++)
        {
            if (slopes[d] == null) continue;
            float[,] s = slopes[d];
            float[,] f = new float[h, w];
            int loIs = -1, hiIs = -1;
            for (int y = 0; y < h; y++)
            {
                double n = fine.layer.minN + (r0 + y + 0.5) * fc;
                float gy = (float)((n - fine.gridN) / cm) - 0.5f - gridOffset.y;
                int fy = Mathf.FloorToInt(gy);
                float ty = gy - fy;
                int ya = Mathf.Clamp(fy, 0, height - 1) + slopeAt.y, yb = Mathf.Clamp(fy + 1, 0, height - 1) + slopeAt.y;
                if (ya != loIs) { Spread(s, ya, lo); loIs = ya; }
                if (yb != hiIs) { Spread(s, yb, hi); hiIs = yb; }
                for (int x = 0; x < row.Length; x++) row[x] = lo[x] + (hi[x] - lo[x]) * ty;
                System.Buffer.BlockCopy(row, 0, f, y * w * sizeof(float), w * sizeof(float));
            }
            fineSlopes[d] = f;
        }

        void Spread(float[,] s, int y, float[] into)
        {
            for (int x = 0; x < into.Length; x++)
            {
                int xa = Mathf.Clamp(x0[x], 0, width - 1) + slopeAt.x, xb = Mathf.Clamp(x0[x] + 1, 0, width - 1) + slopeAt.x;
                into[x] = s[y, xa] + (s[y, xb] - s[y, xa]) * tx[x];
            }
        }
        return fineSlopes;
    }

    // A point of the 2 m patch in this window's grid coordinates, and the other way
    Vector2 FromFine(FineGround.Patch p, Vector2 q)
    {
        FineGround fine = Fine;
        double e = fine.layer.minE + (p.c0 + q.x + 0.5) * fine.cell, n = fine.layer.minN + (p.r0 + q.y + 0.5) * fine.cell;
        return new Vector2((float)((e - fine.gridE) / cellMeters - 0.5 - gridOffset.x), (float)((n - fine.gridN) / cellMeters - 0.5 - gridOffset.y));
    }

    // A line in this window's coordinates with the parts along a road or path on the map's own line of it (FineGround.OnWays)
    List<Vector2> OnWays(List<Vector2> line)
    {
        if (Fine == null || line == null || line.Count < 2) return line;
        var whole = new List<Vector2>(line.Count);
        foreach (Vector2 q in line) whole.Add(q + (Vector2)gridOffset);
        List<Vector2> moved = Fine.OnWays(whole, null, out _);
        if (moved == whole) return line;
        for (int i = 0; i < moved.Count; i++) moved[i] -= (Vector2)gridOffset;
        return moved;
    }

    Vector2 ToFine(FineGround.Patch p, Vector2 q)
    {
        FineGround fine = Fine;
        double e = fine.gridE + (q.x + gridOffset.x + 0.5) * cellMeters, n = fine.gridN + (q.y + gridOffset.y + 0.5) * cellMeters;
        return new Vector2((float)((e - fine.layer.minE) / fine.cell - 0.5 - p.c0), (float)((n - fine.layer.minN) / fine.cell - 0.5 - p.r0));
    }

    // The nearest open 2 m cell to a point (within 8 cells), or (-1, -1)
    static Vector2Int OpenNear(float[,] grid, Vector2 q)
    {
        int h = grid.GetLength(0), w = grid.GetLength(1);
        int qx = Mathf.Clamp(Mathf.RoundToInt(q.x), 0, w - 1), qy = Mathf.Clamp(Mathf.RoundToInt(q.y), 0, h - 1);
        Vector2Int best = new Vector2Int(-1, -1);
        float bestD = float.MaxValue;
        for (int r = 0; r <= 8 && best.x < 0; r++)
            for (int y = qy - r; y <= qy + r; y++)
                for (int x = qx - r; x <= qx + r; x++)
                {
                    if (x < 0 || y < 0 || x >= w || y >= h || grid[y, x] <= 0.01f) continue;
                    float d = (x - q.x) * (x - q.x) + (y - q.y) * (y - q.y);
                    if (d < bestD) { bestD = d; best = new Vector2Int(x, y); }
                }
        return best;
    }

    // The route choices of a leg found in 2 m cells over the whole window, in this window's grid coordinates; null when
    // there is no fine ground here (then the 10 m search is used)
    // fromAt, toAt: where the controls really are (this window's grid coordinates), which the 2 m search starts and
    // ends at; a 10 m cell's middle can be 7 m from the control, and the routes then ended with a hook
    RouteChoiceLeg MakeFine(int leg, Vector2 fromAt, Vector2 toAt, int seed, float straightMeters)
    {
        RouteChoiceGenerator fine = FineWindow(out FineGround.Patch p);
        if (fine == null) return null;
        Vector2Int a = OpenNear(p.speed, ToFine(p, fromAt)), b = OpenNear(p.speed, ToFine(p, toAt));
        if (a.x < 0 || b.x < 0) return null;
        RouteChoiceLeg result = fine.MakeHere(leg, a, b, seed, straightMeters);
        fine.GiveBack();
        foreach (RouteChoice choice in result.choices)
        {
            for (int i = 0; i < choice.points.Count; i++) choice.points[i] = FromFine(p, choice.points[i]);
            choice.points = OnWays(choice.points);
            // The 10 m cells the route goes through (the 2 m search's own cells mean nothing outside it)
            var cells = new List<Vector2Int>();
            foreach (Vector2Int c in choice.cells)
            {
                Vector2 q = FromFine(p, c);
                var cell = new Vector2Int(Mathf.RoundToInt(q.x), Mathf.RoundToInt(q.y));
                if (cells.Count == 0 || cells[cells.Count - 1] != cell) cells.Add(cell);
            }
            choice.cells = cells;
            choice.side = choice.side * fine.cellMeters / cellMeters;
        }
        return result;
    }

    // The route searched again in 2 m cells (Fine) within a corridor round its smooth 10 m line: points in this
    // window's grid coordinates, timed. False when there is no fine ground or no way through the corridor.
    bool Refine(List<Vector2Int> cells, List<Vector2> line, out List<Vector2> points, out float seconds, out float meters, out float sharpest)
        => Refine(cells, line, null, out points, out seconds, out meters, out sharpest, out _);

    // allowed: the corridor as this window's 10 m cells (a drawn route's corridor), instead of the distance from the line.
    // groundSpeeds: for each piece of the smooth line, the ground's speed along it (slope left out), as the grid's speeds
    bool Refine(List<Vector2Int> cells, List<Vector2> line, bool[] allowed, out List<Vector2> points, out float seconds, out float meters,
                out float sharpest, out List<float> groundSpeeds)
    {
        groundSpeeds = null;
        points = null;
        seconds = meters = sharpest = 0f;
        FineGround fine = Fine;
        if (fine == null || line == null || line.Count < 2 || cells == null || cells.Count < 2) return false;
        // Through a tunnel or over a bridge the levels count: those routes stay on the 10 m grid
        if (levels != null && wayCell != null)
            foreach (Vector2Int c in cells)
                if (c.x >= 0 && c.y >= 0 && c.x < width && c.y < height && wayCell[c.y * width + c.x]) return false;
        float cm = cellMeters, fc = fine.cell;
        float reach = Mathf.Max(15f, FineReachCells * cm);
        double E(float x) => fine.gridE + (x + gridOffset.x + 0.5) * cm;
        double N(float y) => fine.gridN + (y + gridOffset.y + 0.5) * cm;
        double e0 = double.MaxValue, n0 = double.MaxValue, e1 = double.MinValue, n1 = double.MinValue;
        foreach (Vector2 q in line)
        {
            e0 = System.Math.Min(e0, E(q.x)); e1 = System.Math.Max(e1, E(q.x));
            n0 = System.Math.Min(n0, N(q.y)); n1 = System.Math.Max(n1, N(q.y));
        }
        double pad = reach + 2 * fc;
        FineGround.Patch p = fine.Cut(e0 - pad, n0 - pad, e1 + pad, n1 + pad, (e, n) =>
        {
            int x = (int)System.Math.Floor((e - fine.gridE) / cm) - gridOffset.x, y = (int)System.Math.Floor((n - fine.gridN) / cm) - gridOffset.y;
            if (x < 0 || y < 0 || x >= width || y >= height) return -1f;
            return speed[y, x];
        });
        if (p == null) return false;
        int w = p.cols, h = p.rows;
        // Fine cell coordinates of a point of the line (cell middles on whole numbers)
        Vector2 F(Vector2 q) => new Vector2((float)((E(q.x) - fine.layer.minE) / fc - 0.5 - p.c0), (float)((N(q.y) - fine.layer.minN) / fc - 0.5 - p.r0));

        // Only the corridor is open
        bool[] inside = new bool[w * h];
        float rc = reach / fc, rc2 = rc * rc;
        if (allowed != null)
        {
            for (int y = 0; y < h; y++)
            {
                double n = fine.layer.minN + (p.r0 + y + 0.5) * fc;
                int cy = (int)System.Math.Floor((n - fine.gridN) / cm) - gridOffset.y;
                for (int x = 0; x < w; x++)
                {
                    double e = fine.layer.minE + (p.c0 + x + 0.5) * fc;
                    int cx = (int)System.Math.Floor((e - fine.gridE) / cm) - gridOffset.x;
                    inside[y * w + x] = cx >= 0 && cy >= 0 && cx < width && cy < height && allowed[cy * width + cx];
                }
            }
        }
        for (int i = 0; i < line.Count - 1 && allowed == null; i++)
        {
            Vector2 a = F(line[i]), b = F(line[i + 1]), ab = b - a;
            float len2 = ab.sqrMagnitude;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - rc)), x1 = Mathf.Min(w - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + rc));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - rc)), y1 = Mathf.Min(h - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + rc));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (inside[y * w + x]) continue;
                    float t = len2 > 1e-6f ? Mathf.Clamp01(((x - a.x) * ab.x + (y - a.y) * ab.y) / len2) : 0f;
                    float qx = a.x + ab.x * t - x, qy = a.y + ab.y * t - y;
                    if (qx * qx + qy * qy <= rc2) inside[y * w + x] = true;
                }
        }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (!inside[y * w + x]) p.speed[y, x] = 0f;

        // Uphill and downhill, from the 10 m cells round the 2 m cell
        float[][,] fineSlopes = FineSlopes(fine, p.c0, p.r0, w, h);

        Vector2Int Open(Vector2 q)
        {
            int qx = Mathf.Clamp(Mathf.RoundToInt(q.x), 0, w - 1), qy = Mathf.Clamp(Mathf.RoundToInt(q.y), 0, h - 1);
            Vector2Int best = new Vector2Int(-1, -1);
            float bestD = float.MaxValue;
            for (int r = 0; r <= 4 && best.x < 0; r++)
                for (int y = qy - r; y <= qy + r; y++)
                    for (int x = qx - r; x <= qx + r; x++)
                    {
                        if (x < 0 || y < 0 || x >= w || y >= h || p.speed[y, x] <= 0.01f) continue;
                        float d = (x - q.x) * (x - q.x) + (y - q.y) * (y - q.y);
                        if (d < bestD) { bestD = d; best = new Vector2Int(x, y); }
                    }
            return best;
        }
        Vector2Int start = Open(F(line[0])), goal = Open(F(line[line.Count - 1]));
        if (start.x < 0 || goal.x < 0) return false;

        RouteChoiceGenerator search2m = new RouteChoiceGenerator(this, p.speed, fineSlopes, fc / cm);
        List<Vector2Int> path = search2m.Path(start, goal);
        if (path == null || path.Count < 2) return false;
        List<Vector2> smooth = search2m.Smooth(path);
        seconds = search2m.Seconds(smooth, out sharpest);
        meters = search2m.Meters(smooth);
        groundSpeeds = new List<float>(smooth.Count);
        for (int i = 0; i < smooth.Count - 1; i++)
        {
            float cost = search2m.LineCost(smooth[i], smooth[i + 1], out _, 0f, true);
            float len = Vector2.Distance(smooth[i], smooth[i + 1]);
            groundSpeeds.Add(cost > 1e-6f ? Mathf.Clamp(len / cost, 0.05f, 3f) : 1f);
        }
        points = new List<Vector2>(smooth.Count);
        foreach (Vector2 q in smooth)
        {
            double e = fine.layer.minE + (p.c0 + q.x + 0.5) * fc, n = fine.layer.minN + (p.r0 + q.y + 0.5) * fc;
            points.Add(new Vector2((float)((e - fine.gridE) / cm - 0.5 - gridOffset.x), (float)((n - fine.gridN) / cm - 0.5 - gridOffset.y)));
        }
        return true;
    }

    static float[,] Cut(float[,] grid, int x0, int y0, int w, int h)
    {
        float[,] part = new float[h, w];
        int cols = grid.GetLength(1);
        for (int y = 0; y < h; y++) System.Buffer.BlockCopy(grid, ((y + y0) * cols + x0) * sizeof(float), part, y * w * sizeof(float), w * sizeof(float));
        return part;
    }

    // The route choices of a leg. Only a window round the leg is searched (the straight distance to each side, at
    // least 80 m): a route that goes further out is never a real choice, and a search of the whole map would take
    // far too long on a sprint map with 2 m cells.
    public RouteChoiceLeg Make(int leg, Vector2Int from, Vector2Int to, int seed) => Make(leg, from, to, seed, from, to);

    // fromAt, toAt: the controls' exact places in grid coordinates (cell middles on whole numbers), within the cells
    // from and to; the 2 m search on forest maps runs from and to them
    public RouteChoiceLeg Make(int leg, Vector2Int from, Vector2Int to, int seed, Vector2 fromAt, Vector2 toAt)
    {
        Leg window = new Leg(this, from, to);
        try { return window.Choices(leg, seed, fromAt, toAt); }
        finally { window.Done(); }
    }

    // ---- The big lists of a leg's window (2026-12-23, Anders: courses with barriers should be made quicker) ----
    // Several numbers for every cell in the window, a few MB for each leg searched, and a course with barriers searches
    // more than a thousand times. New lists each time made the memory be cleaned up again and again, and everything waits
    // meanwhile. The next leg uses the same ones instead. Borrowed lists hold old numbers and may be longer than asked for.
    static readonly List<float[]> spareFloats = new List<float[]>();
    static readonly List<int[]> spareInts = new List<int[]>();
    static readonly List<byte[]> spareBytes = new List<byte[]>();
    readonly List<float[]> rentedFloats = new List<float[]>();
    readonly List<int[]> rentedInts = new List<int[]>();
    readonly List<byte[]> rentedBytes = new List<byte[]>();

    T[] Rent<T>(List<T[]> spare, int count)
    {
        T[] list = null;
        lock (spare)
        {
            // The smallest one that is long enough
            int best = -1;
            for (int i = 0; i < spare.Count; i++)
                if (spare[i].Length >= count && (best < 0 || spare[i].Length < spare[best].Length)) best = i;
            if (best >= 0 && spare[best].Length <= count * 4)
            {
                list = spare[best];
                spare.RemoveAt(best);
            }
        }
        if (list == null) list = new T[count + count / 4];
        if (list is float[] floats) rentedFloats.Add(floats);
        else if (list is int[] ints) rentedInts.Add(ints);
        else if (list is byte[] bytes) rentedBytes.Add(bytes);
        return list;
    }

    // This window is not searched any more
    void GiveBack()
    {
        edge = guide = gScore = sinceStart = untilGoal = null;
        cameFrom = closed = viaState = null;
        onLevel = null;
        Return(spareFloats, rentedFloats);
        Return(spareInts, rentedInts);
        Return(spareBytes, rentedBytes);
    }

    const int SpareMost = 200;      // lists of each kind kept
    static void Return<T>(List<T[]> spare, List<T[]> rented)
    {
        lock (spare)
        {
            foreach (T[] list in rented) if (spare.Count < SpareMost) spare.Add(list);
        }
        rented.Clear();
    }

    // The course is made: the memory is let go
    public static void ForgetSpare()
    {
        lock (spareFloats) spareFloats.Clear();
        lock (spareInts) spareInts.Clear();
        lock (spareBytes) spareBytes.Clear();
    }

    // The part of the grid a leg is searched in, as it was when this was made: the grid may be changed afterwards (the AI
    // course closes a passage, takes the leg and opens it again), and several legs can be searched at the same time on
    // different threads. One leg itself is for one thread.
    public class Leg
    {
        readonly RouteChoiceGenerator window;
        readonly Vector2Int from, to, offset;
        readonly float straightMeters;

        // Nothing more is asked of this leg: its lists can be used by the next one
        public void Done() => window.GiveBack();

        public Leg(RouteChoiceGenerator whole, Vector2Int from, Vector2Int to)
        {
            this.from = from;
            this.to = to;
            straightMeters = Vector2.Distance(from, to) * whole.cellMeters;
            whole.LegWindow(from, to, out offset, out int w, out int h);
            window = new RouteChoiceGenerator(whole, offset.x, offset.y, w, h);
        }

        // The fastest way, as RouteChoiceGenerator.Fastest
        public RouteChoice Fastest()
        {
            window.BuildGraph();
            List<Vector2Int> best = window.Path(from - offset, to - offset);
            if (best == null || best.Count < 2) return null;
            // (legal, as the player's own drawn route: 2026-12-31, test races. On one leg in ten the computer's route was
            // given a time several minutes too long, because its smooth line touched a wall in a tight place)
            RouteChoice way = window.Timed(best, true);
            Move(way);
            return way;
        }

        public RouteChoiceLeg Choices(int leg, int seed, Vector2 fromAt, Vector2 toAt)
        {
            if (straightMeters < 30f) return new RouteChoiceLeg { leg = leg, skipped = "too short for a route choice" };
            // Forest maps: the whole search in 2 m cells, so the choices are found, compared and picked on the exact paths
            // and forest edges in one go (2026-12-20, Anders: a choice must never be left out because of a time the 10 m
            // grid got wrong)
            RouteChoiceLeg result = window.MakeFine(leg, fromAt - offset, toAt - offset, seed, straightMeters)
                                    ?? window.MakeHere(leg, from - offset, to - offset, seed, straightMeters);
            foreach (RouteChoice choice in result.choices) Move(choice);
            return result;
        }

        // From the window's coordinates to the whole grid's
        void Move(RouteChoice choice)
        {
            for (int i = 0; i < choice.cells.Count; i++) choice.cells[i] += offset;
            for (int i = 0; i < choice.points.Count; i++) choice.points[i] += (Vector2)offset;
        }
    }

    void LegWindow(Vector2Int from, Vector2Int to, out Vector2Int offset, out int w, out int h)
    {
        int margin = Mathf.CeilToInt(Mathf.Max(0.6f * Vector2.Distance(from, to) * cellMeters, 80f) / cellMeters);
        int x0 = Mathf.Max(0, Mathf.Min(from.x, to.x) - margin);
        int y0 = Mathf.Max(0, Mathf.Min(from.y, to.y) - margin);
        w = Mathf.Min(width - 1, Mathf.Max(from.x, to.x) + margin) - x0 + 1;
        h = Mathf.Min(height - 1, Mathf.Max(from.y, to.y) + margin) - y0 + 1;
        offset = new Vector2Int(x0, y0);
    }

    // A number for the ground in a leg's window as it is now: the same as long as no cell in it changes, so a leg
    // measured before need not be searched again
    public long GroundKey(Vector2Int from, Vector2Int to)
    {
        LegWindow(from, to, out Vector2Int offset, out int w, out int h);
        return GroundKey(offset.x, offset.y, w, h);
    }

    long GroundKey(int x0, int y0, int w, int h)
    {
        unchecked
        {
            ulong key = 14695981039346656037UL;
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    if (speed[y, x] <= 0.01f) key = (key ^ (ulong)(y * width + x)) * 1099511628211UL;
            return (long)key;
        }
    }

    // A 2D race on a forest map: the fastest way through a drawn route's corridor (allowed: its 10 m cells) in 2 m cells
    // along the exact paths and forest edges (Fine). The smooth line in grid coordinates (cell middles on whole numbers),
    // with the ground's speed along each of its pieces (slope left out: the runner adds it); null without fine ground
    // or a way through.
    public List<Vector2> FineThrough(List<Vector2Int> cells, HashSet<Vector2Int> allowed, out List<float> groundSpeeds)
    {
        groundSpeeds = null;
        if (Fine == null || cells == null || cells.Count < 2 || allowed == null) return null;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (Vector2Int c in allowed)
        {
            x0 = Mathf.Min(x0, c.x); y0 = Mathf.Min(y0, c.y); x1 = Mathf.Max(x1, c.x); y1 = Mathf.Max(y1, c.y);
        }
        foreach (Vector2Int c in cells)
        {
            x0 = Mathf.Min(x0, c.x); y0 = Mathf.Min(y0, c.y); x1 = Mathf.Max(x1, c.x); y1 = Mathf.Max(y1, c.y);
        }
        x0 = Mathf.Max(0, x0 - 2); y0 = Mathf.Max(0, y0 - 2);
        x1 = Mathf.Min(width - 1, x1 + 2); y1 = Mathf.Min(height - 1, y1 + 2);
        if (x1 <= x0 || y1 <= y0) return null;
        Vector2Int offset = new Vector2Int(x0, y0);
        RouteChoiceGenerator window = new RouteChoiceGenerator(this, x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        bool[] open = new bool[window.width * window.height];
        foreach (Vector2Int c in allowed)
        {
            int x = c.x - x0, y = c.y - y0;
            if (x >= 0 && y >= 0 && x < window.width && y < window.height) open[y * window.width + x] = true;
        }
        var local = new List<Vector2Int>(cells.Count);
        var line = new List<Vector2>(cells.Count);
        foreach (Vector2Int c in cells)
        {
            local.Add(c - offset);
            line.Add(c - offset);
            if (c.x - x0 >= 0 && c.y - y0 >= 0 && c.x - x0 < window.width && c.y - y0 < window.height) open[(c.y - y0) * window.width + c.x - x0] = true;
        }
        if (!window.Refine(local, line, open, out List<Vector2> points, out _, out _, out _, out groundSpeeds)) return null;
        for (int i = 0; i < points.Count; i++) points[i] += (Vector2)offset;
        return Fine.OnWays(points, groundSpeeds, out groundSpeeds);
    }

    void SpotsWindow(Vector2Int from, float maxMeters, out int x0, out int y0, out int x1, out int y1)
    {
        int margin = Mathf.CeilToInt(maxMeters * 1.3f / cellMeters);
        x0 = Mathf.Max(0, from.x - margin); y0 = Mathf.Max(0, from.y - margin);
        x1 = Mathf.Min(width - 1, from.x + margin); y1 = Mathf.Min(height - 1, from.y + margin);
    }

    // As the other GroundKey, for EvenSpots
    public long GroundKey(Vector2Int from, float maxMeters)
    {
        SpotsWindow(from, maxMeters, out int x0, out int y0, out int x1, out int y1);
        return GroundKey(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    // AI course (2026-12-20, Anders: lay controls where there are two even route choices, not by chance): places
    // between minMeters and maxMeters (straight) from 'from' where the fastest ways from 'from' arrive from two
    // different sides. One search from 'from' over a window round it; then, for each pair of neighbouring cells,
    // the two fastest ways back are compared: when they run apart by apartMeters or more, the cells lie where two
    // ways meet (round a block of houses, a hill or a lake) and a control there has two about equally fast choices.
    // Best first (the ways furthest apart). Only a quick guide: the full route choice search still decides.
    public List<Vector2Int> EvenSpots(Vector2Int from, float minMeters, float maxMeters, float apartMeters, int most)
    {
        List<Vector2Int> found = new List<Vector2Int>();
        SpotsWindow(from, maxMeters, out int x0, out int y0, out int x1, out int y1);
        if (x1 <= x0 || y1 <= y0) return found;
        RouteChoiceGenerator window = new RouteChoiceGenerator(this, x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        int w = window.width, h = window.height;
        float[] cost = new float[w * h];
        int[] next = new int[w * h];
        Vector2Int root = from - new Vector2Int(x0, y0);
        window.Tree(root, false, cost, next);

        float min2 = (minMeters / cellMeters) * (minMeters / cellMeters), max2 = (maxMeters / cellMeters) * (maxMeters / cellMeters);
        float apart = apartMeters / cellMeters;
        // Every second cell is enough to find where ways meet, and keeps it quick on 2 m cells
        int step = cellMeters < 5f ? 2 : 1;
        List<(float apart, Vector2Int cell)> spots = new List<(float, Vector2Int)>();
        Dictionary<int, List<int>> paths = new Dictionary<int, List<int>>();
        List<int> PathOf(int i)
        {
            if (paths.TryGetValue(i, out List<int> known)) return known;
            List<int> path = new List<int>();
            for (int c = i, guard = 0; c >= 0 && guard < w * h; c = next[c], guard++) path.Add(c);
            paths[i] = path;
            return path;
        }
        float Apart(List<int> a, List<int> b)
        {
            float most2 = 0f;
            for (int k = 1; k < 10; k++)
            {
                int ia = a[a.Count * k / 10], ib = b[b.Count * k / 10];
                float dx = ia % w - ib % w, dy = ia / w - ib / w;
                most2 = Mathf.Max(most2, dx * dx + dy * dy);
            }
            return Mathf.Sqrt(most2);
        }
        for (int y = 0; y + step < h; y += step)
        {
            for (int x = 0; x + step < w; x += step)
            {
                float dx = x - root.x, dy = y - root.y, d2 = dx * dx + dy * dy;
                if (d2 < min2 || d2 > max2) continue;
                int i = y * w + x;
                if (float.IsInfinity(cost[i]) || speed[y + y0, x + x0] <= 0.01f) continue;
                float best = 0f;
                foreach (int j in new[] { i + step, i + step * w })
                {
                    if (float.IsInfinity(cost[j])) continue;
                    float a = Apart(PathOf(i), PathOf(j));
                    if (a > best) best = a;
                }
                if (best >= apart) spots.Add((best, new Vector2Int(x + x0, y + y0)));
            }
        }
        spots.Sort((a, b) => b.apart.CompareTo(a.apart));
        // Spread out: one spot per few cells
        float keep2 = Mathf.Max(3f, apart * 0.4f) * Mathf.Max(3f, apart * 0.4f);
        foreach (var spot in spots)
        {
            bool near = false;
            foreach (Vector2Int f in found) if ((f - spot.cell).sqrMagnitude < keep2) { near = true; break; }
            if (near) continue;
            found.Add(spot.cell);
            if (found.Count >= most) break;
        }
        return found;
    }

    // Every way into the control, not only the good ones (Anders 2026-12-21, for the AI course's barriers): the
    // fastest way, then again and again with the streets already found made very slow, so each search takes a street
    // or an alley not run in before. A way that mostly runs where an earlier one ran is skipped. Stops after 'most'
    // ways, when nothing new turns up, or when the next is more than maxSlower times the first. Timed on the real grid;
    // sorted from the far left to the far right as seen from the control you leave.
    public List<RouteChoice> AllWays(Vector2Int from, Vector2Int to, int most, float maxSlower)
    {
        List<RouteChoice> ways = new List<RouteChoice>();
        LegWindow(from, to, out Vector2Int offset, out int w, out int h);
        RouteChoiceGenerator window = new RouteChoiceGenerator(this, offset.x, offset.y, w, h);
        window.BuildGraph();
        window.GuideTo(to - offset);
        float[] slow = new float[window.width * window.height];     // how many times slower each cell is
        for (int i = 0; i < slow.Length; i++) slow[i] = 1f;
        var used = new HashSet<int>();
        // Near the controls every way runs the same few metres: they are left as they are
        float endRoom = Mathf.Max(15f / cellMeters, Vector2.Distance(from, to) * 0.12f);
        Vector2 along = ((Vector2)(to - from)).normalized;
        float first = 0f;
        for (int tries = 0; tries < most * 3 && ways.Count < most; tries++)
        {
            List<Vector2Int> path = window.GraphPath(from - offset, to - offset, slow, float.PositiveInfinity);
            if (path == null || path.Count < 2) break;
            int middle = 0, seen = 0;
            foreach (Vector2Int c in path)
            {
                Vector2Int g = c + offset;
                if (Vector2.Distance(g, from) < endRoom || Vector2.Distance(g, to) < endRoom) continue;
                middle++;
                if (used.Contains(c.y * w + c.x)) seen++;
            }
            // Its streets slow from now on (and a cell to each side, so the next way is not the same street again)
            foreach (Vector2Int c in path)
            {
                Vector2Int g = c + offset;
                if (Vector2.Distance(g, from) < endRoom || Vector2.Distance(g, to) < endRoom) continue;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = c.x + dx, y = c.y + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h) continue;
                        if (used.Add(y * w + x)) slow[y * w + x] /= WaySlowdown;
                    }
            }
            if (middle > 0 && seen > middle * WayShared) continue;
            List<Vector2Int> real = new List<Vector2Int>(path.Count);
            foreach (Vector2Int c in path) real.Add(c + offset);
            RouteChoice timed = Timed(real);
            if (timed == null) continue;
            if (ways.Count == 0) first = timed.seconds;
            else if (timed.seconds > first * maxSlower) break;
            timed.side = Side(real, from, along);
            ways.Add(timed);
        }
        ways.Sort((a, b) => a.side.CompareTo(b.side));
        return ways;
    }

    const float WaySlowdown = 0.2f;     // AllWays: a street already found is run at this share of its speed
    const float WayShared = 0.5f;       // AllWays: a way with more than this share on streets found before is no new way

    // Route analysis: the computer's fastest route on a leg, as the fastest choice in the route choice game (the same
    // search in a window round the leg, made smooth and timed the same way). Null when there is no way through.
    public RouteChoice Fastest(Vector2Int from, Vector2Int to)
    {
        Leg window = new Leg(this, from, to);
        try { return window.Fastest(); }
        finally { window.Done(); }
    }

    // Route analysis: a route the player drew (already made into grid cells) as a smooth line, timed. Unlike
    // Evaluate, the ends are left as drawn.
    // legal: the cells come from a search that crosses nothing closed (the drawing in every game mode). Where the smooth
    // line still seems to touch a wall, between two cells in a tight place, that is only the measuring, and it costs no
    // more than open ground there (2026-12-22, Anders: a leg of one minute was given almost nine)
    public RouteChoice Timed(List<Vector2Int> route, bool legal = false)
    {
        legalRoute = legal;
        RouteChoice timed = TimedAsDrawn(route);
        legalRoute = false;
        if (!legal || timed == null || !timed.crossesBlocked) return timed;
        float was = BlockedSpeed;
        BlockedSpeed = 1f;
        timed.seconds = Seconds(timed.points, out float sharpest);
        timed.sharpestTurn = sharpest;
        timed.crossesBlocked = false;
        BlockedSpeed = was;
        return timed;
    }
    bool legalRoute;     // Smooth: no straight piece may go over anything closed, not even where a cell step seems to

    RouteChoice TimedAsDrawn(List<Vector2Int> route)
    {
        if (route == null || route.Count == 0) return null;
        List<Vector2> line = Smooth(route);
        float seconds = Seconds(line, out float sharpest);
        bool crosses = false;
        for (int i = 0; i < line.Count - 1 && !crosses; i++)
        {
            LineCost(line[i], line[i + 1], out bool blocked);
            crosses = blocked;
        }
        float meters = Meters(line);
        if (!crosses && Refine(route, line, out List<Vector2> fine, out float fineSeconds, out float fineMeters, out float fineSharpest) && fineSeconds <= seconds * FineWorst)
        {
            line = fine;
            seconds = fineSeconds;
            meters = fineMeters;
            sharpest = fineSharpest;
        }
        var timed = new RouteChoice { cells = route, points = line, seconds = seconds, meters = meters, sharpestTurn = sharpest, crossesBlocked = crosses };
        if (!crosses) Soften(timed);
        return timed;
    }

    // Route analysis: the fastest way from one control to the next that keeps within radius cells of a line (grid
    // coordinates), e.g. a route a player drew. The plain search finds the fastest way from cell to cell, but once
    // made smooth and timed with the turns, a way close to a player's line (say through a narrow passage) can come out
    // faster. Searching again along each player's line lets the computer take that way too, so its route is never
    // slower than a route someone drew on open ground. Null when there is no way along the line.
    public RouteChoice FastestNear(Vector2Int from, Vector2Int to, List<Vector2> line, int radius, bool legal = false)
    {
        if (line == null || line.Count < 2) return null;
        if (edge != null && guide != null && to == guideGoal) return NearOnGraph(from, to, line, radius, legal);
        float minX = Mathf.Min(from.x, to.x), maxX = Mathf.Max(from.x, to.x);
        float minY = Mathf.Min(from.y, to.y), maxY = Mathf.Max(from.y, to.y);
        foreach (Vector2 p in line)
        {
            minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
            minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
        }
        int x0 = Mathf.Max(0, Mathf.FloorToInt(minX) - radius - 2);
        int y0 = Mathf.Max(0, Mathf.FloorToInt(minY) - radius - 2);
        int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(maxX) + radius + 2);
        int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(maxY) + radius + 2);
        if (x1 <= x0 || y1 <= y0) return null;
        Vector2Int offset = new Vector2Int(x0, y0);
        RouteChoiceGenerator window = new RouteChoiceGenerator(this, x0, y0, x1 - x0 + 1, y1 - y0 + 1);

        // Only the cells close to the line (and round the controls) are open
        float[,] near = new float[window.height, window.width];
        void Open(Vector2 p)
        {
            int cx = Mathf.RoundToInt(p.x) - x0, cy = Mathf.RoundToInt(p.y) - y0;
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x >= 0 && y >= 0 && x < window.width && y < window.height) near[y, x] = window.speed[y, x];
                }
            }
        }
        Open(from);
        Open(to);
        for (int i = 0; i < line.Count - 1; i++)
        {
            Vector2 ab = line[i + 1] - line[i];
            int steps = Mathf.Max(1, Mathf.CeilToInt(ab.magnitude * 2f));
            for (int s = 0; s <= steps; s++) Open(line[i] + ab * ((float)s / steps));
        }
        List<Vector2Int> path = window.Path(from - offset, to - offset, near);
        if (path == null || path.Count < 2) return null;
        for (int i = 0; i < path.Count; i++) path[i] += offset;
        return Timed(path, legal);
    }

    // The same within the leg's own window, whose steps and times to the goal are known already (2026-12-30): no copy of the
    // ground is made, and the search goes straight for the goal
    RouteChoice NearOnGraph(Vector2Int from, Vector2Int to, List<Vector2> line, int radius, bool legal)
    {
        int cellCount = width * height;
        float[] factor = Rent(spareFloats, cellCount);
        for (int i = 0; i < cellCount; i++) factor[i] = float.PositiveInfinity;
        Vector2Int last = new Vector2Int(int.MinValue, 0);
        void Open(Vector2 p)
        {
            Vector2Int c = new Vector2Int(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y));
            if (c == last) return;
            last = c;
            for (int y = Mathf.Max(0, c.y - radius); y <= c.y + radius && y < height; y++)
                for (int x = Mathf.Max(0, c.x - radius); x <= c.x + radius && x < width; x++) factor[y * width + x] = 1f;
        }
        Open(from);
        Open(to);
        for (int i = 0; i < line.Count - 1; i++)
        {
            Vector2 ab = line[i + 1] - line[i];
            int pieces = Mathf.Max(1, Mathf.CeilToInt(ab.magnitude * 2f));
            for (int k = 0; k <= pieces; k++) Open(line[i] + ab * ((float)k / pieces));
        }
        List<Vector2Int> path = GraphPath(from, to, factor, float.PositiveInfinity);
        rentedFloats.Remove(factor);
        lock (spareFloats) spareFloats.Add(factor);
        return path == null || path.Count < 2 ? null : Timed(path, legal);
    }

    RouteChoiceLeg MakeHere(int leg, Vector2Int from, Vector2Int to, int seed, float straightMeters)
    {
        RouteChoiceLeg result = new RouteChoiceLeg { leg = leg };
        bucketed.Clear();
        lastRoute = null;
        // The corridor round a route, and how close two routes may run and still count as different
        // (and never closer than MinSpreadMeters: two ways a few metres apart, say both sides of a street, are the same choice)
        divergeCells = Mathf.Max(4f, Mathf.Max(straightMeters * DivergeShare, MinDivergeMeters) / cellMeters);
        spreadCells = Mathf.Max(3f, Mathf.Max(straightMeters * SpreadShare, MinSpreadMeters) / cellMeters);
        bucketCells = spreadCells;
        // (a little narrower than the spread, so a point on the other side of a house is still tried)
        float corridorMeters = Mathf.Min(Mathf.Clamp(straightMeters * 0.07f, 2.5f * cellMeters, 60f), Mathf.Max(1.5f * cellMeters, spreadCells * cellMeters * 0.8f));
        int corridor = Mathf.Max(1, Mathf.RoundToInt(corridorMeters / cellMeters));
        float sameMeters = Mathf.Max(Mathf.Max(1.5f * cellMeters, straightMeters * 0.035f), MinSameMeters);
        float endMeters = Mathf.Max(corridorMeters, 3f * cellMeters); // near the controls all routes may meet
        int endCells = Mathf.CeilToInt(endMeters / cellMeters);

        // Every point in the window, with the fastest time from the start to it and from it to the goal: the
        // fastest route through any point is then known at once. Points are taken cheapest first; a point next to a
        // route already taken adds nothing new, so each new one gives a route that is somewhere else. Together
        // that is every sensible way: left, right, straight on, along a road or across the open.
        int cellCount = width * height;
        BuildGraph();
        float[] fromStart, toGoal;
        int[] backToStart, onToGoal;
        Trees(from, to, out fromStart, out toGoal, out backToStart, out onToGoal);
        int goalIndex = to.y * width + to.x;
        float bestCost = fromStart[goalIndex];
        List<Vector2Int> best = float.IsInfinity(bestCost) ? null : Through(goalIndex, backToStart, onToGoal);
        if (best == null || best.Count < 2)
        {
            result.skipped = "no way through";
            return result;
        }
        List<KeyValuePair<float, int>> vias = new List<KeyValuePair<float, int>>();
        int every = Mathf.Max(1, Mathf.RoundToInt(sameMeters / cellMeters));
        // Only points in the first part of the leg (measured along the straight line): there the routes may split,
        // and from the point on each route takes the fastest way to the control
        Vector2 line = to - from;
        float lineSquared = Mathf.Max(1f, line.sqrMagnitude);
        for (int y = 0; y < height; y += every)
        {
            for (int x = 0; x < width; x += every)
            {
                float share = Vector2.Dot(new Vector2(x - from.x, y - from.y), line) / lineSquared;
                if (share < 0.05f || share > ViaReach) continue;
                int i = y * width + x;
                float total = fromStart[i] + toGoal[i];
                if (total <= bestCost * MaxSlower * OtherSideSlower * 1.1f) vias.Add(new KeyValuePair<float, int>(total, i));
            }
        }
        vias.Sort((p, q) => p.Key.CompareTo(q.Key));

        // First the way an orienteer looks for choices: take the fastest route, close off a part of it and see
        // which way is fastest then (BlockParts). Then the points round the leg, for ways that closing off missed.
        List<RouteChoice> candidates = BlockParts(best, from, to, bestCost, endCells, sameMeters / cellMeters);
        bool[] covered = new bool[cellCount];
        foreach (RouteChoice c in candidates) Cover(covered, c.cells, corridor);
        int tried = 0;
        foreach (KeyValuePair<float, int> via in vias)
        {
            if (candidates.Count >= MaxCandidates) break;
            if (covered[via.Value]) continue;
            List<Vector2Int> route = Through(via.Value, backToStart, onToGoal);
            // (A point just beside a good route gives a route with a spike out to the point and back: the sharp
            // turn rules it out below.)
            covered[via.Value] = true;
            if (route.Count < 2) continue;
            if (++tried > MaxTries) break;
            // A route bent to touch its point is no real choice: round the point it must be the fastest way itself
            if (!Natural(route, via.Value, bestCost * LocalShare)) continue;
            Cover(covered, route, corridor);
            // Only routes that run somewhere else than every route found so far
            bool fresh = true;
            foreach (RouteChoice c in candidates)
            {
                if (!Different(route, c.cells, from, to, endCells, sameMeters / cellMeters)) { fresh = false; break; }
            }
            if (!fresh) continue;
            candidates.Add(Evaluate(route));
            if (candidates.Count >= MaxCandidates) break;
        }

        // The fastest first. Then, again and again, the route that runs furthest from the ones already taken
        // (and is not much slower), so the choices spread out: one far to the left, one far to the right, rather
        // than four ways down the same side
        if (VariantSlower > 0f)
        {
            for (int i = 0; i < candidates.Count; i++)
                candidates[i] = Tighten(candidates[i], from, to, fromStart, toGoal, backToStart, onToGoal, endCells);
        }
        candidates.Sort((a, b) => a.seconds.CompareTo(b.seconds));
        float fastest = candidates[0].seconds;
        float gap = Mathf.Max(MinGapSeconds, fastest * MinGapShare);
        // Up to 4 choices, as many as there are clearly different ones; on short legs at most 3, as more would not fit
        int most = straightMeters < 100f ? 3 : 4;
        float sameCells = sameMeters / cellMeters;
        Vector2 along = ((Vector2)(to - from)).normalized;
        List<RouteChoice> usable = new List<RouteChoice>();
        foreach (RouteChoice c in candidates)
        {
            if (c.seconds > fastest * MaxSlower * OtherSideSlower + 3f) break;
            // Turning right round (out and back) is never a route anyone would choose
            // (unless the fastest route has to turn as sharply too, e.g. on a zigzag path up a hill)
            if (c.sharpestTurn > Mathf.Max(MaxTurn, candidates[0].sharpestTurn + 10f)) continue;
            // Forest: a way that swings out further than MaxOutShare of the leg from the straight line is a long
            // way round nobody would take (unless it is the fastest)
            if (forest && usable.Count > 0 && MaxFromLine(c.cells, from, to) * cellMeters > straightMeters * MaxOutShare) continue;
            c.side = Side(c.cells, from, along);
            usable.Add(c);
        }
        // Forest: the bends of every choice are made tight before picking (a route found through a point far out
        // can swing out and back, touch a road for no reason or run on past a corner), so each one is the natural
        // way on its side and the choices are compared as a runner would run them
        if (forest && usable.Count > 1)
        {
            List<RouteChoice> fastestOnly = new List<RouteChoice> { usable[0] };
            for (int i = 1; i < usable.Count; i++)
            {
                RouteChoice relaxed = Relax(usable[i], fastestOnly, from, to, bestCost, endCells, sameCells, usable[0].seconds + gap);
                if (relaxed == usable[i]) continue;
                relaxed.side = Side(relaxed.cells, from, along);
                usable[i] = relaxed;
            }
            usable.Sort((x, y) => x.seconds.CompareTo(y.seconds));
            fastest = usable[0].seconds;
        }
        List<RouteChoice> picked = new List<RouteChoice>();
        if (usable.Count > 0) picked.Add(usable[0]);
        while (picked.Count < most)
        {
            RouteChoice next = null;
            float bestScore = 0f;
            foreach (RouteChoice c in usable)
            {
                if (picked.Contains(c) || c.seconds > fastest * MaxSlower + 3f) continue;
                bool ok = true;
                float apart = float.MaxValue;
                foreach (RouteChoice p in picked)
                {
                    float pm = forest ? PairMeters(c, p, straightMeters, sameCells) : straightMeters;
                    if (Mathf.Abs(c.seconds - p.seconds) < gap || !Different(c.cells, p.cells, from, to, endCells, sameCells, pm)
                        || Detour(c.cells, p.cells, from, to, endCells, sameCells)
                        || (VariantSlower > 0f && c.seconds > p.seconds * VariantSlower
                            && Shared(c.cells, p.cells, from, to, endCells, sameCells) >= VariantShare)
                        || (VariantSlower > 0f && c.seconds > p.seconds && Meets(c.cells, p.cells, from, to, endCells, sameCells))
                        || (VariantSlower > 0f && (forest ? SameIdea(c.cells, p.cells, sameCells) : NothingBetween(c.cells, p.cells)))
                        || (forest && c.seconds > p.seconds * ForestSlower(c.cells, p.cells, pm))
                        || (forest && c.seconds > p.seconds && SameWay(c, p, pm)))
                    {
                        ok = false;
                        break;
                    }
                    apart = Mathf.Min(apart, Mathf.Abs(c.side - p.side));
                }
                if (!ok) continue;
                // How far it runs from the others, less for every bit slower than the fastest
                float slower = c.seconds / Mathf.Max(0.001f, fastest) - 1f;
                float score = (apart + spreadCells) / (1f + 6f * slower);
                if (next == null || score > bestScore) { next = c; bestScore = score; }
            }
            if (next == null) break;
            picked.Add(next);
        }
        // Forest: a choice picked early for running far out can be the slower one of a pair picked later. Then
        // the same tests hold the other way round: the slower one goes when it only meets the quicker one again
        // or is the same idea. And a slower choice that runs with a quicker one for most of the leg (MostShared) and
        // only steps aside for a short bit, in a field beside a path, say, is no new idea either.
        if (forest && VariantSlower > 0f)
        {
            for (int k = picked.Count - 1; k >= 1; k--)
            {
                RouteChoice c = picked[k];
                foreach (RouteChoice p in picked)
                {
                    if (p == c || p.seconds >= c.seconds) continue;
                    if (Meets(c.cells, p.cells, from, to, endCells, sameCells) || SameIdea(c.cells, p.cells, sameCells)
                        || Shared(c.cells, p.cells, from, to, endCells, sameCells) >= MostShared)
                    {
                        picked.RemoveAt(k);
                        break;
                    }
                }
            }
        }
        // No way round on one side yet? Then the fastest one there, even if a bit slower than the others
        if (picked.Count < most)
        {
            float leftmost = float.MaxValue, rightmost = float.MinValue;
            foreach (RouteChoice p in picked) { leftmost = Mathf.Min(leftmost, p.side); rightmost = Mathf.Max(rightmost, p.side); }
            bool noLeft = leftmost >= -spreadCells, noRight = rightmost <= spreadCells;
            foreach (RouteChoice c in usable)
            {
                if (!noLeft && !noRight) break;
                if (picked.Contains(c)) continue;
                bool left = noLeft && c.side < Mathf.Min(0f, leftmost) - spreadCells;
                bool right = noRight && c.side > Mathf.Max(0f, rightmost) + spreadCells;
                if (!left && !right) continue;
                bool ok = true;
                foreach (RouteChoice p in picked)
                {
                    float pm = forest ? PairMeters(c, p, straightMeters, sameCells) : straightMeters;
                    if (Mathf.Abs(c.seconds - p.seconds) < gap || !Different(c.cells, p.cells, from, to, endCells, sameCells, pm)
                        || Detour(c.cells, p.cells, from, to, endCells, sameCells)
                        || (forest && SameIdea(c.cells, p.cells, sameCells))
                        || (forest && c.seconds > p.seconds * ForestSlower(c.cells, p.cells, pm) * OtherSideSlower)
                        || (forest && c.seconds > p.seconds && SameWay(c, p, pm))) { ok = false; break; }
                }
                if (!ok) continue;
                picked.Add(c); // usable is fastest first, so this is the fastest on that side
                if (left) noLeft = false; else noRight = false;
                if (picked.Count >= most) break;
            }
        }
        // Forest: straight on is nearly always worth showing. When no choice runs near the straight line, the
        // fastest way close to it is added (when it is not too slow and differs from the others). When the choices
        // spread far to both sides (or all far to one side), straight on is shown even when clearly slower, to
        // see how much a straight line through the forest loses against the ways round
        if (forest && picked.Count > 0 && picked.Count < most)
        {
            float near = spreadCells * 0.6f;
            bool hasStraight = false;
            float widest = 0f;
            foreach (RouteChoice p in picked)
            {
                float off = MaxFromLine(p.cells, from, to);
                if (off <= near) { hasStraight = true; break; }
                widest = Mathf.Max(widest, off);
            }
            if (!hasStraight)
            {
                bool wide = picked.Count >= 2 && widest * cellMeters >= straightMeters * StraightWideShare;
                float limit = wide ? StraightSlower : WideSlower;
                int radius = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(near * 0.5f, StraightBandShare * straightMeters / cellMeters)));
                RouteChoice straight = FastestNear(from, to, new List<Vector2> { from, to }, radius);
                if (straight != null && straight.seconds <= fastest * limit)
                {
                    bool ok = straight.sharpestTurn <= MaxTurn;
                    straight.side = Side(straight.cells, from, along);
                    RouteChoice replaced = null;
                    foreach (RouteChoice p in picked)
                    {
                        if (!ok) break;
                        // A slower choice that is only a wider bend of the straight way gives way to the straight one
                        if (replaced == null && p.seconds > straight.seconds + gap * 0.5f && picked.Count >= 2 && SameWay(p, straight, straightMeters))
                        {
                            replaced = p;
                            continue;
                        }
                        // (half the usual gap is enough here: straight on against a way round is easy to tell apart)
                        if (Mathf.Abs(straight.seconds - p.seconds) < gap * 0.5f || !Different(straight.cells, p.cells, from, to, endCells, sameCells)
                            || (!wide && straight.seconds > p.seconds * ForestSlower(straight.cells, p.cells, straightMeters))
                            || (straight.seconds > p.seconds ? SameWay(straight, p, straightMeters) : SameWay(p, straight, straightMeters))
                            || Apart(straight, p, straightMeters) < StraightCloseShare
                            // (and with two choices already, straight on is no new idea when it runs through the same ground as a quicker one)
                            || (picked.Count >= 2 && straight.seconds > p.seconds && SameIdea(straight.cells, p.cells, sameCells))) ok = false;
                    }
                    if (ok)
                    {
                        if (replaced != null) picked.Remove(replaced);
                        picked.Add(straight);
                    }
                }
            }
        }
        if (forest) Settle(picked, from, to, endCells, sameCells, gap, along);
        if (picked.Count < 2)
        {
            result.skipped = "no clear route choice";
            return result;
        }

        foreach (RouteChoice choice in picked) Soften(choice);

        // Choices are in order from left to right (as seen running the leg), and the colours always go the same way:
        // left is blue, right is red, green and then yellow in between. So key 1 is always the left one.
        picked.Sort((a, b) => a.side.CompareTo(b.side));
        int[] order = picked.Count == 2 ? new[] { 1, 0 } : picked.Count == 3 ? new[] { 1, 2, 0 } : new[] { 1, 2, 3, 0 };
        for (int i = 0; i < picked.Count; i++) picked[i].colour = order[i];
        result.choices = picked;
        return result;
    }

    // Forest: each picked choice is made the fastest way of its own kind. Searched again only through the ground
    // within SettleMeters of it, it moves onto a path running beside it, cuts a corner it went round for nothing or
    // leaves out a bend that only kept it apart from another route while it was found (BlockParts closes parts of
    // the map). Anders 2026-12-20: "röda vägvalet ... följer inte stigen ... kör vitt i en båge runt om". Kept only
    // while it still runs its own way and its time stays clearly apart from the other choices.
    const float SettleMeters = 24f;

    void Settle(List<RouteChoice> picked, Vector2Int from, Vector2Int to, int endCells, float sameCells, float gap, Vector2 along)
    {
        int radius = Mathf.Max(1, Mathf.RoundToInt(SettleMeters / cellMeters));
        for (int i = 0; i < picked.Count; i++)
        {
            RouteChoice c = picked[i];
            if (c.cells == null || c.cells.Count < 2) continue;
            List<Vector2> line = new List<Vector2>(c.cells.Count);
            foreach (Vector2Int q in c.cells) line.Add(q);
            RouteChoice settled = FastestNear(from, to, line, radius);
            if (settled == null || settled.seconds > c.seconds - 0.5f || settled.sharpestTurn > Mathf.Max(MaxTurn, c.sharpestTurn)) continue;
            bool ok = true;
            for (int j = 0; j < picked.Count && ok; j++)
            {
                if (j == i) continue;
                RouteChoice p = picked[j];
                if (Mathf.Abs(settled.seconds - p.seconds) < gap * 0.5f || !Different(settled.cells, p.cells, from, to, endCells, sameCells)) ok = false;
            }
            if (!ok) continue;
            settled.side = Side(settled.cells, from, along);
            picked[i] = settled;
        }
    }

    // Forest: how much slower route a may be than the faster route b, from how far a ever gets from b
    float ForestSlower(List<Vector2Int> a, List<Vector2Int> b, float straightMeters)
    {
        float share = FurthestFrom(Points(a), Points(b)) * cellMeters / Mathf.Max(1f, straightMeters);
        return share < BubbleShare ? BubbleSlower : share < WideShare ? MiddleSlower : WideSlower;
    }

    // Forest: straight on is offered when the choices go this far (share of the leg) from the straight line, and it
    // may then be up to StraightSlower x the fastest. It is the fastest way within StraightBandShare of the leg of
    // the line (so it may bend round a hill, but it runs about straight).
    const float StraightWideShare = 0.2f;
    const float MaxOutShare = 0.45f;
    const float StraightSlower = 1.3f;
    const float StraightBandShare = 0.07f;
    const float StraightCloseShare = 0.12f; // never closer than this to another choice (whatever the ground)
    // Forest: two choices over the same kind of ground (no road or path against forest where they differ) are
    // the same way when they never get further apart than CloseShare of the leg, or run on the same side of the
    // straight line closer than SameSideShare of the leg. Only the faster one is shown, unless the slower one is
    // within SameWaySlower, and never when they run this close (CloseShare).
    const float CloseShare = 0.2f;
    const float TouchingShare = 0.1f;   // closer than this they are the same way whatever the ground
    const float SameSideShare = 0.3f;
    const float SameWaySlower = 1.03f;
    const float GroundDiffers = 1.06f;   // mean ground speed on the parts where they differ, faster / slower

    // True when route c (slower than p) is no way of its own next to p in the forest
    bool SameWay(RouteChoice c, RouteChoice p, float straightMeters)
    {
        // (measured on the lines as drawn: the cells zigzag, so two lines on top of each other can have cells 50 m apart)
        float apart = Apart(c, p, straightMeters);
        if (apart < TouchingShare) return true;
        if (!SameKindOfGround(c.cells, p.cells)) return false;
        if (apart < CloseShare) return true;
        if (c.seconds <= p.seconds * SameWaySlower) return false;
        bool sameSide = Mathf.Sign(c.side) == Mathf.Sign(p.side) && Mathf.Min(Mathf.Abs(c.side), Mathf.Abs(p.side)) > spreadCells * 0.5f;
        return apart < WideShare || (sameSide && apart < SameSideShare);
    }

    // How far two choices ever get from each other, as a share of the leg
    float Apart(RouteChoice c, RouteChoice p, float straightMeters)
    {
        List<Vector2> lc = Dense(c.points), lp = Dense(p.points);
        return Mathf.Max(FurthestFrom(lc, lp), FurthestFrom(lp, lc)) * cellMeters / Mathf.Max(1f, straightMeters);
    }

    // How far (cells) line a ever gets from line b
    static float FurthestFrom(List<Vector2> a, List<Vector2> b)
    {
        if (b.Count == 0) return a.Count > 0 ? Mathf.Sqrt(float.MaxValue) : 0f;
        float apart = 0f, step = LongestStep(b), most = float.PositiveInfinity;
        int at = 0;
        for (int i = 0; i < a.Count; i++)
        {
            // (this point is at most the step further off than the one before: when that can't be a new furthest, never mind it)
            if (i > 0) most += (a[i] - a[i - 1]).magnitude;
            if (most * 1.0001f + 0.01f < Mathf.Sqrt(apart)) continue;
            float best = NearestOn(a[i], b, step, apart, ref at);
            most = Mathf.Sqrt(best);
            apart = Mathf.Max(apart, best);
        }
        return Mathf.Sqrt(apart);
    }

    static List<Vector2> Points(List<Vector2Int> route)
    {
        var points = new List<Vector2>(route.Count);
        foreach (Vector2Int c in route) points.Add(c);
        return points;
    }

    // The longest step from one point of a line to the next
    static float LongestStep(List<Vector2> line)
    {
        float most2 = 0f;
        for (int i = 1; i < line.Count; i++) most2 = Mathf.Max(most2, (line[i] - line[i - 1]).sqrMagnitude);
        return Mathf.Max(0.01f, Mathf.Sqrt(most2) * 1.0001f);
    }

    // Squared distance from a point to the nearest point of a line (2026-12-30: every point of one line was measured to
    // every point of the other, and on a long forest leg in 2 m cells that was half the wait for the route choices).
    // No point of the line is more than step from the next, so far from it many points are passed over at once: none of
    // them can be nearer. The answer is the same as looking at them all, except that it stops when something within
    // enough (squared) is found. at: where on the line to look first, and then where the nearest was.
    static float NearestOn(Vector2 p, List<Vector2> line, float step, float enough, ref int at)
    {
        int n = line.Count, first = Mathf.Clamp(at, 0, n - 1);
        float best = (line[first] - p).sqrMagnitude, near = Mathf.Sqrt(best);
        at = first;
        for (int way = 1; way >= -1; way -= 2)
        {
            int i = first;
            float d = Mathf.Sqrt((line[first] - p).sqrMagnitude);
            while (best > enough)
            {
                i += way * Mathf.Max(1, Mathf.FloorToInt((d - near) * 0.999f / step));
                if (i < 0 || i >= n) break;
                float d2 = (line[i] - p).sqrMagnitude;
                d = Mathf.Sqrt(d2);
                if (d2 < best) { best = d2; near = d; at = i; }
            }
        }
        return best;
    }

    // A line with a point at least every half cell
    static List<Vector2> Dense(List<Vector2> line)
    {
        List<Vector2> dense = new List<Vector2>();
        for (int i = 0; i + 1 < line.Count; i++)
        {
            Vector2 ab = line[i + 1] - line[i];
            int steps = Mathf.Max(1, Mathf.CeilToInt(ab.magnitude * 2f));
            for (int k = 0; k < steps; k++) dense.Add(line[i] + ab * ((float)k / steps));
        }
        if (line.Count > 0) dense.Add(line[line.Count - 1]);
        return dense;
    }

    // Whether two routes run over the same kind of ground where they differ (forest against forest, path against
    // path). A path round against a straight line through the forest is a real choice even when close.
    bool SameKindOfGround(List<Vector2Int> a, List<Vector2Int> b)
    {
        float near = Mathf.Max(1.5f, spreadCells * 0.3f);
        float ga = OwnSpeed(a, b, near * near), gb = OwnSpeed(b, a, near * near);
        if (ga <= 0f || gb <= 0f) return true;
        return Mathf.Max(ga, gb) <= Mathf.Min(ga, gb) * GroundDiffers;
    }

    // Mean ground speed of the cells of a away from b (0 when a never leaves b)
    float OwnSpeed(List<Vector2Int> a, List<Vector2Int> b, float near2)
    {
        float sum = 0f;
        int n = 0;
        foreach (Vector2Int c in a)
        {
            if (NearbySquared(c, b) <= near2) continue;
            sum += speed[c.y, c.x];
            n++;
        }
        return n > 0 ? sum / n : 0f;
    }

    // Forest: makes a choice's bends tight. Every bit of the route (about RelaxShare of the leg's time) is replaced by
    // the fastest way between its ends when that is clearly faster, as long as the route still runs its own way
    // (Different from every other choice) and takes at least minSeconds. That takes out a swing outwards and back,
    // a dip down to a road and up again, or running on past the place to turn. Returns the same object when
    // nothing changed.
    const float RelaxShare = 0.3f;

    RouteChoice Relax(RouteChoice choice, List<RouteChoice> others, Vector2Int from, Vector2Int to, float bestCost, int endCells, float sameCells,
                      float minSeconds)
    {
        List<Vector2Int> route = choice.cells;
        RouteChoice result = choice;
        foreach (float share in new[] { RelaxShare * 0.5f, RelaxShare })
        {
            float reach = bestCost * share;
            float start = 0f;
            for (int guard = 0; guard < 40; guard++)
            {
                float[] along = new float[route.Count];
                for (int i = 1; i < route.Count; i++) along[i] = along[i - 1] + StepCost(route[i - 1], route[i]);
                if (start >= along[route.Count - 1]) break;
                int a = 0;
                while (a < route.Count - 1 && along[a] < start) a++;
                int b = a;
                while (b < route.Count - 1 && along[b] - along[a] < reach) b++;
                start += reach * 0.34f;
                if (b - a < 3) continue;
                // (only a way clearly quicker than this bit of the route counts, so the search need go no further)
                List<Vector2Int> shortcut = PathWithin(route[a], route[b], (along[b] - along[a]) * 0.98f + 0.01f);
                if (shortcut == null || shortcut.Count < 2) continue;
                if (RouteCost(shortcut) >= (along[b] - along[a]) * 0.98f) continue;
                List<Vector2Int> next = new List<Vector2Int>(route.GetRange(0, a));
                next.AddRange(shortcut);
                if (b + 1 < route.Count) next.AddRange(route.GetRange(b + 1, route.Count - b - 1));
                next = RemoveLoops(next);
                if (!ValidLevels(next)) continue;
                bool own = true;
                foreach (RouteChoice o in others)
                {
                    if (o == choice) continue;
                    if (!Different(next, o.cells, from, to, endCells, sameCells)) { own = false; break; }
                }
                if (!own) continue;
                // (it must stay clearly slower than the fastest route, or the two could not be told apart)
                RouteChoice timed = Evaluate(next);
                if (timed.seconds < minSeconds) continue;
                route = next;
                result = timed;
            }
        }
        return result;
    }

    // How far (cells) a route gets from the straight line between the controls
    static float MaxFromLine(List<Vector2Int> route, Vector2Int from, Vector2Int to)
    {
        Vector2 a = from, ab = (Vector2)(to - from);
        float len2 = Mathf.Max(0.001f, ab.sqrMagnitude), most = 0f;
        foreach (Vector2Int c in route)
        {
            float t = Mathf.Clamp01(Vector2.Dot((Vector2)c - a, ab) / len2);
            most = Mathf.Max(most, Vector2.Distance(c, a + ab * t));
        }
        return most;
    }

    // True when a route is only another route with costly detours: wherever it leaves the other one, it is much
    // slower (DetourLoss) than the other one between the same two places, and then it comes back. That is a mistake
    // more than a route choice (out round something and back, losing a third of the time on that bit), so it is not
    // shown. A real choice is about as fast as the other way over the part where they differ.
    const float DetourLoss = 1.25f;

    bool Detour(List<Vector2Int> a, List<Vector2Int> b, Vector2Int from, Vector2Int to, int endCells, float sameCells)
    {
        int e2 = endCells * endCells;
        float near2 = sameCells * sameCells;
        int parts = 0;
        int i = 0;
        while (i < a.Count)
        {
            Vector2Int c = a[i];
            bool end = (c - from).sqrMagnitude <= e2 || (c - to).sqrMagnitude <= e2;
            if (end || NearbySquared(c, b) <= near2) { i++; continue; }
            // A part away from b: from the last cell next to b before it to the first one after it
            int start = Mathf.Max(0, i - 1);
            while (i < a.Count)
            {
                Vector2Int d = a[i];
                bool dEnd = (d - from).sqrMagnitude <= e2 || (d - to).sqrMagnitude <= e2;
                if (dEnd || NearbySquared(d, b) <= near2) break;
                i++;
            }
            int stop = Mathf.Min(a.Count - 1, i);
            if (stop - start < 3) continue;
            int j0 = NearestIndex(a[start], b), j1 = NearestIndex(a[stop], b);
            if (j1 <= j0) return false; // b runs the other way there: not comparable, so a real difference
            float own = 0f, other = 0f;
            for (int k = start; k < stop; k++) own += StepCost(a[k], a[k + 1]);
            for (int k = j0; k < j1; k++) other += StepCost(b[k], b[k + 1]);
            parts++;
            if (own <= other * DetourLoss) return false; // this part is a real choice
        }
        return parts > 0;
    }

    // True when route a leaves route b, comes back to it away from the controls and then leaves it again: the two
    // meet (or cross) in the middle of the leg
    bool Meets(List<Vector2Int> a, List<Vector2Int> b, Vector2Int from, Vector2Int to, int endCells, float sameCells)
    {
        int e2 = endCells * endCells;
        float near2 = sameCells * sameCells;
        float apart = spreadCells * spreadCells / 4f; // half the spread away on both sides of the meeting
        int stage = 0; // 0: not yet away from b, 1: away, 2: back at b in the middle, 3: away again
        foreach (Vector2Int c in a)
        {
            if ((c - from).sqrMagnitude <= e2 || (c - to).sqrMagnitude <= e2) continue;
            float d2 = NearbySquared(c, b);
            if (stage == 0 && d2 >= apart) stage = 1;
            else if (stage == 1 && d2 <= near2) stage = 2;
            else if (stage == 2 && d2 >= apart) return true;
        }
        return false;
    }

    // True when there is nothing between two routes: they run on the same kind of ground and the ground they
    // enclose has no building, fence, water or slow vegetation worth speaking of. Then they are the same way across
    // open ground (one just bends a little more), not a choice. Something to go round (ObstacleSquareMeters), or a
    // road against rough ground, makes them two ways.
    const float ObstacleSpeed = 0.6f;
    const float ObstacleSquareMeters = 30f;
    const float SameGround = 1.12f;   // average ground speed under two routes within this: the same kind of way

    float MeanSpeed(List<Vector2Int> route)
    {
        float sum = 0f;
        foreach (Vector2Int c in route) sum += speed[c.y, c.x];
        return route.Count > 0 ? sum / route.Count : 0f;
    }

    // Forest (2026-12-20, Anders: the path along the shore against the road round a hill at the end of the leg): two
    // choices that run on different paths or roads where they part are two ways, even when only white forest lies
    // between them (NothingBetween looks for slow ground or water to go round, and a hill is neither)
    const float WaySpeed = 1.2f;       // the 10 m or 2 m ground of roads and paths (white forest 1, open land 1.15)
    const float OnWaysShare = 0.5f;    // this share of the part away from the other one must be on a road or path

    bool BothOnWays(List<Vector2Int> a, List<Vector2Int> b, float sameCells)
    {
        return OnWays(a, b, sameCells) >= OnWaysShare && OnWays(b, a, sameCells) >= OnWaysShare;
    }

    // The share of route a's cells away from route b that are on a road or path (0 when a never leaves b)
    float OnWays(List<Vector2Int> a, List<Vector2Int> b, float sameCells)
    {
        float near2 = sameCells * sameCells;
        int away = 0, onWay = 0;
        foreach (Vector2Int c in a)
        {
            if (NearbySquared(c, b) <= near2) continue;
            away++;
            if (speed[c.y, c.x] >= WaySpeed) onWay++;
        }
        return away > 0 ? (float)onWay / away : 0f;
    }

    // Forest (2026-12-20, Anders: "om det är samma idé som det bättre vägvalet ska det inte vara med"): two choices
    // are two ideas only when something tells them apart where they run apart: one follows a road or path or an
    // open field and the other does not, they follow different roads or paths, or between them lies something to go
    // round (green, a marsh, water, a hill: GoRoundShare of the ground they enclose). Straight through the same
    // ground, only shifted 50 m to the side or bent, is the same idea, and only the faster one is shown.
    const float IdeaShare = 0.3f;       // this much more of one choice's own part on a path or open field than the other's
    const float IdeaGround = 1.12f;     // or the ground of one's own part is this much quicker on average
    const float GoRoundShare = 0.2f;    // this share of the ground between two choices is something to go round
    const float RoundSpeed = 0.8f;      // a cell this slow (any green, marsh, rough open land, water) is something to go round
    const float HillFactor = 0.5f;      // a cell this slow uphill (about 16 %) in some direction is part of a hill

    bool SameIdea(List<Vector2Int> a, List<Vector2Int> b, float sameCells)
    {
        if (BothOnWays(a, b, sameCells)) return false;
        // A path and an open field are both quick ground: a path beside a field is not a new idea, only a path or
        // a field against forest is
        float quickA = OnWays(a, b, sameCells) + OnOpen(a, b, sameCells), quickB = OnWays(b, a, sameCells) + OnOpen(b, a, sameCells);
        if (Mathf.Abs(quickA - quickB) >= IdeaShare) return false;
        // Round the green through lighter forest, against straight through it
        float near = Mathf.Max(1.5f, spreadCells * 0.3f);
        float ga = OwnSpeed(a, b, near * near), gb = OwnSpeed(b, a, near * near);
        if (ga > 0f && gb > 0f && Mathf.Max(ga, gb) >= Mathf.Min(ga, gb) * IdeaGround) return false;
        return GoRoundBetween(a, b) < GoRoundShare;
    }

    // The share of route a's cells away from route b on open land or a field (quicker than white forest, slower than a path)
    float OnOpen(List<Vector2Int> a, List<Vector2Int> b, float sameCells)
    {
        float near2 = sameCells * sameCells;
        int away = 0, open = 0;
        foreach (Vector2Int c in a)
        {
            if (NearbySquared(c, b) <= near2) continue;
            away++;
            float v = speed[c.y, c.x];
            if (v >= 1.08f && v < WaySpeed) open++;
        }
        return away > 0 ? (float)open / away : 0f;
    }

    // The ground two routes enclose, row by row (2026-12-30: each row asked every step of both routes whether it crosses it;
    // now each step is filed under the rows it crosses). For row y the crossings are x[start[y - y0]] to x[start[y - y0 + 1]],
    // sorted: the ground between the first and the second, the third and the fourth ... lies inside.
    void Enclosed(List<Vector2Int> a, List<Vector2Int> b, out int y0, out int[] start, out float[] x)
    {
        int n = a.Count + b.Count;
        Vector2Int At(int i) => i < a.Count ? a[i] : b[n - 1 - i];
        int minY = int.MaxValue, maxY = int.MinValue;
        for (int i = 0; i < n; i++) { int y = At(i).y; if (y < minY) minY = y; if (y > maxY) maxY = y; }
        y0 = minY;
        int rows = n > 0 ? maxY - minY + 1 : 0;
        start = new int[rows + 1];
        for (int i = 0; i < n; i++)
        {
            int p = At(i).y, q = At(i + 1 < n ? i + 1 : 0).y;
            for (int y = Mathf.Min(p, q); y < Mathf.Max(p, q); y++) start[y - y0 + 1]++;
        }
        for (int k = 1; k <= rows; k++) start[k] += start[k - 1];
        x = new float[start[rows]];
        int[] at = (int[])start.Clone();
        for (int i = 0; i < n; i++)
        {
            Vector2Int c = At(i), d = At(i + 1 < n ? i + 1 : 0);
            // (cell middles at .5, as the rows)
            Vector2 p = new Vector2(c.x + 0.5f, c.y + 0.5f), q = new Vector2(d.x + 0.5f, d.y + 0.5f);
            for (int y = Mathf.Min(c.y, d.y) ; y < Mathf.Max(c.y, d.y); y++)
                x[at[y - y0]++] = p.x + (y + 0.5f - p.y) * (q.x - p.x) / (q.y - p.y);
        }
        for (int k = 0; k < rows; k++) if (start[k + 1] - start[k] > 1) System.Array.Sort(x, start[k], start[k + 1] - start[k]);
    }

    // The share of the ground between two routes that is something to go round: slow vegetation or marsh, closed
    // ground (water, buildings) or a hill
    float GoRoundBetween(List<Vector2Int> a, List<Vector2Int> b)
    {
        Enclosed(a, b, out int y0, out int[] start, out float[] crossings);
        if (marks == null) marks = new byte[width * height];
        int inside = 0;
        var round = new List<int>();
        for (int k = 0; k + 1 < start.Length; k++)
        {
            int y = y0 + k;
            for (int c = start[k]; c + 1 < start[k + 1]; c += 2)
            {
                int x0 = Mathf.Max(0, Mathf.CeilToInt(crossings[c] - 0.5f)), x1 = Mathf.Min(width - 1, Mathf.FloorToInt(crossings[c + 1] - 0.5f));
                for (int x = x0; x <= x1; x++)
                {
                    inside++;
                    bool something = speed[y, x] <= RoundSpeed;
                    for (int d = 0; d < 8 && !something; d++) something = slopes[d] != null && slopes[d][y + slopeAt.y, x + slopeAt.x] < HillFactor;
                    int i = y * width + x;
                    if (!something || marks[i] != 0) continue;
                    marks[i] = InPatch;
                    round.Add(i);
                }
            }
        }
        // Two routes that never part enclose nothing: nothing to tell them apart by
        if (inside == 0 || round.Count == 0) return 0f;
        // A strip both routes cross (a band of green, a slope running across the leg) is gone through by both, not
        // round: only patches that do not reach both routes (a cell of the route or one next to it) count
        MarkNextTo(a, NextToA);
        MarkNextTo(b, NextToB);
        int counted = 0;
        var queue = new Queue<int>();
        foreach (int first in round)
        {
            if ((marks[first] & SeenPatch) != 0) continue;
            marks[first] |= SeenPatch;
            queue.Enqueue(first);
            int size = 0;
            byte touches = 0;
            while (queue.Count > 0)
            {
                int c = queue.Dequeue(), cx = c % width, cy = c / width;
                size++;
                touches |= marks[c];
                for (int y = Mathf.Max(0, cy - 1); y <= cy + 1 && y < height; y++)
                    for (int x = Mathf.Max(0, cx - 1); x <= cx + 1 && x < width; x++)
                    {
                        int nb = y * width + x;
                        if ((marks[nb] & (InPatch | SeenPatch)) != InPatch) continue;
                        marks[nb] |= SeenPatch;
                        queue.Enqueue(nb);
                    }
            }
            if ((touches & (NextToA | NextToB)) != (NextToA | NextToB)) counted += size;
        }
        foreach (int i in round) marks[i] = 0;
        return (float)counted / inside;
    }

    byte[] marks;       // GoRoundBetween: per cell, what is known about it; all 0 between calls
    const byte InPatch = 1, SeenPatch = 2, NextToA = 4, NextToB = 8;

    void MarkNextTo(List<Vector2Int> route, byte mark)
    {
        foreach (Vector2Int c in route)
            for (int y = Mathf.Max(0, c.y - 1); y <= c.y + 1 && y < height; y++)
                for (int x = Mathf.Max(0, c.x - 1); x <= c.x + 1 && x < width; x++)
                    if ((marks[y * width + x] & InPatch) != 0) marks[y * width + x] |= mark;
    }

    bool NothingBetween(List<Vector2Int> a, List<Vector2Int> b)
    {
        // A road round versus straight across a marsh is a choice too: the ground under the two must be alike
        float ga = MeanSpeed(a), gb = MeanSpeed(b);
        if (Mathf.Max(ga, gb) > Mathf.Min(ga, gb) * SameGround) return false;
        return !Obstacles(a, b);
    }

    // Whether the ground between two routes holds something to go round (ObstacleSquareMeters of buildings, fences,
    // water or slow vegetation)
    bool Obstacles(List<Vector2Int> a, List<Vector2Int> b)
    {
        Enclosed(a, b, out int y0, out int[] start, out float[] crossings);
        int need = Mathf.Max(1, Mathf.CeilToInt(ObstacleSquareMeters / (cellMeters * cellMeters)));
        int found = 0;
        for (int k = 0; k + 1 < start.Length; k++)
        {
            for (int c = start[k]; c + 1 < start[k + 1]; c += 2)
            {
                int x0 = Mathf.Max(0, Mathf.CeilToInt(crossings[c] - 0.5f)), x1 = Mathf.Min(width - 1, Mathf.FloorToInt(crossings[c + 1] - 0.5f));
                for (int x = x0; x <= x1; x++)
                {
                    if (speed[y0 + k, x] <= ObstacleSpeed && ++found >= need) return true;
                }
            }
        }
        return false;
    }

    // Pulls a route in towards the straight line as long as nothing comes between the old and the new way: a route
    // found through a point far out swings wide round open ground, while a runner keeps tight to the house, fence or
    // water it goes round. The new way goes round the same things, so it is the same choice, only faster.
    RouteChoice Tighten(RouteChoice c, Vector2Int from, Vector2Int to, float[] fromStart, float[] toGoal,
                        int[] backToStart, int[] onToGoal, int endCells)
    {
        Vector2 line = to - from;
        float length = Mathf.Max(1f, line.magnitude);
        Vector2 dir = line / length;
        int e2 = endCells * endCells;
        List<Vector2Int> route = c.cells;
        float cost = RouteCost(route);
        bool changed = false;
        for (int round = 0; round < 4; round++)
        {
            // The point of the route furthest from the straight line
            Vector2Int far = route[0];
            float farOut = 0f;
            foreach (Vector2Int p in route)
            {
                if ((p - from).sqrMagnitude <= e2 || (p - to).sqrMagnitude <= e2) continue;
                Vector2 rel = p - from;
                float out_ = Mathf.Abs(rel.x * dir.y - rel.y * dir.x);
                if (out_ > farOut) { farOut = out_; far = p; }
            }
            if (farOut < 2f) break;
            Vector2 rel2 = far - from;
            Vector2 foot = (Vector2)from + dir * Vector2.Dot(rel2, dir);
            List<Vector2Int> better = null;
            float betterCost = cost;
            for (int k = 1; k <= 8; k++)
            {
                Vector2 v = Vector2.Lerp(far, foot, k / 9f);
                int x = Mathf.RoundToInt(v.x), y = Mathf.RoundToInt(v.y);
                if (x < 0 || y < 0 || x >= width || y >= height) continue;
                int i = y * width + x;
                float through = fromStart[i] + toGoal[i];
                if (float.IsInfinity(through) || through >= betterCost * 0.995f) continue;
                List<Vector2Int> r = Through(i, backToStart, onToGoal);
                if (r.Count < 2 || Obstacles(route, r)) continue;
                better = r;
                betterCost = RouteCost(r);
            }
            if (better == null) break;
            route = better;
            cost = betterCost;
            changed = true;
        }
        return changed ? Evaluate(route) : c;
    }

    float RouteCost(List<Vector2Int> route)
    {
        float sum = 0f;
        for (int i = 1; i < route.Count; i++) sum += StepCost(route[i - 1], route[i]);
        return sum;
    }

    // Share of route a (leaving out the ends at the controls) that runs along route b
    float Shared(List<Vector2Int> a, List<Vector2Int> b, Vector2Int from, Vector2Int to, int endCells, float sameCells)
    {
        int e2 = endCells * endCells;
        float near2 = sameCells * sameCells;
        int counted = 0, along = 0;
        foreach (Vector2Int c in a)
        {
            if ((c - from).sqrMagnitude <= e2 || (c - to).sqrMagnitude <= e2) continue;
            counted++;
            if (NearbySquared(c, b) <= near2) along++;
        }
        return counted == 0 ? 1f : along / (float)counted;
    }

    static int NearestIndex(Vector2Int c, List<Vector2Int> route)
    {
        int best = 0, bestD = int.MaxValue;
        for (int i = 0; i < route.Count; i++)
        {
            int dx = route[i].x - c.x, dy = route[i].y - c.y, d = dx * dx + dy * dy;
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    // ---- Building the alternatives ----

    // Parts of the route closed off in turn, as shares of its length: a fifth at a time (every tenth), then two
    // fifths at a time. Closing off a part makes the search find the best way round it: the other side of a block of
    // houses, another street, a path through the park.
    static readonly float[][] BlockedParts =
    {
        new[] { 0.0f, 0.2f }, new[] { 0.1f, 0.3f }, new[] { 0.2f, 0.4f }, new[] { 0.3f, 0.5f }, new[] { 0.4f, 0.6f },
        new[] { 0.5f, 0.7f }, new[] { 0.6f, 0.8f }, new[] { 0.7f, 0.9f }, new[] { 0.8f, 1.0f },
        new[] { 0.0f, 0.4f }, new[] { 0.3f, 0.7f }, new[] { 0.6f, 1.0f },
    };
    // Round a closed-off part, the cells this far away (as shares of the spread) are closed too: first a narrow
    // band, so the way round can be the next street, then a wide one, so it can be a street further off
    static readonly float[] BlockRadiusShares = { 0.6f, 1.2f };
    const int BlockedRoutes = 4;            // the fastest route and the first three choices found get parts closed off

    // The route choices found by closing off parts of the fastest route (and then of the choices found that way).
    // A choice is kept when it is not much slower than the fastest, really runs somewhere else than every choice kept
    // so far (Different), and is a sensible way in itself: round the point where it is furthest from the route it
    // came from, it must be the fastest way on the open map too. A route that only bulges out round the closed part
    // and back (a "bubble") fails that, as the fastest way there runs through the closed part.
    List<RouteChoice> BlockParts(List<Vector2Int> best, Vector2Int from, Vector2Int to, float bestCost, int endCells, float sameCells)
    {
        List<RouteChoice> found = new List<RouteChoice> { Evaluate(best) };
        float limit = found[0].seconds * MaxSlower * OtherSideSlower + 3f;
        // A way this much longer can not come within the limit even when its line is made straight
        float longest = Farthest(bestCost);
        int cellCount = width * height;
        float[] factor = Rent(spareFloats, cellCount);
        int x0 = 0, y0 = 0, x1 = width - 1, y1 = height - 1;     // where factor is not 1
        // The parts of the route closed so far and the way each gave (null: none short enough)
        var before = new List<(float from, float to, int radius, List<Vector2Int> way)>();
        for (int done = 0; done < found.Count && done < BlockedRoutes; done++)
        foreach (float radiusShare in BlockRadiusShares)
        {
            if (radiusShare == BlockRadiusShares[0]) before.Clear();
            int radius = Mathf.Max(2, Mathf.RoundToInt(spreadCells * radiusShare));
            int e2 = (endCells + radius) * (endCells + radius);
            List<Vector2Int> route = found[done].cells;
            float[] along = new float[route.Count];
            for (int i = 1; i < route.Count; i++) along[i] = along[i - 1] + (route[i] - route[i - 1]).magnitude;
            float total = Mathf.Max(1f, along[route.Count - 1]);
            int[] half = Disc(radius);
            foreach (float[] part in BlockedParts)
            {
                // (only what the part before closed)
                for (int y = y0; y <= y1; y++)
                    for (int i = y * width + x0; i <= y * width + x1; i++) factor[i] = 1f;
                x0 = width; y0 = height; x1 = -1; y1 = -1;
                bool any = false;
                Vector2Int last = default;
                for (int i = 0; i < route.Count; i++)
                {
                    float share = along[i] / total;
                    if (share < part[0] || share > part[1]) continue;
                    Vector2Int c = route[i];
                    // Never round the controls: everybody leaves and reaches them the same way
                    if ((c - from).sqrMagnitude <= e2 || (c - to).sqrMagnitude <= e2) continue;
                    FillDisc(factor, float.PositiveInfinity, c, last, !any, radius, half);
                    any = true;
                    last = c;
                    x0 = Mathf.Max(0, Mathf.Min(x0, c.x - radius)); x1 = Mathf.Min(width - 1, Mathf.Max(x1, c.x + radius));
                    y0 = Mathf.Max(0, Mathf.Min(y0, c.y - radius)); y1 = Mathf.Min(height - 1, Mathf.Max(y1, c.y + radius));
                }
                if (!any) continue;
                // A smaller part closed before gave a way that does not touch this one either: it is the fastest now too,
                // and it has been looked at. And where no way was short enough then, there is none now
                bool known = false;
                foreach ((float a, float b, int r, List<Vector2Int> way) in before)
                {
                    if (a < part[0] || b > part[1] || r > radius) continue;
                    known = true;
                    if (way != null)
                        foreach (Vector2Int c in way)
                            if (float.IsPositiveInfinity(factor[c.y * width + c.x])) { known = false; break; }
                    if (known) break;
                }
                if (known) continue;
                List<Vector2Int> other = GraphPath(from, to, factor, longest);
                before.Add((part[0], part[1], radius, other));
                if (other == null || other.Count < 2) continue;
                other = RemoveLoops(other);
                bool fresh = true;
                foreach (RouteChoice c in found)
                {
                    if (!Different(other, c.cells, from, to, endCells, sameCells)) { fresh = false; break; }
                }
                if (!fresh) continue;
                if (!Natural(other, Furthest(other, route), bestCost * LocalShare)) continue;
                RouteChoice choice = Evaluate(other);
                if (choice.seconds > limit) continue;
                found.Add(choice);
                if (found.Count >= MaxCandidates) return found;
            }
        }
        return found;
    }

    // The cell of a route furthest from another route (as an index into the window)
    int Furthest(List<Vector2Int> route, List<Vector2Int> from)
    {
        int bestIndex = 0;
        float bestDistance = -1f;
        for (int i = 0; i < route.Count; i += 2)
        {
            float d = NearbySquared(route[i], from);
            if (d == float.MaxValue) d = spreadCells * spreadCells * 4f + NearestSquared(route[i], from, int.MaxValue);
            if (d > bestDistance) { bestDistance = d; bestIndex = i; }
        }
        Vector2Int v = route[bestIndex];
        return v.y * width + v.x;
    }

    // (A tunnel's or bridge's cell may be passed twice, over and under: that is no loop.)
    int[] loopAt;    // per cell, 1 + where in the route it is; all 0 between calls
    List<Vector2Int> RemoveLoops(List<Vector2Int> route)
    {
        if (loopAt == null) loopAt = new int[width * height];
        List<Vector2Int> result = new List<Vector2Int>(route.Count);
        foreach (Vector2Int c in route)
        {
            int cell = c.y * width + c.x;
            if (c.x < 0 || c.y < 0 || c.x >= width || c.y >= height || (wayCell != null && wayCell[cell]))
            {
                result.Add(c);
                continue;
            }
            int at = loopAt[cell];
            if (at > 0)
            {
                for (int i = at; i < result.Count; i++) Forget(result[i]);
                result.RemoveRange(at, result.Count - at);
                continue;
            }
            result.Add(c);
            loopAt[cell] = result.Count;
        }
        foreach (Vector2Int c in result) Forget(c);
        return result;

        void Forget(Vector2Int c)
        {
            if (c.x >= 0 && c.y >= 0 && c.x < width && c.y < height) loopAt[c.y * width + c.x] = 0;
        }
    }

    float divergeCells;  // see DivergeShare, in cells, for the leg being worked out
    float spreadCells;   // see SpreadShare
    // The leg's whole spread: a route's buckets are made once, also when it is first asked about while a pair's shorter
    // spread is used (Different), and must be big enough for every later question
    float bucketCells;

    // True when the two routes part properly somewhere (away from the controls): each has a stretch at least
    // divergeCells long that runs away from the other one and gets at least spreadCells from it. Sharing the rest of
    // the leg is fine: a choice of going left or right round a house at the end is a real route choice.
    bool Different(List<Vector2Int> a, List<Vector2Int> b, Vector2Int from, Vector2Int to, int endCells, float sameCells)
    {
        return Parts(a, b, from, to, endCells, sameCells) && Parts(b, a, from, to, endCells, sameCells);
    }

    // The same, with the stretch and spread measured against pairMeters (PairMeters) instead of the whole leg
    bool Different(List<Vector2Int> a, List<Vector2Int> b, Vector2Int from, Vector2Int to, int endCells, float sameCells, float pairMeters)
    {
        float keepDiverge = divergeCells, keepSpread = spreadCells;
        divergeCells = Mathf.Min(divergeCells, Mathf.Max(4f, Mathf.Max(pairMeters * DivergeShare, MinDivergeMeters) / cellMeters));
        spreadCells = Mathf.Min(spreadCells, Mathf.Max(3f, Mathf.Max(pairMeters * SpreadShare, MinSpreadMeters) / cellMeters));
        bool different = Different(a, b, from, to, endCells, sameCells);
        divergeCells = keepDiverge;
        spreadCells = keepSpread;
        return different;
    }

    // Forest (2026-12-20, Anders on Illern: everyone runs the same path for most of a long leg and the choices only
    // part near the end, left along the shore, the path in the middle or out on the road to take the control from
    // behind; all three were interesting, but none was shown). How far apart two choices run, how much slower one may
    // be and whether they are the same way were measured against the whole leg, so a choice that only parts for the
    // last third could never be far enough apart. Now they are measured against the part where the two choices run
    // apart (the longest stretch of either one away from the other), never less than PairFloorShare of the leg.
    const float PairFloorShare = 0.35f;

    float PairMeters(RouteChoice c, RouteChoice p, float straightMeters, float sameCells)
    {
        List<Vector2> lc = Dense(c.points), lp = Dense(p.points);
        float run = Mathf.Max(LongestAway(lc, lp, sameCells), LongestAway(lp, lc, sameCells)) * cellMeters;
        return Mathf.Clamp(run, straightMeters * PairFloorShare, straightMeters);
    }

    // The longest stretch of line a (cells, along the line) that is further than near cells from line b
    static float LongestAway(List<Vector2> a, List<Vector2> b, float near)
    {
        if (b.Count == 0) return 0f;
        float near2 = near * near, run = 0f, longest = 0f, step = LongestStep(b), least = 0f;
        int at = 0;
        for (int i = 0; i < a.Count; i++)
        {
            // (at most the step nearer than the point before: well away from b the next points are away too)
            if (i > 0) least -= (a[i] - a[i - 1]).magnitude;
            if (least <= near + 0.01f)
            {
                float best = NearestOn(a[i], b, step, near2, ref at);
                least = Mathf.Sqrt(best) * 0.9999f;
                if (best <= near2) { run = 0f; continue; }
            }
            if (i > 0) run += (a[i] - a[i - 1]).magnitude;
            longest = Mathf.Max(longest, run);
        }
        return longest;
    }

    bool Parts(List<Vector2Int> a, List<Vector2Int> b, Vector2Int from, Vector2Int to, int endCells, float sameCells)
    {
        // Half the time of a leg's search went to this (2026-12-23). How far a cell is from the other route says a lot about
        // the next cell along: at most the step nearer or further. So most cells need not be looked up at all; the answer is
        // the same. least, most: what is known about the distance of this cell
        const float Sure = 0.01f;
        int e2 = endCells * endCells;
        float near2 = sameCells * sameCells, spread2 = spreadCells * spreadCells;
        float run = 0f, least = 0f, most = float.PositiveInfinity;
        bool far = false;
        for (int i = 0; i < a.Count; i++)
        {
            Vector2Int c = a[i];
            float step = 0f;
            if (i > 0)
            {
                int dx = c.x - a[i - 1].x, dy = c.y - a[i - 1].y;
                step = Mathf.Sqrt(dx * dx + dy * dy);
                least -= step;
                most += step;
            }
            if ((c - from).sqrMagnitude <= e2 || (c - to).sqrMagnitude <= e2)
            {
                run = 0f;
                far = false;
                continue;
            }
            bool near = most < sameCells - Sure;
            if (!near && (least <= sameCells + Sure || (!far && least < spreadCells + Sure && most > spreadCells - Sure)))
            {
                float d2 = NearbySquared(c, b);
                // (further than a bucket: only that much is known)
                float d = d2 == float.MaxValue ? float.PositiveInfinity : Mathf.Sqrt(d2);
                least = Mathf.Min(d, lastBuckets.size);
                most = d;
                near = d2 <= near2;
                if (d2 >= spread2) far = true;
            }
            else if (!near && least >= spreadCells + Sure) far = true;
            if (near)
            {
                run = 0f;
                far = false;
                continue;
            }
            run += step;
            if (far && run >= divergeCells) return true;
        }
        return false;
    }

    // Squared distance from a cell to the nearest cell of a route, looked up in buckets as big as bucketCells
    // (anything further than that is "far enough", float.MaxValue)
    class Buckets
    {
        public int size, across, down;
        public int[] start;       // per bucket, where its cells begin in x and y
        public int[] x, y;
    }
    readonly Dictionary<List<Vector2Int>, Buckets> bucketed = new Dictionary<List<Vector2Int>, Buckets>();
    List<Vector2Int> lastRoute;   // the route asked about last, and its buckets
    Buckets lastBuckets;

    Buckets BucketsOf(List<Vector2Int> route, int size)
    {
        var b = new Buckets { size = size, across = width / size + 1, down = height / size + 1 };
        b.start = new int[b.across * b.down + 1];
        b.x = new int[route.Count];
        b.y = new int[route.Count];
        foreach (Vector2Int c in route) b.start[c.y / size * b.across + c.x / size + 1]++;
        for (int i = 1; i < b.start.Length; i++) b.start[i] += b.start[i - 1];
        int[] at = (int[])b.start.Clone();
        foreach (Vector2Int c in route)
        {
            int k = at[c.y / size * b.across + c.x / size]++;
            b.x[k] = c.x;
            b.y[k] = c.y;
        }
        return b;
    }

    float NearbySquared(Vector2Int c, List<Vector2Int> route)
    {
        if (route != lastRoute)
        {
            if (!bucketed.TryGetValue(route, out Buckets made)) bucketed[route] = made = BucketsOf(route, Mathf.Max(1, Mathf.CeilToInt(bucketCells)));
            lastRoute = route;
            lastBuckets = made;
        }
        Buckets b = lastBuckets;
        int bx = c.x / b.size, by = c.y / b.size, best = int.MaxValue;
        int x1 = Mathf.Min(b.across - 1, bx + 1), y1 = Mathf.Min(b.down - 1, by + 1);
        for (int y = Mathf.Max(0, by - 1); y <= y1; y++)
        {
            // (the buckets of a row lie one after the other)
            int until = b.start[y * b.across + x1 + 1];
            for (int k = b.start[y * b.across + Mathf.Max(0, bx - 1)]; k < until; k++)
            {
                int dx = b.x[k] - c.x, dy = b.y[k] - c.y, d = dx * dx + dy * dy;
                if (d < best) best = d;
            }
        }
        return best == int.MaxValue ? float.MaxValue : best;
    }

    // Squared distance from a cell to the nearest cell of a route; stops early once within "enough"
    static int NearestSquared(Vector2Int c, List<Vector2Int> route, int enough)
    {
        int best = int.MaxValue;
        foreach (Vector2Int r in route)
        {
            int dx = r.x - c.x, dy = r.y - c.y;
            int d = dx * dx + dy * dy;
            if (d < best)
            {
                best = d;
                if (best <= enough && enough != int.MaxValue) return best;
            }
        }
        return best;
    }

    // Average sideways position of a route (negative = left of the straight line)
    static float Side(List<Vector2Int> route, Vector2Int from, Vector2 along)
    {
        float sum = 0f;
        foreach (Vector2Int c in route)
        {
            Vector2 v = c - from;
            sum += along.x * v.y - along.y * v.x; // > 0 = left
        }
        return -sum / Mathf.Max(1, route.Count);
    }

    // ---- Fastest times from the start and to the goal ----

    // The fastest times from the start to every cell and from every cell to the goal, and the next cell (search state)
    // on the way back to each. Without tunnels: one Dijkstra each way over the cells. With them: over the states (cell
    // and level); a cell then gets the times of the level it is best passed on, and viaState says which.
    void Trees(Vector2Int from, Vector2Int to, out float[] fromStart, out float[] toGoal, out int[] backToStart, out int[] onToGoal)
    {
        int cellCount = width * height;
        if (levels == null)
        {
            viaState = null;
            fromStart = Rent(spareFloats, cellCount); toGoal = Rent(spareFloats, cellCount);
            backToStart = Rent(spareInts, cellCount); onToGoal = Rent(spareInts, cellCount);
            GraphTree(to, true, toGoal, onToGoal, from.y * width + from.x);
            GraphTree(from, false, fromStart, backToStart, -1, toGoal, Farthest(toGoal[from.y * width + from.x]));
            guide = toGoal;
            guideGoal = to;
            sinceStart = fromStart;
            untilGoal = toGoal;
            untilGoalKnown = Farthest(toGoal[from.y * width + from.x]);
            return;
        }
        float[] forward = Rent(spareFloats, 2 * cellCount), backward = Rent(spareFloats, 2 * cellCount);
        backToStart = Rent(spareInts, 2 * cellCount);
        onToGoal = Rent(spareInts, 2 * cellCount);
        // The start counts as reached on the level the runner stands on there
        int start = from.y * width + from.x;
        if (wayCell[start]) start += levels.StartLevel(from.x + levelOffset.x, from.y + levelOffset.y) * cellCount;
        GraphTree(to, true, backward, onToGoal, start);
        GraphTree(from, false, forward, backToStart, -1, backward, Farthest(backward[start]));
        guide = backward;
        guideGoal = to;
        fromStart = Rent(spareFloats, cellCount);
        toGoal = Rent(spareFloats, cellCount);
        viaState = Rent(spareInts, cellCount);
        for (int i = 0; i < cellCount; i++)
        {
            // A cell that is not part of a tunnel or bridge has only the ground level
            int best = i;
            if (wayCell[i] && forward[i + cellCount] + backward[i + cellCount] < forward[i] + backward[i]) best = i + cellCount;
            fromStart[i] = forward[best];
            toGoal[i] = backward[best];
            viaState[i] = float.IsInfinity(forward[best]) || float.IsInfinity(backward[best]) ? -1 : best;
        }
        // The goal itself: reached on either level
        int goal = to.y * width + to.x;
        int goalState = forward[goal + cellCount] < forward[goal] ? goal + cellCount : goal;
        fromStart[goal] = forward[goalState];
        toGoal[goal] = 0f;
        viaState[goal] = float.IsInfinity(forward[goalState]) ? -1 : goalState;
    }

    // May a runner on (cx, cy) at 'level' step to (nx, ny) (as AStarPathfinder: through the tunnel, not out of its
    // side, and at a diagonal step not slipping past a corner between the levels)? nextLevel: its level there.
    bool LevelStep(int cx, int cy, int level, int nx, int ny, out int nextLevel)
    {
        nextLevel = 0;
        bool diagonal = cx != nx && cy != ny;
        if (!wayCell[cy * width + cx] && !wayCell[ny * width + nx]
            && (!diagonal || (!wayCell[cy * width + nx] && !wayCell[ny * width + cx]))) return true;
        int ox = levelOffset.x, oy = levelOffset.y;
        if (!levels.Step(cx + ox, cy + oy, level, nx + ox, ny + oy, out nextLevel)) return false;
        if (diagonal && (!levels.Step(cx + ox, cy + oy, level, nx + ox, cy + oy, out _) || !levels.Step(cx + ox, cy + oy, level, cx + ox, ny + oy, out _)))
            return false;
        return true;
    }

    // True when a runner can follow the route cell by cell keeping to the levels (always, without tunnels). A route
    // put together from pieces (a shortcut, a new way into the control) can join a tunnel to the road above it.
    bool ValidLevels(List<Vector2Int> route)
    {
        if (levels == null || route == null || route.Count == 0) return true;
        Vector2Int first = route[0];
        int start = wayCell[first.y * width + first.x] ? levels.StartLevel(first.x + levelOffset.x, first.y + levelOffset.y) : 0;
        bool on0 = start == 0, on1 = start == 1;
        for (int i = 1; i < route.Count; i++)
        {
            Vector2Int p = route[i - 1], q = route[i];
            if (Mathf.Abs(p.x - q.x) > 1 || Mathf.Abs(p.y - q.y) > 1) return false;
            bool next0 = false, next1 = false;
            if (on0 && LevelStep(p.x, p.y, 0, q.x, q.y, out int a)) { if (a == 0) next0 = true; else next1 = true; }
            if (on1 && LevelStep(p.x, p.y, 1, q.x, q.y, out int b)) { if (b == 0) next0 = true; else next1 = true; }
            if (!next0 && !next1) return false;
            on0 = next0;
            on1 = next1;
        }
        return true;
    }

    // ---- The window as a graph (2026-12-22, Anders: the extreme courses take too long to make) ----
    // The searches of one leg (two trees over the whole window, then up to a hundred with parts closed off) all asked the
    // same things about the same steps: closed cells, corners, walls, slopes and, near tunnels, the levels. Each step's
    // cost and what it does to the level is worked out once here. A search with parts closed off or slowed down gives
    // each cell a factor (1: as it is, infinite: closed).
    float[] edge;       // cell * 8 + direction: the cost of that step, infinite when it cannot be taken
    byte[] onLevel;     // the same step by level: bit 0 it can be taken from level 0, bit 1 it ends on level 1 then;
                        // bits 2 and 3 the same from level 1. Null without levels
    float[] guide;      // the fastest time from every state to guideGoal with nothing closed (Trees)
    Vector2Int guideGoal;
    // The two trees of the leg (Trees, without levels), for searches between two other places on it (2026-12-30): a cell
    // that lies d nearer the goal, or d further from the start, than another is at least d from it. That says far more than
    // the straight distance over the quickest ground in the window, so those searches look at a few cells round the way
    // instead of a large part of the map. The times to the goal are only right up to untilGoalKnown.
    float[] sinceStart, untilGoal;
    float untilGoalKnown;

    void BuildGraph()
    {
        if (edge != null) return;
        int cellCount = width * height;
        edge = Rent(spareFloats, cellCount * 8);
        float least = float.PositiveInfinity;
        if (levels != null)
        {
            onLevel = Rent(spareBytes, cellCount * 8);
            System.Array.Clear(onLevel, 0, cellCount * 8);
        }
        // The ground of the row a step starts in and the rows below and above it, with a closed cell at each end, and the
        // slopes of the row (2026-12-30: plain rows are read several times quicker than the big two-way tables)
        int across = width + 2;
        float[] below = new float[across], here = new float[across], above = new float[across];
        float[][] rowOf = new float[8][], slopeRow = new float[8][];
        for (int d = 0; d < 8; d++) if (slopes[d] != null) slopeRow[d] = new float[width];
        if (height > 0) System.Buffer.BlockCopy(speed, 0, above, sizeof(float), width * sizeof(float));
        for (int cy = 0; cy < height; cy++)
        {
            float[] spare = below;
            below = here; here = above; above = spare;
            if (cy + 1 < height) System.Buffer.BlockCopy(speed, (cy + 1) * width * sizeof(float), above, sizeof(float), width * sizeof(float));
            else System.Array.Clear(above, 0, across);
            for (int d = 0; d < 8; d++)
            {
                rowOf[d] = DirY[d] < 0 ? below : DirY[d] > 0 ? above : here;
                if (slopes[d] != null)
                    System.Buffer.BlockCopy(slopes[d], ((cy + slopeAt.y) * slopes[d].GetLength(1) + slopeAt.x) * sizeof(float), slopeRow[d], 0, width * sizeof(float));
            }
            for (int cx = 0; cx < width; cx++)
            {
                int at = (cy * width + cx) * 8;
                int walls = steps != null ? steps.BlockedSteps(cx + stepOffset.x, cy + stepOffset.y) : 0;
                for (int d = 0; d < 8; d++)
                {
                    edge[at + d] = float.PositiveInfinity;
                    if ((walls & (1 << d)) != 0) continue;
                    int dx = DirX[d];
                    float[] row = rowOf[d];
                    float cellSpeed = row[cx + 1 + dx];
                    if (cellSpeed <= 0.01f) continue;     // (off the window too)
                    // No cutting a corner past a closed cell (a fence drawn diagonally across the grid), as AStarPathfinder
                    bool diagonal = (d & 1) != 0;
                    if (diagonal && (here[cx + 1 + dx] <= 0.01f || row[cx + 1] <= 0.01f)) continue;
                    float slope = slopeRow[d] != null ? slopeRow[d][cx] : 1f;
                    if (slope <= 0f) continue;
                    if (levels != null)
                    {
                        int nx = cx + dx, ny = cy + DirY[d];
                        int bits = 0;
                        if (LevelStep(cx, cy, 0, nx, ny, out int to0)) bits |= 1 | (to0 << 1);
                        if (LevelStep(cx, cy, 1, nx, ny, out int to1)) bits |= 4 | (to1 << 3);
                        if (bits == 0) continue;
                        onLevel[at + d] = (byte)bits;
                    }
                    float perCell = 1f / cellSpeed / slope;
                    if (perCell < least) least = perCell;
                    edge[at + d] = (diagonal ? 1.414f : 1f) / cellSpeed / slope;
                }
            }
        }
        leastCost = float.IsPositiveInfinity(least) ? 1f : least * 0.9999f;
    }

    // Dijkstra over the graph: the fastest time from the root to every state (a cell, and with levels cell + cellCount on
    // a tunnel or a bridge) or, backwards, from every state to the root (on either level), and the next one on the way.
    // stopState: once it is reached, only what lies within Farthest of its time is searched. rest and limit: a state is
    // left out when its time and rest (the time from there on) are more than limit together.
    void GraphTree(Vector2Int root, bool backwards, float[] cost, int[] next, int stopState = -1, float[] rest = null, float limit = float.PositiveInfinity)
    {
        int cellCount = width * height;
        bool twoLevels = onLevel != null;
        int states = twoLevels ? 2 * cellCount : cellCount;     // (borrowed lists may be longer)
        for (int i = 0; i < states; i++) { cost[i] = float.PositiveInfinity; next[i] = -1; }
        bool[] done = new bool[states];
        int rootCell = root.y * width + root.x;
        float farthest = float.PositiveInfinity;
        StartFiling();
        int first = rootCell;
        if (twoLevels && !backwards && wayCell[rootCell]) first += levels.StartLevel(root.x + levelOffset.x, root.y + levelOffset.y) * cellCount;
        cost[first] = 0f;
        File(first, 0f);
        if (twoLevels && backwards && wayCell[rootCell]) { cost[rootCell + cellCount] = 0f; File(rootCell + cellCount, 0f); }
        while (NextFiled(out int current))
        {
            if (done[current]) continue;
            float so = cost[current];
            if (so > farthest)
            {
                if (filedNow * filedWidth > farthest) break;   // (and all that is left takes longer still)
                continue;
            }
            done[current] = true;
            int level = current >= cellCount ? 1 : 0;
            int cell = current - level * cellCount;
            int cx = cell % width, cy = cell / width;
            if (current == stopState) { farthest = Mathf.Min(farthest, Farthest(so)); stopState = -1; }
            for (int d = 0; d < 8; d++)
            {
                int nx = cx + DirX[d], ny = cy + DirY[d];
                if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                int otherCell = ny * width + nx;
                // Forward current -> other, backwards other -> current (in the opposite direction)
                int step = backwards ? otherCell * 8 + ((d + 4) & 7) : cell * 8 + d;
                float c = edge[step];
                if (c == float.PositiveInfinity) continue;
                if (backwards && speed[ny, nx] <= 0.01f) continue;
                float total = so + c;
                if (!twoLevels)
                {
                    if (done[otherCell] || total > cost[otherCell] || (total == cost[otherCell] && !Sooner(otherCell, so)) || (rest != null && total + rest[otherCell] > limit)) continue;
                    cost[otherCell] = total;
                    next[otherCell] = current;
                    File(otherCell, total);
                    continue;
                }
                int bits = onLevel[step];
                if (!backwards)
                {
                    bits >>= 2 * level;
                    if ((bits & 1) == 0) continue;
                    int other = otherCell + ((bits >> 1) & 1) * cellCount;
                    if (done[other] || total > cost[other] || (total == cost[other] && !Sooner(other, so)) || (rest != null && total + rest[other] > limit)) continue;
                    cost[other] = total;
                    next[other] = current;
                    File(other, total);
                    continue;
                }
                for (int otherLevel = 0; otherLevel <= (wayCell[otherCell] ? 1 : 0); otherLevel++)
                {
                    int b = bits >> (2 * otherLevel);
                    if ((b & 1) == 0 || ((b >> 1) & 1) != level) continue;
                    int other = otherCell + otherLevel * cellCount;
                    if (done[other] || total > cost[other] || (total == cost[other] && !Sooner(other, so))) continue;
                    cost[other] = total;
                    next[other] = current;
                    File(other, total);
                }
            }
        }

        // Two ways exactly as fast: the one whose last cell is passed sooner, whatever order they are found in
        bool Sooner(int state, float so) => next[state] >= 0 && so < cost[next[state]];
    }

    // What GraphTree has still to look at, filed by its time in drawers (2026-12-30: keeping a million cells in perfect order
    // was most of the time of a tree). A drawer is no wider than the shortest step, so nothing filed while a drawer is being
    // emptied belongs in it or before it, and the order within a drawer does not matter.
    int[] drawer = new int[1024];     // per drawer: the last thing put in it (in filed), -1 none
    int[] filedItem = new int[4096], filedBefore = new int[4096];
    int filedCount, filedNow, filedMost, filedOpen;
    float filedWidth;
    const int MostDrawers = 1 << 22;

    void StartFiling()
    {
        filedCount = filedNow = filedOpen = 0;
        filedMost = -1;
        filedWidth = leastCost * 0.99f;
    }

    void File(int item, float cost)
    {
        float at = cost / filedWidth;
        int k = at < MostDrawers ? Mathf.Max(filedNow, (int)at) : MostDrawers;
        if (k >= drawer.Length) System.Array.Resize(ref drawer, Mathf.Max(k + 1, drawer.Length * 2));
        while (filedMost < k) drawer[++filedMost] = -1;
        if (filedCount == filedItem.Length)
        {
            System.Array.Resize(ref filedItem, filedCount * 2);
            System.Array.Resize(ref filedBefore, filedCount * 2);
        }
        filedItem[filedCount] = item;
        filedBefore[filedCount] = drawer[k];
        drawer[k] = filedCount++;
        filedOpen++;
    }

    bool NextFiled(out int item)
    {
        item = -1;
        if (filedOpen == 0) return false;
        while (drawer[filedNow] < 0) filedNow++;
        int k = drawer[filedNow];
        drawer[filedNow] = filedBefore[k];
        item = filedItem[k];
        filedOpen--;
        return true;
    }

    // The longest way (as search cost) that can matter on a leg whose fastest way costs best: the slowest choice there
    // may be (see limit in BlockParts), and some more because its line is made straight
    float Farthest(float best) =>
        (best * MaxSlower * OtherSideSlower + 3f * baseSpeed / Mathf.Max(1e-6f, cellSize * gameSecondsPerSecond)) * 1.15f;

    // The estimate for searches to this goal
    void GuideTo(Vector2Int goal)
    {
        int states = levels != null ? 2 * width * height : width * height;
        guide = Rent(spareFloats, states);
        GraphTree(goal, true, guide, Rent(spareInts, states));
        guideGoal = goal;
    }

    // The fastest path over the graph (A*), each cell's cost times its factor; null when there is none or it costs more
    // than limit. Towards guideGoal the estimate is the fastest time with nothing closed: with cells closed or slowed
    // it can only take longer, so it never overshoots, and the search goes straight to where the way has to turn off.
    List<Vector2Int> GraphPath(Vector2Int start, Vector2Int goal, float[] factor, float limit)
    {
        search++;
        int cellCount = width * height;
        int goalCell = goal.y * width + goal.x;
        bool twoLevels = onLevel != null;
        float[] toGoal = guide != null && goal == guideGoal ? guide : null;
        // The estimate by the leg's own times (sinceStart). It is not known everywhere, so a cell can be reached
        // a quicker way after it was finished: it is then looked at again
        bool byTimes = toGoal == null && untilGoal != null && factor == null;
        float goalUntil = byTimes ? untilGoal[goalCell] : 0f, goalSince = byTimes ? sinceStart[goalCell] : 0f;
        if (goalUntil >= untilGoalKnown) goalUntil = float.PositiveInfinity;
        int first = start.y * width + start.x;
        if (twoLevels && wayCell[first]) first += levels.StartLevel(start.x + levelOffset.x, start.y + levelOffset.y) * cellCount;
        heapCount = 0;
        gScore[first] = 0f;
        cameFrom[first] = -1;
        closed[first] = -search; // negative: seen in this search, not finished
        Push(first, 0f);
        while (heapCount > 0)
        {
            int current = Pop();
            if (closed[current] == search) continue;
            closed[current] = search;
            int level = current >= cellCount ? 1 : 0;
            int cell = current - level * cellCount;
            int cx = cell % width, cy = cell / width;
            if (cell == goalCell)
            {
                List<Vector2Int> path = new List<Vector2Int>();
                for (int c = current; c >= 0; c = cameFrom[c]) { int k = c >= cellCount ? c - cellCount : c; path.Add(new Vector2Int(k % width, k / width)); }
                path.Reverse();
                return path;
            }
            float g = gScore[current];
            for (int d = 0; d < 8; d++)
            {
                float c = edge[cell * 8 + d];
                if (c == float.PositiveInfinity) continue;   // (off the window too)
                int nx = cx + DirX[d], ny = cy + DirY[d];
                int nextCell = ny * width + nx;
                if (factor != null)
                {
                    float f = factor[nextCell];
                    if (f == float.PositiveInfinity) continue;
                    if ((d & 1) != 0 && (factor[cy * width + nx] == float.PositiveInfinity || factor[ny * width + cx] == float.PositiveInfinity)) continue;
                    c *= f;
                }
                int next = nextCell;
                if (twoLevels)
                {
                    int bits = onLevel[cell * 8 + d] >> (2 * level);
                    if ((bits & 1) == 0) continue;
                    next += ((bits >> 1) & 1) * cellCount;
                }
                bool finished = closed[next] == search;
                if (finished && !byTimes) continue;
                float cost = g + c;
                if ((finished || closed[next] == -search) && cost >= gScore[next]) continue;
                float estimate = toGoal != null ? toGoal[next] : Estimate(nx, ny, goal);
                if (byTimes)
                {
                    // (a hundredth less, for the rounding of long sums)
                    float until = untilGoal[next];
                    if (until > untilGoalKnown) until = untilGoalKnown;
                    if (until - goalUntil - 0.01f > estimate) estimate = until - goalUntil - 0.01f;
                    if (goalSince != float.PositiveInfinity && goalSince - sinceStart[next] - 0.01f > estimate) estimate = goalSince - sinceStart[next] - 0.01f;
                }
                if (cost + estimate > limit || estimate == float.PositiveInfinity) continue;
                closed[next] = -search;
                gScore[next] = cost;
                cameFrom[next] = current;
                Push(next, cost + estimate);
            }
        }
        return null;
    }

    // Dijkstra over the whole window: the fastest time from the root to every cell (or, backwards, from every cell
    // to the root), and the next cell on the way back to the root
    void Tree(Vector2Int root, bool backwards, float[] cost, int[] next)
    {
        for (int i = 0; i < cost.Length; i++) { cost[i] = float.PositiveInfinity; next[i] = -1; }
        bool[] done = new bool[cost.Length];
        int rootIndex = root.y * width + root.x;
        cost[rootIndex] = 0f;
        heapCount = 0;
        Push(rootIndex, 0f);
        while (heapCount > 0)
        {
            int current = Pop();
            if (done[current]) continue;
            done[current] = true;
            int cx = current % width, cy = current / width;
            for (int d = 0; d < 8; d++)
            {
                int nx = cx + DirX[d], ny = cy + DirY[d];
                if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                int other = ny * width + nx;
                if (done[other] || speed[ny, nx] <= 0.01f) continue;
                // No cutting a corner past a closed cell (a fence drawn diagonally across the grid), as AStarPathfinder
                if (DirX[d] != 0 && DirY[d] != 0 && (speed[cy, nx] <= 0.01f || speed[ny, cx] <= 0.01f)) continue;
                if (WallBetween(cx, cy, nx, ny)) continue;
                float step = (DirX[d] != 0 && DirY[d] != 0) ? 1.414f : 1f;
                float c;
                if (!backwards)
                {
                    // current -> other
                    float slope = slopes[d] != null ? slopes[d][cy + slopeAt.y, cx + slopeAt.x] : 1f;
                    if (slope <= 0f) continue;
                    c = step / speed[ny, nx] / slope;
                }
                else
                {
                    // other -> current, in the opposite direction
                    int back = (d + 4) % 8;
                    float slope = slopes[back] != null ? slopes[back][ny + slopeAt.y, nx + slopeAt.x] : 1f;
                    if (slope <= 0f) continue;
                    c = step / Mathf.Max(0.01f, speed[cy, cx]) / slope;
                }
                float total = cost[current] + c;
                if (total >= cost[other]) continue;
                cost[other] = total;
                next[other] = current;
                Push(other, total);
            }
        }
    }

    // True when the route, from a bit before the point to a bit after it (together about 'reach' seconds), is the
    // fastest way between those two places. A route that only goes out of its way to pass the point fails this:
    // the fastest way between them cuts the corner. A real route choice passes, as it is fastest all along.
    bool Natural(List<Vector2Int> route, int via, float reach)
    {
        Vector2Int v = new Vector2Int(via % width, via / width);
        int at = route.IndexOf(v);
        if (at < 0) return true;
        int a = at, b = at;
        float own = 0f;
        while (a > 0 && own < reach / 2f) { own += StepCost(route[a - 1], route[a]); a--; }
        float back = own;
        while (b < route.Count - 1 && own - back < reach / 2f) { own += StepCost(route[b], route[b + 1]); b++; }
        if (b - a < 2) return true;
        // (only a way quicker than this one counts, so the search need go no further)
        List<Vector2Int> shortcut = GraphPath(route[a], route[b], null, own);
        if (shortcut == null) return true;
        float fastest = 0f;
        for (int i = 0; i + 1 < shortcut.Count; i++) fastest += StepCost(shortcut[i], shortcut[i + 1]);
        return own <= fastest * LocalSlack + 0.0001f;
    }

    // The cost of one step between two neighbouring cells, as in Tree
    float StepCost(Vector2Int p, Vector2Int q)
    {
        int dx = q.x - p.x, dy = q.y - p.y;
        int d = 0;
        for (int k = 0; k < 8; k++) if (DirX[k] == dx && DirY[k] == dy) { d = k; break; }
        float step = (dx != 0 && dy != 0) ? 1.414f : 1f;
        float slope = slopes[d] != null ? slopes[d][p.y + slopeAt.y, p.x + slopeAt.x] : 1f;
        if (slope <= 0f || speed[q.y, q.x] <= 0.01f) return 1000f;
        return step / speed[q.y, q.x] / slope;
    }

    // The fastest route from the start through a cell to the goal, without loops
    // (With levels the two trees hold search states: a cell on the ground or on a tunnel; viaState says which.)
    List<Vector2Int> Through(int via, int[] backToStart, int[] onToGoal)
    {
        List<Vector2Int> route = new List<Vector2Int>();
        int cellCount = width * height;
        int first = viaState != null ? viaState[via] : via;
        if (first < 0) return route;
        for (int c = first; c >= 0; c = backToStart[c]) { int cell = c % cellCount; route.Add(new Vector2Int(cell % width, cell / width)); }
        route.Reverse();
        for (int c = onToGoal[first]; c >= 0; c = onToGoal[c]) { int cell = c % cellCount; route.Add(new Vector2Int(cell % width, cell / width)); }
        return RemoveLoops(route);
    }

    // Marks the cells round a route
    void Cover(bool[] covered, List<Vector2Int> route, int radius)
    {
        int[] half = Disc(radius);
        for (int i = 0; i < route.Count; i++) FillDisc(covered, true, route[i], i > 0 ? route[i - 1] : route[i], i == 0, radius, half);
    }

    // Sets the cells of a disc round c (Disc: half). Unless it is the first, the disc round 'last' (a cell or so away) is
    // filled already, and only what sticks out of that one is set: along a route that is a thin rim
    void FillDisc<T>(T[] cells, T value, Vector2Int c, Vector2Int last, bool first, int radius, int[] half)
    {
        for (int dy = -radius; dy <= radius; dy++)
        {
            int y = c.y + dy;
            if (y < 0 || y >= height) continue;
            int w = half[dy < 0 ? -dy : dy], row = y * width;
            int x0 = Mathf.Max(0, c.x - w), x1 = Mathf.Min(width - 1, c.x + w);
            int ly = y - last.y;
            if (first || ly < -radius || ly > radius)
            {
                for (int x = x0; x <= x1; x++) cells[row + x] = value;
                continue;
            }
            int lw = half[ly < 0 ? -ly : ly], done0 = last.x - lw, done1 = last.x + lw;
            for (int x = x0; x <= x1 && x < done0; x++) cells[row + x] = value;
            for (int x = Mathf.Max(x0, done1 + 1); x <= x1; x++) cells[row + x] = value;
        }
    }

    // How far a disc of this radius reaches to each side, by the distance up or down from its middle
    static int[] Disc(int radius)
    {
        int[] half = new int[radius + 1];
        for (int dy = 0; dy <= radius; dy++)
        {
            int w = 0;
            while ((w + 1) * (w + 1) + dy * dy <= radius * radius) w++;
            half[dy] = w;
        }
        return half;
    }

    // ---- A* ----

    float[] gScore;
    int[] cameFrom;
    int[] closed;          // the search number a cell was finished in
    int search;
    float[] heapKeys = new float[4096];
    int[] heapItems = new int[4096];
    int heapCount;

    // The fastest path on the window's own grid, or on a changed copy of it (the penalty corridors). The same cost as
    // AStarPathfinder (distance / ground speed / slope), with an estimate that never overshoots.
    List<Vector2Int> Path(Vector2Int start, Vector2Int goal, float[,] grid = null)
    {
        grid = grid ?? speed;
        if (start.x < 0 || start.y < 0 || start.x >= width || start.y >= height) return null;
        if (goal.x < 0 || goal.y < 0 || goal.x >= width || goal.y >= height) return null;
        if (edge != null && grid == speed) return GraphPath(start, goal, null, float.PositiveInfinity);
        if (levels != null) return PathOnLevels(start, goal, grid);
        search++;
        int startIndex = start.y * width + start.x;
        int goalIndex = goal.y * width + goal.x;
        heapCount = 0;
        gScore[startIndex] = 0f;
        cameFrom[startIndex] = -1;
        closed[startIndex] = -search; // negative: seen in this search, not finished
        Push(startIndex, Estimate(start.x, start.y, goal));
        while (heapCount > 0)
        {
            int current = Pop();
            if (closed[current] == search) continue;
            closed[current] = search;
            if (current == goalIndex)
            {
                List<Vector2Int> path = new List<Vector2Int>();
                for (int c = current; c >= 0; c = cameFrom[c]) path.Add(new Vector2Int(c % width, c / width));
                path.Reverse();
                return path;
            }
            int cx = current % width, cy = current / width;
            float g = gScore[current];
            for (int d = 0; d < 8; d++)
            {
                int nx = cx + DirX[d], ny = cy + DirY[d];
                if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                float cellSpeed = grid[ny, nx];
                if (cellSpeed <= 0.01f) continue;
                // No cutting a corner past a closed cell (a fence drawn diagonally across the grid), as AStarPathfinder
                if (DirX[d] != 0 && DirY[d] != 0 && (grid[cy, nx] <= 0.01f || grid[ny, cx] <= 0.01f)) continue;
                if (WallBetween(cx, cy, nx, ny)) continue;
                int next = ny * width + nx;
                if (closed[next] == search) continue;
                float slope = slopes[d] != null ? slopes[d][cy + slopeAt.y, cx + slopeAt.x] : 1f;
                if (slope <= 0f) continue;
                float cost = g + ((DirX[d] != 0 && DirY[d] != 0) ? 1.414f : 1f) / cellSpeed / slope;
                if (closed[next] == -search && cost >= gScore[next]) continue;
                closed[next] = -search;
                gScore[next] = cost;
                cameFrom[next] = current;
                Push(next, cost + Estimate(nx, ny, goal));
            }
        }
        return null;
    }

    // Path, or null when it costs more than limit
    List<Vector2Int> PathWithin(Vector2Int start, Vector2Int goal, float limit) =>
        edge != null ? GraphPath(start, goal, null, limit) : Path(start, goal);

    // Path with the level as part of the search state (TwoLevels), as AStarPathfinder does it
    List<Vector2Int> PathOnLevels(Vector2Int start, Vector2Int goal, float[,] grid)
    {
        search++;
        int cellCount = width * height;
        int startCell = start.y * width + start.x;
        int goalCell = goal.y * width + goal.x;
        int startLevel = wayCell[startCell] ? levels.StartLevel(start.x + levelOffset.x, start.y + levelOffset.y) : 0;
        int startState = startCell + startLevel * cellCount;
        heapCount = 0;
        gScore[startState] = 0f;
        cameFrom[startState] = -1;
        closed[startState] = -search;
        Push(startState, Estimate(start.x, start.y, goal));
        while (heapCount > 0)
        {
            int current = Pop();
            if (closed[current] == search) continue;
            closed[current] = search;
            int level = current >= cellCount ? 1 : 0;
            int cell = current - level * cellCount;
            if (cell == goalCell)
            {
                List<Vector2Int> path = new List<Vector2Int>();
                for (int c = current; c >= 0; c = cameFrom[c]) { int k = c % cellCount; path.Add(new Vector2Int(k % width, k / width)); }
                path.Reverse();
                return path;
            }
            int cx = cell % width, cy = cell / width;
            float g = gScore[current];
            for (int d = 0; d < 8; d++)
            {
                int nx = cx + DirX[d], ny = cy + DirY[d];
                if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                float cellSpeed = grid[ny, nx];
                if (cellSpeed <= 0.01f) continue;
                if (DirX[d] != 0 && DirY[d] != 0 && (grid[cy, nx] <= 0.01f || grid[ny, cx] <= 0.01f)) continue;
                if (WallBetween(cx, cy, nx, ny)) continue;
                if (!LevelStep(cx, cy, level, nx, ny, out int nextLevel)) continue;
                int next = ny * width + nx + nextLevel * cellCount;
                if (closed[next] == search) continue;
                float slope = slopes[d] != null ? slopes[d][cy + slopeAt.y, cx + slopeAt.x] : 1f;
                if (slope <= 0f) continue;
                float cost = g + ((DirX[d] != 0 && DirY[d] != 0) ? 1.414f : 1f) / cellSpeed / slope;
                if (closed[next] == -search && cost >= gScore[next]) continue;
                closed[next] = -search;
                gScore[next] = cost;
                cameFrom[next] = current;
                Push(next, cost + Estimate(nx, ny, goal));
            }
        }
        return null;
    }

    // Octile distance at the fastest speed in the window
    float Estimate(int x, int y, Vector2Int goal)
    {
        int dx = Mathf.Abs(x - goal.x), dy = Mathf.Abs(y - goal.y);
        int small = Mathf.Min(dx, dy), big = Mathf.Max(dx, dy);
        if (leastCost <= 0f) leastCost = LeastCost();
        return (big - small + 1.414f * small) * leastCost;
    }

    void Push(int item, float key)
    {
        if (heapCount == heapKeys.Length)
        {
            System.Array.Resize(ref heapKeys, heapCount * 2);
            System.Array.Resize(ref heapItems, heapCount * 2);
        }
        int i = heapCount++;
        while (i > 0)
        {
            int parent = (i - 1) / 2;
            if (heapKeys[parent] <= key) break;
            heapKeys[i] = heapKeys[parent];
            heapItems[i] = heapItems[parent];
            i = parent;
        }
        heapKeys[i] = key;
        heapItems[i] = item;
    }

    int Pop()
    {
        int result = heapItems[0];
        heapCount--;
        float key = heapKeys[heapCount];
        int item = heapItems[heapCount];
        int i = 0;
        while (true)
        {
            int child = 2 * i + 1;
            if (child >= heapCount) break;
            if (child + 1 < heapCount && heapKeys[child + 1] < heapKeys[child]) child++;
            if (key <= heapKeys[child]) break;
            heapKeys[i] = heapKeys[child];
            heapItems[i] = heapItems[child];
            i = child;
        }
        heapKeys[i] = key;
        heapItems[i] = item;
        return result;
    }

    // ---- Smooth lines ----
    // A* walks from cell to cell in 8 directions, so its routes zigzag. Before timing, each route is made into the line
    // a runner (or a pen) would take: straight wherever a straight line is at least as fast as the cells it replaces
    // and does not cross anything impassable, and with the corners rounded off where the ground allows it.
    // Points are in grid coordinates (cell centres on whole numbers).

    const float LookAheadMeters = 120f;   // longest straight piece tried at once
    // A straight piece may be this much slower than the cells it replaces. In 2 m cells the ground changes from cell to
    // cell (a marsh patch, a lighter green), and nobody zigzags to win half a second, so there a straight line wins
    // over more (FineStraightSlack)
    float straightSlack = 1.01f;
    const float FineStraightSlack = 1.04f;
    const float CornerMeters = 10f;       // corners are rounded over at most this distance on each side
    const float ForestCornerCells = 0.6f;

    List<Vector2> Smooth(List<Vector2Int> cells)
    {
        int n = cells.Count;
        List<Vector2> line = new List<Vector2>();
        if (n < 2)
        {
            foreach (Vector2Int c in cells) line.Add(c);
            return line;
        }
        // Where the runner stands in each cell: its middle, or beside the wall when a wall runs through it
        Vector2[] spot = new Vector2[n];
        for (int i = 0; i < n; i++) spot[i] = SpotIn(cells[i]);
        // The cost along the cell route, from its start
        float[] along = new float[n];
        // How many steps of the cell route touch impassable ground, up to each cell. A route the player drew over
        // such ground (route analysis keeps a line over a lake or a garden as it is) may be made straight over it
        // too, as long as that is no slower; otherwise every wobble of the hand there would stay.
        int[] blockedSteps = new int[n];
        for (int i = 1; i < n; i++)
        {
            along[i] = along[i - 1] + LineCost(spot[i - 1], spot[i], out _);
            // Counted on the grid step itself: the samples of LineCost can pass through a third cell beside a
            // diagonal step and find a wall there that the step does not cross. Then a route found by the search
            // looked as if it went over a wall already, and its straight pieces were let over real walls (ML test,
            // 2026-12-20: routes over walls and fences in the route choice game)
            Vector2Int c0 = cells[i - 1], c1 = cells[i];
            bool stepBlocked = speed[c1.y, c1.x] <= 0.01f
                               || (Mathf.Abs(c1.x - c0.x) <= 1 && Mathf.Abs(c1.y - c0.y) <= 1 && WallBetween(c0.x, c0.y, c1.x, c1.y));
            blockedSteps[i] = blockedSteps[i - 1] + (stepBlocked ? 1 : 0);
        }

        // The level the route is on at each cell (tunnels and bridges): a straight piece never joins two stretches on
        // different levels. Over a tunnel the road above and the way below share cells, so a line straight from the
        // way below to the road above found nothing in its way (ML test, 2026-12-20: from the square under the bridge
        // straight up onto the bridge)
        int[] level = LevelsAlong(cells);

        // Straight pieces, as long as they are no slower than the cells they replace
        int reach = Mathf.Clamp(Mathf.RoundToInt(LookAheadMeters / cellMeters), 8, 80);
        line.Add(spot[0]);
        int at = 0;
        while (at < n - 1)
        {
            int best = at + 1, misses = 0;
            for (int j = at + 2; j < n && j <= at + reach; j++)
            {
                float slowest = (along[j] - along[at]) * straightSlack + 0.0001f;
                bool allowed;
                if (!legalRoute && blockedSteps[j] > blockedSteps[at]) allowed = LineCost(spot[at], spot[j], out _) <= slowest && OneLevel(level, at, j);
                else allowed = OpenStraight(cells[at], cells[j], spot[at], spot[j], slowest) && OneLevel(level, at, j);
                if (allowed) { best = j; misses = 0; }
                else if (++misses > 6) break;
            }
            line.Add(spot[best]);
            at = best;
        }

        // Round the corners: a curve from a bit before each corner to a bit after it, if nothing is in the way
        // (in the forest, with its 10 m cells, at most about half a cell: a runner turns sharply round a corner of a
        // field or a fence there, and the time lost in a sharp turn is small at forest pace)
        float most = forest ? ForestCornerCells : Mathf.Max(1.5f, CornerMeters / cellMeters);
        List<Vector2> round = new List<Vector2> { line[0] };
        for (int k = 1; k < line.Count - 1; k++)
        {
            Vector2 a = line[k - 1], b = line[k], c = line[k + 1];
            Vector2 ab = a - b, cb = c - b;
            float d = Mathf.Min(most, 0.4f * ab.magnitude, 0.4f * cb.magnitude);
            if (d < 0.3f || Vector2.Angle(-ab, cb) < 8f)
            {
                round.Add(b);
                continue;
            }
            List<Vector2> curve = null;
            for (int attempt = 0; attempt < 2 && curve == null; attempt++, d *= 0.5f)
            {
                Vector2 p0 = b + ab.normalized * d, p2 = b + cb.normalized * d;
                List<Vector2> pts = new List<Vector2>();
                for (int s = 0; s <= 6; s++)
                {
                    float t = s / 6f;
                    pts.Add((1 - t) * (1 - t) * p0 + 2 * (1 - t) * t * b + t * t * p2);
                }
                bool clear = true;
                for (int s = 0; s < pts.Count - 1 && clear; s++)
                {
                    LineCost(pts[s], pts[s + 1], out bool blocked, EdgeMargin);
                    if (blocked) clear = false;
                }
                LineCost(round[round.Count - 1], pts[0], out bool blockedIn, EdgeMargin);
                if (clear && !blockedIn) curve = pts;
            }
            if (curve != null) round.AddRange(curve);
            else round.Add(b);
        }
        round.Add(line[line.Count - 1]);
        return round;
    }

    // Whether the straight line between the runner's spots in two cells crosses nothing closed and costs at most this, as
    // LineCost says. A leg's routes share most of their way, so each line is asked about many times: the answers are kept.
    // The walls are only looked at when the line is quick enough (2026-12-23: a quarter of a search's time went to this)
    readonly Dictionary<long, (float cost, bool? open)> straights = new Dictionary<long, (float, bool?)>();

    bool OpenStraight(Vector2Int from, Vector2Int to, Vector2 a, Vector2 b, float slowest)
    {
        long key = ((long)(from.y * width + from.x) << 32) | (uint)(to.y * width + to.x);
        if (!straights.TryGetValue(key, out (float cost, bool? open) line)) straights[key] = line = (OpenCost(a, b), null);
        if (line.cost > slowest) return false;
        if (line.open == null)
        {
            line.open = !(steps != null && CrossesWall(a, b)) && !OverWall(a, b);
            straights[key] = line;
        }
        return line.open.Value;
    }

    // The cost of a straight line as LineCost, without the walls between cells: each cell it goes through once, with the
    // length of the line in it. Infinite when the line touches a closed cell
    float OpenCost(Vector2 a, Vector2 b)
    {
        float abx = b.x - a.x, aby = b.y - a.y, length = Mathf.Sqrt(abx * abx + aby * aby);
        if (length < 0.0001f) return 0f;
        float[,] slope = slopes[Direction(new Vector2(abx, aby))];
        int x = Mathf.RoundToInt(a.x), y = Mathf.RoundToInt(a.y);
        int sx = abx > 0f ? 1 : -1, sy = aby > 0f ? 1 : -1;
        // Where along the line (0 to 1) it goes on to the next column and the next row (cell middles on whole numbers)
        float dx = abx * sx < 1e-6f ? float.PositiveInfinity : 1f / (abx * sx), dy = aby * sy < 1e-6f ? float.PositiveInfinity : 1f / (aby * sy);
        float tx = float.IsPositiveInfinity(dx) ? dx : (x + 0.5f * sx - a.x) * sx * dx, ty = float.IsPositiveInfinity(dy) ? dy : (y + 0.5f * sy - a.y) * sy * dy;
        float cost = 0f, t = 0f;
        while (true)
        {
            float until = tx < ty ? tx : ty;
            if (until > 1f) until = 1f;
            // (a corner only just touched does not count)
            if (until - t > 1e-5f)
            {
                if (x < 0 || y < 0 || x >= width || y >= height) return float.PositiveInfinity;
                float cellSpeed = speed[y, x];
                if (cellSpeed <= 0.01f) return float.PositiveInfinity;
                if (slope != null) cellSpeed *= Mathf.Max(0.05f, slope[y + slopeAt.y, x + slopeAt.x]);
                cost += (until - t) / cellSpeed;
                t = until;
            }
            if (until >= 1f) return cost * length;
            if (tx < ty) { x += sx; tx += dx; }
            else { y += sy; ty += dy; }
        }
    }

    // Where the runner stands in a cell of this window (cell middles on whole numbers)
    Vector2 SpotIn(Vector2Int c) => steps != null ? c + steps.Offset(c.x + stepOffset.x, c.y + stepOffset.y) : (Vector2)c;

    // From this window's coordinates to the walls' (the whole grid, cells spanning x .. x + 1)
    Vector2 OnWalls(Vector2 p) => new Vector2(p.x + stepOffset.x + 0.5f, p.y + stepOffset.y + 0.5f);

    bool OverWall(Vector2 a, Vector2 b) => walls != null && walls.Crosses(OnWalls(a), OnWalls(b));

    // Whether a line that goes from one cell to the next goes over a wall there. Where the walls are known as they are
    // drawn, OverWall says that: the step between the two cells' spots may cross a wall's end that the line passes beside.
    // Then only a step closed for another reason (a tag line tied to a wall, the edge of a level) counts here
    bool ShutBetween(int cx, int cy, int nx, int ny)
    {
        if (!WallBetween(cx, cy, nx, ny)) return false;
        if (walls == null || Mathf.Abs(cx - nx) > 1 || Mathf.Abs(cy - ny) > 1) return true;
        return !OverWall(SpotIn(new Vector2Int(cx, cy)), SpotIn(new Vector2Int(nx, ny)));
    }

    // ---- Soft lines (2026-12-22, Anders: follow exactly how one has to run, softer lines, not so many straight strokes) ----
    // The line of a finished route as a runner takes it: evenly spaced points that are pulled towards the middle of their
    // neighbours again and again, which rounds every bend, and pushed off the walls. A point only moves where the line
    // still crosses no wall and no closed ground, onto ground that is as quick, and at most SoftReachMeters from where it was.
    const float SoftStepCells = 0.5f;
    const int SoftRounds = 36, SoftLastRounds = 10;   // (the last ones without the push from the walls, for an even curve)
    const float SoftReachMeters = 3f;
    const float WallRoomMeters = 1.4f;       // kept to a wall where there is room for it

    List<Vector2> Soften(List<Vector2> line)
    {
        if (walls == null || line == null || line.Count < 3) return line;
        var p = new List<Vector2> { line[0] };
        for (int i = 0; i + 1 < line.Count; i++)
        {
            int pieces = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(line[i], line[i + 1]) / SoftStepCells));
            for (int k = 1; k <= pieces; k++) p.Add(Vector2.Lerp(line[i], line[i + 1], (float)k / pieces));
        }
        int n = p.Count;
        Vector2[] was = p.ToArray();
        float reach2 = (SoftReachMeters / cellMeters) * (SoftReachMeters / cellMeters), room = WallRoomMeters / cellMeters;
        // In a tunnel or on a bridge the line stays as it is
        bool[] still = new bool[n];
        for (int i = 0; i < n; i++) still[i] = i == 0 || i == n - 1 || NearWay(p[i]);
        // Only where something moved in the round before is there anything to do in the next
        int[] movedIn = new int[n];
        for (int round = 0; round < SoftRounds; round++)
        {
            bool moved = false, fresh = round == 0 || round == SoftRounds - SoftLastRounds;
            for (int i = 1; i < n - 1; i++)
            {
                if (still[i] || (!fresh && movedIn[i - 1] < round && movedIn[i] < round && movedIn[i + 1] < round)) continue;
                Vector2 to = (p[i - 1] + p[i + 1]) * 0.25f + p[i] * 0.5f;
                if (round < SoftRounds - SoftLastRounds && walls.Nearest(OnWalls(p[i]), room, out Vector2 wall))
                {
                    Vector2 off = OnWalls(p[i]) - wall;
                    float d = off.magnitude;
                    if (d > 1e-4f) to += off / d * (0.5f * (room - d));
                }
                if ((to - p[i]).sqrMagnitude < 0.0004f || (to - was[i]).sqrMagnitude > reach2) continue;
                int x = Mathf.RoundToInt(to.x), y = Mathf.RoundToInt(to.y), ox = Mathf.RoundToInt(p[i].x), oy = Mathf.RoundToInt(p[i].y);
                if (x < 0 || y < 0 || x >= width || y >= height || speed[y, x] <= 0.01f) continue;
                if (speed[y, x] < speed[oy, ox] * 0.95f) continue;
                LineCost(p[i - 1], to, out bool before);
                LineCost(to, p[i + 1], out bool after);
                if (before || after) continue;
                p[i] = to;
                movedIn[i] = round + 1;
                moved = true;
            }
            if (!moved && round < SoftRounds - SoftLastRounds) round = SoftRounds - SoftLastRounds - 1;
            else if (!moved) break;
        }
        // Points on a straight piece are left out again
        var soft = new List<Vector2> { p[0] };
        int last = 0;
        for (int i = 1; i < n; i++)
        {
            bool straight = i + 1 < n && i + 1 - last <= 16;
            for (int k = last + 1; k <= i && straight; k++) straight = OffLine(p[k], p[last], p[i + 1]) < 0.03f;
            if (straight)
            {
                LineCost(p[last], p[i + 1], out bool blocked);
                if (!blocked) continue;
            }
            soft.Add(p[i]);
            last = i;
        }
        return soft;
    }

    static float OffLine(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float length = ab.magnitude;
        return length < 1e-5f ? Vector2.Distance(p, a) : Mathf.Abs(ab.x * (p.y - a.y) - ab.y * (p.x - a.x)) / length;
    }

    // Whether a cell of a tunnel or a bridge is at the point or next to it
    bool NearWay(Vector2 p)
    {
        if (wayCell == null) return false;
        int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
        for (int y = Mathf.Max(0, cy - 1); y <= cy + 1 && y < height; y++)
            for (int x = Mathf.Max(0, cx - 1); x <= cx + 1 && x < width; x++)
                if (wayCell[y * width + x]) return true;
        return false;
    }

    // The choice with its line soft, and its time and length along that line
    void Soften(RouteChoice choice)
    {
        List<Vector2> soft = Soften(choice.points);
        if (soft == choice.points) return;
        choice.points = soft;
        choice.seconds = Seconds(soft, out choice.sharpestTurn);
        choice.meters = Meters(soft);
    }

    // The level at each cell of a route (0 on the ground, 1 in a tunnel or on a bridge; 2 where either could be), or
    // null when the grid has no tunnels or bridges
    int[] LevelsAlong(List<Vector2Int> route)
    {
        if (levels == null || wayCell == null || route == null || route.Count == 0) return null;
        int[] result = new int[route.Count];
        Vector2Int first = route[0];
        int start = wayCell[first.y * width + first.x] ? levels.StartLevel(first.x + levelOffset.x, first.y + levelOffset.y) : 0;
        bool on0 = start == 0, on1 = start == 1;
        result[0] = start;
        for (int i = 1; i < route.Count; i++)
        {
            Vector2Int p = route[i - 1], q = route[i];
            bool next0 = false, next1 = false;
            if (Mathf.Abs(p.x - q.x) <= 1 && Mathf.Abs(p.y - q.y) <= 1)
            {
                if (on0 && LevelStep(p.x, p.y, 0, q.x, q.y, out int a)) { if (a == 0) next0 = true; else next1 = true; }
                if (on1 && LevelStep(p.x, p.y, 1, q.x, q.y, out int b)) { if (b == 0) next0 = true; else next1 = true; }
            }
            if (!next0 && !next1) { next0 = on0; next1 = on1; }
            on0 = next0;
            on1 = next1;
            result[i] = on0 && on1 ? 2 : on1 ? 1 : 0;
        }
        return result;
    }

    // Whether the route stays on one level from cell a to cell b (always, without tunnels and bridges)
    static bool OneLevel(int[] level, int a, int b)
    {
        if (level == null) return true;
        for (int i = a + 1; i <= b; i++) if (level[i] != level[a]) return false;
        return true;
    }

    // How far (in cells) a rounded corner keeps from impassable ground. A cell is open or blocked as a whole, so a
    // curve that only keeps its points on open cells can still run up to half a cell into a garden or a house where
    // it cuts a corner. With the margin it stays about a third of a cell inside the open cells.
    const float EdgeMargin = 0.35f;

    // The A* cost (distance / ground speed / slope) of a straight line between two points, sampled about every
    // third of a cell; blocked when it touches impassable ground (or comes within margin cells of it)
    float LineCost(Vector2 a, Vector2 b, out bool blocked, float margin = 0f, bool flat = false)
    {
        blocked = false;
        Vector2 ab = b - a;
        float length = ab.magnitude;
        if (length < 0.0001f) return 0f;
        int steps = Mathf.Max(1, Mathf.CeilToInt(length * 3f));
        float step = length / steps;
        int d = Direction(ab);
        float cost = 0f;
        // The samples below are a third of a cell apart and can miss a wall that the line crosses between two of
        // them, near a cell's corner: every cell the line passes through is checked here
        if (steps != null && (CrossesWall(a, b) || OverWall(a, b)))
        {
            blocked = true;
            cost += 1f / BlockedSpeed;
        }
        int px = int.MinValue, py = int.MinValue;
        for (int s = 0; s < steps; s++)
        {
            Vector2 p = a + ab * ((s + 0.5f) / steps);
            int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
            if (x < 0 || y < 0 || x >= width || y >= height) { blocked = true; return float.MaxValue; }
            float cellSpeed = speed[y, x];
            if (cellSpeed <= 0.01f) { blocked = true; cellSpeed = BlockedSpeed; }
            // A line that goes from one cell to the next only through their corners slips through a fence drawn
            // diagonally across the grid (its cells only touch at the corners): that counts as going over it
            else if (px != int.MinValue && ((x != px && y != py && (speed[py, x] <= 0.01f || speed[y, px] <= 0.01f))
                                            || ((x != px || y != py) && ShutBetween(px, py, x, y))))
            {
                blocked = true;
                cellSpeed = BlockedSpeed;
            }
            else if (margin > 0f && !blocked && NearBlocked(p, margin)) blocked = true;
            float slope = !flat && slopes[d] != null ? Mathf.Max(0.05f, slopes[d][y + slopeAt.y, x + slopeAt.x]) : 1f;
            cost += step / cellSpeed / slope;
            px = x;
            py = y;
        }
        return cost;
    }

    // Whether the straight line from a to b crosses a wall line (GridSteps) or enters a closed cell: every cell it passes
    // through, in order (cells are centred on whole numbers, so their edges lie at .5)
    bool CrossesWall(Vector2 a, Vector2 b)
    {
        int x = Mathf.RoundToInt(a.x), y = Mathf.RoundToInt(a.y);
        int ex = Mathf.RoundToInt(b.x), ey = Mathf.RoundToInt(b.y);
        Vector2 ab = b - a;
        int sx = ab.x > 0f ? 1 : -1, sy = ab.y > 0f ? 1 : -1;
        float tx = Mathf.Abs(ab.x) < 1e-6f ? float.MaxValue : ((x + 0.5f * sx) - a.x) / ab.x;
        float ty = Mathf.Abs(ab.y) < 1e-6f ? float.MaxValue : ((y + 0.5f * sy) - a.y) / ab.y;
        float dx = Mathf.Abs(ab.x) < 1e-6f ? float.MaxValue : 1f / Mathf.Abs(ab.x);
        float dy = Mathf.Abs(ab.y) < 1e-6f ? float.MaxValue : 1f / Mathf.Abs(ab.y);
        for (int guard = 0; guard < 4096 && (x != ex || y != ey); guard++)
        {
            int nx = x, ny = y;
            if (Mathf.Abs(tx - ty) < 1e-5f) { nx += sx; ny += sy; tx += dx; ty += dy; }
            else if (tx < ty) { nx += sx; tx += dx; }
            else { ny += sy; ty += dy; }
            if (tx > 1f + dx && ty > 1f + dy) break;
            if (nx < 0 || ny < 0 || nx >= width || ny >= height) return true;
            if (ShutBetween(x, y, nx, ny)) return true;
            x = nx;
            y = ny;
        }
        return false;
    }

    // Whether a blocked (or outside) cell lies within margin cells of the point, along x and y
    bool NearBlocked(Vector2 p, float margin)
    {
        for (int i = 0; i < 4; i++)
        {
            int x = Mathf.RoundToInt(p.x + ((i & 1) == 0 ? -margin : margin));
            int y = Mathf.RoundToInt(p.y + ((i & 2) == 0 ? -margin : margin));
            if (x < 0 || y < 0 || x >= width || y >= height || speed[y, x] <= 0.01f) return true;
        }
        return false;
    }

    // The nearest of the 8 grid directions
    static int Direction(Vector2 v)
    {
        float degrees = 90f - Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;
        int d = Mathf.RoundToInt(degrees / 45f) % 8;
        return d < 0 ? d + 8 : d;
    }

    // ---- Timing ----

    public RouteChoice Evaluate(List<Vector2Int> route)
    {
        route = TrimEnds(route);
        List<Vector2> line = Smooth(route);
        float seconds = Seconds(line, out float sharpest);
        float meters = Meters(line);
        if (Refine(route, line, out List<Vector2> fine, out float fineSeconds, out float fineMeters, out float fineSharpest) && fineSeconds <= seconds * FineWorst)
        {
            line = fine;
            seconds = fineSeconds;
            meters = fineMeters;
            sharpest = fineSharpest;
        }
        return new RouteChoice { cells = route, points = line, seconds = seconds, meters = meters, sharpestTurn = sharpest };
    }

    // A route that is pushed round a corridor, or goes through a far point, can run past a control and come back to
    // it. Near the controls the fastest way in and out is used instead: from where the route first comes close to the
    // control you go to, and to where it last is close to the control you leave.
    List<Vector2Int> TrimEnds(List<Vector2Int> route)
    {
        if (route == null || route.Count < 3) return route;
        Vector2Int from = route[0], to = route[route.Count - 1];
        float straight = Vector2.Distance(from, to);
        float near = Mathf.Max(25f / cellMeters, straight * 0.12f);
        float near2 = near * near;
        int first = -1;
        for (int i = 0; i < route.Count; i++)
        {
            if ((route[i] - to).sqrMagnitude <= near2) { first = i; break; }
        }
        if (first > 0 && first < route.Count - 1)
        {
            List<Vector2Int> end = Path(route[first], to);
            if (end != null)
            {
                List<Vector2Int> joined = new List<Vector2Int>(route.GetRange(0, first));
                joined.AddRange(end);
                if (ValidLevels(joined)) route = joined;
            }
        }
        int last = -1;
        for (int i = route.Count - 1; i >= 0; i--)
        {
            if ((route[i] - from).sqrMagnitude <= near2) { last = i; break; }
        }
        if (last > 0 && last < route.Count - 1)
        {
            List<Vector2Int> start = Path(from, route[last]);
            if (start != null)
            {
                start.RemoveAt(start.Count - 1);
                start.AddRange(route.GetRange(last, route.Count - last));
                if (ValidLevels(start)) route = start;
            }
        }
        return RemoveLoops(route);
    }

    float Meters(List<Vector2> line)
    {
        float m = 0f;
        for (int i = 0; i < line.Count - 1; i++) m += Vector2.Distance(line[i], line[i + 1]);
        return m * cellMeters;
    }

    // The race time of the speed-100 runner on a line: distance / (base speed x ground x slope) along it, plus the
    // time lost in each turn (AgentMovement slows down to TurnSpeedShare at the corner and then accelerates again at
    // TurnAcceleration: that costs v/(2a) x (1 - share)² seconds)
    public float Seconds(List<Vector2> line, out float sharpest)
    {
        sharpest = 0f;
        if (line == null || line.Count < 2 || baseSpeed <= 0f) return 0f;
        float cost = 0f;
        for (int i = 0; i < line.Count - 1; i++) cost += LineCost(line[i], line[i + 1], out _);
        float real = cost * cellSize / baseSpeed;

        // Points about one cell apart, with the runner's speed at each, for the turns
        List<Vector2> pts = new List<Vector2>();
        List<float> v = new List<float>();
        for (int i = 0; i < line.Count - 1; i++)
        {
            Vector2 ab = line[i + 1] - line[i];
            int steps = Mathf.Max(1, Mathf.CeilToInt(ab.magnitude));
            int d = Direction(ab);
            for (int s = 0; s < steps; s++)
            {
                Vector2 p = line[i] + ab * ((float)s / steps);
                int x = Mathf.Clamp(Mathf.RoundToInt(p.x), 0, width - 1), y = Mathf.Clamp(Mathf.RoundToInt(p.y), 0, height - 1);
                float slope = slopes[d] != null ? Mathf.Max(0.05f, slopes[d][y + slopeAt.y, x + slopeAt.x]) : 1f;
                pts.Add(p);
                v.Add(baseSpeed * Mathf.Max(0.05f, speed[y, x]) * slope);
            }
        }
        pts.Add(line[line.Count - 1]);
        v.Add(v[v.Count - 1]);

        // The turns, measured as AgentMovement.ComputeTurns does: direction in and out over about 20 m, and only
        // the sharpest point of each corner counts
        int n = pts.Count;
        int k = Mathf.Max(1, Mathf.RoundToInt(TurnWindowMeters / Mathf.Max(0.5f, cellMeters)));
        float nearControl = Mathf.Max(40f / cellMeters, Vector2.Distance(pts[0], pts[n - 1]) * 0.15f);
        float[] angle = new float[n];
        for (int i = 1; i < n - 1; i++)
        {
            Vector2 into = pts[i] - pts[Mathf.Max(0, i - k)];
            Vector2 outOf = pts[Mathf.Min(n - 1, i + k)] - pts[i];
            angle[i] = into.sqrMagnitude > 0.0001f && outOf.sqrMagnitude > 0.0001f ? Vector2.Angle(into, outOf) : 0f;
        }
        for (int i = 1; i < n - 1; i++)
        {
            // Coming in to a control from the side or leaving it back the way you came is fine
            if ((pts[i] - pts[0]).magnitude > nearControl && (pts[i] - pts[n - 1]).magnitude > nearControl) sharpest = Mathf.Max(sharpest, angle[i]);
            if (angle[i] <= 30f) continue;
            bool top = true;
            for (int j = Mathf.Max(0, i - k); j <= Mathf.Min(n - 1, i + k) && top; j++)
            {
                if (angle[j] > angle[i] || (angle[j] == angle[i] && j < i)) top = false;
            }
            if (!top) continue;
            float lost = 1f - AgentMovement.TurnSpeedShare(angle[i]);
            real += v[i] / (2f * TurnAcceleration) * lost * lost;
        }
        return real * gameSecondsPerSecond;
    }
}
