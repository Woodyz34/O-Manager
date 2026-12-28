using System;
using UnityEngine;
using UnityEngine.Rendering;

// The sky of the run-yourself world from Medium up (2026-12-28, Anders: "bättre och mer realistisk himmel med moln och ... en
// sol då från den riktningen som man får skuggor"): blue, with the sun where the shadows come from, and clouds with light
// and shade in them that drift with the wind. By night stars and a moon. Low keeps its one plain colour.
//
// The clouds are far too much work for every picture on the screen, so they are painted into a picture of the whole sky
// dome (TvSkyClouds.shader), a strip in each frame, and the sky (TvSky.shader) glides from one finished dome to the next
// while the one after that is painted. On Medium one dome is painted when the race loads, and the clouds stand still.
public class RunSky
{
    const float Seconds = 3f;               // a dome is painted in about this time
    const float Wind = 0.010f;              // kilometres a second
    const float CloudHeight = 1.5f;         // kilometres: the height at which the drift between two domes is right

    readonly Material sky, clouds;
    readonly CommandBuffer cmd = new CommandBuffer { name = "Clouds" };
    readonly Mesh square;
    readonly Vector3 toSun;
    readonly bool night;
    readonly float cover;
    // The dome before, the one after it, and the one being painted, with when each was begun
    readonly RenderTexture[] domes = new RenderTexture[3];
    readonly float[] begun = new float[3];
    int size, done;                         // rows of the one being painted that are done
    int ready;                              // how many finished ones there are (0 to 2)
    bool moving;
    float steps;
    float clock;                            // seconds of wind

    static readonly int SunId = Shader.PropertyToID("_TvSkySun"), AId = Shader.PropertyToID("_TvCloudsA"), BId = Shader.PropertyToID("_TvCloudsB"),
        MixId = Shader.PropertyToID("_TvCloudsMix"), WindId = Shader.PropertyToID("_TvCloudsWind"), StripId = Shader.PropertyToID("_TvDomeStrip"),
        DomeSunId = Shader.PropertyToID("_TvDomeSun"), LookId = Shader.PropertyToID("_TvDomeLook");

    // Which way the wind blows (x, z)
    static readonly Vector2 Way = new Vector2(0.86f, 0.51f);

    // Null when this computer can't: the plain colour then
    public static RunSky Create(Vector3 sunlight, bool night, bool snow)
    {
        Shader s = Resources.Load<Shader>("Shaders/TvSky"), c = Resources.Load<Shader>("Shaders/TvSkyClouds");
        if (s == null || c == null || !s.isSupported || !c.isSupported || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)) return null;
        return new RunSky(s, c, -sunlight.normalized, night, snow);
    }

    RunSky(Shader s, Shader c, Vector3 toSun, bool night, bool snow)
    {
        sky = new Material(s) { name = "Sky" };
        clouds = new Material(c) { name = "Clouds" };
        this.toSun = toSun;
        this.night = night;
        // Not the same sky in every race
        clock = UnityEngine.Random.Range(0f, 5000f);
        cover = (night ? 0.24f : snow ? 0.38f : 0.30f) + UnityEngine.Random.Range(-0.04f, 0.06f);
        square = new Mesh { name = "Sky square" };
        square.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(1f, 1f, 0f), new Vector3(0f, 1f, 0f) };
        square.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        // (nothing may leave it out for lying outside some camera's picture)
        square.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
    }

    public void SetUp(int dots, bool drifting)
    {
        moving = drifting;
        dots = Mathf.Min(dots, SystemInfo.maxTextureSize);
        steps = dots >= 2048 ? 80f : 56f;
        if (dots != size)
        {
            Drop();
            size = dots;
        }
        Show();
    }

    // The camera shows the sky behind everything
    public void Dress(Camera c)
    {
        if (c.clearFlags == CameraClearFlags.Skybox && c.TryGetComponent(out Skybox have) && have.material == sky) return;
        if (!c.TryGetComponent(out Skybox box)) box = c.gameObject.AddComponent<Skybox>();
        box.material = sky;
        c.clearFlags = CameraClearFlags.Skybox;
    }

    public static void Undress(Camera c)
    {
        if (c == null || c.clearFlags != CameraClearFlags.Skybox) return;
        c.clearFlags = CameraClearFlags.SolidColor;
        c.backgroundColor = RunWorld.SkyColor;
    }

    // The one being painted
    RenderTexture Canvas()
    {
        if (domes[2] == null)
            domes[2] = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "Sky dome", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false
            };
        if (!domes[2].IsCreated())
        {
            domes[2].Create();
            done = 0;
        }
        return domes[2];
    }

    // Once a frame
    public void Step()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (moving || ready == 0) clock += dt;
        // (the graphics card lost them: all over again)
        for (int i = 0; i < 2; i++) if (domes[i] != null && !domes[i].IsCreated()) { Drop(); break; }
        if (moving || ready == 0)
        {
            RenderTexture target = Canvas();
            if (done == 0) begun[2] = clock;
            int rows = Mathf.Clamp(Mathf.CeilToInt(size * dt / (ready == 0 ? 0.7f : Seconds)), 1, size);
            rows = Mathf.Min(rows, size - done);
            cmd.Clear();
            cmd.SetRenderTarget(target);
            cmd.SetGlobalVector(StripId, new Vector4((float)done / size, (float)(done + rows) / size, 1f / size, 0f));
            cmd.SetGlobalVector(DomeSunId, toSun);
            cmd.SetGlobalVector(LookId, new Vector4(Way.x * Wind * begun[2], cover, Way.y * Wind * begun[2], steps));
            cmd.DrawMesh(square, Matrix4x4.identity, clouds, 0, 0);
            RenderTexture before = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(cmd);
            RenderTexture.active = before;
            done += rows;
            if (done >= size)
            {
                // This one is the later of the two from now on
                RenderTexture old = domes[0];
                domes[0] = domes[1];
                begun[0] = begun[1];
                domes[1] = domes[2];
                begun[1] = begun[2];
                domes[2] = old;
                first = domes[0] == null;       // (it is both, till there is a second)
                ready = Mathf.Min(ready + 1, 2);
                done = 0;
            }
        }
        Show();
    }

    bool first = true;

    void Show()
    {
        Shader.SetGlobalVector(SunId, new Vector4(toSun.x, toSun.y, toSun.z, 1f));
        Shader.SetGlobalVector(WindId, new Vector4(Way.x * Wind / CloudHeight, 0f, Way.y * Wind / CloudHeight, 0f));
        if (ready == 0)
        {
            Shader.SetGlobalVector(MixId, Vector4.zero);
            return;
        }
        RenderTexture a = first ? domes[1] : domes[0];
        Shader.SetGlobalTexture(AId, a);
        Shader.SetGlobalTexture(BId, domes[1]);
        float sinceA = moving ? clock - (first ? begun[1] : begun[0]) : 0f, sinceB = moving ? clock - begun[1] : 0f;
        Shader.SetGlobalVector(MixId, new Vector4(first ? 1f : (float)done / size, 1f, sinceA, sinceB));
    }

    void Drop()
    {
        ready = done = 0;
        first = true;
        for (int i = 0; i < domes.Length; i++)
        {
            if (domes[i] == null) continue;
            domes[i].Release();
            UnityEngine.Object.Destroy(domes[i]);
            domes[i] = null;
        }
        Shader.SetGlobalVector(MixId, Vector4.zero);
    }

    // Everything else in the game has its plain sky and fog again
    public void Destroy()
    {
        Drop();
        Shader.SetGlobalVector(SunId, Vector4.zero);
        cmd.Release();
        UnityEngine.Object.Destroy(sky);
        UnityEngine.Object.Destroy(clouds);
        UnityEngine.Object.Destroy(square);
    }
}
