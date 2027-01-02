using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using MapImport;

// The town of a sprint map in the run-yourself 3D world (2026-11-20, Anders: "Detta ser riktigt bra ut du kan börja
// implementera allt detta till spelet"). A piece of the world on a sprint map is built like a forest piece, and then:
//  - the map's house areas become houses: a block is cut into town houses along its long side, long slabs become
//    blocks of flats, small houses in gardens villas, the church and the town hall stand where TvTown found them;
//    each house is drawn in full near the runner and as a plain box with a roof further away;
//  - streets and squares are asphalt (the Swedish town) or cobbles (the old stone town), with lamps, benches, bins,
//    trees, parked cars and bicycles, café tables, flowers and, in the old town, washing over the narrow lanes;
//  - bridges, tunnels (also the passages through houses), stairs and canopies from the map's lines;
//  - people: some sit on the benches (drawn with the street), the rest watch or walk, and RunYourself/RunPeople.cs
//    makes them turn, cheer and walk.
// Every choice is made from the place on the map, so the pieces agree with each other.
public partial class TvWorldBuilder
{
    bool[] pavedCorner;                 // the ground corners on streets, squares and under houses (Ground)
    TvMesh townMesh, townFarMesh, townThingMesh, townBuiltMesh, pavedMesh;
    List<(int kind, float[] xz, float w, int flags)> townLines;    // 1 bridge, 2 tunnel, 3 stairs, 4 canopy outline; the piece's metres; flags: TvBridges
    List<(float[] xz, float w, bool paved)> townPaths;
    List<(float[] xz, float w, int look)> gardenPaths;               // the gardens' own paths and drives near the piece (TvPlots)
    List<TvPlots.Patio> gardenPatios;                                // ... and their terraces
    List<float[]> townEdges;                                         // the map's edge lines of paved areas near the piece              // the town's paths and paved ways near the piece
    readonly List<(float x, float z, float r, int kind)> townPlaced = new List<(float, float, float, int)>();

    bool Old => input.town != null && input.town.style == TvCityShapes.Style.OldStone;

    static readonly TvColor AsphaltA = TvColor.Hex("#6c6b69"), AsphaltB = TvColor.Hex("#7b7a76"),
        CobbleA = TvColor.Hex("#a39a8a"), CobbleB = TvColor.Hex("#8e8676");

    // The colour of a street or square: asphalt with patches, light paving stones on squares; worn cobbles
    TvColor TownPaved(float ax, float az)
    {
        float f = TvRandom.Patches(ax * 0.08f, az * 0.08f);
        if (Old) return CobbleA.Lerp(CobbleB, f).Lerp(TvColor.Hex("#b7a98e"), Sm(0.6f, 0.85f, TvRandom.Noise(ax * 0.3f, az * 0.3f)) * 0.35f);
        return AsphaltA.Lerp(AsphaltB, f);
    }

    // The town's lines that come near this piece, in the piece's metres
    void TownLines()
    {
        if (townLines != null) return;
        townLines = new List<(int, float[], float, int)>();
        townPaths = new List<(float[], float, bool)>();
        townEdges = new List<float[]>();
        TvTown t = input.town;
        float[] Local(float[] xy)
        {
            var xz = new float[xy.Length];
            float lo = float.MaxValue, hi = float.MinValue, lo2 = float.MaxValue, hi2 = float.MinValue;
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                xz[i] = (float)(xy[i] - input.centerE);
                xz[i + 1] = (float)(xy[i + 1] - input.centerN);
                lo = Math.Min(lo, xz[i]); hi = Math.Max(hi, xz[i]); lo2 = Math.Min(lo2, xz[i + 1]); hi2 = Math.Max(hi2, xz[i + 1]);
            }
            if (hi < -R - 100 || lo > R + 100 || hi2 < -R - 100 || lo2 > R + 100) return null;   // as far as Buildings looks
            return xz;
        }
        void Take(List<float[]> src, int kind, List<float> widths = null, List<int> flags = null)
        {
            for (int s = 0; s < src.Count; s++)
            {
                float[] xz = Local(src[s]);
                if (xz == null) continue;
                townLines.Add((kind, xz, widths != null && s < widths.Count ? widths[s] : 0f, flags != null && s < flags.Count ? flags[s] : 0));
            }
        }
        if (t == null)
        {
            // A forest map: only its footbridges (TvBridges)
            foreach (TvBridges.Span span in TvBridges.Forest(layer))
            {
                float[] xz = Local(span.xy);
                if (xz != null) townLines.Add((1, xz, span.width, span.flags));
            }
            CourseBridgeLines(Local);
            return;
        }
        Take(t.bridges, 1, t.bridgeWidths, t.bridgeFlags);
        CourseBridgeLines(Local);
        Take(t.tunnels, 2, t.tunnelWidths, t.tunnelFlags);
        // (No extra ways between a bridge's tunnels: 2026-12-11, Anders: "Jag vill ju bara ha 2 tunnlar, för det är bara 2
        // tunnlar på kartan. Men nu så har vi fått typ 6 igen")
        Take(t.stairs, 3, t.stairWidths, t.stairFlags);
        // A short stair line drawn along the top step rather than up the flight (2026-11-25, Anders: a stair in
        // Bergen stood turned 90 degrees from the map): when the land falls across the line far more than along it,
        // the flight runs across the line, as wide as the line is long. From the map's heights alone, so every piece
        // turns it the same way.
        for (int i = 0; i < townLines.Count; i++)
        {
            var l = townLines[i];
            if (l.kind != 3 || l.xz.Length != 4) continue;
            float[] c = l.xz;
            float w = l.w > 0.5f ? l.w : 2f;
            float dx = c[2] - c[0], dz = c[3] - c[1], len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.5f || len > Math.Max(4f, w * 1.3f)) continue;
            dx /= len; dz /= len;
            float mx = (c[0] + c[2]) / 2f, mz = (c[1] + c[3]) / 2f, nx = -dz, nz = dx;
            float o = len / 2f + 1.5f, a = w / 2f + 1.5f;
            float along = Math.Abs(BaseHeight(mx + dx * o, mz + dz * o) - BaseHeight(mx - dx * o, mz - dz * o));
            float across = Math.Abs(BaseHeight(mx + nx * a, mz + nz * a) - BaseHeight(mx - nx * a, mz - nz * a));
            if (across < 0.5f || across < along * 2.5f) continue;
            townLines[i] = (3, new[] { mx - nx * w / 2f, mz - nz * w / 2f, mx + nx * w / 2f, mz + nz * w / 2f }, Math.Max(1f, len), l.flags);
        }
        Take(t.canopies, 4);
        foreach (TvBridges.PathLine path in t.paths)
        {
            float[] xz = Local(path.xy);
            if (xz != null) townPaths.Add((xz, path.width, path.paved));
        }
        TvPlots plots = Plots;
        if (plots != null)
        {
            gardenPaths = new List<(float[], float, int)>();
            gardenPatios = new List<TvPlots.Patio>();
            foreach (TvPlots.Plot plot in plots.plots)
            {
                if (plot.patio != null && Math.Abs(plot.patio.e - input.centerE) < R + 8f && Math.Abs(plot.patio.n - input.centerN) < R + 8f) gardenPatios.Add(plot.patio);
                Lead(plot.path);
                Lead(plot.drive);
            }
            void Lead(TvPlots.Path p)
            {
                if (p == null) return;
                float ax = (float)(p.e0 - input.centerE), az = (float)(p.n0 - input.centerN), bx = (float)(p.e1 - input.centerE), bz = (float)(p.n1 - input.centerN);
                if (Math.Min(ax, bx) >= R + 8f || Math.Max(ax, bx) <= -R - 8f || Math.Min(az, bz) >= R + 8f || Math.Max(az, bz) <= -R - 8f) return;
                // (from the edge of the asphalt as it is drawn: a street's line may reach in over the garden's outline)
                float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)), from = 0f;
                for (float s = 0f; s < len; s += 0.2f)
                {
                    float x = ax + (bx - ax) * s / len, z = az + (bz - az) * s / len;
                    foreach (var (c, w, paved) in townPaths)
                        for (int q = 0; q + 3 < c.Length; q += 2)
                            if (DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out _, out _) < Math.Max(0.6f, Math.Min(paved ? 8f : 3f, w / 2f)) + 0.05f) from = s + 0.2f;
                }
                if (len - from < (p.width > 2.2f ? 5f : 1f)) return;
                gardenPaths.Add((new[] { ax + (bx - ax) * from / len, az + (bz - az) * from / len, bx, bz }, p.width, p.look));
            }
        }
        foreach (float[] edge in t.pavedEdges)
        {
            float[] xz = Local(edge);
            if (xz != null) townEdges.Add(xz);
        }
    }

    // Under the deck of a bridge (not its last metre and a half at each end, where it meets the ground)
    bool UnderBridgeDeck(float x, float z)
    {
        if (townLines == null) return false;
        foreach (var l in townLines)
            if (l.kind == 1 && TvBridges.UnderDeck(l.xz, BridgeWidth(l.w), x, z, -0.1f)) return true;
        return false;
    }

    // Beside the deck of a bridge made from a path over water (TvBridges.OverWater): water, whatever the 2 m cells say
    bool BridgeWater(float x, float z)
    {
        if (townLines == null) return false;
        foreach (var l in townLines)
        {
            if (l.kind != 1) continue;
            if (WaterAcross(l.xz, BridgeWidth(l.w) / 2f, x, z)) return true;
            if ((l.flags & TvBridges.OverWater) == 0) continue;
            // Under the deck; beside it only where the map has water round about (2026-11-25, Anders: the water
            // ran in over the land and the paving beside a bridge, past its fences)
            // (2026-11-25, round 2: blue squares of water lay on the land at a bridge's ends: under the deck only
            // where the map has water near, never on the paving or land the bridge starts from)
            if (!TvBridges.UnderDeck(l.xz, BridgeWidth(l.w), x, z, 3f)) continue;
            float wet = KindWeight(x, z, WorldCell.Water);
            if (PavedWeight(x, z) > 0.3f && wet < 0.5f) continue;
            if (TvBridges.UnderDeck(l.xz, BridgeWidth(l.w), x, z, 0.3f) && wet > 0.15f) return true;
            if (wet > 0.5f && Base(CellAt(x, z)) == WorldCell.Water) return true;
        }
        return false;
    }

    // Under a deck with water on both sides of it: the water goes on under it, on one level right across, whatever the map
    // draws there (the bridge's own paving). 2026-12-26, Anders on the Tranås bridge at 1563,2049: under it lay a strip of
    // dug-out ground between two waters, "jag vill gärna att vattnet ska bara fortsätta ... samma höjd rätt över"
    bool WaterAcross(float[] c, float half, float x, float z, float beyond = 1f)
    {
        if (!TvBridges.UnderDeck(c, half * 2f, x, z, beyond)) return false;
        float best = float.MaxValue, px = 0f, pz = 0f, ux = 1f, uz = 0f;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float d = DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out float qx, out float qz);
            float dx = c[q + 2] - c[q], dz = c[q + 3] - c[q + 1], l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (d >= best || l < 0.01f) continue;
            best = d; px = qx; pz = qz; ux = dx / l; uz = dz / l;
        }
        for (int side = -1; side <= 1; side += 2)
        {
            // (just beside the deck, or a metre further out: a strip of the bridge's paving often reaches past its sides)
            bool wet = false;
            for (float o = half + 1f; o <= half + 2.6f && !wet; o += 0.8f) wet = KindWeight(px - uz * o * side, pz + ux * o * side, WorldCell.Water) > 0.5f;
            if (!wet) return false;
        }
        return true;
    }

    // The same under any of the bridges
    bool WaterAcross(float x, float z, float beyond)
    {
        if (townLines == null) return false;
        foreach (var l in townLines)
            if (l.kind == 1 && WaterAcross(l.xz, BridgeWidth(l.w) / 2f, x, z, beyond)) return true;
        return false;
    }

    // Metres to the nearest line of a kind (99 when none is near)
    float TownLineDist(float x, float z, int kind)
    {
        float best = 99f;
        foreach (var l in townLines)
        {
            if (l.kind != kind) continue;
            for (int q = 0; q + 3 < l.xz.Length; q += 2)
                best = Math.Min(best, DistSeg(x, z, l.xz[q], l.xz[q + 1], l.xz[q + 2], l.xz[q + 3], out _, out _));
        }
        return best;
    }

    // Under a tunnel's roof, between its mouths and inside its walls (not out past its ends)
    bool UnderTunnelLine(float x, float z)
    {
        if (townLines == null) return false;
        foreach (var l in townLines)
        {
            if (l.kind != 2) continue;
            float half = Math.Min(1.8f, l.w > 0.5f ? l.w / 2f : 1.5f);
            for (int q = 0; q + 3 < l.xz.Length; q += 2)
            {
                float ax = l.xz[q], az = l.xz[q + 1], dx = l.xz[q + 2] - ax, dz = l.xz[q + 3] - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.01f) continue;
                dx /= len; dz /= len;
                float t = (x - ax) * dx + (z - az) * dz, o = Math.Abs(-(x - ax) * dz + (z - az) * dx);
                bool first = q == 0, last = q + 4 >= l.xz.Length;
                if (t >= (first ? 1f : 0f) && t <= len - (last ? 1f : 0f) && o <= half) return true;
            }
        }
        return false;
    }

    // Whether a flight of stairs crosses a wall that runs along (dx, dz) at a point, not only ends at it or runs beside it
    bool StairsThrough(float x, float z, float dx, float dz)
    {
        TownLines();
        foreach (var l in townLines)
        {
            if (l.kind != 3) continue;
            float half = (l.w > 0.5f ? l.w : 2f) / 2f, whole = 0f, at = -1f;
            for (int q = 0; q + 3 < l.xz.Length; q += 2)
            {
                float sx = l.xz[q + 2] - l.xz[q], sz = l.xz[q + 3] - l.xz[q + 1], len = (float)Math.Sqrt(sx * sx + sz * sz);
                if (len < 0.05f) continue;
                sx /= len; sz /= len;
                float px = x - l.xz[q], pz = z - l.xz[q + 1], t = px * sx + pz * sz;
                if (t >= 0f && t <= len && Math.Abs(-px * sz + pz * sx) <= half && Math.Abs(sx * dx + sz * dz) < 0.6f) at = whole + t;
                whole += len;
            }
            if (at > 0.4f && at < whole - 0.4f) return true;
        }
        return false;
    }

    // A fence or a hedge beside a tunnel, a bridge or stairs as a solid of its own: the map leaves the whole band of such a
    // way open, its fences too (RunTerrain.Crosses), and a runner went through the railing down the steps (2026-12-23)
    void WayBlock(float ax, float ay, float az, float bx, float by, float bz, float half, float high)
    {
        if (input.town == null) return;
        float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz), mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
        if (len < 0.05f || !Inside(mx, mz, 1f)) return;
        TownLines();
        bool steps = StairDist(mx, mz) < 1.6f;
        if (!steps && InTunnel(mx, mz, 1.6f) == null && TownLineDist(mx, mz, 1) > 1.6f) return;
        if (steps && StairsThrough(mx, mz, dx / len, dz / len)) return;
        world.AddBlock(ax, az, bx, bz, half, ay - 0.3f, by - 0.3f, ay + high, by + high);
    }

    // Metres from the edge of the nearest stairs (their width taken off; 99 when none is near)
    float StairDist(float x, float z)
    {
        float best = 99f;
        foreach (var l in townLines)
        {
            if (l.kind != 3) continue;
            float half = (l.w > 0.5f ? l.w : 2f) / 2f + 0.25f;
            for (int q = 0; q + 3 < l.xz.Length; q += 2)
                best = Math.Min(best, DistSeg(x, z, l.xz[q], l.xz[q + 1], l.xz[q + 2], l.xz[q + 3], out _, out _) - half);
        }
        return best;
    }

    // Town ground where no plant, moss cushion or litter belongs (2026-11-25, Anders: bushes on the stairs and on the
    // asphalt): stairs, bridge decks, tunnels, basins and paving
    // (edge: how near the paving's drawn edge something may stand)
    bool TownBare(float x, float z, float edge = 0.25f)
    {
        if (input.town == null) return false;
        TownLines();
        if (StairDist(x, z) < 0.6f) return true;
        if (TownLineDist(x, z, 1) < 3f || TownLineDist(x, z, 2) < 3f) return true;
        if (OnSunkWay(x, z, 0.5f)) return true;
        if (InPool(x, z, 1f) != null) return true;
        return PavedSide(x, z) > -edge;
    }

    float[] pavedSide;                  // PavedSide at the ground's corners, worked out as they are asked for (NaN: not yet)

    // How far inside the paving a place is, by the edge that is drawn (Ground's paveLevel; metres, below 0 outside)
    float PavedSide(float x, float z)
    {
        int i = Math.Max(0, Math.Min(N - 2, (int)Math.Floor(x) + R)), j = Math.Max(0, Math.Min(N - 2, (int)Math.Floor(z) + R));
        float fx = Math.Max(0f, Math.Min(1f, x + R - i)), fz = Math.Max(0f, Math.Min(1f, z + R - j));
        if (pavedSide == null) { pavedSide = new float[N * N]; for (int k = 0; k < pavedSide.Length; k++) pavedSide[k] = float.NaN; }
        float At(int k)
        {
            if (float.IsNaN(pavedSide[k]))
            {
                float side = pDist != null && pDist[k] < EdgeReach ? pLvl[k] : (PavedWeight(k % N - R, k / N - R) - 0.42f) * 2.5f;
                // (the asphalt laid along a path's or road's line, and the road over a tunnel, are paving too: grass and herbs
                // grew all over the park paths, 2026-12-26, Anders in Tranås)
                if (asphaltLevel != null) side = Math.Max(side, asphaltLevel[k]);
                if (roadLevel != null && roadLevel[k] >= 0f) side = Math.Max(side, roadLevel[k]);
                pavedSide[k] = side;
            }
            return pavedSide[k];
        }
        int a = j * N + i;
        return (At(a) * (1f - fx) + At(a + 1) * fx) * (1f - fz) + (At(a + N) * (1f - fx) + At(a + N + 1) * fx) * fz;
    }

    // Inside the outline of a canopy (a roof on posts, or a passage under a house)
    bool InsideCanopy(float x, float z)
    {
        foreach (var l in townLines)
        {
            if (l.kind != 4) continue;
            float[] c = l.xz;
            bool inside = false;
            for (int i = 0, j = c.Length / 2 - 1; i < c.Length / 2; j = i++)
            {
                float xi = c[i * 2], zi = c[i * 2 + 1], xj = c[j * 2], zj = c[j * 2 + 1];
                if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
            }
            if (inside) return true;
        }
        return false;
    }

    // A canopy or a passage under a house on the map (light grey, ISSprOM 522), from the 2D grid's ground kinds; the
    // outlines alone miss the ones whose outline ends on the house walls
    bool CanopyCell(float x, float z) => input.passable != null && input.passable.Canopy(input.centerE + x, input.centerN + z);

    // Something built stands within gap of here: a house, a canopy, a bridge, a tunnel or stairs (2026-11-20, Anders:
    // a tree grew up through a bicycle shelter). Trees, thickets and street things keep out of them.
    bool TownKeepOut(float x, float z, float gap)
    {
        if (Base(CellAt(x, z)) == WorldCell.Building) return true;
        if (gap > 0.3f)
            for (int k = 0; k < 8; k++)
            {
                float a = k * 0.785398f;
                if (Base(CellAt(x + (float)Math.Cos(a) * gap, z + (float)Math.Sin(a) * gap)) == WorldCell.Building) return true;
            }
        return BuiltKeepOut(x, z, gap);
    }

    // The same but for the houses
    bool BuiltKeepOut(float x, float z, float gap)
    {
        TownLines();
        if (InsideCanopy(x, z) || TownLineDist(x, z, 4) < gap) return true;
        if (CanopyCell(x, z)) return true;
        if (gap > 0.3f)
            for (int k = 0; k < 8; k += 2)
            {
                float a = k * 0.785398f;
                if (CanopyCell(x + (float)Math.Cos(a) * gap, z + (float)Math.Sin(a) * gap)) return true;
            }
        if (OnSunkWay(x, z, gap)) return true;
        return TownLineDist(x, z, 1) < gap + 2.5f || TownLineDist(x, z, 2) < gap + 2.5f || StairDist(x, z) < gap + 0.6f;
    }

    // ---- Heights: bridge decks are level with their ends ----

    void TownHeights()
    {
        TownLines();
        WallSegments();
        // Retaining walls first: the stairs then see the ground as it stands by the walls
        if (input.town != null) { WallSteps(); LevelBays(); StreetCorners(); LandingHeights(); }
        var plans = new List<StairPlan>();
        foreach (var l in townLines)
        {
            if (l.kind != 3) continue;
            StairPlan plan = PlanStairs(l.xz, l.w, (l.flags & TvBridges.Spiral) != 0);
            if (plan != null) { plan.spiral = (l.flags & TvBridges.Spiral) != 0; SolidLevels(plan, l.flags); plans.Add(plan); }
        }
        PlanTunnels();
        FitTunnelFloors();
        // A covered passage's levels, and the stairs down to the way under it (DeckLevels)
        foreach (TunnelPlan p in tunnelPlans) if (p.deck != null) DeckLevels(p, plans);
        // Stairs down to the way under a bridge: their low end at that way's floor (2026-12-11, Anders: the stairs ran
        // flat and then dropped a storey at the bottom, where the way under the bridge had been dug below them)
        foreach (StairPlan sp in plans) ViaductStairs(sp);
        JoinStairs(plans);
        // Every end's ground first, then every flight: one stairs' way in never digs under another flight
        // (2026-11-23, Anders: a flight hung in the air over the dug way of the stairs below it)
        foreach (StairPlan plan in plans) ShapeStairEnds(plan);
        foreach (StairPlan plan in plans) ApplyStairs(plan);
        stairPlans = plans;
        if (input.town != null) foreach (StairPlan plan in plans) StairBanks(plan);
        foreach (var l in townLines)
        {
            if (l.kind != 1) continue;
            float[] c = l.xz;
            float bh = BridgeWidth(l.w) / 2f;
            BridgeProfile bp = ProfileOf(l.xz, l.flags);
            if ((l.flags & TvBridges.Course) != 0) { CourseBridgeHeights(c, bh, bp); continue; }
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                int seg = q / 2;
                float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                float segLen = bp.along[seg + 1] - bp.along[seg];
                ForNear(ax, az, bx, bz, bh + 0.4f, (k, d, qx, qz) =>
                {
                    float t = segLen > 0.01f ? (float)Math.Sqrt((qx - ax) * (qx - ax) + (qz - az) * (qz - az)) / segLen : 0f;
                    // Beside the deck over the lake the lake's bed stays down (no spikes up to the deck's edge)
                    if (d > bh - 0.05f && wLvl != null && wLvl[k] > 0f && !float.IsNaN(lakeLevel[k])) return;
                    float deck = bp.At(bp.along[seg] + t * segLen);
                    F[k] = Lerp(deck, F[k], Sm(bh - 0.05f, bh + 0.4f, d));
                });
            }
        }
        TunnelHeights();
        // (a street eased to a bridge's roof close by took the top steps' ground with it)
        if (input.town != null) foreach (StairPlan plan in plans) ApplyStairs(plan, true);
        if (input.town != null) FillHoles();
    }

    // ---- No holes in the ground (2026-12-27) ----
    // Anders on the ML test map, by the stairs east of the bridge (2897,1520) and at the street's edge by its deck
    // (2871,1532): "one could get stuck ... see to it that one can never get stuck in holes and that there are none". The
    // walls, stairs, landings and bridges above each set the ground's corners near them, one after the other, and now and
    // then a corner or two was left at another level: on top of a terrace at the height below its wall, a pit 2 m deep
    // and 1 m wide. The map has no such pits (its smallest hollow is wider), so a hollow of a few corners is filled up
    // to where it would run over, seen on its own side of the walls. The corners on the piece's edge, which the next
    // piece has too, are looked at along the edge only, so both get the same.
    const float HoleDepth = 0.3f;
    const int HoleCorners = 8, OpenHoleCorners = 30;   // (the bigger ones only with no wall round any of it)

    void FillHoles()
    {
        WallSegments();
        bool Kept(int k)
        {
            float x = k % N - R, z = k / N - R;
            return (wLvl != null && wLvl[k] > -0.5f) || InPool(x, z, 1f) != null || InTunnel(x, z, 1.7f) != null || OnSunkWay(x, z, 1.7f)
                || HallAt(x, z, 1f) != null;
        }
        void Edge(int first, int step)
        {
            for (int i = 1; i + 1 < N; i++)
            {
                int k = first + i * step, a = k - step, b = k + step;
                float side = Math.Min(F[a], F[b]);
                if (F[k] > side - 2f * HoleDepth || Kept(k)) continue;
                if (AcrossWall(k % N - R, k / N - R, a % N - R, a / N - R) || AcrossWall(k % N - R, k / N - R, b % N - R, b / N - R)) continue;
                F[k] = side;
            }
        }
        Edge(0, 1); Edge((N - 1) * N, 1); Edge(0, N); Edge(N - 1, N);
        Notches(Kept);
        var hole = new List<int>();
        for (int j = 1; j + 1 < N; j++)
            for (int i = 1; i + 1 < N; i++)
            {
                int k = j * N + i;
                // (quick: most of the ground is flat, or has a lower corner beside it)
                float f = F[k], rise = f + HoleDepth;
                if (F[k - 1] < rise && F[k + 1] < rise && F[k - N] < rise && F[k + N] < rise) continue;
                if (F[k - 1] < f && !AcrossWall(i - R, j - R, i - 1 - R, j - R) || F[k + 1] < f && !AcrossWall(i - R, j - R, i + 1 - R, j - R)) continue;
                float level = f;
                hole.Clear();
                hole.Add(k);
                bool closed = true, walled = false;
                while (closed)
                {
                    // The lowest corner next to the hollow so far, on its side of the walls
                    int next = -1;
                    foreach (int h in hole)
                        for (int dz = -1; dz <= 1; dz++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int o = h + dz * N + dx;
                                if ((next >= 0 && F[o] >= F[next]) || hole.Contains(o)) continue;
                                if (AcrossWall(h % N - R, h / N - R, h % N + dx - R, h / N + dz - R)) { walled = true; continue; }
                                next = o;
                            }
                    if (next < 0) { closed = false; break; }       // walls all round: a shaft of the map's own
                    if (F[next] < level) break;                    // here it runs over
                    level = F[next];
                    int ni = next % N, nj = next / N;
                    int deep = 0;
                    foreach (int h in hole) if (F[h] < level - 0.15f) deep++;
                    if (deep > (walled ? HoleCorners : OpenHoleCorners)) { closed = false; break; }
                    // (up on level ground round it, or at the piece's edge: filled to here at least)
                    if (hole.Count > deep + 10 || ni == 0 || nj == 0 || ni == N - 1 || nj == N - 1) break;
                    hole.Add(next);
                }
                if (!closed || level - f < HoleDepth) continue;
                foreach (int h in hole) if (F[h] < level - 0.02f && Kept(h)) { closed = false; break; }
                if (!closed) continue;
                foreach (int h in hole) if (F[h] < level) F[h] = level;
            }
    }

    // A corner bitten out of the edge of a street that lies high over what is beside it (a bridge's deck, a terrace): five
    // corners in a row round it on the street's level, the rest far below. It is raised to the street, so the edge is whole.
    static readonly int[] RingX = { 1, 1, 0, -1, -1, -1, 0, 1 }, RingZ = { 0, 1, 1, 1, 0, -1, -1, -1 };

    void Notches(Func<int, bool> kept)
    {
        for (int j = 1; j + 1 < N; j++)
            for (int i = 1; i + 1 < N; i++)
            {
                int k = j * N + i;
                float f = F[k], over = f + 0.5f;
                int high = 0;
                bool below = false;
                for (int r = 0; r < 8; r++)
                {
                    float o = F[k + RingZ[r] * N + RingX[r]];
                    if (o > over) high++;
                    else if (o < f - 1f) below = true;
                }
                if (high < 5 || !below) continue;
                float best = float.NaN;
                for (int from = 0; from < 8; from++)
                {
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int s = 0; s < 5; s++)
                    {
                        int r = (from + s) & 7;
                        float o = F[k + RingZ[r] * N + RingX[r]];
                        lo = Math.Min(lo, o);
                        hi = Math.Max(hi, o);
                    }
                    if (lo <= over || hi - lo > 0.5f || (best >= lo)) continue;
                    bool across = false;
                    for (int s = 0; s < 5 && !across; s++)
                    {
                        int r = (from + s) & 7;
                        across = AcrossWall(i - R, j - R, i - R + RingX[r], j - R + RingZ[r]);
                    }
                    if (!across) best = lo;
                }
                if (!float.IsNaN(best) && !kept(k)) F[k] = best;
            }
    }

    // ---- Fountains and small pools on a square (2026-11-24, Anders: a fountain's water was the zigzag of the 2 m
    // cells; on the map it is a clean rectangle) ----
    // A small body of water with paving round it is a basin: a rectangle laid along the cells' own long side, with a
    // stone rim, its water inside, and a fountain in the middle. The ground under it is paving.

    class TownPool
    {
        public float cx, cz, ux, uz, ha, hb;        // middle (the piece's metres), long axis, half length and half width
        public bool Holds(float x, float z, float pad)
        {
            float dx = x - cx, dz = z - cz, a = Math.Abs(dx * ux + dz * uz), b = Math.Abs(-dx * uz + dz * ux);
            return a <= ha + pad && b <= hb + pad;
        }
    }
    List<TownPool> townPools;

    void FindPools()
    {
        if (townPools != null) return;
        townPools = new List<TownPool>();
        if (input.town == null) return;
        double c = layer.cell;
        bool IsWater(int ci, int cj) => Base(layer.At(layer.minE + (ci + 0.5) * c, layer.minN + (cj + 0.5) * c)) == WorldCell.Water;
        int i0 = (int)Math.Floor((input.centerE - R - 14 - layer.minE) / c), i1 = (int)Math.Floor((input.centerE + R + 14 - layer.minE) / c);
        int j0 = (int)Math.Floor((input.centerN - R - 14 - layer.minN) / c), j1 = (int)Math.Floor((input.centerN + R + 14 - layer.minN) / c);
        var seen = new HashSet<long>();
        // Cells of a water too big for a basin: whatever touches one is part of it. (Each piece by the shore used to walk
        // over the whole lake, half the time it took to build the old town, 2026-12-23.)
        var lake = new HashSet<long>();
        for (int cj = j0; cj <= j1; cj++)
            for (int ci = i0; ci <= i1; ci++)
            {
                long key = ((long)ci << 32) ^ (uint)cj;
                if (seen.Contains(key) || !IsWater(ci, cj)) continue;
                var cells = new List<(int i, int j)>();
                var q = new Queue<(int i, int j)>();
                q.Enqueue((ci, cj)); seen.Add(key);
                int paved = 0, rim = 0;
                bool big = false;
                while (q.Count > 0 && !big)
                {
                    var at = q.Dequeue();
                    cells.Add(at);
                    if (cells.Count > 40) big = true;
                    foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int ni = at.i + di, nj = at.j + dj;
                        long nk = ((long)ni << 32) ^ (uint)nj;
                        if (IsWater(ni, nj))
                        {
                            if (seen.Add(nk)) q.Enqueue((ni, nj));
                            else if (lake.Contains(nk)) big = true;
                            continue;
                        }
                        rim++;
                        int b = Base(layer.At(layer.minE + (ni + 0.5) * c, layer.minN + (nj + 0.5) * c));
                        if (b == WorldCell.Paved || b == WorldCell.Building) paved++;
                    }
                }
                if (big)
                {
                    foreach (var cl in cells) lake.Add(((long)cl.i << 32) ^ (uint)cl.j);
                    foreach (var cl in q) lake.Add(((long)cl.i << 32) ^ (uint)cl.j);
                    continue;
                }
                if (cells.Count < 2 || paved * 10 < rim * 6) continue;
                // The rectangle: along the cells' long axis, as big as the cells together
                double mx = 0, mz = 0;
                foreach (var cl in cells) { mx += cl.i; mz += cl.j; }
                mx /= cells.Count; mz /= cells.Count;
                double sxx = 0, szz = 0, sxz = 0;
                foreach (var cl in cells) { double dx = cl.i - mx, dz = cl.j - mz; sxx += dx * dx; szz += dz * dz; sxz += dx * dz; }
                double ang = 0.5 * Math.Atan2(2 * sxz, sxx - szz);
                // Square to the grid when it is nearly so
                double snap = Math.Round(ang / (Math.PI / 2)) * (Math.PI / 2);
                if (Math.Abs(ang - snap) < 0.2) ang = snap;
                float ux = (float)Math.Cos(ang), uz = (float)Math.Sin(ang);
                float amin = float.MaxValue, amax = float.MinValue, bmin = float.MaxValue, bmax = float.MinValue;
                foreach (var cl in cells)
                {
                    float dx = (float)(cl.i - mx), dz = (float)(cl.j - mz), a = dx * ux + dz * uz, b = -dx * uz + dz * ux;
                    amin = Math.Min(amin, a); amax = Math.Max(amax, a); bmin = Math.Min(bmin, b); bmax = Math.Max(bmax, b);
                }
                float la = (amax - amin + 1f) * (float)c, lb = (bmax - bmin + 1f) * (float)c;
                float area = cells.Count * (float)(c * c), shrink = (float)Math.Sqrt(Math.Min(1f, area / Math.Max(1f, la * lb)));
                float ca = (amax + amin) / 2f, cb = (bmax + bmin) / 2f;
                double ce = layer.minE + (mx + 0.5 + ca * ux - cb * uz) * c, cn = layer.minN + (mz + 0.5 + ca * uz + cb * ux) * c;
                townPools.Add(new TownPool
                {
                    cx = (float)(ce - input.centerE), cz = (float)(cn - input.centerN), ux = ux, uz = uz,
                    ha = Math.Max(1f, la * shrink / 2f), hb = Math.Max(0.8f, lb * shrink / 2f)
                });
            }
    }

    TownPool InPool(float x, float z, float pad)
    {
        FindPools();
        foreach (TownPool p in townPools) if (p.Holds(x, z, pad)) return p;
        return null;
    }

    // The ground round a basin: level paving, not water (the basin holds its own)
    void PoolGround()
    {
        FindPools();
        foreach (TownPool p in townPools)
        {
            float level = Plain(p.cx, p.cz);
            ForNear(p.cx - p.ux * p.ha, p.cz - p.uz * p.ha, p.cx + p.ux * p.ha, p.cz + p.uz * p.ha, p.hb + 3f, (k, d, qx, qz) =>
            {
                float x = k % N - R, z = k / N - R;
                if (!p.Holds(x, z, 3f)) return;
                if (wLvl != null && p.Holds(x, z, 2.2f)) wLvl[k] = Math.Min(wLvl[k], -1.5f);
                float dx = x - p.cx, dz = z - p.cz, a = Math.Abs(dx * p.ux + dz * p.uz) - p.ha, b = Math.Abs(-dx * p.uz + dz * p.ux) - p.hb;
                F[k] = Math.Max(a, b) <= 0.2f ? level - 0.7f : Lerp(level, F[k], Sm(0.5f, 3f, Math.Max(a, b)));
            });
        }
    }

    // The basins of the piece: a stone rim, the water, and a fountain in the middle
    void PoolShapes()
    {
        FindPools();
        TvColor stone = TvColor.Hex("#b5ada0"), rimTop = TvColor.Hex("#c7c0b3"), water = TvColor.Hex("#5b8296"), jet = TvColor.Hex("#cfe3ec");
        foreach (TownPool p in townPools)
        {
            if (!Inside(p.cx, p.cz, 0f)) continue;
            float y = Plain(p.cx, p.cz), yaw = (float)Math.Atan2(-p.uz, p.ux), A = p.ha, B = p.hb, w = 0.35f;
            var b = new TvShapeBuilder(random);
            b.Box(-A - w, -0.3f, -B - w, A + w, 0.45f, -B, stone);
            b.Box(-A - w, -0.3f, B, A + w, 0.45f, B + w, stone);
            b.Box(-A - w, -0.3f, -B, -A, 0.45f, B, stone);
            b.Box(A, -0.3f, -B, A + w, 0.45f, B, stone);
            b.Box(-A - w, 0.45f, -B - w, A + w, 0.5f, -B, rimTop);
            b.Box(-A - w, 0.45f, B, A + w, 0.5f, B + w, rimTop);
            b.Box(-A - w, 0.45f, -B, -A, 0.5f, B, rimTop);
            b.Box(A, 0.45f, -B, A + w, 0.5f, B, rimTop);
            b.Box(-A, -0.3f, -B, A, 0.3f, B, water);
            // The fountain: a pedestal, a bowl and its jet
            float s = Math.Min(1f, Math.Min(A, B) * 0.45f);
            b.Box(-0.25f * s, 0.3f, -0.25f * s, 0.25f * s, 1.1f, 0.25f * s, stone);
            b.Box(-0.7f * s, 1.1f, -0.7f * s, 0.7f * s, 1.25f, 0.7f * s, rimTop);
            b.Box(-0.08f, 1.25f, -0.08f, 0.08f, 2.1f, 0.08f, jet);
            townBuiltMesh.Add(b.Done(), p.cx, y, p.cz, 1f, 1f, 1f, yaw);
            world.solids.Add(new TvSolid { x = p.cx, z = p.cz, r = Math.Min(A, B) + w });
        }
    }

    // ---- Tunnels (2026-11-23, Anders: junk and steps inside a tunnel, a fence across its mouth, and the road over it
    // down at the tunnel's floor, so a runner went in and out onto the road sideways) ----
    // A tunnel has a clean floor, straight from one mouth to the other; nothing stands in it (no cliff, wall, fence or
    // stone of the map crossing it); the road or path over it lies on its roof, easing back down to the land along
    // the road; and wing walls hold the raised road at its mouths. The runner is either in the tunnel or up on its roof
    // (RunWorld.Tunnel, RunPlayer): two levels.

    // An opening under a bridge wider than a street (ML test: the 15 m one under the Carignano bridge)
    static bool WideOpening(TunnelPlan p) => p.viaduct && p.half > 4f;

    // The ground is cut along the middle of a tunnel's walls: its floor right up to the line, the street over it from the
    // line on, the step hidden in the wall (2026-12-12, Anders under the bridge: "det är mycket skräp på kanterna": the floor
    // rose to the street over a metre behind the wall, in a zigzag that stuck out through it)
    public const float WallMid = 0.2f;
    const float SlabWing = 0.45f;            // the slab reaches just over its walls
    const float WideRoom = 3.2f;             // a wide one's floor at least this far under its roof

    // The land under a bridge, smoothed over about 5 m: the slope the contours give, without the small bumps and dips
    // between them (2026-12-18, Anders on ML test at 2889,1509: "en liten krater ... det ska vara så jämnt här")
    float SmoothLand(float x, float z)
    {
        const float D = 2.5f;
        float sum = 0f, w = 0f;
        for (int j = -1; j <= 1; j++)
            for (int i = -1; i <= 1; i++)
            {
                float k = (2 - Math.Abs(i)) * (2 - Math.Abs(j));
                sum += k * LandHeight(x + i * D, z + j * D);
                w += k;
            }
        return sum / w;
    }
    public const float TunnelRoof = 3.4f;     // the roof's top over the floor: the walls are 2.8 m, the slab 0.6 m

    class TunnelPlan
    {
        public bool widened;            // under a whole straight bridge: out to halfway to the next opening (ViaductOf)
        public float ax, az, ux, uz, len, half, fa, fb;
        public bool underHouse;         // a passage through a house: the house stands over it, no road is raised
        public Causeway wayA, wayB;     // the road over it running on as a causeway over water, each side (or null)
        public RoadRaise raise;         // the road raised along its paving on the sides without a causeway (or null)
        // Sunk (2026-11-28, Anders: "järnvägen är helt platt ... asfalten kan gå lite under"): a railway or a road goes
        // over it at its own height, and the way through is dug down under it instead of the way above being raised.
        // A forest map's underpasses (TvUnderpasses) and a town's tunnels under a railway.
        public bool sunk, overRail;
        public float overX, overZ;      // where the way above crosses it
        public float[] rampA, rampB;    // the way under it out from each mouth, the piece's metres
        // A stretch of a bent tunnel (PlanTunnels): it runs on past the bend to the corner of its outer wall, its floor
        // level in the corner itself, so the two stretches meet at one height
        public Bent bent;               // the whole tunnel (null: a straight one)
        public int part;                // which stretch of it
        public bool joinA, joinB;       // no mouth at this end: the tunnel goes on round a bend
        public float onA, onB;          // how far past the bend it runs at each end
        public float turnA, turnB;      // the tangent of half the turn there, positive when the way turns left
        public float FlatA => joinA ? 2f * onA : 0f;
        public float FlatB => joinB ? 2f * onB : 0f;
        // Where a line o metres to its left (negative: right) begins and ends: at the mouths, or meeting the same line
        // of the next stretch in the bend
        public float SideFrom(float o) => joinA ? onA + o * turnA : skewA * Slanted(o);
        public float SideTo(float o) => joinB ? len - onB - o * turnB : len + skewB * Slanted(o);
        // A mouth at a slant (TvTown.mouthSkews): how far on along the way it lies for each metre to the left. Where a
        // point lies along the way is then counted between the slanted mouths (Along): 0 at mouth a, len at mouth b
        public float skewA, skewB, skewReach = 1e6f;
        public bool Slant => skewA != 0f || skewB != 0f;
        float Slanted(float o) => Math.Max(-skewReach, Math.Min(skewReach, o));
        public float Along(float t, float o) => AlongSlant(t, o, len, skewA, skewB, skewReach);
        public void SetSkew(float a, float b)
        {
            skewA = Math.Abs(a) * half > 0.35f && !joinA ? a : 0f;
            skewB = Math.Abs(b) * half > 0.35f && !joinB ? b : 0f;
            // (the two mouths never meet: each side keeps more than half of the length)
            float apart = Math.Abs(skewB - skewA) * (half + 2f), most = len * 0.4f;
            if (apart > most) { skewA *= most / apart; skewB *= most / apart; }
            skewReach = skewA == skewB ? 1e6f : len * 0.5f / Math.Abs(skewB - skewA);
        }
        public float FloorAt(float t)
        {
            if (bent == null) return fa + (fb - fa) * Math.Max(0f, Math.Min(1f, t / Math.Max(0.1f, len)));
            float from = FlatA, to = len - FlatB;
            return to - from < 0.1f ? (fa + fb) / 2f : fa + (fb - fa) * Math.Max(0f, Math.Min(1f, (t - from) / (to - from)));
        }
        // The top of its roof over the floor: TunnelRoof, or more under a deck with a ramp up to it (DeckPlan)
        public float rise = TunnelRoof;
        public float RoofAt(float t) => viaduct ? roofA + (roofB - roofA) * Math.Max(0f, Math.Min(1f, t / Math.Max(0.1f, len))) : FloorAt(t) + rise;
        // Under a bridge deck (TvWorldBuilderBridgeDecks): its roof the deck at each mouth, its floor the land there
        public bool onStreet;           // its roof is the town's own street over it (StreetTop)
        public bool viaduct, viaductBridge, viaductFitted, closedA, closedB;   // closed: the land outside the mouth as high as the deck
        public float roofA, roofB;
        // Its roof's rise for each metre across, to the left (a bridge deck climbing across it: 2026-12-11, Anders: "Jag
        // vill ju ha det platt. Jag vill inte ha såna hack")
        public float tilt;
        public float RoofAt(float t, float across) => RoofAt(t) + (viaduct ? tilt * across : 0f);
        // Through a hill (HillFloor): the land runs on over it at its own height, not a raised road
        public bool hill;
        public DeckPlan deck;           // a covered passage drawn by its mouths (TvTown.Deck), or null
        public bool hallGap;            // an entrance of an underpass hall (TvWorldBuilderHalls): mouth A opens into it
        public int hall = -1;           // which (hallPlans)
    }
    // A tunnel that bends as the map draws it (2026-12-12, Anders: "Tunnlarna ska inte behöva vara raka, de ska följa
    // kartan så som kartan är"): its straight stretches, in order from mouth a to mouth b
    class Bent
    {
        public float[] line;            // the whole middle line, the piece's metres
        public float len;
        public readonly List<TunnelPlan> parts = new List<TunnelPlan>();
        public TunnelPlan First => parts[0];
        public TunnelPlan Last => parts[parts.Count - 1];

        // The stretch a point is nearest to
        public TunnelPlan Near(float x, float z)
        {
            TunnelPlan best = parts[0];
            float bd = float.MaxValue;
            foreach (TunnelPlan p in parts)
            {
                float dx = x - p.ax, dz = z - p.az, t = dx * p.ux + dz * p.uz, a = Math.Abs(-dx * p.uz + dz * p.ux);
                float o = t < p.onA ? p.onA - t : t > p.len - p.onB ? t - p.len + p.onB : 0f, d = a * a + o * o;
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        // Its floor from ya at mouth a to yb at mouth b, level in the bends
        public void Floor(float ya, float yb)
        {
            float free = 0f;
            foreach (TunnelPlan p in parts) free += Math.Max(0f, p.len - p.FlatA - p.FlatB);
            float done = 0f;
            foreach (TunnelPlan p in parts)
            {
                p.fa = ya + (yb - ya) * (free > 0.1f ? done / free : 0.5f);
                done += Math.Max(0f, p.len - p.FlatA - p.FlatB);
                p.fb = ya + (yb - ya) * (free > 0.1f ? done / free : 0.5f);
            }
        }
    }
    List<TunnelPlan> tunnelPlans;

    // Where a point t along a tunnel and o to its left lies between its slanted mouths
    public static float AlongSlant(float t, float o, float len, float skewA, float skewB, float reach)
    {
        if (skewA == 0f && skewB == 0f) return t;
        o = Math.Max(-reach, Math.Min(reach, o));
        float a = skewA * o, b = len + skewB * o;
        return (t - a) * len / Math.Max(0.1f, b - a);
    }

    // The slant of a tunnel's two mouths as the map draws them (c: its line, the piece's metres)
    void MouthSlant(float[] c, TunnelPlan first, TunnelPlan last)
    {
        TvTown town = input.town;
        if (town == null || first.sunk || first.deck != null) return;
        for (int i = 0; i < town.tunnels.Count && i < town.mouthSkews.Count; i++)
        {
            float[] t = town.tunnels[i], s = town.mouthSkews[i];
            if (t.Length != c.Length || s[0] == 0f && s[1] == 0f) continue;
            if (Math.Abs(t[0] - input.centerE - c[0]) > 0.02 || Math.Abs(t[1] - input.centerN - c[1]) > 0.02
                || Math.Abs(t[t.Length - 2] - input.centerE - c[c.Length - 2]) > 0.02 || Math.Abs(t[t.Length - 1] - input.centerN - c[c.Length - 1]) > 0.02) continue;
            if (first == last) first.SetSkew(s[0], s[1]);
            else { first.SetSkew(s[0], 0f); last.SetSkew(0f, s[1]); }
            return;
        }
    }

    // The stretches of a bent tunnel
    void PlanBent(float[] c, float half)
    {
        var bent = new Bent { line = c, len = TvTown.Length(c) };
        int n = c.Length / 2 - 1;
        for (int i = 0; i < n; i++)
        {
            float ax = c[i * 2], az = c[i * 2 + 1], dx = c[i * 2 + 2] - ax, dz = c[i * 2 + 3] - az, l = Math.Max(0.05f, (float)Math.Sqrt(dx * dx + dz * dz));
            bent.parts.Add(new TunnelPlan { ax = ax, az = az, ux = dx / l, uz = dz / l, len = l, half = half, bent = bent, part = i, joinA = i > 0, joinB = i + 1 < n });
        }
        var own = new float[n];
        for (int i = 0; i < n; i++) own[i] = bent.parts[i].len;
        for (int i = 0; i + 1 < n; i++)
        {
            TunnelPlan p = bent.parts[i], q = bent.parts[i + 1];
            float turn = (float)Math.Tan(Math.Atan2(p.ux * q.uz - p.uz * q.ux, p.ux * q.ux + p.uz * q.uz) / 2.0);
            turn = Math.Max(-2f, Math.Min(2f, turn));
            p.turnB = q.turnA = turn;
            p.onB = Math.Min(half * Math.Abs(turn), own[i + 1]);
            q.onA = Math.Min(half * Math.Abs(turn), own[i]);
        }
        foreach (TunnelPlan p in bent.parts)
        {
            p.ax -= p.ux * p.onA; p.az -= p.uz * p.onA;
            p.len += p.onA + p.onB;
            tunnelPlans.Add(p);
        }
        MouthSlant(c, bent.First, bent.Last);
    }

    // A bent tunnel's floor and what lies over it, worked out for the whole of it: as for a straight one (FitTunnelFloors)
    void FitBent(Bent b)
    {
        TunnelPlan first = b.First, last = b.Last;
        float ax = b.line[0], az = b.line[1], bx = b.line[b.line.Length - 2], bz = b.line[b.line.Length - 1];
        if (ViaductOf(b)) return;
        // A railway over one of its stretches, or a street with the way coming up to it from lower land (DipUnder)
        foreach (TunnelPlan p in b.parts)
        {
            RailwayOver(p);
            if (!p.sunk) continue;
            foreach (TunnelPlan q in b.parts) { q.sunk = q.overRail = true; q.overX = p.overX; q.overZ = p.overZ; }
            break;
        }
        int house = 0, all = 0;
        for (float s = b.len * 0.2f; s <= b.len * 0.8f + 0.01f; s += 1f, all++)
        {
            TvTown.PointAlong(b.line, s / b.len, out float x, out float z, out _, out _);
            if (Base(CellAt(x, z)) == WorldCell.Building) house++;
        }
        bool underHouse = house * 3 >= all;
        TvTown.PointAlong(b.line, 0.5f, out float mx, out float mz, out _, out _);
        if (!first.sunk && !underHouse && b.len >= 4f && b.len <= 30f)
        {
            float mid = Plain(mx, mz);
            float ya = Math.Min(Plain(ax - first.ux * 5f, az - first.uz * 5f), Plain(ax - first.ux * 10f, az - first.uz * 10f));
            float yb = Math.Min(Plain(bx + last.ux * 5f, bz + last.uz * 5f), Plain(bx + last.ux * 10f, bz + last.uz * 10f));
            float drop = mid - Math.Min(ya, yb);
            if (drop >= DipMin && drop <= DipMax && Math.Max(ya, yb) <= mid + 1f)
                foreach (TunnelPlan p in b.parts) { p.sunk = true; p.overX = mx; p.overZ = mz; }
        }
        foreach (TunnelPlan p in b.parts) { p.rampA = p.rampB = null; p.wayA = p.wayB = null; p.underHouse = underHouse && !p.sunk; }
        if (!first.sunk && HillFloor(b.line, out float ha, out float hb))
        {
            foreach (TunnelPlan p in b.parts) { p.hill = true; p.underHouse = false; }
            b.Floor(ha, hb);
            return;
        }
        if (first.sunk)
        {
            first.rampA = RampOut(ax, az, -first.ux, -first.uz);
            last.rampB = RampOut(bx, bz, last.ux, last.uz);
            float y = Plain(first.overX, first.overZ) - TunnelRoof;
            b.Floor(y, y);
            return;
        }
        float sw = 0f, st = 0f, sy = 0f, stt = 0f, sty = 0f;
        for (float s = b.len * 0.15f; s <= b.len * 0.85f + 0.01f; s += 0.5f)
        {
            TvTown.PointAlong(b.line, s / b.len, out float x, out float z, out _, out _);
            float y = Plain(x, z);
            sw += 1f; st += s; sy += y; stt += s * s; sty += s * y;
        }
        float den = sw * stt - st * st, slope = Math.Abs(den) > 1e-4f ? (sw * sty - st * sy) / den : 0f;
        slope = Math.Max(-0.125f, Math.Min(0.125f, slope));
        float fa = (sy - slope * st) / Math.Max(1f, sw), fb = fa + slope * b.len;
        if (underHouse)
        {
            float ya = Plain(ax - first.ux * 1.5f, az - first.uz * 1.5f), yb = Plain(bx + last.ux * 1.5f, bz + last.uz * 1.5f);
            if (Math.Abs(yb - ya) <= b.len * 0.125f) { fa = ya; fb = yb; }
        }
        b.Floor(fa, fb);
    }

    // A tunnel through a hill (2026-12-12, ML test 3121,3013 and 3051,3294, Bergen 2308,5032: the floor was fitted to
    // the land over the tunnel, up on the hill, 30 m over its own mouths): its floor runs straight from the land outside
    // one mouth to the land outside the other, where the hill stands a tunnel's height or more over that line and the
    // way is no steeper than 1 in 8. line: its middle line, the piece's metres
    bool HillFloor(float[] line, out float ya, out float yb)
    {
        TvTown.EndWays(line, out float ux, out float uz, out float vx, out float vz);
        int n = line.Length;
        float len = TvTown.Length(line);
        ya = Plain(line[0] - ux * 3f, line[1] - uz * 3f);
        yb = Plain(line[n - 2] + vx * 3f, line[n - 1] + vz * 3f);
        // (the end of a branch: the floor of the way it opens into, not the street over that)
        float E(float x, float z, float y) => input.town != null && input.town.BranchEnd((float)(x + input.centerE), (float)(z + input.centerN), out float ax, out float az, out float bx, out float bz, out float f)
            ? Lerp(Plain((float)(ax - input.centerE), (float)(az - input.centerN)), Plain((float)(bx - input.centerE), (float)(bz - input.centerN)), f) : y;
        ya = E(line[0], line[1], ya);
        yb = E(line[n - 2], line[n - 1], yb);
        if (len < 20f || Math.Abs(yb - ya) > len * 0.125f) return false;
        var over = new List<float>();
        for (float s = len * 0.2f; s <= len * 0.8f; s += 1f)
        {
            TvTown.PointAlong(line, s / len, out float x, out float z, out _, out _);
            over.Add(Plain(x, z) - ya - (yb - ya) * s / len);
        }
        over.Sort();
        // (a long one runs from mouth to mouth under any hill on its way, whatever valley it crosses besides)
        if (len >= 60f) return over[over.Count - 1 - over.Count / 10] >= TunnelRoof;
        return over[over.Count / 2] >= TunnelRoof && over[over.Count / 5] >= 1f;
    }

    // The top of what lies over a tunnel through a hill: the land, or its roof where that stands higher
    // (stairs up over it lie in that land as in any other: their own slope, not the land's bumps through the steps; 2027-01-02)
    float HillTop(TunnelPlan p, float t, float x, float z) => Math.Max(p.RoofAt(t), BesideStairs(x, z, BaseHeight(x, z) - baseHeight));

    // A flight that lies over a way under the street or the hill there, not in it: its steps stand on its own slope. The ground
    // under it is that way's floor, and the steps lay down there out of sight (2027-01-02, ML test at 3093,3284)
    bool FlightOver(StairPlan flight, float level, float x, float z)
    {
        if (flight == null || flight.solid || tunnelPlans == null) return false;
        TunnelPlan p = InTunnel(x, z, 0.3f);
        if (p == null || p.deck != null || p.hallGap) return false;
        float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux;
        return level > p.RoofAt(p.Along(dx * p.ux + dz * p.uz, o)) - 1f;
    }

    // The land over a tunnel through a hill, above a point (NaN: no such tunnel there)
    float HillOver(float x, float z)
    {
        if (tunnelPlans == null) return float.NaN;
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (!p.hill) continue;
            float dx = x - p.ax, dz = z - p.az, t = p.Along(dx * p.ux + dz * p.uz, -dx * p.uz + dz * p.ux);
            if (t >= 0f && t <= p.len && Math.Abs(-dx * p.uz + dz * p.ux) <= p.half + 1.8f) return HillTop(p, t, x, z);
        }
        return float.NaN;
    }

    // The ground a house stands on: over a tunnel through a hill the hill, not the tunnel's floor
    float StandH(float x, float z)
    {
        float over = HillOver(x, z), h = H(x, z);
        return float.IsNaN(over) ? h : Math.Max(h, over);
    }

    // That land as built: the ground is dug down to the tunnel's floor, so a sheet of it lies over the tunnel and its
    // walls, at the land's height and in its colour, with a face of earth down to the roof over each mouth
    void HillLid(TunnelPlan p)
    {
        // (out past the corners of the ground let down beside its walls, TunnelHeights: on land as it is)
        float edge = p.half + 2.9f;
        float from = Math.Min(p.SideFrom(edge), p.SideFrom(-edge)), to = Math.Max(p.SideTo(edge), p.SideTo(-edge));
        int along = Math.Max(1, (int)Math.Ceiling((to - from) * 1.5f)), across = Math.Max(2, (int)Math.Ceiling(3f * edge));
        TvMesh m = townBuiltMesh;
        float[] At(int i, int k)
        {
            // (across: between the same two edges all the way, which turn with the way in a bend)
            float o = -edge + 2f * edge * k / across, s0 = p.SideFrom(o), s1 = p.SideTo(o), t = s0 + (s1 - s0) * i / along;
            float x = p.ax + p.ux * t - p.uz * o, z = p.az + p.uz * t + p.ux * o;
            // (up to a wall beside the tunnel, not out over the lower ground at its foot; 2027-01-02, Oslo 5293,4294)
            float inner = Math.Sign(o) * Math.Min(Math.Abs(o), p.half);
            if (AcrossWall(p.ax + p.ux * t - p.uz * inner, p.az + p.uz * t + p.ux * inner, x, z))
                for (float w = Math.Abs(inner); w < Math.Abs(o); w += 0.1f)
                {
                    float q = Math.Sign(o) * (w + 0.1f);
                    if (!AcrossWall(p.ax + p.ux * t - p.uz * inner, p.az + p.uz * t + p.ux * inner, p.ax + p.ux * t - p.uz * q, p.az + p.uz * t + p.ux * q)) continue;
                    o = Math.Sign(o) * w;
                    x = p.ax + p.ux * t - p.uz * o; z = p.az + p.uz * t + p.ux * o;
                    return new[] { x, HillTop(p, p.Along(t, o), x, z) + 0.05f, z };
                }
            // (never under the ground beside the tunnel: its walls' edges stood up through the sheet as grey points; 2027-01-02)
            float land = Math.Abs(o) > p.half + 1.85f ? BesideStairs(x, z, BaseHeight(x, z) - baseHeight) : HillTop(p, p.Along(t, o), x, z);
            return new[] { x, Math.Max(land, H(x, z)) + 0.05f, z };
        }
        for (int i = 0; i < along; i++)
            for (int k = 0; k < across; k++)
            {
                float[] a = At(i, k), b = At(i + 1, k), c = At(i + 1, k + 1), d = At(i, k + 1);
                float cx = (a[0] + c[0]) / 2f, cz = (a[2] + c[2]) / 2f;
                if (!Inside(cx, cz, 0f)) continue;
                float ex = b[0] - a[0], ey = b[1] - a[1], ez = b[2] - a[2], fx = d[0] - a[0], fy = d[1] - a[1], fz = d[2] - a[2];
                float nx = ey * fz - ez * fy, ny = ez * fx - ex * fz, nz = ex * fy - ey * fx, nl = Math.Max(1e-4f, (float)Math.Sqrt(nx * nx + ny * ny + nz * nz));
                if (ny < 0f) nl = -nl;
                nx /= nl; ny /= nl; nz /= nl;
                // (its look: the ground's beside the tunnel on that side, as the map's cells here are the tunnel's own floor; paving
                // or grass, with the grain the ground has, where it was one smooth colour; 2027-01-02)
                float side = (k < across / 2 ? -1f : 1f) * (edge + 1.5f) + (cx - p.ax) * p.uz - (cz - p.az) * p.ux;
                int kind = Base(SmoothCell(cx - p.uz * side, cz + p.ux * side));
                bool paving = kind == WorldCell.Paved || kind == WorldCell.Building || kind == WorldCell.Water;
                TvMesh lid = paving ? HallRoofMesh() : LidMesh();
                int Put(float[] v)
                {
                    float gx = v[0] + ox, gz = v[2] + oz, f = TvRandom.Patches(gx * 0.12f, gz * 0.12f), f2 = TvRandom.Noise(gx * 0.9f, gz * 0.9f);
                    TvColor col = paving ? TownPaved(gx, gz).Shade(0.95f + f2 * 0.08f).Shade(0.95f + f2 * 0.06f)
                        : (kind == WorldCell.RoughOpen || kind == WorldCell.RoughOpenTrees ? Rough.Lerp(RoughGreen, f)
                            : kind == WorldCell.Open || kind == WorldCell.OpenTrees ? TownGrass.Lerp(LawnLight, f)
                            : kind == WorldCell.LightGreen || kind == WorldCell.Green || kind == WorldCell.DarkGreen ? MidGreen : Lawn.Lerp(LawnLight, f)).Shade(0.86f + f2 * 0.24f);
                    return lid.Vertex(v[0], v[1], v[2], nx, ny, nz, col);
                }
                int ia = Put(a), ib = Put(b), ic = Put(c), id = Put(d);
                // (seen from above, as the ground)
                if (ez * fx - ex * fz > 0f) lid.triangles.AddRange(new[] { ia, ib, ic, ia, ic, id });
                else lid.triangles.AddRange(new[] { ia, ic, ib, ia, id, ic });
            }
        // The earth over each mouth, and along the sides where the ground beside lies a little lower
        foreach (int end in new[] { 0, along })
        {
            if (end == 0 ? p.joinA : p.joinB) continue;
            for (int k = 0; k < across; k++)
            {
                float[] a = At(end, k), b = At(end, k + 1);
                float y = p.RoofAt(end == 0 ? 0f : p.len) - 0.1f, s = end == 0 ? -1f : 1f;
                if (Math.Max(a[1], b[1]) < y + 0.1f || !Inside((a[0] + b[0]) / 2f, (a[2] + b[2]) / 2f, 0f)) continue;
                int ia = m.Vertex(a[0], a[1], a[2], p.ux * s, 0f, p.uz * s, StepFace), ib = m.Vertex(b[0], b[1], b[2], p.ux * s, 0f, p.uz * s, StepFace);
                int ic = m.Vertex(b[0], y, b[2], p.ux * s, 0f, p.uz * s, StepFace), id = m.Vertex(a[0], y, a[2], p.ux * s, 0f, p.uz * s, StepFace);
                m.triangles.AddRange(new[] { ia, ib, ic, ia, ic, id, ia, ic, ib, ia, id, ic });
            }
        }
    }

    // The ground of the tunnels' floors, last: what each stretch set beside itself (its roof's level behind its walls, the
    // land eased up to a railway over it) does not stand in the next one, nor in another tunnel beside it
    void TunnelFloorsWin()
    {
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (p.sunk || p.deck != null) continue;
            ForNear(p.ax, p.az, p.ax + p.ux * p.len, p.az + p.uz * p.len, p.half + WallMid + 0.1f, (k, d, qx, qz) =>
            {
                float x = k % N - R, z = k / N - R, dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o), a = Math.Abs(o);
                if (t < 0f || t > p.len || a > p.half + WallMid) return;
                // (two ways crossing at different heights: as they were)
                foreach (TunnelPlan q in tunnelPlans)
                {
                    if (q == p || q.bent != null && q.bent == p.bent) continue;
                    float ex = x - q.ax, ez = z - q.az, eo = -ex * q.uz + ez * q.ux, et = q.Along(ex * q.ux + ez * q.uz, eo);
                    if (et >= 0f && et <= q.len && Math.Abs(eo) <= q.half + WallMid) return;
                }
                float floor = WideOpening(p) ? Math.Min(SmoothLand(x, z), p.RoofAt(t) - WideRoom) : p.FloorAt(t);
                // (a straight one: the way easing down to another's mouth just outside its own stays)
                F[k] = p.bent != null ? floor : Math.Min(F[k], floor);
            });
        }
    }

    void PlanTunnels()
    {
        if (tunnelPlans != null) return;
        tunnelPlans = new List<TunnelPlan>();
        TownLines();
        PlanHalls();
        foreach (var l in townLines)
        {
            if (l.kind != 2) continue;
            float[] c = l.xz;
            float ax = c[0], az = c[1], bx = c[c.Length - 2], bz = c[c.Length - 1];
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            // (An underpass hall's entrance is a short way, 1.2 m through its gap: it is kept; 2026-12-08, Bergen: its
            // ramps were never dug, a 3.4 m step at every entrance)
            if (len < 2f && ((l.flags & TvTown.TunnelHallGap) == 0 || len < 0.5f) && (c.Length <= 4 || TvTown.Length(c) < 2f)) continue;
            if (c.Length > 4 && (l.flags & (TvTown.TunnelHallGap | TvTown.TunnelSunk)) == 0) { PlanBent(c, TunnelWidth(l.w) / 2f); continue; }
            var p = new TunnelPlan { ax = ax, az = az, ux = (bx - ax) / len, uz = (bz - az) / len, len = len, half = TunnelWidth(l.w) / 2f };
            p.deck = DeckOf(p);
            if (p.deck != null) p.half = p.deck.d.width / 2f;
            if (p.deck == null && (l.flags & TvTown.TunnelHallGap) != 0)
            {
                // An entrance of an underpass hall (TvTown.UnderpassRings): dug down to the hall's floor, its ramp out
                // of the outer mouth only; the floor from the hall's middle, so the hall and all its entrances agree
                int hi = l.flags >> 8;
                TvTown.Hall h = hi < input.town.halls.Count ? input.town.halls[hi] : null;
                p.sunk = true;
                p.hallGap = true;
                p.hall = hi;
                p.overX = h != null ? (float)(h.cx - input.centerE) : (ax + bx) / 2f;
                p.overZ = h != null ? (float)(h.cz - input.centerN) : (az + bz) / 2f;
                p.rampA = null;
                p.rampB = RampOut(bx, bz, p.ux, p.uz);
            }
            else if (p.deck == null && (l.flags & TvTown.TunnelSunk) != 0)
            {
                // A way through an underpass hall (TvTown.UnderpassRings): dug down under the street
                p.sunk = true;
                p.overX = (ax + bx) / 2f;
                p.overZ = (az + bz) / 2f;
                p.rampA = RampOut(ax, az, -p.ux, -p.uz);
                p.rampB = RampOut(bx, bz, p.ux, p.uz);
            }
            MouthSlant(c, p, p);
            tunnelPlans.Add(p);
        }
        if (input.town != null) return;
        // A forest map: its underpasses (TvUnderpasses), all sunk
        foreach (TvUnderpasses.Underpass u in TvUnderpasses.Forest(layer))
        {
            float ax = (float)(u.ax - input.centerE), az = (float)(u.az - input.centerN), bx = (float)(u.bx - input.centerE), bz = (float)(u.bz - input.centerN);
            if (Math.Max(ax, bx) < -R - 90f || Math.Min(ax, bx) > R + 90f || Math.Max(az, bz) < -R - 90f || Math.Min(az, bz) > R + 90f) continue;
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 1f) continue;
            tunnelPlans.Add(new TunnelPlan
            {
                ax = ax, az = az, ux = (bx - ax) / len, uz = (bz - az) / len, len = len, half = u.half, sunk = true, overRail = u.overRail,
                overX = (float)(u.overE - input.centerE), overZ = (float)(u.overN - input.centerN), rampA = LocalLine(u.rampA), rampB = LocalLine(u.rampB)
            });
        }
    }

    float[] LocalLine(float[] xy)
    {
        var c = new float[xy.Length];
        for (int i = 0; i + 1 < xy.Length; i += 2)
        {
            c[i] = (float)(xy[i] - input.centerE);
            c[i + 1] = (float)(xy[i + 1] - input.centerN);
        }
        return c;
    }

    // The floor: a straight line through the map's heights along its middle, at most 1 in 8. Fitted only once the
    // ground's base height is known (2026-11-24, Anders: tunnels stood 10 m up in the air: they were planned while the
    // lines were cleared, before Heights() set baseHeight, so the floor kept the map's raw height)
    void FitTunnelFloors()
    {
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (p.deck != null) continue;       // DeckLevels
            if (p.bent != null) { if (p.part == 0) FitBent(p.bent); continue; }
            if (!p.sunk && input.town != null && ViaductOf(p))
            {
                p.underHouse = false;
                p.wayA = p.wayB = null;
                continue;
            }
            if (!p.sunk && input.town != null) RailwayOver(p);
            if (!p.sunk && input.town != null) DipUnder(p);
            if (p.sunk)
            {
                // Level under the railway or road above: its height where it crosses, less the roof
                p.fa = p.fb = Plain(p.overX, p.overZ) - TunnelRoof;
                p.underHouse = false;
                p.wayA = p.wayB = null;
                continue;
            }
            float ax = p.ax, az = p.az, len = p.len;
            if (input.town != null && HillFloor(new[] { ax, az, ax + p.ux * len, az + p.uz * len }, out float ha, out float hb))
            {
                p.hill = true;
                p.underHouse = false;
                p.fa = ha; p.fb = hb;
                continue;
            }
            float sw = 0f, st = 0f, sy = 0f, stt = 0f, sty = 0f;
            for (float t = len * 0.15f; t <= len * 0.85f + 0.01f; t += 0.5f)
            {
                float y = Plain(ax + p.ux * t, az + p.uz * t);
                sw += 1f; st += t; sy += y; stt += t * t; sty += t * y;
            }
            int houseCells = 0, all = 0;
            for (float t = len * 0.2f; t <= len * 0.8f + 0.01f; t += 1f, all++)
                if (Base(CellAt(ax + p.ux * t, az + p.uz * t)) == WorldCell.Building) houseCells++;
            p.underHouse = houseCells * 3 >= all;
            float den = sw * stt - st * st;
            float slope = Math.Abs(den) > 1e-4f ? (sw * sty - st * sy) / den : 0f;
            slope = Math.Max(-0.125f, Math.Min(0.125f, slope));
            float mid = (sy - slope * st) / Math.Max(1f, sw);
            p.fa = mid;
            p.fb = mid + slope * len;
            // A passage under a house: level with the street at each end (2026-12-03, Anders on Tranås at 1329,1969:
            // the heights under the house rose a metre, the floor fitted to them stood a metre above the street and a
            // step at the mouth stopped the runner, an invisible wall)
            if (p.underHouse)
            {
                float ya = Plain(ax - p.ux * 1.5f, az - p.uz * 1.5f), yb = Plain(ax + p.ux * (len + 1.5f), az + p.uz * (len + 1.5f));
                if (Math.Abs(yb - ya) <= len * 0.125f) { p.fa = ya; p.fb = yb; }
            }
            p.wayA = FindCauseway(p, -1f);
            p.wayB = FindCauseway(p, 1f);
        }
        HallFloors();
    }

    // A town's tunnel whose way comes up to it from lower land (2026-12-05, Anders on Bergen at 2052,3769: "här ska
    // vara en tunnel igenom ... nu går det bara upp till toppen av bron"): the contours run over the street on top,
    // so the land under the middle is the street's height and the way below lies a storey lower on at least one side.
    // Fitting the floor to the land under the middle put the way below up at the street's height and raised the street
    // a whole storey over that with ramps (jagged asphalt on the bridge). Instead the street keeps its own height and
    // the way under is dug down (sunk) to a storey below it, with ramps out of both mouths to its own land. Not a
    // passage under a house, nor a short one (a footpath under a road keeps the old plan).
    void DipUnder(TunnelPlan p)
    {
        // Only a crossing under one street (a long tunnel through a hill keeps its floor along the land)
        if (p.deck != null || p.len < 4f || p.len > 30f) return;
        float ex = p.ax + p.ux * p.len, ez = p.az + p.uz * p.len;
        float mx = p.ax + p.ux * p.len / 2f, mz = p.az + p.uz * p.len / 2f;
        int houseCells = 0, all = 0;
        for (float t = p.len * 0.2f; t <= p.len * 0.8f + 0.01f; t += 1f, all++)
            if (Base(CellAt(p.ax + p.ux * t, p.az + p.uz * t)) == WorldCell.Building) houseCells++;
        if (houseCells * 3 >= all) return;
        float mid = Plain(mx, mz);
        // The land the way below runs on, a little out from each mouth (lowest of two distances, past the wing walls)
        float ya = Math.Min(Plain(p.ax - p.ux * 5f, p.az - p.uz * 5f), Plain(p.ax - p.ux * 10f, p.az - p.uz * 10f));
        float yb = Math.Min(Plain(ex + p.ux * 5f, ez + p.uz * 5f), Plain(ex + p.ux * 10f, ez + p.uz * 10f));
        // Lower land on one side, a storey or a little more; and the other side not higher than the street (a way that
        // just climbs on through is not dug)
        float drop = mid - Math.Min(ya, yb);
        if (drop < DipMin || drop > DipMax || Math.Max(ya, yb) > mid + 1f) return;
        p.sunk = true;
        p.overX = mx;
        p.overZ = mz;
        p.rampA = RampOut(p.ax, p.az, -p.ux, -p.uz);
        p.rampB = RampOut(ex, ez, p.ux, p.uz);
    }

    // The way up out of a sunk town tunnel's mouth (x, z), going out along (dx, dz). 2026-12-08, Anders on Bergen
    // (3041,1814 and the underpass hall at the finish): the ramp was dug straight on out of the mouth, 37 m, into
    // houses and against the map's own walls, where the map draws the way up as stairs a little to the side.
    //  - Stairs on the map starting near the mouth and leading away from it: the way runs to them and up along them,
    //    and ends at their top (the stairs climb to the land; no cut on past them).
    //  - Else the straightest way out that the map leaves open (no house, no wall or fence across it), turning up to
    //    90 degrees; it ends where something stands in the way.
    // From the whole map's lines (TvTown, WorldLayer), so every piece digs the same ramp.
    const float RampWant = 20f;         // metres of open way a ramp out of a mouth looks for
    float[] RampOut(float x, float z, float dx, float dz)
    {
        float[] best = null;
        float bestD = 8f;
        TvTown t = input.town;
        // Straight out the mouth is walled in close by: stairs beside it may be the way up (else a straight way is kept,
        // Oslo 7506,5563: its ramp turned onto stairs at the side and its wall stood across the way on)
        bool cramped = OpenAlong(x, z, dx, dz, RampWant) < 6f;
        if (t != null)
            foreach (float[] raw in t.stairs)
            {
                if (raw.Length < 4) continue;
                float ax0 = (float)(raw[0] - input.centerE), az0 = (float)(raw[1] - input.centerN);
                float bx0 = (float)(raw[raw.Length - 2] - input.centerE), bz0 = (float)(raw[raw.Length - 1] - input.centerN);
                for (int end = 0; end < 2; end++)
                {
                    float nx0 = end == 0 ? ax0 : bx0, nz0 = end == 0 ? az0 : bz0, fx = end == 0 ? bx0 : ax0, fz = end == 0 ? bz0 : az0;
                    float d = (float)Math.Sqrt((nx0 - x) * (nx0 - x) + (nz0 - z) * (nz0 - z));
                    if (d >= bestD) continue;
                    // Leading away from the tunnel: its far end further out than its near end, and not back behind the mouth
                    // (stairs starting right at the mouth may turn off to the side: ML test south hall, the stairs
                    // from the entrance's walled pit run along the hall's wall, 2026-12-11)
                    float lead = (fx - nx0) * dx + (fz - nz0) * dz, flen = (float)Math.Sqrt((fx - nx0) * (fx - nx0) + (fz - nz0) * (fz - nz0));
                    bool beside = cramped && d < 3.5f && lead > -0.5f * flen;
                    if ((lead < 0.3f && !beside) || (fx - x) * dx + (fz - z) * dz < 1f) continue;
                    bestD = d;
                    best = new[] { nx0, nz0, fx, fz };
                }
            }
        if (best != null)
        {
            var pts = new List<float> { x, z };
            float lx = x, lz = z;
            foreach (int i in new[] { 0, 2 })
            {
                float sx = best[i] - lx, sz = best[i + 1] - lz;
                if (sx * sx + sz * sz < 0.25f) continue;
                pts.Add(best[i]); pts.Add(best[i + 1]);
                lx = best[i]; lz = best[i + 1];
            }
            if (pts.Count >= 4) return pts.ToArray();
        }
        // The straightest open way out
        float bestLen = -1f, bx = dx, bz = dz;
        foreach (float deg in new[] { 0f, 15f, -15f, 30f, -30f, 45f, -45f, 60f, -60f, 75f, -75f, 90f, -90f })
        {
            float a = deg * (float)Math.PI / 180f, c = (float)Math.Cos(a), sn = (float)Math.Sin(a);
            float ux = dx * c - dz * sn, uz = dx * sn + dz * c;
            float open = OpenAlong(x, z, ux, uz, RampWant);
            if (open > bestLen + 0.5f) { bestLen = open; bx = ux; bz = uz; }
            if (open >= RampWant) break;
        }
        float len = Math.Max(2f, bestLen);
        return new[] { x, z, x + bx * len, z + bz * len };
    }

    // How far from (x, z) along (ux, uz) the map leaves the way open, up to max: to the first house or the first wall,
    // fence or other line nobody crosses (the piece's metres)
    // Within half a metre of one of the map's multi-level tag lines (map metres)
    bool OnTag(double e, double n)
    {
        TvTown t = input.town;
        if (t == null) return false;
        foreach (float[] g in t.tags)
            for (int q = 0; q + 3 < g.Length; q += 2)
                if (DistSeg((float)e, (float)n, g[q], g[q + 1], g[q + 2], g[q + 3], out _, out _) < 0.5f) return true;
        return false;
    }

    float OpenAlong(float x, float z, float ux, float uz, float max)
    {
        double e0 = x + input.centerE, n0 = z + input.centerN;
        float open = max;
        // Houses and water, every half metre (from 1 m out: the mouth itself may touch a wall's cell)
        for (float s = 1f; s <= max; s += 0.5f)
        {
            int b = layer.At(e0 + ux * s, n0 + uz * s) & WorldCell.BaseMask;
            if (b == WorldCell.Building || b == WorldCell.Water) { open = s - 0.5f; break; }
        }
        if (layer.lines == null) return open;
        double e1 = e0 + ux * open, n1 = n0 + uz * open;
        foreach (WorldLine l in layer.lines)
        {
            switch (l.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.Fence: case WorldLineKind.HighFence:
                case WorldLineKind.Hedge: case WorldLineKind.Barrier: case WorldLineKind.Cliff:
                    break;
                default:
                    continue;
            }
            if (l.xy == null || l.maxE < Math.Min(e0, e1) || l.minE > Math.Max(e0, e1) || l.maxN < Math.Min(n0, n1) || l.minN > Math.Max(n0, n1)) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2)
            {
                double sx = l.xy[q + 2] - l.xy[q], sz = l.xy[q + 3] - l.xy[q + 1];
                double den = ux * sz - uz * sx;
                if (Math.Abs(den) < 1e-9) continue;
                double qx = l.xy[q] - e0, qz = l.xy[q + 1] - n0;
                double tt = (qx * sz - qz * sx) / den, u = (qx * uz - qz * ux) / den;
                if (u < 0 || u > 1 || tt < 0.6 || tt > open) continue;
                // A multi-level tag across the mouth is drawn as a wall the 2D map keeps closed, not one the ramp stops at
                // (2026-12-11, ML test K1: its ramp was cut to half a metre by its own tag)
                if (OnTag(e0 + ux * tt, n0 + uz * tt)) continue;
                open = (float)tt - 0.3f;
            }
        }
        return Math.Max(0f, open);
    }

    const float DipMin = 2f, DipMax = 6f;   // how much lower the way below lies than the street over the middle, on one side

    // A town's tunnel with a railway over its middle (2026-11-28, Anders: the railway rose up a ramp over the tunnel;
    // a railway is flat): sunk under the railway, its way straight on out of both mouths. From the map's lines, so
    // every piece agrees.
    void RailwayOver(TunnelPlan p)
    {
        float ex = p.ax + p.ux * p.len, ez = p.az + p.uz * p.len;
        foreach (WorldLine l in layer.lines)
        {
            if (l.kind != WorldLineKind.Railway || l.xy == null) continue;
            float lx0 = (float)(l.minE - input.centerE), lx1 = (float)(l.maxE - input.centerE), lz0 = (float)(l.minN - input.centerN), lz1 = (float)(l.maxN - input.centerN);
            if (lx1 < Math.Min(p.ax, ex) - 2f || lx0 > Math.Max(p.ax, ex) + 2f || lz1 < Math.Min(p.az, ez) - 2f || lz0 > Math.Max(p.az, ez) + 2f) continue;
            for (int q = 0; q + 3 < l.xy.Length; q += 2)
            {
                float cx = (float)(l.xy[q] - input.centerE), cz = (float)(l.xy[q + 1] - input.centerN);
                float dx = (float)(l.xy[q + 2] - input.centerE), dz = (float)(l.xy[q + 3] - input.centerN);
                float rx = ex - p.ax, rz = ez - p.az, sx = dx - cx, sz = dz - cz, den = rx * sz - rz * sx;
                if (Math.Abs(den) < 1e-6f) continue;
                float t = ((cx - p.ax) * sz - (cz - p.az) * sx) / den, u = ((cx - p.ax) * rz - (cz - p.az) * rx) / den;
                if (t < 0.1f || t > 0.9f || u < 0f || u > 1f) continue;
                p.sunk = true;
                p.overRail = true;
                p.overX = p.ax + rx * t;
                p.overZ = p.az + rz * t;
                p.rampA = RampOut(p.ax, p.az, -p.ux, -p.uz);
                p.rampB = RampOut(ex, ez, p.ux, p.uz);
                return;
            }
        }
    }

    // The road over a tunnel where it runs on as a causeway over water (2026-11-24, Anders: the road over the Tranås
    // tunnel runs on over the water between fences; it should stay level at the tunnel's top all the way to the other
    // shore, the whole width of it with its fences, not bow down to the water like a banana or lie half on the ground)
    class Causeway
    {
        public float ext;               // how far out from the tunnel's middle line it runs over water
        public float c0, c1, w;         // its middle (along the tunnel, from the tunnel's middle) at distance s: c0 + c1 s; its width
        public float[] lo, hi;          // its land's edges at each whole metre out, along the tunnel (NaN: not known)
        public float len, half;         // the tunnel's length and half width
        public float a0, a1, b0, b1;    // its two sides (along the tunnel) at distance s: a0 + a1 s and b0 + b1 s

        // Its edges at s metres out, along the tunnel: a straight road (the 2 m cells' edges zigzag), out of the
        // tunnel's mouths at first, so the wing walls hold its sides there
        public float[] sa, sb;          // its sides at each whole metre out, smoothed, following a bend (or null)

        public void Edges(float s, out float a, out float b)
        {
            float k = Math.Max(0f, Math.Min(1f, (s - half - 2f) / 10f));
            float ra = a0 + a1 * s, rb = b0 + b1 * s;
            if (sa != null)
            {
                // The causeway bends with the road (2026-11-25, Anders: the bridge must be able to turn): its sides
                // follow the fences and shores metre by metre, smoothed, instead of one straight line
                int i = Math.Max(0, Math.Min(sa.Length - 2, (int)Math.Floor(s)));
                float f = Math.Max(0f, Math.Min(1f, s - i));
                ra = sa[i] + (sa[i + 1] - sa[i]) * f;
                rb = sb[i] + (sb[i + 1] - sb[i]) * f;
            }
            a = -len / 2f + (ra - 0.4f + len / 2f) * k;
            b = len / 2f + (rb + 0.4f - len / 2f) * k;
        }
    }

    Causeway FindCauseway(TunnelPlan p, float side)
    {
        float nx = -p.uz * side, nz = p.ux * side, mx = p.ax + p.ux * p.len / 2f, mz = p.az + p.uz * p.len / 2f;
        float reach = p.len / 2f + 10f;
        var cw = new Causeway { lo = new float[300], hi = new float[300], len = p.len, half = p.half };
        for (int i = 0; i < 300; i++) { cw.lo[i] = float.NaN; cw.hi[i] = float.NaN; }
        bool Wet(float s, float q) => Base(CellAt(mx + nx * s + p.ux * q, mz + nz * s + p.uz * q)) == WorldCell.Water;
        float last = 0f;
        var ss = new List<float>(); var cs = new List<float>(); var ws = new List<float>();
        for (int si = (int)Math.Ceiling(p.half + 3f); si < 300; si++)
        {
            float s = si;
            float lo = float.NaN, hi = float.NaN;
            if (!Wet(s, 0f))
            {
                for (float q = 0.5f; q <= reach; q += 0.5f) if (Wet(s, -q)) { lo = -q + 0.5f; break; }
                for (float q = 0.5f; q <= reach; q += 0.5f) if (Wet(s, q)) { hi = q - 0.5f; break; }
            }
            if (!float.IsNaN(lo) || !float.IsNaN(hi)) last = s;
            else if (s - last > 8f) break;
            if (!float.IsNaN(lo) && !float.IsNaN(hi))
            {
                cw.lo[si] = lo; cw.hi[si] = hi;
                ss.Add(s); cs.Add((lo + hi) / 2f); ws.Add(hi - lo);
            }
        }
        if (last <= 0f) return null;
        cw.ext = last + 1f;
        cw.w = p.len; cw.c0 = 0f; cw.c1 = 0f;
        // Its sides: the map's fences and walls along it where it has them (the 2 m cells of the water zigzag)
        var fences = new List<float[]>();
        float bx0 = Math.Min(mx, mx + nx * cw.ext) - reach - 2f, bx1 = Math.Max(mx, mx + nx * cw.ext) + reach + 2f;
        float bz0 = Math.Min(mz, mz + nz * cw.ext) - reach - 2f, bz1 = Math.Max(mz, mz + nz * cw.ext) + reach + 2f;
        foreach (WorldLine line in layer.lines)
        {
            switch (line.kind)
            {
                case WorldLineKind.Fence: case WorldLineKind.HighFence: case WorldLineKind.Wall: case WorldLineKind.HighWall:
                case WorldLineKind.Barrier:
                    break;
                default:
                    continue;
            }
            float[] xy = line.xy;
            var loc = new float[xy.Length];
            float lx = float.MaxValue, lz = float.MaxValue, hx = float.MinValue, hz = float.MinValue;
            for (int i = 0; i + 1 < xy.Length; i += 2)
            {
                loc[i] = (float)(xy[i] - input.centerE); loc[i + 1] = (float)(xy[i + 1] - input.centerN);
                lx = Math.Min(lx, loc[i]); hx = Math.Max(hx, loc[i]); lz = Math.Min(lz, loc[i + 1]); hz = Math.Max(hz, loc[i + 1]);
            }
            if (hx < bx0 || lx > bx1 || hz < bz0 || lz > bz1) continue;
            fences.Add(loc);
        }
        // The first fence from the middle out along the tunnel's way, each side
        float Hit(float s, float dir)
        {
            float cx = mx + nx * s, cz = mz + nz * s, dx = p.ux * dir, dz = p.uz * dir, best = float.NaN;
            foreach (float[] f in fences)
                for (int i = 0; i + 3 < f.Length; i += 2)
                {
                    float ex = f[i + 2] - f[i], ez = f[i + 3] - f[i + 1];
                    float den = dx * ez - dz * ex;
                    if (Math.Abs(den) < 1e-5f) continue;
                    float wx = f[i] - cx, wz = f[i + 1] - cz;
                    float t = (wx * ez - wz * ex) / den, u = (wx * dz - wz * dx) / den;
                    if (t < 0.5f || t > reach || u < 0f || u > 1f) continue;
                    if (float.IsNaN(best) || t < best) best = t;
                }
            return best;
        }
        var la = new List<(float s, float v)>(); var lb = new List<(float s, float v)>();
        for (int si = (int)Math.Ceiling(p.half + 3f); si <= (int)cw.ext; si++)
        {
            if (float.IsNaN(cw.lo[si])) continue;
            float c = (cw.lo[si] + cw.hi[si]) / 2f;
            float ha = Hit(si, -1f), hb = Hit(si, 1f);
            // A fence near the water's edge is the side; else the water's edge
            la.Add((si, !float.IsNaN(ha) && Math.Abs(-ha - cw.lo[si]) < 3f ? -ha : cw.lo[si]));
            lb.Add((si, !float.IsNaN(hb) && Math.Abs(hb - cw.hi[si]) < 3f ? hb : cw.hi[si]));
        }
        void Fit(List<(float s, float v)> pts, float fallback, out float f0, out float f1)
        {
            f0 = fallback; f1 = 0f;
            if (pts.Count < 3) return;
            float n = pts.Count, st = 0f, sv = 0f, stt = 0f, stv = 0f;
            foreach (var q in pts) { st += q.s; sv += q.v; stt += q.s * q.s; stv += q.s * q.v; }
            float den = n * stt - st * st;
            f1 = Math.Abs(den) > 1e-4f ? (n * stv - st * sv) / den : 0f;
            f0 = (sv - f1 * st) / n;
        }
        Fit(la, -p.len / 2f, out cw.a0, out cw.a1);
        Fit(lb, p.len / 2f, out cw.b0, out cw.b1);
        cw.sa = Bend(la, cw.a0, cw.a1);
        cw.sb = Bend(lb, cw.b0, cw.b1);
        // Each side at every metre: the sides found near it, weighted by closeness (6 m), easing to the straight fit
        // where none are found; at most a 1 in 2 turn per metre, so a stray fence does not kink it
        float[] Bend(List<(float s, float v)> pts, float f0, float f1)
        {
            if (pts.Count < 3) return null;
            int n = (int)Math.Ceiling(cw.ext) + 2;
            var r = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sw = 0f, sv = 0f;
                foreach (var q in pts)
                {
                    float d = Math.Abs(q.s - i);
                    if (d >= 6f) continue;
                    float w = 1f - d / 6f;
                    sw += w; sv += w * q.v;
                }
                float line = f0 + f1 * i;
                r[i] = sw > 0f ? line + (sv / sw - line) * Math.Min(1f, sw / 2f) : line;
            }
            for (int i = 1; i < n; i++) r[i] = Math.Max(r[i - 1] - 0.5f, Math.Min(r[i - 1] + 0.5f, r[i]));
            for (int i = n - 2; i >= 0; i--) r[i] = Math.Max(r[i + 1] - 0.5f, Math.Min(r[i + 1] + 0.5f, r[i]));
            return r;
        }
        if (ss.Count >= 3)
        {
            // A straight middle line through the land's middles, and its usual width
            float n = ss.Count, st = 0f, sc = 0f, stt = 0f, stc = 0f;
            for (int i = 0; i < ss.Count; i++) { st += ss[i]; sc += cs[i]; stt += ss[i] * ss[i]; stc += ss[i] * cs[i]; }
            float den = n * stt - st * st;
            cw.c1 = Math.Abs(den) > 1e-4f ? (n * stc - st * sc) / den : 0f;
            cw.c0 = (sc - cw.c1 * st) / n;
            ws.Sort();
            cw.w = ws[ws.Count / 2];
        }
        return cw;
    }

    // The tunnel whose inside (pad metres more all round) holds this point, or null
    // A house's corner inside a tunnel moved out to the tunnel's wall, on its own side (2026-12-17, Anders on the ML test
    // map: the corners of a house beside a tunnel stood half a metre into it, the 2 m cells reaching over its side line)
    (float x, float z) OutOfTunnels(float x, float z)
    {
        if (input.town == null) return (x, z);
        PlanTunnels();
        foreach (TunnelPlan p in tunnelPlans)
        {
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o);
            float edge = p.half + 0.35f;
            if (t <= 0.2f || t >= p.len - 0.2f || Math.Abs(o) >= edge) continue;
            float shift = (o < 0f ? -edge : edge) - o;
            x += -p.uz * shift;
            z += p.ux * shift;
        }
        return (x, z);
    }

    // A house's corner that stands a little way from a passage the map draws through that same house: moved up to the
    // passage's wall (2026-12-23, Anders on Tranås at 1318,1946: "själva byggnaden är ju hela vägen in till tunneln"; the
    // 2 m cells beside the passage were left out, and there was a lane between the house and the passage one could run into)
    (float x, float z) UpToTunnel(float x, float z)
    {
        const float Reach = 3.5f;
        TvMapHouses mapHouses = input.town != null ? MapHouses() : null;
        if (mapHouses == null) return (x, z);
        PlanTunnels();
        foreach (TunnelPlan p in tunnelPlans)
        {
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o);
            float edge = p.half + 0.35f, gap = Math.Abs(o) - edge;
            if (t <= 0.2f || t >= p.len - 0.2f || gap <= 0.01f || gap > Reach) continue;
            float sx = p.uz * Math.Sign(o), sz = -p.ux * Math.Sign(o);     // towards the passage
            // Only over the house's own ground, and with the house on the passage's other side too
            bool house = true;
            for (float s = 0.3f; s < gap + 0.3f && house; s += 0.5f)
                house = mapHouses.Label(input.centerE + x + sx * s, input.centerN + z + sz * s, 0.3f) >= 0;
            float over = gap + edge;
            if (!house || mapHouses.Label(input.centerE + x + sx * over, input.centerN + z + sz * over, 0.3f) < 0) continue;
            return (x + sx * gap, z + sz * gap);
        }
        return (x, z);
    }

    TunnelPlan InTunnel(float x, float z, float pad)
    {
        PlanTunnels();
        foreach (TunnelPlan p in tunnelPlans)
        {
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o), a = Math.Abs(o);
            if (t >= -pad && t <= p.len + pad && a <= p.half + pad) return p;
        }
        return null;
    }

    // Takes out of the map's lines and points near the piece whatever lies inside a tunnel: the mouths stay open and
    // the inside clean (the map draws the road's walls, fences and banks right across a tunnel's mouths)
    void ClearTunnels()
    {
        // Nothing of the map's (a fountain's point symbol, a stone) stands in a basin's water (FindPools)
        if (input.town != null) points.RemoveAll(q => InPool(q.x, q.z, 0.5f) != null);
        PlanTunnels();
        if (tunnelPlans.Count == 0) return;
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            switch (lines[i].kind)
            {
                case WorldLineKind.Fence: case WorldLineKind.HighFence: case WorldLineKind.Wall: case WorldLineKind.HighWall:
                case WorldLineKind.RuinedWall: case WorldLineKind.RuinedFence: case WorldLineKind.Hedge: case WorldLineKind.Cliff:
                case WorldLineKind.SmallCliff: case WorldLineKind.EarthBank: case WorldLineKind.EarthWall: case WorldLineKind.Log:
                    break;
                default:
                    continue;
            }
            List<float[]> parts = null;
            foreach (TunnelPlan p in tunnelPlans)
            {
                var next = new List<float[]>();
                foreach (float[] part in parts ?? new List<float[]> { lines[i].xz })
                    foreach (float[] inside in ClipOut(part, p, 0.3f))
                        foreach (float[] a in p.joinA ? new List<float[]> { inside } : ClipOut(inside, p, -MouthReach, 0.3f, 0.3f, true))
                            next.AddRange(p.joinB ? new List<float[]> { a } : ClipOut(a, p, p.len - 0.3f, p.len + MouthReach, 0.3f, true));
                parts = next;
            }
            if (parts.Count == 1 && parts[0] == lines[i].xz) continue;
            var kind = lines[i].kind;
            WallsOnRoofs(kind, lines[i].xz);
            // (a cliff's tags still say which side of what is left of it is the low one)
            bool tagged = tagSides.TryGetValue(lines[i].xz, out int low);
            lines.RemoveAt(i);
            foreach (float[] part in parts)
            {
                if (part.Length < 4) continue;
                lines.Insert(i, (kind, part));
                if (tagged) tagSides[part] = low;
            }
        }
        points.RemoveAll(q => InTunnel(q.x, q.z, 0.8f) != null);
    }

    // A high wall across the ground on top of a tunnel (2026-12-27, Anders on the ML test map at 3032,1642: "here you can
    // still run from one level to another"): it was cut away with the rest of the map's lines inside the tunnel, on the
    // roof as well as in the passage, so there was a gap in the terrace's wall as wide as the tunnel and the runner went
    // through it from the terrace onto the canopy. Now that part of the wall stands on the tunnel's roof, with its foot
    // over the heads of those in the tunnel. Not on a bridge (a wall there stands down under it), nor under a house.
    List<(float[] xz, TunnelPlan plan)> roofWalls;

    void WallsOnRoofs(WorldLineKind kind, float[] xz)
    {
        if (kind != WorldLineKind.HighWall || input.town == null || input.chunkDetail) return;
        foreach (TunnelPlan p in tunnelPlans)
            if (!p.viaduct && !p.viaductBridge && !p.sunk && !p.hallGap && p.hall < 0 && p.deck == null)
                (roofWalls ??= new List<(float[], TunnelPlan)>()).Add((xz, p));
    }

    void RoofWalls()
    {
        if (roofWalls == null) return;
        TvMapHouses mapHouses = MapHouses();
        const float Step = 0.4f;
        foreach (var (c, p) in roofWalls)
        {
            // The ground on top there, and whether the wall is over the tunnel (not in front of its mouths)
            bool Over(float x, float z, float pad)
            {
                float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o);
                return t > (p.joinA ? 0f : 0.3f) - pad && t < p.len - (p.joinB ? 0f : 0.3f) + pad && Math.Abs(o) < p.half + 0.3f + pad;
            }
            // Across the tunnel right at its mouth stands the mouth's own railing, as solid (MouthRailing): a wall as well was
            // a stub of stone in the middle of it (2026-12-29, Bergen 2690,2476)
            bool Railed(float x, float z, float dirX, float dirZ)
            {
                if (p.hill || p.underHouse || Math.Abs(dirX * p.ux + dirZ * p.uz) > 0.5f) return false;
                float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o);
                float mouth = !p.joinA && t < 1f ? -1.2f : !p.joinB && t > p.len - 1f ? p.len + 1.2f : float.NaN;
                if (float.IsNaN(mouth)) return false;
                float px = p.ax + p.ux * mouth - p.uz * o, pz = p.az + p.uz * mouth + p.ux * o;
                return StreetTop(p, x, z) - H(px, pz) > 1.1f;
            }
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float ax = c[q], az = c[q + 1], dx = c[q + 2] - ax, dz = c[q + 3] - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.05f) continue;
                dx /= len; dz /= len;
                int parts = Math.Max(1, (int)Math.Ceiling(len / Step));
                float pl = len / parts;
                var run = new List<float[]>();
                void Flush() { if (run.Count >= 2) WallRun(townBuiltMesh, run, 0.34f, WallStone, TvTownAtlas.Granite); run.Clear(); }
                for (int i = 0; i < parts; i++)
                {
                    float m = (i + 0.5f) * pl, x = ax + dx * m, z = az + dz * m;
                    bool here = Inside(x, z, 0f) && Over(x, z, pl) && !Railed(x, z, dx, dz) && !StairsThrough(x, z, dx, dz)
                        && !(mapHouses != null && mapHouses.Label(input.centerE + x, input.centerN + z, 0f) >= 0);
                    if (!here) { Flush(); continue; }
                    // As the wall beside the tunnel (PlanWalls): 1.8 m over the lower side, at least 1.1 m over the higher
                    // (right at the tunnel's side the ground under the roof's edge is lower than what one stands on)
                    float roof = p.RoofAt(p.Along((x - p.ax) * p.ux + (z - p.az) * p.uz, -(x - p.ax) * p.uz + (z - p.az) * p.ux));
                    float a = Math.Max(roof, DeckAt(x - dz, z + dx)), b = Math.Max(roof, DeckAt(x + dz, z - dx));
                    float hi = Math.Max(DeckAt(x, z), Math.Max(a, b)), lo = Math.Min(a, b);
                    float foot = lo - 0.3f, top = hi + Math.Max(1.1f, 1.8f - (hi - lo));
                    if (run.Count == 0) run.Add(new[] { ax + dx * i * pl, az + dz * i * pl, top, foot });
                    run.Add(new[] { ax + dx * (i + 1) * pl, az + dz * (i + 1) * pl, top, foot });
                }
                Flush();
            }
        }
    }

    // A wall drawn across a tunnel's mouth a little out from its end (2026-12-10, Anders on Bergen: "murar som täcker
    // ingången till de här tunnlarna ... i verkligheten är det öppningar"): the map is right, it is the top of the wall
    // round the pit or the street the tunnel comes out under, standing over the mouth. The part of it across the mouth
    // is taken out up to this far beyond the tunnel's end (the slab and its wing walls stand there), so the mouth is
    // open; walls running along the way out are kept.
    const float MouthReach = 1.6f;

    // The parts of a polyline outside a tunnel's inside (pad metres more all round)
    static List<float[]> ClipOut(float[] c, TunnelPlan p, float pad) => ClipOut(c, p, -pad, p.len + pad, pad, false);

    // The parts of a polyline outside the box t0..t1 along the tunnel, within its half width + pad across it; across:
    // only segments running across the tunnel (not along it) are cut
    static List<float[]> ClipOut(float[] c, TunnelPlan p, float t0, float t1, float pad, bool across)
    {
        var result = new List<float[]>();
        var cur = new List<float>();
        bool cut = false;
        float a1 = p.half + pad;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
            if (across)
            {
                float sx = bx - ax, sz = bz - az, sl = (float)Math.Sqrt(sx * sx + sz * sz);
                // (across as the mouth runs, at its slant)
                float lean = t0 < p.len / 2f ? p.skewA : p.skewB, rise = sx * p.ux + sz * p.uz - lean * (-sx * p.uz + sz * p.ux);
                if (sl < 1e-4f || Math.Abs(rise) / sl > 0.6f)
                {
                    if (cur.Count == 0) { cur.Add(ax); cur.Add(az); }
                    cur.Add(bx); cur.Add(bz);
                    continue;
                }
            }
            // The stretch of this segment inside the box, in the tunnel's frame (Liang-Barsky)
            float sa = (ax - p.ax) * p.ux + (az - p.az) * p.uz, va = -(ax - p.ax) * p.uz + (az - p.az) * p.ux;
            float sb = (bx - p.ax) * p.ux + (bz - p.az) * p.uz, vb = -(bx - p.ax) * p.uz + (bz - p.az) * p.ux;
            sa = p.Along(sa, va); sb = p.Along(sb, vb);
            float lo = 0f, hi = 1f;
            bool hit = Clip(sb - sa, t0 - sa, ref lo, ref hi) && Clip(sa - sb, sa - t1, ref lo, ref hi)
                       && Clip(vb - va, -a1 - va, ref lo, ref hi) && Clip(va - vb, va - a1, ref lo, ref hi) && hi > lo;
            if (cur.Count == 0) { cur.Add(ax); cur.Add(az); }
            if (!hit) { cur.Add(bx); cur.Add(bz); continue; }
            cut = true;
            if (lo > 0f) { cur.Add(ax + (bx - ax) * lo); cur.Add(az + (bz - az) * lo); }
            if (cur.Count >= 4) result.Add(cur.ToArray());
            cur = new List<float>();
            if (hi < 1f) { cur.Add(ax + (bx - ax) * hi); cur.Add(az + (bz - az) * hi); cur.Add(bx); cur.Add(bz); }
        }
        if (!cut) return new List<float[]> { c };
        if (cur.Count >= 4) result.Add(cur.ToArray());
        return result;
    }

    static bool Clip(float d, float n, ref float lo, ref float hi)
    {
        // Keeps the part where d * u >= n
        if (Math.Abs(d) < 1e-6f) return n <= 0f;
        float u = n / d;
        if (d > 0f) { if (u > lo) lo = u; }
        else if (u < hi) hi = u;
        return lo <= hi;
    }

    // At each mouth of a tunnel, a wall across holding the raised road, out to where the road is down at the land
    void TunnelPortals(float[] c, float W, TvColor concrete)
    {
        TunnelPortals(InTunnel((c[0] + c[c.Length - 2]) / 2f, (c[1] + c[c.Length - 1]) / 2f, 0f), W, concrete);
    }

    void TunnelPortals(TunnelPlan p, float W, TvColor concrete)
    {
        if (p == null || p.underHouse || p.sunk) return;
        foreach (float tEnd in new[] { 0f, p.len })
        {
            if (tEnd == 0f ? p.joinA : p.joinB) continue;
            float out0 = tEnd == 0f ? -1f : 1f;
            float mx = p.ax + p.ux * tEnd, mz = p.az + p.uz * tEnd;
            foreach (float side in new[] { -1f, 1f })
            {
                // One straight wall, its top sloping evenly (2026-11-24, Anders: blocks at different heights)
                var run = new List<float[]>();
                float from = W / 2f + 0.2f;
                // The town's own street over it: the raised strip beside the slab (TunnelHeights) ends straight down to the
                // way in front of the mouth, one wall as high as the street all along it (2026-12-27, Anders on ML test at
                // 3050,1683: a low pillar with a taller strip of earth beside it, each side at its own height)
                if (p.onStreet && StripWall(p, tEnd, out0, side, from, concrete)) from += StripWidth;
                for (float a = from; a < W / 2f + 40f; a += 1f)
                {
                    // (along the mouth, at its slant)
                    float own = (tEnd == 0f ? p.SideFrom((a + 0.5f) * side) : p.SideTo((a + 0.5f) * side) - p.len) / (a + 0.5f);
                    float nx = -p.uz * side + p.ux * own, nz = p.ux * side + p.uz * own;
                    float x = mx + nx * (a + 0.5f), z = mz + nz * (a + 0.5f);
                    float ix = x - p.ux * out0 * 0.6f, iz = z - p.uz * out0 * 0.6f;
                    float low = H(x + p.ux * out0 * 0.8f, z + p.uz * out0 * 0.8f), top = H(ix, iz), roofTop = p.RoofAt(tEnd);
                    // Only where the road was raised over the tunnel (a wall of the map holds its own drop)
                    // (under a bridge the map's own wall along its edge holds the street: no second one at an angle beside it)
                    if (!Inside(x, z, 1f) || top - low < 0.4f || top - Plain(ix, iz) < 0.4f || p.viaduct && NearWallLine(x, z, 1.5f))
                    {
                        WallRun(townBuiltMesh, run, 0.8f, concrete, TunnelStone);
                        run.Clear();
                        continue;
                    }
                    // On the road's level: all one height (the ground's 1 m squares step)
                    if (top > roofTop - 0.6f) top = roofTop;
                    // From the mouth's face in under the raised road, where the ground rises behind it (TunnelHeights)
                    float cx = mx + nx * a - p.ux * out0 * 0.6f, cz = mz + nz * a - p.uz * out0 * 0.6f;
                    if (run.Count == 0) run.Add(new[] { cx, cz, top + 0.06f, low - 0.4f });
                    run.Add(new[] { cx + nx, cz + nz, top + 0.06f, low - 0.4f });
                    if (Inside(x, z, 0f)) world.solids.Add(new TvSolid { x = x, z = z, r = 0.3f, walled = true });
                }
                WallRun(townBuiltMesh, run, 0.8f, concrete, TunnelStone);
            }
        }
    }

    const float StripWidth = 1.45f;

    bool StripWall(TunnelPlan p, float tEnd, float out0, float side, float from, TvColor concrete)
    {
        var run = new List<float[]>();
        float street = float.MinValue, low = float.MaxValue;
        for (int i = 0; i <= 2; i++)
        {
            float a = from + StripWidth * i / 2f, t = tEnd == 0f ? p.SideFrom(a * side) : p.SideTo(a * side);
            float x = p.ax + p.ux * t - p.uz * a * side, z = p.az + p.uz * t + p.ux * a * side;
            if (!Inside(x, z, 1f)) return false;
            float ix = x - p.ux * out0 * 0.6f, iz = z - p.uz * out0 * 0.6f;
            if (i == 1) { street = StreetTop(p, ix, iz); if (Inside(x, z, 0f)) world.solids.Add(new TvSolid { x = x, z = z, r = 0.3f, walled = true }); }
            low = Math.Min(low, H(x + p.ux * out0 * 0.9f, z + p.uz * out0 * 0.9f));
            run.Add(new[] { ix, iz, 0f, 0f });
        }
        // (where the street in front lies as high, or a wall of the map holds it, nothing is needed)
        if (street - low < 0.6f || street - Plain(run[1][0], run[1][1]) < 0.6f || p.viaduct && NearWallLine(run[1][0], run[1][1], 1.5f)) return false;
        foreach (float[] q in run) { q[2] = street + 0.06f; q[3] = low - 0.4f; }
        WallRun(townBuiltMesh, run, 0.8f, concrete, TunnelStone);
        return true;
    }

    // Concrete walls along a causeway's sides, from the water up to the road (the ground's 1 m squares would slope)
    void CausewayWalls(TunnelPlan p, TvColor concrete)
    {
        foreach (float side in new[] { -1f, 1f })
        {
            Causeway cw = side < 0f ? p.wayA : p.wayB;
            if (cw == null) continue;
            float nx = -p.uz * side, nz = p.ux * side, mx = p.ax + p.ux * p.len / 2f, mz = p.az + p.uz * p.len / 2f;
            foreach (float o in new[] { -1f, 1f })
            {
                // One straight wall along the road's side, its top sloping evenly with the road (2026-11-24, Anders:
                // the 1 m blocks stood at different heights, with the water showing between them and the road)
                var run = new List<float[]>();
                for (float s = p.half + 1.6f; s <= cw.ext + 0.01f; s += 1f)
                {
                    cw.Edges(s, out float ea, out float eb);
                    float edge = o < 0f ? ea : eb;
                    float cx = mx + nx * s, cz = mz + nz * s;
                    float x = cx + p.ux * (edge + o * 0.3f), z = cz + p.uz * (edge + o * 0.3f);
                    float top = p.RoofAt(p.len / 2f + edge);
                    float low = Math.Min(H(cx + p.ux * (edge + o * 1.5f), cz + p.uz * (edge + o * 1.5f)), H(x, z));
                    // Only where water is beside it (on land the road ramps down, it has no wall)
                    bool wet = Base(CellAt(cx + p.ux * (edge + o * 1.5f), cz + p.uz * (edge + o * 1.5f))) == WorldCell.Water
                               || Base(CellAt(cx + p.ux * (edge + o * 3f), cz + p.uz * (edge + o * 3f))) == WorldCell.Water;
                    // On the land between the tunnel's mouth and the water too: the road stands at the roof there
                    // and its side showed as slanted grey earth with holes (2026-11-25, Anders: "kaos" by the tunnel)
                    if ((wet || s <= cw.ext) && top - low >= 0.4f) { run.Add(new[] { x, z, top + 0.12f, low - 2.5f }); continue; }
                    WallRun(townBuiltMesh, run, 0.3f, concrete);
                    run.Clear();
                }
                WallRun(townBuiltMesh, run, 0.3f, concrete);
            }
        }
    }

    // A stone quay along every street that stands over the water without a wall of its own on the map (2026-12-23: the streets
    // between two waters lie level now, RunCauseways, and their sides showed as the ground's own cut edge, striped and with
    // holes). It follows the street's fence, or the bank where there is none: from the street's height down under the water.
    void QuayWalls()
    {
        if (lines == null || lakeLevel == null) return;
        var ways = new List<(float[] xz, bool bank)>();
        foreach (var line in lines)
            if (line.kind == WorldLineKind.Barrier || line.kind == WorldLineKind.HighFence || line.kind == WorldLineKind.Fence) ways.Add((line.xz, line.kind == WorldLineKind.Barrier));
        TvEdges edges = TvEdges.Of(layer);
        if (edges != null)
            for (int i = 0; i < edges.lines.Count; i++)
            {
                float[] b = edges.bounds[i];
                if (b[2] - cE < -R - 3f || b[0] - cE > R + 3f || b[3] - cN < -R - 3f || b[1] - cN > R + 3f) continue;
                float[] xy = edges.lines[i];
                var xz = new float[xy.Length];
                for (int q = 0; q + 1 < xy.Length; q += 2) { xz[q] = (float)(xy[q] - input.centerE); xz[q + 1] = (float)(xy[q + 1] - input.centerN); }
                ways.Add((xz, true));
            }
        // Whether a fence or wall stands by the water's edge here (then the bank line beside it makes no quay)
        bool Edged(float x, float z)
        {
            foreach (var line in lines)
            {
                if (line.kind != WorldLineKind.Fence && line.kind != WorldLineKind.HighFence && line.kind != WorldLineKind.Wall && line.kind != WorldLineKind.HighWall) continue;
                float[] c = line.xz;
                for (int q = 0; q + 3 < c.Length; q += 2)
                    if (DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out _, out _) < 2.2f) return true;
            }
            return false;
        }
        foreach (var (c, bank) in ways)
        {
            var run = new List<float[]>();
            int missed = 0;
            void Flush()
            {
                missed = 0;
                // The top evened out along the street
                if (run.Count >= 2)
                {
                    var even = new List<float[]>();
                    for (int i = 0; i < run.Count; i++)
                    {
                        float sum = 0f;
                        int n = 0;
                        for (int k = Math.Max(0, i - 1); k <= Math.Min(run.Count - 1, i + 1); k++) { sum += run[k][2]; n++; }
                        even.Add(new[] { run[i][0], run[i][1], Math.Max(sum / n, run[i][2] - 0.05f), run[i][3] });
                    }
                    WallRun(townBuiltMesh, even, 0.22f, TvColor.Hex("#a7a39a"), TvTownAtlas.Granite);
                }
                run.Clear();
            }
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float ax = c[q], az = c[q + 1], sx = c[q + 2] - ax, sz = c[q + 3] - az, sl = (float)Math.Sqrt(sx * sx + sz * sz);
                if (sl < 0.05f) continue;
                if (Math.Max(ax, ax + sx) < -R - 2f || Math.Min(ax, ax + sx) > R + 2f || Math.Max(az, az + sz) < -R - 2f || Math.Min(az, az + sz) > R + 2f) { Flush(); continue; }
                float nx = -sz / sl, nz = sx / sl;
                int steps = Math.Max(1, (int)Math.Ceiling(sl));
                for (int i = run.Count == 0 ? 0 : 1; i <= steps; i++)
                {
                    float x = ax + sx * i / steps, z = az + sz * i / steps;
                    bool own = Inside(x, z, 0f);
                    float[] p = own || run.Count > 0 && Math.Abs(x) < R + 1.5f && Math.Abs(z) < R + 1.5f ? QuayAt(x, z, nx, nz, bank) : null;
                    // Each metre belongs to one piece; one point further on, where the next piece's goes on
                    if (!own)
                    {
                        if (p != null) { p[2] = run[run.Count - 1][2]; p[3] = run[run.Count - 1][3]; run.Add(p); }
                        Flush();
                        continue;
                    }
                    if (p == null || bank && Edged(x, z))
                    {
                        // (a point or two where the map's cells are unclear make no gap in the wall)
                        if (run.Count > 0 && ++missed <= 3 && !OnTunnelWay(x, z) && float.IsNaN(BridgeDeckAt(x, z))) continue;
                        Flush();
                        continue;
                    }
                    missed = 0;
                    run.Add(p);
                }
            }
            Flush();
        }

        // The quay's point here (x, z, top, foot), or null: no street with water beside and below it
        float[] QuayAt(float x, float z, float nx, float nz, bool bank)
        {
            float w = 0f;
            foreach (float reach in new[] { 1.6f, 2.6f })
            {
                bool l = Base(SideCell(x + nx * reach, z + nz * reach)) == WorldCell.Water, r = Base(SideCell(x - nx * reach, z - nz * reach)) == WorldCell.Water;
                if (l != r) { w = l ? 1f : -1f; break; }
            }
            if (w == 0f || !QuayAlong(x, z, nx, nz, w, bank)) return null;
            if (OnTunnelWay(x, z) || !float.IsNaN(BridgeDeckAt(x, z)) || !float.IsNaN(BridgeDeckAt(x - nx * w, z - nz * w))) return null;
            int k = Math.Max(0, Math.Min(N - 1, (int)Math.Round(z + nz * w) + R)) * N + Math.Max(0, Math.Min(N - 1, (int)Math.Round(x + nx * w) + R));
            float lake = lakeLevel[k];
            if (float.IsNaN(lake)) return null;
            float street = Math.Max(H(x - nx * w * 0.8f, z - nz * w * 0.8f), H(x - nx * w * 1.4f, z - nz * w * 1.4f));
            if (street - lake < 0.6f) return null;
            return new[] { x + nx * w * 0.12f, z + nz * w * 0.12f, street + 0.1f, lake - 1.4f };
        }
    }

    // A straight wall through points (x, z, top, foot), half as thick as given, its top and sides flat between them
    void WallRun(TvMesh m, List<float[]> pts, float half, TvColor c, int tile = TvTownAtlas.Concrete)
    {
        if (pts.Count < 2) return;
        int first = m.VertexCount;
        TvColor side = c.Shade(0.93f), top = c.Shade(1.06f);
        void Quad(float[] a, float[] b, float[] cc, float[] d, float nx, float ny, float nz, TvColor col)
        {
            // Both ways round: seen from either side
            int ia = m.Vertex(a[0], a[1], a[2], nx, ny, nz, col), ib = m.Vertex(b[0], b[1], b[2], nx, ny, nz, col);
            int ic = m.Vertex(cc[0], cc[1], cc[2], nx, ny, nz, col), id = m.Vertex(d[0], d[1], d[2], nx, ny, nz, col);
            m.triangles.AddRange(new[] { ia, ib, ic, ia, ic, id });
            int ja = m.Vertex(a[0], a[1], a[2], -nx, -ny, -nz, col), jb = m.Vertex(b[0], b[1], b[2], -nx, -ny, -nz, col);
            int jc = m.Vertex(cc[0], cc[1], cc[2], -nx, -ny, -nz, col), jd = m.Vertex(d[0], d[1], d[2], -nx, -ny, -nz, col);
            m.triangles.AddRange(new[] { ja, jc, jb, ja, jd, jc });
        }
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            float[] p0 = pts[i], p1 = pts[i + 1];
            float dx = p1[0] - p0[0], dz = p1[1] - p0[1], l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-3f) continue;
            world.AddBlock(p0[0], p0[1], p1[0], p1[1], half, p0[3], p1[3], p0[2], p1[2]);
            float ax = -dz / l * half, az = dx / l * half;
            float[] l0t = { p0[0] + ax, p0[2], p0[1] + az }, l1t = { p1[0] + ax, p1[2], p1[1] + az };
            float[] r0t = { p0[0] - ax, p0[2], p0[1] - az }, r1t = { p1[0] - ax, p1[2], p1[1] - az };
            float[] l0b = { p0[0] + ax, p0[3], p0[1] + az }, l1b = { p1[0] + ax, p1[3], p1[1] + az };
            float[] r0b = { p0[0] - ax, p0[3], p0[1] - az }, r1b = { p1[0] - ax, p1[3], p1[1] - az };
            Quad(l0t, l1t, r1t, r0t, 0f, 1f, 0f, top);
            Quad(l0b, l1b, l1t, l0t, -dz / l, 0f, dx / l, side);
            Quad(r0t, r1t, r1b, r0b, dz / l, 0f, -dx / l, side);
            if (i == 0) Quad(l0b, l0t, r0t, r0b, -dx / l, 0f, -dz / l, side);
            if (i + 2 == pts.Count) Quad(l1t, l1b, r1b, r1t, dx / l, 0f, dz / l, side);
            if (i + 2 >= pts.Count) continue;
            // Round a bend the two sides' outer faces run on till they meet: a sharp corner stood open, with the earth behind
            // it showing as a strip of grass (2027-01-01, ML test at 3046,1615)
            float[] p2 = pts[i + 2];
            float ex = p2[0] - p1[0], ez = p2[1] - p1[1], el = (float)Math.Sqrt(ex * ex + ez * ez);
            if (el < 1e-3f) continue;
            float turn = (dx * ez - dz * ex) / (l * el), straight = (dx * ex + dz * ez) / (l * el);
            if (Math.Abs(turn) < 0.1f || straight < -0.7f) continue;
            float o = turn > 0f ? -half : half, n0x = -dz / l * o, n0z = dx / l * o, n1x = -ez / el * o, n1z = ex / el * o;
            float mx = p1[0] + (n0x + n1x) / (1f + straight), mz = p1[1] + (n0z + n1z) / (1f + straight);
            float[] At(float x, float y, float z) => new[] { x, y, z };
            float[] at0 = At(p1[0] + n0x, p1[2], p1[1] + n0z), at1 = At(p1[0] + n1x, p1[2], p1[1] + n1z), tip = At(mx, p1[2], mz), mid = At(p1[0], p1[2], p1[1]);
            float[] ab0 = At(at0[0], p1[3], at0[2]), ab1 = At(at1[0], p1[3], at1[2]), tipB = At(mx, p1[3], mz);
            Quad(mid, at0, tip, at1, 0f, 1f, 0f, top);
            Quad(ab0, tipB, tip, at0, n0x / half, 0f, n0z / half, side);
            Quad(tipB, ab1, at1, tip, n1x / half, 0f, n1z / half, side);
        }
        // (a town's walls get the town atlas's picture; a forest map draws them plain)
        if (input.town != null) PaintFrom(m, first, tile);
    }

    // The tunnel's floor, and the road over it raised to its roof. The floor reaches in under the walls and the raised
    // ground starts behind them, so the slope between lies hidden in the walls and under the slab (2026-11-24, Anders:
    // ground stuck out in spikes along a tunnel's walls and beside its mouths)
    // The road over a tunnel raised to its roof follows the road (2026-11-25, Anders: the raised road ran on dead
    // straight from the tunnel while the street turned, with a long straight wall of earth beside it). On a side
    // with no causeway, the distance from the slab is measured along the paving (a curving street is followed round
    // its bend), and the road comes down to the land over about 10 m for each metre it was raised. The ground beside
    // the raised paving is a soft bank, never a wall. From the map alone, so every piece agrees.
    class RoadRaise
    {
        public int x0, z0, w, h;
        public float[] target;           // the raised height of each corner of the box (NaN: not raised)
    }

    RoadRaise MakeRoadRaise(TunnelPlan p)
    {
        const float Far = 45f;
        float far = Math.Max(p.wayA != null ? p.wayA.ext : 0f, p.wayB != null ? p.wayB.ext : 0f);
        float ex = p.ax + p.ux * p.len, ez = p.az + p.uz * p.len, pad = p.half + Far + 6f + far;
        float loX = Math.Min(p.ax, ex), hiX = Math.Max(p.ax, ex), loZ = Math.Min(p.az, ez), hiZ = Math.Max(p.az, ez);
        // (a bent tunnel: one raise for the whole of it)
        Bent bent = p.bent;
        if (bent != null)
            for (int q = 0; q + 1 < bent.line.Length; q += 2)
            {
                loX = Math.Min(loX, bent.line[q]); hiX = Math.Max(hiX, bent.line[q]);
                loZ = Math.Min(loZ, bent.line[q + 1]); hiZ = Math.Max(hiZ, bent.line[q + 1]);
            }
        // Where a point lies to it: 0 elsewhere, 1 in its own way (stays down), 2 just beside its slab, where the raised road starts
        int BentSpot(float x, float z)
        {
            int spot = 0;
            foreach (TunnelPlan q in bent.parts)
            {
                float dx = x - q.ax, dz = z - q.az, o = -dx * q.uz + dz * q.ux, t = q.Along(dx * q.ux + dz * q.uz, o), a = Math.Abs(o);
                bool band = t >= (q.joinA ? 0f : 0.6f) && t <= q.len - (q.joinB ? 0f : 0.6f);
                if (band ? a < q.half + 1.6f : a <= q.half + 1.5f && (t < 0.6f ? !q.joinA : !q.joinB)) return 1;
                if (band && a <= q.half + 2.6f) spot = 2;
            }
            return spot;
        }
        var rr = new RoadRaise
        {
            x0 = (int)Math.Floor(loX - pad), z0 = (int)Math.Floor(loZ - pad)
        };
        rr.w = (int)Math.Ceiling(hiX + pad) - rr.x0 + 1;
        rr.h = (int)Math.Ceiling(hiZ + pad) - rr.z0 + 1;
        int n = rr.w * rr.h;
        var dist = new float[n];
        // Which corners the road can run over: 0 not, 1 where the ground is paved (looked up when the road gets there), 2 yes
        var open = new byte[n];
        var line = new Queue<int>();
        rr.target = new float[n];
        for (int j = 0; j < rr.h; j++)
            for (int i = 0; i < rr.w; i++)
            {
                int k = j * rr.w + i;
                float x = rr.x0 + i, z = rr.z0 + j;
                dist[k] = float.MaxValue;
                rr.target[k] = float.NaN;
                float dx = x - p.ax, dz = z - p.az, across = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, across), a = Math.Abs(across);
                Causeway cw = across < 0f ? p.wayA : p.wayB;
                if (cw != null)
                {
                    // A causeway: the road runs on from its land end along its own paving, down to the land, turning
                    // with the road (2026-11-26, Anders: the road ran on straight at the roof's height over the open
                    // land past the water, with asphalt over the grass)
                    if (a <= cw.ext - 0.5f) continue;
                    if (a > cw.ext + 1.2f) { open[k] = 1; continue; }
                    if (Base(CellAt(x, z)) == WorldCell.Building || Base(CellAt(x, z)) == WorldCell.Water) continue;
                    cw.Edges(cw.ext, out float elo, out float ehi);
                    float qe = t - p.len / 2f;
                    if (qe >= elo - 0.3f && qe <= ehi + 0.3f) { dist[k] = 0f; open[k] = 2; line.Enqueue(k); }
                    continue;
                }
                if (bent != null)
                {
                    int spot = BentSpot(x, z);
                    if (spot == 1) continue;
                    if (spot == 0) { open[k] = 1; continue; }
                    if (Base(CellAt(x, z)) != WorldCell.Building) { dist[k] = 0f; open[k] = 2; line.Enqueue(k); }
                    continue;
                }
                bool band = t >= 0.6f && t <= p.len - 0.6f;
                // The tunnel's own way in front of its mouths stays down
                if (!band && a <= p.half + 1.5f) continue;
                if (band && a < p.half + 1.6f) continue;
                if (!band || a > p.half + 2.6f) { open[k] = 1; continue; }
                if (Base(CellAt(x, z)) != WorldCell.Building) { dist[k] = 0f; open[k] = 2; line.Enqueue(k); }
            }
        if (line.Count == 0) return rr;
        // Distances along the paving, out from the tunnel as far as a ramp can reach
        const float D1 = 1f, D2 = 1.4142f, Longest = 40f;
        while (line.Count > 0)
        {
            int k = line.Dequeue(), ki = k % rr.w, kj = k / rr.w;
            if (dist[k] >= Longest) continue;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    int ii = ki + di, jj = kj + dj;
                    if (ii < 0 || jj < 0 || ii >= rr.w || jj >= rr.h) continue;
                    int q = jj * rr.w + ii;
                    float to = dist[k] + (di != 0 && dj != 0 ? D2 : D1);
                    if (open[q] == 0 || to >= dist[q] - 1e-4f) continue;
                    if (open[q] == 1)
                    {
                        float x = rr.x0 + ii, z = rr.z0 + jj;
                        int here = Base(CellAt(x, z));
                        bool shut = here == WorldCell.Building || here == WorldCell.Water && (-(x - p.ax) * p.uz + (z - p.az) * p.ux < 0f ? p.wayA : p.wayB) != null;
                        open[q] = !shut && Base(SmoothCell(x, z)) == WorldCell.Paved ? (byte)2 : (byte)0;
                        if (open[q] == 0) continue;
                    }
                    dist[q] = to;
                    line.Enqueue(q);
                }
        }
        for (int j = 0; j < rr.h; j++)
            for (int i = 0; i < rr.w; i++)
            {
                int k = j * rr.w + i;
                if (dist[k] >= Longest) continue;
                float x = rr.x0 + i, z = rr.z0 + j;
                TunnelPlan near = bent != null ? bent.Near(x, z) : p;
                float t = (x - near.ax) * near.ux + (z - near.az) * near.uz;
                float roof = near.RoofAt(t), land = Plain(x, z), rise = roof - land;
                if (rise <= 0f) continue;
                float ramp = Math.Max(6f, Math.Min(40f, rise * 10f));
                if (dist[k] >= ramp) continue;
                rr.target[k] = Lerp(roof, land, Sm(0f, ramp, dist[k]));
            }
        // A soft bank down from the raised paving to the land beside it (about 1 in 1.2, 5 m at most)
        var bank = (float[])rr.target.Clone();
        const int Reach = 5;
        // (each raised corner lifts those round it; the highest counts)
        var lift = new float[n];
        for (int k = 0; k < n; k++) lift[k] = float.NaN;
        for (int j = 0; j < rr.h; j++)
            for (int i = 0; i < rr.w; i++)
            {
                float v = rr.target[j * rr.w + i];
                if (float.IsNaN(v)) continue;
                for (int dj = -Reach; dj <= Reach; dj++)
                    for (int di = -Reach; di <= Reach; di++)
                    {
                        int ii = i + di, jj = j + dj;
                        if (ii < 0 || jj < 0 || ii >= rr.w || jj >= rr.h) continue;
                        int k = jj * rr.w + ii;
                        if (!float.IsNaN(rr.target[k])) continue;
                        float d = (float)Math.Sqrt(di * di + dj * dj);
                        if (d > Reach) continue;
                        float h2 = v - d / 1.2f;
                        if (float.IsNaN(lift[k]) || h2 > lift[k]) lift[k] = h2;
                    }
            }
        for (int k = 0; k < n; k++)
        {
            if (float.IsNaN(lift[k])) continue;
            float x = rr.x0 + k % rr.w, z = rr.z0 + k / rr.w;
            float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, o), a = Math.Abs(o);
            if (bent != null ? BentSpot(x, z) == 1 : (t < 0.6f || t > p.len - 0.6f) && a <= p.half + 1.5f) continue;
            if (Base(CellAt(x, z)) == WorldCell.Building || Base(CellAt(x, z)) == WorldCell.Water) continue;
            if (lift[k] > Plain(x, z)) bank[k] = lift[k];
        }
        rr.target = bank;
        return rr;
    }

    // How far out from the tunnel's middle along its mouth (tEnd) on one side the raised road stands over the land
    float WingReach(TunnelPlan p, float tEnd, float side)
    {
        if (p.raise == null) return p.half + 40f;
        float out0 = tEnd < p.len / 2f ? -1f : 1f, mx = p.ax + p.ux * tEnd, mz = p.az + p.uz * tEnd, nx = -p.uz * side, nz = p.ux * side;
        float last = p.half + 1f;
        for (float a = p.half + 0.5f; a <= p.half + 45f; a += 1f)
        {
            float own = (out0 < 0f ? p.SideFrom(a * side) : p.SideTo(a * side) - p.len) / a;
            nx = -p.uz * side + p.ux * own; nz = p.ux * side + p.uz * own;
            float ix = mx + nx * a - p.ux * out0 * 0.8f, iz = mz + nz * a - p.uz * out0 * 0.8f;
            float hi = RaisedAt(p, ix, iz);
            if (!float.IsNaN(hi) && hi - Plain(mx + nx * a + p.ux * out0 * 0.8f, mz + nz * a + p.uz * out0 * 0.8f) >= 0.1f) last = a + 2f;
            else if (a > p.half + 3f) break;
        }
        return last;
    }

    // ... and never on over a flight of stairs beside the mouth: the ground at its top was cut along that line and stood up as
    // a wall across the end of the stairs (2027-01-01, ML test at 3034,1625)
    float ToStairs(TunnelPlan p, float tEnd, float side, float reach)
    {
        for (float a = p.half + 0.5f; a < reach; a += 0.5f)
        {
            float o = a * side, s = p.Slant ? tEnd < p.len / 2f ? p.SideFrom(o) + tEnd : p.SideTo(o) + tEnd - p.len : tEnd;
            if (StairDist(p.ax + p.ux * s - p.uz * o, p.az + p.uz * s + p.ux * o) < 0.3f) return a - 0.5f;
        }
        return reach;
    }

    float RaisedAt(TunnelPlan p, float x, float z)
    {
        RoadRaise rr = p.raise;
        if (rr == null) return float.NaN;
        int i = (int)Math.Round(x) - rr.x0, j = (int)Math.Round(z) - rr.z0;
        if (i < 0 || j < 0 || i >= rr.w || j >= rr.h) return float.NaN;
        return rr.target[j * rr.w + i];
    }

    // An opening of a floor under a raised part (RunTownFloors.Under): no road runs over it, the ground outside stays at the
    // street's level (HallHeights)
    bool InRaisedHall(TunnelPlan p) => p.hallGap && p.hall >= 0 && hallPlans != null && p.hall < hallPlans.Count && hallPlans[p.hall].rise > 0f;

    void TunnelHeights()
    {
        foreach (TunnelPlan p in tunnelPlans)
        {
            // (under a bridge deck: the deck is filled at its own height instead, ViaductDeckHeights)
            // (an underpass of several tunnels keeps its road raised along the paving, up to its one flat deck)
            // (nor a lone one under a bridge, its roof fitted to the street: the town's heights already hold the street
            // round it, and a raise spread along the paving stood up as a bank by the next opening under the bridge,
            // 2026-12-11, Anders at 2875,1514: "sticker upp som en mur ... hälften av höjden")
            if (p.underHouse || p.sunk || p.deck != null || p.viaductBridge || p.viaductFitted || InRaisedHall(p)) continue;
            if (p.part > 0) { p.raise = p.bent.First.raise; continue; }
            p.raise = MakeRoadRaise(p);
            RoadRaise rr = p.raise;
            for (int k = 0; k < N * N; k++)
            {
                int i = k % N - R - rr.x0, j = k / N - R - rr.z0;
                if (i < 0 || j < 0 || i >= rr.w || j >= rr.h) continue;
                float v = rr.target[j * rr.w + i];
                if (!float.IsNaN(v) && v > F[k]) F[k] = v;
            }
        }
        if (input.town != null) { ViaductDeckHeights(); StreetToRoofs(); }
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (p.deck != null) { DeckHeights(p); continue; }
            if (InRaisedHall(p)) continue;
            float ex = p.ax + p.ux * p.len, ez = p.az + p.uz * p.len;
            float far = Math.Max(p.wayA != null ? p.wayA.ext : 0f, p.wayB != null ? p.wayB.ext : 0f);
            ForNear(p.ax, p.az, ex, ez, p.half + 45f + far, (k, d, qx, qz) =>
            {
                float x = k % N - R, z = k / N - R;
                float dx = x - p.ax, dz = z - p.az, across = -dx * p.uz + dz * p.ux, t = p.Along(dx * p.ux + dz * p.uz, across);
                float a = Math.Abs(across);
                float floor = p.FloorAt(t);
                bool under = t >= 0f && t <= p.len;
                // (past a bend it is the next stretch's)
                if (!p.sunk && (p.joinA && t < -1.8f * Math.Abs(p.turnA) || p.joinB && t > p.len + 1.8f * Math.Abs(p.turnB))) return;
                if (p.sunk) { SunkHeight(p, k, t, dx * p.ux + dz * p.uz, a, floor); return; }
                // A wide opening under a bridge: its floor is the land, as the map's contours run under it (2026-12-11, Anders
                // at 2880,1527: "höjdkurvan under bron går ju väst till öst"), up to just under the deck: half a tunnel
                // where the land rises to the deck
                if (WideOpening(p))
                {
                    // (the land as the contours give it: the town's heights there are the bridge's deck over it)
                    // (the land at each point, not only along its middle: since the openings of a whole bridge are one wide
                    // band each (ViaductOf), the land along the middle made the whole underside flat; 2026-12-17, Anders
                    // under the ML test bridge: "det ska vara en höjdskillnad här, inte platt ... de här ska mergas ihop")
                    if (under && a <= p.half + WallMid) F[k] = Math.Min(SmoothLand(x, z), p.RoofAt(t) - WideRoom);
                    if (!under && (t < 0f ? p.joinA : p.joinB)) return;
                    // (a bridge drawn with triangles: its sides run on a little past the opening, and the street's corner there
                    // hung from the deck down to the land as a cone of asphalt; 2027-01-01, Gooners University)
                    if (!under && a <= p.half + (input.town != null && input.town.taggedBridges.Count > 0 ? 2.2f : 0.5f) && !(t < 0f ? p.closedA : p.closedB))
                    {
                        // In front of it the ground runs level out from that floor, into the land as it stands 4 m out: the
                        // heights' cells there lie across the bridge's edge, half the deck's height and half the land's
                        // (2026-12-11, Anders at 2875,1514: "någon typ hälften av höjden ... på marken och uppe på bron")
                        float off = t < 0f ? -t : t - p.len;
                        if (off >= 4f || StairDist(x, z) < 0.3f || Base(CellAt(x, z)) == WorldCell.Building) return;
                        float end = t < 0f ? 0f : p.len, dir = t < 0f ? -1f : 1f;
                        float own = t < 0f ? p.SideFrom(across) : p.SideTo(across), mx = p.ax + p.ux * own, mz = p.az + p.uz * own;
                        if (AcrossWall(mx - p.uz * across, mz + p.ux * across, x, z)) return;
                        // (the land at the mouth straight in from here, not at the mouth's middle: the mouth of a bridge
                        // along a hillside runs up the slope, and one level for all of it dug a trench along the bridge's
                        // side; 2026-12-18, Anders on ML test: "gör slätt och fint")
                        float level = Math.Min(SmoothLand(mx - p.uz * across, mz + p.ux * across), p.RoofAt(end) - WideRoom);
                        float land = Plain(x + p.ux * dir * (4f - off), z + p.uz * dir * (4f - off));
                        float y = Lerp(level, Math.Min(F[k], Math.Max(level, land)), Sm(0.5f, 4f, off));
                        // (stairs down past it: the bank beside them, down to that floor at the mouth)
                        F[k] = Math.Max(y, Lerp(level, BankBeside(x, z), Sm(0f, 2f, off)));
                        return;
                    }
                    // (and beside it no slab's top raised over walls: the deck is the town's own heights where it is,
                    // ViaductDeckHeights; a raised cell beyond the opening hung from the deck down to the land as a
                    // sliver of paving, 2026-12-18, Anders on ML test at 2893,1510: "kanter av asfalt som sticker ner")
                    return;
                }
                if (under && a <= p.half + WallMid) { F[k] = floor; return; }
                if (!under && a <= p.half + 0.5f)
                {
                    if (t < 0f ? p.joinA : p.joinB) return;
                    // In front of a mouth: the floor runs out into the ground over 4 m (under a bridge deck, dug
                    // down a little below the land: over about 3 m for each metre)
                    float out0 = t < 0f ? -t : t - p.len, run = p.viaduct ? Math.Max(4f, Math.Min(10f, (F[k] - floor) * 3f)) : 4f;
                    // (a closed mouth: the bank outside stays)
                    if (p.viaduct && (t < 0f ? p.closedA : p.closedB)) return;
                    // (nor the ground up behind a wall beside the way out: dug down with it, it was a pit at the wall's foot;
                    // 2027-01-01, ML test at 3049,1635)
                    float side = Math.Max(0.4f - p.half, Math.Min(p.half - 0.4f, across)), mouth = t < 0f ? p.SideFrom(side) : p.SideTo(side);
                    if (input.town != null && AcrossWall(p.ax + p.ux * mouth - p.uz * side, p.az + p.uz * mouth + p.ux * side, x, z)) return;
                    if (out0 < run) F[k] = Lerp(floor, F[k], Sm(0.3f, run, out0));
                    return;
                }
                if (p.underHouse) return;
                if (Base(CellAt(x, z)) == WorldCell.Building) return;
                float roof = p.RoofAt(t, Math.Max(-p.half - 1.6f, Math.Min(p.half + 1.6f, across)));
                if (p.onStreet)
                {
                    // The town's own street over it, at its full height right up to the wall and the bridge's edge
                    if (a < p.half + 1.8f && (p.joinA || t >= 0.25f) && (p.joinB || t <= p.len - 0.25f))
                    {
                        F[k] = StreetTop(p, x, z);
                        if (roadLevel == null) { roadLevel = new float[N * N]; for (int i = 0; i < roadLevel.Length; i++) roadLevel[i] = -9f; }
                        roadLevel[k] = Math.Max(roadLevel[k], Math.Max(0.02f, Math.Min(p.joinA ? 9f : t, p.joinB ? 9f : p.len - t)));
                    }
                    return;
                }
                Causeway cw = across < 0f ? p.wayA : p.wayB;
                // From the middle of the walls across its mouths, where the ground is cut (CutSteps)
                bool overTunnel = (p.joinA || t >= 0.6f) && (p.joinB || t <= p.len - 0.6f);
                bool onWay = false;
                if (cw != null && a >= p.half + 1.6f)
                {
                    cw.Edges(a, out float lo, out float hi);
                    float q = t - p.len / 2f;
                    // Out to the middle of its walls, where the ground is cut (CutSteps)
                    onWay = q >= lo - 0.3f && q <= hi + 0.3f;
                }
                if (!overTunnel && !onWay)
                {
                    // Past the causeway's land end the road comes down along its paving (RoadRaise)
                    return;
                }
                bool overWater = onWay && a <= cw.ext;
                // The road over the water is road, not water (its colour, and no lake surface over it)
                if (overWater && wLvl != null) wLvl[k] = Math.Min(wLvl[k], -1f);
                if (!overWater)
                {
                    if (Base(CellAt(x, z)) == WorldCell.Water) return;
                    if (wLvl != null && wLvl[k] > -0.6f) return;
                }
                // The land on a side with no causeway: the road is raised along its own paving (RoadRaise), not
                // as a straight band
                if (cw == null && a >= p.half + 1.6f && (overTunnel || onWay)) return;
                // Past the causeway's end: not a straight band on over the land (RoadRaise follows the paving)
                if (cw != null && a > cw.ext + 0.5f) return;
                if (input.town != null && (cw == null || a <= cw.ext + 0.5f))
                {
                    // Paved right across, up to the walls and the mouths (2026-11-24, Anders: grass and zigzag on the tunnel)
                    float inside;
                    if (cw != null)
                    {
                        cw.Edges(a, out float lo2, out float hi2);
                        float q2 = t - p.len / 2f;
                        inside = Math.Min(q2 - (lo2 - 0.3f), hi2 + 0.3f - q2);
                    }
                    else inside = Math.Min(p.joinA ? 9f : t, p.joinB ? 9f : p.len - t);
                    if (roadLevel == null) { roadLevel = new float[N * N]; for (int i = 0; i < roadLevel.Length; i++) roadLevel[i] = -9f; }
                    roadLevel[k] = Math.Max(roadLevel[k], Math.Max(0.02f, inside));
                }
                if (p.hill)
                {
                    // Behind its walls the land, up to the sheet of it over the tunnel (HillLid)
                    // (a little under the sheet, where the land is no terrace of its own there: the two cut through each other in teeth)
                    if (overTunnel && a < p.half + 1.8f)
                    {
                        // (past a wall beside it: the lower ground at the wall's foot, as it is)
                        float inner = Math.Sign(across) * p.half;
                        if (a > p.half && AcrossWall(p.ax + p.ux * t - p.uz * inner, p.az + p.uz * t + p.ux * inner, x, z)) return;
                        float sheet = HillTop(p, t, x, z);
                        F[k] = Math.Max(roof, F[k]) > sheet + 0.3f ? F[k] : sheet - 0.3f;
                    }
                    return;
                }
                if (overTunnel && a < p.half + 1.8f)
                {
                    F[k] = roof;
                    return;
                }
                if (a < p.half + 1.6f)
                {
                    // Behind the tunnel's wall, under its slab
                    F[k] = Math.Max(F[k], roof);
                    return;
                }
                if (overTunnel || overWater)
                {
                    // The road over the tunnel and on over the water: flat at the roof's height, not the land's bumps
                    F[k] = roof;
                    return;
                }
                // Level over the water; then down to the land along the road at about 1 in 10
                float rise = roof - F[k];
                if (rise <= 0f) return;
                float ramp = Math.Max(6f, Math.Min(40f, rise * 10f)), from = onWay ? Math.Max(p.half + 1.6f, cw.ext) : p.half + 1.6f;
                F[k] = Math.Max(F[k], Lerp(roof, F[k], Sm(from, from + ramp, a)));
            });
        }
        TunnelFloorsWin();
        HallHeights();
        SunkFloorsWin();
        foreach (TunnelPlan p in tunnelPlans) if (p.sunk) SunkRamps(p);
    }

    // ---- Walls in a town: a step in the ground, not a slope down to their foot ----

    // (with the box round each, tested first)
    struct WallSeg { public float ax, az, bx, bz, minX, maxX, minZ, maxZ; }
    WallSeg[] wallSegs;             // the walls and fences near the piece (ax, az, bx, bz): the stairs' digging stops at them

    void WallSegments()
    {
        if (wallSegs != null) return;
        var segs = new List<WallSeg>();
        foreach (var line in lines)
        {
            switch (line.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.Fence: case WorldLineKind.HighFence:
                case WorldLineKind.Hedge: case WorldLineKind.Cliff: case WorldLineKind.SmallCliff:
                    break;
                default:
                    continue;
            }
            float[] c = line.xz;
            for (int q = 0; q + 3 < c.Length; q += 2)
                segs.Add(new WallSeg { ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3],
                    minX = Math.Min(c[q], c[q + 2]), maxX = Math.Max(c[q], c[q + 2]), minZ = Math.Min(c[q + 1], c[q + 3]), maxZ = Math.Max(c[q + 1], c[q + 3]) });
        }
        wallSegs = segs.ToArray();
    }

    // A wall, fence, hedge or cliff runs within gap of here (no lamp or bench stands on one)
    bool NearWallLine(float x, float z, float gap)
    {
        WallSegments();
        float x0 = x - gap, x1 = x + gap, z0 = z - gap, z1 = z + gap;
        for (int i = 0; i < wallSegs.Length; i++)
        {
            ref WallSeg w = ref wallSegs[i];
            if (w.minX > x1 || w.maxX < x0 || w.minZ > z1 || w.maxZ < z0) continue;
            if (DistSeg(x, z, w.ax, w.az, w.bx, w.bz, out _, out _) < gap) return true;
        }
        return false;
    }

    // A straight from (ax, az) to (bx, bz) crosses a wall or fence
    bool AcrossWall(float ax, float az, float bx, float bz)
    {
        if (wallSegs == null) return false;
        float x0 = Math.Min(ax, bx), x1 = Math.Max(ax, bx), z0 = Math.Min(az, bz), z1 = Math.Max(az, bz);
        for (int i = 0; i < wallSegs.Length; i++)
        {
            ref WallSeg w = ref wallSegs[i];
            if (w.maxX < x0 || w.minX > x1 || w.maxZ < z0 || w.minZ > z1) continue;
            float d1x = bx - ax, d1z = bz - az, d2x = w.bx - w.ax, d2z = w.bz - w.az;
            float den = d1x * d2z - d1z * d2x;
            if (Math.Abs(den) < 1e-6f) continue;
            float t = ((w.ax - ax) * d2z - (w.az - az) * d2x) / den, u = ((w.ax - ax) * d1z - (w.az - az) * d1x) / den;
            if (t > 0.02f && t < 0.98f && u >= 0f && u <= 1f) return true;
        }
        return false;
    }

    // The short walled ways by the town's stairs, each level at its own height right up to its walls (RunLandings)
    void LandingHeights()
    {
        List<TvLanding> all = input.heights?.landings;
        if (all == null) return;
        foreach (TvLanding l in all)
        {
            float x0 = (float)(l.minE - input.centerE), z0 = (float)(l.minN - input.centerN), x1 = x0 + l.cols * TvLanding.Cell, z1 = z0 + l.rows * TvLanding.Cell;
            if (x1 < -R - 2f || x0 > R + 2f || z1 < -R - 2f || z0 > R + 2f) continue;
            ForNear((x0 + x1) / 2f, (z0 + z1) / 2f, (x0 + x1) / 2f, (z0 + z1) / 2f, (x1 - x0 + z1 - z0) / 2f + 2f, (k, d, qx, qz) =>
            {
                float x = k % N - R, z = k / N - R;
                double e = input.centerE + x, n = input.centerN + z;
                bool mine = l.At(e, n);
                // (the ground's corner just outside its cells, but on its own side of the wall)
                for (int dj = -2; dj <= 2 && !mine; dj++)
                    for (int di = -2; di <= 2 && !mine; di++)
                        if (di * di + dj * dj <= 5 && l.At(e + di * 0.45f, n + dj * 0.45f) && !AcrossWall(x, z, x + di * 0.45f, z + dj * 0.45f)) mine = true;
                if (mine && (!PlateLanding(l) || l.At(e, n))) F[k] = l.LevelAt(e, n) - baseHeight;
            });
        }
    }

    // The street in the corners between walls and by a wall's end, where WallSteps has no free side to read: the heights'
    // cells lie across the wall there, so single metres of the street sank towards the other side's ground (2026-12-12,
    // Anders on the Carignano bridge: "platt och fint på hela toppen"). Such a metre takes the height of the street
    // beside it, on its own side of the walls
    void StreetCorners()
    {
        WallSegments();
        const float By = 1.7f;
        var set = new List<(int k, float y)>();
        var near = new List<(float y, int di, int dj)>();
        for (int j = 3; j < N - 3; j++)
            for (int i = 3; i < N - 3; i++)
            {
                int k = j * N + i;
                float f = F[k];
                if (Math.Abs(F[k - 1] - f) < 0.5f && Math.Abs(F[k + 1] - f) < 0.5f && Math.Abs(F[k - N] - f) < 0.5f && Math.Abs(F[k + N] - f) < 0.5f) continue;
                float x = i - R, z = j - R;
                var own = Base(CellAt(x, z));
                if (own == WorldCell.Building || own == WorldCell.Water || !NearWallLine(x, z, By + 0.9f) || StairDist(x, z) < 1.5f) continue;
                near.Clear();
                for (int dj = -3; dj <= 3; dj++)
                    for (int di = -3; di <= 3; di++)
                    {
                        float nx = x + di, nz = z + dj;
                        if (di == 0 && dj == 0 || di * di + dj * dj > 10 || Base(CellAt(nx, nz)) != WorldCell.Paved || NearWallLine(nx, nz, By) || AcrossWall(x, z, nx, nz)) continue;
                        near.Add((F[k + dj * N + di], di, dj));
                    }
                if (near.Count < 4) continue;
                // (the street there as most of it lies: not what is past the wall's end, down on the other side)
                near.Sort((a, b) => a.y.CompareTo(b.y));
                float mid = near[near.Count / 2].y;
                int all = near.Count;
                near.RemoveAll(v => Math.Abs(v.y - mid) > 0.8f);
                if (near.Count < 4 || near.Count * 10 < all * 6) continue;
                // On in the street's own slope, read from its nearest metres
                float sw = 0f, sum = 0f;
                foreach (var v in near) { float w = 1f / (v.di * v.di + v.dj * v.dj); sw += w; sum += w * v.y; }
                float y = sum / sw;
                if (Math.Abs(y - f) < 0.4f || (y > f && BeforeMouth(x, z))) continue;
                set.Add((k, y));
            }
        foreach (var (k, y) in set) F[k] = y;
    }

    // Right in front of a tunnel's mouth: the way down to it is meant to lie lower than the street beside it
    bool BeforeMouth(float x, float z)
    {
        double e = input.centerE + x, n = input.centerN + z;
        List<float[]> all = input.town.tunnels;
        for (int q = 0; q < all.Count; q++)
        {
            float[] t = all[q];
            if (t.Length < 4) continue;
            float half = Math.Max(1.2f, (q < input.town.tunnelWidths.Count ? input.town.tunnelWidths[q] : 0f) / 2f) + 1f;
            for (int end = 0; end < 2; end++)
            {
                int a = end == 0 ? 0 : t.Length - 2, b = end == 0 ? 2 : t.Length - 4;
                double ox = t[a] - t[b], oz = t[a + 1] - t[b + 1], len = Math.Sqrt(ox * ox + oz * oz);
                if (len < 0.1) continue;
                ox /= len; oz /= len;
                double dx = e - t[a], dz = n - t[a + 1], along = dx * ox + dz * oz;
                if (along > -0.5 && along < 14.0 && Math.Abs(-dx * oz + dz * ox) < half) return true;
            }
        }
        return false;
    }

    // A wall with the ground higher on one side (2026-11-23, Anders: a town map draws a drop as a wall, not as a
    // cliff; the ground on the high side is level with the wall's top, it does not slope down to the wall's foot):
    // the ground beside it is flat at each side's own height, so the wall stands as a step. Worked out from the map's
    // heights alone, so neighbouring pieces agree.
    // Each side's height is read only as far out as that side is free: up to 4 m, but never across another wall,
    // fence or cliff (2026-12-06, Anders: small asphalt hills along houses and edges; the ground
    // should be flat. Two walls a couple of metres apart each read the other's far side and raised and dug the strip
    // between them in stripes, and the ground round a wall's free end was lifted in a round mound). A point is only
    // shaped by a wall it is not cut off from by another, and only beside the wall, not round its free ends.
    void WallSteps()
    {
        foreach (var line in lines)
        {
            if (line.kind != WorldLineKind.HighWall && line.kind != WorldLineKind.Wall) continue;
            float[] c = line.xz;
            int nPts = c.Length / 2;
            // The wall's length so far at each point, and whether each end stands free: a free end's step tapers
            // off over its last metres, as a retaining wall in a slope does, so the ledge it holds ends without a
            // mound (an end at a house or at another wall, fence or cliff keeps its full step)
            var run = new float[nPts];
            for (int i = 1; i < nPts; i++) run[i] = run[i - 1] + (float)Math.Sqrt((c[2 * i] - c[2 * i - 2]) * (c[2 * i] - c[2 * i - 2]) + (c[2 * i + 1] - c[2 * i - 1]) * (c[2 * i + 1] - c[2 * i - 1]));
            float total = run[nPts - 1];
            bool freeStart = FreeWallEnd(line, c[0], c[1]), freeEnd = FreeWallEnd(line, c[c.Length - 2], c[c.Length - 1]);
            const float Taper = 3f;
            // A short wall standing free at both ends is a garden wall or a bed's edge, not a terrace: no step
            if (freeStart && freeEnd && total < 8f) continue;
            // The edge of a bridge, between its openings (2026-12-12, Anders: "Följ kartan"): the heights' cells lie across it,
            // half the street's height and half the land's, so the street sloped out over the wall for a few metres. The
            // street's level right up to the wall and the land's from its foot, read beyond those cells
            bool[] along1 = BridgeEdge(c);
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                float sx = bx - ax, sz = bz - az, sl = (float)Math.Sqrt(sx * sx + sz * sz);
                if (sl < 0.3f) continue;
                float ux = sx / sl, uz = sz / sl, nx = -uz, nz = ux;
                // Round a joint with the next or last piece of the same wall the ground may follow; never round a free end
                bool bridge = along1 != null && along1[q / 2];
                float far = bridge ? 5f : 4f;
                bool openA = q == 0 || bridge && !along1[q / 2 - 1], openB = q + 4 >= c.Length || bridge && !along1[q / 2 + 1];
                // How far each side is free, and its height there, every metre along the piece
                int steps = Math.Max(1, (int)Math.Ceiling(sl));
                var reachP = new float[steps + 1]; var reachM = new float[steps + 1];
                var hP = new float[steps + 1]; var hM = new float[steps + 1]; var sharp = new float[steps + 1];
                for (int s2 = 0; s2 <= steps; s2++)
                {
                    float t = sl * s2 / steps, px = ax + ux * t, pz = az + uz * t;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float free = 0f;
                        for (float d = 0.5f; d <= far + 0.01f; d += 0.5f)
                        {
                            float x = px + nx * side * d, z = pz + nz * side * d;
                            if (AcrossWall(px + nx * side * 0.08f, pz + nz * side * 0.08f, x, z)) break;
                            free = d;
                        }
                        float hh = free >= 1.5f ? Plain(px + nx * side * free, pz + nz * side * free) : float.NaN;
                        if (side > 0) { reachP[s2] = free; hP[s2] = hh; } else { reachM[s2] = free; hM[s2] = hh; }
                    }
                    // A step only where the map's ground already drops at the wall (a terrace, RunTerraces): the drop
                    // within a metre each side much steeper than across both sides. A wall standing in an even slope
                    // stays in the slope (2026-12-06: a ledge was cut along such walls and stood out at their ends
                    // like a block of earth)
                    float rp = reachP[s2], rm = reachM[s2];
                    if (rp >= 1.5f && rm >= 1.5f)
                    {
                        float near = Math.Abs(Plain(px + nx * 1f, pz + nz * 1f) - Plain(px - nx * 1f, pz - nz * 1f)) / 2f;
                        float wide = Math.Abs(hP[s2] - hM[s2]) / (rp + rm);
                        sharp[s2] = wide > 1e-3f ? Sm(1.4f, 2.2f, near / wide) : 0f;
                        // (a whole storey and more from the one side to the other is a drop, however the map's cells share it out: the
                        // upper ground dipped in holes along the wall; 2027-01-01, ML test at 3047,1636)
                        sharp[s2] = Math.Max(sharp[s2], Sm(3.5f, 5f, Math.Abs(hP[s2] - hM[s2])));
                        if (bridge) sharp[s2] = Math.Max(sharp[s2], Sm(1.5f, 2f, Math.Abs(hP[s2] - hM[s2])));
                    }
                }
                // By an end at another wall the heights' cells lie across that wall too: the high side goes on as it was 3 m in
                // (a pit in the corner between two walls; 2027-01-01, ML test at 3049,1636)
                void Corner(int at, int step)
                {
                    int inner = at + 3 * step;
                    if (inner < 0 || inner > steps || float.IsNaN(hP[inner]) || float.IsNaN(hM[inner]) || Math.Abs(hP[inner] - hM[inner]) < 3.5f) return;
                    float[] high = hP[inner] > hM[inner] ? hP : hM;
                    for (int i = at; i != inner; i += step) if (!float.IsNaN(high[i]) && high[i] < high[inner] - 0.5f) high[i] = high[inner];
                }
                if (run[q / 2] < 0.3f && !freeStart) Corner(0, 1);
                if (total - run[q / 2 + 1] < 0.3f && !freeEnd) Corner(steps, -1);
                // Even along the wall: each metre's height the mean of it and its neighbours
                float[] Even(float[] h)
                {
                    var o = new float[h.Length];
                    for (int i = 0; i < h.Length; i++)
                    {
                        float sum = 0f; int cnt = 0;
                        for (int j = Math.Max(0, i - 2); j <= Math.Min(h.Length - 1, i + 2); j++) if (!float.IsNaN(h[j])) { sum += h[j]; cnt++; }
                        o[i] = float.IsNaN(h[i]) || cnt == 0 ? h[i] : sum / cnt;
                    }
                    return o;
                }
                hP = Even(hP); hM = Even(hM); sharp = Even(sharp);
                ForNear(ax, az, bx, bz, far - 0.5f, (k, d, qx, qz) =>
                {
                    float x = k % N - R, z = k / N - R;
                    float along = (x - ax) * ux + (z - az) * uz;
                    if ((openA && along < -0.05f) || (openB && along > sl + 0.05f)) return;
                    float off = (x - qx) * nx + (z - qz) * nz;
                    int side = off >= 0f ? 1 : -1;
                    // Beyond a corner of the wall: what lies along its next piece is that piece's, and the wedge between the two
                    // is outside the corner, whichever side of this piece's own line it is (2027-01-01, ML test at 3046,1615: the
                    // garden inside a corner stood up outside it as a block of paving)
                    if (along < -0.05f && q > 0 || along > sl + 0.05f && q + 5 < c.Length)
                    {
                        bool start = along < 0f;
                        float vx = start ? ax : bx, vz = start ? az : bz, wx = start ? c[q - 2] - ax : c[q + 4] - bx, wz = start ? c[q - 1] - az : c[q + 5] - bz;
                        float wl = (float)Math.Sqrt(wx * wx + wz * wz);
                        if (wl >= 0.3f)
                        {
                            wx /= wl; wz /= wl;
                            // (the next piece's direction as this one runs; to its left is positive there too)
                            float turn = ux * wz - uz * wx;
                            float other = start ? (x - vx) * wz - (z - vz) * wx : -(x - vx) * wz + (z - vz) * wx;
                            bool beside = (x - vx) * wx + (z - vz) * wz > 0.05f;
                            if (Math.Abs(turn) > 0.3f)
                            {
                                if (beside) { if (other >= 0f != side > 0) return; }
                                else side = turn > 0f ? -1 : 1;
                            }
                        }
                    }
                    int s2 = Math.Max(0, Math.Min(steps, (int)Math.Round(Math.Max(0f, Math.Min(sl, along)) / sl * steps)));
                    float hThis = side > 0 ? hP[s2] : hM[s2], hOther = side > 0 ? hM[s2] : hP[s2];
                    float reach = side > 0 ? reachP[s2] : reachM[s2];
                    if (float.IsNaN(hThis) || float.IsNaN(hOther) || Math.Abs(hThis - hOther) < 0.3f) return;
                    if (d > reach) return;
                    if (AcrossWall(qx + nx * side * 0.08f, qz + nz * side * 0.08f, x, z)) return;
                    // Flat out to where the side's height was read, with no soft blend back: a blend between the flat
                    // and ground that goes on falling (or rising) beyond made a low ridge along the wall's foot (or a
                    // groove along its top). Faded in with the drop, so a wall whose drop wavers round the limit
                    // makes no patches.
                    float w = Sm(0.3f, 0.6f, Math.Abs(hThis - hOther)) * sharp[s2];
                    float at = run[q / 2] + Math.Max(0f, Math.Min(sl, along));
                    if (freeStart) w *= Sm(0f, Taper, at);
                    if (freeEnd) w *= Sm(0f, Taper, total - at);
                    // (a bridge's, read further out: eased into the land there, no ledge where a hillside climbs on)
                    if (bridge) w *= 1f - Sm(far - 2f, far - 0.5f, d);
                    if (hThis > hOther) F[k] = Math.Max(F[k], Lerp(F[k], hThis, w));      // the high side: flat up to the top
                    else F[k] = Math.Min(F[k], Lerp(F[k], hThis, w));                     // the low side: flat to the foot
                });
            }
        }
    }

    // A ledge out from a bridge's street (TvTown.FindBays) is level with the street, and so is the street along it: the
    // street's height is read a few metres in from the edge, beyond the heights' cells that the slope below pulled down
    void LevelBays()
    {
        foreach (float[] b in input.town.bays)
        {
            var r = new float[8];
            for (int q = 0; q < 8; q += 2) { r[q] = (float)(b[q] - input.centerE); r[q + 1] = (float)(b[q + 1] - input.centerN); }
            float gx = r[2] - r[0], gz = r[3] - r[1], gap = (float)Math.Sqrt(gx * gx + gz * gz);
            gx /= gap; gz /= gap;
            // in: from the ledge towards the street
            float ix = -gz, iz = gx;
            if ((r[4] + r[6] - r[0] - r[2]) * ix + (r[5] + r[7] - r[1] - r[3]) * iz > 0f) { ix = -ix; iz = -iz; }
            const float In = 5f, Past = 8f;
            // (a narrow walled way has no such clear street: left as it is)
            if (AcrossWall(r[0] + gx * gap / 2f, r[1] + gz * gap / 2f, r[0] + gx * gap / 2f + ix * (In + 1f), r[1] + gz * gap / 2f + iz * (In + 1f))) continue;
            float At(float s)
            {
                float sum = 0f;
                for (int k = -1; k <= 1; k++) sum += Plain(r[0] + gx * (s + k) + ix * In, r[1] + gz * (s + k) + iz * In);
                return sum / 3f;
            }
            float cx = (r[0] + r[2] + r[4] + r[6]) / 4f, cz = (r[1] + r[3] + r[5] + r[7]) / 4f;
            ForNear(cx, cz, cx, cz, 18f, (k, d, qx, qz) =>
            {
                float x = k % N - R, z = k / N - R, s = (x - r[0]) * gx + (z - r[1]) * gz, o = (x - r[0]) * ix + (z - r[1]) * iz;
                if (o < 0f ? !InBay(r, x, z) : o > In || s < -Past || s > gap + Past) return;
                // Beside the ledge only this side of the street's own wall
                if (o >= 0f && (s < 0f || s > gap) && AcrossWall(r[0] + gx * Math.Max(0.3f, Math.Min(gap - 0.3f, s)) + ix * In, r[1] + gz * Math.Max(0.3f, Math.Min(gap - 0.3f, s)) + iz * In, x - ix * 0.12f, z - iz * 0.12f)) return;
                float w = o <= 0f ? 1f : (1f - Sm(In - 2.5f, In, o)) * Sm(-Past, -Past + 3f, s) * (1f - Sm(gap + Past - 3f, gap + Past, s));
                F[k] = Math.Max(F[k], Lerp(F[k], At(Math.Max(0f, Math.Min(gap, s))), w));
            });
        }
    }

    static bool InBay(float[] r, float x, float z)
    {
        bool inside = false;
        for (int i = 0, j = 6; i < 8; j = i, i += 2)
            if ((r[i + 1] > z) != (r[j + 1] > z) && x < (r[j] - r[i]) * (z - r[i + 1]) / (r[j + 1] - r[i + 1]) + r[i]) inside = !inside;
        return inside;
    }

    // Which stretches of a wall go on along a bridge from an opening under it (TvTown.tags): the bridge's edge, up to
    // where the wall turns away (null: none)
    bool[] BridgeEdge(float[] c)
    {
        TvTown town = input.town;
        if (town == null || town.tags.Count == 0) return null;
        double ce = input.centerE, cn = input.centerN;
        int n = c.Length / 2;
        bool[] on = null;
        for (int e = 0; e < 2; e++)
        {
            int at = e == 0 ? 0 : c.Length - 2;
            foreach (float[] t in town.tags)
                for (int q = 0; q < 2; q++)
                {
                    int ta = q == 0 ? 0 : t.Length - 2, to = q == 0 ? 2 : t.Length - 4;
                    float gx = (float)(t[ta] - ce) - c[at], gz = (float)(t[ta + 1] - cn) - c[at + 1];
                    if (gx * gx + gz * gz > 4f) continue;
                    float ex = t[ta] - t[to], ez = t[ta + 1] - t[to + 1], m = Math.Max(1e-3f, (float)Math.Sqrt(ex * ex + ez * ez));
                    ex /= m; ez /= m;
                    float gone = 0f;
                    for (int i = 0; i + 1 < n && gone < 40f; i++)
                    {
                        int a = e == 0 ? i : n - 1 - i, b = e == 0 ? i + 1 : n - 2 - i;
                        float dx = c[2 * b] - c[2 * a], dz = c[2 * b + 1] - c[2 * a + 1], l = Math.Max(1e-3f, (float)Math.Sqrt(dx * dx + dz * dz));
                        dx /= l; dz /= l;
                        // (it may bend with the bridge, but not turn a corner)
                        if (l > 0.3f && dx * ex + dz * ez < 0.8f) break;
                        if (l > 0.3f) { ex = dx; ez = dz; }
                        (on ?? (on = new bool[n]))[Math.Min(a, b)] = true;
                        gone += l;
                    }
                }
        }
        return on;
    }

    // A wall's end stands free: no house within 1.5 m and no other wall, fence, hedge, cliff or stairs within 1 m
    bool FreeWallEnd((WorldLineKind kind, float[] xz) own, float x, float z)
    {
        if (Base(CellAt(x, z)) == WorldCell.Building) return false;
        for (int k = 0; k < 8; k++)
        {
            float a = k * 0.785398f;
            if (Base(CellAt(x + (float)Math.Cos(a) * 1.5f, z + (float)Math.Sin(a) * 1.5f)) == WorldCell.Building) return false;
        }
        foreach (var line in lines)
        {
            if (line.xz == own.xz) continue;
            switch (line.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.Fence: case WorldLineKind.HighFence:
                case WorldLineKind.Hedge: case WorldLineKind.Cliff: case WorldLineKind.SmallCliff: case WorldLineKind.Stairs:
                    break;
                default:
                    continue;
            }
            float[] c = line.xz;
            for (int q = 0; q + 3 < c.Length; q += 2)
                if (DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out _, out _) < 1f) return false;
        }
        return true;
    }

    // ---- Stairs ----

    // Stairs always climb (2026-11-20, Anders: flat stairs looked wrong), and at a real stair angle (2026-11-23,
    // Anders: a street climbed evenly up to a flat stair; it should be flat up to the stairs and then steeply up them).
    // Which way they climb: the map's heights a little beyond each end when they differ; else up to the house the
    // stairs lead to (steps up to a door); else the way the land rises round them; else up along the line as drawn.
    // When the land falls away from the low end, the ground in front is dug to a flat way in, as far as the map's own
    // ground is that low. Where the land is flat they go a little down at the low end and a little up at the top
    // (2026-11-23, Anders: no deep pit like a bomb crater, half steep at both ends), and stairs whose ends are near
    // each other share those ends' heights, so stairs that belong together work together (a sunken yard, a terrace).
    // The digging and raising stay narrow and stop at walls, fences and houses.
    const float StairGrade = 0.55f;
    const float StairLanding = 4f;      // how far ahead of a top the land is looked at, and carried level at most

    class StairPlan
    {
        public float[] c;
        public float[] along;
        public float total, half;
        public int sign;                                // +1: climbs from the line's first point
        public float lx, lz, lux, luz, tx, tz, tux, tuz; // the low and the high end, each with its way out
        public float hLow, hHigh;                       // the heights of the low and the high end
        public float dig;                               // a flat way in dug out this far in front of the low end (0: none)
        public bool solid;                              // ... and straight, built exactly (PlateHeights)
        public bool spiral;                             // its steps are ground of their own (SpiralStairs), the land stays
        public bool door;                               // steps up to a door: nothing dug or raised
        public float reach;                             // how far beyond the top the land reaches the top's height
        public bool[] atLanding = new bool[2];          // its low and its high end on a landing with its own height (RunLandings)
        public bool fixedLevels;                        // down to the way under a deck (DeckLevels): not shared
        // Its height so many metres along its line
        public float LevelAt(float s) { float f = Math.Max(0f, Math.Min(1f, s / total)); return hLow + (hHigh - hLow) * (sign < 0 ? 1f - f : f); }
    }

    // The ground by a stairs' end: a short walled way there has its own height (LandingHeights)
    float AtStairs(float x, float z)
    {
        float l = LandingAt(x, z);
        return float.IsNaN(l) ? Plain(x, z) : l;
    }

    float LandingAt(float x, float z)
    {
        List<TvLanding> all = input.heights?.landings;
        if (all != null)
            foreach (TvLanding l in all)
                if (l.At(input.centerE + x, input.centerN + z)) return l.LevelAt(input.centerE + x, input.centerN + z) - baseHeight;
        return float.NaN;
    }

    // tight: a spiral, whose ends' levels are right at them (a step further out is the deck it winds up to)
    StairPlan PlanStairs(float[] c, float width, bool tight = false)
    {
        int n = c.Length / 2;
        if (n < 2) return null;
        var along = new float[n];
        for (int i = 1; i < n; i++)
            along[i] = along[i - 1] + (float)Math.Sqrt((c[i * 2] - c[i * 2 - 2]) * (c[i * 2] - c[i * 2 - 2]) + (c[i * 2 + 1] - c[i * 2 - 1]) * (c[i * 2 + 1] - c[i * 2 - 1]));
        float total = along[n - 1];
        if (total < 0.6f || total > 80f) return null;
        float ax = c[0], az = c[1], bx = c[c.Length - 2], bz = c[c.Length - 1];
        float adx = c[0] - c[2], adz = c[1] - c[3], al = Math.Max(0.01f, (float)Math.Sqrt(adx * adx + adz * adz));
        float bdx = c[c.Length - 2] - c[c.Length - 4], bdz = c[c.Length - 1] - c[c.Length - 3], bl = Math.Max(0.01f, (float)Math.Sqrt(bdx * bdx + bdz * bdz));
        adx /= al; adz /= al; bdx /= bl; bdz /= bl;
        var p = new StairPlan { c = c, along = along, total = total, half = (width > 0.5f ? width : 2f) / 2f };
        float far = tight ? 0.1f : 2.5f, near = tight ? 0.1f : 1.5f;
        float hA = AtStairs(ax + adx * far, az + adz * far), hB = AtStairs(bx + bdx * far, bz + bdz * far);
        float dh = hB - hA;
        float need = Math.Max(0.45f, Math.Min(total * StairGrade, 6f));
        if (Math.Abs(dh) >= 0.3f) p.sign = Math.Sign(dh);
        else
        {
            bool houseA = Base(CellAt(ax + adx * 1.2f, az + adz * 1.2f)) == WorldCell.Building;
            bool houseB = Base(CellAt(bx + bdx * 1.2f, bz + bdz * 1.2f)) == WorldCell.Building;
            if (houseB && !houseA) p.sign = 1;
            else if (houseA && !houseB) p.sign = -1;
            else
            {
                float wide = AtStairs(bx + bdx * 9f, bz + bdz * 9f) - AtStairs(ax + adx * 9f, az + adz * 9f);
                p.sign = Math.Abs(wide) > 0.1f ? Math.Sign(wide) : 1;
            }
        }
        bool up = p.sign > 0;
        p.lx = up ? ax : bx; p.lz = up ? az : bz; p.lux = up ? adx : bdx; p.luz = up ? adz : bdz;
        p.tx = up ? bx : ax; p.tz = up ? bz : az; p.tux = up ? bdx : adx; p.tuz = up ? bdz : adz;
        p.door = Base(CellAt(p.tx + p.tux * 1.2f, p.tz + p.tuz * 1.2f)) == WorldCell.Building;
        // The street at the low end keeps its height (2026-11-25, Anders: the stairs dug big holes in a street that is
        // level everywhere else). The flight starts on the ground there; when the land at the top is not high enough
        // for a real stair, the top is raised and carried on level beyond the stairs (ShapeStairEnds), and the land
        // round it is rounded off softly, rather than digging the street out below.
        p.hLow = AtStairs(p.lx + p.lux * near, p.lz + p.luz * near);
        p.atLanding[0] = !float.IsNaN(LandingAt(p.lx + p.lux * near, p.lz + p.luz * near));
        p.atLanding[1] = !float.IsNaN(LandingAt(p.tx + p.tux, p.tz + p.tuz));
        p.dig = 0f;
        float hTop = AtStairs(p.tx + p.tux, p.tz + p.tuz);
        if (p.door)
        {
            p.hHigh = p.hLow + Math.Max(0.45f, Math.Min(total * 0.5f, 1.4f));
            return p;
        }
        // The land ahead of the top, up to 4 m on: the stairs climb to the height it reaches there (a real stair
        // angle at most), and the ground between is carried level from the top (ShapeStairEnds). On flat land they
        // climb a little, at most a metre, and the top is a gentle mound. (Up to 12 m before 2026-12-06, Anders:
        // small asphalt hills by houses and edges; the top was carried level up to 12 m over land that only rose
        // slowly, a raised shelf with its sides rounded off like a hill. The land rises on from a short landing.)
        float ahead = hTop;
        p.reach = 0f;
        for (float d = 1f; d <= StairLanding; d += 1f)
        {
            float h = AtStairs(p.tx + p.tux * d, p.tz + p.tuz * d);
            if (Base(CellAt(p.tx + p.tux * d, p.tz + p.tuz * d)) == WorldCell.Building) break;
            if (h > ahead) { ahead = h; p.reach = d; }
            if (ahead - p.hLow >= need) break;
        }
        float want = Math.Max(Math.Abs(dh) < 0.3f ? Math.Max(0.45f, Math.Min(total * 0.2f, 1f)) : 0.45f, Math.Min(need, ahead - p.hLow));
        p.hHigh = Math.Max(hTop, p.hLow + want);
        // On paving the top is no higher than the paving round it lies, evened out as the ground is (FlattenAsphalt): a flight
        // ended a metre up in the air on a block of earth (2027-01-01, ML test at 3034,1625)
        if (!tight && input.town != null && Base(CellAt(p.tx + p.tux, p.tz + p.tuz)) == WorldCell.Paved)
        {
            float sum = 0f; int count = 0;
            for (int i = -3; i <= 3; i++)
                for (int j = 0; j <= 4; j++)
                {
                    float x = p.tx + p.tux * (0.5f + j) - p.tuz * i, z = p.tz + p.tuz * (0.5f + j) + p.tux * i;
                    if (Base(CellAt(x, z)) != WorldCell.Paved || AcrossWall(p.tx + p.tux * 0.3f, p.tz + p.tuz * 0.3f, x, z)) continue;
                    float y = AtStairs(x, z);
                    if (Math.Abs(y - hTop) > 1.5f) continue;
                    sum += y; count++;
                }
            if (count >= 8 && p.hHigh > sum / count + 0.2f && sum / count - p.hLow > 1.5f) p.hHigh = sum / count;
        }
        return p;
    }

    // Stairs with ends near each other (6 m) share those ends' heights
    static void JoinStairs(List<StairPlan> plans)
    {
        const float Near = 6f;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < plans.Count; i++)
                for (int j = i + 1; j < plans.Count; j++)
                {
                    StairPlan a = plans[i], b = plans[j];
                    if (a.door || b.door || a.fixedLevels || b.fixedLevels) continue;
                    for (int ea = 0; ea < 2; ea++)
                        for (int eb = 0; eb < 2; eb++)
                        {
                            float axp = ea == 0 ? a.lx : a.tx, azp = ea == 0 ? a.lz : a.tz, bxp = eb == 0 ? b.lx : b.tx, bzp = eb == 0 ? b.lz : b.tz;
                            if ((axp - bxp) * (axp - bxp) + (azp - bzp) * (azp - bzp) > Near * Near) continue;
                            if (a.atLanding[ea] || b.atLanding[eb]) continue;
                            float ha = ea == 0 ? a.hLow : a.hHigh, hb = eb == 0 ? b.hLow : b.hHigh, h = (ha + hb) / 2f;
                            if (ea == 0) a.hLow = h; else a.hHigh = h;
                            if (eb == 0) b.hLow = h; else b.hHigh = h;
                        }
                    // Always a climb
                    foreach (StairPlan s in new[] { a, b })
                        if (s.hHigh - s.hLow < 0.45f) { float m = (s.hHigh + s.hLow) / 2f; s.hLow = m - 0.225f; s.hHigh = m + 0.225f; }
                }
    }

    void ShapeStairEnds(StairPlan p)
    {
        if (p.door || p.spiral) return;
        // The low end: a short flat way in at the street's own height (only small corrections)
        float atLow = AtStairs(p.lx, p.lz);
        Shape(p.lx, p.lz, p.lux, p.luz, p.half, Math.Max(1.5f, Math.Min(3f, Math.Abs(atLow - p.hLow) * 1.5f)), p.hLow);
        // The top: carried on level beyond the stairs, then rounded softly down into the land on every side
        float atTop = AtStairs(p.tx + p.tux, p.tz + p.tuz), lift = p.hHigh - atTop;
        if (lift > 0.05f) Raise(p, Math.Max(1.5f, p.reach), Math.Max(3f, Math.Min(8f, lift * 2.5f)));
        else Shape(p.tx, p.tz, p.tux, p.tuz, p.half, 2f, p.hHigh);
    }

    // The ground beyond the top of stairs lifted to their top: level for len metres a little wider than the stairs,
    // and then rounded down into the land over ease metres ahead and to the sides (a soft mound, never a pit). Not on
    // houses, and not past a wall or fence.
    void Raise(StairPlan p, float len, float ease)
    {
        float tx = p.tx, tz = p.tz, ux = p.tux, uz = p.tuz, level = p.hHigh;
        float wide = p.half + 0.8f, reach = wide + ease;
        ForNear(tx, tz, tx + ux * (len + ease), tz + uz * (len + ease), reach, (k, d, qx, qz) =>
        {
            float x = k % N - R, z = k / N - R;
            float along = (x - tx) * ux + (z - tz) * uz;
            float side = Math.Abs(-(x - tx) * uz + (z - tz) * ux);
            // (back beside the flight's last steps it is rounded off as softly: cut off level with the top step it stood up as a
            // wall of earth across the end of the stairs; 2027-01-01, ML test at 3034,1625)
            if (along < -0.3f && side < p.half + 0.7f || along < -ease) return;
            if (Base(CellAt(x, z)) == WorldCell.Building) return;
            if (AcrossWall(tx + ux * 0.3f, tz + uz * 0.3f, x, z)) return;
            // Never over another flight (its own ground is set by ApplyStairs)
            foreach (var l in townLines)
            {
                if (l.kind != 3 || l.xz == p.c) continue;
                float oh = (l.w > 0.5f ? l.w : 2f) / 2f + 1.5f;
                for (int q = 0; q + 3 < l.xz.Length; q += 2)
                    if (DistSeg(x, z, l.xz[q], l.xz[q + 1], l.xz[q + 2], l.xz[q + 3], out _, out _) < oh) return;
            }
            float da = along < 0f ? -along : Math.Max(0f, along - len), ds = Math.Max(0f, side - wide);
            float w = 1f - Sm(0f, ease, (float)Math.Sqrt(da * da + ds * ds));
            if (w <= 0f) return;
            F[k] = Math.Max(F[k], Lerp(F[k], level, w));
        });
    }

    // again: only the steps' own ground once more, where something else has moved it a little
    void ApplyStairs(StairPlan p, bool again = false)
    {
        if (p.spiral) return;
        float[] c = p.c;
        float rise = p.hHigh - p.hLow;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            int seg = q / 2;
            float sx = c[q], sz = c[q + 1], ex = c[q + 2], ez = c[q + 3];
            float segLen = p.along[seg + 1] - p.along[seg];
            ForNear(sx, sz, ex, ez, p.half + 2f, (k, d, qx, qz) =>
            {
                float x = k % N - R, z = k / N - R;
                if (d > p.half + 0.1f && AcrossWall(qx, qz, x, z)) return;
                float t = segLen > 0.01f ? (float)Math.Sqrt((qx - sx) * (qx - sx) + (qz - sz) * (qz - sz)) / segLen : 0f;
                float f = (p.along[seg] + t * segLen) / p.total;
                if (p.sign < 0) f = 1f - f;
                float y = p.hLow + rise * f;
                if (again)
                {
                    // (however much it was moved, unless the flight goes down into what dug it there: the way out of a tunnel close
                    // beside a flight dug it out in the middle, so it stood in three parts; 2027-01-02, Anders on Oslo at 4905,2766)
                    if (d <= p.half + 0.15f && InTunnel(x, z, 0.3f) == null && (Math.Abs(F[k] - y) < 1.5f || !OnSunkWay(x, z, 0.3f) && HallAt(x, z, 0.3f) == null)) F[k] = y;
                    return;
                }
                // (a steep flight's own plane out past its cheeks: the metre's square across its edge drew the bank in over the steps)
                F[k] = Lerp(y, F[k], Sm(p.half + (rise > 0.6f * p.total ? 0.7f : 0.15f), p.half + 2f, d));
                // (steep stairs between two floors: where the ground shows between the steps it is paved, not the bed's grass)
                if (rise > 0.7f * p.total && input.town != null && input.town.taggedBridges.Count > 0 && d <= p.half + 0.6f && Base(CellAt(x, z)) != WorldCell.Paved) AsphaltAt(k, 1f);
            });
        }
    }

    // The earth beside stairs: never a trench along them. Where the land beside falls away it is a bank from the steps,
    // 1 in 2 at first and steeper farther out; paving and yards beside them, and what is past a wall, keep their own height
    // (2026-12-11, Anders on the stairs down at 2882,1536: "ser marken till höger här. Hur du kommer ner lite fult")
    List<StairPlan> stairPlans;

    // How high a bank falling 1 in 1 from the side of the nearest steps stands at x, z (none near: far down)
    float BankBeside(float x, float z)
    {
        float best = float.MinValue;
        if (stairPlans == null) return best;
        foreach (StairPlan p in stairPlans)
            for (int q = 0; q + 3 < p.c.Length && !p.door && !p.spiral; q += 2)
            {
                float d = DistSeg(x, z, p.c[q], p.c[q + 1], p.c[q + 2], p.c[q + 3], out float qx, out float qz) - p.half - 0.15f;
                if (d > 4f || AcrossWall(qx, qz, x, z)) continue;
                float sx = qx - p.c[q], sz = qz - p.c[q + 1];
                float f = (p.along[q / 2] + (float)Math.Sqrt(sx * sx + sz * sz)) / p.total;
                best = Math.Max(best, p.hLow + (p.hHigh - p.hLow) * (p.sign < 0 ? 1f - f : f) - Math.Max(0f, d));
            }
        return best;
    }

    // The ground beyond a piece's edge as the next piece lays it by a flight of stairs going over the edge (ApplyStairs): a
    // wall along the stairs went down and up again in a V there (2027-01-01, Gooners University at 1244,2136)
    float BesideStairs(float x, float z, float land)
    {
        if (stairPlans == null) return land;
        foreach (StairPlan p in stairPlans)
            for (int q = 0; q + 3 < p.c.Length && !p.door && !p.spiral; q += 2)
            {
                float d = DistSeg(x, z, p.c[q], p.c[q + 1], p.c[q + 2], p.c[q + 3], out float qx, out float qz);
                if (d >= p.half + 2f || d > p.half + 0.1f && AcrossWall(qx, qz, x, z)) continue;
                float sx = qx - p.c[q], sz = qz - p.c[q + 1];
                return Lerp(p.LevelAt(p.along[q / 2] + (float)Math.Sqrt(sx * sx + sz * sz)), land, Sm(p.half + (p.hHigh - p.hLow > 0.6f * p.total ? 0.7f : 0.15f), p.half + 2f, d));
            }
        return land;
    }

    void StairBanks(StairPlan p)
    {
        if (p.door || p.spiral) return;
        const float Wide = 6f;
        float[] c = p.c;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            int seg = q / 2;
            float sx = c[q], sz = c[q + 1], ex = c[q + 2], ez = c[q + 3], segLen = p.along[seg + 1] - p.along[seg];
            if (segLen < 0.01f) continue;
            ForNear(sx, sz, ex, ez, p.half + Wide, (k, d, qx, qz) =>
            {
                float off = d - p.half - 0.15f;
                if (off <= 0f) return;
                float x = k % N - R, z = k / N - R;
                int b = Base(CellAt(x, z));
                if (b == WorldCell.Paved || b == WorldCell.Plot || b == WorldCell.Building || b == WorldCell.Water || StairDist(x, z) < 0.3f) return;
                float f = (p.along[seg] + (float)Math.Sqrt((qx - sx) * (qx - sx) + (qz - sz) * (qz - sz))) / p.total;
                float bank = p.hLow + (p.hHigh - p.hLow) * (p.sign < 0 ? 1f - f : f) - 0.5f * off - 0.12f * off * off;
                if (F[k] < bank && !AcrossWall(qx, qz, x, z)) F[k] = bank;
            });
        }
    }

    // The ground out from an end of stairs (from lx, lz along ux, uz) brought to level: flat for len metres a little
    // wider than the stairs, easing back into the land over 3 m beyond and 1.5 m to the sides. Not on houses, and not
    // past a wall or fence (that ground keeps its own height).
    void Shape(float lx, float lz, float ux, float uz, float half, float len, float level)
    {
        float wide = half + 0.6f, reach = wide + 1.5f;
        ForNear(lx, lz, lx + ux * (len + 3f), lz + uz * (len + 3f), reach, (k, d, qx, qz) =>
        {
            float x = k % N - R, z = k / N - R;
            float along = (x - lx) * ux + (z - lz) * uz;
            if (along < -0.3f) return;
            float side = Math.Abs(-(x - lx) * uz + (z - lz) * ux);
            if (Base(CellAt(x, z)) == WorldCell.Building) return;
            if (AcrossWall(lx + ux * 0.3f, lz + uz * 0.3f, x, z)) return;
            float w = (1f - Sm(len, len + 3f, along)) * (1f - Sm(wide, reach, side));
            if (w <= 0f) return;
            F[k] += w * (level - F[k]);
        });
    }

    // A bridge's deck across, from the metres between its side lines (0: drawn as one line)
    static float BridgeWidth(float w) => w > 0.5f ? Math.Max(1.2f, Math.Min(10f, w)) : 2.6f;
    // (Up to 40 m: on a multi-level map the road under a deck is a tunnel as wide as the deck, 2026-11-25; the map's
    // own tunnels are at most 12 m between their side lines, TvTown.PairSides)
    static float TunnelWidth(float w) => w > 0.5f ? Math.Max(2.4f, Math.Min(40f, w - 0.4f)) : 3.2f;

    // A bridge's deck along it, from the map alone, so every piece draws the same deck (a piece draws a whole
    // stretch of a bridge, out past its own edge where the ground is not its own)
    class BridgeProfile
    {
        public float[] along;
        public float total, h0, h1, top;    // top: the height over water it climbs to (NaN: none)
        public float At(float s)
        {
            float deck = h0 + (h1 - h0) * Math.Max(0f, Math.Min(1f, s / total)) + 0.1f;
            if (!float.IsNaN(top)) deck = Math.Max(deck, Math.Min(top, Math.Min(h0 + s / 6f, h1 + (total - s) / 6f) + 0.1f));
            return deck;
        }
    }
    Dictionary<float[], BridgeProfile> bridgeProfiles;

    // How high over the water a bridge's deck lies: a path's footbridge, a street's bridge (RunCauseways too)
    public static float BridgeClear(int flags) => (flags & TvBridges.Plank) != 0 ? 0.4f : (flags & TvBridges.Solid) != 0 ? 1.5f : (flags & TvBridges.Wood) != 0 ? 0.9f : 1.2f;

    BridgeProfile ProfileOf(float[] c, int flags)
    {
        if (bridgeProfiles == null) bridgeProfiles = new Dictionary<float[], BridgeProfile>();
        if (bridgeProfiles.TryGetValue(c, out BridgeProfile had)) return had;
        int n = c.Length / 2;
        var bp = new BridgeProfile { along = new float[n] };
        for (int i = 1; i < n; i++)
            bp.along[i] = bp.along[i - 1] + (float)Math.Sqrt((c[i * 2] - c[i * 2 - 2]) * (c[i * 2] - c[i * 2 - 2]) + (c[i * 2 + 1] - c[i * 2 - 1]) * (c[i * 2 + 1] - c[i * 2 - 1]));
        bp.total = Math.Max(0.1f, bp.along[n - 1]);
        bp.h0 = Plain(c[0], c[1]);
        bp.h1 = Plain(c[c.Length - 2], c[c.Length - 1]);
        // Over water the deck stands clear of it (2026-11-25, Anders: a bridge lay right on the water; a metre or a
        // metre and a half up looks right): it climbs from its ends at about 1 in 6 to that height
        float clear = BridgeClear(flags), top = float.NaN;
        for (int q = 0; q + 3 < c.Length; q += 2)
        {
            float sl = Math.Max(0.01f, bp.along[q / 2 + 1] - bp.along[q / 2]);
            for (float u = 0f; u <= sl; u += 1.5f)
            {
                float lv = LakeLevelAt(c[q] + (c[q + 2] - c[q]) * u / sl, c[q + 1] + (c[q + 3] - c[q + 1]) * u / sl, 1.5f);
                if (!float.IsNaN(lv) && (float.IsNaN(top) || lv > top)) top = lv;
            }
        }
        bp.top = float.IsNaN(top) ? top : top + clear;
        bridgeProfiles[c] = bp;
        return bp;
    }

    // The deck's height of the bridge over a point, or NaN
    float BridgeDeckAt(float x, float z)
    {
        if (townLines == null) return float.NaN;
        foreach (var l in townLines)
        {
            if (l.kind != 1 || !TvBridges.UnderDeck(l.xz, BridgeWidth(l.w), x, z, 0.3f) && !OnBridgeEnd(l.xz, BridgeWidth(l.w), x, z)) continue;
            BridgeProfile bp = ProfileOf(l.xz, l.flags);
            float[] c = l.xz;
            float best = float.MaxValue, sBest = 0f;
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float d = DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out float qx, out float qz);
                if (d < best) { best = d; sBest = bp.along[q / 2] + (float)Math.Sqrt((qx - c[q]) * (qx - c[q]) + (qz - c[q + 1]) * (qz - c[q + 1])); }
            }
            return bp.At(sBest);
        }
        return float.NaN;
    }

    // Within a bridge's width over its last metre and a half at either end (UnderDeck leaves those out)
    static bool OnBridgeEnd(float[] c, float width, float x, float z)
    {
        float r = width / 2f + 0.3f;
        for (int e = 0; e < 2; e++)
        {
            int a = e == 0 ? 0 : c.Length - 2, b = e == 0 ? 2 : c.Length - 4;
            float ux = c[b] - c[a], uz = c[b + 1] - c[a + 1], l = (float)Math.Sqrt(ux * ux + uz * uz);
            if (l < 0.01f) continue;
            ux /= l; uz /= l;
            float t = (x - c[a]) * ux + (z - c[a + 1]) * uz, o = Math.Abs(-(x - c[a]) * uz + (z - c[a + 1]) * ux);
            if (t >= -0.2f && t <= 1.6f && o <= r) return true;
        }
        return false;
    }

    // The street climbs to the roof of a tunnel under the bridge (MakeRoadRaise), over the straight line between the
    // bridge's ends: there the bridge lies on that bank (2026-12-12, Oslo: its deck lay in the earth and the street
    // was let down under it)
    bool RoadOverDeck(float x, float z)
    {
        if (tunnelPlans == null || tunnelPlans.Count == 0) return false;
        float bd = BridgeDeckAt(x, z);
        return !float.IsNaN(bd) && H(x, z) > bd + 0.25f;
    }

    // The height of a bridge's deck at a point on it
    // (over a tunnel: on its roof)
    float DeckAt(float x, float z)
    {
        float bd = BridgeDeckAt(x, z);
        TunnelPlan p = InTunnel(x, z, 0f);
        if (p == null) return float.IsNaN(bd) || RoadOverDeck(x, z) ? H(x, z) : bd;
        float t = p.Along((x - p.ax) * p.ux + (z - p.az) * p.uz, -(x - p.ax) * p.uz + (z - p.az) * p.ux);
        return Math.Max(H(x, z), p.RoofAt(t));
    }

    // ---- Houses ----

    // One group of joined house cells (Buildings): cut into houses, each built by the piece its middle is in
    void TownBlock(List<int> group, int cells, Func<int, float> cellX, Func<int, float> cellZ, double e0, double n0)
    {
        TownLines();
        EnsureTownMeshes();
        TvTown t = input.town;
        int Index(double e, double n)
        {
            if (double.IsNaN(e)) return -1;
            int i = (int)(Math.Floor((e - layer.minE) / layer.cell) - e0), j = (int)(Math.Floor((n - layer.minN) / layer.cell) - n0);
            return i < 0 || j < 0 || i >= cells || j >= cells ? -1 : j * cells + i;
        }
        int church = Index(t.churchE, t.churchN), hall = Index(t.hallE, t.hallN);
        var pts = new List<(float x, float z)>(group.Count);
        var arch = new List<(float x, float z)>();
        foreach (int k in group)
        {
            float x = cellX(k % cells), z = cellZ(k / cells);
            // A passage through the house: the cells along a tunnel line are left open, with the house over them
            if (TownLineDist(x, z, 2) < 1.8f) { arch.Add((x, z)); continue; }
            pts.Add((x, z));
            // The run-yourself world stops the runner by the race's own grid (TvPassable), exactly at the walls
            if (!input.chunkDetail && input.passable == null && Inside(x, z, 0f)) world.solids.Add(new TvSolid { x = x, z = z, r = layer.cell * (suburbPass ? 0.45f : 0.75f) });
        }
        int houseVerts = townMesh.positions.Count / 3;
        if (pts.Count == 0) { blockOutlines = null; Arches(arch, houseVerts); return; }
        bool isChurch = church >= 0 && group.Contains(church), isHall = !isChurch && hall >= 0 && group.Contains(hall);
        if (isChurch || isHall)
        {
            // On the map's own outline, with the tower on top (TvTownLandmarks); a map without outlines: a rectangle
            TvMapHouses drawn = MapHouses();
            int k = isChurch ? church : hall;
            landmark = drawn != null ? HouseAt(drawn, input.centerE + cellX(k % cells), input.centerN + cellZ(k / cells)) : -1;
            landmarkKind = isChurch ? TvCityShapes.Kind.Church : TvCityShapes.Kind.TownHall;
            if (landmark < 0 && arch.Count == 0) { PlaceHouse(pts, landmarkKind); return; }
        }
        // After a passage is cut out, the parts on each side are houses of their own
        // The houses get the map's own outline (TvTownHouses): cut first, then built together so they meet exactly.
        // Only the outlines of this block's own houses: the wall of the house across a narrow lane is nearer to some of
        // the cells' corners than the block's own wall, and the house grew over the lane to it (2026-12-16, Oslo)
        snapHouses = null;
        TvMapHouses mapHouses = MapHouses();
        if (mapHouses != null)
        {
            snapHouses = new HashSet<int>();
            foreach (var p in pts)
            {
                int l = HouseAt(mapHouses, input.centerE + p.x, input.centerN + p.z);
                if (l >= 0) snapHouses.Add(l);
            }
            if (snapHouses.Count == 0) snapHouses = null;
        }
        blockOutlines = null;
        blockHouses = new List<(List<(float x, float z)> pts, TvCityShapes.Kind kind)>();
        blockGroup = new List<int>();
        blockFloors = new List<int>();
        blockCuts = new List<HouseCut[]>();
        blockWalls = new List<List<List<(float x, float z)>>>();
        groups = new List<HouseGroup>();
        try
        {
            if (snapHouses != null) MapBuildings(pts, arch, mapHouses);
            else foreach (var part in Parts(pts)) SplitHouses(part, 0);
            BuildBlockHouses(blockHouses);
        }
        finally { blockHouses = null; blockGroup = null; blockFloors = null; blockCuts = null; blockWalls = null; groups = null; snapHouses = null; landmark = -1; }
        Arches(arch, houseVerts);
    }

    // The house over a passage through it (the cells along a tunnel line): one block along the tunnel from its roof up
    // to the eaves of the house beside it, in that house's colour (2026-12-17, Anders on the ML test map: "förläng
    // huset så det blir en riktig byggnad"; before, a staircase of 2 m boxes in a colour of its own, lower than the
    // house). Cells by no tunnel plan keep a box each.
    void Arches(List<(float x, float z)> arch, int houseVerts)
    {
        if (arch.Count == 0) return;
        var byPlan = new Dictionary<TunnelPlan, List<(float x, float z)>>();
        foreach (var a in arch)
        {
            TunnelPlan tp = InTunnel(a.x, a.z, 1.5f);
            if (tp == null)
            {
                if (input.chunkDetail || !Inside(a.x, a.z, 0f)) continue;
                float y0 = H(a.x, a.z), f0 = y0 + 3.0f;
                int look0 = (int)(TvRandom.Hash((int)Math.Floor(MapE(a.x) / 6f) * 31 + (int)Math.Floor(MapN(a.z) / 6f), 7) * 97f);
                TvColor wall0 = Old ? TvColor.Hex("#ece6d6") : TvCityShapes.Facades[look0 % TvCityShapes.Facades.Length];
                float t0 = Math.Max(f0 + 2.5f, y0 + (Old ? 5.9f : 6.8f));
                townBuiltMesh.Add(Box(layer.cell + 0.04f, t0 - f0, layer.cell + 0.04f, wall0), a.x, f0, a.z, 1f, 1f, 1f, 0f);
                townFarMesh.Add(Box(layer.cell + 0.04f, t0 - f0, layer.cell + 0.04f, wall0), a.x, f0, a.z, 1f, 1f, 1f, 0f);
                continue;
            }
            if (!byPlan.TryGetValue(tp, out var list)) byPlan[tp] = list = new List<(float x, float z)>();
            list.Add(a);
        }
        foreach (var kv in byPlan)
        {
            TunnelPlan tp = kv.Key;
            float s0 = float.MaxValue, s1 = float.MinValue, mx = 0f, mz = 0f;
            foreach (var a in kv.Value)
            {
                float t = (a.x - tp.ax) * tp.ux + (a.z - tp.az) * tp.uz;
                s0 = Math.Min(s0, t); s1 = Math.Max(s1, t);
            }
            s0 = Math.Max(0f, s0 - layer.cell * 0.5f);
            s1 = Math.Min(tp.len, s1 + layer.cell * 0.5f);
            if (s1 - s0 < 0.5f) continue;
            // From front to front as the map draws the house, not to the edges of its 2 m cells
            TvMapHouses mapHouses = MapHouses();
            if (mapHouses != null)
            {
                bool Under(float t) => mapHouses.Label(input.centerE + tp.ax + tp.ux * t, input.centerN + tp.az + tp.uz * t, 0.02f) >= 0;
                float middle = (s0 + s1) / 2f, f0 = middle, f1 = middle;
                while (f0 > s0 - 2f && f0 > 0.1f && Under(f0 - 0.1f)) f0 -= 0.1f;
                while (f1 < s1 + 2f && f1 < tp.len - 0.1f && Under(f1 + 0.1f)) f1 += 0.1f;
                if (f1 - f0 > 1.5f && f0 > s0 - 1.9f && f1 < s1 + 1.9f) { s0 = f0; s1 = f1; }
            }
            float sm = (s0 + s1) / 2f;
            mx = tp.ax + tp.ux * sm; mz = tp.az + tp.uz * sm;
            // Built by the piece the block's middle is in
            if (!Inside(mx, mz, 0f)) continue;
            float from = Math.Max(tp.RoofAt(s0), tp.RoofAt(s1));
            float y = Math.Max(H(tp.ax + tp.ux * s0, tp.az + tp.uz * s0), H(tp.ax + tp.ux * s1, tp.az + tp.uz * s1));
            // The house beside it: its walls' colour and the height of its eaves
            float reach = Math.Max(s1 - s0, tp.half * 2f) / 2f + 4f, eaves = float.NaN;
            var tally = new Dictionary<int, int>();
            var tops = new List<float>();
            var P = townMesh.positions; var N = townMesh.normals; var C = townMesh.colors;
            for (int v = houseVerts; v < P.Count / 3; v++)
            {
                float vx = P[v * 3], vy = P[v * 3 + 1], vz = P[v * 3 + 2];
                float along = (vx - mx) * tp.ux + (vz - mz) * tp.uz, across = -(vx - mx) * tp.uz + (vz - mz) * tp.ux;
                if (Math.Abs(along) > reach || Math.Abs(across) > tp.half + 8f) continue;
                if (N.Count >= (v + 1) * 3 && Math.Abs(N[v * 3 + 1]) < 0.3f && C.Count >= (v + 1) * 3)
                {
                    tops.Add(vy);
                    int key = (C[v * 3] << 16) | (C[v * 3 + 1] << 8) | C[v * 3 + 2];
                    tally[key] = (tally.TryGetValue(key, out int n) ? n : 0) + 1;
                }
            }
            // The eaves: high among the walls' corners, not the top of a chimney
            if (tops.Count > 0) { tops.Sort(); eaves = tops[(int)(tops.Count * 0.85f)]; }
            int lookKey = (int)Math.Floor(MapE(tp.ax)) * 31 + (int)Math.Floor(MapN(tp.az));
            int look = (int)(TvRandom.Hash(lookKey, 7) * 97f);
            TvColor wall = Old ? TvColor.Hex("#ece6d6") : TvCityShapes.Facades[look % TvCityShapes.Facades.Length];
            int best = 0;
            foreach (var kc in tally)
            {
                // a facade, not the dark plinth, a grey chimney or roof edge, or a window
                int r = kc.Key >> 16, g = (kc.Key >> 8) & 255, b = kc.Key & 255;
                if (r * 0.3f + g * 0.59f + b * 0.11f < 110f || Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) < 12) continue;
                if (kc.Value > best) { best = kc.Value; wall = new TvColor((byte)r, (byte)g, (byte)b); }
            }
            float to = Math.Max(from + 2.5f, y + (Old ? 5.9f : 6.8f));
            if (!float.IsNaN(eaves) && eaves > from + 2.5f) to = Math.Min(eaves, from + 20f);
            float yaw = (float)Math.Atan2(-tp.uz, tp.ux), width = tp.half * 2f + 0.8f;
            HouseOutline house = PassageHouse(tp, mx, mz, (s1 - s0) / 2f, from + Storey);
            if (house != null)
            {
                // (as the houses: in the detail build too, which takes their place near the runner)
                // A house that stands down by the passage's floor may end below what is over the passage: that part then
                // goes up to the eaves round it (2026-12-27, Anders on the ML test map at 3035,1647: a blank block one
                // could put one's head into, "roligt om du kan ha fönster och dörrar så blir det ett riktigt hus")
                float top = house.top > from + Storey ? house.top : Math.Max(to, from + 2.9f);
                PassageFronts(townMesh, tp, house, s0, s1, from, top);
                if (!input.chunkDetail) PassageFronts(townFarMesh, tp, house, s0, s1, from, top);
                continue;
            }
            if (input.chunkDetail) continue;
            {
                (float x, float z) Corner(float t, float left) => (tp.ax + tp.ux * t - tp.uz * left, tp.az + tp.uz * t + tp.ux * left);
                var c0 = Corner(s0, width / 2f); var c1 = Corner(s0, -width / 2f); var c2 = Corner(s1, -width / 2f); var c3 = Corner(s1, width / 2f);
                world.AddBlock(c0.x, c0.z, c1.x, c1.z, FrontHalf, from, from, to, to);
                world.AddBlock(c1.x, c1.z, c2.x, c2.z, FrontHalf, from, from, to, to);
                world.AddBlock(c2.x, c2.z, c3.x, c3.z, FrontHalf, from, from, to, to);
                world.AddBlock(c3.x, c3.z, c0.x, c0.z, FrontHalf, from, from, to, to);
            }
            // With the bridges: the houses near the runner are swapped for the detail build's, which has no arches
            townBuiltMesh.Add(Box(s1 - s0 + 0.04f, to - from, width, wall), mx, from, mz, 1f, 1f, 1f, yaw);
            townFarMesh.Add(Box(s1 - s0 + 0.04f, to - from, width, wall), mx, from, mz, 1f, 1f, 1f, yaw);
            // A flat roof on it, in the colour of the roofs round it
            townBuiltMesh.Add(Box(s1 - s0 + 0.3f, 0.25f, width + 0.3f, TvColor.Hex("#4a4c4f")), mx, to, mz, 1f, 1f, 1f, yaw);
        }
    }

    // The house a passage goes through: of the houses with a wall along it, the one with the most of it (the higher of two
    // alike). mx, mz: the middle of the passage under the house, reach: half its length there. Those that reach over the
    // height above come first: which houses a piece sees differs with where the race's pieces lie
    HouseOutline PassageHouse(TunnelPlan p, float mx, float mz, float reach, float above)
    {
        if (blockOutlines == null) return null;
        HouseOutline best = null;
        float most = 1f;
        foreach (HouseOutline o in blockOutlines)
        {
            if (o == null) continue;
            float along = 0f;
            foreach (var sg in o.rings[0])
            {
                float a = (sg.ax - mx) * p.ux + (sg.az - mz) * p.uz, b = (sg.bx - mx) * p.ux + (sg.bz - mz) * p.uz;
                float oa = Math.Abs(-(sg.ax - mx) * p.uz + (sg.az - mz) * p.ux), ob = Math.Abs(-(sg.bx - mx) * p.uz + (sg.bz - mz) * p.ux);
                if (oa > p.half + 1f || ob > p.half + 1f) continue;
                along += Math.Max(0f, Math.Min(reach, Math.Max(a, b)) - Math.Max(-reach, Math.Min(a, b)));
            }
            // (a flat roof goes on over the passage as it is; a sloping one ends at its own gable)
            if (along > 1f && o.top > above) along += 1000f;
            along += o.top * 0.05f + (o.flat ? 0.5f : 0f);
            if (along > most) { most = along; best = o; }
        }
        return best;
    }

    // Half the thickness of the walls over a passage to a runner: as far from their face as from a house's own (its walls
    // keep 0.15 m besides the runner's reach, RunWorld.TakeWalls), so the eyes never come through them
    const float FrontHalf = 0.18f;
    // The least height of the house over a passage: room for a door
    const float Storey = 2.7f;

    // The part of a house over a passage: its own wall, windows and cornice on over it at the same storeys, a ceiling under
    // and a flat roof on top (2026-12-23; a blank block before)
    void PassageFronts(TvMesh m, TunnelPlan p, HouseOutline o, float s0, float s1, float from, float top)
    {
        var look = WallLook(o);
        var win = WindowLook(o);
        int own = OwnNumber(o);
        float edge = p.half + 0.36f, first = o.baseY + o.plinth + GroundFloor(o), upper = UpperFloor(o);
        bool raised = top != o.top;
        (float x, float z) At(float t, float left) => (p.ax + p.ux * t - p.uz * left, p.az + p.uz * t + p.ux * left);
        // The storey the wall starts on: the first whose floor is over the passage's roof
        int storey = 1;
        while (storey < o.floors && first + upper * (storey - 1) < from - 0.05f) storey++;
        float sill = Math.Min(top, Math.Max(from, first + upper * (storey - 1)));
        for (int end = 0; end < 2; end++)
        {
            // (out of the wall is on the right of a to b)
            var a = At(end == 0 ? s0 : s1, end == 0 ? edge : -edge);
            var b = At(end == 0 ? s0 : s1, end == 0 ? -edge : edge);
            float len = edge * 2f, ux = (b.x - a.x) / len, uz = (b.z - a.z) / len;
            // Where the passage goes on under the street, the house stands on that street: its wall goes down to it, no
            // opening over the passage's roof (2026-12-26, Anders in Tranås at 1318,1943)
            float t = end == 0 ? s0 : s1, foot = from;
            if (t > 1f && t < p.len - 1f)
                for (int i = 0; i <= 4; i++)
                {
                    var q = At(t + (end == 0 ? -0.2f : 0.2f), (i / 2f - 1f) * p.half);
                    foot = Math.Min(foot, Math.Max(p.RoofAt(t), StreetTop(p, q.x, q.z) - 0.15f));
                }
            var w = new Wall { sg = new HouseSeg { ax = a.x, az = a.z, bx = b.x, bz = b.z }, ux = ux, uz = uz, nx = uz, nz = -ux, len = len };
            if (m == townFarMesh) world.AddBlock(a.x, a.z, b.x, b.z, FrontHalf, foot, foot, top, top);
            int count = Math.Max(1, (int)((len - 0.4f) / 2.4f)), low = storey, high = o.floors;
            float start = sill, each = upper;
            // Storeys of its own, from the street up, where the house's begin at another height than the street over the passage
            if (raised || t > 1f && t < p.len - 1f && sill - foot < 2.9f && top - foot > 2.6f)
            {
                int n = Math.Max(1, (int)Math.Round((top - foot) / 3f));
                each = (top - foot) / n;
                // (the street floor high enough for a door)
                start = foot + Math.Max(each, Storey);
                if (n > 1) each = (top - start) / (n - 1);
                if (n == 1 || each < 1.9f) { start = top; n = 1; }
                low = 1; high = Math.Max(2, n);
            }
            if (start > foot + 0.01f) PassageStreetFloor(m, o, p, w, foot, start, count, t, end, look, win, own);
            if (top - start > 1.5f)
                Panel(m, w, 0f, len, start, top, 0f, look.color, TvTownAtlas.Panel(look.tile, win.style, win.frame, own), TvTownAtlas.Measure(len / count, each), 0f, count, low, high);
            else if (top > start + 0.01f) PlainPanel(m, w, 0f, len, start, top, look.color, look.tile, own);
            if (m != townFarMesh && !raised) Cornice(m, o, w, 1);
            // The side over the lower house beside it
            var c = At(end == 0 ? s1 : s0, end == 0 ? -edge : edge);
            PassageSide(m, o, b.x, b.z, c.x, c.z, from, top, look, win, own);
        }
        var q0 = At(s0, edge); var q1 = At(s1, edge); var q2 = At(s1, -edge); var q3 = At(s0, -edge);
        PaintOn(TvTownAtlas.Plaster);
        Face(m, q0.x, from, q0.z, q1.x, from, q1.z, q2.x, from, q2.z, q3.x, from, q3.z, 0f, -1f, 0f, look.color.Shade(0.8f));
        PaintOff();
        if (!o.flat && s1 - s0 > 3f) { PassageRoof(m, p, o, s0, s1, edge, top); return; }
        PaintOn(TvTownAtlas.Concrete);
        Face(m, q0.x, top, q0.z, q1.x, top, q1.z, q2.x, top, q2.z, q3.x, top, q3.z, 0f, 1f, 0f, TvColor.Hex("#6a6c6e"));
        PaintOff();
    }

    // The long side of the house over a passage: blank where another house stands right against it, else a front with a
    // door and windows too (2026-12-27, Anders)
    void PassageSide(TvMesh m, HouseOutline o, float ax, float az, float bx, float bz, float from, float top, (int tile, TvColor color) look, (int style, int frame) win, int own)
    {
        float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz), ux = dx / len, uz = dz / len, nx = uz, nz = -ux;
        var w = new Wall { sg = new HouseSeg { ax = ax, az = az, bx = bx, bz = bz }, ux = ux, uz = uz, nx = nx, nz = nz, len = len };
        TvMapHouses mapHouses = MapHouses();
        int count = Math.Max(1, (int)((len - 0.4f) / 2.8f)), open = 0;
        float step = len / count, floor = from, foot = from;
        var free = new bool[count];
        var ground = new float[count];
        for (int k = 0; k < count; k++)
        {
            bool clear = mapHouses != null && step > 1.5f;
            float hi = float.MinValue, lo = float.MaxValue;
            for (int q = 0; q <= 2 && clear; q++)
            {
                float u = step * (k + 0.1f + 0.4f * q);
                // (a strip of the house under a metre and a half wide beside the passage is built as nothing of its own)
                foreach (float d in new[] { 1.4f, 2.2f })
                    if (mapHouses.Label(input.centerE + ax + ux * u + nx * d, input.centerN + az + uz * u + nz * d, 0f) >= 0) { clear = false; break; }
                float h = DeckAt(ax + ux * u + nx * 1.4f, az + uz * u + nz * 1.4f);
                hi = Math.Max(hi, h); lo = Math.Min(lo, h);
            }
            if (!clear) continue;
            free[k] = true;
            open++;
            ground[k] = hi;
            floor = Math.Max(floor, hi);
            foot = Math.Min(foot, Math.Max(lo - 0.15f, from - 3f));
        }
        if (m == townFarMesh) world.AddBlock(ax, az, bx, bz, FrontHalf, foot, foot, top, top);
        TvColor color = look.color.Shade(0.95f);
        if (open == 0 || top - floor < 2f) { PlainPanel(m, w, 0f, len, foot, top, color, look.tile, own); return; }
        int n = Math.Max(1, (int)Math.Round((top - floor) / 3f)), door = -1;
        float each = (top - floor) / n, first = floor + each;
        // (a door only where the street lies at the wall's foot)
        int pick = (int)(TvRandom.Hash((int)(ax + ox) + 3, (int)(az + oz)) * open);
        for (int k = 0; k < count; k++)
            if (free[k] && pick-- == 0 && ground[k] > from - 0.6f && first - ground[k] > 2.4f) door = k;
        for (int k = 0; k < count; k++)
        {
            float u0 = step * k, u1 = step * (k + 1);
            if (!free[k]) { PlainPanel(m, w, u0, u1, foot, top, color, look.tile, own); continue; }
            if (k == door)
            {
                PlainPanel(m, w, u0, u1, foot, first, color, look.tile, own);
                Door(m, o, w, (u0 + u1) / 2f, ground[k] + 0.04f, step, m == townFarMesh ? 0 : 1, true, look.tile, win.frame, own);
            }
            else
            {
                if (floor > foot + 0.01f) PlainPanel(m, w, u0, u1, foot, floor, color, look.tile, own);
                Panel(m, w, u0, u1, floor, first, 0f, color, TvTownAtlas.Panel(look.tile, win.style, win.frame, own), TvTownAtlas.Measure(step, each), k, k + 1, 0f, 1f);
            }
            if (n > 1) Panel(m, w, u0, u1, first, top, 0f, color, TvTownAtlas.Panel(look.tile, win.style, win.frame, own), TvTownAtlas.Measure(step, each), k, k + 1, 1f, n);
        }
    }

    // The street floor of the wall over a passage where the house stands on the street over it: a door, windows beside it
    // and the wall's painted foot, as on the house's own fronts. t, end: which of the passage's ends
    void PassageStreetFloor(TvMesh m, HouseOutline o, TunnelPlan p, in Wall w, float foot, float to, int count, float t, int end, (int tile, TvColor color) look, (int style, int frame) win, int own)
    {
        // The street outside at u along the wall
        float ax = w.sg.ax, az = w.sg.az, ux = w.ux, uz = w.uz, nx = w.nx, nz = w.nz;
        float Street(float u) => StreetTop(p, ax + ux * u + nx * 0.4f, az + uz * u + nz * 0.4f);
        float len = w.len, step = len / count, lowest = Math.Min(Street(0.3f), Math.Min(Street(len / 2f), Street(len - 0.3f)));
        // (over the mouth of the passage itself, or too low for a storey: plain wall)
        if (t <= 1f || t >= p.len - 1f || to - lowest < 2.5f) { PlainPanel(m, w, 0f, len, foot, to, look.color, look.tile, own); return; }
        int door = count > 1 ? (int)(TvRandom.Hash((int)(ax + ox), (int)(az + oz)) * count) : 0;
        float sill = Street(step * (door + 0.5f)) + 0.04f;
        if (to - sill < 2.35f || step < 1.5f) door = -1;
        for (int k = 0; k < count; k++)
        {
            float u0 = step * k, u1 = step * (k + 1), ground = Math.Max(foot, Math.Max(Street(u0 + 0.2f), Street(u1 - 0.2f)));
            if (k != door && to - ground > 2.1f)
            {
                PlainPanel(m, w, u0, u1, foot, ground, look.color, look.tile, own);
                Panel(m, w, u0, u1, ground, to, 0f, look.color, TvTownAtlas.Panel(look.tile, win.style, win.frame, own), TvTownAtlas.Measure(step, to - ground), k, k + 1, 0f, 1f);
                continue;
            }
            PlainPanel(m, w, u0, u1, foot, to, look.color, look.tile, own);
            if (k == door) Door(m, o, w, (u0 + u1) / 2f, sill, step, m == townFarMesh ? 0 : 1, true, look.tile, win.frame, own);
        }
        if (Old && look.tile == TvTownAtlas.Plaster && m != townFarMesh)
        {
            PaintOn(TvTownAtlas.Plaster);
            WallQuad(m, ax, az, w.sg.bx, w.sg.bz, nx, nz, foot, lowest + 0.72f, o.colour.foot, 0.012f);
            PaintOff();
        }
    }

    // A sloping roof over that part, tiled as its house's own, from both fronts up to a ridge across the passage
    // (2026-12-27, Anders on ML test: "taken ser lite bättre"; a flat grey lid before, among tiled roofs)
    void PassageRoof(TvMesh m, TunnelPlan p, HouseOutline o, float s0, float s1, float edge, float top)
    {
        const float Out = 0.35f;
        var roof = RoofLook(o);
        float middle = (s0 + s1) / 2f, half = (s1 - s0) / 2f, rise = Math.Min(3f, half * 0.45f), drop = rise / half * Out;
        float l = (float)Math.Sqrt(half * half + rise * rise), up = half / l, lean = rise / l;
        (float x, float z) At(float t, float left) => (p.ax + p.ux * t - p.uz * left, p.az + p.uz * t + p.ux * left);
        var ra = At(middle, edge); var rb = At(middle, -edge);
        float ridge = top + rise + 0.06f, eaves = top - drop + 0.06f;
        TvColor gable = WallLook(o).color.Shade(0.95f), under = TvColor.Hex("#8c8880");
        for (int end = 0; end < 2; end++)
        {
            float d = end == 0 ? -1f : 1f, s = end == 0 ? s0 : s1;
            var a = At(s + d * Out, edge); var b = At(s + d * Out, -edge);
            PaintOn(roof.tile);
            Face(m, a.x, eaves, a.z, b.x, eaves, b.z, rb.x, ridge, rb.z, ra.x, ridge, ra.z, p.ux * d * lean, up, p.uz * d * lean, roof.color);
            // (the eaves' edge, and its underside out over the wall)
            PaintOn(TvTownAtlas.Plaster);
            Face(m, a.x, eaves, a.z, b.x, eaves, b.z, b.x, eaves - 0.12f, b.z, a.x, eaves - 0.12f, a.z, p.ux * d, 0f, p.uz * d, under);
            var ia = At(s, edge); var ib = At(s, -edge);
            Face(m, a.x, eaves - 0.12f, a.z, b.x, eaves - 0.12f, b.z, ib.x, eaves - 0.12f, ib.z, ia.x, eaves - 0.12f, ia.z, 0f, -1f, 0f, under);
            PaintOff();
        }
        // The gables, where the house beside it is lower
        PaintOn(WallLook(o).tile);
        foreach (float side in new[] { 1f, -1f })
        {
            var a = At(s0, side * edge); var b = At(s1, side * edge); var c = side > 0f ? ra : rb;
            Tri(m, a.x, top, a.z, b.x, top, b.z, c.x, ridge - 0.02f, c.z, -p.uz * side, 0f, p.ux * side, gable);
        }
        PaintOff();
    }

    // The joined parts of a set of cells
    List<List<(float x, float z)>> Parts(List<(float x, float z)> pts)
    {
        var parts = new List<List<(float, float)>>();
        int n = pts.Count;
        if (n == 0) return parts;
        // Which cell is where (index + 1; 0: none, or already in a part)
        double cell = layer.cell;
        var ci = new int[n];
        var cj = new int[n];
        int i0 = int.MaxValue, j0 = int.MaxValue, i1 = int.MinValue, j1 = int.MinValue;
        for (int k = 0; k < n; k++)
        {
            ci[k] = (int)Math.Floor((pts[k].x + input.centerE - layer.minE) / cell);
            cj[k] = (int)Math.Floor((pts[k].z + input.centerN - layer.minN) / cell);
            i0 = Math.Min(i0, ci[k]); i1 = Math.Max(i1, ci[k]);
            j0 = Math.Min(j0, cj[k]); j1 = Math.Max(j1, cj[k]);
        }
        int w = i1 - i0 + 3;            // (with a border of nothing)
        var at = new int[w * (j1 - j0 + 3)];
        int Place(int k) => (cj[k] - j0 + 1) * w + ci[k] - i0 + 1;
        for (int k = 0; k < n; k++) at[Place(k)] = k + 1;
        var line = new List<int>();
        Span<int> round = stackalloc int[4];
        for (int last = n - 1; last >= 0; last--)
        {
            int start = Place(last);
            if (at[start] != last + 1) continue;
            at[start] = 0;
            line.Clear();
            line.Add(last);
            var part = new List<(float x, float z)> { pts[last] };
            for (int i = 0; i < line.Count; i++)
            {
                int here = Place(line[i]), found = 0;
                for (int d = 0; d < 4; d++)
                {
                    int q = here + (d == 0 ? 1 : d == 1 ? -1 : d == 2 ? w : -w);
                    if (at[q] == 0) continue;
                    // (the last of the list first)
                    int f = found++;
                    for (; f > 0 && round[f - 1] < at[q]; f--) round[f] = round[f - 1];
                    round[f] = at[q];
                    at[q] = 0;
                }
                for (int f = 0; f < found; f++)
                {
                    line.Add(round[f] - 1);
                    part.Add(pts[round[f] - 1]);
                }
            }
            parts.Add(part);
        }
        return parts;
    }

    struct Fit
    {
        public float cx, cz, angle, ux, uz, len, wid, fill;
    }

    // The rectangle round a set of cells: along the given angle, or along whichever fits them best of the grid and
    // their long axis
    Fit FitCells(List<(float x, float z)> pts, float? along = null)
    {
        float mx = 0f, mz = 0f;
        foreach (var p in pts) { mx += p.x; mz += p.z; }
        mx /= pts.Count; mz /= pts.Count;
        if (along.HasValue) return FitAt(pts, mx, mz, along.Value);
        float sxx = 0f, szz = 0f, sxz = 0f;
        foreach (var p in pts)
        {
            float dx = p.x - mx, dz = p.z - mz;
            sxx += dx * dx; szz += dz * dz; sxz += dx * dz;
        }
        Fit grid = FitAt(pts, mx, mz, 0f);
        if (sxx + szz < 1e-3f) return grid;
        // (a block as wide as it is long has no long axis: the angle came from the last digits, different in each piece)
        if (Math.Abs(sxz) + Math.Abs(sxx - szz) < 1e-3f * (sxx + szz)) return grid;
        Fit axis = FitAt(pts, mx, mz, (float)Math.Round(0.5 * Math.Atan2(2f * sxz, sxx - szz), 4));
        return axis.fill > grid.fill + 0.04f ? axis : grid;
    }

    Fit FitAt(List<(float x, float z)> pts, float mx, float mz, float angle)
    {
        float c = layer.cell;
        float ux = (float)Math.Cos(angle), uz = (float)Math.Sin(angle);
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        float half = c * 0.5f * (Math.Abs(ux) + Math.Abs(uz));
        foreach (var p in pts)
        {
            float dx = p.x - mx, dz = p.z - mz, u = dx * ux + dz * uz, v = -dx * uz + dz * ux;
            u0 = Math.Min(u0, u - half); u1 = Math.Max(u1, u + half);
            v0 = Math.Min(v0, v - half); v1 = Math.Max(v1, v + half);
        }
        // To the millimetre: every piece that sees a block fits it in its own coordinates, and the last digits differ.
        // A block 13.999998 m long in one piece and 14.000002 m in the next was cut in two by one of them only, and
        // each left the half whose middle was in the other's piece to the other: half the house was never built
        // (2027-01-01, Kjesberget 2189,6314; a square block turned a quarter in one piece only, 2701,5974).
        float len = (float)Math.Round(u1 - u0, 3), wid = (float)Math.Round(v1 - v0, 3);
        if (wid > len)
        {
            // Keep x along the long side
            angle += (float)(Math.PI / 2);
            float t = len; len = wid; wid = t;
            float a0 = u0, a1 = u1;
            u0 = v0; u1 = v1; v0 = -a1; v1 = -a0;
            ux = (float)Math.Cos(angle); uz = (float)Math.Sin(angle);
        }
        float fill = (float)Math.Round(pts.Count * c * c / Math.Max(1f, len * wid), 4);
        if (fill < 0.92f && fill > 0.6f)
        {
            // Cells round a slanted outline stick out a little
            float shrink = (float)Math.Sqrt(fill);
            float cu = (u0 + u1) / 2f, cv = (v0 + v1) / 2f;
            len = (float)Math.Round(Math.Max(len - c, len * shrink), 3); wid = (float)Math.Round(Math.Max(wid - c, wid * shrink), 3);
            u0 = cu - len / 2f; u1 = cu + len / 2f; v0 = cv - wid / 2f; v1 = cv + wid / 2f;
        }
        return new Fit
        {
            cx = mx + ux * (u0 + u1) / 2f - uz * (v0 + v1) / 2f,
            cz = mz + uz * (u0 + u1) / 2f + ux * (v0 + v1) / 2f,
            angle = angle, ux = ux, uz = uz, len = len, wid = wid, fill = fill
        };
    }

    // Cuts a block into houses, all square to the block: in two rows when it is deep, then along each row until each
    // part is a fair town house
    void SplitHouses(List<(float x, float z)> pts, int depth, float? along = null)
    {
        if (pts.Count == 0) return;
        Fit f = FitCells(pts, along);
        float area = f.len * f.wid;
        if (!Old && depth == 0)
        {
            // A big house is one house (2026-11-23, Anders: "om det är ett gigantiskt hus så blir det alltid bara radhus
            // överallt ... men det kan ju vara en jättestor skola, kyrka eller lägenhetshus"): a school, a block of flats
            // or a hall, in wings of their own height where its outline turns. Only the blocks along a shopping street
            // (paving all round) are still cut into narrow town houses.
            float cellsArea = pts.Count * layer.cell * layer.cell;
            if (cellsArea >= 420f && PavedRound(f) < 0.7f) { BigHouse(pts, f, cellsArea); return; }
            // A long low row in gardens: terraced houses, all alike, one or two floors
            if (f.wid <= 13f && f.len >= 18f && cellsArea >= 120f && f.fill >= 0.75f && GardenNear(f)) { RowHouses(pts, f); return; }
            // A long slab is a block of flats, a big plain house a hall
            if (f.fill >= 0.82f && f.wid >= 9.5f && f.wid <= 18f && f.len <= 75f && area >= 330f) { PlaceHouse(pts, TvCityShapes.Kind.Apartments, f); return; }
            if (f.fill >= 0.8f && f.wid > 18f && area >= 650f && f.len <= 90f) { PlaceHouse(pts, TvCityShapes.Kind.Hall, f); return; }
        }
        float maxLen = Old ? 15f : 21f, minLen = Old ? 5.5f : 7f, maxDepth = Old ? 13f : 17f;
        bool deep = f.wid > maxDepth * 1.3f, longer = f.len > maxLen || (f.fill < 0.78f && f.len >= 2f * minLen);
        if ((!deep && !longer) || pts.Count <= 3 || depth >= 9)
        {
            PlaceHouse(pts, TvCityShapes.Kind.TownHouse, f);
            return;
        }
        // Where to cut: across the long side a little off the middle, or along a deep block (from the place, so every
        // piece cuts alike)
        float h = TvRandom.Hash(KeyE(f.cx), KeyN(f.cz) + depth * 7919);
        float cut = deep ? 0f : (h - 0.5f) * 0.3f * f.len;
        var a = new List<(float x, float z)>();
        var b = new List<(float x, float z)>();
        foreach (var p in pts)
        {
            float dx = p.x - f.cx, dz = p.z - f.cz;
            float w = deep ? -dx * f.uz + dz * f.ux : dx * f.ux + dz * f.uz;
            (w < cut - 0.001f ? a : b).Add(p);   // (a cell right on the cut goes the same way in every piece)
        }
        if (a.Count == 0 || b.Count == 0)
        {
            PlaceHouse(pts, TvCityShapes.Kind.TownHouse, f);
            return;
        }
        double nx = deep ? -f.uz : f.ux, nz = deep ? f.ux : f.uz, at = f.cx * nx + f.cz * nz + cut - 0.001;
        Cut(nx, nz, at, false);
        foreach (var part in HouseParts(a)) SplitHouses(part, depth + 1, f.angle);
        Uncut();
        Cut(nx, nz, at, true);
        foreach (var part in HouseParts(b)) SplitHouses(part, depth + 1, f.angle);
        Uncut();
    }

    // ---- One big house in wings, a row of terraced houses ----

    // Houses that belong together: the wings of one big house, the homes of one row. They share a look (the same
    // walls and roof) and take their floors from it.
    class HouseGroup
    {
        public int look, floors;
        public TvCityShapes.Kind kind;
        public bool row;
    }
    List<HouseGroup> groups;
    List<int> blockGroup, blockFloors;
    int placingGroup = -1, placingFloors;

    // How much of the ground round a block is street or square (0..1)
    float PavedRound(Fit f)
    {
        int hits = 0, all = 0;
        for (int a = 0; a < 16; a++)
        {
            float ang = a * 0.3927f, cu = (float)Math.Cos(ang), cv = (float)Math.Sin(ang);
            // On the fitted rectangle's edge, 3 m out
            float su = Math.Abs(cu) > 1e-3f ? (f.len / 2f) / Math.Abs(cu) : float.MaxValue, sv = Math.Abs(cv) > 1e-3f ? (f.wid / 2f) / Math.Abs(cv) : float.MaxValue;
            float r = Math.Min(su, sv) + 3f, u = cu * r, v = cv * r;
            float x = f.cx + f.ux * u - f.uz * v, z = f.cz + f.uz * u + f.ux * v;
            int b = Base(CellAt(x, z));
            if (b == WorldCell.Building) continue;
            all++;
            if (b == WorldCell.Paved) hits++;
        }
        return all == 0 ? 1f : hits / (float)all;
    }

    // A school stands by its playground and bicycle sheds (Anders: "om det är lekplatser runt om ... cykelförråd ...
    // då kanske det är en skola"): canopies or odd man-made things (the X of the map: here a playground) within 40 m,
    // and room round it
    bool SchoolNear(Fit f)
    {
        float reach = Math.Max(f.len, f.wid) / 2f + 40f;
        int canopy = 0, open = 0, all = 0;
        for (float a = -reach; a <= reach; a += 4f)
            for (float b = -reach; b <= reach; b += 4f)
            {
                float x = f.cx + a, z = f.cz + b;
                int k = Base(CellAt(x, z));
                if (k == WorldCell.Building) continue;
                all++;
                if (k == WorldCell.Paved || k == WorldCell.Open || k == WorldCell.OpenTrees) open++;
                if (CanopyCell(x, z) || InsideCanopy(x, z)) canopy++;
            }
        int odd = 0;
        double e0 = input.centerE + f.cx - reach, e1 = input.centerE + f.cx + reach, n0 = input.centerN + f.cz - reach, n1 = input.centerN + f.cz + reach;
        foreach (WorldPoint p in layer.points)
            if ((p.kind == WorldPointKind.ManMade || p.kind == WorldPointKind.Feature) && p.e >= e0 && p.e <= e1 && p.n >= n0 && p.n <= n1) odd++;
        return (canopy >= 2 || odd >= 1) && open >= all * 0.45f;
    }

    void BigHouse(List<(float x, float z)> pts, Fit f, float area)
    {
        int hx = KeyE(f.cx), hz = KeyN(f.cz);
        float h1 = TvRandom.Hash(hx + 17, hz - 5), h2 = TvRandom.Hash(hx - 3, hz + 91);
        TvCityShapes.Kind kind;
        int floors;
        if (area >= 600f && SchoolNear(f)) { kind = TvCityShapes.Kind.School; floors = 2; }
        else if (f.fill >= 0.8f && f.wid > 20f && area >= 900f) { kind = TvCityShapes.Kind.Hall; floors = 1; }
        else { kind = TvCityShapes.Kind.Apartments; floors = 3 + (int)(h2 * 3f); }
        var g = new HouseGroup { look = (int)(h1 * 997f), floors = floors, kind = kind };
        groups.Add(g);
        int id = groups.Count - 1;
        var wings = new List<List<(float x, float z)>>();
        var wingCuts = new List<HouseCut[]>();
        SplitWings(pts, 0, wings, wingCuts);
        var before = cutting;
        // The biggest wing has the house's floors, the others one less now and then (a lower wing, an entrance hall)
        int biggest = 0;
        for (int w = 1; w < wings.Count; w++) if (wings[w].Count > wings[biggest].Count) biggest = w;
        for (int w = 0; w < wings.Count; w++)
        {
            Fit wf = FitCells(wings[w]);
            float wingArea = wings[w].Count * layer.cell * layer.cell;
            int fl = floors;
            if (w != biggest && kind != TvCityShapes.Kind.Hall)
            {
                float hw = TvRandom.Hash(KeyE(wf.cx) + 5, KeyN(wf.cz) - 9);
                if (wingArea < 160f || hw < 0.4f) fl = Math.Max(1, floors - 1);
                else if (hw > 0.85f && kind == TvCityShapes.Kind.Apartments) fl = floors + 1;
            }
            placingGroup = id;
            placingFloors = fl;
            if (before != null) cutting = new List<HouseCut>(wingCuts[w]);
            try { PlaceHouse(wings[w], kind, wf); }
            finally { placingGroup = -1; cutting = before; }
        }
    }

    // Cuts a big outline where it turns (an L, a T, a U) into wings that each fill their rectangle well
    void SplitWings(List<(float x, float z)> pts, int depth, List<List<(float x, float z)>> into, List<HouseCut[]> cuts)
    {
        Fit f = FitCells(pts);
        float c = layer.cell, area = pts.Count * c * c;
        if (f.fill >= 0.82f || depth >= 3 || area < 140f) { into.Add(pts); cuts.Add(cutting?.ToArray()); return; }
        float bestScore = f.fill + 0.06f;
        List<(float x, float z)> bestA = null, bestB = null;
        double nx = 0, nz = 0, at = 0;
        for (int axis = 0; axis < 2; axis++)
        {
            float half = (axis == 0 ? f.len : f.wid) / 2f;
            for (float cut = -half + 4f; cut <= half - 4f; cut += c)
            {
                var a = new List<(float x, float z)>();
                var b = new List<(float x, float z)>();
                foreach (var p in pts)
                {
                    float dx = p.x - f.cx, dz = p.z - f.cz;
                    float w = axis == 0 ? dx * f.ux + dz * f.uz : -dx * f.uz + dz * f.ux;
                    (w < cut - 0.001f ? a : b).Add(p);   // (a cell right on the cut goes the same way in every piece)
                }
                if (a.Count * c * c < 60f || b.Count * c * c < 60f) continue;
                float fa = FitCells(a).fill, fb = FitCells(b).fill;
                float score = (fa * a.Count + fb * b.Count) / pts.Count;
                if (score > bestScore) { bestScore = score; bestA = a; bestB = b; nx = axis == 0 ? f.ux : -f.uz; nz = axis == 0 ? f.uz : f.ux; at = f.cx * nx + f.cz * nz + cut - 0.001; }
            }
        }
        if (bestA == null) { into.Add(pts); cuts.Add(cutting?.ToArray()); return; }
        Cut(nx, nz, at, false);
        foreach (var part in HouseParts(bestA)) SplitWings(part, depth + 1, into, cuts);
        Uncut();
        Cut(nx, nz, at, true);
        foreach (var part in HouseParts(bestB)) SplitWings(part, depth + 1, into, cuts);
        Uncut();
    }

    // A row of terraced houses: homes of 6 to 7.5 m along the row, one look for the row, one or two floors
    void RowHouses(List<(float x, float z)> pts, Fit f)
    {
        int hx = KeyE(f.cx), hz = KeyN(f.cz);
        float h1 = TvRandom.Hash(hx + 41, hz + 7), h2 = TvRandom.Hash(hx - 19, hz - 63);
        var g = new HouseGroup { look = (int)(h1 * 997f), floors = h2 < 0.55f ? 1 : 2, kind = TvCityShapes.Kind.TownHouse, row = true };
        groups.Add(g);
        int id = groups.Count - 1;
        int homes = Math.Max(1, (int)Math.Round(f.len / (6f + h2 * 1.5f)));
        var parts = new List<(float x, float z)>[homes];
        for (int k = 0; k < homes; k++) parts[k] = new List<(float x, float z)>();
        foreach (var p in pts)
        {
            float u = (p.x - f.cx) * f.ux + (p.z - f.cz) * f.uz + f.len / 2f;
            int k = Math.Max(0, Math.Min(homes - 1, (int)(u / f.len * homes)));
            parts[k].Add(p);
        }
        for (int k = 0; k < homes; k++)
        {
            var part = parts[k];
            double at = f.cx * (double)f.ux + f.cz * (double)f.uz - f.len / 2.0, step = f.len / (double)homes;
            if (part.Count == 0)
            {
                if (cutting == null) continue;
                part.Add(pts[0]);          // (its walls are on the outline all the same)
            }
            int cuts = 0;
            if (k > 0) { Cut(f.ux, f.uz, at + step * k, true); cuts++; }
            if (k < homes - 1) { Cut(f.ux, f.uz, at + step * (k + 1), false); cuts++; }
            placingGroup = id;
            placingFloors = g.floors;
            try { PlaceHouse(part, TvCityShapes.Kind.TownHouse, FitCells(part, f.angle)); }
            finally { placingGroup = -1; Uncut(cuts); }
        }
    }

    void PlaceHouse(List<(float x, float z)> pts, TvCityShapes.Kind kind) => PlaceHouse(pts, kind, FitCells(pts));

    void PlaceHouse(List<(float x, float z)> pts, TvCityShapes.Kind kind, Fit f)
    {
        if (blockHouses != null)
        {
            blockHouses.Add((pts, kind));
            blockGroup.Add(placingGroup);
            blockFloors.Add(placingGroup >= 0 ? placingFloors : 0);
            blockCuts.Add(cutting?.ToArray());
            blockWalls.Add(null);
            return;
        }
        if (!Inside(f.cx, f.cz, 0f)) return;
        float len = Math.Max(f.len, 4f), wid = Math.Max(f.wid, 3.5f), area = len * wid;
        int hx = KeyE(f.cx), hz = KeyN(f.cz);
        float h1 = TvRandom.Hash(hx, hz), h2 = TvRandom.Hash(hx + 101, hz - 37), h3 = TvRandom.Hash(hx - 59, hz + 211);
        int look = (int)(h1 * 997f);
        int floors;
        if (kind == TvCityShapes.Kind.TownHouse)
        {
            // Small houses with a garden round them are villas
            bool garden = area < 170f && GardenNear(f);
            if (garden || (Old && area < 60f)) kind = TvCityShapes.Kind.Villa;
        }
        switch (kind)
        {
            case TvCityShapes.Kind.Apartments: floors = 3 + (int)(h2 * 3f); break;
            case TvCityShapes.Kind.TownHouse: floors = Old ? 1 + (int)(h2 * (area > 110f ? 3.99f : 2.5f)) : 2 + (int)(h2 * 3f); break;
            default: floors = 2; break;
        }
        float hl = len / 2f, hw = wid / 2f, lowest = float.MaxValue, highest = float.MinValue;
        foreach (float su in new[] { -1f, 0f, 1f })
            foreach (float sv in new[] { -1f, 0f, 1f })
            {
                float x = f.cx + f.ux * su * hl - f.uz * sv * hw, z = f.cz + f.uz * su * hl + f.ux * sv * hw, y = H(x, z);
                lowest = Math.Min(lowest, y); highest = Math.Max(highest, y);
            }
        float plinth = Math.Min(3f, highest - lowest) + 0.3f;
        // Which long side faces the street: the side with more paving in front of it
        float yaw = -f.angle;
        if (PavedFront(f, -1f) > PavedFront(f, 1f) + 0.1f || (Math.Abs(PavedFront(f, -1f) - PavedFront(f, 1f)) <= 0.1f && h3 < 0.5f)) yaw += (float)Math.PI;
        random.Reseed(hx, hz, 4100 + (int)kind);
        if (kind == TvCityShapes.Kind.Church || kind == TvCityShapes.Kind.TownHall)
        {
            bool isChurch = kind == TvCityShapes.Kind.Church;
            Landmark(townMesh, isChurch, f.cx, f.cz, len, wid, yaw, lowest - 0.25f, plinth, look, FullHouses ? 2 : 1);
            if (input.chunkDetail) return;
            RectWalls(f, hl, hw, lowest - 1.75f, lowest + plinth + 5f);
            Landmark(townFarMesh, isChurch, f.cx, f.cz, len, wid, yaw, lowest - 0.25f, plinth, look, 0);
            townPlaced.Add((f.cx, f.cz, 0f, -1));
            return;
        }
        // Three looks: in full right round the runner (the piece's detail), a little leaner within the near distance,
        // a box with a roof further away
        TvShapeBuilder.Lean = !FullHouses;
        try
        {
            TvShape shape = TvCityShapes.Building(random, kind, len, wid, floors, look, input.town.style, plinth);
            townMesh.Add(shape, f.cx, lowest - 0.25f, f.cz, 1f, 1f, 1f, yaw);
        }
        finally { TvShapeBuilder.Lean = false; }
        if (input.chunkDetail) return;
        RectWalls(f, hl, hw, lowest - 1.75f, lowest + plinth + 5f);
        random.Reseed(hx, hz, 4200);
        townFarMesh.Add(TvCityShapes.Lod(random, kind, len, wid, floors, look, input.town.style, plinth), f.cx, lowest - 0.25f, f.cz, 1f, 1f, 1f, yaw);
        townPlaced.Add((f.cx, f.cz, 0f, -1));
    }

    // The four walls of a house placed as a rectangle, for the run-yourself runner to stop at (as the outlined ones have)
    void RectWalls(Fit f, float hl, float hw, float foot, float top)
    {
        if (input.passable == null && !suburbPass) return;
        (float x, float z) At(float u, float v) => (f.cx + f.ux * u - f.uz * v, f.cz + f.uz * u + f.ux * v);
        var c = new[] { At(-hl, -hw), At(hl, -hw), At(hl, hw), At(-hl, hw) };
        for (int i = 0; i < 4; i++) world.AddWall(c[i].x, c[i].z, c[(i + 1) % 4].x, c[(i + 1) % 4].z, foot, top);
    }

    // How much of the ground before one long side (+1: the side of local +z) is street or square
    float PavedFront(Fit f, float side)
    {
        int hits = 0;
        for (int i = -2; i <= 2; i++)
        {
            float u = i * f.len * 0.2f, v = side * (f.wid / 2f + 3f);
            float x = f.cx + f.ux * u - f.uz * v, z = f.cz + f.uz * u + f.ux * v;
            if (Street(x, z)) hits++;
        }
        return hits / 5f;
    }

    bool GardenNear(Fit f)
    {
        int plots = 0, all = 0;
        for (float a = 0f; a < 6.28f; a += 0.785f)
        {
            float r = Math.Max(f.len, f.wid) / 2f + 3f, x = f.cx + (float)Math.Cos(a) * r, z = f.cz + (float)Math.Sin(a) * r;
            int b = Base(CellAt(x, z));
            all++;
            if (b == WorldCell.Plot || b == WorldCell.Open || b == WorldCell.OpenTrees || b == WorldCell.Forest) plots++;
        }
        return plots >= all / 2;
    }

    // ---- The built-up areas of a forest map (TvSuburbs, 2026-12-23) ----

    bool suburbPass;                    // building them now

    // Something built as in a town, in a piece of a forest map that a built-up area reaches into. The ground, the roads, the
    // water and the trees stay the forest map's; only what stands on them is the town's.
    void InSuburb(Action build)
    {
        if (!chunk || input.town != null || input.suburbs == null) return;
        if (!input.suburbs.Near(input.centerE, input.centerN, R + 2f) && !(MapHouses()?.OwnShapeNear(input.centerE, input.centerN, R + 2f) ?? false)) return;
        TownLines();                    // (the forest map's bridges, before there is a town to ask)
        input.town = input.suburbs.town;
        suburbPass = true;
        try { build(); }
        finally { input.town = null; suburbPass = false; }
    }

    // The houses in full detail: a sprint town's pieces build them once more close by; a built-up area has them at once
    bool FullHouses => input.chunkDetail || suburbPass && input.townRich && input.quality >= 2;

    // Paving, or in a forest map's built-up area also a road drawn as a line
    bool Street(float x, float z)
    {
        if (Base(CellAt(x, z)) == WorldCell.Paved) return !suburbPass || input.suburbs.Has(input.centerE + x, input.centerN + z);
        if (!suburbPass || asphaltLevel == null) return false;
        int i = (int)Math.Round(x) + R, j = (int)Math.Round(z) + R;
        return i >= 0 && j >= 0 && i < N && j < N && asphaltLevel[j * N + i] >= 0f && input.suburbs.Has(input.centerE + x, input.centerN + z);
    }

    void EnsureTownMeshes()
    {
        if (townMesh != null) return;
        // The full houses of a piece's detail have a name of their own: RunWorld hides the leaner ones under them
        townMesh = new TvMesh { name = input.chunkDetail ? "Town houses full" : "Town houses", group = TvMesh.Near, ranks = new List<float>() };   // (ranks: the second number of TvTownAtlas)
        townFarMesh = new TvMesh { name = "Town houses far", group = TvMesh.Far, ranks = new List<float>() };
        townThingMesh = new TvMesh { name = "Town things", group = TvMesh.Near };
        if (townBuiltMesh == null || input.town != null) townBuiltMesh = new TvMesh { name = "Town bridges" };      // (a forest's bridges are made already)
        // The garden edges (TvWorldBuilderYards): drawn near and far, they show where the gardens are
        yardMesh = new TvMesh { name = "Town gardens" };
        // (and what of them is drawn finer close by and plainer further off, 2026-12-23: every picket of a fence, some
        // 130 triangles a stretch, was drawn to the end of the view)
        yardTo = yardNear = yardFar = yardMesh;
        if (chunk)
        {
            yardNear = new TvMesh { name = "Town gardens near", group = TvMesh.Near };
            yardFar = new TvMesh { name = "Town gardens far", group = TvMesh.Far, castShadows = false };
        }
    }

    // ---- The town's small things, made once and shared by every piece ----

    static readonly ConcurrentDictionary<int, TvShape> townShapes = new ConcurrentDictionary<int, TvShape>();

    enum Thing { Lamp, Bench, Bin, Tree, Car, Bike, Cafe, Planter, Pots, Bollard, OldLamp, TreePit }

    // A street thing: a copy (RunThings) when the run-yourself world asked for them, else into the "Town things" mesh
    void TownThing(TvShape shape, float x, float y, float z, float sx, float sy, float sz, float yaw)
    {
        List<float> rec = world.thingRecords;
        if (rec == null)
        {
            // (no copies: every one is in the mesh at any distance, so the plainer shape of it; 2026-12-30)
            TvShape plain = shape.triangles.Length < 900 ? shape : meshShapes.GetOrAdd(shape, k => TvPlainer.Make(k, PlainError) ?? k);
            townThingMesh.Add(plain, x, y, z, sx, sy, sz, yaw);
            return;
        }
        rec.Add(CopyIndex(shape)); rec.Add(x); rec.Add(y); rec.Add(z); rec.Add(sx); rec.Add(sy); rec.Add(sz); rec.Add(yaw);
    }

    static readonly ConcurrentDictionary<TvShape, TvShape> meshShapes = new ConcurrentDictionary<TvShape, TvShape>();

    // The ready-made shapes drawn as copies, each with its number (the same shape object always has the same one)
    static readonly List<TvShape> copyShapes = new List<TvShape>();
    static readonly Dictionary<TvShape, int> copyIndex = new Dictionary<TvShape, int>();

    // The plainer copies of each: [0] from RunThings.PlainFrom on, [1] from FarFrom on; null: no plainer one, the level
    // before goes on (2026-12-23: a sitting person of 3100 triangles was drawn whole a hundred metres away). Made one at a
    // time in the background after a shape is first laid out, so no piece waits for them.
    static readonly ConcurrentDictionary<TvShape, TvShape[]> copyPlain = new ConcurrentDictionary<TvShape, TvShape[]>();
    static readonly TvShape[] notYet = new TvShape[2];
    static System.Threading.Tasks.Task plainWork = System.Threading.Tasks.Task.CompletedTask;
    const float PlainError = 0.015f, FarError = 0.04f;      // metres the outline may move: less than a dot at those distances

    // False while they are being made
    public static bool CopyPlain(int index, out TvShape plain, out TvShape far)
    {
        plain = far = null;
        TvShape shape = CopyShape(index);
        if (shape == null || !copyPlain.TryGetValue(shape, out TvShape[] made) || made == notYet) return false;
        plain = made[0];
        far = made[1];
        return true;
    }

    static void MakePlain(TvShape shape)
    {
        if (!copyPlain.TryAdd(shape, notYet)) return;
        lock (notYet)
            plainWork = plainWork.ContinueWith(_ =>
            {
                TvShape plain = null, far = null;
                try
                {
                    plain = TvPlainer.Make(shape, PlainError);
                    far = TvPlainer.Make(plain ?? shape, FarError);
                    // A shape with a simpler one of its own (TvTownThings: a car, a bench with fewer parts): that, when it is lighter
                    if (shape.far != null && shape.far.triangles.Length < (far ?? plain ?? shape).triangles.Length) far = shape.far;
                }
                catch (Exception) { }
                copyPlain[shape] = new[] { plain, far };
            }, System.Threading.Tasks.TaskScheduler.Default);
    }

    // A tree along a street: further away the forest's own plainer ones
    TvShape StreetTree(TvShape[] near, TvShape[] far, int pick)
    {
        int i = pick % near.Length;
        TvShape shape = near[i];
        if (world.thingRecords != null && !copyPlain.ContainsKey(shape))
        {
            TvShape mid = null;
            if (input.quality > 1)
            {
                TvShape[] full = TreeShapes(input.quality, true), plainer = TreeShapes(1, true);
                int at = Array.IndexOf(full, shape);
                if (at >= 0 && plainer.Length == full.Length) mid = plainer[at];
            }
            copyPlain.TryAdd(shape, new[] { mid, far != null && far.Length > 0 ? far[i % far.Length] : null });
        }
        return shape;
    }

    // A single bush of the map: further away plainer ones of the same kind
    TvShape TownBush(int kind)
    {
        TvShape shape = bushShapes[kind];
        if (!copyPlain.ContainsKey(shape))
            copyPlain.TryAdd(shape, new[] { input.quality > 1 ? bushesPlain?[kind] : null, bushesFar?[kind] });
        return shape;
    }

    public static int CopyIndex(TvShape shape)
    {
        MakePlain(shape);
        lock (copyShapes)
        {
            if (!copyIndex.TryGetValue(shape, out int i))
            {
                i = copyShapes.Count;
                copyShapes.Add(shape);
                copyIndex[shape] = i;
            }
            return i;
        }
    }

    public static TvShape CopyShape(int index)
    {
        lock (copyShapes) return index >= 0 && index < copyShapes.Count ? copyShapes[index] : null;
    }

    static TvShape Shape(Thing thing, int look, TvCityShapes.Style style)
    {
        int key = ((int)thing * 64 + look) * 2 + (int)style;
        return townShapes.GetOrAdd(key, _ =>
        {
            var r = new TvRandom(key * 7 + 3);
            switch (thing)
            {
                case Thing.Lamp: return TvCityShapes.StreetLamp(r, style == TvCityShapes.Style.OldStone || look > 5 ? -1 : look);
                case Thing.Bench: return TvCityShapes.Bench(r, look);
                case Thing.Bin: return TvCityShapes.Bin(r, look);
                case Thing.Tree: return style == TvCityShapes.Style.OldStone ? TvCityShapes.OrangeTree(r, look) : TvCityShapes.StreetTree(r, look);
                case Thing.Car: return TvCityShapes.Car(r, look);
                case Thing.Bike: return TvCityShapes.Bicycle(r, look);
                case Thing.Cafe: return TvCityShapes.CafeSet(r, look);
                case Thing.Planter: return TvCityShapes.Planter(r, look > 5 ? -1 : look);
                case Thing.Pots: return TvCityShapes.PotCluster(r, look);
                case Thing.TreePit: return TvCityShapes.TreePit(r, look);
                case Thing.Bollard: return TvCityShapes.Bollard(r);
                default: return TvCityShapes.StreetLamp(r, -1);
            }
        });
    }

    // The 2D race shuts this spot (a wall, a fence, the course's tape or out-of-bounds): only known when the world is
    // built for running (RunYourself), else false
    bool ShutAt(float x, float z) => input.passable != null && input.passable.sprint && input.passable.Closed(input.centerE + x, input.centerN + z);

    // A car's place (4.6 x 1.9 m along the street's edge, which is towards (ex, ez)) and a metre round it on the
    // street's side are all open paving
    bool RoomForCar(float x, float z, float ex, float ez)
    {
        for (float a = -3.3f; a <= 3.31f; a += 1.1f)
            for (float c = -2.1f; c <= 0.51f; c += 0.65f)
            {
                float px = x - ez * a + ex * c, pz = z + ex * a + ez * c;
                if (!Street(px, pz) || ShutAt(px, pz)) return false;
            }
        return true;
    }

    // ---- Streets: what stands on them, and the bridges, tunnels, stairs and canopies ----

    void TownStreets()
    {
        TownLines();
        EnsureTownMeshes();
        if (!suburbPass) TownStructures();
        if (!suburbPass) RoofWalls();
        TownYards();
        if (!suburbPass) ViaductRailings();
        var style = input.town.style;
        const float Step = 2f;
        // Spots on a lattice of whole map metres, so a spot is the same in every piece that sees it
        int i0 = (int)Math.Floor((-R + ox) / Step), i1 = (int)Math.Ceiling((R + ox) / Step);
        int j0 = (int)Math.Floor((-R + oz) / Step), j1 = (int)Math.Ceiling((R + oz) / Step);
        var d = new float[8];
        var hitHouse = new bool[8];
        int peopleHere = 0;
        for (int j = j0; j <= j1; j++)
        {
            for (int i = i0; i <= i1; i++)
            {
                float x = i * Step + 1f - ox, z = j * Step + 1f - oz;
                if (!Inside(x, z, 0f)) continue;
                if (!Street(x, z)) continue;
                // Nothing on the paving under an out-of-bounds area (TvTown.RevealUnderOutOfBounds): a road nobody may run on
                if (input.town != null && input.town.gardens != null && input.town.gardens.Inside(input.centerE + x, input.centerN + z, WorldAreaKind.OutOfBounds)) continue;
                // Clear of the course's flags and the bridges, tunnels and stairs
                if (NearFlag(x, z, 4f)) continue;
                if (TownLineDist(x, z, 1) < 3f || TownLineDist(x, z, 2) < 3f || TownLineDist(x, z, 3) < 2.5f || TownLineDist(x, z, 4) < 2f) continue;
                if (InsideCanopy(x, z) || CanopyCell(x, z)) continue;
                if (OnSunkWay(x, z, 1.5f)) continue;
                if (NearWallLine(x, z, 0.9f) || OnPlate(x, z)) continue;
                // Nor in a garden's fence, wall or hedge, which follows the drawn outline and not the cells
                if (ByGardenEdge(x, z, 0.6f)) continue;
                // How far the paving reaches in 8 directions
                float min = 99f;
                int minDir = 0;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * 0.785398f, dx = (float)Math.Cos(a), dz = (float)Math.Sin(a);
                    d[k] = 14f;
                    hitHouse[k] = false;
                    for (float s = 0.7f; s < 14f; s += 0.7f)
                    {
                        int b = Base(CellAt(x + dx * s, z + dz * s));
                        if (!Street(x + dx * s, z + dz * s) || ShutAt(x + dx * s, z + dz * s))
                        {
                            d[k] = s;
                            hitHouse[k] = b == WorldCell.Building;
                            break;
                        }
                    }
                    if (d[k] < min) { min = d[k]; minDir = k; }
                }
                float across = Math.Min(Math.Min(d[0] + d[4], d[2] + d[6]), Math.Min((d[1] + d[5]), (d[3] + d[7])));
                int acrossDir = d[0] + d[4] <= d[2] + d[6] ? 0 : 2;
                float ea = minDir * 0.785398f, ex = (float)Math.Cos(ea), ez = (float)Math.Sin(ea);   // towards the nearest edge
                bool wall = hitHouse[minDir];
                float h = TvRandom.Hash(i * 3 + 17, j * 5 - 11), h2 = TvRandom.Hash(i * 7 - 5, j * 3 + 29), h3 = TvRandom.Hash(i + 911, j - 433);
                int look = (int)(h3 * 61f);
                // Facing away from the edge (a bench looks out over the street): local -z towards (-ex, -ez)
                float faceOut = (float)Math.Atan2(ex, ez);
                // Along the edge: local +x along (-ez, ex)
                float alongEdge = (float)Math.Atan2(-ex, -ez);
                float y = H(x, z);

                // People first, so there are a few on every street
                if (peopleHere < 14 && min > 0.6f && min < 3f && h < 0.05f && Free(x, z, 1.2f))
                {
                    // Watchers, alone or a few together
                    int count = 1 + (int)(h2 * 2.6f);
                    for (int q = 0; q < count && peopleHere < 14; q++)
                    {
                        float px = x - ez * (q - (count - 1) / 2f) * 0.75f, pz = z + ex * (q - (count - 1) / 2f) * 0.75f;
                        if (!StandClear(x, z, px, pz, y)) continue;
                        int kind = (look + q) % 5 == 2 ? 2 : 0;
                        world.people.Add(px); world.people.Add(pz); world.people.Add(faceOut); world.people.Add(kind); world.people.Add((look * 7 + q * 13) % 24); world.people.Add(0f);
                        peopleHere++;
                    }
                    Mark(x, z, 1.2f, 9);
                    continue;
                }
                if (peopleHere < 14 && across >= 3f && min >= 1f && h > 0.97f && Free(x, z, 1f) && StandClear(x, z, x, z, y))
                {
                    // A walker going along the street, back and forth
                    float wa = (acrossDir == 0 ? 2 : 0) * 0.785398f, wx = (float)Math.Cos(wa), wz = (float)Math.Sin(wa);
                    float reach = Math.Min(Walk(x, z, wx, wz), Walk(x, z, -wx, -wz));
                    if (reach >= 3f)
                    {
                        float len = Math.Min(2f * reach - 1f, 22f);
                        world.people.Add(x); world.people.Add(z); world.people.Add((float)Math.Atan2(-wx, -wz)); world.people.Add(1f);
                        world.people.Add(look % 24); world.people.Add(len);
                        peopleHere++;
                        continue;
                    }
                }

                // Nothing that stands in the way in a lane narrower than 5 m (2026-11-20, Anders got stuck in a passage)
                bool roomy = across >= 5f;
                // At the street's edge: lamps, benches, bins, parked cars
                if (min >= 0.6f && min < 1.6f && roomy)
                {
                    if (h < 0.4f && FarFrom(x, z, 12f, 0) && Free(x, z, 1f) && LevelAt(x, z, y, 0.4f))
                    {
                        TownThing(Shape(Thing.Lamp, input.snow ? 9 : look % 10, style), x, y, z, 1f, 1f, 1f, alongEdge);
                        // Its glass hangs at the end of the arm, 0.85 m out and about 4.2 m up (TvCityShapes.StreetLamp),
                        // turned as TvMesh.Add turns it
                        world.lamps.Add(x + (float)Math.Cos(alongEdge) * 0.85f); world.lamps.Add(y + 4.2f); world.lamps.Add(z - (float)Math.Sin(alongEdge) * 0.85f);
                        world.solids.Add(new TvSolid { x = x, z = z, r = 0.18f });
                        Mark(x, z, 0.5f, 0);
                        continue;
                    }
                    if (!wall && h > 0.55f && h < 0.75f && FarFrom(x, z, 14f, 1) && Free(x, z, 1.4f) && LevelAt(x, z, y, 1.1f))
                    {
                        TownThing(Shape(Thing.Bench, look % 6, style), x, y, z, 1f, 1f, 1f, faceOut);
                        world.solids.Add(new TvSolid { x = x, z = z, r = 0.55f });
                        // (Not in winter, 2026-12-18: nobody sits long on a snowy bench, and the snow lay on them)
                        if (h2 < 0.45f && !input.snow)
                        {
                            // Someone sitting on it (2026-12-26, Anders: they looked like dolls. Drawn as the other
                            // people now, with a face, and moving a little: RunPeople, kind 3, the last number is the
                            // height of the ground)
                            float off = h2 < 0.2f ? -0.4f : 0.4f;
                            world.people.Add(x - ez * off); world.people.Add(z + ex * off); world.people.Add(faceOut); world.people.Add(3f);
                            world.people.Add(look % 24); world.people.Add(y);
                        }
                        Mark(x, z, 1.2f, 1);
                        continue;
                    }
                    if (h > 0.75f && h < 0.82f && FarFrom(x, z, 15f, 2) && Free(x, z, 0.8f) && LevelAt(x, z, y, 0.4f))
                    {
                        TownThing(Shape(Thing.Bin, look % 3, style), x, y, z, 1f, 1f, 1f, faceOut);
                        world.solids.Add(new TvSolid { x = x, z = z, r = 0.25f });
                        Mark(x, z, 0.5f, 2);
                        continue;
                    }
                    // A parked car only where the street is wide and open: at least 6 m free beside it, and nothing
                    // the runner can't pass (a wall, a fence, tape) under it (2026-11-22, Anders: a car blocked a
                    // narrow paved way between walls and tape, so nobody got past)
                    if (!Old && !wall && across >= 10f && d[(minDir + 4) % 8] >= 6f && h > 0.82f && h < 0.95f && FarFrom(x, z, 7f, 3) && Free(x, z, 3f) && LevelAt(x, z, y, 2.4f)
                        && RoomForCar(x, z, ex, ez))
                    {
                        TownThing(Shape(Thing.Car, look % 24, style), x, y, z, 1f, 1f, 1f, alongEdge + (h2 < 0.5f ? 0f : (float)Math.PI));
                        foreach (float s in new[] { -1.4f, 0f, 1.4f })
                            world.solids.Add(new TvSolid { x = x - ez * s, z = z + ex * s, r = 0.95f });
                        Mark(x, z, 2.6f, 3);
                        continue;
                    }
                }
                // By a house wall: bicycles, café tables, flowers
                if (wall && min < 2.6f && roomy)
                {
                    if (min < 1.3f && h > 0.4f && h < 0.5f && FarFrom(x, z, 4f, 4) && Free(x, z, 1f))
                    {
                        TownThing(Shape(Thing.Bike, look % 8, style), x, y, z, 1f, 1f, 1f, alongEdge);
                        Mark(x, z, 1f, 4);
                        continue;
                    }
                    if (min >= 1.3f && across >= 7f && h > 0.5f && h < 0.6f && FarFrom(x, z, 5f, 5) && Free(x, z, 1.6f))
                    {
                        // (in the snow the tables are in, an evergreen in a tub in their place)
                        TownThing(input.snow ? Shape(Thing.Planter, 9, style) : Shape(Thing.Cafe, look % 8, style), x, y, z, 1f, 1f, 1f, faceOut);
                        world.solids.Add(new TvSolid { x = x, z = z, r = input.snow ? 0.45f : 0.9f });
                        Mark(x, z, 1.6f, 5);
                        continue;
                    }
                    if (min < 1.3f && h > 0.6f && h < 0.7f && FarFrom(x, z, 5f, 6) && Free(x, z, 0.8f))
                    {
                        TownThing(Old && !input.snow ? Shape(Thing.Pots, look % 6, style) : Shape(Thing.Planter, input.snow ? 9 : look % 6, style), x, y, z, 1f, 1f, 1f, faceOut);
                        world.solids.Add(new TvSolid { x = x, z = z, r = 0.4f });
                        Mark(x, z, 0.6f, 6);
                        continue;
                    }
                }
                // Now and then something else at the street's edge (2026-12-30): a menu board outside a shop, a post box, a
                // cabinet, a scooter somebody has left, a clock or a pillar with posters where there is room
                if (min >= 0.6f && min < 1.6f && roomy && StreetDetail(x, z, y, h, h2, look, wall, across, faceOut, alongEdge)) continue;
                // Pigeons out on a square
                if (min >= 3f && across >= 10f && h > 0.42f && h < 0.445f && !input.snow && FarFrom(x, z, 40f, 15) && Free(x, z, 1.4f) && LevelAt(x, z, y, 1f))
                {
                    TownThing(DetailShape(TvCityShapes.Detail.Pigeons, look % 3), x, y, z, 1f, 1f, 1f, h2 * 6.28f);
                    Mark(x, z, 1f, 15);
                    continue;
                }
                // Trees on wide streets and squares
                if (min >= 3f && across >= 12f && h > 0.3f && h < 0.42f && FarFrom(x, z, 9f, 7) && Free(x, z, 2.5f) && !TownKeepOut(x, z, 3.2f))
                {
                    // A real tree with bark and leaves (2026-11-25): a lime-like broad-leaved tree, now and then a birch;
                    // the old town keeps its orange trees in pots
                    if (Old || beechNear == null) TownThing(Shape(Thing.Tree, look % 4 + (Old && input.snow ? 8 : 0), style), x, y, z, 1f, 1f, 1f, h2 * 6.28f);
                    else if (look % 4 == 2) TownThing(StreetTree(birchNear, birchFar, (int)(h2 * 97f)), x, y, z, 0.62f, 0.62f, 0.62f, h2 * 6.28f);
                    else TownThing(StreetTree(beechNear, beechFar, (int)(h2 * 97f)), x, y, z, 0.5f, 0.52f, 0.5f, h2 * 6.28f);
                    if (!Old && beechNear != null && !input.snow)
                    {
                        // Its bed in the paving, set along the street's edge; level, so not where the street is steep
                        float low = float.MaxValue, high = float.MinValue, ca = (float)Math.Cos(alongEdge), sa = (float)Math.Sin(alongEdge);
                        bool paved = true;
                        for (int c = 0; c < 4; c++)
                        {
                            float a = c % 2 == 0 ? -1f : 1f, b = c < 2 ? -1f : 1f, px = x + a * ca + b * sa, pz = z - a * sa + b * ca, py = H(px, pz);
                            low = Math.Min(low, py);
                            high = Math.Max(high, py);
                            paved &= Street(px, pz);
                        }
                        if (paved && high - low < 0.12f) TownThing(Shape(Thing.TreePit, look % 12, style), x, high, z, 1f, 1f, 1f, alongEdge);
                    }
                    world.solids.Add(new TvSolid { x = x, z = z, r = 0.3f });
                    Mark(x, z, 1.5f, 7);
                    continue;
                }
                // The old town: washing on a line between the houses over a narrow lane
                if (Old && !input.snow && across >= 2.5f && across <= 7.5f && h > 0.85f && FarFrom(x, z, 7f, 8))
                {
                    int k0 = acrossDir, k1 = acrossDir + 4;
                    if (hitHouse[k0] && hitHouse[k1])
                    {
                        float a = k0 * 0.785398f, dx = (float)Math.Cos(a), dz = (float)Math.Sin(a);
                        float ax = x + dx * d[k0], az = z + dz * d[k0], bx = x - dx * d[k1], bz = z - dz * d[k1];
                        float mx = (ax + bx) / 2f, mz = (az + bz) / 2f, l = d[k0] + d[k1] + 0.4f;
                        random.Reseed(i, j, 4300);
                        townThingMesh.Add(TvCityShapes.WashingLine(random, l, look), mx, y + 4.2f + h2 * 1.4f, mz, 1f, 1f, 1f, (float)Math.Atan2(-dz, dx));
                        Mark(x, z, 0f, 8);
                    }
                }
            }
        }
        Crossings();
        GardenThings();
    }

    // The outline of a garden runs within gap of (x, z), or the spot is inside one
    bool ByGardenEdge(float x, float z, float gap)
    {
        TvGardens gardens = input.town?.gardens;
        if (gardens == null) return false;
        double e = input.centerE + x, n = input.centerN + z;
        if (gardens.Inside(e, n, WorldAreaKind.Garden)) return true;
        for (int k = 0; k < 8; k++)
            if (gardens.Inside(e + Math.Cos(k * 0.785398) * gap, n + Math.Sin(k * 0.785398) * gap, WorldAreaKind.Garden)) return true;
        return false;
    }

    bool StreetDetail(float x, float z, float y, float h, float h2, int look, bool wall, float across, float faceOut, float alongEdge)
    {
        TvCityShapes.Detail what;
        int kind, shape = 0;
        float apart, r, yaw = faceOut;
        bool nordic = !Old;
        if (wall && h > 0.70f && h < 0.80f && !input.snow) { what = TvCityShapes.Detail.MenuBoard; kind = 10; shape = look % 6; apart = 16f; r = 0.35f; yaw = alongEdge + (h2 - 0.5f) * 0.6f + 1.5708f; }
        else if (nordic && h > 0.80f && h < 0.86f) { what = TvCityShapes.Detail.Cabinet; kind = 11; shape = look % 9; apart = 45f; r = 0.5f; }
        else if (nordic && h > 0.86f && h < 0.90f && !input.snow) { what = TvCityShapes.Detail.Scooter; kind = 12; shape = look % 3; apart = 25f; r = 0f; yaw = alongEdge + (h2 - 0.5f) * 0.7f; }
        else if (nordic && h > 0.90f && h < 0.95f) { what = TvCityShapes.Detail.PostBox; kind = 13; apart = 70f; r = 0.3f; }
        else if (!wall && across >= 9f && h > 0.42f && h < 0.55f && h2 < 0.6f)
        {
            bool clock = h2 < 0.25f;
            what = clock ? TvCityShapes.Detail.Clock : TvCityShapes.Detail.AdColumn;
            kind = 14; shape = clock ? 0 : look % 4; apart = 60f; r = clock ? 0.2f : 0.65f;
        }
        else return false;
        if (!FarFrom(x, z, apart, kind) || !Free(x, z, Math.Max(0.9f, r + 0.5f)) || !LevelAt(x, z, y, 0.5f)) return false;
        TownThing(DetailShape(what, shape), x, y, z, 1f, 1f, 1f, yaw);
        if (r > 0f) world.solids.Add(new TvSolid { x = x, z = z, r = r });
        Mark(x, z, Math.Max(0.6f, r), kind);
        return true;
    }

    bool NearFlag(float x, float z, float gap)
    {
        if (input.flags == null) return false;
        for (int i = 0; i + 1 < input.flags.Count; i += 2)
        {
            float dx = x - input.flags[i], dz = z - input.flags[i + 1];
            if (dx * dx + dz * dz < gap * gap) return true;
        }
        return false;
    }

    // Nothing else stands within gap (plus the other thing's own size)
    // A watcher stands on open, level paving: not inside a wall, fence or cliff and not on the edge of a step or
    // a drop (2026-11-25, Anders: people cheering inside a wall edge).
    // The street lies level all round a thing (a bench, a lamp, a car): it does not stand across a step, a quay's
    // edge or the ramp down from a tunnel's roof (2026-11-25, Anders: a bench sank half into the ground by the underpass)
    bool LevelAt(float x, float z, float y, float r)
    {
        for (int k = 0; k < 8; k++)
        {
            float a = k * 0.785398f, sx = x + (float)Math.Cos(a) * r, sz = z + (float)Math.Sin(a) * r;
            if (Math.Abs(H(sx, sz) - y) > 0.15f + r * 0.05f) return false;
        }
        return true;
    }

    bool StandClear(float x, float z, float px, float pz, float y)
    {
        if (!Street(px, pz) || ShutAt(px, pz)) return false;
        if ((px != x || pz != z) && AcrossWall(x, z, px, pz)) return false;
        if (NearWallLine(px, pz, 0.6f)) return false;
        if (Math.Abs(H(px, pz) - y) > 0.25f) return false;
        for (int k = 0; k < 8; k++)
        {
            float a = k * 0.785398f, sx = px + (float)Math.Cos(a) * 0.5f, sz = pz + (float)Math.Sin(a) * 0.5f;
            if (ShutAt(sx, sz) || AcrossWall(px, pz, sx, sz)) return false;
            if (Math.Abs(H(sx, sz) - y) > 0.3f) return false;
        }
        return true;
    }

    bool Free(float x, float z, float gap)
    {
        foreach (var p in townPlaced)
        {
            if (p.kind < 0) continue;
            float dx = x - p.x, dz = z - p.z, r = gap + p.r;
            if (dx * dx + dz * dz < r * r) return false;
        }
        return true;
    }

    // No other thing of the same kind within gap
    bool FarFrom(float x, float z, float gap, int kind)
    {
        foreach (var p in townPlaced)
        {
            if (p.kind != kind) continue;
            float dx = x - p.x, dz = z - p.z;
            if (dx * dx + dz * dz < gap * gap) return false;
        }
        return true;
    }

    void Mark(float x, float z, float r, int kind) => townPlaced.Add((x, z, r, kind));

    // How far one can walk from a spot on paving, straight on (at most 12 m)
    float Walk(float x, float z, float dx, float dz)
    {
        for (float s = 0.7f; s < 12f; s += 0.7f)
        {
            float px = x + dx * s, pz = z + dz * s;
            if (!Street(px, pz) || !Inside(px, pz, 0f)) return s - 0.7f;
            // Keep a step off the edge
            if (!Street(px - dz * 0.8f, pz + dx * 0.8f) || !Street(px + dz * 0.8f, pz - dx * 0.8f)) return s - 0.7f;
        }
        return 12f;
    }

    // ---- Bridges, tunnels, stairs and canopies ----

    void TownStructures()
    {
        bool old = Old;
        TvColor concrete = old ? TvColor.Hex("#a69d8c") : TvColor.Hex("#9a9893"), dark = old ? TvColor.Hex("#c9d0e4") : TvColor.Hex("#c6cfe4"),
            stepC = old ? TvColor.Hex("#a49c8e") : TvColor.Hex("#8f8d88");
        CanopyAreas();
        if (input.town != null)
        {
            PoolShapes();
            PlanTunnels();
            foreach (TunnelPlan p in tunnelPlans) CausewayWalls(p, concrete);
            QuayWalls();
            foreach (TunnelPlan p in tunnelPlans) if (p.sunk) SunkStructures(p, concrete);
            HallStructures(concrete);
            foreach (TunnelPlan p in tunnelPlans) if (p.deck != null) DeckStructures(p, concrete);
            foreach (TunnelPlan p in tunnelPlans) if (p.bent != null && !p.sunk) BentStructures(p, concrete, dark);
            foreach (TunnelPlan p in tunnelPlans) if (p.hill) HillLid(p);
        }
        foreach (var l in townLines)
        {
            float[] c = l.xz;
            if (l.kind == 4)
            {
                Canopy(c);
                continue;
            }
            if (l.kind == 1 && (l.flags & TvBridges.Course) != 0) { CourseBridge(c, l.w, l.flags); continue; }
            if (l.kind == 3 && (l.flags & TvBridges.Spiral) != 0 && stairPlans != null && stairPlans.Find(sp => sp.c == c) is StairPlan spiral) { SpiralStairs(spiral, concrete, stepC); continue; }
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.2f) continue;
                if (!Inside((ax + bx) / 2f, (az + bz) / 2f, 0f))
                {
                    // A tunnel's slab (the street over it) reaches out past its line into the next piece of the world: that
                    // piece builds its own part of it too. Built only by the piece of the line's middle, the slab stopped at
                    // the edge of that piece and left a hole in the bridge (2026-12-18, Anders on ML test at 2883,1510:
                    // "genomskinligt lager"). Each part is built by the piece it lies in (SlantSlab, BentStructures).
                    if (l.kind == 2 && q == 0 && input.town != null) OtherPieceSlab(l.w, c, concrete, dark);
                    continue;
                }
                dx /= len; dz /= len;
                float yaw = (float)Math.Atan2(-dz, dx);
                int parts = Math.Max(1, (int)Math.Ceiling(len / 1.5f));
                if (l.kind == 1)
                {
                    BridgePiece(l.w, l.flags, ax, az, bx, bz, len, dx, dz, yaw, q == 0, q + 4 >= c.Length);
                    BridgeBend(l.w, l.flags, c, q);
                }
                else if (l.kind == 2)
                {
                    // Under a railway: built with its ramps (SunkStructures); a bent one stretch by stretch (BentStructures)
                    if (tunnelPlans.Exists(tp => tp.bent != null && tp.bent.line == c)) break;
                    TunnelPlan sp = InTunnel((c[0] + c[c.Length - 2]) / 2f, (c[1] + c[c.Length - 1]) / 2f, 0f);
                    if (sp != null && sp.sunk) continue;
                    // Under a whole bridge: built as its plan has it, out to halfway to the next opening (ViaductOf)
                    if (sp != null && sp.widened && c.Length == 4)
                    {
                        ax = sp.ax; az = sp.az; bx = sp.ax + sp.ux * sp.len; bz = sp.az + sp.uz * sp.len;
                        dx = sp.ux; dz = sp.uz; len = sp.len;
                        yaw = (float)Math.Atan2(-dz, dx);
                        parts = Math.Max(1, (int)Math.Ceiling(len / 1.5f));
                    }
                    if (sp != null && sp.Slant && sp.deck == null)
                    {
                        BentStructures(sp, concrete, dark);
                        if (sp.viaduct) ClosedMouths(sp, sp.half * 2f, concrete);
                        continue;
                    }
                    // A tunnel or an underpass: walls on both sides and a slab over it
                    float W = sp != null && (sp.deck != null || sp.widened) ? sp.half * 2f : TunnelWidth(l.w);
                    // Under a deck the walls reach up to the deck (DeckPlan), and the slab stays inside it
                    float Top = sp != null && sp.deck != null ? sp.rise - 0.6f : 2.8f, wing = sp != null && sp.deck != null ? 0.6f : sp != null ? SlabWing : 1.8f;
                    bool viaduct = sp != null && sp.viaduct && sp.deck == null;
                    for (int p = 0; p < parts; p++)
                    {
                        float t = (p + 0.5f) / parts, x = ax + dx * len * t, z = az + dz * len * t, y = H(x, z), pl = len / parts + 0.05f;
                        // Under a deck: all of it from the passage's own floor, so the roof is one flat slab level with
                        // the deck (2026-12-04, Anders: the tunnel had two heights, each piece stood on the ground where it was)
                        bool decked = sp != null && sp.deck != null;
                        if (decked) y = sp.deck.floor;
                        // Under a bridge deck: from the floor up to the deck, however tall (the street on its top)
                        // (up to under the slab and no higher: where the land rises to the deck by a mouth, a wall 2.8 m over it
                        // stood up through the street as a block on the bridge; 2026-12-18, Anders on ML test: "inga tunnelväggar
                        // ovanpå bron")
                        if (viaduct) { Top = sp.RoofAt((x - sp.ax) * sp.ux + (z - sp.az) * sp.uz) - 0.6f - y; if (Top < 0.3f) continue; }
                        // (local z runs to the left of the way, as the roof's tilt)
                        float tl = viaduct ? sp.tilt * (sp.ux * dx + sp.uz * dz >= 0f ? 1f : -1f) : 0f;
                        var b = new TvShapeBuilder(random);
                        foreach (float s in new[] { -1f, 1f })
                        {
                            b.Box(-pl / 2f, -0.4f, s * (W / 2f + 0.2f) - 0.2f, pl / 2f, Top + tl * s * (W / 2f + 0.2f), s * (W / 2f + 0.2f) + 0.2f, concrete);
                            // (not under a deck: the runner on the deck walks over them; TunnelBlocks holds the one in it)
                            if (!decked) world.solids.Add(new TvSolid { x = x + dz * s * (W / 2f + 0.25f), z = z - dx * s * (W / 2f + 0.25f), r = 0.3f, walled = true });
                            // (local z is to the left of the way)
                            TunnelWallBlock(x, z, dx, dz, -pl / 2f, pl / 2f, s * (W / 2f + 0.2f), y - 0.4f, y + Top + tl * s * (W / 2f + 0.2f));
                        }
                        AddTunnelWalls(b, x, y, z, yaw);
                        b = new TvShapeBuilder(random);
                        if (decked)
                        {
                            // Its top the deck's: the same asphalt as the roads, just over the deck's ground (2026-12-04,
                            // Anders: "samma asfalt som på vägar som toppen av tunneln")
                            // a hair under the deck's own ground, so where the two meet there is no edge to see, only the
                            // deck's ground going on over the slab (2026-12-04, Anders: a seam and another asphalt)
                            b.Box(-pl / 2f, Top, -W / 2f - wing, pl / 2f, Top + 0.53f, W / 2f + wing, concrete.Shade(0.92f));
                            b.Box(-pl / 2f, Top + 0.53f, -W / 2f - wing, pl / 2f, Top + 0.57f, W / 2f + wing, Asphalt.Shade(0.95f));
                        }
                        else if (sp == null)
                        {
                            b.Box(-pl / 2f, Top, -W / 2f - wing, pl / 2f, Top + 0.6f, W / 2f + wing, concrete.Shade(0.92f));
                            // The road's own asphalt on top (2026-11-24, Anders: the tunnel's top was another surface)
                            b.Box(-pl / 2f, Top + 0.6f, -W / 2f - wing, pl / 2f, Top + 0.64f, W / 2f + wing, TownPaved(x + ox, z + oz));
                        }
                        if (sp == null || decked) b.Box(-pl / 2f, Top - 0.05f, -W / 2f, pl / 2f, Top, W / 2f, dark);
                        // A wide one (the road under a deck) stands on rows of square pillars, about 7 m apart each way; not
                        // under a bridge, which stands on its tunnels' walls only (2026-12-11, Anders: the map has only
                        // the big pillars at its edges, not the ones in the middle under the bridge)
                        if (W > 9f && !viaduct && p % 5 == 2)
                        {
                            int across = (int)Math.Floor(W / 7f);
                            for (int k = 1; k <= across; k++)
                            {
                                float o = -W / 2f + W * k / (across + 1f);
                                b.Box(-0.3f, -0.4f, o - 0.3f, 0.3f, Top, o + 0.3f, concrete);
                                world.solids.Add(new TvSolid { x = x + dz * o, z = z - dx * o, r = 0.35f, walled = true });
                                TunnelWallBlock(x, z, dx, dz, -0.3f, 0.3f, o, y - 0.4f, y + Top, 0.3f);
                            }
                        }
                        townBuiltMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, yaw);
                    }
                    if (q == 0 && sp != null && sp.deck == null) SlantSlab(sp, W / 2f + wing, concrete, dark);
                    if (q == 0 && (sp == null || sp.deck == null)) TunnelPortals(c, W, concrete);
                    if (q == 0 && viaduct) ClosedMouths(sp, W, concrete);
                }
                else if (l.kind == 3)
                {
                    // Stairs: a step every 0.35 m, each as high as the ground there, with low cheeks. Each step and
                    // cheek reaches down to the lowest ground under it, so a flight never hangs in the air where the
                    // ground beside it lies lower (2026-11-23, Anders: flying stairs)
                    float w = l.w > 0.5f ? l.w : 2f;
                    // (steeper than a step of 19 cm for each 35 cm: shorter steps, and each so high that the ground's slope stays
                    // under it; the paving stood up through the steps, 2027-01-01, ML test at 3034,1625)
                    StairPlan flight = stairPlans?.Find(sp => sp.c == c);
                    float climb = flight == null || flight.total < 0.1f ? 0f : Math.Abs(flight.hHigh - flight.hLow) * len / flight.total;
                    int steps = Math.Max(1, Math.Max((int)(len / 0.35f), Math.Min((int)(len / 0.2f), (int)Math.Ceiling(climb / 0.19f))));
                    float over = Math.Max(0.06f, climb / steps / 2f + 0.03f);
                    var tread = new float[steps];
                    // (past this piece's edge the ground is the map's own, without the flight: the plan's height there. Else a flight
                    // across the edge went on up as a wall of steps half way; 2027-01-01, Gooners University at 1245,2139)
                    for (int p = 0; p < steps; p++)
                    {
                        float sx = ax + dx * len * (p + 0.5f) / steps, sz = az + dz * len * (p + 0.5f) / steps;
                        float own = flight == null || flight.total < 0.1f ? float.NaN : flight.LevelAt(flight.along[q / 2] + len * (p + 0.5f) / steps);
                        tread[p] = float.IsNaN(own) || Inside(sx, sz, 0f) && !FlightOver(flight, own, sx, sz) ? H(sx, sz) : own;
                    }
                    // A flight's end up against a wall read the ground on the wall's other side: its last step stood there
                    // as a block 5 m high (2026-12-23, ML test by 2311,2533). It lies level with the step before it instead
                    int ends = Math.Min(3, steps / 2);
                    for (int p = ends - 1; p >= 0; p--) if (Math.Abs(tread[p] - tread[p + 1]) > 1.5f) tread[p] = tread[p + 1];
                    for (int p = steps - ends; p < steps; p++) if (p > 0 && Math.Abs(tread[p] - tread[p - 1]) > 1.5f) tread[p] = tread[p - 1];
                    for (int p = 0; p < steps; p++)
                    {
                        float t = (p + 0.5f) / steps, x = ax + dx * len * t, z = az + dz * len * t, y = tread[p] + over, sl = len / steps + 0.02f;
                        float foot = 0f;
                        for (float o = 0f; o <= w / 2f + 0.3f; o += 0.5f)
                            for (float a = -0.5f; a <= 0.5f; a += 1f)
                            {
                                float fx = x + dx * sl * a, fz = z + dz * sl * a;
                                foot = Math.Min(foot, Math.Min(H(fx - dz * o, fz + dx * o), H(fx + dz * o, fz - dx * o)) - y);
                            }
                        float down = Math.Max(-8f, Math.Min(-0.5f, foot - 0.15f));
                        if (FlightOver(flight, tread[p], x, z)) down = -0.6f;       // (not down through the way under it)
                        var b = new TvShapeBuilder(random);
                        b.Box(-sl / 2f, down, -w / 2f, sl / 2f, 0f, w / 2f, stepC.Shade(p % 2 == 0 ? 1f : 0.94f));
                        b.Box(-sl / 2f, down, -w / 2f - 0.25f, sl / 2f, 0.3f, -w / 2f, concrete);
                        b.Box(-sl / 2f, down, w / 2f, sl / 2f, 0.3f, w / 2f + 0.25f, concrete);
                        townBuiltMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, yaw);
                    }
                }
            }
        }
    }

    // A small spiral stairs: steps cut as wedges that turn with its line, on a solid foot, with a railing on both sides
    // (2027-01-01, Anders on Gooners University: "typ en liten spiraltrappa")
    void SpiralStairs(StairPlan p, TvColor concrete, TvColor stepC)
    {
        float[] c = p.c;
        int n = c.Length / 2;
        bool own = Inside(c[n / 2 * 2], c[n / 2 * 2 + 1], 0f);
        // The line rounded (Catmull-Rom), then cut in steps
        var line = new List<float>();
        for (int i = 0; i + 1 < n; i++)
            for (int k = 0; k < 8; k++)
            {
                float t = k / 8f;
                int a = Math.Max(0, i - 1), d = Math.Min(n - 1, i + 2);
                float Round(int o) => 0.5f * (2f * c[i * 2 + o] + (c[i * 2 + 2 + o] - c[a * 2 + o]) * t
                    + (2f * c[a * 2 + o] - 5f * c[i * 2 + o] + 4f * c[i * 2 + 2 + o] - c[d * 2 + o]) * t * t
                    + (3f * c[i * 2 + o] - c[a * 2 + o] - 3f * c[i * 2 + 2 + o] + c[d * 2 + o]) * t * t * t);
                line.Add(Round(0)); line.Add(Round(1));
            }
        line.Add(c[n * 2 - 2]); line.Add(c[n * 2 - 1]);
        if (p.sign < 0) { var back = new List<float>(); for (int i = line.Count - 2; i >= 0; i -= 2) { back.Add(line[i]); back.Add(line[i + 1]); } line = back; }
        var along = new List<float> { 0f };
        for (int i = 2; i < line.Count; i += 2) along.Add(along[along.Count - 1] + (float)Math.Sqrt((line[i] - line[i - 2]) * (line[i] - line[i - 2]) + (line[i + 1] - line[i - 1]) * (line[i + 1] - line[i - 1])));
        float total = along[along.Count - 1], rise = p.hHigh - p.hLow;
        int steps = Math.Max(3, (int)Math.Round(rise / 0.19f));
        // (the left and right corner at the front of each step)
        var edge = new float[(steps + 1) * 4];
        for (int s = 0, i = 0; s <= steps; s++)
        {
            float want = total * s / steps;
            while (i + 2 < along.Count && along[i + 1] < want) i++;
            float t = Math.Max(0f, Math.Min(1f, (want - along[i]) / Math.Max(1e-4f, along[i + 1] - along[i])));
            float x = line[i * 2] + (line[i * 2 + 2] - line[i * 2]) * t, z = line[i * 2 + 1] + (line[i * 2 + 3] - line[i * 2 + 1]) * t;
            int a = Math.Max(0, i - 2), b = Math.Min(along.Count - 1, i + 3);
            float dx = line[b * 2] - line[a * 2], dz = line[b * 2 + 1] - line[a * 2 + 1], len = Math.Max(1e-4f, (float)Math.Sqrt(dx * dx + dz * dz));
            edge[s * 4] = x - dz / len * p.half; edge[s * 4 + 1] = z + dx / len * p.half;
            edge[s * 4 + 2] = x + dz / len * p.half; edge[s * 4 + 3] = z - dx / len * p.half;
        }
        // What a runner stands on: a slope along the steps, in every piece of the world they reach (RunWorld.GroundY)
        for (int s = 0; s < steps; s++)
        {
            float y0 = p.hLow + rise * s / steps + 0.03f, y1 = p.hLow + rise * (s + 1) / steps + 0.03f;
            int e = s * 4;
            List<float> stand = p.solid ? world.plates : world.caps;
            stand.AddRange(new[] { edge[e], y0, edge[e + 1], edge[e + 2], y0, edge[e + 3], edge[e + 6], y1, edge[e + 7] });
            stand.AddRange(new[] { edge[e], y0, edge[e + 1], edge[e + 6], y1, edge[e + 7], edge[e + 4], y1, edge[e + 5] });
        }
        if (!own) return;
        float ox = edge[0], oz = edge[1], foot = p.hLow - 1f;
        var m = new TvShapeBuilder(random);
        var rail = new TvColor(58, 60, 64);
        void Face(float ax, float ay, float az, float bx, float by, float bz, float qx, float qy, float qz, float dx, float dy, float dz, float cx, float cy, float cz, TvColor col)
        {
            m.Triangle(ax, ay, az, bx, by, bz, qx, qy, qz, cx, cy, cz, col);
            m.Triangle(ax, ay, az, qx, qy, qz, dx, dy, dz, cx, cy, cz, col);
        }
        for (int s = 0; s < steps; s++)
        {
            float y = p.hLow + rise * (s + 1) / steps + 0.03f, under = s == 0 ? foot : p.hLow + rise * s / steps;
            float ax = edge[s * 4] - ox, az = edge[s * 4 + 1] - oz, bx = edge[s * 4 + 2] - ox, bz = edge[s * 4 + 3] - oz,
                qx = edge[s * 4 + 6] - ox, qz = edge[s * 4 + 7] - oz, dx = edge[s * 4 + 4] - ox, dz = edge[s * 4 + 5] - oz;
            float cx = (ax + bx + qx + dx) / 4f, cz = (az + bz + qz + dz) / 4f, cy = y - 0.3f;
            TvColor top = stepC.Shade(s % 2 == 0 ? 1f : 0.93f);
            Face(ax, y, az, bx, y, bz, qx, y, qz, dx, y, dz, cx, cy, cz, top);
            Face(ax, under, az, bx, under, bz, bx, y, bz, ax, y, az, cx, cy, cz, concrete.Shade(0.86f));
            Face(ax, foot, az, ax, y, az, dx, y, dz, dx, foot, dz, cx, cy, cz, concrete);
            Face(bx, foot, bz, bx, y, bz, qx, y, qz, qx, foot, qz, cx, cy, cz, concrete);
            if (s == steps - 1) Face(dx, foot, dz, dx, y, dz, qx, y, qz, qx, foot, qz, cx, cy, cz, concrete);
            // The railings: a post by every other step and two bars that climb with them
            foreach (int o in new[] { 0, 2 })
            {
                float fx = edge[s * 4 + o] - ox, fz = edge[s * 4 + 1 + o] - oz, tx = edge[s * 4 + 4 + o] - ox, tz = edge[s * 4 + 5 + o] - oz, next = y + rise / steps;
                // (none over the first steps, so one comes onto them from the side as well)
                if (s < 2 || p.solid) continue;
                if (s % 2 == 0) m.Limb(fx, y - 0.05f, fz, fx, y + 1f, fz, 0.022f, 0.022f, 5, rail);
                m.Limb(fx, y + 1f, fz, tx, next + 1f, tz, 0.03f, 0.03f, 5, rail);
                m.Limb(fx, y + 0.55f, fz, tx, next + 0.55f, tz, 0.018f, 0.018f, 4, rail);
                world.AddBlock(fx + ox, fz + oz, tx + ox, tz + oz, 0.05f, p.hLow - 0.5f, p.hLow - 0.5f, y + 1f, next + 1f);
            }
        }
        townBuiltMesh.Add(m.Done(), ox, 0f, oz, 1f, 1f, 1f, 0f);
    }

    // The part of a tunnel's slab in this piece when its line's middle lies in another (TownStructures): the same tests
    // as there, so a piece builds only what the line's own piece would have built here
    void OtherPieceSlab(float lineW, float[] c, TvColor concrete, TvColor dark)
    {
        if (tunnelPlans.Exists(tp => tp.bent != null && tp.bent.line == c)) return;
        TunnelPlan sp = InTunnel((c[0] + c[c.Length - 2]) / 2f, (c[1] + c[c.Length - 1]) / 2f, 0f);
        if (sp == null || sp.sunk || sp.deck != null) return;
        if (sp.Slant) { BentStructures(sp, concrete, dark); return; }
        float W = sp.widened ? sp.half * 2f : TunnelWidth(lineW);
        SlantSlab(sp, W / 2f + SlabWing, concrete, dark);
    }

    // A piece of a tunnel's wall for the runner to stop at: from a0 to a1 along the way (dx, dz) at (x, z), left to its left
    void TunnelWallBlock(float x, float z, float dx, float dz, float a0, float a1, float left, float foot, float top, float half = 0.2f)
        => world.AddBlock(x + dx * a0 - dz * left, z + dz * a0 + dx * left, x + dx * a1 - dz * left, z + dz * a1 + dx * left, half, foot, foot, top, top);

    // A tunnel's walls: blocks of stone in an old town, cast concrete elsewhere (they were one bare colour until
    // 2026-12-27, and the roof over them black)
    int TunnelStone => Old ? TvTownAtlas.Granite : TvTownAtlas.Concrete;

    void AddTunnelWalls(TvShapeBuilder walls, float x, float y, float z, float yaw)
    {
        int first = townBuiltMesh.VertexCount;
        townBuiltMesh.Add(walls.Done(), x, y, z, 1f, 1f, 1f, yaw);
        PaintFrom(townBuiltMesh, first, TunnelStone);
    }

    // One stretch of a bent tunnel (TownStructures): its walls meet the next stretch's in the bends, each side's where
    // that side turns, and its slab reaches out to the corner
    void BentStructures(TunnelPlan p, TvColor concrete, TvColor dark)
    {
        float W = p.half * 2f, yaw = (float)Math.Atan2(-p.uz, p.ux), edge = p.half + SlabWing;
        float from = Math.Min(p.SideFrom(edge), p.SideFrom(-edge)), to = Math.Max(p.SideTo(edge), p.SideTo(-edge));
        int parts = Math.Max(1, (int)Math.Ceiling((to - from) / 1.5f));
        float pl = (to - from) / parts, half = pl / 2f + 0.02f;
        for (int i = 0; i < parts; i++)
        {
            float t = from + pl * (i + 0.5f), x = p.ax + p.ux * t, z = p.az + p.uz * t;
            if (!Inside(x, z, 0f)) continue;
            float on = Math.Max(Math.Min(p.onA, p.len / 2f), Math.Min(Math.Max(p.len - p.onB, p.len / 2f), t));
            // (past a mouth's middle, out to the far corner of a slanted one: the floor at the mouth)
            if (p.Slant) on = Math.Max(0.5f, Math.Min(p.len - 0.5f, on));
            float y = H(p.ax + p.ux * on, p.az + p.uz * on);
            // (under a bridge: up to under the slab and no higher, TownStructures)
            float top = p.viaduct ? p.RoofAt(t) - 0.6f - y : 2.8f, tilt = p.viaduct ? p.tilt : 0f;
            if (top < 0.3f) continue;
            var b = new TvShapeBuilder(random);
            foreach (float s in new[] { -1f, 1f })
            {
                // (local z runs to the left of the way, TvMesh.Add: s = 1 is its left wall. Read as the right one until 2026-12-12,
                // so the walls of a slanted or leaning tunnel ended at the other wall's ends, or stood up through the street)
                float o = p.half + 0.2f, w0 = Math.Max(-half, p.SideFrom(s * o) - t), w1 = Math.Min(half, p.SideTo(s * o) - t);
                if (w1 - w0 < 0.02f) continue;
                b.Box(w0, -0.4f, s * o - 0.2f, w1, top + tilt * s * o, s * o + 0.2f, concrete);
                float m = t + (w0 + w1) / 2f;
                world.solids.Add(new TvSolid { x = p.ax + p.ux * m - p.uz * s * (p.half + 0.25f), z = p.az + p.uz * m + p.ux * s * (p.half + 0.25f), r = 0.3f, walled = true });
                TunnelWallBlock(x, z, p.ux, p.uz, w0, w1, s * o, y - 0.4f, y + top + tilt * s * o);
            }
            // (a wide one that is no bridge stands on rows of pillars, as a straight one)
            if (p.Slant && W > 9f && !p.viaduct && i % 5 == 2)
            {
                int rows = (int)Math.Floor(W / 7f);
                for (int k = 1; k <= rows; k++)
                {
                    float o = -W / 2f + W * k / (rows + 1f);
                    if (t < p.SideFrom(o) + 0.5f || t > p.SideTo(o) - 0.5f) continue;
                    b.Box(-0.3f, -0.4f, o - 0.3f, 0.3f, top, o + 0.3f, concrete);
                    world.solids.Add(new TvSolid { x = x - p.uz * o, z = z + p.ux * o, r = 0.35f, walled = true });
                    TunnelWallBlock(x, z, p.ux, p.uz, -0.3f, 0.3f, o, y - 0.4f, y + top, 0.3f);
                }
            }
            AddTunnelWalls(b, x, y, z, yaw);
        }
        SlantSlab(p, edge, concrete, dark);
        TunnelPortals(p, W, concrete);
    }

    // The street over a tunnel at a point of it: its roof, and where the town's own street runs over it, that street
    float StreetTop(TunnelPlan p, float x, float z)
    {
        float dx = x - p.ax, dz = z - p.az, o = -dx * p.uz + dz * p.ux, roof = p.RoofAt(p.Along(dx * p.ux + dz * p.uz, o), o);
        if (!p.onStreet) return roof;
        // (a deck with a plane of its own: even, without the heights' cells half down in the street at its edges)
        TvLanding own = input.heights?.Sloping(input.centerE + x, input.centerN + z);
        return Math.Max(roof, Math.Min(roof + StreetOver, own != null ? own.LevelAt(input.centerE + x, input.centerN + z) - baseHeight : Plain(x, z)));
    }
    // The street may stand this much over a roof laid straight under it (RunWorld.Tunnel: the runner's height there)
    public const float StreetOver = 0.5f;

    // The streets over the tunnels: more of the paved ground, the same asphalt as the rest of it (2026-12-12, Anders:
    // "ett lager asfalt ovanpå alla tunnlar ... så det känns som ett och samma material hela vägen över bron")
    readonly List<(float x, float y, float z)> roofTops = new List<(float, float, float)>();

    // The slab over a tunnel: cut along the map's line at each mouth, its top the road
    void SlantSlab(TunnelPlan p, float edge, TvColor concrete, TvColor dark, TvColor? top = null)
    {
        int along = Math.Max(1, (int)Math.Ceiling(p.len / 1.5f)), across = Math.Max(2, (int)Math.Ceiling(2f * edge / 1.5f));
        TvMesh m = townBuiltMesh;
        // (the slab itself lies just under its street)
        float under = top == null ? 0.05f : 0f;
        float[] At(int i, int k)
        {
            float o = -edge + 2f * edge * k / across, s0 = p.SideFrom(o), s1 = p.SideTo(o);
            if (p.joinA) s0 = Math.Min(s0, 0f);
            if (p.joinB) s1 = Math.Max(s1, p.len);
            float t = s0 + (s1 - s0) * i / along, x = p.ax + p.ux * t - p.uz * o, z = p.az + p.uz * t + p.ux * o;
            return new[] { x, p.RoofAt(p.Along(t, o), o) + 0.04f - under, z };
        }
        void Street(float[] a, float[] b, float[] c, float[] d)
        {
            foreach (float[] q in new[] { a, b, c, a, c, d }) roofTops.Add((q[0], StreetTop(p, q[0], q[2]) + 0.03f, q[2]));
        }
        void Quad(float[] a, float[] b, float[] c, float[] d, float drop, float nx, float ny, float nz, TvColor col)
        {
            int ia = m.Vertex(a[0], a[1] - drop, a[2], nx, ny, nz, col), ib = m.Vertex(b[0], b[1] - drop, b[2], nx, ny, nz, col);
            int ic = m.Vertex(c[0], c[1] - drop, c[2], nx, ny, nz, col), id = m.Vertex(d[0], d[1] - drop, d[2], nx, ny, nz, col);
            m.triangles.AddRange(new[] { ia, ib, ic, ia, ic, id, ia, ic, ib, ia, id, ic });
        }
        void Face(float[] a, float[] b)
        {
            float dx = b[0] - a[0], dz = b[2] - a[2], l = Math.Max(1e-3f, (float)Math.Sqrt(dx * dx + dz * dz));
            float[] al = { a[0], a[1] - 0.69f, a[2] }, bl = { b[0], b[1] - 0.69f, b[2] };
            Quad(a, b, bl, al, 0f, dz / l, 0f, -dx / l, concrete.Shade(0.92f));
            // (where the ground beside it stands so high that the slab is at the head: nobody walks into its edge)
            world.AddBlock(a[0], a[2], b[0], b[2], 0.05f, al[1], bl[1], a[1], b[1]);
        }
        for (int i = 0; i < along; i++)
            for (int k = 0; k < across; k++)
            {
                float[] a = At(i, k), b = At(i + 1, k), c = At(i + 1, k + 1), d = At(i, k + 1);
                float cx = (a[0] + c[0]) / 2f, cz = (a[2] + c[2]) / 2f;
                if (!Inside(cx, cz, 0f)) continue;
                if (top == null && !p.hill) Street(a, b, c, d);
                // (the deck over a way dug down under the street: the street's own paving too, not a smooth plate; 2027-01-02)
                else if (p.sunk && !p.overRail && input.town != null)
                    foreach (float[] v in new[] { a, b, c, a, c, d }) roofTops.Add((v[0], v[1] + 0.03f, v[2]));
                Quad(a, b, c, d, 0f, 0f, 1f, 0f, top ?? TownPaved(cx + ox, cz + oz));
                Quad(a, b, c, d, 0.69f, 0f, -1f, 0f, dark);
                if (k == 0) Face(a, b);
                if (k == across - 1) Face(c, d);
                if (i == 0 && !p.joinA) { Face(d, a); MouthRailing(p, d, a, top); }
                if (i == along - 1 && !p.joinB) { Face(b, c); MouthRailing(p, b, c, top); }
            }
    }

    // A railing along a tunnel's mouth on the street over it, where the drop to the way out of the mouth is a metre or
    // more (2026-12-18, Anders on ML test at 2866,1538: "alla tunnlar, om det är asfalt ovanpå som man kan springa på,
    // så ska det vara staket", the same as the town's other railings, on a kerb). A bridge's mouths have its own
    // (ViaductRailings).
    void MouthRailing(TunnelPlan p, float[] a, float[] b, TvColor? top)
    {
        if (top != null || p.hill || p.underHouse || p.viaduct && !p.onStreet && p.viaductBridge) return;
        float ax = a[0], az = a[2], bx = b[0], bz = b[2];
        if (!Inside((ax + bx) / 2f, (az + bz) / 2f, 0f)) return;
        float ya = StreetTop(p, ax, az) + 0.03f, yb = StreetTop(p, bx, bz) + 0.03f;
        // (the drop: the floor just out of the mouth)
        float mx = (ax + bx) / 2f, mz = (az + bz) / 2f, t = (mx - p.ax) * p.ux + (mz - p.az) * p.uz, out0 = t < p.len / 2f ? -1.2f : 1.2f;
        float below = H(mx + p.ux * out0, mz + p.uz * out0);
        if ((ya + yb) / 2f - below < 1f) return;
        TownRailing(townBuiltMesh, ax, ya, az, bx, yb, bz, true);
    }

    // The bridges of a forest map (TvBridges.Forest): footbridges over streams and lakes, and the map's own bridges
    void ForestBridges()
    {
        TownLines();
        foreach (var l in townLines)
        {
            if (l.kind != 1) continue;
            float[] c = l.xz;
            if ((l.flags & TvBridges.Course) != 0) { CourseBridge(c, l.w, l.flags); continue; }
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float ax = c[q], az = c[q + 1], bx = c[q + 2], bz = c[q + 3];
                float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.2f || !Inside((ax + bx) / 2f, (az + bz) / 2f, 0f)) continue;
                dx /= len; dz /= len;
                BridgePiece(l.w, l.flags, ax, az, bx, bz, len, dx, dz, (float)Math.Atan2(-dz, dx), q == 0, q + 4 >= c.Length);
                BridgeBend(l.w, l.flags, c, q);
            }
        }
        // Its underpasses under the railways and roads (TvUnderpasses)
        PlanTunnels();
        foreach (TunnelPlan p in tunnelPlans) if (p.sunk) SunkStructures(p, TvColor.Hex("#9a9893"));
    }

    // One straight stretch of a bridge, in short level pieces that follow the ramp between its ends (TownHeights).
    // A paved way: a concrete bridge with an asphalt deck, railings or stone parapets and piers at the ends. A path:
    // a wooden footbridge of planks on two beams, with a handrail when it crosses a lake, posts down into the water.
    // Between fences or walls (TvBridges.Fenced) the fences are its sides and it has no railings of its own.
    void BridgePiece(float w, int flags, float ax, float az, float bx, float bz, float len, float dx, float dz, float yaw, bool first, bool last)
    {
        if (townBuiltMesh == null) townBuiltMesh = new TvMesh { name = input.town != null ? "Town bridges" : "Bridges" };
        bool old = Old, wood = (flags & TvBridges.Wood) != 0, fenced = (flags & TvBridges.Fenced) != 0, lake = (flags & TvBridges.OverWater) != 0;
        float W = BridgeWidth(w);
        // Its railings keep a runner on it (2026-12-23, Anders on Tranås by 1588,2099: "kolla varför jag kunde springa ner
        // från bron"): the way is open by the 2D grid's 2 m cells, wider than the deck. Over water only: elsewhere a street
        // under the bridge would be shut
        if (!fenced && !float.IsNaN(ProfileOf(BridgeLine(ax, az, bx, bz), flags).top))
            foreach (float s in new[] { -1f, 1f })
            {
                float o = s * (W / 2f + 0.12f), rx = -dz * o, rz = dx * o;
                world.AddWall(ax + rx, az + rz, bx + rx, bz + rz);
            }
        if (wood)
        {
            TvColor plank = TvColor.Hex("#8a6a48"), beam = TvColor.Hex("#5a4632"), post = TvColor.Hex("#6b5038");
            int planks = Math.Max(1, (int)Math.Round(len / 0.26f));
            float pl = len / planks;
            // In pieces of about 1.5 m, each level at its own height
            int per = Math.Max(1, (int)Math.Round(1.5f / pl));
            for (int p0 = 0; p0 < planks; p0 += per)
            {
                int count = Math.Min(per, planks - p0);
                float t = (p0 + count / 2f) / planks, x = ax + dx * len * t, z = az + dz * len * t, y = DeckAt(x, z);
                float half = count * pl / 2f;
                var b = new TvShapeBuilder(random);
                // Two beams under the planks
                foreach (float s in new[] { -1f, 1f })
                    b.Box(-half - 0.01f, -0.32f, s * (W / 2f - 0.18f) - 0.08f, half + 0.01f, -0.06f, s * (W / 2f - 0.18f) + 0.08f, beam);
                for (int k = 0; k < count; k++)
                {
                    float x0 = -half + k * pl;
                    float h = TvRandom.Hash(p0 + k + (int)(ax * 7f), (int)(az * 7f));
                    b.Box(x0 + 0.015f, -0.06f, -W / 2f, x0 + pl - 0.015f, 0.03f + h * 0.015f, W / 2f, plank.Shade(0.88f + h * 0.22f));
                }
                if (lake && !fenced)
                {
                    // A handrail on posts on both sides
                    foreach (float s in new[] { -1f, 1f })
                    {
                        b.Box(-0.05f, -0.1f, s * W / 2f - 0.05f, 0.05f, 1.0f, s * W / 2f + 0.05f, post);
                        b.Box(-half - 0.01f, 0.92f, s * W / 2f - 0.04f, half + 0.01f, 1.0f, s * W / 2f + 0.04f, post.Shade(1.1f));
                    }
                }
                if (lake)
                {
                    // Posts down into the water
                    foreach (float s in new[] { -1f, 1f })
                        b.Box(-0.08f, -1.6f, s * (W / 2f - 0.18f) - 0.08f, 0.08f, -0.3f, s * (W / 2f - 0.18f) + 0.08f, beam.Shade(0.85f));
                }
                townBuiltMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, yaw);
            }
            return;
        }
        TvColor deckC = old ? TvColor.Hex("#9d968a") : AsphaltA, rail = TvColor.Hex("#2a2b2d"),
            concrete = old ? TvColor.Hex("#a69d8c") : TvColor.Hex("#9a9893"), dark = TvColor.Hex("#3b3936");
        int parts = Math.Max(1, (int)Math.Ceiling(len / 1.5f));
        for (int p = 0; p < parts; p++)
        {
            float t = (p + 0.5f) / parts, x = ax + dx * len * t, z = az + dz * len * t, y = DeckAt(x, z), pl = len / parts + 0.05f;
            var b = new TvShapeBuilder(random);
            // (on the bank up to a tunnel's roof the street itself is the way: the deck's level pieces stood up out of it)
            if (!RoadOverDeck(x, z))
            {
                b.Box(-pl / 2f, -0.3f, -W / 2f, pl / 2f, 0.03f, W / 2f, deckC);
                b.Box(-pl / 2f, -0.55f, -W / 2f + 0.2f, pl / 2f, -0.3f, W / 2f - 0.2f, dark);
            }
            if (!fenced)
                foreach (float s in new[] { -1f, 1f })
                {
                    if (old)
                    {
                        b.Box(-pl / 2f, -0.35f, s * W / 2f - 0.17f, pl / 2f, 0.95f, s * W / 2f + 0.17f, rail);
                        b.Box(-pl / 2f - 0.02f, 0.95f, s * W / 2f - 0.21f, pl / 2f + 0.02f, 1.05f, s * W / 2f + 0.21f, rail.Shade(1.08f));
                    }
                    else
                    {
                        b.Box(-0.04f, 0.03f, s * W / 2f - 0.04f, 0.04f, 1.05f, s * W / 2f + 0.04f, rail);
                        b.Box(-pl / 2f, 1.0f, s * W / 2f - 0.04f, pl / 2f, 1.08f, s * W / 2f + 0.04f, rail);
                        b.Box(-pl / 2f, 0.5f, s * W / 2f - 0.02f, pl / 2f, 0.55f, s * W / 2f + 0.02f, rail);
                    }
                }
            else
                // Low concrete edges under the fences
                foreach (float s in new[] { -1f, 1f })
                    b.Box(-pl / 2f, -0.3f, s * W / 2f - 0.12f, pl / 2f, 0.12f, s * W / 2f + 0.12f, concrete);
            townBuiltMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, yaw);
        }
        if (first) BridgePier(ax, az, yaw, W, concrete);
        if (last) BridgePier(bx, bz, yaw, W, concrete);
    }

    // Where a bridge bends as the map draws it (2026-12-12, Anders: "broar ska också kunna vara snea. Följ kartan"): its
    // straight stretches left an open wedge at the outer side of the bend, in the deck and in the railing
    void BridgeBend(float w, int flags, float[] c, int q)
    {
        if (q + 5 >= c.Length) return;
        float x = c[q + 2], z = c[q + 3], ax = x - c[q], az = z - c[q + 1], bx = c[q + 4] - x, bz = c[q + 5] - z;
        float al = (float)Math.Sqrt(ax * ax + az * az), bl = (float)Math.Sqrt(bx * bx + bz * bz);
        if (al < 0.2f || bl < 0.2f) return;
        ax /= al; az /= al; bx /= bl; bz /= bl;
        float turn = ax * bz - az * bx, half = BridgeWidth(w) / 2f, o = turn > 0f ? -half : half;
        float px = x - az * o, pz = z + ax * o, sx = x - bz * o, sz = z + bx * o;
        float gx = sx - px, gz = sz - pz, gap = (float)Math.Sqrt(gx * gx + gz * gz);
        if (gap < 0.08f) return;
        bool old = Old, wood = (flags & TvBridges.Wood) != 0, fenced = (flags & TvBridges.Fenced) != 0, lake = (flags & TvBridges.OverWater) != 0;
        TvColor deck = wood ? TvColor.Hex("#8a6a48") : old ? TvColor.Hex("#9d968a") : AsphaltA, dark = wood ? TvColor.Hex("#5a4632") : TvColor.Hex("#3b3936");
        TvColor rail = wood ? TvColor.Hex("#6b5038") : TvColor.Hex("#2a2b2d");   // (the town's one railing colour, as on its walls; 2026-12-18, Anders)
        float y = DeckAt(x, z), up = wood ? 0.035f : 0.03f, down = wood ? 0.06f : 0.3f;
        void Face(float x0, float y0, float z0, float x1, float y1, float z1, float x2, float y2, float z2, float nx, float ny, float nz, TvColor col)
        {
            int i0 = townBuiltMesh.Vertex(x0, y0, z0, nx, ny, nz, col), i1 = townBuiltMesh.Vertex(x1, y1, z1, nx, ny, nz, col), i2 = townBuiltMesh.Vertex(x2, y2, z2, nx, ny, nz, col);
            townBuiltMesh.triangles.AddRange(new[] { i0, i1, i2, i0, i2, i1 });
        }
        if (!RoadOverDeck(x, z)) Face(x, y + up, z, px, y + up, pz, sx, y + up, sz, 0f, 1f, 0f, deck);
        Face(x, y - down, z, px, y - down, pz, sx, y - down, sz, 0f, -1f, 0f, dark);
        float ex = (px + sx) / 2f - x, ez = (pz + sz) / 2f - z, e = Math.Max(1e-3f, (float)Math.Sqrt(ex * ex + ez * ez));
        Face(px, y + up, pz, sx, y + up, sz, sx, y - down, sz, ex / e, 0f, ez / e, deck);
        Face(px, y + up, pz, sx, y - down, sz, px, y - down, pz, ex / e, 0f, ez / e, deck);
        if (fenced || wood && !lake) return;
        var b = new TvShapeBuilder(random);
        float r = gap / 2f;
        if (wood) b.Box(-r, 0.92f, -0.04f, r, 1.0f, 0.04f, rail.Shade(1.1f));
        else if (old)
        {
            b.Box(-r, -0.35f, -0.17f, r, 0.95f, 0.17f, rail);
            b.Box(-r - 0.02f, 0.95f, -0.21f, r + 0.02f, 1.05f, 0.21f, rail.Shade(1.08f));
        }
        else
        {
            b.Box(-r, 1.0f, -0.04f, r, 1.08f, 0.04f, rail);
            b.Box(-r, 0.5f, -0.02f, r, 0.55f, 0.02f, rail);
        }
        townBuiltMesh.Add(b.Done(), (px + sx) / 2f, y, (pz + sz) / 2f, 1f, 1f, 1f, (float)Math.Atan2(-gz, gx));
    }

    // The bridge's own line that a stretch of it belongs to (ProfileOf keeps its heights by that line)
    float[] BridgeLine(float ax, float az, float bx, float bz)
    {
        foreach (var l in townLines)
            if (l.kind == 1)
                for (int q = 0; q + 3 < l.xz.Length; q += 2)
                    if (l.xz[q] == ax && l.xz[q + 1] == az && l.xz[q + 2] == bx && l.xz[q + 3] == bz) return l.xz;
        return new[] { ax, az, bx, bz };
    }

    void BridgePier(float x, float z, float yaw, float w, TvColor color)
    {
        float y = DeckAt(x, z);
        var b = new TvShapeBuilder(random);
        b.Box(-0.5f, -2.5f, -w / 2f - 0.3f, 0.5f, -0.25f, w / 2f + 0.3f, color);
        townBuiltMesh.Add(b.Done(), x, y, z, 1f, 1f, 1f, yaw);
    }

    // The light grey canopy areas of the map that no closed outline covers (2026-11-20, Anders: a passage under a
    // shopping centre was open sky). The cells of the 2D grid, in rows of 2 m cells. A canopy that touches a house is
    // a passage under the house: a deck of concrete over it from 3 m up, dark underneath. One standing alone is a roof
    // on posts.
    void CanopyAreas()
    {
        if (input.passable == null || !input.passable.sprint) return;
        bool old = Old;
        TvColor concrete = old ? TvColor.Hex("#d8cfbd") : TvColor.Hex("#b7b4ad"), post = old ? TvColor.Hex("#5b3a26") : TvColor.Hex("#3c3f42"),
            roof = old ? TvColor.Hex("#b4663f") : TvColor.Hex("#6d7476");
        // Wider than the piece, so a passage reaching into the next piece is the same passage (look, height) in both
        foreach (List<(float x, float z)> straight in CanopyRings(input.passable, input.centerE, input.centerN, R + 40))
        {
            float mx = 0f, mz = 0f;
            foreach (var pt in straight) { mx += pt.x; mz += pt.z; }
            mx /= straight.Count; mz /= straight.Count;
            if (!Inside(mx, mz, 0f) || InsideCanopy(mx, mz)) continue;
            if (input.town != null && input.town.IsDeck(straight, input.centerE, input.centerN)) continue;
            CanopyRoof(straight, roof, concrete, post, false);
        }
    }

    // The outlines of the canopy cells' pieces within reach of a point, in metres from it
    public static List<List<(float x, float z)>> CanopyRings(TvPassable passable, double atE, double atN, double reach)
    {
        var rings = new List<List<(float x, float z)>>();
        var cells = new List<(int i, int j, double e, double n)>();
        passable.CanopyCells(atE - reach, atN - reach, atE + reach, atN + reach, cells);
        if (cells.Count == 0) return rings;
        float size = (float)passable.CellSize;
        var at = new Dictionary<long, int>();
        long Key(int i, int j) => (long)i * 100000 + j;
        for (int k = 0; k < cells.Count; k++) at[Key(cells[k].i, cells[k].j)] = k;
        var comp = new int[cells.Count];
        for (int k = 0; k < comp.Length; k++) comp[k] = -1;
        int comps = 0;
        var stack = new Stack<int>();
        for (int k = 0; k < cells.Count; k++)
        {
            if (comp[k] >= 0) continue;
            comp[k] = comps;
            stack.Push(k);
            while (stack.Count > 0)
            {
                var c = cells[stack.Pop()];
                foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    if (at.TryGetValue(Key(c.i + di, c.j + dj), out int q) && comp[q] < 0) { comp[q] = comps; stack.Push(q); }
            }
            comps++;
        }
        // Each piece of canopy: its outline round the outside of its cells, straightened (2026-12-03, Anders: the roof
        // came out as rows of 2 m cells at different heights; a canopy has straight edges)
        var members = new List<int>[comps];
        for (int k = 0; k < cells.Count; k++) (members[comp[k]] ?? (members[comp[k]] = new List<int>())).Add(k);
        for (int q = 0; q < comps; q++)
        {
            if (members[q] == null || members[q].Count < 2) continue;
            // The cells' outside edges, turning left round the piece, end to end into loops
            var next = new Dictionary<long, long>();
            long V(int i, int j) => (long)i * 100003 + j;
            foreach (int k in members[q])
            {
                // (row i along n, column j along e; corner (x, y) = (column, row)): edges with the cell on their left
                int i = cells[k].i, j = cells[k].j;
                if (!at.ContainsKey(Key(i - 1, j))) next[V(j, i)] = V(j + 1, i);
                if (!at.ContainsKey(Key(i, j + 1))) next[V(j + 1, i)] = V(j + 1, i + 1);
                if (!at.ContainsKey(Key(i + 1, j))) next[V(j + 1, i + 1)] = V(j, i + 1);
                if (!at.ContainsKey(Key(i, j - 1))) next[V(j, i + 1)] = V(j, i);
            }
            var first = cells[members[q][0]];
            double e0 = first.e - first.j * size - size / 2.0, n0 = first.n - first.i * size - size / 2.0;
            List<(float x, float z)> best = null;
            float bestArea = 0f;
            var seen = new HashSet<long>();
            foreach (long startV in next.Keys)
            {
                if (seen.Contains(startV)) continue;
                var loop = new List<(float x, float z)>();
                long v = startV;
                int guard = 0;
                while (seen.Add(v) && guard++ < 20000)
                {
                    int vi = (int)Math.Floor(v / 100003.0), vj = (int)(v - (long)vi * 100003);
                    loop.Add(((float)(e0 + vi * size - atE), (float)(n0 + vj * size - atN)));
                    if (!next.TryGetValue(v, out v)) break;
                }
                if (loop.Count < 4) continue;
                float ar = 0f;
                for (int i = 0; i < loop.Count; i++) { var pa = loop[i]; var pb = loop[(i + 1) % loop.Count]; ar += pa.x * pb.z - pb.x * pa.z; }
                if (ar / 2f > bestArea) { bestArea = ar / 2f; best = loop; }
            }
            if (best == null) continue;
            best.Add(best[0]);
            var straight = StraightenLoop(best, size * 0.9f);
            if (straight.Count < 4) continue;
            straight.RemoveAt(straight.Count - 1);
            rings.Add(straight);
        }
        return rings;
    }

    // A canopy's roof on its outline (straight edges, as the map draws it): about 3 m over the ground under it, flat
    // where the ground is, along the slope where the ground slopes, never far up in the air (2026-12-03, Anders: some
    // roofs were very high). Against a house it hangs from the house; standing free it rests on posts along its edges.
    // passage: a passage under a house (a deck of concrete, no posts)
    void CanopyRoof(List<(float x, float z)> poly, TvColor roof, TvColor concrete, TvColor post, bool passage, bool posts = true)
    {
        int n = poly.Count;
        if (n < 3) return;
        float ar = 0f;
        for (int i = 0; i < n; i++) { var a = poly[i]; var b = poly[(i + 1) % n]; ar += a.x * b.z - b.x * a.z; }
        if (Math.Abs(ar) / 2f < 1.5f) return;
        if (ar < 0f) { poly = new List<(float x, float z)>(poly); poly.Reverse(); }
        // The ground under it: the corners, and every metre inside
        float lx = float.MaxValue, lz = float.MaxValue, hx = float.MinValue, hz = float.MinValue;
        foreach (var pt in poly) { lx = Math.Min(lx, pt.x); lz = Math.Min(lz, pt.z); hx = Math.Max(hx, pt.x); hz = Math.Max(hz, pt.z); }
        if (hx - lx > 120f || hz - lz > 120f) return;
        var samples = new List<(float x, float z, float y)>();
        foreach (var pt in poly) samples.Add((pt.x, pt.z, H(pt.x, pt.z)));
        for (float x = lx + 0.5f; x < hx; x += 1f)
            for (float z = lz + 0.5f; z < hz; z += 1f)
                if (PointIn(poly, x, z)) samples.Add((x, z, H(x, z)));
        // A plane through the ground (least squares), the roof 3 m above it, then lifted where the ground under it
        // stands higher than the plane, so there is 2.4 m of room everywhere
        double sx = 0, sz = 0, sy = 0, sxx = 0, szz = 0, sxz = 0, sxy = 0, szy = 0;
        float cx = (lx + hx) / 2f, cz = (lz + hz) / 2f, lo = float.MaxValue, hi = float.MinValue;
        foreach (var sm in samples)
        {
            double x = sm.x - cx, z = sm.z - cz;
            sx += x; sz += z; sy += sm.y; sxx += x * x; szz += z * z; sxz += x * z; sxy += x * sm.y; szy += z * sm.y;
            lo = Math.Min(lo, sm.y); hi = Math.Max(hi, sm.y);
        }
        int count = samples.Count;
        float gx = 0f, gz = 0f, g0 = (float)(sy / count);
        if (hi - lo > 1f)
        {
            // Solve the 3x3 normal equations (centred, so the mean is the constant)
            double mxx = sxx - sx * sx / count, mzz = szz - sz * sz / count, mxz = sxz - sx * sz / count;
            double mxy = sxy - sx * sy / count, mzy = szy - sz * sy / count, det = mxx * mzz - mxz * mxz;
            if (Math.Abs(det) > 1e-6)
            {
                gx = (float)((mxy * mzz - mzy * mxz) / det);
                gz = (float)((mzy * mxx - mxy * mxz) / det);
                g0 = (float)((sy - gx * sx - gz * sz) / count);
            }
            // A roof sloping more than 1 in 6 looks wrong: steeper ground gets a flat roof over its middle instead
            float steep = (float)Math.Sqrt(gx * gx + gz * gz);
            if (steep > 0.17f) { gx *= 0.17f / steep; gz *= 0.17f / steep; g0 = (float)((sy - gx * sx - gz * sz) / count); }
        }
        float Plane(float x, float z) => g0 + gx * (x - cx) + gz * (z - cz);
        float lift = 3.0f;
        foreach (var sm in samples) lift = Math.Max(lift, sm.y - Plane(sm.x, sm.z) + 2.4f);
        lift = Math.Min(lift, 4.5f);
        float Roof(float x, float z) => Plane(x, z) + lift;
        float thick = passage ? 0.45f : 0.2f;
        TvColor top = passage ? concrete : roof, under = passage ? TvColor.Hex("#8d8a84") : TvColor.Hex("#a08f76");
        TvMesh m = townBuiltMesh;
        // (underneath: a ceiling of planks, or bare concrete under a passage; it was all but black, 2026-12-23)
        foreach (var (a, b, c) in EarClip(poly))
        {
            PaintOn(passage ? TvTownAtlas.Concrete : TvTownAtlas.SeamMetal);
            Tri(m, a.x, Roof(a.x, a.z) + thick, a.z, b.x, Roof(b.x, b.z) + thick, b.z, c.x, Roof(c.x, c.z) + thick, c.z, 0f, 1f, 0f, top);
            PaintOn(passage ? TvTownAtlas.Concrete : TvTownAtlas.Planks);
            Tri(m, a.x, Roof(a.x, a.z), a.z, b.x, Roof(b.x, b.z), b.z, c.x, Roof(c.x, c.z), c.z, 0f, -1f, 0f, under);
            PaintOff();
        }
        for (int i = 0; i < n; i++)
        {
            var a = poly[i]; var b = poly[(i + 1) % n];
            float dx = b.x - a.x, dz = b.z - a.z, len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.05f) continue;
            float nx = dz / len, nz = -dx / len;   // outward (the outline turns left)
            float ya = Roof(a.x, a.z), yb = Roof(b.x, b.z);
            Face(m, a.x, ya, a.z, b.x, yb, b.z, b.x, yb + thick, b.z, a.x, ya + thick, a.z, nx, 0f, nz, top.Shade(0.85f));
            if (passage || !posts) continue;
            // Posts along an edge that stands free (no house just outside it), at its ends and about every 4 m
            float ox = (a.x + b.x) / 2f + nx * 0.9f, oz = (a.z + b.z) / 2f + nz * 0.9f;
            if (Base(CellAt(ox, oz)) == WorldCell.Building) continue;
            int steps = Math.Max(1, (int)Math.Round(len / 4f));
            for (int k = 0; k < steps; k++)
            {
                float t = (float)k / steps;
                float px = a.x + dx * t - nx * 0.15f + dx / len * (k == 0 ? 0.15f : 0f), pz = a.z + dz * t - nz * 0.15f + dz / len * (k == 0 ? 0.15f : 0f);
                if (!Inside(px, pz, 0f) && !Inside((a.x + b.x) / 2f, (a.z + b.z) / 2f, 0f)) continue;
                if (Base(CellAt(px, pz)) == WorldCell.Building) continue;
                float gy = H(px, pz);
                if (OnSolidStairs(px, pz, 0.15f)) continue;
                // Over a tunnel the post stands on its roof, where the canopy is, not down in the way through it
                bool onRoof = false;
                TunnelPlan below = InTunnel(px, pz, 0.6f);
                if (below != null)
                {
                    float deck = StreetTop(below, px, pz);
                    if (deck > gy + 1f && Roof(px, pz) - deck > 1.5f) { gy = deck; onRoof = true; }
                }
                var pb = new TvShapeBuilder(random);
                pb.Box(-0.08f, onRoof ? -0.05f : -0.3f, -0.08f, 0.08f, Roof(px, pz) - gy, 0.08f, post);
                m.Add(pb.Done(), px, gy, pz, 1f, 1f, 1f, 0f);
                // (a solid is taken to stand on the ground, so up there it stopped nobody: a block knows its height)
                if (onRoof && !input.chunkDetail) world.AddBlock(px - 0.08f, pz, px + 0.08f, pz, 0.15f, gy, gy, Roof(px, pz), Roof(px, pz));
                world.solids.Add(new TvSolid { x = px, z = pz, r = 0.15f, walled = onRoof });
            }
        }
    }

    // A canopy: a roof on posts, or, between houses, the house over a passage
    void Canopy(float[] c)
    {
        var pts = new List<(float x, float z)>();
        for (int i = 0; i + 1 < c.Length; i += 2) pts.Add((c[i], c[i + 1]));
        float mx = 0f, mz = 0f;
        foreach (var p in pts) { mx += p.x; mz += p.z; }
        mx /= pts.Count; mz /= pts.Count;
        if (!Inside(mx, mz, 0f)) return;
        // The rectangle along the outline's long side
        float sxx = 0f, szz = 0f, sxz = 0f;
        foreach (var p in pts) { float dx = p.x - mx, dz = p.z - mz; sxx += dx * dx; szz += dz * dz; sxz += dx * dz; }
        float angle = 0.5f * (float)Math.Atan2(2f * sxz, sxx - szz), ux = (float)Math.Cos(angle), uz = (float)Math.Sin(angle);
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        foreach (var p in pts)
        {
            float dx = p.x - mx, dz = p.z - mz, u = dx * ux + dz * uz, v = -dx * uz + dz * ux;
            u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
        }
        float len = u1 - u0, wid = v1 - v0;
        if (len < 1f || wid < 1f || len > 80f || wid > 80f) return;
        float cx = mx + ux * (u0 + u1) / 2f - uz * (v0 + v1) / 2f, cz = mz + uz * (u0 + u1) / 2f + ux * (v0 + v1) / 2f;
        float lowest = float.MaxValue, highest = float.MinValue;
        foreach (var p in pts) { float h = H(p.x, p.z); lowest = Math.Min(lowest, h); highest = Math.Max(highest, h); }
        // The ground under it, not only at its corners (a long one on a slope)
        for (float su = -0.5f; su <= 0.5f; su += 0.125f)
            for (float sv = -0.4f; sv <= 0.4f; sv += 0.4f)
            {
                float h = H(cx + ux * su * (u1 - u0) - uz * sv * (v1 - v0), cz + uz * su * (u1 - u0) + ux * sv * (v1 - v0));
                lowest = Math.Min(lowest, h);
                highest = Math.Max(highest, h);
            }
        // Room to run under the roof everywhere (2026-11-23, Anders: a long bicycle shelter's roof was below head height)
        float roofAt = Math.Max(2.9f, highest - lowest + 2.6f);
        // Houses on two sides: a passage under a house
        int houses = 0, along0 = 0, across0 = 0;
        foreach (float s in new[] { -1f, 1f })
        {
            float x = cx - uz * s * (wid / 2f + 1.5f), z = cz + ux * s * (wid / 2f + 1.5f);
            float x2 = cx + ux * s * (len / 2f + 1.5f), z2 = cz + uz * s * (len / 2f + 1.5f);
            if (Base(CellAt(x, z)) == WorldCell.Building) { houses++; across0++; }
            if (Base(CellAt(x2, z2)) == WorldCell.Building) { houses++; along0++; }
        }
        var b = new TvShapeBuilder(random);
        float hl = len / 2f, hw = wid / 2f;
        int look = (int)(TvRandom.Hash((int)Math.Floor(MapE(cx)), (int)Math.Floor(MapN(cz))) * 97f);
        // A roof in the corner of a house (a wall behind it and one beside it) is a roof over an entrance, hung on the
        // walls; only between two houses facing each other is there a passage (2026-12-23: a green box hung on a wall)
        if (houses >= 2 && along0 < 2 && across0 < 2)
        {
            var porch = new List<(float x, float z)>(pts);
            if (porch.Count > 3 && Math.Abs(porch[0].x - porch[porch.Count - 1].x) < 0.6f && Math.Abs(porch[0].z - porch[porch.Count - 1].z) < 0.6f)
                porch.RemoveAt(porch.Count - 1);
            CanopyRoof(porch, Old ? TvColor.Hex("#b4663f") : TvColor.Hex("#6d7476"), TvColor.Hex("#b7b4ad"), Zinc, false, false);
            return;
        }
        if (houses >= 2)
        {
            TvColor wall = Old ? TvColor.Hex("#ece6d6") : TvCityShapes.Facades[look % TvCityShapes.Facades.Length];
            float top = Old ? 6.2f : 7.1f;
            // Walls with windows as on the houses beside it, a ceiling of planks over the passage and a tiled or sheet
            // metal roof sloping both ways (2026-12-23; it was a box in one colour)
            TvMesh pm = townBuiltMesh;
            float y0 = lowest + 3.0f, y1 = lowest + top;
            (float x, float z) At(float u, float v) => (cx + ux * u - uz * v, cz + uz * u + ux * v);
            var corner = new[] { At(-hl, -hw), At(hl, -hw), At(hl, hw), At(-hl, hw) };
            int skin = Old ? TvTownAtlas.Plaster : look % 3 == 0 ? TvTownAtlas.Boards : TvTownAtlas.Plaster;
            for (int k = 0; k < 4; k++)
            {
                var p0 = corner[k]; var p1 = corner[(k + 1) % 4];
                float dx = p1.x - p0.x, dz = p1.z - p0.z, wl = (float)Math.Sqrt(dx * dx + dz * dz);
                var w = new Wall { ux = dx / wl, uz = dz / wl, nx = dz / wl, nz = -dx / wl, len = wl };
                w.sg = new HouseSeg { ax = p0.x, az = p0.z, bx = p1.x, bz = p1.z };
                int count = Math.Max(1, (int)(wl / 2.4f));
                if (wl >= 1.8f)
                    Panel(pm, w, 0f, wl, y0, y1, 0f, wall, TvTownAtlas.Panel(skin, Old ? TvTownAtlas.OldWindow : TvTownAtlas.TownWindow, Old ? TvTownAtlas.Brown : TvTownAtlas.White, look & 15),
                          TvTownAtlas.Measure(wl / count, y1 - y0), 0f, count, 0f, 1f);
                else { PaintOn(skin); WallQuad(pm, p0.x, p0.z, p1.x, p1.z, w.nx, w.nz, y0, y1, wall); PaintOff(); }
                Ledge(pm, w, 0f, wl, y0 - 0.06f, y0 + 0.12f, 0.04f, wall.Lerp(new TvColor(255, 255, 255), 0.4f));
            }
            PaintOn(TvTownAtlas.Planks);
            Face(pm, corner[0].x, y0, corner[0].z, corner[1].x, y0, corner[1].z, corner[2].x, y0, corner[2].z, corner[3].x, y0, corner[3].z, 0f, -1f, 0f, TvColor.Hex("#a08f76"));
            // The roof: its ridge along the longer way, its ends closed with wall
            bool along = len >= wid;
            float half = along ? hw : hl, run = along ? hl : hw, rise = half * (Old ? 0.4f : 0.6f), eave = 0.25f, drop = rise / half * eave;
            (float x, float z) R(float r, float q) => along ? At(r, q) : At(q, r);
            TvColor tile = Old ? TvColor.Hex("#b85a3a") : look % 2 == 0 ? TvColor.Hex("#a4553c") : TvColor.Hex("#5a5e60");
            foreach (float q in new[] { -1f, 1f })
            {
                var e0 = R(-run, q * (half + eave)); var e1 = R(run, q * (half + eave)); var r0 = R(-run, 0f); var r1 = R(run, 0f);
                var o0 = R(0f, q); var c0 = R(0f, 0f);
                float slope = rise / half, nl = (float)Math.Sqrt(1f + slope * slope), nx = (o0.x - c0.x) * slope / nl, nz = (o0.z - c0.z) * slope / nl;
                PaintOn(Old ? TvTownAtlas.BarrelTiles : look % 2 == 0 ? TvTownAtlas.Pantiles : TvTownAtlas.SeamMetal);
                Face(pm, e0.x, y1 - drop, e0.z, e1.x, y1 - drop, e1.z, r1.x, y1 + rise, r1.z, r0.x, y1 + rise, r0.z, nx, 1f / nl, nz, tile);
                PaintOff();
                Face(pm, e0.x, y1 - drop - 0.04f, e0.z, e1.x, y1 - drop - 0.04f, e1.z, r1.x, y1 + rise - 0.04f, r1.z, r0.x, y1 + rise - 0.04f, r0.z, -nx, -1f / nl, -nz, tile.Shade(0.6f));
                // the end wall under the ridge
                var g0 = R(q * run, -half); var g1 = R(q * run, half); var g2 = R(q * run, 0f); var i0 = R(0f, 0f);
                float ex = g2.x - i0.x, ez = g2.z - i0.z, el = (float)Math.Sqrt(ex * ex + ez * ez);
                PaintOn(skin);
                Tri(pm, g0.x, y1, g0.z, g1.x, y1, g1.z, g2.x, y1 + rise, g2.z, ex / el, 0f, ez / el, wall);
                PaintOff();
            }
            // With the bridges, not the houses: the houses near the runner are swapped for the full ones of the
            // detail build, which has no canopies, so the house over the passage went with them (2026-11-20)
            return;
        }
        TvColor post = Old ? TvColor.Hex("#5b3a26") : TvColor.Hex("#3c3f42"), roof = Old ? TvColor.Hex("#b4663f") : TvColor.Hex("#6d7476");
        // The roof on the map's own outline, not the rectangle round it (2026-12-03, Anders: straight edges as drawn)
        var outline = new List<(float x, float z)>(pts);
        if (outline.Count > 3 && Math.Abs(outline[0].x - outline[outline.Count - 1].x) < 0.6f && Math.Abs(outline[0].z - outline[outline.Count - 1].z) < 0.6f)
            outline.RemoveAt(outline.Count - 1);
        CanopyRoof(outline, roof, TvColor.Hex("#b7b4ad"), post, false);
        // A canopy standing alone on the paving is most often a bicycle shelter (2026-11-20, Anders): a row of bikes
        // under it along its back
        if (len >= 2.5f && wid >= 1.6f)
        {
            int look2 = look;
            for (float u = -hl + 0.5f; u <= hl - 0.4f; u += 0.75f)
            {
                look2 = look2 * 7 + 3;
                if (TvRandom.Hash((int)Math.Floor((cx + ox) * 3f + u * 5f), (int)Math.Floor((cz + oz) * 3f)) < 0.25f) continue;   // a gap now and then
                float v = -hw + 0.95f, x = cx + ux * u - uz * v, z = cz + uz * u + ux * v;
                TownThing(Shape(Thing.Bike, Math.Abs(look2) % 8, input.town.style), x, H(x, z), z, 1f, 1f, 1f, -angle);
            }
        }
    }

    // ---- Keeping it: the paved ground as a mesh of its own (asphalt or cobble grain), and the town's meshes ----

    // A new corner in "into": the ground corners a and b mixed by t (position and normal), coloured as corner "colour"
    static int CopyVertex(TvMesh from, int a, TvMesh into, int b, int colour, float t)
    {
        List<float> p = from.positions, n = from.normals;
        float x = p[a * 3] + (p[b * 3] - p[a * 3]) * t, y = p[a * 3 + 1] + (p[b * 3 + 1] - p[a * 3 + 1]) * t, z = p[a * 3 + 2] + (p[b * 3 + 2] - p[a * 3 + 2]) * t;
        float nx = n[a * 3] + (n[b * 3] - n[a * 3]) * t, ny = n[a * 3 + 1] + (n[b * 3 + 1] - n[a * 3 + 1]) * t, nz = n[a * 3 + 2] + (n[b * 3 + 2] - n[a * 3 + 2]) * t;
        float nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (nl < 1e-5f) { nx = 0f; ny = 1f; nz = 0f; nl = 1f; }
        var c = new TvColor(from.colors[colour * 3], from.colors[colour * 3 + 1], from.colors[colour * 3 + 2]);
        return into.Vertex(x, y, z, nx / nl, ny / nl, nz / nl, c);
    }

    public const float PavementReach = 8f;

    // How far each corner of the paving is from the nearest house wall, 0 (at the wall) to 1 (8 m or more), in the
    // corner's alpha: the shader (TvVertexLit _Paving) lays the pavement, its kerb and the gutter by it
    void HouseDistances()
    {
        const float Walk = 1.6f, Lane = 5.6f;      // (under the shader's own pavement width, 1.9 m)
        float ToWall(in HouseSeg w, float x, float z, out float dx, out float dz)
        {
            float ex = w.bx - w.ax, ez = w.bz - w.az, l2 = ex * ex + ez * ez;
            float t = l2 < 1e-6f ? 0f : Math.Max(0f, Math.Min(1f, ((x - w.ax) * ex + (z - w.az) * ez) / l2));
            dx = w.ax + ex * t - x; dz = w.az + ez * t - z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
        const float Cell = 8f;
        var near = new Dictionary<long, List<int>>();
        long Key(int i, int j) => ((long)i << 32) ^ (uint)j;
        for (int s = 0; s < streetWalls.Count; s++)
        {
            HouseSeg w = streetWalls[s];
            int i0 = (int)Math.Floor(Math.Min(w.ax, w.bx) / Cell) - 1, i1 = (int)Math.Floor(Math.Max(w.ax, w.bx) / Cell) + 1;
            int j0 = (int)Math.Floor(Math.Min(w.az, w.bz) / Cell) - 1, j1 = (int)Math.Floor(Math.Max(w.az, w.bz) / Cell) + 1;
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    if (!near.TryGetValue(Key(i, j), out var list)) near[Key(i, j)] = list = new List<int>();
                    list.Add(s);
                }
        }
        int count = pavedMesh.VertexCount;
        var ranks = new List<float>(count);
        for (int v = 0; v < count; v++)
        {
            float x = pavedMesh.positions[v * 3], z = pavedMesh.positions[v * 3 + 2], best = PavementReach, toX = 0f, toZ = 0f;
            if (near.TryGetValue(Key((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var list))
            {
                foreach (int s in list)
                {
                    float d = ToWall(streetWalls[s], x, z, out float dx, out float dz);
                    if (d < best) { best = d; toX = dx; toZ = dz; }
                }
                // A lane between two houses is paved right across: the kerbs of its two pavements ran into each other down
                // its middle in a zigzag (2026-12-23)
                if (best > Walk && best < Lane / 2f)
                    foreach (int s in list)
                    {
                        float d = ToWall(streetWalls[s], x, z, out float dx, out float dz);
                        if (d + best < Lane && dx * toX + dz * toZ < -0.6f * d * best) { best = Walk; break; }
                    }
            }
            ranks.Add(best / PavementReach);
        }
        pavedMesh.ranks = ranks;
    }

    void KeepTown()
    {
        if (pavedCorner != null && groundMesh != null)
        {
            pavedMesh = new TvMesh { name = "Ground paved", castShadows = false, group = TvMesh.Near };
            var map = new int[groundMesh.VertexCount];
            for (int i = 0; i < map.Length; i++) map[i] = -1;
            var kept = new List<int>(groundMesh.triangles.Count);
            var t = groundMesh.triangles;
            // A corner made by a cut along the map's lines (CutSteps) has its level kept beside it
            float Lv(int v) => v >= N * N ? (cutLevel != null && cutLevel.TryGetValue(v, out float l) ? l : -1f)
                : paveLevel != null ? paveLevel[v] : (pavedCorner[v] ? 1f : -1f);
            int PavedVertex(int v)
            {
                if (map[v] < 0) map[v] = CopyVertex(groundMesh, v, pavedMesh, v, v, 0f);
                return map[v];
            }
            // Each triangle whole on one side, or cut where the level is 0: the part inside the paving to the paved
            // mesh, the rest stays ground. A new corner on the cut takes the colour of the side it is drawn with.
            var poly = new List<(int v, int a, int b, float t)>(5);
            for (int q = 0; q + 2 < t.Count; q += 3)
            {
                int v0 = t[q], v1 = t[q + 1], v2 = t[q + 2];
                float l0 = Lv(v0), l1 = Lv(v1), l2 = Lv(v2);
                bool p0 = l0 >= 0f, p1 = l1 >= 0f, p2 = l2 >= 0f;
                if (!p0 && !p1 && !p2) { kept.Add(v0); kept.Add(v1); kept.Add(v2); continue; }
                if (p0 && p1 && p2)
                {
                    pavedMesh.triangles.Add(PavedVertex(v0)); pavedMesh.triangles.Add(PavedVertex(v1)); pavedMesh.triangles.Add(PavedVertex(v2));
                    continue;
                }
                int[] vs = { v0, v1, v2 };
                float[] ls = { l0, l1, l2 };
                for (int side = 0; side < 2; side++)
                {
                    bool wantPaved = side == 0;
                    poly.Clear();
                    for (int e = 0; e < 3; e++)
                    {
                        int a = vs[e], b = vs[(e + 1) % 3];
                        float la = ls[e], lb = ls[(e + 1) % 3];
                        if ((la >= 0f) == wantPaved) poly.Add((a, a, a, 0f));
                        if ((la >= 0f) != (lb >= 0f))
                        {
                            float tt = la / (la - lb);
                            poly.Add((-1, a, b, Math.Max(0.02f, Math.Min(0.98f, tt))));
                        }
                    }
                    if (poly.Count < 3) continue;
                    TvMesh into = wantPaved ? pavedMesh : groundMesh;
                    var ids = new int[poly.Count];
                    for (int m = 0; m < poly.Count; m++)
                    {
                        var (v, a, b, tt) = poly[m];
                        if (v >= 0) ids[m] = wantPaved ? PavedVertex(v) : v;
                        else
                        {
                            // The colour from the end on this side
                            int own = ((Lv(a) >= 0f) == wantPaved) ? a : b;
                            ids[m] = CopyVertex(groundMesh, a, into, b, own, tt);
                        }
                    }
                    var list = wantPaved ? pavedMesh.triangles : kept;
                    for (int m = 1; m + 1 < ids.Length; m++) { list.Add(ids[0]); list.Add(ids[m]); list.Add(ids[m + 1]); }
                }
            }
            groundMesh.triangles.Clear();
            groundMesh.triangles.AddRange(kept);
            for (int q = 0; q + 2 < roofTops.Count; q += 3)
            {
                var a = roofTops[q]; var b = roofTops[q + 1]; var c = roofTops[q + 2];
                float ux = b.x - a.x, uy = b.y - a.y, uz = b.z - a.z, vx = c.x - a.x, vy = c.y - a.y, vz = c.z - a.z;
                float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, nl = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nl < 1e-6f) continue;
                // (as the ground's triangles turn: seen from above)
                if (ny < 0f) { (b, c) = (c, b); nl = -nl; }
                int Corner((float x, float y, float z) v)
                {
                    float f2 = TvRandom.Noise((v.x + ox) * 0.9f, (v.z + oz) * 0.9f);
                    return pavedMesh.Vertex(v.x, v.y, v.z, nx / nl, ny / nl, nz / nl, TownPaved(v.x + ox, v.z + oz).Shade(0.95f + f2 * 0.08f).Shade(0.95f + f2 * 0.06f));
                }
                int i0 = Corner(a), i1 = Corner(b), i2 = Corner(c);
                pavedMesh.triangles.Add(i0); pavedMesh.triangles.Add(i1); pavedMesh.triangles.Add(i2);
            }
            if (input.town != null || input.suburbs != null) HouseDistances();
            Keep(pavedMesh);
        }
        if (townMesh != null)
        {
            Keep(townMesh);
            Keep(townFarMesh);
            Keep(townThingMesh);
            Keep(townBuiltMesh);
            HedgeEndsDone();
            Keep(yardMesh);
            if (chunk) { Keep(yardNear); Keep(yardFar); }
        }
        // A forest piece without any houses: its bridges alone (2026-12-28: they were built and never drawn)
        else Keep(townBuiltMesh);
    }
}
