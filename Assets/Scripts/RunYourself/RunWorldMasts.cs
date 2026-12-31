using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The map's masts (TvMast; 2026-12-31, Anders: "så man ska kunna se det på långt avstånd"). They belong to no piece: every one is there
// the whole race, also where the world itself is not drawn. One further off than that is drawn nearer to the eye and as much
// smaller, which is the same in the picture, and only as much of it as reaches over the hills and the trees between.
public partial class RunWorld
{
    class Mast
    {
        public double e, n;
        public float y;                     // its foot, above the base height
        public Transform at;
        public MeshFilter filter;
        public MeshRenderer renderer;
        public Mesh own;                    // the plainest shape, of which only the top may be drawn
        public int drawn = -1;              // how many of its indices are
        public int level = -1;
        public float from, asked = -1f;     // what of it is seen (TvMast.Seen.from), and when that was worked out
    }

    readonly List<Mast> masts = new List<Mast>();
    readonly Mesh[] mastMeshes = new Mesh[TvMast.Levels - 1];
    Material mastMaterial;
    MaterialPropertyBlock mastHaze;
    static readonly int FogStartId = Shader.PropertyToID("_FogStart"), FogEndId = Shader.PropertyToID("_FogEnd"), HazeFootId = Shader.PropertyToID("_HazeFoot");

    void MakeMasts()
    {
        if (data == null || data.layer == null) return;
        foreach (MapImport.WorldPoint p in data.layer.points)
        {
            if (p.kind != MapImport.WorldPointKind.Tower || TvMast.Floodlight(data.layer, p.e, p.n, out _, out _)) continue;
            if (mastMaterial == null)
            {
                mastMaterial = TvWorldView.NewObjectMaterial(0.3f);
                mastMaterial.name = "Masts";
                mastMaterial.SetColor("_LampTint", new Color(0.4f, 0.01f, 0.01f));
                if (ExtraModes.Snow) mastMaterial.SetFloat("_Snow", 0.9f);
                mastHaze = new MaterialPropertyBlock();
                for (int i = 0; i < mastMeshes.Length; i++) mastMeshes[i] = TvWorldView.ToMesh(TvMast.Shape(i), "Mast");
            }
            var go = new GameObject("Mast");
            go.transform.SetParent(transform, false);
            go.transform.localRotation = Quaternion.Euler(0f, TvMast.Yaw(p.e, p.n) * Mathf.Rad2Deg, 0f);
            var m = new Mast { e = p.e, n = p.n, y = terrain.MapHeight(p.e, p.n) - baseHeight, at = go.transform, filter = go.AddComponent<MeshFilter>(), renderer = go.AddComponent<MeshRenderer>() };
            m.own = TvWorldView.ToMesh(TvMast.Shape(TvMast.Levels - 1), "Mast far");
            m.renderer.sharedMaterial = mastMaterial;
            m.renderer.shadowCastingMode = ShadowCastingMode.Off;
            m.renderer.receiveShadows = look.shadows > 0;
            m.renderer.lightProbeUsage = LightProbeUsage.Off;
            m.renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            m.renderer.enabled = false;
            masts.Add(m);
        }
    }

    // Once a frame
    void ShowMasts()
    {
        if (masts.Count == 0) return;
        bool on = viewCamera != null && viewCamera.isActiveAndEnabled;
        Vector3 eye = on ? transform.InverseTransformPoint(viewCamera.transform.position) : Vector3.zero;
        FromScene(eye, out double eyeE, out double eyeN);
        float eyeY = eye.y - Origin.y;
        foreach (Mast m in masts)
        {
            bool known = m.asked >= 0f && Time.unscaledTime - m.asked < 0.25f && m.from != 0f;
            TvMast.Seen s = on ? TvMast.Look(data.layer, data.heights, m.e, m.n, m.y + baseHeight, eyeE, eyeN, eyeY + baseHeight, look.view, zoomFar, known ? m.from : float.NaN) : default;
            if (on && !known)
            {
                m.from = s.from;
                m.asked = Time.unscaledTime + UnityEngine.Random.Range(0f, 0.1f);       // (not all of them in the same frame)
            }
            if (m.renderer.enabled != s.shown) m.renderer.enabled = s.shown;
            if (!s.shown) continue;
            // (close by its foot stands on the ground as it is built there)
            Vector3 foot = ToScene(m.e, m.n, s.level == 0 ? GroundY(m.e, m.n) : m.y);
            m.at.localPosition = eye + (foot - eye) * s.near;
            m.at.localScale = new Vector3(s.near * s.wide, s.near, s.near * s.wide);
            // Something beyond the view has only its top drawn, and only the plainest shape can be cut
            int level = s.near < 1f ? TvMast.Levels - 1 : s.level;
            if (level != m.level)
            {
                m.level = level;
                m.filter.sharedMesh = level < mastMeshes.Length ? mastMeshes[level] : m.own;
                m.renderer.shadowCastingMode = level == 0 && look.shadows > 0 && shade == null ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }
            if (level == TvMast.Levels - 1)
            {
                TvShape shape = TvMast.Shape(level);
                int count = s.near < 1f ? TvMast.Cut(shape, s.from) : shape.triangles.Length;
                if (count != m.drawn)
                {
                    m.drawn = count;
                    // (the whole mast's bounds, so nothing has to be worked out again)
                    m.own.SetSubMesh(0, new SubMeshDescriptor(0, count) { bounds = m.own.bounds, firstVertex = 0, vertexCount = m.own.vertexCount }, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
                }
            }
            TvMast.Haze(look.view, s.near, out float start, out float end);
            mastHaze.SetFloat(FogStartId, start);
            mastHaze.SetFloat(FogEndId, end);
            float drowned = TvMast.Drowned(s.near);
            mastHaze.SetVector(HazeFootId, drowned > 0f ? new Vector4(m.at.position.y + Mathf.Max(0f, s.from) * s.near, drowned * s.near, 0f, 0f) : new Vector4(-1e6f, 1f, 0f, 0f));
            m.renderer.SetPropertyBlock(mastHaze);
        }
    }

    // Its shadow in the standing maps (RunShade)
    void ShadeMasts(RunShade shade, float reach)
    {
        foreach (Mast m in masts)
        {
            double de = m.e - playerE, dn = m.n - playerN;
            float far = reach + TvMast.Height;
            if (de * de + dn * dn > far * far) continue;
            Vector3 foot = ToScene(m.e, m.n, GroundY(m.e, m.n));
            Vector3 middle = transform.TransformPoint(foot + Vector3.up * (TvMast.Height * 0.5f));
            if (!shade.Holds(middle, TvMast.Height * 0.5f)) continue;
            shade.One(mastMeshes[0], transform.localToWorldMatrix * Matrix4x4.TRS(foot, m.at.localRotation, Vector3.one), 0);
        }
    }

    // After a change of the graphics level: shadows as the new one has them
    void MastsAgain()
    {
        foreach (Mast m in masts)
        {
            m.level = -1;
            m.renderer.receiveShadows = look.shadows > 0;
        }
    }

    void DropMasts()
    {
        foreach (Mast m in masts)
        {
            if (m.own != null) Destroy(m.own);
            if (m.at != null) Destroy(m.at.gameObject);
        }
        masts.Clear();
        foreach (Mesh m in mastMeshes) if (m != null) Destroy(m);
        if (mastMaterial != null) Destroy(mastMaterial);
    }
}
