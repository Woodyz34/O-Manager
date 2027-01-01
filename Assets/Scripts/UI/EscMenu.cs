using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// The menu that opens with Esc on every page: resume, settings, back to the main menu and quit the game.
// The host of a running competition can also end it for everyone and take them back to the lobby.
// Online the game keeps running behind the menu (other players are still racing). Alone (single player and the
// weekly/daily contests) the race stands still while the menu is open (GamePause, 2026-11-24).
// Everything one can set is in a window of its own (SettingsWindow, 2026-12-28).
public class EscMenu : MonoBehaviour
{
    const string VolumeKey = "Settings.MasterVolume";

    // Pages that are menus, not a competition
    static readonly string[] MenuScenes = { "MainMenu", "MultiPlayer", "SingelPlayer", "NewCompetition", "Lobby", CourseScenes.Builder };

    // The menu, or the settings that are opened from it
    public static bool IsOpen => SettingsWindow.IsOpen || BanWindow.IsOpen || MenuShown;

    static bool MenuShown => instance != null && instance.root != null && instance.root.activeSelf;

    static EscMenu instance;

    GameObject root;
    TextMeshProUGUI subtitle;
    Button endButton;
    Button kickButton;
    Button mainMenuButton;
    TextMeshProUGUI hostNote;
    float endConfirmUntil = -1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Create()
    {
        AudioListener.volume = SavedVolume();
        if (instance != null)
        {
            return;
        }
        GameObject go = new GameObject("Esc menu");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<EscMenu>();
    }

    static float SavedVolume()
    {
        return Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 1f));
    }

    // The volume of every sound in the game, 0..1 (Settings)
    public static float Volume
    {
        get => AudioListener.volume;
        set
        {
            AudioListener.volume = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(VolumeKey, AudioListener.volume);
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

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        SettingsWindow.Close();
        Close();
    }

    void Update()
    {
        // Alone in a race the game stands still while this menu, or the settings opened from it, is open
        // (2026-11-24, the user)
        GamePause.Check(IsOpen);
        if (!Input.GetKeyDown(KeyCode.Escape))
        {
            return;
        }
        // Escape skips the intro film; the menu is not opened on top of it
        if (ActiveScene.Name == "Intro")
        {
            return;
        }
        // The window for banning a player lies over the settings
        if (BanWindow.CloseOnEscape())
        {
            return;
        }
        if (SettingsWindow.IsOpen)
        {
            SettingsWindow.OnEscape();
            return;
        }
        // Escape closes the full-screen TV view first
        if (!MenuShown && TvViewer.CloseOnEscape())
        {
            return;
        }
        if (MenuShown)
        {
            Close();
            return;
        }
        // The guesses of "Where did you start?" and its leaderboard are closed first
        if (RunSession.CloseLookOnEscape() || GuessResultsView.CloseOnEscape() || GuessLeaderboard.CloseOnEscape())
        {
            return;
        }
        // The voice chat window closes first (VoicePanel)
        if (VoicePanel.CloseOnEscape())
        {
            return;
        }
        // Escape while writing in the chat closes the chat
        if (LobbyChat.CloseOnEscape())
        {
            return;
        }
        // Esc skips the pack opening show, so leave it to that while it plays
        if (FindAnyObjectByType<PackOpening>() != null)
        {
            return;
        }
        Open();
    }

    // Also kept up to date while open: the host can change, or the competition can end behind the menu
    void LateUpdate()
    {
        if (MenuShown)
        {
            Refresh();
        }
    }

    // Made ahead, so the first Esc in a race opens it without a stop
    public static void Prepare()
    {
        if (instance == null || instance.root != null) return;
        instance.Build();
        instance.root.SetActive(false);
    }

    public void Open()
    {
        if (root == null)
        {
            Build();
        }
        endConfirmUntil = -1f;
        root.SetActive(true);
        Cursor.visible = true;
        Refresh();
    }

    public void Close()
    {
        if (root != null)
        {
            root.SetActive(false);
        }
    }

    // ---- What the menu shows ----

    static NetworkRunner ActiveRunner()
    {
        // Fusion's own list of runners: a search for the script type looked through every script in the scene, 20 ms
        // a frame on Fossum (68 000 map objects) while the menu was open (2026-11-26)
        foreach (NetworkRunner runner in NetworkRunner.Instances)
        {
            if (runner != null && runner.IsRunning)
            {
                return runner;
            }
        }
        return null;
    }

    static bool InCompetition(NetworkRunner runner)
    {
        if (runner == null || NetworkPlayer.Local == null)
        {
            return false;
        }
        string scene = ActiveScene.Name;
        foreach (string menu in MenuScenes)
        {
            if (scene == menu)
            {
                return false;
            }
        }
        return true;
    }

    void Refresh()
    {
        NetworkRunner runner = ActiveRunner();
        bool inCompetition = InCompetition(runner);
        bool single = runner != null && runner.GameMode == GameMode.Single;
        // The Monday relay's host is just whoever came first: it can't end the relay for everyone
        bool host = inCompetition && CompetitionFlow.IsHostRunner(runner) && !MondayRelay.InSession(runner);

        endButton.gameObject.SetActive(host);
        if (kickButton != null) kickButton.gameObject.SetActive(runner != null && !single && PlayerKick.Kickable().Count > 0);
        if (host)
        {
            bool confirming = Time.unscaledTime < endConfirmUntil;
            string label = single ? "End the race" : "End competition for everyone";
            CourseUI.SetButtonText(endButton, confirming ? "Sure? Click again" : label);
        }
        // No host to speak of in the Monday relay (2026-11-30, Anders)
        hostNote.gameObject.SetActive(inCompetition && !host && !MondayRelay.InSession(runner));

        mainMenuButton.gameObject.SetActive(ActiveScene.Name != "MainMenu");

        if (inCompetition && !single)
        {
            subtitle.text = "The race keeps running while the menu is open";
        }
        else if (runner != null && !single && ActiveScene.Name == "Lobby")
        {
            subtitle.text = "Going to the main menu leaves the lobby";
        }
        else
        {
            subtitle.text = "";
        }
        subtitle.gameObject.SetActive(subtitle.text.Length > 0);
    }

    // ---- Buttons ----

    void OnSettings()
    {
        Close();
        // Done and Esc go back to this menu
        SettingsWindow.Open(Open);
    }

    void OnEndCompetition()
    {
        NetworkRunner runner = ActiveRunner();
        if (!InCompetition(runner) || !CompetitionFlow.IsHostRunner(runner))
        {
            return;
        }
        // Ending it for everyone is a big step, so the button asks once more
        if (Time.unscaledTime >= endConfirmUntil)
        {
            endConfirmUntil = Time.unscaledTime + 5f;
            return;
        }
        Close();
        // Takes every player back to the lobby (single player: back to the single-player page)
        if (runner.GameMode == GameMode.Single)
        {
            ReturnToLobby.LoadLobby(runner);
            return;
        }
        // Someone is already in: the results page for everyone, with money (2026-12-08, Anders)
        if (!CompetitionFlow.ResultsShown && CompetitionFlow.AnyoneFinished)
        {
            CompetitionFlow.HostEndCompetition(runner);
            return;
        }
        // The loading page first, drawn before the heavy scene change starts (2026-11-26)
        SceneLoader.ShowBusy("Back to the lobby");
        StartCoroutine(EndAfterPage(runner));
    }

    System.Collections.IEnumerator EndAfterPage(NetworkRunner runner)
    {
        yield return null;
        yield return null;
        if (runner != null) ReturnToLobby.LoadLobby(runner);
        // Nothing to load (the host changed, or the game has just ended): the page must not stay up for ever
        yield return null;
        yield return null;
        if (runner == null || !Spawner.SceneLoading) SceneLoader.HideBusy();
    }

    void OnMainMenu()
    {
        Close();
        NetworkRunner runner = ActiveRunner();
        if (runner != null)
        {
            RunSession.Leaving();
            // Leaves the session; in a shared session another player becomes host
            SceneLoader.LeaveSession(runner, "MainMenu");
            return;
        }
        // No network game (course builder, single-player menu): show the loading page on the way
        SceneLoader.Load("MainMenu", "Back to the menu");
    }

    void OnQuit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ---- Building the UI ----

    void Build()
    {
        root = new GameObject("Esc menu canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 250; // above every page, below the short messages at the bottom
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        ScreenSettings.Fit(scaler);

        // A dark veil that also catches clicks, so nothing behind the menu is pressed. Clicking it closes the menu.
        Image veil = CourseUI.Panel("Veil", root.transform, CourseUI.Hex("10241A", 0.6f), false);
        CourseUI.Stretch(veil.rectTransform);
        Button veilButton = veil.gameObject.AddComponent<Button>();
        veilButton.transition = Selectable.Transition.None;
        veilButton.onClick.AddListener(Close);

        Image card = CourseUI.CardPanel("Card", root.transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(620, 0));
        CourseUI.Column(card.gameObject, 18, new RectOffset(48, 48, 40, 40));
        ContentSizeFitter fitter = card.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, "Menu", 48, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Size(title, 60);

        subtitle = CourseUI.Text("Subtitle", card.transform, "", 22, CourseUI.InkMuted, FontStyles.Italic, TextAlignmentOptions.Center);
        CourseUI.Size(subtitle, 30);

        Button resume = CourseUI.Button("Resume", card.transform, "Resume", CourseUI.ButtonKind.Primary, Close, 28);
        CourseUI.Size(resume, 68);

        Button settingsMenu = CourseUI.Button("Settings", card.transform, "Settings", CourseUI.ButtonKind.Light, OnSettings, 26);
        CourseUI.Size(settingsMenu, 68);
        HoverTip.Add(settingsMenu, "Screen, sound, 3D graphics, keys and the lobby's settings.");

        endButton = CourseUI.Button("End competition", card.transform, "End competition for everyone", CourseUI.ButtonKind.Danger, OnEndCompetition, 26);
        CourseUI.Size(endButton, 68);

        // The host takes someone out of the lobby or the race (2026-12-08, Anders: someone went away from the computer)
        kickButton = CourseUI.Button("Kick a player", card.transform, "Kick a player", CourseUI.ButtonKind.Light, () => { Close(); PlayerKick.Pick(); }, 26);
        CourseUI.Size(kickButton, 68);
        HoverTip.Add(kickButton, "Take a player out of the game, for example someone who is away from the keyboard. They go back to the main menu.");

        hostNote = CourseUI.Text("Host note", card.transform, "Only the host can end the competition", 20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);
        CourseUI.Size(hostNote, 26);

        mainMenuButton = CourseUI.Button("Main menu", card.transform, "Back to main menu", CourseUI.ButtonKind.Secondary, OnMainMenu, 26);
        CourseUI.Size(mainMenuButton, 68);

        Button quit = CourseUI.Button("Quit", card.transform, "Quit game", CourseUI.ButtonKind.Light, OnQuit, 26);
        CourseUI.Size(quit, 68);

        HoverTip.Add(resume, "Close this menu and go on playing.");
        HoverTip.Add(endButton, "Stops the competition for all players and takes everyone back to the lobby. Only the host can do it, and you have to confirm.");
        HoverTip.Add(mainMenuButton, "Leave the competition and go back to the main menu. The others carry on without you.");
        HoverTip.Add(quit, "Close the game.");

        TextMeshProUGUI hint = CourseUI.Text("Hint", card.transform, "Esc closes the menu  ·  " + KeyBinds.Text(KeyBinds.Act.Fullscreen) + " switches fullscreen", 18, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);
        CourseUI.Size(hint, 24);

        root.SetActive(false);
    }
}
