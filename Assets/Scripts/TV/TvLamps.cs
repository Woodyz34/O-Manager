using System;
using System.Collections.Generic;

// The lamps of Night-O (2026-12-28, Anders: choose which lamp to run with, from easy to hard: a big orienteering
// headlamp, a small headlamp, a torch in the hand, an old lantern that breaks when you fall, a match).
// Here is how they look: the headlamps are fitted to each runner's own head and hair (the strap is pulled tight round
// what is really there, so it never floats and never sinks in), the others are held in the hand.
// Never a maker's name on them. Plain C# (no Unity): the offline pictures draw the same shapes.
// What each lamp lights: NightLamps.cs.
public enum LampKind { None = 0, Race = 1, Small = 2, Torch = 3, Lantern = 4, Match = 5 }

public static class TvLamps
{
    // A lens or a flame that shines: the shaders let this colour glow at night (TvNight.cginc, TvIsLampGlass)
    public static readonly TvColor Glow = TvColor.Hex("#fff0b8");
    static readonly TvColor Black = TvColor.Hex("#1b1d21"), Strap = TvColor.Hex("#222428"), Thread = TvColor.Hex("#3d4148"), Metal = TvColor.Hex("#2b2e34"),
        Steel = TvColor.Hex("#8f959c"), Chrome = TvColor.Hex("#c9ced4"), Lime = TvColor.Hex("#b4dc28"), Glass = TvColor.Hex("#0f1216"),
        Iron = TvColor.Hex("#3b3a38"), Brass = TvColor.Hex("#8a6a34"), Wax = TvColor.Hex("#ece2c8"), Wood = TvColor.Hex("#d9b98a");

    // A headlamp on one runner's head, in the head bone's own directions (from the top of the neck, y up, z ahead)
    public class Worn
    {
        public TvShape shape;
        public V3 lens;         // the middle of the light
    }

    // ---- The head it sits on: how far out hair and skin reach, all the way round and over the top ----

    const int Around = 48;
    const float MidZ = 0.03f, FrontY = 0.136f, Slope = 0.17f;     // the strap lies lower at the back than on the forehead

    class HeadFit
    {
        readonly List<float> tri = new List<float>();
        public HeadFit(TvHuman.Body body)
        {
            TvPeopleData.Skin s = body.Skin(TvHuman.Close);
            V3 o = body.restFrames[TvHuman.Head].o;
            bool Mine(int v) => s.bones[v * 2] == TvHuman.Head || s.bones[v * 2 + 1] == TvHuman.Head;
            for (int i = 0; i < s.tri.Length; i += 3)
            {
                if (!Mine(s.tri[i]) || !Mine(s.tri[i + 1]) || !Mine(s.tri[i + 2])) continue;
                for (int k = 0; k < 3; k++)
                {
                    int v = s.tri[i + k] * 3;
                    tri.Add(s.pos[v] - o.x); tri.Add(s.pos[v + 1] - o.y); tri.Add(s.pos[v + 2] - o.z);
                }
            }
        }

        // The cut of the head by a plane, as lines: a (x, z) or (z, y) pair for each end
        List<float> Cut(Func<float, float, float, float> plane, bool upright)
        {
            var lines = new List<float>();
            var p = new float[4];
            for (int i = 0; i < tri.Count; i += 9)
            {
                int n = 0;
                for (int k = 0; k < 3 && n < 4; k++)
                {
                    int a = i + k * 3, b = i + (k + 1) % 3 * 3;
                    float da = plane(tri[a], tri[a + 1], tri[a + 2]), db = plane(tri[b], tri[b + 1], tri[b + 2]);
                    if (da < 0f == db < 0f) continue;
                    float t = da / (da - db);
                    float x = tri[a] + (tri[b] - tri[a]) * t, y = tri[a + 1] + (tri[b + 1] - tri[a + 1]) * t, z = tri[a + 2] + (tri[b + 2] - tri[a + 2]) * t;
                    p[n++] = upright ? z : x;
                    p[n++] = upright ? y : z;
                }
                if (n == 4) lines.AddRange(p);
            }
            return lines;
        }

        // How far out from (cu, cv) the lines reach in each direction, pulled tight: a strap spans the hollows
        static float[] Tight(List<float> lines, float cu, float cv, Func<float, float, float> most, int count, float from, float span, bool top = false)
        {
            var pts = new List<(float u, float v)>();
            float last = 0f;
            for (int k = 0; k < count; k++)
            {
                double a = from + span * k / count;
                float du = (float)Math.Sin(a), dv = (float)Math.Cos(a), far = 0f;
                for (int i = 0; i < lines.Count; i += 4)
                {
                    float ax = lines[i] - cu, ay = lines[i + 1] - cv, bx = lines[i + 2] - cu, by = lines[i + 3] - cv;
                    float sa = ax * dv - ay * du, sb = bx * dv - by * du;
                    if (sa < 0f == sb < 0f) continue;
                    float t = sa / (sa - sb), r = (ax + (bx - ax) * t) * du + (ay + (by - ay) * t) * dv;
                    if (r > far) far = r;
                }
                // (a pony tail goes through the strap, the strap does not go round it)
                far = Math.Max(0.055f, Math.Min(far, most(du, dv)));
                // (a bun begins with a jump outwards: the strap goes on along the head, in under it)
                if (top && du < -0.2f && dv > -0.3f) far = Math.Min(far, last + 0.004f);
                last = far;
                pts.Add((du * far, dv * far));
            }
            var outer = new float[count];
            for (int k = 0; k < count; k++)
            {
                double a = from + span * k / count;
                float du = (float)Math.Sin(a), dv = (float)Math.Cos(a), best = (float)Math.Sqrt(pts[k].u * pts[k].u + pts[k].v * pts[k].v);
                // the furthest chord between two points on either side of this direction (over the top of the head the strap goes
                // down into the hollow before a bun and in under it, and does not span the gap)
                int wide = top && du < -0.2f ? 2 : count / 4;
                for (int i = 1; i < wide; i++)
                    for (int j = 1; j < wide; j++)
                    {
                        var p = pts[(k + i) % count]; var q = pts[(k - j + count) % count];
                        float sa = p.u * dv - p.v * du, sb = q.u * dv - q.v * du;
                        if (sa * sb >= 0f) continue;
                        float t = sa / (sa - sb), r = (p.u + (q.u - p.u) * t) * du + (p.v + (q.v - p.v) * t) * dv;
                        if (r > best) best = r;
                    }
                outer[k] = best;
            }
            return outer;
        }

        static float Most(float du, float dv)
        {
            // (x to the side, z ahead or back)
            float z = dv > 0f ? 0.125f : 0.122f, x = 0.108f;
            return 1f / (float)Math.Sqrt(du * du / (x * x) + dv * dv / (z * z));
        }

        readonly Dictionary<int, float[]> rows = new Dictionary<int, float[]>();

        float[] Row(int mm)
        {
            if (rows.TryGetValue(mm, out float[] r)) return r;
            float up = FrontY + mm * 0.001f;
            r = Tight(Cut((x, y, z) => y - up - Slope * (z - 0.14f), false), 0f, MidZ, Most, Around, 0f, 6.2831853f);
            rows[mm] = r;
            return r;
        }

        // The place on the head at an angle from straight ahead (radians, + to the right) and v metres above the strap's middle,
        // out: that much outside the hair
        public V3 At(float angle, float v, float outside)
        {
            float mm = v * 1000f / 4f;
            int m0 = (int)Math.Floor(mm);
            float f = mm - m0, a = angle / 6.2831853f * Around;
            int a0 = (int)Math.Floor(a);
            float g = a - a0;
            float R(int row) { float[] r = Row(row * 4); return r[((a0 % Around) + Around) % Around] * (1f - g) + r[(((a0 + 1) % Around) + Around) % Around] * g; }
            float reach = R(m0) * (1f - f) + R(m0 + 1) * f + outside;
            float x = (float)Math.Sin(angle) * reach, z = MidZ + (float)Math.Cos(angle) * reach;
            return new V3(x, FrontY + v + Slope * (z - 0.14f), z);
        }

        // Over the top of the head at x: from straight ahead (0) up and round to straight back (pi)
        float[][] over;
        public V3 Over(float x, float angle, float outside)
        {
            if (over == null)
            {
                over = new float[3][];
                for (int i = 0; i < 3; i++)
                {
                    float at = (i - 1) * 0.011f;
                    over[i] = Tight(Cut((px, py, pz) => px - at, true), MidZ, OverY, (du, dv) => 0.125f, Around, 1.5707963f, -6.2831853f, true);
                }
            }
            float c = Math.Max(0f, Math.Min(2f, x / 0.011f + 1f));
            int c0 = Math.Min(1, (int)c);
            float a = angle / 6.2831853f * Around;
            int a0 = (int)a;
            float g = a - a0, k = c - c0;
            float R(float[] r) => r[a0 % Around] * (1f - g) + r[(a0 + 1) % Around] * g;
            float reach = R(over[c0]) * (1f - k) + R(over[c0 + 1]) * k + outside;
            return new V3(x, OverY + (float)Math.Sin(angle) * reach, MidZ + (float)Math.Cos(angle) * reach);
        }
        public const float OverY = 0.1f;
    }

    // ---- The headlamps ----

    public static Worn Wear(TvHuman.Body body, LampKind kind)
    {
        var fit = new HeadFit(body);
        var b = new TvShapeBuilder(new TvRandom(8));
        bool race = kind == LampKind.Race;
        // The strap round the head, and the one over the top
        float half = race ? 0.0135f : 0.0125f;
        b.Cloth(48, (i, v) => fit.At(i / 48f * 6.2831853f, v * half, 0.0012f), (i, v) => fit.At(i / 48f * 6.2831853f, v * half, 0.0042f), true, Strap, Thread);
        const float From = 0.42f, To = 3.05f;
        float wide = race ? 0.0105f : 0.009f;
        b.Cloth(24, (i, v) => fit.Over(v * wide, From + (To - From) * i / 24f, -0.006f), (i, v) => fit.Over(v * wide, From + (To - From) * i / 24f, 0.0058f), false, Strap, Thread);
        // Where the lamp sits: flat on the strap on the forehead
        V3 low = fit.At(0f, -0.012f, 0.004f), high = fit.At(0f, 0.012f, 0.004f), mid = fit.At(0f, 0f, 0.004f);
        float front = Math.Max(low.z, Math.Max(mid.z, high.z));
        var at = new V3(0f, mid.y, front);
        V3 lens = race ? RaceLamp(b, fit, at) : SmallLamp(b, fit, at);
        // The buckle at the back, where the two straps meet
        V3 back = fit.At(3.1415927f, 0f, 0.0045f);
        b.Slab(back, V3.Right * -1f, V3.Up, V3.Fwd * -1f, 0.03f, 0.034f, 0.005f, -0.004f, 0.0025f, Black, Metal);
        return new Worn { shape = b.Done(), lens = lens };
    }

    // The big one: a battery box on the forehead, a wide lamp head on it with cooling ribs and two rows of four lights, a
    // thin lime line round the front, and at the sides the plates with holes that hold the straps
    static V3 RaceLamp(TvShapeBuilder b, HeadFit fit, V3 at)
    {
        V3 X = V3.Right, Y = V3.Up, Z = V3.Fwd;
        // The side plates: tall by the lamp, narrowing back to the strap, with small round holes
        foreach (float side in new[] { -1f, 1f })
        {
            const float A0 = 0.2f, A1 = 1.15f;
            float Top(float t) => 0.031f - 0.0165f * t;
            float Low(float t) => -0.0155f + 0.001f * t;
            V3 P(float t, float v, float o) => fit.At(side * (A0 + (A1 - A0) * t), Low(t) + (Top(t) - Low(t)) * v, o);
            b.Plate(10, 4, (s, v) => P(s, v, 0.0068f), (s, v) => P(s, v, 0.0035f), side < 0f, Black);
            for (int row = 0; row < 2; row++)
                for (int k = 0; k < 5 - row * 2; k++)
                {
                    float t = 0.3f + k * 0.135f + row * 0.05f, v = row == 0 ? 0.3f : 0.7f;
                    V3 c = P(t, v, 0.0071f), u = (P(t + 0.02f, v, 0.0071f) - P(t - 0.02f, v, 0.0071f)).Normalized, w = (P(t, v + 0.05f, 0.0071f) - P(t, v - 0.05f, 0.0071f)).Normalized;
                    V3 n = V3.Cross(u, w) * -1f; if (n.x * side < 0f) n = n * -1f;
                    b.Disc(c, n, 0.0026f, 10, Steel.Shade(0.75f));
                }
        }
        // The pad against the forehead, the battery box
        b.Slab(at + Y * 0.001f, X, Y, Z, 0.07f, 0.036f, 0.009f, -0.014f, 0.004f, Strap, Strap);
        b.Slab(at + Y * -0.004f, X, Y, Z, 0.06f, 0.03f, 0.007f, 0.002f, 0.024f, Black, Metal, 0.9f);
        b.Slab(at + Y * -0.004f, X, Y, Z, 0.044f, 0.004f, 0.0018f, 0.0235f, 0.0248f, Thread, Thread);
        // The arm on each side that the head tilts on
        foreach (float side in new[] { -1f, 1f })
        {
            V3 pivot = at + X * (side * 0.0345f) + Y * 0.012f + Z * 0.013f;
            b.Slab(pivot, Y, Z, X * side, 0.03f, 0.016f, 0.007f, -0.004f, 0.003f, Black, Metal);
            b.Disc(pivot + X * (side * 0.0032f), X * side, 0.004f, 10, Steel);
        }
        // The lamp head
        V3 head = at + Y * 0.0285f;
        const float W = 0.076f, H = 0.036f, Back = -0.004f, Front = 0.044f;
        b.Slab(head, X, Y, Z, W, H, 0.010f, Back, Front, Black, Metal, 1f, 0.93f);
        for (int i = 0; i < 11; i++)
            b.Slab(head + X * ((i - 5) * 0.0058f) + Y * (H * 0.5f + 0.0012f), X, Y, Z, 0.0021f, 0.0068f, 0.0008f, Back + 0.004f, Front - 0.010f, Metal, Metal);
        b.Slab(head, X, Y, Z, W + 0.0022f, H + 0.0022f, 0.011f, Front - 0.0055f, Front - 0.0035f, Lime, Lime);
        b.Slab(head, X, Y, Z, W + 0.0004f, H + 0.0004f, 0.010f, Front - 0.0035f, Front + 0.0012f, Black, Glass);
        V3 face = head + Z * (Front + 0.0014f);
        for (int row = 0; row < 2; row++)
            for (int k = 0; k < 4; k++)
            {
                V3 c = face + X * ((k - 1.5f) * 0.0168f) + Y * ((row - 0.5f) * 0.0158f);
                b.Ring(c, Z, 0.0055f, 0.0077f, 16, Chrome);
                b.Disc(c + Z * 0.0002f, Z, 0.0056f, 14, Glow);
            }
        return face + Z * 0.002f;
    }

    // The small one: a short black tube across the forehead in a rubber holder, the light at one end of it looking ahead,
    // a ribbed cap at the other
    static V3 SmallLamp(TvShapeBuilder b, HeadFit fit, V3 at)
    {
        V3 X = V3.Right, Y = V3.Up, Z = V3.Fwd;
        const float R = 0.0122f;
        b.Slab(at, X, Y, Z, 0.05f, 0.03f, 0.007f, -0.013f, 0.0035f, Strap, Strap);
        V3 mid = at + Z * (R + 0.001f);
        // The tube, from the ribbed cap to the lamp's end
        var p = new List<(float r, float y, TvColor c)> { (0f, -0.041f, Metal), (R * 0.78f, -0.041f, Metal), (R * 0.92f, -0.0395f, Metal) };
        for (int i = 0; i < 5; i++)
        {
            float y = -0.0385f + i * 0.0026f;
            p.Add((R * 0.98f, y, Metal)); p.Add((R * 0.98f, y + 0.0014f, Metal)); p.Add((R * 0.88f, y + 0.0016f, Black)); p.Add((R * 0.88f, y + 0.0024f, Black));
        }
        p.Add((R, -0.025f, Metal)); p.Add((R, 0.014f, Metal)); p.Add((R * 1.1f, 0.016f, Black)); p.Add((R * 1.1f, 0.0385f, Black)); p.Add((R * 0.95f, 0.041f, Metal)); p.Add((0f, 0.041f, Metal));
        b.Lathe(mid, X, p, 20);
        // Rubber rings of the holder
        foreach (float x in new[] { -0.0165f, 0.0065f })
            b.Lathe(mid + X * x, X, new List<(float, float, TvColor)> { (R, -0.0036f, Strap), (R + 0.0022f, -0.003f, Strap), (R + 0.0022f, 0.003f, Strap), (R, 0.0036f, Strap) }, 20);
        // The light: a round frame on the tube's side, looking ahead
        V3 c = mid + X * 0.0275f;
        b.Lathe(c, Z, new List<(float, float, TvColor)> { (0.0108f, 0f, Black), (0.0108f, R + 0.0022f, Black), (0.0100f, R + 0.003f, Steel), (0.0086f, R + 0.003f, Steel), (0.0080f, R + 0.0012f, Chrome) }, 20);
        b.Disc(c + Z * (R + 0.0014f), Z, 0.0082f, 18, Glow);
        // The button
        b.Disc(mid + X * -0.005f + Y * (R + 0.0004f), Y, 0.0045f, 12, Steel);
        return c + Z * (R + 0.004f);
    }

    // ---- In the hand ----

    // The torch: from the hand (0) along +z. The lens at TorchLens
    // (2026-12-28, Anders: it was too small for the hand; he wants a proper black one: a wide head, a square neck with
    // cooling slits and the button on it, a ribbed grip and a cap with a notched edge)
    public const float TorchLens = 0.128f, TorchGrip = 0.0195f;
    public static readonly V3 TorchButton = new V3(0f, 0.0262f, 0.056f);
    public static TvShape Torch()
    {
        var b = new TvShapeBuilder(new TvRandom(8));
        V3 X = V3.Right, Y = V3.Up, Z = V3.Fwd;
        const float R = TorchGrip;
        // The cap at the end
        var p = new List<(float r, float y, TvColor c)> { (0f, -0.096f, Metal), (0.0145f, -0.096f, Metal), (0.0175f, -0.0935f, Metal), (0.0185f, -0.09f, Metal), (0.0185f, -0.0665f, Metal), (0.0172f, -0.0655f, Glass), (0.0172f, -0.0635f, Glass), (R, -0.0625f, Metal), (R, -0.055f, Metal) };
        // The grip: fine ribs
        for (int i = 0; i < 24; i++)
        {
            float y = -0.0545f + i * 0.0036f;
            p.Add((R * 0.965f, y, Glass)); p.Add((R * 0.965f, y + 0.001f, Glass)); p.Add((R, y + 0.0015f, Black)); p.Add((R, y + 0.0033f, Black));
        }
        p.Add((R, 0.034f, Metal)); p.Add((0.021f, 0.036f, Metal)); p.Add((0.021f, 0.074f, Glass));
        // The head and the mirror in it
        p.Add((0.0245f, 0.0745f, Metal)); p.Add((0.0315f, 0.084f, Metal)); p.Add((0.0335f, 0.087f, Metal)); p.Add((0.0335f, 0.108f, Metal)); p.Add((0.0325f, 0.109f, Glass)); p.Add((0.0325f, 0.1105f, Glass));
        p.Add((0.0345f, 0.1115f, Black)); p.Add((0.0345f, 0.1265f, Black)); p.Add((0.033f, 0.1285f, Metal)); p.Add((0.029f, 0.1285f, Metal)); p.Add((0.028f, 0.1255f, Steel)); p.Add((0.021f, 0.113f, Chrome)); p.Add((0.0095f, 0.104f, Chrome));
        b.Lathe(new V3(), Z, p, 32);
        b.Disc(new V3(0f, 0f, 0.1045f), Z, 0.0098f, 18, Glow);
        // Flat sides and notches round the cap
        for (int i = 0; i < 8; i++)
        {
            double a = Math.PI * i / 4;
            V3 o = X * (float)Math.Cos(a) + Y * (float)Math.Sin(a), side = V3.Cross(Z, o);
            b.Slab(o * 0.0168f, side, o, Z, 0.0088f, 0.0062f, 0.0012f, -0.0915f, -0.0695f, Black, Black);
        }
        // The neck: a block with rounded corners, cut by slits, and the button in its ring on top
        b.Slab(new V3(), X, Y, Z, 0.047f, 0.047f, 0.011f, 0.0385f, 0.0605f, Metal, Metal, 1f, 0.94f);
        for (int i = 0; i < 3; i++) b.Slab(new V3(), X, Y, Z, 0.0475f, 0.0475f, 0.012f, 0.0628f + i * 0.0042f, 0.0652f + i * 0.0042f, Metal, Metal);
        V3 top = TorchButton - Y * 0.0027f;
        b.Lathe(top, Y, new List<(float, float, TvColor)> { (0.0098f, -0.003f, Black), (0.0098f, 0.0012f, Black), (0.0091f, 0.0019f, Thread), (0.0080f, 0.0019f, Thread), (0.0077f, 0.0006f, Glass), (0.0072f, 0.0006f, Glass), (0.0070f, 0.0020f, Strap), (0.0045f, 0.0027f, Strap), (0f, 0.0027f, Strap) }, 22);
        return b.Done();
    }

    // The lantern hangs from its handle (0) straight down. Its light is LanternFlame below the hand.
    public const float LanternFlame = -0.225f, LanternFoot = -0.31f, LanternHalf = 0.058f;
    const float DoorTop = -0.135f, DoorLow = -0.285f;

    // The whole lantern but its door, glass and flame. bent: knocked crooked (it lies broken on the ground)
    public static TvShape Lantern(bool bent)
    {
        var b = new TvShapeBuilder(new TvRandom(8));
        V3 X = V3.Right, Y = V3.Up, Z = V3.Fwd;
        const float H = LanternHalf;
        TvColor dark = Iron.Shade(0.75f);
        // The handle: a wire bow with a wooden grip, on two ears of the roof
        V3 last = new V3(-0.047f, -0.116f, 0f);
        b.Limb(0.047f, -0.098f, 0f, 0.047f, -0.116f, 0f, 0.0021f, 0.0021f, 8, Iron);
        foreach (float x in new[] { -0.047f, 0.047f }) b.Blob(1f, 0.0055f, 0.0055f, 0.0055f, x, -0.1115f, 0f, 0f, 1, false, Iron);
        for (int i = 1; i <= 14; i++)
        {
            double a = Math.PI * i / 14;
            var q = new V3(-0.047f * (float)Math.Cos(a), -0.098f + 0.098f * (float)Math.Pow(Math.Sin(a), 0.7), 0f);
            b.Limb(last.x, last.y, last.z, q.x, q.y, q.z, 0.0021f, 0.0021f, 8, Iron);
            last = q;
        }
        b.Lathe(new V3(0f, -0.002f, 0f), X, new List<(float, float, TvColor)> { (0f, -0.021f, Brass), (0.006f, -0.021f, Brass), (0.0074f, -0.012f, Brass), (0.0074f, 0.012f, Brass), (0.006f, 0.021f, Brass), (0f, 0.021f, Brass) }, 12);
        // The chimney and the roof
        b.Lathe(new V3(), Y, new List<(float, float, TvColor)> { (0f, -0.068f, Iron), (0.017f, -0.071f, Iron), (0.026f, -0.078f, Iron), (0.026f, -0.081f, dark), (0.019f, -0.083f, dark), (0.019f, -0.098f, dark) }, 18);
        V3 Roof(int k, float h, float y) => new V3(k == 0 || k == 3 ? -h : h, y, k < 2 ? h : -h);
        for (int k = 0; k < 4; k++)
        {
            V3 a = Roof(k, H + 0.007f, -0.126f), c = Roof((k + 1) % 4, H + 0.007f, -0.126f), d = Roof((k + 1) % 4, 0.018f, -0.092f), e = Roof(k, 0.018f, -0.092f);
            b.Quad(a, c, d, e, new V3(0f, -0.14f, 0f), Iron);
        }
        b.Slab(new V3(0f, -0.13f, 0f), X, Z, Y, 2f * H + 0.014f, 2f * H + 0.014f, 0.004f, -0.004f, 0.004f, dark, Iron);
        // The foot
        b.Slab(new V3(0f, -0.292f, 0f), X, Z, Y, 2f * H + 0.004f, 2f * H + 0.004f, 0.004f, -0.004f, 0.007f, dark, Iron);
        b.Slab(new V3(0f, LanternFoot, 0f), X, Z, Y, 2f * H + 0.018f, 2f * H + 0.018f, 0.006f, 0f, 0.014f, dark, Iron);
        // The corner posts and the frames of three sides (the fourth, ahead, is the door)
        for (int k = 0; k < 4; k++)
        {
            V3 a = Roof(k, H - 0.003f, -0.134f);
            float slip = bent && k == 1 ? 0.012f : 0f;
            b.Limb(a.x, a.y, a.z, a.x + slip, DoorLow, a.z, 0.0042f, 0.0042f, 8, Iron);
        }
        for (int k = 1; k < 4; k++)
        {
            V3 a = Roof(k, H - 0.003f, 0f), c = Roof((k + 1) % 4, H - 0.003f, 0f);
            foreach (float y in new[] { DoorTop - 0.004f, DoorLow + 0.004f })
                b.Limb(a.x, y, a.z, c.x, y, c.z, 0.003f, 0.003f, 6, Iron);
            // a thin bar across the glass
            b.Limb((a.x + c.x) * 0.5f, DoorTop, (a.z + c.z) * 0.5f, (a.x + c.x) * 0.5f, DoorLow, (a.z + c.z) * 0.5f, 0.0016f, 0.0016f, 6, Iron);
        }
        // The candle in its cup
        b.Lathe(new V3(), Y, new List<(float, float, TvColor)> { (0f, -0.283f, Brass), (0.024f, -0.284f, Brass), (0.024f, -0.279f, Brass), (0.0175f, -0.279f, Brass), (0.0165f, -0.272f, Brass) }, 18);
        b.Lathe(new V3(), Y, new List<(float, float, TvColor)> { (0.0145f, -0.283f, Wax), (0.0145f, -0.2425f, Wax), (0.0125f, -0.2405f, Wax), (0.006f, -0.2425f, Wax.Shade(0.93f)), (0f, -0.2432f, Wax.Shade(0.9f)) }, 16);
        b.Limb(0f, -0.243f, 0f, 0.0006f, -0.2355f, 0f, 0.0009f, 0.0007f, 6, TvColor.Hex("#2a211a"));
        return b.Done();
    }

    // The door's frame, hung on its left post (0 at the hinge, x across, the lantern's own heights)
    public const float DoorWide = 2f * (LanternHalf - 0.003f);
    public static readonly V3 DoorHinge = new V3(-(LanternHalf - 0.003f), 0f, LanternHalf - 0.001f);
    public static TvShape LanternDoor()
    {
        var b = new TvShapeBuilder(new TvRandom(8));
        const float W = DoorWide - 0.004f;
        foreach (float y in new[] { DoorTop - 0.003f, DoorLow + 0.003f }) b.Limb(0f, y, 0f, W, y, 0f, 0.0032f, 0.0032f, 6, Iron);
        foreach (float x in new[] { 0f, W }) b.Limb(x, DoorTop - 0.003f, 0f, x, DoorLow + 0.003f, 0f, 0.0032f, 0.0032f, 6, Iron);
        b.Blob(1f, 0.005f, 0.005f, 0.005f, W - 0.001f, -0.21f, 0.006f, 0f, 1, false, Brass);
        return b.Done();
    }

    // The three fixed panes, or the door's one: thin sheets for a see-through material
    public static TvShape LanternGlass(bool door)
    {
        var b = new TvShapeBuilder(new TvRandom(8));
        const float H = LanternHalf - 0.003f;
        TvColor c = TvColor.Hex("#dfe9e6");
        if (door) b.Sheet(new V3(0f, DoorLow, 0f), new V3(DoorWide - 0.004f, DoorLow, 0f), new V3(DoorWide - 0.004f, DoorTop, 0f), new V3(0f, DoorTop, 0f), c);
        else
        {
            b.Sheet(new V3(H, DoorLow, H), new V3(H, DoorLow, -H), new V3(H, DoorTop, -H), new V3(H, DoorTop, H), c);
            b.Sheet(new V3(H, DoorLow, -H), new V3(-H, DoorLow, -H), new V3(-H, DoorTop, -H), new V3(H, DoorTop, -H), c);
            b.Sheet(new V3(-H, DoorLow, -H), new V3(-H, DoorLow, H), new V3(-H, DoorTop, H), new V3(-H, DoorTop, -H), c);
        }
        return b.Done();
    }

    // One splinter of the broken glass, lying flat
    public static TvShape Shard(int i)
    {
        var r = new TvRandom(40 + i);
        var b = new TvShapeBuilder(r);
        float s = r.Range(0.018f, 0.045f), a = r.Range(0f, 6.28f);
        V3 P(float t, float k) => new V3((float)Math.Cos(a + t) * s * k, 0f, (float)Math.Sin(a + t) * s * k);
        V3 p = P(0f, 1f), q = P(1.9f + r.Range(0f, 0.6f), r.Range(0.4f, 0.9f)), w = P(3.9f + r.Range(0f, 0.8f), r.Range(0.3f, 1f));
        TvColor c = TvColor.Hex("#dfeeea");
        V3 up = V3.Up * 0.002f;
        b.Quad(p + up, q + up, w + up, w + up, new V3(0f, -1f, 0f), c);
        b.Quad(p, q, w, w, new V3(0f, 1f, 0f), c);
        return b.Done();
    }

    // The match: from the fingers (0) along +z. length: what is left of the wood; the tip is burnt
    public const float MatchLength = 0.07f;
    // burnt: lit or gone out, its head is no more than the black end of the wood
    public static TvShape Match(bool burnt)
    {
        var b = new TvShapeBuilder(new TvRandom(8));
        const float Thick = 0.0021f;        // (a little thicker than a real one, so that it is seen running)
        b.Limb(0f, 0f, -0.014f, 0f, 0f, MatchLength * 0.7f, Thick, Thick, 6, Wood);
        b.Limb(0f, 0f, MatchLength * 0.7f, 0f, 0f, MatchLength, Thick, Thick * (burnt ? 0.55f : 0.8f), 6, TvColor.Hex("#7a5630"), TvColor.Hex("#1c1613"));
        if (!burnt) b.Blob(1f, 0.0032f, 0.0032f, 0.0044f, 0f, 0f, MatchLength, 0f, 1, false, TvColor.Hex("#2a1a16"));
        return b.Done();
    }

    // A flame standing on 0, h high: it glows by itself at night
    public static TvShape Flame(float h)
    {
        var b = new TvShapeBuilder(new TvRandom(8));
        b.Lathe(new V3(), V3.Up, Drop(h * 0.1f, h * 0.76f, h * 0.115f, (t) => Glow), 14);
        return b.Done();
    }

    // The flame's thin orange outside, blue at its foot, seen through (TvLampItem). Its colours are light as such (linear)
    public static TvShape FlameShell(float h)
    {
        var b = new TvShapeBuilder(new TvRandom(8));
        TvColor blue = TvColor.Hex("#0b1ab5"), amber = TvColor.Hex("#ff7a12"), red = TvColor.Hex("#ff3c04");
        b.Lathe(new V3(), V3.Up, Drop(0f, h, h * 0.2f, (t) => t < 0.12f ? blue : t < 0.55f ? amber : red), 16);
        return b.Done();
    }

    // How wide the flame's outside is, t of the way up it (0 to 1), as a share of its height (its glow: TvLampItem)
    public static float FlameWide(float t)
    {
        List<(float r, float y, TvColor c)> line = Drop(0f, 1f, 0.2f, _ => Glow);
        for (int i = 0; i + 1 < line.Count; i++)
            if (t <= line[i + 1].y) return line[i].r + (line[i + 1].r - line[i].r) * Math.Max(0f, t - line[i].y) / (line[i + 1].y - line[i].y);
        return 0f;
    }

    // The outline of a flame from `low` up to `top`, w wide each way: round below, drawn out to a point
    static List<(float, float, TvColor)> Drop(float low, float top, float w, System.Func<float, TvColor> color)
    {
        float[] at = { 0f, 0.03f, 0.09f, 0.18f, 0.28f, 0.4f, 0.54f, 0.7f, 0.86f, 1f }, wide = { 0f, 0.45f, 0.76f, 0.96f, 1f, 0.92f, 0.71f, 0.43f, 0.18f, 0f };
        var line = new List<(float, float, TvColor)>();
        for (int i = 0; i < at.Length; i++) line.Add((w * wide[i], low + (top - low) * at[i], color(at[i])));
        return line;
    }

    // The matchbox: a sleeve with a drawer in it, brown striking sides, no words
    public const float BoxWide = 0.045f, BoxThick = 0.016f, BoxLong = 0.074f;

    public static TvShape Matchbox()
    {
        var b = new TvShapeBuilder(new TvRandom(8));
        TvColor blue = TvColor.Hex("#2f5f8a"), yellow = TvColor.Hex("#e3b93c"), brown = TvColor.Hex("#5a3d2e"), card = TvColor.Hex("#d8c7a4");
        float w = BoxWide * 0.5f, h = BoxThick * 0.5f, l = BoxLong * 0.5f;
        b.Box(-w, -h, -l, w, h, l, blue);
        b.Box(-w + 0.0018f, -h + 0.0018f, -l - 0.0015f, w - 0.0018f, h - 0.0018f, l + 0.0015f, card);
        b.Box(-w - 0.0004f, -h + 0.002f, -l + 0.0015f, w + 0.0004f, h - 0.002f, l - 0.0015f, brown);
        b.Disc(new V3(0f, h + 0.0003f, 0.012f), V3.Up, 0.0145f, 20, yellow);
        b.Disc(new V3(0f, h + 0.0004f, 0.012f), V3.Up, 0.008f, 16, TvColor.Hex("#c94a2c"));
        return b.Done();
    }
}

// ---- The parts the lamps are put together from ----
public partial class TvShapeBuilder
{
    int V(V3 a, V3 n, TvColor c) => V(a.x, a.y, a.z, n.x, n.y, n.z, c);

    // Two triangles a b c d, seen from the side their normal looks at
    void Face(int a, int b, int c, int d, bool turn)
    {
        if (turn) { t.Add(a); t.Add(c); t.Add(b); t.Add(a); t.Add(d); t.Add(c); }
        else { t.Add(a); t.Add(b); t.Add(c); t.Add(a); t.Add(c); t.Add(d); }
    }

    // Whether a b c must be turned to look the way of n (as Box and FlatTri do it)
    static bool Turned(V3 a, V3 b, V3 c, V3 n) => V3.Dot(V3.Cross(b - a, c - a), n) < 0f;

    // A flat four-cornered face looking away from `from`
    public void Quad(V3 a, V3 b, V3 c, V3 d, V3 from, TvColor col)
    {
        V3 n = V3.Cross(b - a, c - a).Normalized;
        if (V3.Dot(n, (a + c) * 0.5f - from) < 0f) n = n * -1f;
        Face(V(a, n, col), V(b, n, col), V(c, n, col), V(d, n, col), Turned(a, b, c, n));
    }

    // A thin sheet seen from both sides
    public void Sheet(V3 a, V3 b, V3 c, V3 d, TvColor col)
    {
        V3 n = V3.Cross(b - a, c - a).Normalized;
        Quad(a, b, c, d, a - n, col);
        Quad(a, b, c, d, a + n, col);
    }

    // A round flat face
    public void Disc(V3 o, V3 n, float r, int sides, TvColor col)
    {
        n = n.Normalized;
        Across(n, out V3 u, out V3 w);
        int mid = V(o, n, col);
        for (int i = 0; i <= sides; i++)
        {
            double a = 6.283185307 * i / sides;
            V(o + u * ((float)Math.Cos(a) * r) + w * ((float)Math.Sin(a) * r), n, col);
        }
        bool turn = Turned(o, o + u, o + w, n);
        for (int i = 1; i <= sides; i++) { t.Add(mid); t.Add(mid + (turn ? i + 1 : i)); t.Add(mid + (turn ? i : i + 1)); }
    }

    // A flat ring
    public void Ring(V3 o, V3 n, float r0, float r1, int sides, TvColor col) =>
        Lathe(o, n, new List<(float, float, TvColor)> { (r1, 0f, col), (r0, 0f, col) }, sides);

    static void Across(V3 n, out V3 u, out V3 w)
    {
        u = V3.Cross(Math.Abs(n.y) < 0.9f ? V3.Up : V3.Right, n).Normalized;
        w = V3.Cross(n, u);
    }

    // Turned on a lathe: the outline (radius, how far along the axis, colour), from one end to the other; every step
    // of it has its own edge, round the axis it is smooth. The outside is on the outline's left going along the axis.
    public void Lathe(V3 o, V3 axis, List<(float r, float y, TvColor c)> outline, int sides)
    {
        axis = axis.Normalized;
        Across(axis, out V3 u, out V3 w);
        for (int k = 0; k + 1 < outline.Count; k++)
        {
            var a = outline[k]; var b = outline[k + 1];
            float dr = b.r - a.r, dy = b.y - a.y, l = (float)Math.Sqrt(dr * dr + dy * dy);
            if (l < 1e-7f) continue;
            float nr = dy / l, ny = -dr / l;
            int first = p.Count / 3;
            for (int i = 0; i <= sides; i++)
            {
                double g = 6.283185307 * i / sides;
                V3 d = u * (float)Math.Cos(g) + w * (float)Math.Sin(g), n = d * nr + axis * ny;
                V(o + axis * a.y + d * a.r, n, a.c);
                V(o + axis * b.y + d * b.r, n, b.c);
            }
            V3 d0 = u, d1 = u * 0.9f + w * 0.43f;
            V3 pa = axis * a.y + d0 * a.r, pb = axis * b.y + d0 * b.r, pc = axis * a.y + d1 * a.r, pd = axis * b.y + d1 * b.r, look = (d0 + d1) * (0.5f * nr) + axis * ny;
            bool turn = a.r > 1e-6f ? Turned(pa, pb, pc, look) : !Turned(pb, pa, pd, look);
            for (int i = 0; i < sides; i++)
            {
                int q = first + i * 2;
                Face(q, q + 1, q + 3, q + 2, turn);
            }
        }
    }

    // A block with rounded corners: w wide (x), h high (y), from z0 to z1 along z. backShare / frontShare: that end's size
    public void Slab(V3 o, V3 x, V3 y, V3 z, float w, float h, float r, float z0, float z1, TvColor side, TvColor front, float frontShare = 1f, float backShare = 1f)
    {
        const int Corner = 4;
        r = Math.Min(r, Math.Min(w, h) * 0.499f);
        int count = 4 * (Corner + 1);
        var at = new V3[count]; var n = new V3[count];
        for (int c = 0; c < 4; c++)
            for (int i = 0; i <= Corner; i++)
            {
                double a = (c + i / (double)Corner) * Math.PI / 2;
                float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
                float sx = c == 0 || c == 3 ? 1f : -1f, sy = c < 2 ? 1f : -1f;
                at[c * (Corner + 1) + i] = x * (sx * (w * 0.5f - r) + ca * r) + y * (sy * (h * 0.5f - r) + sa * r);
                n[c * (Corner + 1) + i] = x * ca + y * sa;
            }
        // The edges are broken a little, so they catch the light
        float e = Math.Min(0.0012f, (z1 - z0) * 0.25f), low = 1f - 2f * e / Math.Min(w, h);
        var rings = new[] { (z0, backShare * low), (z0 + e, backShare), (z1 - e, frontShare), (z1, frontShare * low) };
        for (int k = 0; k < 3; k++)
        {
            float lean = k == 0 ? -1f : k == 2 ? 1f : 0f;
            int first = p.Count / 3;
            for (int i = 0; i <= count; i++)
            {
                int j = i % count;
                V3 m = (n[j] + z * lean).Normalized;
                V(o + at[j] * rings[k].Item2 + z * rings[k].Item1, m, side);
                V(o + at[j] * rings[k + 1].Item2 + z * rings[k + 1].Item1, m, side);
            }
            bool turn = Turned(at[0] + z * z0, at[0] + z * z1, at[1] + z * z1, n[0] + n[1]);
            for (int i = 0; i < count; i++) Face(first + i * 2, first + i * 2 + 1, first + i * 2 + 3, first + i * 2 + 2, turn);
        }
        foreach (bool ahead in new[] { false, true })
        {
            V3 m = ahead ? z : z * -1f, mid = o + z * (ahead ? z1 : z0);
            int c = V(mid, m, ahead ? front : side);
            float share = rings[ahead ? 3 : 0].Item2;
            for (int i = 0; i <= count; i++) V(mid + at[i % count] * share, m, ahead ? front : side);
            bool turn = Turned(new V3(), at[0], at[2], m);
            for (int i = 1; i <= count; i++) { t.Add(c); t.Add(c + (turn ? i + 1 : i)); t.Add(c + (turn ? i : i + 1)); }
        }
    }

    // A strap: count steps along it, across from v -1 to 1, its inside against the head and its outside; two lighter threads
    public void Cloth(int count, Func<int, float, V3> inside, Func<int, float, V3> outside, bool closed, TvColor col, TvColor thread)
    {
        float[] across = { -1f, -0.72f, -0.62f, 0.62f, 0.72f, 1f };
        V3 Out(int i, float v) => (outside(i, v) - inside(i, v)).Normalized;
        int Wrap(int i) => closed ? (i + count) % count : Math.Max(0, Math.Min(count, i));
        for (int k = 0; k + 1 < across.Length; k++)
        {
            TvColor c = k == 1 || k == 3 ? thread : col;
            int first = p.Count / 3;
            for (int i = 0; i <= count; i++)
            {
                int j = Wrap(i);
                V(outside(j, across[k]), Out(j, across[k]), c);
                V(outside(j, across[k + 1]), Out(j, across[k + 1]), c);
            }
            bool turn = Turned(outside(0, across[k]), outside(0, across[k + 1]), outside(1, across[k]), Out(0, across[k]));
            for (int i = 0; i < count; i++) Face(first + i * 2, first + i * 2 + 1, first + i * 2 + 3, first + i * 2 + 2, turn);
        }
        foreach (float v in new[] { -1f, 1f })
        {
            int first = p.Count / 3;
            V3 Edge(int j) => (outside(j, v) - outside(j, 0f)).Normalized;
            for (int i = 0; i <= count; i++)
            {
                int j = Wrap(i);
                V(outside(j, v), Edge(j), col);
                V(inside(j, v) - Out(j, v) * 0.002f, Edge(j), col);
            }
            bool turn = Turned(outside(0, v), inside(0, v), outside(1, v), Edge(0));
            for (int i = 0; i < count; i++) Face(first + i * 2, first + i * 2 + 1, first + i * 2 + 3, first + i * 2 + 2, turn);
        }
    }

    // A bent plate lying on the head: a grid of s (0..1) by v (0..1), with an edge down to its inside
    public void Plate(int ns, int nv, Func<float, float, V3> outside, Func<float, float, V3> inside, bool mirrored, TvColor col)
    {
        V3 N(float s, float v)
        {
            const float D = 0.05f;
            V3 a = outside(Math.Min(1f, s + D), v) - outside(Math.Max(0f, s - D), v), b = outside(s, Math.Min(1f, v + D)) - outside(s, Math.Max(0f, v - D));
            V3 n = V3.Cross(a, b).Normalized;
            return V3.Dot(n, outside(s, v) - inside(s, v)) < 0f ? n * -1f : n;
        }
        int first = p.Count / 3;
        for (int i = 0; i <= ns; i++)
            for (int j = 0; j <= nv; j++)
            {
                float s = i / (float)ns, v = j / (float)nv;
                V(outside(s, v), N(s, v), col);
            }
        bool turn = Turned(outside(0.4f, 0.4f), outside(0.6f, 0.4f), outside(0.6f, 0.6f), N(0.5f, 0.5f));
        for (int i = 0; i < ns; i++)
            for (int j = 0; j < nv; j++)
            {
                int a = first + i * (nv + 1) + j;
                Face(a, a + nv + 1, a + nv + 2, a + 1, turn);
            }
        // The edges
        void Edge(Func<float, (float s, float v)> at, int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                var q = at(i / (float)steps); var w = at((i + 1) / (float)steps);
                Quad(outside(q.s, q.v), outside(w.s, w.v), inside(w.s, w.v), inside(q.s, q.v), outside(0.5f, 0.5f), col.Shade(1.25f));
            }
        }
        Edge(k => (k, 0f), ns); Edge(k => (k, 1f), ns); Edge(k => (0f, k), 1); Edge(k => (1f, k), 1);
    }
}
