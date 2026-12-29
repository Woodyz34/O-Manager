using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The split times: everybody's time to every control and where they lost time. A page of its own from the results page, with a way back
// (2026-12-29, Anders). race: the race, a relay leg (KeptLeg) or a contest's runners.
public class RelayStatsUI : MonoBehaviour
{
    static readonly Color MistakeBack = new Color(0.86f, 0.22f, 0.18f, 0.18f);
    static readonly Color LocalBack = new Color(0.91f, 0.45f, 0.16f, 0.16f);
    static readonly Color HeaderBack = new Color(0.12f, 0.24f, 0.17f, 0.10f);
    const string Muted = "#5B7563";
    const string Red = "#C0392B";

    IRaceStats race;
    int leg;
    System.Action closed;
    RectTransform content;
    TextMeshProUGUI footnote;

    public static RelayStatsUI Open(IRaceStats race, System.Action closed, string backLabel = "Back to the results", int order = 130)
    {
        GameObject go = new GameObject("Split times", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        RelayStatsUI ui = go.AddComponent<RelayStatsUI>();
        ui.race = race;
        ui.leg = race.RunLeg;
        ui.closed = closed;
        ui.Build(backLabel);
        ui.Fill();
        return ui;
    }

    // "Waiting for the other runners to finish" and the old lobby button under the clock
    public static void HideFinishTexts()
    {
        Clock clock = NetworkPlayer.Local != null ? NetworkPlayer.Local.clock : null;
        if (clock != null)
        {
            if (clock.finishTime != null) clock.finishTime.gameObject.SetActive(false);
            if (clock.multiplayerEndScreen != null) clock.multiplayerEndScreen.SetActive(false);
            clock.HideFinishTexts = true;
        }
    }

    public void Close()
    {
        Destroy(gameObject);
        System.Action then = closed;
        closed = null;
        then?.Invoke();
    }

    // ---- Layout ----

    void Build(string backLabel)
    {
        Image page = CourseUI.Panel("Page", transform, new Color(0.11f, 0.16f, 0.13f), false);
        CourseUI.Stretch(page.rectTransform);
        string which = race.IsRelay && race.LegCount > 1 ? ", leg " + (leg + 1) + " of " + race.LegCount : "";
        ResultsPage.Backdrop(page.transform, "Split times" + which, race.LegDescription(leg), out _, out _);

        Image card = CourseUI.CardPanel("Card", page.transform);
        CourseUI.Stretch(card.rectTransform, 40f, 40f, 152f, 124f);

        // Scrolls both ways, for many controls
        Image viewport = CourseUI.Panel("Table", card.transform, new Color(1f, 1f, 1f, 0.55f));
        CourseUI.Stretch(viewport.rectTransform, 30f, 60f, 26f, 86f);
        viewport.gameObject.AddComponent<RectMask2D>();
        ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
        content = CourseUI.Rect("Rows", viewport.transform);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(0f, 1f);
        content.pivot = new Vector2(0f, 1f);
        content.anchoredPosition = Vector2.zero;
        VerticalLayoutGroup rows = content.gameObject.AddComponent<VerticalLayoutGroup>();
        rows.spacing = 2;
        rows.padding = new RectOffset(10, 10, 10, 10);
        rows.childControlWidth = true;
        rows.childControlHeight = true;
        rows.childForceExpandWidth = true;
        rows.childForceExpandHeight = false;
        // The rows are at least as wide as the card
        Canvas.ForceUpdateCanvases();
        content.gameObject.AddComponent<LayoutElement>().minWidth = viewport.rectTransform.rect.width;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.content = content;
        scroll.viewport = viewport.rectTransform;
        scroll.horizontal = true;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        FastScroll.Add(scroll)?.OnLightCard().Beside(40f);

        footnote = CourseUI.Text("Note", card.transform, "", 18, CourseUI.InkMuted);
        footnote.rectTransform.anchorMin = Vector2.zero;
        footnote.rectTransform.anchorMax = new Vector2(1f, 0f);
        footnote.rectTransform.offsetMin = new Vector2(34f, 20f);
        footnote.rectTransform.offsetMax = new Vector2(-34f, 76f);

        Button back = CourseUI.Button("Back", page.transform, backLabel, CourseUI.ButtonKind.Primary, Close, 28);
        CourseUI.Place((RectTransform)back.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-40f, 32f), new Vector2(ResultsPage.Side, 72f));
    }

    void Fill()
    {
        List<RelayTeamResult> teams = new List<RelayTeamResult>(race.Results(leg));
        teams.Sort((a, b) => a.place.CompareTo(b.place));
        teamCount = teams.Count;
        BuildSplits(teams);
        // Alone (2026-11-19, the user): no places and no mistake estimate, they would always say 1st and 0:00
        footnote.text = Alone ? ""
            : "Mistakes (est.): every split is compared with the fastest 25 % of the runners on it, adjusted to the runner's own pace on the other splits. A split that took more than 30 s and 25 % longer than that is marked red, and the time lost is shown.";
    }

    // Only one team or player: places and mistake estimates mean nothing
    bool Alone => teamCount <= 1;
    int teamCount = 2;

    // The runner under the player's name. In 3D everybody runs as themselves (the runner is called "You"): then only who is oneself
    static string RunnerLine(RelayTeamResult t)
    {
        string runner = t.runner == RunSession.RunnerName ? (t.isLocal ? "You" : "") : t.runner;
        return string.IsNullOrEmpty(runner) || runner == t.team ? "" : "\n<size=80%><color=" + Muted + ">" + runner + "</color></size>";
    }

    void BuildSplits(List<RelayTeamResult> teams)
    {
        LegRoute layout = race.Course.Route(leg, null);
        int points = layout.CommonCount;
        List<CellData> header = new List<CellData> { Cell(race.IsRelay ? "Team" : "Player", 260) };
        // The common controls keep the numbers they have in the course builder (a fork counts as one number)
        List<string> numbers = new List<string>();
        int number = 0;
        if (race.Course.IsRelay())
        {
            foreach (RelayItem item in race.Course.LegCourse(leg).items)
            {
                number++;
                if (item.fork < 0) numbers.Add(number.ToString());
            }
        }
        else
        {
            for (int c = 1; c <= race.Course.controls.Count; c++) numbers.Add(c.ToString());
        }
        for (int c = 1; c < points; c++)
        {
            string name = c == points - 1 ? "Finish" : c - 1 < numbers.Count ? "Control " + numbers[c - 1] : c.ToString();
            header.Add(Cell(name + (layout.segmentBranch[c] >= 0 ? "\n<size=75%><color=" + Muted + ">after a fork</color></size>" : ""), 160));
        }
        Row(58, true, header.ToArray());

        foreach (RelayTeamResult t in teams)
        {
            List<CellData> cells = new List<CellData> { Cell("<b>" + t.team + "</b>" + RunnerLine(t), 260) };
            for (int c = 1; c < points; c++)
            {
                if (!t.hasSplits)
                {
                    cells.Add(Cell("<color=" + Muted + ">-</color>", 160));
                    continue;
                }
                string branch = t.variants[c] >= 0 ? "<color=" + Muted + ">" + CourseData.BranchLetter(t.variants[c]) + "</color> " : "";
                string text = Alone
                    ? branch + "<b>" + RelayStats.Time(t.split[c]) + "</b>\n<size=80%>" + RelayStats.Time(t.clocks[c] - t.clocks[0]) + "</size>"
                    : branch + "<b>" + RelayStats.Time(t.split[c]) + "</b> (" + t.splitPlace[c] + ")"
                    + "\n<size=80%>" + RelayStats.Time(t.clocks[c] - t.clocks[0]) + " (" + t.cumPlace[c] + ")</size>";
                if (t.mistake[c] && !Alone) text += "\n<size=80%><color=" + Red + ">+" + RelayStats.Time(t.loss[c]) + "</color></size>";
                CellData cell = Cell(text, 160);
                if (t.mistake[c] && !Alone) cell.back = MistakeBack;
                cells.Add(cell);
            }
            Row(t.hasSplits && System.Array.Exists(t.mistake, m => m) ? 96 : 76, false, t.isLocal, cells.ToArray());
        }
        Row(40, false, Cell("<size=85%><color=" + Muted + ">" + (Alone ? "Each box: time from the control before, then time since the start." : race.IsRelay
            ? "Times between the controls every team runs. Each box: time from the common control before (place among the teams that ran the same branch, shown by its letter), then time since the changeover (race position there)."
            : "Each box: time from the control before (place on that split), then time since the start (place at the control).") + "</color></size>", 1500));
    }

    // ---- Table helpers ----

    class CellData
    {
        public string text;
        public float width;
        public FontStyles style;
        public Color? back;
        public UnityEngine.Events.UnityAction click;
    }

    static CellData Cell(string text, float width, FontStyles style = FontStyles.Normal)
    {
        return new CellData { text = text, width = width, style = style };
    }

    void Row(float height, bool header, params CellData[] cells)
    {
        Row(height, header, false, cells);
    }

    void Row(float height, bool header, bool local, params CellData[] cells)
    {
        Image row = CourseUI.Panel("Row", content, header ? HeaderBack : local ? LocalBack : new Color(1f, 1f, 1f, 0f), false);
        HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 4;
        layout.padding = new RectOffset(6, 6, 2, 2);
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;
        LayoutElement rowSize = row.gameObject.AddComponent<LayoutElement>();
        rowSize.minHeight = height;
        rowSize.preferredHeight = height;
        for (int i = 0; i < cells.Length; i++)
        {
            CellData cell = cells[i];
            Image back = CourseUI.Panel("Cell", row.transform, cell.back ?? new Color(1f, 1f, 1f, 0f), false);
            LayoutElement size = back.gameObject.AddComponent<LayoutElement>();
            size.minWidth = cell.width;
            size.preferredWidth = cell.width;
            if (i == cells.Length - 1) size.flexibleWidth = 1; // the last column takes what is left of the row
            TextMeshProUGUI text = CourseUI.Text("Text", back.transform, cell.text, header ? 21 : 21, CourseUI.Ink,
                header ? FontStyles.Bold : cell.style, TextAlignmentOptions.MidlineLeft);
            CourseUI.Stretch(text.rectTransform, 6, 4, 2, 2);
            text.overflowMode = TextOverflowModes.Overflow;
            text.enableWordWrapping = cell.width > 600f;
            if (cell.click != null)
            {
                back.raycastTarget = true;
                Button button = back.gameObject.AddComponent<Button>();
                button.targetGraphic = back;
                button.onClick.AddListener(cell.click);
            }
        }
    }
}

// After every leg of a relay but the last, the common results page (2026-12-29, Anders): the legs so far with everybody's times and
// places, who gained and who lost, and this leg's replay, route choices and split times. The clock is stopped while it is up. The host starts
// the next leg for everyone; in the Monday relay it starts by itself. After the last leg: EndScreenUI.
public class RelayLegPage : MonoBehaviour
{
    static RelayLegPage current;
    public static bool IsOpen => current != null;

    RelayRace race;
    int leg;
    string nextRunner;
    ResultsPage page;
    TextMeshProUGUI about;
    System.Action closeLook;        // the replay, route choices or split times on top
    float nextRefresh;
    string shown = "", footer;
    bool gone;

    public static RelayLegPage Open(RelayRace race, int leg, string nextRunner)
    {
        RelayLegPage p = new GameObject("After the leg").AddComponent<RelayLegPage>();
        current = p;
        p.race = race;
        p.leg = leg;
        p.nextRunner = nextRunner;
        p.Build();
        return p;
    }

    void Build()
    {
        RelayStatsUI.HideFinishTexts();
        page = ResultsPage.Create(null, "After leg " + (leg + 1) + " of " + race.LegCount, race.LegDescription(leg) + (race.Map != null ? "  ·  " + race.Map.displayName : ""));
        about = CourseUI.Text("About", page.Middle, "", 23, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        about.richText = true;
        about.enableAutoSizing = true;
        about.fontSizeMin = 15;
        about.fontSizeMax = 23;
        CourseUI.Stretch(about.rectTransform);
        KeptLeg look = race.Kept(leg);
        const string Label = "Back to the results";
        if (look != null && look.HasTracks)
        {
            page.Choice("Replay", () =>
            {
                page.Shown = false;
                RelayReplayView view = RelayReplayView.Open(look.Tracks, Back, look, Label);
                closeLook = view.Close;
            }, "Everybody running on the map, the whole leg or from control to control");
            page.Choice("Route choices", () =>
            {
                page.Shown = false;
                RouteCompareView view = RouteCompareView.Open(look, look.Tracks, 0, Back, Label);
                closeLook = view.Close;
            }, "Everybody's way on the map, the whole leg or from control to control");
        }
        if (look != null)
            page.Choice("Split times", () =>
            {
                page.Shown = false;
                RelayStatsUI view = RelayStatsUI.Open(look, Back, Label);
                closeLook = view.Close;
            }, "Everybody's time to every control, and where they lost time");
        Fill(true);
    }

    void Back()
    {
        closeLook = null;
        if (page != null) page.Shown = true;
    }

    // The next leg starts, or the results at the end come up
    public void Close()
    {
        if (gone) return;
        gone = true;
        if (current == this) current = null;
        if (closeLook != null) closeLook();
        if (page != null) page.Remove();
        if (this != null) Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (current == this) current = null;
        if (page != null) page.Remove();
    }

    void Update()
    {
        if (page == null || gone) return;
        // The other teams' numbers can arrive a moment after the page opens
        if (Time.unscaledTime > nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.5f;
            Fill(false);
        }
        // The host may leave, and somebody else be the host
        float left = race.MondayContinueIn;
        string next = "leg " + (leg + 2);
        string now = left >= 0f ? "Leg " + (leg + 2) + " starts in " + MondayRelay.SecondsText(left) : CompetitionFlow.LocalIsHost() ? "host" : "Waiting for the host to start " + next + "...";
        if (now == footer) return;
        footer = now;
        if (now == "host") page.Back("Start " + next, race.HostContinue);
        else page.Back("", null, now);
    }

    void Fill(bool first)
    {
        List<RelayTeamResult> teams = new List<RelayTeamResult>(race.Results(leg));
        teams.Sort((a, b) => a.place.CompareTo(b.place));
        string signature = teams.Count.ToString();
        foreach (RelayTeamResult t in teams) signature += "|" + t.total + "/" + t.hasSplits + t.team;
        if (signature == shown) return;
        shown = signature;

        bool alone = teams.Count <= 1;
        var heads = new List<ResultsPage.Column>();
        if (leg > 0 && !alone) heads.Add(new ResultsPage.Column { head = "+/-", width = 80f, keeps = true, centred = true });
        for (int l = 0; l <= leg; l++) heads.Add(new ResultsPage.Column { head = "Leg " + (l + 1), width = 170f });
        if (!alone) heads.Add(new ResultsPage.Column { head = "Mistakes (est.)", under = leg > 0 ? "this leg" : null, width = 170f });
        heads.Add(new ResultsPage.Column { head = "Total", width = 170f, keeps = true });

        var before = new List<List<RelayTeamResult>>();
        for (int l = 0; l < leg; l++) before.Add(race.Results(l));
        int best = teams.Count > 0 ? teams[0].total : 0;
        var rows = new List<ResultsPage.Row>();
        for (int i = 0; i < teams.Count; i++)
        {
            RelayTeamResult t = teams[i];
            var row = new ResultsPage.Row
            {
                place = t.place.ToString(), name = t.team, me = t.isLocal, under = t.isLocal ? "You" : null, color = t.player != null ? RouteEntry.ColorOf(t.player, i) : CourseUI.InkMuted
            };
            if (leg > 0 && !alone)
            {
                int gained = t.prevPlace > 0 ? t.prevPlace - t.place : 0;
                row.cells.Add(new ResultsPage.Cell { text = gained > 0 ? "+" + gained : gained.ToString(), color = gained > 0 ? CourseUI.Forest : gained < 0 ? CourseUI.Danger : CourseUI.InkMuted });
            }
            for (int l = 0; l <= leg; l++) row.cells.Add(LegCell(l == leg ? t : before[l].Find(x => x.player == t.player), alone));
            if (!alone) row.cells.Add(new ResultsPage.Cell { text = t.hasSplits ? RelayStats.Time(t.totalLoss) : "-", color = !t.hasSplits ? CourseUI.InkMuted : t.totalLoss > 0 ? CourseUI.Danger : CourseUI.Forest });
            row.cells.Add(new ResultsPage.Cell { big = true, text = RelayStats.Time(t.total), under = t.total > best ? "+" + RelayStats.Time(t.total - best) : null });
            rows.Add(row);
        }
        page.Table(heads, rows, first);

        RelayTeamResult mine = teams.Find(t => t.isLocal);
        page.Mine(mine == null ? "You are watching" : alone ? "Leg " + (leg + 1) + " is done" : mine.place == 1 ? "You are in the lead" : "You are " + CompetitionFlow.Ordinal(mine.place) + " of " + teams.Count, -1, null, false);
        string text = "";
        if (mine != null)
        {
            text = "Leg time  <b>" + RelayStats.Time(mine.legTime) + "</b>" + (alone ? "" : "  (" + CompetitionFlow.Ordinal(mine.legPlace) + ")");
            RelayTeamResult ahead = teams.FindLast(t => t.total < mine.total), behind = teams.Find(t => t.total > mine.total);
            if (ahead != null) text += "\n<b>" + RelayStats.Gap(mine.total - ahead.total) + "</b> behind <noparse>" + ahead.team + "</noparse>";
            if (behind != null) text += "\n<b>" + RelayStats.Gap(behind.total - mine.total) + "</b> ahead of <noparse>" + behind.team + "</noparse>";
            text += "\n\n";
        }
        text += "<color=#5B7563><b>Next</b>\n" + race.LegDescription(leg + 1) + (mine != null && !string.IsNullOrEmpty(nextRunner) ? "\nYour runner: " + nextRunner : "") + "\n\nThe clock is stopped while you look.</color>";
        about.text = text;
    }

    // A team's time on a leg, its place there and who ran it
    public static ResultsPage.Cell LegCell(RelayTeamResult t, bool alone)
    {
        if (t == null || t.legTime <= 0) return new ResultsPage.Cell { text = "-", color = CourseUI.InkMuted };
        string under = alone ? t.runner : CompetitionFlow.Ordinal(t.legPlace) + (string.IsNullOrEmpty(t.runner) ? "" : "  ·  " + t.runner);
        return new ResultsPage.Cell { text = RelayStats.Time(t.legTime), under = under, good = !alone && t.legPlace == 1 };
    }
}
