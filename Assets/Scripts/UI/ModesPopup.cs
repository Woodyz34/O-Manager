using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The lobby's "Game mode" window, in two parts (2026-11-19): the game mode (Normal, Imposter, Secret task, Route
// analysis, Route choice game; exactly one), and the extras on top of it (Bears, Move a control; any number, but only
// with Normal, Imposter or Secret task). Looks like ChoicePopup.
public class ModesPopup : MonoBehaviour
{
    static ModesPopup open;

    ExtraMode modes;
    Action<ExtraMode> chosen;
    RectTransform list;
    ExtraMode offered = ExtraModes.LobbyMask;
    string hintText;
    bool readOnly;
    int tasksOff;
    Action<int> tasksChosen;

    // offered: the modes to show (single player only offers the ones that work alone); hint: the line under the heading
    // readOnly: the guests of a lobby look at what the host picked; nothing can be changed.
    // tasksOff / onTasksChosen: the Secret task tasks the host has switched off (see TaskFilterPopup).
    public static void Open(ExtraMode current, Action<ExtraMode> onChosen, ExtraMode? offered = null, string hint = null,
        bool readOnly = false, int tasksOff = 0, Action<int> onTasksChosen = null)
    {
        if (open != null) open.Close();
        GameObject go = new GameObject("Choice: Game mode", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<ModesPopup>();
        open.offered = offered ?? ExtraModes.LobbyMask;
        open.modes = current & open.offered;
        open.chosen = onChosen;
        open.readOnly = readOnly;
        open.tasksOff = tasksOff;
        open.tasksChosen = onTasksChosen;
        open.hintText = hint ?? "Tick as many as you like. Everyone in the lobby plays with them.";
        open.Build();
    }

    void Build()
    {
        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.45f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(Done);

        // Two parts (2026-11-19): the game mode itself (one of them), and the extras that go on top of it
        int tiles = 1, extras = 0;
        foreach (ExtraMode mode in ExtraModes.All)
        {
            if ((offered & mode) == 0 || mode == ExtraMode.RunMass) continue;
            if ((mode & ExtraModes.AddOns) != 0) extras++;
            else tiles++;
        }
        // The time of day (Day or Night-O) is a button on "Run it yourself (3D)" (2026-12-17, Anders: only 3D has it)
        float listHeight = (tiles + extras) * TileStep + HeadingHeight * (1 + (extras > 0 ? 1 : 0));
        // Never taller than the screen (2026-11-19: the Done button fell off the bottom): the list scrolls instead
        float screenHeight = Screen.height / ScreenSettings.FitScale();
        float shown = Mathf.Min(listHeight, Mathf.Max(260f, screenHeight - 60f - 250f));
        float height = 150f + shown + 100f;
        Image card = CourseUI.CardPanel("Card", transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(820, height));
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 12, new RectOffset(36, 36, 30, 30));

        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, "Game mode", 40, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(title, 52);
        TextMeshProUGUI hint = CourseUI.Text("Hint", card.transform, hintText, 21, CourseUI.InkMuted);
        CourseUI.Size(hint, 30);

        list = CourseUI.ScrollList("Modes", card.transform, out ScrollRect scroll);
        CourseUI.Column(list.gameObject, TileGap, new RectOffset(0, shown < listHeight ? 22 : 0, 0, 0));
        CourseUI.Size(scroll.GetComponent<RectTransform>(), shown - TileGap);
        if (shown < listHeight) FastScroll.Add(scroll)?.OnLightCard();
        Fill();

        Button done = CourseUI.Button("Done", card.transform, "Done", CourseUI.ButtonKind.Primary, Done, 24);
        CourseUI.Size(done, 58);
    }

    const float TileHeight = 86f, TileGap = 8f, TileStep = TileHeight + TileGap, HeadingHeight = 34f;

    void Fill()
    {
        foreach (Transform child in list) Destroy(child.gameObject);
        int players = ExtraModes.PlayersInLobby();
        ExtraMode bases = ExtraModes.ImposterKinds | ExtraModes.Alone;
        ExtraMode baseMode = modes & bases;

        // ---- The game mode: exactly one ----
        AddHeading("Game mode");
        HoverTip.Add(AddTile("Normal", "Everyone races to finish first.", baseMode == ExtraMode.None, () =>
        {
            if (!readOnly) modes &= ~bases;
        }), "Pick a runner, draw your route on every leg and watch the race on the map. The first one in wins.");
        foreach (ExtraMode mode in ExtraModes.All)
        {
            if ((offered & mode) == 0 || (mode & ExtraModes.AddOns) != 0) continue;
            if (mode == ExtraMode.RunMass) continue;   // shown as the start choice on "Run it yourself"
            if (mode == ExtraMode.RunYourself)
            {
                AddRunTile(players);
                continue;
            }
            if (mode == ExtraMode.Guess)
            {
                AddGuessTile();
                continue;
            }
            AddModeTile(mode, players, () =>
            {
                bool wasOn = (modes & mode) != 0;
                // Picking another game mode keeps the extras, unless it is played on its own; picking the one that is on
                // goes back to Normal
                if (wasOn) modes &= ~mode;
                else
                {
                    modes = (modes & ~bases) | mode;
                    if ((mode & ExtraModes.Alone) != 0) modes &= ~ExtraModes.AddOns;
                }
                if (mode == ExtraMode.SecretTask && !wasOn && (modes & mode) != 0) OpenTasks();
            });
        }

        // ---- The extras on top: any number, with Normal, Imposter or Secret task ----
        bool anyExtra = false;
        foreach (ExtraMode mode in ExtraModes.All) if ((offered & mode) != 0 && (mode & ExtraModes.AddOns) != 0) anyExtra = true;
        if (anyExtra) AddExtras(players);

        // Night-O only goes with "Run it yourself (3D)" (2026-12-17, Anders: the time of day is chosen on that tile)
        if (!readOnly && (modes & ExtraModes.RunModes) == 0) modes &= ~RunExtras;
        if (!readOnly && (modes & ExtraMode.Guess) == 0)
            modes &= ~((modes & ExtraModes.RunModes) != 0 ? ExtraModes.GuessBits & ~ExtraModes.RunBits : ExtraModes.GuessBits);
    }

    void AddExtras(int players)
    {
        AddHeading("Extras on top of the game mode");
        bool alone = (modes & ExtraModes.Alone) != 0;
        foreach (ExtraMode mode in ExtraModes.All)
        {
            if ((offered & mode) == 0 || (mode & ExtraModes.AddOns) == 0) continue;
            if (alone)
            {
                string why = ExtraModes.Title(modes & ExtraModes.Alone) + " is played without extras";
                if (!readOnly) modes &= ~mode;
                HoverTip.Add(AddTile(ExtraModes.Title(mode), ExtraModes.Short(mode), false, () => UIToast.Show(why, 3f, CourseUI.Ink), true), ExtraModes.Description(mode));
                continue;
            }
            AddModeTile(mode, players, () => modes ^= mode);
        }
    }

    // A tile for one mode: greyed out when it can not be played here (sprint, relay, too few players)
    void AddModeTile(ExtraMode mode, int players, Action toggle)
    {
        string description = ExtraModes.Short(mode);   // (the whole of it on hover, 2026-12-28)
        string notHere = ExtraModes.NotOn(mode, CourseLibrary.Current);
        // The imposter modes need at least 3 players in the lobby (a host alone in single player never sees them)
        if (notHere == null && !readOnly && (offered & ExtraModes.ImposterKinds) == ExtraModes.ImposterKinds)
            notHere = ExtraModes.NotWithPlayers(mode, players);
        if (notHere != null)
        {
            if (!readOnly) modes &= ~mode;
            HoverTip.Add(AddTile(ExtraModes.Title(mode), description, false, () => UIToast.Show(notHere, 3f, CourseUI.Ink), true),
                ExtraModes.Description(mode) + "\n" + notHere + ".");
            return;
        }
        Image tile = AddTile(ExtraModes.Title(mode), description, (modes & mode) != 0, () =>
        {
            if (!readOnly) toggle();
        });
        HoverTip.Add(tile, ExtraModes.Description(mode));
        if (mode == ExtraMode.SecretTask && (modes & mode) != 0)
        {
            // "Tasks" button: the host edits the list, the guests only look at it
            Button tasks = CourseUI.Button("Tasks", tile.transform, readOnly ? "See tasks" : "Tasks", CourseUI.ButtonKind.Primary, OpenTasks, 22);
            CourseUI.Place(tasks.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-24, 0), new Vector2(150, 56));
            Transform label = tile.transform.Find("Text");
            if (label != null) CourseUI.Stretch((RectTransform)label, 86, 190, 8, 8);
        }
    }

    // "Run it yourself (3D)": one game mode (2026-11-19, Anders). Its choices (2026-12-17, Anders: the buttons on the
    // tile looked bad) are in a window of their own, which opens when the mode is picked and from "Options" on the tile:
    // Day / Night, and Mass start / Individual (only in a lobby). The tile's second line says what is chosen.
    void AddRunTile(int players)
    {
        ExtraMode bases = ExtraModes.ImposterKinds | ExtraModes.Alone;
        bool on = (modes & ExtraModes.RunModes) != 0;
        bool massOffered = (offered & ExtraMode.RunMass) != 0;
        string notHere = ExtraModes.NotOn(ExtraMode.RunYourself, CourseLibrary.Current);
        if (notHere != null)
        {
            if (!readOnly) modes &= ~ExtraModes.RunModes;
            HoverTip.Add(AddTile(ExtraModes.Title(ExtraMode.RunYourself), ExtraModes.Short(ExtraMode.RunYourself), false, () => UIToast.Show(notHere, 3f, CourseUI.Ink), true),
                ExtraModes.Description(ExtraMode.RunYourself) + "\n" + notHere + ".");
            return;
        }
        string description = on ? RunChoicesText() : ExtraModes.Short(ExtraMode.RunYourself);
        Image tile = AddTile(ExtraModes.Title(ExtraMode.RunYourself), description, on, () =>
        {
            if (readOnly)
            {
                if (on) OpenRunOptions();
                return;
            }
            if (on)
            {
                modes &= ~(ExtraModes.RunModes | RunExtras | ExtraModes.RunBits);
                return;
            }
            // Mass start is the default online (2026-12-17, Anders)
            modes = (modes & ~(bases | ExtraModes.AddOns | ExtraModes.GuessBits)) | ExtraMode.RunYourself | (massOffered ? ExtraMode.RunMass : ExtraMode.None);
            OpenRunOptions();
        });
        HoverTip.Add(tile, ExtraModes.Description((modes & ExtraMode.RunMass) != 0 ? ExtraMode.RunMass : ExtraMode.RunYourself));
        if (!on) return;
        Button options = CourseUI.Button("Options", tile.transform, readOnly ? "See options" : "Options", CourseUI.ButtonKind.Light, OpenRunOptions, 22);
        CourseUI.Place(options.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-20f, 0), new Vector2(170, 56));
        Transform text = tile.transform.Find("Text");
        if (text != null) CourseUI.Stretch((RectTransform)text, 86, 200, 8, 8);
    }

    // ---- "Where did you start?" (2026-12-28, Anders) ----

    bool GuessAlone => (offered & ExtraMode.RunMass) == 0;    // the single player page

    // Five rounds is all there is until somebody else is in the lobby. guessNoLives: as the window was last built
    bool NoLives => GuessAlone || !GuessPlaceGame.Several;
    bool guessNoLives;
    int guessPlayers;           // in the lobby when the window was built: there can be as many teams
    float choiceHeight = 114f;  // of a row of choices (AddChoices); lower when there are many
    float nextCount;

    void Update()
    {
        // Somebody came or left while the choices are up
        if (Time.unscaledTime < nextCount) return;
        nextCount = Time.unscaledTime + 0.5f;
        if (runWindow == null || runWindow.name != GuessWindow || guessNoLives == NoLives && (NoLives || guessPlayers == ExtraModes.PlayersInLobby())) return;
        int at = runWindow.transform.GetSiblingIndex();     // (the maps may lie on top)
        OpenGuessOptions();
        runWindow.transform.SetSiblingIndex(at);
    }

    const string GuessWindow = "Where did you start options";

    // Its tile, with a window for its choices as "Run it yourself" has
    void AddGuessTile()
    {
        bool on = (modes & ExtraMode.Guess) != 0;
        string description = on ? GuessPlaceGame.Setup.From(modes).Text(NoLives) : ExtraModes.Short(ExtraMode.Guess);
        Image tile = AddTile(ExtraModes.Title(ExtraMode.Guess), description, on, () =>
        {
            if (readOnly)
            {
                if (on) OpenGuessOptions();
                return;
            }
            if (on)
            {
                modes &= ~(ExtraMode.Guess | ExtraModes.GuessBits);
                return;
            }
            modes = (modes & ~(ExtraModes.ImposterKinds | ExtraModes.Alone | ExtraModes.AddOns)) | ExtraMode.Guess;
            // The choices made last on this computer
            modes = GuessPlaceGame.Setup.From((ExtraMode)PlayerPrefs.GetInt(GuessKey, 0)).Into(modes);
            OpenGuessOptions();
        });
        HoverTip.Add(tile, ExtraModes.Description(ExtraMode.Guess));
        if (!on) return;
        Button options = CourseUI.Button("Options", tile.transform, readOnly ? "See options" : "Options", CourseUI.ButtonKind.Light, OpenGuessOptions, 22);
        CourseUI.Place(options.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-20f, 0), new Vector2(170, 56));
        Transform text = tile.transform.Find("Text");
        if (text != null) CourseUI.Stretch((RectTransform)text, 86, 200, 8, 8);
    }

    public static string GuessKey => LocalPrefs.Key("Guess.Picks");

    void OpenGuessOptions()
    {
        if (runWindow != null) Destroy(runWindow);
        runWindow = new GameObject(GuessWindow, typeof(RectTransform));
        guessNoLives = NoLives;
        guessPlayers = ExtraModes.PlayersInLobby();
        RectTransform root = (RectTransform)runWindow.transform;
        root.SetParent(transform, false);
        CourseUI.Stretch(root);
        Image dim = CourseUI.Panel("Dim", root, new Color(0f, 0f, 0f, 0.35f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(CloseRunOptions);

        GuessPlaceGame.Setup s = GuessPlaceGame.Setup.From(modes);
        bool oneMap = s.terrain == GuessPlaceGame.Terrain.Chosen;
        bool knock = !NoLives && s.knock, teams = !NoLives && s.teams > 0;
        // (elimination: its extras where the teams else are)
        int rows = 3 + (NoLives ? 0 : 2) + (oneMap ? 0 : 1) + (teams ? 1 : 0);
        choiceHeight = rows > 6 ? 100f : 114f;
        Image card = CourseUI.CardPanel("Card", root);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900, 60 + 50 + rows * (choiceHeight + 12) + 58 + 12 + (GuessAlone ? 44 + 12 : 0)));
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 12, new RectOffset(40, 40, 30, 30));
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, GuessPlaceGame.Title, 38, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(title, 50);

        void Set(GuessPlaceGame.Setup to)
        {
            modes = to.Into(modes);
            PlayerPrefs.SetInt(GuessKey, (int)(modes & ExtraModes.GuessBits));
            OpenGuessOptions();
        }
        AddChoices(card.transform, "Map", new[] { "Forest", "Sprint", "Both", "Chosen maps" },
            s.terrain == GuessPlaceGame.Terrain.Forest ? 0 : s.terrain == GuessPlaceGame.Terrain.Sprint ? 1 : s.terrain == GuessPlaceGame.Terrain.Both ? 2 : 3,
            oneMap ? PickedText() : "A random map of the game.", i =>
            {
                if (i == 3)
                {
                    OpenGuessMaps();
                    return;
                }
                s.terrain = i == 0 ? GuessPlaceGame.Terrain.Forest : i == 1 ? GuessPlaceGame.Terrain.Sprint : GuessPlaceGame.Terrain.Both;
                Set(s);
            }, 3);
        string[] levels = { "A ring on the map shows about where, and you can run around.", "No ring on the map. You can run around.",
            "You stand still and can only look around.", "One still view. You cannot even look around." };
        AddChoices(card.transform, "Difficulty", new[] { "Easy", "Normal", "Hard", "Extreme" }, (int)s.level, levels[(int)s.level], i =>
        {
            s.level = (GuessPlaceGame.Level)i;
            Set(s);
        });
        if (!NoLives && !knock)
        {
            // (2026-12-30, Anders: teams, with lives and with five rounds)
            AddChoices(card.transform, "Play", new[] { "Everyone for themselves", "In teams" }, teams ? 1 : 0,
                teams ? "You see your team's pins all the time. The one closest to the start counts." : "Every player against all the others.", i =>
                {
                    s.teams = i == 0 ? 0 : 2;
                    Set(s);
                });
            if (teams) AddTeams(card.transform, s, Set);
        }
        if (!NoLives)
            AddChoices(card.transform, "Game", new[] { "Best of 5 rounds", "Lives", "Elimination" }, knock ? 2 : s.fiveRounds ? 0 : 1,
                knock ? "Some guesses to spend, and you see how far off each was. The furthest off go out." : s.fiveRounds ? "The most points after 5 rounds wins." : teams ? "6 000 lives for each team. All but the closest team lose more and more." : "6 000 lives each. Everyone but the closest loses more and more.", i =>
                {
                    s.fiveRounds = i == 0;
                    s.knock = i == 2;
                    if (s.knock)
                    {
                        s.teams = 0;
                        s.time = s.KnockTime;
                    }
                    Set(s);
                });
        if (knock) AddKnockExtras(card.transform, s, Set);
        int[] order = knock ? GuessPlaceGame.Setup.KnockTimes : GuessPlaceGame.Setup.TimesInOrder;
        AddChoices(card.transform, "Time for each round", System.Array.ConvertAll(order, GuessPlaceGame.Setup.TimeName), System.Array.IndexOf(order, knock ? s.KnockTime : s.time),
            NoLives ? "How long you have to guess." : knock ? "It ends sooner when none of those who would go out has a guess left." : "When someone has guessed, the others have 15 seconds.", i =>
            {
                s.time = order[i];
                Set(s);
            });
        if (!oneMap)
            AddChoices(card.transform, "New map", new[] { "Same map all game", "New map every round" }, s.newMaps ? 1 : 0,
                s.newMaps ? "Every round takes a while to load." : "Only the first round takes a while to load.", i =>
                {
                    s.newMaps = i == 1;
                    Set(s);
                });

        if (GuessAlone)
        {
            // Said before one plays (2026-12-29, Anders: which games count was not clear)
            bool counts = GuessBest.Counts(s);
            if (counts)
                CourseUI.Size(CourseUI.Text("Counts", card.transform, "Counts on the leaderboard for " + GuessBest.ListName(s.level, s.terrain), 22, CourseUI.Forest, FontStyles.Bold, TextAlignmentOptions.Center), 44);
            else
            {
                // (2026-12-31: a new map every round is needed too, so one click sets it all)
                Button make = CourseUI.Button("Make it count", card.transform, "Does not count on the leaderboard.  Click to make it count", CourseUI.ButtonKind.Light, () => Set(GuessBest.Counting(s)), 22);
                make.GetComponentInChildren<TextMeshProUGUI>().color = CourseUI.Danger;
                CourseUI.Size(make, 44);
                HoverTip.Add(make, "On the leaderboard " + GuessBest.WhyNot(s));
            }
        }
        RectTransform buttons = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Size(buttons, 58);
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        Button best = CourseUI.Button("Leaderboard", buttons, "Leaderboard", CourseUI.ButtonKind.Secondary, () => GuessLeaderboard.Open(s.level, s.terrain), 24);
        CourseUI.Size(best, 58, 0, 1);
        HoverTip.Add(best, "Who has done best on each level, and every guess they made");
        Button done = CourseUI.Button("Done", buttons, "Done", CourseUI.ButtonKind.Primary, CloseRunOptions, 24);
        CourseUI.Size(done, 58, 0, 1);
    }

    // Elimination: what the host can add to it, each on or off (2026-12-30, Anders)
    void AddKnockExtras(Transform parent, GuessPlaceGame.Setup s, Action<GuessPlaceGame.Setup> set)
    {
        RectTransform block = CourseUI.Rect("Extras", parent);
        RectTransform buttons = ChoiceRow(block, "Extras");
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        void Switch(string name, bool on, string tip, Action flip)
        {
            Button b = CourseUI.Button(name, buttons, name + (on ? ": on" : ": off"), on ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light, () =>
            {
                if (readOnly) return;
                flip();
                set(s);
            }, 23);
            CourseUI.Size(b, ChoiceButton, 0, 1);
            HoverTip.Add(b, tip);
        }
        Switch("Buy guesses", s.buy, "Before each round, without seeing the place, you can buy more guesses. Each one costs a part of your time in that round.", () => s.buy = !s.buy);
        Switch("Bluff", s.bluff, "Once in the game each player can hide their distance from the others for the rest of a round.", () => s.bluff = !s.bluff);
        TextMeshProUGUI small = CourseUI.Text("Note", block, "Buy: more guesses for less time. Bluff: hide your distance, once a game.", 19, CourseUI.InkMuted);
        CourseUI.Size(small, 24);
    }

    // The maps to search among and pick (the button Chosen maps, also when it is chosen already)
    void OpenGuessMaps()
    {
        bool counted = NoLives || GuessPlaceGame.Setup.From(modes).fiveRounds;
        GuessMapPicker.Open(transform, GuessAlone, counted ? GuessPlaceGame.Rounds : 0, GuessPlaceGame.Picked, maps =>
        {
            GuessPlaceGame.Picked = maps;
            GuessPlaceGame.Setup s = GuessPlaceGame.Setup.From(modes);
            s.terrain = GuessPlaceGame.Terrain.Chosen;
            modes = s.Into(modes);
            PlayerPrefs.SetInt(GuessKey, (int)(modes & ExtraModes.GuessBits));
        }, OpenGuessOptions);
    }

    // "Delsjön, Illern and 2 more. Click again to change them."
    string PickedText()
    {
        if (readOnly) return "The maps the host has chosen.";
        List<MapDefinition> maps = GuessPlaceGame.PickedMaps(GuessAlone);
        if (maps.Count == 0) return "No map is chosen yet, so it will be a random one. Click again to choose.";
        string names = maps[0].displayName;
        for (int i = 1; i < maps.Count && i < 3; i++) names += ", " + maps[i].displayName;
        return names + (maps.Count > 3 ? " and " + (maps.Count - 3) + " more" : "") + "."
            + ((NoLives || GuessPlaceGame.Setup.From(modes).fiveRounds) && maps.Count > GuessPlaceGame.Rounds ? " " + GuessPlaceGame.Rounds + " of them are played." : "") + " Click again to change.";
    }

    // A heading, a row of buttons (the chosen one green; again: one that can be clicked also when it is chosen) and a line about the choice
    void AddChoices(Transform parent, string heading, string[] names, int chosenNow, string note, Action<int> set, int again = -1)
    {
        RectTransform block = CourseUI.Rect(heading, parent);
        RectTransform buttons = ChoiceRow(block, heading);
        HorizontalLayoutGroup row = CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0));
        row.childForceExpandWidth = true;
        for (int i = 0; i < names.Length; i++)
        {
            int at = i;
            Button button = CourseUI.Button(names[i], buttons, names[i], i == chosenNow ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light, () =>
            {
                if (!readOnly && (at != chosenNow || at == again)) set(at);
            }, 23);
            CourseUI.Size(button, ChoiceButton, 0, 1);    // (all as wide)
        }
        TextMeshProUGUI small = CourseUI.Text("Note", block, note, 19, CourseUI.InkMuted);
        CourseUI.Size(small, 24);
    }

    float ChoiceButton => choiceHeight - 62f;

    // A heading and room for buttons under it
    RectTransform ChoiceRow(RectTransform block, string heading)
    {
        bool low = choiceHeight < 110f;
        CourseUI.Size(block, choiceHeight);
        CourseUI.Column(block.gameObject, low ? 3 : 5, new RectOffset(0, 0, 0, 0));
        TextMeshProUGUI label = CourseUI.Text("Heading", block, heading, 24, CourseUI.Forest, FontStyles.Bold);
        CourseUI.Size(label, 30);
        RectTransform buttons = CourseUI.Rect("Buttons", block);
        CourseUI.Size(buttons, ChoiceButton);
        return buttons;
    }

    // - 3 teams +
    void AddSteps(Transform buttons, string what, int now, bool less, bool more, Action<int> by)
    {
        void Step(CourseUI.Icon icon, int d, bool can)
        {
            Button b = CourseUI.IconButton(d < 0 ? "Fewer" : "More", buttons, icon, CourseUI.ButtonKind.Light, () =>
            {
                if (!readOnly) by(d);
            }, 20f);
            b.interactable = can;
            CourseUI.Size(b, ChoiceButton, 60);
        }
        Step(CourseUI.Icon.Minus, -1, less);
        CourseUI.Size(CourseUI.Text("Many", buttons, now + " " + what, 25, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center), ChoiceButton, 110);
        Step(CourseUI.Icon.Plus, 1, more);
    }

    // Who makes the teams (2026-12-31, Anders): the lot, the host or everyone themselves
    void AddWhoPicks(Transform buttons, GuessPlaceGame.Setup s, Action<GuessPlaceGame.Setup> set)
    {
        string[] names = { "Random", "Host picks", "Players pick" };
        int now = !s.pickTeams ? 0 : s.hostTeams ? 1 : 2;
        for (int i = 0; i < 3; i++)
        {
            int at = i;
            Button b = CourseUI.Button(names[i], buttons, names[i], i == now ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light, () =>
            {
                if (readOnly || at == now) return;
                s.pickTeams = at > 0;
                s.hostTeams = at == 1;
                set(s);
            }, 22);
            CourseUI.Size(b, ChoiceButton, 0, 1);
        }
    }

    static string WhoPicksNote(GuessPlaceGame.Setup s, bool relay) => !s.pickTeams ? relay ? "The game draws even teams, and who runs which leg." : "The game draws even teams when it starts."
        : s.hostTeams ? "The host puts everybody in a team after Done." + (relay ? " Everybody can pick their own leg." : "")
        : relay ? "Everybody gets a menu to pick a team and a leg in when you press Done." : "Everybody gets a menu to pick a team in when you press Done.";

    // How many teams, from two to as many as there are players, and who picks them (2026-12-30, Anders)
    void AddTeams(Transform parent, GuessPlaceGame.Setup s, Action<GuessPlaceGame.Setup> set)
    {
        int players = ExtraModes.PlayersInLobby(), now = GuessPlaceGame.TeamsFor(s.teams, players);
        RectTransform block = CourseUI.Rect("Teams", parent);
        RectTransform buttons = ChoiceRow(block, "Teams");
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0));
        AddSteps(buttons, "teams", now, now > 2, GuessPlaceGame.TeamsFor(now + 1, players) > now, by =>
        {
            s.teams = GuessPlaceGame.TeamsFor(now + by, players);
            set(s);
        });
        AddWhoPicks(buttons, s, set);
        CourseUI.Size(CourseUI.Text("Note", block, WhoPicksNote(s, false) + "  Now at most " + Mathf.Max(2, players) + " teams.", 19, CourseUI.InkMuted), 24);
    }

    // The relay in 3D (2026-12-31, Anders): the host picks the number of legs, and that gives the teams. Another number of teams can be picked too
    void AddRelayTeams(Transform parent)
    {
        int players = ExtraModes.PlayersInLobby(), legs = RunRelay.LegsIn(modes), teams = RunRelay.TeamsIn(modes);
        void To(ExtraMode now)
        {
            modes = now;
            OpenRunOptions();
        }
        RectTransform block = CourseUI.Rect("Legs", parent);
        RectTransform buttons = ChoiceRow(block, "Legs and teams");
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0));
        AddSteps(buttons, "legs", legs, legs > 2, legs < RunRelay.MostLegs, by => To(RunRelay.WithLegs(modes, legs + by)));
        CourseUI.Size(CourseUI.Rect("Air", buttons), ChoiceButton, 60);
        AddSteps(buttons, "teams", teams, RunRelay.TeamsFor(teams - 1, players, RunRelay.MostLegs) < teams, RunRelay.TeamsFor(teams + 1, players, legs) > teams, by => To(RunRelay.WithTeams(modes, teams + by)));
        CourseUI.Size(CourseUI.Text("Note", block, players + (players == 1 ? " player. " : " players. ") + (players < 2 ? "A relay needs at least 2." : players == teams * legs ? "Everybody runs one leg." : "Some run more than once."), 19, CourseUI.InkMuted), 24);

        GuessPlaceGame.Setup s = GuessPlaceGame.Setup.From(modes);
        RectTransform who = CourseUI.Rect("Who picks", parent);
        RectTransform three = ChoiceRow(who, "Who makes the teams");
        CourseUI.Row(three.gameObject, 12, new RectOffset(0, 0, 0, 0));
        AddWhoPicks(three, s, to => To(to.Into(modes)));
        CourseUI.Size(CourseUI.Text("Note", who, WhoPicksNote(s, true), 19, CourseUI.InkMuted), 24);
    }

    // The settings of "Run it yourself" that sit beside the mode (cleared with it)
    static ExtraMode RunExtras => ExtraModes.Settings;

    // "Day · Mass start"
    string RunChoicesText()
    {
        string text = (modes & ExtraMode.Night) != 0 ? ExtraModes.NightTitle : "Day";
        LampKind lamp = ExtraModes.LampForAll(modes);
        if (lamp != LampKind.None) text += " (" + NightLamps.Name(lamp).ToLowerInvariant() + ")";
        if ((modes & ExtraMode.Night) != 0 && !ExtraModes.HasReflectors(modes)) text += ", no reflectors";
        if ((offered & ExtraMode.Snow) != 0) text += "  ·  " + ((modes & ExtraMode.Snow) != 0 ? "Winter" : "Summer");
        if ((offered & ExtraMode.RunMass) != 0) text += "  ·  " + (RunRelay.In(modes) ? "Relay, " + RunRelay.LegsIn(modes) + " legs, " + RunRelay.TeamsIn(modes) + " teams" : (modes & ExtraMode.RunMass) != 0 ? "Mass start" : "Individual start");
        if (ExtraModes.RunsAsCard(modes)) text += "  ·  " + ExtraModes.CardTitle;
        if (ExtraModes.Beginner(modes)) text += "  ·  " + ExtraModes.BeginnerTitle;
        if (ExtraModes.NearVoice(modes)) text += "  ·  " + ExtraModes.NearVoiceTitle;
        return text + (readOnly ? "" : "  (click Options to change)");
    }

    // ---- The "Run it yourself" window ----

    GameObject runWindow;

    void OpenRunOptions()
    {
        if (runWindow != null) Destroy(runWindow);
        runWindow = new GameObject("Run it yourself options", typeof(RectTransform));
        RectTransform root = (RectTransform)runWindow.transform;
        root.SetParent(transform, false);
        CourseUI.Stretch(root);
        Image dim = CourseUI.Panel("Dim", root, new Color(0f, 0f, 0f, 0.35f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(CloseRunOptions);

        float height = 270 + RunRowCount() * 128 + (LampRow ? 208 : 0);
        Image card = CourseUI.CardPanel("Card", root);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(RunRelay.In(modes) ? 860 : LampRow ? 760 : 640, height));
        // (a relay at night with a lamp has more rows than the screen is high)
        card.rectTransform.localScale = Vector3.one * Mathf.Min(1f, 1040f / height);
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 14, new RectOffset(36, 36, 30, 30));
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, ExtraModes.Title(ExtraMode.RunYourself), 38, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(title, 50);
        TextMeshProUGUI hint = CourseUI.Text("Hint", card.transform, readOnly ? "What the host has picked." : "How the race is run.", 21, CourseUI.InkMuted);
        CourseUI.Size(hint, 30);

        if ((offered & ExtraMode.Night) != 0)
            AddChoiceRow(card.transform, "Time of day", "Day", ExtraModes.NightTitle, (modes & ExtraMode.Night) != 0,
                ExtraModes.NightDescription, night => modes = night ? modes | ExtraMode.Night | ExtraMode.Reflectors : modes & ~ExtraModes.NightBits);
        if (LampRow)
        {
            AddLampRow(card.transform);
            // (2026-12-31, Anders; on when Night-O is picked, as at a real night race)
            bool tape = ExtraModes.HasReflectors(modes);
            AddChoiceRow(card.transform, "Reflectors on the controls", "Off", "On", tape, tape ? ExtraModes.ReflectorsOn : ExtraModes.ReflectorsOff,
                on => modes = on ? modes | ExtraMode.Reflectors : modes & ~ExtraMode.Reflectors);
        }
        AddMoreRunRows(card.transform);
        if ((offered & ExtraMode.RunMass) != 0)
        {
            choiceHeight = 114f;
            int now = RunRelay.In(modes) ? 2 : (modes & ExtraMode.RunMass) != 0 ? 1 : 0;
            string[] notes = { "Everyone in their own world. You see nobody.", "All together in the same world. You see each other.",
                "In teams, one leg each. A course for each leg." };
            AddChoices(card.transform, "Start", new[] { "Individual", "Mass start", "Relay" }, now, notes[now], i =>
            {
                modes = i == 2 ? RunRelay.TurnOn(modes) : (RunRelay.TurnOff(modes) & ~ExtraModes.RunModes) | (i == 1 ? ExtraMode.RunMass : ExtraMode.RunYourself);
                OpenRunOptions();
            });
            if (now == 2) AddRelayTeams(card.transform);
            // Only when the runners are in the same world (2027-01-02, Anders)
            bool near = ExtraModes.NearVoice(modes);
            if (now > 0)
                AddChoiceRow(card.transform, "Voice chat", "Hear everyone", "Only those near", near,
                    near ? ExtraModes.NearVoiceDescription : "Everyone in the game hears each other all the time.",
                    on => modes = ExtraModes.WithNearVoice(modes, on));
        }

        Button done = CourseUI.Button("Done", card.transform, "Done", CourseUI.ButtonKind.Primary, CloseRunOptions, 24);
        CourseUI.Size(done, 58);
    }

    // Night-O (2026-12-28, Anders): which lamp. The host picks one for all or lets everyone choose; alone it is one's own
    bool LampRow => (offered & ExtraMode.Night) != 0 && (modes & ExtraMode.Night) != 0;

    void AddLampRow(Transform card)
    {
        RectTransform block = CourseUI.Rect("Lamp", card);
        CourseUI.Size(block, 194);
        CourseUI.Column(block.gameObject, 8, new RectOffset(0, 0, 0, 0));
        TextMeshProUGUI label = CourseUI.Text("Heading", block, "Lamp", 24, CourseUI.Forest, FontStyles.Bold);
        CourseUI.Size(label, 30);
        bool alone = (offered & ExtraMode.RunMass) == 0;
        LampChooser.Row(block, alone ? NightLamps.Chosen : ExtraModes.LampForAll(modes), !alone, readOnly, 84f, kind =>
        {
            if (alone) NightLamps.Chosen = kind;
            else modes = ExtraModes.WithLamp(modes, kind);
            OpenRunOptions();
        });
        TextMeshProUGUI small = CourseUI.Text("Note", block, alone ? "The lamp you run with. The further to the right, the harder it is." : "Everyone chooses: each runner picks a lamp in the lobby. Or give everyone the same.", 18, CourseUI.InkMuted);
        CourseUI.Size(small, 22);
    }

    int RunRowCount()
    {
        int rows = MoreRunRows();
        if ((offered & ExtraMode.Night) != 0) rows++;
        if (LampRow) rows++;     // the reflectors
        if ((offered & ExtraMode.RunMass) != 0) rows += (RunRelay.In(modes) ? 3 : 1) + ((modes & ExtraMode.RunMass) != 0 ? 1 : 0);   // (the last: the voice chat)
        return rows;
    }

    // How quick, who one runs as, and summer or winter (the snow theme)
    int MoreRunRows() => 2 + ((offered & ExtraMode.Snow) != 0 ? 1 : 0);
    void AddMoreRunRows(Transform card)
    {
        // (2026-12-31, Anders: Normal as before, Beginner slower; online the host's choice for everybody)
        bool alone = (offered & ExtraMode.RunMass) == 0;
        AddChoiceRow(card, "Speed", "Normal", "Beginner", ExtraModes.Beginner(modes),
            ExtraModes.Beginner(modes) ? ExtraModes.BeginnerDescription : alone ? "The usual speed of the game." : "The usual speed of the game, the same for everyone.",
            slow => modes = ExtraModes.WithBeginner(modes, slow));
        AddChoiceRow(card, "Runner", "Yourself", ExtraModes.CardTitle, ExtraModes.RunsAsCard(modes),
            ExtraModes.RunsAsCard(modes) ? "Low technique: map and compass are hard to read." : "Everyone runs equally fast.",
            asCard => modes = asCard ? modes | ExtraMode.RunCard : modes & ~ExtraMode.RunCard);
        if ((offered & ExtraMode.Snow) == 0) return;
        AddChoiceRow(card, "Season", "Summer", "Winter", (modes & ExtraMode.Snow) != 0, ExtraModes.SnowDescription,
            snow => modes = snow ? modes | ExtraMode.Snow : modes & ~ExtraMode.Snow);
    }

    void CloseRunOptions()
    {
        if (runWindow != null) Destroy(runWindow);
        runWindow = null;
        Fill();
    }

    // A heading and two buttons side by side; the chosen one is green
    void AddChoiceRow(Transform parent, string heading, string left, string right, bool rightOn, string note, Action<bool> set)
    {
        RectTransform block = CourseUI.Rect(heading, parent);
        CourseUI.Size(block, 114);
        CourseUI.Column(block.gameObject, 6, new RectOffset(0, 0, 0, 0));
        TextMeshProUGUI label = CourseUI.Text("Heading", block, heading, 24, CourseUI.Forest, FontStyles.Bold);
        CourseUI.Size(label, 30);
        RectTransform buttons = CourseUI.Rect("Buttons", block);
        CourseUI.Size(buttons, 56);
        HorizontalLayoutGroup row = CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0));
        row.childForceExpandWidth = true;
        row.childControlWidth = true;
        foreach (bool side in new[] { false, true })
        {
            bool chosenHere = side == rightOn;
            bool value = side;
            Button button = CourseUI.Button(side ? right : left, buttons, side ? right : left,
                chosenHere ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light, () =>
                {
                    if (readOnly || chosenHere) return;
                    set(value);
                    OpenRunOptions();
                }, 24);
            CourseUI.Size(button, 56, -1, 1);
        }
        TextMeshProUGUI small = CourseUI.Text("Note", block, note, 18, CourseUI.InkMuted);
        CourseUI.Size(small, 22);
    }

    void AddHeading(string text)
    {
        TextMeshProUGUI heading = CourseUI.Text("Heading", list, text, 24, CourseUI.Forest, FontStyles.Bold);
        heading.alignment = TextAlignmentOptions.BottomLeft;
        CourseUI.Size(heading, HeadingHeight - TileGap);
    }

    static readonly Color DisabledTile = new Color(0.55f, 0.55f, 0.52f, 0.55f);
    static readonly Color DisabledInk = new Color(0.25f, 0.27f, 0.25f, 0.55f);

    void OpenTasks()
    {
        TaskFilterPopup.Open(tasksOff, readOnly, off =>
        {
            tasksOff = off;
            tasksChosen?.Invoke(off);
        });
    }

    Image AddTile(string name, string description, bool on, Action click, bool disabled = false)
    {
        Image tile = CourseUI.Panel(name, list, disabled ? DisabledTile : on ? CourseUI.Forest : CourseUI.Soft);
        CourseUI.Size(tile, TileHeight);
        Button button = tile.gameObject.AddComponent<Button>();
        button.targetGraphic = tile;
        ColorBlock colors = button.colors;
        // A greyed-out tile does not light up under the mouse, so it does not look clickable
        colors.highlightedColor = disabled ? Color.white : new Color(0.92f, 0.92f, 0.92f);
        colors.pressedColor = disabled ? Color.white : new Color(0.8f, 0.8f, 0.8f);
        button.colors = colors;
        button.onClick.AddListener(() =>
        {
            click();
            Fill();
        });

        // A tick box on the left
        Image box = CourseUI.Panel("Tick", tile.transform, disabled ? new Color(1f, 1f, 1f, 0.35f) : on ? Color.white : new Color(1f, 1f, 1f, 0.9f));
        CourseUI.Place(box.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(24, 0), new Vector2(40, 40));
        box.raycastTarget = false;
        Outline outline = box.gameObject.AddComponent<Outline>();
        outline.effectColor = on ? new Color(1f, 1f, 1f, 0.6f) : CourseUI.FieldBorder;
        outline.effectDistance = new Vector2(2, -2);
        TextMeshProUGUI tick = CourseUI.Text("Mark", box.transform, on ? "X" : "", 28, CourseUI.Forest, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(tick.rectTransform);

        TextMeshProUGUI text = CourseUI.Text("Text", tile.transform, "", 29, disabled ? DisabledInk : on ? Color.white : CourseUI.Ink);
        CourseUI.Stretch(text.rectTransform, 86, 22, 8, 8);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.richText = true;
        text.raycastTarget = false;
        string muted = disabled ? "<color=#3F443F88>" : on ? "<color=#FFFFFFCC>" : "<color=#5B7563>";
        text.text = "<b>" + name + "</b>\n<size=69%>" + muted + description + "</color></size>";
        return tile;
    }

    void Done()
    {
        if (!readOnly) chosen?.Invoke(modes);
        Close();
    }

    public void Close()
    {
        if (open == this) open = null;
        Destroy(gameObject);
    }
}
