using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Fusion;
using Fusion.Sockets;
using UnityEngine;

// Giving a private map to other players in a lobby, to keep (2026-12-31, Anders: a friend wanted to let a few chosen
// players make courses on his private club map and run them, but not hand the map on, and without the cloud).
//
//  - The player who imported a private map (or got one Open) picks players in the lobby and Locked or Open
//    (MapSharePopup). The map file, own picture and settings go straight to each of them through Photon, as when a host
//    lends a private map for a lobby race (PrivateMaps). Nothing is stored in Unity's cloud.
//  - Each player who gets it is asked (MapGiftPrompt). Kept, it is built into <persistent data>/Maps/given-<id>/ with
//    map.json givenBy / givenByName / givenOpen, and is then in the map lists like a map imported there, private.
//  - Locked: courses on it in the course builder, races alone, and lobby races someone else hosts and lends it for.
//    Not a lobby race this player hosts (PrivateMaps.StartProblem), and no giving it on.
//    Open: also lobby races this player hosts (lent to the others like the owner's) and giving it on, Locked or Open.
//  - The courses made on it are published as all courses are (only the controls, never the map). The lobby lists a
//    course only to those who have its map, so the owner and everyone who got the map see them, and nobody else.
// The lock is in the game: the map's file is on their computer, so a technical person can still get at it.
public static class MapGifts
{
    const int OfferMagic = 0x4F4D5032;      // "OMP2": a map given to keep
    const int AnswerMagic = 0x4F4D5033;     // "OMP3": what the player did with it
    public const string FolderPrefix = "given-";

    public enum Answer { None = 0, Kept = 1, Declined = 2, Had = 3, Failed = 4, SameId = 5 }

    // A map given to this player was saved: the map lists are read again
    public static event Action Changed;

    // ---- Giving ----

    static readonly Dictionary<string, string> status = new Dictionary<string, string>();   // "<map id>/<player id>"
    static readonly Dictionary<int, string> sentMaps = new Dictionary<int, string>();      // by PrivateMaps.Hash(id)

    public static bool Packing { get; private set; }

    // What happened to the map given to this player, or null
    public static string StatusOf(string mapId, PlayerRef player)
        => status.TryGetValue(mapId + "/" + player.PlayerId, out string s) ? s : null;

    // The private maps this player may give: its own, and those it was given Open
    public static List<MapDefinition> Giveable()
    {
        var list = new List<MapDefinition>();
        foreach (MapDefinition map in MapDefinition.All)
            if (PrivateMaps.CanLend(map)) list.Add(map);
        return list;
    }

    // The other players in the lobby
    public static List<NetworkPlayer> Others()
    {
        var list = new List<NetworkPlayer>();
        NetworkPlayer local = NetworkPlayer.Local;
        foreach (NetworkPlayer player in NetworkPlayer.All())
        {
            if (player == local || player.Object == null || !player.Object.IsValid) continue;
            if (player.Object.StateAuthority == PlayerRef.None) continue;
            list.Add(player);
        }
        return list;
    }

    // In a lobby with someone to give a map to, and with a map to give
    public static bool CanGiveNow()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Runner == null || !local.Runner.IsRunning) return false;
        return Others().Count > 0 && Giveable().Count > 0;
    }

    public static string NameOf(NetworkPlayer player)
    {
        string name = player != null ? player.nickName.ToString().Trim() : "";
        return name.Length > 0 ? name : "A player";
    }

    // Sends the map to the players. open: they may also host lobby races on it and give it on.
    public static async void Give(MapDefinition map, List<PlayerRef> to, bool open)
    {
        if (!PrivateMaps.CanLend(map) || to == null || to.Count == 0 || Packing) return;
        NetworkPlayer local = NetworkPlayer.Local;
        NetworkRunner runner = local != null ? local.Runner : null;
        if (runner == null || !runner.IsRunning) return;
        foreach (PlayerRef p in to) status[map.id + "/" + p.PlayerId] = "Packing the map ...";
        Packing = true;
        try
        {
            string myName = NameOf(local);
            byte[] bytes = await PrivateMaps.PackMap(map, entry =>
            {
                // (a copy given Open keeps the name of the player who imported it: PackMap)
                if (string.IsNullOrEmpty(entry.ownerId))
                {
                    entry.ownerId = CloudCourses.PlayerId;
                    entry.ownerName = myName;
                }
                entry.open = open;
            });
            sentMaps[PrivateMaps.Hash(map.id)] = map.id;
            try { runner.ReliableDataSendRate = 30; }
            catch (Exception) { }
            foreach (PlayerRef p in to)
            {
                try
                {
                    runner.SendReliableDataToPlayer(p, ReliableKey.FromInts(OfferMagic, PrivateMaps.Hash(map.id), bytes.Length, open ? 1 : 0), bytes);
                    status[map.id + "/" + p.PlayerId] = "Sending ...";
                    Debug.Log($"MapGifts: giving {map.displayName} ({bytes.Length / 1024} kB, {(open ? "Open" : "Locked")}) to player {p}");
                }
                catch (Exception e)
                {
                    status[map.id + "/" + p.PlayerId] = "Could not send it";
                    Debug.LogWarning("MapGifts: " + e);
                }
            }
        }
        catch (Exception e)
        {
            foreach (PlayerRef p in to) status[map.id + "/" + p.PlayerId] = "Could not send it: " + e.Message;
            Debug.LogWarning("MapGifts: " + e);
        }
        finally
        {
            Packing = false;
        }
    }

    // ---- Getting ----

    class Offer
    {
        public PlayerRef from;
        public string fromName;
        public PrivateMaps.Entry entry;
        public byte[] source, picture;
    }

    static readonly Dictionary<int, float> arriving = new Dictionary<int, float>();   // by the sender's player id
    static readonly Queue<Offer> waiting = new Queue<Offer>();
    static bool asking;

    // How far a map on its way from this player has come (0..1), or -1
    public static float Arriving(PlayerRef from) => arriving.TryGetValue(from.PlayerId, out float p) ? p : -1f;

    // Fusion (Spawner)
    public static void OnDataProgress(PlayerRef player, ReliableKey key, float progress)
    {
        key.GetInts(out int a, out _, out _, out _);
        if (a == OfferMagic) arriving[player.PlayerId] = Mathf.Clamp01(progress);
    }

    // Fusion (Spawner): a map given to this player, or the answer of one this player gave
    public static void OnDataReceived(PlayerRef player, ReliableKey key, ArraySegment<byte> data)
    {
        key.GetInts(out int a, out int mapHash, out int length, out int extra);
        if (a == AnswerMagic)
        {
            if (sentMaps.TryGetValue(mapHash, out string mapId)) status[mapId + "/" + player.PlayerId] = Describe((Answer)length);
            return;
        }
        if (a != OfferMagic || data.Array == null || data.Count != length) return;
        arriving.Remove(player.PlayerId);
        NetworkPlayer sender = PlayerOf(player);
        if (sender == null) return;   // only from a player in this lobby
        var copy = new byte[data.Count];
        Buffer.BlockCopy(data.Array, data.Offset, copy, 0, data.Count);
        OpenAsync(player, NameOf(sender), copy, mapHash);
    }

    static string Describe(Answer answer)
    {
        switch (answer)
        {
            case Answer.Kept: return "Has it now";
            case Answer.Declined: return "Said no thanks";
            case Answer.Had: return "Already has it";
            case Answer.SameId: return "Has an own map with the same name";
            default: return "Could not save it";
        }
    }

    static NetworkPlayer PlayerOf(PlayerRef who)
    {
        foreach (NetworkPlayer p in NetworkPlayer.All())
            if (p.Object != null && p.Object.IsValid && p.Object.StateAuthority == who) return p;
        return null;
    }

    static async void OpenAsync(PlayerRef from, string fromName, byte[] data, int mapHash)
    {
        PrivateMaps.Entry entry = null;
        byte[] source = null, picture = null;
        bool opened = false;
        try { opened = await Task.Run(() => PrivateMaps.Unpack(data, out entry, out source, out picture)); }
        catch (Exception e) { Debug.LogWarning("MapGifts: " + e.Message); }
        if (!opened || entry == null || PrivateMaps.Hash(entry.id) != mapHash)
        {
            Debug.LogWarning("MapGifts: a map from " + fromName + " could not be read");
            Reply(from, mapHash, Answer.Failed);
            return;
        }
        // Not asked when it would change nothing: this player's own map, or a copy as new and as free as this one
        if (entry.ownerId == CloudCourses.PlayerId) { Reply(from, mapHash, Answer.Had); return; }
        MapDefinition have = MapDefinition.All.Find(m => m.id == entry.id && m.isLocal);
        // (an own map with the same id is another map: the names were the same when they were imported)
        if (have != null && (PrivateMaps.IsMine(have) || !have.isGiven)) { Reply(from, mapHash, Answer.SameId); return; }
        if (have != null && have.isGiven && have.editedAt >= entry.editedAt && (have.givenOpen || !entry.open))
        {
            Reply(from, mapHash, Answer.Had);
            return;
        }
        waiting.Enqueue(new Offer { from = from, fromName = fromName, entry = entry, source = source, picture = picture });
        AskNext();
    }

    static void AskNext()
    {
        if (asking || waiting.Count == 0) return;
        asking = true;
        Offer offer = waiting.Dequeue();
        MapDefinition have = MapDefinition.All.Find(m => m.id == offer.entry.id && m.isGiven);
        bool open = offer.entry.open || have != null && have.givenOpen;   // never less free than the copy it had
        MapGiftPrompt.Show(offer.fromName, offer.entry, open, have != null, keep =>
        {
            if (!keep)
            {
                Reply(offer.from, PrivateMaps.Hash(offer.entry.id), Answer.Declined);
                asking = false;
                AskNext();
                return null;
            }
            return KeepAsync(offer, open);
        });
    }

    // Builds the map into the map folder, for good. Returns the error, or null.
    static async Task<string> KeepAsync(Offer offer, bool open)
    {
        PrivateMaps.Entry entry = offer.entry;
        int mapHash = PrivateMaps.Hash(entry.id);
        string final = Path.Combine(MapPackages.LocalRoot, FolderPrefix + PrivateMaps.Safe(entry.id));
        // Built beside it first (LoadLocal and SharedMaps leave such a folder alone, or tidy it away), so a half-built
        // map is never in the lists
        string building = final + MapPackages.DownloadSuffix;
        try
        {
            string ownerName = string.IsNullOrEmpty(entry.ownerName) ? offer.fromName : entry.ownerName;
            await PrivateMaps.Build(building, entry, offer.source, offer.picture, info =>
            {
                info.givenBy = string.IsNullOrEmpty(entry.ownerId) ? "unknown" : entry.ownerId;
                info.givenByName = ownerName;
                info.givenOpen = open;
                info.editedAt = entry.editedAt;
                info.created = DateTime.UtcNow.ToString("yyyy-MM-dd");
            }, MapGiftPrompt.SetProgress, true);
            await Task.Run(() =>
            {
                if (Directory.Exists(final)) Directory.Delete(final, true);
                Directory.Move(building, final);
            });
            MapDefinition.Refresh();
            Changed?.Invoke();
            Reply(offer.from, mapHash, Answer.Kept);
            Debug.Log($"MapGifts: kept {entry.name} ({entry.id}) from {ownerName}, {(open ? "Open" : "Locked")}");
            UIToast.Show(entry.name + " is in your maps now. Make courses on it in the course builder.", 7f, CourseUI.Forest);
            return null;
        }
        catch (Exception e)
        {
            Debug.LogWarning("MapGifts: " + e);
            try { if (Directory.Exists(building)) Directory.Delete(building, true); }
            catch (Exception) { }
            Reply(offer.from, mapHash, Answer.Failed);
            return e.Message;
        }
        finally
        {
            asking = false;
            AskNext();
        }
    }

    static void Reply(PlayerRef to, int mapHash, Answer answer)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        NetworkRunner runner = local != null ? local.Runner : null;
        if (runner == null || !runner.IsRunning || PlayerOf(to) == null) return;
        try { runner.SendReliableDataToPlayer(to, ReliableKey.FromInts(AnswerMagic, mapHash, (int)answer, 0), new byte[] { (byte)answer }); }
        catch (Exception e) { Debug.LogWarning("MapGifts: could not answer: " + e.Message); }
    }

    // ---- Taking one away ----

    // Deletes a map another player gave this one (the course builder's map list). Courses on it stay, unseen until the
    // map comes back.
    public static async Task Remove(MapDefinition map)
    {
        if (map == null || !map.isGiven || string.IsNullOrEmpty(map.folder)) return;
        string folder = map.folder;
        await Task.Run(() => { if (Directory.Exists(folder)) Directory.Delete(folder, true); });
        MapDefinition.Refresh();
        Changed?.Invoke();
    }

    // A few words for map lists: "Private · from Anna · Locked"
    public static string Label(MapDefinition map)
    {
        if (map == null || !map.isGiven) return "";
        return "from " + (string.IsNullOrEmpty(map.givenByName) ? "another player" : map.givenByName) + "  ·  " + (map.givenOpen ? "Open" : "Locked");
    }
}
