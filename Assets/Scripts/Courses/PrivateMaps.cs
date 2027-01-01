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
//  - The host sends it to a couple of players only (2026-12-30, Anders: less traffic for the host). They pass it on to
//    two more each when the host asks them to (NetworkPlayer.RPC_PassMapOn), those to two more, and so on, so with 99
//    guests the host sends a few copies and not 99. The map file is packed (gzip) first.
//  - The host shows the size and fingerprint (SHA-256) of the package on its player (NetworkPlayer.mapPackage). A guest
//    only uses a package with that fingerprint, whoever it came from: nobody can hand out anything else on the way.
//  - Each guest builds it like a shared map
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
        // Only when the map is given to keep (MapGifts): who imported it, and whether it is given Open or Locked
        public string ownerId;
        public string ownerName;
        public bool open;
    }

    static string BorrowedRoot => Path.Combine(Application.persistentDataPath, LocalPrefs.Key("Borrowed"));   // a ParrelSync clone has its own

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    // A private map imported on this computer (not a borrowed copy)
    public static bool IsMine(MapDefinition map) => map != null && map.isPrivate && map.isLocal && !map.isBorrowed && !map.isGiven;

    // A private map this player may race in a lobby it hosts (the others get a copy for that lobby) and give to others
    // to keep (MapGifts): one it imported itself, or one another player gave it Open (2026-12-31, Anders)
    public static bool CanLend(MapDefinition map) => IsMine(map) || map != null && map.isGiven && map.givenOpen && map.isLocal && !map.isBorrowed;

    // A private map another player gave this one Locked: courses on it and races alone, but no lobby race it hosts
    public static bool IsLocked(MapDefinition map) => map != null && map.isGiven && !map.givenOpen && !map.isBorrowed;

    public static int Hash(string text)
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
    static int[] fingerprint;          // of the package: its size and the first 16 bytes of its SHA-256
    static readonly MapHandout handout = new MapHandout();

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
        for (int i = 0; i < fingerprint.Length; i++)
            if (local.mapPackage[i] != fingerprint[i]) local.mapPackage.Set(i, fingerprint[i]);

        bool all = true;
        guests.Clear();
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player == local || player.Object == null || !player.Object.IsValid) continue;
            PlayerRef who = player.Object.StateAuthority;
            if (who == PlayerRef.None) continue;
            bool ready = player.privateMapReady == map.id;
            if (!ready) all = false;
            guests.Add(new MapHandout.Guest { id = who.PlayerId, ready = ready, held = player.mapHeld == fingerprint[1], refused = player.mapHeld == RefusedKey,
                                              progress = player.privateMapProgress });
        }
        HostReady = all;
        foreach (MapHandout.Send send in handout.Plan(guests, Time.unscaledTime))
        {
            PlayerRef to = PlayerOf(send.to);
            if (to == PlayerRef.None) continue;
            if (send.from == MapHandout.Host)
            {
                if (!SendTo(runner, to, map.id, package, fingerprint[1])) handout.Failed(send.to, Time.unscaledTime);
            }
            else
            {
                Debug.Log($"PrivateMaps: player {send.from} passes the map on to player {send.to}");
                local.RPC_PassMapOn(PlayerOf(send.from), to, fingerprint[1]);
            }
        }
    }

    static readonly List<MapHandout.Guest> guests = new List<MapHandout.Guest>();
    const int RefusedKey = -1;

    static PlayerRef PlayerOf(int id)
    {
        foreach (NetworkPlayer player in NetworkPlayer.All())
            if (player.Object != null && player.Object.IsValid && player.Object.StateAuthority.PlayerId == id) return player.Object.StateAuthority;
        return PlayerRef.None;
    }

    static bool SendTo(NetworkRunner runner, PlayerRef target, string mapId, byte[] data, int print)
    {
        try
        {
            // Quicker: the map goes in more pieces a second (at most the runner's send rate)
            try { runner.ReliableDataSendRate = 30; }
            catch (Exception) { }
            runner.SendReliableDataToPlayer(target, ReliableKey.FromInts(Magic, Hash(mapId), data.Length, print), data);
            HostProblem = null;
            Debug.Log($"PrivateMaps: sending the private map ({data.Length / 1024} kB) to player {target} through the lobby");
            return true;
        }
        catch (Exception e)
        {
            HostProblem = "Could not send your private map to the others: " + e.Message;
            Debug.LogWarning("PrivateMaps: " + e);
            return false;
        }
    }

    // The host asks this guest, which has the map, to pass it on to another one (NetworkPlayer.RPC_PassMapOn)
    public static void PassOn(NetworkRunner runner, PlayerRef to, int print)
    {
        if (runner == null || !runner.IsRunning || held == null || heldKey != print) return;   // (the host takes another way after a while)
        SendTo(runner, to, heldMap, held, print);
    }

    static int[] FingerprintOf(byte[] data)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(data);
            var print = new int[5];
            print[0] = data.Length;
            for (int i = 0; i < 4; i++) print[i + 1] = BitConverter.ToInt32(hash, i * 4);
            // 0 and -1 mean something else in NetworkPlayer.mapHeld
            if (print[1] == 0 || print[1] == RefusedKey) print[1] = 1;
            return print;
        }
    }

    // The owner changed the map (MapEditPanel): it is packed and sent again
    public static void MapChanged()
    {
        package = null;
        packageId = null;
        handout.Clear();
        changes++;
    }

    static async void PackAsync(MapDefinition map)
    {
        packing = true;
        int begun = changes;
        try
        {
            int[] print = null;
            byte[] bytes = await PackMap(map, null, packed => print = FingerprintOf(packed));
            if (begun != changes) return;   // changed meanwhile: packed again with the new files
            package = bytes;
            packageId = map.id;
            fingerprint = print;
            handout.Clear();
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

    // The map's file, own picture and settings in one package (Pack, Zip). more: what else goes in its header.
    // done: called with the package on the worker thread (for its fingerprint).
    public static async Task<byte[]> PackMap(MapDefinition map, Action<Entry> more, Action<byte[]> done = null)
    {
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
            // A copy given Open keeps the owner's name with it, whoever gives it on
            if (map.isGiven)
            {
                entry.ownerId = info.givenBy;
                entry.ownerName = info.givenByName;
            }
            more?.Invoke(entry);
            string picturePath = info.ownPicture ? Path.Combine(folder, "picture.png") : null;
            return await Task.Run(() =>
            {
                byte[] source = File.ReadAllBytes(sourcePath);
                byte[] picture = picturePath != null && File.Exists(picturePath) ? File.ReadAllBytes(picturePath) : null;
                entry.sourceBytes = source.Length;
                byte[] packed = Zip(Pack(entry, source, picture));
                done?.Invoke(packed);
                return packed;
            });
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

    // [-1][the package, gzip], or the package as it is when that is smaller
    static byte[] Zip(byte[] data)
    {
        using (var stream = new MemoryStream())
        {
            stream.Write(BitConverter.GetBytes(-1), 0, 4);
            using (var zip = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionLevel.Optimal, true)) zip.Write(data, 0, data.Length);
            return stream.Length < data.Length ? stream.ToArray() : data;
        }
    }

    const long MostUnzipped = 512L << 20;

    static byte[] Unzip(byte[] data)
    {
        if (data.Length < 4 || BitConverter.ToInt32(data, 0) != -1) return data;
        using (var zip = new System.IO.Compression.GZipStream(new MemoryStream(data, 4, data.Length - 4), System.IO.Compression.CompressionMode.Decompress))
        using (var stream = new MemoryStream())
        {
            var piece = new byte[81920];
            for (int n; (n = zip.Read(piece, 0, piece.Length)) > 0;)
            {
                stream.Write(piece, 0, n);
                if (stream.Length > MostUnzipped) throw new Exception("The map is too large.");
            }
            return stream.ToArray();
        }
    }

    public static bool Unpack(byte[] data, out Entry entry, out byte[] source, out byte[] picture)
    {
        entry = null; source = null; picture = null;
        try
        {
            data = Unzip(data);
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
                if (entry != null) entry.name = ChatFilter.SafeName(entry.name, "Map");   // (an older game can send any name)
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
    static readonly Dictionary<int, byte[]> received = new Dictionary<int, byte[]>();    // by the fingerprint it says it has
    static readonly Dictionary<int, float> arriving = new Dictionary<int, float>();      // 0..1
    static byte[] held;              // the host's map as it came, with the right fingerprint: passed on to others
    static int heldKey;
    static string heldMap;
    static float refusedUntil, buildAgainAt;
    static string building;          // "owner/id" being built
    static int generation;           // goes up when the copies are thrown away: a build still running then is dropped
    static string triedKey;

    // What a guest sees while the map is on its way, or null
    public static string GuestStatus { get; private set; }
    public static int GuestProgress { get; private set; }

    // What the lobby shows the host about this guest (NetworkPlayer.mapHeld): the fingerprint of the map it has and can
    // pass on, 0 = none, -1 = what came was not the host's map
    public static int HeldKey => Time.unscaledTime < refusedUntil ? RefusedKey : held != null ? heldKey : 0;

    // Fusion (Spawner): a piece of a private map has come from another player
    public static void OnDataProgress(PlayerRef player, ReliableKey key, float progress)
    {
        key.GetInts(out int a, out _, out _, out int print);
        if (a == Magic) arriving[print] = Mathf.Clamp01(progress);
    }

    // Fusion (Spawner): a whole private map has come from another player, the host or a guest who passes it on. Kept until
    // the lobby asks for it, and only used if it has the fingerprint the host shows
    public static void OnDataReceived(PlayerRef player, ReliableKey key, ArraySegment<byte> data)
    {
        key.GetInts(out int a, out _, out int length, out int print);
        if (a != Magic || data.Array == null || data.Count != length || held != null && heldKey == print) return;
        if (received.Count > 1) received.Clear();
        var copy = new byte[data.Count];
        Buffer.BlockCopy(data.Array, data.Offset, copy, 0, data.Count);
        received[print] = copy;
        arriving[print] = 1f;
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
        NetworkPlayer owner = null;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player.Object == null || !player.Object.IsValid) continue;
            if (player.cloudId.ToString() == ownerId) { owner = player; break; }
        }
        if (owner == null || owner.mapPackage[0] <= 0)
        {
            GuestStatus = "Waiting for the host's private map ...";
            return "";
        }
        int print = owner.mapPackage[1];
        if (held != null && heldKey == print && heldMap == mapId)
        {
            // It is here but could not be built: once more in a while, without sending it again
            if (Time.unscaledTime >= buildAgainAt) BuildAsync(ownerId, key, mapId, held, null);
            return "";
        }
        if (received.TryGetValue(print, out byte[] data))
        {
            received.Remove(print);
            var wanted = new int[5];
            for (int i = 0; i < wanted.Length; i++) wanted[i] = owner.mapPackage[i];
            BuildAsync(ownerId, key, mapId, data, wanted);
            return "";
        }
        float share = arriving.TryGetValue(print, out float p) ? p : 0f;
        // (in steps: every change goes to everyone in the lobby)
        GuestProgress = Mathf.FloorToInt(share * 30f) * 2;
        GuestStatus = share > 0f ? "Getting the host's private map ..." : "Waiting for the host's private map to be sent ...";
        return "";
    }

    // wanted: the fingerprint the host shows, or null when this package has been checked
    static async void BuildAsync(string ownerId, string key, string mapId, byte[] data, int[] wanted)
    {
        building = key;
        int started = generation;
        try
        {
            GuestStatus = "Building the host's private map ...";
            GuestProgress = 60;
            Entry entry = null;
            byte[] source = null, picture = null;
            bool right = true, opened = false;
            await Task.Run(() =>
            {
                if (wanted != null)
                {
                    int[] print = FingerprintOf(data);
                    for (int i = 0; i < print.Length; i++) right &= print[i] == wanted[i];
                }
                opened = right && Unpack(data, out entry, out source, out picture) && entry.id == mapId;
            });
            if (started != generation) return;
            if (!right)
            {
                // Not the host's map: the host sends it another way (MapHandout)
                Debug.LogWarning("PrivateMaps: what came was not the host's map, not used");
                arriving.Remove(wanted[1]);
                GuestProgress = 0;
                refusedUntil = Time.unscaledTime + 3f;
                return;
            }
            // From now on this guest can pass it on, also while it builds the map
            if (wanted != null)
            {
                held = data;
                heldKey = wanted[1];
                heldMap = mapId;
            }
            if (!opened) throw new Exception("the map file could not be read");
            string target = Path.Combine(BorrowedRoot, Safe(ownerId) + "-" + Safe(entry.id));
            MapDefinition map = await Build(target, entry, source, picture, info => info.sharedBy = ownerId,
                share => GuestProgress = 60 + Mathf.RoundToInt(share * 39));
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
            buildAgainAt = Time.unscaledTime + 20f;
            GuestStatus = "Could not build the host's private map (" + e.Message + "). Trying again soon ...";
            Debug.LogWarning("PrivateMaps: " + e);
        }
        finally
        {
            if (started == generation) building = null;
        }
    }

    // Builds the map that came into folder. more: what else to set in its map.json; progress: 0..1. keepSource: the
    // map file is kept with it (a map given to keep, MapGifts, which may be built again or given on)
    public static async Task<MapDefinition> Build(string folder, Entry entry, byte[] source, byte[] ownPng, Action<MapPackageInfo> more,
                                                  Action<float> progress, bool keepSource = false)
    {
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
                (step, share) => progress?.Invoke(share));
            package.info.id = entry.id;
            package.info.sourceFile = sourceName;
            package.info.author = entry.author;
            package.info.permissionConfirmed = true;
            package.info.isPrivate = true;
            package.info.sharedAt = entry.sharedAt;
            more?.Invoke(package.info);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            MapPackageBuilder.WriteFolder(folder, package, ownPng);
            if (keepSource) File.WriteAllBytes(SourceFile(folder, package.info), source);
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
        map.isBorrowed = !keepSource;
        if (keepSource) map.folder = folder;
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

    public static string Safe(string s)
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
        if (!CanLend(map))
        {
            // Given Locked (MapGifts, 2026-12-31, Anders): its owner did not want it raced by others in this player's lobby
            if (IsLocked(map) && OthersInLobby() > 0)
                return map.displayName + " was given to you Locked" + (string.IsNullOrEmpty(map.givenByName) ? "" : " by " + map.givenByName)
                       + ": you can make courses on it and race it alone, but not host a race on it for others. Pick another course.";
            return OthersMissing(map);
        }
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

    static int OthersInLobby()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        int n = 0;
        foreach (NetworkPlayer player in NetworkPlayer.All())
            if (player != local && player.Object != null && player.Object.IsValid) n++;
        return n;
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
        held = null;
        heldKey = 0;
        heldMap = null;
        refusedUntil = buildAgainAt = 0f;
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
        held = null;
        heldKey = 0;
        heldMap = null;
        refusedUntil = buildAgainAt = 0f;
        building = null;
        triedKey = null;
        package = null;
        packageId = null;
        packing = false;
        fingerprint = null;
        handout.Clear();
        HostProblem = null;
        HostReady = false;
        ForgetBorrowed();
        Application.quitting -= ForgetBorrowed;
        Application.quitting += ForgetBorrowed;
    }
}
