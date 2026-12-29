using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The trees of the run-yourself world as copies of a few ready-made ones (2026-11-25, Anders: big maps lagged).
//
// Before, every piece of the world made its own big tree meshes (about 250 000 corners a piece on High), kept them and
// handed them to the graphics card, which cost time on the main thread and a lot of memory. Now:
//  - every tree shape is made once (the near ones in four shades, each with its own moss and lichen on the bark), and a piece only
//    says where each tree stands (TvWorld.treeRecords); the graphics card draws the copies (instancing), the full
//    trees close by and the plainer far shapes further out;
//  - beyond that every tree is one upright card with a picture of its kind (an impostor), taken of the real trees
//    from four sides when the race loads (TvImpostor shader).
// Plain arrays are made on the background threads (Prepare); the main thread only draws (Draw).
//
// Levels of detail per tree (2026-11-26, Anders: "the closest must look very fine, then a little worse step by step,
// no sharp changes"), chosen by each tree's own distance every frame, so the changes come one tree at a time on a
// circle round the runner instead of a whole 64 m piece at once:
//  - closest (FullReach: 30 m on High, 40 m on Ultra): the trees of the chosen quality;
//  - then out to the near distance: the plainer Medium trees (about a third of the triangles on High);
//  - then the far shapes (about a fifth), and beyond distantReach those with every third leaf card.
// Only trees within the shadow distance cast shadows: before, every full tree out to the near distance was drawn into
// the shadow maps again although no shadow is drawn that far out.
public class RunTrees
{
    public const int Shades = 4, Views = 4;
    const int TileW = 128, TileH = 256;
    const int BakeLayer = 29;
    static readonly float[] ShadeTint = { 0.86f, 0.95f, 1.03f, 1.1f };
    static readonly Color32 Key = new Color32(255, 0, 255, 255);

    readonly Mesh[] nearMeshes, farMeshes;
    readonly Mesh[] midMeshes;                  // the Medium quality's trees, same order; = nearMeshes on Low and Medium
    readonly List<Matrix4x4>[] nearLists, farLists, midLists;
    // From distantReach out: the far shapes with every third leaf card, larger (TvPlainer.Thin). More than half
    // of the forest's triangles were far trees that nearly all stand hidden behind nearer ones (2026-12-23).
    readonly Mesh[] distantMeshes;
    readonly List<Matrix4x4>[] distantLists;
    // The far and the distant trees are one mesh each whatever their shade (2026-12-23: every shade was a mesh and a call of
    // its own, 150 a picture): each copy carries its shade in its matrix, as how much longer its z axis is than its x
    // axis (under half a percent, nothing to see), and the shader reads it there (TvAtlasLit, _TvTint)
    public const float TintStretch = 0.004f;
    static readonly float[] Plain = { 1f };
    // The trees' shadows are drawn apart from the trees: the plainer trees close by, the far shapes further out, one shade
    // of each (a shadow has no colour). A third of the triangles and an eighth of the calls (2026-12-23).
    readonly List<Matrix4x4>[] shadowNear, shadowFar;
    readonly Material material;
    public Material impostorMaterial;           // null when the pictures could not be made: far shapes all the way out
    Texture2D impostorTexture;
    // For each far shape (its row of pictures): the picture's width and height and how far below the foot it starts,
    // in the shape's own metres
    float[] cardW, cardH, cardBelow;
    readonly int nearCount, farCount;
    readonly bool shadows;

    public bool HasImpostors => impostorMaterial != null;
    const bool UsePictures = false;

    // What one piece's trees are: which shape copy each is, and where it stands (a matrix from the run world's space)
    public class Set
    {
        public int[] near, far;
        public Matrix4x4[] where;
        // For the test against the picture: each tree's foot, how high it reaches and how far out from its foot
        public float[] low, high, wide;
        public Vector3[] cardFeet;            // the picture cards (Views): four corners each
        public Vector2[] cardCorner, cardBelow;
        public Vector4[] card;
        public Color32[] cardTint;
        public int[] cardTriangles;
        public int Count => where != null ? where.Length : 0;
    }

    RunTrees(int quality, Material atlas, bool shadows)
    {
        material = atlas;
        this.shadows = shadows;
        TvShape[] near = TvWorldBuilder.TreeShapes(quality, true), far = TvWorldBuilder.TreeShapes(quality, false);
        nearCount = near.Length;
        farCount = far.Length;
        Measure(near, ref nearSize);
        Measure(far, ref farSize);
        nearMeshes = Copies(near, "Tree");
        farMeshes = Copies(far, "Tree far", Plain);
        TvShape[] mid = quality >= 2 ? TvWorldBuilder.TreeShapes(1, true) : null;
        midMeshes = mid != null && mid.Length == near.Length ? Copies(mid, "Tree mid") : nearMeshes;
        nearLists = Lists(nearMeshes.Length);
        farLists = Lists(farMeshes.Length);
        distantMeshes = Copies(Array.ConvertAll(far, s => TvPlainer.Thin(s, 3, TvAtlas.IsPlant)), "Tree distant", Plain);
        distantLists = Lists(distantMeshes.Length);
        midLists = Lists(nearMeshes.Length);
        shadowNear = Lists(nearCount);
        shadowFar = Lists(farCount);
    }

    // Each shape's lowest and highest corner and how far out it reaches
    Vector3[] nearSize, farSize;

    static void Measure(TvShape[] shapes, ref Vector3[] sizes)
    {
        sizes = new Vector3[shapes.Length];
        for (int s = 0; s < shapes.Length; s++)
        {
            float[] p = shapes[s].positions;
            float low = 0f, high = 1f, wide = 0f;
            for (int i = 0; i + 2 < p.Length; i += 3)
            {
                low = Mathf.Min(low, p[i + 1]);
                high = Mathf.Max(high, p[i + 1]);
                wide = Mathf.Max(wide, p[i] * p[i] + p[i + 2] * p[i + 2]);
            }
            sizes[s] = new Vector3(low, high, Mathf.Sqrt(wide));
        }
    }

    static List<Matrix4x4>[] Lists(int n)
    {
        var lists = new List<Matrix4x4>[n];
        for (int i = 0; i < n; i++) lists[i] = new List<Matrix4x4>();
        return lists;
    }

    // Null when this computer can't draw copies (the race then builds the tree meshes as before)
    public static RunTrees Create(int quality, Material atlas, bool shadows, Light sun)
    {
        if (!SystemInfo.supportsInstancing || atlas == null) return null;
        try
        {
            atlas.enableInstancing = true;
            var trees = new RunTrees(quality, atlas, shadows);
            // The pictures are off for now (2026-11-26, Anders on Fossum: with them nothing showed far away and the
            // trees popped up close by): the far shapes, with their crowns, go all the way out to the fog
            if (!UsePictures) return trees;
            try { trees.Bake(quality, sun); }
            catch (Exception e)
            {
                Debug.LogWarning("RunTrees: no pictures for the far trees (" + e.Message + "); far shapes all the way out");
                trees.impostorMaterial = null;
            }
            return trees;
        }
        catch (Exception e)
        {
            Debug.LogWarning("RunTrees: the trees are built as meshes (" + e.Message + ")");
            return null;
        }
    }

    Mesh[] Copies(TvShape[] shapes, string name, float[] tints = null)
    {
        tints ??= ShadeTint;
        int shades = tints.Length;
        var meshes = new Mesh[shapes.Length * shades];
        for (int s = 0; s < shapes.Length; s++)
        {
            for (int k = 0; k < shades; k++)
            {
                var m = new TvMesh { name = name + " " + s + "." + k };
                // Each shade its own moss and lichen and bark start (TreeLife) from a place of its own
                m.Add(shapes[s], 0f, 0f, 0f, 1f, 1f, 1f, 0f, tints[k], 0f, 0f, 37.3f * k + 5.1f + s * 3.7f, 11.9f * k + 2.3f + s * 1.3f);
                Mesh mesh = TvWorldView.ToMesh(m);
                mesh.name = m.name;
                mesh.UploadMeshData(true);
                meshes[s * shades + k] = mesh;
            }
        }
        return meshes;
    }

    public void Destroy()
    {
        foreach (Mesh m in nearMeshes) if (m != null) UnityEngine.Object.Destroy(m);
        foreach (Mesh m in farMeshes) if (m != null) UnityEngine.Object.Destroy(m);
        foreach (Mesh m in distantMeshes) if (m != null) UnityEngine.Object.Destroy(m);
        if (midMeshes != nearMeshes) foreach (Mesh m in midMeshes) if (m != null) UnityEngine.Object.Destroy(m);
        if (impostorMaterial != null) UnityEngine.Object.Destroy(impostorMaterial);
        foreach (Material m in new[] { nearMat, midMat, farMat, distantMat }) if (m != null) UnityEngine.Object.Destroy(m);
        if (impostorTexture != null) UnityEngine.Object.Destroy(impostorTexture);
    }

    public void SetFog(float start, float end)
    {
        SyncMaterials();
        if (impostorMaterial == null) return;
        impostorMaterial.SetFloat("_FogStart", start);
        impostorMaterial.SetFloat("_FogEnd", end);
    }

    // ---- The pictures of the far trees, taken when the race loads ----

    void Bake(int quality, Light sun)
    {
        Shader shader = Resources.Load<Shader>("Shaders/TvImpostor");
        if (shader == null) shader = Shader.Find("O-Manager/TvImpostor");
        if (shader == null || !shader.isSupported) throw new Exception("no impostor shader");
        TvShape[] near = TvWorldBuilder.TreeShapes(quality, true);
        int rows = farCount;
        cardW = new float[rows];
        cardH = new float[rows];
        cardBelow = new float[rows];
        int width = Views * TileW, height = rows * TileH;
        var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Tree pictures", antiAliasing = 1 };
        rt.Create();
        var camGo = new GameObject("Tree picture camera");
        var treeGo = new GameObject("Tree for its picture") { layer = BakeLayer };
        Camera cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true;
        cam.cullingMask = 1 << BakeLayer;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Key;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.useOcclusionCulling = false;
        cam.nearClipPlane = 1f;
        cam.farClipPlane = 300f;
        cam.targetTexture = rt;
        var filter = treeGo.AddComponent<MeshFilter>();
        var renderer = treeGo.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        Vector3 spot = new Vector3(0f, 20000f, 0f);
        treeGo.transform.position = spot;

        // No fog, no wind and no relief in the picture (the fog is added where the card stands)
        float fogStart = material.GetFloat("_FogStart"), fogEnd = material.GetFloat("_FogEnd"), wind = material.GetFloat("_Wind");
        float bumpFar = material.HasProperty("_BumpFar") ? material.GetFloat("_BumpFar") : 0f;
        material.SetFloat("_FogStart", 1e6f);
        material.SetFloat("_FogEnd", 2e6f);
        material.SetFloat("_Wind", 0f);
        if (material.HasProperty("_BumpFar")) material.SetFloat("_BumpFar", 0f);
        // The pictures are taken by day, also in a night race (Night-O): TvImpostor darkens them where they stand
        float night = NightLight.Saved();
        NightLight.Pause();
        Vector4 mist = Shader.GetGlobalVector(RunWorld.MistId);
        Shader.SetGlobalVector(RunWorld.MistId, Vector4.zero);
        var made = new List<Mesh>();
        try
        {
            for (int r = 0; r < rows; r++)
            {
                TvShape shape = near[Mathf.Clamp(TvWorldBuilder.NearOf(quality, r), 0, near.Length - 1)];
                var m = new TvMesh { name = "Picture tree" };
                m.Add(shape, 0f, 0f, 0f, 1f, 1f, 1f, 0f, 1f, 0f, 0f, 21.7f + r, 8.3f + r);
                Mesh mesh = TvWorldView.ToMesh(m);
                made.Add(mesh);
                filter.sharedMesh = mesh;
                // The picture holds the whole tree: as high as the tree, half as wide (the tile is 1 x 2)
                float minY = float.MaxValue, maxY = float.MinValue, reach = 0f;
                float[] p = shape.positions;
                for (int i = 0; i + 2 < p.Length; i += 3)
                {
                    minY = Math.Min(minY, p[i + 1]);
                    maxY = Math.Max(maxY, p[i + 1]);
                    reach = Math.Max(reach, Math.Max(Math.Abs(p[i]), Math.Abs(p[i + 2])));
                }
                if (minY > maxY) { minY = 0f; maxY = 1f; }
                float half = Math.Max((maxY - minY) * 0.5f, reach * 2f) * 1.04f;
                cardH[r] = half * 2f;
                cardW[r] = half * 2f * TileW / TileH;
                cardBelow[r] = -minY;
                Vector3 middle = spot + new Vector3(0f, minY + half, 0f);
                cam.orthographicSize = half;
                for (int k = 0; k < Views; k++)
                {
                    float a = k * 2f * Mathf.PI / Views;
                    cam.transform.position = middle + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 120f;
                    cam.transform.LookAt(middle, Vector3.up);
                    cam.rect = new Rect(k / (float)Views, r / (float)rows, 1f / Views, 1f / rows);
                    cam.Render();
                }
            }

            RenderTexture before = RenderTexture.active;
            RenderTexture.active = rt;
            impostorTexture = new Texture2D(width, height, TextureFormat.RGBA32, true, false) { name = "Tree pictures", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            impostorTexture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            RenderTexture.active = before;
            Color32[] px = impostorTexture.GetPixels32();
            CutOut(px, width, height);
            impostorTexture.SetPixels32(px);
            impostorTexture.Apply(true, true);
        }
        finally
        {
            NightLight.Restore(night);
            Shader.SetGlobalVector(RunWorld.MistId, mist);
            material.SetFloat("_FogStart", fogStart);
            material.SetFloat("_FogEnd", fogEnd);
            material.SetFloat("_Wind", wind);
            if (material.HasProperty("_BumpFar")) material.SetFloat("_BumpFar", bumpFar);
            UnityEngine.Object.Destroy(camGo);
            UnityEngine.Object.Destroy(treeGo);
            foreach (Mesh m in made) UnityEngine.Object.Destroy(m);
            rt.Release();
            UnityEngine.Object.Destroy(rt);
        }
        impostorMaterial = new Material(shader) { name = "Tree pictures" };
        impostorMaterial.mainTexture = impostorTexture;
        impostorMaterial.SetFloat("_Views", Views);
        impostorMaterial.SetFloat("_Rows", rows);
        impostorMaterial.SetFloat("_Cutoff", 0.45f);
        impostorMaterial.SetFloat("_FogStart", fogStart);
        impostorMaterial.SetFloat("_FogEnd", fogEnd);
    }

    // The background colour becomes see-through; the colours next to the tree are spread into it, so the smaller
    // pictures far away (mipmaps) don't get a pink edge
    static void CutOut(Color32[] px, int w, int h)
    {
        var solid = new bool[px.Length];
        for (int i = 0; i < px.Length; i++)
        {
            Color32 c = px[i];
            solid[i] = !(c.r == Key.r && c.g == Key.g && c.b == Key.b);
            px[i].a = solid[i] ? (byte)255 : (byte)0;
        }
        var filled = (bool[])solid.Clone();
        for (int pass = 0; pass < 6; pass++)
        {
            var next = (bool[])filled.Clone();
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (filled[i]) continue;
                    int r = 0, g = 0, b = 0, n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= h) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= w) continue;
                            int j = yy * w + xx;
                            if (!filled[j]) continue;
                            r += px[j].r; g += px[j].g; b += px[j].b; n++;
                        }
                    }
                    if (n == 0) continue;
                    px[i].r = (byte)(r / n); px[i].g = (byte)(g / n); px[i].b = (byte)(b / n);
                    next[i] = true;
                }
            }
            filled = next;
        }
        for (int i = 0; i < px.Length; i++)
            if (!filled[i]) { px[i].r = 58; px[i].g = 72; px[i].b = 46; }
    }

    // ---- A piece's trees (background thread) ----

    // offset: where the piece's own (0, 0, 0) is in the run world
    public Set Prepare(List<float> records, Vector3 offset)
    {
        int size = TvWorld.RecordSize;
        int count = records.Count / size;
        var set = new Set { near = new int[count], far = new int[count], where = new Matrix4x4[count], low = new float[count], high = new float[count], wide = new float[count] };
        bool cards = cardH != null;
        if (cards)
        {
            set.cardFeet = new Vector3[count * 4];
            set.cardCorner = new Vector2[count * 4];
            set.cardBelow = new Vector2[count * 4];
            set.card = new Vector4[count * 4];
            set.cardTint = new Color32[count * 4];
            set.cardTriangles = new int[count * 6];
        }
        for (int t = 0; t < count; t++)
        {
            int o = t * size;
            int nearShape = (int)records[o], farShape = (int)records[o + 1];
            float x = records[o + 2], y = records[o + 3], z = records[o + 4], s = records[o + 5], sy = records[o + 6], yaw = records[o + 7];
            float tint = records[o + 8], tx = records[o + 9], tz = records[o + 10];
            // A shade near the tree's own (a little of where it stands mixed in, so neighbours differ)
            float wx = x + offset.x, wz = z + offset.z;
            int hash = (int)((uint)(Mathf.FloorToInt(wx * 3.1f) * 73856093 ^ Mathf.FloorToInt(wz * 2.7f) * 19349663) % 1000u);
            int shade = Mathf.Clamp(Mathf.RoundToInt((tint - 0.82f) / 0.30f * (Shades - 1) + (hash / 1000f - 0.5f) * 1.2f), 0, Shades - 1);
            set.near[t] = nearShape >= 0 && nearShape < nearCount ? nearShape * Shades + shade : -1;
            set.far[t] = farShape >= 0 && farShape < farCount ? farShape : -1;
            float c = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
            var m = new Matrix4x4();
            // the shape scaled, leaning (tilt), turned and moved, as TvMesh.Add does it
            m.m00 = s * c; m.m10 = 0f; m.m20 = -s * sn;
            m.m01 = (tx * c + tz * sn) * sy; m.m11 = sy; m.m21 = (-tx * sn + tz * c) * sy;
            float sz = s * (1f + ShadeTint[shade] * TintStretch);
            m.m02 = sz * sn; m.m12 = 0f; m.m22 = sz * c;
            m.m03 = offset.x + x; m.m13 = offset.y + y; m.m23 = offset.z + z;
            m.m33 = 1f;
            set.where[t] = m;
            Vector3 a = nearShape >= 0 && nearShape < nearCount ? nearSize[nearShape] : Vector3.zero;
            Vector3 f = farShape >= 0 && farShape < farCount ? farSize[farShape] : Vector3.zero;
            float top = Mathf.Max(a.y, f.y) * sy;
            set.low[t] = m.m13 + Mathf.Min(a.x, f.x) * sy;
            set.high[t] = m.m13 + top;
            set.wide[t] = Mathf.Max(a.z, f.z) * s + (Mathf.Abs(tx) + Mathf.Abs(tz)) * top + 0.3f;
            if (!cards) continue;
            int row = farShape >= 0 && farShape < farCount ? farShape : 0;
            float w = cardW[row] * s, h = cardH[row] * sy, below = cardBelow[row] * sy;
            byte tb = (byte)Mathf.Clamp(Mathf.RoundToInt(tint / 1.25f * 255f), 0, 255);
            for (int k = 0; k < 4; k++)
            {
                int v = t * 4 + k;
                set.cardFeet[v] = new Vector3(x, y, z);
                set.cardCorner[v] = new Vector2(k == 1 || k == 2 ? 1f : 0f, k >= 2 ? 1f : 0f);
                set.card[v] = new Vector4(w, h, row, yaw);
                set.cardBelow[v] = new Vector2(below, 0f);
                set.cardTint[v] = new Color32(tb, tb, tb, 255);
            }
            int q = t * 6, b = t * 4;
            set.cardTriangles[q] = b; set.cardTriangles[q + 1] = b + 2; set.cardTriangles[q + 2] = b + 1;
            set.cardTriangles[q + 3] = b; set.cardTriangles[q + 4] = b + 3; set.cardTriangles[q + 5] = b + 2;
        }
        return set;
    }

    // The picture cards of a piece as one mesh (main thread); null when there are none
    public Mesh CardMesh(Set set, float size)
    {
        if (set == null || set.cardFeet == null || set.cardFeet.Length == 0 || impostorMaterial == null) return null;
        var mesh = new Mesh { name = "Tree pictures" };
        if (set.cardFeet.Length > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(set.cardFeet);
        mesh.SetUVs(0, set.cardCorner);
        mesh.SetUVs(1, set.card);
        mesh.SetUVs(2, set.cardBelow);
        mesh.SetColors(set.cardTint);
        mesh.SetTriangles(set.cardTriangles, 0, false);
        // The corners all stand at the trees' feet; the cards reach out and up from there
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (Vector3 v in set.cardFeet) { lo = Mathf.Min(lo, v.y); hi = Mathf.Max(hi, v.y); }
        mesh.bounds = new Bounds(new Vector3(0f, (lo + hi) * 0.5f + 12f, 0f), new Vector3(size + 24f, hi - lo + 60f, size + 24f));
        mesh.UploadMeshData(true);
        return mesh;
    }

    // ---- Every frame ----
    //
    // 2026-11-26 (Anders: Fossum still lagged, even on Low, and the leaves popped a step away):
    //  - only the trees inside the picture are drawn (each tree tested against the camera's view, RunView), plus, as shadows only,
    //    the close ones just outside it whose shadows may fall into the picture; before, every tree all round the runner
    //    out to the shadow distance (114 m on Ultra) was drawn, with its shadows;
    //  - no pops between the levels: over a few metres before each change both levels are drawn, each on its share of
    //    the pixels by the tree's distance (the _TvLod dither in TvAtlasLit), so a tree turns into the next level
    //    gradually as the runner comes nearer or goes away;
    //  - tree shadows only to 50 m (70 on Ultra).

    public void Clear()
    {
        foreach (List<Matrix4x4> l in nearLists) l.Clear();
        foreach (List<Matrix4x4> l in farLists) l.Clear();
        foreach (List<Matrix4x4> l in distantLists) l.Clear();
        foreach (List<Matrix4x4> l in midLists) l.Clear();
        if (!standing) ClearShade();
    }

    // The reaches of the levels, in metres from the runner (RunWorld sets them for its quality)
    public float fullReach = 30f, nearReach = 96f, shadowReach = 60f;
    // Far trees thinned out: all up to farThinStart, the share farThinShare of them from farThinEnd on (0: off).
    // Which tree stays is its own number from where it stands (Rank, the same in TvAtlasLit), so every player sees
    // the same trees and each fades out on its share of the pixels instead of popping.
    public float farThinStart, farThinEnd, farThinShare;

    // The tree's own number 0..1 from where it stands (as TvAtlasLit's TvRank)
    public static float Rank(float x, float z)
    {
        float px = Frac(x * 0.1031f), py = Frac(z * 0.1031f), pz = Frac(x * 0.0973f);
        float dot = px * (py + 33.33f) + py * (pz + 33.33f) + pz * (px + 33.33f);
        px += dot; py += dot; pz += dot;
        return Frac((px + py) * pz);
    }

    static float Frac(float v) => v - Mathf.Floor(v);

    // False when a far tree this far out is past its share (well past: the shader fades the ones near it)
    bool FarKept(float x, float z, float d2)
    {
        if (farThinShare <= 0f || farThinShare >= 1f) return true;
        if (d2 <= farThinStart * farThinStart) return true;
        float d = Mathf.Sqrt(d2);
        float share = Mathf.Lerp(1f, farThinShare, Mathf.Clamp01((d - farThinStart) / Mathf.Max(1f, farThinEnd - farThinStart)));
        return Rank(x, z) < share + 0.13f;
    }
    // From here out the plainest trees (RunWorld sets it for its quality; a change over distantBand metres before it)
    public float distantReach = 1e6f;
    const float distantBand = 20f;
    // How many metres before each change both levels are drawn (RunWorld sets them for its quality: longer on Ultra)
    public float fullBand = 5f, nearBand = 12f;
    bool HasMid => midMeshes != nearMeshes;

    // How many trees were drawn at each level in the last frame (for the RunPerf line)
    int countFull, countMid, countFar, countDistant, countShadow;
    public string Stats => "trees drawn: full " + countFull + ", plainer " + countMid + ", far " + countFar + ", distant " + countDistant + ", shadows " + countShadow;

    // The lists hold a little while the runner moves on (RunView.Same), so each level starts and ends this much wider;
    // the shader counts from the runner's place in this very frame
    const float Ahead = 0.7f;
    // From here out a tree's shadow is the far shape's
    const float PlainShadow = 24f;

    // A piece's trees, each at the level its own distance from the runner (px, pz in the run world's space) gives.
    // farOnly: the whole piece is well past the near distance (no need to look at each tree's distance).
    public void Add(Set set, bool farOnly, float px, float pz, Matrix4x4 toWorld, bool moved, RunView view)
    {
        if (set == null) return;
        Matrix4x4[] where = set.where;
        bool mid = HasMid;
        // Without a plainer level (Low, Medium) the trees go straight from the full shapes to the far ones
        float fullIn = mid ? fullReach - fullBand : fullReach >= nearReach ? nearReach - nearBand : fullReach;
        float full2 = Square(fullReach + Ahead), fullIn2 = Square(fullIn - Ahead), straight2 = fullReach * fullReach;
        float near2 = Square(nearReach + Ahead), nearIn2 = Square(nearReach - nearBand - Ahead);
        float farOut2 = Square(distantReach + Ahead), distantIn2 = Square(distantReach - distantBand - Ahead);
        float shadow2 = shadows && !standing ? shadowReach * shadowReach : -1f;
        for (int t = 0; t < where.Length; t++)
        {
            float x = where[t].m03, z = where[t].m23, low = set.low[t], high = set.high[t], wide = set.wide[t];
            bool seen = view.Sees(x, low, high, z, wide);
            if (!seen && farOnly) continue;
            float dx = x - px, dz = z - pz, d2 = dx * dx + dz * dz;
            int ni = set.near[t], fi = set.far[t];
            // A tree outside the picture can still throw its shadow into it
            if (d2 < shadow2 && ni >= 0 && (seen || view.SeesShadow(x, low, high, z, wide)))
            {
                List<Matrix4x4> l = fi >= 0 && d2 > PlainShadow * PlainShadow ? shadowFar[fi] : shadowNear[ni / Shades];
                l.Add(moved ? toWorld * where[t] : where[t]);
            }
            if (!seen) continue;
            Matrix4x4 m = moved ? toWorld * where[t] : where[t];
            if (farOnly)
            {
                if (fi >= 0 && FarKept(m.m03, m.m23, d2)) AddFar(fi, d2, m);
                continue;
            }
            if (d2 < near2 && ni >= 0)
            {
                if (mid)
                {
                    if (d2 < full2) nearLists[ni].Add(m);
                    if (d2 >= fullIn2) midLists[ni].Add(m);
                }
                else if (d2 < straight2) nearLists[ni].Add(m);
                else midLists[ni].Add(m);
            }
            if (d2 >= nearIn2 && fi >= 0 && FarKept(m.m03, m.m23, d2)) AddFar(fi, d2, m);
        }

        void AddFar(int fi, float d2, in Matrix4x4 m)
        {
            if (d2 < farOut2) farLists[fi].Add(m);
            if (d2 >= distantIn2) distantLists[fi].Add(m);
        }
    }

    static float Square(float v) => v > 0f ? v * v : 0f;

    // ---- The shadows, when what stands still has a shadow map of its own (RunShade) ----
    public bool standing;

    public void ClearShade()
    {
        foreach (List<Matrix4x4> l in shadowNear) l.Clear();
        foreach (List<Matrix4x4> l in shadowFar) l.Clear();
    }

    // A piece's trees whose shadows can be seen; at: the runner's eyes, in the scene
    public void Shade(Set set, RunShade shade, Vector3 at, Matrix4x4 toWorld, bool moved)
    {
        Matrix4x4[] where = set.where;
        const float Fine = PlainShadow + 6f;
        for (int t = 0; t < where.Length; t++)
        {
            int ni = set.near[t], fi = set.far[t];
            if (ni < 0) continue;
            Matrix4x4 m = moved ? toWorld * where[t] : where[t];
            float high = (set.high[t] - set.low[t]) * 0.5f;
            var middle = new Vector3(m.m03, m.m13 + set.high[t] - where[t].m13 - high, m.m23);
            if (!shade.Holds(middle, high + set.wide[t])) continue;
            float dx = m.m03 - at.x, dz = m.m23 - at.z;
            (fi >= 0 && dx * dx + dz * dz > Fine * Fine ? shadowFar[fi] : shadowNear[ni / Shades]).Add(m);
        }
    }

    public void GiveShade(RunShade shade)
    {
        for (int i = 0; i < shadowNear.Length; i++) shade.Copies(midMeshes[i * Shades], shadowNear[i]);
        for (int i = 0; i < shadowFar.Length; i++) shade.Copies(farMeshes[i], shadowFar[i]);
    }

    static readonly int LodId = Shader.PropertyToID("_TvLod"), LodCenterId = Shader.PropertyToID("_TvLodCenter"), FarThinId = Shader.PropertyToID("_TvFarThin"),
        WindId = Shader.PropertyToID("_Wind"), TintId = Shader.PropertyToID("_TvTint");
    // One copy of the trees' material per level, each with its own _TvLod (2026-11-26: a property block per draw made
    // the graphics card switch state for every draw, 600-800 "set-pass" a frame instead of 50-140)
    Material nearMat, midMat, farMat, distantMat;

    // The copies take the trees' material's settings again (fog, wind, bark): after it changed
    public void SyncMaterials()
    {
        if (nearMat == null)
        {
            nearMat = new Material(material) { name = "Trees near" };
            midMat = new Material(material) { name = "Trees plainer" };
            farMat = new Material(material) { name = "Trees far" };
            distantMat = new Material(material) { name = "Trees distant" };
        }
        foreach (Material m in new[] { nearMat, midMat, farMat, distantMat })
        {
            m.CopyPropertiesFromMaterial(material);
            m.enableInstancing = true;
        }
        // Nearest first (TvWorldView.NearFirst); the copying above takes the source's place in the queue along
        nearMat.renderQueue = TvWorldView.NearFirst;
        midMat.renderQueue = TvWorldView.MidTrees;
        farMat.renderQueue = distantMat.renderQueue = TvWorldView.FarTrees;
        // The wind moves a leaf two centimetres: nothing to see out there, and a third of the work for each corner
        farMat.SetFloat(WindId, 0f);
        distantMat.SetFloat(WindId, 0f);
        farMat.SetFloat(TintId, 1f);
        distantMat.SetFloat(TintId, 1f);
    }

    // around: the runner's place in the middle (the levels' distances are counted from it)
    public void Draw(Bounds around)
    {
        if (nearMat == null) SyncMaterials();
        bool mid = HasMid, straight = !mid && fullReach >= nearReach;
        // x: where it starts (0: from the runner), y: over how many metres before that it comes in; z, w: where it ends
        // and over how many metres before that it goes
        nearMat.SetVector(LodId, mid ? new Vector4(0f, 1f, fullReach, fullBand) : straight ? new Vector4(0f, 1f, nearReach, nearBand) : Vector4.zero);
        midMat.SetVector(LodId, new Vector4(mid ? fullReach : 0f, fullBand, nearReach, nearBand));
        farMat.SetVector(LodId, new Vector4(nearReach, nearBand, distantReach, distantBand));
        distantMat.SetVector(LodId, new Vector4(distantReach, distantBand, 0f, 1f));
        var thin = new Vector4(farThinStart, farThinEnd, farThinShare, farThinShare > 0f && farThinShare < 1f ? 1f : 0f);
        farMat.SetVector(FarThinId, thin);
        distantMat.SetVector(FarThinId, thin);
        Shader.SetGlobalVector(LodCenterId, new Vector4(around.center.x, around.center.z, 0f, 0f));
        var plain = new RenderParams(nearMat)
        {
            worldBounds = around,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = shadows,
            lightProbeUsage = LightProbeUsage.Off,
            reflectionProbeUsage = ReflectionProbeUsage.Off,
            motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
        };
        countFull = DrawAll(plain, nearMeshes, nearLists);
        plain.material = midMat;
        countMid = DrawAll(plain, midMeshes, midLists);
        plain.material = farMat;
        countFar = DrawAll(plain, farMeshes, farLists);
        plain.material = distantMat;
        countDistant = DrawAll(plain, distantMeshes, distantLists);
        countShadow = 0;
        if (!shadows || standing) return;
        plain.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        plain.material = material;
        countShadow = DrawAll(plain, midMeshes, shadowNear, Shades) + DrawAll(plain, farMeshes, shadowFar);
    }

    // step: how many meshes there are for each list (the first of them is drawn)
    static int DrawAll(RenderParams rp, Mesh[] meshes, List<Matrix4x4>[] lists, int step = 1)
    {
        const int Batch = 1023;
        int count = 0;
        for (int i = 0; i * step < meshes.Length && i < lists.Length; i++)
        {
            List<Matrix4x4> l = lists[i];
            if (l.Count == 0 || meshes[i * step] == null) continue;
            count += l.Count;
            for (int start = 0; start < l.Count; start += Batch)
                Graphics.RenderMeshInstanced(rp, meshes[i * step], 0, l, Math.Min(Batch, l.Count - start), start);
        }
        return count;
    }
}
