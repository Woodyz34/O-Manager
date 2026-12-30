using System;
using System.Collections.Generic;

// The pictures of the forest's texture atlas (Resources/Textures/TvForestAtlas.png, painted by Docs/forest_atlas.py):
// 8 x 8 tiles of 512 px (the plants rendered by Docs/plant_tiles.py), each with 16 px padding round its picture. A textured corner carries u, v (0..1 over the
// tile's picture; bark and stone repeat past 1) and the tile's number. The shader (TvAtlasLit) cuts the leaves, needles
// and stems out of their tile by its alpha. Tiles 0-4 are bark, 20-24 stone and wood, 25-31 the town's walls, roofs and windows; 5-19 are leaves and plants.
public static class TvAtlas
{
    public const int PerSide = 8;
    public const float Padding = 16f / 512f;

    public const int PineBarkLow = 0, PineBarkHigh = 1, SpruceBark = 2, BirchBark = 3, BeechBark = 4,
        PineNeedles = 5, SpruceSpray = 6, BirchLeaves = 7, BroadLeaves = 8, Bilberry = 9, Grass = 10, Fern = 11,
        Heather = 12, Litter = 13, StumpTop = 14, DeadTwigs = 15, Lingonberry = 16, Sedge = 17, Juniper = 18, Flowers = 19,
        Granite = 20, CliffRock = 21, DeadWood = 22, PathSoil = 23,
        // 2026-12-23: four small pictures of moss shoots (Docs/plant_tiles.py, moss_sprigs), which the 3D moss is built of
        MossSprigs = 24,
        Plaster = 25, Brick = 26, WoodPanel = 27, RoofTiles = 28, MetalSheet = 29, Concrete = 30, Glass = 31,
        BilberryTop = 33, LichenTop = 34, PineBarkLow2 = 35,
        // 2026-11-25 (Anders' photos of clear-cuts and heather): logging slash, a heather bush from above, churned soil
        Slash = 36, Nettle = 47 /* 2026-12-26 */, HeatherTop = 37, Soil = 38, ReindeerLichen = 39,
        // 2026-11-25 (Anders: bilberry was still pictures, not 3D): sprigs, four in a tile, that the 3D undergrowth is
        // built of (TvUndergrowth): bilberry, lingonberry, heather, crowberry; in 63 grass, moss, raspberry, wood sorrel
        SprigsLow = 40,
        // 2026-12-23: rendered from real models (Docs/plant_tiles.py). 43-46 are kept for solid things, 47-63 are plants
        // (cut out, lit through, moving in the wind, under the snow from 49 on: TvAtlasLit)
        SpruceHang = 48, Rowan = 49, Crowberry = 50, BogShrub = 51, MossFringe = 52, Herbs = 53, Meadow = 54, LingonTop = 55, CrowTop = 56,
        Fireweed = 57, Raspberry = 58, Reed = 59, Bracken = 60, Horsetail = 61,
        // the leaves and blades of the 3D undergrowth (TvUndergrowth, Docs/leaf_sheet.py); solid, never cut out
        LeafSheet = 62, SprigsHigh = 63;

    // Where a plant's picture is empty at its edges (Docs/plant_trims.py writes this table): its bottom and top v, the left
    // and right u at the bottom, and at the top; then the same at the bottom, half-way up (v = 0.5) and at the top for a card
    // with a corner there too (2026-12-23). The cards leave those parts out (Card below)
    public static readonly System.Collections.Generic.Dictionary<int, float[]> Trims = new System.Collections.Generic.Dictionary<int, float[]>
    {
        // <trims>
        { 5, new[] { 0f, 0.967f, 0.23f, 0.92f, 0.000301f, 0.997f, 0.392f, 0.54f, 0.0602f, 1f, 0.107f, 0.903f } },
        { 6, new[] { 0f, 0.931f, 0.11f, 0.79f, 0.00377f, 0.968f, 0.251f, 0.691f, 0f, 0.952f, 0.18f, 0.888f } },
        { 7, new[] { 0f, 0.894f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0.289f, 0.736f } },
        { 8, new[] { 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f } },
        { 9, new[] { 0f, 0.79f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0.179f, 1f } },
        { 10, new[] { 0f, 0.879f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f } },
        { 11, new[] { 0f, 0.948f, 0f, 1f, 0.187f, 0.746f, 0.364f, 0.656f, 0f, 0.993f, 0.456f, 0.592f } },
        { 12, new[] { 0f, 0.763f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f } },
        { 16, new[] { 0f, 0.936f, 0.02f, 1f, 0.004f, 1f, 0.145f, 1f, 0.00625f, 1f, 0.169f, 1f } },
        { 17, new[] { 0f, 0.946f, 0f, 0.98f, 0f, 0.999f, 0.161f, 0.837f, 0f, 0.989f, 0f, 1f } },
        { 18, new[] { 0f, 0.992f, 0f, 0.61f, 0.319f, 0.9f, 0.486f, 0.525f, 0.0194f, 0.805f, 0.409f, 0.716f } },
        { 19, new[] { 0f, 0.925f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0.0167f, 0.879f } },
        { 47, new[] { 0f, 0.904f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f } },
        { 48, new[] { 0.154f, 0.977f, 0f, 0.98f, 0f, 0.998f, 0.131f, 0.626f, 0f, 0.984f, 0f, 1f } },
        { 49, new[] { 0f, 0.979f, 0.03f, 1f, 0.00132f, 1f, 0.121f, 0.862f, 0f, 1f, 0.0415f, 1f } },
        { 50, new[] { 0f, 0.886f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f } },
        { 51, new[] { 0f, 0.881f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f } },
        { 52, new[] { 0f, 0.811f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0.118f, 0.889f } },
        { 54, new[] { 0f, 0.904f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 0.889f } },
        { 57, new[] { 0f, 0.84f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f } },
        { 58, new[] { 0f, 0.809f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f } },
        { 59, new[] { 0f, 0.911f, 0f, 1f, 0f, 1f, 0.000936f, 1f, 0f, 1f, 0f, 1f } },
        { 60, new[] { 0f, 0.965f, 0f, 1f, 0.0829f, 0.823f, 0.378f, 0.632f, 0f, 1f, 0.397f, 0.599f } },
        { 61, new[] { 0f, 0.871f, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, 0.00843f, 1f } },
        // </trims>
    };

    // Tiles from this one on are leaves and plants: lit softly through, as light comes through a leaf
    public const int FirstFoliage = 5;

    // As TvIsPlant in the shader: cards cut out by their picture
    public static bool IsPlant(int tile) => (tile >= 5 && tile < 20) || tile == 33 || tile == 34 || tile == 36 || tile == 37 || tile == 40 || (tile >= 47 && tile < 64);
}

// Textured parts of trees and plants: bark round a bent limb, flat cards with a picture of needles, leaves or a whole
// plant on them. Plain C#, like the rest of the shape builder.
public partial class TvShapeBuilder
{
    public bool Empty => p.Count == 0;

    // A textured corner: its own u, v and tile
    int VT(float x, float y, float z, float nx, float ny, float nz, TvColor col, float u, float v, float tile)
    {
        int index = p.Count / 3;
        while (uv.Count < index * 3) { uv.Add(0f); uv.Add(0f); uv.Add(-1f); }
        p.Add(x); p.Add(y); p.Add(z);
        n.Add(nx); n.Add(ny); n.Add(nz);
        c.Add(col.r); c.Add(col.g); c.Add(col.b);
        uv.Add(u); uv.Add(v); uv.Add(tile);
        return index;
    }

    // ---- Bark: a round limb along a line of points (a trunk, a branch, a root) ----
    // pts: x, y, z for each point; radius at each point; the bark picture repeats `around` times round it and once
    // every `along` metres up it. shade: colour at each point (darker low down, lighter on top).
    // Unevenness of the next limbs (0 = a clean round tube): each corner out or in by up to this share of the radius,
    // the same round the seam, so a trunk's outline is not a perfect cylinder
    public float LimbRough;
    // Moves the picture along a limb (metres), so trees made from the same picture do not line up
    public float LimbShift;

    public void Limb(float[] pts, float[] radius, int sides, int tile, float around, float along, TvColor[] shade, float twist = 0f)
    {
        int count = pts.Length / 3;
        if (count < 2) return;
        // A frame that turns with the line (parallel transport), so the bark does not twist where the limb bends
        float tx = pts[3] - pts[0], ty = pts[4] - pts[1], tz = pts[5] - pts[2];
        Norm(ref tx, ref ty, ref tz);
        float ux, uy, uz;
        if (Math.Abs(ty) < 0.9f) { ux = tz; uy = 0f; uz = -tx; }
        else { ux = 1f; uy = 0f; uz = 0f; }
        Norm(ref ux, ref uy, ref uz);
        int first = p.Count / 3;
        float dist = 0f;
        for (int k = 0; k < count; k++)
        {
            float px = pts[k * 3], py = pts[k * 3 + 1], pz = pts[k * 3 + 2];
            if (k > 0)
            {
                float dx = px - pts[k * 3 - 3], dy = py - pts[k * 3 - 2], dz = pz - pts[k * 3 - 1];
                dist += (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            // The direction here: between the segments before and after
            int a = Math.Max(0, k - 1), b = Math.Min(count - 1, k + 1);
            float nx = pts[b * 3] - pts[a * 3], ny = pts[b * 3 + 1] - pts[a * 3 + 1], nz = pts[b * 3 + 2] - pts[a * 3 + 2];
            Norm(ref nx, ref ny, ref nz);
            // Keep u at right angles to the new direction
            float d = ux * nx + uy * ny + uz * nz;
            ux -= nx * d; uy -= ny * d; uz -= nz * d;
            Norm(ref ux, ref uy, ref uz);
            float vx = ny * uz - nz * uy, vy = nz * ux - nx * uz, vz = nx * uy - ny * ux;
            float r = radius[k];
            TvColor col = shade[Math.Min(k, shade.Length - 1)];
            for (int i = 0; i <= sides; i++)
            {
                float ang = i / (float)sides * 6.2831853f + twist * dist;
                float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                float ox = ux * ca + vx * sa, oy = uy * ca + vy * sa, oz = uz * ca + vz * sa;
                float rr = LimbRough > 0f ? r * (1f + LimbRough * (TvRandom.Noise((i % sides) * 1.37f + 0.5f, dist * 1.3f + first * 0.11f) - 0.5f) * 2f) : r;
                VT(px + ox * rr, py + oy * rr, pz + oz * rr, ox, oy, oz, col, i / (float)sides * around, (dist + LimbShift) / along, tile);
            }
        }
        int ring = sides + 1;
        for (int k = 0; k + 1 < count; k++)
            for (int i = 0; i < sides; i++)
            {
                int a = first + k * ring + i, b = a + 1, q = a + ring, e = q + 1;
                // Facing out (the frame turns counter-clockwise seen from the tip)
                t.Add(a); t.Add(q); t.Add(b);
                t.Add(b); t.Add(q); t.Add(e);
            }
    }

    static void Norm(ref float x, ref float y, ref float z)
    {
        float l = (float)Math.Sqrt(x * x + y * y + z * z);
        if (l < 1e-9f) { x = 0f; y = 1f; z = 0f; return; }
        x /= l; y /= l; z /= l;
    }

    // A flat triangle with a repeating picture laid on it from the side it faces most (a stone's face): `scale` metres
    // per repeat. Faces away from (cx, cy, cz).
    public void FlatTriTex(float ax, float ay, float az, float bx, float by, float bz, float qx, float qy, float qz,
                           float cx, float cy, float cz, TvColor col, float tile, float scale, float shift = 0f)
    {
        float ux = bx - ax, uy = by - ay, uz = bz - az, vx = qx - ax, vy = qy - ay, vz = qz - az;
        float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
        float ox = (ax + bx + qx) / 3f - cx, oy = (ay + by + qy) / 3f - cy, oz = (az + bz + qz) / 3f - cz;
        bool flip = nx * ox + ny * oy + nz * oz < 0f;
        if (flip) { nx = -nx; ny = -ny; nz = -nz; }
        float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (len < 1e-9f) return;
        nx /= len; ny /= len; nz /= len;
        float k = 1f / scale;
        float ax2 = Math.Abs(nx), ay2 = Math.Abs(ny), az2 = Math.Abs(nz);
        void UV(float x, float y, float z, out float u, out float v)
        {
            if (ay2 >= ax2 && ay2 >= az2) { u = x * k + shift; v = z * k; }
            else if (ax2 >= az2) { u = z * k + shift; v = y * k; }
            else { u = x * k + shift; v = y * k; }
        }
        UV(ax, ay, az, out float u0, out float v0);
        UV(bx, by, bz, out float u1, out float v1);
        UV(qx, qy, qz, out float u2, out float v2);
        int a = VT(ax, ay, az, nx, ny, nz, col, u0, v0, tile);
        int b = flip ? VT(qx, qy, qz, nx, ny, nz, col, u2, v2, tile) : VT(bx, by, bz, nx, ny, nz, col, u1, v1, tile);
        int q = flip ? VT(bx, by, bz, nx, ny, nz, col, u1, v1, tile) : VT(qx, qy, qz, nx, ny, nz, col, u2, v2, tile);
        t.Add(a); t.Add(b); t.Add(q);
    }

    // The torn-up root plate of a fallen tree, standing on edge with the trunk along +z: a lumpy, ragged cake of earth,
    // hollow at the front (-z), thick at the trunk, wide radius r, its middle at height y
    public void EarthPlate(float y, float r, int sides, int rings, int tile, TvColor middle, TvColor rim)
    {
        var edge = new float[sides];
        for (int i = 0; i < sides; i++) edge[i] = random.Range(0.72f, 1.08f);
        for (int face = 0; face < 2; face++)
        {
            float way = face == 0 ? -1f : 1f;
            int first = p.Count / 3;
            for (int k = 0; k <= rings; k++)
                for (int i = 0; i <= sides; i++)
                {
                    float a = i / (float)sides * 6.2831853f, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a), share = k / (float)rings;
                    float d = r * share * (1f + (edge[i % sides] - 1f) * share);
                    float thick = 0.30f * r * (1f - share * share) * (k == rings ? 0f : 1f);
                    // (the same lumps where the ring closes)
                    float lump = k == rings ? 0f : 0.055f * r * (float)(Math.Sin(a * 3f + k * 2.1f + face) + Math.Sin(a * 5f - k * 1.3f));
                    float z = face == 0 ? -(1f - share * share) * 0.12f * r + lump : thick + lump;
                    float nx = ca * share * 0.75f, ny = sa * share * 0.75f;
                    float l = (float)Math.Sqrt(nx * nx + ny * ny + 1f);
                    // (the path's earth, inside its ragged edges)
                    VT(ca * d, y + sa * d, z, nx / l, ny / l, way / l, k == rings ? rim : middle, 0.5f + ca * d / r * 0.32f, 0.5f + sa * d / r * 0.32f, tile);
                }
            int row = sides + 1;
            for (int k = 0; k < rings; k++)
                for (int i = 0; i < sides; i++)
                {
                    int a = first + k * row + i, b = a + 1, c = a + row, e = c + 1;
                    if (face == 1) { t.Add(a); t.Add(c); t.Add(e); if (k > 0) { t.Add(a); t.Add(e); t.Add(b); } }
                    else { t.Add(a); t.Add(e); t.Add(c); if (k > 0) { t.Add(a); t.Add(b); t.Add(e); } }
                }
        }
    }

    // A round flat disc facing up (the cut top of a stump): the picture laid across it
    public void Disk(float x, float y, float z, float r, int sides, int tile, TvColor col, float scale)
    {
        int centre = VT(x, y, z, 0f, 1f, 0f, col, 0.5f, 0.5f, tile);
        int first = p.Count / 3;
        for (int i = 0; i <= sides; i++)
        {
            float a = i / (float)sides * 6.2831853f, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            VT(x + ca * r, y, z + sa * r, 0f, 1f, 0f, col, 0.5f + ca * r * 0.5f / scale, 0.5f + sa * r * 0.5f / scale, tile);
        }
        for (int i = 0; i < sides; i++) { t.Add(centre); t.Add(first + i + 1); t.Add(first + i); }
    }

    // A fern's frond from x, y, z towards az: its picture on a strip that arches (rise = the slope it starts with, down to
    // -0.3 of it at the tip), its two halves hanging a little from the midrib (2026-12-23: was solid pointed leaves like
    // paper; this is fewer triangles too). half: half the picture's width
    public void Frond(float x, float y, float z, float az, float len, float half, float rise, int segs, int tile, TvColor low, TvColor high)
    {
        float ca = (float)Math.Cos(az), sa = (float)Math.Sin(az), step = len / segs, a = rise;
        float v0 = 0f, v1 = 1f;
        if (TvAtlas.Trims.TryGetValue(tile, out float[] trim)) { v0 = trim[0]; v1 = trim[1]; }
        int first = p.Count / 3;
        for (int k = 0; k <= segs; k++)
        {
            float f = k / (float)segs, v = v0 + (v1 - v0) * f, cu = (float)Math.Cos(a), su = (float)Math.Sin(a);
            TvColor c = low.Lerp(high, Math.Min(1f, f * 1.6f));
            float hang = half * (0.16f + 0.22f * f);
            for (int side = -1; side <= 1; side++)
            {
                float nx = -ca * su * 0.6f - sa * side * 0.3f, ny = 1f, nz = -sa * su * 0.6f + ca * side * 0.3f;
                Norm(ref nx, ref ny, ref nz);
                VT(x - sa * side * half, y - (side == 0 ? 0f : hang), z + ca * side * half, nx, ny, nz, side == 0 ? c.Shade(0.86f) : c, 0.5f + side * 0.5f, v, tile);
            }
            x += ca * cu * step; z += sa * cu * step; y += su * step;
            a -= 1.3f * rise / segs;
        }
        for (int k = 0; k < segs; k++)
            for (int side = 0; side < 2; side++)
            {
                int l = first + k * 3 + side, r = l + 1;
                t.Add(l); t.Add(r); t.Add(r + 3);
                t.Add(l); t.Add(r + 3); t.Add(l + 3);
            }
    }

    // ---- Cards: a flat picture (needles, leaves, a plant), drawn from both sides ----
    // Corners: o (where v = 0, u = 0.5: the base of the picture), along the side vector s (u from 0 to 1 across, s is
    // half the width) and up the vector up (v from v0 to v1). The light uses the normal given (for a tree crown: out of
    // the crown, so the crown is lit as a whole and not card by card). bend: the top half turns by this much towards
    // the normal's opposite (a drooping branch, an arching fern): the card is two quads.
    public void Card(float ox, float oy, float oz, float sx, float sy, float sz, float upx, float upy, float upz,
                     float nx, float ny, float nz, int tile, TvColor bottom, TvColor top, float bend = 0f, float v0 = 0f, float v1 = 1f,
                     float u0 = 0f, float u1 = 1f)
    {
        // A plant's card without the empty edges of its picture: a clear pixel costs the graphics card as much as a leaf
        // (2026-12-23). A picture that repeats along the card is only cut at the top and bottom
        if (v0 == 0f && v1 == 1f && TvAtlas.Trims.TryGetValue(tile, out float[] trim))
        {
            Norm(ref nx, ref ny, ref nz);
            bool once = Math.Abs(u1 - u0) == 1f && u0 * u1 == 0f;
            float half = 0.5f, kx = upx * 0.5f, ky = upy * 0.5f, kz = upz * 0.5f;
            if (bend != 0f)
            {
                float whole = (float)Math.Sqrt(upx * upx + upy * upy + upz * upz);
                ky -= bend * whole;
                float now = (float)Math.Sqrt(kx * kx + ky * ky + kz * kz), k = now > 1e-6f ? whole * 0.5f / now : 1f;
                kx *= k; ky *= k; kz *= k;
            }
            // Six sides where the card is bent half-way anyway, or where that leaves out much more of the picture (a spruce
            // branch is narrow at its foot and its tip)
            float middle = (0.5f - trim[0]) / (trim[1] - trim[0]);
            float four = (trim[3] - trim[2] + trim[5] - trim[4]) * 0.5f;
            float sixth = (middle * (trim[7] - trim[6]) + trim[9] - trim[8] + (1f - middle) * (trim[11] - trim[10])) * 0.5f;
            bool six = bend != 0f || (once && four - sixth > 0.15f);
            int Corner(float v, bool right)
            {
                float f = (v - trim[0]) / (trim[1] - trim[0]), w = right ? 1f : 0f;
                if (once)
                {
                    // (a mirrored card has its picture's right edge on the left)
                    bool other = u0 > u1 ? !right : right;
                    int side = other ? 1 : 0;
                    float edge = !six ? trim[2 + side] + (trim[4 + side] - trim[2 + side]) * f
                        : v <= half ? trim[6 + side] + (trim[8 + side] - trim[6 + side]) * f / middle
                        : trim[8 + side] + (trim[10 + side] - trim[8 + side]) * (f - middle) / (1f - middle);
                    w = u0 > u1 ? 1f - edge : edge;
                }
                float s = w * 2f - 1f, low = Math.Min(v, half) * 2f, high = Math.Max(0f, v - half) * 2f;
                return VT(ox + sx * s + upx * 0.5f * low + kx * high, oy + sy * s + upy * 0.5f * low + ky * high, oz + sz * s + upz * 0.5f * low + kz * high,
                          nx, ny, nz, bottom.Lerp(top, v), u0 + (u1 - u0) * w, v, tile);
            }
            int l0 = Corner(trim[0], false), r0 = Corner(trim[0], true);
            if (six)
            {
                int r1 = Corner(half, true), l1 = Corner(half, false);
                t.Add(l0); t.Add(r0); t.Add(r1);
                t.Add(l0); t.Add(r1); t.Add(l1);
                l0 = l1;
                r0 = r1;
            }
            int r2 = Corner(trim[1], true), l2 = Corner(trim[1], false);
            t.Add(l0); t.Add(r0); t.Add(r2);
            t.Add(l0); t.Add(r2); t.Add(l2);
            return;
        }
        Norm(ref nx, ref ny, ref nz);
        if (bend == 0f)
        {
            int a = VT(ox - sx, oy - sy, oz - sz, nx, ny, nz, bottom, u0, v0, tile);
            int b = VT(ox + sx, oy + sy, oz + sz, nx, ny, nz, bottom, u1, v0, tile);
            int q = VT(ox + sx + upx, oy + sy + upy, oz + sz + upz, nx, ny, nz, top, u1, v1, tile);
            int d = VT(ox - sx + upx, oy - sy + upy, oz - sz + upz, nx, ny, nz, top, u0, v1, tile);
            t.Add(a); t.Add(b); t.Add(q);
            t.Add(a); t.Add(q); t.Add(d);
            return;
        }
        // Two quads: the lower half straight, the upper half bent down by `bend` (a share of the length)
        float hx = upx * 0.5f, hy = upy * 0.5f, hz = upz * 0.5f;
        float mx = ox + hx, my = oy + hy, mz = oz + hz;
        // The bent half: the same length, pulled down (y) by bend
        float ex = hx, ey = hy - bend * (float)Math.Sqrt(upx * upx + upy * upy + upz * upz), ez = hz;
        float hl = (float)Math.Sqrt(hx * hx + hy * hy + hz * hz), el = (float)Math.Sqrt(ex * ex + ey * ey + ez * ez);
        if (el > 1e-6f) { ex *= hl / el; ey *= hl / el; ez *= hl / el; }
        float vm = (v0 + v1) * 0.5f;
        TvColor mid = bottom.Lerp(top, 0.5f);
        int a0 = VT(ox - sx, oy - sy, oz - sz, nx, ny, nz, bottom, u0, v0, tile);
        int b0 = VT(ox + sx, oy + sy, oz + sz, nx, ny, nz, bottom, u1, v0, tile);
        int b1 = VT(mx + sx, my + sy, mz + sz, nx, ny, nz, mid, u1, vm, tile);
        int a1 = VT(mx - sx, my - sy, mz - sz, nx, ny, nz, mid, u0, vm, tile);
        int b2 = VT(mx + ex + sx, my + ey + sy, mz + ez + sz, nx, ny, nz, top, u1, v1, tile);
        int a2 = VT(mx + ex - sx, my + ey - sy, mz + ez - sz, nx, ny, nz, top, u0, v1, tile);
        t.Add(a0); t.Add(b0); t.Add(b1); t.Add(a0); t.Add(b1); t.Add(a1);
        t.Add(a1); t.Add(b1); t.Add(b2); t.Add(a1); t.Add(b2); t.Add(a2);
    }

    // A cushion of moss on the forest floor (2026-11-25, Anders' photos of spruce forest: the ground is soft green humps
    // over old stumps and stones): a low lumpy dome, wide radius rx by rz, h high, its edge sunk a little into the ground.
    // The moss picture lies flat over it from above (u, v from x, z), every `size` metres.
    public void Mound(float rx, float rz, float h, int tile, TvColor low, TvColor high, float size, float lumpy = 0f)
    {
        int rings = 5, around = 14;
        int first = p.Count / 3;
        float ph1 = (float)(random.Value() * 6.283), ph2 = (float)(random.Value() * 6.283);
        for (int i = 0; i <= rings; i++)
        {
            float t = i / (float)rings;                 // 0 at the top, 1 at the edge
            for (int j = 0; j < (i == 0 ? 1 : around); j++)
            {
                float a = j * 6.2832f / around;
                float wob = 1f + 0.16f * (float)Math.Sin(a * 2f + ph1) + 0.1f * (float)Math.Sin(a * 3f + ph2)
                          + lumpy * (0.14f * (float)Math.Sin(a * 5f + ph1 * 2f) + 0.09f * (float)Math.Sin(a * 7f + ph2 * 3f));
                float r = t * wob;
                float x = (float)Math.Cos(a) * rx * r, z = (float)Math.Sin(a) * rz * r;
                float y = h * (1f - t * t) * (1f - t * t) * (0.85f + 0.15f * wob) - 0.05f * t * t;   // flat at the edge: no step
                float nx = (float)Math.Cos(a) * t * 0.9f, nz = (float)Math.Sin(a) * t * 0.9f, ny = 1f;
                Norm(ref nx, ref ny, ref nz);
                VT(x, y, z, nx, ny, nz, high.Lerp(low, t * t), x / size, z / size, tile);
            }
        }
        for (int i = 0; i < rings; i++)
            for (int j = 0; j < around; j++)
            {
                int j1 = (j + 1) % around;
                int b0 = first + 1 + i * around + j, b1 = first + 1 + i * around + j1;
                if (i == 0) { t.Add(first); t.Add(b1); t.Add(b0); continue; }
                int a0 = first + 1 + (i - 1) * around + j, a1 = first + 1 + (i - 1) * around + j1;
                t.Add(a0); t.Add(a1); t.Add(b1); t.Add(a0); t.Add(b1); t.Add(b0);
            }
    }

    // A plant on the ground as a star of cards leaning out from its middle (a bilberry clump, a tussock, heather):
    // reads as a plant from the side and as a round clump from above. Its light is the ground's (normals up, leaning
    // a little out), so it sits in the ground's colour.
    public void Star(float x, float y, float z, int cards, float width, float height, float lean, int tile, TvColor bottom, TvColor top,
                     float turn, float spread = 0.15f)
    {
        for (int i = 0; i < cards; i++)
        {
            float a = turn + i * 3.14159265f / cards + (random.Value() - 0.5f) * 0.5f;
            float ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            // Each card sits a little off the middle, leaning out on its own side
            float off = (random.Value() - 0.5f) * 2f * spread * width;
            float side = random.Value() < 0.5f ? -1f : 1f;
            float px = x - sa * off, pz = z + ca * off;
            float w = width * (0.75f + 0.5f * random.Value()) * 0.5f, h = height * (0.8f + 0.4f * random.Value());
            float l = lean * (0.6f + 0.8f * random.Value()) * side;
            float upx = -sa * l * h, upz = ca * l * h;
            // Normal: up, tipped a little towards the lean
            Card(px, y, pz, ca * w, 0f, sa * w, upx, h, upz, -sa * l * 0.5f, 1f, ca * l * 0.5f, tile, bottom, top,
                 0f, 0f, 1f, random.Value() < 0.5f ? 0f : 1f, random.Value() < 0.5f ? 1f : 0f);
        }
    }

    // A strip lying on the ground along a line (a path's trodden earth): points xs, zs with their distance along vs,
    // five corners across, each at the ground's own height (lifted a little) with the ground's slope as its normal.
    // u runs across (0.02 .. 0.98, so the picture's ragged edges show), v along.
    public void Strip(float[] xs, float[] zs, float[] vs, float half, Func<float, float, float> height, int tile, TvColor color, float lift)
    {
        const int Across = 5;
        int rows = xs.Length;
        if (rows < 2) return;
        int first = p.Count / 3;
        for (int i = 0; i < rows; i++)
        {
            int a = Math.Max(0, i - 1), b = Math.Min(rows - 1, i + 1);
            float dx = xs[b] - xs[a], dz = zs[b] - zs[a];
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-5f) { dx = 1f; dz = 0f; len = 1f; }
            float sx = -dz / len, sz = dx / len;
            for (int k = 0; k < Across; k++)
            {
                float f = k / (float)(Across - 1), off = (f * 2f - 1f) * half;
                float x = xs[i] + sx * off, z = zs[i] + sz * off;
                float y = height(x, z);
                float gx = height(x - 0.5f, z) - height(x + 0.5f, z), gz = height(x, z - 0.5f) - height(x, z + 0.5f);
                float nl = (float)Math.Sqrt(gx * gx + 1f + gz * gz);
                VT(x, y + lift, z, gx / nl, 1f / nl, gz / nl, color, 0.02f + f * 0.96f, vs[i], tile);
            }
        }
        for (int i = 0; i + 1 < rows; i++)
            for (int k = 0; k + 1 < Across; k++)
            {
                int a = first + i * Across + k, b = a + 1, c2 = a + Across, d = c2 + 1;
                t.Add(a); t.Add(c2); t.Add(b);
                t.Add(b); t.Add(c2); t.Add(d);
            }
    }

    // A card lying on the ground (litter, a stick, slash): a small grid that follows the ground's own heights every
    // half metre or so (2026-11-25, Anders: the litter cards floated over the ground in places and sank into it in
    // others), normals the ground's
    public void GroundCard(float x, float z, float halfLength, float halfWidth, float yaw, Func<float, float, float> height, int tile,
                           TvColor color, float v0 = 0f, float v1 = 1f, float lift = 0.012f)
    {
        float ca = (float)Math.Cos(yaw), sa = (float)Math.Sin(yaw);
        int nu = Math.Max(1, Math.Min(4, (int)Math.Ceiling(halfLength / 0.3f))), nv = Math.Max(1, Math.Min(4, (int)Math.Ceiling(halfWidth / 0.3f)));
        lift = Math.Max(lift, 0.02f);
        int first = -1;
        for (int j = 0; j <= nv; j++)
            for (int i = 0; i <= nu; i++)
            {
                float fu = i / (float)nu, fv = j / (float)nv;
                float lx = (fu * 2f - 1f) * halfLength, lz = (fv * 2f - 1f) * halfWidth;
                float px = x + lx * ca - lz * sa, pz = z + lx * sa + lz * ca;
                float h = height(px, pz);
                float gx = height(px + 0.5f, pz) - height(px - 0.5f, pz), gz = height(px, pz + 0.5f) - height(px, pz - 0.5f);
                float nx = -gx, ny = 1f, nz = -gz;
                Norm(ref nx, ref ny, ref nz);
                int k = VT(px, h + lift, pz, nx, ny, nz, color, fu, v0 + (v1 - v0) * fv, tile);
                if (first < 0) first = k;
            }
        for (int j = 0; j < nv; j++)
            for (int i = 0; i < nu; i++)
            {
                int a = first + j * (nu + 1) + i, b = a + 1, q = a + nu + 1, d = q + 1;
                t.Add(a); t.Add(d); t.Add(b);
                t.Add(a); t.Add(q); t.Add(d);
            }
    }
}
