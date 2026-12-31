using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

// The 3D world of one TV control in the scene: the meshes TvWorldBuilder made, a sun, a camera that draws into a
// texture (shown by TvViewer) and the stick figures of the runners. The world is put far away from the 2D map
// (Origin), and only one is kept at a time. The sun and its shadows are switched on only while the TV camera draws, so
// the rest of the game looks as before; the light, the tone and the fog are worked out in the shader (TvVertexLit).
public class TvWorldView : MonoBehaviour
{
    // Every world gets a place of its own, far from the map and from the other worlds
    static readonly Vector3 Origin = new Vector3(4000f, 0f, 0f);
    const float Apart = 1000f;
    const int Places = 12;
    static int nextPlace;
    static readonly Color Sky = new Color32(0xc7, 0xd6, 0xda, 255);

    public CoursePoint control;
    public string mapId;
    public TvWorld world;
    public TvWorldData.Data data;       // the map it is made from (TvSounds: the ground and the water)
    public IEnumerable<TvStickFigure> Figures => figures.Values;
    public Camera cam;
    // About how much the world's meshes take on the graphics card, so TvDirector knows how many it can keep
    public long GpuBytes { get; private set; }
    Light sun;
    RenderTexture texture;
    readonly List<Material> materials = new List<Material>();
    readonly List<Mesh> meshes = new List<Mesh>();

    // ---- Camera ----
    Vector3 lookAt;
    float tvFov = 34f;
    Vector3 camShift;
    bool hadSubject;
    // Free camera (only in the course builder's View): turns round a point
    Vector3 orbitTarget;
    float yaw, pitch = 18f, distance = 14f;

    // A new shot: the camera goes straight to the first runner
    public void NewShot()
    {
        hadSubject = false;
        camShift = Vector3.zero;
    }

    static Shader shader;
    static Texture2D grain;

    // Fine light and dark grains for the ground, the same every time
    public static Texture2D Grain()
    {
        if (grain != null) return grain;
        const int Size = 128;
        var random = new System.Random(7);
        var pixels = new Color32[Size * Size];
        for (int i = 0; i < pixels.Length; i++)
        {
            byte v = (byte)(200 + random.Next(55));
            pixels[i] = new Color32(v, v, v, 255);
        }
        grain = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "TV ground grain", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        grain.SetPixels32(pixels);
        grain.Apply(true, true);
        return grain;
    }

    // The material of the trees, stones, houses and everything else: their colours with the surface grain on them (the
    // shader works the grain out from the place)
    public static Material NewObjectMaterial(float strength = 0.85f)
    {
        Material m = NewMaterial(Color.white);
        m.SetFloat("_Surface", strength);
        return m;
    }

    static Shader atlasShader;
    static Texture2D atlas, floor;

    // The material of the trees, plants and litter with bark, needles and leaves (TvAtlasLit, TV/TvFlora.cs)
    public static Material NewAtlasMaterial()
    {
        TvNoiseTexture.Ensure();
        TvPeopleMaterial.Ensure();      // (the town's benches are built with people on them, on background threads)
        if (atlasShader == null) atlasShader = Resources.Load<Shader>("Shaders/TvAtlasLit");
        if (atlasShader == null) atlasShader = Shader.Find("O-Manager/TvAtlasLit");
        if (atlas == null) atlas = Resources.Load<Texture2D>("Textures/TvForestAtlas");
        var material = new Material(atlasShader != null ? atlasShader : Shader.Find("Legacy Shaders/Transparent/Cutout/Diffuse"));
        material.mainTexture = atlas;
        if (ForestFloor() != null) material.SetTexture("_FloorTex", ForestFloor());     // (the moss on the stones)
        material.SetFloat("_Tiles", TvAtlas.PerSide);
        material.SetFloat("_Pad", TvAtlas.Padding);
        material.SetFloat("_Cutoff", 0.5f);
        return material;
    }

    static Shader waterShader;

    // The material of the water: lakes, streams that run down their slope, the pools of the bogs (2026-12-23, TvWater)
    public static Material NewWaterMaterial()
    {
        TvNoiseTexture.Ensure();
        if (waterShader == null) waterShader = Resources.Load<Shader>("Shaders/TvWater");
        if (waterShader == null) waterShader = Shader.Find("O-Manager/TvWater");
        var material = new Material(waterShader != null ? waterShader : Shader.Find("Legacy Shaders/Transparent/Diffuse"));
        material.renderQueue = AfterGround;
        return material;
    }

    public static bool IsWater(MeshArrays source) => source.name.StartsWith("Water", StringComparison.Ordinal);

    static Shader townShader;
    static Texture2D townAtlas, townSigns;

    // The material of a town's houses (2026-12-22, TvTownLit): the windows and doors are drawn on the walls by the shader
    public static Material NewTownMaterial()
    {
        TvNoiseTexture.Ensure();
        if (townShader == null) townShader = Resources.Load<Shader>("Shaders/TvTownLit");
        if (townShader == null) townShader = Shader.Find("O-Manager/TvTownLit");
        if (townAtlas == null) townAtlas = Resources.Load<Texture2D>("Textures/TvTownAtlas");
        var material = new Material(townShader != null ? townShader : Shader.Find("Legacy Shaders/Diffuse"));
        material.mainTexture = townAtlas;
        if (townSigns == null) townSigns = Resources.Load<Texture2D>("Textures/TvTownSigns");
        material.SetTexture("_Signs", townSigns);
        material.SetFloat("_Tiles", TvTownAtlas.PerSide);
        material.SetFloat("_Pad", TvTownAtlas.Padding);
        return material;
    }

    // A town's streets: pavements along the houses, kerbs, patches and manholes, or setts all over (TvVertexLit _Paving)
    public static void TownPaving(Material material, bool cobbles)
    {
        if (townAtlas == null) townAtlas = Resources.Load<Texture2D>("Textures/TvTownAtlas");
        if (townAtlas == null) return;
        material.SetTexture("_PaveTex", townAtlas);
        material.SetFloat("_Paving", cobbles ? 2f : 1f);
    }

    // The meshes that wear it
    public static bool IsTown(MeshArrays source) => source.HasUvs && IsTownName(source.name);

    public static bool IsTownName(string name) => name.StartsWith("Town houses", StringComparison.Ordinal) || name.StartsWith("Town gardens", StringComparison.Ordinal) || name.StartsWith("Town bridges", StringComparison.Ordinal) || name.StartsWith("Town cabins", StringComparison.Ordinal);

    static Texture2D sharpBark;

    // The bark pictures at twice the size (2026-11-25, Anders: up close the trees looked pixly; Docs/forest_atlas.py
    // --hd), for High and Ultra; Low and Medium never load it, so it costs them no memory
    public static void SharpBark(Material material, bool on)
    {
        if (on && sharpBark == null) sharpBark = Resources.Load<Texture2D>("Textures/TvBarkHD");
        on = on && sharpBark != null;
        if (on) material.SetTexture("_BarkHD", sharpBark);
        material.SetFloat("_BarkHDOn", on ? 1f : 0f);
    }

    // The forest floor's moss, needles and twigs, multiplied on the ground's colour (repeats every 2.5 m)
    public static Texture2D ForestFloor()
    {
        if (floor == null) floor = Resources.Load<Texture2D>("Textures/TvForestFloor");
        return floor;
    }

    // The ground is drawn after the trees and the undergrowth (AlphaTest, 2450): what they cover is then never worked out
    // (2026-12-23, measured: 5 to 27 % fewer pixels shaded in all). Still among the solid things (under 2500).
    public const int AfterPlants = 2460;
    // The water lies on the ground's picture and lets its shallow bottom through (still among the solid things, up to
    // 2500, so the sun's shadows fall on it)
    public const int AfterGround = 2465;
    // The rest of what the atlas draws, nearest first for the same reason: the trees close by, the undergrowth, the trees
    // further out (2026-12-23, measured in six forests: 2.4 pixels shaded for each one shown, against 4.4 in the worst order)
    public const int NearFirst = 2448, NearPlants = 2452, MidTrees = 2454, FarTrees = 2456;

    // The ground's material: its colours, the fine grain, and (forest = 1, a town's lawns less) the forest floor
    public static Material NewGroundMaterial(float forestFloor)
    {
        Material m = NewMaterial(Color.white);
        m.SetTexture("_DetailTex", Grain());
        m.SetFloat("_Detail", 1f);
        Texture2D f = ForestFloor();
        if (f != null && forestFloor > 0f)
        {
            m.SetTexture("_FloorTex", f);
            m.SetFloat("_Floor", forestFloor);
        }
        m.renderQueue = AfterPlants;
        return m;
    }

    public static Material NewMaterial(Color color)
    {
        TvNoiseTexture.Ensure();
        if (shader == null) shader = Resources.Load<Shader>("Shaders/TvVertexLit");
        if (shader == null) shader = Shader.Find("O-Manager/TvVertexLit");
        var material = new Material(shader != null ? shader : Shader.Find("Diffuse"));
        material.color = color;
        return material;
    }

    public static Mesh ToMesh(TvShape shape, string name)
    {
        var m = new TvMesh { name = name };
        m.Add(shape, 0f, 0f, 0f, 1f, 1f, 1f, 0f);
        return ToMesh(m);
    }

    public static Mesh ToMesh(TvMesh source)
    {
        var arrays = new MeshArrays(source);
        Mesh mesh = ToMesh(arrays);
        arrays.Release();
        return mesh;
    }

    // A corner as the graphics card gets it: all of it side by side, so a mesh is handed over in one copy
    // (2026-11-26, Anders on Fossum Ultra: one undergrowth mesh of a million corners cost 200 ms with the corners,
    // normals, colours and pictures set one after another)
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct PlainCorner { public Vector3 p; public PackedNormal n; public Color32 c; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct TexturedCorner { public Vector3 p; public PackedNormal n; public Color32 c; public Vector2 uv; public ushort tile, rank; }

    // 2026-12-22: 20 and 32 bytes a corner instead of 28 and 44, a third less to keep and to read for every triangle.
    // The normal in three signed bytes; the atlas tile with its fraction (TreeLife, StoneLife) and the rank
    // (TvMesh.ranks, -1 .. 1) in 16 bits each, unpacked in TvAtlasLit's tvVert.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct PackedNormal
    {
        public sbyte x, y, z, w;

        public PackedNormal(float nx, float ny, float nz)
        {
            x = Pack(nx);
            y = Pack(ny);
            z = Pack(nz);
            w = 0;
        }

        static sbyte Pack(float v) => (sbyte)(v >= 1f ? 127f : v <= -1f ? -127f : v * 127f + (v < 0f ? -0.5f : 0.5f));
    }

    const float TileRange = 128f;   // (tiles -1 .. 126; the same in TvAtlasLit)
    static ushort PackTile(float tile) => (ushort)(Mathf.Clamp01((tile + 1f) / TileRange) * 65535f + 0.5f);
    static ushort PackRank(float rank) => (ushort)(Mathf.Clamp01((rank + 1f) * 0.5f) * 65535f + 0.5f);
    public static int CornerBytes(bool textured) => textured ? 32 : 20;

    static readonly VertexAttributeDescriptor[] PlainLayout =
    {
        new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
        new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
    };

    static readonly VertexAttributeDescriptor[] TexturedLayout =
    {
        new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
        new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.UNorm16, 2),
    };

    // A mesh's corners as Unity wants them. Made on a background thread, so the main thread only hands them over.
    public class MeshArrays
    {
        public string name;
        public bool castShadows;
        public byte group;          // TvMesh.group: the run-yourself world draws some only near or only far
        public int count;           // corners
        public int indexCount;      // the arrays below come from a pool (ArrayPool) and may be longer than needed
        public PlainCorner[] plain; // plain coloured meshes
        public TexturedCorner[] textured;   // textured meshes (TvAtlas): u, v and the atlas tile too
        public ushort[] small;      // the triangles, when the mesh has at most 65 535 corners
        public int[] big;           // else
        public Bounds bounds;       // worked out here, on the background thread, so the main thread need not
        public RunHides.Tops tops;  // how high it reaches, square by square (Measure)
        public Mesh mesh;           // the run-yourself world makes the mesh ahead, one a frame (RunWorld.HandOver)

        public bool HasUvs { get; private set; }
        readonly bool town;         // the town atlas's numbers (TvTownAtlas), not the forest atlas's
        public int IndexCount => indexCount;

        // The arrays back to the pool, once the mesh is made from them (2026-11-26, Anders on Fossum Ultra: the
        // garbage of the pieces' corners stopped the game for 40-170 ms now and then)
        public void Release()
        {
            if (plain != null) System.Buffers.ArrayPool<PlainCorner>.Shared.Return(plain);
            if (textured != null) System.Buffers.ArrayPool<TexturedCorner>.Shared.Return(textured);
            if (small != null) System.Buffers.ArrayPool<ushort>.Shared.Return(small);
            if (big != null) System.Buffers.ArrayPool<int>.Shared.Return(big);
            plain = null;
            textured = null;
            small = null;
            big = null;
        }

        MeshArrays(TvMesh source, int corners)
        {
            name = source.name;
            castShadows = source.castShadows;
            group = source.group;
            count = corners;
            if (source.uvs.Count > 0)
            {
                source.PadUvs(source.VertexCount);
                textured = System.Buffers.ArrayPool<TexturedCorner>.Shared.Rent(Math.Max(1, corners));
                HasUvs = true;
                town = IsTown(this);
            }
            else plain = System.Buffers.ArrayPool<PlainCorner>.Shared.Rent(Math.Max(1, corners));
        }

        public MeshArrays(TvMesh source) : this(source, source.VertexCount)
        {
            // The corners in the order the triangles use them, so the graphics card reads them one after another
            List<int> t = source.triangles;
            indexCount = t.Count;
            int[] place = System.Buffers.ArrayPool<int>.Shared.Rent(Math.Max(1, count));
            Array.Clear(place, 0, count);
            bool few = count <= 65535;
            if (few) small = System.Buffers.ArrayPool<ushort>.Shared.Rent(Math.Max(1, indexCount));
            else big = System.Buffers.ArrayPool<int>.Shared.Rent(Math.Max(1, indexCount));
            int used = 0;
            for (int i = 0; i < indexCount; i++)
            {
                int v = t[i];
                if (place[v] == 0)
                {
                    Put(source, v, used);
                    place[v] = ++used;
                }
                if (few) small[i] = (ushort)(place[v] - 1); else big[i] = place[v] - 1;
            }
            System.Buffers.ArrayPool<int>.Shared.Return(place);
            count = used;
            Bound();
        }

        void Put(TvMesh s, int from, int to)
        {
            List<float> p = s.positions, n = s.normals;
            List<byte> c = s.colors;
            int a = from * 3;
            var pos = new Vector3(p[a], p[a + 1], p[a + 2]);
            var nor = new PackedNormal(n[a], n[a + 1], n[a + 2]);
            var col = new Color32(c[a], c[a + 1], c[a + 2], 255);
            if (textured != null)
            {
                List<float> u = s.uvs;
                float rank = s.ranks != null && from < s.ranks.Count ? s.ranks[from] : 0f;
                textured[to] = new TexturedCorner { p = pos, n = nor, c = col, uv = new Vector2(u[a], u[a + 1]), tile = town ? TvTownAtlas.Pack(u[a + 2]) : PackTile(u[a + 2]), rank = town ? TvTownAtlas.PackMeasure(rank) : PackRank(rank) };
            }
            else
            {
                // (a plain mesh's ranks go in the corner's alpha: the paving's distance to the houses)
                if (s.ranks != null && from < s.ranks.Count) col.a = (byte)Mathf.Clamp(Mathf.RoundToInt(s.ranks[from] * 255f), 0, 255);
                plain[to] = new PlainCorner { p = pos, n = nor, c = col };
            }
        }

        void Bound()
        {
            if (count == 0) return;
            Vector3 lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            for (int i = 0; i < count; i++)
            {
                Vector3 v = textured != null ? textured[i].p : plain[i].p;
                lo = Vector3.Min(lo, v);
                hi = Vector3.Max(hi, v);
            }
            bounds.SetMinMax(lo, hi);
        }

        // For what the houses hide from the runner (RunHides); before the arrays go back to the pool
        public void Measure()
        {
            if (count == 0) return;
            Vector3 lo = bounds.min, hi = bounds.max;
            tops = RunHides.Measure(indexCount / 3, k => small != null ? small[k] : big[k],
                v => { Vector3 c = textured != null ? textured[v].p : plain[v].p; return (c.x, c.y, c.z); }, lo.x, lo.z, hi.x, hi.z);
        }

        // The working arrays of Split: as long as the whole mesh (a million corners and more for a piece's undergrowth),
        // longer than the shared pool keeps (2^20), so they had to be made new each time: a pool of its own for them
        // (2026-11-26, Anders on Fossum Ultra: tens of MB of garbage in one go)
        static readonly System.Buffers.ArrayPool<int> SplitPool = System.Buffers.ArrayPool<int>.Create(1 << 24, 6);

        // A big mesh cut into parts the graphics card gets one at a time (2026-11-26, Anders on Fossum Ultra: a piece's
        // undergrowth of a million corners stopped the game for 100-200 ms): each triangle to the square (tiles x
        // tiles over 2 x radius) its middle is in, and a square with more than maxCorners corners into several parts.
        // The graphics card also skips each square outside the picture. Every triangle is kept as it was.
        public static List<MeshArrays> Split(TvMesh source, float radius, int tiles, int maxCorners)
        {
            var list = new List<MeshArrays>();
            int vc = source.VertexCount;
            if (vc == 0) return list;
            if (tiles <= 1 && vc <= maxCorners)
            {
                list.Add(new MeshArrays(source));
                return list;
            }
            if (tiles < 1) tiles = 1;
            List<float> p = source.positions;
            List<int> t = source.triangles;
            float size = 2f * radius / tiles;
            // Which square each triangle goes to, counted first so each square's list is made at its size
            int triCount = t.Count / 3;
            var pool = SplitPool;
            int[] tileOf = pool.Rent(Math.Max(1, triCount));
            var perTile = new int[tiles * tiles];
            for (int k = 0; k < triCount; k++)
            {
                int a = t[k * 3] * 3, b = t[k * 3 + 1] * 3, d = t[k * 3 + 2] * 3;
                float x = (p[a] + p[b] + p[d]) / 3f, z = (p[a + 2] + p[b + 2] + p[d + 2]) / 3f;
                int ti = (int)((x + radius) / size), tj = (int)((z + radius) / size);
                ti = ti < 0 ? 0 : ti >= tiles ? tiles - 1 : ti;
                tj = tj < 0 ? 0 : tj >= tiles ? tiles - 1 : tj;
                tileOf[k] = tj * tiles + ti;
                perTile[tileOf[k]]++;
            }
            var byTile = new int[tiles * tiles][];
            var fill = new int[tiles * tiles];
            for (int k = 0; k < byTile.Length; k++) if (perTile[k] > 0) byTile[k] = pool.Rent(perTile[k]);
            for (int k = 0; k < triCount; k++) byTile[tileOf[k]][fill[tileOf[k]]++] = k;
            int[] stamp = pool.Rent(vc);   // which part the corner was last counted or copied for
            Array.Clear(stamp, 0, vc);
            int[] remap = pool.Rent(vc);
            int part = 0;
            for (int tile = 0; tile < byTile.Length; tile++)
            {
                int[] tris = byTile[tile];
                if (tris == null) continue;
                int trisLength = perTile[tile];
                int first = 0;
                while (first < trisLength)
                {
                    // How many triangles fit in this part
                    part++;
                    int corners = 0, last = first;
                    while (last < trisLength)
                    {
                        int fresh = 0;
                        for (int c = 0; c < 3; c++) if (stamp[t[tris[last] * 3 + c]] != part) fresh++;
                        if (corners + fresh > maxCorners && last > first) break;
                        for (int c = 0; c < 3; c++)
                        {
                            int v = t[tris[last] * 3 + c];
                            if (stamp[v] != part) { stamp[v] = part; corners++; }
                        }
                        last++;
                    }
                    // The part itself
                    part++;
                    var m = new MeshArrays(source, corners);
                    int n = 0, ic = (last - first) * 3;
                    m.indexCount = ic;
                    if (corners <= 65535) m.small = System.Buffers.ArrayPool<ushort>.Shared.Rent(ic);
                    else m.big = System.Buffers.ArrayPool<int>.Shared.Rent(ic);
                    int w = 0;
                    for (int k = first; k < last; k++)
                        for (int c = 0; c < 3; c++)
                        {
                            int v = t[tris[k] * 3 + c];
                            if (stamp[v] != part)
                            {
                                stamp[v] = part;
                                remap[v] = n;
                                m.Put(source, v, n);
                                n++;
                            }
                            if (m.small != null) m.small[w++] = (ushort)remap[v]; else m.big[w++] = remap[v];
                        }
                    m.Bound();
                    list.Add(m);
                    first = last;
                }
            }
            pool.Return(tileOf);
            pool.Return(stamp);
            pool.Return(remap);
            foreach (int[] tris in byTile) if (tris != null) pool.Return(tris);
            return list;
        }
    }

    public static Mesh ToMesh(MeshArrays source)
    {
        // 2026-11-26 (a big piece of undergrowth cost 120-200 ms here on Fossum): the corners go over in one copy, no
        // checking of the corners and no bounds worked out on the main thread (both are known to be right: the bounds
        // come from the background)
        const MeshUpdateFlags Quick = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds
                                      | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;
        var mesh = new Mesh { name = source.name };
        int n = source.count, ic = source.IndexCount;
        if (n == 0 || ic == 0) return mesh;
        if (source.textured != null)
        {
            mesh.SetVertexBufferParams(n, TexturedLayout);
            mesh.SetVertexBufferData(source.textured, 0, 0, n, 0, Quick);
        }
        else
        {
            mesh.SetVertexBufferParams(n, PlainLayout);
            mesh.SetVertexBufferData(source.plain, 0, 0, n, 0, Quick);
        }
        if (source.small != null)
        {
            mesh.SetIndexBufferParams(ic, IndexFormat.UInt16);
            mesh.SetIndexBufferData(source.small, 0, 0, ic, Quick);
        }
        else
        {
            mesh.SetIndexBufferParams(ic, IndexFormat.UInt32);
            mesh.SetIndexBufferData(source.big, 0, 0, ic, Quick);
        }
        mesh.subMeshCount = 1;
        mesh.SetSubMesh(0, new SubMeshDescriptor(0, ic) { bounds = source.bounds, firstVertex = 0, vertexCount = n }, Quick);
        mesh.bounds = source.bounds;
        return mesh;
    }

    // Builds the world of a control. The heavy part runs on a background thread; returns null when the map has none.
    public static async Task<TvWorldView> Create(MapDefinition map, CoursePoint control, bool start = false, float camDirX = 0f, float camDirZ = 0f,
                                                  float legDirX = 0f, float legDirZ = 0f)
    {
        // A sprint map is a town (2026-11-20, Anders: TV controls in relays on sprint maps)
        TvWorldData.Data data = await TvWorldData.LoadAsync(map, map != null && map.IsSprint);
        if (data == null) return null;
        // The same ground, edge lines and town rules as the run-yourself world (RunGround.cs), so an update there reaches the TV too
        try { data = await RunGround.LoadAsync(map, data); }
        catch (Exception e) { Debug.LogWarning("TvWorldView: ground: " + e); }
        var input = new TvWorldInput
        {
            town = data.town,
            // The bridges of the course being run, when this is its map
            courseBridges = CourseLoader.LoadedMap == map && CourseLoader.Loaded != null ? TvCourseBridges.Make(data.layer, data.town, ForbiddenAreas.BridgeLines(CourseLoader.Loaded.forbidden)) : null,
            passable = map != null && map.IsSprint ? RunGround.Passable(map) : null,
            layer = data.layer,
            heights = data.heights,
            look = data.look,
            centerE = control.e,
            centerN = control.n,
            radius = 110f,
            seed = 1,
            // The TV pictures are made as on High, or Ultra when the player chose it for "Run it yourself"
            quality = Math.Max(2, (int)RunSettings.Level),
            start = start,
            camDirX = camDirX,
            camDirZ = camDirZ,
            legDirX = legDirX,
            legDirZ = legDirZ
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // The world and the meshes' corners are made in the background; the race goes on meanwhile
        List<MeshArrays> arrays = null;
        TvPeopleMaterial.Ensure();
        TvWorld world = await Task.Run(() =>
        {
            TvWorld w = TvWorldBuilder.Build(input);
            arrays = new List<MeshArrays>(w.meshes.Count);
            foreach (TvMesh m in w.meshes)
            {
                TvMeshOrder.Reorder(m);
                arrays.Add(new MeshArrays(m));
            }
            return w;
        });
        long built = watch.ElapsedMilliseconds;
        var go = new GameObject("TV world");
        go.transform.position = Origin + new Vector3(nextPlace * Apart, 0f, 0f);
        nextPlace = (nextPlace + 1) % Places;
        TvWorldView view = go.AddComponent<TvWorldView>();
        view.control = control;
        view.mapId = map.id;
        view.world = world;
        view.data = data;
        view.Make();
        long bytes = 0;
        foreach (MeshArrays m in arrays) bytes += (long)m.count * CornerBytes(m.HasUvs) + (long)m.IndexCount * (m.count <= 65535 ? 2 : 4);
        view.GpuBytes = bytes;
        // The meshes go to the graphics card a few at a time, a little every frame, so the race never stops for it
        var frame = System.Diagnostics.Stopwatch.StartNew();
        long onMain = 0;
        foreach (MeshArrays m in arrays)
        {
            if (view == null) return null;   // the race ended meanwhile
            if (frame.ElapsedMilliseconds >= 4)
            {
                onMain += frame.ElapsedMilliseconds;
                await Task.Yield();          // the rest next frame
                if (view == null) return null;
                frame.Restart();
            }
            view.AddMesh(m);
        }
        onMain += frame.ElapsedMilliseconds;
        world.meshes.Clear();                // the plain copies are not needed any more
        Debug.Log($"TvWorldView: built the world at ({control.e:0}, {control.n:0}) on {map.id} in {built} ms (+ {onMain} ms meshes over {watch.ElapsedMilliseconds - built} ms): "
                  + $"{world.vertices} corners in {arrays.Count} tiles, {world.trees} trees, {world.rocks} stones, {world.tufts} tufts");
        return view;
    }

    Transform drawn;            // the meshes; switched off while this world is not on TV
    Material plainMaterial, groundMaterial, atlasMaterial, townMaterial, waterMaterial;

    void AddMesh(MeshArrays source)
    {
        Mesh mesh = ToMesh(source);
        source.Release();
        mesh.UploadMeshData(true);   // the graphics card has it now; no copy kept in memory
        meshes.Add(mesh);
        var go = new GameObject(source.name);
        go.transform.SetParent(drawn, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = IsTown(source) ? townMaterial : source.HasUvs ? atlasMaterial : source.name.StartsWith("Ground", StringComparison.Ordinal) ? groundMaterial : IsWater(source) ? waterMaterial : plainMaterial;
        r.shadowCastingMode = source.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        r.receiveShadows = true;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    void Make()
    {
        plainMaterial = NewObjectMaterial();
        materials.Add(plainMaterial);
        // The ground has a fine grain, so it does not look painted
        groundMaterial = NewGroundMaterial(1f);
        materials.Add(groundMaterial);
        atlasMaterial = NewAtlasMaterial();
        materials.Add(atlasMaterial);
        townMaterial = NewTownMaterial();
        materials.Add(townMaterial);
        waterMaterial = NewWaterMaterial();
        materials.Add(waterMaterial);
        drawn = new GameObject("Meshes").transform;
        drawn.SetParent(transform, false);
        drawn.gameObject.SetActive(false);   // until it is on TV

        // The sun in the south-east, a little low, as in the look test
        sun = new GameObject("TV sun").AddComponent<Light>();
        sun.transform.SetParent(transform, false);
        sun.type = LightType.Directional;
        sun.color = new Color32(0xff, 0xf1, 0xd6, 255);
        sun.intensity = 3f;   // the strongest light, so it is the one the shader gets; its colour is set in the shader
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 1f;
        sun.shadowBias = 0.05f;
        sun.shadowNormalBias = 0.4f;
        sun.transform.rotation = Quaternion.LookRotation(-new Vector3(55f, 70f, -48f).normalized);
        sun.enabled = false;

        cam = new GameObject("TV camera").AddComponent<Camera>();
        cam.transform.SetParent(transform, false);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Sky;
        cam.nearClipPlane = 0.2f;
        cam.farClipPlane = 420f;
        cam.fieldOfView = tvFov;
        cam.depth = -50;
        cam.allowHDR = false;
        cam.allowMSAA = true;
        cam.renderingPath = RenderingPath.Forward;
        cam.enabled = false;

        float y = world.HeightAt(world.camX, world.camZ) + 1.7f;
        cam.transform.localPosition = new Vector3(world.camX, y, world.camZ);
        lookAt = new Vector3(world.flagX, world.HeightAt(world.flagX, world.flagZ) + 0.8f, world.flagZ);
        cam.transform.localRotation = Quaternion.LookRotation(lookAt - cam.transform.localPosition);

        Camera.onPreCull += BeforeDraw;
        Camera.onPostRender += AfterDraw;
    }

    // ---- Drawing into a texture ----

    // The texture the viewer shows, made to the size it needs
    public RenderTexture Texture(int width, int height)
    {
        width = Mathf.Max(64, width);
        height = Mathf.Max(64, height);
        if (texture == null || texture.width != width || texture.height != height)
        {
            if (texture != null)
            {
                cam.targetTexture = null;
                texture.Release();
                Destroy(texture);
            }
            int smoothing = RunSettings.Level <= RunSettings.Quality.Medium ? 2 : 4;
            texture = new RenderTexture(width, height, 24, RenderTextureFormat.Default) { name = "TV", antiAliasing = smoothing };
            cam.targetTexture = texture;
            cam.aspect = width / (float)height;
        }
        return texture;
    }

    // Only the world on TV is drawn; the others are switched off altogether, so no camera spends time on them
    public void SetDrawing(bool on)
    {
        if (cam != null && cam.enabled != on) cam.enabled = on;
        if (drawn != null && drawn.gameObject.activeSelf != on) drawn.gameObject.SetActive(on);
    }

    float savedShadowDistance;
    int savedCascades;
    ShadowQuality savedShadows;
    ShadowResolution savedResolution;
    ShadowProjection savedProjection;
    bool drawing;

    // The sun and good shadows only while the TV camera draws, so the rest of the game looks as before.
    // The light itself is worked out in the shader (TvVertexLit); the sun here gives its direction and the shadows.
    void BeforeDraw(Camera c)
    {
        if (c != cam || drawing) return;
        drawing = true;
        savedShadowDistance = QualitySettings.shadowDistance;
        savedShadows = QualitySettings.shadows;
        savedCascades = QualitySettings.shadowCascades;
        savedResolution = QualitySettings.shadowResolution;
        savedProjection = QualitySettings.shadowProjection;
        QualitySettings.shadowDistance = 80f;
        QualitySettings.shadows = ShadowQuality.All;
        // One shadow map read straight by the shaders (TvShadow.cginc); on Low and Medium graphics ("Run it yourself"
        // settings) a coarser one, for the map runs beside the TV (2026-11-29, Anders: the race lagged a little)
        RunWorld.SunShadowMap(sun, RunSettings.Level > RunSettings.Quality.Medium);
        QualitySettings.shadowProjection = ShadowProjection.StableFit;
        sun.enabled = true;
        NightBefore();
    }

    // ---- Night-O (2026-12-06): a night race on TV ----
    // Dark, no sun shadows; the light comes from the runners' headlamps and the town's street lamps. No floodlight
    // over the control (2026-12-06, Anders: it would show the runners where the control is). Only for this camera's
    // drawing (NightLight.Off after).
    bool nightDrawing;
    WindowLights windowLights;          // what falls out through the lit windows

    void NightBefore()
    {
        nightDrawing = ExtraModes.Night;
        cam.backgroundColor = nightDrawing ? NightLight.TvSky : Sky;
        sun.shadows = nightDrawing ? LightShadows.None : LightShadows.Soft;
        if (!nightDrawing) return;
        NightLight.Begin(cam.transform.position, 220f, NightLight.MaxLights, true);
        NightLight.NoLamp();
        List<float> lamps = world.lamps;
        if (lamps.Count >= 3)
        {
            var at = new List<Vector3>();
            for (int i = 0; i + 2 < lamps.Count; i += 3) at.Add(transform.TransformPoint(new Vector3(lamps[i], lamps[i + 1], lamps[i + 2])));
            NightLight.StreetLamps(this, 0, cam.transform.position, 220f, at);
        }
        windowLights ??= new WindowLights();
        windowLights.Show(0, transform.InverseTransformPoint(cam.transform.position), transform.position, (windows, walls) =>
        {
            windows.AddRange(world.windows);
            walls.AddRange(world.windowWalls);
        });
        foreach (TvStickFigure f in figures.Values)
        {
            if (f.Lamp == LampKind.None || f.Root == null || !f.Root.gameObject.activeInHierarchy) continue;
            NightLight.AddLamp(f.Shines, f.LampPosition, f.LampForward);
            f.FaceGlow(cam.transform.position);
        }
        NightLight.End();
    }

    void AfterDraw(Camera c)
    {
        if (c != cam || !drawing) return;
        drawing = false;
        sun.enabled = false;
        if (nightDrawing) NightLight.Off();
        nightDrawing = false;
        QualitySettings.shadowDistance = savedShadowDistance;
        QualitySettings.shadows = savedShadows;
        QualitySettings.shadowCascades = savedCascades;
        QualitySettings.shadowResolution = savedResolution;
        QualitySettings.shadowProjection = savedProjection;
    }

    void OnDestroy()
    {
        Camera.onPreCull -= BeforeDraw;
        Camera.onPostRender -= AfterDraw;
        if (drawing) AfterDraw(cam);
        windowLights?.Destroy();
        foreach (TvStickFigure f in figures.Values) f.Destroy();
        figures.Clear();
        figureRunner.Clear();
        if (texture != null)
        {
            texture.Release();
            Destroy(texture);
        }
        foreach (Mesh m in meshes) Destroy(m);
        foreach (Material m in materials) Destroy(m);
    }

    // ---- Runners ----

    public struct RunnerAt
    {
        public object key;
        public string label;
        public string runner;   // the runner card on this leg (a new figure, a man or a woman as the card, for every runner)
        public Color color;
        public float x, z;      // metres from the control, east and north
        public bool finishing;  // finished in the race already: runs the last metres to the finish unit on its own
        // The runner's own game punched this control (TvPunchLog number, 0 = not): only then does the figure go up to
        // the flag and punch. A runner passing by, heading elsewhere or still looking for it does not.
        public int punch;
    }

    readonly Dictionary<object, TvStickFigure> figures = new Dictionary<object, TvStickFigure>();
    readonly Dictionary<object, string> figureRunner = new Dictionary<object, string>();
    readonly HashSet<object> seen = new HashSet<object>();
    readonly List<object> gone = new List<object>();
    bool punching;
    // The runner's figure is in the picture and has not touched the punching unit yet: its split time waits for the punch
    // When the runner touched the punching unit on this pass (unscaled time), or -1
    public float PunchedAt(object key)
    {
        return figures.TryGetValue(key, out TvStickFigure figure) && figure.everPunched ? figure.punchedAt : -1f;
    }

    public bool PunchToCome(object key)
    {
        return world.hasUnit && figures.TryGetValue(key, out TvStickFigure figure) && !figure.everPunched;
    }

    // A runner is on its way to the flag or punching right now: the TV stays on it
    public bool Punching => punching;

    // The runners to show now; the ones not in the list are taken away. Returns the one nearest the control, if any.
    public Vector3? ShowRunners(List<RunnerAt> runners)
    {
        seen.Clear();
        punching = false;
        Vector3? nearest = null;
        float best = float.MaxValue;
        Vector3 unit = new Vector3(world.unitX, world.unitY, world.unitZ);
        foreach (RunnerAt r in runners)
        {
            seen.Add(r.key);
            // A relay team runs a new runner on every leg: a new figure when the runner changes (2026-11-29, Anders)
            string who = string.IsNullOrEmpty(r.runner) ? r.label ?? "" : r.runner;
            if (figures.TryGetValue(r.key, out TvStickFigure figure) && figureRunner.TryGetValue(r.key, out string was) && was != who)
            {
                figure.Destroy();
                figures.Remove(r.key);
                figure = null;
            }
            if (figure == null)
            {
                CardData card = string.IsNullOrEmpty(r.runner) ? null : RunnerCards.Find(r.runner);
                bool? female = card != null ? !card.man : (bool?)null;
                figure = new TvStickFigure(transform, r.label, r.color, (int)MondayRelay.Hash(who), female);
                if (ExtraModes.Night) figure.SetLamp(LampKind.Race);
                figures[r.key] = figure;
                figureRunner[r.key] = who;
                // Comes into the picture after its punch here, well away from the control: that punch is long done
                figure.shownPunch = TvPunchLog.DoneWhenSeenFirst(r.punch, Mathf.Sqrt(r.x * r.x + r.z * r.z));
            }
            figure.finishing = r.finishing;
            figure.realPunch = r.punch;
            ToThePunch(figure, r.x, r.z);
            // Round the trees and stones with room to spare, and smoothly: the runner swerves, it does not bump
            float px = figure.shownX, pz = figure.shownZ;
            world.PushOut(ref px, ref pz, 0.5f);
            float ease = figure.placed ? 0.18f : 1f;
            figure.swerveX = Mathf.Lerp(figure.swerveX, px - figure.shownX, ease);
            figure.swerveZ = Mathf.Lerp(figure.swerveZ, pz - figure.shownZ, ease);
            float x = figure.shownX + figure.swerveX, z = figure.shownZ + figure.swerveZ;
            world.PushOut(ref x, ref z, 0.2f);   // never inside anything
            if (figure.punch == 1 || (figure.punch == 2 && Time.unscaledTime - figure.punchedAt < 0.6f)) punching = true;
            float moved = 0f;
            if (figure.placed)
            {
                Vector3 step = new Vector3(x - figure.position.x, 0f, z - figure.position.z);
                moved = step.magnitude;
                if (moved > 20f) moved = 0f;   // a jump: no running
                else if (moved > 0.01f) figure.forward = Vector3.Slerp(figure.forward, step / moved, Mathf.Clamp01(moved * 1.5f)).normalized;
            }
            figure.placed = true;
            float toUnit = new Vector2(x - world.unitX, z - world.unitZ).magnitude;
            float near = world.hasUnit ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 2.8f, toUnit)) : 0f;
            // The lie of the ground ahead (steps, slopes, cliffs) and the fallen trunks to jump
            float dt = Time.unscaledDeltaTime, rise = 0f;
            if (figure.placed)
            {
                Vector3 f = figure.forward;
                rise = (world.HeightAt(x + f.x * 0.6f, z + f.z * 0.6f) - world.HeightAt(x - f.x * 0.6f, z - f.z * 0.6f)) / 1.2f;
            }
            figure.slope = Mathf.Lerp(figure.slope, rise, Mathf.Clamp01(dt * 8f));
            float hurdle = 0f;
            float jump = figure.Pace > 1f && near < 0.5f ? world.Hurdle(x, z, out hurdle) : 0f;
            figure.hop = Mathf.Lerp(figure.hop, jump, Mathf.Clamp01(dt * 18f));
            if (jump > 0f) figure.hopHeight = hurdle;
            figure.Pose(x, world.HeightAt(x, z), z, moved, unit, near, dt, figure.slope, figure.hop, figure.hopHeight);
            figure.SetVisible(!WalkedOff(figure));
            if (Leaving(figure)) continue;   // the camera lets it walk out of the picture
            float d = x * x + z * z;
            if (d < best)
            {
                best = d;
                nearest = figure.position + Vector3.up * 1.1f;
            }
        }
        gone.Clear();
        foreach (object key in figures.Keys) if (!seen.Contains(key)) gone.Add(key);
        foreach (object key in gone)
        {
            figures[key].Destroy();
            figures.Remove(key);
            figureRunner.Remove(key);
        }
        return nearest;
    }

    // The route a runner really runs may cut the corner at a control, or pass some metres from it. On TV every runner
    // leaves its route for the last metres, goes up to the flag, punches and runs back onto its route. Only what is
    // shown changes; the race is as it was. The figure moves as far as the runner really moved, a little more to catch up.
    void ToThePunch(TvStickFigure f, float x, float z)
    {
        float moved = 0f;
        if (f.tracked)
        {
            float mx = x - f.realX, mz = z - f.realZ;
            moved = Mathf.Sqrt(mx * mx + mz * mz);
            if (moved > 20f)
            {
                // A jump (a new leg): start again
                moved = 0f;
                f.punch = 0;
                f.punched = false;
                f.everPunched = false;
                f.nearest = float.MaxValue;
                f.shownX = x;
                f.shownZ = z;
            }
            else if (moved > 0.001f)
            {
                f.headX = Mathf.Lerp(f.headX, mx / moved, 0.3f);
                f.headZ = Mathf.Lerp(f.headZ, mz / moved, 0.3f);
            }
        }
        else
        {
            f.shownX = x;
            f.shownZ = z;
        }
        f.tracked = true;
        f.realX = x;
        f.realZ = z;
        if (!world.hasUnit)
        {
            FollowAtRunningPace(f, x, z);
            return;
        }
        float ux = world.unitX - x, uz = world.unitZ - z, toUnit = Mathf.Sqrt(ux * ux + uz * uz);
        // Far behind the real runner on the way to or from the flag: no way of its own to catch up (2026-11-30, Anders:
        // it came in from the other side and cut across, which does not fit the GPS). The picture jumps to where the
        // runner really is, even if that means missing the punch.
        // Only once it has punched: on the way in it always goes to the flag and punches (2026-11-30, Anders: other
        // players' runners sometimes ran past without punching)
        if (f.punch == 2 && !f.finishing)
        {
            float bx = x - f.shownX, bz = z - f.shownZ;
            // (a runner whose route passes some metres off the flag is apart from its figure by that much at the punch)
            if (bx * bx + bz * bz > PunchGapJump * PunchGapJump)
            {
                f.shownX = x;
                f.shownZ = z;
                f.punch = 0;
                f.punched = true;
                f.nearest = toUnit;
            }
        }
        if (f.punch == 0)
        {
            FollowAtRunningPace(f, x, z);
            if (f.punched)
            {
                // Gone well away: ready for the next time it comes. Until then it does not punch again,
                // however it turns on its way out.
                if (toUnit > 45f) { f.punched = false; f.nearest = float.MaxValue; }
            }
            if (toUnit < f.nearest) f.nearest = toUnit;
            // Up to the flag only when the runner's own game has punched this control (2026-12-04, Anders: other
            // players' runners ran past; never from being near it, never the wrong control, not while still looking
            // for it). A finisher runs in to the finish unit.
            if (TvPunchLog.GoPunch(f.realPunch, f.shownPunch, f.finishing, f.punched))
            {
                f.punch = 1;
                if (f.realPunch != 0) f.shownPunch = f.realPunch;
                f.nearest = toUnit;
            }
            if (toUnit > 45f && !f.punched) f.nearest = float.MaxValue;
        }
        if (f.punch == 1)
        {
            // To the punching unit, stopping an arm's length from it
            float sx = f.shownX - world.unitX, sz = f.shownZ - world.unitZ, s = Mathf.Sqrt(sx * sx + sz * sz);
            if (s < 0.01f) { sx = 1f; sz = 0f; s = 1f; }
            Vector2 stand = new Vector2(world.unitX + sx / s * 0.55f, world.unitZ + sz / s * 0.55f);
            // A little quicker than the runner really moves, and more so once the runner is on its way out again
            bool leaving = toUnit > f.nearest + 1f;
            if (toUnit < f.nearest) f.nearest = toUnit;
            // A runner who has finished in the race runs the last metres on its own, at running pace
            // On the way in: as fast as the real runner, so they get to the control together (no waiting at the flag).
            // A runner whose route passes some metres off gets a little quicker, and catches up once it is leaving.
            float toStand = (new Vector2(f.shownX, f.shownZ) - stand).magnitude;
            float keepUp = Mathf.Clamp(toStand / Mathf.Max(toUnit - 0.55f, 0.3f), 0.85f, 1.35f);
            float step = f.finishing ? Mathf.Max(moved, Time.unscaledDeltaTime * 5f) : Mathf.Min(moved * (leaving ? 1.9f : keepUp), MaxStep * 1.9f);
            Vector2 at = Vector2.MoveTowards(new Vector2(f.shownX, f.shownZ), stand, step);
            f.shownX = at.x;
            f.shownZ = at.y;
            if ((at - stand).sqrMagnitude < 0.01f)
            {
                f.punch = 2;
                f.punched = true;
                f.everPunched = true;
                f.punchedAt = Time.unscaledTime;
            }
            else if (toUnit > 60f) { f.punch = 2; f.punched = true; }   // the runner is far away by now: give up
        }
        else if (f.punch == 2)
        {
            // A touch of the unit, then back onto the route
            if (f.finishing) { WalkOff(f); return; }   // a finisher gets its breath back and walks away
            float since = Time.unscaledTime - f.punchedAt;
            if (since < 0.25f) return;
            // The figure often gets to the flag before the real runner does (it goes a little quicker). It must not
            // then back off towards the real runner and come past the flag again: it waits at the flag until the real
            // runner has passed the control and is on its way out, then catches up from behind, aiming a little ahead
            // along the runner's way so it never turns back.
            if (toUnit < f.nearest) f.nearest = toUnit;
            float rx = x - f.shownX, rz = z - f.shownZ, gap = Mathf.Sqrt(rx * rx + rz * rz);
            bool leaving = toUnit > f.nearest + 0.5f;
            bool ahead = rx * f.headX + rz * f.headZ > 0f;
            if (!(leaving && ahead) && since < 4f) return;
            float lead = Mathf.Min(3f, gap);
            Vector2 aim = new Vector2(x + f.headX * lead, z + f.headZ * lead);
            Vector2 at = Vector2.MoveTowards(new Vector2(f.shownX, f.shownZ), aim, Mathf.Min(moved, MaxStep) * 1.6f + 0.002f);
            f.shownX = at.x;
            f.shownZ = at.y;
            if ((at - new Vector2(x, z)).sqrMagnitude < 0.02f) f.punch = 0;
        }
    }

    // The fastest a figure is shown running on TV, in metres per real second: a fast runner's pace times the TV speed.
    // A runner is moved on its own player's computer; when that game has not slowed down to the TV pace yet (the
    // shot came a moment later there, or the game was busy), the runner raced across the picture (2026-11-30, Anders:
    // "sometimes the runner runs crazy fast on the TV camera"). The figure keeps to running pace; when the real runner
    // gets more than a few metres ahead it jumps to where the runner really is instead of taking a way of its own
    // to catch up (Anders: jump into the picture where he really is).
    // 2026-11-30 (Anders: still too fast at the start of a shot; lock it to the TV pace): a fast forest pace
    const float FastestRunning = 5.5f;
    const float JumpWhenBehind = 8f;
    const float PunchGapJump = 15f;
    static float MaxStep => FastestRunning * Mathf.Max(0.5f, HostSettings.TvSpeed) * Time.unscaledDeltaTime;

    static void FollowAtRunningPace(TvStickFigure f, float x, float z)
    {
        float dx = x - f.shownX, dz = z - f.shownZ, gap = Mathf.Sqrt(dx * dx + dz * dz);
        float max = MaxStep;
        if (gap > JumpWhenBehind || gap <= max)
        {
            f.shownX = x;
            f.shownZ = z;
            return;
        }
        f.shownX += dx / gap * max;
        f.shownZ += dz / gap * max;
    }

    // After the finish punch: bent over getting the breath back, then a slow walk sideways and away from the camera,
    // out of the picture, and gone after a few seconds
    const float BreathFrom = 0.3f, WalkFrom = 1.8f, GoneAt = 6f;
    void WalkOff(TvStickFigure f)
    {
        float since = Time.unscaledTime - f.punchedAt, dt = Time.unscaledDeltaTime;
        if (since < WalkFrom)
        {
            f.tired = Mathf.MoveTowards(f.tired, since > BreathFrom ? 1f : 0f, dt * 2.5f);
            return;
        }
        if (f.leaveX == 0f && f.leaveZ == 0f)
        {
            // Across the camera's view, on the side the runner was going anyway, and a little away from the camera
            float cx = world.unitX - world.camX, cz = world.unitZ - world.camZ, c = Mathf.Sqrt(cx * cx + cz * cz);
            if (c < 0.01f) { cx = 1f; cz = 0f; c = 1f; }
            cx /= c; cz /= c;
            float px = -cz, pz = cx;
            if (px * f.headX + pz * f.headZ < 0f) { px = -px; pz = -pz; }
            float lx = px * 0.8f + cx * 0.6f, lz = pz * 0.8f + cz * 0.6f, l = Mathf.Sqrt(lx * lx + lz * lz);
            f.leaveX = lx / l;
            f.leaveZ = lz / l;
        }
        f.tired = Mathf.MoveTowards(f.tired, 0f, dt * 1.5f);
        f.walk = Mathf.MoveTowards(f.walk, 1f, dt * 1.5f);
        float speed = 1.3f * f.walk;
        f.shownX += f.leaveX * speed * dt;
        f.shownZ += f.leaveZ * speed * dt;
    }

    // Gone off after the finish: not shown, and the camera does not follow it
    static bool WalkedOff(TvStickFigure f) => f.finishing && f.punch == 2 && f.everPunched && Time.unscaledTime - f.punchedAt > GoneAt;
    static bool Leaving(TvStickFigure f) => f.finishing && f.punch == 2 && f.everPunched && Time.unscaledTime - f.punchedAt > WalkFrom;

    // ---- The camera ----

    // The TV camera stands still and turns after the runner nearest the control, zooming in on runners far away
    public void TvShot(Vector3? subject, float dt)
    {
        Vector3 flag = new Vector3(world.flagX, world.HeightAt(world.flagX, world.flagZ) + 0.8f, world.flagZ);
        Vector3 position = new Vector3(world.camX, world.HeightAt(world.camX, world.camZ) + 1.7f, world.camZ);
        // The camera is always on a runner: it starts on the runner, and when the runner is gone it stays where it
        // was looking and does not swing back to the empty control
        Vector3 target = hadSubject || subject.HasValue ? lookAt : flag;
        float fov = hadSubject ? tvFov : 38f;
        bool cut = subject.HasValue && !hadSubject;
        hadSubject |= subject.HasValue;
        if (subject.HasValue)
        {
            float d = Vector3.Distance(position, subject.Value);
            // The runner in the middle of the picture, a little towards the control when it is near the camera
            target = Vector3.Lerp(flag, subject.Value, d < 8f ? 0.8f : 1f);
            // The whole runner in the picture, with some room round it
            fov = Mathf.Clamp(Mathf.Atan2(3.4f, d) * 2f * Mathf.Rad2Deg, 13f, 58f);
            // A runner coming straight at the camera: the camera steps aside, so nobody runs through it
            Vector3 away = position - subject.Value;
            away.y = 0f;
            float gap = away.magnitude;
            const float Room = 4.5f;
            Vector3 aside = Vector3.zero;
            if (gap < Room)
            {
                Vector3 side = Vector3.Cross(Vector3.up, flag - position).normalized;
                if (Vector3.Dot(side, away) < 0f) side = -side;
                aside = (gap > 0.05f ? Vector3.Lerp(away / gap, side, 0.6f).normalized : side) * (Room - gap);
            }
            camShift = Vector3.Lerp(camShift, aside, 1f - Mathf.Exp(-dt * 6f));
        }
        else camShift = Vector3.Lerp(camShift, Vector3.zero, 1f - Mathf.Exp(-dt * 2f));
        position += camShift;
        position.y = world.HeightAt(position.x, position.z) + 1.7f;
        // Follows quickly, so the runner is never out of the picture, but not so stiffly that it looks unnatural.
        // A new subject far from the old one is cut to and not panned to.
        float k = 1f - Mathf.Exp(-dt * 14f);
        if (cut || (target - lookAt).sqrMagnitude > 20f * 20f) k = 1f;
        lookAt = Vector3.Lerp(lookAt, target, k);
        tvFov = cut ? fov : Mathf.Lerp(tvFov, fov, 1f - Mathf.Exp(-dt * 5f));
        cam.transform.localPosition = position;
        cam.transform.localRotation = Quaternion.LookRotation(lookAt - position);
        cam.fieldOfView = tvFov;
    }

    // The free camera: drag turns it round the point it looks at, the wheel goes nearer, WASD and right-drag move
    // move: how far to move the point, as a share of the distance to it (x right, y forward)
    public void FreeCamera(Vector2 turn, Vector2 move, float zoom)
    {
        yaw += turn.x * 0.25f;
        pitch = Mathf.Clamp(pitch - turn.y * 0.25f, -5f, 80f);
        distance = Mathf.Clamp(distance * (1f - zoom * 0.12f), 2f, 160f);
        Quaternion heading = Quaternion.Euler(0f, yaw, 0f);
        Vector3 forward = heading * Vector3.forward, right = heading * Vector3.right;
        orbitTarget += (forward * move.y + right * move.x) * Mathf.Max(2f, distance);
        float limit = world.radius - 5f;
        orbitTarget.x = Mathf.Clamp(orbitTarget.x, -limit, limit);
        orbitTarget.z = Mathf.Clamp(orbitTarget.z, -limit, limit);
        orbitTarget.y = world.HeightAt(orbitTarget.x, orbitTarget.z) + 0.8f;
        Vector3 position = orbitTarget + Quaternion.Euler(pitch, yaw, 0f) * new Vector3(0f, 0f, -distance);
        // Never under the ground
        float ground = world.HeightAt(position.x, position.z) + 0.4f;
        if (position.y < ground) position.y = ground;
        cam.transform.localPosition = position;
        cam.transform.localRotation = Quaternion.LookRotation(orbitTarget - position);
        cam.fieldOfView = 50f;
    }

    // The free camera starts where the TV camera is
    public void StartFreeCamera()
    {
        Vector3 position = cam.transform.localPosition;
        orbitTarget = lookAt;
        Vector3 back = position - orbitTarget;
        distance = Mathf.Max(2f, back.magnitude);
        yaw = Mathf.Atan2(-back.x, -back.z) * Mathf.Rad2Deg;
        pitch = Mathf.Asin(Mathf.Clamp(back.y / distance, -1f, 1f)) * Mathf.Rad2Deg;
    }
}
