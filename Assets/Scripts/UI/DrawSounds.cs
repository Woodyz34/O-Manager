using UnityEngine;

// The pen while a route is drawn, and the pling when it has reached the control (2026-12-28, Anders: like a pen on a
// whiteboard). The pen is heard while the line grows, as one long, soft stroke however the hand moves (2026-12-31, Anders:
// not many small strokes): the speed changes it only slowly and a little, and a short halt is not heard. Made by
// Docs/draw_sounds.py with the tone of his own pen, and no scratching.
public class DrawSounds : MonoBehaviour
{
    const float PenVolume = 0.19f, PlingVolume = 0.45f;
    const float Quick = 0.9f;           // screen heights a second: as loud as it gets
    const float StillAfter = 0.2f;      // seconds without a move
    const float LetGoAfter = 0.06f;     // seconds without the button

    static DrawSounds instance;
    AudioSource pen, bell;
    AudioClip pling;
    Vector2 last;
    float lastCall = -1f, lastMove = -1f, speed, loud;

    static DrawSounds Get()
    {
        if (instance != null) return instance;
        GameObject go = new GameObject("Draw sounds");
        DontDestroyOnLoad(go);
        return instance = go.AddComponent<DrawSounds>();
    }

    // Ready before the first line, so it does not start with a hitch
    public static void Prepare() => Get();

    // Every frame the button is held and the line is being drawn
    public static void Drawing()
    {
        DrawSounds s = Get();
        Vector2 at = Input.mousePosition;
        float now = Time.unscaledTime;
        if (now - s.lastCall < 0.2f && Screen.height > 0)
        {
            float moved = (at - s.last).magnitude / Screen.height;
            if (moved > 0f) s.lastMove = now;
            s.speed = Mathf.Lerp(s.speed, moved / Mathf.Max(Time.unscaledDeltaTime, 0.001f), 1f - Mathf.Exp(-3f * Time.unscaledDeltaTime));
        }
        else s.speed = 0f;
        s.last = at;
        s.lastCall = now;
    }

    public static void Done()
    {
        DrawSounds s = Get();
        s.lastMove = -1f;
        if (s.pling != null) s.bell.PlayOneShot(s.pling, Mathf.Clamp01(PlingVolume * RunSettings.Share(RunSettings.Sound.Menus)));
    }

    void Awake()
    {
        pen = Source();
        pen.clip = Resources.Load<AudioClip>("Sounds/draw_pen");
        pen.loop = true;
        bell = Source();
        pling = Resources.Load<AudioClip>("Sounds/draw_done");
    }

    AudioSource Source()
    {
        AudioSource a = gameObject.AddComponent<AudioSource>();
        a.playOnAwake = false;
        a.spatialBlend = 0f;
        return a;
    }

    void Update()
    {
        if (pen.clip == null) return;
        float now = Time.unscaledTime;
        bool moving = lastMove > 0f && now - lastMove < StillAfter && now - lastCall < LetGoAfter;
        float want = moving ? Mathf.Lerp(0.75f, 1f, Mathf.Sqrt(Mathf.Clamp01(speed / Quick))) : 0f;
        loud = Mathf.MoveTowards(loud, want, Time.unscaledDeltaTime / (want > loud ? 0.12f : 0.25f));
        if (loud <= 0f)
        {
            if (pen.isPlaying) pen.Pause();
            return;
        }
        pen.volume = Mathf.Clamp01(loud * PenVolume * RunSettings.Share(RunSettings.Sound.Menus));
        pen.pitch = Mathf.Lerp(pen.pitch, Mathf.Lerp(0.96f, 1.05f, Mathf.Clamp01(speed / Quick)), 0.1f);
        if (pen.isPlaying) return;
        pen.UnPause();
        if (!pen.isPlaying) pen.Play();
    }
}
