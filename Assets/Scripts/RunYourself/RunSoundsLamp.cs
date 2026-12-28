using UnityEngine;

// Night-O's lamps (RunSessionLamp, 2026-12-28): the lantern's glass breaking, its splinters and its door, the match struck and
// blown out. Made in code (LampSounds, plain C#); the break has the real glass of the ice recordings under it.
public partial class RunSounds
{
    AudioClip[] lampBreak, lampClink, lampDoor, lampStrike, lampPuff, lampBox, lampGlass;
    AudioSource lampSource, lampHigh;

    void MakeLamp()
    {
        if (lampSource != null) return;
        lampSource = Source(0.85f, RunSettings.Sound.Steps);
        lampHigh = Source(0.6f, RunSettings.Sound.Steps);
        lampHigh.pitch = 1.7f;
        lampBreak = Made("lamp break", 2, i => LampSounds.Break(i));
        lampClink = Made("glass clink", 5, i => LampSounds.Clink(i));
        lampDoor = Made("lamp door", 3, i => LampSounds.Door(i));
        lampStrike = Made("match strike", 3, i => LampSounds.Strike(i));
        lampPuff = Made("puff", 3, i => LampSounds.Puff(i));
        lampBox = Made("matchbox", 2, i => LampSounds.Box(i));
        lampGlass = Load("ice_crack", 5);
    }

    void Lamp(AudioClip[] clips, float level)
    {
        AudioClip clip = Pick(clips);
        if (clip != null && level > 0.02f) lampSource.PlayOneShot(clip, Mathf.Clamp01(level));
    }

    public void LampBreak(float level)
    {
        MakeLamp();
        Lamp(lampBreak, level);
        AudioClip glass = Pick(lampGlass);
        if (glass != null && level > 0.02f) lampHigh.PlayOneShot(glass, Mathf.Clamp01(level));
    }

    public void GlassClink(float level) { MakeLamp(); Lamp(lampClink, level); }
    public void LampDoor(float level) { MakeLamp(); Lamp(lampDoor, level); }
    public void MatchStrike() { MakeLamp(); Lamp(lampStrike, 0.9f); }
    public void MatchBox() { MakeLamp(); Lamp(lampBox, 0.6f); }
    public void Puff() { MakeLamp(); Lamp(lampPuff, 0.8f); }
}

public static class LampSounds
{
    const int Rate = 44100;

    static float N(System.Random r) => (float)r.NextDouble() * 2f - 1f;

    static float[] Level(float[] d, float peak)
    {
        float max = 0.0001f;
        foreach (float v in d) max = Mathf.Max(max, Mathf.Abs(v));
        for (int i = 0; i < d.Length; i++) d[i] *= peak / max;
        // (no click at the end)
        int tail = Mathf.Min(d.Length, 400);
        for (int i = 0; i < tail; i++) d[d.Length - 1 - i] *= i / (float)tail;
        return d;
    }

    // One piece of glass or metal ringing: partials that are not whole multiples, the high ones dying first
    static void Ring(float[] d, System.Random r, float at, float freq, float seconds, float level, float[] partials)
    {
        int from = (int)(at * Rate);
        for (int p = 0; p < partials.Length; p++)
        {
            float f = freq * partials[p] * (1f + 0.02f * N(r));
            if (f > 17000f) continue;
            float w = 2f * Mathf.PI * f / Rate, fall = 1f / (seconds / (1f + p * 0.7f) * Rate), a = level / (1f + p * 0.8f), phase = (float)r.NextDouble() * 6.28f;
            int n = Mathf.Min(d.Length - from, (int)(seconds * 5f * Rate));
            for (int i = 0; i < n; i++)
            {
                float env = Mathf.Exp(-i * fall) * Mathf.Min(1f, i / 24f);
                d[from + i] += Mathf.Sin(w * i + phase) * env * a;
            }
        }
    }

    static readonly float[] Glass = { 1f, 2.32f, 4.25f, 6.63f, 9.38f }, Iron = { 1f, 1.62f, 2.41f, 3.27f, 4.9f };

    // The lantern hits the ground: a dull knock of iron, the panes going, and splinters falling for a while
    public static float[] Break(int k)
    {
        var r = new System.Random(900 + k);
        var d = new float[(int)(1.5f * Rate)];
        Ring(d, r, 0f, 310f + 40f * k, 0.05f, 0.7f, Iron);
        Ring(d, r, 0f, 940f, 0.035f, 0.4f, Iron);
        // The crash: hissing glass, bright, gone in a tenth of a second
        float last = 0f;
        for (int i = 0; i < 0.32f * Rate; i++)
        {
            float t = i / (float)Rate, x = N(r), high = x - last;
            last = x;
            d[i + 300] += high * (Mathf.Exp(-t * 34f) * 0.6f + Mathf.Exp(-t * 12f) * 0.12f);
        }
        for (int j = 0; j < 46; j++)
        {
            // most at once, the last ones a second later
            float u = (float)r.NextDouble(), at = 0.006f + u * u * u * 1.05f;
            Ring(d, r, at, 2300f + 3800f * (float)r.NextDouble(), 0.012f + 0.035f * (float)r.NextDouble(), (0.10f + 0.24f * (float)r.NextDouble()) * (1f - 0.6f * u), Glass);
        }
        return Level(d, 0.9f);
    }

    // Two pieces of glass against each other
    public static float[] Clink(int k)
    {
        var r = new System.Random(930 + k);
        var d = new float[(int)(0.4f * Rate)];
        float f = 2700f + 420f * k;
        Ring(d, r, 0f, f, 0.045f, 0.6f, Glass);
        Ring(d, r, 0.035f + 0.02f * (float)r.NextDouble(), f * 1.21f, 0.035f, 0.35f, Glass);
        return Level(d, 0.6f);
    }

    // The little iron door: a short squeak of the hinge and a latch
    public static float[] Door(int k)
    {
        var r = new System.Random(950 + k);
        var d = new float[(int)(0.42f * Rate)];
        float phase = 0f;
        for (int i = 0; i < 0.26f * Rate; i++)
        {
            float t = i / (0.26f * Rate), f = 1150f + 90f * k + 420f * t + 60f * Mathf.Sin(t * 31f);
            phase += f / Rate;
            // stick and slip: the squeak is a row of small jerks
            float jerk = Mathf.Repeat(t * 26f, 1f), saw = Mathf.Repeat(phase, 1f) * 2f - 1f;
            d[i] = saw * Mathf.Exp(-jerk * 3f) * Mathf.Sin(Mathf.PI * t) * 0.16f;
        }
        Ring(d, r, 0.27f, 1500f, 0.018f, 0.5f, Iron);
        Ring(d, r, 0.285f, 2250f, 0.012f, 0.3f, Iron);
        return Level(d, 0.5f);
    }

    // The match: the scrape along the box, the head catching with a rush of air, then a soft flame
    public static float[] Strike(int k)
    {
        var r = new System.Random(970 + k);
        var d = new float[(int)(0.95f * Rate)];
        float a = 0f, b = 0f, c = 0f, grit = 1f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate, x = N(r);
            if (i % 60 == 0) grit = 0.35f + 0.65f * (float)r.NextDouble();
            a += (x - a) * 0.55f;
            b += (x - b) * 0.14f;
            c += (x - c) * 0.03f;
            float scrape = t < 0.13f ? Mathf.Sin(Mathf.PI * Mathf.Min(1f, t / 0.13f * 0.8f + 0.1f)) : 0f;
            float u = t - 0.11f, flare = u < 0f ? 0f : Mathf.Min(1f, u / 0.03f) * Mathf.Exp(-u * 7.5f);
            float burn = u < 0f ? 0f : Mathf.Min(1f, u / 0.15f) * Mathf.Exp(-u * 3.2f);
            d[i] = (x - a) * scrape * grit * 0.75f + (a - c) * flare * 0.8f + (b - c) * burn * 0.5f * (0.7f + 0.3f * grit);
        }
        return Level(d, 0.8f);
    }

    // Blown out: a short breath over the lips
    public static float[] Puff(int k)
    {
        var r = new System.Random(990 + k);
        var d = new float[(int)(0.34f * Rate)];
        float a = 0f, b = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)d.Length, x = N(r), env = Mathf.Min(1f, t / 0.12f) * Mathf.Pow(1f - t, 1.7f);
            a += (x - a) * (0.32f - 0.16f * t);
            b += (a - b) * 0.055f;
            d[i] = (a - b) * env;
        }
        return Level(d, 0.7f);
    }

    // The matches rattling as the box is pushed open
    public static float[] Box(int k)
    {
        var r = new System.Random(1010 + k);
        var d = new float[(int)(0.36f * Rate)];
        float a = 0f, b = 0f;
        for (int i = 0; i < 0.16f * Rate; i++)
        {
            float t = i / (0.16f * Rate), x = N(r);
            a += (x - a) * 0.3f;
            b += (a - b) * 0.08f;
            d[i] = (a - b) * Mathf.Sin(Mathf.PI * t) * 0.35f;
        }
        for (int j = 0; j < 11; j++) Ring(d, r, 0.03f + 0.26f * (float)r.NextDouble(), 1300f + 1500f * (float)r.NextDouble(), 0.004f, 0.25f + 0.25f * (float)r.NextDouble(), Iron);
        return Level(d, 0.55f);
    }
}
