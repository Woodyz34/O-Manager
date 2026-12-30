using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The people's meshes and pictures (Resources/People, made by Docs/people/build_people.py) and their material
// (TvPeople.shader), 2026-12-23. Ensure() reads them on the main thread the first time a 3D world is made; after that
// bodies are put together on any thread (TvPeopleData, TvHuman). ToMesh hands a finished person to Unity.
public static class TvPeopleMaterial
{
    static Shader shader;
    static Texture2D picture, relief, hair;

    public static void Ensure()
    {
        TvNoiseTexture.Ensure();
        if (TvPeopleData.Ready) return;
        var file = Resources.Load<TextAsset>("People/People");
        if (file == null) { Debug.LogError("Resources/People/People.bytes is missing: no people in the 3D views"); return; }
        try { TvPeopleData.Load(file.bytes); }
        catch (Exception e) { Debug.LogError("People.bytes: " + e.Message); }
        Resources.UnloadAsset(file);
    }

    // A material for people. reliefTo: how far off (metres) folds, pores and hair still have a relief (0: none)
    public static Material New(float reliefTo = 14f)
    {
        Ensure();
        if (shader == null) shader = Resources.Load<Shader>("Shaders/TvPeople");
        if (shader == null) shader = Shader.Find("O-Manager/TvPeople");
        if (picture == null) picture = Resources.Load<Texture2D>("People/PeopleAtlas");
        if (relief == null) relief = Resources.Load<Texture2D>("People/PeopleRelief");
        if (hair == null) hair = Resources.Load<Texture2D>("People/PeopleHair");
        var m = new Material(shader != null ? shader : Shader.Find("Legacy Shaders/Transparent/Cutout/Diffuse")) { name = "People" };
        m.mainTexture = picture;
        m.SetTexture("_Relief", relief);
        m.SetTexture("_HairTex", hair);
        m.SetFloat("_ReliefReach", Mathf.Max(0.01f, reliefTo));
        return m;
    }

    // ---- Meshes ----

    // 28 bytes a corner: the place, the normal in signed bytes, the colour and kind, the picture's place in 16 bits
    // each, the second colour
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Corner { public Vector3 p; public TvWorldView.PackedNormal n; public Color32 c; public ushort u, v; public float tint; }

    static readonly VertexAttributeDescriptor[] Layout =
    {
        new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
        new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.UNorm16, 2),
        new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 1),
    };

    // A person standing still, as Unity wants it: made on a background thread, handed over with ToMesh
    public class Arrays
    {
        public Corner[] corners;
        public ushort[] triangles;
        public Bounds bounds;

        public Arrays(TvPeopleShape s)
        {
            int n = s.tints.Length;
            corners = new Corner[n];
            Vector3 lo = Vector3.one * float.MaxValue, hi = -lo;
            for (int i = 0; i < n; i++)
            {
                var p = new Vector3(s.positions[i * 3], s.positions[i * 3 + 1], s.positions[i * 3 + 2]);
                lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                corners[i] = new Corner
                {
                    p = p,
                    n = new TvWorldView.PackedNormal(s.normals[i * 3], s.normals[i * 3 + 1], s.normals[i * 3 + 2]),
                    c = new Color32(s.colors[i * 4], s.colors[i * 4 + 1], s.colors[i * 4 + 2], s.colors[i * 4 + 3]),
                    u = (ushort)(s.uvs[i * 2] * 65535f + 0.5f),
                    v = (ushort)(s.uvs[i * 2 + 1] * 65535f + 0.5f),
                    tint = s.tints[i]
                };
            }
            if (n > 0) bounds.SetMinMax(lo, hi);
            triangles = new ushort[s.triangles.Length];
            for (int i = 0; i < triangles.Length; i++) triangles[i] = (ushort)s.triangles[i];
        }
    }

    public static Mesh ToMesh(Arrays a, string name)
    {
        const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;
        var mesh = new Mesh { name = name };
        mesh.SetVertexBufferParams(a.corners.Length, Layout);
        mesh.SetVertexBufferData(a.corners, 0, 0, a.corners.Length, 0, Quiet);
        mesh.SetIndexBufferParams(a.triangles.Length, IndexFormat.UInt16);
        mesh.SetIndexBufferData(a.triangles, 0, 0, a.triangles.Length, Quiet);
        mesh.subMeshCount = 1;
        mesh.SetSubMesh(0, new SubMeshDescriptor(0, a.triangles.Length) { bounds = a.bounds, vertexCount = a.corners.Length }, Quiet);
        mesh.bounds = a.bounds;
        return mesh;
    }

    // A level of a body in its rest pose, hung on its bones (a runner). Made in two steps: the slow one, SkinnedParts, may
    // run on any thread (2026-12-30: a hundred runners came into the world in one long stop)
    public static Mesh Skinned(TvHuman.Body body, int level, Matrix4x4[] bind, TvHandGrip.Kind[] grips = null) => new SkinnedParts(body, level, grips).ToMesh(bind);

    public class SkinnedParts
    {
        readonly int level;
        readonly Vector3[] vertices, normals;
        readonly Color32[] colors;
        readonly Vector2[] uv, tint;
        readonly BoneWeight[] weights;
        readonly int[] triangles;
        readonly List<(string name, Vector3[] moves, Vector3[] turns)> shapes = new List<(string, Vector3[], Vector3[])>();

        public SkinnedParts(TvHuman.Body body, int level, TvHandGrip.Kind[] grips)
        {
            this.level = level;
            TvPeopleData.Skin s = body.Skin(level);
            int n = s.Corners;
            vertices = new Vector3[n];
            normals = new Vector3[n];
            colors = new Color32[n];
            uv = new Vector2[n];
            tint = new Vector2[n];
            weights = new BoneWeight[n];
            triangles = s.tri;
            for (int i = 0; i < n; i++)
            {
                vertices[i] = new Vector3(s.pos[i * 3], s.pos[i * 3 + 1], s.pos[i * 3 + 2]);
                normals[i] = new Vector3(s.nrm[i * 3], s.nrm[i * 3 + 1], s.nrm[i * 3 + 2]);
                colors[i] = new Color32(s.col[i * 4], s.col[i * 4 + 1], s.col[i * 4 + 2], s.col[i * 4 + 3]);
                uv[i] = new Vector2(s.uv[i * 2], s.uv[i * 2 + 1]);
                tint[i] = new Vector2(s.tint[i], 0f);
                float w = s.weight[i] / 255f;
                weights[i] = w >= 0.999f
                    ? new BoneWeight { boneIndex0 = s.bones[i * 2], weight0 = 1f }
                    : new BoneWeight { boneIndex0 = s.bones[i * 2], weight0 = w, boneIndex1 = s.bones[i * 2 + 1], weight1 = 1f - w };
            }
            // The hands holding something: two shapes each, the left hand first
            if (grips != null)
                foreach (TvHandGrip.Kind grip in grips)
                    for (int i = 0; i < 2; i++)
                    {
                        var dp = new float[n * 3];
                        var dn = new float[n * 3];
                        TvHandGrip.Shape(body, level, grip, i, dp, dn);
                        var moves = new Vector3[n];
                        var turns = new Vector3[n];
                        for (int v = 0; v < n; v++)
                        {
                            moves[v] = new Vector3(dp[v * 3], dp[v * 3 + 1], dp[v * 3 + 2]);
                            turns[v] = new Vector3(dn[v * 3], dn[v * 3 + 1], dn[v * 3 + 2]);
                        }
                        shapes.Add((grip + (i == 0 ? " left" : " right"), moves, turns));
                    }
        }

        public Mesh ToMesh(Matrix4x4[] bind)
        {
            var mesh = new Mesh { name = "Runner " + level };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.colors32 = colors;
            mesh.uv = uv;
            mesh.uv2 = tint;
            mesh.triangles = triangles;
            mesh.boneWeights = weights;
            mesh.bindposes = bind;
            mesh.RecalculateBounds();
            foreach (var s in shapes) mesh.AddBlendShapeFrame(s.name, 100f, s.moves, s.turns, null);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
