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
    Material material, smallMaterial;
    readonly bool shadows;
    readonly List<Mesh> meshes = new List<Mesh>();              // by the shape's number (TvWorldBuilder.CopyShape)
    readonly List<List<Matrix4x4>> lists = new List<List<Matrix4x4>>();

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
        foreach (Mesh m in meshes) if (m != null) UnityEngine.Object.Destroy(m);
        meshes.Clear();
        sizes.Clear();
        fars.Clear();
        lists.Clear();
        if (smallMaterial != null) UnityEngine.Object.Destroy(smallMaterial);
        if (material != null) UnityEngine.Object.Destroy(material);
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

    public void Clear()
    {
        foreach (List<Matrix4x4> l in lists) l.Clear();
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
            Room(i);
            if (MeshOf(i) == null) continue;
            List<Matrix4x4> l = lists[i], farList = l;
            float far2 = float.MaxValue;
            if (fars[i] >= 0)
            {
                Room(fars[i]);
                farList = lists[fars[i]];
                float big = Mathf.Clamp(FarPerSize * Mathf.Max(sizes[i].y, sizes[i].z * 2f), 18f, 38f);
                far2 = big * big;
            }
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
                if (!(d2 < shadow2 ? view.SeesShadow(x, low, high, z, wide) : view.Sees(x, low, high, z, wide))) continue;
                (d2 > far2 ? farList : l).Add(moved ? toWorld * where[t] : where[t]);
            }
        }
    }

    // A shape's simpler one takes over this many times its own size away (2026-12-23: a car, a bicycle or someone on a
    // bench is then so small in the picture that the change does not show)
    const float FarPerSize = 13f;

    // Each shape's simpler one for far off (TvShape.far), or -1
    readonly List<int> fars = new List<int>();

    void Room(int i)
    {
        while (lists.Count <= i) { lists.Add(new List<Matrix4x4>()); meshes.Add(null); sizes.Add(Vector3.zero); fars.Add(-1); }
    }

    // Each shape's lowest and highest corner and how far out it reaches, when its mesh is made
    readonly List<Vector3> sizes = new List<Vector3>();
    bool Small(int i) => sizes[i].y < SmallSize && sizes[i].z * 2f < SmallSize;

    // The shape's mesh, made the first time it is drawn. A shape without a picture gets "no picture" (tile -1) on
    // every corner, so the atlas material draws it in its own colours.
    Mesh MeshOf(int i)
    {
        if (meshes[i] != null) return meshes[i];
        TvShape shape = TvWorldBuilder.CopyShape(i);
        if (shape == null) return null;
        if (shape.far != null) fars[i] = TvWorldBuilder.CopyIndex(shape.far);
        var m = new TvMesh { name = "Thing " + i };
        m.Add(shape, 0f, 0f, 0f, 1f, 1f, 1f, 0f);
        m.PadUvs(m.VertexCount);
        Mesh mesh = TvWorldView.ToMesh(m);
        mesh.name = m.name;
        mesh.UploadMeshData(true);
        meshes[i] = mesh;
        Bounds b = mesh.bounds;
        float wideX = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x)), wideZ = Mathf.Max(Mathf.Abs(b.min.z), Mathf.Abs(b.max.z));
        sizes[i] = new Vector3(Mathf.Min(0f, b.min.y), b.max.y, Mathf.Sqrt(wideX * wideX + wideZ * wideZ));
        return mesh;
    }

    static readonly int LodId = Shader.PropertyToID("_TvLod");

    // reach: where the things end (they fade out over band metres before that)
    public void Draw(Bounds around, float reach, float band)
    {
        if (material == null)
        {
            material = new Material(source) { name = "Town things copies" };
            smallMaterial = new Material(source) { name = "Small town things copies" };
        }
        foreach (Material m in new[] { material, smallMaterial })
        {
            m.CopyPropertiesFromMaterial(source);
            m.enableInstancing = true;
            m.SetVector(LodId, new Vector4(0f, 1f, m == material ? reach : reach * SmallShare, band));
        }
        var rp = new RenderParams(material)
        {
            worldBounds = around,
            shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
            receiveShadows = shadows,
            lightProbeUsage = LightProbeUsage.Off,
            reflectionProbeUsage = ReflectionProbeUsage.Off,
            motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
        };
        const int Batch = 1023;
        drawn = 0;
        for (int i = 0; i < lists.Count; i++)
        {
            List<Matrix4x4> l = lists[i];
            if (l.Count == 0) continue;
            Mesh mesh = MeshOf(i);
            if (mesh == null) continue;
            drawn += l.Count;
            rp.material = Small(i) ? smallMaterial : material;
            for (int start = 0; start < l.Count; start += Batch)
                Graphics.RenderMeshInstanced(rp, mesh, 0, l, Math.Min(Batch, l.Count - start), start);
        }
    }
}
