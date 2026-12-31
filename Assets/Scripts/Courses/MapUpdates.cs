using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MapImport;
using UnityEngine;

// Maps on this computer that were built before the game's latest map rules (MapPackageInfo.rulesVersion older than
// SymbolRules.RulesVersion), and building them again (2026-12-03, Anders: after an update players did not know that
// they had to open each map in Edit map and save it to get the new walls, heights, tunnels and ramps, so the game
// asks at every start while a map is out of date: MapUpdatePopup).
//  - Maps imported here (own maps, public or private): built again from the map file kept with the map (or, for an
//    old public map, the copy in the player's own cloud files), with the same name, edge, terrain, look and height
//    answers. The map's version (editedAt) stays the same, so nothing is sent to the cloud: other players build
//    shared maps on their own computers with their own rules.
//    Since 2026-12-12 also when only the ready 3D ground (heights, streets, bridges, tunnels) is from an older version:
//    it would otherwise be worked out again at the first race on the map, which took minutes on a big town (Anders).
//  - Copies of maps other players shared are NOT asked about (2026-12-04, Anders: only the player who imported a
//    map should be asked): SharedMaps.Sync downloads and builds them again in the background.
// Maps built into the game are made by the game's owner (Tools > O-Manager > Build imported maps into the game) and
// come with the game's updates, so they are not listed here.
public static class MapUpdates
{
    public class Outdated
    {
        public MapDefinition map;
        public MapPackageInfo info;
        public bool Shared => !string.IsNullOrEmpty(info.sharedBy);
        public string Name => string.IsNullOrEmpty(info.name) ? info.id : info.name;
    }

    // The maps the player uses that were built with older rules. Reads the small map.json files only.
    public static List<Outdated> Find()
    {
        var list = new List<Outdated>();
        try
        {
            MapDefinition.Refresh();
            foreach (MapDefinition map in MapDefinition.All)
            {
                // Only the copies on this computer that the game really uses (a copy older than the built-in map is not)
                if (map == null || !map.isLocal || map.isBorrowed || string.IsNullOrEmpty(map.folder)) continue;
                if (map.playsBuiltIn) continue;   // the finished map came with the game; Edit map builds the copy again when it is saved
                MapPackageInfo info = ReadInfo(map.folder);
                if (info == null || !IsOld(info, map.folder)) continue;
                // Only the player who imported the map is asked (2026-12-04, Anders: he was asked about maps other
                // players had shared). Copies of shared maps are downloaded and built again in the background by
                // SharedMaps.Sync instead.
                if (!string.IsNullOrEmpty(info.sharedBy)) continue;
                // A private map another player gave this one (MapGifts): the owner gives it again when it changes
                if (!string.IsNullOrEmpty(info.givenBy)) continue;
                list.Add(new Outdated { map = map, info = info });
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("MapUpdates: could not look for old maps: " + e.Message);
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    // Built with older map rules than this game's, or its 3D ground is, or with contours too far apart (50 m, 2026-12-31)
    public static bool IsOld(MapPackageInfo info, string folder) =>
        info != null && (info.rulesVersion < SymbolRules.RulesVersion || WrongInterval(info) || RunTownGround.IsOld(info, folder));

    // A contour interval that can't be picked any more: the heights are wrong, so the whole map is built again
    public static bool WrongInterval(MapPackageInfo info) => info.contourInterval > 0 && !ContourIntervals.Allowed(info.contourInterval);

    // Everything but the ready 3D ground is from this game's rules: then only that is made again (GroundAgain), quicker than
    // the whole map and without its map file
    public static bool OnlyGroundIsOld(MapPackageInfo info, string folder) =>
        info != null && info.rulesVersion >= SymbolRules.RulesVersion && !WrongInterval(info) && RunTownGround.IsOld(info, folder)
        && File.Exists(Path.Combine(folder, "grid.bytes")) && File.Exists(Path.Combine(folder, "lines.json")) && File.Exists(Path.Combine(folder, "points.json"));

    // Background thread. map.json is written last: cut off before that, the map is still old and done again next time
    public static void GroundAgain(string folder, MapPackageInfo info, Action<string, float> progress)
    {
        MapPackageBuilder.ApplyHeightAnswers(folder, info, info.heightAnswers, progress);
        info.groundVersion = RunTownGround.Newest(info.mapType);   // (also when the contours could not be solved: not asked again)
        MapPackageBuilder.WriteInfo(folder, info);
    }

    public static MapPackageInfo ReadInfo(string folder)
    {
        try
        {
            string json = Path.Combine(folder, "map.json");
            return File.Exists(json) ? JsonUtility.FromJson<MapPackageInfo>(File.ReadAllText(json)) : null;
        }
        catch
        {
            return null;
        }
    }

    // ---- Building a map again (shared with Edit map) ----

    // Builds the map again from its file into <folder>.rebuild, keeping who sent it, its version and so on. Slow:
    // call on a background thread. Returns the new map.json (already written into <folder>.rebuild).
    public static MapPackageInfo BuildNextTo(string folder, MapPackageInfo old, byte[] source, string name, string mapType,
        double[] edge, TerrainSpeeds terrain, TerrainLook look, double[] answers, string newSourceName, byte[] ownPng,
        Action<string, float> progress, double contourInterval = 0)
    {
        MapFile file = MapPackageBuilder.ReadMapFile(source);
        file.contourInterval = contourInterval > 0 ? contourInterval : old.contourInterval;   // (one not allowed: SymbolRules.Equidistance)
        file.boundary = edge;
        file.terrain = terrain;
        file.look = look;
        file.heightAnswers = answers;
        MapPackage package = MapImportPanel.BuildPackage(file, name, mapType, ownPng,
            progress == null ? null : (Action<string, float>)((step, share) => progress(step, share * 0.85f)));
        MapPackageInfo i = package.info;
        i.id = old.id;
        i.sourceFile = newSourceName ?? old.sourceFile;
        i.author = old.author;
        i.created = old.created;
        i.permissionConfirmed = old.permissionConfirmed;
        i.isPrivate = old.isPrivate;
        // A new map file is sent to the cloud again the next time a lobby races on the private map
        i.privateSourceKey = newSourceName != null ? "" : old.privateSourceKey;
        i.sharedBy = old.sharedBy;
        i.sharedAt = old.sharedAt;
        i.givenBy = old.givenBy;
        i.givenByName = old.givenByName;
        i.givenOpen = old.givenOpen;
        i.sender = old.sender;
        i.ownerClub = old.ownerClub;
        i.contact = old.contact;
        i.editedAt = old.editedAt;
        i.heightAnswers = HeightAnswers.Clean(answers);
        string building = folder + MapPackages.RebuildSuffix;
        if (Directory.Exists(building)) Directory.Delete(building, true);
        MapPackageBuilder.WriteFolder(building, package, ownPng,
            progress == null ? null : (Action<string, float>)((step, share) => progress(step, 0.85f + share * 0.15f)));
        // The map file is kept with the map (the new version when one was picked)
        File.WriteAllBytes(PrivateMaps.SourceFile(building, i), source);
        return i;
    }

    // The same with every setting as it was: only the game's rules are newer
    public static MapPackageInfo BuildSameNextTo(string folder, MapPackageInfo info, byte[] source, byte[] ownPng, Action<string, float> progress) =>
        BuildNextTo(folder, info, source, string.IsNullOrEmpty(info.name) ? info.id : info.name,
            string.IsNullOrEmpty(info.mapType) ? "forest" : info.mapType,
            info.boundary != null && info.boundary.Length >= 6 ? info.boundary : null,
            info.terrain != null ? info.terrain.Copy() : new TerrainSpeeds(),
            info.look != null ? info.look.Safe() : new TerrainLook(),
            HeightAnswers.Clean(info.heightAnswers), null, ownPng, progress);

    // Main thread, after BuildNextTo: the new folder takes the old one's place and the game forgets what it had loaded
    public static void SwapIn(MapDefinition map, string folder, byte[] ownPng)
    {
        string building = folder + MapPackages.RebuildSuffix;
        if (ownPng != null)
        {
            try { MapPackages.WriteThumbnail(building, ownPng); }
            catch (Exception e) { Debug.LogWarning("MapUpdates: no thumbnail: " + e.Message); }
        }
        // map.json first: if the rest of the old folder can't be deleted (a file in use) or the game is closed here,
        // the finished new folder is moved in at the next start (MapPackages.RescueRebuilt)
        File.Delete(Path.Combine(folder, "map.json"));
        Directory.Delete(folder, true);
        Directory.Move(building, folder);
        if (map != null)
        {
            MapGrid.Forget(map.gridName);
            MapPlayArea.Forget(map.id);
        }
        TvWorldData.Forget();
        RunContours.Forget();
        MapPackages.ForgetCached(folder);
    }

    // ---- Updating ----

    // What the update is doing, for the loading window (set from background threads too)
    public class Progress
    {
        public volatile int index;          // the map being updated, from 0
        public volatile int count;
        public volatile string mapName = "";
        public volatile string step = "";
        public volatile float share;        // of the map being updated, 0..1
        public float Overall => count == 0 ? 1f : Mathf.Clamp01((index + Mathf.Clamp01(share)) / count);
    }

    public class Result
    {
        public int updated;
        public readonly List<string> problems = new List<string>();   // "<map>: <why>"
        public int removed;   // shared copies no longer shared by anyone, deleted
    }

    // Builds every listed map again, one at a time. Never throws.
    public static async Task<Result> UpdateAsync(List<Outdated> maps, Progress progress)
    {
        var result = new Result();
        progress.count = maps.Count;
        bool listingFetched = false, listingFailed = false;
        bool shared = maps.Exists(m => m.Shared);
        if (shared) progress.step = "Waiting for a download of shared maps to finish";
        await SharedMaps.HoldAsync(shared);
        try
        {
            for (int n = 0; n < maps.Count; n++)
            {
                Outdated o = maps[n];
                progress.index = n;
                progress.mapName = o.Name;
                progress.share = 0f;
                progress.step = "Starting";
                try
                {
                    if (o.Shared)
                    {
                        if (!listingFetched && !listingFailed)
                        {
                            progress.step = "Looking for the map in the cloud";
                            try
                            {
                                await SharedMaps.FetchListingAsync();
                                listingFetched = true;
                            }
                            catch (Exception e)
                            {
                                listingFailed = true;
                                Debug.LogWarning("MapUpdates: no list of shared maps: " + e.Message);
                            }
                        }
                        if (listingFailed) throw new Exception("could not reach the cloud to download it again (no internet?)");
                        bool got = await SharedMaps.RedownloadAsync(o.info, (step, share) => { progress.step = step; progress.share = share; });
                        if (got)
                        {
                            result.updated++;
                            MapGrid.Forget(o.map.gridName);
                            MapPlayArea.Forget(o.map.id);
                            TvWorldData.Forget();
                            RunContours.Forget();
                            MapPackages.ForgetCached(o.map.folder);
                        }
                        else result.removed++;   // nobody shares it any more: the old copy was deleted
                    }
                    else
                    {
                        await UpdateOwnAsync(o, progress);
                        result.updated++;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("MapUpdates: could not update " + o.Name + ": " + e);
                    result.problems.Add(o.Name + ": " + CloudCourses.Describe(e));
                }
                finally
                {
                    MapDefinition.Refresh();
                }
            }
        }
        finally
        {
            SharedMaps.Release();
            progress.index = maps.Count;
            progress.share = 0f;
        }
        return result;
    }

    // A map imported on this computer: built again from its file with the same settings
    static async Task UpdateOwnAsync(Outdated o, Progress progress)
    {
        string folder = o.map.folder;
        MapPackageInfo info = o.info;
        if (OnlyGroundIsOld(info, folder))
        {
            await Task.Run(() => GroundAgain(folder, info, (step, share) => { progress.step = step; progress.share = share; }));
            MapGrid.Forget(o.map.gridName);
            MapPlayArea.Forget(o.map.id);
            TvWorldData.Forget();
            RunContours.Forget();
            progress.share = 1f;
            Debug.Log("MapUpdates: " + o.Name + ": 3D ground made again");
            return;
        }
        string sourcePath = PrivateMaps.SourceFile(folder, info);
        byte[] source;
        if (File.Exists(sourcePath))
        {
            progress.step = "Reading the map file";
            source = await Task.Run(() => File.ReadAllBytes(sourcePath));
        }
        else
        {
            if (info.isPrivate) throw new Exception("the map file is not kept with this map. Import the map again.");
            progress.step = "Downloading the map file from the cloud";
            source = await CloudMaps.LoadOwnSourceAsync(info.id, Path.GetExtension(sourcePath));
            await Task.Run(() => File.WriteAllBytes(sourcePath, source));
        }
        byte[] ownPng = null;
        if (info.ownPicture)
        {
            string png = Path.Combine(folder, "picture.png");
            ownPng = await Task.Run(() => File.Exists(png) ? File.ReadAllBytes(png) : null);
        }
        string name = o.Name;
        progress.step = "Building the map";
        await Task.Run(() => BuildSameNextTo(folder, info, source, ownPng, (step, share) => { progress.step = step; progress.share = share; }));
        progress.step = "Putting the new map in place";
        SwapIn(o.map, folder, ownPng);
        progress.share = 1f;
        Debug.Log("MapUpdates: " + name + " built again with map rules " + SymbolRules.RulesVersion);
    }
}
