using UnityEngine;
using UnityEngine.Rendering;

// What Ultra does with the 3D picture once it is drawn (2026-12-28, Anders: Ultra for computers with a really good graphics
// card): sunbeams through the trees, soft shade in every hollow, true reflections in the water and the glow of the sun.
// The picture is drawn into one of its own with room for light stronger than white, and every solid thing leaves the metres
// to it in the alpha (TvNight.cginc, TvAlphaOut), so nothing is drawn twice. When everything solid and the sky are there, that
// much is copied: the water, drawn after it, mirrors what is in the copy (TvWater), and the rest is worked out from its
// metres (TvFine.shader). RunSmooth owns the picture and shows it; without what it takes (Create gives null) Ultra is
// drawn as before.
public class RunFine
{
    const int Glows = 6;                    // the glow is made in this many sizes, each half the one before
    const float Beams = 0.75f, Hollows = 0.65f, Glow = 0.5f, Mood = 1f, BeamsReach = 70f, MirrorReach = 160f;

    readonly Material material;
    readonly CommandBuffer copy = new CommandBuffer { name = "Everything solid" };
    readonly RenderTexture[] glow = new RenderTexture[Glows];
    RenderTexture scene;                    // everything solid; a: metres
    Camera eyes;                            // whose picture is being copied

    static readonly int FineId = Shader.PropertyToID("_TvFine"), SceneId = Shader.PropertyToID("_TvSceneMap"), SceneOnId = Shader.PropertyToID("_TvSceneOn"),
        AirId = Shader.PropertyToID("_TvAirMap"), GlowId = Shader.PropertyToID("_TvGlowMap"), LookId = Shader.PropertyToID("_TvFineLook"),
        StepId = Shader.PropertyToID("_TvStep"), GradeId = Shader.PropertyToID("_TvGrade"), EyeId = Shader.PropertyToID("_TvEye"), AheadId = Shader.PropertyToID("_TvAhead"),
        AsideId = Shader.PropertyToID("_TvAside"), AboveId = Shader.PropertyToID("_TvAbove");

    public static RunFine Create()
    {
        Shader s = Resources.Load<Shader>("Shaders/TvFine");
        if (s == null || !s.isSupported || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)) return null;
        return new RunFine(new Material(s) { name = "Fine picture" });
    }

    RunFine(Material m) => material = m;

    // The picture the eyes draw into; msaa: how many looks at the edges
    public RenderTexture Picture(int wide, int high, int msaa)
    {
        var picture = new RenderTexture(wide, high, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            name = "Run picture (fine)", antiAliasing = Mathf.Max(1, msaa), filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false
        };
        picture.Create();
        return picture;
    }

    public void Start(Camera eyes, RenderTexture picture)
    {
        Stop();
        this.eyes = eyes;
        scene = new RenderTexture(picture.width, picture.height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            name = "Everything solid", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false
        };
        scene.Create();
        copy.Clear();
        copy.Blit(picture, scene);
        copy.SetRenderTarget(picture);
        // (after everything solid and the sky, before the water: RunWorld.FineWater)
        eyes.AddCommandBuffer(CameraEvent.BeforeForwardAlpha, copy);
    }

    public void Stop()
    {
        if (eyes != null) eyes.RemoveCommandBuffer(CameraEvent.BeforeForwardAlpha, copy);
        eyes = null;
        if (scene != null)
        {
            scene.Release();
            Object.Destroy(scene);
            scene = null;
        }
        DrawingEnds();
    }

    // Round the eyes' own drawing only: the hand, the map and every other camera draw as ever
    public void DrawingBegins()
    {
        Shader.SetGlobalFloat(FineId, 1f);
        Shader.SetGlobalTexture(SceneId, scene);
        Shader.SetGlobalVector(SceneOnId, new Vector4(1f, MirrorReach, 0f, 0f));
    }

    public void DrawingEnds()
    {
        Shader.SetGlobalFloat(FineId, 0f);
        Shader.SetGlobalVector(SceneOnId, Vector4.zero);
    }

    // The finished picture, on the screen
    public void Finish(RenderTexture picture, RenderTexture target, bool night)
    {
        if (scene == null || eyes == null || picture == null)
        {
            Graphics.Blit(picture, target);
            return;
        }
        Transform t = eyes.transform;
        float high = Mathf.Tan(eyes.fieldOfView * 0.5f * Mathf.Deg2Rad), wide = high * picture.width / picture.height;
        material.SetVector(EyeId, t.position);
        material.SetVector(AheadId, t.forward);
        material.SetVector(AsideId, t.right * wide);
        material.SetVector(AboveId, t.up * high);
        // (no sunbeams by night, when the shadow maps are not made either)
        material.SetVector(LookId, new Vector4(night ? 0f : Beams, Hollows, Glow, BeamsReach));
        material.SetTexture(SceneId, scene);
        material.SetFloat(GradeId, Mood);

        int w = Mathf.Max(1, picture.width / 2), h = Mathf.Max(1, picture.height / 2);
        RenderTexture air = Half(w, h), air2 = Half(w, h);
        Graphics.Blit(picture, air, material, 0);
        material.SetVector(StepId, new Vector4(1f, 0f, 0f, 0f));
        Graphics.Blit(air, air2, material, 1);
        material.SetVector(StepId, new Vector4(0f, 1f, 0f, 0f));
        Graphics.Blit(air2, air, material, 1);

        RenderTexture from = picture;
        for (int i = 0; i < Glows; i++)
        {
            glow[i] = Half(Mathf.Max(2, picture.width >> (i + 1)), Mathf.Max(2, picture.height >> (i + 1)));
            Graphics.Blit(from, glow[i], material, i == 0 ? 2 : 3);
            from = glow[i];
        }
        for (int i = Glows - 1; i > 0; i--) Graphics.Blit(glow[i], glow[i - 1], material, 4);

        material.SetTexture(AirId, air);
        material.SetTexture(GlowId, glow[0]);
        Graphics.Blit(picture, target, material, 5);
        for (int i = 0; i < Glows; i++)
        {
            RenderTexture.ReleaseTemporary(glow[i]);
            glow[i] = null;
        }
        RenderTexture.ReleaseTemporary(air);
        RenderTexture.ReleaseTemporary(air2);
    }

    static RenderTexture Half(int w, int h)
    {
        RenderTexture t = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        t.filterMode = FilterMode.Bilinear;
        t.wrapMode = TextureWrapMode.Clamp;
        return t;
    }

    public void Destroy()
    {
        Stop();
        copy.Release();
        Object.Destroy(material);
    }
}
