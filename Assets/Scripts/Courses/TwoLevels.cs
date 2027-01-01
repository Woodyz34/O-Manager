using System.Collections.Generic;
using UnityEngine;

// Two levels on a one-level grid (2026-11-16): tunnels under a road, bridges over a path (Tunnels.cs finds them).
//
// Each tunnel or bridge is a "way". Its own cells are the ones only it has (under the fence or the wall, over the
// water); its shared cells are the ones where it crosses ground that can be run on at the other level (the road over
// the tunnel). A runner is on the ground (level 0) or on a way (level 1):
//  - onto a way's own cells only from beyond its ends, and then the runner is on the way;
//  - on the way it stays on it (over its shared cells too) and leaves it only beyond its ends;
//  - from the ground onto shared cells is fine (the road over the tunnel), but not on into the way's own cells.
// So the road can be run along over the tunnel, the tunnel straight through under it, and nobody turns from one to
// the other. AStarPathfinder searches with the level, and ManualPathDrawer checks the drawn line with the same rules.
public class TwoLevels
{
    public readonly int rows, cols;

    class Way
    {
        public Vector2 from, dir;   // the middle line, in cells (cell (x, y) has its centre at x + 0.5, y + 0.5)
        public float lengthSq;
        public float lo = float.MaxValue, hi = float.MinValue;   // where along it (0..1) its own cells are
        public float margin;
        public bool strict;         // closed at its ends by multi-level tags
        public bool under;          // a tunnel: the ground it shares its cells with lies over it (a bridge: under it)
        public bool bridge;         // under a bridge drawn with triangles: the top is the bridge's deck, one storey up
        public float endZone;       // a strict way's ends: this far along (0..1) from its first and last own cell
        public Vector2 side;        // across it, one cell long
        public float half;          // how far its cells reach out to its sides from the middle line (cells)
        // Out to the side of the way, past its cells: beside its mouth, not in front of it
        public bool Within(int x, int y)
        {
            float t = Along(x, y);
            return t >= lo && t <= hi && !Lateral(x, y);
        }
        public bool Lateral(int x, int y) => Mathf.Abs(Vector2.Dot(new Vector2(x + 0.5f, y + 0.5f) - from, side)) > half + 0.5f;
        public float Along(int x, int y) => Vector2.Dot(new Vector2(x + 0.5f, y + 0.5f) - from, dir) / lengthSq;
        public float floorLo = float.NaN, floorHi = float.NaN;   // the ground's height right outside each end (SetGround)
        public bool HighEnd(int x, int y) => Along(x, y) > (lo + hi) * 0.5f;
        public bool NearEnd(int x, int y)
        {
            float t = Along(x, y), two = 2f / Mathf.Sqrt(lengthSq);
            return t <= lo + two || t >= hi - two;
        }
        // At or past an end: from the first or last row of its own cells (so a line drawn in at a slant, or a
        // runner stepping in from the side of the mouth, gets in), not from the middle where the other level is
        public bool Beyond(int x, int y)
        {
            float t = Along(x, y);
            return t <= lo + margin || t >= hi - margin;
        }
        // At one of a tagged tunnel's ends, its mouth: beyond its first or last own cells or level with them
        public bool AtEnd(int x, int y)
        {
            float t = Along(x, y);
            return t <= lo + endZone || t >= hi - endZone;
        }
        // A step out of (or in at) a strict way's mouth: mostly along the way, outwards at the end it is at (or
        // inwards), never out sideways past the tag line onto the ground beside the mouth (2026-12-21, Anders on the
        // ML test bridge: routes came out of the tunnel's mouth below sideways onto the deck above, between the tag
        // and the wall)
        public bool Endwise(int fx, int fy, int tx, int ty, bool outwards)
        {
            Vector2 step = new Vector2(tx - fx, ty - fy).normalized;
            float d = Vector2.Dot(step, dir.normalized);
            bool hiEnd = Along(outwards ? fx : tx, outwards ? fy : ty) > (lo + hi) * 0.5f;
            if (!outwards) d = -d;
            return hiEnd ? d >= EndwiseCos : d <= -EndwiseCos;
        }
        const float EndwiseCos = 0.5f;
    }

    readonly List<Way> ways = new List<Way>();
    readonly Dictionary<int, int> wayOf = new Dictionary<int, int>();   // cell -> way number
    readonly HashSet<int> own = new HashSet<int>();                     // cells only the way has
    // A tagged way's own cells that are also the ground on top (the tag line at a road's edge over a passage) and its
    // shared cells that are not (a house over the passage): see Tunnels.Open
    readonly HashSet<int> roofOpen = new HashSet<int>();
    readonly HashSet<int> roofShut = new HashSet<int>();
    // A roofOpen cell a tag line runs through: a point on the line and the way across it towards the way's middle
    readonly Dictionary<int, (Vector2, Vector2)> roofEdge = new Dictionary<int, (Vector2, Vector2)>();
    // Steps through a wall over a way, opened for the way's runners below only
    readonly HashSet<long> underOnly = new HashSet<long>();
    long StepKey(int a, int b) => a < b ? (long)a * rows * cols + b : (long)b * rows * cols + a;

    public TwoLevels(int rows, int cols)
    {
        this.rows = rows;
        this.cols = cols;
    }

    public bool Any => ways.Count > 0 || halls.Count > 0;

    // An underpass hall (2026-12-08, Anders on Bergen: "när du är i en tunnel ska du bara kunna rita under tunneln ...
    // du ska kunna rita rätt igenom ut på andra sidan"): a ring of dashed arcs round an open floor under a junction,
    // the gaps between the arcs its entrances (Tunnels.FindHalls). Every cell whose middle is inside the ring has two
    // levels: the hall's floor (1) and the street over it (0). Through an entrance a line goes in on the floor, moves
    // anywhere in the hall on it and comes out only through an entrance, never over an arc (its dotted outline); on
    // the street it crosses the ring anywhere over the arcs, but never down through an entrance.
    class Hall
    {
        public Vector2[] ring;                       // the outline, closed (cell coordinates)
        public List<Vector2[]> arcs = new List<Vector2[]>();
        public List<Vector2[]> gaps = new List<Vector2[]>();   // each entrance straight across: two points
        // A tunnel (two walls, a mouth at each end): its roof may be left at its ends too, onto the ground beyond the
        // mouth (2026-12-10, Anders: one model for every covered way, the roof left wherever the ground is level with
        // it; the 3D world stops a runner where the mouth is cut down below the street)
        public bool tube;
        public bool raised;     // a floor under a raised part (RunTownFloors.Under): on top the walls round it stand as they are
        public List<Vector2[]> free;    // (the sides on top one runs on over: to stairs, a bridge, the yard beside; its walls and railings stop all others)
        public float top = float.NaN;   // such a part's height, where the map has heights (SetGround)

        // Is the edge nearest p an entrance (else an arc)?
        public bool AtGap(Vector2 p)
        {
            float best = float.MaxValue;
            bool gap = false;
            foreach (Vector2[] g in gaps)
            {
                float d = DistSeg(p, g[0], g[1]);
                if (d < best) { best = d; gap = true; }
            }
            foreach (Vector2[] a in arcs)
                for (int i = 0; i + 1 < a.Length; i++)
                {
                    float d = DistSeg(p, a[i], a[i + 1]);
                    if (d < best) { best = d; gap = false; }
                }
            return gap;
        }

        // Does the step go over the edge at an entrance? A raised part's openings and stairs lie corner to corner, so there
        // it is what the step really crosses (a step off the deck cut the corner of its stairs down into the garage's mouth)
        public bool Through(Vector2 from, Vector2 to)
        {
            if (raised)
            {
                foreach (Vector2[] g in gaps) if (WallLines.Cross(from, to, g[0], g[1], out _)) return true;
                foreach (Vector2[] a in arcs)
                    for (int i = 0; i + 1 < a.Length; i++) if (WallLines.Cross(from, to, a[i], a[i + 1], out _)) return false;
            }
            return AtGap((from + to) / 2f);
        }

        // On top of a raised part: out over its edge only where it goes on
        public bool OverFree(Vector2 from, Vector2 to)
        {
            if (!raised || free == null) return true;
            foreach (Vector2[] s in free)
                for (int i = 0; i + 1 < s.Length; i++) if (WallLines.Cross(from, to, s[i], s[i + 1], out _)) return true;
            return false;
        }

        static float DistSeg(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector2.Distance(p, a + ab * t);
        }
    }

    readonly List<Hall> halls = new List<Hall>();
    readonly Dictionary<int, int> hallOf = new Dictionary<int, int>();   // cell -> hall number

    // arcs: the hall's arcs in order round it, each the way round (cell coordinates); the entrances are the gaps
    // between one arc's end and the next one's start
    public void AddHall(List<Vector2[]> arcs, bool raised = false, List<Vector2[]> free = null)
    {
        if (arcs == null || arcs.Count < 1) return;   // one wall round: a room with one entrance
        var hall = new Hall { raised = raised, free = free };
        var ring = new List<Vector2>();
        for (int i = 0; i < arcs.Count; i++)
        {
            Vector2[] a = arcs[i];
            hall.arcs.Add(a);
            ring.AddRange(a);
            Vector2[] next = arcs[(i + 1) % arcs.Count];
            hall.gaps.Add(new[] { a[a.Length - 1], next[0] });
        }
        hall.ring = ring.ToArray();
        hall.tube = arcs.Count == 2 && !raised;
        int number = halls.Count;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (Vector2 p in hall.ring) { x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y); }
        int added = 0;
        for (int y = Mathf.Max(0, Mathf.FloorToInt(y0)); y <= Mathf.Min(rows - 1, Mathf.CeilToInt(y1)); y++)
            for (int x = Mathf.Max(0, Mathf.FloorToInt(x0)); x <= Mathf.Min(cols - 1, Mathf.CeilToInt(x1)); x++)
            {
                if (!InRing(hall.ring, new Vector2(x + 0.5f, y + 0.5f))) continue;
                int key = y * cols + x;
                if (hallOf.ContainsKey(key)) continue;
                hallOf[key] = number;
                added++;
            }
        if (added > 0) halls.Add(hall);
    }

    static bool InRing(Vector2[] ring, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            Vector2 a = ring[i], b = ring[j];
            if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }

    public int HallCount => halls.Count;

    // Every cell of the underpass halls (y * cols + x)
    public IEnumerable<int> HallCells => hallOf.Keys;

    // Cells of a hall closed on the street only: an out-of-bounds area drawn over the hall (purple, ISSprOM 709 or 520
    // over 512.3) forbids its top, and the floor under it is run on (2026-12-10, Anders on the ML test map). Only the
    // floor (level 1) steps onto them.
    readonly HashSet<int> floorOnly = new HashSet<int>();
    public void FloorOnly(int key) { if (hallOf.ContainsKey(key)) floorOnly.Add(key); }
    public bool IsFloorOnly(int x, int y) => floorOnly.Contains(y * cols + x);
    // Inside such a floor's outline
    public bool InRaised(int key) => hallOf.TryGetValue(key, out int h) && halls[h].raised;
    public bool InHall(int x, int y) => hallOf.ContainsKey(y * cols + x);
    bool Upper(int toKey, int next, bool ok) => ok && !(next == 0 && floorOnly.Contains(toKey));

    // The grids loaded so far that have tunnels or bridges, by size: a pathfinder only has a copy of the speeds, so
    // it finds its levels by the size of its grid (two maps of exactly the same size would share them)
    static readonly List<TwoLevels> known = new List<TwoLevels>();

    public static void Register(TwoLevels levels)
    {
        lock (known)   // asked for by searches on other threads
        {
            known.RemoveAll(l => l.rows == levels.rows && l.cols == levels.cols);
            if (levels.Any) known.Add(levels);
        }
    }

    public static TwoLevels For(int rows, int cols)
    {
        lock (known)
        {
            foreach (TwoLevels l in known) if (l.rows == rows && l.cols == cols) return l;
        }
        return null;
    }

    // strict (a tunnel closed at its ends by multi-level tags, 2026-11-25): in and out only from beyond the tags,
    // half a cell clear of them, never from beside the mouth (a corner cut from the road above into the tunnel)
    public void Add(Vector2 from, Vector2 to, List<Vector2Int> ownCells, List<Vector2Int> sharedCells, bool strict = false,
        List<Vector2Int> roofOpenCells = null, List<Vector2Int> roofShutCells = null, List<(Vector2Int, Vector2Int)> underOnlySteps = null,
        List<(Vector2Int cell, Vector2 at, Vector2 inward)> roofEdgeLines = null, bool under = false, bool bridge = false)
    {
        Way way = new Way { from = from, dir = to - from, under = under, bridge = bridge };
        way.lengthSq = Mathf.Max(0.01f, way.dir.sqrMagnitude);
        way.side = new Vector2(-way.dir.y, way.dir.x) / Mathf.Sqrt(way.lengthSq);
        foreach (Vector2Int c in ownCells) way.half = Mathf.Max(way.half, Mathf.Abs(Vector2.Dot(new Vector2(c.x + 0.5f, c.y + 0.5f) - from, way.side)));
        foreach (Vector2Int c in sharedCells) way.half = Mathf.Max(way.half, Mathf.Abs(Vector2.Dot(new Vector2(c.x + 0.5f, c.y + 0.5f) - from, way.side)));
        way.margin = (strict ? -0.5f : 0.35f) / Mathf.Sqrt(way.lengthSq);
        way.strict = strict;
        way.endZone = 0.6f / Mathf.Sqrt(way.lengthSq);
        int number = ways.Count;
        foreach (Vector2Int c in ownCells)
        {
            int key = c.y * cols + c.x;
            if (wayOf.ContainsKey(key)) continue;
            wayOf[key] = number;
            own.Add(key);
            float t = way.Along(c.x, c.y);
            way.lo = Mathf.Min(way.lo, t);
            way.hi = Mathf.Max(way.hi, t);
        }
        if (way.hi < way.lo) return;
        ways.Add(way);
        // Shared only where the way goes over or under something: between its first and last own cell
        foreach (Vector2Int c in sharedCells)
        {
            int key = c.y * cols + c.x;
            if (wayOf.ContainsKey(key)) continue;
            float t = way.Along(c.x, c.y);
            if (t < way.lo || t > way.hi) continue;
            wayOf[key] = number;
        }
        if (roofOpenCells != null)
            foreach (Vector2Int c in roofOpenCells) { int key = c.y * cols + c.x; if (wayOf.TryGetValue(key, out int w) && w == number && own.Contains(key)) roofOpen.Add(key); }
        if (roofShutCells != null)
            foreach (Vector2Int c in roofShutCells) { int key = c.y * cols + c.x; if (wayOf.TryGetValue(key, out int w) && w == number && !own.Contains(key)) roofShut.Add(key); }
        if (underOnlySteps != null)
            foreach ((Vector2Int a, Vector2Int b) in underOnlySteps) underOnly.Add(StepKey(a.y * cols + a.x, b.y * cols + b.x));
        if (roofEdgeLines != null)
            foreach ((Vector2Int c, Vector2 at, Vector2 inward) in roofEdgeLines) { int key = c.y * cols + c.x; if (roofOpen.Contains(key)) roofEdge[key] = (at, inward); }
    }

    // On top, a step on or off such a cell keeps to the way's side of the tag line through it: the cell next to it
    // must not lie out past the line (a quarter cell of slack for cells along it)
    bool InsideEdge(int key, int x, int y)
    {
        if (!roofEdge.TryGetValue(key, out (Vector2 at, Vector2 inward) e)) return true;
        return Vector2.Dot(new Vector2(x + 0.5f, y + 0.5f) - e.at, e.inward) >= -0.25f;
    }

    // Is there ground on top of this cell of a way a runner can be on (the road over a tunnel, the path under a bridge)?
    bool Top(int key) => own.Contains(key) ? roofOpen.Contains(key) : !roofShut.Contains(key);

    // The same for a cell anywhere: true only on a tunnel's or a bridge's cell with ground on top (not in a hall, where a
    // control may stand on the floor as well as on the street)
    public bool TopOpen(int x, int y) => x >= 0 && y >= 0 && x < cols && y < rows && wayOf.ContainsKey(y * cols + x)
        && !hallOf.ContainsKey(y * cols + x) && Top(y * cols + x);

    // On the road over a tunnel (not a hall): who stands here, and nothing else is known, stands on top (StartLevel 0)
    public bool RoadOver(int x, int y) => TopOpen(x, y) && ways[wayOf[y * cols + x]].under;

    // A cell of a tunnel or a bridge (its own cells or the ones it shares with the ground above or below)
    public bool IsWay(int x, int y) => x >= 0 && y >= 0 && x < cols && y < rows && (wayOf.ContainsKey(y * cols + x) || hallOf.ContainsKey(y * cols + x));

    // The level a runner standing on this cell is on, when nothing else is known
    public int StartLevel(int x, int y) => own.Contains(y * cols + x) || floorOnly.Contains(y * cols + x) ? 1 : 0;

    // May a runner on (fx, fy) at level 'level' step to (tx, ty)? 'next' is its level there.
    public bool Step(int fx, int fy, int level, int tx, int ty, out int next)
    {
        // A diagonal step past a way's corner or between two of its own cells on a slanting line (a tag line of cells
        // touching at their corners) must be one that could be taken as two straight steps, one way round or the
        // other (2026-12-04, Anders: from the road on the upper level a line was drawn out of the tunnel's mouth below,
        // slipping diagonally between the cells of the tag line)
        if (fx != tx && fy != ty && (IsWay(fx, fy) || IsWay(tx, ty) || IsWay(tx, fy) || IsWay(fx, ty)))
        {
            // Through a wall over the tunnel: only for who is in the tunnel (2026-12-26, Anders on ML test at 3031,1642: from
            // the street a line went aslant through the wall, past its corner, onto the terrace behind it; only the
            // straight steps were checked)
            int fromKey = fy * cols + fx;
            if (level == 0 && underOnly.Contains(StepKey(fromKey, ty * cols + tx)) && (!own.Contains(fromKey) || roofOpen.Contains(fromKey)))
            {
                next = 0;
                return false;
            }
            if (StepOne(fx, fy, level, tx, fy, out int mid1) && StepOne(tx, fy, mid1, tx, ty, out next) && HeightsMeet(fx, fy, level, tx, ty, next) && !SlipsInHall(fx, fy, level, tx, ty, next)) return true;
            if (StepOne(fx, fy, level, fx, ty, out int mid2) && StepOne(fx, ty, mid2, tx, ty, out next) && HeightsMeet(fx, fy, level, tx, ty, next) && !SlipsInHall(fx, fy, level, tx, ty, next)) return true;
            next = 0;
            return false;
        }
        return StepOne(fx, fy, level, tx, ty, out next);
    }

    // From the roof of an underpass down onto its floor (or up) in one diagonal step past the corner of its mouth: out
    // of the hall and in again without ever standing outside it. The runners' own best way took it, the pen could not
    // follow (2026-12-31, test races on ML test).
    bool SlipsInHall(int fx, int fy, int level, int tx, int ty, int next) =>
        next != level && hallOf.TryGetValue(fy * cols + fx, out int a) && hallOf.TryGetValue(ty * cols + tx, out int b) && a == b;

    bool StepOne(int fx, int fy, int level, int tx, int ty, out int next) =>
        StepByWay(fx, fy, level, tx, ty, out next) && HeightsMeet(fx, fy, level, tx, ty, next);

    // ---- The ground's height at the ends of the ways (2026-12-27) ----
    // Anders on the ML test map: "you come from below, go up in the tunnel and are up on the little bridge over it; you
    // should have to take the stairs." The mouth of a tunnel is cut into a bank: beside the opening, one cell away, the
    // ground is as high as the bridge. A line went out of the mouth aslant onto that bank and back over the tunnel. So,
    // where the map has heights, nobody goes out of (or into) a way onto ground much higher than the floor at that
    // end, and nobody steps from the ground before the mouth straight up onto what lies over it.
    float[,] ground;
    float cellMeters;
    const float MostStep = 1.5f;      // metres up or down in one step, steep stairs with some to spare

    const float MostBank = 1.75f;      // the same beside a mouth, straight to the next cell

    // Called when every way is added. open: the cells that can be run on (speed)
    public void SetGround(float[,] heights, float[,] open, float cell)
    {
        ground = null;
        if (cell >= 5f) return;   // forest maps: a cell is a slope long, not a step
        if (heights == null || heights.GetLength(0) != rows || heights.GetLength(1) != cols) return;
        cellMeters = cell;
        foreach (Way w in ways) w.floorLo = w.floorHi = float.NaN;
        ground = heights;
        foreach (Way w in ways)
        {
            w.floorLo = Before(w, w.lo, -1f, open);
            w.floorHi = Before(w, w.hi, 1f, open);
        }
        // An end where that would shut every way out gets the lowest ground a runner can go out onto there
        GridSteps steps = GridSteps.For(rows, cols);
        var lowest = new Dictionary<int, float>();
        var fine = new HashSet<int>();
        var walled = new Dictionary<int, List<(int x, int y, int dx, int dy)>>();   // steps straight out with a wall in the way
        foreach (KeyValuePair<int, int> at in wayOf)
        {
            Way w = ways[at.Value];
            int x = at.Key % cols, y = at.Key / cols;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if ((dx == 0 && dy == 0) || nx < 0 || ny < 0 || nx >= cols || ny >= rows || open[ny, nx] <= 0.01f) continue;
                    if (wayOf.ContainsKey(ny * cols + nx) || float.IsNaN(heights[ny, nx])) continue;
                    if (dx != 0 && dy != 0 && (open[y, nx] <= 0.01f || open[ny, x] <= 0.01f)) continue;   // no corners cut
                    if (!OutOf(at.Value, x, y, nx, ny)) continue;
                    int end = at.Value * 2 + (w.HighEnd(nx, ny) ? 1 : 0);
                    if (steps != null && steps.Blocked(x, y, dx, dy))
                    {
                        if ((dx != 0 && dy != 0) || !own.Contains(at.Key)) continue;
                        if (!walled.TryGetValue(end, out var list)) walled[end] = list = new List<(int, int, int, int)>();
                        list.Add((x, y, dx, dy));
                        continue;
                    }
                    if (!float.IsNaN(end % 2 == 1 ? w.floorHi : w.floorLo) && HeightsMeet(x, y, 1, nx, ny, 0)) fine.Add(end);
                    if (!lowest.TryGetValue(end, out float h) || heights[ny, nx] < h) lowest[end] = heights[ny, nx];
                }
        }
        // A mouth in a terrace's wall (ML test 2867,1522), the only ways out up on the bank beside it: out through the wall
        foreach (KeyValuePair<int, List<(int x, int y, int dx, int dy)>> l in walled)
        {
            if (fine.Contains(l.Key)) continue;
            float low = float.MaxValue;
            foreach (var s in l.Value) low = Mathf.Min(low, heights[s.y + s.dy, s.x + s.dx]);
            if (lowest.TryGetValue(l.Key, out float other) && other - low <= MostStep) continue;
            foreach (var s in l.Value)
                if (heights[s.y + s.dy, s.x + s.dx] - low <= MostStep) steps.Open(s.x, s.y, s.dx, s.dy);
            lowest[l.Key] = low;
        }
        foreach (KeyValuePair<int, float> l in lowest)
        {
            if (fine.Contains(l.Key)) continue;
            if (l.Key % 2 == 1) ways[l.Key / 2].floorHi = l.Value;
            else ways[l.Key / 2].floorLo = l.Value;
        }
        if (steps == null) return;
        for (int q = 0; q < halls.Count; q++)
        {
            if (!halls[q].raised) continue;
            var tops = new List<float>();
            foreach (KeyValuePair<int, int> at in hallOf)
                if (at.Value == q && !float.IsNaN(heights[at.Key / cols, at.Key % cols])) tops.Add(heights[at.Key / cols, at.Key % cols]);
            tops.Sort();
            if (tops.Count > 0) halls[q].top = tops[tops.Count / 2];
        }
        // Beside a raised part with a floor under it (RunTownFloors.Under): nobody steps off its stairs sideways, past the end
        // of their wall, a floor down
        // (those cells are left to this rule: the one below, for a bank beside a tunnel's mouth, would close the stairs)
        var nearRaised = new HashSet<int>();
        foreach (KeyValuePair<int, int> at in hallOf)
        {
            if (!halls[at.Value].raised) continue;
            int cx = at.Key % cols, cy = at.Key / cols;
            for (int y = Mathf.Max(1, cy - 2); y <= Mathf.Min(rows - 2, cy + 2); y++)
                for (int x = Mathf.Max(1, cx - 2); x <= Mathf.Min(cols - 2, cx + 2); x++)
                {
                    nearRaised.Add(y * cols + x);
                    if (hallOf.ContainsKey(y * cols + x) || wayOf.ContainsKey(y * cols + x)) continue;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int to = (y + dy) * cols + x + dx;
                            if ((dx == 0 && dy == 0) || hallOf.ContainsKey(to) || wayOf.ContainsKey(to)) continue;
                            if (Mathf.Abs(heights[y + dy, x + dx] - heights[y, x]) > (dx != 0 && dy != 0 ? 3.3f : 2.7f)) steps.Block(x, y, dx, dy);
                        }
                }
        }
        // The bank or the wall right beside a mouth: nobody climbs it in one step from the ground before the mouth
        foreach (Way w in ways)
            foreach (bool high in new[] { false, true })
            {
                Vector2 at = w.from + w.dir * (high ? w.hi : w.lo);
                float floor = high ? w.floorHi : w.floorLo;
                if (float.IsNaN(floor)) continue;
                int reach = Mathf.CeilToInt(w.half) + 4, cx = Mathf.FloorToInt(at.x), cy = Mathf.FloorToInt(at.y);
                for (int y = Mathf.Max(1, cy - reach); y <= Mathf.Min(rows - 2, cy + reach); y++)
                    for (int x = Mathf.Max(1, cx - reach); x <= Mathf.Min(cols - 2, cx + reach); x++)
                    {
                        if (wayOf.ContainsKey(y * cols + x)) continue;
                        float bank = Mathf.Abs(heights[y, x] - floor) <= Most(w) ? MostBank : 2f * MostBank;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                if ((dx != 0 || dy != 0) && !wayOf.ContainsKey((y + dy) * cols + x + dx) && !nearRaised.Contains(y * cols + x) && !nearRaised.Contains((y + dy) * cols + x + dx)
                                    && heights[y + dy, x + dx] - heights[y, x] > (dx != 0 && dy != 0 ? 1.15f : 1f) * bank)
                                    steps.Block(x, y, dx, dy);
                    }
            }
    }

    // The nearest ground straight out from an end: the way's floor there
    float Before(Way w, float end, float outwards, float[,] open)
    {
        Vector2 along = w.dir.normalized;
        Vector2 at = w.from + w.dir * end;
        float low = float.NaN;
        int wide = Mathf.FloorToInt(w.half * 0.5f);
        for (int n = 0; n < 3 * (wide + 1); n++)
        {
            // Along the middle line first, then further and further to its sides
            int k = n / 3, o = n % 3 + 1;
            if (!float.IsNaN(low)) break;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector2 p = at + along * (outwards * o) + w.side * (k * s);
                int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y);
                if (x < 0 || y < 0 || x >= cols || y >= rows || open[y, x] <= 0.01f || wayOf.ContainsKey(y * cols + x)) continue;
                float h = ground[y, x];
                if (!float.IsNaN(h) && !(low <= h)) low = h;
            }
        }
        return low;
    }

    bool HeightsMeet(int fx, int fy, int level, int tx, int ty, int next)
    {
        if (ground == null || fx < 0 || fy < 0 || tx < 0 || ty < 0 || fx >= cols || fy >= rows || tx >= cols || ty >= rows) return true;
        int from = fy * cols + fx, to = ty * cols + tx;
        bool fromOn = wayOf.TryGetValue(from, out int way), toOn = wayOf.TryGetValue(to, out int toWay);
        if (!fromOn && !toOn) return true;
        float fromHeight = ground[fy, fx], toHeight = ground[ty, tx];
        if (float.IsNaN(fromHeight) || float.IsNaN(toHeight)) return true;
        bool fromBelow = fromOn && (level == 1 || (own.Contains(from) && !roofOpen.Contains(from)));
        if (fromOn != toOn && (fromBelow || next == 1))
        {
            // Out of a way or into it: the ground outside is about as high as the floor
            Way w = ways[fromOn ? way : toWay];
            float floor = w.HighEnd(fromOn ? tx : fx, fromOn ? ty : fy) ? w.floorHi : w.floorLo;
            return float.IsNaN(floor) || (fromOn ? toHeight : fromHeight) - floor <= Most(w);
        }
        if (fromBelow || next == 1) return true;
        // On the ground: not from the floor's height before a mouth up onto what lies over it, nor down again
        if (fromOn && FromMouthUp(ways[way], fx, fy, tx, ty)) return false;
        return !(toOn && (!fromOn || toWay != way) && FromMouthUp(ways[toWay], fx, fy, tx, ty));
    }

    // (a wide mouth on a slope: one side of it may lie higher than the other)
    float Most(Way w) => MostStep + Mathf.Min(0.6f, 0.1f * w.half * cellMeters);

    bool FromMouthUp(Way w, int ax, int ay, int bx, int by)
    {
        // (the deck's own heights, beside the street far below it at the edge: its sides are closed anyway)
        if (w.bridge) return false;
        if (!w.NearEnd(ax, ay) && !w.NearEnd(bx, by)) return false;
        float floor = w.HighEnd(ax, ay) ? w.floorHi : w.floorLo;
        if (float.IsNaN(floor)) return false;
        float low = Mathf.Min(ground[ay, ax], ground[by, bx]), high = Mathf.Max(ground[ay, ax], ground[by, bx]);
        return low - floor <= Most(w) && high - low > MostStep;
    }

    static Vector2 Mid(int x, int y) => new Vector2(x + 0.5f, y + 0.5f);

    // A cell just outside an opening of a floor under a raised part, but up by its edge (the head of its stairs): not a way in
    bool OnTop(Hall hall, int x, int y) =>
        hall.raised && ground != null && !float.IsNaN(hall.top) && x >= 0 && y >= 0 && x < cols && y < rows && ground[y, x] > hall.top - 1.5f;

    bool StepByWay(int fx, int fy, int level, int tx, int ty, out int next)
    {
        next = 0;
        if (tx < 0 || ty < 0 || tx >= cols || ty >= rows) return true;
        int fromKey = fy * cols + fx, toKey = ty * cols + tx;
        if (halls.Count > 0)
        {
            int fromHall = fx >= 0 && fy >= 0 && fx < cols && fy < rows && hallOf.TryGetValue(fromKey, out int fh) ? fh : -1;
            int toHall = hallOf.TryGetValue(toKey, out int th) ? th : -1;
            if (fromHall >= 0 || toHall >= 0)
            {
                // Over the hall's edge: through an entrance or over an arc, whichever is nearer the step's middle
                if (fromHall == toHall) { next = level; return Upper(toKey, next, true); }
                if (fromHall < 0)
                {
                    // In through an entrance onto the floor; over an arc onto the street above
                    next = halls[toHall].Through(Mid(fx, fy), Mid(tx, ty)) ? 1 : 0;
                    if (next == 1 ? OnTop(halls[toHall], fx, fy) : !halls[toHall].OverFree(Mid(fx, fy), Mid(tx, ty))) return false;
                    return Upper(toKey, next, true);
                }
                // Out of the hall: from the floor only through an entrance, from the street only over an arc
                bool gap = halls[fromHall].Through(Mid(fx, fy), Mid(tx, ty));
                next = 0;
                if (toHall >= 0)
                {
                    // Straight from one hall into another (they touch): the same level, the same rule at each edge
                    next = level;
                    return Upper(toKey, next, (level == 1) == gap);
                }
                // From the floor through an entrance straight into a tunnel that goes on from it: still below
                if (level == 1 && gap && wayOf.ContainsKey(toKey)) next = 1;
                if (level == 1 && gap && OnTop(halls[fromHall], tx, ty)) return false;
                if (level == 0 && !halls[fromHall].OverFree(Mid(fx, fy), Mid(tx, ty))) return false;
                if (level == 0 && halls[fromHall].tube) return true;
                return (level == 1) == gap;
            }
        }
        bool fromOn = fx >= 0 && fy >= 0 && fx < cols && fy < rows && wayOf.TryGetValue(fromKey, out int fromWay);
        bool toOn = wayOf.TryGetValue(toKey, out int toWay);
        if (!fromOn && !toOn) return true;
        if (!fromOn) return Enter(toWay, fx, fy, toKey, out next);
        wayOf.TryGetValue(fromKey, out fromWay);
        bool onWay = level == 1 || (own.Contains(fromKey) && !roofOpen.Contains(fromKey));
        // Straight from one way into another (2026-12-10, Anders on the ML test map: from the bridge he could draw on
        // into a covered passage beside it, under a house): out of the one as onto open ground, then into the other
        if (toOn && toWay != fromWay && !ways[fromWay].Within(tx, ty) && !ways[toWay].Within(fx, fy))
        {
            if (!(onWay ? OutOf(fromWay, fx, fy, tx, ty) : OffTop(fromWay, tx, ty))) return false;
            // ...on the same level as before: nobody comes out of a way below and is up on the other one's top in the
            // same step, or the other way round (2026-12-10, ML test map: out of a short passage at the end of a deck
            // straight up onto the deck's top)
            return Enter(toWay, fx, fy, toKey, out next) && (next == 1) == onWay;
        }
        if (!onWay)
        {
            // On the road over a tunnel: not down into it, nor down off the road beside its mouth (2026-12-04, Anders at
            // Ängaryd Forest: a line was drawn from the road down to the tunnel's mouth, from the upper level to the lower)
            if (toOn) return Top(toKey) && !underOnly.Contains(StepKey(fromKey, toKey)) && InsideEdge(fromKey, tx, ty) && InsideEdge(toKey, fx, fy);
            return OffTop(fromWay, tx, ty) && InsideEdge(fromKey, tx, ty);
        }
        // Out of a tagged tunnel only at its mouths, through its tags, never out of its side (its dotted outline)
        if (!toOn) return OutOf(fromWay, fx, fy, tx, ty);
        next = 1;
        return true;
    }

    // From the ground beside a way onto one of its cells
    bool Enter(int toWay, int fx, int fy, int toKey, out int next)
    {
        next = 0;
        Way way = ways[toWay];
        // Into a tunnel through its tags (2026-12-08, Anders: drawn in through the tags, the line was put up on the
        // way over it and could not be drawn out through the tags at the other end): at its mouth, always the
        // tunnel below, whatever lies over its first cells. (Not from beside the mouth: that is the road above going
        // on past the passage, 2026-12-10.)
        if (way.strict && way.AtEnd(fx, fy) && !way.Lateral(fx, fy) && way.Endwise(fx, fy, toKey % cols, toKey / cols, false))
        {
            next = 1;
            return true;
        }
        // From the ground: onto the road over a tunnel, but not up from beside its mouth (the road is on a bank,
        // the mouth below it: 2026-12-04, Anders at Ängaryd Forest), or into the way at its end
        if (!own.Contains(toKey)) return !way.Beyond(fx, fy) && Top(toKey);
        if (way.Beyond(fx, fy) && (!way.strict || way.Endwise(fx, fy, toKey % cols, toKey / cols, false)))
        {
            next = 1;
            return true;
        }
        // From the side onto the edge of the road over it (the cell by a wall or a tag line along the road), from the
        // road's side of that line
        return roofOpen.Contains(toKey) && InsideEdge(toKey, fx, fy);
    }

    // Off the top of a way (the road over a tunnel, the path under a bridge) onto the ground beside it: at its sides,
    // never down over its mouth
    bool OffTop(int fromWay, int tx, int ty)
    {
        Way way = ways[fromWay];
        if (!way.strict) return !way.Beyond(tx, ty);
        // (2026-12-10: beside the mouth, out to the side past the passage, is the road going on, not the mouth: a line
        // along the road's edge stopped there)
        if (!way.AtEnd(tx, ty)) return true;
        if (!way.Lateral(tx, ty)) return false;
        float t = way.Along(tx, ty), cell = 1f / Mathf.Sqrt(way.lengthSq);
        return t >= way.lo - cell && t <= way.hi + cell;
    }

    // Out of the way itself (the tunnel, the bridge) onto the ground
    bool OutOf(int fromWay, int fx, int fy, int tx, int ty) => ways[fromWay].strict
        ? ways[fromWay].AtEnd(tx, ty) && ways[fromWay].Endwise(fx, fy, tx, ty, true)
        : ways[fromWay].Beyond(tx, ty);
}
