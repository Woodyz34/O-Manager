using System;
using System.Collections.Generic;

namespace MapImport
{
    // Walls and fences that end against something on the printed map end against it here too (2026-12-28, Anders on
    // Gooners University: a wall stopped 0.8 m from the corner of a house, so runners and routes slipped in to the fenced
    // running track). The two are drawn as lines of some width and their ink runs together, so nobody can see an opening on
    // the map. An impassable line's end that lies that close to another impassable line, a house or water is drawn out
    // to it, before the grid, the 3D world and the picture are made from the map: they all get the same wall.
    // An opening that can be seen on the map stays open, and so does one a path, a stair or a crossing point goes through.
    public static class WallJoints
    {
        const double Slack = 0.05;   // mm on the paper
        const double Bucket = 2;     // mm

        class Seg { public double x0, y0, x1, y1, half; public double[] part; public int at; }

        // How many ends were drawn out
        public static int Close(MapFile map, bool sprint)
        {
            var walls = new Dictionary<long, List<Seg>>();
            var ways = new Dictionary<long, List<Seg>>();
            var ends = new List<(MapObject obj, int part, double half)>();
            var crossings = new List<(double x, double y)>();
            foreach (MapObject o in map.objects)
            {
                if (o.symbol == null || o.parts == null) continue;
                TerrainRule rule = SymbolRules.For(o.symbol, sprint, map.terrain);
                if (o.kind == SymbolKind.Point)
                {
                    if (rule.role == TerrainRole.Crossing && o.parts.Count > 0 && o.parts[0].Length >= 2) crossings.Add((o.parts[0][0], o.parts[0][1]));
                    continue;
                }
                bool line = o.kind == SymbolKind.Line;
                bool way = line && (rule.role == TerrainRole.Path || rule.role == TerrainRole.Stairs || rule.role == TerrainRole.Bridge);
                bool wall = line ? rule.role == TerrainRole.BlockingLine
                    : o.kind == SymbolKind.Area && (rule.role == TerrainRole.Blocked || (rule.role == TerrainRole.Ground && rule.speed <= 0.01f));
                if (!wall && !way) continue;
                double half = line ? GridBuilder.LineWidthMm(o.symbol) / 2 : 0;
                for (int k = 0; k < o.parts.Count; k++)
                {
                    double[] p = o.parts[k];
                    if (p.Length < 4) continue;
                    for (int i = 0; i + 3 < p.Length; i += 2) Put(way ? ways : walls, new Seg { x0 = p[i], y0 = p[i + 1], x1 = p[i + 2], y1 = p[i + 3], half = half, part = p, at = i });
                    if (wall && !line && (p[0] != p[p.Length - 2] || p[1] != p[p.Length - 1]))
                        Put(walls, new Seg { x0 = p[p.Length - 2], y0 = p[p.Length - 1], x1 = p[0], y1 = p[1], part = p, at = p.Length - 2 });
                    if (wall && line && !MapGeometry.IsClosed(p)) ends.Add((o, k, half));
                }
            }
            int joined = 0;
            foreach (var e in ends)
            {
                double[] p = e.obj.parts[e.part];
                bool first = Joint(p, true, e.half, out double fx, out double fy), last = Joint(p, false, e.half, out double lx, out double ly);
                if (!first && !last) continue;
                var longer = new List<double>(p.Length + 4);
                if (first) { longer.Add(fx); longer.Add(fy); joined++; }
                longer.AddRange(p);
                if (last) { longer.Add(lx); longer.Add(ly); joined++; }
                e.obj.parts[e.part] = longer.ToArray();
            }
            return joined;

            // The nearest wall within reach of this end; none when the end meets one already
            bool Joint(double[] p, bool start, double half, out double toX, out double toY)
            {
                double x = start ? p[0] : p[p.Length - 2], y = start ? p[1] : p[p.Length - 1];
                int own = start ? 0 : p.Length - 4;
                double best = double.MaxValue;
                toX = toY = 0;
                foreach (Seg s in Near(walls, x, y))
                {
                    if (s.part == p && s.at == own) continue;
                    Nearest(s, x, y, out double qx, out double qy, out double d);
                    if (s.part == p)
                    {
                        // The line itself: only where it comes back to its own end, not the next few points of it
                        double along = 0;
                        for (int i = Math.Min(own, s.at) + 2; i + 1 < p.Length && i <= Math.Max(own, s.at); i += 2)
                            along += i + 3 < p.Length ? MapGeometry.Dist(p[i], p[i + 1], p[i + 2], p[i + 3]) : 0;
                        if (along < 6 * (half + s.half + Slack)) continue;
                    }
                    if (d < 0.005) return false;
                    if (d <= half + s.half + Slack && d < best) { best = d; toX = qx; toY = qy; }
                }
                if (best == double.MaxValue) return false;
                foreach (Seg s in Near(ways, x, y)) if (Cross(s, x, y, toX, toY)) return false;
                foreach (var c in crossings) if (MapGeometry.Dist(c.x, c.y, x, y) < 0.6) return false;
                return true;
            }
        }

        static long Key(double x, double y) => ((long)Math.Floor(x / Bucket) << 32) ^ ((long)Math.Floor(y / Bucket) & 0xffffffffL);

        static void Put(Dictionary<long, List<Seg>> all, Seg s)
        {
            int steps = Math.Max(1, (int)Math.Ceiling(MapGeometry.Dist(s.x0, s.y0, s.x1, s.y1) / (Bucket / 2)));
            for (int k = 0; k <= steps; k++)
            {
                long key = Key(s.x0 + (s.x1 - s.x0) * k / steps, s.y0 + (s.y1 - s.y0) * k / steps);
                if (!all.TryGetValue(key, out List<Seg> list)) all[key] = list = new List<Seg>();
                if (list.Count == 0 || list[list.Count - 1] != s) list.Add(s);
            }
        }

        static IEnumerable<Seg> Near(Dictionary<long, List<Seg>> all, double x, double y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (all.TryGetValue(Key(x + dx * Bucket, y + dy * Bucket), out List<Seg> list))
                        foreach (Seg s in list) yield return s;
        }

        static void Nearest(Seg s, double x, double y, out double qx, out double qy, out double d)
        {
            double dx = s.x1 - s.x0, dy = s.y1 - s.y0, l = dx * dx + dy * dy;
            double t = l > 0 ? Math.Max(0, Math.Min(1, ((x - s.x0) * dx + (y - s.y0) * dy) / l)) : 0;
            qx = s.x0 + dx * t;
            qy = s.y0 + dy * t;
            d = MapGeometry.Dist(qx, qy, x, y);
        }

        static bool Cross(Seg s, double ax, double ay, double bx, double by)
        {
            double Side(double px, double py, double qx, double qy, double x, double y) => (qx - px) * (y - py) - (qy - py) * (x - px);
            double a = Side(ax, ay, bx, by, s.x0, s.y0), b = Side(ax, ay, bx, by, s.x1, s.y1);
            double c = Side(s.x0, s.y0, s.x1, s.y1, ax, ay), d = Side(s.x0, s.y0, s.x1, s.y1, bx, by);
            return a * b <= 0 && c * d <= 0;
        }
    }
}
