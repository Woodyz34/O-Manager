using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Fusion;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using Unity.Services.Authentication;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// A ban as the cloud tells an admin about it
public class BanRow
{
    public string player, name, reason;
    public long at, until;      // unix milliseconds
    public int times;           // how many times the player has been banned
}

// Bans from the whole game for some days (2027-01-01, Anders). The Cloud Code script "Moderation"
// (Docs/cloud-code/Moderation.js) keeps the list and decides who may ban; the game asks it at the start, on the main
// menu, in a lobby now and then, and at once when somebody in the lobby is banned. A banned player gets a page over
// everything that says why and counts down, and is let in by itself when the time is over. Without internet or without the script nobody is stopped, except a player this
// computer already knows is banned.
// The admin's side: a player's name in the lobby or the race's leaderboard (PlayerKick), and Settings > Players
// (SettingsPlayers).
public class PlayerBan : MonoBehaviour
{
    const string ScriptName = "Moderation";
    const float OnMenuEvery = 300f, InSessionEvery = 300f, WhileBanned = 60f, AfterTrouble = 60f;

    // True for those who may ban. Only for showing the buttons: the cloud checks it again
    public static bool Admin { get; private set; }

    // The ban this computer knows of. Stays when the player gets a new id by logging out
    class Known
    {
        public string player, reason;
        public long until;
    }
    static Known known;
    static long clockOff;            // the cloud's clock minus this computer's, ms
    static PlayerBan instance;
    static bool checking, noScript;
    static string checkedAs;
    static float checkedAt, nextTry;

    GameObject page;
    TextMeshProUGUI said, clock;
    Button again;
    bool inSession;
    float nextLook, nextMet;

    // (an Editor and its clone share PlayerPrefs, but are two players)
    static string Key(string name) => "Ban." + name + (Application.isEditor ? "." + Animator.StringToHash(Application.dataPath) : "");

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + clockOff;
    public static bool Banned => known != null && known.until > Now;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Admin = checking = noScript = false;
        known = null;
        instance = null;
        checkedAs = null;
        clockOff = 0;
        checkedAt = nextTry = 0f;
        met = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Player ban");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<PlayerBan>();
        known = Read<Known>("Known");
    }

    static T Read<T>(string name) where T : class
    {
        try { return JsonConvert.DeserializeObject<T>(PlayerPrefs.GetString(Key(name), "")); }
        catch (Exception) { return null; }
    }

    static void Write(string name, object value)
    {
        if (value == null) PlayerPrefs.DeleteKey(Key(name));
        else PlayerPrefs.SetString(Key(name), JsonConvert.SerializeObject(value));
        PlayerPrefs.Save();
    }

    void Update()
    {
        float now = Time.realtimeSinceStartup;
        if (now < nextLook) return;
        nextLook = now + 1f;

        NetworkRunner runner = Session();
        bool online = runner != null && runner.GameMode != GameMode.Single;
        if (Due(now, online)) CheckNow();
        inSession = online;
        if (online) TellWhoIAm();
        if (online && Admin && now >= nextMet)
        {
            nextMet = now + 5f;
            NoteMet();
        }

        bool banned = Banned;
        if (banned != (page != null))
        {
            if (banned) ShowPage();
            else
            {
                HidePage();
                UIToast.Show("Your ban is over. Welcome back!", 6f, CourseUI.Forest);
            }
        }
        if (!banned) return;
        nextLook = now + 0.2f;      // (the seconds count down evenly)
        Say();
        // Out of the lobby or the race, so nobody waits for a player who can not play
        if (runner != null && ActiveScene.Name != "MainMenu")
        {
            RunSession.Leaving();
            SceneLoader.LeaveSession(runner, "MainMenu", "Leaving");
        }
    }

    void LateUpdate()
    {
        if (page == null) return;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    bool Due(float now, bool online)
    {
        if (checking || noScript || now < nextTry) return false;
        if (checkedAs == null || CloudCourses.IsSignedIn && CloudCourses.PlayerId != checkedAs) return true;   // the start, or logged in as another
        float ago = now - checkedAt;
        if (Banned) return ago > WhileBanned;      // maybe let in again before the time is over
        if (online) return !inSession && ago > 30f || ago > InSessionEvery;
        return ActiveScene.Name == "MainMenu" && Application.isFocused && ago > OnMenuEvery;
    }

    static NetworkRunner Session()
    {
        foreach (NetworkRunner r in NetworkRunner.Instances)
            if (r != null && r.IsRunning) return r;
        return null;
    }

    // Everyone's Unity player id is on its player (the lobby does it too, but not for one who comes in during a race)
    static void TellWhoIAm()
    {
        NetworkPlayer me = NetworkPlayer.Local;
        if (me == null || me.Object == null || !me.Object.IsValid || !me.Object.HasStateAuthority || !CloudCourses.IsSignedIn) return;
        if (me.cloudId != CloudCourses.PlayerId) me.cloudId = CloudCourses.PlayerId;
    }

    // ---- Am I banned? ----

    public static async void CheckNow()
    {
        if (checking) return;
        checking = true;
        try
        {
            await CloudCourses.SignInAsync();
            string asked = CloudCourses.PlayerId;
            JObject answer = await Call("check", new { was = known != null ? known.player : "" });
            if (asked != CloudCourses.PlayerId) return;     // logged in as another meanwhile: asked again
            checkedAs = asked;
            checkedAt = Time.realtimeSinceStartup;
            clockOff = ((long?)answer["now"] ?? 0L) - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Admin = (bool?)answer["admin"] ?? false;
            long until = (long?)answer["until"] ?? 0L;
            bool had = known != null;
            known = until > Now ? new Known { player = (string)answer["player"], until = until, reason = CourseData.SafeText((string)answer["reason"], 120) } : null;
            if (had || known != null) Write("Known", known);
        }
        catch (Exception e)
        {
            Debug.Log("PlayerBan: not checked: " + e.Message);
            nextTry = Time.realtimeSinceStartup + AfterTrouble;
        }
        finally { checking = false; }
        if (instance != null) instance.nextLook = 0f;
    }

    // ---- The admin ----

    public static bool CanBan(NetworkPlayer target)
    {
        return Admin && target != null && target.Object != null && target.Object.IsValid && !target.Object.HasStateAuthority
            && target.cloudId.Length > 0;
    }

    public static async Task<List<BanRow>> ListAsync() => Rows(await Call("list", null));

    public static async Task<List<BanRow>> BanAsync(string player, string name, int minutes, string reason)
    {
        List<BanRow> rows = Rows(await Call("ban", new { player, name, minutes, reason }));
        // In the same lobby or race: that game looks at once
        NetworkPlayer me = NetworkPlayer.Local;
        if (me != null && me.Object != null && me.Object.IsValid)
            foreach (NetworkPlayer p in NetworkPlayer.All())
                if (p.Object != null && p.Object.IsValid && p.cloudId == player) me.RPC_CheckBan(p.Object.StateAuthority);
        return rows;
    }

    public static async Task<List<BanRow>> LiftAsync(string player) => Rows(await Call("lift", new { player }));

    static List<BanRow> Rows(JObject answer) => answer["bans"] != null ? answer["bans"].ToObject<List<BanRow>>() : new List<BanRow>();

    public static bool Runs(BanRow ban) => ban.until > Now;

    // "Sun 3 Jan 21:30", this computer's time
    public static string When(long until) =>
        DateTimeOffset.FromUnixTimeMilliseconds(until).ToLocalTime().ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture);

    public static string Left(long until)
    {
        double hours = Math.Max(0, until - Now) / 3600000.0;
        if (hours < 1) return Math.Max(1, (int)Math.Ceiling(hours * 60)) + " min left";
        int whole = (int)Math.Ceiling(hours);
        if (whole < 48) return whole == 1 ? "1 hour left" : whole + " hours left";
        return Math.Ceiling(hours / 24.0) + " days left";
    }

    // "14:32", "5:14:32", "2 days 05:14:32"
    public static string Countdown(long until)
    {
        TimeSpan left = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, until - Now) / 1000.0));
        if (left.Days > 0) return (left.Days == 1 ? "1 day " : left.Days + " days ") + left.ToString(@"hh\:mm\:ss");
        return left.ToString(left.Hours > 0 ? @"h\:mm\:ss" : @"mm\:ss");
    }

    // The players an admin has been online with, newest first, so one who has already left can be banned
    public class Met
    {
        public string id, name;
        public long at;
    }
    static List<Met> met;
    const int MostMet = 40;

    public static List<Met> LatelyMet => met ?? (met = Read<List<Met>>("Met") ?? new List<Met>());

    static void NoteMet()
    {
        bool news = false;
        foreach (NetworkPlayer p in NetworkPlayer.All())
        {
            if (!CanBan(p)) continue;
            string id = p.cloudId, name = CourseData.SafeText(BearMode.Name(p), 24);
            Met was = LatelyMet.Find(m => m.id == id);
            if (was != null && was.name == name && Now - was.at < 600000) continue;
            LatelyMet.Remove(was);
            LatelyMet.Insert(0, new Met { id = id, name = name, at = Now });
            news = true;
        }
        if (!news) return;
        if (LatelyMet.Count > MostMet) LatelyMet.RemoveRange(MostMet, LatelyMet.Count - MostMet);
        Write("Met", LatelyMet);
    }

    // ---- The cloud ----

    static async Task<JObject> Call(string action, object payload)
    {
        await CloudCourses.SignInAsync();
        string url = "https://cloud-code.services.api.unity.com/v1/projects/" + Application.cloudProjectId + "/scripts/" + ScriptName;
        var parameters = new Dictionary<string, string> { { "action", action } };
        if (payload != null) parameters["payload"] = JsonConvert.SerializeObject(payload);
        string body = JsonConvert.SerializeObject(new Dictionary<string, object> { { "params", parameters } });
        using (var request = new UnityWebRequest(url, "POST"))
        {
            request.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(body));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Authorization", "Bearer " + AuthenticationService.Instance.AccessToken);
            request.timeout = 30;
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone) await Task.Yield();
            string text = request.downloadHandler.text ?? "";
            if (request.result != UnityWebRequest.Result.Success)
            {
                if (request.responseCode == 404)
                {
                    noScript = true;    // not asked again until the game is started again
                    throw new Exception("The script \"Moderation\" is not in Unity Cloud yet.");
                }
                if (text.Contains("An admin can not be banned")) throw new Exception("An admin can't be banned.");
                if (text.Contains("Bad number of days")) throw new Exception("The script \"Moderation\" in Unity Cloud is an older one: publish the new one first.");
                if (text.Contains("Not allowed")) throw new Exception("This player id is not an admin.");
                if (request.result == UnityWebRequest.Result.ConnectionError) throw new Exception("Could not reach Unity Cloud. Check the internet connection.");
                throw new Exception("Unity Cloud said no (" + request.responseCode + "). Try again in a moment.");
            }
            return JObject.Parse(text)["output"] as JObject ?? throw new Exception("Unexpected answer from Unity Cloud.");
        }
    }

    // ---- The page a banned player sees ----

    void ShowPage()
    {
        SettingsWindow.Close();
        page = new GameObject("Banned", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        page.transform.SetParent(transform, false);
        Canvas canvas = page.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 31000;     // over every page, the loading page too
        ScreenSettings.Fit(page.GetComponent<CanvasScaler>());
        Image back = CourseUI.Panel("Back", page.transform, CourseUI.Hex("10241A"), false);
        CourseUI.Stretch(back.rectTransform);

        Image card = CourseUI.CardPanel("Card", page.transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(860, 570));
        CourseUI.Column(card.gameObject, 20, new RectOffset(56, 56, 46, 46));
        TextMeshProUGUI title = CourseUI.Text("Title", card.transform, "You are banned from O-Manager", 42, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Size(title, 60);
        clock = CourseUI.Text("Time left", card.transform, "", 72, CourseUI.Accent, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Size(clock, 90);
        said = CourseUI.Text("Text", card.transform, "", 25, CourseUI.Ink, FontStyles.Normal, TextAlignmentOptions.Center);
        CourseUI.Size(said, 130);
        again = CourseUI.Button("Check again", card.transform, "Check again", CourseUI.ButtonKind.Light, CheckNow, 24);
        CourseUI.Size(again, 60);
        Button quit = CourseUI.Button("Quit", card.transform, "Quit game", CourseUI.ButtonKind.Secondary, Quit, 24);
        CourseUI.Size(quit, 60);
    }

    void Say()
    {
        clock.text = Countdown(known.until);
        said.text = "You can play again <b>" + When(known.until) + "</b>."
            + (string.IsNullOrEmpty(known.reason) ? "" : "\n\nReason: " + known.reason);
        CourseUI.SetButtonText(again, checking ? "Checking..." : "Check again");
    }

    void HidePage()
    {
        Destroy(page);
        page = null;
    }

    static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
