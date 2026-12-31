using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// Hands the light out of the lit windows at night (TvWindowLight) to the shaders (TvNight.cginc), as a map round the camera. It
// is made on a thread of its own, again when the runner has come some way or other houses stand round them; the map before is
// used until then, so nothing waits and nothing goes dark. One for each world (the run-yourself world, a TV control).
// The same on every graphics level: it is one look in one picture for each pixel, and nobody should see more than another.
public class WindowLights
{
    const int Squares = 512;
    const float Square = 0.5f, Move = 20f;      // m: a square's side; how far the camera goes before it is made again
    // How bright: 1 is a lit pane's own glow (TV_GLOW_WINDOW). An eye used to the dark sees more of it than it truly gives
    const float Strength = 7f;

    static readonly int MapId = Shader.PropertyToID("_TvWindowMap"), AtId = Shader.PropertyToID("_TvWindowAt"), LevelId = Shader.PropertyToID("_TvWindowLevel");

    Texture2D picture;
    ushort[] pixels;
    float[] sums;
    // (used again and again, never while a map is being made from them: no garbage as the runner goes through a town)
    readonly List<float> windows = new List<float>(), walls = new List<float>();
    Task making;
    int madeOf = int.MinValue, makingOf;        // the version of the windows
    Vector2 mid, makingMid;                     // the map's middle
    Vector3 corner, makingCorner;               // its corner, and the height it counts from
    bool any, makingAny;

    // version: goes up when the windows change. around: the camera, in the world's own space, that lies at `origin` in the scene
    // gather: fills the lists (TvWindowLight.Find), asked only when a new map is begun
    public void Show(int version, Vector3 around, Vector3 origin, Action<List<float>, List<float>> gather)
    {
        if (making != null && making.IsCompleted)
        {
            if (making.IsFaulted) Debug.LogWarning("WindowLights: " + making.Exception?.GetBaseException().Message);
            else
            {
                if (makingAny)
                {
                    if (picture == null)
                        picture = new Texture2D(Squares, Squares, TextureFormat.RGBAHalf, false, true) { name = "Window light", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                    picture.SetPixelData(pixels, 0);
                    picture.Apply(false, false);
                }
                any = makingAny;
                corner = makingCorner;
            }
            // (also after a fault: not tried again until something changes)
            madeOf = makingOf;
            mid = makingMid;
            making = null;
        }
        var at = new Vector2(around.x, around.z);
        if (making == null && (madeOf != version || (at - mid).sqrMagnitude > Move * Move)) Begin(version, around, gather);
        if (!any || picture == null)
        {
            Off();
            return;
        }
        Shader.SetGlobalTexture(MapId, picture);
        Shader.SetGlobalVector(AtId, new Vector4(corner.x + origin.x, corner.z + origin.z, 1f / (Squares * Square), Strength));
        Shader.SetGlobalFloat(LevelId, corner.y + origin.y);
    }

    void Begin(int version, Vector3 around, Action<List<float>, List<float>> gather)
    {
        windows.Clear();
        walls.Clear();
        gather(windows, walls);
        float half = Squares * Square * 0.5f;
        // (the squares stay where they are in the world, so nothing shifts when the map moves on)
        makingCorner = new Vector3(Mathf.Floor((around.x - half) / Square) * Square, around.y, Mathf.Floor((around.z - half) / Square) * Square);
        makingMid = new Vector2(around.x, around.z);
        makingOf = version;
        makingAny = windows.Count > 0;
        if (!makingAny)
        {
            making = Task.CompletedTask;
            return;
        }
        pixels ??= new ushort[Squares * Squares * 4];
        sums ??= new float[Squares * Squares * 4];
        Vector3 from = makingCorner;
        making = Task.Run(() =>
        {
            TvWindowLight.Bake(sums, Squares, Square, from.x, from.z, from.y, windows, walls);
            for (int i = 0; i < sums.Length; i++) pixels[i] = sums[i] == 0f ? (ushort)0 : Mathf.FloatToHalf(sums[i]);
        });
    }

    public static void Off() => Shader.SetGlobalVector(AtId, Vector4.zero);

    public void Destroy()
    {
        Off();
        if (picture != null) UnityEngine.Object.Destroy(picture);
        picture = null;
        any = false;
    }
}
