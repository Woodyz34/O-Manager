using UnityEngine;

// The pen while a route is drawn, and the pling when it has reached the control (2026-12-28, Anders: like a pen on a
// whiteboard). A highlighter on paper (2026-12-31, he chose it: "there must be energy in it"): it begins with the pen being
// pressed down, then follows the hand, louder and brighter the quicker it draws and calm when it slows down, and ends
// with the pen being lifted. An even sound all the way was dull. The clips are made by Docs/draw_sounds.py.
public class DrawSounds : MonoBehaviour
{
    const float PenVolume = 0.585f, StartVolume = 0.42f, EndVolume = 0.7f, PlingVolume = 0.45f;
    const float Quick = 1.1f;           // screen heights a second: as loud and bright as it gets
    const float Slowest = 0.22f;        // how loud the pen is when it hardly moves
    const float DullHz = 3000f, BrightHz = 18000f;
    const float StillAfter = 0.2f;      // seconds without a move: the pen rests
    const float LetGoAfter = 0.06f;     // seconds without the button: the pen is lifted

    static DrawSounds instance;
    AudioSource pen, bell;
    AudioLowPassFilter tone;
    AudioClip pling, start, end;
    Vector2 last;
    float lastCall = -1f, lastMove = -1f, speed, loud, pitch = 1f, bright = DullHz;
    bool down;                          // the pen is on the paper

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
            float dt = Mathf.Max(Time.unscaledDeltaTime, 0.001f);
            s.speed = Mathf.Lerp(s.speed, moved / dt, 1f - Mathf.Exp(-16f * dt));
        }
        else s.speed = 0f;
        s.last = at;
        s.lastCall = now;
    }

    public static void Done()
    {
        DrawSounds s = Get();
        s.Lift();
        s.lastMove = -1f;
        if (s.pling != null) s.bell.PlayOneShot(s.pling, Mathf.Clamp01(PlingVolume * Share));
    }

    static float Share => RunSettings.Share(RunSettings.Sound.Menus);

    void Awake()
    {
        // The pen on an object of its own: the filter takes every source on its object
        GameObject own = new GameObject("Pen");
        own.transform.SetParent(transform, false);
        pen = Source(own);
        pen.clip = Resources.Load<AudioClip>("Sounds/draw_pen");
        pen.loop = true;
        tone = own.AddComponent<AudioLowPassFilter>();
        tone.cutoffFrequency = bright;
        bell = Source(gameObject);
        start = Resources.Load<AudioClip>("Sounds/draw_start");
        end = Resources.Load<AudioClip>("Sounds/draw_end");
        pling = Resources.Load<AudioClip>("Sounds/draw_done");
    }

    static AudioSource Source(GameObject on)
    {
        AudioSource a = on.AddComponent<AudioSource>();
        a.playOnAwake = false;
        a.spatialBlend = 0f;
        return a;
    }

    void Press()
    {
        down = true;
        pitch = 1f;
        bright = DullHz;
        if (start != null) bell.PlayOneShot(start, Mathf.Clamp01(StartVolume * Share));
    }

    // The pen leaves the paper, with more of a flick the quicker it went
    void Lift()
    {
        if (!down) return;
        down = false;
        if (end != null) bell.PlayOneShot(end, Mathf.Clamp01(EndVolume * (0.45f + 0.45f * loud) * Share));
    }

    void Update()
    {
        if (pen.clip == null) return;
        float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
        bool held = lastMove > 0f && now - lastCall < LetGoAfter + dt;
        bool moving = held && now - lastMove < StillAfter;
        if (moving && !down) Press();
        else if (!held && down) Lift();

        float drive = Mathf.Pow(Mathf.Clamp01(speed / Quick), 0.75f);
        // Up quickly, down a little slower; let go: gone at once under the sound of the pen being lifted
        float want = moving && down ? Mathf.Lerp(Slowest, 1f, drive) : 0f;
        loud = Mathf.MoveTowards(loud, want, dt / (!down ? 0.03f : want > loud ? 0.06f : 0.14f));
        if (loud <= 0f)
        {
            if (pen.isPlaying) pen.Pause();
            return;
        }
        float follow = 1f - Mathf.Exp(-17f * dt);
        pitch = Mathf.Lerp(pitch, Mathf.Lerp(0.86f, 1.2f, drive), follow);
        bright = Mathf.Lerp(bright, DullHz * Mathf.Pow(BrightHz / DullHz, drive), follow);
        pen.volume = Mathf.Clamp01(loud * PenVolume * Share);
        pen.pitch = pitch;
        tone.cutoffFrequency = bright;
        if (pen.isPlaying) return;
        pen.UnPause();
        if (!pen.isPlaying) pen.Play();
    }
}
