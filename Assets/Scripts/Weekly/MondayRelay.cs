using System;
using System.Collections.Generic;
using System.Globalization;
using Fusion;
using UnityEngine;

// The Monday relay (2026-11-25, Anders): every Monday at 21:00 Swedish time a big relay in a lobby that the game
// makes by itself. The lobby opens 5 minutes before the start. Nobody is the host: everyone joins the same lobby
// (a fixed name for the week), the first one in is the host without knowing it (Photon's master client, which moves
// to another player when it leaves), and everything a host does is done on the clock (MondayRelayLobby, RelayRace).
//
// The relay: three random relays made by the players (published in the course builder) that have at least 2 legs,
// every leg longer than 3 km (filled up with other relays when there are not three such). Everyone in the lobby votes, and the one with the most votes is run. Every leg gets a
// random class rule (D18, H18, D20, H20, D21, H21): only runners of that class may run it. The pool is Your runners
// (Anders 2026-11-25): a player without a runner of a leg's class gets one on loan (RunnerRules.YourRunnersPool).
//
// Times are worked out from the computer's clock in UTC, turned into Swedish time here (no time zone database: the
// game runs on Windows, Mac and Linux, and the names of the zones differ).
public static class MondayRelay
{
    // ---- The schedule ----

    public const DayOfWeek Day = DayOfWeek.Monday;
    public const int StartHour = 21;                         // Swedish time
    public const int StartMinute = 0;
    public static readonly TimeSpan OpensBefore = TimeSpan.FromMinutes(5);
    // The votes are counted at 21:00 itself (2026-11-29, Anders: voting should be open to the very last second)
    public static readonly TimeSpan VoteClosesBefore = TimeSpan.Zero;
    // A lobby that has not started by then (nobody was in it at 21:00) still starts when someone comes
    public static readonly TimeSpan LateStart = TimeSpan.FromMinutes(15);
    // The lobby belongs to this week's relay this long after the start (watching, the results, the way out)
    public static readonly TimeSpan LastsFor = TimeSpan.FromHours(3);

    // The rules for the relays that can come up
    public const int MinLegs = 2;                              // 2026-11-29, Anders: at least 2 legs
    public const float MinLegMeters = 3000f;                  // every leg longer than 3 km (along branch A)
    public const int Candidates = 3;

    // How long things may take when nobody is the host (seconds of real time)
    public const float PickSeconds = 120f;                    // picking the runners for every leg
    public const float DrawSeconds = 300f;                    // drawing one whole leg (the leg starts as soon as everyone has drawn)
    public const float StatsSeconds = 60f;                    // the statistics between the legs
    public const float FinalStatsSeconds = 30f;               // the statistics after the last leg, then the results
    public const float MapWaitSeconds = 180f;                 // waiting for everyone to have the map after 21:00

    // One week's relay
    public struct Event
    {
        public DateTime startUtc;
        // Read from the lobby's own name (FromName): the test run's ending in it ("" for the real relay)
        public string runOfName;
        public DateTime OpensUtc => startUtc - OpensBefore;
        public DateTime VoteClosesUtc => startUtc - VoteClosesBefore;
        public DateTime LateStartUtc => startUtc + LateStart;
        public DateTime EndsUtc => startUtc + LastsFor;
        // The Swedish date of the relay, e.g. "2026-11-30"
        // A test run (Tools > Testing) adds its own number, e.g. "2026-11-30-t4821", so every test is a new lobby
        public string Key => SwedishTime(startUtc).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + (runOfName ?? TestRunSuffix);
        public string FunName => MondayRelay.FunName(Key);
        public string SessionName => MondayRelay.SessionName(Key);
        public bool IsValid => startUtc != default;
    }

    public static DateTime NowUtc => DateTime.UtcNow + TestOffset;

    // Testing (Tools > O-Manager > Testing > Monday relay ...): the game's clock for the Monday relay is moved so the next
    // relay is a few minutes away. Kept in PlayerPrefs without the clone suffix, so editor clones (ParrelSync) on the
    // same computer share it. Never set in a normal game.
    public const string TestOffsetKey = "MondayRelay.TestOffsetSeconds";
    public static bool TestClock => TestOffset != TimeSpan.Zero;

    // Every "start in N minutes" is a run of its own (2026-11-30, Anders: test many times on the same day). Without it
    // the second test of a day got the first test's lobby in Photon and its "started" state: "This week's relay is over".
    public const string TestRunKey = "MondayRelay.TestRun";
    static string TestRunSuffix
    {
        get
        {
            if (!TestClock) return "";
            string run = PlayerPrefs.GetString(TestRunKey, "");
            return string.IsNullOrEmpty(run) ? "" : "-t" + run;
        }
    }

    static TimeSpan TestOffset
    {
        get
        {
            string text = PlayerPrefs.GetString(TestOffsetKey, "");
            if (text.Length > 0 && finishedRun != null && finishedRun == PlayerPrefs.GetString(TestRunKey, "")) return TimeSpan.Zero;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
        }
    }

    // Moves the clock so the next relay starts in the given number of minutes (its lobby opens 5 minutes before)
    public static void TestStartIn(double minutes)
    {
        PlayerPrefs.DeleteKey(TestOffsetKey);
        PlayerPrefs.DeleteKey(DoneKey);   // a new test run of the same Monday
        DateTime now = DateTime.UtcNow;
        Event next = Next(now + OpensBefore);   // a relay whose lobby is not open yet even with the 5 minutes added
        double offset = (next.startUtc - now).TotalSeconds - minutes * 60.0;
        PlayerPrefs.SetString(TestOffsetKey, offset.ToString("R", CultureInfo.InvariantCulture));
        PlayerPrefs.SetString(TestRunKey, ((DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond) % 100000).ToString(CultureInfo.InvariantCulture));
        PlayerPrefs.SetString(TestStartKey, next.startUtc.Ticks.ToString(CultureInfo.InvariantCulture));
        PlayerPrefs.Save();
    }

    // The test relay's start on the moved clock
    const string TestStartKey = "MondayRelay.TestStart";

    // A test relay that is over (its results seen, or 2.5 hours after its start on the moved clock) puts the real
    // clock back by itself (2026-11-30, Anders: after a test the card said the next relay was 7 December, though the
    // real one at 21:00 that evening had not been run). Called from the main menu, never during the relay.
    public static void EndFinishedTest()
    {
        if (!TestClock) return;
        if (!long.TryParse(PlayerPrefs.GetString(TestStartKey, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks)) return;
        Event test = new Event { startUtc = new DateTime(ticks, DateTimeKind.Utc) };
        bool done = PlayerPrefs.GetString(DoneKey, "") == test.Key;
        if (!done && NowUtc < test.startUtc + OverAfter) return;
        Debug.Log("Monday relay: the test run " + test.Key + " is over, back to the real clock");
        // Only this game goes back to the real clock: an editor clone on the same computer shares these settings and
        // may still be in the test relay (2026-11-30: the host got "Back to lobby" once the other player had left)
        finishedRun = PlayerPrefs.GetString(TestRunKey, "");
    }

    // The test run this game has seen the end of (its clock is the real one again); a new test run has a new number
    static string finishedRun;

    public static void TestReset()
    {
        PlayerPrefs.DeleteKey(TestOffsetKey);
        PlayerPrefs.DeleteKey(TestRunKey);
        PlayerPrefs.DeleteKey(TestStartKey);
        PlayerPrefs.DeleteKey(DoneKey);
        PlayerPrefs.Save();
    }

    // The relay whose lobby is open or racing now, else the next one
    public static Event Current(DateTime nowUtc)
    {
        Event last = Last(nowUtc);
        if (last.IsValid && nowUtc < last.EndsUtc) return last;
        return Next(nowUtc);
    }

    // The latest relay whose lobby has opened (it may be over)
    public static Event Last(DateTime nowUtc)
    {
        // Next is the first relay whose lobby has not opened yet, so the one the week before it has
        Event next = Next(nowUtc);
        return new Event { startUtc = StartUtcOf(SwedishTime(next.startUtc).Date.AddDays(-7)) };
    }

    // The next relay whose lobby has not opened yet
    public static Event Next(DateTime nowUtc)
    {
        DateTime local = SwedishTime(nowUtc).Date;
        for (int i = 0; i < 15; i++)
        {
            DateTime day = local.AddDays(i);
            if (day.DayOfWeek != Day) continue;
            DateTime start = StartUtcOf(day);
            if (start - OpensBefore > nowUtc) return new Event { startUtc = start };
        }
        return new Event { startUtc = StartUtcOf(local.AddDays(7)) };
    }

    static DateTime StartUtcOf(DateTime swedishDay)
    {
        DateTime local = new DateTime(swedishDay.Year, swedishDay.Month, swedishDay.Day, StartHour, StartMinute, 0, DateTimeKind.Unspecified);
        // Swedish time is UTC+1, or UTC+2 in summer; try summer first and check it
        DateTime summer = DateTime.SpecifyKind(local.AddHours(-2), DateTimeKind.Utc);
        if (IsSummerTime(summer)) return summer;
        return DateTime.SpecifyKind(local.AddHours(-1), DateTimeKind.Utc);
    }

    // ---- Swedish time (CET/CEST) ----

    // Summer time runs from 01:00 UTC on the last Sunday of March to 01:00 UTC on the last Sunday of October
    public static bool IsSummerTime(DateTime utc)
    {
        DateTime begins = LastSundayUtc(utc.Year, 3);
        DateTime ends = LastSundayUtc(utc.Year, 10);
        return utc >= begins && utc < ends;
    }

    static DateTime LastSundayUtc(int year, int month)
    {
        DateTime day = new DateTime(year, month, DateTime.DaysInMonth(year, month), 1, 0, 0, DateTimeKind.Utc);
        while (day.DayOfWeek != DayOfWeek.Sunday) day = day.AddDays(-1);
        return day;
    }

    public static DateTime SwedishTime(DateTime utc)
    {
        return DateTime.SpecifyKind(utc.AddHours(IsSummerTime(utc) ? 2 : 1), DateTimeKind.Unspecified);
    }

    // ---- Names ----

    // Always the same name (2026-11-29, Anders: "the competition should always be called Monday Relay")
    public const string Name = "Monday Relay";

    public static string FunName(string key) => Name;

    // The lobby's name in Photon. One per week, so everyone who joins this week's relay ends up in the same lobby.
    public static string SessionName(string key)
    {
        DateTime date;
        string datePart = key != null && key.Length > 10 ? key.Substring(0, 10) : key;
        string day = DateTime.TryParseExact(datePart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            ? date.ToString("d MMM", CultureInfo.InvariantCulture) : key;
        // A test run's lobby: "Monday Relay · 30 Nov · test 4821"
        int t = key != null ? key.IndexOf("-t", StringComparison.Ordinal) : -1;
        if (t > 0) day += " · test " + key.Substring(t + 2);
        return FunName(key) + " · " + day;
    }

    // ---- Is this the Monday relay? ----

    // The relay of the lobby the game is in now, or an invalid event when it is a normal lobby
    public static Event SessionEvent(NetworkRunner runner)
    {
        if (runner == null || runner.SessionInfo == null || !runner.SessionInfo.IsValid) return default;
        string name = runner.SessionInfo.Name;
        if (string.IsNullOrEmpty(name)) return default;
        // Worked out once per lobby and then kept: it is asked for many times a frame, and it must never change halfway
        if (name == eventName) return eventOfName;
        DateTime now = NowUtc;
        Event found = default;
        Event last = Last(now);
        Event next = Next(now);
        if (last.IsValid && name == last.SessionName) found = last;
        else if (name == next.SessionName) found = next;
        else found = FromName(name, now);
        eventName = name;
        eventOfName = found;
        // From here on the lobby's own test run, also if the test clock is put back meanwhile
        if (found.IsValid && found.runOfName == null) eventOfName.runOfName = TestRunSuffix;
        return eventOfName;
    }

    static string eventName;
    static Event eventOfName;

    // The relay a lobby's name says it is ("Monday Relay · 28 Dec", "Monday Relay · 28 Dec · test 4821"), whatever this
    // computer's clock or an old test says (2026-12-28, Anders: one player could pick a man on a leg for women. Its
    // game did not know that it was in the Monday relay when the legs' classes were asked for).
    static Event FromName(string name, DateTime nowUtc)
    {
        if (!name.StartsWith(Name + " · ", StringComparison.Ordinal)) return default;
        int test = name.IndexOf(" · test ", StringComparison.Ordinal);
        string run = test > 0 ? "-t" + name.Substring(test + " · test ".Length) : "";
        DateTime near = SwedishTime(Next(nowUtc).startUtc).Date;
        for (int k = 0; k <= 60; k++)
        {
            int weeks = (k & 1) == 0 ? -k / 2 : (k + 1) / 2;    // the nearest Mondays first: 0, 1, -1, 2, -2 ...
            Event e = new Event { startUtc = StartUtcOf(near.AddDays(7 * weeks)), runOfName = run };
            if (e.SessionName == name) return e;
        }
        return default;
    }

    public static bool InSession(NetworkRunner runner) => SessionEvent(runner).IsValid;

    // A lobby named like a Monday relay ("Monday Relay · 30 Nov", "Monday Relay · 30 Nov · test 4821"), whatever the
    // clock says. For what must never go wrong at the end, like the button out of the results (2026-11-30, Anders: the
    // host of a Monday relay test still got "Back to lobby").
    public static bool NamedLikeOne(NetworkRunner runner)
    {
        if (runner == null || runner.SessionInfo == null || !runner.SessionInfo.IsValid) return false;
        string name = runner.SessionInfo.Name;
        return !string.IsNullOrEmpty(name) && name.StartsWith(Name + " · ", StringComparison.Ordinal);
    }

    // In the Monday relay's lobby or race now
    public static bool Active
    {
        get
        {
            NetworkPlayer local = NetworkPlayer.Local;
            return local != null && local.Runner != null && local.Runner.GameMode == GameMode.Shared && InSession(local.Runner);
        }
    }

    public static Event ActiveEvent
    {
        get
        {
            NetworkPlayer local = NetworkPlayer.Local;
            return local != null ? SessionEvent(local.Runner) : default;
        }
    }

    // Set by the main menu's Monday relay card: the multiplayer page joins the lobby at once
    public static bool AutoJoin { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        AutoJoin = false;
        finishedRun = null;
        eventName = null;
        eventOfName = default;
        cachedKey = null;
        seenChoices = "";
        seenExtra = "";
        seenState = 0;
        seenPick = 0;
        cloudKey = null;
        asking = false;
        nextAsk = 0f;
    }

    // ---- What the lobby has seen of the host's choices (kept when the host leaves and someone else takes over) ----

    static string cachedKey;
    static string seenChoices = "";
    static string seenExtra = "";
    static int seenState;
    static int seenPick;

    public const int StateNone = 0, StateVoting = 1, StateChosen = 2, StateStarted = 3;

    public static void Remember(string key, string choices, string extra, int state, int pick)
    {
        if (cachedKey != key)
        {
            cachedKey = key;
            seenChoices = "";
            seenExtra = "";
            seenState = 0;
            seenPick = 0;
        }
        if (!string.IsNullOrEmpty(choices)) seenChoices = choices;
        if (!string.IsNullOrEmpty(extra)) seenExtra = extra;
        seenState = Mathf.Max(seenState, state);
        if (pick > 0) seenPick = pick;
    }

    public static void Recall(string key, out string choices, out string extra, out int state, out int pick)
    {
        if (cachedKey != key)
        {
            choices = "";
            extra = "";
            state = 0;
            pick = 0;
            return;
        }
        choices = seenChoices;
        extra = seenExtra;
        state = seenState;
        pick = seenPick;
    }

    // ---- The relays that can come up ----

    // Why a relay can't be the Monday relay, or null when it can. Not strict: the legs may be any length (only when no
    // relay at all follows the rules).
    public static string NotEligible(CourseData course, bool strict = true)
    {
        if (course == null || !course.IsRelay()) return "not a relay";
        if (course.legs < MinLegs) return "fewer than " + MinLegs + " legs";
        for (int leg = 0; strict && leg < course.legs; leg++)
        {
            CourseData legCourse = course.Route(leg, null).course;
            if (legCourse == null || legCourse.LengthMeters() <= MinLegMeters) return "leg " + (leg + 1) + " is not longer than 3 km";
        }
        if (PackedText.Size(course.ToLobbyString()) > CourseData.MaxLobbyChars) return "too big to send to the lobby";
        if (!MapForEveryone(course.mapId)) return "the map is not shared";
        return null;
    }

    // A map that everyone can get: built into the game, or shared by a player (SharedMaps)
    static bool MapForEveryone(string mapId)
    {
        if (string.IsNullOrEmpty(mapId)) return false;
        MapDefinition map = MapDefinition.FindExact(mapId);
        if (map != null && !map.isLocal) return true;              // built into the game
        if (map != null && map.isSharedCopy) return true;          // a copy of a map another player shares
        // This player's own imported map, imported as Public: shared with everyone (SharedMaps). The cloud list of
        // shared maps leaves out the player's own maps, so it has to be seen here (2026-11-29: the host's own relays on
        // its own maps, like 10Mila, never came up).
        if (map != null && map.isLocal && !map.isPrivate && !map.isBorrowed) return true;
        return SharedMaps.IsListed(mapId);
    }

    // Three relays at random among the ones that may come up. The same list gives the same three for everyone in the
    // same week (the order of the list does not matter: they are sorted by id first).
    public static List<CourseData> PickCandidates(List<CourseData> all, string key, bool strict, int count = Candidates)
    {
        List<CourseData> eligible = new List<CourseData>();
        HashSet<string> ids = new HashSet<string>();
        foreach (CourseData course in all)
        {
            if (course == null || string.IsNullOrEmpty(course.id) || !ids.Add(course.id)) continue;
            string why;
            try { why = NotEligible(course, strict); }
            catch (Exception e) { why = e.Message; }
            if (why == null) eligible.Add(course);
            else if (strict && course.IsRelay()) Debug.Log("Monday relay: \"" + course.name + "\" can't come up (" + why + ")");
        }
        eligible.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
        System.Random random = new System.Random((int)Hash("candidates|" + key));
        List<CourseData> picked = new List<CourseData>();
        while (picked.Count < count && eligible.Count > 0)
        {
            int index = random.Next(eligible.Count);
            picked.Add(eligible[index]);
            eligible.RemoveAt(index);
        }
        return picked;
    }

    // ---- The class of every leg ----

    public static readonly LegSex[] Classes = { LegSex.D18, LegSex.H18, LegSex.D20, LegSex.H20, LegSex.D21, LegSex.H21 };

    // A random class for every leg, the same for everyone in the lobby (from the date and the relay). Never the same
    // class on two legs in a row, and both women's and men's legs when there are 3 legs or more.
    public static List<LegSex> LegClasses(string key, string courseId, int legs)
    {
        System.Random random = new System.Random((int)Hash("classes|" + key + "|" + courseId));
        List<LegSex> result = new List<LegSex>();
        for (int tries = 0; tries < 50; tries++)
        {
            result.Clear();
            for (int leg = 0; leg < legs; leg++)
            {
                LegSex pick;
                do { pick = Classes[random.Next(Classes.Length)]; }
                while (leg > 0 && pick == result[leg - 1]);
                result.Add(pick);
            }
            bool women = result.Exists(RunnerRules.IsWomen);
            bool men = result.Exists(RunnerRules.IsMen);
            if (legs < 3 || (women && men)) break;
        }
        return result;
    }

    // The leg rules of the relay run now in the Monday relay's lobby, or null outside it
    public static List<LegSex> ActiveLegRules(CourseData course)
    {
        if (course == null || !course.IsRelay() || course.legs <= 0) return null;
        Event e = ActiveEvent;
        // The player's own object may not be there yet: the lobby says it as well
        if (!e.IsValid && NetworkPlayer.Local == null) e = SessionEvent(UnityEngine.Object.FindAnyObjectByType<NetworkRunner>());
        if (!e.IsValid) return null;
        return LegClasses(e.Key, course.id ?? "", course.legs);
    }

    public static string ClassList(List<LegSex> classes)
    {
        List<string> names = new List<string>();
        foreach (LegSex c in classes) names.Add(RunnerRules.SexName(c));
        return string.Join("  ·  ", names);
    }

    // ---- Before, during and after (the main menu card, 2026-11-29, Anders) ----

    public enum Phase { Later, Open, Running, Completed }

    // A relay that has not been handed in by anyone this long after the start is taken as over (nobody came, or the
    // cloud script is not up to date)
    static readonly TimeSpan OverAfter = TimeSpan.FromMinutes(150);
    // The last team in: the relay is over a few minutes after it (the results screen, then back to the lobby)
    static readonly TimeSpan OverAfterLastTeam = TimeSpan.FromMinutes(5);
    const string DoneKey = "MondayRelay.Done";

    public static Phase PhaseOf(Event e, DateTime now)
    {
        if (now < e.OpensUtc) return Phase.Later;
        if (now < e.startUtc) return Phase.Open;
        if (PlayerPrefs.GetString(DoneKey, "") == e.Key) return Phase.Completed;
        if (now >= e.startUtc + OverAfter) return Phase.Completed;
        if (cloudKey == e.Key && cloudFinished > 0 && cloudLastAt > 0
            && now >= DateTimeOffset.FromUnixTimeMilliseconds(cloudLastAt).UtcDateTime + OverAfterLastTeam + (NowUtc - DateTime.UtcNow))
            return Phase.Completed;
        return Phase.Running;
    }

    // Leaving the Monday relay's lobby or race (SceneLoader.LeaveSession). The last player out of a relay that has
    // started ends it (2026-11-30, Anders: when everyone has left, the competition and the lobby are over): the main
    // menu card then says Completed instead of Running now. Photon closes the empty lobby by itself.
    public static void NoteLeaving(NetworkRunner runner)
    {
        Event e = SessionEvent(runner);
        if (!e.IsValid || runner == null || !runner.IsRunning) return;
        Recall(e.Key, out _, out _, out int state, out _);
        bool started = state >= StateStarted || NowUtc >= e.startUtc;
        if (!started) return;
        int players = 0;
        foreach (PlayerRef _ in runner.ActivePlayers) players++;
        if (players > 1) return;
        Debug.Log("Monday relay: the last player left " + e.SessionName + ", the relay is over");
        MarkDone(e);
    }

    // MarkDone for code that runs every frame: only writes when it is not marked yet
    public static void MarkDoneOnce(Event e)
    {
        if (e.IsValid && PlayerPrefs.GetString(DoneKey, "") != e.Key) MarkDone(e);
    }

    // This game has seen the results of this week's relay
    public static void MarkDone(Event e)
    {
        if (!e.IsValid) return;
        PlayerPrefs.SetString(DoneKey, e.Key);
        PlayerPrefs.Save();
    }

    // ---- The world ranking (2026-11-29, Anders: "add this to the world ranking as an event") ----

    // The Monday Relay's id in the cloud script "Contests" (Docs/cloud-code/Contests.js): "m2026-11-30_relay-forest"
    public static string ContestId(Event e, bool sprint) => "m" + e.Key + "_relay-" + (sprint ? "sprint" : "forest");

    // My team has run the last leg: its total time to the cloud, for the ranking lists "relay", "relay-forest" and
    // "relay-sprint". Not on the test clock (the date would be a Monday still to come, and tests would fill the ranking).
    public static async void SubmitResult(CourseData course, int seconds)
    {
        Event e = ActiveEvent;
        if (!e.IsValid || course == null || seconds <= 0) return;
        if (TestClock)
        {
            Debug.Log("Monday relay: test clock, the result (" + seconds + " s) is not sent to the world ranking.");
            return;
        }
        NetworkPlayer local = NetworkPlayer.Local;
        string name = local != null && local.Object != null && local.Object.IsValid ? local.nickName.ToString() : "";
        if (string.IsNullOrWhiteSpace(name)) name = "Player";
        try { await ContestCloud.RelaySubmitAsync(ContestId(e, course.IsSprint()), name, seconds); }
        catch (Exception ex) { Debug.LogWarning("Monday relay: could not send the result to the world ranking: " + ex.Message); }
    }

    static string cloudKey;
    static int cloudFinished;
    static long cloudLastAt;
    static bool asking;
    static float nextAsk;

    // Asks the cloud how many teams have finished this week's relay (forest and sprint), at most once a minute
    public static async void RefreshStatus(Event e)
    {
        if (asking || !e.IsValid || Time.unscaledTime < nextAsk || TestClock) return;
        asking = true;
        nextAsk = Time.unscaledTime + 60f;
        try
        {
            int finished = 0;
            long lastAt = 0;
            foreach (bool sprint in new[] { false, true })
            {
                (int f, long at) = await ContestCloud.RelayStatusAsync(ContestId(e, sprint));
                finished += f;
                lastAt = Math.Max(lastAt, at);
            }
            cloudKey = e.Key;
            cloudFinished = finished;
            cloudLastAt = lastAt;
        }
        catch (Exception ex) { Debug.Log("Monday relay: no status from the cloud (" + ex.Message + ")"); }
        finally { asking = false; }
    }

    // ---- Helpers ----

    // FNV-1a: the same number on every computer (string.GetHashCode is not)
    public static uint Hash(string text)
    {
        uint hash = 2166136261;
        foreach (char c in text)
        {
            hash ^= c;
            hash *= 16777619;
        }
        return hash & 0x7FFFFFFF;
    }

    // "4 d 3 h", "2 h 15 min", "4:12"
    public static string Countdown(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        if (left.TotalDays >= 1) return (int)left.TotalDays + " d " + left.Hours + " h";
        if (left.TotalHours >= 1) return (int)left.TotalHours + " h " + left.Minutes + " min";
        return (int)left.TotalMinutes + ":" + left.Seconds.ToString("00");
    }

    public static string SecondsText(float seconds)
    {
        int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
        return (s / 60) + ":" + (s % 60).ToString("00");
    }
}
