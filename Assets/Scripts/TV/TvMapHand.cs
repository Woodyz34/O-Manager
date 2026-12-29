using System;
using System.Collections.Generic;

// The player's own hand holding the map in front of the eyes, with the thumb compass on the thumb (run yourself, 2026-12-29,
// Anders sent a photo: the arm comes up from below at the map's side, the palm and the fingers lie behind the sheet, only the
// thumb lies on it, well in over the map, and the compass's strap goes round it). Cut out of the runner's real body like the
// hands round the lamps (TvLampHand), so it is the same hand, sleeve and colours the others see.
// Made in the sheet's own frame: x to the right, y up, z away from the eyes, 0 on the sheet under the strap round the thumb.
public static class TvMapHand
{
    // How far the hand and the thumb lean in over the map from straight up (radians), how much the fingers point away behind the
    // sheet (the heel of the hand is on the eyes' side of it, as on the photo), and half the thumb's thickness (hand lengths)
    const float Lean = 0.95f, ThumbLean = 0.5f, Away = 0.35f, HalfThumb = 0.05f;
    static readonly float[,] Bend = { { -0.3f, -0.16f, -0.12f }, { -0.3f, -0.18f, -0.14f }, { -0.3f, -0.16f, -0.12f }, { -0.26f, -0.16f, -0.1f } };
    // The strap: its middle and half its width, in hand lengths along the thumb from its root; how thick it is (m)
    const float StrapAt = 0.235f, StrapHalf = 0.045f, StrapThick = 0.0014f;

    // `body` must have open hands (TvLampHand.OpenHanded). i: 0 the left hand, 1 the right. strap: the compass's band round the thumb
    public static TvShape Holding(TvHuman.Body body, int i, TvColor band, out TvShape strap)
    {
        float inward = i == 0 ? 1f : -1f, l = body.handLen;
        TvHuman.Rig r = body.rest.Copy();
        r.wrist[i] = new V3();
        r.hand[i] = new V3((float)Math.Sin(Lean) * inward, (float)Math.Cos(Lean), Away).Normalized * l;
        // The forearm up from below, a little from the side and from the eyes
        r.elbow[i] = r.wrist[i] - new V3(0.34f * inward, 0.9f, 0.3f).Normalized * body.fore;
        r.shoulder[i] = r.elbow[i] - new V3(-0.15f * inward, 0.5f, 0.8f).Normalized * body.upper;
        TvHuman.Frame h = TvLampHand.Palm(r, i, V3.Fwd * -1f);
        V3 To(V3 v) => h.o + h.x * (v.x * inward * l) + h.y * (v.y * l) + h.z * (v.z * l);
        // The thumb flat along the sheet
        V3 root = To(TvLampHand.ThumbRoot), along = new V3((float)Math.Sin(ThumbLean) * inward, (float)Math.Cos(ThumbLean), 0f);
        V3 thumb = TvLampHand.ThumbRoot + new V3(V3.Dot(along, h.x) * inward, V3.Dot(along, h.y), V3.Dot(along, h.z)) * 0.37f;
        V3 mid = root + along * (StrapAt * l);
        // On the sheet under the strap
        V3 at = new V3(mid.x, mid.y, mid.z + HalfThumb * l);
        TvShape hand = TvLampHand.Cut(body, r, i, at, V3.Right, V3.Up, V3.Fwd,
            (ref V3 p, ref V3 n) => TvLampHand.Bent(ref p, ref n, h, l, inward, thumb, Bend));
        strap = Strap(hand, mid - at, along, StrapHalf * l, band);
        return hand;
    }

    // A band round the thumb: where rays from its middle leave the skin, a little further out
    static TvShape Strap(TvShape hand, V3 mid, V3 along, float half, TvColor band)
    {
        const int Round = 28, Rows = 5;
        V3 u = V3.Cross(along, V3.Fwd).Normalized, w = V3.Cross(along, u);
        var out_ = new float[Rows, Round];
        for (int row = 0; row < Rows; row++)
        {
            V3 o = mid + along * (half * (row * 2f / (Rows - 1) - 1f));
            for (int k = 0; k < Round; k++)
            {
                double a = k * 2.0 * Math.PI / Round;
                out_[row, k] = Leaves(hand, o, u * (float)Math.Cos(a) + w * (float)Math.Sin(a));
            }
        }
        var pos = new List<float>(); var nrm = new List<float>(); var col = new List<byte>(); var tri = new List<int>();
        for (int row = 0; row < Rows; row++)
        {
            V3 o = mid + along * (half * (row * 2f / (Rows - 1) - 1f));
            for (int k = 0; k < Round; k++)
            {
                double a = k * 2.0 * Math.PI / Round;
                V3 d = u * (float)Math.Cos(a) + w * (float)Math.Sin(a);
                // Tight as an elastic: evened out along the ring and across it
                float d0 = 0f, sum = 0f;
                for (int q = 0; q < Rows; q++)
                    for (int e = -2; e <= 2; e++)
                    {
                        float g = (3 - Math.Abs(e)) * (q == row ? 2f : 1f);
                        d0 += out_[q, (k + e + Round) % Round] * g;
                        sum += g;
                    }
                float far = Math.Max(d0 / sum, out_[row, k]) + StrapThick * (row == 0 || row == Rows - 1 ? 0.2f : 1f);
                V3 p = o + d * far, n = (d + along * (row == 0 ? -0.8f : row == Rows - 1 ? 0.8f : 0f)).Normalized;
                pos.Add(p.x); pos.Add(p.y); pos.Add(p.z);
                nrm.Add(n.x); nrm.Add(n.y); nrm.Add(n.z);
                // Woven: every other rib a little darker
                float shade = k % 2 == 0 ? 1f : 0.86f;
                col.Add((byte)(band.r * shade)); col.Add((byte)(band.g * shade)); col.Add((byte)(band.b * shade));
            }
        }
        for (int row = 0; row + 1 < Rows; row++)
            for (int k = 0; k < Round; k++)
            {
                int a = row * Round + k, b = row * Round + (k + 1) % Round, c = a + Round, d = b + Round;
                tri.Add(a); tri.Add(b); tri.Add(c);
                tri.Add(b); tri.Add(d); tri.Add(c);
            }
        return new TvShape { positions = pos.ToArray(), normals = nrm.ToArray(), colors = col.ToArray(), triangles = tri.ToArray() };
    }

    // How far from o (inside the thumb) along d the skin is; the web to the palm and the palm itself do not count
    static float Leaves(TvShape s, V3 o, V3 d)
    {
        const float Most = 0.019f;
        float best = -1f;
        V3 P(int c) => new V3(s.positions[c * 3], s.positions[c * 3 + 1], s.positions[c * 3 + 2]);
        for (int t = 0; t + 2 < s.triangles.Length; t += 3)
        {
            V3 a = P(s.triangles[t]);
            if ((a - o).Length > 0.05f) continue;
            V3 e1 = P(s.triangles[t + 1]) - a, e2 = P(s.triangles[t + 2]) - a, q = V3.Cross(d, e2);
            float det = V3.Dot(e1, q);
            if (Math.Abs(det) < 1e-12f) continue;
            V3 f = o - a, g = V3.Cross(f, e1);
            float x = V3.Dot(f, q) / det, y = V3.Dot(d, g) / det, z = V3.Dot(e2, g) / det;
            if (x < -0.001f || y < -0.001f || x + y > 1.001f || z < 0.002f) continue;
            if (best < 0f || z < best) best = z;
        }
        return best < 0f ? 0.011f : Math.Min(best, Most);
    }
}
