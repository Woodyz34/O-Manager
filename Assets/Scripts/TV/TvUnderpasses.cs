using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using MapImport;

// Tunnels under railways and roads on a forest map (2026-11-28, Anders: "det ska vara en tunnel under järnvägen som
// man kan springa igenom"). A forest map (ISOM 512 "Bridge/tunnel") draws the two short brackets along the railway or
// road that goes over, one on each side of it, with their ends bent out; the road or path under it runs from one
// bracket to the other. In 3D there was nothing: the road crossed the railway on the level.
// Now each such pair is an underpass: the railway or road above stays flat at its own height on a concrete deck, and
// the way under it is dug down so a runner fits under the deck (TvWorldBuilder.TunnelRoof), easing back up to the land
// along the way on each side, between concrete walls (TvWorldBuilderTown: a "sunk" tunnel). A pair over a stream or
// water is a bridge over that, not an underpass, and is left as it was.
// Worked out once per map (cached by its world layer) from the map alone, so every piece of the world agrees.
public static class TvUnderpasses
{
    public class Underpass
    {
        public float ax, az, bx, bz;        // the middle of each mouth (the game's map coordinates)
        public float half;                  // half the width of the way through
        public float overE, overN;          // where the way above crosses the middle of the tunnel
        public bool overRail;               // a railway above (else a road or path)
        public float[] rampA, rampB;        // the way under, out from each mouth (e0, n0, e1, n1 ...), up to RampReach
    }

    public const float RampReach = 40f;

    static readonly ConditionalWeakTable<WorldLayer, List<Underpass>> cache = new ConditionalWeakTable<WorldLayer, List<Underpass>>();

    public static List<Underpass> Forest(WorldLayer layer)
    {
        if (layer == null) return new List<Underpass>();
        lock (cache)
        {
            if (cache.TryGetValue(layer, out List<Underpass> had)) return had;
        }
        List<Underpass> made;
        try { made = Make(layer); }
        catch (Exception) { made = new List<Underpass>(); }
        lock (cache)
        {
            if (cache.TryGetValue(layer, out List<Underpass> had)) return had;
            cache.Add(layer, made);
        }
        return made;
    }

    static float WayWidth(WorldLineKind k)
    {
        switch (k)
        {
            case WorldLineKind.WideRoad: return 5f;
            case WorldLineKind.Road: return 4f;
            case WorldLineKind.Track: return 3f;
            case WorldLineKind.Footpath: return 1.4f;
            case WorldLineKind.SmallPath: return 1.1f;
            case WorldLineKind.FaintPath: return 0.9f;
            case WorldLineKind.Ride: return 1.4f;
            case WorldLineKind.Railway: return 4f;
            default: return 0f;
        }
    }

    static bool Wet(WorldLineKind k) => k == WorldLineKind.Stream || k == WorldLineKind.SmallStream || k == WorldLineKind.Ditch;

    struct Bracket
    {
        public float ax, az, bx, bz, mx, mz, ux, uz, len;
    }

    static List<Underpass> Make(WorldLayer layer)
    {
        var found = new List<Underpass>();
        var brackets = new List<Bracket>();
        foreach (WorldLine l in layer.lines)
        {
            if (l.kind != WorldLineKind.Bridge || l.xy == null || l.xy.Length < 4) continue;
            float ax = l.xy[0], az = l.xy[1], bx = l.xy[l.xy.Length - 2], bz = l.xy[l.xy.Length - 1];
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 2f || len > 60f) continue;
            brackets.Add(new Bracket { ax = ax, az = az, bx = bx, bz = bz, mx = (ax + bx) / 2f, mz = (az + bz) / 2f, ux = (bx - ax) / len, uz = (bz - az) / len, len = len });
        }
        // Two brackets the same way, straight across from each other, 2-30 m apart, with a railway or road running
        // between them the same way (the one above)
        var used = new bool[brackets.Count];
        for (int i = 0; i < brackets.Count; i++)
        {
            if (used[i]) continue;
            Bracket A = brackets[i];
            int best = -1;
            float bestScore = float.MaxValue;
            WorldLine bestOver = null;
            for (int j = 0; j < brackets.Count; j++)
            {
                if (j == i || used[j]) continue;
                Bracket B = brackets[j];
                if (Math.Abs(A.ux * B.ux + A.uz * B.uz) < 0.8f) continue;
                float dx = B.mx - A.mx, dz = B.mz - A.mz;
                float across = Math.Abs(-dx * A.uz + dz * A.ux), along = Math.Abs(dx * A.ux + dz * A.uz);
                // (a way passing under at a slant has its brackets further along from each other: Illern, 11 m along, 16 m across)
                if (across < 2f || across > 30f || along > Math.Max(0.6f * Math.Max(A.len, B.len), 0.75f * across)) continue;
                float score = across + along * 2f;
                if (score >= bestScore) continue;
                WorldLine over = OverWay(layer, A, B);
                if (over == null) continue;
                bestScore = score;
                best = j;
                bestOver = over;
            }
            if (best < 0) continue;
            used[i] = used[best] = true;
            Underpass u = Build(layer, A, brackets[best], bestOver);
            // (a map with the same brackets drawn twice)
            if (u != null && !found.Exists(f => Math.Abs(f.overE - u.overE) < 3f && Math.Abs(f.overN - u.overN) < 3f)) found.Add(u);
        }
        return found;
    }

    // The railway or road that runs between the two brackets, the same way as them (within about 35 degrees); a
    // railway before a road beside it
    static WorldLine OverWay(WorldLayer layer, Bracket A, Bracket B)
    {
        float cx = (A.mx + B.mx) / 2f, cz = (A.mz + B.mz) / 2f;
        float gx = B.mx - A.mx, gz = B.mz - A.mz;
        float nx = -A.uz, nz = A.ux;
        float gap = Math.Abs(gx * nx + gz * nz);
        float reach = gap / 2f + 1f;
        float bestD = float.MaxValue;
        WorldLine pick = null;
        foreach (WorldLine l in layer.lines)
        {
            if (WayWidth(l.kind) <= 0f || l.xy == null) continue;
            if (l.maxE < cx - 20f || l.minE > cx + 20f || l.maxN < cz - 20f || l.minN > cz + 20f) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2)
            {
                float sx = l.xy[q + 2] - l.xy[q], sz = l.xy[q + 3] - l.xy[q + 1], sl = (float)Math.Sqrt(sx * sx + sz * sz);
                if (sl < 0.3f || Math.Abs((sx * A.ux + sz * A.uz) / sl) < 0.82f) continue;
                float t = Math.Max(0f, Math.Min(1f, ((cx - l.xy[q]) * sx + (cz - l.xy[q + 1]) * sz) / (sl * sl)));
                float px = l.xy[q] + sx * t - cx, pz = l.xy[q + 1] + sz * t - cz;
                // Between the brackets (across), and beside their middles (along)
                float off = Math.Abs(px * nx + pz * nz), al = Math.Abs(px * A.ux + pz * A.uz);
                if (off > reach || al > Math.Max(A.len, B.len) / 2f + 2f) continue;
                float d = off - (l.kind == WorldLineKind.Railway ? 3f : 0f);
                if (d < bestD) { bestD = d; pick = l; }
            }
        }
        return pick;
    }

    static Underpass Build(WorldLayer layer, Bracket A, Bracket B, WorldLine over)
    {
        // The way through runs from bracket A to bracket B
        float nx = B.mx - A.mx, nz = B.mz - A.mz;
        float vx = A.ux, vz = A.uz;
        float across = -nx * vz + nz * vx;
        float ux = -vz * Math.Sign(across), uz = vx * Math.Sign(across);
        float cx = (A.mx + B.mx) / 2f, cz = (A.mz + B.mz) / 2f;
        float gap = Math.Abs(across);

        // Over water (a stream, a ditch or a lake between the brackets): a bridge over it, not an underpass
        for (float t = -0.5f; t <= 0.5f; t += 0.1f)
        {
            byte c = layer.At(cx + ux * gap * t, cz + uz * gap * t);
            if ((c & WorldCell.BaseMask) == WorldCell.Water) return null;
        }
        foreach (WorldLine l in layer.lines)
        {
            if (!Wet(l.kind) || l.xy == null) continue;
            if (l.maxE < cx - 30f || l.minE > cx + 30f || l.maxN < cz - 30f || l.minN > cz + 30f) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2)
                if (Cross(A.mx, A.mz, B.mx, B.mz, l.xy[q], l.xy[q + 1], l.xy[q + 2], l.xy[q + 3], out _, out _)) return null;
        }

        // The way under it: a path or road coming to each bracket from outside, running across it
        float reachA = Math.Max(4f, A.len / 2f + 2f), reachB = Math.Max(4f, B.len / 2f + 2f);
        List<float> wayA = WayOut(layer, A, over, -ux, -uz, reachA, out float widthA);
        List<float> wayB = WayOut(layer, B, over, ux, uz, reachB, out float widthB);
        // The middle of each mouth: where the way meets its bracket's line (or straight across from the other one)
        float maxHalfA = A.len / 2f, maxHalfB = B.len / 2f;
        float ma = 0f, mb = 0f;     // along each bracket from its middle
        if (wayA != null) ma = Clamp(((wayA[0] - A.mx) * vx + (wayA[1] - A.mz) * vz), -maxHalfA + 1.5f, maxHalfA - 1.5f);
        if (wayB != null) mb = Clamp(((wayB[0] - B.mx) * vx + (wayB[1] - B.mz) * vz), -maxHalfB + 1.5f, maxHalfB - 1.5f);
        if (wayA == null && wayB != null) ma = mb + ((B.mx - A.mx) * vx + (B.mz - A.mz) * vz);
        if (wayB == null && wayA != null) mb = ma - ((B.mx - A.mx) * vx + (B.mz - A.mz) * vz);
        ma = Clamp(ma, -maxHalfA, maxHalfA);
        mb = Clamp(mb, -maxHalfB, maxHalfB);
        float ax = A.mx + vx * ma, az = A.mz + vz * ma, bx = B.mx + vx * mb, bz = B.mz + vz * mb;
        float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
        if (len < 1.5f) return null;
        float tx = (bx - ax) / len, tz = (bz - az) / len;
        // As wide as the way under it and a margin each side, never wider than the brackets are long
        float width = Math.Max(widthA, widthB);
        float half = width > 0f ? Math.Max(2f, width / 2f + 1.3f) : 2.5f;
        half = Math.Max(1.6f, Math.Min(half, Math.Min(6f, Math.Min(A.len, B.len) / 2f - 0.5f)));

        // Where the way above crosses the tunnel's middle line
        float oe = (ax + bx) / 2f, on = (az + bz) / 2f;
        float[] o = over.xy;
        for (int q = 0; q + 3 < o.Length; q += 2)
            if (Cross(ax, az, bx, bz, o[q], o[q + 1], o[q + 2], o[q + 3], out float px, out float pz)) { oe = px; on = pz; break; }

        var u = new Underpass
        {
            ax = ax, az = az, bx = bx, bz = bz, half = half, overE = oe, overN = on, overRail = over.kind == WorldLineKind.Railway,
            rampA = Ramp(ax, az, -tx, -tz, wayA), rampB = Ramp(bx, bz, tx, tz, wayB)
        };
        return u;
    }

    static float Clamp(float v, float lo, float hi) => lo > hi ? (lo + hi) / 2f : v < lo ? lo : v > hi ? hi : v;

    // From the mouth out along the way (or straight on when there is none), RampReach long
    static float[] Ramp(float mx, float mz, float dx, float dz, List<float> way)
    {
        var pts = new List<float> { mx, mz };
        float done = 0f;
        float lx = mx, lz = mz;
        if (way != null)
        {
            for (int i = 0; i + 1 < way.Count && done < RampReach; i += 2)
            {
                float sx = way[i] - lx, sz = way[i + 1] - lz, sl = (float)Math.Sqrt(sx * sx + sz * sz);
                if (sl < 0.4f) continue;
                // Never back in towards the tunnel
                if ((way[i] - mx) * dx + (way[i + 1] - mz) * dz < 0.5f) continue;
                if (done + sl > RampReach)
                {
                    float f = (RampReach - done) / sl;
                    pts.Add(lx + sx * f); pts.Add(lz + sz * f);
                    done = RampReach;
                    break;
                }
                pts.Add(way[i]); pts.Add(way[i + 1]);
                done += sl;
                lx = way[i]; lz = way[i + 1];
            }
        }
        if (done < RampReach - 0.5f)
        {
            // Straight on from the last point, the way the last stretch went (or straight out of the mouth)
            float ex = dx, ez = dz;
            if (pts.Count >= 4)
            {
                float sx = pts[pts.Count - 2] - pts[pts.Count - 4], sz = pts[pts.Count - 1] - pts[pts.Count - 3], sl = (float)Math.Sqrt(sx * sx + sz * sz);
                if (sl > 0.1f) { ex = sx / sl; ez = sz / sl; }
            }
            pts.Add(lx + ex * (RampReach - done)); pts.Add(lz + ez * (RampReach - done));
        }
        return pts.ToArray();
    }

    // The path or road that comes to the bracket from outside (out: away from the tunnel), running across the bracket:
    // its points from the one nearest the bracket outwards, and its width
    static List<float> WayOut(WorldLayer layer, Bracket b, WorldLine over, float outX, float outZ, float reach, out float width)
    {
        width = 0f;
        WorldLine pick = null;
        int pickSeg = -1;
        float pickT = 0f, bestD = reach;
        foreach (WorldLine l in layer.lines)
        {
            float w = WayWidth(l.kind);
            if (w <= 0f || l == over || l.xy == null) continue;
            if (l.maxE < b.mx - reach - 2f || l.minE > b.mx + reach + 2f || l.maxN < b.mz - reach - 2f || l.minN > b.mz + reach + 2f) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2)
            {
                float sx = l.xy[q + 2] - l.xy[q], sz = l.xy[q + 3] - l.xy[q + 1], sl = (float)Math.Sqrt(sx * sx + sz * sz);
                if (sl < 0.2f) continue;
                // Across the bracket, not along it (a path beside the railway is not the way under it)
                if (Math.Abs((sx * b.ux + sz * b.uz) / sl) > 0.7f) continue;
                float t = Math.Max(0f, Math.Min(1f, ((b.mx - l.xy[q]) * sx + (b.mz - l.xy[q + 1]) * sz) / (sl * sl)));
                float px = l.xy[q] + sx * t, pz = l.xy[q + 1] + sz * t;
                // Measured to the bracket's line, not its middle (the way may meet it off the middle)
                float along = (px - b.mx) * b.ux + (pz - b.mz) * b.uz;
                if (Math.Abs(along) > b.len / 2f + 1f) continue;
                float off = (px - b.mx) * outX + (pz - b.mz) * outZ;
                if (off < -3f) continue;   // on the far side of the bracket: inside the tunnel
                float d = Math.Abs(off);
                if (d < bestD) { bestD = d; pick = l; pickSeg = q; pickT = t; width = w; }
            }
        }
        if (pick == null) return null;
        // Out along the way, the direction that leads away from the tunnel
        float[] xy = pick.xy;
        float qx = xy[pickSeg] + (xy[pickSeg + 2] - xy[pickSeg]) * pickT, qz = xy[pickSeg + 1] + (xy[pickSeg + 3] - xy[pickSeg + 1]) * pickT;
        var pts = new List<float> { qx, qz };
        bool forward = (xy[pickSeg + 2] - xy[pickSeg]) * outX + (xy[pickSeg + 3] - xy[pickSeg + 1]) * outZ > 0f;
        if (forward)
            for (int q = pickSeg + 2; q + 1 < xy.Length; q += 2) { pts.Add(xy[q]); pts.Add(xy[q + 1]); }
        else
            for (int q = pickSeg; q >= 0; q -= 2) { pts.Add(xy[q]); pts.Add(xy[q + 1]); }
        return pts;
    }

    static bool Cross(float ax, float ay, float bx, float by, float cx, float cy, float dx, float dy, out float px, out float py)
    {
        px = py = 0f;
        float rx = bx - ax, ry = by - ay, sx = dx - cx, sy = dy - cy;
        float den = rx * sy - ry * sx;
        if (Math.Abs(den) < 1e-6f) return false;
        float t = ((cx - ax) * sy - (cy - ay) * sx) / den, u = ((cx - ax) * ry - (cy - ay) * rx) / den;
        if (t < 0f || t > 1f || u < 0f || u > 1f) return false;
        px = ax + rx * t;
        py = ay + ry * t;
        return true;
    }
}
