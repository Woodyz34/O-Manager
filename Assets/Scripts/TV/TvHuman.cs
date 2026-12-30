using System;
using System.Collections.Generic;

// One human body for everyone in the 3D views (2026-11-25, Anders: "the same type of person for the runners and the
// people in the sprint town, as human as possible, with human shapes").
//
// Since 2026-12-23 (Anders: nicer people, but no more work for the computer) the bodies, faces, hair, clothes and shoes
// are real sculpted ones (TvPeopleData.cs, Resources/People), in four levels of detail; before that they were put
// together here from rings and ellipsoids. A Look says who a person is and what they wear, Make dresses the body.
// Every corner of the skin hangs on one or two of 16 bones; a pose (Rig: where the joints are) moves the bones and
// the skin follows smoothly through the knees, elbows, hips and shoulders (linear blend skinning).
//  - TvStickFigure (the runners) hands the mesh and its bones to Unity's SkinnedMeshRenderer and moves the bones
//    every frame;
//  - TvCityShapes.Figure (the town's people) skins a few frames of each animation here (Posed) and keeps them as
//    plain meshes.
// Plain C# (no Unity), so the preview harness can draw it too. Faces +z with +x to the right; y up; metres.
public struct V3
{
    public float x, y, z;
    public V3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
    public static V3 operator +(V3 a, V3 b) => new V3(a.x + b.x, a.y + b.y, a.z + b.z);
    public static V3 operator -(V3 a, V3 b) => new V3(a.x - b.x, a.y - b.y, a.z - b.z);
    public static V3 operator -(V3 a) => new V3(-a.x, -a.y, -a.z);
    public static V3 operator *(V3 a, float s) => new V3(a.x * s, a.y * s, a.z * s);
    public static V3 operator *(float s, V3 a) => new V3(a.x * s, a.y * s, a.z * s);
    public static V3 operator /(V3 a, float s) => new V3(a.x / s, a.y / s, a.z / s);
    public static float Dot(V3 a, V3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
    public static V3 Cross(V3 a, V3 b) => new V3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    public float Length => (float)Math.Sqrt(x * x + y * y + z * z);
    public V3 Normalized { get { float l = Length; return l > 1e-8f ? this / l : new V3(0f, 1f, 0f); } }
    public static V3 Lerp(V3 a, V3 b, float t) => a + (b - a) * t;
    public static V3 ProjectOnPlane(V3 v, V3 n) => v - n * Dot(v, n);
    public static readonly V3 Up = new V3(0f, 1f, 0f), Right = new V3(1f, 0f, 0f), Fwd = new V3(0f, 0f, 1f);
}

public static class TvHuman
{
    public const int Pelvis = 0, Spine = 1, Neck = 2, Head = 3, ThighL = 4, ThighR = 5, ShinL = 6, ShinR = 7, FootL = 8, FootR = 9,
        UpperL = 10, UpperR = 11, ForeL = 12, ForeR = 13, HandL = 14, HandR = 15,
        HalfL = 16, HalfR = 17, LowerL = 18, LowerR = 19,   // half way over the shoulder, the upper arm by the elbow
        Tail = 20, BoneCount = 21;                          // a ponytail or a braid (2026-12-30)

    // The levels of detail: a runner close by (about 11 000 triangles), one of the town's people close by, somewhat
    // further off (2 800), far away (1 200), and one of a crowd some 40 pixels tall (600)
    public const int Close = 0, Town = 1, Mid = 2, Far = 3, Crowd = 4, Levels = 5;

    // Who the person is and what they wear
    public class Look
    {
        public bool female, child;
        public float height = 1.78f, girth = 1f;
        public TvColor skin = TvColor.Hex("#e6b590"), hair = TvColor.Hex("#6b4a2e"), eyes = TvColor.Hex("#5f7f93");
        public TvColor top = TvColor.Hex("#3a6ea5"), top2 = TvColor.Hex("#24476e"), bottom = TvColor.Hex("#2b2e36");
        public TvColor shoe = TvColor.Hex("#e8e6e0"), sole = TvColor.Hex("#3a3a3a"), sock = TvColor.Hex("#2b2e36");
        public float sockHigh;        // socks (or gaiters) this high up the leg (metres; 0 none)
        public int sleeves = 2;       // 1 short, 2 long
        public int legs;              // 0 long trousers or tights, 1 shorts, 2 a skirt
        public TvColor skirt = TvColor.Hex("#5a3a5a");
        public string hairPiece = "short";   // short, swept, messy, side, crop, fade, curly, long, pony, high, bun, bob, bangs, braid, braids, french
        public string topPiece = "shirt";    // shirt (a sports top), tee, buttoned, jacket
        public int design;            // the sports top's pattern: 0 plain, 1 chevron, 2 a sweep, 3 side panels, 4 bands
        public int number = -1;       // the number on the bib (0-999), or -1 for no bib
        public float beard;           // 0 none .. 1 full
        public bool suit;             // an orienteering suit: patterned top, tights, studded shoes
        public bool leather;          // leather shoes, not trainers
        // For the season (TvPeopleSeason): what is on the head and round the neck, and how thick the jacket is (metres)
        public TvPeopleSeason.Hat hat;
        public TvColor hatColor, hatBand, scarfColor, gloveColor;
        public bool scarf, gloves, shades;
        public float puff;
        public float[] face;          // the morphs (TvPeopleData.Morphs), about -1 .. 1 each
    }

    // Where the joints are. [0] left, [1] right.
    public class Rig
    {
        public V3 hip, waist, chest, neckTop;     // down the middle: between the hip joints, waist, between the shoulders, top of the neck
        public V3 right = V3.Right;               // the hips' right
        public V3 chestRight = V3.Right;          // the shoulders' right (they turn against the hips when running)
        public V3 headFwd = V3.Fwd, headUp = V3.Up;
        public V3[] hipJ = new V3[2], knee = new V3[2], ankle = new V3[2], toe = new V3[2];
        public V3[] shoulder = new V3[2], elbow = new V3[2], wrist = new V3[2], hand = new V3[2];
        public V3 tail = -V3.Up, tailAt;          // the way a ponytail hangs, and where it begins, from the top of the neck (right, up, ahead)
        public float rollL, rollR;                // the hand turned about the forearm (radians; + turns the palm down or forwards)

        public Rig Copy()
        {
            var r = (Rig)MemberwiseClone();
            r.hipJ = (V3[])hipJ.Clone(); r.knee = (V3[])knee.Clone(); r.ankle = (V3[])ankle.Clone(); r.toe = (V3[])toe.Clone();
            r.shoulder = (V3[])shoulder.Clone(); r.elbow = (V3[])elbow.Clone(); r.wrist = (V3[])wrist.Clone(); r.hand = (V3[])hand.Clone();
            return r;
        }
    }

    // A bone: where it starts and which way it lies (y along the bone, z its front, x = y cross z)
    public struct Frame { public V3 o, x, y, z; }

    // A dressed body, standing in its rest pose
    public class Body
    {
        public Look look;
        public Rig rest;
        public Frame[] restFrames;
        // Proportions
        public float kb, thigh, shin, upper, fore, handLen, footLen;
        TvPeopleData.Figure figure;
        List<TvPeopleData.Worn> worn;
        readonly TvPeopleData.Skin[] skins = new TvPeopleData.Skin[Levels];

        public Body(Look look)
        {
            this.look = look;
            figure = TvPeopleData.Figures[look.child ? "child" : look.female ? "woman" : "man"];
            rest = RestRig(look, figure);
            if (figure.levels[0].TryGetValue("hair_" + look.hairPiece, out TvPeopleData.Piece hair) && hair.tail.y > 0f) rest.tailAt = hair.tail * look.height - rest.neckTop;
            restFrames = Frames(rest);
            kb = rest.neckTop.y / 1.565f;                 // everything below the top of the neck, against a man of 1.78
            thigh = (rest.knee[0] - rest.hipJ[0]).Length;
            shin = (rest.ankle[0] - rest.knee[0]).Length;
            upper = (rest.elbow[0] - rest.shoulder[0]).Length;
            fore = (rest.wrist[0] - rest.elbow[0]).Length;
            handLen = (rest.hand[0] - rest.wrist[0]).Length;
            footLen = (rest.toe[0] - rest.ankle[0]).Length;
            worn = Wears(look);
        }

        // The skin in a level of detail, made when first asked for (any thread)
        public TvPeopleData.Skin Skin(int level)
        {
            lock (skins)
            {
                if (skins[level] == null)
                    skins[level] = TvPeopleSeason.Add(TvPeopleData.Dress(figure, worn, look.face, look.height, p => PieceLevel(level, p)), look, rest, level);
                return skins[level];
            }
        }

        // Only the hands, the way they hold something, and where they start in Skin(level) (TvHandGrip)
        public TvPeopleData.Skin Holding(string what, int level, out int first)
        {
            Func<string, int> at = p => PieceLevel(level, p);
            first = TvPeopleData.Before(figure, worn, "hands", at);
            int hold = TvPeopleData.MorphIndex(what);
            if (first < 0 || hold < 0) return null;
            var face = (float[])look.face.Clone();
            for (int k = TvPeopleData.FirstHold; k < face.Length; k++) face[k] = k == hold ? 1f : 0f;
            return TvPeopleData.Dress(figure, worn.FindAll(w => w.piece == "hands"), face, look.height, at);
        }
    }

    // The town's people close by: the head as a runner's, the rest simpler
    static int PieceLevel(int level, string piece)
    {
        if (level == Close) return 0;
        if (level == Town) return piece == "head" || piece == "eyes" ? 0 : 1;
        return level == Mid ? 1 : level == Far ? 2 : 3;
    }

    // The pieces a person of a look is dressed in
    static List<TvPeopleData.Worn> Wears(Look l)
    {
        var list = new List<TvPeopleData.Worn>();
        void Add(string piece, TvColor a, TvColor b, string sheet = null, float beard = 0f, bool cloth = false, float puff = 0f, bool under = false)
            => list.Add(new TvPeopleData.Worn { piece = piece, a = a, b = b, sheet = sheet, beard = beard, cloth = cloth, puff = puff, under = under });
        TvColor brow = l.hair.Shade(0.8f);
        Add("head", l.skin, brow, null, l.child || l.female ? 0f : l.beard, under: true);
        Add("eyes", TvColor.Hex("#ece7e0"), l.eyes);
        Add("hands", l.gloves ? l.gloveColor : l.skin, l.gloves ? l.gloveColor : l.skin.Lerp(TvColor.Hex("#f0c6b9"), 0.55f), cloth: l.gloves);   // (the second: the nails)
        Add("hair_" + l.hairPiece, l.hair, l.hair);
        if (l.sleeves == 2)
        {
            if (l.topPiece == "shirt") Add("shirt", l.top, l.top2, "shirt" + l.design);
            else Add(l.topPiece, l.top, l.top2, puff: l.puff);
        }
        else
        {
            if (l.topPiece == "tee") Add("tee", l.top, l.top2);
            else Add("shirtshort", l.top, l.top2, "shirt" + l.design);
            Add("arms", l.skin, l.skin, under: true);
        }
        if (l.legs == 0) Add(l.suit ? "tights" : "jeans", l.bottom, l.suit ? l.top : l.bottom, under: true);
        else
        {
            if (l.legs == 1) Add("shorts", l.bottom, l.suit ? l.top : l.bottom, puff: l.suit ? 0f : 0.008f, under: true);   // (or a sitting thigh comes through)
            else Add("skirt", l.skirt, l.skirt);
            Add(l.sockHigh > 0.2f ? "thighs" : "legs", l.skin, l.skin);
            if (l.sockHigh > 0.2f) Add("socks", l.sock, l.sock);
        }
        if (l.number >= 0)
            for (int k = 0; k < 3; k++)
                list.Add(new TvPeopleData.Worn { piece = "bib" + k, a = TvColor.Hex("#f4f2ea"), b = TvColor.Hex("#1f3d2b"), cell = l.number / (k == 0 ? 100 : k == 1 ? 10 : 1) % 10 });
        Add(l.leather ? "leather" : "trainers", l.shoe, l.sole);
        if (l.legs != 0) Add("ankles", l.sock, l.sock, puff: l.sockHigh > 0.2f ? -0.012f : 0f);   // (inside the long socks)
        return list;
    }

    // ---- The rest pose ----

    static Rig RestRig(Look look, TvPeopleData.Figure figure)
    {
        V3[] j = figure.joints;
        float h = look.height;
        var r = new Rig { hip = j[0] * h, waist = j[1] * h, chest = j[2] * h, neckTop = j[3] * h };
        for (int i = 0; i < 2; i++)
        {
            r.hipJ[i] = j[4 + i] * h; r.knee[i] = j[6 + i] * h; r.ankle[i] = j[8 + i] * h; r.toe[i] = j[10 + i] * h;
            r.shoulder[i] = j[12 + i] * h; r.elbow[i] = j[14 + i] * h; r.wrist[i] = j[16 + i] * h; r.hand[i] = j[18 + i] * h;
        }
        return r;
    }

    // The bones of a pose
    public static Frame[] Frames(Rig r) => Frames(r, new Frame[BoneCount]);

    // (into: where to, so a runner posed every frame leaves nothing for the garbage collector)
    public static Frame[] Frames(Rig r, Frame[] f)
    {
        f[Pelvis] = Make(r.hip, r.waist - r.hip, r.right);
        f[Spine] = Make(r.waist, r.chest - r.waist, r.chestRight);
        f[Neck] = Make(r.chest, r.neckTop - r.chest, r.chestRight);
        {
            V3 y = r.headUp.Normalized, z = V3.ProjectOnPlane(r.headFwd, y).Normalized;
            V3 x = V3.Cross(y, z);
            f[Head] = new Frame { o = r.neckTop, y = y, z = z, x = x };
            // The tail hangs outside the back, however the body leans
            V3 down = (r.waist - r.neckTop).Normalized, behind = V3.Cross(down, r.chestRight).Normalized, way = r.tail;
            float inside = 0.06f - V3.Dot(way, behind);
            if (inside > 0f) way = way + behind * inside + down * (0.3f * Math.Min(1f, inside));
            f[Tail] = Make(r.neckTop + x * r.tailAt.x + y * r.tailAt.y + z * r.tailAt.z, way, x);
        }
        for (int i = 0; i < 2; i++)
        {
            f[ThighL + i] = Make(r.hipJ[i], r.knee[i] - r.hipJ[i], r.right);
            f[ShinL + i] = Make(r.knee[i], r.ankle[i] - r.knee[i], f[ThighL + i].x);
            f[FootL + i] = Make(r.ankle[i], r.toe[i] - r.ankle[i], f[ShinL + i].x);
            f[UpperL + i] = Make(r.shoulder[i], r.elbow[i] - r.shoulder[i], r.chestRight, f[Spine].z);
            f[ForeL + i] = Make(r.elbow[i], r.wrist[i] - r.elbow[i], f[UpperL + i].x, f[UpperL + i].z);
            f[HandL + i] = Make(r.wrist[i], r.hand[i] - r.wrist[i], f[ForeL + i].x, f[ForeL + i].z);
            float roll = i == 0 ? r.rollL : -r.rollR;
            if (roll != 0f)
            {
                // The forearm's two bones turn about each other: half of the turn already shows on the forearm
                f[ForeL + i] = Rolled(f[ForeL + i], roll * 0.45f);
                f[HandL + i] = Rolled(f[HandL + i], roll);
            }
            Arm(f, i);
        }
        return f;
    }

    // The skin and the sleeve over a shoulder: a bone that has turned half as far as the arm, so a lifted arm bends the
    // cloth instead of pinching it, and the arm's turn about itself spread from the shoulder to the wrist
    static void Arm(Frame[] f, int i)
    {
        Frame s = f[Spine];
        V3 o = f[UpperL + i].o, down = s.y * -1f, fore = f[ForeL + i].y;
        V3 dir = f[UpperL + i].y, to = (dir + s.x * (i == 0 ? -0.12f : 0.12f)).Normalized;
        V3 half = (down + to).Normalized;
        V3 hx = Arc(s.x, down, half), hz = Arc(s.z, down, half);
        f[HalfL + i] = new Frame { o = o, x = hx, y = half, z = hz * -1f };
        var u = new Frame { o = o, x = Arc(Arc(hx, half, to), to, dir), y = dir, z = Arc(Arc(hz, half, to), to, dir) * -1f };
        // The elbow bends the way an elbow can: the forearm lies in front of the upper arm
        V3 bend = V3.ProjectOnPlane(fore, dir);
        float much = Math.Max(0f, Math.Min(1f, (bend.Length - 0.25f) / 0.4f));
        much = much * much * (3f - 2f * much);
        float turn = much > 0f ? (float)Math.Atan2(V3.Dot(bend, u.x), -V3.Dot(bend, u.z)) * much : 0f;
        f[UpperL + i] = Rolled(u, turn * 0.35f);
        Frame low = Rolled(u, turn);
        low.o = f[ForeL + i].o;
        f[LowerL + i] = low;
        V3 x = Arc(low.x, dir, fore), z = Arc(low.z, dir, fore);
        float twist = (float)Math.Atan2(V3.Dot(f[ForeL + i].x, z), V3.Dot(f[ForeL + i].x, x));
        f[ForeL + i] = Rolled(new Frame { o = f[ForeL + i].o, x = x, y = fore, z = z }, twist * 0.5f);
    }

    // v turned the shortest way that brings the direction a to b
    static V3 Arc(V3 v, V3 a, V3 b)
    {
        V3 w = V3.Cross(a, b);
        float c = V3.Dot(a, b);
        return v * c + V3.Cross(w, v) + w * (V3.Dot(w, v) / Math.Max(0.02f, 1f + c));
    }

    static Frame Rolled(Frame f, float a)
    {
        float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
        return new Frame { o = f.o, y = f.y, x = f.x * c + f.z * s, z = f.z * c - f.x * s };
    }

    // A frame along dir, turned so its x lies as near as it can to hint (or, if dir lies along hint, its z near alt)
    static Frame Make(V3 o, V3 dir, V3 hint, V3? alt = null)
    {
        V3 y = dir.Normalized;
        V3 z = V3.Cross(hint, y);
        if (z.Length < 0.25f && alt.HasValue)
        {
            // Nearly along the hint (an arm held out sideways): steer by the other axis instead
            V3 z2 = V3.ProjectOnPlane(alt.Value, y);
            float t = z.Length / 0.25f;
            z = V3.Lerp(z2.Normalized, z.Normalized, t);
        }
        z = z.Normalized;
        V3 x = V3.Cross(y, z).Normalized;
        z = V3.Cross(x, y);
        return new Frame { o = o, x = x, y = y, z = z };
    }

    // ---- Making and posing ----

    static readonly Dictionary<string, Body> cache = new Dictionary<string, Body>();

    // The body of a look, made once (Looks with the same key share it)
    public static Body Make(Look look, string key = null)
    {
        if (key == null) return new Body(look);
        lock (cache)
        {
            if (!cache.TryGetValue(key, out Body made)) cache[key] = made = new Body(look);
            return made;
        }
    }

    // The body in a pose: the places and normals of a level's corners
    public static void Posed(Body body, int level, Rig rig, out float[] pos, out float[] nrm)
    {
        TvPeopleData.Skin s = body.Skin(level);
        Frame[] to = Frames(rig), from = body.restFrames;
        // Each bone's move from the rest pose to the pose: a turn (three rows) and a shift
        var m = new float[BoneCount * 12];
        for (int b = 0; b < BoneCount; b++)
        {
            Frame f = from[b], t = to[b];
            V3 rx = t.x * f.x.x + t.y * f.y.x + t.z * f.z.x, ry = t.x * f.x.y + t.y * f.y.y + t.z * f.z.y, rz = t.x * f.x.z + t.y * f.y.z + t.z * f.z.z;
            V3 o = t.o - (rx * f.o.x + ry * f.o.y + rz * f.o.z);
            int i = b * 12;
            m[i] = rx.x; m[i + 1] = ry.x; m[i + 2] = rz.x; m[i + 3] = o.x;
            m[i + 4] = rx.y; m[i + 5] = ry.y; m[i + 6] = rz.y; m[i + 7] = o.y;
            m[i + 8] = rx.z; m[i + 9] = ry.z; m[i + 10] = rz.z; m[i + 11] = o.z;
        }
        int n = s.Corners;
        pos = new float[n * 3];
        nrm = new float[n * 3];
        var q = new float[12];
        for (int v = 0; v < n; v++)
        {
            int a = s.bones[v * 2] * 12, b = s.bones[v * 2 + 1] * 12, i = v * 3;
            float wa = s.weight[v] / 255f, wb = 1f - wa;
            for (int k = 0; k < 12; k++) q[k] = m[a + k] * wa + m[b + k] * wb;
            float x = s.pos[i], y = s.pos[i + 1], z = s.pos[i + 2];
            pos[i] = q[0] * x + q[1] * y + q[2] * z + q[3];
            pos[i + 1] = q[4] * x + q[5] * y + q[6] * z + q[7];
            pos[i + 2] = q[8] * x + q[9] * y + q[10] * z + q[11];
            x = s.nrm[i]; y = s.nrm[i + 1]; z = s.nrm[i + 2];
            float nx = q[0] * x + q[1] * y + q[2] * z, ny = q[4] * x + q[5] * y + q[6] * z, nz = q[8] * x + q[9] * y + q[10] * z;
            float l = 1f / (float)Math.Sqrt(Math.Max(1e-12f, nx * nx + ny * ny + nz * nz));
            nrm[i] = nx * l; nrm[i + 1] = ny * l; nrm[i + 2] = nz * l;
        }
    }

    // ---- Looks ----

    static readonly TvColor[] RunnerSkins =
        { TvColor.Hex("#f0c8a4"), TvColor.Hex("#e6b590"), TvColor.Hex("#dba882"), TvColor.Hex("#eec2a2"), TvColor.Hex("#cf9670"), TvColor.Hex("#a8754f"), TvColor.Hex("#e9bc96") };
    static readonly TvColor[] RunnerHairs =
        { TvColor.Hex("#4a3324"), TvColor.Hex("#6b4a2e"), TvColor.Hex("#c9a35a"), TvColor.Hex("#2a2420"), TvColor.Hex("#8a623c"), TvColor.Hex("#d8bd7e"), TvColor.Hex("#7a3e24") };
    static readonly TvColor[] Shoes =
        { TvColor.Hex("#e8e6e0"), TvColor.Hex("#2a2c30"), TvColor.Hex("#3a5a8a"), TvColor.Hex("#8a8f96"), TvColor.Hex("#c8d23a"), TvColor.Hex("#d84a2a") };
    static readonly TvColor[] Soles =
        { TvColor.Hex("#e8742a"), TvColor.Hex("#2b2b2b"), TvColor.Hex("#f2d23a"), TvColor.Hex("#4aa84a"), TvColor.Hex("#e8e6e0") };

    // An orienteer in a club's colours: a patterned suit top, long O-trousers (or shorts and long socks), studded shoes
    // female: the runner card's sex (2026-11-29, Anders: a man's leg should show a man), or null for a random one
    public static Look RunnerLook(Random r, TvColor team, bool? female = null)
    {
        var l = new Look { suit = true };
        bool randomFemale = r.NextDouble() < 0.4;   // drawn either way, so the rest of the look stays the same
        l.female = female ?? randomFemale;
        l.height = l.female ? 1.6f + (float)r.NextDouble() * 0.15f : 1.71f + (float)r.NextDouble() * 0.16f;
        l.girth = 0.84f + (float)r.NextDouble() * 0.2f;
        l.skin = RunnerSkins[r.Next(RunnerSkins.Length)];
        l.hair = RunnerHairs[r.Next(RunnerHairs.Length)];
        l.top = team;
        float lum = (team.r * 0.3f + team.g * 0.59f + team.b * 0.11f) / 255f;
        l.top2 = lum > 0.55f ? team.Shade(0.55f) : r.NextDouble() < 0.5 ? team.Shade(0.55f) : team.Lerp(new TvColor(245, 245, 240), 0.55f);
        l.sleeves = r.NextDouble() < 0.7 ? 2 : 1;
        if (r.NextDouble() < 0.7)
        {
            l.legs = 0;
            l.bottom = r.NextDouble() < 0.6 ? team.Shade(0.45f) : TvColor.Hex("#23262c");
        }
        else
        {
            l.legs = 1;
            l.bottom = r.NextDouble() < 0.5 ? team.Shade(0.45f) : TvColor.Hex("#23262c");
            l.sockHigh = 0.44f * (l.height / 1.78f);
            l.sock = r.NextDouble() < 0.5 ? team : TvColor.Hex("#2b2e36");
        }
        l.shoe = Shoes[r.Next(Shoes.Length)];
        l.sole = Soles[r.Next(Soles.Length)];
        double h = r.NextDouble();
        // (2026-12-30: twice as many hairstyles, those that orienteers run in: tied up, braided or cut short)
        l.hairPiece = l.female ? Pick(h, WomensHair) : Pick(h, MensHair);
        double shave = r.NextDouble();
        l.beard = l.female ? 0f : shave < 0.2 ? 0.75f + (float)shave : shave < 0.5 ? 0.15f + (float)shave * 0.5f : 0f;
        l.design = 1 + r.Next(4);
        Own(l, r);
        l.number = 1 + r.Next(998);
        return l;
    }

    static readonly (string, double)[] WomensHair =
        { ("pony", 0.24), ("high", 0.18), ("french", 0.14), ("braids", 0.12), ("braid", 0.08), ("bun", 0.1), ("curly", 0.05), ("bob", 0.05), ("swept", 0.04) };
    static readonly (string, double)[] MensHair =
        { ("short", 0.2), ("crop", 0.18), ("fade", 0.18), ("messy", 0.14), ("side", 0.1), ("swept", 0.1), ("curly", 0.07), ("bun", 0.03) };

    static string Pick(double r, (string name, double share)[] from)
    {
        foreach (var f in from) if ((r -= f.share) < 0.0) return f.name;
        return from[0].name;
    }

    static readonly TvColor[] EyeColours =
        { TvColor.Hex("#5b6c77"), TvColor.Hex("#667479"), TvColor.Hex("#5d654c"), TvColor.Hex("#6b4829"), TvColor.Hex("#40291b"), TvColor.Hex("#69797f") };

    // The person's own face and build: every morph a little (or a lot) one way or the other, so no two are alike
    public static void Own(Look l, Random r)
    {
        l.eyes = EyeColours[r.Next(EyeColours.Length)];
        if (l.skin.r < 212)                                                 // darker skin: brown eyes and dark hair
        {
            l.eyes = EyeColours[3 + r.Next(2)];
            if (l.hair.r > 90) l.hair = l.hair.Lerp(TvColor.Hex("#1e1a18"), 0.8f);
        }
        l.face = new float[TvPeopleData.Morphs.Length];
        for (int i = 0; i < l.face.Length && i <= TvPeopleData.FirstHold; i++) l.face[i] = (float)(r.NextDouble() + r.NextDouble() - 1.0) * 0.95f;
        void Set(string name, float v) { int i = TvPeopleData.MorphIndex(name); if (i >= 0) l.face[i] = v; }
        // (2026-12-23, Anders: no pointed, skinny faces) hardly narrower, longer or more hollow than the middle
        void Within(string name, float lo, float hi) { int i = TvPeopleData.MorphIndex(name); if (i >= 0) l.face[i] = Math.Max(lo, Math.Min(hi, l.face[i])); }
        Within("narrow", -0.9f, 0.2f); Within("chin", -0.9f, 0.25f); Within("cheeks", -0.15f, 1f); Within("jaw", -0.35f, 1f);
        Set("heavy", Math.Max(-0.05f, Math.Min(1.4f, (l.girth - 0.95f) * 3.2f)));
        Set("strong", (float)r.NextDouble() * 0.8f - 0.3f);
        Set("old", l.suit ? (float)r.NextDouble() * 0.35f : (float)(r.NextDouble() * r.NextDouble()) * 1.2f);
        Set("open", 0f);                 // the hands: a loose fist, unless TownLook opens them
        Set("smile", (float)r.NextDouble() * 0.9f - 0.1f);
    }
}
