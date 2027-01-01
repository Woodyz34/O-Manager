using System;
using System.Collections.Generic;
using MapImport;

// The ground and the water cut along the map's own lines (2026-11-24, Anders: "Vattenkanten måste vara helt skarp ...
// Allt ska vara skarpa linjer"). The ground is a grid of 1 m squares: before, a quay wall, a bank, the edges of the
// road over the Tranås tunnel and its causeway, and a garden's edge ran across the squares, so the ground sloped
// down from the street to the water inside the squares beside the wall (water showed on the street side of the
// wall, the road sank towards the lake under its fence) and the colours and the water's edge zigzagged.
// Now every triangle a line passes through is split exactly along the line:
//  - a step line (a bank, a quay or other wall, the causeway's sides): each side keeps its own height up to the line,
//    so the street stays level right up to the wall and the step is a clean vertical face along the line (hidden in
//    the wall where one stands there);
//  - a colour line (a garden's outline): the heights run on, only the colours change exactly on the line;
//  - the water's surface is cut along the water's lines too and kept only on the water's side, so no water shows on
//    the land side of a wall and its edge is the map's line.
public partial class TvWorldBuilder
{
    struct StepSeg
    {
        public float ax, az, bx, bz, nx, nz, len;   // nx, nz: the left normal (of a to b)
        public int id;
        public sbyte water;                         // the water's side: 1 left, -1 right, 0 none
        public bool step;                           // each side keeps its own height (else: colours only)
        public bool force;                          // a step even where the heights differ little
        public bool joinA, joinB;                   // the line goes on past its start (A) or end (B): stepped there too
    }

    List<StepSeg> stepSegs;
    List<int>[] stepGrid;
    int stepCols;
    const float StepCell = 4f;
    float[] waterTop;                               // the water's surface at each ground corner (NaN: no lake there)
    Dictionary<int, float> cutLevel;                // the paving level of a ground corner made by a cut (KeepTown)
    float[] roadLevel;                              // how far inside the road over a tunnel a corner is (town)

    void AddStep(float ax, float az, float bx, float bz, int id, bool step, sbyte water, bool force = false, bool joinA = false, bool joinB = false)
    {
        float sx = bx - ax, sz = bz - az, sl = (float)Math.Sqrt(sx * sx + sz * sz);
        if (sl < 0.05f) return;
        if (Math.Max(ax, bx) < -R - 3f || Math.Min(ax, bx) > R + 3f || Math.Max(az, bz) < -R - 3f || Math.Min(az, bz) > R + 3f) return;
        if (water != 0 && townLines != null && townLines.Count > 0)
        {
            // A water's edge drawn along a bridge with water on both sides is no edge: the water goes on under the deck
            // (WaterAcross). Only the parts of the line outside such a bridge are left
            int parts = Math.Max(1, (int)Math.Ceiling(sl / 0.5f)), from = -1;
            bool any = false;
            var dry = new bool[parts];
            for (int i = 0; i < parts; i++) any |= !(dry[i] = !WaterAcross(ax + sx * (i + 0.5f) / parts, az + sz * (i + 0.5f) / parts, 1.8f));
            if (any)
            {
                for (int i = 0; i <= parts; i++)
                {
                    if (i < parts && dry[i]) { if (from < 0) from = i; continue; }
                    if (from < 0) continue;
                    float t0 = from / (float)parts, t1 = i / (float)parts;
                    stepSegs.Add(new StepSeg { ax = ax + sx * t0, az = az + sz * t0, bx = ax + sx * t1, bz = az + sz * t1, nx = -sz / sl, nz = sx / sl, len = sl * (t1 - t0), id = id, step = step, water = water, force = force, joinA = joinA && from == 0, joinB = joinB && i == parts });
                    from = -1;
                }
                return;
            }
        }
        stepSegs.Add(new StepSeg { ax = ax, az = az, bx = bx, bz = bz, nx = -sz / sl, nz = sx / sl, len = sl, id = id, step = step, water = water, force = force, joinA = joinA, joinB = joinB });
    }

    // Which side of a segment the water is on: 1 left, -1 right, 0 neither or both
    sbyte WaterSideOf(float ax, float az, float bx, float bz, float reach)
    {
        float sx = bx - ax, sz = bz - az, sl = (float)Math.Sqrt(sx * sx + sz * sz);
        if (sl < 0.05f) return 0;
        float nx = -sz / sl, nz = sx / sl, mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
        bool wl = Base(SideCell(mx + nx * reach, mz + nz * reach)) == WorldCell.Water, wr = Base(SideCell(mx - nx * reach, mz - nz * reach)) == WorldCell.Water;
        return wl == wr ? (sbyte)0 : wl ? (sbyte)1 : (sbyte)-1;
    }

    // Whether a water's edge at a point (nx, nz across it, the water on side w of that) is a street's quay, sharp, and not a
    // shore that slopes into the water: the paving comes up to it, most of the way for 8 m along it both ways (deciding for
    // each short stretch by itself left blocks between slopes, 2026-12-23). bank: only a bank line, no fence: there a
    // narrow park path along the water makes no quay, only a street or a square does.
    bool QuayAlong(float x, float z, float nx, float nz, float w, bool bank)
    {
        int paved = 0, all = 0;
        for (int i = -4; i <= 4; i++)
        {
            float px = x + nz * i * 2f, pz = z - nx * i * 2f;
            int near = Base(SideCell(px - nx * w * 1.6f, pz - nz * w * 1.6f));
            if (near == WorldCell.Water) continue;      // the edge bends away
            all++;
            if (near != WorldCell.Paved && near != WorldCell.Building) continue;
            if (bank)
            {
                int far = Base(CellAt(px - nx * w * 5.5f, pz - nz * w * 5.5f));
                if (far != WorldCell.Paved && far != WorldCell.Building) continue;
            }
            paved++;
        }
        return all > 0 && paved * 10 >= all * 6;
    }

    void GatherSteps()
    {
        stepSegs = new List<StepSeg>();
        int id = 0;
        // The map's bank lines: the water on one side
        TvEdges edges = TvEdges.Of(layer);
        if (edges != null)
        {
            float lo = -R - 3f, hi = R + 3f;
            for (int li = 0; li < edges.lines.Count; li++, id++)
            {
                float[] b = edges.bounds[li];
                if (b[2] - cE < lo || b[0] - cE > hi || b[3] - cN < lo || b[1] - cN > hi) continue;
                float[] xy = edges.lines[li];
                for (int q = 0; q + 3 < xy.Length; q += 2)
                {
                    float ax = (float)(xy[q] - input.centerE), az = (float)(xy[q + 1] - input.centerN);
                    float bx = (float)(xy[q + 2] - input.centerE), bz = (float)(xy[q + 3] - input.centerN);
                    sbyte w = WaterSideOf(ax, az, bx, bz, 1.3f);
                    // A natural bank slopes softly into the water (Heights); only a street's edge is a sharp step
                    if (w != 0)
                    {
                        float sx = bx - ax, sz = bz - az, sl = Math.Max(0.05f, (float)Math.Sqrt(sx * sx + sz * sz));
                        AddStep(ax, az, bx, bz, id, input.town == null ? Base(SideCell((ax + bx) / 2f + sz / sl * w * 1.3f, (az + bz) / 2f - sx / sl * w * 1.3f)) == WorldCell.Paved
                                                                       : QuayAlong((ax + bx) / 2f, (az + bz) / 2f, -sz / sl, sx / sl, w, true), w);
                    }
                }
            }
        }
        if (input.town != null && lines != null)
        {
            // A town's walls: a quay wall (the water on one side), or a wall with the ground higher on one side
            foreach (var line in lines)
            {
                id++;
                // (and a bridge's edge, 512: a street over a tunnel by the houses stands a few metres over the ground
                // beside it; a clean edge there, not jagged ground sloping down to the houses, 2026-12-18, Anders on ML
                // test west of 2861,1534: "taggigt ner där vid kanten mot husen")
                bool wall = line.kind == WorldLineKind.Wall || line.kind == WorldLineKind.HighWall || line.kind == WorldLineKind.Bridge;
                bool edge = wall || line.kind == WorldLineKind.Barrier || line.kind == WorldLineKind.HighFence || line.kind == WorldLineKind.Fence;
                if (!edge) continue;
                float[] c = line.xz;
                int quayBefore = -9, landBefore = -9;
                for (int q = 0; q + 3 < c.Length; q += 2)
                {
                    sbyte w = WaterSideOf(c[q], c[q + 1], c[q + 2], c[q + 3], 1.6f);
                    if (w == 0 && !wall)
                    {
                        // (the stretch after a quay's end is cut too, and the one before its start: the ground's slope from
                        // the street down to the water began inside the quay's last triangle and stood out of the wall there)
                        if (quayBefore == q - 2) AddStep(c[q], c[q + 1], c[q + 2], c[q + 3], id, true, 0);
                        landBefore = q;
                        continue;
                    }
                    // A natural shore the map draws as an uncrossable bank slopes softly into the water, as the other banks
                    // (Heights): a step there stood up as blocks of grass (2026-12-23, Anders on Tranås by 1588,2099:
                    // "jag vet inte vad det är för typ av rektanglar"). Sharp only by a wall or along a street
                    bool sharp = wall;
                    if (!sharp)
                    {
                        float sx = c[q + 2] - c[q], sz = c[q + 3] - c[q + 1], sl = Math.Max(0.05f, (float)Math.Sqrt(sx * sx + sz * sz));
                        sharp = QuayAlong((c[q] + c[q + 2]) / 2f, (c[q + 1] + c[q + 3]) / 2f, -sz / sl, sx / sl, w, line.kind == WorldLineKind.Barrier);
                    }
                    if (sharp && !wall)
                    {
                        if (landBefore == q - 2 && quayBefore != q - 4) AddStep(c[landBefore], c[landBefore + 1], c[landBefore + 2], c[landBefore + 3], id, true, 0);
                        quayBefore = q;
                    }
                    AddStep(c[q], c[q + 1], c[q + 2], c[q + 3], id, sharp, w);
                }
            }
            // The far end of a ledge out from a bridge's street, by its house (LevelBays)
            foreach (float[] b in input.town.bays)
            {
                id++;
                AddStep((float)(b[4] - input.centerE), (float)(b[5] - input.centerN), (float)(b[6] - input.centerE), (float)(b[7] - input.centerN), id, true, 0);
            }
            // The road over a tunnel and on along its causeway: its sides, along the middle of its walls
            if (tunnelPlans != null)
                foreach (TunnelPlan p in tunnelPlans)
                {
                    if (p.sunk || p.deck != null) continue;     // its steps are its ramps' walls (below), or DeckSteps
                    // The walls across its mouths, holding the raised road (TunnelPortals)
                    // (a bridge's own edges are cut as the map draws them, DeckEdgeSteps)
                    // (none under a bridge over open space: no road is raised there, the land runs on under the deck;
                    // 2026-12-18, Anders on ML test: a ridge along each side of the bridge, "gör slätt och fint")
                    if (!p.underHouse && !(p.viaductBridge && !p.viaductFitted))
                        foreach (float tEnd in new[] { 0.6f, p.len - 0.6f })
                        {
                            if (tEnd == 0.6f ? p.joinA : p.joinB) continue;     // a bend, not a mouth
                            id++;
                            // Only as far out as the raised road stands over the land (2026-11-25, Anders: a long
                            // straight wall of earth across the land beside the tunnel)
                            float mx = p.ax + p.ux * tEnd, mz = p.az + p.uz * tEnd;
                            float ra = p.wayA != null ? p.half + 40f : WingReach(p, tEnd, -1f), rb = p.wayB != null ? p.half + 40f : WingReach(p, tEnd, 1f);
                            // (never on in under the deck of a bridge over open space: the land runs on under it, smooth;
                            // 2026-12-18, Anders on ML test: the mouth of a tunnel at the bridge's end cut a ridge 40 m
                            // along under the bridge)
                            ra = Math.Min(ra, ToOpenDeck(mx, mz, p.uz, -p.ux, ra));
                            rb = Math.Min(rb, ToOpenDeck(mx, mz, -p.uz, p.ux, rb));
                            ra = ToStairs(p, tEnd, -1f, ra); rb = ToStairs(p, tEnd, 1f, rb);
                            if (!p.Slant) { AddStep(mx + p.uz * ra, mz - p.ux * ra, mx - p.uz * rb, mz + p.ux * rb, id, true, 0); continue; }
                            // (along the mouth at its slant, out to where the two mouths' lines would meet and straight on)
                            float la = Math.Min(ra, p.skewReach), lb = Math.Min(rb, p.skewReach), inA = tEnd == 0.6f ? 0.6f : -0.6f;
                            float[] On(float o)
                            {
                                float s = (tEnd == 0.6f ? p.SideFrom(o) : p.SideTo(o)) + inA;
                                return new[] { p.ax + p.ux * s - p.uz * o, p.az + p.uz * s + p.ux * o };
                            }
                            float[] q0 = On(-ra), q1 = On(-la), q2 = On(lb), q3 = On(rb);
                            if (ra > la) AddStep(q0[0], q0[1], q1[0], q1[1], id, true, 0, false, false, true);
                            AddStep(q1[0], q1[1], q2[0], q2[1], id, true, 0, false, ra > la, rb > lb);
                            if (rb > lb) AddStep(q2[0], q2[1], q3[0], q3[1], id, true, 0, false, true);
                        }
                    // Along the middle of its walls: the floor level up to the wall, and the street over it from there on
                    foreach (float side in new[] { -1f, 1f })
                        {
                            id++;
                            float o = (p.half + WallMid) * side, ox0 = -p.uz * o, oz0 = p.ux * o;
                            float s0 = p.SideFrom(o), s1 = p.SideTo(o);
                            if (s1 > s0) AddStep(p.ax + p.ux * s0 + ox0, p.az + p.uz * s0 + oz0, p.ax + p.ux * s1 + ox0, p.az + p.uz * s1 + oz0, id, true, 0, true, p.joinA || p.onStreet, p.joinB || p.onStreet);
                        }
                    foreach (float side in new[] { -1f, 1f })
                    {
                        Causeway cw = side < 0f ? p.wayA : p.wayB;
                        if (cw == null || p.underHouse) continue;
                        float nx = -p.uz * side, nz = p.ux * side, mx = p.ax + p.ux * p.len / 2f, mz = p.az + p.uz * p.len / 2f;
                        foreach (float o in new[] { -1f, 1f })
                        {
                            id++;
                            float px = float.NaN, pz = 0f;
                            float s1 = cw.ext + 0.5f;
                            for (float s = p.half + 0.6f; s <= s1 + 0.01f; s += 1f)
                            {
                                cw.Edges(s, out float ea, out float eb);
                                float q = o < 0f ? ea - 0.3f : eb + 0.3f;
                                float x = mx + nx * s + p.ux * q, z = mz + nz * s + p.uz * q;
                                if (!float.IsNaN(px))
                                {
                                    // The water's side: outwards, where there is water beside the road
                                    sbyte w = 0;
                                    if (s <= cw.ext + 1f)
                                    {
                                        float wx = (px + x) / 2f + p.ux * o * 1.5f, wz = (pz + z) / 2f + p.uz * o * 1.5f;
                                        if (Base(CellAt(wx, wz)) == WorldCell.Water)
                                        {
                                            float sx = x - px, sz = z - pz;
                                            w = (-sz * (wx - px) + sx * (wz - pz)) >= 0f ? (sbyte)1 : (sbyte)-1;
                                        }
                                    }
                                    AddStep(px, pz, x, z, id, true, w);
                                }
                                px = x; pz = z;
                            }
                        }
                    }
                }
            // The gardens' outlines: only the colours
            if (input.town.gardens != null)
                foreach (WorldArea a in input.town.gardens.rings)
                {
                    id++;
                    if (a.kind != WorldAreaKind.Garden) continue;
                    if (a.maxE - input.centerE < -R - 3 || a.minE - input.centerE > R + 3 || a.maxN - input.centerN < -R - 3 || a.minN - input.centerN > R + 3) continue;
                    float[] xy = a.xy;
                    int n = xy.Length / 2;
                    for (int q = 0; q < n; q++)
                    {
                        int r = (q + 1) % n;
                        AddStep((float)(xy[q * 2] - input.centerE), (float)(xy[q * 2 + 1] - input.centerN),
                                (float)(xy[r * 2] - input.centerE), (float)(xy[r * 2 + 1] - input.centerN), id, false, 0);
                    }
                }
        }
        // The walls of the tunnels under a railway or road (TvWorldBuilderSunk)
        SunkSteps(ref id);
        // The walls of the underpass halls (TvWorldBuilderHalls)
        HallSteps(ref id);
        // The edges of the bridges (TvWorldBuilderBridgeDecks)
        DeckEdgeSteps(ref id);
        // The passages under decks (TvWorldBuilderDecks)
        DeckSteps(ref id);
        CloseStepGaps();
        // Each segment in the 4 m cells it passes near
        stepCols = (int)Math.Ceiling((2f * R + 8f) / StepCell);
        stepGrid = new List<int>[stepCols * stepCols];
        for (int s = 0; s < stepSegs.Count; s++)
        {
            StepSeg g = stepSegs[s];
            int i0 = StepCol(Math.Min(g.ax, g.bx) - 0.5f), i1 = StepCol(Math.Max(g.ax, g.bx) + 0.5f);
            int j0 = StepCol(Math.Min(g.az, g.bz) - 0.5f), j1 = StepCol(Math.Max(g.az, g.bz) + 0.5f);
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                    (stepGrid[j * stepCols + i] ?? (stepGrid[j * stepCols + i] = new List<int>())).Add(s);
        }

        // An end of a step line that meets the end of another goes on there: the other line cuts the triangles beyond,
        // so the step is kept right to the corner (2026-12-04, Anders: ground sloping out through the walls round the
        // deck at Ängaryd, where a deck's wall meets the ramp's)
        for (int s = 0; s < stepSegs.Count; s++)
        {
            StepSeg g = stepSegs[s];
            if (!g.step || (g.joinA && g.joinB)) continue;
            List<int> near = stepGrid[StepCol(g.az) * stepCols + StepCol(g.ax)];
            if (StepCol(g.ax) != StepCol(g.bx) || StepCol(g.az) != StepCol(g.bz))
            {
                near = new List<int>(near ?? new List<int>());
                List<int> more = stepGrid[StepCol(g.bz) * stepCols + StepCol(g.bx)];
                if (more != null) near.AddRange(more);
            }
            if (near == null) continue;
            foreach (int o in near)
            {
                StepSeg h = stepSegs[o];
                // (and at a quay's own bends: a sloping wedge of earth stood out through the wall at each, 2026-12-23)
                if (o == s || !h.step || h.id == g.id && g.water == 0) continue;
                bool aMeets = Near(g.ax, g.az, h.ax, h.az) || Near(g.ax, g.az, h.bx, h.bz);
                bool bMeets = Near(g.bx, g.bz, h.ax, h.az) || Near(g.bx, g.bz, h.bx, h.bz);
                if (aMeets) g.joinA = true;
                if (bMeets) g.joinB = true;
            }
            stepSegs[s] = g;
        }
        static bool Near(float ax, float az, float bx, float bz) => Math.Abs(ax - bx) < 0.15f && Math.Abs(az - bz) < 0.15f;
    }

    // A step line whose loose end stops short of another step line (under 1.2 m from it): the gap between them is a step
    // too, so the ground on the high side does not run through it down to the low side as a thin spike (2026-12-18,
    // Anders on ML test at 2899,1507: slivers of asphalt by the corner where the bridge's end meets two walls)
    void CloseStepGaps()
    {
        const float Gap = 1.2f;
        var ends = new List<(float x, float z, int id)>();
        // every step segment's two ends, by 0.3 m cell: an end shared with another segment is no loose end
        var at = new Dictionary<long, List<int>>();
        long Key(int i, int j) => ((long)i << 32) ^ (uint)j;
        int n0 = stepSegs.Count;
        for (int s = 0; s < n0; s++)
        {
            if (!stepSegs[s].step) continue;
            for (int e = 0; e < 2; e++)
            {
                StepSeg g = stepSegs[s];
                long k = Key((int)Math.Floor((e == 0 ? g.ax : g.bx) / 0.3f), (int)Math.Floor((e == 0 ? g.az : g.bz) / 0.3f));
                if (!at.TryGetValue(k, out List<int> l)) at[k] = l = new List<int>();
                l.Add(s * 2 + e);
            }
        }
        for (int s = 0; s < n0; s++)
        {
            StepSeg g = stepSegs[s];
            if (!g.step) continue;
            for (int e = 0; e < 2; e++)
            {
                float x = e == 0 ? g.ax : g.bx, z = e == 0 ? g.az : g.bz;
                int ci = (int)Math.Floor(x / 0.3f), cj = (int)Math.Floor(z / 0.3f);
                bool loose = true;
                for (int dj = -1; dj <= 1 && loose; dj++)
                    for (int di = -1; di <= 1 && loose; di++)
                    {
                        if (!at.TryGetValue(Key(ci + di, cj + dj), out List<int> l)) continue;
                        foreach (int q in l)
                        {
                            if (q / 2 == s) continue;
                            StepSeg h = stepSegs[q / 2];
                            float hx = q % 2 == 0 ? h.ax : h.bx, hz = q % 2 == 0 ? h.az : h.bz;
                            if (Math.Abs(hx - x) < 0.15f && Math.Abs(hz - z) < 0.15f) { loose = false; break; }
                        }
                    }
                if (loose) ends.Add((x, z, g.id));
            }
        }
        // each loose end on to the nearest step line of another (its end, or a point along it)
        for (int i = 0; i < ends.Count; i++)
        {
            float best = Gap, bx = 0f, bz = 0f;
            for (int o = 0; o < n0; o++)
            {
                StepSeg h = stepSegs[o];
                if (!h.step || h.id == ends[i].id) continue;
                if (Math.Min(h.ax, h.bx) > ends[i].x + Gap || Math.Max(h.ax, h.bx) < ends[i].x - Gap || Math.Min(h.az, h.bz) > ends[i].z + Gap || Math.Max(h.az, h.bz) < ends[i].z - Gap) continue;
                float vx = h.bx - h.ax, vz = h.bz - h.az, l2 = vx * vx + vz * vz;
                float t = l2 > 1e-6f ? Math.Max(0f, Math.Min(1f, ((ends[i].x - h.ax) * vx + (ends[i].z - h.az) * vz) / l2)) : 0f;
                float qx = h.ax + vx * t, qz = h.az + vz * t, d = (float)Math.Sqrt((qx - ends[i].x) * (qx - ends[i].x) + (qz - ends[i].z) * (qz - ends[i].z));
                if (d < best) { best = d; bx = qx; bz = qz; }
            }
            if (best < Gap && best > 0.05f) AddStep(ends[i].x, ends[i].z, bx, bz, ends[i].id, true, 0, false, true, true);
        }
    }

    int StepCol(float v) => Math.Max(0, Math.Min(stepCols - 1, (int)Math.Floor((v + R + 4f) / StepCell)));

    // A piece of a ground triangle cut by several step lines that cross in it can be left with corners of both sides'
    // heights, standing up as a thin spike many metres high (2026-12-18, Anders on ML test at 2899,1507: slivers of
    // asphalt where the bridge's end meets two walls). Its cut corners take the height of the triangle's own corner on
    // the same side of every one of those lines.
    void MendSliver(List<PV> piece, List<int> cand, TvMesh mesh, int v0, int v1, int v2)
    {
        float lo = float.MaxValue, hi = float.MinValue, cx = 0f, cz = 0f;
        foreach (PV v in piece) { lo = Math.Min(lo, v.y); hi = Math.Max(hi, v.y); cx += v.x; cz += v.z; }
        if (hi - lo < 2.5f) return;
        cx /= piece.Count; cz /= piece.Count;
        List<float> p = mesh.positions;
        foreach (int o in new[] { v0, v1, v2 })
        {
            float ox = p[o * 3], oz = p[o * 3 + 2];
            bool same = true;
            foreach (int s in cand)
            {
                StepSeg g = stepSegs[s];
                if (!g.step) continue;
                // (only a line that runs past the piece: beyond its ends both sides are one)
                float u = ((cx - g.ax) * (g.bx - g.ax) + (cz - g.az) * (g.bz - g.az)) / g.len;
                if (u < -0.05f || u > g.len + 0.05f) continue;
                float dc = (cx - g.ax) * g.nx + (cz - g.az) * g.nz, dv = (ox - g.ax) * g.nx + (oz - g.az) * g.nz;
                if (Math.Abs(dv) > 0.01f && (dc > 0f) != (dv > 0f)) { same = false; break; }
            }
            if (!same) continue;
            Level(p[o * 3 + 1]);
            return;
        }
        // (a pocket between lines that holds none of them: down at its lowest, a hollow rather than a spike)
        Level(lo);
        void Level(float y)
        {
            for (int i = 0; i < piece.Count; i++)
                if (piece[i].idx < 0) { PV v = piece[i]; v.y = y; piece[i] = v; }
        }
    }

    // A piece wholly on one side of a step line but for a corner lying right on it: that corner is the ground's on both
    // sides, at one height, so the piece rose from its own side's height up to the other side's there, a spike many
    // metres high (2026-12-18, Anders on ML test at 2899,1507). Here it takes its own side's height instead, and a face
    // closes the step along an edge on the line.
    bool OnLineCorner(List<PV> piece, StepSeg g, float[] d, bool pos, List<List<PV>> into, List<PV> skirts)
    {
        int n = piece.Count, on = 0;
        float own = 0f;
        int no = 0;
        for (int i = 0; i < n; i++)
        {
            if (Math.Abs(d[i]) <= 0.01f)
            {
                float u = (piece[i].x - g.ax) * (g.bx - g.ax) / g.len + (piece[i].z - g.az) * (g.bz - g.az) / g.len;
                if (u < 0.05f || u > g.len - 0.05f) return false;      // at the line's end: the ground goes on round it
                on++;
            }
            else { own += piece[i].y; no++; }
        }
        if (on == 0 || no == 0) return false;
        own /= no;
        bool moved = false;
        var part = new List<PV>(piece);
        for (int i = 0; i < n; i++)
        {
            if (Math.Abs(d[i]) > 0.01f || Math.Abs(part[i].y - own) < 2f) continue;
            PV v = part[i];
            v.idx = -1;
            v.y = own;
            part[i] = v;
            moved = true;
        }
        if (!moved) return false;
        // an edge along the line: the face between this side's corners and the other's
        for (int i = 0; i < n; i++)
        {
            int k = (i + 1) % n;
            if (Math.Abs(d[i]) > 0.01f || Math.Abs(d[k]) > 0.01f) continue;
            PV a0 = part[i], a1 = part[k], b0 = piece[i], b1 = piece[k];
            bool ownHigh = a0.y + a1.y >= b0.y + b1.y;
            float fnx = (pos ? 1f : -1f) * (ownHigh ? -g.nx : g.nx), fnz = (pos ? 1f : -1f) * (ownHigh ? -g.nz : g.nz);
            PV hi = ownHigh ? a0 : b0;
            TvColor face = new TvColor(hi.r, hi.g, hi.b).Shade(0.78f);
            PV F0(PV v) { v.idx = -1; v.nx = fnx; v.ny = 0f; v.nz = fnz; v.r = face.r; v.g = face.g; v.b = face.b; v.lvl = -9f; return v; }
            skirts.Add(F0(a0)); skirts.Add(F0(a1)); skirts.Add(F0(b1)); skirts.Add(F0(b0));
        }
        into.Add(part);
        return true;
    }

    // A corner of a piece of a triangle being cut
    struct PV
    {
        public int idx;                             // its corner in the mesh (-1: new)
        public float x, y, z, nx, ny, nz, lvl;
        public byte r, g, b;
    }

    PV PvOf(TvMesh m, int v)
    {
        List<float> p = m.positions, n = m.normals;
        float lvl = -1f;
        if (m == groundMesh) lvl = v < N * N ? (paveLevel != null ? paveLevel[v] : -1f) : cutLevel.TryGetValue(v, out float l) ? l : -1f;
        return new PV
        {
            idx = v, x = p[v * 3], y = p[v * 3 + 1], z = p[v * 3 + 2], nx = n[v * 3], ny = n[v * 3 + 1], nz = n[v * 3 + 2], lvl = lvl,
            r = m.colors[v * 3], g = m.colors[v * 3 + 1], b = m.colors[v * 3 + 2]
        };
    }

    int Emit(TvMesh m, PV v)
    {
        if (v.idx >= 0) return v.idx;
        float nl = (float)Math.Sqrt(v.nx * v.nx + v.ny * v.ny + v.nz * v.nz);
        if (nl < 1e-5f) { v.nx = 0f; v.ny = 1f; v.nz = 0f; nl = 1f; }
        int i = m.Vertex(v.x, v.y, v.z, v.nx / nl, v.ny / nl, v.nz / nl, new TvColor(v.r, v.g, v.b));
        if (m == groundMesh) cutLevel[i] = v.lvl;
        return i;
    }

    // The water's surface near a point (NaN: none)
    float WaterTopNear(float x, float z)
    {
        if (waterTop == null) return float.NaN;
        int i = (int)Math.Round(x + R), j = (int)Math.Round(z + R);
        float best = float.NaN;
        for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                int ii = i + di, jj = j + dj;
                if (ii < 0 || jj < 0 || ii >= N || jj >= N) continue;
                float w = waterTop[jj * N + ii];
                if (!float.IsNaN(w) && (float.IsNaN(best) || w > best)) best = w;
            }
        return best;
    }

    static readonly TvColor StepFace = TvColor.Hex("#8a867e");

    // Cut every triangle of a mesh along the step and colour lines it crosses. water: the water's surface (cut along
    // the water's lines only, and kept on the water's side)
    void CutSteps(TvMesh mesh, bool water)
    {
        if (stepSegs == null || stepSegs.Count == 0 || mesh == null) return;
        var t = mesh.triangles;
        var kept = new List<int>(t.Count + 256);
        var pieces = new List<List<PV>>();
        var next = new List<List<PV>>();
        var cand = new List<int>();
        var seen = new HashSet<int>();
        var skirts = new List<PV>();
        cracks = water || mesh != groundMesh ? null : new Dictionary<(int a, int b), List<CrackSpan>>();
        for (int q = 0; q + 2 < t.Count; q += 3)
        {
            int v0 = t[q], v1 = t[q + 1], v2 = t[q + 2];
            List<float> p = mesh.positions;
            float minX = Math.Min(p[v0 * 3], Math.Min(p[v1 * 3], p[v2 * 3])), maxX = Math.Max(p[v0 * 3], Math.Max(p[v1 * 3], p[v2 * 3]));
            float minZ = Math.Min(p[v0 * 3 + 2], Math.Min(p[v1 * 3 + 2], p[v2 * 3 + 2])), maxZ = Math.Max(p[v0 * 3 + 2], Math.Max(p[v1 * 3 + 2], p[v2 * 3 + 2]));
            cand.Clear();
            seen.Clear();
            for (int j = StepCol(minZ); j <= StepCol(maxZ); j++)
                for (int i = StepCol(minX); i <= StepCol(maxX); i++)
                {
                    List<int> l = stepGrid[j * stepCols + i];
                    if (l == null) continue;
                    foreach (int s in l)
                    {
                        // (a soft shore does not cut the water: its surface goes on in over the beach, TvWorldBuilderShore)
                        if (water && (stepSegs[s].water == 0 || (lakeSize != null && !stepSegs[s].step))) continue;
                        StepSeg g = stepSegs[s];
                        if (Math.Max(g.ax, g.bx) < minX - 0.1f || Math.Min(g.ax, g.bx) > maxX + 0.1f || Math.Max(g.az, g.bz) < minZ - 0.1f || Math.Min(g.az, g.bz) > maxZ + 0.1f)
                        {
                            // Not through the triangle; on the water a land piece beside it is still dropped below
                            if (!water) continue;
                        }
                        if (seen.Add(s)) cand.Add(s);
                    }
                }
            if (cand.Count == 0) { kept.Add(v0); kept.Add(v1); kept.Add(v2); continue; }
            pieces.Clear();
            pieces.Add(new List<PV> { PvOf(mesh, v0), PvOf(mesh, v1), PvOf(mesh, v2) });
            bool changed = false;
            // A corner of two step lines inside the triangle: split along the bent line itself, not along each line
            // run on straight past the corner (that left wedges of the wrong side's height poking out through the
            // walls, 2026-12-04, Anders at Ängaryd)
            if (!water && cand.Count >= 2 && SplitAtCorner(pieces, cand, next, skirts)) changed = true;
            foreach (int s in cand)
            {
                StepSeg g = stepSegs[s];
                next.Clear();
                foreach (List<PV> piece in pieces)
                {
                    if (CutPiece(piece, g, water, next, skirts)) changed = true;
                    else next.Add(piece);
                }
                (pieces, next) = (next, pieces);
            }
            if (cracks != null)
            {
                foreach (List<PV> piece in pieces)
                    if (piece.Count >= 3) { MendSliver(piece, cand, mesh, v0, v1, v2); BridgeLevels(piece); ToTunnelFloor(piece, 0, piece.Count); }
                if (pieces.Count > 1) CloseBetween(pieces, skirts);
            }
            foreach (List<PV> piece in pieces)
            {
                if (water && OnLandSide(piece, cand)) { changed = true; continue; }
                if (piece.Count < 3) continue;
                if (cracks != null) NoteEdges(piece, mesh, v0, v1, v2, q);
                int first = Emit(mesh, piece[0]);
                int prev = Emit(mesh, piece[1]);
                for (int m = 2; m < piece.Count; m++)
                {
                    int cur = Emit(mesh, piece[m]);
                    kept.Add(first); kept.Add(prev); kept.Add(cur);
                    prev = cur;
                }
            }
            if (!changed && pieces.Count == 1) continue;
        }
        CloseCracks(mesh, skirts);
        if (!water)
            for (int m = 0; m + 3 < skirts.Count; m += 4) ToTunnelFloor(skirts, m, 4);
        // The vertical faces of the steps, seen from both sides
        for (int m = 0; m + 3 < skirts.Count; m += 4)
        {
            int a = Emit(mesh, skirts[m]), b = Emit(mesh, skirts[m + 1]), c = Emit(mesh, skirts[m + 2]), d = Emit(mesh, skirts[m + 3]);
            kept.Add(a); kept.Add(b); kept.Add(c); kept.Add(a); kept.Add(c); kept.Add(d);
            kept.Add(a); kept.Add(c); kept.Add(b); kept.Add(a); kept.Add(d); kept.Add(c);
        }
        t.Clear();
        t.AddRange(kept);
    }

    // Inside a tunnel's walls the ground lies at its floor: where the lines of two stretches run on past each other in a
    // bend, or a mouth's line meets a wall's, the cuts left corners at the street's height, and dark spikes of earth stood
    // up along the walls (2026-12-27, Anders on ML test at 3050,1683: "i tunneln så är det lite konstiga väggar ...
    // sticker ut kanter")
    void ToTunnelFloor(List<PV> corners, int from, int count)
    {
        if (tunnelPlans == null || count < 3) return;
        // (a piece that reaches in between the walls is the tunnel's all of it, its corners in the middle of a wall too)
        float cx = 0f, cz = 0f;
        for (int i = from; i < from + count; i++) { cx += corners[i].x / count; cz += corners[i].z / count; }
        float reach = float.IsNaN(TunnelFloor(cx, cz, 0.03f)) ? 0.03f : WallMid + 0.02f;
        for (int i = from; i < from + count; i++)
        {
            PV v = corners[i];
            if (v.idx >= 0) continue;
            float floor = TunnelFloor(v.x, v.z, reach);
            if (float.IsNaN(floor) || v.y < floor + 0.15f) continue;
            v.y = floor;
            corners[i] = v;
        }
    }

    // The floor of the town tunnel a point lies in, between its walls (NaN: in none; not a wide opening under a bridge,
    // whose floor is the land)
    float TunnelFloor(float x, float z, float reach)
    {
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (p.sunk || p.deck != null || WideOpening(p)) continue;
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = dx * p.ux + dz * p.uz;
            if (Math.Abs(o) > p.half + reach || t < p.SideFrom(o) - (p.joinA ? 0.02f : 3f * reach) || t > p.SideTo(o) + (p.joinB ? 0.02f : 3f * reach)) continue;
            return p.FloorAt(p.Along(t, o));
        }
        return float.NaN;
    }

    // Splits the one piece (a triangle) along two step segments that meet inside it (their shared end P): each side of
    // the bent line keeps its own corners' heights, P gets each side's mean, and the two faces between are added. The
    // two segments are taken out of cand. False (nothing done) when no such corner is there or it is not clean.
    bool SplitAtCorner(List<List<PV>> pieces, List<int> cand, List<List<PV>> into, List<PV> skirts)
    {
        if (pieces.Count != 1 || pieces[0].Count != 3) return false;
        List<PV> tri = pieces[0];
        into.Clear();       // (what the triangle before left there was laid out once more, 2026-12-23)
        for (int i = 0; i < cand.Count; i++)
        {
            StepSeg g1 = stepSegs[cand[i]];
            if (!g1.step) continue;
            for (int j = i + 1; j < cand.Count; j++)
            {
                StepSeg g2 = stepSegs[cand[j]];
                if (!g2.step) continue;
                // Their shared end, and their far ends
                float px, pz, ax, az, bx, bz;
                if (Close(g1.bx, g1.bz, g2.ax, g2.az)) { px = g1.bx; pz = g1.bz; ax = g1.ax; az = g1.az; bx = g2.bx; bz = g2.bz; }
                else if (Close(g1.bx, g1.bz, g2.bx, g2.bz)) { px = g1.bx; pz = g1.bz; ax = g1.ax; az = g1.az; bx = g2.ax; bz = g2.az; }
                else if (Close(g1.ax, g1.az, g2.ax, g2.az)) { px = g1.ax; pz = g1.az; ax = g1.bx; az = g1.bz; bx = g2.bx; bz = g2.bz; }
                else if (Close(g1.ax, g1.az, g2.bx, g2.bz)) { px = g1.ax; pz = g1.az; ax = g1.bx; az = g1.bz; bx = g2.ax; bz = g2.az; }
                else continue;
                if (!InTri(tri, px, pz)) continue;
                if (!SplitBent(tri, ax, az, px, pz, bx, bz, into, skirts)) return false;
                pieces.Clear();
                pieces.AddRange(into);
                into.Clear();
                cand.RemoveAt(j);
                cand.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    static bool Close(float ax, float az, float bx, float bz) => Math.Abs(ax - bx) < 0.15f && Math.Abs(az - bz) < 0.15f;

    static float Cross(float ox, float oz, float ax, float az, float bx, float bz) => (ax - ox) * (bz - oz) - (az - oz) * (bx - ox);

    static bool InTri(List<PV> t, float x, float z)
    {
        float d0 = Cross(t[0].x, t[0].z, t[1].x, t[1].z, x, z), d1 = Cross(t[1].x, t[1].z, t[2].x, t[2].z, x, z), d2 = Cross(t[2].x, t[2].z, t[0].x, t[0].z, x, z);
        bool neg = d0 < 0f || d1 < 0f || d2 < 0f, pos = d0 > 0f || d1 > 0f || d2 > 0f;
        return !(neg && pos);
    }

    // The split itself: the bent line A-P-B through the triangle
    bool SplitBent(List<PV> tri, float ax, float az, float px, float pz, float bx, float bz, List<List<PV>> into, List<PV> skirts)
    {
        bool leftTurn = Cross(ax, az, px, pz, bx, bz) > 0f;
        var left = new bool[3];
        for (int k = 0; k < 3; k++)
        {
            bool l1 = Cross(ax, az, px, pz, tri[k].x, tri[k].z) > 0f, l2 = Cross(px, pz, bx, bz, tri[k].x, tri[k].z) > 0f;
            left[k] = leftTurn ? l1 && l2 : l1 || l2;
        }
        if (left[0] == left[1] && left[1] == left[2]) return false;
        // Where the bent line crosses the triangle's edges: exactly two crossings, one on each of its two parts
        var cross = new (float x, float z, int edge)[2];
        int found = 0;
        for (int k = 0; k < 3; k++)
        {
            int m = (k + 1) % 3;
            if (left[k] == left[m]) continue;
            if (found >= 2) return false;
            if (!HitSeg(tri[k], tri[m], ax, az, px, pz, true, out float hx, out float hz)
                && !HitSeg(tri[k], tri[m], px, pz, bx, bz, false, out hx, out hz)) return false;
            cross[found++] = (hx, hz, k);
        }
        if (found != 2) return false;
        // Each side's mean height for P
        PV MeanOf(bool side)
        {
            PV best = default;
            float y = 0f; int n = 0; float bd = float.MaxValue;
            for (int k = 0; k < 3; k++)
            {
                if (left[k] != side) continue;
                y += tri[k].y; n++;
                float d = (tri[k].x - px) * (tri[k].x - px) + (tri[k].z - pz) * (tri[k].z - pz);
                if (d < bd) { bd = d; best = tri[k]; }
            }
            best.idx = -1; best.x = px; best.z = pz; best.y = y / Math.Max(1, n);
            return best;
        }
        PV CutOn(int edge, float x, float z, bool side)
        {
            PV a = tri[edge], b = tri[(edge + 1) % 3];
            PV own = left[edge] == side ? a : b;
            float l = (float)Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
            float tt = l > 1e-6f ? (float)Math.Sqrt((x - a.x) * (x - a.x) + (z - a.z) * (z - a.z)) / l : 0f;
            own.idx = -1; own.x = x; own.z = z;
            own.lvl = a.lvl + (b.lvl - a.lvl) * tt;
            own.lvl = (left[edge] == side ? a : b).lvl >= 0f ? Math.Max(own.lvl, 0.02f) : Math.Min(own.lvl, -0.02f);
            return own;
        }
        var cutL = new PV[2]; var cutR = new PV[2];
        foreach (bool side in new[] { true, false })
        {
            var part = new List<PV>(6);
            for (int k = 0; k < 3; k++)
            {
                int m = (k + 1) % 3;
                if (left[k] == side) part.Add(tri[k]);
                if (left[k] == left[m]) continue;
                int c = cross[0].edge == k ? 0 : 1;
                PV cv = CutOn(k, cross[c].x, cross[c].z, side);
                if (side) cutL[c] = cv;
                else cutR[c] = cv;
                part.Add(cv);
                // Leaving this side: the corner comes next, before the way back in
                if (left[k] == side) part.Add(MeanOf(side));
            }
            if (part.Count >= 3) into.Add(part);
        }
        PV pL = MeanOf(true), pR = MeanOf(false);
        // The faces between, from each crossing to the corner
        for (int c = 0; c < 2; c++)
        {
            bool leftHigh = cutL[c].y + pL.y >= cutR[c].y + pR.y;
            PV hi = leftHigh ? cutL[c] : cutR[c];
            float fx = pz - cross[c].z, fz = cross[c].x - px, fl = (float)Math.Sqrt(fx * fx + fz * fz);
            if (fl < 1e-4f) continue;
            fx /= fl; fz /= fl;
            TvColor face = new TvColor(hi.r, hi.g, hi.b).Shade(0.78f);
            PV F0(PV v) { v.idx = -1; v.nx = fx; v.ny = 0f; v.nz = fz; v.r = face.r; v.g = face.g; v.b = face.b; v.lvl = -9f; return v; }
            skirts.Add(F0(cutL[c])); skirts.Add(F0(pL)); skirts.Add(F0(pR)); skirts.Add(F0(cutR[c]));
        }
        return true;
    }

    // Where the edge a-b crosses the segment from (sx, sz) to (ex, ez); the segment's start may run on backwards
    // (free: its far end, outside the triangle)
    static bool HitSeg(PV a, PV b, float sx, float sz, float ex, float ez, bool freeStart, out float hx, out float hz)
    {
        hx = hz = 0f;
        float rx = b.x - a.x, rz = b.z - a.z, qx = ex - sx, qz = ez - sz;
        float den = rx * qz - rz * qx;
        if (Math.Abs(den) < 1e-8f) return false;
        float t = ((sx - a.x) * qz - (sz - a.z) * qx) / den, u = ((sx - a.x) * rz - (sz - a.z) * rx) / den;
        if (t < -1e-4f || t > 1f + 1e-4f) return false;
        if (u > 1f + 1e-4f || (!freeStart && u < -1e-4f) || (freeStart && u < -50f)) return false;
        if (!freeStart && u > 1f + 50f) return false;
        hx = a.x + rx * t; hz = a.z + rz * t;
        return true;
    }

    // A piece of the water's surface wholly on the land side of a water line beside it (within 1.5 m)
    bool OnLandSide(List<PV> piece, List<int> cand)
    {
        float cx = 0f, cz = 0f;
        foreach (PV v in piece) { cx += v.x; cz += v.z; }
        cx /= piece.Count; cz /= piece.Count;
        float best = 1.5f;
        int side = 0;
        foreach (int s in cand)
        {
            StepSeg g = stepSegs[s];
            if (g.water == 0) continue;
            float dx = g.bx - g.ax, dz = g.bz - g.az;
            float u = ((cx - g.ax) * dx + (cz - g.az) * dz) / (g.len * g.len);
            if (u < -0.02f || u > 1.02f) continue;
            float d = (cx - g.ax) * g.nx + (cz - g.az) * g.nz;
            if (Math.Abs(d) < best) { best = Math.Abs(d); side = Math.Sign(d) == g.water ? 1 : -1; }
        }
        return side < 0;
    }

    // Where a stepped triangle meets one that slopes (a step line's end, or where a street's sharp edge goes over into a
    // soft shore), or one cut by other lines, the edge between them runs at one height on the one side and another on the
    // other: a see-through hole (2026-12-23, Anders on Tranås by 1588,2099 and by the tunnel at the north roundabout).
    // Every edge of the ground's squares beside a cut is followed on both its sides, and what differs is filled with a
    // standing piece of ground.
    struct CrackSpan
    {
        public int tri;                 // the triangle it belongs to
        public float t0, y0, t1, y1;    // along the edge from its lower corner number to its higher (0..1)
        public byte r, g, b;
    }

    Dictionary<(int a, int b), List<CrackSpan>> cracks;

    void NoteEdges(List<PV> piece, TvMesh m, int v0, int v1, int v2, int tri)
    {
        List<float> p = m.positions;
        for (int e = 0; e < 3; e++)
        {
            int a = e == 0 ? v0 : e == 1 ? v1 : v2, b = e == 0 ? v1 : e == 1 ? v2 : v0;
            if (a > b) (a, b) = (b, a);
            if (b >= N * N) continue;
            // (the rim of this piece of the world: the next piece's ground is on the other side)
            int ai = a % N, aj = a / N, bi = b % N, bj = b / N;
            if (ai == bi && (ai == 0 || ai == N - 1) || aj == bj && (aj == 0 || aj == N - 1)) continue;
            float ax = p[a * 3], az = p[a * 3 + 2], ex = p[b * 3] - ax, ez = p[b * 3 + 2] - az, l2 = ex * ex + ez * ez;
            if (l2 < 1e-6f) continue;
            float l = (float)Math.Sqrt(l2);
            for (int i = 0; i < piece.Count; i++)
            {
                PV c = piece[i], d = piece[(i + 1) % piece.Count];
                if (Math.Abs((c.x - ax) * ez - (c.z - az) * ex) > 0.003f * l || Math.Abs((d.x - ax) * ez - (d.z - az) * ex) > 0.003f * l) continue;
                float tc = ((c.x - ax) * ex + (c.z - az) * ez) / l2, td = ((d.x - ax) * ex + (d.z - az) * ez) / l2;
                if (Math.Abs(tc - td) < 0.002f) continue;
                if (tc > td) { (c, d) = (d, c); (tc, td) = (td, tc); }
                if (!cracks.TryGetValue((a, b), out List<CrackSpan> list)) cracks[(a, b)] = list = new List<CrackSpan>(4);
                list.Add(new CrackSpan { tri = tri, t0 = tc, y0 = c.y, t1 = td, y1 = d.y, r = (byte)((c.r + d.r) / 2), g = (byte)((c.g + d.g) / 2), b = (byte)((c.b + d.b) / 2) });
            }
        }
    }

    // The same inside one triangle cut by several lines: a later cut moves the heights where it meets an earlier one, and
    // the face made at the earlier one no longer reaches
    static void CloseBetween(List<List<PV>> pieces, List<PV> skirts)
    {
        for (int i = 0; i < pieces.Count; i++)
            for (int j = i + 1; j < pieces.Count; j++)
                for (int a = 0; a < pieces[i].Count; a++)
                {
                    PV a0 = pieces[i][a], a1 = pieces[i][(a + 1) % pieces[i].Count];
                    float ex = a1.x - a0.x, ez = a1.z - a0.z, l2 = ex * ex + ez * ez;
                    if (l2 < 1e-5f) continue;
                    float l = (float)Math.Sqrt(l2);
                    for (int b = 0; b < pieces[j].Count; b++)
                    {
                        PV b0 = pieces[j][b], b1 = pieces[j][(b + 1) % pieces[j].Count];
                        if (Math.Abs((b0.x - a0.x) * ez - (b0.z - a0.z) * ex) > 0.003f * l || Math.Abs((b1.x - a0.x) * ez - (b1.z - a0.z) * ex) > 0.003f * l) continue;
                        float t0 = ((b0.x - a0.x) * ex + (b0.z - a0.z) * ez) / l2, t1 = ((b1.x - a0.x) * ex + (b1.z - a0.z) * ez) / l2;
                        if (Math.Abs(t1 - t0) < 0.002f) continue;
                        float lo = Math.Max(0f, Math.Min(t0, t1)), hi = Math.Min(1f, Math.Max(t0, t1));
                        if (hi - lo < 0.002f) continue;
                        float Ya(float t) => a0.y + (a1.y - a0.y) * t;
                        float Yb(float t) => b0.y + (b1.y - b0.y) * (t - t0) / (t1 - t0);
                        if (Math.Abs(Ya(lo) - Yb(lo)) < 0.01f && Math.Abs(Ya(hi) - Yb(hi)) < 0.01f) continue;
                        PV top = Ya(lo) + Ya(hi) >= Yb(lo) + Yb(hi) ? a0 : b0;
                        TvColor face = new TvColor(top.r, top.g, top.b).Shade(0.78f);
                        PV At(float t, float y) => new PV { idx = -1, x = a0.x + ex * t, y = y, z = a0.z + ez * t, lvl = -9f, r = face.r, g = face.g, b = face.b, nx = -ez / l * 0.7f, ny = 0.7f, nz = ex / l * 0.7f };
                        skirts.Add(At(lo, Ya(lo))); skirts.Add(At(hi, Ya(hi))); skirts.Add(At(hi, Yb(hi))); skirts.Add(At(lo, Yb(lo)));
                    }
                }
    }

    void CloseCracks(TvMesh m, List<PV> skirts)
    {
        if (cracks == null) return;
        var ts = new List<float>();
        foreach (var kv in cracks)
        {
            int a = kv.Key.a, b = kv.Key.b;
            List<CrackSpan> spans = kv.Value;
            List<float> p = m.positions, n = m.normals;
            float ax = p[a * 3], ay = p[a * 3 + 1], az = p[a * 3 + 2], bx = p[b * 3], by = p[b * 3 + 1], bz = p[b * 3 + 2];
            int first = spans[0].tri;
            ts.Clear();
            ts.Add(0f);
            ts.Add(1f);
            foreach (CrackSpan s in spans) { ts.Add(s.t0); ts.Add(s.t1); }
            ts.Sort();
            // The height just inside a stretch (mid) at t, on the first triangle's side or the other's (a triangle left
            // whole runs straight from corner to corner)
            float Height(bool one, float mid, float t, out CrackSpan on)
            {
                float near = float.MaxValue, level = ay + (by - ay) * t;
                on = default;
                foreach (CrackSpan s in spans)
                {
                    if ((s.tri == first) != one) continue;
                    if (mid < s.t0 || mid > s.t1)
                    {
                        // (a sliver left out there: the stretch beside it goes on)
                        float d = mid < s.t0 ? s.t0 - mid : mid - s.t1;
                        if (d < near) { near = d; level = mid < s.t0 ? s.y0 : s.y1; on = s; }
                        continue;
                    }
                    on = s;
                    return s.y0 + (s.y1 - s.y0) * (t - s.t0) / (s.t1 - s.t0);
                }
                return level;
            }
            for (int i = 0; i + 1 < ts.Count; i++)
            {
                float t0 = ts[i], t1 = ts[i + 1], mid = (t0 + t1) / 2f;
                if (t1 - t0 < 0.002f) continue;
                float p0 = Height(true, mid, t0, out CrackSpan sp), p1 = Height(true, mid, t1, out _);
                float q0 = Height(false, mid, t0, out CrackSpan sq), q1 = Height(false, mid, t1, out _);
                if (Math.Abs(p0 - q0) < 0.01f && Math.Abs(p1 - q1) < 0.01f) continue;
                // (coloured as the ground above it, and lit much as it: a standing face straight across the slope)
                CrackSpan top = p0 + p1 >= q0 + q1 ? sp : sq;
                if (top.t1 <= top.t0) top = sp.t1 > sp.t0 ? sp : sq;
                float ex = bx - ax, ez = bz - az, el = Math.Max(1e-4f, (float)Math.Sqrt(ex * ex + ez * ez));
                PV At(float t, float y) => new PV
                {
                    idx = -1, x = ax + ex * t, y = y, z = az + ez * t, lvl = -9f, r = top.r, g = top.g, b = top.b,
                    nx = (n[a * 3] + n[b * 3]) / 2f - ez / el * 0.3f, ny = (n[a * 3 + 1] + n[b * 3 + 1]) / 2f, nz = (n[a * 3 + 2] + n[b * 3 + 2]) / 2f + ex / el * 0.3f
                };
                skirts.Add(At(t0, p0)); skirts.Add(At(t1, p1)); skirts.Add(At(t1, q1)); skirts.Add(At(t0, q0));
            }
        }
        cracks = null;
    }

    // Split a piece along a segment's line where the segment passes through it: the two parts into "into"
    bool CutPiece(List<PV> piece, StepSeg g, bool water, List<List<PV>> into, List<PV> skirts)
    {
        int n = piece.Count;
        var d = new float[n];
        bool pos = false, neg = false;
        for (int i = 0; i < n; i++)
        {
            d[i] = (piece[i].x - g.ax) * g.nx + (piece[i].z - g.az) * g.nz;
            if (d[i] > 0.01f) pos = true;
            else if (d[i] < -0.01f) neg = true;
        }
        if (!pos || !neg) return !water && g.step && OnLineCorner(piece, g, d, pos, into, skirts);
        // Where the line crosses the piece's edges, and whether that is on the segment itself
        float ux = (g.bx - g.ax) / g.len, uz = (g.bz - g.az) / g.len;
        float c0 = float.NaN, c1 = float.NaN;
        for (int i = 0; i < n; i++)
        {
            int k = (i + 1) % n;
            if ((d[i] >= 0f) == (d[k] >= 0f)) continue;
            float tt = d[i] / (d[i] - d[k]);
            float x = piece[i].x + (piece[k].x - piece[i].x) * tt, z = piece[i].z + (piece[k].z - piece[i].z) * tt;
            float u = (x - g.ax) * ux + (z - g.az) * uz;
            if (float.IsNaN(c0)) c0 = u; else c1 = u;
        }
        if (float.IsNaN(c1) || Math.Max(c0, c1) < -0.05f || Math.Min(c0, c1) > g.len + 0.05f) return false;
        // A step: the two sides' heights differ
        bool step = false;
        if (!water && g.step)
        {
            float sp = 0f, sn = 0f;
            int np = 0, nn = 0;
            for (int i = 0; i < n; i++) { if (d[i] >= 0f) { sp += piece[i].y; np++; } else { sn += piece[i].y; nn++; } }
            // Every triangle along a step line is stepped, even where its two sides lie nearly level: deciding per
            // triangle left a stepped triangle beside a sloped one, their shared edge split differently, and a
            // see-through crack between them (2026-11-25, Anders: white triangles along the shores and the tunnel)
            step = g.force || g.step || Math.Abs(sp / np - sn / nn) > 0.25f;
            // Where the line ends inside the piece, the piece is not stepped: the triangles beyond the line's end are
            // not cut, so a step here would leave a crack to see through (2026-11-25, Anders: a see-through triangle
            // beside a tunnel's mouth). The ground slopes over that one triangle instead.
            // (Where the line goes on with its next stretch, that stretch cuts the triangles beyond: the step stays,
            // so a bending wall has no sloped triangle sticking out at each bend; 2026-11-28, the walls of the ramps
            // down to a tunnel under a railway)
            if (step && ((Math.Min(c0, c1) < -0.05f && !g.joinA) || (Math.Max(c0, c1) > g.len + 0.05f && !g.joinB))) step = false;
        }
        var cuts = new PV[2, 2];        // [crossing, side]
        int found = 0;
        for (int side = 0; side < 2; side++)
        {
            bool plus = side == 0;
            var part = new List<PV>(n + 2);
            found = 0;
            for (int i = 0; i < n; i++)
            {
                int k = (i + 1) % n;
                PV a = piece[i], b = piece[k];
                if ((d[i] >= 0f) == plus) part.Add(a);
                if ((d[i] >= 0f) != (d[k] >= 0f))
                {
                    float tt = d[i] / (d[i] - d[k]);
                    PV own = (d[i] >= 0f) == plus ? a : b;
                    // Hardly a step at this edge: the two sides meet halfway instead, with no lip or crack along the line.
                    // Asked for each edge, not each triangle, so the triangle on the edge's other side does the same
                    // (2026-12-23, ML test at 2873,1531: a hand-high edge of asphalt along a bridge's wall)
                    float sharp = !step ? 0f : g.force || g.water != 0 ? 1f : Math.Max(0f, Math.Min(1f, (Math.Abs(a.y - b.y) - 0.3f) / 0.2f));
                    float Side(float o, float p, float r) => (p + (r - p) * tt) * (1f - sharp) + o * sharp;
                    var c = new PV
                    {
                        idx = -1,
                        x = a.x + (b.x - a.x) * tt, z = a.z + (b.z - a.z) * tt,
                        y = Side(own.y, a.y, b.y),
                        nx = Side(own.nx, a.nx, b.nx), ny = Side(own.ny, a.ny, b.ny), nz = Side(own.nz, a.nz, b.nz),
                        r = own.r, g = own.g, b = own.b,
                        lvl = a.lvl + (b.lvl - a.lvl) * tt
                    };
                    // Each side's paving as its own corner has it
                    c.lvl = own.lvl >= 0f ? Math.Max(c.lvl, 0.02f) : Math.Min(c.lvl, -0.02f);
                    // (a soft shore: no paving down at the water, Ground's strip of grass and earth)
                    if (!g.step && g.water != 0 && input.town != null) c.lvl = Math.Min(c.lvl, -1.1f);
                    // The land beside the water: never below the water's surface (else the water's edge would hang in the air)
                    if (step && g.water != 0 && (plus ? 1 : -1) != g.water)
                    {
                        float wt = WaterTopNear(c.x, c.z);
                        if (!float.IsNaN(wt) && c.y < wt + 0.08f) c.y = wt + 0.08f;
                    }
                    part.Add(c);
                    if (found < 2) cuts[found++, side] = c;
                }
            }
            if (part.Count >= 3) into.Add(part);
        }
        if (step && found == 2)
        {
            // The face between: from each crossing's high copy down to its low copy
            for (int m = 0; m < 2; m++) { }
            PV a0 = cuts[0, 0], a1 = cuts[1, 0], b0 = cuts[0, 1], b1 = cuts[1, 1];
            bool plusHigh = a0.y + a1.y >= b0.y + b1.y;
            PV hi0 = plusHigh ? a0 : b0, hi1 = plusHigh ? a1 : b1;
            float fnx = plusHigh ? -g.nx : g.nx, fnz = plusHigh ? -g.nz : g.nz;
            TvColor face = g.water != 0 ? StepFace : new TvColor(hi0.r, hi0.g, hi0.b).Shade(0.78f);
            PV F0(PV v) { v.idx = -1; v.nx = fnx; v.ny = 0f; v.nz = fnz; v.r = face.r; v.g = face.g; v.b = face.b; v.lvl = -9f; return v; }
            skirts.Add(F0(a0)); skirts.Add(F0(a1)); skirts.Add(F0(b1)); skirts.Add(F0(b0));
        }
        return true;
    }
}
