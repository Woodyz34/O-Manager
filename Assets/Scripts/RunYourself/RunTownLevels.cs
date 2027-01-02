using System;
using System.Collections.Generic;
using MapImport;

// One height for the whole town at once (2026-12-11, Anders on the ML test map round the Ponte di Carignano: "Du måste
// ha ett samspel med alla olika faktorer ... Du kan inte bara sätta en tunnel på ett ställe och tro att det här är
// perfekta höjden för det"). Before this, every 3D piece set the heights one thing at a time: the contours gave the
// ground, the stairs took their ends from it, and only then did a tunnel lift the road over it 3 m. Nothing could go
// back, so the difference landed as a cliff at the last metre and the stairs ran flat and then dropped.
//
// Here the whole map's height grid (RunGround: after the contours and the terraces) is worked out again as one sum,
// each cell pulled by what it is:
//  - open land, forest and yards keep close to the contours (they hold the map's slope);
//  - paving and stairs are pulled only a little towards the contours (a sprint map leaves the contours off its streets
//    to read well) and strongly towards their neighbours: even, no bumps, the climb spread along them;
//  - a bridge's deck is even and straight between its ends, whatever the ground under it;
//  - the map's walls, cliffs and banks are the only places the height may jump;
//  - over a tunnel or an underpass hall the street lies at least a roof and a slab above the ground at its mouths:
//    where it does not, the street over it is lifted and the ground at the mouths lowered, each half way, and the
//    streets and stairs round about follow both through the sum.
// Every 3D piece then reads the same ground, so its stairs and tunnels start from heights that already fit together.
public static class RunTownLevels
{
    // The weights: how hard a cell keeps to the contours (Keep) and to its neighbours (Even)
    const float KeepLand = 1f, EvenLand = 0.3f;
    const float KeepYard = 1f, EvenYard = 0.4f;
    const float EvenPaved = 3f;
    const float EvenStairs = 1.5f;
    const float KeepHouse = 0.5f, EvenHouse = 0.5f;
    const float EvenDeck = 6f;
    const float OverTunnel = 30f;
    const float EvenAtWall = 0.01f;     // across a wall, cliff or bank: free to jump
    const float Beside = 0.05f;         // between a street and the land or houses beside it
    const float MaxMove = 3f, MaxMoveTunnel = 5f;   // m: land at most this far from the contours' height
    const float MaxMoveStreet = 15f;    // m: a street (it may stand over a valley as a bridge)
    // A street keeps to the contours only where one is drawn across its paving (2026-12-11, Anders: "om du ser på
    // höjdkurvan på asfalten så vet du vilken lutning det är ... Om inte de stämmer överens, ja men då är det en bro.
    // Och då ... struntar i marken och bara kör höjdkurvan på vägarna"): between those it is evened out and straight,
    // whatever the land beside it does
    const float KeepOnContour = 6f, KeepOffStreet = 0.05f;   // off a contour: to the street's own evened-out height
    const float KeepStreetLand = 0.4f;  // ... but a street that is no bridge to the land's (evened out over some 10 m)
    const float KeepByWay = 0.04f;      // ... and by a tunnel's mouths less (evened out over some 20 m)
    const float Under = 4.0f;           // m: a tunnel's roof (TvWorldBuilder.TunnelRoof 3.4) and its slab over the ground at its mouths
    const float Pull = 40f;             // how hard a tunnel that lacks room pulls its street up and its mouths down
    const float BridgeContoursApart = 60f;   // m: contours up on bridges this close are on one bridge
    const float BridgeFromWay = 50f;    // m: a street this far along from the way under it may still be up on the bridge
    const float NearBridgeTag = 15f;    // m: a contour stretch this close to a tag line may be up on the bridge over it
    const double DeckContour = 30;      // m: a contour across a bridge from parapet to parapet is at most this long
    const float Reach = 30f;            // m: the land this far from the town's paving, stairs and tunnels is worked out too

    const byte Land = 0, Yard = 1, Paved = 2, Stairs = 3, House = 4, Deck = 5, Water = 6;

    public static TvHeights Apply(TvHeights g, WorldLayer layer, TvTown town, List<RunContourField.Line> contours, Action<string> log = null)
    {
        if (g == null || g.h == null || layer == null || town == null) return g;
        int C = g.cols, R = g.rows;
        float res = g.cell;
        int n = C * R;
        var kind = new byte[n];
        var wall = new bool[n];
        double E(int i) => g.minx + i * (double)res;
        double N(int j) => g.miny + j * (double)res;

        for (int j = 0; j < R; j++)
            for (int i = 0; i < C; i++)
            {
                int b = layer.At(E(i), N(j)) & WorldCell.BaseMask;
                kind[j * C + i] = b == WorldCell.Paved ? Paved : b == WorldCell.Building ? House : b == WorldCell.Water ? Water
                    : b == WorldCell.Plot ? Yard : Land;
            }

        var onContour = new bool[n];
        // The contours up on a bridge give the bridge's slope, not the ground's (RunContourField leaves them out of the
        // ground, 2026-12-11): no street is pinned to the ground there; the deck is evened out from its ends
        var tagList = new List<double[]>();
        foreach (float[] t in town.tags) { var d = new double[t.Length]; for (int q = 0; q < t.Length; q++) d[q] = t[q]; tagList.Add(d); }
        bool[] onBridge = contours != null ? RunContourField.OnBridges(contours, tagList) : null;
        // The contours up on bridges, each as the cells along it: they give the deck its slope (below)
        var bridgeContours = new List<List<int>>();
        if (contours != null)
            for (int li = 0; li < contours.Count; li++)
            {
                RunContourField.Line l = contours[li];
                if (!l.formLine && l.xy != null && onBridge[li])
                {
                    var cl = new List<int>();
                    Along(ToFloats(l.xy), res * 0.5f, (k, t, d) => cl.Add(k));
                    if (cl.Count > 0) bridgeContours.Add(cl);
                }
                if (l.formLine || l.xy == null || onBridge[li]) continue;
                for (int q = 0; q + 3 < l.xy.Length; q += 2)
                {
                    double e0 = l.xy[q], n0 = l.xy[q + 1], e1 = l.xy[q + 2], n1 = l.xy[q + 3];
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((e1 - e0) * (e1 - e0) + (n1 - n0) * (n1 - n0)) / (res * 0.4)));
                    for (int st = 0; st <= steps; st++)
                    {
                        double t = (double)st / steps;
                        int i = (int)Math.Round((e0 + (e1 - e0) * t - g.minx) / res), j = (int)Math.Round((n0 + (n1 - n0) * t - g.miny) / res);
                        if (i >= 0 && j >= 0 && i < C && j < R) onContour[j * C + i] = true;
                    }
                }
            }

        // Every cell within reach of a stretch (half: its half width)
        void Along(float[] xy, float half, Action<int, float, float> each)
        {
            for (int q = 0; q + 3 < xy.Length; q += 2)
            {
                float ax = xy[q], az = xy[q + 1], bx = xy[q + 2], bz = xy[q + 3];
                float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
                int i0 = (int)Math.Floor((Math.Min(ax, bx) - half - g.minx) / res), i1 = (int)Math.Ceiling((Math.Max(ax, bx) + half - g.minx) / res);
                int j0 = (int)Math.Floor((Math.Min(az, bz) - half - g.miny) / res), j1 = (int)Math.Ceiling((Math.Max(az, bz) + half - g.miny) / res);
                for (int j = Math.Max(0, j0); j <= Math.Min(R - 1, j1); j++)
                    for (int i = Math.Max(0, i0); i <= Math.Min(C - 1, i1); i++)
                    {
                        float px = (float)E(i), pz = (float)N(j);
                        float t = l2 > 1e-6f ? Math.Max(0f, Math.Min(1f, ((px - ax) * dx + (pz - az) * dz) / l2)) : 0f;
                        float qx = ax + dx * t - px, qz = az + dz * t - pz;
                        if (qx * qx + qz * qz <= half * half) each(j * C + i, t, (float)Math.Sqrt(qx * qx + qz * qz));
                    }
            }
        }

        for (int s = 0; s < town.stairs.Count; s++)
        {
            float w = s < town.stairWidths.Count && town.stairWidths[s] > 0.5f ? town.stairWidths[s] : 2f;
            Along(town.stairs[s], Math.Max(res * 0.6f, w / 2f), (k, t, d) => { if (kind[k] != Water) kind[k] = Stairs; });
        }
        for (int s = 0; s < town.bridges.Count; s++)
        {
            float w = s < town.bridgeWidths.Count && town.bridgeWidths[s] > 0.5f ? town.bridgeWidths[s] : 2.6f;
            Along(town.bridges[s], Math.Max(res * 0.6f, w / 2f), (k, t, d) => kind[k] = Deck);
        }
        foreach (WorldLine l in layer.lines)
        {
            switch (l.kind)
            {
                case WorldLineKind.Wall: case WorldLineKind.HighWall:
                case WorldLineKind.Cliff: case WorldLineKind.SmallCliff: case WorldLineKind.EarthBank:
                    break;
                default:
                    continue;
            }
            if (l.xy != null) Along(l.xy, res * 0.55f, (k, t, d) => wall[k] = true);
        }

        // The multi-level tag lines are the edge of a lower level: the height parts there too, and a little past their ends,
        // so the way out of a mouth does not ramp up round a tag's end onto the street over it (2026-12-11, Anders at
        // 2931,1609: "jag ska inte kunna gå upp på ovansidan ... det ska vara platt ner")
        // (and a bridge line across a tunnel's mouth, TvTownLoneLines: the same edge drawn without triangles)
        var levelEdges = new List<float[]>(town.tags);
        levelEdges.AddRange(town.mouthLines);
        // (by such an edge the contours' ground slopes down from the street to the lower road: no measure of what the
        // street stands over; see isBridge)
        var byMouthLine = new bool[n];
        foreach (float[] t in town.mouthLines) Along(t, 10f, (k, tt, d) => byMouthLine[k] = true);
        foreach (float[] t in levelEdges)
        {
            if (t == null || t.Length < 4) continue;
            float ax = t[0], az = t[1], bx = t[t.Length - 2], bz = t[t.Length - 1];
            float l = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (l < 0.3f) continue;
            float ux = (bx - ax) / l * 1.5f, uz = (bz - az) / l * 1.5f;
            var xy = (float[])t.Clone();
            xy[0] -= ux; xy[1] -= uz; xy[xy.Length - 2] += ux; xy[xy.Length - 1] += uz;
            // A long tag line runs along a whole raised road, not across a mouth. The 3D ground has no lower level there, so
            // the height parted with nothing to hold it: the street's whole slope was gathered in a sharp fold along the
            // line (2026-12-29, Anders on ML test at 2442,1778: "Varför är det inte jämnt sluttning här istället?").
            // It parts the ground only by a way or a hall that is really built under it
            if (TvTown.Length(t) > MouthTag)
            {
                for (int q = 0; q + 3 < xy.Length; q += 2)
                    if (ByWay(town, (xy[q] + xy[q + 2]) / 2f, (xy[q + 1] + xy[q + 3]) / 2f, Dist(xy[q], xy[q + 1], xy[q + 2], xy[q + 3]) / 2f))
                        Along(new[] { xy[q], xy[q + 1], xy[q + 2], xy[q + 3] }, res * 0.55f, (k, tt, d) => wall[k] = true);
                continue;
            }
            Along(xy, res * 0.55f, (k, tt, d) => wall[k] = true);
        }

        // A contour drawn across a bridge from parapet to parapet (a stretch of it between two walls or tag lines, short,
        // on paving) is the bridge's own: the ground under it is another level (RunContourField cuts contours at walls),
        // so it pins no street here; the deck is evened out from where it meets the streets at its ends (2026-12-11,
        // Anders on the Ponte di Carignano: "den här höjdkurvan ska ju räknas med var bron börjar och bron slutar"; the
        // contour across it at T1 was drawn on from the slope beside it, "2 olika kurvor som bara råkar mötas vid brons mur")
        if (contours != null)
        {
            bool AtWall(int k)
            {
                int ci = k % C, cj = k / C, reach = (int)Math.Ceiling(2f / res);
                for (int dj = -reach; dj <= reach; dj++)
                    for (int di = -reach; di <= reach; di++)
                    {
                        int x = ci + di, y = cj + dj;
                        if (x >= 0 && y >= 0 && x < C && y < R && wall[y * C + x]) return true;
                    }
                return false;
            }
            // Only up on a bridge: near a multi-level tag line (a way under it). A contour between two walls elsewhere
            // (a slope, a walled street) is the ground's and keeps its pin (2026-12-11, Anders: "det är bara broar som
            // inte räknas med. För broarnas höjdkurvor är speciella")
            var nearTag = new bool[n];
            foreach (float[] t in town.tags) if (t != null && t.Length >= 4) Along(t, NearBridgeTag, (k, tt, d) => nearTag[k] = true);
            var run = new List<int>();
            void Judge(bool closedByWall)
            {
                if (run.Count == 0) return;
                float len = run.Count * res * 0.4f;
                int paved = 0;
                bool byTag = false;
                foreach (int k in run) { if (kind[k] == Paved || kind[k] == Deck) paved++; byTag |= nearTag[k]; }
                if (closedByWall && byTag && len <= DeckContour && AtWall(run[0]) && AtWall(run[run.Count - 1]) && paved >= run.Count * 0.7f)
                {
                    foreach (int k in run) onContour[k] = false;
                    bridgeContours.Add(new List<int>(run));
                }
                run.Clear();
            }
            for (int li = 0; li < contours.Count; li++)
            {
                RunContourField.Line l = contours[li];
                if (l.formLine || l.xy == null || l.xy.Length < 4 || onBridge[li]) continue;
                run.Clear();
                int last = -1;
                for (int q = 0; q + 3 < l.xy.Length; q += 2)
                {
                    double e0 = l.xy[q], n0 = l.xy[q + 1], e1 = l.xy[q + 2], n1 = l.xy[q + 3];
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((e1 - e0) * (e1 - e0) + (n1 - n0) * (n1 - n0)) / (res * 0.4)));
                    for (int st = 0; st < steps; st++)
                    {
                        double t = (double)st / steps;
                        int i = (int)Math.Round((e0 + (e1 - e0) * t - g.minx) / res), j = (int)Math.Round((n0 + (n1 - n0) * t - g.miny) / res);
                        if (i < 0 || j < 0 || i >= C || j >= R) { Judge(false); continue; }
                        int k = j * C + i;
                        if (wall[k]) { Judge(true); continue; }
                        if (k != last) run.Add(k);
                        last = k;
                    }
                }
                Judge(true);
            }
        }

        // The tunnels and halls: the street over each, and the ground at its mouths
        var tops = new List<int[]>();
        // The map's tunnels (tagged, not a wide opening): the street out of each mouth, and the cells over its middle
        var levelTunnels = new List<(int[] a, int[] b, int[] mid, float len, int s, float[] ends, float[] line)>();
        // Each tunnel's footprint (its number + 1) and where along it a cell lies: a link from the street over a tunnel to
        // a cell past its mouth is no link (that is the way under it, a level lower)
        var foot = new int[n];
        var nearFoot = new bool[n];         // within 2.5 m of a footprint: a contour there is the ground at its mouth
        var past = new List<(int k, int s)>();
        var mouths = new List<int[]>();
        var reach = new List<float[]>();     // what the town is: worked out this far round it
        var overWay = new List<int>();       // the cells over a way under something (a tunnel, a hall), and those just out of it
        var outWay = new List<int>();
        for (int s = 0; s < town.tunnels.Count; s++)
        {
            float[] xy = town.tunnels[s];
            int flags = s < town.tunnelFlags.Count ? town.tunnelFlags[s] : 0;
            if (xy == null || xy.Length < 4 || (flags & (TvTown.TunnelSunk | TvTown.TunnelHallGap)) != 0) continue;
            // (a branch of another way under: its end is down in that one, not out on the street)
            if (town.branches.Contains(xy)) continue;
            float ax = xy[0], az = xy[1], bx = xy[xy.Length - 2], bz = xy[xy.Length - 1];
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (len < 2f || len > 80f) continue;
            float w = s < town.tunnelWidths.Count && town.tunnelWidths[s] > 0.5f ? town.tunnelWidths[s] : 3.2f;
            float half = Math.Max(1.2f, Math.Min(20f, w / 2f));
            float ux = (bx - ax) / len, uz = (bz - az) / len;
            int sNo = s + 1;
            // (a bent one: along its own line, its mouths facing the way its ends run)
            bool bent = xy.Length > 4;
            float ia = ux, ja = uz, ib = ux, jb = uz;
            if (bent)
            {
                TvTown.EndWays(xy, out ia, out ja, out ib, out jb);
                len = TvTown.Length(xy);
            }
            // Every cell within reach of it, and how far along it as a share of its length
            void Over(float reachOut, Action<int, float, float> each)
            {
                if (!bent) { Along(new[] { ax, az, bx, bz }, reachOut, each); return; }
                var best = new Dictionary<int, (float t, float d)>();
                float done = 0f;
                for (int q = 0; q + 3 < xy.Length; q += 2)
                {
                    float l = (float)Math.Sqrt((xy[q + 2] - xy[q]) * (xy[q + 2] - xy[q]) + (xy[q + 3] - xy[q + 1]) * (xy[q + 3] - xy[q + 1]));
                    float from = done;
                    Along(new[] { xy[q], xy[q + 1], xy[q + 2], xy[q + 3] }, reachOut, (k, t, d) =>
                    {
                        if (!best.TryGetValue(k, out var was) || d < was.d) best[k] = ((from + t * l) / len, d);
                    });
                    done += l;
                }
                foreach (var hit in best) each(hit.Key, hit.Value.t, hit.Value.d);
            }
            Over(half, (k, t, d) => { if (t > 0.02f && t < 0.98f) foot[k] = sNo; });
            Over(half + 2.5f, (k, t, d) => nearFoot[k] = true);
            if (bent)
            {
                Along(new[] { ax - ia * res * 1.5f, az - ja * res * 1.5f, ax, az }, half, (k, t, d) => { if (((float)E(k % C) - ax) * ia + ((float)N(k / C) - az) * ja < 0f) past.Add((k, sNo)); });
                Along(new[] { bx, bz, bx + ib * res * 1.5f, bz + jb * res * 1.5f }, half, (k, t, d) => { if (((float)E(k % C) - bx) * ib + ((float)N(k / C) - bz) * jb > 0f) past.Add((k, sNo)); });
            }
            else Along(new[] { ax - ux * res * 1.5f, az - uz * res * 1.5f, bx + ux * res * 1.5f, bz + uz * res * 1.5f }, half, (k, t, d) =>
            {
                float along = ((float)E(k % C) - ax) * ux + ((float)N(k / C) - az) * uz;
                if (along < 0f || along > len) past.Add((k, sNo));
            });
            var top = new List<int>();
            int street = 0;
            Over(half, (k, t, d) =>
            {
                if (t <= 0.2f || t >= 0.8f) return;
                top.Add(k);
                if (kind[k] == Paved || kind[k] == Stairs || kind[k] == Deck) street++;
            });
            overWay.AddRange(top);
            foreach (float sign in new[] { -1f, 1f })
            {
                float ex = sign < 0f ? ax : bx, ez = sign < 0f ? az : bz, vx = sign < 0f ? ia : ib, vz = sign < 0f ? ja : jb;
                Along(new[] { ex + vx * sign * 2f, ez + vz * sign * 2f, ex + vx * sign * 4.5f, ez + vz * sign * 4.5f }, half * 0.7f, (k, t, d) => outWay.Add(k));
            }
            // A wide opening under a bridge keeps the land under it as the contours give it (TvWorldBuilder.WideOpening)
            if (half > 4f && (flags & TvTown.TunnelTagged) != 0) continue;
            if ((flags & TvTown.TunnelTagged) != 0 && len >= 10f)
            {
                var ma = new List<int>();
                var mb = new List<int>();
                Along(new[] { ax - ia * 6f, az - ja * 6f, ax - ia * 1.5f, az - ja * 1.5f }, half * 0.7f, (k, t, d) => { if (!wall[k] && kind[k] != House && kind[k] != Water) ma.Add(k); });
                Along(new[] { bx + ib * 1.5f, bz + jb * 1.5f, bx + ib * 6f, bz + jb * 6f }, half * 0.7f, (k, t, d) => { if (!wall[k] && kind[k] != House && kind[k] != Water) mb.Add(k); });
                // (stairs at a mouth or inside: a way that climbs on purpose, left to climb)
                bool steps = false;
                Along(new[] { ax - ia * 3f, az - ja * 3f, bent ? ax : bx + ux * 3f, bent ? az : bz + uz * 3f }, half, (k, t, d) => { if (kind[k] == Stairs) steps = true; });
                if (bent)
                {
                    Over(half, (k, t, d) => { if (kind[k] == Stairs) steps = true; });
                    Along(new[] { bx, bz, bx + ib * 3f, bz + jb * 3f }, half, (k, t, d) => { if (kind[k] == Stairs) steps = true; });
                }
                if (ma.Count > 0 && mb.Count > 0 && !steps) levelTunnels.Add((ma.ToArray(), mb.ToArray(), top.ToArray(), len, s, new[] { ax, az, bx, bz, ux, uz }, xy));
            }
            // Only a street over it is lifted: a way under a house (the map's grey-white over a dotted tunnel) has the
            // house's own storey for its roof
            bool underHouse = street < top.Count / 2;
            foreach (float sign in new[] { -1f, 1f })
            {
                float ex = sign < 0f ? ax : bx, ez = sign < 0f ? az : bz, vx = sign < 0f ? ia : ib, vz = sign < 0f ? ja : jb;
                var m = new List<int>();
                Along(new[] { ex + vx * sign * 2f, ez + vz * sign * 2f, ex + vx * sign * 4.5f, ez + vz * sign * 4.5f }, half * 0.7f,
                      (k, t, d) => { if (kind[k] != House && kind[k] != Water) m.Add(k); });
                // The street over it near this mouth (a long tunnel climbs: 2026-12-11, ML test T0, a covered stair up under
                // the end of the Carignano bridge, its upper mouth at the street beyond: the bridge over that mouth must
                // clear it, not the middle of the stair far below)
                var near = new List<int>();
                if (len > 12f)
                {
                    float t0 = sign < 0f ? 1f / len : (len - 7f) / len, t1 = sign < 0f ? 7f / len : 1f - 1f / len;
                    // (and the street round it there, so the street is lifted as a whole, not a step at the tunnel's edge:
                    // 2026-12-11, Anders: "Jag vill ju ha det platt. Jag vill inte ha såna hack")
                    Over(half + 6f, (k, t, d) => { if (t >= t0 && t <= t1 && Street(k) && !wall[k]) near.Add(k); });
                }
                if (underHouse && near.Count < 3) continue;
                int[] over = near.Count >= 3 ? near.ToArray() : top.ToArray();
                if (over.Length > 0 && m.Count > 0) { tops.Add(over); mouths.Add(m.ToArray()); }
            }
        }
        foreach (TvTown.Hall hall in town.halls)
        {
            var top = new List<int>();
            float[] ring = hall.ring;
            if (ring == null || ring.Length < 6) continue;
            float lx = float.MaxValue, hx = float.MinValue, lz = float.MaxValue, hz = float.MinValue;
            for (int q = 0; q + 1 < ring.Length; q += 2) { lx = Math.Min(lx, ring[q]); hx = Math.Max(hx, ring[q]); lz = Math.Min(lz, ring[q + 1]); hz = Math.Max(hz, ring[q + 1]); }
            for (int j = Math.Max(0, (int)((lz - g.miny) / res)); j <= Math.Min(R - 1, (int)((hz - g.miny) / res) + 1); j++)
                for (int i = Math.Max(0, (int)((lx - g.minx) / res)); i <= Math.Min(C - 1, (int)((hx - g.minx) / res) + 1); i++)
                    if (Inside(ring, (float)E(i), (float)N(j))) top.Add(j * C + i);
            if (top.Count == 0) continue;
            overWay.AddRange(top);
            foreach (float[] gap in hall.gaps)
            {
                // middle x, z, width, out x, z
                float ox = gap[3], oz = gap[4], ol = (float)Math.Sqrt(ox * ox + oz * oz);
                if (ol < 1e-3f) continue;
                ox /= ol; oz /= ol;
                var m = new List<int>();
                Along(new[] { gap[0] + ox * 2.5f, gap[1] + oz * 2.5f, gap[0] + ox * 5f, gap[1] + oz * 5f }, Math.Max(1.2f, gap[2] * 0.35f),
                      (k, t, d) => { if (kind[k] != House && kind[k] != Water) m.Add(k); });
                if (m.Count > 0) { tops.Add(top.ToArray()); mouths.Add(m.ToArray()); }
            }
        }

        // Worked out: within reach of the paving, stairs, decks and tunnels (the rest keeps the contours as they are)
        var dist = new float[n];
        for (int k = 0; k < n; k++) dist[k] = kind[k] == Paved || kind[k] == Stairs || kind[k] == Deck ? 0f : float.MaxValue;
        foreach (int[] t in tops) foreach (int k in t) dist[k] = 0f;
        Chamfer(dist, C, R, res);
        var active = new List<int>();
        for (int k = 0; k < n; k++)
        {
            int i = k % C, j = k / C;
            if (dist[k] <= Reach && kind[k] != Water && i > 0 && j > 0 && i < C - 1 && j < R - 1) active.Add(k);
        }
        if (active.Count == 0) return g;

        float KeepOf(int k) => wall[k] ? 1f : kind[k] switch
        {
            Paved or Stairs or Deck => onContour[k] && !nearFoot[k] ? KeepOnContour : KeepOffStreet, House => KeepHouse, Yard => KeepYard, _ => KeepLand
        };
        float EvenOf(int k) => kind[k] switch
        {
            Paved => EvenPaved, Stairs => EvenStairs, House => EvenHouse, Deck => EvenDeck, Yard => EvenYard, Water => 0f, _ => EvenLand
        };
        // Far from the worked-out land the weight to the contours grows, so the edge of it fades into the rest
        var keep = new float[n];
        var even = new float[n];
        foreach (int k in active)
        {
            keep[k] = KeepOf(k) + Math.Max(0f, dist[k] - Reach * 0.6f) / (Reach * 0.4f) * 2f;
            even[k] = EvenOf(k);
        }
        // A street and the land beside it hold on to each other only loosely: the paving may stand over the land falling
        // away beside it (Anders: "den kan ju sväva ... den kan sticka rakt. Medan marken slutar nerför under bron")
        bool Street(int k) => kind[k] == Paved || kind[k] == Stairs || kind[k] == Deck;
        // Contours this steep between two cells (more than 1 in 2.5) are a drop the map draws no wall for: two levels,
        // not one street to even out
        float steep = res * 0.4f;
        float Link(int a, int b) => wall[a] || wall[b] || !(Street(a) && Street(b)) && Math.Abs(g.h[a] - g.h[b]) > steep ? EvenAtWall
            : Street(a) != Street(b) ? Beside
            // The street along a tunnel is its roof: straight, as its slab is (TvWorldBuilderBridgeDecks)
            : foot[a] > 0 && foot[a] == foot[b] ? OverTunnel

            : Math.Min(even[a] > 0f ? even[a] : EvenOf(a), even[b] > 0f ? even[b] : EvenOf(b));

        // The link of each cell to its east and its north neighbour (none to water)
        var linkE = new float[n];
        var linkN = new float[n];
        for (int k = 0; k < n; k++)
        {
            int i = k % C, j = k / C;
            if (kind[k] == Water) continue;
            if (i < C - 1 && kind[k + 1] != Water) linkE[k] = Link(k, k + 1);
            if (j < R - 1 && kind[k + C] != Water) linkN[k] = Link(k, k + C);
        }
        // Past a mouth: no link to the street over the tunnel
        var isPast = new HashSet<long>();
        foreach (var (k, sNo) in past) isPast.Add((long)k * 4096 + sNo);
        bool Past(int a, int b) => foot[a] > 0 && foot[b] != foot[a] && isPast.Contains((long)b * 4096 + foot[a]);
        int cut = 0;
        for (int k = 0; k < n; k++)
        {
            int i = k % C, j = k / C;
            if (i < C - 1 && linkE[k] > 0f && (Past(k, k + 1) || Past(k + 1, k))) { linkE[k] = 0f; cut++; }
            if (j < R - 1 && linkN[k] > 0f && (Past(k, k + C) || Past(k + C, k))) { linkN[k] = 0f; cut++; }
        }

        // The streets on their own (2026-12-11, Anders: "om du ser på höjdkurvan på asfalten så vet du vilken lutning det
        // är ... Om inte de stämmer överens, ja men då är det en bro"): each street cell evened out between the contours
        // drawn across the paving, linked to nothing but other street cells. Where that differs from the land's contours
        // by more than a metre and a half the street is a bridge: it lets go of the land beside it
        bool Pin(int k)
        {
            // (A contour over a tunnel is the ground in it, seen through the opening: not the street's)
            if (!onContour[k] || wall[k] || nearFoot[k]) return false;
            int i = k % C, j = k / C;
            return i > 0 && j > 0 && i < C - 1 && j < R - 1 && !wall[k - 1] && !wall[k + 1] && !wall[k - C] && !wall[k + C];
        }
        var sh = (float[])g.h.Clone();
        var streetCells = new List<int>();
        foreach (int k in active) if (Street(k) && !Pin(k)) streetCells.Add(k);
        int[] sc = streetCells.ToArray();
        float SL(float w, int a, int b) => w > 0f && Street(b) && w > EvenAtWall ? w : 0f;
        for (int it = 0; it < 500; it++)
            foreach (int k in sc)
            {
                float we = SL(linkE[k], k, k + 1), ww = SL(linkE[k - 1], k, k - 1), wn = SL(linkN[k], k, k + C), ws = SL(linkN[k - C], k, k - C);
                float sw = we + ww + wn + ws;
                if (sw <= 1e-6f) continue;
                float v = (we * sh[k + 1] + ww * sh[k - 1] + wn * sh[k + C] + ws * sh[k - C]) / sw;
                sh[k] += 1.85f * (v - sh[k]);
            }
        // A bridge's own contours give its slope (2026-12-11, Anders: "jag vill ju att kurvorna längs med bron ska
        // styra ... om den är platt och sen så blir den väldigt hög på slutet ... vill jag att den ska ha den formen"):
        // the contours up on one bridge, in the order the streets alone put them, an equal step apart from the lowest to the
        // highest, then the streets evened out again between them
        if (bridgeContours.Count >= 2)
        {
            int B = bridgeContours.Count;
            var cx = new float[B]; var cy = new float[B]; var mean = new float[B];
            for (int b = 0; b < B; b++)
            {
                double sx = 0, sy = 0, sz = 0; int m = 0;
                foreach (int k in bridgeContours[b]) if (Street(k)) { sx += k % C; sy += k / C; sz += sh[k]; m++; }
                if (m == 0) { mean[b] = float.NaN; continue; }
                cx[b] = (float)(sx / m * res); cy[b] = (float)(sy / m * res); mean[b] = (float)(sz / m);
            }
            var grp = new int[B];
            for (int b = 0; b < B; b++) grp[b] = b;
            int Root(int b) { while (grp[b] != b) b = grp[b] = grp[grp[b]]; return b; }
            for (int a = 0; a < B; a++)
                for (int b = a + 1; b < B; b++)
                    if (!float.IsNaN(mean[a]) && !float.IsNaN(mean[b])
                        && (cx[a] - cx[b]) * (cx[a] - cx[b]) + (cy[a] - cy[b]) * (cy[a] - cy[b]) <= BridgeContoursApart * BridgeContoursApart)
                        grp[Root(a)] = Root(b);
            var fixedSh = new HashSet<int>();
            var groups = new Dictionary<int, List<int>>();
            for (int b = 0; b < B; b++) if (!float.IsNaN(mean[b])) { int r = Root(b); if (!groups.TryGetValue(r, out var gl)) groups[r] = gl = new List<int>(); gl.Add(b); }
            int shaped = 0;
            foreach (var gl in groups.Values)
            {
                if (gl.Count < 2) continue;
                gl.Sort((a, b) => mean[a].CompareTo(mean[b]));
                float lo = mean[gl[0]], hi = mean[gl[gl.Count - 1]];
                // A bridge the streets give no slope is level: its contours are one, drawn twice
                if (hi - lo < 0.5f) continue;
                // Equal steps from the lowest to the highest: the deck climbs as much between each two of its
                // contours, steeply where they lie close, gently where they lie far apart, and meets its ends as before
                float step = (hi - lo) / (gl.Count - 1);
                for (int q = 0; q < gl.Count; q++)
                {
                    float level = lo + q * step;
                    foreach (int k in bridgeContours[gl[q]]) if (Street(k) && !wall[k]) { sh[k] = level; fixedSh.Add(k); }
                }
                shaped++;
            }
            if (fixedSh.Count > 0)
            {
                var free = new List<int>();
                foreach (int k in sc) if (!fixedSh.Contains(k)) free.Add(k);
                int[] sc2 = free.ToArray();
                for (int it = 0; it < 500; it++)
                    foreach (int k in sc2)
                    {
                        float we = SL(linkE[k], k, k + 1), ww = SL(linkE[k - 1], k, k - 1), wn = SL(linkN[k], k, k + C), ws = SL(linkN[k - C], k, k - C);
                        float sw = we + ww + wn + ws;
                        if (sw <= 1e-6f) continue;
                        float v = (we * sh[k + 1] + ww * sh[k - 1] + wn * sh[k + C] + ws * sh[k - C]) / sw;
                        sh[k] += 1.85f * (v - sh[k]);
                    }
                log?.Invoke($"town levels: {shaped} bridges shaped by their own contours");
            }
        }
        // (only a street standing over the land is a bridge: one the streets alone would put under the land is a
        // street among houses whose own contours are not drawn, and keeps to the land's; 2026-12-11, Anders at
        // 2954,1649: a heap in an alley, the north half of it let down 3 m to another street's level)
        var isBridge = new bool[n];
        foreach (int k in sc) if (sh[k] - g.h[k] > 1.5f) isBridge[k] = true;
        // A bridge has room under it somewhere: a stretch of street the streets alone put over the land, but nowhere a
        // roof and a slab over it, is no bridge, only paving the streets' few contours could not hold (2026-12-11,
        // Anders: "där kartan är flack ska kartan vara flack"; ML test 3039,1615, a walled yard on flat land lifted
        // 2-3 m to the street beyond its gate, with pits where the land's height showed through)
        {
            var seen = new bool[n];
            var stack = new Stack<int>();
            var part = new List<int>();
            foreach (int k0 in sc)
            {
                if (!isBridge[k0] || seen[k0]) continue;
                part.Clear();
                seen[k0] = true;
                stack.Push(k0);
                float most = 0f;
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    part.Add(k);
                    if (!byMouthLine[k]) most = Math.Max(most, sh[k] - g.h[k]);
                    foreach (int q in new[] { k - 1, k + 1, k - C, k + C })
                        if (q > 0 && q < n && isBridge[q] && !seen[q]) { seen[q] = true; stack.Push(q); }
                }
                if (most < Under) foreach (int k in part) isBridge[k] = false;
            }
        }
        // And it is the street over a way the map draws under it (a tunnel or a hall, from its multi-level tags), no
        // farther along the street from that way than a bridge is long, and nearer to it than to the way's own mouths: the
        // yard outside a mouth is the level below (2026-12-12, Anders at 3007,1619 and 3021,1625: "den ska ju bara vara rakt
        // in ... samma nivå"; a flat yard at 23 m stood at 28, and streets with nothing under them up to 30 m over the land)
        {
            var d = new float[n];
            var under = new bool[n];
            for (int k = 0; k < n; k++) d[k] = float.MaxValue;
            var q = new Queue<int>();
            foreach (int k in outWay) if (!wall[k] && foot[k] == 0 && d[k] != 0f) { d[k] = 0f; under[k] = true; q.Enqueue(k); }
            foreach (int k in overWay) if (Street(k) && !wall[k] && d[k] != 0f) { d[k] = 0f; q.Enqueue(k); }
            while (q.Count > 0)
            {
                int k = q.Dequeue();
                if (d[k] + res > BridgeFromWay) continue;
                void Step(int to, float link)
                {
                    if (link <= EvenAtWall || d[to] != float.MaxValue || !Street(to) || wall[to]) return;
                    d[to] = d[k] + res; under[to] = under[k]; q.Enqueue(to);
                }
                Step(k + 1, linkE[k]); Step(k - 1, linkE[k - 1]); Step(k + C, linkN[k]); Step(k - C, linkN[k - C]);
            }
            foreach (int k in sc) if (isBridge[k] && (d[k] == float.MaxValue || under[k])) isBridge[k] = false;
        }
        var target = (float[])g.h.Clone();
        int bridgeCells = 0;
        foreach (int k in sc) if (isBridge[k]) { target[k] = sh[k]; bridgeCells++; }
        bool Bridge(int k) => isBridge[k];
        // Paving that is no bridge keeps to the land as the contours give it, evened out only over a few metres: where
        // the map is flat the street is flat (it was let go of the land, KeepOffStreet, and evened out over hundreds of
        // metres from the few contours drawn across paving)
        // (near a tunnel's mouth less so: the street comes down to it, or up over it, along its length, not in a pit)
        var toWay = new float[n];
        for (int k = 0; k < n; k++) toWay[k] = float.MaxValue;
        foreach (int[] t in tops) foreach (int k in t) toWay[k] = 0f;
        foreach (int[] t in mouths) foreach (int k in t) toWay[k] = 0f;
        Chamfer(toWay, C, R, res);
        foreach (int k in active)
            if (Street(k) && !isBridge[k])
                keep[k] = Math.Max(keep[k], KeepByWay + (KeepStreetLand - KeepByWay) * Math.Max(0f, Math.Min(1f, (toWay[k] - 15f) / 15f)));
        foreach (int k in active)
        {
            int i = k % C, j = k / C;
            if (i < C - 1 && Street(k) != Street(k + 1) && (Bridge(k) || Bridge(k + 1))) linkE[k] = Math.Min(linkE[k], EvenAtWall);
            if (j < R - 1 && Street(k) != Street(k + C) && (Bridge(k) || Bridge(k + C))) linkN[k] = Math.Min(linkN[k], EvenAtWall);
            if (i > 0 && Street(k) != Street(k - 1) && (Bridge(k) || Bridge(k - 1))) linkE[k - 1] = Math.Min(linkE[k - 1], EvenAtWall);
            if (j > 0 && Street(k) != Street(k - C) && (Bridge(k) || Bridge(k - C))) linkN[k - C] = Math.Min(linkN[k - C], EvenAtWall);
        }
        log?.Invoke($"town levels: {cut} links cut at tunnel mouths, {bridgeCells} street cells over the land (bridges)");

        int[] act = active.ToArray();
        float[] h0 = target;
        var h = (float[])target.Clone();
        var pullW = new float[n];
        var pullT = new float[n];
        int lifted = 0;
        const float Omega = 1.85f;
        // (Once short of room a tunnel stays held: each round its street and mouths are pulled half the shortfall each,
        // on the heights as they then stand, so they meet at its full height instead of swinging past it and back)
        var held = new bool[tops.Count];
        // What the tunnels got of room is held through all that is evened out after this (2026-12-12: it was let go again,
        // and 80 of ML test's 99 mouths lacked their height; the ground was dug to a pit at the mouth instead, and the way
        // ran level out onto the roof; Anders at 2932,1609: "man kan springa upp på toppen av bron. Men det är inte tanken")
        void Hold()
        {
            Array.Clear(pullW, 0, n);
            Array.Clear(pullT, 0, n);
            for (int q = 0; q < tops.Count; q++)
            {
                if (!held[q]) continue;
                foreach (int k in tops[q]) { pullW[k] += Pull; pullT[k] += Pull * h[k]; }
                foreach (int k in mouths[q]) { pullW[k] += Pull; pullT[k] += Pull * h[k]; }
            }
        }
        for (int round = 0; round < 6; round++)
        {
            // Each tunnel that lacks room pulls its street up and its mouths down (on the heights as they now stand)
            Array.Clear(pullW, 0, n);
            Array.Clear(pullT, 0, n);
            int short_ = 0;
            for (int q = 0; q < tops.Count; q++)
            {
                float top = Mean(h, tops[q]), mouth = Mean(h, mouths[q]);
                float lack = Under - (top - mouth);
                if (!held[q])
                {
                    if (lack <= 0.05f) continue;
                    // More than a storey short: the map's heights there are not this tunnel's (left as they are)
                    if (lack > 6f) continue;
                    held[q] = true;
                }
                if (lack > 0.05f) short_++;
                float up = Math.Max(0f, lack) / 2f;
                foreach (int k in tops[q]) { pullW[k] += Pull; pullT[k] += Pull * (h[k] + up); }
                foreach (int k in mouths[q]) { pullW[k] += Pull; pullT[k] += Pull * (h[k] - up); }
            }
            if (round == 0) lifted = short_;
            if (round > 0 && short_ == 0) break;
            for (int it = 0; it < (round == 0 ? 120 : 80); it++)
            {
                for (int a = 0; a < act.Length; a++)
                {
                    int k = act[a];
                    float we = linkE[k], ww = linkE[k - 1], wn = linkN[k], ws = linkN[k - C];
                    float sw = keep[k] + pullW[k] + we + ww + wn + ws;
                    if (sw <= 1e-6f) continue;
                    float st = keep[k] * h0[k] + pullT[k] + we * h[k + 1] + ww * h[k - 1] + wn * h[k + C] + ws * h[k - C];
                    float v = st / sw;
                    float nv = h[k] + Omega * (v - h[k]);
                    // Never far from the contours: a street is evened out, not moved to another level
                    float lim = Street(k) ? MaxMoveStreet : pullW[k] > 0f ? MaxMoveTunnel : MaxMove;
                    h[k] = nv < h0[k] - lim ? h0[k] - lim : nv > h0[k] + lim ? h0[k] + lim : nv;
                }
            }
        }
        // Each bridge (a stretch of street standing off the land) made one straight, even deck: a plane through its
        // heights, then the streets and land round it evened out to it again (2026-12-11, Anders on the Carignano bridge:
        // "Jag vill ju ha det platt. Jag vill inte ha såna hack")
        {
            var comp = new int[n];
            var stack = new Stack<int>();
            // The deck: the street standing off the land, and the street between such stretches (up to 12 m from them,
            // not past a wall), so the bits between a bridge's openings belong to it too
            var deckDist = new float[n];
            for (int k = 0; k < n; k++) deckDist[k] = float.MaxValue;
            var queue = new Queue<int>();
            foreach (int k in act) if (Bridge(k) && !wall[k]) { deckDist[k] = 0f; queue.Enqueue(k); }
            while (queue.Count > 0)
            {
                int k = queue.Dequeue();
                if (deckDist[k] + res > 12f) continue;
                foreach (int q in new[] { k - 1, k + 1, k - C, k + C })
                    if (q > 0 && q < n && deckDist[q] == float.MaxValue && Street(q) && !wall[q] && dist[q] <= Reach)
                    { deckDist[q] = deckDist[k] + res; queue.Enqueue(q); }
            }
            bool OnDeck(int k) => deckDist[k] <= 12f;
            var cells = new List<int>();
            int planes = 0;
            foreach (int k0 in act)
            {
                if (comp[k0] != 0 || !Bridge(k0) || wall[k0]) continue;
                cells.Clear();
                comp[k0] = 1;
                stack.Push(k0);
                int ilo = int.MaxValue, ihi = int.MinValue, jlo = int.MaxValue, jhi = int.MinValue;
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    cells.Add(k);
                    int i = k % C, j = k / C;
                    ilo = Math.Min(ilo, i); ihi = Math.Max(ihi, i); jlo = Math.Min(jlo, j); jhi = Math.Max(jhi, j);
                    foreach (int q in new[] { k - 1, k + 1, k - C, k + C })
                        if (q > 0 && q < n && comp[q] == 0 && OnDeck(q)) { comp[q] = 1; stack.Push(q); }
                }
                if (cells.Count < 12) continue;
                // Longer than wide: a street along its own line, however it bends: level across, and one even slope along it
                // (2026-12-12, Anders on the Carignano bridge: "det får gärna vara lutning, men det ska inte vara buckligt"; a
                // plane through the whole of it leaned 8 % across the street, where the bridge bends)
                if (AlongBridge(cells, h, C, R, res))
                {
                    foreach (int k in cells) comp[k] = 2;
                    planes++;
                    continue;
                }
                if ((ihi - ilo) * res > 200f || (jhi - jlo) * res > 200f) continue;
                // Least squares: h = a + b x + c y
                double ox = ilo, oy = jlo, s1 = 0, sx = 0, sy = 0, sxx = 0, sxy = 0, syy = 0, sz = 0, sxz = 0, syz = 0;
                foreach (int k in cells)
                {
                    double x = k % C - ox, y = k / C - oy, z = h[k];
                    s1 += 1; sx += x; sy += y; sxx += x * x; sxy += x * y; syy += y * y; sz += z; sxz += x * z; syz += y * z;
                }
                double[,] M = { { s1, sx, sy }, { sx, sxx, sxy }, { sy, sxy, syy } };
                double[] B = { sz, sxz, syz };
                double det = Det3(M);
                if (Math.Abs(det) < 1e-6) continue;
                double pa = Det3(Swap(M, 0, B)) / det, pb = Det3(Swap(M, 1, B)) / det, pc = Det3(Swap(M, 2, B)) / det;
                double rms = 0;
                foreach (int k in cells) { double d = h[k] - (pa + pb * (k % C - ox) + pc * (k / C - oy)); rms += d * d; }
                rms = Math.Sqrt(rms / cells.Count);
                // (a street network that only stands off the land here and there is no one bridge: left as it is)
                if (rms > 1.2) continue;
                foreach (int k in cells) { h[k] = (float)(pa + pb * (k % C - ox) + pc * (k / C - oy)); comp[k] = 2; }
                planes++;
            }
            // The rest evened out to the decks again (the decks held)
            Hold();
            for (int it = 0; it < 60; it++)
                foreach (int k in act)
                {
                    if (comp[k] == 2) continue;
                    float we = linkE[k], ww = linkE[k - 1], wn = linkN[k], ws = linkN[k - C];
                    float sw = keep[k] + pullW[k] + we + ww + wn + ws;
                    if (sw <= 1e-6f) continue;
                    float v = (keep[k] * h0[k] + pullT[k] + we * h[k + 1] + ww * h[k - 1] + wn * h[k + C] + ws * h[k - C]) / sw;
                    float nv = h[k] + Omega * (v - h[k]);
                    float lim = Street(k) ? MaxMoveStreet : MaxMoveTunnel;
                    h[k] = nv < h0[k] - lim ? h0[k] - lim : nv > h0[k] + lim ? h0[k] + lim : nv;
                }
            log?.Invoke($"town levels: {planes} bridges made one even deck");
        }

        // A tunnel under a house runs nearly level: its two mouths at most 1 in 20 apart (2026-12-11, Anders on ML test T0,
        // A and C: "det här är bara en tunnel under ett hus ... A och C ska ha samma höjd ... ingen trappa"; "max 5 %").
        // The higher mouth's side is let down, the most at the mouth and less and less further out (1 in 12 more at most
        // on the ways there), so a street running to it comes down gently ("när det kommer långt från öster in mot C så
        // måste det gå svagt nerför"). Not where stairs meet a mouth, nor where the way climbs more than 1 in 3 (a stair way)
        float[] lh = null;   // the land under the bridges, where a way under them was evened (else g's own)
        var before = (float[])h.Clone();
        foreach (var lt in levelTunnels)
        {
            int over = 0;
            foreach (int k in lt.mid) if (Bridge(k)) over++;
            // Under a bridge the way may climb as a street may, 1 in 8, and no more: the higher side comes down to it
            // (the whole side, walls and yards with the streets, not a street sunk between the blocks beside it)
            // (2026-12-11, Anders on T9/T10 under the Carignano bridge: "hellre sänka östra sidan" than raise the square)
            bool underBridge = over * 2 >= lt.mid.Length;
            float ya = Mean(h, lt.a), yb = Mean(h, lt.b), allow = lt.len * (underBridge ? 0.125f : 0.05f);
            // (a street standing well over both mouths is a bridge over it, whatever the contours under it say)
            if (!underBridge && lt.mid.Length > 0 && Mean(h, lt.mid) >= Math.Max(ya, yb) + 2f) continue;
            if (Math.Abs(ya - yb) <= allow + 0.1f) continue;
            bool aHigh = ya > yb;
            float drop = Math.Abs(ya - yb) - allow;
            // (under a bridge at most a storey: more, and it is the land's own slope the way climbs; 2026-12-12, ML test
            // 1930,3981: 80 m of hillside let down 7 m for one short way)
            if (drop > (underBridge ? Under : 12f) || (!underBridge && drop > lt.len * 0.3f)) continue;
            // (only on the mouth's own side, from the tunnel's middle out: never round to the other side)
            float[] en = lt.ends;
            float mx = aHigh ? en[0] : en[2], mz = aHigh ? en[1] : en[3], sx = aHigh ? -en[4] : en[4], sz = aHigh ? -en[5] : en[5];
            if (lt.line.Length > 4)
            {
                // (a bent one: out of that mouth the way it faces)
                TvTown.EndWays(lt.line, out float ia, out float ja, out float ib, out float jb);
                sx = aHigh ? -ia : ib; sz = aHigh ? -ja : jb;
            }
            bool Out(int c) => ((float)E(c % C) - mx) * sx + ((float)N(c / C) - mz) * sz > -lt.len * 0.5f;
            float spread = drop / 0.08f;
            var dd = new float[n];
            for (int k = 0; k < n; k++) dd[k] = float.MaxValue;
            var q = new Queue<int>();
            foreach (int k in aHigh ? lt.a : lt.b) { dd[k] = 0f; q.Enqueue(k); }
            var inMid = new HashSet<int>(lt.mid);
            while (q.Count > 0)
            {
                int k = q.Dequeue();
                if (dd[k] + res > spread) continue;
                foreach (int nb in new[] { k - 1, k + 1, k - C, k + C })
                    if (nb > 0 && nb < n && dd[nb] == float.MaxValue && (underBridge || !wall[nb]) && !Bridge(nb) && Out(nb) && kind[nb] != Water && !inMid.Contains(nb) && dist[nb] <= Reach)
                    { dd[nb] = dd[k] + res; q.Enqueue(nb); }
            }
            // (the walls in it go down with it, not left standing as spikes; two cells in from what the way reached)
            for (int pass = 0; pass < 2; pass++)
            {
                var add = new List<(int k, float d)>();
                for (int k = C + 1; k < n - C - 1; k++)
                {
                    if (dd[k] != float.MaxValue || Bridge(k) || !Out(k) || inMid.Contains(k) || kind[k] == Water) continue;
                    float m = Math.Min(Math.Min(dd[k - 1], dd[k + 1]), Math.Min(dd[k - C], dd[k + C]));
                    if (m < spread) add.Add((k, m + res));
                }
                foreach (var (k, d) in add) dd[k] = d;
            }
            int moved_ = 0;
            for (int k = 0; k < n; k++) if (dd[k] < spread) moved_++;
            // (a mouth shut in by walls a few metres out: a yard of its own, left as it is rather than sunk into a pit)
            float area = moved_ * res * res, wantArea = spread * spread * 0.4f;
            if (area < Math.Min(wantArea, 400f)) { log?.Invoke($"town levels: tunnel {lt.s} under a house: mouth shut in, not levelled"); continue; }
            // (fading out towards the tunnel's middle, beside the house over it, so its side keeps no step there)
            float Fade(int c) => Math.Min(1f, (((float)E(c % C) - mx) * sx + ((float)N(c / C) - mz) * sz + lt.len * 0.5f) / Math.Max(1f, lt.len * 0.5f));
            for (int k = 0; k < n; k++)
                if (dd[k] < spread) h[k] -= drop * (1f - dd[k] / spread) * Fade(k);
            // Under a bridge the land the way runs on goes straight from mouth to mouth, no hump left at the higher one
            if (underBridge)
            {
                if (lh == null) lh = (float[])g.h.Clone();
                float y0 = Mean(h, lt.a), y1 = Mean(h, lt.b), L = Math.Max(1f, lt.len);
                // (from 3 m out of one mouth to 3 m out of the other: under the deck the land, out of it the street)
                if (lt.line.Length > 4)
                {
                    float done = 0f;
                    for (int s = 0; s + 3 < lt.line.Length; s += 2)
                    {
                        float l = (float)Math.Sqrt((lt.line[s + 2] - lt.line[s]) * (lt.line[s + 2] - lt.line[s]) + (lt.line[s + 3] - lt.line[s + 1]) * (lt.line[s + 3] - lt.line[s + 1])), from = done;
                        Along(new[] { lt.line[s], lt.line[s + 1], lt.line[s + 2], lt.line[s + 3] }, 2.5f, (k, tt, d) =>
                        {
                            float y = y0 + (y1 - y0) * Math.Min(1f, (from + tt * l) / L);
                            if (Bridge(k)) lh[k] = Math.Min(lh[k], y);
                            else if (!wall[k] && kind[k] != Water) h[k] = Math.Min(h[k], y);
                        });
                        done += l;
                    }
                }
                else Along(new[] { en[0] - en[4] * 3f, en[1] - en[5] * 3f, en[2] + en[4] * 3f, en[3] + en[5] * 3f }, 2.5f, (k, tt, d) =>
                {
                    float t = Math.Max(0f, Math.Min(1f, (((float)E(k % C) - en[0]) * en[4] + ((float)N(k / C) - en[1]) * en[5]) / L));
                    float y = y0 + (y1 - y0) * t;
                    if (Bridge(k)) lh[k] = Math.Min(lh[k], y);
                    else if (!wall[k] && kind[k] != Water) h[k] = Math.Min(h[k], y);
                });
            }
            int k0 = (aHigh ? lt.a : lt.b)[0];
            log?.Invoke($"town levels: tunnel {lt.s} under a {(underBridge ? "bridge" : "house")} levelled at {E(k0 % C):0},{N(k0 / C):0}, mouth let down {drop:0.0} m over {moved_} cells");
        }

        // What was let down is the target there now, and the whole evened out again round it (the decks held), so two
        // tunnels' lowerings that meet, or one that stops at the edge of the side it lowers, leave no step in the paving
        {
            bool any = false;
            for (int k = 0; k < n; k++) if (h[k] != before[k]) { h0[k] = h[k]; any = true; }
            if (any) Hold();
            if (any)
                for (int it = 0; it < 80; it++)
                    foreach (int k in act)
                    {
                        if (Bridge(k)) continue;
                        float we = linkE[k], ww = linkE[k - 1], wn = linkN[k], ws = linkN[k - C];
                        float sw = keep[k] + pullW[k] + we + ww + wn + ws;
                        if (sw <= 1e-6f) continue;
                        float v = (keep[k] * h0[k] + pullT[k] + we * h[k + 1] + ww * h[k - 1] + wn * h[k + C] + ws * h[k - C]) / sw;
                        h[k] += Omega * (v - h[k]);
                    }
        }

        float moved = 0f;
        int at = 0, over2 = 0;
        foreach (int k in active)
        {
            float d = Math.Abs(h[k] - h0[k]);
            if (d > 2f) over2++;
            if (d > moved) { moved = d; at = k; }
        }
        log?.Invoke($"biggest change at {E(at % C):0},{N(at / C):0} ({kind[at]}), {over2} cells moved over 2 m");
        log?.Invoke($"town levels: {active.Count} cells worked out, {tops.Count} tunnel and hall mouths ({lifted} short of room at first), biggest change {moved:0.0} m");
        var made = new TvHeights { cell = g.cell, minx = g.minx, miny = g.miny, rows = R, cols = C, h = h, land = lh == null ? g : new TvHeights { cell = g.cell, minx = g.minx, miny = g.miny, rows = g.rows, cols = g.cols, h = lh } };
        made.landings = RunLandings.Find(made, layer, town, log);
        return made;
    }

    // A bridge's street levelled along its own line: how far along it each cell lies (counted through the street itself, from
    // its one end), and at each metre along it one height, the straight line through the heights some 12 m either way.
    // False: no long street, or no one bridge (its heights far from any such line)
    static bool AlongBridge(List<int> cells, float[] h, int C, int R, float res)
    {
        var at = new Dictionary<int, int>(cells.Count);
        for (int i = 0; i < cells.Count; i++) at[cells[i]] = i;
        float[] From(int start, out int far)
        {
            var d = new float[cells.Count];
            for (int i = 0; i < d.Length; i++) d[i] = float.MaxValue;
            d[start] = 0f;
            var q = new Queue<int>();
            q.Enqueue(start);
            while (q.Count > 0)
            {
                int i = q.Dequeue(), k = cells[i];
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        if (di == 0 && dj == 0 || !at.TryGetValue(k + dj * C + di, out int o)) continue;
                        float v = d[i] + (di != 0 && dj != 0 ? 1.41421f : 1f) * res;
                        if (v < d[o] - 1e-4f) { d[o] = v; q.Enqueue(o); }
                    }
            }
            far = start;
            for (int i = 0; i < d.Length; i++) if (d[i] != float.MaxValue && d[i] > d[far]) far = i;
            return d;
        }
        From(0, out int endA);
        From(endA, out int endB);
        // Straight on across the street: not the rings of one end's distance, but the middle line's nearest point
        float[] da = From(endA, out _), db = From(endB, out _);
        float len = da[endB];
        float width = cells.Count * res * res / Math.Max(1f, len);
        if (len < 2f * width || len < 12f) return false;
        int bins = (int)Math.Ceiling(len / res) + 1;
        double[] mx = new double[bins], my = new double[bins], mc = new double[bins];
        var along = new float[cells.Count];
        for (int i = 0; i < cells.Count; i++)
        {
            if (da[i] == float.MaxValue) return false;
            along[i] = Math.Max(0f, Math.Min(len, (da[i] - db[i] + len) / 2f));
        }
        // The middle line, smooth, and each cell's place along it
        for (int round = 0; round < 3; round++)
        {
            for (int b = 0; b < bins; b++)
            {
                double w = 0, x = 0, y = 0, wb = 0, xb = 0, yb = 0, wbb = 0;
                for (int i = 0; i < cells.Count; i++)
                {
                    double u = (along[i] - b * res) / 8.0;
                    if (u > 3 || u < -3) continue;
                    double g = Math.Exp(-u * u);
                    w += g; wb += g * u; wbb += g * u * u;
                    x += g * (cells[i] % C); xb += g * u * (cells[i] % C); y += g * (cells[i] / C); yb += g * u * (cells[i] / C);
                }
                double det = w * wbb - wb * wb;
                mx[b] = det > 1e-6 ? (x * wbb - xb * wb) / det : x / Math.Max(1e-9, w);
                my[b] = det > 1e-6 ? (y * wbb - yb * wb) / det : y / Math.Max(1e-9, w);
            }
            for (int b = 1; b < bins; b++) mc[b] = mc[b - 1] + Math.Sqrt((mx[b] - mx[b - 1]) * (mx[b] - mx[b - 1]) + (my[b] - my[b - 1]) * (my[b] - my[b - 1])) * res;
            for (int i = 0; i < cells.Count; i++)
            {
                double best = double.MaxValue, px = cells[i] % C, py = cells[i] / C;
                float was = along[i];
                for (int b = 0; b + 1 < bins; b++)
                {
                    if (Math.Abs(b * res - was) > width + 10f) continue;
                    double vx = mx[b + 1] - mx[b], vy = my[b + 1] - my[b], l2 = vx * vx + vy * vy;
                    if (l2 < 1e-9) continue;
                    double t = ((px - mx[b]) * vx + (py - my[b]) * vy) / l2;
                    if (b > 0) t = Math.Max(0, t);
                    if (b + 2 < bins) t = Math.Min(1, t);
                    double ex = mx[b] + vx * t - px, ey = my[b] + vy * t - py, d = ex * ex + ey * ey;
                    if (d < best) { best = d; along[i] = (float)(b + t) * res; }
                }
            }
        }
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (float a in along) { lo = Math.Min(lo, a); hi = Math.Max(hi, a); }
        int n = (int)Math.Ceiling((hi - lo) / res) + 1;
        var p = new float[n];
        for (int b = 0; b < n; b++)
        {
            double w = 0, wb = 0, wbb = 0, z = 0, zb = 0;
            for (int i = 0; i < cells.Count; i++)
            {
                double u = (along[i] - lo - b * res) / 12.0;
                if (u > 3 || u < -3) continue;
                double g = Math.Exp(-u * u);
                w += g; wb += g * u; wbb += g * u * u; z += g * h[cells[i]]; zb += g * u * h[cells[i]];
            }
            double det = w * wbb - wb * wb;
            p[b] = (float)(det > 1e-6 ? (z * wbb - zb * wb) / det : z / Math.Max(1e-9, w));
        }
        float Y(float a)
        {
            float t = (a - lo) / res;
            int b = Math.Max(0, Math.Min(n - 2, (int)t));
            return p[b] + (p[b + 1] - p[b]) * Math.Max(0f, Math.Min(1f, t - b));
        }
        double rms = 0;
        for (int i = 0; i < cells.Count; i++) { double d = h[cells[i]] - Y(along[i]); rms += d * d; }
        if (Math.Sqrt(rms / cells.Count) > 1.2) return false;
        for (int i = 0; i < cells.Count; i++) h[cells[i]] = Y(along[i]);
        return true;
    }

    const float MouthTag = 40f;          // m: a longer tag line is not the mouth of a way (TvTown.MultiLevel)
    const float ByWayReach = 6f;         // m: this close to a tunnel's or hall's edge a long tag line still parts the ground

    static float Dist(float ax, float az, float bx, float bz) => (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));

    // A tunnel or an underpass hall lies within reach of a point (half: half the length of the stretch it is the middle of)
    static bool ByWay(TvTown town, float x, float z, float half)
    {
        for (int s = 0; s < town.tunnels.Count; s++)
        {
            float[] c = town.tunnels[s];
            if (c == null) continue;
            float far = half + ByWayReach + (s < town.tunnelWidths.Count ? town.tunnelWidths[s] / 2f : 1.6f);
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float dx = c[q + 2] - c[q], dz = c[q + 3] - c[q + 1], l2 = dx * dx + dz * dz;
                float t = l2 > 1e-6f ? Math.Max(0f, Math.Min(1f, ((x - c[q]) * dx + (z - c[q + 1]) * dz) / l2)) : 0f;
                if (Dist(x, z, c[q] + dx * t, c[q + 1] + dz * t) <= far) return true;
            }
        }
        foreach (TvTown.Hall hall in town.halls)
        {
            float[] r = hall.ring;
            if (r == null) continue;
            for (int q = 0; q + 3 < r.Length; q += 2)
            {
                float dx = r[q + 2] - r[q], dz = r[q + 3] - r[q + 1], l2 = dx * dx + dz * dz;
                float t = l2 > 1e-6f ? Math.Max(0f, Math.Min(1f, ((x - r[q]) * dx + (z - r[q + 1]) * dz) / l2)) : 0f;
                if (Dist(x, z, r[q] + dx * t, r[q + 1] + dz * t) <= half + ByWayReach) return true;
            }
        }
        return false;
    }

    static double Det3(double[,] m) => m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
                                       + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
    static double[,] Swap(double[,] m, int col, double[] b)
    {
        var r = (double[,])m.Clone();
        for (int i = 0; i < 3; i++) r[i, col] = b[i];
        return r;
    }

    static float Mean(float[] h, int[] ks)
    {
        double s = 0;
        foreach (int k in ks) s += h[k];
        return (float)(s / ks.Length);
    }

    static bool Inside(float[] ring, float x, float z)
    {
        bool inside = false;
        int count = ring.Length / 2;
        for (int a = 0, b = count - 1; a < count; b = a++)
        {
            float ax = ring[a * 2], az = ring[a * 2 + 1], bx = ring[b * 2], bz = ring[b * 2 + 1];
            if ((az > z) != (bz > z) && x < (bx - ax) * (z - az) / (bz - az) + ax) inside = !inside;
        }
        return inside;
    }

    // Distance to the nearest zero cell (two passes, 3-4 chamfer), in metres
    static void Chamfer(float[] d, int C, int R, float res)
    {
        float a = res, b = res * 1.4142f;
        for (int j = 0; j < R; j++)
            for (int i = 0; i < C; i++)
            {
                int k = j * C + i;
                if (i > 0) d[k] = Math.Min(d[k], d[k - 1] + a);
                if (j > 0)
                {
                    d[k] = Math.Min(d[k], d[k - C] + a);
                    if (i > 0) d[k] = Math.Min(d[k], d[k - C - 1] + b);
                    if (i < C - 1) d[k] = Math.Min(d[k], d[k - C + 1] + b);
                }
            }
        for (int j = R - 1; j >= 0; j--)
            for (int i = C - 1; i >= 0; i--)
            {
                int k = j * C + i;
                if (i < C - 1) d[k] = Math.Min(d[k], d[k + 1] + a);
                if (j < R - 1)
                {
                    d[k] = Math.Min(d[k], d[k + C] + a);
                    if (i < C - 1) d[k] = Math.Min(d[k], d[k + C + 1] + b);
                    if (i > 0) d[k] = Math.Min(d[k], d[k + C - 1] + b);
                }
            }
    }

    static float[] ToFloats(double[] d) { var f = new float[d.Length]; for (int i = 0; i < d.Length; i++) f[i] = (float)d[i]; return f; }
}
