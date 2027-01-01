using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// The rounds of "Where did you start?" (GuessPlaceGame) in the 3D world of "Run it yourself".
//
// Online the host leads: its NetworkPlayer says which round it is, on which map, where it starts and how far it has come
// (guessStage ...). Everybody follows what is furthest on among all players, so if the host leaves, the next one goes on
// from there. Every player works out its own points and tells them with its pin; what each loses is worked out by all in the
// same way from those (Settle), when the host has said that the round is over.
//
// A round: Load (the map is read, the host finds a place, everyone builds the world there and says Ready) - Play - Result (until the
// host presses Next round) - Load ... - End.
public partial class RunSession
{
    // What the host says
    struct GuessLead
    {
        public int stage, map, spotRound, spotE, spotN;
        public int started, keep;           // elimination: how many there were to begin with, and how many stay after this round (1: the final)
        public float yaw;
        public int Round => stage >> 3;
        public GuessPlaceGame.Stage Stage => (GuessPlaceGame.Stage)(stage & 7);
        public CoursePoint Spot => new CoursePoint(spotE / 100.0, spotN / 100.0);
        public bool After(GuessLead other) => stage != other.stage ? stage > other.stage : spotRound > other.spotRound;
    }

    // One player's round, worked out from what they told
    class GuessRow
    {
        public int id;                      // the player's number
        public string name;
        public Color color;
        public bool me, pin, closest, wasOut, left;
        public CoursePoint at;
        public float metres;
        public int points, total, lifeBefore, life, times, timesAfter;   // times: the player's own multiplier this round
        public int Lost => lifeBefore - life;
        public int behind, damage;          // points behind the best; that times the multiplier (Lost is never more than was left)
        public bool ahead;                  // was in the next round already when this one was worked out here
        public int lifeAhead, timesAhead;
        public int outRound;                // the round the player went out in, 0 while in
        public int team;                    // 1 ...; 0: no teams
        public bool late;                   // never got into the round
        // Elimination: how far off the player was when it went out; the guesses made this round (times: those it had for it)
        public float outBy;
        public int used;
        public bool bluffed, inFinal;
        // A whole team (GuessRound.sides): its players, and the one whose pin counts, the closest to the start
        public List<GuessRow> members;
        public GuessRow best;
        public int Heads => members != null ? members.Count : 1;
        public string Called => me && members == null ? "You" : name;
    }

    class GuessRound
    {
        public int number;
        public MapDefinition map;
        public CoursePoint start;
        public float yaw;                   // the way one looked at the start
        public List<GuessRow> rows;         // every player
        public List<GuessRow> sides;        // those who play against each other: the teams, or without teams the same as rows
    }

    bool guessing;                          // this session plays "Where did you start?"
    GuessPlaceGame.Setup guessSetup;
    bool guessLives;                        // lives, not five rounds
    bool guessTeams;                        // in teams
    GuessLead lead;
    readonly List<GuessRound> guessRounds = new List<GuessRound>();
    int guessRound;                         // the round this computer is in
    bool guessBuilt;                        // its world is built round the start
    bool guessPlaying, guessDone, guessShown, guessEnded;
    float guessLeft;                        // seconds left (max: no limit)
    float guessOver;                        // the host: seconds since the time ran out
    float guessResultSince, guessBuiltSince;
    bool guessHurried;                      // someone has guessed: 15 seconds
    CoursePoint guessPin;
    bool guessHasPin;
    int myLife, myTimes, myTotal, myOut;
    MapDefinition guessWorldMap;            // the map the world is built from
    TvWorldData.Data guessData;
    RunAmbience guessAmbience;
    GuessSpots guessSpots;
    float guessZoom = 1f, guessZoomWanted = 1f;
    float guessBeep;
    const float GuessFov = 62f, GuessMostZoom = 5f;

    bool GuessMoves => guessSetup.level == GuessPlaceGame.Level.Easy || guessSetup.level == GuessPlaceGame.Level.Normal;
    bool GuessLooks => guessSetup.level != GuessPlaceGame.Level.Extreme;
    bool GuessIn => !watchOnly && myOut == 0;    // plays this round (not watching, not knocked out)

    static bool Told(NetworkPlayer p) => p != null && p.Object != null && p.Object.IsValid;

    void GuessStart()
    {
        guessing = true;
        guessSetup = GuessPlaceGame.Now;
        guessLives = !guessSetup.fiveRounds && Online && GuessPlaceGame.Several;
        guessTeams = guessSetup.teams > 0 && Online && GuessPlaceGame.Several;
        guessKnock = guessSetup.knock && Online && GuessPlaceGame.Several;
        if (guessKnock) guessSetup.time = guessSetup.KnockTime;
        if (guessKnock) guessLives = guessTeams = false;
        myLife = guessKnock ? 1 : GuessPlaceGame.Lives;
        myTimes = 1;
        course = CourseLoader.Loaded;
        mapDef = CourseLoader.LoadedMap;
        HideTwoD();
        GuessBuildUI();
        ShowGuessLoading("Getting ready");
        EscMenu.Prepare();
        // (one who joined while the game is on has no course: the map comes with what the host says)
        if (mapDef == null && !watchOnly) Fail("The map could not be found.");
    }

    void GuessStop()
    {
        if (!guessing) return;
        guessing = false;
        if (guessCanvas != null) Destroy(guessCanvas.gameObject);
    }

    // ---- What the host says, and the host itself ----

    // The furthest on of what all players say
    void ReadLead()
    {
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (!Told(p) || p.Object.HasStateAuthority && lead.stage > 0) continue;
            var said = new GuessLead { stage = p.guessStage, map = p.guessMap, spotRound = p.guessSpotRound, spotE = p.guessSpotE, spotN = p.guessSpotN, yaw = p.guessSpotYaw, started = p.guessStarted, keep = p.guessKeep };
            if (said.After(lead)) lead = said;
        }
    }

    void SayLead()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (!Told(local) || !local.Object.HasStateAuthority) return;
        // (the place first: with the stage it all arrives together anyway)
        if (local.guessMap != lead.map) local.guessMap = lead.map;
        if (local.guessSpotE != lead.spotE) local.guessSpotE = lead.spotE;
        if (local.guessSpotN != lead.spotN) local.guessSpotN = lead.spotN;
        if (local.guessSpotYaw != lead.yaw) local.guessSpotYaw = lead.yaw;
        if (local.guessSpotRound != lead.spotRound) local.guessSpotRound = lead.spotRound;
        if (local.guessStarted != lead.started) local.guessStarted = lead.started;
        if (local.guessKeep != lead.keep) local.guessKeep = lead.keep;
        if (local.guessStage != lead.stage) local.guessStage = lead.stage;
    }

    void SetStage(int round, GuessPlaceGame.Stage stage) => lead.stage = round * 8 + (int)stage;

    void HostRound(int round)
    {
        MapDefinition map = null;
        List<string> contest = ContestRun.InRace ? ContestRun.GuessMaps : null;
        if (contest != null && contest.Count > 0) map = MapDefinition.FindExact(contest[(round - 1) % contest.Count]);
        else if (round > 1) map = GuessPlaceGame.NextMap(guessSetup, !Online, guessRounds.ConvertAll(r => r.map));
        if (map == null) map = mapDef;
        lead.map = GuessPlaceGame.MapKey(map);
        SetStage(round, GuessPlaceGame.Stage.Load);
    }

    // The host, every frame: on to the next stage when everyone is there
    void HostTick(float dt)
    {
        switch (lead.Stage)
        {
            case GuessPlaceGame.Stage.None:
                if (lead.Round == 0) HostRound(1);
                // (only elimination has anything between two rounds)
                else if (!guessKnock || KnockBought()) HostRound(lead.Round);
                break;
            case GuessPlaceGame.Stage.Load:
                if (guessTeams) DealTeams();
                if (!guessBuilt || lead.spotRound != lead.Round) break;
                CountMarks(GuessPlaceGame.Mark.Ready, out int ready, out int all);
                // A computer that never gets there does not hold up the others
                if (ready < all && Time.unscaledTime - guessBuiltSince <= 90f) break;
                if (guessKnock) KnockDecide();
                SetStage(lead.Round, GuessPlaceGame.Stage.Play);
                break;
            case GuessPlaceGame.Stage.Play:
                CountMarks(GuessPlaceGame.Mark.NoGuess, out int done, out int players);
                guessOver = (guessKnock ? knockRest : guessLeft) <= 0f && guessPlaying ? guessOver + dt : 0f;
                if (done >= players || guessOver > 3f || guessKnock && knockSettledFor > 1.5f) SetStage(lead.Round, GuessPlaceGame.Stage.Result);
                break;
        }
    }

    // The host's Next round button
    void HostNext()
    {
        if (!CompetitionFlow.LocalIsHost() || lead.Stage != GuessPlaceGame.Stage.Result || !guessShown || Time.unscaledTime < guessNextFrom) return;
        if (GuessIsLast) SetStage(lead.Round, GuessPlaceGame.Stage.End);
        else if (guessKnock && (KnockBuys || KnockTippers())) SetStage(lead.Round + 1, GuessPlaceGame.Stage.None);     // (guesses are bought and tips made first)
        else HostRound(lead.Round + 1);
    }

    // The round just shown was the last one
    bool GuessIsLast
    {
        get
        {
            if (guessRounds.Count == 0) return false;
            if (!GuessGoesOut) return guessRound >= GuessPlaceGame.Rounds;
            int left = 0;
            foreach (GuessRow r in guessRounds[guessRounds.Count - 1].sides) if (r.life > 0 && !Gone(r)) left++;
            return left <= 1;
        }
    }

    // The player has left the lobby since (a team: all of it)
    static bool Gone(GuessRow row)
    {
        if (row.members != null) return row.members.TrueForAll(Gone);
        foreach (NetworkPlayer p in Players()) if (p.Object.StateAuthority.PlayerId == row.id) return false;
        return true;
    }

    // ---- The players ----

    static GuessPlaceGame.Mark MarkOf(NetworkPlayer p, int round) => p.guessState >> 2 == round ? (GuessPlaceGame.Mark)(p.guessState & 3) : GuessPlaceGame.Mark.Loading;

    // Still in the game (with lives); a player who has not begun the round yet counts as in
    bool Alive(NetworkPlayer p) => !GuessGoesOut || p.guessState == 0 || p.guessLife > 0;

    // How many of those who play this round have come at least this far
    void CountMarks(GuessPlaceGame.Mark mark, out int there, out int all)
    {
        there = all = 0;
        foreach (NetworkPlayer p in Players())
        {
            if (!Alive(p) || LinkWatch.Lost(p)) continue;
            all++;
            if (MarkOf(p, lead.Round) >= mark) there++;
        }
    }

    void Say(GuessPlaceGame.Mark mark)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (watchOnly || !Told(local) || !local.Object.HasStateAuthority) return;
        local.guessState = guessRound * 4 + (int)mark;
    }

    // ---- The teams ----

    // The host, while a round loads: everyone without a team gets one. Those who have one (also from a host who has left) keep it
    void DealTeams()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (!Told(local) || !local.Object.HasStateAuthority) return;
        List<NetworkPlayer> players = Players();
        if (players.Count == 0 || players.TrueForAll(p => DealtTo(p) > 0)) return;
        int teams = GuessPlaceGame.TeamsFor(guessSetup.teams, players.Count);
        foreach (NetworkPlayer p in players) teams = Mathf.Max(teams, DealtTo(p));
        int[] known = players.ConvertAll(p => DealtTo(p) > 0 ? DealtTo(p) : guessSetup.pickTeams ? p.guessTeamPick : 0).ToArray();
        int[] made = GuessPlaceGame.Deal(known, teams, random3);
        for (int i = 0; i < players.Count && i < local.guessTeams.Length; i++)
            local.guessTeams.Set(i, players[i].Object.StateAuthority.PlayerId * 128 + made[i]);
    }

    // The team a player has, or has been given by a host
    static int DealtTo(NetworkPlayer player)
    {
        if (player.guessTeam > 0) return player.guessTeam;
        int id = player.Object.StateAuthority.PlayerId;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (!Told(p)) continue;
            for (int i = 0; i < p.guessTeams.Length && p.guessTeams[i] != 0; i++)
                if (p.guessTeams[i] >> 7 == id) return p.guessTeams[i] & 127;
        }
        return 0;
    }

    int MyTeam => Told(NetworkPlayer.Local) ? NetworkPlayer.Local.guessTeam : 0;

    void TakeTeam()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (watchOnly || !Told(local) || !local.Object.HasStateAuthority || local.guessTeam > 0) return;
        int team = DealtTo(local);
        if (team > 0) local.guessTeam = team;
    }

    // My team, without me
    List<NetworkPlayer> Mates()
    {
        int team = guessTeams && !watchOnly ? MyTeam : 0;
        return team == 0 ? new List<NetworkPlayer>() : Players().FindAll(p => p.guessTeam == team && !p.Object.HasStateAuthority);
    }

    // ---- Every frame ----

    void GuessTick()
    {
        float dt = Time.unscaledDeltaTime;
        if (Time.unscaledTime >= nextMenuCheck)
        {
            nextMenuCheck = Time.unscaledTime + 0.15f;
            menuOpen = MenuOpen();
        }
        bool host = CompetitionFlow.LocalIsHost();
        ReadLead();
        if (host) HostTick(dt);
        if (host) SayLead();
        if (guessTeams) TakeTeam();

        if (lead.Stage != GuessPlaceGame.Stage.None && lead.Round != guessRound && lead.Stage != GuessPlaceGame.Stage.End) BeginRound();
        if (phase == Phase.Failed) return;
        GuessPlaceGame.Stage stage = lead.Stage;
        if (stage == GuessPlaceGame.Stage.Load && guessBuilt) GuessWaiting();
        if (stage == GuessPlaceGame.Stage.Play && guessBuilt && !guessPlaying) BeginPlay();
        if (guessPlaying && stage == GuessPlaceGame.Stage.Play) PlayTick(dt);
        if ((stage >= GuessPlaceGame.Stage.Result && lead.Round == guessRound || KnockBuying && lead.Round == guessRound + 1) && !guessShown && !KnockEnds()) TryShowResult(dt);
        if (KnockBuying && guessShown) KnockShopTick();
        if (stage == GuessPlaceGame.Stage.End && !guessEnded && (guessShown || lead.Round != guessRound)) ShowGuessEnd();
        GuessShowTick(dt);
        if (guessShown) ResultTick();
        TellEyes();

        // The mouse turns the head only while one looks round in the world
        bool looking = guessPlaying && stage == GuessPlaceGame.Stage.Play && !guessMapOpen && GuessLooks && !menuOpen && !knockWatching && eyesPage == null;
        Cursor.lockState = looking ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !looking;
        if (player != null && guessPlaying && !guessShown && !knockWatching && eyesPage == null)
        {
            player.inputOff = menuOpen;
            player.controlsOn = GuessMoves && stage == GuessPlaceGame.Stage.Play && !GuessCounting;
            player.eyesHeld = !GuessLooks || GuessCounting;
            player.Tick(Time.deltaTime);
        }
    }

    // ---- Load ----

    async void BeginRound()
    {
        // The others went on before this computer had shown the round (it stood still, or the link did): worked out all the
        // same, or this player would keep the life and the points from before it
        if (guessRound > 0 && !guessShown && mapDef != null) Settle();
        if (guessKnock) KnockBegin(lead.Round);
        guessRound = lead.Round;
        guessBuilt = guessPlaying = guessDone = guessShown = guessHurried = guessHasPin = false;
        guessOver = 0f;
        NetworkPlayer local = NetworkPlayer.Local;
        if (!watchOnly && Told(local) && local.Object.HasStateAuthority)
        {
            // What this player has as the round begins; the others work out the round from these
            local.guessPoints = 0;
            local.guessMetres = 0f;
            local.guessLife = myLife;
            local.guessDamage = guessKnock ? myShots : myTimes;
            local.guessShots = myShots;
            local.guessTotal = myTotal;
            local.guessPinRound = 0;
        }
        Say(GuessPlaceGame.Mark.Loading);
        CloseGuessPages();
        CloseKnockShop();
        ShowGuessLoading("Loading the map");
        int round = guessRound;
        try { await BuildRound(round); }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (this != null && guessRound == round && phase != Phase.Failed) Fail("The 3D world could not be built on this computer.");
        }
    }

    bool Overtaken(int round) => this == null || phase == Phase.Failed || guessRound != round;

    async Task BuildRound(int round)
    {
        MapDefinition map = GuessPlaceGame.MapOf(lead.map);
        if (map == null)
        {
            Fail("The map is not on this computer. Everyone needs the same version of the game.");
            return;
        }
        bool newMap = guessWorldMap != map;
        // Only one build at a time (a round that begins while the last one is still being built, on a slow computer)
        while (guessBuilding)
        {
            await Task.Yield();
            if (Overtaken(round)) return;
        }
        guessBuilding = true;
        loadingCard = guessLoad;
        loadingCard.Set(map.displayName + "  ·  Reading the map", 0.02f);
        try
        {
            if (newMap)
            {
                DropGuessWorld();
                mapDef = map;
                CourseLoader.MoveTo(course, map);
                // (two frames: the old world gives back its settings as it goes)
                await Task.Yield();
                await Task.Yield();
                if (Overtaken(round)) return;
                guessData = await ReadGround(new List<ForbiddenArea>());
                if (guessData == null || Overtaken(round)) return;
                guessWorldMap = map;
                guessSpots = null;
            }
            guessMap.Show(map);
            if (CompetitionFlow.LocalIsHost() && lead.spotRound < round)
            {
                FindSpot(round);
                if (ContestRun.InRace) await ContestSpot(round);
                if (Overtaken(round)) return;
            }
            // The others wait for the host's place (and look for one themselves, should they become the host)
            while (lead.spotRound < round)
            {
                loadingCard?.Set(LoadingText("Finding a place to start"), 0.09f);
                await Task.Yield();
                if (Overtaken(round)) return;
                if (CompetitionFlow.LocalIsHost() && lead.spotRound < round) FindSpot(round);
            }
            CoursePoint spot = lead.Spot;
            bool fresh = world == null;
            if (fresh)
            {
                world = RunWorld.Create(guessData, terrain, spot, new List<CoursePoint>(), passable, null);
                world.transform.SetParent(transform, true);
            }
            world.Loading = true;
            if (player != null) player.cam.enabled = true;
            if (player != null) player.Place(spot.e, spot.n, lead.yaw);
            world.SetPlayer(spot.e, spot.n);
            float waited = 0f;
            while (waited < 30f)
            {
                float share = world.Ready(spot.e, spot.n, Mathf.Min(world.ViewDistance, 120f), true);
                loadingCard?.Set(LoadingText(mapDef.IsSprint ? "Building the town" : "Building the forest"), 0.1f + 0.9f * share);
                if (share >= 1f && waited > 0.3f) break;
                await Task.Yield();
                if (Overtaken(round)) return;
                waited += Time.unscaledDeltaTime;
            }
            await WarmUp(spot.e, spot.n);
            if (Overtaken(round)) return;
            GC.Collect();
            world.Loading = false;
            if (player == null)
            {
                if (sounds == null) sounds = RunSounds.Create(transform, RunSettings.Woman, UnityEngine.Random.Range(0, int.MaxValue));
                player = RunPlayer.Create(world, terrain, sounds, spot.e, spot.n, lead.yaw, UnityEngine.Random.Range(0, int.MaxValue));
                RunSmooth.Create(player.cam, world);
                player.transform.SetParent(transform, true);
                player.gameSpeed = RunSettings.NormalSpeed;   // (never the beginners' speed here)
                EnsureListener();
            }
            world.viewCamera = player.cam;
            player.Place(spot.e, spot.n, lead.yaw);
            if (guessAmbience == null) guessAmbience = RunAmbience.Create(transform, world, guessData.layer, guessData.heights, guessData.town != null);
            for (int i = 0; i < 3; i++)
            {
                await Task.Yield();
                if (Overtaken(round)) return;
            }
            // The host has dealt the teams long before this
            for (float late = 0f; guessTeams && !watchOnly && MyTeam == 0 && late < 10f; late += Time.unscaledDeltaTime)
            {
                await Task.Yield();
                if (Overtaken(round)) return;
            }
            guessZoom = guessZoomWanted = 1f;
            guessBuilt = true;
            guessBuiltSince = Time.unscaledTime;
            Say(GuessPlaceGame.Mark.Ready);
        }
        finally
        {
            guessBuilding = false;
            loadingCard = null;
        }
    }

    bool guessBuilding;

    void FindSpot(int round)
    {
        if (guessSpots == null) guessSpots = new GuessSpots(guessData.layer, terrain, passable, mapDef);
        double e = 0, n = 0;
        float yaw = 0f;
        // (in a contest the search is the same on every computer, should the cloud not answer with the place)
        System.Random random = ContestRun.InRace ? new System.Random(unchecked((int)(ContestRun.Active.seed * 31 + round))) : random3;
        // Not close to an earlier round's start on the same map
        double apart = Math.Min(mapDef.maxx - (double)mapDef.minx, mapDef.maxy - (double)mapDef.miny) * 0.12;
        bool found = false;
        for (int go = 0; go < 12; go++)
        {
            if (!guessSpots.Find(random, !GuessMoves, out double te, out double tn, out float look)) continue;
            found = true;
            e = te; n = tn; yaw = look;
            if (!guessRounds.Exists(r => r.map == mapDef && Apart(r.start, new CoursePoint(te, tn)) < apart)) break;
        }
        if (!found)
        {
            Fail("No place to start could be found on " + mapDef.displayName + ".");
            return;
        }
        lead.spotE = (int)Math.Round(e * 100.0);
        lead.spotN = (int)Math.Round(n * 100.0);
        lead.yaw = yaw;
        lead.spotRound = round;
        Debug.Log("[Guess] Round " + round + " on " + mapDef.displayName);
    }

    // In a contest everyone starts at the same places: the one the first player to get there found
    async Task ContestSpot(int round)
    {
        for (int go = 0; go < 4; go++)
        {
            try
            {
                (double e, double n, float yaw) = await ContestCloud.GuessSpotAsync(ContestRun.Active.id, round, lead.spotE / 100.0, lead.spotN / 100.0, lead.yaw);
                if (Overtaken(round)) return;
                lead.spotE = (int)Math.Round(e * 100.0);
                lead.spotN = (int)Math.Round(n * 100.0);
                lead.yaw = yaw;
                return;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Guess] The place of round " + round + ": " + e.Message);
                if (Overtaken(round) || !ContestRun.InRace) return;
                await Task.Delay(1500);
                if (Overtaken(round)) return;
            }
        }
    }

    readonly System.Random random3 = new System.Random();

    static double Apart(CoursePoint a, CoursePoint b) => Math.Sqrt((a.e - b.e) * (a.e - b.e) + (a.n - b.n) * (a.n - b.n));

    void DropGuessWorld()
    {
        if (guessAmbience != null) Destroy(guessAmbience.gameObject);
        if (player != null) Destroy(player.gameObject);
        if (world != null) Destroy(world.gameObject);
        guessAmbience = null;
        player = null;
        world = null;
        terrain = null;
        passable = null;
        guessData = null;
        guessWorldMap = null;
    }

    // ---- Play ----

    void BeginPlay()
    {
        guessPlaying = true;
        guessDone = !GuessIn;
        float limit = GuessPlaceGame.Setup.Seconds[guessSetup.time];
        guessLeft = limit > 0f ? limit : float.MaxValue;
        if (guessKnock) KnockTimes();
        guessBeep = 6f;
        guessCount = 3.7f;
        guessCounted = 99;
        // Elimination: those who are out follow it on the map
        if (guessKnock && !GuessIn)
        {
            guessLoad.Hide();
            ShowKnockWatch();
        }
        else
        {
            ShowGuessPlay();
            WatchFirst();
        }
    }

    // 3, 2, 1, GO! before every round (2026-12-29, Anders): one sees the place but stands still, and the clock has not started
    float guessCount;
    int guessCounted;
    bool GuessCounting => guessPlaying && guessCount > 0f;

    void CountTick(float dt)
    {
        // (a computer that stood still for a moment as the page went away does not skip the numbers)
        guessCount -= Mathf.Min(dt, 0.1f);
        int second = Mathf.CeilToInt(guessCount);
        if (second > 3 || second == guessCounted) return;
        guessCounted = second;
        if (sounds != null) sounds.StartBeep(second <= 0);
        guessBig.text = second > 0 ? second.ToString() : "GO!";
        guessBigUntil = second > 0 ? float.MaxValue : Time.unscaledTime + 1f;
        if (second <= 0) GuessSayStart();
    }

    void PlayTick(float dt)
    {
        if (GuessCounting)
        {
            CountTick(dt);
            if (eyesPage != null) EyesTick(dt);
            else if (!knockWatching)
            {
                GuessPlayUI();
                WatchFirst();
            }
            return;
        }
        guessLeft = Mathf.Max(0f, guessLeft == float.MaxValue ? float.MaxValue : guessLeft - dt);
        if (guessKnock) KnockTick(dt);
        if (knockWatching) return;
        // Someone has guessed: 15 seconds for the others
        if (!guessHurried && !guessKnock)
        {
            foreach (NetworkPlayer p in Players())
            {
                if (MarkOf(p, guessRound) != GuessPlaceGame.Mark.Guessed) continue;
                guessHurried = true;
                CountMarks(GuessPlaceGame.Mark.NoGuess, out int done, out int all);
                if (done >= all) break;
                guessLeft = Mathf.Min(guessLeft, GuessPlaceGame.LastSeconds);
                if (!guessDone) GuessSay(BearMode.Name(p) + (guessTeams && p.guessTeam > 0 ? " (" + GuessPlaceGame.TeamShort(p.guessTeam) + ")" : "") + " has guessed! " + Mathf.CeilToInt(guessLeft) + " seconds left");
                break;
            }
        }
        if (eyesPage != null)
        {
            EyesTick(dt);
            return;
        }
        if (!GuessIn && !menuOpen && KeyBinds.Down(KeyBinds.Act.GpsView)) eyesFree = false;
        WatchFirst();
        if (eyesPage != null) return;
        if (!guessDone && guessLeft < guessBeep && guessLeft < 5.5f)
        {
            guessBeep = Mathf.Floor(guessLeft);
            if (sounds != null) sounds.StartBeep(false);
        }
        // Out of time: the pin counts if there is one
        if (!guessDone && guessLeft <= 0f) SendGuess();

        if (!menuOpen)
        {
            if (!guessMapOpen && KeyBinds.Down(KeyBinds.Act.GuessMap) && !OverGuessList()) OpenGuessMap(true);
            else if (guessMapOpen && KeyBinds.Down(KeyBinds.Act.GuessMap) && !Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) OpenGuessMap(false);
            if (GuessMoves && KeyBinds.Down(KeyBinds.Act.GuessBack)) GuessBack();
            if (!guessMapOpen && GuessLooks)
            {
                float wheel = Input.mouseScrollDelta.y;
                if (wheel != 0f) guessZoomWanted = Mathf.Clamp(guessZoomWanted * Mathf.Pow(1.2f, Mathf.Clamp(wheel, -3f, 3f)), 1f, GuessMostZoom);
            }
        }
        guessZoom = Mathf.Lerp(guessZoom, guessZoomWanted, 1f - Mathf.Exp(-dt * 14f));
        player.cam.fieldOfView = 2f * Mathf.Atan(Mathf.Tan(GuessFov * 0.5f * Mathf.Deg2Rad) / guessZoom) * Mathf.Rad2Deg;
        player.lookScale = 1f / guessZoom;
        GuessPlayUI();
    }

    // Back to the start. Far off the world there may have to be built again: a moment behind a sheet
    async void GuessBack()
    {
        if (player == null || world == null || !guessPlaying || guessGoingBack || GuessCounting) return;
        CoursePoint spot = lead.Spot;
        int round = guessRound;
        bool far = Apart(spot, new CoursePoint(player.e, player.n)) > 40.0;
        guessGoingBack = true;
        try
        {
            guessZoomWanted = 1f;
            if (guessMapOpen) OpenGuessMap(false);
            player.Place(spot.e, spot.n, lead.yaw);
            if (!far) return;
            guessLoad.Say("Back to the start", LoadingText("Going back"));
            float waited = 0f;
            while (waited < 8f)
            {
                await Task.Yield();
                if (Overtaken(round) || world == null || guessShown) return;
                waited += Time.unscaledDeltaTime;
                float share = world.Ready(spot.e, spot.n, 70f);
                guessLoad.Set(LoadingText("Going back"), share);
                if (waited > 0.15f && share >= 1f) break;
            }
            if (player != null) player.Place(spot.e, spot.n, lead.yaw);
        }
        finally
        {
            guessGoingBack = false;
            if (this != null && guessRound == round && guessPlaying) guessLoad.Hide();
        }
    }

    bool guessGoingBack;

    void PlacePin(CoursePoint at)
    {
        if (guessDone || !guessPlaying || guessKnock && myShots <= 0) return;
        guessPin = at;
        guessHasPin = true;
        ShowMyPin();
        // The team sees it at once, long before the guess (2026-12-30, Anders)
        NetworkPlayer local = NetworkPlayer.Local;
        if (guessTeams && Told(local) && local.Object.HasStateAuthority) TellPin(local);
    }

    void TellPin(NetworkPlayer local)
    {
        local.guessPinE = guessHasPin ? (int)Math.Round(guessPin.e * 100.0) : 0;
        local.guessPinN = guessHasPin ? (int)Math.Round(guessPin.n * 100.0) : 0;
        local.guessPinRound = guessHasPin ? guessRound : 0;
    }

    // The Guess button, or the time is out
    void SendGuess()
    {
        if (guessDone || !GuessIn) return;
        if (guessKnock)
        {
            KnockDone();
            return;
        }
        guessDone = true;
        NetworkPlayer local = NetworkPlayer.Local;
        if (Told(local) && local.Object.HasStateAuthority)
        {
            double metres = guessHasPin ? Apart(guessPin, lead.Spot) : 0.0;
            TellPin(local);
            local.guessMetres = (float)metres;
            local.guessPoints = guessHasPin ? GuessPlaceGame.Points(metres, mapDef) : 0;
        }
        Say(guessHasPin ? GuessPlaceGame.Mark.Guessed : GuessPlaceGame.Mark.NoGuess);
        if (guessHasPin && sounds != null) sounds.Punch();
        OpenGuessMap(false);
    }

    // ---- The result ----

    // When everybody's guess has come (or after a few seconds without the last ones)
    void TryShowResult(float dt)
    {
        if (!guessDone && GuessIn && guessPlaying) SendGuess();
        CountMarks(GuessPlaceGame.Mark.NoGuess, out int done, out int all);
        guessResultSince += dt;
        if (done < all && guessResultSince < 3f) return;
        guessResultSince = 0f;
        guessShown = true;
        guessPlaying = false;
        Settle();
        GuessHandIn();
        if (player != null) player.controlsOn = false;
        if (!GuessIsLast || lead.Stage == GuessPlaceGame.Stage.Result) ShowGuessResult();
    }

    // The last round of a game alone: the result goes to the contest, or to the leaderboard of the level (GuessBoards).
    // As soon as the round is over, so that nothing is lost if one leaves without looking at the end
    Task<GuessPlacing> guessPlacing;
    bool guessHandedIn;

    void GuessHandIn()
    {
        if (Online || guessHandedIn || !GuessIsLast) return;
        guessHandedIn = true;
        var record = new GuessRecord();
        foreach (GuessRound round in guessRounds)
        {
            GuessRow mine = round.rows.Find(r => r.me);
            if (mine == null) return;
            record.rounds.Add(new GuessRecord.Round
            {
                map = round.map.id, s = GuessRecord.At(round.start), p = mine.pin ? GuessRecord.At(mine.at) : null,
                m = mine.pin ? (float)Math.Round(mine.metres, 1) : 0f, pts = mine.points,
                y = (float)Math.Round(round.yaw, 1)
            });
        }
        if (ContestRun.InRace) ContestRun.OnGuessFinished(myTotal, record);
        else if (GuessBest.Counts(guessSetup) && myTotal > 0) guessPlacing = GuessBest.SendAsync(guessSetup, myTotal, record);
    }

    // Everybody's round, worked out the same way on every computer
    void Settle()
    {
        var rows = new List<GuessRow>();
        GuessRound before = guessRounds.Count > 0 ? guessRounds[guessRounds.Count - 1] : null;
        int index = 0;
        foreach (NetworkPlayer p in Players())
        {
            bool me = p.Object.HasStateAuthority;
            int id = p.Object.StateAuthority.PlayerId;
            GuessPlaceGame.Mark mark = MarkOf(p, guessRound);
            GuessRow old = before != null ? before.rows.Find(r => r.id == id) : null;
            var row = new GuessRow
            {
                id = id, me = me, name = BearMode.Name(p), team = guessTeams ? p.guessTeam : 0,
                color = guessTeams && p.guessTeam > 0 ? GuessPlaceGame.TeamColour(p.guessTeam) : me ? TrackColour() : ColourOf(p, index),
                late = p.guessState >> 2 < guessRound,
                // (a player who never got into the round: what they had after the one before)
                lifeBefore = p.guessState >> 2 == guessRound ? p.guessLife : old != null ? old.life : guessKnock ? 1 : GuessPlaceGame.Lives,
                times = p.guessState >> 2 == guessRound ? p.guessDamage : old != null ? old.timesAfter : 1,
                total = p.guessState >> 2 == guessRound ? p.guessTotal : old != null ? old.total : 0,
                outRound = old != null ? old.outRound : 0, outBy = old != null ? old.outBy : 0f
            };
            index++;
            // Already in a later round: what it told of this one is gone, but not what it had after it
            bool ahead = p.guessState >> 2 > guessRound;
            row.wasOut = GuessGoesOut && row.lifeBefore <= 0;
            if (guessKnock && p.guessState >> 2 == guessRound && !row.wasOut)
            {
                row.used = Mathf.Max(0, p.guessDamage - p.guessShots);
                row.bluffed = p.guessBluff == guessRound;
            }
            // (elimination: every guess is told as it is made, so it counts also from a computer that has lost its link since)
            row.pin = (mark == GuessPlaceGame.Mark.Guessed || guessKnock && !ahead && !row.late && p.guessPinRound == guessRound) && !row.wasOut;
            if (row.pin)
            {
                row.at = new CoursePoint(p.guessPinE / 100.0, p.guessPinN / 100.0);
                row.metres = p.guessMetres;
                row.points = p.guessPoints;
            }
            else if (ahead)
            {
                row.points = Mathf.Clamp(p.guessTotal - row.total, 0, GuessPlaceGame.MaxPoints);
                row.ahead = true;
                row.lifeAhead = p.guessLife;
                row.timesAhead = p.guessDamage;
            }
            rows.Add(row);
        }
        List<GuessRow> sides = guessTeams ? TeamsOf(rows) : rows;
        if (guessKnock)
        {
            ScoreKnock(sides, guessRound);
            KnockCheckTip(sides);
        }
        else Score(sides, guessLives, guessRound);
        if (guessTeams)
        {
            // What the team has, each of its players has
            foreach (GuessRow side in sides)
                foreach (GuessRow r in side.members)
                {
                    r.total = side.total;
                    r.life = side.life;
                    r.timesAfter = side.timesAfter;
                    r.outRound = side.outRound;
                }
            rows.Sort(ByRound);
        }
        guessRounds.Add(new GuessRound { number = guessRound, map = mapDef, start = lead.Spot, yaw = lead.yaw, rows = rows, sides = sides });
        GuessRow mine = rows.Find(r => r.me);
        if (mine == null || watchOnly) return;
        myLife = mine.life;
        myTimes = mine.timesAfter;
        myTotal = mine.total;
        myOut = mine.outRound;
    }

    // The players of a round as teams. The pin closest to the start is the team's (2026-12-30, Anders)
    static List<GuessRow> TeamsOf(List<GuessRow> rows)
    {
        var teams = new List<GuessRow>();
        foreach (GuessRow r in rows)
        {
            // (one without a team, should it ever happen, is a team of one)
            int id = r.team > 0 ? -r.team : r.id;
            GuessRow team = teams.Find(t => t.id == id);
            if (team == null) teams.Add(team = new GuessRow { id = id, team = r.team, name = r.team > 0 ? GuessPlaceGame.TeamName(r.team) : r.name, color = r.color, members = new List<GuessRow>() });
            team.members.Add(r);
            team.me |= r.me;
        }
        foreach (GuessRow team in teams)
        {
            // What the team had when the round began: all who were in it have told the same
            GuessRow told = team.members.Find(r => !r.late) ?? team.members[0];
            team.lifeBefore = told.lifeBefore;
            team.times = told.times;
            team.total = told.total;
            team.outRound = told.outRound;
            team.wasOut = told.wasOut;
            foreach (GuessRow r in team.members)
                if (r.pin && (team.best == null || r.metres < team.best.metres)) team.best = r;
            // One of them is in the next round already: that one knows what the team got
            GuessRow ahead = team.members.Find(r => r.ahead);
            if (ahead != null)
            {
                team.ahead = true;
                team.points = ahead.points;
                team.lifeAhead = ahead.lifeAhead;
                team.timesAhead = ahead.timesAhead;
            }
            else if (team.best != null)
            {
                team.pin = true;
                team.at = team.best.at;
                team.metres = team.best.metres;
                team.points = team.best.points;
            }
        }
        return teams;
    }

    // The best of the round first, those who are out last
    static int ByRound(GuessRow a, GuessRow b) => a.wasOut != b.wasOut ? a.wasOut.CompareTo(b.wasOut) : a.pin != b.pin ? b.pin.CompareTo(a.pin)
        : a.points != b.points ? b.points.CompareTo(a.points) : a.metres.CompareTo(b.metres);

    // What each side (a player, or a team) gets and loses in a round, the best first
    static void Score(List<GuessRow> rows, bool lives, int round)
    {
        float nearest = float.MaxValue;
        int best = 0;
        foreach (GuessRow r in rows)
        {
            best = Mathf.Max(best, r.points);
            if (r.pin) nearest = Mathf.Min(nearest, Mathf.Round(r.metres));
        }
        foreach (GuessRow r in rows)
        {
            // Among several with 5 000 the closest wins; the same whole metre: they win together (2026-12-29, Anders)
            r.closest = r.pin ? Mathf.Round(r.metres) <= nearest : r.ahead && r.timesAhead == r.times && r.points > 0;
            r.total += r.points;
            r.life = r.lifeBefore;
            r.timesAfter = r.times;
            if (!lives || r.wasOut) continue;
            r.behind = best - r.points;
            r.damage = r.behind * r.times;
            r.life = Mathf.Max(0, r.lifeBefore - r.damage);
            // Everyone but the closest loses more from now on (Anders: a multiplier of one's own)
            if (!r.closest && best > 0) r.timesAfter = r.times + 1;
            if (r.ahead)
            {
                r.life = r.lifeAhead;
                r.timesAfter = r.timesAhead;
                r.damage = r.Lost;
                r.behind = 0;
            }
            if (r.life <= 0) r.outRound = round;
        }
        rows.Sort(ByRound);
    }

    // Everyone at the end, the winner first
    List<GuessRow> GuessStandings()
    {
        var rows = guessRounds.Count > 0 ? new List<GuessRow>(guessRounds[guessRounds.Count - 1].sides) : new List<GuessRow>();
        rows.Sort((a, b) => GuessBehind(a, b) ? 1 : GuessBehind(b, a) ? -1 : 0);
        return rows;
    }

    // a came after b in the game
    bool GuessBehind(GuessRow a, GuessRow b)
    {
        if (!GuessGoesOut) return a.total < b.total;
        int outA = a.outRound == 0 ? int.MaxValue : a.outRound, outB = b.outRound == 0 ? int.MaxValue : b.outRound;
        if (outA != outB) return outA < outB;
        // (one who left the game while still in it is not its winner)
        if (guessKnock) return outA != int.MaxValue ? a.outBy > b.outBy : Gone(a) && !Gone(b);
        return outA == int.MaxValue ? a.life < b.life : a.total < b.total;
    }

    // ---- The prize money ----

    bool guessPaid;
    int guessPaidTime, guessPaidPlace, guessPaidTips, guessPlace, guessPlaceOf;
    bool guessRecord;

    // What a player (each one in a team) gets for this game: as much for the time as I (all have played as long), and 50 kr for everyone behind
    int GuessMoneyOf(GuessRow row, List<GuessRow> rows)
    {
        int beaten = 0, all = 0;
        foreach (GuessRow r in rows)
        {
            all += r.Heads;
            if (GuessBehind(r, row)) beaten += r.Heads;
        }
        return guessPaidTime + CompetitionRewards.ForBeaten(beaten, all, true) + KnockTipMoney(row.id);
    }

    // Leaves by the Esc menu. One who is out has done its part and is paid as it goes (2026-12-31)
    public static void Leaving()
    {
        RunSession s = Active;
        if (s != null && s.guessLives | s.guessKnock && s.myOut > 0) s.GuessPay();
    }

    // For the time played, and for everyone one came before (as in the other games)
    void GuessPay()
    {
        if (guessPaid || watchOnly) return;
        guessPaid = true;
        CompetitionFlow.MarkEveryoneDone();
        // (a contest pays for the time by itself, and for the place when it is over)
        if (ContestRun.Active != null) return;
        List<GuessRow> rows = GuessStandings();
        GuessRow mine = rows.Find(r => r.me);
        if (mine == null) return;
        int beaten = 0, all = 0;
        guessPlace = 1;
        foreach (GuessRow r in rows)
        {
            all += r.Heads;
            if (GuessBehind(r, mine)) beaten += r.Heads;
            if (GuessBehind(mine, r)) guessPlace++;
        }
        guessPlaceOf = rows.Count;
        guessPaidTime = CompetitionRewards.ForTime(CompetitionFlow.PlayedSeconds);
        guessPaidPlace = CompetitionRewards.ForBeaten(beaten, all, true);
        guessPaidTips = KnockTipMoney(mine.id);
        if (Money.Instance != null)
        {
            Money.Instance.AddMoney(guessPaidTime + guessPaidPlace + guessPaidTips);
            GameAnalytics.RecordRace("money_earned", "source", "guess_place", "kr", guessPaidTime + guessPaidPlace + guessPaidTips);
        }
        if (Online) return;
        // Alone: one's best on this level and these maps
        string key = LocalPrefs.Key("Guess.Best." + guessSetup.level + "." + guessSetup.terrain);
        int best = PlayerPrefs.GetInt(key, 0);
        guessRecord = myTotal > best && best > 0;
        if (myTotal > best) PlayerPrefs.SetInt(key, myTotal);
        PlayerPrefs.Save();
    }
}
