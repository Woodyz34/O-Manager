using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class GameModeHandler : MonoBehaviour
{
    public List<Texture2D> gameModes = new List<Texture2D>();
    public string gameMode;

    void Awake()
    {
        gameModes.Clear();
        gameModes.AddRange(Resources.LoadAll<Texture2D>("GameModes"));
        // "Your runners" first: it is the default
        gameModes.Sort((a, b) => (b.name == GameModes.YourRunners).CompareTo(a.name == GameModes.YourRunners));
        gameMode = gameModes.Count > 0 ? gameModes[0].name : GameModes.YourRunners;
        // The runner pool picked last time (2026-11-15): a new lobby starts with it
        string last = LastPool;
        if (last != null) gameMode = last;
        savedMode = gameMode;
    }
    public void SetGameMode(string GameMode)
    {
        gameMode = GameMode;
    }

    string savedMode;

    // The pool is set from many places (the pop-ups, taking over as host ...): it is saved when it has changed
    void Update()
    {
        // Timed for the 3D mode's slow-frame log (RunPerf, 2026-11-26)
        long perfStart = System.Diagnostics.Stopwatch.GetTimestamp();
        UpdateTimed();
        RunPerf.Add(RunPerf.Part.GameMode, System.Diagnostics.Stopwatch.GetTimestamp() - perfStart);
    }

    void UpdateTimed()
    {
        if (gameMode == savedMode || string.IsNullOrWhiteSpace(gameMode)) return;
        savedMode = gameMode;
        LastPool = gameMode;
    }

    const string LastPoolKey = "RunnerPool.Last";

    // The runner pool (with its values: max average, same stats) picked last, in the lobby or on the single player
    // page; null when none was saved or it is not a pool the game has any more
    public static string LastPool
    {
        get
        {
            string saved = PlayerPrefs.GetString(LastPoolKey, "");
            if (string.IsNullOrWhiteSpace(saved)) return null;
            string id = GameModes.PoolId(saved);
            foreach (string pool in GameModes.LobbyPools) if (pool == id) return saved;
            return null;
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            PlayerPrefs.SetString(LastPoolKey, value);
            PlayerPrefs.Save();
        }
    }
}

// The runner pools (the lobby's "Runner pool"; the pictures in Resources/GameModes are named after them).
// The names are sent over the network, so they stay as they are; PoolName is what the screens show.
// "Choose a runner of three" was removed on 2026-11-02 (user's wish).
public static class GameModes
{
    public const string YourRunners = "Your runners";
    public const string ChooseAny = "Choose whomever you want";

    // "Same stats" (added 2026-11-04): the host sets speed and technique, everyone picks any runner and all of them
    // run with those values. Sent as "Same stats|<speed>|<technique>" (MakeSameStats).
    // Relays (2026-11-11): the host may set other values for each leg. Leg 1 stays "|<speed>|<technique>" and legs
    // 2, 3, ... follow as one more part of hex pairs: "Same stats|85|70|5A465046" = leg 2 90/70, leg 3 80/70.
    // Kept short so ten legs still fit the lobby's 64-character network string. A leg without values of its own
    // uses the last leg's values.
    public const string SameStatsMode = "Same stats";

    // "Open packs" (2026-11-13): every player opens one free pack per leg (one in an individual race) and races with
    // what comes out. The runners are on loan for the round and never saved to My Runners (OpenPacks.cs).
    public const string OpenPacksMode = "Open packs";

    // "Max average overall" (2026-11-13): with Your runners or Any runner the host can cap the team's average overall,
    // so the best runners must be paired with weaker ones. Sent after the pool as "#<cap>": "Your runners#75".
    public const char CapMark = '#';
    public const int MinCap = 40, MaxCap = 99, DefaultCap = 75;

    // "Random runners" (2026-11-16): everyone gets this many random runners on loan for the round and picks from
    // them. Sent as "Random runners|<count>". (Your runners no longer fills up to 10 with loans: only what the legs need.)
    public const string RandomMode = "Random runners";
    public const int MinRandom = 1, MaxRandom = 30, DefaultRandom = 10;

    // The runner pools offered in the lobby and, since 2026-11-13, in single player too
    public static readonly string[] LobbyPools = { YourRunners, ChooseAny, SameStatsMode, OpenPacksMode, RandomMode };

    public static bool IsRandom(string mode) => !string.IsNullOrEmpty(mode) && mode.StartsWith(RandomMode);

    // How many random runners everyone gets, or 0 when the pool is not "Random runners"
    public static int RandomCount(string mode)
    {
        if (!IsRandom(mode)) return 0;
        int bar = mode.IndexOf('|');
        if (bar < 0 || !int.TryParse(mode.Substring(bar + 1), out int count)) return DefaultRandom;
        return Mathf.Clamp(count, MinRandom, MaxRandom);
    }

    public static string MakeRandom(int count) => RandomMode + "|" + Mathf.Clamp(count, MinRandom, MaxRandom);

    // Pools where the player picks among their own or lent runners (the "Your runners" picking)
    public static bool PicksFromCollection(string mode) => IsYourRunners(mode) || IsRandom(mode);

    // The whole scale (2026-11-13, the user wanted every value). Speed 0 would never reach the finish, so it starts at 1.
    public const int MinSpeed = 1, MaxSpeed = 100, MinTechnique = 0, MaxTechnique = 100;
    public const int MaxLegs = 10;

    public static string PoolName(string mode)
    {
        if (string.IsNullOrEmpty(mode)) return "...";
        if (IsSameStats(mode))
        {
            if (!TryGetSameStatsLegs(mode, out List<Vector2Int> legs)) return "Same stats";
            List<int> speeds = SameStatsSpeedsOf(mode);
            bool speedsAlike = speeds == null || speeds.TrueForAll(s => s == speeds[0]);
            if (!AllLegsAlike(legs) || !speedsAlike) return "Same stats per leg";   // kept short for the lobby bar
            return "Same stats " + legs[0].x + "/" + (speeds != null ? speeds[0] : legs[0].x) + "/" + legs[0].y;   // physics/speed/technique
        }
        if (IsRandom(mode)) return mode.Contains("|") ? RandomCount(mode) + " random runners" : RandomMode;
        string id = PoolId(mode);
        string name = IsYourRunners(id) ? "Your runners" : id == ChooseAny ? "Any runner" : id;
        int cap = Cap(mode);
        return cap > 0 ? name + ", avg max " + cap : name;
    }

    // The hover text of the runner pool shown in the lobby: explains the pool that is picked now, nothing else
    public static string ExplainPool(string mode, bool noRunners)
    {
        if (string.IsNullOrEmpty(mode) || mode == "...") return "";
        if (noRunners) return "No runners: this game mode gives everyone a set runner, so the runner pool does not matter.";
        int cap = Cap(mode);
        return PoolName(mode) + ": " + PoolDescription(mode) + (cap > 0 ? " Average overall at most " + cap + "." : "");
    }

    public static string PoolDescription(string mode)
    {
        if (IsSameStats(mode)) return "You set physics, speed and technique (for each leg in a relay). Nobody picks a runner: everyone runs as themselves with your values.";
        if (IsOpenPacks(mode)) return "Everyone opens one free pack per leg and races with what comes out. The runners are only on loan.";
        if (IsRandom(mode)) return "Everyone gets " + (mode.Contains("|") ? RandomCount(mode) + " " : "a few ") + "random runners on loan for the race and picks from them.";
        return IsYourRunners(mode) ? "Everyone races with runners from their own collection. Only runners that are missing for the legs are lent." : "Everyone may pick any runner in the game.";
    }

    // The option id of a mode ("Same stats|85|70" is the option "Same stats", "Your runners#75" is "Your runners")
    public static string PoolId(string mode)
    {
        if (IsSameStats(mode)) return SameStatsMode;
        if (IsRandom(mode)) return RandomMode;
        if (string.IsNullOrEmpty(mode)) return mode;
        int mark = mode.IndexOf(CapMark);
        return mark >= 0 ? mode.Substring(0, mark) : mode;
    }

    public static bool IsOpenPacks(string mode) => !string.IsNullOrEmpty(mode) && mode.StartsWith(OpenPacksMode);

    // Only Your runners and Any runner can have a max average overall
    public static bool CanHaveCap(string mode)
    {
        string id = PoolId(mode);
        return id == YourRunners || id == ChooseAny;
    }

    // The host's max average overall, or 0 when there is none
    public static int Cap(string mode)
    {
        if (!CanHaveCap(mode)) return 0;
        int mark = mode.IndexOf(CapMark);
        if (mark < 0 || !int.TryParse(mode.Substring(mark + 1), out int cap)) return 0;
        return Mathf.Clamp(cap, MinCap, MaxCap);
    }

    // The pool as it counts on this course: the max average overall is for relays only (2026-11-16)
    public static string OnCourse(string mode, CourseData course) =>
        course != null && course.IsRelay() ? mode : WithCap(mode, 0);

    // The pool with this cap (0 = none). Pools that cannot have one are given back as they are.
    public static string WithCap(string mode, int cap)
    {
        if (!CanHaveCap(mode)) return mode;
        string id = PoolId(mode);
        return cap > 0 ? id + CapMark + Mathf.Clamp(cap, MinCap, MaxCap) : id;
    }

    public static bool IsSameStats(string mode) => !string.IsNullOrEmpty(mode) && mode.StartsWith(SameStatsMode);

    public static string MakeSameStats(int speed, int technique)
    {
        return MakeSameStats(new List<Vector2Int> { new Vector2Int(speed, technique) });
    }

    // One speed/technique pair per leg (x = speed, y = technique). Legs at the end that only repeat the leg before
    // are left out, so a plain race or a relay with the same values everywhere gives the short "Same stats|85|70".
    // With a sprint speed per leg too (2026-11-16): sent after the legs as "|S" and two hex digits per leg, so
    // "Same stats|85|70||S5A" is physics 85, technique 70, speed 90. Without it, speed = physics (older lobbies).
    public static string MakeSameStats(IList<Vector2Int> legs, IList<int> speeds)
    {
        if (speeds == null || speeds.Count == 0) return MakeSameStats(legs);
        if (legs == null || legs.Count == 0) legs = new List<Vector2Int> { new Vector2Int(MaxSpeed, MaxTechnique) };
        int count = Mathf.Min(MaxLegs, Mathf.Max(legs.Count, speeds.Count));
        Vector2Int LegAt(int i) => Clamp(legs[Mathf.Min(i, legs.Count - 1)]);
        int SpeedAt(int i) => Mathf.Clamp(speeds[Mathf.Min(i, speeds.Count - 1)], MinSpeed, MaxSpeed);
        // Legs at the end that only repeat the leg before are left out
        while (count > 1 && LegAt(count - 1) == LegAt(count - 2) && SpeedAt(count - 1) == SpeedAt(count - 2)) count--;
        System.Text.StringBuilder more = new System.Text.StringBuilder();
        System.Text.StringBuilder s = new System.Text.StringBuilder();
        for (int i = 0; i < count; i++)
        {
            if (i > 0) more.Append(LegAt(i).x.ToString("X2")).Append(LegAt(i).y.ToString("X2"));
            s.Append(SpeedAt(i).ToString("X2"));
        }
        return SameStatsMode + "|" + LegAt(0).x + "|" + LegAt(0).y + "|" + more + "|S" + s;
    }

    // The sprint speed of every leg in a "Same stats" mode, or null when it has none (then physics is used)
    public static List<int> SameStatsSpeedsOf(string mode)
    {
        if (!IsSameStats(mode)) return null;
        string[] parts = mode.Split('|');
        foreach (string part in parts)
        {
            if (part.Length < 3 || part[0] != 'S' || part == SameStatsMode) continue;
            List<int> speeds = new List<int>();
            for (int i = 1; i + 2 <= part.Length && speeds.Count < MaxLegs; i += 2)
            {
                if (!int.TryParse(part.Substring(i, 2), System.Globalization.NumberStyles.HexNumber, null, out int v)) break;
                speeds.Add(Mathf.Clamp(v, MinSpeed, MaxSpeed));
            }
            return speeds.Count > 0 ? speeds : null;
        }
        return null;
    }

    public static string MakeSameStats(IList<Vector2Int> legs)
    {
        List<Vector2Int> clamped = new List<Vector2Int>();
        if (legs != null)
            for (int i = 0; i < legs.Count && i < MaxLegs; i++) clamped.Add(Clamp(legs[i]));
        if (clamped.Count == 0) clamped.Add(Clamp(new Vector2Int(MaxSpeed, MaxTechnique)));
        while (clamped.Count > 1 && clamped[clamped.Count - 1] == clamped[clamped.Count - 2]) clamped.RemoveAt(clamped.Count - 1);

        string mode = SameStatsMode + "|" + clamped[0].x + "|" + clamped[0].y;
        if (clamped.Count > 1)
        {
            System.Text.StringBuilder more = new System.Text.StringBuilder();
            for (int i = 1; i < clamped.Count; i++) more.Append(clamped[i].x.ToString("X2")).Append(clamped[i].y.ToString("X2"));
            mode += "|" + more;
        }
        return mode;
    }

    static Vector2Int Clamp(Vector2Int v)
    {
        return new Vector2Int(Mathf.Clamp(v.x, MinSpeed, MaxSpeed), Mathf.Clamp(v.y, MinTechnique, MaxTechnique));
    }

    // Leg 1's values (the only ones, outside relays)
    public static bool TryGetSameStats(string mode, out int speed, out int technique)
    {
        speed = 0;
        technique = 0;
        if (!TryGetSameStatsLegs(mode, out List<Vector2Int> legs)) return false;
        speed = legs[0].x;
        technique = legs[0].y;
        return true;
    }

    // Every leg's values, leg 1 first. Legs after the last one in the list use the last one's values.
    public static bool TryGetSameStatsLegs(string mode, out List<Vector2Int> legs)
    {
        legs = null;
        if (!IsSameStats(mode)) return false;
        string[] parts = mode.Split('|');
        if (parts.Length < 3 || !int.TryParse(parts[1], out int speed) || !int.TryParse(parts[2], out int technique)) return false;
        legs = new List<Vector2Int> { Clamp(new Vector2Int(speed, technique)) };
        if (parts.Length >= 4)
        {
            string more = parts[3];
            for (int i = 0; i + 4 <= more.Length && legs.Count < MaxLegs; i += 4)
            {
                if (!int.TryParse(more.Substring(i, 2), System.Globalization.NumberStyles.HexNumber, null, out int s)) break;
                if (!int.TryParse(more.Substring(i + 2, 2), System.Globalization.NumberStyles.HexNumber, null, out int t)) break;
                legs.Add(Clamp(new Vector2Int(s, t)));
            }
        }
        return true;
    }

    // The values of one leg (index from 0) in a list from TryGetSameStatsLegs
    public static Vector2Int LegValues(IList<Vector2Int> legs, int leg)
    {
        return legs[Mathf.Clamp(leg, 0, legs.Count - 1)];
    }

    static bool AllLegsAlike(List<Vector2Int> legs)
    {
        for (int i = 1; i < legs.Count; i++) if (legs[i] != legs[0]) return false;
        return true;
    }

    // The values every runner uses in the competition being played (x = speed, y = technique, one per relay leg),
    // or null when the runners keep their own. Set on each player when the runner picking starts.
    public static List<Vector2Int> SameStatsLegs
    {
        get => sameStatsLegs;
        set
        {
            sameStatsCopies.Clear();
            sameStatsLegs = value != null && value.Count > 0 ? value : null;
        }
    }
    static List<Vector2Int> sameStatsLegs;

    // The sprint speed per leg in the competition being played, or null (then physics is used on sprint too)
    public static List<int> SameStatsSpeeds
    {
        get => sameStatsSpeeds;
        set
        {
            sameStatsCopies.Clear();
            sameStatsSpeeds = value != null && value.Count > 0 ? value : null;
        }
    }
    static List<int> sameStatsSpeeds;

    // The sprint speed of one leg, or CardData.NoValue
    public static float SameStatsSpeedForLeg(int leg)
    {
        if (sameStatsLegs == null || sameStatsSpeeds == null) return CardData.NoValue;
        return sameStatsSpeeds[Mathf.Clamp(leg, 0, sameStatsSpeeds.Count - 1)];
    }
    static readonly Dictionary<(CardData, Vector3Int), CardData> sameStatsCopies = new Dictionary<(CardData, Vector3Int), CardData>();

    public static bool SameStatsActive => sameStatsLegs != null;

    // The values of one leg in the competition being played (leg 0 outside relays)
    public static Vector2Int? SameStatsForLeg(int leg)
    {
        return sameStatsLegs == null ? (Vector2Int?)null : LegValues(sameStatsLegs, leg);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSameStats()
    {
        sameStatsLegs = null;
        sameStatsSpeeds = null;
        sameStatsCopies.Clear();
    }

    // The runners to pick from: as they are, or copies with the host's values in "Same stats" (the values of that
    // relay leg; leg 0 outside relays). The same copy is given back every time for the same values.
    public static List<CardData> WithSameStats(List<CardData> cards, int leg = 0)
    {
        Vector2Int? values = SameStatsForLeg(leg);
        if (values == null || cards == null) return cards;
        float speed = SameStatsSpeedForLeg(leg);
        List<CardData> result = new List<CardData>(cards.Count);
        foreach (CardData card in cards)
        {
            if (card == null) continue;
            var key = (card, new Vector3Int(values.Value.x, values.Value.y, Mathf.RoundToInt(speed)));
            if (!sameStatsCopies.TryGetValue(key, out CardData copy))
            {
                copy = card.WithStats(values.Value.x, values.Value.y, speed);
                sameStatsCopies[key] = copy;
            }
            result.Add(copy);
        }
        return result;
    }

    // "Same stats": the runner a player runs as, named after the player, with the values of that leg
    public static CardData SameStatsRunner(string playerName, int leg, bool man)
    {
        Vector2Int values = SameStatsForLeg(leg) ?? new Vector2Int(80, 80);
        return new CardData(playerName, values.x, values.y, null, null, man ? "H21" : "D21", man, null) { sprintSpeed = SameStatsSpeedForLeg(leg) };
    }

    public static bool IsYourRunners(string mode) => !string.IsNullOrEmpty(mode) && mode.Contains(YourRunners);

    // How many different runners the player owns
    public static int OwnedRunnerCount() => RunnerCollection.OwnedCards().Count;

    // How many runners the player can race with in "Your runners": at least 10, with runners on loan
    public static int RaceRunnerCount() => Mathf.Max(OwnedRunnerCount(), RunnerCollection.RaceMinimum);

    // In "Your runners" a relay can only be run when every player owns at least as many runners as it has legs.
    // Returns why not, or null when it is fine.
    // Since 2026-11-16 the missing runners are lent (RunnerRules.YourRunnersPool), so a relay can always be run.
    public static string RelayNeedsMoreRunners(CourseData course, string mode) => null;
}
