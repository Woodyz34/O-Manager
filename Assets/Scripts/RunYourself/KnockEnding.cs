using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Elimination in "Where did you start?": a round that is over before its time, as nobody under the red line has a guess left
// (2026-12-31, Anders: "ska den sluta abrupt, eller ska det vara nån animation till det?"). The clock has stopped; the red line
// locks, those who bluffed show how far off they are, and those under the line fall out one by one, the last one first.
// Then comes the usual result of the round. Three to four seconds, however many go out.
public class KnockEnding : MonoBehaviour
{
    public class Line
    {
        public string name, place, distance;
        public Color colour;
        public bool me, outs, bluffs;
        // (made here)
        public RectTransform row;
        public CanvasGroup fade;
        public Image back;
        public TextMeshProUGUI far;
        public float y, falls = float.MaxValue;
        public bool shown, fell;
    }

    const int MostLines = 10, MostOut = 6;
    const float Wide = 760f, High = 62f, Step = 68f, Top = 150f;
    const float Locks = 0.55f, Locked = 1.35f, Reveal = 0.7f, FallApart = 0.45f, FallsAtMost = 1.3f, Rests = 0.75f;

    List<Line> lines;
    RectTransform card, red;
    CanvasGroup all;
    Image redLine;
    GuessSounds sounds;
    float time, reveals, ends;
    bool locked, told;
    int fallen;

    public bool Over => time >= ends;

    // everybody: all who are in, the closest first
    public static KnockEnding Play(Transform page, string title, string under, List<Line> everybody)
    {
        RectTransform root = CourseUI.Rect("Ending", page);
        CourseUI.Stretch(root);
        KnockEnding e = root.gameObject.AddComponent<KnockEnding>();
        e.Build(root, title, under, everybody);
        return e;
    }

    // Those on both sides of the red line, at most ten; the player itself always
    static List<Line> Seen(List<Line> everybody, out int more)
    {
        int keep = everybody.FindIndex(l => l.outs), me = everybody.FindIndex(l => l.me);
        if (keep < 0) keep = everybody.Count;
        int outs = Mathf.Min(everybody.Count - keep, MostOut), from = Mathf.Max(0, keep - (MostLines - outs));
        List<Line> seen = everybody.GetRange(from, keep - from + outs);
        if (me >= 0 && me < from) seen[0] = everybody[me];
        else if (me >= keep + outs) seen[seen.Count - 1] = everybody[me];
        more = everybody.Count - keep - outs;
        return seen;
    }

    void Build(RectTransform root, string title, string under, List<Line> everybody)
    {
        all = root.gameObject.AddComponent<CanvasGroup>();
        Image dim = CourseUI.Panel("Dim", root, new Color(0.03f, 0.06f, 0.05f, 0.62f));
        dim.sprite = null;
        CourseUI.Stretch(dim.rectTransform);
        sounds = GuessSounds.Add(gameObject);
        lines = Seen(everybody, out int more);
        float high = Top + lines.Count * Step + 14f + (more > 0 ? 40f : 0f) + 24f;
        Image panel = CourseUI.Panel("Card", root, new Color(0.10f, 0.15f, 0.13f, 0.94f));
        card = panel.rectTransform;
        CourseUI.Place(card, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Wide + 60f, high));
        Text(card, title, 54, Color.white, new Vector2(30f, -24f), new Vector2(Wide, 66f), TextAlignmentOptions.Center);
        Text(card, under, 27, new Color(1f, 1f, 1f, 0.75f), new Vector2(30f, -92f), new Vector2(Wide, 38f), TextAlignmentOptions.Center);

        float y = Top;
        for (int i = 0; i < lines.Count; i++)
        {
            Line l = lines[i];
            if (l.outs && red == null)
            {
                redLine = CourseUI.Panel("Red line", card, CourseUI.Hex("FF5A46"));
                red = redLine.rectTransform;
                CourseUI.Place(red, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -y - 4f), new Vector2(Wide, 6f));
                y += 14f;
            }
            l.y = -y - High / 2f;
            AddLine(l);
            y += Step;
        }
        if (more > 0) Text(card, "and " + more + " more " + (more == 1 ? "goes" : "go") + " out", 24, CourseUI.Hex("FFB4A6"), new Vector2(30f, -y), new Vector2(Wide, 34f), TextAlignmentOptions.Center);

        bool bluffs = lines.Exists(l => l.bluffs);
        reveals = bluffs ? Locked : float.MaxValue;
        // The one furthest off first
        List<Line> outs = lines.FindAll(l => l.outs);
        float at = Locked + (bluffs ? Reveal : 0f), apart = outs.Count > 1 ? Mathf.Min(FallApart, FallsAtMost / (outs.Count - 1)) : 0f;
        for (int i = outs.Count - 1; i >= 0; i--, at += apart) outs[i].falls = at;
        ends = at - apart + Rests;
        At(0f);
    }

    void AddLine(Line l)
    {
        l.back = CourseUI.Panel("Player", card, l.me ? new Color(1f, 1f, 1f, 0.2f) : new Color(1f, 1f, 1f, 0.07f));
        l.row = l.back.rectTransform;
        CourseUI.Place(l.row, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, l.y), new Vector2(Wide, High));
        l.fade = l.row.gameObject.AddComponent<CanvasGroup>();
        Text(l.row, l.place, 28, new Color(1f, 1f, 1f, 0.75f), new Vector2(20f, 0f), new Vector2(64f, High), TextAlignmentOptions.MidlineLeft);
        Image dot = CourseUI.Panel("Colour", l.row, l.colour);
        CourseUI.Place(dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(90f, -(High - 20f) / 2f), new Vector2(20f, 20f));
        Text(l.row, l.name, 30, Color.white, new Vector2(128f, 0f), new Vector2(400f, High), TextAlignmentOptions.MidlineLeft);
        l.far = Text(l.row, l.distance, 30, Color.white, new Vector2(Wide - 220f, 0f), new Vector2(200f, High), TextAlignmentOptions.MidlineRight);
        if (!l.bluffs) return;
        l.far.text = "bluff ?";
        l.far.color = CourseUI.Hex("FFD27A");
    }

    static TextMeshProUGUI Text(Transform parent, string text, float size, Color colour, Vector2 at, Vector2 room, TextAlignmentOptions align)
    {
        TextMeshProUGUI t = CourseUI.Text("Text", parent, text, size, colour, FontStyles.Bold, align);
        CourseUI.Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), at, room);
        t.richText = false;
        t.enableWordWrapping = false;
        t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    // (a long frame does not eat it)
    void Update() => At(Mathf.Min(Time.unscaledDeltaTime, 0.05f));

    void At(float dt)
    {
        time += dt;
        all.alpha = Mathf.Clamp01(time / 0.2f);
        card.localScale = Vector3.one * (0.94f + 0.06f * Mathf.Clamp01(time / 0.2f));

        // The line comes down from thick and wide, and holds
        if (red != null)
        {
            float k = Mathf.Clamp01((time - 0.2f) / (Locks - 0.2f)), after = Mathf.Max(0f, time - Locks);
            redLine.color = Color.Lerp(CourseUI.Hex("FFFFFF"), CourseUI.Hex("FF5A46"), locked ? Mathf.Clamp01(after / 0.3f) : 0f);
            red.localScale = new Vector3(Mathf.Lerp(0f, 1f, 1f - (1f - k) * (1f - k)), 1f + 2f * Mathf.Exp(-after * 8f) * (locked ? 1f : 0f), 1f);
            if (!locked && time >= Locks)
            {
                locked = true;
                sounds.Flag();
            }
        }
        if (!told && time >= reveals)
        {
            told = true;
            sounds.More();
        }
        foreach (Line l in lines)
        {
            if (l.bluffs && time >= reveals)
            {
                // Turned over: flat at half the way, then with the distance on it
                float k = Mathf.Clamp01((time - reveals) / 0.35f);
                if (k >= 0.5f && !l.shown)
                {
                    l.shown = true;
                    l.far.text = l.distance;
                    l.far.color = Color.white;
                }
                l.far.rectTransform.localScale = new Vector3(1f, Mathf.Abs(Mathf.Cos(k * Mathf.PI)), 1f);
            }
            if (!l.outs) continue;
            float late = time - l.falls;
            if (locked) l.back.color = Color.Lerp(l.back.color, new Color(1f, 0.35f, 0.27f, l.me ? 0.55f : 0.34f), 0.15f);
            if (late < 0f) continue;
            if (!l.fell)
            {
                l.fell = true;
                sounds.Fall(fallen++);
            }
            // A jerk upwards, then down and away with a tilt
            l.row.anchoredPosition = new Vector2(0f, l.y + 170f * late - 1500f * late * late);
            l.row.localRotation = Quaternion.Euler(0f, 0f, (fallen % 2 == 0 ? 14f : -14f) * late);
            l.fade.alpha = 1f - Mathf.Clamp01((late - 0.15f) / 0.35f);
        }
    }
}
