using System;

// The undergrowth close to the runner as real little plants (2026-12-23, Anders: the bushes looked like flat pictures):
// stems, folded leaves and grass blades of their own triangles, darker down inside the bush and light on top, so a patch
// has a depth that opens and closes as you run past. Farther out the same plants are plainer (level 0), and past that they are
// the cards of TvPlants.Patch, which nobody can tell apart at that distance.
//
// Drawn as copies (RunTufts), so a kind is made once. Every patch is about as wide as its card patch and stands on
// roots a little below the ground, so that nothing floats where the ground bends under it.
// Two sorts of parts: sprigs, small pictures of a few shoots (Docs/plant_tiles.py, four in a tile) that stand all ways round
// each other through the whole depth of the bush, and solid leaves, blades and stems of their own (TvAtlas.LeafSheet,
// Docs/leaf_sheet.py: nearly white, the corners' colours make them green, brown or purple).
public class TvUndergrowth
{
    readonly TvRandom r;
    readonly int seed;
    readonly TvShapeBuilder b;
    // How plain: 0 the closest level, 1 the plainer one with fewer and bigger parts, 2 the plainest, with fewer and bigger ones
    // still (2026-12-31, Anders: more versions between, so that none pops up)
    const float LeastParts = 0.42f, LeastSize = 1.25f;
    static float Few(int plain) => plain == 2 ? LeastParts : 1f;
    static float Big(int plain) => plain == 2 ? LeastSize : 1f;
    // How much wider the pictures are drawn than they are high: what fewer of them need to cover as much as the closest level's
    readonly float wide;
    static int Some(float n) => Math.Max(1, (int)(n + 0.5f));
    readonly float radius, height;

    const float Root = 0.07f;

    TvUndergrowth(int seed, int plain, float radius, float height)
    {
        this.seed = seed;
        r = new TvRandom(seed * 7919 + 11);
        b = new TvShapeBuilder(new TvRandom(seed));
        this.radius = radius;
        wide = plain == 0 ? 1f : plain == 1 ? 1.2f : 1.7f;
        this.height = height;
    }

    static float Cos(float a) => (float)Math.Cos(a);
    static float Sin(float a) => (float)Math.Sin(a);
    static TvColor Hex(string h) => TvColor.Hex(h);

    // The i-th part of a group (salt) gets random numbers of its own, so that it stands in the same place with the same shape at every
    // level; false where this level, with only `keep` parts of n, does without it (2026-12-31: each level threw its
    // parts out anew, so all the leaves of a bush were exchanged when it changed)
    bool Own(int i, int n, int keep, int salt)
    {
        r.Reseed(i, seed, salt);
        // (evenly spread over the patch, and what the plainest level has the others have too. Not the golden ratio: Spot turns by it,
        // and the parts kept were all on one side)
        return keep >= n || i * 0.7548777 % 1.0 < (double)keep / n;
    }

    // ---- The parts ----

    // The light on a leaf: half its own way up, half that of a round bush, so that the patch reads as a volume
    void Normal(float x, float y, float z, float lx, float ly, float lz, out float nx, out float ny, out float nz)
    {
        float ox = x / radius * 0.7f, oz = z / radius * 0.7f;
        nx = ox + lx * 0.7f; ny = 0.75f + ly * 0.7f; nz = oz + lz * 0.7f;
        float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
        nx /= l; ny /= l; nz /= l;
    }

    // How light it is at a height in the bush: dark down among the stems
    float Depth(float y, float top) => 0.4f + 0.6f * Math.Max(0f, Math.Min(1f, y / Math.Max(0.02f, top)));

    // A leaf from (x, y, z) along (dx, dy, dz), folded a little along its middle rib
    void Leaf(float x, float y, float z, float dx, float dy, float dz, float len, float wide, float fold, TvColor low, TvColor high)
    {
        float l = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        dx /= l; dy /= l; dz /= l;
        // across: level, at right angles to the leaf
        float sx = -dz, sz = dx, sl = (float)Math.Sqrt(sx * sx + sz * sz);
        if (sl < 0.05f) { sx = 1f; sz = 0f; sl = 1f; }
        sx /= sl; sz /= sl;
        float ux = -sz * dy, uy = sz * dx - sx * dz, uz = sx * dy;       // the leaf's upper side
        if (uy < 0f) { ux = -ux; uy = -uy; uz = -uz; }
        Normal(x, y, z, ux, uy, uz, out float nx, out float ny, out float nz);
        float h = wide * 0.5f, mx = x + dx * len * 0.48f + ux * fold * h, my = y + dy * len * 0.48f + uy * fold * h, mz = z + dz * len * 0.48f + uz * fold * h;
        b.Leaf4(x, y, z, mx + sx * h, my, mz + sz * h, mx - sx * h, my, mz - sz * h, x + dx * len, y + dy * len - len * 0.12f, z + dz * len,
                nx, ny, nz, sx * 0.35f, sz * 0.35f, low, high);
    }

    // A blade of grass, a stem: a narrow ribbon that bends over as it rises
    void Blade(float x, float y, float z, float az, float lean, float len, float wide, float bend, int parts, TvColor low, TvColor high, float face = 99f)
    {
        float ca = Cos(az), sa = Sin(az), fa = face > 90f ? az + 1.5708f : face, hx = Cos(fa) * wide * 0.5f, hz = Sin(fa) * wide * 0.5f;
        float px = x, py = y, pz = z, a = lean, step = len / parts;
        int l0 = -1, r0 = -1;
        for (int k = 0; k <= parts; k++)
        {
            float f = k / (float)parts, w = 1f - f * f * 0.75f;
            Normal(px, py, pz, -ca * 0.4f, 0.4f, -sa * 0.4f, out float nx, out float ny, out float nz);
            TvColor c = low.Lerp(high, f);
            if (k == parts)
            {
                b.Tip(l0, r0, px, py, pz, nx, ny, nz, c);
                break;
            }
            b.Ring(px, py, pz, hx * w, hz * w, nx, ny, nz, c, f, ref l0, ref r0);
            px += ca * Sin(a) * step; pz += sa * Sin(a) * step; py += Cos(a) * step;
            a += bend / parts;
        }
    }

    void Berry(float x, float y, float z, float size, TvColor c) => b.Bead(x, y, z, size, c);

    // Where the i-th of n stems stands: evenly over the round patch, a little out of step
    void Spot(int i, int n, out float x, out float z, out float away)
    {
        float d = (float)Math.Sqrt((i + 0.5f) / n), a = i * 2.39996f + r.Range(-0.35f, 0.35f);
        away = Math.Min(1f, d * r.Range(0.88f, 1.1f));
        x = Cos(a) * away * radius; z = Sin(a) * away * radius;
    }

    // ---- The kinds ----

    // The sprigs' pictures: tile, which quarter of it, and the part of that quarter the plant fills (u from, u to, v up to)
    public enum Sprig { Bilberry, Lingon, Heather, Crowberry, Grass, Moss, Raspberry, Sorrel, MossClump, MossShoot, ForkMoss, MossStars, LichenTop, LichenTop2, LichenBush, LichenBush2 }
    static readonly float[][] Crop =
    {
        new[] { 0.2f, 0.93f, 0.82f }, new[] { 0.21f, 0.77f, 0.75f }, new[] { 0.21f, 0.86f, 0.88f }, new[] { 0.22f, 0.81f, 0.94f },
        new[] { 0f, 1f, 0.93f }, new[] { 0f, 1f, 0.83f }, new[] { 0.11f, 0.86f, 1f }, new[] { 0.06f, 0.95f, 0.92f },
        new[] { 0.08f, 0.94f, 0.9f }, new[] { 0.19f, 0.88f, 0.95f }, new[] { 0f, 0.95f, 0.71f }, new[] { 0.07f, 0.94f, 0.94f },
        new[] { 0.04f, 0.96f, 0.96f }, new[] { 0.04f, 0.96f, 0.96f }, new[] { 0.02f, 0.98f, 0.82f }, new[] { 0.02f, 0.98f, 0.82f }
    };

    // One sprig: its foot at (x, y, z), standing along (dx, dy, dz), size metres high, turned `turn` round its own axis
    void Twig(Sprig kind, float x, float y, float z, float dx, float dy, float dz, float size, float turn, TvColor low, TvColor high)
    {
        float l = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        dx /= l; dy /= l; dz /= l;
        // two directions across it, and the one it is turned to
        float ax = Math.Abs(dy) > 0.9f ? 1f : 0f, ay = Math.Abs(dy) > 0.9f ? 0f : 1f;
        float px = ay * dz, py = -ax * dz, pz = ax * dy - ay * dx, pl = (float)Math.Sqrt(px * px + py * py + pz * pz);
        px /= pl; py /= pl; pz /= pl;
        float qx = dy * pz - dz * py, qy = dz * px - dx * pz, qz = dx * py - dy * px, c = Cos(turn), s = Sin(turn);
        float sx = px * c + qx * s, sy = py * c + qy * s, sz = pz * c + qz * s;
        int k = (int)kind;
        float[] cut = Crop[k];
        float left = (cut[0] - 0.5f) * size * wide, right = (cut[1] - 0.5f) * size * wide, top = cut[2] * size;
        float u = (k % 4 % 2) * 0.5f, v = (k % 4 / 2) * 0.5f, tile = k < 4 ? TvAtlas.SprigsLow : k < 8 ? TvAtlas.SprigsHigh : k < 12 ? TvAtlas.MossSprigs : TvAtlas.ReindeerLichen;
        Normal(x, y, z, 0f, 0.6f, 0f, out float nx, out float ny, out float nz);
        Normal(x + dx * size, y, z + dz * size, dx, 0.6f, dz, out float mx, out float my, out float mz);
        b.Quad(x + sx * left, y + sy * left, z + sz * left, x + sx * right, y + sy * right, z + sz * right,
               x + sx * right + dx * top, y + sy * right + dy * top, z + sz * right + dz * top, x + sx * left + dx * top, y + sy * left + dy * top, z + sz * left + dz * top,
               nx, ny, nz, mx, my, mz, u + cut[0] * 0.5f, u + cut[1] * 0.5f, v, v + cut[2] * 0.5f, tile, low, high);
    }

    // How high the bush is at a place in the patch: clumps, higher here and lower there, lowest at the edge
    float Top(float x, float z, float away, int seed) =>
        height * (0.45f + 0.75f * TvRandom.Noise(x * 4.3f + seed * 3.7f, z * 4.3f + 9f)) * (1.08f - 0.45f * away * away);

    // A low bush (bilberry, lingonberry, heather, crowberry, moss, raspberry ...): count sprigs on all levels between
    // the ground and the uneven top, dark inside; stem: bare stems below it; leaves: solid leaves among them; berry: berries
    public static TvShape Bush(int seed, int plain, float radius, float height, Sprig kind, int count, float size, float lean, float low, TvColor tint,
                               string stem = null, int leaves = 0, float leaf = 0.02f, string leafLow = null, string leafHigh = null, string berry = null, float berrySize = 0.006f)
    {
        var p = new TvUndergrowth(seed, plain, radius, height);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        int n = full ? count : Some(count / 2 * few);
        if (!full) size *= 1.5f * big;
        for (int i = 0; i < count; i++)
        {
            if (!p.Own(i, count, n, 1)) continue;
            p.Spot(i, count, out float x, out float z, out float away);
            float top = p.Top(x, z, away, seed), sz = Math.Min(size * r.Range(0.75f, 1.2f), top * 1.25f + 0.02f);
            // (more of them up in the crown than down at the ground)
            float foot = Math.Max(-0.02f, (top - sz * 0.8f) * (float)Math.Sqrt(r.Range(low, 1f)));
            float out_ = lean * (0.3f + away) * r.Range(0.4f, 1.3f), a = (float)Math.Atan2(z, x) + r.Range(-1.1f, 1.1f);
            float shade = r.Range(0.86f, 1.1f);
            TvColor lo = tint.Shade(p.Depth(foot, height) * shade * 0.85f), hi = tint.Shade(p.Depth(foot + sz * 0.8f, height) * shade);
            p.Twig(kind, x, foot, z, Cos(a) * out_, 1f, Sin(a) * out_, sz, r.Range(0f, 3.1416f), lo, hi);
        }
        if (!full) return p.b.Done();
        if (stem != null)
        {
            TvColor cs = Hex(stem);
            int m = count / 5;
            for (int i = 0; i < m; i++)
            {
                p.Spot(i, m, out float x, out float z, out float away);
                float top = p.Top(x, z, away, seed), a = (float)Math.Atan2(z, x) + r.Range(-1f, 1f);
                p.Blade(x, -Root, z, a, 0.1f + 0.3f * away, top * 0.85f + Root, 0.004f + 0.005f * height, 0.2f, 1, cs.Shade(0.5f), cs, r.Range(0f, 3.14f));
            }
        }
        TvColor c0 = Hex(leafLow ?? "#ffffff"), c1 = Hex(leafHigh ?? "#ffffff");
        for (int i = 0; i < leaves; i++)
        {
            p.Spot(i, leaves, out float x, out float z, out float away);
            float top = p.Top(x, z, away, seed), y = top * r.Range(0.6f, 1.05f), a = r.Range(0f, 6.283f);
            TvColor c = c0.Lerp(c1, r.Value()).Shade(p.Depth(y, height) * r.Range(0.85f, 1.08f));
            p.Leaf(x, y, z, Cos(a), r.Range(0f, 0.8f), Sin(a), leaf * r.Range(0.8f, 1.2f), leaf * 0.62f, 0.35f, c.Shade(0.85f), c);
            if (berry != null && i % 9 == 0) p.Berry(x + 0.012f, y - 0.008f, z, berrySize * r.Range(0.85f, 1.15f), Hex(berry).Shade(r.Range(0.8f, 1.1f)));
        }
        return p.b.Done();
    }

    // The heads that are not flowers (Grass): ears of grass and sedge, cotton grass
    public const string Straw = "#a8946a", Spike = "#5a4630", Cotton = "#d8d5c8";

    // Grass, sedge, reed: blades. spread: how much of the patch the roots cover (0.2 a tussock, 1 a lawn); heads: seed heads
    // or flowers on some of the stems
    public static TvShape Grass(int seed, int plain, float radius, float height, int blades, float wide, float spread, float lean, float bend, string low, string high,
                                string[] heads = null, float share = 0f, float headSize = 0.02f, int tufts = 0, TvColor tint = default, float foot = 0.5f)
    {
        var p = new TvUndergrowth(seed, plain, radius, height);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        TvColor c0 = Hex(low), c1 = Hex(high);
        // whole tufts as sprigs, and single blades and stems standing out of them (a reed's are low down only: drawn out
        // to a man's height the picture's leaves were as broad as hands)
        int many = full ? tufts : (int)(tufts * 2 / 5 * few + 0.5f);
        for (int i = 0; i < tufts; i++)
        {
            if (!p.Own(i, tufts, many, 1)) continue;
            p.Spot(i, tufts, out float x, out float z, out float away);
            float a = (float)Math.Atan2(z, x) + r.Range(-0.9f, 0.9f), out_ = lean * (spread < 0.6f ? 1.6f : 0.8f) * away * r.Range(0.5f, 1.2f);
            float size = (spread > 0.6f ? p.Top(x, z, away * 0.6f, seed) * 1.15f : height * 1.1f) * (height > 1f ? 0.55f : 1f) * r.Range(0.8f, 1.2f) * (full ? 1f : 1.25f) * (plain == 2 && height < 1f ? 1.1f : 1f), shade = r.Range(0.82f, 1.1f);
            p.Twig(Sprig.Grass, x * spread, -0.015f, z * spread, Cos(a) * out_, 1f, Sin(a) * out_, size, r.Range(0f, 3.1416f), tint.Shade(foot * shade), tint.Shade(shade));
        }
        int n = full ? blades : Some(blades * 2 / 5 * few);
        for (int i = 0; i < blades; i++)
        {
            if (!p.Own(i, blades, n, 2)) continue;
            p.Spot(i, blades, out float x, out float z, out float away);
            float az = (float)Math.Atan2(z, x) + r.Range(-1.2f, 1.2f);
            x *= spread; z *= spread;
            float tall = height * (spread > 0.6f ? 0.5f + 0.55f * TvRandom.Noise(x * 3.7f + seed * 2.3f, z * 3.7f + 5f) : 0.72f) + height * r.Range(-0.12f, 0.3f);
            float shade = r.Range(0.8f, 1.12f);
            TvColor lo = c0.Shade(foot), hi = c0.Lerp(c1, r.Range(0.3f, 1f)).Shade(shade);
            bool head = heads != null && r.Value() < share;
            float l = lean * (0.25f + away) * r.Range(0.6f, 1.2f), be = head ? bend * 0.25f : bend * r.Range(0.5f, 1.3f);
            if (head) { tall *= 1.25f; l *= 0.5f; }
            p.Blade(x, -Root * 0.6f, z, az, l, tall + Root * 0.6f, wide * (full ? 1f : plain == 1 ? 2.4f : 4.8f) * r.Range(0.8f, 1.2f) * (head ? 0.6f : 1f), be, full ? 3 : 2, lo, hi, az + 1.57f + r.Range(-0.7f, 0.7f));
            if (!head) continue;
            // the end of the stem, near enough
            float a = l + be * 0.5f, ex = x + Cos(az) * Sin(a) * tall, ey = Cos(a) * tall, ez = z + Sin(az) * Sin(a) * tall;
            string which = heads[Math.Min(heads.Length - 1, (int)(r.Value() * heads.Length))];
            TvColor ch = Hex(which).Shade(r.Range(0.85f, 1.1f));
            if (which == Straw || which == Spike)
            {
                // the ear of a grass or a sedge: narrow, along the stem's end and a little over it
                float ear = headSize * r.Range(2.2f, 3.4f);
                p.Blade(ex - Cos(az) * Sin(a) * ear * 0.4f, ey - Cos(a) * ear * 0.4f, ez - Sin(az) * Sin(a) * ear * 0.4f, az, a, ear, headSize * (full ? 0.38f : 0.7f), 0.15f, 2, ch.Shade(0.8f), ch, az + 1.57f + r.Range(-0.7f, 0.7f));
                continue;
            }
            if (which == Cotton)
            {
                // cotton grass: a soft tuft hanging to one side
                int hairs = full ? 8 : 3;
                for (int k = 0; k < hairs; k++)
                {
                    float la = az + r.Range(-1.3f, 1.3f), size = headSize * (full ? 1.1f : 1.25f) * r.Range(0.75f, 1.2f);
                    p.b.Needle(ex, ey, ez, Cos(la) * 0.8f, r.Range(-1.1f, 0.5f), Sin(la) * 0.8f, size, size * (full ? 0.34f : 0.5f), ch, ch.Shade(0.9f));
                }
                continue;
            }
            int petals = full ? 5 : 3;
            float round = r.Range(0f, 6.283f), open = r.Range(0.15f, 0.6f);
            // (a daisy's yellow eye; the rest darker in the middle)
            TvColor eye = ch.r > 200 && ch.b > 170 ? Hex("#c9992a") : ch.Shade(0.6f);
            for (int k = 0; k < petals; k++)
            {
                float la = round + k * 6.283f / petals + r.Range(-0.12f, 0.12f);
                if (full) p.b.Petal(ex, ey, ez, Cos(la), open + r.Range(-0.12f, 0.12f), Sin(la), headSize * 0.85f, headSize * 0.8f, eye, ch);
                else p.b.Petal(ex, ey, ez, Cos(la), 0.25f, Sin(la), headSize * 0.9f, headSize * 1.3f, eye, ch);
            }
        }
        return p.b.Done();
    }

    // Moss (2026-12-23, Anders: "små små växter som många tillsammans bildar mossa"): a mat of small feathery shoots lying
    // over each other on low cushions, with single shoots standing out of it, most of them along the edge. kind 0: feather
    // moss (red stem moss, stair-step moss); 1: fork moss, a round tuft of long thin leaves; 2: haircap moss, stars on stems.
    // clumps: how many small pictures lie in it; shoots: how many stand
    public static TvShape Moss(int seed, int plain, float radius, float height, int kind, int clumps, int shoots)
    {
        var p = new TvUndergrowth(seed, plain, radius, height);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        int n = full ? clumps : Some((clumps + 1) / 2 * few), m = full ? shoots : Some(shoots / 3 * few);
        float size = (kind == 2 ? 0.1f : 0.13f) * (full ? 1f : 1.35f * big);
        // The cushions' height at a place, falling to the ground at the mat's edge
        float Swell(float x, float z, float away) => height * (0.25f + 0.95f * TvRandom.Noise(x * 7f + seed * 1.7f, z * 7f + 3f)) * (1f - away * away * away);
        for (int i = 0; i < clumps; i++)
        {
            if (!p.Own(i, clumps, n, 1)) continue;
            p.Spot(i, clumps, out float x, out float z, out float away);
            float a = r.Range(0f, 6.283f), sz = size * r.Range(0.8f, 1.2f), y = Swell(x, z, away) + r.Range(-0.004f, 0.012f);
            // Tilted as the cushion is there, and a little its own way, so the pictures cut into each other
            float ca = Cos(a), sa = Sin(a), e = 0.05f, reach = radius + 0.001f;
            float rise = (Swell(x + ca * e, z + sa * e, Math.Min(1f, Len(x + ca * e, z + sa * e) / reach)) - Swell(x - ca * e, z - sa * e, Math.Min(1f, Len(x - ca * e, z - sa * e) / reach))) / (2f * e);
            rise = Math.Max(-0.9f, Math.Min(0.9f, rise)) + r.Range(-0.3f, 0.45f);
            // golden, green and dark ones among each other, darker down between the cushions
            float g = r.Value();
            TvColor c = (g < 0.25f ? new TvColor(255, 248, 222) : g < 0.6f ? new TvColor(206, 236, 206) : new TvColor(232, 248, 220)).Shade((0.55f + 0.5f * Math.Min(1f, y / Math.Max(0.01f, height))) * r.Range(0.9f, 1.08f));
            p.Twig(kind == 2 ? Sprig.MossStars : Sprig.MossClump, x - ca * sz * 0.48f, y - rise * sz * 0.48f, z - sa * sz * 0.48f, ca, rise, sa, sz, r.Range(-0.25f, 0.25f), c, c);
        }
        for (int i = 0; i < shoots; i++)
        {
            if (!p.Own(i, shoots, m, 2)) continue;
            p.Spot(i, shoots, out float x, out float z, out float away);
            float a = (float)Math.Atan2(z, x) + r.Range(-1.3f, 1.3f), y = Swell(x, z, away) - 0.012f, sz, lean;
            if (kind == 0) { sz = r.Range(0.045f, 0.065f); lean = r.Range(0.5f, 2.2f); }
            else if (kind == 1) { sz = r.Range(0.07f, 0.1f); lean = 0.15f + 1.1f * away; }
            else { sz = r.Range(0.05f, 0.08f); lean = r.Range(0.1f, 0.8f); }
            float sh = r.Range(0.85f, 1.12f);
            p.Twig(kind == 0 ? Sprig.MossShoot : kind == 1 ? Sprig.ForkMoss : Sprig.Moss, x, y, z, Cos(a) * lean, 1f, Sin(a) * lean, sz * (full ? 1f : 1.3f * big),
                   kind == 0 ? r.Range(-0.5f, 0.5f) : r.Range(0f, 3.1416f), White.Shade(0.55f * sh), White.Shade(sh));
        }
        return p.b.Done();
    }

    // Reindeer lichen (2026-12-23; it used to be a lump with a white picture on it): a low springy cushion of branches that
    // fork again and again. The cushion's outline is uneven, longer than wide
    public static TvShape Lichen(int seed, int plain, float rx, float rz, float height, int clumps, int bushes)
    {
        var p = new TvUndergrowth(seed, plain, rx, height);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        int n = full ? clumps : Some((clumps + 1) / 2 * few), m = full ? bushes : (int)(bushes / 2 * few + 0.5f);
        if (!full) big *= 1.35f;
        // How much of the way out the cushion goes in a direction
        float Out(float a) => 0.62f + 0.55f * TvRandom.Noise(Cos(a) * 1.7f + seed * 3.1f, Sin(a) * 1.7f + 5f);
        for (int i = 0; i < clumps + bushes; i++)
        {
            bool top = i < clumps;
            if (top ? !p.Own(i, clumps, n, 1) : !p.Own(i - clumps, bushes, m, 2)) continue;
            p.Spot(top ? i : i - clumps, top ? clumps : bushes, out float x, out float z, out float away);
            float a = (float)Math.Atan2(z, x), o = Out(a);
            x *= o; z *= o * rz / rx;
            float swell = height * (0.55f + 0.6f * TvRandom.Noise(x * 9f + seed, z * 9f)) * (1f - 0.75f * away * away * away), shade = r.Range(0.86f, 1.06f);
            if (top)
            {
                float b = r.Range(0f, 6.283f), sz = 0.13f * big * r.Range(0.85f, 1.2f), rise = r.Range(-0.25f, 0.25f) - 0.7f * away * away * Cos(b - a);
                TvColor c = White.Shade((0.45f + 0.5f * Math.Min(1f, swell / height)) * shade);
                p.Twig(r.Value() < 0.5f ? Sprig.LichenTop : Sprig.LichenTop2, x - Cos(b) * sz * 0.5f, swell - rise * sz * 0.5f, z - Sin(b) * sz * 0.5f, Cos(b), rise, Sin(b), sz, r.Range(-0.2f, 0.2f), c, c);
            }
            else
            {
                float lean = 0.1f + 0.9f * away, sz = 0.085f * big * r.Range(0.85f, 1.2f);
                p.Twig(r.Value() < 0.5f ? Sprig.LichenBush : Sprig.LichenBush2, x, Math.Max(-0.01f, swell - sz * 0.62f), z, Cos(a) * lean, 1f, Sin(a) * lean, sz, r.Range(0f, 3.1416f), White.Shade(0.55f * shade), White.Shade(shade));
            }
        }
        return p.b.Done();
    }

    static readonly TvColor White = new TvColor(255, 255, 255);
    static float Len(float x, float z) => (float)Math.Sqrt(x * x + z * z);

    // Wood sorrel and its like: small pictures of leaves seen from above, held out nearly level at uneven heights, and
    // solid leaves on thin stalks between them
    public static TvShape Herbs(int seed, int plain, float radius, float height, int mats, int stalks, float leaf, string low, string high)
    {
        var p = new TvUndergrowth(seed, plain, radius, height);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        TvColor c0 = Hex(low), c1 = Hex(high), white = new TvColor(255, 255, 255);
        int n = full ? mats : Some(mats * 2 / 5 * few);
        float size = full ? 0.17f : 0.27f * big;
        for (int i = 0; i < mats; i++)
        {
            if (!p.Own(i, mats, n, 1)) continue;
            p.Spot(i, mats, out float x, out float z, out float away);
            float y = height * r.Range(0.35f, 0.9f) * (1f - 0.4f * away * away), a = r.Range(0f, 6.283f), sz = size * r.Range(0.8f, 1.2f);
            TvColor c = white.Shade(p.Depth(y, height) * r.Range(0.85f, 1.08f));
            // lying, a little tilted: turned a quarter so that its across stays level
            p.Twig(Sprig.Sorrel, x - Cos(a) * sz * 0.5f, y, z - Sin(a) * sz * 0.5f, Cos(a), r.Range(-0.12f, 0.3f), Sin(a), sz, r.Range(-0.2f, 0.2f), c, c);
        }
        if (!full) return p.b.Done();
        for (int i = 0; i < stalks; i++)
        {
            p.Spot(i, stalks, out float x, out float z, out float _);
            float tall = height * r.Range(0.8f, 1.4f), az = r.Range(0f, 6.283f), size1 = leaf * r.Range(0.75f, 1.2f);
            TvColor c = c0.Lerp(c1, r.Value()).Shade(r.Range(0.85f, 1.05f));
            p.Blade(x, -Root * 0.5f, z, az, 0.1f, tall + Root * 0.5f, 0.004f, 0.1f, 1, c0.Shade(0.5f), c0, r.Range(0f, 3f));
            for (int k = 0; k < 3; k++)
            {
                float a = az + k * 2.094f;
                p.Leaf(x, tall, z, Cos(a), r.Range(-0.1f, 0.2f), Sin(a), size1, size1 * 0.95f, 0.25f, c.Shade(0.85f), c);
            }
        }
        return p.b.Done();
    }

    // Ferns: fronds arching out from the middle (rise 0.9) or, for bracken, held out nearly level on a stalk (stalk > 0)
    public static TvShape Fern(int seed, int plain, int fronds, float length, float wide, float rise, float stalk, string stem)
    {
        var p = new TvUndergrowth(seed, plain, length, length * 0.7f + stalk);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        TvColor c0 = Hex(stem);
        float az0 = r.Range(0f, 6.283f);
        for (int i = 0; i < fronds; i++)
        {
            p.Own(i, 1, 1, 1);
            float az = az0 + i * 6.283f / fronds + r.Range(-0.3f, 0.3f), ca = Cos(az), sa = Sin(az), len = length * r.Range(0.75f, 1.1f);
            float x = ca * 0.03f, z = sa * 0.03f, y = -0.02f;
            if (stalk > 0f)
            {
                float st = stalk * r.Range(0.8f, 1.1f);
                p.Blade(x, -Root, z, az, 0.25f, st + Root, 0.014f, 0.1f, 1, c0.Shade(0.5f), c0, az + 1.57f);
                x += ca * 0.3f * st; z += sa * 0.3f * st; y = st * 0.95f;
            }
            float lit = r.Range(0.68f, 0.88f), warm = r.Range(0.96f, 1.08f);
            p.b.Frond(x, y, z, az, len, wide * len / length, rise * r.Range(0.85f, 1.1f), full ? 5 : plain == 1 ? 3 : 2, stalk > 0f ? TvAtlas.Bracken : TvAtlas.Fern,
                      new TvColor((byte)(140f * lit * warm), (byte)(140f * lit), (byte)(140f * lit)), new TvColor((byte)(255f * lit * warm), (byte)(255f * lit), (byte)(215f * lit)));
        }
        return p.b.Done();
    }

    // Wood horsetail: thin stems with whorls of fine drooping branches and air between them
    public static TvShape Horsetail(int seed, int plain, float radius, float height, int stems, string low, string high)
    {
        var p = new TvUndergrowth(seed, plain, radius, height);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        TvColor c0 = Hex(low), c1 = Hex(high);
        int n = full ? stems : Some(stems * 3 / 5 * few), whorls = full ? 7 : 4, rays = full ? 7 : 4;
        for (int i = 0; i < stems; i++)
        {
            if (!p.Own(i, stems, n, 1)) continue;
            p.Spot(i, stems, out float x, out float z, out float _);
            float tall = height * r.Range(0.6f, 1.1f), turn = r.Range(0f, 6f);
            TvColor c = c0.Lerp(c1, r.Range(0.2f, 1f));
            p.Blade(x, -Root, z, turn, r.Range(0f, 0.14f), tall + Root, full ? 0.005f : 0.008f * big, 0f, 1, c0.Shade(0.6f), c0, turn);
            for (int k = 0; k < whorls; k++)
            {
                float f = 0.3f + 0.68f * k / (whorls - 1), len = tall * 0.24f * (1.15f - 0.85f * f);
                for (int e = 0; e < rays; e++)
                {
                    float a = turn + k * 0.7f + e * 6.283f / rays;
                    p.b.Needle(x, tall * f, z, Cos(a), -0.1f, Sin(a), len, full ? 0.006f : plain == 1 ? 0.018f : 0.036f, c.Shade(0.75f), c.Shade(p.Depth(tall * f, height)));
                }
            }
        }
        return p.b.Done();
    }

    // Fireweed: tall stems with narrow leaves all the way up and a long spike of flowers
    // Stinging nettles (2026-12-26, Anders: a clear-cut should look hard to get through): stems close together, the broad
    // leaves in pairs, each pair across the one below, pale tassels under the upper ones
    public static TvShape Nettle(int seed, int plain, float radius, float height, int stems)
    {
        var p = new TvUndergrowth(seed, plain, radius, height);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        TvColor c0 = Hex("#2c4d1c"), c1 = Hex("#547a33"), tassel = Hex("#a3ae70");
        int pairs = full ? 9 : plain == 1 ? 5 : 3;
        for (int i = 0; i < stems; i++)
        {
            p.Own(i, 1, 1, 1);
            p.Spot(i, stems, out float x, out float z, out float _);
            float tall = height * r.Range(0.65f, 1.1f), az = r.Range(0f, 6.283f), lean = r.Range(0f, 0.1f), ca = Cos(az) * Sin(lean), sa = Sin(az) * Sin(lean);
            p.Blade(x, -Root, z, az, lean, tall + Root, full ? 0.008f : 0.014f, 0f, 2, Hex("#4c5a2c"), Hex("#6d7f3c"), r.Range(0f, 3f));
            for (int k = 0; k < pairs; k++)
            {
                float f = 0.16f + 0.82f * k / (pairs - 1), len = 0.115f * (1.05f - 0.6f * f * f) * (full ? 1.1f : 1.5f * (plain == 2 ? 1.3f : 1f)), sh = p.Depth(f * tall, height * 0.6f) * r.Range(0.85f, 1.1f);
                for (int e = 0; e < 2; e++)
                {
                    float a = az + k * 1.5708f + e * 3.1416f;
                    p.Leaf(x + ca * f * tall, f * tall, z + sa * f * tall, Cos(a), r.Range(-0.45f, 0.15f), Sin(a), len * r.Range(0.88f, 1.12f), len * 0.62f, 0.25f, c0.Shade(sh), c1.Shade(sh));
                    if (full && f > 0.45f && f < 0.95f)
                        p.Leaf(x + ca * f * tall, f * tall, z + sa * f * tall, Cos(a + 0.8f), -0.7f, Sin(a + 0.8f), 0.05f, 0.012f, 0.2f, tassel.Shade(0.8f), tassel);
                }
            }
        }
        return p.b.Done();
    }

    public static TvShape Fireweed(int seed, int plain, float radius, float height, int stems)
    {
        var p = new TvUndergrowth(seed, plain, radius, height);
        bool full = plain == 0;
        float few = Few(plain), big = Big(plain);
        TvRandom r = p.r;
        TvColor c0 = Hex("#466b2a"), c1 = Hex("#6f9a40"), cf = Hex("#b0468f");
        int leaves = full ? 18 : plain == 1 ? 7 : 3, flowers = full ? 16 : plain == 1 ? 6 : 3;
        for (int i = 0; i < stems; i++)
        {
            p.Own(i, 1, 1, 1);
            p.Spot(i, stems, out float x, out float z, out float _);
            float tall = height * r.Range(0.65f, 1.1f), az = r.Range(0f, 6.283f), lean = r.Range(0f, 0.12f), ca = Cos(az) * Sin(lean), sa = Sin(az) * Sin(lean);
            p.Blade(x, -Root, z, az, lean, tall + Root, full ? 0.009f : 0.014f, 0f, 2, Hex("#6b4a34"), c0, r.Range(0f, 3f));
            for (int k = 0; k < leaves; k++)
            {
                float f = 0.12f + 0.56f * k / leaves, a = az + k * 2.4f, sh = p.Depth(f * tall, height * 0.6f) * r.Range(0.85f, 1.1f);
                p.Leaf(x + ca * f * tall, f * tall, z + sa * f * tall, Cos(a), 0.35f, Sin(a), 0.12f * r.Range(0.8f, 1.15f), full ? 0.021f : 0.045f * (plain == 2 ? 2f : 1f), 0.3f, c0.Shade(sh), c1.Shade(sh));
            }
            for (int k = 0; k < flowers; k++)
            {
                float f = 0.7f + 0.3f * k / flowers, a = az + k * 2.4f, len = 0.045f * (1.5f - f) * 2f;
                TvColor c = cf.Shade(r.Range(0.8f, 1.15f));
                p.Leaf(x + ca * f * tall, f * tall, z + sa * f * tall, Cos(a), 0.3f, Sin(a), len, len * (full ? 0.7f : 1.1f * big), 0.2f, c.Shade(0.75f), c);
            }
        }
        return p.b.Done();
    }
}

public partial class TvShapeBuilder
{
    // A leaf of two triangles: its foot, its two sides and its tip, on the left half of the leaf picture
    public void Leaf4(float ax, float ay, float az, float lx, float ly, float lz, float rx, float ry, float rz, float tx, float ty, float tz,
                      float nx, float ny, float nz, float sx, float sz, TvColor low, TvColor high)
    {
        TvColor mid = low.Lerp(high, 0.6f);
        int a = VT(ax, ay, az, nx, ny, nz, low, 0.25f, 0.04f, TvAtlas.LeafSheet);
        int l = VT(lx, ly, lz, nx + sx, ny, nz + sz, mid, 0.04f, 0.5f, TvAtlas.LeafSheet);
        int r = VT(rx, ry, rz, nx - sx, ny, nz - sz, mid, 0.46f, 0.5f, TvAtlas.LeafSheet);
        int e = VT(tx, ty, tz, nx, ny, nz, high, 0.25f, 0.96f, TvAtlas.LeafSheet);
        t.Add(a); t.Add(l); t.Add(e);
        t.Add(a); t.Add(e); t.Add(r);
    }

    // A flat picture: its corners from the lower left round, its light below and above, the part of the tile it shows
    public void Quad(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, float dx, float dy, float dz,
                     float nx, float ny, float nz, float mx, float my, float mz, float u0, float u1, float v0, float v1, float tile, TvColor low, TvColor high)
    {
        int a = VT(ax, ay, az, nx, ny, nz, low, u0, v0, tile), e = VT(bx, by, bz, nx, ny, nz, low, u1, v0, tile);
        int f = VT(cx, cy, cz, mx, my, mz, high, u1, v1, tile), g = VT(dx, dy, dz, mx, my, mz, high, u0, v1, tile);
        t.Add(a); t.Add(e); t.Add(f);
        t.Add(a); t.Add(f); t.Add(g);
    }

    // One step of a blade: its two sides here, joined to the two before (l, r; -1 at the foot)
    public void Ring(float x, float y, float z, float hx, float hz, float nx, float ny, float nz, TvColor c, float v, ref int l, ref int r)
    {
        int a = VT(x - hx, y, z - hz, nx, ny, nz, c, 0.6f, 0.04f + v * 0.92f, TvAtlas.LeafSheet), b = VT(x + hx, y, z + hz, nx, ny, nz, c, 0.9f, 0.04f + v * 0.92f, TvAtlas.LeafSheet);
        if (l >= 0)
        {
            t.Add(l); t.Add(r); t.Add(b);
            t.Add(l); t.Add(b); t.Add(a);
        }
        l = a;
        r = b;
    }

    // ... and its tip
    public void Tip(int l, int r, float x, float y, float z, float nx, float ny, float nz, TvColor c)
    {
        int e = VT(x, y, z, nx, ny, nz, c, 0.75f, 0.96f, TvAtlas.LeafSheet);
        t.Add(l); t.Add(r); t.Add(e);
    }

    // One triangle: a needle, a moss shoot's ray, a petal
    public void Needle(float x, float y, float z, float dx, float dy, float dz, float len, float wide, TvColor low, TvColor high)
    {
        float l = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz), sl = (float)Math.Sqrt(dx * dx + dz * dz);
        dx /= l; dy /= l; dz /= l;
        float hx = sl > 0.01f ? -dz / sl * l * wide * 0.5f : wide * 0.5f, hz = sl > 0.01f ? dx / sl * l * wide * 0.5f : 0f;
        float nx = dx * 0.5f, ny = 0.85f, nz = dz * 0.5f;
        int a = VT(x - hx, y, z - hz, nx, ny, nz, low, 0.6f, 0.04f, TvAtlas.LeafSheet), b = VT(x + hx, y, z + hz, nx, ny, nz, low, 0.9f, 0.04f, TvAtlas.LeafSheet);
        int e = VT(x + dx * len, y + dy * len, z + dz * len, nx, ny, nz, high, 0.75f, 0.96f, TvAtlas.LeafSheet);
        t.Add(a); t.Add(b); t.Add(e);
    }

    // A petal: narrow at the flower's middle, broad and round further out
    public void Petal(float x, float y, float z, float dx, float dy, float dz, float len, float wide, TvColor low, TvColor high)
    {
        float l = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz), sl = Math.Max(0.01f, (float)Math.Sqrt(dx * dx + dz * dz));
        float hx = -dz / sl * wide * 0.5f, hz = dx / sl * wide * 0.5f;
        dx *= len / l; dy *= len / l; dz *= len / l;
        float nx = dx / len * 0.4f, ny = 0.9f, nz = dz / len * 0.4f;
        int a = VT(x, y, z, nx, ny, nz, low, 0.75f, 0.04f, TvAtlas.LeafSheet);
        int b = VT(x + dx * 0.68f - hx, y + dy * 0.68f, z + dz * 0.68f - hz, nx, ny, nz, high, 0.6f, 0.6f, TvAtlas.LeafSheet), c = VT(x + dx * 0.68f + hx, y + dy * 0.68f, z + dz * 0.68f + hz, nx, ny, nz, high, 0.9f, 0.6f, TvAtlas.LeafSheet);
        int e = VT(x + dx, y + dy * 0.9f, z + dz, nx, ny, nz, high, 0.75f, 0.96f, TvAtlas.LeafSheet);
        t.Add(a); t.Add(b); t.Add(c);
        t.Add(b); t.Add(e); t.Add(c);
    }

    // A berry: eight small sides
    public void Bead(float x, float y, float z, float s, TvColor c)
    {
        TvColor d = c.Shade(0.6f), h = c.Lerp(new TvColor(255, 255, 255), 0.15f);
        int top = VT(x, y + s, z, 0f, 1f, 0f, h, 0.75f, 0.5f, TvAtlas.LeafSheet), low = VT(x, y - s, z, 0f, -1f, 0f, d, 0.75f, 0.5f, TvAtlas.LeafSheet), first = -1;
        for (int k = 0; k < 4; k++)
        {
            float ca = k == 0 ? 1f : k == 2 ? -1f : 0f, sa = k == 1 ? 1f : k == 3 ? -1f : 0f;
            int i = VT(x + ca * s, y, z + sa * s, ca, 0.2f, sa, c, 0.75f, 0.5f, TvAtlas.LeafSheet);
            if (k == 0) first = i;
        }
        for (int k = 0; k < 4; k++)
        {
            int a = first + k, b = first + (k + 1) % 4;
            t.Add(a); t.Add(top); t.Add(b);
            t.Add(a); t.Add(b); t.Add(low);
        }
    }
}
