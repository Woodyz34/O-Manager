using UnityEngine;
using UnityEngine.Rendering;

// The pollen, seeds and dust in the forest's air on High and Ultra (2026-12-30, from Anders' list of what makes a game look
// better): some hundred small squares in one mesh, one call to the graphics card, moved by the shader (TvMotes). By summer
// days only: not at night, nor in the snow.
public class RunMotes
{
    const float Box = 8f;          // metres: the side of the box round the eyes that they float in
    const float Strength = 1.8f;

    readonly Material material;
    readonly Mesh mesh;
    int count;

    static readonly int LookId = Shader.PropertyToID("_TvMotes");

    // How many there are on a level (RunSettings.Quality); fewer in a town's streets
    public static int For(int quality, bool town) => (quality >= 3 ? 1000 : quality == 2 ? 450 : 0) / (town ? 3 : 1);

    // Null when this computer can't
    public static RunMotes Create()
    {
        Shader s = Resources.Load<Shader>("Shaders/TvMotes");
        return s == null || !s.isSupported ? null : new RunMotes(s);
    }

    RunMotes(Shader s)
    {
        material = new Material(s) { name = "Motes" };
        mesh = new Mesh { name = "Motes" };
    }

    public void SetUp(int many)
    {
        if (many == count) return;
        count = many;
        var places = new Vector3[many * 4];
        var corners = new Vector2[many * 4];
        var triangles = new int[many * 6];
        var random = new System.Random(7);
        for (int i = 0; i < many; i++)
        {
            var at = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
            for (int k = 0; k < 4; k++)
            {
                places[i * 4 + k] = at;
                corners[i * 4 + k] = new Vector2(k == 0 || k == 3 ? -1f : 1f, k < 2 ? -1f : 1f);
            }
            int t = i * 6, v = i * 4;
            triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
            triangles[t + 3] = v; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
        }
        mesh.Clear();
        mesh.vertices = places;
        mesh.uv = corners;
        mesh.triangles = triangles;
        // (the shader moves them: they are never outside the picture as a whole)
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
    }

    // Once a frame, for the runner's own eyes
    public void Draw(Camera eyes)
    {
        if (eyes == null || count == 0) return;
        float dot = 2f * Mathf.Tan(eyes.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, eyes.pixelHeight);
        material.SetVector(LookId, new Vector4(Time.time % 3600f, Strength, Box, dot));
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
