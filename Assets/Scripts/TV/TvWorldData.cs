using System;
using System.IO;
using System.Threading.Tasks;
using MapImport;
using UnityEngine;

// What the 3D view of a TV control is built from: the map package's world layer (world.bytes, written by the map
// import), the heights of its grid and the terrain look in map.json. Maps imported on this computer before the world
// layer existed get it made from the map file kept in their folder the first time it is needed.
// Sprint maps get no TV controls yet; the run-yourself game mode builds them as a town (TvTown).
public static class TvWorldData
{
    public class Data
    {
        public string mapId;
        public WorldLayer layer;
        public TvHeights heights;
        public TerrainLook look;
        public TerrainSpeeds speeds;     // the map's terrain sliders (run-yourself game mode); never null
        public TvTown town;              // sprint maps in the run-yourself game mode: the town; null on forest maps
        public TvSuburbs suburbs;        // forest maps in that mode: their built-up areas, or null
    }

    static Data cached;

    // The map's drawn edge (map.json "boundary", paper mm) in the game's map metres, as the import placed the paper
    static float[] EdgeOf(MapPackageInfo info)
    {
        if (info == null || info.boundary == null || info.boundary.Length < 6 || info.scale <= 0f) return null;
        double mpm = info.scale / 1000.0;
        var xy = new float[info.boundary.Length / 2 * 2];
        for (int i = 0; i + 1 < info.boundary.Length; i += 2)
        {
            xy[i] = (float)(info.boundary[i] * mpm + info.offsetEast);
            xy[i + 1] = (float)(info.boundary[i + 1] * mpm + info.offsetNorth);
        }
        return xy;
    }

    // After a map was built again (Edit map)
    public static void Forget()
    {
        cached = null;
    }

    // The map's points with their symbol names (points.json in the package), or null. Main thread.
    public static byte[] PointsJson(MapDefinition map)
    {
        string root = Root(map);
        return root == null ? null : MapPackages.LoadBytes(root + "points", ".json");
    }

    // The map's contour interval in metres (map.json), 5 when not known. Main thread.
    public static float ContourInterval(MapDefinition map)
    {
        string root = Root(map);
        byte[] json = root == null ? null : MapPackages.LoadBytes(root + "map", ".json");
        try
        {
            MapPackageInfo info = json != null ? JsonUtility.FromJson<MapPackageInfo>(System.Text.Encoding.UTF8.GetString(json)) : null;
            return info != null && info.contourInterval > 0.5f ? info.contourInterval : 5f;
        }
        catch (Exception) { return 5f; }
    }

    // The run-yourself 3D ground the import worked out from the contours (runheights.bytes in the package, unzipped), or
    // null for a map built before 2026-11-25. Main thread.
    public static byte[] RunHeightsBytes(MapDefinition map)
    {
        string root = Root(map);
        return root == null ? null : MapPackages.LoadBytes(root + "runheights", ".bytes");
    }

    // The map's lines with their symbol names (lines.json in the package), or null. Main thread.
    public static byte[] LinesJson(MapDefinition map)
    {
        string root = Root(map);
        return root == null ? null : MapPackages.LoadBytes(root + "lines", ".json");
    }

    static string Root(MapDefinition map)
    {
        string grid = map != null ? map.gridName : null;
        if (string.IsNullOrEmpty(grid) || !MapPackages.IsPackagePath(grid) || !grid.EndsWith("grid", StringComparison.Ordinal)) return null;
        return grid.Substring(0, grid.Length - "grid".Length);
    }

    static string LocalSource(MapDefinition map, out MapPackageInfo info)
    {
        info = null;
        if (map == null || string.IsNullOrEmpty(map.folder)) return null;
        try
        {
            string json = Path.Combine(map.folder, "map.json");
            if (!File.Exists(json)) return null;
            info = JsonUtility.FromJson<MapPackageInfo>(File.ReadAllText(json));
            if (info == null) return null;
            string source = PrivateMaps.SourceFile(map.folder, info);
            return File.Exists(source) ? source : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static TvSuburbs Suburbs(WorldLayer layer, TerrainLook look)
    {
        try { return TvSuburbs.Find(layer, look); }
        catch (Exception e) { Debug.LogWarning("TvWorldData: built-up areas: " + e.Message); return null; }
    }

    // True when a TV control can be shown on the map. town: a sprint map counts too (the run-yourself game mode
    // builds it as a town; TV controls are for forest maps only).
    public static bool HasWorld(MapDefinition map, bool town = false)
    {
        if (map == null || (map.IsSprint && !town)) return false;
        if (cached != null && cached.mapId == map.id) return true;
        string root = Root(map);
        if (root == null) return false;
        if (MapPackages.IsFile(root))
        {
            if (File.Exists(root.Substring(MapPackages.FilePrefix.Length) + "world.bytes")) return true;
            return LocalSource(map, out _) != null;
        }
        return MapPackages.Exists(root + "world", ".bytes");
    }

    // Reads (or makes) the map's world data. Call on the main thread; the heavy part runs in the background.
    public static async Task<Data> LoadAsync(MapDefinition map, bool town = false)
    {
        if (map == null || (map.IsSprint && !town)) return null;
        bool sprint = map.IsSprint;
        string root = Root(map);
        if (root == null) return null;
        bool known = cached != null && cached.mapId == map.id;
        byte[] world = known ? null : MapPackages.LoadBytes(root + "world", ".bytes");
        byte[] grid = known ? null : MapPackages.LoadBytes(map.gridName, ".bytes");
        byte[] json = MapPackages.LoadBytes(root + "map", ".json");
        byte[] linesJson = sprint && !(known && cached.town != null) ? MapPackages.LoadBytes(root + "lines", ".json") : null;
        byte[] pointsJson = sprint || known ? null : MapPackages.LoadBytes(root + "points", ".json");
        TerrainLook look = null;
        MapPackageInfo info = null;
        try
        {
            if (json != null) info = JsonUtility.FromJson<MapPackageInfo>(System.Text.Encoding.UTF8.GetString(json));
            look = info?.look;
        }
        catch (Exception e)
        {
            Debug.LogWarning("TvWorldData: could not read map.json of " + map.id + ": " + e.Message);
        }
        // The look is read every time, since it can be changed in Edit map without building the map again
        TerrainSpeeds speeds = info?.terrain ?? new TerrainSpeeds();
        if (known && (!sprint || cached.town != null))
        {
            TerrainLook now = (look ?? new TerrainLook()).Safe();
            return new Data { mapId = map.id, layer = cached.layer, heights = cached.heights, look = now, speeds = speeds, town = sprint ? cached.town.WithLook(now) : null, suburbs = cached.suburbs?.WithLook(now) };
        }
        if (known)
        {
            // A forest-only read before: the town is still to be worked out
            Data had = cached;   // (cached can be emptied or changed while the town is made)
            TerrainLook now = (look ?? new TerrainLook()).Safe();
            TvTown made = await Task.Run(() => TvTown.Make(had.layer, linesJson, now));
            had.town = made;
            return new Data { mapId = map.id, layer = had.layer, heights = had.heights, look = now, speeds = speeds, town = made };
        }
        string source = world == null ? LocalSource(map, out _) : null;
        string folder = map.folder;
        if (world == null && source == null)
        {
            Debug.LogWarning("TvWorldData: " + map.id + " has no world layer; import the map again to get TV controls");
            return null;
        }
        Data data = await Task.Run(() =>
        {
            WorldLayer layer;
            if (world != null)
            {
                layer = WorldLayer.FromBytes(world);
            }
            else
            {
                // A map imported before the world layer: make it from the map file, like the import does, and keep it
                MapFile file = MapPackageBuilder.ReadMapFile(File.ReadAllBytes(source));
                if (info != null && info.boundary != null && info.boundary.Length >= 6) file.boundary = info.boundary;
                MapExtent whole = MapExtent.Of(file);
                MapExtent extent = MapBoundary.Clip(whole, file.boundary);
                double mpm = file.MetersPerMm;
                double offE = info != null ? info.offsetEast : 1000 - Math.Floor(whole.minX * mpm);
                double offN = info != null ? info.offsetNorth : 1000 - Math.Floor(whole.minY * mpm);
                layer = WorldLayer.Build(file, extent, offE, offN);
                try { File.WriteAllBytes(Path.Combine(folder, "world.bytes"), layer.ToBytes()); }
                catch (Exception) { }
            }
            layer.edge = EdgeOf(info);
            if (!sprint) layer.JoinStreams();
            layer.tunnelPoints = TvUnderpasses.ReadPoints(pointsJson);
            TerrainLook safe = (look ?? new TerrainLook()).Safe();
            return new Data { mapId = map.id, layer = layer, heights = TvHeights.Read(grid), look = safe, speeds = speeds, town = sprint ? TvTown.Make(layer, linesJson, safe) : null, suburbs = sprint ? null : Suburbs(layer, safe) };
        });
        cached = data;
        return data;
    }
}
