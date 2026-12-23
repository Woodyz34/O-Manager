using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MapImport;
using Newtonsoft.Json;
using Fusion;
using Fusion.Sockets;
using Unity.Services.CloudSave;
using Unity.Services.CloudSave.Models;
using UnityEngine;
using PlayerData = Unity.Services.CloudSave.Models.Data.Player;

// Private maps: maps a player imported as "Private" (for instance a club that does not want to hand its map out).
// Only that player can use them: they are never sent in or shared (SharedMaps), and the courses on them are hidden
// for everyone else. The owner can run them alone, draw route choices, analyse legs and so on as with any map.
//
// The one exception is a lobby race the owner hosts on the map. Then the other players in the lobby get a copy for
// the races in that lobby, which is deleted when they leave (back to the main menu, or when the game closes or
// starts again). How the copy gets to them (2026-12-18, Anders: keep private maps out of the cloud, it has little
// free room and the weekly and daily contests must always work):
//  - The owner (host) sends the map file (kept in the map's folder as source.<ext>), the own picture if there is one
//    and the map's settings straight to each other player in the lobby, through Photon (Fusion's reliable data:
//    split into pieces and passed on by Photon's server). Nothing is stored in Unity's cloud.
//  - Each guest takes the map only from the player who owns it (the lobby's host), builds it like a shared map
//    (MapImportPanel.BuildPackage) into <persistent data>/Borrowed/ and uses it through MapDefinition.Borrow: it is
//    never in the map lists.
// The host publishes its Unity player id on its player (NetworkPlayer.lobbyMapOwner) when the lobby course is on a
// private map of its own; each guest says when its copy is ready (privateMapReady) and how far it has come
// (privateMapProgress), and the host waits for everyone before it starts the race.
// Before 2026-12-18 the map went through the owner's Cloud Save Files (private-<id>-*) and a Public key
// "privateMaps": CleanCloud takes those out of the cloud once on each computer.
public static class PrivateMaps
{
    public const string PublicKey = "privateMaps";
    const string KeyPrefix = "private-";
    const int Magic = 0x4F4D5031;                // "OMP1": the first number of the transfer key
    const float ResendSeconds = 240f;            // a player who has not got the map in this time gets it again

    // What goes with the map file: its name and settings
    [Serializable]
    public class Entry
    {
        public string id;
        public string name;
        public string mapType;
        public string author;
        public string sourceName;         // source.<ext>
        public long sourceBytes;
        public double contourInterval;
        public double[] boundary;         // paper mm, or null for the whole map
        public TerrainLook look;          // ground, trees and undergrowth for the 3D view, or null for the normal look
        public TerrainSpeeds terrain;     // the terrain sliders, or null for the normal speeds
        public double[] heightAnswers;    // answers about uncertain contours (Edit map), or null
        public long sharedAt;             // unix seconds, when it was sent
        public long editedAt;
    }

    static string BorrowedRoot => Path.Combine(Application.persistentDataPath, LocalPrefs.Key("Borrowed"));   // a ParrelSync clone has its own

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    // A private map imported on this computer (not a borrowed copy)
    public static bool IsMine(MapDefinition map) => map != null && map.isPrivate && map.isLocal && !map.isBorrowed;

    static int Hash(string text)
    {
        unchecked
        {
            int h = 17;
            foreach (char c in text ?? "") h = h * 31 + c;
            return h;
        }
    }

    // ---- Owner: hosting a lobby race on a private map ----

    static byte[] package;            // the map, ready to send
    static string packageId;          // the map it is for
    static bool packing;
    static int changes;   // counts MapChanged: a package begun before the map was changed is not used
    static float packRetryAt;
    static readonly Dictionary<PlayerRef, (string id, float at)> sent = new Dictionary<PlayerRef, (string, float)>();
    static readonly Dictionary<PlayerRef, int> lastProgress = new Dictionary<PlayerRef, int>();

    // Shown to the host when something went wrong, or null
    public static string HostProblem { get; private set; }
    // The map is ready to send (and has been sent to everyone who needs it)
    public static bool HostReady { get; private set; }

    // Called by the lobby (LobbySettingsUI) a few times a second while this player hosts a course on its own private
    // map: sends the map to every other player who does not have it yet
    public static void HostTick(MapDefinition map)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        NetworkRunner runner = local != null ? local.Runner : null;
        if (runner == null || !runner.IsRunning) return;
        if (packageId != map.id || package == null)
        {
            HostReady = false;
            if (!packing && Time.unscaledTime >= packRetryAt) PackAsync(map);
            return;
        }
        bool all = true;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player == local || player.Object == null || !player.Object.IsValid) continue;
            if (player.privateMapReady.ToString() == map.id) continue;
            all = false;
            PlayerRef target = player.Object.StateAuthority;
            if (target == PlayerRef.None) continue;
            // Still coming in or being built there (2026-12-18 review: a big map on a slow line took longer than
            // ResendSeconds and was sent again from the start while the first one was still arriving): the clock
            // starts again each time the player's progress moves
            int progress = player.privateMapProgress;
            if (sent.TryGetValue(target, out var going) && going.id == map.id && progress > 0
                && (!lastProgress.TryGetValue(target, out int seen) || seen != progress))
                sent[target] = (map.id, Time.unscaledTime);
            lastProgress[target] = progress;
            if (sent.TryGetValue(target, out var last) && last.id == map.id && Time.unscaledTime - last.at < ResendSeconds) continue;
            try
            {
                // Quicker: the map goes in more pieces a second (at most the runner's send rate)
                try { runner.ReliableDataSendRate = 30; }
                catch (Exception) { }
                runner.SendReliableDataToPlayer(target, ReliableKey.FromInts(Magic, Hash(map.id), package.Length, 0), package);
                sent[target] = (map.id, Time.unscaledTime);
                HostProblem = null;
                Debug.Log($"PrivateMaps: sending {map.displayName} ({package.Length / 1024} kB) to player {target} through the lobby");
            }
            catch (Exception e)
            {
                sent[target] = (map.id, Time.unscaledTime - ResendSeconds + 10f);
                HostProblem = "Could not send your private map to the others: " + e.Message;
                Debug.LogWarning("PrivateMaps: " + e);
            }
        }
        HostReady = all;
    }

    // The owner changed the map (MapEditPanel): it is packed and sent again
    public static void MapChanged()
    {
        package = null;
        packageId = null;
        sent.Clear();
        lastProgress.Clear();
        changes++;
    }

    static async void PackAsync(MapDefinition map)
    {
        packing = true;
        int begun = changes;
        try
        {
            string folder = FolderOf(map);
            MapPackageInfo info = ReadInfo(folder);
            if (info == null) throw new Exception("The map's files are missing on this computer.");
            string sourcePath = SourceFile(folder, info);
            if (!File.Exists(sourcePath)) throw new Exception("The map file is not kept with the map. Import the map again.");
            var entry = new Entry
            {
                id = info.id,
                name = info.name,
                mapType = info.mapType,
                author = info.author,
                sourceName = Path.GetFileName(sourcePath),
                contourInterval = info.contourInterval,
                boundary = info.boundary != null && info.boundary.Length >= 6 ? info.boundary : null,
                terrain = info.terrain != null && !info.terrain.IsDefault() ? info.terrain.Copy() : null,
                look = info.look != null && !info.look.IsDefault() ? info.look.Safe() : null,
                heightAnswers = HeightAnswers.Clean(info.heightAnswers),
                sharedAt = Now,
                editedAt = info.editedAt
            };
            string picturePath = info.ownPicture ? Path.Combine(folder, "picture.png") : null;
            byte[] bytes = await Task.Run(() =>
            {
                byte[] source = File.ReadAllBytes(sourcePath);
                byte[] picture = picturePath != null && File.Exists(picturePath) ? File.ReadAllBytes(picturePath) : null;
                entry.sourceBytes = source.Length;
                return Pack(entry, source, picture);
            });
            if (begun != changes) return;   // changed meanwhile: packed again with the new files
            package = bytes;
            packageId = map.id;
            sent.Clear();
            HostProblem = null;
        }
        catch (Exception e)
        {
            packRetryAt = Time.unscaledTime + 10f;
            HostProblem = "Could not hand your private map to the others: " + e.Message;
            Debug.LogWarning("PrivateMaps: " + e);
        }
        finally
        {
            packing = false;
        }
    }

    // [header length][header JSON][map file length][map file][picture length][picture, or nothing]
    static byte[] Pack(Entry entry, byte[] source, byte[] picture)
    {
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            byte[] header = System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(entry));
            writer.Write(header.Length); writer.Write(header);
            writer.Write(source.Length); writer.Write(source);
            writer.Write(picture != null ? picture.Length : 0);
            if (picture != null) writer.Write(picture);
            writer.Flush();
            return stream.ToArray();
        }
    }

    static bool Unpack(byte[] data, out Entry entry, out byte[] source, out byte[] picture)
    {
        entry = null; source = null; picture = null;
        try
        {
            using (var reader = new BinaryReader(new MemoryStream(data)))
            {
                int h = reader.ReadInt32();
                if (h <= 0 || h > 1 << 20) return false;
                entry = JsonConvert.DeserializeObject<Entry>(System.Text.Encoding.UTF8.GetString(reader.ReadBytes(h)));
                int n = reader.ReadInt32();
                if (n <= 0 || n > data.Length) return false;
                source = reader.ReadBytes(n);
                int p = reader.ReadInt32();
                if (p > 0 && p <= data.Length) picture = reader.ReadBytes(p);
                return entry != null && !string.IsNullOrEmpty(entry.id) && source.Length == n;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    static string FolderOf(MapDefinition map)
    {
        // gridName is "file:<folder>/grid" for maps imported on this computer
        string grid = map.gridName ?? "";
        if (!MapPackages.IsFile(grid)) return null;
        return Path.GetDirectoryName(grid.Substring(MapPackages.FilePrefix.Length));
    }

    static MapPackageInfo ReadInfo(string folder)
    {
        string json = folder != null ? Path.Combine(folder, "map.json") : null;
        if (json == null || !File.Exists(json)) return null;
        try { return JsonUtility.FromJson<MapPackageInfo>(File.ReadAllText(json)); }
        catch { return null; }
    }

    public static string SourceFile(string folder, MapPackageInfo info)
    {
        return Path.Combine(folder, "source" + Path.GetExtension(info.sourceFile ?? "").ToLowerInvariant());
    }

    // ---- Guests: getting the host's private map ----

    static readonly Dictionary<string, MapDefinition> copies = new Dictionary<string, MapDefinition>();   // "owner/id"
    static readonly Dictionary<PlayerRef, byte[]> received = new Dictionary<PlayerRef, byte[]>();
    static readonly Dictionary<PlayerRef, float> arriving = new Dictionary<PlayerRef, float>();   // 0..1
    static string building;          // "owner/id" being built
    static int generation;           // goes up when the copies are thrown away: a build still running then is dropped
    static string triedKey;

    // What a guest sees while the map is on its way, or null
    public static string GuestStatus { get; private set; }
    public static int GuestProgress { get; private set; }

    // Fusion (Spawner): a piece of a private map has come from another player
    public static void OnDataProgress(PlayerRef player, ReliableKey key, float progress)
    {
        key.GetInts(out int a, out _, out _, out _);
        if (a == Magic) arriving[player] = Mathf.Clamp01(progress);
    }

    // Fusion (Spawner): a whole private map has come from another player. Kept until the lobby asks for it, and only
    // used if that player is the one whose map the lobby course is on
    public static void OnDataReceived(PlayerRef player, ReliableKey key, ArraySegment<byte> data)
    {
        key.GetInts(out int a, out _, out _, out _);
        if (a != Magic || data.Array == null) return;
        var copy = new byte[data.Count];
        Buffer.BlockCopy(data.Array, data.Offset, copy, 0, data.Count);
        received[player] = copy;
        arriving[player] = 1f;
    }

    // Called by the lobby a few times a second on the other players' computers while the host's course is on the
    // host's private map. Returns the map id once the copy is ready here, else "".
    public static string GuestTick(string ownerId, string mapId)
    {
        string key = ownerId + "/" + mapId;
        if (copies.TryGetValue(key, out MapDefinition ready))
        {
            MapDefinition.Borrow(ready);   // again, in case another copy with the same id was used in between
            GuestStatus = null;
            GuestProgress = 100;
            return mapId;
        }
        if (building != null) return "";
        if (triedKey != key)
        {
            triedKey = key;
            GuestProgress = 0;
        }
        // The owner: the player in the lobby with that Unity player id
        PlayerRef owner = PlayerRef.None;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player.Object == null || !player.Object.IsValid) continue;
            if (player.cloudId.ToString() == ownerId) { owner = player.Object.StateAuthority; break; }
        }
        if (owner == PlayerRef.None)
        {
            GuestStatus = "Waiting for the host's private map ...";
            return "";
        }
        if (received.TryGetValue(owner, out byte[] data))
        {
            received.Remove(owner);
            if (Unpack(data, out Entry entry, out byte[] source, out byte[] picture) && entry.id == mapId)
            {
                BuildAsync(ownerId, key, entry, source, picture);
                return "";
            }
        }
        float share = arriving.TryGetValue(owner, out float p) ? p : 0f;
        GuestProgress = Mathf.RoundToInt(share * 60f);
        GuestStatus = share > 0f ? "Getting the host's private map ..." : "Waiting for the host to send the private map ...";
        return "";
    }

    static async void BuildAsync(string ownerId, string key, Entry entry, byte[] source, byte[] picture)
    {
        building = key;
        int started = generation;
        try
        {
            GuestStatus = "Building the host's private map ...";
            GuestProgress = 60;
            MapDefinition map = await Build(ownerId, entry, source, picture);
            // The player left the lobby while it was being built (2026-12-18 review): not kept
            if (started != generation) return;   // its folder goes with the next ForgetBorrowed or game start
            copies[key] = map;
            MapDefinition.Borrow(map);
            GuestStatus = null;
            GuestProgress = 100;
            Debug.Log("PrivateMaps: got the host's private map " + entry.name + " (" + entry.id + ") for this lobby");
        }
        catch (Exception e)
        {
            if (started != generation) return;   // thrown away while it was built (its folder deleted under it)
            // The host sends it again after a while (ResendSeconds)
            GuestStatus = "Could not build the host's private map (" + e.Message + "). Waiting for it again ...";
            Debug.LogWarning("PrivateMaps: " + e);
        }
        finally
        {
            if (started == generation) building = null;
        }
    }

    static async Task<MapDefinition> Build(string ownerId, Entry entry, byte[] source, byte[] ownPng)
    {
        string folder = Path.Combine(BorrowedRoot, Safe(ownerId) + "-" + Safe(entry.id));
        string sourceName = string.IsNullOrEmpty(entry.sourceName) ? "source.ocd" : Path.GetFileName(entry.sourceName);
        MapPackageInfo info = null;
        await Task.Run(() =>
        {
            MapFile file = MapPackageBuilder.ReadMapFile(source);
            if (entry.contourInterval > 0) file.contourInterval = entry.contourInterval;
            if (entry.boundary != null && entry.boundary.Length >= 6) file.boundary = entry.boundary;
            file.terrain = entry.terrain;
            file.look = entry.look;
            file.heightAnswers = HeightAnswers.Clean(entry.heightAnswers);
            string type = entry.mapType == "sprint" || entry.mapType == "both" ? entry.mapType : "forest";
            MapPackage package = MapImportPanel.BuildPackage(file, entry.name, type, ownPng,
                (step, share) => GuestProgress = 60 + Mathf.RoundToInt(share * 39));
            package.info.id = entry.id;
            package.info.sourceFile = sourceName;
            package.info.author = entry.author;
            package.info.permissionConfirmed = true;
            package.info.isPrivate = true;
            package.info.sharedBy = ownerId;
            package.info.sharedAt = entry.sharedAt;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            MapPackageBuilder.WriteFolder(folder, package, ownPng);
            info = package.info;
        });
        if (ownPng != null)
        {
            try { MapPackages.WriteThumbnail(folder, ownPng); }
            catch (Exception e) { Debug.LogWarning("PrivateMaps: no thumbnail: " + e.Message); }
        }
        MapDefinition map = MapPackages.Definition(info, MapPackages.FilePrefix + folder.Replace('\\', '/') + "/");
        map.isLocal = true;
        map.isPrivate = true;
        map.isBorrowed = true;
        return map;
    }

    // ---- The old way, through the cloud: taken away ----

    const string CleanedPref = "PrivateMaps.CloudCleaned";

    // Once on each computer (from the main menu, signed in to Unity Cloud): deletes the private maps this player
    // uploaded before 2026-12-18 (private-<id>-*) and empties the Public key "privateMaps"
    public static async void CleanCloud()
    {
        if (PlayerPrefs.GetInt(LocalPrefs.Key(CleanedPref), 0) == 1) return;
        try
        {
            await CloudCourses.SignInAsync();
            List<FileItem> files = await CloudSaveService.Instance.Files.Player.ListAllAsync();
            int gone = 0;
            foreach (FileItem f in files)
            {
                if (!f.Key.StartsWith(KeyPrefix, StringComparison.Ordinal)) continue;
                await CloudSaveService.Instance.Files.Player.DeleteAsync(f.Key);
                gone++;
            }
            var data = new Dictionary<string, object> { { PublicKey, "[]" } };
            await CloudSaveService.Instance.Data.Player.SaveAsync(data, new PlayerData.SaveOptions(new PlayerData.PublicWriteAccessClassOptions()));
            PlayerPrefs.SetInt(LocalPrefs.Key(CleanedPref), 1);
            PlayerPrefs.Save();
            if (gone > 0) Debug.Log($"PrivateMaps: took {gone} old private map files out of the cloud (they go through the lobby now)");
        }
        catch (Exception e)
        {
            Debug.LogWarning("PrivateMaps: could not clean the old private maps out of the cloud (trying next time): " + e.Message);
        }
    }

    static string Safe(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in s ?? "") sb.Append(char.IsLetterOrDigit(c) || c == '-' ? c : '_');
        return sb.ToString();
    }

    // ---- Lobby start ----

    // Why the host cannot start the race yet, or null. Only for a course on the host's own private map: everyone
    // else in the lobby has to have their copy first.
    public static string StartProblem(CourseData course)
    {
        MapDefinition map = course != null ? MapDefinition.FindExact(course.mapId) : null;
        if (!IsMine(map)) return OthersMissing(map);
        NetworkPlayer local = NetworkPlayer.Local;
        int waiting = 0, total = 0, progress = 0;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player == local || player.Object == null || !player.Object.IsValid) continue;
            total++;
            if (player.privateMapReady.ToString() == map.id) continue;
            waiting++;
            progress += Mathf.Clamp(player.privateMapProgress, 0, 100);
        }
        if (waiting == 0) return null;
        if (HostProblem != null) return HostProblem;
        return waiting == 1 && total == 1
            ? $"Waiting for the other player to get your private map ({progress} %) ..."
            : $"Waiting for {waiting} of {total} players to get your private map ({progress / waiting} %) ...";
    }

    // A map that is not private (2026-11-19: a map the host had just imported, and the race started before the others
    // had it, so it broke for them): every player says when the map is on their computer (privateMapReady)
    static string OthersMissing(MapDefinition map)
    {
        if (map == null) return null;
        NetworkPlayer local = NetworkPlayer.Local;
        int waiting = 0, total = 0;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player == local || player.Object == null || !player.Object.IsValid) continue;
            total++;
            if (player.privateMapReady.ToString() != map.id) waiting++;
        }
        if (waiting == 0) return null;
        return waiting == 1 && total == 1
            ? "Waiting for the other player to get the map " + map.displayName + " ..."
            : $"Waiting for {waiting} of {total} players to get the map {map.displayName} ...";
    }

    // ---- Throwing the copies away ----

    // When the player leaves the lobby (the main menu opens, not on a visit from the lobby), and when the game starts
    // or closes: the copies of other players' private maps are deleted
    public static void ForgetBorrowed()
    {
        generation++;
        building = null;
        copies.Clear();
        received.Clear();
        arriving.Clear();
        triedKey = null;
        GuestStatus = null;
        MapDefinition.ForgetBorrowed();
        DeleteBorrowedFolder();
    }

    static void DeleteBorrowedFolder()
    {
        try
        {
            if (Directory.Exists(BorrowedRoot)) Directory.Delete(BorrowedRoot, true);
        }
        catch (Exception e)
        {
            Debug.LogWarning("PrivateMaps: could not delete the borrowed maps: " + e.Message);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void OnGameStart()
    {
        copies.Clear();
        received.Clear();
        arriving.Clear();
        building = null;
        triedKey = null;
        package = null;
        packageId = null;
        packing = false;
        sent.Clear();
        lastProgress.Clear();
        HostProblem = null;
        HostReady = false;
        ForgetBorrowed();
        Application.quitting -= ForgetBorrowed;
        Application.quitting += ForgetBorrowed;
    }
}
