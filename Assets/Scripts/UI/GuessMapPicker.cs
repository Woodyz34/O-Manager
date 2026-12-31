using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The maps for "Where did you start?" when they are chosen and not random (2026-12-28, Anders: "en pop-up där jag kan söka på
// olika kartor jag vill använda"): a card with a search field and every map with its picture. Any number of them can be
// picked; with more than one the rounds go from map to map (GuessPlaceGame).
public class GuessMapPicker : MonoBehaviour
{
    class Row
    {
        public MapDefinition map;
        public Image back;
        public GameObject tick;
        public RawImage picture;
        public AspectRatioFitter fit;
    }

    readonly List<Row> rows = new List<Row>();
    readonly List<string> picked = new List<string>();
    readonly Dictionary<string, Button> filters = new Dictionary<string, Button>();
    string search = "", filter = "all";
    Button done, clear;
    TextMeshProUGUI none, hint;
    int most;                   // so many can be picked at most (0: any number)
    RectTransform list;
    Action<List<string>> chosen;
    Action closed;

    // alone: also this player's own maps (the others in a lobby would not have them). most: as many as there are rounds, 0 when
    // nobody knows how many there will be. chosen: with Use; closed: always, after it
    public static GuessMapPicker Open(Transform parent, bool alone, int most, List<string> now, Action<List<string>> chosen, Action closed)
    {
        RectTransform root = CourseUI.Rect("Choose maps", parent);
        CourseUI.Stretch(root);
        GuessMapPicker p = root.gameObject.AddComponent<GuessMapPicker>();
        p.most = most;
        p.chosen = chosen;
        p.closed = closed;
        p.Build(root, alone, now);
        return p;
    }

    // On its own, from the bar at the top of the lobby or the single player page: "Where did you start?" has no course to choose, only
    // maps. set gets the game modes with the chosen maps in them
    public static void OpenAlone(bool alone, ExtraMode modes, Action<ExtraMode> set)
    {
        GameObject go = new GameObject("Choose maps", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        GuessPlaceGame.Setup setup = GuessPlaceGame.Setup.From(modes);
        Open(go.transform, alone, alone || setup.fiveRounds || !GuessPlaceGame.Several ? GuessPlaceGame.Rounds : 0, GuessPlaceGame.Picked, maps =>
        {
            GuessPlaceGame.Picked = maps;
            setup.terrain = GuessPlaceGame.Terrain.Chosen;
            ExtraMode now = setup.Into(modes);
            PlayerPrefs.SetInt(ModesPopup.GuessKey, (int)(now & ExtraModes.GuessBits));
            set(now);
        }, () => Destroy(go));
    }

    void Build(RectTransform root, bool alone, List<string> now)
    {
        Image dim = CourseUI.Panel("Dim", root, new Color(0f, 0f, 0f, 0.45f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(Close);
        Image card = CourseUI.CardPanel("Card", root);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900, 940));
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 12, new RectOffset(40, 40, 30, 30));
        CourseUI.Size(CourseUI.Text("Title", card.transform, "Choose maps", 38, CourseUI.Ink, FontStyles.Bold), 50);
        hint = CourseUI.Text("Hint", card.transform, "", 21, CourseUI.InkMuted);
        CourseUI.Size(hint, 30);
        Hint(false);
        TMP_InputField field = CourseUI.Input("Search", card.transform, "Search for a map", 40, text => { search = text.Trim(); Filter(); });
        CourseUI.Size(field, 56);
        RectTransform line = CourseUI.Rect("Filters", card.transform);
        CourseUI.Size(line, 48);
        CourseUI.Row(line.gameObject, 10, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        foreach (var f in new[] { ("all", "All maps"), ("forest", "Forest"), ("sprint", "Sprint") })
        {
            string key = f.Item1;
            filters[key] = CourseUI.Button(f.Item2, line, f.Item2, CourseUI.ButtonKind.Light, () => { filter = key; Filter(); }, 22);
            CourseUI.Size(filters[key], 48, 0, 1);
        }

        list = CourseUI.ScrollList("Maps", card.transform, out ScrollRect scroll);
        CourseUI.Column(list.gameObject, 8, new RectOffset(2, 14, 2, 2));
        CourseUI.Size(scroll, 300).flexibleHeight = 1;
        FastScroll.Add(scroll)?.OnLightCard();
        foreach (MapDefinition m in GuessPlaceGame.Offered(alone))
        {
            if (now.Contains(m.id) && (most <= 0 || picked.Count < most)) picked.Add(m.id);
            AddRow(m);
        }
        none = CourseUI.Text("None", list, "No maps match.", 22, CourseUI.InkMuted, FontStyles.Italic);
        CourseUI.Size(none, 44);

        RectTransform buttons = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Size(buttons, 62);
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        clear = CourseUI.Button("Clear", buttons, "Clear", CourseUI.ButtonKind.Light, () => { picked.Clear(); Hint(false); Marks(); }, 24);
        CourseUI.Size(clear, 62, 0, 1);
        done = CourseUI.Button("Use", buttons, "", CourseUI.ButtonKind.Primary, () => { chosen?.Invoke(new List<string>(picked)); Close(); }, 24);
        CourseUI.Size(done, 62, 0, 2);
        Filter();
        Marks();
        StartCoroutine(Pictures());
        field.ActivateInputField();
    }

    void AddRow(MapDefinition m)
    {
        Image back = CourseUI.Panel(m.displayName, list, Color.white);
        CourseUI.Size(back, 92);
        Button button = back.gameObject.AddComponent<Button>();
        button.targetGraphic = back;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.94f, 0.94f, 0.94f);
        colors.pressedColor = new Color(0.85f, 0.85f, 0.85f);
        button.colors = colors;
        button.onClick.AddListener(() =>
        {
            bool full = false;
            if (!picked.Remove(m.id))
            {
                full = most > 0 && picked.Count >= most;
                if (!full) picked.Add(m.id);
            }
            Hint(full);
            Marks();
        });
        Image frame = CourseUI.Panel("Picture", back.transform, new Color(0f, 0f, 0f, 0.07f), false);
        frame.raycastTarget = false;
        CourseUI.Place(frame.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(116f, 76f));
        frame.gameObject.AddComponent<RectMask2D>();
        RectTransform inside = CourseUI.Rect("Map", frame.transform);
        CourseUI.Stretch(inside);
        RawImage picture = inside.gameObject.AddComponent<RawImage>();
        picture.raycastTarget = false;
        picture.enabled = false;
        AspectRatioFitter fit = inside.gameObject.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        TextMeshProUGUI name = CourseUI.Text("Name", back.transform, m.displayName + "\n<size=80%><color=" + (m.IsSprint ? "#E8742A>Sprint" : "#3F7D54>Forest") + "</color></size>",
            25, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Stretch(name.rectTransform, 146, 80, 6, 6);
        name.enableWordWrapping = false;
        Image tick = CourseUI.Panel("Picked", back.transform, CourseUI.Forest);
        tick.raycastTarget = false;
        CourseUI.Place(tick.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-22f, 0f), new Vector2(40f, 40f));
        // (the tick is drawn: the game's font has none)
        Stroke(tick.transform, new Vector2(-6.5f, -4f), 15f, -45f);
        Stroke(tick.transform, new Vector2(4f, 0.5f), 25f, 50f);
        rows.Add(new Row { map = m, back = back, tick = tick.gameObject, picture = picture, fit = fit });
    }

    void Hint(bool full)
    {
        hint.text = full ? "There are " + most + " rounds, so " + most + " maps at most. Click a picked map to take it away."
            : most > 0 ? "Pick up to " + most + " maps. Every one of them is played." : "Pick as many as you like. All are played once before any comes again.";
        hint.color = full ? CourseUI.Accent : CourseUI.InkMuted;
    }

    static void Stroke(Transform parent, Vector2 at, float length, float angle)
    {
        Image bar = CourseUI.Panel("Stroke", parent, Color.white, false);
        bar.raycastTarget = false;
        CourseUI.Place(bar.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), at, new Vector2(length, 5f));
        bar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    // The rows are made once and only shown or hidden, so that searching is instant
    void Filter()
    {
        int shown = 0;
        foreach (Row r in rows)
        {
            bool on = (filter == "all" || (filter == "sprint" ? r.map.IsSprint : r.map.IsForest))
                && (search.Length == 0 || System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(r.map.displayName, search, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0);
            if (r.back.gameObject.activeSelf != on) r.back.gameObject.SetActive(on);
            if (on) shown++;
        }
        if (none != null) none.gameObject.SetActive(shown == 0);
        foreach (KeyValuePair<string, Button> f in filters) CourseUI.SetButtonColor(f.Value, f.Key == filter ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
    }

    void Marks()
    {
        foreach (Row r in rows)
        {
            bool on = picked.Contains(r.map.id);
            r.tick.SetActive(on);
            r.back.color = on ? CourseUI.Hex("DDEBDD") : Color.white;
        }
        done.interactable = picked.Count > 0;
        clear.interactable = picked.Count > 0;
        CourseUI.SetButtonText(done, picked.Count == 0 ? "Pick a map" : picked.Count == 1 ? "Use this map" : "Use these " + picked.Count + " maps");
    }

    IEnumerator Pictures()
    {
        foreach (Row r in rows)
        {
            Texture2D t = MapPackages.LoadThumbnail(r.map.GetBackground(null));
            if (t == null) continue;
            r.picture.texture = t;
            r.fit.aspectRatio = t.width / Mathf.Max(1f, (float)t.height);
            r.picture.enabled = true;
            yield return null;
        }
    }

    void Close()
    {
        Destroy(gameObject);
        closed?.Invoke();
    }
}

// "Where did you start?" in teams, when everyone picks a team (2026-12-30, Anders: "alla ska få upp en meny för att välja vilket
// lag man vill vara i"): a card with every team and who is in it. A click on a team is one's choice, and it can be changed
// until the game starts. One who has not picked then is put in the smallest team (GuessPlaceGame.Deal). It comes up by
// itself for everybody when the host has chosen it, and again from the card in the lobby (GuessTeamStrip).
public class GuessTeamPicker : MonoBehaviour
{
    static GuessTeamPicker open;
    RectTransform list;
    string shown;
    float next;

    // The teams there are to pick among in this lobby now; 0: none, or they are not picked
    public static int Pickable
    {
        get
        {
            ExtraMode modes = LobbySettingsUI.Modes;
            if (!InTeams(modes)) return 0;
            GuessPlaceGame.Setup s = GuessPlaceGame.Setup.From(modes);
            return s.pickTeams ? TeamsNow(s) : 0;
        }
    }

    // "Where did you start?" and the relay in 3D are played in teams
    public static bool InTeams(ExtraMode modes) => (modes & ExtraMode.Guess) != 0 || RunRelay.In(modes);

    public static int TeamsNow(GuessPlaceGame.Setup s)
    {
        int players = s.teams > 0 ? ExtraModes.PlayersInLobby() : 0;
        return players > 1 ? GuessPlaceGame.TeamsFor(s.teams, players) : 0;
    }

    static bool Here(NetworkPlayer p) => p != null && p.Object != null && p.Object.IsValid;

    // The team a player has picked, 0 for none (also one that is no longer there)
    public static int PickOf(NetworkPlayer p)
    {
        int teams = Pickable;
        return Here(p) && p.guessTeamPick >= 1 && p.guessTeamPick <= teams ? p.guessTeamPick : 0;
    }

    static void Pick(int team)
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (Here(local) && local.Object.HasStateAuthority) local.guessTeamPick = team;
    }

    // The host, at Start game: everybody in one team is no game
    public static string StartProblem(ExtraMode modes)
    {
        if (!InTeams(modes)) return null;
        GuessPlaceGame.Setup s = GuessPlaceGame.Setup.From(modes);
        int teams = s.pickTeams ? TeamsNow(s) : 0, first = 0;
        if (teams == 0) return null;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (!Here(p)) continue;
            int team = p.guessTeamPick >= 1 && p.guessTeamPick <= teams ? p.guessTeamPick : 0;
            if (team == 0 || first != 0 && team != first) return null;     // (one without gets another team)
            first = team;
        }
        return first == 0 ? null : "Everybody is in the " + GuessPlaceGame.TeamName(first) + ". Someone has to pick another team.";
    }

    public static bool IsOpen => open != null;

    public static void Open()
    {
        if (open != null || Pickable == 0) return;
        GameObject go = new GameObject("Pick your team", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 190;
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<GuessTeamPicker>();
        open.Build();
    }

    const float Gap = 12f, NameLine = 27f;
    const int LineRoom = 34, MostLines = 6;      // letters in a line of names; lines on a team's card
    RectTransform cardRect;
    GridLayoutGroup grid;

    void Build()
    {
        Image dim = CourseUI.Panel("Dim", transform, new Color(0f, 0f, 0f, 0.45f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(Close);
        Image card = CourseUI.CardPanel("Card", transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(980, 400));
        cardRect = card.rectTransform;
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 12, new RectOffset(40, 40, 30, 30));
        CourseUI.Size(CourseUI.Text("Title", card.transform, "Pick your team", 38, CourseUI.Ink, FontStyles.Bold), 50);
        CourseUI.Size(CourseUI.Text("Hint", card.transform, RunRelay.In(LobbySettingsUI.Modes) ? "You run one leg each. The team with the best time together wins." : "You see your team's pins on the map. The one closest to the start counts for all of you.", 21, CourseUI.InkMuted), 30);
        list = CourseUI.ScrollList("Teams", card.transform, out ScrollRect scroll);
        VerticalLayoutGroup column = list.GetComponent<VerticalLayoutGroup>();
        if (column != null) DestroyImmediate(column);
        grid = list.gameObject.AddComponent<GridLayoutGroup>();
        grid.spacing = new Vector2(Gap, Gap);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 2;
        CourseUI.Size(scroll, 100).flexibleHeight = 1;
        FastScroll.Add(scroll)?.OnLightCard();
        Button done = CourseUI.Button("Done", card.transform, "Done", CourseUI.ButtonKind.Primary, Close, 24);
        CourseUI.Size(done, 62);
        Fill();
    }

    void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.2f;
        if (Pickable == 0) Close();         // the host has changed the game, or the others have left
        else Fill();
    }

    void Fill()
    {
        int teams = Pickable;
        var players = new List<NetworkPlayer>();
        foreach (NetworkPlayer p in NetworkPlayer.All()) if (Here(p)) players.Add(p);
        players.Sort((a, b) => a.Object.StateAuthority.PlayerId.CompareTo(b.Object.StateAuthority.PlayerId));
        var now = new System.Text.StringBuilder().Append(teams);
        foreach (NetworkPlayer p in players) now.Append('|').Append(PickOf(p)).Append(BearMode.Name(p)).Append(p.Object.HasStateAuthority);
        if (now.ToString() == shown) return;
        shown = now.ToString();
        foreach (Transform child in list) Destroy(child.gameObject);
        // Two teams beside each other, all as high as the largest one needs for its names; when it is too much the list scrolls
        List<string> NamesIn(int team) => players.FindAll(p => PickOf(p) == team).ConvertAll(p => p.Object.HasStateAuthority ? "You" : BearMode.Name(p));
        int names = 2;
        for (int t = 1; t <= teams; t++) names = Mathf.Max(names, Mathf.Min(MostLines, Mathf.CeilToInt(string.Join(", ", NamesIn(t)).Length / (float)LineRoom)));
        float tile = 74f + names * NameLine;
        grid.cellSize = new Vector2(436f, tile);
        cardRect.sizeDelta = new Vector2(980f, 60 + 50 + 30 + 62 + 36 + Mathf.Min(700f, (teams + 1) / 2 * (tile + Gap)));
        for (int t = 1; t <= teams; t++)
        {
            int team = t;
            List<NetworkPlayer> inIt = players.FindAll(p => PickOf(p) == team);
            bool mine = inIt.Exists(p => p.Object.HasStateAuthority);
            Color colour = GuessPlaceGame.TeamColour(team);
            // One's own team: a border in its colour
            Image back = CourseUI.Panel(GuessPlaceGame.TeamName(team), list, mine ? colour : Color.white);
            Button button = back.gameObject.AddComponent<Button>();
            button.targetGraphic = back;
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(0.94f, 0.94f, 0.94f);
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f);
            button.colors = colors;
            button.onClick.AddListener(() =>
            {
                Pick(team);
                next = 0f;
            });
            if (mine)
            {
                Image inside = CourseUI.Panel("Inside", back.transform, Color.Lerp(colour, Color.white, 0.86f));
                inside.raycastTarget = false;
                CourseUI.Stretch(inside.rectTransform, 5, 5, 5, 5);
            }
            Image dot = CourseUI.Panel("Colour", back.transform, colour);
            dot.raycastTarget = false;
            CourseUI.Place(dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f, -20f), new Vector2(26f, 26f));
            TextMeshProUGUI name = CourseUI.Text("Name", back.transform, GuessPlaceGame.TeamName(team), 27, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
            CourseUI.Place(name.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(62f, -14f), new Vector2(240f, 38f));
            TextMeshProUGUI many = CourseUI.Text("Many", back.transform, mine ? "Your team" : inIt.Count == 0 ? "Join" : inIt.Count + (inIt.Count == 1 ? " player" : " players"), 20, mine ? CourseUI.Forest : CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            CourseUI.Place(many.rectTransform, Vector2.one, Vector2.one, new Vector2(-22f, -14f), new Vector2(120f, 38f));
            List<string> here = NamesIn(team);
            TextMeshProUGUI who = CourseUI.Text("Who", back.transform, here.Count == 0 ? "Nobody yet" : GuessPlaceGame.Some(here, LineRoom * names), 21, here.Count == 0 ? CourseUI.InkMuted : CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            who.richText = false;
            who.overflowMode = TextOverflowModes.Ellipsis;
            CourseUI.Place(who.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -58f), new Vector2(390f, names * NameLine + 6f));
        }
    }

    void Close()
    {
        if (open == this) open = null;
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (open == this) open = null;
    }
}

// The card about the teams at the bottom right of the lobby (where LampStrip is in a night race): how the teams are made, and
// one's own team with a button to change it. It also brings up GuessTeamPicker when the host turns picking on
public class GuessTeamStrip : MonoBehaviour
{
    GameObject card;
    string shown = "";
    float next;
    int asked;          // so many teams there were when the menu last came up by itself; 0: it has not
    bool wasOff;        // nobody had to pick a team, since this lobby page came up

    public static void Add(Transform page)
    {
        RectTransform rect = CourseUI.Rect("Team strip", page);
        CourseUI.Place(rect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-48f, 30f), new Vector2(640f, 112f));
        rect.gameObject.AddComponent<GuessTeamStrip>();
    }

    void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.2f;
        ExtraMode modes = LobbySettingsUI.Modes;
        GuessPlaceGame.Setup s = GuessPlaceGame.Setup.From(modes);
        int teams = GuessTeamPicker.InTeams(modes) ? GuessTeamPicker.TeamsNow(s) : 0;
        int mine = GuessTeamPicker.PickOf(NetworkPlayer.Local);
        if (teams == 0 || !s.pickTeams)
        {
            asked = 0;
            wasOff = true;
        }
        // Once for every time the host turns it on, and again if one's team is gone. Not for one who comes back from a game with a team
        else if (asked != teams && NetworkPlayer.Local != null)
        {
            bool on = asked == 0 && wasOff;
            asked = teams;
            if (on || mine == 0) GuessTeamPicker.Open();
        }
        string now = teams + "|" + s.pickTeams + "|" + mine;
        if (now == shown) return;
        shown = now;
        if (card != null) Destroy(card);
        card = null;
        if (teams == 0) return;
        Image panel = CourseUI.CardPanel("Teams", transform);
        CourseUI.Stretch(panel.rectTransform);
        card = panel.gameObject;
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, s.pickTeams ? mine > 0 ? "You are in the " + GuessPlaceGame.TeamName(mine) : "You have not picked a team yet" : teams + " random teams", 26, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        title.enableWordWrapping = false;
        CourseUI.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(mine > 0 ? 66f : 28f, -18f), new Vector2(mine > 0 ? 340f : 380f, 38f));
        TextMeshProUGUI under = CourseUI.Text("Under", card.transform, s.pickTeams ? mine > 0 ? "One of " + teams + " teams" : "Else the game puts you in one" : "The game draws them when it starts", 20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        under.enableWordWrapping = false;
        CourseUI.Place(under.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -60f), new Vector2(380f, 30f));
        if (!s.pickTeams) return;
        if (mine > 0)
        {
            Image dot = CourseUI.Panel("Colour", card.transform, GuessPlaceGame.TeamColour(mine));
            dot.raycastTarget = false;
            CourseUI.Place(dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -24f), new Vector2(26f, 26f));
        }
        Button pick = CourseUI.Button("Pick", card.transform, mine > 0 ? "Change team" : "Pick team", mine > 0 ? CourseUI.ButtonKind.Light : CourseUI.ButtonKind.Primary, GuessTeamPicker.Open, 24);
        CourseUI.Place((RectTransform)pick.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(190f, 62f));
    }
}
