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
// A short tunnel is drawn with two point symbols instead, one at each mouth (ISOM 512 "minimum", 2026-12-12): the same
// underpass from one to the other, under the railway or road between them (PointPairs).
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
        PointPairs(layer, found);
        return found;
    }

    // ---- Tunnels drawn as two point symbols (2026-12-12, Anders on Bondberget: "jag vill också man kunna springa under
    // tunnlar på skogen"; the 3D world had nothing there) ----

    const float PointPairMax = 40f;         // as in 2D (Tunnels.PointTunnels)
    const float PointMouth = 10f;           // how long a bracket such a symbol stands for

    // The tunnel point symbols of a package's points.json: e0, n0, e1, n1 ...
    public static float[] ReadPoints(byte[] json)
    {
        var xy = new List<float>();
        if (json == null || json.Length == 0) return xy.ToArray();
        string s = System.Text.Encoding.UTF8.GetString(json);
        int at = 0;
        while ((at = s.IndexOf("\"Layer\"", at, StringComparison.Ordinal)) >= 0)
        {
            int next = s.IndexOf("\"Layer\"", at + 7, StringComparison.Ordinal);
            if (next < 0) next = s.Length;
            int q0 = s.IndexOf('"', s.IndexOf(':', at) + 1), q1 = q0 < 0 ? -1 : s.IndexOf('"', q0 + 1);
            int open = s.IndexOf("\"coordinates\"", at, StringComparison.Ordinal);
            if (open >= 0) open = s.IndexOf('[', open);
            int close = open < 0 ? -1 : s.IndexOf(']', open);
            at = next;
            if (q1 < 0 || open < 0 || close < 0 || close > next || !PointTunnel(s.Substring(q0 + 1, q1 - q0 - 1))) continue;
            string[] c = s.Substring(open + 1, close - open - 1).Split(',');
            if (c.Length < 2) continue;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (float.TryParse(c[0].Trim(), System.Globalization.NumberStyles.Float, inv, out float e)
                && float.TryParse(c[1].Trim(), System.Globalization.NumberStyles.Float, inv, out float n)) { xy.Add(e); xy.Add(n); }
        }
        return xy.ToArray();
    }

    // "512001 Tunnel (minimimått)", "519001 Tunnel, större"
    public static bool PointTunnel(string symbol)
    {
        string n = symbol.ToLowerInvariant();
        return (n.StartsWith("512") || n.StartsWith("518") || n.StartsWith("519")) && (n.Contains("tunnel") || n.Contains("underpass"));
    }

    static void PointPairs(WorldLayer layer, List<Underpass> found)
    {
        float[] raw = layer.tunnelPoints;
        if (raw == null) return;
        // (a symbol drawn twice on the same place is one)
        var p = new List<float>();
        for (int i = 0; i + 1 < raw.Length; i += 2)
        {
            bool twice = false;
            for (int j = 0; j < p.Count && !twice; j += 2) twice = Math.Abs(p[j] - raw[i]) < 2f && Math.Abs(p[j + 1] - raw[i + 1]) < 2f;
            if (!twice) { p.Add(raw[i]); p.Add(raw[i + 1]); }
        }
        var pairs = new List<(float d, int i, int j)>();
        for (int i = 0; i < p.Count; i += 2)
            for (int j = i + 2; j < p.Count; j += 2)
            {
                float dx = p[j] - p[i], dz = p[j + 1] - p[i + 1], d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d < PointPairMax) pairs.Add((d, i, j));
            }
        pairs.Sort((a, b) => a.d != b.d ? a.d.CompareTo(b.d) : a.i != b.i ? a.i.CompareTo(b.i) : a.j.CompareTo(b.j));
        var used = new HashSet<int>();
        foreach (var (_, i, j) in pairs)
        {
            if (used.Contains(i) || used.Contains(j)) continue;
            WorldLine over = OverPair(layer, p[i], p[i + 1], p[j], p[j + 1], out float vx, out float vz);
            if (over == null) continue;
            used.Add(i);
            used.Add(j);
            Underpass u = Build(layer, Mouth(p[i], p[i + 1], vx, vz), Mouth(p[j], p[j + 1], vx, vz), over);
            if (u != null && !found.Exists(f => Math.Abs(f.overE - u.overE) < 8f && Math.Abs(f.overN - u.overN) < 8f)) found.Add(u);
        }
    }

    static Bracket Mouth(float x, float z, float vx, float vz)
    {
        const float h = PointMouth / 2f;
        return new Bracket { ax = x - vx * h, az = z - vz * h, bx = x + vx * h, bz = z + vz * h, mx = x, mz = z, ux = vx, uz = vz, len = PointMouth };
    }

    // The railway or road that runs between two tunnel symbols, across the way from one to the other (a railway first,
    // then the widest), and which way it runs there
    static WorldLine OverPair(WorldLayer layer, float ax, float az, float bx, float bz, out float vx, out float vz)
    {
        vx = vz = 0f;
        WorldLine pick = null;
        float best = 0f, dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
        if (len < 1f) return null;
        foreach (WorldLine l in layer.lines)
        {
            float w = WayWidth(l.kind);
            if (l.kind == WorldLineKind.Railway) w = 100f;
            if (w <= best || l.xy == null) continue;
            if (l.maxE < Math.Min(ax, bx) || l.minE > Math.Max(ax, bx) || l.maxN < Math.Min(az, bz) || l.minN > Math.Max(az, bz)) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2)
            {
                if (!Cross(ax, az, bx, bz, l.xy[q], l.xy[q + 1], l.xy[q + 2], l.xy[q + 3], out _, out _)) continue;
                float sx = l.xy[q + 2] - l.xy[q], sz = l.xy[q + 3] - l.xy[q + 1], sl = (float)Math.Sqrt(sx * sx + sz * sz);
                if (sl < 0.05f || Math.Abs(sx * dx + sz * dz) / (sl * len) > 0.75f) continue;
                best = w;
                pick = l;
                vx = sx / sl;
                vz = sz / sl;
                break;
            }
        }
        if (pick != null) return pick;
        // A road drawn as a paved area with its edges (Delsjön): paving most of the way between the symbols
        int paved = 0;
        for (int k = 0; k < 10; k++)
        {
            float t = (k + 0.5f) / 10f;
            if ((layer.At(ax + dx * t, az + dz * t) & WorldCell.BaseMask) == WorldCell.Paved) paved++;
        }
        if (paved < 4) return null;
        vx = -dz / len;
        vz = dx / len;
        float cx = (ax + bx) / 2f, cz = (az + bz) / 2f;
        return new WorldLine { kind = WorldLineKind.WideRoad, xy = new[] { cx - vx * 8f, cz - vz * 8f, cx + vx * 8f, cz + vz * 8f } };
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
        // Water just outside a mouth (a river): the way above is a bridge over it, the two lines its sides (2026-12-12,
        // Fossum 7841,8354: the ground was dug down into the river)
        for (float t = 1f; t <= 8f; t += 1f)
            if ((layer.At(ax - tx * t, az - tz * t) & WorldCell.BaseMask) == WorldCell.Water
                || (layer.At(bx + tx * t, bz + tz * t) & WorldCell.BaseMask) == WorldCell.Water) return null;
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
            rampA = Open(layer, Ramp(ax, az, -tx, -tz, wayA), wayA != null), rampB = Open(layer, Ramp(bx, bz, tx, tz, wayB), wayB != null)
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

    // The ramp as far as there is room for it: to a house or water, and to a garden where no way leads through it
    // (2026-12-12; steeper then, TvWorldBuilder.RampLength), but never shorter than RampLeast
    const float RampLeast = 8f;

    static float[] Open(WorldLayer layer, float[] ramp, bool way)
    {
        var pts = new List<float> { ramp[0], ramp[1] };
        float done = 0f;
        for (int q = 0; q + 3 < ramp.Length; q += 2)
        {
            float dx = ramp[q + 2] - ramp[q], dz = ramp[q + 3] - ramp[q + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
            for (float s = 0f; s < l; s += 0.5f)
            {
                if (done + s < RampLeast) continue;
                int c = layer.At(ramp[q] + dx * (s + 1f) / l, ramp[q + 1] + dz * (s + 1f) / l) & WorldCell.BaseMask;
                if (c != WorldCell.Building && c != WorldCell.Water && (way || c != WorldCell.Plot)) continue;
                if (s > 0.1f) { pts.Add(ramp[q] + dx * s / l); pts.Add(ramp[q + 1] + dz * s / l); }
                return pts.ToArray();
            }
            pts.Add(ramp[q + 2]);
            pts.Add(ramp[q + 3]);
            done += l;
        }
        return pts.ToArray();
    }

    // The way a runner has through it: from mouth to mouth, and on out of an out-of-bounds strip that reaches a little
    // past a mouth (the olive green along a railway)
    public static float[] Through(WorldLayer layer, Underpass u)
    {
        float dx = u.bx - u.ax, dz = u.bz - u.az, l = (float)Math.Sqrt(dx * dx + dz * dz);
        if (l < 0.1f) return new[] { u.ax, u.az, u.bx, u.bz };
        dx /= l; dz /= l;
        float a = Past(layer, u.ax, u.az, -dx, -dz), b = Past(layer, u.bx, u.bz, dx, dz);
        return new[] { u.ax - dx * a, u.az - dz * a, u.bx + dx * b, u.bz + dz * b };
    }

    static float Past(WorldLayer layer, float x, float z, float dx, float dz)
    {
        const float most = 5f;
        for (float t = most; t > 0f; t -= 0.5f)
            if ((layer.At(x + dx * t, z + dz * t) & WorldCell.BaseMask) == WorldCell.Plot)
                return t >= most ? 0f : t + 0.5f;       // (wider than that: a garden, not the railway's strip)
        return 0f;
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
