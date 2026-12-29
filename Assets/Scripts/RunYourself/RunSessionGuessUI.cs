using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// What "Where did you start?" shows (GuessPlaceGame; the rounds: RunSessionGuess). Sketches approved by Anders 2026-12-28:
//   - Playing: the compass strip and the clock at the top, the round at the top left, everybody's life (or points) at the top
//     right, Back to start at the bottom left, the map small at the bottom right. A left click opens it big, with a
//     long Guess button under it; a click beside it closes it.
//   - After a round: the map with everyone's pins and the start, and a list of points, life and multipliers.
//   - At the end: the places, the prize money and every round on the map again.
public partial class RunSession
{
    static readonly Color GuessDark = new Color(0.13f, 0.19f, 0.17f, 0.86f);
    static readonly Color GuessInk = new Color(1f, 1f, 1f, 0.75f);

    Canvas guessCanvas;
    GameObject guessPlayPage, guessLoadPage, guessSheet, guessResultPage, guessCatcher;
    CompassStrip guessCompass;
    TextMeshProUGUI guessTitle, guessClock, guessSays, guessLoadTitle, guessLoadText, guessMapTip;
    GameObject guessClockBack, guessBackButton;
    GuessMapView guessMap, guessResultMap;
    GuessMapView.Mark myPinMark;
    Button guessButton;
    RectTransform guessList, guessListBox;
    ScrollRect guessListScroll;
    bool guessMapOpen;
    float guessSaysUntil, guessListAt;
    string guessListShown;

    class GuessListRow
    {
        public RectTransform bar;
        public TextMeshProUGUI value, times;
        public GameObject tick;
        public int id;
    }

    readonly List<GuessListRow> guessListRows = new List<GuessListRow>();

    static string Many(int n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture).Replace(",", " ");
    static string Metres(float m) => m < 1000f ? Mathf.RoundToInt(m) + " m" : (m / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km";

    void GuessBuildUI()
    {
        guessCanvas = new GameObject("Where did you start", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
        guessCanvas.transform.SetParent(transform, false);
        guessCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        guessCanvas.sortingOrder = 60;
        own.Add(guessCanvas);
        ScreenSettings.Fit(guessCanvas.GetComponent<CanvasScaler>());

        // ---- Playing ----
        guessPlayPage = Page("Play");
        Transform play = guessPlayPage.transform;
        // Behind everything while the big map is open: a click beside the map closes it
        Image catcher = CourseUI.Panel("Beside the map", play, new Color(0f, 0f, 0f, 0f), false);
        CourseUI.Stretch(catcher.rectTransform);
        Button beside = catcher.gameObject.AddComponent<Button>();
        beside.transition = Selectable.Transition.None;
        beside.onClick.AddListener(() => { if (Time.unscaledTime > guessOpenedAt + 0.25f) OpenGuessMap(false); });
        guessCatcher = catcher.gameObject;

        Image title = Chip("Round", play, new Vector2(0f, 1f), new Vector2(28f, -20f), new Vector2(420f, 58f));
        guessTitle = CourseUI.Text("Text", title.transform, "", 26, Color.white, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Stretch(guessTitle.rectTransform, 24, 16, 0, 0);
        guessTitle.enableWordWrapping = false;

        guessCompass = CompassStrip.Create(play);
        Image clock = Chip("Clock", play, new Vector2(0.5f, 1f), new Vector2(0f, -84f), new Vector2(168f, 58f));
        guessClockBack = clock.gameObject;
        guessClock = CourseUI.Text("Time", clock.transform, "", 36, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(guessClock.rectTransform);

        // Everybody's life or points: a list that can be scrolled when there are many (the mouse is free with the map open)
        Image box = Chip("Players", play, Vector2.one, Vector2.zero, Vector2.one);
        box.raycastTarget = true;
        guessListBox = box.rectTransform;
        guessList = CourseUI.ScrollList("List", box.transform, out guessListScroll);
        CourseUI.Stretch((RectTransform)guessListScroll.transform, 20, 14, 12, 12);
        CourseUI.Column(guessList.gameObject, 4, new RectOffset(0, 12, 0, 0));
        FastScroll.Add(guessListScroll);

        Button back = CourseUI.Button("Back to start", play, "Back to start  <color=#5B7563>" + KeyBinds.Name(KeyBinds.Get(KeyBinds.Act.GuessBack, 0)) + "</color>",
            CourseUI.ButtonKind.Light, GuessBack, 26);
        back.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.94f);
        CourseUI.Place((RectTransform)back.transform, Vector2.zero, Vector2.zero, new Vector2(28f, 28f), new Vector2(300f, 64f));
        guessBackButton = back.gameObject;

        guessMap = GuessMapView.Create(play);
        guessMap.Clicked = PlacePin;
        Image tip = Chip("Tip", guessMap.transform, new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(300f, 38f));
        guessMapTip = CourseUI.Text("Text", tip.transform, "", 19, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(guessMapTip.rectTransform, 10, 10, 0, 0);
        guessMapTip.enableWordWrapping = false;
        // One long button under the whole map, as wide as it is (Anders)
        guessButton = CourseUI.Button("Guess", play, "Guess", CourseUI.ButtonKind.Primary, () => { if (guessHasPin) SendGuess(); }, 32);
        CourseUI.Place((RectTransform)guessButton.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 24f), new Vector2(1216f, 74f));

        // (over the big map: "... has guessed! 15 seconds left" must be seen while one places the pin)
        guessSays = CourseUI.Text("Says", play, "", 40, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(guessSays.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -160f), new Vector2(1100f, 110f));
        TextEdge.Add(guessSays, 4f);

        Image sheet = CourseUI.Panel("Going back", play, new Color(0.11f, 0.16f, 0.13f), false);
        CourseUI.Stretch(sheet.rectTransform);
        TextMeshProUGUI going = CourseUI.Text("Text", sheet.transform, "Back to the start", 46, new Color(0.96f, 0.94f, 0.86f), FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(going.rectTransform);
        guessSheet = sheet.gameObject;
        guessSheet.SetActive(false);

        // ---- Loading ----
        guessLoadPage = Page("Loading");
        Image load = guessLoadPage.AddComponent<Image>();
        load.color = new Color(0.11f, 0.16f, 0.13f);
        guessLoadTitle = CourseUI.Text("Title", load.transform, "", 64, new Color(0.96f, 0.94f, 0.86f), FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(guessLoadTitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 110f), new Vector2(1500f, 90f));
        guessLoadText = CourseUI.Text("Text", load.transform, "", 32, new Color(0.96f, 0.94f, 0.86f, 0.8f), FontStyles.Normal, TextAlignmentOptions.Center);
        CourseUI.Place(guessLoadText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(1500f, 60f));
        LoadingSpinner.Add(load.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -90f), 40f, 14f, new Color(0.96f, 0.94f, 0.86f));

        guessPlayPage.SetActive(false);
        OpenGuessMap(false);
        JackpotShow.Prepare();
    }

    GameObject Page(string name)
    {
        RectTransform page = CourseUI.Rect(name, guessCanvas.transform);
        CourseUI.Stretch(page);
        return page.gameObject;
    }

    static Image Chip(string name, Transform parent, Vector2 corner, Vector2 at, Vector2 size)
    {
        Image chip = CourseUI.Panel(name, parent, GuessDark);
        chip.raycastTarget = false;
        CourseUI.Place(chip.rectTransform, corner, corner, at, size);
        return chip;
    }

    string RoundName => "Round " + Mathf.Max(1, guessRound) + (guessLives ? "" : " of " + GuessPlaceGame.Rounds);

    // ---- Loading ----

    void ShowGuessLoading(string text)
    {
        guessPlayPage.SetActive(false);
        guessLoadPage.SetActive(true);
        guessLoadTitle.text = guessRound > 0 ? RoundName : GuessPlaceGame.Title;
        guessLoadText.text = text;
    }

    // Built here, not yet everywhere
    void GuessWaiting()
    {
        CountMarks(GuessPlaceGame.Mark.Ready, out int ready, out int all);
        string text = all > 1 ? "Waiting for the others (" + ready + " of " + all + " ready)" : "";
        if (guessLoadText.text != text) guessLoadText.text = text;
    }

    void CloseGuessPages()
    {
        if (guessResultPage != null) Destroy(guessResultPage);
        guessResultPage = null;
        guessResultMap = null;
    }

    // ---- Playing ----

    void ShowGuessPlay()
    {
        guessLoadPage.SetActive(false);
        guessPlayPage.SetActive(true);
        guessTitle.text = RoundName + "  <color=#FFFFFFB0><size=88%>" + mapDef.displayName + "</size></color>"
            + (Online ? "" : "\n<size=80%><color=#FFFFFFB0>" + Many(myTotal) + " points</color></size>");
        ((RectTransform)guessTitle.transform.parent).sizeDelta = new Vector2(420f, Online ? 58f : 86f);
        guessBackButton.SetActive(GuessMoves);
        guessClockBack.SetActive(false);
        guessMap.ClearMarks();
        guessMapOpen = false;
        guessMapView = Vector3.zero;
        myPinMark = null;
        if (guessSetup.level == GuessPlaceGame.Level.Easy)
        {
            GuessPlaceGame.Ring(mapDef, lead.Spot, guessRound, out CoursePoint middle, out double radius);
            guessMap.AddRing(middle, radius, new Color(0.72f, 0.05f, 0.5f));
        }
        OpenGuessMap(false);
        guessListShown = null;
        if (watchOnly) GuessSay("You joined while the game was on: you play from the next game", 6f);
        else if (!GuessIn) GuessSay("You are out. You can watch the others' guesses after every round", 6f);
        else GuessSay(GuessMoves ? "Where did you start?" : GuessLooks ? "Where are you? You can only look around" : "Where is this? You look the way the compass says", 4f);
    }

    void GuessSay(string text, float seconds = 3.5f)
    {
        guessSays.text = text;
        guessSaysUntil = Time.unscaledTime + seconds;
    }

    float guessOpenedAt;
    Vector3 guessMapView;       // how the big map was last seen (GuessMapView.View)

    // The mouse is over the list of players (with a still view it is free also while the map is small): that click is the list's
    bool OverGuessList() => Cursor.lockState != CursorLockMode.Locked && Input.GetMouseButtonDown(0) && guessListBox.gameObject.activeSelf
        && RectTransformUtility.RectangleContainsScreenPoint(guessListBox, Input.mousePosition);

    void OpenGuessMap(bool open)
    {
        bool wasOpen = guessMapOpen;
        guessMapOpen = open;
        guessOpenedAt = Time.unscaledTime;
        guessCatcher.SetActive(open);
        guessMap.interactive = open;
        bool canGuess = open && !guessDone;
        // Zoomed in on a place: it is still there when the map is opened again
        if (!open && wasOpen) guessMapView = guessMap.View;
        guessButton.gameObject.SetActive(canGuess);
        if (open)
        {
            guessMap.IgnoreClicks(0.25f);
            // From under the clock down to the button
            guessMap.Frame(new Vector2(1f, 0f), new Vector2(-28f, canGuess ? 110f : 24f), new Vector2(1216f, canGuess ? 816f : 902f));
            Tip(guessHasPin || guessDone ? null : "Click the map: place your pin", 340f);
            guessButton.interactable = guessHasPin;
        }
        else
        {
            guessMap.Frame(new Vector2(1f, 0f), new Vector2(-28f, 28f), new Vector2(340f, 390f));
            Tip(KeyBinds.Name(KeyBinds.Get(KeyBinds.Act.GuessMap, 0)) == "Left mouse" ? "Left click: open the map" : KeyBinds.Name(KeyBinds.Get(KeyBinds.Act.GuessMap, 0)) + ": open the map", 270f);
        }
        if (open && guessMapView.z > 0f) guessMap.View = guessMapView;
        else guessMap.FitWhole();
        LayGuessList();
    }

    void Tip(string text, float width)
    {
        RectTransform chip = (RectTransform)guessMapTip.transform.parent;
        chip.gameObject.SetActive(text != null);
        if (text == null) return;
        guessMapTip.text = text;
        chip.sizeDelta = new Vector2(width, 38f);
    }

    void ShowMyPin()
    {
        if (myPinMark == null) myPinMark = guessMap.AddPin(guessPin, TrackColour(), false, null, 50f);
        else guessMap.Move(myPinMark, guessPin);
        guessButton.interactable = true;
        Tip(null, 0f);
    }

    // Every frame while playing
    void GuessPlayUI()
    {
        guessCompass.Set(player.yaw);
        bool timed = guessLeft < float.MaxValue;
        if (guessClockBack.activeSelf != timed) guessClockBack.SetActive(timed);
        if (timed)
        {
            int s = Mathf.CeilToInt(guessLeft);
            string text = s / 60 + ":" + (s % 60).ToString("00");
            if (guessClock.text != text)
            {
                guessClock.text = text;
                guessClock.color = s <= 15 ? new Color(1f, 0.62f, 0.4f) : Color.white;
            }
        }
        if (guessDone && GuessIn && Time.unscaledTime > guessSaysUntil)
        {
            CountMarks(GuessPlaceGame.Mark.NoGuess, out int done, out int all);
            string text = done < all ? "Waiting for the others (" + done + " of " + all + " have guessed)" : "";
            if (guessSays.text != text) guessSays.text = text;
        }
        else if (Time.unscaledTime > guessSaysUntil && guessSays.text.Length > 0) guessSays.text = "";
        if (Time.unscaledTime >= guessListAt)
        {
            guessListAt = Time.unscaledTime + 0.25f;
            FillGuessList();
        }
    }

    const float GuessRowHeight = 36f;

    // At the top right; beside the big map (which would cover it) down the left side, with room for more
    void LayGuessList()
    {
        int rows = guessListRows.Count;
        guessListBox.gameObject.SetActive(rows > 1);
        if (rows <= 1) return;
        float want = rows * (GuessRowHeight + 4f) + 22f;
        if (guessMapOpen) CourseUI.Place(guessListBox, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -96f), new Vector2(440f, Mathf.Min(want, 860f)));
        else CourseUI.Place(guessListBox, Vector2.one, Vector2.one, new Vector2(-28f, -20f), new Vector2(440f, Mathf.Min(want, 540f)));
    }

    void FillGuessList()
    {
        List<NetworkPlayer> players = Players();
        players.Sort((a, b) => guessLives ? b.guessLife.CompareTo(a.guessLife) : b.guessTotal.CompareTo(a.guessTotal));
        var order = new System.Text.StringBuilder();
        foreach (NetworkPlayer p in players) order.Append(p.Object.StateAuthority.PlayerId).Append(',');
        if (order.ToString() != guessListShown)
        {
            guessListShown = order.ToString();
            foreach (Transform child in guessList) Destroy(child.gameObject);
            guessListRows.Clear();
            for (int i = 0; i < players.Count; i++) AddGuessListRow(players[i], i);
            LayGuessList();
        }
        int most = 1;
        foreach (NetworkPlayer p in players) most = Mathf.Max(most, p.guessTotal);
        for (int i = 0; i < players.Count && i < guessListRows.Count; i++)
        {
            NetworkPlayer p = players[i];
            GuessListRow row = guessListRows[i];
            row.bar.anchorMax = new Vector2(Mathf.Clamp01(guessLives ? p.guessLife / (float)GuessPlaceGame.Lives : p.guessTotal / (float)most), 1f);
            string value = guessLives ? (p.guessLife > 0 ? Many(p.guessLife) : "OUT") : Many(p.guessTotal);
            if (row.value.text != value) row.value.text = value;
            string times = guessLives && p.guessLife > 0 ? "×" + Mathf.Max(1, p.guessDamage) : "";
            if (row.times.text != times) row.times.text = times;
            bool guessed = MarkOf(p, guessRound) >= GuessPlaceGame.Mark.NoGuess;
            if (row.tick.activeSelf != guessed) row.tick.SetActive(guessed);
        }
    }

    void AddGuessListRow(NetworkPlayer p, int index)
    {
        bool me = p.Object.HasStateAuthority;
        RectTransform line = CourseUI.Rect("Player", guessList);
        CourseUI.Size(line, GuessRowHeight);
        // A dot when the player has guessed
        Image tick = CourseUI.Panel("Guessed", line, CourseUI.Hex("8FD6A3"));
        tick.raycastTarget = false;
        CourseUI.Place(tick.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(12f, 12f));
        TextMeshProUGUI name = CourseUI.Text("Name", line, me ? "You" : BearMode.Name(p), 22, Color.white, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(20f, 0f), new Vector2(130f, GuessRowHeight));
        name.enableWordWrapping = false;
        Image track = CourseUI.Panel("Track", line, new Color(1f, 1f, 1f, 0.22f));
        track.raycastTarget = false;
        CourseUI.Place(track.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(156f, 0f), new Vector2(guessLives ? 112f : 156f, 11f));
        Image bar = CourseUI.Panel("Bar", track.transform, me ? TrackColour() : ColourOf(p, index));
        bar.raycastTarget = false;
        CourseUI.Stretch(bar.rectTransform);
        TextMeshProUGUI times = CourseUI.Text("Times", line, "", 21, CourseUI.Hex("FFB184"), FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(times.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(276f, 0f), new Vector2(46f, GuessRowHeight));
        TextMeshProUGUI value = CourseUI.Text("Value", line, "", 22, Color.white, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
        CourseUI.Place(value.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(318f, 0f), new Vector2(74f, GuessRowHeight));
        guessListRows.Add(new GuessListRow { id = p.Object.StateAuthority.PlayerId, bar = bar.rectTransform, value = value, times = times, tick = tick.gameObject });
    }

    // ---- After a round ----

    Button guessNext;
    RectTransform guessCard;

    // The page with the map on the left and a card on the right
    void GuessResultPage(string heading, string under)
    {
        CloseGuessPages();
        guessPlayPage.SetActive(false);
        guessLoadPage.SetActive(false);
        // The world is not drawn behind it
        if (player != null) player.cam.enabled = false;
        guessResultPage = Page("Result");
        Image back = guessResultPage.AddComponent<Image>();
        back.color = new Color(0.11f, 0.16f, 0.13f);
        guessResultMap = GuessMapView.Create(guessResultPage.transform);
        RectTransform frame = (RectTransform)guessResultMap.transform;
        CourseUI.Stretch(frame, 24, 624 + 24, 24, 24);
        guessResultMap.interactive = true;
        Image card = CourseUI.CardPanel("Card", guessResultPage.transform);
        guessCard = card.rectTransform;
        guessCard.anchorMin = new Vector2(1f, 0f);
        guessCard.anchorMax = Vector2.one;
        guessCard.offsetMin = new Vector2(-624f, 24f);
        guessCard.offsetMax = new Vector2(-24f, -24f);
        TextMeshProUGUI title = CourseUI.Text("Title", guessCard, heading, 42, CourseUI.Ink, FontStyles.Bold);
        Top(title.rectTransform, 28f, 54f);
        title.enableWordWrapping = false;
        TextMeshProUGUI small = CourseUI.Text("Under", guessCard, under, 23, CourseUI.InkMuted);
        Top(small.rectTransform, 82f, 34f);
        Canvas.ForceUpdateCanvases();
    }

    static void Top(RectTransform r, float down, float height)
    {
        r.anchorMin = new Vector2(0f, 1f);
        r.anchorMax = Vector2.one;
        r.pivot = new Vector2(0.5f, 1f);
        r.offsetMin = new Vector2(34f, -down - height);
        r.offsetMax = new Vector2(-34f, -down);
    }

    RectTransform GuessCardList(float down, float up)
    {
        RectTransform rows = CourseUI.ScrollList("Rows", guessCard, out ScrollRect scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 34, 26, down, up);
        CourseUI.Column(rows.gameObject, 10, new RectOffset(0, 8, 0, 4));
        FastScroll.Add(scroll)?.OnLightCard();
        return rows;
    }

    void ShowGuessResult()
    {
        GuessRound round = guessRounds[guessRounds.Count - 1];
        List<GuessRow> near = round.rows.FindAll(r => r.closest);
        string who = near.Count == 0 ? "Nobody placed a pin" : near.Count > 1 ? near.Count + " players were equally close"
            : (near[0].me ? "You were" : near[0].name + " was") + (round.rows.Count > 1 ? " closest: " : " ") + Metres(near[0].metres) + (round.rows.Count > 1 ? "" : " from the start");
        GuessResultPage(RoundName, who);
        DrawGuessRound(round);
        RectTransform rows = GuessCardList(130f, 116f);
        int place = 0;
        foreach (GuessRow r in round.rows) AddResultRow(rows, r, ++place);

        guessNext = CourseUI.Button("Next", guessCard, "", CourseUI.ButtonKind.Primary, HostNext, 30);
        PlaceCardButton(guessNext);
        ResultTick();
        // Full points: gold and fireworks
        GuessRow mine = round.rows.Find(r => r.me);
        if (mine != null && mine.pin && mine.points >= GuessPlaceGame.MaxPoints)
            JackpotShow.Play(guessResultPage.transform, mine.points, "Right on the spot: only " + Metres(mine.metres) + " from the start");
    }

    // Full points shine in gold in the lists
    static Color PointsInk(int points) => points >= GuessPlaceGame.MaxPoints ? CourseUI.Hex("C48A00") : CourseUI.Ink;

    static void PlaceCardButton(Button button)
    {
        RectTransform r = (RectTransform)button.transform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = new Vector2(1f, 0f);
        r.pivot = new Vector2(0.5f, 0f);
        r.offsetMin = new Vector2(34f, 28f);
        r.offsetMax = new Vector2(-34f, 100f);
    }

    // The host goes on; the others see that they wait for it (also when the host has changed)
    void ResultTick()
    {
        if (guessNext == null) return;
        bool host = CompetitionFlow.LocalIsHost();
        string text = guessEnded ? (host ? CompetitionFlow.BackButtonText : "The host takes everyone back to the lobby")
            : !host ? "Waiting for the host" : GuessIsLast ? "See the final result" : "Next round";
        TextMeshProUGUI label = guessNext.GetComponentInChildren<TextMeshProUGUI>();
        if (label.text != text) label.text = text;
        if (guessNext.interactable != host) guessNext.interactable = host;
    }

    // The start with its flag, everybody's pin and a line from each to the start
    // others: the map's other rounds are there too, weaker (at the end)
    void DrawGuessRound(GuessRound round, bool others = false)
    {
        if (guessResultMap == null) return;
        if (guessResultMap.Map != round.map) guessResultMap.Show(round.map);
        else guessResultMap.ClearMarks();
        if (others) DrawRounds(guessRounds.FindAll(r => r != round && r.map == round.map), null, 0.45f);
        var places = new List<CoursePoint> { round.start };
        bool names = round.rows.FindAll(r => r.pin).Count <= 12;
        foreach (GuessRow r in round.rows)
        {
            if (!r.pin) continue;
            places.Add(r.at);
            guessResultMap.AddLine(r.at, round.start, new Color(0.05f, 0.07f, 0.06f, 0.95f));
        }
        guessResultMap.AddPin(round.start, CourseUI.Ink, true, others && guessRounds.Count > 1 ? "Round " + round.number : null, 48f);
        // The best on top
        for (int i = round.rows.Count - 1; i >= 0; i--)
        {
            GuessRow r = round.rows[i];
            if (r.pin) guessResultMap.AddPin(r.at, r.color, false, names && round.rows.Count > 1 ? (r.me ? "You" : r.name) : null, 50f);
        }
        guessResultMap.Fit(places);
    }

    // All rounds on one map: the start of each and one's own pins
    void DrawAllRounds(MapDefinition map)
    {
        if (guessResultMap == null) return;
        if (guessResultMap.Map != map) guessResultMap.Show(map);
        else guessResultMap.ClearMarks();
        var places = new List<CoursePoint>();
        DrawRounds(guessRounds.FindAll(r => r.map == map), places, 1f);
        guessResultMap.Fit(places);
    }

    // share: how strongly they are drawn (weaker when they are only there beside the round one looks at)
    void DrawRounds(List<GuessRound> rounds, List<CoursePoint> places, float share)
    {
        Color Weak(Color c) => new Color(c.r, c.g, c.b, c.a * share);
        foreach (GuessRound round in rounds)
        {
            GuessRow mine = round.rows.Find(r => r.me);
            places?.Add(round.start);
            if (mine == null || !mine.pin) continue;
            places?.Add(mine.at);
            guessResultMap.AddLine(mine.at, round.start, new Color(0.05f, 0.07f, 0.06f, 0.95f * share));
        }
        foreach (GuessRound round in rounds)
        {
            guessResultMap.AddPin(round.start, Weak(CourseUI.Ink), true, "Round " + round.number, 44f);
            GuessRow mine = round.rows.Find(r => r.me);
            if (mine != null && mine.pin) guessResultMap.AddPin(mine.at, Weak(mine.color), false, null, 46f);
        }
    }

    // A line of small buttons on the card at the end
    RectTransform GuessPicks(string name, int count, int perRow, ref float down)
    {
        const float Wide = 532f, Gap = 8f;      // the card without its edges
        int lines = (count + perRow - 1) / perRow;
        RectTransform picks = CourseUI.Rect(name, guessCard);
        Top(picks, down, lines * 52f - Gap);
        GridLayoutGroup grid = picks.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(perRow == 7 ? 68f : (Wide - Gap * (perRow - 1)) / perRow, 44f);
        grid.spacing = new Vector2(Gap, Gap);
        down += lines * 52f + 8f;
        return picks;
    }

    // Everybody's points in every round (2026-12-29, Anders: a results page when several play), where the map else is
    GameObject GuessScoreTable(List<GuessRow> players)
    {
        const int Most = 14;                    // the last ones, when a game with lives has gone on for long
        List<GuessRound> rounds = guessRounds.GetRange(Mathf.Max(0, guessRounds.Count - Most), Mathf.Min(Most, guessRounds.Count));
        Image page = CourseUI.CardPanel("Scores", guessResultPage.transform);
        page.raycastTarget = true;
        CourseUI.Stretch(page.rectTransform, 24, 624 + 24, 24, 24);
        TextMeshProUGUI title = CourseUI.Text("Title", page.transform, "Results", 42, CourseUI.Ink, FontStyles.Bold);
        Top(title.rectTransform, 28f, 54f);
        Canvas.ForceUpdateCanvases();
        const float From = 330f, Last = 176f;
        float wide = Mathf.Min(150f, (page.rectTransform.rect.width - 34f - 34f - From - Last) / rounds.Count);
        bool roomy = wide >= 84f;
        float size = roomy ? 25f : wide >= 58f ? 20f : 16f;
        Image head = CourseUI.Panel("Head", page.transform, new Color(0f, 0f, 0f, 0f), false);
        head.raycastTarget = false;
        Top(head.rectTransform, 96f, 58f);
        for (int k = 0; k < rounds.Count; k++)
        {
            Put(head, roomy ? "Round " + rounds[k].number : rounds[k].number.ToString(), roomy ? 21 : 19, CourseUI.Ink, From + wide * k, 2f, wide, 28f, TextAlignmentOptions.Center);
            if (!roomy) continue;
            TextMeshProUGUI map = Put(head, rounds[k].map.displayName, 16, CourseUI.InkMuted, From + wide * k + 4f, 30f, wide - 8f, 22f, TextAlignmentOptions.Center, FontStyles.Normal);
            map.overflowMode = TextOverflowModes.Ellipsis;
        }
        Put(head, "Total", 21, CourseUI.Ink, -26f, 2f, Last - 20f, 28f, TextAlignmentOptions.MidlineRight);
        RectTransform list = CourseUI.ScrollList("Players", page.transform, out ScrollRect scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 34, 26, 160, 30);
        CourseUI.Column(list.gameObject, 10, new RectOffset(0, 8, 0, 4));
        FastScroll.Add(scroll)?.OnLightCard();
        foreach (GuessRow r in players)
        {
            int place = 1;
            foreach (GuessRow other in players) if (GuessBehind(r, other)) place++;
            Image row = ResultRow(list, 78f, r.me);
            Put(row, place.ToString(), 26, CourseUI.Ink, 18f, 20f, 40f, 36f, TextAlignmentOptions.MidlineLeft);
            Dot(row, r.color, 58f, 30f);
            TextMeshProUGUI name = Put(row, r.me ? "You" : r.name, 25, CourseUI.Ink, 88f, 20f, From - 96f, 36f, TextAlignmentOptions.MidlineLeft);
            name.overflowMode = TextOverflowModes.Ellipsis;
            for (int k = 0; k < rounds.Count; k++)
            {
                GuessRow then = rounds[k].rows.Find(x => x.id == r.id);
                float x0 = From + wide * k;
                if (then == null || then.wasOut)
                {
                    Put(row, "-", size, CourseUI.InkMuted, x0, 20f, wide, 36f, TextAlignmentOptions.Center);
                    continue;
                }
                // The closest of the round on green
                if (then.closest)
                {
                    Image won = CourseUI.Panel("Closest", row.transform, CourseUI.Hex("D5E8D6"));
                    won.raycastTarget = false;
                    CourseUI.Place(won.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x0 + 2f, -8f), new Vector2(wide - 4f, 62f));
                }
                Put(row, Many(then.points), size, PointsInk(then.points), x0, roomy ? 10f : 20f, wide, 34f, TextAlignmentOptions.Center);
                if (roomy) Put(row, then.pin ? Metres(then.metres) : then.ahead ? "" : "No guess", 17, CourseUI.InkMuted, x0, 42f, wide, 24f, TextAlignmentOptions.Center, FontStyles.Normal);
            }
            Put(row, Many(r.total), 28, CourseUI.Ink, -18f, guessLives ? 10f : 20f, Last - 20f, 36f, TextAlignmentOptions.MidlineRight);
            if (guessLives) Put(row, r.outRound > 0 ? "Out in round " + r.outRound : Many(r.life) + " life left", 17, CourseUI.InkMuted, -18f, 44f, Last - 10f, 24f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
        }
        return page.gameObject;
    }

    void AddResultRow(RectTransform list, GuessRow r, int place)
    {
        Image row = ResultRow(list, guessLives ? 124f : 84f, r.me);
        Put(row, place.ToString(), 26, CourseUI.Ink, 18f, 12f, 44f, 34f, TextAlignmentOptions.MidlineLeft);
        Dot(row, r.color, 60f, 20f);
        Put(row, r.me ? "You" : r.name, 26, CourseUI.Ink, 90f, 12f, 270f, 34f, TextAlignmentOptions.MidlineLeft);
        Put(row, r.wasOut ? "" : Many(r.points), 26, PointsInk(r.points), -18f, 12f, 160f, 34f, TextAlignmentOptions.MidlineRight);
        Put(row, r.wasOut ? "Out since round " + r.outRound : r.pin ? Metres(r.metres) : "No guess", 20, CourseUI.InkMuted, 60f, 47f, 200f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        if (!guessLives)
        {
            Put(row, "Total " + Many(r.total), 20, CourseUI.InkMuted, -18f, 47f, 260f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
            return;
        }
        if (!r.wasOut)
        {
            // What it cost, by the player's own multiplier; and the multiplier now
            string cost = r.Lost > 0 ? "<color=#C0392B>-" + Many(r.Lost) + " life</color>" : "<color=#3F7D54>No damage</color>";
            string now = r.life <= 0 ? "" : "   <color=" + (r.timesAfter > r.times ? "#C0392B" : "#3F7D54") + ">" + (r.timesAfter > r.times ? "now ×" + r.timesAfter : "×" + r.times) + "</color>";
            Put(row, cost + now, 20, CourseUI.Ink, -18f, 47f, 320f, 28f, TextAlignmentOptions.MidlineRight);
        }
        // Life left in the player's colour, what went this round in red
        Image track = CourseUI.Panel("Track", row.transform, new Color(0f, 0f, 0f, 0.13f));
        track.raycastTarget = false;
        CourseUI.Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(60f, -88f), new Vector2(368f, 14f));
        Bar(track, new Color(0.75f, 0.22f, 0.17f, 0.45f), r.lifeBefore / (float)GuessPlaceGame.Lives);
        Bar(track, r.color, r.life / (float)GuessPlaceGame.Lives);
        Put(row, r.life > 0 ? Many(r.life) : "OUT", 21, CourseUI.Ink, -18f, 80f, 100f, 30f, TextAlignmentOptions.MidlineRight);
    }

    static void Bar(Image track, Color color, float share)
    {
        if (share <= 0f) return;
        Image bar = CourseUI.Panel("Bar", track.transform, color);
        bar.raycastTarget = false;
        CourseUI.Stretch(bar.rectTransform);
        bar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(share), 1f);
    }

    static Image ResultRow(RectTransform list, float height, bool me)
    {
        Image row = CourseUI.Panel("Player", list, me ? new Color(1f, 0.93f, 0.85f, 1f) : new Color(1f, 1f, 1f, 0.85f));
        row.raycastTarget = false;
        CourseUI.Size(row, height);
        return row;
    }

    static void Dot(Image row, Color color, float x, float y)
    {
        Image dot = CourseUI.Panel("Colour", row.transform, color);
        dot.raycastTarget = false;
        CourseUI.Place(dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(18f, 18f));
    }

    // A text in a row: x from the left (from the right when negative), y down from the top
    static TextMeshProUGUI Put(Image row, string text, float size, Color color, float x, float y, float width, float height, TextAlignmentOptions align, FontStyles style = FontStyles.Bold)
    {
        TextMeshProUGUI t = CourseUI.Text("Text", row.transform, text, size, color, style, align);
        t.richText = true;
        t.enableWordWrapping = false;
        Vector2 corner = new Vector2(x < 0f ? 1f : 0f, 1f);
        CourseUI.Place(t.rectTransform, corner, corner, new Vector2(x, -y), new Vector2(width, height));
        return t;
    }

    // "3rd of 14 on Hard" on the button to the leaderboard, when the cloud has answered
    async void ShowPlacing(Button board)
    {
        if (!GuessBest.Counts(guessSetup))
        {
            HoverTip.Add(board, "Games on chosen maps do not count on the leaderboard");
            return;
        }
        if (guessPlacing == null) return;
        GuessPlacing placing = await guessPlacing;
        if (this == null || board == null || placing == null || placing.place <= 0) return;
        CourseUI.SetButtonText(board, placing.record ? "New best: " + CompetitionFlow.Ordinal(placing.place) + " of " + placing.of + " on " + guessSetup.level
            : "Your best is " + CompetitionFlow.Ordinal(placing.place) + " of " + placing.of + " on " + guessSetup.level);
    }

    // ---- The end ----

    void ShowGuessEnd()
    {
        guessEnded = true;
        guessPlaying = false;
        guessShown = true;
        GuessPay();
        List<GuessRow> rows = GuessStandings();
        GuessRow mine = rows.Find(r => r.me);
        bool alone = rows.Count <= 1, contest = ContestRun.Active != null;
        string heading = rows.Count == 0 ? "The game is over" : alone ? Many(myTotal) + " points" : rows[0].me ? "You won!" : rows[0].name + " won";
        string under = rows.Count == 0 ? "" : contest ? "of " + Many(GuessPlaceGame.MaxPoints * guessRounds.Count) + "  ·  " + ContestRun.SpanName(ContestRun.Active) : alone ? (guessRecord ? "Your best so far on " : "of " + Many(GuessPlaceGame.MaxPoints * guessRounds.Count) + "  ·  ") + guessSetup.level
            : mine != null && !watchOnly && !rows[0].me ? "You came " + CompetitionFlow.Ordinal(guessPlace) + " of " + guessPlaceOf : "After " + guessRounds.Count + (guessRounds.Count == 1 ? " round" : " rounds");
        GuessResultPage(heading, under);

        // Which round or which map is shown: the rounds by number, and under them the maps, each with all its rounds on it
        // (2026-12-29, Anders). Together: first everybody's points in every round
        float down = 130f;
        GameObject scores = alone || guessRounds.Count == 0 ? null : GuessScoreTable(rows);
        if (guessRounds.Count > 1 || scores != null)
        {
            var maps = new List<MapDefinition>();
            foreach (GuessRound round in guessRounds) if (!maps.Contains(round.map)) maps.Add(round.map);
            var buttons = new List<Button>();
            void Pick(Button b, System.Action show)
            {
                foreach (Button other in buttons) CourseUI.SetButtonColor(other, other == b ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
                if (scores != null) scores.SetActive(show == null);
                show?.Invoke();
            }
            void Add(Transform line, string name, float size, System.Action show)
            {
                Button b = null;
                b = CourseUI.Button(name, line, name, CourseUI.ButtonKind.Light, () => Pick(b, show), size);
                buttons.Add(b);
            }
            if (scores != null)
            {
                RectTransform first = GuessPicks("Scores", 1, 1, ref down);
                Add(first, "Everybody's points", 22, null);
            }
            RectTransform picks = GuessPicks("Rounds", guessRounds.Count, 7, ref down);
            foreach (GuessRound round in guessRounds)
            {
                GuessRound shown = round;
                Add(picks, round.number.ToString(), 22, () => DrawGuessRound(shown, true));
            }
            if (guessRounds.Count > 1)
            {
                RectTransform places = GuessPicks("Maps", maps.Count, 2, ref down);
                foreach (MapDefinition map in maps)
                {
                    MapDefinition shown = map;
                    List<string> numbers = guessRounds.FindAll(r => r.map == map).ConvertAll(r => r.number.ToString());
                    // (with many rounds on one map only how many)
                    string on = numbers.Count > 6 ? numbers.Count + " rounds" : string.Join(", ", numbers);
                    Add(places, map.displayName + "  <size=80%><alpha=#A0>" + on + "</size>", 21, () => DrawAllRounds(shown));
                    TextMeshProUGUI label = buttons[buttons.Count - 1].GetComponentInChildren<TextMeshProUGUI>();
                    label.enableWordWrapping = false;
                    label.overflowMode = TextOverflowModes.Ellipsis;
                    CourseUI.Stretch(label.rectTransform, 12, 12, 0, 0);
                }
            }
            // First: everybody's points; alone the only map, or the last round
            if (scores != null) DrawGuessRound(guessRounds[guessRounds.Count - 1], true);
            buttons[scores != null ? 0 : maps.Count == 1 ? buttons.Count - 1 : guessRounds.Count - 1].onClick.Invoke();
        }
        else if (guessRounds.Count == 1) DrawGuessRound(guessRounds[0]);
        else guessResultMap.Show(mapDef);

        bool money = guessPaid && !watchOnly && !contest, best = alone && !Online && !contest;
        RectTransform list = GuessCardList(down, (money ? 224f : 116f) + (best ? 76f : 0f));
        if (best)
        {
            Button board = CourseUI.Button("Leaderboard", guessCard, "Leaderboard on " + guessSetup.level, CourseUI.ButtonKind.Secondary, () => GuessLeaderboard.Open(guessSetup.level), 24);
            RectTransform at = (RectTransform)board.transform;
            at.anchorMin = Vector2.zero;
            at.anchorMax = new Vector2(1f, 0f);
            at.pivot = new Vector2(0.5f, 0f);
            at.offsetMin = new Vector2(34f, money ? 222f : 114f);
            at.offsetMax = new Vector2(-34f, money ? 282f : 174f);
            ShowPlacing(board);
        }
        if (alone)
        {
            // Alone: every round's points
            foreach (GuessRound round in guessRounds)
            {
                GuessRow r = round.rows.Find(x => x.me);
                if (r == null) continue;
                Image row = ResultRow(list, 84f, false);
                Put(row, "Round " + round.number, 26, CourseUI.Ink, 20f, 12f, 220f, 34f, TextAlignmentOptions.MidlineLeft);
                Put(row, Many(r.points), 26, PointsInk(r.points), -18f, 12f, 160f, 34f, TextAlignmentOptions.MidlineRight);
                Put(row, round.map.displayName, 20, CourseUI.InkMuted, 20f, 47f, 340f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
                Put(row, r.pin ? Metres(r.metres) : "No guess", 20, CourseUI.InkMuted, -18f, 47f, 160f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
            }
        }
        else
        {
            foreach (GuessRow r in rows)
            {
                int place = 1;
                foreach (GuessRow other in rows) if (GuessBehind(r, other)) place++;
                Image row = ResultRow(list, 84f, r.me);
                Put(row, place.ToString(), 26, CourseUI.Ink, 18f, 12f, 44f, 34f, TextAlignmentOptions.MidlineLeft);
                Dot(row, r.color, 60f, 20f);
                Put(row, r.me ? "You" : r.name, 26, CourseUI.Ink, 90f, 12f, 270f, 34f, TextAlignmentOptions.MidlineLeft);
                Put(row, Many(r.total), 26, CourseUI.Ink, -18f, 12f, 180f, 34f, TextAlignmentOptions.MidlineRight);
                int wins = 0;
                foreach (GuessRound round in guessRounds) if (round.rows.Exists(x => x.id == r.id && x.closest)) wins++;
                Put(row, (guessLives ? r.outRound > 0 ? "Out in round " + r.outRound : Many(r.life) + " life left" : "") , 20, CourseUI.InkMuted, 60f, 47f, 240f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
                Put(row, "Closest " + (wins == 1 ? "once" : wins + " times"), 20, CourseUI.InkMuted, -18f, 47f, 220f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
            }
        }
        if (money)
        {
            Image prize = CourseUI.Panel("Prize money", guessCard, new Color(1f, 1f, 1f, 0.7f));
            RectTransform r = prize.rectTransform;
            r.anchorMin = Vector2.zero;
            r.anchorMax = new Vector2(1f, 0f);
            r.pivot = new Vector2(0.5f, 0f);
            r.offsetMin = new Vector2(34f, 116f);
            r.offsetMax = new Vector2(-34f, 210f);
            Put(prize, "Your prize money", 24, CourseUI.Ink, 20f, 14f, 260f, 32f, TextAlignmentOptions.MidlineLeft);
            Put(prize, "+" + MoneyLabel.Format(guessPaidTime + guessPaidPlace), 32, CourseUI.Accent, -18f, 12f, 220f, 38f, TextAlignmentOptions.MidlineRight);
            Put(prize, "Time played +" + MoneyLabel.Format(guessPaidTime) + (guessPlaceOf > 1 ? "  ·  Place +" + MoneyLabel.Format(guessPaidPlace) : ""), 19, CourseUI.InkMuted,
                20f, 54f, 480f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        }
        guessNext = CourseUI.Button("Back", guessCard, "", CourseUI.ButtonKind.Primary, CompetitionFlow.HostReturnToLobby, 28);
        PlaceCardButton(guessNext);
        ResultTick();
    }
}
