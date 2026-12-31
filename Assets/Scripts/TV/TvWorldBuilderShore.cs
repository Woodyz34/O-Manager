using System;
using MapImport;

// The shores of the lakes (2026-12-30, Anders: "några vågor som kommer upp mot kanten ... göra typ strand ... så det ser
// rimligt ut med att vattnet kommer upp på land. För nu så är det väldigt skarpt"). The bank goes down under the surface in
// one soft slope, sand and gravel in places and grown right down to the water in others, and the water's own mesh reaches a
// little way up it, so that the waves (Shaders/TvWater.shader) can run up and draw back.
// What the waves need to know lies in every corner of a lake's surface: how large the water is there (a pond has none, a
// large lake the most), how far off the shore is and which way.
public partial class TvWorldBuilder
{
    const float SwellReach = 12f;       // metres: this far out the waves turn in towards the shore
    const float BeachSlope = 0.105f;    // how steep the beach is at the waterline (metres a metre)
    const float BeachWide = 1.25f;      // metres of land it takes
    const float WashReach = 1.5f;       // metres: how far in over the beach the water's mesh reaches

    float[] lakeSize;                   // by corner: 0 a pond, 1 a large lake (null: no water near)
    float[] shoreOff, shoreX, shoreZ;   // by corner: metres out from the shore (0 .. SwellReach), and the way to the shore (0 .. 1 long)

    // Worked out from the map's cells alone, so that two pieces say the same along their common edge
    void ShoreField()
    {
        lakeSize = shoreOff = shoreX = shoreZ = null;
        if (lakeLevel == null || input.snow || !Array.Exists(lakeLevel, v => !float.IsNaN(v))) return;
        const float Round = 48f;
        double c = layer.cell;
        int far = (int)Math.Ceiling(Round / c), margin = far + 4;
        int i0 = (int)Math.Floor((input.centerE - R - layer.minE) / c) - margin, i1 = (int)Math.Floor((input.centerE + R - layer.minE) / c) + margin;
        int j0 = (int)Math.Floor((input.centerN - R - layer.minN) / c) - margin, j1 = (int)Math.Floor((input.centerN + R - layer.minN) / c) + margin;
        int w = i1 - i0 + 1, h = j1 - j0 + 1;
        // How many of the cells are water (summed from the corner), and how far it is to land, in thirds of a cell
        var sum = new int[(w + 1) * (h + 1)];
        int most = (int)Math.Ceiling(SwellReach / c * 3.0) + 9;
        var off = new int[w * h];
        for (int j = 0; j < h; j++)
        {
            int row = 0;
            for (int i = 0; i < w; i++)
            {
                bool wet = Base(layer.Cell(i0 + i, j0 + j)) == WorldCell.Water;
                if (wet) row++;
                sum[(j + 1) * (w + 1) + i + 1] = sum[j * (w + 1) + i + 1] + row;
                off[j * w + i] = wet ? most : 0;
            }
        }
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int k = j * w + i, d = off[k];
                if (d == 0) continue;
                if (i > 0) d = Math.Min(d, off[k - 1] + 3);
                if (j > 0) d = Math.Min(d, off[k - w] + 3);
                if (i > 0 && j > 0) d = Math.Min(d, off[k - w - 1] + 4);
                if (i < w - 1 && j > 0) d = Math.Min(d, off[k - w + 1] + 4);
                off[k] = d;
            }
        for (int j = h - 1; j >= 0; j--)
            for (int i = w - 1; i >= 0; i--)
            {
                int k = j * w + i, d = off[k];
                if (d == 0) continue;
                if (i < w - 1) d = Math.Min(d, off[k + 1] + 3);
                if (j < h - 1) d = Math.Min(d, off[k + w] + 3);
                if (i < w - 1 && j < h - 1) d = Math.Min(d, off[k + w + 1] + 4);
                if (i > 0 && j < h - 1) d = Math.Min(d, off[k + w - 1] + 4);
                off[k] = d;
            }
        // Evened out over five cells, or the squares of the map would be seen in the waves
        var soft = new float[w * h];
        for (int j = 2; j < h - 2; j++)
            for (int i = 2; i < w - 2; i++)
            {
                int all = 0;
                for (int dj = -2; dj <= 2; dj++)
                    for (int di = -2; di <= 2; di++) all += off[(j + dj) * w + i + di] * (3 - Math.Abs(di)) * (3 - Math.Abs(dj));
                soft[j * w + i] = all / 81f / 3f * (float)c;
            }
        float Off(double fe, double fn)
        {
            int i = (int)Math.Floor(fe), j = (int)Math.Floor(fn);
            float u = (float)(fe - i), v = (float)(fn - j);
            int k = (j - j0) * w + i - i0;
            return (soft[k] * (1f - u) + soft[k + 1] * u) * (1f - v) + (soft[k + w] * (1f - u) + soft[k + w + 1] * u) * v;
        }
        float Size(int i, int j)
        {
            int a = i - i0 - far, b = i - i0 + far + 1, p = j - j0 - far, q = j - j0 + far + 1;
            float share = (sum[q * (w + 1) + b] - sum[p * (w + 1) + b] - sum[q * (w + 1) + a] + sum[p * (w + 1) + a]) / (float)((b - a) * (q - p));
            return Sm(0.10f, 0.42f, share);
        }
        lakeSize = new float[N * N];
        shoreOff = new float[N * N];
        shoreX = new float[N * N];
        shoreZ = new float[N * N];
        for (int k = 0; k < lakeSize.Length; k++)
        {
            if (float.IsNaN(lakeLevel[k])) continue;
            double fe = (input.centerE + (k % N - R) - layer.minE) / c - 0.5, fn = (input.centerN + (k / N - R) - layer.minN) / c - 0.5;
            int i = (int)Math.Floor(fe), j = (int)Math.Floor(fn);
            float u = (float)(fe - i), v = (float)(fn - j);
            lakeSize[k] = (Size(i, j) * (1f - u) + Size(i + 1, j) * u) * (1f - v) + (Size(i, j + 1) * (1f - u) + Size(i + 1, j + 1) * u) * v;
            // (the evened out distance is about a metre at the shore itself)
            shoreOff[k] = Math.Max(0f, Math.Min(SwellReach, Off(fe, fn) - 1f));
            float gx = (Off(fe + 1.0, fn) - Off(fe - 1.0, fn)) / (2f * (float)c), gz = (Off(fe, fn + 1.0) - Off(fe, fn - 1.0)) / (2f * (float)c);
            float g = (float)Math.Sqrt(gx * gx + gz * gz), fit = g > 1f ? 1f / g : 1f;
            shoreX[k] = -gx * fit;
            shoreZ[k] = -gz * fit;
        }
    }

    // A shore that slopes in, not a quay: there the beach is
    bool SoftShore(int k) => lakeSize != null && !float.IsNaN(lakeLevel[k]) && (quay == null || quay[k] < 0.05f) && (input.town == null || (softShore != null && softShore[k]));

    // How bare the shore is at a place (0 grown down to the water .. 1 sand and gravel): long stretches of each, and only
    // where the lake is large enough for waves to keep it bare
    float Bare(int k)
    {
        float ax = k % N - R + ox, az = k / N - R + oz;
        return lakeSize[k] * Sm(0.40f, 0.58f, TvRandom.Noise(ax * 0.045f + 71f, az * 0.045f + 19f));
    }

    // The height of a natural shore over the lake's surface, by how far inside the water's edge a corner is (level)
    static float BeachHeight(float level) => level < 0f ? 0.02f + BeachSlope * Math.Min(BeachWide, -level) : 0.02f - (BeachSlope + 0.05f) * Math.Min(1f, level) - 0.24f * Math.Max(0f, level - 1f);

    // The beach's own colours: gravel and sand, darker where it is wet
    static readonly TvColor BeachSand = TvColor.Hex("#a08d68"), BeachGravel = TvColor.Hex("#857b69"), BeachWet = TvColor.Hex("#5d5140");

    TvColor BeachColour(TvColor c, int k, float f, float f2)
    {
        if (lakeSize == null || wLvl == null || wLvl[k] < -EdgeReach || wLvl[k] > 1.5f || !SoftShore(k)) return c;
        float bare = Bare(k);
        if (bare < 0.02f) return c;
        // (its inner edge runs in and out)
        float on = Sm(-1.5f, -0.9f, wLvl[k] + (f2 - 0.5f) * 0.7f);
        TvColor beach = BeachSand.Lerp(BeachGravel, Sm(0.35f, 0.65f, f)).Lerp(BeachWet, 0.8f * Sm(-0.75f, -0.15f, wLvl[k] + (f2 - 0.5f) * 0.3f));
        return c.Lerp(beach, bare * on);
    }

    // Where the beach is bare (null: nowhere in this piece)
    bool[] BeachCorners()
    {
        if (lakeSize == null || wLvl == null) return null;
        bool[] on = null;
        for (int k = 0; k < lakeSize.Length; k++)
            if (wLvl[k] > -1.3f && wLvl[k] < 1f && SoftShore(k) && Bare(k) > 0.35f) (on ??= new bool[N * N])[k] = true;
        return on;
    }

    // Nothing grows on the bare beach, nor where the waves wash
    bool OnBeach(float x, float z)
    {
        if (lakeSize == null || wLvl == null) return false;
        int i = (int)Math.Round(x) + R, j = (int)Math.Round(z) + R;
        if (i < 0 || j < 0 || i >= N || j >= N) return false;
        int k = j * N + i;
        if (wLvl[k] <= -EdgeReach || !SoftShore(k)) return false;
        return wLvl[k] > -0.25f || wLvl[k] > -0.4f - 0.9f * Bare(k);
    }

    // Stones along the shore, half in the water, drawn from the place alone (as StreamStones)
    void ShoreStones()
    {
        if (lakeSize == null || wLvl == null) return;
        for (int k = 0; k < N * N; k++)
        {
            if (wLvl[k] < -1.1f || wLvl[k] > 0.9f || lakeSize[k] < 0.05f || !SoftShore(k)) continue;
            // (the edge between two pieces belongs to one of them)
            if (k % N == N - 1 || k / N == N - 1) continue;
            float x = k % N - R, z = k / N - R, ax = x + ox, az = z + oz;
            // (in heaps, with nothing for a stretch between them)
            float heap = Sm(0.42f, 0.72f, TvRandom.Noise(ax * 0.13f + 41f, az * 0.13f + 3f));
            if (Dice(ax, az, 11f) > 0.05f + 0.55f * heap) continue;
            x += Dice(ax, az, 12f) * 0.9f - 0.45f;
            z += Dice(ax, az, 13f) * 0.9f - 0.45f;
            if (!Inside(x, z, 1f) || OnFlat(x, z) || BridgeWater(x, z)) continue;
            float r = Dice(ax, az, 14f), size = 0.08f + 0.20f * r * r + 0.22f * heap * r * r * r;
            int first = pebbleMesh.uvs.Count;
            LayRock(RockFor(x, z, size), x, z, size, size * (0.6f + 0.3f * Dice(ax, az, 15f)), size * 0.3f, Dice(ax, az, 16f) * 6.283f, 0.70f + 0.28f * Dice(ax, az, 17f), pebbleMesh);
            // (washed clean: no moss on them, which rides in the tile's fraction)
            for (int u = first + 2; u < pebbleMesh.uvs.Count; u += 3)
                if (pebbleMesh.uvs[u] >= TvAtlas.Granite && pebbleMesh.uvs[u] < TvAtlas.Granite + 1f) pebbleMesh.uvs[u] = TvAtlas.Granite;
        }
    }
}
