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

// The teams in "Where did you start?" and in the relay in 3D, when they are not drawn by lot (2026-12-30 and 31, Anders): a card with every
// team and who is in it. Either everyone picks a team (a click on it), or the host puts everybody in one: a click on a player and then
// on a team. In the relay a team's legs are there too, and one picks which to run. It can all be changed until the game starts; what
// nobody has picked by then is drawn by lot (GuessPlaceGame.Deal, RunRelay.DealLegs). The menu comes up by itself (GuessTeamStrip).
public class GuessTeamPicker : MonoBehaviour
{
    static GuessTeamPicker open;
    RectTransform list, chips;
    string shown;
    float next;
    int chosen;         // the player the host places now (PlayerId)
    readonly Dictionary<int, float> placedAt = new Dictionary<int, float>();      // those just placed: it takes a moment before it is seen here

    // The teams there are to pick among in this lobby now; 0: none, or they are drawn by lot
    public static int Pickable
    {
        get
        {
            ExtraMode modes = LobbySettingsUI.Modes;
            return InTeams(modes) && GuessPlaceGame.Setup.From(modes).pickTeams ? TeamsNow(modes) : 0;
        }
    }

    // The host puts everybody in a team
    public static bool HostPlaces => Pickable > 0 && GuessPlaceGame.Setup.From(LobbySettingsUI.Modes).hostTeams;

    // The relay's legs, one of which everybody picks; 0: no legs to pick
    public static int Legs => Pickable > 0 && RunRelay.In(LobbySettingsUI.Modes) ? RunRelay.LegsIn(LobbySettingsUI.Modes) : 0;

    // "Where did you start?" and the relay in 3D are played in teams
    public static bool InTeams(ExtraMode modes) => (modes & ExtraMode.Guess) != 0 || RunRelay.In(modes);

    public static int TeamsNow(ExtraMode modes)
    {
        int wanted = GuessPlaceGame.Setup.From(modes).teams, players = wanted > 0 ? ExtraModes.PlayersInLobby() : 0;
        return players < 2 ? 0 : RunRelay.In(modes) ? RunRelay.TeamsIn(modes) : GuessPlaceGame.TeamsFor(wanted, players);
    }

    static bool Here(NetworkPlayer p) => p != null && p.Object != null && p.Object.IsValid;
    static int Id(NetworkPlayer p) => p.Object.StateAuthority.PlayerId;

    // The team a player is in, 0 for none (also one that is no longer there)
    public static int PickOf(NetworkPlayer p)
    {
        int teams = Pickable;
        return Here(p) && p.guessTeamPick >= 1 && p.guessTeamPick <= teams ? p.guessTeamPick : 0;
    }

    // The legs a player has picked, a bit for each. When two in a team have the same, it is the one's with the lowest id, as in RunRelay.DealLegs
    public static int LegsOf(NetworkPlayer p)
    {
        int legs = Legs, team = legs > 0 ? PickOf(p) : 0;
        if (team == 0) return 0;
        int mask = p.runRelayPick & (1 << legs) - 1;
        foreach (NetworkPlayer other in NetworkPlayer.All())
            if (mask != 0 && Here(other) && Id(other) < Id(p) && PickOf(other) == team) mask &= ~other.runRelayPick;
        return mask;
    }

    // "Leg 2", "Legs 1 and 3"
    public static string LegText(int mask)
    {
        var numbers = new List<string>();
        for (int l = 0; l < RunRelay.MostLegs; l++) if ((mask >> l & 1) != 0) numbers.Add((l + 1).ToString());
        if (numbers.Count == 0) return "";
        if (numbers.Count == 1) return "Leg " + numbers[0];
        return "Legs " + string.Join(", ", numbers.GetRange(0, numbers.Count - 1)) + " and " + numbers[numbers.Count - 1];
    }

    // The legs one has after a click on a leg. Again: not that one. In a team with fewer runners than legs one can have more than one
    public static int LegsAfter(int mine, int leg, int legs, int inTeam)
    {
        int bit = 1 << leg, many = 0;
        if ((mine & bit) != 0) return mine & ~bit;
        for (int l = 0; l < legs; l++) if ((mine >> l & 1) != 0) many++;
        return many < legs - inTeam + 1 ? mine | bit : bit;
    }

    static bool Mine(NetworkPlayer p) => p.Object.HasStateAuthority;
    static bool Placing => HostPlaces && CompetitionFlow.LocalIsHost();

    // The host, at Start game: everybody in one team is no game
    public static string StartProblem(ExtraMode modes)
    {
        if (!InTeams(modes)) return null;
        int teams = GuessPlaceGame.Setup.From(modes).pickTeams ? TeamsNow(modes) : 0, legs = RunRelay.In(modes) ? RunRelay.LegsIn(modes) : int.MaxValue;
        if (teams == 0) return null;
        var picks = new List<int>();
        foreach (NetworkPlayer p in NetworkPlayer.All())
            if (Here(p)) picks.Add(p.guessTeamPick >= 1 && p.guessTeamPick <= teams ? p.guessTeamPick : 0);
        return Problem(picks, teams, legs);
    }

    public static string Problem(List<int> picks, int teams, int legs)
    {
        for (int t = 1; t <= teams; t++)
        {
            int many = picks.FindAll(p => p == t).Count;
            if (many > legs) return "The " + GuessPlaceGame.TeamName(t) + " has " + many + " runners but there are only " + legs + " legs. Someone has to change team.";
            if (many == picks.Count) return "Everybody is in the " + GuessPlaceGame.TeamName(t) + ". Someone has to change team.";
        }
        return null;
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

    const float Gap = 12f, NameLine = 27f, LegRow = 42f, Tile = 436f, ChipRow = 48f;
    const int LineRoom = 34, MostLines = 6;      // letters in a line of names; lines on a team's card
    const int ChipsWide = 4, MostChipRows = 3;
    RectTransform cardRect;
    GridLayoutGroup grid;
    TextMeshProUGUI title, hint;
    LayoutElement chipRoom;
    Button rest;

    static GridLayoutGroup GridOf(RectTransform list, int columns)
    {
        VerticalLayoutGroup column = list.GetComponent<VerticalLayoutGroup>();
        if (column != null) DestroyImmediate(column);
        GridLayoutGroup made = list.gameObject.AddComponent<GridLayoutGroup>();
        made.spacing = new Vector2(Gap, Gap);
        made.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        made.constraintCount = columns;
        return made;
    }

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
        title = CourseUI.Text("Title", card.transform, "", 38, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(title, 50);
        hint = CourseUI.Text("Hint", card.transform, "", 21, CourseUI.InkMuted);
        CourseUI.Size(hint, 30);
        // The host's players to put in teams
        chips = CourseUI.ScrollList("Players", card.transform, out ScrollRect people);
        GridOf(chips, ChipsWide).cellSize = new Vector2((2 * Tile + Gap - (ChipsWide - 1) * Gap) / ChipsWide, ChipRow);
        chipRoom = CourseUI.Size(people, 100);
        FastScroll.Add(people)?.OnLightCard();
        list = CourseUI.ScrollList("Teams", card.transform, out ScrollRect scroll);
        grid = GridOf(list, 2);
        CourseUI.Size(scroll, 100).flexibleHeight = 1;
        FastScroll.Add(scroll)?.OnLightCard();
        RectTransform buttons = CourseUI.Rect("Buttons", card.transform);
        CourseUI.Size(buttons, 62);
        CourseUI.Row(buttons.gameObject, 12, new RectOffset(0, 0, 0, 0));
        rest = CourseUI.Button("Rest", buttons, "Place the rest by lot", CourseUI.ButtonKind.Light, PlaceRest, 24);
        CourseUI.Size(rest, 62, 0, 1);
        CourseUI.Size(CourseUI.Button("Done", buttons, "Done", CourseUI.ButtonKind.Primary, Close, 24), 62, 0, 1);
        Fill();
    }

    void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.2f;
        if (Pickable == 0) Close();         // the host has changed the game, or the others have left
        else Fill();
    }

    static List<NetworkPlayer> Players()
    {
        var players = new List<NetworkPlayer>();
        foreach (NetworkPlayer p in NetworkPlayer.All()) if (Here(p)) players.Add(p);
        players.Sort((a, b) => Id(a).CompareTo(Id(b)));
        return players;
    }

    // A player is put in a team, by itself or by the host
    void Put(NetworkPlayer p, int team, int legs)
    {
        if (!Here(p)) return;
        bool had = PickOf(p) > 0;
        if (Mine(p))
        {
            p.guessTeamPick = team;
            p.runRelayPick = legs;
        }
        else if (Placing) p.RPC_PlaceInTeam(team, legs);
        placedAt[Id(p)] = Time.unscaledTime;
        // The host goes on with the next one without a team
        if (Placing && !had)
        {
            NetworkPlayer left = Players().Find(Waits);
            if (left != null) chosen = Id(left);
        }
        next = 0f;
        shown = null;
    }

    bool Waits(NetworkPlayer p) => PickOf(p) == 0 && !(placedAt.TryGetValue(Id(p), out float at) && Time.unscaledTime - at < 2f);

    void PlaceRest()
    {
        List<NetworkPlayer> players = Players();
        int[] made = GuessPlaceGame.Deal(players.ConvertAll(PickOf).ToArray(), Pickable, new System.Random());
        for (int i = 0; i < players.Count; i++) if (Waits(players[i])) Put(players[i], made[i], 0);
    }

    // The one a click on a team or a leg is about: oneself, or the one the host has chosen
    NetworkPlayer Subject(List<NetworkPlayer> players)
    {
        if (!Placing) return players.Find(Mine);
        NetworkPlayer now = players.Find(p => Id(p) == chosen) ?? players.Find(Waits) ?? players.Find(Mine);
        chosen = now != null ? Id(now) : 0;
        return now;
    }

    static string NameOf(NetworkPlayer p) => Mine(p) ? "You" : BearMode.Name(p);

    void Fill()
    {
        int teams = Pickable, legs = Legs;
        bool placing = Placing, locked = HostPlaces && !placing;
        List<NetworkPlayer> players = Players();
        NetworkPlayer subject = Subject(players);
        var now = new System.Text.StringBuilder().Append(teams).Append('/').Append(legs).Append(placing).Append(locked).Append(chosen);
        foreach (NetworkPlayer p in players) now.Append('|').Append(PickOf(p)).Append('.').Append(LegsOf(p)).Append(BearMode.Name(p)).Append(Mine(p));
        if (now.ToString() == shown) return;
        shown = now.ToString();
        foreach (Transform child in list) Destroy(child.gameObject);
        foreach (Transform child in chips) Destroy(child.gameObject);

        title.text = placing ? "Make the teams" : legs == 0 ? HostPlaces ? "The teams" : "Pick your team" : locked ? "Pick your leg" : "Pick your team and leg";
        hint.text = placing ? "Click a player, then " + (legs > 0 ? "a team, or a leg in it." : "the team to put them in.")
            : legs > 0 ? locked ? "The host makes the teams. Click the leg you want to run in yours." : "Click a team, and the leg you want to run in it."
            : locked ? "The host makes the teams." : "You see your team's pins on the map. The one closest to the start counts for all of you.";
        int chipRows = placing ? Mathf.Min(MostChipRows, (players.Count + ChipsWide - 1) / ChipsWide) : 0;
        chipRoom.gameObject.SetActive(placing);
        chipRoom.preferredHeight = chipRoom.minHeight = chipRows * (ChipRow + Gap);
        rest.gameObject.SetActive(placing);
        rest.interactable = players.Exists(p => PickOf(p) == 0);
        if (placing) foreach (NetworkPlayer p in players) AddChip(p, p == subject);

        // Two teams beside each other, all as high as the largest one needs; when it is too much the list scrolls
        List<string> NamesIn(int team) => players.FindAll(p => PickOf(p) == team && (legs == 0 || LegsOf(p) == 0)).ConvertAll(NameOf);
        int names = legs > 0 ? 1 : 2, columns = legs > 4 ? 2 : 1, legRows = (legs + columns - 1) / columns;
        for (int t = 1; t <= teams; t++) names = Mathf.Max(names, Mathf.Min(legs > 0 ? 2 : MostLines, Mathf.CeilToInt((string.Join(", ", NamesIn(t)).Length + (legs > 0 ? 12 : 0)) / (float)LineRoom)));
        float tile = 74f + names * NameLine + legRows * LegRow;
        grid.cellSize = new Vector2(Tile, tile);
        cardRect.sizeDelta = new Vector2(980f, 60 + 50 + 30 + 62 + 36 + (placing ? chipRows * (ChipRow + Gap) + 12 : 0) + Mathf.Min(placing ? 560f : 700f, (teams + 1) / 2 * (tile + Gap)));
        for (int t = 1; t <= teams; t++)
        {
            int team = t;
            List<NetworkPlayer> inIt = players.FindAll(p => PickOf(p) == team);
            bool mine = inIt.Exists(Mine), into = subject != null && inIt.Contains(subject), full = legs > 0 && inIt.Count >= legs && !into;
            Color colour = GuessPlaceGame.TeamColour(team);
            // One's own team: a border in its colour
            Image back = CourseUI.Panel(GuessPlaceGame.TeamName(team), list, mine ? colour : Color.white);
            Button button = Clickable(back, () =>
            {
                if (!into) Put(subject, team, 0);
            });
            button.interactable = !locked && !full && subject != null;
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
            string state = mine ? "Your team" : full ? "Full" : inIt.Count == 0 ? locked ? "" : placing ? "Empty" : "Join" : inIt.Count + (inIt.Count == 1 ? " player" : " players");
            TextMeshProUGUI many = CourseUI.Text("Many", back.transform, state, 20, mine ? CourseUI.Forest : CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            CourseUI.Place(many.rectTransform, Vector2.one, Vector2.one, new Vector2(-22f, -14f), new Vector2(120f, 38f));
            for (int l = 0; l < legs; l++)
            {
                int leg = l;
                NetworkPlayer runs = inIt.Find(p => (LegsOf(p) >> leg & 1) != 0);
                bool can = subject != null && (runs == null || runs == subject) && (into || !locked && !full);
                float wide = (Tile - 44f - (columns - 1) * 8f) / columns;
                Image row = CourseUI.Panel("Leg " + (l + 1), back.transform, runs != null && runs == subject ? Color.Lerp(colour, Color.white, 0.55f) : runs != null ? CourseUI.Hex("ECE7D6") : Color.white);
                CourseUI.Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f + l / legRows * (wide + 8f), -58f - l % legRows * LegRow), new Vector2(wide, LegRow - 6f));
                Outline edge = row.gameObject.AddComponent<Outline>();
                edge.effectColor = CourseUI.FieldBorder;
                Clickable(row, () => Put(subject, team, LegsAfter(into ? LegsOf(subject) : 0, leg, legs, inIt.Count + (into ? 0 : 1)))).interactable = can;
                TextMeshProUGUI number = CourseUI.Text("Number", row.transform, columns == 1 ? "Leg " + (l + 1) : (l + 1).ToString(), 20, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
                CourseUI.Stretch(number.rectTransform, 12, 0, 0, 0);
                TextMeshProUGUI whose = CourseUI.Text("Runner", row.transform, runs != null ? NameOf(runs) : can ? "Free" : "Nobody yet", 21, runs != null ? CourseUI.Ink : CourseUI.InkMuted, runs != null ? FontStyles.Bold : FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
                whose.richText = false;
                whose.enableWordWrapping = false;
                whose.overflowMode = TextOverflowModes.Ellipsis;
                CourseUI.Stretch(whose.rectTransform, columns == 1 ? 84 : 44, 8, 0, 0);
            }
            List<string> here = NamesIn(team);
            string text = here.Count > 0 ? (legs > 0 ? "No leg yet: " : "") + GuessPlaceGame.Some(here, LineRoom * names - (legs > 0 ? 12 : 0)) : legs == 0 || inIt.Count == 0 ? "Nobody yet" : "";
            TextMeshProUGUI who = CourseUI.Text("Who", back.transform, text, 21, here.Count == 0 ? CourseUI.InkMuted : CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
            who.richText = false;
            who.overflowMode = TextOverflowModes.Ellipsis;
            CourseUI.Place(who.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -58f - legRows * LegRow), new Vector2(390f, names * NameLine + 6f));
        }
    }

    static Button Clickable(Image back, UnityEngine.Events.UnityAction click)
    {
        Button button = back.gameObject.AddComponent<Button>();
        button.targetGraphic = back;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.94f, 0.94f, 0.94f);
        colors.pressedColor = new Color(0.85f, 0.85f, 0.85f);
        colors.disabledColor = Color.white;
        button.colors = colors;
        button.onClick.AddListener(click);
        return button;
    }

    // One player among those the host puts in teams, with the team's colour once in one
    void AddChip(NetworkPlayer p, bool on)
    {
        int id = Id(p), team = PickOf(p);
        Image back = CourseUI.Panel("Player", chips, on ? CourseUI.Accent : Color.white);
        Clickable(back, () =>
        {
            chosen = id;
            next = 0f;
        });
        if (team > 0)
        {
            Image dot = CourseUI.Panel("Colour", back.transform, GuessPlaceGame.TeamColour(team));
            dot.raycastTarget = false;
            CourseUI.Place(dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(22f, 22f));
        }
        TextMeshProUGUI name = CourseUI.Text("Name", back.transform, NameOf(p), 21, on ? Color.white : CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        name.richText = false;
        name.enableWordWrapping = false;
        name.overflowMode = TextOverflowModes.Ellipsis;
        CourseUI.Stretch(name.rectTransform, team > 0 ? 44 : 16, 10, 0, 0);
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
        bool picked = GuessPlaceGame.Setup.From(modes).pickTeams, relay = GuessTeamPicker.Legs > 0, hostPlaces = GuessTeamPicker.HostPlaces, host = CompetitionFlow.LocalIsHost();
        int teams = GuessTeamPicker.InTeams(modes) ? GuessTeamPicker.TeamsNow(modes) : 0;
        int mine = GuessTeamPicker.PickOf(NetworkPlayer.Local), legs = GuessTeamPicker.LegsOf(NetworkPlayer.Local);
        int without = 0;
        if (hostPlaces) foreach (NetworkPlayer p in NetworkPlayer.All()) if (p != null && p.Object != null && p.Object.IsValid && GuessTeamPicker.PickOf(p) == 0) without++;
        // With the host's teams the others have something to pick only in the relay, and first when they are in a team
        bool menu = teams > 0 && picked && (!hostPlaces || host || relay && mine > 0);
        if (teams == 0 || !picked)
        {
            asked = 0;
            wasOff = true;
        }
        // Once for every time the host turns it on, and again if one's team is gone. Not for one who comes back from a game with a team
        else if (menu && asked != teams && NetworkPlayer.Local != null)
        {
            bool on = asked == 0 && wasOff;
            asked = teams;
            if (on || mine == 0) GuessTeamPicker.Open();
        }
        string now = teams + "|" + picked + "|" + mine + "|" + legs + "|" + relay + hostPlaces + host + "|" + without;
        if (now == shown) return;
        shown = now;
        if (card != null) Destroy(card);
        card = null;
        if (teams == 0) return;
        Image panel = CourseUI.CardPanel("Teams", transform);
        CourseUI.Stretch(panel.rectTransform);
        card = panel.gameObject;
        string first = !picked ? teams + " random teams" : mine > 0 ? "You are in the " + GuessPlaceGame.TeamName(mine) : hostPlaces ? host ? "You make the teams" : "The host makes the teams" : "You have not picked a team yet";
        string second = !picked ? "The game draws them when it starts"
            : hostPlaces && host && without > 0 ? without + (without == 1 ? " player has" : " players have") + " no team yet"
            : mine == 0 ? hostPlaces ? "You will soon be in one" : "Else the game puts you in one"
            : !relay ? "One of " + teams + " teams" : legs == 0 ? "You have not picked a leg yet" : "You run " + GuessTeamPicker.LegText(legs).ToLowerInvariant() + " of " + GuessTeamPicker.Legs;
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, first, 26, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        title.enableWordWrapping = false;
        CourseUI.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(mine > 0 ? 66f : 28f, -18f), new Vector2(mine > 0 ? 340f : 380f, 38f));
        TextMeshProUGUI under = CourseUI.Text("Under", card.transform, second, 20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        under.enableWordWrapping = false;
        CourseUI.Place(under.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -60f), new Vector2(380f, 30f));
        if (mine > 0)
        {
            Image dot = CourseUI.Panel("Colour", card.transform, GuessPlaceGame.TeamColour(mine));
            dot.raycastTarget = false;
            CourseUI.Place(dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(28f, -24f), new Vector2(26f, 26f));
        }
        if (!menu) return;
        bool ready = hostPlaces && host ? without == 0 : mine > 0 && (!relay || legs != 0);
        string what = hostPlaces && host ? "Make teams" : mine == 0 ? "Pick team" : !relay ? "Change team" : legs == 0 ? "Pick leg" : hostPlaces ? "Change leg" : "Change";
        Button pick = CourseUI.Button("Pick", card.transform, what, ready ? CourseUI.ButtonKind.Light : CourseUI.ButtonKind.Primary, GuessTeamPicker.Open, 24);
        CourseUI.Place((RectTransform)pick.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(190f, 62f));
    }
}
