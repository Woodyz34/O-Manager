using System.Collections.Generic;
using UnityEngine;

// Night-O (2026-12-06, Anders: "run at night with a headlamp, in the forest and on sprint, with light in the houses
// and street lamps; everyone chooses day or night, the weekly and daily contests are by day").
// The 3D world's light is worked out in its shaders (TvVertexLit, TvAtlasLit, TvImpostor, all through TvNight.cginc),
// so the night is a handful of global shader values set here: night on or off and the nearest lights without shadows
// (street lamps, the further runners' headlamps). In run-yourself the player's own headlamp and the nearest runners'
// are real Unity spot lights with shadows instead (RunWorld), added in the shaders' lamp pass. The run-yourself world (RunWorld) sets them every
// frame; a TV control (TvWorldView) only while its camera draws, and puts them back after.
// Whether a race is at night: ExtraModes.Night (the lobby's / single player's "Time of day").
public static class NightLight
{
    // The night sky behind the world (the camera's background): nearly black, a touch of blue
    public static readonly Color Sky = new Color32(0x0b, 0x10, 0x1c, 255);

    public const int MaxLights = 16;

    // The player's headlamp: how bright it is (TvNight.cginc divides by the distance squared: about daylight at 6 m,
    // a dim glow at 40 m), and its beam's edge (cos of the half angle: about 32 degrees)
    public const float LampStrength = 90f;
    public const float LampEdge = 0.85f;
    // The lamp points a little below where the eyes look, as a headlamp sits on the forehead tilted down
    public const float LampTilt = 9f;
    // Another runner's headlamp, and a street lamp: strength and reach
    const float OtherLampStrength = 70f, OtherLampReach = 60f;
    const float StreetStrength = 32f, StreetReach = 24f;
    static readonly Vector4 StreetColor = new Vector4(1f, 0.78f, 0.5f, 0f);   // warm

    static readonly int NightId = Shader.PropertyToID("_TvNight"),
        LampPosId = Shader.PropertyToID("_TvLampPos"), LampDirId = Shader.PropertyToID("_TvLampDir"),
        CountId = Shader.PropertyToID("_TvLightCount"), PosId = Shader.PropertyToID("_TvLightPos"),
        ColId = Shader.PropertyToID("_TvLightCol"), DirId = Shader.PropertyToID("_TvLightDir");

    static readonly Vector4[] pos = new Vector4[MaxLights], col = new Vector4[MaxLights], dir = new Vector4[MaxLights];

    struct Candidate
    {
        public float d2;
        public Vector4 pos, col, dir;
    }

    static readonly List<Candidate> candidates = new List<Candidate>();
    static readonly System.Comparison<Candidate> ByDistance = (a, b) => a.d2.CompareTo(b.d2);
    static Vector3 centre;
    static float reach2;
    static int limit = MaxLights;

    // True while the shaders draw a night (RunWorld and TvWorldView turn it on and off)
    public static bool On { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Init() => Off();

    // Day again: the shaders draw as before
    public static void Off()
    {
        On = false;
        Shader.SetGlobalFloat(NightId, 0f);
        Shader.SetGlobalVector(LampPosId, Vector4.zero);
        Shader.SetGlobalFloat(CountId, 0f);
        candidates.Clear();
    }

    // A new frame of night lights round the camera at `around`; lights further than `within` metres are left out.
    // maxLights: how many the shaders sum (fewer on weak computers).
    public static void Begin(Vector3 around, float within, int maxLights = MaxLights)
    {
        On = true;
        centre = around;
        reach2 = within * within;
        limit = Mathf.Clamp(maxLights, 0, MaxLights);
        candidates.Clear();
    }

    // The player's own headlamp (at the eyes, pointing where they look); null for none (watching from the TV camera)
    public static void Headlamp(Transform eyes)
    {
        if (eyes == null)
        {
            Shader.SetGlobalVector(LampPosId, Vector4.zero);
            return;
        }
        Vector3 p = eyes.position;
        Vector3 f = Quaternion.AngleAxis(LampTilt, eyes.right) * eyes.forward;
        Shader.SetGlobalVector(LampPosId, new Vector4(p.x, p.y, p.z, LampStrength));
        Shader.SetGlobalVector(LampDirId, new Vector4(f.x, f.y, f.z, LampEdge));
    }

    // A street lamp's light (where its glass hangs)
    public static void AddStreetLamp(Vector3 at)
    {
        float d2 = (at - centre).sqrMagnitude;
        if (d2 > reach2) return;
        candidates.Add(new Candidate
        {
            d2 = d2,
            pos = new Vector4(at.x, at.y, at.z, StreetReach),
            col = StreetColor * StreetStrength,
            dir = Vector4.zero
        });
    }

    // Another runner's headlamp, and a street lamp: strength and reach
    const float OtherLampStrength = 70f, OtherLampReach = 60f;
    const float StreetStrength = 32f, StreetReach = 24f;
    static readonly Vector4 StreetColor = new Vector4(1f, 0.78f, 0.5f, 0f);   // warm

    static readonly int NightId = Shader.PropertyToID("_TvNight"),
        LampPosId = Shader.PropertyToID("_TvLampPos"), LampDirId = Shader.PropertyToID("_TvLampDir"),
        CountId = Shader.PropertyToID("_TvLightCount"), PosId = Shader.PropertyToID("_TvLightPos"),
        ColId = Shader.PropertyToID("_TvLightCol"), DirId = Shader.PropertyToID("_TvLightDir");

    static readonly Vector4[] pos = new Vector4[MaxLights], col = new Vector4[MaxLights], dir = new Vector4[MaxLights];

    struct Candidate
    {
        public float d2;
        public Vector4 pos, col, dir;
    }

    static readonly List<Candidate> candidates = new List<Candidate>();
    static readonly System.Comparison<Candidate> ByDistance = (a, b) => a.d2.CompareTo(b.d2);
    static Vector3 centre;
    static float reach2;
    static int limit = MaxLights;

    // True while the shaders draw a night (RunWorld and TvWorldView turn it on and off)
    public static bool On { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Init() => Off();

    // Day again: the shaders draw as before
    public static void Off()
    {
        On = false;
        Shader.SetGlobalFloat(NightId, 0f);
        Shader.SetGlobalVector(LampPosId, Vector4.zero);
        Shader.SetGlobalFloat(CountId, 0f);
        candidates.Clear();
    }

    // A new frame of night lights round the camera at `around`; lights further than `within` metres are left out.
    // maxLights: how many the shaders sum (fewer on weak computers).
    public static void Begin(Vector3 around, float within, int maxLights = MaxLights)
    {
        On = true;
        centre = around;
        reach2 = within * within;
        limit = Mathf.Clamp(maxLights, 0, MaxLights);
        candidates.Clear();
    }

    // The player's own headlamp (at the eyes, pointing where they look); null for none (watching from the TV camera)
    public static void Headlamp(Transform eyes)
    {
        if (eyes == null)
        {
            Shader.SetGlobalVector(LampPosId, Vector4.zero);
            return;
        }
        Vector3 p = eyes.position;
        Vector3 f = Quaternion.AngleAxis(LampTilt, eyes.right) * eyes.forward;
        Shader.SetGlobalVector(LampPosId, new Vector4(p.x, p.y, p.z, LampStrength));
        Shader.SetGlobalVector(LampDirId, new Vector4(f.x, f.y, f.z, LampEdge));
    }

    // A street lamp's light (where its glass hangs)
    public static void AddStreetLamp(Vector3 at)
    {
        float d2 = (at - centre).sqrMagnitude;
        if (d2 > reach2) return;
        candidates.Add(new Candidate
        {
            d2 = d2,
            pos = new Vector4(at.x, at.y, at.z, StreetReach),
            col = StreetColor * StreetStrength,
            dir = Vector4.zero
        });
    }

    // Any other light all round (a TV crew's floodlight at a control): colour, strength and reach
    public static void AddLight(Vector3 at, Color colour, float strength, float reach)
    {
        float d2 = (at - centre).sqrMagnitude;
        if (d2 > reach2) return;
        candidates.Add(new Candidate
        {
            d2 = 0f,   // always drawn
            pos = new Vector4(at.x, at.y, at.z, reach),
            col = new Vector4(colour.r, colour.g, colour.b, 0f) * strength,
            dir = Vector4.zero
        });
    }

    // Another runner's headlamp: a beam from `at` towards `forward`
    public static void AddHeadlamp(Vector3 at, Vector3 forward)
    {
        float d2 = (at - centre).sqrMagnitude;
        if (d2 > reach2) return;
        Vector3 f = forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
        candidates.Add(new Candidate
        {
            // a runner's lamp always wins a place over a street lamp as far away
            d2 = d2 * 0.5f,
            pos = new Vector4(at.x, at.y, at.z, OtherLampReach),
            col = new Vector4(1f, 0.97f, 0.9f, 1f) * OtherLampStrength,
            dir = new Vector4(f.x, f.y, f.z, LampEdge)
        });
    }

    // Hands the nearest lights to the shaders
    public static void End()
    {
        // a lamp's beam colour carries w = 1 (a beam); street lamps w = 0
        candidates.Sort(ByDistance);
        int n = Mathf.Min(limit, candidates.Count);
        for (int i = 0; i < n; i++)
        {
            Candidate c = candidates[i];
            pos[i] = c.pos;
            Vector4 colour = c.col;
            colour.w = c.dir.sqrMagnitude > 0f ? 1f : 0f;
            col[i] = colour;
            dir[i] = c.dir;
        }
        for (int i = n; i < MaxLights; i++)
        {
            pos[i] = Vector4.zero;
            col[i] = Vector4.zero;
            dir[i] = Vector4.zero;
        }
        Shader.SetGlobalVectorArray(PosId, pos);
        Shader.SetGlobalVectorArray(ColId, col);
        Shader.SetGlobalVectorArray(DirId, dir);
        Shader.SetGlobalFloat(CountId, n);
        Shader.SetGlobalFloat(NightId, 1f);
    }

    // The value the shaders see now (so a picture can be taken by day in the middle of the night, RunTrees)
    public static float Saved() => Shader.GetGlobalFloat(NightId);
    public static void Restore(float night) => Shader.SetGlobalFloat(NightId, night);
    public static void Pause() => Shader.SetGlobalFloat(NightId, 0f);

    // ---- A glowing dot: the lamp as others see it ----

    static Material glowMaterial;
    static Texture2D glowTexture;

    // A soft round glow (the lamp seen from in front), drawn without light or fog so it shows far into the dark
    public static Material GlowMaterial()
    {
        if (glowMaterial != null) return glowMaterial;
        const int Size = 64;
        glowTexture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "Headlamp glow", wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float dx = (x + 0.5f) / Size * 2f - 1f, dy = (y + 0.5f) / Size * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a * a + (r < 0.18f ? 1f : 0f);
                px[y * Size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
            }
        glowTexture.SetPixels32(px);
        glowTexture.Apply(false, true);
        glowMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Headlamp glow", mainTexture = glowTexture, color = new Color(1f, 0.97f, 0.88f, 1f) };
        glowMaterial.renderQueue = 3100;
        return glowMaterial;
    }

    static Mesh quad;

    // A 1 x 1 quad facing +z (turned to the camera each frame)
    public static Mesh Quad()
    {
        if (quad != null) return quad;
        quad = new Mesh { name = "Glow quad" };
        quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
        quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        quad.colors32 = new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255) };
        quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        quad.RecalculateBounds();
        return quad;
    }
}
