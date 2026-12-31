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
// Four levels of every plant (2026-12-23, Anders: real 3D bushes instead of flat pictures): close to the runner one of leaves, sprigs and
// blades (TvUndergrowth), then two plainer ones of the same, then the flat cards, each turning into the next over a few
// metres (TvWorldBuilder.TuftFull, TuftLight, TuftLeast). A copy's shade is in its matrix (the z axis a little longer than the x axis,
// TvAtlasLit's _TvTint), so all the shades of a plant are one mesh and one draw.
public class RunTufts
{
    public const float TintStretch = 0.004f;        // as in RunTrees
    const int Levels = 4;                           // full, plainer, plainest, cards

    readonly Mesh[][] meshes = new Mesh[Levels][];  // [level][shape]; a plant without a 3D version has the same mesh in all
    readonly List<Matrix4x4>[][] lists = new List<Matrix4x4>[Levels][];
    readonly Material[] materials = new Material[Levels];
    readonly Material source;
    readonly int shapeCount;
    public float Further = 1f;                      // zoomed in: each level goes so much further out (RunWorld.EaseZoom)
    float full => fullPlain * Further;
    float light => lightPlain * Further;
    float least => leastPlain * Further;
    readonly float fullPlain, lightPlain, leastPlain;         // how far from the runner the first three levels go
    readonly bool[] tall;                           // the plants that change further out (TuftTall)

    // What one square's plants are. They lie in cells of a few metres, and in a cell by their own numbers, so that a look
    // through them leaves out a cell beside the picture as a whole and ends where the thinned-out ones begin (2026-12-23:
    // every plant of every square was looked at, some 50 000 on High, a dozen times a second)
    public class Set
    {
        public Matrix4x4[] where;
        public ushort[] shape;            // which plant (TvWorldBuilder.TuftShapes)
        public float[] rank;              // each plant's own number 0..1, by which they thin out with distance
        public Spot[] spots;              // where it stands and how big it is, side by side for the look through
        public Cell[] cells;
        public int count;
        public RunTufts from;             // made for these copies (a set from before a change of graphics level is skipped)
    }

    // late: how many times as far off as it is the plant counts itself, for its changes of level (Late)
    public struct Spot { public float x, y, z, high, late; }

    // The same sums as in TvAtlasLit (_TvLodEach)
    internal static float Late(float x, float z)
    {
        float f = x * 3.17f + z * 5.23f;
        return 1f + TvWorldBuilder.TuftEach * Mathf.Abs((f - Mathf.Floor(f)) * 2f - 1f);
    }

    // The plants from first up to end, and the box they stand in (high: the biggest one's scale)
    public struct Cell { public int first, end; public float x0, x1, y0, y1, z0, z1, high; }

    const float CellSize = 8f;

    RunTufts(int quality, Material atlas)
    {
        source = atlas;
        TvShape[] cards = TvWorldBuilder.TuftShapes(quality);
        int q = Mathf.Clamp(quality, 0, 3);
        shapeCount = cards.Length;
        fullPlain = TvWorldBuilder.TuftFull[q];
        lightPlain = TvWorldBuilder.TuftLight[q];
        leastPlain = TvWorldBuilder.TuftLeast[q];
        tall = new bool[shapeCount];
        for (int s = 0; s < shapeCount; s++) tall[s] = TvWorldBuilder.TuftIsTall(quality, cards[s]);
        var made = new Dictionary<TvShape, Mesh>();
        for (int level = 0; level < Levels; level++)
        {
            meshes[level] = new Mesh[shapeCount];
            lists[level] = new List<Matrix4x4>[shapeCount];
            if (level == 0 && full <= 0f) continue;
            TvShape[] shapes = level == Levels - 1 ? cards : TvWorldBuilder.TuftClose(quality, level);
            for (int s = 0; s < shapeCount; s++)
            {
                lists[level][s] = new List<Matrix4x4>();
                if (made.TryGetValue(shapes[s], out meshes[level][s])) continue;
                var m = new TvMesh { name = "Plant " + s + "." + level, ranks = new List<float>() };
                m.Add(shapes[s], 0f, 0f, 0f, 1f, 1f, 1f, 0f, 1f);
                // -1: the shader works out each copy's own number (-0.75: and it is a tall one); 0: a thicket's young tree, never thinned out
                float rank = TvWorldBuilder.TuftStays(quality, cards[s]) ? 0f : tall[s] ? -0.75f : -1f;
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
        Set set = Arrange(records, offset, 0, shapeCount, CellSize);
        set.from = this;
        TvMesh.GiveFloats(records);
        return set;
    }

    // The records of the shapes from firstShape up to endShape, in cells of cellSize metres (RunCover too)
    internal static Set Arrange(List<float> records, Vector3 offset, int firstShape, int endShape, float cellSize)
    {
        int size = TvWorld.TuftRecordSize, all = records.Count / size, count = 0;
        // Which cell each plant is in and its number there: sorted by both
        var order = new int[all];
        var keys = new double[all];
        for (int t = 0; t < all; t++)
        {
            int o = t * size, shape = (int)records[o];
            if (shape < firstShape || shape >= endShape) continue;
            order[count] = t;
            keys[count++] = CellOf(records[o + 1], records[o + 3], cellSize) + (double)RunTrees.Rank(offset.x + records[o + 1], offset.z + records[o + 3]) * 0.999;
        }
        Array.Sort(keys, order, 0, count);
        var set = new Set { where = new Matrix4x4[count], shape = new ushort[count], rank = new float[count], spots = new Spot[count], count = count };
        var cells = new List<Cell>();
        var cell = new Cell();
        int at = -1;
        for (int k = 0; k < count; k++)
        {
            int o = order[k] * size;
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
            var spot = new Spot { x = m.m03, y = m.m13, z = m.m23, high = high, late = Late(m.m03, m.m23) };
            set.where[k] = m;
            set.shape[k] = (ushort)records[o];
            set.rank[k] = RunTrees.Rank(m.m03, m.m23);
            set.spots[k] = spot;
            int here = CellOf(x, z, cellSize);
            if (here != at)
            {
                if (at >= 0) cells.Add(cell);
                at = here;
                cell = new Cell { first = k, x0 = spot.x, x1 = spot.x, y0 = spot.y, y1 = spot.y, z0 = spot.z, z1 = spot.z };
            }
            cell.end = k + 1;
            cell.x0 = Mathf.Min(cell.x0, spot.x); cell.x1 = Mathf.Max(cell.x1, spot.x);
            cell.y0 = Mathf.Min(cell.y0, spot.y); cell.y1 = Mathf.Max(cell.y1, spot.y);
            cell.z0 = Mathf.Min(cell.z0, spot.z); cell.z1 = Mathf.Max(cell.z1, spot.z);
            cell.high = Mathf.Max(cell.high, high);
        }
        if (at >= 0) cells.Add(cell);
        set.cells = cells.ToArray();
        return set;
    }

    // (a town's piece is 64 m, a forest's square 32 m; both have their middle at 0)
    static int CellOf(float x, float z, float size) => Mathf.Clamp((int)((z + 64f) / size), 0, 15) * 16 + Mathf.Clamp((int)((x + 64f) / size), 0, 15);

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
        const float Spare = 0.8f;
        float full2 = full > 0f ? (full + Spare) * (full + Spare) : -1f, light2 = (light + Spare) * (light + Spare), least2 = (least + Spare) * (least + Spare);
        float lightFrom = full * (1f - TvWorldBuilder.FullBand) - Spare, leastFrom = light * (1f - TvWorldBuilder.LightBand) - Spare, cardsFrom = least * (1f - TvWorldBuilder.LeastBand) - Spare;
        float lightFrom2 = full > 0f && lightFrom > 0f ? lightFrom * lightFrom : 0f, leastFrom2 = leastFrom > 0f ? leastFrom * leastFrom : 0f, cardsFrom2 = cardsFrom > 0f ? cardsFrom * cardsFrom : 0f;
        foreach (Cell cell in set.cells)
        {
            // The cell's nearest point to the runner: past the reach, or beside the picture, none of it is looked at
            float nx = Mathf.Max(0f, Mathf.Max(cell.x0 - px, px - cell.x1)), nz = Mathf.Max(0f, Mathf.Max(cell.z0 - pz, pz - cell.z1)), near2 = nx * nx + nz * nz;
            if (near2 > reach2) continue;
            float wide = Mathf.Max(cell.x1 - cell.x0, cell.z1 - cell.z0) * 0.7072f;
            if (!view.Sees((cell.x0 + cell.x1) * 0.5f, cell.y0 - 0.3f, cell.y1 + 1.9f * cell.high, (cell.z0 + cell.z1) * 0.5f, wide + 1.3f * Mathf.Max(cell.high, 1f))) continue;
            // The highest number still shown at that nearest point: the plants after it are all thinned out
            float most = near2 > all2 && !moved ? Mathf.Max(thin.z, 1f - (Mathf.Sqrt(near2) - 1f - thin.x) * perMetre) + 0.05f : 2f;
            for (int t = cell.first; t < cell.end; t++)
            {
                float rank = set.rank[t];
                if (rank > most) break;
                Spot at = set.spots[t];
                float dx = at.x - px, dz = at.z - pz, d2 = dx * dx + dz * dz;
                if (d2 > reach2) continue;
                // Past its share the shader would only fold it to a point (a little margin: the runner moves on)
                if (d2 > all2 && !moved && rank > Mathf.Max(thin.z, 1f - (Mathf.Sqrt(d2) - 1f - thin.x) * perMetre) + 0.05f) continue;
                if (!view.Sees(at.x, at.y - 0.3f, at.y + 1.9f * at.high, at.z, 1.3f * Mathf.Max(at.high, 1f))) continue;
                Matrix4x4 m = moved ? toWorld * set.where[t] : set.where[t];
                int i = set.shape[t];
                float late = moved ? Late(m.m03, m.m23) : at.late;
                if (tall[i]) late *= TvWorldBuilder.TuftTall;
                d2 *= late * late;
                if (d2 < full2) lists[0][i].Add(m);
                if (d2 < light2 && d2 >= lightFrom2) lists[1][i].Add(m);
                if (d2 < least2 && d2 >= leastFrom2) lists[2][i].Add(m);
                if (d2 >= cardsFrom2) lists[3][i].Add(m);
            }
        }
    }

    static readonly int TintId = Shader.PropertyToID("_TvTint"), WindId = Shader.PropertyToID("_Wind");
    static readonly int LodId = Shader.PropertyToID("_TvLod"), EachId = Shader.PropertyToID("_TvLodEach");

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
            float from = level == 0 ? 0f : level == 1 ? full : level == 2 ? light : least, to = level == 0 ? full : level == 1 ? light : level == 2 ? least : reach;
            float inOver = level == 1 ? full * TvWorldBuilder.FullBand : level == 2 ? light * TvWorldBuilder.LightBand : least * TvWorldBuilder.LeastBand;
            float outOver = level == 0 ? full * TvWorldBuilder.FullBand : level == 1 ? light * TvWorldBuilder.LightBand : least * TvWorldBuilder.LeastBand;
            bool cards = level == Levels - 1;
            if (to <= 0f) continue;
            Material material = materials[level];
            if (material == null) material = materials[level] = new Material(source) { name = "Undergrowth copies " + level };
            material.CopyPropertiesFromMaterial(source);
            material.renderQueue = TvWorldView.NearPlants;
            material.enableInstancing = true;
            material.SetFloat(TintId, 1f);
            if (cards) material.SetFloat(WindId, 0f);      // (a centimetre or two that far off is less than a dot)
            // where this level comes in and over how many metres, where it ends and over how many (under 0: nothing comes after it)
            material.SetVector(LodId, new Vector4(from, from > 0f ? inOver : 1f, to, cards ? -band : outOver));
            material.SetFloat(EachId, TvWorldBuilder.TuftEach);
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
