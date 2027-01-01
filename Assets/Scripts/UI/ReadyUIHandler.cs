using Fusion;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class ReadyUIHandler : NetworkBehaviour
{
    [Header("UI)")]
    public TextMeshProUGUI buttonReadyText;
    public GameObject buttonReady;
    public TextMeshProUGUI countDownText;

    public MapHandler mapHandler;
    public GameModeHandler gameModeHandler;


    float startingUntil = -1f;

    // Knappar som bara värden ska se: de som öppnar kart- och spelläges-väljaren
    private List<GameObject> hostOnlyButtons = new List<GameObject>();
    private void Awake()
    {
        buttonReady.SetActive(false);
    }
    // Start is called before the first frame update
    void Start()
    {
        
        countDownText.text = "";
        FindHostOnlyButtons();

        
    }

    bool remaking;
    float nextWaitCheck;

    // After a race on an AI course, Start game lays a new AI course with the same kind, length and
    // number of controls (unless the host picked another course in the meantime), shows it to everyone
    // in the lobby for a moment, and then starts.
    async void RemakeAICourseThenStart()
    {
        remaking = true;
        bool ready = false;
        try { ready = await RemakeAICourse(); }
        catch (System.Exception e)
        {
            // Start game used to stay dead until the lobby was left if anything went wrong here
            Debug.LogException(e);
            UIToast.Show("Could not lay a new AI course. Press Start game to run the same course again.");
            AICoursePanel.RacedCourseId = null;
        }
        finally { remaking = false; }
        if (ready && this != null) StartGame();
    }

    // True when the lobby is still there and the race can be started
    async Task<bool> RemakeAICourse()
    {
        // A card with a loading bar and the time left, as in the AI course window: laying a sprint course with
        // barriers can take up to about 50 s, and a plain message that went away after 4 s looked like nothing happened
        CourseGenerator.Progress progress = new CourseGenerator.Progress();
        UIProgressCard card = UIProgressCard.Show("Laying a new AI course with the same length and controls...");
        Task<CourseGenerator.Result> making = AICoursePanel.Remake(progress);
        while (!making.IsCompleted)
        {
            await Task.Yield();
            if (this == null) { card.Close(); return false; }
            card.Set(AICoursePanel.DescribeProgress(progress, out float share), share);
        }
        CourseGenerator.Result result;
        try { result = await making; }
        catch (System.Exception e) { result = new CourseGenerator.Result { error = e.Message }; }
        card.Close();
        if (this == null) return false;
        if (result.course != null) UIToast.Show("New AI course laid. Starting...", 3f, CourseUI.Forest);
        if (result.course != null)
        {
            mapHandler.Select(result.course);
            // Gives the lobby time to send the new course to the other players
            float until = Time.realtimeSinceStartup + 1.2f;
            while (Time.realtimeSinceStartup < until)
            {
                await Task.Yield();
                if (this == null) return false;
            }
        }
        else
        {
            UIToast.Show("Could not lay a new AI course (" + result.error + "). Running the same course again.");
            AICoursePanel.RacedCourseId = null;
        }
        // Everyone needs the new course before the race starts: wait for it a while (StartGame says who is missing)
        float waitUntil = Time.realtimeSinceStartup + 20f;
        PublishCourseNow();
        while (Time.realtimeSinceStartup < waitUntil && LobbySettingsUI.CourseStartProblem(Runner) != null)
        {
            await Task.Yield();
            if (this == null) return false;
        }
        return true;
    }

    void PublishCourseNow(CourseData course = null)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (course == null && mapHandler != null) course = mapHandler.course;
        if (local == null || local.Object == null || !local.Object.IsValid || course == null) return;
        local.SetLobbyCourseText(course.ToLobbyString());
    }

    public void StartGame()
    {
        // The Monday relay starts on the clock (MondayRelayLobby), never from the button
        if (MondayRelay.Active) return;
        TryStartGame(false);
    }

    // The Monday relay (MondayRelayLobby): the relay that won the vote, raced with Your runners and no extra game modes.
    // ignoreMaps: start even if someone still lacks the map (they have had MondayRelay.MapWaitSeconds to get it).
    // Returns true when the race was started.
    public bool StartMondayRelay(CourseData course, bool ignoreMaps)
    {
        if (!IsHost() || course == null) return false;
        if (mapHandler != null) mapHandler.Select(course);
        if (gameModeHandler != null) gameModeHandler.gameMode = GameModes.YourRunners;
        LobbySettingsUI lobbySettings = FindObjectOfType<LobbySettingsUI>();
        if (lobbySettings != null) lobbySettings.modes = ExtraMode.None;
        return TryStartGame(ignoreMaps);
    }

    bool TryStartGame(bool ignoreMaps)
    {
        // Bara värden (master client i Shared Mode) får starta spelet
        if (!IsHost()) return false;
        if (remaking) return false;
        // Already on the way to the race: a second press would load it twice and pick another imposter
        if (Spawner.SceneLoading || Time.unscaledTime < startingUntil) return false;
        LobbySettingsUI lobbySettings = FindObjectOfType<LobbySettingsUI>();
        ExtraMode extraModes = lobbySettings != null ? lobbySettings.modes : ExtraMode.None;
        // The course raced on: the host's, or a stand-in on a random map ("Where did you start?", which needs no course)
        CourseData raceCourse = MondayRelay.Active ? CourseLibrary.Current : GuessPlaceGame.CourseFor(extraModes, CourseLibrary.Current);
        bool standIn = GuessPlaceGame.IsStandIn(raceCourse);
        // No course chosen: tell the host instead of starting a race that can't be set up
        string courseProblem = CourseLibrary.StartProblem(raceCourse);
        if (courseProblem != null)
        {
            UIToast.Show(courseProblem);
            return false;
        }
        // Everyone in the lobby sees the names (the Monday relay only picks courses with names that are allowed)
        string nameProblem = MondayRelay.Active || standIn ? null : RudeNames.StartProblem(raceCourse);
        if (nameProblem != null)
        {
            UIToast.Show(nameProblem, 7f);
            return false;
        }
        // (a relay in 3D keeps its courses: they were picked together)
        if (!standIn && !RunRelay.In(extraModes) && AICoursePanel.ShouldRemake(raceCourse))
        {
            RemakeAICourseThenStart();
            return false;
        }

        // "Your runners": every player needs a runner of their own for every leg of a relay
        string chosenMode = gameModeHandler != null && !string.IsNullOrWhiteSpace(gameModeHandler.gameMode) ? gameModeHandler.gameMode : GameModes.YourRunners;
        // The Monday relay is run by day, like the weekly and daily contests (Night-O, 2026-12-06)
        if (MondayRelay.Active) extraModes &= ~ExtraModes.Settings;
        // Imposter and Secret task are always raced with Same stats
        if ((extraModes & ExtraModes.ImposterKinds) != 0 && !GameModes.IsSameStats(chosenMode))
        {
            chosenMode = SameStatsPopup.LastValuesMode();
            if (gameModeHandler != null) gameModeHandler.gameMode = chosenMode;
        }
        string modeProblem = ExtraModes.CourseProblem(extraModes, raceCourse);
        if (modeProblem != null)
        {
            UIToast.Show(modeProblem);
            return false;
        }
        // The imposter modes (Imposter, Secret task) need at least 3 players
        if ((extraModes & ExtraModes.ImposterKinds) != 0 || CompetitionFlow.IsImposterMode(chosenMode))
        {
            string fewPlayers = ExtraModes.NotWithPlayers(ExtraModes.ImposterKinds, ExtraModes.PlayersInLobby());
            if (fewPlayers != null)
            {
                UIToast.Show("Imposter and Secret task need at least " + ExtraModes.MinImposterPlayers + " players. Wait for more players or choose another game mode.");
                return false;
            }
        }
        string teamProblem = GuessTeamPicker.StartProblem(extraModes);
        if (teamProblem != null)
        {
            UIToast.Show(teamProblem);
            return false;
        }
        string relayProblem = RunRelay.StartProblem(extraModes, raceCourse);
        if (relayProblem != null)
        {
            UIToast.Show(relayProblem, 6f);
            return false;
        }
        if ((extraModes & ExtraMode.SecretTask) != 0)
        {
            string noTask = SecretTasks.StartProblem(CourseLibrary.Current, SecretTasks.HostOff);
            if (noTask != null)
            {
                UIToast.Show(noTask);
                return false;
            }
        }
        // A course on the host's private map: everyone needs their copy of the map before the race can start
        string mapProblem = ignoreMaps ? null : PrivateMaps.StartProblem(raceCourse);
        if (mapProblem != null)
        {
            UIToast.Show(mapProblem);
            return false;
        }
        // Everyone in the lobby must have the course (and its map) before it starts (2026-11-26, the user: a player
        // who had not got the course yet was taken into the race anyway). The course is sent again first, in case the
        // host changed it a moment ago.
        PublishCourseNow(raceCourse);
        // (The Monday relay waits a few minutes at most, then starts without those still missing it: ignoreMaps.
        // Its lobby shows the wait itself, so no toast twice a second.)
        string waitProblem = ignoreMaps ? null : LobbySettingsUI.CourseStartProblem(Runner);
        if (waitProblem != null)
        {
            if (!MondayRelay.Active) UIToast.Show(waitProblem);
            return false;
        }

        // The lobby stays open while it races: a player who joins now watches the race (SessionRacing, Spectator)
        SessionRacing.Set(Runner, true);

        // If no game mode was selected, default to "Your runners"
        string selectedMode = GameModes.YourRunners;
        if (gameModeHandler != null && !string.IsNullOrWhiteSpace(gameModeHandler.gameMode))
        {
            selectedMode = gameModeHandler.gameMode;
        }

        // Ensure the server/state-authority broadcasts the chosen mode to all peers
        var allPlayers = NetworkPlayer.All();
        NetworkPlayer serverPlayer = null;
        foreach (var p in allPlayers)
        {
            if (p.Object != null && p.Object.HasStateAuthority)
            {
                serverPlayer = p;
                break;
            }
        }

        if (serverPlayer != null)
        {
            // set networked field on server and broadcast via RPC
            serverPlayer.gameMode = selectedMode;
            // The extra game modes, for everyone to read when the competition starts
            serverPlayer.competitionModes = (int)extraModes | ExtraModes.KnownBit;
            // Who races: everyone in the lobby now. Anyone who comes in after this watches (Spectator).
            serverPlayer.SetRaceRoster(Runner);
            // Imposter mode: one random player gets the secret job of finishing last.
            // Secret task mode: one random player is the imposter, everyone else gets the same secret task.
            bool secretTaskOn = (extraModes & ExtraMode.SecretTask) != 0;
            bool imposterOn = secretTaskOn || (extraModes & ExtraMode.Imposter) != 0 || CompetitionFlow.IsImposterMode(selectedMode);
            serverPlayer.secretTask = secretTaskOn ? SecretTasks.Pick(CourseLibrary.Current, SecretTasks.HostOff) : 0;
            serverPlayer.imposter = imposterOn
                ? CompetitionFlow.PickRandomPlayer(Runner)
                : PlayerRef.None;
            try { serverPlayer.RPC_BroadcastGameMode(selectedMode); } catch { }
        }
        else
        {
            // fallback: call locally
            if (NetworkPlayer.Local != null)
                NetworkPlayer.Local.setGameMode(selectedMode);
        }

        // Remember the AI course, so the next Start game in this lobby gets a fresh one
        if (!standIn && MapSelectUI.IsAICourse(CourseLibrary.Current)) AICoursePanel.RacedCourseId = CourseLibrary.Current.id;

        // Every course is run in the same scene; CourseLoader sets it up for the course picked in the lobby
        GuessPlaceGame.Starting(raceCourse);
        startingUntil = Time.unscaledTime + 10f;
        Runner.LoadScene(CourseScenes.Competition);
        return true;
    }

    // Update is called once per frame
    void Update()
    {
        // I Shared Mode har varje spelare state authority över sin egen spelare, så det går inte att använda
        // för att avgöra vem som är värd. Kollas varje bildruta så att knappen även följer med om värden byts.
        // The Monday relay: no Start button and no host buttons, the lobby runs on the clock
        bool show = IsHost() && !MondayRelay.Active;
        if (buttonReady.activeSelf != show)
        {
            buttonReady.SetActive(show);
        }
        // Start game looks greyed while someone in the lobby is still getting the course
        if (show && Time.unscaledTime >= nextWaitCheck)
        {
            nextWaitCheck = Time.unscaledTime + 0.5f;
            CanvasGroup group = buttonReady.GetComponent<CanvasGroup>();
            if (group == null) group = buttonReady.AddComponent<CanvasGroup>();
            float alpha = LobbySettingsUI.CourseStartProblem(Runner) != null ? 0.5f : 1f;
            if (group.alpha != alpha) group.alpha = alpha;
        }
        foreach (GameObject button in hostOnlyButtons)
        {
            if (button != null && button.activeSelf != show)
            {
                button.SetActive(show);
            }
        }
    }

    // Hittar knapparna via deras OnClick i scenen (OpenPanel på MapSelectUI respektive GameModeSelect),
    // så att scenen inte behöver kopplas om.
    private void FindHostOnlyButtons()
    {
        foreach (Button button in FindObjectsOfType<Button>(true))
        {
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            {
                UnityEngine.Object target = button.onClick.GetPersistentTarget(i);
                if (button.onClick.GetPersistentMethodName(i) == "OpenPanel" && (target is MapSelectUI || target is GameModeSelect))
                {
                    hostOnlyButtons.Add(button.gameObject);
                    button.gameObject.SetActive(false); // visas först när vi vet att vi är värd
                    break;
                }
            }
        }
    }

    private bool IsHost()
    {
        return Runner != null && (Runner.IsServer || Runner.IsSharedModeMasterClient);
    }

    public void LeaveLobby()
    {
        if (Runner == null)
            return;

        // Kolla om vi är host (server) och om det finns fler än 1 spelare
        if (Runner.IsServer && Runner.ActivePlayers.Count() > 1)
        {
            Debug.Log("Du kan inte lämna servern eftersom andra spelare är anslutna.");
            return; // Stoppa hosten från att lämna
        }

        // Stäng ner nätverks-sessionen och ladda MainMenu när den är stängd
        SceneLoader.LeaveSession(Runner, "MainMenu");
    }

    // "Change color": a colour picker; the colour is saved and used in every game from now on
    public void ChangePlayerOutfit()
    {
        PlayerColorPicker.Open();
    }

}
