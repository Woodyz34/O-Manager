using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

// Bridge decks over open space (2026-12-11, Anders on ML test at 2868,1509, Ponte di Carignano: "broarna ska ju liksom
// inte vara så här djupt ner och sen djupt upp, utan de ska ju försöka vara så platta som möjligt ... det kan vara
// jättehögt i tak"). The ways under a bridge are the tunnels its multi-level tags made (TvTown.TunnelTagged). Each
// tunnel's roof used to be fitted to the land along its own middle, so the street over the bridge dipped into the valley
// over one tunnel and climbed over the next. Instead the tagged tunnels lying side by side under one street are one
// bridge: its deck a straight line along the street from the land at one end to the land at the other, and each
// tunnel's roof is the deck over it. The floor under it is the land
// at each mouth, however far below: a tall open space on pillars, the street up on top. A mouth whose land outside is
// about as high as the deck (the hillside the bridge runs along) is closed: the land stands there as a bank, and the
// floor keeps its headroom under the deck. The deck between its tunnels is filled at its own height (no road raised
// down into the valley beside it). From the map alone (the town's tunnels and the map's heights), so every piece
// builds the same deck.
public partial class TvWorldBuilder
{
    // A tunnel under a bridge deck: its mouths (map metres), its roof and floor at each mouth (map heights)
    class ViaductTunnel
    {
        public double ae, an, be, bn;
        public float roofA, roofB, floorA, floorB;
        public float tilt;              // the roof's rise for each metre across, to the left of a to b
        public bool bridge;
        public bool closedA, closedB;   // the land outside the mouth about as high as the deck: no way out there
        // Under a whole straight bridge: the band along the street this opening fills, out to halfway to the next one, so
        // the deck is all openings' roofs with no strip of ground between them (NaN: its own width)
        public float bandLo = float.NaN, bandHi = float.NaN, bandOwn;
    }

    // One bridge deck: the street's direction (sx, sz) through ox, oz (map metres), across it the tunnels' direction
    // (dx, dz); from s0 to s1 along the street, its height a straight line from yA to yB (map heights); and its edges
    // across: at each knot along the street, the lowest and highest point across of its tunnels' mouths
    class ViaductDeck
    {
        public double ox, oz;
        public float sx, sz, dx, dz, s0, s1, yA, yB;
        public bool street;             // over open space: every roof is the street over it
        public bool fitted;             // a lone tunnel's: its roof fitted to the street, which stays the town's heights
        public List<float[]> knots = new List<float[]>();     // s, lo, hi; in order along the street
        public float lo, hi;                                    // its edges across at its widest
        // Past its two ends, where it eases into the land along the street: the street's edges on the map, each metre
        // out from the end (NaN: no line of the map there); [end, side][metre]
        public readonly float[,][] past = new float[2, 2][];
        public const int Past = 30;
        public bool bridge;     // over open space (its floors the land at the mouths); else an underpass, the road ramped up
        public List<ViaductTunnel> tunnels = new List<ViaductTunnel>();
        public float S(double x, double z) => (float)((x - ox) * sx + (z - oz) * sz);
        public float Across(double x, double z) => (float)((x - ox) * dx + (z - oz) * dz);
        public float Height(float s) => yA + (yB - yA) * Math.Max(0f, Math.Min(1f, (s - s0) / Math.Max(0.5f, s1 - s0)));
        // Its edges across at s (false: past its ends)
        public bool Edges(float s, out float lo, out float hi)
        {
            lo = hi = 0f;
            if (knots.Count == 0 || s < knots[0][0] || s > knots[knots.Count - 1][0]) return false;
            for (int i = 0; i + 1 < knots.Count; i++)
            {
                float[] a = knots[i], b = knots[i + 1];
                if (s > b[0]) continue;
                float f = b[0] - a[0] > 1e-3f ? (s - a[0]) / (b[0] - a[0]) : 0f;
                lo = a[1] + (b[1] - a[1]) * f;
                hi = a[2] + (b[2] - a[2]) * f;
                return true;
            }
            lo = knots[knots.Count - 1][1]; hi = knots[knots.Count - 1][2];
            return true;
        }
    }

    static readonly ConditionalWeakTable<TvTown, List<ViaductDeck>> viaductCache = new ConditionalWeakTable<TvTown, List<ViaductDeck>>();

    // A mouth is closed when the land outside it lies less than this under the deck
    const float ViaductClosed = 1.5f;

    // This piece's own copy: asked for at every corner of the ground (2026-12-23: the lock was a tenth of the building time)
    List<ViaductDeck> viaducts;
    bool viaductsKnown;

    List<ViaductDeck> Viaducts()
    {
        if (viaductsKnown) return viaducts;
        viaducts = SharedViaducts();
        viaductsKnown = true;
        return viaducts;
    }

    List<ViaductDeck> SharedViaducts()
    {
        TvTown town = input.town;
        if (town == null || input.heights == null) return null;
        lock (viaductCache)
        {
            if (viaductCache.TryGetValue(town, out List<ViaductDeck> v)) return v;
            v = MakeViaducts(town, input.heights, input.layer);
            viaductCache.Add(town, v);
            return v;
        }
    }

    static double Det3(double[,] m) => m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
                                       + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

    static List<ViaductDeck> MakeViaducts(TvTown town, TvHeights heights, MapImport.WorldLayer layer)
    {
        var result = new List<ViaductDeck>();
        int n = town.tunnels.Count;
        var ok = new bool[n];
        var tagged = new bool[n];
        double[] ax = new double[n], az = new double[n], bx = new double[n], bz = new double[n];
        float[] ux = new float[n], uz = new float[n], len = new float[n], half = new float[n];
        // (a bent tunnel: the chord between its mouths stands for it, but its ways in and out, its floor and the street over
        // it are looked up along the line itself)
        var line = new float[n][];
        float[] ia = new float[n], ja = new float[n], ib = new float[n], jb = new float[n], run = new float[n];
        for (int i = 0; i < n; i++)
        {
            float[] c = town.tunnels[i];
            int flags = i < town.tunnelFlags.Count ? town.tunnelFlags[i] : 0;
            if ((flags & (TvTown.TunnelSunk | TvTown.TunnelHallGap)) != 0) continue;
            ax[i] = c[0]; az[i] = c[1]; bx[i] = c[c.Length - 2]; bz[i] = c[c.Length - 1];
            len[i] = (float)Math.Sqrt((bx[i] - ax[i]) * (bx[i] - ax[i]) + (bz[i] - az[i]) * (bz[i] - az[i]));
            if (len[i] < 2f || len[i] > 60f) continue;
            ux[i] = (float)((bx[i] - ax[i]) / len[i]); uz[i] = (float)((bz[i] - az[i]) / len[i]);
            line[i] = c;
            run[i] = c.Length > 4 ? TvTown.Length(c) : len[i];
            if (c.Length > 4) TvTown.EndWays(c, out ia[i], out ja[i], out ib[i], out jb[i]);
            else { ia[i] = ib[i] = ux[i]; ja[i] = jb[i] = uz[i]; }
            half[i] = TunnelWidth(i < town.tunnelWidths.Count ? town.tunnelWidths[i] : 0f) / 2f;
            ok[i] = true;
            tagged[i] = (flags & TvTown.TunnelTagged) != 0;
        }
        // Side by side: about parallel, their bands at most a few metres apart
        bool Near(int i, int j, float gap)
        {
            if (Math.Abs(ux[i] * ux[j] + uz[i] * uz[j]) < 0.6f) return false;
            double d = Math.Min(Math.Min(SegDist(ax[i], az[i], bx[i], bz[i], ax[j], az[j]), SegDist(ax[i], az[i], bx[i], bz[i], bx[j], bz[j])),
                                Math.Min(SegDist(ax[j], az[j], bx[j], bz[j], ax[i], az[i]), SegDist(ax[j], az[j], bx[j], bz[j], bx[i], bz[i])));
            return d <= half[i] + half[j] + gap;
        }
        var group = new int[n];
        for (int i = 0; i < n; i++) group[i] = -1;
        int groups = 0;
        for (int i = 0; i < n; i++)
        {
            if (!ok[i] || !tagged[i] || group[i] >= 0) continue;
            var stack = new Stack<int>();
            stack.Push(i);
            group[i] = groups;
            while (stack.Count > 0)
            {
                int a = stack.Pop();
                for (int j = 0; j < n; j++)
                    if (ok[j] && tagged[j] && group[j] < 0 && Near(a, j, 6f)) { group[j] = groups; stack.Push(j); }
            }
            groups++;
        }
        // An untagged tunnel tight beside one of a bridge's goes under the same deck
        for (int j = 0; j < n; j++)
        {
            if (!ok[j] || tagged[j]) continue;
            for (int i = 0; i < n; i++)
                if (group[i] >= 0 && tagged[i] && Near(i, j, 2f)) { group[j] = group[i]; break; }
        }
        for (int g = 0; g < groups; g++)
        {
            var m = new List<int>();
            for (int i = 0; i < n; i++) if (group[i] == g) m.Add(i);
            // The street runs across the tunnels: its direction from theirs (each turned the same way, weighted)
            float dx = 0f, dz = 0f;
            foreach (int i in m)
            {
                float s = ux[i] * ux[m[0]] + uz[i] * uz[m[0]] < 0f ? -1f : 1f, wgt = len[i] * half[i];
                dx += ux[i] * s * wgt; dz += uz[i] * s * wgt;
            }
            float dl = (float)Math.Sqrt(dx * dx + dz * dz);
            if (dl < 1e-3f) continue;
            float sx = -dz / dl, sz = dx / dl;
            double ox = (ax[m[0]] + bx[m[0]]) / 2.0, oz = (az[m[0]] + bz[m[0]]) / 2.0;
            float S(double x, double z) => (float)((x - ox) * sx + (z - oz) * sz);
            float s0 = float.MaxValue, s1 = float.MinValue, c0 = 0f, cw = 0f;
            foreach (int i in m)
            {
                foreach (double[] e in new[] { new[] { ax[i], az[i] }, new[] { bx[i], bz[i] } })
                    foreach (float o in new[] { -half[i], half[i] })
                    {
                        float s = S(e[0] - uz[i] * o, e[1] + ux[i] * o);
                        s0 = Math.Min(s0, s); s1 = Math.Max(s1, s);
                    }
                for (int q = 2; q + 3 < line[i].Length; q += 2)
                {
                    float s = S(line[i][q], line[i][q + 1]);
                    s0 = Math.Min(s0, s - half[i]); s1 = Math.Max(s1, s + half[i]);
                }
                // Where along the tunnels the street runs (their middles)
                float mid = (float)(((ax[i] + bx[i]) / 2.0 - ox) * (dx / dl) + ((az[i] + bz[i]) / 2.0 - oz) * (dz / dl));
                c0 += mid * len[i]; cw += len[i];
            }
            c0 /= Math.Max(1e-3f, cw);
            double cx = ox + dx / dl * c0, cz = oz + dz / dl * c0;
            // The tunnels at the two ends of the bridge; the street runs from the middle of one to the other's
            int first = m[0], last = m[0];
            foreach (int i in m)
            {
                if (S((ax[i] + bx[i]) / 2.0, (az[i] + bz[i]) / 2.0) < S((ax[first] + bx[first]) / 2.0, (az[first] + bz[first]) / 2.0)) first = i;
                if (S((ax[i] + bx[i]) / 2.0, (az[i] + bz[i]) / 2.0) > S((ax[last] + bx[last]) / 2.0, (az[last] + bz[last]) / 2.0)) last = i;
            }
            double fx = (ax[first] + bx[first]) / 2.0, fz = (az[first] + bz[first]) / 2.0, lx = (ax[last] + bx[last]) / 2.0, lz = (az[last] + bz[last]) / 2.0;
            float wx = (float)(lx - fx), wz = (float)(lz - fz), wl = (float)Math.Sqrt(wx * wx + wz * wz);
            if (wl > 1f) { wx /= wl; wz /= wl; } else { wx = sx; wz = sz; }
            // The street over each end tunnel of the bridge: the town's heights hold the street there as the map's contours
            // on the paving give it (RunTownLevels), whatever the land beside or under it does (2026-12-11, Anders: "då
            // struntar du i marken och bara kör höjdkurvan på vägarna")
            float End(double ex, double ez, float hw, float dir)
            {
                var ys = new List<float>();
                for (float d = -hw * 0.6f; d <= hw * 0.6f + 0.01f; d += 1f)
                    for (float o = -2f; o <= 2f; o += 1f)
                    {
                        float q = d;
                        ys.Add(heights.StreetAt(ex + wx * q + dx / dl * o, ez + wz * q + dz / dl * o));
                    }
                // (a footbridge a floor up, RunTownFloors: at its edges the heights' cells lie half down in the street; the
                // deck is where it is well over the land)
                if (m.Count == 1 && heights.land != null && town.taggedBridges.Count > 0)
                {
                    float land = heights.land.At(ex, ez);
                    List<float> up = ys.FindAll(v => v - land >= TunnelRoof);
                    if (up.Count >= 4) return Median(up);
                }
                return Median(ys);
            }
            float yA = End(fx, fz, half[first], -1f), yB = End(lx, lz, half[last], 1f);
            // At most 1 in 12 along the street, about the middle of its ends: a short deck on a hillside would
            // otherwise climb as steeply as the land, a step between its tunnels (the ends ease into the land)
            {
                float mid = (yA + yB) / 2f, span = Math.Max(0.5f, s1 - s0), slope = Math.Max(-1f / 12f, Math.Min(1f / 12f, (yB - yA) / span));
                yA = mid - slope * span / 2f;
                yB = mid + slope * span / 2f;
            }
            float Deck(double x, double z)
            {
                float s = S(x, z);
                return yA + (yB - yA) * Math.Max(0f, Math.Min(1f, (s - s0) / Math.Max(0.5f, s1 - s0)));
            }
            // The land just outside a mouth (its way out)
            float Out(int i, bool atA)
            {
                double ex = atA ? ax[i] : bx[i], ez = atA ? az[i] : bz[i];
                float dir = atA ? -1f : 1f, gx = atA ? ia[i] : ib[i], gz = atA ? ja[i] : jb[i];
                var ys = new List<float>();
                for (float d = 2f; d <= 4f; d += 1f)
                    for (float o = -0.5f; o <= 0.5f; o += 0.5f)
                        ys.Add(heights.At(ex + gx * dir * d - gz * half[i] * o, ez + gz * dir * d + gx * half[i] * o));
                return Median(ys);
            }
            // The street over a tunnel as a plane: height at its mouth a, rise along it and across it (to the left), or null
            double[] PlaneOver(int i)
            {
                double s1_ = 0, st_ = 0, sa_ = 0, stt_ = 0, sta_ = 0, saa_ = 0, sy_ = 0, sty_ = 0, say_ = 0;
                var smp = new List<float[]>();
                var exact = new List<float[]>();       // on a deck with a plane of its own (RunTownFloors.Decks): only that
                bool lone = m.Count == 1 && heights.land != null && town.taggedBridges.Count > 0;
                float lowLand = lone ? heights.land.At((ax[i] + bx[i]) / 2.0, (az[i] + bz[i]) / 2.0) : 0f;
                int ups = 0;
                for (float at = 0.5f; at < run[i] - 0.4f; at += 0.5f)
                    for (float off = -half[i]; off <= half[i] + 0.01f; off += 0.5f)
                    {
                        float t = at, a = off;
                        double pe = ax[i] + ux[i] * t - uz[i] * a, pn = az[i] + uz[i] * t + ux[i] * a;
                        if (line[i].Length > 4)
                        {
                            TvTown.PointAlong(line[i], at / run[i], out float lx, out float lz, out float vx, out float vz);
                            pe = lx - vz * off; pn = lz + vx * off;
                            t = (float)((pe - ax[i]) * ux[i] + (pn - az[i]) * uz[i]); a = (float)(-(pe - ax[i]) * uz[i] + (pn - az[i]) * ux[i]);
                        }
                        // (a footbridge a floor up, RunTownFloors: where it is well over the land, paved or under a roof)
                        bool upHere = lone && heights.At(pe, pn) - lowLand >= TunnelRoof;
                        if (upHere) ups++;
                        if (!upHere && layer != null && (layer.At(pe, pn) & MapImport.WorldCell.BaseMask) != MapImport.WorldCell.Paved) continue;
                        smp.Add(new[] { t, a, heights.At(pe, pn) });
                        if (heights.Sloping(pe, pn) is TvLanding own) exact.Add(new[] { t, a, own.LevelAt(pe, pn) });
                    }
                if (ups >= 4) smp.RemoveAll(q => q[2] - lowLand < TunnelRoof);
                if (lone && exact.Count >= 12) smp = exact;
                if (smp.Count < 4) return null;
                // (the street over it, not the way under it showing past its end: nothing far under the middle's height)
                var mids = new List<float>();
                foreach (float[] q in smp) if (Math.Abs(q[0] - len[i] / 2f) < len[i] / 4f) mids.Add(q[2]);
                float mid = mids.Count > 0 ? Median(mids) : float.MinValue;
                foreach (float[] sm in smp)
                {
                    if (sm[2] < mid - 1.5f) continue;
                    double t = sm[0], a = sm[1], y = sm[2];
                    double q = (t - len[i] / 2f) / (len[i] / 4f), w = Math.Exp(-q * q);
                    s1_ += w; st_ += w * t; sa_ += w * a; stt_ += w * t * t; sta_ += w * t * a; saa_ += w * a * a;
                    sy_ += w * y; sty_ += w * t * y; say_ += w * a * y;
                }
                if (s1_ < 2.0) return null;
                double[,] M = { { s1_, st_, sa_ }, { st_, stt_, sta_ }, { sa_, sta_, saa_ } };
                double[] B = { sy_, sty_, say_ };
                double det = Det3(M);
                if (Math.Abs(det) < 1e-6) return null;
                var r = new double[3];
                for (int c = 0; c < 3; c++)
                {
                    var Mc = (double[,])M.Clone();
                    for (int k = 0; k < 3; k++) Mc[k, c] = B[k];
                    r[c] = Det3(Mc) / det;
                }
                return r;
            }
            // The street over a tunnel near one end, along its middle
            float Over(int i, bool atA)
            {
                var ys = new List<float>();
                for (float d = 1f; d <= 3f; d += 0.5f)
                {
                    float t = atA ? d : len[i] - d;
                    if (line[i].Length > 4) ys.Add(atA ? heights.At(ax[i] + ia[i] * d, az[i] + ja[i] * d) : heights.At(bx[i] - ib[i] * d, bz[i] - jb[i] * d));
                    else ys.Add(heights.At(ax[i] + ux[i] * t, az[i] + uz[i] * t));
                }
                return Median(ys);
            }
            // A bridge over open space only: some mouth opens well below the deck (else the tunnels keep their own
            // roofs, with the road raised over them as before)
            float open = 0f;
            foreach (int i in m)
            {
                open = Math.Max(open, Deck(ax[i], az[i]) - TunnelRoof - Out(i, true));
                open = Math.Max(open, Deck(bx[i], bz[i]) - TunnelRoof - Out(i, false));
            }
            bool bridge = open >= 2.5f;
            // (a lone one under a bridge drawn with triangles, whose street lies a floor up already, RunTownFloors: that
            // is its height; raised once more it stood over the ground it comes to)
            if (!bridge && m.Count == 1 && half[m[0]] > 4f && heights.land != null && town.taggedBridges.Count > 0)
            {
                int i = m[0];
                double ce = (ax[i] + bx[i]) / 2.0, cn = (az[i] + bz[i]) / 2.0;
                bridge = Deck(ce, cn) - heights.land.At(ce, cn) >= TunnelRoof + 0.3f;
            }
            // Not over open space: an underpass of several tunnels side by side under one street (2026-12-11, Anders:
            // "gör att vägen över och under ser platt o fin ut ... minst 3 meter ... den får vara väldigt hög"). Each
            // floor is fitted along the land as before (FitTunnelFloors: 1 in 8 at most); the street over them is one
            // straight line, raised as a whole until every tunnel has its full height under it, so it runs flat over
            // all of them instead of up over one and down between. A lone tunnel keeps its own plan.
            // (A lone one too, 2026-12-11: its roof is the street over it, so a bridge over it runs on at one level instead
            // of up over its own 3.4 m roof; Anders: "Jag vill ju ha det platt")
            var fitA = new float[n];
            var fitB = new float[n];
            float raise = 0f;
            if (!bridge)
                foreach (int i in m)
                {
                    float sw = 0f, st = 0f, sy = 0f, stt = 0f, sty = 0f;
                    for (float t = run[i] * 0.15f; t <= run[i] * 0.85f + 0.01f; t += 0.5f)
                    {
                        double pe = ax[i] + ux[i] * t, pn = az[i] + uz[i] * t;
                        if (line[i].Length > 4) { TvTown.PointAlong(line[i], t / run[i], out float wayX, out float wayZ, out _, out _); pe = wayX; pn = wayZ; }
                        float y = heights.At(pe, pn);
                        sw += 1f; st += t; sy += y; stt += t * t; sty += t * y;
                    }
                    float den = sw * stt - st * st;
                    float slope = Math.Abs(den) > 1e-4f ? (sw * sty - st * sy) / den : 0f;
                    slope = Math.Max(-0.125f, Math.Min(0.125f, slope));
                    fitA[i] = (sy - slope * st) / Math.Max(1f, sw);
                    fitB[i] = fitA[i] + slope * run[i];
                    raise = Math.Max(raise, fitA[i] + TunnelRoof - Deck(ax[i], az[i]));
                    raise = Math.Max(raise, fitB[i] + TunnelRoof - Deck(bx[i], bz[i]));
                }
            yA += raise; yB += raise;
            var deck = new ViaductDeck { ox = ox, oz = oz, sx = sx, sz = sz, dx = dx / dl, dz = dz / dl, s0 = s0, s1 = s1, yA = yA, yB = yB, bridge = bridge };
            var knots = new List<float[]>();
            foreach (int i in m)
            {
                float ra = Deck(ax[i], az[i]), rb = Deck(bx[i], bz[i]), ga = Out(i, true), gb = Out(i, false);
                // The deck climbs along the street: across this tunnel, as much as the street runs that way
                float loneTilt = float.NaN;
                float tilt = (yB - yA) / Math.Max(0.5f, s1 - s0) * (-uz[i] * sx + ux[i] * sz);
                // Over open space each tunnel's roof is the street over it, as the town's heights have it: one even slope from end
                // to end of the bridge (RunTownLevels), so roofs and street are one surface (2026-12-12, Anders: "där tunneln är
                // ... ska ju vara samma höjd som marken är emellan ... det får gärna vara lutning, men det ska inte vara buckligt")
                if (bridge && !(m.Count == 1 && half[i] <= 4f))
                {
                    double[] P = PlaneOver(i);
                    if (P != null) { ra = (float)P[0]; rb = (float)(P[0] + P[1] * len[i]); loneTilt = (float)P[2]; }
                    deck.street = true;
                }
                else if (m.Count == 1 && half[i] <= 4f)
                {
                    // A lone one: the way over it may run along it (ML test, T0: a bridge from the street into a house),
                    // so the street meets it at the same level (2026-12-11, Anders: "det får inte vara 1 meter hack i
                    // vägen"): its roof the straight line through the street over it (paved cells only: not a house or a yard it
                    // passes under), so the street crossing it meets it level
                    // (a plane: along it, and across it too, as the street crossing over it climbs; weighted to its
                    // middle, where the bridge crosses, its ends lying under the houses and halls)
                    double[] P = PlaneOver(i);
                    if (P != null) { ra = (float)P[0]; rb = (float)(P[0] + P[1] * len[i]); loneTilt = (float)P[2]; deck.fitted = true; }
                    else { ra = Over(i, true); rb = Over(i, false); }
                }
                var vt = bridge ? new ViaductTunnel
                {
                    ae = ax[i], an = az[i], be = bx[i], bn = bz[i], roofA = ra, roofB = rb,
                    floorA = Math.Min(ga, ra - TunnelRoof), floorB = Math.Min(gb, rb - TunnelRoof),
                    closedA = ga > ra - ViaductClosed, closedB = gb > rb - ViaductClosed
                } : new ViaductTunnel
                {
                    ae = ax[i], an = az[i], be = bx[i], bn = bz[i], roofA = ra, roofB = rb,
                    floorA = Math.Min(fitA[i], ra - TunnelRoof), floorB = Math.Min(fitB[i], rb - TunnelRoof)
                };
                // A closed end needs no way up to the land outside it: its floor rises from the open mouth's at most
                // 1 in 8, and the wall across it stands up to the deck
                if (vt.closedA && !vt.closedB) vt.floorA = Math.Min(vt.floorA, vt.floorB + run[i] * 0.125f);
                if (vt.closedB && !vt.closedA) vt.floorB = Math.Min(vt.floorB, vt.floorA + run[i] * 0.125f);
                vt.bridge = bridge;
                vt.tilt = float.IsNaN(loneTilt) ? tilt : Math.Max(-0.15f, Math.Min(0.15f, loneTilt));
                deck.tunnels.Add(vt);
                float la = deck.Across(ax[i], az[i]), lb = deck.Across(bx[i], bz[i]), sc = deck.S((ax[i] + bx[i]) / 2.0, (az[i] + bz[i]) / 2.0);
                float sLo = sc, sHi = sc;
                for (int q = 2; q + 3 < line[i].Length; q += 2) { float sq = deck.S(line[i][q], line[i][q + 1]); sLo = Math.Min(sLo, sq); sHi = Math.Max(sHi, sq); }
                knots.Add(new[] { sLo - half[i], Math.Min(la, lb), Math.Max(la, lb) });
                knots.Add(new[] { sHi + half[i], Math.Min(la, lb), Math.Max(la, lb) });
            }
            // (a street that crosses a tunnel at a slant: its edges over it lie at the slant of the tunnel's mouths, and the map's
            // own lines along them are found from there)
            if (m.Count == 1 && !bridge && m[0] < town.mouthSkews.Count && knots.Count == 2)
            {
                float[] sk = town.mouthSkews[m[0]];
                float turned = ux[m[0]] * deck.dx + uz[m[0]] * deck.dz < 0f ? -1f : 1f, a = sk[0], b = sk[1];
                if (Math.Abs(a) > 0.2f && Math.Abs(b) > 0.2f && Math.Abs(a - b) < 0.3f)
                    // (the two turned the same way or both the other: metres on along the way for each to its left)
                    foreach (float[] k in knots) { float o = (k[0] - (knots[0][0] + knots[1][0]) / 2f), low = turned > 0f ? a : b, high = turned > 0f ? b : a; k[1] += low * o; k[2] += high * o; }
            }
            knots.Sort((p, q) => p[0].CompareTo(q[0]));
            deck.knots = knots;
            if (!deck.fitted) EdgesOnTheMap(deck, town, layer);
            knots = deck.knots;
            // (No way between two openings but those the map draws: what is between them is the bridge's solid pier, 2026-12-12,
            // Anders: "stängt där det är mur")
            deck.lo = float.MaxValue; deck.hi = float.MinValue;
            foreach (float[] k in knots) { deck.lo = Math.Min(deck.lo, k[1]); deck.hi = Math.Max(deck.hi, k[2]); }
            // One whole bridge (2026-12-17, Anders on ML test: the bridge had bumps and a hole in its side): a street over
            // open space on several openings is one straight deck from end to end, each opening's roof that same line, so
            // street and roofs are one flat surface. The line fits the street's own heights along the bridge; where it
            // cannot (the street really bends up or down on it by more than a metre and a half) it stays as before.
            if (deck.street && deck.tunnels.Count >= 2 && knots.Count >= 2)
            {
                float k0 = knots[0][0], k1 = knots[knots.Count - 1][0], mid = (deck.lo + deck.hi) / 2f;
                double sw = 0, ss = 0, sy = 0, sss = 0, ssy = 0;
                var samples = new List<(float s, float y)>();
                for (float q = k0; q <= k1 + 0.01f; q += 1f)
                {
                    double px = ox + sx * q + deck.dx * mid, pz = oz + sz * q + deck.dz * mid;
                    float y = heights.At(px, pz);
                    samples.Add((q, y));
                    sw += 1; ss += q; sy += y; sss += q * q; ssy += q * y;
                }
                double den = sw * sss - ss * ss;
                if (samples.Count >= 4 && Math.Abs(den) > 1e-6)
                {
                    double slope = (sw * ssy - ss * sy) / den, at0 = (sy - slope * ss) / sw;
                    float worst = 0f;
                    foreach (var (q, y) in samples) worst = Math.Max(worst, Math.Abs(y - (float)(at0 + slope * q)));
                    if (worst <= 1.5f)
                    {
                        deck.s0 = k0; deck.s1 = k1;
                        deck.yA = (float)(at0 + slope * k0); deck.yB = (float)(at0 + slope * k1);
                        deck.street = false;
                        for (int t = 0; t < m.Count; t++)
                        {
                            int i = m[t];
                            ViaductTunnel vt = deck.tunnels[t];
                            float ra = deck.Height(deck.S(ax[i], az[i])), rb = deck.Height(deck.S(bx[i], bz[i]));
                            float ga = Out(i, true), gb = Out(i, false);
                            vt.roofA = ra; vt.roofB = rb;
                            vt.floorA = Math.Min(ga, ra - TunnelRoof); vt.floorB = Math.Min(gb, rb - TunnelRoof);
                            vt.closedA = ga > ra - ViaductClosed; vt.closedB = gb > rb - ViaductClosed;
                            if (vt.closedA && !vt.closedB) vt.floorA = Math.Min(vt.floorA, vt.floorB + run[i] * 0.125f);
                            if (vt.closedB && !vt.closedA) vt.floorB = Math.Min(vt.floorB, vt.floorA + run[i] * 0.125f);
                            vt.tilt = (deck.yB - deck.yA) / Math.Max(0.5f, k1 - k0) * (-uz[i] * sx + ux[i] * sz);
                        }
                        // One deck (2026-12-17, Anders on ML test: a hole in the bridge, bumps and pits, "inte en enhetlig
                        // bro"): the strips of ground at the deck's height between two openings were a metre or two wide
                        // and cut down at their edges into steps and holes. Each opening now reaches halfway to the next,
                        // so the bridge is its openings' roofs edge to edge, one surface.
                        var bands = new List<(float lo, float hi, int t)>();
                        for (int t = 0; t < m.Count; t++)
                        {
                            int i = m[t];
                            if (line[i].Length > 4) { bands.Clear(); break; }
                            float sc = deck.S((ax[i] + bx[i]) / 2.0, (az[i] + bz[i]) / 2.0);
                            bands.Add((sc - half[i], sc + half[i], t));
                        }
                        bands.Sort((p, q) => p.lo.CompareTo(q.lo));
                        for (int b = 0; b + 1 < bands.Count; b++)
                        {
                            var (lo, hi, t) = bands[b];
                            var next = bands[b + 1];
                            float gap = next.lo - hi;
                            if (gap <= 0f || gap > 10f) continue;
                            float meet = (hi + next.lo) / 2f;
                            ViaductTunnel a = deck.tunnels[t], c = deck.tunnels[next.t];
                            if (float.IsNaN(a.bandLo)) { a.bandLo = lo; a.bandOwn = (lo + hi) / 2f; }
                            a.bandHi = meet;
                            if (float.IsNaN(c.bandLo)) c.bandOwn = (next.lo + next.hi) / 2f;
                            c.bandLo = meet;
                            if (float.IsNaN(c.bandHi)) c.bandHi = next.hi;
                            if (float.IsNaN(a.bandHi)) a.bandHi = hi;
                        }
                    }
                }
            }
            result.Add(deck);
        }
        return result;
    }

    // The bridge's edges are the map's own lines (2026-12-12, Anders: "jag vill ju att allt ska ha linjerna som kartan
    // säger"; "broar ska också kunna vara snea. Följ kartan"): between its openings the walls drawn along it, over them
    // the openings' lines. The edges ran straight from one opening's end to the next, so the street stood a few metres
    // out over the wall, or stopped short of it, and went down in a ragged slope. An edge bends and slants as the line.
    static void EdgesOnTheMap(ViaductDeck d, TvTown town, MapImport.WorldLayer layer)
    {
        const float Off = 6f, Step = 1f;
        float k0 = d.knots[0][0], k1 = d.knots[d.knots.Count - 1][0];
        int n = (int)Math.Ceiling((k1 - k0) / Step) + 1;
        if (n < 2 || n > 2000) return;
        var found = new float[2, n];
        var wall = new bool[2, n];
        var was = new float[2, n];
        for (int i = 0; i < n; i++)
        {
            d.Edges(Math.Min(k1, k0 + i * Step), out float lo, out float hi);
            was[0, i] = lo; was[1, i] = hi;
            found[0, i] = found[1, i] = float.NaN;
        }
        void Take(float[] c, bool isWall)
        {
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float s0 = d.S(c[q], c[q + 1]), s1 = d.S(c[q + 2], c[q + 3]);
                if (Math.Max(s0, s1) < k0 || Math.Min(s0, s1) > k1) continue;
                float a0 = d.Across(c[q], c[q + 1]), a1 = d.Across(c[q + 2], c[q + 3]);
                // Along the street, not across it (the two directions may lean: a slanted bridge)
                float ds = Math.Abs(s1 - s0), l = (float)Math.Sqrt((c[q + 2] - c[q]) * (c[q + 2] - c[q]) + (c[q + 3] - c[q + 1]) * (c[q + 3] - c[q + 1]));
                if (ds < 0.7f * l || ds < 0.05f) continue;
                for (int i = Math.Max(0, (int)Math.Ceiling((Math.Min(s0, s1) - k0) / Step)); i < n && k0 + i * Step <= Math.Max(s0, s1); i++)
                {
                    float a = a0 + (a1 - a0) * (k0 + i * Step - s0) / (s1 - s0);
                    for (int e = 0; e < 2; e++)
                    {
                        float off = Math.Abs(a - was[e, i]);
                        if (off > Off || Math.Abs(a - was[1 - e, i]) < off || !float.IsNaN(found[e, i]) && Math.Abs(found[e, i] - was[e, i]) <= off) continue;
                        found[e, i] = a;
                        wall[e, i] = isWall;
                    }
                }
            }
        }
        foreach (float[] t in town.tags) Take(t, false);
        if (layer?.lines != null)
            foreach (MapImport.WorldLine l in layer.lines)
                if (l?.xy != null && (l.kind == MapImport.WorldLineKind.Wall || l.kind == MapImport.WorldLineKind.HighWall)) Take(l.xy, true);
        for (int e = 0; e < 2; e++)
        {
            // A lone step aside (another wall close by) is not the edge
            for (int i = 1; i + 1 < n; i++)
                if (!float.IsNaN(found[e, i]) && !float.IsNaN(found[e, i - 1]) && !float.IsNaN(found[e, i + 1])
                    && Math.Abs(found[e, i] - found[e, i - 1]) > 1f && Math.Abs(found[e, i] - found[e, i + 1]) > 1f)
                    found[e, i] = (found[e, i - 1] + found[e, i + 1]) / 2f;
            // Gaps: straight on between the lines found, as far from the old edge as they are at its ends
            int last = -1;
            for (int i = 0; i <= n; i++)
            {
                if (i < n && float.IsNaN(found[e, i])) continue;
                float a = last >= 0 ? found[e, last] - was[e, last] : i < n ? found[e, i] - was[e, i] : 0f, b = i < n ? found[e, i] - was[e, i] : a;
                for (int k = last + 1; k < i; k++) found[e, k] = was[e, k] + a + (b - a) * (k - last) / Math.Max(1, i - last);
                last = i;
            }
        }
        // Tunnels one behind the other, not side by side under a street: it has no edge along them to follow (an edge is
        // whole: it does not leap aside, and the street keeps its width)
        for (int i = 0; i < n; i++)
        {
            if (found[1, i] - found[0, i] < 0.6f * (was[1, i] - was[0, i])) return;
            for (int e = 0; e < 2 && i > 0; e++) if (Math.Abs(found[e, i] - found[e, i - 1]) > 1.5f * Step) return;
        }
        var knots = new List<float[]>();
        for (int i = 0; i < n; i++)
            knots.Add(new[] { Math.Min(k1, k0 + i * Step), found[0, i], found[1, i], wall[0, i] ? 1f : 0f, wall[1, i] ? 1f : 0f });
        d.knots = knots;
        for (int end = 0; end < 2; end++)
            for (int e = 0; e < 2; e++)
            {
                // From the edge at the end and on along the line, however it bends
                var p = new float[ViaductDeck.Past + 1];
                float at = end == 0 ? found[e, 0] : found[e, n - 1];
                for (int i = 0; i < p.Length; i++)
                {
                    float s = end == 0 ? k0 - i : k1 + i, best = i == 0 ? 3f : 2f, hit = float.NaN;
                    void Look(float[] c)
                    {
                        for (int q = 0; q + 3 < c.Length; q += 2)
                        {
                            float s0 = d.S(c[q], c[q + 1]), s1 = d.S(c[q + 2], c[q + 3]);
                            if (Math.Max(s0, s1) < s || Math.Min(s0, s1) > s || Math.Abs(s1 - s0) < 0.05f) continue;
                            float a0 = d.Across(c[q], c[q + 1]), a1 = d.Across(c[q + 2], c[q + 3]);
                            if (Math.Abs(a1 - a0) > Math.Abs(s1 - s0)) continue;
                            float a = a0 + (a1 - a0) * (s - s0) / (s1 - s0);
                            if (Math.Abs(a - at) < best) { best = Math.Abs(a - at); hit = a; }
                        }
                    }
                    foreach (float[] t in town.tags) Look(t);
                    if (layer?.lines != null)
                        foreach (MapImport.WorldLine l in layer.lines)
                            if (l?.xy != null && (l.kind == MapImport.WorldLineKind.Wall || l.kind == MapImport.WorldLineKind.HighWall)) Look(l.xy);
                    p[i] = hit;
                    if (!float.IsNaN(hit)) at = hit;
                }
                d.past[end, e] = p;
            }
    }

    // The ground cut along a bridge's edges (GatherSteps), where no wall of the map stands there and cuts it already
    void DeckEdgeSteps(ref int id)
    {
        List<ViaductDeck> v = Viaducts();
        if (v == null) return;
        foreach (ViaductDeck d in v)
        {
            if (d.fitted || d.knots.Count < 2) continue;
            for (int e = 1; e <= 2; e++)
            {
                id++;
                for (int i = 0; i + 1 < d.knots.Count; i++)
                {
                    float[] a = d.knots[i], b = d.knots[i + 1];
                    if (a.Length < 5 || a[e + 2] > 0.5f && b[e + 2] > 0.5f) continue;
                    float ax = (float)(d.ox + d.sx * a[0] + d.dx * a[e] - input.centerE), az = (float)(d.oz + d.sz * a[0] + d.dz * a[e] - input.centerN);
                    float bx = (float)(d.ox + d.sx * b[0] + d.dx * b[e] - input.centerE), bz = (float)(d.oz + d.sz * b[0] + d.dz * b[e] - input.centerN);
                    AddStep(ax, az, bx, bz, id, true, 0, true, i > 0 || d.street, i + 2 < d.knots.Count || d.street);
                }
            }
        }
    }

    static float Median(List<float> ys)
    {
        ys.Sort();
        return ys.Count == 0 ? 0f : ys[ys.Count / 2];
    }

    static double SegDist(double ax, double az, double bx, double bz, double px, double pz)
    {
        double vx = bx - ax, vz = bz - az, l2 = vx * vx + vz * vz;
        double t = l2 > 1e-9 ? Math.Max(0.0, Math.Min(1.0, ((px - ax) * vx + (pz - az) * vz) / l2)) : 0.0;
        double qx = ax + vx * t - px, qz = az + vz * t - pz;
        return Math.Sqrt(qx * qx + qz * qz);
    }

    // A tunnel of this piece under a bridge deck: its roof the deck, its floor the land at its mouths
    bool ViaductOf(TunnelPlan p)
    {
        List<ViaductDeck> v = Viaducts();
        if (v == null || v.Count == 0) return false;
        double ae = input.centerE + p.ax, an = input.centerN + p.az;
        double be = input.centerE + p.ax + p.ux * p.len, bn = input.centerN + p.az + p.uz * p.len;
        foreach (ViaductDeck d in v)
            foreach (ViaductTunnel t in d.tunnels)
            {
                bool same = Math.Abs(t.ae - ae) < 0.2 && Math.Abs(t.an - an) < 0.2 && Math.Abs(t.be - be) < 0.2 && Math.Abs(t.bn - bn) < 0.2;
                if (!same) continue;
                p.viaduct = true;
                p.roofA = t.roofA - baseHeight;
                p.roofB = t.roofB - baseHeight;
                if (!float.IsNaN(t.bandLo) && !d.street && !d.fitted)
                {
                    // Out to halfway to the next opening (MakeViaducts): its middle moved along the street, its roof
                    // the deck's line there
                    float move = (t.bandLo + t.bandHi) / 2f - t.bandOwn;
                    float mx = d.sx * move, mz = d.sz * move;
                    p.ax += mx; p.az += mz;
                    p.widened = true;
                    // (and out by as much more as its slant to the deck takes its band's edge in at one mouth: openings
                    // not square to the deck left a wedge between them at the deck's edges, its ground raised to the
                    // deck's height, a spike of ground under the bridge; 2026-12-18, Anders on ML test at 2889,1509: "en
                    // liten krater")
                    float square = Math.Max(0.5f, Math.Abs(p.ux * d.dx + p.uz * d.dz)), slant = Math.Abs(p.ux * d.sx + p.uz * d.sz);
                    p.half = Math.Max(p.half, (t.bandHi - t.bandLo) / 2f / square + p.len / 2f * slant / square);
                    p.roofA = d.Height(d.S(input.centerE + p.ax, input.centerN + p.az)) - baseHeight;
                    p.roofB = d.Height(d.S(input.centerE + p.ax + p.ux * p.len, input.centerN + p.az + p.uz * p.len)) - baseHeight;
                }
                p.tilt = t.tilt;
                p.fa = t.floorA - baseHeight;
                p.fb = t.floorB - baseHeight;
                p.viaductBridge = t.bridge;
                p.viaductFitted = d.fitted;
                p.onStreet = d.fitted || d.street;
                // No mouth is walled up (2026-12-11, Anders: the concrete wall across the closed east mouth is not on the
                // map): a high bank outside one is climbed by the mouth's ramp, its floor already rising 1 in 8 to it
                p.closedA = p.closedB = false;
                return true;
            }
        return false;
    }

    // The same for a bent tunnel: its roof the deck over each stretch of it, its floor evenly from mouth to mouth
    bool ViaductOf(Bent b)
    {
        List<ViaductDeck> v = Viaducts();
        if (v == null || v.Count == 0) return false;
        float[] c = b.line;
        int m = c.Length;
        double ae = input.centerE + c[0], an = input.centerN + c[1], be = input.centerE + c[m - 2], bn = input.centerN + c[m - 1];
        foreach (ViaductDeck d in v)
            foreach (ViaductTunnel t in d.tunnels)
            {
                if (Math.Abs(t.ae - ae) > 0.2 || Math.Abs(t.an - an) > 0.2 || Math.Abs(t.be - be) > 0.2 || Math.Abs(t.bn - bn) > 0.2) continue;
                float ux = c[m - 2] - c[0], uz = c[m - 1] - c[1], l = Math.Max(0.1f, (float)Math.Sqrt(ux * ux + uz * uz));
                ux /= l; uz /= l;
                float rise = (t.roofB - t.roofA) / l;
                // The deck is one plane: its height anywhere
                float Roof(float x, float z) => t.roofA - baseHeight + ((x - c[0]) * ux + (z - c[1]) * uz) * rise + (-(x - c[0]) * uz + (z - c[1]) * ux) * t.tilt;
                foreach (TunnelPlan p in b.parts)
                {
                    p.viaduct = true;
                    p.viaductBridge = t.bridge;
                    p.viaductFitted = d.fitted;
                    p.onStreet = d.fitted || d.street;
                    p.underHouse = p.closedA = p.closedB = false;
                    p.wayA = p.wayB = null;
                    p.roofA = Roof(p.ax, p.az);
                    p.roofB = Roof(p.ax + p.ux * p.len, p.az + p.uz * p.len);
                    p.tilt = (ux * rise - uz * t.tilt) * -p.uz + (uz * rise + ux * t.tilt) * p.ux;
                }
                b.Floor(t.floorA - baseHeight, t.floorB - baseHeight);
                // Its full height under the deck all the way (the floor turns with the way, the deck does not)
                float low = 0f;
                foreach (TunnelPlan p in b.parts)
                    for (float s = p.onA; s <= p.len - p.onB + 0.01f; s += 1f) low = Math.Max(low, p.FloorAt(s) + TunnelRoof - p.RoofAt(s));
                if (low > 0.01f) b.Floor(t.floorA - baseHeight - low, t.floorB - baseHeight - low);
                return true;
            }
        return false;
    }

    // The decks' ground between and beside their tunnels: the deck's own height (the tunnels' bands are set after)
    // The most a bridge's end eases down (or up) into the street past it; more is a drop at its end
    const float EndDrop = 4f;

    void ViaductDeckHeights()
    {
        List<ViaductDeck> v = Viaducts();
        if (v == null) return;
        WallSegments();
        foreach (ViaductDeck d in v)
        {
            // (a lone tunnel's roof is fitted to the street: the street round it stays as the town's heights have it,
            // not lifted to a deck line of its own a metre over its roof, 2026-12-11)
            if (d.fitted) continue;
            bool near = false;
            foreach (ViaductTunnel t in d.tunnels)
                if (Math.Abs(t.ae - input.centerE) < R + 80 && Math.Abs(t.an - input.centerN) < R + 80) near = true;
            if (!near) continue;
            if (d.street) { StreetOverBridge(d); continue; }
            float k0 = d.knots[0][0], k1 = d.knots[d.knots.Count - 1][0];
            // (a street that crosses its tunnels at a slant goes on at that slant past the deck's ends, and a road raised
            // over an underpass comes all the way down again, however far: read straight out, and never more than 4 m, the
            // street lay in pits and heaps along the deck's end; 2027-01-01, Gooners University at 1174,1996 and 1179,2032)
            float[] ka = d.knots[0], kb = d.knots[d.knots.Count - 1];
            float lean = k1 - k0 > 4f ? (kb[1] + kb[2] - ka[1] - ka[2]) / 2f / (k1 - k0) : 0f;
            if (Math.Abs(lean) < 0.2f || Math.Abs(lean) > 1.5f) lean = 0f;
            float reach = d.bridge ? 20f : ViaductDeck.Past;
            for (int k = 0; k < N * N; k++)
            {
                double e = input.centerE + (k % N - R), n = input.centerN + (k / N - R);
                float s = d.S(e, n), across = d.Across(e, n);
                if (input.town.BesideTaggedBridge(e, n)) continue;
                if (!d.Edges(s, out float lo, out float hi))
                {
                    // Past an end: the deck eases into the land along the street (over about 6 m for each metre)
                    float ds = s < k0 ? k0 - s : s - k1;
                    if (ds > reach) continue;
                    // (where the street through here comes to the deck's end)
                    float start = across - lean * (s < k0 ? -ds : ds);
                    // (as wide as the deck's widest: an end tunnel may be narrower than the street running onto it)
                    if (start < d.lo || start > d.hi) continue;
                    // (never out over the street's edge on the map)
                    float[] endKnot = s < k0 ? ka : kb;
                    if (lean != 0f && ds < 4f && (start < endKnot[1] - 0.3f || start > endKnot[2] + 0.3f)) continue;
                    int far = s < k0 ? 0 : 1, m = Math.Min(ViaductDeck.Past, (int)Math.Round(ds));
                    if (d.past[far, 0] != null && across < d.past[far, 0][m] || d.past[far, 1] != null && across > d.past[far, 1][m]) continue;
                    // (only the street: not the open ground beside it, which keeps its own heights; 2026-12-17, Anders on
                    // ML test at 2877,1531: a ramp of ground rose from the slope beside the street up to the deck's end,
                    // where the map has no line along the street's edge to stop it)
                    if (Base(layer.At(e, n)) != MapImport.WorldCell.Paved) continue;
                    // (nor past a wall the map draws across the deck's end: the bridge ends there in a drop, and the street
                    // beyond is the low one; 2026-12-18, Anders on ML test at 2888,1494: a steep slope of torn asphalt ran
                    // down from the deck's end beside the bridge)
                    float sEnd = s < k0 ? k0 : k1;
                    float endX = (float)(d.ox + d.sx * sEnd + d.dx * start - input.centerE), endZ = (float)(d.oz + d.sz * sEnd + d.dz * start - input.centerN);
                    float px = k % N - R, pz = k / N - R, pl = Math.Max(0.01f, (float)Math.Sqrt((px - endX) * (px - endX) + (pz - endZ) * (pz - endZ)));
                    // (from a metre further out, so a corner standing on the wall itself counts as beyond it)
                    if (AcrossWall(px + (px - endX) / pl, pz + (pz - endZ) / pl, endX, endZ)) continue;
                    float end = d.Height(s < k0 ? k0 : k1) - baseHeight, ramp = Math.Max(3f, Math.Min(reach, Math.Abs(end - F[k]) * 6f));
                    // (nor down to a street far below: the bridge ends there in a drop, its street is not the one under it;
                    // a ramp down 13 m stood up as slivers of asphalt beside the deck's end, 2026-12-18, Anders on ML test at
                    // 2899,1507: "kanter av asfalt ... ser ut som väggar")
                    if (d.bridge && Math.Abs(end - F[k]) > EndDrop) continue;
                    if (ds < ramp) F[k] = Lerp(end, F[k], Sm(0f, ramp, ds));
                    continue;
                }
                if (across < lo || across > hi) continue;
                F[k] = d.Height(s) - baseHeight;
                if (roadLevel == null) { roadLevel = new float[N * N]; for (int i = 0; i < roadLevel.Length; i++) roadLevel[i] = -9f; }
                roadLevel[k] = Math.Max(roadLevel[k], Math.Max(0.02f, Math.Min(across - lo, hi - across)));
            }
        }
    }

    // A railing along both edges of a bridge deck over open space, the whole length (2026-12-17, Anders on ML test: "ett
    // räcke längs hela"), where the map draws no wall or fence of its own on the edge. Each piece of it is built by the
    // piece of the world its middle lies in.
    void ViaductRailings()
    {
        List<ViaductDeck> v = Viaducts();
        if (v == null || townBuiltMesh == null) return;
        const float Step = 0.5f, Post = 1.5f;
        foreach (ViaductDeck d in v)
        {
            if (d.fitted || d.street || !d.bridge || d.knots.Count < 2) continue;
            float k0 = d.knots[0][0], k1 = d.knots[d.knots.Count - 1][0];
            int count = (int)Math.Ceiling((k1 - k0) / Step) + 1;
            if (count < 2 || count > 3000) continue;
            // Only a deck near this piece
            double me = d.ox + d.sx * (k0 + k1) / 2f, mn = d.oz + d.sz * (k0 + k1) / 2f;
            if (Math.Abs(me - input.centerE) > R + (k1 - k0) / 2f + 10f || Math.Abs(mn - input.centerN) > R + (k1 - k0) / 2f + 10f) continue;
            float deckTop(float s) => d.Height(s) - baseHeight;
            for (int side = 0; side < 2; side++)
            {
                // The bridge's top at each half metre along it: from its middle out to where its asphalt ends (the slabs
                // over its tunnels as they are built, or the deck's own ground at its height), so the railing stands on
                // the asphalt's edge, not on the line between the tunnels' mouth corners (2026-12-18, Anders on ML test
                // at 2887,1495: the railing zigzagged in and out beside the asphalt's edge)
                var edge = new float[count];
                var ok = new bool[count];
                for (int q = 0; q < count; q++)
                {
                    float s = Math.Min(k1, k0 + q * Step);
                    if (!d.Edges(s, out float lo, out float hi)) continue;
                    float mid = (lo + hi) / 2f, dir = side == 0 ? -1f : 1f, last = float.NaN;
                    for (float o = 0f; o <= (hi - lo) / 2f + 4f; o += 0.1f)
                    {
                        float a = mid + dir * o;
                        float x = (float)(d.ox + d.sx * s + d.dx * a - input.centerE), z = (float)(d.oz + d.sz * s + d.dz * a - input.centerN);
                        if (!OnBridgeTop(d, x, z, s, a, deckTop(s))) { if (o > 0.5f) break; continue; }
                        last = a;
                    }
                    if (float.IsNaN(last)) continue;
                    edge[q] = last; ok[q] = true;
                }
                // Smoothed along a couple of metres, never more than a hand's breadth out past the asphalt
                var at = new float[count];
                for (int q = 0; q < count; q++)
                {
                    if (!ok[q]) continue;
                    float sum = 0f; int n = 0;
                    for (int w = -3; w <= 3; w++)
                        if (q + w >= 0 && q + w < count && ok[q + w]) { sum += edge[q + w]; n++; }
                    float m = sum / n;
                    at[q] = side == 0 ? Math.Max(m, edge[q] - 0.1f) : Math.Min(m, edge[q] + 0.1f);
                }
                int per = Math.Max(1, (int)Math.Round(Post / Step));
                for (int q = 0; q + per < count; q += per)
                {
                    if (!ok[q] || !ok[q + per]) continue;
                    float sa = Math.Min(k1, k0 + q * Step), sb = Math.Min(k1, k0 + (q + per) * Step);
                    float ax = (float)(d.ox + d.sx * sa + d.dx * at[q] - input.centerE), az = (float)(d.oz + d.sz * sa + d.dz * at[q] - input.centerN);
                    float bx = (float)(d.ox + d.sx * sb + d.dx * at[q + per] - input.centerE), bz = (float)(d.oz + d.sz * sb + d.dz * at[q + per] - input.centerN);
                    if (!Inside((ax + bx) / 2f, (az + bz) / 2f, 0f)) continue;
                    // (no second railing on the map's own wall or fence along the edge, none across stairs going down off it)
                    float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (len < 0.05f) continue;
                    float ya = deckTop(sa), yb = deckTop(sb);
                    float mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
                    float outX = mx + d.dx * (side == 0 ? -1.2f : 1.2f), outZ = mz + d.dz * (side == 0 ? -1.2f : 1.2f);
                    bool drop = (ya + yb) / 2f - H(outX, outZ) > 1.5f;
                    if (!drop && BlockingLineAlong(mx, mz, dx / len, dz / len, 0.9f) || StairDist(mx, mz) < 1f) continue;
                    TownRailing(townBuiltMesh, ax, ya, az, bx, yb, bz, true);
                }
            }
        }
    }

    // On a bridge's top at (x, z) (the piece's metres; s, a: along and across the deck): on the slab over one of its
    // tunnels, or on the deck's own ground at its height
    bool OnBridgeTop(ViaductDeck d, float x, float z, float s, float a, float top)
    {
        if (tunnelPlans != null)
            foreach (TunnelPlan p in tunnelPlans)
            {
                if (!p.viaduct || p.sunk || p.deck != null) continue;
                float dx = x - p.ax, dz = z - p.az, t = dx * p.ux + dz * p.uz, o = -dx * p.uz + dz * p.ux, edge = p.half + SlabWing;
                if (Math.Abs(o) > edge) continue;
                float s0 = p.SideFrom(o), s1 = p.SideTo(o);
                if (p.joinA) s0 = Math.Min(s0, 0f);
                if (p.joinB) s1 = Math.Max(s1, p.len);
                if (t >= s0 && t <= s1) return true;
            }
        if (!d.Edges(s, out float lo, out float hi) || a < lo || a > hi) return false;
        return x > -R - 2f && x < R + 2f && z > -R - 2f && z < R + 2f && H(x, z) > top - 0.5f;
    }

    // The town's railing (as on its walls, 2026-12-03): dark steel, a post at the start, two rails following the slope;
    // on a bridge or a tunnel's top over a low kerb along the asphalt's edge (2026-12-18, Anders: "samma staket ... och
    // som en liten murkant typ som sticker upp")
    void TownRailing(TvMesh m, float ax, float ya, float az, float bx, float yb, float bz, bool kerb)
    {
        TvColor rail = TvColor.Hex("#2a2b2d");
        float lift = kerb ? 0.15f : 0f;
        if (kerb)
        {
            float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len > 0.05f)
            {
                var run = new List<float[]> { new[] { ax, az, ya + lift, ya - 0.3f }, new[] { bx, bz, yb + lift, yb - 0.3f } };
                WallRun(m, run, 0.14f, TvColor.Hex("#9a9893"));
            }
        }
        world.AddBlock(ax, az, bx, bz, 0.04f, ya, yb, ya + lift + 1f, yb + lift + 1f);
        Bar(m, ax, ya + lift, az, ax, ya + lift + 1.0f, az, 0.035f, 0.03f, 4, rail);
        foreach (float up in new[] { 0.5f, 0.98f })
            Bar(m, ax, ya + lift + up, az, bx, yb + lift + up, bz, 0.025f, 0.025f, 4, rail);
    }

    // The ground under a bridge deck (2026-12-18, Anders on ML test at 2875,1511: under the bridge was paving, the map's
    // own bridge, between the light green on its one side and the white forest on the other; "det ska mjukt gå ihop de här
    // olika höger och vänster sidan om bron"). The map shows only the bridge there, so the ground under it is what lies
    // beside it on each side, along the way under: a the ground by its one edge, b by the other, and how far across from
    // a to b the point lies (0 to 1), for the one to fade into the other ("inte blandas mitt i ... det ska fadas"). Only on
    // the low ground well under the deck; the bridge's own street keeps the map's.
    bool UnderDeck(float x, float z, float y, out byte a, out byte b, out float across)
    {
        a = b = 0;
        across = 0f;
        List<ViaductDeck> v = Viaducts();
        if (v == null) return false;
        double e = input.centerE + x, n = input.centerN + z;
        foreach (ViaductDeck d in v)
        {
            if (d.fitted || d.street || !d.bridge) continue;
            float s = d.S(e, n), o = d.Across(e, n);
            if (!d.Edges(s, out float lo, out float hi) || o < lo - 2.5f || o > hi + 2.5f) continue;
            if (d.Height(s) - baseHeight - y < 0.8f) continue;
            a = SideCell(d, s, lo, -1f);
            b = SideCell(d, s, hi, 1f);
            across = Math.Max(0f, Math.Min(1f, (o - lo) / Math.Max(0.5f, hi - lo)));
            return true;
        }
        return false;
    }

    // How far from (x, z) along (dx, dz) a line goes before it is under the deck of a bridge over open space (reach: none)
    float ToOpenDeck(float x, float z, float dx, float dz, float reach)
    {
        List<ViaductDeck> v = Viaducts();
        if (v == null) return reach;
        // (from where it starts: a line that starts under one is that bridge's own)
        bool Under(float r)
        {
            double e = input.centerE + x + dx * r, n = input.centerN + z + dz * r;
            foreach (ViaductDeck d in v)
            {
                if (d.fitted || d.street || !d.bridge) continue;
                float s = d.S(e, n), a = d.Across(e, n);
                if (d.Edges(s, out float lo, out float hi) && a > lo - 0.5f && a < hi + 0.5f) return true;
            }
            return false;
        }
        if (Under(0f)) return reach;
        for (float r = 0.5f; r <= reach; r += 0.5f)
            if (Under(r)) return Math.Max(0f, r - 0.5f);
        return reach;
    }

    // The ground beside a deck's edge, out from it along the way under (no house, no water, no paving of the bridge)
    byte SideCell(ViaductDeck d, float s, float edge, float side)
    {
        byte last = MapImport.WorldCell.Forest;
        for (float o = 1.5f; o <= 9f; o += 1.5f)
        {
            float a = edge + side * o;
            double e = d.ox + d.sx * s + d.dx * a, n = d.oz + d.sz * s + d.dz * a;
            byte c = layer.At(e, n);
            int k = Base(c);
            if (k == MapImport.WorldCell.Building || k == MapImport.WorldCell.Water) continue;
            return c;
        }
        return last;
    }

    // A wall, fence or hedge of the map near (x, z) that runs along the way (ux, uz), not across it
    bool BlockingLineAlong(float x, float z, float ux, float uz, float reach)
    {
        if (lines == null) return false;
        foreach (var line in lines)
        {
            switch (line.kind)
            {
                case MapImport.WorldLineKind.Wall: case MapImport.WorldLineKind.HighWall: case MapImport.WorldLineKind.Fence: case MapImport.WorldLineKind.HighFence:
                case MapImport.WorldLineKind.Hedge: case MapImport.WorldLineKind.Barrier: break;
                default: continue;
            }
            float[] c = line.xz;
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                if (Math.Min(c[q], c[q + 2]) > x + reach || Math.Max(c[q], c[q + 2]) < x - reach
                    || Math.Min(c[q + 1], c[q + 3]) > z + reach || Math.Max(c[q + 1], c[q + 3]) < z - reach) continue;
                float lx = c[q + 2] - c[q], lz = c[q + 3] - c[q + 1], l = (float)Math.Sqrt(lx * lx + lz * lz);
                if (l < 0.05f || Math.Abs(lx * ux + lz * uz) / l < 0.8f) continue;
                if (DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out _, out _) < reach) return true;
            }
        }
        return false;
    }

    // The street on a bridge over open space is the town's own, at its full height right out to the bridge's edges, and the
    // land under it at its own right up to them: the heights' cells lie across the edge, half the one and half the other
    void StreetOverBridge(ViaductDeck d)
    {
        const float In = 3.2f, Out = 4.2f;
        for (int k = 0; k < N * N; k++)
        {
            float x = k % N - R, z = k / N - R;
            double e = input.centerE + x, n = input.centerN + z;
            float s = d.S(e, n), across = d.Across(e, n);
            if (across < d.lo - 8f || across > d.hi + 8f || !d.Edges(s, out float lo, out float hi)) continue;
            float Level(float a) => Plain(x + d.dx * (a - across), z + d.dz * (a - across));
            if (across >= lo && across <= hi)
            {
                float a = hi - lo < 2f * In ? (lo + hi) / 2f : Math.Max(lo + In, Math.Min(hi - In, across));
                if (a != across) F[k] = Math.Max(F[k], Level(a));
                if (roadLevel == null) { roadLevel = new float[N * N]; for (int i = 0; i < roadLevel.Length; i++) roadLevel[i] = -9f; }
                roadLevel[k] = Math.Max(roadLevel[k], Math.Max(0.02f, Math.Min(across - lo, hi - across)));
                continue;
            }
            float off = across < lo ? lo - across : across - hi;
            if (off > Out - 1f || StairDist(x, z) < 0.5f || Base(CellAt(x, z)) == MapImport.WorldCell.Building) continue;
            float far = across < lo ? lo - Out : hi + Out;
            float fx = x + d.dx * (far - across), fz = z + d.dz * (far - across);
            if (AcrossWall(x, z, fx, fz)) continue;
            float y = Level(far);
            if (y < F[k] - 0.3f && y < Level((lo + hi) / 2f) - 1f) F[k] = y;
        }
    }

    // The street beside a bridge's openings meets their roofs. Each roof is laid straight, and where the last one ends the
    // land's own street stood up to half a metre off it: a ragged step right across the way (2026-12-23, Anders on ML test,
    // up on the bridge at 2894,1496: "så fastnade jag till lite"). It eases from the roof into the street over a few metres.
    void StreetToRoofs()
    {
        if (tunnelPlans == null) return;
        bool any = false;
        foreach (TunnelPlan p in tunnelPlans) if (p.viaductBridge && !p.sunk && p.deck == null) any = true;
        if (!any) return;
        for (int k = 0; k < N * N; k++)
        {
            float x = k % N - R, z = k / N - R, y = ToRoof(x, z, F[k], out float qx, out float qz);
            if (y == F[k]) continue;
            // (what lies level with the street just past the wall along it goes with it: the strip at the wall's foot takes
            // its height from there, and stood up as a lip)
            if (Math.Abs(F[k] - y) < 0.7f || Base(CellAt(x, z)) == MapImport.WorldCell.Paved && !AcrossWall(x, z, qx, qz)) F[k] = y;
        }
    }

    // A height of the street at a point, eased to the roof of the bridge's opening beside it (qx, qz: there)
    float ToRoof(float x, float z, float y, out float qx, out float qz)
    {
        const float Reach = 6f, Most = 1.2f;
        float best = Reach, top = float.NaN;
        qx = x; qz = z;
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (!p.viaductBridge || p.sunk || p.deck != null) continue;
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, off = Math.Abs(o) - p.half;
            if (off >= best) continue;
            float t = p.Along(dx * p.ux + dz * p.uz, o);
            if (t < -2f || t > p.len + 2f) continue;
            if (off <= 0f) return y;       // over the opening itself
            float side = o < 0f ? -p.half : p.half;
            best = off;
            qx = x + p.uz * (o - side); qz = z - p.ux * (o - side);
            top = StreetTop(p, qx, qz);
        }
        return float.IsNaN(top) || Math.Abs(top - y) > Most ? y : Lerp(top, y, Sm(0.5f, Reach, best));
    }

    // The street's height on a bridge, read in from its edges
    float StreetOn(ViaductDeck d, float x, float z)
    {
        const float In = 3.2f;
        float s = d.S(input.centerE + x, input.centerN + z), across = d.Across(input.centerE + x, input.centerN + z);
        if (!d.Edges(s, out float lo, out float hi)) return Plain(x, z);
        float a = hi - lo < 2f * In ? (lo + hi) / 2f : Math.Max(lo + In, Math.Min(hi - In, across));
        return ToRoof(x, z, Plain(x + d.dx * (a - across), z + d.dz * (a - across)), out _, out _);
    }

    // A tunnel's floor at a point of it
    float FloorOn(TunnelPlan p, float x, float z)
    {
        float dx = x - p.ax, dz = z - p.az, t = Math.Max(0f, Math.Min(p.len, p.Along(dx * p.ux + dz * p.uz, -dx * p.uz + dz * p.ux)));
        return WideOpening(p) ? Math.Min(LandHeight(x, z), p.RoofAt(t) - WideRoom) : p.FloorAt(t);
    }

    static bool OnWallLine(TunnelPlan p, float x, float z)
        => p != null && Math.Abs(Math.Abs(-(x - p.ax) * p.uz + (z - p.az) * p.ux) - p.half - WallMid) < 0.03f;

    // A piece of the ground cut by several lines at a bridge (a pier's corner, the end of a wall) may have no corner of its
    // own to take its height from, and took a neighbour's: a pit in the street, a spike in a mouth. The new corners of each
    // piece lie where the piece is: in a tunnel on its floor, on the bridge at its street
    void BridgeLevels(List<PV> piece)
    {
        if (tunnelPlans == null || tunnelPlans.Count == 0) return;
        float cx = 0f, cz = 0f;
        foreach (PV v in piece) { cx += v.x; cz += v.z; }
        cx /= piece.Count; cz /= piece.Count;
        TunnelPlan at = null, beside = null;
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (p.sunk || p.deck != null || !p.onStreet && !p.viaduct) continue;
            float dx = cx - p.ax, dz = cz - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o);
            if (t < 0f || t > p.len) continue;
            if (Math.Abs(o) <= p.half + WallMid) { if (!p.onStreet && p.viaductBridge) return; at = p; break; }
            if (Math.Abs(o) <= p.half + 1.8f && t > 0.3f && t < p.len - 0.3f) beside = p;
        }
        ViaductDeck on = null;
        if (at == null && Viaducts() is List<ViaductDeck> decks)
            foreach (ViaductDeck d in decks)
                if (d.street && d.Edges(d.S(input.centerE + cx, input.centerN + cz), out float lo, out float hi))
                {
                    float across = d.Across(input.centerE + cx, input.centerN + cz);
                    if (across >= lo && across <= hi) { on = d; break; }
                }
        if (at == null && on == null && beside == null) return;
        for (int i = 0; i < piece.Count; i++)
        {
            PV v = piece[i];
            // (the ground's own corner only where it stands on a tunnel's wall line: it has one side's height, not both)
            if (v.idx >= 0 && !OnWallLine(at ?? beside, v.x, v.z)) continue;
            float y = at != null ? FloorOn(at, v.x, v.z) : on != null ? StreetOn(on, v.x, v.z) : StreetTop(beside, v.x, v.z);
            // (a road raised over its slanted way under: right up to the slab, and nothing out past its mouths)
            bool raised = at == null && on == null && !beside.onStreet;
            if (raised)
            {
                float vx = v.x - beside.ax, vz = v.z - beside.az, vo = -vx * beside.uz + vz * beside.ux, vt = beside.Along(vx * beside.ux + vz * beside.uz, vo);
                if (vt < 0f || vt > beside.len || Math.Abs(vo) > beside.half + 0.6f) continue;
            }
            // (a bridge over open space: where its street comes up to the slab, not the land below beside it)
            if (raised && beside.viaductBridge && Math.Abs(v.y - y) > 1f) continue;
            // (only one that is wrong: a few centimetres moved would open a crack to the ground beside it)
            if (Math.Abs(v.y - y) < (raised ? 0.05f : 0.4f)) continue;
            v.y = y; v.idx = -1;
            piece[i] = v;
        }
    }

    // A closed mouth under a bridge deck: a concrete wall across it from the floor up under the deck, so the way under
    // the bridge does not climb out onto the hillside and up to the street (the map's dashed line: "stopp där")
    void ClosedMouths(TunnelPlan p, float W, TvColor concrete)
    {
        foreach (float tEnd in new[] { 0f, p.len })
        {
            if (!(tEnd == 0f ? p.closedA : p.closedB)) continue;
            float mx = p.ax + p.ux * tEnd, mz = p.az + p.uz * tEnd, nx = -p.uz, nz = p.ux;
            float top = p.RoofAt(tEnd) - 0.6f, foot = p.FloorAt(tEnd) - 0.4f;
            // (along the mouth, at its slant)
            float lean = tEnd == 0f ? p.skewA : p.skewB;
            nx += p.ux * lean; nz += p.uz * lean;
            var run = new List<float[]>
            {
                new[] { mx - nx * (W / 2f + 0.4f), mz - nz * (W / 2f + 0.4f), top, foot },
                new[] { mx + nx * (W / 2f + 0.4f), mz + nz * (W / 2f + 0.4f), top, foot }
            };
            WallRun(townBuiltMesh, run, 0.3f, concrete);
            for (float a = -W / 2f; a <= W / 2f + 0.01f; a += 0.5f)
            {
                float x = mx + nx * a, z = mz + nz * a;
                if (Inside(x, z, 0f)) world.solids.Add(new TvSolid { x = x, z = z, r = 0.35f, walled = true });
            }
        }
    }

    // A flight whose low end stands at a mouth of a way under a bridge (or inside it) ends at that way's floor, and its
    // top at the land: the drop is spread over its steps, not left as a cliff at its foot
    void ViaductStairs(StairPlan sp)
    {
        if (sp.door || sp.fixedLevels || tunnelPlans == null) return;
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (!p.viaductBridge) continue;
            float rx = sp.lx - p.ax, rz = sp.lz - p.az;
            float t = p.Along(rx * p.ux + rz * p.uz, -rx * p.uz + rz * p.ux), side = Math.Abs(-rx * p.uz + rz * p.ux);
            if (side > p.half + 1.5f || t < -3f || t > p.len + 3f) continue;
            float floor = p.FloorAt(t);
            if (floor >= sp.hLow - 0.2f) return;
            sp.hLow = floor;
            sp.hHigh = Math.Max(floor + 0.45f, sp.hHigh);
            sp.dig = 0f;
            sp.fixedLevels = true;
            return;
        }
    }

    // For the run-yourself world: each bridge deck over open space near the piece, as its middle line's start x, z
    // (piece metres), along sx, sz, across dx, dz, s0, s1, the deck's top at s0 and s1, then s, lo, hi of each knot. The
    // deck is one level from edge to edge and end to end, whatever its openings under it (2026-12-18, Anders on ML test:
    // invisible walls on the bridge where one opening's band ends and the next begins)
    void ExportDecks()
    {
        List<ViaductDeck> v = Viaducts();
        if (v == null) return;
        foreach (ViaductDeck d in v)
        {
            if (d.fitted || d.street || !d.bridge || d.knots.Count < 2) continue;
            float k0 = d.knots[0][0], k1 = d.knots[d.knots.Count - 1][0];
            double me = d.ox + d.sx * (k0 + k1) / 2f, mn = d.oz + d.sz * (k0 + k1) / 2f;
            if (Math.Abs(me - input.centerE) > R + (k1 - k0) / 2f + 20f || Math.Abs(mn - input.centerN) > R + (k1 - k0) / 2f + 20f) continue;
            var a = new float[10 + 3 * d.knots.Count];
            a[0] = (float)(d.ox - input.centerE); a[1] = (float)(d.oz - input.centerN);
            a[2] = d.sx; a[3] = d.sz; a[4] = d.dx; a[5] = d.dz;
            a[6] = d.s0; a[7] = d.s1; a[8] = d.yA - baseHeight; a[9] = d.yB - baseHeight;
            for (int i = 0; i < d.knots.Count; i++)
            {
                a[10 + 3 * i] = d.knots[i][0]; a[11 + 3 * i] = d.knots[i][1]; a[12 + 3 * i] = d.knots[i][2];
            }
            world.decks.Add(a);
        }
    }
}
