using System;

// Hands round lamps, for the runners the others see (Night-O, 2026-12-28): how the fingers of the runner's body (TvHuman) bend
// round what they hold (TvHandGrip), and how the matchbox lies. The player's own hands before their own eyes: RunHand.
public static class TvLampHand
{
    // How the joints of the four fingers bend round something round (its axis through `on` along `way`, r thick, all in the
    // hand's own frame and in hand lengths): each joint until that part of the finger touches it
    public static float[,] Round(V3 on, V3 way, float r)
    {
        const float Finger = 0.047f;
        float[] part = { 0.45f, 0.29f, 0.26f }, most = { 1.5f, 1.75f, 1.2f };
        var bend = new float[4, 3];
        for (int k = 0; k < 4; k++)
        {
            V3 f = FingerEnd[k] - FingerRoot[k], from = FingerRoot[k];
            float length = f.Length, angle = (float)Math.Atan2(f.x, Math.Sqrt(f.y * f.y + f.z * f.z));
            for (int j = 0; j < 3; j++)
            {
                float best = -0.35f, b = -0.35f;
                V3 End(float turn, float share) => from + new V3((float)Math.Sin(angle + turn), (float)Math.Cos(angle + turn), 0f) * (length * part[j] * share);
                for (; b <= most[j]; b += 0.02f)
                {
                    bool free = true;
                    for (int q = 1; q <= 4 && free; q++)
                    {
                        V3 to = End(b, q * 0.25f) - on;
                        free = (to - way * V3.Dot(to, way)).Length >= r + Finger * (1f - 0.12f * j);
                    }
                    if (free) best = b;
                    else if (b > 0f) break;
                }
                bend[k, j] = best;
                from = End(best, 1f);
                angle += best;
            }
        }
        return bend;
    }

    // ---- The open hand ----
    // Everything in the hand's own frame and in hand lengths, for the left hand: y along the hand, x out of the palm, z towards
    // the little finger

    public static readonly V3 ThumbRoot = new V3(0.12f, 0.2f, -0.2f), ThumbTip = new V3(0.26f, 0.52f, -0.33f);

    // The fingers of the open hand, from the first to the little one: where they start and end
    static readonly V3[] FingerRoot = { new V3(0.06f, 0.51f, -0.145f), new V3(0.06f, 0.54f, -0.03f), new V3(0.06f, 0.52f, 0.08f), new V3(0.07f, 0.46f, 0.18f) };
    static readonly V3[] FingerEnd = { new V3(0.21f, 0.83f, -0.19f), new V3(0.22f, 0.89f, 0.015f), new V3(0.22f, 0.83f, 0.19f), new V3(0.2f, 0.67f, 0.28f) };

    // How the box lies before the eyes: the lid seen from above and behind, the far end pointing inwards and away
    public static void BoxLies(int i, out V3 along, out V3 up)
    {
        float inward = i == 0 ? 1f : -1f;
        up = new V3(0.05f * inward, 0.82f, -0.55f).Normalized;
        along = V3.ProjectOnPlane(new V3(0.72f * inward, 0.2f, 0.7f), up).Normalized;
    }

    // A place on the open hand (and the way it faces) moved to where it is when the hand holds something: the tip of the
    // thumb towards thumbTo (in the hand's own frame, for the left hand), the fingers' joints bent as in `bend`
    public static void Bent(ref V3 p, ref V3 n, TvHuman.Frame h, float l, float inward, V3 thumbTo, float[,] bend)
    {
        V3 q = p - h.o;
        q = new V3(V3.Dot(q, h.x) * inward, V3.Dot(q, h.y), V3.Dot(q, h.z)) / l;
        V3 m = new V3(V3.Dot(n, h.x) * inward, V3.Dot(n, h.y), V3.Dot(n, h.z));

        V3 thumb = (ThumbTip - ThumbRoot).Normalized;
        float s = V3.Dot(q - ThumbRoot, thumb), off = (q - ThumbRoot - thumb * s).Length;
        float isThumb = Soft((0.15f - off) / 0.07f) * Soft((0.6f - s) / 0.1f);
        if (isThumb > 0f && s > 0f)
        {
            V3 to = (thumbTo - ThumbRoot).Normalized;
            V3 axis = V3.Cross(thumb, to);
            float turn = (float)Math.Asin(Math.Min(1f, axis.Length)) * isThumb * Soft(s / 0.16f);
            Turn(ref q, ref m, ThumbRoot, axis.Normalized, turn);
        }
        else
        {
            int k = q.z < -0.075f ? 0 : q.z < 0.055f + Math.Max(0f, q.y - 0.5f) * 0.14f ? 1 : q.z < 0.19f + (q.y - 0.5f) * 0.12f ? 2 : 3;
            V3 root = FingerRoot[k], way = FingerEnd[k] - root;
            float f = V3.Dot(q - root, way) / V3.Dot(way, way);
            if (f > -0.12f)
            {
                V3 axis = V3.Cross(way, new V3(1f, 0f, 0f)).Normalized;
                // Each joint from the tip inwards, then the finger laid beside the next one
                float whole = Soft((f + 0.12f) / 0.2f);
                Turn(ref q, ref m, root + way * 0.74f, axis, bend[k, 2] * Soft((f - 0.68f) / 0.12f));
                Turn(ref q, ref m, root + way * 0.45f, axis, bend[k, 1] * Soft((f - 0.38f) / 0.14f));
                Turn(ref q, ref m, root, axis, bend[k, 0] * whole);
                Turn(ref q, ref m, root, new V3(1f, 0f, 0f), (float)Math.Atan2(way.z, way.y) * -whole);
            }
        }
        q = q * l;
        p = h.o + h.x * (q.x * inward) + h.y * q.y + h.z * q.z;
        n = h.x * (m.x * inward) + h.y * m.y + h.z * m.z;
    }

    static float Soft(float t)
    {
        t = Math.Max(0f, Math.Min(1f, t));
        return t * t * (3f - 2f * t);
    }

    static void Turn(ref V3 p, ref V3 n, V3 about, V3 axis, float angle)
    {
        if (angle == 0f) return;
        float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
        V3 Round(V3 v) => v * c + V3.Cross(axis, v) * s + axis * (V3.Dot(axis, v) * (1f - c));
        p = about + Round(p - about);
        n = Round(n);
    }

    public delegate void Moved(ref V3 p, ref V3 n);

    // Where the tip of the thumb meets the first finger curled round it (2026-12-28, Anders: the match was not seen: it
    // was held at the third finger, behind the hand). Also for the runner the others see (TvRunnerGait.LampAt)
    public static V3 Pinch(TvHuman.Frame h, float l, int i)
    {
        float inward = i == 0 ? 1f : -1f;
        return h.o + h.y * (0.535f * l) + h.x * (0.185f * inward * l) - h.z * (0.25f * l);
    }
}
