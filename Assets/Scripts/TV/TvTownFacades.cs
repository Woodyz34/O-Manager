using System;
using System.Collections.Generic;
using MapImport;

// The walls of a town house (2026-12-22, Anders: finer, more lifelike houses that draw quicker). A storey of wall is one
// rectangle: its windows are drawn on it by the shader (TvTownLit), with a real recess, curtains and mirrored sky, so a
// window costs no triangles near or far. Only what stands out from the wall is built: the plinth's edge, the cornice,
// steps, awnings, signs, balconies, porches and drainpipes.
public partial class TvWorldBuilder
{
    // detail: 2 the full facade, 1 lean, 0 walls (with their windows) and roof only (far away)
    void BuildHouse(HouseOutline o, HouseOutline[] all, TvMesh m, int detail)
    {
        float y0 = o.baseY, top = o.top;
        // The roof first: where the house has gables, the walls go on up under them (TvTownRoofs)
        o.flat = !Pitched(o);
        var look = WallLook(o);
        for (int r = 0; r < o.rings.Count; r++)
        {
            foreach (HouseSeg sg in o.rings[r])
            {
                float dx = sg.bx - sg.ax, dz = sg.bz - sg.az, len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.05f) continue;
                float ux = dx / len, uz = dz / len;   // along the wall; out of the house is (uz, -ux) (the house is on the left)
                if (sg.other > 0)
                {
                    // Against a neighbour: only what stands above its eaves
                    HouseOutline n = all[sg.other - 1];
                    float from = n != null ? n.top + (n.flat ? 0.4f : 0f) : y0;
                    if (n != null && !n.flat) from = n.top;   // under its roof's slope the wall is hidden anyway
                    if (top > from + 0.05f)
                    {
                        PaintOn(look.tile);
                        WallQuad(m, sg.ax, sg.az, sg.bx, sg.bz, uz, -ux, Math.Max(y0, from - 0.3f), top, look.color.Shade(0.95f));
                        PaintOff();
                    }
                    continue;
                }
                var w = new Wall { sg = sg, ux = ux, uz = uz, nx = uz, nz = -ux, len = len };
                if (IsLandmark(o)) LandmarkWall(m, o, w, detail);
                else Facade(m, o, w, detail, look.tile, look.color);
            }
        }
        if (!o.flat) SlopedRoof(m, o, detail, all);
        else FlatRoof(m, o, detail, all);
        if (IsLandmark(o)) LandmarkTower(m, o, detail);
    }

    static readonly TvColor[] Bricks = { TvColor.Hex("#a4533a"), TvColor.Hex("#b5694a"), TvColor.Hex("#c7a067"), TvColor.Hex("#8a4433"), TvColor.Hex("#d3b88a"), TvColor.Hex("#9c5b46") };

    // What a house's walls are made of: the picture and the colour multiplied on it
    (int tile, TvColor color) WallLook(HouseOutline o)
    {
        TvColor wall = o.colour.wall, brick = Bricks[(o.look / 3 % Bricks.Length + Bricks.Length) % Bricks.Length];
        int k = (o.look % 60 + 60) % 60;
        switch (o.kind)
        {
            case TvCityShapes.Kind.Church: case TvCityShapes.Kind.TownHall: return LandmarkSkin(o);
            case TvCityShapes.Kind.Hall: return k % 3 == 0 ? (TvTownAtlas.Brick, brick) : (TvTownAtlas.Metal, wall);
            case TvCityShapes.Kind.School: return (TvTownAtlas.Brick, o.colour.wall);
            case TvCityShapes.Kind.Villa: return Old ? (k % 3 == 0 ? TvTownAtlas.Rubble : TvTownAtlas.Plaster, wall) : (k % 5 == 0 ? TvTownAtlas.Plaster : k % 5 < 3 ? TvTownAtlas.LapBoards : TvTownAtlas.Boards, wall);
            case TvCityShapes.Kind.Apartments: return k % 3 == 0 ? (TvTownAtlas.Brick, brick) : k % 3 == 1 ? (TvTownAtlas.Plaster, wall) : (TvTownAtlas.Concrete, wall);
        }
        if (Old) return k % 5 == 0 ? (TvTownAtlas.Rubble, wall.Lerp(new TvColor(235, 225, 205), 0.6f)) : (TvTownAtlas.Plaster, wall);
        if (o.row) return k % 2 == 0 ? (TvTownAtlas.Boards, wall) : (TvTownAtlas.Brick, brick);
        return k % 5 == 1 ? (TvTownAtlas.Brick, brick) : k % 5 == 3 && o.floors <= 3 ? (TvTownAtlas.LapBoards, wall) : (TvTownAtlas.Plaster, wall);
    }

    // The windows of a house: their style and the paint of their frames
    (int style, int frame) WindowLook(HouseOutline o)
    {
        int k = (o.look % 840 + 840) % 840;
        switch (o.kind)
        {
            case TvCityShapes.Kind.Hall: return (TvTownAtlas.HallWindow, TvTownAtlas.Black);
            case TvCityShapes.Kind.School: return (TvTownAtlas.SchoolWindow, k % 2 == 0 ? TvTownAtlas.Black : TvTownAtlas.White);
            case TvCityShapes.Kind.Villa: return (Old ? TvTownAtlas.OldWindow : TvTownAtlas.VillaWindow, Old ? OldFrame(k) : k % 7 == 3 ? TvTownAtlas.Green : k % 7 == 5 ? TvTownAtlas.Blue : TvTownAtlas.White);
            case TvCityShapes.Kind.Apartments: return (TvTownAtlas.FlatWindow, k % 4 == 1 ? TvTownAtlas.Brown : k % 4 == 3 ? TvTownAtlas.Black : TvTownAtlas.White);
        }
        if (Old) return (TvTownAtlas.OldWindow, OldFrame(k));
        if (o.row) return (TvTownAtlas.HomeWindow, k % 3 == 1 ? TvTownAtlas.Black : TvTownAtlas.White);
        int frame = new[] { TvTownAtlas.White, TvTownAtlas.White, TvTownAtlas.Cream, TvTownAtlas.Green, TvTownAtlas.White, TvTownAtlas.Red, TvTownAtlas.Blue, TvTownAtlas.Brown }[k % 8];
        return (k % 3 == 1 ? TvTownAtlas.TallWindow : TvTownAtlas.TownWindow, frame);
    }

    static int OldFrame(int k) => k % 4 == 0 ? TvTownAtlas.Green : k % 4 == 1 ? TvTownAtlas.Brown : k % 4 == 2 ? TvTownAtlas.White : TvTownAtlas.Blue;

    // The house's own number, for its curtains, its lit rooms and where its wall's picture starts
    static int OwnNumber(HouseOutline o) => ((o.look * 13) % 16 + 16) % 16;

    // How a wall's street floor is divided: windows step apart, a door in one of them (or none: -1), shops or homes
    struct WallPlan
    {
        public bool street, shops;
        public int count, door;
        public float step;
    }

    WallPlan PlanOf(HouseOutline o, in Wall w)
    {
        HouseSeg sg = w.sg;
        float len = w.len;
        bool hall = o.kind == TvCityShapes.Kind.Hall, school = o.kind == TvCityShapes.Kind.School, flats = o.kind == TvCityShapes.Kind.Apartments;
        var p = new WallPlan { door = -1, step = len };
        p.street = Base(CellAt((sg.ax + sg.bx) / 2f + w.nx * 2.5f, (sg.az + sg.bz) / 2f + w.nz * 2.5f)) == WorldCell.Paved;
        p.shops = p.street && !Old && o.kind == TvCityShapes.Kind.TownHouse && !o.row && o.look % 3 != 0 && len >= 3.4f;
        float spacing = hall ? 4.2f : school ? 3.0f : Old ? 2.8f : flats ? 3.0f : 2.4f;
        p.count = (int)((len - 0.6f) / spacing);
        if (p.count < 1 && !hall && len >= 1.9f) p.count = 1;   // a short wall gets its one window, no blank front
        if (p.count < 1) return p;
        p.step = len / p.count;
        // The door: on the street floor, one per wall that is long enough, from the place
        // (a school, a block of flats and a terraced home have doors towards their yard and garden too)
        bool doorHere = (p.street || o.row || school || (flats && len >= 8f)) && len >= 2.2f;
        // (a short bit of front only now and then: a bay with a door in every side looked like a row of booths)
        if (doorHere && p.count == 1 && !o.row && o.rings[0].Count > 4 && TvRandom.Hash((int)(sg.bx + ox) + 31, (int)(sg.bz + oz) + 7) > 0.25f) doorHere = false;
        if (doorHere) p.door = (int)(TvRandom.Hash((int)(sg.ax + ox), (int)(sg.az + oz)) * p.count);
        if (p.door >= 0 && DoorShut(sg.ax + w.ux * p.step * (p.door + 0.5f), sg.az + w.uz * p.step * (p.door + 0.5f), w.nx, w.nz, o.baseY + o.plinth)) p.door = -1;
        return p;
    }

    // The facade of one outside wall
    void Facade(TvMesh m, HouseOutline o, Wall w, int detail, int tile, TvColor wall)
    {
        TvCityShapes.Palette col = o.colour;
        HouseSeg sg = w.sg;
        float len = w.len, y0 = o.baseY, top = o.top, foot = y0 + o.plinth, groundFloor = GroundFloor(o), upper = UpperFloor(o);
        bool hall = o.kind == TvCityShapes.Kind.Hall, school = o.kind == TvCityShapes.Kind.School, flats = o.kind == TvCityShapes.Kind.Apartments;
        var win = WindowLook(o);
        int own = OwnNumber(o);

        // The stone foot, standing out a little, with a sloped edge on top
        PaintOn(TvTownAtlas.Granite);
        TvColor stone = Old ? TvColor.Hex("#c4bcae") : TvColor.Hex("#b9b8b5");
        float outBy = detail == 0 ? 0f : 0.06f;
        WallQuad(m, sg.ax, sg.az, sg.bx, sg.bz, w.nx, w.nz, y0 - 0.4f, foot, stone, outBy);
        PaintOff();
        if (detail > 0)
            Face(m, sg.ax + w.nx * outBy, foot, sg.az + w.nz * outBy, sg.bx + w.nx * outBy, foot, sg.bz + w.nz * outBy, sg.bx, foot + 0.04f, sg.bz, sg.ax, foot + 0.04f, sg.az, 0f, 1f, 0f, stone.Shade(0.8f));

        // What the street floor looks out on: a street or square (shops and doors) or a yard
        float midX = (sg.ax + sg.bx) / 2f + w.nx * 2.5f, midZ = (sg.az + sg.bz) / 2f + w.nz * 2.5f;
        WallPlan plan = PlanOf(o, w);
        bool street = plan.street, shops = plan.shops;
        int count = plan.count, door = plan.door;
        if (count < 1)
        {
            PlainPanel(m, w, 0f, len, foot, top, wall, tile, own);
            if (detail > 0) Cornice(m, o, w, detail);
            return;
        }
        float step = plan.step;

        // ---- The street floor: runs of windows, shop windows, and the door on plain wall ----
        int Sort(int k) => k == door ? 2 : shops && step >= 2.3f ? 1 : 0;
        float first = foot + groundFloor;
        if (o.floors == 1) first = top;
        for (int k = 0; k < count;)
        {
            int sort = Sort(k), to = k + 1;
            while (to < count && Sort(to) == sort) to++;
            if (sort == 2)
            {
                PlainPanel(m, w, step * k, step * to, foot, first, wall, tile, own);
                Door(m, o, w, step * (k + 0.5f), foot, step, detail, street, tile, win.frame, own);
            }
            else
            {
                int style = sort == 1 ? TvTownAtlas.ShopWindow : win.style;
                int frame = sort == 1 ? (o.look % 2 == 0 ? TvTownAtlas.Black : win.frame) : win.frame;
                // (each business its own panel, which says what it sells; far away nothing of that is seen)
                for (int q = k, next; q < to; q = next)
                {
                    next = sort == 1 && detail > 0 ? Math.Min(to, (q / 2 + 1) * 2) : to;
                    float sells = sort == 1 && detail > 0 ? TvTownAtlas.ShopOf(ShopWord(w, q / 2)) : 0f;
                    Panel(m, w, step * q, step * next, foot, first, 0f, wall, TvTownAtlas.Panel(tile, style, frame, own), TvTownAtlas.Measure(step, first - foot), sells + q, sells + next, 0f, 1f);
                }
                if (sort == 1 && detail > 0) for (int q = k; q < to; q++) ShopFront(m, o, w, step * (q + 0.5f), Math.Min(step - 0.35f, 2.6f), foot, q, k, to, step, detail);
            }
            k = to;
        }
        // ---- The storeys above, in one ----
        if (o.floors > 1)
        {
            // Balconies on the yard side of a block of flats, every other window: those have glass doors onto them
            bool balconies = flats && !street && step >= 2.0f && !school;
            // The old town's fronts: here and there a glass door out to a small balcony of stone and iron
            bool small = Old && street && detail > 0 && step >= 1.6f && len >= 3f;
            if (small)
            {
                for (int f = 1; f < o.floors; f++)
                {
                    float y = first + upper * (f - 1);
                    // (not where the street lies so high along the wall that it would hang at a runner's head)
                    bool Here(int b)
                    {
                        if (TvRandom.Hash(o.look + b * 7, f * 13 + 5) >= 0.34f) return false;
                        foreach (float at in new[] { 0.1f, 0.5f, 0.9f })
                            foreach (float away in new[] { 0.4f, 1f })
                                if (y - DeckAt(sg.ax + w.ux * step * (b + at) + w.nx * away, sg.az + w.uz * step * (b + at) + w.nz * away) < 2.2f) return false;
                        return true;
                    }
                    for (int k = 0; k < count;)
                    {
                        bool here = Here(k);
                        int to = k + 1;
                        if (!here) while (to < count && !Here(to)) to++;
                        Panel(m, w, step * k, step * to, y, y + upper, 0f, wall, TvTownAtlas.Panel(tile, here ? TvTownAtlas.OldBalcony : win.style, win.frame, own), TvTownAtlas.Measure(step, upper), k, to, f, f + 1);
                        if (here) IronBalcony(m, w, step * (k + 0.5f), y, Math.Min(1.7f, step - 0.2f), 0.55f, detail);
                        k = to;
                    }
                }
            }
            else if (!balconies)
                Panel(m, w, 0f, len, first, top, 0f, wall, TvTownAtlas.Panel(tile, win.style, win.frame, own), TvTownAtlas.Measure(step, upper), 0f, count, 1f, o.floors);
            else
                for (int k = 0; k < count; k++)
                {
                    bool here = k % 2 == 0;
                    Panel(m, w, step * k, step * (k + 1), first, top, 0f, wall, TvTownAtlas.Panel(tile, here ? TvTownAtlas.BalconyWindow : win.style, win.frame, own),
                          TvTownAtlas.Measure(step, upper), k, k + 1, 1f, o.floors);
                    if (here && detail > 0) for (int f = 1; f < o.floors; f++) Balcony(m, o, w, step * (k + 0.5f), first + upper * (f - 1), Math.Min(3.2f, step * 1.1f), detail);
                }
        }
        if (detail == 0) return;
        Cornice(m, o, w, detail);
        // The band over a street floor with shops
        if (shops) Ledge(m, w, 0f, len, first - 0.16f, first + 0.04f, 0.07f, col.band);
        // The old town: its painted band at the foot of the wall
        if (Old && tile == TvTownAtlas.Plaster)
        {
            PaintOn(TvTownAtlas.Plaster);
            WallQuad(m, sg.ax, sg.az, sg.bx, sg.bz, w.nx, w.nz, foot, foot + 0.72f, col.foot, 0.012f);
            PaintOff();
        }
        // A drainpipe at each end of a long street wall, one at the end of the others, where a gutter runs above it
        bool gutter = o.flat;
        float eaves = 0f;
        if (!o.flat)
            foreach (var e in o.roof.edges)
                if (!e.gable && e.nx * w.nx + e.nz * w.nz > 0.99f && Math.Abs((sg.ax - e.ax) * e.nx + (sg.az - e.az) * e.nz) < 0.3f
                    && (e.ax - midX) * (e.bx - midX) + (e.az - midZ) * (e.bz - midZ) < 7f) { gutter = true; eaves = o.roof.over; break; }
        if (gutter && (street ? len > 6f : len > 4.5f))
        {
            float u1 = len - 0.3f, down = eaves > 0f ? eaves * o.roof.slope : 0f;
            // (not over the door, which stands in the middle of its bit of wall)
            Pipe(m, o, w, u1, eaves, top - down - 0.1f, detail);
            if (street) Pipe(m, o, w, 0.3f, eaves, top - down - 0.1f, detail);
        }
    }

    // Wall without a window, its picture and its weather running on from the panels beside it (2026-12-23: the boards round
    // a door did not meet the wall's). To the shader it is a strip at the very side of a wide window step, away from the window
    static void PlainPanel(TvMesh m, in Wall w, float u0, float u1, float y0, float y1, TvColor c, int tile, int own) =>
        Panel(m, w, u0, u1, y0, y1, 0f, c, TvTownAtlas.Panel(tile, TvTownAtlas.VillaWindow, TvTownAtlas.White, own), TvTownAtlas.Measure(10f, Math.Min(6f, y1 - y0)), 0.01f, 0.012f, 0f, 1f);

    static readonly TvColor Zinc = TvColor.Hex("#7d8386");

    // A drainpipe (2026-12-23: round, from the gutter in to the wall and down to a bend just over the ground; from a
    // little farther off three narrow faces)
    void Pipe(TvMesh m, HouseOutline o, in Wall w, float u, float eaves, float y1, int detail)
    {
        TvColor c = GutterColour(o);
        float r = 0.05f, d0 = 0.04f, d1 = 0.14f, gx = w.sg.ax + w.ux * u + w.nx * 0.2f, gz = w.sg.az + w.uz * u + w.nz * 0.2f;
        float y0 = Math.Max(H(gx, gz), o.baseY - 0.4f) + 0.12f;
        if (y0 > y1 - 1f) return;
        if (detail > 1)
        {
            const int Sides = 6;
            const float R = 0.045f, In = 0.12f;
            float ox = w.sg.ax + w.ux * u, oz = w.sg.az + w.uz * u;
            // The pipe's middle line: out from the wall, and up
            var line = new List<(float d, float y)>();
            if (eaves > 0f) { line.Add((eaves + 0.05f, y1)); line.Add((eaves + 0.05f, y1 - 0.08f)); line.Add((In, y1 - 0.42f)); }
            else line.Add((In, y1));
            line.Add((In, y0 + 0.12f)); line.Add((In + 0.16f, y0));
            for (int k = 0; k + 1 < line.Count; k++)
            {
                var (da, ya) = line[k]; var (db, yb) = line[k + 1];
                for (int i = 0; i < Sides; i++)
                {
                    float a0 = i * 6.2832f / Sides, a1 = a0 + 6.2832f / Sides, am = (a0 + a1) / 2f;
                    float s0 = (float)Math.Cos(a0) * R, t0 = (float)Math.Sin(a0) * R, s1 = (float)Math.Cos(a1) * R, t1 = (float)Math.Sin(a1) * R, sm = (float)Math.Cos(am), tm = (float)Math.Sin(am);
                    if (k == line.Count - 3 && tm < -0.7f) continue;      // (the side towards the wall is never seen)
                    Face(m, ox + w.ux * s0 + w.nx * (da + t0), ya, oz + w.uz * s0 + w.nz * (da + t0), ox + w.ux * s1 + w.nx * (da + t1), ya, oz + w.uz * s1 + w.nz * (da + t1),
                            ox + w.ux * s1 + w.nx * (db + t1), yb, oz + w.uz * s1 + w.nz * (db + t1), ox + w.ux * s0 + w.nx * (db + t0), yb, oz + w.uz * s0 + w.nz * (db + t0),
                            w.ux * sm + w.nx * tm, 0f, w.uz * sm + w.nz * tm, c);
                }
            }
            // The clamps that hold it
            for (float y = y0 + 0.9f; y < y1 - 0.6f; y += 1.9f)
                foreach (float s in new[] { -1f, 0f, 1f })
                {
                    if (s == 0f) WallQuad(m, ox - w.ux * 0.06f, oz - w.uz * 0.06f, ox + w.ux * 0.06f, oz + w.uz * 0.06f, w.nx, w.nz, y, y + 0.045f, c.Shade(0.75f), In + 0.055f);
                    else Face(m, ox + w.ux * 0.06f * s, y, oz + w.uz * 0.06f * s, ox + w.ux * 0.06f * s + w.nx * (In + 0.055f), y, oz + w.uz * 0.06f * s + w.nz * (In + 0.055f),
                              ox + w.ux * 0.06f * s + w.nx * (In + 0.055f), y + 0.045f, oz + w.uz * 0.06f * s + w.nz * (In + 0.055f), ox + w.ux * 0.06f * s, y + 0.045f, oz + w.uz * 0.06f * s, w.ux * s, 0f, w.uz * s, c.Shade(0.75f));
                }
            return;
        }
        float ax = w.sg.ax + w.ux * (u - r), az = w.sg.az + w.uz * (u - r), bx = w.sg.ax + w.ux * (u + r), bz = w.sg.az + w.uz * (u + r);
        WallQuad(m, ax, az, bx, bz, w.nx, w.nz, y0, y1, c, d1);
        WallQuad(m, ax + w.nx * d0, az + w.nz * d0, ax + w.nx * d1, az + w.nz * d1, -w.ux, -w.uz, y0, y1, c);
        WallQuad(m, bx + w.nx * d1, bz + w.nz * d1, bx + w.nx * d0, bz + w.nz * d0, w.ux, w.uz, y0, y1, c);
    }

    // A band along a wall that stands out d: its front, its top and its underside
    static void Ledge(TvMesh m, in Wall w, float u0, float u1, float y0, float y1, float d, TvColor c)
    {
        float ax = w.sg.ax + w.ux * u0, az = w.sg.az + w.uz * u0, bx = w.sg.ax + w.ux * u1, bz = w.sg.az + w.uz * u1;
        float ex = w.nx * d, ez = w.nz * d;
        WallQuad(m, ax, az, bx, bz, w.nx, w.nz, y0, y1, c, d);
        Face(m, ax, y1, az, bx, y1, bz, bx + ex, y1, bz + ez, ax + ex, y1, az + ez, 0f, 1f, 0f, c);
        Face(m, ax, y0, az, bx, y0, bz, bx + ex, y0, bz + ez, ax + ex, y0, az + ez, 0f, -1f, 0f, c);
    }

    // The cornice under the eaves: two steps of moulding on a town house, a plain board on the others
    void Cornice(TvMesh m, HouseOutline o, in Wall w, int detail)
    {
        TvColor c = o.colour.band;
        if (o.kind == TvCityShapes.Kind.TownHouse && !o.row)
        {
            Ledge(m, w, -0.1f, w.len + 0.1f, o.top - 0.42f, o.top - 0.2f, 0.09f, c);
            Ledge(m, w, -0.2f, w.len + 0.2f, o.top - 0.2f, o.top, 0.2f, c);
        }
        else if (o.flat) Ledge(m, w, -0.06f, w.len + 0.06f, o.top - 0.22f, o.top, 0.06f, o.kind == TvCityShapes.Kind.Hall || o.kind == TvCityShapes.Kind.School ? o.colour.roof : c);
        else WallQuad(m, w.sg.ax, w.sg.az, w.sg.bx, w.sg.bz, w.nx, w.nz, o.top - 0.2f, o.top, c, 0.03f);
    }

    // A thin roof out over an entrance: dark sheet metal over a pale ceiling, held by a rod at each end (2026-12-23; the
    // underside was a black slab)
    static void EntranceRoof(TvMesh m, in Wall w, float u, float half, float y, float d, int detail)
    {
        float ax = w.sg.ax + w.ux * (u - half), az = w.sg.az + w.uz * (u - half), bx = w.sg.ax + w.ux * (u + half), bz = w.sg.az + w.uz * (u + half);
        float ex = w.nx * d, ez = w.nz * d, y1 = y + 0.13f;
        WallQuad(m, ax, az, bx, bz, w.nx, w.nz, y, y1, Dark, d);
        PaintOn(TvTownAtlas.SeamMetal);
        Face(m, ax, y1, az, bx, y1, bz, bx + ex, y1, bz + ez, ax + ex, y1, az + ez, 0f, 1f, 0f, Zinc);
        PaintOn(TvTownAtlas.Planks);
        Face(m, ax, y, az, bx, y, bz, bx + ex, y, bz + ez, ax + ex, y, az + ez, 0f, -1f, 0f, Ceiling);
        PaintOff();
        Face(m, ax, y, az, ax + ex, y, az + ez, ax + ex, y1, az + ez, ax, y1, az, -w.ux, 0f, -w.uz, Dark);
        Face(m, bx, y, bz, bx + ex, y, bz + ez, bx + ex, y1, bz + ez, bx, y1, bz, w.ux, 0f, w.uz, Dark);
        if (detail < 2) return;
        foreach (float s in new[] { -1f, 1f })
        {
            // the rod, from the roof's outer edge up to the wall: a flat bar seen from both sides
            float x = w.sg.ax + w.ux * (u + s * (half - 0.12f)), z = w.sg.az + w.uz * (u + s * (half - 0.12f)), rise = d * 0.6f, k = 0.9f;
            foreach (float n in new[] { -1f, 1f })
                Face(m, x, y1 + rise, z, x + ex * k, y1, z + ez * k, x + ex * k, y1 + 0.05f, z + ez * k, x, y1 + rise + 0.05f, z, n * w.ux, 0f, n * w.uz, Dark);
        }
    }

    static readonly TvColor Ceiling = TvColor.Hex("#d8cfbd");
    static readonly TvColor StepStone = TvColor.Hex("#a7a49d"), Dark = TvColor.Hex("#3b3f45");

    float DoorWide(HouseOutline o) => o.kind == TvCityShapes.Kind.Hall ? 3.2f : o.kind == TvCityShapes.Kind.School ? 2.4f : o.kind == TvCityShapes.Kind.Apartments ? 1.5f
        : o.row || o.kind == TvCityShapes.Kind.Villa ? 1.24f : Old ? 1.25f : o.look % 3 == 0 ? 1.75f : 1.3f;
    float DoorHigh(HouseOutline o) => o.kind == TvCityShapes.Kind.Hall ? 3.4f : o.kind == TvCityShapes.Kind.School ? 2.75f : o.kind == TvCityShapes.Kind.Apartments ? 2.6f
        : o.row || o.kind == TvCityShapes.Kind.Villa ? 2.25f : Old ? 2.3f : 2.85f;

    // A door in the middle of its bit of wall, with its step and what stands over it
    void Door(TvMesh m, HouseOutline o, in Wall w, float u, float foot, float step, int detail, bool street, int tile, int frame, int own)
    {
        TvCityShapes.Palette col = o.colour;
        bool school = o.kind == TvCityShapes.Kind.School, flats = o.kind == TvCityShapes.Kind.Apartments, hall = o.kind == TvCityShapes.Kind.Hall;
        int style = hall ? TvTownAtlas.GarageDoor : school ? TvTownAtlas.ShopDoor : flats ? TvTownAtlas.GlassDoor : Old ? TvTownAtlas.PlankDoor : TvTownAtlas.PanelDoor;
        float wd = Math.Min(DoorWide(o), step - 0.1f), ht = DoorHigh(o);
        TvColor leaf = hall ? TvColor.Hex("#8d9294") : col.door;
        Panel(m, w, u - wd / 2f, u + wd / 2f, foot, foot + ht, 0.03f, leaf, TvTownAtlas.Panel(tile, style, Old ? TvTownAtlas.Cream : frame, own), TvTownAtlas.Measure(wd, ht), 0f, 1f, 0f, 1f);
        if (detail == 0) return;
        // The step, and a roof over the entrance of a school, a block of flats or a terraced home
        if (!hall)
        {
            float d = school ? 1.2f : 0.45f, half = wd / 2f + (school ? 0.6f : 0.18f);
            PaintOn(TvTownAtlas.Granite);
            WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, u - half, u + half, foot - 0.32f, foot + 0.01f, 0f, d, StepStone);
            PaintOff();
        }
        // An old town's shop or bar: a small painted sign over its door
        if (Old && street && o.kind == TvCityShapes.Kind.TownHouse && TvRandom.Hash(own * 7 + (int)Math.Floor(w.sg.ax + ox), (int)Math.Floor(w.sg.az + oz)) < 0.3f)
        {
            float half = Math.Min(0.85f, step / 2f);
            SignPanel(m, w, u, half, foot + ht + 0.2f, foot + ht + 0.47f, 0.03f, OldBoards[(own + o.look) % OldBoards.Length],
                      TvTownAtlas.NordicWords + (own * 3 + o.look) % (TvTownAtlas.Words - TvTownAtlas.NordicWords));
        }
        if (school || flats || o.row) EntranceRoof(m, w, u, school ? 2.2f : 1.1f, foot + ht + 0.12f, school ? 2.0f : 1.1f, detail);
        // (the lantern beside it: HouseThings)
    }

    static readonly TvColor[] OldBoards = { TvColor.Hex("#28507c"), TvColor.Hex("#5b3a26"), TvColor.Hex("#e9e2cf"), TvColor.Hex("#2e4a35") };
    static readonly TvColor[] SignBoards =
    {
        TvColor.Hex("#1f2422"), TvColor.Hex("#24402f"), TvColor.Hex("#5a1f1c"), TvColor.Hex("#e6dfcd"), TvColor.Hex("#22354a"), TvColor.Hex("#3b2a1e"), TvColor.Hex("#c9ccc4")
    };

    // The front of a painted board: a word in its middle, as large as the board has room for, and a thin line round it
    static void SignPanel(TvMesh m, in Wall w, float mid, float half, float y0, float y1, float d, TvColor board, int word)
    {
        // (a word's field is eight times as wide as it is high)
        float high = Math.Min((y1 - y0) * 0.92f, (half * 2f - 0.1f) / 8f), wide = high * 8f, above = (y1 - y0) / high / 2f;
        Panel(m, w, mid - half, mid + half, y0, y1, d, board, TvTownAtlas.Sign, word, 0.5f - half / wide, 0.5f + half / wide, 0.5f - above, 0.5f + above);
    }

    // What it says over the business with this number along a wall
    int ShopWord(in Wall w, int own) =>
        ((int)(TvRandom.Hash((int)Math.Floor(w.sg.ax + ox), (int)Math.Floor(w.sg.az + oz)) * TvTownAtlas.NordicWords) + own * 7) % TvTownAtlas.NordicWords;

    // A shop window's own things: the painted board over it, and now and then an awning
    void ShopFront(TvMesh m, HouseOutline o, in Wall w, float u, float sw, float foot, int k, int from, int to, float step, int detail)
    {
        HouseSeg sg = w.sg;
        // One business has two windows beside each other, and one board over them both
        int own = k / 2;
        if (k % 2 == 0 || k == from)
        {
            bool two = k % 2 == 0 && k + 1 < to;
            float mid = two ? u + step / 2f : u, half = Math.Min((two ? step + sw : sw) / 2f, two ? 2.3f : 1.5f);
            TvColor board = SignBoards[(own * 5 + o.look) % SignBoards.Length];
            int word = ShopWord(w, own);
            if (detail == 2) WallBox(m, sg, w.ux, w.uz, w.nx, w.nz, mid - half, mid + half, foot + 2.84f, foot + 3.22f, 0f, 0.07f, board);
            SignPanel(m, w, mid, half, foot + 2.84f, foot + 3.22f, detail == 2 ? 0.075f : 0.05f, board, word);
        }
        if ((own + o.look) % 3 == 1 || !StreetAhead(sg, u, w.ux, w.uz, w.nx, w.nz, 3f)) return;
        // An awning sloping out over the pavement, in stripes
        float x0 = u - sw / 2f - 0.1f, x1 = u + sw / 2f + 0.1f, reach = 1.05f, yb = foot + 2.84f, yf = foot + 2.42f;
        // (not where the pavement climbs so that it would hang at a runner's head: one ran through it there, 2026-12-23)
        for (int q = 0; q <= 2; q++)
        {
            float s = x0 + (x1 - x0) * q / 2f;
            if (yf - 0.2f - H(sg.ax + w.ux * s + w.nx * reach, sg.az + w.uz * s + w.nz * reach) < 2f) return;
        }
        TvColor aw = TvCityShapes.PaletteOf(o.look + own * 3, input.town.style, o.kind).awning, white = TvColor.Hex("#ece8de");
        int stripes = detail == 2 && o.look % 4 != 2 ? Math.Max(3, (int)((x1 - x0) / 0.3f) | 1) : 1;
        for (int q = 0; q < stripes; q++)
        {
            float s0 = x0 + (x1 - x0) * q / stripes, s1 = x0 + (x1 - x0) * (q + 1) / stripes;
            float ax = sg.ax + w.ux * s0, az = sg.az + w.uz * s0, bx = sg.ax + w.ux * s1, bz = sg.az + w.uz * s1, ex = w.nx * reach, ez = w.nz * reach;
            TvColor c = q % 2 == 0 ? aw : white;
            Face(m, ax, yb, az, bx, yb, bz, bx + ex, yf, bz + ez, ax + ex, yf, az + ez, w.nx * 0.37f, 0.93f, w.nz * 0.37f, c);
            WallQuad(m, ax + ex, az + ez, bx + ex, bz + ez, w.nx, w.nz, yf - 0.2f, yf, c.Shade(0.95f));
        }
        {
            float ax = sg.ax + w.ux * x0, az = sg.az + w.uz * x0, bx = sg.ax + w.ux * x1, bz = sg.az + w.uz * x1, ex = w.nx * reach, ez = w.nz * reach;
            Face(m, ax, yb, az, bx, yb, bz, bx + ex, yf, bz + ez, ax + ex, yf, az + ez, -w.nx * 0.37f, -0.93f, -w.nz * 0.37f, aw.Shade(0.55f));
            Tri(m, ax, yb, az, ax + ex, yf, az + ez, ax, yf, az, -w.ux, 0f, -w.uz, aw.Shade(0.9f));
            Tri(m, bx, yb, bz, bx + ex, yf, bz + ez, bx, yf, bz, w.ux, 0f, w.uz, aw.Shade(0.9f));
        }
    }

    // A small balcony of an old house: a stone slab on two brackets, an iron railing round it (drawn by the shader)
    void IronBalcony(TvMesh m, in Wall w, float u, float y, float bw, float depth, int detail)
    {
        PaintOn(TvTownAtlas.Granite);
        WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, u - bw / 2f, u + bw / 2f, y - 0.1f, y + 0.02f, 0f, depth, StepStone);
        if (detail == 2)
            foreach (float s in new[] { -1f, 1f })
                WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, u + s * bw * 0.36f - 0.06f, u + s * bw * 0.36f + 0.06f, y - 0.34f, y - 0.1f, 0f, depth * 0.55f, StepStone.Shade(0.9f), false);
        PaintOff();
        Railing(m, w, u - bw / 2f + 0.03f, u + bw / 2f - 0.03f, y + 0.02f, depth - 0.04f, TvColor.Hex("#2a2d2c"), 1f);
    }

    // An iron railing round a balcony: its front and its two ends (these also from the inside, seen through the front)
    static void Railing(TvMesh m, in Wall w, float u0, float u1, float y, float d, TvColor c, float old)
    {
        const float H = 0.95f;
        Panel(m, w, u0, u1, y, y + H, d, c, TvTownAtlas.Railing, old, 0f, u1 - u0, 0f, H);
        for (int k = 0; k < 4; k++)
        {
            float u = k < 2 ? u0 : u1, side = (k & 1) == 0 ? -1f : 1f;
            // (seen from `side`, the way along it is outwards for -1 and inwards for +1: Panel's winding)
            float from = side < 0f ? 0f : d, to = side < 0f ? d : 0f;
            float x = w.sg.ax + w.ux * u, z = w.sg.az + w.uz * u;
            var e = new Wall { ux = -side * w.nx, uz = -side * w.nz, nx = side * w.ux, nz = side * w.uz, len = d };
            e.sg = new HouseSeg { ax = x + w.nx * from, az = z + w.nz * from, bx = x + w.nx * to, bz = z + w.nz * to };
            Panel(m, e, 0f, d, y, y + H, 0f, c, TvTownAtlas.Railing, old, 0f, d, 0f, H);
        }
    }

    // A balcony: its slab, and a railing of panels in the house's colour (some of frosted glass)
    void Balcony(TvMesh m, HouseOutline o, in Wall w, float u, float y, float bw, int detail)
    {
        TvColor slab = TvColor.Hex("#c9c6bf"), rail = o.look % 4 == 0 ? TvColor.Hex("#a9bcc0") : o.colour.awning.Lerp(new TvColor(255, 255, 255), 0.25f);
        const float D = 1.4f;
        // (every third house has open railings of steel instead of panels)
        if (o.look % 3 == 1)
        {
            PaintOn(TvTownAtlas.Concrete);
            WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, u - bw / 2f, u + bw / 2f, y - 0.14f, y + 0.04f, 0f, D, slab);
            PaintOff();
            Railing(m, w, u - bw / 2f + 0.03f, u + bw / 2f - 0.03f, y + 0.08f, D - 0.04f, o.look % 2 == 0 ? TvColor.Hex("#3a3e40") : TvColor.Hex("#a5a9aa"), 0f);
            return;
        }
        PaintOn(TvTownAtlas.Plaster);
        WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, u - bw / 2f, u + bw / 2f, y - 0.14f, y + 0.04f, 0f, D, slab);
        PaintOff();
        WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, u - bw / 2f, u + bw / 2f, y + 0.12f, y + 1.02f, D - 0.05f, D, rail);
        WallQuad(m, w.sg.ax + w.ux * (u - bw / 2f), w.sg.az + w.uz * (u - bw / 2f), w.sg.ax + w.ux * (u + bw / 2f), w.sg.az + w.uz * (u + bw / 2f), -w.nx, -w.nz, y + 0.12f, y + 1.02f, rail.Shade(0.85f), -(D - 0.05f));
        if (detail < 2) return;
        foreach (float side in new[] { -1f, 1f })
            WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, u + side * (bw / 2f - 0.025f) - 0.025f, u + side * (bw / 2f - 0.025f) + 0.025f, y + 0.12f, y + 1.02f, 0f, D, rail.Shade(0.95f));
    }
}
