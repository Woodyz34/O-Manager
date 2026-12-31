using System;
using System.Collections.Generic;

// The light that falls out through the lit windows at night (2026-12-31, Anders: "fönstret lyser ju upp marken utanför huset
// också ... global illumination"). Worked out once for each place and not for each picture: every lit window's light over the
// ground outside it, stopped by the houses in its way, added up on a map seen from above. The shaders look there once a
// pixel (TvNight.cginc), so a street of lit windows costs no more than a single one.
//
// No Unity in here, so it can be tried outside the game. WindowLights.cs hands the map to the shaders.
public static class TvWindowLight
{
    // A window: where its middle is (x, y, z), out of the wall (nx, nz), its width and its light (area times brightness)
    public const int Size = 7;
    // A wall that stops light: ax, az, bx, bz, foot, top
    public const int WallSize = 6;

    public const float Reach = 11f;             // m: how far out a window lights
    // The height difference (squared) the map is worked out for; the shader puts it right for each pixel's own height
    public const float Lift = 1.4f;             // (TV_WINDOW_LIFT in TvNight.cginc is the same)

    // The shader's own chance (TvTownLit: TvHash), so the light falls outside just the windows that shine
    static float Hash(float x, float y, float z)
    {
        x = Frac(x * 0.1031f); y = Frac(y * 0.1031f); z = Frac(z * 0.1031f);
        float d = (float)((float)(x * (float)(z + 31.32f)) + (float)(y * (float)(y + 31.32f)) + (float)(z * (float)(x + 31.32f)));
        x = (float)(x + d); y = (float)(y + d); z = (float)(z + d);
        return Frac((float)((float)(x + y) * z));
    }

    static float Frac(float v) => (float)(v - Math.Floor(v));

    // A window's width, height and sill by its style, as TvTownLit draws it
    static void Measures(int style, out float wide, out float high, out float sill)
    {
        switch (style)
        {
            case TvTownAtlas.VillaWindow: wide = 1.0f; high = 1.25f; sill = 0.90f; break;
            case TvTownAtlas.FlatWindow: wide = 1.55f; high = 1.35f; sill = 0.90f; break;
            case TvTownAtlas.SchoolWindow: wide = 2.55f; high = 1.70f; sill = 0.85f; break;
            case TvTownAtlas.HallWindow: wide = 3.0f; high = 1.10f; sill = 3.4f; break;
            case TvTownAtlas.OldWindow: wide = 0.85f; high = 1.35f; sill = 0.80f; break;
            case TvTownAtlas.ShopWindow: wide = 2.6f; high = 2.30f; sill = 0.40f; break;
            case TvTownAtlas.TallWindow: wide = 1.0f; high = 1.95f; sill = 0.75f; break;
            case TvTownAtlas.BalconyWindow: wide = 2.1f; high = 2.10f; sill = 0.12f; break;
            case TvTownAtlas.HomeWindow: wide = 1.1f; high = 1.05f; sill = 1.0f; break;
            case 15: wide = 0.95f; high = 2.15f; sill = 0.04f; break;
            default: wide = 1.05f; high = 1.65f; sill = 0.85f; break;
        }
    }

    // The lit windows of a houses' mesh, and its walls. The mesh as it was built: each face's four corners in a row, along the
    // foot and back along the top (TvWorldBuilder.Panel and Face)
    public static void Find(TvMesh m, List<float> windows, List<float> walls)
    {
        if (m == null) return;
        List<float> p = m.positions, n = m.normals, uv = m.uvs;
        int count = m.VertexCount;
        for (int i = 0; i + 3 < count;)
        {
            int a = i * 3, b = a + 3, c = a + 6, d = a + 9;
            float y0 = p[a + 1], y1 = p[c + 1];
            if (n[a + 1] != 0f || p[b + 1] != y0 || p[d + 1] != y1 || p[a] != p[d] || p[a + 2] != p[d + 2] || p[b] != p[c] || p[b + 2] != p[c + 2] || y1 - y0 < 1.5f)
            {
                i++;
                continue;
            }
            float ax = p[a], az = p[a + 2], bx = p[b], bz = p[b + 2], dx = bx - ax, dz = bz - az, len = (float)Math.Sqrt(dx * dx + dz * dz);
            int at = i;
            i += 4;
            if (len < 0.3f) continue;
            walls.Add(ax); walls.Add(az); walls.Add(bx); walls.Add(bz); walls.Add(y0); walls.Add(y1);
            int t = at * 3;
            if (uv.Count < t + 12 || m.ranks == null || m.ranks.Count <= at) continue;
            float code = uv[t + 2];
            if (code < 32768f) continue;
            int k = (int)(code - 32768f + 0.5f), style = k / 16 % 16, seed = k / 2048;
            if (style > 9 && style < 15) continue;                  // a door
            int q = (int)(m.ranks[at] + 0.5f);
            float across = q / 128 * 0.02f, up = q % 128 * 0.05f;
            float u0 = uv[t], v0 = uv[t + 1], u1 = uv[t + 6], v1 = uv[t + 7];
            if (Math.Abs(u1 - u0) < 1e-4f || Math.Abs(v1 - v0) < 1e-4f || across < 0.5f || up < 0.5f) continue;
            Measures(style, out float wide, out float high, out float sill);
            wide = Math.Min(wide, across - 0.35f);
            if (wide < 0.2f) continue;
            for (int iv = (int)Math.Floor(Math.Min(v0, v1) + 0.001f); iv < Math.Max(v0, v1) - 0.001f; iv++)
            {
                float mid = iv + (sill + high * 0.5f) / up, y = y0 + (mid - v0) / (v1 - v0) * (y1 - y0);
                if (y < y0 || y > y1) continue;
                for (int iu = (int)Math.Floor(Math.Min(u0, u1) + 0.001f); iu < Math.Max(u0, u1) - 0.001f; iu++)
                {
                    float s = (iu + 0.5f - u0) / (u1 - u0);
                    if (s < 0f || s > 1f) continue;
                    bool shop = style == TvTownAtlas.ShopWindow;
                    // (a shop's windows are counted from 64 times what it sells)
                    int id = shop ? iu - iu / 64 * 64 : iu;
                    if (!shop && Hash(id, iv, seed + 1f) >= 0.42f) continue;
                    float warm = Hash(iv + 7f, id + 7f, seed + 3f);
                    // (curtains hang at the sides of a home's, and let about half through)
                    float light = shop ? 0.9f : (0.55f + 0.6f * warm) * (style == TvTownAtlas.HallWindow ? 1f : 0.81f + 0.18f * warm);
                    // (what comes from higher up is spread thin over the street, and is not to pull the light below it up the walls)
                    if (iv > 0) light /= 1f + 2f * iv;
                    windows.Add(ax + dx * s); windows.Add(y); windows.Add(az + dz * s);
                    windows.Add(n[a]); windows.Add(n[a + 2]); windows.Add(wide); windows.Add(wide * high * light);
                }
            }
        }
    }

    // The map: squares squares a side, `square` metres each, its corner at (x0, z0). For each square four numbers: how much light
    // comes there (w), and that times the way to where it comes from: x, z from the square's middle and y over `level`.
    // So two squares can be mixed (a smooth picture between them) and many windows be one light
    public static void Bake(float[] map, int squares, float square, float x0, float z0, float level, List<float> windows, List<float> walls)
    {
        Array.Clear(map, 0, squares * squares * 4);
        var near = new List<int>();
        for (int w = 0; w + Size <= windows.Count; w += Size)
        {
            float wx = windows[w], wy = windows[w + 1], wz = windows[w + 2], nx = windows[w + 3], nz = windows[w + 4], wide = windows[w + 5], light = windows[w + 6];
            if (wx < x0 - Reach || wz < z0 - Reach || wx > x0 + squares * square + Reach || wz > z0 + squares * square + Reach) continue;
            near.Clear();
            for (int q = 0; q + WallSize <= walls.Count; q += WallSize)
            {
                float ax = walls[q] - wx, az = walls[q + 1] - wz, bx = walls[q + 2] - wx, bz = walls[q + 3] - wz;
                if (ax < -Reach && bx < -Reach || ax > Reach && bx > Reach || az < -Reach && bz < -Reach || az > Reach && bz > Reach) continue;
                // (all behind the window's own wall, or not at the light's height on its way down)
                if (ax * nx + az * nz < 0.1f && bx * nx + bz * nz < 0.1f) continue;
                if (walls[q + 4] > wy || walls[q + 5] < wy - 1f) continue;
                near.Add(q);
            }
            int parts = Math.Max(1, (int)Math.Ceiling(wide / 0.8f));
            for (int part = 0; part < parts; part++)
            {
                float s = ((part + 0.5f) / parts - 0.5f) * wide, px = wx - nz * s + nx * 0.05f, pz = wz + nx * s + nz * 0.05f, give = light / parts;
                int c0 = Math.Max(0, (int)Math.Floor((px - Reach - x0) / square)), c1 = Math.Min(squares - 1, (int)Math.Floor((px + Reach - x0) / square));
                int r0 = Math.Max(0, (int)Math.Floor((pz - Reach - z0) / square)), r1 = Math.Min(squares - 1, (int)Math.Floor((pz + Reach - z0) / square));
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        float dx = px - (x0 + (c + 0.5f) * square), dz = pz - (z0 + (r + 0.5f) * square), d2 = dx * dx + dz * dz;
                        float outward = -(dx * nx + dz * nz);
                        if (outward <= 0f || d2 >= Reach * Reach) continue;
                        bool free = true;
                        for (int k = 0; k < near.Count && free; k++)
                        {
                            int q = near[k];
                            free = !Cross(px, pz, px - dx, pz - dz, walls[q], walls[q + 1], walls[q + 2], walls[q + 3]);
                        }
                        if (!free) continue;
                        float end = 1f - d2 / (Reach * Reach), h2 = d2 + Lift;
                        float e = give * outward * end * end / (h2 * (float)Math.Sqrt(h2));
                        int o = (r * squares + c) * 4;
                        map[o] += e * dx; map[o + 1] += e * (wy - level); map[o + 2] += e * dz; map[o + 3] += e;
                    }
            }
        }
    }

    static bool Cross(float ax, float az, float bx, float bz, float cx, float cz, float dx, float dz)
    {
        float ux = bx - ax, uz = bz - az;
        float c = ux * (cz - az) - uz * (cx - ax), d = ux * (dz - az) - uz * (dx - ax);
        if (c > 0f == d > 0f) return false;
        float vx = dx - cx, vz = dz - cz;
        float a = vx * (az - cz) - vz * (ax - cx), b = vx * (bz - cz) - vz * (bx - cx);
        return a > 0f != b > 0f;
    }
}
