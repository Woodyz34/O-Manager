using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

// A map package's lines.json or points.json, read once and kept as plain numbers (2026-12-22).
//
// The file used to be read as JSON objects by every rule that needs the map's lines (Tunnels, FenceLines, Passages,
// RoadsBesideLines, the forest mistakes, the 3D ground ...), each on its own and several of them while the race scene
// stood still: 17 s for Oslo and 12 s for Fossum in a measurement, and up to 2 GB of memory. Now the text is gone
// through once, straight from its bytes, and every rule looks at the same numbers.
//
// Feature i has a layer (its symbol number and name), a type and one or more parts; part p is the points
// PartStart(p) .. PartStart(p + 1) - 1, and point k is at X(k), Y(k), in metres as in the file.
public sealed class MapFeatures
{
    public enum Kind : byte { Other, Point, Line, MultiLine }

    public int Count { get; private set; }

    string[] layers;            // every layer name once
    int[] layerOf;              // feature -> layers
    Kind[] kindOf;
    int[] firstPart;            // feature -> its first part (Count + 1 long)
    int[] partStart;            // part -> its first point (parts + 1 long)
    int[] hundredths;           // x, y of every point in centimetres, when the file has two decimals at most (always, from the import)
    double[] exact;             // or as they are, when it has more
    Dictionary<int, double[]> down;   // a slope tick's way downhill ("Down" of a point)

    public string Layer(int feature) => layers[layerOf[feature]];
    public int LayerIndex(int feature) => layerOf[feature];     // the same number for every feature of the layer
    public int LayerCount => layers.Length;
    public string LayerName(int layer) => layers[layer];
    public Kind KindOf(int feature) => kindOf[feature];
    public int FirstPart(int feature) => firstPart[feature];
    public int PartEnd(int feature) => firstPart[feature + 1];
    public int PartStart(int part) => partStart[part];
    public int PointCount => partStart[partStart.Length - 1];
    // (a whole number divided by 100 is the same double as the text "12.34" read as one)
    public double X(int point) => exact != null ? exact[point * 2] : hundredths[point * 2] / 100.0;
    public double Y(int point) => exact != null ? exact[point * 2 + 1] : hundredths[point * 2 + 1] / 100.0;
    public Vector2 At(int point) => new Vector2((float)X(point), (float)Y(point));
    public double[] Down(int feature) => down != null && down.TryGetValue(feature, out double[] d) ? d : null;

    // The points of one part; null when it has fewer than two
    public Vector2[] Line(int part)
    {
        int from = partStart[part], n = partStart[part + 1] - from;
        if (n < 2) return null;
        var line = new Vector2[n];
        for (int i = 0; i < n; i++) line[i] = At(from + i);
        return line;
    }

    // The same as x, y, x, y ...
    public float[] Floats(int part)
    {
        int from = partStart[part], n = partStart[part + 1] - from;
        var xy = new float[n * 2];
        for (int i = 0; i < n; i++)
        {
            xy[i * 2] = (float)X(from + i);
            xy[i * 2 + 1] = (float)Y(from + i);
        }
        return xy;
    }

    // ---- Kept, so a race reads each file once ----

    class Entry { public string path; public long stamp; public MapFeatures features; }
    static readonly List<Entry> kept = new List<Entry>();
    const int Kept = 4;         // lines and points of two maps
    // The features of a file's bytes, for code that is given the bytes (the 3D ground); gone with the bytes
    static readonly ConditionalWeakTable<byte[], MapFeatures> byBytes = new ConditionalWeakTable<byte[], MapFeatures>();

    // The file at a map package path (MapDefinition.linesPath or pointsPath, without extension); null when there is none.
    // Throws when it can't be read. Any thread.
    public static MapFeatures Load(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        long stamp = Stamp(path);
        lock (kept)
        {
            int at = kept.FindIndex(e => e.path == path && e.stamp == stamp);
            if (at >= 0)
            {
                Entry known = kept[at];
                kept.RemoveAt(at);
                kept.Add(known);
                return known.features;
            }
        }
        MapFeatures features = MapPackages.LoadFeatures(path);
        if (features == null)
        {
            byte[] bytes = MapPackages.LoadBytes(path, ".json");
            if (bytes == null) return null;
            features = Of(bytes);
        }
        Keep(path, stamp, features);
        return features;
    }

    // Already read (so asking for it costs nothing)
    public static bool IsLoaded(string path)
    {
        long stamp = Stamp(path);
        lock (kept) return kept.Exists(e => e.path == path && e.stamp == stamp);
    }

    static void Keep(string path, long stamp, MapFeatures features)
    {
        lock (kept)
        {
            kept.RemoveAll(e => e.path == path);
            kept.Add(new Entry { path = path, stamp = stamp, features = features });
            while (kept.Count > Kept) kept.RemoveAt(0);
        }
    }

    // A map on disk can be built again (Edit map): its file's time and length tell
    static long Stamp(string path)
    {
        if (!MapPackages.IsFile(path)) return 0;
        try
        {
            var file = new FileInfo(path.Substring(MapPackages.FilePrefix.Length) + ".json");
            return file.Exists ? file.LastWriteTimeUtc.Ticks ^ (file.Length << 20) : 0;
        }
        catch (Exception) { return 0; }
    }

    // The features in a file's bytes (read once per array). Throws when they are not such a file.
    public static MapFeatures Of(byte[] json)
    {
        if (json == null) return null;
        if (byBytes.TryGetValue(json, out MapFeatures known)) return known;
        MapFeatures read = new Reader(json).Read();
        // (two threads may have read it at the same time: the first one's is kept)
        return byBytes.GetValue(json, _ => read);
    }

    // ---- Pressed small, for the game's own maps (MapPack) ----
    //
    // Layers, points per feature, where every line starts (from where the one before it did), then all x and all y as
    // the change of direction from corner to corner: a third of what the text takes in the download, and read in a tenth
    // of the time. Only for files as Import map file writes them: one point or one line per feature, two decimals.

    // null when the file has something else in it
    public byte[] ToPacked()
    {
        if (exact != null || partStart.Length != Count + 1) return null;
        for (int f = 0; f < Count; f++)
            if (firstPart[f] != f || (kindOf[f] != Kind.Point && kindOf[f] != Kind.Line)) return null;
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream))
        {
            w.Write(layers.Length);
            foreach (string s in layers) w.Write(s);
            w.Write(Count);
            w.Write(PointCount);
            foreach (int l in layerOf) WriteNumber(w, l);
            for (int f = 0; f < Count; f++) WriteNumber(w, (partStart[f + 1] - partStart[f]) * 2 + (kindOf[f] == Kind.Line ? 1 : 0));
            for (int axis = 0; axis < 2; axis++)
            {
                int start = 0;
                for (int f = 0; f < Count; f++)
                {
                    if (partStart[f] == partStart[f + 1]) continue;
                    int first = hundredths[partStart[f] * 2 + axis];
                    WriteNumber(w, Fold(first - start));
                    start = first;
                }
                for (int f = 0; f < Count; f++)
                    for (int k = partStart[f] + 1, step = 0; k < partStart[f + 1]; k++)
                    {
                        int next = hundredths[k * 2 + axis] - hundredths[k * 2 - 2 + axis];
                        WriteNumber(w, Fold(next - step));
                        step = next;
                    }
            }
            w.Write(down == null ? 0 : down.Count);
            if (down != null)
            {
                var features = new List<int>(down.Keys);
                features.Sort();
                foreach (int f in features)
                {
                    if (down[f] == null || down[f].Length != 2) return null;
                    w.Write(f); w.Write(down[f][0]); w.Write(down[f][1]);
                }
            }
        }
        return stream.ToArray();
    }

    public static MapFeatures FromPacked(byte[] packed)
    {
        using (var r = new BinaryReader(new MemoryStream(packed)))
        {
            var layers = new string[r.ReadInt32()];
            for (int i = 0; i < layers.Length; i++) layers[i] = r.ReadString();
            int count = r.ReadInt32(), points = r.ReadInt32();
            int at = (int)r.BaseStream.Position;
            var m = new MapFeatures
            {
                Count = count, layers = layers, layerOf = new int[count], kindOf = new Kind[count], firstPart = new int[count + 1],
                partStart = new int[count + 1], hundredths = new int[points * 2]
            };
            for (int f = 0; f < count; f++) m.layerOf[f] = ReadNumber(packed, ref at);
            for (int f = 0; f < count; f++)
            {
                int n = ReadNumber(packed, ref at);
                m.kindOf[f] = (n & 1) != 0 ? Kind.Line : Kind.Point;
                m.firstPart[f + 1] = f + 1;
                m.partStart[f + 1] = m.partStart[f] + (n >> 1);
            }
            int[] start = m.partStart, xy = m.hundredths;
            for (int axis = 0; axis < 2; axis++)
            {
                int v = 0;
                for (int f = 0; f < count; f++)
                {
                    if (start[f] == start[f + 1]) continue;
                    v += Unfold(ReadNumber(packed, ref at));
                    xy[start[f] * 2 + axis] = v;
                }
                for (int f = 0; f < count; f++)
                    for (int k = start[f] + 1, step = 0; k < start[f + 1]; k++)
                    {
                        step += Unfold(ReadNumber(packed, ref at));
                        xy[k * 2 + axis] = xy[k * 2 - 2 + axis] + step;
                    }
            }
            r.BaseStream.Position = at;
            int ways = r.ReadInt32();
            if (ways > 0) m.down = new Dictionary<int, double[]>(ways);
            for (int i = 0; i < ways; i++) m.down[r.ReadInt32()] = new[] { r.ReadDouble(), r.ReadDouble() };
            return m;
        }
    }

    static int Fold(int v) => (v << 1) ^ (v >> 31);
    static int Unfold(int v) => (int)((uint)v >> 1) ^ -(v & 1);

    // A small number in one byte, a larger one in two to five
    static void WriteNumber(BinaryWriter w, int v)
    {
        uint u = (uint)v;
        for (; u > 127; u >>= 7) w.Write((byte)(u | 128));
        w.Write((byte)u);
    }

    static int ReadNumber(byte[] b, ref int at)
    {
        uint v = b[at++];
        if (v < 128) return (int)v;
        v &= 127;
        for (int shift = 7; ; shift += 7)
        {
            uint next = b[at++];
            v |= (next & 127) << shift;
            if (next < 128) return (int)v;
        }
    }

    // The text again, byte for byte as Import map file writes it (LayerWriter in MapPackageBuilder)
    public byte[] ToJson()
    {
        var s = new List<byte>(PointCount * 18 + Count * 100);
        var names = new byte[layers.Length][];
        for (int i = 0; i < names.Length; i++) names[i] = Encoding.UTF8.GetBytes(layers[i].Replace("\\", "\\\\").Replace("\"", "\\\""));
        byte[] before = Ascii("{\"type\":\"Feature\",\"properties\":{\"Layer\":\""), point = Ascii("},\"geometry\":{\"type\":\"Point\",\"coordinates\":"),
               line = Ascii("},\"geometry\":{\"type\":\"LineString\",\"coordinates\":["), way = Ascii(",\"Down\":[");
        s.AddRange(Ascii("{\"type\":\"FeatureCollection\",\"features\":["));
        for (int f = 0; f < Count; f++)
        {
            if (f > 0) s.Add((byte)',');
            s.AddRange(before);
            s.AddRange(names[layerOf[f]]);
            s.Add((byte)'"');
            double[] d = Down(f);
            if (d != null)
            {
                s.AddRange(way);
                s.AddRange(Ascii(d[0].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
                s.Add((byte)',');
                s.AddRange(Ascii(d[1].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)));
                s.Add((byte)']');
            }
            bool isLine = kindOf[f] == Kind.Line;
            s.AddRange(isLine ? line : point);
            for (int k = partStart[f]; k < partStart[f + 1]; k++)
            {
                if (k > partStart[f]) s.Add((byte)',');
                s.Add((byte)'[');
                AddNumber(s, hundredths[k * 2]);
                s.Add((byte)',');
                AddNumber(s, hundredths[k * 2 + 1]);
                s.Add((byte)']');
            }
            if (isLine) s.Add((byte)']');
            s.Add((byte)'}');
            s.Add((byte)'}');
        }
        s.Add((byte)']');
        s.Add((byte)'}');
        return s.ToArray();
    }

    static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    // 1234 as 12.34, 1230 as 12.3, 1200 as 12
    static void AddNumber(List<byte> s, int hundredths)
    {
        if (hundredths < 0) { s.Add((byte)'-'); hundredths = -hundredths; }
        int whole = hundredths / 100, part = hundredths % 100, size = 1;
        while (whole / size >= 10) size *= 10;
        for (; size > 0; size /= 10) s.Add((byte)('0' + whole / size % 10));
        if (part == 0) return;
        s.Add((byte)'.');
        s.Add((byte)('0' + part / 10));
        if (part % 10 != 0) s.Add((byte)('0' + part % 10));
    }

    // ---- Reading the text ----

    struct Reader
    {
        readonly byte[] b;
        int at;

        readonly List<string> layers;
        readonly Dictionary<ulong, List<int>> layerByHash;
        int[] layerOf, firstPart, partStart, whole;
        Kind[] kindOf;
        double[] exact;
        int features, parts, numbers;
        Dictionary<int, double[]> down;

        public Reader(byte[] bytes)
        {
            b = bytes;
            at = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            layers = new List<string>();
            layerByHash = new Dictionary<ulong, List<int>>();
            int guess = Math.Max(16, bytes.Length / 400);
            layerOf = new int[guess]; kindOf = new Kind[guess]; firstPart = new int[guess + 1]; partStart = new int[guess + 1];
            whole = new int[Math.Max(16, bytes.Length / 9)];
            exact = null;
            features = parts = numbers = 0;
            down = null;
        }

        public MapFeatures Read()
        {
            Expect((byte)'{');
            if (!Try((byte)'}'))
            {
                do
                {
                    Name(out int from, out int to);
                    if (Is(from, to, "features")) ReadFeatures();
                    else Skip();
                }
                while (Try((byte)','));
                Expect((byte)'}');
            }
            Array.Resize(ref layerOf, features);
            Array.Resize(ref kindOf, features);
            Array.Resize(ref firstPart, features + 1);
            Array.Resize(ref partStart, parts + 1);
            firstPart[features] = parts;
            partStart[parts] = numbers / 2;
            if (exact != null) Array.Resize(ref exact, numbers);
            else Array.Resize(ref whole, numbers);
            return new MapFeatures
            {
                Count = features, layers = layers.ToArray(), layerOf = layerOf, kindOf = kindOf, firstPart = firstPart,
                partStart = partStart, hundredths = exact != null ? null : whole, exact = exact, down = down
            };
        }

        void ReadFeatures()
        {
            Expect((byte)'[');
            if (Try((byte)']')) return;
            do ReadFeature();
            while (Try((byte)','));
            Expect((byte)']');
        }

        void ReadFeature()
        {
            if (features == layerOf.Length)
            {
                Array.Resize(ref layerOf, features * 2);
                Array.Resize(ref kindOf, features * 2);
                Array.Resize(ref firstPart, features * 2 + 1);
            }
            int layer = -1;
            Kind kind = Kind.Other;
            double[] way = null;
            firstPart[features] = parts;
            Expect((byte)'{');
            if (!Try((byte)'}'))
            {
                do
                {
                    Name(out int from, out int to);
                    if (Is(from, to, "properties") && Peek() == '{')
                    {
                        Expect((byte)'{');
                        if (Try((byte)'}')) continue;
                        do
                        {
                            Name(out from, out to);
                            if (Is(from, to, "Layer") && Peek() == '"') { String(out from, out to); layer = LayerAt(from, to); }
                            else if (Is(from, to, "Down") && Peek() == '[') way = TwoNumbers();
                            else Skip();
                        }
                        while (Try((byte)','));
                        Expect((byte)'}');
                    }
                    else if (Is(from, to, "geometry") && Peek() == '{')
                    {
                        Expect((byte)'{');
                        if (Try((byte)'}')) continue;
                        do
                        {
                            Name(out from, out to);
                            if (Is(from, to, "type") && Peek() == '"')
                            {
                                String(out from, out to);
                                kind = Is(from, to, "LineString") ? Kind.Line : Is(from, to, "Point") ? Kind.Point
                                     : Is(from, to, "MultiLineString") ? Kind.MultiLine : Kind.Other;
                            }
                            else if (Is(from, to, "coordinates") && Peek() == '[') Coordinates();
                            else Skip();
                        }
                        while (Try((byte)','));
                        Expect((byte)'}');
                    }
                    else Skip();
                }
                while (Try((byte)','));
                Expect((byte)'}');
            }
            if (layer < 0) layer = LayerAt(0, 0);
            layerOf[features] = layer;
            kindOf[features] = kind;
            if (way != null) (down ?? (down = new Dictionary<int, double[]>()))[features] = way;
            features++;
        }

        // [x,y] is one part of one point, [[x,y],...] one part, [[[x,y],...],...] several
        void Coordinates()
        {
            Expect((byte)'[');
            if (Try((byte)']')) return;
            if (Peek() != '[')
            {
                StartPart();
                Point();
                return;
            }
            // Two levels or three?
            int look = at + 1;
            while (look < b.Length && b[look] <= 32) look++;
            bool several = look < b.Length && b[look] == '[';
            if (!several)
            {
                StartPart();
                do { Expect((byte)'['); Point(); }
                while (Try((byte)','));
                Expect((byte)']');
                return;
            }
            do
            {
                int depth = at;
                Expect((byte)'[');
                if (Try((byte)']')) continue;
                look = at + 1;
                while (look < b.Length && b[look] <= 32) look++;
                if (Peek() != '[' || (look < b.Length && b[look] == '['))
                {
                    at = depth;     // a MultiPolygon, deeper still: nothing in the game uses it
                    Skip();
                    continue;
                }
                StartPart();
                do { Expect((byte)'['); Point(); }
                while (Try((byte)','));
                Expect((byte)']');
            }
            while (Try((byte)','));
            Expect((byte)']');
        }

        void StartPart()
        {
            if (parts + 1 >= partStart.Length) Array.Resize(ref partStart, partStart.Length * 2);
            partStart[parts++] = numbers / 2;
        }

        // The rest of a point after its '['; a height after x and y is passed over
        void Point()
        {
            Number(true);
            Expect((byte)',');
            Number(true);
            while (Try((byte)',')) Number(false);
            Expect((byte)']');
        }

        double[] TwoNumbers()
        {
            Expect((byte)'[');
            double[] d = { Number(false), 0 };
            Expect((byte)',');
            d[1] = Number(false);
            Expect((byte)']');
            return d;
        }

        double Number(bool keep)
        {
            Space();
            int from = at;
            bool minus = at < b.Length && b[at] == '-';
            if (minus) at++;
            long digits = 0;
            int count = 0, decimals = 0;
            while (at < b.Length && (uint)(b[at] - '0') <= 9) { digits = digits * 10 + (b[at++] - '0'); count++; }
            if (at < b.Length && b[at] == '.')
            {
                at++;
                while (at < b.Length && (uint)(b[at] - '0') <= 9) { digits = digits * 10 + (b[at++] - '0'); count++; decimals++; }
            }
            bool plain = count > 0 && count <= 15 && decimals <= 15;
            if (at < b.Length && (b[at] == 'e' || b[at] == 'E' || b[at] == '+' || b[at] == '-'))
            {
                plain = false;
                while (at < b.Length && (b[at] == 'e' || b[at] == 'E' || b[at] == '+' || b[at] == '-' || (uint)(b[at] - '0') <= 9)) at++;
            }
            if (at == from) throw Broken("a number");
            double value;
            if (plain)
            {
                // Up to 15 digits divided by a power of ten: exactly what double.Parse gives
                value = digits / Ten[decimals];
                if (minus) value = -value;
            }
            else value = double.Parse(Encoding.ASCII.GetString(b, from, at - from), System.Globalization.NumberStyles.Float,
                                      System.Globalization.CultureInfo.InvariantCulture);
            if (!keep) return value;
            if (exact == null)
            {
                long cents = decimals == 2 ? digits : decimals == 1 ? digits * 10 : digits * 100;
                // ("-0" is not the same number as "0")
                if (plain && decimals <= 2 && cents <= int.MaxValue && !(minus && digits == 0))
                {
                    if (numbers == whole.Length) Array.Resize(ref whole, numbers * 2);
                    whole[numbers++] = (int)(minus ? -cents : cents);
                    return value;
                }
                exact = new double[whole.Length];
                for (int i = 0; i < numbers; i++) exact[i] = whole[i] / 100.0;
                whole = null;
            }
            if (numbers == exact.Length) Array.Resize(ref exact, numbers * 2);
            exact[numbers++] = value;
            return value;
        }

        static readonly double[] Ten = { 1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15 };

        // A few hundred layer names, one of them for each of tens of thousands of features: each is made a string once
        int LayerAt(int from, int to)
        {
            ulong hash = 14695981039346656037UL;
            for (int i = from; i < to; i++) hash = (hash ^ b[i]) * 1099511628211UL;
            if (layerByHash.TryGetValue(hash, out List<int> same))
            {
                if (same.Count == 1) return same[0];
            }
            else layerByHash[hash] = same = new List<int>();
            string name = Text(from, to);
            foreach (int i in same) if (layers[i] == name) return i;
            layers.Add(name);
            same.Add(layers.Count - 1);
            return layers.Count - 1;
        }

        string Text(int from, int to)
        {
            string raw = Encoding.UTF8.GetString(b, from, to - from);
            if (raw.IndexOf('\\') < 0) return raw;
            var s = new StringBuilder(raw.Length);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c != '\\' || i + 1 >= raw.Length) { s.Append(c); continue; }
                c = raw[++i];
                switch (c)
                {
                    case 'n': s.Append('\n'); break;
                    case 'r': s.Append('\r'); break;
                    case 't': s.Append('\t'); break;
                    case 'b': s.Append('\b'); break;
                    case 'f': s.Append('\f'); break;
                    case 'u':
                        if (i + 4 >= raw.Length) throw Broken("a letter");
                        s.Append((char)Convert.ToInt32(raw.Substring(i + 1, 4), 16));
                        i += 4;
                        break;
                    default: s.Append(c); break;
                }
            }
            return s.ToString();
        }

        void Space()
        {
            while (at < b.Length && b[at] <= 32) at++;
        }

        byte Peek()
        {
            Space();
            return at < b.Length ? b[at] : (byte)0;
        }

        bool Try(byte c)
        {
            Space();
            if (at >= b.Length || b[at] != c) return false;
            at++;
            return true;
        }

        void Expect(byte c)
        {
            if (!Try(c)) throw Broken("'" + (char)c + "'");
        }

        FormatException Broken(string wanted) => new FormatException("not a map objects file: " + wanted + " expected at byte " + at + " of " + b.Length);

        // "name": - where the name lies
        void Name(out int from, out int to)
        {
            String(out from, out to);
            Expect((byte)':');
        }

        void String(out int from, out int to)
        {
            Expect((byte)'"');
            from = at;
            while (at < b.Length && b[at] != '"') at += b[at] == '\\' ? 2 : 1;
            if (at >= b.Length) throw Broken("'\"'");
            to = at++;
        }

        bool Is(int from, int to, string name)
        {
            if (to - from != name.Length) return false;
            for (int i = 0; i < name.Length; i++) if (b[from + i] != name[i]) return false;
            return true;
        }

        // Any value
        void Skip()
        {
            Space();
            int depth = 0;
            while (at < b.Length)
            {
                byte c = b[at];
                if (c == '"') { String(out _, out _); if (depth == 0) return; continue; }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') { if (depth == 0) return; at++; if (--depth == 0) return; continue; }
                else if (c == ',' && depth == 0) return;
                at++;
            }
        }
    }
}
