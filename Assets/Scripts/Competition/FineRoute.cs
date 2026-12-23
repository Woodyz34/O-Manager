using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// A 2D race on a forest map: the runner takes the fastest way through the corridor of the drawn line in 2 m cells,
// along the exact paths and forest edges (FineGround), not from 10 m cell to 10 m cell (2026-12-20, Anders: "man ritar
// i en korridor och sen tar den bästa vägen igenom korridoren"; the pen does not snap to the paths).
//
// The runner still runs a list of 10 m cells, so everything that reads the route (mistakes, bears, relays, the network)
// works as before: the cells are the ones the 2 m line goes through, and each cell has a spot where the line crosses it
// (where the runner runs to) and the ground's speed on the way there (which the runner uses instead of the cell's own).
// The spots and speeds are kept here by the cells of the route, so a copy of the list finds them too.
public static class FineRoute
{
    public class Route
    {
        public Vector3[] spots;     // world position for each cell of the route
        public float[] speeds;      // the ground's speed on the way to each spot (as the grid's speeds, slope left out)
    }

    static readonly Dictionary<long, Route> routes = new Dictionary<long, Route>();
    static readonly Queue<long> order = new Queue<long>();
    const int Keep = 256;

    static long Key(List<Vector2Int> path)
    {
        unchecked
        {
            long h = (long)14695981039346656037UL;
            h = (h ^ path.Count) * 1099511628211L;
            foreach (Vector2Int c in path)
            {
                h = (h ^ c.x) * 1099511628211L;
                h = (h ^ c.y) * 1099511628211L;
            }
            return h;
        }
    }

    // The spots and speeds of a route made by Refine, or null
    public static Route Find(List<Vector2Int> path)
    {
        if (path == null || path.Count < 2 || routes.Count == 0) return null;
        return routes.TryGetValue(Key(path), out Route r) && r.spots.Length == path.Count ? r : null;
    }

    // A race is starting: the fine ground of its map is made in the background, so the first line drawn need not wait
    public static void Prepare(PathfindingManager manager)
    {
        if (manager == null || manager.speedGrid2D == null) return;
        float[,] grid = manager.speedGrid2D;
        FineGround.Load(CourseLoader.LoadedMap, grid, manager.cellSize / MapDefinition.WorldUnitsPerMeter);
        Task.Run(() => FineGround.Build(grid));
    }

    // The route to run through a drawn corridor (allowed: its 10 m cells): the cells the 2 m line goes through, with
    // their spots kept here; the 10 m route as it was on sprint maps, without fine ground, or when no 2 m way is found
    public static List<Vector2Int> Refine(PathfindingManager manager, List<Vector2Int> path, HashSet<Vector2Int> allowed)
    {
        if (manager == null || manager.speedGrid2D == null || path == null || path.Count < 2 || allowed == null) return path;
        try
        {
            FineGround fine = RouteAnalysis.Fine(manager);
            if (fine == null) return path;
            var search = new RouteChoiceGenerator(manager.speedGrid2D, manager.slopeFactors, manager.cellSize, 1f, 1f, false) { Fine = fine };
            List<Vector2> line = search.FineThrough(path, allowed, out List<float> ground);
            if (line == null || line.Count < 2 || ground == null || ground.Count < line.Count - 1) return path;
            return Keep_(manager, path, line, ground);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("FineRoute: " + e.Message);
            return path;
        }
    }

    static List<Vector2Int> Keep_(PathfindingManager manager, List<Vector2Int> path, List<Vector2> line, List<float> ground)
    {
        int rows = manager.speedGrid2D.GetLength(0), cols = manager.speedGrid2D.GetLength(1);
        // Walk the line in short steps: the cells it goes through, the middle of its part in each, and the time there
        var cells = new List<Vector2Int>();
        var sum = new List<Vector2>();
        var count = new List<int>();
        var time = new List<float>();
        const float Step = 0.1f;   // cells
        for (int i = 0; i < line.Count - 1; i++)
        {
            Vector2 a = line[i], b = line[i + 1];
            float len = Vector2.Distance(a, b);
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / Step));
            float speed = Mathf.Max(0.05f, ground[i]);
            for (int s = 0; s < steps; s++)
            {
                Vector2 q = Vector2.Lerp(a, b, (s + 0.5f) / steps);
                var c = new Vector2Int(Mathf.Clamp(Mathf.RoundToInt(q.x), 0, cols - 1), Mathf.Clamp(Mathf.RoundToInt(q.y), 0, rows - 1));
                if (cells.Count == 0 || cells[cells.Count - 1] != c)
                {
                    // Back into the cell before last (the line runs along the edge between two cells): stay in that one
                    if (cells.Count >= 2 && cells[cells.Count - 2] == c && count[count.Count - 1] <= 2)
                    {
                        cells.RemoveAt(cells.Count - 1); sum.RemoveAt(sum.Count - 1); count.RemoveAt(count.Count - 1);
                        float t = time[time.Count - 1];
                        time.RemoveAt(time.Count - 1);
                        time[time.Count - 1] += t;
                    }
                    else
                    {
                        cells.Add(c); sum.Add(Vector2.zero); count.Add(0); time.Add(0f);
                    }
                }
                int k = cells.Count - 1;
                sum[k] += q;
                count[k]++;
                time[k] += len / steps / speed;
            }
        }
        // A cell only touched at a corner (a step or two) is no place to run to
        for (int k = cells.Count - 2; k >= 1; k--)
        {
            if (count[k] > 2) continue;
            time[k - 1] += time[k];
            cells.RemoveAt(k); sum.RemoveAt(k); count.RemoveAt(k); time.RemoveAt(k);
        }
        if (cells.Count < 2) return path;
        // The route starts and ends where the 10 m route did (the controls)
        if (cells[0] != path[0]) { cells.Insert(0, path[0]); sum.Insert(0, line[0]); count.Insert(0, 1); time.Insert(0, 0f); }
        Vector2Int end = path[path.Count - 1];
        if (cells[cells.Count - 1] != end) { cells.Add(end); sum.Add(line[line.Count - 1]); count.Add(1); time.Add(0f); }

        int n = cells.Count;
        var spotsGrid = new Vector2[n];
        for (int k = 0; k < n; k++) spotsGrid[k] = sum[k] / Mathf.Max(1, count[k]);
        // The first and last spots are the line's ends
        spotsGrid[0] = line[0];
        spotsGrid[n - 1] = line[line.Count - 1];
        var route = new Route { spots = new Vector3[n], speeds = new float[n] };
        float cs = manager.cellSize;
        for (int k = 0; k < n; k++)
        {
            Vector2 g = spotsGrid[k];
            route.spots[k] = new Vector3(g.x * cs + cs / 2f - cols * cs / 2f, g.y * cs + cs / 2f - rows * cs / 2f, -1f);
            if (k == 0) { route.speeds[k] = Mathf.Max(0.05f, ground[0]); continue; }
            // On the way from the spot before: half the time in that cell and half the time in this one
            float t = 0.5f * time[k - 1] + 0.5f * time[k];
            float d = Vector2.Distance(spotsGrid[k - 1], spotsGrid[k]);
            route.speeds[k] = t > 1e-5f ? Mathf.Clamp(d / t, 0.05f, 3f) : Mathf.Max(0.05f, ground[Mathf.Min(ground.Count - 1, 0)]);
        }
        long key = Key(cells);
        if (!routes.ContainsKey(key))
        {
            order.Enqueue(key);
            while (order.Count > Keep) routes.Remove(order.Dequeue());
        }
        routes[key] = route;
        return cells;
    }
}
