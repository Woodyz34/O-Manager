using System;

// The winter sounds of run-yourself, made by code (no recordings): packing a snowball, a ball that hits someone, being
// hit, steps in snow and on ice. Plain C# (no UnityEngine) so the same code can write test WAV files outside Unity.
// 2026-12-17, Anders: three choices each for packing, a hit and being hit; he picks the best one (Run settings).
public static class SnowSounds
{
    public const int Rate = 44100;
    public const int Choices = 3;
    public static readonly string[] PackNames = { "Crisp", "Soft pats", "Scoop" };
    public static readonly string[] HitNames = { "Puff", "Splat", "Plop + ding" };
    public static readonly string[] GotHitNames = { "Thud", "Face splat", "Snow falls" };

    // ---- The three choices ----

    // Packing a snowball in the hands, about 0.7 s
    public static float[] Pack(int choice, int seed)
    {
        var r = new Random(5100 + seed * 31 + choice);
        var d = new float[(int)(Rate * 0.75f)];
        switch (choice)
        {
            case 1:
                // Scoop a little snow with a soft swish, then three soft pats of the gloves
                Swish(d, r, 0.0f, 0.14f, 700f, 1400f, 0.25f);
                for (int i = 0; i < 3; i++)
                {
                    float at = 0.18f + 0.15f * i + 0.02f * (float)r.NextDouble();
                    Pat(d, r, at, 0.5f - 0.06f * i);
                    Crunch(d, r, at, 0.06f, 260f, 1400f, 4200f, 0.10f);
                }
                break;
            case 2:
                // A glove scoops through the snow, then one firm, long squeeze and a dull pat at the end
                Swish(d, r, 0.0f, 0.24f, 2200f, 800f, 0.4f);
                Crunch(d, r, 0.26f, 0.30f, 900f, 700f, 3200f, 0.55f);
                Pat(d, r, 0.6f, 0.35f);
                break;
            default:
                // Crisp cold snow pressed twice in the hands: two quick crunches
                Crunch(d, r, 0.04f, 0.17f, 1100f, 1200f, 4500f, 0.6f);
                Crunch(d, r, 0.33f, 0.21f, 1300f, 1100f, 4200f, 0.7f);
                Pat(d, r, 0.33f, 0.18f);
                break;
        }
        return Normalize(d, 0.8f);
    }

    // A ball that hits someone, heard by the thrower (often from far), about 0.45 s
    public static float[] Hit(int choice, int seed)
    {
        var r = new Random(5200 + seed * 31 + choice);
        var d = new float[(int)(Rate * 0.45f)];
        switch (choice)
        {
            case 1:
                // A bright splat and crumbs of snow that fall off
                Burst(d, r, 0.0f, 0.07f, 300f, 6000f, 0.9f);
                Thump(d, 0.0f, 140f, 80f, 30f, 0.35f);
                Crumbs(d, r, 0.04f, 0.35f, 26, 0.18f);
                break;
            case 2:
                // A soft plop, and a small bright ding so you know the ball landed
                Burst(d, r, 0.0f, 0.05f, 150f, 1800f, 0.7f);
                Thump(d, 0.0f, 120f, 75f, 35f, 0.5f);
                Tone(d, 0.06f, 1318.5f, 0.12f, 0.22f);
                Tone(d, 0.13f, 1975.5f, 0.22f, 0.2f);
                break;
            default:
                // A soft puff of snow on a jacket
                Burst(d, r, 0.0f, 0.06f, 120f, 1300f, 1f);
                Thump(d, 0.0f, 110f, 70f, 40f, 0.5f);
                Crunch(d, r, 0.005f, 0.06f, 600f, 1500f, 4000f, 0.18f);
                break;
        }
        return Normalize(d, 0.8f);
    }

    // Being hit yourself: close and loud, about 0.7 s
    public static float[] GotHit(int choice, int seed)
    {
        var r = new Random(5300 + seed * 31 + choice);
        var d = new float[(int)(Rate * 0.7f)];
        switch (choice)
        {
            case 1:
                // A wet splat right by the ear, crumbs and a soft slide of snow
                Burst(d, r, 0.0f, 0.05f, 250f, 7000f, 1f);
                Thump(d, 0.0f, 160f, 70f, 25f, 0.45f);
                Crumbs(d, r, 0.03f, 0.5f, 40, 0.22f);
                Swish(d, r, 0.08f, 0.45f, 2600f, 1200f, 0.12f);
                break;
            case 2:
                // A dull thump and the snow that falls down over the shoulders
                Thump(d, 0.0f, 95f, 55f, 18f, 0.9f);
                Burst(d, r, 0.0f, 0.08f, 100f, 900f, 0.6f);
                Pour(d, r, 0.05f, 0.6f, 0.35f);
                break;
            default:
                // A heavy, muffled thud on the body
                Thump(d, 0.0f, 85f, 50f, 14f, 1f);
                Burst(d, r, 0.0f, 0.12f, 80f, 600f, 0.7f);
                Crunch(d, r, 0.01f, 0.09f, 500f, 900f, 2500f, 0.25f);
                break;
        }
        return Normalize(d, 0.85f);
    }

    // ---- Steps ----

    // A step in snow. packed: trodden snow on a street or a path (shorter, squeakier); else loose snow in the forest
    public static float[] Step(bool packed, int seed)
    {
        var r = new Random(5400 + seed * 17 + (packed ? 1000 : 0));
        var d = new float[(int)(Rate * 0.3f)];
        if (packed)
        {
            Crunch(d, r, 0.0f, 0.09f, 1500f, 1400f, 5000f, 0.8f);
            Thump(d, 0.0f, 120f, 90f, 45f, 0.3f);
            if (r.NextDouble() < 0.5) Squeak(d, r, 0.02f, 0.05f, 900f + 400f * (float)r.NextDouble(), 0.12f);
        }
        else
        {
            Crunch(d, r, 0.0f, 0.16f, 900f, 500f, 3000f, 0.8f);
            Burst(d, r, 0.0f, 0.06f, 80f, 700f, 0.4f);
            Thump(d, 0.0f, 90f, 65f, 35f, 0.35f);
        }
        return Normalize(d, 0.75f);
    }

    // A step on ice with a little snow on it: a hard knock and a scrape of snow
    public static float[] IceStep(int seed)
    {
        var r = new Random(5500 + seed * 17);
        var d = new float[(int)(Rate * 0.3f)];
        float f = 380f + 220f * (float)r.NextDouble();
        Thump(d, 0.0f, f, f * 0.9f, 60f, 0.5f);
        Thump(d, 0.0f, f * 2.3f, f * 2.2f, 90f, 0.2f);
        Burst(d, r, 0.0f, 0.02f, 1500f, 8000f, 0.35f);
        Crunch(d, r, 0.005f, 0.07f, 900f, 2000f, 6000f, 0.35f);
        return Normalize(d, 0.7f);
    }

    // The ice creaks under the runner: a slow stick-slip groan of the ice sheet
    public static float[] IceCreak(int seed)
    {
        var r = new Random(5600 + seed * 17);
        float len = 0.35f + 0.35f * (float)r.NextDouble();
        var d = new float[(int)(Rate * len)];
        float res = 500f + 700f * (float)r.NextDouble();
        var band = new Biquad(Biquad.Kind.Band, res, 9f);
        var band2 = new Biquad(Biquad.Kind.Band, res * 1.9f, 7f);
        float phase = 0f, rate0 = 40f + 60f * (float)r.NextDouble(), rate1 = rate0 * (1.5f + 1.5f * (float)r.NextDouble());
        for (int s = 0; s < d.Length; s++)
        {
            float t = (float)s / d.Length;
            float env = (float)Math.Sin(Math.PI * t);
            env *= env;
            float rate = rate0 + (rate1 - rate0) * t + 15f * (float)Math.Sin(t * 13f);
            phase += rate / Rate;
            float pulse = 0f;
            if (phase >= 1f) { phase -= 1f; pulse = 0.6f + 0.4f * (float)r.NextDouble(); }
            float x = pulse + 0.03f * Noise(r);
            d[s] += (band.Next(x) + 0.5f * band2.Next(x)) * env;
        }
        return Normalize(d, 0.55f);
    }

    // The ringing "pew" of a lake ice sheet that cracks far off: a falling whistle
    public static float[] IcePing(int seed)
    {
        var r = new Random(5700 + seed * 17);
        var d = new float[(int)(Rate * 0.9f)];
        float f0 = 2600f + 1400f * (float)r.NextDouble(), f1 = 220f + 150f * (float)r.NextDouble();
        double phase = 0;
        for (int s = 0; s < d.Length; s++)
        {
            float t = (float)s / Rate, u = (float)s / d.Length;
            float f = f1 + (f0 - f1) * (float)Math.Exp(-t * 9f);
            phase += 2 * Math.PI * f / Rate;
            float env = (float)Math.Exp(-t * 4.5f) * Math.Min(1f, t * 400f);
            d[s] += (float)Math.Sin(phase) * env * 0.5f + (float)Math.Sin(phase * 2.01) * env * 0.12f;
        }
        Burst(d, r, 0.0f, 0.015f, 2000f, 9000f, 0.3f);
        return Normalize(d, 0.45f);
    }

    // ---- Pieces ----

    static float Noise(Random r) => (float)r.NextDouble() * 2f - 1f;

    // Many tiny cracks of snow grains pressed together: grains per second, between two frequencies
    static void Crunch(float[] d, Random r, float at, float dur, float perSecond, float fLo, float fHi, float amp)
    {
        int count = Math.Max(3, (int)(perSecond * dur));
        for (int g = 0; g < count; g++)
        {
            // more grains early on, as the snow gives
            double u = Math.Pow(r.NextDouble(), 1.4);
            int start = (int)((at + dur * u) * Rate);
            float f = fLo * (float)Math.Pow(fHi / fLo, r.NextDouble());
            float a = amp * (0.3f + 0.7f * (float)r.NextDouble()) * (float)(1.0 - 0.6 * u);
            float decay = 600f + 1400f * (float)r.NextDouble();
            int glen = (int)(Rate * 0.006f);
            double ph = r.NextDouble() * Math.PI * 2;
            for (int s = 0; s < glen && start + s < d.Length; s++)
            {
                if (start + s < 0) continue;
                float t = (float)s / Rate;
                d[start + s] += a * (float)Math.Sin(ph + 2 * Math.PI * f * t) * (float)Math.Exp(-t * decay)
                              + a * 0.12f * Noise(r) * (float)Math.Exp(-t * decay * 3f);
            }
        }
    }

    // A short band of noise with a quick start and a quick fall
    static void Burst(float[] d, Random r, float at, float dur, float fLo, float fHi, float amp)
    {
        var hp = new Biquad(Biquad.Kind.High, fLo, 0.7f);
        var lp = new Biquad(Biquad.Kind.Low, fHi, 0.7f);
        int start = (int)(at * Rate), len = (int)(dur * Rate * 3f);
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float t = (float)s / Rate;
            float env = Math.Min(1f, t * 600f) * (float)Math.Exp(-t * 3f / dur);
            d[start + s] += lp.Next(hp.Next(Noise(r))) * env * amp;
        }
    }

    // A body thump: a low sine that falls in pitch and dies away
    static void Thump(float[] d, float at, float f0, float f1, float decay, float amp)
    {
        int start = (int)(at * Rate), len = (int)(Rate * 5f / decay);
        double ph = 0;
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float t = (float)s / Rate;
            float f = f1 + (f0 - f1) * (float)Math.Exp(-t * decay * 0.8f);
            ph += 2 * Math.PI * f / Rate;
            d[start + s] += (float)Math.Sin(ph) * (float)Math.Exp(-t * decay) * Math.Min(1f, t * 900f) * amp;
        }
    }

    // A soft pat of gloved hands: low, muffled
    static void Pat(float[] d, Random r, float at, float amp)
    {
        Burst(d, r, at, 0.03f, 150f, 900f, amp);
        Thump(d, at, 180f, 120f, 70f, amp * 0.5f);
    }

    // Noise that sweeps from one band to another (a glove through snow, snow sliding off)
    static void Swish(float[] d, Random r, float at, float dur, float f0, float f1, float amp)
    {
        int start = (int)(at * Rate), len = (int)(dur * Rate);
        var band = new Biquad(Biquad.Kind.Band, f0, 1.2f);
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float u = (float)s / len;
            if ((s & 63) == 0) band.SetBand(f0 + (f1 - f0) * u, 1.2f);
            float env = (float)Math.Sin(Math.PI * u);
            d[start + s] += band.Next(Noise(r)) * env * amp;
        }
    }

    // Crumbs of snow that fall off: fewer and softer as time goes
    static void Crumbs(float[] d, Random r, float at, float dur, int count, float amp)
    {
        for (int i = 0; i < count; i++)
        {
            double u = Math.Pow(r.NextDouble(), 1.8);
            Crunch(d, r, at + dur * (float)u, 0.01f, 300f, 1200f, 5000f, amp * (float)(1.0 - 0.8 * u));
        }
    }

    // Snow that runs down: a stream of grains and a soft hiss that thin out
    static void Pour(float[] d, Random r, float at, float dur, float amp)
    {
        Swish(d, r, at, dur, 3000f, 1500f, amp * 0.35f);
        Crumbs(d, r, at, dur, 60, amp);
    }

    // A rubbery squeak of cold, packed snow under a sole
    static void Squeak(float[] d, Random r, float at, float dur, float f, float amp)
    {
        int start = (int)(at * Rate), len = (int)(dur * Rate);
        double ph = 0;
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float u = (float)s / len;
            ph += 2 * Math.PI * f * (1f + 0.25f * u + 0.02f * Noise(r)) / Rate;
            float env = (float)Math.Sin(Math.PI * u);
            d[start + s] += ((float)Math.Sin(ph) + 0.4f * (float)Math.Sin(ph * 3)) * env * amp;
        }
    }

    // A clean bell-like tone
    static void Tone(float[] d, float at, float f, float dur, float amp)
    {
        int start = (int)(at * Rate), len = (int)(dur * Rate);
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float t = (float)s / Rate;
            float env = Math.Min(1f, t * 300f) * (float)Math.Exp(-t * 4f / dur);
            d[start + s] += ((float)Math.Sin(2 * Math.PI * f * t) + 0.25f * (float)Math.Sin(2 * Math.PI * f * 2.0 * t)) * env * amp;
        }
    }

    static float[] Normalize(float[] d, float peak)
    {
        float max = 1e-6f;
        foreach (float v in d) max = Math.Max(max, Math.Abs(v));
        float k = peak / max;
        for (int i = 0; i < d.Length; i++) d[i] *= k;
        // a few ms of fade at the end so nothing clicks
        int fade = Math.Min(d.Length, Rate / 200);
        for (int i = 0; i < fade; i++) d[d.Length - 1 - i] *= (float)i / fade;
        return d;
    }

    // A two-pole filter, as in the audio cookbook
    class Biquad
    {
        public enum Kind { Low, High, Band }
        float b0, b1, b2, a1, a2, x1, x2, y1, y2;

        public Biquad(Kind kind, float f, float q)
        {
            double w = 2 * Math.PI * f / Rate, alpha = Math.Sin(w) / (2 * q), cw = Math.Cos(w), a0 = 1 + alpha;
            switch (kind)
            {
                case Kind.Low: Set((1 - cw) / 2, 1 - cw, (1 - cw) / 2, a0, cw, alpha); break;
                case Kind.High: Set((1 + cw) / 2, -(1 + cw), (1 + cw) / 2, a0, cw, alpha); break;
                default: Set(alpha, 0, -alpha, a0, cw, alpha); break;
            }
        }

        public void SetBand(float f, float q)
        {
            double w = 2 * Math.PI * f / Rate, alpha = Math.Sin(w) / (2 * q), cw = Math.Cos(w);
            Set(alpha, 0, -alpha, 1 + alpha, cw, alpha);
        }

        void Set(double c0, double c1, double c2, double a0, double cw, double alpha)
        {
            b0 = (float)(c0 / a0); b1 = (float)(c1 / a0); b2 = (float)(c2 / a0);
            a1 = (float)(-2 * cw / a0); a2 = (float)((1 - alpha) / a0);
        }

        public float Next(float x)
        {
            float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x; y2 = y1; y1 = y;
            return y;
        }
    }
}
