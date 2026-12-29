using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// What a TV control hears while it is on the air (2026-12-28, Anders: birds, water, people running, everything a TV
// control could pick up; but when very many come at once there is to be only one sound, not many on top of each other):
//   the birds and streams of the place (RunAmbience, from the camera),
//   the steps of ONE runner at a time, on the ground it runs on: the one nearest the control, kept until it has gone by,
//   and the beep of the punching unit, never two within a moment of each other.
// Everything fades in with the picture and out with it. One for the whole race, whichever control is shown.
public class TvSounds : MonoBehaviour
{
    const float Fade = 0.6f;            // seconds
    const float HeardWithin = 26f;      // metres from the control's microphone
    const float KeepWithin = 16f;       // the runner heard now stays the one until it is this far off ...
    const float MuchNearer = 7f;        // ... or another is this much nearer
    const float BeepGap = 0.45f;        // seconds
    const float PunchHeard = 1f;        // a punch longer ago than this (seen first after it) makes no beep

    TvWorldView view;
    TvWorldData.Data data;
    RunAmbience birds;
    RunSounds sounds;
    Task<RunTerrain> ground;
    float air, near;

    TvStickFigure heard;
    int lastStep;
    float lastBeep = -10f;
    readonly Dictionary<TvStickFigure, float> beeped = new Dictionary<TvStickFigure, float>();

    public static TvSounds Create()
    {
        TvSounds t = new GameObject("TV sounds").AddComponent<TvSounds>();
        t.sounds = RunSounds.Create(t.transform, false, 11);
        t.sounds.air = 0f;
        return t;
    }

    // Every frame: the world on the air now, or null
    public void Hear(TvWorldView now)
    {
        if (now != null && now != view)
        {
            view = now;
            heard = null;
            beeped.Clear();
            near = 0f;
            // Punches from before this picture came on are not heard
            foreach (TvStickFigure f in now.Figures) beeped[f] = f.punchedAt;
            if (now.data != null && (data == null || data.mapId != now.data.mapId)) NewMap(now.data);
            else if (birds != null) birds.Moved();
        }
        air = Mathf.MoveTowards(air, now != null ? 1f : 0f, Time.unscaledDeltaTime / Fade);
        if (EscMenu.IsOpen) air = Mathf.Min(air, 0.15f);
        if (birds != null)
        {
            birds.level = air;
            if (birds.gameObject.activeSelf != (air > 0f)) birds.gameObject.SetActive(air > 0f);
        }
        if (now != null)
        {
            Steps(now);
            Beeps(now);
        }
        sounds.air = air;
        sounds.near = near;
    }

    void NewMap(TvWorldData.Data d)
    {
        data = d;
        if (birds != null) Destroy(birds.gameObject);
        birds = RunAmbience.Create(transform, () => view != null ? view.cam : null, Place, d.layer, d.heights, d.town != null);
        ground = Task.Run(() => new RunTerrain(d.layer, d.heights, d.speeds, d.town));
    }

    void Place(Vector3 at, out double e, out double n)
    {
        Vector3 from = view != null ? view.transform.position : Vector3.zero;
        e = (view != null ? view.control.e : 0) + (at.x - from.x);
        n = (view != null ? view.control.n : 0) + (at.z - from.z);
    }

    static float Off(TvStickFigure f) => new Vector2(f.position.x, f.position.z).magnitude;

    void Steps(TvWorldView v)
    {
        TvStickFigure nearest = null;
        float best = HeardWithin;
        bool there = false;
        foreach (TvStickFigure f in v.Figures)
        {
            if (f == heard) there = true;
            if (f.Pace < 0.6f) continue;
            float d = Off(f);
            if (d < best) { best = d; nearest = f; }
        }
        float off = there ? Off(heard) : float.MaxValue;
        bool keep = there && heard.Pace >= 0.6f && (off < KeepWithin || nearest == heard) && off - best < MuchNearer;
        if (!keep && nearest != heard)
        {
            heard = nearest;
            lastStep = heard != null ? StepOf(heard) : 0;
        }
        if (heard == null || heard.Pace < 0.6f) return;
        off = Off(heard);
        near = Mathf.Lerp(near, Mathf.Pow(Mathf.Clamp01(1f - off / HeardWithin), 0.8f), 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
        int step = StepOf(heard);
        if (step == lastStep) return;
        lastStep = step;
        RunTerrain.Surface surface = RunTerrain.Surface.Forest;
        if (ground != null && ground.Status == TaskStatus.RanToCompletion)
            surface = ground.Result.At(v.control.e + heard.position.x, v.control.n + heard.position.z).surface;
        sounds.Footstep(surface, Mathf.Clamp01(heard.Pace / 5f));
    }

    // Two steps to a round of the stride
    static int StepOf(TvStickFigure f) => Mathf.FloorToInt(f.phase / Mathf.PI);

    void Beeps(TvWorldView v)
    {
        foreach (TvStickFigure f in v.Figures)
        {
            if (!f.everPunched) continue;
            if (beeped.TryGetValue(f, out float was) && Mathf.Approximately(was, f.punchedAt)) continue;
            beeped[f] = f.punchedAt;
            float now = Time.unscaledTime;
            if (now - f.punchedAt > PunchHeard || now - lastBeep < BeepGap) continue;
            lastBeep = now;
            if (f.finishing) sounds.Finish();
            else sounds.Punch();
        }
    }
}
