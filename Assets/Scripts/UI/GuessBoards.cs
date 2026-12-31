using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Results of "Where did you start?" that are kept (2026-12-29, Anders): the best of everyone on each level, and the guess
// contests. Clicking somebody's result shows where each guess was, how far off, and on which maps.
//   GuessRecord       one player's five rounds, as they are sent to the cloud (Docs/cloud-code/Contests.js)
//   GuessBest         hands in one's own best on a level
//   GuessLeaderboard  the lists, a tab for each level
//   GuessResultsView  the maps with the starts and the guesses, for one player or for all in a contest

public class GuessRecord
{
    public class Round
    {
        public string map;
        public double[] s;      // the start: metres east and north
        public double[] p;      // the pin, null without one
        public float m;         // metres off
        public int pts;
        public float? y;        // the way one looked at the start, degrees from north (since 2026-12-29; for the 3D view)
    }

    public int v = 1;
    public string k = "guess";
    public List<Round> rounds = new List<Round>();

    public string Json() => JsonConvert.SerializeObject(this, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

    public static double[] At(CoursePoint p) => new[] { Math.Round(p.e, 1), Math.Round(p.n, 1) };

    public static CoursePoint Point(double[] at) => new CoursePoint(at[0], at[1]);

    // Null when it cannot be read
    public static GuessRecord Read(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            GuessRecord record = JsonConvert.DeserializeObject<GuessRecord>(json);
            record?.rounds?.RemoveAll(r => r == null || r.s == null || r.s.Length < 2);
            if (record == null || record.rounds == null || record.rounds.Count == 0) return null;
            foreach (Round r in record.rounds) if (r.p != null && r.p.Length < 2) r.p = null;
            return record;
        }
        catch (Exception e)
        {
            Debug.LogWarning("GuessRecord: unreadable result: " + e.Message);
            return null;
        }
    }
}

// A line in the list of a level
public class GuessBestRow
{
    public string playerId, name, terrain;
    public int score, place, limit;     // limit: seconds for each round, 0 none
    public long at;
    public bool me;
}

public class GuessPlacing
{
    public bool record;
    public int place, of, best;
}

public static class GuessBest
{
    // Only random maps count (with chosen ones one could play the same small map over and over), a new one every round (2026-12-31,
    // Anders: the best had five rounds on one easy sprint map), and only 2 minutes a round, so that all have had as long
    // (2026-12-29, Anders). The same rules in Docs/cloud-code/Contests.js (GUESS_LIMIT, guessSubmit)
    public const float Seconds = 120f;
    public static bool Counts(GuessPlaceGame.Setup setup) => RandomMaps(setup) && setup.newMaps && RightTime(setup);
    static bool RandomMaps(GuessPlaceGame.Setup setup) => setup.terrain != GuessPlaceGame.Terrain.Chosen;
    static bool RightTime(GuessPlaceGame.Setup setup) => GuessPlaceGame.Setup.Seconds[setup.time] == Seconds;

    // Why a game does not count: "only games with random maps and 2 min a round count"
    public static string WhyNot(GuessPlaceGame.Setup setup)
    {
        var needs = new List<string>();
        if (!RandomMaps(setup)) needs.Add("random maps");
        if (!RandomMaps(setup) || !setup.newMaps) needs.Add("a new map every round");
        if (!RightTime(setup)) needs.Add("2 min a round");
        string last = needs.Count > 0 ? needs[needs.Count - 1] : "";
        return "only games with " + (needs.Count > 1 ? string.Join(", ", needs.GetRange(0, needs.Count - 1)) + " and " : "") + last + " count";
    }

    // The same choices, changed so that the game counts
    public static GuessPlaceGame.Setup Counting(GuessPlaceGame.Setup setup)
    {
        if (!RandomMaps(setup)) setup.terrain = GuessPlaceGame.Terrain.Both;
        setup.newMaps = true;
        setup.time = Array.IndexOf(GuessPlaceGame.Setup.Seconds, Seconds);
        return setup;
    }

    // Three lists on each level (2026-12-31, Anders): forest maps, sprint maps, and both kinds in the same game
    public static readonly GuessPlaceGame.Terrain[] Kinds = { GuessPlaceGame.Terrain.Forest, GuessPlaceGame.Terrain.Sprint, GuessPlaceGame.Terrain.Both };
    public static GuessPlaceGame.Terrain Kind(GuessPlaceGame.Terrain t) => t == GuessPlaceGame.Terrain.Chosen ? GuessPlaceGame.Terrain.Both : t;
    public static string KindName(GuessPlaceGame.Terrain t) => Kind(t) == GuessPlaceGame.Terrain.Both ? "Mixed" : t.ToString();

    // The list's name in the cloud, "easy-forest". (The lists from before, "easy", are kept there but not shown: five rounds on
    // the same map counted on them)
    public static string List(GuessPlaceGame.Level level, GuessPlaceGame.Terrain t) => (level + "-" + KindName(t)).ToLowerInvariant();

    // "Easy, forest"
    public static string ListName(GuessPlaceGame.Level level, GuessPlaceGame.Terrain t) => level + ", " + KindName(t).ToLowerInvariant();

    static string UnsentKey(string level) => LocalPrefs.Key("Guess.Unsent." + level);

    class Waiting
    {
        public string name, terrain, rounds;
        public int score, limit;
    }

    // A result of a game played alone. Null when the cloud could not be reached: it is sent the next time the list is opened
    public static async Task<GuessPlacing> SendAsync(GuessPlaceGame.Setup setup, int score, GuessRecord record)
    {
        string level = List(setup.level, setup.terrain);
        string name = ContestsPage.PlayerName;
        var mine = new Waiting
        {
            name = string.IsNullOrEmpty(name) ? "Runner" : name, terrain = GuessPlaceGame.Setup.TerrainName(setup.terrain),
            limit = Mathf.RoundToInt(GuessPlaceGame.Setup.Seconds[setup.time]), rounds = record.Json(), score = score
        };
        // (an earlier, better one that is still waiting goes first)
        Waiting before = Unsent(level);
        if (before == null || before.score < score)
        {
            PlayerPrefs.SetString(UnsentKey(level), JsonConvert.SerializeObject(mine));
            PlayerPrefs.Save();
        }
        try { return await SendWaiting(level); }
        catch (Exception e)
        {
            Debug.LogWarning("GuessBest: could not send the result: " + e.Message);
            return null;
        }
    }

    static Waiting Unsent(string level)
    {
        string json = PlayerPrefs.GetString(UnsentKey(level), "");
        if (json.Length == 0) return null;
        try { return JsonConvert.DeserializeObject<Waiting>(json); }
        catch { return null; }
    }

    // Null when nothing is waiting
    public static async Task<GuessPlacing> SendWaiting(string level)
    {
        Waiting w = Unsent(level);
        if (w == null) return null;
        GuessPlacing placing = await ContestCloud.GuessSubmitAsync(level, w.name, w.terrain, w.limit, w.rounds);
        // (not one that came in the meantime)
        Waiting now = Unsent(level);
        if (now != null && now.rounds == w.rounds) PlayerPrefs.DeleteKey(UnsentKey(level));
        PlayerPrefs.Save();
        return placing;
    }
}

// The leaderboard of the main menu: the game modes to the left (only "Where did you start?" so far), the levels, and everybody who
// is on the list, however many (2026-12-29, Anders). Only the rows in sight are made, and they are fetched a page at a time.
public class GuessLeaderboard : MonoBehaviour
{
    static GuessLeaderboard open;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => open = null;

    const float ModesWidth = 330f, RowWidth = 990f, RowHeight = 70f;

    GuessPlaceGame.Level level;
    GuessPlaceGame.Terrain kind;
    string List => GuessBest.List(level, kind);
    string ListName => GuessBest.ListName(level, kind);
    readonly List<Button> tabs = new List<Button>(), kindTabs = new List<Button>();
    ScrollRect scroll;
    VirtualGrid grid;
    TextMeshProUGUI message, footer;
    int asked;              // the list last asked for: an answer to an earlier one is dropped
    bool fetching;
    GuessBestRow[] rows = new GuessBestRow[0];      // null: not fetched yet
    int pageSize;
    readonly HashSet<int> pagesAsked = new HashSet<int>();
    float retryAt;
    bool failed;

    public static void Open(GuessPlaceGame.Level level, GuessPlaceGame.Terrain terrain)
    {
        if (open != null) Destroy(open.gameObject);
        GameObject go = new GameObject("Leaderboard", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 205;      // over the game modes' window (200), under the Esc menu (250)
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<GuessLeaderboard>();
        open.Build();
        open.Show(level, GuessBest.Kind(terrain));
    }

    public static bool CloseOnEscape()
    {
        if (open == null) return false;
        open.Close();
        return true;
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

    void Build()
    {
        Image dim = CourseUI.Panel("Dim", transform, new Color(0.05f, 0.1f, 0.07f, 0.6f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(Close);
        Image card = CourseUI.CardPanel("Card", dim.transform);
        card.color = CourseUI.CardSolid;
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(ModesWidth + RowWidth + 100f, 960f));
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, "Leaderboard", 42, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(40, -28), new Vector2(780, 56));
        Button close = CourseUI.Button("Close", card.transform, "Close", CourseUI.ButtonKind.Light, Close, 22);
        CourseUI.Place((RectTransform)close.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-30, -30), new Vector2(160, 56));

        // ---- The game modes ----
        Image modes = CourseUI.Panel("Game modes", card.transform, new Color(0.12f, 0.24f, 0.17f, 0.08f));
        RectTransform side = modes.rectTransform;
        side.anchorMin = Vector2.zero;
        side.anchorMax = new Vector2(0f, 1f);
        side.offsetMin = new Vector2(30f, 30f);
        side.offsetMax = new Vector2(ModesWidth, -106f);
        CourseUI.Column(modes.gameObject, 10, new RectOffset(16, 16, 18, 16));
        CourseUI.Size(CourseUI.Text("Heading", side, "Game modes", 24, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.Center), 38);
        // (more modes get a button each here)
        Button mode = CourseUI.Button("Mode", side, GuessPlaceGame.Title, CourseUI.ButtonKind.Primary, null, 22);
        CourseUI.Size(mode, 60);

        // ---- The levels ----
        const float Left = ModesWidth + 26f;
        RectTransform row = CourseUI.Rect("Levels", card.transform);
        CourseUI.Place(row, new Vector2(0, 1), new Vector2(0, 1), new Vector2(Left, -106), new Vector2(RowWidth, 56));
        CourseUI.Row(row.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        foreach (GuessPlaceGame.Level l in Enum.GetValues(typeof(GuessPlaceGame.Level)))
        {
            GuessPlaceGame.Level at = l;
            Button tab = CourseUI.Button(l.ToString(), row, l.ToString(), CourseUI.ButtonKind.Light, () => Show(at, kind), 24);
            CourseUI.Size(tab, 56, 0, 1);
            tabs.Add(tab);
        }

        // ---- The kinds of map ----
        RectTransform kinds = CourseUI.Rect("Kinds of map", card.transform);
        CourseUI.Place(kinds, new Vector2(0, 1), new Vector2(0, 1), new Vector2(Left, -172), new Vector2(RowWidth, 46));
        CourseUI.Row(kinds.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        foreach (GuessPlaceGame.Terrain t in GuessBest.Kinds)
        {
            GuessPlaceGame.Terrain at = t;
            Button tab = CourseUI.Button(t.ToString(), kinds, GuessBest.KindName(t), CourseUI.ButtonKind.Light, () => Show(level, at), 21);
            CourseUI.Size(tab, 46, 0, 1);
            HoverTip.Add(tab, t == GuessPlaceGame.Terrain.Both ? "Games with \"Both\": forest and sprint maps in the same game" : "Games on " + t.ToString().ToLowerInvariant() + " maps only");
            kindTabs.Add(tab);
        }

        RectTransform list = CourseUI.ScrollList("Rows", card.transform, out scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, Left, 74f, 232, 118);
        GridLayoutGroup cells = list.gameObject.AddComponent<GridLayoutGroup>();
        cells.cellSize = new Vector2(RowWidth, RowHeight);
        cells.spacing = new Vector2(0f, 8f);
        cells.padding = new RectOffset(0, 0, 0, 4);
        cells.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        cells.constraintCount = 1;
        FastScroll.Add(scroll)?.OnLightCard();
        grid = new VirtualGrid(scroll, list, MakeRow, FillRow);

        message = CourseUI.Text("Message", card.transform, "", 26, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);
        message.raycastTarget = false;
        CourseUI.Stretch(message.rectTransform, Left + 50f, 124f, 272, 160);
        footer = CourseUI.Text("Footer", card.transform, "", 21, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.Center);
        footer.richText = true;
        CourseUI.Place(footer.rectTransform, Vector2.zero, Vector2.zero, new Vector2(Left, 24), new Vector2(RowWidth, 80));
        Canvas.ForceUpdateCanvases();
    }

    const string Rule = "<size=88%><color=#5B7563>What counts: a game alone, a <b>new random map</b> every round and <b>2 min</b> a round. Only your best game is here.</color></size>";

    async void Show(GuessPlaceGame.Level shown, GuessPlaceGame.Terrain on)
    {
        level = shown;
        kind = on;
        string list = List;
        int ask = ++asked;
        for (int i = 0; i < tabs.Count; i++) CourseUI.SetButtonColor(tabs[i], i == (int)level ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
        for (int i = 0; i < kindTabs.Count; i++) CourseUI.SetButtonColor(kindTabs[i], GuessBest.Kinds[i] == kind ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
        rows = new GuessBestRow[0];
        pagesAsked.Clear();
        failed = false;
        grid.SetCount(0, true);
        message.text = "Loading the best on " + ListName + "...";
        footer.text = Rule;
        ContestCloud.GuessPage page;
        try
        {
            // (a result that never got there)
            try { await GuessBest.SendWaiting(list); }
            catch (Exception e) { Debug.LogWarning("GuessLeaderboard: unsent result: " + e.Message); }
            page = await ContestCloud.GuessBoardAsync(list, 0);
        }
        catch (Exception e)
        {
            if (this != null && ask == asked) message.text = e.Message.Contains("Bad level")
                // (a script from before 2026-12-31 does not know the lists for each kind of map. Results wait on this computer till then)
                ? "This list is not open yet.\n\nYour results are kept and are sent when it opens." : "Could not load the list.\n\n" + e.Message;
            return;
        }
        if (this == null || ask != asked) return;
        message.text = page.rows.Count == 0 ? "Nobody is on this list yet.\n\nPlay \"" + GuessPlaceGame.Title + "\" alone on " + level + " with\n" + (kind == GuessPlaceGame.Terrain.Both ? "both kinds of map" : kind.ToString().ToLowerInvariant() + " maps") + ", a new map every round and 2 min a round,\nand be the first." : "";
        pageSize = Mathf.Max(1, page.rows.Count);
        pagesAsked.Add(0);
        rows = new GuessBestRow[page.paged ? Mathf.Max(page.of, page.rows.Count) : page.rows.Count];
        page.rows.CopyTo(rows);
        grid.SetCount(rows.Length, true);
        footer.text = (page.mine != null ? "You: <b>" + CompetitionFlow.Ordinal(page.mine.place) + "</b> of " + page.of + " with <b>" + RouteChoiceGame.Points(page.mine.score) + "</b> points" : "You are not on this list yet") + "\n" + Rule;
    }

    void LateUpdate()
    {
        // (after a page that could not be fetched: the rows in sight ask again)
        if (failed && Time.unscaledTime > retryAt)
        {
            failed = false;
            grid.SetCount(rows.Length, false);
        }
        grid.Refresh();
    }

    // The page this row is on
    async void Fetch(int index)
    {
        int page = index / pageSize, ask = asked;
        if (failed || !pagesAsked.Add(page)) return;
        try
        {
            ContestCloud.GuessPage more = await ContestCloud.GuessBoardAsync(List, page * pageSize);
            if (this == null || ask != asked) return;
            for (int i = 0; i < more.rows.Count && page * pageSize + i < rows.Length; i++) rows[page * pageSize + i] = more.rows[i];
        }
        catch (Exception e)
        {
            Debug.LogWarning("GuessLeaderboard: no more rows: " + e.Message);
            if (this == null || ask != asked) return;
            pagesAsked.Remove(page);
            failed = true;
            retryAt = Time.unscaledTime + 4f;
            return;
        }
        grid.SetCount(rows.Length, false);
    }

    // A row, used again for other players as the list scrolls
    class BoardRow : MonoBehaviour
    {
        public Image back;
        public Button button;
        public TextMeshProUGUI place, who, about, points, see;
        public GuessBestRow shown;
    }

    RectTransform MakeRow()
    {
        Image line = CourseUI.Panel("Player", scroll.content, CourseUI.Soft);
        BoardRow r = line.gameObject.AddComponent<BoardRow>();
        r.back = line;
        r.button = line.gameObject.AddComponent<Button>();
        r.button.targetGraphic = line;
        ColorBlock colors = r.button.colors;
        colors.highlightedColor = new Color(0.93f, 0.93f, 0.93f);
        colors.pressedColor = new Color(0.82f, 0.82f, 0.82f);
        colors.disabledColor = Color.white;
        r.button.colors = colors;
        r.button.onClick.AddListener(() => { if (r.shown != null) OpenResult(r.shown); });
        HoverTip.Add(r.button, "See every guess: where, how far off and on which maps, and stand at the same places in 3D");
        r.place = GuessResultsView.Put(line, "", 28, CourseUI.Ink, 10f, 15f, 84f, 40f, TextAlignmentOptions.Center);
        r.place.enableAutoSizing = true;
        r.place.fontSizeMin = 14;
        r.place.fontSizeMax = 30;
        r.who = GuessResultsView.Put(line, "", 26, CourseUI.Ink, 108f, 8f, 480f, 34f, TextAlignmentOptions.MidlineLeft);
        r.who.richText = false;
        r.about = GuessResultsView.Put(line, "", 18, CourseUI.InkMuted, 108f, 40f, 480f, 24f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        r.points = GuessResultsView.Put(line, "", 30, CourseUI.Ink, -204f, 15f, 180f, 40f, TextAlignmentOptions.MidlineRight);
        r.see = GuessResultsView.Put(line, "See the guesses  >", 19, CourseUI.Forest, -20f, 15f, 176f, 40f, TextAlignmentOptions.MidlineRight);
        return line.rectTransform;
    }

    void FillRow(RectTransform card, int index)
    {
        BoardRow line = card.GetComponent<BoardRow>();
        GuessBestRow r = index < rows.Length ? rows[index] : null;
        line.shown = r;
        line.button.interactable = r != null;
        line.back.color = r != null && r.me ? CourseUI.Hex("FCE3CF") : CourseUI.Soft;
        int place = r != null ? r.place : index + 1;
        line.place.text = place.ToString();
        line.place.color = place == 1 ? CourseUI.Hex("C9A227") : place == 2 ? CourseUI.Hex("8E9AA6") : place == 3 ? CourseUI.Hex("B0703C") : CourseUI.Ink;
        line.see.gameObject.SetActive(r != null);
        if (r == null)
        {
            line.who.text = "...";
            line.about.text = line.points.text = "";
            Fetch(index);
            return;
        }
        line.who.text = r.name + (r.me ? "  (you)" : "");
        string when = DateTimeOffset.FromUnixTimeMilliseconds(r.at).LocalDateTime.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
        line.about.text = when;
        line.points.text = RouteChoiceGame.Points(r.score) + " p";
    }

    async void OpenResult(GuessBestRow r)
    {
        if (fetching) return;
        fetching = true;
        string list = List, listName = ListName;
        GuessRecord record = null;
        try { record = GuessRecord.Read(await ContestCloud.GuessResultAsync(list, r.playerId)); }
        catch (Exception e)
        {
            UIToast.Show(e.Message);
            return;
        }
        finally { fetching = false; }
        if (this == null) return;
        if (record == null)
        {
            UIToast.Show("The guesses of this result could not be read.");
            return;
        }
        GuessResultsView.Open(r.name, CompetitionFlow.Ordinal(r.place) + " on " + listName + "  ·  " + RouteChoiceGame.Points(r.score) + " points",
            new List<GuessResultsView.Player> { new GuessResultsView.Player { name = r.name, place = r.place, me = r.me, record = record } });
    }
}

// The guesses on the map: every round of one player, or everybody's guesses in each round of a contest
public class GuessResultsView : MonoBehaviour
{
    public class Player
    {
        public string name;
        public int place;
        public bool me;
        public GuessRecord record;
        public Color color;
    }

    static GuessResultsView open;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => open = null;

    public static bool IsOpen => open != null;

    List<Player> players;
    Player marked;              // the one whose guess is in the middle of it
    int round;
    GuessMapView map;
    TextMeshProUGUI noMap, mapName;
    Button look;
    RectTransform card, list;
    readonly List<Button> picks = new List<Button>();

    bool Alone => players.Count == 1;

    // marked: in a contest, whose result was clicked
    public static void Open(string heading, string under, List<Player> players, Player marked = null)
    {
        if (players.Count == 0) return;
        if (open != null) Destroy(open.gameObject);
        GameObject go = new GameObject("Guess results", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 230;      // over the leaderboard (205), under the Esc menu (250)
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<GuessResultsView>();
        open.players = players;
        open.marked = marked ?? players[0];
        for (int i = 0; i < players.Count; i++)
            players[i].color = players[i].me || players.Count == 1 ? CourseUI.Accent : Color.HSVToRGB((0.33f + i * 0.618f) % 1f, 0.72f, 0.78f);
        open.Build(heading, under);
        open.Pick(0);
    }

    public static bool CloseOnEscape()
    {
        if (open == null) return false;
        open.Close();
        return true;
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

    void Build(string heading, string under)
    {
        Image back = CourseUI.Panel("Background", transform, new Color(0.11f, 0.16f, 0.13f), false);
        CourseUI.Stretch(back.rectTransform);
        map = GuessMapView.Create(back.transform);
        CourseUI.Stretch((RectTransform)map.transform, 24, 624 + 24, 24, 24);
        map.interactive = true;
        noMap = CourseUI.Text("No map", map.transform, "This map is not on this computer", 30, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.Center);
        noMap.raycastTarget = false;
        CourseUI.Stretch(noMap.rectTransform);

        look = LookButton(map, ThreeD);

        Image panel = CourseUI.CardPanel("Card", back.transform);
        card = panel.rectTransform;
        card.anchorMin = new Vector2(1f, 0f);
        card.anchorMax = Vector2.one;
        card.offsetMin = new Vector2(-624f, 24f);
        card.offsetMax = new Vector2(-24f, -24f);
        TextMeshProUGUI title = CourseUI.Text("Title", card, heading, 38, CourseUI.Ink, FontStyles.Bold);
        title.richText = false;
        title.enableWordWrapping = false;
        title.enableAutoSizing = true;
        title.fontSizeMin = 20;
        title.fontSizeMax = 38;
        Top(title.rectTransform, 28f, 52f);
        TextMeshProUGUI small = CourseUI.Text("Under", card, under, 23, CourseUI.InkMuted);
        Top(small.rectTransform, 80f, 34f);

        float down = 130f;
        if (!Alone)
        {
            int rounds = 0;
            foreach (Player p in players) rounds = Mathf.Max(rounds, p.record.rounds.Count);
            RectTransform row = CourseUI.Rect("Rounds", card);
            Top(row, down, 52f);
            CourseUI.Row(row.gameObject, 8, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
            for (int i = 0; i < rounds; i++)
            {
                int at = i;
                Button b = CourseUI.Button("Round " + (i + 1), row, (i + 1).ToString(), CourseUI.ButtonKind.Light, () => Pick(at), 24);
                CourseUI.Size(b, 52, 0, 1);
                HoverTip.Add(b, "Round " + (i + 1));
                picks.Add(b);
            }
            mapName = CourseUI.Text("Map", card, "", 23, CourseUI.Ink, FontStyles.Bold);
            Top(mapName.rectTransform, down + 64f, 34f);
            down += 108f;
        }
        list = CourseUI.ScrollList("Rows", card, out ScrollRect scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 34, 26, down, 122);
        CourseUI.Column(list.gameObject, 10, new RectOffset(0, 8, 0, 4));
        FastScroll.Add(scroll)?.OnLightCard();
        Button close = CourseUI.Button("Back", card, "Back", CourseUI.ButtonKind.Primary, Close, 30);
        RectTransform r = (RectTransform)close.transform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = new Vector2(1f, 0f);
        r.pivot = new Vector2(0.5f, 0f);
        r.offsetMin = new Vector2(34f, 28f);
        r.offsetMax = new Vector2(-34f, 100f);
        Canvas.ForceUpdateCanvases();
    }

    static string MapName(string id)
    {
        MapDefinition m = MapDefinition.FindExact(id);
        return m != null ? m.displayName : "A map you do not have";
    }

    static string Metres(float m) => m < 1000f ? Mathf.RoundToInt(m) + " m" : (m / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km";

    GuessRecord.Round Of(Player p, int k) => k < p.record.rounds.Count ? p.record.rounds[k] : null;

    void Pick(int shown)
    {
        round = shown;
        for (int i = 0; i < picks.Count; i++) CourseUI.SetButtonColor(picks[i], i == round ? CourseUI.ButtonKind.Secondary : CourseUI.ButtonKind.Light);
        Fill();
        Draw();
    }

    void Fill()
    {
        foreach (Transform child in list) Destroy(child.gameObject);
        if (Alone)
        {
            // One player: the rounds, the one on the map marked
            for (int i = 0; i < players[0].record.rounds.Count; i++)
            {
                int at = i;
                GuessRecord.Round r = players[0].record.rounds[i];
                Image row = Row(i == round, () => Pick(at));
                Put(row, "Round " + (i + 1), 26, CourseUI.Ink, 20f, 12f, 220f, 34f, TextAlignmentOptions.MidlineLeft);
                Put(row, RouteChoiceGame.Points(r.pts) + " p", 26, PointsInk(r.pts), -18f, 12f, 160f, 34f, TextAlignmentOptions.MidlineRight);
                Put(row, MapName(r.map), 20, CourseUI.InkMuted, 20f, 47f, 340f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal).overflowMode = TextOverflowModes.Ellipsis;
                Put(row, r.p != null ? Metres(r.m) + " off" : "No guess", 20, CourseUI.InkMuted, -18f, 47f, 160f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
            }
            return;
        }
        // Everybody in this round, the best first
        List<Player> order = players.FindAll(p => Of(p, round) != null);
        order.Sort((a, b) => Of(b, round).pts != Of(a, round).pts ? Of(b, round).pts.CompareTo(Of(a, round).pts) : Of(a, round).m.CompareTo(Of(b, round).m));
        mapName.text = order.Count > 0 ? "Round " + (round + 1) + "  ·  " + MapName(Of(order[0], round).map) : "";
        foreach (Player p in order)
        {
            Player who = p;
            GuessRecord.Round r = Of(p, round);
            Image row = Row(p == marked, () =>
            {
                marked = who;
                Fill();
                Draw();
            });
            Image dot = CourseUI.Panel("Colour", row.transform, p.color);
            dot.raycastTarget = false;
            CourseUI.Place(dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -20f), new Vector2(18f, 18f));
            TextMeshProUGUI name = Put(row, p.me ? "You" : p.name, 26, CourseUI.Ink, 50f, 12f, 310f, 34f, TextAlignmentOptions.MidlineLeft);
            name.richText = false;
            name.overflowMode = TextOverflowModes.Ellipsis;
            Put(row, RouteChoiceGame.Points(r.pts) + " p", 26, PointsInk(r.pts), -18f, 12f, 160f, 34f, TextAlignmentOptions.MidlineRight);
            Put(row, p.place > 0 ? CompetitionFlow.Ordinal(p.place) + " in the contest" : "", 20, CourseUI.InkMuted, 50f, 47f, 300f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            Put(row, r.p != null ? Metres(r.m) + " off" : "No guess", 20, CourseUI.InkMuted, -18f, 47f, 160f, 28f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
        }
    }

    Image Row(bool on, Action click)
    {
        Image row = CourseUI.Panel("Row", list, on ? CourseUI.Hex("FCE3CF") : new Color(1f, 1f, 1f, 0.85f));
        CourseUI.Size(row, 84);
        Button b = row.gameObject.AddComponent<Button>();
        b.targetGraphic = row;
        b.onClick.AddListener(() => click());
        return row;
    }

    void Draw()
    {
        Player first = Of(marked, round) != null ? marked : players.Find(p => Of(p, round) != null);
        if (first == null) return;
        GuessRecord.Round mine = Of(first, round);
        MapDefinition m = MapDefinition.FindExact(mine.map);
        bool has = m != null;
        if (has && map.Map != m) has = map.Show(m);
        else map.ClearMarks();
        noMap.gameObject.SetActive(!has);
        look.gameObject.SetActive(has && RunSession.CanLook && TvWorldData.HasWorld(m, true));
        if (!has)
        {
            map.Show(null);
            return;
        }
        CoursePoint start = GuessRecord.Point(mine.s);
        var places = new List<CoursePoint> { start };
        var there = players.FindAll(p => Of(p, round)?.p != null && Of(p, round).map == mine.map);
        foreach (Player p in there)
            map.AddLine(GuessRecord.Point(Of(p, round).p), start, new Color(0.05f, 0.07f, 0.06f, p == first ? 0.95f : 0.4f));
        map.AddPin(start, CourseUI.Ink, true, "Start", 48f);
        bool names = there.Count > 1 && there.Count <= 12;
        // The marked one last, on top of the others
        there.Remove(first);
        there.Sort((a, b) => Of(a, round).pts.CompareTo(Of(b, round).pts));
        foreach (Player p in there) map.AddPin(GuessRecord.Point(Of(p, round).p), p.color, false, names ? Short(p) : null, 44f);
        if (mine.p != null)
        {
            CoursePoint pin = GuessRecord.Point(mine.p);
            map.AddPin(pin, first.color, false, Alone ? Metres(mine.m) : Short(first), 54f);
            places.Add(pin);
        }
        map.Fit(places);
    }

    // Stand where the round began and look round (2026-12-29, Anders)
    void ThreeD()
    {
        Player who = Of(marked, round) != null ? marked : players.Find(p => Of(p, round) != null);
        GuessRecord.Round r = who != null ? Of(who, round) : null;
        MapDefinition m = r != null ? MapDefinition.FindExact(r.map) : null;
        if (m == null) return;
        string guess = r.p == null ? "no guess" : RouteChoiceGame.Points(r.pts) + " p, " + Metres(r.m) + " off";
        RunSession.Look(new RunSession.LookPlace
        {
            map = m, start = GuessRecord.Point(r.s), pin = r.p != null ? GuessRecord.Point(r.p) : (CoursePoint?)null, yaw = r.y ?? 0f, color = who.color,
            title = "Round " + (round + 1) + "  ·  " + m.displayName, under = (who.me ? "You" : who.name) + ": " + guess
        });
    }

    // At the map's top right corner
    public static Button LookButton(GuessMapView map, Action click)
    {
        Button b = CourseUI.Button("3D view", map.transform, "3D view", CourseUI.ButtonKind.Secondary, () => click(), 24);
        Shadow under = b.gameObject.AddComponent<Shadow>();
        under.effectColor = new Color(0.06f, 0.1f, 0.08f, 0.45f);
        under.effectDistance = new Vector2(0f, -3f);
        CourseUI.Place((RectTransform)b.transform, Vector2.one, Vector2.one, new Vector2(-24f, -24f), new Vector2(170f, 56f));
        HoverTip.Add(b, "Stand where the round began and look round, as in the game");
        return b;
    }

    static string Short(Player p) => p.me ? "You" : p.name.Length > 14 ? p.name.Substring(0, 13) + "…" : p.name;

    static Color PointsInk(int points) => points >= GuessPlaceGame.MaxPoints ? CourseUI.Hex("C48A00") : CourseUI.Ink;

    static void Top(RectTransform r, float down, float height)
    {
        r.anchorMin = new Vector2(0f, 1f);
        r.anchorMax = Vector2.one;
        r.pivot = new Vector2(0.5f, 1f);
        r.offsetMin = new Vector2(34f, -down - height);
        r.offsetMax = new Vector2(-34f, -down);
    }

    // A text in a row: x from the left (from the right when negative), y down from the top
    public static TextMeshProUGUI Put(Image row, string text, float size, Color color, float x, float y, float width, float height, TextAlignmentOptions align, FontStyles style = FontStyles.Bold)
    {
        TextMeshProUGUI t = CourseUI.Text("Text", row.transform, text, size, color, style, align);
        t.enableWordWrapping = false;
        t.raycastTarget = false;
        Vector2 corner = new Vector2(x < 0f ? 1f : 0f, 1f);
        CourseUI.Place(t.rectTransform, corner, corner, new Vector2(x, -y), new Vector2(width, height));
        return t;
    }
}
