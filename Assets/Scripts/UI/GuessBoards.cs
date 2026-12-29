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
    // Only random maps count (with chosen ones one could play the same small map over and over) and only 2 minutes a round, so
    // that all have had as long (2026-12-29, Anders). The same rule in Docs/cloud-code/Contests.js (GUESS_LIMIT)
    public const float Seconds = 120f;
    public static bool Counts(GuessPlaceGame.Setup setup) => RandomMaps(setup) && RightTime(setup);
    static bool RandomMaps(GuessPlaceGame.Setup setup) => setup.terrain != GuessPlaceGame.Terrain.Chosen;
    static bool RightTime(GuessPlaceGame.Setup setup) => GuessPlaceGame.Setup.Seconds[setup.time] == Seconds;

    // Why a game does not count: "only games on random maps count"
    public static string WhyNot(GuessPlaceGame.Setup setup) => !RandomMaps(setup) && !RightTime(setup) ? "only games on random maps with 2 min a round count"
        : !RandomMaps(setup) ? "only games on random maps count" : "only games with 2 min a round count";

    static string UnsentKey(string level) => LocalPrefs.Key("Guess.Unsent." + level);

    class Waiting
    {
        public string name, terrain, rounds;
        public int score, limit;
    }

    // A result of a game played alone. Null when the cloud could not be reached: it is sent the next time the list is opened
    public static async Task<GuessPlacing> SendAsync(GuessPlaceGame.Setup setup, int score, GuessRecord record)
    {
        string level = Level(setup.level);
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

    public static string Level(GuessPlaceGame.Level level) => level.ToString().ToLowerInvariant();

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

// Who has done best on each level
public class GuessLeaderboard : MonoBehaviour
{
    static GuessLeaderboard open;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => open = null;

    GuessPlaceGame.Level level;
    readonly List<Button> tabs = new List<Button>();
    RectTransform list;
    ScrollRect scroll;
    TextMeshProUGUI message, footer;
    int asked;              // the list last asked for: an answer to an earlier one is dropped
    bool fetching;

    public static void Open(GuessPlaceGame.Level level)
    {
        if (open != null) Destroy(open.gameObject);
        GameObject go = new GameObject("Guess leaderboard", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 205;      // over the game modes' window (200), under the Esc menu (250)
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        open = go.AddComponent<GuessLeaderboard>();
        open.Build();
        open.Show(level);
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
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1060, 940));
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, GuessPlaceGame.Title + "  ·  The best", 36, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(40, -30), new Vector2(780, 52));
        Button close = CourseUI.Button("Close", card.transform, "Close", CourseUI.ButtonKind.Light, Close, 22);
        CourseUI.Place((RectTransform)close.transform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-30, -30), new Vector2(160, 56));

        RectTransform row = CourseUI.Rect("Levels", card.transform);
        CourseUI.Place(row, new Vector2(0, 1), new Vector2(0, 1), new Vector2(40, -104), new Vector2(980, 56));
        CourseUI.Row(row.gameObject, 12, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        foreach (GuessPlaceGame.Level l in Enum.GetValues(typeof(GuessPlaceGame.Level)))
        {
            GuessPlaceGame.Level at = l;
            Button tab = CourseUI.Button(l.ToString(), row, l.ToString(), CourseUI.ButtonKind.Light, () => Show(at), 24);
            CourseUI.Size(tab, 56, 0, 1);
            tabs.Add(tab);
        }

        list = CourseUI.ScrollList("Rows", card.transform, out scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 40, 32, 180, 118);
        CourseUI.Column(list.gameObject, 8, new RectOffset(0, 8, 0, 4));
        FastScroll.Add(scroll)?.OnLightCard();
        message = CourseUI.Text("Message", card.transform, "", 26, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);
        message.raycastTarget = false;
        CourseUI.Stretch(message.rectTransform, 90, 90, 220, 160);
        footer = CourseUI.Text("Footer", card.transform, "", 21, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.Center);
        footer.richText = true;
        CourseUI.Place(footer.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 24), new Vector2(980, 80));
    }

    const string Rule = "<size=88%><color=#5B7563>What counts: a game alone with 5 rounds, <b>random maps</b> and <b>2 min</b> a round. Only your best game is on the list.</color></size>";

    async void Show(GuessPlaceGame.Level shown)
    {
        level = shown;
        int ask = ++asked;
        for (int i = 0; i < tabs.Count; i++) CourseUI.SetButtonColor(tabs[i], i == (int)level ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
        foreach (Transform child in list) Destroy(child.gameObject);
        message.text = "Loading the best on " + level + "...";
        footer.text = Rule;
        List<GuessBestRow> rows;
        int of;
        try
        {
            // (a result that never got there)
            try { await GuessBest.SendWaiting(GuessBest.Level(shown)); }
            catch (Exception e) { Debug.LogWarning("GuessLeaderboard: unsent result: " + e.Message); }
            (rows, of) = await ContestCloud.GuessBoardAsync(GuessBest.Level(shown));
        }
        catch (Exception e)
        {
            if (this != null && ask == asked) message.text = "Could not load the list.\n\n" + e.Message;
            return;
        }
        if (this == null || ask != asked) return;
        message.text = rows.Count == 0 ? "Nobody is on this list yet.\n\nPlay \"" + GuessPlaceGame.Title + "\" alone on " + level + "\nwith random maps and 2 min a round, and be the first." : "";
        foreach (GuessBestRow r in rows) AddRow(r);
        scroll.verticalNormalizedPosition = 1f;
        GuessBestRow mine = rows.Find(r => r.me);
        footer.text = (mine != null ? "You: <b>" + CompetitionFlow.Ordinal(mine.place) + "</b> of " + of + " with <b>" + RouteChoiceGame.Points(mine.score) + "</b> points" : "You are not on this list yet") + "\n" + Rule;
    }

    void AddRow(GuessBestRow r)
    {
        Image line = CourseUI.Panel("Player", list, r.me ? CourseUI.Hex("FCE3CF") : CourseUI.Soft);
        CourseUI.Size(line, 70);
        Button button = line.gameObject.AddComponent<Button>();
        button.targetGraphic = line;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.93f, 0.93f, 0.93f);
        colors.pressedColor = new Color(0.82f, 0.82f, 0.82f);
        button.colors = colors;
        button.onClick.AddListener(() => OpenResult(r));
        HoverTip.Add(button, "See every guess: where, how far off and on which maps, and stand at the same places in 3D");
        Color medal = r.place == 1 ? CourseUI.Hex("C9A227") : r.place == 2 ? CourseUI.Hex("8E9AA6") : r.place == 3 ? CourseUI.Hex("B0703C") : CourseUI.Ink;
        GuessResultsView.Put(line, r.place.ToString(), r.place <= 3 ? 32 : 27, medal, 10f, 15f, 70f, 40f, TextAlignmentOptions.Center);
        TextMeshProUGUI name = GuessResultsView.Put(line, r.name + (r.me ? "  (you)" : ""), 26, CourseUI.Ink, 96f, 8f, 520f, 34f, TextAlignmentOptions.MidlineLeft);
        name.richText = false;
        name.overflowMode = TextOverflowModes.Ellipsis;
        string when = DateTimeOffset.FromUnixTimeMilliseconds(r.at).LocalDateTime.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
        GuessResultsView.Put(line, (string.IsNullOrEmpty(r.terrain) ? "" : r.terrain + "  ·  ") + when, 18, CourseUI.InkMuted, 96f, 40f, 560f, 24f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        GuessResultsView.Put(line, RouteChoiceGame.Points(r.score) + " p", 30, CourseUI.Ink, -196f, 15f, 170f, 40f, TextAlignmentOptions.MidlineRight);
        GuessResultsView.Put(line, "See the guesses  >", 19, CourseUI.Forest, -18f, 15f, 170f, 40f, TextAlignmentOptions.MidlineRight);
    }

    async void OpenResult(GuessBestRow r)
    {
        if (fetching) return;
        fetching = true;
        GuessPlaceGame.Level at = level;
        GuessRecord record = null;
        try { record = GuessRecord.Read(await ContestCloud.GuessResultAsync(GuessBest.Level(at), r.playerId)); }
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
        GuessResultsView.Open(r.name, CompetitionFlow.Ordinal(r.place) + " on " + at + "  ·  " + RouteChoiceGame.Points(r.score) + " points",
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
