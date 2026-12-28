using System;
using UnityEngine;

// Keeps a 3D race running smoothly on a computer whose graphics card can't keep up (2026-12-23: Anders' own laptop has
// the graphics built into the processor, and its log had the graphics card at 35-60 ms a frame in the forest on Ultra
// while the processor was done in 5-10). Every second or two it looks at how long the frames took. Too long, and not
// because of the processor: first the sun's shadow map goes down to a quarter of its dots, then the 3D picture itself is
// drawn with fewer dots and stretched over the screen. With time to spare it goes back up. The map in the hand, the clock
// and all text are drawn on top at the screen's own sharpness. At full sharpness everything is drawn straight to the
// screen as before, nothing extra.
[DefaultExecutionOrder(500)]
public class RunSmooth : MonoBehaviour
{
    // The share of the screen's dots across and up, step by step. Step 1 is full sharpness with the smaller shadow map, or a
    // little less sharp when the shadow map costs nothing for each picture anyway (RunShade)
    static readonly float[] Scales = { 1f, 1f, 0.85f, 0.72f, 0.6f }, StandingScales = { 1f, 0.92f, 0.84f, 0.72f, 0.6f };
    float[] Steps => world.StandingShade ? StandingScales : Scales;
    const float Slow = 19.5f;       // ms a frame: slower than this is behind (the game aims at 60 a second)
    const float Look = 1.5f;        // seconds of frames for each judgement

    Camera eyes;            // the runner's
    Camera screen;          // draws the finished picture on the screen, before the hand and its map
    RunWorld world;
    RenderTexture picture;
    // Ultra's own work on the finished picture (2026-12-28); null on the other levels: the picture is then only there when it
    // is smaller than the screen
    RunFine fine;
    bool noFine;            // (this computer can't)
    int step;
    // How long all has to be well before a sharper step is tried; twice as long each time that turned out too much
    float patience = 8f, calm, sinceUp = 1000f;
    int slowLooks;

    float time, main, graphics;
    int frames, mainFrames, graphicsFrames;
    readonly FrameTiming[] timing = new FrameTiming[1];

    // For the log: how sharp the picture is now
    public static string State { get; private set; } = "100 %";

    public static RunSmooth Create(Camera eyes, RunWorld world)
    {
        RunSmooth s = eyes.gameObject.AddComponent<RunSmooth>();
        s.eyes = eyes;
        s.world = world;
        State = "100 %";
        return s;
    }

    void LateUpdate()
    {
        if (eyes == null || world == null) return;
        // Split views (live GPS beside the 3D view) are drawn straight to their part of the screen
        bool whole = eyes.rect.width > 0.999f && eyes.rect.height > 0.999f;
        if (!RunSettings.KeepSmooth) step = 0;
        else if (whole && eyes.enabled) Judge();
        bool wanted = whole && eyes.enabled && world.WantsFine && !noFine;
        if (wanted != (fine != null))
        {
            Drop();
            fine?.Destroy();
            fine = wanted ? RunFine.Create() : null;
            if (wanted && fine == null)
            {
                noFine = true;
                Debug.Log("RunSmooth: Ultra without sunbeams and reflections on this computer");
            }
        }
        world.FineWater = fine != null;
        Apply(whole && eyes.enabled ? Steps[step] : 1f);
        world.PlainShadows = step >= 1 && !world.StandingShade;
    }

    void Judge()
    {
        float dt = Time.unscaledDeltaTime;
        // Loading, a hitch or a window left alone say nothing about the graphics card
        if (world.Loading || dt > 0.25f || !Application.isFocused)
        {
            Forget();
            return;
        }
        time += dt;
        frames++;
        // (RunPerf has asked for the timings this frame)
        if (FrameTimingManager.GetLatestTimings(1, timing) > 0)
        {
            if (timing[0].cpuMainThreadFrameTime > 0.0) { main += (float)timing[0].cpuMainThreadFrameTime; mainFrames++; }
            if (timing[0].gpuFrameTime > 3.0) { graphics += (float)timing[0].gpuFrameTime; graphicsFrames++; }
        }
        if (time < Look) return;
        float frame = time / frames * 1000f, cpu = mainFrames > 0 ? main / mainFrames : 0f, gpu = graphicsFrames > 0 ? graphics / graphicsFrames : 0f;
        sinceUp += time;
        bool behind = frame > Slow && cpu < frame * 0.7f;
        if (behind)
        {
            calm = 0f;
            // Two looks in a row, so one busy moment does not count; far behind: at once, and two steps
            if (++slowLooks >= 2 || frame > 30f)
            {
                if (sinceUp < 12f) patience = Mathf.Min(patience * 2f, 120f);
                step = Mathf.Min(step + (frame > 30f ? 2 : 1), Scales.Length - 1);
                sinceUp = 1000f;
                slowLooks = 0;
            }
        }
        else
        {
            slowLooks = 0;
            calm = frame <= Slow ? calm + time : 0f;
            if (step > 0 && calm >= patience)
            {
                // Only if the graphics card should manage the larger picture too, where it tells its time
                float more = Steps[step - 1] / Steps[step];
                if (gpu <= 0f || gpu * more * more < 15f)
                {
                    step--;
                    sinceUp = 0f;
                }
                calm = 0f;
            }
        }
        Forget();
    }

    void Forget()
    {
        time = main = graphics = 0f;
        frames = mainFrames = graphicsFrames = 0;
    }

    void Apply(float scale)
    {
        if (scale > 0.999f && fine == null)
        {
            if (picture != null) Drop();
            State = world.PlainShadows ? "100 %, smaller shadow map" : "100 %";
            if (screen != null) screen.enabled = false;
            return;
        }
        int wide = Mathf.Max(320, Mathf.RoundToInt(Screen.width * scale)), high = Mathf.Max(180, Mathf.RoundToInt(Screen.height * scale));
        if (picture == null || picture.width != wide || picture.height != high)
        {
            Drop();
            if (fine != null)
            {
                picture = fine.Picture(wide, high, world.Msaa);
                fine.Start(eyes, picture);
            }
            else
            {
                picture = new RenderTexture(wide, high, 24, RenderTextureFormat.Default)
                {
                    name = "Run picture", antiAliasing = eyes.allowMSAA ? Mathf.Max(1, QualitySettings.antiAliasing) : 1,
                    filterMode = FilterMode.Bilinear, useMipMap = false
                };
                picture.Create();
            }
            eyes.targetTexture = picture;
            State = Mathf.RoundToInt(scale * 100f) + " %";
        }
        if (screen == null)
        {
            screen = new GameObject("Run screen camera").AddComponent<Camera>();
            screen.transform.SetParent(transform.parent, false);
            screen.cullingMask = 0;
            screen.clearFlags = CameraClearFlags.SolidColor;
            screen.backgroundColor = RunWorld.SkyColor;
            screen.allowHDR = false;
            screen.allowMSAA = false;
            screen.useOcclusionCulling = false;
            screen.gameObject.AddComponent<RunScreen>();
        }
        screen.depth = eyes.depth + 0.5f;      // after the runner's eyes, before the hand's camera (RunMap)
        RunScreen show = screen.GetComponent<RunScreen>();
        show.picture = picture;
        show.fine = fine;
        screen.enabled = true;
    }

    void OnPreRender()
    {
        if (fine != null && picture != null) fine.DrawingBegins();
    }

    void OnPostRender()
    {
        fine?.DrawingEnds();
    }

    void Drop()
    {
        if (eyes != null) eyes.targetTexture = null;
        fine?.Stop();
        if (picture == null) return;
        picture.Release();
        Destroy(picture);
        picture = null;
    }

    void OnDisable()
    {
        Drop();
        fine?.Destroy();
        fine = null;
        if (world != null) world.FineWater = false;
        if (screen != null) screen.enabled = false;
    }

    void OnDestroy()
    {
        Drop();
        if (screen != null) Destroy(screen.gameObject);
    }
}

// On the camera that shows RunSmooth's picture: stretches it over the whole screen
public class RunScreen : MonoBehaviour
{
    [NonSerialized] public RenderTexture picture;
    [NonSerialized] public RunFine fine;

    void OnRenderImage(RenderTexture source, RenderTexture target)
    {
        if (fine != null && picture != null) fine.Finish(picture, target, ExtraModes.Night);
        else Graphics.Blit(picture != null ? picture : source, target);
    }
}
