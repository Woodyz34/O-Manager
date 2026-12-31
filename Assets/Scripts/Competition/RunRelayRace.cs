using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// The relay in 3D while it is run (RunRelay, 2026-12-30). It lives through the whole race on every computer, and gives the 3D
// world (RunSession) a new leg each time: one's own team's leg, run by oneself or seen through the teammate's eyes. When one's own
// team is done one sees a team that is still out.
//   - The host deals the teams and the legs in them, by what has been picked in the lobby (NetworkPlayer.guessTeams: PlayerId, legs and team).
//   - Every player tells the leg it runs (runRelayLeg) and the legs it has run (runRelayDone, relayLegTimes, relaySplits). Everybody keeps
//     what they have seen, so a leg stays in the results when its runner has left the game.
//   - A runner who leaves: somebody else in the team takes the leg, from its start.
//   - The next runner starts Changeover seconds after the teammate came in, so that the teams come out on the next leg as far apart as they
//     came in. A computer that needs longer starts later; its clock starts then, so it loses nothing.
public class RunRelayRace : MonoBehaviour
{
    public static RunRelayRace Active { get; private set; }

    public const float Changeover = 20f;
    const float SampleEvery = 0.25f;
    const float AtFinish = 5f, AsWatcher = 3f;      // seconds at the finish before the change to the next leg

    public class Leg
    {
        public int time;            // seconds on the runner's own race clock
        public bool missed;         // a control
        public int runner;          // PlayerId
        public int[] clocks;        // at the start (0), every control and the finish; null: not known
        public RelayTrack track;
    }

    public class Team
    {
        public int number;
        public readonly List<int> order = new List<int>();      // PlayerIds, in the order of their first legs
        public int[] runs;          // the PlayerId of each leg's runner
        public Leg[] legs;
        public float changedAt;     // when the last leg was over, on this computer's clock
        public string Name => GuessPlaceGame.TeamName(number);
        public Color Colour => GuessPlaceGame.TeamColour(number);
        // The leg being run now (0 ...), as many as there are when the team is done
        public int Now
        {
            get
            {
                int at = 0;
                while (at < legs.Length && legs[at] != null) at++;
                return at;
            }
        }
        public bool Done => Now >= legs.Length;
        public bool Missed => Array.Exists(legs, l => l != null && l.missed);
        public int Total
        {
            get
            {
                int sum = 0;
                foreach (Leg l in legs) if (l != null) sum += l.time;
                return sum;
            }
        }
    }

    // Somebody out on a leg, as this computer follows them for the clocks and the replay
    class Out
    {
        public NetworkPlayer player;
        public int leg;
        public float clock, next;       // the race clock (seconds as in real life)
        public RelayTrack track;
        public Vector2 last;
        public float lastAt;
    }

    public readonly List<Team> teams = new List<Team>();
    List<CourseData> courses;
    List<MapDefinition> maps;
    readonly Dictionary<int, string> names = new Dictionary<int, string>();
    readonly Dictionary<int, Out> outs = new Dictionary<int, Out>();
    readonly Dictionary<int, float> missingSince = new Dictionary<int, float>();
    readonly HashSet<int> left = new HashSet<int>();
    int me;

    RunSession session;
    int sessionTeam = -1, sessionLeg = -1;
    bool sessionRuns, changing;
    float wantedSince = -1f, allDoneSince = -1f;
    int sceneLeg;               // the leg whose map and course the 2D scene shows
    WorldLoading cover;

    public int LegCount => courses != null ? courses.Count : 0;
    public CourseData CourseOf(int leg) => courses[leg];

    public static void Begin()
    {
        if (Active == null) new GameObject("Relay in 3D").AddComponent<RunRelayRace>();
    }

    void Awake() => Active = this;

    void OnDestroy()
    {
        if (Active == this) Active = null;
        if (cover != null) cover.Close();
        foreach (List<Transform> points in legPoints.Values) foreach (Transform p in points) if (p != null) Destroy(p.gameObject);
    }

    void Start()
    {
        if (IndividualRace.Active != null) IndividualRace.Active.ManualStats = true;
        me = Id(NetworkPlayer.Local);
        cover = WorldLoading.Show(transform, RunRelay.Title, "Making the teams");
        courses = RunRelay.Race;
        // (Start game waits until everyone has them)
        if (courses == null || courses.Count == 0 || CourseLoader.Loaded == null || courses[0].id != CourseLoader.Loaded.id)
        {
            Debug.LogError("RunRelayRace: this computer does not have the relay's courses");
            UIToast.Show("The relay's courses are not on this computer. Press Esc to leave the race.", 12f);
            courses = null;
            return;
        }
        maps = courses.ConvertAll(c => c.mapId == CourseLoader.LoadedMap.id ? CourseLoader.LoadedMap : MapDefinition.FindExact(c.mapId));
    }

    static bool Told(NetworkPlayer p) => p != null && p.Object != null && p.Object.IsValid;
    static int Id(NetworkPlayer p) => Told(p) ? p.Object.StateAuthority.PlayerId : 0;

    static NetworkPlayer PlayerOf(int id)
    {
        foreach (NetworkPlayer p in NetworkPlayer.All()) if (Told(p) && Id(p) == id) return p;
        return null;
    }

    public string NameOf(int id) => names.TryGetValue(id, out string name) ? name : "Player " + id;
    public Team TeamOf(int id) => teams.Find(t => t.order.Contains(id));
    public Team Mine => TeamOf(me);
    public Team Shown => sessionTeam >= 0 && sessionTeam < teams.Count ? teams[sessionTeam] : null;

    // ---- The teams ----

    // Every player with its team and legs, as they go into guessTeams. teams: the team each has picked, 0 none; legs: the legs each has picked
    public static List<int> Deal(List<int> players, List<int> teams, List<int> picks, int wanted, int legs, System.Random random)
    {
        int many = RunRelay.TeamsFor(wanted, players.Count, legs);
        int[] made = GuessPlaceGame.Deal(teams.ToArray(), many, random);
        var dealt = new List<int>();
        for (int t = 1; t <= many; t++)
        {
            var ids = new List<int>();
            var own = new List<int>();
            for (int i = 0; i < players.Count; i++)
            {
                if (made[i] != t) continue;
                ids.Add(players[i]);
                own.Add(teams[i] == t ? picks[i] : 0);
            }
            int[] runs = RunRelay.DealLegs(ids, own, legs, random);
            foreach (int id in ids)
            {
                int mask = 0;
                for (int l = 0; l < legs; l++) if (runs[l] == id) mask |= 1 << l;
                dealt.Add(id << 17 | mask << 7 | t);
            }
        }
        return dealt;
    }

    // The teams from there, the same on every computer
    public static List<Team> TeamsOf(List<int> dealt, int legs)
    {
        var teams = new List<Team>();
        foreach (int one in dealt)
        {
            int number = one & 127;
            Team team = teams.Find(t => t.number == number);
            if (team == null) teams.Add(team = new Team { number = number, legs = new Leg[legs], runs = new int[legs] });
            team.order.Add(one >> 17);
            for (int l = 0; l < legs; l++) if ((one >> 7 + l & 1) != 0) team.runs[l] = one >> 17;
        }
        foreach (Team team in teams)
        {
            int Turn(int id)
            {
                int l = Array.IndexOf(team.runs, id);
                return l < 0 ? legs : l;
            }
            team.order.Sort((a, b) => Turn(a) != Turn(b) ? Turn(a).CompareTo(Turn(b)) : a.CompareTo(b));
        }
        teams.Sort((a, b) => a.number.CompareTo(b.number));
        return teams;
    }

    // Who runs a leg (0 ...): the one whose leg it is, and when that one has left, somebody else in the team. 0: nobody is left
    public static int RunnerOf(Team team, Predicate<int> here, int leg)
    {
        int turn = leg < team.runs.Length ? team.runs[leg] : 0;
        if (turn != 0 && here(turn)) return turn;
        List<int> others = team.order.FindAll(here);
        return others.Count == 0 ? 0 : others[leg % others.Count];
    }

    public int RunnerOf(Team team, int leg) => RunnerOf(team, Here, leg);

    bool Here(int id) => id == me || !left.Contains(id);

    // Gone for a few seconds: gone for good, so that a leg does not change hands back and forth
    void SeeWhoLeft()
    {
        foreach (int id in names.Keys)
        {
            if (id == me || left.Contains(id)) continue;
            NetworkPlayer p = PlayerOf(id);
            if (p != null && !LinkWatch.Lost(p) && !p.spectator)
            {
                missingSince.Remove(id);
                continue;
            }
            if (!missingSince.TryGetValue(id, out float since)) missingSince[id] = Time.unscaledTime;
            else if (Time.unscaledTime - since > 3f) left.Add(id);
        }
    }

    float dealtSince = -1f;

    bool MakeTeams()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (CompetitionFlow.LocalIsHost() && Told(local) && local.Object.HasStateAuthority && !Dealt(out _))
        {
            GuessPlaceGame.Setup s = GuessPlaceGame.Now;
            var players = new List<NetworkPlayer>();
            foreach (NetworkPlayer p in NetworkPlayer.All()) if (NetworkPlayer.Races(p)) players.Add(p);
            players.Sort((a, b) => Id(a).CompareTo(Id(b)));
            List<int> dealt = Deal(players.ConvertAll(Id), players.ConvertAll(p => s.pickTeams ? p.guessTeamPick : 0), players.ConvertAll(p => s.pickTeams ? p.runRelayPick : 0), s.teams, courses.Count, new System.Random());
            for (int i = 0; i < dealt.Count && i < local.guessTeams.Length; i++) local.guessTeams.Set(i, dealt[i]);
        }
        if (!Dealt(out NetworkPlayer by)) return false;
        // All of the list has to be here, with everybody who races (a moment's wait at most: somebody may have left)
        int listed = 0, racing = 0;
        while (listed < by.guessTeams.Length && by.guessTeams[listed] != 0) listed++;
        foreach (NetworkPlayer p in NetworkPlayer.All()) if (NetworkPlayer.Races(p)) racing++;
        if (dealtSince < 0f) dealtSince = Time.unscaledTime;
        if (listed < racing && Time.unscaledTime - dealtSince < 5f) return false;
        var all = new List<int>();
        for (int i = 0; i < listed; i++)
        {
            int id = by.guessTeams[i] >> 17;
            all.Add(by.guessTeams[i]);
            NetworkPlayer p = PlayerOf(id);
            names[id] = p != null ? BearMode.Name(p) : "Player " + id;
        }
        teams.AddRange(TeamsOf(all, courses.Count));
        foreach (Team t in teams) Debug.Log("RunRelayRace: " + t.Name + ": " + string.Join(", ", t.order.ConvertAll(NameOf)));
        return true;
    }

    static bool Dealt(out NetworkPlayer by)
    {
        by = null;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (!Told(p) || p.guessTeams[0] == 0) continue;
            by = p;
            return true;
        }
        return false;
    }

    // ---- Every frame ----

    void Update()
    {
        if (courses == null) return;
        if (teams.Count == 0 && !MakeTeams()) return;
        if (CompetitionFlow.ResultsShown)
        {
            // The host showed the results: the 3D world closes, and the 2D map they are drawn on shows again
            Collect();
            if (session != null) Destroy(session.gameObject);
            session = null;
            if (cover != null) cover.Close();
            cover = null;
            return;
        }
        SeeWhoLeft();
        Follow(Time.deltaTime);
        Collect();
        TellOwnResult();
        if (changing) return;
        // This computer could not build the leg: the relay goes on without it, disqualified
        if (session != null && sessionRuns && session.Broken && !HasRun(NetworkPlayer.Local, sessionLeg))
            OwnLegDone(sessionLeg, 1, true, null, new RelayTrack { isLocal = true, runnerClock = true });

        if (teams.TrueForAll(t => t.Done || RunnerOf(t, t.Now) == 0))
        {
            if (allDoneSince < 0f) allDoneSince = Time.unscaledTime;
            CompetitionFlow.MarkEveryoneDone();
            if (Time.unscaledTime - allDoneSince > AtFinish + 1f && IndividualRace.Active != null) IndividualRace.Active.AllowResults();
            return;
        }
        // The leg to be on now, and by whom
        int want = WantedTeam();
        if (want < 0) return;
        int leg = teams[want].Now;
        bool runs = teams[want].order.Contains(me) && RunnerOf(teams[want], leg) == me;
        if (session != null && want == sessionTeam && leg == sessionLeg && runs == sessionRuns)
        {
            wantedSince = -1f;
            return;
        }
        if (wantedSince < 0f) wantedSince = Time.unscaledTime;
        // A moment at the finish first, to see the teammate (or oneself) come in
        bool over = session != null && sessionLeg < teams[sessionTeam].Now;
        if (over && !(picked != null && picked != Shown && want == teams.IndexOf(picked)) && Time.unscaledTime - wantedSince < (sessionRuns ? AtFinish : AsWatcher)) return;
        // Another team on the same leg: its runner is in this forest already
        if (session != null && !sessionRuns && !runs && leg == sessionLeg && !session.Broken)
        {
            sessionTeam = want;
            wantedSince = -1f;
            session.TeamChanged();
            return;
        }
        StartCoroutine(ChangeTo(want, leg, runs));
    }

    // One's own team while it is out. Then the one picked in the list, the one looked at now, or the one furthest on, of those still out.
    // -1: none is out
    public static int Wanted(List<Team> teams, Team mine, Team picked, Team shown, Predicate<Team> runs)
    {
        if (mine != null && runs(mine)) return teams.IndexOf(mine);
        if (picked != null && runs(picked)) return teams.IndexOf(picked);
        if (shown != null && runs(shown)) return teams.IndexOf(shown);
        Team best = null;
        foreach (Team t in teams) if (runs(t) && (best == null || t.Now > best.Now)) best = t;
        return best != null ? teams.IndexOf(best) : -1;
    }

    public bool Runs(Team t) => t != null && !t.Done && RunnerOf(t, t.Now) != 0;

    int WantedTeam() => Wanted(teams, Mine, picked, Shown, Runs);

    // When one's own team is in, one can look at any of the others, also on the GPS map: there is nobody left to help
    // (2026-12-31, Anders)
    Team picked;
    public bool Free => Mine != null && Mine.Done;
    public bool MayPick(Team team) => Free && Runs(team);
    public int watchView;       // 3D, split or GPS (RunSession.GpsView): kept from leg to leg

    public void Pick(Team team)
    {
        if (!changing && MayPick(team)) picked = team;
    }

    IEnumerator ChangeTo(int team, int leg, bool runs)
    {
        changing = true;
        wantedSince = -1f;
        if (cover == null) cover = WorldLoading.Show(transform, "Leg " + (leg + 1) + " of " + LegCount, Turn(teams[team], leg, runs));
        NetworkPlayer local = NetworkPlayer.Local;
        if (session != null) session.enabled = false;       // (or it would tell the old leg's once more in this very frame)
        // (nobody is to see this runner stand ready on the new leg before it is)
        if (Told(local) && local.Object.HasStateAuthority)
        {
            local.run3dFlags = 0;
            local.run3dPunched = 0;
            local.run3dWatch = 0;
            local.runRelayLeg = runs ? leg + 1 : 0;
        }
        if (session != null)
        {
            Destroy(session.gameObject);
            session = null;
            // The old forest has to go before the new one is built: two of them may not fit in the memory
            yield return null;
            yield return null;
            Resources.UnloadUnusedAssets();
        }
        ShowScene(leg);
        sessionTeam = team;
        sessionLeg = leg;
        sessionRuns = runs;
        session = RunSession.OpenLeg(this, leg, runs);
        yield return null;
        yield return null;
        if (cover != null) cover.Close();
        cover = null;
        changing = false;
    }

    // "Now it is your turn", "Now Anna runs"
    string Turn(Team team, int leg, bool runs) => (maps[leg] != null ? maps[leg].displayName + "  ·  " : "") + (runs ? "Your turn to run" : NameOf(RunnerOf(team, leg)) + " runs for the " + team.Name);

    // ---- For the 3D world (RunSession) ----

    public bool MayWatch(NetworkPlayer p) => Shown != null && Shown.order.Contains(Id(p));

    // This player is out on the leg the 3D world shows
    public bool OnLeg(NetworkPlayer p, int leg) => Told(p) && p.runRelayLeg == leg + 1;

    public static bool HasRun(NetworkPlayer p, int leg) => Told(p) && (p.runRelayDone >> leg & 1) != 0;

    // Everybody builds the first leg's forest before anyone starts. Later: seconds until the runner here may start
    public float StartsIn => Shown == null ? 0f : Shown.changedAt + Changeover - Time.unscaledTime;

    public Color ColourOf(NetworkPlayer p)
    {
        Team team = TeamOf(Id(p));
        return team != null ? team.Colour : CourseUI.InkMuted;
    }

    // The clock of the one who runs for a team now, or 0 before the start
    public float ClockOf(Team team) => team == null || team.Done || !outs.TryGetValue(RunnerOf(team, team.Now), out Out o) || o.leg != team.Now ? 0f : o.clock;

    public string RunnerName(Team team) => team == null || team.Done ? "" : NameOf(RunnerOf(team, team.Now));

    // What the runner reads at the finish: who is next
    public string NextText()
    {
        Team team = Shown;
        if (team == null) return "";
        int next = sessionLeg + 1;
        if (next >= LegCount) return "That was the last leg";
        int who = RunnerOf(team, next);
        return who == me ? "You run the next leg too" : who == 0 ? "" : NameOf(who) + " runs leg " + (next + 1) + " now";
    }

    // The runner has come in: the leg is told to everybody
    public void OwnLegDone(int leg, int seconds, bool missed, int[] clocks, RelayTrack track)
    {
        NetworkPlayer np = NetworkPlayer.Local;
        if (!Told(np) || !np.Object.HasStateAuthority) return;
        for (int i = 0; clocks != null && i < clocks.Length && i < np.relaySplits.Length; i++) np.relaySplits.Set(i, clocks[i]);
        np.relaySplitLeg = leg;
        np.relaySplitCount = clocks != null ? Mathf.Min(clocks.Length, np.relaySplits.Length) : 0;
        np.relayLegTimes.Set(leg, seconds);
        np.runRelayDone |= 1 << leg | (missed ? 1 << leg + 10 : 0);
        Team team = Mine;
        if (team == null || team.legs[leg] != null) return;
        track.color = team.Colour;
        track.label = NameOf(me);
        track.plainDot = true;
        team.legs[leg] = new Leg { time = seconds, missed = missed, runner = me, clocks = clocks, track = track };
        team.changedAt = Time.unscaledTime;
        outs.Remove(me);
    }

    // ---- Following everybody ----

    // The clocks and the ways of those who are out. Their positions come over the net a few times a second (NetPace)
    void Follow(float dt)
    {
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (!Told(p)) continue;
            int id = Id(p), leg = p.runRelayLeg - 1;
            bool runs = leg >= 0 && leg < LegCount && (p.run3dFlags & RunSession.FlagOut) != 0 && !HasRun(p, leg);
            outs.TryGetValue(id, out Out o);
            if (!runs) continue;
            if (o == null || o.leg != leg || o.player != p)
                outs[id] = o = new Out { player = p, leg = leg, last = p.run3dAt, track = new RelayTrack { label = NameOf(id), isLocal = id == me, color = ColourOf(p), plainDot = true, runnerClock = true } };
            else o.clock += dt * RunSettings.GameSpeed;
            // One's own clock is known
            if (id == me && session != null && session.OwnClock > 0f) o.clock = session.OwnClock;
            if (o.clock < o.next) continue;
            o.next = o.clock + SampleEvery * RunSettings.GameSpeed;
            Vector2 at = p.run3dAt;
            // A place not told again is not a stop: the line goes on to the next one told. Standing still for a while is
            if (o.track.times.Count > 0 && at == o.last && o.clock - o.lastAt < 2f * RunSettings.GameSpeed) continue;
            o.last = at;
            Add(o, at, o.clock);
        }
    }

    void Add(Out o, Vector2 at, float clock)
    {
        if (maps[o.leg] == null) return;
        o.lastAt = clock;
        o.track.times.Add(clock / PackRunning.GameSecondsPerSecond);
        o.track.positions.Add(maps[o.leg].ToWorld(new CoursePoint(at.x, at.y)));
    }

    // The legs that have been run since the last look
    void Collect()
    {
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (!Told(p) || p.runRelayDone == 0) continue;
            int id = Id(p);
            Team team = TeamOf(id);
            if (team == null) continue;
            for (int leg = 0; leg < LegCount; leg++)
            {
                if (!HasRun(p, leg) || team.legs[leg] != null || p.relayLegTimes[leg] <= 0) continue;
                var done = new Leg { time = p.relayLegTimes[leg], missed = (p.runRelayDone >> leg + 10 & 1) != 0, runner = id };
                if (p.relaySplitLeg == leg && p.relaySplitCount > 1)
                {
                    done.clocks = new int[p.relaySplitCount];
                    for (int i = 0; i < done.clocks.Length; i++) done.clocks[i] = p.relaySplits[i];
                }
                if (outs.TryGetValue(id, out Out o) && o.leg == leg)
                {
                    // Where it came in, at its own time
                    while (o.track.times.Count > 0 && o.track.times[o.track.times.Count - 1] * PackRunning.GameSecondsPerSecond > done.time)
                    {
                        o.track.times.RemoveAt(o.track.times.Count - 1);
                        o.track.positions.RemoveAt(o.track.positions.Count - 1);
                    }
                    Add(o, p.run3dAt, done.time);
                    done.track = o.track;
                    outs.Remove(id);
                }
                team.legs[leg] = done;
                team.changedAt = Time.unscaledTime;
                Debug.Log("RunRelayRace: " + team.Name + ", leg " + (leg + 1) + ": " + NameOf(id) + " " + RelayStats.Time(done.time) + (done.missed ? " (missed a control)" : ""));
            }
        }
    }

    // One's own team is done: its time is one's own in the results
    void TellOwnResult()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        Team team = Mine;
        if (team == null || !team.Done || !Told(local) || !local.Object.HasStateAuthority || local.raceFinished) return;
        int total = Mathf.Max(1, team.Total);
        local.raceDisqualified = team.Missed;
        local.hourCount = total / 3600;
        local.minuterCount = total / 60 % 60;
        local.secoundCount = total % 60;
        local.raceFinished = true;
    }

    // ---- The standing ----

    // The teams as they lie: those done first by their time, then by legs run and controls taken; a missed control last
    public List<Team> Standing()
    {
        var all = new List<Team>(teams);
        all.Sort((a, b) =>
        {
            bool aOut = a.Missed, bOut = b.Missed;
            if (aOut != bOut) return aOut ? 1 : -1;
            if (a.Now != b.Now) return b.Now.CompareTo(a.Now);
            if (!a.Done)
            {
                int byControl = Punched(b).CompareTo(Punched(a));
                if (byControl != 0) return byControl;
            }
            int byTime = a.Total.CompareTo(b.Total);
            return byTime != 0 ? byTime : a.number.CompareTo(b.number);
        });
        return all;
    }

    // Among the teams that are done with every control: the same time, the same place
    public int PlaceOf(Team team) => 1 + teams.FindAll(t => t != team && t.Done && !t.Missed && t.Total < team.Total).Count;

    // Controls the team's runner has taken on the leg it runs now
    public int Punched(Team team)
    {
        if (team.Done) return 0;
        NetworkPlayer p = PlayerOf(RunnerOf(team, team.Now));
        return OnLeg(p, team.Now) ? p.run3dPunched : 0;
    }

    // ---- The results: each leg with its own course, map and runners ----

    readonly Dictionary<int, List<Transform>> legPoints = new Dictionary<int, List<Transform>>();

    List<Transform> PointsOf(int leg)
    {
        if (legPoints.TryGetValue(leg, out List<Transform> points)) return points;
        legPoints[leg] = points = new List<Transform>();
        if (maps[leg] == null) return points;
        foreach (CoursePoint c in courses[leg].AllPoints())
        {
            Transform point = new GameObject("Leg " + (leg + 1) + " point " + points.Count).transform;
            point.position = maps[leg].ToWorld(c);
            points.Add(point);
        }
        return points;
    }

    public List<RelayTeamResult> ResultsOf(int leg)
    {
        int points = courses[leg].controls.Count + 2;
        var results = new List<RelayTeamResult>();
        foreach (Team team in teams)
        {
            Leg l = team.legs[leg];
            if (l == null) continue;
            bool splits = !l.missed && l.clocks != null && l.clocks.Length >= points;
            var result = new RelayTeamResult
            {
                player = PlayerOf(l.runner), team = NameOf(l.runner), runner = team.Name, isLocal = l.runner == me, disqualified = l.missed,
                legTime = l.time, total = l.time, hasSplits = splits, clocks = new int[points], variants = new int[points]
            };
            for (int i = 0; i < points; i++)
            {
                result.variants[i] = -1;
                if (splits) result.clocks[i] = l.clocks[i];
            }
            results.Add(result);
        }
        RelayStats.Compute(results, 0, points);
        return results;
    }

    public List<IRaceStats> Parts()
    {
        var parts = new List<IRaceStats>();
        for (int leg = 0; leg < LegCount; leg++)
        {
            int l = leg;
            if (!teams.Exists(t => t.legs[l] != null)) continue;
            parts.Add(new KeptLeg
            {
                Course = courses[l], RunLeg = l, LegCount = LegCount, RunRoute = courses[l].Route(0, null), Points = PointsOf(l),
                Tracks = teams.FindAll(t => t.legs[l]?.track != null).ConvertAll(t => t.legs[l].track),
                results = ResultsOf(l),
                about = "Leg " + (l + 1) + " of " + LegCount + "  ·  " + (maps[l] != null ? maps[l].displayName + "  ·  " : "") + courses[l].name + ", " + courses[l].LengthText()
            });
        }
        return parts;
    }

    // The leg's map and course in the 2D scene: what the map in the hand films, and what the replay is drawn on
    public void ShowScene(int leg, bool grid = false)
    {
        if (maps[leg] == null) return;
        if (sceneLeg != leg)
        {
            // (the points of the course: before the course is drawn, which goes by the map)
            if (!CourseLoader.ShowRaceCourse(courses[leg], maps[leg])) CourseLoader.MoveTo(courses[leg], maps[leg]);
            sceneLeg = leg;
        }
        // The ground the computer's route is found on, only when it is asked for: it takes a second or two to read
        if (!grid || gridLeg == leg) return;
        PathfindingManager manager = FindFirstObjectByType<PathfindingManager>();
        if (manager == null) return;
        manager.MoveTo(maps[leg], PointsOf(leg));
        gridLeg = leg;
    }

    int gridLeg;        // the scene was loaded with the first leg's
}
