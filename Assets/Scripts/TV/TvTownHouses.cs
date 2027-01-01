using System;
using System.Collections.Generic;
using MapImport;

// The houses of a town block built from the map's own outline (2026-11-20, Anders: "alla hus ska vara exakt storlek
// på det som är på kartan", a bent house bent, terraced houses meeting without gaps and without going into each
// other, openings where the map has them). Before, every house was a box fitted round its cells, so an L-shaped or
// slanted house grew into the lane beside it and closed passages that are open on the map.
//
// Now a block (joined house cells, without the cells the 2D race lets a runner through, TvPassable) is cut into houses
// as before (SplitHouses: across its long side, flats and halls whole), and then:
//  - every cell gets the number of its house; the borders between numbers (and between a house and the street) are
//    traced on the cell corners and straightened (the steps of a slanting wall become one straight wall, a curve a
//    few short walls). A border between two houses is straightened once and used by both, so they meet exactly.
//  - each house's outline is put up as walls: towards the street a facade with a plinth, windows on every floor, a
//    door, shop windows and awnings on the street floor, bands and a cornice; towards a lower neighbour only the wall
//    above the neighbour's roof.
//  - the roof (TvTownRoofs.cs) slopes in from every street wall and ends in gables against the neighbours; schools, halls
//    and some flats have flat roofs with a low parapet.
// The windows are drawn on the walls by the shader (TvTownFacades.cs, TvTownLit). The full facades are built in a piece's
// detail (round the runner, High quality), a leaner one (no signs, stripes) within the near distance, walls with their
// windows and roofs further away.
public partial class TvWorldBuilder
{
    // While a block is cut: the houses SplitHouses makes (their cells and kind), built together afterwards
    List<(List<(float x, float z)> pts, TvCityShapes.Kind kind)> blockHouses;
    // While a block is cut: the map's houses (TvMapHouses) its cells belong to; null when the map has no outlines
    HashSet<int> snapHouses;

    // The houses' outside walls in and round this piece: the pavements run along them (KeepTown)
    readonly List<HouseSeg> streetWalls = new List<HouseSeg>();

    struct HouseSeg
    {
        public float ax, az, bx, bz;
        public int other;               // the house on the other side (0: the street or a yard)
    }

    class HouseOutline
    {
        public readonly List<List<HouseSeg>> rings = new List<List<HouseSeg>>();   // the first is the outside
        public float cx, cz, area;
        public TvCityShapes.Kind kind;
        public int floors, look;
        public float baseY, top, plinth;
        public TvCityShapes.Palette colour;
        public bool flat;
        public int group = -1;          // the big house or row it belongs to (TvWorldBuilderTown.HouseGroup), -1 none
        public RoofShape roof;          // its sloping roof (TvTownRoofs), once worked out; null: flat
        public bool roofTried;
        public bool row;                // a home in a row of terraced houses: a front door whatever is in front
    }

    // The houses of the block built last (Arches: the house a passage goes through)
    HouseOutline[] blockOutlines;

    void BuildBlockHouses(List<(List<(float x, float z)> pts, TvCityShapes.Kind kind)> houses)
    {
        if (houses.Count == 0) return;
        float c = layer.cell;
        // ---- 1. The cells of the block on a grid of their own, each with the number of its house ----
        float refX = houses[0].pts[0].x, refZ = houses[0].pts[0].z;
        int minI = int.MaxValue, minJ = int.MaxValue, maxI = int.MinValue, maxJ = int.MinValue;
        foreach (var h in houses)
            foreach (var p in h.pts)
            {
                int i = (int)Math.Round((p.x - refX) / c), j = (int)Math.Round((p.z - refZ) / c);
                minI = Math.Min(minI, i); maxI = Math.Max(maxI, i); minJ = Math.Min(minJ, j); maxJ = Math.Max(maxJ, j);
            }
        // (two empty cells round them: the map's outline can reach out through the first, FineCells, and a border that
        // ran off the grid was no closed ring, so the whole block kept its steps: Ängaryd 1833,2873, 2026-12-31)
        int W = maxI - minI + 5, Hh = maxJ - minJ + 5;
        var lab = new int[W * Hh];
        for (int k = 0; k < houses.Count; k++)
            foreach (var p in houses[k].pts)
            {
                int i = (int)Math.Round((p.x - refX) / c) - minI + 2, j = (int)Math.Round((p.z - refZ) / c) - minJ + 2;
                lab[j * W + i] = k + 1;
            }
        // A corner (I, J) of the grid is the lower left corner of cell (I, J); in the piece's metres:
        float x0 = refX + (minI - 2) * c - c / 2f, z0 = refZ + (minJ - 2) * c - c / 2f;
        // Where the map has the houses' outlines, the cells are cut in four each way along them
        float f = c;
        if (snapHouses != null) lab = FineCells(lab, ref W, ref Hh, x0, z0, out f);
        int L(int i, int j) => i < 0 || j < 0 || i >= W || j >= Hh ? 0 : lab[j * W + i];

        // ---- 2. The borders: edges on the cell corners, each with the house on its left and on its right ----
        // An edge goes from corner a to corner b; key = J * (W + 1) + I
        var edges = new List<(int a, int b, int left, int right)>();
        for (int j = 0; j < Hh; j++)
            for (int i = 0; i < W; i++)
            {
                int here = L(i, j);
                // Between this cell and the one on its right: an edge up along x = i + 1, this cell on the left
                int east = L(i + 1, j);
                if (i + 1 < W && here != east) edges.Add((K(i + 1, j, W), K(i + 1, j + 1, W), here, east));
                // Between this cell and the one above: an edge along z = j + 1 going -x, this cell on the left
                int north = L(i, j + 1);
                if (j + 1 < Hh && here != north) edges.Add((K(i + 1, j + 1, W), K(i, j + 1, W), here, north));
            }
        // Every edge both ways round, so each house's edges have it on the left
        var directed = new List<(int a, int b, int left, int right)>(edges.Count * 2);
        foreach (var e in edges)
        {
            directed.Add(e);
            directed.Add((e.b, e.a, e.right, e.left));
        }
        // The edges that start at each corner lie one after another in starting, from startOf[corner] on
        var startOf = new int[(W + 1) * (Hh + 1) + 1];
        var starting = new int[directed.Count];
        foreach (var e in directed) startOf[e.a]++;
        for (int k = 1; k < startOf.Length; k++) startOf[k] += startOf[k - 1];
        for (int k = directed.Count - 1; k >= 0; k--) starting[--startOf[directed[k].a]] = k;

        // A corner where more than two houses (or the street) meet, or where the border touches itself, is a node:
        // the straightened borders keep it exactly
        bool Node(int key)
        {
            int I = key % (W + 1), J = key / (W + 1);
            int a = L(I - 1, J - 1), b = L(I, J - 1), d = L(I - 1, J), e = L(I, J);
            int distinct = 1 + (b != a ? 1 : 0) + (d != a && d != b ? 1 : 0) + (e != a && e != b && e != d ? 1 : 0);
            if (distinct >= 3) return true;
            // Two and two across the corner (a chess board): the border touches itself here
            return a == e && b == d && a != b;
        }

        // ---- 3a. The block's outside, straightened as one: the corners where homes meet on a front sit on that
        // straight line (2026-11-23, Anders: a long slanted row had a step in its front at every home, it is one
        // smooth wall on the map) ----
        // The outside always straightened with three quarters of a cell (2026-11-26, Anders: "ibland raka väggar,
        // ibland sicksack"). The steps of a 2 m grid along a slanting wall have their outer and inner corners up to
        // 1.4 m apart at 45 degrees and 1.8 m at 1 in 2; with the run-yourself world's tighter half cell, a slant of roughly 25 to 65
        // degrees kept every step as a zigzag, while walls along the grid or nearly so came out straight. Where the
        // map has the building's outline the walls stand on it instead (SnapRing).
        float outerTol = c * 0.9f;
        var outerPos = new Dictionary<int, (float x, float z)>();
        {
            var usedO = new bool[directed.Count];
            for (int k0 = 0; k0 < directed.Count; k0++)
            {
                if (usedO[k0] || directed[k0].left <= 0 || directed[k0].right != 0) continue;
                var keys = new List<int> { directed[k0].a };
                int k = k0, guard = 0;
                while (guard++ < 100000)
                {
                    usedO[k] = true;
                    int at = directed[k].b;
                    keys.Add(at);
                    if (at == keys[0]) break;
                    int next = -1;
                    for (int s = startOf[at]; s < startOf[at + 1] && next < 0; s++)
                    {
                        int q = starting[s];
                        if (!usedO[q] && directed[q].left > 0 && directed[q].right == 0) next = q;
                    }
                    if (next < 0) break;
                    k = next;
                }
                if (keys.Count < 5 || keys[0] != keys[keys.Count - 1]) continue;
                var ring = new List<(float x, float z)>(keys.Count);
                foreach (int key in keys) ring.Add((x0 + key % (W + 1) * f, z0 + key / (W + 1) * f));
                var straight = StraightenLoop(ring, outerTol);
                // On the map's own outline where it has one: exactly straight walls and real corners
                float near = outerTol + 0.05f;
                var onMap = SnapRing(ring);
                if (onMap != null) { straight = onMap; near = Math.Max(1.9f, c * 1.2f); }
                else
                {
                    // A small house with no outline of its own on the map, drawn square but at a slant to the cells:
                    // the steps of the cells straightened came out with its corners cut off (2026-12-03, Anders: an
                    // eight-sided house that is square on the map). When the cells fill a rectangle well, the walls
                    // are that rectangle.
                    var rect = CellRectangle(ring, f);
                    if (rect != null) { straight = rect; near = c * 1.2f;  }
                }
                if (straight.Count < 3) continue;
                for (int i = 0; i < ring.Count; i++)
                {
                    // Onto the nearest wall of the straightened outside
                    float bx = ring[i].x, bz = ring[i].z, bestD = float.MaxValue;
                    for (int q = 0; q + 1 < straight.Count; q++)
                    {
                        float d = DistSeg(ring[i].x, ring[i].z, straight[q].x, straight[q].z, straight[q + 1].x, straight[q + 1].z, out float px, out float pz);
                        if (d < bestD) { bestD = d; bx = px; bz = pz; }
                    }
                    if (bestD <= near) outerPos[keys[i]] = (bx, bz);
                }
                // Each corner of the straightened outside on the cell corner nearest to it, so the walls meet in a
                // real corner: projected onto the walls, the cell corners either side of it only make a cut across it
                // (2026-12-03, Anders: houses square on the map had their corners cut off)
                int m = straight.Count - 1;
                for (int q = 0; q < m; q++)
                {
                    var v = straight[q];
                    int bestI = -1;
                    float bestV = near + c * 0.75f;
                    for (int i = 0; i + 1 < ring.Count; i++)
                    {
                        float d = (float)Math.Sqrt((ring[i].x - v.x) * (ring[i].x - v.x) + (ring[i].z - v.z) * (ring[i].z - v.z));
                        if (d < bestV) { bestV = d; bestI = i; }
                    }
                    if (bestI >= 0) outerPos[keys[bestI]] = v;
                }
            }
        }
        (float x, float z) Corner(int key)
        {
            var at = outerPos.TryGetValue(key, out var o) ? o : (x0 + key % (W + 1) * f, z0 + key / (W + 1) * f);
            var free = OutOfTunnels(at.Item1, at.Item2);
            return UpToTunnel(free.x, free.z);
        }

        // ---- 3. Chains: the borders between nodes, straightened once for both sides ----
        var used = new bool[directed.Count];
        var chainOf = new List<(List<(float x, float z)> pts, int left, int right, int startKey, int endKey)>();
        int Pair(int k) => (k & 1) == 0 ? k + 1 : k - 1;   // the same edge the other way round
        void Walk(int first)
        {
            var keys = new List<int> { directed[first].a };
            int left = directed[first].left, right = directed[first].right;
            int k = first;
            while (true)
            {
                used[k] = true;
                used[Pair(k)] = true;
                int at = directed[k].b;
                keys.Add(at);
                if (Node(at) || at == keys[0]) break;
                int next = -1;
                for (int s = startOf[at]; s < startOf[at + 1] && next < 0; s++)
                {
                    int q = starting[s];
                    if (!used[q] && directed[q].left == left && directed[q].right == right) next = q;
                }
                if (next < 0) break;
                k = next;
            }
            var pts = new List<(float x, float z)>(keys.Count);
            foreach (int key in keys) pts.Add(Corner(key));
            bool loop = keys[0] == keys[keys.Count - 1] && !Node(keys[0]);
            // In the run-yourself world a little tighter to the map's cells, so a wall never stands far out in a street
            // or a passage the race lets the runner through. A front is already on the straightened outside: only
            // its own corners are kept.
            // The wall between two houses, or two parts of one at different heights, has no street beside it: straightened as
            // the outside is, or a slanting one kept every step of the cells (Ängaryd 1833,2873, 2026-12-31).
            float t = left == 0 || right == 0 ? 0.05f : outerTol;
            pts = loop ? StraightenLoop(pts, t) : Straighten(pts, t);
            chainOf.Add((pts, left, right, keys[0], keys[keys.Count - 1]));
        }
        // From the nodes first, then the loops that have none
        for (int k = 0; k < directed.Count; k++)
            if (!used[k] && directed[k].left > 0 && Node(directed[k].a)) Walk(k);
        for (int k = 0; k < directed.Count; k++)
            if (!used[k] && directed[k].left > 0) Walk(k);

        // ---- 4. Each house's rings from the chains that have it on one side ----
        var outlines = new HouseOutline[houses.Count];
        for (int h = 1; h <= houses.Count; h++)
        {
            var mine = new List<(List<(float x, float z)> pts, int other, int s, int e)>();
            foreach (var ch in chainOf)
            {
                if (ch.left == h) mine.Add((ch.pts, ch.right, ch.startKey, ch.endKey));
                else if (ch.right == h)
                {
                    var rev = new List<(float x, float z)>(ch.pts);
                    rev.Reverse();
                    mine.Add((rev, ch.left, ch.endKey, ch.startKey));
                }
            }
            var o = new HouseOutline();
            var taken = new bool[mine.Count];
            for (int s = 0; s < mine.Count; s++)
            {
                if (taken[s]) continue;
                var ring = new List<HouseSeg>();
                int at = s, guard = 0;
                while (at >= 0 && !taken[at] && guard++ < 10000)
                {
                    taken[at] = true;
                    var m = mine[at];
                    for (int q = 0; q + 1 < m.pts.Count; q++)
                        ring.Add(new HouseSeg { ax = m.pts[q].x, az = m.pts[q].z, bx = m.pts[q + 1].x, bz = m.pts[q + 1].z, other = m.other });
                    int next = -1;
                    for (int q = 0; q < mine.Count; q++)
                        if (!taken[q] && mine[q].s == m.e) { next = q; break; }
                    at = next;
                }
                ring.RemoveAll(sg => Math.Abs(sg.bx - sg.ax) + Math.Abs(sg.bz - sg.az) < 0.01f);
                if (ring.Count >= 3) o.rings.Add(ring);
            }
            // A small house whose straightened outline folded up into a line (a shed of two cells at a slant, its walls
            // pulled onto the map's outline and its corners onto the same cell corners): the house was left out
            // (2027-01-01, Kjesberget: sheds of 2 by 3 m, a garage). Then its walls follow its own cells, unstraightened.
            float cellsArea = 0f;
            for (int q = 0; q < lab.Length; q++) if (lab[q] == h) cellsArea += f * f;
            float got = 0f;
            foreach (var ring in o.rings) got += Area(ring);
            if (cellsArea > 0f && got < cellsArea * 0.5f)
            {
                var plain = CellRings(directed, startOf, starting, h, W, x0, z0, f);
                float plainArea = 0f;
                foreach (var ring in plain) plainArea += Area(ring);
                if (plainArea > got) { o.rings.Clear(); o.rings.AddRange(plain); }
            }
            if (o.rings.Count == 0) continue;
            // The outside ring first (the biggest area, turning left round the house)
            o.rings.Sort((p, q) => Math.Abs(Area(q)).CompareTo(Math.Abs(Area(p))));
            o.area = Area(o.rings[0]);
            for (int r = 1; r < o.rings.Count; r++) o.area += Area(o.rings[r]);
            float mx = 0f, mz = 0f;
            foreach (var p in houses[h - 1].pts) { mx += p.x; mz += p.z; }
            o.cx = mx / houses[h - 1].pts.Count;
            o.cz = mz / houses[h - 1].pts.Count;
            o.kind = houses[h - 1].kind;
            if (blockGroup != null && h - 1 < blockGroup.Count) o.group = blockGroup[h - 1];
            outlines[h - 1] = o;
        }

        // ---- 4b. The map's own outlines (TvTownMapWalls) ----
        MapWalls(houses, outlines);

        // ---- 5. Heights and looks, from the place, so every piece agrees ----
        // The homes of one row and the wings of one house stand on one plinth when the ground lets them (3 m), so the
        // row's bands and eaves run straight along it
        var groupLow = new Dictionary<int, float>();
        var groupHigh = new Dictionary<int, float>();
        foreach (HouseOutline o in outlines)
        {
            if (o == null || o.group < 0) continue;
            foreach (var sg in o.rings[0])
            {
                float y = H(sg.ax, sg.az);
                groupLow[o.group] = groupLow.TryGetValue(o.group, out float lo) ? Math.Min(lo, y) : y;
                groupHigh[o.group] = groupHigh.TryGetValue(o.group, out float hi) ? Math.Max(hi, y) : y;
            }
        }
        // In the order of their place on the map, not of this build's list: a neighbour's colour is then stepped
        // past the same houses whatever piece (or the TV) builds it, and the house keeps one look (2026-12-17)
        var lookOrder = new List<int>();
        for (int h = 0; h < outlines.Length; h++) if (outlines[h] != null) lookOrder.Add(h);
        lookOrder.Sort((hp, hq) =>
        {
            int c = KeyN(outlines[hp].cz).CompareTo(KeyN(outlines[hq].cz));
            if (c == 0) c = KeyE(outlines[hp].cx).CompareTo(KeyE(outlines[hq].cx));
            if (c == 0) c = MapN(outlines[hp].cz).CompareTo(MapN(outlines[hq].cz));
            if (c == 0) c = MapE(outlines[hp].cx).CompareTo(MapE(outlines[hq].cx));
            return c != 0 ? c : hp.CompareTo(hq);
        });
        var looked = new bool[outlines.Length];
        foreach (int h in lookOrder)
        {
            HouseOutline o = outlines[h];
            int hx = KeyE(o.cx), hz = KeyN(o.cz);
            float h1 = TvRandom.Hash(hx, hz), h2 = TvRandom.Hash(hx + 101, hz - 37);
            o.look = (int)(h1 * 997f);
            float area = Math.Abs(o.area);
            HouseGroup grp = o.group >= 0 && groups != null && o.group < groups.Count ? groups[o.group] : null;
            if (grp != null)
            {
                // The wings of one big house, the homes of one row: one look, their own floors
                o.look = grp.look;
                o.floors = Math.Max(1, blockFloors[h]);
                o.row = grp.row;
            }
            else
            {
                if (o.kind == TvCityShapes.Kind.TownHouse)
                {
                    if ((area < 170f && GardenNearAt(o.cx, o.cz, (float)Math.Sqrt(area))) || (Old && area < 60f)) o.kind = TvCityShapes.Kind.Villa;
                }
                switch (o.kind)
                {
                    case TvCityShapes.Kind.Apartments: o.floors = 3 + (int)(h2 * 3f); break;
                    case TvCityShapes.Kind.Hall: case TvCityShapes.Kind.Church: o.floors = 1; break;
                    case TvCityShapes.Kind.TownHall: o.floors = 2; break;
                    case TvCityShapes.Kind.School: o.floors = 2; break;
                    case TvCityShapes.Kind.Villa: o.floors = 1 + (int)(h2 * 1.99f); break;
                    default: o.floors = Old ? 1 + (int)(h2 * (area > 110f ? 3.99f : 2.5f)) : 2 + (int)(h2 * 3f); break;
                }
                // A small house on its own is a shed, a kiosk or a hut, not a tower of four storeys (Öjersjö 1780,1915,
                // 5 m square, 2026-12-31)
                if (area < 90f && o.rings[0].TrueForAll(sg => sg.other == 0)) o.floors = Math.Min(o.floors, area < 45f ? 1 : 2);
            }
            // Neighbours never the same colour: step on until it differs from the houses already given one (the
            // wings of one house and the homes of one row keep theirs)
            int tries = 0;
            while (grp == null && tries++ < 6 && SameAsNeighbour(o, looked, outlines)) o.look += 7;
            looked[h] = true;
            o.colour = TvCityShapes.PaletteOf(o.look, input.town.style, o.kind);
            float lowest = float.MaxValue, highest = float.MinValue;
            foreach (var sg in o.rings[0])
            {
                float y = H(sg.ax, sg.az);
                lowest = Math.Min(lowest, y); highest = Math.Max(highest, y);
            }
            if (o.group >= 0 && groupHigh[o.group] - groupLow[o.group] <= 3f)
            {
                lowest = groupLow[o.group];
                highest = groupHigh[o.group];
            }
            o.plinth = Math.Min(3f, highest - lowest) + 0.3f;
            o.baseY = lowest - 0.25f;
            float ground = GroundFloor(o), upper = UpperFloor(o);
            o.top = o.baseY + o.plinth + ground + upper * (o.floors - 1);
        }

        blockOutlines = outlines;
        // ---- 6. Build the houses whose middle is in this piece ----
        EnsureTownMeshes();
        for (int h = 0; h < outlines.Length; h++)
        {
            HouseOutline o = outlines[h];
            if (o == null) continue;
            if (!input.chunkDetail)
                foreach (var ring in o.rings)
                    foreach (var sg in ring)
                        if (sg.other == 0) streetWalls.Add(sg);
            if (!Inside(o.cx, o.cz, 0f)) continue;
            random.Reseed(KeyE(o.cx), KeyN(o.cz), 4300);
            if (input.chunkDetail) BuildHouse(o, outlines, townMesh, 2);
            else
            {
                BuildHouse(o, outlines, townMesh, FullHouses ? 2 : 1);
                BuildHouse(o, outlines, townFarMesh, 0);
                // The outside walls, for the run-yourself runner to stop at (2026-11-20, Anders: up close the houses
                // went see-through: the runner stood inside a wall that reaches past the race's closed cells)
                if (input.passable != null || suburbPass)
                    foreach (var ring in o.rings)
                        foreach (var sg in ring)
                            // (as high as the house, and a little under its foot, where the ground is cut lower beside it)
                            if (sg.other == 0) world.AddWall(sg.ax, sg.az, sg.bx, sg.bz, o.baseY - 1.5f, o.top);
                // and what they hide from the runner (RunHides)
                if (chunk) foreach (var ring in o.rings) foreach (var sg in ring) if (sg.other == 0) world.AddScreen(sg.ax, sg.az, sg.bx, sg.bz, o.baseY - 0.4f, o.top);
            }
            if (!input.chunkDetail) { HouseBeds(o); HouseThings(o); }
            townPlaced.Add((o.cx, o.cz, 0f, -1));
        }
    }

    static int K(int i, int j, int W) => j * (W + 1) + i;

    // House h's borders on its cells as they are (each edge with h on its left), joined into rings and only the corners
    // along straight runs left out: for a house whose straightened outline came to nothing
    static List<List<HouseSeg>> CellRings(List<(int a, int b, int left, int right)> directed, int[] startOf, int[] starting, int h, int W, float x0, float z0, float f)
    {
        var rings = new List<List<HouseSeg>>();
        var used = new bool[directed.Count];
        (float x, float z) P(int key) => (x0 + key % (W + 1) * f, z0 + key / (W + 1) * f);
        for (int k0 = 0; k0 < directed.Count; k0++)
        {
            if (used[k0] || directed[k0].left != h) continue;
            var keys = new List<int> { directed[k0].a };
            var others = new List<int>();
            int k = k0, guard = 0;
            while (guard++ < 100000)
            {
                used[k] = true;
                others.Add(directed[k].right);
                int at = directed[k].b;
                keys.Add(at);
                if (at == keys[0]) break;
                int next = -1;
                for (int s = startOf[at]; s < startOf[at + 1] && next < 0; s++)
                {
                    int q = starting[s];
                    if (!used[q] && directed[q].left == h) next = q;
                }
                if (next < 0) break;
                k = next;
            }
            if (keys.Count < 5 || keys[0] != keys[keys.Count - 1]) continue;
            var ring = new List<HouseSeg>();
            int start = 0;
            for (int i = 1; i < keys.Count; i++)
            {
                // A corner stays where the border turns or the neighbour changes
                bool last = i == keys.Count - 1;
                if (!last)
                {
                    var a = P(keys[i - 1]); var b = P(keys[i]); var c = P(keys[i + 1]);
                    float cross = (b.x - a.x) * (c.z - b.z) - (b.z - a.z) * (c.x - b.x);
                    if (Math.Abs(cross) < 1e-6f && others[i - 1] == others[i]) continue;
                }
                var p0 = P(keys[start]); var p1 = P(keys[i]);
                ring.Add(new HouseSeg { ax = p0.x, az = p0.z, bx = p1.x, bz = p1.z, other = others[i - 1] });
                start = i;
            }
            if (ring.Count >= 3) rings.Add(ring);
        }
        return rings;
    }

    // A block's cells cut into half metres that follow the map's own building outlines, each with its house's number. A
    // 2 m cell is as wide as many alleys, courtyards and narrow parts of a house: laid on the outline from those, a wall
    // jumped to the one across the alley and closed it, or a narrow part of the house was left out (2026-12-28, Anders on
    // Ängaryd at 1369,3732: "husen är i vägen ... byggnaden följer inte hela formen på kartan"). What was no house before
    // though the map has one there (a passage through it, a cell the race lets a runner through) stays open, and a house
    // the map has no outline of keeps its cells.
    int[] FineCells(int[] lab, ref int W, ref int Hh, float x0, float z0, out float f)
    {
        const int Cut = 4;
        float c = layer.cell;
        f = c / Cut;
        TvMapHouses mh = MapHouses();
        int w0 = W, h0 = Hh;
        W = w0 * Cut; Hh = h0 * Cut;
        var fine = new int[W * Hh];
        // Inside one of the block's own outlines
        bool Own(double e, double n) { int r = mh.At(e, n); return r >= 0 && snapHouses.Contains(r); }
        for (int j = 0; j < h0; j++)
            for (int i = 0; i < w0; i++)
            {
                int here = lab[j * w0 + i];
                bool near = here > 0;
                for (int dj = -1; dj <= 1 && !near; dj++)
                    for (int di = -1; di <= 1 && !near; di++)
                        near = i + di >= 0 && j + dj >= 0 && i + di < w0 && j + dj < h0 && lab[(j + dj) * w0 + i + di] > 0;
                if (!near) continue;
                float mx = x0 + (i + 0.5f) * c, mz = z0 + (j + 0.5f) * c;
                double e = input.centerE + mx, n = input.centerN + mz;
                bool own = Own(e, n);
                if (here == 0 && own) continue;
                // A cell well inside its house, or one of a house with no outline: whole
                int drawn = here > 0 ? mh.Label(e, n, c * 0.75f) : -1;
                bool whole = here > 0 && (own ? mh.EdgeDist(drawn, e, n, c) > c * 0.72f : drawn < 0);
                for (int b = 0; b < Cut; b++)
                    for (int a = 0; a < Cut; a++)
                    {
                        float x = mx + (a + 0.5f) * f - c / 2f, z = mz + (b + 0.5f) * f - c / 2f;
                        int l = here;
                        if (!whole)
                        {
                            if (!Own(input.centerE + x, input.centerN + z)) continue;
                            if (l == 0) l = NearestHouse(lab, w0, h0, i, j, x, z, mx, mz);
                        }
                        fine[(j * Cut + b) * W + i * Cut + a] = l;
                    }
            }
        return fine;
    }

    // The house of the cell beside cell (i, j) that lies nearest to (x, z); 0 when that cell is another block's
    int NearestHouse(int[] lab, int w0, int h0, int i, int j, float x, float z, float mx, float mz)
    {
        float c = layer.cell, best = float.MaxValue;
        int found = 0;
        for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                if (di == 0 && dj == 0 || i + di < 0 || j + dj < 0 || i + di >= w0 || j + dj >= h0) continue;
                float cx = mx + di * c, cz = mz + dj * c;
                int l = lab[(j + dj) * w0 + i + di];
                if (l == 0 && (Base(CellAt(cx, cz)) != WorldCell.Building || input.passable != null && input.passable.sprint && input.passable.NoHouse(input.centerE + cx, input.centerN + cz))) continue;
                float d = (cx - x) * (cx - x) + (cz - z) * (cz - z);
                if (d < best) { best = d; found = l; }
            }
        return found;
    }

    // A house's place on the map as a whole number, for its look and its random choices: the same in every piece, in
    // every race and on the TV (2026-12-17, Anders: a house was brick one time and white another, and houses stood in
    // each other). Taken from the map's own metres: the pieces' anchor is the race's start, so a key from the anchor
    // changed from one course to the next; and rounded to 1/64 m first, as a house's middle (the mean of its 2 m cells)
    // often lies right on a whole metre, a hair above it in one piece and below in another.
    double MapE(float x) => Math.Round((input.centerE + x) * 64.0) / 64.0;
    double MapN(float z) => Math.Round((input.centerN + z) * 64.0) / 64.0;
    int KeyE(float x) => (int)Math.Floor(MapE(x) * 0.5);
    int KeyN(float z) => (int)Math.Floor(MapN(z) * 0.5);

    // Storey heights: a hall is one high room, a school has high classrooms, a terraced home is low
    float GroundFloor(HouseOutline o) => o.kind == TvCityShapes.Kind.Church ? Math.Max(6f, Math.Min(10f, LandmarkFit(o).hw * 1.1f)) : o.kind == TvCityShapes.Kind.TownHall ? 4.3f : o.kind == TvCityShapes.Kind.Hall ? 5.5f : o.kind == TvCityShapes.Kind.School ? 3.8f : o.row ? 2.9f : Old ? 3.2f : 3.6f;
    float UpperFloor(HouseOutline o) => o.kind == TvCityShapes.Kind.TownHall ? 4.3f : o.kind == TvCityShapes.Kind.School ? 3.5f : o.row ? 2.7f : Old ? 2.9f : 3.1f;

    static float Area(List<HouseSeg> ring)
    {
        float a = 0f;
        foreach (var s in ring) a += s.ax * s.bz - s.bx * s.az;
        return a / 2f;
    }

    bool SameAsNeighbour(HouseOutline o, bool[] looked, HouseOutline[] all)
    {
        TvCityShapes.Palette mine = TvCityShapes.PaletteOf(o.look, input.town.style, o.kind);
        foreach (var ring in o.rings)
            foreach (var sg in ring)
            {
                if (sg.other <= 0 || sg.other - 1 >= all.Length || !looked[sg.other - 1]) continue;   // only the houses already given a look
                HouseOutline n = all[sg.other - 1];
                if (n == null || (o.group >= 0 && n.group == o.group)) continue;
                TvCityShapes.Palette theirs = TvCityShapes.PaletteOf(n.look, input.town.style, n.kind);
                if (theirs.wall.r == mine.wall.r && theirs.wall.g == mine.wall.g && theirs.wall.b == mine.wall.b) return true;
            }
        return false;
    }

    bool GardenNearAt(float cx, float cz, float size)
    {
        int plots = 0, all = 0;
        for (float a = 0f; a < 6.28f; a += 0.785f)
        {
            float r = size / 2f + 3f, x = cx + (float)Math.Cos(a) * r, z = cz + (float)Math.Sin(a) * r;
            int b = Base(CellAt(x, z));
            all++;
            if (b == WorldCell.Plot || b == WorldCell.Open || b == WorldCell.OpenTrees || b == WorldCell.Forest) plots++;
        }
        return plots >= all / 2;
    }

    // ---- The map's building outlines ----

    TvMapHouses mapHousesHere;
    bool mapHousesKnown;

    // The map's houses, looked up once for the piece (the lookup is locked, and asked for at every wall)
    TvMapHouses MapHouses()
    {
        if (mapHousesKnown) return mapHousesHere;
        mapHousesHere = TvMapHouses.For(layer);
        mapHousesKnown = true;
        return mapHousesHere;
    }

    // A wall of the map (the piece's metres) lies on the outline of one of the block's own houses
    bool OwnWall(float ax, float az, float bx, float bz)
    {
        TvMapHouses mh = MapHouses();
        if (mh == null) return true;
        double e = input.centerE + (ax + bx) * 0.5, n = input.centerN + (az + bz) * 0.5;
        foreach (int h in snapHouses)
            if (mh.EdgeDist(h, e, n, 0.5f) < 0.35f) return true;
        return false;
    }

    // The outside of a block (its cell corners, a loop) laid on the map's building outlines near it: each run of
    // corners along one straight wall of the map becomes that wall, and its corners where the walls meet. Null where
    // the map has no outline there (an old map, or a block the outlines do not fit).
    List<(float x, float z)> SnapRing(List<(float x, float z)> ring)
    {
        TvTown town = input.town;
        int n = ring.Count - 1;
        if (town == null || town.houseEdges.Count == 0 || n < 4) return null;
        float lx = float.MaxValue, lz = float.MaxValue, hx = float.MinValue, hz = float.MinValue;
        foreach (var r in ring) { lx = Math.Min(lx, r.x); lz = Math.Min(lz, r.z); hx = Math.Max(hx, r.x); hz = Math.Max(hz, r.z); }
        lx -= 3f; lz -= 3f; hx += 3f; hz += 3f;
        // The map's straight walls near the block: segments on one line are one wall
        var segs = new List<(float ax, float az, float bx, float bz, int line)>();
        var walls = new List<(float px, float pz, float ux, float uz)>();
        float[] boxes = town.HouseEdgeBoxes();
        double mapX0 = lx + input.centerE - 0.01, mapX1 = hx + input.centerE + 0.01, mapZ0 = lz + input.centerN - 0.01, mapZ1 = hz + input.centerN + 0.01;
        for (int h = 0; h < town.houseEdges.Count; h++)
        {
            if (boxes[4 * h] > mapX1 || boxes[4 * h + 2] < mapX0 || boxes[4 * h + 1] > mapZ1 || boxes[4 * h + 3] < mapZ0) continue;
            float[] xy = town.houseEdges[h];
            for (int i = 0; i + 3 < xy.Length; i += 2)
            {
                float ax = (float)(xy[i] - input.centerE), az = (float)(xy[i + 1] - input.centerN);
                float bx = (float)(xy[i + 2] - input.centerE), bz = (float)(xy[i + 3] - input.centerN);
                if (Math.Max(ax, bx) < lx || Math.Min(ax, bx) > hx || Math.Max(az, bz) < lz || Math.Min(az, bz) > hz) continue;
                float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.3f) continue;
                // Only the walls of the block's own houses (not the house across a lane)
                if (snapHouses != null && !OwnWall(ax, az, bx, bz)) continue;
                dx /= len; dz /= len;
                int line = -1;
                for (int w = 0; w < walls.Count && line < 0; w++)
                {
                    var L = walls[w];
                    if (Math.Abs(dx * L.uz - dz * L.ux) > 0.05f) continue;
                    float mx = (ax + bx) / 2f - L.px, mz = (az + bz) / 2f - L.pz;
                    if (Math.Abs(mx * L.uz - mz * L.ux) < 0.25f) line = w;
                }
                if (line < 0) { line = walls.Count; walls.Add((ax, az, dx, dz)); }
                segs.Add((ax, az, bx, bz, line));
            }
        }
        if (segs.Count == 0) return null;
        // Each corner of the cells on its nearest wall
        var id = new int[n];
        int missing = 0;
        for (int i = 0; i < n; i++)
        {
            // (the outer corners of 2 m cells along a slanting wall stand up to about 2.3 m off it: Ängaryd's ICA was
            // left as steps, a metre and more back from its wall, 2026-12-04)
            float best = Math.Max(1.7f, layer.cell * 1.2f);
            id[i] = -1;
            foreach (var sg in segs)
            {
                float d = DistSeg(ring[i].x, ring[i].z, sg.ax, sg.az, sg.bx, sg.bz, out _, out _);
                if (d < best) { best = d; id[i] = sg.line; }
            }
            if (id[i] < 0) missing++;
        }
        if (missing * 5 > n) return null;
        int start = -1;
        for (int i = 0; i < n && start < 0; i++) if (id[i] >= 0) start = i;
        if (start < 0) return null;
        for (int k = 1; k < n; k++)
        {
            int i = (start + k) % n;
            if (id[i] < 0) id[i] = id[(i + n - 1) % n];
        }
        // A corner or two on another wall between two runs on the same wall is noise (a wall meeting this one)
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < n; i++)
            {
                int prev = id[(i + n - 1) % n];
                if (id[i] == prev) continue;
                int len = 1;
                while (len < 3 && id[(i + len) % n] == id[i]) len++;
                if (len < 3 && id[(i + len) % n] == prev)
                    for (int k = 0; k < len; k++) id[(i + k) % n] = prev;
            }
        // The runs round the loop, from the start of one
        int s0 = -1;
        for (int i = 0; i < n && s0 < 0; i++) if (id[i] != id[(i + n - 1) % n]) s0 = i;
        if (s0 < 0) return null;
        var runs = new List<(int line, int first)>();
        for (int k = 0; k < n; k++)
        {
            int i = (s0 + k) % n;
            if (k == 0 || id[i] != id[(i + n - 1) % n]) runs.Add((id[i], i));
        }
        if (runs.Count < 3) return null;
        var poly = new List<(float x, float z)>();
        (float x, float z) On(int line, (float x, float z) q)
        {
            var L = walls[line];
            float t = (q.x - L.px) * L.ux + (q.z - L.pz) * L.uz;
            return (L.px + L.ux * t, L.pz + L.uz * t);
        }
        for (int k = 0; k < runs.Count; k++)
        {
            var a = walls[runs[k].line];
            var bRun = runs[(k + 1) % runs.Count];
            var b = walls[bRun.line];
            // The cells' corner where the one wall gives way to the next
            var at = ring[bRun.first];
            float cross = a.ux * b.uz - a.uz * b.ux;
            if (Math.Abs(cross) > 0.25f)
            {
                float t = ((b.px - a.px) * b.uz - (b.pz - a.pz) * b.ux) / cross;
                float vx = a.px + a.ux * t, vz = a.pz + a.uz * t;
                // (up to 5 m from the cells' corner: at a slant the first cell corner on the next wall can lie well
                // past the real corner, and a nearer limit cut the house's corners off, 2026-12-03, Anders: an
                // eight-sided house that is square on the map)
                if ((vx - at.x) * (vx - at.x) + (vz - at.z) * (vz - at.z) < 25f) { poly.Add((vx, vz)); continue; }
            }
            // Nearly parallel walls (a step in the front): a short wall across between them
            poly.Add(On(runs[k].line, at));
            poly.Add(On(bRun.line, at));
        }
        poly.Add(poly[0]);
        return poly;
    }

    // The rectangle a small block's cells fill (at least 80 % of it, up to 300 m2), turned the way that fits them
    // tightest; null when they don't make one. The cells' corners stand up to half a cell outside the drawn walls,
    // so the rectangle is drawn in by a quarter cell on each side.
    static List<(float x, float z)> CellRectangle(List<(float x, float z)> ring, float c)
    {
        int n = ring.Count - 1;
        if (n < 4) return null;
        double area = 0;
        for (int i = 0; i < n; i++) area += ring[i].x * ring[i + 1].z - ring[i + 1].x * ring[i].z;
        area = Math.Abs(area) / 2.0;
        if (area > 300.0 || area < 4.0) return null;
        float cx = 0f, cz = 0f;
        for (int i = 0; i < n; i++) { cx += ring[i].x; cz += ring[i].z; }
        cx /= n; cz /= n;
        double bestArea = double.MaxValue;
        float bux = 1f, buz = 0f, ba0 = 0f, ba1 = 0f, bb0 = 0f, bb1 = 0f;
        for (int deg = 0; deg < 90; deg++)
        {
            float ux = (float)Math.Cos(deg * Math.PI / 180.0), uz = (float)Math.Sin(deg * Math.PI / 180.0);
            float a0 = float.MaxValue, a1 = float.MinValue, b0 = float.MaxValue, b1 = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                float dx = ring[i].x - cx, dz = ring[i].z - cz, a = dx * ux + dz * uz, b = -dx * uz + dz * ux;
                a0 = Math.Min(a0, a); a1 = Math.Max(a1, a); b0 = Math.Min(b0, b); b1 = Math.Max(b1, b);
            }
            double ar = (double)(a1 - a0) * (b1 - b0);
            if (ar < bestArea) { bestArea = ar; bux = ux; buz = uz; ba0 = a0; ba1 = a1; bb0 = b0; bb1 = b1; }
        }
        // Along the cells' own axes the cells are the walls; only a slanted house's steps stand out
        bool slanted = Math.Abs(bux) < 0.995f && Math.Abs(buz) < 0.995f;
        if (!slanted || area < 0.8 * bestArea) return null;
        float inset = c * 0.25f;
        ba0 += inset; ba1 -= inset; bb0 += inset; bb1 -= inset;
        if (ba1 - ba0 < 1f || bb1 - bb0 < 1f) return null;
        (float x, float z) P(float a, float b) => (cx + bux * a - buz * b, cz + buz * a + bux * b);
        return new List<(float x, float z)> { P(ba0, bb0), P(ba1, bb0), P(ba1, bb1), P(ba0, bb1), P(ba0, bb0) };
    }

    // ---- Straightening a border ----

    // The steps of the cell corners become straight walls: the points that matter (Douglas-Peucker, three quarters of a cell: the steps of a slant go, a real corner stays)
    static List<(float x, float z)> Straighten(List<(float x, float z)> pts, float tol)
    {
        if (pts.Count <= 2) return pts;
        var keep = new bool[pts.Count];
        keep[0] = keep[pts.Count - 1] = true;
        Dp(pts, 0, pts.Count - 1, keep, tol);
        var r = new List<(float x, float z)>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) r.Add(pts[i]);
        return r;
    }

    // A loop: split at its first point and the point furthest from it
    static List<(float x, float z)> StraightenLoop(List<(float x, float z)> pts, float tol)
    {
        int n = pts.Count - 1;   // the last is the first again
        if (n < 4) return pts;
        int far = 0;
        float best = -1f;
        for (int i = 1; i < n; i++)
        {
            float dx = pts[i].x - pts[0].x, dz = pts[i].z - pts[0].z, d = dx * dx + dz * dz;
            if (d > best) { best = d; far = i; }
        }
        var keep = new bool[pts.Count];
        keep[0] = keep[far] = keep[n] = true;
        Dp(pts, 0, far, keep, tol);
        Dp(pts, far, n, keep, tol);
        var r = new List<(float x, float z)>();
        for (int i = 0; i <= n; i++) if (keep[i]) r.Add(pts[i]);
        return r;
    }

    static void Dp(List<(float x, float z)> pts, int a, int b, bool[] keep, float tolerance)
    {
        if (b <= a + 1) return;
        float best = -1f;
        int at = -1;
        for (int i = a + 1; i < b; i++)
        {
            float d = DistSeg(pts[i].x, pts[i].z, pts[a].x, pts[a].z, pts[b].x, pts[b].z, out _, out _);
            if (d > best) { best = d; at = i; }
        }
        if (best <= tolerance) return;
        keep[at] = true;
        Dp(pts, a, at, keep, tolerance);
        Dp(pts, at, b, keep, tolerance);
    }

    // ---- Putting a house up: TvTownFacades.cs, TvTownRoofs.cs ----

    // ---- Pictures on the walls and roofs (2026-11-25, Anders: more detail on the sprint houses) ----
    // While paint is a tile of the town atlas (TvTownAtlas: plaster, brick, boards, roof tiles ...), every face made gets
    // that picture, laid flat on it: u along the face, v up it (up the slope on a roof). Thread-static, as pieces of the
    // town are built on several threads at once.
    [ThreadStatic] static int paintTile;
    [ThreadStatic] static bool painting;

    static void PaintOn(int tile)
    {
        painting = true; paintTile = tile;
    }

    static void PaintOff() => painting = false;

    // The corners from `first` on, made without a picture, given this one
    static void PaintFrom(TvMesh m, int first, int tile)
    {
        if (m.uvs.Count > first * 3) m.uvs.RemoveRange(first * 3, m.uvs.Count - first * 3);
        PaintOn(tile);
        Paint(m, first);
        PaintOff();
    }

    // The u, v of the corners from `first` on, from their place and normal
    static void Paint(TvMesh m, int first)
    {
        if (!painting) return;
        m.PadUvs(first);
        float size = 1f / TvTownAtlas.Size(paintTile);
        for (int i = first; i < m.VertexCount; i++)
        {
            float x = m.positions[i * 3], y = m.positions[i * 3 + 1], z = m.positions[i * 3 + 2];
            float nx = m.normals[i * 3], ny = m.normals[i * 3 + 1], nz = m.normals[i * 3 + 2];
            float u, v;
            if (ny > 0.97f || ny < -0.97f) { u = x; v = z; }
            else
            {
                float h = (float)Math.Sqrt(nx * nx + nz * nz);
                float tx = -nz / h, tz = nx / h;
                // Up the face: straight up on a wall, up the slope on a roof
                float bx = -nx * ny, by = nx * nx + nz * nz, bz = -nz * ny;
                float bl = (float)Math.Sqrt(bx * bx + by * by + bz * bz);
                u = x * tx + z * tz;
                v = (x * bx + y * by + z * bz) / bl;
            }
            m.uvs.Add(u * size); m.uvs.Add(v * size); m.uvs.Add(paintTile);
        }
    }

    // A rectangle of wall from u0 to u1 along sg and y0 to y1 up, d metres out from it, on which the shader draws windows or
    // a door (TvTownAtlas.Panel): the first window's number and how many, the storeys
    static void Panel(TvMesh m, in Wall w, float u0, float u1, float y0, float y1, float d, TvColor c, float code, float measure, float cu0, float cu1, float cv0, float cv1)
    {
        float ax = w.sg.ax + w.ux * u0 + w.nx * d, az = w.sg.az + w.uz * u0 + w.nz * d, bx = w.sg.ax + w.ux * u1 + w.nx * d, bz = w.sg.az + w.uz * u1 + w.nz * d;
        int i = m.VertexCount;
        m.PadUvs(i);
        m.Vertex(ax, y0, az, w.nx, 0f, w.nz, c); m.Vertex(bx, y0, bz, w.nx, 0f, w.nz, c);
        m.Vertex(bx, y1, bz, w.nx, 0f, w.nz, c); m.Vertex(ax, y1, az, w.nx, 0f, w.nz, c);
        m.uvs.Add(cu0); m.uvs.Add(cv0); m.uvs.Add(code); m.uvs.Add(cu1); m.uvs.Add(cv0); m.uvs.Add(code);
        m.uvs.Add(cu1); m.uvs.Add(cv1); m.uvs.Add(code); m.uvs.Add(cu0); m.uvs.Add(cv1); m.uvs.Add(code);
        if (m.ranks != null) for (int k = i; k < i + 4; k++) m.ranks[k] = measure;
        // (out of the wall is on the right of a to b, seen from above: a, d, c run clockwise from the outside)
        m.triangles.Add(i); m.triangles.Add(i + 2); m.triangles.Add(i + 1); m.triangles.Add(i); m.triangles.Add(i + 3); m.triangles.Add(i + 2);
    }

    // One outside wall of a house: its line, the way along it and out of it
    struct Wall
    {
        public HouseSeg sg;
        public float ux, uz, nx, nz, len;
    }

    // One flat face of a wall from a to b, from y0 to y1, set out d metres from the wall line, facing (nx, nz)
    static void WallQuad(TvMesh m, float ax, float az, float bx, float bz, float nx, float nz, float y0, float y1, TvColor c, float d = 0f)
    {
        ax += nx * d; az += nz * d; bx += nx * d; bz += nz * d;
        Face(m, ax, y0, az, bx, y0, bz, bx, y1, bz, ax, y1, az, nx, 0f, nz, c);
    }

    // A quad a b c d (in order round it) facing (nx, ny, nz)
    static void Face(TvMesh m, float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, float dx, float dy, float dz,
                     float nx, float ny, float nz, TvColor col)
    {
        float ex = bx - ax, ey = by - ay, ez = bz - az, fx = cx - ax, fy = cy - ay, fz = cz - az;
        float qx = ey * fz - ez * fy, qy = ez * fx - ex * fz, qz = ex * fy - ey * fx;
        bool flip = qx * nx + qy * ny + qz * nz < 0f;
        int a = m.Vertex(ax, ay, az, nx, ny, nz, col), b = m.Vertex(bx, by, bz, nx, ny, nz, col);
        int q = m.Vertex(cx, cy, cz, nx, ny, nz, col), d = m.Vertex(dx, dy, dz, nx, ny, nz, col);
        Paint(m, a);
        if (flip) { m.triangles.Add(a); m.triangles.Add(q); m.triangles.Add(b); m.triangles.Add(a); m.triangles.Add(d); m.triangles.Add(q); }
        else { m.triangles.Add(a); m.triangles.Add(b); m.triangles.Add(q); m.triangles.Add(a); m.triangles.Add(q); m.triangles.Add(d); }
    }

    static void Tri(TvMesh m, float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, float nx, float ny, float nz, TvColor col)
    {
        float ex = bx - ax, ey = by - ay, ez = bz - az, fx = cx - ax, fy = cy - ay, fz = cz - az;
        float qx = ey * fz - ez * fy, qy = ez * fx - ex * fz, qz = ex * fy - ey * fx;
        bool flip = qx * nx + qy * ny + qz * nz < 0f;
        int a = m.Vertex(ax, ay, az, nx, ny, nz, col), b = m.Vertex(bx, by, bz, nx, ny, nz, col), q = m.Vertex(cx, cy, cz, nx, ny, nz, col);
        Paint(m, a);
        if (flip) { m.triangles.Add(a); m.triangles.Add(q); m.triangles.Add(b); }
        else { m.triangles.Add(a); m.triangles.Add(b); m.triangles.Add(q); }
    }

    // A box on a wall: from u0 to u1 along it, y0 to y1 up, d0 to d1 out from it (front, top and the two ends)
    static void WallBox(TvMesh m, HouseSeg sg, float ux, float uz, float nx, float nz, float u0, float u1, float y0, float y1, float d0, float d1, TvColor c, bool topToo = true)
    {
        float ax = sg.ax + ux * u0, az = sg.az + uz * u0, bx = sg.ax + ux * u1, bz = sg.az + uz * u1;
        // Front
        Face(m, ax + nx * d1, y0, az + nz * d1, bx + nx * d1, y0, bz + nz * d1, bx + nx * d1, y1, bz + nz * d1, ax + nx * d1, y1, az + nz * d1, nx, 0f, nz, c);
        if (d1 - d0 < 0.015f) return;
        TvColor side = c.Shade(0.9f);
        // Top and bottom
        if (topToo) Face(m, ax + nx * d0, y1, az + nz * d0, bx + nx * d0, y1, bz + nz * d0, bx + nx * d1, y1, bz + nz * d1, ax + nx * d1, y1, az + nz * d1, 0f, 1f, 0f, c.Shade(1.04f));
        Face(m, ax + nx * d0, y0, az + nz * d0, bx + nx * d0, y0, bz + nz * d0, bx + nx * d1, y0, bz + nz * d1, ax + nx * d1, y0, az + nz * d1, 0f, -1f, 0f, side.Shade(0.8f));
        // Ends
        Face(m, ax + nx * d0, y0, az + nz * d0, ax + nx * d1, y0, az + nz * d1, ax + nx * d1, y1, az + nz * d1, ax + nx * d0, y1, az + nz * d0, -ux, 0f, -uz, side);
        Face(m, bx + nx * d0, y0, bz + nz * d0, bx + nx * d1, y0, bz + nz * d1, bx + nx * d1, y1, bz + nz * d1, bx + nx * d0, y1, bz + nz * d0, ux, 0f, uz, side);
    }

    // Paving ahead of a spot on a wall for at least this far (an awning must not reach over a garden or a wall)
    bool StreetAhead(HouseSeg sg, float u, float ux, float uz, float nx, float nz, float reach)
    {
        for (float s = 0.6f; s <= reach; s += 0.8f)
        {
            float x = sg.ax + ux * u + nx * s, z = sg.az + uz * u + nz * s;
            if (Base(CellAt(x, z)) != WorldCell.Paved) return false;
        }
        return true;
    }

    // ---- Roofs ----

    // The corners of a ring that turn (more than 10 degrees): the shape of the roof
    static List<(float x, float z)> Corners(List<HouseSeg> ring)
    {
        var pts = new List<(float x, float z)>();
        int n = ring.Count;
        for (int i = 0; i < n; i++)
        {
            HouseSeg a = ring[(i + n - 1) % n], b = ring[i];
            float ax = a.bx - a.ax, az = a.bz - a.az, bx = b.bx - b.ax, bz = b.bz - b.az;
            float la = (float)Math.Sqrt(ax * ax + az * az), lb = (float)Math.Sqrt(bx * bx + bz * bz);
            if (la < 1e-4f || lb < 1e-4f) continue;
            float cross = (ax * bz - az * bx) / (la * lb);
            float dot = (ax * bx + az * bz) / (la * lb);
            if (Math.Abs(cross) < 0.17f && dot > 0f) continue;   // straight on
            pts.Add((b.ax, b.az));
        }
        return pts;
    }

    // How much of the roof edge from a to b is against a neighbour (0..1)
    static float SharedShare(HouseOutline o, (float x, float z) a, (float x, float z) b)
    {
        float dx = b.x - a.x, dz = b.z - a.z, len2 = dx * dx + dz * dz;
        if (len2 < 1e-4f) return 0f;
        float shared = 0f, total = 0f;
        foreach (HouseSeg sg in o.rings[0])
        {
            float mx = (sg.ax + sg.bx) / 2f, mz = (sg.az + sg.bz) / 2f;
            float d = DistSeg(mx, mz, a.x, a.z, b.x, b.z, out _, out _);
            if (d > 0.3f) continue;
            float l = (float)Math.Sqrt((sg.bx - sg.ax) * (sg.bx - sg.ax) + (sg.bz - sg.az) * (sg.bz - sg.az));
            total += l;
            if (sg.other > 0) shared += l;
        }
        return total > 0f ? shared / total : 0f;
    }

    static bool PointIn(List<(float x, float z)> poly, float x, float z)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            if ((poly[i].z > z) != (poly[j].z > z) && x < (poly[j].x - poly[i].x) * (z - poly[i].z) / (poly[j].z - poly[i].z) + poly[i].x)
                inside = !inside;
        }
        return inside;
    }

    // Each hole joined to the outside by a slit from its point furthest right to the nearest corner of the outside
    static List<(float x, float z)> JoinHoles(List<(float x, float z)> outer, List<List<(float x, float z)>> holes)
    {
        var poly = new List<(float x, float z)>(outer);
        holes.Sort((a, b) => MaxX(b).CompareTo(MaxX(a)));
        foreach (var hole in holes)
        {
            if (hole.Count < 3) continue;
            int hi = 0;
            for (int i = 1; i < hole.Count; i++) if (hole[i].x > hole[hi].x) hi = i;
            int best = 0;
            float bd = float.MaxValue;
            for (int i = 0; i < poly.Count; i++)
            {
                float dx = poly[i].x - hole[hi].x, dz = poly[i].z - hole[hi].z, d = dx * dx + dz * dz;
                if (dx >= -0.01f && d < bd) { bd = d; best = i; }
            }
            if (bd == float.MaxValue)
                for (int i = 0; i < poly.Count; i++)
                {
                    float dx = poly[i].x - hole[hi].x, dz = poly[i].z - hole[hi].z, d = dx * dx + dz * dz;
                    if (d < bd) { bd = d; best = i; }
                }
            var joined = new List<(float x, float z)>(poly.Count + hole.Count + 2);
            for (int i = 0; i <= best; i++) joined.Add(poly[i]);
            for (int k = 0; k <= hole.Count; k++) joined.Add(hole[(hi + k) % hole.Count]);
            for (int i = best; i < poly.Count; i++) joined.Add(poly[i]);
            poly = joined;
        }
        return poly;
    }

    static float MaxX(List<(float x, float z)> p)
    {
        float m = float.MinValue;
        foreach (var q in p) m = Math.Max(m, q.x);
        return m;
    }

    // Triangles for a simple polygon turning left (ear clipping); gives up on what is left after many tries
    internal static List<((float x, float z) a, (float x, float z) b, (float x, float z) c)> EarClip(List<(float x, float z)> poly)
    {
        var result = new List<((float x, float z), (float x, float z), (float x, float z))>();
        var idx = new List<int>();
        for (int i = 0; i < poly.Count; i++) idx.Add(i);
        // Turning left (positive area) as the houses' outside rings do
        float area = 0f;
        for (int i = 0; i < poly.Count; i++) { var a = poly[i]; var b = poly[(i + 1) % poly.Count]; area += a.x * b.z - b.x * a.z; }
        if (area < 0f) idx.Reverse();
        int guard = 0;
        while (idx.Count > 3 && guard++ < 5000)
        {
            bool cut = false;
            for (int k = 0; k < idx.Count; k++)
            {
                var a = poly[idx[(k + idx.Count - 1) % idx.Count]]; var b = poly[idx[k]]; var c = poly[idx[(k + 1) % idx.Count]];
                float cross = (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
                if (cross <= 1e-5f) continue;
                bool empty = true;
                for (int q = 0; q < idx.Count && empty; q++)
                {
                    int v = idx[q];
                    if (v == idx[(k + idx.Count - 1) % idx.Count] || v == idx[k] || v == idx[(k + 1) % idx.Count]) continue;
                    var p = poly[v];
                    if ((p.x == a.x && p.z == a.z) || (p.x == b.x && p.z == b.z) || (p.x == c.x && p.z == c.z)) continue;
                    if (InTri(p, a, b, c)) empty = false;
                }
                if (!empty) continue;
                result.Add((a, b, c));
                idx.RemoveAt(k);
                cut = true;
                break;
            }
            if (!cut)
            {
                // No clean ear: the outline crosses itself somewhere, most often a notch of a few centimetres at a
                // corner where the map's outline and the cells meet. This stopped here and the rest of the roof was left
                // out (2027-01-01: a block of flats on Delsjön had walls and no roof, 2 of its 700 m2). The corner with
                // the smallest triangle goes instead, with its triangle where it turns the right way.
                int worst = -1;
                float least = float.MaxValue;
                for (int k = 0; k < idx.Count; k++)
                {
                    var a = poly[idx[(k + idx.Count - 1) % idx.Count]]; var b = poly[idx[k]]; var c = poly[idx[(k + 1) % idx.Count]];
                    float cross = Math.Abs((b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x));
                    if (cross < least) { least = cross; worst = k; }
                }
                {
                    var a = poly[idx[(worst + idx.Count - 1) % idx.Count]]; var b = poly[idx[worst]]; var c = poly[idx[(worst + 1) % idx.Count]];
                    if ((b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x) > 1e-5f) result.Add((a, b, c));
                }
                idx.RemoveAt(worst);
            }
        }
        if (idx.Count == 3) result.Add((poly[idx[0]], poly[idx[1]], poly[idx[2]]));
        return result;
    }

    static bool InTri((float x, float z) p, (float x, float z) a, (float x, float z) b, (float x, float z) c)
    {
        float d1 = (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);
        float d2 = (c.x - b.x) * (p.z - b.z) - (c.z - b.z) * (p.x - b.x);
        float d3 = (a.x - c.x) * (p.z - c.z) - (a.z - c.z) * (p.x - c.x);
        return d1 >= 0f && d2 >= 0f && d3 >= 0f;
    }
}
