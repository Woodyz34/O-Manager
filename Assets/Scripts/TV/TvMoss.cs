using System;
using System.Collections.Generic;

// Moss with a body of its own on the stones (2026-12-23, Anders: the moss lay flat on the stones; it should stand out a few
// centimetres, and be made of many small plants as moss is).
//
// Two parts. A cap: a skin of its own over the parts of the stone that face up, lumpy, thickest in the middle, with a torn
// edge that stands a couple of centimetres off the rock. And small mats of moss shoots (TvUndergrowth.Moss) all over it and
// along its edge, drawn as copies close to the runner (RunTufts); the piece only says where they lie (TvWorld.stoneMoss).
public partial class TvWorldBuilder
{
    // One spot of moss in TvWorld.stoneMoss: x, y, z, scale, turn, tint, slope along x and along z
    public const int StoneMossSize = 8;

    TvMesh mossMesh;            // the caps
    TvShape[] mossPads;         // the mats on them

    // The cap of one stone, laid as TvMesh.Add lays the stone itself. Every stone its own: the edge and the lumps come from
    // where it lies.
    void MossCap(TvShape shape, float x, float y, float z, float s, float sy, float yaw, float tint, float slopeX, float slopeZ)
    {
        if (mossMesh == null || s < 0.42f || shape.uvs == null || !TreeLife.IsStone(shape.uvs[2])) return;
        float amount = (new TreeLife(x, z).StoneCode(shape.uvs[2]) - TvAtlas.Granite - 0.02f) / 0.47f;
        if (amount < 0.02f) return;
        float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw);

        // The stone's corners in the world, those at the same place as one (the stone has several where its faces break)
        float[] sp = shape.positions;
        var weld = new Dictionary<long, int>();
        var place = new List<float>();
        var of = new int[sp.Length / 3];
        for (int i = 0; i < of.Length; i++)
        {
            long key = Key(sp[i * 3], sp[i * 3 + 1], sp[i * 3 + 2]);
            if (!weld.TryGetValue(key, out of[i]))
            {
                weld[key] = of[i] = place.Count / 3;
                float px = sp[i * 3] * s, pz = sp[i * 3 + 2] * s, wx = px * cos + pz * sin, wz = -px * sin + pz * cos;
                place.Add(wx); place.Add(sp[i * 3 + 1] * sy + wx * slopeX + wz * slopeZ); place.Add(wz);
            }
        }
        float[] p = place.ToArray(), n = new float[p.Length];
        int[] t = shape.triangles;
        float edges = 0f;
        for (int f = 0; f < t.Length; f += 3)
        {
            int a = of[t[f]] * 3, b = of[t[f + 1]] * 3, c = of[t[f + 2]] * 3;
            Cross(p, a, b, c, out float nx, out float ny, out float nz);
            for (int k = 0; k < 3; k++)
            {
                int v = k == 0 ? a : k == 1 ? b : c;
                n[v] += nx; n[v + 1] += ny; n[v + 2] += nz;
            }
            float ex = p[a] - p[b], ey = p[a + 1] - p[b + 1], ez = p[a + 2] - p[b + 2];
            edges += (float)Math.Sqrt(ex * ex + ey * ey + ez * ez);
        }
        for (int i = 0; i < n.Length; i += 3) Unit(ref n[i], ref n[i + 1], ref n[i + 2]);

        // The skin's own corners: every face of the stone cut into cuts x cuts
        float each = edges / (t.Length / 3), want = Q >= 2 ? 0.13f : 0.2f;
        int cuts = Math.Max(1, Math.Min(4, (int)Math.Round(each / want)));
        var cap = new CapSkin(x + ox, z + oz);
        var grid = new int[(cuts + 1) * (cuts + 1)];
        for (int f = 0; f < t.Length; f += 3)
        {
            int a = of[t[f]] * 3, b = of[t[f + 1]] * 3, c = of[t[f + 2]] * 3;
            // (a face that looks down, and all round it do: no moss)
            if (n[a + 1] < -0.1f && n[b + 1] < -0.1f && n[c + 1] < -0.1f) continue;
            for (int i = 0; i <= cuts; i++)
                for (int j = 0; i + j <= cuts; j++)
                {
                    float u = (float)i / cuts, v = (float)j / cuts, w = 1f - u - v;
                    grid[i * (cuts + 1) + j] = cap.Corner(p[a] * w + p[b] * u + p[c] * v, p[a + 1] * w + p[b + 1] * u + p[c + 1] * v, p[a + 2] * w + p[b + 2] * u + p[c + 2] * v,
                        n[a] * w + n[b] * u + n[c] * v, n[a + 1] * w + n[b + 1] * u + n[c + 1] * v, n[a + 2] * w + n[b + 2] * u + n[c + 2] * v, amount);
                }
            for (int i = 0; i < cuts; i++)
                for (int j = 0; i + j < cuts; j++)
                {
                    int q = i * (cuts + 1) + j;
                    cap.Face(grid[q], grid[q + cuts + 1], grid[q + 1]);
                    if (i + j + 1 < cuts) cap.Face(grid[q + cuts + 1], grid[q + cuts + 2], grid[q + 1]);
                }
        }
        if (cap.tris.Count == 0) return;
        cap.Write(mossMesh, x, y, z, tint);
        if (world.stoneMoss == null || input.quality < 1) return;

        // The mats: evenly by area over the cap, more along its edge
        const float PerMetre = 18f;
        // (a dice of its own: the rest of the forest stands where it stood)
        var dice = new TvRandom((int)Math.Floor((x + ox) * 37f) * 7919 + (int)Math.Floor((z + oz) * 41f));
        float owed = dice.Value();
        for (int f = 0; f < cap.tris.Count; f += 3)
        {
            int a = cap.tris[f], b = cap.tris[f + 1], c = cap.tris[f + 2];
            float area = cap.Area(a, b, c), edge = Math.Min(cap.share[a], Math.Min(cap.share[b], cap.share[c])) < 0.02f ? 1.9f : 1f;
            owed += area * PerMetre * edge;
            while (owed > 0f)
            {
                owed -= 1f;
                float u = dice.Value(), v = dice.Value();
                if (u + v > 1f) { u = 1f - u; v = 1f - v; }
                float w = 1f - u - v;
                cap.At(a, b, c, w, u, v, out float mx, out float my, out float mz, out float nx, out float ny, out float nz);
                if (ny < 0.22f) continue;            // (on the steepest sides the skin alone: a mat would hang there like a curtain)
                float lean = Math.Min(1f, 0.9f * ny / Math.Max(0.01f, (float)Math.Sqrt(nx * nx + nz * nz))) / ny;
                List<float> rec = world.stoneMoss;
                rec.Add(x + mx); rec.Add(y + my); rec.Add(z + mz);
                rec.Add(dice.Range(0.75f, 1.2f) * (edge > 1f || ny < 0.5f ? 0.75f : 1f)); rec.Add(dice.Range(0f, 6.283f)); rec.Add(tint * dice.Range(0.62f, 0.86f));
                rec.Add(-nx * lean); rec.Add(-nz * lean);
            }
        }
    }

    static long Key(float x, float y, float z) =>
        ((long)(Math.Round(x * 500f) + 100000) << 42) | ((long)(Math.Round(y * 500f) + 100000) << 21) | (long)(Math.Round(z * 500f) + 100000);

    static void Cross(float[] p, int a, int b, int c, out float nx, out float ny, out float nz)
    {
        float ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2], wx = p[c] - p[a], wy = p[c + 1] - p[a + 1], wz = p[c + 2] - p[a + 2];
        nx = uy * wz - uz * wy; ny = uz * wx - ux * wz; nz = ux * wy - uy * wx;
    }

    static void Unit(ref float x, ref float y, ref float z)
    {
        float l = (float)Math.Sqrt(x * x + y * y + z * z);
        if (l < 1e-7f) { x = z = 0f; y = 1f; return; }
        x /= l; y /= l; z /= l;
    }

    // The mats of moss on the stones, from the piece the stones are in (chunkDetail)
    void StoneMoss()
    {
        List<float> from = input.stoneMoss;
        if (from == null || world.tuftRecords == null || mossPads == null) return;
        for (int i = 0; i + StoneMossSize <= from.Count; i += StoneMossSize)
        {
            float x = from[i] + input.stoneMossX, z = from[i + 2] + input.stoneMossZ;
            if (x < -R || x >= R || z < -R || z >= R) continue;
            AddTuft(TuftIndex(One(mossPads)), x, from[i + 1], z, from[i + 3], from[i + 4], from[i + 5], from[i + 6], from[i + 7]);
        }
    }

    // The moss skin of one stone while it is made
    class CapSkin
    {
        const float Rim = 0.016f;       // how far the edge stands off the rock

        readonly float wx, wz;          // where the stone lies, for the noise
        readonly Dictionary<long, int> welded = new Dictionary<long, int>();
        readonly Dictionary<long, int> cutAt = new Dictionary<long, int>();
        readonly List<float> foot = new List<float>(), up = new List<float>(), top = new List<float>(), lump = new List<float>();
        public readonly List<float> share = new List<float>();      // how much moss: 0 at the edge, below: none
        public readonly List<int> tris = new List<int>();
        readonly List<int> rim = new List<int>();                   // the edge, two corners a stretch

        public CapSkin(float x, float z) { wx = x; wz = z; }

        public int Corner(float x, float y, float z, float nx, float ny, float nz, float amount)
        {
            long key = Key(x, y, z);
            if (welded.TryGetValue(key, out int i)) return i;
            Unit(ref nx, ref ny, ref nz);
            // (the stone shader's own rule for where moss grows, TvAtlasLit: what faces up, in patches)
            float gx = wx + x + y * 0.63f, gz = wz + z - y * 0.57f;
            float patch = TvRandom.Noise(gx * 2.1f, gz * 2.1f) * 0.55f + TvRandom.Noise(gx * 6.3f + 9f, gz * 6.3f) * 0.3f + TvRandom.Noise(gx * 15f, gz * 15f + 5f) * 0.15f;
            float facing = Math.Max(0f, Math.Min(1f, (ny - 0.1f) * 1.4f));
            float m = facing * (0.35f + amount * 0.45f) + (patch - 0.5f) * 1.5f + amount * 0.3f - 0.46f;
            m = Math.Min(m, (ny - 0.2f) * 0.8f);
            float bump = TvRandom.Noise(gx * 4.6f + 31f, gz * 4.6f) * 0.6f + TvRandom.Noise(gx * 10.5f, gz * 10.5f + 17f) * 0.4f;
            return welded[key] = Put(x, y, z, nx, ny, nz, m, bump);
        }

        int Put(float x, float y, float z, float nx, float ny, float nz, float m, float bump)
        {
            foot.Add(x); foot.Add(y); foot.Add(z);
            up.Add(nx); up.Add(ny); up.Add(nz);
            share.Add(m);
            lump.Add(bump);
            // Thicker inwards: 2 cm at the edge, up to 8 in the middle, in cushions
            float k = Math.Max(0f, Math.Min(1f, m / 0.28f)), high = Rim + (float)Math.Sqrt(k) * (0.008f + 0.062f * bump);
            float ux = nx, uy = ny + 0.4f, uz = nz;
            Unit(ref ux, ref uy, ref uz);
            top.Add(x + ux * high); top.Add(y + uy * high); top.Add(z + uz * high);
            return share.Count - 1;
        }

        // Where the moss ends between two corners
        int Cut(int a, int b)
        {
            if (a > b) { int h = a; a = b; b = h; }
            long key = ((long)a << 32) | (uint)b;
            if (cutAt.TryGetValue(key, out int i)) return i;
            float f = Math.Max(0.04f, Math.Min(0.96f, share[a] / (share[a] - share[b])));
            float L(List<float> l, int k) => l[a * 3 + k] + (l[b * 3 + k] - l[a * 3 + k]) * f;
            return cutAt[key] = Put(L(foot, 0), L(foot, 1), L(foot, 2), L(up, 0), L(up, 1), L(up, 2), 0f, lump[a] + (lump[b] - lump[a]) * f);
        }

        public void Face(int a, int b, int c)
        {
            bool ia = share[a] > 0f, ib = share[b] > 0f, ic = share[c] > 0f;
            if (!ia && !ib && !ic) return;
            if (ia && ib && ic) { Tri(a, b, c); return; }
            // Turned so that one corner is alone on its side of the edge
            if (ib == ic) { }
            else if (ia == ic) { int h = a; a = b; b = c; c = h; ia = ib; }
            else { int h = a; a = c; c = b; b = h; ia = ic; }
            int ab = Cut(a, b), ac = Cut(a, c);
            if (ia) { Tri(a, ab, ac); rim.Add(ab); rim.Add(ac); }
            else { Tri(ab, b, c); Tri(ab, c, ac); rim.Add(ac); rim.Add(ab); }
        }

        void Tri(int a, int b, int c) { tris.Add(a); tris.Add(b); tris.Add(c); }

        public float Area(int a, int b, int c)
        {
            float[] p = { top[a * 3], top[a * 3 + 1], top[a * 3 + 2], top[b * 3], top[b * 3 + 1], top[b * 3 + 2], top[c * 3], top[c * 3 + 1], top[c * 3 + 2] };
            Cross(p, 0, 3, 6, out float x, out float y, out float z);
            return 0.5f * (float)Math.Sqrt(x * x + y * y + z * z);
        }

        public void At(int a, int b, int c, float w, float u, float v, out float x, out float y, out float z, out float nx, out float ny, out float nz)
        {
            float M(List<float> l, int k) => l[a * 3 + k] * w + l[b * 3 + k] * u + l[c * 3 + k] * v;
            x = M(top, 0); y = M(top, 1); z = M(top, 2);
            nx = M(up, 0); ny = M(up, 1); nz = M(up, 2);
            Unit(ref nx, ref ny, ref nz);
        }

        public void Write(TvMesh into, float x, float y, float z, float tint)
        {
            int count = share.Count;
            var n = new float[count * 3];
            float[] p = top.ToArray();
            for (int f = 0; f < tris.Count; f += 3)
            {
                Cross(p, tris[f] * 3, tris[f + 1] * 3, tris[f + 2] * 3, out float nx, out float ny, out float nz);
                for (int k = 0; k < 3; k++) { int v = tris[f + k] * 3; n[v] += nx; n[v + 1] += ny; n[v + 2] += nz; }
            }
            var at = new int[count];
            int Corner(float px, float py, float pz, float nx, float ny, float nz, float shade)
            {
                byte g = (byte)Math.Max(0f, Math.Min(255f, 235f * shade * tint));
                into.PadUvs(into.VertexCount);
                int i = into.Vertex(x + px, y + py, z + pz, nx, ny, nz, new TvColor(g, g, g));
                into.uvs.Add(px); into.uvs.Add(pz); into.uvs.Add(TvAtlas.StoneMoss);
                return i;
            }
            foreach (int v in tris)
            {
                if (at[v] != 0) continue;
                float nx = n[v * 3], ny = n[v * 3 + 1], nz = n[v * 3 + 2];
                Unit(ref nx, ref ny, ref nz);
                // light on the cushions' tops, dark between them and at the edge
                float k = Math.Max(0f, Math.Min(1f, share[v] / 0.2f));
                at[v] = 1 + Corner(p[v * 3], p[v * 3 + 1], p[v * 3 + 2], nx, ny, nz, (0.62f + 0.5f * lump[v]) * (0.8f + 0.2f * k));
            }
            foreach (int v in tris) into.triangles.Add(at[v] - 1);
            // The edge down to the rock, dark at its foot
            for (int r = 0; r < rim.Count; r += 2)
            {
                int a = rim[r], b = rim[r + 1];
                float ex = p[b * 3] - p[a * 3], ey = p[b * 3 + 1] - p[a * 3 + 1], ez = p[b * 3 + 2] - p[a * 3 + 2];
                // out from the moss: across the edge and the stone's own up
                float nx = ey * up[a * 3 + 2] - ez * up[a * 3 + 1], ny = ez * up[a * 3] - ex * up[a * 3 + 2], nz = ex * up[a * 3 + 1] - ey * up[a * 3];
                Unit(ref nx, ref ny, ref nz);
                int Low(int v) => Corner(foot[v * 3] - up[v * 3] * 0.01f + nx * 0.004f, foot[v * 3 + 1] - up[v * 3 + 1] * 0.01f + ny * 0.004f, foot[v * 3 + 2] - up[v * 3 + 2] * 0.01f + nz * 0.004f, nx, ny, nz, 0.3f);
                int High(int v) => Corner(p[v * 3], p[v * 3 + 1], p[v * 3 + 2], nx * 0.7f + up[v * 3] * 0.7f, ny * 0.7f + up[v * 3 + 1] * 0.7f, nz * 0.7f + up[v * 3 + 2] * 0.7f, 0.75f);
                int la = Low(a), lb = Low(b), ha = High(a), hb = High(b);
                into.triangles.Add(ha); into.triangles.Add(la); into.triangles.Add(hb);
                into.triangles.Add(hb); into.triangles.Add(la); into.triangles.Add(lb);
            }
        }
    }
}
