using System;
using System.Collections.Generic;

// The player's own arm and hand round a lamp, seen with their own eyes (Night-O, 2026-12-28): cut out of the runner's real
// body (TvHuman), so it is the same hand, sleeve and colours the others see. Made once for a race, in the lamp's own frame:
// 0 where the hand holds it, +z the way the lamp points, +y up.
public static class TvLampHand
{
    // Holding a lamp: the forearm comes up from below at the side of the view, the hand as the others see it round the lamp.
    // i: 0 the left hand, 1 the right
    public static TvShape Holding(TvHuman.Body body, LampKind kind, int i)
    {
        float side = i == 0 ? -1f : 1f;
        // The way the forearm and the hand point, and how the hand is turned about them
        V3 fore, along;
        float roll;
        switch (kind)
        {
            case LampKind.Lantern: fore = new V3(-0.5f * side, 0.5f, 0.7f); along = new V3(-0.22f * side, -0.05f, 0.97f); roll = 1.45f; break;
            case LampKind.Torch: return HoldingTorch(body, i);
            case LampKind.Match: fore = new V3(-0.34f * side, 0.42f, 0.84f); along = new V3(-0.5f * side, 0.2f, 0.84f); roll = 0.7f; break;
            default: fore = new V3(-0.3f * side, 0.16f, 0.93f); along = new V3(-0.2f * side, -0.5f, 0.84f); roll = 0f; break;
        }
        TvHuman.Rig r = body.rest.Copy();
        r.wrist[i] = r.shoulder[i] + V3.Fwd * 0.3f;
        r.elbow[i] = r.wrist[i] - fore.Normalized * body.fore;
        r.shoulder[i] = r.elbow[i] - (fore + new V3(-0.5f * side, 0f, 0.3f)).Normalized * body.upper;
        r.hand[i] = r.wrist[i] + along.Normalized * body.handLen;
        if (i == 0) r.rollL = roll; else r.rollR = roll;
        TvHuman.Frame h = TvHuman.Frames(r)[TvHuman.HandL + i];
        float l = body.handLen, inward = -side;
        V3 at = kind == LampKind.Match ? Pinch(body, r, i) : h.o + h.y * (0.5f * l) + h.x * (0.125f * inward * l) - h.z * (0.08f * l);
        return Cut(body, r, i, at, V3.Right, V3.Up, V3.Fwd);
    }

    // Working with something small between the fingers: the arm stretched out along +z, 0 where the fingers meet and the
    // shoulder at -z (Reach metres back)
    public static TvShape Reaching(TvHuman.Body body, int i, out float reach)
    {
        TvHuman.Rig r = body.rest.Copy();
        V3 sh = r.shoulder[i];
        r.elbow[i] = sh + (V3.Fwd + V3.Up * -0.1f).Normalized * body.upper;
        r.wrist[i] = r.elbow[i] + (V3.Fwd + V3.Up * 0.1f).Normalized * body.fore;
        r.hand[i] = r.wrist[i] + (V3.Fwd + V3.Up * -0.12f).Normalized * body.handLen;
        if (i == 0) r.rollL = 0.8f; else r.rollR = 0.8f;
        V3 at = Pinch(body, r, i);
        reach = at.z - sh.z;
        return Cut(body, r, i, at, V3.Right, V3.Up, V3.Fwd);
    }

    // ---- The hand round the torch ----
    // (2026-12-28, Anders sent a picture: a whole hand round a thick torch; the fingers must go round it, not into it) How the
    // hand and its fingers lie: TvHandGrip, the same as for the runners the others see

    // 0 is on the torch's axis, +z the way it points, +y up. `body` must have open hands (OpenHanded)
    static TvShape HoldingTorch(TvHuman.Body body, int i)
    {
        float inward = i == 0 ? 1f : -1f, l = body.handLen;
        TvHandGrip.HandOnTorch(V3.Fwd, V3.Up, V3.Right * inward, out V3 palm, out V3 handY);
        TvHuman.Rig r = body.rest.Copy();
        r.wrist[i] = new V3();
        r.hand[i] = handY * l;
        // The forearm from the side and behind, a little from below
        r.elbow[i] = r.wrist[i] - new V3(0.5f * inward, 0.24f, 0.83f).Normalized * body.fore;
        r.shoulder[i] = r.elbow[i] - new V3(0.2f * inward, -0.7f, 0.6f).Normalized * body.upper;
        TvHuman.Frame h = Palm(r, i, palm);
        TvHandGrip.TorchIn(h, l, i, out V3 at, out V3 z, out V3 y);
        return Cut(body, r, i, at, V3.Cross(y, z), y, z, TvHandGrip.Fingers(TvHandGrip.Kind.Torch, h, l, i));
    }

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

    // The hand turned about itself until its palm looks the way of `palm`
    public static TvHuman.Frame Palm(TvHuman.Rig r, int i, V3 palm)
    {
        float inward = i == 0 ? 1f : -1f;
        r.rollL = r.rollR = 0f;
        TvHuman.Frame h = TvHuman.Frames(r)[TvHuman.HandL + i];
        float roll = (float)Math.Atan2(V3.Dot(palm * inward, h.z), V3.Dot(palm * inward, h.x));
        if (i == 0) r.rollL = roll; else r.rollR = -roll;
        return TvHuman.Frames(r)[TvHuman.HandL + i];
    }

    // ---- The hand round the matchbox ----
    // (2026-12-28, Anders sent a picture of how one holds it) The box lies on the side of the bent first finger with the
    // thumb on its lid; the other fingers are closed below it, their nails towards the eyes, so the whole striking side is
    // free. Everything in the hand's own frame and in hand lengths, for the left hand: y along the hand, x out of the palm,
    // z towards the little finger: the lid looks towards -z

    static readonly V3 BoxMid = new V3(0.175f, 0.62f, 0f);
    const float BoxUnder = -0.2f;               // the side of the first finger (z)
    const float BoxTurn = -0.05f;                // the box turned in the hand, its far end away from the eyes (radians)

    public static readonly V3 ThumbRoot = new V3(0.12f, 0.2f, -0.2f), ThumbTip = new V3(0.26f, 0.52f, -0.33f), ThumbOver = new V3(0.17f, 0.56f, 0f);

    // The fingers of the open hand, from the first to the little one: where they start and end, and how far each joint is
    // bent, from the knuckle out (radians)
    static readonly V3[] FingerRoot = { new V3(0.06f, 0.51f, -0.145f), new V3(0.06f, 0.54f, -0.03f), new V3(0.06f, 0.52f, 0.08f), new V3(0.07f, 0.46f, 0.18f) };
    static readonly V3[] FingerEnd = { new V3(0.21f, 0.83f, -0.19f), new V3(0.22f, 0.89f, 0.015f), new V3(0.22f, 0.83f, 0.19f), new V3(0.2f, 0.67f, 0.28f) };
    static readonly float[,] FingerBend = { { 0.05f, 0.55f, 0.6f }, { 1f, 1.65f, 0.9f }, { 1.05f, 1.65f, 0.9f }, { 1.05f, 1.6f, 0.9f } };

    // How the box lies before the eyes: the lid seen from above and behind, the far end pointing inwards and away
    public static void BoxLies(int i, out V3 along, out V3 up)
    {
        float inward = i == 0 ? 1f : -1f;
        up = new V3(0.05f * inward, 0.82f, -0.55f).Normalized;
        along = V3.ProjectOnPlane(new V3(0.72f * inward, 0.2f, 0.7f), up).Normalized;
    }

    // The arm with the matchbox: `at` is where the middle of the box is held, from the shoulder. 0 is that place and +z the
    // way from the shoulder to it, as in Reaching. `body` must have open hands (OpenHanded). boxZ, boxY: how the box lies
    public static TvShape HoldingBox(TvHuman.Body body, int i, V3 at, out float reach, out V3 boxZ, out V3 boxY)
    {
        float inward = i == 0 ? 1f : -1f, l = body.handLen;
        BoxLies(i, out V3 along, out V3 up);
        // The hand's own axes: the palm looks at the eyes, the thumb's side up
        float c = (float)Math.Cos(BoxTurn), s = (float)Math.Sin(BoxTurn), thick = TvLamps.BoxThick / l;
        V3 near = V3.Cross(up, along) * inward;
        V3 handY = along * c + near * s, palm = near * c - along * s;
        V3 wrist = at - (palm * BoxMid.x + handY * BoxMid.y - up * (BoxUnder - thick * 0.5f)) * l;

        TvHuman.Rig r = body.rest.Copy();
        // (the shoulder comes forward and out with a bent elbow, so the forearm lies more across and the wrist is hardly bent)
        V3 from = new V3(-0.1f * inward, 0.02f, 0.14f);
        r.shoulder[i] = from;
        r.wrist[i] = wrist;
        r.hand[i] = wrist + handY * l;
        // The elbow down and a little out
        float d = Math.Max(0.05f, (wrist - from).Length), a = (body.upper * body.upper - body.fore * body.fore + d * d) / (2f * d);
        V3 way = (wrist - from).Normalized;
        V3 bend = V3.ProjectOnPlane(new V3(-2.2f * inward, -1f, 0f), way).Normalized;
        r.elbow[i] = from + way * a + bend * (float)Math.Sqrt(Math.Max(0f, body.upper * body.upper - a * a));
        TvHuman.Frame h = Palm(r, i, palm);
        V3 onLid = ThumbOver + new V3(0f, 0f, BoxUnder - thick - 0.045f);

        reach = at.Length;
        V3 z = at.Normalized, x = V3.Cross(V3.Up, z).Normalized, y = V3.Cross(z, x);
        boxZ = new V3(V3.Dot(along, x), V3.Dot(along, y), V3.Dot(along, z));
        boxY = new V3(V3.Dot(up, x), V3.Dot(up, y), V3.Dot(up, z));
        return Cut(body, r, i, at, x, y, z, (ref V3 p, ref V3 n) => Bent(ref p, ref n, h, l, inward, onLid, FingerBend));
    }

    // The same person with open hands (their fingers can be bent one by one)
    public static TvHuman.Look OpenHanded(TvHuman.Look look)
    {
        int open = TvPeopleData.MorphIndex("open");
        if (open >= 0) look.face[open] = 1f;
        return look;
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

    static V3 Pinch(TvHuman.Body body, TvHuman.Rig r, int i) => Pinch(TvHuman.Frames(r)[TvHuman.HandL + i], body.handLen, i);

    // Where the tip of the thumb meets the first finger curled round it (2026-12-28, Anders: the match was not seen: it
    // was held at the third finger, behind the hand). Also for the runner the others see (TvRunnerGait.LampAt)
    public static V3 Pinch(TvHuman.Frame h, float l, int i)
    {
        float inward = i == 0 ? 1f : -1f;
        return h.o + h.y * (0.535f * l) + h.x * (0.185f * inward * l) - h.z * (0.25f * l);
    }

    // The skin of one arm, moved into the frame o, x, y, z
    public static TvShape Cut(TvHuman.Body body, TvHuman.Rig rig, int i, V3 o, V3 x, V3 y, V3 z, Moved hand = null)
    {
        TvPeopleData.Skin s = body.Skin(TvHuman.Close);
        TvHuman.Posed(body, TvHuman.Close, rig, out float[] p, out float[] n);
        // (not the seam over the shoulder, which goes on into the chest)
        bool Arm(int v)
        {
            int b = s.weight[v] >= 128 ? s.bones[v * 2] : s.bones[v * 2 + 1];
            return b == TvHuman.UpperL + i || b == TvHuman.LowerL + i || b == TvHuman.ForeL + i || b == TvHuman.HandL + i;
        }
        bool Hand(int v) => (s.weight[v] >= 128 ? s.bones[v * 2] : s.bones[v * 2 + 1]) == TvHuman.HandL + i;
        var index = new Dictionary<int, int>();
        var pos = new List<float>(); var nrm = new List<float>(); var col = new List<byte>(); var tri = new List<int>();
        int Corner(int v)
        {
            if (index.TryGetValue(v, out int k)) return k;
            k = index.Count;
            index[v] = k;
            V3 a = new V3(p[v * 3], p[v * 3 + 1], p[v * 3 + 2]), m = new V3(n[v * 3], n[v * 3 + 1], n[v * 3 + 2]);
            if (hand != null && Hand(v)) hand(ref a, ref m);
            a = a - o;
            pos.Add(V3.Dot(a, x)); pos.Add(V3.Dot(a, y)); pos.Add(V3.Dot(a, z));
            nrm.Add(V3.Dot(m, x)); nrm.Add(V3.Dot(m, y)); nrm.Add(V3.Dot(m, z));
            for (int c = 0; c < 3; c++) col.Add(s.plain[v * 3 + c]);
            return k;
        }
        for (int t = 0; t + 2 < s.tri.Length; t += 3)
        {
            int a = s.tri[t], b = s.tri[t + 1], c = s.tri[t + 2];
            if (!Arm(a) || !Arm(b) || !Arm(c)) continue;
            tri.Add(Corner(a)); tri.Add(Corner(b)); tri.Add(Corner(c));
        }
        return new TvShape { positions = pos.ToArray(), normals = nrm.ToArray(), colors = col.ToArray(), triangles = tri.ToArray() };
    }
}
