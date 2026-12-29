using System;
using System.Collections.Generic;
using UnityEngine;

// The player's own hands, seen with their own eyes (run yourself, 2026-12-29, Anders: one good 3D hand everywhere instead of a
// photo for the map and another hand for the lamps). One real hand's shape with nails, creases and pores, posed for everything it
// holds: the map with the compass's strap round the thumb, a match, the matchbox, the torch, the lantern, a snowball, the edge of
// the ice. Docs/people/hands3d makes the file and the pictures (Resources/Hands), RunHand.shader the skin and its light.
// Every grip is made for the left hand, in metres, 0 where the thing is held, x to the right, y up, z away from the eyes; the right
// hand is its mirror image. For the map 0 is the middle of the compass's capsule on the sheet and z the way through the sheet.
public static class RunHand
{
    public enum Grip { Map, Match, Box, Torch, Lantern, Ball, Flat }

    // What of a hand is drawn: all of it, what is before the map's sheet or what is behind it
    public const int Whole = 0, Before = 1, Behind = -1;

    // The forearm's way in the match's grip and the match's own way there (left hand): RunSessionLamp turns the hand after them
    public static readonly Vector3 MatchArm = new Vector3(0.22f, 0.71f, 0.67f).normalized, MatchStands = new Vector3(0.22f, 0.95f, 0.2f).normalized;

    // The same with a snowball: from the elbow to the middle of the ball. How far an arm reaches from its shoulder
    public static readonly Vector3 BallArm = new Vector3(0f, 0.3f, 0.95f).normalized;
    public const float Reach = 0.62f;

    static byte[] file;
    static int corners, indices, strapAt;
    static Vector2[] uvs;
    static byte[] arms;
    static int[] faces;
    const int Header = 16;
    static readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();
    static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
    static Mesh[] shadows = new Mesh[2];

    // ---- The light on them, the same for every hand ----

    static readonly int LightId = Shader.PropertyToID("_RunHandLight"), FlameId = Shader.PropertyToID("_RunHandFlame"), FlameColourId = Shader.PropertyToID("_RunHandFlameColour");

    // day: how light it is without a flame (1: a day). flame: where a flame burns before the eyes, and its light (black: none)
    public static void Lit(float day, Vector3 flame, Color colour)
    {
        Shader.SetGlobalFloat(LightId, day);
        Shader.SetGlobalVector(FlameId, flame);
        Shader.SetGlobalVector(FlameColourId, new Vector4(colour.r, colour.g, colour.b, 0f));
    }

    public static void Daylight() => Lit(1f, Vector3.forward, Color.black);

    // ---- Making them ----

    // order: the place in the drawing order among the map's sheets (only for Before and Behind)
    public static Transform Make(string name, Transform parent, Grip grip, bool right, TvHuman.Look look, int layer, int part = Whole, int order = 0)
        => Put(name, parent, GripMesh(grip, right), Skin(look, part), layer, order);

    // The compass's woven strap, round the thumb of the hand holding the map
    public static Transform Strap(Transform parent, bool right, int layer, int order) => Put("Compass strap", parent, StrapMesh(right), Band(), layer, order);

    // The thumb's shadow on the map. edge, foot: where the sheet ends at the side and below, from the middle of the capsule
    public static Transform Shadow(Transform parent, bool right, int layer, int order, float edge, float foot)
        => Put("Thumb's shadow", parent, ShadowMesh(right, edge, foot), ShadowPaint(), layer, order);

    static Transform Put(string name, Transform parent, Mesh mesh, Material paint, int layer, int order)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = layer };
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = paint;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        r.sortingOrder = order;
        return go.transform;
    }

    static Color Of(TvColor c) => new Color(c.r / 255f, c.g / 255f, c.b / 255f);

    static Material New(string key, int part)
    {
        var m = new Material(Resources.Load<Shader>("Shaders/RunHand")) { name = key };
        m.SetFloat("_Cut", part);
        // (among the map's sheets it is drawn in their order, else as any solid thing)
        m.renderQueue = part == Whole ? 2000 : 3000;
        materials[key] = m;
        return m;
    }

    static Material Skin(TvHuman.Look look, int part)
    {
        look = look ?? new TvHuman.Look();
        string key = "Hand " + part + " " + look.sleeves + look.skin.r + "," + look.skin.g + "," + look.skin.b + "," + look.top.r + "," + look.top.g + "," + look.top.b + "," + look.top2.r + "," + look.top2.g + "," + look.top2.b;
        if (materials.TryGetValue(key, out Material m) && m != null) return m;
        m = New(key, part);
        m.SetTexture("_MainTex", Resources.Load<Texture2D>("Hands/HandSkin"));
        m.SetTexture("_Relief", Resources.Load<Texture2D>("Hands/HandRelief"));
        m.SetColor("_Skin", Of(look.skin));
        m.SetColor("_Sleeve", Of(look.top));
        m.SetColor("_Cuff", Of(look.top2));
        m.SetFloat("_Long", look.sleeves == 2 ? 1f : 0f);
        return m;
    }

    static Material Band()
    {
        if (materials.TryGetValue("Strap", out Material m) && m != null) return m;
        m = New("Strap", Before);
        m.SetColor("_Sleeve", new Color32(139, 137, 122, 255));
        m.SetFloat("_Cloth", 1f);
        return m;
    }

    static Material ShadowPaint()
    {
        if (materials.TryGetValue("Shadow", out Material m) && m != null) return m;
        m = new Material(Shader.Find("Sprites/Default")) { name = "Thumb's shadow", mainTexture = Resources.Load<Texture2D>("Hands/HandShadow"), renderQueue = 3000 };
        materials["Shadow"] = m;
        return m;
    }

    // ---- The file (Docs/people/hands3d/export.py): what all grips share, then every grip's corners ----

    static void Load()
    {
        if (file != null) return;
        TextAsset asset = Resources.Load<TextAsset>("Hands/Hands3D");
        file = asset.bytes;
        Resources.UnloadAsset(asset);
        corners = BitConverter.ToInt32(file, 4);
        indices = BitConverter.ToInt32(file, 8);
        int grips = BitConverter.ToInt32(file, 12), at = Header;
        uvs = new Vector2[corners];
        for (int i = 0; i < corners; i++, at += 4) uvs[i] = new Vector2(BitConverter.ToUInt16(file, at) / 65535f, BitConverter.ToUInt16(file, at + 2) / 65535f);
        arms = new byte[corners];
        Buffer.BlockCopy(file, at, arms, 0, corners);
        at += corners;
        faces = new int[indices];
        for (int i = 0; i < indices; i++, at += 2) faces[i] = BitConverter.ToUInt16(file, at);
        strapAt = at + grips * GripSize;
    }

    static int GripSize => 16 + corners * 10;

    static Mesh GripMesh(Grip grip, bool right)
    {
        int key = (int)grip * 2 + (right ? 1 : 0);
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        Load();
        int at = Header + corners * 5 + indices * 2 + (int)grip * GripSize;
        var low = new Vector3(BitConverter.ToSingle(file, at), BitConverter.ToSingle(file, at + 4), BitConverter.ToSingle(file, at + 8));
        float size = BitConverter.ToSingle(file, at + 12) / 65535f, side = right ? -1f : 1f;
        int p = at + 16, n = p + corners * 6, a = n + corners * 3;
        var pos = new Vector3[corners]; var nrm = new Vector3[corners]; var col = new Color32[corners];
        for (int i = 0; i < corners; i++)
        {
            int q = p + i * 6, k = n + i * 3;
            pos[i] = new Vector3((low.x + BitConverter.ToUInt16(file, q) * size) * side, low.y + BitConverter.ToUInt16(file, q + 2) * size, low.z + BitConverter.ToUInt16(file, q + 4) * size);
            nrm[i] = new Vector3((sbyte)file[k] / 127f * side, (sbyte)file[k + 1] / 127f, (sbyte)file[k + 2] / 127f);
            col[i] = new Color32(file[a + i], arms[i], 0, 255);
        }
        mesh = Built((right ? "Right hand, " : "Left hand, ") + grip, pos, nrm, uvs, col, faces, right);
        meshes[key] = mesh;
        return mesh;
    }

    static Mesh StrapMesh(bool right)
    {
        int key = right ? -1 : -2;
        if (meshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        Load();
        int n = BitConverter.ToInt32(file, strapAt), ic = BitConverter.ToInt32(file, strapAt + 4), at = strapAt + 8;
        float side = right ? -1f : 1f;
        Vector3 Next(float flip)
        {
            var v = new Vector3(BitConverter.ToSingle(file, at) * flip, BitConverter.ToSingle(file, at + 4), BitConverter.ToSingle(file, at + 8));
            at += 12;
            return v;
        }
        var pos = new Vector3[n]; var nrm = new Vector3[n]; var uv = new Vector2[n]; var col = new Color32[n]; var tri = new int[ic];
        for (int i = 0; i < n; i++) pos[i] = Next(side);
        for (int i = 0; i < n; i++) nrm[i] = Next(side);
        for (int i = 0; i < n; i++, at += 8) uv[i] = new Vector2(BitConverter.ToSingle(file, at), BitConverter.ToSingle(file, at + 4));
        for (int i = 0; i < n; i++) col[i] = new Color32(255, 0, 0, 255);
        for (int i = 0; i < ic; i++, at += 2) tri[i] = BitConverter.ToUInt16(file, at);
        mesh = Built("Compass strap", pos, nrm, uv, col, tri, right);
        meshes[key] = mesh;
        return mesh;
    }

    static Mesh Built(string name, Vector3[] pos, Vector3[] nrm, Vector2[] uv, Color32[] col, int[] tri, bool mirrored)
    {
        if (mirrored)
        {
            tri = (int[])tri.Clone();
            for (int t = 0; t + 2 < tri.Length; t += 3) (tri[t + 1], tri[t + 2]) = (tri[t + 2], tri[t + 1]);
        }
        var mesh = new Mesh { name = name, vertices = pos, normals = nrm, uv = uv, colors32 = col, triangles = tri };
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    // The shadow's picture covers this much of the sheet, metres from the middle of the capsule (left hand); only what falls on
    // the sheet is drawn
    const float ShadowX0 = -0.13f, ShadowX1 = 0.05f, ShadowY0 = -0.13f, ShadowY1 = 0.09f, ShadowZ = -0.0017f;

    static Mesh ShadowMesh(bool right, float edge, float foot)
    {
        ref Mesh mesh = ref shadows[right ? 1 : 0];
        if (mesh != null) return mesh;
        float side = right ? -1f : 1f, x0 = Mathf.Max(ShadowX0, -edge), y0 = Mathf.Max(ShadowY0, -foot);
        float u = (x0 - ShadowX0) / (ShadowX1 - ShadowX0), v = (y0 - ShadowY0) / (ShadowY1 - ShadowY0);
        mesh = new Mesh { name = "Thumb's shadow" };
        mesh.vertices = new[] { new Vector3(x0 * side, y0, ShadowZ), new Vector3(ShadowX1 * side, y0, ShadowZ), new Vector3(ShadowX1 * side, ShadowY1, ShadowZ), new Vector3(x0 * side, ShadowY1, ShadowZ) };
        mesh.uv = new[] { new Vector2(u, v), new Vector2(1f, v), new Vector2(1f, 1f), new Vector2(u, 1f) };
        mesh.colors32 = new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255) };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };        // (seen from both sides: Sprites/Default)
        mesh.RecalculateBounds();
        return mesh;
    }
}
