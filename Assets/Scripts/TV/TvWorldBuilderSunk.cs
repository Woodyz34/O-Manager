using System;
using System.Collections.Generic;
using MapImport;

// Underpasses under a flat railway or road, and the railway itself (2026-11-28, Anders: "gör det som en riktig
// järnväg ... det ska vara en tunnel under järnvägen som man kan springa igenom ... sänka ner vägen lite innan och
// lite efter snyggt ... järnvägen är helt platt").
//  - A sunk tunnel (TunnelPlan.sunk: a forest map's underpass, TvUnderpasses, or a town's tunnel with a railway over
//    it): the railway or road above keeps its own height, flat across a concrete deck; the way under it is dug down
//    to the deck's height less TunnelRoof, and runs back up to the land along the way on both sides between concrete
//    walls. The run-yourself runner has the same two levels as in a town's tunnel (TvWorld.tunnels): in the tunnel
//    below, or up on the deck.
//  - A railway: a ballast bed with sleepers and two steel rails on it, all along the line, on the deck too.
public partial class TvWorldBuilder
{
    const float WallOff = 0.45f;        // the middle of a sunk tunnel's walls from the edge of its way
    const float WallHalf = 0.45f;       // half a wall's thickness

    // How long the ramp out of a mouth is: about 1 in 9 down from the land to the floor, but no longer than the way
    // the map leaves open (RampOut: up the map's stairs, or to a house or wall), steeper then
    float RampLength(TunnelPlan p, float[] ramp)
    {
        float drop = Plain(ramp[0], ramp[1]) - p.FloorAt(0f);
        float open = 0f;
        for (int q = 0; q + 3 < ramp.Length; q += 2)
            open += (float)Math.Sqrt((ramp[q + 2] - ramp[q]) * (ramp[q + 2] - ramp[q]) + (ramp[q + 3] - ramp[q + 1]) * (ramp[q + 3] - ramp[q + 1]));
        return Math.Max(Math.Min(2f, open), Math.Min(open, Math.Max(8f, Math.Min(TvUnderpasses.RampReach - 3f, drop * 9f))));
    }

    // The point at s metres along a polyline, and its left normal
    static void AtAlong(float[] c, float s, out float x, out float z, out float nx, out float nz)
    {
        float done = 0f;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float dx = c[q + 2] - c[q], dz = c[q + 3] - c[q + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-4f) continue;
            if (done + l >= s || q + 4 >= c.Length)
            {
                float f = Math.Max(0f, Math.Min(1f, (s - done) / l));
                x = c[q] + dx * f;
                z = c[q + 1] + dz * f;
                nx = -dz / l;
                nz = dx / l;
                return;
            }
            done += l;
        }
        x = c[0]; z = c[1]; nx = 0f; nz = 1f;
    }

    // The ramp's way level at s metres out from the mouth (the land's own height, without the piece's bumps)
    float RampLevel(TunnelPlan p, float[] ramp, float s, float rampLen, float x, float z)
    {
        float land = Plain(x, z), floor = p.FloorAt(0f);
        if (land <= floor) return land;
        return floor + (land - floor) * Sm(0f, rampLen, s);
    }

    // How far out from the mouth the ramp's walls reach: while the way is dug more than 0.4 m into the land
    float WallReach(TunnelPlan p, float[] ramp, float rampLen)
    {
        for (float s = 0f; s <= rampLen; s += 0.5f)
        {
            AtAlong(ramp, s, out float x, out float z, out _, out _);
            if (Plain(x, z) - RampLevel(p, ramp, s, rampLen, x, z) < 0.4f) return s;
        }
        return rampLen;
    }

    // Inside the way of a sunk tunnel other than p (pad metres more each side), between its mouths
    bool InOtherSunkWay(TunnelPlan p, float x, float z, float pad)
    {
        foreach (TunnelPlan o in tunnelPlans)
        {
            if (o == p || !o.sunk) continue;
            float dx = x - o.ax, dz = z - o.az, t = dx * o.ux + dz * o.uz, a = Math.Abs(-dx * o.uz + dz * o.ux);
            if (t >= 0f && t <= o.len && a <= o.half + WallOff - pad) return true;
        }
        return false;
    }

    // Each sunk way's floor stays dug where another one's deck and the street over it come near (sunk ways crossing in
    // an underpass hall)
    void SunkFloorsWin()
    {
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (!p.sunk) continue;
            float ex = p.ax + p.ux * p.len, ez = p.az + p.uz * p.len;
            ForNear(p.ax, p.az, ex, ez, p.half + WallOff, (k, d, qx, qz) =>
            {
                float x = k % N - R, z = k / N - R;
                float dx = x - p.ax, dz = z - p.az, raw = dx * p.ux + dz * p.uz, t = p.Along(raw, -dx * p.uz + dz * p.ux);
                // (a slanted mouth: to the straight one too, where the ramp out begins)
                if ((t < 0f || t > p.len) && (!p.Slant || raw < 0f || raw > p.len)) return;
                F[k] = Math.Min(F[k], p.FloorAt(t));
                clear[k] = -1f;
            });
        }
    }

    // The ground in and round a sunk tunnel (TunnelHeights, every corner within reach of its middle line)
    void SunkHeight(TunnelPlan p, int k, float t, float raw, float a, float floor)
    {
        float roof = floor + p.rise;
        bool under = t >= 0f && t <= p.len || p.Slant && raw >= 0f && raw <= p.len;
        if (under && a <= p.half + WallOff)
        {
            // The tunnel's floor (where the land is lower already, a valley under a high bridge, it stays)
            F[k] = Math.Min(F[k], floor);
            clear[k] = -1f;
            AsphaltAt(k, 1f);
            return;
        }
        if (t >= -0.3f && t <= p.len + 0.3f && a <= p.half + 1.6f)
        {
            // Behind its walls, under the deck: up at the deck's top
            F[k] = roof;
            clear[k] = -1f;
            return;
        }
        // The railway or road above flat at the deck's height across it, easing back to the land
        float outside = t < 0f ? -t : t > p.len ? t - p.len : 0f;
        float w = (1f - Sm(0f, 6f, outside)) * (1f - Sm(p.half + 4f, p.half + 14f, a));
        if (w > 0f) F[k] = Lerp(F[k], roof, w);
        if (outside < 1f && a <= p.half + 2.5f) clear[k] = -1f;
    }

    // The ramps out of a sunk tunnel's mouths: the way dug down to the floor at the mouth, back up to the land, with a
    // wall each side as long as it is dug in; beyond the walls a soft bank
    void SunkRamps(TunnelPlan p)
    {
        foreach (float[] ramp in new[] { p.rampA, p.rampB })
        {
            if (ramp == null || ramp.Length < 4) continue;
            float rampLen = RampLength(p, ramp), wallTo = WallReach(p, ramp, rampLen), hw = p.half;
            float done = 0f;
            for (int q = 0; q + 3 < ramp.Length && done < rampLen; q += 2)
            {
                float ax = ramp[q], az = ramp[q + 1], bx = ramp[q + 2], bz = ramp[q + 3];
                float l = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (l < 1e-4f) continue;
                float s0 = done;
                ForNear(ax, az, bx, bz, hw + WallOff + 3f, (k, d, qx, qz) =>
                {
                    float s = s0 + (float)Math.Sqrt((qx - ax) * (qx - ax) + (qz - az) * (qz - az));
                    if (s > rampLen) return;
                    float level = RampLevel(p, ramp, s, rampLen, qx, qz);
                    if (d <= hw + WallOff)
                    {
                        F[k] = Math.Min(F[k], level);
                        clear[k] = Math.Min(clear[k], d - hw);
                        // The floor of the cut paved right up to its walls (no strip of grass along their feet)
                        if (s <= wallTo) AsphaltAt(k, 1f);
                        return;
                    }
                    // A wall holds the land beside the way here
                    if (s <= wallTo)
                    {
                        if (d <= hw + WallOff + 1f) clear[k] = -1f;
                        return;
                    }
                    F[k] = Math.Min(F[k], Lerp(level, F[k], Sm(hw + WallOff, hw + WallOff + 2.5f, d)));
                });
                done += l;
            }
        }
    }

    // On the way dug down to a sunk tunnel, or within pad metres of it: the tunnel and both ramps as far as they are
    // dug (2026-12-06, Anders: run through where one should; a street lamp and a tree stood on the way under)
    bool OnSunkWay(float x, float z, float pad)
    {
        if (HallAt(x, z, pad) != null) return true;
        if (tunnelPlans == null) return false;
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (!p.sunk) continue;
            float reach = p.half + WallOff + WallHalf + pad;
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o), a = Math.Abs(o);
            if (t >= -pad && t <= p.len + pad && a <= reach) return true;
            foreach (float[] ramp in new[] { p.rampA, p.rampB })
            {
                if (ramp == null || ramp.Length < 4) continue;
                float rampLen = RampLength(p, ramp), done = 0f;
                for (int q = 0; q + 3 < ramp.Length && done < rampLen + pad; q += 2)
                {
                    float l = (float)Math.Sqrt((ramp[q + 2] - ramp[q]) * (ramp[q + 2] - ramp[q]) + (ramp[q + 3] - ramp[q + 1]) * (ramp[q + 3] - ramp[q + 1]));
                    if (DistSeg(x, z, ramp[q], ramp[q + 1], ramp[q + 2], ramp[q + 3], out float qx, out float qz) <= reach)
                    {
                        float s = done + (float)Math.Sqrt((qx - ramp[q]) * (qx - ramp[q]) + (qz - ramp[q + 1]) * (qz - ramp[q + 1]));
                        if (s <= rampLen + pad) return true;
                    }
                    done += l;
                }
            }
        }
        return false;
    }

    // In a tunnel or on its way out, where a bridge runs over its mouth: the floor is walked on there, it is not let
    // down out of sight under the deck (2026-12-12, Tranås 1334,3024: a trench 1.6 m deep across the way at each mouth)
    bool OnTunnelWay(float x, float z) => tunnelPlans != null && tunnelPlans.Count > 0 && (InTunnel(x, z, 1f) != null || OnSunkWay(x, z, 0f));

    // The lines of a sunk tunnel's walls, each as points x, z (the piece's metres): its two sides through the tunnel,
    // and on each ramp its two sides out to where the walls end. ramp: -1 the tunnel itself, 0 ramp A, 1 ramp B.
    List<(int ramp, float side, List<float[]> pts)> SunkWallLines(TunnelPlan p)
    {
        var all = new List<(int, float, List<float[]>)>();
        foreach (float side in new[] { -1f, 1f })
        {
            float o = (p.half + WallOff) * side, nx = -p.uz, nz = p.ux;
            // Broken where another sunk way crosses it (an underpass hall's ways, TvTown.UnderpassRings)
            var pts = new List<float[]>();
            float first = p.Slant ? p.SideFrom(o) : 0f, last = p.Slant ? p.SideTo(o) : p.len;
            for (float t = first; ; t = Math.Min(last, t + 0.5f))
            {
                float x = p.ax + p.ux * t + nx * o, z = p.az + p.uz * t + nz * o;
                if (InOtherSunkWay(p, x, z, WallHalf))
                {
                    if (pts.Count >= 2) all.Add((-1, side, pts));
                    pts = new List<float[]>();
                }
                else if (pts.Count < 2) pts.Add(new[] { x, z, t });
                else pts[1] = new[] { x, z, t };
                if (t >= last) break;
            }
            if (pts.Count >= 2) all.Add((-1, side, pts));
        }
        for (int r = 0; r < 2; r++)
        {
            float[] ramp = r == 0 ? p.rampA : p.rampB;
            if (ramp == null || ramp.Length < 4) continue;
            float rampLen = RampLength(p, ramp), wallTo = WallReach(p, ramp, rampLen);
            if (wallTo < 0.5f) continue;
            foreach (float side in new[] { -1f, 1f })
            {
                var pts = new List<float[]>();
                // A slanted mouth: from where this side of the tunnel ends (the ramp's left is the tunnel's right at mouth a)
                float begin = 0f;
                if (p.Slant)
                {
                    float o = (p.half + WallOff) * side * (r == 0 ? -1f : 1f), past = r == 0 ? -p.SideFrom(o) : p.SideTo(o) - p.len;
                    if (past > 0f) begin = Math.Min(past, wallTo - 0.1f);
                    else
                    {
                        float at = r == 0 ? p.SideFrom(o) : p.SideTo(o);
                        pts.Add(new[] { p.ax + p.ux * at - p.uz * o, p.az + p.uz * at + p.ux * o, 0f });
                    }
                }
                for (float s = begin; s <= wallTo + 0.01f; s += 1f)
                {
                    float ss = Math.Min(s, wallTo);
                    AtAlong(ramp, ss, out float x, out float z, out float nx, out float nz);
                    pts.Add(new[] { x + nx * (p.half + WallOff) * side, z + nz * (p.half + WallOff) * side, ss });
                    if (ss >= wallTo) break;
                }
                if (pts.Count >= 2) all.Add((r, side, Simplified(pts, 0.04f)));
            }
        }
        return all;
    }

    // The points of a line that it bends at (Douglas-Peucker, tol metres), so a wall is a few long straight stretches
    static List<float[]> Simplified(List<float[]> pts, float tol)
    {
        if (pts.Count <= 2) return pts;
        var keep = new bool[pts.Count];
        keep[0] = keep[pts.Count - 1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            float ax = pts[a][0], az = pts[a][1], dx = pts[b][0] - ax, dz = pts[b][1] - az, l = (float)Math.Sqrt(dx * dx + dz * dz);
            int far = -1;
            float worst = tol;
            for (int i = a + 1; i < b; i++)
            {
                float d = l < 1e-4f ? (float)Math.Sqrt((pts[i][0] - ax) * (pts[i][0] - ax) + (pts[i][1] - az) * (pts[i][1] - az))
                    : Math.Abs((pts[i][0] - ax) * dz - (pts[i][1] - az) * dx) / l;
                if (d > worst) { worst = d; far = i; }
            }
            if (far < 0) continue;
            keep[far] = true;
            stack.Push((a, far));
            stack.Push((far, b));
        }
        var outPts = new List<float[]>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) outPts.Add(pts[i]);
        return outPts;
    }

    // The ground cut along a sunk tunnel's walls (TvWorldBuilderSteps): each side level right up to the wall
    void SunkSteps(ref int id)
    {
        if (tunnelPlans == null) return;
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (!p.sunk) continue;
            foreach (var w in SunkWallLines(p))
            {
                id++;
                for (int i = 0; i + 1 < w.pts.Count; i++)
                    AddStep(w.pts[i][0], w.pts[i][1], w.pts[i + 1][0], w.pts[i + 1][1], id, true, 0, true, i > 0, i + 2 < w.pts.Count);
            }
        }
    }

    // The concrete of a sunk tunnel: its deck with the railway's ballast (or the road's asphalt) on top and a parapet
    // along each edge, its walls through the tunnel and along the ramps. Each piece builds what stands on its own square.
    void SunkStructures(TunnelPlan p, TvColor concrete)
    {
        if (townBuiltMesh == null) townBuiltMesh = new TvMesh { name = input.town != null ? "Town bridges" : "Bridges" };
        float roof = p.FloorAt(0f) + p.rise;
        TvColor top = p.overRail ? Ballast : Asphalt, dark = TvColor.Hex("#3b3936"), rail = TvColor.Hex("#2a2b2d");
        float W = p.half + 1.4f, yaw = (float)Math.Atan2(-p.uz, p.ux);
        // The deck, in pieces along the tunnel
        // (a bent one's reaches out to the corner of the next stretch's)
        float from = p.joinA ? -1.4f * Math.Abs(p.turnA) : -0.3f, to = p.len + (p.joinB ? 1.4f * Math.Abs(p.turnB) : 0.3f);
        int parts = Math.Max(1, (int)Math.Ceiling((to - from) / 1.5f));
        float pl = (to - from) / parts;
        if (p.Slant) SlantSlab(p, W, concrete, dark, top);
        for (int i = 0; i < parts && !p.Slant; i++)
        {
            float t = from + pl * (i + 0.5f), x = p.ax + p.ux * t, z = p.az + p.uz * t;
            if (!Inside(x, z, 0f)) continue;
            var b = new TvShapeBuilder(random);
            b.Box(-pl / 2f - 0.01f, -0.6f, -W, pl / 2f + 0.01f, 0f, W, concrete.Shade(0.92f));
            // (the street's own paving on it, with its grain: it was a smooth plate in the street; 2027-01-02, Oslo at 4892,2781)
            if (!p.overRail && input.town != null)
            {
                (float, float, float) On(float s, float o) => (p.ax + p.ux * s - p.uz * o, roof + 0.07f, p.az + p.uz * s + p.ux * o);
                int across = Math.Max(1, (int)Math.Round(2f * W / 1.5f));
                for (int k = 0; k < across; k++)
                {
                    float o0 = -W + 2f * W * k / across, o1 = -W + 2f * W * (k + 1) / across, s0 = t - pl / 2f, s1 = t + pl / 2f;
                    roofTops.Add(On(s0, o0)); roofTops.Add(On(s1, o0)); roofTops.Add(On(s1, o1));
                    roofTops.Add(On(s0, o0)); roofTops.Add(On(s1, o1)); roofTops.Add(On(s0, o1));
                }
            }
            b.Box(-pl / 2f - 0.01f, 0f, -W + 0.3f, pl / 2f + 0.01f, 0.05f, W - 0.3f, top);
            b.Box(-pl / 2f, -0.65f, -p.half, pl / 2f, -0.6f, p.half, dark);
            townBuiltMesh.Add(b.Done(), x, roof, z, 1f, 1f, 1f, yaw);
        }
        // A parapet with a railing along each edge of the deck, over the mouths
        foreach (float tEnd in new[] { -0.15f, p.len + 0.15f })
        {
            // An underpass hall's entrance opens into the hall at mouth A: its roof runs on there, no parapet
            if (p.hallGap && tEnd < 0f) continue;
            if (tEnd < 0f ? p.joinA : p.joinB) continue;
            float x = p.ax + p.ux * tEnd, z = p.az + p.uz * tEnd;
            if (!Inside(x, z, 0f)) continue;
            var b = new TvShapeBuilder(random);
            // (along the mouth, at its slant)
            float lean = tEnd < 0f ? p.skewA : p.skewB, long1 = W * (float)Math.Sqrt(1f + lean * lean);
            b.Box(-0.15f, -0.9f, -long1, 0.15f, 0.55f, long1, concrete);
            for (float o = -long1 + 0.1f; o <= long1 - 0.05f; o += 1.6f) b.Box(-0.03f, 0.55f, o - 0.03f, 0.03f, 1.15f, o + 0.03f, rail);
            b.Box(-0.04f, 1.1f, -long1, 0.04f, 1.18f, long1, rail);
            townBuiltMesh.Add(b.Done(), x, roof, z, 1f, 1f, 1f, yaw + (float)Math.Atan(lean));
            float bw = W, lx = p.ux * lean * bw, lz = p.uz * lean * bw;
            world.AddBlock(x + p.uz * bw - lx, z - p.ux * bw - lz, x - p.uz * bw + lx, z + p.ux * bw + lz, 0.15f, roof - 0.9f, roof - 0.9f, roof + 1.18f, roof + 1.18f);
        }
        // The walls: through the tunnel up under the deck; along the ramps up to a little over the land behind them
        foreach (var w in SunkWallLines(p))
        {
            var run = new List<float[]>();
            float[] ramp = w.ramp == 0 ? p.rampA : w.ramp == 1 ? p.rampB : null;
            float rampLen = ramp != null ? RampLength(p, ramp) : 0f;
            for (int i = 0; i < w.pts.Count; i++)
            {
                float x = w.pts[i][0], z = w.pts[i][1], s = w.pts[i][2];
                float topY, foot;
                if (ramp == null)
                {
                    topY = roof - 0.6f;
                    foot = p.FloorAt(s) - 0.4f;
                }
                else
                {
                    AtAlong(ramp, s, out float cx, out float cz, out float nx, out float nz);
                    float sx = Math.Sign((x - cx) * nx + (z - cz) * nz);
                    // The land behind the wall (the ground there, beyond the piece the map's own height)
                    float bx = x + nx * sx * (WallHalf + 1.2f), bz = z + nz * sx * (WallHalf + 1.2f);
                    float land = Math.Max(H(bx, bz), Plain(bx, bz));
                    if (s < 1.5f) land = Math.Max(land, roof);
                    topY = land + 0.25f;
                    foot = RampLevel(p, ramp, s, rampLen, cx, cz) - 0.4f;
                }
                run.Add(new[] { x, z, topY, foot });
            }
            // Only the stretches that stand on this piece's square
            var mine = new List<float[]>();
            for (int i = 0; i + 1 < run.Count; i++)
            {
                bool own = Inside((run[i][0] + run[i + 1][0]) / 2f, (run[i][1] + run[i + 1][1]) / 2f, 0f);
                if (own)
                {
                    if (mine.Count == 0) mine.Add(run[i]);
                    mine.Add(run[i + 1]);
                }
                else
                {
                    WallRun(townBuiltMesh, mine, WallHalf, concrete);
                    mine.Clear();
                }
            }
            WallRun(townBuiltMesh, mine, WallHalf, concrete);
        }
    }

    // A point on a sunk tunnel's deck (pad metres more each side): the deck's top there, else NaN
    float DeckTop(float x, float z, float pad)
    {
        if (tunnelPlans == null) return float.NaN;
        foreach (TunnelPlan p in tunnelPlans)
        {
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o), a = Math.Abs(o);
            if (t >= -0.3f && t <= p.len + 0.3f && a <= p.half + 1.4f + pad) return p.FloorAt(t) + p.rise;
        }
        return float.NaN;
    }

    // The height a railway lies at: its deck over a tunnel or a bridge, else the ground
    float RailY(float x, float z)
    {
        // Over an underpass hall: on its roof, the street
        HallPlan hall = HallAt(x, z, 0f);
        if (hall != null) return HallTop(hall, x, z);
        // (over a tunnel through a hill: on the land over it, not down on its floor; 2027-01-02, Oslo: the tracks ended at it)
        float y = StandH(x, z);
        float deck = DeckTop(x, z, 0.6f);
        if (!float.IsNaN(deck)) return Math.Max(y, deck);
        float bd = BridgeDeckAt(x, z);
        return float.IsNaN(bd) ? y : Math.Max(y, bd);
    }

    bool sunkAny;

    // A ground corner a line's colour does not reach: under a sunk tunnel's deck, the railway (rail) and every way
    // running across the tunnel (the one above); the way through it runs along it and keeps its colour
    bool OverSunk(float x, float z, bool rail, float sx, float sz)
    {
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (!p.sunk) continue;
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o), a = Math.Abs(o);
            if (t < -0.4f || t > p.len + 0.4f || a > p.half + 1.6f) continue;
            if (rail) return true;
            float sl = (float)Math.Sqrt(sx * sx + sz * sz);
            return sl < 1e-4f || Math.Abs((sx * p.ux + sz * p.uz) / sl) < 0.5f;
        }
        return false;
    }

    // ---- The railway: ballast, sleepers and two rails ----

    static readonly TvColor RailSteel = TvColor.Hex("#5d5853"), RailTop = TvColor.Hex("#a9a8a4"), SleeperC = TvColor.Hex("#6d675e"),
        BallastLight = TvColor.Hex("#8d877e");

    void Railways()
    {
        if (lines == null) return;
        foreach (var line in lines)
        {
            bool tram = line.kind == WorldLineKind.Tram;
            if (line.kind != WorldLineKind.Railway && !tram) continue;
            float[] c = line.xz;
            // Points every metre along the whole line (the same in every piece), with their heights
            var px = new List<float>();
            var pz = new List<float>();
            var ps = new List<float>();
            float done = 0f;
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float dx = c[q + 2] - c[q], dz = c[q + 3] - c[q + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
                if (l < 1e-4f) continue;
                int n = Math.Max(1, (int)Math.Ceiling(l));
                for (int i = px.Count == 0 ? 0 : 1; i <= n; i++)
                {
                    px.Add(c[q] + dx * i / n);
                    pz.Add(c[q + 1] + dz * i / n);
                    ps.Add(done + l * i / n);
                }
                done += l;
            }
            int m = px.Count;
            if (m < 2) continue;
            var y = new float[m];
            var nxs = new float[m];
            var nzs = new float[m];
            for (int i = 0; i < m; i++)
            {
                int a = Math.Max(0, i - 1), b = Math.Min(m - 1, i + 1);
                float dx = px[b] - px[a], dz = pz[b] - pz[a], l = Math.Max(1e-4f, (float)Math.Sqrt(dx * dx + dz * dz));
                nxs[i] = -dz / l;
                nzs[i] = dx / l;
                bool near = px[i] > -R - 3f && px[i] < R + 3f && pz[i] > -R - 3f && pz[i] < R + 3f;
                if (!near) continue;
                // The bed is level across: its middle a little over the highest of the ground under it
                float h = RailY(px[i], pz[i]);
                // A tram's rails lie in the street, flush with it
                if (tram) { y[i] = h; continue; }
                h = Math.Max(h, Math.Max(RailY(px[i] + nxs[i] * 1.2f, pz[i] + nzs[i] * 1.2f), RailY(px[i] - nxs[i] * 1.2f, pz[i] - nzs[i] * 1.2f)) - 0.1f);
                y[i] = h;
            }
            // Smoothed along the line (no bump at every ground corner)
            var ys = (float[])y.Clone();
            for (int i = 1; i + 1 < m; i++) ys[i] = (y[i - 1] + 2f * y[i] + y[i + 1]) / 4f;
            const float Bed = 0.3f, TopHalf = 1.6f, FootHalf = 2.4f;
            for (int i = 0; i + 1 < m; i++)
            {
                float mx = (px[i] + px[i + 1]) / 2f, mz = (pz[i] + pz[i + 1]) / 2f;
                if (!Inside(mx, mz, 0f)) continue;
                if (tram)
                {
                    // Only the rails' tops showing, 1.435 m apart, no bed or sleepers
                    foreach (float side in new[] { -0.75f, 0.75f })
                    {
                        float r0x = px[i] + nxs[i] * side, r0z = pz[i] + nzs[i] * side, r1x = px[i + 1] + nxs[i + 1] * side, r1z = pz[i + 1] + nzs[i + 1] * side;
                        RailBar(r0x, ys[i] - 0.13f, r0z, r1x, ys[i + 1] - 0.13f, r1z);
                    }
                    continue;
                }
                // The ballast bed: a low ridge with sloping sides down to the ground
                float[] off = { -FootHalf, -TopHalf, TopHalf, FootHalf };
                for (int e = 0; e < 3; e++)
                {
                    float o0 = off[e], o1 = off[e + 1];
                    float Y(int j, float o)
                    {
                        if (Math.Abs(o) < FootHalf - 0.01f) return ys[j] + Bed;
                        return Math.Min(ys[j] + Bed - 0.05f, RailY(px[j] + nxs[j] * o, pz[j] + nzs[j] * o) - 0.05f);
                    }
                    float ax0 = px[i] + nxs[i] * o0, az0 = pz[i] + nzs[i] * o0, ax1 = px[i] + nxs[i] * o1, az1 = pz[i] + nzs[i] * o1;
                    float bx0 = px[i + 1] + nxs[i + 1] * o0, bz0 = pz[i + 1] + nzs[i + 1] * o0, bx1 = px[i + 1] + nxs[i + 1] * o1, bz1 = pz[i + 1] + nzs[i + 1] * o1;
                    float a0y = Y(i, o0), a1y = Y(i, o1), b0y = Y(i + 1, o0), b1y = Y(i + 1, o1);
                    // Its normal: across the slope of this band
                    float ux = ax1 - ax0, uy = a1y - a0y, uz = az1 - az0, vx = bx0 - ax0, vy = b0y - a0y, vz = bz0 - az0;
                    float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                    if (ny < 0f) { nx = -nx; ny = -ny; nz = -nz; }
                    float nl = Math.Max(1e-5f, (float)Math.Sqrt(nx * nx + ny * ny + nz * nz));
                    nx /= nl; ny /= nl; nz /= nl;
                    TvColor col = e == 1 ? Ballast.Lerp(BallastLight, TvRandom.Noise((mx + ox) * 0.7f, (mz + oz) * 0.7f) * 0.5f) : Ballast.Shade(0.9f);
                    int v0 = thingMesh.Vertex(ax0, a0y, az0, nx, ny, nz, col), v1 = thingMesh.Vertex(ax1, a1y, az1, nx, ny, nz, col);
                    int v2 = thingMesh.Vertex(bx1, b1y, bz1, nx, ny, nz, col), v3 = thingMesh.Vertex(bx0, b0y, bz0, nx, ny, nz, col);
                    // Facing up whichever way the line runs
                    float cross = (ax1 - ax0) * (bz0 - az0) - (az1 - az0) * (bx0 - ax0);
                    if (cross < 0f) thingMesh.triangles.AddRange(new[] { v0, v1, v2, v0, v2, v3 });
                    else thingMesh.triangles.AddRange(new[] { v0, v2, v1, v0, v3, v2 });
                }
                // Two rails, 1.435 m apart (inside), on the sleepers
                foreach (float side in new[] { -0.75f, 0.75f })
                {
                    float r0x = px[i] + nxs[i] * side, r0z = pz[i] + nzs[i] * side, r1x = px[i + 1] + nxs[i + 1] * side, r1z = pz[i + 1] + nzs[i + 1] * side;
                    float h0 = ys[i] + Bed + 0.16f, h1 = ys[i + 1] + Bed + 0.16f;
                    RailBar(r0x, h0, r0z, r1x, h1, r1z);
                }
            }
            // Sleepers every 0.65 m along the line, wherever their middle is on this piece
            if (tram) continue;
            int at = 0;
            for (float s = 0.3f; s < done; s += 0.65f)
            {
                while (at + 2 < m && ps[at + 1] < s) at++;
                float f = Math.Max(0f, Math.Min(1f, (s - ps[at]) / Math.Max(1e-4f, ps[at + 1] - ps[at])));
                float x = px[at] + (px[at + 1] - px[at]) * f, z = pz[at] + (pz[at + 1] - pz[at]) * f;
                if (!Inside(x, z, 0f)) continue;
                float h = ys[at] + (ys[at + 1] - ys[at]) * f + Bed;
                float yaw = (float)Math.Atan2(-nzs[at], nxs[at]);
                thingMesh.Add(SleeperShape(), x, h, z, 1f, 1f, 1f, yaw, TvRandom.Noise((x + ox) * 3.1f, (z + oz) * 2.7f) * 0.15f + 0.92f);
            }
        }
    }

    TvShape sleeperShape;

    // A concrete sleeper across the track (along x), its top 0.16 m over the bed
    TvShape SleeperShape()
    {
        if (sleeperShape != null) return sleeperShape;
        var b = new TvShapeBuilder(random);
        b.Box(-1.3f, -0.04f, -0.13f, 1.3f, 0.16f, 0.13f, SleeperC);
        // The rail clips
        foreach (float o in new[] { -0.75f, 0.75f })
        {
            b.Box(o - 0.14f, 0.16f, -0.08f, o - 0.06f, 0.2f, 0.08f, RailSteel.Shade(0.8f));
            b.Box(o + 0.06f, 0.16f, -0.08f, o + 0.14f, 0.2f, 0.08f, RailSteel.Shade(0.8f));
        }
        return sleeperShape = b.Done();
    }

    // A rail: a steel bar 0.15 m high with a shiny top, from a to b (y: the foot)
    void RailBar(float ax, float ay, float az, float bx, float by, float bz)
    {
        float dx = bx - ax, dz = bz - az, l = (float)Math.Sqrt(dx * dx + dz * dz);
        if (l < 1e-4f) return;
        float nx = -dz / l * 0.035f, nz = dx / l * 0.035f;
        void Face(float x0, float y0, float z0, float x1, float y1, float z1, float h, float fnx, float fny, float fnz, TvColor col)
        {
            int a = thingMesh.Vertex(x0, y0, z0, fnx, fny, fnz, col), b = thingMesh.Vertex(x1, y1, z1, fnx, fny, fnz, col);
            int c = thingMesh.Vertex(x1, y1 + h, z1, fnx, fny, fnz, col), d = thingMesh.Vertex(x0, y0 + h, z0, fnx, fny, fnz, col);
            thingMesh.triangles.AddRange(new[] { a, b, c, a, c, d, a, c, b, a, d, c });
        }
        // Two sides and the top
        Face(ax + nx, ay, az + nz, bx + nx, by, bz + nz, 0.15f, nx / 0.035f, 0f, nz / 0.035f, RailSteel);
        Face(ax - nx, ay, az - nz, bx - nx, by, bz - nz, 0.15f, -nx / 0.035f, 0f, -nz / 0.035f, RailSteel);
        int t0 = thingMesh.Vertex(ax + nx, ay + 0.15f, az + nz, 0f, 1f, 0f, RailTop), t1 = thingMesh.Vertex(bx + nx, by + 0.15f, bz + nz, 0f, 1f, 0f, RailTop);
        int t2 = thingMesh.Vertex(bx - nx, by + 0.15f, bz - nz, 0f, 1f, 0f, RailTop), t3 = thingMesh.Vertex(ax - nx, ay + 0.15f, az - nz, 0f, 1f, 0f, RailTop);
        thingMesh.triangles.AddRange(new[] { t0, t1, t2, t0, t2, t3, t0, t2, t1, t0, t3, t2 });
    }
}
