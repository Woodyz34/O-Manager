using UnityEngine;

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
        MouseKey = "RunYourself.Mouse", HandKey = "RunYourself.RightHand",
        DriftKey = "RunYourself.Drift";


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
    // 2026-12-31, Anders: a slower speed for beginners ("1 gånger eller 1,5"), chosen before the start: alone by oneself,
    // online by the host for everybody (ExtraModes.Beginner, in the run modes' bits). "Where did you start?" and the
    // contests always run at Normal. The race time shown is the same real-life time at both speeds: a beginner only
    // gets more time to read the map and look round.
    public const float NormalSpeed = 4f, BeginnerSpeed = 1.5f;
    public static float GameSpeed => ExtraModes.Beginner(ExtraModes.Active) ? BeginnerSpeed : NormalSpeed;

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

    // The runner turns a little by itself off the paths (RunDrift). Only asked when one runs alone
    public static bool Drift
    {
        get => PlayerPrefs.GetInt(LocalPrefs.Key(DriftKey), 1) != 0;
        set => PlayerPrefs.SetInt(LocalPrefs.Key(DriftKey), value ? 1 : 0);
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

    public enum Sound { All = 0, Steps = 1, Breathing = 2, Voice = 3, Beeps = 4, Nature = 5, Water = 6, Menus = 7 }
    static readonly float[] cachedVolume = { -1f, -1f, -1f, -1f, -1f, -1f, -1f, -1f };

    public static float Volume(Sound kind)
    {
        int i = (int)kind;
        // (the water was in with the birds until 2026-12-28: it starts where they were set)
        if (cachedVolume[i] < 0f) cachedVolume[i] = Mathf.Clamp01(PlayerPrefs.GetFloat(LocalPrefs.Key("RunYourself.Volume." + kind), kind == Sound.Water ? Volume(Sound.Nature) : 0.5f));
        return cachedVolume[i];
    }

    public static void SetVolume(Sound kind, float value)
    {
        cachedVolume[(int)kind] = Mathf.Clamp01(value);
        PlayerPrefs.SetFloat(LocalPrefs.Key("RunYourself.Volume." + kind), cachedVolume[(int)kind]);
    }

    // What a sound of this kind is multiplied by: 0.6 of the first version's level at 50 % (it was too loud), up to
    // 1.2 times it at 100 %. The game's volume (Esc > Settings) turns every sound up or down on top.
    // (2026-11-20, Anders: no "all sounds" of its own for 3D; one sound section in the Esc menu for everything.)
    public static float Gain(Sound kind) => 0.6f * (2f * Volume(kind));

    // The same for sounds outside the 3D run (the menus, the countdown on the map): as made at 50 %
    public static float Share(Sound kind) => 2f * Volume(kind);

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
}
