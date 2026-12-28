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

    static V3 Pinch(TvHuman.Body body, TvHuman.Rig r, int i) => Pinch(TvHuman.Frames(r)[TvHuman.HandL + i], body.handLen, i);

    // Where the tip of the thumb meets the first finger curled round it (2026-12-28, Anders: the match was not seen: it
    // was held at the third finger, behind the hand). Also for the runner the others see (TvRunnerGait.LampAt)
    public static V3 Pinch(TvHuman.Frame h, float l, int i)
    {
        float inward = i == 0 ? 1f : -1f;
        return h.o + h.y * (0.535f * l) + h.x * (0.185f * inward * l) - h.z * (0.25f * l);
    }

    // The skin of one arm, moved into the frame o, x, y, z
    static TvShape Cut(TvHuman.Body body, TvHuman.Rig rig, int i, V3 o, V3 x, V3 y, V3 z)
    {
        TvPeopleData.Skin s = body.Skin(TvHuman.Close);
        TvHuman.Posed(body, TvHuman.Close, rig, out float[] p, out float[] n);
        // (not the seam over the shoulder, which goes on into the chest)
        bool Arm(int v)
        {
            int b = s.weight[v] >= 128 ? s.bones[v * 2] : s.bones[v * 2 + 1];
            return b == TvHuman.UpperL + i || b == TvHuman.LowerL + i || b == TvHuman.ForeL + i || b == TvHuman.HandL + i;
        }
        var index = new Dictionary<int, int>();
        var pos = new List<float>(); var nrm = new List<float>(); var col = new List<byte>(); var tri = new List<int>();
        int Corner(int v)
        {
            if (index.TryGetValue(v, out int k)) return k;
            k = index.Count;
            index[v] = k;
            V3 a = new V3(p[v * 3], p[v * 3 + 1], p[v * 3 + 2]) - o, m = new V3(n[v * 3], n[v * 3 + 1], n[v * 3 + 2]);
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
