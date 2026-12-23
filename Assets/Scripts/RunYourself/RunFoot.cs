using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// Keeps the picture of how dark the ground is round the runner (TvFoot) up to date: painted anew on a background thread when
// the runner has come some metres or new pieces stand there, a 64 KB picture handed to the graphics card (2026-12-23).
public class RunFoot
{
    const float Move = 3f;          // the picture reaches 32 m and is read to 28
    static readonly int MapId = Shader.PropertyToID("_TvFootMap"), AtId = Shader.PropertyToID("_TvFootAt");

    Texture2D map;
    Task<byte[]> work;
    Vector2 middle, nextMiddle;
    long mark, nextMark;
    bool has;

    public RunFoot()
    {
        map = new Texture2D(TvFoot.Side, TvFoot.Side, TextureFormat.R8, false, true)
        { name = "Ground by what stands on it", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
    }

    public bool Wants(Vector2 at, long what) => work == null && (!has || what != mark || (at - middle).sqrMagnitude > Move * Move);

    // at: the runner; solids and walls: the pieces' lists near by (never changed once made), all in metres from the world's anchor
    public void Begin(Vector2 at, long what, List<float[]> solids, List<float[]> walls, int size)
    {
        nextMiddle = at;
        nextMark = what;
        float left = at.x - TvFoot.Half, low = at.y - TvFoot.Half;
        work = Task.Run(() => TvFoot.Paint(left, low, solids, walls, size));
    }

    // anchor: where the solids' (0, 0) lies in the scene
    public void Step(Vector3 anchor)
    {
        if (work == null || !work.IsCompleted) return;
        Task<byte[]> done = work;
        work = null;
        // (also after a failure, so it is not tried again every frame)
        middle = nextMiddle;
        mark = nextMark;
        has = true;
        if (done.IsFaulted)
        {
            Debug.LogWarning("RunFoot: " + done.Exception?.GetBaseException().Message);
            return;
        }
        if (map == null) return;
        map.SetPixelData(done.Result, 0);
        map.Apply(false, false);
        Shader.SetGlobalTexture(MapId, map);
        Shader.SetGlobalVector(AtId, new Vector4(anchor.x + middle.x - TvFoot.Half, anchor.z + middle.y - TvFoot.Half, 1f / (TvFoot.Side * TvFoot.Dot), 1f));
    }

    public void Destroy()
    {
        Shader.SetGlobalVector(AtId, Vector4.zero);
        if (map != null) UnityEngine.Object.Destroy(map);
        map = null;
    }
}
