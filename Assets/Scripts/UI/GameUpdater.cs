using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Keeps the installed game up to date by itself.
//
// When the game starts it asks GitHub for the newest release in the public download repository
// (the same place the website's Download button points to). If that release is newer than this game
// (Application.version, set by Tools > O-Manager > Build release), it downloads the file for this computer in the
// background while the intro plays. On the main menu a card shows the progress; when the download is done:
//   Windows: O-Manager-Setup.exe runs silently, replaces the game files and starts the game again.
//   Mac:     O-Manager-Mac.zip is unpacked, and when the game has closed a small script swaps in the new
//            O-Manager.app and opens it.
//   Linux:   O-Manager-Linux.tar.gz is unpacked, and when the game has closed a small script copies the new files
//            over the game's folder and starts it again.
// Saved runners and money are in PlayerPrefs (registry / Library/Preferences / ~/.config), never in the game's
// folder, so an update never touches them.
//
// On a Mac that runs the game straight from Downloads (not moved to Applications), macOS runs it from a hidden,
// read-only copy that cannot be replaced. Then the new version is put in the Applications folder instead and started
// there; from then on it updates itself in place (2026-12-28: a player had to fetch every version from the website and
// had six copies). On Mac/Linux the game's folder may also not be writable: then the card only says that a new version
// is out and offers the website instead.
//
// When the release also has a patch for this version (GamePatch: only what is new since then), that is downloaded
// instead, often a few MB where the whole game is hundreds. The changed files are put together and checked while the
// game runs, and a small script swaps them in when it has closed. If anything is not as expected, or the game is still
// the old version afterwards, the whole game is downloaded as before.
//
// "Later" stops it for this time; the next start tries again. Nothing happens in the Unity Editor, without
// internet, or when GitHub cannot be reached: the game just starts as usual.
//
// The bottom right corner of the main menu shows the version number.
public class GameUpdater : MonoBehaviour
{
    public const string ReleasesRepo = "Woodyz34/O-Manager-Download"; // same as website/config.js
    public const string SetupAssetName = "O-Manager-Setup.exe";      // Windows file attached to every release
    public const string MacAssetName = "O-Manager-Mac.zip";          // Mac file (O-Manager.app inside)
    public const string LinuxAssetName = "O-Manager-Linux.tar.gz";   // Linux file (O-Manager folder inside)
    public const string WebsiteUrl = "https://o-manager.se/#download";
    const string MainMenuScene = "MainMenu";

    static GameUpdater instance;

    enum State { Checking, UpToDate, Downloading, Ready, Installing, Failed, Cancelled, Manual }
    State state = State.Checking;

    // For the map update question at start (MapUpdatePopup): still asking GitHub, or a new version of the game is on
    // its way (then the maps wait: the new game may have newer map rules still)
    public static bool CheckingForUpdate => instance != null && instance.state == State.Checking;
    public static bool GameUpdateComing => instance != null &&
        (instance.state == State.Downloading || instance.state == State.Ready || instance.state == State.Installing);

    string newVersion;

    // The newer version found on GitHub, or null (none, not asked yet, or in the Editor). The contests need it.
    public static string NewerVersion => instance != null && !string.IsNullOrEmpty(instance.newVersion) ? instance.newVersion : null;
    string notes;
    string downloadUrl;
    long downloadSize;
    string setupPath;
    string patchUrl;       // a patch from this version to the new one, or null
    long patchSize;
    bool patching;         // the patch is what is downloaded and installed
    float patchShare = -1f;   // how far the new files have come (0 to 1), below 0 while downloading
    string patchWork;      // the folder the new version is put together in
    GamePatch.Result patchResult;
    UnityWebRequest download;
    long fetched;          // of the file being downloaded: here already when this try began
    string fetchProblem;   // why the last download did not work, or null
    string manualReason;   // why the game cannot update itself here (State.Manual)
    string failReason;     // shown on the card when State.Failed

    // The card on the main menu
    GameObject root;
    GameObject card;
    TextMeshProUGUI titleText;
    TextMeshProUGUI statusText;
    TextMeshProUGUI notesText;
    RectTransform notesContent;
    ScrollRect notesScroll;
    GameObject notesScrollObject;
    LayoutElement notesLayout;
    RectTransform barFill;
    Button laterButton;
    Button retryButton;
    TextMeshProUGUI versionLabel;

    [Serializable] class ReleaseInfo { public string tag_name; public string body; public bool draft; public bool prerelease; public AssetInfo[] assets; }
    [Serializable] class AssetInfo { public string name; public string browser_download_url; public long size; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Create()
    {
        if (instance != null)
        {
            return;
        }
        GameObject go = new GameObject("Game updater");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GameUpdater>();
    }

    void Start()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        Build();
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);

        bool canUpdate = !Application.isEditor && AssetName != null;
        if (canUpdate)
        {
            StartCoroutine(CheckAndDownload());
        }
        else
        {
            state = State.UpToDate;
        }
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        download?.Abort();
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Single)
        {
            Refresh();
        }
    }

    static bool OnMainMenu => SceneManager.GetActiveScene().name == MainMenuScene;

    // ---------- Checking and downloading ----------

    // The installers of versions already installed are large (GB) and Windows never empties the temp folder by itself
    static void DeleteOldDownloads()
    {
        const string prefix = "O-Manager-Update-";
        try
        {
            foreach (string file in Directory.GetFiles(Path.GetTempPath(), prefix + "*"))
            {
                string version = Path.GetFileNameWithoutExtension(file).Substring(prefix.Length);
                if (ParseVersion(version) == null || IsNewer(version, Application.version)) continue;
                try { File.Delete(file); } catch (Exception) { }   // in use: next time
            }
            foreach (string folder in Directory.GetDirectories(Path.GetTempPath(), prefix + "*"))
                try { Directory.Delete(folder, true); } catch (Exception) { }
        }
        catch (Exception e) { UnityEngine.Debug.Log("Old update files were not removed: " + e.Message); }
    }

    IEnumerator CheckAndDownload()
    {
        state = State.Checking;
        DeleteOldDownloads();
        using (UnityWebRequest request = UnityWebRequest.Get("https://api.github.com/repos/" + ReleasesRepo + "/releases/latest"))
        {
            request.SetRequestHeader("Accept", "application/vnd.github+json");
            request.SetRequestHeader("User-Agent", "O-Manager-Updater");
            request.timeout = 10;
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                // No internet, no release yet (404) or GitHub busy: play as usual
                UnityEngine.Debug.Log("Update check skipped: " + request.error);
                state = State.UpToDate;
                yield break;
            }

            ReleaseInfo release = null;
            try { release = JsonUtility.FromJson<ReleaseInfo>(request.downloadHandler.text); }
            catch (Exception e) { UnityEngine.Debug.LogWarning("Update check: bad answer from GitHub. " + e.Message); }
            if (release == null || release.draft || release.prerelease || !IsNewer(release.tag_name, Application.version))
            {
                state = State.UpToDate;
                yield break;
            }

            AssetInfo setup = null;
            if (release.assets != null)
            {
                foreach (AssetInfo asset in release.assets)
                {
                    if (asset != null && string.Equals(asset.name, AssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        setup = asset;
                    }
                }
            }
            if (setup == null || string.IsNullOrEmpty(setup.browser_download_url))
            {
                UnityEngine.Debug.LogWarning("Update " + release.tag_name + " has no " + AssetName + ".");
                state = State.UpToDate;
                yield break;
            }

            newVersion = CleanVersion(release.tag_name);
            notes = ShortNotes(release.body);
            downloadUrl = setup.browser_download_url;
            downloadSize = setup.size;
            foreach (AssetInfo asset in release.assets)
            {
                if (asset == null || string.IsNullOrEmpty(asset.browser_download_url) || !GamePatch.IsFor(asset.name, AssetName, Application.version)) continue;
                patchUrl = asset.browser_download_url;
                patchSize = asset.size;
            }
        }

        manualReason = CannotSelfUpdateReason() ?? TriedBeforeReason();
        if (manualReason != null)
        {
            UnityEngine.Debug.Log("Update " + newVersion + " found, but this game cannot replace itself: " + manualReason);
            state = State.Manual;
            Refresh();
            yield break;
        }

        // An old copy in Downloads was started again, but the new version is already in Applications: just open that
        if (IsMac && IsTranslocated && InstalledAlready())
        {
            openInstalled = true;
            state = State.Ready;
            Refresh();
            yield break;
        }

        // One try with the patch; the next start takes the whole game
        if (TriesOf(newVersion) > 0 || (!IsMac && !CanWriteIn(GameFolder))) patchUrl = null;
        yield return Download();
    }

    // ---------- Computer types ----------

    // The release file for this computer, or null when this kind of computer has none
    static string AssetName
    {
        get
        {
            switch (Application.platform)
            {
                case RuntimePlatform.WindowsPlayer: return SetupAssetName;
                case RuntimePlatform.OSXPlayer: return MacAssetName;
                case RuntimePlatform.LinuxPlayer: return LinuxAssetName;
                default: return null;
            }
        }
    }

    static bool IsMac => Application.platform == RuntimePlatform.OSXPlayer;
    static bool IsLinux => Application.platform == RuntimePlatform.LinuxPlayer;

    // Mac: Application.dataPath is ".../O-Manager.app/Contents"
    static string MacAppPath => Path.GetDirectoryName(Application.dataPath.TrimEnd('/'));

    // macOS runs a downloaded app that was never moved from a hidden, read-only copy ("App Translocation")
    static bool IsTranslocated => MacAppPath.Contains("/AppTranslocation/");
    bool openInstalled;    // nothing to install: the new version is in Applications already

    // Where the new version goes on a Mac: in the place of this one, or in the Applications folder (the player's own one
    // when they may not change the computer's)
    static string MacTarget
    {
        get
        {
            if (!IsTranslocated) return MacAppPath;
            string folder = "/Applications";
            if (!CanWriteIn(folder))
            {
                folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Applications");
                try { Directory.CreateDirectory(folder); } catch (Exception) { }
            }
            return Path.Combine(folder, "O-Manager.app");
        }
    }

    // The version of the game in the Applications folder is the new one (or newer still)
    bool InstalledAlready()
    {
        try
        {
            string plist = Path.Combine(MacTarget, "Contents", "Info.plist");
            if (!File.Exists(plist)) return false;
            var found = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(plist),
                "<key>CFBundleShortVersionString</key>\\s*<string>([^<]*)</string>");
            return found.Success && ParseVersion(found.Groups[1].Value) != null && !IsNewer(newVersion, found.Groups[1].Value);
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Linux: Application.dataPath is ".../O-Manager_Data", next to the program "O-Manager.x86_64"
    static string LinuxFolder => Path.GetDirectoryName(Application.dataPath.TrimEnd('/'));
    static string LinuxDataName => Path.GetFileName(Application.dataPath.TrimEnd('/'));
    static string LinuxProgram
    {
        get
        {
            string name = LinuxDataName;
            if (name.EndsWith("_Data")) name = name.Substring(0, name.Length - 5);
            return Path.Combine(LinuxFolder, name + ".x86_64");
        }
    }

    // null when the game can update itself, otherwise a sentence for the card
    static string CannotSelfUpdateReason()
    {
        if (IsMac)
        {
            string app = MacAppPath;
            if (!app.EndsWith(".app") || (IsTranslocated && !CanWriteIn(Path.GetDirectoryName(MacTarget))))
            {
                return "Move O-Manager to the Applications folder and start it from there, and it will update by itself.";
            }
            if (!IsTranslocated && !CanWriteIn(Path.GetDirectoryName(app)))
            {
                return "This computer does not let the game replace itself. Download the new version from o-manager.se.";
            }
        }
        else if (IsLinux)
        {
            if (!CanWriteIn(LinuxFolder) || !File.Exists(LinuxProgram))
            {
                return "The game's folder cannot be changed by the game. Download the new version from o-manager.se.";
            }
        }
        return null;
    }

    // Each install attempt is counted. If the game still starts as the old version after two tries (the swap was
    // stopped by the computer), it stops trying, so it does not close and reopen at every start.
    const string TriedKey = "OManager.Update.Tried";

    static int TriesOf(string version)
    {
        string[] tried = PlayerPrefs.GetString(TriedKey, "").Split('|');
        return tried.Length == 2 && tried[0] == version && int.TryParse(tried[1], out int count) ? count : 0;
    }

    string TriedBeforeReason()
    {
        if (TriesOf(newVersion) >= 2)
        {
            return "The update did not finish on this computer. Download the new version from o-manager.se.";
        }
        return null;
    }

    void CountAttempt()
    {
        PlayerPrefs.SetString(TriedKey, newVersion + "|" + (TriesOf(newVersion) + 1));
        PlayerPrefs.Save();
    }

    static bool CanWriteIn(string folder)
    {
        try
        {
            string test = Path.Combine(folder, ".o-manager-write-test");
            File.WriteAllText(test, "");
            File.Delete(test);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    IEnumerator Download()
    {
        state = State.Downloading;
        failReason = null;
        Refresh();
        string extension = IsMac ? ".zip" : IsLinux ? ".tar.gz" : ".exe";
        setupPath = Path.Combine(Path.GetTempPath(), "O-Manager-Update-" + newVersion + extension);

        // Already downloaded on an earlier start?
        if (File.Exists(setupPath) && downloadSize > 0 && new FileInfo(setupPath).Length == downloadSize)
        {
            state = State.Ready;
            Refresh();
            yield break;
        }

        if (patchUrl != null)
        {
            yield return DownloadPatch();
            if (state != State.Downloading) yield break;   // ready, or the player chose Later
        }

        yield return Fetch(downloadUrl, setupPath, downloadSize);
        if (state == State.Cancelled) yield break;
        bool ok = fetchProblem == null;
        if (!ok)
        {
            UnityEngine.Debug.LogWarning("Update download failed: " + fetchProblem);
            failReason = "The update could not be downloaded. Check your internet connection.";
        }
        state = ok ? State.Ready : State.Failed;
        Refresh();
    }

    // Downloads a file. A connection that stops or crawls is given up and a new one goes on from where it was, also after
    // "Later" or a restart of the game (2026-12-29, Anders: an update stood still at 162 of 321 MB, and would have waited for ever).
    // fetchProblem says how it went; the file is only there when all of it is.
    const float StillFor = 20f, SlowFor = 60f, SlowBytes = 150000f;   // seconds without anything; seconds, and bytes a second
    const int MostFailures = 8, MostSlow = 3;

    IEnumerator Fetch(string url, string file, long size)
    {
        // (the size in the name: another file under the same version is not added to this one)
        string part = file + "." + size + ".part";
        fetchProblem = null;
        try
        {
            foreach (string old in Directory.GetFiles(Path.GetTempPath(), "O-Manager-Update-*.part"))
                if (!Path.GetFileName(old).StartsWith("O-Manager-Update-" + newVersion + ".", StringComparison.Ordinal)) TryDelete(old);
        }
        catch (Exception) { }

        for (int failures = 0, slow = 0; ;)
        {
            fetched = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (fetched > 0 && (size <= 0 || fetched > size))
            {
                TryDelete(part);
                fetched = 0;
            }
            if (size <= 0 || fetched < size)
            {
                long before = fetched;
                download = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET);
                download.downloadHandler = new DownloadHandlerFile(part, before > 0);
                download.SetRequestHeader("User-Agent", "O-Manager-Updater");
                if (before > 0) download.SetRequestHeader("Range", "bytes=" + before + "-");
                UnityWebRequestAsyncOperation going = download.SendWebRequest();

                string stopped = null;
                ulong seen = 0, atMark = 0;
                float seenAt = Time.realtimeSinceStartup, markAt = seenAt;
                while (!going.isDone)
                {
                    yield return null;
                    if (state != State.Downloading || going.isDone) continue;
                    float now = Time.realtimeSinceStartup;
                    ulong bytes = download.downloadedBytes;
                    // (a computer that slept, or a long loading of the game, is no stop of the connection)
                    if (bytes != seen || Time.unscaledDeltaTime > 2f)
                    {
                        seen = bytes;
                        seenAt = now;
                    }
                    if (now - seenAt > StillFor) stopped = "nothing came for " + StillFor + " s";
                    else if (now - markAt > SlowFor)
                    {
                        if (slow < MostSlow && bytes - atMark < SlowBytes * (now - markAt))
                        {
                            slow++;
                            stopped = "slow";
                        }
                        markAt = now;
                        atMark = bytes;
                    }
                    if (stopped != null) download.Abort();
                }
                long code = download.responseCode;
                bool good = download.result == UnityWebRequest.Result.Success;
                string error = stopped ?? download.error;
                download.Dispose();     // (closes the file)
                download = null;

                // An error page, or the whole file again where only the rest was asked for, must not end up in the file
                if (code != 0 && code != (before > 0 ? 206 : 200)) CutTo(part, code == 200 || code == 416 ? 0 : before);
                if (state != State.Downloading) yield break;

                fetched = File.Exists(part) ? new FileInfo(part).Length : 0;
                if (!(good && (size <= 0 || fetched == size)))
                {
                    if (fetched > before) failures = 0;
                    else if (stopped != "slow") failures++;
                    UnityEngine.Debug.Log("Update download: " + error + " (HTTP " + code + "), " + Mb(fetched) + " here, trying again");
                    if (failures >= MostFailures)
                    {
                        fetchProblem = error ?? "HTTP " + code;
                        yield break;
                    }
                    if (statusText != null) statusText.text = "The connection stopped at " + Mb(fetched) + ". Trying again…";
                    float until = Time.realtimeSinceStartup + (stopped == "slow" ? 0.5f : Mathf.Min(20f, 1.5f * (1 << failures)));
                    while (Time.realtimeSinceStartup < until) yield return null;
                    if (state != State.Downloading) yield break;
                    continue;
                }
            }
            try
            {
                TryDelete(file);
                File.Move(part, file);
            }
            catch (Exception e) { fetchProblem = e.Message; }
            yield break;
        }
    }

    static void CutTo(string file, long length)
    {
        try
        {
            if (length <= 0) TryDelete(file);
            else if (File.Exists(file))
                using (var s = new FileStream(file, FileMode.Open, FileAccess.Write)) if (s.Length > length) s.SetLength(length);
        }
        catch (Exception) { TryDelete(file); }
    }

    // ---------- A patch: only what is new ----------

    // Where the game's files are: the folder with O-Manager.exe, O-Manager.app, or the Linux folder
    static string GameFolder => IsMac ? MacAppPath : Path.GetDirectoryName(Application.dataPath.TrimEnd('/', '\\'));
    static string DataFolder => IsMac ? Application.dataPath + "/Resources/Data" : Application.dataPath;

    // Downloads the patch and puts the new files together. State.Ready when that worked; when it did not, the state is
    // left at Downloading and the whole game is downloaded instead.
    IEnumerator DownloadPatch()
    {
        string file = Path.Combine(Path.GetTempPath(), "O-Manager-Update-" + newVersion + GamePatch.Extension);
        patching = true;
        patchShare = -1f;
        yield return Fetch(patchUrl, file, patchSize);
        bool ok = state == State.Downloading && fetchProblem == null && File.Exists(file);
        string problem = ok ? null : "download: " + fetchProblem;

        if (ok && state == State.Downloading)
        {
            string game = GameFolder, data = DataFolder, work = Path.Combine(Path.GetTempPath(), "O-Manager-Update-" + newVersion);
            bool mac = IsMac, windows = !IsMac && !IsLinux;
            patchShare = 0f;
            var making = System.Threading.Tasks.Task.Run(() =>
            {
                if (Directory.Exists(work)) Directory.Delete(work, true);
                Directory.CreateDirectory(work);
                GamePatch.Result made = GamePatch.Apply(file, game, data, Path.Combine(work, "new"), share => patchShare = share);
                if (mac) WholeMacApp(game, work, made);
                if (windows) KeepOldFiles(game, work, made);
                return made;
            });
            while (!making.IsCompleted) yield return null;
            if (making.Exception != null) problem = making.Exception.GetBaseException().Message;
            else
            {
                patchResult = making.Result;
                patchWork = work;
            }
        }
        TryDelete(file);
        if (state != State.Downloading) yield break;
        if (problem == null)
        {
            UnityEngine.Debug.Log("Update " + newVersion + " from a patch of " + Mb(patchSize) + ": " + patchResult.changed.Count + " files changed.");
            state = State.Ready;
        }
        else
        {
            UnityEngine.Debug.LogWarning("The patch to " + newVersion + " was not used, the whole game is downloaded instead: " + problem);
            patchUrl = null;
            patching = false;
        }
        Refresh();
    }

    // Mac: a copy of the whole app with the new files in it, to swap in as one (as after a full download).
    // cp -c copies nothing on a Mac disk until something changes; where that is not possible, a plain copy.
    static void WholeMacApp(string game, string work, GamePatch.Result made)
    {
        string app = Path.Combine(work, "O-Manager.app");
        try { RunAndWait("/bin/cp", "-Rcp \"" + game + "\" \"" + app + "\""); }
        catch (Exception)
        {
            if (Directory.Exists(app)) Directory.Delete(app, true);
            RunAndWait("/bin/cp", "-Rp \"" + game + "\" \"" + app + "\"");
        }
        foreach (string path in made.changed)
        {
            string to = Path.Combine(app, path);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            // (written into the file that is there, so a program stays allowed to run)
            using (var from = new FileStream(Path.Combine(work, "new", path), FileMode.Open, FileAccess.Read))
            using (var into = new FileStream(to, FileMode.Create, FileAccess.Write)) from.CopyTo(into, 1 << 20);
        }
        foreach (string path in made.gone) TryDelete(Path.Combine(app, path));
        Directory.Delete(Path.Combine(work, "new"), true);
    }

    // Windows: the files that will be replaced, to put back should the swap stop halfway; and the names of those to remove
    static void KeepOldFiles(string game, string work, GamePatch.Result made)
    {
        string old = Path.Combine(work, "old");
        Directory.CreateDirectory(old);
        foreach (string path in made.changed)
        {
            string name = path.Replace('/', '\\'), from = Path.Combine(game, name), to = Path.Combine(old, name);
            if (!File.Exists(from)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to, true);
        }
        File.WriteAllLines(Path.Combine(work, "gone.txt"), made.gone.ConvertAll(p => p.Replace('/', '\\')).ToArray(), new System.Text.UTF8Encoding(false));
    }

    void InstallPatch()
    {
        try
        {
            ProcessStartInfo start;
            if (IsMac || IsLinux)
            {
                string script = Path.Combine(Path.GetTempPath(), "o-manager-update.sh");
                File.WriteAllText(script, IsMac ? MacScript(Path.Combine(patchWork, "O-Manager.app"), patchWork)
                                                : LinuxScript(Path.Combine(patchWork, "new"), patchWork, patchResult.gone));
                start = new ProcessStartInfo("/usr/bin/nohup", "/bin/sh \"" + script + "\"");
            }
            else
            {
                string script = Path.Combine(Path.GetTempPath(), "o-manager-update.bat");
                File.WriteAllText(script, WindowsScript, System.Text.Encoding.ASCII);
                start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), "/d /c \"\"" + script + "\"\"");
                // The folders as variables: names with letters like å are then no trouble in the script
                start.EnvironmentVariables["OM_PID"] = Process.GetCurrentProcess().Id.ToString();
                start.EnvironmentVariables["OM_WORK"] = patchWork;
                start.EnvironmentVariables["OM_GAME"] = Path.GetFullPath(GameFolder).TrimEnd('\\');
                string data = Path.GetFullPath(Application.dataPath).TrimEnd('\\');
                start.EnvironmentVariables["OM_EXE"] = data.EndsWith("_Data") ? data.Substring(0, data.Length - 5) + ".exe" : Path.Combine(GameFolder, "O-Manager.exe");
                start.EnvironmentVariables["OM_VERSION"] = newVersion;
                start.WorkingDirectory = Path.GetTempPath();
            }
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            Process.Start(start);
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogWarning("Could not start the update: " + e.Message);
            patchUrl = null;   // Try again: the whole game
            patching = false;
            InstallFailed();
            return;
        }
        CountAttempt();
        Application.Quit();
    }

    // Waits until the game has closed (a minute at most, else nothing is changed), copies the new files over the old
    // ones, or puts the old ones back if that stops halfway, and starts the game. The last part tells Windows' list of
    // installed programs the new version number (AppId in installer/O-Manager.iss).
    const string WindowsScript =
        "@echo off\r\n" +
        "set SYS=%SystemRoot%\\System32\r\n" +
        "set KEY=HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{95F24B93-4EEC-40B4-BEEC-94221C11EB42}_is1\r\n" +
        "set TRIES=0\r\n" +
        ":wait\r\n" +
        "\"%SYS%\\tasklist.exe\" /NH /FI \"PID eq %OM_PID%\" 2>nul | \"%SYS%\\find.exe\" \"%OM_PID%\" >nul\r\n" +
        "if errorlevel 1 goto closed\r\n" +
        "set /a TRIES+=1\r\n" +
        "if %TRIES% geq 60 goto end\r\n" +
        "\"%SYS%\\ping.exe\" -n 2 127.0.0.1 >nul\r\n" +
        "goto wait\r\n" +
        ":closed\r\n" +
        "\"%SYS%\\robocopy.exe\" \"%OM_WORK%\\new\" \"%OM_GAME%\" /E /IS /IT /R:20 /W:1 >nul\r\n" +
        "if errorlevel 8 goto undo\r\n" +
        "for /f \"usebackq delims=\" %%f in (\"%OM_WORK%\\gone.txt\") do del /f /q \"%OM_GAME%\\%%f\" 2>nul\r\n" +
        "\"%SYS%\\reg.exe\" query \"%KEY%\" >nul 2>nul && \"%SYS%\\reg.exe\" add \"%KEY%\" /v DisplayVersion /d \"%OM_VERSION%\" /f >nul 2>nul\r\n" +
        "goto start\r\n" +
        ":undo\r\n" +
        "\"%SYS%\\robocopy.exe\" \"%OM_WORK%\\old\" \"%OM_GAME%\" /E /IS /IT /R:20 /W:1 >nul\r\n" +
        ":start\r\n" +
        "start \"\" /D \"%OM_GAME%\" \"%OM_EXE%\"\r\n" +
        ":end\r\n" +
        "rd /s /q \"%OM_WORK%\"\r\n";

    void Update()
    {
        if (state == State.Downloading && patching && patchShare >= 0f && barFill != null)
        {
            barFill.anchorMax = new Vector2(Mathf.Clamp01(patchShare), 1);
            statusText.text = "Putting the new version together…";
        }
        else if (state == State.Downloading && download != null && barFill != null)
        {
            long bytes = fetched + (long)download.downloadedBytes;
            long size = patching ? patchSize : downloadSize;
            barFill.anchorMax = new Vector2(size > 0 ? Mathf.Clamp01(bytes / (float)size) : Mathf.Clamp01(download.downloadProgress), 1);
            string total = size > 0 ? " of " + Mb(size) : "";
            statusText.text = "Downloading " + Mb(bytes) + total + "…";
        }
        // Install as soon as the player can see what is happening (on the main menu)
        if (state == State.Ready && OnMainMenu && card != null && card.activeInHierarchy)
        {
            StartCoroutine(Install());
        }
    }

    IEnumerator Install()
    {
        state = State.Installing;
        Refresh();
        yield return new WaitForSecondsRealtime(IsMac && IsTranslocated ? 5f : 1.2f); // let the player read what happens

        if (openInstalled)
        {
            try
            {
                // (-n: a new one, though this one with the same name still runs)
                RunAndWait("/usr/bin/open", "-n \"" + MacTarget + "\"");
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("Could not open the installed game: " + e.Message);
                openInstalled = false;
                InstallFailed();
                yield break;
            }
            Application.Quit();
            yield break;
        }

        if (patching)
        {
            InstallPatch();
            yield break;
        }

        if (IsMac || IsLinux)
        {
            yield return InstallUnix();
            yield break;
        }

        try
        {
            ProcessStartInfo start = new ProcessStartInfo(setupPath, "/SILENT /SUPPRESSMSGBOXES /NORESTART /UPDATE=1")
            {
                UseShellExecute = true,
            };
            Process.Start(start);
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogWarning("Could not start the update: " + e.Message);
            InstallFailed();
            yield break;
        }
        CountAttempt();
        Application.Quit();
    }

    // Mac and Linux: unpack now (so a bad file is found while the game still runs), then leave the swap to a
    // small script that waits for the game to close. A running program cannot replace its own files safely.
    IEnumerator InstallUnix()
    {
        string work = Path.Combine(Path.GetTempPath(), "O-Manager-Update-" + newVersion);
        string unpackError = null;
        bool done = false;
        bool mac = IsMac;
        string archive = setupPath;
        System.Threading.ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (Directory.Exists(work)) Directory.Delete(work, true);
                Directory.CreateDirectory(work);
                // ditto (Mac) and tar keep the "may run" flags on the game's programs
                if (mac) RunAndWait("/usr/bin/ditto", "-x -k \"" + archive + "\" \"" + work + "\"");
                else RunAndWait("tar", "-xzf \"" + archive + "\" -C \"" + work + "\"");
            }
            catch (Exception e)
            {
                unpackError = e.Message;
            }
            done = true;
        });
        while (!done)
        {
            yield return null;
        }

        string newCopy = null;
        if (unpackError == null)
        {
            newCopy = IsMac
                ? FirstOrNull(Directory.GetDirectories(work, "*.app"))
                : FirstOrNull(Directory.GetDirectories(work));
            if (newCopy == null) unpackError = "the downloaded file has no game in it";
        }
        if (unpackError != null)
        {
            UnityEngine.Debug.LogWarning("Could not unpack the update: " + unpackError);
            TryDelete(setupPath); // probably broken: download it again next time
            InstallFailed();
            yield break;
        }

        try
        {
            string script = Path.Combine(Path.GetTempPath(), "o-manager-update.sh");
            File.WriteAllText(script, IsMac ? MacScript(newCopy, work) : LinuxScript(newCopy, work));
            ProcessStartInfo start = new ProcessStartInfo("/usr/bin/nohup", "/bin/sh \"" + script + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            Process.Start(start);
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogWarning("Could not start the update: " + e.Message);
            InstallFailed();
            yield break;
        }
        CountAttempt();
        Application.Quit();
    }

    string MacScript(string newApp, string work)
    {
        string app = MacTarget;
        return "#!/bin/sh\n" +
               "PID=" + Process.GetCurrentProcess().Id + "\n" +
               "APP=" + Quote(app) + "\n" +
               "NEW=" + Quote(newApp) + "\n" +
               "while kill -0 \"$PID\" 2>/dev/null; do sleep 0.5; done\n" +
               "xattr -dr com.apple.quarantine \"$NEW\" 2>/dev/null\n" +
               "rm -rf \"$APP.old\"\n" +
               // (nothing there yet when the game moves from Downloads to Applications)
               "if [ ! -e \"$APP\" ] || mv \"$APP\" \"$APP.old\"; then\n" +
               "  if mv \"$NEW\" \"$APP\"; then rm -rf \"$APP.old\"; else rm -rf \"$APP\"; [ -e \"$APP.old\" ] && mv \"$APP.old\" \"$APP\"; fi\n" +
               "fi\n" +
               "rm -rf " + Quote(work) + " " + Quote(setupPath) + "\n" +
               "open \"$APP\"\n";
    }

    string LinuxScript(string newFolder, string work, System.Collections.Generic.List<string> gone = null)
    {
        string remove = "";
        if (gone != null) foreach (string path in gone) remove += "rm -f " + Quote(Path.Combine(LinuxFolder, path)) + "\n";
        return "#!/bin/sh\n" +
               "PID=" + Process.GetCurrentProcess().Id + "\n" +
               "DIR=" + Quote(LinuxFolder) + "\n" +
               "NEW=" + Quote(newFolder) + "\n" +
               "while kill -0 \"$PID\" 2>/dev/null; do sleep 0.5; done\n" +
               "cp -a \"$NEW/.\" \"$DIR/\"\n" + remove +
               "chmod +x " + Quote(LinuxProgram) + "\n" +
               "rm -rf " + Quote(work) + " " + Quote(setupPath) + "\n" +
               "cd \"$DIR\" && nohup " + Quote(LinuxProgram) + " >/dev/null 2>&1 &\n";
    }

    // A path in single quotes for the shell
    static string Quote(string path)
    {
        return "'" + path.Replace("'", "'\\''") + "'";
    }

    static void RunAndWait(string program, string arguments)
    {
        ProcessStartInfo start = new ProcessStartInfo(program, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        using (Process process = Process.Start(start))
        {
            string errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new Exception(program + " stopped with code " + process.ExitCode + ": " + errors);
            }
        }
    }

    static string FirstOrNull(string[] items) => items != null && items.Length > 0 ? items[0] : null;

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception) { }
    }

    void InstallFailed()
    {
        failReason = "The update could not be installed. You can download it from o-manager.se.";
        state = State.Failed;
        Refresh();
    }

    void OnLater()
    {
        if (download != null)
        {
            download.Abort();
        }
        state = State.Cancelled;
        Refresh();
    }

    void OnRetry()
    {
        if (state == State.Manual)
        {
            Application.OpenURL(WebsiteUrl);
            return;
        }
        if (string.IsNullOrEmpty(downloadUrl))
        {
            return;
        }
        StartCoroutine(Download());
    }

    // ---------- Versions ----------

    static string CleanVersion(string tag)
    {
        tag = (tag ?? "").Trim();
        if (tag.StartsWith("v", StringComparison.OrdinalIgnoreCase)) tag = tag.Substring(1);
        // A tag typed as "v.1.0.6.1" must still read as 1.0.6.1, not ".1.0.6.1"
        return tag.TrimStart('.', ' ');
    }

    static Version ParseVersion(string text)
    {
        text = CleanVersion(text);
        // Keep only "1.2.3" from things like "1.2.3-beta"
        int end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.')) end++;
        text = text.Substring(0, end).Trim('.');
        if (text.Length == 0) return null;
        if (!text.Contains(".")) text += ".0";
        return Version.TryParse(text, out Version v) ? v : null;
    }

    // True when the release tag is a higher version than the running game. 1.0 and 1.0.0 count as the same.
    public static bool IsNewer(string tag, string current)
    {
        Version remote = ParseVersion(tag);
        Version local = ParseVersion(current);
        if (remote == null || local == null) return false;
        return Normal(remote) > Normal(local);
    }

    static Version Normal(Version v)
    {
        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
    }

    static string Mb(long bytes)
    {
        return (bytes / 1048576f).ToString("0") + " MB";
    }

    // The release text (the card scrolls when it is long), without Markdown signs
    static string ShortNotes(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        string[] lines = body.Replace("\r", "").Split('\n');
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        int count = 0;
        foreach (string raw in lines)
        {
            string trimmed = raw.Trim();
            bool heading = trimmed.StartsWith("#");
            string line = trimmed.TrimStart('#', '*', '-', ' ').Replace("**", "");
            if (line.Length == 0) continue;
            if (count == 60) { text.Append("\n…"); break; }
            if (count > 0) text.Append(heading ? "\n\n" : "\n");
            // A heading is bold text; the lines under it are bullets
            if (heading) text.Append("<b>").Append(line).Append("</b>");
            else text.Append("• ").Append(line);
            count++;
        }
        return text.ToString();
    }

    // ---------- The card ----------

    void Build()
    {
        root = new GameObject("Updater canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 240; // above the pages, below the Esc menu
        ScreenSettings.Fit(root.GetComponent<CanvasScaler>());

        versionLabel = CourseUI.Text("Version", root.transform, "Version " + Application.version, 18,
                                     CourseUI.Hex("FFFFFF", 0.75f), FontStyles.Normal, TextAlignmentOptions.BottomRight);
        CourseUI.Place(versionLabel.rectTransform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-16, 10), new Vector2(400, 28));

        GameObject veil = CourseUI.Panel("Veil", root.transform, CourseUI.Hex("10241A", 0.55f), false).gameObject;
        CourseUI.Stretch((RectTransform)veil.transform);

        Image panel = CourseUI.CardPanel("Card", veil.transform);
        card = veil;
        CourseUI.Place(panel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640, 0));
        // Not while it downloads or installs: a slip would stop the update
        OutsideClick.Add(veil.transform, panel.rectTransform, () => { if (state == State.Failed || state == State.Manual) OnLater(); });
        CourseUI.Column(panel.gameObject, 16, new RectOffset(48, 48, 40, 40));
        panel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        titleText = CourseUI.Text("Title", panel.transform, "New version", 42, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Size(titleText, 54);
        // One line that shrinks to fit: "Updating to version 1.0.10" was wrapped and its last digit cut off (2026-11-26)
        titleText.enableWordWrapping = false;
        titleText.enableAutoSizing = true;
        titleText.fontSizeMin = 24;
        titleText.fontSizeMax = 42;

        // The notes scroll when they are taller than the card allows, so the whole update text can be read
        notesContent = CourseUI.ScrollList("NotesScroll", panel.transform, out notesScroll);
        notesScrollObject = notesScroll.gameObject;
        notesLayout = notesScrollObject.AddComponent<LayoutElement>();
        CourseUI.Column(notesContent.gameObject, 0, new RectOffset(0, 12, 0, 0));
        notesText = CourseUI.Text("Notes", notesContent, "", 22, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.TopLeft);
        notesText.overflowMode = TextOverflowModes.Overflow;

        Image track = CourseUI.Panel("Bar", panel.transform, CourseUI.FieldBorder);
        CourseUI.Size(track, 16);
        Image fill = CourseUI.Panel("Fill", track.transform, CourseUI.Accent);
        barFill = fill.rectTransform;
        barFill.anchorMin = Vector2.zero;
        barFill.anchorMax = new Vector2(0, 1);
        barFill.offsetMin = Vector2.zero;
        barFill.offsetMax = Vector2.zero;

        statusText = CourseUI.Text("Status", panel.transform, "", 22, CourseUI.InkMuted, FontStyles.Italic, TextAlignmentOptions.Center);
        // Long sentences wrap onto more lines; the card's column layout sizes it to the text
        statusText.overflowMode = TextOverflowModes.Overflow;

        RectTransform row = CourseUI.Rect("Buttons", panel.transform);
        CourseUI.Row(row.gameObject, 12, new RectOffset(0, 0, 4, 0));
        CourseUI.Size(row, 64);
        retryButton = CourseUI.Button("Retry", row, "Try again", CourseUI.ButtonKind.Primary, OnRetry, 24);
        CourseUI.Size(retryButton, -1, -1, 1);
        laterButton = CourseUI.Button("Later", row, "Later", CourseUI.ButtonKind.Light, OnLater, 24);
        CourseUI.Size(laterButton, -1, -1, 1);

        HoverTip.Add(laterButton, "Play this version now. The game tries to update again next time it starts.");

        Refresh();
    }

    void Refresh()
    {
        if (root == null) return;
        bool menu = OnMainMenu;
        versionLabel.gameObject.SetActive(menu);

        bool show = menu && (state == State.Downloading || state == State.Ready || state == State.Installing || state == State.Failed
                             || state == State.Manual);
        card.SetActive(show);
        // Off everywhere but the main menu, so no other page takes it for an open pop-up
        root.SetActive(menu);
        if (!show) return;

        titleText.text = state == State.Manual ? "Version " + newVersion + " is out" : "Updating to version " + newVersion;
        notesText.text = string.IsNullOrEmpty(notes) ? "" : notes;
        notesScrollObject.SetActive(!string.IsNullOrEmpty(notes));
        if (!string.IsNullOrEmpty(notes))
        {
            float wanted = notesText.GetPreferredValues(notes, 544f, 0f).y;
            notesLayout.preferredHeight = Mathf.Min(wanted + 4f, 320f);
            notesScroll.verticalNormalizedPosition = 1f;
        }
        barFill.transform.parent.gameObject.SetActive(state != State.Manual);
        retryButton.gameObject.SetActive(state == State.Failed || state == State.Manual);
        CourseUI.SetButtonText(retryButton, state == State.Manual ? "Open o-manager.se" : "Try again");
        laterButton.gameObject.SetActive(state != State.Installing);
        CourseUI.SetButtonText(laterButton, state == State.Failed || state == State.Manual ? "Play anyway" : "Later");

        switch (state)
        {
            case State.Downloading:
                statusText.text = "Downloading…";
                break;
            case State.Ready:
            case State.Installing:
                barFill.anchorMax = new Vector2(1, 1);
                statusText.text = !IsMac || !IsTranslocated ? "Installing. The game starts again by itself."
                    : (openInstalled ? "The new version is in your Applications folder and opens now." : "The new version is put in your Applications folder and opens by itself.")
                      + " Start O-Manager from there from now on. The old copies in Downloads can be thrown away.";
                break;
            case State.Failed:
                statusText.text = failReason ?? "The update could not be downloaded. Check your internet connection.";
                break;
            case State.Manual:
                statusText.text = manualReason;
                break;
        }
    }
}
