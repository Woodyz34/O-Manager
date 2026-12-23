using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

// Small updates (2026-12-23). An update used to be the whole game again (657 MB for 1.0.10), when often only the code and
// a few pictures had changed. Now Build release also makes a patch per kind of computer, with only what is new since the
// last few versions, and the game puts the new version together from the files it has and the patch.
//
//   Build release  Index: every file of the game cut into pieces of about 10 kB, and each piece's fingerprint. Kept in
//                  Builds/Release/History, because the game's folder is emptied before the next build.
//                  Make: the pieces of the new game that an earlier version does not have, and for each earlier version
//                  how its files become the new ones ("take 40 MB from here in the old file, then this from the patch").
//   The game       Apply: writes the changed files to a folder of their own and checks every one of them. The files of
//                  the running game are not touched here (GameUpdater swaps them in when the game has closed).
//
// The pieces are cut where the contents say so, not at every so many bytes: something put in early in a file then moves
// the pieces after it, but does not change them.
//
// Anything unexpected throws, and GameUpdater downloads the whole game as before.
public static class GamePatch
{
    public const string Extension = ".patch";
    const int IndexMagic = 0x58444E49, Magic = 0x4843544F, Version = 1;
    const int SmallestPiece = 2048, LargestPiece = 65536;
    const uint CutMask = 0xFFF80000;    // 13 bits: a cut about every 8 kB after the smallest

    // ---- Names ----

    // "O-Manager-Windows-from-2.7.0-2.7.1.patch": the versions it can start from are in the name, so the game knows from
    // the release's list of files whether there is one for it
    public static string FileName(string asset, IEnumerable<string> versions) => Stem(asset) + string.Join("-", versions) + Extension;

    public static bool IsFor(string name, string asset, string version)
    {
        if (name == null || !name.StartsWith(Stem(asset), StringComparison.OrdinalIgnoreCase) || !name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return false;
        string versions = name.Substring(Stem(asset).Length, name.Length - Stem(asset).Length - Extension.Length);
        return Array.IndexOf(versions.Split('-'), version) >= 0;
    }

    static string Stem(string asset)
    {
        int dot = asset.IndexOf('.');
        return (dot < 0 ? asset : asset.Substring(0, dot)).Replace("-Setup", "-Windows") + "-from-";
    }

    // Which build this is, from the files that differ in every build. data: the game's data folder (with boot.config).
    // The same version number can have been built twice: then only one of them is the players'.
    public static string BuildOf(string data)
    {
        using (SHA256 sha = SHA256.Create())
        using (var all = new MemoryStream())
        {
            foreach (string name in new[] { "boot.config", "globalgamemanagers", "Managed/Assembly-CSharp.dll" })
            {
                string file = Path.Combine(data, name.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(file)) continue;
                byte[] hash = sha.ComputeHash(File.ReadAllBytes(file));
                all.Write(hash, 0, hash.Length);
            }
            if (all.Length == 0) throw new FileNotFoundException("No game in " + data);
            return Hex(sha.ComputeHash(all.ToArray()));
        }
    }

    // ---- Build release: what a version consists of ----

    struct Piece : IEquatable<Piece>
    {
        public ulong a, b;
        public bool Equals(Piece o) => a == o.a && b == o.b;
        public override bool Equals(object o) => o is Piece p && Equals(p);
        public override int GetHashCode() => (int)a;
    }

    class GameFile
    {
        public string path;         // with /
        public long length;
        public byte[] hash;         // SHA-256 of all of it
        public readonly List<Piece> pieces = new List<Piece>();
        public readonly List<int> lengths = new List<int>();
    }

    class Game
    {
        public string version, build;
        public readonly List<GameFile> files = new List<GameFile>();
    }

    // Unity's extra folders for developers, which are not in the game players get (the same as in O-Manager.iss)
    public static bool Ships(string path) =>
        path.IndexOf("DoNotShip", StringComparison.Ordinal) < 0 && path.IndexOf("DontShipIt", StringComparison.Ordinal) < 0
        && !path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase);

    // Any thread. folder: the game as players have it; data: its data folder.
    public static void WriteIndex(string folder, string data, string version, string indexFile)
    {
        Game game = Look(folder, data, version);
        Directory.CreateDirectory(Path.GetDirectoryName(indexFile));
        using (var w = new BinaryWriter(new FileStream(indexFile + ".tmp", FileMode.Create)))
        {
            w.Write(IndexMagic); w.Write(Version); w.Write(game.version); w.Write(game.build); w.Write(game.files.Count);
            foreach (GameFile f in game.files)
            {
                w.Write(f.path); w.Write(f.length); w.Write(f.hash); w.Write(f.pieces.Count);
                for (int i = 0; i < f.pieces.Count; i++) { w.Write(f.pieces[i].a); w.Write(f.pieces[i].b); w.Write(f.lengths[i]); }
            }
        }
        if (File.Exists(indexFile)) File.Delete(indexFile);
        File.Move(indexFile + ".tmp", indexFile);
    }

    static Game ReadIndex(string indexFile)
    {
        using (var r = new BinaryReader(new FileStream(indexFile, FileMode.Open, FileAccess.Read)))
        {
            if (r.ReadInt32() != IndexMagic || r.ReadInt32() != Version) throw new InvalidDataException(indexFile + " is not an index of a game");
            var game = new Game { version = r.ReadString(), build = r.ReadString() };
            int files = r.ReadInt32();
            for (int k = 0; k < files; k++)
            {
                var f = new GameFile { path = r.ReadString(), length = r.ReadInt64(), hash = r.ReadBytes(32) };
                int pieces = r.ReadInt32();
                for (int i = 0; i < pieces; i++) { f.pieces.Add(new Piece { a = r.ReadUInt64(), b = r.ReadUInt64() }); f.lengths.Add(r.ReadInt32()); }
                game.files.Add(f);
            }
            return game;
        }
    }

    static Game Look(string folder, string data, string version)
    {
        var game = new Game { version = version, build = BuildOf(data) };
        string root = Path.GetFullPath(folder).TrimEnd('\\', '/');
        var paths = new List<string>(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        paths.Sort(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            string name = path.Substring(root.Length + 1).Replace('\\', '/');
            if (!Ships(name)) continue;
            var f = new GameFile { path = name };
            Cut(path, f);
            game.files.Add(f);
        }
        return game;
    }

    static uint[] gear;

    static uint[] Gear()
    {
        var g = new uint[256];
        uint x = 0x9E3779B9;
        for (int i = 0; i < 256; i++) { x ^= x << 13; x ^= x >> 17; x ^= x << 5; g[i] = x; }
        return gear = g;
    }

    static void Cut(string path, GameFile f)
    {
        uint[] g = gear ?? Gear();
        using (SHA256 all = SHA256.Create())
        using (MD5 one = MD5.Create())
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
        {
            var b = new byte[1 << 22];
            int have = 0;
            bool end = false;
            while (true)
            {
                while (!end && have < b.Length)
                {
                    int n = stream.Read(b, have, b.Length - have);
                    if (n <= 0) { end = true; break; }
                    all.TransformBlock(b, have, n, null, 0);
                    f.length += n;
                    have += n;
                }
                int at = 0;
                while (at < have && (end || have - at >= LargestPiece))
                {
                    int most = Math.Min(LargestPiece, have - at), n = Math.Min(SmallestPiece, most);
                    uint h = 0;
                    while (n < most)
                    {
                        h = (h << 1) + g[b[at + n]];
                        n++;
                        if ((h & CutMask) == 0) break;
                    }
                    byte[] hash = one.ComputeHash(b, at, n);
                    f.pieces.Add(new Piece { a = BitConverter.ToUInt64(hash, 0), b = BitConverter.ToUInt64(hash, 8) });
                    f.lengths.Add(n);
                    at += n;
                }
                if (end && at >= have) break;
                Buffer.BlockCopy(b, at, b, 0, have - at);
                have -= at;
            }
            all.TransformFinalBlock(new byte[0], 0, 0);
            f.hash = all.Hash;
        }
    }

    // ---- Build release: the patch ----

    struct Step { public int file; public long from, length; }   // file: number in the earlier version's list, -1 = from the patch

    // Writes the patch from the earlier versions (their index files) to the one in folder. Any thread.
    public static void Make(string folder, string indexFile, IList<string> earlier, string patchFile)
    {
        Game game = ReadIndex(indexFile);
        var bases = new List<Game>();
        foreach (string file in earlier) bases.Add(ReadIndex(file));

        // Where every earlier version has every piece
        var had = new List<Dictionary<Piece, Step>>();
        var sameFile = new List<Dictionary<string, GameFile>>();
        foreach (Game g in bases)
        {
            var where = new Dictionary<Piece, Step>();
            var files = new Dictionary<string, GameFile>();
            for (int k = 0; k < g.files.Count; k++)
            {
                GameFile f = g.files[k];
                files[f.path] = f;
                long at = 0;
                for (int i = 0; i < f.pieces.Count; i++)
                {
                    if (!where.ContainsKey(f.pieces[i])) where[f.pieces[i]] = new Step { file = k, from = at, length = f.lengths[i] };
                    at += f.lengths[i];
                }
            }
            had.Add(where);
            sameFile.Add(files);
        }

        // The pieces that some earlier version does not have, once each, in the order of the new game's files
        string fresh = patchFile + ".new";
        var inPatch = new Dictionary<Piece, Step>();
        long freshLength = 0;
        using (var w = new FileStream(fresh, FileMode.Create))
        using (SHA256 sha = SHA256.Create())
        {
            foreach (GameFile f in game.files)
            {
                var missing = new List<int>();
                for (int i = 0; i < f.pieces.Count; i++)
                    if (!inPatch.ContainsKey(f.pieces[i]) && had.Exists(d => !d.ContainsKey(f.pieces[i]))) missing.Add(i);
                if (missing.Count == 0) continue;
                using (FileStream r = File.OpenRead(Path.Combine(folder, f.path.Replace('/', Path.DirectorySeparatorChar))))
                {
                    long at = 0;
                    int next = 0;
                    for (int i = 0; i < f.pieces.Count && next < missing.Count; i++)
                    {
                        if (missing[next] == i)
                        {
                            next++;
                            if (!inPatch.ContainsKey(f.pieces[i]))
                            {
                                var piece = new byte[f.lengths[i]];
                                r.Position = at;
                                ReadAll(r, piece, piece.Length);
                                w.Write(piece, 0, piece.Length);
                                inPatch[f.pieces[i]] = new Step { file = -1, from = freshLength, length = piece.Length };
                                freshLength += piece.Length;
                            }
                        }
                        at += f.lengths[i];
                    }
                }
            }
        }

        using (var file = new FileStream(patchFile + ".tmp", FileMode.Create))
        using (var w = new BinaryWriter(file))
        {
            w.Write(Magic); w.Write(Version); w.Write(game.version); w.Write(bases.Count);
            for (int g = 0; g < bases.Count; g++)
            {
                w.Write(bases[g].version);
                w.Write(bases[g].build);
                w.Write(bases[g].files.Count);
                foreach (GameFile f in bases[g].files) { w.Write(f.path); w.Write(f.length); }

                var changed = new List<GameFile>();
                var now = new HashSet<string>();
                foreach (GameFile f in game.files)
                {
                    now.Add(f.path);
                    if (!sameFile[g].TryGetValue(f.path, out GameFile old) || !Same(old.hash, f.hash)) changed.Add(f);
                }
                w.Write(changed.Count);
                foreach (GameFile f in changed)
                {
                    var steps = new List<Step>();
                    foreach (Piece p in f.pieces)
                    {
                        Step s = had[g].TryGetValue(p, out Step known) ? known : inPatch[p];
                        if (steps.Count > 0)
                        {
                            Step last = steps[steps.Count - 1];
                            if (last.file == s.file && last.from + last.length == s.from) { last.length += s.length; steps[steps.Count - 1] = last; continue; }
                        }
                        steps.Add(s);
                    }
                    w.Write(f.path); w.Write(f.length); w.Write(f.hash); w.Write(steps.Count);
                    foreach (Step s in steps) { w.Write(s.file); w.Write(s.from); w.Write(s.length); }
                }
                List<GameFile> gone = bases[g].files.FindAll(f => !now.Contains(f.path));
                w.Write(gone.Count);
                foreach (GameFile f in gone) w.Write(f.path);
            }
            w.Write(freshLength);
            w.Flush();
            using (var zip = new DeflateStream(file, CompressionLevel.Optimal, true))
            using (FileStream r = File.OpenRead(fresh)) r.CopyTo(zip, 1 << 16);
        }
        File.Delete(fresh);
        if (File.Exists(patchFile)) File.Delete(patchFile);
        File.Move(patchFile + ".tmp", patchFile);
    }

    // ---- The game ----

    public class Result
    {
        public readonly List<string> changed = new List<string>();   // written to the folder, with /
        public readonly List<string> gone = new List<string>();      // no longer in the game
    }

    // Writes the files that are new or changed in the new version to newFolder. game: the folder of the game as it is now.
    // progress gets 0 to 1. Any thread; the game may be running.
    public static Result Apply(string patchFile, string game, string data, string newFolder, Action<float> progress = null)
    {
        string build = BuildOf(data);
        var result = new Result();
        string fresh = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(newFolder)), "patch.tmp");
        using (var file = new FileStream(patchFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var r = new BinaryReader(file))
        {
            if (r.ReadInt32() != Magic || r.ReadInt32() != Version) throw new InvalidDataException("not a patch this game can read");
            r.ReadString();
            List<string> oldFiles = null;
            List<long> oldLengths = null;
            var files = new List<GameFile>();
            var stepsOf = new List<Step[]>();
            for (int bases = r.ReadInt32(); bases > 0; bases--)
            {
                r.ReadString();
                bool mine = r.ReadString() == build && oldFiles == null;
                var names = new List<string>();
                var lengths = new List<long>();
                for (int n = r.ReadInt32(); n > 0; n--) { names.Add(r.ReadString()); lengths.Add(r.ReadInt64()); }
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    var f = new GameFile { path = r.ReadString(), length = r.ReadInt64(), hash = r.ReadBytes(32) };
                    var steps = new Step[r.ReadInt32()];
                    for (int i = 0; i < steps.Length; i++) steps[i] = new Step { file = r.ReadInt32(), from = r.ReadInt64(), length = r.ReadInt64() };
                    if (mine) { files.Add(f); stepsOf.Add(steps); }
                }
                for (int n = r.ReadInt32(); n > 0; n--) { string path = r.ReadString(); if (mine) result.gone.Add(path); }
                if (mine) { oldFiles = names; oldLengths = lengths; }
            }
            if (oldFiles == null) throw new InvalidDataException("the patch is not for this build of the game");
            // The game as it is must be whole, also the files that stay
            for (int k = 0; k < oldFiles.Count; k++)
            {
                var info = new FileInfo(Inside(game, oldFiles[k]));
                if (!info.Exists || info.Length != oldLengths[k]) throw new InvalidDataException(oldFiles[k] + " is not as it was installed");
            }
            foreach (string path in result.gone) Inside(game, path);

            long freshLength = r.ReadInt64(), total = freshLength, done = 0;
            foreach (GameFile f in files) total += f.length;
            void Did(long bytes) { done += bytes; progress?.Invoke(total > 0 ? (float)(done / (double)total) : 1f); }

            Directory.CreateDirectory(newFolder);
            var buffer = new byte[1 << 20];
            using (var pieces = new FileStream(fresh, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose))
            {
                using (var zip = new DeflateStream(file, CompressionMode.Decompress, true))
                    for (int n; (n = zip.Read(buffer, 0, buffer.Length)) > 0;) { pieces.Write(buffer, 0, n); Did(n); }
                if (pieces.Length != freshLength) throw new InvalidDataException("the patch is cut short");

                var open = new Dictionary<int, FileStream>();
                try
                {
                    for (int k = 0; k < files.Count; k++)
                    {
                        GameFile f = files[k];
                        string to = Inside(newFolder, f.path);
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        using (SHA256 sha = SHA256.Create())
                        using (var w = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                        {
                            foreach (Step s in stepsOf[k])
                            {
                                FileStream from = pieces;
                                if (s.file >= 0 && !open.TryGetValue(s.file, out from))
                                    open[s.file] = from = new FileStream(Inside(game, oldFiles[s.file]), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                                from.Position = s.from;
                                for (long left = s.length; left > 0;)
                                {
                                    int n = (int)Math.Min(buffer.Length, left);
                                    ReadAll(from, buffer, n);
                                    sha.TransformBlock(buffer, 0, n, null, 0);
                                    w.Write(buffer, 0, n);
                                    left -= n;
                                    Did(n);
                                }
                            }
                            sha.TransformFinalBlock(new byte[0], 0, 0);
                            if (w.Length != f.length || !Same(sha.Hash, f.hash)) throw new InvalidDataException(f.path + " did not come out right");
                        }
                        result.changed.Add(f.path);
                    }
                }
                finally { foreach (FileStream s in open.Values) s.Dispose(); }
            }
        }
        return result;
    }

    // A file of the game; a patch can never point outside its folder
    static string Inside(string folder, string path)
    {
        string root = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException("bad path in the patch: " + path);
        return full;
    }

    static void ReadAll(Stream stream, byte[] b, int count)
    {
        for (int got = 0; got < count;)
        {
            int n = stream.Read(b, got, count - got);
            if (n <= 0) throw new EndOfStreamException("a file is shorter than it should be");
            got += n;
        }
    }

    static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "");
}
