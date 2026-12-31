using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Unity.Services.Authentication;
using Unity.Services.CloudSave;
using Unity.Services.CloudSave.Models;
using Unity.Services.Core;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

// The player's runners and money in Unity Cloud, so they follow the player to another computer (2026-12-30, Anders).
//
// They are still saved on the computer first (Money, RunnerCollection, PrizePacks), so the game works without internet.
// Ten seconds after something has changed the changes are added to the save in the cloud: private player data, key
// "progress" (ProgressSave). What has changed is counted from "Base", the last save both agreed on, so two computers
// with the same account add up.
//
// Who the player is: everybody is signed in without a name from the start (CloudCourses.SignInAsync) and gets a player
// id that only this computer knows. An account is a username and a password put on that same player id, so contests,
// ranking, courses and maps come along too. Another computer logs in with them and becomes the same player.
// Needs "Username & Password" as an identity provider in the Unity dashboard (Player Authentication).
//
// Kept on this computer (PlayerPrefs):
//   Owner    the player id whose runners and money these are
//   User     its username, empty without an account
//   Base     see above
//   Pending  a save that was sent and may or may not have arrived
//   Switch   "bring|name" or "leave|name": a log in that is not finished yet
//   Aside.x  what lay here when somebody else logged in. Never read by the game: a way back if something went wrong
public class CloudProgress : MonoBehaviour
{
    public enum State { Waiting, Saving, Saved, Offline, LoggedOut }

    const string SaveKey = "progress";
    const string Bring = "bring", Leave = "leave";
    const float WaitAfterChange = 10f, LongestWait = 300f;
    const float LookAgain = 300f;            // how often the main menu looks in the cloud when nothing has changed here

    public static State Now { get; private set; }
    public static event Action Changed;      // the state or the account

    static CloudProgress keeper;
    static Task syncing;
    static bool applying, coursesDone, nameAsked;
    static bool dirty;
    static float syncAt;                     // when to save next (realtime), while dirty
    static float wait;                       // longer after every try that failed
    static float lookedAt;                   // when it was last fetched (realtime)

    class Sent
    {
        public string owner, stamp;
        public ProgressSave here;
    }

    // ---- Start ----

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Now = State.Waiting;
        Changed = null;
        keeper = null;
        syncing = null;
        applying = coursesDone = nameAsked = dirty = false;
        wait = WaitAfterChange;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Begin()
    {
        GameObject go = new GameObject("Cloud progress");
        DontDestroyOnLoad(go);
        keeper = go.AddComponent<CloudProgress>();
    }

    void OnEnable()
    {
        Money.Changed += OnChange;
        RunnerCollection.Changed += OnChange;
        PrizePacks.Changed += OnChange;
        SceneManager.sceneLoaded += OnScene;
    }

    void OnDisable()
    {
        Money.Changed -= OnChange;
        RunnerCollection.Changed -= OnChange;
        PrizePacks.Changed -= OnChange;
        SceneManager.sceneLoaded -= OnScene;
    }

    static void OnChange()
    {
        if (!applying) SaveSoon(WaitAfterChange);
    }

    // The main menu: also fetches what has happened on another computer
    static void OnScene(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "MainMenu") return;
        if (dirty || Now != State.Saved || Time.realtimeSinceStartup - lookedAt > LookAgain) SaveSoon(1f);
    }

    static void SaveSoon(float seconds)
    {
        dirty = true;
        wait = WaitAfterChange;
        syncAt = Time.realtimeSinceStartup + seconds;
    }

    void Update()
    {
        if (!dirty || Time.realtimeSinceStartup < syncAt || (syncing != null && !syncing.IsCompleted)) return;
        InBackground();
    }

    void OnApplicationFocus(bool focus)
    {
        if (!focus && dirty) syncAt = 0f;    // maybe on the way to closing the game
    }

    static async void InBackground()
    {
        try
        {
            await SyncAsync();
            wait = WaitAfterChange;
            lookedAt = Time.realtimeSinceStartup;
            Tell();
        }
        catch (Exception e)
        {
            // Without internet: everything is on this computer, and it is tried again
            Debug.Log("CloudProgress: not saved in the cloud: " + e.Message);
            wait = Mathf.Min(wait * 3f, LongestWait);
            dirty = true;
            syncAt = Time.realtimeSinceStartup + wait;
            return;
        }
        // Another computer with the same account may have made or deleted courses
        if (coursesDone || !HasAccount || Now != State.Saved) return;
        coursesDone = true;
        try { await CloudCourses.PublishMineAsync(); }
        catch (Exception e) { Debug.Log("CloudProgress: the courses were not fetched: " + e.Message); }
    }

    // Once: it is there, and what an account is for
    static void Tell()
    {
        if (Now != State.Saved || HasAccount || Get("Told") != "" || ActiveScene.Name != "MainMenu" || ReadHere().runners.Count == 0) return;
        Set("Told", "1");
        PlayerPrefs.Save();
        UIToast.Show("Your runners and money are now saved in the cloud too. Create an account, at the top left, to reach them from another computer.", 10f, CourseUI.Forest);
    }

    static void SetState(State state)
    {
        if (Now == state) return;
        Now = state;
        Changed?.Invoke();
    }

    // ---- What lies on this computer ----

    // As Money.Key: in the Editor every project folder is its own player
    static string Key(string name) => "OManager.Cloud." + name + (Application.isEditor ? "." + Animator.StringToHash(Application.dataPath) : "");
    static string Get(string name) => PlayerPrefs.GetString(Key(name), "");
    static void Set(string name, string value)
    {
        if (string.IsNullOrEmpty(value)) PlayerPrefs.DeleteKey(Key(name));
        else PlayerPrefs.SetString(Key(name), value);
    }

    static string Text(object value) => JsonConvert.SerializeObject(value);

    static T Read<T>(string json) where T : class
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonConvert.DeserializeObject<T>(json); }
        catch (Exception e)
        {
            Debug.LogWarning("CloudProgress: unreadable save on this computer: " + e.Message);
            return null;
        }
    }

    const string NickPref = "PlayerNickName", ContestNamePref = "Contests.Name";

    static ProgressSave ReadHere()
    {
        ProgressSave here = new ProgressSave { money = Money.Saved(), packsOpened = RunnerCollection.PacksOpened, runners = RunnerCollection.Copies() };
        foreach (string kind in PrizePacks.Waiting()) here.packs[kind] = here.packs.TryGetValue(kind, out int n) ? n + 1 : 1;
        here.nick = PlayerPrefs.GetString(LocalPrefs.Key(NickPref), "");
        here.contestName = PlayerPrefs.GetString(LocalPrefs.Key(ContestNamePref), "");
        return here;
    }

    static void WriteHere(ProgressSave save)
    {
        applying = true;
        try
        {
            if (!string.IsNullOrEmpty(save.nick)) PlayerPrefs.SetString(LocalPrefs.Key(NickPref), save.nick);
            if (!string.IsNullOrEmpty(save.contestName)) PlayerPrefs.SetString(LocalPrefs.Key(ContestNamePref), save.contestName);
            Money.Replace(save.money);
            RunnerCollection.Replace(save.runners, save.packsOpened);
            List<string> waiting = new List<string>();
            foreach (var pair in save.packs) for (int i = 0; i < pair.Value; i++) waiting.Add(pair.Key);
            PrizePacks.Replace(waiting);
        }
        finally { applying = false; }
    }

    // ---- Saving ----

    // Adds what is new here to the cloud, and takes home what is new there. Throws when the cloud can not be reached.
    static Task SyncAsync()
    {
        if (syncing == null || syncing.IsCompleted) syncing = Sync();
        return syncing;
    }

    static async Task Sync()
    {
        dirty = false;
        try
        {
            await CloudCourses.SignInAsync();
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    await SyncOnce();
                    return;
                }
                // Another computer saved in between: read it again
                catch (CloudSaveException e) when (e.Reason == CloudSaveExceptionReason.Conflict && attempt < 4) { }
            }
        }
        catch (Exception)
        {
            dirty = true;
            SetState(State.Offline);
            throw;
        }
    }

    static async Task SyncOnce()
    {
        string me = CloudCourses.PlayerId, owner = Get("Owner"), change = Get("Switch");
        bool other = owner != "" && owner != me;
        // The computer has lost the account's sign-in (the password was changed on another one, for example) and got a
        // new nameless player. Its save must not be mixed with the account's: wait until the player logs in again.
        if (other && change == "" && Get("User") != "")
        {
            SetState(State.LoggedOut);
            return;
        }
        SetState(State.Saving);
        bool leave = other && change.StartsWith(Leave, StringComparison.Ordinal);

        var loaded = await CloudSaveService.Instance.Data.Player.LoadAsync(new HashSet<string> { SaveKey });
        ProgressSave cloud = null;
        string writeLock = null;
        // Does this player have an account that this computer does not know of (closed right after it was made)?
        if (!other && Get("User") == "" && !nameAsked)
        {
            nameAsked = true;
            try
            {
                string name = (await AuthenticationService.Instance.GetPlayerInfoAsync())?.Username;
                if (!string.IsNullOrEmpty(name)) Set("User", name);
            }
            catch (Exception e) { Debug.Log("CloudProgress: no player info: " + e.Message); }
        }
        if (loaded.TryGetValue(SaveKey, out Item item))
        {
            // (a save that can not be read throws, and is left as it is)
            cloud = JsonConvert.DeserializeObject<ProgressSave>(CloudPack.Unpack(item.Value.GetAs<string>()))?.Mend();
            writeLock = item.WriteLock;
        }
        if (CloudCourses.PlayerId != me) throw new InvalidOperationException("Another player logged in.");

        ProgressSave here = ReadHere(), sum;
        if (leave)
        {
            // Logged out: an empty game, but not one more free pack
            sum = cloud ?? new ProgressSave { packsOpened = 1 };
        }
        else
        {
            ProgressSave before = other ? null : Read<ProgressSave>(Get("Base"))?.Mend();
            Sent sent = Read<Sent>(Get("Pending"));
            if (sent != null && sent.owner == me && sent.here != null && cloud != null && cloud.stamps.Contains(sent.stamp)) before = sent.here.Mend();
            sum = ProgressSave.Merge(cloud ?? new ProgressSave(), here, before ?? new ProgressSave());
        }

        if (cloud == null ? !sum.IsEmpty : !sum.SameAs(cloud))
        {
            string stamp = ProgressSave.NewStamp();
            sum = sum.Copy();
            sum.Stamp(stamp);
            sum.savedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!leave)
            {
                Set("Pending", Text(new Sent { owner = me, stamp = stamp, here = here }));
                PlayerPrefs.Save();
            }
            await CloudSaveService.Instance.Data.Player.SaveAsync(new Dictionary<string, SaveItem> { { SaveKey, new SaveItem(CloudPack.Pack(Text(sum)), writeLock) } });
        }

        // From here to the end without waiting for anything, so it is either all done or not at all.
        // What happened here while the cloud answered is added, and saved the next time.
        ProgressSave now = ReadHere(), result = ProgressSave.Merge(sum, now, here);
        if (leave) CourseLibrary.SwitchOwner(owner, me);
        if (!result.SameAs(now)) WriteHere(result);
        if (!now.SameAs(here)) SaveSoon(WaitAfterChange);
        Set("Owner", me);
        Set("Base", Text(sum));
        Set("Pending", null);
        // (the same player with a log in under way: it was never finished, so the name is not theirs)
        if (change != "" && other) Set("User", change.Substring(change.IndexOf('|') + 1));
        Set("Switch", null);
        PlayerPrefs.Save();
        SetState(State.Saved);
        if (change != "") Changed?.Invoke();
    }

    // ---- The account ----

    public static string Username => Get("User");
    public static bool HasAccount => Username != "";
    // Something here that would be left behind when another account logs in
    public static bool AnythingToBring => !HasAccount && !ReadHere().IsEmpty;

    // Null when one can log in or out now
    public static string WhyNotNow => NetworkPlayer.Local != null ? "Leave the lobby or the race first."
        : ContestRun.Active != null ? "Finish the contest first." : null;

    public static string UsernameProblem(string name)
    {
        if (name.Length < 3 || name.Length > 20) return "The username must have 3 to 20 characters.";
        foreach (char c in name)
            if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '-' || c == '@' || c == '_'))
                return "The username can only have the letters A-Z, numbers and . - @ _";
        return null;
    }

    public const string PasswordRules = "8 to 30 characters, with a small letter, a capital letter, a number and a symbol such as !";

    public static string PasswordProblem(string password)
    {
        bool small = false, capital = false, number = false, symbol = false;
        foreach (char c in password)
        {
            if (char.IsLower(c)) small = true;
            else if (char.IsUpper(c)) capital = true;
            else if (char.IsDigit(c)) number = true;
            else symbol = true;
        }
        return password.Length >= 8 && password.Length <= 30 && small && capital && number && symbol ? null : "The password needs " + PasswordRules + ".";
    }

    // Puts a username and a password on the player this computer already is: nothing moves
    public static async Task CreateAsync(string username, string password)
    {
        Require(WhyNotNow ?? UsernameProblem(username) ?? PasswordProblem(password));
        try
        {
            await CloudCourses.SignInAsync();
            await AuthenticationService.Instance.AddUsernamePasswordAsync(username, password);
        }
        catch (Exception e) { throw Explain(e, false); }
        // (Bring: after a lost sign-in the account gets what lies on this computer)
        await FinishSwitch(Bring, username);
    }

    // bring: what this computer has is added to the account, else only the account's is used here
    public static async Task LogInAsync(string username, string password, bool bring)
    {
        Require(WhyNotNow ?? (username == "" || password == "" ? "Write your username and password." : null));
        if (HasAccount) bring = false;      // from one account to another: never mixed
        string oldPlayer, oldToken;
        try
        {
            await SaveFirst();
            oldPlayer = CloudCourses.PlayerId;
            oldToken = AuthenticationService.Instance.AccessToken;
        }
        catch (Exception e) { throw Explain(e, true); }
        SetAside();
        Set("Switch", (bring ? Bring : Leave) + "|" + username);
        PlayerPrefs.Save();

        Exception failed = null;
        await CloudCourses.SwitchPlayerAsync(async () =>
        {
            // (the sign-in of the player before stays on the computer until the new one is in)
            AuthenticationService.Instance.SignOut();
            try { await AuthenticationService.Instance.SignInWithUsernamePasswordAsync(username, password); }
            catch (Exception e) { failed = e; }
            if (failed == null) return;
            Set("Switch", null);
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }, e => failed = failed ?? e);
        if (failed != null)
        {
            Set("Switch", null);
            PlayerPrefs.Save();
            SaveSoon(WaitAfterChange);
            throw Explain(failed, true);
        }
        await FinishSwitch(bring ? Bring : Leave, username);
        if (bring && oldPlayer != CloudCourses.PlayerId) await RemoveOldCourses(oldPlayer, oldToken);
    }

    // The account's runners and money leave this computer; they are in the cloud
    public static async Task LogOutAsync()
    {
        Require(WhyNotNow);
        try
        {
            await SaveFirst();
            if (Now == State.Saved) await CloudCourses.PublishMineAsync();
        }
        catch (Exception e) { throw Explain(e, true); }
        SetAside();
        Set("Switch", Leave + "|");
        PlayerPrefs.Save();
        Exception failed = null;
        await CloudCourses.SwitchPlayerAsync(async () =>
        {
            AuthenticationService.Instance.SignOut(true);
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }, e => failed = e);
        if (failed != null) throw Explain(failed, true);   // (goes on by itself the next time there is internet)
        await FinishSwitch(Leave, "");
    }

    public static async Task ChangePasswordAsync(string old, string password)
    {
        Require(PasswordProblem(password));
        try
        {
            await CloudCourses.SignInAsync();
            await AuthenticationService.Instance.UpdatePasswordAsync(old, password);
        }
        catch (Exception e) { throw Explain(e, true); }
    }

    // Everything of the player who is here now is in the cloud before another one comes in
    static async Task SaveFirst()
    {
        if (syncing != null && !syncing.IsCompleted)
        {
            try { await syncing; }
            catch (Exception) { }
        }
        await SyncAsync();
        // A contest result that has not arrived belongs to this player
        try { await ContestRun.SendUnsentAsync(); }
        catch (Exception e) { Debug.LogWarning("CloudProgress: a contest result could not be sent: " + e.Message); }
    }

    static void SetAside()
    {
        string owner = Get("Owner");
        ProgressSave here = ReadHere();
        if (owner != "" && !here.IsEmpty) Set("Aside." + owner, Text(here));
    }

    // Signed in as the new player: their runners, money, courses and prizes
    static async Task FinishSwitch(string how, string username)
    {
        if (Get("Owner") == CloudCourses.PlayerId)
        {
            // The same player as before, now with a name (or logged in again)
            Set("User", username);
            Set("Switch", null);
        }
        else Set("Switch", how + "|" + username);
        PlayerPrefs.Save();
        Changed?.Invoke();
        try
        {
            if (syncing != null && !syncing.IsCompleted)
            {
                try { await syncing; }      // (one that began before the switch)
                catch (Exception) { }
            }
            await SyncAsync();
            coursesDone = true;
            await CloudCourses.PublishMineAsync();
        }
        catch (Exception e)
        {
            // Logged in, but the rest did not come: it is tried again by itself
            Debug.LogWarning("CloudProgress: " + e);
            coursesDone = false;
            SaveSoon(WaitAfterChange);
            throw new AccountException("You are logged in, but not everything has been fetched from the cloud yet. The game tries again by itself.");
        }
        ContestsPage.ClaimAgain();
    }

    // The courses came along to the account. The nameless player they were published by is never used again, so without
    // this everybody would see them twice.
    static async Task RemoveOldCourses(string player, string token)
    {
        string url = "https://cloud-save.services.api.unity.com/v1/data/projects/" + Application.cloudProjectId + "/players/" + player + "/public/items/" + CloudCourses.CoursesKey;
        using (UnityWebRequest request = UnityWebRequest.Delete(url))
        {
            request.SetRequestHeader("Authorization", "Bearer " + token);
            request.timeout = 15;
            UnityWebRequestAsyncOperation operation = request.SendWebRequest();
            while (!operation.isDone) await Task.Yield();
            if (request.result != UnityWebRequest.Result.Success) Debug.Log("CloudProgress: the old courses were not taken away: " + request.responseCode + " " + request.error);
        }
    }

    // ---- When it does not work ----

    static void Require(string problem)
    {
        if (problem != null) throw new AccountException(problem);
    }

    static AccountException Explain(Exception e, bool logIn)
    {
        if (e is AccountException known) return known;
        Debug.LogWarning("CloudProgress: " + e);
        int code = e is RequestFailedException failed ? failed.ErrorCode : 0;
        string said = e.Message ?? "";
        bool Says(string word) => said.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        if (e is ServicesInitializationException || code == CommonErrorCodes.TransportError || code == CommonErrorCodes.Timeout)
            return new AccountException("Could not reach Unity Cloud. Check the internet connection.");
        if (code == CommonErrorCodes.TooManyRequests) return new AccountException("Too many tries. Wait a minute and try again.");
        if (code == AuthenticationErrorCodes.InvalidProvider || Says("provider"))
            return new AccountException("Accounts are not switched on in Unity Cloud yet.");
        if (!logIn && (code == AuthenticationErrorCodes.AccountAlreadyLinked || Says("exist") || Says("taken")))
            return new AccountException("That username is taken. Choose another one.");
        if (logIn && (code == AuthenticationErrorCodes.InvalidParameters || Says("password") || Says("credential")))
            return new AccountException("Wrong username or password.");
        return new AccountException("Unity Cloud said no: " + said);
    }
}

public class AccountException : Exception
{
    public AccountException(string message) : base(message) { }
}
