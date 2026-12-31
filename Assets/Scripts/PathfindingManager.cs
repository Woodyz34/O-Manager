using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Newtonsoft.Json;

public class PathfindingManager : MonoBehaviour
{
    public Vector3 startPoint;
    public string jsonFileName;

    public GridData gridData;
    public float[,] speedGrid2D;
    private GeoJsonSpawner objectSpawner; 
    public List<Transform> controlPoints;
    public GameObject ChooseRunnerPanel;
    public bool ChooseWhomeverYouWantMode = false;
    // Run with the runners the player owns (RunnerCollection)
    [HideInInspector] public bool YourRunnersMode = false;

    [HideInInspector] 
    public float cellSize;


    public Dictionary<string, float[,]> slopeFactors; // N, NE, E, SE, S, SW, W, NW

    public void Awake()
    {
        // A spectator with no map for the race can come here without points: nothing to set up then
        if (controlPoints == null || controlPoints.Count == 0 || controlPoints[0] == null)
        {
            Debug.LogWarning("PathfindingManager: no course points, the map is not set up");
            return;
        }
        startPoint = controlPoints[0].transform.position;
        
        LoadGridData();
        // The course's out-of-bounds areas are closed cells for every runner, the A* routes and the drawn routes
        ForbiddenAreas.ApplyToCompetition(this);
        MoveControlsOntoRunnableGround();
        // Forest maps: the 2 m ground for the runners' routes (FineRoute), made in the background
        FineRoute.Prepare(this);


    }


    public void Start()
    {
        objectSpawner = GetComponent<GeoJsonSpawner>();
        // The map's grid could not be read on this computer (missing or broken map files): say so instead of a
        // string of errors further on
        if (speedGrid2D == null || gridData == null)
        {
            Debug.LogError("PathfindingManager: the map " + jsonFileName + " could not be loaded on this computer");
            UIToast.Show("This map could not be loaded on this computer. Press Esc to leave the race.", 10f);
            return;
        }
        objectSpawner.LoadJson(gridData.bounds, this);
    }

  

    // Another map's ground, with its own course (the results of a relay in 3D: every leg can be on a map of its own)
    public void MoveTo(MapDefinition map, List<Transform> points)
    {
        jsonFileName = map.gridName + ".json";
        controlPoints = points;
        LoadGridData();
        ForbiddenAreas.ApplyToCompetition(this);
        MoveControlsOntoRunnableGround();
        FineRoute.Prepare(this);
    }

    void LoadGridData()
    {
        var loadWatch = System.Diagnostics.Stopwatch.StartNew();
        float scaleFactor = 0.01f;  // <-- prova olika (5, 10, 20 osv)
        string gridName = jsonFileName.EndsWith(".json") ? jsonFileName.Substring(0, jsonFileName.Length - 5) : jsonFileName;

        // Imported maps (MapImport) keep their grid in a map package, in Resources or on disk
        if (MapPackages.IsPackagePath(gridName))
        {
            byte[] packageGrid = MapPackages.LoadBytes(gridName, ".bytes");
            if (packageGrid != null && GridBinary.TryRead(packageGrid, out GridData packageData, out float[,] packageSpeed, out Dictionary<string, float[,]> packageSlopes))
            {
                gridData = packageData;
                speedGrid2D = packageSpeed;
                slopeFactors = packageSlopes;
                // Dark green open in a forest race on a sprint map, shut in a sprint race (before the slope model,
                // which only converts the cells someone can run in)
                RaceGreen.Apply(gridName, speedGrid2D);
                TerrainSpeedModel.Apply(speedGrid2D, slopeFactors);
                StairsSlopes.Apply(gridName, speedGrid2D, slopeFactors, GridBinary.LastHeights);   // quick up, slow down
                Passages.Apply(gridName, speedGrid2D);
                RoadsBesideLines.Apply(gridName, speedGrid2D);   // roads close beside a cliff, fence or shore (forest)
                Tunnels.Apply(gridName, speedGrid2D);
                cellSize = gridData.grid_size * scaleFactor;
                Debug.Log($"PathfindingManager: laddade kartpaketets grid {gridName} på {loadWatch.Elapsed.TotalSeconds:F2} s");
                return;
            }
            Debug.LogError("PathfindingManager: kunde inte läsa grid " + gridName);
            return;
        }

        // Läs den bakade binärfilen om den finns (Editor/GridBinaryBaker.cs skapar den från JSON-filen).
        // Den går mycket fortare att läsa än JSON-filen, som bara används som reserv.
        TextAsset binaryAsset = Resources.Load<TextAsset>("2d-gridJson/" + gridName + GridBinary.Suffix);
        if (binaryAsset != null)
        {
            bool loaded = GridBinary.TryRead(binaryAsset.bytes, out GridData binaryData, out float[,] binarySpeedGrid, out Dictionary<string, float[,]> binarySlopeFactors);
            Resources.UnloadAsset(binaryAsset);
            if (loaded)
            {
                gridData = binaryData;
                speedGrid2D = binarySpeedGrid;
                slopeFactors = binarySlopeFactors;
                TerrainSpeedModel.Apply(speedGrid2D, slopeFactors);
                cellSize = gridData.grid_size * scaleFactor;
                Debug.Log($"PathfindingManager: laddade grid-data (binärt) på {loadWatch.Elapsed.TotalSeconds:F2} s");
                return;
            }
            Debug.LogWarning("PathfindingManager: kunde inte läsa den binära grid-filen, läser JSON i stället.");
        }

        TextAsset jsonAsset = Resources.Load<TextAsset>("2d-gridJson/" + gridName);
        if (jsonAsset == null)
        {
            Debug.LogError("PathfindingManager: no grid called " + gridName + " (the maps are imported maps now)");
            return;
        }
        string jsonText = jsonAsset.text;
        gridData = JsonConvert.DeserializeObject<GridData>(jsonText);
        cellSize = gridData.grid_size * scaleFactor;

        // Konvertera slope_factors
        slopeFactors = new Dictionary<string, float[,]>();
        foreach (var kvp in gridData.slope_factors)
        {
            string dir = kvp.Key;
            float[][] jagged = kvp.Value;
            slopeFactors[dir] = ConvertJaggedArrayTo2D(jagged);
        }

        // Konvertera base_speed_grid
        speedGrid2D = ConvertJaggedArrayTo2D(gridData.base_speed_grid);
        TerrainSpeedModel.Apply(speedGrid2D, slopeFactors);
        Debug.Log($"PathfindingManager: laddade grid-data på {loadWatch.Elapsed.TotalSeconds:F2} s");
    }


    public Vector3 GridToWorldPosition(int i, int j)
    {
        int rows = speedGrid2D.GetLength(0);
        int cols = speedGrid2D.GetLength(1);

        // Beräkna total storlek
        float totalWidth = cols * cellSize;
        float totalHeight = rows * cellSize;   //  ändrat från *1.8f

        // Centrera genom att subtrahera halva bredden/ höjden
        float x = j * cellSize + cellSize / 2f - totalWidth / 2f;
        float y = i * cellSize + cellSize / 2f - totalHeight / 2f;   //  ändrat från *1.8f

        // A cell whose middle is in a house, a garden or a lake but has room beside it: the runner stands in that room
        // (GridSteps, maps imported since 2026-12-02)
        GridSteps steps = GridSteps.For(rows, cols);
        if (steps != null)
        {
            Vector2 offset = steps.Offset(j, i);
            x += offset.x * cellSize;
            y += offset.y * cellSize;
        }

        return new Vector3(x, y, -1f);
    }

    // Where the runner stands at a node of the grid's steps (GridSteps: a cell's own spot, or the spot of a piece of a
    // cell cut by walls, maps imported since 2026-12-10)
    public Vector3 NodeToWorldPosition(GridSteps steps, int node)
    {
        int rows = speedGrid2D.GetLength(0);
        int cols = speedGrid2D.GetLength(1);
        Vector2 spot = steps.SpotOf(node);
        return new Vector3(spot.x * cellSize - cols * cellSize / 2f, spot.y * cellSize - rows * cellSize / 2f, -1f);
    }

    // Whether the loaded grid has cells cut into pieces with spots of their own
    public bool HasPieces
    {
        get
        {
            if (speedGrid2D == null) return false;
            GridSteps steps = GridSteps.For(speedGrid2D);
            return steps != null && steps.HasPieces;
        }
    }

    // Where the runner stands along a path of cells: in a cell cut by a wall, on the piece the steps before reach
    // (GridSteps.NodesAlong); else as GridToWorldPosition
    public List<Vector3> SpotsAlong(List<Vector2Int> path)
    {
        var result = new List<Vector3>(path != null ? path.Count : 0);
        if (path == null) return result;
        // A route made in 2 m cells (FineRoute, forest maps): where its line crosses each cell
        FineRoute.Route fine = FineRoute.Find(path);
        if (fine != null)
        {
            result.AddRange(fine.spots);
            return result;
        }
        GridSteps steps = speedGrid2D != null ? GridSteps.For(speedGrid2D) : null;
        if (steps == null || !steps.HasPieces)
        {
            foreach (Vector2Int c in path) result.Add(GridToWorldPosition(c.y, c.x));
            return result;
        }
        foreach (int node in steps.NodesAlong(path)) result.Add(NodeToWorldPosition(steps, node));
        return result;
    }

    // A control on a cliff, a fence, a boulder or a lake shore is punched from the nearest cell a runner can run on
    // (CourseValidator.RunCell). The circle on the map stays where the course setter put it; only the point the
    // runners head for moves. Called once the grid is loaded, and by relays for each new leg.
    public void MoveControlsOntoRunnableGround()
    {
        if (speedGrid2D == null || controlPoints == null) return;
        CourseData course = CourseLoader.Loaded;
        MapDefinition map = CourseLoader.LoadedMap;
        foreach (Transform point in controlPoints)
        {
            if (point == null) continue;
            Vector2Int cell = WorldToGridPosition(point.position);
            // A control right at a fence or a wall: the side the course setter chose, the same for every player
            if (course != null && map != null && PunchSides.TryGet(course, map.FromWorld(point.position), out CoursePoint side))
            {
                Vector2Int sideCell = WorldToGridPosition(map.ToWorld(side));
                if (CourseValidator.RunCell(speedGrid2D, sideCell).x >= 0) cell = sideCell;
            }
            Vector2Int run = CourseValidator.RunCell(speedGrid2D, cell);
            if (run.x < 0 || run == WorldToGridPosition(point.position)) continue;
            Vector3 world = GridToWorldPosition(run.y, run.x);
            point.position = new Vector3(world.x, world.y, point.position.z);
        }
        if (controlPoints.Count > 0 && controlPoints[0] != null) startPoint = controlPoints[0].position;
    }

    // The grid cell (x = column, y = row) a world position is in
    public Vector2Int WorldToGridPositionCentered(Vector3 worldPos)
    {
        return WorldToGridPosition(worldPos);
    }

    Vector2Int WorldToGridPosition(Vector3 worldPos)
    {
        int rows = speedGrid2D.GetLength(0);
        int cols = speedGrid2D.GetLength(1);

        float totalWidth = cols * cellSize;
        float totalHeight = rows * cellSize;

        // Invertera centrerings-offseten (+ half extents), sen dela med cellSize
        int j = Mathf.FloorToInt((worldPos.x + totalWidth / 2f) / cellSize); // kolumn
        int i = Mathf.FloorToInt((worldPos.y + totalHeight / 2f) / cellSize); // rad

        j = Mathf.Clamp(j, 0, cols - 1);
        i = Mathf.Clamp(i, 0, rows - 1);
        return new Vector2Int(j, i); // x=kolumn=j, y=rad=i
    }




    float[,] ConvertJaggedArrayTo2D(float[][] jaggedArray)
    {
        int rows = jaggedArray.Length;
        int cols = jaggedArray[0].Length;
        float[,] array2D = new float[rows, cols];
        for (int i = 0; i < rows; i++)
            for (int j = 0; j < cols; j++)
                array2D[i, j] = jaggedArray[i][j];
        return array2D;
    }
}
