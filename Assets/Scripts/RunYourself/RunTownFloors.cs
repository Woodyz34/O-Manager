using System;
using System.Collections.Generic;
using MapImport;

// Which floor a part of a town lies on, where the map itself can't say it (2027-01-01, Anders on Gooners University: "det
// är liksom ett överplan typ på ett hus ... inte samma nivå som asfalten på vägarna ... en nivå upp, trädgård"). A sprint
// map draws a raised garden, the deck a footbridge lands on and the street beside them in the same colour, and leaves the
// contours off them: the walls and bridges say that the height parts there, never how much. So the floors are written down
// here by hand, part by part: how far each lies over the ground the contours give. Stairs and ramps between two floors are
// worked out (Ease): an even climb from the one to the other, no climb through walls and houses. The step between a raised
// yard and the street on the other side of a house lies inside the house.
//
// A town is known by one of its bridges (Mark), not by its name, so this also holds for an edited copy of the map and after
// a rebuild. RAISE Key WHEN A TOWN'S FLOORS CHANGE: its ground is then worked out again (RunTownGround.Key).
public static class RunTownFloors
{
    public sealed class Town
    {
        public int Key;
        public float[] Mark;            // e0, n0, e1, n1: a line the map has
        public (string name, float up, float[] ring)[] Floors;      // the later ones on top of the earlier
        public float[][] Ease;          // the rings of ramps and slopes between floors
        public float[][] Flights;       // stairs: e, n, up at the one end, e, n, up at the other, width
        public float[][] Walls;         // edges of a raised part the map draws no wall along: e0, n0, e1, n1
    }

    static readonly Town[] towns =
    {
        new Town
        {
            // Gooners University. Ground floor: the streets and the garage. One up (4.2 m): the two footbridges, the deck
            // the southern one comes to, and the garden between the two long houses. Two up (7.6 m): the roofed landing at
            // the top of the deck's stairs, and the yard west of the row houses.
            Key = 1,
            Mark = new[] { 1219.0f, 2289.0f, 1201.7f, 2277.9f },
            Floors = new (string, float, float[])[]
            {
                ("west yard", 7.6f, new[] { 1167f,2303f, 1187f,2272.3f, 1189.6f,2271f, 1191f,2268f, 1188.5f,2264f, 1193f,2256.5f, 1197f,2257.5f, 1230f,2208f, 1225.7f,2204.7f,
                    1234.7f,2191.3f, 1240f,2194f, 1261f,2160f, 1266.5f,2140.5f, 1252.7f,2131.3f, 1246f,2142f, 1232f,2164f, 1216f,2183f, 1206f,2200f, 1190f,2230f, 1172f,2262f, 1160f,2290f }),
                ("deck", 4.2f, new[] { 1191f,2283.5f, 1196f,2275f, 1198.6f,2276.4f, 1201.7f,2277.9f, 1201.1f,2273.1f, 1206.8f,2263.4f, 1203f,2264.5f, 1201f,2260.5f, 1194f,2256f, 1191f,2262f, 1197f,2267.5f, 1198f,2272f, 1196f,2274.5f, 1191f,2271.5f, 1186f,2280f }),
                ("north end of the strip", 1.8f, new[] { 1170f,2310f, 1176.5f,2310f, 1179.5f,2305.5f, 1173.5f,2301.5f }),
                ("southern bridge", 4.2f, new[] { 1201.5f,2277f, 1220.5f,2289.1f, 1222f,2287f, 1201.5f,2274.2f }),
                ("northern bridge", 4.2f, new[] { 1219.8f,2353.6f, 1221.8f,2354.9f, 1235.7f,2332.8f, 1234f,2331.7f }),
                ("garden", 4.2f, new[] { 1221f,2290f, 1229.2f,2295.6f, 1227.5f,2298.4f, 1221f,2303f, 1236f,2318f, 1230f,2330f, 1233.4f,2331.3f, 1236.3f,2333.2f, 1243f,2333f, 1249.5f,2326f, 1253f,2328f, 1253f,2322f, 1252.5f,2311f, 1255.5f,2303f, 1256f,2296f, 1261f,2302f, 1266f,2307f,
                    1337f,2190f, 1335f,2186f, 1331.5f,2180.5f, 1333f,2178f, 1322f,2171.3f, 1319.3f,2174.7f, 1312f,2168.7f, 1307.5f,2167.5f, 1236.5f,2279f, 1241f,2280f, 1246f,2281f, 1248.5f,2286.5f, 1240f,2287f, 1234f,2290f, 1229f,2288.5f, 1223.2f,2285.6f }),
            },
            Flights = new[]
            {
                // From the street up to the garden beside the southern bridge; from the deck to the roofed landing; from the
                // deck's south end to the street; from the garden's north-east corner to the yard
                new[] { 1218.9f,2290.7f,0f, 1228.4f,2296.8f,4.2f, 2.8f },
                new[] { 1196.8f,2272.4f,4.2f, 1190.4f,2268.4f,7.6f, 3.4f },
                new[] { 1205.8f,2262.4f,4.2f, 1208.8f,2258.6f,0f, 3.6f },
                new[] { 1253.4f,2324.3f,4.2f, 1262f,2330f,0f, 3f },
            },
            // The deck's edge over the garage
            Walls = new[] { new[] { 1207f,2263.1f, 1200.9f,2272.4f } },
            Ease = new[]
            {
                // The strip north of the deck and the small stairs off it
                new[] { 1173.5f,2301.5f, 1179.5f,2305.5f, 1181.5f,2309f, 1202.5f,2278.5f, 1196f,2275f, 1191f,2283.5f, 1186f,2280f },
                // The ramps and stairs at the garden's north-east corner; the stairs and the terrace at its south end
                new[] { 1253f,2328f, 1262f,2333f, 1266f,2331.5f, 1277.5f,2314f, 1272f,2310.5f, 1261f,2302f, 1256f,2296f, 1255.5f,2303f, 1252.5f,2311f, 1253f,2322f },
                new[] { 1331.5f,2180.5f, 1335f,2186f, 1340.5f,2184f, 1341.5f,2181f, 1337f,2177.5f, 1333f,2178f },
                new[] { 1304.7f,2160f, 1301f,2163.5f, 1307.5f,2167.5f, 1312f,2168.7f, 1319.3f,2174.7f, 1322f,2171.3f },
                // The land west and south of the west yard, out to the hill, and the stairs at its south end
                new[] { 1060f,2330f, 1160f,2310f, 1167f,2303f, 1160f,2290f, 1172f,2262f, 1190f,2230f, 1206f,2200f, 1216f,2183f, 1232f,2164f, 1246f,2142f, 1252.7f,2131.3f, 1249f,2126f, 1240f,2131f, 1212f,2122f,
                    1190f,2140f, 1165f,2165f, 1148f,2215f, 1060f,2225f },
            },
        },
    };

    // The floors of this map; null for every other map
    public static Town Of(WorldLayer layer)
    {
        if (layer?.lines == null) return null;
        foreach (Town t in towns)
            foreach (WorldLine l in layer.lines)
                if (l.xy != null && l.xy.Length >= 4 && Near(l.xy, 0, t.Mark, 0) && Near(l.xy, l.xy.Length - 2, t.Mark, 2)) return t;
        return null;
    }

    // The walls of its floors among the layer's lines (once)
    public static void AddWalls(WorldLayer layer)
    {
        if (!(Of(layer) is Town town) || town.Walls == null) return;
        foreach (float[] w in town.Walls)
        {
            if (layer.lines.Exists(l => l.kind == WorldLineKind.HighWall && l.xy != null && l.xy.Length == 4 && Near(l.xy, 0, w, 0) && Near(l.xy, 2, w, 2))) continue;
            var line = new WorldLine { kind = WorldLineKind.HighWall, xy = (float[])w.Clone() };
            line.Bounds();
            layer.lines.Add(line);
        }
    }

    static bool Near(float[] a, int i, float[] b, int j) => Math.Abs(a[i] - b[j]) < 0.5f && Math.Abs(a[i + 1] - b[j + 1]) < 0.5f;

    // The ground from the contours with the town's floors on it; the same ground back for a map without. bridges: how much
    // of it at each cell is a bridge's deck only, with the street on below it (the land under it, TvHeights.land).
    public static TvHeights Apply(TvHeights g, WorldLayer layer, out float[] bridges, Action<string> log = null)
    {
        bridges = null;
        Town town = Of(layer);
        if (town == null || g?.h == null) return g;
        int C = g.cols, R = g.rows, n = C * R;
        float res = g.cell;
        var up = new float[n];
        var ease = new bool[n];
        foreach (float[] ring in town.Ease) Fill(g, ring, k => ease[k] = true);
        var under = new float[n];
        foreach (var (name, height, ring) in town.Floors)
            Fill(g, ring, k => { up[k] = height; ease[k] = false; under[k] = name.EndsWith(" bridge") ? height : 0f; });
        foreach (float[] f in town.Flights)
        {
            float dx = f[3] - f[0], dz = f[4] - f[1], l = (float)Math.Sqrt(dx * dx + dz * dz), w = f[6] / 2f;
            float ox = -dz / l * w, oz = dx / l * w;
            Fill(g, new[] { f[0] + ox, f[1] + oz, f[3] + ox, f[4] + oz, f[3] - ox, f[4] - oz, f[0] - ox, f[1] - oz }, k =>
            {
                float t = (((float)(g.minx + k % C * (double)res) - f[0]) * dx + ((float)(g.miny + k / C * (double)res) - f[1]) * dz) / (l * l);
                up[k] = f[2] + (f[5] - f[2]) * Math.Max(0f, Math.Min(1f, t));
                ease[k] = false;
                under[k] = 0f;
            });
        }
        bridges = under;

        // Nothing climbs through a wall or a house
        var shut = new bool[n];
        var house = new bool[n];
        foreach (WorldLine l in layer.lines)
            if (l.xy != null && (l.kind == WorldLineKind.Wall || l.kind == WorldLineKind.HighWall || l.kind == WorldLineKind.Cliff || l.kind == WorldLineKind.EarthBank))
                for (int q = 0; q + 3 < l.xy.Length; q += 2)
                {
                    float dx = l.xy[q + 2] - l.xy[q], dz = l.xy[q + 3] - l.xy[q + 1];
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dz * dz) / (res * 0.4f)));
                    for (int s = 0; s <= steps; s++)
                    {
                        int k = At(g, l.xy[q] + dx * s / steps, l.xy[q + 1] + dz * s / steps);
                        if (k >= 0) shut[k] = true;
                    }
                }
        var cells = new List<int>();
        for (int k = 0; k < n; k++)
        {
            int i = k % C, j = k / C;
            if (!ease[k] || i == 0 || j == 0 || i == C - 1 || j == R - 1) continue;
            house[k] = (layer.At(g.minx + i * (double)res, g.miny + j * (double)res) & WorldCell.BaseMask) == WorldCell.Building;
            cells.Add(k);
        }
        // Between the floors: every cell the mean of its neighbours, so a flight of stairs climbs evenly
        var open = cells.FindAll(k => !shut[k] && !house[k]);
        int[] side = { 1, -1, C, -C };
        // (a pocket between walls that no floor reaches: it takes the height beside it, as the walls do)
        var reached = new bool[n];
        var next = new Stack<int>();
        foreach (int k in open) foreach (int d in side) if (!ease[k + d] && !shut[k + d] && !reached[k]) { reached[k] = true; next.Push(k); }
        while (next.Count > 0)
        {
            int k = next.Pop();
            foreach (int d in side) if (ease[k + d] && !shut[k + d] && !house[k + d] && !reached[k + d]) { reached[k + d] = true; next.Push(k + d); }
        }
        open.RemoveAll(k => !reached[k]);
        for (int it = 0; it < 1500; it++)
        {
            float most = 0f;
            foreach (int k in open)
            {
                float sum = 0f;
                int count = 0;
                foreach (int d in side)
                {
                    int o = k + d;
                    if (ease[o] && (shut[o] || house[o])) continue;
                    if (shut[o] && up[o] != up[k] && !ease[o]) continue;
                    sum += up[o];
                    count++;
                }
                if (count == 0) continue;
                float v = 1.8f * (sum / count - up[k]);
                up[k] += v;
                most = Math.Max(most, Math.Abs(v));
            }
            if (most < 0.002f) break;
        }
        // A wall and a house take the height beside them
        var rest = cells.FindAll(k => shut[k] || house[k] || !reached[k]);
        var done = new bool[n];
        for (int k = 0; k < n; k++) done[k] = !ease[k];
        foreach (int k in open) done[k] = true;
        for (int round = 0; rest.Count > 0 && round < 200; round++)
        {
            var now = new List<(int k, float v)>();
            foreach (int k in rest)
            {
                float best = float.MinValue;
                foreach (int d in side) if (done[k + d]) best = Math.Max(best, up[k + d]);
                if (best > float.MinValue) now.Add((k, best));
            }
            if (now.Count == 0) break;
            foreach (var (k, v) in now) { up[k] = v; done[k] = true; }
            rest.RemoveAll(k => done[k]);
        }

        var h = (float[])g.h.Clone();
        for (int k = 0; k < n; k++) h[k] += up[k];
        log?.Invoke("floors: " + town.Floors.Length + " raised parts, " + cells.Count + " cells between them");
        return new TvHeights { cell = g.cell, minx = g.minx, miny = g.miny, rows = R, cols = C, h = h };
    }

    static int At(TvHeights g, float e, float nn)
    {
        int i = (int)Math.Round((e - g.minx) / g.cell), j = (int)Math.Round((nn - g.miny) / g.cell);
        return i >= 0 && j >= 0 && i < g.cols && j < g.rows ? j * g.cols + i : -1;
    }

    static void Fill(TvHeights g, float[] ring, Action<int> each)
    {
        var at = new List<double>();
        for (int j = 0; j < g.rows; j++)
        {
            double z = g.miny + j * (double)g.cell;
            at.Clear();
            for (int a = 0, b = ring.Length - 2; a < ring.Length; b = a, a += 2)
                if (ring[a + 1] > z != ring[b + 1] > z) at.Add(ring[a] + (z - ring[a + 1]) * (ring[b] - ring[a]) / (ring[b + 1] - ring[a + 1]));
            at.Sort();
            for (int s = 0; s + 1 < at.Count; s += 2)
                for (int i = Math.Max(0, (int)Math.Ceiling((at[s] - g.minx) / g.cell)); i < g.cols && g.minx + i * (double)g.cell <= at[s + 1]; i++) each(j * g.cols + i);
        }
    }
}
