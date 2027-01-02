using System;
using System.Collections.Generic;
using MapImport;

// Where a control's flag stands so that it is always seen (TvFlagSight): at the control when nothing is in its way there,
// otherwise at the nearest spot beside it that a runner gets to, clear of walls, stones, cliffs, knolls and houses.
public class TvFlagSearch
{
    public float x, z;                          // the control, metres from the piece's centre
    public float fromX, fromZ;                  // where a runner can stand beside it, on the side it is punched from
    public bool onRoof;                         // on the road over a tunnel
    public Func<float, float, float, float, bool> goes;   // a runner gets from one spot to another (RunTerrain)
    public bool found;
    public float atX, atZ;
}

public partial class TvWorldBuilder
{
    const float FlagGrid = 0.25f;
    const float FlagAway = 5f;          // the flag never stands further than this from its control
    const float FlagEyes = 4f;          // the runners who should see it stand this far from it
    const int FlagLooks = 16;
    const float FlagSpare = 0.12f;      // a wall's loose stones lie a little differently in the real piece

    // A house is built by the piece its middle is in. The small piece round a control needs the houses that only reach into it
    // too: a flag in the wall of a long house was not seen to be in anything
    bool BuiltHere(float x, float z) => Inside(x, z, 0f) || input.flagSearch != null && Math.Abs(x) < R + 60f && Math.Abs(z) < R + 60f;

    // At a TV control the flag moves only when it cannot be seen where it stands (in a wall, a bank, a house), to the nearest
    // spot where it can, in sight of where the 2D runners punch it from
    void SeenFlag(ref float fx, ref float fz)
    {
        var sight = new TvFlagSight(fx, fz);
        foreach (TvMesh m in new[] { groundMesh, rockMesh, cliffMesh, thingMesh, cabinMesh, townMesh, townThingMesh, townBuiltMesh, yardMesh, hallRoofMesh }) sight.Add(m);
        bool side = false;
        float rx = 0f, rz = 0f;
        if (input.passable != null && input.passable.RunSpot(input.centerE, input.centerN, out double re, out double rn, out bool own) && !own)
        {
            side = true;
            rx = (float)(re - input.centerE);
            rz = (float)(rn - input.centerN);
        }
        bool Good(float x, float z)
        {
            int kind = Base(CellAt(x, z));
            if (kind == WorldCell.Building || kind == WorldCell.Water) return false;
            foreach (TvSolid t in world.solids)
            {
                float dx = x - t.x, dz = z - t.z;
                if (dx * dx + dz * dz < (t.r + 0.44f) * (t.r + 0.44f)) return false;
            }
            float y = H(x, z);
            if (!sight.HasRoom(x, y, z) || (side && !sight.Seen(x, y, z, rx, H(rx, rz), rz))) return false;
            int seen = 0;
            for (int a = 0; a < FlagLooks; a++)
            {
                double turn = a * 2.0 * Math.PI / FlagLooks;
                float ex = x + (float)Math.Cos(turn) * FlagEyes, ez = z + (float)Math.Sin(turn) * FlagEyes;
                if (sight.Seen(x, y, z, ex, H(ex, ez), ez)) seen++;
            }
            return seen >= 4;
        }
        if (Good(fx, fz)) return;
        for (int ring = 1; ring * FlagGrid <= FlagAway; ring++)
            for (int k = 0; k < 8 * ring; k++)
            {
                double turn = k * 2.0 * Math.PI / (8 * ring);
                float x = fx + (float)Math.Cos(turn) * ring * FlagGrid, z = fz + (float)Math.Sin(turn) * ring * FlagGrid;
                if (!Good(x, z)) continue;
                fx = x;
                fz = z;
                return;
            }
    }

    // thingSolids: how many of the solids are stones, walls and houses; the trees after them give way to the flag
    void FindFlag(TvFlagSearch s, int thingSolids)
    {
        var sight = new TvFlagSight(s.x, s.z);
        foreach (TvMesh m in world.meshes) sight.Add(m);
        float Y(float x, float z) => s.onRoof && InTunnel(x, z, 0f) != null ? DeckAt(x, z) : H(x, z);

        bool Free(float x, float z)
        {
            for (int i = 0; i < thingSolids; i++)
            {
                TvSolid t = world.solids[i];
                float dx = x - t.x, dz = z - t.z, need = t.r + 0.47f;
                if (dx * dx + dz * dz < need * need) return false;
            }
            return true;
        }

        // On the side it is punched from, not round the end of the wall
        bool Straight(float x, float z)
        {
            float dx = x - s.fromX, dz = z - s.fromZ;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dz * dz) / FlagGrid));
            for (int i = 0; i < steps; i++)
                if (!s.goes(s.fromX + dx * i / steps, s.fromZ + dz * i / steps, s.fromX + dx * (i + 1) / steps, s.fromZ + dz * (i + 1) / steps)) return false;
            return true;
        }

        // Every spot the runner gets to from where it stands, round the control (the middle of the grid is the control itself)
        int half = (int)((FlagAway + FlagEyes) / FlagGrid), size = half * 2 + 1;
        var open = new bool[size * size];
        var queue = new Queue<int>();
        float X(int k) => s.x + (k % size - half) * FlagGrid;
        float Z(int k) => s.z + (k / size - half) * FlagGrid;
        int ci = (int)Math.Round((s.fromX - s.x) / FlagGrid) + half, cj = (int)Math.Round((s.fromZ - s.z) / FlagGrid) + half;
        for (int dj = -2; dj <= 2; dj++)
            for (int di = -2; di <= 2; di++)
            {
                int i = ci + di, j = cj + dj, k = j * size + i;
                if (i < 0 || j < 0 || i >= size || j >= size || !s.goes(s.fromX, s.fromZ, X(k), Z(k))) continue;
                open[k] = true;
                queue.Enqueue(k);
            }
        while (queue.Count > 0)
        {
            int k = queue.Dequeue(), i = k % size, j = k / size;
            for (int q = 0; q < 4; q++)
            {
                int ni = i + (q == 0 ? 1 : q == 1 ? -1 : 0), nj = j + (q == 2 ? 1 : q == 3 ? -1 : 0), nk = nj * size + ni;
                if (ni < 0 || nj < 0 || ni >= size || nj >= size || open[nk] || !s.goes(X(k), Z(k), X(nk), Z(nk))) continue;
                open[nk] = true;
                queue.Enqueue(nk);
            }
        }

        var spots = new List<(int d, int k)>();
        int most = (int)(FlagAway / FlagGrid);
        for (int k = 0; k < open.Length; k++)
        {
            int di = k % size - half, dj = k / size - half, d = di * di + dj * dj;
            if (open[k] && d <= most * most) spots.Add((d, k));
        }
        spots.Sort();

        float best = float.MinValue;
        foreach (var (d, k) in spots)
        {
            float away = (float)Math.Sqrt(d) * FlagGrid;
            if (4f - away <= best) break;       // (no spot from here on can beat it)
            float x = X(k), z = Z(k), y = Y(x, z);
            if (!Straight(x, z) || !Free(x, z) || !sight.HasRoom(x, y, z, FlagSpare)) continue;
            int there = 0, seen = 0;
            for (int a = 0; a < FlagLooks; a++)
            {
                double turn = a * 2.0 * Math.PI / FlagLooks;
                float ex = x + (float)Math.Cos(turn) * FlagEyes, ez = z + (float)Math.Sin(turn) * FlagEyes;
                int i = (int)Math.Round((ex - s.x) / FlagGrid) + half, j = (int)Math.Round((ez - s.z) / FlagGrid) + half;
                if (i < 0 || j < 0 || i >= size || j >= size || !open[j * size + i]) continue;
                there++;
                if (sight.Seen(x, y, z, ex, Y(ex, ez), ez)) seen++;
            }
            float share = there > 0 ? seen / (float)there : 0f;
            // Good enough: seen from a third of the way round, and from most of where a runner can be
            float score = Math.Min(1f, seen / 5f) * 2f + Math.Min(1f, share / 0.7f) * 2f - away;
            if (score <= best) continue;
            best = score;
            s.found = true;
            s.atX = x;
            s.atZ = z;
        }
    }
}
