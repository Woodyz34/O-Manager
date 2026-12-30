using System;
using System.Collections.Generic;

// The parked cars of a town (2026-12-30, Anders: finer cars, benches and other small things). One body drawn over a row
// of cross-sections: round at the ends, with real wheel arches cut into its sides, and a glass house on top with windows
// that mirror the sky (TvShapeBuilder.Finish, TvAtlasLit). Eight kinds, from a small town car to a van and an old
// two-tone one. Far off they are the plain box they always were.
public static partial class TvCityShapes
{
    // What stands in a Swedish street: mostly white, grey, black and dark blue, now and then a red, a green or a yellow one
    static readonly TvColor[] Paints =
    {
        TvColor.Hex("#dcdcd8"), TvColor.Hex("#5a5f64"), TvColor.Hex("#1f2225"), TvColor.Hex("#9a2b26"), TvColor.Hex("#2c4468"), TvColor.Hex("#9a9fa2"),
        TvColor.Hex("#c9cbc9"), TvColor.Hex("#3f6a55"), TvColor.Hex("#3b4046"), TvColor.Hex("#5f8fb0"), TvColor.Hex("#c79a35"), TvColor.Hex("#b7a98c"), TvColor.Hex("#2b2e33")
    };

    enum CarKind { Small, Estate, Saloon, Town, Tall, Van, Coupe, Classic }

    // A kind's own measures (metres): half its length, half its width, the height of roof, shoulder and bonnet's nose, how far
    // from the front end the windscreen's foot and top are, and from the back end the rear window's foot and top
    struct CarForm
    {
        public float l, w, high, belt, nose, tail, screenFoot, screenTop, backFoot, backTop, wheel, front, rear, low;

        public CarForm(float l, float high, float belt, float nose, float tail, float screenFoot, float screenTop, float backFoot, float backTop, float front, float rear, float wheel = 0.32f, float w = 0.88f, float low = 0.21f)
        {
            this.l = l; this.w = w; this.high = high; this.belt = belt; this.nose = nose; this.tail = tail;
            this.screenFoot = screenFoot; this.screenTop = screenTop; this.backFoot = backFoot; this.backTop = backTop;
            this.front = front; this.rear = rear; this.wheel = wheel; this.low = low;
        }
    }

    static CarForm FormOf(CarKind k)
    {
        switch (k)
        {
            case CarKind.Small: return new CarForm(2.0f, 1.47f, 0.93f, 0.81f, 0.90f, 1.15f, 1.85f, 0.10f, 0.52f, 0.78f, 0.62f);
            case CarKind.Estate: return new CarForm(2.3f, 1.47f, 0.92f, 0.79f, 0.90f, 1.35f, 2.08f, 0.10f, 0.52f, 0.86f, 0.86f);
            case CarKind.Saloon: return new CarForm(2.3f, 1.43f, 0.92f, 0.79f, 0.90f, 1.35f, 2.12f, 0.62f, 1.30f, 0.86f, 0.92f);
            case CarKind.Town: return new CarForm(1.78f, 1.52f, 0.94f, 0.83f, 0.92f, 0.86f, 1.42f, 0.06f, 0.34f, 0.62f, 0.52f, 0.30f, 0.82f);
            case CarKind.Tall: return new CarForm(2.2f, 1.68f, 1.05f, 0.95f, 1.02f, 1.25f, 1.88f, 0.12f, 0.50f, 0.82f, 0.82f, 0.36f, 0.91f, 0.27f);
            case CarKind.Van: return new CarForm(2.45f, 2.0f, 1.12f, 0.93f, 1.10f, 0.62f, 1.28f, 0.03f, 0.12f, 0.82f, 0.86f, 0.33f, 0.92f, 0.24f);
            case CarKind.Coupe: return new CarForm(2.15f, 1.30f, 0.86f, 0.73f, 0.88f, 1.40f, 2.16f, 0.32f, 1.35f, 0.84f, 0.80f, 0.33f);
            default: return new CarForm(2.0f, 1.44f, 0.90f, 0.74f, 0.78f, 1.35f, 1.78f, 0.75f, 1.35f, 0.74f, 0.80f, 0.31f, 0.80f, 0.24f);
        }
    }

    // Along x, its front at +x, 3.6 to 4.9 m long
    public static TvShape Car(TvRandom random, int look)
    {
        CarKind kind = new[] { CarKind.Small, CarKind.Estate, CarKind.Saloon, CarKind.Town, CarKind.Tall, CarKind.Van, CarKind.Estate, CarKind.Coupe, CarKind.Small, CarKind.Classic, CarKind.Saloon }[look % 11];
        TvShape shape = CarShape(random, look, kind, false);
        shape.far = CarShape(random, look, kind, true);
        return shape;
    }

    static float Ease(float t) { t = Math.Max(0f, Math.Min(1f, t)); return t * t * (3f - 2f * t); }

    static TvShape CarShape(TvRandom random, int look, CarKind kind, bool far)
    {
        var b = new TvShapeBuilder(random);
        CarForm f = FormOf(kind);
        bool van = kind == CarKind.Van, classic = kind == CarKind.Classic, taxi = kind == CarKind.Estate && look % 3 == 0;
        TvColor paint = taxi ? TvColor.Hex("#d9a81f") : classic ? new[] { TvColor.Hex("#8fb6b0"), TvColor.Hex("#b04a3c"), TvColor.Hex("#d8cba6") }[look % 3] : van && look % 2 == 1 ? TvColor.Hex("#dcdcd8") : Paints[(look * 5 + look / 11) % Paints.Length];
        TvColor plastic = TvColor.Hex("#26282a"), dark = TvColor.Hex("#0c0d0e"), chrome = TvColor.Hex("#c3c8ca"), lamp = TvColor.Hex("#dfe6ea"), rearLamp = TvColor.Hex("#a01c18"),
                roofPaint = classic ? TvColor.Hex("#e9e4d6") : kind == CarKind.Town && look % 2 == 1 ? TvColor.Hex("#1f2225") : paint;
        float l = f.l, xf = l - f.front, xr = -l + f.rear, arch = f.wheel + 0.065f;
        const float WheelWide = 0.2f;

        // How wide it is, and how high its upper side lies, at x
        float Half(float x)
        {
            float t = Math.Abs(x) / l, e = t * t * t;
            return f.w * (1f - (classic ? 0.30f : 0.20f) * e * e * t);
        }
        float Top(float x)
        {
            float foot = l - f.screenFoot, end = -l + f.backFoot + 0.15f;
            if (x > foot) { float t = (x - foot) / (l - foot); return f.belt + (f.nose - f.belt) * (0.55f * t * t + 0.45f * t * t * t * t * t); }
            if (x < end) { float t = (end - x) / (l + end); return f.belt + (f.tail - f.belt) * t * t; }
            return f.belt;
        }
        // The places along it where it is drawn: close together at the ends and round the wheel arches
        var at = new List<float>();
        if (far) at.AddRange(new[] { -l, xr, l - f.screenFoot, l - 0.3f, l });
        else
        {
            foreach (float s in new[] { -1f, 1f }) foreach (float d in new[] { 0f, 0.035f, 0.12f, 0.26f }) at.Add(s * (l - d));
            foreach (float c in new[] { xf, xr }) foreach (float a in new[] { -1.03f, -1f, -0.92f, -0.71f, -0.38f, 0f, 0.38f, 0.71f, 0.92f, 1f, 1.03f }) at.Add(c + a * arch);
            at.Add(0f); at.Add(l - f.screenFoot);
            at.Sort();
            for (int i = at.Count - 1; i > 0; i--) if (at[i] - at[i - 1] < 0.008f) at.RemoveAt(at[i] < l - 0.001f ? i : i - 1);
        }
        const int Side = 6, Ring = Side * 2 + 1;
        var v = new List<float>();
        foreach (float x in at)
        {
            float hw = Half(x), top = Top(x), low = f.low, near = l - Math.Abs(x);
            float round = near < 0.2f ? 1f - near / 0.2f : 0f, bend = 1f - (float)Math.Sqrt(Math.Max(0f, 1f - round * round));   // 0 .. 1 at the very end
            hw *= 1f - 0.08f * bend; top -= 0.12f * bend; low += 0.10f * bend;
            foreach (float c in new[] { xf, xr })
                if (Math.Abs(x - c) < arch + 0.001f) low = Math.Max(low, f.wheel + (float)Math.Sqrt(Math.Max(0f, arch * arch - (x - c) * (x - c))));
            float lip = low > f.low + 0.11f && near > 0.3f ? 0.018f : 0f;
            float line = top - 0.17f, mid = Math.Max(low + 0.035f, 0.5f);
            float[] ys = { low, low + 0.03f, mid, Math.Max(line, mid + 0.01f), top - 0.045f, top }, zs = { 0.965f, 0.99f, 1f, 0.992f, 0.945f, 0.80f };
            for (int i = 0; i < Ring; i++)
            {
                int k = i < Side ? i : i == Side ? -1 : Ring - 1 - i;
                v.Add(x);
                v.Add(k < 0 ? top + 0.02f : ys[k]);
                v.Add(k < 0 ? 0f : (i < Side ? -1f : 1f) * (hw * zs[k] + (k < 2 ? lip : 0f)));
            }
        }
        int n = at.Count;
        TvColor Dust(TvColor c, float y) => c.Lerp(TvColor.Hex("#5d574e"), 0.30f * (1f - Ease((y - 0.2f) / 0.42f)));
        void Loft(Func<int, int, int> which, TvColor c, float finish)      // the faces of one kind
        {
            var fs = new List<int>();
            var cs = new List<TvColor>();
            for (int s = 0; s + 1 < n; s++)
                for (int k = 0; k + 1 < Ring; k++)
                {
                    if (which(s, k) == 0) continue;
                    fs.Add(s * Ring + k); fs.Add(s * Ring + k + 1); fs.Add((s + 1) * Ring + k + 1); fs.Add((s + 1) * Ring + k);
                    cs.Add(c);
                }
            // (its flat ends)
            foreach (int e in new[] { 0, n - 1 })
                for (int k = 0; k < Side; k++)
                {
                    if (which(e == 0 ? -1 : -2, k) == 0) continue;
                    int o = e * Ring;
                    fs.Add(o + k); fs.Add(o + k + 1); fs.Add(o + Ring - 2 - k); fs.Add(o + Ring - 1 - k);
                    if (k == Side - 1) fs[fs.Count - 1] = fs[fs.Count - 2] = o + Ring - 1 - k;
                    cs.Add(c);
                }
            if (fs.Count == 0) return;
            int first = b.Count;
            b.Finish = finish;
            b.Smooth(v, fs, cs, 0f, 0.62f, 0f, null, 0.62f);
            b.Finish = 0f;
            b.Tint(first, Dust);
        }
        // 1 paint, 2 plastic at the foot of the bumpers, 3 headlamps, 4 rear lamps
        int What(int s, int k)
        {
            if (s < 0) return k <= 1 ? 2 : s == -1 && far && k == 3 ? 4 : 1;
            int side = k < Side ? k : Ring - 2 - k;
            bool ends = s < 2 || s > n - 4;
            if (side == 0 && !far) return 2;
            if (!far && side <= 1 && ends) return 2;
            if (!far && !classic && s >= n - 4 && s < n - 1 && side == 3) return 3;
            if (!far && s < (van ? 1 : 2) && (side == 3 || side == 2 && (kind == CarKind.Estate || kind == CarKind.Tall || kind == CarKind.Town || van))) return 4;
            return 1;
        }
        Loft((s, k) => What(s, k) == 1 ? 1 : 0, paint, TvShapeBuilder.Paint);
        Loft((s, k) => What(s, k) == 2 ? 1 : 0, plastic, 0f);
        Loft((s, k) => What(s, k) == 3 ? 1 : 0, lamp, TvShapeBuilder.Pane);
        Loft((s, k) => What(s, k) == 4 ? 1 : 0, rearLamp, TvShapeBuilder.Pane);

        // ---- The glass house: pillars and roof in paint, windows between them ----
        float foot0 = l - f.screenFoot, foot1 = l - f.screenTop, back0 = -l + f.backFoot, back1 = -l + f.backTop, sill = f.belt - 0.015f, eave = f.high - 0.09f;
        float wb = f.w * (van ? 0.93f : 0.87f), wt = f.w * (van ? 0.84f : 0.68f);
        // a place on the side of it: along (0 back, 1 front) and up (0 sill, 1 eaves), bulging a little
        float[] At(float along, float up, float side, float off = 0f)
        {
            float x0 = back0 + (back1 - back0) * up, x1 = foot0 + (foot1 - foot0) * up;
            float bulge = 0.025f * (float)Math.Sin(up * 3.14159f);
            return new[] { x0 + (x1 - x0) * along, sill + (eave - sill) * up, side * (wb + (wt - wb) * up + bulge + off) };
        }
        float[] Pillar(float[] p, float dx) => new[] { p[0] + dx, p[1], p[2] };
        TvColor glass = TvColor.Hex("#1a2023"), glassLow = TvColor.Hex("#0d1011");
        void Pane(float[] a, float[] c, float[] d, float[] e, TvColor lowC, TvColor highC, float finish, float cx, float cy)
        {
            var q = new List<float>(); q.AddRange(a); q.AddRange(c); q.AddRange(d); q.AddRange(e);
            int first = b.Count;
            b.Finish = finish;
            b.Smooth(q, new List<int> { 0, 1, 2, 3 }, new List<TvColor> { highC }, cx, cy, 0f);
            b.Finish = 0f;
            float y0 = Math.Min(a[1], c[1]), y1 = Math.Max(d[1], e[1]);
            b.Tint(first, (col, y) => lowC.Lerp(highC, (y - y0) / Math.Max(0.01f, y1 - y0)));
        }
        float cabX = (foot1 + back1) / 2f;
        foreach (float side in new[] { -1f, 1f })
        {
            if (far)
            {
                Pane(At(0f, 0f, side), At(1f, 0f, side), At(1f, 1f, side), At(0f, 1f, side), van ? paint : glassLow, van ? paint : glass, van ? TvShapeBuilder.Paint : TvShapeBuilder.Pane, cabX, 1f);
                if (van) Pane(At(0.78f, 0.1f, side, 0.01f), At(0.97f, 0.1f, side, 0.01f), At(0.95f, 0.85f, side, 0.01f), At(0.78f, 0.85f, side, 0.01f), glassLow, glass, TvShapeBuilder.Pane, cabX, 1f);
                continue;
            }
            // The whole side in paint (its pillars), then the windows a hair outside it with a black rubber edge
            for (int u = 0; u < 3; u++)
                Pane(At(0f, u / 3f, side), At(1f, u / 3f, side), At(1f, (u + 1) / 3f, side), At(0f, (u + 1) / 3f, side), roofPaint, roofPaint, TvShapeBuilder.Paint, cabX, 1f);
            float[] cuts = van ? new[] { 0.72f, 0.955f } : kind == CarKind.Town || kind == CarKind.Coupe || classic ? new[] { 0.10f, 0.40f, 0.44f, 0.94f }
                         : kind == CarKind.Estate || kind == CarKind.Tall ? new[] { 0.045f, 0.21f, 0.24f, 0.53f, 0.565f, 0.95f } : new[] { 0.08f, 0.47f, 0.51f, 0.95f };
            for (int i = 0; i < cuts.Length; i += 2)
            {
                const float Lo = 0.07f, Hi = 0.90f;
                float g0 = cuts[i], g1 = cuts[i + 1], rim = 0.010f;
                for (int u = 0; u < 2; u++)
                {
                    float a = Lo + (Hi - Lo) * u / 2f, c = Lo + (Hi - Lo) * (u + 1) / 2f;
                    Pane(At(g0 - rim, a - (u == 0 ? 0.035f : 0f), side, 0.006f), At(g1 + rim, a - (u == 0 ? 0.035f : 0f), side, 0.006f), At(g1 + rim, c + (u == 1 ? 0.035f : 0f), side, 0.006f), At(g0 - rim, c + (u == 1 ? 0.035f : 0f), side, 0.006f),
                         classic ? chrome : dark, classic ? chrome : dark, classic ? TvShapeBuilder.Metal : 0f, cabX, 1f);
                    Pane(At(g0, a, side, 0.011f), At(g1, a, side, 0.011f), At(g1, c, side, 0.011f), At(g0, c, side, 0.011f), glassLow, glass, TvShapeBuilder.Pane, cabX, 1f);
                }
            }
        }
        // The windscreen and the rear window, curved: three panes each
        void Screen(float x0, float x1, float sign, bool open)
        {
            int parts = far ? 1 : 4;
            float[] P(float z, float up, float off)
            {
                float zw = (wb * 0.985f) * (1f - up) + (wt * 0.985f) * up, curve = 0.10f * (1f - z * z);
                return new[] { x0 + (x1 - x0) * up + sign * (curve + off), sill + (eave - sill) * up + (far ? 0f : 0.012f * (1f - z * z)), z * zw };
            }
            for (int i = 0; i < parts; i++)
            {
                float z0 = -1f + 2f * i / parts, z1 = -1f + 2f * (i + 1) / parts;
                if (!open || !far) Pane(P(z0, 0f, 0f), P(z1, 0f, 0f), P(z1, 1f, 0f), P(z0, 1f, 0f), open ? roofPaint : paint, open ? roofPaint : paint, TvShapeBuilder.Paint, x1 - sign, 0.9f);
                if (!open) continue;
                float e0 = i == 0 ? -0.93f : z0, e1 = i == parts - 1 ? 0.93f : z1;
                if (far) Pane(P(z0, 0f, 0f), P(z1, 0f, 0f), P(z1, 1f, 0f), P(z0, 1f, 0f), glassLow, glass, TvShapeBuilder.Pane, x1 - sign, 0.9f);
                else Pane(P(e0, 0.05f, 0.01f), P(e1, 0.05f, 0.01f), P(e1, 0.92f, 0.01f), P(e0, 0.92f, 0.01f), glassLow, glass, TvShapeBuilder.Pane, x1 - sign, 0.9f);
            }
        }
        Screen(foot0, foot1, 1f, true);
        Screen(back0, back1, -1f, !van);
        // The roof, softly domed
        {
            int nx = far ? 1 : 5, nz = far ? 2 : 6;
            var rv = new List<float>();
            var rf = new List<int>();
            var rc = new List<TvColor>();
            for (int i = 0; i <= nx; i++)
                for (int k = 0; k <= nz; k++)
                {
                    float a = i / (float)nx, z = -1f + 2f * k / nz, end = 4f * a * (1f - a), across = 1f - z * z * z * z;
                    float curve = far ? 0f : 0.10f * (1f - z * z);
                    float xa = back1 - curve, xb = foot1 + curve;
                    rv.Add(xa + (xb - xa) * a);
                    rv.Add(eave + (far ? 0f : 0.012f * (1f - z * z)) + (f.high - eave - 0.012f) * (float)Math.Sqrt(Math.Max(0f, end)) * across * (far ? 0f : 1f) + (far ? 0.05f * across : 0f));
                    rv.Add(z * wt);
                }
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                {
                    int o = i * (nz + 1) + k;
                    rf.AddRange(new[] { o, o + 1, o + nz + 2, o + nz + 1 });
                    rc.Add(roofPaint);
                }
            b.Finish = TvShapeBuilder.Paint;
            b.Smooth(rv, rf, rc, cabX, 0f, 0f, null, 0.5f);
            b.Finish = 0f;
        }

        // ---- The wheels, in their dark arches ----
        foreach (float x in new[] { xr, xf })
            foreach (float z in new[] { -1f, 1f })
            {
                float hw = Half(x);
                if (far)
                {
                    Disc(b, x, f.wheel, z * (hw + 0.012f), f.wheel, 8, z, Rubber, false);
                    Disc(b, x, f.wheel, z * (hw + 0.018f), f.wheel * 0.62f, 6, z, TvColor.Hex("#8f9497"), false);
                    continue;
                }
                // the arch's own inside
                Disc(b, x, f.wheel, z * (hw - WheelWide - 0.09f), arch + 0.02f, 8, z, dark, true);
                for (int i = 0; i < 6; i++)
                {
                    float a0 = -0.2f + 3.54f * i / 6f, a1 = -0.2f + 3.54f * (i + 1) / 6f;
                    float ax = x + (float)Math.Cos(a0) * arch, ay = f.wheel + (float)Math.Sin(a0) * arch, bx = x + (float)Math.Cos(a1) * arch, by = f.wheel + (float)Math.Sin(a1) * arch;
                    Flat(b, new[] { ax, ay, z * (hw * 0.96f), bx, by, z * (hw * 0.96f), bx, by, z * (hw - WheelWide - 0.09f), ax, ay, z * (hw - WheelWide - 0.09f) }, x + (float)Math.Cos((a0 + a1) / 2f) * 9f, f.wheel + (float)Math.Sin((a0 + a1) / 2f) * 9f, z * (hw - 0.15f), dark);
                }
                Wheel(b, x, z * (hw - 0.02f), f.wheel, WheelWide, z, classic ? 9 : look % 4, chrome);
            }
        if (far) return b.Done();

        // ---- What a car has besides ----
        TvColor gap = paint.Shade(0.28f);
        float[] doors = van ? new[] { foot0 - 0.10f, foot0 - 1.05f, foot0 - 2.15f } : kind == CarKind.Town || kind == CarKind.Coupe || classic ? new[] { foot0 - 0.14f, foot0 - 1.22f } : new[] { foot0 - 0.14f, foot0 - 1.06f, Math.Max(foot0 - 1.95f, xr + arch * 0.55f) };
        foreach (float z in new[] { -1f, 1f })
        {
            for (int i = 0; i < doors.Length; i++)
            {
                float x = doors[i], hw = Half(x), top = Top(x);
                float from = f.low + 0.08f;
                if (Math.Abs(x - xr) < arch) from = f.wheel + (float)Math.Sqrt(arch * arch - (x - xr) * (x - xr)) + 0.03f;
                float[] yy = { from, 0.5f, top - 0.17f, top - 0.045f }, zz = { 0.992f, 1f, 0.992f, 0.945f };
                for (int k = 0; k < 3; k++)
                    if (yy[k] < yy[k + 1] - 0.02f)
                        Flat(b, new[] { x - 0.005f, yy[k], z * (hw * zz[k] + 0.004f), x + 0.005f, yy[k], z * (hw * zz[k] + 0.004f), x + 0.005f, yy[k + 1], z * (hw * zz[k + 1] + 0.004f), x - 0.005f, yy[k + 1], z * (hw * zz[k + 1] + 0.004f) }, x, 0.5f, 0f, gap);
                // the handle
                if (i == 0) continue;
                b.Finish = TvShapeBuilder.Metal;
                b.Box(x + 0.07f, top - 0.20f, z * (hw * 0.99f) - 0.015f + (z > 0 ? 0.012f : -0.012f), x + 0.24f, top - 0.172f, z * (hw * 0.99f) + 0.015f + (z > 0 ? 0.012f : -0.012f), chrome);
                b.Finish = 0f;
            }
            // The mirror on its arm
            b.Finish = TvShapeBuilder.Paint;
            b.Blob(0.10f, 0.62f, 0.72f, 1.05f, foot0 - 0.30f, f.belt + 0.115f, z * (wb + 0.15f), 0f, 1, false, classic ? chrome : paint);
            b.Finish = 0f;
            b.Limb(foot0 - 0.30f, f.belt + 0.02f, z * (wb - 0.02f), foot0 - 0.30f, f.belt + 0.09f, z * (wb + 0.12f), 0.02f, 0.02f, 4, plastic);
            // An indicator in the side, and a strip along the doors
            Flat(b, new[] { xf - arch - 0.13f, 0.70f, z * (f.w + 0.006f), xf - arch - 0.05f, 0.70f, z * (f.w + 0.006f), xf - arch - 0.05f, 0.725f, z * (f.w + 0.006f), xf - arch - 0.13f, 0.725f, z * (f.w + 0.006f) }, 0f, 0.7f, 0f, TvColor.Hex("#c77a1e"));
            if (classic || kind == CarKind.Tall)
                Flat(b, new[] { xr + arch + 0.03f, 0.46f, z * (f.w + 0.006f), xf - arch - 0.03f, 0.46f, z * (f.w + 0.006f), xf - arch - 0.03f, 0.50f, z * (f.w + 0.006f), xr + arch + 0.03f, 0.50f, z * (f.w + 0.006f) }, 0f, 0.5f, 0f, classic ? chrome : plastic);
        }
        // In front: the grille with its bars and badge, the lower intake; number plates (a blue end and dark signs)
        float fx = l + 0.004f, noseTop = Top(l) - 0.12f;
        if (classic)
        {
            b.Finish = TvShapeBuilder.Metal;
            b.Limb(l + 0.03f, 0.42f, -0.62f, l + 0.03f, 0.42f, 0.62f, 0.05f, 0.05f, 7, chrome);
            b.Limb(-l - 0.03f, 0.42f, -0.62f, -l - 0.03f, 0.42f, 0.62f, 0.05f, 0.05f, 7, chrome);
            for (int i = 0; i < 4; i++) b.Box(l - 0.01f, 0.50f + i * 0.03f, -0.22f, l + 0.012f, 0.512f + i * 0.03f, 0.22f, chrome);
            foreach (float z in new[] { -0.44f, 0.44f }) b.Limb(l - 0.10f, 0.63f, z, l + 0.02f, 0.63f, z, 0.115f, 0.105f, 12, chrome);
            b.Finish = TvShapeBuilder.Pane;
            foreach (float z in new[] { -0.44f, 0.44f }) b.Blob(0.09f, 0.45f, 1f, 1f, l + 0.01f, 0.63f, z, 0f, 1, false, lamp);
            b.Finish = 0f;
        }
        else
        {
            float gw = kind == CarKind.Tall || van ? 0.40f : 0.32f, g0 = noseTop - 0.17f, g1 = noseTop - 0.04f;
            Flat(b, new[] { fx, g0, -gw * 0.92f, fx, g0, gw * 0.92f, fx, g1, gw, fx, g1, -gw }, 0f, 0.5f, 0f, dark);
            b.Finish = TvShapeBuilder.Metal;
            for (int i = 0; i < 3; i++) Flat(b, new[] { fx + 0.004f, g0 + 0.02f + i * 0.042f, -gw * 0.9f, fx + 0.004f, g0 + 0.02f + i * 0.042f, gw * 0.9f, fx + 0.004f, g0 + 0.029f + i * 0.042f, gw * 0.9f, fx + 0.004f, g0 + 0.029f + i * 0.042f, -gw * 0.9f }, 0f, 0.5f, 0f, chrome.Shade(0.7f));
            b.Finish = 0f;
            b.Finish = TvShapeBuilder.Metal;
            DiscX(b, l + 0.012f, (g0 + g1) / 2f, 0f, 0.048f, 10, 1f, chrome);
            DiscX(b, -l - 0.004f, Top(-l) - 0.24f, 0f, 0.04f, 10, -1f, chrome);
            b.Finish = 0f;
        }
        void Plate(float x, float y, float s)
        {
            float x1 = x + s * 0.004f;
            Flat(b, new[] { x, y, -0.25f, x, y, 0.25f, x, y + 0.105f, 0.25f, x, y + 0.105f, -0.25f }, 0f, 0.5f, 0f, White);
            Flat(b, new[] { x1, y, -s * 0.25f, x1, y, -s * 0.212f, x1, y + 0.105f, -s * 0.212f, x1, y + 0.105f, -s * 0.25f }, 0f, 0.5f, 0f, TvColor.Hex("#26468f"));
            for (int i = 0; i < 6; i++)
            {
                float z = -s * 0.175f + s * (i * 0.062f + (i > 2 ? 0.035f : 0f)), hh = 0.066f, narrow = (look * 7 + i * 5) % 3 == 0 ? 0.010f : 0.019f;
                Flat(b, new[] { x1, y + 0.02f, z - narrow, x1, y + 0.02f, z + narrow, x1, y + 0.02f + hh, z + narrow, x1, y + 0.02f + hh, z - narrow }, 0f, 0.5f, 0f, TvColor.Hex("#1d1f22"));
            }
        }
        if (!classic) Plate(l + 0.008f, f.low + 0.13f, 1f);
        Plate(-l - 0.008f, classic ? 0.52f : kind == CarKind.Saloon || kind == CarKind.Coupe ? 0.42f : 0.56f, -1f);
        // The exhaust, the wipers, the aerial
        if (look % 4 != 1) { b.Finish = TvShapeBuilder.Metal; b.Limb(-l + 0.12f, 0.27f, -0.48f, -l - 0.015f, 0.27f, -0.48f, 0.032f, 0.032f, 7, chrome); b.Finish = 0f; }
        foreach (float z in new[] { -0.05f, 0.42f })
            Beam(b, foot0 + 0.07f - Math.Abs(z) * 0.05f, sill + 0.045f, z, foot0 + (foot1 - foot0) * 0.10f + 0.10f, sill + 0.09f, z - 0.46f, 0.014f, 0.012f, dark);
        if (kind != CarKind.Classic && !van) b.Box(back1 + 0.12f, f.high - 0.03f, -0.018f, back1 + 0.28f, f.high + 0.035f, 0.018f, plastic);

        // ---- Some have something of their own ----
        if (taxi)
        {
            b.Box(cabX - 0.10f, f.high - 0.02f, -0.27f, cabX + 0.10f, f.high + 0.14f, 0.27f, TvColor.Hex("#fff0b8"));
            Checks(b, xr + arch + 0.05f, xf - arch - 0.05f, 0.56f, f.w + 0.006f);
        }
        else if (kind == CarKind.Estate || kind == CarKind.Tall)
        {
            // rails, and on some a box or a canoe for the holiday
            b.Finish = TvShapeBuilder.Metal;
            foreach (float z in new[] { -1f, 1f }) b.Limb(back1 + 0.1f, f.high - 0.005f, z * wt * 0.86f, foot1 - 0.1f, f.high - 0.005f, z * wt * 0.86f, 0.018f, 0.018f, 5, chrome.Shade(0.7f));
            b.Finish = 0f;
            if (look % 5 < 2)
            {
                b.Finish = TvShapeBuilder.Paint;
                b.Blob(0.5f, 1.75f, 0.32f, 0.62f, cabX, f.high + 0.17f, 0.12f, 0f, 1, false, look % 2 == 0 ? TvColor.Hex("#1f2225") : TvColor.Hex("#b9bdbf"));
                b.Finish = 0f;
            }
            else if (look % 5 == 3)
            {
                TvColor canoe = TvColor.Hex("#a8342a");
                b.Finish = TvShapeBuilder.Paint;
                b.Bar(new[] { -2.1f, f.high + 0.32f, 0f, -1.2f, f.high + 0.24f, 0f, 0f, f.high + 0.22f, 0f, 1.2f, f.high + 0.24f, 0f, 2.1f, f.high + 0.32f, 0f }, new[] { 0.02f, 0.26f, 0.36f, 0.26f, 0.02f }, 10, canoe);
                b.Finish = 0f;
                foreach (float x in new[] { -0.55f, 0.55f }) b.Box(cabX + x - 0.02f, f.high + 0.0f, -wt * 0.9f, cabX + x + 0.02f, f.high + 0.04f, wt * 0.9f, plastic);
            }
        }
        else if (van)
        {
            // a tradesman's van: a stripe in a colour of its own and a ladder on the roof
            TvColor own = Paints[(look + 3) % Paints.Length].Lerp(TvColor.Hex("#d0662a"), 0.5f);
            foreach (float z in new[] { -1f, 1f })
                Flat(b, new[] { xr + arch + 0.05f, 0.76f, z * (f.w + 0.007f), xf - arch - 0.05f, 0.62f, z * (f.w + 0.007f), xf - arch - 0.05f, 0.72f, z * (f.w + 0.007f), xr + arch + 0.05f, 0.92f, z * (f.w + 0.007f) }, 0f, 0.7f, 0f, own);
            b.Finish = TvShapeBuilder.Metal;
            foreach (float z in new[] { 0.05f, 0.45f }) Beam(b, -1.9f, f.high + 0.10f, z, 1.0f, f.high + 0.10f, z, 0.03f, 0.06f, chrome);
            for (int i = 0; i < 10; i++) b.Limb(-1.8f + i * 0.3f, f.high + 0.10f, 0.05f, -1.8f + i * 0.3f, f.high + 0.10f, 0.45f, 0.014f, 0.014f, 4, chrome);
            foreach (float x in new[] { -1.5f, 0.6f }) b.Box(x - 0.02f, f.high - 0.03f, -wt * 0.9f, x + 0.02f, f.high + 0.06f, wt * 0.9f, plastic);
            b.Finish = 0f;
        }
        else if (kind == CarKind.Classic)
        {
            // a suitcase on its boot lid
            float y = f.tail + 0.05f, x = -l + 0.42f;
            b.Box(x - 0.17f, y, -0.34f, x + 0.17f, y + 0.2f, 0.34f, TvColor.Hex("#7a4c2a"));
            foreach (float z in new[] { -0.2f, 0.2f }) b.Box(x - 0.176f, y, z - 0.02f, x + 0.176f, y + 0.206f, z + 0.02f, TvColor.Hex("#3d2616"));
        }
        return b.Done();
    }

    // A row of black squares along both sides (a taxi)
    static void Checks(TvShapeBuilder b, float x0, float x1, float y, float z)
    {
        const float S = 0.07f;
        for (int i = 0; x0 + (i + 1) * S < x1; i++)
            foreach (float side in new[] { -1f, 1f })
            {
                float x = x0 + i * S, y0 = y + (i % 2) * S;
                Flat(b, new[] { x, y0, side * z, x + S, y0, side * z, x + S, y0 + S, side * z, x, y0 + S, side * z }, 0f, y, 0f, TvColor.Hex("#1b1c1e"));
            }
    }

    // A round disc standing square to x
    static void DiscX(TvShapeBuilder b, float x, float y, float z, float r, int n, float side, TvColor color)
    {
        for (int i = 0; i < n; i++)
        {
            float s = 6.2831853f * i / n, e = 6.2831853f * (i + 1) / n;
            b.Triangle(x, y, z, x, y + (float)Math.Sin(s) * r, z + (float)Math.Cos(s) * r, x, y + (float)Math.Sin(e) * r, z + (float)Math.Cos(e) * r, x - side, y, z, color);
        }
    }

    // A wheel standing on the ground, its outer side at z, seen from `side`: a round-shouldered tyre, and a rim with spokes
    // set into it. kind: 0-2 cast rims, 3 a wheel cover, 9 a hub cap in chrome with a white wall
    static void Wheel(TvShapeBuilder b, float x, float z, float r, float wide, float side, int kind, TvColor chrome)
    {
        const int N = 16;
        // from the inner edge of the tread, over it and in to the rim's edge
        float[] rs = { r * 0.93f, r, r, r * 0.955f, r * 0.72f }, zs = { -wide, -wide * 0.86f, -wide * 0.16f, 0f, -0.004f };
        var v = new List<float>();
        var f = new List<int>();
        var c = new List<TvColor>();
        for (int i = 0; i < N; i++)
        {
            float a = 6.2831853f * i / N, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
            for (int k = 0; k < 5; k++) { v.Add(x + ca * rs[k]); v.Add(r + sa * rs[k]); v.Add(z + side * zs[k]); }
            int o = i * 5, e = (i + 1) % N * 5;
            for (int k = 0; k < 4; k++) { f.AddRange(new[] { o + k, o + k + 1, e + k + 1, e + k }); c.Add(k == 3 && kind == 9 ? TvColor.Hex("#d9d5ca") : Rubber); }
        }
        b.Smooth(v, f, c, x, r, z - side * wide * 0.5f, null, 0.55f);
        TvColor rim = kind == 0 ? TvColor.Hex("#5a5e61") : kind == 3 ? TvColor.Hex("#85898b") : TvColor.Hex("#9a9ea0");
        float rr = r * 0.72f, deep = z - side * 0.045f, face = z - side * 0.008f;
        Disc(b, x, r, deep, rr, N, side, kind == 9 || kind == 3 ? rim : TvColor.Hex("#17181a"), false);
        b.Finish = TvShapeBuilder.Metal;
        if (kind == 9) b.Blob(rr * 0.92f, 1f, 1f, 0.30f, x, r, z - side * 0.035f, 0f, 1, false, chrome);
        else
        {
            // the rim's edge, then its spokes
            for (int i = 0; i < N; i++)
            {
                float s = 6.2831853f * i / N, e = 6.2831853f * (i + 1) / N, q = rr * 0.87f;
                float cs = (float)Math.Cos(s), ss = (float)Math.Sin(s), ce = (float)Math.Cos(e), se = (float)Math.Sin(e);
                Flat(b, new[] { x + cs * rr, r + ss * rr, face, x + ce * rr, r + se * rr, face, x + ce * q, r + se * q, face - side * 0.012f, x + cs * q, r + ss * q, face - side * 0.012f }, x, r, z - side, rim);
            }
            int spokes = kind == 1 ? 7 : kind == 3 ? 9 : 5;
            float half = kind == 1 ? 0.10f : kind == 3 ? 0.13f : 0.17f;
            for (int i = 0; i < spokes; i++)
            {
                float a = 6.2831853f * i / spokes + 0.3f;
                float ax = (float)Math.Cos(a - half) , ay = (float)Math.Sin(a - half), bx = (float)Math.Cos(a + half), by = (float)Math.Sin(a + half);
                float cx = (float)Math.Cos(a - half * 1.7f), cy = (float)Math.Sin(a - half * 1.7f), dx = (float)Math.Cos(a + half * 1.7f), dy = (float)Math.Sin(a + half * 1.7f);
                float q = rr * 0.9f, h = rr * 0.24f;
                Flat(b, new[] { x + cx * h, r + cy * h, face - side * 0.004f, x + dx * h, r + dy * h, face - side * 0.004f, x + bx * q, r + by * q, face - side * 0.012f, x + ax * q, r + ay * q, face - side * 0.012f }, x, r, z - side, rim);
            }
            Disc(b, x, r, face - side * 0.002f, rr * 0.26f, 8, side, rim, false);
        }
        b.Finish = 0f;
    }
}
