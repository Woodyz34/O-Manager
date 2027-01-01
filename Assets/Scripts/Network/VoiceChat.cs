using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;
using Unity.Services.Authentication;
using Unity.Services.Vivox;
using UnityEngine;

// Voice chat in a multiplayer game (2027-01-01, Anders: "a button so we can talk to each other, not only write, and mute
// people"). Unity Vivox: free up to 5 000 players at the same time. Everyone in the same Fusion session is in one Vivox
// voice channel, from the lobby through the races and back, until they leave the session.
// - The microphone is OFF every time a session is joined: nobody is heard by mistake. The Mic button (VoicePanel) turns it
//   on and off, and the Talk key (KeyBinds, V) talks while it is held.
// - Others can be muted one by one (only for yourself), and stay muted next time (by their Unity player id).
// - Voice chat can be turned off in Settings > Sound: then this computer is not in the channel at all.
// Needs Vivox set up once for the project in the Unity dashboard; until it is, Status tells what went wrong and the rest of
// the game is as before.
public class VoiceChat : MonoBehaviour
{
    public enum State { Off, Connecting, Connected, Failed }

    const string EnabledKey = "Voice.Enabled", VolumeKey = "Voice.Volume", MicVolumeKey = "Voice.MicVolume", MutedKey = "Voice.Muted";

    static VoiceChat instance;
    static readonly HashSet<string> muted = new HashSet<string>();
    static bool mutedLoaded;

    public static State Now { get; private set; } = State.Off;
    public static string Problem { get; private set; } = "";
    public static bool MicOn { get; private set; }
    // The microphone sends right now (Mic on, or the Talk key held)
    public static bool Sending { get; private set; }
    public static event Action Changed;

    string channel;          // the channel this computer is in (or on its way into)
    bool busy;
    float nextLook;
    float retryAt;

    // ---- Where the voice chat is (2027-01-01) ----

    // The project's Vivox server, domain and token issuer, as Project Settings > Services > Vivox shows them. Vivox
    // reads them from the Editor's settings, but on Anders' computer Unity's fetch of them failed (503) and the game
    // started with an empty server ("'server' is null or empty"). So the game gives them itself. None of them is secret:
    // the secret Vivox key is never in the game (Test Mode off); players get their voice tokens through Unity's sign-in.
    // They are set as the same options the Editor writes, so Vivox still adds the environment to the server address.
    const string VivoxServer = "https://unity.vivox.com/appconfig/57734-o-man-49688";
    const string VivoxDomain = "mtu1xp.vivox.com";
    const string VivoxIssuer = "57734-o-man-49688";

    public static void AddCredentials(Unity.Services.Core.InitializationOptions options)
    {
        options.SetOption("com.unity.services.vivox.server", VivoxServer);
        options.SetOption("com.unity.services.vivox.domain", VivoxDomain);
        options.SetOption("com.unity.services.vivox.issuer", VivoxIssuer);
    }

    // ---- Settings (Settings > Sound) ----

    public static bool Enabled
    {
        get => PlayerPrefs.GetInt(EnabledKey, 1) == 1;
        set { PlayerPrefs.SetInt(EnabledKey, value ? 1 : 0); PlayerPrefs.Save(); Changed?.Invoke(); }
    }

    // 0..2, 1 = as loud as they speak
    public static float Volume
    {
        get => PlayerPrefs.GetFloat(VolumeKey, 1f);
        set { PlayerPrefs.SetFloat(VolumeKey, Mathf.Clamp(value, 0f, 2f)); PlayerPrefs.Save(); ApplyVolumes(); }
    }

    public static float MicVolume
    {
        get => PlayerPrefs.GetFloat(MicVolumeKey, 1f);
        set { PlayerPrefs.SetFloat(MicVolumeKey, Mathf.Clamp(value, 0f, 2f)); PlayerPrefs.Save(); ApplyVolumes(); }
    }

    // Vivox volumes go from -50 (silent) through 0 (as it is) to +50
    static int VivoxLevel(float share) => share <= 1f ? Mathf.RoundToInt(-50f + 50f * share) : Mathf.RoundToInt((share - 1f) * 25f);

    static bool Ready => Now == State.Connected && VivoxService.Instance != null;

    static void ApplyVolumes()
    {
        if (!Ready) return;
        try
        {
            VivoxService.Instance.SetOutputDeviceVolume(VivoxLevel(Volume));
            VivoxService.Instance.SetInputDeviceVolume(VivoxLevel(MicVolume));
        }
        catch (Exception e) { Debug.LogWarning("VoiceChat: volume " + e.Message); }
    }

    // ---- The microphone ----

    public static void SetMic(bool on)
    {
        MicOn = on;
        instance?.ApplyMic(true);
        Changed?.Invoke();
    }

    public static void ToggleMic() => SetMic(!MicOn);

    void ApplyMic(bool force)
    {
        bool talkKey = KeyBinds.Held(KeyBinds.Act.Talk) && !LobbyChat.Typing;
        bool send = Ready && (MicOn || talkKey);
        if (send == Sending && !force) return;
        Sending = send;
        if (Ready)
        {
            try
            {
                if (send) VivoxService.Instance.UnmuteInputDevice();
                else VivoxService.Instance.MuteInputDevice();
            }
            catch (Exception e) { Debug.LogWarning("VoiceChat: mic " + e.Message); }
        }
        Changed?.Invoke();
    }

    // ---- The others ----

    public struct Person
    {
        public string playerId;
        public string name;
        public bool me;
        public bool speaking;
        public bool muted;
    }

    static readonly List<Person> people = new List<Person>();

    // Everyone in the voice channel now, this player first
    public static List<Person> People()
    {
        people.Clear();
        if (!Ready || instance == null || string.IsNullOrEmpty(instance.channel)) return people;
        try
        {
            if (!VivoxService.Instance.ActiveChannels.TryGetValue(instance.channel, out var list)) return people;
            foreach (VivoxParticipant p in list)
            {
                people.Add(new Person
                {
                    playerId = p.PlayerId,
                    name = ChatFilter.Clean(string.IsNullOrEmpty(p.DisplayName) ? "Player" : p.DisplayName),
                    me = p.IsSelf,
                    speaking = p.IsSelf ? Sending && p.SpeechDetected : p.SpeechDetected && !IsMuted(p.PlayerId),
                    muted = !p.IsSelf && IsMuted(p.PlayerId),
                });
            }
        }
        catch (Exception e) { Debug.LogWarning("VoiceChat: people " + e.Message); }
        people.Sort((a, b) => a.me != b.me ? (a.me ? -1 : 1) : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        return people;
    }

    public static bool IsMuted(string playerId)
    {
        LoadMuted();
        return !string.IsNullOrEmpty(playerId) && muted.Contains(playerId);
    }

    public static void SetMuted(string playerId, bool mute)
    {
        if (string.IsNullOrEmpty(playerId)) return;
        LoadMuted();
        if (mute) muted.Add(playerId); else muted.Remove(playerId);
        PlayerPrefs.SetString(MutedKey, string.Join(",", muted));
        PlayerPrefs.Save();
        instance?.ApplyMutes();
        Changed?.Invoke();
    }

    static void LoadMuted()
    {
        if (mutedLoaded) return;
        mutedLoaded = true;
        foreach (string id in PlayerPrefs.GetString(MutedKey, "").Split(','))
            if (id.Length > 0) muted.Add(id);
    }

    void ApplyMutes()
    {
        if (!Ready || string.IsNullOrEmpty(channel)) return;
        try
        {
            if (!VivoxService.Instance.ActiveChannels.TryGetValue(channel, out var list)) return;
            foreach (VivoxParticipant p in list)
            {
                if (p.IsSelf) continue;
                bool want = IsMuted(p.PlayerId);
                if (p.IsMuted == want) continue;
                if (want) p.MutePlayerLocally(); else p.UnmutePlayerLocally();
            }
        }
        catch (Exception e) { Debug.LogWarning("VoiceChat: mute " + e.Message); }
    }

    // ---- Joining and leaving ----

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Voice chat");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<VoiceChat>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
        Now = State.Off;
        Problem = "";
        MicOn = false;
        Sending = false;
        muted.Clear();
        mutedLoaded = false;
        Changed = null;
    }

    // The Vivox channel of the multiplayer session this computer is in now, or null
    static string WantedChannel()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (local == null || local.Object == null || !local.Object.IsValid) return null;
        NetworkRunner runner = local.Runner;
        if (runner == null || !runner.IsRunning || runner.GameMode == GameMode.Single) return null;
        if (!runner.SessionInfo.IsValid || string.IsNullOrEmpty(runner.SessionInfo.Name)) return null;
        return ChannelName(runner.SessionInfo.Name);
    }

    // Vivox channel names take only some characters: the session's name as a short hash
    public static string ChannelName(string session)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (char c in session) { h ^= c; h *= 16777619; }
            uint g = 5381;
            foreach (char c in session) g = g * 33 + c;
            return "om-" + h.ToString("x8") + g.ToString("x8");
        }
    }

    void Update()
    {
        if (Ready) ApplyMic(false);
        if (busy || Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 0.5f;

        string want = Enabled ? WantedChannel() : null;
        if (want == channel && (want == null || Now == State.Connected)) return;
        if (want != null && Now == State.Failed && Time.unscaledTime < retryAt && want == channel) return;
        Go(want);
    }

    async void Go(string want)
    {
        busy = true;
        try
        {
            if (channel != null && channel != want) await Leave();
            if (want != null) await Join(want);
        }
        catch (Exception e)
        {
            Debug.LogWarning("VoiceChat: " + e);
            Now = State.Failed;
            Problem = Explain(e);
            retryAt = Time.unscaledTime + 30f;
            Changed?.Invoke();
        }
        finally { busy = false; }
    }

    async Task Join(string want)
    {
        channel = want;
        Now = State.Connecting;
        Problem = "";
        MicOn = false;          // never heard by mistake: the mic starts off in every new session
        Changed?.Invoke();

        await CloudCourses.SignInAsync();   // Unity services + the same player id as the cloud save
        IVivoxService vivox = VivoxService.Instance;
        if (vivox.InitializationState != VivoxInitializationState.Initialized) await vivox.InitializeAsync();
        string playerId = AuthenticationService.Instance.PlayerId;
        // Logged in as another player (a log in to an account since): start again as this one
        if (vivox.IsLoggedIn && vivox.SignedInPlayerId != playerId) await vivox.LogoutAsync();
        if (!vivox.IsLoggedIn) await vivox.LoginAsync(new LoginOptions { DisplayName = MyName() });
        // (left or changed its mind while this waited)
        if (channel != want) return;
        await vivox.JoinGroupChannelAsync(want, ChatCapability.AudioOnly);
        if (channel != want) { await vivox.LeaveChannelAsync(want); return; }
        Now = State.Connected;
        vivox.MuteInputDevice();
        Sending = false;
        ApplyVolumes();
        ApplyMutes();
        ApplyMic(true);
        Debug.Log("VoiceChat: in " + want);
    }

    async Task Leave()
    {
        string old = channel;
        channel = null;
        MicOn = false;
        Sending = false;
        Now = State.Off;
        Changed?.Invoke();
        IVivoxService vivox = VivoxService.Instance;
        if (vivox == null || !vivox.IsLoggedIn) return;
        try
        {
            if (vivox.ActiveChannels.ContainsKey(old)) await vivox.LeaveChannelAsync(old);
        }
        catch (Exception e) { Debug.LogWarning("VoiceChat: leave " + e.Message); }
    }

    static string MyName()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        string name = local != null ? local.nickName.ToString() : "";
        name = string.IsNullOrWhiteSpace(name) ? "Player" : name.Trim();
        return name.Length > 30 ? name.Substring(0, 30) : name;
    }

    static string Explain(Exception e)
    {
        string text = e.Message ?? "";
        if (text.IndexOf("credential", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("not configured", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("server", StringComparison.OrdinalIgnoreCase) >= 0 && text.IndexOf("null", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Voice chat is not set up for the game yet.";
        return "Could not connect to voice chat. Trying again soon.";
    }

    void OnApplicationQuit()
    {
        try
        {
            if (VivoxService.Instance != null && VivoxService.Instance.IsLoggedIn) _ = VivoxService.Instance.LogoutAsync();
        }
        catch { }
    }
}
