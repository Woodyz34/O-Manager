using System.Collections.Generic;
using UnityEngine;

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

    public static void Next()
    {
        PlayerPrefs.SetInt(Key, (Index + 1) % Options.Length);
        PlayerPrefs.Save();
    }

    // The first point to draw: the points reached no longer than the tail ago. 'from' is the first point of the
    // runner's piece, 'last' the last point reached; 'whole' draws everything (Route choices).
    public static int FirstIndex(List<float> times, int from, int last, float clock, bool whole)
    {
        float tail = Options[Index];
        if (whole || tail < 0f) return from;
        if (tail == 0f) return Mathf.Max(from, last);   // just the newest point, so the line reaches the runner
        float cut = clock - tail;
        int first = from;
        while (first < last && times[first] < cut) first++;
        // keep the point just before the cut so the tail's end does not jump
        return Mathf.Max(from, first - 1);
    }
}
