using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using static GridData;

// Reads the map's points and lines when a 2D race starts, for the forest mistakes (MapFeatureIndex)
public class GeoJsonSpawner : MonoBehaviour
{
    private BoundsData bounds;
    private PathfindingManager pathfindingManager;

    public void LoadJson(BoundsData bounds, PathfindingManager pathfinding)
    {
        pathfindingManager = pathfinding;
        this.bounds = bounds;

        StartCoroutine(LoadRoutine());
    }

    private IEnumerator LoadRoutine()
    {
        // "Run it yourself" (3D) has no 2D runners, and only they make mistakes, so the index is not made there:
        // it reads the whole map file, 40 MB on Fossum (2026-11-26). The map picture is kept.
        // The modes come from the host a moment after the scene loads.
        float waitedFor = 0f;
        while (!ExtraModes.Known && waitedFor < 5f)
        {
            waitedFor += Time.unscaledDeltaTime;
            yield return null;
        }
        if (RunSession.On)
        {
            MapFeatureIndex.Clear();
            Debug.Log("GeoJsonSpawner: 3D race, no index for the forest mistakes made");
            yield break;
        }

        MapDefinition map = CourseLoader.LoadedMap;
        bool packageMap = map != null && !string.IsNullOrEmpty(map.pointsPath) && pathfindingManager.jsonFileName == map.gridName + ".json";

        // The forest mistakes need every point and line object in metres, without rounding to the cell
        int indexGeneration = MapFeatureIndex.Clear();
        var indexFiles = new List<MapFeatures>();
        try
        {
            MapFeatures pointFeatures = packageMap ? MapFeatures.Load(map.pointsPath) : null;
            MapFeatures lineFeatures = packageMap ? MapFeatures.Load(map.linesPath) : null;
            if (pointFeatures != null) indexFiles.Add(pointFeatures);
            if (lineFeatures != null) indexFiles.Add(lineFeatures);
        }
        catch (System.Exception e) { Debug.LogError("MapFeatureIndex: " + e.Message); }
        var indexMap = new MapFeatureIndex.Mapping
        {
            rows = pathfindingManager.speedGrid2D.GetLength(0), cols = pathfindingManager.speedGrid2D.GetLength(1),
            cellSize = pathfindingManager.cellSize,
            minx = bounds.minx, miny = bounds.miny, maxx = bounds.maxx, maxy = bounds.maxy
        };
        float metresPerUnit = pathfindingManager.gridData != null && pathfindingManager.cellSize > 0f
            ? pathfindingManager.gridData.grid_size / pathfindingManager.cellSize : 100f;
        float[,] speedGrid = pathfindingManager.speedGrid2D;
        float[,] heightGrid = GridBinary.LastHeights;
        // What every cell's ground is (marsh, field, green ...), from maps imported since November 2026
        byte[] kinds = null;
        if (map != null && !string.IsNullOrEmpty(map.gridName) && map.gridName.EndsWith("grid") && pathfindingManager.jsonFileName == map.gridName + ".json")
            kinds = MapPackages.LoadBytes(map.gridName.Substring(0, map.gridName.Length - 4) + "kinds", ".bytes");
        Task.Run(() =>
        {
            try { MapFeatureIndex.Build(indexFiles, indexMap, metresPerUnit, speedGrid, heightGrid, kinds, indexGeneration); }
            // Stopping Play mode (or leaving the scene) while the index is built aborts the thread: nothing wrong
            catch (System.Threading.ThreadAbortException) { }
            catch (System.Exception e) { Debug.LogError("MapFeatureIndex: " + e); }
        });
    }
}
