using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// "Get ready", 3, 2, 1, GO! with start beeps before a 2D race (2026-12-20, Anders: the same as in Run it yourself).
// Built in code on its own screen layer over the race; the race is started by the callback at GO.
public class RaceCountdown : MonoBehaviour
{
    public static bool Busy { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Busy = false;

    const float ReadySeconds = 1.2f;
    const int From = 3;
    const int Rate = 44100;

    MonoBehaviour owner;
    Action go;
    TextMeshProUGUI big;
    AudioSource source;

    public static void Run(MonoBehaviour owner, Action go)
    {
        Busy = true;
        GameObject root = new GameObject("Race countdown");
        RaceCountdown countdown = root.AddComponent<RaceCountdown>();
        countdown.owner = owner;
        countdown.go = go;
        countdown.Build();
        countdown.StartCoroutine(countdown.Count());
    }

    void Build()
    {
        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900;
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        big = CourseUI.Text("Big", transform, "", 140, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(big.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1500f, 420f));
        big.raycastTarget = false;
        big.outlineWidth = 0.2f;
        big.outlineColor = new Color32(0, 0, 0, 200);
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
    }

    IEnumerator Count()
    {
        AudioClip shortBeep = Tone(1000f, 0.18f, 0.5f), longBeep = Tone(1400f, 0.75f, 0.55f);
        big.text = "Get ready";
        yield return new WaitForSecondsRealtime(ReadySeconds);
        for (int second = From; second >= 1; second--)
        {
            big.text = second.ToString();
            source.PlayOneShot(shortBeep);
            yield return new WaitForSecondsRealtime(1f);
        }
        big.text = "GO!";
        source.PlayOneShot(longBeep);
        Busy = false;
        if (owner != null) go?.Invoke();
        yield return new WaitForSecondsRealtime(1.2f);
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        // Left the race during the countdown (back to the lobby): the next race counts down again
        if (Busy && go != null) Busy = false;
    }

    // A short square-ish sine, as a small piezo beeper sounds (the same as RunSounds' start beeps)
    static AudioClip Tone(float freq, float length, float level)
    {
        float[] d = new float[(int)(length * Rate)];
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Clamp01(t / 0.005f) * Mathf.Clamp01((length - t) / 0.01f);
            float s = Mathf.Sin(2f * Mathf.PI * freq * t);
            d[i] = (s * 0.8f + Mathf.Sign(s) * 0.2f) * env * level;
        }
        AudioClip clip = AudioClip.Create("Start beep " + freq, d.Length, 1, Rate, false);
        clip.SetData(d, 0);
        return clip;
    }
}
