using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The results after a game, the same page for every kind of game (2026-12-29, Anders: "one common way"): to the left a table with
// everybody, what the game measures and what each gets; to the right one's own place and money, and the ways on (replay, split
// times, route choices: each a page of its own, with a way back here). The button at the bottom right always takes one back. The games only fill it in: EndScreenUI (2D, 3D, relays
// and their modes), RouteChoiceView and RunSessionGuessUI.
public class ResultsPage : MonoBehaviour
{
    public class Cell
    {
        public string text = "", under;
        public Color color = CourseUI.Ink;
        public Color underColor = CourseUI.InkMuted;
        public bool big, good;          // the column that decides; the best of its column, in green
        public float bar = -1f;         // life left, 0 to 1
        public Color barColor;
    }

    public class Column
    {
        public string head, under;
        public float width = 150f;      // at most; they shrink together when there are many
        public bool keeps;              // never shrinks
        public bool centred;            // a round or a leg
    }

    public class Row
    {
        public string place, name, under, tag;
        public string tip;              // shown when the mouse is on the row (everybody in a team)
        public Color color = CourseUI.InkMuted, tagColor = CourseUI.Accent;
        public Color? back;
        public bool me;
        public int medal;               // 1 to 3: gold, silver or bronze behind the place
        public List<Cell> cells = new List<Cell>();
    }

    public const float Side = 450f;
    const float NameLeft = 116f, Edge = 34f, Air = 7f;
    static readonly Color Best = CourseUI.Hex("2E8B57");

    Canvas own;
    RectTransform table, side;
    TextMeshProUGUI head, small, wait;
    ScrollRect scroll;
    RectTransform list, columns;
    Button back;
    TextMeshProUGUI mineTitle, mineSum, mineBalance;
    RectTransform mineLines, choices;
    public RectTransform Middle { get; private set; }   // between one's money and the buttons: the imposter vote
    readonly List<CanvasGroup> coming = new List<CanvasGroup>();
    float cameAt, countFrom = -1f;
    int sum;

    // parent: a canvas (or a page on one) of the game's own; none: a canvas of its own, under the chat, the pop-ups and the Esc menu
    public static ResultsPage Create(Transform parent, string heading, string under)
    {
        Canvas canvas = null;
        if (parent == null)
        {
            canvas = new GameObject("Results", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 130;
            ScreenSettings.Fit(canvas.GetComponent<CanvasScaler>());
            parent = canvas.transform;
        }
        Image page = CourseUI.Panel("Results page", parent, new Color(0.11f, 0.16f, 0.13f), false);
        CourseUI.Stretch(page.rectTransform);
        ResultsPage r = page.gameObject.AddComponent<ResultsPage>();
        r.own = canvas;
        r.Build(heading, under);
        return r;
    }

    // Away while something else is looked at (a replay), and back
    public bool Shown
    {
        get => own != null ? own.enabled : gameObject.activeSelf;
        set
        {
            if (own != null) own.enabled = value;
            else gameObject.SetActive(value);
        }
    }

    public void Remove()
    {
        if (this != null) Destroy(own != null ? own.gameObject : gameObject);
    }

    void Build(string heading, string under)
    {
        Backdrop(transform, heading, under, out head, out small);

        Image left = CourseUI.CardPanel("Table", transform);
        table = left.rectTransform;
        CourseUI.Stretch(table, 40f, Side + 64f, 152f, 124f);
        columns = CourseUI.Rect("Columns", table);
        CourseUI.Stretch(columns, Edge, 26f + Edge, 22f, 0f);
        list = CourseUI.ScrollList("Players", table, out scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, Edge, 26f + Edge, 92f, 24f);
        CourseUI.Column(list.gameObject, 10, new RectOffset(0, 0, 0, 4));
        FastScroll.Add(scroll)?.OnLightCard();

        Image right = CourseUI.CardPanel("Mine", transform);
        side = right.rectTransform;
        side.anchorMin = new Vector2(1f, 0f);
        side.anchorMax = Vector2.one;
        side.offsetMin = new Vector2(-Side - 40f, 124f);
        side.offsetMax = new Vector2(-40f, -152f);
        CourseUI.Column(right.gameObject, 12, new RectOffset(34, 34, 28, 30)).childForceExpandHeight = false;
        mineTitle = CourseUI.Text("Title", side, "", 36, CourseUI.Ink, FontStyles.Bold);
        mineSum = CourseUI.Text("Money", side, "", 60, CourseUI.Forest, FontStyles.Bold);
        CourseUI.Size(mineSum, 70);
        mineLines = CourseUI.Rect("Lines", side);
        CourseUI.Column(mineLines.gameObject, 6, new RectOffset(0, 0, 0, 0)).childForceExpandHeight = false;
        mineBalance = CourseUI.Text("Balance", side, "", 21, CourseUI.InkMuted);
        CourseUI.Size(mineBalance, 30);
        Middle = CourseUI.Rect("Middle", side);
        CourseUI.Size(Middle).flexibleHeight = 1f;
        choices = CourseUI.Rect("Choices", side);
        CourseUI.Column(choices.gameObject, 10, new RectOffset(0, 0, 0, 0)).childForceExpandHeight = false;
        Mine("", -1, null, false);

        // (the chat's button is in the corner to the left)
        back = CourseUI.Button("Back", transform, "", CourseUI.ButtonKind.Primary, null, 28);
        CourseUI.Place((RectTransform)back.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-40f, 32f), new Vector2(Side, 72f));
        back.gameObject.SetActive(false);
        wait = CourseUI.Text("Waiting", transform, "", 23, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(wait.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-40f, 32f), new Vector2(Side, 72f));
        Canvas.ForceUpdateCanvases();
    }

    // The forest behind and the heading in white, also on the pages one gets to from here (the split times)
    public static void Backdrop(Transform page, string heading, string under, out TextMeshProUGUI head, out TextMeshProUGUI small)
    {
        Sprite forest = Resources.Load<Sprite>("Sprites/e2bf7ebc-02a1-4b78-b52f-e0211eeac746");     // the lobby's forest
        if (forest != null)
        {
            RectTransform clip = CourseUI.Rect("Forest", page);
            CourseUI.Stretch(clip);
            clip.gameObject.AddComponent<RectMask2D>();
            Image picture = CourseUI.Panel("Picture", clip, new Color(0.50f, 0.60f, 0.52f), false);
            picture.sprite = forest;
            picture.type = Image.Type.Simple;
            picture.raycastTarget = false;
            AspectRatioFitter fit = picture.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = forest.rect.width / Mathf.Max(1f, forest.rect.height);
        }
        head = CourseUI.Text("Heading", page, heading, 56, Color.white, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(head.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(52f, -26f), new Vector2(1500f, 72f));
        small = CourseUI.Text("Under", page, under, 25, new Color(1f, 1f, 1f, 0.88f), FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(small.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(54f, -98f), new Vector2(1700f, 36f));
        small.enableWordWrapping = false;
    }

    public void Say(string heading, string under)
    {
        head.text = heading;
        small.text = under;
    }

    // The button at the bottom right; without anything to do: the text that says what one waits for
    public void Back(string text, Action click, string waiting = null)
    {
        back.gameObject.SetActive(click != null);
        wait.text = click == null ? waiting ?? "" : "";
        if (click == null) return;
        CourseUI.SetButtonText(back, text);
        back.onClick.RemoveAllListeners();
        back.onClick.AddListener(() => click());
    }

    // ---- The table ----

    public void Table(List<Column> heads, List<Row> rows, bool drop, string who = "Runner")
    {
        float at = scroll.verticalNormalizedPosition;
        foreach (Transform old in columns) Destroy(old.gameObject);
        foreach (Transform old in list) Destroy(old.gameObject);
        coming.Clear();
        cameAt = Time.unscaledTime;

        Canvas.ForceUpdateCanvases();
        float room = Mathf.Max(600f, columns.rect.width), keep = 0f, give = 0f;
        foreach (Column c in heads)
        {
            if (c.keeps) keep += c.width;
            else give += c.width;
        }
        float name = heads.Count > 7 ? 180f : 230f;
        float shrink = give <= 0f ? 1f : Mathf.Clamp((room - NameLeft - name - keep - 14f) / give, 0.1f, 1f);
        var wide = new List<float>();
        float all = 0f;
        foreach (Column c in heads)
        {
            wide.Add(c.keeps ? c.width : c.width * shrink);
            all += wide[wide.Count - 1];
        }
        name = room - NameLeft - all - 14f;     // what is left

        Label(columns, "Name", who, 21, CourseUI.InkMuted, NameLeft, 4f, name, 30f, TextAlignmentOptions.MidlineLeft);
        float x = room - 14f - all;
        for (int k = 0; k < heads.Count; k++)
        {
            Column c = heads[k];
            bool tight = wide[k] < 90f;
            // (as much air to the left as to the right: a column's texts never run into the next one's)
            TextAlignmentOptions align = c.centred ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineRight;
            Label(columns, "Head", c.head, tight ? 18 : 21, CourseUI.InkMuted, x + Air, 4f, wide[k] - Air * 2f, 30f, align);
            if (!string.IsNullOrEmpty(c.under) && !tight)
                Label(columns, "Under", c.under, 16, CourseUI.InkMuted, x + Air, 31f, wide[k] - Air * 2f, 22f, align, FontStyles.Normal);
            x += wide[k];
        }

        foreach (Row r in rows)
        {
            bool tall = r.cells.Exists(c => !string.IsNullOrEmpty(c.under) || c.bar >= 0f) || !string.IsNullOrEmpty(r.under) || !string.IsNullOrEmpty(r.tag);
            bool barred = r.cells.Exists(c => c.bar >= 0f);
            float high = barred ? 96f : tall ? 82f : 66f;
            Image row = CourseUI.Panel("Player", list, r.back ?? (r.me ? new Color(1f, 0.90f, 0.79f, 1f) : new Color(1f, 1f, 1f, 0.85f)));
            row.raycastTarget = !string.IsNullOrEmpty(r.tip);
            if (row.raycastTarget) HoverTip.Add(row, r.tip);
            CourseUI.Size(row, high);
            if (r.medal >= 1 && r.medal <= 3)
            {
                Image medal = CourseUI.Panel("Medal", row.transform, CourseUI.Hex(r.medal == 1 ? "F2C230" : r.medal == 2 ? "C9D0D4" : "DB9A5E"));
                medal.raycastTarget = false;
                CourseUI.Place(medal.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -high * 0.5f + 22f), new Vector2(44f, 44f));
            }
            Label(row.transform, "Place", r.place, 28, CourseUI.Ink, 10f, high * 0.5f - 20f, 60f, 40f, TextAlignmentOptions.Center);
            Image dot = CourseUI.Panel("Colour", row.transform, r.color);
            dot.raycastTarget = false;
            CourseUI.Place(dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(80f, -high * 0.5f + 11f), new Vector2(22f, 22f));
            string second = !string.IsNullOrEmpty(r.tag) ? r.tag : r.under;
            bool two = !string.IsNullOrEmpty(second);
            Label(row.transform, "Name", r.name, 27, CourseUI.Ink, NameLeft, two ? high * 0.5f - 32f : high * 0.5f - 20f, name - 8f, 40f, TextAlignmentOptions.MidlineLeft).richText = false;
            if (two) Label(row.transform, "Tag", second, 18, !string.IsNullOrEmpty(r.tag) ? r.tagColor : CourseUI.InkMuted, NameLeft, high * 0.5f + 6f, name - 8f, 26f, TextAlignmentOptions.MidlineLeft,
                !string.IsNullOrEmpty(r.tag) ? FontStyles.Bold : FontStyles.Normal);
            x = room - 14f - all;
            for (int k = 0; k < r.cells.Count && k < heads.Count; k++)
            {
                Cell c = r.cells[k];
                bool tight = wide[k] < 90f;
                TextAlignmentOptions align = heads[k].centred ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineRight;
                float left = x + Air, w = wide[k] - Air * 2f;
                bool under = !string.IsNullOrEmpty(c.under) && !tight;
                float up = c.bar >= 0f ? 6f : under ? high * 0.5f - 34f : high * 0.5f - 20f;
                Label(row.transform, "Value", c.text, c.big ? 31 : tight ? 18 : 25, c.good ? Best : c.color, left, up, w, 40f, align, c.good || c.big ? FontStyles.Bold : FontStyles.Normal);
                if (c.bar >= 0f)
                {
                    Image track = CourseUI.Panel("Track", row.transform, new Color(0f, 0f, 0f, 0.13f));
                    track.raycastTarget = false;
                    CourseUI.Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x + 24f, -48f), new Vector2(wide[k] - 32f, 10f));
                    if (c.bar > 0f)
                    {
                        Image life = CourseUI.Panel("Life", track.transform, c.barColor);
                        life.raycastTarget = false;
                        CourseUI.Stretch(life.rectTransform);
                        life.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(c.bar), 1f);
                    }
                }
                if (under) Label(row.transform, "Under", c.under, 18, c.underColor, left, c.bar >= 0f ? 62f : high * 0.5f + 5f, w, 26f, align, FontStyles.Italic);
                x += wide[k];
            }
            if (!drop) continue;
            CanvasGroup g = row.gameObject.AddComponent<CanvasGroup>();
            g.alpha = 0f;
            coming.Add(g);
        }
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = drop ? 1f : at;
    }

    static TextMeshProUGUI Label(Transform parent, string name, string text, float size, Color color, float x, float y, float width, float height, TextAlignmentOptions align, FontStyles style = FontStyles.Bold)
    {
        TextMeshProUGUI t = CourseUI.Text(name, parent, text, size, color, style, align);
        t.enableWordWrapping = false;
        // A long text gets smaller rather than cut
        t.enableAutoSizing = true;
        t.fontSizeMax = size;
        t.fontSizeMin = Mathf.Min(size, 13f);
        CourseUI.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(width, height));
        return t;
    }

    // ---- One's own result ----

    // total: the money, below 0 for none to speak of (watching, a contest); count: it counts up
    public void Mine(string title, int total, List<KeyValuePair<string, int>> lines, bool count)
    {
        mineTitle.text = title;
        mineTitle.gameObject.SetActive(!string.IsNullOrEmpty(title));
        bool money = total >= 0;
        mineSum.gameObject.SetActive(money);
        mineLines.gameObject.SetActive(money && lines != null && lines.Count > 0);
        mineBalance.gameObject.SetActive(money && Money.Instance != null);
        foreach (Transform old in mineLines) Destroy(old.gameObject);
        sum = total;
        countFrom = money && count ? Time.unscaledTime : -1f;
        if (!money) return;
        mineSum.text = "+" + MoneyLabel.Format(count ? 0 : total);
        if (Money.Instance != null) mineBalance.text = "You now have " + MoneyLabel.Format(Money.Instance.GetMoney());
        if (lines == null) return;
        foreach (KeyValuePair<string, int> line in lines)
        {
            // What for and how much, on the same line; a long text on two
            RectTransform row = CourseUI.Rect("Line", mineLines);
            CourseUI.Size(row, line.Key.Length > 24 ? 56f : 32f);
            TextMeshProUGUI what = CourseUI.Text("What", row, line.Key, 22, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            CourseUI.Stretch(what.rectTransform, 0f, 112f, 0f, 0f);
            what.enableAutoSizing = true;
            what.fontSizeMin = 16;
            what.fontSizeMax = 22;
            TextMeshProUGUI kr = CourseUI.Text("Kr", row, MoneyLabel.Format(line.Value), 22, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            CourseUI.Stretch(kr.rectTransform);
            kr.enableWordWrapping = false;
        }
    }

    public Button Choice(string text, Action click, string tip = null, CourseUI.ButtonKind kind = CourseUI.ButtonKind.Light)
    {
        Button b = CourseUI.Button(text, choices, text, kind, () => click(), 24);
        CourseUI.Size(b, 60);
        if (tip != null) HoverTip.Add(b, tip);
        return b;
    }

    void Update()
    {
        // The rows come one after the other, then the money counts up
        float t = Time.unscaledTime - cameAt;
        for (int i = 0; i < coming.Count; i++) if (coming[i] != null) coming[i].alpha = Mathf.Clamp01((t - 0.12f * i) / 0.18f);
        if (coming.Count > 0 && t > 0.12f * coming.Count + 0.3f) coming.Clear();
        if (countFrom < 0f) return;
        float k = Mathf.Clamp01((Time.unscaledTime - countFrom) / 0.9f);
        mineSum.text = "+" + MoneyLabel.Format(Mathf.RoundToInt(sum * (1f - (1f - k) * (1f - k))));
        if (k >= 1f) countFrom = -1f;
    }

    // ---- A place to look at in 3D ----

    // A small window with one button for each ("Start", "1", "2" ...)
    public static void Pick(string heading, string under, List<KeyValuePair<string, Action>> places)
    {
        GameObject go = new GameObject("Pick a place", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        Image dim = CourseUI.Panel("Dim", go.transform, new Color(0f, 0f, 0f, 0.45f), false);
        CourseUI.Stretch(dim.rectTransform);
        Button outside = dim.gameObject.AddComponent<Button>();
        outside.transition = Selectable.Transition.None;
        outside.onClick.AddListener(() => Destroy(go));
        const int Across = 7;
        int lines = (places.Count + Across - 1) / Across;
        Image card = CourseUI.CardPanel("Card", go.transform);
        card.color = CourseUI.CardSolid;
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(840f, 236f + lines * 68f));
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, heading, 38, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(36f, -26f), new Vector2(768f, 50f));
        TextMeshProUGUI what = CourseUI.Text("What", card.transform, under, 22, CourseUI.InkMuted);
        CourseUI.Place(what.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(36f, -78f), new Vector2(768f, 34f));
        for (int i = 0; i < places.Count; i++)
        {
            Action chosen = places[i].Value;
            Button b = CourseUI.Button(places[i].Key, card.transform, places[i].Key, CourseUI.ButtonKind.Light, () =>
            {
                // (gone at once: the 3D view puts away every window it finds, and brings them back)
                go.SetActive(false);
                Destroy(go);
                chosen();
            }, 24);
            CourseUI.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(36f + i % Across * 110f, -126f - i / Across * 68f), new Vector2(102f, 58f));
        }
        Button close = CourseUI.Button("Close", card.transform, "Close", CourseUI.ButtonKind.Secondary, () => Destroy(go), 24);
        CourseUI.Place((RectTransform)close.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 26f), new Vector2(300f, 58f));
    }
}
