using System;
using System.Collections.Generic;
using MapImport;

// The water of the 3D world and the ground of the bogs (2026-12-23, Anders: "mer verkligt och även små bäckar mer
// verkligt och att de rinner i riktningen som den sluttar. Även mosse"). Lakes, ponds and a bog's pools are squares of
// the ground's own grid; a stream is a band of its own along the map's line, with the way it runs in every corner.
// What the corners carry to the shader (Shaders/TvWater.shader): the normal = the flow, the colour = depth, froth, kind.
public partial class TvWorldBuilder
{
    TvMesh waterMesh;

    // The bottom of a lake near its shore, of a stream, and the wet strip along the waterline
    static readonly TvColor LakeBed = TvColor.Hex("#6a5c40"), LakeBedStone = TvColor.Hex("#7d7460"), StreamBed = TvColor.Hex("#4a3f2c"), WetBank = TvColor.Hex("#4b4028");

    const byte LakeKind = 0, StreamKind = 128, PoolKind = 255;

    // A corner's colour: r the depth (0.2 = the waterline, 1 = 1 m), g the froth, b the kind of water
    static TvColor WaterColor(float depth, float froth, byte kind)
    {
        float d = Math.Max(0f, Math.Min(1f, 0.2f + depth * 0.8f));
        return new TvColor((byte)(d * 255f + 0.5f), (byte)(Math.Max(0f, Math.Min(1f, froth)) * 255f + 0.5f), kind);
    }

    // ---- Lakes, ponds and the open pools of marshes ----

    void Waters()
    {
        // Which 1 m squares hold water, and what kind: 1 lake, 3 marsh pool
        var kind = new byte[N * N];
        var pool = new float[N * N];
        for (int k = 0; k < pool.Length; k++)
        {
            float x = k % N - R, z = k / N - R;
            byte cell = CellAt(x, z);
            pool[k] = Base(cell) == WorldCell.Building ? -1f : PoolLevel(x, z, (cell & WorldCell.Marsh) != 0, bog[k]);
        }
        bool pools = false;
        for (int j = 0; j < N - 1; j++)
        {
            for (int i = 0; i < N - 1; i++)
            {
                int a = j * N + i;
                // A lake: where a corner is inside the water's edge (a little beyond it, under the bank; the surface
                // is cut along the edge below)
                float inside = Math.Max(Math.Max(wLvl[a], wLvl[a + 1]), Math.Max(wLvl[a + N], wLvl[a + N + 1]));
                if (inside >= -Margin(a)) { kind[a] = input.snow && !float.IsNaN(lakeLevel[a]) ? (byte)0 : (byte)1; continue; }
                if (Math.Max(Math.Max(pool[a], pool[a + 1]), Math.Max(pool[a + N], pool[a + N + 1])) > 0f) { kind[a] = 3; pools = true; }
            }
        }
        // One level for every corner: the lowest ground round it, so the surface is smooth and lies below the banks
        var level = new float[N * N];
        // Under a bridge's deck the ground is drawn low (Ground): the deck's own height must not lift the water over
        // the deck (2026-11-23: blue patches on the Tranås bridge)
        var low = new float[N * N];
        for (int k = 0; k < low.Length; k++) low[k] = ByCourseBridge(k) ? CourseLand(k) : UnderBridgeDeck(k % N - R, k / N - R) && !OnTunnelWay(k % N - R, k / N - R) && !RoadOverDeck(k % N - R, k / N - R) ? F[k] - 1.6f : F[k];
        // (where the water goes on under the deck it is as deep and dark as beside it: DeckBed)
        if (lakeLevel != null)
            for (int k = 0; k < low.Length; k++)
                if (!float.IsNaN(lakeLevel[k]) && wLvl[k] > 0f && low[k] > lakeLevel[k] - DeckBed && UnderBridgeDeck(k % N - R, k / N - R)
                    && !OnTunnelWay(k % N - R, k / N - R) && !RoadOverDeck(k % N - R, k / N - R)) low[k] = lakeLevel[k] - DeckBed;
        for (int j = 0; j < N; j++)
        {
            for (int i = 0; i < N; i++)
            {
                float lo = float.MaxValue;
                for (int dj = -2; dj <= 2; dj++)
                    for (int di = -2; di <= 2; di++)
                    {
                        int ii = i + di, jj = j + dj;
                        if (ii < 0 || jj < 0 || ii >= N || jj >= N) continue;
                        lo = Math.Min(lo, low[jj * N + ii]);
                    }
                // By a bridge (not under its deck, where the ground is drawn low): never up to the deck's ends,
                // which lie on the ground (2026-11-23, Anders: water showed through the deck near the land)
                int kk = j * N + i;
                if (BridgeWater(i - R, j - R) && !UnderBridgeDeck(i - R, j - R)) lo = Math.Min(lo, F[kk] - 0.7f);
                level[kk] = lo;
            }
        }
        // A pool lies level: its corners' heights evened out with their neighbours'
        float[] still = level;
        if (pools)
        {
            still = new float[N * N];
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    float sum = 0f;
                    int count = 0;
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                            if (i + di >= 0 && j + dj >= 0 && i + di < N && j + dj < N) { sum += level[(j + dj) * N + i + di]; count++; }
                    still[j * N + i] = sum / count;
                }
        }
        var corner = new int[N * N];
        for (int i = 0; i < corner.Length; i++) corner[i] = -1;
        waterTop = new float[N * N];
        for (int i = 0; i < waterTop.Length; i++) waterTop[i] = float.NaN;
        for (int j = 0; j < N - 1; j++)
        {
            for (int i = 0; i < N - 1; i++)
            {
                int a = j * N + i;
                byte k = kind[a];
                if (k == 0) continue;
                int V(int ci, int cj)
                {
                    int q = cj * N + ci;
                    if (corner[q] >= 0) return corner[q];
                    float top = k == 1 ? (!float.IsNaN(lakeLevel[q]) ? lakeLevel[q] : level[q] + 0.3f) : still[q] + 0.2f;
                    if (k == 1 && lakeSize != null)
                    {
                        // What the waves need (TvWorldBuilderShore): the way to the shore as the normal's slant, how large the
                        // water is as the froth (lakes have none of their own), how far off the shore is in the kind (under 60)
                        float sx = shoreX[q] * 0.7f, sz = shoreZ[q] * 0.7f;
                        corner[q] = waterMesh.Vertex(ci - R, top, cj - R, sx, (float)Math.Sqrt(1f - sx * sx - sz * sz), sz, WaterColor(top - low[q], lakeSize[q], (byte)(shoreOff[q] * (60f / SwellReach) + 0.5f)));
                    }
                    else corner[q] = waterMesh.Vertex(ci - R, top, cj - R, 0f, 1f, 0f, WaterColor(top - low[q], 0f, k == 1 ? LakeKind : PoolKind));
                    if (k == 1) waterTop[q] = top;
                    return corner[q];
                }
                int v0 = V(i, j), v1 = V(i + 1, j), v2 = V(i, j + 1), v3 = V(i + 1, j + 1);
                int q0 = a, q1 = a + 1, q2 = a + N, q3 = a + N + 1;
                float margin = Margin(a);
                if (k != 1 || (wLvl[q0] >= -margin && wLvl[q1] >= -margin && wLvl[q2] >= -margin && wLvl[q3] >= -margin))
                {
                    waterMesh.triangles.Add(v0); waterMesh.triangles.Add(v2); waterMesh.triangles.Add(v1);
                    waterMesh.triangles.Add(v1); waterMesh.triangles.Add(v2); waterMesh.triangles.Add(v3);
                    continue;
                }
                // The lake's edge square: only the part inside the edge (the map's bank line where near)
                WaterPart(v0, v2, v1, q0, q2, q1, margin);
                WaterPart(v1, v2, v3, q1, q2, q3, margin);
            }
        }
        foreach (StreamLine s in streams) StreamBand(s);
    }

    const float DeckBed = 1.4f;         // the lake's bed under a bridge's deck, below the surface
    const float WaterMargin = 0.6f;     // the lake's surface reaches this far beyond its edge, under the bank

    // (on a beach further up it: the waves run in over it)
    float Margin(int a) => SoftShore(a) && SoftShore(a + 1) && SoftShore(a + N) && SoftShore(a + N + 1) ? WashReach : WaterMargin;

    // The part of a triangle of the water's surface inside the lake's edge (vertices a, b, c at corners qa, qb, qc)
    void WaterPart(int a, int b, int c, int qa, int qb, int qc, float margin)
    {
        int[] vs = { a, b, c };
        float[] ls = { wLvl[qa] + margin, wLvl[qb] + margin, wLvl[qc] + margin };
        var poly = new List<int>(4);
        for (int e = 0; e < 3; e++)
        {
            int u = vs[e], v = vs[(e + 1) % 3];
            float lu = ls[e], lv = ls[(e + 1) % 3];
            if (lu >= 0f) poly.Add(u);
            if ((lu >= 0f) != (lv >= 0f))
            {
                float t = Math.Max(0.02f, Math.Min(0.98f, lu / (lu - lv)));
                int made = CopyVertex(waterMesh, u, waterMesh, v, u, t);
                // (the depth runs evenly along the cut side too)
                waterMesh.colors[made * 3] = (byte)(waterMesh.colors[u * 3] + (waterMesh.colors[v * 3] - waterMesh.colors[u * 3]) * t);
                poly.Add(made);
            }
        }
        for (int m = 1; m + 1 < poly.Count; m++) { waterMesh.triangles.Add(poly[0]); waterMesh.triangles.Add(poly[m]); waterMesh.triangles.Add(poly[m + 1]); }
    }

    // The ground by a lake: wet and dark right at the waterline, on a natural bank
    TvColor LakeBank(TvColor c, int k, float f2)
    {
        if (input.snow || wLvl == null || wLvl[k] < -1.6f || lakeLevel == null || float.IsNaN(lakeLevel[k]) || (quay != null && quay[k] > 0.05f)) return c;
        return c.Lerp(WetBank, 0.75f * Sm(-1.6f, -0.2f, wLvl[k] + (f2 - 0.5f) * 0.6f));
    }

    // ---- Streams and ditches ----

    struct StreamLine
    {
        public float[] xz;
        public float amount, width, water;          // as dug (Groove)
    }

    readonly List<StreamLine> streams = new List<StreamLine>();

    void Stream(float[] c, float amount, float width, float water) => streams.Add(new StreamLine { xz = c, amount = amount, width = width, water = water });

    // Where a stream's water is (no plants grow there)
    bool InStream(float x, float z)
    {
        if (OnCourseBridge(x, z)) return true;
        if (streams.Count == 0) return false;
        int i = (int)Math.Floor(x) + R, j = (int)Math.Floor(z) + R;
        if (i < 0 || j < 0 || i >= N - 1 || j >= N - 1) return false;
        float u = x + R - i, v = z + R - j;
        int k = j * N + i;
        return (water[k] * (1f - u) + water[k + 1] * u) * (1f - v) + (water[k + N] * (1f - u) + water[k + N + 1] * u) * v > 0.6f;
    }

    // The stream's bed at a place as it is dug; beyond the piece's edge the land with the groove the next piece digs there
    float BedHeight(in StreamLine s, float x, float z, float off)
    {
        float h;
        if (x < -R || x > R || z < -R || z > R) h = BaseHeight(x, z) - baseHeight + s.amount * (1f - Sm(0f, s.width, off));
        else h = H(x, z);
        if (input.town != null || HasBridges())
        {
            float land = CourseLandAt(x, z, h);
            if (land < h - 0.01f) return land;
            if (UnderBridgeDeck(x, z) && !OnTunnelWay(x, z) && !RoadOverDeck(x, z)) h -= 1.6f;
            else if (BridgeWater(x, z)) h -= 0.7f;
        }
        return h;
    }

    bool HasBridges() => townLines != null && townLines.Count > 0;

    static readonly float[] Across = { -1f, -0.62f, -0.3f, 0f, 0.3f, 0.62f, 1f };

    // A stream's water: a band along the map's line that follows its bed down the slope, with stones in it. Counted from
    // the line's own start, so the pieces on both sides of an edge make the same band. It runs the way the land falls
    // there (the map's lines are drawn either way); where the land is level, the way the whole line falls.
    void StreamBand(StreamLine s)
    {
        const float Step = 0.8f;
        float[] c = s.xz;
        int corners = c.Length / 2;
        var along = new float[corners];
        for (int p = 1; p < corners; p++)
        {
            float dx = c[p * 2] - c[p * 2 - 2], dz = c[p * 2 + 1] - c[p * 2 - 1];
            along[p] = along[p - 1] + (float)Math.Sqrt(dx * dx + dz * dz);
        }
        float length = along[corners - 1];
        if (length < 1f) return;
        int seg = 0;
        void At(float d, out float x, out float z)
        {
            d = Math.Max(0f, Math.Min(length, d));
            while (seg > 0 && along[seg] > d) seg--;
            while (seg < corners - 2 && along[seg + 1] < d) seg++;
            float l = along[seg + 1] - along[seg], t = l > 1e-4f ? (d - along[seg]) / l : 0f;
            x = c[seg * 2] + (c[seg * 2 + 2] - c[seg * 2]) * t;
            z = c[seg * 2 + 1] + (c[seg * 2 + 3] - c[seg * 2 + 1]) * t;
        }
        float Land(float d) { At(d, out float x, out float z); return BaseHeight(x, z); }
        // How much the whole line falls from its start to its end, by the mean height of its two halves
        float whole = 0f;
        int parts = Math.Max(4, Math.Min(24, (int)(length / 10f)));
        for (int p = 0; p < parts; p++) whole += (p < parts / 2 ? 1f : -1f) * Land(length * (p + 0.5f) / parts);
        whole = whole / (parts / 2) / (length * 0.5f);
        if (Math.Abs(whole) < 0.002f) whole = whole < 0f ? -0.002f : 0.002f;

        int rows = Math.Max(2, (int)(length / Step) + 1);
        float step = length / (rows - 1);
        int wide = Across.Length;
        int[] before = null, now = new int[wide];
        for (int row = 0; row < rows; row++)
        {
            float d = row * step;
            At(d, out float x, out float z);
            if (x < -R - 2f || x > R + 2f || z < -R - 2f || z > R + 2f) { before = null; continue; }
            At(d - 0.9f, out float x0, out float z0);
            At(d + 0.9f, out float x1, out float z1);
            float dx = x1 - x0, dz = z1 - z0, dl = (float)Math.Sqrt(dx * dx + dz * dz);
            if (dl < 1e-3f) { before = null; continue; }
            dx /= dl; dz /= dl;
            // The fall round here, and the bed evened out a little along the line
            float fall = (Land(d - 7f) - Land(d + 7f)) / Math.Max(1f, Math.Min(length, d + 7f) - Math.Max(0f, d - 7f));
            float bed = 0f;
            for (int q = -2; q <= 2; q++)
            {
                At(d + q * 0.7f, out float bx, out float bz);
                bed += BedHeight(s, bx, bz, 0f) * (q == 0 ? 0.3f : q == 1 || q == -1 ? 0.22f : 0.13f);
            }
            float pull = fall + Math.Max(-0.012f, Math.Min(0.012f, whole * 0.35f)), steep = Math.Abs(pull);
            float speed = (0.10f + Math.Min(0.75f, steep * 2.6f)) * Sm(0f, 0.004f, steep) * (pull < 0f ? -1f : 1f);
            float ax = x + ox, az = z + oz;
            float froth = Sm(0.05f, 0.32f, steep) * (0.55f + 0.7f * TvRandom.Noise(ax * 0.35f + 3f, az * 0.35f + 9f));
            // Wider and narrower along the line, deeper in places (as Groove wets the ground)
            float half = s.water * (0.7f + 0.6f * TvRandom.Noise(ax * 0.07f + 13.1f, az * 0.07f - 5.3f)) + 0.4f;
            float deep = 0.10f + 0.05f * s.water + 0.06f * TvRandom.Noise(ax * 0.22f + 31f, az * 0.22f + 5f) * (1f - froth * 0.5f);
            if (row == 0 || row == rows - 1) deep *= 0.5f;
            float fy = (float)Math.Sqrt(Math.Max(0.05f, 1f - speed * speed));
            for (int v = 0; v < wide; v++)
            {
                float off = Across[v] * half, px = x - dz * off, pz = z + dx * off;
                float ground = BedHeight(s, px, pz, Math.Abs(off));
                // Level across, but on a sloping side never standing higher over the ground than in the middle; nothing
                // at the band's own edges, nor on a road the stream goes under
                float top = Math.Min(bed + deep, ground + deep * 1.3f), depth = top - ground;
                if (v == 0 || v == wide - 1) depth = Math.Min(depth, -0.02f);
                // Out in a lake it has become the lake: its own surface lay on top of it as a grey sheet with sharp edges
                // (2026-12-30, Tranås by the island)
                float lake = IntoLake(px, pz);
                if (lake > 0f) { depth = Math.Min(depth, depth * (1f - lake) - 0.06f * lake); top -= 0.12f * lake; }
                if (OnFlat(px, pz)) { depth = -0.25f; top = ground - 0.1f; }
                now[v] = waterMesh.Vertex(px, top, pz, dx * speed, fy, dz * speed, WaterColor(depth, froth, StreamKind));
            }
            if (before != null)
            {
                At(d - step * 0.5f, out float mx, out float mz);
                // (each stretch belongs to the piece its middle is in)
                if (mx >= -R && mx < R && mz >= -R && mz < R)
                {
                    for (int v = 0; v + 1 < wide; v++)
                    {
                        int a = before[v], b = before[v + 1], e = now[v], f = now[v + 1];
                        waterMesh.triangles.Add(a); waterMesh.triangles.Add(b); waterMesh.triangles.Add(e);
                        waterMesh.triangles.Add(b); waterMesh.triangles.Add(f); waterMesh.triangles.Add(e);
                    }
                    StreamStones(s, mx, mz, dx, dz, half, froth);
                }
            }
            else before = new int[wide];
            (before, now) = (now, before);
        }
    }

    // How far a place is into a lake: 0 on land, 1 at its edge (the lake's own surface reaches a little up the bank)
    float IntoLake(float x, float z)
    {
        if (wLvl == null || lakeLevel == null) return 0f;
        float fx = Math.Max(0f, Math.Min(N - 1.001f, x + R)), fz = Math.Max(0f, Math.Min(N - 1.001f, z + R));
        int k = (int)fz * N + (int)fx;
        if (float.IsNaN(lakeLevel[k])) return 0f;
        float u = fx - (int)fx, v = fz - (int)fz;
        return Sm(-1.4f, 0.1f, (wLvl[k] * (1f - u) + wLvl[k + 1] * u) * (1f - v) + (wLvl[k + N] * (1f - u) + wLvl[k + N + 1] * u) * v);
    }

    // Tarmac: the stream goes under it in a pipe
    bool OnFlat(float x, float z)
    {
        if (flat == null) return false;
        int i = (int)Math.Round(x) + R, j = (int)Math.Round(z) + R;
        return i >= 0 && j >= 0 && i < N && j < N && flat[j * N + i];
    }

    // Stones in the bed and along its edges, more where the water runs fast. Drawn from the place alone.
    void StreamStones(in StreamLine s, float x, float z, float dx, float dz, float half, float froth)
    {
        float ax = x + ox, az = z + oz;
        float r = Dice(ax, az, 1f);
        if (r > 0.20f + 0.45f * froth || !Inside(x, z, 1f) || OnFlat(x, z) || BridgeWater(x, z)) return;
        float side = Dice(ax, az, 2f) * 2f - 1f, size = 0.12f + 0.20f * Dice(ax, az, 3f) * (0.6f + s.water * 0.5f);
        float off = side * half * 1.05f, px = x - dz * off, pz = z + dx * off;
        LayRock(RockFor(px, pz, size), px, pz, size, size * (0.7f + 0.3f * Dice(ax, az, 4f)), size * 0.35f, Dice(ax, az, 5f) * 6.283f, 0.62f + 0.22f * Dice(ax, az, 6f), pebbleMesh);
    }

    // A number 0..1 for a place, the same on every computer
    static float Dice(float x, float z, float n)
    {
        uint h = (uint)(int)Math.Floor(x * 16f) * 374761393u + (uint)(int)Math.Floor(z * 16f) * 668265263u + (uint)(int)n * 2246822519u;
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xffffff) / 16777216f;
    }

    // ---- Bogs ----

    // How far inside a marsh's open water a place is (above 0: water; in the noise's own measure, about 0.05 a metre)
    float PoolLevel(float x, float z, bool marsh, float strip)
    {
        if (!marsh && strip <= 0.4f) return -1f;
        x += ox;
        z += oz;
        float level = -1f;
        if (marsh) level = TvRandom.Patches(x * 0.13f + 11f, z * 0.13f - 4f) + TvRandom.Noise(x * 0.6f, z * 0.6f) * 0.1f - 0.6f;
        if (strip > 0.4f) level = Math.Max(level, Math.Min((TvRandom.Patches(x * 0.3f + 11f, z * 0.3f - 4f) - 0.38f) * 0.5f, (strip - 0.55f) * 0.3f));
        // Water lies only where the marsh is level: on a slope the surface ended up under the ground, and what showed was a
        // bare hollow with nothing growing in it
        if (level > -0.07f)
        {
            x -= ox;
            z -= oz;
            float sx = BaseHeight(x + 2f, z) - BaseHeight(x - 2f, z), sz = BaseHeight(x, z + 2f) - BaseHeight(x, z - 2f);
            level -= 0.4f * Sm(0.015f, 0.05f, (float)Math.Sqrt(sx * sx + sz * sz) * 0.25f);
        }
        return level;
    }

    // The bog's ground: down under its pools with soft sides, up in hummocks of bog moss between them (a decimetre or
    // two, only how it looks: the running speed comes from the map)
    float BogGround(float x, float z, bool marsh, float strip)
    {
        if (!marsh && strip <= 0.05f) return 0f;
        float level = PoolLevel(x, z, marsh, strip);
        float down = 0.36f * Sm(-0.05f, 0.04f, level);
        float ax = x + ox, az = z + oz;
        float hummock = Sm(0.45f, 0.75f, TvRandom.Noise(ax * 0.37f + 5f, az * 0.37f + 61f)) * 0.17f + (TvRandom.Noise(ax * 0.71f + 15f, az * 0.71f + 6f) - 0.5f) * 0.10f;
        return hummock * (marsh ? 1f : strip * 0.5f) * (1f - Sm(-0.07f, -0.01f, level)) - down;
    }

    // Is there any bog in this piece (its ground then carries how much bog every corner is, for TvVertexLit)
    bool AnyBog()
    {
        if (input.snow) return false;
        for (int k = 0; k < bog.Length; k++)
            if (bog[k] > 0.05f || (CellAt(k % N - R, k / N - R) & WorldCell.Marsh) != 0) return true;
        return false;
    }

    // How much of a ground corner is bog (0..1): its own cell and the ones round it, so the bog's edge is soft
    float BogShare(int k, byte cell)
    {
        if (Base(cell) == WorldCell.Water) return 0f;
        float x = k % N - R, z = k / N - R, sum = (cell & WorldCell.Marsh) != 0 ? 0.36f : 0f;
        if ((CellAt(x - 1.5f, z) & WorldCell.Marsh) != 0) sum += 0.16f;
        if ((CellAt(x + 1.5f, z) & WorldCell.Marsh) != 0) sum += 0.16f;
        if ((CellAt(x, z - 1.5f) & WorldCell.Marsh) != 0) sum += 0.16f;
        if ((CellAt(x, z + 1.5f) & WorldCell.Marsh) != 0) sum += 0.16f;
        return Math.Max(0f, Math.Max(sum, bog[k] * 0.9f) * (1f - Math.Min(1f, trackBlend[k] * 1.2f)) * (1f - Math.Min(1f, soil[k])));
    }

    // The corners made when the ground was cut (CutSteps, CutGroundEdges): as much bog as the grid's corner nearest them
    void BogOfCuts()
    {
        List<float> ranks = groundMesh.ranks, p = groundMesh.positions;
        if (ranks == null) return;
        for (int v = N * N; v < ranks.Count; v++)
        {
            int i = Math.Max(0, Math.Min(N - 1, (int)Math.Round(p[v * 3]) + R)), j = Math.Max(0, Math.Min(N - 1, (int)Math.Round(p[v * 3 + 2]) + R));
            ranks[v] = ranks[j * N + i];
        }
    }
}
