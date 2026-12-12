using System;
using System.Collections.Generic;
using MapImport;

// Ledges out from a bridge's street (2026-12-12, Anders on ML test 2920,1467: "lite ojämnheter kvar i marken"): the wall
// along the street turns out, a small house or wall closes the far end, and another wall comes back to the street and goes
// on along it. The paving in there lies level with the street, held up by those walls. The heights went through the house:
// the slope below filled the ledge and pulled the street's edge down with it, in ragged steps.
public partial class TvTown
{
    // Each ledge: the two corners at the street (a, b) and the two far ends (b's, a's): ax, az, bx, bz, bex, bez, aex, aez
    public readonly List<float[]> bays = new List<float[]>();

    const float BayGap = 8f;             // m: the most the ledge is open towards the street
    const float BayNearBridge = 45f;     // m: from a triangle line

    void FindBays(WorldLayer layer)
    {
        if (tags.Count == 0 || layer.lines == null) return;
        // Where a wall along a street turns: the corner, the way the wall came, and the end of the piece out
        var corners = new List<(WorldLine line, float x, float z, float ux, float uz, float ex, float ez, float turn)>();
        foreach (WorldLine l in layer.lines)
        {
            if (l.kind != WorldLineKind.HighWall || l.xy == null || l.xy.Length < 6) continue;
            int n = l.xy.Length / 2;
            for (int back = 0; back < 2; back++)
            {
                // (the piece out is the wall's last: 0-1 or its other end)
                int e = back == 0 ? 0 : n - 1, c = back == 0 ? 1 : n - 2, f = back == 0 ? 2 : n - 3;
                float cx = (float)l.xy[2 * c], cz = (float)l.xy[2 * c + 1], ex = (float)l.xy[2 * e], ez = (float)l.xy[2 * e + 1];
                float fx = (float)l.xy[2 * f], fz = (float)l.xy[2 * f + 1];
                float along = Dist(fx, fz, cx, cz), side = Dist(cx, cz, ex, ez);
                if (along < 3f || side < 2f || side > 12f) continue;
                float ux = (cx - fx) / along, uz = (cz - fz) / along, vx = (ex - cx) / side, vz = (ez - cz) / side;
                if (Math.Abs(ux * vx + uz * vz) > 0.9f) continue;
                bool near = false;
                foreach (float[] t in tags)
                    if (Dist(t[0], t[1], cx, cz) < BayNearBridge || Dist(t[t.Length - 2], t[t.Length - 1], cx, cz) < BayNearBridge) { near = true; break; }
                if (near) corners.Add((l, cx, cz, ux, uz, ex, ez, ux * vz - uz * vx));
            }
        }
        for (int i = 0; i < corners.Count; i++)
            for (int j = i + 1; j < corners.Count; j++)
            {
                var a = corners[i]; var b = corners[j];
                if (a.line == b.line || a.turn * b.turn >= 0f) continue;       // both out to the same side of the street
                float gap = Dist(a.x, a.z, b.x, b.z);
                if (gap < 1.5f || gap > BayGap) continue;
                float gx = (b.x - a.x) / gap, gz = (b.z - a.z) / gap;
                // The second wall goes on where the first one stopped
                if (a.ux * gx + a.uz * gz < 0.95f || b.ux * gx + b.uz * gz > -0.95f) continue;
                // The far end is closed: a house between the two walls' ends
                float far = Dist(a.ex, a.ez, b.ex, b.ez);
                if (far > BayGap + 2f) continue;
                bool house = false;
                float ox = -gz * Math.Sign(a.turn), oz = gx * Math.Sign(a.turn);
                for (float o = -2.5f; o <= 1.5f && !house; o += 0.5f)
                    house = (layer.At((a.ex + b.ex) / 2f + ox * o, (a.ez + b.ez) / 2f + oz * o) & WorldCell.BaseMask) == WorldCell.Building;
                if (!house) continue;
                var ring = new[] { a.x, a.z, b.x, b.z, b.ex, b.ez, a.ex, a.ez };
                // Stairs in there lead down to the land: no ledge
                bool steps = false;
                foreach (float[] s in stairs)
                    for (int q = 0; q + 3 < s.Length && !steps; q += 2)
                        for (int k = 0; k <= 4 && !steps; k++)
                            steps = InsideRing(ring, s[q] + (s[q + 2] - s[q]) * k / 4f, s[q + 1] + (s[q + 3] - s[q + 1]) * k / 4f);
                if (!steps) bays.Add(ring);
            }
    }
}
