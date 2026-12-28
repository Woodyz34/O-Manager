using System.Collections.Generic;
using UnityEngine;
using TMPro;

// How long a tail the replays draw behind each runner (2026-12-10, the user: the whole tail covers the screen in a
// normal replay; 1 minute by default, changeable, or none). Route choices views always show the whole leg.
// One setting shared by the contest replay and the in-race replay, kept in PlayerPrefs.
public static class ReplayTail
{
    const string Key = "Replay.TailIndex";
    // seconds; 0 = no tail, -1 = the whole route so far
    static readonly float[] Options = { 0f, 15f, 30f, 60f, 120f, 300f, 600f, -1f };
    const int DefaultIndex = 3;

    static int Index => Mathf.Clamp(PlayerPrefs.GetInt(Key, DefaultIndex), 0, Options.Length - 1);

    public static string Label
    {
        get
        {
            float s = Options[Index];
            if (s == 0f) return "Tail: none";
            if (s < 0f) return "Tail: whole";
            return s < 60f ? "Tail: " + (int)s + " s" : "Tail: " + (int)(s / 60f) + " min";
        }
    }

    // A slider for the tail, its length written over it (2026-12-17, Anders: a slider instead of the button that went
    // round the choices one click at a time). The same steps as before: none, 15 s ... 10 min, whole; 1 min at start.
    public static RectTransform Control(Transform parent, float height, float width, float textSize, System.Action changed)
    {
        RectTransform box = CourseUI.Rect("Tail", parent);
        CourseUI.Column(box.gameObject, 0, new RectOffset(4, 4, 0, 0));
        CourseUI.Size(box, height, width);
        TextMeshProUGUI label = CourseUI.Text("Tail text", box, Label, textSize, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Size(label, height * 0.45f);
        UnityEngine.UI.Slider slider = CourseUI.SliderControl("Tail slider", box, 0f, Options.Length - 1, Index, true, v =>
        {
            int i = Mathf.Clamp(Mathf.RoundToInt(v), 0, Options.Length - 1);
            if (i == Index) return;
            PlayerPrefs.SetInt(Key, i);
            PlayerPrefs.Save();
            label.text = Label;
            changed?.Invoke();
        });
        CourseUI.Size(slider, height * 0.55f);
        return box;
    }

    public static void Next()
    {
        PlayerPrefs.SetInt(Key, (Index + 1) % Options.Length);
        PlayerPrefs.Save();
    }

    // How long a replay goes on after the last runner is in, in units of its times: until that tail too has drawn in
    // to its end (2026-12-28, Anders: the tails froze at their length when the runners came in)
    public static float RunOut(float gamePerUnit = 1f)
    {
        float tail = Options[Index];
        return tail > 0f && gamePerUnit > 0f ? tail / gamePerUnit : 0f;
    }

    // The first point to draw: the points reached no longer than the tail ago. 'from' is the first point of the
    // runner's piece, 'last' the last point reached; 'whole' draws everything (Route choices). The tail is in race
    // seconds: 'gamePerUnit' is how many race seconds one unit of 'times' is (2026-12-17, Anders: "tailen med bara 15
    // sekunder visar typ 3 minuter ... jag vill räkna sekunderna som går på tävlingen": the in-race replay keeps real
    // seconds, 20 race seconds each, and its 15 s tail was 5 race minutes).
    public static int FirstIndex(List<float> times, int from, int last, float clock, bool whole, float gamePerUnit = 1f)
    {
        float tail = Options[Index];
        if (tail > 0f && gamePerUnit > 0f) tail /= gamePerUnit;
        if (whole || tail < 0f) return from;
        if (tail == 0f) return Mathf.Max(from, last);   // just the newest point, so the line reaches the runner
        float cut = clock - tail;
        int first = from;
        while (first < last && times[first] < cut) first++;
        // In since longer ago than the tail is long: nothing of it is left
        if (times[last] < cut) return last;
        // keep the point just before the cut so the tail's end does not jump
        return Mathf.Max(from, first - 1);
    }
}
