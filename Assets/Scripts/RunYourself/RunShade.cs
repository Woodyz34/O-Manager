using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The shadows of everything in the run-yourself world that stands still, in a shadow map of its own (2026-12-23, Anders:
// "det viktigaste i nuläget" is the speed of the 3D world).
//
// Unity draws the sun's shadow map anew for every picture: hundreds of trees with all their needles, cut out dot by dot,
// 60 times a second, though neither the sun nor the trees move. Here the trees, houses, stones and street things within
// reach are drawn into a map once, a small part of them in each frame while the runner covers some ten metres; then the
// shaders use it (TvShadow.cginc, TvShade) until the next one is done. Unity's own map stays for what moves: the people.
//
// All matrices are worked out here and the drawing has a shader of its own (TvShade), so nothing hangs on how Unity sets up
// a light. When the race loads it tries itself out (Works): a square is drawn into a small map and six places are asked
// for. Any wrong answer, or a computer without what it takes, and the shadows are Unity's own as before.
public class RunShade
{
    // How far the runner gets from the middle of a map before the next one is begun, and how far ahead of the runner
    // the middle is put at most; the map reaches Spare metres further than the shadows are seen
    readonly float Move = 5.5f, AheadMost = 9f, Spare = 11f;
    readonly float Deep = 170f;             // metres towards the sun and away from it that the map holds
    const float Push = 0.05f, In = 0.035f;  // see TvShade: along the light, and in along the normal
    readonly int Frames = 24;               // a map is drawn over about this many frames
    // Ultra's second map (2026-12-28, Anders: shadows worked out further off): coarser, and out to some hundreds of metres
    readonly bool far;
    // The sun's disc as metres of blur for each metre between a thing and its shadow, a little more than the real sun's; 0:
    // the same edge everywhere
    const float SunDisc = 0.0075f;
    bool canSoften;                         // the try-out has shown that the map can be read as metres here
    bool soft;
    const int LeastAFrame = 20000;          // triangles

    class Item
    {
        public Mesh mesh;
        public int sub;
        public Material material;
        public Matrix4x4[] many;            // copies; null: one, standing at one
        public Matrix4x4 one;
        public int count;
        public long triangles;
    }

    readonly Material plain, atlas, atlasOne, town;
    readonly CommandBuffer cmd = new CommandBuffer { name = "Standing shadows" };
    RenderTexture front, back;
    readonly List<Item> queue = new List<Item>();
    int next;
    long left;                              // triangles still to be drawn into the map being made
    Vector3 sun, right, up;                 // the light's own directions: along it, and across it
    // The map in use and the one being made
    Vector3 middle, nextMiddle;
    Matrix4x4 nextFrom, nextClip;
    long mark, nextMark;
    bool has, making;
    float lastStart = -100f;

    public float Reach { get; private set; }    // how far off shadows are seen
    int size;
    float half;                             // half the map's width in metres

    static readonly int MapId = Shader.PropertyToID("_TvShadeMap"), FromId = Shader.PropertyToID("_TvShadeFrom"), LookId = Shader.PropertyToID("_TvShadeLook"),
        OnId = Shader.PropertyToID("_TvShadeOn"), ClipId = Shader.PropertyToID("_TvShadeClip"), SunId = Shader.PropertyToID("_TvShadeSun"),
        FarMapId = Shader.PropertyToID("_TvShadeFarMap"), FarFromId = Shader.PropertyToID("_TvShadeFarFrom"), FarLookId = Shader.PropertyToID("_TvShadeFarLook"),
        SoftId = Shader.PropertyToID("_TvShadeSoft"), FarSoftId = Shader.PropertyToID("_TvShadeFarSoft"),
        InId = Shader.PropertyToID("_TvShadeIn"), KindId = Shader.PropertyToID("_Kind"), AskId = Shader.PropertyToID("_TvShadeAsk");

    RunShade(Shader shader, Material atlasSource, Material townSource, Vector3 sunWay, bool far)
    {
        this.far = far;
        if (far)
        {
            Move = 22f;
            AheadMost = 20f;
            Spare = 25f;
            Deep = 350f;
            Frames = 70;
        }
        plain = new Material(shader) { name = "Shade plain", enableInstancing = true };
        atlas = new Material(shader) { name = "Shade atlas", enableInstancing = true };
        atlasOne = new Material(shader) { name = "Shade atlas one" };
        town = new Material(shader) { name = "Shade town" };
        plain.SetFloat(KindId, 0f);
        town.SetFloat(KindId, 2f);
        foreach (Material m in new[] { atlas, atlasOne })
        {
            m.SetFloat(KindId, 1f);
            m.mainTexture = atlasSource.mainTexture;
            foreach (string p in new[] { "_Tiles", "_Pad", "_Snow" }) if (atlasSource.HasProperty(p)) m.SetFloat(p, atlasSource.GetFloat(p));
        }
        sun = sunWay.normalized;
        right = Vector3.Cross(Vector3.up, sun).normalized;
        up = Vector3.Cross(sun, right);
    }

    // Null when this computer can't, or when the try went wrong: Unity's own shadows then
    public static RunShade Create(Material atlas, Material town, Light sun)
    {
        if (!SystemInfo.supportsInstancing || !SystemInfo.supportsShadows || atlas == null || sun == null
            || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Shadowmap)) return null;
        Shader shader = Resources.Load<Shader>("Shaders/TvShade");
        if (shader == null || !shader.isSupported) return null;
        RunShade shade = null;
        try
        {
            shade = new RunShade(shader, atlas, town, sun.transform.forward, false);
            string wrong = shade.Works(false);
            if (wrong == null)
            {
                // (reading the map as metres is asked for on Ultra only; the graphics cards' OpenGL leaves it undefined)
                bool gl = SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLCore || SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3;
                string wrongSoft = gl ? "OpenGL" : shade.Works(true);
                shade.canSoften = wrongSoft == null;
                if (wrongSoft != null) Debug.Log("RunShade: no soft edges on this computer (" + wrongSoft + ")");
                return shade;
            }
            Debug.LogWarning("RunShade: the standing shadows did not pass their test (" + wrong + "); Unity's own shadows are used");
        }
        catch (Exception e)
        {
            Debug.LogWarning("RunShade: Unity's own shadows are used (" + e.Message + ")");
        }
        shade?.Destroy();
        return null;
    }

    // The far map beside this one (which has passed its test)
    public RunShade Further(Material atlas, Material town) => new RunShade(plain.shader, atlas, town, sun, true);

    // reach: how far off shadows are seen; dots: the map's width; soften: edges softer the further off what throws them is
    public void SetUp(float reach, int dots, bool soften = false)
    {
        soften &= canSoften;
        if (soften != soft)
        {
            soft = soften;
            Reach = -1f;
        }
        dots = Mathf.Min(dots, SystemInfo.maxTextureSize);
        if (reach == Reach && dots == size && front != null) return;
        DropMaps();
        Reach = reach;
        size = dots;
        half = reach + Spare;
    }

    static RenderTexture NewMap(int dots)
    {
        var map = new RenderTexture(dots, dots, 16, RenderTextureFormat.Shadowmap)
        {
            name = "Standing shadows", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false
        };
        map.Create();
        return map;
    }

    // ---- The matrices ----

    // From the world to a map whose middle is at c: from gives 0..1 across it and the depth a look is held against, clip what
    // the graphics card wants for drawing. The middle is moved to a whole dot, so a tree's shadow falls on the same dots
    // in the next map and nothing crawls.
    void Matrices(Vector3 c, float halfWide, int dots, out Matrix4x4 from, out Matrix4x4 clip)
    {
        float dot = 2f * halfWide / dots;
        float cx = Mathf.Round(Vector3.Dot(right, c) / dot) * dot, cy = Mathf.Round(Vector3.Dot(up, c) / dot) * dot, cz = Vector3.Dot(sun, c);
        Vector4 x = new Vector4(right.x, right.y, right.z, -cx) / halfWide, y = new Vector4(up.x, up.y, up.z, -cy) / halfWide;     // -1..1
        Vector4 z = new Vector4(sun.x, sun.y, sun.z, Deep - cz) / (2f * Deep), one = new Vector4(0f, 0f, 0f, 1f);     // 0 towards the sun, 1 away from it
        bool gl = SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLCore || SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3;
        Vector4 depth = SystemInfo.usesReversedZBuffer ? one - z : z;
        from = Matrix4x4.identity;
        from.SetRow(0, x * 0.5f + one * 0.5f);
        from.SetRow(1, y * 0.5f + one * 0.5f);
        from.SetRow(2, depth);
        clip = Matrix4x4.identity;
        clip.SetRow(0, x);
        clip.SetRow(1, SystemInfo.graphicsUVStartsAtTop ? -y : y);
        clip.SetRow(2, gl ? z * 2f - one : depth);
    }

    // ---- Filling a map ----

    // Whether a new map is wanted: the runner has come some way, or what stands there has changed (what: a number that
    // changes with it)
    public bool Wants(Vector3 at, long what)
    {
        if (front != null && !front.IsCreated()) has = false;       // (the graphics card lost it)
        // Somewhere else altogether (watching another runner): a whole new map at once, or all would stand in the sun meanwhile
        if (has && Square(at.x - middle.x) + Square(at.z - middle.z) > Reach * Reach * 0.25f) has = false;
        if (!has) return !making || !Near(at, nextMiddle);
        if (making) return false;
        if (!Near(at, middle)) return true;
        return what != mark && Time.unscaledTime - lastStart > 0.7f;
    }

    bool Near(Vector3 a, Vector3 b) => Square(a.x - b.x) + Square(a.z - b.z) < Move * Move;
    static float Square(float v) => v * v;

    Vector3 lastAt;

    // Starts a new map; then Copies and One for everything that may throw a shadow, and Step every frame
    public void Begin(Vector3 at, long what)
    {
        queue.Clear();
        next = 0;
        left = 0;
        Vector3 way = at - lastAt;
        way.y = 0f;
        // (further ahead the faster it goes: a slow computer needs most of a second for a map, some ten metres of running)
        nextMiddle = at + (has && way.sqrMagnitude > 0.5f && way.sqrMagnitude < 900f ? way.normalized * Mathf.Min(way.magnitude * 0.6f, AheadMost) : Vector3.zero);
        lastAt = at;
        nextMark = what;
        making = true;
        started = false;
        lastStart = Time.unscaledTime;
        Matrices(nextMiddle, half, size, out nextFrom, out nextClip);
        mx = Vector3.Dot(right, nextMiddle);
        my = Vector3.Dot(up, nextMiddle);
    }

    bool started;
    float mx, my;

    // Whether something within r metres of c can throw a shadow that is seen
    public bool Holds(Vector3 c, float r) => Mathf.Abs(right.x * c.x + right.z * c.z - mx) < half + r
                                             && Mathf.Abs(up.x * c.x + up.y * c.y + up.z * c.z - my) < half + r;

    // Copies of a shape with the forest atlas on it (Material: the atlas or no picture)
    public void Copies(Mesh mesh, List<Matrix4x4> where)
    {
        if (mesh == null || where.Count == 0) return;
        long each = mesh.GetIndexCount(0) / 3;
        int batch = Mathf.Clamp((int)(20000 / Math.Max(1, each)), 16, 500);      // (so a frame's part is not one huge draw)
        for (int i = 0; i < where.Count; i += batch)
        {
            int n = Mathf.Min(batch, where.Count - i);
            var many = new Matrix4x4[n];
            where.CopyTo(i, many, 0, n);
            Put(new Item { mesh = mesh, material = atlas, many = many, count = n, triangles = each * n });
        }
    }

    // A piece's own mesh, as it stands (kind: 0 no pictures, 1 the forest atlas, 2 the town's houses)
    public void One(Mesh mesh, Matrix4x4 where, int kind)
    {
        if (mesh == null) return;
        Put(new Item { mesh = mesh, material = kind == 2 ? town : kind == 1 ? atlasOne : plain, one = where, count = 1, triangles = mesh.GetIndexCount(0) / 3 });
    }

    void Put(Item item)
    {
        queue.Add(item);
        left += item.triangles;
        total = left;
    }

    long total;
    public string Stats => !has ? "none yet" : (total / 1000) + "k triangles a map" + (making ? ", making one" : "");

    // Draws the next part of the map being made, all of it when there is none to use meanwhile (or all is set)
    public void Step(bool all)
    {
        if (!making) return;
        if (back == null) back = NewMap(size);
        else if (!back.IsCreated())
        {
            back.Create();
            started = false;
            next = 0;
        }
        cmd.Clear();
        cmd.SetRenderTarget(back);
        if (!started)
        {
            cmd.ClearRenderTarget(true, false, Color.clear);
            started = true;
        }
        cmd.SetGlobalMatrix(ClipId, nextClip);
        cmd.SetGlobalVector(SunId, new Vector4(sun.x, sun.y, sun.z, Push));
        cmd.SetGlobalFloat(InId, In);
        long budget = all || (!has && !Calm) ? long.MaxValue : Math.Max(LeastAFrame, total / Frames);
        while (next < queue.Count && budget > 0)
        {
            Item i = queue[next++];
            budget -= i.triangles;
            if (i.mesh == null) continue;           // (its piece has been left behind meanwhile)
            if (i.many != null) cmd.DrawMeshInstanced(i.mesh, 0, i.material, 0, i.many, i.count);
            else cmd.DrawMesh(i.mesh, i.one, i.material, 0, 0);
        }
        RenderTexture before = RenderTexture.active;
        Graphics.ExecuteCommandBuffer(cmd);
        RenderTexture.active = before;
        if (next < queue.Count) return;
        // Done: this one is used from now on
        queue.Clear();
        making = false;
        has = true;
        (front, back) = (back, front);
        middle = nextMiddle;
        mark = nextMark;
        Use(front, nextFrom, size);
    }

    void Use(RenderTexture map, Matrix4x4 from, int dots)
    {
        // (how deep the map is in metres: below 0 where 1 is towards the sun)
        float deep = SystemInfo.usesReversedZBuffer ? -2f * Deep : 2f * Deep;
        if (far)
        {
            Shader.SetGlobalTexture(FarMapId, map);
            Shader.SetGlobalMatrix(FarFromId, from);
            Shader.SetGlobalVector(FarSoftId, new Vector4(0f, 1f / (2f * half), deep, dots));
            if (Calm) ShowTo(shown);
            else Shader.SetGlobalVector(FarLookId, new Vector4(1f / dots, 5f / Mathf.Max(1f, Reach), Reach, 1f));
            return;
        }
        Shader.SetGlobalVector(SoftId, new Vector4(soft ? SunDisc : 0f, 1f / (2f * half), deep, dots));
        Shader.SetGlobalTexture(MapId, map);
        Shader.SetGlobalMatrix(FromId, from);
        // (the shadows end where the map surely reaches, and thin out over the last sixth; 0.1: how light a shadow is, as the
        // sun's own strength of 0.9)
        Shader.SetGlobalVector(LookId, new Vector4(1f / dots, 6f / Mathf.Max(1f, Reach), Reach, 0.1f));
        Shader.SetGlobalFloat(OnId, 1f);
    }

    public bool Has => has;

    // The far map of a zoomed in view (RunWorld.ZoomShade): nothing hangs on its first drawing, so that is spread out too; and how
    // far out its shadows are shown now (0: not at all)
    public bool Calm;
    float shown;

    public void ShowTo(float reach)
    {
        shown = reach;
        if (has) Shader.SetGlobalVector(FarLookId, reach > 0f ? new Vector4(1f / size, 5f / Mathf.Max(1f, reach), reach, 1f) : Vector4.zero);
    }

    // ---- The try-out ----

    // null: all as it should be. A square of 8 x 8 m, up and to the right of the middle, is drawn into a map of 64 dots 32 m
    // across; under it is shade, over it and beside it on every side is sun.
    // softly: with the look-ups that soften the edges
    string Works(bool softly)
    {
        float keptReach = Reach, keptHalf = half;
        Reach = 1000f;
        half = 16f;
        soft = softly;
        RenderTexture map = null, answer = null;
        Texture2D read = null;
        Mesh square = null;
        Material ask = null;
        RenderTexture before = RenderTexture.active;
        try
        {
            map = NewMap(64);
            answer = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            answer.Create();
            read = new Texture2D(1, 1, TextureFormat.RGBA32, false, true);
            ask = new Material(plain.shader);
            square = new Mesh { name = "Shade test" };
            Vector3 c = RunWorld.Origin + new Vector3(3f, 20f, -7f), m = c + right * 6f + up * 6f;
            Vector3 a = right * 4f, b = up * 4f;
            // (round its own middle, so the copy's place counts too)
            square.vertices = new[] { -a - b, a - b, a + b, -a + b };
            square.normals = new[] { -sun, -sun, -sun, -sun };
            square.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            Matrices(c, 16f, 64, out Matrix4x4 from, out Matrix4x4 clip);
            for (int copies = 0; copies < 2; copies++)
            {
                cmd.Clear();
                cmd.SetRenderTarget(map);
                cmd.ClearRenderTarget(true, false, Color.clear);
                cmd.SetGlobalMatrix(ClipId, clip);
                cmd.SetGlobalVector(SunId, new Vector4(sun.x, sun.y, sun.z, Push));
                cmd.SetGlobalFloat(InId, In);
                if (copies == 0) cmd.DrawMesh(square, Matrix4x4.Translate(m), plain, 0, 0);
                else cmd.DrawMeshInstanced(square, 0, plain, 0, new[] { Matrix4x4.Translate(m + sun * 90f), Matrix4x4.Translate(m) }, 2);
                Graphics.ExecuteCommandBuffer(cmd);
                Use(map, from, 64);
                var places = new[] { m + sun * 10f, m - sun * 10f, m + sun * 1f, c - right * 6f + up * 6f + sun * 10f, c + right * 6f - up * 6f + sun * 10f, c - right * 6f - up * 6f + sun * 10f };
                for (int i = 0; i < places.Length; i++)
                {
                    ask.SetVector(AskId, places[i]);
                    Graphics.Blit(Texture2D.whiteTexture, answer, ask, 1);
                    RenderTexture.active = answer;
                    read.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    float light = read.GetPixel(0, 0).r;
                    bool shade = i == 0 || i == 2;
                    if (shade ? light > 0.3f : light < 0.9f) return (copies == 0 ? "one" : "copies") + ", place " + i + ": " + light.ToString("0.00");
                }
            }
            return null;
        }
        finally
        {
            RenderTexture.active = before;
            Shader.SetGlobalFloat(OnId, 0f);
            Shader.SetGlobalVector(SoftId, Vector4.zero);
            Reach = keptReach;
            half = keptHalf;
            soft = false;
            if (map != null) { map.Release(); UnityEngine.Object.Destroy(map); }
            if (answer != null) { answer.Release(); UnityEngine.Object.Destroy(answer); }
            if (read != null) UnityEngine.Object.Destroy(read);
            if (square != null) UnityEngine.Object.Destroy(square);
            if (ask != null) UnityEngine.Object.Destroy(ask);
        }
    }

    // ---- The end ----

    void DropMaps()
    {
        if (far) Shader.SetGlobalVector(FarLookId, Vector4.zero);
        else
        {
            Shader.SetGlobalFloat(OnId, 0f);
            Shader.SetGlobalVector(SoftId, Vector4.zero);
        }
        has = making = false;
        queue.Clear();
        foreach (RenderTexture map in new[] { front, back })
            if (map != null) { map.Release(); UnityEngine.Object.Destroy(map); }
        front = back = null;
    }

    public void Destroy()
    {
        DropMaps();
        cmd.Release();
        foreach (Material m in new[] { plain, atlas, atlasOne, town }) if (m != null) UnityEngine.Object.Destroy(m);
    }
}
