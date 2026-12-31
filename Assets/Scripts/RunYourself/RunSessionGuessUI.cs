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
    GameObject guessPlayPage, guessResultPage, guessCatcher, guessCross;
    WorldLoading guessLoad;
    CompassStrip guessCompass;
    TextMeshProUGUI guessTitle, guessClock, guessSays, guessBig, guessMapTip;
    float guessBigUntil;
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
        CornerButton(back);
        guessBackButton = back.gameObject;

        guessMap = GuessMapView.Create(play);
        guessMap.Clicked = PlacePin;
        // Closes the big map, for those who do not think of clicking beside it (2026-12-29, Anders)
        Button cross = CourseUI.Button("Close the map", guessMap.transform, "X", CourseUI.ButtonKind.Light, () => OpenGuessMap(false), 24);
        cross.GetComponent<Image>().color = Color.white;
        Shadow under = cross.gameObject.AddComponent<Shadow>();
        under.effectColor = new Color(0.06f, 0.1f, 0.08f, 0.45f);
        under.effectDistance = new Vector2(0f, -3f);
        CourseUI.Place((RectTransform)cross.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f, -22f), new Vector2(52f, 52f));
        HoverTip.Add(cross, "Close the map. A click beside the map does the same.");
        guessCross = cross.gameObject;
        Image tip = Chip("Tip", guessMap.transform, new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(300f, 38f));
        guessMapTip = CourseUI.Text("Text", tip.transform, "", 19, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(guessMapTip.rectTransform, 10, 10, 0, 0);
        guessMapTip.enableWordWrapping = false;
        // One long button under the whole map, as wide as it is (Anders)
        guessButton = CourseUI.Button("Guess", play, "Guess", CourseUI.ButtonKind.Primary, () =>
        {
            if (guessKnock) KnockGuess();
            else if (guessHasPin) SendGuess();
        }, 32);
        CourseUI.Place((RectTransform)guessButton.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 24f), new Vector2(1216f, 74f));

        KnockBuildUI(play);

        // (over the big map: "... has guessed! 15 seconds left" must be seen while one places the pin)
        guessSays = CourseUI.Text("Says", play, "", 40, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(guessSays.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -160f), new Vector2(1100f, 110f));
        TextEdge.Add(guessSays, 4f);

        // 3, 2, 1, GO!
        guessBig = CourseUI.Text("Big", play, "", 150, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(guessBig.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1200f, 300f));
        TextEdge.Add(guessBig, 6f);

        // ---- Loading ----
        guessLoad = WorldLoading.Show(transform, GuessPlaceGame.Title, "Getting ready");
        if (guessLoad.Canvas != null) own.Add(guessLoad.Canvas);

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

    // The lowest button to the left: beside the chat's button online, and as far out as the list and the button above
    static void CornerButton(Button b)
    {
        bool chat = LobbyChat.InCorner;
        CourseUI.Place((RectTransform)b.transform, Vector2.zero, Vector2.zero, chat ? new Vector2(LobbyChat.CornerWidth, 20f) : new Vector2(28f, 28f), new Vector2(chat ? 468f - LobbyChat.CornerWidth : 300f, 64f));
    }

    static Image Chip(string name, Transform parent, Vector2 corner, Vector2 at, Vector2 size)
    {
        Image chip = CourseUI.Panel(name, parent, GuessDark);
        chip.raycastTarget = false;
        CourseUI.Place(chip.rectTransform, corner, corner, at, size);
        return chip;
    }

    string RoundName => guessKnock && knockFinal ? "The final" : "Round " + Mathf.Max(1, guessRound) + (GuessGoesOut ? "" : " of " + GuessPlaceGame.Rounds);

    // ---- Loading ----

    void ShowGuessLoading(string text)
    {
        guessPlayPage.SetActive(false);
        guessLoad.Say(guessRound > 0 ? RoundName : GuessPlaceGame.Title, text);
    }

    // Built here, not yet everywhere
    void GuessWaiting()
    {
        CountMarks(GuessPlaceGame.Mark.Ready, out int ready, out int all);
        if (all > 1) guessLoad.Set("Waiting for the others (" + ready + " of " + all + " ready)", 1f);
    }

    void CloseGuessPages()
    {
        if (guessResultPage != null) Destroy(guessResultPage);
        if (guessResults != null) guessResults.Remove();
        guessResults = null;
        guessResultPage = null;
        guessResultMap = null;
        guessShow = null;
        knockWatching = false;
        CloseKnockEnding();
    }

    // ---- Playing ----

    void ShowGuessPlay()
    {
        guessLoad.Hide();
        guessPlayPage.SetActive(true);
        guessBig.text = "";
        List<string> with = Mates().ConvertAll(BearMode.Name);
        bool team = guessTeams && MyTeam > 0;
        guessTitle.text = RoundName + "  <color=#FFFFFFB0><size=88%>" + mapDef.displayName + "</size></color>"
            + (team ? "\n<size=80%><color=#" + ColorUtility.ToHtmlStringRGB(Color.Lerp(GuessPlaceGame.TeamColour(MyTeam), Color.white, 0.35f)) + ">" + GuessPlaceGame.TeamName(MyTeam) + "</color><color=#FFFFFFB0>"
                + (with.Count == 0 ? "" : with.Count <= 3 ? "  with " + And(with) : "  with " + with.Count + " others") + "</color></size>"
                : Online ? "" : "\n<size=80%><color=#FFFFFFB0>" + Many(myTotal) + " points</color></size>");
        guessTitle.overflowMode = TextOverflowModes.Ellipsis;
        ((RectTransform)guessTitle.transform.parent).sizeDelta = new Vector2(team ? 520f : 420f, Online && !team ? 58f : 86f);
        guessBackButton.SetActive(GuessMoves);
        guessClockBack.SetActive(false);
        guessMap.ClearMarks();
        matePins.Clear();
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
        GuessSay("", 0f);
        if (guessKnock) ShowKnockPlay();
    }

    // What to do, as the round starts
    void GuessSayStart()
    {
        if (watchOnly) GuessSay("You joined while the game was on: you play from the next game", 6f);
        else if (!GuessIn) GuessSay("You are out. You can watch the others' guesses after every round", 6f);
        else if (guessKnock) GuessSay((knockFinal ? "The final!" : "Where did you start?") + "\n<size=75%>You have " + Guesses(myShots) + ". " + (knockFinal ? "The closest one wins" : KnockGoing(KnockOuts(KnockSeats().Count))) + "</size>", 5f);
        else if (guessTeams && MyTeam > 0 && guessRound == 1)
        {
            List<string> with = Mates().ConvertAll(BearMode.Name);
            GuessSay("You are in the " + GuessPlaceGame.TeamName(MyTeam) + (with.Count == 0 ? "" : with.Count <= 4 ? " with " + And(with) : " with " + with.Count + " others") + "\n<size=75%>You see each other's pins on the map. The closest one counts</size>", 7f);
        }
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
        guessCross.SetActive(open);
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
        KnockButtons();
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
        KnockButtons();
    }

    static string And(List<string> names) => names.Count <= 1 ? string.Concat(names) : string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];

    // ---- The team's pins ----

    class MatePin
    {
        public GuessMapView.Mark mark;
        public GameObject label;
        public CoursePoint at;
        public bool guessed;
    }

    readonly Dictionary<int, MatePin> matePins = new Dictionary<int, MatePin>();

    // The others in the team: their pins as they lie right now, from the first click and after the guess too (2026-12-30, Anders)
    void ShowMatePins()
    {
        if (!guessTeams) return;
        List<NetworkPlayer> all = Players(), mates = Mates();
        List<int> gone = null;
        foreach (int id in matePins.Keys)
            if (!mates.Exists(p => p.Object.StateAuthority.PlayerId == id && HasPinNow(p))) (gone = gone ?? new List<int>()).Add(id);
        if (gone != null) foreach (int id in gone)
        {
            guessMap.Remove(matePins[id].mark);
            matePins.Remove(id);
        }
        foreach (NetworkPlayer p in mates)
        {
            if (!HasPinNow(p)) continue;
            int id = p.Object.StateAuthority.PlayerId;
            var at = new CoursePoint(p.guessPinE / 100.0, p.guessPinN / 100.0);
            bool guessed = MarkOf(p, guessRound) == GuessPlaceGame.Mark.Guessed;
            matePins.TryGetValue(id, out MatePin pin);
            if (pin == null || pin.guessed != guessed)
            {
                if (pin != null) guessMap.Remove(pin.mark);
                pin = new MatePin { at = at, guessed = guessed };
                pin.mark = guessMap.AddPin(at, ColourOf(p, all.IndexOf(p)), false, mates.Count > 4 ? (guessed ? "<color=#8FD6A3>" + BearMode.Name(p) + "</color>" : BearMode.Name(p)) : BearMode.Name(p) + (guessed ? "  <color=#8FD6A3>guessed</color>" : ""), 44f);
                Transform label = pin.mark.pin.transform.Find("Back");
                pin.label = label != null ? label.gameObject : null;
                matePins[id] = pin;
                // One's own pin lies on top
                if (myPinMark != null) myPinMark.pin.transform.SetAsLastSibling();
            }
            else if (pin.at.e != at.e || pin.at.n != at.n)
            {
                pin.at = at;
                guessMap.Move(pin.mark, at);
            }
            // (no room for names on the small map)
            if (pin.label != null && pin.label.activeSelf != guessMapOpen) pin.label.SetActive(guessMapOpen);
        }
    }

    bool HasPinNow(NetworkPlayer p) => p.guessPinRound == guessRound && p.guessState >> 2 == guessRound;

    // Every frame while playing
    void GuessPlayUI()
    {
        ShowMatePins();
        guessCompass.Set(player.yaw);
        if (guessBig.text.Length > 0 && Time.unscaledTime > guessBigUntil) guessBig.text = "";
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
        if (guessKnock && guessDone && GuessIn && Time.unscaledTime > guessSaysUntil)
        {
            string text = "Your time is up. The round goes on for " + Clock(knockRest) + "\n<size=75%>or until none of those who go out has a guess left</size>";
            if (guessSays.text != text) guessSays.text = text;
        }
        else if (guessDone && GuessIn && Time.unscaledTime > guessSaysUntil)
        {
            CountMarks(GuessPlaceGame.Mark.NoGuess, out int done, out int all);
            string text = done < all ? "Waiting for the others (" + done + " of " + all + " have guessed)" : "";
            if (guessSays.text != text) guessSays.text = text;
        }
        else if (Time.unscaledTime > guessSaysUntil && guessSays.text.Length > 0) guessSays.text = "";
        if (Time.unscaledTime >= guessListAt)
        {
            guessListAt = Time.unscaledTime + 0.25f;
            if (guessKnock) FillKnockList();
            else FillGuessList();
        }
    }

    const float GuessRowHeight = 36f;

    // At the top right; beside the big map (which would cover it) down the left side, with room for more
    void LayGuessList()
    {
        int rows = guessKnock ? 2 : guessListRows.Count;
        guessListBox.gameObject.SetActive(rows > 1);
        if (rows <= 1) return;
        float want = guessKnock ? knockListHigh : rows * (GuessRowHeight + 4f) + 22f;
        if (guessMapOpen) CourseUI.Place(guessListBox, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, guessKnock ? -150f : guessTeams ? -116f : -96f), new Vector2(440f, Mathf.Min(want, guessKnock ? 730f : 850f)));
        else CourseUI.Place(guessListBox, Vector2.one, Vector2.one, new Vector2(-28f, -20f), new Vector2(440f, Mathf.Min(want, 540f)));
    }

    // A line in the list: a player, or a team. first: the one whose numbers count (all in a team have the same)
    class GuessListSide
    {
        public NetworkPlayer first;
        public List<NetworkPlayer> players = new List<NetworkPlayer>();
        public int id, team, index;
        public bool me;
    }

    List<GuessListSide> GuessListSides()
    {
        var sides = new List<GuessListSide>();
        int index = 0;
        foreach (NetworkPlayer p in Players())
        {
            int team = guessTeams ? p.guessTeam : 0, id = team > 0 ? -team : p.Object.StateAuthority.PlayerId;
            GuessListSide side = sides.Find(s => s.id == id);
            if (side == null) sides.Add(side = new GuessListSide { id = id, team = team, first = p, index = index });
            // (one who is still on the way into the round has the life from the one before)
            else if (p.guessState > side.first.guessState) side.first = p;
            side.players.Add(p);
            side.me |= p.Object.HasStateAuthority;
            index++;
        }
        // (the teams in the order of their numbers while they are equal)
        sides.Sort((a, b) =>
        {
            int by = guessLives ? b.first.guessLife.CompareTo(a.first.guessLife) : b.first.guessTotal.CompareTo(a.first.guessTotal);
            return by != 0 ? by : a.team != b.team ? a.team.CompareTo(b.team) : a.index.CompareTo(b.index);
        });
        return sides;
    }

    void FillGuessList()
    {
        List<GuessListSide> sides = GuessListSides();
        var order = new System.Text.StringBuilder();
        foreach (GuessListSide side in sides) order.Append(side.id).Append(side.me ? "me," : ",");
        if (order.ToString() != guessListShown)
        {
            guessListShown = order.ToString();
            foreach (Transform child in guessList) Destroy(child.gameObject);
            guessListRows.Clear();
            foreach (GuessListSide side in sides) AddGuessListRow(side);
            LayGuessList();
        }
        for (int i = 0; i < sides.Count && i < guessListRows.Count; i++)
        {
            NetworkPlayer p = sides[i].first;
            GuessListRow row = guessListRows[i];
            if (row.bar != null) row.bar.anchorMax = new Vector2(Mathf.Clamp01(p.guessLife / (float)GuessPlaceGame.Lives), 1f);
            string value = guessLives ? (p.guessLife > 0 ? Many(p.guessLife) : "OUT") : Many(p.guessTotal) + " p";
            if (row.value.text != value) row.value.text = value;
            string times = guessLives && p.guessLife > 0 ? "×" + Mathf.Max(1, p.guessDamage) : "";
            if (row.times != null && row.times.text != times) row.times.text = times;
            // (a team: when all of it has)
            bool guessed = sides[i].players.TrueForAll(q => MarkOf(q, guessRound) >= GuessPlaceGame.Mark.NoGuess);
            if (row.tick.activeSelf != guessed) row.tick.SetActive(guessed);
        }
    }

    void AddGuessListRow(GuessListSide side)
    {
        NetworkPlayer p = side.first;
        bool me = side.me;
        Color colour = side.team > 0 ? GuessPlaceGame.TeamColour(side.team) : me ? TrackColour() : ColourOf(p, side.index);
        RectTransform line = CourseUI.Rect("Player", guessList);
        CourseUI.Size(line, GuessRowHeight);
        // A dot when the player has guessed
        Image tick = CourseUI.Panel("Guessed", line, CourseUI.Hex("8FD6A3"));
        tick.raycastTarget = false;
        CourseUI.Place(tick.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(12f, 12f));
        TextMeshProUGUI name = CourseUI.Text("Name", line, side.team > 0 ? GuessPlaceGame.TeamShort(side.team) + (me ? " (you)" : "") : me ? "You" : BearMode.Name(p), 22, side.team > 0 ? Color.Lerp(colour, Color.white, me ? 0.65f : 0.5f) : Color.white, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(20f, 0f), new Vector2(guessLives ? 130f : 240f, GuessRowHeight));
        name.enableWordWrapping = false;
        // Points are only a number; a bar means life (2026-12-29, Anders)
        if (!guessLives)
        {
            TextMeshProUGUI points = CourseUI.Text("Value", line, "", 24, Color.white, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            CourseUI.Place(points.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(262f, 0f), new Vector2(130f, GuessRowHeight));
            guessListRows.Add(new GuessListRow { id = side.id, value = points, tick = tick.gameObject });
            return;
        }
        Image track = CourseUI.Panel("Track", line, new Color(1f, 1f, 1f, 0.22f));
        track.raycastTarget = false;
        CourseUI.Place(track.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(156f, 0f), new Vector2(112f, 11f));
        Image bar = CourseUI.Panel("Bar", track.transform, colour);
        bar.raycastTarget = false;
        CourseUI.Stretch(bar.rectTransform);
        TextMeshProUGUI times = CourseUI.Text("Times", line, "", 21, CourseUI.Hex("FFB184"), FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(times.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(276f, 0f), new Vector2(46f, GuessRowHeight));
        TextMeshProUGUI value = CourseUI.Text("Value", line, "", 22, Color.white, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
        CourseUI.Place(value.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(318f, 0f), new Vector2(74f, GuessRowHeight));
        guessListRows.Add(new GuessListRow { id = side.id, bar = bar.rectTransform, value = value, times = times, tick = tick.gameObject });
    }

    // ---- After a round ----

    Button guessNext;
    RectTransform guessCard;
    TextMeshProUGUI guessUnder;

    // The page with the map on the left and a card on the right
    void GuessResultPage(string heading, string under)
    {
        CloseGuessPages();
        guessPlayPage.SetActive(false);
        guessLoad.Hide();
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
        guessUnder = small;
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

    static string WhoWasClosest(GuessRound round)
    {
        List<GuessRow> near = round.sides.FindAll(r => r.closest);
        if (near.Count == 1 && near[0].members != null) return near[0].name + " was closest" + (near[0].best != null ? ": " + Metres(near[0].metres) + (near[0].Heads > 1 ? " (" + near[0].best.Called + ")" : "") : "");
        return near.Count == 0 ? "Nobody placed a pin" : near.Count > 1 ? near.Count + (near[0].members != null ? " teams" : " players") + " were equally close"
            : (near[0].me ? "You were" : near[0].name + " was") + (round.rows.Count > 1 ? " closest: " : " ") + Metres(near[0].metres) + (round.rows.Count > 1 ? "" : " from the start");
    }

    void ShowGuessResult()
    {
        GuessRound round = guessRounds[guessRounds.Count - 1];
        GuessResultPage(RoundName, WhoWasClosest(round));
        bool leaves = guessKnock && myOut > 0 && !watchOnly && !GuessIsLast;
        RectTransform rows = GuessCardList(130f, leaves ? 196f : 116f);
        int place = 0;
        var lines = new List<GuessLine>();
        foreach (GuessRow r in round.sides) lines.Add(AddResultRow(rows, r, ++place));

        guessNext = CourseUI.Button("Next", guessCard, "", CourseUI.ButtonKind.Primary, HostNext, 30);
        PlaceCardButton(guessNext);
        if (leaves)
        {
            Button leave = KnockLeaveButton();
            PlaceCardButton(leave);
            RectTransform r = (RectTransform)leave.transform;
            r.offsetMin += new Vector2(0f, 82f);
            r.offsetMax += new Vector2(0f, 72f);
        }
        GuessMapView.Mark flag = DrawGuessRound(round, false, lines);
        BeginGuessShow(round, lines, flag, guessUnder);
        ResultTick();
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
        bool host = CompetitionFlow.LocalIsHost();
        if (guessEnded && guessResults != null)
        {
            string footer = host ? CompetitionFlow.BackButtonText : "";
            if (footer == guessFooter) return;
            guessFooter = footer;
            if (host) guessResults.Back(footer, CompetitionFlow.HostReturnToLobby);
            else guessResults.Back("", null, "The host takes everyone back to the lobby");
            return;
        }
        if (guessNext == null) return;
        string text = !host ? "Waiting for the host" : GuessIsLast ? "See the final result" : "Next round";
        TextMeshProUGUI label = guessNext.GetComponentInChildren<TextMeshProUGUI>();
        if (label.text != text) label.text = text;
        bool can = host && Time.unscaledTime >= guessNextFrom;
        if (guessNext.interactable != can) guessNext.interactable = can;
    }

    // The start with its flag, everybody's pin and a line from each to the start
    // others: the map's other rounds are there too, weaker (at the end)
    // lines: the rows of the card, told of their lines and pins. The answer: the start's flag
    GuessMapView.Mark DrawGuessRound(GuessRound round, bool others = false, List<GuessLine> lines = null)
    {
        if (guessResultMap == null) return null;
        if (guessResultMap.Map != round.map) guessResultMap.Show(round.map);
        else guessResultMap.ClearMarks();
        if (others) DrawRounds(guessRounds.FindAll(r => r != round && r.map == round.map), null, 0.45f);
        var places = new List<CoursePoint> { round.start };
        // (many pins: in teams still a name on the one that counts, and on one's own)
        bool names = round.rows.FindAll(r => r.pin).Count <= 12;
        bool Named(GuessRow r) => round.rows.Count > 1 && (names || r.team > 0 && (r.me || round.sides.Exists(s => s.best == r)));
        foreach (GuessRow r in round.rows)
        {
            if (!r.pin) continue;
            places.Add(r.at);
            GuessLine told = lines?.Find(l => l.r == r || l.r.best == r);
            // (one whose teammate was closer has no row of its own, but a line and a pin that come in their turn)
            if (told == null && lines != null) lines.Add(told = new GuessLine { r = r });
            // In a team the closest pin is the one that counts: the others' lines are weaker
            bool counts = r.team == 0 || round.sides.Exists(s => s.best == r);
            GuessLines.Line drawn = guessResultMap.AddLine(round.start, r.at, new Color(0.05f, 0.07f, 0.06f, counts ? 0.95f : 0.4f), counts ? 4f : 3f);
            if (told != null)
            {
                told.line = drawn;
                told.metres = Apart(r.at, round.start);
            }
        }
        GuessMapView.Mark flag = guessResultMap.AddPin(round.start, CourseUI.Ink, true, others && guessRounds.Count > 1 ? "Round " + round.number : null, 48f);
        // The best on top
        for (int i = round.rows.Count - 1; i >= 0; i--)
        {
            GuessRow r = round.rows[i];
            if (!r.pin) continue;
            GuessMapView.Mark pin = guessResultMap.AddPin(r.at, r.color, false, Named(r) ? (r.me ? "You" : r.name) : null, r.team == 0 || round.sides.Exists(s => s.best == r) ? 50f : 40f);
            GuessLine told = lines?.Find(l => l.r == r || l.r.best == r);
            if (told != null) told.pin = pin;
        }
        guessResultMap.Fit(places);
        return flag;
    }

    // All rounds on one map: the start of each and everybody's pins (2026-12-29, Anders)
    void DrawAllRounds(MapDefinition map)
    {
        if (guessResultMap == null) return;
        if (guessResultMap.Map != map) guessResultMap.Show(map);
        else guessResultMap.ClearMarks();
        var places = new List<CoursePoint>();
        DrawRounds(guessRounds.FindAll(r => r.map == map), places, 1f, true);
        guessResultMap.Fit(places);
    }

    // share: how strongly they are drawn (weaker when they are only there beside the round one looks at)
    // everyone: all players' pins, else only one's own
    void DrawRounds(List<GuessRound> rounds, List<CoursePoint> places, float share, bool everyone = false)
    {
        int pins = 0;
        foreach (GuessRound round in rounds) pins += round.rows.FindAll(r => r.pin).Count;
        Color Weak(Color c) => new Color(c.r, c.g, c.b, c.a * share);
        foreach (GuessRound round in rounds)
        {
            places?.Add(round.start);
            foreach (GuessRow r in round.rows)
            {
                if (!r.pin || !everyone && !r.me) continue;
                places?.Add(r.at);
                guessResultMap.AddLine(r.at, round.start, new Color(0.05f, 0.07f, 0.06f, (r.me ? 0.95f : 0.6f) * share));
            }
        }
        foreach (GuessRound round in rounds)
        {
            guessResultMap.AddPin(round.start, Weak(CourseUI.Ink), true, "Round " + round.number, 44f);
            // (names while there are few; the colours are those of the list beside)
            bool names = everyone && round.rows.Count > 1 && pins <= 14;
            for (int i = round.rows.Count - 1; i >= 0; i--)
            {
                GuessRow r = round.rows[i];
                if (r.pin && (everyone || r.me)) guessResultMap.AddPin(r.at, Weak(r.color), false, names ? (r.me ? "You" : r.name) : null, 46f);
            }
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

    // The common results page: every round, everybody's points or life at the end, and the money each gets
    void FillGuessResults(List<GuessRow> players)
    {
        const int Most = 14;                    // the last ones, when a game with lives has gone on for long
        List<GuessRound> rounds = guessRounds.GetRange(Mathf.Max(0, guessRounds.Count - Most), Mathf.Min(Most, guessRounds.Count));
        bool money = guessPaid && ContestRun.Active == null, alone = players.Count <= 1;
        var heads = new List<ResultsPage.Column>();
        foreach (GuessRound round in rounds)
            heads.Add(new ResultsPage.Column { head = rounds.Count > 7 ? round.number.ToString() : "Round " + round.number, under = round.map.displayName, width = 150f, centred = true });
        heads.Add(new ResultsPage.Column { head = guessKnock ? "Result" : guessLives ? "Life left" : "Total", width = 165f, keeps = true });
        if (money) heads.Add(new ResultsPage.Column { head = "Prize", width = 125f, keeps = true });
        var rows = new List<ResultsPage.Row>();
        foreach (GuessRow r in players)
        {
            int place = 1;
            foreach (GuessRow other in players) if (GuessBehind(r, other)) place++;
            var row = new ResultsPage.Row { place = place.ToString(), name = r.name, me = r.me, under = r.members != null ? Members(r, 25) : r.me ? "You" : null, color = r.color, tip = Everybody(r) };
            foreach (GuessRound round in rounds)
            {
                GuessRow then = round.sides.Find(x => x.id == r.id);
                if (then == null || then.wasOut) row.cells.Add(new ResultsPage.Cell { text = "-", color = CourseUI.InkMuted });
                else if (guessKnock) row.cells.Add(new ResultsPage.Cell
                {
                    text = then.pin ? Metres(then.metres) : then.ahead ? "in" : "No guess", color = then.life <= 0 ? CourseUI.Danger : CourseUI.Ink, under = then.used > 0 ? Guesses(then.used) : "", good = then.closest && then.life > 0
                });
                else if (guessLives) row.cells.Add(new ResultsPage.Cell
                {
                    text = then.damage > 0 ? "-" + Many(then.damage) : "0", color = then.damage > 0 ? CourseUI.Danger : CourseUI.Forest, under = Many(then.points) + " p", underColor = then.points >= GuessPlaceGame.MaxPoints ? PointsInk(then.points) : CourseUI.InkMuted, good = then.closest
                });
                else row.cells.Add(new ResultsPage.Cell
                {
                    text = Many(then.points) + (rounds.Count > 7 ? "" : " p"), color = PointsInk(then.points), under = then.pin ? Metres(then.metres) : then.ahead ? "" : "No guess", good = then.closest && !alone
                });
            }
            if (guessKnock)
            {
                int tips = KnockTipsOf(r.id);
                row.medal = place;
                if (KnockBestTipster(r.id)) row.tag = "Best tipster: " + tips + " right";
                else if (tips > 0) row.under = tips + (tips == 1 ? " right tip" : " right tips");
                row.cells.Add(new ResultsPage.Cell { big = r.life > 0, text = r.life > 0 && !Gone(r) ? "Winner" : r.life > 0 ? "Left" : place <= 3 ? CompetitionFlow.Ordinal(place) : "Round " + r.outRound, under = r.outRound > 0 ? place <= 3 ? "round " + r.outRound : "out" : "", good = r.life > 0 && !Gone(r) });
            }
            else if (guessLives) row.cells.Add(new ResultsPage.Cell
            {
                big = true, text = r.life <= 0 ? "OUT" : Many(r.life), color = r.life <= 0 ? CourseUI.Danger : CourseUI.Ink, bar = r.life / (float)GuessPlaceGame.Lives, barColor = r.color,
                under = (r.outRound > 0 ? "round " + r.outRound + "  ·  " : "") + Many(r.total) + " p"
            });
            else row.cells.Add(new ResultsPage.Cell { big = true, text = Many(r.total) + " p" });
            if (money) row.cells.Add(new ResultsPage.Cell { text = "+" + MoneyLabel.Format(GuessMoneyOf(r, players)), color = CourseUI.Forest });
            rows.Add(row);
        }
        guessResults.Table(heads, rows, true, guessTeams ? "Team" : "Runner");
    }

    // One player in a round, as it ended; RunSessionGuessShow counts its way there
    GuessLine AddResultRow(RectTransform list, GuessRow r, int place)
    {
        if (guessKnock) return KnockResultRow(list, r, place);
        // A team: one line more, with how far off each of them was
        float more = r.members != null ? 28f : 0f;
        Image row = ResultRow(list, (guessLives && !r.wasOut ? 158f : 84f) + more, r.me);
        var line = new GuessLine { r = r, back = row, fade = row.gameObject.AddComponent<CanvasGroup>() };
        Put(row, place.ToString(), 26, CourseUI.Ink, 18f, 12f, 44f, 34f, TextAlignmentOptions.MidlineLeft);
        Dot(row, r.color, 60f, 20f);
        if (r.members != null)
        {
            // The closest first, as many as there is room for; everybody when the mouse is on the row
            List<string> each = new List<string>(), plain = new List<string>();
            var members = new List<GuessRow>(r.members);
            members.Sort((a, b) => a.pin != b.pin ? b.pin.CompareTo(a.pin) : a.metres.CompareTo(b.metres));
            foreach (GuessRow m in members)
            {
                plain.Add(m.Called + " " + (m.pin ? Metres(m.metres) : "no guess"));
                each.Add(m == r.best ? "<color=#1F3D2B><b>" + plain[plain.Count - 1] + "</b></color>" : plain[plain.Count - 1]);
            }
            string some = r.wasOut ? Members(r, 46) : GuessPlaceGame.Some(each, 46, plain);
            if (some.EndsWith(" more"))
            {
                row.raycastTarget = true;
                string everybody = "<b>" + r.name + "</b>\n" + string.Join("\n", r.wasOut ? members.ConvertAll(m => m.Called) : plain);
                HoverTip.Add(row, everybody);
            }
            TextMeshProUGUI who = Put(row, some, 19, CourseUI.InkMuted, 60f, 75f, 450f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            who.overflowMode = TextOverflowModes.Ellipsis;
        }
        TextMeshProUGUI name = Put(row, r.Called, 26, CourseUI.Ink, 90f, 12f, 230f, 34f, TextAlignmentOptions.MidlineLeft);
        name.overflowMode = TextOverflowModes.Ellipsis;
        Put(row, r.wasOut ? "Out since round " + r.outRound : r.pin ? Metres(r.metres) + (r.closest ? "  ·  closest" : "") : "No guess", 20, CourseUI.InkMuted, 60f, 47f, 240f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        if (!guessLives)
        {
            // What the round gave
            line.points = Put(row, "", 26, PointsInk(r.points), -18f, 12f, 160f, 34f, TextAlignmentOptions.MidlineRight);
            Put(row, "Total " + Many(r.total) + " p", 20, CourseUI.InkMuted, -18f, 47f, 260f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
            LineAt(line, 1f, true, 1f, 100f);
            return line;
        }
        // With lives the life matters most: what the round cost. The points smaller, in italics (2026-12-29, Anders: both)
        line.points = Put(row, "", 20, r.points >= GuessPlaceGame.MaxPoints ? PointsInk(r.points) : CourseUI.InkMuted, -18f, 47f, 180f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Italic);
        if (r.wasOut)
        {
            line.points.gameObject.SetActive(false);
            return line;
        }
        line.lost = Put(row, "", 26, r.damage > 0 ? CourseUI.Danger : CourseUI.Forest, -18f, 12f, 210f, 34f, TextAlignmentOptions.MidlineRight);
        // Why: so many points behind the best, times one's own multiplier; and the multiplier from now on
        line.sum = Put(row, SumText(r), 19, CourseUI.InkMuted, 60f, 78f + more, 330f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        line.times = Put(row, "", 23, CourseUI.Ink, -18f, 77f + more, 150f, 30f, TextAlignmentOptions.MidlineRight);
        line.times.rectTransform.pivot = new Vector2(1f, 0.5f);
        line.times.rectTransform.anchoredPosition = new Vector2(-18f, -92f - more);
        // Life left in the player's colour, what went this round in red
        Image track = CourseUI.Panel("Track", row.transform, new Color(0f, 0f, 0f, 0.13f));
        track.raycastTarget = false;
        CourseUI.Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(60f, -124f - more), new Vector2(334f, 14f));
        Bar(track, new Color(0.75f, 0.22f, 0.17f, 0.45f), r.lifeBefore / (float)GuessPlaceGame.Lives);
        line.barColour = CourseUI.Panel("Life", track.transform, r.color);
        line.barColour.raycastTarget = false;
        line.bar = line.barColour.rectTransform;
        CourseUI.Stretch(line.bar);
        line.left = Put(row, "", 22, CourseUI.Ink, -18f, 115f + more, 134f, 32f, TextAlignmentOptions.MidlineRight);
        line.left.rectTransform.pivot = new Vector2(1f, 0.5f);
        line.left.rectTransform.anchoredPosition = new Vector2(-18f, -131f - more);
        LineAt(line, 1f, true, 1f, 100f);
        return line;
    }

    // The whole team, a name on each line, for when the mouse is on it. Null without teams
    static string Everybody(GuessRow team)
    {
        if (team.members == null) return null;
        List<string> names = team.members.FindAll(m => !m.me).ConvertAll(m => m.name);
        if (team.me) names.Insert(0, "You");
        return "<b>" + team.name + "</b>\n" + string.Join("\n", names);
    }

    // "Anna, Bo and you"; without room for all of them (in letters): "You, Anna and 8 more"
    static string Members(GuessRow team, int room)
    {
        List<string> names = team.members.FindAll(m => !m.me).ConvertAll(m => m.name);
        if (team.me) names.Add("you");
        string all = And(names);
        if (all.Length <= room) return all;
        if (team.me)
        {
            names.RemoveAt(names.Count - 1);
            names.Insert(0, "You");
        }
        return GuessPlaceGame.Some(names, room);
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
            // (2026-12-29, Anders played on a chosen map and wondered where his result was)
            CourseUI.SetButtonText(board, "Leaderboard  <size=78%>(this game does not count)</size>");
            HoverTip.Add(board, "This game is not on the leaderboard: " + GuessBest.WhyNot(guessSetup) + ".");
            return;
        }
        if (guessPlacing == null) return;
        GuessPlacing placing = await guessPlacing;
        if (this == null || board == null || placing == null || placing.place <= 0) return;
        string list = GuessBest.ListName(guessSetup.level, guessSetup.terrain);
        CourseUI.SetButtonText(board, placing.record ? "New best: " + CompetitionFlow.Ordinal(placing.place) + " of " + placing.of + " on " + list
            : "Your best is " + CompetitionFlow.Ordinal(placing.place) + " of " + placing.of + " on " + list);
    }

    // ---- The end ----

    // A player in the list at the end: the points, or the life left as a bar (2026-12-29, Anders)
    void AddStanding(RectTransform list, GuessRow r, List<GuessRow> rows)
    {
        int place = 1, wins = 0;
        foreach (GuessRow other in rows) if (GuessBehind(r, other)) place++;
        foreach (GuessRound round in guessRounds) if (round.sides.Exists(x => x.id == r.id && x.closest)) wins++;
        if (guessKnock)
        {
            Image one = ResultRow(list, 78f, r.me);
            Put(one, place.ToString(), 26, CourseUI.Ink, 18f, 10f, 44f, 34f, TextAlignmentOptions.MidlineLeft);
            Dot(one, r.color, 60f, 18f);
            Put(one, r.Called, 26, CourseUI.Ink, 90f, 10f, 230f, 34f, TextAlignmentOptions.MidlineLeft).overflowMode = TextOverflowModes.Ellipsis;
            Put(one, KnockEnd(r), 24, r.life > 0 ? CourseUI.Forest : CourseUI.InkMuted, -18f, 10f, 200f, 34f, TextAlignmentOptions.MidlineRight);
            Put(one, "Closest " + (wins == 1 ? "once" : wins + " times"), 20, CourseUI.InkMuted, 60f, 42f, 300f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            return;
        }
        float more = r.members != null ? 28f : 0f;
        Image row = ResultRow(list, (guessLives ? 108f : 84f) + more, r.me);
        string everybody = Everybody(r);
        if (everybody != null)
        {
            row.raycastTarget = true;
            HoverTip.Add(row, everybody);
        }
        if (more > 0f) Put(row, Members(r, 43), 20, CourseUI.InkMuted, 60f, guessLives ? 100f : 75f, 440f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal).overflowMode = TextOverflowModes.Ellipsis;
        Put(row, place.ToString(), 26, CourseUI.Ink, 18f, 12f, 44f, 34f, TextAlignmentOptions.MidlineLeft);
        Dot(row, r.color, 60f, 20f);
        Put(row, r.Called, 26, CourseUI.Ink, 90f, 12f, 230f, 34f, TextAlignmentOptions.MidlineLeft);
        Put(row, guessLives ? Many(r.life) + " life" : Many(r.total) + " p", 26, CourseUI.Ink, -18f, 12f, 180f, 34f, TextAlignmentOptions.MidlineRight);
        float under = 47f;
        if (guessLives)
        {
            Image track = CourseUI.Panel("Track", row.transform, new Color(0f, 0f, 0f, 0.13f));
            track.raycastTarget = false;
            CourseUI.Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(60f, -52f), new Vector2(446f, 14f));
            Bar(track, r.color, r.life / (float)GuessPlaceGame.Lives);
            under = 72f;
            if (r.outRound > 0) Put(row, "Out in round " + r.outRound, 20, CourseUI.InkMuted, 60f, under, 240f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        }
        Put(row, (guessLives ? "<i>" + Many(r.total) + " p</i>  ·  " : "") + "Closest " + (wins == 1 ? "once" : wins + " times"), 20, CourseUI.InkMuted, -18f, under, 300f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
    }

    void LookAtRound(GuessRound round)
    {
        if (round == null) return;
        GuessRow mine = round.rows.Find(r => r.me);
        bool pin = mine != null && mine.pin;
        Look(new LookPlace
        {
            map = round.map, start = round.start, pin = pin ? mine.at : (CoursePoint?)null, yaw = round.yaw, color = TrackColour(),
            title = "Round " + round.number + "  ·  " + round.map.displayName,
            under = pin ? "Your guess: " + Many(mine.points) + " p, " + Metres(mine.metres) + " off" : "Where the round began"
        });
    }

    void ShowGuessEnd()
    {
        guessEnded = true;
        guessPlaying = false;
        guessShown = true;
        GuessPay();
        List<GuessRow> rows = GuessStandings();
        GuessRow mine = rows.Find(r => r.me);
        bool alone = rows.Count <= 1, contest = ContestRun.Active != null;
        string heading = rows.Count == 0 ? "The game is over" : alone ? Many(myTotal) + " points" : rows[0].me ? (guessTeams ? "Your team won!" : "You won!") : rows[0].name + " won";
        string under = rows.Count == 0 ? "" : contest ? "of " + Many(GuessPlaceGame.MaxPoints * guessRounds.Count) + "  ·  " + ContestRun.SpanName(ContestRun.Active) : alone ? (guessRecord ? "Your best so far on " : "of " + Many(GuessPlaceGame.MaxPoints * guessRounds.Count) + "  ·  ") + guessSetup.level
            : mine != null && !watchOnly && !rows[0].me ? Came : "After " + guessRounds.Count + (guessRounds.Count == 1 ? " round" : " rounds");
        GuessResultPage(heading, under);

        // Which round or which map is shown: the rounds by number, and under them the maps, each with all its rounds on it
        // (2026-12-29, Anders). First the common results page (ResultsPage), over all this
        float down = 130f;
        RectTransform list = null;
        var ofRound = new Dictionary<GuessRound, Button>();
        // Together: everybody's result, or how it went in the round one looks at
        void ListOf(GuessRound round)
        {
            if (alone || list == null) return;
            foreach (Transform child in list) Destroy(child.gameObject);
            if (round == null)
            {
                foreach (GuessRow r in rows) AddStanding(list, r, rows);
                return;
            }
            TextMeshProUGUI about = CourseUI.Text("Round", list, "<b>Round " + round.number + "</b>  ·  " + round.map.displayName + "\n<color=#5B7563>" + WhoWasClosest(round) + "</color>", 22, CourseUI.Ink);
            about.richText = true;
            CourseUI.Size(about, 62);
            int place = 0;
            foreach (GuessRow r in round.sides) AddResultRow(list, r, ++place);
        }
        if (guessRounds.Count > 0)
        {
            var maps = new List<MapDefinition>();
            foreach (GuessRound round in guessRounds) if (!maps.Contains(round.map)) maps.Add(round.map);
            var buttons = new List<Button>();
            GuessRound lookAt = null;
            Button threeD = GuessResultsView.LookButton(guessResultMap, () => LookAtRound(lookAt));
            void Pick(Button b, System.Action show, GuessRound round)
            {
                foreach (Button other in buttons) CourseUI.SetButtonColor(other, other == b ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
                guessResults.Shown = false;
                lookAt = round;
                threeD.gameObject.SetActive(round != null);
                show();
                ListOf(round);
            }
            void Add(Transform line, string name, float size, System.Action show, GuessRound round = null)
            {
                Button b = null;
                b = CourseUI.Button(name, line, name, CourseUI.ButtonKind.Light, () => Pick(b, show, round), size);
                buttons.Add(b);
            }
            RectTransform picks = GuessPicks("Rounds", guessRounds.Count, 7, ref down);
            foreach (GuessRound round in guessRounds)
            {
                GuessRound shown = round;
                Add(picks, round.number.ToString(), 22, () => DrawGuessRound(shown, true), shown);
                ofRound[round] = buttons[buttons.Count - 1];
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
        }
        else guessResultMap.Show(mapDef);
        list = GuessCardList(down, 116f);
        if (alone)
        {
            // Alone: every round's points
            foreach (GuessRound round in guessRounds)
            {
                GuessRow r = round.rows.Find(x => x.me);
                if (r == null) continue;
                Image row = ResultRow(list, 84f, false);
                Put(row, "Round " + round.number, 26, CourseUI.Ink, 20f, 12f, 220f, 34f, TextAlignmentOptions.MidlineLeft);
                Put(row, Many(r.points) + " p", 26, PointsInk(r.points), -18f, 12f, 160f, 34f, TextAlignmentOptions.MidlineRight);
                Put(row, round.map.displayName, 20, CourseUI.InkMuted, 20f, 47f, 340f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
                Put(row, r.pin ? Metres(r.metres) : "No guess", 20, CourseUI.InkMuted, -18f, 47f, 160f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
            }
        }
        ListOf(null);
        Button toResults = CourseUI.Button("Results", guessCard, "Back to the results", CourseUI.ButtonKind.Primary, () => guessResults.Shown = true, 28);
        PlaceCardButton(toResults);

        // ---- The results ----
        string kind = GuessPlaceGame.Title + "  ·  " + guessSetup.level + "  ·  " + (guessRounds.Count == 1 ? "1 round" : guessRounds.Count + " rounds") + (guessKnock ? "  ·  elimination" : guessLives ? "  ·  with lives" : "") + (guessTeams ? "  ·  " + rows.Count + " teams" : "");
        guessResults = ResultsPage.Create(guessCanvas.transform, "Results", contest ? kind + "  ·  " + ContestRun.SpanName(ContestRun.Active) : kind);
        void OnMap(GuessRound round) => ofRound[round].onClick.Invoke();
        FillGuessResults(rows);
        int most = GuessPlaceGame.MaxPoints * Mathf.Max(1, guessRounds.Count);
        string mineSays = rows.Count == 0 ? "The game is over" : alone ? Many(myTotal) + " of " + Many(most) + " points" + (guessRecord && !contest ? "\n<size=70%><color=#E8742A>Your best so far</color></size>" : "")
            : mine == null || watchOnly ? "You watched this game" : guessPlace == 1 && rows[0].me ? (guessTeams ? "Your team won!" : "You won!") : Came;
        bool money = guessPaid && !watchOnly && !contest && mine != null;
        var lines = new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>("Time played", guessPaidTime) };
        if (guessPlaceOf > 1) lines.Add(new KeyValuePair<string, int>(CompetitionFlow.Ordinal(guessPlace) + " place of " + guessPlaceOf, guessPaidPlace));
        if (guessKnock && guessPaidTips > 0)
        {
            int bonus = mine != null && KnockBestTipster(mine.id) ? GuessPlaceGame.Knock.BestTipsterMoney : 0;
            lines.Add(new KeyValuePair<string, int>("Right tips: " + knockRight, guessPaidTips - bonus));
            if (bonus > 0) lines.Add(new KeyValuePair<string, int>("Best tipster", bonus));
        }
        guessResults.Mine(mineSays, money ? guessPaidTime + guessPaidPlace + guessPaidTips : -1, lines, true);
        if (guessRounds.Count > 0)
        {
            guessResults.Choice("The rounds on the map", () => OnMap(guessRounds[0]), "Where each round began, and everybody's guesses");
            guessResults.Choice("3D view", () =>
            {
                var places = new List<KeyValuePair<string, System.Action>>();
                foreach (GuessRound round in guessRounds)
                {
                    GuessRound shown = round;
                    places.Add(new KeyValuePair<string, System.Action>(round.number.ToString(), () => LookAtRound(shown)));
                }
                ResultsPage.Pick("Which round?", "Stand where it began and look round", places);
            }, "Stand where a round began and look round");
        }
        // Alone: how one stands on the leaderboard
        if (alone && !Online && !contest) ShowPlacing(guessResults.Choice("Leaderboard on " + GuessBest.ListName(guessSetup.level, guessSetup.terrain), () => GuessLeaderboard.Open(guessSetup.level, guessSetup.terrain)));
        guessFooter = null;
        guessNext = null;
        ResultTick();
    }

    string Came => (guessTeams ? "Your team came " : "You came ") + CompetitionFlow.Ordinal(guessPlace) + " of " + guessPlaceOf;

    ResultsPage guessResults;
    string guessFooter;
}
