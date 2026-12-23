using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Makes the built game's map files (Assets/StreamingAssets/MapPackages/<id>.mappack) from MapPackages/<id>/, only for maps
// with a file that has changed since the last time. See MapPack for why. About 7 seconds for the largest map, 40 for all.
//
// Build release runs this, and so does any other build. The folder is not in git.
public class MapPackCache : IPreprocessBuildWithReport
{
    static readonly string[] Files = { "map.json", "grid.bytes", "kinds.bytes", "world.bytes", "runheights.bytes", "lines.json", "points.json" };
    const string OldFolder = "Assets/Resources/MapPackages";

    public class Result
    {
        public readonly List<string> made = new List<string>();
        public readonly List<string> reused = new List<string>();
        public readonly List<string> failed = new List<string>();
        public readonly List<string> removed = new List<string>();

        public string Summary()
        {
            var lines = new List<string> { reused.Count + " map(s) unchanged, reused as they were." };
            if (made.Count > 0) lines.Add("Made again (new or changed): " + string.Join(", ", made));
            if (removed.Count > 0) lines.Add("Removed (map no longer in the game): " + string.Join(", ", removed));
            if (failed.Count > 0) lines.Add("FAILED: " + string.Join("; ", failed));
            return string.Join("\n", lines);
        }
    }

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        Result result = PrepareAll();
        if (result.failed.Count > 0) throw new BuildFailedException("Map files: " + result.Summary());
    }

    [MenuItem("Tools/O-Manager/Developer (rarely needed)/Prepare map files for the build", false, 123)]
    static void PrepareFromMenu()
    {
        EditorUtility.DisplayDialog("Map files", PrepareAll().Summary(), "OK");
    }

    public static Result PrepareAll()
    {
        var result = new Result();
        var ids = new List<string>();
        try
        {
            MoveOutOfResources();
            if (Directory.Exists(MapPack.SourceRoot))
                foreach (string folder in Directory.GetDirectories(MapPack.SourceRoot))
                    if (File.Exists(Path.Combine(folder, "grid.bytes"))) ids.Add(Path.GetFileName(folder));
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i], ready = MapPack.ReadyFile(id);
                EditorUtility.DisplayProgressBar("Map files", id, i / (float)ids.Count);
                try
                {
                    string from = MadeFrom(MapPack.SourceFolder(id));
                    if (File.Exists(ready) && MapPack.MadeFrom(ready) == from) { result.reused.Add(id); continue; }
                    var files = new List<KeyValuePair<string, byte[]>>();
                    foreach (string name in Files)
                    {
                        string file = Path.Combine(MapPack.SourceFolder(id), name);
                        if (File.Exists(file)) files.Add(new KeyValuePair<string, byte[]>(name, File.ReadAllBytes(file)));
                    }
                    string log = MapPack.Write(ready, files, from);
                    if (log.Length > 0) Debug.LogWarning("Map files of " + id + ": " + log);
                    result.made.Add(id);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    result.failed.Add(id + ": " + e.Message);
                }
            }
            if (Directory.Exists(MapPack.ReadyFolder))
                foreach (string file in Directory.GetFiles(MapPack.ReadyFolder))
                {
                    string id = Path.GetFileNameWithoutExtension(file);
                    bool gone = file.EndsWith(MapPack.Extension, StringComparison.Ordinal) && !ids.Contains(id);
                    if (!gone && !file.EndsWith(".tmp", StringComparison.Ordinal)) continue;
                    File.Delete(file);
                    if (File.Exists(file + ".meta")) File.Delete(file + ".meta");
                    if (gone) result.removed.Add(id);
                }
        }
        finally { EditorUtility.ClearProgressBar(); }
        if (result.made.Count > 0 || result.removed.Count > 0) AssetDatabase.Refresh();
        Debug.Log("Map files: " + result.Summary().Replace("\n", " "));
        return result;
    }

    // What a map's pack is made from: every file's name and contents
    static string MadeFrom(string folder)
    {
        var text = new StringBuilder();
        using (SHA1 sha = SHA1.Create())
            foreach (string name in Files)
            {
                string file = Path.Combine(folder, name);
                if (!File.Exists(file)) continue;
                using (FileStream stream = File.OpenRead(file))
                    text.Append(name).Append(' ').Append(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "")).Append('\n');
            }
        return text.ToString();
    }

    // Until 2026-12-23 the maps' files were in Resources. A map that comes in there from an older branch would be put in the
    // game twice, and its newer files not be used: they are moved to where they are kept now. The thumb stays.
    static void MoveOutOfResources()
    {
        if (!Directory.Exists(OldFolder)) return;
        bool moved = false;
        foreach (string folder in Directory.GetDirectories(OldFolder))
            foreach (string name in Files)
            {
                string from = Path.Combine(folder, name);
                if (!File.Exists(from)) continue;
                string to = Path.Combine(MapPack.SourceFolder(Path.GetFileName(folder)), name);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(from, to, true);
                File.Delete(from);
                if (File.Exists(from + ".meta")) File.Delete(from + ".meta");
                Debug.LogWarning("Map files: " + from + " moved to " + to + ". Commit both in GitHub Desktop.");
                moved = true;
            }
        if (moved) AssetDatabase.Refresh();
    }
}
