using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using MapImport;
using Yard = TvPlots.Edge;

// The edges of the gardens in a sprint town (2026-11-23, Anders, after the sketches in
// /mnt/project-files/run-yourself/tomter-hus: "Jag tycker det ska exakt vara så här"). A garden (olive green on the
// map) is out of bounds; before, red and white tape ran round it along the zigzag of the 2 m cells. Now its edge
// towards a street, a path or a park is what a Swedish garden has there: a clipped hedge, a low hedge, a white or
// coloured picket fence (now and then between brick posts), a stone wall, garden blocks with a flower bed or gravel
// and shrubs behind, a row of big stones, a plank screen, a flower bed, or only an edging of stones round an open lawn.
//  - The edge runs straight along the map's own outline of the garden (TvGardens, maps built from 2026-11-23); on a
//    map built before, along the straightened borders of its cells (TvOutlines).
//  - The kind changes from garden to garden (a 20 m lattice of the map, the same in every piece); a garden by a big
//    house (a row of terraced houses, a block of flats) is mostly open lawn, low hedges and flower beds; a gap is
//    left now and then for the drive, with a mailbox beside it.
//  - Every 2 m stretch is built on the ground where it stands, its foot sloping with the ground, so it follows a slope.
// Since 2026-12-26 every house has its own garden (TvPlots): its edge is of one kind all round, and between two gardens
// runs a border of a kind they share. The lattice above is left for olive green no house has, forest maps and old maps.
// The runner stops at the edge: RunTerrain keeps them out of the garden by its outline.
public partial class TvWorldBuilder
{
    TvMesh yardMesh, yardNear, yardFar;
    TvMesh yardTo;          // the one of them being built into

    static readonly (Yard kind, int weight)[] VillaYards =
    {
        (Yard.Hedge, 22), (Yard.LowHedge, 8), (Yard.Picket, 12), (Yard.PicketColour, 5), (Yard.PicketBrick, 4), (Yard.Stone, 8),
        (Yard.BlocksBed, 10), (Yard.BlocksGravel, 6), (Yard.Boulders, 6), (Yard.Plank, 7), (Yard.Bed, 4), (Yard.Open, 8)
    };
    // By a row of terraced houses or a block of flats: mostly an open lawn (Anders: "om det är radhus så är det bättre
    // att ha gräsmatta")
    static readonly (Yard kind, int weight)[] RowYards = { (Yard.Open, 40), (Yard.LowHedge, 25), (Yard.Bed, 20), (Yard.Hedge, 10), (Yard.Plank, 5) };
    static readonly (Yard kind, int weight)[] OldYards = { (Yard.Stone, 40), (Yard.Open, 30), (Yard.Hedge, 15), (Yard.Bed, 15) };

    // The same in a sprint town, where a garden always has something towards the street (2026-12-30, Anders)
    static readonly (Yard kind, int weight)[] TownYardKinds =
        { (Yard.Hedge, 26), (Yard.LowHedge, 12), (Yard.Picket, 12), (Yard.PicketColour, 6), (Yard.PicketBrick, 5), (Yard.Stone, 12), (Yard.BlocksBed, 9), (Yard.Slats, 8), (Yard.Iron, 6) };
    static readonly (Yard kind, int weight)[] TownRowKinds = { (Yard.LowHedge, 38), (Yard.Hedge, 30), (Yard.Iron, 16), (Yard.Stone, 8), (Yard.Slats, 8) };
    static readonly (Yard kind, int weight)[] TownOldKinds = { (Yard.Stone, 60), (Yard.Hedge, 24), (Yard.Iron, 16) };

    static readonly TvColor HedgeA = TvColor.Hex("#4a6636"), HedgeB = TvColor.Hex("#5c7540"), HedgeTop = TvColor.Hex("#6d8649"),
        PicketWhite = TvColor.Hex("#f1efe8"), BrickPost = TvColor.Hex("#a5583f"), PillarCap = TvColor.Hex("#a7a39a"), StoneA = TvColor.Hex("#9b958c"), StoneB = TvColor.Hex("#7e7a72"),
        BlockA = TvColor.Hex("#a39a8c"), BlockB = TvColor.Hex("#8f877a"), Bark = TvColor.Hex("#4a382c"), YardGravel = TvColor.Hex("#857c6f"),
        PlankA = TvColor.Hex("#8a7a66"), PlankB = TvColor.Hex("#6e6152"), Edging = TvColor.Hex("#a8a59f");
    static readonly TvColor[] PicketColours = { TvColor.Hex("#7a352d"), TvColor.Hex("#3a4d42"), TvColor.Hex("#7d776c"), TvColor.Hex("#b5a47c") };
    static readonly TvColor[] HedgeGreens = { TvColor.Hex("#4a6636"), TvColor.Hex("#5c7540"), TvColor.Hex("#3f5b37"), TvColor.Hex("#6b7d3f"), TvColor.Hex("#556d4a"), TvColor.Hex("#6b4a3c") };
    static readonly TvColor[] SlatColours = { TvColor.Hex("#8b7658"), TvColor.Hex("#4a4b49"), TvColor.Hex("#a49a88"), TvColor.Hex("#6b5543") };
    static readonly TvColor[] YardFlowers =
        { TvColor.Hex("#a93040"), TvColor.Hex("#c8a63a"), TvColor.Hex("#dcd6d2"), TvColor.Hex("#7d4b8c"), TvColor.Hex("#c77a93"), TvColor.Hex("#c07a35") };

    const float YardUnit = 2f, YardLattice = 20f;

    // Small shapes of the garden edges, made once and shared by every piece
    static readonly ConcurrentDictionary<int, TvShape> yardShapes = new ConcurrentDictionary<int, TvShape>();

    // 0 lump on a hedge, 4 mailbox (the plants and stones: TvCityShapes.GardenPlant)
    static TvShape YardShape(int what, int look)
    {
        look = (look % 16 + 16) % 16;
        int key = what * 16 + look % 16;
        return yardShapes.GetOrAdd(key, _ =>
        {
            var r = new TvRandom(key * 31 + 7);
            var b = new TvShapeBuilder(r);
            switch (what)
            {
                case 0:
                    b.Blob(0.42f, 1.15f, 0.55f, 1f, 0f, 0f, 0f, 0.12f, 0, true, look % 2 == 0 ? HedgeB : HedgeA, HedgeTop, -0.2f, 0.25f);
                    break;
                case 4:
                    TvColor box = new[] { TvColor.Hex("#2c3e56"), TvColor.Hex("#a43a2e"), TvColor.Hex("#dedacf"), TvColor.Hex("#3b3f45") }[look % 4];
                    b.Box(-0.035f, -0.3f, -0.035f, 0.035f, 1.0f, 0.035f, look % 3 == 0 ? TvColor.Hex("#8a7a63") : TvColor.Hex("#3a3a3a"));
                    b.Box(-0.2f, 1.0f, -0.12f, 0.2f, 1.24f, 0.12f, box);
                    // a lid sloping to the front and reaching over it, a slot, a plate with a name, a holder for the newspaper
                    foreach (float up in new[] { 1f, -1f })
                    {
                        TvColor lid = box.Shade(up > 0f ? 1.15f : 0.7f);
                        b.Triangle(-0.22f, 1.32f, -0.13f, 0.22f, 1.32f, -0.13f, 0.22f, 1.235f, 0.15f, 0f, 1.27f - up * 5f, 0f, lid);
                        b.Triangle(-0.22f, 1.32f, -0.13f, 0.22f, 1.235f, 0.15f, -0.22f, 1.235f, 0.15f, 0f, 1.27f - up * 5f, 0f, lid);
                    }
                    b.Box(-0.2f, 1.24f, -0.12f, 0.2f, 1.30f, -0.09f, box);
                    b.Box(-0.13f, 1.18f, 0.118f, 0.13f, 1.195f, 0.123f, TvColor.Hex("#15171a"));
                    b.Box(-0.07f, 1.08f, 0.118f, 0.07f, 1.12f, 0.123f, TvColor.Hex("#c9b36a"));
                    b.Limb(-0.17f, 0.95f, -0.1f, -0.17f, 0.95f, 0.14f, 0.05f, 0.05f, 7, TvColor.Hex("#2b2d30"));
                    break;
            }
            return b.Done();
        });
    }

    void TownYards()
    {
        if (input.town == null || layer == null) return;
        EnsureTownMeshes();
        TvGardens gardens = input.town.gardens;
        const float Pad = 24f;
        var lines = new List<float[]>();   // in the piece's metres, the garden on the left
        if (gardens != null)
        {
            foreach (float[] ring in gardens.Outlines(cE - R - Pad, cN - R - Pad, cE + R + Pad, cN + R + Pad, WorldAreaKind.Garden))
            {
                var local = new float[ring.Length];
                for (int i = 0; i + 1 < ring.Length; i += 2)
                {
                    local[i] = (float)(ring[i] - input.centerE);
                    local[i + 1] = (float)(ring[i + 1] - input.centerN);
                }
                lines.Add(local);
            }
        }
        else
        {
            // A map built before 2026-11-23: the borders of its garden cells, straightened
            int i0 = (int)Math.Floor((input.centerE - R - Pad - layer.minE) / layer.cell), i1 = (int)Math.Floor((input.centerE + R + Pad - layer.minE) / layer.cell);
            int j0 = (int)Math.Floor((input.centerN - R - Pad - layer.minN) / layer.cell), j1 = (int)Math.Floor((input.centerN + R + Pad - layer.minN) / layer.cell);
            bool Plot(int i, int j) => (layer.cells[j * layer.cols + i] & WorldCell.BaseMask) == WorldCell.Plot;
            bool Open(int i, int j)
            {
                int b = layer.cells[j * layer.cols + i] & WorldCell.BaseMask;
                return b != WorldCell.Plot && b != WorldCell.Building && b != WorldCell.Water && b != WorldCell.Impassable;
            }
            foreach (var line in TvOutlines.CellBorders(layer, i0, j0, i1, j1, Plot, Open))
            {
                if (line.Count < 2) continue;
                var local = new float[line.Count * 2];
                for (int k = 0; k < line.Count; k++)
                {
                    local[2 * k] = (float)(line[k].e - input.centerE);
                    local[2 * k + 1] = (float)(line[k].n - input.centerN);
                }
                // Turn it so the garden is on its left
                float ax = local[0], az = local[1], bx = local[2], bz = local[3];
                float l = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (l > 1e-3f)
                {
                    float mx = (ax + bx) / 2f - (bz - az) / l * 1.0f, mz = (az + bz) / 2f + (bx - ax) / l * 1.0f;
                    if (Base(CellAt(mx, mz)) != WorldCell.Plot) Array.Reverse(local, 0, local.Length);
                    // Reversing a list of (x, z) pairs swaps x and z within each pair: swap them back
                    if (Base(CellAt(mx, mz)) != WorldCell.Plot)
                        for (int k = 0; k + 1 < local.Length; k += 2) { float t = local[k]; local[k] = local[k + 1]; local[k + 1] = t; }
                }
                lines.Add(local);
            }
        }
        var context = new Dictionary<long, bool>();
        foreach (float[] line in lines) YardLine(line, gardens, context);
        StreetSides(gardens, context);
        PlotBorders();
        PlotPaths();
        Patios();
    }

    // Whose garden is whose (null: a forest map, or one without outlines)
    TvPlots Plots => suburbPass || input.town == null ? null : TvPlots.For(layer, input.town.gardens, Old);

    // The borders between neighbours' gardens
    void PlotBorders()
    {
        TvPlots plots = Plots;
        if (plots == null) return;
        foreach (TvPlots.Border border in plots.borders)
        {
            float[] xy = border.xy;
            for (int q = 0; q + 3 < xy.Length; q += 2)
            {
                float ax = (float)(xy[q] - input.centerE), az = (float)(xy[q + 1] - input.centerN), bx = (float)(xy[q + 2] - input.centerE), bz = (float)(xy[q + 3] - input.centerN);
                if (Math.Min(ax, bx) > R + 3f || Math.Max(ax, bx) < -R - 3f || Math.Min(az, bz) > R + 3f || Math.Max(az, bz) < -R - 3f) continue;
                float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.2f) continue;
                float ux = dx / len, uz = dz / len;
                int units = Math.Max(1, (int)Math.Round(len / YardUnit));
                float step = len / units;
                for (int u = 0; u < units; u++)
                {
                    float s0 = u * step, s1 = s0 + step, mx = ax + ux * (s0 + s1) / 2f, mz = az + uz * (s0 + s1) / 2f;
                    if (!Inside(mx, mz, 0f)) continue;
                    // Not across a street, the water, stairs or a bridge, and not beside a wall or fence the map has there already
                    if (ByWater(ax + ux * s0, az + uz * s0) || ByWater(ax + ux * s1, az + uz * s1) || OnPathLine(mx, mz, 0.6f) || NearWallLine(mx, mz, 0.8f)) continue;
                    if (InsideCanopy(mx, mz) || CanopyCell(mx, mz) || OnSunkWay(mx, mz, 0.6f) || TownLineDist(mx, mz, 1) < 2.5f || TownLineDist(mx, mz, 2) < 2.5f || StairDist(mx, mz) < 1f) continue;
                    YardStretch(border.style.kind, border.style.look, ax + ux * s0, az + uz * s0, ax + ux * s1, az + uz * s1, ux, uz, -uz, ux, step, true);
                    foreach (float s in new[] { 1f, -1f })
                    {
                        TvPlots.Plot plot = plots.At(input.centerE + mx - uz * s * 1.2f, input.centerN + mz + ux * s * 1.2f);
                        if (plot != null && plot.planting > 0 && plot.sideBeds)
                            PlantBed(plot, ax + ux * s0, az + uz * s0, ax + ux * s1, az + uz * s1, ux, uz, -uz * s, ux * s, step, YardThick(border.style.kind, true));
                    }
                }
            }
        }
    }

    // Each garden's own path from the street to the house: gravel, slabs, bricks or paving stones, lying as the lawn lies
    // (in winter under the snow). A drive is as wide as a car: gravel, paving stones, or two tracks of slabs in the grass
    void PlotPaths()
    {
        if (gardenPaths == null) return;
        foreach (var (c, w, look) in gardenPaths)
        {
            float dx = c[2] - c[0], dz = c[3] - c[1], len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.5f) continue;
            float ux = dx / len, uz = dz / len;
            bool drive = w > 2.2f;
            if (drive) DriveCar(c[2] - ux * 2.75f, c[3] - uz * 2.75f, ux, uz, look);
            if (input.snow) continue;
            int kind = Old ? 3 : drive ? (look % 5 < 2 ? 0 : look % 5 < 4 ? 3 : 1) : look % 4;
            if (drive && kind == 1)
            {
                PathBand(c, ux, uz, len, 0.72f, 0.55f, kind, look);
                PathBand(c, ux, uz, len, -0.72f, 0.55f, kind, look + 3);
                continue;
            }
            PathBand(c, ux, uz, len, 0f, w, kind, look);
            // Gravel lies between edging stones
            if (kind != 0 && !(drive && kind == 3)) continue;
            yardTo = yardNear;
            for (float s = 0f; s < len - 0.3f; s += 1f)
                foreach (float side in new[] { 1f, -1f })
                {
                    float e = Math.Min(len, s + 1f), off = side * (w / 2f + 0.03f), ax = c[0] + ux * s - uz * off, az = c[1] + uz * s + ux * off, bx = c[0] + ux * e - uz * off, bz = c[1] + uz * e + ux * off;
                    if (Inside((ax + bx) / 2f, (az + bz) / 2f, 0f)) YardBox(ax, az, bx, bz, 0.08f, -0.1f, 0.17f, Edging, Edging.Shade(1.06f));
                }
            yardTo = yardMesh;
        }
    }

    // One band of a path, off metres to the left of its middle
    void PathBand(float[] c, float ux, float uz, float len, float off, float w, int kind, int look)
    {
        // Stepping slabs lie one by one; the others are one band, a corner every half metre
        float each = kind == 1 ? 0.62f : 0.5f, gap = kind == 1 ? 0.07f : 0f;
        int n = Math.Max(1, (int)Math.Round(len / each)), across = Math.Max(2, (int)Math.Ceiling(w / 0.7f));
        each = len / n;
        TvColor col = kind == 0 ? YardGravel : kind == 1 ? TvColor.Hex("#b9b5ac") : kind == 2 ? BrickPost.Shade(1.1f) : WallStone;
        if (kind != 0) PaintOn(kind == 1 ? TvTownAtlas.Granite : kind == 2 ? TvTownAtlas.Brick : TvTownAtlas.Setts);
        const float Up = 0.045f;
        for (int i = 0; i < n; i++)
        {
            float s0 = i * each + gap, s1 = (i + 1) * each, m = (s0 + s1) / 2f;
            if (!Inside(c[0] + ux * m - uz * off, c[1] + uz * m + ux * off, 0f)) continue;
            TvColor shade = kind == 1 ? col.Shade(0.92f + 0.14f * TvRandom.Hash(look + i, i * 7)) : col;
            // (several faces across, as the lawn bends)
            for (int q = 0; q < across; q++)
            {
                float f = off + w * ((float)q / across - 0.5f), e = off + w * ((q + 1f) / across - 0.5f);
                float ax = c[0] + ux * s0, az = c[1] + uz * s0, bx = c[0] + ux * s1, bz = c[1] + uz * s1;
                float x0 = ax - uz * f, z0 = az + ux * f, x1 = bx - uz * f, z1 = bz + ux * f, x2 = bx - uz * e, z2 = bz + ux * e, x3 = ax - uz * e, z3 = az + ux * e;
                Face(yardMesh, x0, H(x0, z0) + Up, z0, x1, H(x1, z1) + Up, z1, x2, H(x2, z2) + Up, z2, x3, H(x3, z3) + Up, z3, 0f, 1f, 0f, shade);
            }
        }
        PaintOff();
    }

    // The family's car at the inner end of the drive, when it is at home and the drive is level enough
    void DriveCar(float x, float z, float ux, float uz, int look)
    {
        if (look % 10 >= 6 || !Inside(x, z, 0f)) return;
        float low = float.MaxValue, high = float.MinValue;
        for (int k = 0; k < 4; k++)
        {
            float a = k < 2 ? 1.5f : -1.5f, b = k % 2 == 0 ? 0.75f : -0.75f, y = H(x + ux * a - uz * b, z + uz * a + ux * b);
            low = Math.Min(low, y); high = Math.Max(high, y);
        }
        if (high - low > 0.2f) return;
        // (driven in, or backed in)
        float way = look % 3 == 0 ? -1f : 1f;
        TownThing(Shape(Thing.Car, look / 7 % 24, input.town.style), x, (low + high) / 2f + 0.045f, z, 1f, 1f, 1f, (float)Math.Atan2(-uz * way, ux * way));
        Mark(x, z, 2.4f, 9);
    }

    // On a garden's terrace, or within gap of it
    bool OnPatio(float x, float z, float gap)
    {
        TownLines();
        if (gardenPatios == null) return false;
        foreach (TvPlots.Patio t in gardenPatios)
            if (TvPlots.OnPatio(t, input.centerE + x, input.centerN + z, gap)) return true;
        return false;
    }

    // The terraces: a deck of boards, level, with a skirt down to the lawn, or slabs lying as the lawn lies; on it a table or
    // sun beds, a grill and pots of flowers
    void Patios()
    {
        if (gardenPatios == null) return;
        foreach (TvPlots.Patio t in gardenPatios)
        {
            float x = (float)(t.e - input.centerE), z = (float)(t.n - input.centerN), ux = t.ue, uz = t.un, ax = -uz, az = ux;    // out from the wall; along it
            float half = t.wide / 2f, mx = x + ux * t.deep / 2f, mz = z + uz * t.deep / 2f;
            if (!Inside(mx, mz, 0f)) continue;
            (float x, float z) At(float s, float o) => (x + ax * s + ux * o, z + az * s + uz * o);
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i <= 4; i++)
                for (int j = 0; j <= 4; j++)
                {
                    var (px, pz) = At(-half + t.wide * i / 4f, 0.05f + (t.deep - 0.05f) * j / 4f);
                    float y = H(px, pz);
                    low = Math.Min(low, y); high = Math.Max(high, y);
                }
            if (high - low > 1.1f || BuiltKeepOut(mx, mz, half) || NearWallLine(mx, mz, 1f) || OnStreetLine(mx, mz, half)) continue;
            // (boards where the ground falls away: slabs would lean)
            bool deck = !Old && (t.look % 2 == 0 || high - low > 0.3f);
            float floor = high + 0.12f;
            float Ground(float s, float o) { var (px, pz) = At(s, o); return deck ? floor : H(px, pz) + 0.05f; }
            if (deck)
            {
                TvColor wood = t.look % 3 == 0 ? TvColor.Hex("#a08a6c") : t.look % 3 == 1 ? TvColor.Hex("#8f8b82") : TvColor.Hex("#7a6350");
                var (c0x, c0z) = At(-half, 0.02f); var (c1x, c1z) = At(half, 0.02f); var (c2x, c2z) = At(half, t.deep); var (c3x, c3z) = At(-half, t.deep);
                float foot = low - 0.15f;
                PaintOn(TvTownAtlas.Planks);
                Face(yardMesh, c0x, floor, c0z, c1x, floor, c1z, c2x, floor, c2z, c3x, floor, c3z, 0f, 1f, 0f, wood);
                Face(yardMesh, c3x, foot, c3z, c2x, foot, c2z, c2x, floor, c2z, c3x, floor, c3z, ux, 0f, uz, wood.Shade(0.82f));
                Face(yardMesh, c1x, foot, c1z, c2x, foot, c2z, c2x, floor, c2z, c1x, floor, c1z, ax, 0f, az, wood.Shade(0.82f));
                Face(yardMesh, c0x, foot, c0z, c3x, foot, c3z, c3x, floor, c3z, c0x, floor, c0z, -ax, 0f, -az, wood.Shade(0.82f));
                PaintOff();
                // A step down where the lawn lies lower, a railing where it lies much lower
                var (sx, sz) = At(0f, t.deep + 0.18f);
                float down = floor - H(sx, sz);
                if (down > 0.28f)
                    YardBoxLevel(sx - ax * 0.6f, sz - az * 0.6f, sx + ax * 0.6f, sz + az * 0.6f, 0.34f, H(sx, sz) - 0.2f, floor - down * 0.5f, wood.Shade(0.8f), wood);
                if (high - low > 0.55f)
                {
                    yardTo = yardNear;
                    foreach (float s in new[] { -half + 0.05f, half - 0.05f })
                    {
                        var (p0x, p0z) = At(s, 0.1f); var (p1x, p1z) = At(s, t.deep - 0.05f);
                        foreach (float y in new[] { 0.45f, 0.85f }) YardBoxLevel(p0x, p0z, p1x, p1z, 0.05f, floor + y, floor + y + 0.07f, PicketWhite, PicketWhite);
                        for (int q = 0; q <= 3; q++) { var (qx, qz) = At(s, 0.1f + (t.deep - 0.15f) * q / 3f); YardBoxLevel(qx - ux * 0.035f, qz - uz * 0.035f, qx + ux * 0.035f, qz + uz * 0.035f, 0.07f, floor, floor + 0.95f, PicketWhite, PicketWhite); }
                    }
                    yardTo = yardMesh;
                }
            }
            else if (!input.snow)
            {
                int tile = Old ? TvTownAtlas.Setts : t.look % 3 == 0 ? TvTownAtlas.Brick : t.look % 3 == 1 ? TvTownAtlas.Slabs : TvTownAtlas.Granite;
                TvColor col = tile == TvTownAtlas.Brick ? BrickPost.Shade(1.1f) : WallStone;
                int ni = Math.Max(2, (int)Math.Ceiling(t.wide / 0.8f)), nj = Math.Max(2, (int)Math.Ceiling(t.deep / 0.8f));
                PaintOn(tile);
                for (int i = 0; i < ni; i++)
                    for (int j = 0; j < nj; j++)
                    {
                        float s0 = -half + t.wide * i / ni, s1 = -half + t.wide * (i + 1) / ni, o0 = 0.02f + (t.deep - 0.02f) * j / nj, o1 = 0.02f + (t.deep - 0.02f) * (j + 1) / nj;
                        var (p0x, p0z) = At(s0, o0); var (p1x, p1z) = At(s1, o0); var (p2x, p2z) = At(s1, o1); var (p3x, p3z) = At(s0, o1);
                        Face(yardMesh, p0x, Ground(s0, o0), p0z, p1x, Ground(s1, o0), p1z, p2x, Ground(s1, o1), p2z, p3x, Ground(s0, o1), p3z, 0f, 1f, 0f, col);
                    }
                PaintOff();
            }
            Mark(mx, mz, Math.Max(half, t.deep / 2f), 9);

            // What stands on it. (turned: a shape's own z away from the wall)
            float yaw = (float)Math.Atan2(ux, uz);
            void Put(TvShape shape, float s, float o, float turn) { var (px, pz) = At(s, o); TownThing(shape, px, Ground(s, o), pz, 1f, 1f, 1f, yaw + turn); }
            var style = input.town.style;
            bool beds = !Old && !input.snow && t.look % 5 == 0 && t.wide > 3.7f;
            float side = t.look % 4 < 2 ? 1f : -1f;
            if (high - low < 0.35f || deck)
            {
                if (beds) Put(GardenShape(TvCityShapes.Garden.Loungers, t.look % 8), 0f, t.deep * 0.5f, 0f);
                else Put(GardenShape(TvCityShapes.Garden.Table, t.look / 3 % 8), t.wide > 4f ? -side * 0.35f : 0f, t.deep * 0.5f, 0f);
                if (!Old && t.wide > 4f) Put(GardenShape(TvCityShapes.Garden.Grill, t.look / 5 % 8), side * (half - 0.45f), t.deep - 0.5f, side > 0f ? (float)Math.PI : 0f);
            }
            if (!input.snow)
            {
                Put(Shape(Thing.Pots, t.look % 6, style), -side * (half - 0.35f), 0.4f, 0.4f);
                if (t.look % 3 != 1) Put(Shape(Thing.Pots, (t.look + 3) % 6, style), side * (half - 0.4f), 0.4f, 2.6f);
                if (t.look % 4 == 1) Put(Shape(Thing.Pots, (t.look + 1) % 6, style), -side * (half - 0.35f), t.deep - 0.4f, 1.4f);
            }
        }
    }

    // As YardBox, but level, from y0 to y1
    void YardBoxLevel(float ax, float az, float bx, float bz, float w, float y0, float y1, TvColor col, TvColor top)
    {
        float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-3f) return;
        float ux = dx / len, uz = dz / len, nx = -uz * w / 2f, nz = ux * w / 2f;
        Face(yardTo, ax + nx, y0, az + nz, bx + nx, y0, bz + nz, bx + nx, y1, bz + nz, ax + nx, y1, az + nz, -uz, 0f, ux, col);
        Face(yardTo, ax - nx, y0, az - nz, bx - nx, y0, bz - nz, bx - nx, y1, bz - nz, ax - nx, y1, az - nz, uz, 0f, -ux, col.Shade(0.9f));
        Face(yardTo, ax + nx, y1, az + nz, bx + nx, y1, bz + nz, bx - nx, y1, bz - nz, ax - nx, y1, az - nz, 0f, 1f, 0f, top);
        Face(yardTo, ax + nx, y0, az + nz, ax - nx, y0, az - nz, ax - nx, y1, az - nz, ax + nx, y1, az + nz, -ux, 0f, -uz, col);
        Face(yardTo, bx + nx, y0, bz + nz, bx - nx, y0, bz - nz, bx - nx, y1, bz - nz, bx + nx, y1, bz + nz, ux, 0f, uz, col);
    }

    // A stretch of flower bed inside a hedge, fence or wall whose line runs from a to b, the garden towards (lx, lz): earth,
    // and the garden's own sort of plants. thick: how far in the hedge or fence reaches
    void PlantBed(TvPlots.Plot plot, float ax, float az, float bx, float bz, float ux, float uz, float lx, float lz, float len, float thick)
    {
        if (len < 0.9f) return;
        float mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
        // (some metres of bed, then some of lawn)
        if (TvRandom.Noise((mx + ox) * 0.11f + plot.front.look, (mz + oz) * 0.11f) < 0.42f) return;
        const float Wide = 0.95f;
        float off = thick + Wide / 2f, cx = mx + lx * off, cz = mz + lz * off;
        TvGardens gardens = input.town.gardens;
        for (int k = -1; k <= 1; k++)
        {
            float px = cx + ux * len * 0.5f * k, pz = cz + uz * len * 0.5f * k, qx = px + lx * 0.7f, qz = pz + lz * 0.7f;
            if (!gardens.Inside(input.centerE + qx, input.centerN + qz, WorldAreaKind.Garden) || YardHouse(qx, qz, 0.4f) || OnPathLine(px, pz, 0.6f) || OnPatio(px, pz, 0.6f) || ByWater(qx, qz)) return;
        }
        if (NearWallLine(cx, cz, 0.6f) || BuiltKeepOut(cx, cz, 0.8f)) return;
        float ex = ux * len / 2f, ez = uz * len / 2f, ya = H(cx - ex, cz - ez), yb = H(cx + ex, cz + ez), slope = Math.Abs(yb - ya) / len;
        if (slope > 0.3f || Math.Abs(H(cx + lx * 0.5f, cz + lz * 0.5f) - H(cx - lx * 0.5f, cz - lz * 0.5f)) > 0.35f) return;
        BedPatch(cx - ex, cz - ez, cx + ex, cz + ez, Wide, 0.03f, Bark);
        ForNear(cx - ex, cz - ez, cx + ex, cz + ez, 1.5f, (k, d, qx, qz) => { clear[k] = Math.Min(clear[k], d - 0.5f); trod[k] = Math.Min(trod[k], d - 0.5f); });
        if (input.snow)
        {
            // Shrubs and roses stand bare, the perennials are under the snow
            if (plot.planting > 1) YardThing(1, plot.front.look + (int)Math.Floor(mx + ox), cx, H(cx, cz), cz, 0.95f, mx);
            return;
        }
        // (on a slope two short ones, each on its own ground)
        int parts = slope * len > 0.14f ? 2 : 1, look = plot.front.look % 6 * 3 + (int)(TvRandom.Hash((int)Math.Floor((mx + ox) * 2f), (int)Math.Floor((mz + oz) * 2f)) * 2.99f);
        TvShape shape = gardenShapes.GetOrAdd(12288 + plot.planting * 32 + look, k => TvCityShapes.BorderPlants(k * 17 + 3, (k - 12288) / 32, k % 32 / 3));
        // On Low the plainer plants everywhere
        if (input.quality < 1 && shape.far != null) shape = shape.far;
        for (int k = 0; k < parts; k++)
        {
            float t = (k + 0.5f) / parts - 0.5f, px = cx + ux * len * t, pz = cz + uz * len * t;
            TownThing(shape, px, H(px, pz) + 0.05f, pz, len / 2f / parts, 1f, 1f, (float)Math.Atan2(lx, lz));
        }
    }

    // How far into the garden an edge of this kind reaches, from the outline
    static float YardThick(Yard kind, bool between)
    {
        float w = kind == Yard.Hedge ? 0.95f : kind == Yard.LowHedge ? 0.65f : kind == Yard.Stone ? 0.58f : 0.26f;
        return between ? w / 2f + 0.03f : w;
    }

    // Ground a runner may be on (a street, a path, a lawn of a park), not a garden, a house or water
    bool YardFacing(float x, float z, TvGardens gardens)
    {
        int b = Base(CellAt(x, z));
        if (b == WorldCell.Building || b == WorldCell.Water || b == WorldCell.Impassable) return false;
        if (gardens != null)
        {
            if (gardens.Inside(input.centerE + x, input.centerN + z)) return false;
            return true;
        }
        return b != WorldCell.Plot;
    }

    // Inside the water's edge or on its brink, by the nearest corner of the ground
    bool ByWater(float x, float z)
    {
        if (wLvl == null) return false;
        int i = Math.Max(0, Math.Min(N - 1, (int)Math.Round(x + R))), j = Math.Max(0, Math.Min(N - 1, (int)Math.Round(z + R)));
        return wLvl[j * N + i] > -0.8f;
    }

    // On a street or path drawn as a line, or on a garden's own, or within gap of it
    bool OnPathLine(float x, float z, float gap) => OnStreetLine(x, z, gap) || OnGardenPath(x, z, gap);

    // On a garden's own path, or within gap of it
    bool OnGardenPath(float x, float z, float gap)
    {
        if (gardenPaths == null) return false;
        foreach (var (c, w, _) in gardenPaths)
            if (DistSeg(x, z, c[0], c[1], c[2], c[3], out _, out _) < w / 2f + gap) return true;
        return false;
    }

    // Inside a house, or within gap of its wall: by the map's own outlines, else by the 2 m cells (those of a house reach over
    // the lawn beside it, and a fence stopped a metre or two short of it)
    TvMapHouses yardHouses;
    bool YardHouse(float x, float z, float gap)
    {
        if (suburbPass || input.town == null) return Base(CellAt(x, z)) == WorldCell.Building;
        if (yardHouses == null && (yardHouses = TvMapHouses.For(layer)) == null) return Base(CellAt(x, z)) == WorldCell.Building;
        double e = input.centerE + x, n = input.centerN + z;
        if (yardHouses.At(e, n) >= 0) return true;
        if (gap <= 0f || Base(CellAt(x, z)) != WorldCell.Building && Base(CellAt(x + 1f, z)) != WorldCell.Building && Base(CellAt(x - 1f, z)) != WorldCell.Building
            && Base(CellAt(x, z + 1f)) != WorldCell.Building && Base(CellAt(x, z - 1f)) != WorldCell.Building) return false;
        int near = yardHouses.Label(e, n, 2.5f);
        return near >= 0 && yardHouses.EdgeDist(near, e, n, gap) < gap;
    }

    // On a street or path drawn as a line (not a garden's own path)
    bool OnStreetLine(float x, float z, float gap)
    {
        TownLines();
        foreach (var (c, w, _) in townPaths)
        {
            float reach = w / 2f + gap;
            for (int q = 0; q + 3 < c.Length; q += 2)
                if (DistSeg(x, z, c[q], c[q + 1], c[q + 2], c[q + 3], out _, out _) < reach) return true;
        }
        return false;
    }

    // One outline, straight by straight
    void YardLine(float[] p, TvGardens gardens, Dictionary<long, bool> context)
    {
        int n = p.Length / 2;
        // (a curve drawn with a point every hand's breadth had no fence at all: its straights are at least half a metre)
        float ax = p[0], az = p[1];
        for (int k = 1; k < n; k++)
        {
            float bx = p[2 * k], bz = p[2 * k + 1], dx = bx - ax, dz = bz - az;
            if (dx * dx + dz * dz < 0.36f && k < n - 1) continue;
            YardRun(ax, az, bx, bz, gardens, context, false);
            ax = bx; az = bz;
        }
    }

    // Where the map has a street or a yard drawn on top of the olive green, the garden's own outline lies hidden under it:
    // the edge of the paving is the garden's edge there (2026-12-30: a street through gardens had no fence at all)
    void StreetSides(TvGardens gardens, Dictionary<long, bool> context)
    {
        if (gardens == null || suburbPass || Plots == null) return;
        TownLines();
        void Both(float ax, float az, float bx, float bz)
        {
            YardRun(ax, az, bx, bz, gardens, context, true);
            YardRun(bx, bz, ax, az, gardens, context, true);
        }
        foreach (float[] c in townEdges)
        {
            float ax = c[0], az = c[1];
            for (int q = 2; q + 1 < c.Length; q += 2)
            {
                float dx = c[q] - ax, dz = c[q + 1] - az;
                if (dx * dx + dz * dz < 0.36f && q + 3 < c.Length) continue;
                Both(ax, az, c[q], c[q + 1]);
                ax = c[q]; az = c[q + 1];
            }
        }
        foreach (var (c, w, paved) in townPaths)
        {
            float half = Math.Max(0.6f, w / 2f) + 0.06f;
            for (int q = 0; q + 3 < c.Length; q += 2)
            {
                float dx = c[q + 2] - c[q], dz = c[q + 3] - c[q + 1], len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.3f) continue;
                float nx = -dz / len * half, nz = dx / len * half;
                YardRun(c[q] + nx, c[q + 1] + nz, c[q + 2] + nx, c[q + 3] + nz, gardens, context, true);
                YardRun(c[q + 2] - nx, c[q + 3] - nz, c[q] - nx, c[q + 1] - nz, gardens, context, true);
            }
        }
    }

    // One straight of a garden's edge, the garden on its left: 2 m at a time from its start, each stretch built by the piece
    // its middle is in, with a gate where a garden's own path or drive comes out.
    // side: not the outline itself but the side of a street that lies over the garden
    void YardRun(float ax, float az, float bx, float bz, TvGardens gardens, Dictionary<long, bool> context, bool side)
    {
        float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
        if (len < 0.15f || Math.Max(ax, bx) < -R - 3f || Math.Min(ax, bx) > R + 3f || Math.Max(az, bz) < -R - 3f || Math.Min(az, bz) > R + 3f) return;
        TvPlots plots = Plots;
        float ux = dx / len, uz = dz / len, lx = -uz, lz = ux;   // along; to the left (into the garden)

        // Whether the edge is one here: open ground on its right, the garden on its left, nothing in the way
        bool Edge(float s)
        {
            float x = ax + ux * s, z = az + uz * s;
            // Only where the garden meets open ground, and not along a house's wall
            if (YardHouse(x - lx * 0.7f, z - lz * 0.7f, 0f) || !side && !YardFacing(x - lx * 1.2f, z - lz * 1.2f, gardens)) return false;
            if (side)
            {
                double oe = input.centerE + x - lx * 0.6f, on = input.centerN + z - lz * 0.6f;
                if (!gardens.Drawn(oe, on) || gardens.Inside(oe, on) && !OnStreetLine(x - lx * 0.6f, z - lz * 0.6f, 0f)) return false;
            }
            // (nor where the garden is hidden under a street or a yard: its outline there is no edge)
            if (gardens != null && !gardens.Inside(input.centerE + x + lx * 0.6f, input.centerN + z + lz * 0.6f, WorldAreaKind.Garden)) return false;
            if (YardHouse(x + lx * 0.3f, z + lz * 0.3f, 0.3f)) return false;
            if (suburbPass ? TownKeepOut(x, z, 0.6f) : BuiltKeepOut(x, z, 0.4f)) return false;
            // Nor out in the water, where a lake lies over the garden's corner (2026-12-24, Tranås 1654,2624: two metres of
            // white fence alone in the pond)
            if (ByWater(x, z) || ByWater(x + lx * 0.5f, z + lz * 0.5f)) return false;
            // Nor across a street or path that goes on over the garden (2026-12-23, Ängaryd: a flower bed across one)
            if (OnStreetLine(x, z, side ? -0.05f : 0.05f)) return false;
            // Where the map has a wall, a fence or a hedge of its own along the garden, that is its edge
            if (plots != null && NearWallLine(x, z, 0.5f)) return false;
            return !suburbPass || ClearAt(x, z) >= 0.4f && input.suburbs.Has(input.centerE + x, input.centerN + z);
        }

        // A stretch, or as much of it as there is room for
        void Lay(float s0, float s1)
        {
            float l = s1 - s0, m = (s0 + s1) / 2f, end = Math.Min(0.2f, l * 0.25f);
            bool a = Edge(s0 + end), b = Edge(m), c = Edge(s1 - end);
            if (a && b && c)
            {
                YardUnitAt(ax + ux * s0, az + uz * s0, ax + ux * s1, az + uz * s1, ux, uz, lx, lz, l, context);
                return;
            }
            if (!a && !b && !c || l < 0.7f) return;
            Lay(s0, m);
            Lay(m, s1);
        }

        void Part(float s0, float s1)
        {
            if (s1 - s0 < 0.12f) return;
            int units = Math.Max(1, (int)Math.Round((s1 - s0) / YardUnit));
            float step = (s1 - s0) / units;
            for (int u = 0; u < units; u++)
            {
                float m = s0 + (u + 0.5f) * step;
                if (Inside(ax + ux * m, az + uz * m, 0f)) Lay(s0 + u * step, s0 + (u + 1) * step);
            }
        }

        // The openings for the gardens' paths and drives, each with its gate
        List<(float s0, float s1)> cuts = null;
        if (gardenPaths != null)
            foreach (var (c, w, look) in gardenPaths)
            {
                float ex = c[2] - c[0], ez = c[3] - c[1], el = (float)Math.Sqrt(ex * ex + ez * ez);
                ex /= el; ez /= el;
                float cross = ux * ez - uz * ex;                // how squarely the path comes out (1: straight across)
                if (cross < 0.35f) continue;
                float ox2 = c[0] - ax, oz2 = c[1] - az, s = (ox2 * ez - oz2 * ex) / cross, t = (ox2 * uz - oz2 * ux) / cross;
                if (t < -1.6f || t > 1.6f) continue;
                float half = (w / 2f + 0.1f) / cross;
                if (s + half < 0f || s - half > len) continue;
                (cuts ?? (cuts = new List<(float, float)>())).Add((s - half, s + half));
                float gx = ax + ux * s, gz = az + uz * s;
                if (s >= 0f && s <= len && Inside(gx, gz, 0f) && Edge(s)) GardenGate(gx, gz, ux, uz, lx, lz, 2f * half, look);
            }
        if (cuts == null) { Part(0f, len); return; }
        cuts.Sort((x, y) => x.s0.CompareTo(y.s0));
        float from = 0f;
        foreach (var (s0, s1) in cuts)
        {
            Part(from, Math.Min(len, s0));
            from = Math.Max(from, s1);
        }
        Part(from, len);
    }

    // The kind of edge of the garden round a place: from the 20 m lattice square it is in
    Yard YardKindAt(float x, float z, float lx, float lz, Dictionary<long, bool> context, out int look, out bool gapHere)
    {
        int gi = (int)Math.Floor((x + ox) / YardLattice), gj = (int)Math.Floor((z + oz) / YardLattice);
        float h = TvRandom.Hash(gi * 3 + 7001, gj * 5 - 3001), h2 = TvRandom.Hash(gi - 811, gj + 4243);
        look = (int)(h2 * 997f);
        // A drive into the garden: near the lattice line, now and then, where a street is in front
        float fx = (x + ox) / YardLattice - gi, fz = (z + oz) / YardLattice - gj;
        bool nearLine = Math.Min(Math.Min(fx, 1f - fx), Math.Min(fz, 1f - fz)) * YardLattice < 1.6f;
        gapHere = suburbPass && nearLine && h2 < 0.45f;
        (Yard kind, int weight)[] table;
        if (Old) table = suburbPass ? OldYards : TownOldKinds;
        else
        {
            long key = ((long)gi << 32) ^ (uint)gj;
            if (!context.TryGetValue(key, out bool rows)) context[key] = rows = BigHouseInGarden(x, z, lx, lz);
            table = suburbPass ? (rows ? RowYards : VillaYards) : rows ? TownRowKinds : TownYardKinds;
        }
        int total = 0;
        foreach (var t in table) total += t.weight;
        float pick = h * total;
        foreach (var t in table)
        {
            if (pick < t.weight) return t.kind;
            pick -= t.weight;
        }
        return table[0].kind;
    }

    // Whether the house behind this garden edge is a long one (a row of terraced houses, a block of flats): looking in
    // from the edge for the first house cell, then along it
    bool BigHouseInGarden(float x, float z, float lx, float lz)
    {
        for (float d = 3f; d <= 24f; d += 2f)
        {
            float hx = x + lx * d, hz = z + lz * d;
            if (Base(CellAt(hx, hz)) != WorldCell.Building) continue;
            float run = 0f;
            foreach (float s in new[] { -1f, 1f })
                for (float a = 2f; a <= 30f; a += 2f)
                {
                    if (Base(CellAt(hx - lz * a * s, hz + lx * a * s)) != WorldCell.Building) break;
                    run += 2f;
                }
            return run >= 24f;
        }
        return false;
    }

    // One stretch of garden edge from a to b (the garden to the left, (lx, lz))
    void YardUnitAt(float ax, float az, float bx, float bz, float ux, float uz, float lx, float lz, float len, Dictionary<long, bool> context)
    {
        float mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
        // A house's own garden: one kind all round it, open only at its path
        TvPlots.Plot plot = Plots?.At(input.centerE + mx + lx * 0.7f, input.centerN + mz + lz * 0.7f);
        if (plot != null)
        {
            YardStretch(plot.front.kind, plot.front.look, ax, az, bx, bz, ux, uz, lx, lz, len, false);
            if (plot.planting > 0 && plot.frontBeds && plot.front.kind != Yard.BlocksBed && plot.front.kind != Yard.BlocksGravel)
                PlantBed(plot, ax, az, bx, bz, ux, uz, lx, lz, len, YardThick(plot.front.kind, false));
            return;
        }
        Yard kind = YardKindAt(mx, mz, lx, lz, context, out int look, out bool gap);
        bool street = Base(CellAt(mx - lx * 2f, mz - lz * 2f)) == WorldCell.Paved;
        if (gap && street && kind != Yard.Open)
        {
            // The drive: a gap, and the mailbox at its side
            float y = H(mx, mz);
            if (TvRandom.Hash((int)Math.Floor((mx + ox) * 0.5f), (int)Math.Floor((mz + oz) * 0.5f)) < 0.35f)
                yardMesh.Add(YardShape(4, look), mx + lx * 0.3f, y, mz + lz * 0.3f, 1f, 1f, 1f, (float)Math.Atan2(ux, uz));
            return;
        }
        YardStretch(kind, look, ax, az, bx, bz, ux, uz, lx, lz, len, false);
    }

    // The hedge, fence or wall itself. between: on the border of two gardens, so on the line and the same from both sides
    void YardStretch(Yard kind, int look, float ax, float az, float bx, float bz, float ux, float uz, float lx, float lz, float len, bool between)
    {
        float mx = (ax + bx) / 2f, mz = (az + bz) / 2f;
        int seed = (int)Math.Floor((mx + ox) * 2f) * 7919 + (int)Math.Floor((mz + oz) * 2f);
        float r1 = TvRandom.Hash(seed, 17), r2 = TvRandom.Hash(seed, 29), r3 = TvRandom.Hash(seed, 43);
        // Set back into the garden: the outline is the edge of the out-of-bounds ground, the thing stands on it
        float Back(float d, out float px0, out float pz0, out float px1, out float pz1)
        {
            if (between) d = 0f;
            px0 = ax + lx * d; pz0 = az + lz * d; px1 = bx + lx * d; pz1 = bz + lz * d;
            return d;
        }
        switch (kind)
        {
            case Yard.Hedge:
            case Yard.LowHedge:
            {
                bool low = kind == Yard.LowHedge;
                float w = low ? 0.6f : 0.85f, hgt = low ? 0.6f : 1.0f + (look % 5) * 0.08f;
                Back(w / 2f, out float x0, out float z0, out float x1, out float z1);
                TvColor col = HedgeGreens[look % HedgeGreens.Length];
                if (!low && look % 7 == 0) { w = 1f; hgt = 1.45f; }     // a tall old one
                HedgeRun(x0, z0, x1, z1, w, hgt, col);
                break;
            }
            case Yard.Picket:
            case Yard.PicketColour:
            case Yard.PicketBrick:
            {
                TvColor col = kind == Yard.PicketColour ? PicketColours[look % PicketColours.Length] : PicketWhite;
                Back(0.1f, out float x0, out float z0, out float x1, out float z1);
                const float Hgt = 0.95f;
                // A post at the start of every stretch: brick pillars or wooden posts
                if (kind == Yard.PicketBrick)
                {
                    // Laid brick under a cap of concrete (2026-12-24: plain red blocks)
                    PaintOn(TvTownAtlas.Brick);
                    YardBox(x0 - ux * 0.19f, z0 - uz * 0.19f, x0 + ux * 0.19f, z0 + uz * 0.19f, 0.38f, -0.2f, Hgt + 0.2f, BrickPost, BrickPost);
                    PaintOff();
                    YardBox(x0 - ux * 0.23f, z0 - uz * 0.23f, x0 + ux * 0.23f, z0 + uz * 0.23f, 0.46f, Hgt, 0.07f, PillarCap, PillarCap);
                }
                else YardBox(x0 - ux * 0.06f, z0 - uz * 0.06f, x0 + ux * 0.06f, z0 + uz * 0.06f, 0.12f, -0.2f, Hgt + 0.1f, col, col);
                // Two rails, and the pickets
                yardTo = yardNear;
                foreach (float ry in new[] { 0.28f, 0.72f })
                    YardBox(x0, z0, x1, z1, 0.04f, ry * Hgt, 0.08f, col.Shade(0.92f), col, true);
                yardTo = yardNear;
                int pickets = Math.Max(2, (int)(len / 0.17f));
                for (int q = 0; q < pickets; q++)
                {
                    float t = (q + 0.5f) / pickets;
                    float px = x0 + (x1 - x0) * t, pz = z0 + (z1 - z0) * t;
                    YardBox(px - ux * 0.045f + lx * 0.035f, pz - uz * 0.045f + lz * 0.035f, px + ux * 0.045f + lx * 0.035f, pz + uz * 0.045f + lz * 0.035f,
                            0.025f, -0.1f, Hgt + 0.1f, col, col);
                }
                // Further off, where a picket is thinner than a dot: a board of the paint and the gaps' green together
                if (chunk)
                {
                    yardTo = yardFar;
                    TvColor blend = col.Lerp(input.snow ? PicketWhite : HedgeB, 0.36f);
                    YardBox(x0, z0, x1, z1, 0.03f, 0.05f, Hgt - 0.05f, blend, blend, true);
                }
                yardTo = yardMesh;
                // A shrub or two behind it now and then
                if (r1 < 0.35f && !between) YardThing(1, seed, (x0 + x1) / 2f + lx * 0.9f, H((x0 + x1) / 2f + lx * 0.9f, (z0 + z1) / 2f + lz * 0.9f), (z0 + z1) / 2f + lz * 0.9f, 1.2f, r2 * 6.28f);
                break;
            }
            case Yard.Stone:
            {
                Back(0.3f, out float x0, out float z0, out float x1, out float z1);
                float hgt = 0.5f + (look % 3) * 0.08f;
                // Natural stone, with coping stones a little wider than the wall lying on it
                PaintOn(TvTownAtlas.Rubble);
                YardBox(x0, z0, x1, z1, 0.46f, -0.2f, hgt + 0.2f, WallStone, WallStone);
                PaintOn(TvTownAtlas.Granite);
                if (chunk)
                {
                    yardTo = yardFar;
                    YardBox(x0, z0, x1, z1, 0.53f, hgt, 0.1f, WallStone, WallStone, true);
                    yardTo = yardNear;
                }
                float cut = 0.3f + 0.4f * r1;
                float cx = x0 + (x1 - x0) * cut, cz = z0 + (z1 - z0) * cut;
                YardBox(x0 + ux * 0.01f, z0 + uz * 0.01f, cx - ux * 0.01f, cz - uz * 0.01f, 0.54f, hgt, 0.09f + 0.03f * r2, WallStone, WallStone.Shade(1.05f));
                YardBox(cx + ux * 0.01f, cz + uz * 0.01f, x1 - ux * 0.01f, z1 - uz * 0.01f, 0.52f, hgt, 0.08f + 0.04f * r3, WallStone.Shade(0.93f), WallStone);
                yardTo = yardMesh;
                PaintOff();
                break;
            }
            case Yard.BlocksBed:
            case Yard.BlocksGravel:
            {
                bool gravel = kind == Yard.BlocksGravel;
                Back(0.17f, out float x0, out float z0, out float x1, out float z1);
                float hgt = gravel ? 0.36f : 0.48f;
                PaintOn(TvTownAtlas.Granite);
                YardBox(x0, z0, x1, z1, 0.32f, -0.15f, hgt + 0.15f, WallStone, WallStone.Shade(1.08f));
                PaintOff();
                if (between) break;
                // The bed behind: bark or gravel, shrubs, flowers
                Back(0.95f, out float b0x, out float b0z, out float b1x, out float b1z);
                BedPatch(b0x, b0z, b1x, b1z, 1.2f, 0.05f, gravel ? YardGravel : Bark);
                int plants = Math.Max(1, (int)(len / 0.7f));
                for (int q = 0; q < plants; q++)
                {
                    float t = (q + 0.5f) / plants, px = b0x + (b1x - b0x) * t + lx * (TvRandom.Hash(seed + q, 5) - 0.5f) * 0.5f, pz = b0z + (b1z - b0z) * t + lz * (TvRandom.Hash(seed + q, 6) - 0.5f) * 0.5f;
                    float py = H(px, pz) + 0.05f;
                    if (gravel || TvRandom.Hash(seed + q, 7) < 0.45f) YardThing(1, seed + q, px, py, pz, 0.7f, q * 1.3f);
                    else YardThing(2, seed + q, px, py, pz, 1f, q * 1.1f);
                }
                break;
            }
            case Yard.Boulders:
            {
                int stones = Math.Max(1, (int)Math.Round(len / 0.95f));
                for (int q = 0; q < stones; q++)
                {
                    float t = (q + 0.5f) / stones;
                    Back(0.4f, out float x0, out float z0, out float x1, out float z1);
                    float px = x0 + (x1 - x0) * t, pz = z0 + (z1 - z0) * t;
                    float sc = 0.9f + TvRandom.Hash(seed + q, 11) * 0.5f;
                    YardThing(3, seed + q, px, H(px, pz) - 0.05f, pz, sc, TvRandom.Hash(seed + q, 13) * 6.28f);
                }
                if (r1 < 0.3f) YardThing(1, seed, mx + lx * 1.4f, H(mx + lx * 1.4f, mz + lz * 1.4f), mz + lz * 1.4f, 1.1f, r2 * 6.28f);
                break;
            }
            case Yard.Plank:
            {
                Back(0.1f, out float x0, out float z0, out float x1, out float z1);
                const float Hgt = 1.55f;
                TvColor col = look % 2 == 0 ? PlankA : PlankB;
                YardBox(x0 - ux * 0.06f, z0 - uz * 0.06f, x0 + ux * 0.06f, z0 + uz * 0.06f, 0.12f, -0.2f, Hgt + 0.25f, col.Shade(0.85f), col);
                PaintOn(TvTownAtlas.Planks);
                YardBox(x0, z0, x1, z1, 0.05f, 0.06f, Hgt, col, col, true);
                PaintOff();
                break;
            }
            case Yard.Slats:
            {
                // Lying boards with gaps between them, on posts
                Back(0.1f, out float x0, out float z0, out float x1, out float z1);
                float hgt = 1.05f + 0.15f * (look % 3), board = 0.13f;
                TvColor col = SlatColours[look % SlatColours.Length];
                YardBox(x0 - ux * 0.045f, z0 - uz * 0.045f, x0 + ux * 0.045f, z0 + uz * 0.045f, 0.09f, -0.2f, hgt + 0.24f, col.Shade(0.8f), col.Shade(0.9f));
                yardTo = yardNear;
                for (float y = 0.1f; y + board <= hgt + 0.01f; y += board + 0.045f)
                    YardBox(x0 + lx * 0.05f, z0 + lz * 0.05f, x1 + lx * 0.05f, z1 + lz * 0.05f, 0.025f, y, board, col.Shade(0.94f + 0.1f * TvRandom.Hash(seed, (int)(y * 40f))), col, true);
                if (chunk)
                {
                    yardTo = yardFar;
                    YardBox(x0 + lx * 0.05f, z0 + lz * 0.05f, x1 + lx * 0.05f, z1 + lz * 0.05f, 0.03f, 0.1f, hgt - 0.1f, col.Shade(0.86f), col, true);
                }
                yardTo = yardMesh;
                break;
            }
            case Yard.Iron:
            {
                // Iron bars, see-through (the shader's), on a low stone foot
                Back(0.12f, out float x0, out float z0, out float x1, out float z1);
                PaintOn(TvTownAtlas.Granite);
                YardBox(x0, z0, x1, z1, 0.2f, -0.2f, 0.38f, WallStone, WallStone.Shade(1.05f));
                PaintOff();
                TvColor col = look % 3 == 0 ? TvColor.Hex("#2f3d34") : TvColor.Hex("#25282a");
                YardBox(x0 - ux * 0.03f, z0 - uz * 0.03f, x0 + ux * 0.03f, z0 + uz * 0.03f, 0.06f, 0.1f, 1.12f, col, col);
                float ga = H(x0, z0) + 0.18f, gb = H(x1, z1) + 0.18f;
                const float Bars = 0.95f;
                foreach (float s in new[] { 1f, -1f })
                {
                    int first = yardMesh.VertexCount;
                    Face(yardMesh, x0, ga, z0, x1, gb, z1, x1, gb + Bars, z1, x0, ga + Bars, z0, lx * s, 0f, lz * s, col);
                    if (yardMesh.uvs.Count > first * 3) yardMesh.uvs.RemoveRange(first * 3, yardMesh.uvs.Count - first * 3);
                    yardMesh.PadUvs(first);
                    for (int k = first; k < yardMesh.VertexCount; k++)
                    {
                        // (each corner's metres along and up, whichever way round the face was laid)
                        float px = yardMesh.positions[k * 3] - x0, pz = yardMesh.positions[k * 3 + 2] - z0, a = px * ux + pz * uz;
                        yardMesh.uvs.Add(a); yardMesh.uvs.Add(yardMesh.positions[k * 3 + 1] - (a > len / 2f ? gb : ga)); yardMesh.uvs.Add(TvTownAtlas.Railing);
                    }
                }
                break;
            }
            case Yard.Bed:
            {
                Back(0.5f, out float x0, out float z0, out float x1, out float z1);
                BedPatch(x0, z0, x1, z1, 1.0f, 0.04f, Bark);
                int plants = Math.Max(1, (int)(len / 0.6f));
                for (int q = 0; q < plants; q++)
                {
                    float t = (q + 0.5f) / plants, px = x0 + (x1 - x0) * t, pz = z0 + (z1 - z0) * t;
                    float py = H(px, pz) + 0.04f;
                    YardThing(TvRandom.Hash(seed + q, 8) < 0.6f ? 2 : 1, seed + q, px, py, pz, 0.9f, q * 1.7f);
                }
                break;
            }
            default:
            {
                // An open lawn: only a low edging of stones where it meets the street, and now and then a shrub
                Back(0.08f, out float x0, out float z0, out float x1, out float z1);
                YardBox(x0, z0, x1, z1, 0.12f, -0.1f, 0.2f, Edging, Edging.Shade(1.06f));
                if (r3 < 0.12f && !between) YardThing(r1 < 0.5f ? 1 : 5, seed, mx + lx * 1.5f, H(mx + lx * 1.5f, mz + lz * 1.5f), mz + lz * 1.5f, 1f, r2 * 6.28f);
                break;
            }
        }
    }

    // The gate where a garden's path or drive meets the street: of the same sort as the garden's edge, shut, between two
    // posts; a wide one has two leaves (2026-12-30, Anders: always something towards the street, so the paths no longer
    // leave a hole)
    void GardenGate(float x, float z, float ux, float uz, float lx, float lz, float wide, int look)
    {
        TvPlots.Plot plot = Plots?.At(input.centerE + x + lx * 0.7f, input.centerN + z + lz * 0.7f);
        Yard kind = plot != null ? plot.front.kind : Yard.Hedge;
        int style = plot != null ? plot.front.look : look;
        bool wall = kind == Yard.Stone || kind == Yard.BlocksBed || kind == Yard.BlocksGravel, hedge = kind == Yard.Hedge || kind == Yard.LowHedge;
        const float In = 0.12f;
        x += lx * In; z += lz * In;
        float half = wide / 2f, high = kind == Yard.Plank ? 1.5f : kind == Yard.Slats ? 1.05f + 0.15f * (style % 3) : 1.0f;
        bool iron = kind == Yard.Iron || (wall || hedge) && look % 3 == 0 || Old;
        TvColor col = iron ? (style % 3 == 0 ? TvColor.Hex("#2f3d34") : TvColor.Hex("#25282a")) : kind == Yard.PicketColour ? PicketColours[style % PicketColours.Length]
            : kind == Yard.Plank ? (style % 2 == 0 ? PlankA : PlankB) : kind == Yard.Slats ? SlatColours[style % SlatColours.Length] : hedge && look % 3 == 1 ? PicketColours[1] : PicketWhite;

        // The posts
        foreach (float s in new[] { -1f, 1f })
        {
            float px = x + ux * half * s, pz = z + uz * half * s;
            if (wall || kind == Yard.PicketBrick || Old)
            {
                float h = Math.Max(high, 0.9f) + 0.22f;
                PaintOn(kind == Yard.PicketBrick ? TvTownAtlas.Brick : TvTownAtlas.Granite);
                YardBox(px - ux * 0.19f, pz - uz * 0.19f, px + ux * 0.19f, pz + uz * 0.19f, 0.38f, -0.2f, h + 0.2f, kind == Yard.PicketBrick ? BrickPost : WallStone, WallStone);
                PaintOff();
                YardBox(px - ux * 0.23f, pz - uz * 0.23f, px + ux * 0.23f, pz + uz * 0.23f, 0.46f, h, 0.07f, PillarCap, PillarCap);
            }
            else
            {
                YardBox(px - ux * 0.055f, pz - uz * 0.055f, px + ux * 0.055f, pz + uz * 0.055f, 0.11f, -0.2f, high + 0.38f, iron ? col : col.Shade(0.95f), col);
                if (!iron && look % 2 == 0) YardBox(px - ux * 0.08f, pz - uz * 0.08f, px + ux * 0.08f, pz + uz * 0.08f, 0.16f, high + 0.18f, 0.05f, col, col.Shade(1.05f));
            }
        }

        // One leaf for a path, two for a drive
        int leaves = wide > 2.2f ? 2 : 1;
        float inner = half - (wall || kind == Yard.PicketBrick || Old ? 0.21f : 0.08f);
        for (int q = 0; q < leaves; q++)
        {
            float s0 = leaves == 1 ? -inner : q == 0 ? -inner : 0.02f, s1 = leaves == 1 ? inner : q == 0 ? -0.02f : inner;
            float x0 = x + ux * s0, z0 = z + uz * s0, x1 = x + ux * s1, z1 = z + uz * s1, l = s1 - s0;
            const float Foot = 0.09f;
            if (chunk)
            {
                yardTo = yardFar;
                YardBox(x0, z0, x1, z1, 0.03f, Foot, high - Foot, kind == Yard.Plank ? col : col.Lerp(input.snow ? PicketWhite : HedgeB, iron ? 0.6f : 0.34f), col, true);
            }
            yardTo = yardNear;
            // the frame
            foreach (float ry in iron ? new[] { Foot, high - 0.05f } : new[] { 0.24f * high, 0.76f * high })
                YardBox(x0, z0, x1, z1, 0.035f, ry, iron ? 0.035f : 0.085f, col.Shade(0.92f), col, true);
            foreach (float s in new[] { s0, s1 - 0.05f })
                YardBox(x + ux * s, z + uz * s, x + ux * (s + 0.05f), z + uz * (s + 0.05f), 0.045f, Foot, high - Foot + (iron ? 0.04f : 0f), col.Shade(0.94f), col);
            if (kind == Yard.Plank)
            {
                PaintOn(TvTownAtlas.Planks);
                YardBox(x0, z0, x1, z1, 0.05f, Foot, high - Foot, col.Shade(1.08f), col.Shade(1.05f), true);
                PaintOff();
            }
            else if (kind == Yard.Slats)
                for (float y = 0.1f; y + 0.13f <= high + 0.01f; y += 0.175f) YardBox(x0 - lx * 0.03f, z0 - lz * 0.03f, x1 - lx * 0.03f, z1 - lz * 0.03f, 0.022f, y, 0.13f, col, col, true);
            else
            {
                // pickets or bars, their tops in a bow
                float each = iron ? 0.12f : 0.145f, w = iron ? 0.009f : 0.042f;
                int bars = Math.Max(2, (int)((l - 0.1f) / each));
                for (int b = 0; b < bars; b++)
                {
                    float t = (b + 0.5f) / bars, s = s0 + 0.05f + (l - 0.1f) * t, arc = leaves == 1 ? 4f * t * (1f - t) : q == 0 ? t * t : (1f - t) * (1f - t);
                    float top = high - 0.02f + (iron ? 0.16f : 0.13f) * arc, px = x + ux * s - lx * (iron ? 0f : 0.03f), pz = z + uz * s - lz * (iron ? 0f : 0.03f);
                    YardBox(px - ux * w, pz - uz * w, px + ux * w, pz + uz * w, iron ? 0.018f : 0.022f, Foot, top - Foot, col, col);
                }
            }
            // the handle
            float hs = leaves == 1 ? s1 - 0.12f : q == 0 ? s1 - 0.1f : s0 + 0.1f;
            YardBox(x + ux * (hs - 0.05f) - lx * 0.055f, z + uz * (hs - 0.05f) - lz * 0.055f, x + ux * (hs + 0.05f) - lx * 0.055f, z + uz * (hs + 0.05f) - lz * 0.055f, 0.03f, high * 0.72f, 0.03f, GateIron, GateIron);
            yardTo = yardMesh;
        }
        // The mailbox beside the gate, on the street's side of it (a path's; the drive has none)
        if (leaves == 1 && !Old && look % 5 < 4)
            yardMesh.Add(YardShape(4, look), x + ux * (half + 0.45f) - lx * (In + 0.25f), H(x + ux * (half + 0.45f), z + uz * (half + 0.45f)), z + uz * (half + 0.45f) - lz * (In + 0.25f), 1f, 1f, 1f, (float)Math.Atan2(-lx, -lz));
    }

    static readonly TvColor GateIron = TvColor.Hex("#1f2123");

    static readonly TvColor WallStone = TvColor.Hex("#c9c6bf");

    // A stretch of clipped hedge: two sides leaning in a little, a slope along each edge and a top. Its height wavers
    // from the place, so neighbouring stretches meet; the leaves and the ragged edge are the shader's (TvTownLit).
    void HedgeRun(float ax, float az, float bx, float bz, float w, float hgt, TvColor col)
    {
        float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-3f) return;
        float ux = dx / len, uz = dz / len, nx = -uz, nz = ux;
        float ga = H(ax, az), gb = H(bx, bz);
        float ha = hgt * (0.94f + 0.14f * TvRandom.Noise((ax + ox) * 0.7f, (az + oz) * 0.7f)), hb = hgt * (0.94f + 0.14f * TvRandom.Noise((bx + ox) * 0.7f, (bz + oz) * 0.7f));
        const float cut = 0.13f;
        float w0 = w * 0.52f, w1 = w * 0.46f, w2 = w * 0.30f;
        void Side(float s, float d0, float y0a, float y0b, float d1, float y1a, float y1b, float ny, float v0, float v1, TvColor c)
        {
            float h = (float)Math.Sqrt(1f - ny * ny);
            int i = yardTo.VertexCount;
            Face(yardTo, ax + nx * s * d0, ga + y0a, az + nz * s * d0, bx + nx * s * d0, gb + y0b, bz + nz * s * d0,
                 bx + nx * s * d1, gb + y1b, bz + nz * s * d1, ax + nx * s * d1, ga + y1a, az + nz * s * d1, nx * s * h, ny, nz * s * h, c);
            LeafUvs(i, v0, v1);
        }
        if (chunk)
        {
            // Further off: its sides and its top
            yardTo = yardFar;
            foreach (float s in new[] { 1f, -1f }) Side(s, w0, -0.15f, -0.15f, w2 * 1.15f, ha, hb, 0.1f, 1f, 0.12f, col);
            Side(1f, w2 * 1.15f, ha, hb, -w2 * 1.15f, ha, hb, 1f, 0.12f, 0.12f, HedgeTop);
            yardTo = yardNear;
        }
        foreach (float s in new[] { 1f, -1f })
        {
            Side(s, w0, -0.15f, -0.15f, w1, ha - cut, hb - cut, 0.08f, 1f, 0.3f, col);
            Side(s, w1, ha - cut, hb - cut, w2, ha, hb, 0.6f, 0.3f, 0.12f, col.Lerp(HedgeTop, 0.5f));
        }
        Side(1f, w2, ha, hb, -w2, ha, hb, 1f, 0.12f, 0.12f, HedgeTop);
        yardTo = yardMesh;
        // The ends, but not where the next stretch goes on (HedgeEndsDone)
        hedgeEnds.Add(new HedgeEnd { x = ax, z = az, g = ga, h = ha, w = w, high = hgt, px = -ux, pz = -uz, col = col });
        hedgeEnds.Add(new HedgeEnd { x = bx, z = bz, g = gb, h = hb, w = w, high = hgt, px = ux, pz = uz, col = col });
    }

    struct HedgeEnd
    {
        public float x, z, g, h, w, high, px, pz;       // where, the ground, the hedge there; its size; the way out of it
        public TvColor col;
    }
    readonly List<HedgeEnd> hedgeEnds = new List<HedgeEnd>();

    // The hedges' ends, when all of them are laid out: two that meet end to end lie hidden in each other (nearly half of a
    // hedge's triangles, 2026-12-23)
    void HedgeEndsDone()
    {
        for (int i = 0; i < hedgeEnds.Count; i++)
        {
            HedgeEnd e = hedgeEnds[i];
            bool met = false;
            for (int k = 0; k < hedgeEnds.Count && !met; k++)
            {
                HedgeEnd o = hedgeEnds[k];
                met = k != i && Math.Abs(o.x - e.x) < 0.1f && Math.Abs(o.z - e.z) < 0.1f && o.w >= e.w - 0.01f && o.high >= e.high - 0.01f && o.px * e.px + o.pz * e.pz < -0.96f;
            }
            if (met) continue;
            const float Cut = 0.13f;
            float w0 = e.w * 0.52f, w1 = e.w * 0.46f, w2 = e.w * 0.30f, nx = -e.pz, nz = e.px;
            void Part(float d0, float y0, float d1, float y1, float v0, float v1)
            {
                int first = yardTo.VertexCount;
                Face(yardTo, e.x + nx * d0, y0, e.z + nz * d0, e.x - nx * d0, y0, e.z - nz * d0, e.x - nx * d1, y1, e.z - nz * d1, e.x + nx * d1, y1, e.z + nz * d1, e.px, 0f, e.pz, e.col);
                LeafUvs(first, v0, v1);
            }
            if (chunk)
            {
                yardTo = yardFar;
                Part(w0, e.g - 0.15f, w2 * 1.15f, e.g + e.h, 1f, 0.12f);
            }
            yardTo = yardNear;
            Part(w0, e.g - 0.15f, w1, e.g + e.h - Cut, 1f, 0.3f);
            Part(w1, e.g + e.h - Cut, w2, e.g + e.h, 0.3f, 0.12f);
        }
        yardTo = yardMesh;
        hedgeEnds.Clear();
    }

    // A built wall with a cap through points (x, z, top, foot): one even run, its corners mitred, and no more points
    // than its line and its top need. top: where the cap lies, a hand's breadth under its own top
    void CappedWall(List<float[]> pts, float half, float capHalf, int tile, int capTile)
    {
        const float CapDown = 0.02f, CapUp = 0.12f, Off = 0.02f;
        if (pts.Count < 2) return;
        // The points that matter: a bend, or where the top (or the ground's foot) leaves the straight line since the last one
        var p = new List<float[]> { pts[0] };
        int from = 0;
        for (int i = 1; i + 1 < pts.Count; i++)
        {
            float[] a = pts[from], b = pts[i + 1];
            float ex = b[0] - a[0], ez = b[1] - a[1], l2 = Math.Max(1e-6f, ex * ex + ez * ez);
            bool straight = true;
            for (int k = from + 1; k <= i && straight; k++)
            {
                float t = ((pts[k][0] - a[0]) * ex + (pts[k][1] - a[1]) * ez) / l2;
                straight = t > 0f && t < 1f && Math.Abs((pts[k][0] - a[0]) * ez - (pts[k][1] - a[1]) * ex) < Off * (float)Math.Sqrt(l2)
                    && Math.Abs(a[2] + (b[2] - a[2]) * t - pts[k][2]) < Off && a[3] + (b[3] - a[3]) * t < pts[k][3] + 0.05f;
            }
            if (!straight) { p.Add(pts[i]); from = i; }
        }
        p.Add(pts[pts.Count - 1]);
        int n = p.Count;
        // At each point the way across, long enough that a bend's two sides meet
        var ox = new float[n]; var oz = new float[n];
        for (int i = 0; i < n; i++)
        {
            float[] a = p[Math.Max(0, i - 1)], m = p[i], b = p[Math.Min(n - 1, i + 1)];
            float ux = m[0] - a[0], uz = m[1] - a[1], vx = b[0] - m[0], vz = b[1] - m[1];
            float ul = (float)Math.Sqrt(ux * ux + uz * uz), vl = (float)Math.Sqrt(vx * vx + vz * vz);
            if (ul < 1e-4f && vl < 1e-4f) return;
            if (ul < 1e-4f) { ux = vx / vl; uz = vz / vl; } else { ux /= ul; uz /= ul; }
            if (vl < 1e-4f) { vx = ux; vz = uz; } else { vx /= vl; vz /= vl; }
            float sx = -(uz + vz), sz = ux + vx, sl = (float)Math.Sqrt(sx * sx + sz * sz);
            if (sl < 0.3f) { ox[i] = -uz; oz[i] = ux; continue; }           // (turning right back)
            float longer = Math.Min(2f, 2f / sl);
            ox[i] = sx / sl * longer; oz[i] = sz / sl * longer;
        }
        TvColor side = WallStone.Shade(0.97f), top = WallStone.Shade(1.04f);
        for (int i = 0; i + 1 < n; i++)
        {
            float[] a = p[i], b = p[i + 1];
            float ux = b[0] - a[0], uz = b[1] - a[1], l = (float)Math.Sqrt(ux * ux + uz * uz);
            if (l < 1e-4f) continue;
            ux /= l; uz /= l;
            int k = i + 1;
            foreach (float s in new[] { 1f, -1f })
            {
                float w = half * s, c = capHalf * s;
                PaintOn(tile);
                Face(yardMesh, a[0] + ox[i] * w, a[3], a[1] + oz[i] * w, b[0] + ox[k] * w, b[3], b[1] + oz[k] * w, b[0] + ox[k] * w, b[2], b[1] + oz[k] * w, a[0] + ox[i] * w, a[2], a[1] + oz[i] * w, -uz * s, 0f, ux * s, side);
                PaintOn(capTile);
                Face(yardMesh, a[0] + ox[i] * c, a[2] - CapDown, a[1] + oz[i] * c, b[0] + ox[k] * c, b[2] - CapDown, b[1] + oz[k] * c, b[0] + ox[k] * c, b[2] + CapUp, b[1] + oz[k] * c, a[0] + ox[i] * c, a[2] + CapUp, a[1] + oz[i] * c, -uz * s, 0f, ux * s, side);
            }
            Face(yardMesh, a[0] + ox[i] * capHalf, a[2] + CapUp, a[1] + oz[i] * capHalf, b[0] + ox[k] * capHalf, b[2] + CapUp, b[1] + oz[k] * capHalf,
                 b[0] - ox[k] * capHalf, b[2] + CapUp, b[1] - oz[k] * capHalf, a[0] - ox[i] * capHalf, a[2] + CapUp, a[1] - oz[i] * capHalf, 0f, 1f, 0f, top);
            // The two ends
            for (int e = 0; e < 2; e++)
            {
                if (e == 0 ? i != 0 : k != n - 1) continue;
                float[] q = e == 0 ? a : b;
                int j = e == 0 ? i : k;
                float o = e == 0 ? -1f : 1f;
                PaintOn(tile);
                Face(yardMesh, q[0] + ox[j] * half, q[3], q[1] + oz[j] * half, q[0] - ox[j] * half, q[3], q[1] - oz[j] * half, q[0] - ox[j] * half, q[2], q[1] - oz[j] * half, q[0] + ox[j] * half, q[2], q[1] + oz[j] * half, ux * o, 0f, uz * o, side);
                PaintOn(capTile);
                Face(yardMesh, q[0] + ox[j] * capHalf, q[2] - CapDown, q[1] + oz[j] * capHalf, q[0] - ox[j] * capHalf, q[2] - CapDown, q[1] - oz[j] * capHalf, q[0] - ox[j] * capHalf, q[2] + CapUp, q[1] - oz[j] * capHalf, q[0] + ox[j] * capHalf, q[2] + CapUp, q[1] + oz[j] * capHalf, ux * o, 0f, uz * o, side);
            }
        }
        PaintOff();
    }

    // The leaves' number on the four corners a face has just got: v = metres in from the hedge's edge
    void LeafUvs(int first, float v0, float v1)
    {
        yardTo.PadUvs(first);
        for (int k = first; k < yardTo.VertexCount; k++)
        {
            yardTo.uvs.Add(0f); yardTo.uvs.Add(k - first < 2 ? v0 : v1); yardTo.uvs.Add(TvTownAtlas.Leaves);
        }
    }

    // A shrub, a flowering plant or a big stone of a garden's edge: a copy of a ready-made shape, with a plainer one far
    // off (2026-12-23: they were green balls and grey blocks)
    void YardThing(int what, int look, float x, float y, float z, float s, float yaw)
    {
        if (input.snow)
        {
            // (the flowers are under the snow, the shrubs bare)
            if (what == 2) return;
            if (what == 1) what = 6;
        }
        look = (look % 12 + 12) % 12;
        TownThing(gardenShapes.GetOrAdd(8192 + what * 16 + look, k => TvCityShapes.GardenPlant(k * 13 + 1, (k - 8192) / 16, k % 16)), x, y, z, s, s, s, yaw);
    }

    // A flower bed from a to b, w wide: the earth lying up over the ground, a little higher in its middle, each corner at
    // its own ground (2026-12-23: a level box stood out of a slope as a dark crate)
    void BedPatch(float ax, float az, float bx, float bz, float w, float up, TvColor col)
    {
        float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-3f) return;
        float nx = -dz / len * w / 2f, nz = dx / len * w / 2f, ya = H(ax, az) + up + 0.05f, yb = H(bx, bz) + up + 0.05f;
        foreach (float s in new[] { 1f, -1f })
        {
            float ex = nx * s, ez = nz * s, l = w / 2f;
            float ea = H(ax + ex, az + ez), eb = H(bx + ex, bz + ez), rise = ((ya - ea) + (yb - eb)) / 2f - 0.02f;
            // (its slope for the light: nearly the ground's)
            float ux = ex / l * rise, uz = ez / l * rise, ul = (float)Math.Sqrt(ux * ux + uz * uz + l * l);
            Face(yardTo, ax + ex, ea - 0.04f, az + ez, bx + ex, eb - 0.04f, bz + ez, bx, yb, bz, ax, ya, az, ux / ul, l / ul, uz / ul, s > 0f ? col : col.Shade(0.95f));
        }
    }

    // A long box from a to b, w wide, from y0 to y0 + h above the ground at each end (its foot and top follow the
    // slope): the sides in col, the top in top. thin: a board or rail (no ends drawn if short)
    void YardBox(float ax, float az, float bx, float bz, float w, float y0, float h, TvColor col, TvColor top, bool thin = false)
    {
        float dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-3f) return;
        float ux = dx / len, uz = dz / len, nx = -uz * w / 2f, nz = ux * w / 2f;
        float ya = H(ax, az) + y0, yb = H(bx, bz) + y0;
        float sx = ux, sz = uz, ox2 = -uz, oz2 = ux;   // along, across (unit)
        // Corners: a/b, left (+n) / right (-n), low / high
        float alx = ax + nx, alz = az + nz, arx = ax - nx, arz = az - nz, blx = bx + nx, blz = bz + nz, brx = bx - nx, brz = bz - nz;
        TvColor side = col, dark = col.Shade(0.9f);
        Face(yardTo, alx, ya, alz, blx, yb, blz, blx, yb + h, blz, alx, ya + h, alz, ox2, 0f, oz2, side);
        Face(yardTo, arx, ya, arz, brx, yb, brz, brx, yb + h, brz, arx, ya + h, arz, -ox2, 0f, -oz2, dark);
        Face(yardTo, alx, ya + h, alz, blx, yb + h, blz, brx, yb + h, brz, arx, ya + h, arz, 0f, 1f, 0f, top);
        if (thin && len > 0.3f) return;
        Face(yardTo, alx, ya, alz, arx, ya, arz, arx, ya + h, arz, alx, ya + h, alz, -sx, 0f, -sz, dark);
        Face(yardTo, blx, yb, blz, brx, yb, brz, brx, yb + h, brz, blx, yb + h, blz, sx, 0f, sz, dark);
    }
}
