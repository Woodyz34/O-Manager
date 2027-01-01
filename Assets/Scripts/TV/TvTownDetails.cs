using System;
using System.Collections.Generic;
using MapImport;

// The small things that make a town lived in (2026-12-30, Anders: more fun details on the houses and in the streets).
// On the houses: iron signs that hang out over the pavement and show what the shop sells, flower boxes, lanterns and
// numbers by the doors, flags, climbing roses, letter boxes, a cat on the step. In the streets: post boxes, menu
// boards, electric scooters, advertising columns, street clocks, cabinets with stickers, pigeons on the squares.
// All are shapes made once and drawn as copies (TownThing), like the benches and lamps.
public static partial class TvCityShapes
{
    public enum Detail { HangingSign, FlowerBox, Lantern, Number, Flag, Rose, LetterBox, DoorCat, BarberPole, PostBox, MenuBoard, Scooter, AdColumn, Clock, Cabinet, Pigeons, DoorPots, Garland }

    static readonly TvColor Brass = TvColor.Hex("#c79a3c"), DeepRed = TvColor.Hex("#8f2f2a"), Cream = TvColor.Hex("#e9e0c8");

    // What hangs on a wall comes out along +z, its foot (or its fixing) at the origin; what stands in the street has its front
    // at -z, as a bench. look 32 and up: in winter.
    public static TvShape TownDetail(Detail what, int look)
    {
        var shape = Make(false);
        if (what == Detail.PostBox || what == Detail.AdColumn || what == Detail.FlowerBox || what == Detail.Rose || what == Detail.Garland || what == Detail.DoorPots) shape.far = Make(true);
        return shape;

        TvShape Make(bool far)
        {
            var r = new TvRandom((int)what * 131 + look * 7 + 5);
            var b = new TvShapeBuilder(r);
            bool winter = look >= 32;
            int k = look % 32;
            switch (what)
            {
                case Detail.HangingSign: HangingSign(b, k); break;
                case Detail.FlowerBox: FlowerBox(b, r, k, winter, far); break;
                case Detail.Lantern: Lantern(b, k); break;
                case Detail.Number: Number(b, k + 1 + (winter ? 32 : 0)); break;
                case Detail.Flag: Flag(b, k); break;
                case Detail.Rose: Rose(b, r, k, far); break;
                case Detail.LetterBox: LetterBox(b, k); break;
                case Detail.DoorCat: Cat(b, k); break;
                case Detail.BarberPole: BarberPole(b); break;
                case Detail.PostBox: PostBox(b, far); break;
                case Detail.MenuBoard: MenuBoard(b, r, k); break;
                case Detail.Scooter: Scooter(b, k); break;
                case Detail.AdColumn: AdColumn(b, r, k, far); break;
                case Detail.Clock: Clock(b); break;
                case Detail.Cabinet: Cabinet(b, r, k); break;
                case Detail.Pigeons: Pigeons(b, r); break;
                case Detail.DoorPots: DoorPots(b, r, k, winter, far); break;
                case Detail.Garland: Garland(b, r, far); break;
            }
            return b.Done();
        }
    }

    // ---- On the houses ----

    // An iron arm 0.8 m out from the wall, and hanging from it, flat to the wall's side, what the shop sells (TvTownAtlas.ShopOf)
    static void HangingSign(TvShapeBuilder b, int sells)
    {
        b.Box(-0.05f, -0.16f, 0f, 0.05f, 0.14f, 0.02f, Iron);
        b.Bar(new[] { 0f, 0.05f, 0f, 0f, 0.05f, 0.80f }, new[] { 0.013f }, 6, Iron);
        b.Bar(new[] { 0f, -0.12f, 0.01f, 0f, -0.10f, 0.12f, 0f, -0.02f, 0.24f, 0f, 0.045f, 0.34f }, new[] { 0.010f }, 5, Iron);
        // the arm's end, rolled up
        b.Bar(new[] { 0f, 0.05f, 0.80f, 0f, 0.075f, 0.86f, 0f, 0.12f, 0.86f, 0f, 0.135f, 0.82f, 0f, 0.115f, 0.79f, 0f, 0.095f, 0.81f }, new[] { 0.012f, 0.011f, 0.010f, 0.009f, 0.008f, 0.006f }, 5, Iron);
        foreach (float z in new[] { 0.36f, 0.68f }) b.Bar(new[] { 0f, 0.04f, z, 0f, -0.06f, z }, new[] { 0.005f }, 4, Iron);
        const float Y = -0.33f, Z = 0.52f;       // the middle of what hangs there, some 45 cm high
        void Dot(float z, float y, float rr, TvColor c, float flat = 0.35f) => b.Blob(rr, flat, 1f, 1f, 0f, Y + y, Z + z, 0f, 1, false, c);
        void Line(TvColor c, float thick, params float[] zy)
        {
            var q = new float[zy.Length / 2 * 3];
            for (int i = 0; i < zy.Length / 2; i++) { q[i * 3] = 0f; q[i * 3 + 1] = Y + zy[i * 2 + 1]; q[i * 3 + 2] = Z + zy[i * 2]; }
            b.Bar(q, new[] { thick }, 7, c);
        }
        void Hoop(float z, float y, float rr, float thick, TvColor c, int n = 14)
        {
            var q = new float[n * 3];
            for (int i = 0; i < n; i++) { float a = i * 6.2831853f / n; q[i * 3] = 0f; q[i * 3 + 1] = Y + y + (float)Math.Sin(a) * rr; q[i * 3 + 2] = Z + z + (float)Math.Cos(a) * rr; }
            b.Bar(q, new[] { thick }, 6, c, true);
        }
        void Slab(float z0, float y0, float z1, float y1, float thick, TvColor c) => b.Box(-thick, Y + y0, Z + z0, thick, Y + y1, Z + z1, c);
        // (a rail between the two chains, from which the thing itself hangs)
        b.Box(-0.012f, -0.085f, 0.33f, 0.012f, -0.06f, 0.71f, Iron);
        TvColor dough = TvColor.Hex("#b87a35");
        switch (sells)
        {
            case 1:     // a gilded kringla
                b.Finish = TvShapeBuilder.Paint;
                Line(dough, 0.034f, -0.05f, 0.02f, -0.12f, -0.06f, -0.17f, 0.03f, -0.16f, 0.14f, -0.08f, 0.19f, 0f, 0.13f, 0.06f, 0.0f, 0.13f, -0.13f);
                Line(dough, 0.034f, 0.05f, 0.02f, 0.12f, -0.06f, 0.17f, 0.03f, 0.16f, 0.14f, 0.08f, 0.19f, 0f, 0.13f, -0.06f, 0.0f, -0.13f, -0.13f);
                Line(dough, 0.034f, -0.13f, -0.13f, 0f, -0.18f, 0.13f, -0.13f);
                break;
            case 2:     // a cup of coffee with its steam
                b.Tube(0.085f, 0.15f, 0.20f, Y - 0.14f, 14, DeepRed, null, 0f, 1f, 0f, Z);
                b.Tube(0.155f, 0.155f, 0.02f, Y + 0.05f, 14, Cream, null, 0f, 1f, 0f, Z);
                b.Tube(0.15f, 0f, 0.001f, Y + 0.068f, 14, TvColor.Hex("#3b2212"), null, 0f, 1f, 0f, Z);
                b.Tube(0.10f, 0.19f, 0.02f, Y - 0.17f, 14, Cream, null, 0f, 1f, 0f, Z);
                Line(DeepRed, 0.016f, 0.13f, 0.03f, 0.22f, 0.02f, 0.22f, -0.06f, 0.11f, -0.08f);
                foreach (float z in new[] { -0.05f, 0.05f }) Line(Cream, 0.010f, z, 0.09f, z + 0.025f, 0.13f, z - 0.015f, 0.18f, z + 0.015f, 0.23f);
                break;
            case 3:     // an open book
                foreach (float s in new[] { -1f, 1f })
                {
                    Flat(b, new[] { -0.02f, Y - 0.15f, Z, -0.02f, Y - 0.12f, Z + s * 0.21f, -0.02f, Y + 0.17f, Z + s * 0.21f, -0.02f, Y + 0.14f, Z }, 1f, Y, Z, Cream);
                    Flat(b, new[] { 0.02f, Y - 0.15f, Z, 0.02f, Y - 0.12f, Z + s * 0.21f, 0.02f, Y + 0.17f, Z + s * 0.21f, 0.02f, Y + 0.14f, Z }, -1f, Y, Z, Cream);
                    for (int i = 0; i < 5; i++) Slab(s > 0f ? 0.03f : -0.18f, -0.09f + i * 0.045f, s > 0f ? 0.18f - (i % 3) * 0.02f : -0.03f, -0.08f + i * 0.045f, 0.023f, TvColor.Hex("#4a4640"));
                    Slab(s > 0f ? 0f : -0.225f, -0.165f, s > 0f ? 0.225f : 0f, -0.135f, 0.016f, TvColor.Hex("#28507c"));
                }
                Slab(-0.012f, -0.17f, 0.012f, 0.16f, 0.022f, TvColor.Hex("#28507c"));
                break;
            case 4:     // a flower
                for (int i = 0; i < 7; i++) { float a = i * 0.897598f; Dot((float)Math.Cos(a) * 0.10f, 0.06f + (float)Math.Sin(a) * 0.10f, 0.062f, TvColor.Hex("#c9527a")); }
                Dot(0f, 0.06f, 0.06f, TvColor.Hex("#e0b030"), 0.6f);
                Line(TvColor.Hex("#3f7a3a"), 0.013f, 0f, -0.04f, 0.02f, -0.12f, 0f, -0.21f);
                Dot(0.07f, -0.13f, 0.045f, TvColor.Hex("#4a8a42"), 0.3f); Dot(-0.055f, -0.16f, 0.04f, TvColor.Hex("#4a8a42"), 0.3f);
                break;
            case 5:     // a boot
                b.Finish = TvShapeBuilder.Paint;
                b.Limb(0f, Y - 0.10f, Z - 0.07f, 0f, Y + 0.17f, Z - 0.08f, 0.062f, 0.078f, 12, TvColor.Hex("#6b3d22"));
                b.Blob(0.075f, 0.85f, 0.8f, 1.9f, 0f, Y - 0.115f, Z + 0.02f, 0f, 1, false, TvColor.Hex("#6b3d22"));
                b.Finish = 0f;
                Slab(-0.13f, -0.185f, 0.16f, -0.16f, 0.055f, TvColor.Hex("#1f1a17")); Slab(-0.13f, -0.215f, -0.05f, -0.18f, 0.05f, TvColor.Hex("#1f1a17"));
                for (int i = 0; i < 4; i++) Slab(-0.02f + i * 0.012f, 0.10f - i * 0.05f, 0.02f + i * 0.012f, 0.112f - i * 0.05f, 0.05f, Cream);
                break;
            case 6:     // a dress on a hanger
                Line(Iron, 0.009f, 0f, 0.20f, 0.02f, 0.23f, 0f, 0.25f, -0.02f, 0.23f);
                Line(Wood, 0.012f, -0.13f, 0.13f, 0f, 0.19f, 0.13f, 0.13f);
                b.Tube(0.06f, 0.10f, 0.15f, Y - 0.0f, 12, TvColor.Hex("#2f6f86"), null, 0f, 1f, 0f, Z);
                b.Tube(0.17f, 0.06f, 0.20f, Y - 0.20f, 12, TvColor.Hex("#2f6f86").Shade(0.8f), TvColor.Hex("#2f6f86"), Y - 0.2f, Y, 0f, Z);
                b.Tube(0.066f, 0.066f, 0.025f, Y - 0.01f, 12, Cream, null, 0f, 1f, 0f, Z);
                break;
            case 7:     // a pair of scissors
                b.Finish = TvShapeBuilder.Metal;
                Line(Steel, 0.017f, -0.07f, -0.05f, 0.09f, 0.21f); Line(Steel, 0.017f, 0.07f, -0.05f, -0.09f, 0.21f);
                b.Finish = 0f;
                Hoop(-0.09f, -0.12f, 0.066f, 0.017f, DeepRed); Hoop(0.09f, -0.12f, 0.066f, 0.017f, DeepRed);
                Dot(0f, 0.065f, 0.02f, Brass, 1.2f);
                break;
            case 8:     // an ice cream
                b.Tube(0.0f, 0.10f, 0.25f, Y - 0.23f, 12, TvColor.Hex("#c08a45"), TvColor.Hex("#d9a55c"), Y - 0.2f, Y, 0f, Z);
                Dot(-0.045f, 0.06f, 0.085f, TvColor.Hex("#e8a0b4"), 1f); Dot(0.055f, 0.06f, 0.082f, TvColor.Hex("#6b4028"), 1f); Dot(0.0f, 0.15f, 0.085f, TvColor.Hex("#f1ead8"), 1f);
                Dot(0.01f, 0.24f, 0.026f, TvColor.Hex("#c02030"), 1f);
                break;
            case 9:     // a clock
                b.Finish = TvShapeBuilder.Metal; Hoop(0f, 0f, 0.185f, 0.022f, Brass, 20); b.Finish = 0f;
                foreach (float s in new[] { -1f, 1f })
                {
                    DiscX(b, s * 0.012f, Y, Z, 0.18f, 20, s, Cream);
                    for (int i = 0; i < 12; i++) { float a = i * 0.5235988f, c = (float)Math.Cos(a) * 0.15f, q = (float)Math.Sin(a) * 0.15f, w = i % 3 == 0 ? 0.014f : 0.007f; b.Box(s * 0.014f - 0.002f, Y + q - w, Z + c - w, s * 0.014f + 0.002f, Y + q + w, Z + c + w, Iron); }
                    Line2(b, s * 0.018f, Y, Z, -s * 0.07f, 0.06f, 0.011f); Line2(b, s * 0.02f, Y, Z, s * 0.03f, 0.135f, 0.007f);
                }
                break;
            case 10:    // a wheel
                Hoop(0f, 0f, 0.18f, 0.020f, Rubber, 20);
                b.Finish = TvShapeBuilder.Metal;
                Hoop(0f, 0f, 0.155f, 0.009f, Steel, 20);
                for (int i = 0; i < 8; i++) { float a = i * 0.392699f; Line(Steel, 0.004f, (float)Math.Cos(a) * 0.155f, (float)Math.Sin(a) * 0.155f, -(float)Math.Cos(a) * 0.155f, -(float)Math.Sin(a) * 0.155f); }
                b.Finish = 0f;
                Dot(0f, 0f, 0.026f, Brass, 1.2f);
                break;
            case 11:    // a teddy bear
            {
                TvColor fur = TvColor.Hex("#a9713c"), pale = TvColor.Hex("#dcb583");
                Dot(0f, -0.08f, 0.115f, fur, 0.75f); Dot(0f, 0.10f, 0.095f, fur, 0.85f);
                foreach (float s in new[] { -1f, 1f }) { Dot(s * 0.075f, 0.175f, 0.036f, fur, 0.7f); Dot(s * 0.125f, -0.03f, 0.05f, fur, 0.8f); Dot(s * 0.075f, -0.18f, 0.055f, fur, 0.9f); }
                foreach (float x in new[] { -1f, 1f })
                {
                    b.Blob(0.06f, 0.4f, 1f, 1f, x * 0.075f, Y - 0.08f, Z, 0f, 1, false, pale); b.Blob(0.04f, 0.5f, 0.8f, 1f, x * 0.075f, Y + 0.075f, Z, 0f, 1, false, pale);
                    b.Blob(0.012f, 1f, 1f, 1f, x * 0.10f, Y + 0.09f, Z, 0f, 0, false, Iron);
                    foreach (float z in new[] { -0.035f, 0.035f }) b.Blob(0.011f, 1f, 1f, 1f, x * 0.078f, Y + 0.125f, Z + z, 0f, 0, false, Iron);
                }
                break;
            }
            case 12:    // two quavers
                foreach (float s in new[] { -1f, 1f }) { Dot(s * 0.10f - 0.035f, -0.15f, 0.055f, Iron, 0.5f); Line(Iron, 0.012f, s * 0.10f + 0.012f, -0.15f, s * 0.10f + 0.012f, 0.15f + s * 0.02f); }
                for (int i = 0; i < 2; i++) Line(Iron, 0.022f, -0.088f, 0.13f - i * 0.06f, 0.112f, 0.17f - i * 0.06f);
                break;
            case 13:    // an orienteering flag
                Tri3(b, Z - 0.17f, Y - 0.17f, Z + 0.17f, Y - 0.17f, Z - 0.17f, Y + 0.17f, TvColor.Hex("#e8641b"));
                Tri3(b, Z + 0.17f, Y + 0.17f, Z + 0.17f, Y - 0.17f, Z - 0.17f, Y + 0.17f, White);
                Slab(-0.185f, 0.165f, 0.185f, 0.185f, 0.012f, Iron); Slab(-0.185f, -0.185f, 0.185f, -0.165f, 0.012f, Iron);
                Slab(-0.185f, -0.17f, -0.168f, 0.17f, 0.012f, Iron); Slab(0.168f, -0.17f, 0.185f, 0.17f, 0.012f, Iron);
                break;
            case 14:    // a pair of spectacles
                Hoop(-0.10f, 0.03f, 0.082f, 0.015f, Iron); Hoop(0.10f, 0.03f, 0.082f, 0.015f, Iron);
                Line(Iron, 0.013f, -0.022f, 0.045f, 0f, 0.06f, 0.022f, 0.045f);
                b.Finish = TvShapeBuilder.Pane;
                foreach (float z in new[] { -0.10f, 0.10f }) foreach (float s in new[] { -1f, 1f }) DiscX(b, s * 0.004f, Y + 0.03f, Z + z, 0.078f, 14, s, TvColor.Hex("#7fa3ad"));
                b.Finish = 0f;
                break;
            default:    // a big old key
                b.Finish = TvShapeBuilder.Metal;
                Hoop(0f, 0.13f, 0.068f, 0.018f, Brass); Line(Brass, 0.018f, 0f, 0.065f, 0f, -0.20f); Dot(0f, 0.05f, 0.03f, Brass, 1f);
                Slab(0.0f, -0.20f, 0.09f, -0.165f, 0.012f, Brass); Slab(0.0f, -0.14f, 0.07f, -0.11f, 0.012f, Brass);
                b.Finish = 0f;
                break;
        }
    }

    // A clock's hand on a face square to x: from the middle towards (z, y)
    static void Line2(TvShapeBuilder b, float x, float y, float z, float dz, float dy, float half)
    {
        float l = (float)Math.Sqrt(dz * dz + dy * dy), pz = dy / l * half, py = -dz / l * half;
        Flat(b, new[] { x, y + py, z + pz, x, y - py, z - pz, x, y + dy - py * 0.4f, z + dz - pz * 0.4f, x, y + dy + py * 0.4f, z + dz + pz * 0.4f }, x - Math.Sign(x), y, z, Iron);
    }

    // A triangle square to x, seen from both sides
    static void Tri3(TvShapeBuilder b, float az, float ay, float bz, float by, float cz, float cy, TvColor c)
    {
        foreach (float s in new[] { -1f, 1f }) b.Triangle(s * 0.006f, ay, az, s * 0.006f, by, bz, s * 0.006f, cy, cz, -s, ay, az, c);
    }

    // A box of flowers on a window's sill, 1 m long, on two iron brackets; in winter spruce twigs and small lights
    static void FlowerBox(TvShapeBuilder b, TvRandom r, int k, bool winter, bool far)
    {
        TvColor box = k % 4 == 0 ? TvColor.Hex("#7a4a30") : k % 4 == 1 ? TvColor.Hex("#2f4a3c") : k % 4 == 2 ? TvColor.Hex("#8c8f8c") : TvColor.Hex("#d9d2c2");
        b.Box(-0.5f, 0f, 0.03f, 0.5f, 0.17f, 0.21f, box);
        if (!far)
        {
            b.Box(-0.515f, 0.15f, 0.015f, 0.515f, 0.18f, 0.225f, box.Shade(1.15f));
            b.Box(-0.48f, 0.178f, 0.04f, 0.48f, 0.184f, 0.2f, TvColor.Hex("#3b2f25"));
            foreach (float x in new[] { -0.36f, 0.36f }) b.Bar(new[] { x, -0.18f, 0.01f, x, -0.12f, 0.07f, x, -0.01f, 0.18f }, new[] { 0.009f }, 5, Iron);
        }
        if (winter)
        {
            for (int i = 0; i < (far ? 3 : 7); i++)
            {
                float x = -0.42f + 0.84f * i / (far ? 2f : 6f);
                b.Star(x, 0.12f, 0.12f, far ? 1 : 2, 0.34f, 0.34f, 0.3f, TvAtlas.SpruceSpray, new TvColor(110, 118, 105), new TvColor(190, 196, 180), r.Value() * 3f, 0.05f);
                if (!far) b.Blob(0.016f, 1f, 1f, 1f, x + 0.05f, 0.30f + 0.08f * r.Value(), 0.17f, 0f, 0, false, Glow);
            }
            return;
        }
        TvColor one = Blooms[k % Blooms.Length], two = Blooms[(k * 5 + 2) % Blooms.Length];
        for (int i = 0; i < (far ? 3 : 5); i++)
            FlowerBush(b, r, -0.4f + 0.8f * i / (far ? 2f : 4f), 0.17f, 0.12f, 0.13f, 0.20f + 0.08f * r.Value(), i % 2 == 0 ? one : two, far ? 0 : 6);
        // some hang down over its edge
        if (!far) for (int i = 0; i < 4; i++) FlowerBush(b, r, -0.36f + 0.24f * i, 0.0f, 0.24f, 0.09f, 0.17f, i % 2 == 0 ? two : one, 3, true);
    }

    // A lantern on the wall by a door; its glass shines at night
    static void Lantern(TvShapeBuilder b, int k)
    {
        TvColor iron = k % 2 == 0 ? Iron : TvColor.Hex("#4f6f5f");
        b.Box(-0.045f, -0.10f, 0f, 0.045f, 0.12f, 0.018f, iron);
        b.Bar(new[] { 0f, 0.06f, 0.01f, 0f, 0.13f, 0.07f, 0f, 0.14f, 0.15f, 0f, 0.09f, 0.19f }, new[] { 0.011f, 0.011f, 0.010f, 0.008f }, 6, iron);
        b.Tube(0.012f, 0.012f, 0.05f, 0.05f, 6, iron, null, 0f, 1f, 0f, 0.19f);
        b.Tube(0.105f, 0.02f, 0.07f, -0.01f, 6, iron, null, 0f, 1f, 0f, 0.19f);
        b.Tube(0.055f, 0.08f, 0.17f, -0.18f, 6, Glow, null, 0f, 1f, 0f, 0.19f);
        for (int i = 0; i < 6; i++) { float a = i * 1.0471976f, c = (float)Math.Cos(a), s = (float)Math.Sin(a); b.Bar(new[] { c * 0.058f, -0.18f, 0.19f + s * 0.058f, c * 0.084f, -0.005f, 0.19f + s * 0.084f }, new[] { 0.006f }, 4, iron); }
        b.Tube(0.03f, 0.065f, 0.03f, -0.21f, 6, iron, null, 0f, 1f, 0f, 0.19f);
    }

    // A house's number in white on a blue enamel plate (1 to 64)
    static void Number(TvShapeBuilder b, int number)
    {
        string s = number.ToString();
        float half = s.Length == 1 ? 0.10f : 0.145f;
        b.Finish = TvShapeBuilder.Paint;
        b.Box(-half, -0.11f, 0f, half, 0.11f, 0.014f, TvColor.Hex("#24508c"));
        b.Finish = 0f;
        foreach (float y in new[] { -0.1f, 0.094f }) b.Box(-half + 0.01f, y, 0.014f, half - 0.01f, y + 0.006f, 0.0155f, White);
        foreach (float x in new[] { -half + 0.01f, half - 0.016f }) b.Box(x, -0.1f, 0.014f, x + 0.006f, 0.1f, 0.0155f, White);
        // (strokes of a digit: across at the top, the middle and the foot; left and right, above and below. Seen from outside +x is to the left)
        int[] strokes = { 0b1110111, 0b0010010, 0b1011101, 0b1011011, 0b0111010, 0b1101011, 0b1101111, 0b1010010, 0b1111111, 0b1111011 };
        for (int d = 0; d < s.Length; d++)
        {
            float cx = s.Length == 1 ? 0f : d == 0 ? 0.062f : -0.062f;
            int m = strokes[s[d] - '0'];
            const float W = 0.036f, H = 0.066f, T = 0.009f;
            void Bit(int bit, float x0, float y0, float x1, float y1) { if ((m >> bit & 1) != 0) b.Box(cx + Math.Min(x0, x1) - T, y0 - T, 0.014f, cx + Math.Max(x0, x1) + T, y1 + T, 0.017f, White); }
            Bit(6, W, H, -W, H); Bit(3, W, 0f, -W, 0f); Bit(0, W, -H, -W, -H);
            Bit(5, W, 0f, W, H); Bit(4, -W, 0f, -W, H); Bit(2, W, -H, W, 0f); Bit(1, -W, -H, -W, 0f);
        }
    }

    // A flag on a slanting pole from the wall, stirring: the Swedish one, or the club's orange and white
    static void Flag(TvShapeBuilder b, int k)
    {
        const float Px = 1.35f, Py = 1.05f;
        b.Box(-0.05f, -0.09f, 0f, 0.05f, 0.09f, 0.05f, Iron);
        b.Bar(new[] { 0f, 0f, 0.02f, 0f, Py, Px }, new[] { 0.022f, 0.016f }, 7, White);
        b.Finish = TvShapeBuilder.Metal; b.Blob(0.034f, 1f, 1f, 1f, 0f, Py + 0.03f, Px + 0.03f, 0f, 1, false, Brass); b.Finish = 0f;
        // The cloth hangs from the pole's outer half
        bool club = k % 5 == 4;
        const int N = 16, M = 10;
        float l = (float)Math.Sqrt(Px * Px + Py * Py), dz = Px / l, dy = Py / l;
        var v = new List<float>();
        for (int j = 0; j <= M; j++)
            for (int i = 0; i <= N; i++)
            {
                // along the pole (hoist) and down from it (fly), in soft folds that deepen downwards
                float u = i / (float)N, w = j / (float)M, a = 0.62f + 1.0f * u;
                float fold = (float)Math.Sin(u * 9.5f + w * 1.6f + k) * 0.075f * w + (float)Math.Sin(u * 21f + k * 2f) * 0.02f * w;
                v.Add(fold);
                v.Add(dy * a - w * 1.45f + 0.10f * w * (1f - u));
                v.Add(0.02f + dz * a - w * 0.16f * (0.4f + u));
            }
        var f = new List<int>();
        var c = new List<TvColor>();
        for (int j = 0; j < M; j++)
            for (int i = 0; i < N; i++)
            {
                int o = j * (N + 1) + i;
                f.AddRange(new[] { o, o + 1, o + N + 2, o + N + 1 });
                bool cross = i >= 7 && i <= 8 || j >= 3 && j <= 4;
                c.Add(club ? (i * M > (M - 1 - j) * N ? TvColor.Hex("#e07026") : White) : cross ? TvColor.Hex("#e8b820") : TvColor.Hex("#1d5c98"));
            }
        b.Smooth(v, f, c, -5f, 0f, 0.8f, null, 0.4f);
    }

    // A rose climbing on a trellis beside a door, 2.4 m high
    static void Rose(TvShapeBuilder b, TvRandom r, int k, bool far)
    {
        TvColor bloom = new[] { TvColor.Hex("#c2375a"), TvColor.Hex("#e8c8c0"), TvColor.Hex("#d9803a"), TvColor.Hex("#ece6d8") }[k % 4], stem = TvColor.Hex("#5a4632");
        if (!far)
        {
            foreach (float x in new[] { -0.26f, 0f, 0.26f }) b.Box(x - 0.012f, 0.05f, 0.02f, x + 0.012f, 2.3f, 0.04f, White);
            for (int i = 0; i < 7; i++) b.Box(-0.32f, 0.35f + i * 0.31f, 0.035f, 0.32f, 0.37f + i * 0.31f, 0.05f, White);
            b.Bar(new[] { 0.02f, -0.05f, 0.10f, -0.08f, 0.5f, 0.07f, 0.10f, 1.0f, 0.06f, -0.05f, 1.6f, 0.06f, 0.05f, 2.2f, 0.06f }, new[] { 0.022f, 0.018f, 0.015f, 0.012f, 0.008f }, 5, stem);
            b.Bar(new[] { -0.06f, 0.45f, 0.07f, -0.22f, 0.9f, 0.06f, -0.20f, 1.5f, 0.06f }, new[] { 0.012f, 0.010f, 0.007f }, 5, stem);
        }
        for (int i = 0; i < (far ? 7 : 26); i++)
        {
            float t = (i + 0.5f) / (far ? 7f : 26f), y = 0.35f + 2.05f * t, x = (r.Value() - 0.5f) * (0.55f + 0.5f * t), z = 0.08f + 0.08f * r.Value(), s = (far ? 0.6f : 0.30f) * (0.8f + 0.4f * r.Value());
            float a = (r.Value() - 0.5f) * 1.2f;
            b.Card(x, y - s * 0.5f, z, s * 0.5f * (float)Math.Cos(a), 0f, s * 0.5f * (float)Math.Sin(a), 0f, s, 0.06f, 0f, 0.35f, 1f, TvAtlas.BroadLeaves, new TvColor(110, 116, 96), new TvColor(205, 208, 180));
        }
        for (int i = 0; i < (far ? 0 : 24); i++)
        {
            float t = 0.12f + 0.88f * r.Value();
            b.Blob(0.032f + 0.016f * r.Value(), 1f, 0.9f, 0.8f, (r.Value() - 0.5f) * (0.42f + 0.3f * t), 0.35f + 2.05f * t, 0.17f + 0.05f * r.Value(), 0f, i % 3 == 0 ? 1 : 0, false, bloom.Shade(0.85f + 0.25f * r.Value()));
        }
    }

    // A home's letter box on the wall, a newspaper sticking out of it
    static void LetterBox(TvShapeBuilder b, int k)
    {
        TvColor c = new[] { TvColor.Hex("#2f4a3c"), TvColor.Hex("#8f2f2a"), TvColor.Hex("#2b2e30"), TvColor.Hex("#3a5a78") }[k % 4];
        b.Finish = TvShapeBuilder.Paint;
        b.Box(-0.17f, -0.17f, 0f, 0.17f, 0.12f, 0.11f, c);
        Flat(b, new[] { -0.18f, 0.12f, 0.135f, 0.18f, 0.12f, 0.135f, 0.18f, 0.165f, 0f, -0.18f, 0.165f, 0f }, 0f, 0f, 0f, c.Shade(1.2f));
        b.Finish = 0f;
        b.Box(-0.18f, 0.105f, 0f, 0.18f, 0.12f, 0.135f, c.Shade(0.8f));
        b.Box(-0.10f, 0.04f, 0.109f, 0.10f, 0.055f, 0.113f, TvColor.Hex("#121212"));
        b.Box(-0.02f, -0.08f, 0.109f, 0.02f, -0.05f, 0.114f, Brass);
        if (k % 2 == 0) b.Limb(-0.10f, 0.10f, 0.06f, 0.03f, 0.23f, 0.07f, 0.032f, 0.032f, 8, Cream);
    }

    // A cat sitting on the step, its tail round its feet; looks along +z. The size of a real one
    static void Cat(TvShapeBuilder b, int k)
    {
        TvColor fur = new[] { TvColor.Hex("#a8652c"), TvColor.Hex("#2a2725"), TvColor.Hex("#8a8680"), TvColor.Hex("#d8d2c6"), TvColor.Hex("#5a4a3a") }[k % 5], pale = k % 5 == 1 ? fur : TvColor.Hex("#e8e0d2");
        b.Blob(0.10f, 0.95f, 1.35f, 1.1f, 0f, 0.13f, -0.03f, 0f, 1, false, fur);
        b.Blob(0.065f, 0.95f, 1.35f, 0.8f, 0f, 0.17f, 0.045f, 0f, 1, false, pale);
        foreach (float x in new[] { -0.035f, 0.035f }) { b.Limb(x, 0.16f, 0.06f, x, 0.015f, 0.085f, 0.024f, 0.018f, 7, fur); b.Blob(0.022f, 1f, 0.7f, 1.3f, x, 0.014f, 0.095f, 0f, 1, false, pale); }
        b.Blob(0.066f, 1.05f, 0.92f, 0.95f, 0f, 0.325f, 0.045f, 0f, 1, false, fur);
        b.Blob(0.030f, 1.1f, 0.7f, 0.8f, 0f, 0.305f, 0.098f, 0f, 1, false, pale);
        b.Blob(0.007f, 1.3f, 0.8f, 0.8f, 0f, 0.317f, 0.122f, 0f, 0, false, TvColor.Hex("#c27a70"));
        foreach (float s in new[] { -1f, 1f })
        {
            b.Triangle(s * 0.018f, 0.375f, 0.045f, s * 0.062f, 0.355f, 0.04f, s * 0.050f, 0.425f, 0.04f, 0f, 0.38f, -0.5f, fur);
            b.Triangle(s * 0.018f, 0.375f, 0.043f, s * 0.062f, 0.355f, 0.038f, s * 0.050f, 0.425f, 0.038f, 0f, 0.38f, 0.5f, fur);
            b.Blob(0.012f, 1f, 1.1f, 0.6f, s * 0.026f, 0.337f, 0.100f, 0f, 1, false, k % 2 == 0 ? TvColor.Hex("#b9a93a") : TvColor.Hex("#7fae5a"));
            b.Blob(0.006f, 0.6f, 1.6f, 0.6f, s * 0.026f, 0.337f, 0.107f, 0f, 0, false, TvColor.Hex("#121212"));
        }
        b.Bar(new[] { 0f, 0.04f, -0.12f, 0.10f, 0.025f, -0.09f, 0.135f, 0.022f, 0.0f, 0.10f, 0.022f, 0.09f, 0.03f, 0.022f, 0.125f }, new[] { 0.024f, 0.023f, 0.021f, 0.019f, 0.014f }, 6, fur);
    }

    // A hairdresser's striped pole
    static void BarberPole(TvShapeBuilder b)
    {
        b.Box(-0.04f, -0.34f, 0f, 0.04f, 0.34f, 0.02f, Iron);
        foreach (float y in new[] { -0.31f, 0.29f }) { b.Box(-0.015f, y, 0f, 0.015f, y + 0.025f, 0.12f, Iron); b.Finish = TvShapeBuilder.Metal; b.Tube(0.075f, 0.075f, 0.05f, y - 0.012f, 14, Steel, null, 0f, 1f, 0f, 0.13f); b.Blob(0.05f, 1f, 0.8f, 1f, 0f, y < 0f ? y - 0.02f : y + 0.045f, 0.13f, 0f, 1, false, Steel); b.Finish = 0f; }
        const int N = 18, M = 12;
        var v = new List<float>(); var f = new List<int>(); var c = new List<TvColor>();
        for (int j = 0; j <= M; j++)
            for (int i = 0; i < N; i++)
            {
                float a = (i + j) * 6.2831853f / N;
                v.Add((float)Math.Cos(a) * 0.058f); v.Add(-0.275f + 0.565f * j / M); v.Add(0.13f + (float)Math.Sin(a) * 0.058f);
                if (j == M) continue;
                f.AddRange(new[] { j * N + i, j * N + (i + 1) % N, (j + 1) * N + (i + 1) % N, (j + 1) * N + i });
                int s = i / 3 % 4;
                c.Add(s == 0 ? TvColor.Hex("#b3282c") : s == 2 ? TvColor.Hex("#2b5c9e") : White);
            }
        b.Finish = TvShapeBuilder.Paint; b.Smooth(v, f, c, 0f, 0f, 0.13f, null, 0.5f); b.Finish = 0f;
    }

    // Two pots by a door: box balls or flowers (in winter a small spruce with lights in one)
    static void DoorPots(TvShapeBuilder b, TvRandom r, int k, bool winter, bool far)
    {
        TvColor pot = k % 3 == 0 ? PotClay : k % 3 == 1 ? TvColor.Hex("#45484a") : TvColor.Hex("#c9c4b8");
        int n = far ? 6 : 14;
        b.Tube(0.13f, 0.18f, 0.32f, 0f, n, pot.Shade(0.85f), pot, 0f, 0.3f, 0f, 0.24f);
        if (!far) b.Tube(0.195f, 0.195f, 0.045f, 0.30f, n, pot, null, 0f, 1f, 0f, 0.24f);
        b.Tube(0.19f, 0f, 0.001f, 0.335f, n, TvColor.Hex("#3b2f25"), null, 0f, 1f, 0f, 0.24f);
        if (winter)
        {
            for (int i = 0; i < (far ? 3 : 6); i++)
            {
                float t = i / (far ? 2f : 5f), w = 0.30f * (1f - t) + 0.07f;
                b.Star(0f, 0.30f + t * 0.62f, 0.24f, far ? 2 : 4, w * 2f, 0.30f, 0.35f, TvAtlas.SpruceSpray, new TvColor(105, 114, 100), new TvColor(190, 198, 180), i * 0.7f, 0.02f);
            }
            if (!far) for (int i = 0; i < 16; i++) { float t = i / 16f, a = i * 2.4f, w = 0.25f * (1f - t) + 0.03f; b.Blob(0.014f, 1f, 1f, 1f, (float)Math.Cos(a) * w, 0.45f + t * 0.68f, 0.24f + (float)Math.Sin(a) * w, 0f, 0, false, Glow); }
        }
        else if (k % 2 == 0) LeafCrown(b, r, 0f, 0.56f, 0.24f, 0.22f, 0.22f, far ? 5 : 22, far ? 0.30f : 0.17f, TvAtlas.BroadLeaves, new TvColor(80, 88, 66), new TvColor(180, 186, 150));
        else FlowerBush(b, r, 0f, 0.33f, 0.24f, 0.22f, 0.36f, Blooms[k % Blooms.Length], far ? 0 : 14);
    }

    // Winter: spruce twigs in a swag over a door, with small warm lights, 1.6 m wide
    static void Garland(TvShapeBuilder b, TvRandom r, bool far)
    {
        int n = far ? 5 : 13;
        for (int i = 0; i < n; i++)
        {
            float u = -1f + 2f * i / (n - 1), x = u * 0.82f, y = 0.24f * u * u * (u * u < 0.99f ? 1f : 0.2f);
            b.Star(x, y - 0.10f, 0.06f, far ? 1 : 2, far ? 0.5f : 0.30f, 0.24f, 0.3f, TvAtlas.SpruceSpray, new TvColor(100, 110, 96), new TvColor(185, 194, 176), r.Value() * 3f, 0.03f);
            if (far) continue;
            b.Blob(0.016f, 1f, 1f, 1f, x + 0.03f, y + (r.Value() - 0.5f) * 0.12f, 0.13f, 0f, 0, false, Glow);
        }
        if (far) return;
        // a red bow in the middle
        foreach (float s in new[] { -1f, 1f }) { b.Blob(0.06f, 1.3f, 0.75f, 0.5f, s * 0.07f, 0.0f, 0.14f, 0f, 1, false, DeepRed); b.Limb(s * 0.02f, -0.02f, 0.14f, s * 0.06f, -0.20f, 0.13f, 0.022f, 0.028f, 5, DeepRed); }
        b.Blob(0.028f, 1f, 1f, 1f, 0f, 0f, 0.155f, 0f, 1, false, DeepRed.Shade(0.8f));
    }

    // ---- In the streets ----

    // A yellow box for letters on its post
    static void PostBox(TvShapeBuilder b, bool far)
    {
        TvColor yellow = TvColor.Hex("#d9a81c"), blue = TvColor.Hex("#28508c");
        b.Tube(0.035f, 0.035f, 0.75f, 0f, far ? 4 : 10, Steel);
        b.Finish = TvShapeBuilder.Paint;
        b.Box(-0.23f, 0.72f, -0.17f, 0.23f, 1.32f, 0.17f, yellow);
        // its rounded top
        var v = new List<float>(); var f = new List<int>(); var c = new List<TvColor>();
        int n = far ? 2 : 8;
        for (int i = 0; i <= n; i++) { float a = 3.14159f * i / n; foreach (float x in new[] { -0.24f, 0.24f }) { v.Add(x); v.Add(1.32f + (float)Math.Sin(a) * 0.11f); v.Add(-(float)Math.Cos(a) * 0.18f); } if (i < n) { f.AddRange(new[] { i * 2, i * 2 + 1, i * 2 + 3, i * 2 + 2 }); c.Add(yellow); } }
        b.Smooth(v, f, c, 0f, 1.2f, 0f, null, 0.5f);
        b.Finish = 0f;
        if (far) return;
        foreach (float s in new[] { -1f, 1f }) for (int i = 0; i < n; i++) b.Triangle(s * 0.24f, 1.32f, 0f, s * 0.24f, v[i * 6 + 1], v[i * 6 + 2], s * 0.24f, v[i * 6 + 7], v[i * 6 + 8], 0f, 1.35f, 0f, yellow.Shade(0.95f));
        b.Box(-0.15f, 1.20f, -0.176f, 0.15f, 1.225f, -0.168f, TvColor.Hex("#17181a"));
        b.Box(-0.17f, 1.225f, -0.19f, 0.17f, 1.245f, -0.168f, yellow.Shade(0.85f));
        b.Box(-0.13f, 0.92f, -0.175f, 0.13f, 1.12f, -0.168f, White);
        for (int i = 0; i < 4; i++) b.Box(-0.10f, 0.95f + i * 0.035f, -0.178f, 0.10f - (i % 2) * 0.05f, 0.962f + i * 0.035f, -0.174f, TvColor.Hex("#50565c"));
        // an envelope in blue
        b.Box(-0.075f, 0.79f, -0.175f, 0.075f, 0.88f, -0.168f, blue);
        Flat(b, new[] { -0.065f, 0.873f, -0.177f, 0.065f, 0.873f, -0.177f, 0.004f, 0.828f, -0.177f, -0.004f, 0.828f, -0.177f }, 0f, 0.85f, 0f, yellow);
    }

    // A board out on the pavement with today's coffee or lunch in chalk, on both its sides
    static void MenuBoard(TvShapeBuilder b, TvRandom r, int k)
    {
        TvColor wood = k % 2 == 0 ? TvColor.Hex("#8a5c34") : TvColor.Hex("#3a3d3c"), slate = TvColor.Hex("#232826");
        TvColor[] chalk = { TvColor.Hex("#e8e6dc"), TvColor.Hex("#e8b0a0"), TvColor.Hex("#e8d890"), TvColor.Hex("#a8d0c0") };
        foreach (float s in new[] { -1f, 1f })
        {
            // (each side leans in towards the other at its top)
            float Zt(float y) => s * (0.27f - 0.23f * y);
            void P(float x0, float y0, float x1, float y1, float off, TvColor c) =>
                Flat(b, new[] { x0, y0, Zt(y0) + s * off, x1, y0, Zt(y0) + s * off, x1, y1, Zt(y1) + s * off, x0, y1, Zt(y1) + s * off }, 0f, (y0 + y1) / 2f, 0f, c);
            foreach (float x in new[] { -0.29f, 0.29f }) Beam(b, x, 0f, Zt(0f), x, 1.05f, Zt(1.05f), 0.045f, 0.03f, wood);
            foreach (float y in new[] { 0.17f, 1.03f }) Beam(b, -0.31f, y, Zt(y), 0.31f, y, Zt(y), 0.03f, 0.05f, wood);
            P(-0.27f, 0.18f, 0.27f, 1.02f, 0.004f, slate);
            // the heading, a line under it, what there is and what it costs
            float m = -s;       // (reads from left to right from its own side)
            void Word(float x, float y, float len, float h, TvColor c) { for (float u = 0f; u < len; ) { float w = 0.016f + 0.018f * r.Value(); P(m * (x + u), y, m * (x + u + w), y + h * (0.6f + 0.4f * r.Value()), 0.008f, c); u += w + 0.009f; } }
            Word(-0.17f, 0.90f, 0.33f, 0.07f, chalk[2]);
            P(-0.2f, 0.872f, 0.2f, 0.879f, 0.008f, chalk[0]);
            for (int i = 0; i < 4; i++) { float y = 0.79f - i * 0.075f; Word(-0.22f, y, 0.20f + 0.08f * r.Value(), 0.036f, chalk[0]); Word(0.14f, y, 0.06f, 0.036f, chalk[1]); }
            // a drawing: a steaming cup, a cake or a fish
            void Dot(float x, float y, float rr, TvColor c, float sy = 1f) { for (int i = 0; i < 10; i++) { float a0 = i * 0.6283f, a1 = a0 + 0.6283f; float q0 = y + (float)Math.Sin(a0) * rr * sy, q1 = y + (float)Math.Sin(a1) * rr * sy; b.Triangle(m * x, y, Zt(y) + s * 0.009f, m * (x + (float)Math.Cos(a0) * rr), q0, Zt(q0) + s * 0.009f, m * (x + (float)Math.Cos(a1) * rr), q1, Zt(q1) + s * 0.009f, 0f, y, 0f, c); } }
            if (k % 3 == 0) { P(-0.07f, 0.28f, 0.07f, 0.38f, 0.008f, chalk[0]); Dot(0.085f, 0.335f, 0.034f, chalk[0]); Dot(0.085f, 0.335f, 0.02f, slate); P(-0.10f, 0.262f, 0.10f, 0.272f, 0.008f, chalk[0]); foreach (float x in new[] { -0.035f, 0.0f, 0.035f }) P(x - 0.005f, 0.40f, x + 0.005f, 0.455f, 0.008f, chalk[3]); }
            else if (k % 3 == 1) { P(-0.09f, 0.27f, 0.09f, 0.33f, 0.008f, chalk[1]); P(-0.09f, 0.335f, 0.09f, 0.37f, 0.008f, chalk[0]); Dot(0f, 0.395f, 0.024f, chalk[1]); P(-0.12f, 0.252f, 0.12f, 0.262f, 0.008f, chalk[0]); }
            else { Dot(-0.02f, 0.335f, 0.09f, chalk[3], 0.55f); b.Triangle(m * 0.05f, 0.335f, Zt(0.335f) + s * 0.009f, m * 0.13f, 0.39f, Zt(0.39f) + s * 0.009f, m * 0.13f, 0.28f, Zt(0.28f) + s * 0.009f, 0f, 0.33f, 0f, chalk[3]); Dot(-0.07f, 0.35f, 0.010f, slate); }
        }
    }

    // An electric scooter left on its stand, along x
    static void Scooter(TvShapeBuilder b, int k)
    {
        TvColor own = new[] { TvColor.Hex("#3aa08a"), TvColor.Hex("#d8702a"), TvColor.Hex("#8a4aa0") }[k % 3], dark = TvColor.Hex("#232628");
        foreach (float x in new[] { -0.45f, 0.45f })
        {
            var q = new float[42];
            for (int i = 0; i < 14; i++) { float a = i * 6.2831853f / 14f; q[i * 3] = x + (float)Math.Cos(a) * 0.092f; q[i * 3 + 1] = 0.115f + (float)Math.Sin(a) * 0.092f; q[i * 3 + 2] = 0f; }
            b.Bar(q, new[] { 0.023f }, 7, Rubber, true);
            DiscBoth(b, x, 0.115f, 0f, 0.075f, 12, Steel.Shade(0.8f));
        }
        b.Box(-0.33f, 0.11f, -0.085f, 0.28f, 0.155f, 0.085f, dark);
        b.Box(-0.30f, 0.155f, -0.075f, 0.24f, 0.16f, 0.075f, TvColor.Hex("#111213"));
        b.Finish = TvShapeBuilder.Paint;
        b.Box(-0.31f, 0.115f, -0.09f, 0.26f, 0.145f, 0.09f, own);
        b.Bar(new[] { 0.27f, 0.14f, 0f, 0.36f, 0.20f, 0f, 0.41f, 0.32f, 0f }, new[] { 0.03f }, 8, own);
        b.Bar(new[] { 0.45f, 0.115f, 0f, 0.415f, 0.26f, 0f, 0.33f, 1.10f, 0f }, new[] { 0.026f, 0.028f, 0.022f }, 9, own);
        b.Bar(new[] { -0.56f, 0.20f, 0f, -0.47f, 0.235f, 0f, -0.36f, 0.19f, 0f, -0.31f, 0.14f, 0f }, new[] { 0.018f, 0.03f, 0.03f, 0.02f }, 6, dark);
        b.Finish = 0f;
        b.Bar(new[] { 0.31f, 1.10f, -0.24f, 0.33f, 1.115f, -0.08f, 0.33f, 1.115f, 0.08f, 0.31f, 1.10f, 0.24f }, new[] { 0.013f }, 7, dark);
        foreach (float z in new[] { -1f, 1f }) b.Limb(0.312f, 1.10f, z * 0.13f, 0.308f, 1.10f, z * 0.25f, 0.018f, 0.018f, 8, TvColor.Hex("#101010"));
        b.Box(0.30f, 1.10f, -0.05f, 0.36f, 1.14f, 0.05f, dark);
        b.Finish = TvShapeBuilder.Pane;
        b.Blob(0.024f, 0.6f, 1f, 1f, 0.385f, 0.99f, 0f, 0f, 1, false, TvColor.Hex("#e8ece4")); b.Blob(0.016f, 0.6f, 0.8f, 1.4f, -0.565f, 0.205f, 0f, 0f, 1, false, TvColor.Hex("#b3201a"));
        b.Finish = 0f;
        b.Bar(new[] { -0.05f, 0.11f, 0.06f, -0.10f, 0.005f, 0.13f }, new[] { 0.009f }, 5, Steel);
    }

    // A round pillar with posters all round it under a copper dome
    static void AdColumn(TvShapeBuilder b, TvRandom r, int k, bool far)
    {
        TvColor green = TvColor.Hex("#2f4a3c");
        int n = far ? 10 : 24;
        b.Tube(0.62f, 0.60f, 0.35f, 0f, n, green); b.Tube(0.55f, 0.55f, 2.0f, 0.35f, n, TvColor.Hex("#c9c2b0"));
        b.Tube(0.64f, 0.64f, 0.10f, 2.35f, n, green); b.Tube(0.70f, 0.66f, 0.06f, 2.45f, n, green.Shade(1.2f));
        float[] rr = { 0.66f, 0.55f, 0.33f, 0.10f, 0.05f }, yy = { 2.51f, 2.68f, 2.84f, 2.92f, 3.02f };
        for (int i = 0; i < 4; i++) b.Tube(rr[i], rr[i + 1], yy[i + 1] - yy[i], yy[i], n, Copper.Shade(0.9f + 0.05f * i));
        b.Blob(0.08f, 1f, 1f, 1f, 0f, 3.08f, 0f, 0f, 1, false, Brass);
        // The posters: bent sheets, each its own colours and picture
        TvColor[] paper = { TvColor.Hex("#c9482e"), TvColor.Hex("#e8c24a"), TvColor.Hex("#2f6f86"), TvColor.Hex("#e9e2d0"), TvColor.Hex("#3a7a4a"), TvColor.Hex("#7a3a6a"), TvColor.Hex("#e8843a") };
        const int Sheets = 6;
        for (int s = 0; s < Sheets; s++)
        {
            float a0 = s * 6.2831853f / Sheets + 0.06f, a1 = (s + 1) * 6.2831853f / Sheets - 0.06f, y0 = 0.55f + 0.05f * r.Value(), y1 = 2.2f - 0.08f * r.Value();
            TvColor bg = paper[(s * 2 + k) % paper.Length], ink = paper[(s * 2 + k + 3) % paper.Length], white = TvColor.Hex("#efe9da");
            void Sheet(float u0, float v0, float u1, float v1, float off, TvColor c)
            {
                int parts = Math.Max(1, (int)((u1 - u0) * (far ? 2 : 4) + 0.99f));
                for (int i = 0; i < parts; i++)
                {
                    float p0 = a0 + (a1 - a0) * (u0 + (u1 - u0) * i / parts), p1 = a0 + (a1 - a0) * (u0 + (u1 - u0) * (i + 1) / parts), q = 0.552f + off, h0 = y0 + (y1 - y0) * v0, h1 = y0 + (y1 - y0) * v1;
                    float ca = (float)Math.Cos(p0) * q, sa = (float)Math.Sin(p0) * q, cb = (float)Math.Cos(p1) * q, sb = (float)Math.Sin(p1) * q;
                    Flat(b, new[] { ca, h0, sa, cb, h0, sb, cb, h1, sb, ca, h1, sa }, 0f, (h0 + h1) / 2f, 0f, c);
                }
            }
            Sheet(0f, 0f, 1f, 1f, 0.006f, bg);
            if (far) { Sheet(0.15f, 0.35f, 0.85f, 0.75f, 0.02f, ink); continue; }
            Sheet(0.08f, 0.84f, 0.92f, 0.94f, 0.012f, white);
            for (int i = 0; i < 3; i++) Sheet(0.12f, 0.06f + i * 0.055f, 0.55f + 0.3f * r.Value(), 0.085f + i * 0.055f, 0.012f, white);
            switch ((s + k) % 4)
            {
                case 0:     // an orienteering flag: the next competition
                    for (int i = 0; i < 8; i++) { Sheet(0.22f + i * 0.07f, 0.34f, 0.22f + (i + 1) * 0.07f, 0.34f + 0.40f * (i + 0.5f) / 8f, 0.014f, TvColor.Hex("#e8641b")); Sheet(0.22f + i * 0.07f, 0.34f + 0.40f * (i + 0.5f) / 8f, 0.22f + (i + 1) * 0.07f, 0.74f, 0.014f, white); }
                    break;
                case 1:     // hills under a sun
                    Sheet(0.55f, 0.60f, 0.78f, 0.74f, 0.014f, TvColor.Hex("#f0d060"));
                    for (int i = 0; i < 8; i++) Sheet(0.08f + i * 0.105f, 0.30f, 0.08f + (i + 1) * 0.105f, 0.44f + 0.09f * (float)Math.Sin(i * 1.1f), 0.016f, i % 2 == 0 ? ink : ink.Shade(0.9f));
                    break;
                case 2:     // a stage with its curtains
                    for (int i = 0; i < 4; i++) { Sheet(0.10f + i * 0.05f, 0.32f + i * 0.03f, 0.145f + i * 0.05f, 0.78f, 0.014f, ink.Shade(1f - 0.12f * (i % 2))); Sheet(0.855f - i * 0.05f, 0.32f + i * 0.03f, 0.90f - i * 0.05f, 0.78f, 0.014f, ink.Shade(1f - 0.12f * (i % 2))); }
                    Sheet(0.44f, 0.36f, 0.56f, 0.56f, 0.014f, white); Sheet(0.46f, 0.57f, 0.54f, 0.64f, 0.014f, white);
                    break;
                default:    // big stripes
                    for (int i = 0; i < 5; i++) Sheet(0.12f, 0.32f + i * 0.09f, 0.88f - i * 0.12f, 0.37f + i * 0.09f, 0.014f, i % 2 == 0 ? ink : white);
                    break;
            }
        }
    }

    // A town clock on an iron post, four faces that glow at night
    static void Clock(TvShapeBuilder b)
    {
        b.Tube(0.16f, 0.13f, 0.45f, 0f, 12, Iron); b.Tube(0.13f, 0.07f, 0.12f, 0.45f, 12, LampGreen); b.Tube(0.065f, 0.05f, 2.4f, 0.55f, 10, LampGreen);
        foreach (float y in new[] { 0.95f, 2.75f }) b.Tube(0.085f, 0.085f, 0.06f, y, 12, Iron);
        b.Tube(0.05f, 0.20f, 0.14f, 2.92f, 12, LampGreen);
        b.Box(-0.27f, 3.05f, -0.27f, 0.27f, 3.63f, 0.27f, LampGreen);
        b.Box(-0.31f, 3.60f, -0.31f, 0.31f, 3.66f, 0.31f, Iron);
        b.Tube(0.38f, 0.06f, 0.20f, 3.66f, 4, Copper); b.Tube(0.03f, 0f, 0.22f, 3.84f, 6, Brass); b.Blob(0.045f, 1f, 1f, 1f, 0f, 3.88f, 0f, 0f, 1, false, Brass);
        for (int s = 0; s < 4; s++)
        {
            float c = s == 0 ? 1f : s == 2 ? -1f : 0f, q = s == 1 ? 1f : s == 3 ? -1f : 0f;
            // (a place on this face: u to the right, w up from its middle, off out from it)
            void Quad4(float u0, float w0, float u1, float w1, float u2, float w2, float u3, float w3, float off, TvColor col)
            {
                float o = 0.272f + off;
                float X(float u) => c * o - q * u; float Zz(float u) => q * o + c * u;
                Flat(b, new[] { X(u0), 3.34f + w0, Zz(u0), X(u1), 3.34f + w1, Zz(u1), X(u2), 3.34f + w2, Zz(u2), X(u3), 3.34f + w3, Zz(u3) }, 0f, 3.34f, 0f, col);
            }
            const int N = 18;
            for (int i = 0; i < N; i++)
            {
                float a0 = i * 6.2831853f / N, a1 = (i + 1) * 6.2831853f / N, x0 = (float)Math.Cos(a0), y0 = (float)Math.Sin(a0), x1 = (float)Math.Cos(a1), y1 = (float)Math.Sin(a1);
                Quad4(0f, 0f, x0 * 0.225f, y0 * 0.225f, x1 * 0.225f, y1 * 0.225f, 0f, 0f, 0.002f, Glow);
                Quad4(x0 * 0.225f, y0 * 0.225f, x0 * 0.25f, y0 * 0.25f, x1 * 0.25f, y1 * 0.25f, x1 * 0.225f, y1 * 0.225f, 0.006f, Brass);
            }
            for (int i = 0; i < 12; i++) { float a = i * 0.5235988f, x = (float)Math.Cos(a), y = (float)Math.Sin(a), w = i % 3 == 0 ? 0.011f : 0.006f; Quad4(x * 0.17f - y * w, y * 0.17f + x * w, x * 0.17f + y * w, y * 0.17f - x * w, x * 0.21f + y * w, y * 0.21f - x * w, x * 0.21f - y * w, y * 0.21f + x * w, 0.004f, Iron); }
            void Hand(float a, float l, float w, float off) { float x = (float)Math.Cos(a), y = (float)Math.Sin(a); Quad4(-x * 0.03f - y * w, -y * 0.03f + x * w, -x * 0.03f + y * w, -y * 0.03f - x * w, x * l + y * w * 0.4f, y * l - x * w * 0.4f, x * l - y * w * 0.4f, y * l + x * w * 0.4f, off, Iron); }
            // (ten to eleven: the first start)
            Hand(s % 2 == 0 ? 2.18f : 2.18f, 0.12f, 0.013f, 0.007f); Hand(2.618f, 0.185f, 0.009f, 0.010f);
        }
    }

    // A grey-green cabinet for the electricity, with what people have stuck on it
    static void Cabinet(TvShapeBuilder b, TvRandom r, int k)
    {
        TvColor c = k % 3 == 0 ? TvColor.Hex("#8a918c") : k % 3 == 1 ? TvColor.Hex("#4a5a50") : TvColor.Hex("#a39d8f");
        b.Box(-0.50f, 0f, -0.17f, 0.50f, 0.12f, 0.17f, TvColor.Hex("#7a7873"));
        b.Box(-0.48f, 0.12f, -0.16f, 0.48f, 1.12f, 0.16f, c);
        b.Box(-0.52f, 1.12f, -0.20f, 0.52f, 1.17f, 0.20f, c.Shade(0.85f));
        b.Box(-0.004f, 0.16f, -0.163f, 0.004f, 1.09f, -0.158f, c.Shade(0.45f));
        foreach (float x in new[] { -0.04f, 0.04f }) b.Box(x - 0.012f, 0.58f, -0.185f, x + 0.012f, 0.70f, -0.158f, Iron);
        for (int s = 0; s < 2; s++) for (int i = 0; i < 5; i++) b.Box(s == 0 ? -0.42f : 0.10f, 0.22f + i * 0.035f, -0.163f, s == 0 ? -0.10f : 0.42f, 0.235f + i * 0.035f, -0.158f, c.Shade(0.6f));
        // the yellow warning
        b.Triangle(0.20f, 0.90f, -0.164f, 0.34f, 0.90f, -0.164f, 0.27f, 1.02f, -0.164f, 0.27f, 0.95f, 0f, TvColor.Hex("#e0b31c"));
        b.Triangle(0.255f, 0.955f, -0.166f, 0.285f, 0.965f, -0.166f, 0.262f, 0.91f, -0.166f, 0.27f, 0.95f, 0f, Iron);
        TvColor[] own = { TvColor.Hex("#c9482e"), TvColor.Hex("#3a86a8"), TvColor.Hex("#e8e2d0"), TvColor.Hex("#5a9a4a"), TvColor.Hex("#d0609a") };
        for (int i = 0; i < 6; i++)
        {
            float x = -0.42f + 0.33f * r.Value() + (i % 2) * 0.46f, y = 0.48f + 0.36f * r.Value(), w = 0.03f + 0.03f * r.Value(), h = 0.025f + 0.03f * r.Value(), t = (r.Value() - 0.5f) * 0.03f, z = -0.1625f - i * 0.0006f;
            if (Math.Abs(x) < 0.07f) continue;
            Flat(b, new[] { x - w, y - h - t, z, x + w, y - h + t, z, x + w, y + h + t, z, x - w, y + h - t, z }, 0f, y, 0f, own[(i + k) % own.Length]);
            Flat(b, new[] { x - w * 0.6f, y - h * 0.3f - t * 0.6f, z - 0.0004f, x + w * 0.6f, y - h * 0.3f + t * 0.6f, z - 0.0004f, x + w * 0.6f, y + h * 0.4f + t * 0.6f, z - 0.0004f, x - w * 0.6f, y + h * 0.4f - t * 0.6f, z - 0.0004f }, 0f, y, 0f, own[(i + k + 2) % own.Length]);
        }
    }

    // Some pigeons on the paving, pecking about something somebody dropped
    static void Pigeons(TvShapeBuilder b, TvRandom r)
    {
        for (int i = 0; i < 6; i++)
        {
            float a = i * 1.05f + 0.5f * r.Value(), d = 0.35f + 0.55f * r.Value(), x = (float)Math.Cos(a) * d, z = (float)Math.Sin(a) * d, t = a + 3.14f + (r.Value() - 0.5f) * 1.6f, c = (float)Math.Cos(t), s = (float)Math.Sin(t);
            bool pecks = i % 3 != 0;
            TvColor body = i % 5 == 4 ? TvColor.Hex("#d8d4cc") : TvColor.Hex("#7f8790").Shade(0.85f + 0.3f * r.Value()), neck = i % 5 == 4 ? body : TvColor.Hex("#3f6a5c");
            float hy = pecks ? 0.055f : 0.215f, hd = pecks ? 0.15f : 0.085f;
            b.Limb(x - c * 0.09f, 0.125f, z - s * 0.09f, x + c * 0.01f, 0.12f, z + s * 0.01f, 0.03f, 0.056f, 8, body);
            b.Limb(x + c * 0.01f, 0.12f, z + s * 0.01f, x + c * 0.07f, 0.125f, z + s * 0.07f, 0.056f, 0.034f, 8, body);
            b.Limb(x - c * 0.19f, 0.105f, z - s * 0.19f, x - c * 0.08f, 0.125f, z - s * 0.08f, 0.018f, 0.032f, 6, body.Shade(0.6f));
            b.Limb(x + c * 0.055f, 0.13f, z + s * 0.055f, x + c * hd, hy, z + s * hd, 0.036f, 0.020f, 7, neck);
            b.Blob(0.025f, 1f, 1f, 1f, x + c * hd, hy, z + s * hd, 0f, 1, false, body.Shade(0.8f));
            b.Limb(x + c * (hd + 0.015f), hy, z + s * (hd + 0.015f), x + c * (hd + 0.05f), hy - (pecks ? 0.03f : 0.008f), z + s * (hd + 0.05f), 0.008f, 0.002f, 4, TvColor.Hex("#3a3634"));
            foreach (float q in new[] { -1f, 1f }) b.Bar(new[] { x - s * 0.022f * q, 0.08f, z + c * 0.022f * q, x - s * 0.026f * q, 0.005f, z + c * 0.026f * q, x - s * 0.028f * q + c * 0.03f, 0.004f, z + c * 0.028f * q + s * 0.03f }, new[] { 0.005f }, 4, TvColor.Hex("#b3564a"));
        }
        // the crumbs of a bun
        for (int i = 0; i < 9; i++) b.Blob(0.008f + 0.008f * r.Value(), 1f, 0.6f, 1f, (r.Value() - 0.5f) * 0.4f, 0.005f, (r.Value() - 0.5f) * 0.4f, 0f, 0, false, TvColor.Hex("#d0a468"));
    }
}

public partial class TvWorldBuilder
{
    static TvShape DetailShape(TvCityShapes.Detail what, int look) => detailShapes.GetOrAdd((int)what * 64 + look, k => TvCityShapes.TownDetail((TvCityShapes.Detail)(k / 64), k % 64));
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, TvShape> detailShapes = new System.Collections.Concurrent.ConcurrentDictionary<int, TvShape>();

    // What hangs on a house's walls and stands by its doors; the windows and doors are where Facade draws them (PlanOf)
    void HouseThings(HouseOutline o)
    {
        if (o.kind == TvCityShapes.Kind.Hall || o.kind == TvCityShapes.Kind.School || IsLandmark(o)) return;
        bool flats = o.kind == TvCityShapes.Kind.Apartments, villa = o.kind == TvCityShapes.Kind.Villa;
        int winter = input.snow ? 32 : 0;
        int flags = 0;
        foreach (HouseSeg sg in o.rings[0])
        {
            float dx = sg.bx - sg.ax, dz = sg.bz - sg.az, len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (sg.other > 0 || len < 1.9f) continue;
            float ux = dx / len, uz = dz / len;
            var w = new Wall { sg = sg, ux = ux, uz = uz, nx = uz, nz = -ux, len = len };
            WallPlan p = PlanOf(o, w);
            if (p.count < 1) continue;
            float yaw = (float)Math.Atan2(w.nx, w.nz), foot = o.baseY + o.plinth, upper = UpperFloor(o);
            float first = o.floors == 1 ? o.top : foot + GroundFloor(o);
            int e = KeyE(sg.ax), n = KeyN(sg.az);
            float Hash(int k, int salt) => TvRandom.Hash(e * 5 + k * 13 + salt, n * 3 - k * 7 + salt * 5);
            void Hang(TvCityShapes.Detail what, int look, float u, float y) => TownThing(DetailShape(what, look), sg.ax + ux * u, y, sg.az + uz * u, 1f, 1f, 1f, yaw);
            // How high something at u, out from the wall, hangs over the ground
            float Over(float u, float y, float reach) => y - Math.Max(H(sg.ax + ux * u + w.nx * 0.3f, sg.az + uz * u + w.nz * 0.3f), H(sg.ax + ux * u + w.nx * reach, sg.az + uz * u + w.nz * reach));

            // ---- By the door ----
            if (p.door >= 0)
            {
                float u = p.step * (p.door + 0.5f), wide = Math.Min(DoorWide(o), p.step - 0.1f), high = DoorHigh(o), side = Hash(1, 3) < 0.5f ? -1f : 1f;
                bool Room(float at) => at > 0.15f && at < len - 0.15f && Math.Abs(at - u) < p.step * 0.5f + 0.25f;
                float beside = u + side * (wide / 2f + 0.34f), other = u - side * (wide / 2f + 0.34f);
                if (Room(beside)) Hang(TvCityShapes.Detail.Lantern, Old ? 0 : o.look & 1, beside, foot + Math.Min(2.15f, high - 0.1f));
                if (Room(other)) Hang(TvCityShapes.Detail.Number, (e * 3 + n * 7 + o.look & 0xffff) % 24, other, foot + 1.85f);
                if (Room(other) && (o.row || villa) && Hash(2, 5) < 0.7f) Hang(TvCityShapes.Detail.LetterBox, o.look & 3, other, foot + 1.15f);
                if (input.snow && !Old && Hash(3, 7) < 0.45f && first > foot + high + 0.55f && !flats && !o.row) Hang(TvCityShapes.Detail.Garland, 0, u, foot + high + 0.22f);
                // On the ground: a pot on one side or both, a rose on its trellis, a cat on the step
                float gy = H(sg.ax + ux * beside + w.nx * 0.25f, sg.az + uz * beside + w.nz * 0.25f);
                bool level = Math.Abs(gy - foot) < 0.8f && Math.Abs(H(sg.ax + ux * other + w.nx * 0.25f, sg.az + uz * other + w.nz * 0.25f) - gy) < 0.12f;
                float px = sg.ax + ux * u + w.nx * 0.8f, pz = sg.az + uz * u + w.nz * 0.8f;
                if (level && !NearFlag(px, pz, 3f) && TownLineDist(px, pz, 1) > 3f && StairDist(px, pz) > 1.5f)
                {
                    float pick = Hash(4, 11);
                    int kind = (int)(Hash(5, 13) * 6f);
                    if (pick < 0.45f && Room(beside)) Hang(TvCityShapes.Detail.DoorPots, kind + winter, beside, gy);
                    if (pick < 0.25f && Room(other)) Hang(TvCityShapes.Detail.DoorPots, kind + winter, other, gy);
                    else if (pick > 0.62f && pick < 0.84f && !input.snow && !flats && (villa || o.row || Old) && first > foot + 2.5f && Room(other - side * 0.05f)) Hang(TvCityShapes.Detail.Rose, o.look & 3, other - side * 0.05f, gy);
                }
                if (Hash(6, 17) < 0.10f && !flats)
                {
                    float cu = u + side * wide * 0.30f;
                    TownThing(DetailShape(TvCityShapes.Detail.DoorCat, (int)(Hash(7, 19) * 5f)), sg.ax + ux * cu + w.nx * 0.27f, foot + 0.01f, sg.az + uz * cu + w.nz * 0.27f, 1f, 1f, 1f, yaw + side * -0.35f);
                }
            }

            // ---- The shops: a sign on an iron arm ----
            if (p.shops)
            {
                int at = -1;
                for (int k = 0; k < p.count; k++)
                {
                    if (k == p.door || p.step < 2.3f || k / 2 == at) continue;
                    at = k / 2;
                    int sells = TvTownAtlas.SellsOf(ShopWord(w, at));
                    float u = Math.Max(0.45f, p.step * k + 0.06f), y = first + 0.32f;
                    if (o.floors == 1 && !o.flat) continue;
                    if (Over(u, y, 0.9f) < 3.0f || Hash(k, 23) > 0.75f) continue;
                    Hang(TvCityShapes.Detail.HangingSign, sells, u, o.floors == 1 ? first - 0.55f : y);
                    if (sells == 7) Hang(TvCityShapes.Detail.BarberPole, 0, Math.Min(len - 0.2f, p.step * (k + 1) - 0.02f), foot + 1.95f);
                }
            }

            // ---- The storeys above: flower boxes under some of the windows, and a flag ----
            if (o.floors > 1 && !(flats && !p.street))
            {
                float dressed = Hash(8, 29);       // (some houses have them in every window, most in none)
                float share = dressed < 0.16f ? 0.95f : dressed < 0.42f ? 0.35f : 0f;
                int flowers = o.look * 3 + 1 & 7;
                var (style, _) = WindowLook(o);
                bool small = Old && p.street && p.step >= 1.6f && len >= 3f;       // (there some windows open on a balcony)
                if (!small && p.step >= 1.5f && !(flats && p.step >= 2f && !p.street))
                    for (int f = 1; f < Math.Min(o.floors, 4); f++)
                        for (int k = 0; k < p.count; k++)
                        {
                            float y = first + upper * (f - 1) + TvTownAtlas.SillOf(style) - 0.24f, u = p.step * (k + 0.5f);
                            if (Hash(k * 7 + f, 31) > share || Over(u, y, 0.4f) < 2.5f) continue;
                            Hang(TvCityShapes.Detail.FlowerBox, flowers + winter, u, y);
                        }
                if (p.street && !Old && flags == 0 && len > 5f && Hash(9, 37) < 0.09f)
                {
                    int k = p.count / 2;
                    float u = Math.Max(0.5f, p.step * k), y = first + 0.55f;
                    if (k > 0 && Over(u, y, 1.4f) > 3.4f) { Hang(TvCityShapes.Detail.Flag, o.look & 15, u, y); flags++; }
                }
            }
        }
    }
}
