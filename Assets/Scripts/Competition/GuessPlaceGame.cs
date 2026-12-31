using System;
using System.Collections.Generic;
using UnityEngine;

// Where did you start? (2026-12-28, Anders: "ett nytt game mode som fungerar lite som geoguesser"). Everyone wakes up at
// the same place on a random map, in the 3D world of "Run it yourself", and points out on the map where that was.
//   - Up to 5 000 points a round, fewer the further from the start the guess is (Points).
//   - Five rounds and the most points win, or lives: everyone has 6 000, and each round every player loses what the best
//     had more in points, times the player's own multiplier. That starts at 1 and goes up by one after every round for
//     everyone but the closest (Anders: "alla har sin personliga multiplier"). The last one with life left wins.
//   - In teams (2026-12-30, Anders), with lives or five rounds: everyone places a pin of their own and sees their team's
//     all the time, and the team's pin closest to the start counts for all of it. The host picks how many teams, and
//     whether they are drawn by lot (Deal) or everyone picks one (GuessTeams.cs).
//   - When one has guessed, the others have 15 seconds. Without a pin on the map: 0 points.
//   - Elimination (2026-12-30, Anders), RunSessionKnock: everyone has a few guesses to spend, sees at once how far off each was and how
//     close the others are, and those furthest off go out until one is left. All its numbers: Knock, below.
// This file: the choices, the maps, the points. The rounds: RunSessionGuess; what is on screen: RunSessionGuessUI; the
// place: GuessSpots; the map one clicks on: GuessMapView.
public static class GuessPlaceGame
{
    public const string Title = "Where did you start?";
    public const int MaxPoints = 5000, Lives = 6000, Rounds = 5;
    public const float LastSeconds = 15f;      // for the others when one has guessed

    public enum Terrain { Both, Forest, Sprint, Chosen }
    // Easy: a ring on the map with the start inside. Normal: none. Hard: one stands still and looks round. Extreme: one still view
    public enum Level { Easy, Normal, Hard, Extreme }
    // How far a round has come (NetworkPlayer.guessStage: round x 8 + this). None of round 2 and later: the players buy guesses for it (Knock)
    public enum Stage { None, Load, Play, Result, End }
    // How far a player has come in a round (NetworkPlayer.guessState: round x 4 + this)
    public enum Mark { Loading, Ready, NoGuess, Guessed }

    public static bool On => ExtraModes.Is(ExtraMode.Guess) && RelayRace.Active == null;

    // The choices, packed in the game modes' bits so that they follow the host's modes everywhere. All zero: the defaults
    public struct Setup
    {
        public Terrain terrain;
        public Level level;
        public bool fiveRounds;     // online; else lives. Alone it is always five rounds
        public bool knock;          // online: elimination, neither lives nor five rounds, and never in teams
        public bool buy, bluff;     // elimination: guesses can be bought for time; one's distance can be hidden once
        public int time;            // index in Seconds
        public bool newMaps;        // another map every round
        public int teams;           // how many the host wants (TeamsFor); 0: everyone for themselves
        public bool pickTeams;      // the teams are picked in the lobby, else they are drawn by lot
        public bool hostTeams;      // with pickTeams: the host puts everybody in a team (2026-12-31, Anders), else each picks their own

        public static readonly float[] Seconds = { 120f, 60f, 300f, 0f, 600f };   // 0: no limit
        public static readonly int[] TimesInOrder = { 1, 0, 2, 4, 3 };             // the shortest first
        // Elimination always has a time limit, ten minutes at most (2026-12-31, Anders): with none chosen it is the longest one
        const int Longest = 4;
        public int KnockTime => Seconds[time] > 0f ? time : Longest;
        public static readonly int[] KnockTimes = System.Array.FindAll(TimesInOrder, t => Seconds[t] > 0f);

        // The choices as one number, each with as many values as it needs: all of them have to fit in sixteen bits. The kind of game:
        // 0 lives, 1 five rounds, 2-5 elimination (+1 buy, +2 bluff), then the teams, six for each number of them (+1 five
        // rounds, +2 everyone picks or +4 the host does)
        const int Terrains = 4, Levels = 4, Maps = 2, KnockKind = 2, TeamKind = 6, EachTeams = 6;
        public const int MostTeams = 67;        // (as many as there is room for in the bits)

        public static Setup From(ExtraMode modes)
        {
            int b = (int)(modes & ExtraModes.GuessBits) >> ExtraModes.GuessShift;
            int Next(int values)
            {
                int v = b % values;
                b /= values;
                return v;
            }
            var s = new Setup { terrain = (Terrain)Next(Terrains), level = (Level)Next(Levels), newMaps = Next(Maps) != 0, time = Next(Seconds.Length) };
            if (b < KnockKind) s.fiveRounds = b == 1;
            else if (b < TeamKind)
            {
                s.knock = true;
                s.buy = (b - KnockKind & 1) != 0;
                s.bluff = (b - KnockKind & 2) != 0;
            }
            else
            {
                int choice = (b - TeamKind) % EachTeams;
                s.teams = Mathf.Min(MostTeams, (b - TeamKind) / EachTeams + 1);
                s.fiveRounds = (choice & 1) != 0;
                s.pickTeams = choice >= 2;
                s.hostTeams = choice >= 4;
            }
            return s;
        }

        public ExtraMode Into(ExtraMode modes)
        {
            int kind = knock ? KnockKind + (buy ? 1 : 0) + (bluff ? 2 : 0) : teams <= 0 ? (fiveRounds ? 1 : 0)
                : TeamKind + (Mathf.Min(teams, MostTeams) - 1) * EachTeams + (fiveRounds ? 1 : 0) + (!pickTeams ? 0 : hostTeams ? 4 : 2);
            int b = (((kind * Seconds.Length + time) * Maps + (newMaps ? 1 : 0)) * Levels + (int)level) * Terrains + (int)terrain;
            return (modes & ~ExtraModes.GuessBits) | (ExtraMode)(b << ExtraModes.GuessShift);
        }

        public static string TimeName(int time) => Seconds[time] <= 0f ? "No limit" : Mathf.RoundToInt(Seconds[time] / 60f) + " min";
        public static string TerrainName(Terrain t) => t == Terrain.Both ? "Forest and sprint" : t == Terrain.Chosen ? "Chosen maps" : t.ToString();

        // For the tile in the Game mode window and the lobby's hover text
        public string Text(bool alone = false) => TerrainName(terrain) + "  ·  " + level + "  ·  "
            + (alone || fiveRounds ? Rounds + " rounds" : knock ? "Elimination" + (buy ? ", buy guesses" : "") + (bluff ? ", bluff" : "") : "Lives") + "  ·  " + TimeName(knock && !alone ? KnockTime : time) + (alone || teams == 0 ? "" : "  ·  " + TeamsFor(teams, ExtraModes.PlayersInLobby()) + " teams");
    }

    // At least two players in the lobby. Alone nobody can be the last one standing: then it is always five rounds, and
    // "Lives" is not offered (2026-12-29, Anders)
    public static bool Several
    {
        get
        {
            int n = 0;
            foreach (NetworkPlayer p in NetworkPlayer.All()) if (p != null && p.Object != null && p.Object.IsValid) n++;
            return n > 1;
        }
    }

    public static Setup Now => Setup.From(ExtraModes.Active);

    // ---- Elimination ----

    // Every number of it in one place (2026-12-30, Anders: "du kan ändra siffrorna när du ser bilderna")
    public static class Knock
    {
        public const int FirstGuesses = 5, GuessesEachRound = 1;    // to begin with, and one more for every round; those saved are kept
        // So much of those who began is left after round 1, 2 ... Then half go out every round until the final can be played, by at
        // most so many (few go out early, and a big lobby has a bigger final): 5 players play 4 rounds, 10 play 6 and 100 play 8
        static readonly float[] Left = { 0.9f, 0.75f, 0.6f, 0.4f, 0.2f };
        const float ThenLeft = 0.5f;
        const int MostInFinal = 5, FewestInFinal = 2;
        // A bought guess costs this share of the round's time (20 s of 2 min), and so many can be bought for a round
        public const float GuessCost = 1f / 6f;
        public const int MostBought = 4;
        public const float BuySeconds = 15f;
        // Those who are out tip who goes out next, before the round, while the others buy guesses (2026-12-31, Anders: during it one
        // could wait until it was as good as known). They have so long, also when no guesses are bought
        public const float TipSeconds = 10f;
        public const int TipMoney = 25, BestTipsterMoney = 100;

        // The last round: all but the closest go out
        public static bool Final(int left, int round) => left <= FewestInFinal || round > Left.Length && left <= MostInFinal;

        // How many of those who are in stay after this round, always fewer than there are. started: how many there were when the game began
        public static int Keep(int started, int left, int round)
        {
            if (Final(left, round)) return 1;
            float keep = round <= Left.Length ? started * Left[round - 1] : left * ThenLeft;
            return Mathf.Clamp(Mathf.FloorToInt(keep + 0.501f), FewestInFinal, left - 1);
        }

        public static float CostSeconds(float limit) => limit * GuessCost;
    }

    // ---- Teams ----

    // So many teams there are with this many players: at least two, and never more than there are players
    public static int TeamsFor(int wanted, int players) => Mathf.Clamp(wanted, 2, Mathf.Clamp(players, 2, Setup.MostTeams));

    // The team (1 ...) of every player. known: what they have already, or have picked (0: none). Those without one are put,
    // in any order, in the team with the fewest, so that the teams are as even as they can be
    public static int[] Deal(int[] known, int teams, System.Random random)
    {
        var made = new int[known.Length];
        var size = new int[teams + 1];
        var without = new List<int>();
        for (int i = 0; i < known.Length; i++)
        {
            made[i] = known[i] >= 1 && known[i] <= teams ? known[i] : 0;
            if (made[i] == 0) without.Add(i);
            else size[made[i]]++;
        }
        while (without.Count > 0)
        {
            int at = random.Next(without.Count), fewest = 1;
            for (int t = 2; t <= teams; t++) if (size[t] < size[fewest]) fewest = t;
            made[without[at]] = fewest;
            size[fewest]++;
            without.RemoveAt(at);
        }
        return made;
    }

    // As many of these as there is room for (in letters), at least the first: "You, Erik, Sara and 7 more" (2026-12-30, Anders: ten in a team)
    // plain: how long each is without its colours
    public static string Some(List<string> parts, int room, List<string> plain = null)
    {
        if (plain == null) plain = parts;
        int all = -2;
        foreach (string p in plain) all += p.Length + 2;
        if (all <= room) return string.Join(", ", parts);
        string text = parts[0];
        int at = 1, length = plain[0].Length;
        while (at < parts.Count && length + 2 + plain[at].Length + (at + 1 < parts.Count ? 12 : 0) <= room)
        {
            text += ", " + parts[at];
            length += 2 + plain[at++].Length;
        }
        return at < parts.Count ? text + " and " + (parts.Count - at) + " more" : text;
    }

    static readonly string[] teamNames = { "Red", "Blue", "Green", "Orange", "Purple", "Turquoise", "Pink", "Brown", "Lime", "Navy", "Yellow", "Grey" };
    static readonly string[] teamColours = { "D7372F", "2F7DE1", "2C9A4B", "F07D1A", "8B4BC8", "14A3A8", "E85BA5", "85552B", "93BE1E", "2B3F94", "DDA80C", "7C8791" };

    public static string TeamShort(int team) => team >= 1 && team <= teamNames.Length ? teamNames[team - 1] : "Team " + team;
    public static string TeamName(int team) => team >= 1 && team <= teamNames.Length ? teamNames[team - 1] + " team" : "Team " + team;
    // (more teams than named colours: colours far from each other round the wheel)
    public static Color TeamColour(int team) => team >= 1 && team <= teamColours.Length ? CourseUI.Hex(teamColours[team - 1])
        : Color.HSVToRGB(Mathf.Repeat(team * 0.618034f, 1f), 0.62f + 0.18f * (team % 2), 0.6f + 0.12f * (team % 3));

    // ---- The points ----

    // 5 000 close to the start, then fewer the further off, by the size of the map. (2026-12-29, Anders: 12 m off must be
    // full points, the points fell far too fast, and far away there is to be a little more left.) On a big map like Illern
    // (6 km counted): 36 m is full, 300 m about 4 000, 860 m about 2 500, 3 km about 420. On a map 1.2 km from corner to
    // corner: 25 m is full (15 m on a sprint map), 100 m about 3 700, 500 m about 690
    public static int Points(double metres, MapDefinition map)
    {
        double w = map.maxx - (double)map.minx, h = map.maxy - (double)map.miny;
        double size = Math.Min(6000.0, Math.Sqrt(w * w + h * h));
        double near = map.IsSprint ? 15.0 : Math.Min(40.0, Math.Max(25.0, size * 0.006));
        if (metres <= near) return MaxPoints;
        return (int)Math.Round(MaxPoints * Math.Exp(-(metres - near) / Math.Max(80.0, size * 0.2)));
    }

    // Easy: the ring the start lies in. The same on every computer: made from the start itself
    public static void Ring(MapDefinition map, CoursePoint start, int round, out CoursePoint middle, out double radius)
    {
        double w = map.maxx - (double)map.minx, h = map.maxy - (double)map.miny;
        radius = Math.Max(60.0, 0.17 * Math.Sqrt(w * h));
        var random = new System.Random(unchecked((int)(Math.Round(start.e) * 31 + Math.Round(start.n) * 17 + round)));
        double a = random.NextDouble() * Math.PI * 2.0, r = Math.Sqrt(random.NextDouble()) * 0.85 * radius;
        middle = new CoursePoint(start.e + Math.Cos(a) * r, start.n + Math.Sin(a) * r);
    }

    // ---- The maps ----

    static readonly List<string> lately = new List<string>();

    // A random map with a 3D world. Only maps that came with the game, so that everyone has them, and rather one that has
    // not been played lately
    // played: the maps of the rounds so far. None of them comes again until all have been played (2026-12-31, Anders), and with
    // both kinds five rounds always have two or three of each
    public static MapDefinition RandomMap(Terrain terrain, List<MapDefinition> played = null)
    {
        if (terrain == Terrain.Both && played != null && played.Count < Rounds)
        {
            int sprint = played.FindAll(m => m.IsSprint).Count, most = (Rounds + 1) / 2;
            if (sprint >= most) terrain = Terrain.Forest;
            else if (played.Count - sprint >= most) terrain = Terrain.Sprint;
        }
        List<MapDefinition> fits = Offered(false).FindAll(m => !(terrain == Terrain.Forest && m.IsSprint || terrain == Terrain.Sprint && !m.IsSprint));
        if (played == null || played.Count == 0) return OneOf(fits);
        List<MapDefinition> left = fits.FindAll(m => !played.Exists(p => p.id == m.id));
        if (left.Count == 0) left = fits.FindAll(m => fits.Count == 1 || m.id != played[played.Count - 1].id);
        return OneOf(left);
    }

    // The maps this can be played on. alone: also this player's own maps
    public static List<MapDefinition> Offered(bool alone)
    {
        var fits = new List<MapDefinition>();
        foreach (MapDefinition m in MapDefinition.All)
        {
            if (m == null || !alone && (m.isPrivate || MapDefinition.BuiltInVersion(m.id) < 0)) continue;
            if (TvWorldData.HasWorld(m, true)) fits.Add(m);
        }
        fits.Sort((a, b) => string.Compare(a.displayName, b.displayName, StringComparison.CurrentCultureIgnoreCase));
        return fits;
    }

    static MapDefinition OneOf(List<MapDefinition> fits)
    {
        if (fits.Count == 0) return null;
        while (lately.Count > fits.Count / 2) lately.RemoveAt(0);
        List<MapDefinition> fresh = fits.FindAll(m => !lately.Contains(m.id));
        if (fresh.Count == 0) fresh = fits;
        MapDefinition map = fresh[UnityEngine.Random.Range(0, fresh.Count)];
        lately.Remove(map.id);
        lately.Add(map.id);
        return map;
    }

    // The maps picked in GuessMapPicker (Terrain.Chosen), kept on this computer. Only the host's count
    static List<string> picked;
    static string PickedKey => LocalPrefs.Key("Guess.Maps");

    public static List<string> Picked
    {
        get
        {
            if (picked == null) picked = new List<string>(PlayerPrefs.GetString(PickedKey, "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            return picked;
        }
        set
        {
            picked = new List<string>(value);
            PlayerPrefs.SetString(PickedKey, string.Join("|", picked));
            PlayerPrefs.Save();
        }
    }

    // Those of them that can be played on here (one's own maps only alone)
    public static List<MapDefinition> PickedMaps(bool alone)
    {
        var maps = new List<MapDefinition>();
        if (Picked.Count == 0) return maps;
        foreach (string id in Picked)
        {
            MapDefinition m = MapDefinition.FindExact(id);
            if (m != null && (alone || !m.isPrivate && MapDefinition.BuiltInVersion(m.id) >= 0) && TvWorldData.HasWorld(m, true)) maps.Add(m);
        }
        return maps;
    }

    // The map of the next round, for the player who leads the game; null: the same one again. played: the maps of the rounds
    // so far, in order
    public static MapDefinition NextMap(Setup setup, bool alone, List<MapDefinition> played)
    {
        if (setup.terrain != Terrain.Chosen) return setup.newMaps ? RandomMap(setup.terrain, played) : null;
        // (a host who took over after another has not picked the maps of this game: on with those played so far)
        List<MapDefinition> pool = RaceCourse != null ? PickedMaps(alone) : new List<MapDefinition>();
        if (pool.Count == 0) foreach (MapDefinition m in played) if (!pool.Contains(m)) pool.Add(m);
        if (pool.Count == 0) return null;
        // Every chosen map once before any comes again, then any of them (2026-12-29, Anders), but not the same twice in a row
        List<MapDefinition> left = pool.FindAll(m => !played.Exists(p => p.id == m.id));
        if (left.Count == 0) left = pool.FindAll(m => pool.Count == 1 || m.id != played[played.Count - 1].id);
        return left[UnityEngine.Random.Range(0, left.Count)];
    }

    public static int MapKey(MapDefinition map) => map != null ? LobbySettingsUI.CourseKey(map.id) : 0;

    public static MapDefinition MapOf(int key)
    {
        // (the lobby host's private map is not in All)
        if (CourseLoader.LoadedMap != null && MapKey(CourseLoader.LoadedMap) == key) return CourseLoader.LoadedMap;
        foreach (MapDefinition m in MapDefinition.All) if (MapKey(m) == key) return MapDefinition.FindExact(m.id);
        return null;
    }

    // ---- The course that stands in for one ----
    // A race needs a course: it tells everyone in the lobby which map to have ready, and the race's scene loads its map.
    // This one is only a start and a finish in the middle of the map. The start of a round is never sent with it.

    const string IdStart = "guess-", AnyMap = "A random map";
    public static bool IsStandIn(CourseData course) => course != null && course.id != null && course.id.StartsWith(IdStart, StringComparison.Ordinal);

    // The game being played, on the computer that started it (the others get it as the host's course)
    public static CourseData RaceCourse { get; private set; }
    static CourseData next;
    static string nextFor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        RaceCourse = next = null;
        nextFor = null;
        lately.Clear();
    }

    // The course the lobby (or the single player page) goes out on with these game modes: the chosen one, or in this game a
    // stand-in on a random map, the same one until the game has been played
    public static CourseData CourseFor(ExtraMode modes, CourseData chosen, bool alone = false)
    {
        if ((modes & ExtraMode.Guess) == 0) return chosen;
        Terrain terrain = Setup.From(modes).terrain;
        string key = terrain + "|" + (terrain == Terrain.Chosen ? alone + string.Join("|", Picked) : "");
        if (next != null && nextFor == key) return next;
        List<MapDefinition> maps = terrain == Terrain.Chosen ? PickedMaps(alone) : new List<MapDefinition>();
        MapDefinition map = maps.Count > 0 ? OneOf(maps) : RandomMap(terrain == Terrain.Chosen ? Terrain.Both : terrain);
        next = map != null ? StandIn(map) : null;
        if (maps.Count > 0) next.name = maps.Count == 1 ? map.displayName : "One of " + maps.Count + " chosen maps";
        nextFor = key;
        return next;
    }

    public static CourseData StandIn(MapDefinition map)
    {
        var middle = new CoursePoint(Math.Round((map.minx + (double)map.maxx) / 2.0), Math.Round((map.miny + (double)map.maxy) / 2.0));
        return new CourseData
        {
            id = IdStart + Guid.NewGuid().ToString("N").Substring(0, 8),
            mapId = map.id,
            background = map.defaultBackground ?? "",
            name = AnyMap,
            author = "",
            authorId = "",
            start = middle,
            finish = new CoursePoint(middle.e + 1, middle.n)
        };
    }

    // The game starts now, or (null) another kind of race, or nothing does any more
    public static void Starting(CourseData course)
    {
        RaceCourse = IsStandIn(course) ? course : null;
        if (RaceCourse != null) next = null;
    }

    // "A random forest map": in the lobby and on the single player page
    public static string CourseName(CourseData course)
    {
        if (!string.IsNullOrEmpty(course.name) && course.name != AnyMap) return course.name;
        MapDefinition map = MapDefinition.FindExact(course.mapId);
        return map == null ? AnyMap : map.IsSprint ? "A random sprint map" : "A random forest map";
    }
}
