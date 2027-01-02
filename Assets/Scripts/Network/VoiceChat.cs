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
// - Proximity voice (2027-01-02, Anders; the host's choice in Settings > Lobby, ExtraModes.NearVoice): while one runs in the 3D mass start or
//   relay one is in another channel of the same session, a positional one, where Vivox itself lets you hear only those near
//   (also from the left or right). Those who watch, wait for their leg or are in stay in the usual one together, so they
//   can't help a runner with the GPS in front of them. They are ghosts: they also listen in the near channel, from where the
//   runner they follow is, but their microphone goes to the usual channel only (Listen).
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

    // Proximity voice, in metres: as loud as they speak up to NearClear, then as in real life half as loud for every time the
    // distance doubles (10 m 50 %, 20 m 25 %), and nothing from NearReach on
    public const int NearReach = 50;
    const int NearClear = 5;
    const string NearEnd = "-near";
    static bool IsNear(string name) => name != null && name.EndsWith(NearEnd, StringComparison.Ordinal);
    // In the proximity channel now
    public static bool Near => Ready && instance != null && IsNear(instance.channel);
    float nextPlace;

    // A ghost: in the usual channel, and also listening in this one, or null
    string listen;
    bool tied;               // the microphone goes to the usual channel only
    float listenRetryAt;
    bool toldGhost;
    public static bool Ghost => Ready && instance != null && instance.listen != null;
    // The voice of a ghost in the near channel would come from here: far from every runner, so that it is neither heard nor
    // listed there, even if the microphone should ever be sent to it
    static readonly Vector3 Nowhere = new Vector3(-100000f, -100000f, -100000f);

    string channel;          // the channel this computer is in (or on its way into)
    bool busy;
    float nextLook;
    float retryAt;
    float nextMutes;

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

    // How the Talk key (V) works (2027-01-01, Anders): held to talk, or pressed once to turn the microphone on and once more to
    // turn it off (the same as the Mic button)
    const string KeyModeKey = "Voice.KeyToggles";

    public static bool KeyToggles
    {
        get => PlayerPrefs.GetInt(KeyModeKey, 0) == 1;
        set { PlayerPrefs.SetInt(KeyModeKey, value ? 1 : 0); PlayerPrefs.Save(); instance?.ApplyMic(true); Changed?.Invoke(); }
    }

    // A line on how to talk with the key, for the Voice window and the tips
    public static string KeyHint()
    {
        string key = KeyBinds.Text(KeyBinds.Act.Talk);
        return KeyToggles ? "Or press " + key + " to turn it on and off." : "Or hold " + key + " to talk while it is off.";
    }

    public static void SetMic(bool on)
    {
        MicOn = on;
        instance?.ApplyMic(true);
        Changed?.Invoke();
    }

    public static void ToggleMic() => SetMic(!MicOn);

    void ApplyMic(bool force)
    {
        bool talkKey = !KeyToggles && KeyBinds.Held(KeyBinds.Act.Talk) && !LobbyChat.Typing;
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
        public int player;      // the Fusion player (PlayerRef.PlayerId) it is in the lobby, or -1
        public string name;
        public bool me;
        public bool speaking;
        public bool muted;
        public bool runner;     // out running, and this player is a ghost there: hears them, is not heard
    }

    static readonly List<Person> people = new List<Person>();

    // Everyone in the voice channel now, this player first
    public static List<Person> People()
    {
        people.Clear();
        if (!Ready || instance == null || string.IsNullOrEmpty(instance.channel)) return people;
        try
        {
            AddPeople(instance.channel, false);
            if (instance.listen != null) AddPeople(instance.listen, true);
        }
        catch (Exception e) { Debug.LogWarning("VoiceChat: people " + e.Message); }
        people.Sort((a, b) => a.me != b.me ? (a.me ? -1 : 1) : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        return people;
    }

    static void AddPeople(string of, bool runners)
    {
        if (!VivoxService.Instance.ActiveChannels.TryGetValue(of, out var list)) return;
        foreach (VivoxParticipant p in list)
        {
            if (runners && (p.IsSelf || people.Exists(q => q.playerId == p.PlayerId))) continue;
            ReadName(p.DisplayName, out int player, out string name);
            people.Add(new Person
            {
                playerId = p.PlayerId,
                player = player,
                name = ChatFilter.Clean(name),
                me = p.IsSelf,
                speaking = p.IsSelf ? Sending && p.SpeechDetected : p.SpeechDetected && !IsMuted(p.PlayerId),
                muted = !p.IsSelf && IsMuted(p.PlayerId),
                runner = runners,
            });
        }
    }

    // Who is talking now, by their Fusion player (the lobby's runners and player list, LobbyCrowd/LobbyPlayerListUI):
    // looked up at most ten times a second
    static readonly Dictionary<int, Person> byPlayer = new Dictionary<int, Person>();
    static int byPlayerFrame = -100;
    static float byPlayerTime = -1f;

    public static bool Find(int player, out Person person)
    {
        if (Time.unscaledTime - byPlayerTime > 0.1f && byPlayerFrame != Time.frameCount)
        {
            byPlayerTime = Time.unscaledTime;
            byPlayerFrame = Time.frameCount;
            byPlayer.Clear();
            foreach (Person p in People()) if (p.player >= 0) byPlayer[p.player] = p;
        }
        return byPlayer.TryGetValue(player, out person);
    }

    public static bool Talking(int player) => Find(player, out Person p) && p.speaking;

    // The name in Vivox is "<Fusion player>|<name>", so that a voice can be put on the right runner in the lobby
    static string VivoxName()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        int id = local != null && local.Object != null && local.Object.IsValid ? local.Object.StateAuthority.PlayerId : -1;
        return id + "|" + MyName();
    }

    static void ReadName(string vivoxName, out int player, out string name)
    {
        player = -1;
        name = string.IsNullOrEmpty(vivoxName) ? "Player" : vivoxName;
        int bar = name.IndexOf('|');
        if (bar <= 0) return;
        if (int.TryParse(name.Substring(0, bar), out int id)) player = id;
        name = name.Substring(bar + 1);
        if (name.Length == 0) name = "Player";
    }

    // ---- How loud each one is, only for you (0..2, 1 = as they speak), kept by their player id ----

    public static float PlayerVolume(string playerId) => string.IsNullOrEmpty(playerId) ? 1f : PlayerPrefs.GetFloat("Voice.Vol." + playerId, 1f);

    public static void SetPlayerVolume(string playerId, float share)
    {
        if (string.IsNullOrEmpty(playerId)) return;
        PlayerPrefs.SetFloat("Voice.Vol." + playerId, Mathf.Clamp(share, 0f, 2f));
        PlayerPrefs.Save();
        instance?.ApplyMutes();
    }

    // ---- The microphone to use (Settings > Sound, the Voice window) ----

    const string MicKey = "Voice.Mic";

    // Vivox lists these two first: whatever the computer's sound settings choose
    const string SystemMic = "Default System Device", CallsMic = "Default Communication Device";

    // The microphones of this computer, the computer's own choice first
    public static List<string> Microphones()
    {
        var names = new List<string>();
        if (Ready)
        {
            try
            {
                foreach (VivoxInputDevice d in VivoxService.Instance.AvailableInputDevices)
                    if (d != null && !string.IsNullOrEmpty(d.DeviceName) && !names.Contains(d.DeviceName)) names.Add(d.DeviceName);
            }
            catch (Exception e) { Debug.LogWarning("VoiceChat: devices " + e.Message); }
        }
        // (Vivox also lists "No Device": no microphone at all, which is what Mic off is for)
        names.Remove("No Device");
        names.Remove(SystemMic);
        names.Insert(0, SystemMic);
        // (and "Default Communication Device": Windows' microphone for calls, nearly always the same one; it only confused)
        names.Remove(CallsMic);
        return names;
    }

    public static string Microphone => PlayerPrefs.GetString(MicKey, SystemMic);

    // "Automatic" is the one the computer's sound settings choose; with the microphone that is now, when Vivox says
    public static string MicrophoneName(string device)
    {
        if (!string.IsNullOrEmpty(device) && device != SystemMic && device != CallsMic) return device;
        string now = null;
        try
        {
            if (Ready && VivoxService.Instance.EffectiveInputDevice != null) now = VivoxService.Instance.EffectiveInputDevice.DeviceName;
        }
        catch { }
        return string.IsNullOrEmpty(now) || now == SystemMic || now == CallsMic ? "Automatic (as the computer is set)" : "Automatic: " + now;
    }

    public static void SetMicrophone(string device)
    {
        PlayerPrefs.SetString(MicKey, string.IsNullOrEmpty(device) ? SystemMic : device);
        PlayerPrefs.Save();
        _ = ApplyMicrophone();
        Changed?.Invoke();
    }

    static async Task ApplyMicrophone()
    {
        if (!Ready) return;
        try
        {
            string want = Microphone;
            foreach (VivoxInputDevice d in VivoxService.Instance.AvailableInputDevices)
            {
                if (d == null || d.DeviceName != want) continue;
                if (VivoxService.Instance.ActiveInputDevice == null || VivoxService.Instance.ActiveInputDevice.DeviceName != d.DeviceName)
                    await VivoxService.Instance.SetActiveInputDeviceAsync(d);
                return;
            }
            // (gone, a headset that is not plugged in now: the computer's own choice until it is back)
        }
        catch (Exception e) { Debug.LogWarning("VoiceChat: microphone " + e.Message); }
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
        ApplyMutes(channel);
        ApplyMutes(listen);
    }

    void ApplyMutes(string of)
    {
        if (!Ready || string.IsNullOrEmpty(of)) return;
        try
        {
            if (!VivoxService.Instance.ActiveChannels.TryGetValue(of, out var list)) return;
            foreach (VivoxParticipant p in list)
            {
                if (p.IsSelf) continue;
                bool want = IsMuted(p.PlayerId);
                if (p.IsMuted != want)
                {
                    if (want) p.MutePlayerLocally(); else p.UnmutePlayerLocally();
                }
                int volume = VivoxLevel(PlayerVolume(p.PlayerId));
                if (p.LocalVolume != volume) p.SetLocalVolume(volume);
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
        return ChannelName(runner.SessionInfo.Name) + (RunSession.NearVoice ? NearEnd : "");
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
        if (Ready)
        {
            // Press once on, once off: as a click on the Mic button
            if (KeyToggles && !LobbyChat.Typing && KeyBinds.Down(KeyBinds.Act.Talk)) ToggleMic();
            ApplyMic(false);
            TellPlace();
            // Someone new in the channel gets their mute and volume from here (near: runners come and go all the time)
            if (Time.unscaledTime >= nextMutes)
            {
                nextMutes = Time.unscaledTime + (Near || Ghost ? 0.2f : 1f);
                ApplyMutes();
            }
        }
        if (busy || Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 0.5f;

        string want = Enabled ? WantedChannel() : null;
        if (want == channel && (want == null || Now == State.Connected))
        {
            string hear = want != null && !IsNear(want) && RunSession.NearGhost ? want + NearEnd : null;
            if (hear != listen && (hear == null || Time.unscaledTime >= listenRetryAt)) Listen(hear);
            return;
        }
        if (want != null && Now == State.Failed && Time.unscaledTime < retryAt && want == channel) return;
        Go(want);
    }

    // Proximity voice: where this runner's head is and which way it looks, ten times a second
    void TellPlace()
    {
        if (!Near && !Ghost || Time.unscaledTime < nextPlace) return;
        nextPlace = Time.unscaledTime + 0.1f;
        if (!RunSession.Head(out Vector3 at, out Vector3 ahead)) return;
        try { VivoxService.Instance.Set3DPosition(Near ? at : Nowhere, at, ahead, Vector3.up, Near ? channel : listen); }
        catch (Exception e) { Debug.LogWarning("VoiceChat: place " + e.Message); nextPlace = Time.unscaledTime + 2f; }
    }

    // The same game's other channel: the microphone stays as it was
    static bool SameGame(string a, string b) => a != null && b != null && Base(a) == Base(b);
    static string Base(string name) => IsNear(name) ? name.Substring(0, name.Length - NearEnd.Length) : name;

    // Begins or stops listening as a ghost. First the microphone is tied to the usual channel, then the near one is joined
    async void Listen(string want)
    {
        busy = true;
        try
        {
            if (listen != null) await StopListening();
            if (want == null) return;
            IVivoxService vivox = VivoxService.Instance;
            if (!vivox.ActiveChannels.ContainsKey(channel)) throw new InvalidOperationException("not in " + channel);
            tied = true;
            await vivox.SetChannelTransmissionModeAsync(TransmissionMode.Single, channel);
            await vivox.JoinPositionalChannelAsync(want, ChatCapability.AudioOnly, NearSound());
            listen = want;
            nextPlace = nextMutes = 0f;
            TellPlace();
            if (!toldGhost) UIToast.Show("You hear the runners near the one you follow. Only the others who watch hear you.", 5f);
            toldGhost = true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("VoiceChat: listen " + e.Message);
            listenRetryAt = Time.unscaledTime + 10f;
        }
        finally
        {
            busy = false;
            Changed?.Invoke();
        }
    }

    // Out of the near channel first, and only then may the microphone go to whatever channel comes next
    async Task StopListening()
    {
        string old = listen;
        listen = null;
        tied = false;
        IVivoxService vivox = VivoxService.Instance;
        if (vivox == null || !vivox.IsLoggedIn) return;
        if (old != null && vivox.ActiveChannels.ContainsKey(old)) await vivox.LeaveChannelAsync(old);
        await vivox.SetChannelTransmissionModeAsync(TransmissionMode.All);
    }

    static Channel3DProperties NearSound() => new Channel3DProperties(NearReach, NearClear, 1f, AudioFadeModel.InverseByDistance);

    async void Go(string want)
    {
        busy = true;
        try
        {
            if (listen != null || tied) await StopListening();
            bool change = SameGame(channel, want) && channel != want;
            if (channel != null && channel != want) await Leave(change);
            if (want != null) await Join(want, change);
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

    async Task Join(string want, bool keepMic)
    {
        channel = want;
        Now = State.Connecting;
        Problem = "";
        if (!keepMic) MicOn = false;   // never heard by mistake: the mic starts off in every new session
        Changed?.Invoke();

        await CloudCourses.SignInAsync();   // Unity services + the same player id as the cloud save
        IVivoxService vivox = VivoxService.Instance;
        if (vivox.InitializationState != VivoxInitializationState.Initialized) await vivox.InitializeAsync();
        string playerId = AuthenticationService.Instance.PlayerId;
        // Logged in as another player (a log in to an account since): start again as this one
        if (vivox.IsLoggedIn && vivox.SignedInPlayerId != playerId) await vivox.LogoutAsync();
        if (!vivox.IsLoggedIn) await vivox.LoginAsync(new LoginOptions { DisplayName = VivoxName() });
        // (left or changed its mind while this waited)
        if (channel != want) return;
        if (IsNear(want))
            await vivox.JoinPositionalChannelAsync(want, ChatCapability.AudioOnly, NearSound());
        else await vivox.JoinGroupChannelAsync(want, ChatCapability.AudioOnly);
        if (channel != want) { await vivox.LeaveChannelAsync(want); return; }
        Now = State.Connected;
        vivox.MuteInputDevice();
        Sending = false;
        nextPlace = 0f;
        TellPlace();            // before the microphone: not heard from the middle of nowhere
        ApplyVolumes();
        ApplyMutes();
        ApplyMic(true);
        await ApplyMicrophone();
        if (IsNear(want)) UIToast.Show("Proximity voice: you hear the runners within " + NearReach + " m.", 4f);
        Debug.Log("VoiceChat: in " + want);
    }

    // change: only to the same game's other channel
    async Task Leave(bool change)
    {
        string old = channel;
        channel = null;
        if (!change) MicOn = toldGhost = false;
        Sending = false;
        Now = change ? State.Connecting : State.Off;
        Changed?.Invoke();
        IVivoxService vivox = VivoxService.Instance;
        if (vivox == null || !vivox.IsLoggedIn) return;
        try
        {
            if (vivox.ActiveChannels.ContainsKey(old)) await vivox.LeaveChannelAsync(old);
            if (change) return;
            // Out of Vivox too: the next lobby logs in with its own player number in the name (VivoxName)
            await vivox.LogoutAsync();
        }
        catch (Exception e) { Debug.LogWarning("VoiceChat: leave " + e.Message); }
    }

    static string MyName()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        string name = local != null ? local.nickName.ToString() : "";
        name = string.IsNullOrWhiteSpace(name) ? "Player" : name.Trim();
        name = name.Replace("|", "/");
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
