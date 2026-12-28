using System;
using System.Collections.Generic;
using MapImport;

// Where a round of "Where did you start?" begins (GuessPlaceGame): a random place on the map where a runner can stand.
// Never in a house, water, a garden or out of bounds, never shut in, and never out on the white paper beside the map: there
// must be things drawn on the map round it, on more than one side. The runner looks the way one sees furthest (one of the best
// ways), so that a still view (Extreme) is never a tree or a wall close up.
public class GuessSpots
{
    const float Square = 20f;       // metres: things on the map are counted in squares this big

    readonly WorldLayer layer;
    readonly RunTerrain terrain;
    readonly TvPassable passable;
    readonly MapDefinition map;
    readonly bool[] drawn;
    readonly int cols, rows;

    public GuessSpots(WorldLayer layer, RunTerrain terrain, TvPassable passable, MapDefinition map)
    {
        this.layer = layer;
        this.terrain = terrain;
        this.passable = passable;
        this.map = map;
        cols = Math.Max(1, (int)Math.Ceiling(layer.cols * layer.cell / Square));
        rows = Math.Max(1, (int)Math.Ceiling(layer.rows * layer.cell / Square));
        drawn = new bool[cols * rows];
        for (int r = 0; r < layer.rows; r += 2)
            for (int c = 0; c < layer.cols; c += 2)
                if (layer.cells[r * layer.cols + c] != WorldCell.Forest) Drawn(layer.minE + (c + 0.5) * layer.cell, layer.minN + (r + 0.5) * layer.cell);
        foreach (WorldPoint p in layer.points) Drawn(p.e, p.n);
        foreach (WorldLine line in layer.lines)
        {
            if (line.xy == null) continue;
            for (int i = 0; i + 3 < line.xy.Length; i += 2)
            {
                double de = line.xy[i + 2] - line.xy[i], dn = line.xy[i + 3] - line.xy[i + 1];
                int steps = 1 + (int)(Math.Sqrt(de * de + dn * dn) / Square);
                for (int s = 0; s <= steps; s++) Drawn(line.xy[i] + de * s / steps, line.xy[i + 1] + dn * s / steps);
            }
        }
    }

    void Drawn(double e, double n)
    {
        int c = (int)((e - layer.minE) / Square), r = (int)((n - layer.minN) / Square);
        if (c >= 0 && r >= 0 && c < cols && r < rows) drawn[r * cols + c] = true;
    }

    // Things are drawn round here on at least three of the four sides
    bool OnTheMap(double e, double n)
    {
        int c = (int)((e - layer.minE) / Square), r = (int)((n - layer.minN) / Square);
        int sides = 0;
        for (int side = 0; side < 4; side++)
        {
            int found = 0;
            for (int a = 1; a <= 6; a++)
                for (int b = -a; b <= a; b++)
                {
                    int cc = c + (side == 0 ? a : side == 1 ? -a : b), rr = r + (side == 2 ? a : side == 3 ? -a : b);
                    if (cc >= 0 && rr >= 0 && cc < cols && rr < rows && drawn[rr * cols + cc]) found++;
                }
            if (found >= 4) sides++;
        }
        return sides >= 3;
    }

    // still: the runner cannot move, so the place itself must be open enough to see from
    public bool Find(Random random, bool still, out double e, out double n, out float yaw)
    {
        double w = map.maxx - (double)map.minx, h = map.maxy - (double)map.miny;
        double bestE = 0, bestN = 0, bestSeen = -1;
        float bestYaw = 0;
        int good = 0;
        for (int go = 0; go < 6000 && good < 12; go++)
        {
            double te = map.minx + w * (0.02 + 0.96 * random.NextDouble()), tn = map.miny + h * (0.02 + 0.96 * random.NextDouble());
            // (the first tries are choosy; a map with hardly any such place still gets one)
            if (!Stands(te, tn, go < 4000)) continue;
            double seen = Look(random, te, tn, out float look);
            // The first place where one sees a little is taken, so that thick forest comes up too, but not a wall of green
            if (seen >= (still ? 26 : 16))
            {
                e = te; n = tn; yaw = look;
                return true;
            }
            good++;
            if (seen > bestSeen) { bestSeen = seen; bestE = te; bestN = tn; bestYaw = look; }
        }
        e = bestE; n = bestN; yaw = bestYaw;
        return bestSeen >= 0;
    }

    bool Stands(double e, double n, bool choosy)
    {
        if (!map.Contains(new CoursePoint(e, n)) || !terrain.OnMap(e, n) || terrain.Blocked(e, n, 0.6f)) return false;
        RunTerrain.Ground g = terrain.At(e, n);
        if (g.blocked || g.stairs || g.ditch || g.surface == RunTerrain.Surface.Water || g.surface == RunTerrain.Surface.Marsh && choosy) return false;
        if (terrain.HouseOver(e, n) || terrain.RoofClosed(e, n)) return false;
        if (passable != null && (passable.Closed(e, n) || passable.InHall(e, n) || passable.Canopy(e, n) || !passable.Roomy(e, n, choosy ? 600 : 60))) return false;
        return !choosy || OnTheMap(e, n);
    }

    // How far one sees (metres, up to 60) the way that is picked: one of the three best of sixteen
    double Look(Random random, double e, double n, out float yaw)
    {
        var ways = new List<(double seen, float yaw)>();
        double turn = random.NextDouble() * 22.5;
        for (int k = 0; k < 16; k++)
        {
            double deg = turn + k * 22.5, a = deg * Math.PI / 180.0, seen = 0;
            for (double d = 2; d <= 60; d += 2)
            {
                double te = e + Math.Sin(a) * d, tn = n + Math.Cos(a) * d;
                if (!terrain.OnMap(te, tn)) break;
                RunTerrain.Ground g = terrain.At(te, tn);
                if (g.blocked && g.surface != RunTerrain.Surface.Water && g.surface != RunTerrain.Surface.Open) break;
                // One sees through open land, half as far through forest, hardly at all through green
                seen += g.surface == RunTerrain.Surface.Thicket ? 0.5 : g.surface == RunTerrain.Surface.Forest ? 1.2 : 2;
            }
            ways.Add((seen, (float)(deg % 360.0)));
        }
        ways.Sort((x, y) => y.seen.CompareTo(x.seen));
        var way = ways[random.Next(3)];
        yaw = way.yaw;
        return way.seen;
    }
}
