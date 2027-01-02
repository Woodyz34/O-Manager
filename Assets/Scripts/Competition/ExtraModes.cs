using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

// The game modes the host can turn on in the lobby, on top of the runner pool. Several can be used together,
// except Route analysis and the Route choice game, which are always played on their own, and the two imposter
// modes (Imposter and Secret task), of which only one can be on.
[Flags]
public enum ExtraMode
{
    None = 0,
    Imposter = 1,
    Bears = 2,
    MoveControl = 4,
    RouteAnalysis = 8,
    RouteChoice = 16,
    SecretTask = 32,
    RunYourself = 64,     // the player runs the course in 3D, first person (RunSession); everyone in their own world
    RunMass = 128,        // the same with a mass start: everyone in one world, seeing each other
    // Night-O (2026-12-06, Anders): the race is run at night with a headlamp. Not a game mode but the time of day, so
    // it goes with any game mode; in the 3D views (run it yourself, TV controls) the world is dark, lit by headlamps,
    // street lamps and windows (NightLight). Never in the weekly/daily contests (ContestRun.ModesFor has no night).
    Night = 256,
    // Snow (2026-12-17, Anders): run-yourself 3D in a snowy winter: light snowfall, the ground white, footprints where
    // the runners have run, and snowballs (RunSessionSnow). Like the time of day, it goes with the 3D game mode; never in
    // the weekly/daily contests or the Monday relay.
    Snow = 512,
    // Night-O: the lamp the host has picked for everybody (LampKind in three bits, 2026-12-28); none: everyone runs with
    // the lamp of their own choice (NightLamps)
    LampA = 1024,
    LampB = 2048,
    LampC = 4096,
    // Where did you start? (2026-12-28, Anders: "ett nytt game mode som fungerar lite som geoguesser"): GuessPlaceGame.
    // Its choices are packed in the bits after it (ExtraModes.GuessBits)
    Guess = 8192,
    // Run it yourself as the runner on one's card (2026-12-30, Anders), RunCardBody. There are no free bits left: it is the
    // first of the bits of Guess, which is never on together with the run modes. Always asked with ExtraModes.RunsAsCard
    RunCard = 1 << 14,
    // Run it yourself as a relay in teams (2026-12-30, RunRelay): on together with RunMass, and only read with a run mode, for
    // the bit is one of GuessBits. How many teams, and who picks them: the same bits as in "Where did you start?"
    RunRelay = 1 << 15,
    // Night-O: rings of reflector tape on the controls' stands (2026-12-31, Anders: on or off, the host's choice for everybody).
    // The last bit there is (the one before it is KnownBit), so the number is negative when it is on
    Reflectors = 1 << 31,
}

public static class ExtraModes
{
    public static readonly ExtraMode[] All = { ExtraMode.Imposter, ExtraMode.SecretTask, ExtraMode.Bears, ExtraMode.MoveControl, ExtraMode.RouteAnalysis, ExtraMode.RouteChoice, ExtraMode.RunYourself, ExtraMode.RunMass, ExtraMode.Guess };

    // Every mode, for "show them all" (and the time of day)
    public static ExtraMode AllMask
    {
        get
        {
            ExtraMode all = Settings | GuessBits;
            foreach (ExtraMode mode in All) all |= mode;
            return all;
        }
    }

    // Choices that are not game modes but go with any of them: the time of day (Night). Kept when a game mode is
    // picked, never listed with the game modes.
    public const ExtraMode Settings = ExtraMode.Night | ExtraMode.Reflectors | ExtraMode.Snow | LampBits;
    // Those that go when it is day
    public const ExtraMode NightBits = ExtraMode.Night | ExtraMode.Reflectors | LampBits;
    public const ExtraMode LampBits = ExtraMode.LampA | ExtraMode.LampB | ExtraMode.LampC;
    const int LampShift = 10;
    // "Where did you start?": its choices (sixteen bits, up to KnownBit), read and written by GuessPlaceGame.Setup
    public const int GuessShift = 14;
    public const ExtraMode GuessBits = (ExtraMode)(0xFFFF << GuessShift);

    // Those of the same bits that mean something else in the run modes (Guess and they are never on together)
    public const ExtraMode RunBits = ExtraMode.RunCard | ExtraMode.RunRelay | RunRelay.TeamBits | PaceBits;

    // Run it yourself: how quick the game runs (2026-12-31, Anders: Normal as before, and a slower one for beginners;
    // RunSettings.GameSpeed). In the two bits that are the level in "Where did you start?" (GuessPlaceGame.Setup keeps
    // them as they are in a 3D relay), so it follows the host's modes to everyone. The first bit: Beginner. The second: NearVoice
    public const int PaceShift = GuessShift + 2;
    public const ExtraMode PaceBits = (ExtraMode)(3 << PaceShift);
    public static bool Beginner(ExtraMode modes) => (modes & RunModes) != 0 && (modes & BeginnerBit) != 0;
    public static ExtraMode WithBeginner(ExtraMode modes, bool on) => on ? modes | BeginnerBit : modes & ~BeginnerBit;
    const ExtraMode BeginnerBit = (ExtraMode)(1 << PaceShift);

    // The voice chat while running in 3D (2027-01-02, Anders): heard by everyone, or only by those near in the forest
    // (VoiceChat.NearReach). Only where the runners are in the same world: the mass start and the relay
    const ExtraMode NearVoiceBit = (ExtraMode)(2 << PaceShift);
    public static bool NearVoice(ExtraMode modes) => (modes & ExtraMode.RunMass) != 0 && (modes & NearVoiceBit) != 0;
    public static ExtraMode WithNearVoice(ExtraMode modes, bool on) => on ? modes | NearVoiceBit : modes & ~NearVoiceBit;
    public const string NearVoiceTitle = "Proximity voice";
    public static string NearVoiceDescription => "Out running you only hear those within " + VoiceChat.NearReach + " m, louder the closer they are.";
    public const string BeginnerTitle = "Beginner speed";
    public static string BeginnerDescription => "Slower: " + RunSettings.BeginnerSpeed.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " x real life instead of " + RunSettings.NormalSpeed.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " x. More time to read the map.";

    // Run it yourself (3D) as the runner on one's card
    public static bool RunsAsCard(ExtraMode modes) => (modes & RunModes) != 0 && (modes & ExtraMode.RunCard) != 0;

    // The lamp everybody must run with, None when everyone chooses for themselves (or it is not a night race)
    public static LampKind LampForAll(ExtraMode modes)
    {
        int k = (int)(modes & LampBits) >> LampShift;
        return (modes & ExtraMode.Night) != 0 && k <= (int)LampKind.Match ? (LampKind)k : LampKind.None;
    }

    public static ExtraMode WithLamp(ExtraMode modes, LampKind lamp) => (modes & ~LampBits) | (ExtraMode)((int)lamp << LampShift);

    // The race is a night race (headlamps in the 3D views)
    public static bool Night => Is(ExtraMode.Night);
    public static bool HasReflectors(ExtraMode modes) => (modes & ExtraMode.Night) != 0 && (modes & ExtraMode.Reflectors) != 0;
    public static bool Reflectors => HasReflectors(Active);
    public static bool Snow => Is(ExtraMode.Snow);

    // The modes a multiplayer lobby offers: all of them (2026-11-19: Run it yourself online)
    public static ExtraMode LobbyMask => AllMask & ~SinglePlayerOnly;
    public const ExtraMode SinglePlayerOnly = ExtraMode.None;

    // The two ways to run it yourself
    public const ExtraMode RunModes = ExtraMode.RunYourself | ExtraMode.RunMass;

    // Modes that can be played alone in single player (2026-11-13). The imposter modes need someone to fool, a bear
    // you hid yourself is no surprise, and a control you moved yourself is no trick.
    public const ExtraMode Solo = ExtraMode.RouteAnalysis | ExtraMode.RouteChoice | ExtraMode.RunYourself | ExtraMode.Night | ExtraMode.Reflectors | ExtraMode.Snow | LampBits | ExtraMode.Guess | GuessBits;

    // Modes that cannot be combined with any other mode
    public const ExtraMode Alone = ExtraMode.RouteAnalysis | ExtraMode.RouteChoice | ExtraMode.RunYourself | ExtraMode.RunMass | ExtraMode.Guess;

    // Extras that go on top of a game mode (Normal, Imposter or Secret task), never a game mode of their own
    // (2026-11-19: "Bears" alone looked like a mode without a base)
    public const ExtraMode AddOns = ExtraMode.Bears | ExtraMode.MoveControl;

    // The two imposter modes both pick one imposter, so only one of them can be on
    public const ExtraMode ImposterKinds = ExtraMode.Imposter | ExtraMode.SecretTask;

    // The imposter modes need at least this many players, or the imposter is too easy to spot
    public const int MinImposterPlayers = 3;

    public static int PlayersInLobby()
    {
        int n = 0;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (p.Object != null && p.Object.IsValid) n++;
        }
        return n;
    }

    // Why this mode cannot be played with this many players, or null when it can
    public static string NotWithPlayers(ExtraMode mode, int players)
    {
        if ((mode & ImposterKinds) != 0 && players < MinImposterPlayers)
            return "You need at least " + MinImposterPlayers + " players for this game mode";
        return null;
    }

    // Modes where nobody picks a runner (everyone gets the same one), so the runner pool does not matter
    const ExtraMode NoRunners = ExtraMode.RouteAnalysis | ExtraMode.RouteChoice | ExtraMode.RunYourself | ExtraMode.RunMass | ExtraMode.Guess;

    public static bool NobodyPicks(ExtraMode modes) => (modes & NoRunners) != 0 && !RunsAsCard(modes);

    // Modes that only work on individual courses, not relays
    public const ExtraMode IndividualOnly = ExtraMode.SecretTask | ExtraMode.MoveControl | ExtraMode.RouteAnalysis | ExtraMode.RouteChoice | ExtraMode.RunYourself | ExtraMode.RunMass;

    // Modes that only work in the forest, not on sprint courses. None since 2026-11-19: Bears and Move a control work
    // on sprint too (a moved control must be reachable, MoveControlMode.PlaceProblem)
    public const ExtraMode ForestOnly = ExtraMode.None;

    // Set on the value the host shares, so "nothing turned on" can be told apart from "not arrived yet"
    public const int KnownBit = 1 << 30;

    public static string Title(ExtraMode mode)
    {
        switch (mode)
        {
            case ExtraMode.Imposter: return "Imposter";
            case ExtraMode.SecretTask: return "Secret task";
            case ExtraMode.Bears: return "Bears";
            case ExtraMode.MoveControl: return "Move a control";
            case ExtraMode.RouteAnalysis: return "Route analysis";
            case ExtraMode.RouteChoice: return "Route choice game";
            case ExtraMode.RunYourself: return "Run it yourself (3D)";
            case ExtraMode.RunMass: return "Run it yourself (3D), mass start";
            case ExtraMode.Guess: return "Where did you start?";
            default: return mode.ToString();
        }
    }

    public static string Description(ExtraMode mode)
    {
        switch (mode)
        {
            case ExtraMode.Imposter: return "One random player secretly has to finish last. Can you spot who?";
            case ExtraMode.SecretTask: return "Everyone but one gets a secret task. The imposter isn't told it and must blend in.";
            case ExtraMode.Bears: return "Everyone hides bears while drawing. Runners who find one get scared and run round it.";
            case ExtraMode.MoveControl: return "Everyone may move controls up to 100 m while drawing. Good routes can turn bad.";
            case ExtraMode.RouteAnalysis: return "Nobody runs: everyone draws the whole course the way they would run it, then you compare the route choices. Played on its own.";
            case ExtraMode.RouteChoice: return "Nobody runs: on each leg, pick the fastest of 2 to 4 routes. Points for right answers, more the quicker you are. Played on its own.";
            case ExtraMode.RunYourself: return "Be the runner: run the course yourself in 3D with the map in your hand. Individual start online: everyone runs in their own forest; compare the times and routes afterwards. Forest maps, and sprint maps as a town.";
            case ExtraMode.RunMass: return "Run it yourself in 3D, all starting together in the same forest: you see the others run and read their maps, and you can bump into each other. Forest maps, and sprint maps as a town.";
            case ExtraMode.Guess: return "You wake up somewhere on a random map, in 3D. Look around, then point out on the map where you started. The closer, the more points. Played on its own; no course is needed.";
            default: return "";
        }
    }

    // One line for the cards in the Game mode window; the whole explanation shows on hover (2026-12-28, Anders)
    public static string Short(ExtraMode mode)
    {
        switch (mode)
        {
            case ExtraMode.Imposter: return "One player secretly has to finish last. Spot who!";
            case ExtraMode.SecretTask: return "All but one have a secret task. Find the imposter.";
            case ExtraMode.Bears: return "Hide bears that scare the runners.";
            case ExtraMode.MoveControl: return "Move controls up to 100 m while drawing.";
            case ExtraMode.RouteAnalysis: return "Nobody runs: draw your routes and compare them.";
            case ExtraMode.RouteChoice: return "Nobody runs: pick the fastest route on every leg.";
            case ExtraMode.RunYourself: return "Run the course in 3D with the map in your hand.";
            case ExtraMode.Guess: return "Somewhere on a random map in 3D: point out where.";
            default: return Description(mode);
        }
    }

    // The hover text of the game mode shown in the lobby: explains the modes that are on now, nothing else
    public static string Explain(ExtraMode modes)
    {
        if (modes == ExtraMode.None) return "Normal: no extra game modes. Everyone just races to finish first. Run by day.";
        List<string> lines = new List<string>();
        if ((modes & ~AddOns & ~Settings) == ExtraMode.None) lines.Add("Normal: everyone races to finish first.");
        foreach (ExtraMode mode in All)
        {
            if (mode == ExtraMode.RunMass && RunRelay.In(modes)) lines.Add(RunRelay.Title + ": " + RunRelayDescription + " " + RunRelay.LegsIn(modes) + " legs, " + RunRelay.TeamsIn(modes) + " teams.");
            else if (Shown(modes, mode)) lines.Add(Title(mode) + ": " + Description(mode));
        }
        if ((modes & ExtraMode.Guess) != 0)
        {
            lines.Add(GuessPlaceGame.Setup.From(modes).Text(!GuessPlaceGame.Several));
            return string.Join("\n", lines);
        }
        if (RunsAsCard(modes)) lines.Add(CardTitle + ": " + CardDescription);
        if (Beginner(modes)) lines.Add(BeginnerTitle + ": " + BeginnerDescription);
        if (NearVoice(modes)) lines.Add(NearVoiceTitle + ": " + NearVoiceDescription);
        lines.Add((modes & ExtraMode.Night) != 0 ? NightTitle + ": " + NightDescription + " " + LampText(modes) + " " + (HasReflectors(modes) ? ReflectorsOn : ReflectorsOff) : "Run by day.");
        if ((modes & ExtraMode.Snow) != 0) lines.Add(SnowTitle + ": " + SnowDescription);
        return string.Join("\n", lines);
    }

    // A mass start is the run-yourself mode with everyone starting together, and both are on then: one name is enough
    // (2026-12-28, Anders: "Run it yourself (3D) + Run it yourself (3D), mass start")
    static bool Shown(ExtraMode modes, ExtraMode mode) =>
        (modes & mode) != 0 && !(mode == ExtraMode.RunYourself && (modes & ExtraMode.RunMass) != 0);

    // "Normal", or the modes that are on: "Imposter + Bears"
    public static string Describe(ExtraMode modes, bool withBase = true)
    {
        if (modes == ExtraMode.None) return "Normal";
        List<string> names = new List<string>();
        if (withBase && (modes & ~AddOns & ~Settings) == ExtraMode.None) names.Add("Normal");   // "Normal + Bears"
        foreach (ExtraMode mode in All)
        {
            // (short: the lobby's bar at the top has little room)
            if (Shown(modes, mode)) names.Add(mode == ExtraMode.RunMass ? RunRelay.In(modes) ? RunRelay.Title : "3D mass start" : Title(mode));
        }
        if (RunsAsCard(modes)) names.Add(CardTitle);
        if (Beginner(modes)) names.Add("Beginner");
        if ((modes & ExtraMode.Night) != 0) names.Add("Night");     // "Run it yourself (3D) + Night"
        if ((modes & ExtraMode.Snow) != 0) names.Add(SnowTitle);
        return string.Join(" + ", names);
    }

    public const string RunRelayDescription = "Run it yourself in teams, one leg each and a course for each leg. Those who wait see their teammate run, without GPS.";
    public const string CardTitle = "Your card";
    public const string CardDescription = "Pick a runner and run as them. Low technique makes the map and compass hard to read.";
    public const string NightTitle = "Night-O";
    public const string NightDescription = "Run in the dark with a lamp.";
    public const string ReflectorsOn = "Rings on the controls' stands shine back in your lamp.";
    public const string ReflectorsOff = "No reflectors: harder to see the controls.";
    static string LampText(ExtraMode modes) => LampForAll(modes) == LampKind.None ? "Everyone chooses their own lamp." : "Lamp for all: " + NightLamps.Name(LampForAll(modes)) + ".";
    public const string SnowTitle = "Snow";
    public const string SnowDescription = "Winter: snow on everything, footprints, and snowballs to throw.";

    // Turning one mode on or off. A mode that is played alone turns the others off, and the other way round.
    // The time of day (Settings) stays as it is.
    public static ExtraMode Toggle(ExtraMode modes, ExtraMode mode)
    {
        if ((modes & mode) != 0) return modes & ~mode;
        if ((mode & Settings) != 0) return modes | mode;
        if ((mode & Alone) != 0) return mode | (modes & Settings);
        if ((mode & AddOns) != 0 && (modes & Alone) != 0) return modes;   // no extras on route analysis or route choice
        if ((mode & ImposterKinds) != 0) modes &= ~ImposterKinds;
        return (modes & ~Alone) | mode;
    }

    // Why the modes cannot be played on this course, or null when they can
    public static string CourseProblem(ExtraMode modes, CourseData course)
    {
        if (course == null) return null;
        if (course.IsRelay())
        {
            ExtraMode notRelay = modes & IndividualOnly;
            if (notRelay != ExtraMode.None) return "\"" + Describe(notRelay, false) + "\" only works on individual courses, not relays. Choose another course or game mode.";
        }
        if ((modes & RunModes) != 0)
        {
            MapDefinition map = MapDefinition.FindExact(course.mapId);
            // Sprint maps too since 2026-11-20: they are built as a town (TvTown)
            if (map != null && !TvWorldData.HasWorld(map, true)) return "This map has no 3D world. Import it again (OCAD or OOM) to run it yourself.";
        }
        if (course.IsSprint())
        {
            ExtraMode notSprint = modes & ForestOnly;
            if (notSprint != ExtraMode.None) return "\"" + Describe(notSprint, false) + "\" only works on forest courses, not sprint. Choose another course or game mode.";
        }
        return null;
    }

    // Why this mode cannot be ticked for the course chosen in the lobby, or null when it can
    public static string NotOn(ExtraMode mode, CourseData course)
    {
        if (course == null) return null;
        if ((mode & IndividualOnly) != 0 && course.IsRelay()) return "You can't have this game mode on a relay";
        if ((mode & ForestOnly) != 0 && course.IsSprint()) return "You can't have this game mode on sprint";
        return null;
    }

    // ---- In the competition ----

    static ExtraMode active;
    static bool known;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Init()
    {
        known = false;
        active = ExtraMode.None;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // The lobby's shop, My Runners and course builder are loaded on top of the lobby (LobbyVisit); not a new race
        if (mode == LoadSceneMode.Additive) return;
        known = false;
        active = ExtraMode.None;
    }

    // True once the host's choice has arrived (or there is nothing to wait for)
    public static bool Known
    {
        get
        {
            Refresh();
            return known;
        }
    }

    // The modes of the competition being played. The host stores them on its own player when the game starts.
    public static ExtraMode Active
    {
        get
        {
            Refresh();
            return active;
        }
    }

    public static bool Is(ExtraMode mode) => (Active & mode) != 0;

    // Imposter and Secret task: nobody may see who placed a bear or moved a control (it would give the imposter
    // away); in the other modes the names are shown (2026-11-15)
    public static bool HideOwners => (Active & ImposterKinds) != 0;

    static void Refresh()
    {
        if (known) return;
        if (ActiveScene.Name == "Lobby") return;
        NetworkPlayer local = NetworkPlayer.Local;
        if (local != null && local.Runner != null && local.Runner.GameMode == GameMode.Single)
        {
            // A single player game has no lobby: the modes come from the single player page
            known = true;
            active = SinglePlayerMenu.ChosenModes & Solo;
            if (RelayRace.Active != null) active &= ~IndividualOnly;
            if (CourseLoader.Loaded != null && CourseLoader.Loaded.IsSprint()) active &= ~ForestOnly;
            return;
        }
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (p.Object == null || !p.Object.IsValid) continue;
            int value = p.competitionModes;
            if ((value & KnownBit) != 0)
            {
                known = true;
                active = (ExtraMode)(value & ~KnownBit);
                // The relay check is done in the lobby; this is only a guard
                if (RelayRace.Active != null) active &= ~IndividualOnly;
                if (CourseLoader.Loaded != null && CourseLoader.Loaded.IsSprint()) active &= ~ForestOnly;
                Debug.Log("Game modes in this competition: " + Describe(active));
                return;
            }
        }
    }
}
