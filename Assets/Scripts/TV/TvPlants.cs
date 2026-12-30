using System;
using System.Collections.Generic;

// The shapes of the forest's trees, bushes and undergrowth (2026-12-23, Anders: the forest more real, more kinds of
// trees and plants, and lighter to draw than before).
//
//  - The pictures on the cards (Docs/plant_tiles.py) are whole branches and bushes rendered from models with every
//    needle and leaf, so a few flat cards hold what took many small ones before.
//  - A tree is made from its own number (seed): where its branches sit, how long they are, how it bends. The detail
//    level only says how many cards each branch gets. So the full tree, the plainer one and the far one are the SAME
//    tree, and one turns into the next without the crown changing shape (before, every level was a new random tree).
//  - detail: 3 Ultra, 2 High, 1 Medium (also what High and Ultra show further out), 0 far away.
// Plain C#, no Unity, made once per quality on whatever thread asks first.
public class TvPlants
{
    readonly int seed, d;
    readonly TvRandom random;
    readonly TvShapeBuilder b;
    float height;
    float bendX, bendZ, swayX, swayZ, bend;     // how the trunk bends
    float r0, r1, flare;

    TvPlants(int seed, int detail)
    {
        this.seed = seed;
        d = Math.Max(0, Math.Min(3, detail));
        random = new TvRandom(seed * 101 + 7);
        b = new TvShapeBuilder(new TvRandom(seed * 13 + 1));
    }

    static float Cos(float a) => (float)Math.Cos(a);
    static float Sin(float a) => (float)Math.Sin(a);
    static float Pow(float a, float e) => (float)Math.Pow(Math.Max(0f, a), e);
    static float Sat(float a) => a < 0f ? 0f : a > 1f ? 1f : a;
    static float Mix(float a, float c, float t) => a + (c - a) * t;
    float Rr(float a, float c) => random.Range(a, c);
    // The numbers of one branch: the same whatever the detail level draws of the others
    TvRandom Own(int i) => new TvRandom(seed * 7919 + i * 131 + 17);
    static byte B(float v) => (byte)(v <= 0f ? 0 : v >= 1f ? 255 : (int)(v * 255f + 0.5f));
    static TvColor Grey(float v) => new TvColor(B(v), B(v), B(v));
    static TvColor Tint(float r, float g, float bl) => new TvColor(B(r), B(g), B(bl));

    // ---- Trunk ----

    void SetTrunk(float h, float foot, float top, float bendBy, float flareBy)
    {
        height = h; r0 = foot; r1 = top; bend = bendBy; flare = flareBy;
        float a = Rr(0f, 6.283f);
        bendX = Cos(a); bendZ = Sin(a);
        a = Rr(0f, 6.283f);
        swayX = Cos(a); swayZ = Sin(a);
    }

    void TrunkAt(float y, out float x, out float z)
    {
        float t = Math.Max(0f, y / height);
        float s = bend * (0.35f * (Sin(t * 5.3f + seed) - Sin(seed)) * Sat(t * 3f));
        x = bendX * bend * t * t + swayX * s;
        z = bendZ * bend * t * t + swayZ * s;
    }

    float TrunkR(float y)
    {
        float t = Sat(y / height);
        return (r0 + (r1 - r0) * Pow(t, 0.8f)) * (1f + flare * (float)Math.Exp(-Math.Max(0f, y) / 0.4f));
    }

    // The trunk from y0 to y1 with one bark picture: `size` metres of it round the trunk, `along` up it
    void Trunk(float y0, float y1, int segments, int sides, int tile, float size, float along, TvColor low, TvColor high, float rough = 0f, float grow = 1f)
    {
        var pts = new float[(segments + 1) * 3];
        var rad = new float[segments + 1];
        var shade = new TvColor[segments + 1];
        for (int k = 0; k <= segments; k++)
        {
            float f = k / (float)segments;
            float y = y0 + (y1 - y0) * (y0 <= 0f ? Pow(f, 1.35f) : f);      // closer together at the foot, where it widens
            TrunkAt(y, out float x, out float z);
            pts[k * 3] = x; pts[k * 3 + 1] = y; pts[k * 3 + 2] = z;
            rad[k] = TrunkR(y) * grow;
            shade[k] = low.Lerp(high, Sat((y - y0) / Math.Max(0.5f, (y1 - y0) * 0.35f)));
        }
        b.LimbRough = rough;
        b.Limb(pts, rad, sides, tile, Math.Max(1f, (float)Math.Round(6.2832f * TrunkR(Math.Max(1f, y0)) / size)), along, shade);
        b.LimbRough = 0f;
    }

    // The roots at the foot of a full tree (2026-12-23): they leave the trunk a hand above the ground and dive into it, so the
    // tree has grown out of the forest floor and does not stand on it like a post
    void Roots(int tile, float along, TvColor c)
    {
        if (d < 2 || r0 < 0.08f) return;
        TvRandom q = Own(900);
        int n = 4 + (int)(q.Value() * 2.99f);
        float a = q.Range(0f, 6.283f), foot = TrunkR(0f);
        for (int i = 0; i < n; i++)
        {
            float ca = Cos(a), sa = Sin(a), turn = q.Range(-0.5f, 0.5f), cb = Cos(a + turn), sb = Sin(a + turn), big = q.Range(0.7f, 1.2f), far = foot * q.Range(1.6f, 3f);
            float x1 = ca * foot * 0.88f, z1 = sa * foot * 0.88f, x2 = x1 + cb * far * 0.45f, z2 = z1 + sb * far * 0.45f;
            b.LimbShift = q.Range(0f, 1f);
            b.Limb(new[] { ca * foot * 0.55f, foot * q.Range(1.5f, 2.6f), sa * foot * 0.55f, x1, foot * 0.35f, z1, x2, -foot * 0.02f, z2, x1 + cb * far, -foot * 0.7f, z1 + sb * far },
                   new[] { foot * 0.2f * big, foot * 0.34f * big, foot * 0.2f * big, foot * 0.07f * big }, d >= 3 ? 7 : 5, tile, 1f, along, new[] { c, c.Shade(0.86f), c.Shade(0.7f), c.Shade(0.5f) });
            a += 6.283f / n * q.Range(0.7f, 1.3f);
        }
        b.LimbShift = 0f;
    }

    // A branch as a line of points: out along (dx, dz), `rise` up (radians), its end lifted by curve * length
    struct Branch
    {
        public float x, y, z, dx, dz, rise, l, curve;
        public void At(float t, out float px, out float py, out float pz)
        {
            float s = l * t * Cos(rise);
            px = x + dx * s; pz = z + dz * s;
            py = y + l * t * Sin(rise) + curve * l * t * t;
        }
    }

    void Limb(Branch a, float from, float to, int segments, int sides, float ra, float rb, int tile, TvColor shade)
    {
        var pts = new float[(segments + 1) * 3];
        var rad = new float[segments + 1];
        for (int k = 0; k <= segments; k++)
        {
            float t = from + (to - from) * k / segments;
            a.At(t, out pts[k * 3], out pts[k * 3 + 1], out pts[k * 3 + 2]);
            rad[k] = ra + (rb - ra) * k / segments;
        }
        b.Limb(pts, rad, sides, tile, 1f, 0.5f, new[] { shade });
    }

    // A card with its picture's foot at (x, y, z), growing along the unit direction (ux, uy, uz), rolled round it
    // (roll 0: its flat side up), size metres long and wide (w: width share); the light's normal n
    void Spray(float x, float y, float z, float ux, float uy, float uz, float roll, float length, float width, float nx, float ny, float nz,
               int tile, TvColor c0, TvColor c1, float bendBy = 0f)
    {
        float hx = -uz, hz = ux, hl = (float)Math.Sqrt(hx * hx + hz * hz);
        if (hl < 1e-4f) { hx = 1f; hz = 0f; hl = 1f; }
        hx /= hl; hz /= hl;
        // v: at right angles to both
        float vx = uy * hz, vy = uz * hx - ux * hz, vz = -uy * hx;
        float ca = Cos(roll) * width * 0.5f, sa = Sin(roll) * width * 0.5f;
        b.Card(x, y, z, hx * ca + vx * sa, vy * sa, hz * ca + vz * sa, ux * length, uy * length, uz * length, nx, ny, nz, tile, c0, c1, bendBy);
    }

    // A picture that hangs down from a line (v = 1 is the line): its middle top at (x, y, z), along (ax, ay, az) half
    void Hang(float x, float y, float z, float ax, float ay, float az, float drop, float outX, float outZ, float nx, float ny, float nz, int tile,
              TvColor low, TvColor high, int repeat = 1, bool flip = false)
    {
        b.Card(x + outX, y - drop, z + outZ, ax, ay, az, -outX, drop, -outZ, nx, ny, nz, tile, low, high, 0f, 0f, 1f,
               flip ? repeat : 0f, flip ? 0f : repeat);
    }

    // A round picture (a leafy branch end seen from outside) with its middle at (x, y, z), facing (fx, fy, fz)
    void Facing(float x, float y, float z, float fx, float fy, float fz, float turn, float size, float nx, float ny, float nz, int tile, TvColor c0, TvColor c1)
    {
        float hx = -fz, hz = fx, hl = (float)Math.Sqrt(hx * hx + hz * hz);
        if (hl < 0.05f) { hx = 1f; hz = 0f; hl = 1f; }
        hx /= hl; hz /= hl;
        float vx = fy * hz, vy = fz * hx - fx * hz, vz = -fy * hx;
        float ca = Cos(turn), sa = Sin(turn), h = size * 0.5f;
        float sx = (hx * ca + vx * sa) * h, sy = vy * sa * h, sz = (hz * ca + vz * sa) * h;
        float ux = (-hx * sa + vx * ca) * size, uy = vy * ca * size, uz = (-hz * sa + vz * ca) * size;
        b.Card(x - ux * 0.5f, y - uy * 0.5f, z - uz * 0.5f, sx, sy, sz, ux, uy, uz, nx, ny, nz, tile, c0, c1);
    }

    // A standing tree's dead twigs: a fraction on their tile tells the shader that they do not lie on the ground, where the
    // moss would creep over them (2026-12-30: they were bright green on top)
    static TvShape Dry(TvShape s)
    {
        if (s.uvs != null)
            for (int i = 2; i < s.uvs.Length; i += 3) if (s.uvs[i] == TvAtlas.DeadWood) s.uvs[i] += 0.03f;
        return s;
    }

    int By(int far, int medium, int high, int ultra) => d == 0 ? far : d == 1 ? medium : d == 2 ? high : ultra;
    float By(float far, float medium, float high, float ultra) => d == 0 ? far : d == 1 ? medium : d == 2 ? high : ultra;

    // ---------------------------------------------------------------- Scots pine

    // crown: where the crown starts (share of the height); spread: how far the longest branches reach (m);
    // pads: how many branches carry needles; pad: how big each one's cloud of needles is (m)
    public static TvShape Pine(int seed, int detail, float h, float crown, float spread, int pads, float pad, float bendBy, float thick = 1f)
    {
        var p = new TvPlants(seed, detail);
        p.MakePine(h, crown, spread, pads, pad, bendBy, thick);
        return Dry(p.b.Done());
    }

    void MakePine(float h, float crown, float spread, int pads, float pad, float bendBy, float thick)
    {
        SetTrunk(h, 0.2f * thick * Rr(0.85f, 1.1f), 0.04f * thick, bendBy, 0.35f);
        b.LimbShift = Rr(0f, 0.8f);
        // Thick grey-brown plates low down, thin orange bark higher up (the orange starts 4-9 m up)
        float split = h * Rr(0.3f, 0.55f), top = h * 0.97f;
        int bark = random.Value() < 0.5f ? TvAtlas.PineBarkLow : TvAtlas.PineBarkLow2;
        // (redder upwards, so that the plates run over into the orange without a line round the trunk)
        float lum = Rr(0.78f, 0.95f), warm = Rr(-0.04f, 0.05f);
        TvColor tint = Tint(lum * (1f + warm), lum, lum * (1f - warm));
        int sides = By(3, 6, 8, 10);
        Trunk(-0.35f, split + 0.4f, By(2, 3, 5, 6), sides, bark, 0.4f, 0.8f, tint.Shade(0.86f), Tint(lum * 1.02f, lum * 0.94f, lum * 0.87f), d >= 2 ? 0.05f : 0f);
        b.LimbShift = 0f;
        Roots(bark, 0.8f, tint.Shade(0.86f));
        Trunk(split, top, By(2, 3, 5, 6), Math.Max(3, sides - 2), TvAtlas.PineBarkHigh, 0.45f, 0.45f, Tint(0.8f, 0.78f, 0.79f), Grey(1f), 0f, 0.985f);

        float y0 = h * crown, ch = top - y0, az0 = Rr(0f, 6.283f), side = Rr(0f, 6.283f);
        for (int i = 0; i < pads; i++)
        {
            TvRandom r = Own(i);
            float rel = (i + r.Range(0.1f, 0.9f)) / pads;
            float az = az0 + i * 2.39996f + r.Range(-0.45f, 0.45f);
            var a = new Branch { dx = Cos(az), dz = Sin(az) };
            a.y = y0 + ch * Pow(rel, 0.9f) * 0.97f;
            // Long and level low in the crown, short and steep at the top; longer on the tree's sunny side
            a.l = spread * (0.28f + 0.72f * Pow(1f - rel, 0.6f)) * r.Range(0.65f, 1.12f) * (1f + 0.2f * Cos(az - side));
            a.rise = 0.1f + 0.75f * rel * rel + r.Range(-0.12f, 0.16f);
            a.curve = r.Range(-0.02f, 0.16f);
            TrunkAt(a.y, out a.x, out a.z);
            if (d >= 1) Limb(a, 0f, 0.92f, By(1, 1, 2, 3), By(3, 3, 3, 4), 0.02f * thick + 0.012f * a.l, 0.012f, TvAtlas.PineBarkHigh, Tint(0.8f, 0.72f, 0.66f));
            Pad(r, a, 0.98f, az, pad * r.Range(0.82f, 1.18f) * (0.8f + 0.35f * (1f - rel)), rel, By(2, 3, 5, 7));
            // A long branch carries a second, smaller cloud half way out
            if (a.l > spread * 0.62f)
                Pad(r, a, r.Range(0.5f, 0.66f), az + r.Range(-0.9f, 0.9f), pad * r.Range(0.6f, 0.8f), rel, By(1, 2, 3, 4));
        }
        // The top
        var t = new Branch { y = top - pad * 0.35f, dx = Cos(az0), dz = Sin(az0), l = 0.1f, rise = 1.2f };
        TrunkAt(t.y, out t.x, out t.z);
        Pad(Own(900), t, 1f, az0, pad * 0.95f, 1f, By(2, 3, 5, 6), 0.5f);

        // Old dead branch stubs low on the trunk: grey and weathered, starting just inside the bark
        if (d >= 2)
            for (int k = 0; k < 4; k++)
            {
                TvRandom r = Own(700 + k);
                float az = r.Range(0f, 6.283f), y = r.Range(2.5f, Math.Max(3f, y0 - 0.5f));
                TrunkAt(y, out float x, out float z);
                float rr = TrunkR(y) * 0.8f;
                var s = new Branch { x = x + Cos(az) * rr, y = y, z = z + Sin(az) * rr, dx = Cos(az), dz = Sin(az), rise = r.Range(-0.3f, 0.2f), l = r.Range(0.25f, 0.9f) };
                Limb(s, 0f, 1f, 1, 3, 0.026f, 0.008f, TvAtlas.DeadWood, Tint(0.78f, 0.76f, 0.74f));
            }
    }

    // A cloud of pine needles at a branch's end: branch pictures fanning out and up from it
    void Pad(TvRandom r, Branch a, float at, float az, float size, float rel, int cards, float steep = 0f)
    {
        a.At(at, out float x, out float y, out float z);
        float big = By(1.5f, 1.22f, 1.05f, 0.98f) * size;
        float turn = r.Range(-0.4f, 0.4f);
        for (int k = 0; k < cards; k++)
        {
            float f = cards == 1 ? 0f : k / (float)cards;
            float a1 = az + turn + k * 2.39996f + r.Range(-0.3f, 0.3f);
            float outw = 0.5f + 0.5f * Cos(a1 - az);                          // the ones pointing back are shorter
            float up = r.Range(0.05f, 0.45f) + 0.55f * f + steep;
            float ux = Cos(a1) * Cos(up), uy = Sin(up), uz = Sin(a1) * Cos(up);
            float l = big * (0.72f + 0.28f * outw) * r.Range(0.9f, 1.1f);
            float shade = (0.7f + 0.3f * rel) * (0.8f + 0.2f * outw) * r.Range(0.92f, 1.06f);
            // (not all from one point: from below that was a star of branches, 2026-12-30, Anders' photo up into the pines)
            float back = r.Range(0.1f, 0.42f) * l, ox = r.Range(-0.16f, 0.16f) * size, oy = r.Range(-0.12f, 0.12f) * size, oz = r.Range(-0.16f, 0.16f) * size;
            Spray(x - ux * back + ox, y - uy * back + oy, z - uz * back + oz, ux, uy, uz, (k % 2 == 0 ? 1f : -1f) * r.Range(0.05f, 0.75f), l, l,
                  ux * 0.8f, uy * 0.6f + 0.8f, uz * 0.8f, TvAtlas.PineNeedles, Grey(shade * 0.72f), Grey(Math.Min(1f, shade)));
        }
    }

    // ---------------------------------------------------------------- Norway spruce

    // live: where the green branches start (share of the height); reach: the longest branches (m); whorls: how many
    // rings of branches on High (fewer and wider cards further away); hang: how long the curtains are (share of a branch)
    public static TvShape Spruce(int seed, int detail, float h, float live, float reach, int whorls, float hang, bool young = false)
    {
        var p = new TvPlants(seed, detail);
        p.MakeSpruce(h, live, reach, whorls, hang, young);
        return Dry(p.b.Done());
    }

    void MakeSpruce(float h, float live, float reach, int whorls, float hang, bool young)
    {
        SetTrunk(h, (young ? 0.011f : 0.0112f) * h * Rr(0.85f, 1.12f), young ? 0.004f * h : 0.02f, young ? 0.01f * h : Rr(0.05f, 0.25f), young ? 0.1f : 0.5f);
        b.LimbShift = Rr(0f, 0.8f);
        Trunk(young ? -0.02f * h : -0.35f, h * 0.985f, young ? By(1, 1, 2, 3) : By(2, 4, 7, 8), young ? 3 : By(3, 5, 7, 9), TvAtlas.SpruceBark, 0.4f, 0.4f, Tint(0.86f, 0.85f, 0.83f), Grey(1f));
        b.LimbShift = 0f;
        if (!young) Roots(TvAtlas.SpruceBark, 0.4f, Tint(0.86f, 0.85f, 0.83f));
        float y0 = Math.Max(0.02f * h, h * live), ch = h * 0.955f - y0, az0 = Rr(0f, 6.283f), lean = Rr(0f, 6.283f), ragged = young ? 0.1f : 0.2f;
        int per = young ? 5 : 5;
        int skip = By(3, 2, 1, 1);
        float wide = By(1.5f, 1.22f, 1f, 1f);
        int ring = 0;
        for (int w = 0; w < whorls; w += skip, ring++)
        {
            // Rings closer together towards the top, as on a real spruce
            float rel = Pow((w + 0.35f) / whorls, 0.92f);
            for (int i = 0; i < per; i++)
            {
                TvRandom r = Own(w * 8 + i);
                float az = az0 + w * 0.83f + i * 6.283f / per + r.Range(-0.32f, 0.32f);
                var a = new Branch { dx = Cos(az), dz = Sin(az) };
                a.y = y0 + ch * Sat(rel + r.Range(-0.95f, 0.95f) / whorls);
                float cone = Pow(1f - rel, young ? 0.95f : 0.72f);
                a.l = (reach * cone * (1f + 0.12f * Cos(az - lean)) + 0.016f * h) * r.Range(1f - ragged, 1f + ragged * 0.7f);
                // Low branches droop and lift their tips again, high ones point up
                a.rise = Mix(young ? -0.08f : -0.38f, 0.62f, Pow(rel, 0.8f)) + r.Range(-0.08f, 0.08f);
                a.curve = Mix(0.12f, 0f, rel);
                TrunkAt(a.y, out a.x, out a.z);
                float light = Mix(0.74f, 1f, Pow(rel, 0.7f)) * r.Range(0.9f, 1.05f);
                float ux = a.dx * Cos(a.rise), uy = Sin(a.rise), uz = a.dz * Cos(a.rise);
                // The branch's flat spray from above
                // (far away the trees are seen from the side: every other one is enough)
                float turn = r.Range(-0.3f, 0.3f);
                if (d > 0 || young || i % 2 == 0) Spray(a.x, a.y, a.z, ux, uy, uz, turn, a.l, a.l * 0.62f * wide, a.dx * 0.65f, 1f, a.dz * 0.65f, TvAtlas.SpruceSpray,
                      Grey(light * 0.55f), Grey(light), d >= 2 && !young ? -a.curve : 0f);
                // The curtain of twigs hanging under it, seen from the side; turned a little off the branch, every
                // other to each side, so the tree is closed from every direction
                if (hang > 0f && rel < 0.93f)
                {
                    float off = (i % 2 == 0 ? 1f : -1f) * r.Range(0.35f, 0.75f) + (d == 0 ? 0.5f : 0f);
                    float cx = Cos(az + off), cz = Sin(az + off), half = a.l * (d == 0 ? 0.62f : 0.46f);
                    a.At(0.56f, out float x, out float y, out float z);
                    float drop = Math.Min(young ? 0.085f * h : 1.5f, hang * 1.35f * a.l + 0.018f * h) * r.Range(0.75f, 1.15f);
                    float slope = Sin(a.rise) + a.curve * 1.1f;
                    int rep = a.l > 1.9f && !young ? 2 : 1;
                    Hang(x, y + drop * 0.06f, z, cx * half, slope * half, cz * half, drop, a.dx * drop * 0.05f, a.dz * drop * 0.05f,
                         a.dx, 0.55f, a.dz, TvAtlas.SpruceHang, Grey(light * 0.8f), Grey(light * 0.95f), rep, r.Value() < 0.5f);
                }
            }
        }
        // The leader: two upright sprays
        TrunkAt(h, out float lx, out float lz);
        for (int k = 0; k < 2; k++)
        {
            float a = az0 + k * 1.57f, s = young ? 0.13f * h : 1.6f;
            Spray(lx, h * 1.01f - s, lz, 0f, 1f, 0f, a, s, s * 0.3f, Sin(a) * 0.4f, 1f, Cos(a) * 0.4f, TvAtlas.SpruceSpray, Grey(0.85f), Grey(1f));
        }
        if (young || d == 0 || y0 < 1.6f) return;
        // Dead grey twigs under the live branches: longer just under the crown, short broken stubs low down
        int twigs = (int)((y0 - 0.9f) / 0.24f);
        for (int k = 0; k < twigs; k += d == 1 ? 3 : 2)     // (close by the rest sit on the bare branches below)
        {
            TvRandom r = Own(3000 + k);
            float y = 0.9f + (y0 - 0.9f) * (k + r.Value()) / twigs, up = (y - 0.9f) / Math.Max(0.5f, y0 - 0.9f), az = r.Range(0f, 6.283f);
            float len = (0.45f + 1.0f * up) * r.Range(0.6f, 1.25f), rr = TrunkR(y) * 0.85f;
            TrunkAt(y, out float x, out float z);
            float ca = Cos(az), sa = Sin(az), tip = r.Range(-0.3f, 0.05f);
            b.Card(x + ca * rr, y - len * 0.3f, z + sa * rr, -sa * 0.06f, len * 0.4f, ca * 0.06f, ca * len, tip * len, sa * len, ca, 0.6f, sa,
                   TvAtlas.DeadTwigs, Grey(0.7f), Grey(0.85f));
        }
        // ... and the bare branches themselves, in rings a year's growth apart as they once grew, thin and grey, most of them
        // broken off (2026-12-30, Anders' photos: a spruce forest's trunks bristle with them)
        if (d < 2) return;
        int rings = (int)((y0 - 0.7f) / 0.34f);
        for (int k = 0; k < rings; k++)
        {
            TvRandom r = Own(5000 + k);
            float y = 0.7f + (y0 - 0.7f) * (k + r.Range(0.2f, 0.8f)) / rings, up = (y - 0.7f) / Math.Max(0.5f, y0 - 0.7f), a0 = r.Range(0f, 6.283f);
            int n = 2 + (int)(r.Value() * (d == 3 ? 3.9f : 2.9f));
            for (int i = 0; i < n; i++)
            {
                float az = a0 + i * 6.283f / n + r.Range(-0.4f, 0.4f), rr = TrunkR(y) * 0.8f, yy = y + r.Range(-0.05f, 0.05f);
                TrunkAt(yy, out float x, out float z);
                bool whole = r.Value() < 0.4f + 0.45f * up;
                var s = new Branch { x = x + Cos(az) * rr, y = yy, z = z + Sin(az) * rr, dx = Cos(az), dz = Sin(az), rise = r.Range(-0.35f, 0.15f), curve = r.Range(-0.05f, 0.12f),
                                     l = whole ? (0.7f + 1.1f * up) * r.Range(0.7f, 1.2f) : r.Range(0.1f, 0.4f) };
                float grey = r.Range(0.75f, 1f);
                Limb(s, 0f, 1f, whole && d == 3 ? 2 : 1, 3, whole ? 0.0115f : 0.012f, whole ? 0.003f : 0.008f, TvAtlas.DeadWood, Tint(grey, grey * 0.97f, grey * 0.94f));
                // Its fine twigs, a flat fan along the outer part, so that it is no bare pole
                if (!whole || (d == 2 && r.Value() < 0.3f)) continue;
                s.At(0.22f, out float fx, out float fy, out float fz);
                float fan = s.l * 0.88f, slope = s.rise + s.curve;
                Spray(fx, fy, fz, s.dx * Cos(slope), Sin(slope), s.dz * Cos(slope), r.Range(-0.7f, 0.7f), fan, fan * r.Range(0.6f, 0.85f), s.dx * 0.5f, 1f, s.dz * 0.5f,
                      TvAtlas.DeadTwigs, Grey(0.62f * grey), Grey(0.8f * grey));
            }
        }
    }

    // ---------------------------------------------------------------- Birch, aspen, alder and other light crowns

    // hang: the leaves hang on long twigs (birch); otherwise they sit in rounded bunches (aspen, alder, sallow, rowan)
    public static TvShape Light(int seed, int detail, float h, float crown, float reach, int branches, float card, bool hang, int leaf, int bark,
                                TvColor barkTint, float trunk, float bendBy, TvColor leafTint)
    {
        var p = new TvPlants(seed, detail);
        p.MakeLight(h, crown, reach, branches, card, hang, leaf, bark, barkTint, trunk, bendBy, leafTint);
        return p.b.Done();
    }

    void MakeLight(float h, float crown, float reach, int branches, float card, bool hang, int leaf, int bark, TvColor barkTint, float trunk, float bendBy, TvColor lt)
    {
        SetTrunk(h, trunk, 0.02f, bendBy, trunk < 0.06f ? 0.1f : 0.45f);
        b.LimbShift = Rr(0f, 1f);
        bool thin = trunk < 0.1f;
        Trunk(-0.02f * h, h * 0.95f, thin ? By(1, 2, 3, 4) : By(2, 4, 7, 8), thin ? By(3, 3, 4, 5) : By(3, 5, 7, 9), bark, 0.5f, 1.0f, barkTint.Shade(0.9f), barkTint, d >= 2 && !thin ? 0.03f : 0f);
        b.LimbShift = 0f;
        if (!thin) Roots(bark, 1f, barkTint.Shade(0.9f));
        float y0 = h * crown, ch = h * 0.97f - y0, az0 = Rr(0f, 6.283f), side = Rr(0f, 6.283f);
        TvColor C(float v) => lt.Shade(v);
        int per = By(2, 3, 5, 6);
        float grow = By(1.45f, 1.22f, 1.03f, 0.97f);
        TvColor twig = bark == TvAtlas.BirchBark ? Tint(0.42f, 0.36f, 0.33f) : barkTint.Shade(0.75f);
        for (int i = 0; i < branches; i++)
        {
            TvRandom r = Own(i);
            float rel = (i + r.Range(0.1f, 0.9f)) / branches;
            float az = az0 + i * 2.39996f + r.Range(-0.4f, 0.4f);
            var a = new Branch { dx = Cos(az), dz = Sin(az), y = y0 + ch * rel * 0.93f };
            // Widest a third up the crown, narrow at the top
            float shape = Pow(Sin((float)Math.PI * Math.Min(1f, 0.2f + 0.8f * Pow(rel, 0.8f))), 0.8f);
            a.l = (reach * shape + 0.05f * h) * r.Range(0.72f, 1.15f) * (1f + 0.15f * Cos(az - side));
            a.rise = (hang ? 0.75f : 0.55f) + 0.35f * rel + r.Range(-0.15f, 0.15f);
            a.curve = hang ? -0.42f : -0.12f;
            TrunkAt(a.y, out a.x, out a.z);
            if (d >= 1) Limb(a, 0f, 0.92f, By(1, 1, 2, 3), 3, 0.008f + trunk * 0.14f, 0.006f, bark == TvAtlas.BirchBark ? TvAtlas.SpruceBark : bark, twig);
            for (int k = 0; k < per; k++)
            {
                float t = 0.32f + 0.7f * (k + r.Range(0.15f, 0.85f)) / per;
                a.At(t, out float x, out float y, out float z);
                float s = card * grow * r.Range(0.8f, 1.18f);
                float nx = a.dx * t, nz = a.dz * t, ny = 0.35f + 0.7f * rel;
                float light = (0.74f + 0.28f * Sat(0.55f * t + 0.6f * rel)) * r.Range(0.9f, 1.06f);
                if (hang)
                {
                    float q = az + r.Range(-1.4f, 1.4f), ox = a.dx * s * 0.12f, oz = a.dz * s * 0.12f;
                    Hang(x, y + s * 0.12f, z, -Sin(q) * s * 0.5f, r.Range(-0.12f, 0.12f) * s, Cos(q) * s * 0.5f, s * r.Range(0.95f, 1.25f), ox, oz, nx, ny, nz, leaf,
                         C(light * 0.84f), C(light * 1.04f), 1, r.Value() < 0.5f);
                }
                else
                {
                    float q = r.Range(0f, 6.283f), v = r.Range(-0.1f, 0.65f), fa = az + r.Range(-1.3f, 1.3f), fx = Cos(fa) * Cos(v), fy = Sin(v), fz = Sin(fa) * Cos(v);
                    Facing(x + fx * s * 0.2f, y + fy * s * 0.2f, z + fz * s * 0.2f, fx, fy, fz, q, s, nx + fx * 0.4f, ny + 0.3f, nz + fz * 0.4f, leaf, C(light * 0.85f), C(light));
                }
            }
        }
        // The top, closed
        TrunkAt(h * 0.93f, out float tx, out float tz);
        for (int k = 0; k < 2; k++)
        {
            float q = az0 + k * 1.6f, s = card * grow * 0.9f;
            if (hang) Hang(tx, h * 0.99f, tz, -Sin(q) * s * 0.5f, 0f, Cos(q) * s * 0.5f, s, 0f, 0f, Cos(q) * 0.3f, 1f, Sin(q) * 0.3f, leaf, C(0.85f), C(1f));
            else Facing(tx, h * 0.96f, tz, Cos(q), 0.4f, Sin(q), q, s, Cos(q) * 0.3f, 1f, Sin(q) * 0.3f, leaf, C(0.9f), C(1f));
        }
    }

    // ---------------------------------------------------------------- Beech, oak: a big crown of leafy domes

    public static TvShape Broad(int seed, int detail, float h, float width, float fork, int domes, int bark, TvColor barkTint, float trunk, TvColor leafTint)
    {
        var p = new TvPlants(seed, detail);
        p.MakeBroad(h, width, fork, domes, bark, barkTint, trunk, leafTint);
        return p.b.Done();
    }

    void MakeBroad(float h, float width, float fork, int domes, int bark, TvColor barkTint, float trunk, TvColor lt)
    {
        // (thin where it ends: in winter the crown is bare, and a stump as thick as an arm stood up in the middle of it)
        SetTrunk(h * 0.72f, trunk, trunk * 0.14f, Rr(0.15f, 0.5f), 0.55f);
        bool plates = bark == TvAtlas.PineBarkLow;
        b.LimbShift = Rr(0f, 1f);
        Trunk(-0.35f, h * 0.7f, By(2, 4, 6, 7), By(4, 6, 8, 10), bark, plates ? 0.4f : 0.6f, plates ? 0.8f : 0.6f, barkTint.Shade(0.8f), barkTint, d >= 2 ? 0.04f : 0f);
        b.LimbShift = 0f;
        Roots(bark, plates ? 0.8f : 0.6f, barkTint.Shade(0.8f));
        TvColor C(float v) => lt.Shade(v);
        float cy = h * (fork + 1f) * 0.5f, ry = h * (1f - fork) * 0.5f, az0 = Rr(0f, 6.283f);
        int per = By(3, 6, 10, 13);
        float grow = By(1.55f, 1.18f, 1f, 0.92f);
        for (int i = 0; i < domes; i++)
        {
            TvRandom r = Own(i);
            // Spread evenly over the crown, from its under side to the top
            float oy = Mix(-0.55f, 0.92f, (i + 0.5f) / domes), or = (float)Math.Sqrt(1f - oy * oy), az = az0 + i * 2.39996f + r.Range(-0.25f, 0.25f);
            float ox = Cos(az) * or, oz = Sin(az) * or, m = r.Range(0.58f, 0.78f), dome = width * r.Range(0.4f, 0.55f);
            float x = ox * width * m, y = cy + oy * ry * m, z = oz * width * m;
            if (d >= 1)
            {
                float yb = h * r.Range(fork * 0.85f, Math.Min(0.68f, fork + 0.2f));
                TrunkAt(yb, out float bx, out float bz);
                float dx = x - bx, dy = y - yb, dz = z - bz, flat = (float)Math.Sqrt(dx * dx + dz * dz);
                var a = new Branch { x = bx, y = yb, z = bz, dx = dx / Math.Max(0.01f, flat), dz = dz / Math.Max(0.01f, flat) };
                a.l = (float)Math.Sqrt(flat * flat + dy * dy); a.rise = (float)Math.Atan2(dy, flat);
                // (bent, each its own way)
                a.curve = ((i * 7 + domes) % 5 - 1.5f) * 0.11f;
                Limb(a, 0f, 1f, By(1, 1, 3, 4), By(3, 3, 5, 6), trunk * 0.34f, 0.02f, bark, barkTint.Shade(0.8f));
            }
            for (int k = 0; k < per; k++)
            {
                // Over the outer side of the dome
                float vy = Mix(-0.35f, 0.98f, (k + 0.5f) / per), vr = (float)Math.Sqrt(1f - vy * vy), va = az + (k * 2.39996f % 6.283f - 3.1416f) * 0.75f;
                float fx = Cos(va) * vr, fy = vy, fz = Sin(va) * vr, s = dome * 1.15f * grow * r.Range(0.85f, 1.15f);
                float px = x + fx * dome * 0.75f, py = y + fy * dome * 0.6f, pz = z + fz * dome * 0.75f;
                float light = (0.72f + 0.3f * Sat(0.45f + 0.35f * fy + 0.35f * oy)) * r.Range(0.9f, 1.06f);
                // Tilted off the dome's surface like shingles, so it is no smooth ball
                float tx = fx + r.Range(-0.35f, 0.35f), ty = fy + r.Range(-0.1f, 0.35f), tz = fz + r.Range(-0.35f, 0.35f), tl = (float)Math.Sqrt(tx * tx + ty * ty + tz * tz) + 1e-4f;
                Facing(px, py, pz, tx / tl, ty / tl, tz / tl, r.Range(0f, 6.283f), s, fx * 0.7f + ox * 0.5f, fy * 0.7f + oy * 0.4f + 0.35f, fz * 0.7f + oz * 0.5f,
                       TvAtlas.BroadLeaves, C(light * 0.88f), C(light));
            }
        }
    }

    // ---------------------------------------------------------------- Bushes

    // A many-stemmed bush: hazel, sallow, rowan (leaf: their picture), h high
    public static TvShape Bush(int seed, int detail, float h, float width, int leaf, TvColor leafTint, float card)
    {
        var p = new TvPlants(seed, detail);
        TvColor C(float v) => leafTint.Shade(v);
        int stems = 6, per = p.By(2, 3, 4, 5);
        float grow = p.By(1.45f, 1.2f, 1f, 0.95f), az0 = p.Rr(0f, 6.283f);
        for (int i = 0; i < stems; i++)
        {
            TvRandom r = p.Own(i);
            float az = az0 + i * 6.283f / stems + r.Range(-0.4f, 0.4f), lean = r.Range(0.15f, 0.6f);
            var a = new Branch { x = Cos(az) * 0.06f * h, y = -0.03f, z = Sin(az) * 0.06f * h, dx = Cos(az), dz = Sin(az), rise = 1.5708f - lean, l = h * r.Range(0.75f, 1.02f), curve = -0.1f };
            if (p.d >= 1) p.Limb(a, 0f, 0.95f, p.By(1, 1, 2, 3), 3, 0.011f * h, 0.004f * h, TvAtlas.BeechBark, Tint(0.55f, 0.5f, 0.45f));
            for (int k = 0; k < per; k++)
            {
                float t = 0.3f + 0.7f * (k + r.Range(0.2f, 0.9f)) / per, va = az + r.Range(-1.4f, 1.4f), v = r.Range(-0.1f, 1f);
                a.At(t, out float x, out float y, out float z);
                float s = card * grow * r.Range(0.8f, 1.15f), fx = Cos(va) * Cos(v), fy = Sin(v), fz = Sin(va) * Cos(v);
                float light = (0.7f + 0.32f * t) * r.Range(0.9f, 1.05f);
                p.Facing(x + fx * width * 0.25f, y + fy * 0.1f, z + fz * width * 0.25f, fx, fy, fz, r.Range(0f, 6.283f), s, fx + a.dx * 0.3f, fy + 0.6f, fz + a.dz * 0.3f, leaf, C(light * 0.85f), C(light));
            }
        }
        return p.b.Done();
    }

    // Juniper: a narrow, ragged column of shoots pointing up and out
    public static TvShape Juniper(int seed, int detail, float h, float width)
    {
        var p = new TvPlants(seed, detail);
        // Dense and upright like a flame, twigs from the ground to the top, lighter outside (2026-12-24: a few long sprays
        // from the foot made it look like an agave)
        int n = p.By(9, 14, 24, 34);
        float grow = p.By(1.6f, 1.3f, 1.05f, 0.95f), az0 = p.Rr(0f, 6.283f);
        for (int k = 0; k < n; k++)
        {
            TvRandom r = p.Own(k);
            float t = (k + 0.5f) / n, az = az0 + k * 2.39996f, up = Mix(0.85f, 1.45f, t) + r.Range(-0.15f, 0.15f);
            float l = h * Mix(0.36f, 0.26f, t) * r.Range(0.85f, 1.2f), y = h * 0.78f * t, wide = width * 0.5f * (float)Math.Sin(Math.PI * Math.Min(1f, 0.3f + 0.7f * t)), rr = wide * r.Range(0.35f, 0.8f);
            float ux = Cos(az) * Cos(up), uy = Sin(up), uz = Sin(az) * Cos(up), light = Mix(0.74f, 1f, t) * r.Range(0.92f, 1.06f);
            p.Spray(Cos(az) * rr, y - 0.03f, Sin(az) * rr, ux, uy, uz, r.Range(-0.6f, 0.6f), l, l * 0.8f * grow, Cos(az), 0.7f, Sin(az), TvAtlas.Juniper, Grey(light * 0.6f), Grey(Math.Min(1f, light)));
        }
        return p.b.Done();
    }

    // ---------------------------------------------------------------- Undergrowth

    // A patch of low bushes growing together (bilberry, heather, lingonberry, crowberry ...), radius r, h high: cards
    // standing at every angle through it, each holding a row of whole bushes (the picture is `unit` metres wide), and
    // the leaves seen from above lying on top (topTile, topUnit metres across; -1: none). `dark`: the light at the foot
    public static TvShape Patch(int seed, float r, float h, int sides, int sideTile, float unit, int tops, int topTile, float topUnit, float dark, float topAt = 0.3f)
    {
        var p = new TvPlants(seed, 2);
        float turn = p.Rr(0f, 6.283f);
        for (int i = 0; i < sides; i++)
        {
            TvRandom q = p.Own(i);
            float a = turn + i * 3.14159f / sides + q.Range(-0.25f, 0.25f), off = (sides == 1 ? 0f : (i % 2 == 0 ? 1f : -1f) * q.Range(0.08f, 0.62f)) * r;
            float half = (float)Math.Sqrt(Math.Max(0.1f, r * r - off * off)) * q.Range(0.85f, 1f);
            int rep = Math.Max(1, (int)Math.Round(half * 2f / unit));
            float ca = Cos(a), sa = Sin(a), hh = h * q.Range(0.75f, 1.2f), lean = q.Range(-0.18f, 0.18f) * hh;
            bool flip = q.Value() < 0.5f;
            p.b.Card(-sa * off, -0.02f, ca * off, ca * half, 0f, sa * half, -sa * lean, hh, ca * lean, -sa * lean * 1.5f, 1f, ca * lean * 1.5f, sideTile,
                     Grey(dark * 0.8f), Grey(q.Range(0.92f, 1.08f)), 0f, 0f, 1f, flip ? rep : 0f, flip ? 0f : rep);
        }
        for (int i = 0; i < tops && topTile >= 0; i++)
        {
            TvRandom q = p.Own(50 + i);
            float a = q.Range(0f, 6.283f), half = r * (tops == 1 ? 0.85f : q.Range(0.55f, 0.72f)), ca = Cos(a), sa = Sin(a);
            float o = tops == 1 ? 0f : r * 0.3f, oa = turn + i * 6.283f / Math.Max(1, tops), y = h * (topAt + 0.1f * i);
            float t0 = q.Range(-0.14f, 0.14f), t1 = q.Range(-0.14f, 0.14f);
            int rep = Math.Max(1, (int)Math.Round(half * 2f / topUnit));
            float x = Cos(oa) * o + sa * half, z = Sin(oa) * o - ca * half;
            p.b.Card(x, y - t1 * half, z, ca * half, t0 * half, sa * half, -sa * half * 2f, t1 * half * 2f, ca * half * 2f, 0f, 1f, 0f, topTile,
                     Grey(dark + 0.08f), Grey(dark + 0.18f), 0f, 0f, rep, 0f, rep);
        }
        return p.b.Done();
    }

    // A tussock (grass, sedge, flowers): cards crossing in its middle, leaning out
    public static TvShape Tussock(int seed, float width, float h, int cards, float lean, int tile, TvColor low, TvColor high)
    {
        var p = new TvPlants(seed, 2);
        float turn = p.Rr(0f, 3.14f);
        for (int i = 0; i < cards; i++)
        {
            TvRandom q = p.Own(i);
            float a = turn + i * 3.14159f / cards + q.Range(-0.2f, 0.2f), ca = Cos(a), sa = Sin(a), side = i % 2 == 0 ? 1f : -1f;
            float w = width * q.Range(0.85f, 1.15f) * 0.5f, hh = h * q.Range(0.85f, 1.15f), l = lean * q.Range(0.5f, 1.2f) * side * hh, off = q.Range(-0.1f, 0.1f) * width;
            bool flip = q.Value() < 0.5f;
            p.b.Card(-sa * off, -0.02f, ca * off, ca * w, 0f, sa * w, -sa * l, hh, ca * l, -sa * l * 0.6f, 1f, ca * l * 0.6f, tile, low, high, 0f, 0f, 1f, flip ? 1f : 0f, flip ? 0f : 1f);
        }
        return p.b.Done();
    }

    // A wood fern: a funnel of arching fronds
    public static TvShape Fern(int seed, int fronds, float l, bool bent)
    {
        var p = new TvPlants(seed, 2);
        float az0 = p.Rr(0f, 6.283f);
        for (int i = 0; i < fronds; i++)
        {
            TvRandom q = p.Own(i);
            float az = az0 + i * 6.283f / fronds + q.Range(-0.35f, 0.35f), up = q.Range(0.55f, 0.95f), ll = l * q.Range(0.75f, 1.1f);
            float ux = Cos(az) * Cos(up), uy = Sin(up), uz = Sin(az) * Cos(up);
            p.Spray(Cos(az) * 0.03f, -0.02f, Sin(az) * 0.03f, ux, uy, uz, q.Range(-0.25f, 0.25f), ll, ll * 0.62f, ux * 0.4f, 1f, uz * 0.4f, TvAtlas.Fern, Grey(0.62f), Grey(1f), bent ? q.Range(0.4f, 0.62f) : 0.0001f);
        }
        return p.b.Done();
    }

    // Bracken: a few stalks half a man high, each with one broad frond leaning out nearly level
    public static TvShape Bracken(int seed, int stalks, float h, bool bent)
    {
        var p = new TvPlants(seed, 2);
        float az0 = p.Rr(0f, 6.283f);
        for (int i = 0; i < stalks; i++)
        {
            TvRandom q = p.Own(i);
            float az = az0 + i * 6.283f / stalks + q.Range(-0.5f, 0.5f), up = q.Range(0.45f, 0.75f), l = h * q.Range(1f, 1.3f), o = q.Range(0.05f, 0.3f) * h;
            float ux = Cos(az) * Cos(up), uy = Sin(up), uz = Sin(az) * Cos(up);
            float bx = Cos(az + 1.7f) * o, bz = Sin(az + 1.7f) * o;
            p.Spray(bx, -0.02f, bz, ux, uy, uz, q.Range(-0.2f, 0.2f), l, l * 0.98f, ux * 0.4f, 1f, uz * 0.4f, TvAtlas.Bracken, Grey(0.6f), Grey(1f), bent ? q.Range(0.55f, 0.8f) : 0.0001f);
        }
        return p.b.Done();
    }

    // Small herbs seen from above: a leafy sheet just over the moss (a few cards at a slant, so it is not one flat plate)
    public static TvShape Herbs(int seed, float r, int cards, int tile, float unit, float y)
    {
        var p = new TvPlants(seed, 2);
        for (int i = 0; i < cards; i++)
        {
            TvRandom q = p.Own(i);
            float az = p.seed + i * 6.283f / cards, a = q.Range(0f, 6.283f), half = r * q.Range(0.55f, 0.75f), ca = Cos(a), sa = Sin(a), o = cards == 1 ? 0f : r * 0.42f;
            int rep = Math.Max(1, (int)Math.Round(half * 2f / unit));
            float x = Cos(az) * o + sa * half, z = Sin(az) * o - ca * half, t0 = q.Range(-0.05f, 0.05f), t1 = q.Range(-0.05f, 0.05f);
            p.b.Card(x, y * q.Range(0.7f, 1.3f) - t1 * half, z, ca * half, t0 * half, sa * half, -sa * half * 2f, t1 * half * 2f, ca * half * 2f, 0f, 1f, 0f, tile, Grey(0.85f), Grey(0.95f), 0f, 0f, rep, 0f, rep);
        }
        return p.b.Done();
    }
}
