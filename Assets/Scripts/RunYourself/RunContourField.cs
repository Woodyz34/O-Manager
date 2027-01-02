using System;
using System.Collections.Generic;
using System.Globalization;
using MapImport;

// The ground for the run-yourself world, made exactly from the map's contours on a 2.5 m grid (2026-11-19, Anders:
// the world should be identical to the OCAD file, every contour seen; flat where there is no contour).
//
// The map import already works the heights out from the contours (ContourHeights: which way is up, the level of
// every contour, the ground smooth in between), but keeps them on a 10 m grid, which rounds off knolls, noses and
// re-entrants. This does the same from the map package's lines.json and points.json at 2.5 m:
//   - contours and index contours get their level by the same least-squares solver as the import,
//   - every contour is fixed at its level on the fine grid and the ground in between is filled smoothly,
//   - form lines then get the half level between the contours round them, are fixed too, and the fill is redone.
// Slope ticks in points.json carry their direction ("Down") on maps imported from 2026-11-23; on older maps they carry
// none, so a tick on a closed contour marks a hollow and the import's 10 m heights help; the slope direction spreads
// from the neighbours as in the import.
// Plain C#, for a background thread. Illern (6.7 x 5.9 km) takes a few seconds; the result is kept per map.
public static class RunContourField
{
    public const float Res = 2.5f;

    public class Line
    {
        public double[] xy;          // metres
        public bool closed, formLine, hollow, index;   // index: an index contour (102)
        public double level;         // metres, once solved
        public bool solved;
        // The stretches joined under a bridge (JoinUnderBridges): the index in xy of each one's first point. The ground
        // under the bridge is this contour's level there, but nothing up on the bridge sees it as a neighbour
        public List<int> under;
    }

    class Contour
    {
        public int id;
        public Line line;
        public double[] p;           // cell coordinates
        public int votesUp, votesDown, orientation;
    }

    // A contour whose slope nothing on the map says for certain (no slope tick, no knoll ring, no answer), with the
    // contour next to it, for the player to answer in Edit map whether it is higher or lower (HeightQuestions).
    // In game metres: a point on each where they face each other, and both lines whole for drawing.
    public class HeightQuestion
    {
        public double ax, ay, bx, by;
        public double[] a, b;
        public double length;        // metres of contour whose slope the answer settles
        public bool misfit;          // asked because the levels don't fit (AskMisfits), not because the slope is unknown
    }

    // The fine heights, or null when the contours can't be solved (then the 10 m grid is used)
    // answers: the player's answers in Edit map (ReadAnswers), certain as a slope tick.
    // questions: when given, nothing is built: it is filled with the contours that are still uncertain, biggest first.
    public static TvHeights Build(TvHeights grid, List<Line> lines, List<double[]> ticks, double eq, Action<string> log = null,
                                   List<double[]> water = null, Func<double, double, bool> lakeAt = null,
                                   List<double[]> answers = null, List<HeightQuestion> questions = null, List<double[]> tags = null,
                                   List<double[]> walls = null, List<double[]> cuts = null)
    {
        if (grid == null || lines == null || eq <= 0) return null;
        List<double[]> allTicks = ticks ?? new List<double[]>();
        ticks = RealTicks(lines, ticks);
        int k = Math.Max(1, (int)Math.Round(grid.cell / Res));
        double res = grid.cell / k;
        int C = (grid.cols - 1) * k + 1, R = (grid.rows - 1) * k + 1;
        if ((long)C * R > 40000000) return null;
        double ox = grid.minx - res * 0.5, oy = grid.miny - res * 0.5;   // cell (0, 0) is centred on minx, miny

        // Multi-level tag lines (the triangles along the edges of a bridge or deck, a way under it): the ground under
        // the bridge and the bridge's own contours are two levels (2026-12-11, Anders on ML test: "Bro är för sig
        // själv"; the contours on the Ponte di Carignano set the ground beside it one interval off them, 12 m too high)
        bool[] tagCell = null;
        if (tags != null && tags.Count > 0)
        {
            tagCell = new bool[R * C];
            foreach (double[] t in tags)
                for (int i = 0; i + 3 < t.Length; i += 2)
                    GridBuilder.Supercover((t[i] - ox) / res, (t[i + 1] - oy) / res, (t[i + 2] - ox) / res, (t[i + 3] - oy) / res, C, R,
                                           (x, y) => tagCell[y * C + x] = true);
        }
        // Impassable walls (515: a bridge's parapet, a terrace wall) part two levels as the tags do: the wall takes the
        // height between them (2026-12-11, Anders: "kurvor som slutar vid muren ... muren tar ju alla den
        // höjdskillnaden"; the contours up on the Ponte di Carignano were tied to those on the ground beside it)
        bool[] apart = tagCell != null ? (bool[])tagCell.Clone() : null;
        if (walls != null && walls.Count > 0)
        {
            if (apart == null) apart = new bool[R * C];
            foreach (double[] t in walls)
                for (int i = 0; i + 3 < t.Length; i += 2)
                    GridBuilder.Supercover((t[i] - ox) / res, (t[i + 1] - oy) / res, (t[i + 2] - ox) / res, (t[i + 3] - oy) / res, C, R,
                                           (x, y) => apart[y * C + x] = true);
        }
        WallIndex wallIndex = walls != null && walls.Count > 0 ? new WallIndex(walls) : null;
        List<Line> use = wallIndex != null ? SplitAtWalls(lines, wallIndex, log) : lines;
        // The stairs and tunnel edges the mapper cuts the contours at (JoinUnderBridges)
        WallIndex cutIndex = cuts != null && cuts.Count > 0 ? new WallIndex(cuts) : null;
        if (tagCell != null || cutIndex != null) use = JoinUnderBridges(use, tagCell, ox, oy, res, C, R, log, wallIndex, OnBridges(use, tags), cutIndex);
        // The contours up on a bridge are the bridge's own (its slope, RunTownLevels): not the ground's, which runs on
        // under it
        bool[] onBridge = OnBridges(use, tags);
        if (log != null)
        {
            var sbb = new System.Text.StringBuilder();
            int nb = 0;
            for (int li = 0; li < use.Count; li++) if (onBridge[li]) { nb++; if (nb < 40) sbb.Append($" {use[li].xy[0]:F0},{use[li].xy[1]:F0}"); }
            log(nb + " contours up on bridges:" + sbb);
        }

        var contours = new List<Contour>();
        bool anyIndex = false;
        for (int li = 0; li < use.Count; li++)
        {
            Line l = use[li];
            if (l.formLine || l.xy.Length < 4 || onBridge[li]) continue;
            var q = new double[l.xy.Length];
            for (int i = 0; i < q.Length; i += 2) { q[i] = (l.xy[i] - ox) / res; q[i + 1] = (l.xy[i + 1] - oy) / res; }
            contours.Add(new Contour { id = contours.Count + 1, line = l, p = q });
            anyIndex |= l.index;
        }
        if (contours.Count < 3) return null;
        // A small closed contour with no slope tick on it and no other contour inside it is a top, and so a knoll,
        // always (2026-12-03, Anders: a small ring on Bondberget with no ticks came out as a hollow; "om det inte är
        // några taggar i, då är det en höjd, det spelar ingen roll hur höjdkurvorna runt om ser ut", and "det viktigaste
        // är att det får inte vara någon höjdkurva inuti": a ring with contours inside is part of the slope). Form
        // lines, spot heights and other brown marks inside are fine. Every point of the contour symbols counts as a
        // tick here, not only the real ones, so a hollow whose tick was drawn a little odd is never made a knoll.
        // The same goes for a ring round nothing but such knolls (2026-12-28, Anders: a rocky outcrop on Illern drawn with two
        // rings, one in the other, no ticks, was a hollow): a hollow must have its ticks, however many rings the hill has. So
        // the smallest rings first.
        var bareKnoll = new bool[contours.Count + 1];
        var smallFirst = new List<Contour>(contours);
        smallFirst.Sort((a, b) => { int d = Length(a.line.xy).CompareTo(Length(b.line.xy)); return d != 0 ? d : a.id.CompareTo(b.id); });
        foreach (Contour c in smallFirst)
        {
            if (!c.line.closed || Length(c.line.xy) > SmallRing) continue;
            bool tick = false;
            foreach (double[] t in allTicks)
                if (NearLine(c.line.xy, t[0], t[1], 3)) { tick = true; break; }
            if (tick) continue;
            double[] r = c.line.xy;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i + 1 < r.Length; i += 2)
            {
                minX = Math.Min(minX, r[i]); maxX = Math.Max(maxX, r[i]);
                minY = Math.Min(minY, r[i + 1]); maxY = Math.Max(maxY, r[i + 1]);
            }
            bool contourInside = false;
            foreach (Contour o in contours)
            {
                if (o == c || bareKnoll[o.id]) continue;
                double[] q = o.line.xy;
                for (int i = 0; i + 1 < q.Length && !contourInside; i += 2)
                    if (q[i] > minX && q[i] < maxX && q[i + 1] > minY && q[i + 1] < maxY && Inside(r, q[i], q[i + 1])) contourInside = true;
                if (contourInside) break;
            }
            bareKnoll[c.id] = !contourInside;
        }

        var ids = new int[R * C];
        foreach (Contour c in contours)
            for (int i = 0; i + 3 < c.p.Length; i += 2)
                if (c.line.under == null || !c.line.under.Contains(i))
                GridBuilder.Supercover(c.p[i], c.p[i + 1], c.p[i + 2], c.p[i + 3], C, R, (x, y) => ids[y * C + x] = c.id);

        // Streams, ditches, narrow marshes, lake shores and small marshes: water lies low
        bool[] wet = null;
        if (water != null && water.Count > 0)
        {
            wet = new bool[R * C];
            foreach (double[] w in water)
            {
                if (w.Length == 2)
                {
                    int cx = (int)Math.Floor((w[0] - ox) / res), cy = (int)Math.Floor((w[1] - oy) / res);
                    for (int y = cy - 1; y <= cy + 1; y++)
                        for (int x = cx - 1; x <= cx + 1; x++)
                            if (x >= 0 && y >= 0 && x < C && y < R) wet[y * C + x] = true;
                    continue;
                }
                for (int i = 0; i + 3 < w.Length; i += 2)
                    GridBuilder.Supercover((w[i] - ox) / res, (w[i + 1] - oy) / res, (w[i + 2] - ox) / res, (w[i + 3] - oy) / res, C, R,
                                           (x, y) => wet[y * C + x] = true);
            }
        }

        // Open water (lakes, ponds, wide rivers) from the map's 3D world layer (lakes have no lines in lines.json): -1
        // here, numbered by piece in LakeLevels
        int[] lake = null;
        if (lakeAt != null)
        {
            lake = new int[R * C];
            bool anyLake = false;
            for (int y = 0; y < R; y++)
                for (int x = 0; x < C; x++)
                    if (lakeAt(ox + (x + 0.5) * res, oy + (y + 0.5) * res)) { lake[y * C + x] = -1; anyLake = true; }
            if (!anyLake) lake = null;
        }

        // A closed contour of any size with no slope tick on it or inside it, and next to no water inside it, is a hill: a
        // hollow must have its ticks (2027-01-01, Anders on Kjesberget at 2671,6762: a hill with a ring 900 m round was
        // a hollow with a small knoll in it; more than 200 rings on the 19 maps were). Water inside can lie in a basin the
        // mapper left without ticks, and a tick inside can be the basin's own: such a ring is only likely a hill.
        // Unless a sure hill fills much of it: then the slope goes on up from the one ring to the other, and the water or
        // the tick lies beside that hill (Stavanger 3160,2300: a pond on the slope, and 60 m of hill was a pit with the sea
        // above it).
        var sureHill = new bool[contours.Count + 1];
        var sureRings = new List<Ring>();
        var bySize = new List<(Contour c, double area)>();
        foreach (Contour c in contours) if (c.line.closed) bySize.Add((c, Math.Abs(MapGeometry.SignedArea(c.line.xy))));
        bySize.Sort((a, b) => { int d = a.area.CompareTo(b.area); return d != 0 ? d : a.c.id.CompareTo(b.c.id); });
        foreach (var (c, area) in bySize)
        {
            double[] r = c.line.xy;
            bool sure = bareKnoll[c.id];
            // (out and back along much the same line: no ring, its inside says nothing)
            if (!sure && area < 0.25 * Length(r)) continue;
            if (!sure && !TickOn(r, allTicks))
            {
                bool dry = NothingLow(r, ticks, water, lakeAt, out double lakeShare), lakeInside = lakeShare > 0.1;
                sure = dry;
                for (int i = sureRings.Count - 1; i >= 0 && !sure && !lakeInside && sureRings[i].area >= HillFills * area; i--)
                {
                    double[] q = sureRings[i].line.xy;
                    int m = q.Length / 4 * 2;
                    sure = Inside(r, q[0], q[1]) && Inside(r, q[m], q[m + 1]);
                }
            }
            if (!sure) continue;
            sureHill[c.id] = true;
            sureRings.Add(new Ring(c.line));
        }

        // ---- What the map says about which way is up, contour by contour ----
        // ev > 0: the contour's left side is up. "strong" is what is certain enough to keep two pieces of the slope apart:
        // the slope ticks and the rings round knolls and hollows; the import's 10 m heights and the water only tip the
        // balance where nothing else says anything.
        var ev = new double[contours.Count + 1];
        var strong = new double[contours.Count + 1];
        // A tick with its direction (maps imported from 2026-11-23) says for certain which side is down
        var directed = new bool[contours.Count + 1];
        var tickUp = new int[contours.Count + 1];
        var tickDown = new int[contours.Count + 1];
        foreach (double[] t in ticks)
        {
            if (t.Length < 5 || t[2] > 0 || double.IsNaN(t[3])) continue;
            double px = (t[0] - ox) / res, py = (t[1] - oy) / res;
            int cid = ContourHeights.Nearest(ids, C, R, px, py, 2);
            if (cid == 0 || !NearLine(contours[cid - 1].line.xy, t[0], t[1], 3)) continue;   // (the ring beside a tick is not ticked)
            int side = ContourHeights.SideOf(contours[cid - 1].p, px + t[3] * 0.8, py + t[4] * 0.8);
            if (side > 0) tickDown[cid]++;   // the tick's side is downhill
            else if (side < 0) tickUp[cid]++;
            directed[cid] = true;
        }
        // The player's answers (Edit map, 2026-11-27): contour A higher than, lower than or as high as contour B next
        // to it. Higher or lower says which side of each is down, as sure as several slope ticks; the pair itself is
        // held to it below (forced).
        var answered = new List<(int a, int b, int rel, double ax, double ay, double bx, double by)>();
        if (answers != null)
            foreach (double[] t in answers)
            {
                if (t.Length < 5) continue;
                double ax = (t[0] - ox) / res, ay = (t[1] - oy) / res, bx = (t[2] - ox) / res, by = (t[3] - oy) / res;
                int a = ContourHeights.Nearest(ids, C, R, ax, ay, 2), b = ContourHeights.Nearest(ids, C, R, bx, by, 2);
                if (a == 0 || b == 0 || a == b) continue;
                int rel = Math.Sign(t[4]);
                answered.Add((a, b, rel, ax, ay, bx, by));
                if (rel == 0) continue;
                bool leftDownA = (ContourHeights.SideOf(contours[a - 1].p, bx, by) > 0) == (rel > 0);
                bool leftDownB = (ContourHeights.SideOf(contours[b - 1].p, ax, ay) > 0) == (rel < 0);
                if (leftDownA) tickDown[a] += AnswerWeight; else tickUp[a] += AnswerWeight;
                if (leftDownB) tickDown[b] += AnswerWeight; else tickUp[b] += AnswerWeight;
                directed[a] = directed[b] = true;
            }
        foreach (Contour c in contours)
        {
            if (!directed[c.id]) continue;
            ev[c.id] = strong[c.id] = 5 * (tickUp[c.id] - tickDown[c.id]);
            if (!c.line.closed || tickUp[c.id] == tickDown[c.id]) continue;
            bool insideLeft = MapGeometry.SignedArea(c.p) > 0, leftUp = tickUp[c.id] > tickDown[c.id];
            c.line.hollow = insideLeft != leftUp;
        }
        // Without its direction, a tick on a closed contour marks a hollow
        foreach (double[] t in ticks)
        {
            if (t.Length > 2 && t[2] > 0) continue;   // a form line's tick (below)
            if (t.Length >= 5 && !double.IsNaN(t[3])) continue;
            int cid = ContourHeights.Nearest(ids, C, R, (t[0] - ox) / res, (t[1] - oy) / res, 2);
            if (cid == 0 || !contours[cid - 1].line.closed || directed[cid]) continue;
            contours[cid - 1].line.hollow = true;
        }
        // A tick carries no direction here, and a tick by a large ring can belong to the hill's own outside or to the
        // contour next to it. The map import knew the ticks' directions and its 10 m heights clearly show a hill
        // inside: then it is a hill (2026-11-22: on Stora Stöeryd whole hillsides of 300 m sank into hollows)
        foreach (Contour c in contours)
        {
            if (!c.line.closed || grid.h == null || directed[c.id] || sureHill[c.id]) continue;
            double rise = RiseInside(grid, c.line.xy, out bool large);
            if (c.line.hollow && rise > (large ? 1.5 : 0.6)) c.line.hollow = false;
            // A small ring whose tick was not found next to it (drawn a little off, or on a piece of the ring the
            // stitching left apart): the import's heights clearly sink inside it
            else if (!c.line.hollow && !large && rise < -0.75) c.line.hollow = true;
        }
        foreach (Contour c in contours)
        {
            if (directed[c.id]) continue;
            if (c.line.closed)
            {
                // A ring is a knoll unless it is marked a hollow. The inside is on the left when the ring runs
                // counter-clockwise.
                bool insideLeft = MapGeometry.SignedArea(c.p) > 0;
                if (sureHill[c.id]) c.line.hollow = false;
                double v = (insideLeft == !c.line.hollow ? 1 : -1) * (sureHill[c.id] ? SureHill : 3);
                ev[c.id] += v;
                strong[c.id] += v;
            }
            else if (grid.h != null)
            {
                // An open contour: which side is up, from the import's 10 m heights a few metres either side of the
                // whole line, when they say it clearly. Only a hint: the import guessed too where the map says nothing
                double vote = 0, total = 0, reach = 6 / res;
                for (int i = 0; i + 3 < c.p.Length; i += 2)
                {
                    double sx = c.p[i + 2] - c.p[i], sy = c.p[i + 3] - c.p[i + 1], l = Math.Sqrt(sx * sx + sy * sy);
                    if (l < 1e-6) continue;
                    double mx = (c.p[i] + c.p[i + 2]) / 2, my = (c.p[i + 1] + c.p[i + 3]) / 2, nx = -sy / l * reach, ny = sx / l * reach;
                    vote += l * (grid.At(ox + (mx + nx) * res, oy + (my + ny) * res) - grid.At(ox + (mx - nx) * res, oy + (my - ny) * res));
                    total += l;
                }
                if (total * res > 15 && Math.Abs(vote) > 0.4 * total) ev[c.id] += vote > 0 ? 1 : -1;
            }
        }

        // ---- Neighbours: the first other contour straight out to each side (as ContourHeights) ----
        // and, on the way to it, water: the side of a contour where a stream or a marsh lies before the next contour is
        // down (on a slope the contour below sees the same water uphill, so the two cancel; in a valley they agree)
        var seen = new Dictionary<long, double[]>();
        // Where each pair of contours comes closest along the rays (cell coordinates): ray start, hit, length
        var closest = questions != null ? new Dictionary<long, double[]>() : null;
        // The same, but not where the two (almost) touch: there an answer could belong to the one or the other (AskRings)
        var clear = questions != null ? new Dictionary<long, double[]>() : null;
        var wetVote = new double[contours.Count + 1];
        var wetSide = new int[contours.Count + 1, 2];   // the rays out from each side (left, right) that meet water before the next contour
        int maxSteps = (int)(200 / res);
        // The contours' segments by the cells they go through (a chain for each cell)
        var segAt = new int[R * C];
        for (int i = 0; i < segAt.Length; i++) segAt[i] = -1;
        var segs = new List<(int id, int i, int next)>();
        foreach (Contour c in contours)
            for (int i = 0; i + 3 < c.p.Length; i += 2)
            {
                if (c.line.under != null && c.line.under.Contains(i)) continue;
                int id = c.id, g = i;
                GridBuilder.Supercover(c.p[i], c.p[i + 1], c.p[i + 2], c.p[i + 3], C, R, (x, y) =>
                {
                    int at = y * C + x;
                    segs.Add((id, g, segAt[at]));
                    segAt[at] = segs.Count - 1;
                });
            }
        foreach (Contour c in contours)
        {
            double next = 0, spacing = 10 / res;
            for (int i = 0; i + 3 < c.p.Length; i += 2)
            {
                double x0 = c.p[i], y0 = c.p[i + 1], x1 = c.p[i + 2], y1 = c.p[i + 3];
                double len = MapGeometry.Dist(x0, y0, x1, y1);
                if (len < 1e-9) continue;
                double tx = (x1 - x0) / len, ty = (y1 - y0) / len, nx = -ty, ny = tx;
                double s;
                for (s = next; s < len; s += spacing)
                {
                    double px = x0 + tx * s, py = y0 + ty * s;
                    for (int side = 1; side >= -1; side -= 2)
                    {
                        bool wetOnWay = false, crossed = false;
                        // The first contour the ray meets, measured on the lines themselves (2026-12-30: read off the grid's
                        // cells from one and a half cell out, the ray went past the next contour where they lie closer
                        // than that: on Bergen's steep hillside, contours 2 to 3 m apart, a contour took the second or third
                        // one up for its neighbour, and the whole hillside was squeezed together)
                        double rx = nx * side, ry = ny * side, hit = maxSteps;
                        int v = 0, was = -1;
                        for (double t = 0; t < hit; t += 0.5)
                        {
                            int cx = (int)Math.Floor(px + rx * t), cy = (int)Math.Floor(py + ry * t);
                            if (cx < 0 || cy < 0 || cx >= C || cy >= R) break;
                            int at = cy * C + cx;
                            if (at == was) continue;
                            // (the cells beside it too: a ray half a cell a step can slip over a corner of one)
                            for (int y = Math.Max(0, cy - 1); y <= Math.Min(R - 1, cy + 1); y++)
                                for (int x = Math.Max(0, cx - 1); x <= Math.Min(C - 1, cx + 1); x++)
                                    for (int sg = segAt[y * C + x]; sg >= 0; sg = segs[sg].next)
                                    {
                                        double[] q = contours[segs[sg].id - 1].p;
                                        int g = segs[sg].i;
                                        double ex = q[g + 2] - q[g], ey = q[g + 3] - q[g + 1], den = rx * ey - ry * ex;
                                        if (Math.Abs(den) < 1e-9) continue;
                                        double wx = q[g] - px, wy = q[g + 1] - py;
                                        double far = (wx * ey - wy * ex) / den, u = (wx * ry - wy * rx) / den;
                                        if (u < -1e-6 || u > 1 + 1e-6 || far >= hit) continue;
                                        if (far < (segs[sg].id == c.id ? 0.1 : 0.004)) continue;
                                        hit = far; v = segs[sg].id;
                                    }
                            was = at;
                            if (t < 1.5) continue;
                            // Across a wall or the edge of a bridge the next contour is only a weak neighbour: the wall
                            // may take the height between them (the contours up on a bridge and those on the ground beside
                            // it are not one slope), but a quarter of the town is not cut loose from the rest
                            if (apart != null && t > 1.5 && t < hit && apart[at]) crossed = true;
                            if (wet != null && t < hit && wet[at]) wetOnWay = true;
                        }
                        // The ray met this contour again (across a small ring, round a bend): what lies beyond is not its
                        // neighbour on this side (as ContourHeights since 2026-11-20)
                        if (v != 0 && v != c.id)
                        {
                            long key = (long)c.id << 32 | (uint)v;
                            if (!seen.TryGetValue(key, out double[] cnt)) seen[key] = cnt = new double[2];
                            cnt[side > 0 ? 0 : 1] += crossed ? AcrossWall : 1;
                            if (closest != null && (!closest.TryGetValue(key, out double[] near) || hit < near[4]))
                                closest[key] = new[] { px, py, px + rx * hit, py + ry * hit, hit };
                            if (clear != null && hit * res >= AskApart && (!clear.TryGetValue(key, out double[] best) || hit < best[4]))
                                clear[key] = new[] { px, py, px + rx * hit, py + ry * hit, hit };
                        }
                        if (wetOnWay) { wetVote[c.id] -= side * 0.5; wetSide[c.id, side > 0 ? 0 : 1]++; }
                    }
                }
                next = s - len;
            }
        }
        foreach (Contour c in contours) ev[c.id] += Math.Max(-4, Math.Min(4, wetVote[c.id]));
        var edges = new List<(int a, int b, int sa, int sb, double w)>();
        foreach (var kv in seen)
        {
            int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xffffffff);
            if (a >= b) continue;
            if (!seen.TryGetValue((long)b << 32 | (uint)a, out double[] back)) continue;
            int sa = kv.Value[0] >= kv.Value[1] ? 1 : -1;
            int sb = back[0] >= back[1] ? 1 : -1;
            double w = Math.Min(Math.Max(kv.Value[0], kv.Value[1]), Math.Max(back[0], back[1]));
            edges.Add((a, b, sa, sb, w));
        }
        // An answered pair is a pair even where the rays missed it, and it is settled first, as the player said
        var forced = new int[edges.Count + answered.Count];   // 1: one interval apart (higher or lower), 2: the same level
        var rayWeight = new double[edges.Count + answered.Count];   // an answered pair's own weight from the rays
        foreach (var an in answered)
        {
            int lo = Math.Min(an.a, an.b), hi = Math.Max(an.a, an.b);
            int e = edges.FindIndex(x => x.a == lo && x.b == hi);
            int sLo = ContourHeights.SideOf(contours[lo - 1].p, lo == an.a ? an.bx : an.ax, lo == an.a ? an.by : an.ay);
            int sHi = ContourHeights.SideOf(contours[hi - 1].p, hi == an.a ? an.bx : an.ax, hi == an.a ? an.by : an.ay);
            if (sLo == 0 || sHi == 0) continue;
            if (e < 0) { e = edges.Count; edges.Add((lo, hi, sLo, sHi, 1)); }
            rayWeight[e] = Math.Max(1, edges[e].w);
            edges[e] = (lo, hi, sLo, sHi, Forced);
            forced[e] = an.rel == 0 ? 2 : 1;
        }
        if (edges.Count == 0) return null;
        var adj = new List<int>[contours.Count + 1];
        for (int i = 0; i <= contours.Count; i++) adj[i] = new List<int>();
        for (int e = 0; e < edges.Count; e++) { adj[edges[e].a].Add(e); adj[edges[e].b].Add(e); }

        // Which side the nearest hilltop is on, counted in contours (2026-11-27, Anders: the contour with fewer contours
        // to climb to the top is the higher one)
        int[] topSide = TopSides(contours, edges, adj);
        foreach (Contour c in contours) ev[c.id] += TopVote * topSide[c.id];
        bool[] accepted = null;
        int dropped = 0;
        int[] pieceOf = null;
        List<Crossing> crossings = tags != null ? FindCrossings(tags, contours, ids, ox, oy, res, C, R) : null;
        void OrientAll(bool useIndex)
        {
            accepted = Orient(contours, edges, forced, ev, strong, useIndex, out dropped, out pieceOf);
            // A bare small ring stays a knoll even when the piece of the map round it was turned the other way
            foreach (Contour c in contours)
                if (bareKnoll[c.id]) c.orientation = MapGeometry.SignedArea(c.p) > 0 ? 1 : -1;
            if (crossings != null) TurnUnderBridges(contours, edges, accepted, forced, strong, crossings, ox, oy, log);
        }
        bool byIndex = anyIndex;
        var diff = new double[edges.Count];
        var baseWeight = new double[edges.Count];
        var level = new double[contours.Count + 1];
        void SolveAll()
        {
            var weight = new double[edges.Count];
            for (int e = 0; e < edges.Count; e++)
            {
                var ed = edges[e];
                int oa = contours[ed.a - 1].orientation, ob = contours[ed.b - 1].orientation;
                diff[e] = 0;
                if (oa == 0 || ob == 0) continue;
                diff[e] = (oa * ed.sa - ob * ed.sb) / 2.0;
                // A pair left out of the pieces above still ties the levels, but lightly
                weight[e] = ed.w * (accepted[e] ? 1 : 0.25);
                // An answer says which way, not by how much: at a cliff the higher contour can be two or three intervals
                // up. Held as hard as the rays say, so it does not pull the levels round it out of place (2026-11-27:
                // 26 answers on Nya Slogebo held at exactly one interval made 16 questions into 64)
                if (forced[e] != 0) weight[e] = rayWeight[e];
            }
            Array.Clear(level, 0, level.Length);
            Array.Copy(weight, baseWeight, weight.Length);
            for (int outer = 0; outer < (answered.Count > 0 ? 9 : 5); outer++)
            {
                ContourHeights.SolveLevels(level, edges, diff, weight);
                for (int e = 0; e < edges.Count; e++)
                {
                    double r = level[edges[e].b] - level[edges[e].a] - diff[e];
                    weight[e] = HoldAnswer(forced[e], level[edges[e].b] - level[edges[e].a], diff[e], baseWeight[e] / (1 + (r / 0.5) * (r / 0.5)));
                }
            }
            if (byIndex) AlignIndex(contours, edges, diff, baseWeight, level, pieceOf, forced);
        }
        // How many pairs (rays) do not lie as their sides say, each counted by how far off it is, at most 4
        double Misfit()
        {
            double off = 0;
            for (int e = 0; e < edges.Count; e++)
                if (contours[edges[e].a - 1].orientation != 0 && contours[edges[e].b - 1].orientation != 0)
                    off += (forced[e] != 0 ? rayWeight[e] : edges[e].w) * Math.Min(4, Math.Abs(Math.Round(level[edges[e].b]) - Math.Round(level[edges[e].a]) - diff[e]));
            return off;
        }
        OrientAll(byIndex);
        SolveAll();
        if (anyIndex)
        {
            // Some mappers draw another contour than every fifth as an index contour, and holding the map to every fifth
            // then lays contours side by side at the same level. So the map is read without that rule too, and that is
            // kept when clearly more of the pairs then agree
            double with = Misfit();
            var was = (accepted, dropped, pieceOf, level: (double[])level.Clone(), diff: (double[])diff.Clone(), baseWeight: (double[])baseWeight.Clone(), way: contours.ConvertAll(c => c.orientation));
            byIndex = false;
            OrientAll(false);
            SolveAll();
            double without = Misfit();
            byIndex = without > 0.6 * with;
            log?.Invoke($"index contours: {with:F0} pairs off with every fifth an index contour, {without:F0} without");
            if (byIndex)
            {
                (accepted, dropped, pieceOf) = (was.accepted, was.dropped, was.pieceOf);
                Array.Copy(was.level, level, level.Length); Array.Copy(was.diff, diff, diff.Length); Array.Copy(was.baseWeight, baseWeight, baseWeight.Length);
                for (int i = 0; i < contours.Count; i++) contours[i].orientation = was.way[i];
            }
        }
        // A closed contour without ticks is a hill also with water in it: a marsh or a lake lies on hills too. It is a hollow
        // only when both the contours round it and the water show a basin: the slopes round it were found to go down to it,
        // and the water lies in it, not as much round it (2027-01-01, Anders: "det känns lite läskigt med vattnet"; Mega
        // 10001,10776, a rise with marsh on all sides, was a hollow for the stream across it)
        bool Hollow(Contour c) => c.orientation != 0 && (MapGeometry.SignedArea(c.p) > 0) != (c.orientation > 0);
        int WetRays(Contour c, bool inside) => wetSide[c.id, (MapGeometry.SignedArea(c.p) > 0) == inside ? 0 : 1];
        // (the rings the map doesn't say for certain about; out and back along much the same line is no ring)
        var unsure = new List<Contour>();
        var lakeIn = new HashSet<int>();
        foreach (var (c, area) in bySize)
        {
            if (sureHill[c.id] || directed[c.id] || area < 0.25 * Length(c.line.xy) || TickOn(c.line.xy, allTicks)) continue;
            unsure.Add(c);
            NothingLow(c.line.xy, ticks, null, lakeAt, out double lakeShare);
            if (lakeShare > 0) lakeIn.Add(c.id);
        }
        var madeHill = new HashSet<int>();
        for (int round = 0; round < 3; round++)
        {
            int before = madeHill.Count;
            foreach (Contour c in unsure)
            {
                if (madeHill.Contains(c.id) || !Hollow(c)) continue;
                if (lakeIn.Contains(c.id) || WetRays(c, true) > WetBasin * WetRays(c, false)) continue;
                madeHill.Add(c.id);
                ev[c.id] = strong[c.id] = MapGeometry.SignedArea(c.p) > 0 ? SureHill : -SureHill;
            }
            if (madeHill.Count == before) break;
            OrientAll(byIndex);
            SolveAll();
        }
        if (madeHill.Count > 0) log?.Invoke($"rings with water round them as much as in them, now hills: {madeHill.Count}");
        if (questions != null) AskPieces(contours, edges, forced, strong, topSide, pieceOf, closest, ox, oy, res, questions);
        if (questions != null)
            AskRings(contours, edges, adj, forced, diff, unsure, c => Hollow(c) || madeHill.Contains(c.id),
                     c => lakeIn.Contains(c.id) || WetRays(c, true) > WetBasin * WetRays(c, false), clear, ox, oy, res, questions);
        int knownSlope = 0;
        foreach (Contour c in contours)
        {
            if (c.orientation == 0) continue;
            knownSlope++;
            // A ring's knoll or hollow follows from the way its slope was found to go
            if (c.line.closed) c.line.hollow = (MapGeometry.SignedArea(c.p) > 0) != (c.orientation > 0);
        }
        if (knownSlope < contours.Count / 4) return null;

        for (int round = 0; round < 6 && questions == null; round++)
        {
            double off = Misfit();
            List<int> way = contours.ConvertAll(c => c.orientation);
            var held = (bool[])accepted.Clone();
            if (!TurnHillsides(contours, edges, accepted, forced, strong, ev, byIndex, level, log)) break;
            SolveAll();
            if (Misfit() < off) continue;
            // (no better once the levels are solved again: as it was)
            for (int i = 0; i < contours.Count; i++)
            {
                Contour c = contours[i];
                c.orientation = way[i];
                if (c.line.closed && c.orientation != 0) c.line.hollow = (MapGeometry.SignedArea(c.p) > 0) != (c.orientation > 0);
            }
            accepted = held;
            SolveAll();
            break;
        }
        var known = new bool[contours.Count + 1];
        // Only a contour tied to a neighbour by its slope has a level (2026-11-27: a 12 m piece of an index contour on
        // Delsjön whose slope nothing said kept the level 0 and stood as a spike 40 m above the hillside)
        for (int e = 0; e < edges.Count; e++)
            if (baseWeight[e] > 0) known[edges[e].a] = known[edges[e].b] = true;
        if (questions == null) HoldSteps(contours, edges, diff, baseWeight, forced, strong, known, level, log);
        int nested = NestLevels(contours, level, known, out bool[] certain, out bool[] hasInside, out int[] ringOf);
        if (questions != null)
        {
            AskMisfits(contours, edges, forced, diff, level, certain, topSide, closest, ox, oy, res, questions);
            return null;
        }

        // ---- The ground: fixed on every contour, smooth in between ----
        var z = new double[R * C];
        var isFixed = new bool[R * C];
        var sum = new double[R * C];
        var count = new int[R * C];
        bool[] loose = LooseGroups(contours, edges, baseWeight, known, ringOf, out int looseCount, out int[] groupOf);
        var lakes = LakeLevels(lake, contours, level, ids, C, R, res, c => known[c] && !loose[c]);
        ids = null;
        foreach (Contour c in contours)
        {
            if (!known[c.id]) continue;
            c.line.level = Math.Round(level[c.id]) * eq;
            c.line.solved = true;
            if (!loose[c.id]) Fix(c.p, c.line.level, sum, count, C, R);
        }
        // Lakes: one flat surface a little under the lowest contour by the shore
        if (lakes != null)
            for (int i = 0; i < lakes.Length; i++)
                if (!double.IsNaN(lakes[i])) { sum[i] += lakes[i] * eq; count[i]++; }
        if (!Fill(z, isFixed, sum, count, R, C)) return null;
        // ---- Short contour pieces tied only to each other: on the ground round them ----
        // In a town the map maker cuts the contours at every house and wall, and the bits left between two houses (a few
        // metres each) see only each other. Their level then came from nothing on the map, and on Bergen (2026-12-08,
        // Anders: "en extremt hög kulle mitt i"; "man kan ju bara ha en 5 meter ekvidistans jämfört med den närmaste
        // höjdkurvan") two 4 m pieces in a block of houses stood at 60 m in a town at 15 m, a spike 45 m high. Such a
        // group is put as a whole at the contour level nearest the ground the other contours make round it (its
        // pieces keep their steps to each other), so it is never more than one interval off its neighbours.
        if (looseCount > 0)
        {
            var groups = new Dictionary<int, List<Contour>>();
            foreach (Contour c in contours)
                if (loose[c.id])
                {
                    int g = groupOf[c.id];
                    if (!groups.TryGetValue(g, out var list)) groups[g] = list = new List<Contour>();
                    list.Add(c);
                }
            foreach (var list in groups.Values)
            {
                double ground = 0, own = 0;
                int n = 0;
                foreach (Contour c in list)
                    for (int i = 0; i + 3 < c.p.Length; i += 2)
                        GridBuilder.Supercover(c.p[i], c.p[i + 1], c.p[i + 2], c.p[i + 3], C, R, (x, y) => { ground += z[y * C + x]; own += c.line.level; n++; });
                double shift = n == 0 ? 0 : Math.Round((ground - own) / n / eq) * eq;
                // (never under the water beside it: a headland's lowest contour is the first one over the sea)
                if (lakes != null)
                {
                    double under = 0;
                    int reach = (int)Math.Ceiling(40 / res), hop = Math.Max(1, reach / 6);
                    foreach (Contour c in list)
                        for (int i = 0; i + 1 < c.p.Length; i += 2)
                            for (int dy = -reach; dy <= reach; dy += hop)
                                for (int dx = -reach; dx <= reach; dx += hop)
                                {
                                    int x = (int)c.p[i] + dx, y = (int)c.p[i + 1] + dy;
                                    if (x < 0 || y < 0 || x >= C || y >= R || double.IsNaN(lakes[y * C + x])) continue;
                                    under = Math.Max(under, lakes[y * C + x] * eq - c.line.level - shift);
                                }
                    shift += Math.Ceiling(under / eq - 1e-6) * eq;
                }
                foreach (Contour c in list)
                {
                    c.line.level += shift;
                    Fix(c.p, c.line.level, sum, count, C, R);
                }
            }
            log?.Invoke(looseCount + " short contour pieces in " + groups.Count + " loose groups put on the ground round them");
            if (!Fill(z, isFixed, sum, count, R, C)) return null;
        }

        // ---- A small knoll or hollow on a slope: level with the ground round it ----
        // An innermost ring whose level came from the rays alone (not from a ring round it) can end up one interval
        // too low for a knoll (or too high for a hollow): the ground round it is then above its top and it becomes a
        // pit (2026-11-22). The ground round the ring is filled again without the ring, and a knoll's ring is put at
        // the first contour level at or above that ground (a hollow's at the first at or below).
        int moved = 0;
        foreach (Contour c in contours)
        {
            if (!known[c.id] || certain[c.id] || hasInside[c.id] || !c.line.closed) continue;
            double without = GroundWithout(c.p, z, isFixed, sum, count, C, R);
            if (double.IsNaN(without)) continue;
            double at = c.line.level / eq, g = without / eq;
            double want = c.line.hollow ? Math.Min(at, Math.Floor(g + 0.1)) : Math.Max(at, Math.Ceiling(g - 0.1));
            if (want == at) continue;
            double shift = (want - at) * eq;
            for (int i = 0; i + 3 < c.p.Length; i += 2)
                GridBuilder.Supercover(c.p[i], c.p[i + 1], c.p[i + 2], c.p[i + 3], C, R, (x, y) => sum[y * C + x] += shift);
            c.line.level = want * eq;
            moved++;
        }
        if (moved > 0 && !Fill(z, isFixed, sum, count, R, C)) return null;

        // ---- Form lines: half way between the contours round them ----
        // A closed form line is a small knoll, or a small hollow when it has a slope tick (2026-11-20, Anders: hollows
        // drawn with form lines on Illern came out as knolls; the form lines' ticks (103.1) were not read at all)
        foreach (Line l in lines)
        {
            if (!l.formLine || !l.closed) continue;
            foreach (double[] t in ticks)
            {
                if (!NearLine(l.xy, t[0], t[1], 2.5)) continue;
                // With its direction: a hollow when the tick points into the ring, a knoll when it points out
                if (t.Length >= 5 && !double.IsNaN(t[3])) l.hollow = Inside(l.xy, t[0] + t[3] * 2, t[1] + t[4] * 2);
                else l.hollow = true;
                break;
            }
        }
        var rings = new List<Ring>();
        foreach (Contour c in contours)
            if (c.line.closed && c.line.solved) rings.Add(new Ring(c.line));
        int forms = 0;
        foreach (Line l in lines)
        {
            if (!l.formLine || l.xy.Length < 4) continue;
            var q = new double[l.xy.Length];
            double m = 0; int n = 0;
            for (int i = 0; i < q.Length; i += 2)
            {
                q[i] = (l.xy[i] - ox) / res; q[i + 1] = (l.xy[i + 1] - oy) / res;
                int cx = (int)Math.Floor(q[i]), cy = (int)Math.Floor(q[i + 1]);
                if (cx < 0 || cy < 0 || cx >= C || cy >= R) continue;
                m += z[cy * C + cx]; n++;
            }
            if (n == 0) continue;
            m /= n;
            // Inside a closed contour the ground is above its level for a hill, below for a hollow, so the form line
            // is half a contour above (or below) it, or further when it lies above a contour drawn in part inside.
            // The fill's own height is not trusted there: where two contours run close it sinks below the ring's
            // level, and a knoll's form line on a hilltop was put half a contour down, digging a hollow round the
            // top (2026-11-22, Anders: a hill with a rim, a big hollow and a small knoll in the middle).
            Line ring = Enclosing(rings, l.xy);
            if (ring != null && !ring.hollow)
                l.level = ring.level + (Math.Max(0, Math.Floor((m - ring.level) / eq + 0.1)) + 0.5) * eq;
            else if (ring != null)
                l.level = ring.level - (Math.Max(0, Math.Floor((ring.level - m) / eq + 0.1)) + 0.5) * eq;
            else if (l.closed && l.hollow) l.level = (Math.Ceiling(m / eq - 0.02) - 0.5) * eq;
            else if (l.closed) l.level = (Math.Floor(m / eq + 0.02) + 0.5) * eq;
            else l.level = (Math.Floor(m / eq) + 0.5) * eq;
            l.solved = true;
            Fix(q, l.level, sum, count, C, R);
            forms++;
        }
        if (forms > 0) Fill(z, isFixed, sum, count, R, C);
        // The fill bends sharply at every fixed line and steps along the grid cells: a light smoothing rounds that
        // off and moves no contour more than a metre or so
        Blur(z, R, C, 2);

        double min = double.MaxValue;
        for (int i = 0; i < z.Length; i++) min = Math.Min(min, z[i]);
        var fine = new TvHeights { cell = (float)res, minx = grid.minx, miny = grid.miny, cols = C, rows = R, h = new float[R * C] };
        for (int i = 0; i < z.Length; i++) fine.h[i] = (float)(z[i] - min);
        foreach (Line l in lines) if (l.solved) l.level -= min;
        log?.Invoke($"{contours.Count} contours ({knownSlope} with known slope, {dropped} pairs left apart, {nested} set by the ring round them, {moved} small rings moved to the ground round them), {forms} form lines, {edges.Count} pairs, {C}x{R} cells");
        return fine;
    }

    // A contour cut where it runs under a bridge (a sprint map draws the bridge over it) goes on beyond: two open
    // contour ends facing each other straight across a multi-level tag line, at most JoinReach apart, are one contour
    // (2026-12-11, Anders on ML test: "för mig är det hela samma höjdkurva. För de sitter ihop"; the piece east of the
    // Ponte di Carignano stood 12 m above its other half west of it). Each end is joined once, the nearest first.
    // So are two ends on either side of a stairway or a tunnel's edge, at most CutReach apart (2026-12-31, ML test
    // 3095,3278: the contours stop at the stairs over the tunnel and go on a few metres past them; with nothing that
    // tied the two sides together the hill south of it came out the wrong way up, a bank of 17 m along the tunnel).
    static List<Line> JoinUnderBridges(List<Line> lines, bool[] tagCell, double ox, double oy, double res, int C, int R, Action<string> log,
                                       WallIndex walls = null, bool[] upOnBridge = null, WallIndex cuts = null)
    {
        var ends = new List<(int line, int end, double x, double y, double dx, double dy)>();
        for (int li = 0; li < lines.Count; li++)
        {
            Line l = lines[li];
            if (l.formLine || l.closed || l.xy.Length < 4) continue;
            for (int e = 0; e < 2; e++)
            {
                double[] p = l.xy;
                int n = p.Length / 2, i = e == 0 ? 0 : n - 1, step = e == 0 ? 1 : -1, k = i + step;
                double x = p[2 * i], y = p[2 * i + 1];
                while (k + step >= 0 && k + step < n && MapGeometry.Dist(x, y, p[2 * k], p[2 * k + 1]) < 3) k += step;
                double d = MapGeometry.Dist(x, y, p[2 * k], p[2 * k + 1]);
                if (d < 1e-6) continue;
                ends.Add((li, e, x, y, (x - p[2 * k]) / d, (y - p[2 * k + 1]) / d));
            }
        }
        bool CrossesTag(double x0, double y0, double x1, double y1)
        {
            if (tagCell == null) return false;
            double len = MapGeometry.Dist(x0, y0, x1, y1);
            for (double s = 0; s <= len; s += res * 0.4)
            {
                int cx = (int)Math.Floor((x0 + (x1 - x0) * s / len - ox) / res), cy = (int)Math.Floor((y0 + (y1 - y0) * s / len - oy) / res);
                if (cx >= 0 && cy >= 0 && cx < C && cy < R && tagCell[cy * C + cx]) return true;
            }
            return false;
        }
        // Every line's segments by 10 m squares: a join never crosses another contour (contours never cross; 2026-12-18,
        // Anders on ML test 2876,1526: the contour on the slope beside the bridge was joined to one 24 m off down the
        // hill, straight across two others, and the slope sank 5 m into a ditch along the bridge)
        var segs = new Dictionary<long, List<(int line, double ax, double ay, double bx, double by)>>();
        long SegKey(int x, int y) => (long)x * 1000003L + y;
        for (int li = 0; li < lines.Count; li++)
        {
            // (not a bridge's own contours, up on it: a join runs under them)
            if (upOnBridge != null && upOnBridge[li]) continue;
            double[] p = lines[li].xy;
            for (int i = 0; i + 3 < p.Length; i += 2)
            {
                int x0 = (int)Math.Floor(Math.Min(p[i], p[i + 2]) / 10), x1 = (int)Math.Floor(Math.Max(p[i], p[i + 2]) / 10);
                int y0 = (int)Math.Floor(Math.Min(p[i + 1], p[i + 3]) / 10), y1 = (int)Math.Floor(Math.Max(p[i + 1], p[i + 3]) / 10);
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                    {
                        if (!segs.TryGetValue(SegKey(x, y), out var l)) segs[SegKey(x, y)] = l = new List<(int, double, double, double, double)>();
                        l.Add((li, p[i], p[i + 1], p[i + 2], p[i + 3]));
                    }
            }
        }
        bool Cut(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
        {
            double d1 = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax), d2 = (bx - ax) * (dy - ay) - (by - ay) * (dx - ax);
            double d3 = (dx - cx) * (ay - cy) - (dy - cy) * (ax - cx), d4 = (dx - cx) * (by - cy) - (dy - cy) * (bx - cx);
            return (d1 > 0) != (d2 > 0) && (d3 > 0) != (d4 > 0);
        }
        bool CrossesContour(double x0, double y0, double x1, double y1, int la, int lb)
        {
            int cx0 = (int)Math.Floor(Math.Min(x0, x1) / 10), cx1 = (int)Math.Floor(Math.Max(x0, x1) / 10);
            int cy0 = (int)Math.Floor(Math.Min(y0, y1) / 10), cy1 = (int)Math.Floor(Math.Max(y0, y1) / 10);
            for (int x = cx0; x <= cx1; x++)
                for (int y = cy0; y <= cy1; y++)
                    if (segs.TryGetValue(SegKey(x, y), out var l))
                        foreach (var g in l)
                            if (g.line != la && g.line != lb && Cut(x0, y0, x1, y1, g.ax, g.ay, g.bx, g.by)) return true;
            return false;
        }
        var pairs = new List<(double d, int a, int b)>();
        for (int a = 0; a < ends.Count; a++)
            for (int b = a + 1; b < ends.Count; b++)
            {
                var ea = ends[a]; var eb = ends[b];
                if (ea.line == eb.line || lines[ea.line].index != lines[eb.line].index) continue;
                double dx = eb.x - ea.x, dy = eb.y - ea.y, d = Math.Sqrt(dx * dx + dy * dy);
                if (d < 1.5 || d > JoinReach) continue;
                dx /= d; dy /= d;
                if (ea.dx * dx + ea.dy * dy < 0.8 || -(eb.dx * dx + eb.dy * dy) < 0.8) continue;
                if (!CrossesTag(ea.x, ea.y, eb.x, eb.y) && (cuts == null || d > CutReach || cuts.Cross(ea.x, ea.y, eb.x, eb.y, 0) < 0)) continue;
                // Two contours that meet at a wall are two (SplitAtWalls): ends a step apart with a wall between. A way
                // under a bridge crosses the walls at its mouths too, but its ends lie the bridge's width apart
                if (walls != null && d < MeetAtWall && walls.Cross(ea.x, ea.y, eb.x, eb.y, 0) >= 0) continue;
                if (CrossesContour(ea.x, ea.y, eb.x, eb.y, ea.line, eb.line)) continue;
                pairs.Add((d, a, b));
            }
        if (pairs.Count == 0) return lines;
        pairs.Sort((p, q) => p.d.CompareTo(q.d));
        var chords = new List<(double ax, double ay, double bx, double by)>();
        // Union of lines: each line's ends joined at most once each; a chain is put together line by line
        var usedEnd = new HashSet<int>();
        var next = new Dictionary<(int, int), (int line, int end)>();   // (line, end) -> the (line, end) it is joined to
        var find = new int[lines.Count];
        for (int i = 0; i < find.Length; i++) find[i] = i;
        int Root(int i) { while (find[i] != i) i = find[i] = find[find[i]]; return i; }
        int joined = 0;
        foreach (var (d, a, b) in pairs)
        {
            if (usedEnd.Contains(a) || usedEnd.Contains(b)) continue;
            var ea = ends[a]; var eb = ends[b];
            if (Root(ea.line) == Root(eb.line)) continue;   // it would close a ring through two bridges: left apart
            // (nor across another join)
            bool across = false;
            foreach (var c in chords)
                if (Cut(ea.x, ea.y, eb.x, eb.y, c.ax, c.ay, c.bx, c.by)) { across = true; break; }
            if (across) continue;
            chords.Add((ea.x, ea.y, eb.x, eb.y));
            usedEnd.Add(a); usedEnd.Add(b);
            find[Root(ea.line)] = Root(eb.line);
            next[(ea.line, ea.end)] = (eb.line, eb.end);
            next[(eb.line, eb.end)] = (ea.line, ea.end);
            joined++;
        }
        var result = new List<Line>();
        var done = new bool[lines.Count];
        for (int li = 0; li < lines.Count; li++)
        {
            if (done[li]) continue;
            if (lines[li].formLine || lines[li].closed || (!next.ContainsKey((li, 0)) && !next.ContainsKey((li, 1)))) { result.Add(lines[li]); done[li] = true; continue; }
            // Walk back to the chain's start: a line whose end 0 or 1 is free
            int cur = li, freeEnd = next.ContainsKey((li, 0)) ? 1 : 0;
            if (next.ContainsKey((li, 0)) && next.ContainsKey((li, 1)))
            {
                int guard = 0;
                (int line, int end) at = (li, 0);
                while (next.TryGetValue(at, out var o) && guard++ < 1000) { at = (o.line, 1 - o.end); }
                cur = at.line; freeEnd = at.end;
            }
            // From the start's free end through the chain
            var xy = new List<double>();
            var under = new List<int>();
            bool index = lines[cur].index;
            int g2 = 0;
            while (g2++ < 1000)
            {
                done[cur] = true;
                double[] p = lines[cur].xy;
                double[] q = freeEnd == 0 ? p : Reverse(p);
                if (xy.Count > 0) under.Add(xy.Count - 2);
                xy.AddRange(q);
                int outEnd = 1 - freeEnd;
                if (!next.TryGetValue((cur, outEnd), out var o)) break;
                cur = o.line; freeEnd = o.end;
            }
            result.Add(new Line { xy = xy.ToArray(), index = index, under = under });
        }
        log?.Invoke(joined + " contours joined under bridges");
        return result;
    }

    // The walls' segments by 10 m squares, for where a segment crosses one
    class WallIndex
    {
        const double B = 10;
        readonly Dictionary<long, List<(double ax, double ay, double bx, double by)>> hash = new Dictionary<long, List<(double, double, double, double)>>();
        static long Key(int x, int y) => (long)x * 1000003L + y;
        public WallIndex(List<double[]> walls)
        {
            foreach (double[] w in walls)
                for (int i = 0; i + 3 < w.Length; i += 2)
                {
                    double ax = w[i], ay = w[i + 1], bx = w[i + 2], by = w[i + 3];
                    int x0 = (int)Math.Floor(Math.Min(ax, bx) / B), x1 = (int)Math.Floor(Math.Max(ax, bx) / B);
                    int y0 = (int)Math.Floor(Math.Min(ay, by) / B), y1 = (int)Math.Floor(Math.Max(ay, by) / B);
                    for (int x = x0; x <= x1; x++)
                        for (int y = y0; y <= y1; y++)
                        {
                            if (!hash.TryGetValue(Key(x, y), out var l)) hash[Key(x, y)] = l = new List<(double, double, double, double)>();
                            l.Add((ax, ay, bx, by));
                        }
                }
        }
        // Where segment p->q first crosses a wall after the fraction from (0..1), or -1
        public double Cross(double px, double py, double qx, double qy, double from)
        {
            double best = 2;
            int x0 = (int)Math.Floor(Math.Min(px, qx) / B), x1 = (int)Math.Floor(Math.Max(px, qx) / B);
            int y0 = (int)Math.Floor(Math.Min(py, qy) / B), y1 = (int)Math.Floor(Math.Max(py, qy) / B);
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    if (!hash.TryGetValue(Key(x, y), out var l)) continue;
                    foreach (var w in l)
                    {
                        double rx = qx - px, ry = qy - py, sx = w.bx - w.ax, sy = w.by - w.ay;
                        double den = rx * sy - ry * sx;
                        if (Math.Abs(den) < 1e-9) continue;
                        double t = ((w.ax - px) * sy - (w.ay - py) * sx) / den, u = ((w.ax - px) * ry - (w.ay - py) * rx) / den;
                        if (t > from + 1e-9 && t <= 1 && u >= 0 && u <= 1 && t < best) best = t;
                    }
                }
            return best <= 1 ? best : -1;
        }
    }

    // Contours cut where they cross an impassable wall (515): the pieces either side are two contours that meet at the
    // wall, never one (2026-12-11, Anders on ML test: the contour across the Ponte di Carignano at T1 and the one up the
    // slope beside it "är 2 olika kurvor som bara råkar mötas vid brons mur"; the bridge sank to the slope's level)
    static List<Line> SplitAtWalls(List<Line> lines, WallIndex wallIndex, Action<string> log)
    {
        double Cross(double px, double py, double qx, double qy, double from) => wallIndex.Cross(px, py, qx, qy, from);
        var result = new List<Line>();
        int cuts = 0;
        foreach (Line l in lines)
        {
            if (l.formLine || l.xy.Length < 4) { result.Add(l); continue; }
            var pieces = new List<List<double>>();
            var cur = new List<double> { l.xy[0], l.xy[1] };
            for (int i = 0; i + 3 < l.xy.Length; i += 2)
            {
                double px = l.xy[i], py = l.xy[i + 1], qx = l.xy[i + 2], qy = l.xy[i + 3];
                double from = 0;
                while (true)
                {
                    double t = Cross(px, py, qx, qy, from);
                    if (t < 0) break;
                    double cx = px + (qx - px) * t, cy = py + (qy - py) * t;
                    cur.Add(cx); cur.Add(cy);
                    pieces.Add(cur);
                    cur = new List<double> { cx, cy };
                    from = t;
                    cuts++;
                }
                cur.Add(qx); cur.Add(qy);
            }
            pieces.Add(cur);
            if (pieces.Count == 1) { result.Add(l); continue; }
            // A ring cut at a wall is open now; its first and last pieces are one piece
            if (l.closed && pieces.Count > 1)
            {
                var last = pieces[pieces.Count - 1];
                last.AddRange(pieces[0].GetRange(2, pieces[0].Count - 2));
                pieces[0] = last;
                pieces.RemoveAt(pieces.Count - 1);
            }
            foreach (var pc in pieces)
            {
                double[] xy = pc.ToArray();
                if (xy.Length >= 4 && Length(xy) >= 1) result.Add(new Line { xy = xy, index = l.index });
            }
        }
        log?.Invoke(cuts + " contours cut at walls");
        return result;
    }

    // Which of the lines lie up on a bridge: most of the line inside (or within BridgePad of) the outline round a group
    // of multi-level tag lines (the mouths of the ways under one bridge, each tag within TagGroup of another; ML test,
    // Ponte di Carignano: the mouths of T9 and T10 and the contour on the pier between them)
    public static bool[] OnBridges(List<Line> lines, List<double[]> tags)
    {
        var flags = new bool[lines.Count];
        if (tags == null || tags.Count < 2) return flags;
        int T = tags.Count;
        var find = new int[T];
        for (int i = 0; i < T; i++) find[i] = i;
        int Root(int i) { while (find[i] != i) i = find[i] = find[find[i]]; return i; }
        for (int a = 0; a < T; a++)
            for (int b = a + 1; b < T; b++)
            {
                if (Root(a) == Root(b)) continue;
                bool close = false;
                for (int i = 0; i + 1 < tags[a].Length && !close; i += 2)
                    for (int j = 0; j + 1 < tags[b].Length && !close; j += 2)
                        close = MapGeometry.Dist(tags[a][i], tags[a][i + 1], tags[b][j], tags[b][j + 1]) <= TagGroup;
                if (close) find[Root(a)] = Root(b);
            }
        var hulls = new List<double[]>();
        var groups = new Dictionary<int, List<int>>();
        for (int i = 0; i < T; i++) { int r = Root(i); if (!groups.TryGetValue(r, out var g)) groups[r] = g = new List<int>(); g.Add(i); }
        foreach (var g in groups.Values)
        {
            if (g.Count < 2) continue;
            var pts = new List<(double x, double y)>();
            foreach (int i in g) for (int q = 0; q + 1 < tags[i].Length; q += 2) pts.Add((tags[i][q], tags[i][q + 1]));
            double[] hull = Hull(pts);
            if (hull == null || Math.Abs(MapGeometry.SignedArea(hull)) > BridgeArea) continue;
            hulls.Add(hull);
        }
        if (hulls.Count == 0) return flags;
        for (int li = 0; li < lines.Count; li++)
        {
            Line l = lines[li];
            if (l.formLine || l.xy == null || l.xy.Length < 4) continue;
            double[] p = l.xy;
            int inside = 0, all = 0;
            for (int i = 0; i + 3 < p.Length; i += 2)
            {
                double len = MapGeometry.Dist(p[i], p[i + 1], p[i + 2], p[i + 3]);
                for (double s = 0; s < len; s += 1)
                {
                    double x = p[i] + (p[i + 2] - p[i]) * s / len, y = p[i + 1] + (p[i + 3] - p[i + 1]) * s / len;
                    all++;
                    foreach (double[] h in hulls)
                        if (Inside(h, x, y) || DistToLine(h, x, y, BridgePad) <= BridgePad) { inside++; break; }
                }
                if (all > 400 && inside == 0) break;
            }
            flags[li] = all > 0 && inside >= all * 0.6;
        }
        return flags;
    }

    // Convex hull, closed (first point repeated); null for fewer than 3 points
    static double[] Hull(List<(double x, double y)> pts)
    {
        if (pts.Count < 3) return null;
        pts.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
        var h = new List<(double x, double y)>();
        double Cross((double x, double y) o, (double x, double y) a, (double x, double y) b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
        for (int pass = 0; pass < 2; pass++)
        {
            int start = h.Count;
            for (int k = 0; k < pts.Count; k++)
            {
                var pt = pass == 0 ? pts[k] : pts[pts.Count - 1 - k];
                while (h.Count >= start + 2 && Cross(h[h.Count - 2], h[h.Count - 1], pt) <= 0) h.RemoveAt(h.Count - 1);
                h.Add(pt);
            }
            h.RemoveAt(h.Count - 1);
        }
        if (h.Count < 3) return null;
        var r = new double[h.Count * 2 + 2];
        for (int i = 0; i < h.Count; i++) { r[2 * i] = h[i].x; r[2 * i + 1] = h[i].y; }
        r[h.Count * 2] = h[0].x; r[h.Count * 2 + 1] = h[0].y;
        return r;
    }

    const double TagGroup = 20;      // metres: tag lines this close are the mouths under one bridge
    const double BridgeArea = 4000;  // square metres: a bigger group of tags (a whole multi-level quarter) is no one bridge
    const double BridgePad = 3;      // metres: a contour this close outside the tags' outline is up on the bridge too
    const double AcrossWall = 0.15;  // a ray's weight between two contours with a wall or a bridge's edge between them
    const double CutReach = 8;       // metres: contour ends this close with a stairway or a tunnel's edge between are one contour
    const double MeetAtWall = 6;     // metres: contour ends closer than this with a wall between meet at the wall
    const double JoinReach = 30;     // metres: the widest bridge a contour is joined across
    const double SmallRing = 400;    // metres round: a closed contour this short with no tick and no contour inside is a knoll
    const double SureHill = 100;     // a ring that must be a hill: no tick, no pair and no turned hillside outweighs it
    const double WetBasin = 1.5;     // a basin has so many times more of its water inside its ring than round it
    const double WetShare = 0.1;     // metres of water inside a ring for each metre of its line, above which it can be a basin
    const double HillFills = 0.1;    // the share of a ring a sure hill inside it must fill for the ring to be one too
    const double TopVote = 2;        // the hilltop's side: more than the 10 m grid's hint, less than a tick or a ring
    const int TopSteps = 15;         // contours walked at most to find a top

    // ---- Contour pieces not tied to the rest of the map ----
    // The contours in groups that no pair of the rays ties to the main body of the map's contours (the biggest group by
    // length), however long: the solver sees only steps between neighbours, so such a group had no level from the map
    // at all and kept the solver's zero, 60 m on Bergen (Ängaryd skog: groups of 52-280 m 25-30 m off; Stöeryd 58 and
    // 544 m, 30-35 m off). A ring whose level the ring round it set (NestLevels) goes with that ring: it ties its group to
    // the main body only where that ring is tied to it (2027-01-02, Oslo: a ring in a ring on Tjuvholmen, a headland of
    // 700 m of contours with water all round, kept the whole of it at the solver's zero, 88 m over the harbour).
    static bool[] LooseGroups(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, double[] weight, bool[] known,
                              int[] ringOf, out int looseCount, out int[] group)
    {
        int n = contours.Count + 1;
        var parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;
        int Find(int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
        for (int e = 0; e < edges.Count; e++)
            if (weight[e] > 0) { int a = Find(edges[e].a), b = Find(edges[e].b); if (a != b) parent[a] = b; }
        foreach (Contour c in contours)
            if (ringOf[c.id] != 0) { int a = Find(c.id), b = Find(ringOf[c.id]); if (a != b) parent[a] = b; }
        var length = new double[n];
        foreach (Contour c in contours)
            if (known[c.id]) length[Find(c.id)] += Length(c.line.xy);
        int main = 0;
        for (int i = 1; i < n; i++) if (length[i] > length[main]) main = i;
        var loose = new bool[n];
        group = new int[n];
        looseCount = 0;
        foreach (Contour c in contours)
        {
            int g = Find(c.id);
            group[c.id] = g;
            if (!known[c.id] || g == main) continue;
            loose[c.id] = true;
            looseCount++;
        }
        return loose;
    }

    // For each contour, which side is up from the nearest top or bottom: walking from contour to contour straight out
    // to each side (always on, away from the one before), a knoll ring with nothing inside it is a top, a hollow ring
    // with nothing inside it a bottom. 1: the left side is up, -1: the right, 0: not clear (tops on both sides, or
    // none found). Uses only the map: the rings and their ticks.
    static int[] TopSides(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, List<int>[] adj)
    {
        var result = new int[contours.Count + 1];
        var innermost = new int[contours.Count + 1];   // 1 a top, -1 a bottom, 0 not an innermost ring
        foreach (Contour c in contours)
        {
            if (!c.line.closed) continue;
            int inside = MapGeometry.SignedArea(c.p) > 0 ? 1 : -1;
            bool any = false;
            foreach (int e in adj[c.id])
            {
                var ed = edges[e];
                int side = ed.a == c.id ? ed.sa : ed.sb;
                if (side == inside) { any = true; break; }
            }
            if (!any) innermost[c.id] = c.line.hollow ? -1 : 1;
        }
        var seen = new HashSet<int>();
        // What lies that way: 1 a top, -1 a bottom, 0 nothing found; and after how many contours
        int Walk(int start, int side, out int steps)
        {
            seen.Clear();
            seen.Add(start);
            int cur = start, s = side;
            steps = 0;
            for (int step = 0; step < TopSteps; step++)
            {
                steps = step + 1;
                int bestE = -1;
                double bestW = 0;
                foreach (int e in adj[cur])
                {
                    var ed = edges[e];
                    int mine = ed.a == cur ? ed.sa : ed.sb;
                    if (mine != s || ed.w <= bestW) continue;
                    bestW = ed.w;
                    bestE = e;
                }
                if (bestE < 0) return 0;
                var be = edges[bestE];
                int next = be.a == cur ? be.b : be.a;
                int back = be.a == cur ? be.sb : be.sa;     // the side of next where cur lies
                if (!seen.Add(next)) return 0;
                if (innermost[next] != 0)
                {
                    int inside = MapGeometry.SignedArea(contours[next - 1].p) > 0 ? 1 : -1;
                    if (back != inside) return innermost[next];   // came in from outside: the top or bottom itself
                }
                cur = next;
                s = -back;
            }
            return 0;
        }
        foreach (Contour c in contours)
        {
            if (innermost[c.id] != 0) continue;   // its own ring says it already
            int left = Walk(c.id, 1, out int nl), right = Walk(c.id, -1, out int nr);
            // Going on past the bottom of a valley climbs the next hill, so a top can lie both ways: the nearer top,
            // fewer contours to climb, is the one this contour belongs to (and the nearer bottom likewise)
            double l = left == 0 ? 0 : left / (double)nl, r = right == 0 ? 0 : right / (double)nr;
            result[c.id] = l > r + 1e-9 ? 1 : r > l + 1e-9 ? -1 : 0;
        }
        return result;
    }

    const int AnswerWeight = 4;      // an answer counts as four slope ticks on each of the two contours
    const double Forced = 10000;     // an answered pair's weight: above any pair the rays found (they sort first)
    const double AskApart = 4;       // metres between the two contours of a ring's question where it is asked
    const double AskAbove = 25;      // metres: shorter uncertain pieces are not asked about
    const double MisfitBy = 0.75;    // intervals: a pair whose solved levels are this far from what the map says
    const double MisfitFacing = 2;   // rays (10 m each) the pair must face each other along to be asked about

    // The pieces of the map (Orient) whose slope nothing certain says: no slope tick, no knoll ring and no answer in
    // any of their contours. Each is asked about once, with its contour that faces a neighbour the most and that
    // neighbour (one in a certain piece when there is one, so the player compares it with a slope that is known).
    static void AskPieces(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, int[] forced, double[] strong, int[] topSide,
                          int[] pieceOf, Dictionary<long, double[]> closest, double ox, double oy, double res, List<HeightQuestion> questions)
    {
        int n = contours.Count + 1;
        var sure = new bool[n];
        var length = new double[n];
        var topsFor = new int[n];
        var topsAgainst = new int[n];
        foreach (Contour c in contours)
        {
            int r = pieceOf[c.id];
            if (Math.Abs(strong[c.id]) >= 3) sure[r] = true;
            length[r] += Length(c.line.xy);
            if (topSide[c.id] == 0 || c.orientation == 0) continue;
            if (topSide[c.id] == c.orientation) topsFor[r]++; else topsAgainst[r]++;
        }
        // A piece whose contours all see the hilltop on the side the slope was found to go up is sure too
        for (int r = 1; r < n; r++)
            if (topsFor[r] > 0 && topsAgainst[r] == 0) sure[r] = true;
        // The best pair for each uncertain piece
        var best = new int[n];
        var score = new double[n];
        for (int i = 0; i < n; i++) best[i] = -1;
        for (int e = 0; e < edges.Count; e++)
        {
            var ed = edges[e];
            if (forced[e] != 0) continue;
            for (int end = 0; end < 2; end++)
            {
                int a = end == 0 ? ed.a : ed.b, b = end == 0 ? ed.b : ed.a, r = pieceOf[a];
                if (sure[r]) continue;
                double s = ed.w * (sure[pieceOf[b]] ? 2 : 1);
                if (s <= score[r]) continue;
                score[r] = s;
                best[r] = e * 2 + end;
            }
        }
        var found = new List<HeightQuestion>();
        for (int r = 1; r < n; r++)
        {
            if (best[r] < 0 || length[r] < AskAbove) continue;
            var ed = edges[best[r] / 2];
            bool first = best[r] % 2 == 0;
            if (OnTop(contours[ed.a - 1], contours[ed.b - 1])) continue;
            HeightQuestion q = Question(contours, first ? ed.a : ed.b, first ? ed.b : ed.a, closest, ox, oy, res);
            if (q == null) continue;
            q.length = length[r];
            found.Add(q);
        }
        found.Sort((x, y) => y.length.CompareTo(x.length));
        questions.AddRange(found);
    }

    // Closed contours without ticks where the map leaves it open if they are a hill or a basin, asked about against the
    // contour outside that faces them best (2027-01-01, Anders: "lägga till alla osäkerheter"): those found to be a
    // hollow (the mapper left out the ticks, or it is a hill), those made a hill though the slopes round them point down to them,
    // and hills that could be a basin: water in them, and the contours round them slope down towards them.
    static void AskRings(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, List<int>[] adj, int[] forced, double[] diff,
                         List<Contour> unsure, Func<Contour, bool> doubtful, Func<Contour, bool> wetInside,
                         Dictionary<long, double[]> closest, double ox, double oy, double res, List<HeightQuestion> questions)
    {
        var found = new List<HeightQuestion>();
        foreach (Contour c in unsure)
        {
            if (c.orientation == 0 || TinyRing(c)) continue;
            int inside = MapGeometry.SignedArea(c.p) > 0 ? 1 : -1;
            double facing = 0, all = 0, bestW = 0;
            HeightQuestion q = null;
            bool answered = false;
            foreach (int e in adj[c.id])
            {
                var ed = edges[e];
                if ((ed.a == c.id ? ed.sa : ed.sb) == inside) continue;
                if (forced[e] != 0) { answered = true; break; }
                all += ed.w;
                if (Math.Abs(diff[e]) < 0.5) facing += ed.w;
                if (ed.w <= bestW || OnTop(contours[ed.a - 1], contours[ed.b - 1])) continue;
                HeightQuestion at = Question(contours, c.id, ed.a == c.id ? ed.b : ed.a, closest, ox, oy, res);
                if (at == null) continue;
                bestW = ed.w;
                q = at;
            }
            if (answered || q == null) continue;
            if (!doubtful(c) && !(wetInside(c) && facing > 0.5 * all)) continue;
            bool asked = false;
            foreach (HeightQuestion was in questions)
                if (MapGeometry.Dist(was.ax, was.ay, q.ax, q.ay) + MapGeometry.Dist(was.bx, was.by, q.bx, q.by) < 2
                    || MapGeometry.Dist(was.ax, was.ay, q.bx, q.by) + MapGeometry.Dist(was.bx, was.by, q.ax, q.ay) < 2) { asked = true; break; }
            if (asked) continue;
            q.length = Length(c.line.xy);
            found.Add(q);
        }
        found.Sort((x, y) => y.length.CompareTo(x.length));
        questions.AddRange(found);
    }

    // Pairs of contours that face each other well and whose solved levels are far from what the map says they must
    // be (one interval apart or the same level): the map's marks pull them two ways, and the ground there comes out
    // as a step or a narrow ridge or trench along a contour. Asked about after the uncertain pieces, worst first.
    // A ring straight inside another ring is settled by the ring round it (NestLevels: a hilltop's rings each one higher),
    // so a pair with such a ring is not asked about (2026-11-27, Anders: "det är ju toppen av höjden").
    static void AskMisfits(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, int[] forced, double[] diff, double[] level,
                           bool[] certain, int[] topSide,
                           Dictionary<long, double[]> closest, double ox, double oy, double res, List<HeightQuestion> questions)
    {
        var found = new List<(double score, HeightQuestion q)>();
        for (int e = 0; e < edges.Count; e++)
        {
            var ed = edges[e];
            if (forced[e] != 0 || ed.w < MisfitFacing || certain[ed.a] || certain[ed.b]) continue;
            if (contours[ed.a - 1].orientation == 0 || contours[ed.b - 1].orientation == 0) continue;
            double got = level[ed.b] - level[ed.a], r = Math.Abs(got - diff[e]);
            if (r < MisfitBy) continue;
            // Two or more intervals apart where the map says one, the same way up: the slope is right and only steeper
            // (contours crowd at a cliff and a ray skips one). Higher or lower would not change it, so it is not asked
            // (2026-11-27, Anders: questions the game should have worked out itself)
            if (diff[e] != 0 && Math.Sign(got) == Math.Sign(diff[e])) continue;
            // The way to the nearest hilltop agrees with the levels found: the contour nearer the top (fewer contours
            // to climb) is the higher one, so the pair's own rays were what was off, and there is nothing to ask
            // (2026-11-27, Anders: "den som har kortast linjer upp till toppen, det är ju den som ligger högst upp")
            int byTop = TopVerdict(ed.a, ed.b, ed.sa, ed.sb, topSide);
            if (byTop != 0 && byTop == Math.Sign(got)) continue;
            // A tiny ring (a small knoll or pit, raised or sunk by itself in RunContours) is not worth a question
            if (TinyRing(contours[ed.a - 1]) || TinyRing(contours[ed.b - 1])) continue;
            if (OnTop(contours[ed.a - 1], contours[ed.b - 1])) continue;
            HeightQuestion q = Question(contours, ed.a, ed.b, closest, ox, oy, res);
            if (q == null) continue;
            // Far apart where they face each other: the rays crossed open ground, not a slope between the two
            if (MapGeometry.Dist(q.ax, q.ay, q.bx, q.by) > 60) continue;
            q.length = ed.w * 10;
            q.misfit = true;
            found.Add((ed.w * r, q));
        }
        found.Sort((x, y) => y.score.CompareTo(x.score));
        foreach (var f in found)
        {
            // One question for each place: a misfit usually shows on several pairs side by side
            bool near = false;
            foreach (HeightQuestion q in questions)
                if (MapGeometry.Dist(q.ax, q.ay, f.q.ax, f.q.ay) < 40 || MapGeometry.Dist(q.bx, q.by, f.q.ax, f.q.ay) < 40) { near = true; break; }
            if (!near) questions.Add(f.q);
        }
    }

    // An answered pair's weight in the level solve: as the rays say while the levels go the way the player said
    // (higher may be more than one interval up), very hard when they don't, or when the answer was the same height
    static double HoldAnswer(int forced, double got, double want, double usual)
    {
        if (forced == 0) return usual;
        if (want == 0 || Math.Sign(Math.Round(got)) != Math.Sign(want)) return Forced;
        return Math.Max(usual, 1);
    }

    static bool TinyRing(Contour c) => c.line.closed && Length(c.line.xy) < 60;

    // Two contours drawn on top of each other for a stretch (a line drawn twice, or two pieces that overlap where they
    // were joined): there is no "higher" to see on the map, so they are not asked about (2026-11-27, Anders: "ibland
    // ligger strecken i varandra", the hard questions on Illern). True when 15 m of the shorter one, or a third of it,
    // lies within 1.5 m of the other.
    static bool OnTop(Contour a, Contour b)
    {
        double[] s = a.line.xy, l = b.line.xy;
        double ls = Length(s), ll = Length(l);
        if (ls > ll) { (s, l) = (l, s); ls = ll; }
        if (s.Length < 4 || l.Length < 4) return false;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (int i = 0; i + 1 < l.Length; i += 2)
        {
            minX = Math.Min(minX, l[i]); maxX = Math.Max(maxX, l[i]);
            minY = Math.Min(minY, l[i + 1]); maxY = Math.Max(maxY, l[i + 1]);
        }
        const double Near = 1.5;
        double need = Math.Min(15, ls / 3), onTop = 0;
        for (int i = 0; i + 3 < s.Length; i += 2)
        {
            double x0 = s[i], y0 = s[i + 1], x1 = s[i + 2], y1 = s[i + 3];
            double seg = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            int steps = Math.Max(1, (int)Math.Ceiling(seg));
            for (int k = 0; k < steps; k++)
            {
                double t = (k + 0.5) / steps, x = x0 + (x1 - x0) * t, y = y0 + (y1 - y0) * t;
                if (x < minX - Near || x > maxX + Near || y < minY - Near || y > maxY + Near) continue;
                if (DistToLine(l, x, y, Near) < Near) onTop += seg / steps;
            }
            if (onTop >= need) return true;
        }
        return false;
    }

    // Distance from (x, y) to the polyline, stopping early once under stopAt
    static double DistToLine(double[] l, double x, double y, double stopAt)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 3 < l.Length; i += 2)
        {
            double ax = l[i], ay = l[i + 1], bx = l[i + 2], by = l[i + 3];
            double dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
            double t = len2 > 0 ? Math.Max(0, Math.Min(1, ((x - ax) * dx + (y - ay) * dy) / len2)) : 0;
            double ex = ax + dx * t - x, ey = ay + dy * t - y, d = Math.Sqrt(ex * ex + ey * ey);
            if (d < best) { best = d; if (best < stopAt) return best; }
        }
        return best;
    }

    // Whether b is higher (1) or lower (-1) than its neighbour a by the way to the nearest top from each; 0 when that
    // says nothing or the two disagree. sa: the side of a that b is on, sb: the side of b that a is on.
    static int TopVerdict(int a, int b, int sa, int sb, int[] topSide)
    {
        int fromA = topSide[a] == 0 ? 0 : topSide[a] == sa ? 1 : -1;     // b's side of a is up: b higher
        int fromB = topSide[b] == 0 ? 0 : topSide[b] == sb ? -1 : 1;     // a's side of b is up: b lower
        if (fromA != 0 && fromB != 0 && fromA != fromB) return 0;
        return fromA != 0 ? fromA : fromB;
    }

    // The question for contour a and its neighbour b, at the place they face each other most closely
    static HeightQuestion Question(List<Contour> contours, int a, int b, Dictionary<long, double[]> closest, double ox, double oy, double res)
    {
        if (closest == null) return null;
        if (!closest.TryGetValue((long)a << 32 | (uint)b, out double[] at))
        {
            // Only the other contour's rays met this one: turn that round
            if (!closest.TryGetValue((long)b << 32 | (uint)a, out double[] back)) return null;
            at = new[] { back[2], back[3], back[0], back[1], back[4] };
        }
        return new HeightQuestion
        {
            ax = ox + at[0] * res, ay = oy + at[1] * res, bx = ox + at[2] * res, by = oy + at[3] * res,
            a = contours[a - 1].line.xy, b = contours[b - 1].line.xy
        };
    }

    // The contours still uncertain on a map, biggest first (an empty list when there are none; null when the contours
    // can't be read at all). Slow on a big map: run it on a background thread.
    public static List<HeightQuestion> Questions(TvHeights grid, byte[] linesJson, byte[] pointsJson, double eq, Func<double, double, bool> lakeAt,
                                                 List<double[]> answers, Func<double, double, bool> closedAt = null)
    {
        if (grid == null || grid.h == null || linesJson == null) return null;
        var questions = new List<HeightQuestion>();
        Build(grid, ReadLines(linesJson), ReadTicks(pointsJson), eq > 0.5 ? eq : 5, null, ReadWater(linesJson, pointsJson), lakeAt, answers, questions,
              ReadTags(linesJson), ReadWalls(linesJson), ReadCuts(linesJson));
        // Not about the legend, a badge or anything else printed round the map (2026-11-27, Anders: Störyd asked
        // about the contour sample in the legend)
        if (closedAt != null) questions.RemoveAll(q => closedAt(q.ax, q.ay) || closedAt(q.bx, q.by));
        return questions;
    }

    // Whether a place lies in the part of the map the import closed off: outside the map edge, or the legend, logos and
    // the like in the margin. True when every cell within 15 m has no speed (a building or a lake is not that big
    // round a contour). grid: grid.bytes, plain.
    public static Func<double, double, bool> ClosedTest(byte[] grid)
    {
        try
        {
            if (grid == null || grid.Length < 36 || BitConverter.ToInt32(grid, 0) != 0x4452474F) return null;
            float minx = BitConverter.ToSingle(grid, 8), miny = BitConverter.ToSingle(grid, 12), cell = BitConverter.ToSingle(grid, 24);
            int rows = BitConverter.ToInt32(grid, 28), cols = BitConverter.ToInt32(grid, 32);
            long count = (long)rows * cols;
            if (rows <= 0 || cols <= 0 || cell <= 0f || grid.Length < 36 + count * 4) return null;
            var speed = new float[count];
            Buffer.BlockCopy(grid, 36, speed, 0, (int)count * 4);
            int k = Math.Max(1, (int)Math.Ceiling(15 / cell));
            return (e, n) =>
            {
                int c0 = (int)Math.Round((e - minx) / cell), r0 = (int)Math.Round((n - miny) / cell);
                if (r0 < 0 || c0 < 0 || r0 >= rows || c0 >= cols) return true;
                for (int r = r0 - k; r <= r0 + k; r++)
                    for (int c = c0 - k; c <= c0 + k; c++)
                        if (r >= 0 && c >= 0 && r < rows && c < cols && speed[r * cols + c] > 0f) return false;
                return true;
            };
        }
        catch (Exception) { return null; }
    }

    // An answer: a point on contour A, a point on contour B (game metres) and 1 when A is higher, -1 lower, 0 as high
    public static double[] Answer(HeightQuestion q, int relation)
    {
        return new[] { Math.Round(q.ax, 2), Math.Round(q.ay, 2), Math.Round(q.bx, 2), Math.Round(q.by, 2), Math.Sign(relation) };
    }

    // The answers kept in points.json ("HeightAnswers": [ax, ay, bx, by, relation, ...] after the features, written by
    // the import from MapPackageInfo.heightAnswers), so the 3D ground made from the file is remade when they change
    public static List<double[]> ReadAnswers(byte[] pointsJson)
    {
        var list = new List<double[]>();
        if (pointsJson == null) return list;
        string text = System.Text.Encoding.UTF8.GetString(pointsJson);
        int at = text.LastIndexOf("\"HeightAnswers\":[", StringComparison.Ordinal);
        if (at < 0) return list;
        int close = text.IndexOf(']', at);
        if (close < 0) return list;
        string[] parts = text.Substring(at + 17, close - at - 17).Split(',');
        for (int i = 0; i + 4 < parts.Length; i += 5)
        {
            var v = new double[5];
            bool ok = true;
            for (int k = 0; k < 5; k++) ok &= double.TryParse(parts[i + k], NumberStyles.Float, CultureInfo.InvariantCulture, out v[k]);
            if (ok) list.Add(v);
        }
        return list;
    }

    // Only the points that are real slope ticks, on a contour or form line and across it (ContourHeights.RealTicks)
    static List<double[]> RealTicks(List<Line> lines, List<double[]> ticks)
    {
        if (ticks == null || ticks.Count == 0) return ticks ?? new List<double[]>();
        var xy = new List<double[]>();
        foreach (Line l in lines) xy.Add(l.xy);
        int n = ticks.Count;
        double[] px = new double[n], py = new double[n], dx = new double[n], dy = new double[n];
        var code = new int[n];
        for (int t = 0; t < n; t++)
        {
            double[] k = ticks[t];
            px[t] = k[0]; py[t] = k[1];
            dx[t] = k.Length >= 5 ? k[3] : double.NaN;
            dy[t] = k.Length >= 5 ? k[4] : double.NaN;
            code[t] = k.Length >= 6 ? (int)k[5] : (k.Length > 2 && k[2] > 0 ? 103001 : 101001);
        }
        bool[] ok = ContourHeights.RealTicks(xy, px, py, dx, dy, code, 2.0);
        var kept = new List<double[]>();
        for (int t = 0; t < n; t++) if (ok[t]) kept.Add(ticks[t]);
        return kept;
    }

    // ---- Lakes and ponds lie flat, under every contour round them ----
    // No contour is drawn across water, so the ground over a lake was filled in from the contours on its far shores
    // and rose above the contour along its own bank: a ditch ran along the shore (Delsjön, Fossum), and the water of a
    // large lake sloped. Each piece of open water is held at one level, a fifth of an interval under the contour met
    // going out from it (within 25 m), when at least four in five of those contours are at the same level. Else it is
    // a river running downhill, or the contours round it don't agree: left to the contours. Returns each cell's water
    // level (in intervals; NaN on land), or null.
    const double SeaArea = 20000, SeaCore = 5000;  // square metres: the whole piece of water, and what of it is wide
    const double SeaWide = 30;       // metres from the shore that counts as wide (a river of 60 m is none)
    const int SeaAgree = 2;          // levels between the low and the middle contours round a sea
    const int FewContours = 20;      // contour cells met round a piece of sea that say too little of its level
    const double SeaInto = 150;      // metres the sea's level goes on up a canal or a river mouth
    static double[] LakeLevels(int[] label, List<Contour> contours, double[] level, int[] ids, int C, int R, double res, Func<int, bool> levelled)
    {
        if (label == null) return null;
        var result = new double[R * C];
        for (int i = 0; i < result.Length; i++) result[i] = double.NaN;
        int reach = (int)Math.Ceiling(25 / res);
        var queue = new List<int>();
        var dist = new Dictionary<int, int>();
        var met = new List<double>();
        int next = 0;
        var seas = new List<(List<int> cells, List<double> round, bool edgeOfMap)>();
        for (int start = 0; start < label.Length; start++)
        {
            if (label[start] != -1) continue;
            // The piece of water
            int id = ++next;
            queue.Clear();
            queue.Add(start);
            label[start] = id;
            for (int qi = 0; qi < queue.Count; qi++)
            {
                int c = queue[qi], x = c % C, y = c / C;
                if (x > 0 && label[c - 1] == -1) { label[c - 1] = id; queue.Add(c - 1); }
                if (x < C - 1 && label[c + 1] == -1) { label[c + 1] = id; queue.Add(c + 1); }
                if (y > 0 && label[c - C] == -1) { label[c - C] = id; queue.Add(c - C); }
                if (y < R - 1 && label[c + C] == -1) { label[c + C] = id; queue.Add(c + C); }
            }
            int size = queue.Count;
            if (size * res * res < 50) continue;   // a puddle
            // Out from it over land, up to the first contour each way
            dist.Clear();
            met.Clear();
            var front = new List<int>(queue);
            foreach (int c in front) dist[c] = 0;
            for (int qi = 0; qi < front.Count; qi++)
            {
                int c = front[qi], d = dist[c];
                int v = ids[c];
                // (a piece no slope ties to a neighbour has the level 0 of nothing, and one tied only to its like has none yet,
                // LooseGroups: a few such by the harbour of ML test held the whole sea at 56 m, and the town by it rose
                // steeply towards the water; 2026-12-29)
                if (v != 0 && levelled(v))
                {
                    if (contours[v - 1].orientation != 0) met.Add(Math.Round(level[v]));
                    continue;   // not beyond the first contour
                }
                if (d >= reach) continue;
                int x = c % C, y = c / C;
                void Go(int n) { if (!dist.ContainsKey(n) && label[n] != id) { dist[n] = d + 1; front.Add(n); } }
                if (x > 0) Go(c - 1);
                if (x < C - 1) Go(c + 1);
                if (y > 0) Go(c - C);
                if (y < R - 1) Go(c + C);
            }
            if (met.Count < 3) continue;
            met.Sort();
            // A few contours by an outlet, or one wrongly levelled, don't set the level of the whole lake
            double low = met[met.Count / 10], mid = met[met.Count / 2];
            if (mid - low > 1.01) { Sea(); continue; }
            // The shore all round at one level: else the contours round it don't agree, and the lake is left to them
            int atMid = 0;
            foreach (double v in met) if (v == mid) atMid++;
            if (atMid < 0.8 * met.Count) { Sea(); continue; }
            foreach (int c in queue) result[c] = Math.Min(low, mid) - 0.2;

            // The sea or a large lake is flat whatever the contours along its shore say (2027-01-02, Oslo: the contours by
            // the harbour are cut at every quay and house and did not agree, and the fjord ran up to 88 m at a headland):
            // where the water is wide, and from there on up its canals and river mouths for a bit, under the lowest of the
            // contours round that wide part
            void Sea()
            {
                if (size * res * res < SeaArea) return;
                var off = new Dictionary<int, int>();
                var edge = new List<int>();
                foreach (int c in queue)
                {
                    int x = c % C, y = c / C;
                    if (x > 0 && label[c - 1] != id || x < C - 1 && label[c + 1] != id || y > 0 && label[c - C] != id || y < R - 1 && label[c + C] != id) { off[c] = 1; edge.Add(c); }
                }
                void Out(List<int> line, Dictionary<int, int> seen, int far)
                {
                    for (int i = 0; i < line.Count; i++)
                    {
                        int c = line[i], d = seen[c], x = c % C, y = c / C;
                        if (d >= far) continue;
                        void To(int n) { if (label[n] == id && !seen.ContainsKey(n)) { seen[n] = d + 1; line.Add(n); } }
                        if (x > 0) To(c - 1);
                        if (x < C - 1) To(c + 1);
                        if (y > 0) To(c - C);
                        if (y < R - 1) To(c + C);
                    }
                }
                Out(edge, off, (int)Math.Ceiling(SeaWide / res));
                // (the cells the walk from the shore did not get to, and those it ended at, are the wide water)
                var wide = new List<int>();
                int rim = (int)Math.Ceiling(SeaWide / res);
                foreach (int c in queue) if (!off.TryGetValue(c, out int d) || d >= rim) wide.Add(c);
                // The wide parts with no more than a short strait between them are one sea; two lakes with a river between each their own
                if (wide.Count == 0) return;
                var grown = new List<int>(wide);
                var from = new Dictionary<int, int>();
                foreach (int c in wide) from[c] = 0;
                Out(grown, from, (int)Math.Ceiling(SeaInto / res));
                var left = new HashSet<int>(grown);
                foreach (int first in wide)
                {
                    if (!left.Remove(first)) continue;
                    var part = new List<int> { first };
                    int core = 0;
                    bool edgeOfMap = false;
                    for (int i = 0; i < part.Count; i++)
                    {
                        int c = part[i], x = c % C, y = c / C;
                        if (from[c] == 0) core++;
                        if (x == 0 || y == 0 || x == C - 1 || y == R - 1) edgeOfMap = true;
                        if (x > 0 && left.Remove(c - 1)) part.Add(c - 1);
                        if (x < C - 1 && left.Remove(c + 1)) part.Add(c + 1);
                        if (y > 0 && left.Remove(c - C)) part.Add(c - C);
                        if (y < R - 1 && left.Remove(c + C)) part.Add(c + C);
                    }
                    if (core * res * res < SeaCore) continue;
                    // The first contour each way from its wide parts
                    var gone = new Dictionary<int, int>();
                    var walk = new List<int>();
                    var round = new List<double>();
                    foreach (int c in part) if (from[c] == 0) { gone[c] = 0; walk.Add(c); }
                    for (int i = 0; i < walk.Count; i++)
                    {
                        int c = walk[i], d = gone[c], v = ids[c], x = c % C, y = c / C;
                        if (v != 0 && levelled(v)) { if (contours[v - 1].orientation != 0) round.Add(Math.Round(level[v])); continue; }
                        if (d >= rim + reach) continue;
                        void On(int n) { if (!gone.ContainsKey(n)) { gone[n] = d + 1; walk.Add(n); } }
                        if (x > 0) On(c - 1);
                        if (x < C - 1) On(c + 1);
                        if (y > 0) On(c - C);
                        if (y < R - 1) On(c + C);
                    }
                    round.Sort();
                    seas.Add((part, round, edgeOfMap));
                }
            }
        }
        // (a bay cut off from the rest of the sea by the map's edge, with hardly a contour by it, lies as high as the rest)
        List<double> most = null;
        foreach (var sea in seas) if (sea.edgeOfMap && sea.round.Count >= FewContours && (most == null || sea.round.Count > most.Count)) most = sea.round;
        foreach (var (cells, own, edgeOfMap) in seas)
        {
            List<double> round = edgeOfMap && own.Count < FewContours && most != null ? most : own;
            if (round.Count < 3) continue;
            // (contours round one sea that lie many levels apart say nothing of it: a low sea would leave the quays as cliffs)
            if (round[round.Count / 2] - round[round.Count / 10] > SeaAgree) continue;
            double at = round[round.Count / 10] - 0.2;
            foreach (int c in cells) result[c] = at;
        }
        return result;
    }

    // ---- Every fifth contour an index contour, all over the map ----
    // The pieces the slope was joined into above are tied to each other only by the pairs left out of them, so two
    // large pieces can end up one interval apart in the levels solved from all pairs: on Fossum the index contours of
    // the east half sat one interval above those of the west, and the seam between them a step or a ridge. Each piece
    // is moved the fewest whole intervals that bring its index contours to the level (mod 5) most index contours have,
    // and the levels solved again with every index contour held at its own index level.
    static void AlignIndex(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, double[] diff,
                           double[] baseWeight, double[] level, int[] pieceOf, int[] forced)
    {
        int Mod5(double v) => (((int)Math.Round(v)) % 5 + 5) % 5;
        // Index contour length at each level mod 5, for each piece and for the whole map
        var votes = new Dictionary<int, double[]>();
        var all = new double[5];
        double total = 0;
        foreach (Contour c in contours)
        {
            if (!c.line.index || c.orientation == 0) continue;
            double len = Length(c.p);
            int r = Mod5(level[c.id]);
            if (!votes.TryGetValue(pieceOf[c.id], out double[] v)) votes[pieceOf[c.id]] = v = new double[5];
            v[r] += len;
            all[r] += len;
            total += len;
        }
        if (total <= 0) return;
        int best = 0;
        for (int r = 1; r < 5; r++) if (all[r] > all[best]) best = r;
        // A map whose index contours don't keep to every fifth level (not index contours after all): left as it is
        if (all[best] < 0.4 * total) return;
        var shift = new Dictionary<int, int>();
        foreach (var kv in votes)
        {
            int top = 0;
            for (int r = 1; r < 5; r++) if (kv.Value[r] > kv.Value[top]) top = r;
            int d = ((best - top) % 5 + 5) % 5;
            shift[kv.Key] = d > 2 ? d - 5 : d;
        }
        // The anchors: an extra pair from the level 0 (index 0, no contour) to each index contour at its index level
        var ext = new List<(int a, int b, int sa, int sb, double w)>(edges);
        var extDiff = new List<double>(diff);
        var extW = new List<double>(baseWeight);
        foreach (Contour c in contours)
        {
            if (c.orientation == 0) continue;
            if (shift.TryGetValue(pieceOf[c.id], out int d)) level[c.id] += d;
            if (!c.line.index) continue;
            double at = level[c.id];
            double target = Math.Round((at - best) / 5) * 5 + best;
            ext.Add((0, c.id, 1, 1, 0));
            extDiff.Add(target);
            extW.Add(Math.Max(20, Length(c.p) / 10));
        }
        level[0] = 0;
        double[] dArr = extDiff.ToArray(), w = extW.ToArray(), w0 = (double[])w.Clone();
        for (int outer = 0; outer < 9; outer++)
        {
            ContourHeights.SolveLevels(level, ext, dArr, w);
            for (int e = 0; e < edges.Count; e++)
            {
                double r = level[ext[e].b] - level[ext[e].a] - dArr[e];
                w[e] = HoldAnswer(forced[e], level[ext[e].b] - level[ext[e].a], dArr[e], w0[e] / (1 + (r / 0.5) * (r / 0.5)));
            }
        }
        double zero = level[0];
        for (int i = 0; i < level.Length; i++) level[i] -= zero;
    }

    // ---- A hillside read the wrong way up ----
    // Two contours next to each other always lie as their sides say: one interval apart where the slope goes on from one
    // to the other, level where a ridge or a valley lies between. Orient joins the pairs one by one and only sees which
    // way they turn, not whether the levels come out the same whichever way one goes; one ridge read as a slope then
    // turned a whole hillside, and where it met the rest of the map the levels were 10 to 20 intervals apart
    // (2026-12-30: walls of 40 to 77 m on the mega map, 20 m on ML test). Here the map is cut at one pair after another
    // (the pairs that agree best hold it together in a tree), the part on one side turned upside down at the level that
    // fits best, and the turn that makes most pairs agree is kept, until none makes them agree better. Ticks, rings and
    // answers weigh against a turn, and so do index contours that would leave their levels.
    const double TurnGain = 8;       // so many pairs (rays 10 m apart) must come right for a turn
    static bool TurnHillsides(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, bool[] accepted, int[] forced, double[] strong,
                              double[] ev, bool useIndex, double[] level, Action<string> log)
    {
        int n = contours.Count + 1;
        var x = new int[n];
        var o = new int[n];
        for (int i = 1; i < n; i++) { x[i] = (int)Math.Round(level[i]); o[i] = contours[i - 1].orientation; }
        double Off(double t) => Math.Min(4, Math.Abs(t));
        double Weight(int e) => forced[e] != 0 ? 50 : edges[e].w;
        // The index contours' level (mod 5) on this map
        int Mod5(int v) => (v % 5 + 5) % 5;
        int home = -1;
        if (useIndex)
        {
            var all = new double[5];
            double total = 0;
            foreach (Contour c in contours) if (c.line.index && o[c.id] != 0) { double l = Length(c.p) / 10; all[Mod5(x[c.id])] += l; total += l; }
            for (int r = 0; r < 5; r++) if (home < 0 || all[r] > all[home]) home = r;
            if (total <= 0 || all[home] < 0.4 * total) home = -1;
        }
        double Said(int i) => Math.Max(-1, Math.Min(1, ev[i] / 4)) * 2 + strong[i] * 4;   // what the map says of a contour's side
        int turns = 0, turned = 0;
        double gained = 0;
        for (; turns < 60; turns++)
        {
            // The tree: the pairs that agree first, those facing each other longest before the others
            var order = new List<int>();
            var cost = new double[edges.Count];
            for (int e = 0; e < edges.Count; e++)
            {
                var ed = edges[e];
                if (o[ed.a] == 0 || o[ed.b] == 0) continue;
                cost[e] = Weight(e) * Off(x[ed.b] - x[ed.a] - (o[ed.a] * ed.sa - o[ed.b] * ed.sb) / 2.0);
                order.Add(e);
            }
            order.Sort((p, q) =>
            {
                int c = (cost[p] > 0).CompareTo(cost[q] > 0);
                if (c == 0) c = Weight(q).CompareTo(Weight(p));
                return c != 0 ? c : p.CompareTo(q);
            });
            var find = new int[n];
            for (int i = 0; i < n; i++) find[i] = i;
            int Root(int i) { while (find[i] != i) i = find[i] = find[find[i]]; return i; }
            var tree = new List<int>[n];
            for (int i = 0; i < n; i++) tree[i] = new List<int>();
            foreach (int e in order)
            {
                int ra = Root(edges[e].a), rb = Root(edges[e].b);
                if (ra == rb) continue;
                find[ra] = rb;
                tree[edges[e].a].Add(edges[e].b); tree[edges[e].b].Add(edges[e].a);
            }
            // From a root down: each contour's parent, depth, and the marks and index contours of all below it
            var parent = new int[n];
            var depth = new int[n];
            var down = new List<int>();
            var seen = new bool[n];
            var top = new int[n];
            for (int i = 1; i < n; i++)
            {
                if (seen[i] || o[i] == 0) continue;
                seen[i] = true; top[i] = i;
                int from = down.Count;
                down.Add(i);
                for (int k = from; k < down.Count; k++)
                    foreach (int j in tree[down[k]])
                        if (!seen[j]) { seen[j] = true; parent[j] = down[k]; depth[j] = depth[down[k]] + 1; top[j] = i; down.Add(j); }
            }
            var said = new double[n];
            var idx = new double[n * 5];
            foreach (int i in down)
            {
                said[i] = Said(i) * o[i];
                Contour c = contours[i - 1];
                if (home >= 0 && c.line.index) idx[i * 5 + Mod5(x[i])] = Length(c.p) / 10;
            }
            for (int k = down.Count - 1; k >= 0; k--)
            {
                int i = down[k], u = parent[i];
                if (u == 0) continue;
                said[u] += said[i];
                for (int r = 0; r < 5; r++) idx[u * 5 + r] += idx[i * 5 + r];
            }
            // Every pair crosses the cuts on the way between its two contours in the tree
            var crossing = new List<int>[n];
            foreach (int e in order)
            {
                int a = edges[e].a, b = edges[e].b;
                while (a != b)
                {
                    ref int lower = ref a;
                    if (depth[b] > depth[a]) lower = ref b;
                    (crossing[lower] ??= new List<int>()).Add(e);
                    lower = parent[lower];
                }
            }
            // Which contours lie below a cut: numbered in the order of a walk
            var enter = new int[n]; var leave = new int[n];
            {
                var kids = new List<int>[n];
                foreach (int i in down) if (parent[i] != 0) (kids[parent[i]] ??= new List<int>()).Add(i);
                int clock = 0;
                var stack = new Stack<(int i, int k)>();
                foreach (int i in down)
                {
                    if (parent[i] != 0) continue;
                    stack.Push((i, 0));
                    while (stack.Count > 0)
                    {
                        var (v, k) = stack.Pop();
                        if (k == 0) enter[v] = ++clock;
                        if (kids[v] != null && k < kids[v].Count) { stack.Push((v, k + 1)); stack.Push((kids[v][k], 0)); }
                        else leave[v] = clock;
                    }
                }
            }
            double best = TurnGain;
            int bestCut = 0, bestAt = 0;
            bool bestRest = false;
            var votes = new Dictionary<int, double>();
            foreach (int v in down)
            {
                if (crossing[v] == null) continue;
                double now = 0;
                foreach (int e in crossing[v]) now += cost[e];
                if (now < TurnGain) continue;
                votes.Clear();
                // Turned about the level at / 2 (x becomes at - x): each pair says where it would agree
                foreach (int e in crossing[v])
                {
                    var ed = edges[e];
                    int at = x[ed.a] + x[ed.b] + (o[ed.a] * ed.sa + o[ed.b] * ed.sb) / 2;
                    votes.TryGetValue(at, out double w);
                    votes[at] = w + Weight(e);
                }
                foreach (var kv in votes)
                {
                    int at = kv.Key;
                    if (kv.Value < 0.5 * now / 4) continue;
                    double then = 0;
                    foreach (int e in crossing[v])
                    {
                        var ed = edges[e];
                        int at0 = x[ed.a] + x[ed.b] + (o[ed.a] * ed.sa + o[ed.b] * ed.sb) / 2;
                        then += Weight(e) * Off(at - at0);
                        if (then > now) break;
                    }
                    if (now - then <= best) continue;
                    // What the marks and the index contours of the turned part say: turned below the cut, or all the rest
                    for (int rest = 0; rest < 2; rest++)
                    {
                        int root = top[v];
                        double marks = rest == 0 ? said[v] : said[root] - said[v], index = 0;
                        if (home >= 0)
                            for (int r = 0; r < 5; r++)
                            {
                                double l = rest == 0 ? idx[v * 5 + r] : idx[root * 5 + r] - idx[v * 5 + r];
                                index += l * ((Mod5(at - r) == home ? 0 : 1) - (r == home ? 0 : 1));
                            }
                        double gain = now - then - 2 * marks - index;
                        if (gain > best) { best = gain; bestCut = v; bestAt = at; bestRest = rest == 1; }
                    }
                }
            }
            if (bestCut == 0) break;
            foreach (int i in down)
            {
                bool below = enter[i] >= enter[bestCut] && enter[i] <= leave[bestCut];
                if (top[i] != top[bestCut] || below == bestRest) continue;
                x[i] = bestAt - x[i];
                o[i] = -o[i];
                turned++;
            }
            gained += best;
        }
        if (turns == 0) return false;
        for (int i = 1; i < n; i++) contours[i - 1].orientation = o[i];
        // Which pairs now agree hold the levels; the others only lightly
        for (int e = 0; e < edges.Count; e++)
        {
            var ed = edges[e];
            if (o[ed.a] == 0 || o[ed.b] == 0) continue;
            accepted[e] = Math.Abs(x[ed.b] - x[ed.a] - (o[ed.a] * ed.sa - o[ed.b] * ed.sb) / 2.0) < 0.5;
        }
        foreach (Contour c in contours) if (c.line.closed && c.orientation != 0) c.line.hollow = (MapGeometry.SignedArea(c.p) > 0) != (c.orientation > 0);
        log?.Invoke($"hillsides turned: {turns}, {turned} contours, {gained:F0} pairs came right");
        return true;
    }

    // ---- Never more than one interval between two contours next to each other ----
    // Where the map's marks can't all be right (a hillside read the wrong way up, contours cut at a tunnel or a wall),
    // the levels solved above left the whole error in one place: a wall of 40 to 80 m on the mega map and 20 m on ML
    // test between two contours side by side, where the map shows nothing at all (2026-12-30). Anders' rule (2026-12-08):
    // "man kan ju bara ha en 5 meter ekvidistans jämfört med den närmaste höjdkurvan". So the levels are moved, whole
    // intervals at a time, to where the pairs break least: a pair two intervals apart costs a little more
    // than one whose slope goes another way than the marks said, and each interval beyond that StepCost times more. The error then ends up as
    // some flat or gently turned slopes where few contours face each other. Where nothing is more than one interval
    // off, nothing is moved. (Costs that only bend upwards, so moving the best group of contours one step up or down
    // (a minimum cut) until no group is better ends at the least cost there is.)
    const double StepCost = 4;
    const double ReverseCost = 2;    // besides its steps off: a pair whose slope goes the other way than its marks say
    static void HoldSteps(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, double[] diff, double[] weight, int[] forced,
                          double[] strong, bool[] known, double[] level, Action<string> log)
    {
        int n = contours.Count + 1;
        var x = new int[n];
        for (int i = 1; i < n; i++) if (known[i]) x[i] = (int)Math.Round(level[i]);
        var use = new List<int>();
        int off = 0;
        for (int e = 0; e < edges.Count; e++)
        {
            if (weight[e] <= 0 || !known[edges[e].a] || !known[edges[e].b]) continue;
            use.Add(e);
            if (forced[e] == 0 && Math.Abs(x[edges[e].b] - x[edges[e].a]) > 1) off++;
        }
        if (off == 0) return;
        long Cost(int e, int d)
        {
            var ed = edges[e];
            double c;
            // An answered pair: the way the player said, however far (at a cliff more than one interval)
            if (forced[e] == 1) c = 20 * weight[e] * Math.Max(0, 1 - d * Math.Sign(diff[e]));
            else if (forced[e] == 2) c = 20 * weight[e] * Math.Abs(d);
            else
            {
                double sure = Math.Max(Math.Abs(strong[ed.a]), Math.Abs(strong[ed.b])) >= 3 ? 3 : 1;   // a tick or a ring says so
                c = sure * ed.w * Math.Abs(d - diff[e]) + ed.w * (Math.Max(0, Math.Abs(d) - 1) + StepCost * Math.Max(0, Math.Abs(d) - 2));
                // A slope turned the other way makes a ditch or a ridge all along the two contours, where the map has
                // none: far worse to see and to run than a flat bit or a steeper one (2027-01-01, Anders on Delsjön at
                // 6238,8572 and 6315,7699: a 2 km long ditch along one contour, 5 m below the one under it)
                if (diff[e] != 0 && d * Math.Sign(diff[e]) < 0) c += ReverseCost * sure * ed.w;
            }
            return (long)Math.Round(c * 1000);
        }
        int moves = 0;
        var cut = new MinCut(n + 1);
        for (; moves < 400; moves++)
        {
            long bestGain = 0;
            bool[] bestSet = null;
            int bestWay = 0;
            for (int way = 1; way >= -1; way -= 2)
            {
                cut.Clear();
                foreach (int e in use)
                {
                    int a = edges[e].a, b = edges[e].b, d = x[b] - x[a];
                    long stay = Cost(e, d), onlyB = Cost(e, d + way), onlyA = Cost(e, d - way);
                    cut.Own(a, onlyA - stay);
                    cut.Own(b, stay - onlyA);
                    cut.Pair(b, a, onlyB + onlyA - 2 * stay);
                }
                long gain = cut.Solve(out bool[] set);
                if (gain > bestGain) { bestGain = gain; bestSet = set; bestWay = way; }
            }
            if (bestSet == null) break;
            for (int i = 1; i < n; i++) if (bestSet[i]) x[i] += bestWay;
        }
        int left = 0, moved = 0;
        foreach (int e in use) if (forced[e] == 0 && Math.Abs(x[edges[e].b] - x[edges[e].a]) > 1) left++;
        for (int i = 1; i < n; i++)
            if (known[i] && x[i] != (int)Math.Round(level[i])) { level[i] = x[i]; moved++; }
        int turned = 0;
        double turnedLength = 0;
        foreach (int e in use)
            if (forced[e] == 0 && diff[e] != 0 && (x[edges[e].b] - x[edges[e].a]) * Math.Sign(diff[e]) < 0) { turned++; turnedLength += edges[e].w; }
        log?.Invoke($"steps: {off} pairs more than one interval apart, now {left}; {moved} contours moved in {moves} moves; " +
                    $"{turned} pairs turned the other way ({turnedLength * 10:F0} m of rays)");
    }

    // The group of nodes that gains most by being chosen: Own is what choosing a node costs, Pair what choosing a but
    // not b costs besides (never negative). Dinic's maximum flow
    class MinCut
    {
        readonly int nodes, s, t;
        readonly long[] own;
        readonly List<int> to = new List<int>();
        readonly List<long> cap = new List<long>();
        readonly List<int>[] at;
        readonly int[] depth, next;
        public MinCut(int count)
        {
            s = count; t = count + 1; nodes = count + 2;
            own = new long[count];
            at = new List<int>[nodes];
            for (int i = 0; i < nodes; i++) at[i] = new List<int>();
            depth = new int[nodes]; next = new int[nodes];
        }
        public void Clear()
        {
            Array.Clear(own, 0, own.Length);
            to.Clear(); cap.Clear();
            foreach (var l in at) l.Clear();
        }
        void Arc(int a, int b, long c)
        {
            at[a].Add(to.Count); to.Add(b); cap.Add(c);
            at[b].Add(to.Count); to.Add(a); cap.Add(0);
        }
        public void Own(int i, long cost) => own[i] += cost;
        public void Pair(int a, int b, long cost) { if (cost > 0) Arc(a, b, cost); }
        // The gain of the best group (0: none), the smallest such group
        public long Solve(out bool[] chosen)
        {
            long all = 0, flow = 0;
            for (int i = 0; i < own.Length; i++)
            {
                if (own[i] < 0) { Arc(s, i, -own[i]); all -= own[i]; }
                else if (own[i] > 0) Arc(i, t, own[i]);
            }
            var queue = new Queue<int>();
            var path = new List<int>();
            while (true)
            {
                for (int i = 0; i < nodes; i++) { depth[i] = -1; next[i] = 0; }
                depth[s] = 0;
                queue.Clear(); queue.Enqueue(s);
                while (queue.Count > 0)
                {
                    int v = queue.Dequeue();
                    foreach (int k in at[v])
                        if (cap[k] > 0 && depth[to[k]] < 0) { depth[to[k]] = depth[v] + 1; queue.Enqueue(to[k]); }
                }
                if (depth[t] < 0) break;
                // One way after another through the layers (a stack, not recursion: the ways can be thousands long)
                path.Clear();
                int at0 = s;
                while (true)
                {
                    if (at0 == t)
                    {
                        long most = long.MaxValue;
                        foreach (int k in path) most = Math.Min(most, cap[k]);
                        flow += most;
                        int back = path.Count;
                        for (int i = path.Count - 1; i >= 0; i--)
                        {
                            cap[path[i]] -= most; cap[path[i] ^ 1] += most;
                            if (cap[path[i]] == 0) back = i;
                        }
                        at0 = to[path[back] ^ 1];
                        path.RemoveRange(back, path.Count - back);
                        continue;
                    }
                    bool on = false;
                    for (; next[at0] < at[at0].Count; next[at0]++)
                    {
                        int k = at[at0][next[at0]];
                        if (cap[k] <= 0 || depth[to[k]] != depth[at0] + 1) continue;
                        path.Add(k); at0 = to[k]; on = true;
                        break;
                    }
                    if (on) continue;
                    if (path.Count == 0) break;
                    int last = path[path.Count - 1];
                    path.RemoveAt(path.Count - 1);
                    at0 = to[last ^ 1];
                    next[at0]++;
                }
            }
            chosen = new bool[own.Length];
            for (int i = 0; i < own.Length; i++) chosen[i] = depth[i] >= 0;
            return all - flow;
        }
    }

    static double Length(double[] p)
    {
        double len = 0;
        for (int i = 0; i + 3 < p.Length; i += 2) len += MapGeometry.Dist(p[i], p[i + 1], p[i + 2], p[i + 3]);
        return len;
    }

    // ---- Which way is up, for the whole map at once (2026-11-27, Anders: "höjdkurvorna ska vara 100 %") ----
    // Two contours next to each other (no contour between) are either one interval apart, the slope going on from one
    // to the other, or at the same level with a ridge or a valley between them. Which of the two, and so which way the
    // slope goes, is settled for pairs of contours in the order of how much of them face each other, joining them into
    // pieces of the map whose ups and downs are known relative to each other; each piece then turns the way the map's
    // own marks in it say (ticks, knoll rings, water). Before, every contour without a mark took its slope from its
    // neighbours one by one, so a single ridge or valley read as a slope turned a whole hillside upside down (Nya
    // Slogebo: the slope from the marsh up to the hill went down). A pair is not joined, or joined the other way (a
    // ridge or valley), when that would
    //   - break the index contours: every fifth contour is an index contour, so two index contours next to each other
    //     are always at the same level, an index contour and a plain one never are, and all the index contours of a
    //     piece lie at the same level (mod 5). Plain contours may lie at an index level (2026-11-27, Bondberget: some
    //     mappers draw index contours only here and there; counting those broke the right answer at control 4),
    //   - turn the slope round a loop of pairs the other way than the pairs already joined, or
    //   - turn ticks or knoll rings in one piece against those in the other.
    // The slope ticks counted here are only real ones (RealTicks). Sets every contour's orientation (1: the left side is
    // up, -1: the right, 0: nothing says); returns which pairs were joined as they were seen.
    // forced: pairs the player answered in Edit map (1: one interval apart, 2: the same level); they come first and
    // nothing above keeps them apart.
    static bool[] Orient(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, int[] forced, double[] ev, double[] strong,
                         bool useIndex, out int dropped, out int[] pieceOf)
    {
        int n = contours.Count + 1;
        // Union-find: a contour's orientation is p times its root's, its level its root's plus q times the root's orientation
        var parent = new int[n];
        var p = new int[n];
        var q = new int[n];
        var sumEv = new double[n];
        var sumStrong = new double[n];
        // For each root: how many of the piece's index contours would lie off an index level, for each of the root's
        // level (mod 5) and orientation: [r * 2 + (o > 0 ? 0 : 1)]
        var broken = new int[n][];
        for (int i = 0; i < n; i++) { parent[i] = i; p[i] = 1; }
        foreach (Contour c in contours)
        {
            sumEv[c.id] = ev[c.id];
            sumStrong[c.id] = strong[c.id];
            var b = new int[10];
            for (int r = 0; r < 5; r++) b[r * 2] = b[r * 2 + 1] = c.line.index && r != 0 ? 1 : 0;
            broken[c.id] = b;
        }
        var path = new List<int>();
        int Find(int x, out int px, out int qx)
        {
            path.Clear();
            int root = x;
            while (parent[root] != root) { path.Add(root); root = parent[root]; }
            for (int i = path.Count - 1; i >= 0; i--)
            {
                int v = path[i], u = parent[v];
                if (u == root) continue;
                q[v] = q[u] + q[v] * p[u];
                p[v] *= p[u];
                parent[v] = root;
            }
            px = x == root ? 1 : p[x];
            qx = x == root ? 0 : q[x];
            return root;
        }
        int Min(int[] b) { int m = int.MaxValue; foreach (int v in b) m = Math.Min(m, v); return m; }

        var order = new int[edges.Count];
        for (int e = 0; e < order.Length; e++) order[e] = e;
        Array.Sort(order, (x, y) => { int c = edges[y].w.CompareTo(edges[x].w); return c != 0 ? c : x.CompareTo(y); });
        var accepted = new bool[edges.Count];
        var merged = new int[10];
        dropped = 0;
        pieceOf = new int[n];
        foreach (int e in order)
        {
            var (a, b, sa, sb, _) = edges[e];
            bool ia = contours[a - 1].line.index, ib = contours[b - 1].line.index;
            int ra = Find(a, out int pa, out int qa), rb = Find(b, out int pb, out int qb);
            bool done = false;
            for (int pass = 0; pass < 2 && !done; pass++)
            {
                // The slope going on from one to the other first, then a ridge or valley between them
                bool slope = pass == 0;
                int f = forced[e];
                if (f == 1 && !slope || f == 2 && slope) continue;
                if (f == 0 && useIndex && slope && ia && ib) continue;          // two index contours next to each other: same level
                if (f == 0 && useIndex && !slope && ia != ib) continue;          // an index contour and a plain one: never the same level
                int k = slope ? -sa * sb : sa * sb;                    // o_b = k o_a
                int d = slope ? sa : 0;                                // L_b = L_a + d o_a
                if (ra == rb)
                {
                    // Already joined: the slope must go the same way. The levels round a loop of pairs may not add up
                    // where contours crowd together at a cliff (one ray skips a contour); the levels are solved below
                    // with every pair, so a loop that doesn't add up only weighs less there
                    if (pb == k * pa) done = true;
                    continue;
                }
                int P = pb * k * pa, Q = qa + d * pa - qb * P;          // rb's orientation and level from ra's
                // Marks in the two pieces that would turn against each other
                double sA = sumStrong[ra], sB = P * sumStrong[rb];
                if (f == 0 && Math.Abs(sA) >= 5 && Math.Abs(sB) >= 5 && Math.Sign(sA) != Math.Sign(sB)) continue;
                if (useIndex)
                {
                    int[] A = broken[ra], B = broken[rb];
                    for (int r = 0; r < 5; r++)
                        for (int oi = 0; oi < 2; oi++)
                        {
                            int o = oi == 0 ? 1 : -1, rr = ((r + Q * o) % 5 + 5) % 5, oo = P * o;
                            merged[r * 2 + oi] = A[r * 2 + oi] + B[rr * 2 + (oo > 0 ? 0 : 1)];
                        }
                    if (f == 0 && Min(merged) > Min(A) + Min(B)) continue;
                    Array.Copy(merged, A, 10);
                }
                parent[rb] = ra;
                p[rb] = P;
                q[rb] = Q;
                sumEv[ra] += P * sumEv[rb];
                sumStrong[ra] += P * sumStrong[rb];
                done = true;
            }
            accepted[e] = done;
            if (!done) dropped++;
        }
        foreach (Contour c in contours)
        {
            int r = Find(c.id, out int pc, out _);
            pieceOf[c.id] = r;
            c.orientation = sumEv[r] > 0 ? pc : sumEv[r] < 0 ? -pc : 0;
        }
        return accepted;
    }

    // ---- A bridge lies over the ground at both its sides (2026-12-12) ----
    // Anders on ML test 3377,1832: the way under the bridge was too low to run through at one side. Nothing on the map said
    // which way the square east of the bridge sloped, it was guessed up, and lay 16 m over the street on the bridge. The
    // triangles along a bridge's edges do say it: the way goes under, so the street on it is higher than the ground just
    // outside either edge. Where the levels come out the other way by more than two intervals, the piece of the map
    // that slopes wrong is found (the fewest and weakest pairs of contours cut loose round it) and turned.

    // What a bridge sees: the first contour along the street each way, and the first one out from each of its edges
    class Crossing
    {
        public double x, y;
        public (int id, int side, double far)[] street = new (int, int, double)[2], ground = new (int, int, double)[2];
    }

    static List<Crossing> FindCrossings(List<double[]> tags, List<Contour> contours, int[] ids, double ox, double oy, double res, int C, int R)
    {
        (int, int, double) Ray(double x, double y, double dx, double dy, double far)
        {
            for (double t = 2; t < far; t += res / 2)
            {
                int cx = (int)Math.Floor((x + dx * t - ox) / res), cy = (int)Math.Floor((y + dy * t - oy) / res);
                if (cx < 0 || cy < 0 || cx >= C || cy >= R) break;
                int v = ids[cy * C + cx];
                if (v != 0) return (v, ContourHeights.SideOf(contours[v - 1].p, (x + dx * (t - res) - ox) / res, (y + dy * (t - res) - oy) / res), t);
            }
            return (0, 0, 0);
        }
        var found = new List<Crossing>();
        for (int i = 0; i < tags.Count; i++)
            for (int j = i + 1; j < tags.Count; j++)
            {
                double[] a = tags[i], b = tags[j];
                double ax = a[a.Length - 2] - a[0], ay = a[a.Length - 1] - a[1], bx = b[b.Length - 2] - b[0], by = b[b.Length - 1] - b[1];
                double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
                if (la < 2 || lb < 2) continue;
                ax /= la; ay /= la; bx /= lb; by /= lb;
                if (Math.Abs(ax * bx + ay * by) < 0.85) continue;
                double amx = (a[0] + a[a.Length - 2]) / 2, amy = (a[1] + a[a.Length - 1]) / 2, bmx = (b[0] + b[b.Length - 2]) / 2, bmy = (b[1] + b[b.Length - 1]) / 2;
                double d = MapGeometry.Dist(amx, amy, bmx, bmy);
                if (d < 3 || d > 45) continue;
                double ux = (bmx - amx) / d, uy = (bmy - amy) / d, mx = (amx + bmx) / 2, my = (amy + bmy) / 2;
                if (Math.Abs(ux * ax + uy * ay) > 0.4) continue;
                var c = new Crossing { x = mx, y = my };
                c.street[0] = Ray(mx, my, ax, ay, 150); c.street[1] = Ray(mx, my, -ax, -ay, 150);
                c.ground[0] = Ray(amx, amy, -ux, -uy, 100); c.ground[1] = Ray(bmx, bmy, ux, uy, 100);
                if (c.street[0].id != 0 || c.street[1].id != 0) found.Add(c);
            }
        return found;
    }

    static void TurnUnderBridges(List<Contour> contours, List<(int a, int b, int sa, int sb, double w)> edges, bool[] accepted, int[] forced, double[] strong,
                                 List<Crossing> crossings, double ox, double oy, Action<string> log)
    {
        if (crossings.Count == 0) return;
        int n = contours.Count + 1;
        var adj = new List<int>[n];
        for (int i = 0; i < n; i++) adj[i] = new List<int>();
        for (int e = 0; e < edges.Count; e++) { adj[edges[e].a].Add(e); adj[edges[e].b].Add(e); }
        int O(int id) => contours[id - 1].orientation;
        int Other(int e, int x) => edges[e].a == x ? edges[e].b : edges[e].a;
        // The slope goes on from one to the other, as they now lie
        bool Good(int e) => O(edges[e].a) != 0 && O(edges[e].b) == -edges[e].sa * edges[e].sb * O(edges[e].a);
        double[] Levels()
        {
            var diff = new double[edges.Count];
            var weight = new double[edges.Count];
            for (int e = 0; e < edges.Count; e++)
            {
                int oa = O(edges[e].a), ob = O(edges[e].b);
                if (oa == 0 || ob == 0) continue;
                diff[e] = (oa * edges[e].sa - ob * edges[e].sb) / 2.0;
                weight[e] = edges[e].w * (accepted[e] || Good(e) ? 1 : 0.25);
            }
            var level = new double[n];
            var whole = (double[])weight.Clone();
            for (int outer = 0; outer < 3; outer++)
            {
                ContourHeights.SolveLevels(level, edges, diff, weight);
                for (int e = 0; e < edges.Count; e++)
                {
                    double r = level[edges[e].b] - level[edges[e].a] - diff[e];
                    weight[e] = whole[e] / (1 + (r / 0.5) * (r / 0.5));
                }
            }
            return level;
        }
        // How many intervals the ground at side g lies over where it can be (a storey under the street)
        double Over(Crossing c, int g, double[] level)
        {
            double At((int id, int side, double far) h) => level[h.id] + 0.5 * h.side * O(h.id);
            if (c.ground[g].id == 0 || O(c.ground[g].id) == 0) return 0;
            double sum = 0, w = 0;
            foreach (var h in c.street) if (h.id != 0 && O(h.id) != 0) { sum += At(h) / h.far; w += 1 / h.far; }
            return w == 0 ? 0 : Math.Max(0, At(c.ground[g]) + 1 - sum / w);
        }
        double Sum(double[] level)
        {
            double s = 0;
            foreach (Crossing c in crossings) for (int g = 0; g < 2; g++) { double o = Over(c, g, level); if (o > TurnFrom) s += Math.Min(o, 12); }
            return s;
        }
        double[] now = Levels();
        double total = Sum(now);
        var tried = new HashSet<(int, int)>();
        for (int turn = 0; turn < 40; turn++)
        {
            // The worst one not tried yet
            Crossing worst = null; int side = 0; double most = TurnFrom;
            for (int i = 0; i < crossings.Count; i++)
                for (int g = 0; g < 2; g++)
                    if (!tried.Contains((i, g)) && Over(crossings[i], g, now) > most) { most = Over(crossings[i], g, now); worst = crossings[i]; side = g; }
            if (worst == null) break;
            tried.Add((crossings.IndexOf(worst), side));
            // The chain of contours from the ground at that side to the street's, each slope going on into the next
            int start = worst.ground[side].id;
            List<int> chain = null;
            foreach (var h in worst.street)
            {
                if (h.id == 0 || h.id == start) continue;
                List<int> p = Chain(start, h.id);
                if (p != null && (chain == null || p.Count < chain.Count)) chain = p;
            }
            if (chain == null) continue;
            // A piece of the map holding more and more of that chain, turned: the one that puts the bridges right at the
            // least cost
            HashSet<int> best = null; double bestGain = 0, bestCost = 0, bestSum = 0; double[] bestLevel = null;
            var keep = new HashSet<int>();
            foreach (int id in chain)
            {
                keep.Add(id);
                HashSet<int> piece = Loosest(keep, worst);
                if (piece == null) continue;
                double cost = 0, marks = 0;
                foreach (int x in piece)
                {
                    marks += O(x) * strong[x];
                    foreach (int e in adj[x]) if (!piece.Contains(Other(e, x))) cost += (Good(e) ? 1 : -1) * edges[e].w;
                }
                if (marks > 0 || cost > TurnCost) continue;
                foreach (int x in piece) contours[x - 1].orientation = -O(x);
                double[] lv = Levels();
                double s = Sum(lv), gain = total - s - Math.Max(0, cost) * 0.1;
                foreach (int x in piece) contours[x - 1].orientation = -O(x);
                if (gain > bestGain + 0.5) { bestGain = gain; best = piece; bestCost = cost; bestSum = s; bestLevel = lv; }
            }
            if (best == null || bestGain < 2) continue;
            foreach (int x in best) contours[x - 1].orientation = -O(x);
            for (int e = 0; e < edges.Count; e++)
                if (best.Contains(edges[e].a) != best.Contains(edges[e].b)) accepted[e] = Good(e) || forced[e] != 0;
            log?.Invoke($"the ground by the bridge at {worst.x:F0},{worst.y:F0} lay over its street: {best.Count} contours turned (cost {bestCost:F1}, {total:F1} to {bestSum:F1} intervals over)");
            now = bestLevel; total = bestSum;
            tried.Clear();
        }

        List<int> Chain(int from, int to)
        {
            var via = new Dictionary<int, int> { [from] = 0 };
            var q = new Queue<int>();
            q.Enqueue(from);
            while (q.Count > 0)
            {
                int x = q.Dequeue();
                if (x == to) break;
                foreach (int e in adj[x])
                {
                    int y = Other(e, x);
                    if (!Good(e) || via.ContainsKey(y)) continue;
                    via[y] = x;
                    q.Enqueue(y);
                }
            }
            if (!via.ContainsKey(to)) return null;
            var p = new List<int>();
            for (int x = to; x != 0; x = via[x]) p.Add(x);
            p.Reverse();
            return p;
        }

        // The piece of the map round these contours that hangs loosest from the rest (a least cut; the rest: what lies
        // more than TurnReach off, and the contours whose slope the map's ticks show as they lie)
        HashSet<int> Loosest(HashSet<int> from, Crossing at)
        {
            bool Rest(int id)
            {
                double[] p = contours[id - 1].line.xy;
                int m = p.Length / 4 * 2;
                return !from.Contains(id) && (O(id) * strong[id] > 1 || MapGeometry.Dist(p[m], p[m + 1], at.x, at.y) > TurnReach);
            }
            var flow = new Dictionary<int, double>();    // along an edge from a to b
            double all = 0;
            while (true)
            {
                var via = new Dictionary<int, int>();
                var q = new Queue<int>();
                foreach (int x in from) { via[x] = -1; q.Enqueue(x); }
                int end = 0;
                while (q.Count > 0 && end == 0)
                {
                    int x = q.Dequeue();
                    foreach (int e in adj[x])
                    {
                        int y = Other(e, x);
                        if (!Good(e) || via.ContainsKey(y)) continue;
                        flow.TryGetValue(e, out double f);
                        if ((edges[e].a == x ? edges[e].w - f : edges[e].w + f) <= 1e-6) continue;
                        via[y] = e;
                        if (Rest(y)) { end = y; break; }
                        q.Enqueue(y);
                    }
                }
                if (end == 0) return new HashSet<int>(via.Keys);
                double push = double.MaxValue;
                for (int y = end; via[y] >= 0; y = Other(via[y], y))
                {
                    int e = via[y];
                    flow.TryGetValue(e, out double f);
                    push = Math.Min(push, edges[e].b == y ? edges[e].w - f : edges[e].w + f);
                }
                for (int y = end; via[y] >= 0; y = Other(via[y], y))
                {
                    int e = via[y];
                    flow.TryGetValue(e, out double f);
                    flow[e] = f + (edges[e].b == y ? push : -push);
                }
                all += push;
                if (all > TurnCost * 3) return null;
            }
        }
    }
    const double TurnFrom = 2;       // intervals the ground must lie over its place under a bridge before anything is turned
    const double TurnCost = 25;      // the most pairs of contours (rays between them) that may be cut loose for it
    const double TurnReach = 800;    // metres

    // A closed contour straight inside another, with no other contour between them, is one interval above it when
    // both are hill rings (below when both are hollows), and at the same level when one is a hill and the other a
    // hollow (a hollow on a hilltop). That is certain from the map alone, so it is put above what the solver found
    // from its rays, which could put a small top ring below the ring round it and dig a hole in the top
    // (2026-11-22, Anders: wanted the heights 100% right). Rings the rays never reached get their level this way too.
    static int NestLevels(List<Contour> contours, double[] level, bool[] known, out bool[] certain, out bool[] hasInside, out int[] ringOf)
    {
        ringOf = new int[contours.Count + 1];      // the ring round each contour that is sure to be one interval from it
        certain = new bool[contours.Count + 1];
        hasInside = new bool[contours.Count + 1];
        var rings = new List<(Contour c, double area, double minX, double minY, double maxX, double maxY)>();
        foreach (Contour c in contours)
        {
            if (!c.line.closed) continue;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i + 1 < c.p.Length; i += 2)
            {
                minX = Math.Min(minX, c.p[i]); maxX = Math.Max(maxX, c.p[i]);
                minY = Math.Min(minY, c.p[i + 1]); maxY = Math.Max(maxY, c.p[i + 1]);
            }
            rings.Add((c, Math.Abs(MapGeometry.SignedArea(c.p)), minX, minY, maxX, maxY));
        }
        // The smallest ring round each contour (round its first and middle points)
        var parent = new int[contours.Count + 1];
        foreach (Contour c in contours)
        {
            int n = c.p.Length / 2;
            double x0 = c.p[0], y0 = c.p[1], x1 = c.p[(n / 2) * 2], y1 = c.p[(n / 2) * 2 + 1];
            double ownArea = c.line.closed ? Math.Abs(MapGeometry.SignedArea(c.p)) : 0;
            double best = double.MaxValue;
            foreach (var r in rings)
            {
                if (r.c == c || r.area <= ownArea || r.area >= best) continue;
                if (x0 < r.minX || x0 > r.maxX || y0 < r.minY || y0 > r.maxY || x1 < r.minX || x1 > r.maxX || y1 < r.minY || y1 > r.maxY) continue;
                if (!Inside(r.c.p, x0, y0) || !Inside(r.c.p, x1, y1)) continue;
                best = r.area;
                parent[c.id] = r.c.id;
            }
        }
        // A ring with an open contour (a contour cut by a cliff or the map's edge) inside it: what lies between is not known
        var mixed = new bool[contours.Count + 1];
        foreach (Contour c in contours)
        {
            if (parent[c.id] == 0) continue;
            hasInside[parent[c.id]] = true;
            if (!c.line.closed) mixed[parent[c.id]] = true;
        }
        for (int i = 1; i < level.Length; i++) if (known[i]) level[i] = Math.Round(level[i]);
        rings.Sort((a, b) => b.area.CompareTo(a.area));
        int set = 0;
        foreach (var r in rings)
        {
            int pid = parent[r.c.id];
            if (pid == 0 || !known[pid] || mixed[pid]) continue;
            bool outerHollow = contours[pid - 1].line.hollow, hollow = r.c.line.hollow;
            double want = level[pid] + (outerHollow == hollow ? (hollow ? -1 : 1) : 0);
            certain[r.c.id] = true;
            ringOf[r.c.id] = pid;
            if (known[r.c.id] && level[r.c.id] == want) continue;
            level[r.c.id] = want;
            known[r.c.id] = true;
            set++;
        }
        return set;
    }

    // A tick by a closed contour's line: any point of the contour symbols counts
    static bool TickOn(double[] r, List<double[]> allTicks)
    {
        foreach (double[] t in allTicks) if (NearLine(r, t[0], t[1], 3)) return true;
        return false;
    }

    // Nothing inside a closed contour says that it could be a hollow: no real slope tick of a contour, no lake, and less
    // water than WetShare of the contour's own length (a stream along a valley floor, a marsh: Kjesberget 5333,7165 is a
    // real basin without ticks; a few metres of ditch or a small marsh lie on hills too)
    static bool NothingLow(double[] r, List<double[]> ticks, List<double[]> water, Func<double, double, bool> lakeAt, out double lakeShare)
    {
        lakeShare = 0;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (int i = 0; i + 1 < r.Length; i += 2)
        {
            minX = Math.Min(minX, r[i]); maxX = Math.Max(maxX, r[i]);
            minY = Math.Min(minY, r[i + 1]); maxY = Math.Max(maxY, r[i + 1]);
        }
        bool In(double x, double y) => x > minX && x < maxX && y > minY && y < maxY && Inside(r, x, y);
        if (lakeAt != null)
        {
            int lake = 0, all = 0;
            for (int i = 0; i < 24; i++)
                for (int j = 0; j < 24; j++)
                {
                    double x = minX + (maxX - minX) * (i + 0.5) / 24, y = minY + (maxY - minY) * (j + 0.5) / 24;
                    if (!In(x, y)) continue;
                    all++;
                    if (lakeAt(x, y)) lake++;
                }
            lakeShare = all > 0 ? (double)lake / all : 0;
            if (lake > 0) return false;
        }
        foreach (double[] t in ticks)
            if ((t.Length < 3 || t[2] <= 0) && In(t[0], t[1])) return false;
        if (water != null)
        {
            double wet = 0, most = WetShare * Length(r);
            foreach (double[] w in water)
            {
                if (w.Length == 2) { if (In(w[0], w[1])) wet += 5; }
                else
                    for (int i = 0; i + 3 < w.Length; i += 2)
                        if (In((w[i] + w[i + 2]) / 2, (w[i + 1] + w[i + 3]) / 2)) wet += MapGeometry.Dist(w[i], w[i + 1], w[i + 2], w[i + 3]);
                if (wet > most) return false;
            }
        }
        return true;
    }

    // How much higher the 10 m heights are inside a ring than on it; large: 25 m across or more
    static double RiseInside(TvHeights grid, double[] xy, out bool large)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, on = 0;
        int n = 0;
        for (int i = 0; i + 1 < xy.Length; i += 2)
        {
            minX = Math.Min(minX, xy[i]); maxX = Math.Max(maxX, xy[i]);
            minY = Math.Min(minY, xy[i + 1]); maxY = Math.Max(maxY, xy[i + 1]);
            on += grid.At(xy[i], xy[i + 1]); n++;
        }
        large = maxX - minX >= 25 && maxY - minY >= 25;
        if (n == 0) return 0;
        on /= n;
        double step = Math.Max(0.5, Math.Min(maxX - minX, maxY - minY) / 10), inside = 0;
        int m = 0;
        for (double y = minY + step * 0.5; y < maxY; y += step)
            for (double x = minX + step * 0.5; x < maxX; x += step)
                if (Inside(xy, x, y)) { inside += grid.At(x, y); m++; }
        return m == 0 ? 0 : inside / m - on;
    }

    class Ring
    {
        public Line line;
        public double area, minX, minY, maxX, maxY;
        public Ring(Line l)
        {
            line = l;
            area = Math.Abs(MapGeometry.SignedArea(l.xy));
            minX = minY = double.MaxValue; maxX = maxY = double.MinValue;
            for (int i = 0; i + 1 < l.xy.Length; i += 2)
            {
                minX = Math.Min(minX, l.xy[i]); maxX = Math.Max(maxX, l.xy[i]);
                minY = Math.Min(minY, l.xy[i + 1]); maxY = Math.Max(maxY, l.xy[i + 1]);
            }
        }
    }

    // The smallest closed contour round a line (round its first and middle points), or null
    static Line Enclosing(List<Ring> rings, double[] xy)
    {
        int n = xy.Length / 2;
        double x0 = xy[0], y0 = xy[1], x1 = xy[(n / 2) * 2], y1 = xy[(n / 2) * 2 + 1];
        Ring best = null;
        foreach (Ring r in rings)
        {
            if (best != null && r.area >= best.area) continue;
            if (x0 < r.minX || x0 > r.maxX || y0 < r.minY || y0 > r.maxY || x1 < r.minX || x1 > r.maxX || y1 < r.minY || y1 > r.maxY) continue;
            if (!Inside(r.line.xy, x0, y0) || !Inside(r.line.xy, x1, y1)) continue;
            best = r;
        }
        return best?.line;
    }

    static bool Inside(double[] p, double x, double y)
    {
        bool inside = false;
        int n = p.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double xi = p[2 * i], yi = p[2 * i + 1], xj = p[2 * j], yj = p[2 * j + 1];
            if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }

    // The ground along a ring when the ring itself is not there: the fill redone in a window round it (the ring's own
    // cells free, the rest as filled), averaged over the ring's cells; NaN when it can't be told
    static double GroundWithout(double[] p, double[] z, bool[] isFixed, double[] sum, int[] count, int C, int R)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        for (int i = 0; i + 1 < p.Length; i += 2)
        {
            minX = Math.Min(minX, p[i]); maxX = Math.Max(maxX, p[i]);
            minY = Math.Min(minY, p[i + 1]); maxY = Math.Max(maxY, p[i + 1]);
        }
        const int Margin = 8;
        int x0 = Math.Max(0, (int)minX - Margin), x1 = Math.Min(C - 1, (int)maxX + Margin);
        int y0 = Math.Max(0, (int)minY - Margin), y1 = Math.Min(R - 1, (int)maxY + Margin);
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        if (w < 3 || h < 3 || (long)w * h > 20000) return double.NaN;
        var own = new bool[w * h];
        for (int i = 0; i + 3 < p.Length; i += 2)
            GridBuilder.Supercover(p[i], p[i + 1], p[i + 2], p[i + 3], C, R, (x, y) =>
            {
                if (x >= x0 && x <= x1 && y >= y0 && y <= y1) own[(y - y0) * w + (x - x0)] = true;
            });
        var t = new double[w * h];
        var held = new bool[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int k = y * w + x, g = (y + y0) * C + x + x0;
                t[k] = z[g];
                // The window's edge stays as filled; another line's cell stays fixed (a cell the ring shares with
                // another line is let go)
                bool edge = x == 0 || y == 0 || x == w - 1 || y == h - 1;
                held[k] = edge || (isFixed[g] && !own[k]);
            }
        // Inside the ring there is nothing to hold the ground up any more: start it from the window's mean
        double mean = 0;
        int n = 0;
        for (int k = 0; k < t.Length; k++) if (held[k]) { mean += t[k]; n++; }
        if (n == 0) return double.NaN;
        mean /= n;
        for (int k = 0; k < t.Length; k++) if (!held[k]) t[k] = mean;
        for (int it = 0; it < 150; it++)
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int k = y * w + x;
                    if (held[k]) continue;
                    t[k] += 1.8 * ((t[k - 1] + t[k + 1] + t[k - w] + t[k + w]) / 4 - t[k]);
                }
        double s = 0;
        int m = 0;
        for (int k = 0; k < t.Length; k++) if (own[k]) { s += t[k]; m++; }
        return m == 0 ? double.NaN : s / m;
    }

    // Within reach metres of the line
    static bool NearLine(double[] p, double x, double y, double reach)
    {
        double r2 = reach * reach;
        for (int i = 0; i + 3 < p.Length; i += 2)
        {
            double ax = p[i], ay = p[i + 1], dx = p[i + 2] - ax, dy = p[i + 3] - ay;
            if (Math.Min(ax, ax + dx) - reach > x || Math.Max(ax, ax + dx) + reach < x || Math.Min(ay, ay + dy) - reach > y || Math.Max(ay, ay + dy) + reach < y) continue;
            double l2 = dx * dx + dy * dy;
            double t = l2 > 0 ? Math.Max(0, Math.Min(1, ((x - ax) * dx + (y - ay) * dy) / l2)) : 0;
            double qx = ax + t * dx - x, qy = ay + t * dy - y;
            if (qx * qx + qy * qy <= r2) return true;
        }
        return false;
    }

    static void Blur(double[] z, int R, int C, int passes)
    {
        var t = new double[z.Length];
        for (int pass = 0; pass < passes; pass++)
        {
            for (int r = 0; r < R; r++)
                for (int c = 0; c < C; c++)
                {
                    int c0 = Math.Max(0, c - 1), c1 = Math.Min(C - 1, c + 1);
                    t[r * C + c] = (z[r * C + c0] + 2 * z[r * C + c] + z[r * C + c1]) * 0.25;
                }
            for (int r = 0; r < R; r++)
            {
                int r0 = Math.Max(0, r - 1) * C, r1 = Math.Min(R - 1, r + 1) * C, rc = r * C;
                for (int c = 0; c < C; c++) z[rc + c] = (t[r0 + c] + 2 * t[rc + c] + t[r1 + c]) * 0.25;
            }
        }
    }

    static void Fix(double[] p, double value, double[] sum, int[] count, int C, int R)
    {
        for (int i = 0; i + 3 < p.Length; i += 2)
            GridBuilder.Supercover(p[i], p[i + 1], p[i + 2], p[i + 3], C, R, (x, y) => { sum[y * C + x] += value; count[y * C + x]++; });
    }

    static bool Fill(double[] z, bool[] isFixed, double[] sum, int[] count, int R, int C)
    {
        double mean = 0; int nf = 0;
        for (int i = 0; i < z.Length; i++)
        {
            isFixed[i] = count[i] > 0;
            if (isFixed[i]) { z[i] = sum[i] / count[i]; mean += z[i]; nf++; }
        }
        if (nf == 0) return false;
        mean /= nf;
        for (int i = 0; i < z.Length; i++) if (!isFixed[i]) z[i] = mean;
        ContourHeights.SolveLaplace(z, isFixed, R, C);
        return true;
    }

    // ---- Reading the package's lines.json and points.json ----

    // Contours (ISOM 101), index contours (102) and form lines (103)
    public static List<Line> ReadLines(byte[] json)
    {
        var list = new List<Line>();
        if (json == null) return list;
        var contours = new List<double[]>();
        var indexes = new List<double[]>();
        var forms = new List<double[]>();
        var once = new HashSet<string>();
        foreach (var (code, xy, _, _) in Features(json, (code, name) => Major(code, "101", "102", "103")))
        {
            if (xy.Length < 4) continue;
            string major = code.Substring(0, 3);
            // A line that lies twice in the map, one on the other (Mega has 35), was joined to its twin end to end: a
            // "ring" out and back along the same line, with no inside, whose slope went any way
            if (!once.Add(LineKey(major, xy))) continue;
            (major == "103" ? forms : major == "102" ? indexes : contours).Add(xy);
        }
        // A contour is often drawn as several lines (cut at a tick, a text or a cliff): joined end to end again, so a
        // ring round a knoll or a hollow is known as closed (2026-11-20, as ContourHeights does at the import). Index
        // contours and plain ones are joined each on their own: they are never the same contour, and an end of one
        // that happened to lie by an end of the other made one line at two levels (2026-11-27)
        // A mapper may draw only part of a contour as an index contour, the rest plain (Fossum): a piece of index contour
        // that goes straight on into a plain one is joined to it, and the line is not counted as an index contour.
        List<(double x, double y)> apart = ReadTags(json).Count == 0 ? new List<(double x, double y)>() : MeetingsAtWalls(contours, indexes, ReadWalls(json));
        foreach (var (p, index) in JoinIndexToPlain(CutAt(ContourHeights.StitchContours(contours, 1.0), apart), CutAt(ContourHeights.StitchContours(indexes, 1.0), apart)))
            list.Add(new Line { xy = CloseSmallGap(p, out bool closed), closed = closed, index = index });
        foreach (double[] p in ContourHeights.StitchContours(forms, 1.0))
            list.Add(new Line { xy = CloseSmallGap(p, out bool closed), closed = closed, formLine = true });
        return list;
    }

    // Where several contours run together and end at an impassable wall, the wall takes the height between them: each
    // one ends there. Two of them drawn a step apart were joined end to end into one (2026-12-12, Anders on ML test
    // 3377,1832, the tunnel too low at one side: at the bridge's corner 3402,1875 the contours on the slope were tied to
    // the one across the square below, and the whole square lay above the bridge instead of 16 m under it). Returns the
    // ends to keep apart (only on maps that show bridges with triangles): those by a wall with the ends of two more contours by the same wall within FanReach.
    static List<(double x, double y)> MeetingsAtWalls(List<double[]> plain, List<double[]> indexes, List<double[]> walls)
    {
        const double ByWall = 1.5, FanReach = 5, Joined = 1.0;
        var apart = new List<(double x, double y)>();
        if (walls.Count == 0) return apart;
        var ends = new List<(double x, double y)>();
        void Add(List<double[]> parts)
        {
            foreach (double[] p in parts)
            {
                if (MapGeometry.IsClosed(p, 1.0)) continue;
                foreach (int i in new[] { 0, p.Length - 2 })
                    foreach (double[] w in walls)
                        if (NearLine(w, p[i], p[i + 1], ByWall)) { ends.Add((p[i], p[i + 1])); break; }
            }
        }
        Add(plain); Add(indexes);
        for (int i = 0; i < ends.Count; i++)
        {
            // (its partner, and at least two more beside the pair)
            int partner = 0, others = 0;
            for (int k = 0; k < ends.Count; k++)
            {
                if (k == i) continue;
                double d = MapGeometry.Dist(ends[i].x, ends[i].y, ends[k].x, ends[k].y);
                if (d <= Joined) partner++;
                else if (d <= FanReach) others++;
            }
            if (partner > 0 && others >= 2) apart.Add(ends[i]);
        }
        return apart;
    }

    // Lines cut in two at these points (the points where two pieces were joined end to end)
    static List<double[]> CutAt(List<double[]> lines, List<(double x, double y)> points)
    {
        if (points.Count == 0) return lines;
        var result = new List<double[]>();
        foreach (double[] p in lines)
        {
            int from = 0;
            for (int i = 2; i + 3 < p.Length; i += 2)
            {
                bool cut = false;
                foreach (var (x, y) in points) if (Math.Abs(p[i] - x) < 0.01 && Math.Abs(p[i + 1] - y) < 0.01) { cut = true; break; }
                if (!cut || i == from) continue;
                result.Add(Part(p, from, i));
                from = i;
            }
            result.Add(from == 0 ? p : Part(p, from, p.Length - 2));
        }
        return result;
        double[] Part(double[] p, int a, int b)
        {
            var q = new double[b - a + 2];
            Array.Copy(p, a, q, 0, q.Length);
            return q;
        }
    }

    // Index contour pieces joined to the plain contour they go straight on into (ends within 1 m, the line carrying on
    // in the same direction, not turning back as where two contours touch at a cliff); a joined line is not an index
    // contour. Returns every line with whether it is an index contour.
    static List<(double[] p, bool index)> JoinIndexToPlain(List<double[]> plain, List<double[]> indexes)
    {
        var result = new List<(double[] p, bool index)>();
        var used = new bool[plain.Count];
        // The way a line leaves at its end (end 0: its first point, 1: its last): from a point 3 m back (or its far end)
        bool Away(double[] p, int end, out double x, out double y, out double dx, out double dy)
        {
            int n = p.Length / 2, i = end == 0 ? 0 : n - 1, step = end == 0 ? 1 : -1;
            x = p[2 * i]; y = p[2 * i + 1];
            dx = dy = 0;
            if (n < 2 || MapGeometry.IsClosed(p, 1.0)) return false;
            int k = i + step;
            while (k + step >= 0 && k + step < n && MapGeometry.Dist(x, y, p[2 * k], p[2 * k + 1]) < 3) k += step;
            double d = MapGeometry.Dist(x, y, p[2 * k], p[2 * k + 1]);
            if (d < 1e-6) return false;
            dx = (x - p[2 * k]) / d; dy = (y - p[2 * k + 1]) / d;
            return true;
        }
        // The plain lines' ends, by 2 m squares
        var ends = new Dictionary<long, List<(int j, int e, double x, double y, double dx, double dy)>>();
        for (int j = 0; j < plain.Count; j++)
            for (int e = 0; e < 2; e++)
            {
                if (!Away(plain[j], e, out double x, out double y, out double dx, out double dy)) continue;
                long key = (long)Math.Floor(x / 2) * 1000003L + (long)Math.Floor(y / 2);
                if (!ends.TryGetValue(key, out var list)) ends[key] = list = new List<(int j, int e, double x, double y, double dx, double dy)>();
                list.Add((j, e, x, y, dx, dy));
            }
        foreach (double[] start in indexes)
        {
            double[] line = start;
            bool mixed = false;
            for (int end = 0; end < 2; end++)
            {
                // Each end may carry on into several plain pieces one after the other
                for (int guard = 0; guard < 50; guard++)
                {
                    if (!Away(line, end, out double xi, out double yi, out double dxi, out double dyi)) break;
                    int found = -1, foundEnd = 0;
                    long cx = (long)Math.Floor(xi / 2), cy = (long)Math.Floor(yi / 2);
                    for (long gy = cy - 1; gy <= cy + 1 && found < 0; gy++)
                        for (long gx = cx - 1; gx <= cx + 1 && found < 0; gx++)
                        {
                            if (!ends.TryGetValue(gx * 1000003L + gy, out List<(int j, int e, double x, double y, double dx, double dy)> here)) continue;
                            foreach (var t in here)
                                if (!used[t.j] && MapGeometry.Dist(xi, yi, t.x, t.y) <= 1.0 && dxi * t.dx + dyi * t.dy < -0.7)
                                { found = t.j; foundEnd = t.e; break; }
                        }
                    if (found < 0) break;
                    used[found] = true;
                    mixed = true;
                    double[] other = plain[found];
                    if (end == 1)
                    {
                        // line ... end, then the plain piece from its meeting end on
                        double[] b = foundEnd == 0 ? other : Reverse(other);
                        var m = new double[line.Length + b.Length - 2];
                        Array.Copy(line, m, line.Length);
                        Array.Copy(b, 2, m, line.Length, b.Length - 2);
                        line = m;
                    }
                    else
                    {
                        // the plain piece up to its meeting end, then line
                        double[] b = foundEnd == 1 ? other : Reverse(other);
                        var m = new double[b.Length + line.Length - 2];
                        Array.Copy(b, m, b.Length - 2);
                        Array.Copy(line, 0, m, b.Length - 2, line.Length);
                        line = m;
                    }
                }
            }
            result.Add((line, !mixed));
        }
        for (int j = 0; j < plain.Count; j++) if (!used[j]) result.Add((plain[j], false));
        return result;
    }

    // The same for a line and for one just like it drawn the other way
    static string LineKey(string symbol, double[] p)
    {
        int n = p.Length;
        bool turn = p[0] > p[n - 2] || p[0] == p[n - 2] && p[1] > p[n - 1];
        if (p[0] == p[n - 2] && p[1] == p[n - 1]) turn = MapGeometry.SignedArea(p) < 0;
        var key = new System.Text.StringBuilder(symbol);
        for (int i = 0; i + 1 < n; i += 2)
        {
            int k = turn ? n - 2 - i : i;
            key.Append(' ').Append(p[k].ToString("F1", CultureInfo.InvariantCulture)).Append(' ').Append(p[k + 1].ToString("F1", CultureInfo.InvariantCulture));
        }
        return key.ToString();
    }

    static double[] Reverse(double[] p)
    {
        var q = new double[p.Length];
        for (int i = 0, n = p.Length / 2; i < n; i++) { q[2 * i] = p[2 * (n - 1 - i)]; q[2 * i + 1] = p[2 * (n - 1 - i) + 1]; }
        return q;
    }

    // A ring the mapper left with a small gap between its ends (2026-11-22, Anders: a hill on Nya Slogebo became a
    // rim round a big hollow: the form line on its top had a 1.7 m gap, so it was read as an open line on flat ground
    // and put half a contour below the top). The gap is closed when it is small next to the ring.
    static double[] CloseSmallGap(double[] p, out bool closed)
    {
        closed = MapGeometry.IsClosed(p, 1.5);
        int n = p.Length / 2;
        if (closed || n < 4) return p;
        double length = 0;
        for (int i = 0; i + 3 < p.Length; i += 2) length += MapGeometry.Dist(p[i], p[i + 1], p[i + 2], p[i + 3]);
        double gap = MapGeometry.Dist(p[0], p[1], p[2 * n - 2], p[2 * n - 1]);
        if (gap > Math.Min(8.0, Math.Max(1.5, 0.12 * length)) || length < 4 * gap) return p;
        closed = true;
        var q = new double[p.Length + 2];
        Array.Copy(p, q, p.Length);
        q[p.Length] = p[0]; q[p.Length + 1] = p[1];
        return q;
    }

    // Water, which lies low: streams, ditches and narrow marshes (304-306, 309), the edges of lakes and ponds (301, 302)
    // as lines, and small marshes, water holes and springs (308, 303, 312) as single points (x, y)
    public static List<double[]> ReadWater(byte[] linesJson, byte[] pointsJson)
    {
        var list = new List<double[]>();
        if (linesJson != null)
            foreach (var (_, xy, _, _) in Features(linesJson, (code, name) => Major(code, "301", "302", "304", "305", "306", "309")))
                if (xy.Length >= 4) list.Add(xy);
        if (pointsJson != null)
            foreach (var (_, xy, _, _) in Features(pointsJson, (code, name) => Major(code, "308", "303", "312")))
                if (xy.Length >= 2) list.Add(new[] { xy[0], xy[1] });
        return list;
    }

    // Slope ticks: points of the contour and form line symbols: x, y, 1 for a form line's tick, the way the tick points
    // downhill (x, y; NaN for a map imported before 2026-11-23, which did not save it) and the symbol (101001)
    public static List<double[]> ReadTicks(byte[] json)
    {
        var list = new List<double[]>();
        if (json == null) return list;
        foreach (var (code, xy, down, _) in Features(json, (code, name) => Major(code, "101", "102", "103")))
        {
            if (code.Length < 6 || xy.Length < 2) continue;
            string major = code.Substring(0, 3);
            // Any point of the contour symbols is a tick: most maps number it 101.1 or 103.1, but some (Stora Stöeryd,
            // Ängaryd) draw it as a point of 101.0 itself, and those ticks were not read before (2026-11-22)
            if (major == "101" || major == "102" || major == "103")
            {
                int.TryParse(code.Substring(0, 6), NumberStyles.Integer, CultureInfo.InvariantCulture, out int symbol);
                list.Add(new[] { xy[0], xy[1], major == "103" ? 1.0 : 0.0, down != null ? down[0] : double.NaN, down != null ? down[1] : double.NaN, symbol });
            }
        }
        return list;
    }

    // Multi-level tag lines ("Ingresso multilivello" ...): the edges of a bridge or deck with a way under it
    public static List<double[]> ReadTags(byte[] json)
    {
        var list = new List<double[]>();
        if (json == null) return list;
        foreach (var (_, xy, _, _) in Features(json, (code, name) => SymbolRules.MultiLevelTag(name.ToLowerInvariant())))
            if (xy.Length >= 4) list.Add(xy);
        return list;
    }

    // Stairways and the edges of bridges and tunnels (ISOM 532, 512), where a mapper cuts the contours
    public static List<double[]> ReadCuts(byte[] json)
    {
        var list = new List<double[]>();
        if (json == null) return list;
        foreach (var (_, xy, _, _) in Features(json, (code, name) => Major(code, "532", "512")))
            if (xy.Length >= 4) list.Add(xy);
        return list;
    }

    // Impassable walls (ISOM 515)
    public static List<double[]> ReadWalls(byte[] json)
    {
        var list = new List<double[]>();
        if (json == null) return list;
        foreach (var (_, xy, _, _) in Features(json, (code, name) => code.StartsWith("515", StringComparison.Ordinal)))
            if (xy.Length >= 4) list.Add(xy);
        return list;
    }

    static bool Major(string code, params string[] majors)
    {
        if (code.Length < 3) return false;
        foreach (string m in majors) if (string.CompareOrdinal(code, 0, m, 0, 3) == 0) return true;
        return false;
    }

    // The symbol number ("101000"), coordinates (x, y, x, y ...), way downhill (a slope tick's "Down", written by imports
    // from 2026-11-23, else null) and symbol name of every feature whose number and name the caller wants, from the
    // GeoJSON the import writes. The text is only read once (MapFeatures).
    static IEnumerable<(string code, double[] xy, double[] down, string name)> Features(byte[] bytes, Func<string, string, bool> want)
    {
        MapFeatures features = MapFeatures.Of(bytes);
        var codes = new string[features.LayerCount];    // null: not wanted
        for (int i = 0; i < codes.Length; i++)
        {
            string name = features.LayerName(i);
            int digits = 0;
            while (digits < name.Length && name[digits] >= '0' && name[digits] <= '9') digits++;
            string code = name.Substring(0, digits);
            if (want(code, name)) codes[i] = code;
        }
        for (int f = 0; f < features.Count; f++)
        {
            string code = codes[features.LayerIndex(f)];
            if (code == null) continue;
            int from = features.PartStart(features.FirstPart(f)), to = features.PartStart(features.PartEnd(f));
            var xy = new double[(to - from) * 2];
            for (int i = from; i < to; i++)
            {
                xy[(i - from) * 2] = features.X(i);
                xy[(i - from) * 2 + 1] = features.Y(i);
            }
            yield return (code, xy, features.Down(f), features.Layer(f));
        }
    }
}
