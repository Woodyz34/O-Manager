using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

// The footprints of the runners (2026-12-30, Anders: nicer ones in the snow, and some in mud): in the snow, on muddy paths,
// in bogs and on sandy beaches. A print is one small piece of the ground, eight corners, in one mesh for them all; how it is
// pressed down is worked out by the shader (TvPrints). The newest Most prints are kept, the oldest overwritten, and only the
// new ones are sent to the graphics card.
public class RunPrints
{
    public enum Ground { Snow = 0, Mud = 1, Sand = 2, Bog = 3 }

    const int Most = 3000;
    const int Corners = 6;                                      // two along each side and two across the middle
    const float Behind = -0.36f, Before = 0.26f, Wide = 0.13f;  // metres from the foot's middle: with the heap round it, and what it drags in behind it
    const float Above = 0.055f;                                 // over the ground: a path is a strip of its own that lies up to 4.5 cm above it

    [StructLayout(LayoutKind.Sequential)]
    struct Corner
    {
        public Vector3 at, normal;
        public Color32 what;
        public Vector4 foot;
    }

    readonly Material material;
    readonly Mesh mesh;
    readonly Corner[] corners = new Corner[Most * Corners];
    int next, firstNew = -1, news;
    bool any;

    static readonly int SunId = Shader.PropertyToID("_TvPrintSun"), FineId = Shader.PropertyToID("_Fine");

    // Null when this computer can't
    public static RunPrints Create()
    {
        Shader s = Resources.Load<Shader>("Shaders/TvPrints");
        return s == null || !s.isSupported ? null : new RunPrints(s);
    }

    RunPrints(Shader s)
    {
        TvNoiseTexture.Ensure();
        material = new Material(s) { name = "Footprints" };
        mesh = new Mesh { name = "Footprints" };
        mesh.MarkDynamic();
        mesh.SetVertexBufferParams(corners.Length,
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4));
        var triangles = new ushort[Most * 12];
        for (int i = 0; i < Most; i++)
            for (int half = 0; half < 2; half++)
            {
                int t = i * 12 + half * 6, v = i * Corners + half * 2;
                triangles[t] = (ushort)v; triangles[t + 1] = (ushort)(v + 2); triangles[t + 2] = (ushort)(v + 1);
                triangles[t + 3] = (ushort)(v + 1); triangles[t + 4] = (ushort)(v + 2); triangles[t + 5] = (ushort)(v + 3);
            }
        mesh.SetIndexBufferParams(triangles.Length, IndexFormat.UInt16);
        mesh.SetIndexBufferData(triangles, 0, 0, triangles.Length);
        mesh.subMeshCount = 1;
        // (every corner at the same place at first: nothing is drawn of them)
        mesh.SetVertexBufferData(corners, 0, 0, corners.Length);
        mesh.SetSubMesh(0, new SubMeshDescriptor(0, triangles.Length), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
    }

    // A foot set down at (e, n), pointing along way (one metre long). deep: 0 .. 1
    public void Add(RunWorld world, float e, float n, bool upper, Vector2 way, bool left, Ground ground, float deep)
    {
        // The feet point a little outwards, and never quite the same
        float turn = (left ? -6f : 6f) + Random.Range(-5f, 5f), c = Mathf.Cos(turn * Mathf.Deg2Rad), s = Mathf.Sin(turn * Mathf.Deg2Rad);
        Vector2 ahead = new Vector2(way.x * c + way.y * s, way.y * c - way.x * s), right = new Vector2(ahead.y, -ahead.x);
        var what = new Color32((byte)((int)ground * 85), (byte)(Mathf.Clamp01(deep) * 255f), (byte)Random.Range(0, 256), (byte)(left ? 255 : 0));
        float middle = world.GroundY(e, n, upper);
        // How the ground leans there
        const float Reach = 0.25f;
        float dx = world.GroundY(e + Reach, n, upper) - world.GroundY(e - Reach, n, upper), dz = world.GroundY(e, n + Reach, upper) - world.GroundY(e, n - Reach, upper);
        if (Mathf.Abs(dx) > 1f || Mathf.Abs(dz) > 1f) return;       // (at the edge of a cliff or a bridge)
        Vector3 normal = new Vector3(-dx, 2f * Reach, -dz).normalized;
        int first = next * Corners;
        for (int k = 0; k < Corners; k++)
        {
            float along = k < 2 ? Behind : k < 4 ? (Behind + Before) * 0.5f : Before, across = (k & 1) == 0 ? -Wide : Wide;
            float pe = e + ahead.x * along + right.x * across, pn = n + ahead.y * along + right.y * across;
            float y = world.GroundY(pe, pn, upper);
            if (Mathf.Abs(y - middle) > 0.6f) y = middle;
            corners[first + k] = new Corner { at = world.ToScene(pe, pn, y + Above), normal = normal, what = what, foot = new Vector4(along, across, ahead.x, ahead.y) };
        }
        if (firstNew < 0) firstNew = next;
        news = Mathf.Min(news + 1, Most);
        next = (next + 1) % Most;
        any = true;
    }

    // Once a frame, for the runner's own eyes
    public void Draw(Camera eyes, Vector3 toSun, bool fine)
    {
        if (eyes == null || !any) return;
        if (news > 0)
        {
            int one = Mathf.Min(news, Most - firstNew);
            const MeshUpdateFlags Quick = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            mesh.SetVertexBufferData(corners, firstNew * Corners, firstNew * Corners, one * Corners, 0, Quick);
            if (news > one) mesh.SetVertexBufferData(corners, 0, 0, (news - one) * Corners, 0, Quick);
            firstNew = -1;
            news = 0;
        }
        material.SetVector(SunId, toSun);
        material.SetFloat(FineId, fine ? 1f : 0f);
        var rp = new RenderParams(material)
        {
            camera = eyes, layer = 0, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            worldBounds = mesh.bounds, lightProbeUsage = LightProbeUsage.Off, reflectionProbeUsage = ReflectionProbeUsage.Off
        };
        Graphics.RenderMesh(rp, mesh, 0, Matrix4x4.identity);
    }

    public void Destroy()
    {
        Object.Destroy(material);
        Object.Destroy(mesh);
    }
}
