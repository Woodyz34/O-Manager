using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using MapImport;

// A town's finished ground, made once with the map (2026-12-12, Anders: a map may take long to import or update, "men sen
// när man spelar ska det gå väldigt fort. Då ska allt vara redan gjort"). Walls and stairs between the contours
// (RunTerraces), one height for streets, bridges and tunnels together (RunTownLevels) and the landings (RunLandings) took
// 17 s on the ML test map at every start of a race. The import works them out and adds them to the map's runheights.bytes,
// after the ground from the contours; a race only reads them. A map imported before that gets them worked out the first time
// it is run, and then kept on that computer (RunGround).
//
// RAISE Version WHENEVER RunTerraces, RunTownLevels, RunLandings, or what they use of TvTown, GIVES OTHER HEIGHTS, and make
// the built-in maps again (Tools > O-Manager > Developer > Make the towns' ground again). Otherwise the maps keep the old heights.
public static class RunTownGround
{
    public const int Version = 1;

    const int Magic = 0x31475754;   // "TWG1"

    // Which version of the ready 3D ground a map has (MapPackageInfo.groundVersion): goes up by itself when the ground from
    // the contours or a town's ground gets a new version, and then "Update your maps" asks for the map (MapUpdates)
    public static int Newest(string mapType) => RunContours.NewestVersion * 100 + (mapType == "sprint" || mapType == "both" ? Version : 0);

    // The 3D ground in a map's folder is from older code than this game's, so it would be worked out again at a race
    public static bool IsOld(MapPackageInfo info, string folder)
    {
        if (info == null || !info.hasHeights) return false;
        if (info.groundVersion > 0) return info.groundVersion < Newest(info.mapType);
        // Made before 2026-12-12, when the version was not written down: no town had its ground ready then; of a forest map
        // the file itself says
        if (info.mapType == "sprint" || info.mapType == "both") return true;
        try
        {
            using (var file = File.OpenRead(Path.Combine(folder, "runheights.bytes")))
            using (var gz = new GZipStream(file, CompressionMode.Decompress))
            using (var r = new BinaryReader(gz))
            {
                r.ReadInt32();
                return r.ReadInt32() < RunContours.Version;
            }
        }
        catch (Exception) { return true; }
    }

    // The whole work, from the ground the contours give
    public static TvHeights Make(TvHeights contours, WorldLayer layer, TvTown town, byte[] linesJson, float interval, Action<string> log = null)
    {
        // (first of all: which floor each part of the town lies on, where that is written down)
        float[] bridges = null;
        TvHeights ground = contours;
        try { ground = RunTownFloors.Apply(ground, layer, out bridges, log); }
        catch (Exception e) { log?.Invoke("floors failed: " + e.Message); }
        TvHeights made = ground;
        try { made = RunTerraces.Apply(made, RunContourField.ReadLines(linesJson), layer, interval, log) ?? ground; }
        catch (Exception e) { log?.Invoke("terraces failed: " + e.Message); }
        TvHeights terraced = made;
        try { made = RunTownLevels.Apply(made, layer, town, RunContourField.ReadLines(linesJson), log) ?? terraced; }
        catch (Exception e) { log?.Invoke("town levels failed: " + e.Message); }
        if (made != null && !ReferenceEquals(made, ground) && !ReferenceEquals(made.h, ground.h)) RunTownFloors.HoldDecks(made, ground, layer);
        // Under the floors' bridges the land is the street below
        if (bridges != null && made.land?.h != null)
        {
            TvHeights l = made.land;
            var h = (float[])l.h.Clone();
            for (int k = 0; k < h.Length; k++) h[k] -= bridges[k];
            made.land = new TvHeights { cell = l.cell, minx = l.minx, miny = l.miny, rows = l.rows, cols = l.cols, h = h };
        }
        try { RunTownFloors.AddRamps(made, contours, layer); }
        catch (Exception e) { log?.Invoke("ramps failed: " + e.Message); }
        return made;
    }

    // runheights.bytes (RunContours.Bake, gzipped) with the town's ground added, for a map package. The same bytes back
    // when it can't be made: the race then works it out itself. world: the package's world.bytes.
    public static byte[] AddTo(byte[] runHeights, byte[] world, byte[] linesJson, float interval, Action<string> log = null)
    {
        if (runHeights == null || world == null || linesJson == null) return runHeights;
        try
        {
            byte[] plain = Unzip(runHeights);
            TvHeights ground = RunContours.Unpack(plain);
            if (ground == null || ground.h == null) return runHeights;
            // (a layer of its own: making the town shows the ground under out-of-bounds areas in it)
            WorldLayer layer = WorldLayer.FromBytes(Unzip(world));
            if (layer == null) return runHeights;
            TvTown town = TvTown.Make(layer, linesJson, null);
            byte[] part = ToBytes(Make(ground, layer, town, linesJson, interval, log), ground, Key(ground, layer, linesJson, interval, false));
            if (part == null) return runHeights;
            int end = RunContours.PackageLength(ground);
            if (end > plain.Length) return runHeights;
            var zipped = new MemoryStream();
            using (var gz = new GZipStream(zipped, CompressionLevel.Optimal, true))
            {
                gz.Write(plain, 0, end);
                gz.Write(part, 0, part.Length);
            }
            return zipped.ToArray();
        }
        catch (Exception e)
        {
            log?.Invoke("town ground failed: " + e.Message);
            return runHeights;
        }
    }

    // The town's ground out of an unzipped runheights.bytes; null when it has none, or one made from something else or by
    // another version. ground: what RunContours.FromPackage read from the same bytes.
    public static TvHeights FromPackage(byte[] plain, TvHeights ground, WorldLayer layer, byte[] linesJson, float interval)
    {
        if (plain == null || ground == null || ground.h == null) return null;
        int at = RunContours.PackageLength(ground);
        return at >= plain.Length ? null : Read(plain, at, ground, Key(ground, layer, linesJson, interval, false));
    }

    // ---- Kept on this computer, for a map imported before its towns' ground was made with it ----

    public static TvHeights Load(string file, TvHeights ground, WorldLayer layer, byte[] linesJson, float interval)
    {
        try { return File.Exists(file) ? Read(Unzip(File.ReadAllBytes(file)), 0, ground, Key(ground, layer, linesJson, interval, true)) : null; }
        catch (Exception) { return null; }
    }

    public static void Save(string file, TvHeights made, TvHeights ground, WorldLayer layer, byte[] linesJson, float interval)
    {
        try
        {
            byte[] part = ToBytes(made, ground, Key(ground, layer, linesJson, interval, true));
            if (part == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var output = new FileStream(file + ".tmp", FileMode.Create))
            using (var gz = new GZipStream(output, CompressionLevel.Fastest)) gz.Write(part, 0, part.Length);
            File.Copy(file + ".tmp", file, true);
            File.Delete(file + ".tmp");
        }
        catch (Exception) { }
    }

    // ---- The bytes: the heights as centimetres off the ground from the contours (mostly nothing, so it packs well) ----

    static byte[] ToBytes(TvHeights made, TvHeights ground, int key)
    {
        if (made == null || made.h == null || made.h.Length != ground.h.Length) return null;
        bool land = made.land != null && made.land.h != null && !ReferenceEquals(made.land, ground);
        if (land && made.land.h.Length != ground.h.Length) return null;
        var stream = new MemoryStream(ground.h.Length * (land ? 4 : 2) + 1024);
        using (var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            w.Write(Magic); w.Write(Version); w.Write(key);
            w.Write((byte)(made.land == null ? 0 : land ? 2 : 1));
            byte[] d = Off(made.h, ground.h);
            if (d == null) return null;
            w.Write(d);
            if (land)
            {
                d = Off(made.land.h, ground.h);
                if (d == null) return null;
                w.Write(d);
            }
            w.Write(made.landings == null ? -1 : made.landings.Count);
            if (made.landings != null)
                foreach (TvLanding l in made.landings)
                {
                    w.Write(l.minE); w.Write(l.minN); w.Write(l.cols); w.Write(l.rows); w.Write(l.level);
                    var bits = new byte[(l.inside.Length + 7) / 8];
                    for (int i = 0; i < l.inside.Length; i++) if (l.inside[i]) bits[i >> 3] |= (byte)(1 << (i & 7));
                    w.Write(bits);
                }
            // (the landings that slope, after all the rest: only a town with floors has any)
            if (made.landings != null && made.landings.Exists(l => l.climb != null))
                for (int k = 0; k < made.landings.Count; k++)
                    if (made.landings[k].climb != null)
                    {
                        w.Write(k);
                        foreach (float v in made.landings[k].climb) w.Write(v);
                    }
        }
        return stream.ToArray();
    }

    static byte[] Off(float[] a, float[] b)
    {
        var bytes = new byte[a.Length * 2];
        for (int i = 0; i < a.Length; i++)
        {
            double d = Math.Round((a[i] - (double)b[i]) * 100.0);
            if (!(Math.Abs(d) < 32000.0)) return null;
            int q = (int)d;
            bytes[i * 2] = (byte)q; bytes[i * 2 + 1] = (byte)(q >> 8);
        }
        return bytes;
    }

    static float[] On(BinaryReader r, float[] b)
    {
        byte[] bytes = r.ReadBytes(b.Length * 2);
        if (bytes.Length != b.Length * 2) return null;
        var a = new float[b.Length];
        for (int i = 0; i < a.Length; i++) a[i] = b[i] + (short)(bytes[i * 2] | bytes[i * 2 + 1] << 8) * 0.01f;
        return a;
    }

    static TvHeights Read(byte[] bytes, int at, TvHeights g, int key)
    {
        try
        {
            if (bytes.Length < at + 17 || BitConverter.ToInt32(bytes, at) != Magic || BitConverter.ToInt32(bytes, at + 4) != Version
                || BitConverter.ToInt32(bytes, at + 8) != key) return null;
            TvHeights Like(float[] h) => new TvHeights { cell = g.cell, minx = g.minx, miny = g.miny, rows = g.rows, cols = g.cols, h = h };
            using (var r = new BinaryReader(new MemoryStream(bytes, at + 12, bytes.Length - at - 12)))
            {
                int land = r.ReadByte();
                TvHeights made = Like(On(r, g.h));
                if (land == 1) made.land = g;
                else if (land == 2) made.land = Like(On(r, g.h));
                if (made.h == null || (land == 2 && made.land.h == null)) return null;
                int count = r.ReadInt32();
                if (count < 0) return made;
                made.landings = new List<TvLanding>(count);
                for (int k = 0; k < count; k++)
                {
                    var l = new TvLanding { minE = r.ReadSingle(), minN = r.ReadSingle(), cols = r.ReadInt32(), rows = r.ReadInt32(), level = r.ReadSingle() };
                    if (l.cols <= 0 || l.rows <= 0 || (long)l.cols * l.rows > 1000000) return null;
                    l.inside = new bool[l.cols * l.rows];
                    byte[] bits = r.ReadBytes((l.inside.Length + 7) / 8);
                    if (bits.Length != (l.inside.Length + 7) / 8) return null;
                    for (int i = 0; i < l.inside.Length; i++) l.inside[i] = (bits[i >> 3] & 1 << (i & 7)) != 0;
                    made.landings.Add(l);
                }
                while (r.BaseStream.Position + 28 <= r.BaseStream.Length)
                {
                    int k = r.ReadInt32();
                    var climb = new float[6];
                    for (int i = 0; i < 6; i++) climb[i] = r.ReadSingle();
                    if (k < 0 || k >= count) return null;
                    made.landings[k].climb = climb;
                }
                return made;
            }
        }
        catch (Exception) { return null; }
    }

    // What the town's ground was made from: the map's cells and lines, its interval, and the ground from the contours (heights:
    // in a map package that ground lies in the same file, so only its size is looked at)
    static int Key(TvHeights g, WorldLayer layer, byte[] linesJson, float interval, bool heights)
    {
        unchecked
        {
            uint k = 2166136261;
            void Add(int v) { k = (k ^ (uint)v) * 16777619; k ^= k >> 13; }
            Add(g.rows); Add(g.cols); Add((int)Math.Round(interval * 100f));
            if (heights) foreach (float v in g.h) Add((int)Math.Round(v * 20f));
            if (layer != null && layer.cells != null) { Add(layer.cols); foreach (byte b in layer.cells) Add(b); }
            // (without carriage returns: a checkout may have turned the line ends into CR LF)
            if (linesJson != null) foreach (byte b in linesJson) if (b != 13) Add(b);
            // (2026-12-29: long tag lines no longer part the ground; only a map with tag lines is worked out again)
            if (linesJson != null && RunContourField.ReadTags(linesJson).Count > 0) Add(2);
            // (2027-01-01: bridges with triangles along their sides, and the floors; only such maps are worked out again)
            if (TvTown.HasTaggedBridges(layer)) Add(3);
            // (2027-01-02: bridge lines and dashed lines without another side; only such maps. RAISE THE NUMBER when TvTownLoneLines
            // finds other things)
            if (layer != null && layer.loneLines) Add(50);
            if (RunTownFloors.Of(layer) is RunTownFloors.Town floors) { Add(4); Add(floors.Key); }
            return (int)k;
        }
    }

    static byte[] Unzip(byte[] b)
    {
        if (b == null || b.Length < 2 || b[0] != 0x1f || b[1] != 0x8b) return b;
        using (var gz = new GZipStream(new MemoryStream(b), CompressionMode.Decompress))
        using (var plain = new MemoryStream())
        {
            gz.CopyTo(plain);
            return plain.ToArray();
        }
    }
}
