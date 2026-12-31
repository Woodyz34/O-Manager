using System;
using System.Collections.Generic;

// The houses of a forest map (2026-12-23, Anders: finer houses that are cheaper to draw): cottages, sheds and barns in the
// town houses' own shader (TvTownLit). Boards or logs under red, grey, black or ochre paint, windows and a plank door drawn
// on the walls by the shader (frames, panes, curtains, a room behind), white corner boards and bargeboards, a roof of
// tiles, felt or metal, a chimney. A cottage is about 60 to 90 triangles; the old ones were boxes, up to 500 of them.
public partial class TvWorldBuilder
{
    TvMesh cabinMesh;

    static readonly (string wall, int tile, int frame, string trim)[] CottageLooks =
    {
        ("#76382d", TvTownAtlas.Boards, TvTownAtlas.White, "#dedbd2"), ("#70352a", TvTownAtlas.Boards, TvTownAtlas.White, "#dedbd2"),
        ("#7a3b2e", TvTownAtlas.LapBoards, TvTownAtlas.White, "#dedbd2"), ("#8f8a80", TvTownAtlas.Boards, TvTownAtlas.White, "#8a857b"),
        ("#4a3b30", TvTownAtlas.LapBoards, TvTownAtlas.Green, "#43362c"), ("#c2a469", TvTownAtlas.Boards, TvTownAtlas.White, "#dedbd2"),
        ("#6d342a", TvTownAtlas.Boards, TvTownAtlas.Black, "#6d342a"), ("#77756f", TvTownAtlas.LapBoards, TvTownAtlas.Red, "#6d6b65")
    };

    // A house round (x, z), its length along (ux, uz): hl, hw half its length and width; y its floor, low the foot of its
    // plinth; eaves over the floor. pitch: the roof's rise per metre, 0 for the house's own.
    void Cottage(float x, float z, float ux, float uz, float hl, float hw, float y, float low, float eaves, float pitch)
    {
        if (cabinMesh == null) cabinMesh = new TvMesh { name = "Town cabins", ranks = new List<float>() };
        TvMesh m = cabinMesh;
        int key = (int)(TvRandom.Hash((int)Math.Floor(MapE(x)), (int)Math.Floor(MapN(z))) * 9973f);
        bool barn = pitch > 0f, small = hl < 2.6f && !barn;
        var look = CottageLooks[barn ? key % 4 : key % CottageLooks.Length];
        TvColor wall = TvColor.Hex(look.wall).Shade(0.94f + 0.12f * (key % 11) / 10f), trim = TvColor.Hex(look.trim);
        int own = key / 7 % 16;
        if (pitch <= 0f) pitch = 0.55f + 0.07f * (key / 3 % 5);
        float rise = Math.Min(hw * pitch, 3.4f), slope = rise / hw, top = y + eaves, ridge = top + rise;
        // Out across the length
        float vx = -uz, vz = ux;
        float X(float u, float v) => x + ux * u + vx * v;
        float Z(float u, float v) => z + uz * u + vz * v;

        // ---- The walls ----
        // Corner to corner with the outside on the right: the front (-v), the gable (+u), the back, the other gable
        float[] cu = { -hl, hl, hl, -hl }, cv = { -hw, -hw, hw, hw };
        bool left = ux * vz - uz * vx > 0f;
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            int a = left ? i : j, b = left ? j : i;
            var sg = new HouseSeg { ax = X(cu[a], cv[a]), az = Z(cu[a], cv[a]), bx = X(cu[b], cv[b]), bz = Z(cu[b], cv[b]) };
            float dx = sg.bx - sg.ax, dz = sg.bz - sg.az, len = (float)Math.Sqrt(dx * dx + dz * dz);
            dx /= len; dz /= len;
            var w = new Wall { sg = sg, ux = dx, uz = dz, nx = dz, nz = -dx, len = len };
            bool gable = (i & 1) == 1, front = i == 0;

            // the plinth of stone, 5 cm out, so 5 cm longer at both ends to meet round the corners
            PaintOn(TvTownAtlas.Granite);
            WallQuad(m, sg.ax - dx * 0.05f, sg.az - dz * 0.05f, sg.bx + dx * 0.05f, sg.bz + dz * 0.05f, w.nx, w.nz, low, y + 0.04f, TvColor.Hex("#a9a7a1"), 0.05f);
            PaintOff();

            float spacing = barn ? 5.5f : 2.5f;
            int count = Math.Max(1, (int)((len - 0.8f) / spacing));
            float step = len / count;
            int door = front ? (small ? 0 : count / 2) : -1;
            // a small hut: the door on the front, a window in one gable or the back; a barn: big doors, few windows
            bool windows = barn ? !gable && key % 3 != 0 : small ? gable && (key + i) % 3 != 0 : !gable || len > 4.2f;
            int style = barn ? TvTownAtlas.HomeWindow : eaves > 2.45f ? TvTownAtlas.VillaWindow : TvTownAtlas.HomeWindow;
            for (int k = 0; k < count;)
            {
                int to = k + 1;
                if (k != door) while (to < count && to != door) to++;
                if (k == door || !windows)
                {
                    PaintOn(look.tile);
                    WallQuad(m, sg.ax + dx * step * k, sg.az + dz * step * k, sg.ax + dx * step * to, sg.az + dz * step * to, w.nx, w.nz, y, top, wall);
                    PaintOff();
                }
                else
                    Panel(m, w, step * k, step * to, y, top, 0f, wall, TvTownAtlas.Panel(look.tile, style, look.frame, own), TvTownAtlas.Measure(step, eaves), k, to, 0f, 1f);
                if (k == door)
                {
                    float wd = barn ? 2.8f : small ? 0.92f : 1.08f, ht = barn ? 3.0f : Math.Min(2.1f, eaves - 0.12f), u = step * (k + 0.5f);
                    TvColor leaf = barn ? wall.Shade(0.8f) : look.trim == look.wall ? wall.Shade(0.7f) : new[] { wall.Shade(0.75f), TvColor.Hex("#40564c"), TvColor.Hex("#5a4634"), TvColor.Hex("#455664") }[key / 5 % 4];
                    Panel(m, w, u - wd / 2f, u + wd / 2f, y, y + ht, 0.03f, leaf, TvTownAtlas.Panel(look.tile, TvTownAtlas.PlankDoor, look.frame, own), TvTownAtlas.Measure(wd, ht), 0f, 1f, 0f, 1f);
                    if (!barn)
                    {
                        PaintOn(TvTownAtlas.Granite);
                        WallBox(m, sg, dx, dz, w.nx, w.nz, u - wd / 2f - 0.2f, u + wd / 2f + 0.2f, Math.Max(low, y - 0.5f), y - 0.02f, 0f, 0.55f, TvColor.Hex("#a7a49d"));
                        PaintOff();
                    }
                }
                k = to;
            }
            // the gable's peak, with a small window high up in a bigger house
            if (gable)
            {
                PaintOn(look.tile);
                Tri(m, sg.ax, top, sg.az, sg.bx, top, sg.bz, (sg.ax + sg.bx) / 2f, ridge, (sg.az + sg.bz) / 2f, w.nx, 0f, w.nz, wall);
                PaintOff();
                if (!barn && hw > 2.4f && rise > 1.7f)
                {
                    float half = Math.Min(0.8f, (rise - 1.15f) / slope * 0.9f);
                    if (half > 0.45f) Panel(m, w, len / 2f - half, len / 2f + half, top - 0.85f, top + 1.15f, 0.012f, wall, TvTownAtlas.Panel(look.tile, TvTownAtlas.HomeWindow, look.frame, own), TvTownAtlas.Measure(half * 2f, 2f), 0f, 1f, 0f, 1f);
                }
            }
            // boards up the corners
            WallQuad(m, sg.ax, sg.az, sg.ax + dx * 0.13f, sg.az + dz * 0.13f, w.nx, w.nz, y, top, trim, 0.025f);
            WallQuad(m, sg.bx - dx * 0.13f, sg.bz - dz * 0.13f, sg.bx, sg.bz, w.nx, w.nz, y, top, trim, 0.025f);
        }

        // ---- The roof: two slopes with a thickness, reaching out over the walls ----
        int cover = barn ? (key % 2 == 0 ? TvTownAtlas.SeamMetal : TvTownAtlas.Pantiles) : small ? (key % 3 == 0 ? TvTownAtlas.Pantiles : TvTownAtlas.Felt) : key % 4 == 1 ? TvTownAtlas.SeamMetal : key % 4 == 3 ? TvTownAtlas.Felt : TvTownAtlas.Pantiles;
        TvColor roof = cover == TvTownAtlas.Pantiles ? (key / 11 % 3 == 0 ? TvColor.Hex("#6a6562") : TvColor.Hex("#a5674e")) : cover == TvTownAtlas.Felt ? TvColor.Hex("#5e605e") : key % 5 < 2 ? TvColor.Hex("#5a5f60") : TvColor.Hex("#7c4a3f");
        float over = barn ? 0.45f : 0.32f, T = 0.13f, e = hl + over, ev = hw + over, ye = top - over * slope;
        float nl = (float)Math.Sqrt(1f + slope * slope);
        foreach (float s in new[] { -1f, 1f })
        {
            float nx = vx * s * slope / nl, ny = 1f / nl, nz = vz * s * slope / nl;
            PaintOn(cover);
            Face(m, X(-e, s * ev), ye + T, Z(-e, s * ev), X(e, s * ev), ye + T, Z(e, s * ev), X(e, 0f), ridge + T, Z(e, 0f), X(-e, 0f), ridge + T, Z(-e, 0f), nx, ny, nz, roof);
            PaintOff();
            // seen from below, the board along the eaves and the ones up the gables
            Face(m, X(-e, s * ev), ye, Z(-e, s * ev), X(e, s * ev), ye, Z(e, s * ev), X(e, 0f), ridge, Z(e, 0f), X(-e, 0f), ridge, Z(-e, 0f), -nx, -ny, -nz, TvColor.Hex("#6b6258"));
            Face(m, X(-e, s * ev), ye, Z(-e, s * ev), X(e, s * ev), ye, Z(e, s * ev), X(e, s * ev), ye + T, Z(e, s * ev), X(-e, s * ev), ye + T, Z(-e, s * ev), vx * s, 0f, vz * s, trim);
            foreach (float g in new[] { -1f, 1f })
                Face(m, X(g * e, s * ev), ye - 0.06f, Z(g * e, s * ev), X(g * e, 0f), ridge - 0.06f, Z(g * e, 0f), X(g * e, 0f), ridge + T + 0.02f, Z(g * e, 0f), X(g * e, s * ev), ye + T + 0.02f, Z(g * e, s * ev), ux * g, 0f, uz * g, trim);
        }
        if (!barn && hl > 2.5f)
        {
            float u = hl * (0.25f + 0.4f * (key / 13 % 5) / 4f) * (key % 2 == 0 ? 1f : -1f), px = X(u, hw * 0.12f), pz = Z(u, hw * 0.12f);
            bool brick = key % 3 != 1;
            Upright(m, px, pz, ux, uz, 0.33f, 0.28f, ridge - hw * 0.3f * slope - 0.2f, ridge + 0.75f, brick ? TvTownAtlas.Brick : TvTownAtlas.Plaster, brick ? Bricks[key % 2 * 3] : new TvColor(208, 202, 190));
            Upright(m, px, pz, ux, uz, 0.39f, 0.34f, ridge + 0.75f, ridge + 0.84f, -1, TvColor.Hex("#4a4b4c"));
        }
    }
}
