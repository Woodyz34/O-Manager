using System;
using System.Collections.Generic;

// How dark the ground is close to what stands on it (2026-12-23, Anders: darker where things meet the ground): less of the
// sky is seen down by a trunk, a stone or a house wall. A picture of the ground from above round the runner, a dot every
// 25 cm, worked out from the places the runner cannot walk through (RunWorld's solids and walls); the ground's shader reads
// it once a pixel (TvFoot.cginc). No Unity here, so it runs on a background thread.
public static class TvFoot
{
    public const int Side = 256;
    public const float Dot = 0.25f;
    public const float Half = Side * Dot * 0.5f;

    // left, low: the picture's corner, in the same metres as the solids (x, z, r each) and the walls (size numbers each:
    // ax, az, bx, bz, half its thickness, ...)
    public static byte[] Paint(float left, float low, List<float[]> solids, List<float[]> walls, int size)
    {
        var light = new float[Side * Side];
        for (int i = 0; i < light.Length; i++) light[i] = 1f;
        foreach (float[] s in solids)
            for (int i = 0; i + 2 < s.Length; i += 3)
            {
                float r = s[i + 2], reach = Math.Clamp(0.5f + r * 1.3f, 0.7f, 1.9f);
                // (a thin post hardly hides any sky)
                Line(light, s[i] - left, s[i + 1] - low, s[i] - left, s[i + 1] - low, r * 0.8f, reach, Math.Clamp(0.6f + r, 0.6f, 0.95f));
            }
        foreach (float[] w in walls)
            for (int i = 0; i + size <= w.Length; i += size)
                Line(light, w[i] - left, w[i + 1] - low, w[i + 2] - left, w[i + 3] - low, w[i + 4], w[i + 4] <= 0f ? 1.6f : 0.8f, w[i + 4] <= 0f ? 0.8f : 0.6f);
        var dots = new byte[Side * Side];
        // (nothing along the edge, which is what the shader reads further off)
        for (int z = 1; z < Side - 1; z++)
            for (int x = 1; x < Side - 1; x++) dots[z * Side + x] = (byte)((1f - light[z * Side + x]) * 255f + 0.5f);
        return dots;
    }

    // Everything within half of the line is dark by strength, falling off to nothing over reach
    static void Line(float[] light, float ax, float az, float bx, float bz, float half, float reach, float strength)
    {
        float far = half + reach;
        int x0 = Math.Max(0, (int)Math.Floor((Math.Min(ax, bx) - far) / Dot)), x1 = Math.Min(Side - 1, (int)Math.Ceiling((Math.Max(ax, bx) + far) / Dot));
        int z0 = Math.Max(0, (int)Math.Floor((Math.Min(az, bz) - far) / Dot)), z1 = Math.Min(Side - 1, (int)Math.Ceiling((Math.Max(az, bz) + far) / Dot));
        float dx = bx - ax, dz = bz - az, long2 = dx * dx + dz * dz;
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                float px = (x + 0.5f) * Dot - ax, pz = (z + 0.5f) * Dot - az;
                float t = long2 > 1e-6f ? Math.Clamp((px * dx + pz * dz) / long2, 0f, 1f) : 0f;
                float ox = px - dx * t, oz = pz - dz * t, d2 = ox * ox + oz * oz;
                if (d2 >= far * far) continue;
                float near = 1f - Math.Max(0f, (float)Math.Sqrt(d2) - half) / reach;
                light[z * Side + x] *= 1f - strength * near * near;
            }
    }
}
