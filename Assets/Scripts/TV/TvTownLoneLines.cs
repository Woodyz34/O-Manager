using System;
using System.Collections.Generic;
using MapImport;

// Bridge lines (512.1) and dashed underpass lines (512.2) that have no other side to them (2027-01-02, Anders on Oslo
// Stolpejakten: "ligger massa konstiga tunnlar och broar"). Each was built as a way of its own: a bridge 2.6 m wide
// along every parapet, a tube 3 m wide along every dashed line. But how ISSprOM draws a crossing is:
//  - the thick line is the EDGE of a bridge: nobody steps over it, and under it the lower way is open;
//  - the dotted line is the WALL of the way under it: across the street at each end of a bridge it is the abutment.
// Two thick lines side by side are a bridge between them and two dotted ones a way under between them (PairSides). A line
// left over belongs to something wider than a bridge or a tunnel can be, or stands across the end of one:
//  - a thick line across a tunnel's mouth is that mouth, drawn: nothing of its own (the tunnel has its own portal);
//  - a thick line along a street, a square, or across the end of a stream is its parapet: a wall with the drop behind it;
//  - a dotted line from one side of a bridge to the other is an abutment: nothing that is seen from the street.
// Triangles (512.3) are not needed for any of this: they only say which side the lower way opens to.
public partial class TvTown
{
    // What the lone lines turned out to be (for the tests)
    public readonly List<float[]> parapets = new List<float[]>();
    public readonly List<float[]> mouthLines = new List<float[]>();
    public readonly List<float[]> abutments = new List<float[]>();

    const float LoneWidth = 0.5f;       // m: no width: PairSides found no other side
    const float AtMouth = 3.5f;         // m: a line this close to a tunnel's end may be its mouth
    const float MeetsSide = 2.5f;       // m: how near the end of an abutment comes to the bridge's side

    void LoneLines(WorldLayer layer, List<float[]> bridgeSides, List<float[]> tunnelSides)
    {
        if (layer?.lines == null || RunTownFloors.Of(layer) != null) return;
        int before = bridges.Count + tunnels.Count;
        if (CorneredSides()) layer.loneLines = true;
        // (the abutments first: a line across the end of a false tunnel is no mouth)
        // (on a map that draws its ways under as two dotted lines each, one dotted line is a wall and never a way: across
        // the end of one, inside a house, down a cellar. Only a map with single lines alone may mean the way itself)
        bool twoEach = false;
        for (int i = 0; i < tunnels.Count && i < tunnelWidths.Count; i++) if (tunnelWidths[i] > LoneWidth) twoEach = true;
        for (int i = tunnels.Count - 1; i >= 0; i--)
        {
            if (i >= tunnelWidths.Count || tunnelWidths[i] > LoneWidth || taggedTunnels.Contains(tunnels[i])) continue;
            if (!twoEach && !Abutment(layer, tunnels[i], bridgeSides, tunnelSides)) continue;
            abutments.Add(tunnels[i]);
            tunnels.RemoveAt(i);
            tunnelWidths.RemoveAt(i);
        }
        SharedSides(layer, bridgeSides);
        for (int i = bridges.Count - 1; i >= 0; i--)
        {
            if (i >= bridgeWidths.Count || bridgeWidths[i] > LoneWidth) continue;
            float[] c = bridges[i];
            bool mouth = AcrossMouth(c);
            if (!mouth && !AlongPaving(layer, c)) continue;
            (mouth ? mouthLines : parapets).Add(c);
            bridges.RemoveAt(i);
            bridgeWidths.RemoveAt(i);
            Silence(layer, c, mouth ? WorldLineKind.None : WorldLineKind.HighWall);
        }
        if (bridges.Count + tunnels.Count != before) layer.loneLines = true;
        foreach (float[] c in parapets) Shut(c);
        foreach (float[] c in mouthLines) Shut(c);
    }

    // ---- The same in the 2D race ----
    // The import reads every 512.1 line as a way over whatever it lies on, so a runner crossed a parapet from the road below
    // up onto the street. Where the line is an edge nobody steps over it there either (MapPackageBuilder puts these in the
    // grid's steps), but for the ways under it and the stairs by it.
    public readonly List<float[]> shutLines = new List<float[]>();

    void Shut(float[] c)
    {
        const float Piece = 0.5f, Past = 0.8f;
        // (a little past its ends: a wall goes on from there, and a runner has a body)
        c = (float[])c.Clone();
        EndWays(c, out float ux, out float uz, out float vx, out float vz);
        c[0] -= ux * Past; c[1] -= uz * Past;
        c[c.Length - 2] += vx * Past; c[c.Length - 1] += vz * Past;
        List<float> run = null;
        void End() { if (run != null && run.Count >= 4) shutLines.Add(run.ToArray()); run = null; }
        bool Way(float x, float z)
        {
            for (int i = 0; i < tunnels.Count; i++)
                if (Near(tunnels[i], x, z, (i < tunnelWidths.Count && tunnelWidths[i] > LoneWidth ? tunnelWidths[i] / 2f : 1.5f) + 1.5f)) return true;
            for (int i = 0; i < stairs.Count; i++)
                if (Near(stairs[i], x, z, (i < stairWidths.Count ? stairWidths[i] / 2f : 1.5f) + 1f)) return true;
            return false;
        }
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            int n = Math.Max(1, (int)Math.Ceiling(Dist(c[q], c[q + 1], c[q + 2], c[q + 3]) / Piece));
            for (int i = 0; i < n; i++)
            {
                float ax = c[q] + (c[q + 2] - c[q]) * i / n, az = c[q + 1] + (c[q + 3] - c[q + 1]) * i / n;
                float bx = c[q] + (c[q + 2] - c[q]) * (i + 1) / n, bz = c[q + 1] + (c[q + 3] - c[q + 1]) * (i + 1) / n;
                if (Way((ax + bx) / 2f, (az + bz) / 2f)) { End(); continue; }
                if (run == null) run = new List<float> { ax, az };
                run.Add(bx); run.Add(bz);
            }
        }
        End();
    }

    static bool Near(float[] line, float x, float z, float gap)
    {
        for (int q = 0; q + 3 < line.Length; q += 2)
            if (DistToSeg(x, z, line[q], line[q + 1], line[q + 2], line[q + 3]) < gap) return true;
        return false;
    }

    // Two bridges side by side share the line between them (Oslo 7763,4180: a street and a railway over the motorway, three
    // lines for the two): the line left over goes with that one, where a railway runs between the two
    void SharedSides(WorldLayer layer, List<float[]> bridgeSides)
    {
        for (int i = bridges.Count - 1; i >= 0; i--)
        {
            if (i >= bridgeWidths.Count || bridgeWidths[i] > LoneWidth) continue;
            float[] best = null;
            float bestW = 12f;
            foreach (float[] side in bridgeSides)
            {
                if (ReferenceEquals(side, bridges[i]) || Length(side) < 0.5f * Length(bridges[i]) || Dist(side[0], side[1], bridges[i][0], bridges[i][1]) > 200f) continue;
                var two = new List<float[]> { bridges[i], side };
                var w = new List<float>();
                PairSides(two, w);
                if (two.Count != 1 || w[0] <= LoneWidth || w[0] >= bestW) continue;
                float mx = (two[0][0] + two[0][two[0].Length - 2]) / 2f, mz = (two[0][1] + two[0][two[0].Length - 1]) / 2f;
                bool taken = false;
                for (int k = 0; k < bridges.Count && k < bridgeWidths.Count; k++)
                    if (k != i && bridgeWidths[k] > LoneWidth && Near(bridges[k], mx, mz, bridgeWidths[k] / 2f)) { taken = true; break; }
                if (taken || !Carries(layer, two[0], w[0])) continue;
                best = two[0];
                bestW = w[0];
            }
            if (best == null) continue;
            bridges[i] = best;
            bridgeWidths[i] = bestW;
            layer.loneLines = true;
        }
    }

    // A railway runs along this strip
    static bool Carries(WorldLayer layer, float[] line, float width)
    {
        int n = line.Length;
        float mx = (line[0] + line[n - 2]) / 2f, mz = (line[1] + line[n - 1]) / 2f, l = Math.Max(0.1f, Dist(line[0], line[1], line[n - 2], line[n - 1]));
        float ux = (line[n - 2] - line[0]) / l, uz = (line[n - 1] - line[1]) / l;
        foreach (WorldLine r in layer.lines)
        {
            if (r.kind != WorldLineKind.Railway || r.xy == null || mx < r.minE - width || mx > r.maxE + width || mz < r.minN - width || mz > r.maxN + width) continue;
            for (int q = 0; q + 3 < r.xy.Length; q += 2)
            {
                float dx = r.xy[q + 2] - r.xy[q], dz = r.xy[q + 3] - r.xy[q + 1], d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d > 0.05f && Math.Abs(dx * ux + dz * uz) > 0.9f * d && DistToSeg(mx, mz, r.xy[q], r.xy[q + 1], r.xy[q + 2], r.xy[q + 3]) < width / 2f) return true;
            }
        }
        return false;
    }

    // ---- Ways under a street that meet or turn a corner (2027-01-02, Oslo 5293,4294) ----
    // Where a way under branches off another, each dotted line turns the corner from one into the other, so as a whole it
    // runs beside no other line and each became a tube of its own, in the wall. Such a line is cut at its corners; two cut
    // pieces in line with each other, across the mouth of the branch, are one wall again; then each two that run side by
    // side are a way between them. Pieces left over are walls of the ways found. A line with corners and no other side at all
    // is the wall of a room or a cellar below the surface (Oslo 7485,3005, zigzag under a house): nothing seen from above.
    public readonly HashSet<float[]> branches = new HashSet<float[]>();

    static bool InStrip(float x, float z, float[] line, float width)
    {
        for (int q = 0; q + 3 < line.Length; q += 2)
            if (DistToSeg(x, z, line[q], line[q + 1], line[q + 2], line[q + 3]) < width / 2f + 1.5f) return true;
        return false;
    }

    // In the side of a way, not at an end of it
    static bool Into(float x, float z, float[] line, float width) =>
        InStrip(x, z, line, width) && Math.Min(Dist(x, z, line[0], line[1]), Dist(x, z, line[line.Length - 2], line[line.Length - 1])) > width;

    // Where the end of a branch opens into another way under the street, the ground at that way's two mouths and how far
    // along it the branch comes in
    public bool BranchEnd(float x, float z, out float ax, out float az, out float bx, out float bz, out float f)
    {
        ax = az = bx = bz = f = 0f;
        if (branches.Count == 0) return false;
        for (int i = 0; i < tunnels.Count && i < tunnelWidths.Count; i++)
        {
            float[] c = tunnels[i];
            if (branches.Contains(c) || tunnelWidths[i] <= LoneWidth || c.Length < 4 || !InStrip(x, z, c, tunnelWidths[i])) continue;
            EndWays(c, out float ux, out float uz, out float vx, out float vz);
            int n = c.Length;
            ax = c[0] - ux * 3f; az = c[1] - uz * 3f; bx = c[n - 2] + vx * 3f; bz = c[n - 1] + vz * 3f;
            float dx = c[n - 2] - c[0], dz = c[n - 1] - c[1];
            f = Math.Max(0f, Math.Min(1f, ((x - c[0]) * dx + (z - c[1]) * dz) / Math.Max(0.01f, dx * dx + dz * dz)));
            return true;
        }
        return false;
    }

    bool CorneredSides()
    {
        const float Corner = 0.77f;     // cos 40 degrees
        const float Branch = 9f;        // m: the widest mouth of a branch
        var pool = new List<(float[] c, int from, int from2)>();
        bool any = false;
        var cornered = new HashSet<int>();
        for (int i = 0; i < tunnels.Count; i++)
        {
            if (i >= tunnelWidths.Count || tunnelWidths[i] > LoneWidth || taggedTunnels.Contains(tunnels[i])) continue;
            float[] c = tunnels[i];
            var piece = new List<float> { c[0], c[1] };
            int cuts = 0, start = pool.Count;
            for (int q = 2; q + 1 < c.Length; q += 2)
            {
                piece.Add(c[q]); piece.Add(c[q + 1]);
                bool last = q + 3 >= c.Length;
                if (!last)
                {
                    float ax = c[q] - c[q - 2], az = c[q + 1] - c[q - 1], bx = c[q + 2] - c[q], bz = c[q + 3] - c[q + 1];
                    if (ax * bx + az * bz > Corner * Dist(0f, 0f, ax, az) * Dist(0f, 0f, bx, bz)) continue;
                    cuts++;
                }
                pool.Add((piece.ToArray(), i, i));
                piece = new List<float> { c[q], c[q + 1] };
            }
            if (cuts == 0) continue;
            any = true;
            cornered.Add(i);
            if (cuts > 3) pool.RemoveRange(start, pool.Count - start);
        }
        if (!any) return false;
        bool Cut(int line) { int k = 0; foreach (var p in pool) if (p.from == line) k++; return k > 1; }
        var cut = new HashSet<int>();
        foreach (var p in pool) if (Cut(p.from)) cut.Add(p.from);
        // Two in line with each other across the mouth of a branch
        for (int i = 0; i < pool.Count; i++)
            for (int j = 0; j < pool.Count; j++)
            {
                if (i == j || pool[i].from == pool[j].from || !cut.Contains(pool[i].from) || !cut.Contains(pool[j].from)) continue;
                float[] a = pool[i].c, b = pool[j].c;
                float al = Dist(a[0], a[1], a[a.Length - 2], a[a.Length - 1]), bl = Dist(b[0], b[1], b[b.Length - 2], b[b.Length - 1]);
                if (al < 3f || bl < 3f) continue;
                float ux = (a[a.Length - 2] - a[0]) / al, uz = (a[a.Length - 1] - a[1]) / al, dot = (ux * (b[b.Length - 2] - b[0]) + uz * (b[b.Length - 1] - b[1])) / bl;
                if (Math.Abs(dot) < 0.97f) continue;
                float[] bb = b;
                if (dot < 0f) { bb = new float[b.Length]; for (int q = 0; q + 1 < b.Length; q += 2) { bb[q] = b[b.Length - 2 - q]; bb[q + 1] = b[b.Length - 1 - q]; } }
                float gx = bb[0] - a[a.Length - 2], gz = bb[1] - a[a.Length - 1], along = gx * ux + gz * uz, off = Math.Abs(-gx * uz + gz * ux);
                if (along < 0.5f || along > Branch || off > 1f) continue;
                var one = new List<float>(a);
                one.AddRange(bb);
                pool[i] = (one.ToArray(), pool[i].from, pool[j].from);
                pool.RemoveAt(j);
                if (j < i) i--;
                j = -1;
            }
        // The pairs, the closest first
        var pairs = new List<(float w, int i, int j, float[] c)>();
        for (int i = 0; i < pool.Count; i++)
            for (int j = i + 1; j < pool.Count; j++)
            {
                if (!cut.Contains(pool[i].from) && !cut.Contains(pool[j].from)) continue;
                float[] a = pool[i].c, b = pool[j].c;
                if (Dist(a[0], a[1], b[0], b[1]) > 120f) continue;
                var two = new List<float[]> { a, b };
                var w = new List<float>();
                PairSides(two, w, true);
                if (two.Count == 1 && w[0] > LoneWidth) pairs.Add((w[0], i, j, two[0]));
            }
        pairs.Sort((p, q) => p.w.CompareTo(q.w));
        var used = new HashSet<int>();
        var done = new HashSet<int>();
        var made = new List<(float[] c, float w)>();
        foreach (var p in pairs)
        {
            if (used.Contains(p.i) || used.Contains(p.j)) continue;
            used.Add(p.i); used.Add(p.j);
            foreach (int k in new[] { p.i, p.j }) { done.Add(pool[k].from); done.Add(pool[k].from2); }
            made.Add((p.c, p.w));
        }
        for (int i = tunnels.Count - 1; i >= 0; i--)
            if (done.Contains(i) || cornered.Contains(i)) { if (!done.Contains(i)) abutments.Add(tunnels[i]); tunnels.RemoveAt(i); tunnelWidths.RemoveAt(i); }
        // (the stretches of one way round a corner are one way, with a bend)
        for (int i = 0; i < made.Count; i++)
            for (int j = 0; j < made.Count; j++)
            {
                if (i == j || Math.Abs(made[i].w - made[j].w) > 1.5f) continue;
                float[] a = made[i].c, b = made[j].c;
                if (Dist(a[0], a[1], b[0], b[1]) < 1.5f || Dist(a[0], a[1], b[b.Length - 2], b[b.Length - 1]) < 1.5f) a = Turned(a);
                if (Dist(a[a.Length - 2], a[a.Length - 1], b[b.Length - 2], b[b.Length - 1]) < 1.5f) b = Turned(b);
                if (Dist(a[a.Length - 2], a[a.Length - 1], b[0], b[1]) >= 1.5f) continue;
                var one = new List<float>(a);
                for (int q = 2; q < b.Length; q++) one.Add(b[q]);
                made[i] = (one.ToArray(), (made[i].w + made[j].w) / 2f);
                made.RemoveAt(j);
                if (j < i) i--;
                j = -1;
            }
        foreach (var (c, w) in made)
        {
            tunnels.Add(c); tunnelWidths.Add(w);
            foreach (var (d, dw) in made)
                if (!ReferenceEquals(c, d) && (Into(c[0], c[1], d, dw) || Into(c[c.Length - 2], c[c.Length - 1], d, dw))) branches.Add(c);
        }
        return true;
    }

    // ---- The grey field over a way under a street is no roof on posts (2027-01-02, Anders on the Oslo bridge at 5319,3049:
    // "jag vill inte sticka upp så här takdelar") ----
    // ISSprOM 522 (light grey) is anything one passes under. Between the dotted walls of a way under a street, or between the
    // two edges of a bridge, it is that street or bridge itself, which is built already: no canopy stands on it.
    public readonly List<float[]> deckRoofs = new List<float[]>();
    public readonly Dictionary<float[], float> roofShares = new Dictionary<float[], float>();
    const float RoofOnDeck = 0.35f;     // that share of its outline along bridge or underpass lines

    void DeckRoofs(WorldLayer layer, List<float[]> bridgeSides, List<float[]> tunnelSides)
    {
        if (RunTownFloors.Of(layer) != null) return;
        for (int i = canopies.Count - 1; i >= 0; i--)
        {
            float share = Math.Max(OutlineShare(canopies[i], bridgeSides, tunnelSides), InWayShare(canopies[i]));
            roofShares[canopies[i]] = share;
            if (share < RoofOnDeck) continue;
            deckRoofs.Add(canopies[i]);
            canopies.RemoveAt(i);
        }
        wayCells = layer;
        wayLines = new List<float[]>(bridgeSides);
        wayLines.AddRange(tunnelSides);
    }

    // The bridge and underpass lines as the map draws them (null: not looked at)
    List<float[]> wayLines;
    WorldLayer wayCells;

    // A grey field the map draws without an outline (TvWorldBuilder.CanopyAreas, from the 2 m cells), in metres from a point
    public bool IsDeck(List<(float x, float z)> ring, double atE, double atN)
    {
        if (wayLines == null || ring.Count < 3) return false;
        return DeckShare(ring, atE, atN) >= RoofOnDeck;
    }

    // How much of its outline stands against houses
    public float HouseShare(List<(float x, float z)> ring, double atE, double atN)
    {
        int house = 0, all = 0;
        for (int i = 0; i < ring.Count && wayCells != null; i++)
        {
            var p = ring[i]; var n = ring[(i + 1) % ring.Count];
            float dx = n.x - p.x, dz = n.z - p.z, l = (float)Math.Sqrt(dx * dx + dz * dz);
            for (float s = 0.5f; s < l; s += 1f)
            {
                all++;
                for (int side = -1; side <= 1; side += 2)
                    if ((wayCells.At(atE + p.x + dx * s / l - dz / l * 1.2f * side, atN + p.z + dz * s / l + dx / l * 1.2f * side) & WorldCell.BaseMask) == WorldCell.Building) { house++; break; }
            }
        }
        return all == 0 ? 0f : house / (float)all;
    }

    public float DeckShare(List<(float x, float z)> ring, double atE, double atN)
    {
        var c = new float[ring.Count * 2 + 2];
        for (int i = 0; i <= ring.Count; i++) { var p = ring[i % ring.Count]; c[i * 2] = (float)(p.x + atE); c[i * 2 + 1] = (float)(p.z + atN); }
        // (against a house it is the roof over its entrance, whatever runs under it)
        if (HouseShare(ring, atE, atN) > 0.2f) return 0f;
        // (railway tracks end at its edge and point in under it: a street over the railway. Those of a platform's roof run along it)
        int tracks = 0;
        foreach (WorldLine l in wayCells.lines)
        {
            if (l.kind != WorldLineKind.Railway || l.xy == null || l.xy.Length < 4) continue;
            int n = l.xy.Length;
            if (Under(l.xy[0], l.xy[1], l.xy[2], l.xy[3])) tracks++;
            if (Under(l.xy[n - 2], l.xy[n - 1], l.xy[n - 4], l.xy[n - 3])) tracks++;
        }
        if (tracks >= 2) return 1f;
        bool Under(float x, float z, float fx, float fz)
        {
            float l = Dist(x, z, fx, fz);
            if (l < 0.05f || DistToRing(c, x, z) > 5f) return false;
            for (float o = 1.5f; o <= 6f; o += 1.5f) if (InPolygon(c, x + (x - fx) / l * o, z + (z - fz) / l * o)) return true;
            return false;
        }
        return Math.Max(OutlineShare(c, wayLines, null, 1.7f), InWayShare(c));
    }

    // How much of an outline runs along (within off metres) any of the lines
    public static float OutlineShare(float[] ring, List<float[]> a, List<float[]> b, float off = 1.2f)
    {
        float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
        for (int q = 0; q + 1 < ring.Length; q += 2) { x0 = Math.Min(x0, ring[q]); x1 = Math.Max(x1, ring[q]); z0 = Math.Min(z0, ring[q + 1]); z1 = Math.Max(z1, ring[q + 1]); }
        var near = new List<float[]>();
        foreach (List<float[]> set in new[] { a, b })
            foreach (float[] c in set ?? new List<float[]>())
                for (int q = 0; q + 3 < c.Length; q += 2)
                    if (Math.Max(c[q], c[q + 2]) > x0 - 2f && Math.Min(c[q], c[q + 2]) < x1 + 2f && Math.Max(c[q + 1], c[q + 3]) > z0 - 2f && Math.Min(c[q + 1], c[q + 3]) < z1 + 2f)
                        near.Add(new[] { c[q], c[q + 1], c[q + 2], c[q + 3] });
        if (near.Count == 0) return 0f;
        int on = 0, all = 0;
        for (int q = 0; q + 3 < ring.Length; q += 2)
        {
            float l = Dist(ring[q], ring[q + 1], ring[q + 2], ring[q + 3]);
            int parts = Math.Max(1, (int)Math.Round(l / 0.5f));
            if (l < 0.1f) continue;
            for (int p = 0; p < parts; p++)
            {
                float t = (p + 0.5f) / parts, x = ring[q] + (ring[q + 2] - ring[q]) * t, z = ring[q + 1] + (ring[q + 3] - ring[q + 1]) * t;
                all++;
                foreach (float[] s in near) if (ToSegment(x, z, s) < off) { on++; break; }
            }
        }
        return all == 0 ? 0f : on / (float)all;
    }

    // How much of it lies in the strip of a way under a street
    public float InWayShare(float[] ring)
    {
        float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
        for (int q = 0; q + 1 < ring.Length; q += 2) { x0 = Math.Min(x0, ring[q]); x1 = Math.Max(x1, ring[q]); z0 = Math.Min(z0, ring[q + 1]); z1 = Math.Max(z1, ring[q + 1]); }
        var near = new List<(float[] s, float half)>();
        for (int i = 0; i < tunnels.Count; i++)
            if (i < tunnelWidths.Count && tunnelWidths[i] > LoneWidth)
                for (int q = 0; q + 3 < tunnels[i].Length; q += 2)
                {
                    float[] c = tunnels[i];
                    float h = tunnelWidths[i] / 2f;
                    if (Math.Max(c[q], c[q + 2]) > x0 - h && Math.Min(c[q], c[q + 2]) < x1 + h && Math.Max(c[q + 1], c[q + 3]) > z0 - h && Math.Min(c[q + 1], c[q + 3]) < z1 + h)
                        near.Add((new[] { c[q], c[q + 1], c[q + 2], c[q + 3] }, h));
                }
        if (near.Count == 0) return 0f;
        int on = 0, all = 0;
        for (float x = x0 + 0.5f; x < x1; x += 1f)
            for (float z = z0 + 0.5f; z < z1; z += 1f)
            {
                if (!InPolygon(ring, x, z)) continue;
                all++;
                foreach (var (s, h) in near) if (ToSegment(x, z, s) < h) { on++; break; }
            }
        return all == 0 ? 0f : on / (float)all;
    }

    static float ToSegment(float x, float z, float[] s)
    {
        float dx = s[2] - s[0], dz = s[3] - s[1], l = dx * dx + dz * dz, t = l < 1e-6f ? 0f : Math.Max(0f, Math.Min(1f, ((x - s[0]) * dx + (z - s[1]) * dz) / l));
        return Dist(x, z, s[0] + dx * t, s[1] + dz * t);
    }

    // ---- A way under a street drawn as one dashed line all the way round (Oslo 4802,2803: a road runs in under the street
    // and on into the mountain) ----
    // Where a bridge line lies along a side of it that side is open; the rest are its walls: a hall like those drawn as a
    // ring of arcs (UnderpassRings), under the street. Without a bridge line it stays what it was.
    List<(float[] xy, float w, int flags)> DashedRooms(WorldLayer layer, List<(float[] xy, float w, int flags)> ways)
    {
        if (layer?.lines == null || RunTownFloors.Of(layer) != null) return ways;
        for (int i = tunnels.Count - 1; i >= 0; i--)
        {
            float[] c = tunnels[i];
            int n = c.Length;
            if (n < 8 || Dist(c[0], c[1], c[n - 2], c[n - 1]) > 0.6f) continue;
            double area = 0, sx = 0, sz = 0;
            for (int q = 0; q + 3 < n; q += 2)
            {
                double x = c[q] - c[0], z = c[q + 1] - c[1], x2 = c[q + 2] - c[0], z2 = c[q + 3] - c[1], cr = x * z2 - x2 * z;
                area += cr; sx += (x + x2) * cr; sz += (z + z2) * cr;
            }
            if (Math.Abs(area) < 2 * 20.0 || Math.Abs(area) > 2 * 2500.0) continue;
            // Each side of it with a bridge line along most of it is open
            var open = new bool[n / 2 - 1];
            int opens = 0;
            var mouthsOf = new List<int>();
            for (int s = 0; s < open.Length; s++)
            {
                float l = Dist(c[2 * s], c[2 * s + 1], c[2 * s + 2], c[2 * s + 3]);
                if (l < 2f) continue;
                for (int b = 0; b < bridges.Count; b++)
                    if (AcrossEnd(bridges[b], c[2 * s], c[2 * s + 1], c[2 * s + 2], c[2 * s + 3]) > 0.7f) { open[s] = true; if (!mouthsOf.Contains(b)) mouthsOf.Add(b); }
                if (open[s]) opens++;
            }
            if (opens == 0 || opens == open.Length) continue;
            var hall = new Hall { cx = c[0] + (float)(sx / (3 * area)), cz = c[1] + (float)(sz / (3 * area)), underStreet = true };
            // (from just after an open side, so a wall is never cut where the line happens to start)
            int first = Array.FindIndex(open, o => o);
            var ring = new List<float>();
            List<float> wall = null;
            for (int k = 1; k <= open.Length; k++)
            {
                int s = (first + k) % open.Length;
                float ax = c[2 * s], az = c[2 * s + 1], bx = c[2 * s + 2], bz = c[2 * s + 3];
                ring.Add(ax); ring.Add(az);
                if (!open[s])
                {
                    if (wall == null) wall = new List<float> { ax, az };
                    wall.Add(bx); wall.Add(bz);
                    continue;
                }
                if (wall != null) hall.walls.Add(wall.ToArray());
                wall = null;
            }
            ring.Add(ring[0]); ring.Add(ring[1]);
            hall.ring = ring.ToArray();
            int index = halls.Count;
            for (int s = 0; s < open.Length; s++)
            {
                if (!open[s]) continue;
                float ax = c[2 * s], az = c[2 * s + 1], dx = c[2 * s + 2] - ax, dz = c[2 * s + 3] - az, l = Dist(0f, 0f, dx, dz);
                float ox = -dz / l, oz = dx / l, mx = ax + dx / 2f, mz = az + dz / 2f;
                if (InPolygon(hall.ring, mx + ox * 0.5f, mz + oz * 0.5f)) { ox = -ox; oz = -oz; }
                hall.gaps.Add(new[] { mx, mz, l, ox, oz });
                if (ways == null) ways = new List<(float[], float, int)>();
                ways.Add((new[] { mx - ox * 0.6f, mz - oz * 0.6f, mx + ox * 0.6f, mz + oz * 0.6f }, Math.Max(2.4f, l), TunnelHallGap | (index << 8)));
            }
            halls.Add(hall);
            tunnels.RemoveAt(i);
            mouthsOf.Sort();
            for (int k = mouthsOf.Count - 1; k >= 0; k--) { Silence(layer, bridges[mouthsOf[k]], WorldLineKind.None); mouthLines.Add(bridges[mouthsOf[k]]); bridges.RemoveAt(mouthsOf[k]); }
            layer.loneLines = true;
        }
        return ways;
    }

    // The world layer's own copy of a bridge line becomes another kind of line
    static void Silence(WorldLayer layer, float[] c, WorldLineKind kind)
    {
        foreach (WorldLine l in layer.lines)
            if (l.kind == WorldLineKind.Bridge && l.xy != null && l.xy.Length >= 4 && SameLine(c, l.xy) != 0) l.kind = kind;
    }

    // Both its ends at the side of a bridge, a wall or another dotted line, which run on across it
    static bool Abutment(WorldLayer layer, float[] c, List<float[]> bridgeSides, List<float[]> tunnelSides)
    {
        int n = c.Length;
        float len = Dist(c[0], c[1], c[n - 2], c[n - 1]);
        if (len < 1.5f || Length(c) > len * 1.15f) return false;
        float ux = (c[n - 2] - c[0]) / len, uz = (c[n - 1] - c[1]) / len;
        bool Meets(float[] s, float x, float z)
        {
            if (ReferenceEquals(s, c) || s.Length < 4) return false;
            for (int q = 0; q + 3 < s.Length; q += 2)
            {
                float dx = s[q + 2] - s[q], dz = s[q + 3] - s[q + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
                if (l < 0.3f || Math.Abs(dx * ux + dz * uz) > 0.75f * l) continue;
                if (DistToSeg(x, z, s[q], s[q + 1], s[q + 2], s[q + 3]) < MeetsSide) return true;
            }
            return false;
        }
        bool End(float x, float z)
        {
            foreach (float[] s in bridgeSides) if (Meets(s, x, z)) return true;
            foreach (float[] s in tunnelSides) if (Meets(s, x, z)) return true;
            foreach (WorldLine l in layer.lines)
                if (l.xy != null && (l.kind == WorldLineKind.HighWall || l.kind == WorldLineKind.Wall)
                    && x > l.minE - MeetsSide && x < l.maxE + MeetsSide && z > l.minN - MeetsSide && z < l.maxN + MeetsSide && Meets(l.xy, x, z)) return true;
            return false;
        }
        return End(c[0], c[1]) && End(c[n - 2], c[n - 1]);
    }

    // Across the end of a tunnel
    bool AcrossMouth(float[] c)
    {
        for (int i = 0; i < tunnels.Count; i++)
        {
            float[] t = tunnels[i];
            if (t.Length < 4 || Length(t) < 1.5f) continue;
            EndWays(t, out float ax, out float az, out float bx, out float bz);
            for (int e = 0; e < 2; e++)
            {
                float x = t[e == 0 ? 0 : t.Length - 2], z = t[e == 0 ? 1 : t.Length - 1], ux = e == 0 ? ax : bx, uz = e == 0 ? az : bz;
                for (int q = 0; q + 3 < c.Length; q += 2)
                {
                    float dx = c[q + 2] - c[q], dz = c[q + 3] - c[q + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (l < 0.3f || Math.Abs(dx * ux + dz * uz) > 0.7f * l) continue;
                    if (DistToSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3]) < AtMouth) return true;
                }
            }
        }
        return false;
    }

    // Along a street or a square on at least one side: its parapet. A line with land or water on both sides is a small
    // footbridge drawn as one line.
    static bool AlongPaving(WorldLayer layer, float[] c)
    {
        int all = 0, left = 0, right = 0;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float dx = c[q + 2] - c[q], dz = c[q + 3] - c[q + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (l < 0.05f) continue;
            dx /= l; dz /= l;
            int steps = Math.Max(1, (int)(l / 1f));
            for (int s = 0; s < steps; s++)
            {
                float x = c[q] + dx * l * (s + 0.5f) / steps, z = c[q + 1] + dz * l * (s + 0.5f) / steps;
                all++;
                bool Paved(float o) => (layer.At(x - dz * o, z + dx * o) & WorldCell.BaseMask) == WorldCell.Paved;
                if (Paved(2f) || Paved(3.2f)) left++;
                if (Paved(-2f) || Paved(-3.2f)) right++;
            }
        }
        return all > 0 && Math.Max(left, right) >= 0.6f * all;
    }
}
