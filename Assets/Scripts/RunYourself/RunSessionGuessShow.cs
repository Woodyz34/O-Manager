using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// How the result of a round is shown (2026-12-29, Anders): first the place where one stood, close up. Then the map zooms out in
// one long, even movement (2026-12-29, Anders: in steps it looked jerky), tick, tick, tick, while the dashed lines grow out from the start; every guess they reach drops its pin, the nearest
// first. With the whole picture there the points are counted up, and with lives the life ticks down in the bars, the
// multipliers go up (x1 to x2) and those with nothing left are out, with a sound and a sign of their own.
// A click goes straight to the end of it. The host's Next round waits as long as it takes, so that nobody misses it.
public partial class RunSession
{
    // A player's row on the card, as it stands when all is counted (AddResultRow); the show takes it there
    class GuessLine
    {
        public GuessRow r;
        public CanvasGroup fade;
        public Image back;
        public TextMeshProUGUI points, lost, sum, times, left;
        public RectTransform bar;
        public Image barColour;
        public float landed = -1f;      // when its pin came
        public GuessLines.Line line;
        public GuessMapView.Mark pin;
        public double metres;
    }

    class GuessShow
    {
        public GuessRound round;
        public List<GuessLine> lines;
        public GuessMapView.Mark flag;
        public GuessSounds sounds;
        public TextMeshProUGUI under, hint;
        public string closest;
        public Vector3 from, to;            // the view: close up, and with everything on it
        public CoursePoint start;
        public int ticks;
        public float far;                   // metres to the guess furthest off
        public float time, zoomed, counted, drained, over;
        public int ticked = -1, counts = -1, drains = -1, pins;
        public bool timesTold, outTold;
        public List<GuessRow> outs;
    }

    GuessShow guessShow;
    float guessNextFrom;                    // the host's button waits until then
    const float ShowStart = 0.75f, TickTime = 0.21f, CountTime = 0.9f, DrainTime = 1.2f;

    void BeginGuessShow(GuessRound round, List<GuessLine> lines, GuessMapView.Mark flag, TextMeshProUGUI under)
    {
        var show = new GuessShow { round = round, lines = lines, flag = flag, under = under, closest = under.text, start = round.start };
        guessShow = show;
        under.text = "";
        GuessMapView map = guessResultMap;
        // (the pins and the lines are there from DrawGuessRound; what is on the map now is how it ends)
        show.to = map.View;
        show.from = map.ViewOf(round.start, Mathf.Max(show.to.z, map.CloseTo(170f)));
        show.ticks = Mathf.Clamp(Mathf.RoundToInt(Mathf.Log(show.from.z / show.to.z) / Mathf.Log(1.32f)), 4, 12);
        foreach (GuessLine l in lines) if (l.pin != null) show.far = Mathf.Max(show.far, (float)l.metres);
        show.zoomed = ShowStart + show.ticks * TickTime + 0.45f;
        show.counted = show.zoomed + (guessKnock ? 0.4f : CountTime + 0.35f);
        show.outs = GuessGoesOut ? round.sides.FindAll(r => !r.wasOut && r.life <= 0) : new List<GuessRow>();
        show.drained = show.counted + (guessLives ? DrainTime + 0.25f : 0f);
        show.over = GuessGoesOut ? show.drained + 0.8f : show.counted;
        guessNextFrom = Time.unscaledTime + (Online ? show.over + (show.outs.Count > 0 ? 1.4f : 0.2f) : 0.6f);
        // (the winner's fireworks are not cut short by the host)
        if (guessKnock && Online && round.sides.FindAll(r => r.life > 0).Count == 1) guessNextFrom += 3f;
        show.sounds = GuessSounds.Add(guessResultPage);
        map.interactive = false;
        Image tip = Chip("Skip", map.transform, new Vector2(0.5f, 0f), new Vector2(0f, 20f), new Vector2(230f, 40f));
        show.hint = CourseUI.Text("Text", tip.transform, "Click to skip", 19, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(show.hint.rectTransform);
        ShowAt(show);
    }

    // Every frame while a round's result is up
    void GuessShowTick(float dt)
    {
        GuessShow show = guessShow;
        if (show == null) return;
        if (guessResultPage == null || guessResultMap == null)
        {
            guessShow = null;
            return;
        }
        // (a long frame, as when the page has just been laid out, does not eat the show)
        show.time += Mathf.Min(dt, 0.05f);
        bool skip = !menuOpen && show.time > 0.3f && Input.GetMouseButtonDown(0);
        if (skip) show.time = show.over + 1f;
        ShowAt(show, skip);
        if (show.time < show.over) return;
        // (what still moved stands where it ends)
        show.time += 5f;
        ShowAt(show, true);
        guessShow = null;
        guessResultMap.interactive = true;
        guessResultMap.View = show.to;
        if (show.hint != null) Destroy(show.hint.transform.parent.gameObject);
        // Full points: gold and fireworks
        GuessRow mine = show.round.sides.Find(r => r.me);
        if (!guessKnock && mine != null && mine.pin && mine.points >= GuessPlaceGame.MaxPoints)
            JackpotShow.Play(guessResultPage.transform, mine.points, "Right on the spot: only " + Metres(mine.metres) + " from the start");
    }

    // The whole zoom, 0 to 1: soft off and soft in, the same speed all the way between
    static float Glide(float t)
    {
        const float Soft = 0.3f;        // of the time, at each end
        t = Mathf.Clamp01(t);
        float Rise(float x)             // how far while the speed goes from 0 to 1 as a smooth step
        {
            x /= Soft;
            return Soft * (x * x * x - 0.5f * x * x * x * x);
        }
        float far = 1f - Soft;          // the whole way at that speed
        if (t < Soft) return Rise(t) / far;
        if (t > 1f - Soft) return 1f - Rise(1f - t) / far;
        return (0.5f * Soft + t - Soft) / far;
    }

    // Up a little too far and back
    static float Pop(float t) => t <= 0f ? 0f : t >= 0.4f ? 1f : 1f + 0.35f * Mathf.Sin(t / 0.4f * Mathf.PI) - (1f - Mathf.Clamp01(t / 0.12f));

    void ShowAt(GuessShow show, bool quiet = false)
    {
        GuessMapView map = guessResultMap;
        float time = show.time;

        // ---- The map ----
        float at = (time - ShowStart) / TickTime;
        int tick = Mathf.FloorToInt(at);
        float k = Glide(at / show.ticks);
        if (tick >= 0 && tick < show.ticks && tick != show.ticked && !quiet) show.sounds.Tick(tick / (float)show.ticks);
        if (show.ticked < 0 && time > 0.12f && show.flag.pin.rectTransform.localScale.x <= 0f && !quiet) show.sounds.Flag();
        show.ticked = Mathf.Max(show.ticked, tick);
        float close = show.from.z * Mathf.Pow(show.to.z / show.from.z, k);
        // The start slides evenly from the middle of the frame to where it ends up
        Vector2 from = show.from, to = show.to;
        float slide = show.from.z - show.to.z < 0.0001f * show.from.z ? k : (1f / close - 1f / show.from.z) / (1f / show.to.z - 1f / show.from.z);
        Vector2 middle = Vector2.Lerp(from, to, slide);
        if (time < show.zoomed + 0.3f || quiet) map.View = new Vector3(middle.x, middle.y, close);
        show.flag.pin.rectTransform.localScale = Vector3.one * Pop(time - 0.12f);

        // ---- The lines and the pins ----
        // As far as the lines reach now: as the zoom, by as many times more with every tick
        float reach = k <= 0f ? 0f : k >= 1f ? float.MaxValue : 12f * Mathf.Pow(Mathf.Max(1.2f, show.far / 12f), k);
        foreach (GuessLine l in show.lines)
        {
            if (l.pin != null)
            {
                float share = l.metres <= reach ? 1f : (float)(reach / l.metres);
                map.Grow(l.line, share);
                if (share >= 1f && l.landed < 0f)
                {
                    l.landed = quiet ? time - 1f : time;
                    if (!quiet) show.sounds.Pin(show.pins);
                    show.pins++;
                }
                l.pin.pin.rectTransform.localScale = Vector3.one * (l.landed < 0f ? 0f : Pop(time - l.landed));
            }
            // The row comes with its pin; those without one when the whole map is there
            else if (l.landed < 0f && k >= 1f) l.landed = quiet ? time - 1f : time;
            if (l.fade != null) l.fade.alpha = l.landed < 0f ? 0f : Mathf.Clamp01((time - l.landed) / 0.2f);
        }
        if (k >= 1f && show.under.text.Length == 0) show.under.text = show.closest;

        // ---- The points ----
        float count = Mathf.Clamp01((time - show.zoomed) / CountTime);
        int counts = time < show.zoomed ? -1 : Mathf.FloorToInt(count * 12f);
        if (counts > show.counts && counts < 12 && !quiet && !guessKnock) show.sounds.Count(count);
        show.counts = Mathf.Max(show.counts, counts);
        // ---- The life ----
        float drain = guessLives ? Mathf.Clamp01((time - show.counted) / DrainTime) : 1f;
        int drains = time < show.counted ? -1 : Mathf.FloorToInt(drain * 14f);
        bool anyLost = guessLives && show.round.sides.Exists(r => r.Lost > 0);
        if (anyLost && drains > show.drains && drains < 14 && !quiet) show.sounds.Drain(drain);
        show.drains = Mathf.Max(show.drains, drains);
        foreach (GuessLine l in show.lines) LineAt(l, 1f - (1f - count) * (1f - count), time >= show.counted, drain, time - show.drained);
        if (guessKnock) KnockShowAt(show, time, quiet);
        if (!guessLives) return;

        // ---- The multipliers, and those who are out ----
        if (!show.timesTold && time >= show.drained)
        {
            show.timesTold = true;
            if (!quiet && show.round.sides.Exists(r => !r.wasOut && r.life > 0 && r.timesAfter > r.times)) show.sounds.More();
        }
        if (!show.outTold && time >= show.drained + 0.45f)
        {
            show.outTold = true;
            if (show.outs.Count == 0) return;
            show.sounds.Gone();
            GuessOutSign.Play(guessResultMap.transform, guessResultPage.transform, show.outs.ConvertAll(r => r.me ? "You" : r.name), show.outs.Exists(r => r.me), guessTeams);
        }
    }

    // A row with this much of its points and its life counted. sums: what the life is worked out from is shown.
    // late: seconds since the life was counted (the multiplier goes up, OUT comes)
    static void LineAt(GuessLine l, float count, bool sums, float drain, float late)
    {
        GuessRow r = l.r;
        if (l.points == null) return;       // (only a pin: a teammate was closer)
        l.points.text = Many(Mathf.RoundToInt(r.points * count)) + " p";
        if (l.bar == null || r.wasOut) return;
        l.sum.alpha = sums ? 1f : 0f;
        l.lost.text = !sums ? "" : LostText(r, drain);
        float life = Mathf.Lerp(r.lifeBefore, r.life, drain);
        l.bar.anchorMax = new Vector2(Mathf.Clamp01(life / GuessPlaceGame.Lives), 1f);
        l.barColour.enabled = life >= 1f;
        bool gone = r.life <= 0 && late >= 0.45f;
        l.left.text = gone ? "OUT" : Many(Mathf.CeilToInt(life)) + " left";
        l.left.color = gone ? CourseUI.Danger : CourseUI.Ink;
        l.left.rectTransform.localScale = Vector3.one * (gone ? 1f + 1.3f * Mathf.Exp(-(late - 0.45f) * 9f) : 1f);
        if (gone) l.back.color = Color.Lerp(l.back.color, new Color(0.86f, 0.80f, 0.77f, 1f), 0.2f);
        bool up = late >= 0f && r.timesAfter > r.times;
        l.times.text = r.life <= 0 && late >= 0f ? "" : TimesText(r, up);
        l.times.rectTransform.localScale = Vector3.one * (up ? 1f + 1.1f * Mathf.Exp(-late * 6f) : 1f);
    }

    static string LostText(GuessRow r, float drain) => r.damage > 0 ? "-" + Many(Mathf.RoundToInt(r.damage * drain)) + " life" : "No life lost";

    // The player's own multiplier: in this round, or already the one from now on
    static string TimesText(GuessRow r, bool after) => after ? "<color=#8A968D>×" + r.times + " to </color><color=#C0392B>×" + r.timesAfter + "</color>" : "<color=#3F7D54>×" + r.times + "</color>";

    // "1 022 p behind × 3": why it cost so much
    static string SumText(GuessRow r) => r.behind > 0 ? Many(r.behind) + " p behind the best  ×  " + r.times : "";
}

// Somebody is out: "You are out" over the whole page in red, or a sign with the names over the map. It takes no clicks and goes by itself
public class GuessOutSign : MonoBehaviour
{
    RectTransform sign;
    CanvasGroup fade;
    GuessOutEdge edge;
    float time;
    bool me;

    public static void Play(Transform map, Transform page, List<string> names, bool me, bool teams = false, string says = null)
    {
        RectTransform root = CourseUI.Rect("Out", me ? page : map);
        CourseUI.Stretch(root);
        GuessOutSign s = root.gameObject.AddComponent<GuessOutSign>();
        s.me = me;
        s.fade = root.gameObject.AddComponent<CanvasGroup>();
        s.fade.blocksRaycasts = s.fade.interactable = false;
        if (me)
        {
            RectTransform all = CourseUI.Rect("Edge", root);
            CourseUI.Stretch(all);
            s.edge = all.gameObject.AddComponent<GuessOutEdge>();
            s.edge.raycastTarget = false;
        }
        List<string> others = names == null ? new List<string>() : names.FindAll(n => n != "You");
        string text = says != null ? says : me ? (teams ? "YOUR TEAM IS OUT" : "YOU ARE OUT") : others.Count == 1 ? others[0] + " is out!" : others.Count <= 3 ? string.Join(", ", others.GetRange(0, others.Count - 1)) + " and " + others[others.Count - 1] + " are out!" : others.Count + (teams ? " teams are out!" : " players are out!");
        s.sign = CourseUI.Rect("Sign", root);
        CourseUI.Place(s.sign, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(1500f, 260f));
        TextMeshProUGUI big = CourseUI.Text("Text", s.sign, text, me ? 150 : says != null ? 110 : 72, me ? CourseUI.Hex("FF5A46") : Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(big.rectTransform);
        big.richText = false;
        big.enableWordWrapping = false;
        TextEdge.Add(big, me ? 6f : 5f);
        if (me && others.Count > 0)
        {
            TextMeshProUGUI small = CourseUI.Text("Also", s.sign, "and so " + (others.Count == 1 ? "is " + others[0] : "are " + (others.Count <= 3 ? string.Join(", ", others) : others.Count + " others")), 34, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            CourseUI.Place(small.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -110f), new Vector2(1400f, 50f));
            small.richText = false;
            TextEdge.Add(small, 3f);
        }
        s.Update();
    }

    void Update()
    {
        time += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        float stays = me ? 2.6f : 2.1f;
        if (time > stays + 0.7f)
        {
            Destroy(gameObject);
            return;
        }
        // Down from large, a blow and a shake, then it sinks as it fades
        float hit = Mathf.Clamp01(time / 0.16f), after = Mathf.Max(0f, time - 0.16f), leave = Mathf.Clamp01((time - stays) / 0.7f);
        float shake = (me ? 26f : 12f) * Mathf.Exp(-after * 7f) * (hit >= 1f ? 1f : 0f);
        sign.localScale = Vector3.one * (Mathf.Lerp(2.6f, 1f, hit * hit) + 0.03f * after);
        sign.anchoredPosition = new Vector2(Mathf.Sin(time * 71f) * shake, 40f + Mathf.Cos(time * 83f) * shake - 60f * leave * leave);
        sign.localRotation = Quaternion.Euler(0f, 0f, me ? -4f * hit : -3f * hit);
        fade.alpha = Mathf.Clamp01(time / 0.1f) * (1f - leave);
        if (edge != null) edge.Set(Mathf.Exp(-after * 5f) * hit, hit);
    }
}

// Red round the edges of the page, a flash as the blow comes
[RequireComponent(typeof(CanvasRenderer))]
public class GuessOutEdge : MaskableGraphic
{
    float flash, on;

    public void Set(float flashed, float shown)
    {
        flash = flashed;
        on = shown;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        Color middle = new Color(0.10f + 0.6f * flash, 0.02f, 0.02f, (0.42f + 0.4f * flash) * on), rim = new Color(0.62f, 0.05f, 0.03f, 0.92f * on);
        const int Steps = 32;
        // The middle, dark; then out to an ellipse beyond the corners, red
        vh.AddVert(r.center, middle, Vector2.zero);
        for (int ring = 0; ring < 2; ring++)
            for (int i = 0; i < Steps; i++)
            {
                float a = i * Mathf.PI * 2f / Steps, wide = ring == 0 ? 0.62f : 1.45f;
                vh.AddVert(r.center + new Vector2(Mathf.Cos(a) * r.width * 0.5f * wide, Mathf.Sin(a) * r.height * 0.5f * wide), ring == 0 ? middle : rim, Vector2.zero);
            }
        for (int i = 0; i < Steps; i++)
        {
            int a = 1 + i, b = 1 + (i + 1) % Steps;
            vh.AddTriangle(0, a, b);
            vh.AddTriangle(a, a + Steps, b + Steps);
            vh.AddTriangle(a, b + Steps, b);
        }
    }
}
