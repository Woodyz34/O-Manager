using System.Collections.Generic;
using UnityEngine;
using System.Linq;

public class AStarPathfinder
{
    private int width;
    private int height;
    private float[,] speedGrid;
    private Dictionary<string, float[,]> slopeFactors;
    private System.Random rng = new System.Random();
    private float[,] originalGrid; // Sparar originalet

    // (2026-11-30, optimizing the 2D race) Every pathfinder used to make two full copies of the map's grid when it was
    // made (on a big map tens of MB each, for every search while drawing, for a bear, a moved control ...). Now:
    // - the working copy is only made when a penalty is really used by a later search (copy on write), and the
    //   penalties are kept as a list until then, so a single search (k = 1) makes no working copy at all;
    // - a pathfinder made with gridStaysUnchanged = true searches the given grid itself, without any copy. Only for
    //   grids nobody changes while the pathfinder is in use (the race's own grid once the course is set up, or a grid
    //   made for this one search). The course tools change their grids between searches and keep the copy.
    // The results are the same as before: the same penalties in the same order on the same values.
    private bool ownsWorkingGrid;
    private readonly List<(Vector2Int[] cells, float factor)> pendingPenalties = new List<(Vector2Int[] cells, float factor)>();

    public AStarPathfinder(float[,] speedGrid, Dictionary<string, float[,]> slopeFactors)
        : this(speedGrid, slopeFactors, false)
    {
    }

    public AStarPathfinder(float[,] speedGrid, Dictionary<string, float[,]> slopeFactors, bool gridStaysUnchanged)
    {
        this.originalGrid = gridStaysUnchanged ? speedGrid : (float[,])speedGrid.Clone(); // sparar originalet
        this.speedGrid = this.originalGrid;  // a working copy of its own only once a penalty needs it
        ownsWorkingGrid = false;

        this.height = speedGrid.GetLength(0);
        this.width = speedGrid.GetLength(1);
        this.slopeFactors = slopeFactors;
        levels = TwoLevels.For(height, width);
        steps = GridSteps.For(height, width);

        // The estimate of the cost left must never be higher than the real cost, or A* reopens cells over and over
        // (one search on the 2 m sprint grid took 10 s). The cheapest step is the fastest cell on the best slope.
        // Worked out once per grid (the same grids are searched many times)
        lock (scaleCache)
        {
            if (!scaleCache.TryGetValue(speedGrid, out heuristicScale))
            {
                float fastest = 0.01f;
                foreach (float s in speedGrid) if (s > fastest) fastest = s;
                float bestSlope = 1f;
                if (slopeFactors != null)
                    foreach (float[,] factors in slopeFactors.Values)
                        if (factors != null)
                            foreach (float f in factors) if (f > bestSlope) bestSlope = f;
                heuristicScale = 1f / (fastest * bestSlope);
                if (speedGrid.Length > 100000)   // small cut-outs are quick anyway
                {
                    if (scaleCache.Count > 8) scaleCache.Clear();   // grids of maps played earlier
                    scaleCache[speedGrid] = heuristicScale;
                }
            }
        }
    }

    private static readonly Dictionary<float[,], float> scaleCache = new Dictionary<float[,], float>(new ReferenceComparer());

    private class ReferenceComparer : IEqualityComparer<float[,]>
    {
        public bool Equals(float[,] a, float[,] b) => ReferenceEquals(a, b);
        public int GetHashCode(float[,] a) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a);
    }

    private float heuristicScale;

    // Tunnels and bridges (TwoLevels): searched with the level the runner is on. A search on a piece of a bigger grid
    // (ManualPathDrawer.SearchInBox) gives the whole grid's levels and where the piece starts.
    private TwoLevels levels;
    private Vector2Int levelOffset;
    public int startLevel = -1;   // the level at the start, -1 = from the start cell

    // The walls as lines (GridSteps, maps imported since 2026-12-02): a step that crosses one is not taken. A search on a
    // piece of a bigger grid gives the whole grid's steps and where the piece starts.
    private GridSteps steps;
    private Vector2Int stepOffset;

    public void UseSteps(GridSteps gridSteps, Vector2Int offset)
    {
        steps = gridSteps;
        stepOffset = offset;
    }

    public void UseLevels(TwoLevels twoLevels, Vector2Int offset)
    {
        levels = twoLevels != null && twoLevels.Any ? twoLevels : null;
        levelOffset = offset;
    }

    // Octile distance (diagonal steps cost 1.414) at the fastest possible speed
    private float Estimate(int x, int y, Vector2Int goal)
    {
        int dx = x > goal.x ? x - goal.x : goal.x - x;
        int dy = y > goal.y ? y - goal.y : goal.y - y;
        int lo = dx < dy ? dx : dy, hi = dx < dy ? dy : dx;
        return (hi + 0.414f * lo) * heuristicScale;
    }


    /// <summary>
    /// Returnerar en slumpad väg bland de k kortaste.
    /// </summary>
    public List<Vector2Int> FindPath(Vector2Int start, Vector2Int goal, int k = 5)
    {
        var allPaths = FindPathsWithMiddlePenalty(start, goal, k, 2f, 1);
        if (allPaths.Count == 0) return null;

        int index = rng.Next(0, allPaths.Count);
        return allPaths[index];
    }

    /// <summary>
    /// Returnerar alla k kortaste vägar.
    /// </summary>
    public List<List<Vector2Int>> GetAllPaths(Vector2Int start, Vector2Int goal, int k = 5)
    {
        return FindPathsWithMiddlePenalty(start, goal, k, 2f, 1);
    }

    // -------- Yen’s algorithm (som i förra koden) --------
    public List<List<Vector2Int>> FindKShortestPaths(Vector2Int start, Vector2Int goal, int k)
    {
        var resultPaths = new List<List<Vector2Int>>();

        var bestPath = InternalFindPath(start, goal);
        if (bestPath == null) return resultPaths;

        resultPaths.Add(bestPath);
        ApplyPenaltyToPath(bestPath, 2f);
        var candidates = new SimplePriorityQueue<List<Vector2Int>>();

        for (int i = 0; i < bestPath.Count - 1 && resultPaths.Count < k; i++)
        {
            var spurNode = bestPath[i];
            var rootPath = bestPath.Take(i + 1).ToList();

            var removedEdges = new List<(Vector2Int, Vector2Int)>();
            foreach (var path in resultPaths)
            {
                if (path.Count > i && rootPath.SequenceEqual(path.Take(i + 1)))
                {
                    removedEdges.Add((path[i], path[i + 1]));
                }
            }

            var spurPath = InternalFindPath(spurNode, goal, null, removedEdges);
            
            if (spurPath != null && spurPath.Count > 1)
            {
                var totalPath = new List<Vector2Int>(rootPath);
                totalPath.AddRange(spurPath.Skip(1));

                if (!resultPaths.Any(p => PathsEqual(p, totalPath)))
                {
                    float cost = CalculatePathCost(totalPath);
                    candidates.Enqueue(totalPath, cost);
                }
            }
        }

        while (resultPaths.Count < k && candidates.Count > 0)
        {
            var nextBest = candidates.Dequeue();
            resultPaths.Add(nextBest);
        }

        return resultPaths;
    }

    private bool PathsEqual(List<Vector2Int> a, List<Vector2Int> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    public float CalculatePathCost(List<Vector2Int> path)
    {
        ApplyPendingPenalties();
        float cost = 0f;

        for (int i = 0; i < path.Count - 1; i++)
        {
            Vector2Int from = path[i];
            Vector2Int to = path[i + 1];

            float cellSpeed = speedGrid[to.y, to.x];
            if (cellSpeed <= 0f) return 10000f;

            string dirName = GetDirectionName(from, to);

            float slopeFactor = 1f;
            if (slopeFactors != null && slopeFactors.ContainsKey(dirName))
            {
                slopeFactor = slopeFactors[dirName][from.y, from.x];
            }

            float distance = (Mathf.Abs(to.x - from.x) > 0 && Mathf.Abs(to.y - from.y) > 0) ? 1.414f : 1f;
            cost += (distance / cellSpeed) / slopeFactor;
        }

        return cost;
    }

    private string GetDirectionName(Vector2Int from, Vector2Int to)
    {
        int dx = to.x - from.x;
        int dy = to.y - from.y;

        if (dx == 0 && dy > 0) return "N";
        if (dx > 0 && dy > 0) return "NE";
        if (dx > 0 && dy == 0) return "E";
        if (dx > 0 && dy < 0) return "SE";
        if (dx == 0 && dy < 0) return "S";
        if (dx < 0 && dy < 0) return "SW";
        if (dx < 0 && dy == 0) return "W";
        if (dx < 0 && dy > 0) return "NW";

        return "N";
    }

    private static readonly int[] dirX = { 0, 1, 1, 1, 0, -1, -1, -1 };
    private static readonly int[] dirY = { 1, 1, 0, -1, -1, -1, 0, 1 };
    private static readonly string[] dirNames = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    // Återanvänds mellan sökningar så att varje sökning slipper skapa nya tabeller
    private float[] gScore;
    private int[] cameFrom;
    private float[] heapKeys = new float[1024];
    private int[] heapItems = new int[1024];
    private int heapCount;

    private List<Vector2Int> InternalFindPath(Vector2Int start, Vector2Int goal, float[,] customGrid = null,
                                              List<(Vector2Int, Vector2Int)> blockedEdges = null)
    {
        if (customGrid == null) ApplyPendingPenalties();
        float[,] grid = customGrid ?? speedGrid;
        if (!IsInsideGrid(start) || !IsInsideGrid(goal)) return null;
        if (levels != null)
        {
            SearchBuffers levelBuffers = TakeBuffers(ref spareLevelBuffers, 2 * width * height);
            try
            {
                levelG = levelBuffers.g;
                levelFrom = levelBuffers.from;
                return InternalFindPathOnLevels(start, goal, grid, blockedEdges);
            }
            finally
            {
                levelG = null;
                levelFrom = null;
                GiveBack(ref spareLevelBuffers, levelBuffers);
            }
        }

        SearchBuffers buffers = TakeBuffers(ref spareBuffers, width * height);
        try
        {
            gScore = buffers.g;
            cameFrom = buffers.from;
            return InternalFindPathOnGround(start, goal, grid, blockedEdges);
        }
        finally
        {
            gScore = null;
            cameFrom = null;
            GiveBack(ref spareBuffers, buffers);
        }
    }

    // The search tables (a cost and a step back for every cell, 8 bytes a cell: tens of MB on a big map) are lent out
    // for one search and then kept for the next one, by whichever pathfinder makes it, instead of every pathfinder
    // making new ones (2026-11-30). One spare set of each kind; a search on another thread at the same time makes
    // its own.
    private class SearchBuffers
    {
        public float[] g;
        public int[] from;
    }

    private static SearchBuffers spareBuffers;
    private static SearchBuffers spareLevelBuffers;

    private static SearchBuffers TakeBuffers(ref SearchBuffers spare, int length)
    {
        SearchBuffers taken = System.Threading.Interlocked.Exchange(ref spare, null);
        if (taken == null || taken.g.Length != length)
        {
            taken = new SearchBuffers { g = new float[length], from = new int[length] };
        }
        return taken;
    }

    private static void GiveBack(ref SearchBuffers spare, SearchBuffers buffers)
    {
        System.Threading.Volatile.Write(ref spare, buffers);
    }

    // A new scene (back to the menu, another map): the spare tables of the last map are let go
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ForgetSpareBuffersOnNewScene()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += (scene, mode) =>
        {
            if (mode == UnityEngine.SceneManagement.LoadSceneMode.Additive) return;
            System.Threading.Volatile.Write(ref spareBuffers, null);
            System.Threading.Volatile.Write(ref spareLevelBuffers, null);
        };
    }

    private List<Vector2Int> InternalFindPathOnGround(Vector2Int start, Vector2Int goal, float[,] grid,
                                                     List<(Vector2Int, Vector2Int)> blockedEdges)
    {
        int cellCount = width * height;
        for (int i = 0; i < cellCount; i++)
        {
            gScore[i] = float.PositiveInfinity;
            cameFrom[i] = -1;
        }
        heapCount = 0;

        float[][,] slopes = new float[8][,];
        if (slopeFactors != null)
        {
            for (int d = 0; d < 8; d++)
                slopeFactors.TryGetValue(dirNames[d], out slopes[d]);
        }

        int startIndex = start.y * width + start.x;
        int goalIndex = goal.y * width + goal.x;

        gScore[startIndex] = 0;
        HeapPush(startIndex, 0);

        while (heapCount > 0)
        {
            float currentF = heapKeys[0];
            int current = HeapPop();
            int cx = current % width;
            int cy = current / width;
            float currentG = gScore[current];

            // En cell kan ligga flera gånger i kön. Hoppa över poster som har blivit omsprungna av en billigare väg.
            if (currentF > currentG + Estimate(cx, cy, goal) + 0.0001f && current != startIndex)
                continue;

            if (current == goalIndex) return ReconstructPath(current);

            for (int d = 0; d < 8; d++)
            {
                int nx = cx + dirX[d];
                int ny = cy + dirY[d];
                if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;

                float cellSpeed = grid[ny, nx];
                if (cellSpeed <= 0.01f) continue;
                // No cutting a corner between two closed cells (a fence drawn diagonally across the grid)
                if (dirX[d] != 0 && dirY[d] != 0 && (grid[cy, nx] <= 0.01f || grid[ny, cx] <= 0.01f)) continue;
                if (steps != null && steps.Blocked(cx + stepOffset.x, cy + stepOffset.y, dirX[d], dirY[d])) continue;

                if (blockedEdges != null && blockedEdges.Contains((new Vector2Int(cx, cy), new Vector2Int(nx, ny))))
                    continue;

                float distance = (dirX[d] != 0 && dirY[d] != 0) ? 1.414f : 1f;

                float slopeFactor = 1f;
                if (slopes[d] != null)
                {
                    slopeFactor = slopes[d][cy, cx];
                }

                float tentativeGScore = currentG + (distance / cellSpeed) / slopeFactor;

                int neighbor = ny * width + nx;
                if (tentativeGScore < gScore[neighbor])
                {
                    cameFrom[neighbor] = current;
                    gScore[neighbor] = tentativeGScore;
                    HeapPush(neighbor, tentativeGScore + Estimate(nx, ny, goal));
                }
            }
        }

        return null;
    }

    // The same search with the level (ground or on a tunnel/bridge) as part of where the runner is: state = cell, or
    // cell + cellCount on the way
    private float[] levelG;
    private int[] levelFrom;

    private List<Vector2Int> InternalFindPathOnLevels(Vector2Int start, Vector2Int goal, float[,] grid, List<(Vector2Int, Vector2Int)> blockedEdges)
    {
        int cellCount = width * height;
        for (int i = 0; i < levelG.Length; i++)
        {
            levelG[i] = float.PositiveInfinity;
            levelFrom[i] = -1;
        }
        heapCount = 0;

        float[][,] slopes = new float[8][,];
        if (slopeFactors != null)
        {
            for (int d = 0; d < 8; d++)
                slopeFactors.TryGetValue(dirNames[d], out slopes[d]);
        }

        int ox = levelOffset.x, oy = levelOffset.y;
        int firstLevel = startLevel >= 0 ? startLevel : levels.StartLevel(start.x + ox, start.y + oy);
        int startState = start.y * width + start.x + (firstLevel > 0 ? cellCount : 0);
        int goalIndex = goal.y * width + goal.x;
        levelG[startState] = 0;
        HeapPush(startState, 0);

        while (heapCount > 0)
        {
            float currentF = heapKeys[0];
            int state = HeapPop();
            int level = state >= cellCount ? 1 : 0;
            int current = state - level * cellCount;
            int cx = current % width;
            int cy = current / width;
            float currentG = levelG[state];
            if (currentF > currentG + Estimate(cx, cy, goal) + 0.0001f && state != startState)
                continue;
            if (current == goalIndex)
            {
                var path = new List<Vector2Int>();
                while (state >= 0)
                {
                    int cell = state % cellCount;
                    path.Add(new Vector2Int(cell % width, cell / width));
                    state = levelFrom[state];
                }
                path.Reverse();
                return path;
            }

            for (int d = 0; d < 8; d++)
            {
                int nx = cx + dirX[d];
                int ny = cy + dirY[d];
                if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                float cellSpeed = grid[ny, nx];
                if (cellSpeed <= 0.01f) continue;
                if (dirX[d] != 0 && dirY[d] != 0 && (grid[cy, nx] <= 0.01f || grid[ny, cx] <= 0.01f)) continue;
                if (steps != null && steps.Blocked(cx + stepOffset.x, cy + stepOffset.y, dirX[d], dirY[d])) continue;
                if (blockedEdges != null && blockedEdges.Contains((new Vector2Int(cx, cy), new Vector2Int(nx, ny))))
                    continue;
                if (!levels.Step(cx + ox, cy + oy, level, nx + ox, ny + oy, out int nextLevel)) continue;
                // A diagonal step goes past the two cells beside it: no slipping between the levels at a corner
                if (dirX[d] != 0 && dirY[d] != 0
                    && (!levels.Step(cx + ox, cy + oy, level, nx + ox, cy + oy, out _) || !levels.Step(cx + ox, cy + oy, level, cx + ox, ny + oy, out _)))
                    continue;

                float distance = (dirX[d] != 0 && dirY[d] != 0) ? 1.414f : 1f;
                float slopeFactor = slopes[d] != null ? slopes[d][cy, cx] : 1f;
                float tentativeGScore = currentG + (distance / cellSpeed) / slopeFactor;
                int next = ny * width + nx + (nextLevel > 0 ? cellCount : 0);
                if (tentativeGScore < levelG[next])
                {
                    levelFrom[next] = state;
                    levelG[next] = tentativeGScore;
                    HeapPush(next, tentativeGScore + Estimate(nx, ny, goal));
                }
            }
        }
        return null;
    }

    // Min-heap: den billigaste cellen ligger alltid först, så varje uttag kostar log(n) i stället för att gå igenom hela kön
    private void HeapPush(int item, float key)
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

    private int HeapPop()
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

    private bool IsInsideGrid(Vector2Int pos)
    {
        return pos.x >= 0 && pos.x < width && pos.y >= 0 && pos.y < height;
    }

    private List<Vector2Int> ReconstructPath(int current)
    {
        var totalPath = new List<Vector2Int>();
        while (current >= 0)
        {
            totalPath.Add(new Vector2Int(current % width, current / width));
            current = cameFrom[current];
        }
        totalPath.Reverse();
        return totalPath;
    }
    /// <summary>
    /// Straffar en path så att den blir mindre attraktiv vid nästa sökning.
    /// </summary>
    public void ApplyPenaltyToPath(List<Vector2Int> path, float penaltyFactor = 2f)
    {
        // Minska hastigheten (men inte till 0!). Kept until a search needs it (ApplyPendingPenalties); the cells are
        // copied, as the caller may change its path list afterwards.
        pendingPenalties.Add((path.ToArray(), penaltyFactor));
    }
    public void ResetGrid()
    {
        pendingPenalties.Clear();
        this.speedGrid = originalGrid;
        ownsWorkingGrid = false;
    }
    public void ApplyPenaltyToMiddleOfPath(List<Vector2Int> path, float penaltyFactor = 2f, int margin = 1)
    {
        if (path == null || path.Count <= 2 * margin) return;

        pendingPenalties.Add((path.GetRange(margin, path.Count - 2 * margin).ToArray(), penaltyFactor));
    }

    // The penalties given since the last search, onto a working copy of the grid (made now, the first time)
    private void ApplyPendingPenalties()
    {
        if (pendingPenalties.Count == 0) return;
        if (!ownsWorkingGrid)
        {
            speedGrid = (float[,])originalGrid.Clone();
            ownsWorkingGrid = true;
        }
        foreach (var (cells, factor) in pendingPenalties)
        {
            foreach (Vector2Int pos in cells)
            {
                speedGrid[pos.y, pos.x] /= factor;
            }
        }
        pendingPenalties.Clear();
    }
    public List<List<Vector2Int>> FindPathsWithMiddlePenalty(Vector2Int start, Vector2Int goal, int iterations = 10, float penaltyFactor = 2f, int margin = 1)
    {
        var resultPaths = new List<List<Vector2Int>>();

        for (int i = 0; i < iterations; i++)
        {
            var bestPath = InternalFindPath(start, goal);
            if (bestPath == null) break;

            resultPaths.Add(bestPath);

            // Sätt penalty på mitten av pathen
            ApplyPenaltyToMiddleOfPath(bestPath, penaltyFactor, margin);
        }

        return resultPaths;
    }

}
