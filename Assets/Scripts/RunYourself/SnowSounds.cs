using System;

// The winter sounds of run-yourself, made by code (no recordings): packing a snowball, a ball that hits someone, being
// hit, steps in snow and on ice. Plain C# (no UnityEngine) so the same code can write test WAV files outside Unity.
// 2026-12-17, Anders: three choices each for packing, a hit and being hit; he picked one each (PackChoice ...).
public static class SnowSounds
{
    public const int Rate = 44100;
    // What the game plays (2026-12-17, Anders' picks over four rounds): packing = Pack3 G (three quick, dull pats),
    // a hit = Hit2 A (plop and ding), being hit = GotHit2 B ("snow falls"), snow steps = Step3 F (the foot sinks in
    // softly), ice = IceStep2 C (hollow knock)
    // Louder packing, hit and got-hit (2026-12-18, Anders: the packing could only be heard standing still)
    public const int PackChoice = 2, HitChoice = 0, GotHitChoice = 1, StepChoice = 1, IceChoice = 2;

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
                // Snow pressed twice in the gloves: two soft squeezes (2026-12-17, Anders chose this one, but softer)
                Crunch(d, r, 0.04f, 0.17f, 700f, 350f, 1600f, 0.45f);
                Pat(d, r, 0.05f, 0.35f);
                Crunch(d, r, 0.33f, 0.21f, 800f, 300f, 1500f, 0.5f);
                Pat(d, r, 0.33f, 0.4f);
                break;
        }
        return Normalize(Soften(d, 2200f), 0.5f);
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
        return Normalize(Soften(d, 4000f), 0.55f);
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
        return Normalize(Soften(d, 3000f), 0.6f);
    }

    // ---- Steps ----

    // A step in snow. packed: trodden snow on a street or a path (a little firmer); else loose snow in the forest.
    // Soft and low (2026-12-17, Anders: the first ones were far too loud and crisp, "högtalaren på att explodera")
    public static float[] Step(bool packed, int seed)
    {
        var r = new Random(5400 + seed * 17 + (packed ? 1000 : 0));
        var d = new float[(int)(Rate * 0.25f)];
        if (packed)
        {
            Crunch(d, r, 0.0f, 0.08f, 900f, 350f, 1800f, 0.5f);
            Thump(d, 0.0f, 130f, 95f, 40f, 0.45f);
        }
        else
        {
            Crunch(d, r, 0.0f, 0.13f, 700f, 250f, 1300f, 0.5f);
            Burst(d, r, 0.0f, 0.07f, 80f, 500f, 0.35f);
            Thump(d, 0.0f, 95f, 70f, 32f, 0.45f);
        }
        return Normalize(Soften(d, packed ? 2000f : 1600f), 0.4f);
    }

    // A step on ice with a little snow on it: a dull knock and a soft scrape of snow
    public static float[] IceStep(int seed)
    {
        var r = new Random(5500 + seed * 17);
        var d = new float[(int)(Rate * 0.25f)];
        Thump(d, 0.0f, 190f, 150f, 55f, 0.6f);
        Burst(d, r, 0.0f, 0.03f, 150f, 900f, 0.3f);
        Crunch(d, r, 0.005f, 0.06f, 600f, 400f, 1600f, 0.3f);
        return Normalize(Soften(d, 1800f), 0.4f);
    }

    // ---- Round 2 (2026-12-17, Anders: none of the first ones sounded good; four new choices each) ----
    // Built from "crackle": noise through a band, switched on and off by many soft, overlapping grains, so it rustles
    // and crunches like real snow instead of clicking

    public const int Choices2 = 4;

    public static float[] Pack2(int choice, int seed)
    {
        var r = new Random(6100 + seed * 31 + choice);
        var d = new float[(int)(Rate * 0.75f)];
        switch (choice)
        {
            case 1:
                // The hands turn the ball round and round: a rustle that swells and fades, and a pat at the end
                Crackle(d, r, 0.02f, 0.55f, 0.05f, 700f, 0.8f, 0.6f, 350f, 7f);
                Pat(d, r, 0.6f, 0.35f);
                break;
            case 2:
                // A scoop of snow, then one long squeeze
                Swish(d, r, 0.0f, 0.15f, 1100f, 800f, 0.25f);
                Crackle(d, r, 0.18f, 0.38f, 0.08f, 850f, 0.9f, 0.75f, 450f, 0f);
                break;
            case 3:
                // Three quick squeezes
                for (int i = 0; i < 3; i++)
                {
                    float at = 0.03f + 0.22f * i;
                    Crackle(d, r, at, 0.11f, 0.02f, 1000f, 0.9f, 0.7f, 450f, 0f);
                    Pat(d, r, at, 0.2f);
                }
                break;
            default:
                // Two firm squeezes
                Crackle(d, r, 0.03f, 0.18f, 0.04f, 900f, 0.9f, 0.7f, 420f, 0f);
                Pat(d, r, 0.04f, 0.22f);
                Crackle(d, r, 0.33f, 0.22f, 0.04f, 850f, 0.9f, 0.8f, 420f, 0f);
                Pat(d, r, 0.34f, 0.25f);
                break;
        }
        return Normalize(Soften(d, 5000f), 0.6f);
    }

    public static float[] Hit2(int choice, int seed)
    {
        var r = new Random(6200 + seed * 31 + choice);
        var d = new float[(int)(Rate * 0.5f)];
        Burst(d, r, 0.0f, 0.05f, 150f, 1800f, 0.7f);
        Thump(d, 0.0f, 120f, 75f, 35f, 0.5f);
        switch (choice)
        {
            case 1:
                // The plop and one soft wooden note
                Marimba(d, 0.05f, 880f, 0.3f, 0.35f);
                break;
            case 2:
                // The plop and a spray of snow, no ding
                Crackle(d, r, 0.005f, 0.14f, 0.004f, 1300f, 0.8f, 0.7f, 500f, 0f);
                break;
            case 3:
                // The plop, a spray of snow and a quiet ding
                Crackle(d, r, 0.005f, 0.12f, 0.004f, 1300f, 0.8f, 0.55f, 500f, 0f);
                Tone(d, 0.08f, 1318.5f, 0.18f, 0.12f);
                Tone(d, 0.15f, 1975.5f, 0.25f, 0.1f);
                break;
            default:
                // The plop and ding from before
                Tone(d, 0.06f, 1318.5f, 0.12f, 0.22f);
                Tone(d, 0.13f, 1975.5f, 0.22f, 0.2f);
                break;
        }
        return Normalize(Soften(d, 5000f), 0.85f);
    }

    public static float[] GotHit2(int choice, int seed)
    {
        var r = new Random(6300 + seed * 31 + choice);
        var d = new float[(int)(Rate * 0.75f)];
        switch (choice)
        {
            case 1:
                // The "snow falls" from the first round, a little brighter
                Thump(d, 0.0f, 95f, 55f, 18f, 0.9f);
                Burst(d, r, 0.0f, 0.08f, 100f, 900f, 0.6f);
                Pour(d, r, 0.05f, 0.6f, 0.35f);
                return Normalize(Soften(d, 6000f), 0.85f);
            case 2:
                // A heavy, soft "poff" of snow on the chest
                Thump(d, 0.0f, 85f, 55f, 16f, 0.9f);
                Burst(d, r, 0.0f, 0.1f, 100f, 1200f, 0.6f);
                Crackle(d, r, 0.0f, 0.25f, 0.01f, 700f, 0.7f, 0.6f, 350f, 0f);
                break;
            case 3:
                // A splat right by the ear, and crumbs
                Crackle(d, r, 0.0f, 0.05f, 0.002f, 1500f, 0.8f, 0.9f, 600f, 0f);
                Thump(d, 0.0f, 130f, 70f, 25f, 0.6f);
                Crackle(d, r, 0.06f, 0.5f, 0.02f, 1100f, 1.2f, 0.25f, 60f, 0f);
                break;
            default:
                // A thump, a spray, and snow that trickles off
                Thump(d, 0.0f, 100f, 60f, 20f, 0.8f);
                Crackle(d, r, 0.0f, 0.15f, 0.004f, 1200f, 0.8f, 0.7f, 500f, 0f);
                Crackle(d, r, 0.12f, 0.55f, 0.05f, 1000f, 1.0f, 0.3f, 90f, 0f);
                break;
        }
        return Normalize(Soften(d, 5000f), 0.85f);
    }

    // A step in snow, four kinds (style); packed: a street or a path (shorter, a little brighter)
    public static float[] Step2(int style, bool packed, int seed)
    {
        var r = new Random(6400 + seed * 17 + style * 101 + (packed ? 1000 : 0));
        var d = new float[(int)(Rate * 0.3f)];
        float k = packed ? 0.7f : 1f, up = packed ? 1.2f : 1f;
        switch (style)
        {
            case 1:
                // Deep powder: long, dark and soft
                Crackle(d, r, 0.0f, 0.17f * k, 0.025f, 650f * up, 0.7f, 0.7f, 260f, 0f);
                Burst(d, r, 0.0f, 0.07f, 80f, 400f, 0.35f);
                Thump(d, 0.0f, 85f, 65f, 30f, 0.35f);
                return Normalize(Soften(d, 3000f), 0.45f);
            case 2:
                // Heel and toe: two crunches close together
                Crackle(d, r, 0.0f, 0.07f * k, 0.008f, 900f * up, 0.8f, 0.6f, 380f, 0f);
                Crackle(d, r, 0.055f * k, 0.085f * k, 0.01f, 1250f * up, 0.8f, 0.7f, 380f, 0f);
                Thump(d, 0.0f, 95f, 70f, 35f, 0.35f);
                break;
            case 3:
                // Cold, firm snow: a brighter crunch, still soft grains
                Crackle(d, r, 0.0f, 0.09f * k, 0.006f, 1600f * up, 1.1f, 0.8f, 600f, 0f);
                Thump(d, 0.0f, 110f, 80f, 40f, 0.3f);
                return Normalize(Soften(d, 5500f), 0.45f);
            default:
                // A soft crunch
                Crackle(d, r, 0.0f, 0.11f * k, 0.012f, 1100f * up, 0.8f, 0.75f, 400f, 0f);
                Thump(d, 0.0f, 90f, 68f, 32f, 0.35f);
                break;
        }
        return Normalize(Soften(d, 4500f), 0.45f);
    }

    // A step on ice with snow on it, four kinds
    public static float[] IceStep2(int style, int seed)
    {
        var r = new Random(6500 + seed * 17 + style * 101);
        var d = new float[(int)(Rate * 0.35f)];
        switch (style)
        {
            case 1:
                // A knock and a short scrape of the sole
                Thump(d, 0.0f, 170f, 140f, 50f, 0.6f);
                Swish(d, r, 0.01f, 0.07f, 1500f, 800f, 0.25f);
                break;
            case 2:
                // A hollow knock on thick ice that booms a little
                Thump(d, 0.0f, 110f, 95f, 14f, 0.7f);
                Thump(d, 0.0f, 240f, 220f, 45f, 0.25f);
                Crackle(d, r, 0.0f, 0.04f, 0.004f, 900f, 0.8f, 0.2f, 400f, 0f);
                break;
            case 3:
                // Mostly the snow on the ice: a light crunch and a soft knock under it
                Crackle(d, r, 0.0f, 0.07f, 0.006f, 1100f, 0.8f, 0.6f, 420f, 0f);
                Thump(d, 0.0f, 150f, 120f, 40f, 0.4f);
                break;
            default:
                // A dull knock and a little snow
                Thump(d, 0.0f, 170f, 140f, 55f, 0.6f);
                Crackle(d, r, 0.0f, 0.05f, 0.004f, 900f, 0.8f, 0.35f, 420f, 0f);
                break;
        }
        return Normalize(Soften(d, 4000f), 0.45f);
    }

    // ---- Round 4 (2026-12-17, Anders: packing and steps still too loud and hard, "som man slår på en dörr"; loose,
    // soft snow is dull and low): no knock at all, only soft, low noise that swells in and a faint, low rustle ----

    public static float[] Pack3(int choice, int seed)
    {
        var r = new Random(7100 + seed * 31 + choice);
        var d = new float[(int)(Rate * 0.5f)];
        switch (choice)
        {
            case 1:
                // The hands roll the ball: a low rustle that swells
                Crackle(d, r, 0.0f, 0.45f, 0.04f, 420f, 0.6f, 0.8f, 300f, 8f);
                SoftNoise(d, r, 0.0f, 0.45f, 0.05f, 350f, 0.25f);
                return Normalize(Soften(d, 1000f), 0.8f);
            case 2:
                // Three quick, muffled pats
                for (int i = 0; i < 3; i++)
                {
                    float at = 0.02f + 0.13f * i;
                    SoftNoise(d, r, at, 0.08f, 0.008f, 400f, 0.8f);
                    Crackle(d, r, at, 0.07f, 0.01f, 500f, 0.7f, 0.25f, 300f, 0f);
                }
                break;
            case 3:
                // A quick scoop and one squeeze
                SoftNoise(d, r, 0.0f, 0.12f, 0.03f, 900f, 0.4f);
                Crackle(d, r, 0.12f, 0.3f, 0.04f, 500f, 0.7f, 0.7f, 350f, 0f);
                SoftNoise(d, r, 0.12f, 0.3f, 0.04f, 450f, 0.4f);
                break;
            default:
                // Two quick, soft squeezes
                for (int i = 0; i < 2; i++)
                {
                    float at = 0.02f + 0.2f * i;
                    SoftNoise(d, r, at, 0.16f, 0.02f, 600f, 0.7f);
                    Crackle(d, r, at, 0.15f, 0.02f, 450f, 0.7f, 0.3f, 300f, 0f);
                }
                break;
        }
        return Normalize(Soften(d, 1200f), 0.8f);
    }

    public static float[] Step3(int style, bool packed, int seed)
    {
        var r = new Random(7400 + seed * 17 + style * 101 + (packed ? 1000 : 0));
        var d = new float[(int)(Rate * 0.3f)];
        float k = packed ? 0.75f : 1f, up = packed ? 1.25f : 1f;
        switch (style)
        {
            case 1:
                // The foot sinks in: a slow, soft swell, hardly any rustle
                SoftNoise(d, r, 0.0f, 0.2f * k, 0.03f, 700f * up, 0.8f);
                Crackle(d, r, 0.01f, 0.15f * k, 0.03f, 600f * up, 0.6f, 0.12f, 250f, 0f);
                return Normalize(Soften(d, 1000f * up), 0.35f);
            case 2:
                // Deep powder from before, without the knock, lower and softer
                Crackle(d, r, 0.0f, 0.17f * k, 0.03f, 450f * up, 0.7f, 0.6f, 260f, 0f);
                SoftNoise(d, r, 0.0f, 0.12f * k, 0.02f, 400f, 0.35f);
                return Normalize(Soften(d, 1500f * up), 0.35f);
            case 3:
                // A soft "whump" and a faint crunch after it
                SoftNoise(d, r, 0.0f, 0.1f * k, 0.012f, 450f * up, 0.8f);
                Crackle(d, r, 0.02f, 0.12f * k, 0.02f, 800f * up, 0.8f, 0.3f, 300f, 0f);
                return Normalize(Soften(d, 2000f * up), 0.35f);
            default:
                // Powder: a dull puff of snow
                SoftNoise(d, r, 0.0f, 0.15f * k, 0.015f, 500f * up, 0.8f);
                Crackle(d, r, 0.0f, 0.13f * k, 0.02f, 400f * up, 0.7f, 0.25f, 250f, 0f);
                return Normalize(Soften(d, 1200f * up), 0.35f);
        }
    }

    // "Aj!" of one of the town's people hit by a snowball (2026-12-18, Anders), and for a grown-up a cross "hmm-mm"
    // after it. voice: 0 a man, 1 a woman, 2 a child. A voice made by code: a buzz at the voice's pitch through three
    // resonances (the vowel), gliding from "a" to "i"
    public static float[] Ouch(int voice, int seed)
    {
        var r = new Random(7700 + seed * 13 + voice * 101);
        float f0 = (voice == 0 ? 150f : voice == 1 ? 245f : 340f) * (0.92f + 0.16f * (float)r.NextDouble());
        float formantScale = voice == 0 ? 1f : voice == 1 ? 1.15f : 1.3f;
        var d = new float[(int)(Rate * (voice == 2 ? 0.55f : 1.35f))];
        // "Aj!": rises a little, then falls
        Vowel(d, r, 0.0f, 0.34f, t => f0 * (1.15f + 0.25f * (float)Math.Sin(Math.PI * Math.Min(1f, t * 2.5f)) - 0.35f * t),
            t => 780f * formantScale + (320f - 780f) * formantScale * Smooth(0.35f, 0.85f, t),
            t => 1250f * formantScale + (2250f - 1250f) * formantScale * Smooth(0.35f, 0.85f, t), 0.9f, 0.015f);
        if (voice != 2)
        {
            // A cross grumble with the mouth shut: two low notes, the second lower
            Vowel(d, r, 0.62f, 0.26f, t => f0 * 0.8f, t => 300f * formantScale, t => 1000f * formantScale, 0.45f, 0.03f);
            Vowel(d, r, 0.9f, 0.34f, t => f0 * (0.78f - 0.12f * t), t => 300f * formantScale, t => 950f * formantScale, 0.4f, 0.03f);
        }
        return Normalize(Soften(d, 4500f), 0.8f);
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Math.Max(0f, Math.Min(1f, (x - a) / (b - a)));
        return t * t * (3f - 2f * t);
    }

    // A voiced sound: a buzz at pitch(t) through two resonances f1(t), f2(t) (t from 0 to 1 over dur), softly in and out
    static void Vowel(float[] d, Random r, float at, float dur, Func<float, float> pitch, Func<float, float> f1, Func<float, float> f2, float amp, float breath)
    {
        int start = (int)(at * Rate), len = (int)(dur * Rate);
        var b1 = new Biquad(Biquad.Kind.Band, 700f, 6f);
        var b2 = new Biquad(Biquad.Kind.Band, 1200f, 8f);
        var b3 = new Biquad(Biquad.Kind.Band, 2800f, 10f);
        double phase = 0;
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float t = (float)s / len;
            if ((s & 31) == 0) { b1.SetBand(f1(t), 6f); b2.SetBand(f2(t), 8f); }
            float f = pitch(t) * (1f + 0.01f * (float)Math.Sin(s * 0.002));
            phase += f / Rate;
            float saw = (float)(2.0 * (phase - Math.Floor(phase)) - 1.0);
            float x = saw * 0.6f + Noise(r) * breath;
            float env = Math.Min(1f, t * 14f) * Math.Min(1f, (1f - t) * 6f);
            d[start + s] += (b1.Next(x) * 1.0f + b2.Next(x) * 0.6f + b3.Next(x) * 0.2f) * env * amp;
        }
    }

    // Low noise that swells in over attack seconds and fades to nothing at the end: no knock, no click
    static void SoftNoise(float[] d, Random r, float at, float dur, float attack, float lowpass, float amp)
    {
        int start = (int)(at * Rate), len = (int)(dur * Rate);
        var a = new Biquad(Biquad.Kind.Low, lowpass, 0.7f);
        var b = new Biquad(Biquad.Kind.Low, lowpass, 0.7f);
        var hp = new Biquad(Biquad.Kind.High, 70f, 0.7f);
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float t = (float)s / Rate, u = (float)s / len;
            float rise = Math.Min(1f, t / Math.Max(attack, 0.001f));
            float env = rise * rise * (3f - 2f * rise) * (1f - u) * (1f - u);
            d[start + s] += hp.Next(b.Next(a.Next(Noise(r)))) * env * amp * 4f;
        }
    }

    // Noise through a band (centre, q), switched by soft grains (grainsPerSecond, each 2-5 ms, overlapping) under an
    // envelope: a quick rise (attack), then down to nothing at the end; tremolo > 0 makes it swell that many times a second
    static void Crackle(float[] d, Random r, float at, float dur, float attack, float centre, float q, float amp, float grainsPerSecond, float tremolo)
    {
        int start = (int)(at * Rate), len = (int)(dur * Rate);
        if (len <= 0) return;
        var gate = new float[len];
        int count = (int)(grainsPerSecond * dur) + 1;
        for (int g = 0; g < count; g++)
        {
            int gs = (int)(r.NextDouble() * len), gl = (int)(Rate * (0.002f + 0.003f * (float)r.NextDouble()));
            float ga = 0.3f + 0.7f * (float)r.NextDouble();
            for (int s = 0; s < gl && gs + s < len; s++)
                gate[gs + s] += ga * (0.5f - 0.5f * (float)Math.Cos(2 * Math.PI * s / gl));
        }
        var band = new Biquad(Biquad.Kind.Band, centre, q);
        var band2 = new Biquad(Biquad.Kind.Band, centre, q);
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float t = (float)s / Rate, u = (float)s / len;
            float env = Math.Min(1f, t / Math.Max(attack, 0.001f)) * (float)Math.Pow(1f - u, 1.5f);
            if (tremolo > 0f) env *= 0.55f + 0.45f * (float)Math.Sin(2 * Math.PI * tremolo * t);
            float g = Math.Min(1.2f, gate[s]) + 0.1f;
            d[start + s] += band2.Next(band.Next(Noise(r))) * env * g * amp * 3f;
        }
    }

    // A soft wooden note
    static void Marimba(float[] d, float at, float f, float dur, float amp)
    {
        int start = (int)(at * Rate), len = (int)(dur * Rate);
        for (int s = 0; s < len && start + s < d.Length; s++)
        {
            float t = (float)s / Rate;
            float env = Math.Min(1f, t * 500f);
            d[start + s] += ((float)Math.Sin(2 * Math.PI * f * t) * (float)Math.Exp(-t * 9f)
                + 0.35f * (float)Math.Sin(2 * Math.PI * f * 4f * t) * (float)Math.Exp(-t * 40f)) * env * amp;
        }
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
            // A soft grain: a few ms that swell and fade (no sharp start, which is what clicked and hissed like a
            // broken loudspeaker, 2026-12-17, Anders: "väldigt mycket krisp")
            int glen = (int)(Rate * (0.006f + 0.008f * (float)r.NextDouble()));
            double ph = r.NextDouble() * Math.PI * 2;
            for (int s = 0; s < glen && start + s < d.Length; s++)
            {
                if (start + s < 0) continue;
                float w = (float)s / glen, env = 0.5f - 0.5f * (float)Math.Cos(2 * Math.PI * w);
                d[start + s] += a * env * (float)Math.Sin(ph + 2 * Math.PI * f * s / Rate);
            }
        }
    }

    // Takes off the top: everything over about the given frequency, twice (12 dB a step)
    static float[] Soften(float[] d, float f)
    {
        var a = new Biquad(Biquad.Kind.Low, f, 0.7f);
        var b = new Biquad(Biquad.Kind.Low, f, 0.7f);
        for (int i = 0; i < d.Length; i++) d[i] = b.Next(a.Next(d[i]));
        return d;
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
