using System;
using System.Collections.Generic;

// Clothes for the time of year (2026-12-26, Anders: winter jackets and no shorts on the town's people when the season is
// winter; summer clothes and hats in the summer). The clothes themselves are the pieces of People.bytes (TvCityShapes.
// Dressed picks them); hats, caps, scarves and sunglasses are shaped here to fit each head, and put on the skin of any
// level of detail (TvHuman.Body.Skin). Hair under a hat is pressed in under it.
public static class TvPeopleSeason
{
    public enum Hat { None, Beanie, Pompom, SunHat, Cap }

    class Adder
    {
        public readonly List<float> pos = new List<float>(), nrm = new List<float>();
        public readonly List<byte> col = new List<byte>(), bone = new List<byte>();
        public readonly List<int> tri = new List<int>();
        public int v0;

        public int Corner(V3 p, V3 n, TvColor c, int b)
        {
            n = n.Normalized;
            pos.Add(p.x); pos.Add(p.y); pos.Add(p.z); nrm.Add(n.x); nrm.Add(n.y); nrm.Add(n.z);
            col.Add(c.r); col.Add(c.g); col.Add(c.b); bone.Add((byte)b);
            return v0 + bone.Count - 1;
        }

        // Rings of n corners each round a turned axis, joined to a skin; at(ring, angle) gives place, normal and colour
        public void Rings(int rings, int n, int b, Func<int, float, (V3 p, V3 n, TvColor c)> at)
        {
            int first = v0 + bone.Count;
            for (int r = 0; r < rings; r++)
                for (int k = 0; k <= n; k++)
                {
                    var (p, nr, c) = at(r, k * 6.2831853f / n);
                    Corner(p, nr, c, b);
                }
            for (int r = 0; r + 1 < rings; r++)
                for (int k = 0; k < n; k++)
                {
                    int i = first + r * (n + 1) + k, j = i + n + 1;
                    Face(i, j, i + 1); Face(i + 1, j, j + 1);
                }
        }

        // A triangle turned the way its corners' normals look
        public void Face(int a, int b, int c)
        {
            V3 P(int i) { i = (i - v0) * 3; return new V3(pos[i], pos[i + 1], pos[i + 2]); }
            V3 N(int i) { i = (i - v0) * 3; return new V3(nrm[i], nrm[i + 1], nrm[i + 2]); }
            V3 f = V3.Cross(P(b) - P(a), P(c) - P(a));
            if (f.Length < 1e-9f) return;
            // (V3.Cross as the rest of the people's data: a face is seen from the side its cross product looks to)
            bool same = V3.Dot(f, N(a) + N(b) + N(c)) > 0f;
            tri.Add(a); tri.Add(same ? b : c); tri.Add(same ? c : b);
        }
    }

    static float Cos(float a) => (float)Math.Cos(a);
    static float Sin(float a) => (float)Math.Sin(a);

    public static TvPeopleData.Skin Add(TvPeopleData.Skin s, TvHuman.Look l, TvHuman.Rig rest, int level)
    {
        if (l.hat == Hat.None && !l.scarf && !l.shades) return s;
        // The head: how wide, deep and high it is over the eyebrows, and where the eyes are
        float h = l.height / 1.75f * (l.child ? 1.25f : 1f);
        V3 neck = rest.neckTop;
        float top = -9f, side = 0f, front = -9f, back = 9f, eye = 0f, eyeFront = -9f, eyeX = 0f;
        int eyes = 0;
        for (int v = 0; v < s.Corners; v++)
        {
            if (s.bones[v * 2] != TvHuman.Head || s.col[v * 4 + 3] < 128) continue;
            top = Math.Max(top, s.pos[v * 3 + 1]);
        }
        if (top < 0f) return s;
        for (int v = 0; v < s.Corners; v++)
        {
            if (s.bones[v * 2] != TvHuman.Head) continue;
            float x = s.pos[v * 3], y = s.pos[v * 3 + 1], z = s.pos[v * 3 + 2];
            byte kind = s.col[v * 4 + 3];
            if (kind == 100) { eye += y; eyeX += Math.Abs(x); eyeFront = Math.Max(eyeFront, z); eyes++; }
            if (kind < 128 || y < top - 0.105f * h) continue;
            side = Math.Max(side, Math.Abs(x)); front = Math.Max(front, z); back = Math.Min(back, z);
        }
        eye = eyes > 0 ? eye / eyes : top - 0.118f * h;
        eyeX = eyes > 0 ? eyeX / eyes : 0.032f * h;
        if (eyes == 0) eyeFront = front - 0.018f * h;

        int n = level <= TvHuman.Town ? 16 : level == TvHuman.Mid ? 11 : 7;
        var a = new Adder { v0 = s.Corners };
        float midZ = (front + back) * 0.5f, rx = side + 0.008f * h, rz = (front - back) * 0.5f + 0.008f * h;
        // The hat's lower edge: over the eyebrows in front, over the ears and down the neck behind
        float brow = eye + 0.043f * h, low = eye - 0.012f * h;
        if (l.hat == Hat.SunHat || l.hat == Hat.Cap) low = eye + 0.022f * h;
        float Edge(float ang) => low + (brow - low) * (0.5f + 0.5f * Sin(ang));        // ang: a quarter turn = straight ahead
        float peak = top + (l.hat == Hat.Cap ? 0.012f : l.hat == Hat.SunHat ? 0.022f : 0.030f) * h;
        if (l.hat != Hat.None)
        {
            // Hair under it goes in under it
            for (int v = 0; v < s.Corners; v++)
            {
                if (s.col[v * 4 + 3] != 0) continue;
                float x = s.pos[v * 3], y = s.pos[v * 3 + 1], z = s.pos[v * 3 + 2] - midZ;
                float ang = (float)Math.Atan2(z / rz, x / rx), edge = Edge(ang) - 0.012f * h;
                if (y < edge) continue;
                float up = Math.Min(0.97f, Math.Max(0f, (y - edge) / (peak - edge))), wide = (float)Math.Sqrt(1f - up * up) * 0.93f;
                float r = (float)Math.Sqrt(x * x / (rx * rx) + z * z / (rz * rz));
                if (r > wide) { s.pos[v * 3] = x * wide / r; s.pos[v * 3 + 2] = midZ + z * wide / r; }
                if (y > peak - 0.012f * h) s.pos[v * 3 + 1] = peak - 0.012f * h;
            }
            // The dome
            int domes = level <= TvHuman.Town ? 7 : level == TvHuman.Mid ? 5 : 4;
            TvColor c = l.hatColor, dark = l.hatColor.Shade(0.72f);
            bool knit = l.hat == Hat.Beanie || l.hat == Hat.Pompom;
            a.Rings(domes, n, TvHuman.Head, (r, ang) =>
            {
                float t = r / (domes - 1f) * 1.5708f, w = Math.Max(0.02f, Cos(t)), u = Sin(t);
                // (a knitted hat stands straighter up and is rounder at the top)
                if (knit) w = (float)Math.Pow(w, 0.8f);
                else if (l.hat == Hat.SunHat) { w = (float)Math.Pow(w, 0.55f); }
                float edge = Edge(ang), x = Cos(ang), z = Sin(ang);
                return (new V3(x * rx * w, edge + (peak - edge) * u, midZ + z * rz * w), new V3(x * w, u * 0.9f, z * w), l.hat == Hat.SunHat && r == 0 ? l.hatBand : c);
            });
            if (knit)
            {
                // The turned-up edge: a thick band
                a.Rings(4, n, TvHuman.Head, (r, ang) =>
                {
                    float x = Cos(ang), z = Sin(ang), edge = Edge(ang), o = r == 0 ? 0f : r == 3 ? 0.001f : 0.006f;
                    float y = edge + (r <= 1 ? -0.006f : 0.040f) * h;
                    return (new V3(x * (rx + o * h), y, midZ + z * (rz + o * h)), new V3(x, r == 3 ? 0.8f : r == 0 ? -0.8f : 0f, z), l.hatBand);
                });
                if (l.hat == Hat.Pompom)
                    a.Rings(5, Math.Max(6, n / 2), TvHuman.Head, (r, ang) =>
                    {
                        float t = -1.5708f + r / 4f * 3.1415927f;
                        V3 d = new V3(Cos(ang) * Cos(t), Sin(t), Sin(ang) * Cos(t));
                        return (new V3(0f, peak + 0.020f * h, midZ) + d * (0.030f * h), d, l.hatBand.Shade(0.94f + 0.06f * Sin(t)));
                    });
            }
            else if (l.hat == Hat.SunHat)
                a.Rings(6, n, TvHuman.Head, (r, ang) =>
                {
                    // The brim: the upper side out, and the under side back in
                    float x = Cos(ang), z = Sin(ang), edge = Edge(ang), t = r < 3 ? r / 2f : (5 - r) / 2f, o = 0.085f * t * h;
                    float y = edge + (0.004f - 0.026f * t * t + (r < 3 ? 0.003f : -0.003f)) * h;
                    return (new V3(x * (rx + o), y, midZ + z * (rz + o)), new V3(x * 0.25f, r < 3 ? 1f : -1f, z * 0.25f), r < 3 ? c : dark);
                });
            else
            {
                // The peak, over the eyes
                int parts = level <= TvHuman.Town ? 8 : 4;
                for (int sideOf = 0; sideOf < 2; sideOf++)
                {
                    int first = a.v0 + a.bone.Count;
                    for (int k = 0; k <= parts; k++)
                    {
                        float ang = 1.5708f + (k / (float)parts - 0.5f) * 1.9f, x = Cos(ang), z = Sin(ang), o = 0.080f * h * Cos((k / (float)parts - 0.5f) * 2.6f);
                        float dy = sideOf == 0 ? 0.002f : -0.003f;
                        V3 up = new V3(0f, sideOf == 0 ? 1f : -1f, 0.25f);
                        a.Corner(new V3(x * rx * 0.99f, Edge(ang) + dy + 0.004f * h, midZ + z * rz * 0.99f), up, l.hatBand, TvHuman.Head);
                        a.Corner(new V3(x * rx * 1.02f, Edge(ang) + dy - 0.018f * h, midZ + z * rz + Math.Max(0f, o)), up, l.hatBand, TvHuman.Head);
                    }
                    for (int k = 0; k < parts; k++)
                    {
                        int i = first + k * 2;
                        a.Face(i, i + 1, i + 2); a.Face(i + 2, i + 1, i + 3);
                    }
                }
            }
        }
        if (l.shades && level != TvHuman.Far)
        {
            TvColor glass = TvColor.Hex("#17181c");
            float z = Math.Max(eyeFront + 0.013f * h, front - 0.012f * h);
            for (int i = -1; i <= 1; i += 2)
            {
                // A glass before each eye, and the arm back to the ear
                int m = a.Corner(new V3(i * eyeX, eye, z + 0.003f), V3.Fwd, glass, TvHuman.Head), first = m + 1;
                for (int k = 0; k <= 10; k++)
                {
                    float ang = k * 0.62831853f;
                    a.Corner(new V3(i * eyeX + Cos(ang) * 0.025f * h, eye - 0.002f + Sin(ang) * 0.019f * h, z - 0.006f * Math.Max(0f, i * Cos(ang))), new V3(i * 0.3f + Cos(ang) * 0.3f, Sin(ang) * 0.3f, 1f), glass, TvHuman.Head);
                }
                for (int k = 0; k < 10; k++) a.Face(m, first + k, first + k + 1);
                V3 p0 = new V3(i * (eyeX + 0.024f * h), eye + 0.006f, z - 0.006f), p1 = new V3(i * (side + 0.003f), eye + 0.004f, midZ);
                int q = a.Corner(p0 + V3.Up * 0.003f, new V3(i, 0f, 0f), glass, TvHuman.Head);
                a.Corner(p0 - V3.Up * 0.003f, new V3(i, 0f, 0f), glass, TvHuman.Head);
                a.Corner(p1 + V3.Up * 0.003f, new V3(i, 0f, 0f), glass, TvHuman.Head);
                a.Corner(p1 - V3.Up * 0.003f, new V3(i, 0f, 0f), glass, TvHuman.Head);
                a.Face(q, q + 1, q + 2); a.Face(q + 2, q + 1, q + 3);
            }
            int b = a.Corner(new V3(-eyeX * 0.4f, eye + 0.008f * h, z + 0.002f), V3.Fwd, glass, TvHuman.Head);
            a.Corner(new V3(-eyeX * 0.4f, eye + 0.002f * h, z + 0.002f), V3.Fwd, glass, TvHuman.Head);
            a.Corner(new V3(eyeX * 0.4f, eye + 0.008f * h, z + 0.002f), V3.Fwd, glass, TvHuman.Head);
            a.Corner(new V3(eyeX * 0.4f, eye + 0.002f * h, z + 0.002f), V3.Fwd, glass, TvHuman.Head);
            a.Face(b, b + 1, b + 2); a.Face(b + 2, b + 1, b + 3);
        }
        if (l.scarf)
        {
            // Wound round the neck, low in front, with one end hanging
            float len = (rest.neckTop - rest.chest).Length;
            V3 mid = V3.Lerp(rest.chest, rest.neckTop, 0.62f);
            float wide = 0.078f * h, thick = 0.030f * h;
            int tube = level == TvHuman.Far ? 4 : 6;
            a.Rings(tube + 1, n, TvHuman.Neck, (r, ang) =>
            {
                float t = r * 6.2831853f / tube, x = Cos(ang), z = Sin(ang), ct = Cos(t), st = Sin(t);
                float y = mid.y - 0.018f * h * z + st * thick * 1.35f;
                return (new V3(x * (wide + ct * thick), y, mid.z + 0.012f * h + z * (wide * 1.02f + ct * thick)), new V3(x * ct, st, z * ct), l.scarfColor.Shade(0.93f + 0.07f * st));
            });
            float cx = 0.035f * h, y0 = mid.y - 0.03f * h, y1 = y0 - Math.Min(0.30f * h, len * 2.2f), hw = 0.034f * h;
            int f = a.v0 + a.bone.Count;
            for (int k = 0; k <= 4; k++)
            {
                float t = k / 4f, y = y0 + (y1 - y0) * t, z = Chest(s, cx, y) + 0.016f * h;
                TvColor c = k == 4 ? l.scarfColor.Shade(0.8f) : l.scarfColor;
                a.Corner(new V3(cx - hw, y, z), new V3(-0.35f, 0f, 1f), c, TvHuman.Spine);
                a.Corner(new V3(cx + hw, y, z - 0.003f), new V3(0.35f, 0f, 1f), c, TvHuman.Spine);
            }
            for (int k = 0; k < 4; k++) { int i = f + k * 2; a.Face(i, i + 1, i + 2); a.Face(i + 2, i + 1, i + 3); }
        }
        return Join(s, a);
    }

    // How far out in front the clothes come at a place on the chest
    static float Chest(TvPeopleData.Skin s, float x, float y)
    {
        float z = 0.05f;
        for (int v = 0; v < s.Corners; v++)
            if (Math.Abs(s.pos[v * 3] - x) < 0.07f && Math.Abs(s.pos[v * 3 + 1] - y) < 0.06f && (s.bones[v * 2] == TvHuman.Spine || s.bones[v * 2] == TvHuman.Pelvis || s.bones[v * 2] == TvHuman.Neck))
                z = Math.Max(z, s.pos[v * 3 + 2]);
        return z;
    }

    static TvPeopleData.Skin Join(TvPeopleData.Skin s, Adder a)
    {
        int n = s.Corners, m = a.bone.Count;
        T[] Cat<T>(T[] x, T[] y) { var r = new T[x.Length + y.Length]; Array.Copy(x, r, x.Length); Array.Copy(y, 0, r, x.Length, y.Length); return r; }
        var uv = new float[m * 2];
        var tint = new float[m];
        var col = new byte[m * 4];
        var bones = new byte[m * 2];
        var weight = new byte[m];
        TvPeopleData.Plain(out float pu, out float pv);
        for (int i = 0; i < m; i++)
        {
            uv[i * 2] = pu; uv[i * 2 + 1] = pv;
            col[i * 4] = a.col[i * 3]; col[i * 4 + 1] = a.col[i * 3 + 1]; col[i * 4 + 2] = a.col[i * 3 + 2]; col[i * 4 + 3] = 60;
            tint[i] = TvPeopleData.PackTint(new TvColor(a.col[i * 3], a.col[i * 3 + 1], a.col[i * 3 + 2]));
            bones[i * 2] = bones[i * 2 + 1] = a.bone[i];
            weight[i] = 255;
        }
        return new TvPeopleData.Skin
        {
            pos = Cat(s.pos, a.pos.ToArray()), nrm = Cat(s.nrm, a.nrm.ToArray()), uv = Cat(s.uv, uv), tint = Cat(s.tint, tint), col = Cat(s.col, col),
            plain = Cat(s.plain, a.col.ToArray()), bones = Cat(s.bones, bones), weight = Cat(s.weight, weight), tri = Cat(s.tri, a.tri.ToArray())
        };
    }

    // ---- Who wears what ----

    static readonly TvColor[] Coats = { TvColor.Hex("#25344a"), TvColor.Hex("#3b3d42"), TvColor.Hex("#7a2f2c"), TvColor.Hex("#4c5a3c"), TvColor.Hex("#8a6a3e"), TvColor.Hex("#2f5a62"), TvColor.Hex("#1f2024"), TvColor.Hex("#c08a2e"), TvColor.Hex("#5a3f58") };
    static readonly TvColor[] ChildCoats = { TvColor.Hex("#c23b34"), TvColor.Hex("#2f6fb0"), TvColor.Hex("#d9a326"), TvColor.Hex("#3f8a55"), TvColor.Hex("#b04a86") };
    static readonly TvColor[] Wool = { TvColor.Hex("#b23a34"), TvColor.Hex("#e8e2d4"), TvColor.Hex("#2d3f5e"), TvColor.Hex("#6a6d72"), TvColor.Hex("#d1a13a"), TvColor.Hex("#3e6b56"), TvColor.Hex("#26272b"), TvColor.Hex("#8a5a78") };
    static readonly TvColor[] Summer = { TvColor.Hex("#f0ede4"), TvColor.Hex("#e9c85a"), TvColor.Hex("#7fb4cf"), TvColor.Hex("#e08a72"), TvColor.Hex("#8fbf8a"), TvColor.Hex("#d95f5a"), TvColor.Hex("#3f73a8"), TvColor.Hex("#e7b8c0") };
    static readonly TvColor[] Light = { TvColor.Hex("#cdbf9f"), TvColor.Hex("#5a7391"), TvColor.Hex("#e4e0d5"), TvColor.Hex("#7d7a5e"), TvColor.Hex("#33415a") };
    static readonly TvColor[] Straw = { TvColor.Hex("#dcc28a"), TvColor.Hex("#e9dfc6"), TvColor.Hex("#c9a86a") };

    // A town person's look for the season
    public static void Dress(TvHuman.Look k, int l, bool sit, bool winter)
    {
        var own = new Random(l * 104729 + (k.child ? 17 : 3) + (winter ? 1000 : 0));
        TvColor Of(TvColor[] c) => c[own.Next(c.Length)];
        k.sockHigh = 0f;
        if (winter)
        {
            k.sleeves = 2; k.legs = 0; k.topPiece = k.child ? "shirt" : "jacket"; k.design = 0; k.leather = true;
            k.top = Of(k.child ? ChildCoats : Coats);
            k.top2 = k.top.Shade(0.8f);         // (what is seen of the shirt: zipped up)
            k.bottom = own.Next(2) == 0 ? TvColor.Hex("#26292f") : k.child ? k.top.Shade(0.55f) : TvColor.Hex("#2f3a50");
            k.puff = own.Next(100) < 70 ? 0.020f : 0.010f;
            k.shoe = own.Next(2) == 0 ? TvColor.Hex("#3a2a20") : TvColor.Hex("#222326");
            if (k.child || own.Next(100) < 78) k.hat = own.Next(100) < (k.child ? 60 : 30) ? Hat.Pompom : Hat.Beanie;
            k.hatColor = Of(Wool);
            k.hatBand = own.Next(2) == 0 ? k.hatColor.Shade(0.8f) : Of(Wool);
            k.scarf = own.Next(100) < 55;
            k.scarfColor = own.Next(2) == 0 ? k.hatColor : Of(Wool);
            k.gloves = own.Next(100) < 80;
            k.gloveColor = own.Next(2) == 0 ? TvColor.Hex("#26262a") : k.hatColor.Shade(0.75f);
            return;
        }
        k.sleeves = own.Next(100) < 88 ? 1 : 2;
        k.topPiece = k.sleeves == 1 ? "tee" : k.child ? "shirt" : "buttoned";
        k.top = Of(Summer);
        k.top2 = own.Next(2) == 0 ? k.top.Shade(0.8f) : k.top.Lerp(TvColor.Hex("#ffffff"), 0.6f);
        k.leather = false;
        int legs = own.Next(100);
        k.legs = k.female && !k.child && !sit && legs < 45 ? 2 : legs < 82 ? 1 : 0;
        k.bottom = Of(Light);
        if (k.legs == 2) k.skirt = Of(Summer).Shade(0.92f);
        k.sock = TvColor.Hex("#eeece6");
        k.shoe = own.Next(3) == 0 ? TvColor.Hex("#5a7a9a") : TvColor.Hex("#eae7df");
        int hat = own.Next(100);
        if (hat < (k.female ? 40 : 22)) { k.hat = Hat.SunHat; k.hatColor = Of(Straw); k.hatBand = own.Next(2) == 0 ? TvColor.Hex("#2f3a4c") : Of(Summer).Shade(0.8f); }
        else if (hat < (k.female ? 52 : 58)) { k.hat = Hat.Cap; k.hatColor = Of(Summer).Shade(0.9f); k.hatBand = own.Next(2) == 0 ? k.hatColor : TvColor.Hex("#2d3f5e"); }
        k.shades = !k.child && own.Next(100) < 38;
    }
}
