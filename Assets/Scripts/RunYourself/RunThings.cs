using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// A sprint town's street things as copies of ready-made shapes (2026-11-26, Anders: the sprint lagged now and then,
// "make more copies, it works so well in the forest").
//
// Before, every 64 m piece of a town had its own "Town things" mesh: every lamp, bench, bin, parked car, bicycle, café
// table and street tree written out corner by corner, up to 48 000 corners a piece, tens of MB of arrays that became
// garbage once handed to the graphics card. Now each thing's shape is made once (when first seen), and a piece only
// says where each thing stands (TvWorld.thingRecords, eight numbers a thing); the graphics card draws the copies
// (instancing), like the trees (RunTrees) and the undergrowth (RunTufts). The things fade out on their share of the
// pixels towards the end of their reach (_TvLod), so nothing pops.
public class RunThings
{
    readonly Material source;
    Material shadowMaterial;
    readonly bool shadows;
    // Three levels, each with its meshes and its copies this frame by the shape's number (TvWorldBuilder.CopyShape,
    // CopyPlain): whole, plainer from PlainFrom on, plainest from FarFrom on (2026-12-23). They cross-fade over Band
    // metres. The shadows are drawn apart, with the plainer ones.
    const int Levels = 3;
    const float PlainFrom = 24f, FarFrom = 55f, Band = 9f;
    // The lists hold a little while the runner moves on (RunView.Same): each level reaches this much further
    const float Ahead = 0.7f;
    readonly List<Mesh>[] meshes = NewLists<Mesh>(Levels);
    readonly List<List<Matrix4x4>>[] lists = NewLists<List<Matrix4x4>>(Levels + 1);     // [Levels]: the shadows
    // One material for each stretch some level is seen over (a handful): a property block per draw would make the graphics
    // card change its settings for every draw
    readonly Dictionary<Vector4, Material> stretches = new Dictionary<Vector4, Material>();
    public float Further = 1f;      // zoomed in: each level goes so much further out (RunWorld.EaseZoom)
    float stretchReach = -1f;

    static List<T>[] NewLists<T>(int n)
    {
        var l = new List<T>[n];
        for (int i = 0; i < n; i++) l[i] = new List<T>();
        return l;
    }

    // What one piece's things are: for each shape number in it, where its copies stand
    public class Set
    {
        public int[] shapes;
        public Matrix4x4[][] where;
        public int count;
        public RunThings from;            // made for these copies (a set from before a change of graphics level is skipped)
    }

    RunThings(Material atlas, bool shadows)
    {
        source = atlas;
        this.shadows = shadows;
    }

    // Null when this computer can't draw copies (the pieces then make the "Town things" meshes as before)
    public static RunThings Create(Material atlas, bool shadows)
    {
        if (!SystemInfo.supportsInstancing || atlas == null) return null;
        return new RunThings(atlas, shadows);
    }

    public void Destroy()
    {
        foreach (List<Mesh> level in meshes)
        {
            foreach (Mesh m in level) if (m != null) UnityEngine.Object.Destroy(m);
            level.Clear();
        }
        sizes.Clear();
        DropStretches();
        if (shadowMaterial != null) UnityEngine.Object.Destroy(shadowMaterial);
    }

    // ---- A piece's things (background thread) ----

    // offset: where the piece's own (0, 0, 0) is in the run world. The records' list goes back to the pool.
    public Set Prepare(List<float> records, Vector3 offset)
    {
        if (records == null) return null;
        int size = TvWorld.ThingRecordSize, count = records.Count / size;
        var counts = new Dictionary<int, int>();
        for (int t = 0; t < count; t++)
        {
            int shape = (int)records[t * size];
            counts.TryGetValue(shape, out int c);
            counts[shape] = c + 1;
        }
        var set = new Set { shapes = new int[counts.Count], where = new Matrix4x4[counts.Count][], count = count, from = this };
        var slot = new Dictionary<int, int>();
        var fill = new int[counts.Count];
        int k = 0;
        foreach (var pair in counts)
        {
            set.shapes[k] = pair.Key;
            set.where[k] = new Matrix4x4[pair.Value];
            slot[pair.Key] = k++;
        }
        for (int t = 0; t < count; t++)
        {
            int o = t * size;
            int i = slot[(int)records[o]];
            float x = records[o + 1], y = records[o + 2], z = records[o + 3];
            float sx = records[o + 4], sy = records[o + 5], sz = records[o + 6], yaw = records[o + 7];
            float c = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
            var m = new Matrix4x4();
            // scaled, turned and moved, as TvMesh.Add does it
            m.m00 = sx * c; m.m02 = sz * sn; m.m11 = sy; m.m20 = -sx * sn; m.m22 = sz * c;
            m.m03 = offset.x + x; m.m13 = offset.y + y; m.m23 = offset.z + z;
            m.m33 = 1f;
            set.where[i][fill[i]++] = m;
        }
        TvMesh.GiveFloats(records);
        return set;
    }

    // ---- Every frame ----

    // The shadows, when what stands still has a shadow map of its own (RunShade)
    public bool standing;

    public void ClearShade()
    {
        foreach (List<Matrix4x4> l in lists[Levels]) l.Clear();
    }

    public void Shade(Set set, RunShade shade, Matrix4x4 toWorld, bool moved)
    {
        if (set == null || set.from != this) return;
        for (int k = 0; k < set.shapes.Length; k++)
        {
            int i = set.shapes[k];
            // (a shape that has not been seen yet has no mesh: its shadow comes with the next map)
            if (i >= sizes.Count || meshes[0][i] == null) continue;
            Vector3 size = sizes[i];
            float r = Mathf.Max(size.y - size.x, size.z * 2f);
            foreach (Matrix4x4 w in set.where[k])
            {
                Matrix4x4 m = moved ? toWorld * w : w;
                float big = Mathf.Max(Mathf.Abs(w.m11), Mathf.Abs(w.m00) + Mathf.Abs(w.m20));
                if (shade.Holds(new Vector3(m.m03, m.m13 + (size.x + size.y) * 0.5f * w.m11, m.m23), r * big)) lists[Levels][i].Add(m);
            }
        }
    }

    public void GiveShade(RunShade shade)
    {
        for (int i = 0; i < sizes.Count; i++) shade.Copies(meshes[1][i] != null ? meshes[1][i] : meshes[0][i], lists[Levels][i]);
    }

    public void Clear()
    {
        for (int level = 0; level < (standing ? Levels : Levels + 1); level++)
            foreach (List<Matrix4x4> l in lists[level]) l.Clear();
        // The lists are filled anew: from here on with the levels that have come since
        foreach (var pair in next) ends[pair.Key] = pair.Value;
        next.Clear();
    }

    int drawn;
    public int Drawn => drawn;

    // Small things (a bin, a bollard, a flower pot) are only a few dots high long before the reach ends: this share of it
    const float SmallShare = 0.62f, SmallSize = 1.6f;

    // A piece's things that the runner sees, or whose shadow falls into the picture (toWorld: when the run world is moved
    // from the scene's origin; px, pz: the runner)
    public void Add(Set set, Matrix4x4 toWorld, bool moved, RunView view, float px, float pz, float reach, float shadowReach)
    {
        if (set == null || set.from != this) return;
        for (int k = 0; k < set.shapes.Length; k++)
        {
            int i = set.shapes[k];
            while (sizes.Count <= i)
            {
                foreach (List<List<Matrix4x4>> level in lists) level.Add(new List<Matrix4x4>());
                foreach (List<Mesh> level in meshes) level.Add(null);
                sizes.Add(Vector3.zero);
                ends.Add(Vector2.zero);
            }
            if (MeshOf(i, 0) == null) continue;
            float wholeTo = ends[i].x * Further, plainTo = ends[i].y * Further;         // where the levels change over for this shape
            float whole2 = Square(wholeTo + Ahead), plainIn2 = Square(wholeTo - Band - Ahead), plain2 = Square(plainTo + Ahead), farIn2 = Square(plainTo - Band - Ahead);
            List<Matrix4x4> l0 = lists[0][i], l1 = lists[1][i], l2 = lists[2][i], shade = lists[Levels][i];
            Vector3 size = sizes[i];
            float out2 = (Small(i) ? reach * SmallShare : reach) + 1f, shadow2 = Mathf.Min(shadowReach, out2);
            out2 *= out2;
            shadow2 *= shadow2;
            Matrix4x4[] where = set.where[k];
            for (int t = 0; t < where.Length; t++)
            {
                float x = where[t].m03, y = where[t].m13, z = where[t].m23, up = where[t].m11;
                float d2 = (x - px) * (x - px) + (z - pz) * (z - pz);
                if (d2 > out2) continue;
                float wide = size.z * Mathf.Max(Mathf.Abs(where[t].m00) + Mathf.Abs(where[t].m20), Mathf.Abs(where[t].m02) + Mathf.Abs(where[t].m22));
                float low = y + size.x * up, high = y + size.y * up;
                bool seen = view.Sees(x, low, high, z, wide), throws = !standing && d2 < shadow2 && (seen || view.SeesShadow(x, low, high, z, wide));
                if (!seen && !throws) continue;
                Matrix4x4 m = moved ? toWorld * where[t] : where[t];
                if (throws) shade.Add(m);
                if (!seen) continue;
                if (d2 < whole2) l0.Add(m);
                if (d2 >= plainIn2 && d2 < plain2 && plainTo > wholeTo) l1.Add(m);
                if (d2 >= farIn2) l2.Add(m);
            }
        }
    }

    // Each shape's lowest and highest corner and how far out it reaches, when its mesh is made
    readonly List<Vector3> sizes = new List<Vector3>();
    bool Small(int i) => sizes[i].y < SmallSize && sizes[i].z * 2f < SmallSize;

    // The shapes whose plainer ones are still being made in the background: whole at every distance until then
    readonly List<int> waiting = new List<int>();
    readonly Dictionary<int, Vector2> next = new Dictionary<int, Vector2>();

    // One a frame at most, so no frame makes many meshes
    void TakeInPlainer()
    {
        for (int w = 0; w < waiting.Count; w++)
        {
            int i = waiting[w];
            if (!TvWorldBuilder.CopyPlain(i, out TvShape plain, out TvShape far)) continue;
            waiting.RemoveAt(w);
            if (plain != null) meshes[1][i] = Make(plain, "Thing " + i + " plainer");
            if (far != null) meshes[2][i] = Make(far, "Thing " + i + " far");
            next[i] = new Vector2(plain != null ? PlainFrom : far != null ? FarFrom : Never, far != null ? FarFrom : Never);
            return;
        }
    }

    static float Square(float v) => v > 0f ? v * v : 0f;
    const float Never = 1e6f;
    // For each shape: how far out it is drawn whole, and how far plainer (Never: no plainer one after that)
    readonly List<Vector2> ends = new List<Vector2>();

    // The shape's mesh at a level, made the first time it is drawn; null where the level has none of its own
    Mesh MeshOf(int i, int level)
    {
        if (meshes[level][i] != null) return meshes[level][i];
        if (level > 0) return null;
        TvShape shape = TvWorldBuilder.CopyShape(i);
        if (shape == null) return null;
        Mesh mesh = meshes[0][i] = Make(shape, "Thing " + i);
        ends[i] = new Vector2(Never, Never);
        waiting.Add(i);
        Bounds b = mesh.bounds;
        float wideX = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x)), wideZ = Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z));
        sizes[i] = new Vector3(Mathf.Min(0f, b.min.y), b.max.y, Mathf.Sqrt(wideX * wideX + wideZ * wideZ));
        return mesh;
    }

    // A shape without a picture gets "no picture" (tile -1) on every corner, so the atlas material draws it in its own
    // colours.
    static Mesh Make(TvShape shape, string name)
    {
        var m = new TvMesh { name = name };
        m.Add(shape, 0f, 0f, 0f, 1f, 1f, 1f, 0f);
        m.PadUvs(m.VertexCount);
        Mesh mesh = TvWorldView.ToMesh(m);
        mesh.name = name;
        mesh.UploadMeshData(true);
        return mesh;
    }

    void DropStretches()
    {
        foreach (Material m in stretches.Values) if (m != null) UnityEngine.Object.Destroy(m);
        stretches.Clear();
    }

    static readonly int LodId = Shader.PropertyToID("_TvLod");

    // reach: where the things end (they fade out over band metres before that)
    public void Draw(Bounds around, float reach, float band)
    {
        TakeInPlainer();
        if (shadowMaterial == null) shadowMaterial = new Material(source) { name = "Town things shadows", enableInstancing = true };
        if (stretchReach != reach)
        {
            DropStretches();
            stretchReach = reach;
        }
        var rp = new RenderParams(shadowMaterial)
        {
            worldBounds = around,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = shadows,
            lightProbeUsage = LightProbeUsage.Off,
            reflectionProbeUsage = ReflectionProbeUsage.Off,
            motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
        };
        const int Batch = 1023;
        drawn = 0;
        for (int i = 0; i < sizes.Count; i++)
        {
            bool small = Small(i);
            float end = small ? reach * SmallShare : reach, wholeTo = Mathf.Min(ends[i].x * Further, end), plainTo = Mathf.Min(ends[i].y * Further, end);
            DrawLevel(0, i, 0f, 1f, wholeTo, wholeTo < end ? Band : -band);
            DrawLevel(1, i, wholeTo, Band, plainTo, plainTo < end ? Band : -band);
            DrawLevel(2, i, plainTo, Band, end, -band);
        }
        if (!shadows || standing) return;
        rp.material = shadowMaterial;
        rp.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        for (int i = 0; i < sizes.Count; i++)
        {
            Mesh mesh = MeshOf(i, 1);
            Render(mesh != null ? mesh : MeshOf(i, 0), lists[Levels][i]);
        }

        // from, over (metres before that): where it comes in; to, last: where it ends (under 0: nothing comes after it)
        void DrawLevel(int level, int i, float from, float over, float to, float last)
        {
            List<Matrix4x4> l = lists[level][i];
            if (l.Count == 0 || from >= to) return;
            drawn += l.Count;
            var stretch = new Vector4(from, over, to, last);
            if (!stretches.TryGetValue(stretch, out Material m))
            {
                m = new Material(source) { name = "Town things " + from + "-" + to, enableInstancing = true };
                m.SetVector(LodId, stretch);
                m.renderQueue = level == 0 ? TvWorldView.NearFirst : level == 1 ? TvWorldView.MidTrees : TvWorldView.FarTrees;
                stretches[stretch] = m;
            }
            rp.material = m;
            Render(MeshOf(i, level), l);
        }

        void Render(Mesh mesh, List<Matrix4x4> l)
        {
            if (mesh == null) return;
            for (int start = 0; start < l.Count; start += Batch)
                Graphics.RenderMeshInstanced(rp, mesh, 0, l, Math.Min(Batch, l.Count - start), start);
        }
    }
}
