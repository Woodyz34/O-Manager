using System;
using System.Collections.Generic;
using System.Text;

// The shapes of the people in the 3D views (2026-12-23, Anders: how the people look in 3D, "topp-notch" but no heavier
// to draw): real bodies, faces, hair, clothes and shoes (MakeHuman's, CC0), made ready by Docs/people/build_people.py
// and kept in Resources/People/People.bytes. Three bodies (man, woman, child), each piece in four levels of detail and
// fitted to each body; Dress puts a person's pieces together into one mesh, with the person's own colours, face and
// build (the morphs: how far each corner moves for a broader jaw, a longer nose, a heavier body ...).
// The picture they share (PeopleAtlas.png) holds only light and dark; the colours are in the corners (TvPeople.shader).
// Plain C# (no Unity), so it also runs on background threads and in the preview harness. Load is called once, on the
// main thread, before anyone is drawn (TvPeopleMaterial.Ensure).
public static class TvPeopleData
{
    public class Piece
    {
        public string name;
        public byte kind;            // 0 cloth, 1 skin, 2 hair, 3 eye
        public readonly Dictionary<string, byte[]> nearHair = new Dictionary<string, byte[]>();   // the head: how close each corner is to a hair piece
        public int sheet;            // which part of the picture
        public float[] pos, uv;      // one high; uv 0..1 inside the sheet
        public sbyte[] nrm;
        public byte[] shown;         // the picture's own colour at each corner (r, g, b, a)
        public byte[] bones;         // two a corner
        public byte[] weight;        // of the first
        public ushort[] tri;
        public int[] morph; public float[] morphSize; public sbyte[][] morphMove; public short[][] holdMove;   // (the hands' own: finer)
        public V3 tail;              // hair with a tail: where it begins (one high), or nought
        public int Corners => weight.Length;
    }

    public class Figure
    {
        public V3[] joints;          // hip, waist, chest, neck top; then hip, knee, ankle, toe, shoulder, elbow, wrist, hand: left, right
        public readonly Dictionary<string, Piece>[] levels = { new Dictionary<string, Piece>(), new Dictionary<string, Piece>(), new Dictionary<string, Piece>(), new Dictionary<string, Piece>() };
    }

    // One piece as somebody wears it
    public struct Worn
    {
        public string piece, sheet;  // sheet: another part of the picture than the piece's own (a top's pattern), or null
        public TvColor a, b;         // the colour, and the second colour
        public float beard;          // skin only
        public float puff;           // stands out this much from the body (a padded jacket, metres); below 0: drawn in
        public bool under;           // arms or trousers whose top lies under a shirt: drawn in there, or it comes through the cloth
        public bool cloth;           // skin drawn as cloth (gloves)
        public int cell;             // which digit (the number bib)
    }

    // A person's skin and clothes in one level of detail, in the rest pose
    public class Skin
    {
        public float[] pos, nrm, uv, tint;   // tint: the second colour as one number (TvPeople.shader)
        public byte[] col;                   // the first colour and the kind (r, g, b, kind)
        public byte[] plain;                 // r, g, b with the picture worked in, for people drawn without it
        public byte[] bones, weight;
        public int[] tri;
        public int Corners => weight.Length;
    }

    public static bool Ready { get; private set; }
    public static string[] Morphs = new string[0];
    public static int FirstHold { get; private set; } = int.MaxValue;   // from here on the morphs are the hands': open, loose, map, torch, lantern, match
    static readonly Dictionary<string, int> sheetOf = new Dictionary<string, int>();
    static float[][] sheets = new float[0][];
    public static readonly Dictionary<string, Figure> Figures = new Dictionary<string, Figure>();

    public static void Load(byte[] d)
    {
        if (Ready || d == null) return;
        int at = 0;
        byte B() => d[at++];
        int U2() { int v = d[at] | d[at + 1] << 8; at += 2; return v; }
        float F() { float v = BitConverter.ToSingle(d, at); at += 4; return v; }
        string S() { int n = d[at++]; string s = Encoding.ASCII.GetString(d, at, n); at += n; return s; }
        if (Encoding.ASCII.GetString(d, 0, 4) != "OMP2") throw new Exception("People.bytes: not made by build_people.py");
        at = 4;
        int figures = B();
        Morphs = new string[B()];
        for (int i = 0; i < Morphs.Length; i++) Morphs[i] = S();
        FirstHold = MorphIndex("open");
        if (FirstHold < 0) FirstHold = Morphs.Length;
        sheets = new float[B()][];
        for (int i = 0; i < sheets.Length; i++) { sheetOf[S()] = i; sheets[i] = new[] { F(), F(), F(), F() }; }
        for (int f = 0; f < figures; f++)
        {
            string name = S();
            var fig = new Figure { joints = new V3[20] };
            for (int j = 0; j < 20; j++) fig.joints[j] = new V3(F(), F(), F());
            int pieces = U2();
            for (int k = 0; k < pieces; k++)
            {
                var p = new Piece { name = S() };
                int level = B();
                p.kind = B();
                int n = U2(), t = U2();
                p.sheet = B();
                var lo = new[] { F(), F(), F() };
                var span = new[] { F(), F(), F() };
                p.pos = new float[n * 3];
                for (int i = 0; i < n * 3; i++) p.pos[i] = lo[i % 3] + span[i % 3] * U2() / 65535f;
                p.nrm = new sbyte[n * 3];
                Buffer.BlockCopy(d, at, p.nrm, 0, n * 3); at += n * 3;
                p.uv = new float[n * 2];
                for (int i = 0; i < n * 2; i++) p.uv[i] = U2() / 65535f;
                p.shown = new byte[n * 4];
                Buffer.BlockCopy(d, at, p.shown, 0, n * 4); at += n * 4;
                p.bones = new byte[n * 2];
                Buffer.BlockCopy(d, at, p.bones, 0, n * 2); at += n * 2;
                p.weight = new byte[n];
                Buffer.BlockCopy(d, at, p.weight, 0, n); at += n;
                Shoulders(p, fig.joints);
                TailOf(p);
                p.tri = new ushort[t * 3];
                for (int i = 0; i < t * 3; i++) p.tri[i] = (ushort)U2();
                int m = B();
                p.morph = new int[m]; p.morphSize = new float[m]; p.morphMove = new sbyte[m][]; p.holdMove = new short[m][];
                for (int i = 0; i < m; i++)
                {
                    p.morph[i] = B(); p.morphSize[i] = F();
                    if (p.morph[i] >= FirstHold)
                    {
                        p.holdMove[i] = new short[n * 3];
                        Buffer.BlockCopy(d, at, p.holdMove[i], 0, n * 6); at += n * 6;
                        continue;
                    }
                    p.morphMove[i] = new sbyte[n * 3];
                    Buffer.BlockCopy(d, at, p.morphMove[i], 0, n * 3); at += n * 3;
                }
                fig.levels[level][p.name] = p;
            }
            for (int k = B(); k > 0; k--)
            {
                string hair = S();
                for (int level = 0; level < 4; level++)
                {
                    var near = new byte[fig.levels[level]["head"].Corners];
                    Buffer.BlockCopy(d, at, near, 0, near.Length); at += near.Length;
                    fig.levels[level]["head"].nearHair[hair] = near;
                }
            }
            Figures[name] = fig;
        }
        Ready = true;
    }

    // The normals of a piece worked out anew (an opened hand: its fingers have turned far from where they lay)
    static void Facing(Piece p, Skin s, int v0)
    {
        var sum = new Dictionary<(int, int, int), V3>();
        V3 At(int i) => new V3(s.pos[(v0 + i) * 3], s.pos[(v0 + i) * 3 + 1], s.pos[(v0 + i) * 3 + 2]);
        (int, int, int) Key(V3 q) => ((int)Math.Round(q.x * 20000f), (int)Math.Round(q.y * 20000f), (int)Math.Round(q.z * 20000f));
        for (int t = 0; t < p.tri.Length; t += 3)
        {
            V3 a = At(p.tri[t]), b = At(p.tri[t + 1]), c = At(p.tri[t + 2]), n = V3.Cross(b - a, c - a);
            foreach (V3 q in new[] { a, b, c }) { sum.TryGetValue(Key(q), out V3 had); sum[Key(q)] = had + n; }
        }
        for (int i = 0; i < p.Corners; i++)
        {
            if (!sum.TryGetValue(Key(At(i)), out V3 n) || n.Length < 1e-12f) continue;
            n = n * (1f / n.Length);
            int k = (v0 + i) * 3;
            s.nrm[k] = n.x; s.nrm[k + 1] = n.y; s.nrm[k + 2] = n.z;
        }
    }

    // Where a ponytail or a braid begins: the middle of the corners that are hardly loose yet
    static void TailOf(Piece p)
    {
        V3 sum = default;
        int n = 0;
        for (int v = 0; v < p.Corners; v++)
        {
            float loose = p.bones[v * 2] == TvHuman.Tail ? p.weight[v] / 255f : p.bones[v * 2 + 1] == TvHuman.Tail ? 1f - p.weight[v] / 255f : 0f;
            if (loose < 0.02f || loose > 0.35f) continue;
            sum += new V3(p.pos[v * 3], p.pos[v * 3 + 1], p.pos[v * 3 + 2]);
            n++;
        }
        if (n > 0) p.tail = sum / n;
    }

    // The corners over the shoulders go by way of the half turned bone, and those down the upper arm over to its lower
    // end (TvHuman.Arm)
    static void Shoulders(Piece p, V3[] j)
    {
        for (int v = 0; v < p.Corners; v++)
        {
            int a = p.bones[v * 2], b = p.bones[v * 2 + 1];
            float w = p.weight[v] / 255f;
            if (b >= TvHuman.UpperL && b <= TvHuman.UpperR) { (a, b) = (b, a); w = 1f - w; }
            if (a < TvHuman.UpperL || a > TvHuman.UpperR) continue;
            int i = a - TvHuman.UpperL;
            if (b >= TvHuman.ForeL && w < 0.995f) a = TvHuman.LowerL + i;
            else if (b < TvHuman.UpperL && w < 0.97f)
            {
                if (w < 0.5f) { a = TvHuman.HalfL + i; w *= 2f; }
                else { b = TvHuman.HalfL + i; w = w * 2f - 1f; }
            }
            else
            {
                V3 from = j[12 + i], way = j[14 + i] - from;
                float k = V3.Dot(new V3(p.pos[v * 3], p.pos[v * 3 + 1], p.pos[v * 3 + 2]) - from, way) / V3.Dot(way, way);
                b = TvHuman.LowerL + i;
                w = 1f - Math.Max(0f, Math.Min(1f, (k - 0.3f) / 0.5f));
            }
            p.bones[v * 2] = (byte)a; p.bones[v * 2 + 1] = (byte)b; p.weight[v] = (byte)(w * 255f + 0.5f);
        }
    }

    public static int MorphIndex(string name) => Array.IndexOf(Morphs, name);

    // The kind of a corner as TvPeople.shader reads it (Color alpha)
    static byte KindByte(byte kind, float beard) => kind == 2 ? (byte)0 : kind == 3 ? (byte)100 : kind == 1 ? (byte)(128 + 127 * Math.Max(0f, Math.Min(1f, beard))) : (byte)60;

    static float Tint(TvColor c) => c.r * 65536f + c.g * 256f + c.b;

    static float Lin(int v) { float f = v / 255f; return f * (f * (f * 0.305306011f + 0.682171111f) + 0.012522878f); }
    static byte Srgb(float v) => (byte)(255f * Math.Max(0f, Math.Min(1f, 1.055f * (float)Math.Pow(Math.Max(v, 0f), 0.416666667f) - 0.055f)) + 0.5f);

    // A person's pieces as one mesh, `height` metres tall. levelOf: which level each piece is taken in.
    // How many corners there are before a piece in a dressed skin; -1 if it is not worn
    public static int Before(Figure fig, List<Worn> worn, string piece, Func<string, int> levelOf)
    {
        int n = 0;
        foreach (Worn w in worn)
        {
            if (levelOf(w.piece) >= 2 && w.piece == "eyes") continue;
            if (!fig.levels[levelOf(w.piece)].TryGetValue(w.piece, out Piece p)) continue;
            if (w.piece == piece) return n;
            n += p.Corners;
        }
        return -1;
    }

    public static Skin Dress(Figure fig, List<Worn> worn, float[] morphs, float height, Func<string, int> levelOf)
    {
        int nv = 0, nt = 0;
        var take = new List<Piece>();
        var how = new List<Worn>();
        foreach (Worn w in worn)
        {
            if (levelOf(w.piece) >= 2 && w.piece == "eyes") continue;   // painted on the far heads
            if (!fig.levels[levelOf(w.piece)].TryGetValue(w.piece, out Piece p)) continue;
            take.Add(p); how.Add(w);
            nv += p.Corners; nt += p.tri.Length;
        }
        var s = new Skin
        {
            pos = new float[nv * 3], nrm = new float[nv * 3], uv = new float[nv * 2], tint = new float[nv], col = new byte[nv * 4],
            plain = new byte[nv * 3], bones = new byte[nv * 2], weight = new byte[nv], tri = new int[nt]
        };
        int v0 = 0, t0 = 0;
        for (int k = 0; k < take.Count; k++)
        {
            Piece p = take[k];
            Worn w = how[k];
            int n = p.Corners;
            float[] rect = sheets[w.sheet != null && sheetOf.TryGetValue(w.sheet, out int other) && p.kind != 2 ? other : p.sheet];
            byte kind = KindByte(w.cloth ? (byte)0 : p.kind, w.beard);
            float tint = Tint(w.b);
            // The skin darkens towards the hair (roots and shade), so the hairline is no cut edge
            byte[] near = null;
            TvColor root = default;
            if (p.nearHair.Count > 0)
                foreach (Worn h in worn)
                    if (p.nearHair.TryGetValue(h.piece, out near)) { root = w.a.Lerp(h.a.Shade(0.7f), 0.72f); break; }
            for (int i = 0; i < n * 3; i++)
            {
                s.pos[v0 * 3 + i] = p.pos[i];
                s.nrm[v0 * 3 + i] = p.nrm[i] / 127f;
            }
            if (morphs != null)
                for (int m = 0; m < p.morph.Length; m++)
                {
                    float by = p.morph[m] < morphs.Length ? morphs[p.morph[m]] : 0f;
                    if (Math.Abs(by) < 0.01f) continue;
                    if (p.holdMove[m] != null)
                    {
                        by *= p.morphSize[m] / 32767f;
                        short[] to = p.holdMove[m];
                        for (int i = 0; i < n * 3; i++) s.pos[v0 * 3 + i] += to[i] * by;
                        Facing(p, s, v0);
                        continue;
                    }
                    by *= p.morphSize[m] / 127f;
                    sbyte[] move = p.morphMove[m];
                    for (int i = 0; i < n * 3; i++) s.pos[v0 * 3 + i] += move[i] * by;
                }
            for (int i = 0; i < n * 3; i++) s.pos[v0 * 3 + i] *= height;
            if (w.puff != 0f) for (int i = 0; i < n * 3; i++) s.pos[v0 * 3 + i] += s.nrm[v0 * 3 + i] * w.puff;
            bool[] gone = w.under ? DrawIn(fig, p, s, v0, height, w.puff) : null;
            float ar = Lin(w.a.r) * 2.5f, ag = Lin(w.a.g) * 2.5f, ab = Lin(w.a.b) * 2.5f, br = Lin(w.b.r) * 2.5f, bg = Lin(w.b.g) * 2.5f, bb = Lin(w.b.b) * 2.5f;
            bool glove = w.cloth && p.kind == 1;       // (no nails or skin on a glove)
            Plain(out float plainU, out float plainV);
            for (int i = 0; i < n; i++)
            {
                int v = v0 + i;
                s.uv[v * 2] = rect[0] + (rect[2] - rect[0]) * (p.uv[i * 2] + w.cell * 0.1f);
                s.uv[v * 2 + 1] = rect[1] + (rect[3] - rect[1]) * p.uv[i * 2 + 1];
                if (glove) { s.uv[v * 2] = plainU; s.uv[v * 2 + 1] = plainV; }
                s.tint[v] = tint;
                TvColor own = near != null && near[i] > 0 ? w.a.Lerp(root, near[i] / 255f) : w.a;
                s.col[v * 4] = own.r; s.col[v * 4 + 1] = own.g; s.col[v * 4 + 2] = own.b; s.col[v * 4 + 3] = kind;
                // The same as the shader does, for one corner
                float a = p.shown[i * 4 + 3] / 255f;
                float second = p.kind == 2 ? 0f : p.kind == 1 ? Math.Max(Math.Max(0f, a * 2f - 1f), Math.Min(1f, a * 2f) * w.beard) : a;
                s.plain[v * 3] = Srgb(Lin(p.shown[i * 4]) * (ar + (br - ar) * second));
                s.plain[v * 3 + 1] = Srgb(Lin(p.shown[i * 4 + 1]) * (ag + (bg - ag) * second));
                s.plain[v * 3 + 2] = Srgb(Lin(p.shown[i * 4 + 2]) * (ab + (bb - ab) * second));
                s.bones[v * 2] = p.bones[i * 2]; s.bones[v * 2 + 1] = p.bones[i * 2 + 1];
                s.weight[v] = p.weight[i];
            }
            for (int i = 0; i < p.tri.Length; i += 3)
            {
                if (gone != null && gone[p.tri[i]] && gone[p.tri[i + 1]] && gone[p.tri[i + 2]]) continue;
                for (int c = 0; c < 3; c++) s.tri[t0++] = p.tri[i + c] + v0;
            }
            v0 += n;
        }
        if (t0 < s.tri.Length) Array.Resize(ref s.tri, t0);
        return s;
    }

    // (2026-12-27, Anders: the man on the park bench did not look good: bits of his arms and trousers came through the
    // T-shirt.) What is hidden by a shirt is moved in under it: the arms from the sleeve's hem up, the shoulders,
    // trousers at the waist.
    // Returns the corners that are never seen (the top of the arms, the shoulders)
    static bool[] DrawIn(Figure fig, Piece p, Skin s, int v0, float height, float puff)
    {
        bool head = p.name == "head", arms = p.kind == 1 && !head;
        V3 hip = fig.joints[0] * height;
        var gone = new bool[p.Corners];
        for (int i = 0; i < p.Corners; i++)
        {
            int v = (v0 + i) * 3;
            var at = new V3(s.pos[v], s.pos[v + 1], s.pos[v + 2]);
            float hidden, most;
            if (head)
            {
                // The head goes on down over the shoulders, inside the collar
                V3 neck = V3.Lerp(fig.joints[2], fig.joints[3], 0.7f) * height;
                if (at.y > neck.y) continue;
                float out_ = (float)Math.Sqrt((at.x - neck.x) * (at.x - neck.x) + (at.z - neck.z) * (at.z - neck.z)) / height;
                gone[i] = out_ > 0.056f;
                hidden = (out_ - 0.037f) / 0.014f;
                most = 0.022f;
            }
            else if (arms)
            {
                int side = at.x < 0f ? 0 : 1;
                V3 shoulder = fig.joints[12 + side] * height, along = fig.joints[14 + side] * height - shoulder;
                float down = V3.Dot(at - shoulder, along) / V3.Dot(along, along);
                gone[i] = down < 0.16f;
                hidden = (0.46f - down) / 0.2f;
                most = 0.022f;
            }
            else
            {
                // (behind, the shirt hangs lower over the seat)
                hidden = (at.y - hip.y + (at.z < hip.z ? 0.075f * height : 0f)) / (0.05f * height);
                most = 0.016f + puff;
            }
            if (hidden <= 0f) continue;
            most *= Math.Min(1f, hidden) * height / 1.75f;
            for (int k = 0; k < 3; k++) s.pos[v + k] -= s.nrm[v + k] * most;
        }
        return gone;
    }

    // The middle of a part of the picture that is plain all over (things held in the hand)
    public static void Plain(out float u, out float v)
    {
        float[] r = sheetOf.TryGetValue("plain", out int i) ? sheets[i] : new[] { 0f, 0f, 0f, 0f };
        u = (r[0] + r[2]) * 0.5f; v = (r[1] + r[3]) * 0.5f;
    }

    public static float PackTint(TvColor c) => Tint(c);
}
