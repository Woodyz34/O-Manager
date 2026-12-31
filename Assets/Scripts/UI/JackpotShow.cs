using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Full points in "Where did you start?" (2026-12-28, Anders: "det ska ju vara extra coolt, liksom jackpot"): the points
// count up in gold in the middle of the screen, then fireworks, rays of light and a rain of gold coins, with a fanfare.
// It lies over the result and takes no clicks, so Next round can be pressed at once; it goes away by itself.
public class JackpotShow : MonoBehaviour
{
    struct Bit
    {
        public Vector2 at, speed;
        public float age, life, size, turn, spin;
        public Color32 color;
        public bool spark;          // from a firework; else a coin or a piece of gold paper
        public bool coin;
    }

    const float Counted = 0.9f, RainEnds = 4.8f, Leaves = 5.4f, Gone = 8.5f;
    static readonly float[] BurstAt = { 0.9f, 1.0f, 1.45f, 1.9f, 2.25f, 2.7f, 3.1f, 3.6f, 4.1f };
    static readonly Color32[] SparkColors = { new Color32(255, 214, 92, 255), new Color32(255, 246, 200, 255), new Color32(255, 140, 60, 255), new Color32(126, 214, 255, 255), new Color32(255, 110, 150, 255), new Color32(140, 235, 140, 255) };

    readonly List<Bit> bits = new List<Bit>();
    RectTransform root, words;
    CanvasGroup wordsFade;
    TextMeshProUGUI number;
    JackpotPicture behind, front;
    int points, burst;
    string says, second = "JACKPOT!";       // says: this instead of the points
    float time, rainDue;
    bool sounded;
    AudioSource voice;

    public static void Play(Transform page, int points, string under)
    {
        Prepare();
        RectTransform root = CourseUI.Rect("Jackpot", page);
        CourseUI.Stretch(root);
        root.gameObject.AddComponent<JackpotShow>().Build(root, points, under);
    }

    // The winner of a game: the same, with words instead of points (2026-12-31, Anders: elimination)
    public static void Win(Transform page, string second, string under)
    {
        Prepare();
        RectTransform root = CourseUI.Rect("Jackpot", page);
        CourseUI.Stretch(root);
        JackpotShow show = root.gameObject.AddComponent<JackpotShow>();
        show.says = "YOU WIN!";
        show.second = second;
        show.Build(root, 0, under);
    }

    void Build(RectTransform at, int full, string under)
    {
        root = at;
        points = full;
        behind = Picture("Rays");
        words = CourseUI.Rect("Words", root);
        CourseUI.Place(words, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1500f, 520f));
        wordsFade = words.gameObject.AddComponent<CanvasGroup>();
        wordsFade.blocksRaycasts = wordsFade.interactable = false;
        number = Golden("Points", says ?? "0", 250, 70f, 300f);
        Golden("Jackpot", second, 92, -110f, 120f);
        TextMeshProUGUI small = CourseUI.Text("Under", words, under, 32, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(small.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -190f), new Vector2(1400f, 50f));
        TextEdge.Add(small, 3f);
        front = Picture("Gold");
        voice = gameObject.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        voice.spatialBlend = 0f;
        voice.volume = 0.75f;
        Update();
    }

    JackpotPicture Picture(string name)
    {
        RectTransform r = CourseUI.Rect(name, root);
        CourseUI.Stretch(r);
        JackpotPicture p = r.gameObject.AddComponent<JackpotPicture>();
        p.raycastTarget = false;
        p.show = this;
        return p;
    }

    TextMeshProUGUI Golden(string name, string text, float size, float y, float height)
    {
        TextMeshProUGUI t = CourseUI.Text(name, words, text, size, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(t.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(1500f, height));
        t.enableWordWrapping = false;
        t.enableVertexGradient = true;
        Color top = CourseUI.Hex("FFF6C4"), low = CourseUI.Hex("F0A21A");
        t.colorGradient = new VertexGradient(top, top, low, low);
        TextEdge.Add(t, size * 0.022f + 1.5f);
        return t;
    }

    void Update()
    {
        // (a long frame, as when the result has just been laid out, does not eat the show)
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        time += dt;
        if (time > Gone)
        {
            Destroy(gameObject);
            return;
        }
        if (!sounded)
        {
            AudioClip clip = Fanfare();
            if (clip != null || time > 0.5f) sounded = true;
            if (clip != null)
            {
                voice.clip = clip;
                voice.time = Mathf.Min(time, 0.5f);
                voice.Play();
            }
        }

        // The number: up from 0, a jump when it is there, then it breathes
        float k = Mathf.Clamp01(time / Counted), eased = 1f - (1f - k) * (1f - k);
        string text = says ?? Mathf.RoundToInt(points * eased).ToString("N0", System.Globalization.CultureInfo.InvariantCulture).Replace(",", " ");
        if (number.text != text) number.text = text;
        float after = time - Counted, scale = 0.55f + 0.45f * eased;
        if (after > 0f) scale = 1f + 0.38f * Mathf.Exp(-after * 5f) * Mathf.Cos(after * 13f) + 0.018f * Mathf.Sin(after * 3.2f);
        float leave = Mathf.Clamp01((time - Leaves) / 0.7f);
        words.localScale = Vector3.one * (scale * (1f + 0.25f * leave));
        wordsFade.alpha = Mathf.Clamp01(time / 0.2f) * (1f - leave);

        Vector2 half = root.rect.size / 2f;
        while (burst < BurstAt.Length && time >= BurstAt[burst]) Burst(half, burst++);
        rainDue += time > Counted && time < RainEnds ? dt * 58f : 0f;
        for (; rainDue >= 1f; rainDue -= 1f) Drop(half);

        for (int i = bits.Count - 1; i >= 0; i--)
        {
            Bit b = bits[i];
            b.age += dt;
            if (b.age > b.life || b.at.y < -half.y - 60f)
            {
                bits[i] = bits[bits.Count - 1];
                bits.RemoveAt(bits.Count - 1);
                continue;
            }
            if (b.spark)
            {
                b.speed *= Mathf.Exp(-dt * 2.1f);
                b.speed.y -= 260f * dt;
            }
            else
            {
                b.speed.y = Mathf.Max(b.speed.y - 900f * dt, b.coin ? -760f : -330f);
                b.at.x += Mathf.Sin(b.age * 3f + b.turn) * (b.coin ? 10f : 60f) * dt;
                b.turn += b.spin * dt;
            }
            b.at += b.speed * dt;
            bits[i] = b;
        }
        behind.SetVerticesDirty();
        front.SetVerticesDirty();
    }

    void Burst(Vector2 half, int n)
    {
        // The first two beside the number, then all over the upper part of the screen
        Vector2 at = n < 2 ? new Vector2((n == 0 ? -0.5f : 0.5f) * half.x, 0.25f * half.y) : new Vector2(Random.Range(-0.85f, 0.85f) * half.x, Random.Range(0.05f, 0.8f) * half.y);
        Color32 a = SparkColors[n % SparkColors.Length], c = SparkColors[(n * 2 + 1) % SparkColors.Length];
        const int Sparks = 84;
        for (int i = 0; i < Sparks; i++)
        {
            float angle = (i + Random.value) * Mathf.PI * 2f / Sparks, speed = Random.Range(0.35f, 1f);
            speed = Mathf.Sqrt(speed) * Random.Range(720f, 900f);
            bits.Add(new Bit { spark = true, at = at, speed = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed, life = Random.Range(0.9f, 1.6f), size = Random.Range(7f, 12f), color = i % 3 == 0 ? c : a });
        }
        // Gold thrown up from under the number
        if (n > 1) return;
        for (int i = 0; i < 26; i++)
        {
            Bit b = Gold();
            b.at = new Vector2(Random.Range(-260f, 260f), -40f);
            b.speed = new Vector2(Random.Range(-620f, 620f), Random.Range(500f, 1150f));
            bits.Add(b);
        }
    }

    void Drop(Vector2 half)
    {
        Bit b = Gold();
        b.at = new Vector2(Random.Range(-half.x, half.x), half.y + 40f);
        b.speed = new Vector2(Random.Range(-40f, 40f), Random.Range(-420f, -200f));
        bits.Add(b);
    }

    static Bit Gold()
    {
        bool coin = Random.value < 0.6f;
        byte dark = (byte)Random.Range(190, 255);
        return new Bit { coin = coin, life = 6f, size = coin ? Random.Range(13f, 23f) : Random.Range(7f, 12f), turn = Random.Range(0f, 6.3f), spin = Random.Range(3f, 9f), color = new Color32(dark, (byte)(dark * 0.78f), (byte)(dark * 0.24f), 255) };
    }

    // ---- What is drawn ----

    public void Draw(JackpotPicture picture, VertexHelper vh)
    {
        float end = 1f - Mathf.Clamp01((time - Leaves) / 0.8f);
        if (picture == behind)
        {
            Vector2 half = root.rect.size / 2f;
            Quad(vh, new Vector2(-half.x, -half.y), new Vector2(-half.x, half.y), half, new Vector2(half.x, -half.y), new Color32(8, 14, 11, (byte)(175f * end * Mathf.Clamp01(time / 0.25f))));
            // Rays of light turning behind the number
            float shine = end * Mathf.Clamp01((time - Counted + 0.15f) / 0.3f);
            if (shine <= 0f) return;
            Vector2 middle = new Vector2(0f, 110f);
            const int Rays = 16;
            for (int i = 0; i < Rays; i++)
            {
                float a = i * Mathf.PI * 2f / Rays + time * 0.28f, w = i % 2 == 0 ? 0.085f : 0.05f, far = i % 2 == 0 ? 1000f : 760f;
                int at = vh.currentVertCount;
                vh.AddVert(middle, new Color32(255, 205, 80, (byte)(120f * shine)), Vector2.zero);
                vh.AddVert(middle + new Vector2(Mathf.Cos(a - w), Mathf.Sin(a - w)) * far, new Color32(255, 190, 60, 0), Vector2.zero);
                vh.AddVert(middle + new Vector2(Mathf.Cos(a + w), Mathf.Sin(a + w)) * far, new Color32(255, 190, 60, 0), Vector2.zero);
                vh.AddTriangle(at, at + 1, at + 2);
            }
            return;
        }
        // The flash as the number is there
        float flash = Mathf.Clamp01(1f - Mathf.Abs(time - Counted) / 0.22f);
        if (flash > 0f && time >= Counted)
        {
            Vector2 half = root.rect.size / 2f;
            Quad(vh, new Vector2(-half.x, -half.y), new Vector2(-half.x, half.y), half, new Vector2(half.x, -half.y), new Color32(255, 240, 190, (byte)(150f * flash)));
        }
        foreach (Bit b in bits)
        {
            if (vh.currentVertCount > 60000) break;
            if (b.spark)
            {
                float left = 1f - b.age / b.life;
                Color32 c = b.color, tail = b.color;
                c.a = (byte)(255f * Mathf.Clamp01(left * 1.6f));
                tail.a = 0;
                Vector2 back = b.speed * -0.075f, side = new Vector2(-back.y, back.x).normalized * (b.size * (0.4f + 0.6f * left) * 0.5f);
                int at = vh.currentVertCount;
                vh.AddVert(b.at - side, c, Vector2.zero);
                vh.AddVert(b.at + side, c, Vector2.zero);
                vh.AddVert(b.at + back, tail, Vector2.zero);
                vh.AddVert(b.at - back * 0.12f, c, Vector2.zero);
                vh.AddTriangle(at, at + 1, at + 2);
                vh.AddTriangle(at, at + 3, at + 1);
            }
            else if (b.coin) Coin(vh, b);
            else
            {
                // A piece of gold paper, turning
                float flat = Mathf.Cos(b.turn), a = b.turn * 0.37f;
                Vector2 x = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * b.size, y = new Vector2(-Mathf.Sin(a), Mathf.Cos(a)) * (b.size * 1.5f * flat);
                Quad(vh, b.at - x - y, b.at - x + y, b.at + x + y, b.at + x - y, Lit(b.color, 0.72f + 0.45f * Mathf.Abs(flat)));
            }
        }
    }

    // A coin turning about its upright axis: a dark rim, a lighter face and a glint when it faces the eye
    static void Coin(VertexHelper vh, Bit b)
    {
        float flat = Mathf.Cos(b.turn), wide = Mathf.Max(0.12f, Mathf.Abs(flat));
        Oval(vh, b.at, b.size * wide, b.size, Lit(b.color, 0.62f));
        Oval(vh, b.at, b.size * wide * 0.8f, b.size * 0.8f, Lit(b.color, 0.85f + 0.35f * wide));
        if (wide > 0.93f) Oval(vh, b.at + new Vector2(-0.25f, 0.3f) * b.size, b.size * 0.22f, b.size * 0.22f, new Color32(255, 252, 226, 255));
    }

    static Color32 Lit(Color32 c, float k) => new Color32((byte)Mathf.Min(255f, c.r * k), (byte)Mathf.Min(255f, c.g * k), (byte)Mathf.Min(255f, c.b * k), c.a);

    static void Oval(VertexHelper vh, Vector2 at, float rx, float ry, Color32 color)
    {
        const int Steps = 14;
        int first = vh.currentVertCount;
        vh.AddVert(at, color, Vector2.zero);
        for (int i = 0; i < Steps; i++)
        {
            float a = i * Mathf.PI * 2f / Steps;
            vh.AddVert(at + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry), color, Vector2.zero);
        }
        for (int i = 0; i < Steps; i++) vh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % Steps);
    }

    static void Quad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
    {
        int at = vh.currentVertCount;
        vh.AddVert(a, color, Vector2.zero);
        vh.AddVert(b, color, Vector2.zero);
        vh.AddVert(c, color, Vector2.zero);
        vh.AddVert(d, color, Vector2.zero);
        vh.AddTriangle(at, at + 1, at + 2);
        vh.AddTriangle(at, at + 2, at + 3);
    }

    // ---- The fanfare: made here (no sound file), in the background as the game mode starts ----

    const int Rate = 32000;
    const float ClipLength = 6f;
    static Task<float[]> making;
    static AudioClip fanfare;

    public static void Prepare()
    {
        if (fanfare == null && making == null) making = Task.Run(Compose);
    }

    static AudioClip Fanfare()
    {
        if (fanfare != null) return fanfare;
        if (making == null || !making.IsCompleted) return null;
        if (making.IsFaulted) return null;
        float[] samples = making.Result;
        fanfare = AudioClip.Create("Jackpot", samples.Length, 1, Rate, false);
        fanfare.SetData(samples, 0);
        making = null;
        return fanfare;
    }

    static float[] Compose()
    {
        var s = new float[(int)(Rate * ClipLength)];
        var random = new System.Random(5);
        void Note(float at, float hz, float level, float fall, float bright)
        {
            int from = (int)(at * Rate), n = Mathf.Min(s.Length - from, (int)(Rate * fall * 5f));
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, w = 6.2831853f * hz * t, on = Mathf.Min(1f, t / 0.006f);
                s[from + i] += level * on * Mathf.Exp(-t / fall) * (Mathf.Sin(w) + bright * Mathf.Exp(-t / (fall * 0.4f)) * (0.6f * Mathf.Sin(2f * w) + 0.35f * Mathf.Sin(3f * w) + 0.2f * Mathf.Sin(5.02f * w)));
            }
        }
        void Bang(float at, float level)
        {
            int from = (int)(at * Rate), n = Mathf.Min(s.Length - from, (int)(Rate * 1.3f));
            float low = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, noise = (float)random.NextDouble() * 2f - 1f;
                low += (noise - low) * (0.02f + 0.25f * Mathf.Exp(-t * 14f));
                // The boom, then the crackle
                float crackle = random.NextDouble() < 0.0035 ? noise * 0.55f * Mathf.Clamp01((t - 0.12f) * 8f) * Mathf.Exp(-t * 2.4f) : 0f;
                s[from + i] += level * (low * 2.4f * Mathf.Exp(-t * 5f) + 0.5f * Mathf.Sin(6.2831853f * (70f - 25f * t) * t) * Mathf.Exp(-t * 9f) + crackle);
            }
        }
        // The count: a run up the scale; then a wide chord, a second one, and coins falling
        float[] run = { 523.25f, 587.33f, 659.26f, 783.99f, 880f, 1046.5f, 1174.66f, 1318.51f, 1567.98f };
        for (int i = 0; i < run.Length; i++) Note(i * 0.095f, run[i], 0.13f, 0.09f, 0.8f);
        foreach (float hz in new[] { 261.63f, 523.25f, 659.26f, 783.99f, 1046.5f }) Note(Counted, hz, 0.15f, 0.55f, 1f);
        foreach (float hz in new[] { 349.23f, 698.46f, 880f, 1046.5f }) Note(Counted + 0.38f, hz, 0.12f, 0.35f, 1f);
        foreach (float hz in new[] { 392f, 783.99f, 987.77f, 1174.66f }) Note(Counted + 0.66f, hz, 0.12f, 0.35f, 1f);
        foreach (float hz in new[] { 261.63f, 523.25f, 783.99f, 1046.5f, 1318.51f }) Note(Counted + 0.98f, hz, 0.15f, 1.1f, 0.9f);
        for (int i = 0; i < 70; i++)
        {
            float at = Counted + 0.3f + 3.9f * (float)random.NextDouble();
            Note(at, 2300f + 2100f * (float)random.NextDouble(), 0.022f, 0.07f, 1f);
        }
        foreach (float at in BurstAt) Bang(at, 0.3f);
        for (int i = 0; i < s.Length; i++)
        {
            float x = s[i], end = Mathf.Clamp01((s.Length - i) / (Rate * 0.5f));
            s[i] = x / (1f + Mathf.Abs(x)) * end;
        }
        return s;
    }
}

// Draws what JackpotShow says
[RequireComponent(typeof(CanvasRenderer))]
public class JackpotPicture : MaskableGraphic
{
    public JackpotShow show;

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (show != null) show.Draw(this, vh);
    }
}
