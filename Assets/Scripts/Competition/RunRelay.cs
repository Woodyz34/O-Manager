using System;
using System.Collections.Generic;
using System.Text;
using Fusion;
using Fusion.Sockets;
using UnityEngine;

// The relay in 3D (2026-12-30, Anders): "Run it yourself" in teams. One in each team runs the first leg, then the next one the second,
// and so on. Every leg has a course of its own, straight (no forks), and it may be on another map. Those who wait see
// their teammate run, through the teammate's own eyes, but never the GPS map: it would help the runner too much.
//   - The host picks how many teams, and whether they are drawn by lot or everyone picks one (as in "Where did you start?").
//   - When the teams are not as large, someone in the smaller one runs twice (Anders), never two on the same leg.
//   - A team's time is the sum of its legs, each on its own clock from the runner's start: how long a computer takes to
//     build the next forest does not count.
// This file: the choices in the lobby and the courses on their way to everyone. The race: RunRelayRace. The window where the
// host picks the courses: RunRelayWindow.
public static class RunRelay
{
    public const int MostLegs = 10;
    public const string Title = "Relay in 3D";

    // (bit 15 means something else in "Where did you start?", so it only counts with a run mode)
    public static bool In(ExtraMode modes) => (modes & ExtraModes.RunModes) != 0 && (modes & ExtraMode.RunRelay) != 0;
    public static bool On => In(ExtraModes.Active) && RelayRace.Active == null && !Alone;
    static bool Alone => NetworkPlayer.Local == null || NetworkPlayer.Local.Runner == null || NetworkPlayer.Local.Runner.GameMode == GameMode.Single;

    // Everyone starts together on the first leg and sees the others on their leg, as in a mass start
    public static ExtraMode TurnOn(ExtraMode modes)
    {
        modes = (modes & ~ExtraModes.RunModes) | ExtraMode.RunMass | ExtraMode.RunRelay;
        GuessPlaceGame.Setup s = GuessPlaceGame.Setup.From(modes);
        if (s.teams < 2) s.teams = 2;
        return s.Into(modes);
    }

    public static ExtraMode TurnOff(ExtraMode modes) => modes & ~TeamBits & ~ExtraMode.RunRelay;
    // (Setup packs its choices as one number: all of its bits but the first two, which are RunCard and RunRelay)
    public const ExtraMode TeamBits = ExtraModes.GuessBits & ~(ExtraMode)(3 << ExtraModes.GuessShift);

    // ---- The host's courses ----

    // Leg 1 is the lobby's course; these are the ones after it. Kept for the next race in the same session
    static readonly List<CourseData> later = new List<CourseData>();

    public static List<CourseData> Legs(CourseData first)
    {
        var legs = new List<CourseData>();
        if (first != null && !GuessPlaceGame.IsStandIn(first)) legs.Add(first);
        legs.AddRange(later);
        return legs;
    }

    // Another course on a leg (0 is the first), or one more leg at the end
    public static void Put(int leg, CourseData course, MapHandler first)
    {
        List<CourseData> legs = Legs(first.course);
        if (leg < legs.Count) legs[leg] = course;
        else if (legs.Count < MostLegs) legs.Add(course);
        Set(legs, first);
    }

    public static void Remove(int leg, MapHandler first)
    {
        List<CourseData> legs = Legs(first.course);
        if (leg < 0 || leg >= legs.Count) return;
        legs.RemoveAt(leg);
        Set(legs, first);
    }

    static void Set(List<CourseData> legs, MapHandler first)
    {
        later.Clear();
        for (int i = 1; i < legs.Count; i++) later.Add(legs[i]);
        CourseData one = legs.Count > 0 ? legs[0] : null;
        if (first.course != one) first.Select(one);
    }

    // Why a course cannot be a leg, or null
    public static string LegProblem(CourseData course, CourseData first)
    {
        if (course.IsRelay()) return "\"" + course.name + "\" is a relay course. Every leg needs an individual course.";
        MapDefinition map = MapDefinition.FindExact(course.mapId);
        if (map == null) return "\"" + course.name + "\" is on a map that is not on this computer. Choose another course.";
        if (!TvWorldData.HasWorld(map, true)) return "The map of \"" + course.name + "\" has no 3D world. Import it again (OCAD or OOM) to run it yourself.";
        // (the others get the first leg's private map for the race, PrivateMaps, but only that one)
        if (map.isPrivate && (first == null || first.mapId != course.mapId)) return "\"" + course.name + "\" is on a private map. Only the first leg's map can be private.";
        return null;
    }

    // ---- How many legs ----

    // Runners in the largest team, with the teams people have picked now (those without one go where there are fewest)
    public static int Largest(int[] picks, int teams)
    {
        var size = new int[teams + 1];
        int without = 0, largest = 0;
        foreach (int p in picks)
        {
            if (p >= 1 && p <= teams) size[p]++;
            else without++;
        }
        for (; without > 0; without--)
        {
            int fewest = 1;
            for (int t = 2; t <= teams; t++) if (size[t] < size[fewest]) fewest = t;
            size[fewest]++;
        }
        for (int t = 1; t <= teams; t++) largest = Mathf.Max(largest, size[t]);
        return largest;
    }

    public static int TeamsIn(ExtraMode modes) => GuessPlaceGame.TeamsFor(GuessPlaceGame.Setup.From(modes).teams, ExtraModes.PlayersInLobby());

    // So many legs that everybody runs at least once
    public static int LegsNeeded(ExtraMode modes)
    {
        GuessPlaceGame.Setup s = GuessPlaceGame.Setup.From(modes);
        int teams = TeamsIn(modes);
        var picks = new List<int>();
        foreach (NetworkPlayer p in NetworkPlayer.All())
            if (p != null && p.Object != null && p.Object.IsValid) picks.Add(s.pickTeams ? p.guessTeamPick : 0);
        return Mathf.Clamp(Largest(picks.ToArray(), teams), 1, MostLegs);
    }

    // The host, at Start game: why the relay cannot start, or null
    public static string StartProblem(ExtraMode modes, CourseData first)
    {
        if (!In(modes)) return null;
        if (ExtraModes.PlayersInLobby() < 2) return "A relay needs at least 2 players.";
        List<CourseData> legs = Legs(first);
        foreach (CourseData leg in legs)
        {
            string problem = LegProblem(leg, first);
            if (problem != null) return problem;
        }
        int missing = LegsNeeded(modes) - legs.Count;
        if (missing > 0)
            return "The largest team has " + LegsNeeded(modes) + " runners, so the relay needs " + LegsNeeded(modes) + " legs. Choose " + missing + " more " + (missing == 1 ? "course." : "courses.");
        // (a course changed a moment ago has not been given to the others yet)
        if (NetworkPlayer.Local != null) HostTick(NetworkPlayer.Local, modes, first);
        int waiting = 0;
        string who = null;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.Object.HasStateAuthority || p.runRelayCourses == heldKey && heldKey != 0) continue;
            waiting++;
            who = BearMode.Name(p);
        }
        if (waiting == 0) return null;
        return "Waiting for " + (waiting == 1 ? who : waiting + " players") + " to get the courses. The relay can start when everyone has them.";
    }

    // "3 legs: Night sprint, Long hills, ...": in the lobby's bar
    public static string CourseTitle(List<CourseData> legs)
    {
        if (legs.Count == 0) return "No courses yet";
        var names = legs.ConvertAll(c => c.name);
        return legs.Count + (legs.Count == 1 ? " leg" : " legs") + "  <size=70%>" + GuessPlaceGame.Some(names, 46) + "</size>";
    }

    // ---- The courses go to everyone ----
    // The lobby's own way (NetworkPlayer.lobbyCourse) has room for one. All the legs go together, straight from the host to each of the
    // others (Fusion's reliable data), and again to anyone who does not say that they have come.

    const int Magic = 0x4F4D5253;          // "OMRS": the first number of the transfer's key
    const char Between = '\u0001';
    const float Again = 4f;

    static string held;                     // the courses this computer has, and their number
    static int heldKey;
    static List<CourseData> heldLegs;
    static readonly Dictionary<int, float> sentAt = new Dictionary<int, float>();
    static int sentKey;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        later.Clear();
        held = null;
        heldLegs = null;
        heldKey = sentKey = 0;
        sentAt.Clear();
    }

    // The courses of this race, one a leg, the same on every computer
    public static List<CourseData> Race => heldLegs;

    public static string Pack(List<CourseData> legs) => string.Join(Between.ToString(), legs.ConvertAll(c => c.ToLobbyString().Replace(Between, ' ')));

    // null when one of them cannot be read
    public static List<CourseData> Unpack(string text)
    {
        var legs = new List<CourseData>();
        if (string.IsNullOrEmpty(text)) return null;
        foreach (string part in text.Split(Between))
        {
            CourseData course = CourseData.FromLobbyString(part);
            if (course == null) return null;
            legs.Add(course);
        }
        return legs.Count > MostLegs ? null : legs;
    }

    static bool Hold(string text)
    {
        if (text == held) return true;
        List<CourseData> legs = Unpack(text);
        if (legs == null) return false;
        held = text;
        heldLegs = legs;
        heldKey = LobbySettingsUI.CourseKey(text);
        return true;
    }

    // The host, a few times a second in the lobby
    public static void HostTick(NetworkPlayer local, ExtraMode modes, CourseData first)
    {
        List<CourseData> legs = In(modes) ? Legs(first) : null;
        int key = legs != null && legs.Count > 0 && Hold(Pack(legs)) ? heldKey : 0;
        if (local.runRelayCourses != key) local.runRelayCourses = key;
        if (key == 0) return;
        if (sentKey != key) sentAt.Clear();
        sentKey = key;
        byte[] data = null;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (p == null || p == local || p.Object == null || !p.Object.IsValid || p.runRelayCourses == key) continue;
            int id = p.Object.StateAuthority.PlayerId;
            if (sentAt.TryGetValue(id, out float at) && Time.unscaledTime - at < Again) continue;
            sentAt[id] = Time.unscaledTime;
            if (data == null) data = Encoding.UTF8.GetBytes(held);
            try { local.Runner.SendReliableDataToPlayer(p.Object.StateAuthority, ReliableKey.FromInts(Magic, key, data.Length, 0), data); }
            catch (Exception e) { Debug.LogWarning("RunRelay: the courses could not be sent: " + e.Message); }
        }
    }

    // Fusion (Spawner): the host's courses have come
    public static void OnDataReceived(ReliableKey key, ArraySegment<byte> data)
    {
        key.GetInts(out int magic, out int want, out int length, out _);
        if (magic != Magic || data.Array == null || data.Count != length || length > 100000) return;
        string text = Encoding.UTF8.GetString(data.Array, data.Offset, data.Count);
        if (LobbySettingsUI.CourseKey(text) == want) Hold(text);
    }

    // The others, a few times a second in the lobby: tells the host when the courses and their maps are here. What is missing, for the
    // lobby's bar, or null
    public static string GuestTick(NetworkPlayer local, NetworkPlayer host, ExtraMode modes)
    {
        int want = In(modes) ? host.runRelayCourses : 0, have = 0;
        string note = null;
        if (want != 0 && want == heldKey)
        {
            have = want;
            for (int i = 0; i < heldLegs.Count; i++)
            {
                CourseData leg = heldLegs[i];
                if (i > 0 && leg.mapId == heldLegs[0].mapId) continue;     // (the first leg's map: LobbySettingsUI sees to it)
                MapDefinition map = MapDefinition.FindExact(leg.mapId);
                if (map != null && MapPackages.GridExists(map.gridName) || i == 0) continue;
                have = 0;
                SharedMaps.RefreshForLobby();
                note = SharedMaps.Downloading != null ? "Downloading the map " + SharedMaps.Downloading + " ..." : "Getting the map of leg " + (i + 1) + " ...";
                break;
            }
        }
        else if (want != 0) note = "Getting the courses ...";
        if (local.runRelayCourses != have) local.runRelayCourses = have;
        return note;
    }

    // This player has the courses the host has picked (the players' list in the lobby)
    public static bool HasCourses(NetworkPlayer player)
    {
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.lobbyGameMode.Length == 0) continue;
            return !In((ExtraMode)p.lobbyModes) || p.runRelayCourses == 0 || player.runRelayCourses == p.runRelayCourses;
        }
        return true;
    }

    // The host has left and this player is the host now: the same courses go on (the first one is the lobby's own)
    public static void TakeOver()
    {
        if (heldLegs == null) return;
        later.Clear();
        for (int i = 1; i < heldLegs.Count; i++) later.Add(heldLegs[i]);
    }
}
