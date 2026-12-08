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
        public float endZone;       // a strict way's ends: this far along (0..1) from its first and last own cell
        public float Along(int x, int y) => Vector2.Dot(new Vector2(x + 0.5f, y + 0.5f) - from, dir) / lengthSq;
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
    }

    readonly List<Way> ways = new List<Way>();
    readonly Dictionary<int, int> wayOf = new Dictionary<int, int>();   // cell -> way number
    readonly HashSet<int> own = new HashSet<int>();                     // cells only the way has

    public TwoLevels(int rows, int cols)
    {
        this.rows = rows;
        this.cols = cols;
    }

    public bool Any => ways.Count > 0;

    // The grids loaded so far that have tunnels or bridges, by size: a pathfinder only has a copy of the speeds, so
    // it finds its levels by the size of its grid (two maps of exactly the same size would share them)
    static readonly List<TwoLevels> known = new List<TwoLevels>();

    public static void Register(TwoLevels levels)
    {
        known.RemoveAll(l => l.rows == levels.rows && l.cols == levels.cols);
        if (levels.Any) known.Add(levels);
    }

    public static TwoLevels For(int rows, int cols)
    {
        foreach (TwoLevels l in known) if (l.rows == rows && l.cols == cols) return l;
        return null;
    }

    // strict (a tunnel closed at its ends by multi-level tags, 2026-11-25): in and out only from beyond the tags,
    // half a cell clear of them, never from beside the mouth (a corner cut from the road above into the tunnel)
    public void Add(Vector2 from, Vector2 to, List<Vector2Int> ownCells, List<Vector2Int> sharedCells, bool strict = false)
    {
        Way way = new Way { from = from, dir = to - from };
        way.lengthSq = Mathf.Max(0.01f, way.dir.sqrMagnitude);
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
    }

    // A cell of a tunnel or a bridge (its own cells or the ones it shares with the ground above or below)
    public bool IsWay(int x, int y) => x >= 0 && y >= 0 && x < cols && y < rows && wayOf.ContainsKey(y * cols + x);

    // The level a runner standing on this cell is on, when nothing else is known
    public int StartLevel(int x, int y) => own.Contains(y * cols + x) ? 1 : 0;

    // May a runner on (fx, fy) at level 'level' step to (tx, ty)? 'next' is its level there.
    public bool Step(int fx, int fy, int level, int tx, int ty, out int next)
    {
        // A diagonal step past a way's corner or between two of its own cells on a slanting line (a tag line of cells
        // touching at their corners) must be one that could be taken as two straight steps, one way round or the
        // other (2026-12-04, Anders: from the road on the upper level a line was drawn out of the tunnel's mouth below,
        // slipping diagonally between the cells of the tag line)
        if (fx != tx && fy != ty && (IsWay(fx, fy) || IsWay(tx, ty) || IsWay(tx, fy) || IsWay(fx, ty)))
        {
            if (StepOne(fx, fy, level, tx, fy, out int mid1) && StepOne(tx, fy, mid1, tx, ty, out next)) return true;
            if (StepOne(fx, fy, level, fx, ty, out int mid2) && StepOne(fx, ty, mid2, tx, ty, out next)) return true;
            next = 0;
            return false;
        }
        return StepOne(fx, fy, level, tx, ty, out next);
    }

    bool StepOne(int fx, int fy, int level, int tx, int ty, out int next)
    {
        next = 0;
        if (tx < 0 || ty < 0 || tx >= cols || ty >= rows) return true;
        int fromKey = fy * cols + fx, toKey = ty * cols + tx;
        bool fromOn = fx >= 0 && fy >= 0 && fx < cols && fy < rows && wayOf.TryGetValue(fromKey, out int fromWay);
        bool toOn = wayOf.TryGetValue(toKey, out int toWay);
        if (!fromOn && !toOn) return true;
        if (!fromOn)
        {
            // Into a tunnel through its tags (2026-12-08, Anders: drawn in through the tags, the line was put up on the
            // way over it and could not be drawn out through the tags at the other end): at its mouth, always the
            // tunnel below, whatever lies over its first cells
            if (ways[toWay].strict && ways[toWay].AtEnd(fx, fy))
            {
                next = 1;
                return true;
            }
            // From the ground: onto the road over a tunnel, but not up from beside its mouth (the road is on a bank,
            // the mouth below it: 2026-12-04, Anders at Ängaryd Forest), or into the way at its end
            if (!own.Contains(toKey)) return !ways[toWay].Beyond(fx, fy);
            next = 1;
            return ways[toWay].Beyond(fx, fy);
        }
        wayOf.TryGetValue(fromKey, out fromWay);
        bool onWay = own.Contains(fromKey) || level == 1;
        if (!onWay)
        {
            // On the road over a tunnel: not down into it, nor down off the road beside its mouth (2026-12-04, Anders at
            // Ängaryd Forest: a line was drawn from the road down to the tunnel's mouth, from the upper level to the lower)
            if (toOn) return !own.Contains(toKey);
            // Off a tagged tunnel's roof only at its sides, never down over its mouth
            if (ways[fromWay].strict) return !ways[fromWay].AtEnd(tx, ty);
            return !ways[fromWay].Beyond(tx, ty);
        }
        // Out of a tagged tunnel only at its mouths, through its tags, never out of its side (its dotted outline)
        if (!toOn) return ways[fromWay].strict ? ways[fromWay].AtEnd(tx, ty) : ways[fromWay].Beyond(tx, ty);
        next = 1;
        return true;
    }
}
