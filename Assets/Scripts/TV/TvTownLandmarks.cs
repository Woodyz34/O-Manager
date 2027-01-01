using System;
using System.Collections.Generic;
using MapImport;

// A town's church and town hall (2026-12-23, Anders: finer houses that are cheaper to draw), in the town houses' own shader
// (TvTownLit): plastered or brick walls, tall arched windows, clock faces, belfry openings and doors are drawn by the shader
// on plain rectangles, so a church is about 100 to 200 triangles. Before, they were boxes in one colour each.
// All sizes are in the building's own frame: u along it, v across it, its front on -v (the church's tower or gable on -u).
public partial class TvWorldBuilder
{
    // Where a landmark stands and the mesh it goes into
    readonly struct Site
    {
        public readonly TvMesh m;
        readonly float cx, cz, c, s;
        public Site(TvMesh m, float cx, float cz, float yaw)
        {
            this.m = m; this.cx = cx; this.cz = cz;
            c = (float)Math.Cos(yaw); s = (float)Math.Sin(yaw);
        }
        // (turned as TvMesh.Add turns a shape)
        public float X(float u, float v) => cx + u * c + v * s;
        public float Z(float u, float v) => cz - u * s + v * c;
        public float Dx(float u, float v) => u * c + v * s;
        public float Dz(float u, float v) => -u * s + v * c;

        // The wall from a to b, its outside on the right
        public Wall Side(float u0, float v0, float u1, float v1)
        {
            float ax = X(u0, v0), az = Z(u0, v0), bx = X(u1, v1), bz = Z(u1, v1), dx = bx - ax, dz = bz - az;
            float len = Math.Max(1e-3f, (float)Math.Sqrt(dx * dx + dz * dz));
            return new Wall { ux = dx / len, uz = dz / len, nx = dz / len, nz = -dx / len, len = len, sg = new HouseSeg { ax = ax, az = az, bx = bx, bz = bz } };
        }

        // The four walls of a rectangle: front (-v), +u end, back, -u end
        public Wall[] Around(float u0, float v0, float u1, float v1) => new[] { Side(u0, v0, u1, v0), Side(u1, v0, u1, v1), Side(u1, v1, u0, v1), Side(u0, v1, u0, v0) };

        public void Quad(float u0, float y0, float v0, float u1, float y1, float v1, float u2, float y2, float v2, float u3, float y3, float v3, float nu, float ny, float nv, TvColor col)
        {
            float l = (float)Math.Sqrt(nu * nu + ny * ny + nv * nv);
            Face(m, X(u0, v0), y0, Z(u0, v0), X(u1, v1), y1, Z(u1, v1), X(u2, v2), y2, Z(u2, v2), X(u3, v3), y3, Z(u3, v3), Dx(nu, nv) / l, ny / l, Dz(nu, nv) / l, col);
        }

        public void Three(float u0, float y0, float v0, float u1, float y1, float v1, float u2, float y2, float v2, float nu, float ny, float nv, TvColor col)
        {
            float l = (float)Math.Sqrt(nu * nu + ny * ny + nv * nv);
            Tri(m, X(u0, v0), y0, Z(u0, v0), X(u1, v1), y1, Z(u1, v1), X(u2, v2), y2, Z(u2, v2), Dx(nu, nv) / l, ny / l, Dz(nu, nv) / l, col);
        }
    }

    static readonly TvColor Verdigris = TvColor.Hex("#7c9d8c"), Gilded = TvColor.Hex("#c9a344"), ChurchStone = TvColor.Hex("#b9b3a6");

    // An arched window (or a belfry's louvres when it is dark) standing on a wall, w x h, its sill at y
    static void ArchedWindow(TvMesh m, in Wall w, float u, float y, float width, float height, TvColor stone, bool louvres = false)
    {
        const float Band = 0.16f;
        Panel(m, w, u - width / 2f - Band, u + width / 2f + Band, y - Band, y + height + Band, 0.02f, stone, louvres ? TvTownAtlas.Louvres : TvTownAtlas.ArchWindow, TvTownAtlas.Measure(width, height),
              -width / 2f - Band, width / 2f + Band, -Band, height + Band);
    }

    static void ClockFace(TvMesh m, in Wall w, float u, float y, float r, int hour) =>
        Panel(m, w, u - r, u + r, y - r, y + r, 0.05f, TvColor.Hex("#e9e5da"), TvTownAtlas.Clock, hour, -1f, 1f, -1f, 1f);

    // Plain walls round a rectangle, in one picture
    static void Shell(TvMesh m, Wall[] walls, float y0, float y1, int tile, TvColor c, float d = 0f)
    {
        PaintOn(tile);
        foreach (Wall w in walls)
            WallQuad(m, w.sg.ax - w.ux * d, w.sg.az - w.uz * d, w.sg.bx + w.ux * d, w.sg.bz + w.uz * d, w.nx, w.nz, y0, y1, c, d);
        PaintOff();
    }

    // Two slopes along u, their gables at both ends
    static void Saddle(in Site p, float u0, float u1, float hw, float y, float rise, float over, int tile, TvColor roof, int skin, TvColor wall, TvColor board, float over0)
    {
        float slope = rise / hw, drop = slope * over;
        PaintOn(tile);
        foreach (float s in new[] { -1f, 1f })
            p.Quad(u0 - over0, y - drop, s * (hw + over), u1 + over, y - drop, s * (hw + over), u1 + over, y + rise, 0f, u0 - over0, y + rise, 0f, 0f, 1f, s * slope, roof);
        PaintOff();
        foreach (float s in new[] { -1f, 1f })
        {
            // the eaves from below, and their edge
            p.Quad(u0 - over0, y - drop - 0.1f, s * (hw + over), u1 + over, y - drop - 0.1f, s * (hw + over), u1 + over, y - 0.1f, s * hw, u0 - over0, y - 0.1f, s * hw, 0f, -1f, -s * slope, board.Shade(0.8f));
            p.Quad(u0 - over0, y - drop - 0.1f, s * (hw + over), u1 + over, y - drop - 0.1f, s * (hw + over), u1 + over, y - drop, s * (hw + over), u0 - over0, y - drop, s * (hw + over), 0f, 0f, s, board);
            foreach (float e in new[] { -1f, 1f })
            {
                float u = e < 0f ? u0 - over0 : u1 + over;
                p.Quad(u, y - drop - 0.12f, s * (hw + over), u, y - drop, s * (hw + over), u, y + rise, 0f, u, y + rise - 0.2f, 0f, e, 0f, 0f, board);
            }
        }
        PaintOn(skin);
        p.Three(u0, y, -hw, u0, y, hw, u0, y + rise, 0f, -1f, 0f, 0f, wall);
        p.Three(u1, y, -hw, u1, y, hw, u1, y + rise, 0f, 1f, 0f, 0f, wall);
        PaintOff();
    }

    // Four slopes meeting in a ridge along u (or in a point)
    static void Hipped(in Site p, float cu, float cv, float hl, float hw, float y, float rise, float over, int tile, TvColor roof)
    {
        float l = hl + over, w = hw + over, ridge = Math.Max(0f, l - w);
        PaintOn(tile);
        foreach (float s in new[] { -1f, 1f })
        {
            p.Quad(cu - l, y, cv + s * w, cu + l, y, cv + s * w, cu + ridge, y + rise, cv, cu - ridge, y + rise, cv, 0f, w, s * rise, roof);
            p.Three(cu + s * l, y, cv - w, cu + s * l, y, cv + w, cu + s * ridge, y + rise, cv, s * rise, l - ridge, 0f, roof);
        }
        PaintOff();
    }

    // Eight-sided: from r0 at y0 to r1 at y1 (0: a point)
    static void Eight(in Site p, float cu, float cv, float r0, float y0, float r1, float y1, int tile, TvColor c)
    {
        PaintOn(tile);
        for (int k = 0; k < 8; k++)
        {
            double a0 = (k - 0.5) * Math.PI / 4, a1 = (k + 0.5) * Math.PI / 4, mid = k * Math.PI / 4;
            float c0 = (float)Math.Cos(a0), s0 = (float)Math.Sin(a0), c1 = (float)Math.Cos(a1), s1 = (float)Math.Sin(a1);
            float nu = (float)Math.Cos(mid) * (y1 - y0), nv = (float)Math.Sin(mid) * (y1 - y0), ny = r0 - r1;
            if (r1 < 0.01f) p.Three(cu + r0 * c0, y0, cv + r0 * s0, cu + r0 * c1, y0, cv + r0 * s1, cu, y1, cv, nu, ny, nv, c);
            else p.Quad(cu + r0 * c0, y0, cv + r0 * s0, cu + r0 * c1, y0, cv + r0 * s1, cu + r1 * c1, y1, cv + r1 * s1, cu + r1 * c0, y1, cv + r1 * s0, nu, ny, nv, c);
        }
        PaintOff();
    }

    // A thin upright cross or pole of boxes
    static void Bar(in Site p, float u0, float v0, float u1, float v1, float y0, float y1, TvColor c)
    {
        foreach (Wall w in p.Around(u0, v0, u1, v1)) WallQuad(p.m, w.sg.ax, w.sg.az, w.sg.bx, w.sg.bz, w.nx, w.nz, y0, y1, c);
        p.Quad(u0, y1, v0, u1, y1, v0, u1, y1, v1, u0, y1, v1, 0f, 1f, 0f, c);
    }

    static void Cross(in Site p, float u, float v, float y, float high, TvColor c)
    {
        Bar(p, u - 0.06f, v - 0.06f, u + 0.06f, v + 0.06f, y, y + high, c);
        Bar(p, u - 0.05f, v - high * 0.3f, u + 0.05f, v + high * 0.3f, y + high * 0.62f, y + high * 0.62f + 0.12f, c);
    }

    // Broad steps up to a door on a wall
    static void Stair(TvMesh m, in Wall w, float u, float half, float top)
    {
        PaintOn(TvTownAtlas.Granite);
        for (int s = 0; s < 3; s++)
            WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, u - half - 0.35f * (2 - s), u + half + 0.35f * (2 - s), top - 1.6f, top - 0.17f * (2 - s), 0f, 0.5f + 0.38f * (2 - s), StepStone);
        PaintOff();
    }

    // detail: 2 round the runner, 1 near, 0 far off
    void Landmark(TvMesh m, bool church, float cx, float cz, float len, float wid, float yaw, float ground, float plinth, int look, int detail)
    {
        m.PadUvs(m.VertexCount);
        var p = new Site(m, cx, cz, yaw);
        if (church && Old) StoneChurch(p, len, wid, ground, plinth, look, detail);
        else if (church) NordicChurch(p, len, wid, ground, plinth, look, detail);
        else TownHall(p, len, wid, ground, plinth, look, detail);
        if (m.ranks != null) while (m.ranks.Count < m.VertexCount) m.ranks.Add(0f);
    }

    // A white church: a long nave with tall windows under a steep slate roof, a tower with clocks, louvred openings and a
    // copper spire at one end, a low choir at the other
    void NordicChurch(in Site p, float len, float wid, float ground, float plinth, int look, int detail)
    {
        TvMesh m = p.m;
        float hl = len / 2f, hw = wid / 2f, y = ground + plinth, tower = Math.Min(wid * 0.55f, 7f), th = tower / 2f, from = -hl + tower;
        float eaves = y + Math.Max(6f, wid * 0.55f), rise = hw * 1.15f;
        TvColor[] paints = { TvColor.Hex("#e9e5da"), TvColor.Hex("#e6dcc0"), TvColor.Hex("#e2dfd8") };
        TvColor wall = paints[look % paints.Length], band = wall.Lerp(new TvColor(255, 255, 255), 0.45f), slate = TvColor.Hex("#565a5e");
        Wall[] nave = p.Around(from, -hw, hl, hw), foot = p.Around(-hl, -th, -hl + tower, th);
        Shell(m, nave, ground - 0.8f, y, TvTownAtlas.Granite, ChurchStone, 0.1f);
        Shell(m, foot, ground - 0.8f, y, TvTownAtlas.Granite, ChurchStone, 0.1f);
        Shell(m, nave, y, eaves, TvTownAtlas.Plaster, wall);
        // The nave's tall windows, with a buttress between them
        float nl = hl - from, high = Math.Min(eaves - y - 2.3f, 5.2f);
        int count = Math.Max(2, (int)(nl / 4.2f));
        foreach (int side in new[] { 0, 2 })
            for (int i = 0; i < count; i++)
            {
                ArchedWindow(m, nave[side], nl * (i + 0.5f) / count, y + 1.5f, 1.35f, high, band);
                if (detail > 0 && i > 0)
                {
                    PaintOn(TvTownAtlas.Plaster);
                    Wall w = nave[side];
                    WallBox(m, w.sg, w.ux, w.uz, w.nx, w.nz, nl * i / count - 0.3f, nl * i / count + 0.3f, y, eaves - 0.9f, 0f, 0.35f, band);
                    PaintOff();
                }
            }
        if (detail > 0) foreach (int side in new[] { 0, 2 }) Ledge(m, nave[side], 0f, nl, eaves - 0.5f, eaves - 0.1f, 0.14f, band);
        Saddle(p, from, hl, hw, eaves, rise, 0.35f, TvTownAtlas.Slate, slate, TvTownAtlas.Plaster, wall, band, 0f);
        // The choir: lower and narrower, its end cut off at the corners
        float choir = Math.Min(hw * 0.75f, 4f), cw = hw * 0.62f, ctop = eaves - 1.4f, cut = cw * 0.55f;
        float[] cu = { hl, hl + choir - cut, hl + choir, hl + choir, hl + choir - cut, hl }, cv = { -cw, -cw, -cw + cut, cw - cut, cw, cw };
        for (int k = 0; k < 5; k++)
        {
            Wall w = p.Side(cu[k], cv[k], cu[k + 1], cv[k + 1]);
            PaintOn(TvTownAtlas.Granite); WallQuad(m, w.sg.ax, w.sg.az, w.sg.bx, w.sg.bz, w.nx, w.nz, ground - 0.8f, y, ChurchStone, 0.06f);
            PaintOn(TvTownAtlas.Plaster); WallQuad(m, w.sg.ax, w.sg.az, w.sg.bx, w.sg.bz, w.nx, w.nz, y, ctop, wall);
            PaintOff();
            if (k > 0 && k < 4 && w.len > 1.6f) ArchedWindow(m, w, w.len / 2f, y + 1.5f, 1.0f, ctop - y - 2.4f, band);
            PaintOn(TvTownAtlas.Slate);
            float mu = (cu[k] + cu[k + 1]) / 2f - hl, mv = (cv[k] + cv[k + 1]) / 2f;
            p.Three(cu[k], ctop, cv[k], cu[k + 1], ctop, cv[k + 1], hl, ctop + cw * 0.95f, 0f, k == 0 || k == 4 ? 0f : mu, cw, mv, slate);
            PaintOff();
        }

        float ttop = eaves + rise + 5f;
        ChurchTower(p, -hl + th, 0f, th, y, eaves + rise * 0.55f, ttop, wall, band, look, detail);
        // The door at its foot, a window over it
        Wall front = foot[3];
        Panel(m, front, front.len / 2f - 1.05f, front.len / 2f + 1.05f, y, y + 3.1f, 0.05f, TvColor.Hex("#5b3a26"), TvTownAtlas.Panel(TvTownAtlas.Plaster, TvTownAtlas.PanelDoor, TvTownAtlas.White, look & 15), TvTownAtlas.Measure(2.1f, 3.1f), 0f, 1f, 0f, 1f);
        ArchedWindow(m, front, front.len / 2f, y + 4.0f, 1.0f, 2.2f, band);
        if (detail > 0) Stair(m, front, front.len / 2f, 1.3f, y);
    }

    // A church's tower round (tu, tv) from y up: plaster with light corners, a ledge at each stage, clocks and louvres, and
    // the spire: a square foot of copper, eight sides up to a gilded ball and cross
    void ChurchTower(in Site p, float tu, float tv, float th, float y, float mid, float ttop, TvColor wall, TvColor band, int look, int detail)
    {
        TvMesh m = p.m;
        Wall[] foot = p.Around(tu - th, tv - th, tu + th, tv + th);
        Shell(m, foot, y, ttop, TvTownAtlas.Plaster, wall);
        int hour = look % 12;
        for (int k = 0; k < 4; k++)
        {
            Wall w = foot[k];
            foreach (float s in new[] { -0.62f, 0.62f }) ArchedWindow(m, w, w.len / 2f + s * Math.Min(1.3f, th * 0.5f), ttop - 3.2f, 0.75f, 2.1f, band, true);
            ClockFace(m, w, w.len / 2f, ttop - 4.7f, Math.Min(0.95f, th * 0.42f), hour);
            if (detail > 0)
            {
                Ledge(m, w, -0.18f, w.len + 0.18f, ttop - 0.35f, ttop + 0.05f, 0.22f, band);
                if (mid > y) Ledge(m, w, -0.08f, w.len + 0.08f, mid, mid + 0.25f, 0.1f, band);
                foreach (float u in new[] { 0f, w.len - 0.55f })
                    WallQuad(m, w.sg.ax + w.ux * u, w.sg.az + w.uz * u, w.sg.ax + w.ux * (u + 0.55f), w.sg.az + w.uz * (u + 0.55f), w.nx, w.nz, y, ttop - 0.35f, band, 0.04f);
            }
        }
        float spire = Math.Max(9f, th * 3.8f);
        Hipped(p, tu, tv, th, th, ttop + 0.05f, th * 1.1f, 0.25f, TvTownAtlas.SeamMetal, Verdigris);
        Eight(p, tu, tv, th * 0.72f, ttop + 0.1f, 0f, ttop + spire, TvTownAtlas.SeamMetal, Verdigris);
        Eight(p, tu, tv, 0.24f, ttop + spire - 0.25f, 0.24f, ttop + spire + 0.2f, TvTownAtlas.Plaster, Gilded);
        Cross(p, tu, tv, ttop + spire + 0.1f, 1.8f, Gilded);
    }

    // The old town's church: a whitewashed nave with corners of granite, its front carried up to a bell gable with two arches
    void StoneChurch(in Site p, float len, float wid, float ground, float plinth, int look, int detail)
    {
        TvMesh m = p.m;
        float hl = len / 2f, hw = wid / 2f, y = ground + plinth, eaves = y + Math.Max(6.5f, wid * 0.6f), rise = hw * 0.5f;
        TvColor wall = TvColor.Hex("#e9e4d6"), stone = TvColor.Hex("#a39c8e"), tiles = TvColor.Hex("#b4633f");
        Wall[] nave = p.Around(-hl, -hw, hl, hw);
        Shell(m, nave, ground - 0.8f, y + 0.7f, TvTownAtlas.Granite, stone, 0.06f);
        Shell(m, nave, y + 0.7f, eaves, TvTownAtlas.Plaster, wall);
        for (int k = 0; k < 4; k++)
        {
            Wall w = nave[k];
            PaintOn(TvTownAtlas.Granite);
            foreach (float u in new[] { -0.05f, w.len - 0.6f })
                WallQuad(m, w.sg.ax + w.ux * u, w.sg.az + w.uz * u, w.sg.ax + w.ux * (u + 0.65f), w.sg.az + w.uz * (u + 0.65f), w.nx, w.nz, y + 0.7f, eaves, stone, 0.05f);
            PaintOff();
        }
        int count = Math.Max(2, (int)(len / 5f));
        foreach (int side in new[] { 0, 2 })
        {
            for (int i = 0; i < count; i++) ArchedWindow(m, nave[side], len * (i + 0.5f) / count, eaves - 3.4f, 0.85f, 2.3f, stone);
            if (detail > 0) Ledge(m, nave[side], 0f, len, eaves - 0.35f, eaves - 0.08f, 0.14f, stone);
        }
        ArchedWindow(m, nave[1], wid / 2f, eaves - 3.2f, 1.1f, 2.6f, stone);
        Saddle(p, -hl, hl, hw, eaves, rise, 0.35f, TvTownAtlas.BarrelTiles, tiles, TvTownAtlas.Plaster, wall, stone, 0f);

        // The front: a gable standing up past the roof, and the bells' own little gable on it
        Wall front = nave[3];
        float gable = eaves + rise + 0.5f, bw = Math.Min(hw * 0.55f, 2.4f), bh = 3.4f, thick = 0.75f;
        PaintOn(TvTownAtlas.Plaster);
        foreach (float s in new[] { -1f, 1f })
        {
            float u = s < 0f ? -hl - 0.03f : -hl + thick;
            p.Quad(u, eaves, -hw, u, eaves, hw, u, gable, bw, u, gable, -bw, s, 0f, 0f, wall);
        }
        PaintOff();
        PaintOn(TvTownAtlas.Granite);
        foreach (float s in new[] { -1f, 1f })
            p.Quad(-hl - 0.12f, eaves, s * hw, -hl + thick, eaves, s * hw, -hl + thick, gable, s * bw, -hl - 0.12f, gable, s * bw, 0f, hw - bw, s * (gable - eaves), stone);
        PaintOff();
        Wall[] bells = p.Around(-hl - 0.03f, -bw, -hl + thick, bw);
        Shell(m, bells, gable, gable + bh, TvTownAtlas.Plaster, wall);
        foreach (int side in new[] { 1, 3 })
        {
            foreach (float s in new[] { -0.45f, 0.45f }) ArchedWindow(m, bells[side], bw + s * bw, gable + 0.7f, Math.Min(0.9f, bw * 0.5f), 1.9f, stone, true);
            Ledge(m, bells[side], -0.1f, bw * 2f + 0.1f, gable + bh - 0.1f, gable + bh + 0.12f, 0.12f, stone);
        }
        var top = new Site(m, p.X(-hl + thick / 2f, 0f), p.Z(-hl + thick / 2f, 0f), 0f);
        Shell(m, new[] { bells[0], bells[2] }, gable + bh, gable + bh + 0.05f, TvTownAtlas.Plaster, wall);
        PaintOn(TvTownAtlas.Plaster);
        foreach (float s in new[] { -1f, 1f })
        {
            float u = s < 0f ? -hl - 0.03f : -hl + thick;
            p.Three(u, gable + bh, -bw, u, gable + bh, bw, u, gable + bh + bw * 0.55f, 0f, s, 0f, 0f, wall);
        }
        PaintOff();
        PaintOn(TvTownAtlas.Granite);
        foreach (float s in new[] { -1f, 1f })
            p.Quad(-hl - 0.15f, gable + bh, s * (bw + 0.12f), -hl + thick + 0.12f, gable + bh, s * (bw + 0.12f), -hl + thick + 0.12f, gable + bh + bw * 0.6f, 0f, -hl - 0.15f, gable + bh + bw * 0.6f, 0f, 0f, bw, s * bw * 0.6f, stone);
        PaintOff();
        Cross(top, 0f, 0f, gable + bh + bw * 0.55f, 1.3f, TvColor.Hex("#2b2d2e"));
        // The door in its frame of granite, a window over it
        Panel(m, front, hw - 1.15f, hw + 1.15f, y, y + 3.3f, 0.1f, TvColor.Hex("#6b4630"), TvTownAtlas.Panel(TvTownAtlas.Granite, TvTownAtlas.PlankDoor, TvTownAtlas.Cream, look & 15), TvTownAtlas.Measure(2.3f, 3.3f), 0f, 1f, 0f, 1f);
        ArchedWindow(m, front, hw, y + 4.2f, 1.2f, Math.Max(1.6f, eaves - y - 5f), stone);
        if (detail > 0) Stair(m, front, hw, 1.6f, y);
    }

    // The town hall: two tall floors of brick (whitewashed in the old town) with bands of light stone, a broad stair, a
    // hipped copper or tiled roof and a clock tower over the middle
    void TownHall(in Site p, float len, float wid, float ground, float plinth, int look, int detail)
    {
        TvMesh m = p.m;
        float hl = len / 2f, hw = wid / 2f, y = ground + plinth, floor = 4.3f, top = y + floor * 2f;
        TvColor[] bricks = { TvColor.Hex("#9a5a45"), TvColor.Hex("#8d5140"), TvColor.Hex("#b08a5c") };
        TvColor wall = Old ? TvColor.Hex("#e8e2d2") : bricks[look % bricks.Length], stone = Old ? TvColor.Hex("#a39c8e") : TvColor.Hex("#d9d1bf");
        int skin = Old ? TvTownAtlas.Plaster : TvTownAtlas.Brick, own = look & 15, frame = Old ? TvTownAtlas.Brown : TvTownAtlas.White;
        Wall[] walls = p.Around(-hl, -hw, hl, hw);
        Shell(m, walls, ground - 0.8f, y + 0.3f, TvTownAtlas.Granite, ChurchStone, 0.08f);
        for (int k = 0; k < 4; k++)
        {
            Wall w = walls[k];
            int count = Math.Max(1, (int)(w.len / 2.9f));
            if (k == 0 && count % 2 == 0 && count > 1) count--;          // a door in the middle of the front
            float step = w.len / count;
            Panel(m, w, 0f, w.len, y, y + floor, 0f, wall, TvTownAtlas.Panel(skin, Old ? TvTownAtlas.OldWindow : TvTownAtlas.TownWindow, frame, own), TvTownAtlas.Measure(step, floor), 0f, count, 0f, 1f);
            Panel(m, w, 0f, w.len, y + floor, top, 0f, wall, TvTownAtlas.Panel(skin, TvTownAtlas.TallWindow, frame, own), TvTownAtlas.Measure(step, floor), 0f, count, 1f, 2f);
            if (detail == 0) continue;
            Ledge(m, w, -0.08f, w.len + 0.08f, y + floor - 0.12f, y + floor + 0.16f, 0.1f, stone);
            Ledge(m, w, -0.35f, w.len + 0.35f, top - 0.3f, top + 0.05f, 0.35f, stone);
            PaintOn(TvTownAtlas.Granite);
            foreach (float u in new[] { -0.05f, w.len - 0.6f })
                WallQuad(m, w.sg.ax + w.ux * u, w.sg.az + w.uz * u, w.sg.ax + w.ux * (u + 0.65f), w.sg.az + w.uz * (u + 0.65f), w.nx, w.nz, y + 0.3f, top - 0.3f, stone, 0.05f);
            PaintOff();
        }
        // The door, framed in stone, under a balcony
        Wall front = walls[0];
        PaintOn(TvTownAtlas.Granite);
        WallQuad(m, front.sg.ax + front.ux * (hl - 1.5f), front.sg.az + front.uz * (hl - 1.5f), front.sg.ax + front.ux * (hl + 1.5f), front.sg.az + front.uz * (hl + 1.5f), front.nx, front.nz, y, y + 3.75f, stone, 0.06f);
        PaintOff();
        Panel(m, front, hl - 1.1f, hl + 1.1f, y, y + 3.3f, 0.1f, TvColor.Hex("#5a3a28"), TvTownAtlas.Panel(skin, TvTownAtlas.PanelDoor, TvTownAtlas.Cream, own), TvTownAtlas.Measure(2.2f, 3.3f), 0f, 1f, 0f, 1f);
        if (detail > 0)
        {
            Stair(m, front, hl, 1.6f, y);
            IronBalcony(m, front, hl, y + floor + 0.1f, 3.2f, 0.95f, detail);
        }
        float rise = Math.Min(hw * 0.7f, 5f);
        Hipped(p, 0f, 0f, hl, hw, top + 0.05f, rise, 0.35f, Old ? TvTownAtlas.BarrelTiles : TvTownAtlas.SeamMetal, Old ? TvColor.Hex("#b4633f") : Verdigris);
        HallTower(p, 0f, 0f, Math.Min(4.4f, wid * 0.4f) / 2f, top, top + rise + 5.2f, skin, wall, stone, look, detail);
        if (detail < 2 || Old) return;
        // Two flags out from the front
        foreach (float s in new[] { -0.55f, 0.55f })
        {
            var b = new TvShapeBuilder(random);
            TvCityShapes.FlagOnWall(b);
            m.Add(b.Done(), p.X(s * hl, -hw), y + 5.2f, p.Z(s * hl, -hw), 1f, 1f, 1f, (float)Math.Atan2(-p.Dz(1f, 0f), p.Dx(1f, 0f)));
        }
    }

    // The town hall's tower, with a clock on every side and a pointed roof
    void HallTower(in Site p, float tu, float tv, float t, float top, float ttop, int skin, TvColor wall, TvColor stone, int look, int detail)
    {
        TvMesh m = p.m;
        Wall[] tower = p.Around(tu - t, tv - t, tu + t, tv + t);
        Shell(m, tower, top, ttop, skin, wall);
        foreach (Wall w in tower)
        {
            ClockFace(m, w, t, ttop - 1.5f, Math.Min(1.0f, t * 0.62f), look % 12);
            ArchedWindow(m, w, t, ttop - 4.6f, Math.Min(0.8f, t * 0.6f), 1.7f, stone, true);
            if (detail > 0) Ledge(m, w, -0.2f, w.len + 0.2f, ttop - 0.2f, ttop + 0.05f, 0.2f, stone);
        }
        Hipped(p, tu, tv, t, t, ttop + 0.05f, 1.1f, 0.3f, TvTownAtlas.SeamMetal, Verdigris);
        Eight(p, tu, tv, t * 0.62f, ttop + 0.4f, t * 0.55f, ttop + 1.9f, TvTownAtlas.SeamMetal, Verdigris.Shade(0.92f));
        Eight(p, tu, tv, t * 0.8f, ttop + 1.9f, 0f, ttop + 5.6f, TvTownAtlas.SeamMetal, Verdigris);
        Bar(p, tu - 0.05f, tv - 0.05f, tu + 0.05f, tv + 0.05f, ttop + 5.4f, ttop + 7f, Gilded);
    }

    // ---- On the map's own outline (2027-01-01, Anders: "alla byggnader ska vara exakt") ----
    // The walls stand on the outline and the roof is over it, as on every other house (BuildHouse); the landmark has its own
    // windows, its door and a tower that stands inside the walls and rises through the roof.

    static bool IsLandmark(HouseOutline o) => o.kind == TvCityShapes.Kind.Church || o.kind == TvCityShapes.Kind.TownHall;

    // The smallest rectangle round the outline, along one of its walls
    static (float cx, float cz, float ux, float uz, float hl, float hw) LandmarkFit(HouseOutline o)
    {
        var best = (0f, 0f, 1f, 0f, 1f, 1f);
        float least = float.MaxValue;
        foreach (HouseSeg a in o.rings[0])
        {
            float dx = a.bx - a.ax, dz = a.bz - a.az, l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (l < 1f) continue;
            dx /= l; dz /= l;
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            foreach (HouseSeg b in o.rings[0])
            {
                float u = b.ax * dx + b.az * dz, v = -b.ax * dz + b.az * dx;
                u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
            }
            float size = (u1 - u0) * (v1 - v0);
            if (size >= least - 0.01f) continue;
            least = size;
            float mu = (u0 + u1) / 2f, mv = (v0 + v1) / 2f, hl = (u1 - u0) / 2f, hw = (v1 - v0) / 2f;
            best = (mu * dx - mv * dz, mu * dz + mv * dx, hl >= hw ? dx : -dz, hl >= hw ? dz : dx, Math.Max(hl, hw), Math.Min(hl, hw));
        }
        return best;
    }

    (int tile, TvColor color) LandmarkSkin(HouseOutline o)
    {
        TvColor[] paints = { TvColor.Hex("#e9e5da"), TvColor.Hex("#e6dcc0"), TvColor.Hex("#e2dfd8") }, bricks = { TvColor.Hex("#9a5a45"), TvColor.Hex("#8d5140"), TvColor.Hex("#b08a5c") };
        int k = (o.look % 3 + 3) % 3;
        if (Old) return (TvTownAtlas.Plaster, TvColor.Hex("#e9e4d6"));
        return o.kind == TvCityShapes.Kind.Church ? (TvTownAtlas.Plaster, paints[k]) : (TvTownAtlas.Brick, bricks[k]);
    }

    TvColor LandmarkBand(HouseOutline o) => Old ? TvColor.Hex("#a39c8e") : o.kind == TvCityShapes.Kind.Church ? LandmarkSkin(o).color.Lerp(new TvColor(255, 255, 255), 0.45f) : TvColor.Hex("#d9d1bf");

    // The wall with the main door: a long one towards a street or square, a church's rather at its end
    HouseSeg LandmarkFront(HouseOutline o)
    {
        var f = LandmarkFit(o);
        HouseSeg best = o.rings[0][0];
        float most = float.MinValue;
        foreach (HouseSeg sg in o.rings[0])
        {
            float dx = sg.bx - sg.ax, dz = sg.bz - sg.az, l = (float)Math.Sqrt(dx * dx + dz * dz);
            if (sg.other > 0 || l < 2.6f) continue;
            bool street = Base(CellAt((sg.ax + sg.bx) / 2f + dz / l * 2.5f, (sg.az + sg.bz) / 2f - dx / l * 2.5f)) == WorldCell.Paved;
            bool end = Math.Abs(dx * f.ux + dz * f.uz) / l < 0.5f;
            float score = (street ? 1f : 0f) + l / (2f * f.hl) + (o.kind == TvCityShapes.Kind.Church && end ? 2f : 0f);
            if (score > most) { most = score; best = sg; }
        }
        return best;
    }

    void LandmarkWall(TvMesh m, HouseOutline o, in Wall w, int detail)
    {
        var skin = LandmarkSkin(o);
        TvColor band = LandmarkBand(o);
        float y = o.baseY + o.plinth, top = o.top, len = w.len;
        HouseSeg f = LandmarkFront(o);
        bool front = f.ax == w.sg.ax && f.az == w.sg.az && f.bx == w.sg.bx && f.bz == w.sg.bz, church = o.kind == TvCityShapes.Kind.Church;
        int hour = o.look & 15;
        PaintOn(TvTownAtlas.Granite);
        WallQuad(m, w.sg.ax, w.sg.az, w.sg.bx, w.sg.bz, w.nx, w.nz, o.baseY - 0.8f, y + (church ? 0f : 0.3f), ChurchStone, 0.06f);
        PaintOff();
        if (church)
        {
            PaintOn(skin.tile);
            WallQuad(m, w.sg.ax, w.sg.az, w.sg.bx, w.sg.bz, w.nx, w.nz, y, top, skin.color);
            PaintOff();
            float high = Math.Min(top - y - 2.3f, 5.2f);
            int count = len < 2.2f ? 0 : Math.Max(1, (int)(len / 4.2f));
            if (front && count % 2 == 0) count++;
            if (front && len / count < 2.4f) count = 1;
            for (int i = 0; i < count; i++)
                if (!front || i != count / 2) ArchedWindow(m, w, len * (i + 0.5f) / count, y + 1.5f, 1.35f, high, band);
        }
        else
        {
            int count = Math.Max(1, (int)(len / 2.9f));
            if (front && count % 2 == 0 && count > 1) count--;
            float step = len / count, floor = (top - y) / 2f;
            if (len < 1.6f)
            {
                PaintOn(skin.tile);
                WallQuad(m, w.sg.ax, w.sg.az, w.sg.bx, w.sg.bz, w.nx, w.nz, y, top, skin.color);
                PaintOff();
            }
            else
            {
                int frame = Old ? TvTownAtlas.Brown : TvTownAtlas.White;
                Panel(m, w, 0f, len, y, y + floor, 0f, skin.color, TvTownAtlas.Panel(skin.tile, Old ? TvTownAtlas.OldWindow : TvTownAtlas.TownWindow, frame, hour), TvTownAtlas.Measure(step, floor), 0f, count, 0f, 1f);
                Panel(m, w, 0f, len, y + floor, top, 0f, skin.color, TvTownAtlas.Panel(skin.tile, TvTownAtlas.TallWindow, frame, hour), TvTownAtlas.Measure(step, floor), 0f, count, 1f, 2f);
            }
            if (detail > 0) Ledge(m, w, 0f, len, y + floor - 0.12f, y + floor + 0.16f, 0.1f, band);
        }
        if (detail > 0) Ledge(m, w, 0f, len, top - 0.4f, top - 0.05f, 0.14f, band);
        if (!front) return;
        // The door in its frame, and the steps up to it
        float u = len / 2f, half = Math.Min(1.05f, len / 2f - 0.25f);
        PaintOn(TvTownAtlas.Granite);
        WallQuad(m, w.sg.ax + w.ux * (u - half - 0.25f), w.sg.az + w.uz * (u - half - 0.25f), w.sg.ax + w.ux * (u + half + 0.25f), w.sg.az + w.uz * (u + half + 0.25f), w.nx, w.nz, y, y + 3.5f, band, 0.06f);
        PaintOff();
        Panel(m, w, u - half, u + half, y, y + 3.1f, 0.1f, TvColor.Hex("#5b3a26"), TvTownAtlas.Panel(skin.tile, TvTownAtlas.PanelDoor, church ? TvTownAtlas.White : TvTownAtlas.Cream, hour), TvTownAtlas.Measure(2f * half, 3.1f), 0f, 1f, 0f, 1f);
        if (church && top - y > 7.2f) ArchedWindow(m, w, u, y + 4.3f, 1.0f, 1.9f, band);
        if (detail > 0) Stair(m, w, u, half + 0.25f, y);
    }

    void LandmarkTower(TvMesh m, HouseOutline o, int detail)
    {
        m.PadUvs(m.VertexCount);
        var f = LandmarkFit(o);
        var p = new Site(m, f.cx, f.cz, (float)Math.Atan2(-f.uz, f.ux));
        bool church = o.kind == TvCityShapes.Kind.Church;
        // Metres from a place inside the walls to the nearest of them; under 0 outside
        float Room(float u, float v)
        {
            float x = p.X(u, v), z = p.Z(u, v), d = 99f;
            bool inside = false;
            foreach (var ring in o.rings)
                foreach (HouseSeg sg in ring)
                {
                    d = Math.Min(d, DistSeg(x, z, sg.ax, sg.az, sg.bx, sg.bz, out _, out _));
                    if (sg.az > z != sg.bz > z && x < sg.ax + (z - sg.az) / (sg.bz - sg.az) * (sg.bx - sg.ax)) inside = !inside;
                }
            return inside ? d : -d;
        }
        float half = church ? Math.Min(f.hw * 1.1f, 7f) / 2f : Math.Min(4.4f, f.hw * 0.8f) / 2f;
        // A church's tower right inside the wall with the door, the town hall's over the middle; where the walls leave
        // no room there, the nearest place with the most
        HouseSeg g = LandmarkFront(o);
        float gx = (g.ax + g.bx) / 2f - f.cx, gz = (g.az + g.bz) / 2f - f.cz, gu = gx * f.ux + gz * f.uz, gv = -gx * f.uz + gz * f.ux;
        float tu = 0f, tv = 0f, room = -1f, best = float.MinValue;
        for (float u = -f.hl + 0.25f; u < f.hl; u += 0.5f)
            for (float v = -f.hw + 0.25f; v < f.hw; v += 0.5f)
            {
                float r = Room(u, v);
                if (r <= 0.3f) continue;
                float du = church ? u - gu : u, dv = church ? v - gv : v;
                float score = Math.Min(r, half + 0.1f) * 6f - (float)Math.Sqrt(du * du + dv * dv);
                if (score > best) { best = score; tu = u; tv = v; room = r; }
            }
        if (room < 0.9f) return;
        half = Math.Min(half, room - 0.05f);
        float rise = o.flat || o.roof == null ? 0f : Math.Min(f.hw * o.roof.slope, church ? 9f : 5f);
        var skin = LandmarkSkin(o);
        int look = (o.look % 60 + 60) % 60;
        if (church && !Old) ChurchTower(p, tu, tv, half, o.top, 0f, o.top + rise + 5f, skin.color, LandmarkBand(o), look, detail);
        else HallTower(p, tu, tv, half, o.top, o.top + rise + 5.2f, skin.tile, skin.color, LandmarkBand(o), look, detail);
        if (m.ranks != null) while (m.ranks.Count < m.VertexCount) m.ranks.Add(0f);
    }
}
