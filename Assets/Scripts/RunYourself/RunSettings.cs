using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The player's own settings for the run-yourself game mode, kept between games on this computer: how good the 3D
// world looks (and so how quick it is on a weak computer), whether
// the runner is a woman or a man (the breathing and the sounds), and how quick the mouse turns the head.
public static class RunSettings
{
    // Ultra (2026-11-25, Anders): for strong computers, as real as it gets: the densest undergrowth and litter, the most
    // detailed trees, the longest view and the sharpest shadows
    public enum Quality { Low = 0, Medium = 1, High = 2, Ultra = 3 }

    const string QualityKey = "RunYourself.Quality", WomanKey = "RunYourself.Woman",
        ViewKey = "RunYourself.View", SmoothKey = "RunYourself.Smooth",
        MouseKey = "RunYourself.Mouse", HandKey = "RunYourself.RightHand";


    public static Quality Level
    {
        get => (Quality)Mathf.Clamp(PlayerPrefs.GetInt(LocalPrefs.Key(QualityKey), (int)DefaultQuality()), 0, 3);
        set => PlayerPrefs.SetInt(LocalPrefs.Key(QualityKey), (int)value);
    }

    // How far the world is drawn, metres: a choice of its own since 2026-12-23 (Anders: two sliders, so that plain graphics
    // can go with a long view and the other way round). Until it is chosen it follows the graphics level. Up to 1000 m on
    // every level, and Ultra with a short view too (2026-12-28, Anders).
    public const float ViewMin = 90f, ViewMax = 1000f, ViewStep = 10f;

    public static float ViewDistance
    {
        get
        {
            float chosen = PlayerPrefs.GetFloat(LocalPrefs.Key(ViewKey), 0f);
            return chosen > 0f ? Mathf.Clamp(chosen, ViewMin, ViewMax) : For(Level).view;
        }
        set => PlayerPrefs.SetFloat(LocalPrefs.Key(ViewKey), Mathf.Clamp(value, ViewMin, ViewMax));
    }

    // Fewer dots in the 3D picture when the graphics card can't keep up (RunSmooth); on until it is turned off
    public static bool KeepSmooth
    {
        get => PlayerPrefs.GetInt(LocalPrefs.Key(SmoothKey), 1) != 0;
        set => PlayerPrefs.SetInt(LocalPrefs.Key(SmoothKey), value ? 1 : 0);
    }

    // How many times quicker than real life the runner moves and the race clock runs. The race time shown is still
    // the real-life time. 2026-11-19, after the first test: 3 times was too slow; 3, 4 and 5 to choose from, with 4 to
    // start with. 2026-11-29, Anders: always 4 x, no choice any more (4 x was good).
    public const float GameSpeed = 4f;

    public static bool Woman
    {
        get => PlayerPrefs.GetInt(LocalPrefs.Key(WomanKey), 0) == 1;
        set => PlayerPrefs.SetInt(LocalPrefs.Key(WomanKey), value ? 1 : 0);
    }

    // Which hand holds the map (and the thumb compass). Most hold it in the left hand.
    public static bool RightHand
    {
        get => PlayerPrefs.GetInt(LocalPrefs.Key(HandKey), 0) == 1;
        set => PlayerPrefs.SetInt(LocalPrefs.Key(HandKey), value ? 1 : 0);
    }

    // Degrees the head turns per unit of mouse movement
    public static float MouseSpeed
    {
        get => Mathf.Clamp(PlayerPrefs.GetFloat(LocalPrefs.Key(MouseKey), 2f), 0.3f, 6f);
        set => PlayerPrefs.SetFloat(LocalPrefs.Key(MouseKey), value);
    }

    // A guess for a computer that has never chosen: a weak graphics card gets Low
    static Quality DefaultQuality()
    {
        int memory = SystemInfo.graphicsMemorySize;
        if (memory > 0 && memory < 1500) return Quality.Low;
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.OpenGLCore && memory < 3000) return Quality.Low;
        return Quality.Medium;
    }

    // How much higher the hills are than on the map. 2026-11-19, Anders: twice was far too high, back to the real
    // heights; small knolls are made clear from the contours instead (RunContours).
    public const float Hills = 1f;

    // ---- Sound levels (2026-11-19, Anders: good sounds but a bit loud; one slider per kind and one for all, 50 % to
    // start with so they can go both up and down) ----

    public enum Sound { All = 0, Steps = 1, Breathing = 2, Voice = 3, Beeps = 4, Nature = 5 }
    static readonly float[] cachedVolume = { -1f, -1f, -1f, -1f, -1f, -1f };

    public static float Volume(Sound kind)
    {
        int i = (int)kind;
        if (cachedVolume[i] < 0f) cachedVolume[i] = Mathf.Clamp01(PlayerPrefs.GetFloat(LocalPrefs.Key("RunYourself.Volume." + kind), 0.5f));
        return cachedVolume[i];
    }

    public static void SetVolume(Sound kind, float value)
    {
        cachedVolume[(int)kind] = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(LocalPrefs.Key("RunYourself.Volume." + kind), cachedVolume[(int)kind]);
    }

    // What a sound of this kind is multiplied by: 0.6 of the first version's level at 50 % (it was too loud), up to
    // 1.2 times it at 100 %. The game's volume (Esc > Settings > Your settings) turns every sound up or down on top.
    // (2026-11-20, Anders: no "all sounds" of its own for 3D; one sound section in the Esc menu for everything.)
    public static float Gain(Sound kind) => 0.6f * (2f * Volume(kind));

    // The sliders for the 3D sounds, for the Esc menu's "Your settings": a name, the share, and the slider on one line
    public static void SoundRows(Transform parent)
    {
        foreach (Sound kind in new[] { Sound.Steps, Sound.Nature, Sound.Voice, Sound.Beeps })
        {
            Sound k = kind;
            RectTransform row = CourseUI.Rect(kind + " row", parent);
            CourseUI.Row(row.gameObject, 12, new RectOffset(4, 4, 0, 0)).childAlignment = TextAnchor.MiddleLeft;
            CourseUI.Size(row, 40);
            TextMeshProUGUI label = CourseUI.Text("Label", row, ShortNames[(int)kind], 22, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
            CourseUI.Size(label, -1, 150);
            TextMeshProUGUI value = CourseUI.Text("Value", row, "", 22, CourseUI.Accent, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            CourseUI.Size(value, -1, 70);
            System.Action show = () => value.text = Mathf.RoundToInt(Volume(k) * 100f) + "%";
            show();
            Slider slider = CourseUI.SliderControl(kind + " volume", row, 0f, 1f, Volume(kind), false, v => { SetVolume(k, v); show(); });
            CourseUI.Size(slider, -1, -1, 1);
            HoverTip.Add(row, SoundTips[(int)kind]);
            value.transform.SetAsLastSibling();
        }
    }

    static readonly string[] ShortNames = { "All", "Footsteps", "Breathing", "Voice", "Beeps", "Nature" };
    static readonly string[] SoundTips =
    {
        "", "Your footsteps in \"Run it yourself\" (3D).", "", "Your groans and landings when you fall or jump in \"Run it yourself\" (3D).",
        "The beeps at the start, at the controls and at the finish in \"Run it yourself\" (3D).",
        "Birds, owls and streams around you in \"Run it yourself\" (3D)."
    };

    // The mouse speed for turning the head in "Run it yourself", for the Esc menu's "Your settings"
    public static void MouseRow(Transform parent)
    {
        RectTransform row = CourseUI.Rect("Mouse row", parent);
        CourseUI.Row(row.gameObject, 12, new RectOffset(4, 4, 0, 0)).childAlignment = TextAnchor.MiddleLeft;
        CourseUI.Size(row, 40);
        TextMeshProUGUI label = CourseUI.Text("Label", row, "Mouse look", 22, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.MidlineLeft);
        CourseUI.Size(label, -1, 150);
        Slider slider = CourseUI.SliderControl("Mouse", row, 0.3f, 6f, MouseSpeed, false, v => MouseSpeed = v);
        CourseUI.Size(slider, -1, -1, 1);
        RectTransform pad = CourseUI.Rect("Pad", row);
        CourseUI.Size(pad, -1, 70);
        HoverTip.Add(row, "How quickly the mouse turns your head when you look round in \"Run it yourself\" (3D).");
    }

    public static string QualityName(Quality q) => q == Quality.Low ? "Low" : q == Quality.High ? "High" : q == Quality.Ultra ? "Ultra" : "Medium";

    // ---- What each level means ----

    public struct Look
    {
        public float view;            // metres: the world is built and drawn this far out; the fog hides the edge (the level's own; Current has the player's)
        public float near;            // metres: closer than this, the full trees and ground are drawn
        public float detail;          // metres: closer than this, undergrowth and thickets are drawn
        public float undergrowth;     // share of the undergrowth a TV control has (1 = as much)
        public int shadows;           // 0 = none, 1 = hard, 2 = soft, 3 = soft, furthest out
        public float shadowDistance;
        public int msaa;
        public float reliefFar;       // metres: bark and stone relief this far out (0 = none)
        public AnisotropicFiltering aniso;   // sharp textures on slanted ground and trunks
        public int anisoMost;         // how many looks a slanted texture gets at most (forced on every texture with ForceEnable)
        // 2026-12-28, Anders: larger steps between the levels, Low and Medium as light as before, and Ultra for computers with a
        // really good graphics card
        public float standingReach;   // metres: how far the shadows of what stands still are seen (RunShade); past it the far map on Ultra
        public int sky;               // 0 = one plain colour, 1 = sun and clouds that stand still, 2 = they drift, 3 = and finer (RunSky)
        public bool fine;             // sunbeams, true reflections, soft edges to shadows, far shadows, glow (RunFine, RunShade)
        public float farShadows;      // metres: how far Ultra's furthest shadows are seen (0 = none past standingReach)
        public float fullTrees, plainerTrees, plainestTrees;     // metres: how far the finest, the plainer and the next plainest trees go (High, Ultra)
    }

    // Ultra's furthest shadows (2026-12-28, Anders: a share of the view, not always 240 m, at least about 100 m)
    const float FarShadowShare = 0.53f, FarShadowLeast = 100f;

    // The graphics level with the player's own view distance
    public static Look Current
    {
        get
        {
            Look look = For(Level);
            look.view = ViewDistance;
            // (a short view: nothing is drawn fine past it)
            look.near = Mathf.Min(look.near, look.view * 0.7f);
            // No shadow is worked out further off than the player sees; Ultra's furthest go with the view
            look.standingReach = Mathf.Min(look.standingReach, look.view);
            look.shadowDistance = Mathf.Min(look.shadowDistance, look.view);
            look.farShadows = look.fine ? Mathf.Min(Mathf.Max(look.view * FarShadowShare, FarShadowLeast), look.view) : 0f;
            return look;
        }
    }

    public static Look For(Quality q)
    {
        switch (q)
        {
            // The undergrowth is flat cards with pictures since 2026-11-25, about a tenth of the triangles of the old
            // lumpy tufts, so every level has more of it than before
            // Low (2026-11-26, Anders: Low must never lag, however plain it looks, but keep some undergrowth: rather a
            // shorter view): a short view in thick fog, the simplest trees within 30 m and the far shapes beyond, some
            // undergrowth round the runner
            case Quality.Low:
                return new Look { view = 90f, near = 30f, detail = 24f, undergrowth = 0.18f, shadows = 0, shadowDistance = 0f, msaa = 1, reliefFar = 0f, aniso = AnisotropicFiltering.Disable, anisoMost = 1 };
            // High (2026-12-28): what Ultra was until now, with the new sky. Ultra: everything there is
            case Quality.High:
                return new Look { view = 360f, near = 130f, detail = 50f, undergrowth = 0.76f, shadows = 2, shadowDistance = 80f, msaa = 4, reliefFar = 50f, aniso = AnisotropicFiltering.ForceEnable, anisoMost = 4,
                    standingReach = 80f, sky = 2, fullTrees = 24f, plainerTrees = 100f, plainestTrees = 180f };
            case Quality.Ultra:
                return new Look { view = 450f, near = 170f, detail = 70f, undergrowth = 1f, shadows = 3, shadowDistance = 80f, msaa = 4, reliefFar = 80f, aniso = AnisotropicFiltering.ForceEnable, anisoMost = 16,
                    standingReach = 46f, sky = 3, fine = true, fullTrees = 34f, plainerTrees = 140f, plainestTrees = 240f };
            default:
                return new Look { view = 230f, near = 60f, detail = 36f, undergrowth = 0.3f, shadows = 1, shadowDistance = 32f, msaa = 2, reliefFar = 15f, aniso = AnisotropicFiltering.Enable, anisoMost = 4,
                    standingReach = 32f, sky = 1 };
        }
    }

    // ---- The settings window (Esc > Settings > 3D settings) ----

    static GameObject open;

    public static bool IsOpen => open != null;

    public static void Open(System.Action changed = null)
    {
        if (open != null) Object.Destroy(open);
        open = new GameObject("Run settings", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = open.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 210;
        ScreenSettings.Fit(open.GetComponent<CanvasScaler>());

        Image dim = CourseUI.Panel("Dim", open.transform, new Color(0f, 0f, 0f, 0.45f), false);
        CourseUI.Stretch(dim.rectTransform);
        Image card = CourseUI.CardPanel("Card", open.transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(820, 882));
        OutsideClick.Add(dim.transform, card.rectTransform, () => Object.Destroy(open));
        card.gameObject.AddComponent<ClickCatcher>();
        CourseUI.Column(card.gameObject, 12, new RectOffset(36, 36, 30, 30));
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, "3D settings", 40, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(title, 52);
        TextMeshProUGUI hint = CourseUI.Text("Hint", card.transform, RunSession.Active != null
            ? "Graphics change at once, the rest from your next race. Saved on this computer."
            : "For \"Run it yourself\". Saved on this computer.", 21, CourseUI.InkMuted);
        CourseUI.Size(hint, 30);

        Transform left = card.transform;
        System.Action showView = null;
        SliderRow(left, "Graphics", 0f, 3f, (int)Level, v => QualityName((Quality)Mathf.RoundToInt(v)), v => { Level = (Quality)Mathf.RoundToInt(v); showView?.Invoke(); changed?.Invoke(); },
            "Low: no shadows, plainer plants, flat bark. For weak computers. Medium: hard shadows, a sky with clouds, relief on bark and stones close by. "
            + "High: for good laptops: soft shadows further out, dense undergrowth, drifting clouds, sharp bark. "
            + "Ultra: for computers with a strong graphics card: sunbeams through the trees, true reflections in water, shadows far off that soften as in real life. "
            + "The green areas hide just as much on every level.");
        showView = SliderRow(left, "View distance", ViewMin / ViewStep, ViewMax / ViewStep, ViewDistance / ViewStep, v => Mathf.RoundToInt(v * ViewStep) + " m", v => { ViewDistance = v * ViewStep; changed?.Invoke(); },
            "How far you see before the haze, on every graphics level. A longer view takes more of the computer: shorten it first if the game lags. Over 600 m is for strong computers. On Ultra the shadows reach about half as far as you see.",
            () => ViewDistance / ViewStep);
        Chips(left, "When the computer can't keep up", new[] { "Keep it smooth", "Always sharpest" }, KeepSmooth ? 0 : 1, i => { KeepSmooth = i == 0; changed?.Invoke(); },
            "Keep it smooth: the 3D picture gets a little softer while the graphics card is behind, and sharp again when it has time. The map and the text always stay sharp.");
        Chips(left, "Your runner", new[] { "Man", "Woman" }, Woman ? 1 : 0, i => { Woman = i == 1; changed?.Invoke(); },
            "How the others see you in a mass start, and your groans when you fall.");
        Chips(left, "Map hand", new[] { "Left hand", "Right hand" }, RightHand ? 1 : 0, i => { RightHand = i == 1; changed?.Invoke(); },
            "The hand that holds the map and the thumb compass.");
        TextMeshProUGUI more = CourseUI.Text("More", card.transform, "Sounds and mouse speed: Esc > Settings > Your settings.", 19, CourseUI.InkMuted);
        CourseUI.Size(more, 30);

        Button done = CourseUI.Button("Done", card.transform, "Done", CourseUI.ButtonKind.Primary, () => Object.Destroy(open), 24);
        CourseUI.Size(done, 58);
        TextMeshProUGUI credit = CourseUI.Text("Credit", card.transform, RunSounds.Credit, 15, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.Center);
        CourseUI.Size(credit, 58);   // three lines
    }

    // A caption with the value beside it and a slider in whole steps under. Returns what sets the slider to now() again without
    // it counting as the player's choice.
    static System.Action SliderRow(Transform parent, string label, float min, float max, float value, System.Func<float, string> say, System.Action<float> pick, string tip, System.Func<float> now = null)
    {
        RectTransform head = CourseUI.Rect(label + " head", parent);
        CourseUI.Row(head.gameObject, 12, new RectOffset(0, 0, 0, 0)).childAlignment = TextAnchor.MiddleLeft;
        CourseUI.Size(head, 32);
        TextMeshProUGUI caption = CourseUI.Text(label, head, label, 24, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Size(caption, -1, -1, 1);
        TextMeshProUGUI shown = CourseUI.Text("Value", head, say(value), 24, CourseUI.Accent, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        CourseUI.Size(shown, -1, 160);
        RectTransform row = CourseUI.Rect(label + " row", parent);
        CourseUI.Row(row.gameObject, 12, new RectOffset(4, 4, 0, 0)).childAlignment = TextAnchor.MiddleLeft;
        CourseUI.Size(row, 44);
        Slider slider = CourseUI.SliderControl(label, row, min, max, value, true, v => { shown.text = say(v); pick(v); });
        CourseUI.Size(slider, -1, -1, 1);
        HoverTip.Add(head, tip);
        HoverTip.Add(row, tip);
        return () => { if (now == null) return; slider.SetValueWithoutNotify(now()); shown.text = say(now()); };
    }

    static void Chips(Transform parent, string label, string[] names, int chosen, System.Action<int> pick, string tip)
    {
        TextMeshProUGUI caption = CourseUI.Text(label, parent, label, 24, CourseUI.Ink, FontStyles.Bold);
        CourseUI.Size(caption, 32);
        RectTransform row = CourseUI.Rect(label + " row", parent);
        HorizontalLayoutGroup layout = CourseUI.Row(row.gameObject, 12, new RectOffset(0, 0, 0, 0));
        layout.childForceExpandWidth = true;
        CourseUI.Size(row, 56);
        var buttons = new Button[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            buttons[i] = CourseUI.Button(names[i], row, names[i], i == chosen ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light, () =>
            {
                for (int k = 0; k < buttons.Length; k++) CourseUI.SetButtonColor(buttons[k], k == index ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
                pick(index);
            }, 22);
        }
        HoverTip.Add(row, tip);
    }
}
