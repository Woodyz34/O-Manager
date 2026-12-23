using System;
using System.Collections.Generic;
using MapImport;

// A covered passage drawn by its mouths, with a ramp up over it (2026-12-03, Anders on Ängaryd Sprint: the ramp up to
// a deck over a road dragged the whole yard up to the ramp's height; the tunnel became a hole in the ground and the
// stairs down to the road under the deck went up). The rules Anders chose:
//  - the ground keeps the map's heights; the ramp is a thing of its own, built up between its two walls, evenly from
//    its foot to the deck; nothing round it is lifted;
//  - the two levels are 3 m apart: the ramp's top 3 m over the land where the passage is; the way under it is dug
//    down as far as stairs down to it say (a flight takes at most one contour interval), else it stays at the land;
//  - the passage is open only at its tagged mouths (TvTown.Deck), straight through from one to the other;
//  - out of a mouth the way under rises back to the land: level up to the stairs in a closed yard (the stairs take the
//    height), else evenly along the open ground (about 1 in 9);
//  - walls hold every drop (the deck's faces beside the mouths too), with a railing on top where the drop is a metre
//    or more.
// All from the map alone, in the map's own whole metres, so every piece of the run-yourself world agrees.
public partial class TvWorldBuilder
{
    const float LevelStep = 3f;         // the upper level over the land (Anders: "en tunnel ska vara 3 meter")
    const int DigReach = 40;            // how far out from the passage the way under is worked out

    class DeckPlan
    {
        public TvTown.Deck d;
        public float[] hull, ramp;          // the covered part and the ramp, in the piece's metres (rings)
        public float footX, footZ, topX, topZ;
        public float land, floor, top, footLand;
        public int x0, z0, w;               // the way under: its grid (whole metres, the piece's)
        public float[] level;               // the way under at each corner (NaN: not dug)
        public bool ramped;
        public List<float[]> wedges;      // the corners between the deck and its ramp's top (InWedge)

        public float RampShare(float x, float z)
        {
            float dx = topX - footX, dz = topZ - footZ, l2 = dx * dx + dz * dz;
            if (l2 < 1e-4f) return 1f;
            return Math.Max(0f, Math.Min(1f, ((x - footX) * dx + (z - footZ) * dz) / l2));
        }

        public float LevelAt(float x, float z)
        {
            int i = (int)Math.Round(x) - x0, j = (int)Math.Round(z) - z0;
            if (level == null || i < 0 || j < 0 || i >= w || j >= w) return float.NaN;
            return level[j * w + i];
        }
    }

    // The deck (TvTown.Deck) whose passage a tunnel line is
    DeckPlan DeckOf(TunnelPlan p)
    {
        if (input.town == null || input.town.decks.Count == 0) return null;
        float cx = (float)input.centerE, cz = (float)input.centerN;
        foreach (TvTown.Deck d in input.town.decks)
        {
            if (Math.Abs(d.ax - cx - p.ax) > 0.05f || Math.Abs(d.az - cz - p.az) > 0.05f) continue;
            var dp = new DeckPlan { d = d };
            dp.hull = Local(d.hull);
            if (d.rampA != null)
            {
                var ring = new float[d.rampA.Length + d.rampB.Length];
                Array.Copy(d.rampA, ring, d.rampA.Length);
                for (int i = 0; i + 1 < d.rampB.Length; i += 2)
                {
                    ring[d.rampA.Length + i] = d.rampB[d.rampB.Length - 2 - i];
                    ring[d.rampA.Length + i + 1] = d.rampB[d.rampB.Length - 1 - i];
                }
                dp.ramp = Local(ring);
                dp.footX = d.footX - cx; dp.footZ = d.footZ - cz; dp.topX = d.topX - cx; dp.topZ = d.topZ - cz;
                dp.ramped = true;
            }
            return dp;
        }
        return null;
    }

    float[] Local(float[] xy)
    {
        var c = new float[xy.Length];
        for (int i = 0; i + 1 < xy.Length; i += 2)
        {
            c[i] = (float)(xy[i] - input.centerE);
            c[i + 1] = (float)(xy[i + 1] - input.centerN);
        }
        return c;
    }

    // The deck's faces beside its mouths: concrete walls from the way under up past the deck's top, with a railing
    // (TownStructures). Their own heights, not the ground's on each side (the ground there is cut along them, DeckSteps).
    void DeckStructures(TunnelPlan p, TvColor concrete)
    {
        DeckPlan dp = p.deck;
        TvColor steel = TvColor.Hex("#2a2b2d");
        foreach (float[] f in dp.d.faces)
        {
            float[] c = Local(f);
            float dx = c[2] - c[0], dz = c[3] - c[1], len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.3f) continue;
            if (!Inside((c[0] + c[2]) / 2f, (c[1] + c[3]) / 2f, 0f)) continue;
            dx /= len; dz /= len;
            float yaw = (float)Math.Atan2(-dz, dx), mx = (c[0] + c[2]) / 2f, mz = (c[1] + c[3]) / 2f;
            float foot = dp.floor - 0.4f, top = dp.top + 0.35f;
            var b = new TvShapeBuilder(random);
            // A little past each end, into the walls it meets: no slit of sky at the corners (2026-12-04)
            b.Box(-len / 2f - 0.25f, 0f, -0.25f, len / 2f + 0.25f, top - foot, 0.25f, concrete);
            world.AddBlock(c[0] - dx * 0.25f, c[1] - dz * 0.25f, c[2] + dx * 0.25f, c[3] + dz * 0.25f, 0.25f, foot, foot, top + 1.1f, top + 1.1f);
            b.Box(-len / 2f - 0.3f, top - foot, -0.32f, len / 2f + 0.3f, top - foot + 0.12f, 0.32f, concrete.Shade(0.9f));
            townBuiltMesh.Add(b.Done(), mx, foot, mz, 1f, 1f, 1f, yaw);
            int posts = Math.Max(1, (int)Math.Round(len / 1.5f));
            for (int i = 0; i <= posts; i++)
            {
                float t = (float)i / posts - 0.5f, x = mx + dx * len * t, z = mz + dz * len * t;
                Bar(thingMesh, x, top + 0.1f, z, x, top + 1.1f, z, 0.035f, 0.03f, 4, steel);
            }
            foreach (float up in new[] { 0.55f, 1.08f })
                Bar(thingMesh, c[0], top + up, c[1], c[2], top + up, c[3], 0.025f, 0.025f, 4, steel);
        }
        // Over each mouth, along the deck's edge above the opening: the same low wall and railing, so the deck is
        // fenced all round (2026-12-03, Anders: no railing above the tunnel, up on the ramp)
        foreach (var (mx0, mz0, ox, oz) in new[] { (dp.d.ax, dp.d.az, dp.d.aox, dp.d.aoz), (dp.d.bx, dp.d.bz, dp.d.box, dp.d.boz) })
        {
            float mx = (float)(mx0 - input.centerE), mz = (float)(mz0 - input.centerN);
            if (!Inside(mx, mz, 0f)) continue;
            float ux = -oz, uz = ox, half = dp.d.width / 2f + 0.05f;
            float top = dp.top + 0.35f, low = dp.top - 0.6f;
            var b = new TvShapeBuilder(random);
            b.Box(-half, 0f, -0.25f, half, top - low, 0.25f, concrete);
            b.Box(-half - 0.05f, top - low, -0.32f, half + 0.05f, top - low + 0.12f, 0.32f, concrete.Shade(0.9f));
            townBuiltMesh.Add(b.Done(), mx - ox * 0.25f, low, mz - oz * 0.25f, 1f, 1f, 1f, (float)Math.Atan2(-uz, ux));
            float ax = mx - ux * half - ox * 0.25f, az = mz - uz * half - oz * 0.25f, bx = mx + ux * half - ox * 0.25f, bz = mz + uz * half - oz * 0.25f;
            world.AddBlock(ax, az, bx, bz, 0.25f, low, low, top + 1.1f, top + 1.1f);
            int posts = Math.Max(1, (int)Math.Round(half * 2f / 1.5f));
            for (int i = 0; i <= posts; i++)
            {
                float t = (float)i / posts, x = ax + (bx - ax) * t, z = az + (bz - az) * t;
                Bar(thingMesh, x, top + 0.1f, z, x, top + 1.1f, z, 0.035f, 0.03f, 4, steel);
            }
            foreach (float up in new[] { 0.55f, 1.08f })
                Bar(thingMesh, ax, top + up, az, bx, top + up, bz, 0.025f, 0.025f, 4, steel);
        }
    }

    // The levels: the land, the floor of the way under, the deck's top; the way under out of each mouth; and the stairs
    // down to it
    void DeckLevels(TunnelPlan p, List<StairPlan> plans)
    {
        DeckPlan dp = p.deck;
        float mx = p.ax + p.ux * p.len / 2f, mz = p.az + p.uz * p.len / 2f;
        dp.land = Plain(mx, mz);
        // The map's walls, fences and stairs near the passage, which the way under does not run past
        int cx = (int)Math.Round(mx), cz = (int)Math.Round(mz);
        dp.x0 = cx - DigReach; dp.z0 = cz - DigReach; dp.w = DigReach * 2 + 1;
        int n = dp.w;
        var segs = new List<float[]>();
        float bx0 = dp.x0 - 2f, bx1 = dp.x0 + n + 2f, bz0 = dp.z0 - 2f, bz1 = dp.z0 + n + 2f;
        foreach (WorldLine l in layer.lines)
        {
            if (l.xy == null || l.xy.Length < 4) continue;
            switch (l.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall: case WorldLineKind.Fence: case WorldLineKind.HighFence:
                case WorldLineKind.Hedge: case WorldLineKind.Cliff: case WorldLineKind.SmallCliff: case WorldLineKind.Barrier:
                    break;
                default:
                    continue;
            }
            if (l.maxE - input.centerE < bx0 || l.minE - input.centerE > bx1 || l.maxN - input.centerN < bz0 || l.minN - input.centerN > bz1) continue;
            float[] c = Local(l.xy);
            for (int q = 0; q + 3 < c.Length; q += 2) segs.Add(new[] { c[q], c[q + 1], c[q + 2], c[q + 3] });
        }
        foreach (float[] f in dp.d.faces)
        {
            float[] c = Local(f);
            segs.Add(new[] { c[0], c[1], c[2], c[3] });
        }
        var stairLines = new List<(StairPlan plan, float[] c, float half)>();
        foreach (StairPlan sp in plans) stairLines.Add((sp, sp.c, sp.half));
        // Corners nobody digs: houses, the deck, the ramp, the stairs
        var blocked = new bool[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = dp.x0 + i, z = dp.z0 + j;
                bool b = Base(CellAt(x, z)) == WorldCell.Building || Base(CellAt(x, z)) == WorldCell.Water
                         || TvTown.InPolygon(dp.hull, x, z) || (dp.ramp != null && TvTown.InPolygon(dp.ramp, x, z));
                if (!b)
                    foreach (var s in stairLines)
                    {
                        for (int q = 0; q + 3 < s.c.Length && !b; q += 2)
                            if (DistSeg(x, z, s.c[q], s.c[q + 1], s.c[q + 2], s.c[q + 3], out _, out _) <= s.half + 0.4f) b = true;
                        if (b) break;
                    }
                blocked[j * n + i] = b;
            }
        bool Crosses(float ax, float az, float bx, float bz)
        {
            foreach (float[] w in segs)
            {
                if (Math.Max(w[0], w[2]) < Math.Min(ax, bx) || Math.Min(w[0], w[2]) > Math.Max(ax, bx)
                    || Math.Max(w[1], w[3]) < Math.Min(az, bz) || Math.Min(w[1], w[3]) > Math.Max(az, bz)) continue;
                float d1x = bx - ax, d1z = bz - az, d2x = w[2] - w[0], d2z = w[3] - w[1];
                float den = d1x * d2z - d1z * d2x;
                if (Math.Abs(den) < 1e-6f) continue;
                float t = ((w[0] - ax) * d2z - (w[1] - az) * d2x) / den, u = ((w[0] - ax) * d1z - (w[1] - az) * d1x) / den;
                if (t >= 0f && t <= 1f && u >= 0f && u <= 1f) return true;
            }
            return false;
        }
        // Out of each mouth: how far along the ground from the mouth (Dijkstra over the corners, not past a wall)
        float[] Flood(float px, float pz, float ox, float oz, out int count, out bool open)
        {
            var dist = new float[n * n];
            for (int k = 0; k < dist.Length; k++) dist[k] = float.MaxValue;
            var queue = new SortedSet<(float d, int k)>();
            float ux = -oz, uz = ox;
            for (float o = -p.half + 0.4f; o <= p.half - 0.4f + 0.01f; o += 0.5f)
                for (float out0 = 0.6f; out0 <= 1.6f; out0 += 0.5f)
                {
                    float sx = px + ox * out0 + ux * o, sz = pz + oz * out0 + uz * o;
                    int i = (int)Math.Round(sx) - dp.x0, j = (int)Math.Round(sz) - dp.z0;
                    if (i < 0 || j < 0 || i >= n || j >= n || blocked[j * n + i]) continue;
                    float d0 = (float)Math.Sqrt((sx - px) * (sx - px) + (sz - pz) * (sz - pz));
                    if (d0 < dist[j * n + i]) { queue.Remove((dist[j * n + i], j * n + i)); dist[j * n + i] = d0; queue.Add((d0, j * n + i)); }
                }
            count = 0;
            open = false;
            while (queue.Count > 0)
            {
                var (d, k) = queue.Min;
                queue.Remove(queue.Min);
                count++;
                int i = k % n, j = k / n;
                if (i == 0 || j == 0 || i == n - 1 || j == n - 1) open = true;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        if (di == 0 && dj == 0) continue;
                        int ii = i + di, jj = j + dj;
                        if (ii < 0 || jj < 0 || ii >= n || jj >= n) continue;
                        int q = jj * n + ii;
                        if (blocked[q]) continue;
                        float nd = d + (di != 0 && dj != 0 ? 1.4142f : 1f);
                        if (nd >= dist[q]) continue;
                        if (Crosses(dp.x0 + i, dp.z0 + j, dp.x0 + ii, dp.z0 + jj)) continue;
                        if (dist[q] < float.MaxValue) queue.Remove((dist[q], q));
                        dist[q] = nd;
                        queue.Add((nd, q));
                    }
            }
            return dist;
        }
        float ex = p.ax + p.ux * p.len, ez = p.az + p.uz * p.len;
        var fields = new[]
        {
            Flood(p.ax, p.az, -p.ux, -p.uz, out int countA, out bool openA),
            Flood(ex, ez, p.ux, p.uz, out int countB, out bool openB)
        };
        bool[] yard = { !openA && countA <= 400, !openB && countB <= 400 };
        // Stairs whose end lies on the way under, not far from a mouth: they go down to it, and say how deep it is
        float interval = input.town.contourInterval > 0.5f ? input.town.contourInterval : 2.5f;
        float dig = 0f;
        var down = new List<(StairPlan plan, bool fromStart)>();
        foreach (var s in stairLines)
        {
            float[] c = s.c;
            for (int e = 0; e < 2; e++)
            {
                float sx = e == 0 ? c[0] : c[c.Length - 2], sz = e == 0 ? c[1] : c[c.Length - 1];
                float near = float.MaxValue;
                foreach (float[] f in fields)
                {
                    int r = (int)Math.Ceiling(s.half + 1.8f);
                    int ci = (int)Math.Round(sx) - dp.x0, cj = (int)Math.Round(sz) - dp.z0;
                    for (int jj = cj - r; jj <= cj + r; jj++)
                        for (int ii = ci - r; ii <= ci + r; ii++)
                        {
                            if (ii < 0 || jj < 0 || ii >= n || jj >= n) continue;
                            float fd = f[jj * n + ii];
                            if (fd == float.MaxValue) continue;
                            float gx = dp.x0 + ii - sx, gz = dp.z0 + jj - sz;
                            if (gx * gx + gz * gz > (s.half + 1.8f) * (s.half + 1.8f)) continue;
                            near = Math.Min(near, fd);
                        }
                }
                if (near > 16f) continue;
                // The other end must not be on the way under too (a flight along it)
                down.Add((s.plan, e == 0));
                dig = Math.Max(dig, Math.Min(s.plan.total * StairGrade, interval));
                break;
            }
        }
        dig = Math.Min(dig, LevelStep);
        if (dp.ramped)
        {
            dp.floor = dp.land - dig;
            dp.top = dp.land + LevelStep;
        }
        else
        {
            // No ramp: the two levels share the difference
            dp.floor = dp.land - Math.Max(dig, LevelStep / 2f);
            dp.top = dp.floor + LevelStep;
        }
        dp.footLand = dp.ramped ? Plain(dp.footX, dp.footZ) : dp.land;
        p.fa = p.fb = dp.floor;
        p.rise = dp.top - dp.floor;
        p.underHouse = false;
        p.wayA = p.wayB = null;
        // The way under out of each mouth
        dp.level = new float[n * n];
        float drop = dp.land - dp.floor, rampLen = Math.Max(8f, Math.Min(30f, drop * 9f));
        for (int k = 0; k < n * n; k++)
        {
            float best = float.NaN;
            for (int m = 0; m < 2; m++)
            {
                float d = fields[m][k];
                if (d == float.MaxValue) continue;
                float x = dp.x0 + k % n, z = dp.z0 + k / n, land = Plain(x, z);
                float v;
                if (yard[m]) v = dp.floor;
                else if (d >= rampLen) continue;
                else v = dp.floor + Math.Max(0f, land - dp.floor) * Sm(0f, rampLen, d);
                if (v >= land - 0.02f) continue;
                if (float.IsNaN(best) || v < best) best = v;
            }
            dp.level[k] = best;
        }
        // The corners of a house next to the dug way go down with it (its plinth stands on the lowest ground), so the
        // ground does not rise in a spike to the house's wall
        var grown = (float[])dp.level.Clone();
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int k = j * n + i;
                if (!float.IsNaN(dp.level[k]) || Base(CellAt(dp.x0 + i, dp.z0 + j)) != WorldCell.Building) continue;
                float best = float.NaN;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        int ii = i + di, jj = j + dj;
                        if (ii < 0 || jj < 0 || ii >= n || jj >= n) continue;
                        float v = dp.level[jj * n + ii];
                        if (!float.IsNaN(v) && (float.IsNaN(best) || v < best)) best = v;
                    }
                grown[k] = best;
            }
        dp.level = grown;
        // The stairs down to it: their low end at the floor, their top at the land
        foreach (var (sp, fromStart) in down)
        {
            float[] c = sp.c;
            sp.sign = fromStart ? 1 : -1;
            float ax = c[0], az = c[1], bx = c[c.Length - 2], bz = c[c.Length - 1];
            float adx = c[0] - c[2], adz = c[1] - c[3], al = Math.Max(0.01f, (float)Math.Sqrt(adx * adx + adz * adz));
            float bdx = c[c.Length - 2] - c[c.Length - 4], bdz = c[c.Length - 1] - c[c.Length - 3], bl = Math.Max(0.01f, (float)Math.Sqrt(bdx * bdx + bdz * bdz));
            adx /= al; adz /= al; bdx /= bl; bdz /= bl;
            bool up = sp.sign > 0;
            sp.lx = up ? ax : bx; sp.lz = up ? az : bz; sp.lux = up ? adx : bdx; sp.luz = up ? adz : bdz;
            sp.tx = up ? bx : ax; sp.tz = up ? bz : az; sp.tux = up ? bdx : adx; sp.tuz = up ? bdz : adz;
            sp.door = false;
            sp.dig = 0f;
            sp.reach = 0f;
            sp.hLow = dp.floor;
            sp.hHigh = Math.Max(dp.floor + 0.45f, Plain(sp.tx + sp.tux, sp.tz + sp.tuz));
            sp.fixedLevels = true;
        }
    }

    // The ground: the way under dug out of the mouths, the ramp built up between its walls, the deck level over the
    // covered part and the passage's floor straight through it
    void DeckHeights(TunnelPlan p)
    {
        DeckPlan dp = p.deck;
        float mx = p.ax + p.ux * p.len / 2f, mz = p.az + p.uz * p.len / 2f;
        ForNear(mx, mz, mx, mz, DigReach + 2f, (k, d, qx, qz) =>
        {
            float x = k % N - R, z = k / N - R;
            float lvl = dp.LevelAt(x, z);
            if (!float.IsNaN(lvl) && lvl < F[k]) F[k] = lvl;
            float dx = x - p.ax, dz = z - p.az, t = dx * p.ux + dz * p.uz, a = Math.Abs(-dx * p.uz + dz * p.ux);
            bool passage = t >= -0.3f && t <= p.len + 0.3f && a <= p.half + WallOff;
            if (passage)
            {
                F[k] = dp.floor;
                clear[k] = -1f;
                AsphaltAt(k, 1f);
                return;
            }
            // In front of a mouth, the way under at the floor's level for a metre and a half
            if (a <= p.half && (t < 0f ? -t : t - p.len) <= 1.5f)
            {
                F[k] = Math.Min(F[k], dp.floor);
                clear[k] = -1f;
                return;
            }
            if (TvTown.InPolygon(dp.hull, x, z) || InWedge(dp, x, z))
            {
                F[k] = dp.top;
                clear[k] = -1f;
                AsphaltAt(k, 1f);
                return;
            }
            // The ramp, and the corners on its walls' lines: the ground stays at the ramp's
            // height right up to the wall, not sloping down into a trough along its foot (2026-12-04, Anders: "gropar i
            // kanterna av murarna")
            if (dp.ramp != null && (TvTown.InPolygon(dp.ramp, x, z) || TvTown.DistToRing(dp.ramp, x, z) <= 0.15f))
            {
                F[k] = Lerp(dp.footLand, dp.top, dp.RampShare(x, z));
                clear[k] = -1f;
                AsphaltAt(k, 1f);
            }
        });
    }

    // The corners between the deck and the top of its ramp, closed by a short wall (TvTown.MakeDeck): the deck's level
    // right up to that wall (2026-12-04: the ground sloped 2 m down inside the wall at Ängaryd's NE corner, a pit)
    bool InWedge(DeckPlan dp, float x, float z)
    {
        if (dp.d.rampA == null) return false;
        List<float[]> wedges = dp.wedges;
        if (wedges == null)
        {
            wedges = dp.wedges = new List<float[]>();
            foreach (float[] f0 in dp.d.faces)
            {
                float[] f = Local(f0);
                bool toRamp = false;
                foreach (float[] w0 in new[] { dp.d.rampA, dp.d.rampB })
                    if (Math.Abs(f0[2] - w0[0]) < 0.01f && Math.Abs(f0[3] - w0[1]) < 0.01f) toRamp = true;
                if (!toRamp) continue;
                // The third corner: the deck's outline nearest the ramp's end of the wall
                float best = float.MaxValue, px = f[0], pz = f[1];
                int n = dp.hull.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    float d = DistSeg(f[2], f[3], dp.hull[j * 2], dp.hull[j * 2 + 1], dp.hull[i * 2], dp.hull[i * 2 + 1], out float qx, out float qz);
                    if (d < best) { best = d; px = qx; pz = qz; }
                }
                wedges.Add(new[] { f[0], f[1], f[2], f[3], px, pz });
            }
        }
        foreach (float[] w in wedges)
            if (TvTown.InPolygon(w, x, z)) return true;
        return false;
    }

    // The steps along the passage's walls under the deck (GatherSteps): the floor beside the deck's top
    void DeckSteps(ref int id)
    {
        if (tunnelPlans == null) return;
        foreach (TunnelPlan p in tunnelPlans)
        {
            if (p.deck == null) continue;
            foreach (float side in new[] { -1f, 1f })
            {
                id++;
                float o = (p.half + WallOff) * side, ox0 = -p.uz * o, oz0 = p.ux * o;
                AddStep(p.ax + ox0, p.az + oz0, p.ax + p.ux * p.len + ox0, p.az + p.uz * p.len + oz0, id, true, 0, true);
            }
            // The deck's faces beside the mouths
            foreach (float[] f in p.deck.d.faces)
            {
                id++;
                float[] c = Local(f);
                AddStep(c[0], c[1], c[2], c[3], id, true, 0, true);
            }
        }
    }
}
