using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MapImport;
using UnityEditor;
using UnityEngine;

// Tools > O-Manager > Maps for the next release: everything to do with the maps before a new version of the game
// (2026-12-12, Anders: one simple thing to press before every update, that builds in what is not up to date, takes it out
// of the cloud, and still shows the maps he once chose Ignore on).
//
// It lists every map players have in Unity Cloud and says what it is compared with the game:
//   New                   not in the game: build it in, or delete it from the cloud
//   Newer than the game's build it in, then delete it from the cloud
//   Same as the game's    only deleted from the cloud (built in again first when the game's was made with older map rules)
//   Older than the game's only deleted from the cloud: it must never take the place of the newer one
// and the maps in the game that were made with older map rules and have their map file on this computer.
//
// Nothing is deleted from the cloud before all its files are in SentInMaps on this computer, and, when it is built in,
// before the game has that version. A map its sender sends in again meanwhile is left alone.
public class MapReleaseWindow : EditorWindow
{
    enum What { BuildIn, Delete, Leave }
    static readonly string[] CloudChoices = { "Build into the game, then delete from the cloud", "Delete from the cloud only", "Leave it" };
    static readonly string[] BuiltInChoices = { "Build again", "-", "Leave it" };

    class Row
    {
        public SentMapsDownloader.Remote cloud;   // null: a map in the game, made with older rules
        public string source;                     // then: its map file on this computer
        public MapPackageInfo info;
        public string id, name, status, detail, result;
        public bool older;                        // than the one in the game: never built in
        public What what;
        public bool done;
    }

    readonly List<Row> rows = new List<Row>();
    readonly List<string> noFile = new List<string>();   // in the game with older rules, and no map file here
    string status = "";
    bool busy, looked;
    Vector2 scroll;

    [MenuItem("Tools/O-Manager/Maps for the next release...", false, 30)]
    static void Open()
    {
        var window = GetWindow<MapReleaseWindow>(true, "Maps for the next release");
        window.minSize = new Vector2(760, 480);
        if (!window.busy) _ = window.Look();
    }

    static string FolderOf(string id) => MapPack.SourceFolder(id);

    // ---- Looking ----

    async Task Look()
    {
        rows.Clear();
        noFile.Clear();
        looked = false;
        if (!SentMapsDownloader.HasKey)
        {
            SetStatus("The key to Unity Cloud is not saved on this computer yet.");
            return;
        }
        busy = true;
        try
        {
            SetStatus("Looking for maps in the cloud...");
            foreach (SentMapsDownloader.Remote m in await SentMapsDownloader.ListWithInfo()) rows.Add(Compare(m));
            OnlyNewestOfEach();
            FindOldBuiltIn();
            rows.Sort((a, b) => a.what != b.what ? a.what.CompareTo(b.what) : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
            looked = true;
            SetStatus(rows.Count == 0 ? "Everything is done: the cloud is empty and the game's maps are up to date." : "");
        }
        catch (Exception e)
        {
            Debug.LogWarning("Maps for the next release: " + e);
            SetStatus("Could not look in the cloud: " + e.Message);
        }
        finally
        {
            busy = false;
            Repaint();
        }
    }

    static Row Compare(SentMapsDownloader.Remote m)
    {
        MapPackageInfo sent = m.keys.Exists(k => k.EndsWith("-info.json", StringComparison.Ordinal)) ? SentMapsDownloader.ReadInfo(m) : null;
        var row = new Row { cloud = m, info = sent, id = m.Id, name = sent != null && !string.IsNullOrEmpty(sent.name) ? sent.name : m.Id };
        if (sent == null || m.SourceFile == null)
        {
            row.status = "Not a whole map";
            row.detail = "some of its files are missing, so it can't be built";
            row.older = true;
            row.what = What.Leave;
            return row;
        }
        row.detail = "Sent by " + Or(sent.sender) + ", " + Or(sent.ownerClub) + ", " + Or(sent.contact);
        MapPackageInfo built = MapUpdates.ReadInfo(FolderOf(row.id));
        if (built == null)
        {
            row.status = "New";
            row.what = What.BuildIn;
            // From before the game wrote down which version a map is: he most likely said no to it long ago
            if (sent.editedAt <= 0) { row.status = "New, but sent in long ago"; row.what = What.Leave; }
        }
        else if (sent.editedAt < built.editedAt)
        {
            row.status = "Older than the game's";
            row.older = true;
            row.what = What.Delete;
        }
        else if (sent.editedAt > built.editedAt)
        {
            row.status = "Newer than the game's";
            row.what = What.BuildIn;
            // Two players may have maps with the same name
            if (!string.IsNullOrEmpty(built.sender) && !string.IsNullOrEmpty(sent.sender) && !string.Equals(built.sender.Trim(), sent.sender.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                row.status += ", from someone else";
                row.detail += ". The game's was sent by " + built.sender + ": check that it is the same map";
                row.what = What.Leave;
            }
        }
        else if (Unfinished(FolderOf(row.id)))
        {
            row.status = "Stopped halfway last time";
            row.what = What.BuildIn;
        }
        else if (built.rulesVersion < SymbolRules.RulesVersion)
        {
            row.status = "In the game, made with older map rules";
            row.what = What.BuildIn;
        }
        else
        {
            row.status = "In the game already";
            row.what = What.Delete;
        }
        if (row.what == What.BuildIn && !sent.permissionConfirmed)
        {
            row.detail += ". The club's permission is NOT confirmed";
            row.what = What.Leave;
        }
        return row;
    }

    // Unity was closed (or ran out of memory) while the map was built in: the thumbnail is moved from the map's folder in the last
    // step, after the picture (MapImportMenu.Bake)
    static bool Unfinished(string folder) => File.Exists(Path.Combine(folder, "thumb.png"));

    // Two players' copies of the same map: only the newest is built in
    void OnlyNewestOfEach()
    {
        foreach (Row a in rows)
        {
            if (a.older || a.info == null) continue;
            foreach (Row b in rows)
            {
                if (b == a || b.older || b.info == null || b.id != a.id || b.info.editedAt > a.info.editedAt) continue;
                if (b.info.editedAt == a.info.editedAt && rows.IndexOf(b) < rows.IndexOf(a)) continue;
                // Not deleted by itself: it may be another map with the same name
                b.status = "Same name as a newer one in the cloud";
                b.older = true;
                b.what = What.Leave;
            }
        }
    }

    // The game's own maps from older map rules, with their map file on this computer (one that only lacks its 3D ground is
    // seen to by Build release)
    void FindOldBuiltIn()
    {
        if (!Directory.Exists(MapPack.SourceRoot)) return;
        foreach (string folder in Directory.GetDirectories(MapPack.SourceRoot))
        {
            MapPackageInfo built = MapUpdates.ReadInfo(folder);
            bool half = Unfinished(folder);
            if (built == null || (built.rulesVersion >= SymbolRules.RulesVersion && !half)) continue;
            if (rows.Exists(r => r.id == built.id && r.what == What.BuildIn)) continue;
            string source = SourceOf(built);
            if (source == null) { noFile.Add(built.name); continue; }
            rows.Add(new Row
            {
                id = built.id, name = built.name, info = built, source = source, what = What.BuildIn,
                status = half ? "Stopped halfway last time" : "In the game, made with older map rules", detail = "Built again from " + Path.GetFileName(Path.GetDirectoryName(source)) + "/" + Path.GetFileName(source)
            });
        }
    }

    // The map file of exactly the version in the game: downloaded from the cloud earlier, or imported on this computer
    static string SourceOf(MapPackageInfo built)
    {
        if (Directory.Exists(SentMapsDownloader.DownloadRoot))
            foreach (string info in Directory.GetFiles(SentMapsDownloader.DownloadRoot, "map-" + built.id + "-info.json", SearchOption.AllDirectories))
            {
                MapPackageInfo sent = ReadJson(info);
                if (sent == null || sent.editedAt != built.editedAt) continue;
                string[] files = Directory.GetFiles(Path.GetDirectoryName(info), "map-" + built.id + "-source.*");
                if (files.Length == 1) return files[0];
            }
        string local = Path.Combine(MapPackages.LocalRoot, built.id);
        MapPackageInfo here = MapUpdates.ReadInfo(local);
        if (here == null || here.editedAt != built.editedAt || here.isPrivate) return null;
        string source = PrivateMaps.SourceFile(local, here);
        return File.Exists(source) ? source : null;
    }

    static MapPackageInfo ReadJson(string file)
    {
        try { return JsonUtility.FromJson<MapPackageInfo>(File.ReadAllText(file)); }
        catch { return null; }
    }

    static string Or(string s) => string.IsNullOrEmpty(s) ? "?" : s;

    // ---- Doing ----

    async Task Do()
    {
        List<Row> todo = rows.FindAll(r => !r.done && r.what != What.Leave);
        List<Row> build = todo.FindAll(r => r.what == What.BuildIn), delete = todo.FindAll(r => r.what == What.Delete);
        string text = "";
        if (build.Count > 0) text += "Build into the game:\n" + Names(build) + "\n\n";
        if (delete.Count > 0) text += "Only delete from the cloud:\n" + Names(delete) + "\n\n";
        text += "What is deleted from the cloud can't be put back there from here, but its files are kept on this computer, in SentInMaps. " +
                "Players who don't have a new map yet get it with the next version of the game, so do this just before Build release.";
        if (!EditorUtility.DisplayDialog("Maps for the next release", text, "Do it", "Cancel")) return;

        busy = true;
        int problems = 0;
        try
        {
            for (int i = 0; i < todo.Count; i++)
            {
                Row row = todo[i];
                SetStatus((i + 1) + " of " + todo.Count + ": " + row.name + "...");
                string problem;
                try { problem = await DoOne(row); }
                catch (Exception e)
                {
                    Debug.LogWarning("Maps for the next release: " + row.name + ": " + e);
                    problem = e.Message;
                }
                row.done = problem == null;
                row.result = problem ?? (row.what == What.Delete ? "Deleted from the cloud" : row.cloud != null ? "Built in, and deleted from the cloud" : "Built again");
                if (problem != null) problems++;
                Repaint();
            }
            SetStatus(problems == 0 ? "Done. Commit the maps in GitHub Desktop, then Build release." : "Done, but " + problems + " could not be finished: see the list. Nothing was lost; press the button to try them again.");
        }
        finally
        {
            busy = false;
            EditorUtility.ClearProgressBar();
            Repaint();
        }
    }

    // Null when all went well, or what did not
    static async Task<string> DoOne(Row row)
    {
        string source = row.source;
        if (row.cloud != null)
        {
            await SentMapsDownloader.DownloadAllOf(row.cloud);   // the copy that is kept
            string folder = Path.Combine(SentMapsDownloader.DownloadRoot, row.cloud.player);
            foreach (string key in row.cloud.keys)
                if (!File.Exists(Path.Combine(folder, key)) || new FileInfo(Path.Combine(folder, key)).Length == 0) return key + " could not be downloaded, so nothing was done.";
            if (row.cloud.SourceFile != null) source = Path.Combine(folder, row.cloud.SourceFile);
        }
        if (row.what == What.BuildIn)
        {
            if (row.older) return "It is older than the one in the game, so it was not built in.";
            if (row.cloud == null) source = CopyForImport(row, source);
            string result = MapImportMenu.ImportSent(source);
            if (result.StartsWith("Failed")) return "Could not be built in: " + result.Substring(8);
            MapPackageInfo built = MapUpdates.ReadInfo(FolderOf(row.id));
            if (built == null || built.editedAt < row.info.editedAt || built.rulesVersion < SymbolRules.RulesVersion)
                return "Built, but the game does not have that version. It was left in the cloud.";
        }
        if (row.cloud == null) return null;
        string problem = await SentMapsDownloader.DeleteFromCloud(row.cloud.player, row.cloud.prefix, row.cloud.stamp);
        if (problem == null) EditorPrefs.SetString(row.cloud.SeenKey, row.cloud.stamp);
        return problem;
    }

    // A map of the game's own, laid out as a sent-in one with all its settings (MapImportMenu.ImportSent)
    static string CopyForImport(Row row, string source)
    {
        string folder = Path.GetFullPath("Temp/MapRelease");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        string start = Path.Combine(folder, "map-" + row.id + "-"), to = start + "source" + Path.GetExtension(source);
        File.Copy(source, to);
        File.WriteAllText(start + "info.json", JsonUtility.ToJson(row.info));
        if (row.info.ownPicture) File.Copy(MapPictureFiles.SourcePng(row.id), start + "picture.png");
        return to;
    }

    static string Names(List<Row> list)
    {
        var names = new List<string>();
        for (int i = 0; i < list.Count && i < 15; i++) names.Add("- " + list[i].name);
        if (list.Count > 15) names.Add("- and " + (list.Count - 15) + " more");
        return string.Join("\n", names);
    }

    // ---- The window ----

    void OnGUI()
    {
        EditorGUILayout.HelpBox("Press this before every new version of the game. It shows all maps in Unity Cloud, also those you chose Ignore on. " +
            "Maps that are new or newer than the game's are built in; the rest are only deleted from the cloud. A copy of every file is kept on this " +
            "computer first. Change the choice for a map if you want something else.", MessageType.Info);
        bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
        if (playing) EditorGUILayout.HelpBox("Exit Play mode first.", MessageType.Warning);
        if (!SentMapsDownloader.HasKey && GUILayout.Button("Write in the key to Unity Cloud...")) SentMapsDownloader.OpenSettings();

        scroll = EditorGUILayout.BeginScrollView(scroll);
        foreach (Row row in rows)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(row.name + (row.info != null && !string.IsNullOrEmpty(row.info.mapType) ? "  (" + row.info.mapType + ")" : ""), EditorStyles.boldLabel, GUILayout.MinWidth(200));
                    EditorGUILayout.LabelField(row.status, GUILayout.Width(250));
                    using (new EditorGUI.DisabledScope(busy || row.done)) Choice(row);
                }
                EditorGUILayout.LabelField(row.detail, EditorStyles.wordWrappedMiniLabel);
                if (!string.IsNullOrEmpty(row.result)) EditorGUILayout.LabelField((row.done ? "Done: " : "NOT DONE: ") + row.result, EditorStyles.wordWrappedLabel);
            }
        }
        if (noFile.Count > 0)
            EditorGUILayout.HelpBox("Made with older map rules, but their map files are not on this computer: " + string.Join(", ", noFile) +
                ". They work as before. Import the map file again to update them.", MessageType.Warning);
        EditorGUILayout.EndScrollView();

        EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            using (new EditorGUI.DisabledScope(busy || !SentMapsDownloader.HasKey))
                if (GUILayout.Button("Look again", GUILayout.Height(32), GUILayout.Width(140))) _ = Look();
            int count = rows.FindAll(r => !r.done && r.what != What.Leave).Count;
            using (new EditorGUI.DisabledScope(busy || playing || !looked || count == 0))
                if (GUILayout.Button(count == 0 ? "Nothing to do" : "Do it for " + count + (count == 1 ? " map" : " maps"), GUILayout.Height(32)))
                    EditorApplication.delayCall += () => _ = Do();
        }
    }

    static void Choice(Row row)
    {
        string[] names = row.cloud == null ? BuiltInChoices : CloudChoices;
        // An older map can't be chosen to be built in, and a map of the game's own is not in the cloud
        var can = new List<What>();
        if (!row.older) can.Add(What.BuildIn);
        if (row.cloud != null) can.Add(What.Delete);
        can.Add(What.Leave);
        int at = EditorGUILayout.Popup(Mathf.Max(0, can.IndexOf(row.what)), can.ConvertAll(w => names[(int)w]).ToArray(), GUILayout.Width(290));
        row.what = can[at];
    }

    void SetStatus(string text)
    {
        status = text;
        Repaint();
    }
}
