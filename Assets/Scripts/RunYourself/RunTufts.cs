using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The undergrowth of the run-yourself world as copies of a few ready-made plants (2026-11-26, Anders chose it: Fossum
// on Ultra still stopped now and then for the memory clean-up, and he wants room for more undergrowth some day).
//
// Before, every 32 m square of undergrowth was one big mesh made on a background thread: a million corners for a whole
// piece, tens of MB of arrays that became garbage once handed to the graphics card. Now each plant shape (bilberry,
// heather, grass, fern ...) is made once, in a few shades, and a square only says where each plant stands (TvWorld.
// tuftRecords, a few numbers a plant); the graphics card draws the copies (instancing), like the trees (RunTrees).
// The thinning with distance (TvAtlasLit's _TvThin) works on the copies too: each plant's own number comes from where
// it stands (the uv.w of these meshes is -1, "work it out in the shader"), and the plants fade out on their share of
// the pixels towards the end of the undergrowth's reach (_TvLod), so a square coming or going never pops.
//
// Three levels of every plant (2026-12-23, Anders: real 3D bushes instead of flat pictures): close to the runner one of leaves, sprigs and
// blades (TvUndergrowth), then a plainer one of the same, then the flat cards, each turning into the next over a few
// metres (TvWorldBuilder.TuftFull, TuftLight). A copy's shade is in its matrix (the z axis a little longer than the x axis,
// TvAtlasLit's _TvTint), so all the shades of a plant are one mesh and one draw.
public class RunTufts
{
    public const float TintStretch = 0.004f;        // as in RunTrees
    const int Levels = 3;                           // full, plainer, cards

    readonly Mesh[][] meshes = new Mesh[Levels][];  // [level][shape]; a plant without a 3D version has the same mesh in all
    readonly List<Matrix4x4>[][] lists = new List<Matrix4x4>[Levels][];
    readonly Material[] materials = new Material[Levels];
    readonly Material source;
    readonly int shapeCount;
    readonly float full, light;                     // how far from the runner the first two levels go

    // What one square's plants are: for each plant shape, where its copies stand (null: none of that one)
    public class Set
    {
        public Matrix4x4[][] byShape;
        public float[][] rank;            // each plant's own number 0..1, by which they thin out with distance
        public int count;
        public RunTufts from;             // made for these copies (a set from before a change of graphics level is skipped)
    }

    RunTufts(int quality, Material atlas)
    {
        source = atlas;
        TvShape[] cards = TvWorldBuilder.TuftShapes(quality);
        int q = Mathf.Clamp(quality, 0, 3);
        shapeCount = cards.Length;
        full = TvWorldBuilder.TuftFull[q];
        light = TvWorldBuilder.TuftLight[q];
        var made = new Dictionary<TvShape, Mesh>();
        for (int level = 0; level < Levels; level++)
        {
            meshes[level] = new Mesh[shapeCount];
            lists[level] = new List<Matrix4x4>[shapeCount];
            if (level == 0 && full <= 0f) continue;
            TvShape[] shapes = level == 2 ? cards : TvWorldBuilder.TuftClose(quality, level == 0);
            for (int s = 0; s < shapeCount; s++)
            {
                lists[level][s] = new List<Matrix4x4>();
                if (made.TryGetValue(shapes[s], out meshes[level][s])) continue;
                var m = new TvMesh { name = "Plant " + s + "." + level, ranks = new List<float>() };
                m.Add(shapes[s], 0f, 0f, 0f, 1f, 1f, 1f, 0f, 1f);
                // -1: the shader works out each copy's own number; 0: a thicket's young tree, never thinned out
                float rank = TvWorldBuilder.TuftStays(quality, cards[s]) ? 0f : -1f;
                for (int i = 0; i < m.ranks.Count; i++) m.ranks[i] = rank;
                Mesh mesh = TvWorldView.ToMesh(m);
                mesh.name = m.name;
                mesh.UploadMeshData(true);
                made[shapes[s]] = meshes[level][s] = mesh;
            }
        }
    }

    // Null when this computer can't draw copies (the squares then make undergrowth meshes as before)
    public static RunTufts Create(int quality, Material atlas)
    {
        if (!SystemInfo.supportsInstancing || atlas == null) return null;
        try { return new RunTufts(quality, atlas); }
        catch (Exception e)
        {
            Debug.LogWarning("RunTufts: the undergrowth is built as meshes (" + e.Message + ")");
            return null;
        }
    }

    public void Destroy()
    {
        // (a mesh can be in more than one level: Unity takes a second Destroy of it calmly)
        foreach (Mesh[] level in meshes) foreach (Mesh m in level) if (m != null) UnityEngine.Object.Destroy(m);
        foreach (Material m in materials) if (m != null) UnityEngine.Object.Destroy(m);
    }

    // ---- A square's plants (background thread) ----

    // offset: where the square's own (0, 0, 0) is in the run world. The records' list goes back to the pool.
    public Set Prepare(List<float> records, Vector3 offset)
    {
        if (records == null) return null;
        int size = TvWorld.TuftRecordSize, count = records.Count / size;
        var counts = new int[shapeCount];
        for (int t = 0; t < count; t++)
        {
            int shape = (int)records[t * size];
            if (shape >= 0 && shape < shapeCount) counts[shape]++;
        }
        var set = new Set { byShape = new Matrix4x4[shapeCount][], rank = new float[shapeCount][], count = count, from = this };
        var fill = new int[shapeCount];
        for (int i = 0; i < shapeCount; i++) if (counts[i] > 0) { set.byShape[i] = new Matrix4x4[counts[i]]; set.rank[i] = new float[counts[i]]; }
        for (int t = 0; t < count; t++)
        {
            int o = t * size, i = (int)records[o];
            if (i < 0 || i >= shapeCount) continue;
            float x = records[o + 1], y = records[o + 2], z = records[o + 3], s = records[o + 4], yaw = records[o + 5];
            float c = Mathf.Cos(yaw), sn = Mathf.Sin(yaw), high = s * records[o + 9];
            float sz = s * (1f + Mathf.Clamp(records[o + 6], 0.3f, 1.4f) * TintStretch);
            var m = new Matrix4x4();
            // scaled, turned and moved, as TvMesh.Add does it
            m.m00 = s * c; m.m02 = sz * sn; m.m11 = high; m.m20 = -s * sn; m.m22 = sz * c;
            // up and down with the ground's slope (upright all the same: sheared, not tipped)
            float gx = records[o + 7], gz = records[o + 8];
            m.m10 = s * (c * gx - sn * gz); m.m12 = s * (sn * gx + c * gz);
            m.m03 = offset.x + x; m.m13 = offset.y + y; m.m23 = offset.z + z;
            m.m33 = 1f;
            set.rank[i][fill[i]] = RunTrees.Rank(m.m03, m.m23);
            set.byShape[i][fill[i]++] = m;
        }
        TvMesh.GiveFloats(records);
        return set;
    }

    // ---- Every frame ----

    public void Clear()
    {
        foreach (List<Matrix4x4>[] level in lists) foreach (List<Matrix4x4> l in level) l?.Clear();
    }

    int drawn;
    public int Drawn => drawn;

    // A square's plants that are in the picture and not thinned out where they stand (toWorld: when the run world is moved
    // from the scene's origin; px, pz: the runner; thin: as the shader's _TvThin)
    public void Add(Set set, Matrix4x4 toWorld, bool moved, RunView view, float px, float pz, float reach, Vector4 thin)
    {
        if (set == null || set.from != this) return;
        float reach2 = (reach + 1f) * (reach + 1f), all2 = thin.x * thin.x, perMetre = (1f - thin.z) / Mathf.Max(0.01f, thin.y - thin.x);
        // (half a metre past each end: the lists are kept until the camera has moved about that far)
        const float Spare = 0.6f, Band = TvWorldBuilder.TuftBand;
        float full2 = full > 0f ? (full + Spare) * (full + Spare) : -1f, light2 = (light + Spare) * (light + Spare);
        float lightFrom = full - Band - Spare, cardsFrom = light - Band - Spare;
        float lightFrom2 = full > 0f && lightFrom > 0f ? lightFrom * lightFrom : 0f, cardsFrom2 = cardsFrom > 0f ? cardsFrom * cardsFrom : 0f;
        for (int i = 0; i < set.byShape.Length; i++)
        {
            Matrix4x4[] where = set.byShape[i];
            if (where == null) continue;
            float[] rank = set.rank[i];
            for (int t = 0; t < where.Length; t++)
            {
                float x = where[t].m03, z = where[t].m23, dx = x - px, dz = z - pz, d2 = dx * dx + dz * dz;
                if (d2 > reach2) continue;
                // Past its share the shader would only fold it to a point (a little margin: the runner moves on)
                if (d2 > all2 && !moved && rank[t] > Mathf.Max(thin.z, 1f - (Mathf.Sqrt(d2) - 1f - thin.x) * perMetre) + 0.05f) continue;
                float y = where[t].m13, s = where[t].m11;
                if (!view.Sees(x, y - 0.3f, y + 1.9f * s, z, 1.3f * Mathf.Max(s, 1f))) continue;
                Matrix4x4 m = moved ? toWorld * where[t] : where[t];
                if (d2 < full2) lists[0][i].Add(m);
                if (d2 < light2 && d2 >= lightFrom2) lists[1][i].Add(m);
                if (d2 >= cardsFrom2) lists[2][i].Add(m);
            }
        }
    }

    static readonly int TintId = Shader.PropertyToID("_TvTint"), WindId = Shader.PropertyToID("_Wind");
    static readonly int LodId = Shader.PropertyToID("_TvLod");

    // reach: where the undergrowth ends (it fades out over band metres before that)
    public void Draw(Bounds around, float reach, float band)
    {
        // Winter: the grass, the bilberry and the heather lie under the snow (2026-12-17, Anders: green grass blades
        // stood up out of the snow)
        if (ExtraModes.Snow) { Clear(); return; }
        const int Batch = 1023;
        drawn = 0;
        for (int level = 0; level < Levels; level++)
        {
            float from = level == 0 ? 0f : level == 1 ? full : light, to = level == 0 ? full : level == 1 ? light : reach;
            if (to <= 0f) continue;
            Material material = materials[level];
            if (material == null) material = materials[level] = new Material(source) { name = "Undergrowth copies " + level };
            material.CopyPropertiesFromMaterial(source);
            material.renderQueue = TvWorldView.NearPlants;
            material.enableInstancing = true;
            material.SetFloat(TintId, 1f);
            if (level == 2) material.SetFloat(WindId, 0f);      // (a centimetre or two that far off is less than a dot)
            // where this level comes in and over how many metres, where it ends and over how many
            material.SetVector(LodId, new Vector4(from, from > 0f ? TvWorldBuilder.TuftBand : 1f, to, level == 2 ? band : TvWorldBuilder.TuftBand));
            var rp = new RenderParams(material)
            {
                worldBounds = around,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = true,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off,
                motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
            };
            for (int i = 0; i < shapeCount; i++)
            {
                List<Matrix4x4> l = lists[level][i];
                if (l == null || l.Count == 0 || meshes[level][i] == null) continue;
                drawn += l.Count;
                for (int start = 0; start < l.Count; start += Batch)
                    Graphics.RenderMeshInstanced(rp, meshes[level][i], 0, l, Math.Min(Batch, l.Count - start), start);
            }
        }
    }
}
