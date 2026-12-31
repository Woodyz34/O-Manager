using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The green areas of the run-yourself world as copies, all the way out to where the world ends (2026-12-23, Anders: a control in
// a green area was seen from far off because the green was not drawn yet, and low graphics must not be an advantage).
// They belong to a piece's own build and not to its undergrowth, so a control is never there before what hides it.
//
// Near the runner every young tree (TvWorldBuilder.CoverNear), then the same ones plainer, and past the edge clumps of them
// (CoverFar): the same clumps in the same places on every graphics level. They are never thinned out, and they stand
// in the snow too.
public class RunCover
{
    // Young trees, plainer ones, the far shapes; then the stands of tall plants (reed, raspberry ...), which are the same ones at
    // every distance: full, plainer, plainest, cards, changing where the undergrowth's tall ones do (RunTufts)
    const int Levels = 7, Stands = 3, StandCards = 6;
    // (the bands: over how large a share of that distance one level turns into the next)
    const float NearBand = 0.6f, EdgeBand = 0.4f, Spare = 0.8f;
    // How far from the runner the young trees are the full ones, and where the far shapes take over
    static readonly float[] FullReach = { 0f, 8f, 12f, 18f }, EdgeReach = { 26f, 34f, 42f, 50f };

    readonly Mesh[][] meshes = new Mesh[Levels][];
    readonly List<Matrix4x4>[][] lists = new List<Matrix4x4>[Levels][];
    readonly Material[] materials = new Material[Levels];
    readonly Material source;
    readonly float fullPlain, edgePlain, standFullPlain, standLightPlain, standLeastPlain;
    public float Further = 1f;              // zoomed in: each level goes so much further out (RunWorld.EaseZoom)
    float full => fullPlain * Further;
    float edge => edgePlain * Further;
    float standFull => standFullPlain * Further;
    float standLight => standLightPlain * Further;
    float standLeast => standLeastPlain * Further;

    public class Set
    {
        public RunTufts.Set near, far;
        public RunCover from;               // made for these copies (one from before a change of graphics level is skipped)
    }

    RunCover(int quality, Material atlas)
    {
        source = atlas;
        int q = Mathf.Clamp(quality, 0, 3);
        fullPlain = FullReach[q];
        edgePlain = EdgeReach[q];
        standFullPlain = TvWorldBuilder.TuftFull[q] / TvWorldBuilder.TuftTall;
        standLightPlain = TvWorldBuilder.TuftLight[q] / TvWorldBuilder.TuftTall;
        standLeastPlain = TvWorldBuilder.TuftLeast[q] / TvWorldBuilder.TuftTall;
        // (the stands' cards are the last of the far shapes)
        TvShape[] far = TvWorldBuilder.CoverFar(), cards = new TvShape[TvWorldBuilder.StandKinds], none = new TvShape[0];
        Array.Copy(far, TvWorldBuilder.FarStands, cards, 0, cards.Length);
        Array.Resize(ref far, TvWorldBuilder.FarStands);
        TvShape[][] shapes = { full > 0f ? TvWorldBuilder.CoverNear(q, false) : none, TvWorldBuilder.CoverNear(q, true), far,
                               standFull > 0f ? TvWorldBuilder.StandsNear(q, 0) : none, TvWorldBuilder.StandsNear(q, 1), TvWorldBuilder.StandsNear(q, 2), cards };
        for (int level = 0; level < Levels; level++)
        {
            int n = shapes[level].Length;
            meshes[level] = new Mesh[n];
            lists[level] = new List<Matrix4x4>[n];
            for (int s = 0; s < n; s++)
            {
                lists[level][s] = new List<Matrix4x4>();
                meshes[level][s] = TvWorldView.ToMesh(shapes[level][s], "Cover " + s + "." + level);
                meshes[level][s].UploadMeshData(true);
            }
        }
    }

    // Null when this computer can't draw copies (the young trees are then made with the undergrowth, as meshes)
    public static RunCover Create(int quality, Material atlas)
    {
        if (!SystemInfo.supportsInstancing || atlas == null) return null;
        try { return new RunCover(quality, atlas); }
        catch (Exception e)
        {
            Debug.LogWarning("RunCover: the green areas are built as meshes (" + e.Message + ")");
            return null;
        }
    }

    public void Destroy()
    {
        foreach (Mesh[] level in meshes) foreach (Mesh m in level) if (m != null) UnityEngine.Object.Destroy(m);
        foreach (Material m in materials) if (m != null) UnityEngine.Object.Destroy(m);
    }

    // On the background thread; the records' list goes back to the pool
    public Set Prepare(List<float> records, Vector3 offset)
    {
        if (records == null) return null;
        Set set = null;
        if (records.Count > 0)
            set = new Set
            {
                near = RunTufts.Arrange(records, offset, 0, TvWorldBuilder.YoungKinds, 8f),
                far = RunTufts.Arrange(records, offset, TvWorldBuilder.YoungKinds, TvWorldBuilder.CoverKinds, 16f),
                from = this
            };
        TvMesh.GiveFloats(records);
        return set;
    }

    public void Clear()
    {
        foreach (List<Matrix4x4>[] level in lists) foreach (List<Matrix4x4> l in level) l.Clear();
    }

    int drawn;
    public int Drawn => drawn;

    // px, pz: the runner; reach: where the world ends
    public void Add(Set set, Matrix4x4 toWorld, bool moved, RunView view, float px, float pz, float reach)
    {
        if (set == null || set.from != this) return;
        float farFrom = Mathf.Max(0f, edge * (1f - EdgeBand) - Spare);
        float standFull2 = standFull > 0f ? (standFull + Spare) * (standFull + Spare) : -1f, standLight2 = (standLight + Spare) * (standLight + Spare), standLeast2 = (standLeast + Spare) * (standLeast + Spare);
        float lightFrom = Mathf.Max(0f, standFull * (1f - TvWorldBuilder.FullBand) - Spare), leastFrom = Mathf.Max(0f, standLight * (1f - TvWorldBuilder.LightBand) - Spare), cardsFrom = Mathf.Max(0f, standLeast * (1f - TvWorldBuilder.LeastBand) - Spare);
        Look(set.near, 0f, edge + Spare, false);
        Look(set.far, 0f, reach, true);

        void Look(RunTufts.Set part, float from, float to, bool far)
        {
            float from2 = from * from, to2 = to * to;
            float full2 = full > 0f ? (full + Spare) * (full + Spare) : -1f, plain = full * (1f - NearBand) - Spare, plain2 = full > 0f && plain > 0f ? plain * plain : 0f;
            foreach (RunTufts.Cell cell in part.cells)
            {
                float nx = Mathf.Max(0f, Mathf.Max(cell.x0 - px, px - cell.x1)), nz = Mathf.Max(0f, Mathf.Max(cell.z0 - pz, pz - cell.z1));
                if (nx * nx + nz * nz > to2) continue;
                float wide = Mathf.Max(cell.x1 - cell.x0, cell.z1 - cell.z0) * 0.7072f + 2f;
                if (!view.Sees((cell.x0 + cell.x1) * 0.5f, cell.y0 - 0.5f, cell.y1 + 3f * Mathf.Max(cell.high, 1f), (cell.z0 + cell.z1) * 0.5f, wide)) continue;
                for (int t = cell.first; t < cell.end; t++)
                {
                    RunTufts.Spot at = part.spots[t];
                    float dx = at.x - px, dz = at.z - pz, d2 = dx * dx + dz * dz;
                    if (d2 > to2 || d2 < from2) continue;
                    // (a far cell is all in or all out of the picture, near enough; not one with the runner in it)
                    if ((!far || d2 < 2500f) && !view.Sees(at.x, at.y - 0.3f, at.y + 2.8f * at.high, at.z, 1.6f)) continue;
                    Matrix4x4 m = moved ? toWorld * part.where[t] : part.where[t];
                    int i = part.shape[t];
                    if (far)
                    {
                        i -= TvWorldBuilder.YoungKinds;
                        if (i < TvWorldBuilder.FarStands)
                        {
                            if (d2 >= farFrom * farFrom) lists[2][i].Add(m);
                            continue;
                        }
                        i -= TvWorldBuilder.FarStands;
                        float late = moved ? RunTufts.Late(m.m03, m.m23) : at.late;
                        d2 *= late * late;
                        if (d2 < standFull2) lists[Stands][i].Add(m);
                        if (d2 < standLight2 && d2 >= lightFrom * lightFrom) lists[Stands + 1][i].Add(m);
                        if (d2 < standLeast2 && d2 >= leastFrom * leastFrom) lists[Stands + 2][i].Add(m);
                        if (d2 >= cardsFrom * cardsFrom) lists[StandCards][i].Add(m);
                        continue;
                    }
                    if (d2 < full2) lists[0][i].Add(m);
                    if (d2 >= plain2) lists[1][i].Add(m);
                }
            }
        }
    }

    // Their shadows, in the map of what stands still (RunShade): the young trees round the runner, the plainer ones. Before,
    // the green areas threw none, a map drawn anew for every picture had no room for them.
    const float ShadeReach = 32f;
    List<Matrix4x4>[] shades;

    public void Shade(Set set, RunShade shade, Vector3 at, Matrix4x4 toWorld, bool moved)
    {
        if (set == null || set.from != this) return;
        if (shades == null)
        {
            shades = new List<Matrix4x4>[meshes[1].Length];
            for (int i = 0; i < shades.Length; i++) shades[i] = new List<Matrix4x4>();
        }
        foreach (RunTufts.Cell cell in set.near.cells)
        {
            for (int t = cell.first; t < cell.end; t++)
            {
                Matrix4x4 m = moved ? toWorld * set.near.where[t] : set.near.where[t];
                float dx = m.m03 - at.x, dz = m.m23 - at.z;
                if (dx * dx + dz * dz < ShadeReach * ShadeReach) shades[set.near.shape[t]].Add(m);
            }
        }
    }

    public void GiveShade(RunShade shade)
    {
        if (shades == null) return;
        for (int i = 0; i < shades.Length; i++)
        {
            shade.Copies(meshes[1][i], shades[i]);
            shades[i].Clear();
        }
    }

    static readonly int TintId = Shader.PropertyToID("_TvTint"), WindId = Shader.PropertyToID("_Wind"), LodId = Shader.PropertyToID("_TvLod"), EachId = Shader.PropertyToID("_TvLodEach");

    public void Draw(Bounds around)
    {
        const int Batch = 1023;
        drawn = 0;
        for (int level = 0; level < Levels; level++)
        {
            // Winter: the tall plants lie under the snow
            if (level >= Stands && ExtraModes.Snow) break;
            Material material = materials[level];
            if (material == null) material = materials[level] = new Material(source) { name = "Cover " + level };
            material.CopyPropertiesFromMaterial(source);
            material.renderQueue = level != 2 && level != StandCards ? TvWorldView.NearPlants : TvWorldView.MidTrees;
            material.enableInstancing = true;
            material.SetFloat(TintId, 1f);
            if (level == 2 || level == StandCards) material.SetFloat(WindId, 0f);
            // where the level comes in and over how many metres, where it ends and over how many (0: goes on)
            float fullOver = standFull * TvWorldBuilder.FullBand, lightOver = standLight * TvWorldBuilder.LightBand, leastOver = standLeast * TvWorldBuilder.LeastBand;
            material.SetVector(LodId, level == 0 ? new Vector4(0f, 1f, full, full * NearBand)
                : level == 1 ? new Vector4(full, full > 0f ? full * NearBand : 1f, edge, edge * EdgeBand)
                : level == 2 ? new Vector4(edge, edge * EdgeBand, 0f, 1f)
                : level == Stands ? new Vector4(0f, 1f, standFull, fullOver)
                : level == Stands + 1 ? new Vector4(standFull, standFull > 0f ? fullOver : 1f, standLight, lightOver)
                : level == Stands + 2 ? new Vector4(standLight, lightOver, standLeast, leastOver)
                : new Vector4(standLeast, leastOver, 0f, 1f));
            material.SetFloat(EachId, level >= Stands ? TvWorldBuilder.TuftEach : 0f);
            var rp = new RenderParams(material)
            {
                worldBounds = around,
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = true,
                lightProbeUsage = LightProbeUsage.Off,
                reflectionProbeUsage = ReflectionProbeUsage.Off,
                motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
            };
            for (int i = 0; i < lists[level].Length; i++)
            {
                List<Matrix4x4> l = lists[level][i];
                if (l.Count == 0 || meshes[level][i] == null) continue;
                // Winter: the leaves have fallen; a leafy clump's dark middle goes with them
                if (level == 2 && ExtraModes.Snow && TvWorldBuilder.CoverIsLeafy(i)) continue;
                drawn += l.Count;
                for (int start = 0; start < l.Count; start += Batch)
                    Graphics.RenderMeshInstanced(rp, meshes[level][i], 0, l, Math.Min(Batch, l.Count - start), start);
            }
        }
    }
}
