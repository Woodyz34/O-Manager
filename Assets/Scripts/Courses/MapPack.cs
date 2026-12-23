using System;
using System.Collections.Generic;
using System.IO;
using MapImport;
using UnityEngine;

// A built-in map's files (grid, ground, lines, points, world ...) in one file, laid out so that the installer can press
// it small (2026-12-22). Anders: a smaller download matters very much.
//
//   MapPackages/<id>/                                the files as Import map file makes them (in git, outside Assets)
//   Assets/StreamingAssets/MapPackages/<id>.mappack  the same files for the built game (not in git; made by MapPackCache
//                                                    in the editor, only again when a file has changed)
//
// The installer presses files with LZMA, which finds repeats but knows nothing of ground heights. So the numbers are
// written the way they are easy to press: a height as the difference from what its neighbours say it should be, low
// bytes and high bytes each on their own, a line's points as the change of direction. The heights used to be gzipped,
// which the installer can do nothing more with. Measured on the 19 maps: about 315 MB of the download before.
//
// Everything reads back to the same bytes, checked when a pack is made (a file that would not is kept as it was). One
// exception: the grid's ground heights are rounded to whole millimetres. RoundHeights does the same when the editor
// reads the files as they are, so a race is the same race in the editor and in the game.
public static class MapPack
{
    public const string FolderName = "MapPackages";
    public const string Extension = ".mappack";
    const int Magic = 0x4B504D4F;   // "OMPK"
    public const int Version = 1;

    // Where the built game has a map's pack. (Unity only tells the folder on the main thread: asked for at the start)
    public static string ReadyFolder => readyFolder ?? (readyFolder = Path.Combine(Application.streamingAssetsPath, FolderName));
    public static string ReadyFile(string id) => Path.Combine(ReadyFolder, id + Extension);
    static string readyFolder;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void FindFolder()
    {
        _ = ReadyFolder;
#if UNITY_EDITOR
        _ = SourceRoot;
#endif
    }

#if UNITY_EDITOR
    static string sourceRoot;
    public static string SourceRoot => sourceRoot ?? (sourceRoot = MapPictureFiles.FolderBesideAssets(FolderName));
    public static string SourceFolder(string id) => Path.Combine(SourceRoot, id);
#endif

    enum Method : byte { Plain, Grid, RunHeights, Features, World }

    class Entry { public string name; public Method method; public int length, stored; public long at; }
    class Pack { public long stamp; public string from; public readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(); }

    static readonly Dictionary<string, Pack> known = new Dictionary<string, Pack>();

    // ---- Reading (any thread) ----

    public static bool Has(string file, string name)
    {
        Pack pack = Open(file);
        return pack != null && pack.entries.ContainsKey(name);
    }

    // One file out of a pack ("grid.bytes"), as it was; null when it is not there
    public static byte[] Read(string file, string name)
    {
        byte[] stored = Stored(file, name, out Entry entry);
        return stored == null ? null : Decode(entry.method, stored, entry.length);
    }

    // lines.json or points.json as numbers, without making the text first; null when it is not there (or kept as text)
    public static MapFeatures Features(string file, string name)
    {
        Pack pack = Open(file);
        if (pack == null || !pack.entries.TryGetValue(name, out Entry entry) || entry.method != Method.Features) return null;
        return MapFeatures.FromPacked(Stored(file, name, out _));
    }

    // What the pack was made from (MapPackCache); null when there is no pack, or one of another version
    public static string MadeFrom(string file) => Open(file)?.from;

    static byte[] Stored(string file, string name, out Entry entry)
    {
        entry = null;
        Pack pack = Open(file);
        if (pack == null || !pack.entries.TryGetValue(name, out entry)) return null;
        var bytes = new byte[entry.stored];
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
        {
            stream.Position = entry.at;
            for (int got = 0; got < bytes.Length;)
            {
                int n = stream.Read(bytes, got, bytes.Length - got);
                if (n <= 0) throw new EndOfStreamException(file + " is cut short");
                got += n;
            }
        }
        return bytes;
    }

    static Pack Open(string file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        var info = new FileInfo(file);
        if (!info.Exists) return null;
        long stamp = info.LastWriteTimeUtc.Ticks ^ info.Length;
        lock (known)
        {
            if (known.TryGetValue(file, out Pack had) && had.stamp == stamp) return had;
        }
        var pack = new Pack { stamp = stamp };
        using (var reader = new BinaryReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)))
        {
            if (reader.ReadInt32() != Magic || reader.ReadInt32() != Version) return null;
            pack.from = reader.ReadString();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                var e = new Entry { name = reader.ReadString(), method = (Method)reader.ReadByte(), length = reader.ReadInt32(), stored = reader.ReadInt32() };
                pack.entries[e.name] = e;
            }
            long at = reader.BaseStream.Position;
            foreach (Entry e in pack.entries.Values) { e.at = at; at += e.stored; }
        }
        lock (known) known[file] = pack;
        return pack;
    }

    // ---- Making (the editor) ----

    // Writes a pack of the files, given as they are on disk (a gzipped one is unpacked first). from: what it is made from,
    // for MadeFrom. Returns what became of every file, for the log.
    public static string Write(string file, IList<KeyValuePair<string, byte[]>> files, string from)
    {
        var log = new System.Text.StringBuilder();
        var stored = new List<byte[]>();
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        using (var w = new BinaryWriter(new FileStream(file + ".tmp", FileMode.Create)))
        {
            w.Write(Magic); w.Write(Version); w.Write(from ?? ""); w.Write(files.Count);
            foreach (KeyValuePair<string, byte[]> f in files)
            {
                byte[] plain = MapPackages.Unpack(f.Value);
                if (f.Key == "grid.bytes") RoundHeights(plain);
                Method method = MethodFor(f.Key);
                byte[] made = method == Method.Plain ? plain : null;
                if (made == null)
                {
                    try
                    {
                        made = Encode(method, plain);
                        if (made != null && !SameBytes(Decode(method, made, plain.Length), method == Method.World ? WorldLayer.Unpacked(plain) : plain)) made = null;
                    }
                    catch (Exception) { made = null; }
                    if (made == null) { made = plain; method = Method.Plain; log.Append(f.Key).Append(" kept as it was; "); }
                }
                w.Write(f.Key); w.Write((byte)method); w.Write(plain.Length); w.Write(made.Length);
                stored.Add(made);
            }
            foreach (byte[] b in stored) w.Write(b);
        }
        if (File.Exists(file)) File.Delete(file);
        File.Move(file + ".tmp", file);
        lock (known) known.Remove(file);
        return log.ToString();
    }

    static Method MethodFor(string name)
    {
        switch (name)
        {
            case "grid.bytes": return Method.Grid;
            case "runheights.bytes": return Method.RunHeights;
            case "lines.json": case "points.json": return Method.Features;
            case "world.bytes": return Method.World;
        }
        return Method.Plain;
    }

    static byte[] Encode(Method method, byte[] plain)
    {
        switch (method)
        {
            case Method.Grid: return PackGrid(plain);
            case Method.RunHeights: return PackRunHeights(plain);
            case Method.Features: return PackFeatures(plain);
            case Method.World: return WorldLayer.Unpacked(plain);   // (WorldLayer.FromBytes reads both kinds)
        }
        return plain;
    }

    static byte[] Decode(Method method, byte[] stored, int length)
    {
        switch (method)
        {
            case Method.Grid: return UnpackGrid(stored, length);
            case Method.RunHeights: return UnpackRunHeights(stored, length);
            case Method.Features: return UnpackFeatures(stored, length);
        }
        return stored;
    }

    static bool SameBytes(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    // ---- lines.json and points.json: the features (MapFeatures.ToPacked), then what comes after them in the text ----
    // (the answers about the contours, "HeightAnswers", in points.json)

    static byte[] PackFeatures(byte[] plain)
    {
        MapFeatures features = MapFeatures.Of(plain);
        byte[] packed = features.ToPacked();
        if (packed == null) return null;
        int same = features.ToJson().Length - 1;    // all but the last }
        if (same > plain.Length) return null;
        var both = new byte[packed.Length + plain.Length - same];
        Buffer.BlockCopy(packed, 0, both, 0, packed.Length);
        Buffer.BlockCopy(plain, same, both, packed.Length, plain.Length - same);
        return both;
    }

    static byte[] UnpackFeatures(byte[] stored, int length)
    {
        byte[] json = MapFeatures.FromPacked(stored).ToJson();
        int same = json.Length - 1, rest = length - same;
        if (rest <= 1) return json;
        var plain = new byte[length];
        Buffer.BlockCopy(json, 0, plain, 0, same);
        Buffer.BlockCopy(stored, stored.Length - rest, plain, same, rest);
        return plain;
    }

    // ---- The walkability grid (GridBinary version 2) ----

    const int GridHead = 8 + 20 + 8;    // magic, version, bounds and cell size, rows and columns

    static bool GridShape(byte[] b, out int rows, out int cols, out int heightsAt, out int end)
    {
        rows = cols = heightsAt = end = 0;
        if (b == null || b.Length < GridHead || !GridBinary.IsVersion2(b)) return false;
        rows = BitConverter.ToInt32(b, GridHead - 8);
        cols = BitConverter.ToInt32(b, GridHead - 4);
        if (rows <= 0 || cols <= 0) return false;
        long cells = (long)rows * cols, stop = GridHead + cells * 8 + 1;
        if (stop > b.Length) return false;
        heightsAt = (int)(GridHead + cells * 4 + 1);
        end = (int)stop;
        return true;
    }

    // The grid's ground heights to whole millimetres, in place (see the top). Grids of players' own maps are left alone.
    public static byte[] RoundHeights(byte[] grid)
    {
        if (!GridShape(grid, out int rows, out int cols, out int at, out _)) return grid;
        var h = new float[rows * cols];
        Buffer.BlockCopy(grid, at, h, 0, h.Length * 4);
        for (int i = 0; i < h.Length; i++)
        {
            if (!(Math.Abs(h[i]) < 100000f)) return grid;
            h[i] = Metres(Millimetres(h[i]));
        }
        Buffer.BlockCopy(h, 0, grid, at, h.Length * 4);
        return grid;
    }

    static int Millimetres(float metres) => (int)Math.Round(metres * 1000.0);
    static float Metres(int millimetres) => (float)(millimetres / 1000.0);

    static byte[] PackGrid(byte[] b)
    {
        if (!GridShape(b, out int rows, out int cols, out int heightsAt, out int end)) return null;
        int n = rows * cols;
        // The speeds are a few different numbers: a list of them, and which one every cell has
        var speeds = new int[n];
        Buffer.BlockCopy(b, GridHead, speeds, 0, n * 4);
        var number = new Dictionary<int, int>();
        var different = new List<int>();
        var which = new int[n];
        for (int i = 0; i < n; i++)
        {
            if (!number.TryGetValue(speeds[i], out int k))
            {
                if (different.Count == 65536) return null;
                number[speeds[i]] = k = different.Count;
                different.Add(speeds[i]);
            }
            which[i] = k;
        }
        var h = new float[n];
        Buffer.BlockCopy(b, heightsAt, h, 0, n * 4);
        var mm = new int[n];
        for (int i = 0; i < n; i++) mm[i] = Millimetres(h[i]);
        FromNeighbours(mm, cols);

        var stream = new MemoryStream(b.Length / 2);
        using (var w = new BinaryWriter(stream))
        {
            w.Write(b, 0, GridHead);
            w.Write(b[heightsAt - 1]);
            w.Write(different.Count);
            foreach (int v in different) w.Write(v);
            w.Write(Planes(which, 0, n, different.Count > 256 ? 2 : 1));
            WriteNumbers(w, mm);
            w.Write(b, end, b.Length - end);
        }
        return stream.ToArray();
    }

    static byte[] UnpackGrid(byte[] s, int length)
    {
        int rows = BitConverter.ToInt32(s, GridHead - 8), cols = BitConverter.ToInt32(s, GridHead - 4), n = rows * cols;
        var b = new byte[length];
        Buffer.BlockCopy(s, 0, b, 0, GridHead);
        int at = GridHead, to = GridHead + n * 4;
        b[to++] = s[at++];
        var different = new int[BitConverter.ToInt32(s, at)];
        Buffer.BlockCopy(s, at + 4, different, 0, different.Length * 4);
        at += 4 + different.Length * 4;
        var cells = new int[n];
        if (different.Length > 256) for (int i = 0; i < n; i++) cells[i] = different[s[at + i] | s[at + n + i] << 8];
        else for (int i = 0; i < n; i++) cells[i] = different[s[at + i]];
        at += different.Length > 256 ? n * 2 : n;
        Buffer.BlockCopy(cells, 0, b, GridHead, n * 4);

        ReadNumbers(s, ref at, cells);
        AndBack(cells, cols);
        var h = new float[n];
        for (int i = 0; i < n; i++) h[i] = Metres(cells[i]);
        Buffer.BlockCopy(h, 0, b, to, n * 4);
        to += n * 4;
        if (s.Length - at != length - to) throw new InvalidDataException("The map's grid is broken");
        Buffer.BlockCopy(s, at, b, to, length - to);
        return b;
    }

    // ---- The 3D ground (runheights.bytes, unzipped): RunContours' heights, then RunTownGround's one or two ----

    static List<int> GroundRegions(byte[] b, out int rows, out int cols)
    {
        var at = new List<int>();
        rows = cols = 0;
        if (b.Length < 44) return at;
        rows = BitConverter.ToInt32(b, 32);
        cols = BitConverter.ToInt32(b, 36);
        long bytes = (long)rows * cols * 2;
        if (rows <= 0 || cols <= 0 || 44 + bytes > b.Length) return at;
        at.Add(44);
        long town = 44 + bytes + 13;
        if (town + bytes > b.Length) return at;
        at.Add((int)town);
        if (b[town - 1] == 2 && town + 2 * bytes <= b.Length) at.Add((int)(town + bytes));
        return at;
    }

    static byte[] PackRunHeights(byte[] b)
    {
        List<int> regions = GroundRegions(b, out int rows, out int cols);
        if (regions.Count == 0) return null;
        int n = rows * cols;
        var stream = new MemoryStream(b.Length);
        using (var w = new BinaryWriter(stream))
        {
            w.Write(rows); w.Write(cols); w.Write(regions.Count);
            foreach (int at in regions) w.Write(at);
            int from = 0;
            foreach (int at in regions)
            {
                w.Write(b, from, at - from);
                // (the difference between the town's ground and the bare ground is nothing nearly everywhere: often best as it is)
                var plain = new int[n];
                for (int i = 0; i < n; i++) plain[i] = (short)(b[at + i * 2] | b[at + i * 2 + 1] << 8);
                var close = (int[])plain.Clone();
                FromNeighbours(close, cols);
                for (int i = 0; i < n; i++) close[i] = (short)close[i];
                bool near = Bits(close) < Bits(plain);
                w.Write(near);
                w.Write(Planes(near ? close : plain, 0, n, 2, true));
                from = at + n * 2;
            }
            w.Write(b, from, b.Length - from);
        }
        return stream.ToArray();
    }

    static byte[] UnpackRunHeights(byte[] s, int length)
    {
        int rows = BitConverter.ToInt32(s, 0), cols = BitConverter.ToInt32(s, 4), count = BitConverter.ToInt32(s, 8), n = rows * cols;
        var b = new byte[length];
        int read = 12 + count * 4, to = 0;
        var v = new int[n];
        for (int k = 0; k < count; k++)
        {
            int at = BitConverter.ToInt32(s, 12 + k * 4);
            Buffer.BlockCopy(s, read, b, to, at - to);
            read += at - to;
            bool near = s[read++] != 0;
            for (int i = 0; i < n; i++)
            {
                int z = s[read + i] | s[read + n + i] << 8;
                v[i] = (z >> 1) ^ -(z & 1);
            }
            read += n * 2;
            if (near) AndBack(v, cols);
            for (int i = 0, o = at; i < n; i++, o += 2) { b[o] = (byte)v[i]; b[o + 1] = (byte)(v[i] >> 8); }
            to = at + n * 2;
        }
        if (s.Length - read != length - to) throw new InvalidDataException("The map's ground is broken");
        Buffer.BlockCopy(s, read, b, to, length - to);
        return b;
    }

    // ---- Numbers that are easy to press ----

    // Every number as its difference from left + above - above left: nothing at all on an even slope
    static void FromNeighbours(int[] v, int cols)
    {
        unchecked
        {
            int rows = v.Length / cols;
            for (int r = rows - 1; r >= 0; r--)
                for (int c = cols - 1, i = r * cols + c; c >= 0; c--, i--)
                {
                    int left = c > 0 ? v[i - 1] : 0, above = r > 0 ? v[i - cols] : 0, corner = c > 0 && r > 0 ? v[i - cols - 1] : 0;
                    v[i] -= left + above - corner;
                }
        }
    }

    static void AndBack(int[] v, int cols)
    {
        unchecked
        {
            int rows = v.Length / cols;
            for (int r = 0, i = 0; r < rows; r++)
            {
                int row = 0;
                if (r == 0) for (int c = 0; c < cols; c++, i++) { row += v[i]; v[i] = row; }
                else for (int c = 0; c < cols; c++, i++) { row += v[i]; v[i] = row + v[i - cols]; }
            }
        }
    }

    // About how many bits the numbers take, to choose between two ways of writing them
    static double Bits(int[] v)
    {
        var count = new Dictionary<int, int>();
        foreach (int x in v) { count.TryGetValue(x, out int k); count[x] = k + 1; }
        double bits = 0;
        foreach (int k in count.Values) bits -= k * Math.Log(k / (double)v.Length, 2);
        return bits;
    }

    static int ZigZag(int v) => (v << 1) ^ (v >> 31);

    // All the low bytes, then all the next ones ...
    static byte[] Planes(int[] v, int from, int n, int bytes, bool signed = false)
    {
        var planes = new byte[n * bytes];
        for (int i = 0; i < n; i++)
        {
            int z = signed ? ZigZag(v[from + i]) : v[from + i];
            for (int k = 0; k < bytes; k++) planes[k * n + i] = (byte)(z >> (8 * k));
        }
        return planes;
    }

    // Numbers with a sign, in as many bytes as the largest needs
    static void WriteNumbers(BinaryWriter w, int[] v)
    {
        uint most = 0;
        foreach (int x in v) most |= (uint)ZigZag(x);
        byte bytes = (byte)(most < 1 << 8 ? 1 : most < 1 << 16 ? 2 : most < 1 << 24 ? 3 : 4);
        w.Write(bytes);
        w.Write(Planes(v, 0, v.Length, bytes, true));
    }

    static void ReadNumbers(byte[] s, ref int at, int[] v)
    {
        int bytes = s[at++], n = v.Length;
        for (int i = 0; i < n; i++)
        {
            uint z = s[at + i];
            for (int k = 1; k < bytes; k++) z |= (uint)s[at + k * n + i] << (8 * k);
            v[i] = (int)(z >> 1) ^ -(int)(z & 1);
        }
        at += n * bytes;
    }
}
