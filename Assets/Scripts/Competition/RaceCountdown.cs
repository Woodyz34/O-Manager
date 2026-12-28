using System;
using System.Collections;
using System.Collections.Generic;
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
    AudioClip shortBeep, longBeep;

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
        TextEdge.Add(big, 6f);
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
    }

    IEnumerator Count()
    {
        shortBeep = Tone(1000f, 0.18f, 0.5f);
        longBeep = Tone(1400f, 0.75f, 0.55f);
        big.text = "Get ready";
        yield return new WaitForSecondsRealtime(ReadySeconds);
        for (int second = From; second >= 1; second--)
        {
            big.text = second.ToString();
            source.PlayOneShot(shortBeep, RunSettings.Share(RunSettings.Sound.Beeps));
            yield return new WaitForSecondsRealtime(1f);
        }
        big.text = "GO!";
        source.PlayOneShot(longBeep, RunSettings.Share(RunSettings.Sound.Beeps));
        Busy = false;
        if (owner != null) go?.Invoke();
        yield return new WaitForSecondsRealtime(1.2f);
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        // Left the race during the countdown (back to the lobby): the next race counts down again
        if (Busy && go != null) Busy = false;
        // Made for this countdown only
        if (shortBeep != null) Destroy(shortBeep);
        if (longBeep != null) Destroy(longBeep);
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

// The route choice game and route analysis start with the same countdown, but nobody runs in them: while it counts the
// screen must not look like a race about to start (2026-12-21, Anders: the runner's dot and name at the start, the
// eraser button top left and a pencil for a mouse pointer). Hidden from just before "Get ready"; at GO route analysis
// gets them back (its players draw the course), the route choice game keeps them hidden until it ends (RouteChoiceView).
public static class CountdownLook
{
    static readonly List<GameObject> hidden = new List<GameObject>();
    static bool runnersHidden;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { hidden.Clear(); runnersHidden = false; }

    public static void Begin(AgentMovement agent)
    {
        if (!RouteChoiceGame.On && !RouteAnalysis.On) return;
        if (agent != null && agent.manualPathDrawer != null) agent.manualPathDrawer.timeToDraw = false;
        RouteCompareView.HideRunners(true);
        runnersHidden = true;
        Hide(GameObject.Find("UndoButton"));
        // The race clock
        foreach (Text box in UnityEngine.Object.FindObjectsByType<Text>(FindObjectsSortMode.None))
            if (box.name == "Sekunder" && box.transform.parent != null) Hide(box.transform.parent.gameObject);
    }

    // At GO
    public static void Go()
    {
        if (RouteChoiceGame.On) return;
        Restore();
    }

    // Everything hidden comes back (route analysis at GO, the route choice game when its view goes)
    public static void Restore()
    {
        foreach (GameObject go in hidden) if (go != null) go.SetActive(true);
        hidden.Clear();
        if (runnersHidden) RouteCompareView.HideRunners(false);
        runnersHidden = false;
    }

    static void Hide(GameObject go)
    {
        if (go == null || !go.activeSelf) return;
        go.SetActive(false);
        hidden.Add(go);
    }
}
