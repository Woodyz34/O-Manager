using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MapImport;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Services.Authentication;
using Unity.Services.CloudSave;
using Unity.Services.CloudSave.Models;
using UnityEngine;
using UnityEngine.Networking;
using PlayerData = Unity.Services.CloudSave.Models.Data.Player;

// Maps players have imported, shared with everyone through Unity Cloud until they are built into the game.
//
// When a player imports a map, the map file is already sent in to Cloud Save Player Files (CloudMaps). Those files
// are private, so sharing adds two things:
//  - the player's Public data key "sharedMaps": the maps they share (name, type, contour interval, map edge, and the
//    keys of their files). No contact details: those stay in the private map-<id>-info.json.
//    "coursesUpdated" is set too, so the lobby's course query (CloudCourses) finds the player and returns this key.
//  - the Cloud Code script SharedMapFiles (Docs/cloud-code/SharedMapFiles.js, pasted into the Unity Cloud dashboard),
//    which hands out short-lived download links to the map-<id>-source / map-<id>-picture.png files of a player.
// Other computers download the map file and build the map from it themselves (MapImportPanel.BuildPackage), into
// <persistent data>/Maps/<id>/ with map.json "sharedBy" set, so it works like a map imported there.
//
// When the map has been built into the game (a MapDefinition in Resources with the same id and the same version or a
// later one), the downloaded copies are deleted, and the sharing player's game takes the map out of "sharedMaps" and
// deletes its files in the cloud. When the player edits the map afterwards (MapEditPanel), the new version is sent in
// and shared again, and used instead of the built-in one, until it is built in as well (2026-11-20).
// The game's owner's Unity also deletes the files when a sent-in map is imported (SentMapsDownloader).
public static class SharedMaps
{
    public const string SharedKey = "sharedMaps";
    const string ScriptName = "SharedMapFiles";
    const string HaveSharedPref = "SharedMaps.HaveShared";   // this player has shared a map (so there may be something to tidy)

    // Every player's game downloads and builds what other players share, so what one player can make everybody
    // else's computer do is limited: how many maps of one player are taken, how big a file may be, and how many
    // maps are fetched in one go (the rest come the next time the game looks).
    const int MaxMapsPerOwner = 100;   // (a player can share CloudLimits.MaxMaps; some had more before) Unity keeps at most 200 files per player, two per map: no real limit
    const int MaxDownloadsPerSync = 15;
    public const long MaxSourceBytes = 150L * 1024 * 1024;
    public const long MaxPictureBytes = 80L * 1024 * 1024;

    [Serializable]
    public class SharedMap
    {
        public string id;
        public string name;
        public string mapType;
        public string author;
        public string sourceKey;          // map-<id>-source.<ext>
        public string pictureKey;         // map-<id>-picture.png, or null when the game draws the picture
        public long sourceBytes;          // of the map file as it is on the computer (it lies gzipped in the cloud)
        public double contourInterval;
        public double[] boundary;         // paper mm, or null for the whole map
        public TerrainLook look;          // ground, trees and undergrowth for the 3D view, or null for the normal look
        public TerrainSpeeds terrain;     // the terrain sliders, or null for the normal speeds (maps shared before them)
        public double[] heightAnswers;    // answers about uncertain contours (Edit map), or null
        public long sharedAt;             // unix seconds
        public long editedAt;             // the map's version (MapPackageInfo.editedAt); 0 for maps shared before versions
        [JsonIgnore] public string ownerId;
    }

    // Raised on the main thread when a shared map has been downloaded (or a copy removed): lists of maps and courses
    // should be shown again
    public static event Action Changed;

    public static bool Busy { get; private set; }
    public static string Downloading { get; private set; }   // name of the map being downloaded, or null

    static readonly List<SharedMap> others = new List<SharedMap>();
    static readonly HashSet<string> failed = new HashSet<string>();   // ownerId/id tried this session without luck
    static bool checkedThisSession;

    // ---- Sharing (the player who imported the map) ----

    public static async Task ShareAsync(MapPackageInfo info, string sourceKey, string pictureKey, long sourceBytes)
    {
        List<SharedMap> mine = await LoadMineAsync();
        mine.RemoveAll(m => m.id == info.id);
        mine.Add(new SharedMap
        {
            id = info.id,
            name = info.name,
            mapType = info.mapType,
            author = info.author,
            sourceKey = sourceKey,
            pictureKey = pictureKey,
            sourceBytes = sourceBytes,
            contourInterval = info.contourInterval,
            boundary = info.boundary != null && info.boundary.Length >= 6 ? info.boundary : null,
            terrain = info.terrain != null && !info.terrain.IsDefault() ? info.terrain.Copy() : null,
            look = info.look != null && !info.look.IsDefault() ? info.look.Safe() : null,
            heightAnswers = HeightAnswers.Clean(info.heightAnswers),
            sharedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            editedAt = info.editedAt
        });
        await SaveMineAsync(mine);
        PlayerPrefs.SetInt(HaveSharedPref, 1);
        Debug.Log("SharedMaps: sharing " + info.name + " (" + info.id + ") with everyone");
    }

    // Why this player can not share this map (new, or a new version of one that is shared) with files of this size, or
    // null. What has been built into the game is taken away first. Throws when the cloud can not be reached.
    public static async Task<string> LimitProblemAsync(string id, long bytes)
    {
        await CloudCourses.SignInAsync();
        PlayerPrefs.SetInt(HaveSharedPref, 1);
        await CleanUpMineAsync();
        List<SharedMap> mine = await LoadMineAsync();
        bool shared = mine.RemoveAll(m => m.id == id) > 0;
        long others = 0, old = 0;
        foreach (FileItem f in await CloudSaveService.Instance.Files.Player.ListAllAsync())
        {
            if (CloudMaps.IsFileOf(f.Key, "map-" + id + "-")) old += f.Size;
            else others += f.Size;
        }
        return CloudLimits.MapProblem(mine.Count, others, shared, old, bytes);
    }

    // My own list came with everyone's: this account shares maps, perhaps from another computer, so this one can tidy
    // them away too when they have been built into the game (2026-12-31)
    public static void MineListed(string json)
    {
        if (json != null && json.Length > 2 && PlayerPrefs.GetInt(HaveSharedPref, 0) == 0) PlayerPrefs.SetInt(HaveSharedPref, 1);
    }

    // Takes a map out of this player's shared maps (it was made private)
    public static async Task UnshareAsync(string id)
    {
        List<SharedMap> mine = await LoadMineAsync();
        if (mine.RemoveAll(m => m.id == id) > 0) await SaveMineAsync(mine);
    }

    static async Task<List<SharedMap>> LoadMineAsync()
    {
        var loaded = await CloudSaveService.Instance.Data.Player.LoadAsync(new HashSet<string> { SharedKey },
            new PlayerData.LoadOptions(new PlayerData.PublicReadAccessClassOptions()));
        if (loaded.TryGetValue(SharedKey, out Item item))
        {
            try
            {
                return JsonConvert.DeserializeObject<List<SharedMap>>(item.Value.GetAs<string>()) ?? new List<SharedMap>();
            }
            catch (Exception e)
            {
                Debug.LogWarning("SharedMaps: could not read my shared maps: " + e.Message);
            }
        }
        return new List<SharedMap>();
    }

    static async Task SaveMineAsync(List<SharedMap> mine)
    {
        var data = new Dictionary<string, object>
        {
            { SharedKey, JsonConvert.SerializeObject(mine) },
            { "coursesUpdated", DateTimeOffset.UtcNow.ToUnixTimeSeconds() }   // so the course query finds this player
        };
        await CloudSaveService.Instance.Data.Player.SaveAsync(data, new PlayerData.SaveOptions(new PlayerData.PublicWriteAccessClassOptions()));
    }

    // A map built into the game in this version (or a later one) is no longer shared. A version edited after the map
    // was built in is shared again until that version is built in too (2026-11-20, Anders).
    static bool IsBuiltIn(string id, long version) => MapDefinition.BuiltInFrom(id, version);

    // ---- Listing (called by CloudCourses with every player the course query returns) ----

    // Called with the "sharedMaps" value of each player. Afterwards Sync downloads what is missing.
    // A map that some player shares (seen in the last course query): everyone can get it
    public static bool IsListed(string mapId) => !string.IsNullOrEmpty(mapId) && others.Exists(m => m.id == mapId);

    // The name of a shared map, or null
    public static string ListedName(string mapId)
    {
        SharedMap map = string.IsNullOrEmpty(mapId) ? null : others.Find(m => m.id == mapId);
        return map != null ? map.name : null;
    }

    public static void BeginListing()
    {
        others.Clear();
        listedOwners.Clear();
    }

    // Players whose shared maps were listed: a downloaded copy of theirs that they no longer share was made
    // private (or deleted) and is deleted here too
    static readonly HashSet<string> listedOwners = new HashSet<string>();

    public static void AddListed(string ownerId, string json)
    {
        try
        {
            List<SharedMap> list = JsonConvert.DeserializeObject<List<SharedMap>>(json);
            if (list == null) return;
            listedOwners.Add(ownerId);
            list.RemoveAll(m => m == null);
            list.Sort((a, b) => b.sharedAt.CompareTo(a.sharedAt));   // the newest first, in case there are too many
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            int taken = 0;
            foreach (SharedMap m in list)
            {
                if (!ValidId(m.id) || !ValidSourceKey(m.id, m.sourceKey)) continue;
                if (!string.IsNullOrEmpty(m.pictureKey) && m.pictureKey != "map-" + m.id + "-picture.png") continue;
                if (m.sourceBytes > MaxSourceBytes) continue;
                if (taken >= MaxMapsPerOwner) break;
                taken++;
                // Written by the other player's game: nothing is shown or used as it is
                m.name = CourseData.SafeText(m.name, 40);
                // Not for anyone until its owner has changed the name (RudeNames). A copy already here is deleted like one that is no longer shared
                if (ChatFilter.RudeName(m.name)) continue;
                if (m.name.Length == 0) m.name = m.id;
                m.author = CourseData.SafeText(m.author, 40);
                if (m.sharedAt > now) m.sharedAt = now;
                if (double.IsNaN(m.contourInterval) || m.contourInterval < 0 || m.contourInterval > 100) m.contourInterval = 0;
                m.heightAnswers = HeightAnswers.Clean(m.heightAnswers);
                if (m.boundary != null && (m.boundary.Length > 400 || Array.Exists(m.boundary, v => double.IsNaN(v) || double.IsInfinity(v)))) m.boundary = null;
                m.ownerId = ownerId;
                others.Add(m);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("SharedMaps: skipped unreadable shared maps from " + ownerId + ": " + e.Message);
        }
    }

    // map-<id>-source.ocd / .omap / .xmap and nothing else
    static bool ValidSourceKey(string id, string key)
    {
        if (key == null) return false;
        string start = "map-" + id + "-source.";
        if (!key.StartsWith(start, StringComparison.Ordinal)) return false;
        string extension = key.Substring(start.Length);
        return extension == "ocd" || extension == "omap" || extension == "xmap";
    }

    static bool ValidId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 48) return false;
        foreach (char c in id)
            if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-')) return false;
        return true;
    }

    // Once per game start: look for shared maps (the course query) and download them. The lobby's course list does
    // the same query when it opens, and that also starts a Sync.
    public static async void CheckOnce()
    {
        if (checkedThisSession) return;
        checkedThisSession = true;
        try
        {
            CourseLibrary.SetCommunity(await CloudCourses.FetchCommunityAsync());
        }
        catch (Exception e)
        {
            checkedThisSession = false;   // try again next time the main menu opens
            Debug.LogWarning("SharedMaps: could not look for shared maps: " + e.Message);
        }
    }

    // In a lobby whose course is on a map this player does not have yet (the host just imported it): look for shared
    // maps again, at most every 30 seconds, so the new one is downloaded and the race can start (2026-11-19)
    static float lastRefresh = -1000f;
    public static async void RefreshForLobby()
    {
        if (Busy || Time.realtimeSinceStartup - lastRefresh < 30f) return;
        lastRefresh = Time.realtimeSinceStartup;
        try
        {
            CourseLibrary.SetCommunity(await CloudCourses.FetchCommunityAsync());
        }
        catch (Exception e)
        {
            Debug.LogWarning("SharedMaps: could not look for the lobby's map: " + e.Message);
        }
    }

    // ---- Downloading (everyone else) ----

    // Downloads and builds the shared maps this computer lacks, one at a time. Runs on the main thread (the heavy
    // work is on background threads). Never throws.
    public static async void Sync()
    {
        if (Busy || held) return;
        Busy = true;
        try
        {
            RemoveBuiltInCopies();
            await CleanUpMineAsync();
            string me = CloudCourses.PlayerId;
            int downloads = 0;
            foreach (SharedMap m in new List<SharedMap>(others))
            {
                if (held) break;   // the player's own maps first (MapUpdates); Release goes on with the rest
                if (m.ownerId == me || IsBuiltIn(m.id, m.editedAt) || failed.Contains(m.ownerId + "/" + m.id)) continue;
                if (downloads >= MaxDownloadsPerSync) break;   // the rest the next time
                MapPackageInfo local = ReadLocal(m.id);
                if (local != null)
                {
                    // Already here, or a map with the same id imported on this computer (that one is kept). A copy
                    // built with older map rules than this game's is downloaded and built again, without asking
                    // (2026-12-04: only the player who imported a map is asked to update it, MapUpdatePopup)
                    bool oldRules = MapUpdates.IsOld(local, Path.Combine(MapPackages.LocalRoot, m.id));
                    if (local.sharedBy != m.ownerId || (local.sharedAt >= m.sharedAt && !oldRules)) continue;
                }
                try
                {
                    downloads++;
                    Downloading = m.name;
                    Changed?.Invoke();
                    // Only its 3D ground is old: made from the copy here, nothing to download
                    if (local != null && local.sharedAt >= m.sharedAt && MapUpdates.OnlyGroundIsOld(local, Path.Combine(MapPackages.LocalRoot, m.id)))
                    {
                        string here = Path.Combine(MapPackages.LocalRoot, m.id);
                        await Task.Run(() => MapUpdates.GroundAgain(here, local, null));
                    }
                    else await DownloadAndBuild(m);
                    if (local != null)
                    {
                        // A copy that was already here: the game forgets what it had loaded of the old one
                        string folder = Path.Combine(MapPackages.LocalRoot, m.id);
                        MapGrid.Forget(MapPackages.FilePrefix + folder.Replace('\\', '/') + "/grid");
                        MapPlayArea.Forget(m.id);
                        TvWorldData.Forget();
                        RunContours.Forget();
                        MapPackages.ForgetCached(folder);
                    }
                    // Once per map version on this computer (2026-12-18, Anders: the ML test toast came at every start, even in the
                    // intro): the log says why it was fetched again
                    string toastKey = "SharedMaps.Toast." + m.id + "." + m.sharedAt;
                    Debug.Log("SharedMaps: " + m.name + (local != null ? " updated" : " downloaded") + " (shared " + m.sharedAt + ", edited " + m.editedAt + ", built in " + MapDefinition.BuiltInVersion(m.id) + ")");
                    if (PlayerPrefs.GetInt(toastKey, 0) == 0)
                    {
                        PlayerPrefs.SetInt(toastKey, 1);
                        UIToast.Show(local != null ? "The shared map " + m.name + " was updated." : "The map " + m.name + " was downloaded: a player shared it.", 5f);
                    }
                }
                catch (Exception e)
                {
                    failed.Add(m.ownerId + "/" + m.id);
                    Debug.LogWarning("SharedMaps: could not get the shared map " + m.name + " (" + m.id + "): " + e);
                }
                finally
                {
                    Downloading = null;
                    MapDefinition.Refresh();
                    Changed?.Invoke();
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("SharedMaps: " + e);
        }
        finally
        {
            Busy = false;
        }
    }

    // ---- Building copies again after a game update (MapUpdates, 2026-12-03) ----

    static bool held;      // MapUpdates is updating the maps: no new background work meanwhile
    static bool holdsBusy;

    // Keeps new background work from starting until Release. wait: also waits for a running Sync to finish its map; only
    // needed when shared copies are updated too. The player's own maps lie in folders of their own and go on beside it
    // (2026-12-12, Anders: his six small maps stood still for minutes behind another player's 15 x 13 km map).
    public static async Task HoldAsync(bool wait)
    {
        held = true;
        if (!wait) return;
        while (Busy) await Task.Yield();
        Busy = holdsBusy = true;
    }

    public static void Release()
    {
        held = false;
        if (holdsBusy)
        {
            holdsBusy = Busy = false;
            Downloading = null;
        }
        Changed?.Invoke();
        Sync();   // what a Sync skipped while held (new shared maps), in the background as usual
    }

    // The course query again, which lists what every player shares now (without starting a Sync: called while held)
    public static async Task FetchListingAsync()
    {
        CourseLibrary.SetCommunity(await CloudCourses.FetchCommunityAsync());
    }

    // Downloads a shared map again and builds it with this game's rules. False when nobody shares it any more: then
    // the old copy is deleted (it is only a copy of another player's map; a later Sync gets it again if it comes back).
    public static async Task<bool> RedownloadAsync(MapPackageInfo local, Action<string, float> progress)
    {
        SharedMap m = others.Find(x => x.id == local.id && x.ownerId == local.sharedBy)
                      ?? others.Find(x => x.id == local.id && x.ownerId != CloudCourses.PlayerId);
        if (m == null)
        {
            string folder = Path.Combine(MapPackages.LocalRoot, local.id);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Debug.Log("SharedMaps: " + local.name + " is not shared by anyone any more; the old copy was deleted");
            return false;
        }
        Downloading = m.name;
        Changed?.Invoke();
        try
        {
            await DownloadAndBuild(m, progress);
        }
        finally
        {
            Downloading = null;
            Changed?.Invoke();
        }
        return true;
    }

    static MapPackageInfo ReadLocal(string id)
    {
        string json = Path.Combine(MapPackages.LocalRoot, id, "map.json");
        if (!File.Exists(json)) return null;
        try { return JsonUtility.FromJson<MapPackageInfo>(File.ReadAllText(json)); }
        catch { return null; }
    }

    // progress (optional, may be called from a background thread): what is done and how far, 0..1. The download is
    // the first 40 %, building the map the rest.
    static async Task DownloadAndBuild(SharedMap m, Action<string, float> progress = null)
    {
        Debug.Log($"SharedMaps: downloading {m.name} ({m.id}, {m.sourceBytes / 1024} kB) shared by {m.ownerId}");
        var keys = new List<string> { m.sourceKey };
        if (!string.IsNullOrEmpty(m.pictureKey)) keys.Add(m.pictureKey);
        progress?.Invoke("Asking for the download", 0f);
        JObject links = await FileLinks(m.ownerId, keys);
        bool hasPicture = !string.IsNullOrEmpty(m.pictureKey);
        float sourcePart = hasPicture ? 0.3f : 0.4f;
        byte[] source = await Download(links, m.sourceKey,
            progress == null ? null : (Action<float>)(p => progress("Downloading the map file", p * sourcePart)));
        byte[] ownPng = !hasPicture ? null : await Download(links, m.pictureKey,
            progress == null ? null : (Action<float>)(p => progress("Downloading the map picture", 0.3f + p * 0.1f)), MaxPictureBytes);

        string target = Path.Combine(MapPackages.LocalRoot, m.id);
        string building = target + MapPackages.DownloadSuffix;
        string sourceName = m.sourceKey.Substring(("map-" + m.id + "-").Length);
        await Task.Run(() =>
        {
            MapFile file = MapPackageBuilder.ReadMapFile(source);
            if (m.contourInterval > 0) file.contourInterval = m.contourInterval;
            if (m.boundary != null && m.boundary.Length >= 6) file.boundary = m.boundary;
            file.terrain = m.terrain;
            file.look = m.look;
            file.heightAnswers = HeightAnswers.Clean(m.heightAnswers);
            string type = m.mapType == "sprint" || m.mapType == "both" ? m.mapType : "forest";
            MapPackage package = MapImportPanel.BuildPackage(file, m.name, type, ownPng,
                progress == null ? null : (Action<string, float>)((step, share) => progress(step, 0.4f + share * 0.85f * 0.6f)));
            package.info.id = m.id;
            package.info.sourceFile = sourceName;
            package.info.author = m.author;
            package.info.permissionConfirmed = true;   // confirmed by the player who shared it
            package.info.sharedBy = m.ownerId;
            package.info.sharedAt = m.sharedAt;
            package.info.editedAt = m.editedAt;
            // Built next to the real folder and moved in when done, so a half-built map is never listed
            if (Directory.Exists(building)) Directory.Delete(building, true);
            MapPackageBuilder.WriteFolder(building, package, ownPng,
                progress == null ? null : (Action<string, float>)((step, share) => progress(step, 0.4f + (0.85f + share * 0.15f) * 0.6f)));
            foreach (string line in package.log) Debug.Log("SharedMaps: " + line);
        });
        if (ownPng != null)
        {
            try { MapPackages.WriteThumbnail(building, ownPng); }
            catch (Exception e) { Debug.LogWarning("SharedMaps: no thumbnail: " + e.Message); }
        }
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.Move(building, target);
        Debug.Log("SharedMaps: " + m.name + " is ready in " + target);
    }

    // Deletes downloaded copies of maps that are now built into the game
    static void RemoveBuiltInCopies()
    {
        try
        {
            if (!Directory.Exists(MapPackages.LocalRoot)) return;
            bool removed = false;
            foreach (string folder in Directory.GetDirectories(MapPackages.LocalRoot))
            {
                string name = Path.GetFileName(folder);
                if (name.EndsWith(MapPackages.DownloadSuffix))
                {
                    Directory.Delete(folder, true);   // left over from a download that was cut off
                    continue;
                }
                MapPackageInfo info = ReadLocal(name);
                if (info == null || string.IsNullOrEmpty(info.sharedBy)) continue;
                bool builtIn = IsBuiltIn(info.id, info.editedAt);
                bool withdrawn = listedOwners.Contains(info.sharedBy) && !others.Exists(m => m.ownerId == info.sharedBy && m.id == info.id);
                if (!builtIn && !withdrawn) continue;
                Directory.Delete(folder, true);
                removed = true;
                Debug.Log("SharedMaps: " + info.name + (builtIn ? " is built into the game now" : " is no longer shared by the player who imported it") + "; the downloaded copy was deleted");
            }
            if (removed)
            {
                MapDefinition.Refresh();
                Changed?.Invoke();
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("SharedMaps: could not tidy the downloaded maps: " + e.Message);
        }
    }

    // The sharing player's side: maps of mine that are built into the game now are taken out of the cloud
    static async Task CleanUpMineAsync()
    {
        if (!CloudCourses.IsSignedIn || PlayerPrefs.GetInt(HaveSharedPref, 0) == 0) return;
        List<SharedMap> mine = await LoadMineAsync();
        List<SharedMap> done = mine.FindAll(m => IsBuiltIn(m.id, m.editedAt));
        if (done.Count == 0) return;
        List<FileItem> files = await CloudSaveService.Instance.Files.Player.ListAllAsync();
        foreach (SharedMap m in done)
        {
            string prefix = "map-" + m.id + "-";
            foreach (FileItem f in files)
            {
                if (!CloudMaps.IsFileOf(f.Key, prefix)) continue;
                try { await CloudSaveService.Instance.Files.Player.DeleteAsync(f.Key); }
                catch (Exception e) { Debug.LogWarning("SharedMaps: could not delete " + f.Key + ": " + e.Message); }
            }
            Debug.Log("SharedMaps: " + m.name + " is built into the game now; it was taken out of the cloud");
        }
        mine.RemoveAll(m => done.Contains(m));
        await SaveMineAsync(mine);
    }

    // ---- Unity Cloud calls ----

    // Asks the Cloud Code script for download links to a player's map files: { "<key>": { signedUrl, httpMethod, requiredHeaders } }
    internal static async Task<JObject> FileLinks(string ownerId, List<string> keys)
    {
        string url = "https://cloud-code.services.api.unity.com/v1/projects/" + Application.cloudProjectId + "/scripts/" + ScriptName;
        string body = JsonConvert.SerializeObject(new { @params = new { ownerId, keys = string.Join(",", keys) } });
        using (var request = new UnityWebRequest(url, "POST"))
        {
            request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(body));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Authorization", "Bearer " + AuthenticationService.Instance.AccessToken);
            await Send(request);
            if (request.result != UnityWebRequest.Result.Success)
            {
                // The script says no (for instance a private map this player has not been let in to yet)
                string said = ScriptError(request.downloadHandler.text);
                if (said != null) throw new Exception(said);
                string why = request.responseCode == 404
                    ? "the Cloud Code script " + ScriptName + " is not set up in Unity Cloud yet (see Docs/cloud-code/SharedMapFiles.js)"
                    : request.responseCode + " " + request.error + ": " + request.downloadHandler.text;
                throw new Exception("Could not get the download links: " + why);
            }
            JObject response = JObject.Parse(request.downloadHandler.text);
            if (!(response["output"] is JObject output) || !(output["files"] is JObject files))
                throw new Exception("Unexpected answer from " + ScriptName + ": " + request.downloadHandler.text);
            return files;
        }
    }

    // The message a Cloud Code script threw, or null
    static string ScriptError(string body)
    {
        try
        {
            JObject answer = JObject.Parse(body);
            string detail = (string)answer["detail"] ?? (string)answer["message"];
            if (detail != null && detail.Contains("Not let in")) return "Not let in yet";
        }
        catch { /* not JSON */ }
        return null;
    }

    // maxBytes: a download that grows past this is cut off (a file far bigger than any real map)
    internal static async Task<byte[]> Download(JObject links, string key, Action<float> progress = null, long maxBytes = MaxSourceBytes)
    {
        if (!(links[key] is JObject link) || string.IsNullOrEmpty((string)link["signedUrl"]))
            throw new Exception("No download link for " + key + " (the file is not in the cloud any more?)");
        using (var request = new UnityWebRequest((string)link["signedUrl"], (string)link["httpMethod"] ?? "GET"))
        {
            request.downloadHandler = new DownloadHandlerBuffer();
            if (link["requiredHeaders"] is JObject headers)
            {
                foreach (var h in headers)
                {
                    string value = h.Value is JArray list ? string.Join(",", list) : (string)h.Value;
                    if (!string.IsNullOrEmpty(value)) request.SetRequestHeader(h.Key, value);
                }
            }
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            bool tooBig = false;
            while (!operation.isDone)
            {
                progress?.Invoke(request.downloadProgress);
                if ((long)request.downloadedBytes > maxBytes)
                {
                    tooBig = true;
                    request.Abort();
                    break;
                }
                await Task.Yield();
            }
            if (tooBig || (long)request.downloadedBytes > maxBytes)
                throw new Exception("Download of " + key + " was stopped: the file is bigger than " + (maxBytes / (1024 * 1024)) + " MB");
            if (request.result != UnityWebRequest.Result.Success)
                throw new Exception("Download of " + key + " failed: " + request.responseCode + " " + request.error);
            return request.downloadHandler.data;
        }
    }

    static async Task Send(UnityWebRequest request)
    {
        UnityWebRequestAsyncOperation operation = request.SendWebRequest();
        while (!operation.isDone) await Task.Yield();
    }
}
