using System.Collections.Generic;
using UnityEngine;

// Night-O (2026-12-06, Anders: "run at night with a headlamp, in the forest and on sprint, with light in the houses
// and street lamps; everyone chooses day or night, the weekly and daily contests are by day").
// The 3D world's light is worked out in its shaders (TvVertexLit, TvAtlasLit, TvImpostor, all through TvNight.cginc),
// so the night is a handful of global shader values set here: night on or off, the nearest lights without shadows
// (the further runners' headlamps) and a map of the town's street lamps. In run-yourself the player's own headlamp and the nearest runners'
// are real Unity spot lights with shadows instead (RunWorld), added in the shaders' lamp pass. The run-yourself world (RunWorld) sets them every
// frame; a TV control (TvWorldView) only while its camera draws, and puts them back after.
// Whether a race is at night: ExtraModes.Night (the lobby's / single player's "Time of day").
public static class NightLight
{
    // The night sky behind the world (the camera's background): nearly black, a touch of blue
    // (2026-12-28: darker to a runner's own eyes; a TV camera sees a little more, _TvNightLift)
    public static readonly Color Sky = new Color32(0x04, 0x06, 0x0c, 255);
    public static readonly Color TvSky = new Color32(0x0b, 0x10, 0x1c, 255);

    public const int MaxLights = 16;

    // What lamp a runner has, how bright it is and how far it reaches: NightLamps.cs
    // A street lamp's strength and reach
    // (2026-12-26, Anders: "gatulampor är ju inte superljusa", the town was almost as bright as by day: 3 -> 1.2, and
    // 24 m -> 17. The glass itself shines as before)
    const float StreetStrength = 1.2f, StreetReach = 17f;
    static readonly Vector4 StreetColor = new Vector4(1f, 0.78f, 0.5f, 0f);   // warm

    static readonly int NightId = Shader.PropertyToID("_TvNight"),
        LampPosId = Shader.PropertyToID("_TvLampPos"), LampDirId = Shader.PropertyToID("_TvLampDir"),
        LampColId = Shader.PropertyToID("_TvLampCol"), LiftId = Shader.PropertyToID("_TvNightLift"),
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
        Shader.SetGlobalVector(StreetAtId, Vector4.zero);
        streetOf = null;
        candidates.Clear();
    }

    // A new frame of night lights round the camera at `around`; lights further than `within` metres are left out.
    // maxLights: how many the shaders sum (fewer on weak computers).
    // tv: seen by a TV camera, not by a runner's eyes
    public static void Begin(Vector3 around, float within, int maxLights = MaxLights, bool tv = false)
    {
        On = true;
        centre = around;
        reach2 = within * within;
        limit = Mathf.Clamp(maxLights, 0, MaxLights);
        Shader.SetGlobalFloat(LiftId, tv ? 1f : 0f);
        candidates.Clear();
    }

    static readonly int LampRealId = Shader.PropertyToID("_TvLampReal");

    // The player's own lamp: where its light comes from and the way it shines. level: 0 (out) to 1, a flame flickers
    // real: it is also a Unity spot light (RunWorld): the shaders then add it only to the instanced copies.
    public static void OwnLamp(LampKind kind, Vector3 at, Vector3 forward, float level, bool real = false)
    {
        NightLamps.Spec s = NightLamps.Of(kind);
        Shader.SetGlobalFloat(LampRealId, real ? 1f : 0f);
        if (s.strength * level <= 0f)
        {
            NoLamp();
            return;
        }
        Shader.SetGlobalVector(LampPosId, new Vector4(at.x, at.y, at.z, s.strength * level));
        Shader.SetGlobalVector(LampDirId, new Vector4(forward.x, forward.y, forward.z, s.Beam ? s.edge : -2f));
        Shader.SetGlobalVector(LampColId, new Vector4(s.Linear.r, s.Linear.g, s.Linear.b, s.reach));
    }

    // None (an unlit lantern, or the picture is a TV camera's)
    public static void NoLamp() => Shader.SetGlobalVector(LampPosId, Vector4.zero);

    // ---- The street lamps ----
    // All of them out to the end of sight, on a map from above that says which two lamps stand nearest each square
    // (TvNight.cginc). A pixel looks there instead of asking lamp after lamp, so it costs less than the sixteen nearest
    // did, and none lights up as the runner comes near (2026-12-26, Anders). Made again only when the lamps change or
    // the runner has come some way.
    const int StreetSquares = 256;
    static readonly int StreetMapId = Shader.PropertyToID("_TvStreetMap"), StreetAtId = Shader.PropertyToID("_TvStreetAt"), StreetColId = Shader.PropertyToID("_TvStreetCol");
    static Texture2D streetMap;
    static ushort[] streetPixels;
    static float[] streetNear;          // per square: the distance (squared) to its nearest and next nearest lamp
    static Vector3[] streetLamp;
    static object streetOf;
    static int streetVersion;
    static float streetSight;
    static Vector3 streetMid;

    // Whether the map must be made again (then StreetLamps). of: whose lamps; version: goes up when they change
    public static bool StreetOld(object of, int version, Vector3 around, float sight) =>
        streetMap == null || streetOf != of || streetVersion != version || streetSight != sight
        || (around.x - streetMid.x) * (around.x - streetMid.x) + (around.z - streetMid.z) * (around.z - streetMid.z) > 24f * 24f;

    // lamps: where their glasses hang (in the scene)
    public static void StreetLamps(object of, int version, Vector3 around, float sight, List<Vector3> lamps)
    {
        streetOf = of;
        streetVersion = version;
        streetSight = sight;
        const int N = StreetSquares;
        if (streetMap == null)
        {
            streetMap = new Texture2D(N, N * 2, TextureFormat.RGBAHalf, false, true) { name = "Street lamps", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            streetPixels = new ushort[N * N * 2 * 4];
            streetNear = new float[N * N * 2];
            streetLamp = new Vector3[N * N * 2];
        }
        // (24 m more than the sight: the runner goes that far before it is made again)
        float half = sight + 24f, square = 2f * half / N;
        // (the squares stay where they are in the world, so nothing shifts when the map moves on)
        float x0 = Mathf.Floor((around.x - half) / square) * square, z0 = Mathf.Floor((around.z - half) / square) * square;
        streetMid = around;
        for (int i = 0; i < streetNear.Length; i++) streetNear[i] = float.MaxValue;
        float reach = StreetReach + square;
        foreach (Vector3 l in lamps)
        {
            int c0 = Mathf.Max(0, Mathf.FloorToInt((l.x - reach - x0) / square)), c1 = Mathf.Min(N - 1, Mathf.FloorToInt((l.x + reach - x0) / square));
            int r0 = Mathf.Max(0, Mathf.FloorToInt((l.z - reach - z0) / square)), r1 = Mathf.Min(N - 1, Mathf.FloorToInt((l.z + reach - z0) / square));
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    float dx = x0 + (c + 0.5f) * square - l.x, dz = z0 + (r + 0.5f) * square - l.z, d = dx * dx + dz * dz;
                    int a = r * N + c, b = a + N * N;
                    if (d < streetNear[a])
                    {
                        streetNear[b] = streetNear[a]; streetLamp[b] = streetLamp[a];
                        streetNear[a] = d; streetLamp[a] = l;
                    }
                    else if (d < streetNear[b]) { streetNear[b] = d; streetLamp[b] = l; }
                }
        }
        ushort one = Mathf.FloatToHalf(1f);
        for (int i = 0; i < streetNear.Length; i++)
        {
            int p = i * 4;
            if (streetNear[i] == float.MaxValue) { streetPixels[p + 3] = 0; continue; }
            int c = i % N, r = i / N % N;
            Vector3 l = streetLamp[i];
            streetPixels[p] = Mathf.FloatToHalf(l.x - (x0 + (c + 0.5f) * square));
            streetPixels[p + 1] = Mathf.FloatToHalf(l.y - around.y);
            streetPixels[p + 2] = Mathf.FloatToHalf(l.z - (z0 + (r + 0.5f) * square));
            streetPixels[p + 3] = one;
        }
        streetMap.SetPixelData(streetPixels, 0);
        streetMap.Apply(false, false);
        Shader.SetGlobalTexture(StreetMapId, streetMap);
        Vector4 colour = StreetColor * StreetStrength;
        colour.w = StreetReach;
        Shader.SetGlobalVector(StreetColId, colour);
        Shader.SetGlobalVector(StreetAtId, lamps.Count == 0 ? Vector4.zero : new Vector4(x0, z0, around.y, 1f / square));
    }

    // Another runner's lamp: a beam from `at` towards `forward`, or a flame's light all round
    // real: it is also a Unity spot light (RunWorld), so the shaders count it only for the instanced copies
    public static void AddLamp(LampKind kind, Vector3 at, Vector3 forward, bool real = false)
    {
        NightLamps.Spec s = NightLamps.Of(kind);
        if (s.strength <= 0f) return;
        float d2 = (at - centre).sqrMagnitude;
        if (d2 > reach2 && !real) return;
        if (real) d2 = -1f;   // always kept
        Vector3 f = !s.Beam ? Vector3.zero : forward.sqrMagnitude > 1e-6f ? forward.normalized : Vector3.forward;
        candidates.Add(new Candidate
        {
            d2 = d2,
            pos = new Vector4(at.x, at.y, at.z, s.reach),
            col = new Vector4(s.Linear.r * s.strength, s.Linear.g * s.strength, s.Linear.b * s.strength, real ? 2f : 1f),
            dir = new Vector4(f.x, f.y, f.z, s.edge)
        });
    }

    // Hands the nearest lights to the shaders
    public static void End()
    {
        candidates.Sort(ByDistance);
        int n = Mathf.Min(limit, candidates.Count);
        for (int i = 0; i < n; i++)
        {
            Candidate c = candidates[i];
            pos[i] = c.pos;
            Vector4 colour = c.col;
            colour.w = c.dir.sqrMagnitude > 0f ? Mathf.Max(1f, c.col.w) : 0f;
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
