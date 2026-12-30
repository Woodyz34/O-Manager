using Fusion;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using Fusion.Analyzer;

public class NetworkPlayer : NetworkBehaviour, IPlayerLeft, IPackRunner
{
    ChangeDetector changeDetector;
    public static NetworkPlayer Local { get; set; }

    // Every player object that exists, kept by Awake / OnDestroy (2026-11-25): searching the scene for them
    // (FindObjectsByType) looks through every script in it, and a big map has 68 000 map objects with scripts, so the
    // searches done every frame (AllPlayers, CompetitionFlow ...) took 20-60 ms a frame on Fossum
    static readonly List<NetworkPlayer> existing = new List<NetworkPlayer>();

    // The players whose objects are active, as the scene search gave them
    public static NetworkPlayer[] All()
    {
        int n = 0;
        for (int i = existing.Count - 1; i >= 0; i--)
        {
            NetworkPlayer p = existing[i];
            if (p == null) existing.RemoveAt(i);
            else if (p.gameObject.activeInHierarchy) n++;
        }
        var all = new NetworkPlayer[n];
        int k = 0;
        foreach (NetworkPlayer p in existing)
            if (p.gameObject.activeInHierarchy) all[k++] = p;
        return all;
    }

    [Networked]  public int token {  get; set; }

    public TextMeshProUGUI playerNickName;

    [Networked]
    public NetworkString<_16> nickName { get; set; }

    public PathfindingManager manager;
    public AgentMovement agentMovement;
    public Clock clock;
    public Betting bet;

    [Networked] public Vector3 RestoredPosition { get; set; }
    [Networked] public bool HasRestoredPosition { get; set; }

    [Networked] public int currenKontroll { get; set; }

    [Networked] public bool hasFinished { get; set; }
    [Networked] public bool canRunNextSegment { get; set; }
    [Networked] public int currentTargetIndex { get; set; }
    [Networked] public int currentKontroll { get; set; }

    [Networked] public bool hasReachedControl { get; set; }

    [Networked] public bool hasDrawn { get; set; }
    [Networked] public bool HasChoosenRunner { get; set; }
    [Networked] public bool HasMadeABet { get; set; }
    [Networked] public bool IsInBetMode { get; set; }
    [Networked] public bool BetMode { get; set; }
    [Networked] public string BetPlayer { get; set; }
    [Networked] public int secoundCount { get; set; }
    [Networked] public int minuterCount { get; set; }
    [Networked] public int hourCount { get; set; }
    // 128 characters: Same stats with physics, speed and technique on 10 legs (packed, PackedText)
    [Networked, Capacity(40)] public NetworkArray<int> gameModePacked => default;
    readonly PackedText gameModeRead = new PackedText();
    public string gameMode { get => gameModeRead.Read(gameModePacked); set => PackedText.Write(gameModePacked, value); }
    



    public List<Vector2Int> path { get; set; }

    public bool shouldMiss;

    public Transform ThisControll;
    public Transform targetControl;
    public bool isDrawing;
    public bool timeToDraw;


    [Networked]
    public int appearanceIndex { get; set; }

    // The player's own colour (0xRRGGBB + 1, 0 = none chosen), saved between games (PlayerColor)
    [Networked] public int playerColor { get; set; }

    // How many different runners this player owns, so the lobby can stop relays with more legs than that
    [Networked] public int ownedRunners { get; set; }

    // True when this player has reached the last control, so everyone can see who has finished
    [Networked] public bool raceFinished { get; set; }

    // True when the player reached the finish but missed a control or took them in the wrong order (run it yourself,
    // 2026-11-26, the user). raceFinished is still true, so everyone knows the player is in, but the player has no
    // place: listed as DSQ after every finisher, with no money for the race.
    [Networked] public bool raceDisqualified { get; set; }

    // A player who joined while the lobby was out racing (2026-11-24): only watches this race (Spectator) and races
    // from the next one. Spectators are left out of everything in the race: waiting for everyone, standings,
    // leaderboards, results, relays. Set by the player itself when it arrives in the middle of a race, cleared in the lobby.
    [Networked] public NetworkBool spectator { get; set; }

    // A player in the race: valid and not only watching. Use this wherever "every player" means "every runner".
    public static bool Races(NetworkPlayer p) => p != null && p.Object != null && p.Object.IsValid && !p.spectator;

    // A player the others wait for: in the race, and still in touch (LinkWatch). Use this wherever everyone waits until
    // every runner has done something (2026-12-28, Anders: a player who had lost contact held up the whole relay).
    public static bool WaitedFor(NetworkPlayer p) => Races(p) && !LinkWatch.Lost(p);

    // Goes up by itself in the player's own game: that game is in touch (LinkWatch)
    [Networked] public int beat { get; set; }

    // True for the local player while it only watches the race
    public static bool LocalWatches => Local != null && Local.Object != null && Local.Object.IsValid && Local.spectator;

    // The players in the race, set by the host on its own player at Start game (PlayerId + 1 each; count 0 = not
    // known). A player who is not on it only watches (2026-11-26: two players who came in just as a 3D race started
    // were taken in as runners, stood at the start and held up the results; the spectator saw nobody move).
    [Networked, Capacity(100)] public NetworkArray<int> raceRoster => default;
    [Networked] public int raceRosterCount { get; set; }

    // The host's list: known, and whether this player is on it
    public static bool OnRoster(PlayerRef player, out bool known)
    {
        known = false;
        foreach (NetworkPlayer p in All())
        {
            if (p.Object == null || !p.Object.IsValid || p.raceRosterCount <= 0) continue;
            known = true;
            int count = Mathf.Min(p.raceRosterCount, p.raceRoster.Length);
            for (int i = 0; i < count; i++) if (p.raceRoster[i] == player.PlayerId + 1) return true;
            return false;
        }
        return false;
    }

    // The host, at Start game: everyone in the lobby now races
    public void SetRaceRoster(NetworkRunner runner)
    {
        int n = 0;
        foreach (PlayerRef player in runner.ActivePlayers)
        {
            if (n >= raceRoster.Length) break;
            raceRoster.Set(n++, player.PlayerId + 1);
        }
        raceRosterCount = n;
    }

    // Not on the host's list but set up as a runner (the list arrived late): watch instead, once
    bool switchedToWatching;
    void WatchIfNotOnRoster()
    {
        if (switchedToWatching || spectator || Runner == null || Runner.GameMode == GameMode.Single) return;
        if (ActiveScene.Name != CourseScenes.Competition || CompetitionFlow.ResultsShown) return;
        if (OnRoster(Object.StateAuthority, out bool known) || !known) return;
        switchedToWatching = true;
        Debug.Log("NetworkPlayer: not one of the race's runners (came in as it started), watching it instead");
        spectator = true;
        if (RunSession.Active != null) Destroy(RunSession.Active.gameObject);
        BeginSpectating(GetComponent<CameraController>());
        ApplySpectatorLook();
    }

    // This player's object has been in the lobby (a late joiner's has not: it arrives straight in the race)
    bool beenInLobby;
    public bool BeenInLobby => beenInLobby;

    // Imposter mode. The host stores who the imposter is on its own player object when the game starts,
    // and every player stores their own guess at the end of the competition.
    [Networked] public PlayerRef imposter { get; set; }
    [Networked] public PlayerRef imposterGuess { get; set; }
    // Set by the host next to imposter when the first imposter left the race and someone else took over
    // (2026-11-26, the user: the others are not told while racing; the new imposter gets a pop-up)
    [Networked] public NetworkBool imposterTookOver { get; set; }
    [Networked] public bool hasGuessedImposter { get; set; }
    // Secret task mode: the task everyone but the imposter has, set by the host (SecretTasks; 0 = none)
    [Networked] public int secretTask { get; set; }
    // Secret task mode: a caught imposter's guess at the task, set on the imposter's own player
    // (0 = not guessed yet, -1 = ran out of time, otherwise a SecretTasks.Task)
    [Networked] public int secretTaskGuess { get; set; }

    // The host's lobby choices, published on the host's own player so everyone can see them
    [Networked, Capacity(40)] public NetworkArray<int> lobbyGameModePacked => default;
    readonly PackedText lobbyGameModeRead = new PackedText();
    public string lobbyGameMode { get => lobbyGameModeRead.Read(lobbyGameModePacked); set => PackedText.Write(lobbyGameModePacked, value); }
    [Networked, Capacity(24)] public NetworkArray<int> lobbyMapPacked => default;
    readonly PackedText lobbyMapRead = new PackedText();
    public string lobbyMap { get => lobbyMapRead.Read(lobbyMapPacked); set => PackedText.Write(lobbyMapPacked, value); }
    // This player's Unity player id (Unity Cloud), so a host can let the players in its lobby download its private map
    [Networked, Capacity(24)] public NetworkArray<int> cloudIdPacked => default;
    readonly PackedText cloudIdRead = new PackedText();
    public string cloudId { get => cloudIdRead.Read(cloudIdPacked); set => PackedText.Write(cloudIdPacked, value); }
    // Set by the host when the lobby course is on a private map of its own: the host's Unity player id (PrivateMaps)
    [Networked, Capacity(24)] public NetworkArray<int> lobbyMapOwnerPacked => default;
    readonly PackedText lobbyMapOwnerRead = new PackedText();
    public string lobbyMapOwner { get => lobbyMapOwnerRead.Read(lobbyMapOwnerPacked); set => PackedText.Write(lobbyMapOwnerPacked, value); }
    // Set by the other players: the id of the host's private map once their copy is ready, and how far they are (0-100)
    [Networked, Capacity(24)] public NetworkArray<int> privateMapReadyPacked => default;
    readonly PackedText privateMapReadyRead = new PackedText();
    public string privateMapReady { get => privateMapReadyRead.Read(privateMapReadyPacked); set => PackedText.Write(privateMapReadyPacked, value); }
    [Networked] public int privateMapProgress { get; set; }
    // On the host: the size and fingerprint of its private map as it is sent. On the others: the fingerprint of the one
    // they have and can pass on to more players (PrivateMaps, 2026-12-30)
    [Networked, Capacity(5)] public NetworkArray<int> mapPackage => default;
    [Networked] public int mapHeld { get; set; }

    // The host asks a player who has the map to send it to another one, so the host does not send it to everybody
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_PassMapOn(PlayerRef from, PlayerRef to, int fingerprint)
    {
        if (Runner != null && from == Runner.LocalPlayer) PrivateMaps.PassOn(Runner, to, fingerprint);
    }
    // Set by the other players in the lobby: a number made from the host's course once that course has arrived here
    // and its map is on this computer (LobbySettingsUI.CourseKey). The host can only start when everyone has it
    // (2026-11-26, the user). 0 = not yet.
    [Networked] public int lobbyCourseReady { get; set; }
    // The control this player's runner is on its way to in an individual race (AgentMovement.currentKontroll), so a
    // spectator can tell when a moved control is to be shown (MoveControlMode.SpectatorTick)
    [Networked] public int raceLeg { get; set; }
    // The chosen course in compact text form (CourseData.ToLobbyString), so the others can run it even if it is not on their computer
    // CourseData.MaxLobbyChars bytes of UTF-8, packed (PackedText); was four NetworkString<_512>, 8 KB on every player
    [Networked, Capacity(511)] public NetworkArray<int> lobbyCoursePacked => default;
    readonly PackedText lobbyCourseRead = new PackedText();
    public string lobbyCourse => lobbyCourseRead.Read(lobbyCoursePacked);

    public string LobbyCourseText()
    {
        return lobbyCourse;
    }

    // Only writes the ints that changed. Text longer than the room is cut off (the builder stops that).
    public void SetLobbyCourseText(string text)
    {
        PackedText.Write(lobbyCoursePacked, text);
    }
    // The host's lobby settings (HostSettings: TV production, race speed, bears and moves per leg), "" on the others
    [Networked, Capacity(24)] public NetworkArray<int> hostOptionsPacked => default;
    readonly PackedText hostOptionsRead = new PackedText();
    public string hostOptions { get => hostOptionsRead.Read(hostOptionsPacked); set => PackedText.Write(hostOptionsPacked, value); }
    // The player is drawing its route right now (the leaderboard shows the ones who are not done yet)
    [Networked] public NetworkBool drawingNow { get; set; }

    // The Monday relay (MondayRelayLobby). On the host's player: the three relays to vote on (MondayRelayLobby.Encode),
    // how far the lobby has come (MondayRelay.StateVoting ...) and the relay that won (1-3). On every player: its vote (1-3, 0 = none).
    [Networked, Capacity(160)] public NetworkArray<int> mondayChoicesPacked => default;
    readonly PackedText mondayChoicesRead = new PackedText();
    public string mondayChoices { get => mondayChoicesRead.Read(mondayChoicesPacked); set => PackedText.Write(mondayChoicesPacked, value); }
    [Networked] public int mondayState { get; set; }
    [Networked] public int mondayPick { get; set; }
    [Networked] public int mondayVote { get; set; }
    // On the host's player, beside mondayChoices: every relay's map id, TV controls and part of the map (MondayRelayLobby.EncodeExtra)
    [Networked, Capacity(160)] public NetworkArray<int> mondayChoiceExtraPacked => default;
    readonly PackedText mondayChoiceExtraRead = new PackedText();
    public string mondayChoiceExtra { get => mondayChoiceExtraRead.Read(mondayChoiceExtraPacked); set => PackedText.Write(mondayChoiceExtraPacked, value); }
    // Voted lobby changes in the Monday relay (MondayRelayChanges). On the player who suggests a change: the settings
    // (HostSettings.Encode) and a number. On every player: its answer (+key yes, -key no). On the host's player: the
    // last change decided (+key made, -key not) and its votes (yes * 1000 + no).
    [Networked, Capacity(24)] public NetworkArray<int> changeSuggestPacked => default;
    readonly PackedText changeSuggestRead = new PackedText();
    public string changeSuggest { get => changeSuggestRead.Read(changeSuggestPacked); set => PackedText.Write(changeSuggestPacked, value); }
    [Networked] public int changeSuggestId { get; set; }
    [Networked] public int changeAnswer { get; set; }
    [Networked] public int changeResult { get; set; }
    [Networked] public int changeResultVotes { get; set; }

    // A lobby chat message (LobbyChat), sent from the writer's own player to everyone
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_Chat(string text, NetworkBool joinPrevious)
    {
        // joinPrevious: the next part of a long message (LobbyChat sends them in parts)
        LobbyChat.Receive(this, text, joinPrevious);
    }

    // The host kicks a player (2026-11-19, someone went AFK): sent from the host's player to everyone, and the kicked
    // player leaves for the main menu
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_Kick(PlayerRef who)
    {
        if (Runner == null || who != Runner.LocalPlayer) return;
        // The Monday relay has no real host: nobody can be taken out
        if (MondayRelay.InSession(Runner)) return;
        // The reason is shown on the main menu, once it has opened (a message here went with the old page)
        SessionGuard.ShowOnNextPage(ActiveScene.Name == "Lobby" ? PlayerKick.KickedFromLobby : PlayerKick.KickedFromRace);
        SceneLoader.LeaveSession(Runner, "MainMenu", "Leaving");
    }
    // Relays: the host's race clock in game seconds while a leg is under way (RelayClock), so every team's clock
    // shows exactly the same time once its runner is off; negative = no leg under way
    [Networked] public float relayRaceClock { get; set; }
    [Networked] public int relayRaceClockTick { get; set; }
    // The extra game modes the host has turned on in the lobby (ExtraMode flags)
    [Networked] public int lobbyModes { get; set; }
    // Secret task tasks the host has switched off in the lobby (one bit per SecretTasks.Task; 0 = all tasks on)
    [Networked] public int lobbyTasksOff { get; set; }

    // The extra game modes of the competition being played, set by the host on its own player when the game
    // starts (ExtraMode flags + ExtraModes.KnownBit, 0 = not set)
    [Networked] public int competitionModes { get; set; }

    // Bears mode: the bears this player hid (BearMode): x and y on the map, z how big (1 = a normal bear, 2 = twice
    // the reach after saving one on a relay leg, 0 = no bear in that place)
    [Networked, Capacity(BearMode.MaxBears)] public NetworkArray<Vector3> bears => default;

    // Move a control mode: the controls this player moved (0 = no move in that place) and where to (MoveControlMode).
    // Up to three: the host picks how many moves everyone gets (2026-11-19)
    [Networked, Capacity(MoveControlMode.MaxMoves)] public NetworkArray<int> moveControls => default;
    [Networked, Capacity(MoveControlMode.MaxMoves)] public NetworkArray<Vector2> moveTargets => default;

    // Route analysis: this player's drawn routes, simplified (grid cells packed as row * columns + column), where each
    // leg ends in that list, and the time the standard runner would need on each leg (RouteAnalysis)
    [Networked, Capacity(800)] public NetworkArray<int> analysisPoints => default;
    [Networked, Capacity(52)] public NetworkArray<int> analysisLegEnds => default;
    [Networked, Capacity(52)] public NetworkArray<int> analysisLegTimes => default;
    [Networked] public int analysisLegCount { get; set; }
    [Networked] public NetworkBool analysisDone { get; set; }

    // Route choice game: this player's points, right answers, questions answered so far, and when done how many
    // questions there were (RouteChoiceGame)
    [Networked] public int choiceScore { get; set; }
    [Networked] public int choiceRight { get; set; }
    [Networked] public int choiceAnswered { get; set; }
    [Networked] public int choiceQuestions { get; set; }
    [Networked] public NetworkBool choiceDone { get; set; }
    // Run it yourself (3D, RunSession): where the runner is in the 3D world (map metres east, north), the way it
    // faces (degrees from north), its real-life speed, and RunSession.Flag bits (map up, fallen, in the air, loaded)
    // (sent as whole centimetres, and 1/1024 of a degree, which takes less than a float: 2026-12-30. Not as Fusion's
    // Vector2Compressed: some maps have real northings, 6 400 000 m, and that is more than it can hold)
    [Networked] int run3dE { get; set; }
    [Networked] int run3dN { get; set; }
    public Vector2 run3dAt => new Vector2((float)(run3dE / 100.0), (float)(run3dN / 100.0));
    public void SetRun3dAt(double e, double n)
    {
        int ce = (int)Math.Round(e * 100.0), cn = (int)Math.Round(n * 100.0);
        if (run3dE != ce) run3dE = ce;
        if (run3dN != cn) run3dN = cn;
    }
    [Networked] FloatCompressed run3dYawSent { get; set; }
    public float run3dYaw { get => run3dYawSent; set => run3dYawSent = value; }
    [Networked] FloatCompressed run3dSpeedSent { get; set; }
    public float run3dSpeed { get => run3dSpeedSent; set => run3dSpeedSent = value; }
    // The runner this player watches (PlayerId + 1, 0 = nobody): only a runner someone watches tells how it holds its
    // map and head (RunSession.NetTick)
    [Networked] public int run3dWatch { get; set; }
    [Networked] public int run3dFlags { get; set; }
    // For watching a runner after the finish: the head's tilt (degrees, down positive), the leg the map shows and
    // how far it is turned, and how many controls are punched in order (for "Leg 3 of 7")
    [Networked] public float run3dPitch { get; set; }
    [Networked] public int run3dMapLeg { get; set; }
    [Networked] public float run3dMapTurn { get; set; }
    [Networked] public Vector2 run3dMapAt { get; set; }     // the map point in the middle of the sheet (zoomed and dragged)
    [Networked] public float run3dMapSize { get; set; }     // how far the map is zoomed out
    [Networked] public int run3dPunched { get; set; }
    // Night-O: where the runner's dropped lantern is on the ground (map metres)
    [Networked] public Vector2 run3dLampAt { get; set; }
    // Snow (RunSessionSnow, 2026-12-17): snowballs thrown (a count; each new one is drawn by everyone from where it
    // left the hand, map metres east, north and height, with its speed), and the snowballs that hit someone (a count,
    // and the PlayerId of the runner hit)
    [Networked] public int run3dBall { get; set; }
    [Networked] public Vector3 run3dBallFrom { get; set; }
    [Networked] public Vector3 run3dBallSpeed { get; set; }
    [Networked] public int run3dHit { get; set; }
    [Networked] public int run3dHitWho { get; set; }
    // Ice (RunSessionIce, 2026-12-18): the holes this runner broke in the ice this race (map metres east, north), the
    // newest last; kept by everyone until the race ends
    [Networked, Capacity(8)] public NetworkArray<Vector2> run3dHoles => default;
    [Networked] public int run3dHoleCount { get; set; }
    // Per leg (index 1 = start to control 1): the route picked and the points (RouteChoiceGame.WriteLeg / ReadLeg)
    [Networked, Capacity(52)] public NetworkArray<int> choiceLegs => default;

    // Where did you start? (GuessPlaceGame, RunSessionGuess, 2026-12-28). The host's own player leads the game: the
    // stage (round x 8 + GuessPlaceGame.Stage), the map (LobbySettingsUI.CourseKey of its id), the round its place is
    // from, and the place everyone starts at (centimetres, the map's own coordinates) and looks from
    [Networked] public int guessStage { get; set; }
    [Networked] public int guessMap { get; set; }
    [Networked] public int guessSpotRound { get; set; }
    [Networked] public int guessSpotE { get; set; }
    [Networked] public int guessSpotN { get; set; }
    [Networked] public float guessSpotYaw { get; set; }
    // This player: round x 4 + GuessPlaceGame.Mark, the guess (centimetres) with its points and how far off it was, and
    // what the player had when the round began: life, multiplier (of the life the player loses) and total points
    [Networked] public int guessState { get; set; }
    [Networked] public int guessPinE { get; set; }
    [Networked] public int guessPinN { get; set; }
    [Networked] public int guessPoints { get; set; }
    [Networked] public float guessMetres { get; set; }
    [Networked] public int guessLife { get; set; }
    [Networked] public int guessDamage { get; set; }
    [Networked] public int guessTotal { get; set; }
    // Teams (2026-12-30, Anders): the team this player has picked in the lobby (0: none; kept from game to game), the team it plays
    // in now, and the round its pin on the map is from: the team sees it as soon as it is placed. The host's player also has
    // every player's team as it was dealt (PlayerId x 128 + team); each takes its own from there (RunSessionGuess.TakeTeam)
    [Networked] public int guessTeamPick { get; set; }
    [Networked] public int guessTeam { get; set; }
    [Networked] public int guessPinRound { get; set; }
    [Networked, Capacity(100)] public NetworkArray<int> guessTeams => default;

    void ClearModeChoices()
    {
        guessStage = guessMap = guessSpotRound = guessSpotE = guessSpotN = 0;
        guessState = guessPinE = guessPinN = guessPoints = guessLife = guessDamage = guessTotal = 0;
        guessMetres = guessSpotYaw = 0f;
        guessTeam = guessPinRound = 0;
        // (never in the copy of another player: the host may have dealt the teams before this computer was in the race)
        if (Object != null && Object.HasStateAuthority) for (int i = 0; i < guessTeams.Length; i++) if (guessTeams[i] != 0) guessTeams.Set(i, 0);
        analysisDone = false;
        analysisLegCount = 0;
        choiceScore = 0;
        choiceRight = 0;
        choiceAnswered = 0;
        choiceQuestions = 0;
        choiceDone = false;
        for (int i = 0; i < choiceLegs.Length; i++) choiceLegs.Set(i, 0);
        for (int i = 0; i < bears.Length; i++) bears.Set(i, Vector3.zero);
        for (int i = 0; i < moveControls.Length; i++)
        {
            moveControls.Set(i, 0);
            moveTargets.Set(i, Vector2.zero);
        }
    }

    // Sent by a runner who got scared by someone's bear: everyone sees it
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_BearScare(PlayerRef owner, int slot, Vector2 where)
    {
        BearMode.OnScare(owner, slot, where, this);
    }

    // Relays: where this team's runner is, so the other runners can run behind it or hang on to it (PackRunning)
    [Networked] public int relayLeg { get; set; }
    [Networked] public int relayControl { get; set; }
    [Networked] public int hangsOn { get; set; }          // the runner this one hangs on to (PackRunning.LeaderKey)
    // The place on the leaderboard (LeaderboardManager.Standings, 2026-12-27; set by WriteStanding). standPlace: how far
    // the runner has come, the relay leg * 1000 + the controls taken that every team runs. The controls on a fork do not
    // count: nobody passes anybody there, the board is put right at the next control they all have. standSince: the
    // race clock when the runner left that control, or -1 while it is still there (drawing or waiting to start), when
    // its clock as it stands counts.
    [Networked] public int standPlace { get; set; }
    [Networked] public float standSince { get; set; }
    [Networked] public NetworkBool relayRunning { get; set; }
    [Networked] public NetworkBool relayMistake { get; set; }   // the runner is making a mistake right now, shown on the map of a TV production
    [Networked] public NetworkBool relayLost { get; set; }      // the runner is off the plan right now; relayMistake only once it is a real mistake
    // Every real punch on a relay leg, told by the runner's own game (RelayRace.OnControlReached): the count goes up by
    // one and relayPunchedAt is the control punched. The TV shows another player's runner punching only from this,
    // never from being near the control (TvPunchLog, 2026-12-04)
    [Networked] public int relayPunches { get; set; }
    [Networked] public Vector3 relayPunchedAt { get; set; }
    // TV production of a relay with TV controls (TvDirector): what the host puts on TV. 0 = nothing (the race runs at
    // full pace), else TvDirector's number of the TV shot. Everyone slows the race down while something is on.
    [Networked] public int tvShot { get; set; }

    // Relay results, for the statistics between the legs (RelayRace, RelayStats)
    [Networked, Capacity(10)] public NetworkArray<int> relayLegTimes => default;      // seconds on each leg
    [Networked, Capacity(10)] public NetworkArray<int> relayTotals => default;        // team clock after each leg
    [Networked, Capacity(53)] public NetworkArray<int> relaySplits => default;        // team clock leaving the start, at every control and at the finish of relaySplitLeg
    [Networked, Capacity(52)] public NetworkArray<byte> relaySplitVariants => default; // the variant run at every control of relaySplitLeg
    [Networked] public int relaySplitLeg { get; set; }
    [Networked] public int relaySplitCount { get; set; }
    [Networked] public NetworkString<_32> relayRunnerName { get; set; }
    // The runner's physics, sprint speed and technique for the leaderboard: physics * 65536 + (speed + 1) * 256 +
    // technique, 0 = no runner yet (2026-11-16)
    [Networked] public int runnerStats { get; set; }

    // "P85  S90  T70" (physics, sprint speed, technique), or "" before a runner is picked
    public string RunnerStatsText
    {
        get
        {
            int packed = IsValidRunner ? runnerStats : 0;
            if (packed == 0) return "";
            int physics = packed >> 16, speed = ((packed >> 8) & 0xFF) - 1, technique = packed & 0xFF;
            return "P" + physics + "  S" + (speed >= 0 ? speed.ToString() : "-") + "  T" + technique;
        }
    }

    // A new competition: forget the last relay's results
    void ClearRelayResults()
    {
        for (int i = 0; i < relayLegTimes.Length; i++) relayLegTimes.Set(i, 0);
        for (int i = 0; i < relayTotals.Length; i++) relayTotals.Set(i, 0);
        relaySplitCount = 0;
        relaySplitLeg = -1;
        relayRunnerName = "";
    }

    // Sent by the host from the relay statistics screen: everyone starts drawing the next leg
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_RelayStartLeg(int leg)
    {
        // Someone who only watches has no leg to draw
        if (LocalWatches) return;
        if (RelayRace.Active != null)
        {
            RelayRace.Active.OnHostStartsLeg(leg);
        }
    }

    public bool IsValidRunner => this != null && Object != null && Object.IsValid;
    public bool IsLocalRunner => Object != null && Object.IsValid && Object.HasStateAuthority;
    public Vector3 RunnerPosition => transform.position;
    public int RelayLeg => IsValidRunner ? relayLeg : -1;
    public int RelayControl => IsValidRunner ? relayControl : 0;
    public bool RelayRunning => IsValidRunner && relayRunning;
    public int RelayPunches => IsValidRunner ? relayPunches : 0;
    public Vector3 RelayPunchedAt => IsValidRunner ? relayPunchedAt : Vector3.zero;
    public string RunnerLabel
    {
        get
        {
            string label = IsValidRunner ? nickName.ToString() : "";
            return string.IsNullOrWhiteSpace(label) ? "another runner" : label;
        }
    }

    public override void FixedUpdateNetwork()
    {
        if (Object.HasStateAuthority)
        {
            int now = LinkWatch.Beat(Runner);
            if (beat != now) beat = now;
        }
        if (!Object.HasStateAuthority || agentMovement == null)
        {
            return;
        }
        // Looked at twice a second, not every tick: both sides are new strings each time (garbage for the memory
        // clean-up, 2026-11-26)
        if ((int)Runner.Tick % 30 == 0)
        {
            string options = HostSettings.ToPublish;
            if (hostOptions.ToString() != options) hostOptions = options;
        }
        if ((int)Runner.Tick % 30 == 15) WatchIfNotOnRoster();
        if (spectator)
        {
            // Watching: nothing to tell the others about a race of its own
            if (relayLeg != -1) relayLeg = -1;
            if (relayRunning) relayRunning = false;
            if (drawingNow) drawingNow = false;
            return;
        }
        // Still drawing (the others see it on the leaderboard, 2026-11-19)
        ManualPathDrawer drawing = agentMovement.manualPathDrawer;
        bool drawingNowValue = ActiveScene.Name != "Lobby" && drawing != null && drawing.timeToDraw
            && !agentMovement.WaitingForAllPlayersToDraw && !agentMovement.WaitingForAllPlayersToChooseRunner && !CompetitionFlow.ResultsShown;
        if (drawingNow != drawingNowValue) drawingNow = drawingNowValue;
        if (raceLeg != agentMovement.currentKontroll) raceLeg = agentMovement.currentKontroll;
        WriteStanding(drawing);
        float raceClock = RelayClock.ToPublish;
        if (relayRaceClock != raceClock)
        {
            relayRaceClock = raceClock;
            relayRaceClockTick = (int)Runner.Tick;
        }
        Vector3Int stats = agentMovement.RunnerStats;
        int packedStats = stats == Vector3Int.zero ? 0
            : (Mathf.Clamp(stats.x, 0, 255) << 16) | (Mathf.Clamp(stats.y + 1, 0, 255) << 8) | Mathf.Clamp(stats.z, 0, 255);
        if (runnerStats != packedStats) runnerStats = packedStats;
        RelayRace relay = RelayRace.Active;
        if ((relay == null && IndividualRace.Active == null) || ActiveScene.Name == "Lobby")
        {
            relayLeg = -1;
            hangsOn = 0;
            relayRunning = false;
            relayMistake = false;
            relayLost = false;
            tvShot = 0;
            return;
        }
        relayLeg = relay != null ? relay.Leg : 0; // an individual competition is "leg 0" for the replay
        relayControl = agentMovement.currentKontroll;
        hangsOn = TryGetComponent(out PackRunning pack) ? pack.LeaderKey : 0;
        ManualPathDrawer drawer = agentMovement.manualPathDrawer;
        relayRunning = agentMovement.canRunNextSegment && !agentMovement.hasFinished && !agentMovement.relayHold
            && !agentMovement.WaitingForAllPlayersToReachKontroll && !agentMovement.WaitingForAllPlayersToDraw
            && drawer != null && !drawer.timeToDraw;
        bool lost = relayRunning && agentMovement.IsLost;
        relayLost = lost;
        relayMistake = MistakeWorthShowing(lost);
        tvShot = TvDirector.Active != null ? TvDirector.Active.ShotToSend : 0;
    }

    // The "Mistake" label on the map (2026-11-19): only for a real mistake, not every small turn the wrong way that is
    // put right a second later. The runner must have been off the plan for 3 seconds on the screen and 20 seconds of
    // race time, and the label goes as soon as the runner knows where it is again.
    float lostSinceReal = -1f, lostSinceRace;

    bool MistakeWorthShowing(bool lost)
    {
        if (!lost)
        {
            lostSinceReal = -1f;
            return false;
        }
        if (lostSinceReal < 0f)
        {
            lostSinceReal = Time.unscaledTime;
            lostSinceRace = Time.time;
        }
        return Time.unscaledTime - lostSinceReal >= 3f && (Time.time - lostSinceRace) * PackRunning.GameSecondsPerSecond >= 20f;
    }

    public const int StandFinished = 1000000, StandDisqualified = 900000;

    void WriteStanding(ManualPathDrawer drawing)
    {
        int place;
        float since = -1f;
        if (ActiveScene.Name == "Lobby") place = 0;
        else if (raceFinished && raceDisqualified) place = StandDisqualified;
        else if (raceFinished || agentMovement.hasFinished) place = StandFinished;   // ordered by the time at the finish
        else
        {
            RelayRace relay = RelayRace.Active;
            int passed = Mathf.Max(0, agentMovement.currentKontroll - 1);   // currentKontroll is the control it runs to
            if (relay == null || relay.Leg < 0) place = passed;
            // In from a leg: the same place as those already drawing the next one
            else if (relay.Leg < relayTotals.Length && relayTotals[relay.Leg] > 0) place = (relay.Leg + 1) * 1000;
            else place = relay.Leg * 1000 + CommonPassed(relay.Route, passed);

            bool off = agentMovement.canRunNextSegment && !agentMovement.relayHold && drawing != null && !drawing.timeToDraw
                && !agentMovement.WaitingForAllPlayersToReachKontroll && !agentMovement.WaitingForAllPlayersToDraw
                && !agentMovement.WaitingForAllPlayersToChooseRunner;
            if (off)
            {
                since = place == standPlace ? standSince : -1f;
                if (since < 0f && clock != null) since = clock.hourCount * 3600 + clock.minuterCount * 60 + clock.sekundercount;
            }
        }
        if (standPlace != place) standPlace = place;
        if (standSince != since) standSince = since;
    }

    // The race clock that counts among those who have come equally far: when the runner left the last control, or the
    // clock now
    public float StandClock => standSince >= 0f ? standSince : hourCount * 3600 + minuterCount * 60 + secoundCount;

    // The clock to show for this player (leaderboards), in seconds. The player's game tells its running clock twice a
    // second (Clock.SendTime); in between it is counted on here, at the pace it has had.
    int toldSeconds = -1;
    float toldAt, toldPace;
    public int ShownSeconds
    {
        get
        {
            int told = hourCount * 3600 + minuterCount * 60 + secoundCount;
            if (IsLocalRunner) return told;
            float now = Time.unscaledTime, since = now - toldAt;
            if (told != toldSeconds)
            {
                bool runs = toldSeconds >= 0 && told > toldSeconds && since > 0.2f && since < 0.9f;
                toldPace = runs ? Mathf.Min((told - toldSeconds) / since, PackRunning.GameSecondsPerSecond) : 0f;
                toldSeconds = told;
                toldAt = now;
                return told;
            }
            return since < 0.6f && relayRunning ? told + (int)(toldPace * since) : told;
        }
    }

    // How many of the controls that every team runs the runner has passed. index: the last point passed in the team's
    // own route (0 = start)
    public static int CommonPassed(LegRoute route, int index)
    {
        if (route == null || route.commonOrdinal.Count == 0) return index;
        for (int i = Mathf.Min(index, route.commonOrdinal.Count - 1); i >= 0; i--)
            if (route.commonOrdinal[i] >= 0) return route.commonOrdinal[i];
        return 0;
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        PackRegistry.Remove(this);
        if (Local == this) RacePace.Normal();
    }



    void Awake()
    {
        if (!existing.Contains(this)) existing.Add(this);
        agentMovement = GetComponent<AgentMovement>();
        clock = GetComponent<Clock>();
    }
    // Start is called before the first frame update
    void Start()
    {
       
    }

    // ---- Places in the lobby ----
    // Players stand in a row from the host, in the order they came in. When someone leaves, everyone after them moves
    // one step closer to the host, so there is never a gap in the row.

    public static Vector3 LobbySpot(NetworkRunner runner, PlayerRef player)
    {
        int index = 0;
        if (runner != null)
        {
            foreach (PlayerRef other in runner.ActivePlayers)
            {
                if (other.PlayerId < player.PlayerId) index++;
            }
        }
        return new Vector3((index + 1) * 3, 1, 0);
    }

    float nextSpotCheck;

    void Update()
    {
        // Timed for the 3D mode's slow-frame log (RunPerf, 2026-11-26)
        long perfStart = System.Diagnostics.Stopwatch.GetTimestamp();
        UpdateTimed();
        RunPerf.Add(RunPerf.Part.PlayerUpdate, System.Diagnostics.Stopwatch.GetTimestamp() - perfStart);
    }

    void UpdateTimed()
    {
        if (Object == null || !Object.IsValid || !Object.HasStateAuthority || Runner == null) return;
        RacePace.Apply(agentMovement);
        WatchForStuckStart();
        if (Time.unscaledTime < nextSpotCheck) return;
        nextSpotCheck = Time.unscaledTime + 0.5f;
        if (ActiveScene.Name != "Lobby")
        {
            KeepRaceForWatchers();
            return;
        }
        Vector3 spot = LobbySpot(Runner, Runner.LocalPlayer);
        if ((transform.position - spot).sqrMagnitude < 0.01f) return;
        // Someone before us left: step into the free place
        TrailRenderer trail = GetComponent<TrailRenderer>();
        if (trail != null) trail.Clear();
        agentMovement.NetPosition = spot;
        transform.position = spot;
    }

    // A player who joins while the race is on watches it (Spectator), and needs the race's course, which the host put on
    // its player in the lobby. When that host has left during the race (2026-12-17, Anders: the Monday relay, whose
    // first player in is the host and often leaves after running a leg), nobody had the course any more and the watcher
    // waited for it for ever. The new host (Photon's master client) now puts its own copy of the race on its player.
    float nextRaceKeep;

    void KeepRaceForWatchers()
    {
        if (spectator || Runner == null || !Runner.IsSharedModeMasterClient || Runner.GameMode == GameMode.Single) return;
        if (Time.unscaledTime < nextRaceKeep) return;
        nextRaceKeep = Time.unscaledTime + 2f;
        CourseData course = GuessPlaceGame.RaceCourse ?? CourseLibrary.Current;
        if (course == null) return;
        bool courseThere = false, modesThere = false;
        foreach (NetworkPlayer p in All())
        {
            if (p == this || p.Object == null || !p.Object.IsValid) continue;
            if (p.lobbyGameMode.Length > 0 && p.lobbyCourse.Length > 0) courseThere = true;
            if ((p.competitionModes & ExtraModes.KnownBit) != 0) modesThere = true;
        }
        if (!courseThere)
        {
            string text = course.ToLobbyString();
            if (lobbyCourse != text) SetLobbyCourseText(text);
            string mode = gameMode.Length > 0 ? gameMode : GameModes.YourRunners;
            if (lobbyGameMode != mode) lobbyGameMode = mode;
            // A private map (2026-12-18 review): watchers are told so, instead of waiting for it as a shared map for ever
            MapDefinition map = MapDefinition.FindExact(course.mapId);
            string owner = PrivateMaps.IsMine(map) ? CloudCourses.PlayerId : map != null && map.isBorrowed ? "private" : "";
            if (lobbyMapOwner.ToString() != owner) lobbyMapOwner = owner;
        }
        if (!modesThere && (competitionModes & ExtraModes.KnownBit) == 0 && ExtraModes.Known)
            competitionModes = (int)ExtraModes.Active | ExtraModes.KnownBit;
    }

    public override void Render()
    {
        foreach  (var change in changeDetector.DetectChanges(this, out  var previousBuffer, out var currentBUffer))
        {
            switch (change)
            {
                case nameof(nickName):
                    OnNickNameChanged();
                    break;
                case nameof(appearanceIndex):
                    UpdateAppearance();
                    break;
                case nameof(playerColor):
                    UpdateAppearance();
                    break;
                case nameof(spectator):
                    ApplySpectatorLook();
                    break;
                case nameof(standPlace):
                    // Punched, or in: the leaderboard at once (every game sees it here; it was a message to everyone)
                    if (LeaderboardManager.Instance != null) LeaderboardManager.Instance.Refresh();
                    break;
            }
        }

        // I Shared Mode kan ingen peer starta spelet åt de andra, så varje spelare startar sig själv
        // när den ser att alla har valt löpare.
        if (Object.HasStateAuthority && HasChoosenRunner && agentMovement.WaitingForAllPlayersToChooseRunner)
        {
            CheckAllPlayersReady();
        }

        // Samma sak för att rita och för att nå en kontroll. Flaggan för den andra fasen nollställs här,
        // först när alla säkert har hunnit se den, så att ingen spelare missar den.
        if (Object.HasStateAuthority && hasDrawn && agentMovement.WaitingForAllPlayersToDraw && AllPlayers(p => p.hasDrawn))
        {
            hasReachedControl = false;
            RunAfterAllDrawnedLocally();
        }
        if (Object.HasStateAuthority && hasReachedControl && agentMovement.WaitingForAllPlayersToReachKontroll && AllPlayers(p => p.hasReachedControl))
        {
            hasDrawn = false;
            ResetAfterAllReachedLocally();
        }

        // Reports our own finish and, for the host, moves everyone on to the results when the competition is over
        if (Object.HasStateAuthority)
        {
            CompetitionFlow.Tick(this);
        }
    }

    private static bool AllPlayers(Func<NetworkPlayer, bool> condition)
    {
        foreach (var p in NetworkPlayer.All())
        {
            // Spectators, and those who have lost contact, are not waited for
            if (!WaitedFor(p))
            {
                continue;
            }
            if (!condition(p))
            {
                return false;
            }
        }
        return true;
    }

    // The runner's three map sensors (RunnerMap, WhatRunnerAreStandingOn, WhatRunnerSees) count the stones, paths and
    // cliffs round the runner for the mistakes. Only the player's own runner uses them (the scripts on them do nothing
    // for the others), so on the other players' runners they are switched off: the physics engine then does not have
    // to follow what every other runner touches on the map, which is a lot of work on a big map with many players.
    // Since the old mistakes are off (MistakeLogic.UseOldMistakes) there are no map objects to feel at all
    // (GeoJsonSpawner makes none), so the sensors are off on every runner (2026-11-30).
    void SenseTheMapOnlyIfOwn()
    {
        bool own = Object != null && Object.HasStateAuthority && MistakeLogic.UseOldMistakes;
        foreach (Collider2D sensor in GetComponentsInChildren<Collider2D>(true))
        {
            if (sensor.GetComponent<RunnerMapCollision>() == null && sensor.GetComponent<RunnerCollision>() == null) continue;
            if (sensor.enabled != own) sensor.enabled = own;
        }
    }

    public override async void Spawned()
    {
        RunnerVisibility.Remember(this);
        DontDestroyOnLoad(gameObject);
        PackRegistry.Add(this);
        SenseTheMapOnlyIfOwn();

        changeDetector = GetChangeDetector(ChangeDetector.Source.SimulationState);

        Debug.Log($"{Runner.LocalPlayer}: Spawned player {Object.Id} in scene {ActiveScene.Name}");
        TrailRenderer trailRenderer = GetComponent<TrailRenderer>();
        bool isReadyScene = ActiveScene.Name == "Lobby";
        Vector3 spawnPosition;
        if (isReadyScene)
        {
            Runner.SessionInfo.IsOpen = true;

            spawnPosition = LobbySpot(Runner, Runner.LocalPlayer);
            if (Object.HasStateAuthority)
            {
                agentMovement.NetPosition = spawnPosition;
            }

        }
        if (Object.HasStateAuthority)
        {
            // Bara servern ska sätta startpositionen
            transform.position = agentMovement.NetPosition;
            if (isReadyScene)
            {
                Runner.SessionInfo.IsOpen = true;
            }
        }
        else
        {
            // Klienten ska ta emot den från nätverket
            transform.position = agentMovement.NetPosition;
        }  
        Debug.Log("player: " + Runner.LocalPlayer.PlayerId + " position: " + transform.position + "in scene" + ActiveScene.Name);
        CameraController localCamera = GetComponent<CameraController>();
        if (Object.HasStateAuthority)
        {
            Local = this;
            RPC_SetNickName(GameManager.Instance.playerNickName);
            playerColor = PlayerColor.SavedPacked();
            ownedRunners = GameModes.RaceRunnerCount();

            if (isReadyScene)
            {
                beenInLobby = true;
                if (spectator) spectator = false;
            }
            else if (Runner.GameMode != GameMode.Single && ActiveScene.Name == CourseScenes.Competition
                && ((!beenInLobby && SessionRacing.IsRacing(Runner.SessionInfo))
                    || (!OnRoster(Object.StateAuthority, out bool rosterKnown) && rosterKnown)))
            {
                // Joined while the lobby was out racing: watch this race, race the next one. (Playing the competition
                // scene straight from the editor makes a test lobby that is not marked as racing: that one is raced.)
                spectator = true;
            }

            if (isReadyScene)
            {
                StartCoroutine(AlignCameraNextFrame());
                localCamera.cam.enabled = false;
            }
            else if (spectator)
            {
                BeginSpectating(localCamera);
            }
            else
            {
                var agent = GetComponent<AgentMovement>();
                agent.WaitingForAllPlayersToChooseRunner = true;
                HasChoosenRunner = false;
                hasDrawn = false;
                hasReachedControl = false;
                manager = FindObjectOfType<PathfindingManager>(true);

                if (HasRestoredPosition)
                {
                    Vector3 desiredPos = RestoredPosition;
                    transform.position = desiredPos;
                    if (agentMovement != null)
                    {
                        agentMovement.SetInitialPosition(desiredPos);

                        agentMovement.hasFinished = hasFinished;
                        agentMovement.canRunNextSegment = canRunNextSegment;
                        agentMovement.currentTargetIndex = currentTargetIndex;
                        agentMovement.currentKontroll = currentKontroll;
                        agentMovement.path = path;
                        agentMovement.RunnerCollision.shouldMiss = shouldMiss;
                        agentMovement.manualPathDrawer.ThisControll = ThisControll;
                        agentMovement.manualPathDrawer.targetControl = targetControl;
                        agentMovement.manualPathDrawer.isDrawing = isDrawing;
                        agentMovement.manualPathDrawer.timeToDraw = timeToDraw;
                        agentMovement.CamController.FocusOnSegment(
                                 agentMovement.WorldToGridPositionCentered(agentMovement.pathfindingManager.controlPoints[currentKontroll-1].position),
                                 agentMovement.WorldToGridPositionCentered(agentMovement.pathfindingManager.controlPoints[currentKontroll].position)
                        );
                        Debug.Log("currenttagrgetindex "+agentMovement.currentTargetIndex);
                    }
                    Debug.Log($"Spawned local player using RestoredPosition: {desiredPos}");
                }
                else if (manager == null || manager.controlPoints == null || manager.controlPoints.Count == 0)
                {
                    // No course could be loaded (none chosen, or its map is missing): stop here instead of throwing
                    AbortRaceWithoutCourse();
                    return;
                }
                else
                {
                    // Fallback till normalt beteende (startpunkt)
                    transform.position = manager.controlPoints[0].transform.position;
                    if (agentMovement != null)
                    {
                        agentMovement.SetInitialPosition(manager.startPoint);
                    }
                    Debug.Log($"Spawned local player using manager.startPoint: {manager.startPoint}");
                }

                localCamera.cam.enabled = true;
                if(agentMovement.currentKontroll == 1)
                {
                    agentMovement.startView();
                }
                InitAfterSpawn();
            }
               
            Debug.Log("Spawned local player");

            
        }
        else
        {
            localCamera.cam.enabled = false;
            Debug.Log("Spawned remote player");
        }
        if (Object.HasStateAuthority)
        {
            Runner.SetPlayerObject(Object.InputAuthority, Object);
        }

        transform.name = $"P_{Object.Id}";
        trailRenderer.Clear();
        trailRenderer.enabled = true;

        // Ensure only local player sees their own drawing
        LineRenderer lineRenderer = GetComponent<LineRenderer>();
        if (lineRenderer != null)
        {
            lineRenderer.enabled = Object.HasStateAuthority;
        }

        OnNickNameChanged();
        UpdateAppearance();
        ApplySpectatorLook();
    }

    // ---- Watching a race (a player who joined while the lobby was out racing) ----

    readonly List<Renderer> spectatorHiddenRenderers = new List<Renderer>();
    readonly List<Canvas> spectatorHiddenCanvases = new List<Canvas>();

    // A spectator has no runner on the map: its dot, trail and name tag are hidden for everyone, and it is not one of
    // the runners others can run behind (PackRegistry). Shown again when it is back in the lobby.
    void ApplySpectatorLook()
    {
        bool hide = IsValidRunner && spectator;
        if (hide)
        {
            PackRegistry.Remove(this);
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled) continue;
                r.enabled = false;
                spectatorHiddenRenderers.Add(r);
            }
            foreach (Canvas c in GetComponentsInChildren<Canvas>(true))
            {
                if (c == null || !c.enabled) continue;
                c.enabled = false;
                spectatorHiddenCanvases.Add(c);
            }
            return;
        }
        if (spectatorHiddenRenderers.Count == 0 && spectatorHiddenCanvases.Count == 0) return;
        foreach (Renderer r in spectatorHiddenRenderers) if (r != null) r.enabled = true;
        foreach (Canvas c in spectatorHiddenCanvases) if (c != null) c.enabled = true;
        spectatorHiddenRenderers.Clear();
        spectatorHiddenCanvases.Clear();
        if (IsValidRunner) PackRegistry.Add(this);
        TrailRenderer trail = GetComponent<TrailRenderer>();
        if (trail != null) trail.Clear();
    }

    // The local player arrived in the middle of a race: no runner, no drawing; the camera and the watching are
    // set up by Spectator
    void BeginSpectating(CameraController localCamera)
    {
        AgentMovement agent = GetComponent<AgentMovement>();
        manager = FindObjectOfType<PathfindingManager>(true);
        HasChoosenRunner = true;
        hasDrawn = true;
        hasReachedControl = true;
        if (agent != null)
        {
            agent.WaitingForAllPlayersToChooseRunner = false;
            agent.WaitingForAllPlayersToDraw = false;
            agent.WaitingForAllPlayersToReachKontroll = false;
            agent.canRunNextSegment = false;
            if (agent.manualPathDrawer != null)
            {
                agent.manualPathDrawer.timeToDraw = false;
                agent.manualPathDrawer.isDrawing = false;
            }
            // Out of the way: at the start, hidden
            Vector3 at = manager != null && manager.controlPoints != null && manager.controlPoints.Count > 0
                ? manager.controlPoints[0].position : transform.position;
            agent.SetInitialPosition(at);
            transform.position = at;
        }
        if (manager != null && manager.ChooseRunnerPanel != null) manager.ChooseRunnerPanel.SetActive(false);
        // The waiting page (the dimmed map behind "Waiting for the others") is taken away when the race starts, which a
        // spectator never sees: it stayed over the map and made the whole view dark (2026-11-26, Anders)
        GameObject waitScreen = GameObject.FindGameObjectWithTag("WaitingForPlayersToConnect");
        if (waitScreen != null) waitScreen.SetActive(false);
        if (localCamera != null && localCamera.cam != null) localCamera.cam.enabled = true;
        Debug.Log("NetworkPlayer: joined while the lobby is racing, watching this race");
        Spectator.Begin(this);
    }

    // The competition scene has no course to run: say so and go back to where the player started from
    void AbortRaceWithoutCourse()
    {
        Debug.LogError("NetworkPlayer: the competition has no course (none chosen or its map is missing)");
        UIToast.Show("You haven't chosen a course to run. Pick a course and try again.");
        if (Runner == null) return;
        if (Runner.GameMode == GameMode.Single)
        {
            SinglePlayerMenu.EndGame(Runner);
        }
        else if (Runner.IsServer || Runner.IsSharedModeMasterClient)
        {
            Runner.LoadScene("Lobby");
        }
    }

    // A player who never gets a runner (2026-11-19: a new player in their very first game, an Imposter round, sat on
    // the waiting page while everyone else waited for them). Whatever stopped it, after 10 seconds without a runner
    // and without the runner picker the picking is started again, a few times at most.
    float stuckSince = -1f;
    int stuckRetries;

    void WatchForStuckStart()
    {
        if (ActiveScene.Name == "Lobby" || agentMovement == null || manager == null)
        {
            stuckSince = -1f;
            stuckRetries = 0;
            return;
        }
        bool stuck = agentMovement.WaitingForAllPlayersToChooseRunner && !HasChoosenRunner
            && (manager.ChooseRunnerPanel == null || !manager.ChooseRunnerPanel.activeSelf)
            && !RouteAnalysis.On && !RouteChoiceGame.On && !RunnerRules.OpenPacksRound && !CompetitionFlow.ResultsShown;
        if (!stuck)
        {
            stuckSince = -1f;
            return;
        }
        if (stuckSince < 0f)
        {
            stuckSince = Time.unscaledTime;
            return;
        }
        if (Time.unscaledTime - stuckSince < 10f || stuckRetries >= 3) return;
        stuckRetries++;
        stuckSince = Time.unscaledTime;
        string mode = GetSharedGameMode();
        Debug.LogWarning("NetworkPlayer: no runner after 10 s, starting the picking again (" + mode + ")");
        try
        {
            ShowChooseRunnerForMode(mode);
        }
        catch (Exception e)
        {
            Debug.LogError("NetworkPlayer: could not start the picking again: " + e);
        }
    }

    private void InitAfterSpawn()
    {
        Clock clock = GetComponent<Clock>();
        clock.Start();
        CameraController cam = GetComponent<CameraController>();
        cam.Awake();
        // Ensure we have a reference to the PathfindingManager for this peer
        if (manager == null)
        {
            manager = FindObjectOfType<PathfindingManager>(true);
        }

        // Show choose-runner UI for the local player (state authority in Shared Mode).
        // The gameMode is set on the starting player's object and might not have arrived yet on this peer,
        // so wait a few frames for it before deciding. If it's already present, continue immediately.
        string effectiveGameMode = GetSharedGameMode();
        Debug.Log("Shared gameMode: " + effectiveGameMode);

        if (Object.HasStateAuthority && (string.IsNullOrEmpty(effectiveGameMode) || !ExtraModes.Known))
        {
            // Wait for RPC or networked value to arrive (non-blocking)
            StartCoroutine(WaitForGameModeAndShow());
        }
        else
        {
            ShowChooseRunnerForMode(effectiveGameMode);
        }
    }

    // The game mode lives on the player object of whoever started the game, so look at all players
    // instead of only our own copy.
    private static string GetSharedGameMode()
    {
        if (!string.IsNullOrEmpty(SinglePlayerMenu.ChosenGameMode) && Local != null && Local.Runner != null && Local.Runner.GameMode == GameMode.Single)
        {
            return SinglePlayerMenu.ChosenGameMode;
        }
        foreach (var p in NetworkPlayer.All())
        {
            if (p.Object == null || !p.Object.IsValid)
            {
                continue;
            }
            string mode = (p.localGameModeOverride != null) ? p.localGameModeOverride : p.gameMode;
            if (!string.IsNullOrEmpty(mode))
            {
                return mode;
            }
        }
        return null;
    }

    private System.Collections.IEnumerator WaitForGameModeAndShow()
    {
        int attempts = 0;
        string effective = GetSharedGameMode();
        // The extra game modes (bears, route analysis, ...) are shared the same way and may come a moment later
        while ((string.IsNullOrEmpty(effective) || !ExtraModes.Known) && attempts < 180)
        {
            attempts++;
            yield return null; // wait one frame
            effective = GetSharedGameMode();
        }

        ShowChooseRunnerForMode(effective);
    }

    private void ShowChooseRunnerForMode(string effectiveGameMode)
    {
        if (string.IsNullOrWhiteSpace(effectiveGameMode))
        {
            // Default to Your runners when no mode was received in time
            effectiveGameMode = GameModes.YourRunners;
        }

        // Imposter is an extra on top of either runner-choice mode. The intro shows itself only
        // if the host picked an imposter for this competition.
        if (Object.HasStateAuthority)
        {
            ImposterOverlay.ShowRoleIntro();
            // Bears and Move a control: the tools shown while drawing
            GameModeRuntime.StartIfNeeded(this);
        }

        // (Set before any early return, so a mode without runners never keeps an old game's same stats.
        // A relay gets one pair of values per leg.)
        bool sameStats = GameModes.TryGetSameStatsLegs(effectiveGameMode, out List<Vector2Int> sameStatsLegs);
        GameModes.SameStatsLegs = sameStats ? sameStatsLegs : null;
        GameModes.SameStatsSpeeds = sameStats ? GameModes.SameStatsSpeedsOf(effectiveGameMode) : null;
        // Max average overall and "Open packs" (RunnerRules)
        RunnerRules.BeginRound(effectiveGameMode);
        RunnerFilterBar.ClearRules();

        // Route analysis: nobody picks a runner, everyone runs with the same one
        if (Object.HasStateAuthority && ExtraModes.Is(ExtraMode.RouteAnalysis) && RelayRace.Active == null)
        {
            RouteAnalysis.Begin(this);
            return;
        }

        // Route choice game: nobody picks a runner either; the routes are timed with a speed-100 runner
        if (Object.HasStateAuthority && ExtraModes.Is(ExtraMode.RouteChoice) && RelayRace.Active == null)
        {
            RouteChoiceGame.Begin(this);
            return;
        }

        // Run it yourself (3D): nobody picks a runner; the player is the runner
        if (Object.HasStateAuthority && RunSession.On)
        {
            RunSession.Begin(this);
            return;
        }

        // "Open packs": first the packs, then the usual picking among the runners that came out of them
        if (Object.HasStateAuthority && RunnerRules.OpenPacksRound)
        {
            manager.ChooseRunnerPanel.SetActive(false);
            OpenPacks.Begin(RelayRace.Active != null ? RelayRace.Active.Course : null, () =>
            {
                if (this == null || manager == null) return;
                manager.ChooseRunnerPanel.SetActive(true);
                if (RelayRace.Active != null)
                {
                    RelayRace.Active.BeginPicking();
                }
                else
                {
                    // Women and men alike: the runner from the pack is shown whoever it is
                    RunnerFilterBar.BothSexes = true;
                    FindObjectOfType<CardManager>().ShowCards(RunnerRules.Opened);
                    RunnerFilterBar.NotifyAll();
                    if (IndividualRace.Active != null) IndividualRace.Active.ShowPickInfo(manager.ChooseRunnerPanel);
                }
            });
            return;
        }

        // "Same stats": nobody picks a runner (2026-11-15). Everyone runs as themselves, a runner with the player's
        // name and the host's speed and technique; on a women's relay leg a woman with the same values.
        if (Object.HasStateAuthority && sameStats)
        {
            manager.ChooseRunnerPanel.SetActive(false);
            PickSameStatsRunner();
            return;
        }

        if (Object.HasStateAuthority && effectiveGameMode.Contains("Choose a runner"))
        {
            Debug.Log("Choose runner startades");
            manager.ChooseRunnerOf3Mode = true;
            manager.ChooseRunnerPanel.SetActive(true);
        }
        else
        {
            Debug.Log("Choose runner startades inte " + Object.HasStateAuthority + " " + effectiveGameMode);
        }

        if (Object.HasStateAuthority && GameModes.PicksFromCollection(effectiveGameMode))
        {
            manager.YourRunnersMode = true;
            manager.ChooseRunnerPanel.SetActive(true);
        }

        if (Object.HasStateAuthority && effectiveGameMode.Contains("Choose whomever"))
        {
            Debug.Log("Choose whomever you want startades");
            manager.ChooseWhomeverYouWantMode = true;
            manager.ChooseRunnerPanel.SetActive(true);
        }
        else
        {
            Debug.Log("Choose whomever you want startades inte " + Object.HasStateAuthority + " " + effectiveGameMode);
        }

        CardManager cardManager = FindObjectOfType<CardManager>();
        if (manager.ChooseRunnerOf3Mode)
        {
            cardManager.ShowRandomCards(3);
        }
        if (manager.ChooseWhomeverYouWantMode)
        {
            cardManager.ShowAllCards();
        }
        if (manager.YourRunnersMode)
        {
            cardManager.ShowOwnedCards();
        }
        // Relays: one runner per leg, picked one after the other
        if (Object.HasStateAuthority && RelayRace.Active != null)
        {
            RelayRace.Active.BeginPicking();
        }
        // Individual competitions: show how long the course is
        if (Object.HasStateAuthority && IndividualRace.Active != null)
        {
            IndividualRace.Active.ShowPickInfo(manager.ChooseRunnerPanel);
        }
    }
    public void PlayerLeft(PlayerRef player)
    {
        if(player == Object.StateAuthority)
        {
            Runner.Despawn(Object);
        }
    }
    void OnDestroy()
    {
        existing.Remove(this);
        PackRegistry.Remove(this);
        CameraController localCamera = GetComponent<CameraController>();
        if (localCamera != null)
        {
            Destroy(localCamera.cam);
                      
        }
    }

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    public void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // The lobby's shop, My Runners and course builder are loaded on top of the lobby (LobbyVisit); not a new race
        if (mode == LoadSceneMode.Additive) return;
        // The object can be destroyed by another scene-loaded handler earlier in the same call (e.g. when the
        // network session shuts down as the scene changes); Unity then still calls this handler
        if (this == null)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            return;
        }
        if (scene.name == "Lobby")
        {
            // Glöm förra omgångens spelläge så att nästa omgång inte läser ett gammalt värde
            localGameModeOverride = null;
        }
        if (Object == null || !Object.HasStateAuthority)
        {
            return;
        }
        if (scene.name == "Lobby")
        {
            // Back in the lobby: a spectator races from the next race on
            beenInLobby = true;
            if (spectator) spectator = false;
            ApplySpectatorLook();
        }
        Debug.Log($"{Time.time} OnSceneLoaded: {scene.name}");

        if (scene.name != "Lobby")
        {
            // A new competition starts: nobody has finished or guessed yet
            raceFinished = false;
            raceDisqualified = false;
            run3dFlags = 0;
            run3dWatch = 0;
            run3dPunched = 0;
            run3dHoleCount = 0;
            ClearRelayResults();
            hasGuessedImposter = false;
            imposterGuess = PlayerRef.None;
            secretTaskGuess = 0;
            ClearModeChoices();

            InitializeAfterSceneLoad();

            if (Object.HasStateAuthority)
            {
                Spawned();
            }
        }
        else
        {
            if (Object.HasStateAuthority)
            {
                Vector3 spawnPosition = LobbySpot(Runner, Runner.LocalPlayer);
                StartCoroutine(AlignCameraNextFrame());
                gameMode = "";
                HasChoosenRunner = false;
                hasDrawn = false;
                hasReachedControl = false;
                raceFinished = false;
                raceDisqualified = false;
                imposter = PlayerRef.None;
                imposterTookOver = false;
                raceRosterCount = 0;
                switchedToWatching = false;
                imposterGuess = PlayerRef.None;
                hasGuessedImposter = false;
                secretTask = 0;
                secretTaskGuess = 0;
                competitionModes = 0;
                ClearModeChoices();
                agentMovement.NetPosition = spawnPosition;
                Debug.Log("Set spawn position for lobby: " + spawnPosition);
                transform.position = agentMovement.NetPosition;
            } 
        }
    }

    void InitializeAfterSceneLoad()
    {
        Debug.Log("Initilize after scene load körs av " + Local.name + " scen: " + ActiveScene.Name);
        
        CameraController cameraController = GetComponent<CameraController>();
        ManualPathDrawer manualPathDrawer = GetComponent<ManualPathDrawer>();
        MistakeLogic mistakeLogic = GetComponent<MistakeLogic>();
        Clock clock = GetComponent<Clock>();

        agentMovement.Awake();
        cameraController.Awake();
        manualPathDrawer.Awake();
        mistakeLogic.Start();
        agentMovement.Start();

        Debug.Log("Local player fully initialized after scene load");
    }

    private IEnumerator AlignCameraNextFrame()
    {
        // Vänta tills positionen är nätverkssynkad
        yield return null; // 1 frame
        Camera.main.transform.position = new Vector3(
            transform.position.x,
            Camera.main.transform.position.y,
            Camera.main.transform.position.z
        );
    }

    private void OnNickNameChanged()
    {
        Debug.Log($"NickName  changed for player to {nickName} for player {gameObject.name}");
        playerNickName.text = nickName.ToString();
    }

    [Rpc(RpcSources.InputAuthority,  RpcTargets.StateAuthority)]
    public void RPC_SetNickName(string nickName, RpcInfo info = default)
    {
        Debug.Log($"[Rpc] SetNickname {nickName}");
        this.nickName = nickName;
    }

    private void ResetAfterAllReachedLocally()
    {

        if (!Object.HasStateAuthority)
        {
            // Denna spelare tillhör inte denna peer
            return;
        }
        var agent = GetComponent<AgentMovement>();
        
        if (agent == null)
        {
            Debug.LogError($"{name}: AgentMovement saknas!");
            return;
        }



        // Nollställ värden lokalt
        agent.WaitingForAllPlayersToReachKontroll = false;
        agent.canRunNextSegment = false;

        // Relays: every team has finished the leg, so everyone looks at the leg's statistics until the host starts the next one
        if (RelayRace.Active != null)
        {
            RelayRace.Active.OnAllFinishedLeg(agent);
            return;
        }

        // Sätt upp nästa kontroll
        agent.manualPathDrawer.ThisControll = agent.pathfindingManager.controlPoints[agent.currentKontroll-1];
        agent.manualPathDrawer.targetControl = agent.pathfindingManager.controlPoints[agent.currentKontroll];
        agent.manualPathDrawer.timeToDraw = true;
        agent.CamController.FocusOnSegment(
            agent.WorldToGridPositionCentered(agent.pathfindingManager.controlPoints[agent.currentKontroll -1].position),
            agent.WorldToGridPositionCentered(agent.pathfindingManager.controlPoints[agent.currentKontroll].position)
        );

    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    public void RPC_SetHasReachedControl()
    {
        if (clock != null) clock.SendTimeNow(this);
        hasReachedControl = true;
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    public void RPC_SetHasDrawn()
    {
        if (clock != null) clock.SendTimeNow(this);
        hasDrawn = true;
    }

    private void RunAfterAllDrawnedLocally()
    {

        if (!Object.HasStateAuthority)
        {
            // Denna spelare tillhör inte denna peer
            return;
        }
        var agent = GetComponent<AgentMovement>();

        if (agent == null)
        {
            Debug.LogError($"{name}: AgentMovement saknas!");
            return;
        }

        // Move a control: the moved control flies to its new place first, then everyone runs
        if (MoveControlMode.InterceptAllDrawn(agent, ContinueAfterAllDrawn))
        {
            return;
        }
        ContinueAfterAllDrawn();
    }

    private void ContinueAfterAllDrawn()
    {
        var agent = GetComponent<AgentMovement>();
        if (agent == null)
        {
            return;
        }
        agent.canRunNextSegment = true;
        agent.WaitingForAllPlayersToDraw = false;

        // Individual competitions: the first time everyone has drawn, the race starts (for the split times)
        if (IndividualRace.Active != null)
        {
            IndividualRace.Active.OnRaceStart(agent);
        }

        // Relays: the runner may have to wait for the changeover first
        if (RelayRace.Active != null)
        {
            RelayRace.Active.OnAllDrawn(agent);
        }

    }


    // Körs lokalt av spelaren som äger objektet (state authority i Shared Mode).
    // Render() kollar sedan varje frame om alla spelare har valt.
    public void SetHasChoosenRunner()
    {
        if (!Object.HasStateAuthority)
        {
            return;
        }
        HasChoosenRunner = true;

        Debug.Log($"{name} har valt löpare");
    }


    void PickSameStatsRunner()
    {
        string name = nickName.ToString();
        if (string.IsNullOrWhiteSpace(name)) name = GameManager.Instance != null ? GameManager.Instance.playerNickName : "Runner";
        if (RelayRace.Active != null)
        {
            RelayRace.Active.PickSameStatsTeam(name);
        }
        else
        {
            CardData card = GameModes.SameStatsRunner(name, 0, true);
            agentMovement.SetRunner(card);
            relayRunnerName = name;
        }
        SetHasChoosenRunner();
    }

    // "Change runner" on the waiting page: back to picking, as long as the race has not started for us
    public bool UnchooseRunner()
    {
        if (Object == null || !Object.HasStateAuthority || !HasChoosenRunner) return false;
        AgentMovement agent = GetComponent<AgentMovement>();
        if (agent == null || !agent.WaitingForAllPlayersToChooseRunner) return false;
        HasChoosenRunner = false;
        return true;
    }

    private void CheckAllPlayersReady()
    {
        var players = NetworkPlayer.All();
        bool allReady = true;
        foreach (var p in players)
        {
            if (!WaitedFor(p))
            {
                continue;
            }
            if (!p.HasChoosenRunner)
            {
                allReady = false;
                break;
            }
        }

        if (allReady)
        {
            BetMode = false;
            Debug.Log($"är betMOde on {BetMode}");
            if (BetMode)
            {
                foreach (var p in players)
                {
                    Debug.Log(p.name + " TJOHO");
                    p.HasChoosenRunner = false;
                    p.IsInBetMode = true;
                    p.manager.BetOnRunnerPanel.SetActive(true);
                    p.bet = FindObjectOfType<Betting>();
                    p.bet.ShowAllBettingCards();
                }
            }
            else
            {
                Debug.Log("Alla spelare har valt löpare. Spelet kan starta!");
                StartGameLocally();
            }
        }
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    public void RPC_SetHasMadeBet(string playerName)
    {
        HasMadeABet = true;
        IsInBetMode = false;
        BetPlayer = playerName;

        Debug.Log($"{name} har bettat på {BetPlayer}");

        // Efter varje spelare kan vi checka om alla är redo
        CheckAllPlayersHasBet();
    }

    private void CheckAllPlayersHasBet()
    {
        var players = NetworkPlayer.All();
        bool allReady = true;
        Debug.Log("players  antal " + players.Length);
        foreach (var p in players)
        {
            Debug.Log("player " + p.name + " has made bet " + p.HasMadeABet);
            if (!p.HasMadeABet)
            {
                allReady = false;
                break;
            }
        }

        if (allReady)
        {
            Debug.Log("Alla spelare har bettat. Spelet kan starta!");
            StartGameForAllPlayers();
           
        }
    }

    private void StartGameForAllPlayers()
    {
        var players = NetworkPlayer.All();
        Debug.Log("players  antal " + players.Length);
        foreach (var p in players)
        {
            p.HasChoosenRunner = false;
            p.HasMadeABet = false;
            p.RPC_StartGame();
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_StartGame()
    {
        // Denna kod körs på alla peers när alla är redo
        // t.ex. slå på input, starta klocka, låta spelare rita
        if (!Object.HasStateAuthority)
        {
            return;
        }
        StartGameLocally();
    }

    // Every 2D race starts with "Get ready", 3, 2, 1, GO! as in Run it yourself (2026-12-20, Anders). Until GO nothing
    // starts: no clock, no drawing, no runner. Online every computer gets here at the same moment (RPC_StartGame).
    private void StartGameLocally()
    {
        GameObject waitScreen = GameObject.FindGameObjectWithTag("WaitingForPlayersToConnect");
        if (waitScreen != null) waitScreen.SetActive(false);
        if (RunSession.On || RaceCountdown.Busy)
        {
            if (!RaceCountdown.Busy) BeginGameLocally();
            return;
        }
        CountdownLook.Begin(GetComponent<AgentMovement>());
        RaceCountdown.Run(this, BeginGameLocally);
    }

    private void BeginGameLocally()
    {
        var agent = GetComponent<AgentMovement>();
        var drawer = GetComponent<ManualPathDrawer>();
        GameObject WaitScreen = GameObject.FindGameObjectWithTag("WaitingForPlayersToConnect");
        if(WaitScreen  != null)
        {
            WaitScreen.SetActive(false);
        }
        agent.WaitingForAllPlayersToChooseRunner = false;
        CountdownLook.Go();
        if (RelayRace.Active != null)
        {
            RelayRace.Active.StartFirstLeg(agent);
        }
        else if (RouteAnalysis.On)
        {
            // Route analysis: the whole course is drawn first, and nobody runs
            RouteAnalysis.StartDrawing(agent);
        }
        else if (RouteChoiceGame.On)
        {
            // Route choice game: questions on the map, nobody draws or runs
            RouteChoiceGame.Start(agent);
        }
        else if (RunSession.On)
        {
            // Run it yourself: the race is run in the 3D world; the 2D runner stands still
            RunSession.StartRace(agent);
        }
        else
        {
            drawer.timeToDraw = true;
        }
        Debug.Log($"{name}: Spelet startar nu!");
        GameAnalytics.RecordRace("race_started", "players", NetworkPlayer.All().Length);

    }


    public void UpdateAppearance()
    {
        var body = GetComponent<BodyHandler>();
        if (body == null) return;
        if (playerColor > 0) body.ApplyColor(PlayerColor.Unpack(playerColor));
        else body.ApplyAppearance(appearanceIndex);
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    public void RPC_SetAppearance(int index)
    {
        appearanceIndex = index;
    }


    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    public void RPC_ResetTimer()
    {
        secoundCount = 0;
        minuterCount = 0;
        hourCount = 0;
    }
    public void setGameMode(string GameMode)
    {
        // Set on this object (server/state-authority) and broadcast to all peers so clients also know the mode
        gameMode = GameMode;
        try
        {
            RPC_BroadcastGameMode(GameMode);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"Failed to RPC_BroadcastGameMode: {ex}");
        }
    }

    // Local override stored on each peer when server broadcasts the selected game mode
    private string localGameModeOverride = null;

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_BroadcastGameMode(string mode)
    {
        localGameModeOverride = mode;
        Debug.Log($"[RPC] BroadcastGameMode received: {mode} on {name}");
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_SeeResult()
    {
        Clock clock = GetComponent<Clock>();
        clock.finishTime.gameObject.SetActive(false);
        clock.EndScreen.SetActive(false);
        clock.HideMultiPlayerEndScreen();

        ReturnToLobby returnToLobby = FindObjectOfType<ReturnToLobby>();

        if (BetMode == true)
        {
            returnToLobby.SeeBetResult();
        }
        else
        {
            returnToLobby.SeeResultWithoutBet();
        }
    }

    // Sent by the host from its own player: the competition is over, everyone opens the results screen
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_ShowResults(int playedSeconds)
    {
        CompetitionFlow.OnShowResults(playedSeconds);
    }

    // Sent by the host in imposter mode when the guessing is done: everyone plays the reveal
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_RevealImposter()
    {
        CompetitionFlow.OnRevealImposter();
    }
}
